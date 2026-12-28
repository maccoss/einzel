using System.Runtime.CompilerServices;
namespace Einzel.Fields.Solved;

/// <summary>
/// The coarse levels of a V-cycle, built from the fine operator instead of the geometry.
/// </summary>
/// <remarks>
/// <para>
/// The finest level is untouched: it keeps its cut cells and its geometry-driven
/// smoother, because that is where the accuracy comes from and none of it is in
/// question. Everything below is <c>R A P</c>, which never looks at the geometry and so
/// cannot lose it - the failure that limits the rediscretized hierarchy to one or two
/// levels on any device geometry.
/// </para>
/// <para>
/// <b>The scaling is the part that is easy to get wrong, so it is worth stating.</b> The
/// fine equation is <c>-(A phi) = halfH2 * rhs</c>, and restricting it gives
/// <c>-(R A P) e = halfH2 * (R r)</c>. The <c>halfH2</c> that appears is the
/// <em>finest</em> level's, and it stays that way all the way down, because the coarse
/// operator inherited the fine operator's units rather than being rediscretized in its
/// own. A hierarchy that recomputed <c>halfH2</c> per level would be wrong by a factor
/// of four per level and would still converge - to something else.
/// </para>
/// <para>
/// <b>Twenty-seven points is closed under this coarsening.</b> Restriction reaches one
/// fine cell, the operator one more, prolongation one more, so a coarse row reaches at
/// most three fine cells - which is one and a half coarse cells, and therefore one. So
/// every level below the first has the same shape as the first, and the hierarchy needs
/// only one operator type.
/// </para>
/// </remarks>
public sealed class GalerkinHierarchy3D
{
    private readonly GalerkinOperator3D[] _levels;
    private readonly double _halfH2;

    private GalerkinHierarchy3D(GalerkinOperator3D[] levels, double halfH2)
    {
        _levels = levels;
        _halfH2 = halfH2;
    }

    /// <summary>How many coarse levels there are below the finest.</summary>
    public int Levels => _levels.Length;

    /// <summary>The grid of the coarsest level.</summary>
    public Grid3D Coarsest => _levels[^1].Grid;

    /// <summary>Smoothing sweeps taken over the whole hierarchy so far.</summary>
    public long Sweeps { get; private set; }

    /// <summary>Smoothing sweeps before descending and after correcting.</summary>
    private const int PreSmooth = 2;

    /// <summary>Smoothing sweeps after prolongation.</summary>
    private const int PostSmooth = 2;

    /// <summary>Sweeps at the bottom, where there is nowhere further to go.</summary>
    /// <remarks>
    /// A handful rather than the hundreds the rediscretized hierarchy needs, because
    /// this one reaches a small grid, a few dozen nodes, wherever the box is as deep on every
    /// axis. Where it is thin on one the bottom can be thousands, and
    /// <see cref="CoarsestLevel3D"/> finishes what these leave.
    /// </remarks>
    private const int CoarsestSweeps = 24;

    /// <summary>
    /// Builds every coarse level below the first, down to the smallest grid.
    /// </summary>
    /// <param name="first">The first coarse level, formed from the fine operator.</param>
    /// <param name="halfH2">Half the square of the finest cell spacing.</param>
    /// <param name="floor">Stop coarsening at or below this many nodes.</param>
    /// <returns>The hierarchy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="first"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>It takes the first level and not the fine operator</b>, whose stored stencil is the
    /// largest thing a solve holds. A frame that had it and went on to form the deeper levels
    /// would keep it alive with all of them until the method is optimized
    /// (<c>FirstTierMemoryTests</c>).
    /// </para>
    /// <para>
    /// <b>No geometry guard.</b> That is the whole point: the rediscretized hierarchy
    /// has to stop while a coarse cell still resolves the smallest electrode, because
    /// past that the coarse grid is solving a different problem. This one inherits the
    /// electrode through the coefficients, so it descends until the grid runs out.
    /// </para>
    /// </remarks>
    public static GalerkinHierarchy3D Build(GalerkinOperator3D first, double halfH2, int floor = SmallestLevel)
    {
        ArgumentNullException.ThrowIfNull(first);

        var levels = new List<GalerkinOperator3D>(8) { first };

        while (GoesBelow(levels[^1].Grid, floor))
        {
            levels.Add(GalerkinOperator3D.Form(levels[^1], levels[^1].Grid.Coarsen()));
        }

        return new GalerkinHierarchy3D([.. levels], halfH2);
    }

