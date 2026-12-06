using Einzel.Transport.Collisions;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// The members of a seeded ensemble draw from independent streams.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation here is a property of independent uniform draws - a
/// standard deviation of 1/sqrt(12) for the wrapped difference of two, a
/// correlation of zero with a sampling error of 1/sqrt(N), a tabulated
/// chi-square quantile - and none is a number this engine produced.
/// </para>
/// <para>
/// Each statistic is also applied to the seeding this replaced,
/// <c>new Random(seed + index)</c>, as the control: a test of independence that
/// the correlated spelling also passes is not a test of independence.
/// </para>
/// </remarks>
public sealed class MemberRandomTests(ITestOutputHelper output)
{
    private const int Members = 2000;

    /// <summary>The k-th draw of each of a run's members, under the mixed derivation.</summary>
    private static double[] Mixed(int seed, int draw, int members = Members) =>
        [.. Enumerable.Range(0, members).Select(member => Draw(new MemberRandom(seed, member), draw))];

    /// <summary>The same, under the spelling this type replaced.</summary>
    private static double[] Added(int seed, int draw, int members = Members) =>
        [.. Enumerable.Range(0, members).Select(member =>
        {
            var random = new Random(seed + member);
            var value = 0.0;
            for (var k = 0; k <= draw; k++)
            {
                value = random.NextDouble();
            }

            return value;
        })];

    private static double Draw(MemberRandom random, int draw)
    {
        var value = 0.0;
        for (var k = 0; k <= draw; k++)
        {
            value = random.NextDouble();
        }

        return value;
    }

    /// <summary>
    /// Standard deviation of the difference between consecutive members' k-th
    /// draws, wrapped onto [-1/2, 1/2).
    /// </summary>
    /// <remarks>
    /// Wrapped because a constant increment modulo one appears unwrapped as two
    /// values, c and c - 1. For independent uniforms the wrapped difference is
    /// itself uniform on [-1/2, 1/2), standard deviation 1/sqrt(12).
    /// </remarks>
    private static double WrappedDifferenceSpread(double[] draws)
    {
        var differences = new double[draws.Length - 1];
        for (var i = 0; i < differences.Length; i++)
        {
            var d = draws[i + 1] - draws[i];
            differences[i] = d - Math.Round(d);
        }

        var mean = differences.Average();
        return Math.Sqrt(differences.Sum(d => (d - mean) * (d - mean)) / (differences.Length - 1));
    }

    private static double Correlation(double[] a, double[] b)
    {
        var meanA = a.Average();
        var meanB = b.Average();
        double ab = 0.0, aa = 0.0, bb = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            ab += (a[i] - meanA) * (b[i] - meanB);
            aa += (a[i] - meanA) * (a[i] - meanA);
            bb += (b[i] - meanB) * (b[i] - meanB);
        }

