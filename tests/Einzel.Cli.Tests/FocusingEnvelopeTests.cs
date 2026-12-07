using System.Text.Json;
using Einzel.Commands;
using Einzel.Core.Model;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The focusing coefficients each carry their own uncertainty, not one shared one.
/// </summary>
/// <remarks>
/// The envelope used to be the fit's RMS residual over the energy spread for c1, c2 and
/// c3 alike. That is about c1's error; c3 divides by the cube of the offset, so for the
/// same residual its error is larger by roughly the spread squared over the sample
/// count. Free flight is the case to ask: T goes as (1 + d)^(-1/2), a cubic cannot fit
/// it exactly, and the residual is the quartic and higher terms - deterministic, and so
/// the same on every run.
/// </remarks>
public sealed class FocusingEnvelopeTests(ITestOutputHelper output)
{
    [Fact]
    public void EachOrderCarriesItsOwnStandardError()
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(
            ExampleModels.Read("free-flight"), Io.ModelJson.Options)!;
        var (model, errors) = ModelValidator.Validate(document);

        Assert.Empty(errors);

        var widths = new double[3];

        for (var c = 0; c < 3; c++)
        {
            var measured = FiguresOfMerit.Measure($"focusingC{c + 1}", model!);

            Assert.NotNull(measured);

            // Every order here is many errors from zero, so none may be flagged as
            // indistinguishable from it - the gate is the coefficient's own error.
            Assert.DoesNotContain(measured!.Warnings, w => w.Code == "focusing.fit-residual");
            widths[c] = measured!.Uncertainty.WidthSi / 2.0;
            output.WriteLine($"c{c + 1} = {(measured.Uncertainty.LowerSi + measured.Uncertainty.UpperSi) / 2.0:E6} +/- {widths[c]:E3}");
        }

        // The expansion of (1 + d)^(-1/2) - nothing here was produced by the engine.
        Assert.True(widths[0] > 0.0);
        Assert.True(widths[1] > 5.0 * widths[0], $"c2 {widths[1]:E3} against c1 {widths[0]:E3}");
        Assert.True(widths[2] > 5.0 * widths[1], $"c3 {widths[2]:E3} against c2 {widths[1]:E3}");

        // c3 sits within its error of |Taylor| = 5/16. c2 does not: the even quartic term
        // aliases into c2 and moves it about fourteen of its errors from 3/8. A standard
        // error is the scatter a fit would show under noise, and a truncated expansion's
        // bias is not scatter - said here so nobody reads the c2 interval as covering it.
        var c3 = FiguresOfMerit.Measure("focusingC3", model!)!;
        Assert.InRange(Math.Abs(((c3.Uncertainty.LowerSi + c3.Uncertainty.UpperSi) / 2.0) - 0.3125) / widths[2], 0.0, 3.0);
    }
}
