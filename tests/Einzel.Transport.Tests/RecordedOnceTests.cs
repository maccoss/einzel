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

            // No more points than the samples, what the shape may add, the forced ones and the two ends.
            Assert.True(
                path.Count <= ((1 + TrajectoryRecorder.ShapePoints) * samples) + 2 + ForcedIn(field, stop, stream),
                $"{path.Count} points");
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

        // And spaced: about the samples asked for, and what the shape of a wiggling path adds.
        Assert.InRange(
            recorder.Spaced(samples).Count, (4 * samples / 5) - 1, ((1 + TrajectoryRecorder.ShapePoints) * samples) + 2);
    }

    /// <summary>
    /// An ion that speeds up along a straight line is on its drawn path where it was at every instant,
    /// though any two points of a straight line draw all of it.
    /// </summary>
    [Fact]
    public void AStraightPathKeepsWhenTheIonWasWhere()
    {
        const int steps = 4000;

        // Still for most of the flight, and then away as the fourth power of the time.
        static double Place(double f) => f < 0.7 ? 0.0 : Math.Pow((f - 0.7) / 0.3, 4.0);

        var recorder = TrajectoryRecorder.ForPicture(10);

        for (var k = 0; k <= steps; k++)
        {
            recorder.Offer(1e-6 * k / steps, new PhaseState(new Vec3(Place((double)k / steps), 0.0, 0.0), new Vec3(1.0, 0.0, 0.0)), k is 0 or steps);
        }

        var path = recorder.Spaced(10);
        var worst = 0.0;

        for (var k = 0; k <= steps; k++)
        {
            var at = 1e-6 * k / steps;
            var next = Math.Max(1, path.TakeWhile(s => s.TimeSeconds < at).Count());
            var (a, b) = (path[Math.Min(next, path.Count - 1) - 1], path[Math.Min(next, path.Count - 1)]);
            var drawn = a.Position.X + ((b.Position.X - a.Position.X) * (at - a.TimeSeconds) / (b.TimeSeconds - a.TimeSeconds));

            worst = Math.Max(worst, Math.Abs(drawn - Place((double)k / steps)));
        }

        output.WriteLine($"{path.Count} points, {worst:P2} of the path out at worst");
        Assert.InRange(path.Count, 12, 32);
        Assert.InRange(worst, 0.0, 0.004);
    }

    /// <summary>
    /// An ion that turns round many times is drawn turning where it turned, though the path
    /// has only a few points a turn.
    /// </summary>
    /// <remarks>
    /// Two uniform fields push the ion back and forth, so every turn is <c>v^2 / 2a</c> past the
    /// edge it entered by. At even spacing alone the drawn turns fell anywhere short of that,
    /// which is how an Astral's fifty reflections came to look like fifty different depths.
    /// </remarks>
    [Fact]
    public void ManyTurnsAreDrawnWhereTheIonTurned()
    {
        const double edge = 0.1;
        const double strength = 40e3;
        const int samples = 256;

        var field = new BetweenTwoMirrors(edge, strength);
        var launch = new PhaseState(Vec3.Zero, new Vec3(30e3, 0.0, 60.0));
        var depth = 30e3 * 30e3 / (2.0 * Ion.ChargeSi / Ion.MassSi * strength);
        var period = 4.0 * ((edge / 30e3) + (30e3 / (Ion.ChargeSi / Ion.MassSi * strength)));

        var path = RecordedFlight.FlyOnce(
            launch, Ion, field, new IntegrationSettings { MaximumFlightTime = 25.0 * period, RelativeTolerance = 1e-9 },
            Never, samples, () => null).Fine!;

        // The drawn turns: where the path stops going one way along x and goes the other.
        var turns = new List<double>();

        for (var k = 1; k < path.Count - 1; k++)
        {
            var (before, here, after) = (path[k - 1].Position.X, path[k].Position.X, path[k + 1].Position.X);

            if ((here - before) * (after - here) < 0.0)
            {
                turns.Add(Math.Abs(here) - edge);
            }
        }

        output.WriteLine($"{path.Count} points, {turns.Count} turns drawn {turns.Min() / depth:F4} to {turns.Max() / depth:F4} of the {depth * 1e3:F1} mm depth");

        Assert.Equal(50, turns.Count);
        Assert.All(turns, turn => Assert.InRange(turn, depth - (0.005 * 2.0 * (edge + depth)), depth * (1.0 + 1e-6)));
    }

    /// <summary>No field between two planes, and beyond each a uniform one pointing back.</summary>
    private sealed class BetweenTwoMirrors(double edge, double strength) : IElectrostaticField
    {
        public double PotentialAt(in Vec3 position) => strength * Math.Max(0.0, Math.Abs(position.X) - edge);

        public Vec3 ElectricFieldAt(in Vec3 position) =>
            Math.Abs(position.X) <= edge ? Vec3.Zero : new Vec3(-Math.Sign(position.X) * strength, 0.0, 0.0);

        public double ResolutionLength => 1e-3;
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
