using System.Globalization;
using System.Numerics;
using Einzel.Core.Errors;
using Einzel.Core.Units;

namespace Einzel.Core.Numerics;

/// <summary>
/// The arithmetic of a plane mesh - a cross-section or axisymmetric solve, or a density grid:
/// how many intervals an axis takes, how many nodes that makes, and the refusal of one too
/// large to solve.
/// </summary>
/// <remarks>
/// <para>
/// <b>The volume mesh had this and the plane did not.</b> A plane solve's interval count was
/// <c>(int)Math.Ceiling(extent / cellSize)</c>, so a cell size small enough wrapped the cast to
/// <see cref="int.MinValue"/>, and the node count was an <see cref="int"/> product of two such
/// counts. Measured on the shipped einzel lens: at 100,000 cells across the bore radius the mesh
/// is 4,194,305 by 262,145, about 1.1 trillion nodes, which <c>einzel validate</c> passed and
/// <c>einzel estimate</c> priced at 574.8 MiB because the product had wrapped; at a billion it
/// exited 6 as a defect in the engine. A density grid's declared interval counts were rounded up
/// by doubling an <see cref="int"/>, which for a count past 2^30 overflows to a negative number
/// and never stops.
/// </para>
/// <para>
/// <b>One rule and one limit, read by the validator and by the builders</b>, as
/// <see cref="VolumeMesh"/> is, so <c>validate</c>, <c>estimate</c> and <c>run</c> cannot
/// disagree about which models are refused. The limit is the volume's
/// (<see cref="VolumeMesh.MaximumNodes"/>): what a solve may hold does not depend on how many
/// axes it has, and 64 M plane nodes is an 8,000-node square.
/// </para>
/// </remarks>
public static class PlaneMesh
{
    /// <summary>The fewest intervals a plane axis takes, which the multigrid needs to coarsen.</summary>
    public const long MinimumIntervals = 4;

    private const long LargestIntervals = 1L << 62;

    /// <summary>How many intervals a requested cell size gives one plane axis.</summary>
    /// <param name="span">The axis extent, in meters.</param>
    /// <param name="cellSize">The requested node spacing, in meters.</param>
    /// <returns>A power of two, at least four, covering the span at no coarser than asked.</returns>
    /// <remarks>
    /// The rounding the plane builder always used - up to a power of two, at least four - in a
    /// <see cref="long"/>, and saturating rather than wrapping where the ratio is enormous or not
    /// a number, since every such count is refused anyway.
    /// </remarks>
    public static long Intervals(double span, double cellSize)
    {
        var ratio = Math.Ceiling(span / cellSize);

        // NaN and infinity fail this comparison too, which is the point of writing it this way
        // round.
        if (!(ratio <= LargestIntervals))
        {
            return LargestIntervals;
        }

        return RoundUp((long)Math.Max(MinimumIntervals, ratio));
    }

    /// <summary>A declared interval count rounded up to a power of two, at least four.</summary>
    /// <param name="intervals">The count asked for.</param>
    /// <returns>The count a density grid of that request takes.</returns>
    public static long RoundUp(long intervals) =>
        intervals >= LargestIntervals
            ? LargestIntervals
            : (long)BitOperations.RoundUpToPowerOf2((ulong)Math.Max(MinimumIntervals, intervals));

    /// <summary>Nodes along each axis for a requested cell size.</summary>
    /// <param name="spanX">Extent along x, in meters.</param>
    /// <param name="spanY">Extent along y, in meters.</param>
    /// <param name="cellSize">Requested node spacing, in meters.</param>
    /// <returns>One more than each axis's interval count.</returns>
    public static (long X, long Y) Counts(double spanX, double spanY, double cellSize) =>
        (Intervals(spanX, cellSize) + 1, Intervals(spanY, cellSize) + 1);

    /// <summary>Nodes in a plane mesh of these counts, saturating rather than overflowing.</summary>
    /// <param name="x">Nodes along x.</param>
    /// <param name="y">Nodes along y.</param>
    /// <returns>The product, or <see cref="long.MaxValue"/> past about a quintillion.</returns>
    public static long Product(long x, long y) => (double)x * y > 1e18 ? long.MaxValue : x * y;

    /// <summary>The finest cell size, no finer than requested, whose plane mesh fits.</summary>
    /// <param name="spanX">Extent along x, in meters.</param>
    /// <param name="spanY">Extent along y, in meters.</param>
    /// <param name="requested">The cell size asked for, in meters.</param>
    /// <returns>A cell size in meters, on a power-of-two boundary when the request does not fit.</returns>
    /// <remarks>Searched over the boundaries, as <see cref="VolumeMesh.FinestFittingCell"/> is.</remarks>
    public static double FinestFittingCell(double spanX, double spanY, double requested)
    {
        var candidates = new List<double> { requested };

        foreach (var span in new[] { spanX, spanY })
        {
            for (var k = 2; k < 62; k++)
            {
                var boundary = Math.ScaleB(span, -k);

                if (boundary < requested)
                {
                    break;
                }

                candidates.Add(boundary);
            }
        }

        candidates.Sort();

        foreach (var candidate in candidates)
        {
            var (x, y) = Counts(spanX, spanY, candidate);

            if (Product(x, y) <= VolumeMesh.MaximumNodes)
            {
                return candidate;
            }
        }

        // Unreachable: a quarter of the longer span gives each axis four intervals.
        return Math.ScaleB(Math.Max(spanX, spanY), -2);
    }

