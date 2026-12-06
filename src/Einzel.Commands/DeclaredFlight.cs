using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>
/// The flight a model declares: its gas, and its collision stream per member, built in
/// one place for every consumer that flies an ion.
/// </summary>
/// <remarks>
/// <para>
/// A model in gas has been flown in vacuum by three consumers in turn - the figures of
/// merit, the section and animation renderers, and then the viewport and
/// <c>einzel render still</c>, whose bundle showed vacuum rays beside a run that collided.
/// The secular-frequency figure and <c>einzel preview</c> were found doing it when the
/// consumers were enumerated for this class. Each had its own copy of "resolve the gas
/// and - if anyone remembered - make the sampler".
/// </para>
/// <para>
/// What a consumer needs is here, so that the picture of an ion and the number reported
/// for it are the same flight: member <c>i</c> of a cloud drawn by the viewport and member
/// <c>i</c> flown by <c>einzel run</c> get the same gas and the same stream, and end at
/// the same place to the last bit. The stream itself comes from
/// <see cref="DeclaredCollisions.ForMember"/>, one assembly down, because the renderers
/// cannot reach this one.
/// </para>
/// </remarks>
internal static class DeclaredFlight
{
    /// <summary>The runtime gas a compiled model describes, imported fields and all.</summary>
    /// <param name="model">The compiled model.</param>
    /// <returns>The gas.</returns>
    /// <exception cref="EinzelException">
    /// The model declares an imported field and does not know where it was read from.
    /// </exception>
    /// <remarks>
    /// <para>
    /// A model carries the directory it was loaded from, so a consumer reached through
    /// a figure of merit can resolve a declared gas field just as <c>einzel run</c>
    /// can. Before that, <c>einzel test</c> could not test a model with an imported
    /// field at all - the seam between a study and the transport is a
    /// <c>Func&lt;CompiledModel, double?&gt;</c> with nowhere to put a path.
    /// </para>
    /// <para>
    /// Where the directory is absent - a document compiled from a string, which is
    /// what a sweep driver still hands down - <c>FromModel</c> refuses rather than
    /// returning a uniform stationary gas. That is the safe direction for a loader
    /// that forgets.
    /// </para>
    /// </remarks>
    internal static BackgroundGas GasFor(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.SourceDirectory is { } directory
            ? Io.GasFlowImport.Resolve(model.Gas, directory)
            : BackgroundGas.FromModel(model.Gas);
    }

    /// <summary>The collision stream for one member of the model's declared packet.</summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="gas">The gas, from <see cref="GasFor"/>.</param>
    /// <param name="species">The ion.</param>
    /// <param name="member">The ion's index in the declared cloud; zero for a single ion.</param>
    /// <param name="leg">The sequence leg; zero for a whole flight.</param>
    /// <returns>A fresh sampler at the start of its stream, or null in vacuum.</returns>
    internal static CollisionSampler? Collisions(
        CompiledModel model, BackgroundGas gas, IonSpecies species, int member = 0, int leg = 0) =>
        DeclaredCollisions.ForMember(gas, species, model.Gas, member, leg);

    /// <summary>Flies one member of the model's packet through the gas the model declares.</summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="gas">The gas, from <see cref="GasFor"/>.</param>
    /// <param name="species">The ion.</param>
    /// <param name="field">The assembled field.</param>
    /// <param name="settings">The integration settings.</param>
    /// <param name="detector">The stop function.</param>
    /// <param name="launch">Where and how fast the member starts.</param>
    /// <param name="member">Its index in the declared cloud; zero for a single ion.</param>
    /// <param name="recorder">Where the path is recorded, or null.</param>
    /// <param name="sampler">The stream the flight used, for its counts; null in vacuum.</param>
    /// <returns>How the flight ended.</returns>
    /// <remarks>
    /// There is no overload without the gas. That is the point: the integrator's own
    /// <c>collisions</c> parameter defaults to none, so the shortest call to it is a
    /// vacuum flight whatever the model says, and a consumer that reaches the integrator
    /// through here cannot leave the gas out by leaving an argument out.
    /// </remarks>
    internal static TrajectoryResult Fly(
        CompiledModel model,
        BackgroundGas gas,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction detector,
        in PhaseState launch,
        int member,
        TrajectoryRecorder? recorder,
        out CollisionSampler? sampler)
    {
        sampler = Collisions(model, gas, species, member);

        return TrajectoryIntegrator.Integrate(
            launch, species, field, settings, detector, recorder, sampler);
    }

    /// <summary>
    /// Flies one member of the model's packet through the declared gas and records its
    /// path for display.
    /// </summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="gas">The gas, from <see cref="GasFor"/>.</param>
    /// <param name="species">The ion.</param>
    /// <param name="field">The assembled field.</param>
    /// <param name="settings">The integration settings.</param>
    /// <param name="detector">The stop function.</param>
    /// <param name="launch">Where and how fast the member starts.</param>
    /// <param name="member">Its index in the declared cloud; zero for a single ion.</param>
    /// <param name="samples">How many points the flight's length is divided into.</param>
    /// <param name="ceiling">How many points the path may hold before collisions are counted.</param>
    /// <returns>The flight, scouted and recorded; see <see cref="RecordedFlight"/>.</returns>
    internal static RecordedFlight Record(
        CompiledModel model,
        BackgroundGas gas,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction detector,
        in PhaseState launch,
        int member,
        int samples,
        int ceiling) =>
        RecordedFlight.Fly(
            in launch, species, field, settings, detector, model.SampleIntervalSi, samples, ceiling,
            stream: () => Collisions(model, gas, species, member));
}
