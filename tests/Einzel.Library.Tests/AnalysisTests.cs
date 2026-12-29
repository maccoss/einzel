using Einzel.Analysis;
using Einzel.Core.Results;

namespace Einzel.Library.Tests;

/// <summary>
/// The Class T figures of merit, checked against distributions whose answers are
/// known in closed form.
/// </summary>
public sealed class AnalysisTests
{
    /// <summary>Arrivals spread uniformly about a center.</summary>
    private static double[] Uniform(double center, double fullWidth, int count) =>
        [.. Enumerable.Range(0, count).Select(k => center - (fullWidth / 2.0) + (fullWidth * k / (count - 1)))];

    [Fact]
    public void ResolvingPowerFollowsTheHalfWidthConvention()
    {
        // R = t / (2 dt), the convention the analyzer literature uses. For a
        // uniform spread the central half-width is exactly half the full width.
        var peak = ArrivalTimePeak.FromArrivals(Uniform(100e-6, 8e-9, 1001), 1001);

        var halfWidth = peak.CentralWidthSeconds(0.5);
        Assert.Equal(4e-9, halfWidth, 1e-11);

        var (value, _, _, _) = peak.ResolvingPower();
        Assert.Equal(100e-6 / (2.0 * 4e-9), value.SiValue, 1.0);
    }

    [Fact]
    public void TheIntervalNarrowsAsTheEnsembleGrows()
    {
        // GRD-1: the same number from a hundred ions and from ten thousand must
        // not carry the same interval.
        var small = ArrivalTimePeak.FromArrivals(Uniform(100e-6, 8e-9, 101), 101);
        var large = ArrivalTimePeak.FromArrivals(Uniform(100e-6, 8e-9, 10001), 10001);

        var (_, smallInterval, _, _) = small.ResolvingPower();
        var (_, largeInterval, _, _) = large.ResolvingPower();

        Assert.True(
            largeInterval.WidthSi < smallInterval.WidthSi / 5.0,
            $"a hundredfold ensemble should narrow the interval about tenfold: "
            + $"{smallInterval.WidthSi:E3} against {largeInterval.WidthSi:E3}");
    }

    [Fact]
    public void ASmallEnsembleSaysSoRatherThanQuotingQuietly()
    {
        var peak = ArrivalTimePeak.FromArrivals(Uniform(100e-6, 8e-9, 20), 20);
        var (_, _, evidence, warnings) = peak.ResolvingPower();

        Assert.Contains(warnings, w => w.Code == "ENSEMBLE_SMALL");
        Assert.False(Assert.IsType<Evidence.Ensemble>(evidence).Converged);
    }

    [Fact]
    public void LostIonsAreReportedWithTheResolvingPowerTheySurvived()
    {
        // A very sharp peak made of three surviving ions is not a resolving power,
        // and the envelope has to say which it is.
        var peak = ArrivalTimePeak.FromArrivals(Uniform(100e-6, 8e-9, 400), 1000);
        var (_, _, _, warnings) = peak.ResolvingPower();

        Assert.Contains(warnings, w => w.Code == "ENSEMBLE_INCOMPLETE");

        var (transmission, _, _, _) = peak.Transmission();
        Assert.Equal(0.4, transmission.SiValue, 1e-12);

        // No more than all of them can arrive, nor fewer than none.
        var (_, all, _, _) = ArrivalTimePeak.FromArrivals(Uniform(100e-6, 8e-9, 20), 20).Transmission();
        Assert.Equal((0.95, 1.0), (Math.Round(all.LowerSi, 12), all.UpperSi));
    }