    /// <summary>A level of this many nodes or fewer has none below it.</summary>
    private const int SmallestLevel = 64;

    private static bool GoesBelow(Grid3D grid, int floor) => grid.CanCoarsen && grid.NodeCount > floor;

    /// <summary>The grids <see cref="Build"/> forms levels on, which a memory statement adds up.</summary>
    /// <param name="finest">The solve's own grid, which is none of them.</param>
    /// <returns>Each level's grid in order; empty where the grid cannot coarsen at all.</returns>
    internal static IReadOnlyList<Grid3D> LevelsBelow(Grid3D finest)
    {
        var levels = new List<Grid3D>();

        if (finest.CanCoarsen)
        {
            levels.Add(finest.Coarsen());

            while (GoesBelow(levels[^1], SmallestLevel))
            {
                levels.Add(levels[^1].Coarsen());
            }
        }

        return levels;
    }

    /// <summary>
    /// Restricts a fine residual onto the first coarse level and returns the correction.
    /// </summary>
    /// <param name="residual">The fine residual, in the units the solver stores it.</param>
    /// <param name="fineMask">The fine geometry.</param>
    /// <returns>The correction on the first coarse grid.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public ScalarField3D Correct(ScalarField3D residual, DirichletMask3D fineMask)
    {
        ArgumentNullException.ThrowIfNull(residual);
        ArgumentNullException.ThrowIfNull(fineMask);

        var coarse = _levels[0].Grid;

        return CorrectRestricted(Restrict(residual, residual.Grid, coarse, fineMask));
    }

    /// <summary>The grid of the first coarse level.</summary>
    internal Grid3D Finest => _levels[0].Grid;

    /// <summary>The correction for a residual already carried to the first coarse level.</summary>
    /// <param name="rhs">The restricted residual, which is scaled in place.</param>
    /// <returns>The correction on that level.</returns>
    internal ScalarField3D CorrectRestricted(ScalarField3D rhs)
    {
        // -(A e) = halfH2 * r, so the right-hand side carried down is halfH2 times the
        // restricted residual - with halfH2 the FINEST level's, at every level.
        for (var n = 0; n < rhs.Values.Length; n++)
        {
            rhs.Values[n] *= _halfH2;
        }

        var correction = new ScalarField3D(rhs.Grid);

        Cycle(0, correction, rhs);

        return correction;
    }

    /// <summary>One V-cycle on a level of the hierarchy.</summary>
    private void Cycle(int level, ScalarField3D solution, ScalarField3D rhs)
    {
        var operatorAt = _levels[level];

        for (var sweep = 0; sweep < PreSmooth; sweep++)
        {
            Smooth(operatorAt, solution, rhs);
        }

        Sweeps += PreSmooth;

        if (level == _levels.Length - 1)
        {
            for (var sweep = 0; sweep < CoarsestSweeps; sweep++)
            {
                Smooth(operatorAt, solution, rhs);
            }

            Sweeps += CoarsestSweeps;

            if (operatorAt.Grid.NodeCount > SmallestLevel)
            {
                Sweeps += CoarsestLevel3D.Finish(operatorAt, solution, rhs);
            }

            return;
        }

        var below = _levels[level + 1].Grid;
        var coarseRhs = RestrictedResidual(operatorAt, solution, rhs, below);

        var correction = new ScalarField3D(below);

        Cycle(level + 1, correction, coarseRhs);

        Prolong(correction, solution, operatorAt);

        for (var sweep = 0; sweep < PostSmooth; sweep++)
        {
            Smooth(operatorAt, solution, rhs);
        }

        Sweeps += PostSmooth;
    }

    /// <summary>A level's residual carried to the one below, the residual itself dead on return.</summary>
    /// <remarks>
    /// A frame of its own for the reason the other hierarchy's has one: code not yet optimized
    /// would keep the residual through everything the cycle does below.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ScalarField3D RestrictedResidual(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs, Grid3D below)
    {
        var residual = new ScalarField3D(op.Grid);

        Residual(op, solution, rhs, residual);

        // No halfH2 here: the operator already carries it, so restricting the residual
        // of one Galerkin level onto the next is a plain transfer.
        return Restrict(residual, op.Grid, below, null);
    }

