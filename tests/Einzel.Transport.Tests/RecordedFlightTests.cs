using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A flight recorded for display holds the whole flight, however many collisions it has.
/// </summary>
/// <remarks>
/// <para>
/// Every collision forces a recorded point. The viewport, the section, the animation and
/// the regime inspector each sized a recorder for a smooth path, so a collisional path
/// filled part way along and the rest was dropped. <see cref="RecordedFlight"/> is the
/// one pair of flights they now share.
/// </para>
/// <para>
/// The expectations are equalities with the flight itself: the last recorded point is
/// where the integrator says the ion stopped, and in vacuum the record is the one two
/// plain recorders give.
/// </para>
/// </remarks>
public sealed class RecordedFlightTests(ITestOutputHelper output)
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

    private static readonly PhaseState Launch = new(Vec3.Zero, new Vec3(1400.0, 0.0, 0.0));

    private static readonly IntegrationSettings Settings =
        new() { MaximumFlightTime = 2e-3, RelativeTolerance = 1e-9 };

    private static double Never(in PhaseState state) => 1.0;

    private static CollisionSampler Stream() =>
        new(Nitrogen, Ion.MassSi, Ion.ChargeSi, 7, member: 0);

    /// <summary>A collisional record ends where the flight ended, on a ceiling far below its collisions.</summary>
    [Fact]
    public void ACollisionalRecordEndsWhereTheFlightEnded()
    {
        const int samples = 16;
        const int ceiling = 64;

        var flown = RecordedFlight.Fly(
            in Launch, Ion, FieldFreeSpace.Instance, Settings, Never, 1e-6, samples, ceiling, Stream);

        output.WriteLine($"{flown.Collisions} collisions, {flown.Fine!.Count} points");

        // Far more collisions than the ceiling, or the test is not of the thing it names.
        Assert.True(flown.Collisions > 2 * ceiling);

        // The whole flight: one point per collision at the least, and the last of them
        // the state the integrator stopped in.
        Assert.True(flown.Fine.Count > flown.Collisions);
        Assert.Equal(flown.Result.FinalState.Position, flown.Fine[^1].Position);
        Assert.Equal(flown.Result.FlightTimeSeconds, flown.Fine[^1].TimeSeconds);
        Assert.Equal(2e-3, flown.Fine[^1].TimeSeconds, 12);
    }

    /// <summary>The scout and the fine record are one collisional history, not two.</summary>
    [Fact]
    public void TheFineRecordIsTheScoutedFlightAgain()
    {
        var flown = RecordedFlight.Fly(
            in Launch, Ion, FieldFreeSpace.Instance, Settings, Never, 1e-5, 16, 64, Stream);

        Assert.Equal(flown.Scout[^1].Position, flown.Fine![^1].Position);
        Assert.Equal(flown.Scout[^1].Velocity, flown.Fine[^1].Velocity);
    }

    /// <summary>In vacuum the record is exactly what two plain recorders give.</summary>
    [Fact]
    public void AVacuumRecordIsTheOneTwoPlainRecordersGive()
    {
        const int samples = 16;
        const int ceiling = 64;
        const double interval = 1e-5;

        var flown = RecordedFlight.Fly(
            in Launch, Ion, FieldFreeSpace.Instance, Settings, Never, interval, samples, ceiling, () => null);

        var scout = new TrajectoryRecorder(interval);

        TrajectoryIntegrator.Integrate(Launch, Ion, FieldFreeSpace.Instance, Settings, Never, scout);

        var flight = scout.Samples[^1].TimeSeconds - scout.Samples[0].TimeSeconds;
        var fine = new TrajectoryRecorder(flight / samples, ceiling);

        TrajectoryIntegrator.Integrate(Launch, Ion, FieldFreeSpace.Instance, Settings, Never, fine);

        Assert.Equal(0, flown.Collisions);
        Assert.Equal(scout.Samples, flown.Scout);
        Assert.Equal(fine.Samples, flown.Fine);
    }

    /// <summary>A weak field, so the flight between collisions is stepped rather than drifted.</summary>
    private static readonly IElectrostaticField Weak = UniformField.Create(new Vec3(10.0, 5.0, 0.0));

    /// <summary>
    /// In a field, a record still holds the whole flight when a collision costs more than one
    /// point, and ends where the flight ended when its time ran out between two samples.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Field-free, the analytic drift forces a point at every collision and at the end, so
    /// one point a collision is exactly enough and the end is always recorded. In a field
    /// the integrator steps between collisions and offers a point each interval, so a
    /// recorder with room for the ceiling plus one a collision can still fill when the
    /// ceiling is short of the samples asked for - which is what the capacity doubling is
    /// for - and an ion whose time runs out after an ordinary step has its end unrecorded.
    /// </para>
    /// <para>
    /// The expectations are about the flight itself. The record is what a recorder with no
    /// practical limit records of the same flight on the same stream - not close, equal - so
    /// a record that filled and stopped differs from it; and its last point is the state
    /// the integrator stopped in, at the ceiling.
    /// </para>
    /// </remarks>
    [Fact]
    public void ARecordInAFieldHoldsTheWholeFlightAndItsEnd()
    {
        const int samples = 1024;
        const int ceiling = 8;

        var flown = RecordedFlight.Fly(
            in Launch, Ion, Weak, Settings, Never, 1e-6, samples, ceiling, Stream);

        var fine = flown.Fine!;
        var interval = (flown.Scout[^1].TimeSeconds - flown.Scout[0].TimeSeconds) / samples;

        var unlimited = new TrajectoryRecorder(interval, 10_000_000);

        TrajectoryIntegrator.Integrate(Launch, Ion, Weak, Settings, Never, unlimited, Stream());

        output.WriteLine(
            $"{flown.Collisions} collisions, {fine.Count} points against {unlimited.Samples.Count} unlimited");

        // More points than the first recorder had room for, or the doubling was not needed.
        Assert.True(unlimited.Samples.Count > ceiling + flown.Collisions);
        Assert.False(unlimited.Truncated);

        Assert.Equal(unlimited.Samples, fine.Take(unlimited.Samples.Count));

        // And the end, which the unlimited recorder does not have unless the last step
        // happened to land an interval on: one point more, and it is where the ion stopped.
        Assert.InRange(fine.Count - unlimited.Samples.Count, 0, 1);
        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, flown.Result.Outcome);
        Assert.Equal(flown.Result.FinalState.Position, fine[^1].Position);
        Assert.Equal(flown.Result.FlightTimeSeconds, fine[^1].TimeSeconds);
    }

    /// <summary>
    /// A scout whose regular samples alone outnumber its first ceiling is flown again until
    /// it holds the whole flight, not left a prefix with the end appended.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The default scout holds 200,000 points. A 7 MHz drive over 2 ms is stepped some
    /// hundreds of thousands of times, and at a 2 ns interval nearly every step offers a
    /// point, so the regular samples alone outnumber the scout before any collision forces
    /// one - and room for the collisions, the single retry this replaced, leaves it truncated.
    /// </para>
    /// <para>
    /// The expectation is the flight itself: the scout is what a recorder with no practical
    /// limit records of the same flight on the same stream, point for point.
    /// </para>
    /// </remarks>
    [Fact]
    public void AScoutIsFlownAgainUntilItIsWhole()
    {
        const double interval = 2e-9;

        var driven = OscillatingUniformField.Create(
            new Vec3(0.0, 2000.0, 0.0), Einzel.Core.Units.Quantity.From(7.0, "MHz"));

        var flown = RecordedFlight.Fly(
            in Launch, Ion, driven, Settings, Never, interval, 16, 64, Stream);

        var unlimited = new TrajectoryRecorder(interval, 100_000_000);

        TrajectoryIntegrator.Integrate(Launch, Ion, driven, Settings, Never, unlimited, Stream());

        output.WriteLine(
            $"{flown.Collisions} collisions, {flown.Scout.Count} scout points against {unlimited.Samples.Count} unlimited");

        // More regular samples than the default scout plus a point a collision, or the
        // test is not of the thing it names.
        Assert.False(unlimited.Truncated);
        Assert.True(unlimited.Samples.Count > 200_000 + flown.Collisions);

        Assert.Equal(unlimited.Samples, flown.Scout.Take(unlimited.Samples.Count));
        Assert.InRange(flown.Scout.Count - unlimited.Samples.Count, 0, 1);
    }

    /// <summary>A gas so thin nothing collides, in vacuum's place.</summary>
    private static readonly BackgroundGas Thin = Nitrogen with { PressureSi = 1e-30 };

    /// <summary>
    /// A gas flight with no accepted collision still ends where the flight ended: the end
    /// is completed for a flight with a gas stream, not for one that happened to collide.
    /// </summary>
    /// <remarks>
    /// An RF field is stepped finely, so the time limit falls between two regular samples;
    /// the expectation is the state the integrator stopped in, at the time limit.
    /// </remarks>
    [Fact]
    public void AZeroCollisionGasRecordEndsWhereTheFlightEnded()
    {
        var driven = OscillatingUniformField.Create(new Vec3(0.0, 2000.0, 0.0), Einzel.Core.Units.Quantity.From(1.3, "MHz"));

        var settings = Settings with { MaximumFlightTime = 1.0e-5 };

        var flown = RecordedFlight.Fly(
            in Launch, Ion, driven, settings, Never, 3.3e-7, 7, 64,
            () => new CollisionSampler(Thin, Ion.MassSi, Ion.ChargeSi, 7, member: 0));

        var bare = new TrajectoryRecorder(3.3e-7);

        TrajectoryIntegrator.Integrate(Launch, Ion, driven, settings, Never, bare);

        output.WriteLine(
            $"{flown.Collisions} collisions; bare record ends at {bare.Samples[^1].TimeSeconds:R} of {flown.Result.FlightTimeSeconds:R}");

        Assert.Equal(0, flown.Collisions);
        Assert.Equal(TrajectoryOutcome.MaximumFlightTimeReached, flown.Result.Outcome);

        // The case is the one the test names: the plain record stops short of the end.
        Assert.True(bare.Samples[^1].TimeSeconds < flown.Result.FlightTimeSeconds);

        Assert.Equal(flown.Result.FinalState.Position, flown.Scout[^1].Position);
        Assert.Equal(1.0e-5, flown.Scout[^1].TimeSeconds, 15);
        Assert.Equal(flown.Result.FinalState.Position, flown.Fine![^1].Position);
        Assert.Equal(flown.Result.FlightTimeSeconds, flown.Fine[^1].TimeSeconds);
    }

    /// <summary>Thinning keeps the first and the last sample, and the count asked for.</summary>
    [Fact]
    public void ThinningKeepsBothEnds()
    {
        var path = Enumerable.Range(0, 1001)
            .Select(i => new TrajectorySample(i, new Vec3(i, 0.0, 0.0), Vec3.Zero))
            .ToList();

        var thinned = RecordedFlight.Thin(path, 11);

        // Evenly by index: 1001 points to 11 is every hundredth, which is arithmetic.
        Assert.Equal(Enumerable.Range(0, 11).Select(k => 100.0 * k), thinned.Select(s => s.TimeSeconds));
        Assert.Same(path, RecordedFlight.Thin(path, 1001));
    }
}
