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
    /// <summary>The ion as the model launches it, before a cloud spreads it.</summary>
    /// <param name="model">The compiled model.</param>
    /// <returns>Where it starts and how fast.</returns>
    internal static PhaseState Launch(CompiledModel model) =>
        new(model.SourcePosition, model.SourceDirection * model.LaunchSpeedSi());

    /// <summary>The accuracy and the time limit the model declares.</summary>
    /// <param name="model">The compiled model.</param>
    /// <returns>The settings a flight of record is integrated with.</returns>
    internal static IntegrationSettings Settings(CompiledModel model) => new()
    {
        RelativeTolerance = model.RelativeTolerance,
        MaximumFlightTime = model.MaximumFlightTimeSi,
    };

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
        DeclaredCollisions.ForMember(gas, species, model, member, leg);

    /// <summary>Flies one member of the model's packet through the gas the model declares.</summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="gas">The gas, from <see cref="GasFor"/>.</param>
    /// <param name="species">The ion.</param>
    /// <param name="field">The assembled field.</param>
    /// <param name="settings">The integration settings.</param>
    /// <param name="detector">The stop function.</param>
    /// <param name="launch">Where and how fast the member starts.</param>
    /// <param name="member">Its index in the declared cloud; zero for a single ion.</param>
    /// <param name="bornSeconds">
    /// When the member is born, on the instrument's clock: its entry of
    /// <see cref="IonCloud.BirthTime"/>, or zero for a single ion or a cloud with no birth window.
    /// </param>
    /// <param name="recorder">Where the path is recorded, or null.</param>
    /// <param name="sampler">The stream the flight used, for its counts; null in vacuum.</param>
    /// <param name="crossings">Planes to record the ion at as it crosses them, or null. Recording does not change the flight.</param>
    /// <returns>
    /// How the flight ended, with its time on the instrument's clock: the member's birth and
    /// its flight together.
    /// </returns>
    /// <remarks>
    /// <para>
    /// There is no overload without the gas. That is the point: the integrator's own
    /// <c>collisions</c> parameter defaults to none, so the shortest call to it is a
    /// vacuum flight whatever the model says, and a consumer that reaches the integrator
    /// through here cannot leave the gas out by leaving an argument out.
    /// </para>
    /// <para>
    /// Nor one without the birth, for the same reason: a consumer that flew a cloud's members
    /// all from zero would fly a model with a birth window as though it had none, and say
    /// nothing.
    /// </para>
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
        double bornSeconds,
        TrajectoryRecorder? recorder,
        out CollisionSampler? sampler,
        PlaneCrossings? crossings = null)
    {
        sampler = Collisions(model, gas, species, member);

        var (met, limits) = Born(field, settings, bornSeconds);

        var result = TrajectoryIntegrator.Integrate(
            launch, species, met, limits, detector, recorder, sampler, crossings);

        // Adding zero would leave the time as it is; not adding it leaves the result the
        // same object, so a cloud with no window is flown exactly as it always was.
        return bornSeconds > 0.0
            ? result with { FlightTimeSeconds = bornSeconds + result.FlightTimeSeconds }
            : result;
    }

    /// <summary>The instrument as an ion born at a given time meets it.</summary>
    /// <param name="field">The assembled field, on the instrument's clock.</param>
    /// <param name="settings">The integration settings, whose flight-time limit is on that clock.</param>
    /// <param name="bornSeconds">When the ion is born, on the instrument's clock.</param>
    /// <returns>
    /// The field and settings for a flight whose own clock starts at the ion's birth; the
    /// same two objects for an ion born at zero.
    /// </returns>
    /// <remarks>
    /// The integrator starts every flight at zero. An ion born later is flown through the
    /// instrument shifted by its birth - a driven field at the phase it has then, a sequence
    /// as far along as it is then - by the wrapper a sequence leg is flown with. A field that
    /// does not change with time is the same field whenever it is met and is not wrapped.
    /// The flight-time limit is on the instrument's clock, so the ion has what is left of it.
    /// </remarks>
    internal static (IElectrostaticField Field, IntegrationSettings Settings) Born(
        IElectrostaticField field, IntegrationSettings settings, double bornSeconds)
    {
        if (!(bornSeconds > 0.0))
        {
            return (field, settings);
        }

        var met = field is ITimeVaryingField varying ? new TimeShiftedField(varying, bornSeconds) : field;

        var limits = double.IsFinite(settings.MaximumFlightTime)
            ? settings with { MaximumFlightTime = settings.MaximumFlightTime - bornSeconds }
            : settings;

        return (met, limits);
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
    /// <param name="bornSeconds">When the member is born, on the instrument's clock; see <see cref="Fly"/>.</param>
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
        double bornSeconds,
        int samples,
        int ceiling)
    {
        var (met, limits) = Born(field, settings, bornSeconds);

        return RecordedFlight.Fly(
            in launch, species, met, limits, detector, model.SampleIntervalSi, samples, ceiling,
            stream: () => Collisions(model, gas, species, member));
    }

    /// <summary>
    /// Flies one member of the model's packet through the declared gas, once, and records its
    /// path for a picture.
    /// </summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="gas">The gas, from <see cref="GasFor"/>.</param>
    /// <param name="species">The ion.</param>
    /// <param name="field">The assembled field.</param>
    /// <param name="settings">The integration settings.</param>
    /// <param name="detector">The stop function.</param>
    /// <param name="launch">Where and how fast the member starts.</param>
    /// <param name="member">Its index in the declared cloud; zero for a single ion.</param>
    /// <param name="bornSeconds">When the member is born, on the instrument's clock; see <see cref="Fly"/>.</param>
    /// <param name="samples">How many points the flight's length is divided into.</param>
    /// <returns>The flight and its one path; see <see cref="RecordedFlight.FlyOnce"/>.</returns>
    /// <remarks>
    /// <see cref="Record"/> with one flight in place of two, for a picture, which needs the
    /// path and not the model's own sampling of it. The member's stream is made once, from
    /// its start, by the same function, so the ion is the run's ion of that index.
    /// </remarks>
    internal static RecordedFlight RecordOnce(
        CompiledModel model,
        BackgroundGas gas,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction detector,
        in PhaseState launch,
        int member,
        double bornSeconds,
        int samples)
    {
        var (met, limits) = Born(field, settings, bornSeconds);

        return RecordedFlight.FlyOnce(
            in launch, species, met, limits, detector, samples,
            stream: () => Collisions(model, gas, species, member));
    }

    /// <summary>REG-2's verdict on the flight a picture or a preview is about to show.</summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="gas">The gas, from <see cref="GasFor"/>.</param>
    /// <param name="field">Gives the assembled field; asked only where there is a gas to judge.</param>
    /// <param name="flightTimeSeconds">How long the flight was, where it is known; otherwise the longest it may be.</param>
    /// <returns>The trajectory mode's regime warnings; empty in vacuum or for a density.</returns>
    /// <remarks>
    /// <para>
    /// A figure of a model that declares a gas is a figure of a description that may not
    /// apply, and until the renderer flew the gas at all there was nothing here to say so.
    /// GRD-2 puts the rendered figure among the layers a validity warning must reach, and
    /// RND-11 gives the reason: the page is the artifact most likely to be looked at with
    /// none of the uncertainty apparatus attached.
    /// </para>
    /// <para>
    /// Moved here from <c>RenderCommand</c>, where only the section and the animation could
    /// reach it, so the viewport, the still and the preview - which fly the same gas - carry
    /// the same verdict.
    /// </para>
    /// <para>
    /// Computed here rather than in the renderer because it needs the instrument's
    /// smallest aperture and its drive frequency - model-format knowledge Einzel.Render
    /// deliberately does not have. Both accessors are the ones <c>einzel run</c> uses, so
    /// the figure and the run cannot disagree about the same flight.
    /// </para>
    /// </remarks>
    internal static IReadOnlyList<Core.Results.ValidityWarning> RegimeWarnings(
        CompiledModel model, Transport.Collisions.BackgroundGas gas, Func<IElectrostaticField> field, double? flightTimeSeconds = null)
    {
        // These are the trajectory mode's regime warnings, so they apply to a model that
        // flies trajectories. A diffusive model has a density and no trajectory to be outside
        // the validity of; stamping its figure "trajectory integration is not the description
        // of this physics" qualified the drawing of a funnel at 1.3 mbar for a mode it was not
        // using. The seventh appearance of asking the pressure a question that belongs to
        // the mode, and the first in the renderer - so it is asked of the mode, not of the
        // mode's name: a third mode that produces no trajectories inherits the answer.
        if (!gas.IsPresent || !Transport.TransportModes.Resolve(model.TransportMode).ProducesTrajectories)
        {
            return [];
        }

        var species = Transport.IonSpecies.FromModel(model);

        var numbers = Transport.Collisions.RegimeDiagnostics.Measure(
            gas,
            species,
            gas.SpeedThroughSi(model.SourcePosition, model.SourceDirection * model.LaunchSpeedSi()),
            flightTimeSeconds ?? model.MaximumFlightTimeSi,
            RunCommand.GasSpace(model, field()),
            RunCommand.DriveFrequency(model)) with { FlightIsTheLongest = flightTimeSeconds is null };

        return Transport.Collisions.RegimeDiagnostics.ForTrajectoryMode(gas, numbers);
    }
}
