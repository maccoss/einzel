using System.Globalization;
using Einzel.Commands;

namespace Einzel.Cli.Tests;

/// <summary>An interval says how sure a number is, whatever the digits it is written to.</summary>
public sealed class IntervalWordsTests
{
    /// <summary>From end to end where the two are told apart, and how far to the farther end where they are written alike.</summary>
    [Theory]
    [InlineData(5.0, 4.0, 7.0, "4 to 7")]
    [InlineData(72.4524, 72.45239999, 72.45240003, "give or take 3E-08")]
    [InlineData(72.4524, 72.45239997, 72.45240001, "give or take 3E-08")]
    [InlineData(-5.0, -5.0000001, -4.9999998, "give or take 2E-07")]
    [InlineData(5.0, 5.0, 5.0, null)]
    [InlineData(5.0, double.NegativeInfinity, 6.0, null)]
    [InlineData(5.0, 4.0, double.NaN, null)]
    public void AnIntervalSaysHowWideItIs(double value, double lower, double upper, string? expected) =>
        Assert.Equal(expected, IntervalWords.Of(value, lower, upper, x => x.ToString("G6", CultureInfo.InvariantCulture)));
}