    [Fact]
    public void AGaussianPeakAgreesWithItsGaussianEquivalentWidth()
    {
        // Where the peak really is Gaussian the model-free and model-assuming
        // widths should track; it is their divergence that carries information.
        var random = new Random(20260824);
        var arrivals = new double[20000];

        for (var i = 0; i < arrivals.Length; i++)
        {
            // Box-Muller.
            var u1 = random.NextDouble();
            var u2 = random.NextDouble();
            arrivals[i] = 100e-6 + (2e-9 * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        var peak = ArrivalTimePeak.FromArrivals(arrivals, arrivals.Length);

        // For a Gaussian the central 76.1% width equals the FWHM.
        var fwhm = peak.CentralWidthSeconds(0.7610);

        Assert.Equal(peak.GaussianEquivalentFwhmSeconds, fwhm, fwhm * 0.05);
        Assert.InRange(Math.Abs(peak.Skewness), 0.0, 0.1);
    }

    [Fact]
    public void AOneSidedTailShowsUpAsSkew()
    {
        // A single-stage mirror away from focus puts a one-sided second-order tail
        // on the peak, and the sign says which side.
        var arrivals = new List<double>();

        for (var k = 0; k < 1000; k++)
        {
            var d = -0.05 + (0.1 * k / 999.0);
            arrivals.Add(100e-6 * (1.0 + (0.5 * d * d)));
        }

        var peak = ArrivalTimePeak.FromArrivals(arrivals, arrivals.Count);
        Assert.True(peak.Skewness > 0.5, $"a quadratic aberration should skew positive; got {peak.Skewness:F3}");
    }

    [Fact]
    public void APeakWithNoSpreadIsAValidityViolationNotAnInfiniteResolution()
    {
        var peak = ArrivalTimePeak.FromArrivals(Enumerable.Repeat(100e-6, 50), 50);
        var (_, _, _, warnings) = peak.ResolvingPower();

        Assert.Contains(warnings, w => w.Code == "PEAK_UNRESOLVED" && !w.IsSuppressible);
    }

    [Fact]
    public void FocusingAnalysisRecoversKnownCoefficients()
    {
        // A constructed T(d) whose coefficients are known exactly.
        var samples = new List<(double, double)>();

        for (var k = 0; k < 11; k++)
        {
            var d = -0.05 + (0.1 * k / 10.0);
            samples.Add((d, 100e-6 * (1.0 + (0.25 * d) - (0.5 * d * d) + (0.125 * d * d * d))));
        }

        var focus = FocusingAnalysis.Fit(samples);

        Assert.Equal(0.25, focus.Coefficients[0], 1e-6);
        Assert.Equal(-0.5, focus.Coefficients[1], 1e-6);
        Assert.Equal(0.125, focus.Coefficients[2], 1e-6);
        Assert.Equal(1, focus.BindingOrder);
        Assert.Equal(100e-6, focus.NominalFlightTime, 1e-12);
        Assert.True(focus.ResidualOfFit < 1e-9);
    }

    [Fact]
    public void ACanceledFirstOrderTermRaisesTheBindingOrder()
    {
        var samples = new List<(double, double)>();

        for (var k = 0; k < 11; k++)
        {
            var d = -0.05 + (0.1 * k / 10.0);
            samples.Add((d, 100e-6 * (1.0 + (0.4 * d * d))));
        }

        var focus = FocusingAnalysis.Fit(samples);

        Assert.Equal(2, focus.BindingOrder);
        Assert.Equal(0.4, focus.Coefficients[1], 1e-6);
    }

    [Fact]
    public void FreeFlightIsRecognizableFromItsCoefficients()
    {
        // The signature that caught a structurally broken analyzer model: an
        // arrival time going as one over the square root of energy is free flight,
        // whatever the optics are supposed to be doing.
        var samples = new List<(double, double)>();

        for (var k = 0; k < 11; k++)
        {
            var d = -0.05 + (0.1 * k / 10.0);
            samples.Add((d, 100e-6 / Math.Sqrt(1.0 + d)));
        }

        var focus = FocusingAnalysis.Fit(samples);

        Assert.Equal(-0.5, focus.Coefficients[0], 1e-3);
        Assert.Equal(0.375, focus.Coefficients[1], 1e-2);
        Assert.Equal(-0.3125, focus.Coefficients[2], 1e-1);
    }

    [Fact]
    public void EachCoefficientsStandardErrorIsItsOwnScatterUnderNoise()
    {
        // The reported standard errors must be the scatter each coefficient actually has
        // when the flight times carry noise of a known size - measured here by refitting
        // a known cubic two thousand times under fresh Gaussian noise on every sample,
        // the nominal's included, since T0 is a flown time like the rest. Treating T0 as
        // exact read c2's error at 0.47 of its scatter here.
        const int Trials = 2000;
        const double Sigma = 1e-5;
        var random = new Random(20261206);
        var draws = new double[3][];
        var reported = new double[3];

        for (var c = 0; c < 3; c++)
        {
            draws[c] = new double[Trials];
        }

        for (var t = 0; t < Trials; t++)
        {
            var samples = new List<(double, double)>();

            for (var k = 0; k < 11; k++)
            {
                var d = -0.05 + (0.1 * k / 10.0);
                var exact = 1.0 + (0.25 * d) - (0.5 * d * d) + (0.125 * d * d * d);
                var noise = Sigma * Gaussian(random);
                samples.Add((d, 100e-6 * (exact + noise)));
            }

            var focus = FocusingAnalysis.Fit(samples);

            for (var c = 0; c < 3; c++)
            {
                draws[c][t] = focus.Coefficients[c];
                reported[c] += focus.StandardErrors[c] * focus.StandardErrors[c] / Trials;
            }
        }

        for (var c = 0; c < 3; c++)
        {
            var mean = draws[c].Average();
            var scatter = Math.Sqrt(draws[c].Sum(x => (x - mean) * (x - mean)) / (Trials - 1));

            // The root of the mean reported variance, which is unbiased where the mean
            // reported error is not (E[s] < sigma at 7 degrees of freedom). A sample
            // standard deviation over 2000 draws is good to about 1.6%, so 5% is about
            // three of those.
            Assert.InRange(Math.Sqrt(reported[c]) / scatter, 0.95, 1.05);
        }

        for (var c = 0; c < 3; c++)
        {
            reported[c] = Math.Sqrt(reported[c]);
        }

        // And the orders differ by far more than that, which is what one shared half-width
        // hid: c3 divides by the cube of the offset.
        Assert.True(reported[2] > 100 * reported[0], $"c3 {reported[2]:E3} against c1 {reported[0]:E3}");
    }

    [Fact]
    public void TheHalfWidthCoversItsStatedLevelAtTheFiveSampleMinimum()
    {
        // Five evenly spaced samples, the fewest the focusing figures accept: a cubic leaves
        // one residual degree of freedom, where plus or minus one standard error covers half
        // the time. The Student t factor must bring each coefficient's interval back to 68%.
        const int Trials = 40000;
        const double Sigma = 1e-5;
        var random = new Random(20261207);
        var truth = new[] { 0.25, -0.5, 0.125 };
        var covered = new int[3];
        var bare = new int[3];

        for (var t = 0; t < Trials; t++)
        {
            var samples = new List<(double, double)>();

            for (var k = 0; k < 5; k++)
            {
                var d = -0.05 + (0.1 * k / 4.0);
                var exact = 1.0 + (truth[0] * d) + (truth[1] * d * d) + (truth[2] * d * d * d);
                samples.Add((d, 100e-6 * (exact + (Sigma * Gaussian(random)))));
            }

            var focus = FocusingAnalysis.Fit(samples);

            Assert.Equal(1, focus.DegreesOfFreedom);

            for (var c = 0; c < 3; c++)
            {
                var miss = Math.Abs(focus.Coefficients[c] - truth[c]);
                covered[c] += miss <= focus.HalfWidth(c, 0.68) ? 1 : 0;
                bare[c] += miss <= focus.StandardErrors[c] ? 1 : 0;
            }
        }

        // A binomial proportion over 40,000 trials has a standard error of 0.0023. Measured:
        // c1 0.677, c3 0.676 - the stated level - and c2 0.714, which is not sampling. The
        // nominal's noise shifts every target by one constant, an even power of the offset
        // absorbs part of it, and so for c2 alone the estimate and the residual are not
        // independent and the t factor is not exact at one degree of freedom. It errs wide,
        // which is the side a confidence statement may err on; asserted as such, so a change
        // that tips it narrow fails.
        Assert.InRange(covered[0] / (double)Trials, 0.67, 0.69);
        Assert.InRange(covered[1] / (double)Trials, 0.68, 0.73);
        Assert.InRange(covered[2] / (double)Trials, 0.67, 0.69);

        for (var c = 0; c < 3; c++)
        {
            // The control: one bare standard error is the 50% the review measured.
            Assert.InRange(bare[c] / (double)Trials, 0.48, 0.52);
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1e-9)]
    public void AScanThatCannotSeparateTheOrdersReportsNoErrorForAny(double nudge)
    {
        // Offsets of +/- 1/32 only: d^3 = d / 1024 at every sample, so c1 and c3 trade off
        // freely. A finite error on c1 would claim a value the scan never determined. The
        // nudged case moves one sample by a part in a billion, which leaves the columns
        // dependent to within rounding: the pivot is then a tiny number made of rounding
        // rather than an exact zero, and only a relative test refuses it.
        var a = 1.0 / 32;
        var samples = new List<(double, double)>();

        foreach (var d in new[] { -a, -a, 0.0, a, a * (1.0 + nudge) })
        {
            samples.Add((d, 100e-6 * (1.0 + (0.25 * d) - (0.5 * d * d))));
        }

        var focus = FocusingAnalysis.Fit(samples);

        Assert.All(focus.StandardErrors, e => Assert.True(double.IsPositiveInfinity(e), $"error {e:E3}"));
        Assert.True(double.IsNaN(focus.HalfWidth(0, 0.68)));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(1e6)]
    public void StudentsCriticalValueMatchesItsClosedForms(double degreesOfFreedom)
    {
        // Two-sided 68%: the one-sided quantile at p = 0.84. One degree of freedom is the
        // Cauchy, tan(pi (p - 1/2)); two is (2p - 1) / sqrt(2 p (1 - p)); a million is
        // the normal's 0.994457883.
        const double P = 0.84;
        var expected = degreesOfFreedom switch
        {
            1.0 => Math.Tan(Math.PI * (P - 0.5)),
            2.0 => ((2.0 * P) - 1.0) / Math.Sqrt(2.0 * P * (1.0 - P)),
            _ => 0.994457883209753,
        };

        Assert.Equal(expected, StudentT.TwoSidedCritical(0.68, degreesOfFreedom), 1e-6);
    }

    private static double Gaussian(Random random)
    {
        var u = 1.0 - random.NextDouble();
        var v = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2.0 * Math.PI * v);
    }

    [Fact]
    public void FittingNeedsEnoughSamplesForTheRequestedOrder()
    {
        var samples = new List<(double, double)> { (-0.01, 1e-6), (0.0, 1e-6), (0.01, 1e-6) };
        Assert.Throws<ArgumentException>(() => FocusingAnalysis.Fit(samples, maximumOrder: 5));
    }
}
