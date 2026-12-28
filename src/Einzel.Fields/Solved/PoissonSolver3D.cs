using System.Runtime.CompilerServices;

using Einzel.Compute;

namespace Einzel.Fields.Solved;

/// <summary>
/// Laplace's equation on a three-dimensional grid, by geometric multigrid.
/// </summary>
/// <remarks>
/// <para>
/// The same machine as the two-dimensional solver and the same reasons for each
/// part: red-black Gauss-Seidel so a sweep is order-independent, full-weighting
/// restriction and trilinear prolongation so the transfer operators are adjoint,
/// and V-cycles so the iteration count does not grow with the mesh.
/// </para>
/// <para>
/// The stencil is Shortley-Weller on six arms rather than four, written in cell
/// units so its coefficients stay of order one at any spacing, and it reduces
/// exactly to the seven-point formula where nothing is cut.
/// </para>
/// <para>
/// Coarse levels are rebuilt from geometry rather than projected down, and they
/// are <em>node-aligned</em> rather than sub-cell. That division is what makes
/// interior electrodes work: accuracy comes from the finest level, where the cuts
/// are, and acceleration from the levels below, where a cut would produce arms a
/// thousandth of a cell long and an operator that is ill-conditioned rather than
/// merely coarse. A charged sphere went from 13 seconds with no coarsening to 783
/// milliseconds with it, at the same answer to the digit.
/// </para>
/// <para>
/// The values a coarse mask carries do not matter, only which nodes it fixes: a
/// V-cycle solves for the error, whose Dirichlet data is zero, and the correction
/// array starts at zero and is never seeded from the mask. So a coarse level that
/// merges two differently-driven electrodes is crude, not wrong. What is not
/// allowed is a coarse cell larger than the electrode itself - that is a different
/// problem rather than a coarser one, and its correction points elsewhere.
/// </para>
/// </remarks>
public static class PoissonSolver3D
{
    /// <summary>Solves for the potential.</summary>
    /// <param name="mask">Fixed nodes, cuts and face conditions.</param>
    /// <param name="tolerance">Relative residual to reach.</param>
    /// <param name="maximumCycles">Cycle ceiling.</param>
    /// <param name="coarsen">
    /// Rebuilds the mask on a coarser grid from the geometry. Supplying it is what
    /// lets a solve with interior electrodes coarsen at all.
    /// </param>
    /// <param name="source">
    /// The right-hand side of <c>grad^2 phi = source</c>, or null for Laplace. A
    /// charge density enters as <c>-rho / epsilon0</c>.
    /// </param>
    /// <param name="initialGuess">A starting field, or null for zeros.</param>
    /// <param name="galerkin">
    /// Whether to build the coarse levels from the fine operator rather than from the
    /// geometry, or null to decide from the geometry - which is the usual case.
    /// </param>
    /// <param name="nearby">
    /// A potential at every node to start from, carried to the residual a solve from nothing
    /// would have to reach and not to one relative to its own, which is small where the start is
    /// good; or null. Not with <paramref name="initialGuess"/>.
    /// </param>
    /// <returns>The potential, and how the solve went.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="mask"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The tolerance or the cycle ceiling is not positive.</exception>
    public static (ScalarField3D Potential, SolveReport Report) Solve(
        DirichletMask3D mask,
        double tolerance = 1e-10,
        int maximumCycles = 200,
        Func<Grid3D, DirichletMask3D>? coarsen = null,
        ScalarField3D? initialGuess = null,
        ScalarField3D? source = null,
        bool? galerkin = null,
        double[]? nearby = null)
    {
        ArgumentNullException.ThrowIfNull(mask);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tolerance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCycles);

        var grid = mask.Grid;
        var potential = initialGuess?.Clone() ?? new ScalarField3D(grid);

        potential.LowerX = mask.LowerX;
        potential.UpperX = mask.UpperX;
        potential.LowerY = mask.LowerY;
        potential.UpperY = mask.UpperY;
        potential.LowerZ = mask.LowerZ;
        potential.UpperZ = mask.UpperZ;

        mask.ApplyTo(potential);

        // Laplace when nothing is given, Poisson when something is. Same argument as
        // in two dimensions: the cycle already carries a right-hand side, and the
        // coarse levels receive the restricted residual whatever the fine source is.
        // The convention the residual fixes is grad^2 phi = source, so a charge
        // density enters as -rho/epsilon0.
        var rightHandSide = source ?? new ScalarField3D(grid);

        if (source is not null
            && (source.Grid.CountX != grid.CountX
                || source.Grid.CountY != grid.CountY
                || source.Grid.CountZ != grid.CountZ))
        {
            throw new ArgumentException(
                "the source is on a different grid from the mask, so its values do not "
                + "correspond to the nodes being solved",
                nameof(source));
        }
        var residual = new ScalarField3D(grid);

        var initial = Residual(potential, rightHandSide, mask, residual);

        if (initial == 0.0)
        {
            return (potential, new SolveReport(true, 0, 0.0, 0.0, 0.0)
            {
                CoarsestNodes = grid.NodeCount,
                Warnings = WithinAppliedRange(mask, potential, source, 0.0),
            });
        }

        var starting = initial;

        if (nearby is not null)
        {
            nearby.CopyTo(potential.Values);
            mask.ApplyTo(potential);
            starting = Residual(potential, rightHandSide, mask, residual);
        }

        using (var card = CardSolve.Begin(mask, potential, source))
        {
            try
            {
                var solved = Iterate(potential, rightHandSide, source, mask, residual, initial, starting, tolerance, maximumCycles, coarsen, galerkin, card);

                if (card is not null)
                {
                    ComputeLedger.Note(card.Card.Name);
                }

                return solved;
            }
            catch (GraphicsCardException problem) when (card is not null)
            {
                CardSolve.Failed(card.Card, problem);
            }
        }

