using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Einzel.Core.Numerics;

namespace Einzel.Fields.Solved;

/// <summary>
/// A coarse operator built from the fine operator rather than from the geometry again.
/// </summary>
/// <remarks>
/// <para>
/// <c>A_coarse = R A_fine P</c>. Rediscretizing on a coarse grid asks the geometry what
/// it looks like at that spacing, and past a point the answer is "a different shape":
/// a 1 mm slab four levels down is smaller than a cell and gets pinned to a single
/// node, so the coarse problem constrains the error at two isolated points where the
/// fine problem constrains it over two whole planes. The correction that comes back
/// solves a different problem, and prolonging it was measured putting <b>486 V of 100
/// applied</b> into the field while reporting converged.
/// </para>
/// <para>
/// The triple product cannot do that. It never looks at the geometry - it inherits
/// whatever the fine operator says, including where the fine operator has no free
/// neighbor because a conductor is there. A slab that the coarse grid could not
/// rasterize is still a slab in the coefficients.
/// </para>
/// <para>
/// <b>The transfer pair is variational, which is what makes the product the right
/// operator with no rescaling.</b> The solver's restriction is the separable 1-2-1
/// kernel over 27 nodes normalized to sum to one, so its weights are
/// 1/8, 1/16, 1/32, 1/64 by neighbor class; trilinear prolongation scaled by 1/8 gives
/// the same four numbers. So <c>R = (1/8) P^T</c> exactly, which is the pairing under
/// which <c>R A P</c> is the Galerkin coarse operator rather than an approximation to
/// one.
/// </para>
/// <para>
/// The result is a <b>27-point</b> stencil: a coarse node's row reaches every coarse
/// neighbor within one cell in each direction, because restriction spreads over 27
/// fine nodes, each seven-point row reaches one further, and prolongation gathers back
/// over eight coarse nodes.
/// </para>
/// </remarks>
public sealed class GalerkinOperator3D
{
    /// <summary>Entries in a coarse row: every neighbor within one cell.</summary>
    public const int Entries = 27;

    private readonly double[] _coefficient;

    private GalerkinOperator3D(Grid3D grid)
    {
        Grid = grid;

        _coefficient = GridArrays.New<double>(grid.NodeCount * Entries);
    }

    /// <summary>The grid this operator is over.</summary>
    public Grid3D Grid { get; }

    /// <summary>
    /// The offsets a row reaches, in the order coefficients are stored.
    /// </summary>
    /// <remarks>
    /// Index 13 is the center, which is the diagonal. The order is the natural
    /// <c>dk</c>, <c>dj</c>, <c>di</c> nesting from -1 to +1.
    /// </remarks>
    public static (int Di, int Dj, int Dk) Offset(int entry) =>
        ((entry % 3) - 1, ((entry / 3) % 3) - 1, (entry / 9) - 1);

    /// <summary>Where the center of a row sits in the entry order.</summary>
    public const int Center = 13;

    /// <summary>A coefficient of a coarse row.</summary>
    /// <param name="node">The coarse node index.</param>
    /// <param name="entry">Which entry, indexing <see cref="Offset"/>.</param>
    /// <returns>The coefficient, signed as the fine operator is.</returns>
    public double Coefficient(int node, int entry) => _coefficient[(node * Entries) + entry];

    /// <summary>Every row's coefficients, <see cref="Entries"/> to a node in node order.</summary>
    /// <remarks>
    /// An entry that would reach off the grid is always zero: <see cref="Gather"/> writes an
    /// entry only from a coarse column that exists. So a loop that skips zeros needs no test of
    /// where a neighbor is, which is what the sweep and the residual rely on.
    /// </remarks>
    internal ReadOnlySpan<double> Coefficients => _coefficient;

    /// <summary>The diagonal of a coarse row.</summary>
    /// <param name="node">The coarse node index.</param>
    /// <returns>The center coefficient.</returns>
    public double Diagonal(int node) => _coefficient[(node * Entries) + Center];

