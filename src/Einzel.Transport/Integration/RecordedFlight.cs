using Einzel.Fields;
using Einzel.Transport.Collisions;

namespace Einzel.Transport.Integration;

/// <summary>
/// One ion flown twice to be drawn: scouted to learn how long the flight is, then
/// recorded at a cadence chosen from that, with room for every collision.
/// </summary>
/// <param name="Result">How the flight ended.</param>
/// <param name="Scout">The path at the scouting cadence.</param>
/// <param name="Fine">
/// The path at the cadence chosen from the flight's length, or null where there was no
/// length to choose one from (fewer than two scouted points, or a flight of no duration).
/// </param>
/// <param name="Collisions">How many collisions the flight had; zero in vacuum.</param>
/// <remarks>
/// <para>
/// The viewport, the section renderer, the animation renderer and the regime inspector
/// each had a copy of this pair of flights, and each sized its second recorder for a
/// smooth path: a fixed multiple of the samples asked for. Every collision forces a
/// recorded point, so in a gas that ceiling filled part way along and the recorder
/// dropped the rest - a path that stops short of where the ion went, with nothing said.
/// The regime inspector's path through the corpus's gas-flow example ended a quarter of
/// the way to its detector.
/// </para>
/// <para>
/// Here the scout also counts the collisions and the second recorder is given room for
/// them. In vacuum the count is zero and both recorders are exactly what the copies
/// built, so a vacuum path is unchanged to the last bit.
/// </para>
/// <para>
/// The stream is a required argument, and a function, for two reasons. Required, because
/// the integrator's own <c>collisions</c> parameter defaults to none and the shortest
/// call to it is a vacuum flight whatever the model declares. A function, because a
/// sampler carries the random state: the second flight is a finer record of the first
/// and has to start the same stream again, not continue it.
/// </para>
/// </remarks>
public sealed record RecordedFlight(
    TrajectoryResult Result,
    IReadOnlyList<TrajectorySample> Scout,
    IReadOnlyList<TrajectorySample>? Fine,
    int Collisions)
{
    /// <summary>
    /// What the collision stream said about its own quality during the flight - a rate
    /// bound exceeded, an imported flow or pressure field sampled past its extent - as
    /// <see cref="FlightTimeStudy.CollisionWarnings"/> words it for <c>einzel run</c>.
    /// Empty in vacuum.
    /// </summary>
    /// <remarks>
    /// Carried rather than dropped, because a picture that claims to be the run's flight
    /// and drops the evidence about that flight's quality is GRD-2 broken at a new seam.
    /// </remarks>
    public IReadOnlyList<Core.Results.ValidityWarning> CollisionWarnings { get; init; } = [];

    /// <summary>Flies the ion and records its path for display.</summary>
    /// <param name="launch">Where and how fast the ion starts.</param>
    /// <param name="species">The ion.</param>
    /// <param name="field">The field it flies through.</param>
    /// <param name="settings">The integration settings.</param>
    /// <param name="detector">The stop function.</param>
    /// <param name="scoutInterval">
    /// The cadence of the scouting flight, in seconds - the model's own, which is chosen
    /// for a file and not for a picture.
    /// </param>
    /// <param name="samples">How many points the flight's length is divided into.</param>
    /// <param name="ceiling">
    /// How many points the fine path may hold before any collision is counted.
    /// </param>
    /// <param name="stream">
    /// Makes the ion's collision stream from its start, or returns null in vacuum. Called
    /// once per flight.
    /// </param>
    /// <returns>The flight and its two records.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The interval, the sample count or the ceiling is not positive.
    /// </exception>
    public static RecordedFlight Fly(
        in PhaseState launch,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction detector,
        double scoutInterval,
        int samples,
        int ceiling,
        Func<CollisionSampler?> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ceiling);

        var scout = new TrajectoryRecorder(scoutInterval);
        var sampler = stream();

        // Whether this flight has a gas at all, which is not whether it collided: a thin
        // gas can schedule no accepted collision in the whole flight and still be a gas
        // flight. Every gas-only branch below asks this and not the count, so a
        // zero-collision gas flight is treated as a gas flight and a vacuum one (a null
        // stream) is left exactly as it always was.
        var collisional = sampler is not null;

        var result = TrajectoryIntegrator.Integrate(
            launch, species, field, settings, detector, scout, sampler);

        var collisions = sampler?.Collisions ?? 0;

        // A scout cut short by its own ceiling has lost the end of the flight, and the
        // end is what the cadence is chosen from. Only a gas flight is flown again: a
        // vacuum one is left exactly as it always was. Flown again until it is whole -
        // room for every collision is not enough where the regular samples alone exceed
        // the first ceiling, and a scout that is still truncated would hand the fine
        // recorder a cadence chosen from a prefix of the flight.
        var scoutCapacity = scout.Capacity;

        while (scout.Truncated && collisional && scoutCapacity < int.MaxValue / 2)
        {
            scoutCapacity = Math.Max(scoutCapacity + collisions, 2 * scoutCapacity);
            scout = new TrajectoryRecorder(scoutInterval, scoutCapacity);

            sampler = stream();

            result = TrajectoryIntegrator.Integrate(
                launch, species, field, settings, detector, scout, sampler);
        }

        IReadOnlyList<Core.Results.ValidityWarning> warnings = sampler is null
            ? []
            : FlightTimeStudy.CollisionWarnings(
                sampler.BoundExceeded, sampler.SampledOutsideDensity, sampler.SampledOutsideFlow);

        if (scout.Samples.Count < 2)
        {
            return new RecordedFlight(result, EndedWhereFlown(scout.Samples, result, collisional), null, collisions)
            {
                CollisionWarnings = warnings,
            };
        }

        var flight = scout.Samples[^1].TimeSeconds - scout.Samples[0].TimeSeconds;

        if (!(flight > 0.0))
        {
            return new RecordedFlight(result, EndedWhereFlown(scout.Samples, result, collisional), null, collisions)
            {
                CollisionWarnings = warnings,
            };
        }

        // The same stream from its start, so this is the scouted flight again and not a
        // second collisional history: it has the same collisions, and room for each.
        var capacity = ceiling + collisions;
        var fine = new TrajectoryRecorder(flight / samples, capacity);

        TrajectoryIntegrator.Integrate(
            launch, species, field, settings, detector, fine, stream());

        // Room for one point per collision is enough where the flight between collisions
        // is a straight line. Where it is not, a collision can cost more than one point,
        // and a recorder that still filled is given more until it holds the whole path.
        while (fine.Truncated && collisional && capacity < int.MaxValue / 2)
        {
            capacity *= 2;
            fine = new TrajectoryRecorder(flight / samples, capacity);

            TrajectoryIntegrator.Integrate(
                launch, species, field, settings, detector, fine, stream());
        }

        return new RecordedFlight(
            result,
            EndedWhereFlown(scout.Samples, result, collisional),
            EndedWhereFlown(fine.Samples, result, collisional),
            collisions)
        {
            CollisionWarnings = warnings,
        };
    }

    /// <summary>Flies the ion once and records its path for a picture.</summary>
    /// <param name="launch">Where and how fast the ion starts.</param>
    /// <param name="species">The ion.</param>
    /// <param name="field">The field it flies through.</param>
    /// <param name="settings">The integration settings.</param>
    /// <param name="detector">The stop function.</param>
    /// <param name="samples">How many points the flight's length is divided into.</param>
    /// <param name="stream">
    /// Makes the ion's collision stream from its start, or returns null in vacuum. Called once.
    /// </param>
    /// <returns>
    /// The flight, with one path as both of its records; <see cref="Fine"/> is null where the
    /// path has fewer than two points or no duration, as <see cref="Fly"/> leaves it.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The sample count is not positive.</exception>
    /// <remarks>
    /// <para>
    /// <b>The same flight <see cref="Fly"/> flies first, and the only one.</b> A recorder is
    /// offered the integrator's accepted steps and takes no part in choosing them, so the
    /// result here - where the ion ended, when, on what - is the result of an unrecorded
    /// flight of the same ion to the last bit, which is what <c>einzel run</c> reports. What
    /// <see cref="Fly"/>'s second flight added was a record at a cadence chosen from the
    /// first one's length; <see cref="TrajectoryRecorder.ForPicture"/> reaches that cadence
    /// in the one flight, by spacing out what it holds as the flight lengthens.
    /// </para>
    /// <para>
    /// <b>What may differ from <see cref="Fly"/> is which accepted steps are drawn, and
    /// nothing else.</b> Every point is a state the flight passed through; a gap between two
    /// may be up to a quarter longer than the cadence. Every forced sample is kept - each
    /// collision, each end of a straight advance, where the ion stopped - with no ceiling to
    /// fill, so a collisional path needs no second flight to make room either, and a vacuum
    /// path with more forced points than a picture carries is whole where <see cref="Fly"/>'s
    /// stops at its ceiling. A caller that draws fewer points thins it (<see cref="Thin"/>).
    /// And the path always ends on the flight's final state, in vacuum as in gas, where
    /// <see cref="Fly"/> leaves a vacuum path that ran out of time at its last regular sample.
    /// </para>
    /// <para>
    /// The model's own sampling cadence takes no part. It is chosen for a file and not for a
    /// picture, and <see cref="Fly"/> used it only to learn the flight's length.
    /// </para>
    /// </remarks>
    public static RecordedFlight FlyOnce(
        in PhaseState launch,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction detector,
        int samples,
        Func<CollisionSampler?> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);

        var recorder = TrajectoryRecorder.ForPicture(samples);
        var sampler = stream();

        var result = TrajectoryIntegrator.Integrate(
            launch, species, field, settings, detector, recorder, sampler);

        IReadOnlyList<Core.Results.ValidityWarning> warnings = sampler is null
            ? []
            : FlightTimeStudy.CollisionWarnings(
                sampler.BoundExceeded, sampler.SampledOutsideDensity, sampler.SampledOutsideFlow);

        // Ended where the flight ended, in vacuum as in gas: an ion whose time runs out after
        // an ordinary step is not forced a sample there, and a picture drawn for this flight
        // alone has no earlier bits to keep to.
        var path = EndedWhereFlown(recorder.Spaced(samples), result, collisional: true);

        var drawn = path.Count >= 2 && path[^1].TimeSeconds - path[0].TimeSeconds > 0.0;

        return new RecordedFlight(result, path, drawn ? path : null, sampler?.Collisions ?? 0)
        {
            CollisionWarnings = warnings,
        };
    }

    /// <summary>The path, ending where the flight ended.</summary>
    /// <param name="samples">The recorded path.</param>
    /// <param name="result">How the flight ended.</param>
    /// <param name="collisional">
    /// Whether the flight had a gas stream at all - not whether it collided, since a gas
    /// flight with no accepted collision still runs out of time between samples.
    /// </param>
    /// <returns>The path, with the flight's final state appended where it was not recorded.</returns>
    /// <remarks>
    /// <para>
    /// The integrator forces a sample where an ion stops - on a detector, an electrode, the
    /// end of an analytic drift - and not where its time runs out after an ordinary step.
    /// So an ion that is still in flight at the ceiling, in a field the integrator steps
    /// through, is recorded to its last regular sample: up to one interval short of where
    /// it ended. In gas that is most ions of a funnel, a trap or a guide, and the drawn end
    /// then differs from the end <c>einzel run</c> reports for the same member - 0.54 mm in
    /// the 10 V/m case <c>DeclaredFlightTests</c> pins.
    /// </para>
    /// <para>
    /// Only a gas flight is completed here - one with a stream, whether or not it
    /// collided - because a vacuum picture is meant to be
    /// unchanged by this class to the last bit. In vacuum the gap rarely opens - with no
    /// collisions cutting them, the steps near the ceiling are long against the interval
    /// and the last one lands on a sample (four ions in the same 10 V/m field, timed out,
    /// end on their flown positions to the bit) - and where it does, a vacuum picture keeps
    /// the short end it always had.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<TrajectorySample> EndedWhereFlown(
        IReadOnlyList<TrajectorySample> samples, TrajectoryResult result, bool collisional)
    {
        if (!collisional || samples.Count == 0 || !(samples[^1].TimeSeconds < result.FlightTimeSeconds))
        {
            return samples;
        }

        var ended = new List<TrajectorySample>(samples.Count + 1);
        ended.AddRange(samples);
        ended.Add(new TrajectorySample(
            result.FlightTimeSeconds, result.FinalState.Position, result.FinalState.Velocity));

        return ended;
    }

    /// <summary>Keeps evenly spaced samples of a path, its first and its last among them.</summary>
    /// <param name="samples">The path.</param>
    /// <param name="keep">How many samples to keep; at least two.</param>
    /// <returns>The path itself where it already fits, otherwise the kept samples.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="keep"/> is less than two.</exception>
    /// <remarks>
    /// By index and not by time, so that a stretch dense with collisions keeps more of
    /// its kinks than a stretch with none. The last sample is always kept: where the ion
    /// ended is the one point of a path a reader checks against the run.
    /// </remarks>
    public static IReadOnlyList<TrajectorySample> Thin(IReadOnlyList<TrajectorySample> samples, int keep)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 2);

        if (samples.Count <= keep)
        {
            return samples;
        }

        var kept = new List<TrajectorySample>(keep);

        for (var k = 0; k < keep; k++)
        {
            kept.Add(samples[(int)((long)k * (samples.Count - 1) / (keep - 1))]);
        }

        return kept;
    }
}
