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

    [Fact]
    public void AnOutAndBackStepIsRefused()
    {
        // From review: a(t) = A u (1 - 2u), u = t / T, carries an ion from rest some 350
        // resolution lengths out and nearly back within one step, so its displacement alone says
        // the step was short. Its speed at the end of the step does not.
        const double Length = 1e-4;
        const double Ceiling = 1e-5;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new OutAndBack(2e10 * Ion.MassSi / Ion.ChargeSi, Ceiling, Length),
            new IntegrationSettings { InitialStep = Ceiling, MaximumFlightTime = Ceiling },
            Never);

        output.WriteLine($"{result.AcceptedSteps} steps, {result.RejectedSteps} refused");

        Assert.True(result.AcceptedSteps > 20, $"{result.AcceptedSteps} steps");
    }

    [Fact]
    public void AStepAtTheSmallestSizeIsNotExemptFromTheTravelCheck()
    {
        // From review: with the smallest step as long as the flight, the after-step check let a
        // step of the smallest size carry the ion thirty lengths. It must underflow instead.
        const double Final = 1e3;
        const double Length = 1e-4;
        const double Ceiling = 1e-5;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new RampWithResolution(Final, Ceiling, Length),
            new IntegrationSettings { InitialStep = Ceiling, MinimumStep = Ceiling, MaximumFlightTime = Ceiling },
            Never);

        Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, result.Outcome);
    }

    [Fact]
    public void AnIonFromRestThatSlowsDownDoesNotUnderflow()
    {
        // From review: the turning-point cap is a factor of the launch's characteristic speed over
        // the deceleration, and from rest at zero potential that speed is zero - so the first time
        // the ion slowed down the cap was zero and the flight underflowed. A field that pushes the
        // ion forward and then holds it back, with no grid.
        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new PushThenBrake(1e3, 2e-3),
            new IntegrationSettings { MaximumFlightTime = 5e-6 },
            Never);

        output.WriteLine($"{result.Outcome} at x = {result.FinalState.Position.X:R} m, v = {result.FinalState.Velocity.X:R} m/s");

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
    }

    [Fact]
    public void AnIonAtANearlyZeroPotentialIsTreatedAsAtRest()
    {
        // From review: released where the potential is a rounding residue rather than exactly
        // zero, the launch energy gives a characteristic speed of a fraction of a millimetre a
        // second, so neither resting-path guard applied and the turning-point cap was that tiny
        // speed over the deceleration - a flight that stalls the first time the ion slows.
        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new PushThenBrake(1e3, 2e-3, offsetVolts: 1e-14, length: 1e-4),
            new IntegrationSettings { MaximumFlightTime = 5e-6 },
            Never);

        output.WriteLine($"{result.Outcome} at x = {result.FinalState.Position.X:R} m, {result.AcceptedSteps} steps");

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.True(result.AcceptedSteps < 10_000, $"{result.AcceptedSteps} steps");

        // From review: and its energy drift is not divided by the residue.
        Assert.True(double.IsNaN(result.MaximumRelativeEnergyDrift), $"drift {result.MaximumRelativeEnergyDrift:G4}");
    }

    [Fact]
    public void AResidueLaunchInAnAnalyticFieldIsNotStalledByTheTurningPointCap()
    {
        // An analytic field declares no resolution, so a launch at a rounding-residue potential
        // is not judged at rest; its launch speed is a fraction of a millimetre a second, and the
        // turning-point cap scaled by that alone held a 5 us flight to 4,789,999 steps.
        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new PushThenBrake(1e3, 2e-3, offsetVolts: 1e-14),
            new IntegrationSettings { MaximumFlightTime = 5e-6 },
            Never);

        output.WriteLine($"{result.Outcome} at x = {result.FinalState.Position.X:R} m, {result.AcceptedSteps} steps");

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.True(result.AcceptedSteps < 20_000, $"{result.AcceptedSteps} steps");

        // The same flight from exactly zero potential, which takes the at-rest path; the residue
        // is ten femtovolts, so the two must land in the same place.
        var exact = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new PushThenBrake(1e3, 2e-3),
            new IntegrationSettings { MaximumFlightTime = 5e-6 },
            Never);

        Assert.True(
            Math.Abs(result.FinalState.Position.X - exact.FinalState.Position.X) < 1e-6 * exact.FinalState.Position.X,
            $"{result.FinalState.Position.X:R} against {exact.FinalState.Position.X:R} m");
    }

    [Fact]
    public void AResidueLaunchInAFieldThatIsZeroAtLaunchIsTreatedAsAtRest()
    {
        // From review: the test against the launch field cannot fire where the field there is
        // zero - a ramp switched on from nothing, with the potential a rounding residue.
        const double Length = 1e-4;
        const double Ceiling = 1e-5;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            new RampWithResolution(1e3, Ceiling, Length, offsetVolts: 1e-14),
            new IntegrationSettings { InitialStep = Ceiling, MaximumFlightTime = Ceiling },
            Never);

        var traveled = Ion.ChargeSi / Ion.MassSi * 1e3 * Ceiling * Ceiling / 6.0;

        output.WriteLine($"{result.AcceptedSteps} steps across {traveled / Length:F1} lengths");

        Assert.True(result.AcceptedSteps >= Math.Floor(traveled / Length / 8.0), $"{result.AcceptedSteps} steps");
    }

    // a(t) = (q/m) E(t) along x with E = amplitude u (1 - 2u), u = t / span.
    private sealed class OutAndBack(double amplitude, double span, double length) : ITimeVaryingField
    {
        public double ResolutionLength => length;

        public double ShortestPeriodSeconds => double.PositiveInfinity;

        public Vec3 ElectricFieldAt(in Vec3 position) => ElectricFieldAt(position, 0.0);

        public double PotentialAt(in Vec3 position) => PotentialAt(position, 0.0);

        public Vec3 ElectricFieldAt(in Vec3 position, double timeSeconds)
        {
            var u = timeSeconds / span;
            return new Vec3(amplitude * u * (1.0 - (2.0 * u)), 0.0, 0.0);
        }

        public double PotentialAt(in Vec3 position, double timeSeconds) =>
            -ElectricFieldAt(position, timeSeconds).X * position.X;

        public Vec3 ElectricFieldBefore(in Vec3 position, double switchSeconds) =>
            ElectricFieldAt(position, switchSeconds);
    }

    // +E for x below the brake point, -E beyond it, smoothly: E cos(pi x / 2d) up to 2d.
    private sealed class PushThenBrake(
        double volts, double distance, double offsetVolts = 0.0, double length = double.PositiveInfinity)
        : IElectrostaticField
    {
        public double ResolutionLength => length;

        public Vec3 ElectricFieldAt(in Vec3 position) =>
            new(volts * Math.Cos(Math.PI * position.X / (2.0 * distance)), 0.0, 0.0);

        public double PotentialAt(in Vec3 position) =>
            offsetVolts - (volts * (2.0 * distance / Math.PI) * Math.Sin(Math.PI * position.X / (2.0 * distance)));
    }

    // A uniform field along x that says it is stored on a grid of the given resolution.
    private sealed class UniformWithResolution(double volts, double length) : IElectrostaticField
    {
        public double ResolutionLength => length;

        public Vec3 ElectricFieldAt(in Vec3 position) => new(volts, 0.0, 0.0);

        public double PotentialAt(in Vec3 position) => -volts * position.X;
    }

    // A uniform field along x rising linearly in time from zero, on a grid of the given resolution.
    private sealed class RampWithResolution(double finalVolts, double rampSeconds, double length, double offsetVolts = 0.0) : ITimeVaryingField
    {
        public double ResolutionLength => length;

        public double ShortestPeriodSeconds => double.PositiveInfinity;

        public Vec3 ElectricFieldAt(in Vec3 position) => ElectricFieldAt(position, 0.0);

        public double PotentialAt(in Vec3 position) => PotentialAt(position, 0.0);

        public Vec3 ElectricFieldAt(in Vec3 position, double timeSeconds) =>
            new(finalVolts * timeSeconds / rampSeconds, 0.0, 0.0);

        public double PotentialAt(in Vec3 position, double timeSeconds) =>
            offsetVolts - (finalVolts * timeSeconds / rampSeconds * position.X);

        public Vec3 ElectricFieldBefore(in Vec3 position, double switchSeconds) =>
            ElectricFieldAt(position, switchSeconds);
    }
}
