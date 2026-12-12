using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Transport.Integration;
using Einzel.Transport.Interaction;

using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// That a packet member lands on the plane it crosses first when the stop surface is
/// several planes, and that one plane lands as it always did.
/// </summary>
/// <remarks>
/// <para>
/// A detector of several planes stops a flight on the least of their signed distances. The
/// single-ion integrator bisects on the sign of that, which is exact. The packet integrator
/// lands by a straight-line estimate between the two ends of a step, exact for one plane and
/// short of the crossing where the nearest plane changes inside the step - which a packet
/// in free flight, whose steps grow to millimeters, does whenever a member passes a corner
/// between two planes.
/// </para>
/// <para>
/// Everything expected here is arithmetic on straight lines: with no field and no mutual
/// force a member launched from the origin at velocity v reaches the plane x = L at L / vx
/// and the plane y = h at h / vy, ends on whichever is sooner, and is at v times that time.
/// </para>
/// </remarks>
public sealed class PacketSeveralPlanesTests(ITestOutputHelper output)
{
    private const double LengthM = 0.050;
    private const double HeightM = 0.010;

    private static IonSpecies Ion => IonSpecies.FromMassToCharge(500.0, 1);

    private static double Corner(in PhaseState state) =>
        Math.Min(LengthM - state.Position.X, HeightM - state.Position.Y);

    /// <summary>
    /// Members fanned past a corner between two planes each end on the plane their line
    /// reaches first, at the time and place the line says.
    /// </summary>
    [Fact]
    public void AMemberLandsOnThePlaneItReachesFirst()
    {
        // A fan from well below the corner's direction (h / L = 0.2) to well above it, so
        // some members end on each plane and several pass close to the corner itself.
        var launch = new List<PhaseState>();

        for (var k = 0; k < 41; k++)
        {
            var slope = 0.02 + (0.01 * k);
            launch.Add(new PhaseState(Vec3.Zero, new Vec3(3000.0, 3000.0 * slope, 40.0 * (k - 20))));
        }

        var packet = PacketIntegrator.Fly(
            launch, Ion, FieldFreeSpace.Instance, interaction: null, new IntegrationSettings(), Corner);

        var onEnd = 0;
        var onSide = 0;
        var worstTime = 0.0;
        var worstPlace = 0.0;

        for (var k = 0; k < launch.Count; k++)
        {
            var velocity = launch[k].Velocity;
            var member = packet.Members[k];
            var toEnd = LengthM / velocity.X;
            var toSide = HeightM / velocity.Y;
            var expected = Math.Min(toEnd, toSide);

            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);

            worstTime = Math.Max(worstTime, Math.Abs(member.FlightTimeSeconds - expected) / expected);
            worstPlace = Math.Max(
                worstPlace, (member.FinalState.Position - (velocity * expected)).Length / LengthM);

            if (toEnd < toSide)
            {
                onEnd++;
            }
            else
            {
                onSide++;
            }
        }

        output.WriteLine(
            $"{onEnd} on the end plane, {onSide} on the side plane, in {packet.Steps} steps; "
            + $"worst time {worstTime:E2}, worst place {worstPlace:E2} of the length");

        // Both planes took members, or the test is about one plane.
        Assert.InRange(onEnd, 5, 36);
        Assert.InRange(onSide, 5, 36);

        // Few steps for 50 mm of flight, so steps are long against the corner: the case the
        // straight-line estimate gets wrong.
        Assert.True(packet.Steps < 60, $"{packet.Steps} steps");

        Assert.True(worstTime < 1e-12, $"a member's time is {worstTime:E2} from its line's");
        Assert.True(worstPlace < 1e-12, $"a member ended {worstPlace:E2} of the length from its line");
    }

    /// <summary>
    /// The control: with one plane the landing is the straight-line estimate and nothing
    /// else is asked, so the crossing is looked for exactly twice a step a member.
    /// </summary>
    /// <remarks>
    /// The same fan onto the end plane alone. Each member is asked for its distance at the
    /// start and the end of every step it is active in and once more where it lands: a
    /// landing on one plane is on it to a rounding, so the bisection never runs, and a
    /// bisection would show here as dozens of further evaluations a member.
    /// </remarks>
    [Fact]
    public void OnePlaneIsLandedOnByTheStraightLineEstimateAlone()
    {
        var launch = new List<PhaseState>();

        for (var k = 0; k < 41; k++)
        {
            var slope = 0.02 + (0.01 * k);
            launch.Add(new PhaseState(Vec3.Zero, new Vec3(3000.0, 3000.0 * slope, 0.0)));
        }

        var asked = 0;

        double End(in PhaseState state)
        {
            asked++;
            return LengthM - state.Position.X;
        }

        var packet = PacketIntegrator.Fly(
            launch, Ion, FieldFreeSpace.Instance, interaction: null, new IntegrationSettings(), End);

        foreach (var member in packet.Members)
        {
            Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);
            Assert.Equal(LengthM, member.FinalState.Position.X, 15);
        }

        // Every member has the same speed along x, so all land in the same step: two
        // evaluations a member a step, and one more each where they land.
        var straight = (2 * launch.Count * packet.Steps) + launch.Count;
        output.WriteLine($"{asked} evaluations of the stop surface in {packet.Steps} steps; {straight} with no bisection");

        Assert.Equal(straight, asked);
    }
}