    /// <summary>The refusal of a plane solve too large to solve, as an AGT-3 recovery instruction.</summary>
    /// <param name="path">JSON Pointer to the cell size.</param>
    /// <param name="spanX">Extent along x, in meters.</param>
    /// <param name="spanY">Extent along y, in meters.</param>
    /// <param name="requested">The cell size asked for, in meters.</param>
    /// <param name="unit">The length unit the document wrote the cell size in.</param>
    /// <returns>The error, naming a cell size checked to fit after printing.</returns>
    public static EinzelError Refusal(string path, double spanX, double spanY, double requested, string? unit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var (countX, countY) = Counts(spanX, spanY, requested);
        var observed = Product(countX, countY);
        var symbol = VolumeMesh.LengthUnitOr(unit, "mm");
        var perUnit = Quantity.From(1.0, symbol).SiValue;
        var finest = FinestFittingCell(spanX, spanY, requested);
        var mesh = Counts(spanX, spanY, finest);

        var onFinest = VolumeMesh.PrintableAtLeast(finest / perUnit, value =>
            Counts(spanX, spanY, Quantity.From(value, symbol).SiValue) == mesh);

        var printed = onFinest
            ?? VolumeMesh.PrintableAtLeast(finest / perUnit, value =>
            {
                var (x, y) = Counts(spanX, spanY, Quantity.From(value, symbol).SiValue);
                return Product(x, y) <= VolumeMesh.MaximumNodes;
            });

        if (printed is not { } size)
        {
            throw new InvalidOperationException(
                $"no printable cell size at or above {finest:R} m fits within {VolumeMesh.MaximumNodes:N0} nodes");
        }

        var (fx, fy) = Counts(spanX, spanY, Quantity.From(size, symbol).SiValue);
        var claim = onFinest is null ? "fits" : "is the finest that fits";
        var invariant = CultureInfo.InvariantCulture;

        return new EinzelError
        {
            Code = ErrorCodes.GridTooLarge,
            Path = path,
            Constraint = string.Create(
                invariant,
                $"a solve may hold at most {VolumeMesh.MaximumNodes:N0} nodes, and this plane mesh is "
                + $"{countX} x {countY} = {Count(observed)}: each axis rounds its interval count up to a "
                + $"power of two, at least four, from the requested cell size"),
            Observed = Exact(observed),
            Suggestion = string.Create(
                invariant,
                $"a cell size of {size.ToString("R", invariant)} {symbol} {claim}, giving "
                + $"{fx} x {fy} = {Product(fx, fy):N0} nodes, and anything coarser fits too; or shrink "
                + $"the domain"),
        };
    }

    // A saturated product is not a count, so it is not printed as one.
    private static string Count(long nodes) =>
        nodes == long.MaxValue
            ? "more than 10^18"
            : nodes.ToString("N0", CultureInfo.InvariantCulture);

    // A saturated product is a lower bound, not a value, and an observed value is read as the
    // exact count; so a saturated one is left out and the constraint says "more than 10^18".
    private static ObservedValue? Exact(long nodes) =>
        nodes == long.MaxValue ? null : new ObservedValue(nodes, "nodes");

    /// <summary>The refusal of a declared density grid too large to step.</summary>
    /// <param name="path">JSON Pointer to the grid.</param>
    /// <param name="intervalsX">The declared x interval count.</param>
    /// <param name="intervalsY">The declared y interval count.</param>
    /// <returns>The error.</returns>
    public static EinzelError GridRefusal(string path, long intervalsX, long intervalsY)
    {
        var countX = RoundUp(intervalsX) + 1;
        var countY = RoundUp(intervalsY) + 1;
        var invariant = CultureInfo.InvariantCulture;

        return new EinzelError
        {
            Code = ErrorCodes.GridTooLarge,
            Path = path,
            Constraint = string.Create(
                invariant,
                $"a density grid may hold at most {VolumeMesh.MaximumNodes:N0} nodes, and "
                + $"{intervalsX} x {intervalsY} intervals round up to {countX} x {countY} = "
                + $"{Count(Product(countX, countY))}: each count rounds up to a power of two, at least four"),
            Observed = Exact(Product(countX, countY)),
            Suggestion = "declare fewer intervals: 4096 x 4096 rounds to 16.8 M nodes, and each "
                + "halving of both quarters it",
        };
    }
}
