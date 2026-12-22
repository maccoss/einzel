namespace Einzel.Transport.Collisions;

/// <summary>
/// The one place a collision stream is made for an ion a model declares.
/// </summary>
/// <remarks>
/// <para>
/// Every consumer that flies an ion through a model - a run, a figure of merit, a
/// section, an animation, the viewport, a still, the regime inspector, a preview, the
/// cost pilot - has to hand the integrator a sampler when the model declares a gas, and
/// the integrator's <c>collisions</c> parameter defaults to none. So the shortest
/// spelling of a flight is a vacuum flight, and it was written three times: the figures
/// of merit, the section and animation renderers, and the viewport each drew or measured
/// vacuum rays for a model whose <c>einzel run</c> collided. Each was fixed where it was
/// found, by writing <c>new CollisionSampler(...)</c> once more, which left the next
/// consumer free to forget it again.
/// </para>
/// <para>
/// Nothing outside <c>Einzel.Transport</c> constructs a <see cref="CollisionSampler"/>
/// now. It asks here, by member, and a source test (<c>DeclaredFlightConsumerTests</c>)
/// enumerates every file that calls an integrator and refuses one that neither asks here
/// nor is listed with the reason it has no gas to fly.
/// </para>
/// <para>
/// It lives in the transport assembly, below the command layer, because the renderers do:
/// <c>Einzel.Render</c> references this assembly and not the commands.
/// </para>
/// </remarks>
public static class DeclaredCollisions
{
    /// <summary>The collision stream for one member of the packet a model declares.</summary>
    /// <param name="gas">
    /// The gas, already resolved - imported fields read from the model's own directory.
    /// </param>
    /// <param name="species">The ion.</param>
    /// <param name="model">
    /// The model, for its gas's seed and for the recording its ions start from, if they do.
    /// </param>
    /// <param name="member">
    /// The ion's index in the declared cloud. A model with no cloud flies member zero, so
    /// a single-ion run and the first ion of a cloud are the same collisional history.
    /// </param>
    /// <param name="leg">
    /// The sequence leg, for a flight walked phase by phase; zero for a whole flight.
    /// </param>
    /// <returns>
    /// A fresh sampler at the start of its stream, or null where there is no gas - which
    /// is what the integrator takes to mean vacuum, bit for bit.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <para>
    /// A new sampler on every call, because a sampler carries the random state: two
    /// integrations of one member that are meant to be the same flight (a scout and its
    /// resample, the rungs of a convergence ladder) each need the stream from its start.
    /// </para>
    /// <para>
    /// The seed, the member and the leg go to the sampler separately and are mixed there
    /// (<see cref="MemberRandom"/>), never added: <c>seed + member</c> gave every ion a
    /// stream correlated with its neighbor's.
    /// </para>
    /// </remarks>
    public static CollisionSampler? ForMember(
        BackgroundGas gas,
        IonSpecies species,
        Core.Model.CompiledModel model,
        int member = 0,
        int leg = 0)
    {
        ArgumentNullException.ThrowIfNull(gas);
        ArgumentNullException.ThrowIfNull(model);

        return gas.IsPresent
            ? new CollisionSampler(
                gas, species.MassSi, species.ChargeSi, SeedOf(model), member, leg)
            : null;
    }

    /// <summary>The seed a model's collision streams are made from.</summary>
    /// <remarks>
    /// The gas's own, unless the ions were recorded by another run: that run's gas ordinarily
    /// has the same seed, and ion k here would meet the draws ion k met there. The recording's
    /// own number is folded in, so a flight continued in a second model has new collisions, the
    /// same ones each time it is run.
    /// </remarks>
    private static int SeedOf(Core.Model.CompiledModel model) => model.Cloud.Recorded is { } recorded
        ? unchecked((int)(MemberRandom.Key(model.Gas.Seed, recorded.StreamKey, RecordedLeg) >> 32))
        : model.Gas.Seed;

    /// <summary>Marks a key made from a recording, which no sequence leg uses.</summary>
    private const int RecordedLeg = -2;
}
