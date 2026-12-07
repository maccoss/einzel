using System.Globalization;
using System.Numerics;
using Einzel.Core.Errors;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Tests.Numerics;

/// <summary>
/// The plane mesh's rounding and limit, shared by the validator and the plane builders.
/// </summary>
/// <remarks>
/// The plane builder rounded <c>(int)Math.Ceiling(extent / cellSize)</c> up to a power of two:
/// for a cell small enough the cast wrapped to <see cref="int.MinValue"/>, and the node count was
/// an <see cref="int"/> product. Every ordinary mesh must come out exactly as before - the
/// shipped templates' fields are unchanged only if the rule is - and every absurd one must be
/// refused rather than wrapped.
/// </remarks>
public sealed class PlaneMeshTests
{
    // The rule as it stood, written out, for ratios small enough that it never wrapped.
    private static long OldRule(double extent, double cellSize) =>
        (long)BitOperations.RoundUpToPowerOf2((uint)Math.Max(4, (int)Math.Ceiling(extent / cellSize)));

    [Theory]
    [InlineData(0.030, 0.25e-3)]
    [InlineData(0.012, 0.25e-3)]
    [InlineData(0.060, 1e-3)]
    [InlineData(0.002, 1e-3)]
    [InlineData(0.020, 0.020)]
    [InlineData(0.0469, 0.4e-3)]
    [InlineData(1.0, 1e-6)]
    public void AnOrdinaryMeshRoundsExactlyAsTheBuilderAlwaysDid(double extent, double cellSize)
    {
        Assert.Equal(OldRule(extent, cellSize), PlaneMesh.Intervals(extent, cellSize));
    }

    [Fact]
    public void AnAbsurdRatioSaturatesRatherThanWrapping()
    {
        // 30 mm at a picometer is 3e10 intervals: the old int cast gave int.MinValue, and then 4.
        Assert.Equal(1L << 35, PlaneMesh.Intervals(0.030, 1e-12));
        Assert.Equal(1L << 62, PlaneMesh.Intervals(1.0, 1e-300));
        Assert.Equal(1L << 62, PlaneMesh.Intervals(double.NaN, 1e-3));
        Assert.Equal(long.MaxValue, PlaneMesh.Product(1L << 40, 1L << 40));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(5, 8)]
    [InlineData(128, 128)]
    [InlineData(1_200_000_000, 1L << 31)]
    [InlineData(int.MaxValue, 1L << 31)]
    public void ADeclaredCountRoundsUpWithoutOverflowing(long declared, long expected)
    {
        // The doubling loop this replaced overflowed an int past 2^30 and never ended.
        Assert.Equal(expected, PlaneMesh.RoundUp(declared));
    }

    [Theory]
    [InlineData(0.048, 0.012, 5e-8)]
    [InlineData(0.048, 0.012, 1e-12)]
    [InlineData(0.300, 0.030, 1e-6)]
    public void TheSuggestionIsTheFinestCellThatFitsAfterPrinting(double spanX, double spanY, double requested)
    {
        var error = PlaneMesh.Refusal("/fields/0/solve/cellSize", spanX, spanY, requested, "mm");

        Assert.Equal(ErrorCodes.GridTooLarge, error.Code);
        Assert.Equal("/fields/0/solve/cellSize", error.Path);

        // Read the printed size back, as a reader would type it into the document.
        var text = error.Suggestion!;
        var printed = double.Parse(
            text["a cell size of ".Length..text.IndexOf(" mm", StringComparison.Ordinal)],
            NumberStyles.Float,
            CultureInfo.InvariantCulture);
        var cell = Quantity.From(printed, "mm").SiValue;

        var (x, y) = PlaneMesh.Counts(spanX, spanY, cell);
        Assert.True(PlaneMesh.Product(x, y) <= VolumeMesh.MaximumNodes);

        // Finest: the next power-of-two step finer on either axis is refused.
        var (fx, fy) = PlaneMesh.Counts(spanX, spanY, Math.Min(spanX / (x - 1), spanY / (y - 1)) * 0.999999);
        Assert.True(PlaneMesh.Product(fx, fy) > VolumeMesh.MaximumNodes);
    }

    [Fact]
    public void ASaturatedCountIsNotPrintedAsACount()
    {
        var error = PlaneMesh.Refusal("/x", 0.048, 0.012, 1e-15, "mm");

        Assert.Contains("more than 10^18", error.Constraint, StringComparison.Ordinal);
        Assert.DoesNotContain("9,223,372,036,854,775,807", error.Constraint, StringComparison.Ordinal);

        // An observed value is read as the exact count, and a saturated product is only a lower
        // bound, so it is left out rather than reported as long.MaxValue nodes.
        Assert.Null(error.Observed);
        Assert.Null(PlaneMesh.GridRefusal("/g", long.MaxValue / 4, long.MaxValue / 4).Observed);
    }

    [Fact]
    public void AnUnsaturatedCountIsObservedExactly()
    {
        // The control: a mesh past the limit but countable reports its node count.
        var error = PlaneMesh.Refusal("/x", 0.048, 0.012, 1e-6, "mm");
        var (x, y) = PlaneMesh.Counts(0.048, 0.012, 1e-6);

        Assert.NotNull(error.Observed);
        Assert.Equal((double)PlaneMesh.Product(x, y), error.Observed!.Value);
        Assert.NotNull(PlaneMesh.GridRefusal("/g", 20_000, 20_000).Observed);
    }
}