        // The card failed part of the way through. The potential is still the one it was sent.
        return Iterate(potential, rightHandSide, source, mask, residual, initial, starting, tolerance, maximumCycles, coarsen, galerkin, card: null);
    }

    /// <summary>Cycles until the residual meets its tolerance or stops falling.</summary>
    /// <remarks>
    /// <b>One loop wherever the finest level is.</b> Each step asks whether that level is on a
    /// card and does it there if so; what is decided from the steps is decided here, once. The
    /// norm is always added up here, in node order, because a sum in another order is another
    /// number and this one decides when to stop.
    /// </remarks>
    private static (ScalarField3D Potential, SolveReport Report) Iterate(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        ScalarField3D? source,
        DirichletMask3D mask,
        ScalarField3D residual,
        double initial,
        double starting,
        double tolerance,
        int maximumCycles,
        Func<Grid3D, DirichletMask3D>? coarsen,
        bool? galerkin,
        CardSolve? card)
    {
        var current = starting;
        var cycles = 0;
        var stalled = 0;
        var work = new CycleWork();

        // Built once, not per cycle: the operator does not change while the solve runs,
        // and forming it is the expensive part of using it. Not at all where the start already
        // meets the tolerance, as in a sweep of something the field does not depend on.
        var hierarchy = current > tolerance * initial && (galerkin ?? WorthGalerkin(mask))
            ? FormHierarchy(mask)
            : null;

        var switched = false;
        var budget = maximumCycles;

        while (true)
        {
            while (cycles < budget && current > tolerance * initial)
            {
                if (hierarchy is null)
                {
                    Cycle(potential, rightHandSide, mask, coarsen, work, 0, card);
                }
                else
                {
                    GalerkinCycle(potential, rightHandSide, mask, hierarchy, work, residual, card);
                }

                cycles++;

                var next = Residual(potential, rightHandSide, mask, residual, card);

                if (next >= current)
                {
                    stalled++;

                    // Three cycles without progress, not one. A V-cycle on a geometry
                    // with sub-cell surfaces can spend a cycle going sideways and then
                    // resume; stopping at the first one turns a slow solve into a wrong
                    // answer, which is much the worse failure of the two.
                    if (stalled >= 3)
                    {
                        current = next;
                        break;
                    }
                }
                else
                {
                    stalled = 0;
                }

                current = next;
            }

            // The hierarchy rebuilt from the geometry is the cheap one and is tried first where
            // its bottom is small. Where it fails - stalls, or runs out of cycles - the one built
            // from the fine operator finishes the solve from where this one stopped, with a cycle
            // budget of its own. Only where the choice was the solver's: a caller that asked for
            // one hierarchy by name gets that one's answer. A grid that cannot coarsen has no
            // other to finish on, and would come round here for ever.
            if (current <= tolerance * initial || hierarchy is not null || galerkin is not null || !mask.Grid.CanCoarsen)
            {
                break;
            }

            hierarchy = FormHierarchy(mask);

            switched = true;
            stalled = 0;
            budget = cycles + maximumCycles;
        }

        if (card is not null)
        {
            // By way of the residual, which has served its purpose: a card that fails part of the
            // way through this must leave the potential as the solve began with it.
            card.Read(residual);
            residual.Values.CopyTo(potential.Values);
        }

        var factor = cycles > 0 ? Math.Pow(current / starting, 1.0 / cycles) : 0.0;

        return (
            potential,
            new SolveReport(current <= tolerance * initial, cycles, initial, current, factor)
            {
                Levels = hierarchy?.Levels ?? work.Levels,
                Sweeps = work.Sweeps + (hierarchy?.Sweeps ?? 0L),
                CoarsestNodes = cycles == 0
                    ? mask.Grid.NodeCount
                    : hierarchy is null ? work.CoarsestNodes : hierarchy.Coarsest.NodeCount,
                Galerkin = hierarchy is not null,
                SwitchedHierarchy = switched,
                Device = card?.Card.Name,
                Warnings = WithinAppliedRange(mask, potential, source, current / initial),
            });
    }

    /// <summary>
    /// Asks the maximum principle of a finished solve, where it applies.
    /// </summary>
    /// <returns>One validity violation, or nothing.</returns>
    /// <remarks>
    /// Only without a source, as in two dimensions: the particle-in-cell solve has a charge
    /// density in it, and a potential above everything on its boundary is what that means.
    /// </remarks>
    private static IReadOnlyList<Core.Results.ValidityWarning> WithinAppliedRange(
        DirichletMask3D mask, ScalarField3D potential, ScalarField3D? source, double residualRatio)
    {
        if (source is not null)
        {
            return [];
        }

        MaximumPrinciple.DisturbForTest.Value?.Invoke(potential.Values);

        return MaximumPrinciple.Warnings(MaximumPrinciple.Check(mask, potential, residualRatio));
    }

    /// <summary>
    /// What a solve did, as opposed to how many cycles it took to do it.
    /// </summary>
    /// <remarks>
    /// Threaded through the recursion rather than derived afterwards, because how far
    /// a cycle descends depends on the geometry at every level and there is no way to
    /// work it out from the outside without repeating the decision - and a second
    /// implementation of a decision is a second decision.
    /// </remarks>
    private sealed class CycleWork
    {
        public int Levels { get; set; }

        public long Sweeps { get; set; }

        public long CoarsestNodes { get; set; }
    }

    /// <summary>Smoothing sweeps before coarsening and after correcting.</summary>
    private const int PreSmooth = 2;

    /// <summary>Smoothing sweeps after prolongation.</summary>
    private const int PostSmooth = 2;

    /// <summary>Sweeps allowed at the level a V-cycle stops descending from.</summary>
    private const int CoarsestSweeps = 400;

    /// <summary>
    /// Solves the level a V-cycle stops descending from, rather than smoothing it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Textbook multigrid stops at a grid small enough that a handful of sweeps is
    /// effectively exact. This one does not always get there: an interior electrode
    /// stops the descent while the grid may still be thousands of nodes, and a few
    /// sweeps on that is not a solve - it is a guess, and a guess prolonged back is
    /// a correction pointing somewhere unhelpful.
    /// </para>
    /// <para>
    /// That cost a real failure. With eight sweeps at the bottom, a charged sphere
    /// in a grounded box reached 137 V of 100 applied and its error grew with
    /// refinement; the same geometry with no coarsening at all was correct to 2.7 V.
    /// The fine operator was never wrong. The bottom of the hierarchy was.
    /// </para>
    /// </remarks>
    /// <summary>Relaxes the bottom level, and returns how many sweeps that took.</summary>
    /// <remarks>
    /// The sweep count is returned rather than discarded because on a geometry that
    /// cannot coarsen this <em>is</em> the solve: the whole V-cycle reduces to this
    /// call on the finest grid, and a "cycle" that reports as one unit of work is
    /// several hundred sweeps over the full mesh.
    /// </remarks>
    private static int SolveCoarsest(
        ScalarField3D potential, ScalarField3D rightHandSide, DirichletMask3D mask, CardSolve? card)
    {
        var scratch = new ScalarField3D(mask.Grid);

        var initial = Residual(potential, rightHandSide, mask, scratch, card);

        if (initial == 0.0)
        {
            return 0;
        }

        for (var sweep = 0; sweep < CoarsestSweeps; sweep++)
        {
            Smooth(potential, rightHandSide, mask, card);

            // Checked every few sweeps rather than every one: a residual sweep costs
            // about what a smoothing sweep does, and doubling the price of the
            // bottom level to stop a little earlier is not a trade worth making.
            if (sweep % 8 == 7 && Residual(potential, rightHandSide, mask, scratch, card) <= 1e-3 * initial)
            {
                return sweep + 1;
            }
        }

        return CoarsestSweeps;
    }

    /// <summary>
    /// Whether a coarse level would still represent the geometry, or merely record
    /// that it once existed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An electrode occupies a fixed physical size, so every coarsening halves its
    /// extent in each direction - and in three dimensions it loses seven eighths of
    /// its nodes per level rather than three quarters. Past the point where a cell
    /// is bigger than the electrode, the coarse grid is solving a different problem,
    /// and its correction prolonged back drives the iteration apart: a 3 mm sphere
    /// taken down to 12 mm cells sent the potential to 145 V of 100 applied, which
    /// the maximum principle caught and nothing else would have.
    /// </para>
    /// <para>
    /// The test is on the physical size, not on how many nodes are left. A node
    /// count stays positive long after a level has stopped representing anything -
    /// on the finest level because cut links keep recording the surface at any
    /// spacing, and on a coarse level because an electrode too small to rasterize
    /// is pinned to its nearest node rather than allowed to vanish.
    /// </para>
    /// <para>
    /// Against the <em>coarsest</em> of the three spacings, not the finest. Each
    /// axis rounds its own interval count up to a power of two, so a 2:1 aspect is
    /// ordinary rather than exceptional; asking the finest axis let the shipped
    /// segmented quadrupole descend to a level whose z cell was 4.875 mm against a
    /// 4.587 mm rod radius, which is exactly the condition this guard exists to
    /// refuse.
    /// </para>
    /// </remarks>
    private static bool Representable(Grid3D coarse, DirichletMask3D mask) =>
        Representable(coarse, mask.SmallestFeature, mask.InteriorFixedCount > 0);

    /// <summary>The same test, on what a mask records rather than on the mask itself.</summary>
    /// <remarks>
    /// Split out so that <see cref="UsesGalerkin"/> can ask it of a geometry that has not
    /// been rasterized, and so that there is one statement of the rule rather than two.
    /// </remarks>
    private static bool Representable(Grid3D coarse, double smallestFeature, bool interiorElectrodes) =>
        !interiorElectrodes
        || double.IsPositiveInfinity(smallestFeature)
        || coarse.MaximumSpacing <= ResolvedBy * smallestFeature;

    /// <summary>
    /// How well a coarse level must still resolve an electrode to be worth
    /// descending to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One: a level may coarsen while a cell is no larger than the electrode, and
    /// not past it. That is the physical statement - below it the level is a cruder
    /// version of the same problem, above it a different one - and it is only usable
    /// because coarse levels are node-aligned. It was a quarter while they carried
    /// cuts, because a sub-cell surface on a coarse grid is ill-conditioned and the
    /// only defense was to barely coarsen at all; a charged sphere reached 137 V of
    /// 100 applied through two such levels.
    /// </para>
    /// <para>
    /// The real fix is still Galerkin coarsening or operator-dependent
    /// interpolation - building the coarse operator from the fine one rather than
    /// from the geometry again - which would remove this guard rather than tune it,
    /// and is the same fix the two-dimensional solver has been waiting for.
    /// </para>
    /// </remarks>
    private const double ResolvedBy = 1.0;

    /// <summary>
    /// Whether to form the coarse levels from the fine operator rather than from the geometry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Wherever there is metal inside the box.</b> A coarse level rebuilt from the geometry
    /// solves for slightly different conductors, and how much that costs is not something the
    /// geometry says beforehand: at 4.3 million nodes the segmented quadrupole took 72 cycles
    /// where the levels formed from the fine operator take 7, a block in a box 67 against 11,
    /// a ball beside it 61 against 10 - and at another cell size 14, or 28. No solve on the
    /// levels formed from the operator took more than 15, short of a rail thousands of cells long.
    /// </para>
    /// <para>
    /// <b>It used to be asked only where the other could not reach a small bottom level</b>, a
    /// rule measured when forming the operator held the whole fine stencil, on one thread: a
    /// sphere at 65 nodes a side lost by it, 1.7 s against 1.1. It now holds a few planes of it,
    /// and what is left against it is memory, 73 bytes a node against 49.
    /// </para>
    /// <para>
    /// A box with nothing in it coarsens to the same problem exactly, and there the levels
    /// rebuilt from the geometry are the cheaper and as quick.
    /// </para>
    /// </remarks>
    private static bool WorthGalerkin(DirichletMask3D mask) =>
        !RebuiltFirstForTest.Value
        && UsesGalerkin(mask.Grid, mask.SmallestFeature, mask.InteriorFixedCount > 0 || mask.Cuts is { CutCount: > 0 });

    /// <summary>
    /// For tests alone: starts a solve left to choose on the levels rebuilt from the geometry, so
    /// that what happens where those fail can be seen on a geometry they are known to fail on.
    /// </summary>
    internal static readonly AsyncLocal<bool> RebuiltFirstForTest = new();

    /// <summary>
    /// Whether a solve over this grid will build its coarse levels by Galerkin, decided
    /// from what the geometry declares rather than from a rasterized mask.
    /// </summary>
    /// <param name="grid">The finest grid.</param>
    /// <param name="smallestFeature">
    /// The smallest half-extent of any interior electrode, in meters; positive infinity
    /// when there is none. <see cref="DirichletMask3D.SmallestFeature"/> is set from the
    /// same quantity, the electrodes' characteristic sizes.
    /// </param>
    /// <param name="interiorElectrodes">
    /// Whether any electrode fixes a node away from the domain faces or cuts an arm. A caller
    /// that has not rasterized passes <see langword="true"/> whenever the geometry has
    /// electrodes, which is wrong only where every one of them misses the mesh altogether.
    /// </param>
    /// <returns><see langword="true"/> when the solve will take the Galerkin hierarchy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>Public because what a solve costs depends on it, and the cost has to be known
    /// before the solve.</b> The two hierarchies hold different amounts at their peak - the
    /// Galerkin one stores twenty-seven coefficients a node of every coarse level, the
    /// rediscretized one none - so <c>einzel estimate</c>
    /// cannot say what memory a volume solve needs without knowing which it will take.
    /// Answering that with a second copy of this rule would be a second decision, and the
    /// two would part company the first time either was tuned.
    /// </para>
    /// <para>
    /// <see cref="Solve"/> calls this with the mask's own record of both quantities, so
    /// the answer here and the choice there are the same function of the same inputs.
    /// </para>
    /// </remarks>
    public static bool UsesGalerkin(Grid3D grid, double smallestFeature, bool interiorElectrodes)
    {
        ArgumentNullException.ThrowIfNull(grid);

        if (!grid.CanCoarsen || interiorElectrodes)
        {
            return grid.CanCoarsen;
        }

        var levels = RediscretizedLevels(grid, smallestFeature, interiorElectrodes);

        return (levels.Count > 0 ? levels[^1] : grid).NodeCount > RediscretizedBottomLimit;
    }

    /// <summary>
    /// The coarse grids the rediscretized hierarchy descends through, below the finest.
    /// </summary>
    /// <param name="grid">The finest grid.</param>
    /// <param name="smallestFeature">As for <see cref="UsesGalerkin"/>.</param>
    /// <param name="interiorElectrodes">As for <see cref="UsesGalerkin"/>.</param>
    /// <returns>Each level a V-cycle builds below the finest, in order; empty when it builds none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is null.</exception>
    /// <remarks>
    /// The descent <see cref="UsesGalerkin"/> decides from, and what a memory statement sums
    /// over: every level exists at once at the bottom of a V-cycle, and each is the size its
    /// grid really is - which is more than an eighth of the one above, by a node an axis, and
    /// much more on a thin axis.
    /// </remarks>
    public static IReadOnlyList<Grid3D> RediscretizedLevels(
        Grid3D grid, double smallestFeature, bool interiorElectrodes)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var levels = new List<Grid3D>();

        for (var at = grid; at.CanCoarsen && Representable(at.Coarsen(), smallestFeature, interiorElectrodes);)
        {
            at = at.Coarsen();
            levels.Add(at);
        }

        return levels;
    }

    /// <summary>
    /// How many nodes the rediscretized hierarchy may leave at the bottom before the
    /// Galerkin one is worth its assembly.
    /// </summary>
    /// <remarks>
    /// Twenty thousand: above it the bottom level is relaxed by up to four hundred
    /// sweeps over a grid that does not shrink when the mesh is refined, which is the
    /// cost multigrid exists to remove. Below it the bottom solve is a few million node
    /// updates and the cheaper hierarchy wins.
    /// </remarks>
    private const int RediscretizedBottomLimit = 20_000;

    /// <summary>
    /// One V-cycle whose finest level is the geometry and whose coarse levels are not.
    /// </summary>
    /// <remarks>
    /// <b>The finest level is untouched</b>: it smooths against the mask, with its cut
    /// cells, exactly as it always did - that is where the accuracy comes from and none
    /// of it is in question here. What changes is only what happens below, and the
    /// change is that the coarse problem is the same problem coarsened rather than a
    /// different one rediscretized.
    /// </remarks>
    private static void GalerkinCycle(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        GalerkinHierarchy3D hierarchy,
        CycleWork work,
        ScalarField3D residual,
        CardSolve? card)
    {
        for (var sweep = 0; sweep < PreSmooth; sweep++)
        {
            Smooth(potential, rightHandSide, mask, card);
        }

        work.Sweeps += PreSmooth;

        if (card is null)
        {
            // Into the solve's own residual field, which nothing reads until it is worked out
            // again after the cycle: one of the cycle's own was eight bytes a node more.
            Residual(potential, rightHandSide, mask, residual);

            ScalarField3D correction;

            using (PhaseClock.Time("coarse-correction"))
            {
                correction = hierarchy.Correct(residual, mask);
            }

            GalerkinHierarchy3D.Apply(correction, potential, mask);
        }
        else
        {
            var restricted = card.Restricted(hierarchy.Finest, averaged: false);

            using (PhaseClock.Time("coarse-correction"))
            {
                card.Correct(hierarchy.CorrectRestricted(restricted), averaged: false);
            }
        }

        for (var sweep = 0; sweep < PostSmooth; sweep++)
        {
            Smooth(potential, rightHandSide, mask, card);
        }

        work.Sweeps += PostSmooth;
    }

    /// <summary>The coarse levels formed from the fine operator, timed as a phase.</summary>
    /// <param name="mask">The fine geometry.</param>
    /// <returns>The hierarchy, or null where the grid cannot coarsen at all.</returns>
    private static GalerkinHierarchy3D? FormHierarchy(DirichletMask3D mask)
    {
        using var timed = PhaseClock.Time("coarse-operators");

        return mask.Grid.CanCoarsen
            ? GalerkinHierarchy3D.Build(
                FirstCoarseLevel(mask),
                0.5 * mask.Grid.SpacingX * mask.Grid.SpacingX)
            : null;
    }

    /// <summary>The first coarse level, formed from a few planes of the fine stencil at a time.</summary>
    /// <param name="mask">The fine geometry.</param>
    /// <returns>The level.</returns>
    /// <remarks>
    /// A frame of its own, so that those planes are dead before the deeper
    /// levels are formed, whichever tier the code has reached.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static GalerkinOperator3D FirstCoarseLevel(DirichletMask3D mask) =>
        GalerkinOperator3D.Form(mask, mask.Grid.Coarsen());

    private static void Cycle(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        Func<Grid3D, DirichletMask3D>? coarsen,
        CycleWork work,
        int depth,
        CardSolve? card)
    {
        var grid = mask.Grid;

        for (var sweep = 0; sweep < PreSmooth; sweep++)
        {
            Smooth(potential, rightHandSide, mask, card);
        }

        work.Sweeps += PreSmooth;

        if (!grid.CanCoarsen || !Representable(grid.Coarsen(), mask))
        {
            work.Levels = Math.Max(work.Levels, depth);
            work.CoarsestNodes = grid.NodeCount;
            work.Sweeps += SolveCoarsest(potential, rightHandSide, mask, card);
            return;
        }

        var correction = Correction(potential, rightHandSide, mask, coarsen, work, depth, card);

        if (card is null)
        {
            Prolong(correction, potential, mask);
        }
        else
        {
            card.Correct(correction, averaged: true);
        }

        for (var sweep = 0; sweep < PostSmooth; sweep++)
        {
            Smooth(potential, rightHandSide, mask, card);
        }

        work.Sweeps += PostSmooth;
    }

    /// <summary>
    /// The coarse-grid correction for one level of <see cref="Cycle"/>, in a frame of its own.
    /// </summary>
    /// <remarks>
    /// A frame of its own so the coarse level's arrays are gone by the time this level
    /// prolongs and smooths, whichever tier of the JIT is running; see
    /// <see cref="PoissonSolver2D"/>'s <c>Correction</c>. The frame that matters for the peak is
    /// <see cref="RestrictedResidual"/>'s, which makes the fine residual dead before the
    /// recursion starts: inlined back, a first-tier sphere reads 47.94 bytes a node against
    /// 45.25, while inlining this one back changes nothing. <c>FirstTierMemoryTests</c> guards it.
    /// </remarks>
    private static ScalarField3D Correction(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        Func<Grid3D, DirichletMask3D>? coarsen,
        CycleWork work,
        int depth,
        CardSolve? card)
    {
        var coarseGrid = mask.Grid.Coarsen();
        var coarseMask = coarsen?.Invoke(coarseGrid) ?? Project(mask, coarseGrid);

        var coarseResidual = card is null
            ? RestrictedResidual(potential, rightHandSide, mask, coarseGrid, coarseMask)
            : RestrictedFrom(card, coarseGrid, coarseMask);
        var correction = new ScalarField3D(coarseGrid);

        Cycle(
            correction,
            coarseResidual,
            coarseMask,
            coarsen is null ? null : g => coarsen(g),
            work,
            depth + 1,
            card: null);

        return correction;
    }

    /// <summary>The residual a card holds, on the level below, with nothing at the nodes held there.</summary>
    private static ScalarField3D RestrictedFrom(CardSolve card, Grid3D coarseGrid, DirichletMask3D coarseMask)
    {
        var restricted = card.Restricted(coarseGrid, averaged: true);
        var values = restricted.Values;

        for (var node = 0; node < values.Length; node++)
        {
            if (coarseMask.IsFixedAt(node))
            {
                values[node] = 0.0;
            }
        }

        return restricted;
    }

    /// <summary>The fine residual restricted onto the coarse grid, the fine residual dead on return.</summary>
    private static ScalarField3D RestrictedResidual(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        Grid3D coarseGrid,
        DirichletMask3D coarseMask)
    {
        var residual = new ScalarField3D(mask.Grid);
        Residual(potential, rightHandSide, mask, residual);

        return Restrict(residual, coarseGrid, coarseMask);
    }

    private static void Smooth(
        ScalarField3D potential, ScalarField3D rightHandSide, DirichletMask3D mask, CardSolve? card = null)
    {
        if (card is not null)
        {
            card.Smooth();
            return;
        }

        var grid = mask.Grid;
        var halfH2 = 0.5 * grid.SpacingX * grid.SpacingX;

        var aspectY = (grid.SpacingX / grid.SpacingY) * (grid.SpacingX / grid.SpacingY);
        var aspectZ = (grid.SpacingX / grid.SpacingZ) * (grid.SpacingX / grid.SpacingZ);

        var degree = SweepThreads.DegreeFor(grid.NodeCount);

        // Red-black so a sweep does not depend on the order nodes are visited in,
        // which is what makes the smoother the same on one thread as on many: a node of
        // one color reads only nodes of the other, through its six arms, so the rows of a
        // color can be relaxed in any order, or at once.
        for (var color = 0; color < 2; color++)
        {
            if (degree > 1)
            {
                SmoothAcrossRows(potential, rightHandSide, mask, color, halfH2, aspectY, aspectZ, degree);
                continue;
            }

            for (var k = 0; k < grid.CountZ; k++)
            {
                for (var j = 0; j < grid.CountY; j++)
                {
                    SmoothRow(potential, rightHandSide, mask, color, j, k, halfH2, aspectY, aspectZ);
                }
            }
        }
    }

    /// <summary>One color of a sweep, its rows shared out across threads.</summary>
    /// <remarks>
    /// A method of its own because of the lambda: its captures are allocated when the method
    /// holding it is entered, and <see cref="Smooth"/> on one thread must allocate nothing.
    /// </remarks>
    private static void SmoothAcrossRows(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        int color,
        double halfH2,
        double aspectY,
        double aspectZ,
        int degree) =>
        SweepThreads.OverRows(
            mask.Grid,
            degree,
            (j, k) => SmoothRow(potential, rightHandSide, mask, color, j, k, halfH2, aspectY, aspectZ));

    /// <summary>Relaxes the nodes of one color along one row.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SmoothRow(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        int color,
        int j,
        int k,
        double halfH2,
        double aspectY,
        double aspectZ)
    {
        var grid = mask.Grid;

        for (var i = 0; i < grid.CountX; i++)
        {
            if (((i + j + k) & 1) != color || mask.IsFixed(i, j, k))
            {
                continue;
            }

            Stencil(potential, mask, i, j, k, aspectY, aspectZ, out var sum, out var weight);

            potential[i, j, k] = (sum - (halfH2 * rightHandSide[i, j, k])) / weight;
        }
    }

    /// <summary>For tests alone: one smoothing sweep, as a cycle takes it.</summary>
    internal static void SmoothForTest(ScalarField3D potential, ScalarField3D rightHandSide, DirichletMask3D mask) =>
        Smooth(potential, rightHandSide, mask);

    /// <summary>For tests alone: the residual and its norm, as a cycle takes them.</summary>
    internal static double ResidualForTest(
        ScalarField3D potential, ScalarField3D rightHandSide, DirichletMask3D mask, ScalarField3D residual) =>
        Residual(potential, rightHandSide, mask, residual);

    private static double Residual(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        ScalarField3D residual,
        CardSolve? card = null)
    {
        if (card is not null)
        {
            var squares = 0.0;
            var nodes = 0;

            card.Residual(residual);
            SumOfSquares(mask, residual, ref squares, ref nodes);

            return nodes > 0 ? Math.Sqrt(squares / nodes) : 0.0;
        }

        var grid = mask.Grid;
        var halfH2 = 0.5 * grid.SpacingX * grid.SpacingX;

        var aspectY = (grid.SpacingX / grid.SpacingY) * (grid.SpacingX / grid.SpacingY);
        var aspectZ = (grid.SpacingX / grid.SpacingZ) * (grid.SpacingX / grid.SpacingZ);

        var sum = 0.0;
        var count = 0;

        var degree = SweepThreads.DegreeFor(grid.NodeCount);

        if (degree > 1)
        {
            // The values across threads, and then their squares added up here in node order:
            // a sum's rounding depends on the order it is taken in, and this is the order the
            // loop below takes it in.
            ResidualAcrossRows(potential, rightHandSide, mask, residual, halfH2, aspectY, aspectZ, degree);
            SumOfSquares(mask, residual, ref sum, ref count);
        }
        else
        {
            for (var k = 0; k < grid.CountZ; k++)
            {
                for (var j = 0; j < grid.CountY; j++)
                {
                    ResidualRow(potential, rightHandSide, mask, residual, j, k, halfH2, aspectY, aspectZ, ref sum, ref count);
                }
            }
        }

        // Root mean square, not the maximum. With sub-cell surfaces the maximum is
        // spiky: one node whose arm is a thousandth of a cell carries an enormous
        // coefficient and its residual dominates the norm, so the norm can rise
        // while the solution improves everywhere. Judging convergence on that
        // stopped a perfectly good V-cycle after two cycles and left a field wrong
        // by a factor of two - the operator was right the whole time and the
        // measurement of it was not.
        return count > 0 ? Math.Sqrt(sum / count) : 0.0;
    }

    /// <summary>The residual's values, its rows shared out across threads; no sum is kept.</summary>
    private static void ResidualAcrossRows(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        ScalarField3D residual,
        double halfH2,
        double aspectY,
        double aspectZ,
        int degree) =>
        SweepThreads.OverRows(
            mask.Grid,
            degree,
            (j, k) =>
            {
                // A row's own partial sum, which nothing reads: the norm is taken afterwards,
                // on one thread, in node order.
                var sum = 0.0;
                var count = 0;

                ResidualRow(potential, rightHandSide, mask, residual, j, k, halfH2, aspectY, aspectZ, ref sum, ref count);
            });

    /// <summary>
    /// Adds the squares of a residual's free nodes in node order, the order the serial pass
    /// adds them in as it writes them.
    /// </summary>
    private static void SumOfSquares(DirichletMask3D mask, ScalarField3D residual, ref double sum, ref int count)
    {
        var values = residual.Values;

        var total = sum;
        var free = count;

        for (var node = 0; node < values.Length; node++)
        {
            if (mask.IsFixedAt(node))
            {
                continue;
            }

            var value = values[node];

            total += value * value;
            free++;
        }

        sum = total;
        count = free;
    }

    /// <summary>
    /// Writes the residual along one row, and carries on the sum of its squares and the count
    /// of free nodes.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ResidualRow(
        ScalarField3D potential,
        ScalarField3D rightHandSide,
        DirichletMask3D mask,
        ScalarField3D residual,
        int j,
        int k,
        double halfH2,
        double aspectY,
        double aspectZ,
        ref double sum,
        ref int count)
    {
        var grid = mask.Grid;

        var total = sum;
        var free = count;

        for (var i = 0; i < grid.CountX; i++)
        {
            if (mask.IsFixed(i, j, k))
            {
                residual[i, j, k] = 0.0;
                continue;
            }

            Stencil(potential, mask, i, j, k, aspectY, aspectZ, out var neighbors, out var weight);

            // f - L(phi), not the other way round. The coarse problem then
            // solves L e = r and the correction is added, which is the
            // standard pairing; flip it and the V-cycle subtracts its own
            // correction and degenerates into a plain smoother.
            var laplacian = (neighbors - (weight * potential[i, j, k])) / halfH2;
            var value = rightHandSide[i, j, k] - laplacian;

            residual[i, j, k] = value;

            total += value * value;
            free++;
        }

        sum = total;
        count = free;
    }

    /// <summary>
    /// The Shortley-Weller stencil on six arms, in cell units.
    /// </summary>
    /// <remarks>
    /// Each arm reaches either the neighboring node or a conductor surface part of
    /// the way there, and the coefficients vary continuously with where that surface
    /// sits - which is what makes a shape derivative mean anything and what recovers
    /// second order at a curved boundary. With nothing cut every fraction is one and
    /// this is the ordinary seven-point formula.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Stencil(
        ScalarField3D potential,
        DirichletMask3D mask,
        int i,
        int j,
        int k,
        double aspectY,
        double aspectZ,
        out double sum,
        out double weight)
    {
        var cuts = mask.Cuts;

        // One read for all six arms: almost every node has none cut, and the arms that are
        // cut are the only ones worth asking the cut links about.
        var cut = cuts?.CutArms(i, j, k) ?? 0;

        Arm(potential, mask, cuts, cut, i, j, k, 1, 0, 0, Arm3D.East, out var east, out var fEast);
        Arm(potential, mask, cuts, cut, i, j, k, -1, 0, 0, Arm3D.West, out var west, out var fWest);
        Arm(potential, mask, cuts, cut, i, j, k, 0, 1, 0, Arm3D.North, out var north, out var fNorth);
        Arm(potential, mask, cuts, cut, i, j, k, 0, -1, 0, Arm3D.South, out var south, out var fSouth);
        Arm(potential, mask, cuts, cut, i, j, k, 0, 0, 1, Arm3D.Up, out var up, out var fUp);
        Arm(potential, mask, cuts, cut, i, j, k, 0, 0, -1, Arm3D.Down, out var down, out var fDown);

        // Each axis is in cell units of its own spacing, so the y and z halves are
        // scaled into x units. Those factors are exactly one on a cubic grid, and
        // multiplying by one is exact, so an isotropic solve is bit-unchanged.
        var alongX = 1.0 / (fWest + fEast);
        var alongY = aspectY / (fSouth + fNorth);
        var alongZ = aspectZ / (fDown + fUp);

        sum = (alongX * ((west / fWest) + (east / fEast)))
            + (alongY * ((south / fSouth) + (north / fNorth)))
            + (alongZ * ((down / fDown) + (up / fUp)));

        weight = (alongX * ((1.0 / fWest) + (1.0 / fEast)))
            + (alongY * ((1.0 / fSouth) + (1.0 / fNorth)))
            + (alongZ * ((1.0 / fDown) + (1.0 / fUp)));
    }

    /// <summary>One arm of the stencil: the neighbor, or the surface part of the way there.</summary>
    /// <remarks>
    /// <para>
    /// <b>Inlined by instruction, and the cut arm is a call.</b> Six of these run for every free
    /// node of every sweep, and as calls they cost more than the stencil's arithmetic: thirteen
    /// arguments and two results through references, a frame each. While the cut links were dense
    /// the JIT inlined all six of its own accord. Once the cut arm's read became a rank over packed
    /// arrays, the profile-guided tier stopped inlining any of them and left six calls in the
    /// smoother's loop: <b>51 ms a sweep against main's 37</b> on a quadrupole of 1.09 M nodes, which
    /// is the whole-solve regression reported on #57. Without the profile-guided tier the same branch
    /// was faster than main, so the bytes it stopped streaming were never the problem.
    /// </para>
    /// <para>
    /// So the common case - an arm nothing cuts - is a test of one bit and a neighbor read, and
    /// everything about a cut arm is behind <see cref="CutArm"/>, which is never inlined: a few
    /// percent of arms, and they should not make the other ninety-odd percent bigger.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Arm(
        ScalarField3D potential,
        DirichletMask3D mask,
        CutLinks3D? cuts,
        int cutArms,
        int i,
        int j,
        int k,
        int di,
        int dj,
        int dk,
        Arm3D arm,
        out double value,
        out double fraction)
    {
        if ((cutArms & (1 << (int)arm)) != 0 && CutArm(cuts!, i, j, k, arm, out value, out fraction))
        {
            return;
        }

        var grid = mask.Grid;
        var ni = i + di;
        var nj = j + dj;
        var nk = k + dk;

        if (ni < 0 || nj < 0 || nk < 0 || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ)
        {
            // Off the grid. A Neumann face is a mirror, so the ghost equals its
            // reflection inside; a Dirichlet face that no node holds falls back to
            // zero, which the geometry builder avoids by pinning the face itself.
            var neumann = di > 0 ? mask.UpperX == EdgeCondition.Neumann
                : di < 0 ? mask.LowerX == EdgeCondition.Neumann
                : dj > 0 ? mask.UpperY == EdgeCondition.Neumann
                : dj < 0 ? mask.LowerY == EdgeCondition.Neumann
                : dk > 0 ? mask.UpperZ == EdgeCondition.Neumann
                : mask.LowerZ == EdgeCondition.Neumann;

            value = neumann ? potential[i - di, j - dj, k - dk] : 0.0;
            fraction = 1.0;
            return;
        }

        value = potential[ni, nj, nk];
        fraction = 1.0;
    }

    /// <summary>A cut arm's surface, when it lies short of the neighbor.</summary>
    /// <returns>True with the surface's potential and fraction; false when the arm reaches the neighbor.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static bool CutArm(
        CutLinks3D cuts, int i, int j, int k, Arm3D arm, out double value, out double fraction)
    {
        fraction = cuts.Fraction(i, j, k, arm, out value);

        return fraction < 1.0;
    }

    /// <summary>Projects a mask onto a coarser grid, when geometry cannot be re-read.</summary>
    private static DirichletMask3D Project(DirichletMask3D fine, Grid3D coarse)
    {
        var projected = new DirichletMask3D(coarse)
        {
            LowerX = fine.LowerX,
            UpperX = fine.UpperX,
            LowerY = fine.LowerY,
            UpperY = fine.UpperY,
            LowerZ = fine.LowerZ,
            UpperZ = fine.UpperZ,
        };

        for (var k = 0; k < coarse.CountZ; k++)
        {
            for (var j = 0; j < coarse.CountY; j++)
            {
                for (var i = 0; i < coarse.CountX; i++)
                {
                    if (fine.IsFixed(2 * i, 2 * j, 2 * k))
                    {
                        projected.Fix(i, j, k, fine.Value(2 * i, 2 * j, 2 * k));
                    }
                }
            }
        }

        return projected;
    }

    /// <summary>Full-weighting restriction of a residual onto the coarse grid.</summary>
    private static ScalarField3D Restrict(ScalarField3D residual, Grid3D coarse, DirichletMask3D coarseMask)
    {
        var result = new ScalarField3D(coarse);

        // Decided on the grid that is read, which is the larger: each coarse node is written
        // from the fine residual alone, so its rows can be taken in any order.
        var degree = SweepThreads.DegreeFor(residual.Grid.NodeCount);

        if (degree > 1)
        {
            RestrictAcrossRows(residual, coarse, coarseMask, result, degree);
            return result;
        }

        for (var k = 0; k < coarse.CountZ; k++)
        {
            for (var j = 0; j < coarse.CountY; j++)
            {
                RestrictRow(residual, coarse, coarseMask, result, j, k);
            }
        }

        return result;
    }

    /// <summary>The restriction, its coarse rows shared out across threads.</summary>
    private static void RestrictAcrossRows(
        ScalarField3D residual, Grid3D coarse, DirichletMask3D coarseMask, ScalarField3D result, int degree) =>
        SweepThreads.OverRows(coarse, degree, (j, k) => RestrictRow(residual, coarse, coarseMask, result, j, k));

    /// <summary>Restricts onto one row of the coarse grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void RestrictRow(
        ScalarField3D residual, Grid3D coarse, DirichletMask3D coarseMask, ScalarField3D result, int j, int k)
    {
        var fine = residual.Grid;

        for (var i = 0; i < coarse.CountX; i++)
        {
            if (coarseMask.IsFixed(i, j, k))
            {
                continue;
            }

            var fi = 2 * i;
            var fj = 2 * j;
            var fk = 2 * k;

            var total = 0.0;
            var weight = 0.0;

            for (var dk = -1; dk <= 1; dk++)
            {
                for (var dj = -1; dj <= 1; dj++)
                {
                    for (var di = -1; di <= 1; di++)
                    {
                        var si = fi + di;
                        var sj = fj + dj;
                        var sk = fk + dk;

                        if (si < 0 || sj < 0 || sk < 0
                            || si >= fine.CountX || sj >= fine.CountY || sk >= fine.CountZ)
                        {
                            continue;
                        }

                        // The separable 1-2-1 kernel, which is the adjoint
                        // of trilinear prolongation - the pairing that makes
                        // a V-cycle a genuine two-grid correction rather
                        // than two smoothers that happen to share a grid.
                        var w = Kernel(di) * Kernel(dj) * Kernel(dk);

                        total += w * residual[si, sj, sk];
                        weight += w;
                    }
                }
            }

            result[i, j, k] = weight > 0.0 ? total / weight : 0.0;
        }
    }

    private static double Kernel(int offset) => offset == 0 ? 2.0 : 1.0;

    /// <summary>Adds a coarse correction back onto the fine field, trilinearly.</summary>
    private static void Prolong(ScalarField3D correction, ScalarField3D potential, DirichletMask3D mask)
    {
        var fine = mask.Grid;

        // Each fine node is added to once, from the correction alone.
        var degree = SweepThreads.DegreeFor(fine.NodeCount);

        if (degree > 1)
        {
            ProlongAcrossRows(correction, potential, mask, degree);
            return;
        }

        for (var k = 0; k < fine.CountZ; k++)
        {
            for (var j = 0; j < fine.CountY; j++)
            {
                ProlongRow(correction, potential, mask, j, k);
            }
        }
    }

    /// <summary>The prolongation, its fine rows shared out across threads.</summary>
    private static void ProlongAcrossRows(
        ScalarField3D correction, ScalarField3D potential, DirichletMask3D mask, int degree) =>
        SweepThreads.OverRows(mask.Grid, degree, (j, k) => ProlongRow(correction, potential, mask, j, k));

    /// <summary>Adds the correction along one row of the fine grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ProlongRow(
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
        var ci = i / 2;
        var cj = j / 2;
        var ck = k / 2;

        var oddI = (i & 1) == 1;
        var oddJ = (j & 1) == 1;
        var oddK = (k & 1) == 1;

        var total = 0.0;

        for (var dk = 0; dk <= (oddK ? 1 : 0); dk++)
        {
            for (var dj = 0; dj <= (oddJ ? 1 : 0); dj++)
            {
                for (var di = 0; di <= (oddI ? 1 : 0); di++)
                {
                    var si = Math.Min(ci + di, coarse.CountX - 1);
                    var sj = Math.Min(cj + dj, coarse.CountY - 1);
                    var sk = Math.Min(ck + dk, coarse.CountZ - 1);

                    total += correction[si, sj, sk];
                }
            }
        }

        var count = (oddI ? 2 : 1) * (oddJ ? 2 : 1) * (oddK ? 2 : 1);

        return total / count;
    }
}