        return ab / Math.Sqrt(aa * bb);
    }

    [Fact]
    public void TheDifferenceOfConsecutiveMembersDrawsIsNotAConstant()
    {
        // Independent: uniform on [-1/2, 1/2), so 1/sqrt(12) = 0.2887. The
        // estimate's own sampling error over 1999 differences is about 0.003
        // (relative sqrt((kurtosis - 1) / 4N) with kurtosis 1.8), so 0.02 is
        // more than six of them.
        var expected = 1.0 / Math.Sqrt(12.0);

        foreach (var draw in new[] { 0, 1, 2, 5, 17, 100 })
        {
            var mixed = WrappedDifferenceSpread(Mixed(20261124, draw));
            var added = WrappedDifferenceSpread(Added(20261124, draw));

            output.WriteLine(
                $"draw {draw,3}: spread of the wrapped difference, mixed {mixed:F4}, seed + index {added:E2}, independent {expected:F4}");

            Assert.InRange(mixed, expected - 0.02, expected + 0.02);

            // The control, and the defect: one constant over two thousand seeds.
            Assert.True(
                added < 1e-6,
                $"new Random(seed + index) was expected to give a constant increment at draw {draw} and gave a spread of {added:E2}; if .NET's seeded generator has changed, this control needs another correlated spelling.");
        }
    }

    [Fact]
    public void NearbyMembersAreUncorrelatedWithinTheirSamplingError()
    {
        // Under independence a sample correlation over N pairs is distributed
        // about zero with standard error 1/sqrt(N). Twenty-four correlations are
        // looked at, so four standard errors is a false alarm about once in
        // seven hundred - and the run is seeded, so it is always the same run.
        const int n = 20_000;
        var bound = 4.0 / Math.Sqrt(n);
        var worst = 0.0;

        foreach (var draw in new[] { 0, 1, 7 })
        {
            var draws = Mixed(42, draw, n + 8);

            for (var lag = 1; lag <= 8; lag++)
            {
                var r = Correlation(draws[..n], draws[lag..(lag + n)]);
                worst = Math.Max(worst, Math.Abs(r));
                Assert.InRange(r, -bound, bound);
            }
        }

        output.WriteLine($"worst of 24 member-to-member correlations {worst:F5}, bound {bound:F5} (4 / sqrt({n}))");

        // The control. With a constant increment c, member i's draw is the
        // fractional part of a + i c, a sawtooth in i, and a sawtooth is
        // correlated with itself at every lag.
        var added = Added(42, 0, n + 8);
        var worstAdded = Enumerable.Range(1, 8)
            .Max(lag => Math.Abs(Correlation(added[..n], added[lag..(lag + n)])));

        output.WriteLine($"worst of 8 under seed + index {worstAdded:F5}");
        Assert.True(worstAdded > 10.0 * bound);
    }

    [Fact]
    public void DrawsAcrossMembersAreUniform()
    {
        // Sixteen equal bins, fifteen degrees of freedom: the 99.9th percentile
        // of chi-square is 37.70 (tabulated).
        const int n = 32_000;
        const int bins = 16;

        foreach (var draw in new[] { 0, 3 })
        {
            var counts = new int[bins];
            foreach (var u in Mixed(7, draw, n))
            {
                Assert.InRange(u, 0.0, 1.0);
                Assert.NotEqual(1.0, u);
                counts[(int)(u * bins)]++;
            }

            var expected = (double)n / bins;
            var chiSquare = counts.Sum(c => (c - expected) * (c - expected) / expected);

            output.WriteLine($"draw {draw}: chi-square over {bins} bins {chiSquare:F2} (99.9th percentile 37.70)");
            Assert.True(chiSquare < 37.70, $"chi-square {chiSquare:F2}");
        }
    }

    [Fact]
    public void OneStreamIsUniformAndSeriallyUncorrelated()
    {
        const int n = 100_000;
        var random = new MemberRandom(1, 0);
        var draws = new double[n + 1];
        for (var i = 0; i <= n; i++)
        {
            draws[i] = random.NextDouble();
        }

        // Mean 1/2 with standard error 1/sqrt(12 N); variance 1/12, whose own
        // standard error at this N is 2.4e-4.
        var mean = draws.Average();
        var variance = draws.Sum(u => (u - mean) * (u - mean)) / n;
        var r = Correlation(draws[..n], draws[1..]);

        output.WriteLine($"mean {mean:F5}, variance {variance:F5} (1/12 = {1.0 / 12.0:F5}), lag-1 correlation {r:F5}");

        Assert.InRange(mean, 0.5 - (4.0 / Math.Sqrt(12.0 * n)), 0.5 + (4.0 / Math.Sqrt(12.0 * n)));
        Assert.InRange(variance, (1.0 / 12.0) - 0.001, (1.0 / 12.0) + 0.001);
        Assert.InRange(r, -4.0 / Math.Sqrt(n), 4.0 / Math.Sqrt(n));
    }

    [Fact]
    public void AMemberOfOneRunIsNotAMemberOfTheNextSeedsRun()
    {
        // seed + index made member i + 1 of seed s and member i of seed s + 1 the
        // same ion, so two runs "at different seeds" shared all but one of their
        // members. Likewise a leg must not be reachable as another member.
        var keys = new HashSet<ulong>();

        for (var seed = -3; seed < 60; seed++)
        {
            for (var member = 0; member < 60; member++)
            {
                for (var leg = 0; leg < 6; leg++)
                {
                    Assert.True(keys.Add(MemberRandom.Key(seed, member, leg)));
                }
            }
        }

        Assert.NotEqual(
            new MemberRandom(5, 1).NextUInt64(),
            new MemberRandom(6, 0).NextUInt64());

        // The spelling the sequenced path used: a leg was 1,000,003 members on.
        Assert.NotEqual(
            new MemberRandom(5, 0, leg: 1).NextUInt64(),
            new MemberRandom(5, 1_000_003, leg: 0).NextUInt64());
    }

    [Fact]
    public void TheMixingAvalanches()
    {
        // Flipping one input bit should flip half of the key's 64 on average.
        // Over 3 x 32 single-bit flips from each of 200 bases the mean Hamming
        // distance has a standard error of sqrt(16 / 19200) = 0.029 about 32, so
        // a band of half a bit is seventeen of them; and no single flip may
        // leave the key nearly unchanged, which is what an added index does.
        var total = 0L;
        var flips = 0;
        var least = 64;

        for (var b = 0; b < 200; b++)
        {
            var (seed, member, leg) = (b * 7919, b, b % 5);
            var key = MemberRandom.Key(seed, member, leg);

            for (var bit = 0; bit < 32; bit++)
            {
                foreach (var other in new[]
                {
                    MemberRandom.Key(seed ^ (1 << bit), member, leg),
                    MemberRandom.Key(seed, member ^ (1 << bit), leg),
                    MemberRandom.Key(seed, member, leg ^ (1 << bit)),
                })
                {
                    var distance = System.Numerics.BitOperations.PopCount(key ^ other);
                    total += distance;
                    flips++;
                    least = Math.Min(least, distance);
                }
            }
        }

        var meanDistance = (double)total / flips;
        output.WriteLine($"mean Hamming distance {meanDistance:F3} of 64 over {flips} single-bit flips, least {least}");

        Assert.InRange(meanDistance, 31.5, 32.5);
        Assert.True(least >= 8, $"a single-bit change moved only {least} bits of the key");
    }

    [Fact]
    public void AStreamIsDeterminedByItsSeedMemberAndLeg()
    {
        var a = new MemberRandom(20261205, 17, 2);
        var b = new MemberRandom(20261205, 17, 2);

        for (var k = 0; k < 1000; k++)
        {
            Assert.Equal(a.NextUInt64(), b.NextUInt64());
        }

        // A single ion is member zero, and an omitted leg is leg zero.
        Assert.Equal(new MemberRandom(9, 0).NextUInt64(), new MemberRandom(9, 0, 0).NextUInt64());
    }

    [Fact]
    public void ASamplersDrawsFollowItsMemberNotASum()
    {
        // The sampler-level statement of the same thing: member 1 of seed 5 and
        // member 0 of seed 6 used to schedule their first collision at the same
        // instant.
        var gas = new BackgroundGas
        {
            Model = CollisionModel.Langevin,
            PressureSi = 1.0,
            TemperatureK = 300.0,
            MassSi = 28.0134 * 1.66053906892e-27,
            PolarizabilitySi = 1.74e-30,
            CrossSectionSi = 250e-20,
        };

        double FirstEvent(int seed, int member, int leg = 0)
        {
            var sampler = new CollisionSampler(
                gas, 500.0 * 1.66053906892e-27, 1.602176634e-19, seed, member, leg);
            sampler.Start(0.0, 0.0);
            return sampler.NextEventSeconds;
        }

        Assert.True(double.IsFinite(FirstEvent(5, 1)));
        Assert.Equal(FirstEvent(5, 1), FirstEvent(5, 1));
        Assert.NotEqual(FirstEvent(5, 1), FirstEvent(6, 0));
        Assert.NotEqual(FirstEvent(5, 1), FirstEvent(5, 0));
        Assert.NotEqual(FirstEvent(5, 1), FirstEvent(5, 1, leg: 1));
    }
}