    /// <summary>Gauss-Seidel on a twenty-seven point row, in two passes by parity.</summary>
    /// <remarks>
    /// <para>
    /// <b>Not a red-black sweep, though it is written like one.</b> Two colors decouple a
    /// seven-point stencil, whose six neighbors all have the other parity. A twenty-seven point
    /// row also reads its twelve edge neighbors - offsets with two of the three indices changed -
    /// and those have the node's <em>own</em> parity, so within a pass a node reads nodes the
    /// same pass writes: the ones earlier in the loop already relaxed, the ones later not yet.
    /// The result therefore depends on the order of the loop, and this order - z outermost, then
    /// y, then x - is part of what the solve computes. Taking a pass's planes or rows in another
    /// order gives another iterate (it would still converge, to the same field at the tolerance
    /// and not to the same bits), which <c>ThreadedSweepTests</c> shows by doing it.
    /// </para>
    /// <para>
    /// So it is shared out by a loop that keeps the order of every pair of neighboring rows
    /// (<see cref="SweepThreads.OverRowsInOrder"/>), and gives this loop's bits. Within a row
    /// there is nothing to keep: the two neighbors along x have the other parity.
    /// </para>
    /// </remarks>
    private static void Smooth(GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs)
    {
        var grid = op.Grid;
        var degree = SweepThreads.DegreeFor(grid.NodeCount);

        for (var color = 0; color < 2; color++)
        {
            if (degree > 1)
            {
                SmoothAcrossRows(op, solution, rhs, color, degree);
                continue;
            }

            for (var k = 0; k < grid.CountZ; k++)
            {
                for (var j = 0; j < grid.CountY; j++)
                {
                    SmoothRow(op, solution, rhs, color, j, k);
                }
            }
        }
    }

    /// <summary>One pass of the sweep, its rows shared out in order across threads.</summary>
    /// <remarks>A method of its own because of the lambda; see <see cref="ResidualAcrossRows"/>.</remarks>
    private static void SmoothAcrossRows(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs, int color, int degree) =>
        SweepThreads.OverRowsInOrder(op.Grid, degree, (j, k) => SmoothRow(op, solution, rhs, color, j, k));

    /// <summary>One pass of the sweep along one row.</summary>
    /// <remarks>
    /// The terms are added in the order the coefficients are stored, which is part of the bits. A
    /// zero coefficient is skipped before its neighbor is looked for, and that is also the test
    /// for the edge of the grid (<see cref="GalerkinOperator3D.Coefficients"/>).
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SmoothRow(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs, int color, int j, int k)
    {
        var grid = op.Grid;
        var coefficients = op.Coefficients;
        var values = solution.Values;
        var source = rhs.Values;

        Span<int> step = stackalloc int[GalerkinOperator3D.Entries];
        Steps(grid, step);

        for (var i = (color + j + k) & 1; i < grid.CountX; i += 2)
        {
            var node = grid.Index(i, j, k);
            var row = coefficients.Slice(node * GalerkinOperator3D.Entries, GalerkinOperator3D.Entries);
            var diagonal = row[GalerkinOperator3D.Center];

            // A node with no equation: every fine node it would interpolate
            // onto is fixed, so there is nothing here to solve for.
            if (diagonal == 0.0)
            {
                continue;
            }

            // -(A e) = rhs, so e = -(rhs + off-diagonal terms) / diagonal.
            var sum = source[node];

            for (var entry = 0; entry < row.Length; entry++)
            {
                var coefficient = row[entry];

                if (coefficient == 0.0 || entry == GalerkinOperator3D.Center)
                {
                    continue;
                }

                sum += coefficient * values[node + step[entry]];
            }

            values[node] = -sum / diagonal;
        }
    }

    /// <summary>How far apart in node order a node and each of its neighbors are.</summary>
    private static void Steps(Grid3D grid, Span<int> step)
    {
        for (var entry = 0; entry < step.Length; entry++)
        {
            var (di, dj, dk) = GalerkinOperator3D.Offset(entry);

            step[entry] = di + (grid.CountX * (dj + (grid.CountY * dk)));
        }
    }

    /// <summary>For tests alone: one sweep of a level, as a cycle takes it.</summary>
    internal static void SmoothForTest(GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs) =>
        Smooth(op, solution, rhs);

