using System.Runtime.CompilerServices;
using Einzel.Core.Numerics;

namespace Einzel.Fields.Solved;

/// <summary>
/// The solved potential of a volume continued smoothly into the conductors beside it, for the
/// tricubic interpolant to read in place of the nodes inside the metal.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it is for.</b> The volume half of <see cref="ConductorExtension"/>, which says why:
/// beside a conductor the interpolant's stencil reaches nodes inside the metal, where the
/// potential is flat, and a cubic through both sides is fitted through the kink. Measured on a
/// sphere inside a grounded spherical cavity, whose field is one over the radius squared, the
/// interpolated field was wrong by 55 to 57 percent a tenth of a cell from the surface and 13
/// to 16 percent one cell out, at 32, 64 and 128 intervals alike.
/// </para>
/// <para>
/// <b>One value a node, the same for every cell that reads it.</b> A node inside the metal is
/// given the potential outside carried on to where it is: along each grid line through it, the
/// polynomial through the free nodes and the surface point the cut link records. That value
/// belongs to the node and not to the cell asking, so two cells that share the node read the
/// same number, and the interpolant is as smooth across the face between them as it is
/// anywhere. The plane's continuation was first worked out cell by cell; worked out that way
/// in a volume, the potential stepped by a fifth of the field times a cell at the rim of a
/// thin plate, where a cell under the plate and the cell beside it disagreed about which side
/// a node belonged to. A step in the potential is energy an ion gains for nothing. The plane
/// had the same step, and is held by the node now too.
/// </para>
/// <para>
/// <b>Where a node has two sides it has a value for each, and a cell takes its own.</b> A
/// node inside a plate a few cells thick is reached by lines from both faces, and the field
/// on one face is no part of the field on the other. Whether a node is such a node is a
/// question about the node: whether the free nodes its lines start from are joined to one
/// another through free space within two nodes of it. Where they are, as round the edge of a
/// plate, the node has one value. Where they are not, a cell reads the continuation from
/// the free nodes joined, within two nodes of that node, to its own corners - and two cells
/// that an ion can pass between share a free corner, so they are joined to the same ones and
/// read the same value. The same holds for a free node across a conductor thinner than a
/// cell, and for a node that is on a surface for one side and inside the metal for the other.
/// </para>
/// <para>
/// <b>A face on a plane of nodes is a surface at the node.</b> No link is cut there: the arm
/// from the last free node ends on a fixed one, which holds the surface's potential. A line
/// is carried on from that node as from a cut a whole cell along, so a plate written in round
/// numbers on a round mesh is continued like any other. Without it the field a fiftieth of a
/// cell from such a face was 46 percent out.
/// </para>
/// <para>
/// <b>What it keeps.</b> Eight bytes for each node given a value, under a byte a node of
/// bookkeeping, and - only where some node has two sides - the solve's own cut links, from
/// which a side's value is worked out when a cell first asks. A stencil kept for every cell
/// beside metal, sixty-four values each, would be 73 to 244 bytes a node on the shipped volume
/// templates, 261 MiB on the Astral at its shipped cell, whose solved field is 9 MiB.
/// </para>
/// <para>
/// <b>What it leaves alone</b>: a cell whose stencil reaches off the grid (the layer of cells
/// against a face of the domain, a mirror face included), a cell all of whose corners are in
/// metal, a cell a conductor thinner than a cell passes through, whose corners are on both
/// sides, and a node on a surface, which holds the potential there already.
/// </para>
/// </remarks>
public sealed class ConductorExtension3D
{
    /// <summary>The values in one cell's stencil: four along each axis.</summary>
    public const int Stencil = 64;

    /// <summary>
    /// How many nodes past its surface a line is carried as the parabola through its points.
    /// </summary>
    private const int ParabolaReach = 2;

    /// <summary>
    /// How many nodes past its surface a line is carried at all: past the parabola's reach,
    /// as the straight line through the parabola's last two values.
    /// </summary>
    /// <remarks>
    /// Six is as deep as a node of a stencil can lie along every grid line at once while a
    /// corner of its cell is still free: behind a flat surface across the cell's diagonal,
    /// the stencil's far corner is six nodes from the nearest free one along each axis.
    /// </remarks>
    private const int MaxReach = 6;

    /// <summary>
    /// The least distance from a line's last free node to the surface, as a fraction of a
    /// cell, at which that node is still one of the three points the line's polynomial is
    /// put through.
    /// </summary>
    /// <remarks>
    /// Nearer than this the node and the surface point are nearly one point, a polynomial
    /// through both multiplies the solve's own error there by about two over the fraction,
    /// and the node is left out for the next one back. The plane's continuation first drew
    /// the line at a half. Measured here on a sphere against its closed form, a quarter is
    /// better at every mesh - the polynomial through the nearer nodes is carried a shorter
    /// way - at a solve tolerance of 1e-6 as at 1e-11, and a tenth is no better again.
    /// </remarks>
    private const double NearSurface = 0.25;

    /// <summary>
    /// How much further a straight line counts as carried than a parabola over the same
    /// nodes, when lines are weighed against each other.
    /// </summary>
    private const double StraightLine = 4.0;

    /// <summary>How far a line with nothing but its surface point counts as carried.</summary>
    private const double SurfaceAlone = 100.0;

