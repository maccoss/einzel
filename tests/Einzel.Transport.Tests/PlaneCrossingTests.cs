using Einzel.Core.Geometry;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// An ion is recorded where it crosses a declared plane, and the flight goes on.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is arithmetic the integrator has no part in: a uniform field's
/// <c>v0 t + a t^2 / 2</c>, a straight line's <c>L / v</c>, an ideal mirror's turn-round time
/// <c>2 v / a</c>, and the period of an ion between two of them.
/// </para>
/// <para>
/// The control for all of it is the flight that crosses no plane, which must be the
/// unrecorded flight to the last bit: a recorder that moved a flight it had nothing to say
/// about would move every result of a model that declared a plane anywhere.
/// </para>
/// </remarks>
public sealed class PlaneCrossingTests(ITestOutputHelper output)
{
    private static IonSpecies Ion => IonSpecies.FromMassToCharge(500.0, 1);

    private static PlaneCrossings At(params (Vec3 Point, Vec3 Normal)[] planes) => new(planes);

    private static (Vec3, Vec3) PlaneX(double x, double normal = 1.0) => (new Vec3(x, 0.0, 0.0), new Vec3(normal, 0.0, 0.0));

    [Fact]
    public void InAUniformFieldTheCrossingIsTheClosedForm()
    {
        var species = Ion;
        const double Field = 2.0e4;
        const double Speed = 1500.0;
        var acceleration = species.ChargeSi / species.MassSi * Field;

        // Three planes, crossed in order, the last with a normal the other way and not a unit
        // vector: neither changes where it is.
        double[] at = [0.002, 0.011, 0.025];
        var crossings = At(PlaneX(at[0]), PlaneX(at[1]), PlaneX(at[2], -3.5));

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, new Vec3(Speed, 40.0, -25.0)),
            species,
            UniformField.Create(new Vec3(Field, 0.0, 0.0)),
            new IntegrationSettings { RelativeTolerance = 1e-11, MaximumFlightTime = 12e-6 },
            crossings: crossings);

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.Equal(3, crossings.Crossings.Count);

        for (var k = 0; k < 3; k++)
        {
            var crossing = crossings.Crossings[k];
            var time = (-Speed + Math.Sqrt((Speed * Speed) + (2.0 * acceleration * at[k]))) / acceleration;
            var speed = Speed + (acceleration * time);

            output.WriteLine(
                $"plane at {at[k] * 1e3:F0} mm: t = {crossing.TimeSeconds * 1e6:F9} us against {time * 1e6:F9}, "
                + $"vx = {crossing.State.Velocity.X:F6} against {speed:F6}, x - plane = {crossing.State.Position.X - at[k]:E2} m");

            Assert.Equal(k, crossing.Plane);
            Assert.True(Math.Abs(crossing.TimeSeconds - time) <= 1e-9 * time);
            Assert.True(Math.Abs(crossing.State.Velocity.X - speed) <= 1e-9 * speed);
            Assert.True(Math.Abs(crossing.State.Position.X - at[k]) <= 1e-13);

            // Across the field nothing pushes: where it is on the plane is where a straight line is.
            Assert.True(Math.Abs(crossing.State.Position.Y - (40.0 * time)) <= 1e-12);
            Assert.True(Math.Abs(crossing.State.Position.Z - (-25.0 * time)) <= 1e-12);

            // Along the normal for the first two, against it for the plane whose normal faces back.
            Assert.Equal(k < 2 ? 1 : -1, crossing.Direction);
        }
    }

    [Fact]
    public void AFlightThatCrossesNoPlaneIsTheUnrecordedFlightToTheBit()
    {
        var mirror = IdealSingleStageReflectron.AtFirstOrderFocus(
            Ion, Quantity.From(4000.0, "V"), Quantity.From(50.0, "mm"));
        var settings = new IntegrationSettings { RelativeTolerance = 1e-10 };

        var plain = TrajectoryIntegrator.Integrate(
            mirror.LaunchState(), mirror.Species, mirror.Field, settings, mirror.DetectorPlane());

        // Deeper than the ion reaches, and behind where it starts and ends.
        var crossings = At(PlaneX(1.5 * mirror.PenetrationDepth), PlaneX(-2.0 * mirror.DriftLength));

        var recorded = TrajectoryIntegrator.Integrate(
            mirror.LaunchState(), mirror.Species, mirror.Field, settings, mirror.DetectorPlane(),
            crossings: crossings);

        Assert.Empty(crossings.Crossings);
        Assert.Equal(plain.FlightTimeSeconds, recorded.FlightTimeSeconds);
        Assert.Equal(plain.FinalState, recorded.FinalState);
        Assert.Equal(plain.AcceptedSteps, recorded.AcceptedSteps);
        Assert.Equal(plain.RejectedSteps, recorded.RejectedSteps);
        Assert.Equal(plain.MaximumRelativeEnergyDrift, recorded.MaximumRelativeEnergyDrift);
    }

    [Fact]
    public void ThroughAMirrorAPlaneIsCrossedTwiceAndTheFlightIsTheSame()
    {
        var mirror = IdealSingleStageReflectron.AtFirstOrderFocus(
            Ion, Quantity.From(4000.0, "V"), Quantity.From(50.0, "mm"));
        var settings = new IntegrationSettings { RelativeTolerance = 1e-11 };
        var speed = mirror.SpeedAt();
        var deceleration = mirror.MirrorDeceleration;

        // One plane in the drift and one inside the mirror, at 0.3 of the depth.
        var inDrift = -0.4 * mirror.DriftLength;
        var inMirror = 0.3 * mirror.PenetrationDepth;
        var crossings = At(PlaneX(inDrift), PlaneX(inMirror));

        var result = TrajectoryIntegrator.Integrate(
            mirror.LaunchState(), mirror.Species, mirror.Field, settings, mirror.DetectorPlane(),
            crossings: crossings);

        var total = mirror.ExactFlightTime();

        Assert.Equal(TrajectoryOutcome.StopConditionMet, result.Outcome);
        Assert.True(Math.Abs(result.FlightTimeSeconds - total) <= 1e-9 * total);
        Assert.Equal(4, crossings.Crossings.Count);

        // In the drift: a straight line each way.
        var driftIn = (mirror.DriftLength + inDrift) / speed;

        // In the mirror: v t - a t^2 / 2 = depth, and the same distance from the turn on the way out.
        var entered = mirror.DriftLength / speed;
        var toPlane = (speed - Math.Sqrt((speed * speed) - (2.0 * deceleration * inMirror))) / deceleration;

        (int Plane, double Time, int Direction, double Speed)[] expected =
        [
            (0, driftIn, 1, speed),
            (1, entered + toPlane, 1, speed - (deceleration * toPlane)),
            (1, total - entered - toPlane, -1, speed - (deceleration * toPlane)),
            (0, total - driftIn, -1, speed),
        ];

        for (var k = 0; k < 4; k++)
        {
            var crossing = crossings.Crossings[k];

            output.WriteLine(
                $"plane {crossing.Plane} {(crossing.Direction > 0 ? "in " : "out")}: t = {crossing.TimeSeconds * 1e6:F9} us "
                + $"against {expected[k].Time * 1e6:F9}, |v| = {crossing.State.Speed:F6} against {expected[k].Speed:F6}");

            Assert.Equal(expected[k].Plane, crossing.Plane);
            Assert.Equal(expected[k].Direction, crossing.Direction);
            Assert.True(Math.Abs(crossing.TimeSeconds - expected[k].Time) <= 1e-9 * total);
            Assert.True(Math.Abs(crossing.State.Speed - expected[k].Speed) <= 1e-8 * speed);
        }
    }

    [Fact]
    public void BetweenTwoMirrorsAMidPlaneIsCrossedOnceAHalfPeriod()
    {
        var species = Ion;
        const double Volts = 1000.0;
        const double HalfGap = 0.02;
        const double Gradient = 2.0e5;
        var speed = Math.Sqrt(2.0 * species.ChargeSi * Volts / species.MassSi);
        var deceleration = species.ChargeSi / species.MassSi * Gradient;

        // A mirror each side of a field-free gap: the ion goes back and forth for ever.
        var field = new SuperposedField(
        [
            HalfSpaceUniformField.Create(new Vec3(HalfGap, 0.0, 0.0), Vec3.UnitX, Quantity.Si(Gradient, Dimension.ElectricField)),
            HalfSpaceUniformField.Create(new Vec3(-HalfGap, 0.0, 0.0), new Vec3(-1.0, 0.0, 0.0), Quantity.Si(Gradient, Dimension.ElectricField)),
        ]);

        var halfPeriod = (2.0 * HalfGap / speed) + (2.0 * speed / deceleration);
        var first = 0.25 * HalfGap / speed;

        // Launched a quarter of the half-gap before the middle, so the first crossing is in the gap.
        var crossings = At(PlaneX(0.0));

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(new Vec3(-0.25 * HalfGap, 0.0, 0.0), new Vec3(speed, 0.0, 0.0)),
            species,
            field,
            new IntegrationSettings { RelativeTolerance = 1e-11, MaximumFlightTime = first + (20.25 * halfPeriod) },
            crossings: crossings);

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.Equal(21, crossings.Crossings.Count);

        var worst = 0.0;

        for (var k = 0; k < crossings.Crossings.Count; k++)
        {
            var crossing = crossings.Crossings[k];
            var expected = first + (k * halfPeriod);

            worst = Math.Max(worst, Math.Abs(crossing.TimeSeconds - expected) / halfPeriod);

            Assert.Equal(k % 2 == 0 ? 1 : -1, crossing.Direction);
            Assert.True(Math.Abs(crossing.State.Position.X) <= 1e-13);
            Assert.True(Math.Abs(crossing.State.Speed - speed) <= 1e-8 * speed);
        }

        output.WriteLine($"21 crossings a half period of {halfPeriod * 1e6:F6} us apart, the worst {worst:E2} of a half period out");

        // Twenty turn-rounds in an idealized, discontinuous field, each good to a part in ten
        // billion or so: the last crossing carries all of them.
        Assert.True(worst <= 1e-7);
    }

    [Fact]
    public void AnIonLaunchedOnAPlaneIsRecordedWhenItComesBackAndNotAsItLeaves()
    {
        var mirror = IdealSingleStageReflectron.AtFirstOrderFocus(
            Ion, Quantity.From(4000.0, "V"), Quantity.From(50.0, "mm"));

        // The plane the ion starts on, which is also the plane it is detected on.
        var crossings = At(PlaneX(-mirror.DriftLength));

        var result = TrajectoryIntegrator.Integrate(
            mirror.LaunchState(), mirror.Species, mirror.Field,
            new IntegrationSettings { RelativeTolerance = 1e-10 }, mirror.DetectorPlane(), crossings: crossings);

        // The flight ends on the detector, whether or not the recording plane took the landing.
        Assert.Equal(TrajectoryOutcome.StopConditionMet, result.Outcome);
        Assert.True(Math.Abs(result.FinalState.Position.X + mirror.DriftLength) <= 1e-12);
        Assert.True(Math.Abs(result.FlightTimeSeconds - mirror.ExactFlightTime()) <= 1e-9 * mirror.ExactFlightTime());

        // And nothing at launch: at most the return.
        Assert.True(crossings.Crossings.Count <= 1);
        Assert.All(crossings.Crossings, crossing => Assert.True(crossing.TimeSeconds > 0.5 * mirror.ExactFlightTime()));
    }

    [Fact]
    public void PastItsCapacityAFlightIsNoLongerLandedAndSaysSo()
    {
        var species = Ion;
        const double HalfGap = 0.02;
        const double Gradient = 2.0e5;
        var speed = Math.Sqrt(2.0 * species.ChargeSi * 1000.0 / species.MassSi);
        var halfPeriod = (2.0 * HalfGap / speed) + (2.0 * speed / (species.ChargeSi / species.MassSi * Gradient));

        var field = new SuperposedField(
        [
            HalfSpaceUniformField.Create(new Vec3(HalfGap, 0.0, 0.0), Vec3.UnitX, Quantity.Si(Gradient, Dimension.ElectricField)),
            HalfSpaceUniformField.Create(new Vec3(-HalfGap, 0.0, 0.0), new Vec3(-1.0, 0.0, 0.0), Quantity.Si(Gradient, Dimension.ElectricField)),
        ]);

        var crossings = new PlaneCrossings([PlaneX(0.0)], capacity: 3);

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(new Vec3(-0.25 * HalfGap, 0.0, 0.0), new Vec3(speed, 0.0, 0.0)),
            species, field,
            new IntegrationSettings { RelativeTolerance = 1e-10, MaximumFlightTime = 10.4 * halfPeriod },
            crossings: crossings);

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.Equal(3, crossings.Crossings.Count);
        Assert.True(crossings.Truncated);
    }

    [Fact]
    public void InADrivenFieldACrossingIsOnThePlane()
    {
        var species = Ion;

        // A quadrupole below its stability limit: the ion oscillates through y = 0.
        var field = IdealQuadrupoleRf.Create(
            Quantity.From(0.0, "V"), Quantity.From(150.0, "V"), Quantity.From(1.0e6, "Hz"), Quantity.From(4.0e-3, "m"));

        var crossings = At((Vec3.Zero, new Vec3(0.0, 1.0, 0.0)));

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(new Vec3(0.0, 4e-4, 0.0), new Vec3(0.0, 0.0, 300.0)),
            species, field,
            new IntegrationSettings { RelativeTolerance = 1e-10, MaximumFlightTime = 60e-6 },
            crossings: crossings);

        output.WriteLine($"{crossings.Crossings.Count} crossings of y = 0 in 60 us, {result.AcceptedSteps} steps");

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, result.Outcome);
        Assert.True(crossings.Crossings.Count >= 4, $"{crossings.Crossings.Count} crossings");

        for (var k = 0; k < crossings.Crossings.Count; k++)
        {
            var crossing = crossings.Crossings[k];

            Assert.True(Math.Abs(crossing.State.Position.Y) <= 1e-13, $"{crossing.State.Position.Y:E2} m off the plane");
            Assert.Equal(k % 2 == 0 ? -1 : 1, crossing.Direction);

            // Along the axis nothing pushes: the time of a crossing is where it is, over the speed.
            Assert.True(Math.Abs(crossing.State.Position.Z - (300.0 * crossing.TimeSeconds)) <= 1e-12);
        }
    }

    [Fact]
    public void APlaneWithNoDirectionIsRefused()
    {
        Assert.Throws<ArgumentException>(() => At((Vec3.Zero, Vec3.Zero)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaneCrossings([PlaneX(0.0)], capacity: 0));
    }
}