    /// <summary>The residual of a level, <c>rhs + A solution</c>.</summary>
    /// <param name="op">The level.</param>
    /// <param name="solution">What the operator is applied to.</param>
    /// <param name="rhs">The right-hand side; null for none, which leaves the operator alone.</param>
    /// <param name="into">Where to write it: nothing at a node with no equation.</param>
    internal static void Residual(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D? rhs, ScalarField3D into)
    {
        var grid = op.Grid;

        // Each node is written from the solution alone, so the rows can be taken in any order.
        var degree = SweepThreads.DegreeFor(grid.NodeCount);

        if (degree > 1)
        {
            ResidualAcrossRows(op, solution, rhs, into, degree);
            return;
        }

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                ResidualRow(op, solution, rhs, into, j, k);
            }
        }
    }

    /// <summary>The residual, its rows shared out across threads.</summary>
    /// <remarks>
    /// A method of its own because of the lambda, whose captures are allocated when the method
    /// holding it is entered: the loop on one thread must allocate nothing.
    /// </remarks>
    private static void ResidualAcrossRows(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D? rhs, ScalarField3D into, int degree) =>
        SweepThreads.OverRows(op.Grid, degree, (j, k) => ResidualRow(op, solution, rhs, into, j, k));

    /// <summary>The residual along one row.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ResidualRow(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D? rhs, ScalarField3D into, int j, int k)
    {
        var grid = op.Grid;
        var coefficients = op.Coefficients;
        var values = solution.Values;
        var source = rhs is null ? default : rhs.Values;
        var written = into.Values;

        Span<int> step = stackalloc int[GalerkinOperator3D.Entries];
        Steps(grid, step);

        for (var i = 0; i < grid.CountX; i++)
        {
            var node = grid.Index(i, j, k);
            var row = coefficients.Slice(node * GalerkinOperator3D.Entries, GalerkinOperator3D.Entries);

            if (row[GalerkinOperator3D.Center] == 0.0)
            {
                written[node] = 0.0;
                continue;
            }

            var applied = 0.0;

            for (var entry = 0; entry < row.Length; entry++)
            {
                var coefficient = row[entry];

                if (coefficient == 0.0)
                {
                    continue;
                }

                applied += coefficient * values[node + step[entry]];
            }

            // r = rhs - (-(A e)) = rhs + A e.
            written[node] = source.IsEmpty ? applied : source[node] + applied;
        }
    }

    /// <summary>
    /// Full-weighting restriction, the same one the coarse operator was formed with.
    /// </summary>
    /// <remarks>
    /// Written here rather than reused from the solver because it must match
    /// <c>GalerkinOperator3D</c>'s restriction exactly - the same support, the same
    /// weights, the same treatment of fixed nodes and edges. A residual transferred by
    /// one operator into a matrix formed with another is a mismatch that shows up as
    /// slow convergence rather than as a failure.
    /// </remarks>
    private static ScalarField3D Restrict(
        ScalarField3D residual, Grid3D fine, Grid3D coarse, DirichletMask3D? fineMask)
    {
        var result = new ScalarField3D(coarse);

        // Decided on the grid that is read, which is the larger: each coarse node is written
        // from the fine residual alone.
        var degree = SweepThreads.DegreeFor(fine.NodeCount);

        if (degree > 1)
        {
            RestrictAcrossRows(residual, fine, coarse, fineMask, result, degree);
            return result;
        }

        for (var ck = 0; ck < coarse.CountZ; ck++)
        {
            for (var cj = 0; cj < coarse.CountY; cj++)
            {
                RestrictRow(residual, fine, coarse, fineMask, result, cj, ck);
            }
        }

        return result;
    }

    /// <summary>The restriction, its coarse rows shared out across threads.</summary>
    private static void RestrictAcrossRows(
        ScalarField3D residual,
        Grid3D fine,
        Grid3D coarse,
        DirichletMask3D? fineMask,
        ScalarField3D result,
        int degree) =>
        SweepThreads.OverRows(
            coarse, degree, (cj, ck) => RestrictRow(residual, fine, coarse, fineMask, result, cj, ck));

    /// <summary>Restricts onto one row of the coarse grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void RestrictRow(
        ScalarField3D residual,
        Grid3D fine,
        Grid3D coarse,
        DirichletMask3D? fineMask,
        ScalarField3D result,
        int cj,
        int ck)
    {
        for (var ci = 0; ci < coarse.CountX; ci++)
        {
            var total = 0.0;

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
                            || fi >= fine.CountX || fj >= fine.CountY || fk >= fine.CountZ)
                        {
                            continue;
                        }

                        if (fineMask is not null && fineMask.IsFixed(fi, fj, fk))
                        {
                            continue;
                        }

                        var weight = Weight(di) * Weight(dj) * Weight(dk) / 8.0;

                        total += weight * residual[fi, fj, fk];
                    }
                }
            }

            result[ci, cj, ck] = total;
        }
    }

    /// <summary>Trilinear prolongation onto a Galerkin level.</summary>
    private static void Prolong(
        ScalarField3D correction, ScalarField3D solution, GalerkinOperator3D op)
    {
        var fine = op.Grid;

        // Each node is added to once, from the correction alone.
        var degree = SweepThreads.DegreeFor(fine.NodeCount);

        if (degree > 1)
        {
            ProlongAcrossRows(correction, solution, op, degree);
            return;
        }

        for (var k = 0; k < fine.CountZ; k++)
        {
            for (var j = 0; j < fine.CountY; j++)
            {
                ProlongRow(correction, solution, op, j, k);
            }
        }
    }

    /// <summary>The prolongation, its rows shared out across threads.</summary>
    private static void ProlongAcrossRows(
        ScalarField3D correction, ScalarField3D solution, GalerkinOperator3D op, int degree) =>
        SweepThreads.OverRows(op.Grid, degree, (j, k) => ProlongRow(correction, solution, op, j, k));

    /// <summary>Adds the correction along one row of a Galerkin level.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ProlongRow(
        ScalarField3D correction, ScalarField3D solution, GalerkinOperator3D op, int j, int k)
    {
        var fine = op.Grid;
        var coarse = correction.Grid;

        for (var i = 0; i < fine.CountX; i++)
        {
            if (op.Diagonal(fine.Index(i, j, k)) == 0.0)
            {
                continue;
            }

            solution[i, j, k] += Sample(correction, coarse, i, j, k);
        }
    }

    /// <summary>
    /// Prolongs a fine field onto the finest grid, where the mask decides what is free.
    /// </summary>
    /// <param name="correction">The correction on the first coarse level.</param>
    /// <param name="potential">The field to add it to.</param>
    /// <param name="mask">The fine geometry.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public static void Apply(
        ScalarField3D correction, ScalarField3D potential, DirichletMask3D mask)
    {
        ArgumentNullException.ThrowIfNull(correction);
        ArgumentNullException.ThrowIfNull(potential);
        ArgumentNullException.ThrowIfNull(mask);

        var fine = mask.Grid;

        // Each node is added to once, from the correction alone.
        var degree = SweepThreads.DegreeFor(fine.NodeCount);

        if (degree > 1)
        {
            ApplyAcrossRows(correction, potential, mask, degree);
            return;
        }

        for (var k = 0; k < fine.CountZ; k++)
        {
            for (var j = 0; j < fine.CountY; j++)
            {
                ApplyRow(correction, potential, mask, j, k);
            }
        }
    }

    /// <summary>The correction onto the finest grid, its rows shared out across threads.</summary>
    private static void ApplyAcrossRows(
        ScalarField3D correction, ScalarField3D potential, DirichletMask3D mask, int degree) =>
        SweepThreads.OverRows(mask.Grid, degree, (j, k) => ApplyRow(correction, potential, mask, j, k));

    /// <summary>Adds the correction along one row of the finest grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ApplyRow(
        ScalarField3D correction, ScalarField3D potential, DirichletMask3D mask, int j, int k)
    {
        var fine = mask.Grid;
        var coarse = correction.Grid;

        for (var i = 0; i < fine.CountX; i++)
        {
            if (mask.IsFixed(i, j, k))
            {
                continue;
            }

            potential[i, j, k] += Sample(correction, coarse, i, j, k);
        }
    }

    private static double Sample(ScalarField3D correction, Grid3D coarse, int i, int j, int k)
    {
        var total = 0.0;

        for (var dk = -1; dk <= 1; dk++)
        {
            for (var dj = -1; dj <= 1; dj++)
            {
                for (var di = -1; di <= 1; di++)
                {
                    // The coarse nodes whose prolongation reaches this fine node are
                    // those at (i - di)/2 with the offset even, which is the same
                    // parity argument the operator's own restriction uses.
                    var ci = i - di;
                    var cj = j - dj;
                    var ck = k - dk;

                    if ((ci & 1) != 0 || (cj & 1) != 0 || (ck & 1) != 0)
                    {
                        continue;
                    }

                    ci /= 2;
                    cj /= 2;
                    ck /= 2;

                    if (ci < 0 || cj < 0 || ck < 0
                        || ci >= coarse.CountX || cj >= coarse.CountY || ck >= coarse.CountZ)
                    {
                        continue;
                    }

                    total += Weight(di) * Weight(dj) * Weight(dk) * correction[ci, cj, ck];
                }
            }
        }

        return total;
    }

    private static double Weight(int offset) => offset == 0 ? 1.0 : 0.5;
}