    /// <summary>
    /// Forms <c>R A P</c> from a fine operator and the coarse grid below it.
    /// </summary>
    /// <param name="fine">The fine operator.</param>
    /// <param name="fineMask">The fine geometry, for which nodes are free.</param>
    /// <param name="coarse">The coarse grid.</param>
    /// <returns>The coarse operator.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// Assembled column by column rather than row by row: for each coarse node the
    /// prolongation of a unit coarse vector is formed, the fine operator applied to it,
    /// and the result restricted. That is the same product read in the cheap direction -
    /// prolongation is sparse and easy to enumerate forwards, while enumerating which
    /// fine nodes restrict into a given coarse node and then which coarse nodes
    /// prolonged into their neighbors is the same arithmetic written backwards.
    /// </remarks>
    public static GalerkinOperator3D Form(
        OperatorStencil3D fine, DirichletMask3D fineMask, Grid3D coarse) =>
        Form(fine, fineMask, coarse, copyRepeats: true);

    /// <summary>As the public one, with the copying of repeated columns to be turned off by a test.</summary>
    internal static GalerkinOperator3D Form(
        OperatorStencil3D fine, DirichletMask3D fineMask, Grid3D coarse, bool copyRepeats)
    {
        ArgumentNullException.ThrowIfNull(fine);
        ArgumentNullException.ThrowIfNull(fineMask);
        ArgumentNullException.ThrowIfNull(coarse);

        var built = new GalerkinOperator3D(coarse);
        var degree = SweepThreads.DegreeFor(fine.Grid.NodeCount);

        SweepThreads.OverRows(
            coarse,
            degree,
            () => new Window(copyRepeats),
            (cj, ck, window) => FormRow(built, fine, fineMask, window, cj, ck));

        return built;
    }

    /// <summary>How many coarse planes are formed from one part of the fine operator.</summary>
    /// <remarks>
    /// Four, whose columns see eleven fine planes between them. Fewer hand the threads too little
    /// at once; more only hold more.
    /// </remarks>
    private const int PlanesAtOnce = 4;

    /// <summary>The most fine planes <see cref="Form(DirichletMask3D, Grid3D)"/> holds rows of at once.</summary>
    /// <remarks>A column reads the fine rows within two nodes of its own.</remarks>
    internal const int FinePlanesHeld = (2 * (PlanesAtOnce - 1)) + 1 + (2 * 2);

    /// <summary>
    /// The same operator to the bit, worked out from the geometry with only a few planes of the
    /// fine operator in hand at a time.
    /// </summary>
    /// <param name="fineMask">The fine geometry.</param>
    /// <param name="coarse">The coarse grid.</param>
    /// <returns>The coarse operator.</returns>
    /// <remarks>
    /// The fine operator is 64 bytes a node, the largest thing a volume solve ever held, and it was
    /// wanted for nothing but this. A column is a function of the fine rows near it, so the planes
    /// can be taken a few at a time and forgotten.
    /// </remarks>
    internal static GalerkinOperator3D Form(DirichletMask3D fineMask, Grid3D coarse)
    {
        ArgumentNullException.ThrowIfNull(fineMask);
        ArgumentNullException.ThrowIfNull(coarse);

        var grid = fineMask.Grid;
        var built = new GalerkinOperator3D(coarse);
        var part = OperatorStencil3D.PartOf(grid, FinePlanesHeld);
        var degree = SweepThreads.DegreeFor(grid.NodeCount);
        var windows = new System.Collections.Concurrent.ConcurrentBag<Window>();

        for (var from = 0; from < coarse.CountZ; from += PlanesAtOnce)
        {
            var planes = Math.Min(PlanesAtOnce, coarse.CountZ - from);

            part.MoveTo(
                fineMask,
                Math.Max(0, (2 * from) - 2),
                Math.Min(grid.CountZ - 1, (2 * (from + planes - 1)) + 2));

            SweepThreads.OverRows(
                coarse,
                from,
                planes,
                degree,
                () => windows.TryTake(out var used) ? used : new Window(copyRepeats: true),
                (cj, ck, window) => FormRow(built, part, fineMask, window, cj, ck),
                windows.Add);
        }

        return built;
    }

