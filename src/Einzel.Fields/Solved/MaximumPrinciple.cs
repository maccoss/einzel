using System.Globalization;
using Einzel.Core.Results;

namespace Einzel.Fields.Solved;

/// <summary>
/// The maximum principle, asked of a solved potential at its nodes: a source-free potential
/// takes its extremes on what was applied to it, so a node outside the applied range says the
/// field is not the solution of the problem that was posed.
/// </summary>
/// <param name="AppliedMinimum">The lowest potential anything in the solve was held at, in the solve's own units.</param>
/// <param name="AppliedMaximum">The highest.</param>
/// <param name="Extreme">The node value furthest outside the applied range; NaN when a node is not a number.</param>
/// <param name="Excess">How far outside that node is; positive infinity when a node is not finite.</param>
/// <param name="Nodes">How many nodes lie outside the range by more than the tolerance.</param>
/// <param name="TotalNodes">How many nodes the grid has.</param>
/// <param name="X">The worst node's x, in meters.</param>
/// <param name="Y">The worst node's y, in meters.</param>
/// <param name="Z">The worst node's z, in meters, or null for a cross-section.</param>
/// <remarks>
/// <para>
/// <b>The cheapest exact check that a solve has not gone somewhere else.</b> A residual says
/// how well the iteration satisfied its own equations; it does not say they were the right
/// equations, and it is relative to where the iteration started. Letting a coarsening descend
/// past where a thin electrode is still represented gave 486 V in a box whose electrodes held
/// 100, reported as converged at a healthy factor; four discs in a box reached 1e134 V. Both
/// were caught by tests asserting this principle and by the coarsening guard, and neither by
/// a run - the verb that prints a solve's peak potential compared it with nothing.
/// </para>
/// <para>
/// <b>Exact for this discretization, not only for the continuum.</b> Every stencil here - the
/// five- and seven-point Laplacians, their Shortley-Weller forms at a cut arm, the
/// conservative cylindrical form, the mirrored ghost at a Neumann face - writes a free node as
/// a weighted mean of what its arms reach, with positive weights. A converged solution
/// therefore lies within the range of the fixed nodes, the cut-arm potentials and the zero a
/// Dirichlet face falls back to, with no discretization error in the statement at all. What
/// is left is how far short of converged the iteration stopped, which is what
/// <see cref="ToleranceFraction"/> allows for.
/// </para>
/// <para>
/// <b>About nodes, never about the interpolant.</b> A cubic through the step at a conductor
/// overshoots by a couple of percent by construction; that is the interpolant behaving
/// normally and says nothing about the solve.
/// </para>
/// <para>
/// <b>A solve with a source is exempt</b>, because the principle is not true of it: a charge
/// density raises a potential above everything on the boundary, which is what space charge
/// is. The solvers ask this only when they were given no source.
/// </para>
/// </remarks>
public sealed record MaximumPrinciple(
    double AppliedMinimum,
    double AppliedMaximum,
    double Extreme,
    double Excess,
    long Nodes,
    long TotalNodes,
    double X,
    double Y,
    double? Z)
{
    /// <summary>The code the warning carries.</summary>
    public const string Code = "field.outside-applied-range";

    /// <summary>
    /// How far outside the applied range a node may sit, as a fraction of the largest applied
    /// magnitude (or of the range's width, when that is larger), before it is a finding.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not round-off alone, in principle: an iterate stopped at a relative residual of 1e-10
    /// is short of the discrete solution by something of that order times the applied scale,
    /// and a V-cycle's coarse correction is not a convex combination, so an unconverged
    /// iterate may sit a hair outside.
    /// </para>
    /// <para>
    /// Measured rather than assumed: every solve of every solved element in the shipped
    /// templates and examples stays inside at 1e-11 of the applied scale, which
    /// <c>MaximumPrincipleCorpusTests</c> holds by surveying them at that tighter allowance
    /// (an ad-hoc run once found them inside 1e-13). A part per billion leaves two orders of
    /// room above what is held, and is three orders inside ACC-1's part per million. The
    /// failures this exists for are a factor of several.
    /// </para>
    /// <para>
    /// This is the least allowance. A solve that stopped at a looser residual - because its
    /// document asked for one - is allowed more, as <see cref="AllowanceFraction"/> says.
    /// </para>
    /// </remarks>
    public const double ToleranceFraction = 1e-9;

    /// <summary>
    /// The allowance for a solve that stopped at a loose residual, as a multiple of that
    /// residual (the final over the initial).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A document may ask for a loose solve - a <c>tolerance</c> of 1e-2 on its own element is
    /// a legitimate request for a quick look - and an iterate stopped that early is short of the
    /// discrete solution by an amount of the order of its residual, which a V-cycle's coarse
    /// correction does not keep inside the applied range. Measured on the shipped einzel lens,
    /// whose electrodes hold 0 and 500 V: stopped after one cycle at a relative residual of
    /// 3.6e-3, three nodes sit 9.99 V above 500, 2.0e-2 of the applied scale, which is 5.5
    /// times the residual; after two cycles, at 1.5e-4, the furthest is 3.0e-5 V outside,
    /// 6e-8 of the scale. Held to <see cref="ToleranceFraction"/> alone, both read as a solve
    /// that is not a solution, and <c>einzel solve</c> exited 4 on a model doing what it was
    /// asked.
    /// </para>
    /// <para>
    /// A hundred times the residual leaves eighteen times the margin that measurement needs,
    /// and it is the residual the solve reached rather than the tolerance it was given, so a
    /// solve that converged far below a loose request is still held tightly.
    /// </para>
    /// </remarks>
    public const double ResidualMultiple = 100.0;

    /// <summary>
    /// The most the residual may widen the allowance to, as a fraction of the applied scale.
    /// </summary>
    /// <remarks>
    /// Whatever a solve's residual: a diverged one has a residual larger than it started with,
    /// and the failures this check exists for are a factor of several - 486 V of 100 is 3.86 of
    /// the applied scale outside - so a tenth stays well below them.
    /// </remarks>
    public const double ResidualCap = 0.1;

    /// <summary>
    /// The allowance a solve stopped at a given relative residual is held to, as a fraction of
    /// the applied scale: <see cref="ToleranceFraction"/>, widened to
    /// <see cref="ResidualMultiple"/> times the residual and no further than
    /// <see cref="ResidualCap"/>.
    /// </summary>
    /// <param name="residualRatio">The residual the solve stopped at over the one it started at; zero when unknown or already solved.</param>
    /// <returns>The fraction of the applied scale a node may sit outside the applied range.</returns>
    public static double AllowanceFraction(double residualRatio)
    {
        // Written so a NaN, a zero or a negative ratio widens nothing; Math.Min takes an
        // infinite one to the cap.
        if (!(residualRatio > 0.0))
        {
            return ToleranceFraction;
        }

        return Math.Max(ToleranceFraction, Math.Min(ResidualMultiple * residualRatio, ResidualCap));
    }

    /// <summary>
    /// For tests alone: something done to a source-free solve's node values after the last
    /// cycle and before they are checked.
    /// </summary>
    /// <remarks>
    /// The solvers are correct, so nothing a test can declare makes one return a field that
    /// breaks the principle - and what most needs testing is not the comparison but that the
    /// finding survives every seam between the solver and a result. This is how a test stands
    /// in for a solver that went wrong. Per asynchronous flow, so tests running beside each
    /// other do not see it; null everywhere else.
    /// </remarks>
    internal static readonly AsyncLocal<Disturbance?> DisturbForTest = new();

    /// <summary>
    /// For tests alone: an allowance to use in place of <see cref="ToleranceFraction"/>, so a
    /// survey can hold the shipped solves to a tighter margin than the one that ships. Per
    /// asynchronous flow, and null everywhere else.
    /// </summary>
    internal static readonly AsyncLocal<double?> ToleranceForTest = new();

    /// <summary>What <see cref="DisturbForTest"/> does to the node values.</summary>
    /// <param name="values">The solved potential, node by node.</param>
    internal delegate void Disturbance(Span<double> values);

    /// <summary>Checks a solved cross-section against what its mask applied.</summary>
    /// <param name="mask">The mask the potential was solved under.</param>
    /// <param name="potential">The solved potential.</param>
    /// <param name="residualRatio">
    /// The relative residual the solve stopped at, which widens the allowance as
    /// <see cref="AllowanceFraction"/> says; zero holds the potential to <see cref="ToleranceFraction"/>.
    /// </param>
    /// <returns>The finding, or null when every node is within the applied range.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static MaximumPrinciple? Check(DirichletMask mask, ScalarField2D potential, double residualRatio = 0.0)
    {
        ArgumentNullException.ThrowIfNull(mask);
        ArgumentNullException.ThrowIfNull(potential);

        var grid = mask.Grid;
        var cuts = mask.Cuts is { HasCuts: true } found ? found : null;
        var lo = double.PositiveInfinity;
        var hi = double.NegativeInfinity;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                if (mask.IsFixed(i, j))
                {
                    Widen(mask.ValueAt(i, j), ref lo, ref hi);
                    continue;
                }

                // A free node on a Dirichlet edge reaches zero a cell outside the grid.
                if ((i == 0 && mask.LeftEdge == EdgeCondition.Dirichlet)
                    || (i == grid.CountX - 1 && mask.RightEdge == EdgeCondition.Dirichlet)
                    || (j == 0 && mask.BottomEdge == EdgeCondition.Dirichlet)
                    || (j == grid.CountY - 1 && mask.TopEdge == EdgeCondition.Dirichlet))
                {
                    Widen(0.0, ref lo, ref hi);
                }

                if (cuts is null)
                {
                    continue;
                }

                for (var direction = StencilDirection.East; direction <= StencilDirection.South; direction++)
                {
                    if (cuts.Fraction(i, j, direction) < 1.0)
                    {
                        Widen(cuts.Potential(i, j, direction), ref lo, ref hi);
                    }
                }
            }
        }

        if (!Compare(potential.Values, lo, hi, residualRatio, out var worst, out var extreme, out var excess, out var count))
        {
            return null;
        }

        var row = worst / grid.CountX;

        return new MaximumPrinciple(
            lo, hi, extreme, excess, count, grid.NodeCount, grid.X((int)(worst - ((long)row * grid.CountX))), grid.Y((int)row), null);
    }

    /// <summary>Checks a solved volume against what its mask applied.</summary>
    /// <param name="mask">The mask the potential was solved under.</param>
    /// <param name="potential">The solved potential.</param>
    /// <param name="residualRatio">
    /// The relative residual the solve stopped at, which widens the allowance as
    /// <see cref="AllowanceFraction"/> says; zero holds the potential to <see cref="ToleranceFraction"/>.
    /// </param>
    /// <returns>The finding, or null when every node is within the applied range.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static MaximumPrinciple? Check(DirichletMask3D mask, ScalarField3D potential, double residualRatio = 0.0)
    {
        ArgumentNullException.ThrowIfNull(mask);
        ArgumentNullException.ThrowIfNull(potential);

        var grid = mask.Grid;
        var cuts = mask.Cuts is { CutCount: > 0 } found ? found : null;
        var lo = double.PositiveInfinity;
        var hi = double.NegativeInfinity;

        for (var k = 0; k < grid.CountZ; k++)
        {
            var faceZ = (k == 0 && mask.LowerZ == EdgeCondition.Dirichlet)
                || (k == grid.CountZ - 1 && mask.UpperZ == EdgeCondition.Dirichlet);

            for (var j = 0; j < grid.CountY; j++)
            {
                var faceY = faceZ
                    || (j == 0 && mask.LowerY == EdgeCondition.Dirichlet)
                    || (j == grid.CountY - 1 && mask.UpperY == EdgeCondition.Dirichlet);

                for (var i = 0; i < grid.CountX; i++)
                {
                    if (mask.IsFixed(i, j, k))
                    {
                        Widen(mask.Value(i, j, k), ref lo, ref hi);
                        continue;
                    }

                    // A free node on a Dirichlet face reaches zero a cell outside the grid.
                    if (faceY
                        || (i == 0 && mask.LowerX == EdgeCondition.Dirichlet)
                        || (i == grid.CountX - 1 && mask.UpperX == EdgeCondition.Dirichlet))
                    {
                        Widen(0.0, ref lo, ref hi);
                    }

                    var arms = cuts?.CutArms(i, j, k) ?? 0;

                    if (arms == 0)
                    {
                        continue;
                    }

                    for (var arm = Arm3D.East; arm <= Arm3D.Down; arm++)
                    {
                        if ((arms & (1 << (int)arm)) != 0 && cuts!.Fraction(i, j, k, arm, out var held) < 1.0)
                        {
                            Widen(held, ref lo, ref hi);
                        }
                    }
                }
            }
        }

        if (!Compare(potential.Values, lo, hi, residualRatio, out var worst, out var extreme, out var excess, out var count))
        {
            return null;
        }

        var plane = (long)grid.CountX * grid.CountY;
        var level = worst / plane;
        var within = worst - (level * plane);
        var row = within / grid.CountX;

        return new MaximumPrinciple(
            lo,
            hi,
            extreme,
            excess,
            count,
            grid.NodeCount,
            grid.X((int)(within - (row * grid.CountX))),
            grid.Y((int)row),
            grid.Z((int)level));
    }

    /// <summary>The finding as a warning.</summary>
    /// <returns>A non-suppressible validity violation.</returns>
    public ValidityWarning ToWarning()
    {
        var invariant = CultureInfo.InvariantCulture;

        var at = Z is { } z
            ? string.Create(invariant, $"({X * 1e3:G6}, {Y * 1e3:G6}, {z * 1e3:G6}) mm")
            : string.Create(invariant, $"({X * 1e3:G6}, {Y * 1e3:G6}) mm");

        var worst = double.IsFinite(Extreme)
            ? string.Create(invariant, $"the furthest is {Extreme:G6} V at {at}, {Excess:G3} V outside")
            : $"the first is at {at}, which is not a finite number at all";

        return new ValidityWarning(
            Code,
            string.Create(
                invariant,
                $"{Nodes} of {TotalNodes} mesh nodes hold a potential outside the range of everything applied to this solve, {AppliedMinimum:G6} V to {AppliedMaximum:G6} V; {worst}. ")
            + "A potential with no charge in it takes its extremes on its boundaries (the maximum "
            + "principle), and this discretization keeps that exactly, so this field is not the solution "
            + "of the geometry that was declared, whatever its residual says: the solve diverged, stopped "
            + "far short, or converged on a different problem. Nothing computed in it should be used. "
            + "Change the cell size so the smallest electrode spans several cells, and report the model: "
            + "a correct solver cannot produce this.",
            WarningSeverity.ValidityViolation);
    }

    /// <summary>The finding as a list of warnings: one, or none when there was nothing.</summary>
    /// <param name="found">The finding, or null.</param>
    /// <returns>A list to put on a <see cref="SolveReport"/>.</returns>
    internal static IReadOnlyList<ValidityWarning> Warnings(MaximumPrinciple? found) =>
        found is null ? [] : [found.ToWarning()];

    /// <summary>
    /// A channel's findings, saying which channel: a driven or sequenced geometry is one solve
    /// per spatial pattern, each in units of its own weight, and a range quoted for "the
    /// field" would be quoting whichever pattern it came from without saying so.
    /// </summary>
    /// <param name="warnings">What the channel's solve reported.</param>
    /// <param name="channel">The channel's index.</param>
    /// <returns>The same warnings, this class's own named by channel.</returns>
    internal static IEnumerable<ValidityWarning> InChannel(IEnumerable<ValidityWarning> warnings, int channel) =>
        warnings.Select(warning => warning.Code == Code
            ? warning with
            {
                Message = string.Create(
                    CultureInfo.InvariantCulture,
                    $"basis channel {channel}, in units of its own weight: {warning.Message}"),
            }
            : warning);

    private static void Widen(double value, ref double lo, ref double hi)
    {
        // A non-finite applied value poisons the range instead of vanishing from it, and stays:
        // a range that ignored one would be a range of what happened to be finite. The first
        // version wrote this as `!(value >= lo)`, which took a NaN in and then let the next
        // finite value replace it, so it poisoned the range only if it came last in the scan.
        // An infinity poisons it too: as an end of the range it makes the tolerance infinite,
        // and an infinite tolerance accepts every node, infinite ones included.
        if (!double.IsFinite(value))
        {
            lo = double.NaN;
            hi = double.NaN;
            return;
        }

        if (double.IsNaN(lo))
        {
            return;
        }

        if (value < lo)
        {
            lo = value;
        }

        if (value > hi)
        {
            hi = value;
        }
    }

    private static bool Compare(
        ReadOnlySpan<double> values,
        double lo,
        double hi,
        double residualRatio,
        out long worst,
        out double extreme,
        out double excess,
        out long count)
    {
        worst = -1;
        extreme = 0.0;
        excess = 0.0;
        count = 0;

        // Nothing applied anywhere: every face a mirror and no conductor. The potential is
        // then defined only up to a constant and there is no range to compare it with.
        if (lo > hi)
        {
            return false;
        }

        var tolerance = (ToleranceForTest.Value ?? AllowanceFraction(residualRatio)) * Math.Max(hi - lo, Math.Max(Math.Abs(lo), Math.Abs(hi)));
        var floor = lo - tolerance;
        var ceiling = hi + tolerance;

        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];

            // The negation, so that a NaN - which is neither above nor below anything - counts.
            if (value >= floor && value <= ceiling)
            {
                continue;
            }

            count++;

            var outside = double.IsFinite(value)
                ? Math.Max(lo - value, value - hi)
                : double.PositiveInfinity;

            // The first one found stands until a worse one does, so a range that is itself not
            // a number - against which nothing can be measured - still names a node.
            if (outside > excess || worst < 0)
            {
                excess = outside;
                extreme = value;
                worst = index;
            }
        }

        return count > 0;
    }
}
