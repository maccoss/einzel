using Einzel.Core.Geometry;
using Einzel.Core.Units;
using Einzel.Fields.Analytic;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A rectangular drive's edges are landed on, as a sequencer's switches are.
/// </summary>
/// <remarks>
/// <para>
/// A rectangular wave jumps twice a cycle. A step with a jump inside it has no accurate
/// answer at any length, so its error estimate refuses it, and the step is retried shorter
/// until it happens to end before the jump - hundreds of refused steps over a flight, and an
/// accuracy set by how the retries fell.
/// </para>
/// <para>
/// The field these tests fly is uniform and square in time, so the motion between edges is a
/// parabola and the whole flight is arithmetic: nothing here compares the engine with itself.
/// </para>
/// </remarks>
public sealed class RectangularEdgeTests(ITestOutputHelper output)
{
    private static IonSpecies Ion => IonSpecies.FromMassToCharge(500.0, 1);

    private const double Field = 1e3;
    private const double Period = 1e-6;

    /// <summary>Where an ion from rest is after whole cycles of a rectangular uniform field, piece by piece.</summary>
    private static (double Position, double Velocity) After(int cycles, double duty)
    {
        var a = Ion.ChargeSi / Ion.MassSi * Field;
        var up = duty * Period;
        var down = (1.0 - duty) * Period;
        double x = 0.0, v = 0.0;

        for (var n = 0; n < cycles; n++)
        {
            x += (v * up) + (0.5 * a * up * up);
            v += a * up;
            x += (v * down) - (0.5 * a * down * down);
            v -= a * down;
        }

        return (x, v);
    }

    private static TrajectoryResult Fly(double duty, int cycles, double tolerance = 1e-9) =>
        TrajectoryIntegrator.Integrate(
            new PhaseState(Vec3.Zero, Vec3.Zero),
            Ion,
            OscillatingUniformField.Create(new Vec3(Field, 0.0, 0.0), Quantity.From(1.0, "MHz"), new RfWaveform.Rectangular(duty)),
            new IntegrationSettings { RelativeTolerance = tolerance, MaximumFlightTime = cycles * Period });

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.3)]
    [InlineData(0.6115)]
    public void AFlightThroughARectangularFieldRefusesNoStepAndIsThePiecewiseParabola(double duty)
    {
        const int cycles = 200;

        var flight = Fly(duty, cycles);
        var (position, velocity) = After(cycles, duty);

        output.WriteLine(
            $"duty {duty}: {flight.AcceptedSteps} steps accepted, {flight.RejectedSteps} refused; "
            + $"x = {flight.FinalState.Position.X:R} m against {position:R} ({(flight.FinalState.Position.X - position) / position:E2}), "
            + $"v = {flight.FinalState.Velocity.X:R} m/s against {velocity:R}");

        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, flight.Outcome);

        // Between two edges the field is constant, which a fifth-order step integrates
        // exactly: nothing is refused, and the answer is the arithmetic to rounding.
        Assert.Equal(0, flight.RejectedSteps);
        Assert.Equal(position, flight.FinalState.Position.X, 1e-11 * Math.Abs(position));

        // The velocity returns to nothing every cycle at a half duty, so it is held to the
        // scale of the swing within a cycle and not to itself.
        var swing = Ion.ChargeSi / Ion.MassSi * Field * Period;

        Assert.Equal(velocity, flight.FinalState.Velocity.X, 1e-11 * swing);
    }

    [Fact]
    public void TheEdgesAreTwoACycleAndStrictlyLater()
    {
        var wave = new RfWaveform.Rectangular(0.3);

        Assert.Equal(0.3, wave.NextEdgeAfter(0.0), 15);
        Assert.Equal(1.0, wave.NextEdgeAfter(0.3), 15);
        Assert.Equal(1.3, wave.NextEdgeAfter(1.0), 15);
        Assert.Equal(7.0, wave.NextEdgeAfter(6.9), 15);

        // Asked from an edge a rounding short of itself, it is the next edge and not the same one.
        Assert.Equal(1.0, wave.NextEdgeAfter(0.3 - 1e-13), 15);

        // On a field's clock every answer is later than the instant asked from.
        var at = 0.0;

        for (var n = 0; n < 1_000; n++)
        {
            var next = wave.NextEdgeTimeAfter(at, 1e6, 0.0);

            Assert.True(next > at, $"edge {n} at {next:R} is not after {at:R}");
            Assert.Equal(n % 2 == 0 ? 0.3 : 0.7, (next - at) * 1e6, 6);

            at = next;
        }

        // A wave that does not jump has no edge.
        Assert.Equal(double.PositiveInfinity, new RfWaveform.Sinusoid().NextEdgeAfter(0.2));
    }

    [Fact]
    public void OnAnEdgeTheLevelIsTheOneAskedForHoweverThePhaseRounds()
    {
        var wave = new RfWaveform.Rectangular(0.3);

        foreach (var nudge in new[] { -1e-12, 0.0, 1e-12 })
        {
            // The falling edge: high before, low from it on.
            Assert.Equal(1.0, wave.Before(5.3 + nudge));
            Assert.Equal(-1.0, wave.At(5.3 + nudge));

            // The rising edge: low before, high from it on.
            Assert.Equal(-1.0, wave.Before(6.0 + nudge));
            Assert.Equal(1.0, wave.At(6.0 + nudge));
        }

        // Clear of an edge the two are the same.
        Assert.Equal(1.0, wave.At(5.1));
        Assert.Equal(1.0, wave.Before(5.1));
        Assert.Equal(-1.0, wave.At(5.6));
        Assert.Equal(-1.0, wave.Before(5.6));
    }
}
