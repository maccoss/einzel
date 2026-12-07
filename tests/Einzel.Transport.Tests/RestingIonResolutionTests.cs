using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A single ion released at rest where the potential is zero still takes a step per resolution
/// length of the field it flies through.
/// </summary>
/// <remarks>
/// <para>
/// The single-ion path capped a step at the time to cross the field's resolution length at the
/// <em>launch</em> speed - the speed the ion would have at zero potential, from its total energy.
/// Released at rest at zero potential, the total energy is zero, that speed is zero, and the cap
/// was infinite for the whole flight. A review probe measured what that costs: an ion held at
/// earth by a staged field, then pushed through a solved lens, arrived 4.6 per cent early at
/// 10,845 m/s where the potentials allow 5,564 - while the space-charge packet, given a per-step
/// cap for the same case (PacketTimeGuardTests), was 3e-8 from a reference.
/// </para>
/// <para>
/// The fix is the packet's: where the launch gives no speed, the cap is taken each step from the
/// speed and acceleration the ion has now, and a step that carried the ion more than two lengths
/// is refused after the fact - which a field ramping up from zero needs, since at its first step
/// there is neither speed nor acceleration to predict from. A launch that does have a scale keeps
/// the cap it always had, so every such flight takes the steps it took before.
/// </para>
/// </remarks>
public sealed class RestingIonResolutionTests(ITestOutputHelper output)
{
    private static IonSpecies Ion => IonSpecies.FromMassToCharge(500.0, 1);

    private static TrajectoryStopFunction Never => (in PhaseState _) => 1.0;

    [Fact]
    public void AnIonFromRestAtZeroPotentialTakesAStepPerResolutionLength()
    {
        const double Volts = 1e3;
        const double Length = 1e-4;
        const double Ceiling = 1e-5;
        var species = Ion;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            species,
            new UniformWithResolution(Volts, Length),
            new IntegrationSettings { InitialStep = Ceiling, MaximumFlightTime = Ceiling },
            Never);

        var traveled = 0.5 * species.ChargeSi / species.MassSi * Volts * Ceiling * Ceiling;
        var lengths = traveled / Length;

        output.WriteLine($"{lengths:F2} resolution lengths, {result.AcceptedSteps} steps, {result.RejectedSteps} refused");

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.True(
            Math.Abs(result.FinalState.Position.X - traveled) <= 1e-9 * traveled,
            $"ended at {result.FinalState.Position.X:R} m against {traveled:R} m");

        // At most four lengths a step - the single-ion path's ResolutionCellsPerStep - so no fewer
        // steps than a quarter of the lengths; and not wildly more, so the bound is this cap's.
        Assert.True(result.AcceptedSteps >= Math.Floor(lengths / 4.0), $"{result.AcceptedSteps} steps across {lengths:F2} lengths");
        Assert.True(result.AcceptedSteps <= (lengths / 2.0) + 2, $"{result.AcceptedSteps} steps across {lengths:F2} lengths");

        // And set by the prediction, not by refusing steps after the fact: with an acceleration to
        // predict from, no step should overshoot.
        Assert.Equal(0, result.RejectedSteps);
    }

    [Fact]
    public void AnIonInAFieldRampingFromZeroDoesNotCrossTheGridInOneStep()
    {
        // Linear in time, so the position is a cubic Dormand-Prince integrates exactly: the error
        // estimate is zero and a first step as long as the flight would be accepted, about thirty
        // lengths in one, with nothing to predict a cap from at its start.
        const double Final = 1e3;
        const double Length = 1e-4;
        const double Ceiling = 1e-5;
        var species = Ion;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            species,
            new RampWithResolution(Final, Ceiling, Length),
            new IntegrationSettings { InitialStep = Ceiling, MaximumFlightTime = Ceiling },
            Never);

        var traveled = species.ChargeSi / species.MassSi * Final / Ceiling * Ceiling * Ceiling * Ceiling / 6.0;
        var lengths = traveled / Length;

        output.WriteLine($"{lengths:F2} resolution lengths, {result.AcceptedSteps} steps, {result.RejectedSteps} refused");

        Assert.True(
            Math.Abs(result.FinalState.Position.X - traveled) <= 1e-9 * traveled,
            $"ended at {result.FinalState.Position.X:R} m against {traveled:R} m");
        // Refused past twice four lengths, so at least an eighth as many steps as lengths.
        Assert.True(result.AcceptedSteps >= Math.Floor(lengths / 8.0), $"{result.AcceptedSteps} steps across {lengths:F2} lengths");
    }

    [Fact]
    public void ALaunchWithASpeedKeepsTheCapItHad()
    {
        // The control: launched moving, the launch speed is the scale and the cap is the old one,
        // so the step count is set by the length over that speed, as before.
        const double Length = 1e-4;
        var speed = 1e4;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, new Vec3(speed, 0.0, 0.0)),
            Ion,
            new UniformWithResolution(0.0, Length),
            new IntegrationSettings { InitialStep = 1e-5, MaximumFlightTime = 1e-5 },
            Never);

        var lengths = speed * 1e-5 / Length;

        // Four lengths a step at the launch speed, the cap as it always was.
        Assert.True(Math.Abs(result.AcceptedSteps - (lengths / 4.0)) <= 2, $"{result.AcceptedSteps} steps across {lengths:F2} lengths");
    }

    // A uniform field along x that says it is stored on a grid of the given resolution.
    private sealed class UniformWithResolution(double volts, double length) : IElectrostaticField
    {
        public double ResolutionLength => length;

        public Vec3 ElectricFieldAt(in Vec3 position) => new(volts, 0.0, 0.0);

        public double PotentialAt(in Vec3 position) => -volts * position.X;
    }

    // A uniform field along x rising linearly in time from zero, on a grid of the given resolution.
    private sealed class RampWithResolution(double finalVolts, double rampSeconds, double length) : ITimeVaryingField
    {
        public double ResolutionLength => length;

        public double ShortestPeriodSeconds => double.PositiveInfinity;

        public Vec3 ElectricFieldAt(in Vec3 position) => ElectricFieldAt(position, 0.0);

        public double PotentialAt(in Vec3 position) => PotentialAt(position, 0.0);

        public Vec3 ElectricFieldAt(in Vec3 position, double timeSeconds) =>
            new(finalVolts * timeSeconds / rampSeconds, 0.0, 0.0);

        public double PotentialAt(in Vec3 position, double timeSeconds) =>
            -finalVolts * timeSeconds / rampSeconds * position.X;

        public Vec3 ElectricFieldBefore(in Vec3 position, double switchSeconds) =>
            ElectricFieldAt(position, switchSeconds);
    }
}