    /// <summary>
    /// How far apart two lines' continuations of one metal node may be, as a fraction of how
    /// far the further of them departs from the metal's own potential, before the node is
    /// taken to be at a corner and keeps the metal's potential.
    /// </summary>
    /// <remarks>
    /// The plane's continuation first drew this at a half. Measured here, a half leaves the
    /// interpolant 1.9 percent above the applied potential beside the rim of a rod's end and
    /// 1.1 beside a cube's edges, and a fifth leaves 0.05 and 0.15. Lines disagree beside a
    /// smooth surface too, by its curvature: a tenth takes nodes beside a sphere eight cells
    /// in radius for corners and puts the field there out by 36 percent, where a fifth changes
    /// nothing beside one of four.
    /// </remarks>
    private const double CornerDisagreement = 0.2;

    // The nodes within two of a node, along each axis: where the free nodes its parabolas
    // start from are, and every corner of every cell whose stencil holds it.
    private const int Around = 2;
    private const int BlockSide = (2 * Around) + 1;
    private const int BlockNodes = BlockSide * BlockSide * BlockSide;

    // The step along each axis of each arm, in Arm3D's order: east, west, north, south, up,
    // down. An arm's opposite is its index with the lowest bit flipped. Static arrays and not
    // spans written as collection expressions, which unoptimized code allocates for on every use.
    private static readonly int[] StepA = [1, -1, 0, 0, 0, 0];
    private static readonly int[] StepB = [0, 0, 1, -1, 0, 0];
    private static readonly int[] StepC = [0, 0, 0, 0, 1, -1];

    private static long s_made;

    [ThreadStatic]
    private static Scratch? t_scratch;

    private readonly Grid3D _grid;
    private readonly ScalarField3D _potential;
    private readonly int _strideY;
    private readonly int _strideZ;

    // A bit a node, each: whether it is fixed; whether it is inside the metal, which is fixed
    // and not on a surface; whether it has a value here; and whether it has two sides.
    private readonly ulong[] _fixed;
    private readonly ulong[] _inside;
    private readonly ulong[] _valued;
    private readonly ulong[] _twoSided;

    // A bit a cell, at the index of the cell's lowest node: whether its stencil holds a node
    // with a value or two sides while one of its corners is free, and whether it holds one
    // with two sides.
    private readonly ulong[] _near;
    private readonly ulong[] _sided;

    // For each word of _valued, how many nodes before it have a value; and the values.
    private readonly int[] _before;
    private double[] _values = [];

    // The solve's cut links, kept only where some node has two sides.
    private CutLinks3D? _cuts;

    // Which continuation this is among all made in the process, so that two fields' cells are
    // never taken for each other in a thread's kept stencils.
    private readonly long _id = Interlocked.Increment(ref s_made);

    private ConductorExtension3D(ScalarField3D potential, CutLinks3D cuts)
    {
        _grid = potential.Grid;
        _potential = potential;
        _cuts = cuts;
        _strideY = _grid.CountX;
        _strideZ = _grid.CountX * _grid.CountY;

        var words = (int)((_grid.NodeCount + 63) / 64);

        _fixed = GridArrays.New<ulong>(words);
        _inside = GridArrays.New<ulong>(words);
        _valued = GridArrays.New<ulong>(words);
        _twoSided = GridArrays.New<ulong>(words);
        _near = GridArrays.New<ulong>(words);
        _sided = GridArrays.New<ulong>(words);
        _before = GridArrays.New<int>(words);
    }

    /// <summary>How many nodes inside the metal are given a value.</summary>
    public int Nodes { get; private set; }

    /// <summary>
    /// How many nodes have two sides: a node inside a thin conductor that lines reach from
    /// faces not joined to each other, or a free node across one from another.
    /// </summary>
    public int TwoSided { get; private set; }

    /// <summary>How many cells read a continued stencil.</summary>
    public long Cells { get; private set; }

    /// <summary>How many of those cells hold a node with two sides, and take their own.</summary>
    public long SidedCells { get; private set; }

    /// <summary>What the continuation keeps, in bytes.</summary>
    public long Bytes =>
        ((_fixed.LongLength + _inside.LongLength + _valued.LongLength + _twoSided.LongLength
            + _near.LongLength + _sided.LongLength) * sizeof(ulong))
        + (_before.LongLength * sizeof(int))
        + (_values.LongLength * sizeof(double))
        + (_cuts?.Bytes ?? 0);

    /// <summary>
    /// What a continuation keeps whatever the geometry, in bytes a node: six bits and a
    /// sixty-fourth of an <see langword="int"/>. Eight bytes more for each node given a value.
    /// </summary>
    public const double BytesPerNode = (6.0 / 8.0) + (sizeof(int) / 64.0);

    /// <summary>Builds the continuation for a solved potential.</summary>
    /// <param name="potential">The solved node values.</param>
    /// <param name="mask">The mask it was solved with, which knows where the surfaces are.</param>
    /// <returns>The continuation, or null where no cell with a free corner reads a node inside metal.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ConductorExtension3D? Build(ScalarField3D potential, DirichletMask3D mask)
    {
        ArgumentNullException.ThrowIfNull(potential);
        ArgumentNullException.ThrowIfNull(mask);

        // A mesh may cut no link at all and still have surfaces: every face on a plane of
        // nodes. The lines then start from arms that end on metal, and there is nothing in
        // the cut links to read.
        var cuts = mask.Cuts ?? new CutLinks3D(potential.Grid);

        var extension = new ConductorExtension3D(potential, cuts);

        extension.Classify(mask, cuts);

        // No early way out here on finding no node to give a value and no free node with two
        // sides: a plate one cell thick with both faces on planes of nodes has neither, and
        // each of its two layers is on a surface from one side and inside the metal from the
        // other - which is found while the values are given, and not before.
        extension.Fill(cuts);
        extension.MarkCells();

        if (extension.TwoSided == 0)
        {
            // Nothing is worked out later, so nothing it would be worked out from is kept.
            extension._cuts = null;
        }

        return extension.Cells > 0 ? extension : null;
    }

