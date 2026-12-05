using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Solved;
using Einzel.Transport.Integration;
using Einzel.Transport.Interaction;

using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// The shared-step packet integrator keeps the guards the single-ion path has that are about
/// time: a step may not outrun the drive, may not span a sequencer switch, may not outrun the
/// field's own resolution however the packet's speed has changed since launch, and may not be
/// accepted at the smallest size with its error above tolerance.
/// </summary>
/// <remarks>
/// <para>
/// The reference in each agreement test is the single-ion path flying the same members one at
/// a time. With the interaction switched off a packet is exactly that many independent flights,
/// so the two integrators are computing one thing by two routes that share a tableau and
/// nothing else.
/// </para>
/// <para>
/// Where a closed form exists it is asserted too, because agreement between two integrators
/// says nothing if both are wrong the same way: a uniform drive returns an ion to rest after a
/// whole number of cycles, a staged uniform field gives its velocity by arithmetic, and a static
/// field conserves energy.
/// </para>
/// </remarks>
public sealed class PacketTimeGuardTests(ITestOutputHelper output)
{
    private static IonSpecies Ion => IonSpecies.FromMassToCharge(500.0, 1);

    private static TrajectoryStopFunction Never => (in PhaseState _) => 1.0;

    // Where the lens element's box begins, in metres along the flight.
    private const double LensFromX = 0.400;

    /// <summary>
    /// A packet in an ideal RF quadrupole, flown with a tolerance loose enough that the error
    /// estimate alone would let a step span a large part of a cycle, stays with the single-ion
    /// flights of the same members over two hundred cycles.
    /// </summary>
    /// <remarks>
    /// At a tight tolerance the error estimate keeps both integrators far below a twentieth of a
    /// period and the cap never binds, so that is not where the cap shows. It shows where the
    /// tolerance is loose: the single-ion path is then held to twenty steps a cycle whatever the
    /// tolerance says, and a packet without the cap is held to nothing.
    /// </remarks>
    [Fact]
    public void APacketInAnRfQuadrupoleStaysWithTheSingleIonFlights()
    {
        var species = Ion;
        var field = IdealQuadrupoleRf.FromMathieu(
            0.0, 0.3, species.Mass(), species.Charge(), Quantity.From(1.0, "MHz"), Quantity.From(4.0, "mm"));

        const double Cycles = 200.0;
        var ceiling = Cycles * field.ShortestPeriodSeconds;

        var launch = new[]
        {
            new PhaseState(new Vec3(0.4e-3, 0.1e-3, 0.0), Vec3.Zero),
            new PhaseState(new Vec3(-0.2e-3, 0.5e-3, 0.0), new Vec3(30.0, -20.0, 400.0)),
            new PhaseState(new Vec3(0.05e-3, -0.3e-3, 1e-3), new Vec3(-50.0, 10.0, 0.0)),
            new PhaseState(new Vec3(0.6e-3, 0.6e-3, 0.0), Vec3.Zero),
        };

        var loose = new IntegrationSettings
        {
            RelativeTolerance = 1e-4,
            AbsolutePositionTolerance = 1e-7,
            AbsoluteVelocityTolerance = 1e-1,
            MaximumFlightTime = ceiling,
        };

        var reference = new IntegrationSettings { MaximumFlightTime = ceiling };

        var packet = PacketIntegrator.Fly(launch, species, field, interaction: null, loose, Never);

        output.WriteLine(
            $"{packet.Steps} steps over {Cycles} cycles: {packet.Steps / Cycles:F1} a cycle, {packet.RejectedSteps} refused");

        var worst = 0.0;

        for (var k = 0; k < launch.Length; k++)
        {
            var single = TrajectoryIntegrator.Integrate(launch[k], species, field, reference);
            var member = packet.Members[k];

            Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, single.Outcome);
            Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, member.Outcome);
            Assert.Equal(ceiling, member.FlightTimeSeconds);

            // Transverse only: the axial coordinate is a free flight and agrees to rounding.
            var apart = Transverse(member.FinalState.Position - single.FinalState.Position);
            var excursion = Math.Max(Transverse(launch[k].Position), Transverse(single.FinalState.Position));

