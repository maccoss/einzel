using Einzel.Core.Geometry;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A path recorded for a picture in one flight (<see cref="RecordedFlight.FlyOnce"/>) is the
/// flight an unrecorded integration flies, drawn in about the points asked for.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is the flight itself, flown another way: with no recorder for where
/// and when it ended, and with a recorder that keeps every accepted step for which states
/// it passed through. Nothing is compared with a number written down.
/// </para>
/// </remarks>
public sealed class RecordedOnceTests(ITestOutputHelper output)
{
    private const double Dalton = 1.66053906892e-27;

    private static readonly BackgroundGas Nitrogen = new()
    {
        Model = CollisionModel.Langevin,
        PressureSi = 1.0,
        TemperatureK = 300.0,
        MassSi = 28.0134 * Dalton,
        PolarizabilitySi = 1.74e-30,
        CrossSectionSi = 250e-20,
    };

    private static readonly IonSpecies Ion = IonSpecies.FromMassToCharge(500.0, 1);

    private static readonly PhaseState Launch = new(new Vec3(0.0, 2e-4, -1e-4), new Vec3(1400.0, 30.0, 0.0));

    private static readonly IntegrationSettings Settings =
        new() { MaximumFlightTime = 4e-4, RelativeTolerance = 1e-9 };

    private static double Never(in PhaseState state) => 1.0;

    private static double AtHalfAMeter(in PhaseState state) => 0.5 - state.Position.X;

    /// <summary>Inside the first secular swing of the driven ion, which reaches about a millimeter and a half.</summary>
    private static double AtAMillimeter(in PhaseState state) => 1e-3 - state.Position.X;

    private static CollisionSampler Stream() =>
        new(Nitrogen, Ion.MassSi, Ion.ChargeSi, 7, member: 3);

    public static TheoryData<string> Flights() => new()
    {
        "drift", "field", "driven", "driven to a plane", "gas", "gas in a field", "gas, driven",
    };

    /// <summary>A quadrupole driven at 1 MHz, which the integrator steps twenty times a cycle: 8,000 steps in 400 us.</summary>
    private static readonly IElectrostaticField Driven = IdealQuadrupoleRf.FromMathieu(
        0.0, 0.4, Ion.Mass(), Ion.Charge(), Quantity.From(1.0, "MHz"), Quantity.From(4.0, "mm"));

    private static (IElectrostaticField Field, TrajectoryStopFunction Stop, Func<CollisionSampler?> Stream) Flight(string which) =>
        which switch
        {
            "drift" => (FieldFreeSpace.Instance, Never, () => null),
            "field" => (UniformField.Create(new Vec3(-900.0, 400.0, 0.0)), AtHalfAMeter, () => null),
            "driven" => (Driven, Never, () => null),
            "driven to a plane" => (Driven, AtAMillimeter, () => null),
            "gas" => (FieldFreeSpace.Instance, Never, Stream),
            "gas in a field" => (UniformField.Create(new Vec3(10.0, 5.0, 0.0)), Never, Stream),
            "gas, driven" => (Driven, Never, Stream),
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };

    /// <summary>
    /// The recorded flight ends where, when and how the same flight ends with no recorder, to
    /// the bit, and its path ends on that state.
    /// </summary>
    [Theory]
    [MemberData(nameof(Flights))]
    public void TheRecordedFlightIsTheUnrecordedFlight(string which)
    {
        var (field, stop, stream) = Flight(which);

        var plain = TrajectoryIntegrator.Integrate(Launch, Ion, field, Settings, stop, null, stream());

        foreach (var samples in new[] { 3, 40, 256 })
        {
            var flown = RecordedFlight.FlyOnce(in Launch, Ion, field, Settings, stop, samples, stream);

            Assert.Equal(plain.Outcome, flown.Result.Outcome);
            Assert.Equal(plain.FlightTimeSeconds, flown.Result.FlightTimeSeconds);
            Assert.Equal(plain.FinalState.Position, flown.Result.FinalState.Position);
            Assert.Equal(plain.FinalState.Velocity, flown.Result.FinalState.Velocity);
            Assert.Equal(plain.AcceptedSteps, flown.Result.AcceptedSteps);

            var path = flown.Fine!;

            Assert.Same(flown.Scout, path);
            Assert.Equal(Launch.Position, path[0].Position);
            Assert.Equal(plain.FinalState.Position, path[^1].Position);
            Assert.Equal(plain.FinalState.Velocity, path[^1].Velocity);
            Assert.Equal(plain.FlightTimeSeconds, path[^1].TimeSeconds);
        }
    }