    /// <summary>
    /// The continued stencil of a cell, or false where the cell has none and is read from the
    /// nodes as it always was.
    /// </summary>
    /// <param name="i">The cell's lowest node along x.</param>
    /// <param name="j">The cell's lowest node along y.</param>
    /// <param name="k">The cell's lowest node along z.</param>
    /// <param name="cube">
    /// Where to write the sixty-four values: x fastest, then y, then z, from the node one below
    /// the cell's lowest corner on every axis. Left as it was where the cell has none.
    /// </param>
    /// <returns>Whether the cell is beside a conductor and has a continued stencil.</returns>
    public bool TryGet(int i, int j, int k, Span<double> cube)
    {
        var cell = _grid.Index(i, j, k);

        if ((_near[cell >> 6] & (1UL << (cell & 63))) == 0)
        {
            return false;
        }

        if ((_sided[cell >> 6] & (1UL << (cell & 63))) != 0)
        {
            Sided(cell, i, j, k, cube);
            return true;
        }

        // Every node of the stencil has one value: its own, or the one it was given.
        var values = _potential.Values;
        var at = 0;

        for (var c = -1; c <= 2; c++)
        {
            for (var b = -1; b <= 2; b++)
            {
                var node = cell - 1 + (b * _strideY) + (c * _strideZ);

                for (var a = 0; a < 4; a++, node++)
                {
                    cube[at++] = (_valued[node >> 6] & (1UL << (node & 63))) != 0 ? _values[Rank(node)] : values[node];
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a cell keeps to one side of the metal in it: it is wholly in metal, or it reads
    /// a continued stencil and no conductor thinner than a cell passes between two of its
    /// corners.
    /// </summary>
    /// <param name="i">The cell's lowest node along x.</param>
    /// <param name="j">The cell's lowest node along y.</param>
    /// <param name="k">The cell's lowest node along z.</param>
    /// <returns>
    /// True where what the cell reads outside a conductor meets the conductor's own potential
    /// at its surface, so that the inside of an ideal grid may be read as that potential with
    /// no step at the face. False for a cell a thin conductor passes through and for a cell
    /// with a free corner and no continuation, both of which read the nodes as solved on
    /// either side of the surface.
    /// </returns>
    public bool KeepsToOneSide(int i, int j, int k)
    {
        var cell = _grid.Index(i, j, k);

        if (!HasFreeCorner(cell))
        {
            return true;
        }

        if (!Has(_near, cell))
        {
            return false;
        }

        // A conductor between two free corners makes both of them nodes with two sides, so a
        // cell that holds none has none between its corners.
        if (_cuts is null || !Has(_sided, cell))
        {
            return true;
        }

        for (var corner = 0; corner < 8; corner++)
        {
            var node = cell + (corner & 1) + (((corner >> 1) & 1) * _strideY) + ((corner >> 2) * _strideZ);

            if (Has(_fixed, node))
            {
                continue;
            }

            // The three edges of the cell that leave this corner upward: cut, with a free
            // node at the far end.
            var arms = _cuts.CutArmsAt(node);

            if (((corner & 1) == 0 && (arms & 1) != 0 && !Has(_fixed, node + 1))
                || ((corner & 2) == 0 && (arms & 4) != 0 && !Has(_fixed, node + _strideY))
                || ((corner & 4) == 0 && (arms & 16) != 0 && !Has(_fixed, node + _strideZ)))
            {
                return false;
            }
        }

        return true;
    }

    // Where a node's value is among the values: how many nodes before it have one.
    private int Rank(int node) =>
        _before[node >> 6] + System.Numerics.BitOperations.PopCount(_valued[node >> 6] & ((1UL << (node & 63)) - 1UL));

    private static bool Has(ulong[] bits, int node) => (bits[node >> 6] & (1UL << (node & 63))) != 0;

    /// <summary>Sets a node's bit.</summary>
    /// <remarks>Atomically, because sixty-four nodes share a word and rows are worked on at once.</remarks>
    private static void Set(ulong[] bits, int node) => Interlocked.Or(ref bits[node >> 6], 1UL << (node & 63));

    private bool OnGrid(int i, int j, int k) =>
        i >= 0 && j >= 0 && k >= 0 && i < _grid.CountX && j < _grid.CountY && k < _grid.CountZ;

    /// <summary>
    /// Settles what each node is: fixed, inside the metal, to be given a value, or a free
    /// node across a thin conductor from another.
    /// </summary>
    private void Classify(DirichletMask3D mask, CutLinks3D cuts)
    {
        var grid = _grid;
        var nodes = (int)grid.NodeCount;

        for (var node = 0; node < nodes; node++)
        {
            if (mask.IsFixedAt(node))
            {
                Set(_fixed, node);
            }
        }

        // A fixed node a free neighbor reaches by an uncut arm is on a surface (or the
        // domain's edge): the potential there is its own, known as it stands. The rest of the
        // fixed nodes are inside the metal.
        var degree = SweepThreads.DegreeFor(grid.NodeCount);

        SweepThreads.OverRows(grid, degree, NoSpace, (j, k, _) => InsideRow(cuts, j, k));

        // Only a node within two of a free node, along every axis at once, is in the stencil of
        // a cell with a free corner: deeper in a solid, nothing reads it.
        var beside = GridArrays.New<byte>(nodes);
        var spread = GridArrays.New<byte>(nodes);

        for (var node = 0; node < nodes; node++)
        {
            beside[node] = (byte)(Has(_fixed, node) ? 0 : 1);
        }

        Spread(beside, spread, 1, grid.CountX, below: Around, above: Around);
        Spread(spread, beside, grid.CountX, grid.CountY, below: Around, above: Around);
        Spread(beside, spread, grid.CountX * grid.CountY, grid.CountZ, below: Around, above: Around);

        // A node inside the metal is given a value where a line reaches it. A free node has
        // two sides where a parabola would reach it from across a conductor.
        SweepThreads.OverRows(grid, degree, NoSpace, (j, k, _) => ReachedRow(cuts, spread, j, k));

        var running = 0;

        for (var word = 0; word < _valued.Length; word++)
        {
            _before[word] = running;
            running += System.Numerics.BitOperations.PopCount(_valued[word]);
        }

        Nodes = running;
        _values = GridArrays.New<double>(Nodes);
    }

    /// <summary>
    /// The free node a line that arrives at a node along an arm starts from: back along the
    /// arm through the metal to the first node that is free, where the surface lies between
    /// that node and the next.
    /// </summary>
    /// <param name="cuts">The cut links.</param>
    /// <param name="i">The node the line arrives at, along x.</param>
    /// <param name="j">The same, along y.</param>
    /// <param name="k">The same, along z.</param>
    /// <param name="arm">The arm the line travels along.</param>
    /// <param name="furthest">How many nodes back to look.</param>
    /// <param name="source">The free node's index.</param>
    /// <returns>
    /// How many nodes back it is, or zero where there is no line: the grid ends first, or
    /// there is no surface between the first free node and the node after it.
    /// </returns>
    /// <remarks>
    /// The surface is where the free node's cut link puts it or, where its arm is not cut
    /// and the node after it is metal, at that node: a face that lies on a plane of nodes.
    /// </remarks>
    private int Source(CutLinks3D cuts, int i, int j, int k, int arm, int furthest, out int source)
    {
        source = -1;

        // Whether the node the walk has just left is metal: the node itself, to begin with.
        var metal = Has(_fixed, _grid.Index(i, j, k));

        for (var reach = 1; reach <= furthest; reach++)
        {
            i -= StepA[arm];
            j -= StepB[arm];
            k -= StepC[arm];

            if (!OnGrid(i, j, k))
            {
                return 0;
            }

            var node = _grid.Index(i, j, k);

            if (Has(_fixed, node))
            {
                metal = true;
                continue;
            }

            if (!metal && ((cuts.CutArmsAt(node) >> arm) & 1) == 0)
            {
                return 0;
            }

            source = node;
            return reach;
        }

        return 0;
    }

    /// <summary>
    /// Where the surface is along an arm from a free node that a line starts from, in cells,
    /// and what it holds: the cut link's, or the next node's own where the arm is not cut and
    /// the next node is metal.
    /// </summary>
    private double Surface(CutLinks3D cuts, ReadOnlySpan<double> values, int source, int arm, out double surface)
    {
        if (((cuts.CutArmsAt(source) >> arm) & 1) != 0)
        {
            return cuts.FractionAt(source, arm, out surface);
        }

        surface = values[source + (StepA[arm] + (StepB[arm] * _strideY) + (StepC[arm] * _strideZ))];
        return 1.0;
    }

    /// <summary>
    /// Gives every node that is to have one its value, in two passes, neither reading what
    /// either wrote: a value is worked out from the solved potential and the surfaces alone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The parabolas.</b> A node within two of a free node along a grid line takes the
    /// parabolas that reach it soonest and no others, weighed by how far each is carried: a
    /// line carried one node past its surface is a better continuation than one carried two.
    /// Where the free nodes they start from are not joined to one another the node has two
    /// sides, and is given no value here.
    /// </para>
    /// <para>
    /// <b>The lines carried further.</b> A node no parabola reaches takes the lines that reach
    /// it soonest all the same, each carried on from its parabola's two values as a straight
    /// line, and their plain mean. For a node behind a surface across the grid's diagonal that
    /// is one line along each axis, and their errors are the three second derivatives of a
    /// potential whose Laplacian is nothing. Left at the metal's own potential, such nodes put
    /// the field a tenth of a cell from a sphere out by 14 percent at 64 intervals and 18 at
    /// 128, where with them it is 2.3 and 0.7.
    /// </para>
    /// <para>
    /// A pass between the two once gave such a node the mean, over the six directions, of the
    /// straight line through the two nodes before it. Measured against this one alone it
    /// changed the worst error at no distance and no mesh, and it is gone.
    /// </para>
    /// </remarks>
    private void Fill(CutLinks3D cuts)
    {
        var grid = _grid;

        // Which nodes with a value have been given it, while they are being given.
        var given = GridArrays.New<bool>(Nodes);

        var degree = SweepThreads.DegreeFor(grid.NodeCount);

        SweepThreads.OverRows(grid, degree, static () => new Block(), (j, k, block) => ParabolaRow(cuts, given, block, j, k));

        // The lines again, as far as they go, for what no parabola reached.
        SweepThreads.OverRows(grid, degree, NoSpace, (j, k, _) => FurtherRow(cuts, given, j, k));

        TwoSided = Counted(_twoSided);
    }

    /// <summary>Along one row, the fixed nodes that are inside the metal and not on its surface.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void InsideRow(CutLinks3D cuts, int j, int k)
    {
        var grid = _grid;

        for (var i = 0; i < grid.CountX; i++)
        {
            var node = grid.Index(i, j, k);

            if (!Has(_fixed, node))
            {
                continue;
            }

            var onSurface = false;

            for (var arm = 0; arm < 6 && !onSurface; arm++)
            {
                var pi = i - StepA[arm];
                var pj = j - StepB[arm];
                var pk = k - StepC[arm];

                if (!OnGrid(pi, pj, pk))
                {
                    continue;
                }

                var from = grid.Index(pi, pj, pk);

                onSurface = !Has(_fixed, from) && ((cuts.CutArmsAt(from) >> arm) & 1) == 0;
            }

            if (!onSurface)
            {
                Set(_inside, node);
            }
        }
    }

    /// <summary>
    /// Along one row, the nodes inside the metal that a line reaches, and the free nodes that a
    /// parabola would reach from across a conductor.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ReachedRow(CutLinks3D cuts, byte[] spread, int j, int k)
    {
        var grid = _grid;

        for (var i = 0; i < grid.CountX; i++)
        {
            var node = grid.Index(i, j, k);

            if (Has(_inside, node))
            {
                for (var arm = 0; arm < 6 && spread[node] != 0; arm++)
                {
                    if (Source(cuts, i, j, k, arm, MaxReach, out _) != 0)
                    {
                        Set(_valued, node);
                        break;
                    }
                }
            }
            else if (!Has(_fixed, node))
            {
                for (var arm = 0; arm < 6; arm++)
                {
                    if (Source(cuts, i, j, k, arm, ParabolaReach, out _) != 0)
                    {
                        Set(_twoSided, node);
                        break;
                    }
                }
            }
        }
    }

    /// <summary>Along one row, the values the parabolas give.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ParabolaRow(CutLinks3D cuts, bool[] given, Block block, int j, int k)
    {
        var grid = _grid;
        var values = _potential.Values;

        Span<double> offered = stackalloc double[6];
        Span<double> weight = stackalloc double[6];

        for (var i = 0; i < grid.CountX; i++)
        {
            var node = grid.Index(i, j, k);

            if (!Has(_valued, node))
            {
                // A node on a surface keeps its own potential - unless what is across
                // the metal from the surface is free space too, a cell or two away:
                // from there the node is inside the metal, and has that side's value.
                if (Has(_fixed, node) && !Has(_inside, node) && !Joined(cuts, block, i, j, k))
                {
                    Set(_twoSided, node);
                }

                continue;
            }

            var soonest = int.MaxValue;
            var lines = 0;

            for (var arm = 0; arm < 6; arm++)
            {
                var reach = Source(cuts, i, j, k, arm, ParabolaReach, out var source);

                if (reach == 0 || reach > soonest)
                {
                    continue;
                }

                if (reach < soonest)
                {
                    soonest = reach;
                    lines = 0;
                }

                Line(cuts, values, source, arm, out var first, out var second, out var carriedFirst, out var carriedSecond);

                var carried = reach == 1 ? carriedFirst : carriedSecond;

                offered[lines] = reach == 1 ? first : second;
                weight[lines] = Weight(carried);
                lines++;
            }

            if (lines == 0)
            {
                continue;
            }

            var rank = Rank(node);

            // Every free node a parabola could start from, not only the soonest: a
            // node two in from one face and one in from the other is between two fields.
            if (!Joined(cuts, block, i, j, k))
            {
                Set(_twoSided, node);

                _values[rank] = values[node];
                given[rank] = true;
                continue;
            }

            _values[rank] = Weighed(offered, weight, lines, values[node]);
            given[rank] = true;
        }
    }

    /// <summary>Along one row, the values of what no parabola reached.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void FurtherRow(CutLinks3D cuts, bool[] given, int j, int k)
    {
        var grid = _grid;
        var values = _potential.Values;

        for (var i = 0; i < grid.CountX; i++)
        {
            var node = grid.Index(i, j, k);

            if (!Has(_valued, node))
            {
                continue;
            }

            var rank = Rank(node);

            if (given[rank])
            {
                continue;
            }

            var soonest = int.MaxValue;
            var total = 0.0;
            var lines = 0;

            for (var arm = 0; arm < 6; arm++)
            {
                var reach = Source(cuts, i, j, k, arm, MaxReach, out var source);

                if (reach == 0 || reach > soonest)
                {
                    continue;
                }

                if (reach < soonest)
                {
                    soonest = reach;
                    total = 0.0;
                    lines = 0;
                }

                Line(cuts, values, source, arm, out var first, out var second, out _, out _);

                total += second + ((reach - ParabolaReach) * (second - first));
                lines++;
            }

            _values[rank] = lines > 0 ? total / lines : values[node];
        }
    }

    private static readonly Func<object?> NoSpace = static () => null;

    /// <summary>How many bits are set.</summary>
    private static int Counted(ulong[] bits)
    {
        var count = 0;

        foreach (var word in bits)
        {
            count += System.Numerics.BitOperations.PopCount(word);
        }

        return count;
    }

    /// <summary>
    /// The mean of the lines offered to a node, or the metal's own potential where they
    /// disagree as lines do at an edge or a corner.
    /// </summary>
    /// <remarks>
    /// Beside a smooth surface the lines' continuations agree to the surface's curvature. At
    /// an edge or a corner of the metal there is no smooth continuation, they disagree by as
    /// much as either departs from the metal's own potential, and their mean belongs to no
    /// face. Such a node keeps the metal's potential.
    /// </remarks>
    private static double Weighed(ReadOnlySpan<double> offered, ReadOnlySpan<double> weight, int lines, double own)
    {
        var low = offered[0];
        var high = offered[0];
        var sum = 0.0;
        var weights = 0.0;

        for (var n = 0; n < lines; n++)
        {
            low = Math.Min(low, offered[n]);
            high = Math.Max(high, offered[n]);
            sum += weight[n] * offered[n];
            weights += weight[n];
        }

        var departs = Math.Max(Math.Abs(low - own), Math.Abs(high - own));

        return high - low > CornerDisagreement * departs ? own : sum / weights;
    }

    /// <summary>
    /// The parabola of a line at one and two nodes past its last free node, and how far each
    /// is carried.
    /// </summary>
    private void Line(
        CutLinks3D cuts,
        ReadOnlySpan<double> values,
        int source,
        int arm,
        out double first,
        out double second,
        out double carriedFirst,
        out double carriedSecond)
    {
        var theta = Surface(cuts, values, source, arm, out var surface);

        var k = source / _strideZ;
        var j = (source - (k * _strideZ)) / _strideY;
        var i = source - (k * _strideZ) - (j * _strideY);

        // The free nodes behind this one along the line, as far as they are free and joined
        // to it by uncut arms.
        var has1 = Behind(cuts, values, i, j, k, arm, 1, out var back1);
        var back2 = 0.0;
        var has2 = has1 && Behind(cuts, values, i, j, k, arm, 2, out back2);

        first = Continued(theta, surface, values[source], has1, back1, has2, back2, 1, out carriedFirst);
        second = Continued(theta, surface, values[source], has1, back1, has2, back2, 2, out carriedSecond);
    }

    /// <summary>
    /// The free node a number of steps behind a node, against the direction of an arm, where
    /// every node on the way is free and every arm on the way uncut.
    /// </summary>
    private bool Behind(
        CutLinks3D cuts, ReadOnlySpan<double> values, int i, int j, int k, int arm, int steps, out double value)
    {
        value = 0.0;

        var back = arm ^ 1;

        for (var n = 0; n < steps; n++)
        {
            // The arm from the current node toward the one behind it has to be uncut.
            if (((cuts.CutArmsAt(_grid.Index(i, j, k)) >> back) & 1) != 0)
            {
                return false;
            }

            i -= StepA[arm];
            j -= StepB[arm];
            k -= StepC[arm];

            if (!OnGrid(i, j, k) || Has(_fixed, _grid.Index(i, j, k)))
            {
                return false;
            }
        }

        value = values[_grid.Index(i, j, k)];
        return true;
    }

    /// <summary>
    /// The polynomial through the surface point and the free nodes behind it, at a whole
    /// number of cells past the last free node; see <see cref="ConductorExtension"/>.
    /// </summary>
    /// <param name="theta">The fraction of a cell from the last free node to the surface.</param>
    /// <param name="surface">The potential on the surface.</param>
    /// <param name="here">The potential at the last free node.</param>
    /// <param name="has1">Whether there is a free node one behind it.</param>
    /// <param name="back1">That node's potential.</param>
    /// <param name="has2">Whether there is a free node two behind it.</param>
    /// <param name="back2">That node's potential.</param>
    /// <param name="reach">How many cells past the last free node to evaluate at.</param>
    /// <param name="carried">
    /// How far the polynomial is carried, for weighing one line against another: the product
    /// of the distances from where it is evaluated to the points it is put through, which is
    /// what its error grows with.
    /// </param>
    private static double Continued(
        double theta,
        double surface,
        double here,
        bool has1,
        double back1,
        bool has2,
        double back2,
        int reach,
        out double carried)
    {
        double x = reach;

        if (theta >= NearSurface)
        {
            if (has1)
            {
                carried = (x + 1.0) * x * (x - theta);
                return Quadratic(-1.0, back1, 0.0, here, theta, surface, x);
            }

            carried = StraightLine * x * (x - theta);
            return Linear(0.0, here, theta, surface, x);
        }

        if (has1 && has2)
        {
            carried = (x + 2.0) * (x + 1.0) * (x - theta);
            return Quadratic(-2.0, back2, -1.0, back1, theta, surface, x);
        }

        if (has1)
        {
            carried = StraightLine * (x + 1.0) * (x - theta);
            return Linear(-1.0, back1, theta, surface, x);
        }

        // One free node, almost on the surface, and nothing behind it: the slope is not
        // known from this line, so it offers the surface's own potential.
        carried = SurfaceAlone;
        return surface;
    }

    /// <summary>
    /// What a line counts for against the others offered to a node: one over the square of
    /// how far it is carried, and all but everything where it is not carried at all - the
    /// node is the line's own surface point.
    /// </summary>
    private static double Weight(double carried) => 1.0 / Math.Max(carried * carried, 1e-12);

    private static double Linear(double x0, double y0, double x1, double y1, double x) =>
        y0 + ((y1 - y0) * (x - x0) / (x1 - x0));

    private static double Quadratic(double x0, double y0, double x1, double y1, double x2, double y2, double x) =>
        (y0 * (x - x1) * (x - x2) / ((x0 - x1) * (x0 - x2)))
        + (y1 * (x - x0) * (x - x2) / ((x1 - x0) * (x1 - x2)))
        + (y2 * (x - x0) * (x - x1) / ((x2 - x0) * (x2 - x1)));

    /// <summary>
    /// Whether the free nodes a node's parabolas start from are all joined to one another
    /// through free space within two nodes of it.
    /// </summary>
    private bool Joined(CutLinks3D cuts, Block block, int i, int j, int k)
    {
        var started = false;

        for (var arm = 0; arm < 6; arm++)
        {
            if (Source(cuts, i, j, k, arm, ParabolaReach, out var source) == 0)
            {
                continue;
            }

            var sk = source / _strideZ;
            var sj = (source - (sk * _strideZ)) / _strideY;
            var si = source - (sk * _strideZ) - (sj * _strideY);

            if (!started)
            {
                started = true;

                block.Clear();
                block.Start(si - i, sj - j, sk - k);

                Flood(cuts, block, i, j, k);
            }
            else if (!block.Reached(si - i, sj - j, sk - k))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Spreads what a block has been started from through uncut arms to every node within two
    /// of a node. A fixed node reached is on a surface, and nothing is reached through it.
    /// </summary>
    private void Flood(CutLinks3D cuts, Block block, int i, int j, int k)
    {
        while (block.Next(out var a, out var b, out var c))
        {
            var node = _grid.Index(i + a, j + b, k + c);

            if (Has(_fixed, node))
            {
                continue;
            }

            var arms = cuts.CutArmsAt(node);

            for (var arm = 0; arm < 6; arm++)
            {
                if (((arms >> arm) & 1) != 0)
                {
                    continue;
                }

                var na = a + StepA[arm];
                var nb = b + StepB[arm];
                var nc = c + StepC[arm];

                if (Math.Abs(na) <= Around && Math.Abs(nb) <= Around && Math.Abs(nc) <= Around
                    && OnGrid(i + na, j + nb, k + nc))
                {
                    block.Start(na, nb, nc);
                }
            }
        }
    }

    /// <summary>
    /// Marks the cells that read a continued stencil, and of those the ones that hold a node
    /// with two sides.
    /// </summary>
    private void MarkCells()
    {
        var grid = _grid;
        var nodes = (int)grid.NodeCount;

        var marked = GridArrays.New<byte>(nodes);
        var spread = GridArrays.New<byte>(nodes);

        // Bit one for a node with a value or two sides, bit two for one with two sides.
        for (var node = 0; node < nodes; node++)
        {
            var sided = Has(_twoSided, node);

            marked[node] = (byte)((sided || Has(_valued, node) ? 1 : 0) | (sided ? 2 : 0));
        }

        // A cell's stencil runs from one node below its lowest corner to two above, on each
        // axis: spread the marks that way an axis at a time.
        Spread(marked, spread, 1, grid.CountX, below: 1, above: 2);
        Spread(spread, marked, grid.CountX, grid.CountY, below: 1, above: 2);
        Spread(marked, spread, grid.CountX * grid.CountY, grid.CountZ, below: 1, above: 2);

        // Only where the whole stencil is on the grid: a cell against a face of the domain
        // keeps the interpolant's own edge rule. And only where a corner is free: a cell
        // wholly in metal is read as the metal it is.
        for (var k = 1; k + 2 <= grid.CountZ - 1; k++)
        {
            for (var j = 1; j + 2 <= grid.CountY - 1; j++)
            {
                for (var i = 1; i + 2 <= grid.CountX - 1; i++)
                {
                    var cell = grid.Index(i, j, k);

                    if (spread[cell] == 0 || !HasFreeCorner(cell))
                    {
                        continue;
                    }

                    Set(_near, cell);
                    Cells++;

                    if ((spread[cell] & 2) != 0)
                    {
                        Set(_sided, cell);
                        SidedCells++;
                    }
                }
            }
        }
    }

    private bool HasFreeCorner(int cell)
    {
        for (var corner = 0; corner < 8; corner++)
        {
            if (!Has(_fixed, cell + (corner & 1) + (((corner >> 1) & 1) * _strideY) + ((corner >> 2) * _strideZ)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Along one axis, sets at each node what is set at the nodes up to a number below it,
    /// itself and up to a number above it.
    /// </summary>
    /// <remarks>
    /// One below and two above are the nodes a cell's stencil holds on that axis, at the
    /// cell's lowest node.
    /// </remarks>
    private static void Spread(byte[] from, byte[] into, int stride, int count, int below, int above)
    {
        var nodes = from.Length;

        for (var node = 0; node < nodes; node++)
        {
            var along = node / stride % count;
            var any = from[node];

            for (var back = 1; back <= below && back <= along; back++)
            {
                any |= from[node - (back * stride)];
            }

            for (var on = 1; on <= above && along + on < count; on++)
            {
                any |= from[node + (on * stride)];
            }

            into[node] = any;
        }
    }

    /// <summary>
    /// The stencil of a cell that holds a node with two sides: found among those the thread
    /// has kept, or worked out and kept.
    /// </summary>
    private void Sided(int cell, int i, int j, int k, Span<double> cube)
    {
        var scratch = t_scratch ??= new Scratch();

        // A cell's index is below two to the thirty-first, so the two never overlap.
        var key = (_id << 31) | (uint)cell;
        var set = (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> (64 - Scratch.SetBits));

        // Four places a set: the cell is in one of them, or takes the place of the one that
        // has been there longest.
        var first = set * Scratch.Ways;
        var slot = -1;

        for (var way = 0; way < Scratch.Ways; way++)
        {
            if (scratch.Keys[first + way] == key)
            {
                slot = first + way;
                break;
            }
        }

        if (slot < 0)
        {
            slot = first + scratch.Next[set];
            scratch.Next[set] = (byte)((scratch.Next[set] + 1) % Scratch.Ways);

            // Worked out before the key is written, so that a failure part way leaves no
            // half-made stencil under a key that says it is whole.
            scratch.Keys[slot] = Scratch.Empty;
            WorkOut(scratch.Block, cell, i, j, k, scratch.Values.AsSpan(slot * Stencil, Stencil));
            scratch.Keys[slot] = key;
        }

        scratch.Values.AsSpan(slot * Stencil, Stencil).CopyTo(cube);
    }

    /// <summary>
    /// Works out the stencil of a cell that holds a node with two sides: every node with one
    /// value as it has it, and every node with two as seen from the cell.
    /// </summary>
    private void WorkOut(Block block, int cell, int i, int j, int k, Span<double> cube)
    {
        var values = _potential.Values;
        var at = 0;

        for (var c = -1; c <= 2; c++)
        {
            for (var b = -1; b <= 2; b++)
            {
                var node = cell - 1 + (b * _strideY) + (c * _strideZ);

                for (var a = -1; a <= 2; a++, node++)
                {
                    cube[at++] = Has(_twoSided, node) ? FromThisSide(block, values, node, i, j, k, a, b, c)
                        : Has(_valued, node) ? _values[Rank(node)]
                        : values[node];
                }
            }
        }
    }

    /// <summary>
    /// A node with two sides as one cell sees it: its own potential where it is joined to the
    /// cell's free corners through free space within two nodes of it, and otherwise the
    /// parabolas that start from free nodes that are.
    /// </summary>
    /// <remarks>
    /// What is joined to what is settled within two nodes of the node and nowhere else, so it
    /// is the same for any two cells that share a free corner - which any two cells an ion can
    /// pass between do.
    /// </remarks>
    private double FromThisSide(
        Block block, ReadOnlySpan<double> values, int node, int i0, int j0, int k0, int a, int b, int c)
    {
        var cuts = _cuts!;

        var i = i0 + a;
        var j = j0 + b;
        var k = k0 + c;

        block.Clear();

        // The cell's corners are all within two of any node of its stencil.
        for (var corner = 0; corner < 8; corner++)
        {
            var ca = corner & 1;
            var cb = (corner >> 1) & 1;
            var cc = corner >> 2;

            if (!Has(_fixed, _grid.Index(i0 + ca, j0 + cb, k0 + cc)))
            {
                block.Start(ca - a, cb - b, cc - c);
            }
        }

        Flood(cuts, block, i, j, k);

        if (block.Reached(0, 0, 0))
        {
            return values[node];
        }

        Span<double> offered = stackalloc double[6];
        Span<double> weight = stackalloc double[6];

        var soonest = int.MaxValue;
        var lines = 0;

        for (var arm = 0; arm < 6; arm++)
        {
            // One node back, then two: the first that is on the cell's side, where it is a
            // free node with a cut link this way. A line ends where it comes to the cell's side.
            var metal = Has(_fixed, node);

            for (var reach = 1; reach <= ParabolaReach && reach <= soonest; reach++)
            {
                var pa = -reach * StepA[arm];
                var pb = -reach * StepB[arm];
                var pc = -reach * StepC[arm];

                if (!OnGrid(i + pa, j + pb, k + pc))
                {
                    break;
                }

                var source = _grid.Index(i + pa, j + pb, k + pc);

                // Metal: the line comes from further back, and the surface is ahead of
                // whatever free node it comes from.
                if (Has(_fixed, source))
                {
                    metal = true;
                    continue;
                }

                if (!block.Reached(pa, pb, pc))
                {
                    continue;
                }

                if (metal || ((cuts.CutArmsAt(source) >> arm) & 1) != 0)
                {
                    if (reach < soonest)
                    {
                        soonest = reach;
                        lines = 0;
                    }

                    Line(cuts, values, source, arm, out var first, out var second, out var carriedFirst, out var carriedSecond);

                    var carried = reach == 1 ? carriedFirst : carriedSecond;

                    offered[lines] = reach == 1 ? first : second;
                    weight[lines] = Weight(carried);
                    lines++;
                }

                break;
            }
        }

        return lines == 0 ? values[node] : Weighed(offered, weight, lines, values[node]);
    }

    /// <summary>
    /// The nodes within two of a node, and which of them have been reached from where a flood
    /// was started.
    /// </summary>
    private sealed class Block
    {
        private readonly bool[] _reached = new bool[BlockNodes];
        private readonly int[] _queue = new int[BlockNodes];
        private int _head;
        private int _tail;

        private static int Slot(int a, int b, int c) =>
            (a + Around) + (BlockSide * ((b + Around) + (BlockSide * (c + Around))));

        public void Clear()
        {
            Array.Clear(_reached);
            _head = 0;
            _tail = 0;
        }

        public bool Reached(int a, int b, int c) => _reached[Slot(a, b, c)];

        public void Start(int a, int b, int c)
        {
            var slot = Slot(a, b, c);

            if (_reached[slot])
            {
                return;
            }

            _reached[slot] = true;
            _queue[_tail++] = slot;
        }

        public bool Next(out int a, out int b, out int c)
        {
            if (_head == _tail)
            {
                a = 0;
                b = 0;
                c = 0;
                return false;
            }

            var slot = _queue[_head++];

            a = (slot % BlockSide) - Around;
            b = (slot / BlockSide % BlockSide) - Around;
            c = (slot / (BlockSide * BlockSide)) - Around;
            return true;
        }
    }

    /// <summary>
    /// What one thread keeps: the stencils it last worked out of cells that hold a node with
    /// two sides, and the block it works one out in.
    /// </summary>
    /// <remarks>
    /// Two megabytes a thread that has read a volume field beside a thin conductor, made the
    /// first time it does. A cell's stencil is found by a hash of which continuation and which
    /// cell, in a set of four; a fifth cell with the same hash takes the place of the one that
    /// has been there longest, and that one is worked out again when next asked for.
    /// </remarks>
    private sealed class Scratch
    {
        public const int SetBits = 10;
        public const int Ways = 4;
        public const long Empty = -1;

        private const int Sets = 1 << SetBits;
        private const int Slots = Ways * Sets;

        public readonly long[] Keys = new long[Slots];
        public readonly byte[] Next = new byte[Sets];
        public readonly double[] Values = new double[Slots * Stencil];
        public readonly Block Block = new();

        public Scratch()
        {
            Array.Fill(Keys, Empty);
        }
    }
}