            output.WriteLine($"member {k}: {apart * 1e6:E3} um from the single-ion flight, {apart / excursion:E2} of its excursion");

            worst = Math.Max(worst, apart / excursion);
        }

        // Twenty steps a cycle is what the single-ion path is held to, so it is what the packet
        // must take at least; and at that step a fifth-order method holds a secular oscillation
        // to a small fraction of its amplitude over two hundred cycles.
        Assert.True(
            packet.Steps >= 20 * Cycles, $"{packet.Steps} steps over {Cycles} cycles: the step outran the drive");
        Assert.True(worst < 1e-4, $"a member ended {worst:E2} of its excursion from its single-ion flight");
    }

    /// <summary>
    /// A step of a whole number of drive periods whose every stage lands on the same phase is not
    /// accepted as accurate: after a whole number of cycles of a uniform drive an ion launched at
    /// rest is at rest again where it started.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The Dormand-Prince stages sit at 0, 1/5, 3/10, 4/5, 8/9 and 1 of a step, so a step of
    /// ninety periods puts every one of them on a whole number of cycles. Each stage then sees
    /// the drive at its peak, both embedded solutions integrate that constant field exactly, the
    /// error estimate is zero, and the step is accepted and grown five-fold - to four hundred and
    /// fifty periods, which aliases the same way. The step was accurate for the field it was
    /// shown. It was not shown the field.
    /// </para>
    /// <para>
    /// The closed form owes nothing to this code: with E = E0 cos(wt) from rest,
    /// v = (q E0 / m w) sin(wt) and x = (q E0 / m w^2)(1 - cos(wt)), both zero after any whole
    /// number of cycles. Flown as a constant field the ion instead gains q E0 t / m.
    /// </para>
    /// </remarks>
    [Fact]
    public void AStepThatAliasesTheDriveIsNotTaken()
    {
        var species = Ion;
        const double Hertz = 1e6;
        const double Amplitude = 100.0;
        const double Cycles = 1800.0;

        var field = OscillatingUniformField.Create(new Vec3(Amplitude, 0.0, 0.0), Quantity.From(Hertz, "Hz"));
        var period = 1.0 / Hertz;
        var settings = new IntegrationSettings { InitialStep = 90.0 * period, MaximumFlightTime = Cycles * period };

        var launch = new[] { new PhaseState(Vec3.Zero, Vec3.Zero), new PhaseState(new Vec3(0.0, 1e-3, 0.0), Vec3.Zero) };

        var packet = PacketIntegrator.Fly(launch, species, field, interaction: null, settings, Never);
        var single = TrajectoryIntegrator.Integrate(launch[0], species, field, settings);

        var chargeToMass = species.ChargeSi / species.MassSi;
        var quiverSpeed = chargeToMass * Amplitude / (2.0 * Math.PI * Hertz);
        var asConstantField = chargeToMass * Amplitude * Cycles * period;

        output.WriteLine($"quiver speed {quiverSpeed:F3} m/s; flown as a constant field the ion would gain {asConstantField:F1} m/s");
        output.WriteLine($"single ion ends at {single.FinalState.Velocity.X:E3} m/s after {single.AcceptedSteps} steps");

        foreach (var member in packet.Members)
        {
            output.WriteLine($"packet member ends at {member.FinalState.Velocity.X:E3} m/s after {packet.Steps} steps");

            Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, member.Outcome);
            Assert.True(
                Math.Abs(member.FinalState.Velocity.X) < 1e-6 * quiverSpeed,
                $"an ion driven for a whole number of cycles ended at {member.FinalState.Velocity.X} m/s, not at rest");
        }

        Assert.True(Math.Abs(single.FinalState.Velocity.X) < 1e-6 * quiverSpeed);
        Assert.True(packet.Steps >= 20 * Cycles, $"{packet.Steps} steps over {Cycles} cycles");
    }

    /// <summary>
    /// A packet crossing a sequencer switch ends where the single-ion flights of its members
    /// end, and where arithmetic puts them.
    /// </summary>
    [Fact]
    public void APacketAcrossASwitchStaysWithTheSingleIonFlights()
    {
        var species = Ion;
        const double Phase = 3.7e-7;
        const double First = 1e3;
        const double Second = 2e6;
        var ceiling = 2.5 * Phase;

        var field = new SequencedField(
            [UniformField.Create(new Vec3(First, 0.0, 0.0)), UniformField.Create(new Vec3(Second, 0.0, 0.0))],
            [Phase, 10.0 * Phase]);

        var launch = Enumerable.Range(0, 4)
            .Select(k => new PhaseState(new Vec3(0.0, 1e-3 * k, 0.0), new Vec3(25.0 * k, 3.0, 0.0)))
            .ToArray();

        var settings = new IntegrationSettings { MaximumFlightTime = ceiling };
        var packet = PacketIntegrator.Fly(launch, species, field, interaction: null, settings, Never);

        var chargeToMass = species.ChargeSi / species.MassSi;
        var after = ceiling - Phase;

        output.WriteLine($"{packet.Steps} steps, {packet.RejectedSteps} refused");

        for (var k = 0; k < launch.Length; k++)
        {
            var single = TrajectoryIntegrator.Integrate(launch[k], species, field, settings);
            var member = packet.Members[k];

            var speedAtSwitch = launch[k].Velocity.X + (chargeToMass * First * Phase);
            var speed = speedAtSwitch + (chargeToMass * Second * after);
            var travelled = (launch[k].Velocity.X * Phase) + (0.5 * chargeToMass * First * Phase * Phase)
                + (speedAtSwitch * after) + (0.5 * chargeToMass * Second * after * after);

            output.WriteLine(
                $"member {k}: x {member.FinalState.Position.X:R} m against {travelled:R}; single ion {single.FinalState.Position.X:R}");

            Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, member.Outcome);
            Assert.Equal(ceiling, member.FlightTimeSeconds);
            Assert.Equal(single.FlightTimeSeconds, member.FlightTimeSeconds);

            Assert.True(Math.Abs(member.FinalState.Velocity.X - speed) <= 1e-9 * speed);
            Assert.True(Math.Abs(member.FinalState.Position.X - travelled) <= 1e-9 * travelled);
            Assert.True(Math.Abs(member.FinalState.Velocity.X - single.FinalState.Velocity.X) <= 1e-9 * speed);
            Assert.True(Math.Abs(member.FinalState.Position.X - single.FinalState.Position.X) <= 1e-9 * travelled);
        }

        // A step spanning the switch is refused again and again down to the smallest step.
        Assert.True(packet.RejectedSteps <= 4, $"{packet.RejectedSteps} steps refused: a cascade at the switch");
    }

    /// <summary>
    /// A packet released at rest in a solved geometry is held to the mesh's own resolution once it
    /// is moving: it samples a thin lens a long drift downstream and arrives when its single-ion
    /// flight does, and with the energy the potentials give it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The cap on a step from the field's resolution was the resolution length over the packet's
    /// speed <em>at launch</em>, computed once. A packet at rest has no speed, so it had no cap:
    /// where the field is exactly zero the error estimate correctly reports that any step is
    /// accurate for a straight line, the step grows five-fold each time, and a lens a few cells
    /// long is stepped across with no stage inside it - 3.7e-3 early at the detector.
    /// </para>
    /// <para>
    /// Two solved elements, not one, and that is what makes the gap between them exactly
    /// field-free: each returns nothing outside its own box. Inside one solved box a grounded
    /// drift still carries a small residual field everywhere, the error estimate keeps working,
    /// and the same packet agreed with its single-ion flight with no cap at all.
    /// </para>
    /// <para>
    /// Energy conservation is the check that owes nothing to either integrator: the field is
    /// static, so the speed at the detector is fixed by the potential at the launch point and at
    /// the arrival point. It cannot see a lens that was stepped over - the potential is the same
    /// either side of it - which is why the arrival time is compared as well.
    /// </para>
    /// </remarks>
    [Fact]
    public void APacketReleasedAtRestInASolvedGeometrySamplesWhatItFliesThrough()
    {
        var species = Ion;
        var field = ReleaseAndLens();
        const double DetectorX = LensFromX + 0.050;

        TrajectoryStopFunction detector = (in PhaseState s) => DetectorX - s.Position.X;

        var launch = new[]
        {
            new PhaseState(new Vec3(0.008, 0.0, 0.0), Vec3.Zero),
            new PhaseState(new Vec3(0.009, 0.0, 0.0), Vec3.Zero),
        };

        var settings = new IntegrationSettings { RelativeTolerance = 1e-10, MaximumFlightTime = 1e-3 };
        var packet = PacketIntegrator.Fly(launch, species, field, interaction: null, settings, detector);

        output.WriteLine($"resolution length {field.ResolutionLength * 1e3:F4} mm; {packet.Steps} steps, {packet.RejectedSteps} refused");

        // Every step of a moving packet covers at most one resolution length, so the flight from
        // the release point to the detector cannot take fewer steps than that many lengths.
        var cells = (DetectorX - 0.009) / field.ResolutionLength;

        for (var k = 0; k < launch.Length; k++)
        {
            var single = TrajectoryIntegrator.Integrate(launch[k], species, field, settings, detector);
            var member = packet.Members[k];

            var launchVolts = field.PotentialAt(launch[k].Position);
            var arrivalVolts = field.PotentialAt(member.FinalState.Position);
            var speed = Math.Sqrt(2.0 * (species.ChargeSi / species.MassSi) * (launchVolts - arrivalVolts));

            output.WriteLine(
                $"member {k}: released at {launchVolts:F3} V; packet {member.FlightTimeSeconds * 1e6:F6} us, "
                + $"single ion {single.FlightTimeSeconds * 1e6:F6} us, "
                + $"{Math.Abs(member.FlightTimeSeconds - single.FlightTimeSeconds) / single.FlightTimeSeconds:E2} apart; "
                + $"speed {member.FinalState.Velocity.Length:F3} against {speed:F3} m/s");

            Assert.Equal(TrajectoryOutcome.StopConditionMet, single.Outcome);
            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);

            Assert.True(
                Math.Abs(member.FlightTimeSeconds - single.FlightTimeSeconds) <= 1e-6 * single.FlightTimeSeconds,
                $"member {k} arrived at {member.FlightTimeSeconds:R} s against {single.FlightTimeSeconds:R} s for its single-ion flight");

            Assert.True(
                Math.Abs(member.FinalState.Velocity.Length - speed) <= 1e-5 * speed,
                $"member {k} arrived at {member.FinalState.Velocity.Length:R} m/s against {speed:R} from the potentials");
        }

        Assert.True(packet.Steps >= cells, $"{packet.Steps} steps across {cells:F0} resolution lengths");
    }

    /// <summary>
    /// A packet that cannot meet its tolerance at the smallest step says so, as a single
    /// trajectory does, and does not fly on.
    /// </summary>
    /// <remarks>
    /// The field jumps a thousand-fold at a plane it does not declare, which is the case the
    /// outcome exists for. A step straddling the jump is refused however short, down to the
    /// smallest; accepted there, the packet crossed the jump on a step whose error was above
    /// tolerance and reported an ordinary flight.
    /// </remarks>
    [Fact]
    public void APacketThatCannotMeetItsToleranceReportsUnderflow()
    {
        var species = Ion;
        const double JumpX = 1e-3;
        var field = new UndeclaredJump(JumpX, 1e3, 1e6);

        var settings = new IntegrationSettings { MinimumStep = 1e-10, MaximumFlightTime = 1e-5 };

        var launch = new[]
        {
            new PhaseState(Vec3.Zero, new Vec3(1e3, 0.0, 0.0)),
            new PhaseState(new Vec3(-5e-4, 1e-3, 0.0), new Vec3(1e3, 0.0, 0.0)),
        };

        var single = TrajectoryIntegrator.Integrate(launch[0], species, field, settings);
        var packet = PacketIntegrator.Fly(launch, species, field, interaction: null, settings, Never);

        // When the leading member reaches the jump, by arithmetic: x = v t + a t^2 / 2.
        var acceleration = species.ChargeSi / species.MassSi * 1e3;
        var reaches = (-1e3 + Math.Sqrt((1e3 * 1e3) + (2.0 * acceleration * JumpX))) / acceleration;

        output.WriteLine($"the leading member reaches the jump at {reaches * 1e6:F6} us");
        output.WriteLine($"single ion: {single.Outcome} at {single.FlightTimeSeconds * 1e6:F6} us, x = {single.FinalState.Position.X * 1e3:F6} mm");

        Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, single.Outcome);

        foreach (var member in packet.Members)
        {
            output.WriteLine($"packet member: {member.Outcome} at {member.FlightTimeSeconds * 1e6:F6} us, x = {member.FinalState.Position.X * 1e3:F6} mm");

            Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, member.Outcome);
            Assert.False(member.Outcome.Completed());

            // The packet stopped at the jump, not somewhere past it: within a few smallest steps
            // of the instant its leading member arrived there.
            Assert.True(
                Math.Abs(member.FlightTimeSeconds - reaches) <= 1e-8,
                $"the packet gave up at {member.FlightTimeSeconds:R} s, and its leading member reaches the jump at {reaches:R} s");
        }
    }

    private static double Transverse(Vec3 v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y));

    /// <summary>
    /// Two solved elements a long way apart: a plate that releases ions through a grounded slit,
    /// and a three-plate lens a few cells long. Between the two boxes the field is exactly zero.
    /// </summary>
    private static SuperposedField ReleaseAndLens()
    {
        static CompiledElectrode[] Slit(string name, double x, double volts) =>
        [
            new()
            {
                Name = name + "Lower",
                Shape = ElectrodeShape.Rectangle,
                MinX = x,
                MaxX = x + 0.001,
                MinY = -0.015,
                MaxY = -0.002,
                Potential = volts,
            },
            new()
            {
                Name = name + "Upper",
                Shape = ElectrodeShape.Rectangle,
                MinX = x,
                MaxX = x + 0.001,
                MinY = 0.002,
                MaxY = 0.015,
                Potential = volts,
            },
        ];

        var release = new CompiledSolvedField
        {
            MinX = 0.0,
            MinY = -0.020,
            MaxX = 0.030,
            MaxY = 0.020,
            CellSize = 5e-4,
            Tolerance = 1e-10,
            Electrodes =
            [
                new CompiledElectrode
                {
                    Name = "repeller",
                    Shape = ElectrodeShape.Rectangle,
                    MinX = 0.004,
                    MaxX = 0.006,
                    MinY = -0.015,
                    MaxY = 0.015,
                    Potential = 100.0,
                },
                .. Slit("exit", 0.016, 0.0),
            ],
        };

        var lens = new CompiledSolvedField
        {
            MinX = LensFromX,
            MinY = -0.020,
            MaxX = LensFromX + 0.030,
            MaxY = 0.020,
            CellSize = 5e-4,
            Tolerance = 1e-10,
            Electrodes =
            [
                .. Slit("lensEntrance", LensFromX + 0.011, 0.0),
                .. Slit("lensCentre", LensFromX + 0.014, 60.0),
                .. Slit("lensExit", LensFromX + 0.017, 0.0),
            ],
        };

        return new SuperposedField([GeometryBuilder.Build(release).Field, GeometryBuilder.Build(lens).Field]);
    }

    // A uniform field that jumps at a plane and does not declare it.
    private sealed class UndeclaredJump(double jumpX, double before, double after) : IElectrostaticField
    {
        public Vec3 ElectricFieldAt(in Vec3 position) => new(position.X < jumpX ? before : after, 0.0, 0.0);

        public double PotentialAt(in Vec3 position) => position.X < jumpX
            ? -before * position.X
            : (-before * jumpX) - (after * (position.X - jumpX));
    }
}
