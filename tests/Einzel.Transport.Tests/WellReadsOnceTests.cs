using Einzel.Core.Geometry;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Transport.Diffusion;

namespace Einzel.Transport.Tests;

/// <summary>The RF well reads the field once for each sample of the cycle.</summary>
public sealed class WellReadsOnceTests
{
    /// <summary>
    /// One read a sample, whether the samples fit on the stack or not, and the mean square the
    /// two passes over a cycle define.
    /// </summary>
    /// <param name="samples">Samples in a cycle.</param>
    [Theory]
    [InlineData(32)]
    [InlineData(200)]
    public void AWellReadsTheFieldOnceASample(int samples)
    {
        var rf = IdealQuadrupoleRf.Create(
            Quantity.From(20.0, "V"), Quantity.From(300.0, "V"), Quantity.From(1.0e6, "Hz"), Quantity.From(4.0, "mm"));
        var counting = new Counting(rf);
        var ion = IonSpecies.FromMassToCharge(500.0, 1);
        var well = new PonderomotiveField(counting, ion.ChargeSi, ion.MassSi, collisionRateSi: 0.0, samplesPerCycle: samples);
        var at = new Vec3(1.0e-3, 0.4e-3, 0.0);

        counting.Reads = 0;

        var volts = well.WellAt(in at);

        Assert.Equal(samples, counting.Reads);

        var mean = default(Vec3);

        for (var s = 0; s < samples; s++)
        {
            mean += rf.ElectricFieldAt(in at, well.PeriodSeconds * s / samples);
        }

        mean *= 1.0 / samples;

        var square = 0.0;

        for (var s = 0; s < samples; s++)
        {
            square += (rf.ElectricFieldAt(in at, well.PeriodSeconds * s / samples) - mean).LengthSquared;
        }

        var omega = 2.0 * Math.PI / well.PeriodSeconds;
        var expected = ion.ChargeSi * (square / samples) / (2.0 * ion.MassSi * omega * omega);

        Assert.InRange(volts, expected * (1.0 - 1.0e-13), expected * (1.0 + 1.0e-13));
    }

    private sealed class Counting(ITimeVaryingField inner) : ITimeVaryingField
    {
        public int Reads { get; set; }

        public double ResolutionLength => inner.ResolutionLength;

        public double OscillatingResolutionLength => inner.OscillatingResolutionLength;

        public double ShortestPeriodSeconds => inner.ShortestPeriodSeconds;

        public double MonochromaticPeriodSeconds => inner.MonochromaticPeriodSeconds;

        public Vec3 ElectricFieldAt(in Vec3 position, double timeSeconds)
        {
            Reads++;

            return inner.ElectricFieldAt(in position, timeSeconds);
        }

        public double PotentialAt(in Vec3 position, double timeSeconds) => inner.PotentialAt(in position, timeSeconds);

        public Vec3 ElectricFieldBefore(in Vec3 position, double switchSeconds) => inner.ElectricFieldBefore(in position, switchSeconds);

        public Vec3 ElectricFieldAt(in Vec3 position) => inner.ElectricFieldAt(in position);

        public double PotentialAt(in Vec3 position) => inner.PotentialAt(in position);

        public double FieldFreeRunLength(in Vec3 position, in Vec3 direction) => inner.FieldFreeRunLength(in position, in direction);

        public double SignedDistanceToDiscontinuity(in Vec3 position) => inner.SignedDistanceToDiscontinuity(in position);
    }
}
