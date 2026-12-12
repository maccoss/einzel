using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Magnetic;
using Einzel.Transport.Integration;
using Einzel.Transport.Interaction;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// The v x B force in the space-charge packet integrator, against closed forms the engine has
/// no part in and against the single-ion integrator.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is arithmetic written here from <c>m dv/dt = q (E + v x B)</c>: the
/// cyclotron orbit of each member where the mutual force is negligible, the rigid rotation of
/// two like charges about their midpoint where it is not (an exact solution, not the drift
/// approximation), the conservation of kinetic plus mutual potential energy, and a 180 degree
/// hard-edge sector.
/// </para>
/// <para>
/// The control for "a packet with no magnet is what it was" is a magnet of zero flux density:
/// the same packet through the same electric field wrapped as a magnetized field must end in
/// the same states at the same times after the same steps.
/// </para>
/// </remarks>
public sealed class PacketMagneticTests(ITestOutputHelper output)
{
    private const double FluxDensity = 0.5;

    private static IonSpecies Light => IonSpecies.FromMassToCharge(100.0, 1);

    private static double Omega(IonSpecies species, double b) => species.ChargeSi * b / species.MassSi;

    private static MagnetizedField Magnet(Vec3 b, IElectrostaticField? electric = null) =>
        MagnetizedField.Around(electric ?? FieldFreeSpace.Instance, new UniformMagneticField(b));

    private static double Never(in PhaseState state) => 1.0;

    /// <summary>The closed-form state of an ion in a uniform B along z after a time.</summary>
    private static PhaseState Orbit(in PhaseState start, double omega, double seconds)
    {
        var (sin, cos) = Math.SinCos(omega * seconds);
        var v = start.Velocity;

        // dv/dt = omega (v x z): v_x' = omega v_y, v_y' = -omega v_x.
        var velocity = new Vec3((v.X * cos) + (v.Y * sin), (-v.X * sin) + (v.Y * cos), v.Z);

        var position = start.Position + new Vec3(
            ((v.X * sin) + (v.Y * (1.0 - cos))) / omega,
            ((v.X * (cos - 1.0)) + (v.Y * sin)) / omega,
            v.Z * seconds);

        return new PhaseState(position, velocity);
    }

    private static PhaseState[] FarApart()
    {
        // Six members tens of millimeters apart, with different speeds and directions: one
        // period for all of them, a different radius for each.
        return
        [
            new PhaseState(new Vec3(0.00, 0.00, 0.00), new Vec3(43_000.0, 0.0, 0.0)),
            new PhaseState(new Vec3(0.05, 0.02, 0.01), new Vec3(0.0, 21_000.0, 1_500.0)),
            new PhaseState(new Vec3(-0.04, 0.03, -0.02), new Vec3(-30_000.0, 12_000.0, -700.0)),
            new PhaseState(new Vec3(0.02, -0.06, 0.03), new Vec3(9_000.0, -52_000.0, 0.0)),
            new PhaseState(new Vec3(-0.07, -0.05, 0.00), new Vec3(15_000.0, 15_000.0, 4_000.0)),
            new PhaseState(new Vec3(0.08, 0.07, -0.04), new Vec3(-61_000.0, -8_000.0, 250.0)),
        ];
    }

    [Theory]
    [InlineData(0.37, PacketParallelism.Serial)]
    [InlineData(1.0, PacketParallelism.Serial)]
    [InlineData(3.25, PacketParallelism.Serial)]
    [InlineData(3.25, PacketParallelism.Parallel)]
    public void EachMemberFollowsItsCyclotronOrbit(double turns, PacketParallelism members)
    {
        // One real ion spread over six macroparticles tens of millimeters apart: the mutual
        // acceleration is of order 1 m/s^2 against v omega of order 1e10, so over these times it
        // moves a member by picometers.
        var species = Light;
        var omega = Omega(species, FluxDensity);
        var period = 2.0 * Math.PI / omega;
        var launch = FarApart();

        var interaction = new CoulombInteraction(1.0, launch.Length, species.ChargeSi, species.MassSi, 1e-6);
        var settings = new IntegrationSettings
        {
            MaximumFlightTime = turns * period, RelativeTolerance = 1e-12, Members = members,
        };

        var result = PacketIntegrator.Fly(
            launch, species, Magnet(new Vec3(0.0, 0.0, FluxDensity)), interaction, settings, Never);

        var worstPosition = 0.0;
        var worstVelocity = 0.0;
        var worstRadius = 0.0;
        var worstAgainstSingle = 0.0;

        for (var k = 0; k < launch.Length; k++)
        {
            var member = result.Members[k];
            var expected = Orbit(in launch[k], omega, turns * period);

            var perpendicular = Math.Sqrt(
                (launch[k].Velocity.X * launch[k].Velocity.X) + (launch[k].Velocity.Y * launch[k].Velocity.Y));
            var radius = perpendicular / omega;

            // The guiding center, from the launch state alone: r_c = x + (v x z) / omega.
            var guide = launch[k].Position + new Vec3(launch[k].Velocity.Y / omega, -launch[k].Velocity.X / omega, 0.0);
            var from = member.FinalState.Position - guide;
            var measured = Math.Sqrt((from.X * from.X) + (from.Y * from.Y));

            Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, member.Outcome);
            Assert.Equal(turns * period, member.FlightTimeSeconds, 12);

            worstPosition = Math.Max(worstPosition, (member.FinalState.Position - expected.Position).Length / radius);
            worstVelocity = Math.Max(
                worstVelocity, (member.FinalState.Velocity - expected.Velocity).Length / launch[k].Speed);
            worstRadius = Math.Max(worstRadius, Math.Abs(measured - radius) / radius);

            var single = TrajectoryIntegrator.Integrate(
                launch[k], species, Magnet(new Vec3(0.0, 0.0, FluxDensity)), settings with { Members = PacketParallelism.Automatic });

            worstAgainstSingle = Math.Max(
                worstAgainstSingle, (member.FinalState.Position - single.FinalState.Position).Length / radius);
        }