    /// <summary>The columns of one row of coarse nodes, from the fine operator.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FormRow(
        GalerkinOperator3D built, OperatorStencil3D fine, DirichletMask3D fineMask, Window window, int cj, int ck)
    {
        for (var ci = 0; ci < built.Grid.CountX; ci++)
        {
            if (window.Repeat.Written(built, fine.ArmsOfAll, fine.FirstNode, OperatorStencil3D.Arms, fine.Grid, ci, cj, ck))
            {
                continue;
            }

            window.MoveTo(ci, cj, ck);

            Spread(window, fine.Grid, fineMask, ci, cj, ck);
            Rows(window, fine.Grid, fineMask);
            Evaluate(window, fine);
            Gather(built, window, built.Grid, ci, cj, ck);
            window.Repeat.Keep(built, ci, cj, ck);
        }
    }

    /// <summary>
    /// Forms <c>R A P</c> from a coarse operator and the grid below it.
    /// </summary>
    /// <param name="fine">The operator to coarsen, itself a Galerkin level.</param>
    /// <param name="coarse">The grid below it.</param>
    /// <returns>The coarser operator.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>Twenty-seven points is closed under this coarsening</b>, which is what lets the
    /// hierarchy use one operator type all the way down. Restriction reaches one fine
    /// cell, the operator one more and prolongation one more, so a coarse row reaches at
    /// most three fine cells - and three fine cells is one and a half coarse ones, so
    /// one. Nothing beyond the twenty-seven can be non-zero.
    /// </para>
    /// <para>
    /// There is no mask here and there should not be. A Galerkin level has no geometry:
    /// what a conductor left behind is a row whose diagonal is zero, which is the same
    /// statement in the only vocabulary this level has.
    /// </para>
    /// </remarks>
    public static GalerkinOperator3D Form(GalerkinOperator3D fine, Grid3D coarse) =>
        Form(fine, coarse, copyRepeats: true);

    /// <summary>As the public one, with the copying of repeated columns to be turned off by a test.</summary>
    internal static GalerkinOperator3D Form(GalerkinOperator3D fine, Grid3D coarse, bool copyRepeats)
    {
        ArgumentNullException.ThrowIfNull(fine);
        ArgumentNullException.ThrowIfNull(coarse);

        var built = new GalerkinOperator3D(coarse);
        var degree = SweepThreads.DegreeFor(fine.Grid.NodeCount);

        SweepThreads.OverRows(
            coarse,
            degree,
            () => new Window(copyRepeats),
            (cj, ck, window) => FormRowOnto(built, fine, window, cj, ck));

        return built;
    }

    /// <summary>The columns of one row of coarse nodes, from a Galerkin level.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FormRowOnto(
        GalerkinOperator3D built, GalerkinOperator3D fine, Window window, int cj, int ck)
    {
        for (var ci = 0; ci < built.Grid.CountX; ci++)
        {
            if (window.Repeat.Written(built, fine._coefficient, 0, Entries, fine.Grid, ci, cj, ck))
            {
                continue;
            }

            window.MoveTo(ci, cj, ck);

            SpreadOnto(window, fine.Grid, fine, ci, cj, ck);
            RowsOf(window, fine.Grid, fine);
            EvaluateWide(window, fine);
            Gather(built, window, built.Grid, ci, cj, ck);
            window.Repeat.Keep(built, ci, cj, ck);
        }
    }

    /// <summary>
    /// The last column worked out where every fine row it could see was the same row, to be
    /// written again wherever the same rows come round.
    /// </summary>
    /// <remarks>
    /// <b>A copy, not an approximation.</b> A coarse column is a function of the fine rows within
    /// two nodes of it and of nothing else, so where those 125 rows hold the same bits the 27
    /// entries do too. Away from metal, cut surfaces and faces that is every column of a level,
    /// which is most of them. The rows are compared rather than the geometry asked, so there is no
    /// rule here about what makes a region empty that could be wrong. One node more is kept clear
    /// of the faces, since a row at a mirror face reaches back inward.
    /// </remarks>
    private sealed class Repeated(bool on)
    {
        private const int Reach = 2;

        private const int Across = (2 * Reach) + 1;

        private readonly double[] _column = new double[Entries];

        private readonly double[] _rows = new double[Entries * Across];
        private bool _pending;
        private bool _held;

        /// <summary>Writes the column from the one kept, where it is the same column.</summary>
        /// <param name="built">The level being formed.</param>
        /// <param name="rows">The fine level's coefficients, node by node.</param>
        /// <param name="firstNode">The node whose coefficients come first.</param>
        /// <param name="perNode">How many each node has.</param>
        /// <param name="fine">The fine grid.</param>
        /// <param name="ci">The coarse column, along x.</param>
        /// <param name="cj">Along y.</param>
        /// <param name="ck">Along z.</param>
        /// <returns>Whether it was written.</returns>
        public bool Written(
            GalerkinOperator3D built, ReadOnlySpan<double> rows, int firstNode, int perNode, Grid3D fine, int ci, int cj, int ck)
        {
            _pending = false;

            var (i, j, k) = (2 * ci, 2 * cj, 2 * ck);

            if (!on || i <= Reach || j <= Reach || k <= Reach
                || i >= fine.CountX - 1 - Reach || j >= fine.CountY - 1 - Reach || k >= fine.CountZ - 1 - Reach)
            {
                return false;
            }

            var center = rows.Slice((fine.Index(i, j, k) - firstNode) * perNode, perNode);

            if (!_held || !Bits(center).SequenceEqual(Bits(_rows.AsSpan(0, perNode))))
            {
                // Not the kept rows. They are worth keeping instead if they are all alike.
                if (center.Contains(0.0) || !AllAre(center, rows, firstNode, perNode, fine, i, j, k))
                {
                    return false;
                }

                for (var n = 0; n < Across; n++)
                {
                    center.CopyTo(_rows.AsSpan(n * perNode));
                }

                _held = false;
                _pending = true;

                return false;
            }

            for (var dk = -Reach; dk <= Reach; dk++)
            {
                for (var dj = -Reach; dj <= Reach; dj++)
                {
                    var run = rows.Slice((fine.Index(i - Reach, j + dj, k + dk) - firstNode) * perNode, perNode * Across);

                    if (!Bits(run).SequenceEqual(Bits(_rows.AsSpan(0, perNode * Across))))
                    {
                        return false;
                    }
                }
            }

            for (var entry = 0; entry < Entries; entry++)
            {
                built._coefficient[At(built, ci, cj, ck, entry)] = _column[entry];
            }

            return true;
        }

        /// <summary>Keeps the column just worked out, if <see cref="Written"/> found it worth it.</summary>
        /// <param name="built">The level being formed.</param>
        /// <param name="ci">The coarse column, along x.</param>
        /// <param name="cj">Along y.</param>
        /// <param name="ck">Along z.</param>
        public void Keep(GalerkinOperator3D built, int ci, int cj, int ck)
        {
            if (!_pending)
            {
                return;
            }

            for (var entry = 0; entry < Entries; entry++)
            {
                _column[entry] = built._coefficient[At(built, ci, cj, ck, entry)];
            }

            _pending = false;
            _held = true;
        }

        /// <summary>Where a column's entry is kept: in the row of the node it reaches back to.</summary>
        private static int At(GalerkinOperator3D built, int ci, int cj, int ck, int entry)
        {
            var (di, dj, dk) = Offset(entry);

            return (built.Grid.Index(ci - di, cj - dj, ck - dk) * Entries) + entry;
        }

        private static bool AllAre(
            ReadOnlySpan<double> row, ReadOnlySpan<double> rows, int firstNode, int perNode, Grid3D fine, int i, int j, int k)
        {
            for (var dk = -Reach; dk <= Reach; dk++)
            {
                for (var dj = -Reach; dj <= Reach; dj++)
                {
                    for (var di = -Reach; di <= Reach; di++)
                    {
                        var other = rows.Slice((fine.Index(i + di, j + dj, k + dk) - firstNode) * perNode, perNode);

                        if (!Bits(other).SequenceEqual(Bits(row)))
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static ReadOnlySpan<long> Bits(ReadOnlySpan<double> values) =>
            MemoryMarshal.Cast<double, long>(values);
    }

    /// <summary>One fine node a column reaches: its indices, and where the window keeps it.</summary>
    private readonly record struct Reached(int I, int J, int K, int Node, int At);

    /// <summary>
    /// The fine nodes round one coarse node: all that forming its column reads or writes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Prolonging a unit vector reaches one fine cell from the coarse node, applying an operator
    /// one more, and what that row reads one more again: three each way, seven nodes across. So
    /// a column needs 343 numbers and not a fine grid of them, and each thread can have its own
    /// without holding anything the size of a mesh.
    /// </para>
    /// <para>
    /// <b>The columns can be formed in any order and on any thread.</b> A coefficient is the
    /// entry of one row for one column, so it is written by that column alone, and the terms
    /// summed into it are summed in the order that column meets them.
    /// </para>
    /// </remarks>
    private sealed class Window(bool copyRepeats)
    {
        private const int Across = 7;

        private const int Reach = 3;

        private int _lowI;
        private int _lowJ;
        private int _lowK;
        private int _generation;

        public Repeated Repeat { get; } = new(copyRepeats);

        private readonly int[] _stamp = new int[Across * Across * Across];

        /// <summary>The prolonged unit vector; zero wherever it does not reach.</summary>
        public double[] Column { get; } = new double[Across * Across * Across];

        /// <summary>The operator applied to it, on <see cref="Rows"/>.</summary>
        public double[] Applied { get; } = new double[Across * Across * Across];

        /// <summary>The nodes the unit vector is prolonged onto.</summary>
        public List<Reached> Touched { get; } = new(32);

        /// <summary>The rows whose value can be other than zero, in the order they were met.</summary>
        public List<Reached> Rows { get; } = new(128);

        /// <summary>Empties the window and puts it round another coarse node.</summary>
        public void MoveTo(int ci, int cj, int ck)
        {
            foreach (var node in Touched)
            {
                Column[node.At] = 0.0;
            }

            Touched.Clear();
            Rows.Clear();

            _generation++;
            _lowI = (2 * ci) - Reach;
            _lowJ = (2 * cj) - Reach;
            _lowK = (2 * ck) - Reach;
        }

        /// <summary>Where a fine node is kept.</summary>
        public int At(int i, int j, int k) => i - _lowI + (Across * (j - _lowJ + (Across * (k - _lowK))));

        /// <summary>Adds a row, once.</summary>
        public void Mark(in Reached row)
        {
            if (_stamp[row.At] == _generation)
            {
                return;
            }

            _stamp[row.At] = _generation;
            Rows.Add(row);
        }
    }

    /// <summary>Prolongs a unit coarse vector onto a Galerkin level.</summary>
    private static void SpreadOnto(
        Window window,
        Grid3D fineGrid,
        GalerkinOperator3D fine,
        int ci,
        int cj,
        int ck)
    {
        for (var dk = -1; dk <= 1; dk++)
        {
            for (var dj = -1; dj <= 1; dj++)
            {
                for (var di = -1; di <= 1; di++)
                {
                    var fi = (2 * ci) + di;
                    var fj = (2 * cj) + dj;
                    var fk = (2 * ck) + dk;

                    if (fi < 0 || fj < 0 || fk < 0
                        || fi >= fineGrid.CountX || fj >= fineGrid.CountY || fk >= fineGrid.CountZ)
                    {
                        continue;
                    }

                    var node = fineGrid.Index(fi, fj, fk);

                    // A row with no equation is this level's word for a conductor.
                    if (fine.Diagonal(node) == 0.0)
                    {
                        continue;
                    }

                    var at = window.At(fi, fj, fk);

                    window.Column[at] = Weight(di) * Weight(dj) * Weight(dk);
                    window.Touched.Add(new Reached(fi, fj, fk, node, at));
                }
            }
        }
    }

    /// <summary>The rows of a Galerkin level whose value can be non-zero.</summary>
    private static void RowsOf(
        Window window,
        Grid3D grid,
        GalerkinOperator3D fine)
    {
        foreach (var seed in window.Touched)
        {
            window.Mark(seed);

            var (si, sj, sk) = (seed.I, seed.J, seed.K);

            for (var entry = 0; entry < Entries; entry++)
            {
                var (di, dj, dk) = Offset(entry);

                var ni = si + di;
                var nj = sj + dj;
                var nk = sk + dk;

                if (ni < 0 || nj < 0 || nk < 0
                    || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ)
                {
                    continue;
                }

                var node = grid.Index(ni, nj, nk);

                if (fine.Diagonal(node) == 0.0)
                {
                    continue;
                }

                window.Mark(new Reached(ni, nj, nk, node, window.At(ni, nj, nk)));
            }
        }
    }

    /// <summary>Applies a Galerkin level's operator to the prolonged column.</summary>
    private static void EvaluateWide(
        Window window, GalerkinOperator3D fine)
    {
        var grid = fine.Grid;

        var column = window.Column;

        foreach (var (i, j, k, node, at) in window.Rows)
        {

            var value = 0.0;

            for (var entry = 0; entry < Entries; entry++)
            {
                var coefficient = fine.Coefficient(node, entry);

                if (coefficient == 0.0)
                {
                    continue;
                }

                var (di, dj, dk) = Offset(entry);

                var ni = i + di;
                var nj = j + dj;
                var nk = k + dk;

                if (ni < 0 || nj < 0 || nk < 0
                    || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ)
                {
                    continue;
                }

                value += coefficient * column[window.At(ni, nj, nk)];
            }

            window.Applied[at] = value;
        }
    }

    /// <summary>Prolongs a unit coarse vector onto the fine grid.</summary>
    /// <remarks>
    /// A fixed fine node holds no correction, so prolongation skips it - exactly as the
    /// solver's own does, and for the same reason: the error is zero on a conductor and
    /// interpolating a value there would invent one.
    /// </remarks>
    private static void Spread(
        Window window,
        Grid3D fineGrid,
        DirichletMask3D fineMask,
        int ci,
        int cj,
        int ck)
    {
        for (var dk = -1; dk <= 1; dk++)
        {
            for (var dj = -1; dj <= 1; dj++)
            {
                for (var di = -1; di <= 1; di++)
                {
                    var fi = (2 * ci) + di;
                    var fj = (2 * cj) + dj;
                    var fk = (2 * ck) + dk;

                    if (fi < 0 || fj < 0 || fk < 0
                        || fi >= fineGrid.CountX || fj >= fineGrid.CountY || fk >= fineGrid.CountZ)
                    {
                        continue;
                    }

                    if (fineMask.IsFixed(fi, fj, fk))
                    {
                        continue;
                    }

                    var node = fineGrid.Index(fi, fj, fk);

                    var at = window.At(fi, fj, fk);

                    window.Column[at] = Weight(di) * Weight(dj) * Weight(dk);
                    window.Touched.Add(new Reached(fi, fj, fk, node, at));
                }
            }
        }
    }

    /// <summary>
    /// The fine rows whose value can be non-zero: the prolonged nodes and their free
    /// neighbors.
    /// </summary>
    private static void Rows(
        Window window,
        Grid3D grid,
        DirichletMask3D mask)
    {
        var directions = OperatorStencil3D.Directions;

        foreach (var seed in window.Touched)
        {
            window.Mark(seed);

            var (si, sj, sk) = (seed.I, seed.J, seed.K);

            for (var arm = 0; arm < OperatorStencil3D.Arms; arm++)
            {
                var (di, dj, dk) = directions[arm];

                var ni = si + di;
                var nj = sj + dj;
                var nk = sk + dk;

                // An arm leaving the grid is a Neumann mirror onto the reflected node,
                // which is already a seed or will be reached from one.
                if (ni < 0 || nj < 0 || nk < 0
                    || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ)
                {
                    continue;
                }

                if (mask.IsFixed(ni, nj, nk))
                {
                    continue;
                }

                window.Mark(new Reached(ni, nj, nk, grid.Index(ni, nj, nk), window.At(ni, nj, nk)));
            }
        }
    }

    /// <summary>Applies the fine operator to the prolonged column.</summary>
    private static void Evaluate(
        Window window,
        OperatorStencil3D fine)
    {
        var grid = fine.Grid;
        var directions = OperatorStencil3D.Directions;


        var column = window.Column;

        foreach (var (i, j, k, node, at) in window.Rows)
        {

            // The row in the fine operator's own convention: the diagonal on this node
            // less each arm on its free neighbor. Known values contribute nothing to a
            // matrix-vector product - they are right-hand side, not matrix.
            var value = fine.Diagonal(node) * column[at];

            for (var arm = 0; arm < OperatorStencil3D.Arms; arm++)
            {
                var coefficient = fine.Arm(node, arm);

                if (coefficient == 0.0)
                {
                    continue;
                }

                var (di, dj, dk) = directions[arm];

                var ni = i + di;
                var nj = j + dj;
                var nk = k + dk;

                if (ni < 0 || nj < 0 || nk < 0
                    || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ)
                {
                    ni = i - di;
                    nj = j - dj;
                    nk = k - dk;
                }

                value -= coefficient * column[window.At(ni, nj, nk)];
            }

            window.Applied[at] = value;
        }
    }

    /// <summary>Restricts the applied column onto the coarse rows it reaches.</summary>
    /// <remarks>
    /// <para>
    /// Which coarse rows a fine node restricts into follows from parity and needs no
    /// search. A coarse row at <c>r</c> covers fine nodes <c>2r-1</c>, <c>2r</c> and
    /// <c>2r+1</c> along each axis, so an <b>even</b> fine index is covered by exactly
    /// one coarse index and an <b>odd</b> one by exactly two.
    /// </para>
    /// <para>
    /// The weight is the solver's own restriction: the separable 1-2-1 kernel normalized
    /// to sum to one, which is <c>1/8</c> times the trilinear weights - the variational
    /// pairing <c>R = (1/8) P^T</c> that makes this product the Galerkin operator.
    /// </para>
    /// </remarks>
    private static void Gather(
        GalerkinOperator3D built,
        Window window,
        Grid3D coarse,
        int ci,
        int cj,
        int ck)
    {
        Span<int> alongI = stackalloc int[2];
        Span<int> alongJ = stackalloc int[2];
        Span<int> alongK = stackalloc int[2];

        foreach (var (fi, fj, fk, _, at) in window.Rows)
        {
            var value = window.Applied[at];

            if (value == 0.0)
            {
                continue;
            }

            var countI = Covering(fi, coarse.CountX, alongI);
            var countJ = Covering(fj, coarse.CountY, alongJ);
            var countK = Covering(fk, coarse.CountZ, alongK);

            for (var a = 0; a < countK; a++)
            {
                var rk = alongK[a];
                var entryK = ck - rk;

                if (Math.Abs(entryK) > 1)
                {
                    continue;
                }

                for (var b = 0; b < countJ; b++)
                {
                    var rj = alongJ[b];
                    var entryJ = cj - rj;

                    if (Math.Abs(entryJ) > 1)
                    {
                        continue;
                    }

                    for (var c = 0; c < countI; c++)
                    {
                        var ri = alongI[c];
                        var entryI = ci - ri;

                        if (Math.Abs(entryI) > 1)
                        {
                            continue;
                        }

                        var weight = Weight(fi - (2 * ri))
                            * Weight(fj - (2 * rj))
                            * Weight(fk - (2 * rk))
                            / 8.0;

                        var row = coarse.Index(ri, rj, rk);
                        var entry = ((entryK + 1) * 9) + ((entryJ + 1) * 3) + entryI + 1;

                        built._coefficient[(row * Entries) + entry] += weight * value;
                    }
                }
            }
        }
    }

    /// <summary>The coarse indices along one axis that cover a fine index.</summary>
    private static int Covering(int fine, int count, Span<int> into)
    {
        if ((fine & 1) == 0)
        {
            into[0] = fine / 2;

            return into[0] < count ? 1 : 0;
        }

        var lower = (fine - 1) / 2;
        var upper = lower + 1;

        into[0] = lower;

        if (upper >= count)
        {
            return 1;
        }

        into[1] = upper;

        return 2;
    }

    /// <summary>The trilinear weight of a fine node an offset from a coarse one.</summary>
    private static double Weight(int offset) => offset == 0 ? 1.0 : 0.5;
}
