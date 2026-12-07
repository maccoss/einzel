using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Transport.Integration;
using Einzel.Transport.Interaction;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A flight whose field or state stops being a number ends at once, as a failure, rather than
/// running on to its step budget with a clock that is not a number.
/// </summary>
/// <remarks>
/// <para>
/// Before #88 a model could declare a potential of 0/0, and <c>einzel run</c> on it did not finish
/// in five minutes. The reason was the step controller: the error norm of a step through a field
/// that is not a number is NaN, and the test that refuses a step was written <c>error &gt; 1.0</c>,
/// which is false for NaN, so the step was <em>accepted</em>. The clock became NaN, no stop
/// condition can be met at a time that is not a number, and the flight ran to
/// <c>MaximumSteps</c> - twenty million - once for every rung of the tolerance ladder.
/// </para>
/// <para>
/// A document can no longer reach that (values that are not finite are refused where they are
/// evaluated), but an analytic field, an imported one or an extension still can.
/// </para>
/// </remarks>
public sealed class NonFiniteFlightTests(ITestOutputHelper output)
{
    private static IonSpecies Ion => IonSpecies.FromMassToCharge(500.0, 1);

    private static TrajectoryStopFunction Never => (in PhaseState _) => 1.0;

    [Fact]
    public void AFieldThatIsNotANumberEndsTheFlightAtOnce()
    {
        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, new Vec3(1e4, 0.0, 0.0)),
            Ion,
            new NotANumber(),
            new IntegrationSettings { MaximumFlightTime = 1e-5 },
            Never);

        output.WriteLine($"{result.Outcome}: {result.AcceptedSteps} accepted, {result.RejectedSteps} refused");

        Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, result.Outcome);
        Assert.Equal(0, result.AcceptedSteps);
        Assert.True(result.RejectedSteps < 1000, $"{result.RejectedSteps} refused");
    }

    [Fact]
    public void AFieldThatStopsBeingANumberPartWayEndsTheFlightThere()
    {
        // Finite before x = 5 mm, NaN beyond: the flight is accepted up to the edge and no further,
        // and its clock and position stay numbers.
        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, new Vec3(1e4, 0.0, 0.0)),
            Ion,
            new NotANumberBeyond(5e-3),
            new IntegrationSettings { MaximumFlightTime = 1e-5 },
            Never);

        output.WriteLine($"{result.Outcome} at x = {result.FinalState.Position.X:R} m, t = {result.FlightTimeSeconds:R} s");

        Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, result.Outcome);
        Assert.True(double.IsFinite(result.FlightTimeSeconds));
        Assert.True(double.IsFinite(result.FinalState.Position.X));
        Assert.True(result.FinalState.Position.X <= 5e-3, $"ended at {result.FinalState.Position.X:R} m");
    }

    [Fact]
    public void APacketWhoseFieldStopsBeingANumberEndsThere()
    {
        // The space-charge packet's controller had the same test, "norm > 1.0".
        var launch = new[]
        {
            new PhaseState(Vec3.Zero, new Vec3(1e4, 0.0, 0.0)),
            new PhaseState(new Vec3(0.0, 1e-3, 0.0), new Vec3(1e4, 0.0, 0.0)),
        };

        var packet = PacketIntegrator.Fly(
            launch, Ion, new NotANumberBeyond(5e-3), interaction: null,
            new IntegrationSettings { MaximumFlightTime = 1e-5 }, Never);

        foreach (var member in packet.Members)
        {
            output.WriteLine($"{member.Outcome} at x = {member.FinalState.Position.X:R} m, t = {member.FlightTimeSeconds:R} s");

            Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, member.Outcome);
            Assert.True(double.IsFinite(member.FlightTimeSeconds));
            Assert.True(member.FinalState.Position.X <= 5e-3, $"ended at {member.FinalState.Position.X:R} m");
        }
    }

    [Fact]
    public void APacketWhoseOnlyStepIsASliverOfNotANumberIsNotCompleted()
    {
        // A ceiling half the smallest step away: the one step is a sliver cut to it, which the
        // packet exempts from the smallest-step refusal - and the exemption let a NaN error through
        // as a completed flight.
        var settings = new IntegrationSettings { MinimumStep = 1e-10, MaximumFlightTime = 0.5e-10 };
        var launch = new[]
        {
            new PhaseState(Vec3.Zero, new Vec3(1e4, 0.0, 0.0)),
            new PhaseState(new Vec3(0.0, 1e-3, 0.0), new Vec3(1e4, 0.0, 0.0)),
        };

        var packet = PacketIntegrator.Fly(launch, Ion, new NotANumber(), interaction: null, settings, Never);

        foreach (var member in packet.Members)
        {
            output.WriteLine($"{member.Outcome} at x = {member.FinalState.Position.X:R} m");

            Assert.Equal(TrajectoryOutcome.StepSizeUnderflow, member.Outcome);
            Assert.True(double.IsFinite(member.FinalState.Position.X));
        }
    }

    [Fact]
    public void AStartThatIsNotANumberIsRefused()
    {
        Assert.Throws<ArgumentException>(() => TrajectoryIntegrator.Integrate(
            new PhaseState(new Vec3(double.NaN, 0.0, 0.0), new Vec3(1e4, 0.0, 0.0)),
            Ion,
            new NotANumberBeyond(1.0),
            new IntegrationSettings { MaximumFlightTime = 1e-5 },
            Never));
    }

    private sealed class NotANumber : IElectrostaticField
    {
        public Vec3 ElectricFieldAt(in Vec3 position) => new(double.NaN, 0.0, 0.0);

        public double PotentialAt(in Vec3 position) => double.NaN;
    }

    // A uniform 100 V/m field that is not a number past a plane, as an imported field with a hole
    // in it would be.
    private sealed class NotANumberBeyond(double edge) : IElectrostaticField
    {
        public Vec3 ElectricFieldAt(in Vec3 position) =>
            position.X > edge ? new Vec3(double.NaN, 0.0, 0.0) : new Vec3(100.0, 0.0, 0.0);

        public double PotentialAt(in Vec3 position) => position.X > edge ? double.NaN : -100.0 * position.X;
    }
}
