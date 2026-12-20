using TimsAxial;
using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// Why a trapped ion mobility tunnel gains less from a slow ramp than the fourth-root law says,
/// held against the published instrument. Uses the one-dimensional model in tools/tims-axial.
/// </summary>
public class TimsSlowRampTests(ITestOutputHelper output)
{
    private static double[] Scan(double ion, int condition, int[] scans, double start = PublishedTims.PlateauStart, bool sharp = false, bool steady = false)
    {
        var (mbar, speed) = PublishedTims.Conditions[condition];
        var (tunnel, field) = PublishedTims.Instrument(ion, mbar, speed, start, sharp, steady);
        return [.. scans.AsParallel().AsOrdered().Select(s =>
        {
            var ramp = field / Math.Pow(PublishedTims.Scans[s], -4);
            var got = AxialTims.Elute(tunnel, ramp, ramp / 20000, 0.015, 0.001);
            Assert.Equal(1.0, got.Collected, 6);
            return got.ResolvingPower;
        })];
    }

    private static double Exponent(double slower, double faster, int slow, int fast) =>
        Math.Log(slower / faster) / (4 * Math.Log(PublishedTims.Scans[slow] / PublishedTims.Scans[fast]));

    /// <summary>
    /// With the plateau the theory assumes - no rounding, one gas speed - the model is the
    /// authors' formula, which it shares nothing with but the physics.
    /// </summary>
    [Fact]
    public void ASharpPlateauInASteadyGasIsThePublishedFormula()
    {
        foreach (var condition in new[] { 0, 1 })
        {
            var (mbar, speed) = PublishedTims.Conditions[condition];
            int[] scans = [0, 4, 7];
            var model = Scan(0.713, condition, scans, sharp: true, steady: true);
            foreach (var (r, s) in model.Zip(scans))
            {
                var formula = PublishedTims.TheirFormula(0.713, mbar, speed, Math.Pow(PublishedTims.Scans[s], -4), 0.0085);
                output.WriteLine($"{mbar} mbar, scan {s}: {r:F1} against {formula:F1}");
                Assert.InRange(r / formula, 0.98, 1.04);
            }
        }
    }

    /// <summary>
    /// The instrument's measured resolving powers at 2.9 mbar, with nothing fitted: five ions over
    /// fifteenfold of scan rate. The formula is a fifth to two fifths above them.
    /// </summary>
    [Fact]
    public void TheMeasuredResolvingPowersAreReproduced()
    {
        int[] scans = [1, 3, 5, 7];
        double model = 0, square = 0, formula = 0;
        var n = 0;
        foreach (var (i, ion) in PublishedTims.Ions.Index())
        {
            foreach (var (r, s) in Scan(ion, 0, scans).Zip(scans))
            {
                var measured = PublishedTims.Measured[0][i][s];
                output.WriteLine($"K0 {ion}, scan {s}: {r:F1} against {measured:F1}");
                model += (r / measured) - 1;
                square += Math.Pow((r / measured) - 1, 2);
                formula += (PublishedTims.TheirFormula(ion, 2.9, 160, Math.Pow(PublishedTims.Scans[s], -4), 0.0085) / measured) - 1;
                n++;
            }
        }

        output.WriteLine($"mean {model / n:P1}, rms {Math.Sqrt(square / n):P1}, the formula's mean {formula / n:P1}");
        Assert.InRange(model / n, -0.03, 0.04);
        Assert.True(Math.Sqrt(square / n) < 0.05);
        Assert.InRange(formula / n, 0.2, 0.4);
    }

    /// <summary>
    /// A plateau no longer than the bore is wide is not flat on the axis, and that is what takes
    /// the exponent from the law's quarter to a fifth. The gas along this plateau is nearly steady
    /// and makes no difference to it.
    /// </summary>
    [Fact]
    public void TheBoreRoundingAShortPlateauIsWhatFlattensTheRamp()
    {
        int[] scans = [4, 7];
        double Of(double[] r) => Exponent(r[1], r[0], 7, 4);
        var sharp = Of(Scan(0.713, 0, scans, sharp: true, steady: true));
        var rounded = Of(Scan(0.713, 0, scans, steady: true));
        var real = Of(Scan(0.713, 0, scans));
        output.WriteLine($"sharp {sharp:F3}, rounded {rounded:F3}, rounded with the published gas {real:F3}");
        Assert.InRange(sharp, 0.24, 0.26);
        Assert.InRange(rounded, 0.18, 0.21);
        Assert.Equal(rounded, real, 0.01);
    }

    /// <summary>
    /// The drag on an ion goes as speed times pressure over temperature, which is the mass flow
    /// along the axis. The papers say it is nearly constant along the plateau. A straight line
    /// between the published end values, which is what an earlier gas file here used, is not.
    /// </summary>
    [Fact]
    public void ThePublishedGasPushesAlmostEvenlyAlongThePlateau()
    {
        static double Drag(double z)
        {
            var g = PublishedTims.Gas(z);
            return g.Speed * g.Mbar / g.Kelvin;
        }

        static double Straight(double z) => (75 + (55 * z / 45)) * (2.61 - (0.31 * z / 45));

        output.WriteLine($"published {Drag(23) / Drag(41):F3}, straight line {Straight(23) / Straight(41):F3}");
        Assert.InRange(Drag(23) / Drag(41), 0.96, 1.0);
        Assert.InRange(Straight(23) / Straight(41), 0.85, 0.88);
    }

    /// <summary>
    /// A ramp slow enough is ions leaking over the top of a barrier at its steady rate, computed
    /// with no time stepping at all. One field slope to the tunnel's end, 33 s, both widths taken
    /// from the standard deviation since a peak of leaking ions has a tail.
    /// </summary>
    [Fact]
    public void AVerySlowRampIsEscapeOverTheBarrier()
    {
        var x = PublishedTims.Nodes(1024);
        var h = x[1] - x[0];
        const double L = 0.046575, K = 0.0465;
        var wall = x.Select(q => q <= 0 || q >= L ? 0 : 200 * q / (L * L)).ToArray();
        var tunnel = new Tunnel(
            x, AxialTims.Potential(AxialTims.OnAxis(wall, h, PublishedTims.Bore), h), [.. x.Select(_ => 125.0)],
            [.. x.Select(_ => K)], [.. x.Select(_ => AxialTims.Diffusion(K, 300))]);
        var stepped = AxialTims.Elute(tunnel, 32.768, 32.768 / 60000, 0.02, 0.001).SpreadPower;
        var escape = AxialTims.EscapeLimit(tunnel, 32.768);
        var fast = AxialTims.Elute(tunnel, 0.032, 0.032 / 20000, 0.02, 0.001).SpreadPower;
        output.WriteLine($"stepped {stepped:F1}, escape {escape:F1}; at 32 ms {fast:F1} against {AxialTims.EscapeLimit(tunnel, 0.032):F1}");
        Assert.InRange(escape / stepped, 0.93, 1.07);
        Assert.True(AxialTims.EscapeLimit(tunnel, 0.032) < fast / 3, "the control: a fast ramp is not escape");
    }
}
