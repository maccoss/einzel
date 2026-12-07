using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// In a gas, energy drift is measured between collisions, where energy is conserved, not
/// against the energy the ion was launched with.
/// </summary>
/// <remarks>
/// <para>
/// A collision changes the ion's energy on purpose. Measured against the launch energy, every
/// static-field flight in gas reported a relative drift of order one - the einzel-lens gallery's
/// gas series printed <c>ENERGY_DRIFT_EXCEEDS_BUDGET</c>, a non-suppressible validity violation,
/// on every hard-sphere run - which could not mean what it says and taught readers to skim the
/// class GRD-3 says must never be skimmed.
/// </para>
/// <para>
/// Between two collisions the field is static and the energy is conserved, so the reference is
/// taken again after each collision and ACC-4 stays a measurement of the integrator. The vacuum
/// flight of the same ion through the same field is the control: it must read what it always
/// read, to the bit.
/// </para>
/// </remarks>
public sealed class GasEnergyDriftTests(ITestOutputHelper output)
{
    private const double Dalton = 1.66053906892e-27;

    private static BackgroundGas Nitrogen(CollisionModel model) => new()
    {
        Model = model,
        PressureSi = 1.0,
        TemperatureK = 300.0,
        MassSi = 28.0134 * Dalton,
        CrossSectionSi = 250e-20,
        PolarizabilitySi = 1.74e-30,
    };

    private static TrajectoryResult Fly(CollisionSampler? sampler, Vec3 launchVelocity) =>
        TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, launchVelocity),
            IonSpecies.FromMassToCharge(500.0, 1),
            UniformField.Create(new Vec3(1000.0, 0.0, 0.0)),
            new IntegrationSettings { MaximumFlightTime = 50e-6, RelativeTolerance = 1e-10 },
            collisions: sampler);

    [Theory]
    [InlineData(CollisionModel.HardSphere)]
    [InlineData(CollisionModel.Langevin)]
    public void DriftInAGasIsMeasuredBetweenCollisions(CollisionModel model)
    {
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var launch = new Vec3(2000.0, 0.0, 0.0);
        var sampler = new CollisionSampler(Nitrogen(model), species.MassSi, species.ChargeSi, 77, member: 0);

        var gas = Fly(sampler, launch);
        var vacuum = Fly(null, launch);

        output.WriteLine(
            $"{model}: {sampler.Collisions} collisions, drift {gas.MaximumRelativeEnergyDrift:E3} "
            + $"against vacuum {vacuum.MaximumRelativeEnergyDrift:E3}");

        // The collisions are real, or the test proves nothing about them.
        Assert.True(sampler.Collisions >= 3, $"only {sampler.Collisions} collisions");

        // Measured, finite, and inside ACC-4's budget: the integrator conserves energy between
        // collisions as it does in vacuum.
        Assert.True(double.IsFinite(gas.MaximumRelativeEnergyDrift));
        Assert.True(gas.MaximumRelativeEnergyDrift < 1e-6, $"drift {gas.MaximumRelativeEnergyDrift:E3}");
    }

    [Fact]
    public void ACollisionCloserThanTheSmallestStepTakesTheReferenceAgainToo()
    {
        // A collision due sooner than the smallest step is applied where the ion stands, without
        // a step - the second of the integrator's two places a collision lands. A smallest step
        // of a nanosecond in 100 Pa of nitrogen, where collisions come every few tens of
        // nanoseconds, puts a share of them there.
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var gas = Nitrogen(CollisionModel.HardSphere) with { PressureSi = 100.0 };
        var sampler = new CollisionSampler(gas, species.MassSi, species.ChargeSi, 79, member: 0);

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, new Vec3(2000.0, 0.0, 0.0)),
            species,
            UniformField.Create(new Vec3(1000.0, 0.0, 0.0)),
            new IntegrationSettings { MaximumFlightTime = 20e-6, RelativeTolerance = 1e-10, MinimumStep = 1e-9 },
            collisions: sampler);

        output.WriteLine($"{sampler.Collisions} collisions, drift {result.MaximumRelativeEnergyDrift:E3}");

        Assert.True(sampler.Collisions >= 100, $"only {sampler.Collisions} collisions");
        Assert.True(result.MaximumRelativeEnergyDrift < 1e-6, $"drift {result.MaximumRelativeEnergyDrift:E3}");
    }

    [Fact]
    public void AVacuumFlightIsUnchanged()
    {
        // No sampler, so no reference is ever taken again: the same flight to the last bit as a
        // flight through the code before this change. Asserted on the drift itself against the
        // closed form for a uniform field, where the integrator is exact to rounding.
        var vacuum = Fly(null, new Vec3(2000.0, 0.0, 0.0));

        Assert.True(vacuum.MaximumRelativeEnergyDrift < 1e-12, $"drift {vacuum.MaximumRelativeEnergyDrift:E3}");
    }

    [Fact]
    public void AnIonReleasedAtRestAtZeroPotentialIsMeasuredOnceItHasCollided()
    {
        // At rest at zero potential there is no energy to be relative to, so the drift is
        // not-a-number in vacuum (absent, not zero). In a gas the first collision gives it a
        // thermal energy, and from there a drift is measurable.
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var sampler = new CollisionSampler(
            Nitrogen(CollisionModel.Langevin), species.MassSi, species.ChargeSi, 78, member: 0);

        var vacuum = Fly(null, Vec3.Zero);
        var gas = Fly(sampler, Vec3.Zero);

        output.WriteLine($"{sampler.Collisions} collisions, drift {gas.MaximumRelativeEnergyDrift:E3}");

        Assert.True(double.IsNaN(vacuum.MaximumRelativeEnergyDrift));
        Assert.True(sampler.Collisions >= 1);
        Assert.True(double.IsFinite(gas.MaximumRelativeEnergyDrift));
        Assert.True(gas.MaximumRelativeEnergyDrift < 1e-6, $"drift {gas.MaximumRelativeEnergyDrift:E3}");
    }

    [Fact]
    public void TheScaleDoesNotShrinkWhenACollisionLeavesTheTotalEnergyNearZero()
    {
        // A thermalised ion's total energy can pass near zero after a collision. Measured against
        // that, a drift of a part per billion of the flight's energy would read as a part per
        // thousand - the arithmetic of a small denominator, not the integrator. So the scale is
        // the largest total energy the flight has had at a reference.
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var field = UniformField.Create(Vec3.Zero);

        static double Speed(IonSpecies s, double joules) => Math.Sqrt(2.0 * joules / s.MassSi);

        const double Big = 1.6e-16;                 // about a kilo-electronvolt
        const double Small = 1e-6 * Big;            // what a collision left
        const double Error = 1e-9 * Big;            // what the integrator then got wrong

        long evaluations = 0;
        var initial = Big;
        var scale = Big;
        var drift = 0.0;

        TrajectoryIntegrator.RebaseEnergy(
            new PhaseState(Vec3.Zero, new Vec3(Speed(species, Small), 0.0, 0.0)),
            species, field, ref initial, ref scale, ref drift, ref evaluations);

        TrajectoryIntegrator.TrackEnergyDrift(
            new PhaseState(Vec3.Zero, new Vec3(Speed(species, Small + Error), 0.0, 0.0)),
            species, field, initial, scale, ref drift, ref evaluations);

        output.WriteLine($"scale {scale:E3} J, drift {drift:E3}");

        Assert.Equal(Big, scale);
        Assert.True(drift < 1e-8, $"drift {drift:E3}");
    }
}
