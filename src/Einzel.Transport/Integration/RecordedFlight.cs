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

        var result = TrajectoryIntegrator.Integrate(
            launch, species, field, settings, detector, scout, sampler);

        var collisions = sampler?.Collisions ?? 0;

        // A scout cut short by its own ceiling has lost the end of the flight, and the
        // end is what the cadence is chosen from. Only a collisional flight is flown
        // again: a vacuum one is left exactly as it always was.
        if (scout.Truncated && collisions > 0)
        {
            scout = new TrajectoryRecorder(scoutInterval, scout.Capacity + collisions);

            result = TrajectoryIntegrator.Integrate(
                launch, species, field, settings, detector, scout, stream());
        }

        if (scout.Samples.Count < 2)
        {
            return new RecordedFlight(result, scout.Samples, null, collisions);
        }

        var flight = scout.Samples[^1].TimeSeconds - scout.Samples[0].TimeSeconds;

        if (!(flight > 0.0))
        {
            return new RecordedFlight(result, scout.Samples, null, collisions);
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
        while (fine.Truncated && collisions > 0 && capacity < int.MaxValue / 2)
        {
            capacity *= 2;
            fine = new TrajectoryRecorder(flight / samples, capacity);

            TrajectoryIntegrator.Integrate(
                launch, species, field, settings, detector, fine, stream());
        }

        return new RecordedFlight(result, scout.Samples, fine.Samples, collisions);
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