        output.WriteLine(
            $"{turns} turns, {result.Steps} steps: position {worstPosition:E2} of a radius, velocity "
            + $"{worstVelocity:E2}, radius {worstRadius:E2}, against the single-ion flight {worstAgainstSingle:E2}");

        // 1e-8: four orders above the tolerance asked of the integrator over three turns, and
        // six below what a wrong sign, a missing stage or a field-free shortcut would leave.
        Assert.True(worstPosition < 1e-8, $"position {worstPosition:E2} of a radius from the closed form");
        Assert.True(worstVelocity < 1e-8, $"velocity {worstVelocity:E2} from the closed form");
        Assert.True(worstRadius < 1e-8, $"radius {worstRadius:E2} from m v / (q B)");
        Assert.True(worstAgainstSingle < 1e-8, $"{worstAgainstSingle:E2} of a radius from the single-ion flight");
    }

    [Fact]
    public void AMagnetOfZeroFluxDensityChangesNothingAboutAPushedPacket()
    {
        // The control for "a packet with no magnet is what it was": the same pushed packet
        // through a uniform electric field, and through that field carrying a magnet with no
        // flux density, which takes every magnetic branch of the integrator and adds v x 0.
        var species = Light;
        var electric = UniformField.Create(new Vec3(2_000.0, 0.0, 0.0));

        var launch = new[]
        {
            new PhaseState(new Vec3(0.0, 0.0, 0.0), new Vec3(1_200.0, 30.0, 0.0)),
            new PhaseState(new Vec3(2e-4, 1e-4, 0.0), new Vec3(1_150.0, -40.0, 20.0)),
            new PhaseState(new Vec3(-1e-4, 3e-4, 1e-4), new Vec3(1_250.0, 0.0, -35.0)),
            new PhaseState(new Vec3(1e-4, -2e-4, -2e-4), new Vec3(1_180.0, 55.0, 10.0)),
            new PhaseState(new Vec3(-3e-4, -1e-4, 2e-4), new Vec3(1_220.0, -15.0, -5.0)),
        };

        var settings = new IntegrationSettings { MaximumFlightTime = 2e-5, RelativeTolerance = 1e-10 };
        TrajectoryStopFunction detector = (in PhaseState s) => 0.02 - s.Position.X;

        PacketResult Fly(IElectrostaticField field) => PacketIntegrator.Fly(
            launch, species, field,
            new CoulombInteraction(5e5, launch.Length, species.ChargeSi, species.MassSi, 5e-5),
            settings, detector);

        var plain = Fly(electric);
        var magnetized = Fly(Magnet(Vec3.Zero, electric));

        Assert.Equal(plain.Steps, magnetized.Steps);
        Assert.Equal(plain.RejectedSteps, magnetized.RejectedSteps);

        for (var k = 0; k < launch.Length; k++)
        {
            Assert.Equal(TrajectoryOutcome.StopConditionMet, plain.Members[k].Outcome);
            Assert.Equal(plain.Members[k].Outcome, magnetized.Members[k].Outcome);
            Assert.Equal(plain.Members[k].FlightTimeSeconds, magnetized.Members[k].FlightTimeSeconds);
            Assert.Equal(plain.Members[k].FinalState.Position, magnetized.Members[k].FinalState.Position);
            Assert.Equal(plain.Members[k].FinalState.Velocity, magnetized.Members[k].FinalState.Velocity);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void TwoLikeIonsTurnAboutEachOtherAtTheClosedFormRate(int fieldSense)
    {
        // Two equal macroparticles of charge Q and mass M a distance d apart in a uniform B
        // along z. Their center of mass moves as one ion of that charge-to-mass ratio does
        // (the pair forces cancel), and their separation r obeys
        //
        //     M r'' = Q r' x B + 2 k Q^2 r / |r|^3 .
        //
        // A rigid rotation r(t) = R(W t) r(0) at constant |r| = d solves it exactly when
        //
        //     W^2 + s w_c W + w_E^2 = 0,   w_c = Q |B| / M,   w_E^2 = 2 k Q^2 / (M d^3),
        //
        // with s the sense of B along z. The slow root is the E x B (magnetron) rotation,
        //
        //     W = -s (w_c / 2) (1 - sqrt(1 - 4 w_E^2 / w_c^2)),
        //
        // clockwise seen from +z for a cation in B along +z, and -s w_E^2 / w_c = -2 k Q / (B d^3)
        // in the limit of a strong field - the drift E / B round a circle of radius d / 2. The
        // weight is chosen so 4 w_E^2 / w_c^2 = 0.2, where the exact rate is 5.6 per cent from
        // that limit, so the test is of the exact solution.
        var species = Light;
        var b = fieldSense * FluxDensity;
        var cyclotron = Omega(species, FluxDensity);
        const double separation = 1e-3;
        const double softening = 1e-9;

        // w_E^2 = 2 k q^2 w / (m (d^2 + eps^2)^(3/2)) with the softening the sum uses.
        var perWeight = 2.0 * CoulombInteraction.CoulombConstantSi * species.ChargeSi * species.ChargeSi
            / (species.MassSi * Math.Pow((separation * separation) + (softening * softening), 1.5));
        var weight = 0.05 * cyclotron * cyclotron / perWeight;
        var electricSquared = perWeight * weight;

        var rate = -fieldSense * 0.5 * cyclotron * (1.0 - Math.Sqrt(1.0 - (4.0 * electricSquared / (cyclotron * cyclotron))));
        var strongFieldLimit = -fieldSense * electricSquared / cyclotron;

        // The center of mass on a cyclotron orbit of its own, with a drift along B.
        var center = new PhaseState(new Vec3(0.01, -0.02, 0.003), new Vec3(2_000.0, 500.0, 300.0));
        var half = new Vec3(0.5 * separation, 0.0, 0.0);
        var spin = new Vec3(0.0, rate * 0.5 * separation, 0.0); // W z x (d/2) x

        var launch = new[]
        {
            new PhaseState(center.Position + half, center.Velocity + spin),
            new PhaseState(center.Position - half, center.Velocity - spin),
        };

        var seconds = 0.4 * 2.0 * Math.PI / Math.Abs(rate); // four tenths of a turn about each other
        var settings = new IntegrationSettings { MaximumFlightTime = seconds, RelativeTolerance = 1e-12 };

        var result = PacketIntegrator.Fly(
            launch, species, Magnet(new Vec3(0.0, 0.0, b)),
            new CoulombInteraction(2.0 * weight, 2, species.ChargeSi, species.MassSi, softening),
            settings, Never);

        var between = result.Members[0].FinalState.Position - result.Members[1].FinalState.Position;
        var middle = (result.Members[0].FinalState.Position + result.Members[1].FinalState.Position) * 0.5;

        var turned = Math.Atan2(between.Y, between.X);
        var expectedAngle = Math.IEEERemainder(rate * seconds, 2.0 * Math.PI);
        var expectedMiddle = Orbit(in center, fieldSense * cyclotron, seconds).Position;

        output.WriteLine(
            $"B {b:+0.0;-0.0} T: rate {rate:E6} rad/s (strong-field limit {strongFieldLimit:E6}), "
            + $"{seconds * cyclotron / (2.0 * Math.PI):F1} cyclotron periods, {result.Steps} steps; "
            + $"turned {turned:F9} rad against {expectedAngle:F9}; separation {between.Length / separation - 1.0:E2}; "
            + $"midpoint {(middle - expectedMiddle).Length:E2} m; out of plane {between.Z:E2} m");

        // 1e-7 of a radian and of the separation: the integrator is asked for 1e-12 a step over
        // some thousands of steps. The strong-field limit is 5.6e-2 from the exact rate, the
        // other sense of rotation 5 rad away, and a force with B at one stage only is not a
        // solution at all.
        Assert.Equal(expectedAngle, turned, 7);
        Assert.Equal(0.0, (between.Length / separation) - 1.0, 7);
        Assert.Equal(0.0, between.Z / separation, 7);
        Assert.True((middle - expectedMiddle).Length < 1e-9, $"midpoint {(middle - expectedMiddle).Length:E2} m off");
        Assert.True(Math.Abs((rate / strongFieldLimit) - 1.0) > 0.05, "the test is not of the strong-field limit");
    }

    [Theory]
    [InlineData(PacketParallelism.Serial)]
    [InlineData(PacketParallelism.Parallel)]
    public void BDoesNoWorkOnAPushedPacket(PacketParallelism members)
    {
        // Twenty-four macroparticles in a ball, thermal velocities, pushing on each other hard
        // enough to trade a fifth of their kinetic energy, for twenty cyclotron periods. The
        // magnetic force is perpendicular to each velocity, so kinetic plus mutual (Plummer)
        // potential energy is what it was.
        var species = Light;
        var period = 2.0 * Math.PI / Omega(species, FluxDensity);
        const int count = 24;
        const double softening = 2e-5;
        const double population = 6e3;

        var random = new Random(20261212);
        var launch = new PhaseState[count];

        for (var k = 0; k < count; k++)
        {
            Vec3 Draw(double scale) => new(
                scale * ((2.0 * random.NextDouble()) - 1.0),
                scale * ((2.0 * random.NextDouble()) - 1.0),
                scale * ((2.0 * random.NextDouble()) - 1.0));

            launch[k] = new PhaseState(Draw(2e-4), Draw(300.0));
        }

        var weight = population / count;
        var macroMass = species.MassSi * weight;
        var macroCharge = species.ChargeSi * weight;

        double Energy(Func<int, PhaseState> at)
        {
            var kinetic = 0.0;
            var mutual = 0.0;

            for (var i = 0; i < count; i++)
            {
                kinetic += 0.5 * macroMass * at(i).Velocity.LengthSquared;

                for (var j = i + 1; j < count; j++)
                {
                    var apart = (at(i).Position - at(j).Position).LengthSquared + (softening * softening);
                    mutual += CoulombInteraction.CoulombConstantSi * macroCharge * macroCharge / Math.Sqrt(apart);
                }
            }

            return kinetic + mutual;
        }

        double Kinetic(Func<int, PhaseState> at) =>
            Enumerable.Range(0, count).Sum(i => 0.5 * macroMass * at(i).Velocity.LengthSquared);

        var settings = new IntegrationSettings
        {
            MaximumFlightTime = 20.0 * period,
            RelativeTolerance = 1e-11,
            AbsolutePositionTolerance = 1e-13,
            AbsoluteVelocityTolerance = 1e-7,
            Members = members,
        };

        var result = PacketIntegrator.Fly(
            launch, species, Magnet(new Vec3(0.0, 0.0, FluxDensity)),
            new CoulombInteraction(population, count, species.ChargeSi, species.MassSi, softening),
            settings, Never);

        var before = Energy(k => launch[k]);
        var after = Energy(k => result.Members[k].FinalState);
        var traded = Math.Abs(Kinetic(k => result.Members[k].FinalState) - Kinetic(k => launch[k])) / before;
        var drift = Math.Abs(after - before) / before;

        output.WriteLine(
            $"{result.Steps} steps ({result.RejectedSteps} refused) over 20 periods: energy drift {drift:E2}, "
            + $"kinetic energy changed by {traded:E2} of the total, imbalance {result.MaximumInteractionImbalance:E2}");

        // 1e-7: the tolerance asked is 1e-11 a step over a few thousand steps. The kinetic
        // energy alone moves by more than a hundredth of the total, so this is not a packet in
        // which nothing happened.
        Assert.True(traded > 1e-2, $"the mutual force moved only {traded:E2} of the energy");
        Assert.True(drift < 1e-7, $"kinetic plus mutual potential energy drifted {drift:E2}");
    }

    [Fact]
    public void AMemberLandsOnADetectorPlaneWhereItsArcCrossesIt()
    {
        // The cyclotron example of the corpus, as a packet: launched along +x, each member first
        // crosses the plane half a radius behind its launch seven twelfths of the way round, so
        // at (7/6) pi m / (q B) whatever its height or its drift along B. Between two steps the
        // path is an arc, and a landing on the chord is a part in 1e5 late.
        var species = Light;
        var omega = Omega(species, FluxDensity);
        const double speed = 43_000.0;
        var radius = speed / omega;
        var seconds = 7.0 * Math.PI / (6.0 * omega);

        var launch = new[]
        {
            new PhaseState(new Vec3(0.0, 0.00, 0.00), new Vec3(speed, 0.0, 0.0)),
            new PhaseState(new Vec3(0.0, 0.03, 0.01), new Vec3(speed, 0.0, 900.0)),
            new PhaseState(new Vec3(0.0, -0.05, -0.02), new Vec3(speed, 0.0, -2_500.0)),
        };

        TrajectoryStopFunction plane = (in PhaseState s) => s.Position.X + (0.5 * radius);

        var result = PacketIntegrator.Fly(
            launch, species, Magnet(new Vec3(0.0, 0.0, FluxDensity)),
            new CoulombInteraction(1.0, launch.Length, species.ChargeSi, species.MassSi, 1e-6),
            new IntegrationSettings { MaximumFlightTime = 1e-3, RelativeTolerance = 1e-11 }, plane);

        for (var k = 0; k < launch.Length; k++)
        {
            var member = result.Members[k];
            var expected = Orbit(in launch[k], omega, seconds);

            output.WriteLine(
                $"member {k}: time {(member.FlightTimeSeconds / seconds) - 1.0:E2} from (7/6) pi m / (q B), place "
                + $"{(member.FinalState.Position - expected.Position).Length / radius:E2} of a radius");

            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);
            Assert.Equal(0.0, (member.FlightTimeSeconds / seconds) - 1.0, 8);
            Assert.True((member.FinalState.Position - expected.Position).Length < 1e-8 * radius);
            Assert.True((member.FinalState.Velocity - expected.Velocity).Length < 1e-8 * speed);
        }
    }

    private static FieldRegion HalfSpaceBox() => new(0.0, 5.0, -5.0, 5.0, -5.0, 5.0);

    [Fact]
    public void AHardEdgeSectorTurnsEveryMemberThroughItsOwnSemicircle()
    {
        // Members launched 15 mm in front of a magnet filling x >= 0, at different speeds and
        // heights, one of them going in at an angle. Each goes round half a circle of its own
        // radius and comes back out: a head-on member returns to its launch plane 2 r lower,
        // reversed, after 2 (15 mm) / v + pi / omega. The packet cannot land a member on the
        // face - the step is shared - so it stops short of the first arrival and steps through
        // from within a picometer; this is the test that that crossing takes B from the right
        // side on both the way in and the way out.
        var species = Light;
        var omega = Omega(species, FluxDensity);
        const double approach = 0.015;

        var field = MagnetizedField.Around(
            FieldFreeSpace.Instance,
            new BoundedMagneticField(new UniformMagneticField(new Vec3(0.0, 0.0, FluxDensity)), HalfSpaceBox()));

        var launch = new[]
        {
            new PhaseState(new Vec3(-approach, 0.00, 0.0), new Vec3(43_000.0, 0.0, 0.0)),
            new PhaseState(new Vec3(-approach, 0.40, 0.0), new Vec3(30_000.0, 0.0, 0.0)),
            new PhaseState(new Vec3(-approach, 0.80, 0.0), new Vec3(52_000.0, 0.0, 800.0)),
            new PhaseState(new Vec3(-approach, 1.20, 0.0), new Vec3(28_000.0, 21_000.0, 0.0)),
        };

        var settings = new IntegrationSettings { MaximumFlightTime = 1e-3, RelativeTolerance = 1e-12 };
        TrajectoryStopFunction backAtTheLaunchPlane = (in PhaseState s) => s.Position.X + approach;

        var result = PacketIntegrator.Fly(
            launch, species, field,
            new CoulombInteraction(1.0, launch.Length, species.ChargeSi, species.MassSi, 1e-6),
            settings, backAtTheLaunchPlane);

        var worstPlace = 0.0;
        var worstTime = 0.0;
        var worstVelocity = 0.0;

        for (var k = 0; k < launch.Length; k++)
        {
            var v = launch[k].Velocity;
            var perpendicular = Math.Sqrt((v.X * v.X) + (v.Y * v.Y));
            var radius = perpendicular / omega;

            // Straight to the face, round the circle until x is zero again, straight back. A
            // member entering at an angle a above the x axis turns through pi + 2a.
            var angle = Math.Atan2(v.Y, v.X);
            var toFace = approach / v.X;
            var inside = (Math.PI + (2.0 * angle)) / omega;
            var seconds = (2.0 * toFace) + inside;

            var entry = launch[k].Position + (v * toFace);
            var exit = Orbit(new PhaseState(entry, v), omega, inside);
            var expected = new PhaseState(exit.Position + (exit.Velocity * toFace), exit.Velocity);

            var member = result.Members[k];

            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);

            worstPlace = Math.Max(worstPlace, (member.FinalState.Position - expected.Position).Length / radius);
            worstTime = Math.Max(worstTime, Math.Abs((member.FlightTimeSeconds / seconds) - 1.0));
            worstVelocity = Math.Max(worstVelocity, (member.FinalState.Velocity - expected.Velocity).Length / perpendicular);

            if (k == 0)
            {
                // The head-on member, in the textbook's own words: 2 r lower and reversed.
                Assert.Equal(-2.0 * radius, member.FinalState.Position.Y, 9);
                Assert.Equal(-v.X, member.FinalState.Velocity.X, 3);
            }
        }

        output.WriteLine(
            $"{result.Steps} steps ({result.RejectedSteps} refused): place {worstPlace:E2} of a radius, time "
            + $"{worstTime:E2}, velocity {worstVelocity:E2}");

        // 1e-8: a member steps through each face from within a picometer of it, a part in 1e11
        // of these radii, at a tolerance of 1e-12. A first step inside the magnet taken with no
        // B, or a first step outside taken with it, is a part in a hundred.
        // And no step refused: every stage of a step takes B from the side the step started on,
        // so a step that ends on a face has no stage that looked across it. Stages that take B
        // where they are make the same flight by having the error controller throw steps away.
        Assert.Equal(0, result.RejectedSteps);
        Assert.True(worstPlace < 1e-8, $"exit {worstPlace:E2} of a radius from the closed form");
        Assert.True(worstTime < 1e-8, $"time {worstTime:E2} from the closed form");
        Assert.True(worstVelocity < 1e-8, $"velocity {worstVelocity:E2} from the closed form");
    }

    [Fact]
    public void AMemberPulledFromRestIntoAThinMagnetIsNotCarriedThroughIt()
    {
        // Released at rest 5 mm in front of a 2 mm magnet in a uniform electric field along x.
        // It has no speed, so the distance over the speed caps nothing; the cap that knows its
        // acceleration stops the step at the entrance. Across the magnet the velocity turns by
        // q B L / m about z whatever the electric field does along x, so behind it
        // v_y = -omega L exactly (v_y' = -omega v_x integrates to -omega times the distance).
        var species = Light;
        var omega = Omega(species, FluxDensity);
        const double thickness = 2e-3;

        var field = MagnetizedField.Around(
            UniformField.Create(new Vec3(1e5, 0.0, 0.0)),
            new BoundedMagneticField(
                new UniformMagneticField(new Vec3(0.0, 0.0, FluxDensity)),
                new FieldRegion(0.005, 0.005 + thickness, -1.0, 1.0, -1.0, 1.0)));

        var launch = new[]
        {
            new PhaseState(new Vec3(0.0, 0.0, 0.0), Vec3.Zero),
            new PhaseState(new Vec3(0.0, 0.1, 0.0), Vec3.Zero),
        };

        var settings = new IntegrationSettings { MaximumFlightTime = 1e-3, RelativeTolerance = 1e-12 };
        TrajectoryStopFunction behind = (in PhaseState s) => 0.012 - s.Position.X;

        var result = PacketIntegrator.Fly(
            launch, species, field,
            new CoulombInteraction(1.0, launch.Length, species.ChargeSi, species.MassSi, 1e-6),
            settings, behind);

        foreach (var member in result.Members)
        {
            output.WriteLine($"v_y behind the magnet {member.FinalState.Velocity.Y:F6} m/s against {-omega * thickness:F6}");
            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);
            Assert.Equal(1.0, member.FinalState.Velocity.Y / (-omega * thickness), 7);
        }
    }

    [Theory]
    [InlineData(1e-12, 7)]
    [InlineData(1e-6, 4)]
    [InlineData(1e-2, 2)]
    public void AFastMemberThroughAThinMagnetIsTurnedByItsThicknessAndNoMore(double tolerance, int digits)
    {
        // Head on at 43 km/s through 2 mm of half a tesla, in no electric field. The member
        // reaches the entrance face in one step, and the step after it starts on that face: with
        // nothing but the cyclotron cap to hold it, that step ran 28 mm with the magnet's B
        // applied all the way, fourteen times the magnet's thickness. v_y' = -omega v_x, so the
        // velocity behind the magnet is turned by exactly -omega L across the beam, whatever the
        // speed. At a tight tolerance the error controller refuses such a step for its own
        // reasons and hides the fault, so the same flight is also made at a loose one, where it
        // is the cap on the step from the face that keeps the member inside the magnet.
        var species = Light;
        var omega = Omega(species, FluxDensity);
        const double thickness = 2e-3;

        var field = MagnetizedField.Around(
            FieldFreeSpace.Instance,
            new BoundedMagneticField(
                new UniformMagneticField(new Vec3(0.0, 0.0, FluxDensity)),
                new FieldRegion(0.005, 0.005 + thickness, -1.0, 1.0, -1.0, 1.0)));

        var launch = new[]
        {
            new PhaseState(new Vec3(0.0, 0.0, 0.0), new Vec3(43_000.0, 0.0, 0.0)),
            // The second member is a long way behind, so that it is nowhere near a face while
            // the first goes through: a member about to arrive caps the shared step for both.
            new PhaseState(new Vec3(-0.2, 0.2, 0.0), new Vec3(27_000.0, 0.0, 500.0)),
        };

        TrajectoryStopFunction behind = (in PhaseState s) => 0.05 - s.Position.X;

        var result = PacketIntegrator.Fly(
            launch, species, field,
            new CoulombInteraction(1.0, launch.Length, species.ChargeSi, species.MassSi, 1e-6),
            new IntegrationSettings
            {
                MaximumFlightTime = 1e-3,
                RelativeTolerance = tolerance,
                AbsolutePositionTolerance = tolerance * 1e-3,
                AbsoluteVelocityTolerance = tolerance * 1e3,
            },
            behind);

        for (var k = 0; k < launch.Length; k++)
        {
            var member = result.Members[k];

            output.WriteLine(
                $"member {k}: v_y behind the magnet {member.FinalState.Velocity.Y:F6} m/s against {-omega * thickness:F6}; "
                + $"speed {member.FinalState.Speed / launch[k].Speed - 1.0:E2} from the launch speed; {result.Steps} steps");

            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);
            Assert.Equal(1.0, member.FinalState.Velocity.Y / (-omega * thickness), digits);
            Assert.Equal(1.0, member.FinalState.Speed / launch[k].Speed, digits);
        }
    }

    // A uniform electric field along x that rises in proportion to the time, from nothing.
    private sealed class Ramp(double voltsPerMeterPerSecond) : ITimeVaryingField
    {
        public double ShortestPeriodSeconds => double.PositiveInfinity;

        public Vec3 ElectricFieldAt(in Vec3 position) => ElectricFieldAt(position, 0.0);

        public double PotentialAt(in Vec3 position) => PotentialAt(position, 0.0);

        public Vec3 ElectricFieldAt(in Vec3 position, double timeSeconds) =>
            new(voltsPerMeterPerSecond * timeSeconds, 0.0, 0.0);

        public double PotentialAt(in Vec3 position, double timeSeconds) =>
            -voltsPerMeterPerSecond * timeSeconds * position.X;

        public Vec3 ElectricFieldBefore(in Vec3 position, double switchSeconds) =>
            ElectricFieldAt(position, switchSeconds);
    }

    [Theory]
    [InlineData(0.005, 1e-12, 7)]
    [InlineData(-0.001, 1e-12, 7)]
    [InlineData(-0.001, 1e-6, 4)]
    public void AFieldRampingUpFromNothingDoesNotCarryAMemberThroughAMagnet(double entrance, double tolerance, int digits)
    {
        // At rest, in an electric field that is zero at the start and rises in proportion to
        // the time, with the first step named as a microsecond: the member has neither speed nor
        // acceleration to predict an arrival from, its position is a cubic in time, which the
        // integrator has exactly and so accepts, and the one step carries it 40 mm - through a
        // 2 mm magnet standing 5 mm away - with every stage on the side it started, where
        // there is no B. (The ramp is steep so that the member reaches the magnet at 30 km/s:
        // at a few hundred meters a second it would not cross 2 mm of half a tesla at all.) Behind the magnet v_y = -omega L whatever the electric field along x
        // did, as above. The field is driven, so this is also a packet in a magnet beside an
        // electric field that changes with time.
        //
        // And with the magnet's entrance behind the member, so that it starts at rest inside:
        // the same step carries it out through the far face and 30 mm on with B applied all the
        // way. It should be turned by the 2 mm or 1 mm of magnet it crossed.
        var species = Light;
        var omega = Omega(species, FluxDensity);
        const double RampRate = 2.5e11; // volts per meter per second

        // The magnet ends 2 mm past its entrance, or 2 mm past the member where the member
        // starts inside it; what turns the member is the magnet it crossed.
        var exit = Math.Max(entrance, 0.0) + 2e-3;
        var crossed = exit - Math.Max(entrance, 0.0);

        var field = MagnetizedField.Around(
            new Ramp(RampRate),
            new BoundedMagneticField(
                new UniformMagneticField(new Vec3(0.0, 0.0, FluxDensity)),
                new FieldRegion(entrance, exit, -1.0, 1.0, -1.0, 1.0)));

        Assert.IsAssignableFrom<ITimeVaryingField>(field);

        // x(t) = (q / m) (dE/dt) t^3 / 6: where the first step would end with nothing to stop it.
        const double firstStep = 1e-6;
        var unstopped = species.ChargeSi / species.MassSi * RampRate * firstStep * firstStep * firstStep / 6.0;
        Assert.True(unstopped > exit + 0.01, $"the first step would reach only {unstopped * 1e3:F1} mm");

        var launch = new[]
        {
            new PhaseState(new Vec3(0.0, 0.0, 0.0), Vec3.Zero),
            new PhaseState(new Vec3(0.0, 0.1, 0.0), Vec3.Zero),
        };

        var settings = new IntegrationSettings
        {
            MaximumFlightTime = 1e-4,
            RelativeTolerance = tolerance,
            AbsolutePositionTolerance = tolerance * 1e-3,
            AbsoluteVelocityTolerance = tolerance * 1e3,
            InitialStep = firstStep,
        };

        TrajectoryStopFunction behind = (in PhaseState s) => 0.012 - s.Position.X;

        var result = PacketIntegrator.Fly(
            launch, species, field,
            new CoulombInteraction(1.0, launch.Length, species.ChargeSi, species.MassSi, 1e-6),
            settings, behind);

        foreach (var member in result.Members)
        {
            output.WriteLine(
                $"v_y behind the magnet {member.FinalState.Velocity.Y:F6} m/s against {-omega * crossed:F6}, "
                + $"{result.Steps} steps, {result.RejectedSteps} refused");
            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);
            Assert.Equal(1.0, member.FinalState.Velocity.Y / (-omega * crossed), digits);
        }
    }

    [Fact]
    public void ALooseToleranceStillTakesTwentyStepsATurn()
    {
        // The cyclotron cap, as on the single-ion path and with its settings: a step may span
        // at most a twentieth of a turn whatever the tolerance lets the controller grow to.
        var species = Light;
        var period = 2.0 * Math.PI / Omega(species, FluxDensity);

        var launch = new[]
        {
            new PhaseState(Vec3.Zero, new Vec3(43_000.0, 0.0, 0.0)),
            new PhaseState(new Vec3(0.0, 0.05, 0.0), new Vec3(0.0, 20_000.0, 0.0)),
        };

        var settings = new IntegrationSettings
        {
            MaximumFlightTime = 10.0 * period,
            RelativeTolerance = 1e-2,
            AbsolutePositionTolerance = 1e-2,
            AbsoluteVelocityTolerance = 1e3,
        };

        var result = PacketIntegrator.Fly(
            launch, species, Magnet(new Vec3(0.0, 0.0, FluxDensity)), null, settings, Never);

        output.WriteLine($"{result.Steps} steps over 10 turns at a 1e-2 tolerance");
        Assert.True(result.Steps >= 200, $"{result.Steps} steps over 10 turns");
    }

    [Fact]
    public void ATurnFasterThanTwentySmallestStepsIsAnUnderflow()
    {
        // The cap is part of what the field allows a step, so a field that asks for less than
        // the smallest step ends the packet as the single-ion path ends an ion: an electron at
        // a tesla turns in 36 ps, and a smallest step of 10 ps is more than a twentieth of that.
        var electron = IonSpecies.FromMassToCharge(0.000548579909, -1);
        var launch = new[] { new PhaseState(Vec3.Zero, new Vec3(1e6, 0.0, 0.0)), new PhaseState(Vec3.UnitY, new Vec3(1e6, 0.0, 0.0)) };

        var result = PacketIntegrator.Fly(
            launch, electron, Magnet(new Vec3(0.0, 0.0, 1.0)), null,
            new IntegrationSettings { MaximumFlightTime = 1e-9, MinimumStep = 1e-11 }, Never);

        Assert.All(result.Members, member => Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, member.Outcome));
    }

    private sealed class Watched : ISelfField
    {
        public bool ToldThePacketTurns { get; private set; }

        public double Weight => 1.0;

        public string Method => "watched";

        public void FollowOrientation() => ToldThePacketTurns = true;

        public void Accumulate(ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
        {
        }
    }

    [Fact]
    public void ASelfFieldIsToldThePacketTurnsOnlyInAMagnet()
    {
        var launch = new[] { new PhaseState(Vec3.Zero, Vec3.UnitX), new PhaseState(Vec3.UnitY, Vec3.UnitX) };
        var settings = new IntegrationSettings { MaximumFlightTime = 1e-7 };

        var inAMagnet = new Watched();
        PacketIntegrator.Fly(launch, Light, Magnet(new Vec3(0.0, 0.0, FluxDensity)), inAMagnet, settings, Never);

        var inNone = new Watched();
        PacketIntegrator.Fly(launch, Light, FieldFreeSpace.Instance, inNone, settings, Never);

        Assert.True(inAMagnet.ToldThePacketTurns);
        Assert.False(inNone.ToldThePacketTurns);
    }

    private static Vec3[] Bunch(bool alongY)
    {
        // A bunch four times as long as it is wide, on a seeded draw.
        var random = new Random(7);
        var positions = new Vec3[400];

        for (var k = 0; k < positions.Length; k++)
        {
            var longAxis = 4e-4 * ((2.0 * random.NextDouble()) - 1.0);
            var across = 1e-4 * ((2.0 * random.NextDouble()) - 1.0);
            var z = 1e-4 * ((2.0 * random.NextDouble()) - 1.0);

            positions[k] = alongY ? new Vec3(-across, longAxis, z) : new Vec3(longAxis, across, z);
        }

        return positions;
    }

    [Fact]
    public void AHeldGridFieldIsSolvedAgainForABunchThatHasTurned()
    {
        // The same bunch lying along x and then, a quarter turn on, along y: the size a refresh
        // is decided by has not moved at all. Told the packet turns, the grid is solved again
        // and the push on a member near the bunch's end is along the bunch; not told, it holds
        // the field of the bunch as it lay and pushes that member sideways.
        var species = Light;
        var alongX = Bunch(alongY: false);
        var alongY = Bunch(alongY: true);
        var active = Enumerable.Repeat(true, alongX.Length).ToArray();

        var end = Enumerable.Range(0, alongY.Length).MaxBy(k => alongY[k].Y);

        Vec3 PushAtTheEnd(bool told, out int solves)
        {
            var grid = new ParticleInCell(1e6, alongX.Length, species.ChargeSi, species.MassSi, 32, 2.0, 0.05);

            if (told)
            {
                grid.FollowOrientation();
            }

            grid.Accumulate(alongX, active, new Vec3[alongX.Length]);

            var accelerations = new Vec3[alongY.Length];
            grid.Accumulate(alongY, active, accelerations);

            solves = grid.Solves;
            return accelerations[end];
        }

        var followed = PushAtTheEnd(told: true, out var solvesTold);
        var held = PushAtTheEnd(told: false, out var solvesHeld);

        output.WriteLine(
            $"told: {solvesTold} solves, push ({followed.X:E2}, {followed.Y:E2}); not told: {solvesHeld} solve, "
            + $"push ({held.X:E2}, {held.Y:E2})");

        Assert.Equal(2, solvesTold);
        Assert.Equal(1, solvesHeld);

        // And it matters: the field held from before the turn pushes that member less than a
        // third as hard along the bunch as the field of the bunch where it now lies.
        Assert.True(followed.Y > 2.0 * held.Y, $"{followed.Y:E2} against {held.Y:E2} held");
    }

    [Fact]
    public void AGridSolvedForARoundPacketIsNotSolvedAgainForTurning()
    {
        // The control: turning a packet that looks the same from every side costs nothing.
        var species = Light;
        var random = new Random(11);
        var positions = new Vec3[400];

        // Each drawn point with its three quarter-turn images, so the packet's covariance is
        // the same after a quarter turn to rounding and not only on average.
        for (var k = 0; k < positions.Length; k += 4)
        {
            var p = new Vec3(
                1e-4 * ((2.0 * random.NextDouble()) - 1.0),
                1e-4 * ((2.0 * random.NextDouble()) - 1.0),
                1e-4 * ((2.0 * random.NextDouble()) - 1.0));

            positions[k] = p;
            positions[k + 1] = new Vec3(-p.Y, p.X, p.Z);
            positions[k + 2] = new Vec3(-p.X, -p.Y, p.Z);
            positions[k + 3] = new Vec3(p.Y, -p.X, p.Z);
        }

        var turned = positions.Select(p => new Vec3(-p.Y, p.X, p.Z)).ToArray();
        var active = Enumerable.Repeat(true, positions.Length).ToArray();

        var grid = new ParticleInCell(1e6, positions.Length, species.ChargeSi, species.MassSi, 32, 2.0, 0.05);
        grid.FollowOrientation();
        grid.Accumulate(positions, active, new Vec3[positions.Length]);
        grid.Accumulate(turned, active, new Vec3[positions.Length]);

        Assert.Equal(1, grid.Solves);
    }
}