    /// <summary>
    /// Every drawn point is a state the flight passed through, in order, and the path has
    /// about the points asked for: no two regular points nearer than the flight's length over
    /// the samples, and no gap more than a quarter longer than that plus one step.
    /// </summary>
    [Theory]
    [MemberData(nameof(Flights))]
    public void EveryDrawnPointIsAStateOfTheFlight(string which)
    {
        var (field, stop, stream) = Flight(which);

        // Every accepted step and every forced sample of the same flight.
        var every = new TrajectoryRecorder(double.Epsilon, int.MaxValue);
        var result = TrajectoryIntegrator.Integrate(Launch, Ion, field, Settings, stop, every, stream());
        // By when and where. A collision changes the velocity at one instant and one place,
        // and of the two states there a recorder keeps whichever it was offered first.
        var states = every.Samples.Select(s => (s.TimeSeconds, s.Position)).ToHashSet();

        states.Add((result.FlightTimeSeconds, result.FinalState.Position));

        var longest = 0.0;

        for (var k = 1; k < every.Samples.Count; k++)
        {
            longest = Math.Max(longest, every.Samples[k].TimeSeconds - every.Samples[k - 1].TimeSeconds);
        }

        foreach (var samples in new[] { 5, 40, 256 })
        {
            var flown = RecordedFlight.FlyOnce(in Launch, Ion, field, Settings, stop, samples, stream);
            var path = flown.Fine!;
            var spacing = (path[^1].TimeSeconds - path[0].TimeSeconds) / samples;
            var widest = 0.0;

            for (var k = 0; k < path.Count; k++)
            {
                Assert.Contains((path[k].TimeSeconds, path[k].Position), states);

                if (k > 0)
                {
                    Assert.True(path[k].TimeSeconds > path[k - 1].TimeSeconds);
                    widest = Math.Max(widest, path[k].TimeSeconds - path[k - 1].TimeSeconds);
                }
            }

            output.WriteLine(
                $"{which}, {samples} samples: {every.Samples.Count} states, {flown.Collisions} collisions, "
                + $"{path.Count} points, widest gap {widest / spacing:F3} of the spacing");

            // A gap is the spacing, up to a quarter of it more for what was let go on the
            // way, and the step that then came next.
            Assert.True(widest <= (1.25 * spacing) + longest + 1e-18, $"a gap of {widest / spacing} spacings");

            // Where nothing is stepped every collision is a forced point, and each is kept
            // however few samples were asked for.
            if (which == "gas")
            {
                Assert.True(flown.Collisions > 3 * 5);
                Assert.True(path.Count > flown.Collisions, $"{path.Count} points for {flown.Collisions} collisions");
            }

            // No more points than the samples, the forced ones and the two ends.
            Assert.True(path.Count <= samples + 2 + ForcedIn(field, stop, stream), $"{path.Count} points");
        }
    }

    /// <summary>
    /// A recorder that learns its cadence holds a bounded number of regular samples however
    /// many steps the flight takes.
    /// </summary>
    [Fact]
    public void WhatIsHeldDuringAFlightIsBounded()
    {
        const int samples = 8;

        var every = new TrajectoryRecorder(double.Epsilon, int.MaxValue);

        TrajectoryIntegrator.Integrate(Launch, Ion, Driven, Settings, Never, every);

        var recorder = TrajectoryRecorder.ForPicture(samples);

        TrajectoryIntegrator.Integrate(Launch, Ion, Driven, Settings, Never, recorder);

        output.WriteLine($"{every.Samples.Count} steps, {recorder.Samples.Count} held at the end");

        Assert.True(every.Samples.Count > 20 * TrajectoryRecorder.SpacingsHeld * samples, $"{every.Samples.Count} steps is not many");
        Assert.True(recorder.Samples.Count <= (TrajectoryRecorder.SpacingsHeld * samples) + 2);
        Assert.False(recorder.Truncated);

        // And spaced: about the samples asked for.
        Assert.InRange(recorder.Spaced(samples).Count, (4 * samples / 5) - 1, samples + 2);
    }

    /// <summary>A recorder with a fixed cadence is not spaced afterwards.</summary>
    [Fact]
    public void OnlyARecorderMadeForAPictureIsSpaced() =>
        Assert.Throws<InvalidOperationException>(() => new TrajectoryRecorder(1e-6).Spaced(8));

    /// <summary>How many samples a flight forces, by the difference a coarse fixed cadence leaves.</summary>
    private static int ForcedIn(IElectrostaticField field, TrajectoryStopFunction stop, Func<CollisionSampler?> stream)
    {
        // At a cadence longer than the flight only the launch and the forced samples are kept.
        var forced = new TrajectoryRecorder(1.0, int.MaxValue);

        TrajectoryIntegrator.Integrate(Launch, Ion, field, Settings, stop, forced, stream());

        return forced.Samples.Count;
    }
}
