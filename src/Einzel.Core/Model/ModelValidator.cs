using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

/// <summary>The outcome of validating a model document.</summary>
/// <param name="Model">The compiled model, or null when validation failed.</param>
/// <param name="Errors">Every error found, in document order.</param>
public sealed record ModelValidation(CompiledModel? Model, IReadOnlyList<EinzelError> Errors)
{
    /// <summary>Whether the document validated.</summary>
    public bool IsValid => Model is not null && Errors.Count == 0;
}

/// <summary>
/// Validates a model document and compiles it to SI.
/// </summary>
/// <remarks>
/// <para>
/// Every error is collected rather than thrown on the first failure. AGT-3 makes
/// errors recovery instructions, and the recovery an agent wants is the full
/// list: fixing one unit at a time across five round trips is the behavior this
/// avoids.
/// </para>
/// <para>
/// Checks are ordered so that later ones can assume earlier ones passed. Where a
/// prerequisite is missing the dependent check is skipped rather than reported as
/// a second failure, so one mistake produces one error.
/// </para>
/// </remarks>
public static class ModelValidator
{
    /// <summary>Validates and compiles a document.</summary>
    /// <param name="document">The document to validate.</param>
    /// <returns>The compiled model, or the errors that prevented it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static ModelValidation Validate(ModelDocument document) => Validate(document, overrides: null);

    /// <summary>Validates and compiles a document with parameter overrides applied.</summary>
    /// <param name="document">The document to validate.</param>
    /// <param name="overrides">
    /// Replacement values for free parameters, as a sweep or optimizer supplies.
    /// Derived parameters re-evaluate against them.
    /// </param>
    /// <returns>The compiled model, or the errors that prevented it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    /// <param name="sourceDirectory">
    /// The directory the document was read from, which the paths it references are
    /// resolved against. Null for a document compiled from a string, and a consumer
    /// that needs to read one of those files is then refused rather than given a
    /// model whose declared gas field is silently absent.
    /// </param>
    public static ModelValidation Validate(
        ModelDocument document,
        IReadOnlyDictionary<string, Quantity>? overrides,
        string? sourceDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        // Where a file an electrode names is looked for. Held for the length of this call on
        // the thread making it, so that it reaches the one place that reads such a file
        // without passing through every function between here and there; a study validating
        // on several threads has one on each.
        var outer = meshDirectory;

        meshDirectory = sourceDirectory;

        try
        {
            return Check(document, overrides, sourceDirectory);
        }
        finally
        {
            meshDirectory = outer;
        }
    }

    /// <summary>The folder a mesh electrode's file is resolved against, during a validation on this thread.</summary>
    [ThreadStatic]
    private static string? meshDirectory;

    /// <summary>The surface last read from each file in each unit, with the hash of the bytes it was read from.</summary>
    /// <remarks>
    /// A staged or swept model compiles its electrodes many times over, and a part of a
    /// hundred thousand triangles should be indexed once. The file is read and hashed every
    /// time, which is milliseconds, and the surface is built again only when the bytes differ:
    /// a length and a date can both survive a re-export, and the manifest hashes the bytes. One
    /// entry a file and unit, so a part edited fifty times in a long session holds one surface.
    /// </remarks>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string File, double Unit, double Tolerance), (string Hash, Geometry.TriangleMesh Mesh)> Meshes = new();

    /// <summary>Validates and compiles a document, the folder its files are in already set.</summary>
    private static ModelValidation Check(
        ModelDocument document,
        IReadOnlyDictionary<string, Quantity>? overrides,
        string? sourceDirectory)
    {
        var errors = new List<EinzelError>();

        ValidateSchemaVersion(document, errors);

        var surface = ParameterSurface.Resolve(document.Parameters, overrides, errors);

        if (surface is null)
        {
            return new ModelValidation(null, errors);
        }

        var p = surface.Values();

        // A mixture says what it is transporting in `species`, so `ion` is neither required nor
        // permitted - and asking ValidateIon anyway would refuse every valid mixture for a
        // missing field, before the check that explains why it is missing ever ran.
        var declaresSpecies = document.Species is { Count: > 0 };

        var (mass, charge) = declaresSpecies
            ? (null, null)
            : ValidateIon(document.Ion, p, errors);
        // Fields are compiled before the source because whether a source may start
        // at rest depends on whether anything else can accelerate it: a beam
        // carries its own energy, a trapped packet is accelerated by the
        // instrument. Their errors go to a separate list and are spliced back
        // afterwards, so the reordering does not leak into the reported order -
        // ModelValidation promises errors in document order and /source precedes
        // /fields.
        var fieldErrors = new List<EinzelError>();

        // A stage sets parameters, so resolving one means resolving the whole
        // surface again with those values layered on - derived parameters and all.
        //
        // Used once, to resolve the timeline before any element is compiled. It was a
        // closure "because only the solve branch needs it, and threading the declared
        // parameters through every field kind would put the sequencer in the signature
        // of things that have nothing to do with it" - and that argument was wrong in a
        // way that cost a defect. The analytic kinds have everything to do with it: a
        // phase gives them different numbers, and while the timeline reached only the
        // solve branch they stayed frozen at baseline while the solved elements moved.
        IReadOnlyDictionary<string, Quantity>? Restage(
            IReadOnlyDictionary<string, Quantity> set, List<EinzelError> into)
        {
            var merged = new Dictionary<string, Quantity>(StringComparer.Ordinal);

            if (overrides is not null)
            {
                foreach (var (name, value) in overrides)
                {
                    merged[name] = value;
                }
            }

            foreach (var (name, value) in set)
            {
                merged[name] = value;
            }

            return ParameterSurface.Resolve(document.Parameters, merged, into)?.Values();
        }

        // Gathered before any element is compiled, and handed to all of them. A phase
        // is the instrument's rather than one element's, so a parameter it sets has to
        // reach every expression written over it - which is exactly what compiling
        // stages per element failed to do.
        var timeline = Timeline(document, Restage, fieldErrors, out var timelinePath);

        var fields = ValidateFields(document.Fields, p, timeline, fieldErrors);

        // A field that failed to compile is not evidence that nothing can
        // accelerate the ion, it is evidence that we cannot tell. Saying otherwise
        // adds a second error advising the author to declare a field they did
        // declare, and one mistake should produce one error.
        //
        // The timeline reports into the same list, so a malformed sequence suppresses
        // this too. That is the same reasoning - a document whose phases did not resolve
        // has not told us what its electrodes hold - rather than an accident of sharing
        // a list.
        var canAccelerate = fieldErrors.Count > 0 || CanAccelerate(fields);

        // Each species may start from a source of its own (schema 0.31), which then stands in
        // place of the model's for that species. The model's is required unless every species
        // carries one, and refused when every species does: a source nothing starts from is a
        // document that thinks it said something.
        var speciesSources = ValidateSpeciesSources(document, p, errors, canAccelerate, out var everySpeciesHasASource);

        SourceValues? source;

        if (!everySpeciesHasASource)
        {
            source = declaresSpecies && document.Source is null
                ? MissingMixtureSource(document, errors)
                : ValidateSource(document.Source, p, errors, canAccelerate);
        }
        else
        {
            if (document.Source is not null)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = "/source",
                    Constraint = "every species declares a source of its own, so nothing starts from the model's",
                    Suggestion = "remove the model's \"source\", or remove the \"source\" of each species that "
                        + "should start from it",
                });
            }

            // The model's own source fields are then the first species', as its mass and charge
            // are: enough for a diagnostic that needs a source, and every species is flown from
            // its own through CompiledModel.ForSpecies.
            source = speciesSources[0];
        }

        errors.AddRange(fieldErrors);

        var detector = ValidateDetector(document.Detector, p, errors);

        if (detector?.Radius is { } detectorRadius)
        {
            DetectorRadiusHeld(document.Detector!.Radius, "/detector/radius", detectorRadius, timeline, errors);
        }

        // Every mode this run uses, not only the model's own. A phase may name a
        // different one, and the diffusive requirements - a gas, a mobility, a density
        // grid - are needed if ANY phase is diffusive. Gating them on the model's mode
        // alone let a trajectory model with a diffusive phase validate and then fail at
        // run time with the gas it never declared.
        //
        // This is the sixth time a check here has had to learn a new configuration: the
        // DC, the drive, the 3D arm, the solved stages, the analytic phases, and now the
        // phase modes. A check that asks what an instrument is doing must ask over every
        // configuration it has.
        var modes = Modes(document, timeline);
        var collectors = ValidateCollectors(document.Detector, fields, modes, errors);
        var furtherPlanes = ValidateFurtherPlanes(document.Detector, fields, modes, timeline, p, errors);
        var transport = ValidateTransport(document.Transport, p, modes, errors);
        var recordingPlanes = ValidateRecording(document.Record, document.Transport, modes, p, errors);

        ValidateMagneticTransport(document.Fields, modes, errors);

        // A ramp in a diffusive phase used to be refused here, because the density solver
        // stepped through a field it held fixed within a phase. It re-samples the field
        // every step now, so a ramped diffusive phase is the elution scan of a mobility
        // analyzer rather than a thing to write as a staircase.
        if (errors.Count > 0
            || (!declaresSpecies && (mass is null || charge is null))
            || source is null || detector is null || transport is null)
        {
            return new ModelValidation(null, errors);
        }

        // After transport, because a species may derive its mobility from the gas - which is
        // the same ordering ValidateMobility already needed and for the same reason.
        var mixture = ValidateSpecies(document, transport.Gas, modes, timeline, speciesSources, p, errors);

        if (errors.Count > 0)
        {
            return new ModelValidation(null, errors);
        }

        var model = new CompiledModel
        {
            SourceDirectory = sourceDirectory,
            Source = document,

            // A mixture leaves these at its first population's values. Enough for the
            // diagnostics that need AN ion - a Knudsen number, a regime check - and never
            // enough to be mistaken for all of them, because `IsMixture` is what a caller
            // asks when the difference matters.
            MassSi = mixture.Count > 0 ? mixture[0].MassSi : mass!.Value,
            ChargeSi = mixture.Count > 0 ? mixture[0].ChargeSi : charge!.Value,
            Species = mixture,
            SourcePosition = source.Position,
            SourceDirection = source.Direction,
            Cloud = source.Cloud,
            AccelerationPotentialSi = source.Potential,
            EnergyFraction = source.EnergyFraction,
            Fields = fields,
            DetectorPoint = detector.Value.Point,
            DetectorNormal = detector.Value.Normal,
            DetectorRadiusSi = detector.Value.Radius,
            Collectors = collectors,
            FurtherDetectorPlanes = furtherPlanes,
            RecordingPlanes = recordingPlanes,
            TransportMode = transport.Mode,

            // A phase that names no mode keeps the model's, which is the same rule its
            // parameter overrides follow. So a model with no sequence and one whose
            // every phase runs in the declared mode are the same run.
            Phases = Schedule(timeline, transport.Mode),
            TimelinePath = timelinePath,
            RelativeTolerance = transport.RelativeTolerance,
            MaximumFlightTimeSi = transport.MaximumFlightTime,
            SampleIntervalSi = transport.SampleInterval,
            Gas = transport.Gas,
            Mobility = transport.Mobility,
            DensityGrid = transport.DensityGrid,
            SpaceChargeMode = transport.SpaceCharge,
            SpaceChargeGrid = transport.SpaceChargeGrid,
            ImageCharges = document.Transport?.ImageCharges ?? false,
            DensityStep = transport.DensityStep,
            Parameters = surface,
        };

        // A recording gives speeds, and the potential that stands for one depends on which ion
        // has it, so it is worked out once the ion is known.
        if (model.Cloud.Recorded is { } recordedIons)
        {
            model = model with { AccelerationPotentialSi = recordedIons.MeanPotential(model.MassSi, model.ChargeSi) };
        }

        // What is checked of the model's source. Where the model declares none, these fields
        // are the first species' and an error about them is that species'.
        var ofSource = new List<EinzelError>();

        ValidateGeometryConsistency(model, ofSource);
        ValidateBeam(model, ofSource);
        ValidateBirth(model, modes, ofSource);

        // Of the ion that starts from it: with several species, each that declares no source of
        // its own, asked below.
        if (mixture.Count == 0)
        {
            ValidateRecordedIon(model, ofSource);
        }

        for (var i = 0; i < mixture.Count; i++)
        {
            var asked = new List<EinzelError>();

            ValidateRecordedIon(model.ForSpecies(i), asked);

            errors.AddRange(asked.Select(error => mixture[i].Source is null
                ? error with { Constraint = $"species '{mixture[i].Name}': {error.Constraint}" }
                : AtSpecies(error, i, mixture[i].Name)));
        }

        errors.AddRange(everySpeciesHasASource
            ? ofSource.Select(error => IsAboutTheSource(error) ? AtSpecies(error, 0, mixture[0].Name) : error)
            : ofSource);

        // The same of every other source a species declares, asked of the model that species
        // is flown as. Only what is said of the source is kept: everything else about that
        // model is the mixture's own and has been said once already.
        for (var i = everySpeciesHasASource ? 1 : 0; i < mixture.Count; i++)
        {
            if (mixture[i].Source is null)
            {
                continue;
            }

            var one = model.ForSpecies(i);
            var ofThisSource = new List<EinzelError>();

            ValidateGeometryConsistency(one, ofThisSource);
            ValidateBeam(one, ofThisSource);
            ValidateBirth(one, modes, ofThisSource);

            errors.AddRange(ofThisSource.Where(IsAboutTheSource).Select(error => AtSpecies(error, i, mixture[i].Name)));
        }

        ValidateFlownMixture(model, errors);
        ValidateImageCharges(model, errors);

        return errors.Count > 0 ? new ModelValidation(null, errors) : new ModelValidation(model, errors);
    }

    /// <summary>
    /// Image charges are solved for on one volume solve's mesh, for a packet that pushes on
    /// itself; refused where either is missing.
    /// </summary>
    /// <remarks>
    /// Refused rather than ignored, each by name, because a model that asks for the electrodes'
    /// share of its self-field and silently gets the free-space one reads exactly like one that
    /// got it. A cross-section or an axisymmetric solve is not a smaller case of the same
    /// thing: its conductors go on for ever along an axis or round it, so the images it could
    /// solve for are those of a line or a ring of charge, and a packet is neither.
    /// </remarks>
    private static void ValidateImageCharges(CompiledModel model, List<EinzelError> errors)
    {
        if (!model.ImageCharges)
        {
            return;
        }

        const string Path = "/transport/imageCharges";

        if (model.SpaceChargeMode is not ("direct" or "pic"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = Path,
                Constraint = "image charges are a part of the self-field of a packet whose ions push on one "
                    + $"another, and \"spaceCharge\" is '{model.SpaceChargeMode}'",
                Observed = new ObservedValue(0.0, model.SpaceChargeMode),
                Suggestion = "set \"spaceCharge\" to \"direct\" or \"pic\", or remove \"imageCharges\"",
            });

            return;
        }

        for (var index = 0; index < model.Fields.Count; index++)
        {
            if (model.Fields[index].Kind == CompiledFieldKind.Solved2D)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = Path,
                    Constraint = $"field {index} is a solved2d element: a cross-section's conductors run on for ever "
                        + "along an axis and an axisymmetric solve's all the way round one, so the images such a "
                        + "solve has are those of a line or a ring of charge, and a packet is a blob",
                    Suggestion = "remove \"imageCharges\", or declare the geometry as a \"solved3d\" volume",
                });

                return;
            }
        }

        var volumes = 0;
        var reflected = -1;

        for (var index = 0; index < model.Fields.Count; index++)
        {
            if (model.Fields[index].Solve3D is { } volume)
            {
                volumes++;

                if (volume.ReflectAboutX is not null)
                {
                    reflected = index;
                }
            }
        }

        if (volumes != 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = Path,
                Constraint = volumes == 0
                    ? "image charges are solved for on the mesh of a solved3d element, and this model has none: "
                        + "an analytic field declares no conductor surface to draw charge onto"
                    : $"image charges are solved for on the mesh of one solved3d element, and this model has {volumes}: "
                        + "the charge a packet draws onto the conductors of one element is not independent of the "
                        + "conductors of another, and this build does not solve them together",
                Observed = new ObservedValue(volumes, "solved3d elements"),
                Suggestion = volumes == 0
                    ? "remove \"imageCharges\", or declare the electrodes as a \"solved3d\" volume"
                    : "remove \"imageCharges\", or declare the conductors near the packet in one \"solved3d\" element",
            });

            return;
        }

        if (reflected >= 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = Path,
                Constraint = $"field {reflected} is solved as one half of a reflection (\"reflectAboutX\"): the "
                    + "geometry is mirrored and the packet is not, so the half's mesh cannot hold the image "
                    + "potential of a packet on one side",
                Suggestion = "remove \"imageCharges\", or declare the whole geometry without \"reflectAboutX\"",
            });
        }
    }

    /// <summary>
    /// A continuous beam is ions added to a density, so it needs a run that steps one density
    /// throughout.
    /// </summary>
    /// <remarks>
    /// Refused rather than ignored where it cannot act: a trajectory flight launches the ions it
    /// declares and would fly as though no beam had been asked for, and a mixture declares its
    /// populations per species, where one rate says nothing about which of them arrives.
    /// </remarks>
    private static void ValidateBeam(CompiledModel model, List<EinzelError> errors)
    {
        if (!(model.Cloud.RateIonsPerSecond > 0.0))
        {
            return;
        }

        // The modes the run actually uses: every phase's where there is a sequence, and the
        // model's own only where there is none. `Modes` also holds the model's own mode beside
        // a sequence that overrides it in every phase, which is a run that steps a density
        // throughout.
        var used = model.Phases.Count > 0 ? model.Phases.Select(phase => phase.Mode) : [model.TransportMode];

        if (used.Any(mode => !string.Equals(mode, "diffusion", StringComparison.Ordinal)))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/cloud/rate",
                Constraint = "a continuous beam is added to a density as it is stepped, which is the "
                    + "diffusive mode; this run flies trajectories in at least one phase",
                Observed = new ObservedValue(model.Cloud.RateIonsPerSecond, "1/s"),
                Suggestion = "set \"transport\": { \"mode\": \"diffusion\" } and leave every phase in "
                    + "it, or remove the rate and declare a packet with \"population\"",
            });
        }

        if (model.Species.Count > 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/cloud/rate",
                Constraint = "one rate does not say which of several ion populations is arriving",
                Observed = new ObservedValue(model.Cloud.RateIonsPerSecond, "1/s"),
                Suggestion = "declare a \"rate\" on each species that arrives as a beam, and remove this one",
            });
        }
    }

    /// <summary>
    /// A time of birth is an ion's own clock, so it needs a run that flies every ion alone.
    /// </summary>
    /// <remarks>
    /// Refused rather than ignored where it cannot act, each at the key: a density has no ion
    /// to be born late (a beam there is a <c>rate</c>); a packet under space charge advances
    /// on one shared clock; the wrapper that puts an ion on its own clock carries an electric
    /// field and would drop a magnet; and an ion born at or after the flight-time limit is
    /// never flown.
    /// </remarks>
    private static void ValidateBirth(CompiledModel model, HashSet<string> modes, List<EinzelError> errors)
    {
        var recorded = model.Cloud.Recorded is not null;
        var window = model.Cloud.LastBirthSeconds;

        // A density has no ions to start in the states they were recorded in, whenever they
        // were born.
        if (recorded && modes.Contains("diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/recorded",
                Constraint = "recorded ions are flown each along its own path, and this run steps a density (as "
                    + "its transport mode or in a sequence phase)",
                Suggestion = "fly the model with \"mode\": \"trajectory\" in every phase, or describe the packet "
                    + "with a \"cloud\"",
            });

            return;
        }

        // Recorded ions are refused whether or not their times differ. A table whose ions all
        // cross at one instant is no exception: whether a model runs would otherwise hang on
        // what its table happens to hold.
        if (!recorded && !(window > 0.0))
        {
            return;
        }

        var Path = recorded ? "/source/recorded" : "/source/cloud/birthWindow";
        var without = recorded ? "start from a \"cloud\"" : "remove the birth window";

        void Refuse(string code, string constraint, string suggestion) =>
            errors.Add(new EinzelError
            {
                Code = code,
                Path = Path,
                Constraint = constraint,
                Observed = new ObservedValue(window * 1e6, "us"),
                Suggestion = suggestion,
            });

        if (modes.Contains("diffusion"))
        {
            Refuse(
                ErrorCodes.SchemaInvalid,
                "a time of birth belongs to an ion flown along its own path, and this run steps a "
                + "density (as its transport mode or in a sequence phase), which has no ion to be born late",
                "in a density run ions that keep arriving are a \"rate\" on the cloud; or fly the "
                + "model with \"mode\": \"trajectory\" in every phase");
        }

        if (model.ModelsSpaceCharge)
        {
            Refuse(
                ErrorCodes.SchemaInvalid,
                $"spaceCharge '{model.SpaceChargeMode}' flies the packet together on one clock, and "
                + (recorded
                    ? "recorded ions each start at the time they were recorded"
                    : "ions born at different times are not all there to push on each other"),
                $"set \"spaceCharge\": \"none\", or {without}");
        }

        if (model.Fields.Any(field => field.IsMagnetic))
        {
            Refuse(
                ErrorCodes.RegimeInvalid,
                "a time of birth is not applied in a model with a magnetic field: an ion is put on "
                + "its own clock by a wrapper that carries the electric field alone",
                $"{without}, or remove the magnetic element");
        }

        if (double.IsFinite(model.MaximumFlightTimeSi) && window >= model.MaximumFlightTimeSi)
        {
            Refuse(
                ErrorCodes.ValueOutOfBounds,
                (recorded ? "the last recorded ion must start" : "the birth window must end")
                + " before the flight-time limit, which is on the same "
                + $"clock ({model.MaximumFlightTimeSi * 1e6:G6} us): an ion born at the limit is never flown",
                recorded
                    ? "raise \"maximumFlightTime\", or choose the crossings nearer in time"
                    : "shorten the window or raise \"maximumFlightTime\"");
        }
    }

    /// <summary>What several species flown as trajectories cannot be combined with.</summary>
    /// <remarks>
    /// With the pairwise sum the species are one packet and push on each other; with no space
    /// charge each is flown alone. The grid method and the image charges are written for a
    /// packet of one mass, so they are refused rather than run for the first species' mass.
    /// </remarks>
    private static void ValidateFlownMixture(CompiledModel model, List<EinzelError> errors)
    {
        if (!model.IsFlownMixture || !model.ModelsSpaceCharge)
        {
            return;
        }

        if (!string.Equals(model.SpaceChargeMode, "direct", StringComparison.Ordinal))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceCharge",
                Constraint = $"spaceCharge '{model.SpaceChargeMode}' carries a packet of one mass, and this "
                    + "model flies several species",
                Suggestion = "set \"spaceCharge\": \"direct\", which sums the push between every pair "
                    + "whatever their masses, or \"none\" to fly each species alone",
            });

            return;
        }

        if (model.ImageCharges)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/imageCharges",
                Constraint = "image charges are solved for a packet of one mass, and this model flies several species",
                Suggestion = "remove \"imageCharges\", or model one ion with \"ion\"",
            });
        }

        // Two species of one point each, at one point, are the packet at a point that a single
        // cloud is refused for: nothing separates them and the force between them is unbounded.
        for (var i = 0; i < model.Species.Count; i++)
        {
            for (var j = i + 1; j < model.Species.Count; j++)
            {
                var (one, other) = (model.ForSpecies(i), model.ForSpecies(j));

                if (AtAPoint(one.Cloud) && AtAPoint(other.Cloud)
                    && (one.SourcePosition - other.SourcePosition).Length <= 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"/species/{j}",
                        Constraint = $"species '{model.Species[i].Name}' and '{model.Species[j].Name}' start at one "
                            + "point with no spread, where the force between them is unbounded and not large",
                        Suggestion = "give the source cloud a transverseSpread or a longitudinalSpread, or give "
                            + "one of them a source of its own",
                    });
                }
            }
        }
    }

    private static bool AtAPoint(IonCloudSettings cloud) =>
        cloud.TransverseSpreadM <= 0.0 && cloud.LongitudinalSpreadM <= 0.0;

    private static void ValidateSchemaVersion(ModelDocument document, List<EinzelError> errors)
    {
        if (string.IsNullOrWhiteSpace(document.SchemaVersion))
        {
            errors.Add(Missing("/schemaVersion", "a model document must declare its schema version",
                $"add \"schemaVersion\": \"{ModelSchema.CurrentVersion}\""));
            return;
        }

        if (!ModelSchema.SupportedVersions.Contains(document.SchemaVersion, StringComparer.Ordinal))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/schemaVersion",
                Constraint = $"this build reads schema versions {string.Join(", ", ModelSchema.SupportedVersions)}",
                Observed = new ObservedValue(0.0, document.SchemaVersion),
                Suggestion = $"this build writes version {ModelSchema.CurrentVersion}",
            });
        }
    }

    private static (double? Mass, double? Charge) ValidateIon(IonDocument? ion, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (ion is null)
        {
            errors.Add(Missing("/ion", "a model must declare the ion being tracked",
                "add an \"ion\" object with \"massToCharge\" and \"chargeNumber\""));
            return (null, null);
        }

        if (ion.ChargeNumber == 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/ion/chargeNumber",
                Constraint = "an ion cannot have zero charge",
                Observed = new ObservedValue(0, "1"),
                Suggestion = "use 1 for a singly charged cation",
            });
        }

        if (ion.MassToCharge is null)
        {
            errors.Add(Missing("/ion/massToCharge", "the ion's mass-to-charge ratio is required",
                "add {\"value\": 500, \"unit\": \"Da\"}"));
            return (null, null);
        }

        var massToCharge = TryQuantity(ion.MassToCharge, "/ion/massToCharge", Dimension.MassDimension, p, errors);

        if (massToCharge is null || ion.ChargeNumber == 0)
        {
            return (null, null);
        }

        if (massToCharge.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/ion/massToCharge",
                Constraint = "mass-to-charge must be positive",
                Observed = new ObservedValue(ion.MassToCharge.Value, ion.MassToCharge.Unit),
                Suggestion = "supply a positive mass-to-charge ratio",
            });
            return (null, null);
        }

        var mass = massToCharge.Value.SiValue * Math.Abs(ion.ChargeNumber);
        var charge = Quantity.From(ion.ChargeNumber, "e").SiValue;

        return (mass, charge);
    }

    private sealed record SourceValues(
        Vec3 Position, Vec3 Direction, double Potential, double EnergyFraction, IonCloudSettings Cloud);

    /// <summary>Whether an error is located in the model's <c>source</c>.</summary>
    private static bool IsAboutTheSource(EinzelError error) =>
        string.Equals(error.Path, "/source", StringComparison.Ordinal)
        || error.Path.StartsWith("/source/", StringComparison.Ordinal);

    /// <summary>
    /// An error about a source, as an error about the source one species declares: located
    /// under that species and naming it.
    /// </summary>
    /// <remarks>
    /// A species' source is the same object the model's is and is held to the same checks by
    /// the same code, which writes its paths against <c>/source</c>. Moved here afterwards, so
    /// that there is one set of checks and not a second written against another path.
    /// </remarks>
    private static EinzelError AtSpecies(EinzelError error, int index, string? name) => error with
    {
        Path = $"/species/{index}{error.Path}",
        Constraint = (string.IsNullOrWhiteSpace(name) ? $"species {index}: " : $"species '{name}': ") + error.Constraint,
        Suggestion = error.Suggestion?
            .Replace("/source/", $"/species/{index}/source/", StringComparison.Ordinal),
    };

    /// <summary>Validates the source each species declares for itself, where it declares one.</summary>
    /// <returns>One entry a species, null where the species declares none or its source is in error.</returns>
    private static SourceValues?[] ValidateSpeciesSources(
        ModelDocument document,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors,
        bool canAccelerate,
        out bool everySpeciesHasASource)
    {
        var declared = document.Species ?? [];
        var sources = new SourceValues?[declared.Count];

        everySpeciesHasASource = declared.Count > 0 && declared.All(member => member.Source is not null);

        for (var i = 0; i < declared.Count; i++)
        {
            if (declared[i].Source is not { } own)
            {
                continue;
            }

            var found = new List<EinzelError>();

            sources[i] = ValidateSource(own, p, found, canAccelerate);
            errors.AddRange(found.Select(error => AtSpecies(error, i, declared[i].Name)));
        }

        return sources;
    }

    /// <summary>The refusal of a mixture with no model source where some species has none of its own.</summary>
    private static SourceValues? MissingMixtureSource(ModelDocument document, List<EinzelError> errors)
    {
        var without = document.Species!
            .Select((member, index) => (member, index))
            .Where(entry => entry.member.Source is null)
            .Select(entry => string.IsNullOrWhiteSpace(entry.member.Name) ? $"species {entry.index}" : $"'{entry.member.Name}'");

        errors.Add(Missing(
            "/source",
            "a model must declare where its ions start, and this one declares no \"source\" while "
            + $"these species declare none of their own: {string.Join(", ", without)}",
            "add a \"source\" object with \"position\", \"direction\", and \"accelerationPotential\" to the "
            + "model, or to each of those species"));

        return null;
    }

    /// <summary>
    /// Whether any declared field could put energy into an ion that starts at rest.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Magnitude rather than kind. A uniform field of zero, or a solved geometry
    /// whose every electrode is grounded, is field-free in everything but its type
    /// discriminator - and an ion at rest in one sits there until the flight-time
    /// ceiling expires, which is exactly the outcome the zero-potential check
    /// exists to prevent. Testing the kind alone would narrow that check into
    /// uselessness rather than narrowing it correctly.
    /// </para>
    /// <para>
    /// Also the predicate <see cref="ValidateGeometryConsistency"/> needs for
    /// "something can turn the ion around", so it is written once.
    /// </para>
    /// </remarks>
    internal static bool CanAccelerate(IReadOnlyList<CompiledField>? fields) =>
        fields is not null && fields.Any(CanDoWork);

    private static bool CanDoWork(CompiledField field) =>
        Energized(field) || field.Phases.Any(Energized);

    /// <summary>Whether one compiled state of an element could put energy into an ion.</summary>
    /// <remarks>
    /// Separated from <see cref="CanDoWork"/> so the phases can be asked the same
    /// question. An analytic element energized only by a phase - zero at baseline, a
    /// kilovolt per meter once the instrument switches - is the fifth configuration this
    /// check has had to learn, after the DC, the drive, the 3D arm, and the solved
    /// stages. The pattern is the same every time: a check that asks what an instrument
    /// is doing must ask over every configuration it has, and a new way to hold a
    /// potential is a new configuration.
    /// </remarks>
    private static bool Energized(CompiledField field) => field.Kind switch
    {
        CompiledFieldKind.FieldFree => false,
        CompiledFieldKind.Uniform => field.Field.LengthSquared > 0.0,
        CompiledFieldKind.HalfSpaceUniform => field.PotentialGradientSi != 0.0,

        // B does no work: a magnet turns an ion and never changes its speed, so an ion at
        // rest in one stays at rest. It CAN turn an ion round, which is a different question
        // and is asked separately where the source-faces-away check needs it.
        CompiledFieldKind.UniformMagnetic or CompiledFieldKind.ImportedMagnetic => false,

        // A solve with every electrode at the same potential has no gradient
        // anywhere, and grounded boundaries make that potential zero.
        //
        // Three things have to count, and each was found by a device that the
        // previous version declared incapable of moving an ion:
        //
        //  - the DC, obviously;
        //  - the DRIVE, because a Paul trap and an RF-only mass filter hold zero
        //    volts of DC on every electrode and all of their potential as drive;
        //  - the STAGES, because a pulsed-extraction trap holds everything at zero
        //    until it switches, which is what makes it the archetypal start-at-rest
        //    device in the first place. Reading only the base potentials asks what
        //    the instrument is doing before it has been told to do anything.
        CompiledFieldKind.Solved2D =>
            field.Solve is { } solve
            && (Energized(solve.Electrodes)
                || solve.Stages.Any(stage => Energized(stage.Electrodes))),

        CompiledFieldKind.Solved3D =>
            field.Solve3D is { } volume
            && (Energized3D(volume.Electrodes)
                || volume.Stages.Any(stage => Energized3D(stage.Electrodes))),

        _ => true,
    };

    /// <summary>Whether any of these electrodes can move an ion.</summary>
    /// <remarks>
    /// The <b>edge profile</b> is the sixth configuration, and it arrived exactly as the
    /// remarks on <see cref="Energized(CompiledField)"/> predict one would: it is a new way
    /// to hold a potential. Its volts live in its profile rather than in a scalar, and every
    /// shipped one leaves that scalar null - so a mirror whose boards are the only thing
    /// energized in the whole model was refused as an instrument in which nothing could move
    /// an ion. Asking the profile is the same question, asked where this shape keeps its
    /// answer.
    /// </remarks>
    private static bool Energized(IReadOnlyList<CompiledElectrode> electrodes) =>
        electrodes.Any(e => e.Potential != 0.0 || e.IsDriven || HoldsAProfile(e));

    /// <summary>Whether an edge profile is held anywhere above ground along its edge.</summary>
    private static bool HoldsAProfile(CompiledElectrode electrode) =>
        electrode.Shape == ElectrodeShape.EdgeProfile
        && electrode.Profile.Any(point => point.Potential != 0.0);

    /// <summary>Whether any of these electrodes can move an ion.</summary>
    private static bool Energized3D(IReadOnlyList<CompiledElectrode3D> electrodes) =>
        electrodes.Any(e => e.Potential != 0.0 || e.IsDriven);

    private static SourceValues? ValidateSource(
        SourceDocument? source,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors,
        bool canAccelerate)
    {
        if (source is null)
        {
            errors.Add(Missing("/source", "a model must declare where the ion starts",
                "add a \"source\" object with \"position\", \"direction\", and \"accelerationPotential\""));
            return null;
        }

        if (source.Recorded is { } recorded)
        {
            return ValidateRecordedSource(source, recorded, p, errors);
        }

        var position = TryVector(source.Position, "/source/position", Dimension.LengthDimension, p, errors);
        var direction = TryDirection(source.Direction, "/source/direction", errors, p);
        var potential = TryQuantity(
            source.AccelerationPotential, "/source/accelerationPotential", Dimension.ElectricPotential, p, errors);

        if (source.EnergyFraction <= -1.0 || !double.IsFinite(source.EnergyFraction))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/energyFraction",
                Constraint = "the energy offset must be finite and greater than -1, so the ion has positive energy",
                Observed = new ObservedValue(source.EnergyFraction, "1"),
                Suggestion = "use 0 for nominal energy, or 0.05 for 5 percent high",
            });
            return null;
        }

        if (position is null || direction is null || potential is null)
        {
            return null;
        }

        // Zero is legal when the instrument does the accelerating. A pulsed
        // extraction trap holds its packet at rest and then switches a field on,
        // which is the entire mechanism, and a model that cannot say so cannot
        // describe one. It stays an error when nothing in the model could move
        // the ion, because then it really does sit there.
        if (potential.Value.SiValue == 0.0 && !canAccelerate)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/accelerationPotential",
                Constraint =
                    "the accelerating potential may only be zero when a field can accelerate the ion, "
                    + "and this model declares none that can",
                Observed = new ObservedValue(source.AccelerationPotential!.Value, source.AccelerationPotential.Unit),
                Suggestion =
                    "supply a non-zero potential, for example {\"value\": 4, \"unit\": \"kV\"}, "
                    + "or declare a field that accelerates the ion from rest",
            });
            return null;
        }

        var cloud = ValidateCloud(source.Cloud, p, errors);

        return cloud is null
            ? null
            : new SourceValues(
                position.Value, direction.Value, potential.Value.SiValue, source.EnergyFraction, cloud);
    }

    /// <summary>Reads the ions a source starts from out of the recording it names.</summary>
    /// <remarks>
    /// <para>
    /// The recording says where each ion was, how it was moving and when, so anything else in
    /// the source would say one of those a second time, and is refused rather than ignored.
    /// </para>
    /// <para>
    /// The source fields every other part of the engine reads are filled in from the packet:
    /// its mean position, the direction of its mean velocity and, once the ion is known, the
    /// potential that gives that speed. They are the one ion a flight time is reported for.
    /// </para>
    /// </remarks>
    private static SourceValues? ValidateRecordedSource(
        SourceDocument source,
        RecordedSourceDocument recorded,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        const string At = "/source/recorded";
        var before = errors.Count;

        foreach (var (declared, key) in new[]
        {
            (source.Position is not null, "position"),
            (source.Direction is not null, "direction"),
            (source.AccelerationPotential is not null, "accelerationPotential"),
            (source.EnergyFraction != 0.0, "energyFraction"),
            (source.Cloud is not null, "cloud"),
        })
        {
            if (declared)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"/source/{key}",
                    Constraint = "the ions start as they were recorded, each with its own place, velocity and "
                        + $"time, so \"{key}\" beside \"recorded\" would say one of those twice",
                    Suggestion = key == "position"
                        ? "remove it; \"pivot\" and \"position\" inside \"recorded\" say where the recording is put"
                        : $"remove \"{key}\", or remove \"recorded\" and describe the source",
                });
            }
        }

        if (string.IsNullOrWhiteSpace(recorded.File))
        {
            errors.Add(Missing($"{At}/file", "a recorded source names the table its ions are read from",
                "add \"file\": \"../results/trap.crossings.csv\", relative to this model: the table a run writes "
                + "where its model declares \"record\": { \"planes\": [...] }"));
        }

        if (string.IsNullOrWhiteSpace(recorded.Plane))
        {
            errors.Add(Missing($"{At}/plane", "a recorded source names the recording plane its ions are taken at",
                "add \"plane\": \"exit\", a name from the \"plane\" column of the table"));
        }

        var direction = recorded.Direction switch
        {
            null => 0,
            "alongNormal" => 1,
            "againstNormal" => -1,
            _ => int.MinValue,
        };

        if (direction == int.MinValue)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{At}/direction",
                Constraint = $"ions cross a plane 'alongNormal' or 'againstNormal', and this asks for '{recorded.Direction}'",
                Suggestion = "use one of those, or leave it out for either",
            });
        }

        if (recorded.Crossing is < 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{At}/crossing",
                Constraint = "an ion's crossings of a plane are counted from one",
                Observed = new ObservedValue(recorded.Crossing.Value, "1"),
                Suggestion = "use 1 for the first",
            });
        }

        if (recorded.Population is < 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{At}/population",
                Constraint = "a packet holds at least one ion",
                Observed = new ObservedValue(recorded.Population.Value, "1"),
                Suggestion = "omit it to take the recorded ions as the ions that are there",
            });
        }

        Vec3? Placed(VectorValue? value, string key, Vec3 otherwise)
        {
            if (value is null)
            {
                return otherwise;
            }

            return TryVector(value, $"{At}/{key}", Dimension.LengthDimension, p, errors);
        }

        var pivot = Placed(recorded.Pivot, "pivot", Vec3.Zero);
        var position = Placed(recorded.Position, "position", pivot ?? Vec3.Zero);
        var turn = Turns(recorded.Rotate, At, "a recording", p, errors);
        var zero = recorded.TimeZero is null
            ? null
            : TryQuantity(recorded.TimeZero, $"{At}/timeZero", Dimension.TimeDimension, p, errors);

        if (errors.Count > before || pivot is null || position is null || turn is null)
        {
            return null;
        }

        if (meshDirectory is null && !Path.IsPathRooted(recorded.File))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{At}/file",
                Constraint = "the source names its recording relative to the model's folder, and this model was "
                    + "not read from a file, so there is no folder to look in",
                Suggestion = "load the model from its file, or give the recording as a full path",
            });

            return null;
        }

        var file = Path.GetFullPath(Path.Combine(meshDirectory ?? string.Empty, recorded.File!));

        try
        {
            var ions = RecordedIons.Read(
                File.ReadAllText(file),
                file,
                new RecordedIons.Selection(
                    recorded.Plane!, direction, recorded.Crossing ?? 0, turn.Value, pivot.Value, position.Value,
                    zero?.SiValue));

            return new SourceValues(
                ions.MeanPosition,
                ions.MeanVelocity.Normalized(),
                0.0,
                0.0,
                new IonCloudSettings
                {
                    Ions = ions.Count,
                    Population = recorded.Population,
                    TransverseSpreadM = ions.TransverseSpreadM,
                    LongitudinalSpreadM = ions.LongitudinalSpreadM,
                    EnergyFractionSpread = ions.EnergyFractionSpread,
                    Recorded = ions,
                });
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = $"{At}/file",
                Constraint = $"the source reads its ions from {file}, which could not be read: {failure.Message}",
                Suggestion = "run the model that records them first; the path is relative to this model's own "
                    + "folder and not to the working directory",
            });
        }
        catch (EinzelException refused)
        {
            errors.AddRange(refused.Errors);
        }

        return null;
    }

    /// <summary>Several turns about the coordinate axes, in the order written, as one rotation.</summary>
    /// <returns>The rotation, none of them being no rotation at all; null where one is in error.</returns>
    private static Geometry.Rotation3? Turns(
        IReadOnlyList<TurnDocument>? turns,
        string path,
        string what,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var turn = Geometry.Rotation3.Identity;

        for (var n = 0; n < (turns?.Count ?? 0); n++)
        {
            var step = turns![n];

            var about = step.About switch
            {
                "x" => 0,
                "y" => 1,
                "z" => 2,
                _ => -1,
            };

            if (about < 0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/rotate/{n}/about",
                    Constraint = $"{what} is turned about a coordinate axis: 'x', 'y' or 'z'",
                    Observed = new ObservedValue(0.0, step.About ?? "(none)"),
                    Suggestion = "give \"about\": \"x\", \"y\" or \"z\"; a turn about any other line is two or three of these in a row",
                });
                return null;
            }

            var halfTurns = TryQuantity(step.HalfTurns, $"{path}/rotate/{n}/halfTurns", Dimension.Dimensionless, p, errors);

            if (halfTurns is null)
            {
                return null;
            }

            turn = turn.Then(Geometry.Rotation3.About(about, halfTurns.Value.SiValue));
        }

        return turn;
    }

    /// <summary>
    /// Whether the ion a model flies is the ion its recording is of: the recording gives a
    /// speed and an energy, which between them are a mass.
    /// </summary>
    /// <remarks>
    /// A recording of one ion flown as another keeps every speed and gets every energy wrong,
    /// and nothing about the run would look out of place. To a part in ten thousand, which
    /// tells one isotope from the next and forgives a table written to six figures.
    /// </remarks>
    private static void ValidateRecordedIon(CompiledModel model, List<EinzelError> errors)
    {
        if (model.Cloud.Recorded is not { } recorded)
        {
            return;
        }

        var charge = (int)Math.Round(model.ChargeSi / Quantity.From(1.0, "e").SiValue);

        if (recorded.ChargeNumber is { } stated && stated != charge)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/recorded/file",
                Constraint = $"the ions recorded in {recorded.File} carry a charge of {stated}, and this model's ion {charge}",
                Observed = new ObservedValue(stated, "e"),
                Suggestion = "declare the ion that was recorded: its mass-to-charge and its charge number",
            });

            return;
        }

        if (recorded.MassSi is { } mass && Math.Abs((mass / model.MassSi) - 1.0) > 1e-4)
        {
            var dalton = Quantity.From(1.0, "Da").SiValue;

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/recorded/file",
                Constraint = string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"the ions recorded in {recorded.File} have the speeds and energies of a mass of "
                    + $"{mass / dalton:G7} Da, and this model's ion is {model.MassSi / dalton:G7} Da"),
                Observed = new ObservedValue(mass / dalton, "Da"),
                Suggestion = "declare the ion that was recorded: its mass-to-charge and its charge number",
            });
        }
    }

    /// <summary>
    /// Reads the source cloud, or returns the single-ion default when none is
    /// declared.
    /// </summary>
    /// <remarks>
    /// Every spread is optional and every default is zero, so a model that says
    /// nothing about a cloud launches exactly what it launched before. That is not
    /// only backward compatibility: a spread that appeared by default would change
    /// every existing result silently, and a resolving power quietly getting worse
    /// is indistinguishable from a bug.
    /// </remarks>
    private static IonCloudSettings? ValidateCloud(
        CloudDocument? cloud, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (cloud is null)
        {
            return new IonCloudSettings();
        }

        if (cloud.Ions < 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud/ions",
                Constraint = "a cloud launches at least one ion",
                Observed = new ObservedValue(cloud.Ions, "1"),
                Suggestion = "ACC-5 wants a transmission interval within one percent at 95%, which needs of "
                    + "order a thousand ions; fewer gives an honest error bar too wide to design against",
            });

            return null;
        }

        if (cloud.EnergyFractionSpread < 0.0 || !double.IsFinite(cloud.EnergyFractionSpread))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud/energyFractionSpread",
                Constraint = "an energy spread is a non-negative fraction of the nominal energy",
                Observed = new ObservedValue(cloud.EnergyFractionSpread, "1"),
                Suggestion = "use 0.01 for one percent, or omit it for a monoenergetic cloud",
            });

            return null;
        }

        var temperature = Optional(
            cloud.Temperature, "/source/cloud/temperature", Dimension.TemperatureDimension, p, errors);

        var transverse = Optional(
            cloud.TransverseSpread, "/source/cloud/transverseSpread", Dimension.LengthDimension, p, errors);

        var longitudinal = Optional(
            cloud.LongitudinalSpread, "/source/cloud/longitudinalSpread", Dimension.LengthDimension, p, errors);

        // Ions per second: a count over a time, so a frequency's dimension, and the unit says
        // which - "1/s", "kHz". A beam current would be a second way to say the same thing and
        // would need the charge state to mean it.
        var rate = Optional(
            cloud.Rate, "/source/cloud/rate", Dimension.Dimensionless / Dimension.TimeDimension, p, errors);

        // Dimensionless, because that is what an angle is in SI - `deg` and `mrad` are
        // conversions to radians, not a separate dimension. So the unit is required and
        // is the whole of the meaning: 20 and 20 deg differ by a factor of 57.
        var divergence = Optional(
            cloud.Divergence, "/source/cloud/divergence", Dimension.Dimensionless, p, errors);

        var birth = Optional(
            cloud.BirthWindow, "/source/cloud/birthWindow", Dimension.TimeDimension, p, errors);

        if (temperature is null || transverse is null || longitudinal is null || divergence is null || rate is null
            || birth is null)
        {
            return null;
        }

        // A half-angle, so a right angle is already a hemisphere and anything at or past
        // it is not a beam. Refused rather than clamped: a document asking for 120 degrees
        // of divergence has confused a half-angle for a full one, and silently halving it
        // would answer a question nobody asked.
        if (divergence.Value >= Math.PI / 2.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud/divergence",
                Constraint = "divergence is the half-angle of the cone the beam fills, so it "
                    + "must be under 90 degrees",
                Observed = new ObservedValue(divergence.Value * 180.0 / Math.PI, "deg"),
                Suggestion = "halve it if you meant the full opening angle",
            });

            return null;
        }

        foreach (var (value, path) in new[]
        {
            (temperature.Value, "/source/cloud/temperature"),
            (transverse.Value, "/source/cloud/transverseSpread"),
            (longitudinal.Value, "/source/cloud/longitudinalSpread"),
            (rate.Value, "/source/cloud/rate"),
            (divergence.Value, "/source/cloud/divergence"),
            (birth.Value, "/source/cloud/birthWindow"),
        })
        {
            if (value < 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = path,
                    Constraint = "a spread cannot be negative",
                    Observed = new ObservedValue(value, "SI"),
                    Suggestion = "omit it for zero",
                });

                return null;
            }
        }

        if (cloud.Population is { } declared && declared < 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud/population",
                Constraint = "a packet holds at least one ion",
                Observed = new ObservedValue(declared, "1"),
                Suggestion = "omit it to model the ions you launch as the ions that are there, or set 1 to "
                    + "sample an intrinsic source property one ion at a time",
            });

            return null;
        }

        return new IonCloudSettings
        {
            Ions = cloud.Ions,
            Population = cloud.Population,
            Seed = cloud.Seed,
            TemperatureK = temperature.Value,
            TransverseSpreadM = transverse.Value,
            LongitudinalSpreadM = longitudinal.Value,
            RateIonsPerSecond = rate.Value,
            BirthWindowSeconds = birth.Value,
            EnergyFractionSpread = cloud.EnergyFractionSpread,
            DivergenceRadians = divergence.Value,
        };
    }

    /// <summary>A quantity that may be absent, reading as zero when it is.</summary>
    private static double? Optional(
        QuantityValue? value,
        string path,
        Dimension expected,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (value is null)
        {
            return 0.0;
        }

        var quantity = TryQuantity(value, path, expected, p, errors);
        return quantity?.SiValue;
    }

    private static List<CompiledField> ValidateFields(
        IReadOnlyList<FieldDocument>? fields,
        IReadOnlyDictionary<string, Quantity> p,
        IReadOnlyList<PhaseSurface> timeline,
        List<EinzelError> errors)
    {
        if (fields is null || fields.Count == 0)
        {
            errors.Add(Missing("/fields", "a model must declare at least one field element",
                "add [{\"type\": \"fieldFree\"}] for a drift-only model"));
            return [];
        }

        var compiled = new List<CompiledField>(fields.Count);

        for (var i = 0; i < fields.Count; i++)
        {
            var element = CompileField(fields[i], $"/fields/{i}", p, timeline, errors);

            if (element is not null)
            {
                compiled.Add(element);
            }
        }

        return compiled;
    }

    /// <summary>
    /// A sequence belongs to the instrument, so only one element may declare one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A stage sets a model parameter, but only its own element is recompiled
    /// against it.</b> That is the defect this refuses. Two electrodes whose potentials
    /// are the *same expression* over the same parameter end up holding different
    /// voltages when one of them is in a staged element and the other is not - measured
    /// at 900 V against 300 V, on a model that validated cleanly with no diagnostic
    /// anywhere.
    /// </para>
    /// <para>
    /// The stage design's own rationale is the claim that fails: setting a parameter
    /// "moves everything that depends on it at once, including the derived parameters".
    /// It moves everything in one element.
    /// </para>
    /// <para>
    /// Refused rather than patched, because the two coherent readings need work this
    /// does not do. Either the timeline is the instrument's and every element recompiles
    /// against each stage - which is what the rationale describes and what SEQ-1's
    /// transport mode per phase requires, since a mode is a property of the run and not
    /// of one electrode assembly - or a stage is scoped to its element, which is a
    /// different feature and not the one documented. Making the incoherent case
    /// inexpressible is the honest state until that is settled.
    /// </para>
    /// <para>
    /// No shipped model or template has more than one field element, so this refuses
    /// nothing that exists. It is a latent defect being closed rather than a live one.
    /// </para>
    /// </remarks>
    private static void Sequenced(IReadOnlyList<FieldDocument> fields, List<EinzelError> errors)
    {
        var staged = new List<int>();

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Solve?.Stages is { Count: > 0 }
                || fields[i].Solve3d?.Stages is { Count: > 0 })
            {
                staged.Add(i);
            }
        }

        if (staged.Count == 0)
        {
            return;
        }

        if (staged.Count > 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = StagePath(fields[staged[1]], staged[1]),
                Constraint = "more than one element declares a sequence, and an instrument "
                    + $"has one timeline: elements {string.Join(", ", staged)} each declare "
                    + "stages",
                Suggestion = "declare the sequence on one element. Two timelines over the "
                    + "same parameters would each switch at their own instants, and the "
                    + "document would say two things about what the instrument is doing",
            });

            return;
        }

        if (fields.Count > 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"/fields/{staged[0]}/solve/stages",
                Constraint = $"element {staged[0]} declares a sequence and the model has "
                    + $"{fields.Count} field elements, of which only the sequenced one is "
                    + "recomputed at each stage",
                Suggestion = "a stage sets a model parameter, so an electrode in another "
                    + "element written over that same parameter would keep its baseline "
                    + "value while this element followed the stage - two electrodes with "
                    + "identical expressions holding different voltages, with nothing to "
                    + "say so. Put the sequenced geometry in one element, or drop the "
                    + "sequence",
            });
        }
    }

    /// <summary>
    /// Refuses every transport path that cannot honor a declared magnetic field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only trajectory integration applies v x B</b> - the single-ion integrator, and the
    /// packet integrator space charge (<c>direct</c> and <c>pic</c>) runs on, which evaluates
    /// its stages through the same derivative. The drift-diffusion solve, and therefore a
    /// sequence phase in the diffusive mode and the mode comparison, evaluate an electric field
    /// and nothing else. Handed a magnet, each would answer - an ion that should have turned
    /// through a sector would fly straight, a density would drift as though B were zero - and
    /// nothing in the result would say the magnet had been skipped. That is the "capability
    /// wired into N-1 of N paths" defect, so each is refused here by name, at the element
    /// that declares the magnet, before anything is built.
    /// </para>
    /// <para>
    /// Asked over every mode the run uses rather than the model's own, for the reason the
    /// diffusive requirements already are: a trajectory model with one diffusive phase uses
    /// the diffusive path for that phase.
    /// </para>
    /// <para>
    /// <b>Indexed by the document, not by the compiled list.</b> An element that failed to
    /// compile is dropped from the compiled list, so a typo in <c>fields[0]</c> would move the
    /// magnet at <c>fields[1]</c> to index 0 there and the refusal would point at the wrong
    /// element (AGT-3: the path is the document's). <c>REGIME_INVALID</c>, with its own exit
    /// code, because the document is well formed: it asks a transport mode for something
    /// outside what that mode can describe, as a driven geometry in the diffusive mode does.
    /// </para>
    /// </remarks>
    private static void ValidateMagneticTransport(
        IReadOnlyList<FieldDocument>? fields,
        HashSet<string> modes,
        List<EinzelError> errors)
    {
        if (fields is null)
        {
            return;
        }

        for (var index = 0; index < fields.Count; index++)
        {
            if (fields[index].Type is not ("uniformMagnetic" or "importedMagnetic"))
            {
                continue;
            }

            var path = $"/fields/{index}";

            if (modes.Contains("diffusion"))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.RegimeInvalid,
                    Path = path,
                    Constraint = "a magnetic field is applied only by trajectory integration "
                        + "(single ions and space-charge packets), and this run uses the diffusive mode (as its transport "
                        + "mode or in a sequence phase), whose drift-diffusion solve evaluates "
                        + "the electric field alone",
                    Observed = new ObservedValue(0.0, "diffusion"),
                    Suggestion = "fly the model with \"mode\": \"trajectory\" in every phase, or "
                        + "remove the magnetic element; a magnetized drift-diffusion "
                        + "(anisotropic mobility) is not built",
                });
            }
        }
    }

    /// <summary>Resolves the parameter surface as it stands during one stage.</summary>
    /// <param name="set">The values the stage holds, with units.</param>
    /// <param name="into">Where to report a value that does not resolve.</param>
    /// <returns>The surface, or null when the stage could not be resolved.</returns>
    internal delegate IReadOnlyDictionary<string, Quantity>? StageResolver(
        IReadOnlyDictionary<string, Quantity> set, List<EinzelError> into);

    /// <summary>One element, and its per-phase states where the timeline reaches it.</summary>
    /// <remarks>
    /// <para>
    /// <b>The analytic kinds have nowhere to put a phase, so they get compiled copies.</b>
    /// A solved geometry carries its phases inside its own <c>Stages</c>, because there a
    /// phase re-weights channels that are already solved and the geometry is untouched. An
    /// analytic element has no channels - a phase simply gives it different numbers - so
    /// the whole element is compiled once per phase.
    /// </para>
    /// <para>
    /// This is the half the first lift missed. Threading the timeline to the solved branch
    /// alone left a model whose sequence set a parameter used by a <c>halfSpaceUniform</c>
    /// cap potential with the solved elements following and the analytic one frozen at
    /// baseline - the same silent wrong answer, in the elements nobody thought of because
    /// they have no stages of their own.
    /// </para>
    /// <para>
    /// <b>Identical phases produce no states</b>, which is a distinction rather than an
    /// optimization: an element whose expressions do not depend on any parameter the
    /// timeline sets really is static, and wrapping it would hand the assembly switch
    /// instants to land on and make a static element answer a time-varying interface for
    /// nothing.
    /// </para>
    /// </remarks>
    private static CompiledField? CompileField(
        FieldDocument field,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        IReadOnlyList<PhaseSurface> timeline,
        List<EinzelError> errors)
    {
        // Before the element itself, so that "a solved element may not declare a region"
        // is reported even when the solve is also wrong. Hiding one mistake behind another
        // makes a document take two rounds to fix and gives no reason for the second.
        //
        // Compiled once off the base surface and deliberately not re-derived per phase: a
        // region is geometry, and the sequencer already refuses to let a stage move
        // geometry. Moving one would change which element is silent where, which is a
        // different instrument rather than a different setting of one.
        if (field.Type == "importedMagnetic" && field.Region is not null)
        {
            // The file's own box is where the samples are, and B is zero outside it. A second
            // box would be two statements of one extent, and where they differed the element
            // would be silent inside its own data or asked for a field it has no samples of.
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/region",
                Constraint = "an importedMagnetic element is bounded by the box its file's samples "
                    + "cover, and may not declare a region as well",
                Suggestion = "remove region; to use part of a map, export that part, and to move "
                    + "the map give \"offset\"",
            });

            return null;
        }

        var region = CompileRegion(field, path, p, errors);

        // An axis means one thing on one element kind. On any other it would be a
        // declared property that nothing reads, which is the shape of `transverseWidth`
        // being accepted in place of `transverseSpread` and running a point source.
        if (field.Axis is not null && field.Type != "idealQuadrupoleRf")
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/axis",
                Constraint = $"only an idealQuadrupoleRf element has an axis; a {field.Type} "
                    + "element is oriented by its own coordinates or its normal",
                Observed = new ObservedValue(0.0, field.Axis),
                Suggestion = "remove axis, or make the element an idealQuadrupoleRf",
            });

            return null;
        }

        // The same rule for every other property that belongs to one kind of element: a
        // Wien filter written as one element {"type": "uniform", "field": ..., "fluxDensity": ...}
        // validated and flew with no magnet, because only the uniformMagnetic case reads
        // fluxDensity. Refused where it is declared, naming the kind that would read it.
        if (MisplacedProperty(field, path, errors))
        {
            return null;
        }

        var baseline = CompileOnce(field, path, p, timeline, errors);

        if (baseline is null)
        {
            return null;
        }

        if (region is not null)
        {
            // A hard edge only. A ramped B has a curl across the ramp that no magnet in
            // vacuum can make, so a fringe here would be a field nobody can build presented
            // as a refinement of one that can.
            if (baseline.Kind == CompiledFieldKind.UniformMagnetic && region.FringeSi > 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/region/fringe",
                    Constraint = "a magnetic region is a hard edge (the sharp cut-off of "
                        + "first-order beam optics): a B scaled by a linear ramp is not curl-free "
                        + "across the ramp, so it is not a field a magnet in vacuum can make",
                    Observed = new ObservedValue(region.FringeSi, "m"),
                    Suggestion = "remove fringe from this region; the field integral of a hard "
                        + "edge placed at the effective field boundary is the first-order answer",
                });

                return null;
            }

            baseline = baseline with { Region = region };
        }

        // A stage may change what an element holds, not where it is - the rule the solved stages
        // already keep for an electrode. A region is compiled once, off the base surface, and an
        // analytic element's discontinuity members are read off its first state, so a phase moving
        // either would leave the field's surfaces where they were while its values moved: a run
        // landing on a plane that is no longer there and straddling the one that is. Asked of each
        // phase's own compile in the loop below; an element with no phases of its own has only its
        // region to move, and that is asked here.
        if (timeline.Count == 0)
        {
            return baseline;
        }

        if (!NeedsPhases(field.Type))
        {
            foreach (var phase in timeline)
            {
                if (Moved(field, path, region, baseline, phase, phase.Surface, null, errors)
                    || Moved(field, path, region, baseline, phase, phase.EndSurface, null, errors))
                {
                    return null;
                }
            }

            return baseline;
        }

        var phases = new List<CompiledField>(timeline.Count);
        var boundaries = new List<double>(timeline.Count);
        var elapsed = 0.0;
        var moved = false;

        // Set where a phase settles the element at its baseline - a compile that failed, or a ramp
        // refused - after which the remaining phases are still asked whether they move it, as they
        // were when that was a pass of its own before this loop.
        var settled = false;

        foreach (var phase in timeline)
        {
            // Errors are swallowed here on purpose: the baseline compile above already
            // reported anything wrong with this element against the same document, and
            // reporting it once per phase as well would turn one mistake into a wall.
            var ignored = new List<EinzelError>();
            var state = CompileOnce(field, path, phase.Surface, timeline, ignored);
            var endState = phase.EndSurface is null ? null : CompileOnce(field, path, phase.EndSurface, timeline, ignored);

            if (Moved(field, path, region, baseline, phase, phase.Surface, state, errors)
                || Moved(field, path, region, baseline, phase, phase.EndSurface, endState, errors))
            {
                return null;
            }

            if (settled)
            {
                continue;
            }

            if (state is null)
            {
                settled = true;
                continue;
            }

            // An analytic element is compiled once per phase and switched; there is no
            // weight to interpolate. A ramp whose parameter reaches one would leave the
            // element frozen at its start value while the solved elements ramp, which is
            // the silent half-instrument the model-level timeline was built to prevent.
            if (phase.EndSurface is not null)
            {
                if (endState is not null && !Same(state, endState))
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{phase.Path}/ramp",
                        Constraint = $"stage '{phase.Name}' ramps a parameter that the analytic element at {path} depends on, and a ramp is supported on solved geometries only",
                        Suggestion = "switch the analytic element in more phases, or describe it as a solved geometry",
                    });
                    settled = true;
                    continue;
                }
            }

            elapsed += phase.DurationSeconds;
            boundaries.Add(elapsed);
            phases.Add(state);
            moved |= !Same(baseline, state);
        }

        if (settled)
        {
            return baseline;
        }

        // A magnet a phase switches is refused rather than followed. The integrator's
        // cyclotron cap and the analytic-drift bound read one static magnetic field, and
        // switching one would need a time-varying B interface this build does not have -
        // so following it would mean freezing it, which is the silent half-instrument the
        // model-level timeline exists to prevent.
        if (moved && baseline.IsMagnetic)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = baseline.Kind == CompiledFieldKind.ImportedMagnetic ? $"{path}/offset" : $"{path}/fluxDensity",
                Constraint = "a sequence phase changes this magnetic field, and a magnetic field "
                    + "is static in this build: there is no time-varying B",
                Suggestion = "keep the parameters the flux density or the offset is written over out "
                    + "of every phase, or write them with literal values",
            });

            return null;
        }

        return moved
            ? baseline with { Phases = phases, PhaseBoundariesSeconds = boundaries }
            : baseline;
    }

    /// <summary>
    /// Whether one of a phase's surfaces moves an element's geometry - its region's bounds or
    /// fringe, or a half-space's plane - reported naming the element and the phase.
    /// </summary>
    /// <param name="field">The element as declared.</param>
    /// <param name="path">Its JSON Pointer.</param>
    /// <param name="region">Its region off the base surface, or null.</param>
    /// <param name="baseline">It compiled off the base surface.</param>
    /// <param name="phase">The phase.</param>
    /// <param name="surface">The phase's start or end surface, or null where it has none.</param>
    /// <param name="state">
    /// The element compiled off <paramref name="surface"/> by the caller's per-phase loop, or null:
    /// passed in so the element is compiled once per surface, not again here.
    /// </param>
    /// <param name="errors">Where a refusal goes.</param>
    /// <returns>True when the surface moves it.</returns>
    private static bool Moved(
        FieldDocument field,
        string path,
        FieldRegion? region,
        CompiledField baseline,
        PhaseSurface phase,
        IReadOnlyDictionary<string, Quantity>? surface,
        CompiledField? state,
        List<EinzelError> errors)
    {
        if (surface is null)
        {
            return false;
        }

        // Swallowed as the per-phase compile's are: the base compile reported anything wrong with
        // the element itself.
        var ignored = new List<EinzelError>();
        string? what = null;

        if (region is not null && CompileRegion(field, path, surface, ignored) is { } moved && moved != region)
        {
            what = "its region";
        }
        else if (baseline.Kind == CompiledFieldKind.HalfSpaceUniform
            && state is not null
            && (state.PlanePoint != baseline.PlanePoint || state.InwardNormal != baseline.InwardNormal))
        {
            what = "its plane";
        }

        if (what is null)
        {
            return false;
        }

        errors.Add(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = phase.Path,
            Constraint = $"stage '{phase.Name}' sets a parameter that moves {what} - the element at {path} - "
                + "and a stage may change what an element holds, not where it is",
            Suggestion = "keep the parameters the element's region and position are written over out of every "
                + "stage, or declare one element per position and switch which holds a field",
        });

        return true;
    }

    /// <summary>The box outside which an element is silent, if it declares one.</summary>
    /// <remarks>
    /// <para>
    /// Refused on a solved element rather than ignored. A solve is already bounded by its
    /// own domain, so a region would be a second statement about the same extent, and a
    /// document that says a thing twice can say it two ways.
    /// </para>
    /// <para>
    /// All six bounds are required rather than defaulted to infinity on the missing axes.
    /// A half-open region is a legitimate thing to want, but "the axes I left out" is not
    /// how anyone reads a partly-filled box, and the failure would be silent.
    /// </para>
    /// </remarks>
    private static FieldRegion? CompileRegion(
        FieldDocument field,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (field.Region is not { } region)
        {
            return null;
        }

        if (field.Type is "solved2d" or "solved3d")
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/region",
                Constraint = $"a {field.Type} element is already bounded by its own solve "
                    + "domain, so it may not also declare a region",
                Suggestion = "remove the region, or move the solve domain if the extent is "
                    + "what you meant to change",
            });

            return null;
        }

        var bounds = new[]
        {
            (region.MinX, "minX"), (region.MaxX, "maxX"),
            (region.MinY, "minY"), (region.MaxY, "maxY"),
            (region.MinZ, "minZ"), (region.MaxZ, "maxZ"),
        };

        var si = new double[6];

        for (var k = 0; k < 6; k++)
        {
            var value = TryQuantity(
                bounds[k].Item1, $"{path}/region/{bounds[k].Item2}",
                Dimension.LengthDimension, p, errors);

            if (value is null)
            {
                return null;
            }

            si[k] = value.Value.In("m");
        }

        for (var axis = 0; axis < 3; axis++)
        {
            if (si[(2 * axis) + 1] > si[2 * axis])
            {
                continue;
            }

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/region/{bounds[(2 * axis) + 1].Item2}",
                Constraint = $"a region's upper bound must exceed its lower one, but "
                    + $"{bounds[(2 * axis) + 1].Item2} is {si[(2 * axis) + 1]:G6} m against "
                    + $"{bounds[2 * axis].Item2} at {si[2 * axis]:G6} m",
                Observed = new ObservedValue(si[(2 * axis) + 1], "m"),
                Suggestion = "a region with no extent silences the element everywhere, "
                    + "which is what removing the element does more clearly",
            });

            return null;
        }

        var fringe = 0.0;

        if (region.Fringe is not null)
        {
            var value = TryQuantity(region.Fringe, $"{path}/region/fringe", Dimension.LengthDimension, p, errors);

            if (value is null)
            {
                return null;
            }

            fringe = value.Value.In("m");
            var smallest = Math.Min(si[1] - si[0], Math.Min(si[3] - si[2], si[5] - si[4]));

            if (fringe < 0.0 || fringe > 0.5 * smallest)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/region/fringe",
                    Constraint = $"a region's fringe must lie between zero and half its smallest extent, "
                        + $"{0.5 * smallest:G6} m here, or the element never reaches full strength anywhere",
                    Observed = new ObservedValue(fringe, "m"),
                    Suggestion = "a fringe of about a bore radius stands in for a real electrode's "
                        + "field decaying at its end; omit it for a hard edge",
                });

                return null;
            }
        }

        return new FieldRegion(si[0], si[1], si[2], si[3], si[4], si[5], fringe);
    }

    /// <summary>Whether a kind needs whole compiled copies to follow a phase.</summary>
    /// <remarks>
    /// The solved kinds do not: their phases live in their own <c>Stages</c>, already
    /// compiled against the same timeline, and compiling the geometry again per phase
    /// would solve every field twice over.
    /// </remarks>
    private static bool NeedsPhases(string? type) =>
        type is "uniform" or "halfSpaceUniform" or "idealQuadrupoleRf"
            or "quadroLogarithmic" or "uniformMagnetic" or "importedMagnetic";

    /// <summary>
    /// Refuses a property declared on an element kind that does not read it.
    /// </summary>
    /// <returns>Whether any was found.</returns>
    /// <remarks>
    /// Only for a recognized type: an unrecognized one is refused by name elsewhere, and
    /// listing every property it carries as misplaced would bury that one error.
    /// </remarks>
    private static bool MisplacedProperty(FieldDocument field, string path, List<EinzelError> errors)
    {
        if (field.Type is not ("fieldFree" or "uniform" or "uniformMagnetic" or "importedMagnetic" or "halfSpaceUniform"
            or "idealQuadrupoleRf" or "quadroLogarithmic" or "solved2d" or "solved3d"))
        {
            return false;
        }

        (string Name, object? Value, string Owner)[] properties =
        [
            ("field", field.Field, "uniform"),
            ("fluxDensity", field.FluxDensity, "uniformMagnetic"),
            ("file", field.File, "importedMagnetic"),
            ("fileUnit", field.FileUnit, "importedMagnetic"),
            ("array", field.Array, "importedMagnetic"),
            ("offset", field.Offset, "importedMagnetic"),
            ("planePoint", field.PlanePoint, "halfSpaceUniform"),
            ("inwardNormal", field.InwardNormal, "halfSpaceUniform"),
            ("capPotential", field.CapPotential, "halfSpaceUniform"),
            ("turningDepth", field.TurningDepth, "halfSpaceUniform"),
            ("directPotential", field.DirectPotential, "idealQuadrupoleRf"),
            ("driveAmplitude", field.DriveAmplitude, "idealQuadrupoleRf"),
            ("driveFrequency", field.DriveFrequency, "idealQuadrupoleRf"),
            ("inscribedRadius", field.InscribedRadius, "idealQuadrupoleRf"),
            ("curvature", field.Curvature, "quadroLogarithmic"),
            ("characteristicRadius", field.CharacteristicRadius, "quadroLogarithmic"),
            ("center", field.Center, "quadroLogarithmic"),
            ("solve", field.Solve, "solved2d"),
            ("solve3d", field.Solve3d, "solved3d"),
        ];

        var found = false;

        foreach (var (name, value, owner) in properties)
        {
            if (value is null || field.Type == owner)
            {
                continue;
            }

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/{name}",
                Constraint = $"{name} belongs to {Article(owner)} {owner} element and {Article(field.Type!)} {field.Type} element does "
                    + "not read it, so it would be accepted and ignored",
                Observed = new ObservedValue(0.0, name),
                Suggestion = owner == "uniformMagnetic"
                    ? "declare the magnet as an element of its own, {\"type\": \"uniformMagnetic\", "
                        + "\"fluxDensity\": ...}, beside this one; elements superpose"
                    : $"remove {name}, or make the element {Article(owner)} {owner}",
            });

            found = true;
        }

        return found;
    }

    // "an importedMagnetic element"; every other kind keeps the article its messages have had.
    private static string Article(string kind) => kind == "importedMagnetic" ? "an" : "a";

    /// <summary>
    /// How many times this thread has compiled an analytic element: a test's way to see that a
    /// timeline compiles each element once per phase surface, not again to ask whether it moved.
    /// </summary>
    [ThreadStatic]
    internal static int AnalyticCompiles;

    /// <summary>Whether two compilations of one analytic element hold the same numbers.</summary>
    private static bool Same(CompiledField a, CompiledField b) =>
        a.Kind == b.Kind
        && a.Field == b.Field
        && a.FluxDensity == b.FluxDensity
        && ReferenceEquals(a.ImportedFlux, b.ImportedFlux)
        && a.ImportedOffset == b.ImportedOffset
        && a.PlanePoint == b.PlanePoint
        && a.InwardNormal == b.InwardNormal
        && a.PotentialGradientSi.Equals(b.PotentialGradientSi)
        && a.TurningDepthSi.Equals(b.TurningDepthSi)
        && a.DirectPotentialSi.Equals(b.DirectPotentialSi)
        && a.DriveAmplitudeSi.Equals(b.DriveAmplitudeSi)
        && a.DriveFrequencySi.Equals(b.DriveFrequencySi)
        && a.InscribedRadiusSi.Equals(b.InscribedRadiusSi)
        && a.Axis == b.Axis
        && a.CurvatureSi.Equals(b.CurvatureSi)
        && a.CharacteristicRadiusSi.Equals(b.CharacteristicRadiusSi)
        && a.Center == b.Center;

    /// <summary>The samples last read from each file at each scale, with the hash of the bytes they were read from.</summary>
    /// <remarks>
    /// As <see cref="Meshes"/>: a study compiles its model once an evaluation and a sequenced
    /// model once a phase, and a field map of a million nodes should be parsed once. The file
    /// is read and hashed every time and parsed again only when its bytes differ, so an edited
    /// file is never answered from here. One entry a file, array and unit.
    /// </remarks>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string File, string Array, double Scale), ImportedFluxDensity> FluxMaps = new();

    /// <summary>Reads the file an imported magnetic element names and compiles the element.</summary>
    /// <remarks>
    /// <para>
    /// <b>Read here, where the model is compiled</b>, as a mesh electrode's surface is, so the
    /// compiled model holds the samples and no consumer can build its field without them. A
    /// model that was not read from a file and names its map by a relative path has no folder
    /// to look in and is refused: it is never compiled with the magnet left out.
    /// </para>
    /// <para>
    /// <b>The unit is required</b>, for the reason a pressure field's is: a VTK file carries
    /// none, and gauss read as tesla is a field ten thousand times too strong that still
    /// looks like a field.
    /// </para>
    /// </remarks>
    private static CompiledField? CompileImportedMagnetic(
        FieldDocument field,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (string.IsNullOrWhiteSpace(field.File))
        {
            errors.Add(Missing(
                $"{path}/file",
                "an importedMagnetic element names the file its flux density is read from",
                "add \"file\": \"magnet.vti\" and \"fileUnit\": \"T\", the file relative to this model. "
                + "VTK ImageData with a three-component array and ASCII data, which is what ParaView "
                + "saves with the Ascii box ticked"));

            return null;
        }

        if (string.IsNullOrWhiteSpace(field.FileUnit))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.UnitsRequired,
                Path = $"{path}/fileUnit",
                Constraint = "an importedMagnetic element states what the numbers in its file are in: "
                    + "a VTK file carries no unit",
                Suggestion = "add \"fileUnit\": \"T\", or \"mT\", \"uT\", \"G\" or \"kG\". A map in gauss read "
                    + "as tesla is ten thousand times too strong and still looks like a field",
            });

            return null;
        }

        if (!UnitRegistry.TryResolve(field.FileUnit!, out var unit) || unit is null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.UnitsUnknown,
                Path = $"{path}/fileUnit",
                Constraint = $"'{field.FileUnit}' is not a unit this engine knows",
                Suggestion = "use 'T', 'mT', 'uT', 'G' or 'kG'",
            });

            return null;
        }

        if (unit.Dimension != Dimension.MagneticFluxDensity)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.UnitsIncompatible,
                Path = $"{path}/fileUnit",
                Constraint = $"'{field.FileUnit}' is not a magnetic flux density",
                Suggestion = "use 'T', 'mT', 'uT', 'G' or 'kG'",
            });

            return null;
        }

        var offset = Vec3.Zero;

        if (field.Offset is not null)
        {
            var moved = TryVector(field.Offset, $"{path}/offset", Dimension.LengthDimension, p, errors);

            if (moved is null)
            {
                return null;
            }

            offset = moved.Value;

            if (!double.IsFinite(offset.X) || !double.IsFinite(offset.Y) || !double.IsFinite(offset.Z))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/offset",
                    Constraint = "every component of an offset must be finite",
                    Suggestion = "check the expressions for a division by a parameter set to zero",
                });

                return null;
            }
        }

        if (meshDirectory is null && !Path.IsPathRooted(field.File))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/file",
                Constraint =
                    "the element names its file relative to the model's folder, and this model was not read "
                    + "from a file, so there is no folder to look in; it is not compiled with the magnet left out",
                Suggestion = "load the model from its file, or give the file as a full path",
            });

            return null;
        }

        var file = Path.GetFullPath(Path.Combine(meshDirectory ?? string.Empty, field.File!));
        var scale = unit.SiFactor;
        ImportedFluxDensity flux;

        try
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("there is no such file");
            }

            var bytes = File.ReadAllBytes(file);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            var key = (file, field.Array ?? string.Empty, scale);

            if (FluxMaps.TryGetValue(key, out var held) && held.ContentHash == hash)
            {
                flux = held;
            }
            else
            {
                var read = ReadFluxMap(System.Text.Encoding.UTF8.GetString(bytes), file, hash, field.Array, scale, path, errors);

                if (read is null)
                {
                    return null;
                }

                // Whichever thread parsed these bytes first is kept, so two compilations of one
                // file hold one object and "did a phase change this element" can ask by reference.
                flux = FluxMaps.AddOrUpdate(key, read, (_, old) => old.ContentHash == hash ? old : read);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = $"{path}/file",
                Constraint = $"the element reads its flux density from {file}, which could not be read: {failure.Message}",
                Suggestion = "check the path, which is relative to the model's own folder and not to the "
                    + "working directory, and that the file can be read",
            });

            return null;
        }
        catch (EinzelException refused)
        {
            // The reader's own refusals - not ImageData, a binary or appended payload, a
            // missing array, a payload that disagrees with its extent - located at this
            // element's file, and saying which file.
            foreach (var error in refused.Errors)
            {
                errors.Add(error with { Constraint = $"{file}: {error.Constraint}" });
            }

            return null;
        }

        return new CompiledField
        {
            Kind = CompiledFieldKind.ImportedMagnetic,
            ImportedFlux = flux,
            ImportedOffset = offset,
            Region = flux.Box(offset),
        };
    }

    /// <summary>Parses a flux-density map and checks it is one this engine can fly through.</summary>
    private static ImportedFluxDensity? ReadFluxMap(
        string text,
        string file,
        string hash,
        string? arrayName,
        double scale,
        string path,
        List<EinzelError> errors)
    {
        var array = Numerics.ImageDataText.Read(text, arrayName, $"{path}/file");

        if (array.Components != 3)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/array",
                Constraint = $"{file}: array '{array.Name}' has {array.Components} component(s), and a "
                    + "flux density needs three",
                Observed = new ObservedValue(array.Components, "components"),
                Suggestion = "name the vector array explicitly with \"array\": \"...\". A field solver's "
                    + "export usually carries several, and the first one in the file is as likely to "
                    + "be a scalar potential or |B| as B",
            });

            return null;
        }

        // Three nodes an axis is what the interpolant's grid needs, and a map one node thick
        // says nothing about how B changes off its plane.
        if (array.CountX < 3 || array.CountY < 3 || array.CountZ < 3)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/file",
                Constraint = $"{file}: the map is {array.CountX} x {array.CountY} x {array.CountZ} nodes, and "
                    + "a flux density is interpolated through at least three nodes along every axis",
                Observed = new ObservedValue(Math.Min(array.CountX, Math.Min(array.CountY, array.CountZ)), "nodes"),
                Suggestion = "export a volume: a single plane of samples does not say how B changes off it",
            });

            return null;
        }

        if (!(array.SpacingSi.X > 0.0 && array.SpacingSi.Y > 0.0 && array.SpacingSi.Z > 0.0)
            || !double.IsFinite(array.SpacingSi.X + array.SpacingSi.Y + array.SpacingSi.Z)
            || !double.IsFinite(array.OriginSi.X + array.OriginSi.Y + array.OriginSi.Z))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/file",
                Constraint = $"{file}: the map's Spacing must be positive and its Origin finite along every axis",
                Suggestion = "check the <ImageData> element's Origin and Spacing, which are read as meters",
            });

            return null;
        }

        var nodes = array.CountX * array.CountY * array.CountZ;
        var bx = Numerics.GridArrays.New<double>(nodes);
        var by = Numerics.GridArrays.New<double>(nodes);
        var bz = Numerics.GridArrays.New<double>(nodes);

        for (var n = 0; n < nodes; n++)
        {
            bx[n] = array.Values[3 * n] * scale;
            by[n] = array.Values[(3 * n) + 1] * scale;
            bz[n] = array.Values[(3 * n) + 2] * scale;

            // "NaN" and "Infinity" parse as numbers, and a solver writes them where it has no
            // answer - inside an iron yoke, outside its own mesh. One of them in a stencil is
            // a force that is not a number, so the map is refused and the node named.
            if (!double.IsFinite(bx[n]) || !double.IsFinite(by[n]) || !double.IsFinite(bz[n]))
            {
                var i = n % array.CountX;
                var j = (n / array.CountX) % array.CountY;
                var k = n / (array.CountX * array.CountY);

                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/file",
                    Constraint = $"{file}: every sample of a flux density must be a finite number, and node "
                        + $"({i}, {j}, {k}) of array '{array.Name}' is not",
                    Observed = new ObservedValue(n, "node"),
                    Suggestion = "export the map over a box the solver has an answer everywhere in, or "
                        + "replace the missing samples with zeros if the field really is zero there",
                });

                return null;
            }
        }

        return new ImportedFluxDensity(
            file,
            hash,
            array.Name,
            array.CountX,
            array.CountY,
            array.CountZ,
            new Vec3(array.OriginSi.X, array.OriginSi.Y, array.OriginSi.Z),
            new Vec3(array.SpacingSi.X, array.SpacingSi.Y, array.SpacingSi.Z),
            bx,
            by,
            bz);
    }

    private static CompiledField? CompileOnce(
        FieldDocument field,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        IReadOnlyList<PhaseSurface> timeline,
        List<EinzelError> errors)
    {
        AnalyticCompiles++;

        switch (field.Type)
        {
            case "fieldFree":
                return new CompiledField { Kind = CompiledFieldKind.FieldFree };

            case "uniform":
            {
                var vector = TryVector(field.Field, $"{path}/field", Dimension.ElectricField, p, errors);
                return vector is null ? null : new CompiledField
                {
                    Kind = CompiledFieldKind.Uniform,
                    Field = vector.Value,
                };
            }

            case "uniformMagnetic":
            {
                var flux = TryVector(
                    field.FluxDensity, $"{path}/fluxDensity", Dimension.MagneticFluxDensity, p, errors);

                if (flux is null)
                {
                    return null;
                }

                var b = flux.Value;

                if (!double.IsFinite(b.X) || !double.IsFinite(b.Y) || !double.IsFinite(b.Z))
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/fluxDensity",
                        Constraint = "every component of a flux density must be finite",
                        Observed = new ObservedValue(b.Length, "T"),
                        Suggestion = "check the expressions for a division by a parameter set to zero",
                    });

                    return null;
                }

                return new CompiledField
                {
                    Kind = CompiledFieldKind.UniformMagnetic,
                    FluxDensity = b,
                };
            }

            case "importedMagnetic":
                return CompileImportedMagnetic(field, path, p, errors);

            case "quadroLogarithmic":
            {
                var curvature = TryQuantity(
                    field.Curvature, $"{path}/curvature",
                    Dimension.ElectricFieldGradient, p, errors);

                var characteristic = TryQuantity(
                    field.CharacteristicRadius, $"{path}/characteristicRadius",
                    Dimension.LengthDimension, p, errors);

                var center = field.Center is null
                    ? Vec3.Zero
                    : TryVector(field.Center, $"{path}/center", Dimension.LengthDimension, p, errors)
                        ?? Vec3.Zero;

                if (curvature is null || characteristic is null)
                {
                    return null;
                }

                // Both refused rather than defaulted. A zero curvature is no axial well
                // at all - the frequency this field exists to define would be zero - and
                // a zero characteristic radius puts the logarithm's singularity nowhere.
                foreach (var (value, where, what) in new[]
                {
                    (curvature.Value.In("V/m^2"), $"{path}/curvature", "a curvature"),
                    (characteristic.Value.In("m"), $"{path}/characteristicRadius",
                        "a characteristic radius"),
                })
                {
                    if (!(value > 0.0))
                    {
                        errors.Add(new EinzelError
                        {
                            Code = ErrorCodes.ValueOutOfBounds,
                            Path = where,
                            Constraint = $"{what} must be positive",
                            Observed = new ObservedValue(value, "SI"),
                            Suggestion = "an orbital well needs both; use a static field "
                                + "element if nothing is meant to oscillate",
                        });

                        return null;
                    }
                }

                return new CompiledField
                {
                    Kind = CompiledFieldKind.QuadroLogarithmic,
                    CurvatureSi = curvature.Value.In("V/m^2"),
                    CharacteristicRadiusSi = characteristic.Value.In("m"),
                    Center = center,
                };
            }

            case "idealQuadrupoleRf":
            {
                var direct = TryQuantity(
                    field.DirectPotential, $"{path}/directPotential",
                    Dimension.ElectricPotential, p, errors);

                var amplitude = TryQuantity(
                    field.DriveAmplitude, $"{path}/driveAmplitude",
                    Dimension.ElectricPotential, p, errors);

                var frequency = TryQuantity(
                    field.DriveFrequency, $"{path}/driveFrequency",
                    Dimension.Frequency, p, errors);

                var inscribed = TryQuantity(
                    field.InscribedRadius, $"{path}/inscribedRadius",
                    Dimension.LengthDimension, p, errors);

                if (direct is null || amplitude is null || frequency is null || inscribed is null)
                {
                    return null;
                }

                // Both refused rather than defaulted. A zero radius is a division and a
                // zero frequency is a static field wearing a drive's clothes - and the
                // second is the one that would run, quietly, giving a quadrupole with no
                // RF and no complaint.
                foreach (var (value, where, what) in new[]
                {
                    (inscribed.Value.In("m"), $"{path}/inscribedRadius", "an inscribed radius"),
                    (frequency.Value.In("Hz"), $"{path}/driveFrequency", "a drive frequency"),
                })
                {
                    if (!(value > 0.0))
                    {
                        errors.Add(new EinzelError
                        {
                            Code = ErrorCodes.ValueOutOfBounds,
                            Path = where,
                            Constraint = $"{what} must be positive",
                            Observed = new ObservedValue(value, "SI"),
                            Suggestion = "use a static field element if nothing is driven",
                        });

                        return null;
                    }
                }

                // The axis the quadrupole is invariant along; z unless declared, so every
                // document written before the attribute existed compiles to the same field.
                var axis = field.Axis?.ToLowerInvariant() switch
                {
                    null or "z" => CylinderAxis.Z,
                    "x" => CylinderAxis.X,
                    "y" => CylinderAxis.Y,
                    _ => (CylinderAxis?)null,
                };

                if (axis is null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/axis",
                        Constraint = "an axis must be 'x', 'y' or 'z': the axis the quadrupole "
                            + "is invariant along, the transverse plane being the other two",
                        Observed = new ObservedValue(0.0, field.Axis ?? "(none)"),
                        Suggestion = "'z' when omitted, which puts the quadrupole across x-y; "
                            + "an axisymmetric tunnel solved in the half-plane has its axis "
                            + "along x and wants 'x'",
                    });

                    return null;
                }

                return new CompiledField
                {
                    Kind = CompiledFieldKind.IdealQuadrupoleRf,
                    DirectPotentialSi = direct.Value.In("V"),
                    DriveAmplitudeSi = amplitude.Value.In("V"),
                    DriveFrequencySi = frequency.Value.In("Hz"),
                    InscribedRadiusSi = inscribed.Value.In("m"),
                    Axis = axis.Value,
                };
            }

            case "halfSpaceUniform":
            {
                var point = TryVector(field.PlanePoint, $"{path}/planePoint", Dimension.LengthDimension, p, errors);
                var normal = TryDirection(field.InwardNormal, $"{path}/inwardNormal", errors);
                var cap = TryQuantity(field.CapPotential, $"{path}/capPotential", Dimension.ElectricPotential, p, errors);
                var depth = TryQuantity(field.TurningDepth, $"{path}/turningDepth", Dimension.LengthDimension, p, errors);

                if (point is null || normal is null || cap is null || depth is null)
                {
                    return null;
                }

                if (depth.Value.SiValue <= 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/turningDepth",
                        Constraint = "the turning depth must be positive",
                        Observed = new ObservedValue(field.TurningDepth!.Value, field.TurningDepth.Unit),
                        Suggestion = "supply a positive depth, for example {\"value\": 50, \"unit\": \"mm\"}",
                    });
                    return null;
                }

                return new CompiledField
                {
                    Kind = CompiledFieldKind.HalfSpaceUniform,
                    PlanePoint = point.Value,
                    InwardNormal = normal.Value,
                    PotentialGradientSi = cap.Value.SiValue / depth.Value.SiValue,
                    TurningDepthSi = depth.Value.SiValue,
                };
            }

            case "solved2d":
                return CompileSolvedField(field.Solve, $"{path}/solve", p, timeline, errors);

            case "solved3d":
                return CompileSolved3D(field.Solve3d, $"{path}/solve3d", p, timeline, errors);

            default:
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/type",
                    Constraint =
                        "a field element must declare one of: fieldFree, uniform, halfSpaceUniform, "
                        + "idealQuadrupoleRf, quadroLogarithmic, uniformMagnetic, importedMagnetic, solved2d, solved3d",
                    Observed = new ObservedValue(0.0, field.Type ?? "null"),
                    Suggestion = "use \"halfSpaceUniform\" for an ideal single-stage ion mirror",
                });
                return null;
        }
    }

    /// <summary>
    /// Compiles the stages a solve is operated through, checking that they only
    /// change what a sequence is allowed to change.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A stage sets parameters, and parameters reach everything - which is what
    /// makes them the right vocabulary and also what makes a check necessary. Move
    /// a plate between stages and the mask changes, so every stage would need its
    /// own basis solves and its own grid; the field would still be computed, and it
    /// would be wrong in a way nothing else would catch.
    /// </para>
    /// <para>
    /// So the rule is exact and stated: a stage may change what an electrode
    /// <em>holds</em> - its potential, its drive amplitude, its phase - and nothing
    /// about where it is. Anything else is refused, naming the electrode and the
    /// stage.
    /// </para>
    /// </remarks>
    /// <summary>
    /// An empty surface, for values that are literals rather than expressions.
    /// </summary>
    /// <remarks>
    /// A stage duration is a wall-clock time, not a design dimension, so it does
    /// not name parameters - and giving it the surface would let it name one that
    /// the stage itself is about to change.
    /// </remarks>
    private static readonly Dictionary<string, Quantity> NoParameters = new(StringComparer.Ordinal);

    private static readonly Dictionary<string, QuantityValue> NoOverrides = new(StringComparer.Ordinal);

    /// <summary>
    /// One phase of the instrument's timeline: what it is called, how long it lasts,
    /// and the parameter surface that holds during it.
    /// </summary>
    /// <param name="Name">What the phase is for.</param>
    /// <param name="DurationSeconds">How long it lasts.</param>
    /// <param name="Surface">Every parameter, as it stands during the phase.</param>
    /// <param name="Path">Where it was declared, for reporting.</param>
    /// <param name="Mode">The transport mode it names, or null to keep the model's.</param>
    /// <param name="EndSurface">Where the ramped parameters end, when the phase ramps; null when it holds.</param>
    /// <param name="MidSurface">The surface midway through a ramp, for the linearity check; null when the phase holds.</param>
    /// <param name="Ramps">The parameters the phase declares a ramp on, with their start and end values; null when it holds.</param>
    /// <remarks>
    /// <b>The surface is resolved once, for the whole instrument.</b> That is the fix for
    /// the defect this replaced: stages used to be compiled per element, so a stage
    /// setting a model parameter moved only its own element's electrodes and left every
    /// other element at its baseline - two electrodes written as the same expression
    /// holding 900 V and 300 V, on a model that validated cleanly.
    /// </remarks>
    internal sealed record PhaseSurface(
        string Name,
        double DurationSeconds,
        IReadOnlyDictionary<string, Quantity> Surface,
        string Path,
        string? Mode,
        IReadOnlyDictionary<string, Quantity>? EndSurface = null,
        IReadOnlyDictionary<string, Quantity>? MidSurface = null,
        IReadOnlyList<CompiledRamp>? Ramps = null);

    /// <summary>
    /// The instrument's timeline, resolved once, from wherever it is declared.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Section 9 says an instrument is a timed state machine, and the emphasis is on
    /// <i>instrument</i>: a phase holds across the whole model, not across one electrode
    /// assembly. So this is gathered before any element is compiled and handed to all of
    /// them, which is what makes a stage's parameter reach every expression written over
    /// it.
    /// </para>
    /// <para>
    /// Errors are reported here rather than per element. A stage whose set is malformed is
    /// one mistake in the document, and reporting it once per field element would turn a
    /// single typo into a wall of identical complaints.
    /// </para>
    /// </remarks>
    internal static List<PhaseSurface> Timeline(
        ModelDocument document,
        StageResolver restage,
        List<EinzelError> errors,
        out string path)
    {
        var phases = new List<PhaseSurface>();
        var elapsed = 0.0;
        var declared = Declared(document, errors, out path);

        // EACH PHASE'S SURFACE RESOLVED AGAINST ITS OWN ERRORS. The parameter surface refuses to
        // resolve into a list that already holds an error - any error, from anywhere - so a phase
        // after one mistake, or a phase whose own duration was just refused, resolved to nothing
        // and was skipped with its set, its ramp and its mode unchecked. Its own failures still
        // join the document's - once each: a mistake on the parameter surface itself is met by
        // every phase that resolves it, and by a ramp's two ends again, and one mistake is one error.
        // But that error is at the parameter, so it names the phases that met it: which of them
        // supplied the value is the thing to fix.
        var surfaceErrors = new Dictionary<(string Code, string Path, string Constraint), (int Index, List<string> Phases)>();

        IReadOnlyDictionary<string, Quantity>? Resolved(IReadOnlyDictionary<string, Quantity> set, string stagePath)
        {
            var own = new List<EinzelError>();
            var surface = restage(set, own);

            foreach (var error in own)
            {
                var key = (error.Code, error.Path ?? string.Empty, error.Constraint ?? string.Empty);

                if (!surfaceErrors.TryGetValue(key, out var met))
                {
                    met = (errors.Count, new List<string>());
                    surfaceErrors[key] = met;
                    errors.Add(error);
                }

                if (!met.Phases.Contains(stagePath))
                {
                    met.Phases.Add(stagePath);
                }

                errors[met.Index] = error with
                {
                    Constraint = $"{error.Constraint} - met by the phase{(met.Phases.Count == 1 ? string.Empty : "s")} at {string.Join(", ", met.Phases)}",
                };
            }

            return surface;
        }

        if (declared is null)
        {
            return phases;
        }

        // A REFUSED DURATION LEAVES THE PHASES AFTER IT TO BE MEASURED AGAINST SOMETHING. A negative
        // one is taken at its magnitude - the fix it most likely wants - and every later refusal
        // says it assumed that, so one validation reports both mistakes. One with no usable
        // magnitude (zero, or no number at all) leaves the time unknown, and the later phases'
        // lengths are not judged against a start nobody can state.
        string? assumed = null;
        var unknown = false;

        for (var k = 0; k < declared.Count; k++)
        {
            var stage = declared[k];
            var stagePath = $"{path}/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var name = stage.Name ?? $"stage {k}";

            var duration = TryQuantity(
                stage.Duration,
                $"{stagePath}/duration",
                Dimension.TimeDimension,
                NoParameters,
                errors);

            // The phase's length, where its duration is usable; null where it is refused.
            double? usable = duration is { } declaredDuration
                && double.IsFinite(declaredDuration.SiValue) && declaredDuration.SiValue > 0.0
                ? declaredDuration.SiValue
                : null;
            var tooShort = false;

            if (usable is { } seconds)
            {
                // IT MUST END AFTER IT STARTS, measured by the arithmetic the run itself uses: the
                // schedule and both sequenced fields add durations up from zero, and a leg is the
                // difference of two of those sums. A phase short enough to vanish in the sum - a
                // femtosecond after a microsecond - has an end equal to its start, which the field
                // refused as two boundaries at one instant, an internal error, exit 6. That is
                // refused here, at the duration. A phase that survives the sum however short is
                // not: the integrator reaches a switch or a ceiling closer than its smallest step,
                // and a density has no smallest step at all.
                //
                // THE TIME BEFORE THE NEXT PHASE IS THIS ONE'S END WHATEVER ELSE IS WRONG WITH IT:
                // a phase refused below for a set, a ramp or a mode still lasts what it says, and
                // the run the document is corrected into adds it up. Advanced here, before any of
                // those refusals, so the next phase's length is measured against the time it
                // really starts at.
                var ends = elapsed + seconds;
                var length = ends - elapsed;
                var before = elapsed;
                elapsed = ends;

                // Refused, and the rest of the phase still checked: a document with a phase of no
                // length and a mistake in its set, its ramp or its mode has two mistakes, and
                // reporting one makes it take two rounds to fix. Kept out of the schedule below.
                tooShort = !unknown && !(length > 0.0);

                if (tooShort)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{stagePath}/duration",
                        Constraint = string.Create(
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"a phase must end after it starts, and added up as the run adds it to the "
                            + $"{before:G6} s before it, this one lasts no time at all - its end is its start{assumed}"),
                        Observed = new ObservedValue(seconds, "s"),
                        Suggestion = "make the phase long enough to be resolved against the time before "
                            + "it, or remove it",
                    });
                }
            }
            else
            {
                // A REFUSED DURATION is reported and the rest of the phase - its set, its ramp, its
                // mode - is still checked, so a document with both mistakes hears of both in one
                // round. The phase is kept out of the schedule below.
                if (duration is { } refused && double.IsFinite(refused.SiValue) && refused.SiValue < 0.0 && !unknown)
                {
                    elapsed += -refused.SiValue;
                    assumed ??= string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $" (assuming phase {k} lasts {-refused.SiValue:G6} s once its own duration is fixed)");
                }
                else if (duration is not { SiValue: 0.0 })
                {
                    // A zero duration advances the time by exactly zero, which is known; only one
                    // with no number at all leaves where the next phase starts unknown.
                    unknown = true;
                }

                if (duration is { } stated)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{stagePath}/duration",
                        Constraint = double.IsFinite(stated.SiValue)
                            ? "a stage must last a positive time"
                            : "a stage must last a finite time, and this duration is not a finite number",
                        Observed = new ObservedValue(stated.SiValue, "s"),
                        Suggestion = "give the stage a duration, for example {\"value\": 100, \"unit\": \"us\"}",
                    });
                }
            }

            var set = new Dictionary<string, Quantity>(StringComparer.Ordinal);

            foreach (var (parameter, value) in stage.Set ?? NoOverrides)
            {
                // Refused rather than read as its absent literal, which is what
                // happened: only Value was consulted, so an expression here resolved
                // silently to zero and a stage that was supposed to apply a kilovolt
                // applied nothing. The model still validated, still solved, and the run
                // reported an ion that never moved.
                //
                // Refused rather than supported, because what a stage set should mean
                // when it is an expression is a design question - the surface it would
                // evaluate against is the one the stage is in the middle of changing.
                if (value.Expression is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{stagePath}/set/{parameter}",
                        Constraint = "a stage sets a parameter to a value, not to an expression",
                        Suggestion = "write the number and its unit. An expression here would "
                            + "have to be evaluated against the parameter surface the stage is "
                            + "itself changing, and what that should mean is not settled",
                    });

                    continue;
                }

                try
                {
                    set[parameter] = Quantity.From(value.Value, value.Unit);
                }
                catch (EinzelException failure)
                {
                    errors.Add(failure.Error with { Path = $"{stagePath}/set/{parameter}" });
                }
            }

            var surface = Resolved(set, stagePath);

            if (surface is null)
            {
                continue;
            }

            // A ramp names where each parameter ends; where it starts is whatever the
            // start surface says, whether the phase set it or inherited it. The end
            // and midpoint surfaces are resolved here so the derived parameters follow,
            // exactly as they do for a set.
            IReadOnlyDictionary<string, Quantity>? endSurface = null;
            IReadOnlyDictionary<string, Quantity>? midSurface = null;
            List<CompiledRamp>? ramps = null;
            if (stage.Ramp is { Count: > 0 } ramp)
            {
                var endSet = new Dictionary<string, Quantity>(set, StringComparer.Ordinal);
                var midSet = new Dictionary<string, Quantity>(set, StringComparer.Ordinal);
                ramps = new List<CompiledRamp>(ramp.Count);
                var rampOk = true;
                foreach (var (parameter, value) in ramp)
                {
                    if (value.Expression is not null)
                    {
                        errors.Add(new EinzelError
                        {
                            Code = ErrorCodes.SchemaInvalid,
                            Path = $"{stagePath}/ramp/{parameter}",
                            Constraint = "a ramp ends a parameter at a value, not at an expression",
                            Suggestion = "write the number and its unit, as a set does",
                        });
                        rampOk = false;
                        continue;
                    }
                    if (!surface.TryGetValue(parameter, out var start))
                    {
                        errors.Add(new EinzelError
                        {
                            Code = ErrorCodes.SchemaInvalid,
                            Path = $"{stagePath}/ramp/{parameter}",
                            Constraint = $"'{parameter}' is not a declared parameter, so there is nothing to ramp",
                            Observed = new ObservedValue(0.0, parameter),
                            Suggestion = "ramp a parameter the document declares; a derived parameter follows the ones it is written over",
                        });
                        rampOk = false;
                        continue;
                    }
                    try
                    {
                        var end = Quantity.From(value.Value, value.Unit);
                        if (end.Dimension != start.Dimension)
                        {
                            errors.Add(new EinzelError
                            {
                                Code = ErrorCodes.SchemaInvalid,
                                Path = $"{stagePath}/ramp/{parameter}",
                                Constraint = $"'{parameter}' has dimension {start.Dimension} and the ramp's end value has {end.Dimension}",
                                Suggestion = "give the end value in the parameter's own unit",
                            });
                            rampOk = false;
                            continue;
                        }
                        endSet[parameter] = end;
                        midSet[parameter] = Quantity.Si(0.5 * (start.SiValue + end.SiValue), start.Dimension);

                        // Recorded by the name the document used, in declaration order, so a
                        // consumer reading the schedule can tell a ramped parameter from a
                        // derived one that merely moved with it.
                        ramps.Add(new CompiledRamp(parameter, start, end));
                    }
                    catch (EinzelException failure)
                    {
                        errors.Add(failure.Error with { Path = $"{stagePath}/ramp/{parameter}" });
                        rampOk = false;
                    }
                }
                if (!rampOk)
                {
                    continue;
                }
                endSurface = Resolved(endSet, stagePath);
                midSurface = Resolved(midSet, stagePath);
                if (endSurface is null || midSurface is null)
                {
                    continue;
                }
            }

            if (stage.Mode is not null and not ("trajectory" or "diffusion"))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{stagePath}/mode",
                    Constraint = "a transport mode is one of 'trajectory' or 'diffusion'",
                    Observed = new ObservedValue(0.0, stage.Mode),
                    Suggestion = "omit it to keep the model's own transport mode, which is "
                        + "what a phase does with anything it does not name",
                });

                continue;
            }

            if (tooShort || usable is not { } lasting)
            {
                continue;
            }

            phases.Add(new PhaseSurface(
                name, lasting, surface, stagePath, stage.Mode, endSurface, midSurface, ramps));
        }

        return phases;
    }

    /// <summary>Where the timeline is declared, and a refusal if it is in two places.</summary>
    /// <remarks>
    /// <para>
    /// <c>sequence</c> on the model is the spelling that says what it means - the
    /// timeline belongs to the instrument. <c>stages</c> on a solve is the older one and
    /// still works, because it is what the shipped sequenced example is written in and
    /// because a single-element model has no ambiguity to resolve.
    /// </para>
    /// <para>
    /// <b>Declaring both is refused rather than merged</b>, and two elements each
    /// declaring stages likewise. A document that says the instrument has one timeline
    /// and also another is not a document with a default to fall back on - the same
    /// argument that refuses a geometry declaring both <c>drive</c> and <c>drives</c>.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<StageDocument>? Declared(
        ModelDocument document, List<EinzelError> errors, out string path)
    {
        path = "/sequence";

        var staged = new List<int>();
        var fields = document.Fields ?? [];

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Solve?.Stages is { Count: > 0 }
                || fields[i].Solve3d?.Stages is { Count: > 0 })
            {
                staged.Add(i);
            }
        }

        if (document.Sequence is { Count: 0 })
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/sequence",
                Constraint = "the model declares a sequence with no phases in it",
                Suggestion = "give the sequence at least one phase with a duration, or "
                    + "remove it. An empty timeline reads exactly like no timeline, and a "
                    + "generator that filtered every phase out should not look the same as "
                    + "a document that never had one",
            });

            return null;
        }

        var sequence = document.Sequence is { Count: > 0 } ? document.Sequence : null;

        if (sequence is not null && staged.Count > 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/sequence",
                Constraint = "the model declares a sequence and element "
                    + $"{staged[0]} also declares stages",
                Suggestion = "an instrument has one timeline. Keep the model's "
                    + "\"sequence\", or the element's \"stages\", not both",
            });

            return null;
        }

        if (sequence is not null)
        {
            return sequence;
        }

        if (staged.Count == 0)
        {
            return null;
        }

        if (staged.Count > 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"/fields/{staged[1]}/solve/stages",
                Constraint = "more than one element declares stages, and an instrument "
                    + $"has one timeline: elements {string.Join(", ", staged)} each declare "
                    + "them",
                Suggestion = "move the timeline to the model's \"sequence\", which is where "
                    + "it belongs when more than one element is involved. Two timelines over "
                    + "the same parameters would each switch at their own instants, and the "
                    + "document would say two things about what the instrument is doing",
            });

            return null;
        }

        var only = staged[0];

        // Whichever actually has phases, not whichever is non-null. An element carrying
        // both a solve and a solve3d - with an explicitly empty "stages": [] on one of
        // them - would otherwise return the empty list through the ?? and drop the real
        // timeline silently, since an empty list is not null.
        if (fields[only].Solve3d?.Stages is { Count: > 0 } volume)
        {
            path = $"/fields/{only}/solve3d/stages";

            return volume;
        }

        path = $"/fields/{only}/solve/stages";

        return fields[only].Solve?.Stages;
    }

    /// <summary>The timeline as the run sees it: durations, modes, and instants.</summary>
    /// <remarks>
    /// Cumulative, because what the integrator needs is when each phase <em>ends</em>
    /// rather than how long it lasts, and computing that once here keeps every consumer
    /// from accumulating it again and rounding differently.
    /// </remarks>
    private static List<CompiledPhase> Schedule(
        List<PhaseSurface> timeline, string modelMode)
    {
        var phases = new List<CompiledPhase>(timeline.Count);
        var elapsed = 0.0;

        foreach (var phase in timeline)
        {
            elapsed += phase.DurationSeconds;

            phases.Add(new CompiledPhase(
                phase.Name, phase.DurationSeconds, phase.Mode ?? modelMode, elapsed,
                phase.Ramps ?? []));
        }

        return phases;
    }

    /// <summary>Where an element declares its stages, for an error path (AGT-3).</summary>
    private static string StagePath(FieldDocument field, int index) =>
        field.Solve3d?.Stages is { Count: > 0 }
            ? $"/fields/{index}/solve3d/stages"
            : $"/fields/{index}/solve/stages";

    /// <summary>This element's electrodes, as they stand during each phase.</summary>
    /// <remarks>
    /// Every element gets the same timeline, so a stage's parameter reaches every
    /// expression written over it rather than only those in the element that happened to
    /// declare the stage.
    /// </remarks>
    private static List<CompiledStage> CompileStages(
        SolvedFieldDocument solve,
        IReadOnlyList<PhaseSurface> timeline,
        IReadOnlyList<CompiledElectrode> baseline,
        IReadOnlyList<CompiledDrive> drives,
        List<EinzelError> errors)
    {
        var stages = new List<CompiledStage>();

        if (timeline.Count == 0 || solve.Electrodes is not { } declaredElectrodes)
        {
            return stages;
        }

        foreach (var phase in timeline)
        {
            var electrodes = new List<CompiledElectrode>();

            for (var i = 0; i < declaredElectrodes.Count; i++)
            {
                Expand(
                    declaredElectrodes[i], i, $"{phase.Path}/electrodes/{i}", drives,
                    phase.Surface, electrodes, errors);
            }

            if (!SameGeometry(baseline, electrodes, phase.Name, phase.Path, errors))
            {
                continue;
            }

            List<CompiledElectrode>? endElectrodes = null;
            if (phase.EndSurface is not null && phase.MidSurface is not null)
            {
                endElectrodes = [];
                var midElectrodes = new List<CompiledElectrode>();
                var ignored = new List<EinzelError>();
                for (var i = 0; i < declaredElectrodes.Count; i++)
                {
                    Expand(declaredElectrodes[i], i, $"{phase.Path}/electrodes/{i}", drives, phase.EndSurface, endElectrodes, ignored);
                    Expand(declaredElectrodes[i], i, $"{phase.Path}/electrodes/{i}", drives, phase.MidSurface, midElectrodes, ignored);
                }
                if (!SameGeometry(baseline, endElectrodes, phase.Name, phase.Path, errors)
                    || !RampIsLinear(Excitations(electrodes), Excitations(midElectrodes), Excitations(endElectrodes), phase.Name, phase.Path, errors))
                {
                    continue;
                }
            }

            stages.Add(new CompiledStage(phase.Name, phase.DurationSeconds, electrodes) { EndElectrodes = endElectrodes });
        }

        return stages;
    }

    /// <summary>
    /// Whether every electrode's potential and drive amplitude at the phase's midpoint is
    /// the mean of its start and end values - which is what makes interpolating the
    /// solved channel weights linearly in time exact - and no drive phase moves.
    /// </summary>
    /// <remarks>
    /// Checked rather than assumed because a potential is an expression over the ramped
    /// parameter and nothing stops it being its square root. A ramp of such a parameter
    /// would still run, with the field at every instant between the ends but on the
    /// wrong curve, and nothing in the result would say so.
    /// </remarks>
    private static List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> Excitations(List<CompiledElectrode> electrodes) =>
        [.. electrodes.Select(e => (e.Name, e.Potential, e.Taps))];

    private static List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> Excitations(List<CompiledElectrode3D> electrodes) =>
        [.. electrodes.Select(e => (e.Name, e.Potential, e.Taps))];

    private static bool RampIsLinear(
        List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> start,
        List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> mid,
        List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> end,
        string stage,
        string path,
        List<EinzelError> errors)
    {
        if (mid.Count != start.Count || end.Count != start.Count)
        {
            return true;   // SameGeometry has already complained
        }

        for (var i = 0; i < start.Count; i++)
        {
            var a = start[i];
            var m = mid[i];
            var b = end[i];

            static bool Linear(double s, double m, double e)
            {
                var scale = Math.Max(Math.Max(Math.Abs(s), Math.Abs(e)), 1e-12);
                return Math.Abs(m - (0.5 * (s + e))) <= 1e-9 * scale;
            }

            if (!Linear(a.Potential, m.Potential, b.Potential))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/ramp",
                    Constraint =
                        $"stage '{stage}' ramps a parameter that electrode '{a.Name}' depends on non-linearly: "
                        + $"its potential at the midpoint is {m.Potential:G6} V, not the {0.5 * (a.Potential + b.Potential):G6} V midway between its ends",
                    Observed = new ObservedValue(m.Potential, "V"),
                    Suggestion =
                        "a ramp is linear in time and exact only where the potentials are linear in the ramped "
                        + "parameter; write this curve as more phases, or ramp the quantity the potential is linear in",
                });
                return false;
            }

            if (a.Taps.Count != b.Taps.Count || a.Taps.Count != m.Taps.Count)
            {
                return true;   // a differing tap structure is caught by the drive validation
            }

            for (var k = 0; k < a.Taps.Count; k++)
            {
                if (a.Taps[k].Phase != b.Taps[k].Phase)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/ramp",
                        Constraint = $"stage '{stage}' moves the drive phase of electrode '{a.Name}' from {a.Taps[k].Phase:G6} to {b.Taps[k].Phase:G6}",
                        Observed = new ObservedValue(b.Taps[k].Phase, "cycles"),
                        Suggestion = "a ramped phase is a frequency shift, which a linear interpolation of amplitudes cannot express; ramp amplitudes and potentials only",
                    });
                    return false;
                }

                if (!Linear(a.Taps[k].Amplitude, m.Taps[k].Amplitude, b.Taps[k].Amplitude))
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/ramp",
                        Constraint =
                            $"stage '{stage}' ramps a parameter that the drive amplitude of electrode '{a.Name}' depends on non-linearly: "
                            + $"{m.Taps[k].Amplitude:G6} V at the midpoint against {0.5 * (a.Taps[k].Amplitude + b.Taps[k].Amplitude):G6} V midway between its ends",
                        Observed = new ObservedValue(m.Taps[k].Amplitude, "V"),
                        Suggestion = "write this curve as more phases, or ramp the quantity the amplitude is linear in",
                    });
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Whether two compilations put the same metal in the same places.</summary>
    private static bool SameGeometry(
        IReadOnlyList<CompiledElectrode> baseline,
        List<CompiledElectrode> staged,
        string stage,
        string path,
        List<EinzelError> errors)
    {
        if (baseline.Count != staged.Count)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/set",
                Constraint =
                    $"stage '{stage}' changes how many electrodes there are, from {baseline.Count} to {staged.Count}",
                Observed = new ObservedValue(staged.Count, "electrodes"),
                Suggestion = "a stage may change what an electrode holds, not whether it exists",
            });

            return false;
        }

        for (var i = 0; i < baseline.Count; i++)
        {
            var a = baseline[i];
            var b = staged[i];

            // An edge profile keeps its volts in its profile, and the channel decomposition
            // weights a solved pattern by a scalar - so a profile that differs between two
            // stages is two spatial patterns wearing one coefficient, and the second stage
            // would silently run the first one's field. Refused rather than approximated:
            // scaling every point by one factor WOULD be expressible, and is not detected
            // here, so the message names the whole restriction rather than half of it.
            if (!a.Profile.SequenceEqual(b.Profile))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/set",
                    Constraint =
                        $"stage '{stage}' changes the profile on edge electrode '{a.Name}', which a "
                        + "sequenced solve cannot express: a profile is a spatial pattern and a stage "
                        + "may only re-weight one",
                    Observed = new ObservedValue(b.Profile.Count, "profile points"),
                    Suggestion =
                        "hold the profile fixed and put what the stage changes on an ordinary "
                        + "electrode, whose potential a stage may set freely",
                });

                return false;
            }

            // Its holes too: a stage that moved or resized a bore would change the metal as
            // surely as one that moved the electrode.
            var moved = !SamePlace(a, b);

            if (moved)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/set",
                    Constraint =
                        $"stage '{stage}' moves electrode '{a.Name}', and a sequence may only change "
                        + "what an electrode holds, not where it is",
                    Observed = new ObservedValue(0.0, a.Name),
                    Suggestion =
                        "set only the parameters that reach potentials, amplitudes and phases; a stage that "
                        + "moves metal would need its own solve and its own grid",
                });

                return false;
            }
        }

        return true;
    }

    /// <summary>Compiles one declared 3D electrode into the electrodes it stands for.</summary>
    /// <remarks>
    /// <paramref name="position"/> is where the declaration sits in its solve's list, which is
    /// what an unnamed electrode is called after - see <see cref="ElectrodeName"/>.
    /// </remarks>
    private static void Expand3D(
        Electrode3DDocument declared,
        int position,
        string path,
        IReadOnlyList<CompiledDrive> drives,
        IReadOnlyDictionary<string, Quantity> p,
        List<CompiledElectrode3D> into,
        List<EinzelError> errors)
    {
        var name = ElectrodeName(declared.Name, position);

        if (declared.Repeat is not { } repeat)
        {
            var single = CompileElectrode3D(declared, name, path, drives, p, errors);

            if (single is not null && WithHoles(single, declared, path, p, errors) is { } cut)
            {
                into.Add(cut with { Transparent = declared.Transparent });
            }

            return;
        }

        var count = TryQuantity(repeat.Count, $"{path}/repeat/count", Dimension.Dimensionless, p, errors);

        if (count is null)
        {
            return;
        }

        var copies = (int)Math.Round(count.Value.SiValue);

        if (copies < 1 || Math.Abs(count.Value.SiValue - copies) > 1e-9)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/repeat/count",
                Constraint = "a repeat count must be a whole number of at least one",
                Observed = new ObservedValue(count.Value.SiValue, "1"),
                Suggestion = "use a parameter that evaluates to a whole number, for example 3",
            });

            return;
        }

        var index = repeat.Index ?? "index";

        if (p.ContainsKey(index))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/repeat/index",
                Constraint = $"'{index}' is already a declared parameter, and binding it here would shadow it",
                Observed = new ObservedValue(0.0, index),
                Suggestion = "choose another index name, such as 'rod' or 'section'",
            });

            return;
        }

        for (var k = 0; k < copies; k++)
        {
            var scoped = new Dictionary<string, Quantity>(p, StringComparer.Ordinal)
            {
                [index] = Quantity.Si(k, Dimension.Dimensionless),
            };

            var copy = CompileElectrode3D(
                declared with { Repeat = null },
                $"{name}-{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                $"{path}/repeat/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                drives,
                scoped,
                errors);

            if (copy is not null
                && WithHoles(
                    copy, declared,
                    $"{path}/repeat/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                    scoped, errors) is { } cut)
            {
                into.Add(cut with { Transparent = declared.Transparent });
            }
        }
    }

    /// <summary>Compiles an electrode whose surface is read from an STL file.</summary>
    /// <remarks>
    /// Everything that can be wrong with such an electrode is refused here, by name and at the
    /// property that is wrong, before a solve is asked to make sense of it: no file named, no
    /// unit for it, a model with no folder to look in, a file that is not there or is not an
    /// STL file, a surface with no triangles, and a surface that is not closed - which has no
    /// inside, so nothing about it as a conductor is defined.
    /// </remarks>
    private static CompiledElectrode3D? CompileMesh(
        Electrode3DDocument electrode,
        CompiledElectrode3D common,
        string name,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (string.IsNullOrWhiteSpace(electrode.File))
        {
            errors.Add(Missing($"{path}/file", $"mesh '{name}' needs the STL or STEP file its surface is in",
                "give \"file\", a path relative to this model's own folder"));
            return null;
        }

        EinzelError UnitRequired(string why) => new()
        {
            Code = ErrorCodes.UnitsRequired,
            Path = $"{path}/fileUnit",
            Constraint =
                $"mesh '{name}' must say what unit its file's coordinates are in: {why}, "
                + "and a part read in the wrong one is a thousand times the wrong size",
            Suggestion = "give \"fileUnit\", such as \"mm\" - what the program that wrote the file was set to",
        };

        // A STEP file says its own unit, so only a file that is not named as one must be
        // given a unit before it is opened. What a file is is settled by its contents below.
        var namedStep = Path.GetExtension(electrode.File).ToUpperInvariant() is ".STEP" or ".STP" or ".P21";

        if (string.IsNullOrWhiteSpace(electrode.FileUnit) && !namedStep)
        {
            errors.Add(UnitRequired("an STL file does not"));
            return null;
        }

        Quantity? unit = string.IsNullOrWhiteSpace(electrode.FileUnit)
            ? Quantity.Si(0.0, Dimension.LengthDimension)
            : TryQuantity(new QuantityValue(1.0, electrode.FileUnit), $"{path}/fileUnit", Dimension.LengthDimension, p, errors);

        var chord = 0.0;

        if (electrode.ChordTolerance is not null)
        {
            var declared = TryQuantity(electrode.ChordTolerance, $"{path}/chordTolerance", Dimension.LengthDimension, p, errors);

            if (declared is null)
            {
                return null;
            }

            if (!(declared.Value.SiValue > 0.0) || double.IsInfinity(declared.Value.SiValue))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/chordTolerance",
                    Constraint = $"mesh '{name}' is cut into triangles standing no further than a length above zero from its curved faces",
                    Observed = new ObservedValue(declared.Value.SiValue, "m"),
                    Suggestion = "give a chord tolerance above zero, or leave it out for a two-thousandth of the part's size",
                });
                return null;
            }

            chord = declared.Value.SiValue;
        }

        Quantity? Offset(QuantityValue? declared, string property) =>
            declared is null
                ? Quantity.Si(0.0, Dimension.LengthDimension)
                : TryQuantity(declared, $"{path}/{property}", Dimension.LengthDimension, p, errors);

        var offsetX = Offset(electrode.OffsetX, "offsetX");
        var offsetY = Offset(electrode.OffsetY, "offsetY");
        var offsetZ = Offset(electrode.OffsetZ, "offsetZ");

        if (unit is null || offsetX is null || offsetY is null || offsetZ is null)
        {
            return null;
        }

        var scale = 1.0;

        if (electrode.Scale is not null)
        {
            var declared = TryQuantity(electrode.Scale, $"{path}/scale", Dimension.Dimensionless, p, errors);

            if (declared is null)
            {
                return null;
            }

            // Not above zero covers a NaN too. Zero is no part at all, and a negative scale
            // is a mirror image, which is another part and is exported as one.
            if (!(declared.Value.SiValue > 0.0) || double.IsInfinity(declared.Value.SiValue))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/scale",
                    Constraint = $"mesh '{name}' is scaled by a number above zero: how many times its file's size it is",
                    Observed = new ObservedValue(declared.Value.SiValue, ""),
                    Suggestion = "give a scale above zero, or leave it out for the part at its file's size",
                });
                return null;
            }

            scale = declared.Value.SiValue;
        }

        if (Turns(electrode.Rotate, path, $"mesh '{name}'", p, errors) is not { } turn)
        {
            return null;
        }

        if (meshDirectory is null && !Path.IsPathRooted(electrode.File))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/file",
                Constraint =
                    $"mesh '{name}' names its file relative to the model's folder, and this model was not read from a file, "
                    + "so there is no folder to look in",
                Suggestion = "load the model from its file, or give the mesh's file as a full path",
            });
            return null;
        }

        // Combined and then made full, so a folder given relative to the working directory
        // resolves as a gas field's does and is not refused as a base.
        var file = Path.GetFullPath(Path.Combine(meshDirectory ?? string.Empty, electrode.File));

        Geometry.TriangleMesh mesh;
        var isStep = false;

        try
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("there is no such file");
            }

            var bytes = File.ReadAllBytes(file);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            var key = (file, unit.Value.SiValue, chord);
            isStep = Geometry.StepReader.Looks(bytes);

            if (!isStep && unit.Value.SiValue == 0.0)
            {
                errors.Add(UnitRequired("it is named as a STEP file and is not one, and an STL file does not say"));
                return null;
            }

            if (!isStep && electrode.ChordTolerance is not null)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/chordTolerance",
                    Constraint =
                        $"mesh '{name}' reads an STL file, whose triangles are already made, so a chord tolerance would change nothing",
                    Suggestion = "remove it, and export the STL file more finely if the part is not round enough",
                });
                return null;
            }

            if (Meshes.TryGetValue(key, out var held) && held.Hash == hash)
            {
                mesh = held.Mesh;
            }
            else if (isStep)
            {
                var part = Geometry.StepReader.Read(
                    bytes,
                    unit.Value.SiValue == 0.0 ? null : unit.Value.SiValue,
                    chord == 0.0 ? null : chord);
                mesh = Geometry.TriangleMesh.FromTriangles(part.Corners);
                Meshes[key] = (hash, mesh);
            }
            else
            {
                mesh = Geometry.TriangleMesh.Read(bytes, unit.Value.SiValue);
                Meshes[key] = (hash, mesh);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = $"{path}/file",
                Constraint = $"mesh '{name}' reads its surface from {file}, which could not be read: {failure.Message}",
                Suggestion = "check the path, which is relative to the model's own folder, and that the file can be read",
            });
            return null;
        }
        catch (Geometry.StepUnitException)
        {
            errors.Add(UnitRequired("this STEP file does not say"));
            return null;
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/file",
                Constraint = isStep
                    ? $"mesh '{name}' reads its part from {file}, a STEP file this build could not read as a solid: {failure.Message}"
                    : $"mesh '{name}' reads its surface from {file}, which is not an STL file this build reads: {failure.Message}",
                Suggestion = isStep
                    ? "export the part as STL, text or binary, which every CAD program writes and which holds any shape"
                    : "export the part as STL, text or binary, or as STEP",
            });
            return null;
        }

        if (mesh.Triangles == 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/file",
                Constraint = $"mesh '{name}' has no triangles: {file} holds no surface",
                Suggestion = "export the part again and check the file is not empty",
            });
            return null;
        }

        if (mesh.OpenEdges > 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/file",
                Constraint =
                    $"mesh '{name}' is not a closed surface: {mesh.OpenEdges} of its edges are not shared by exactly two triangles, "
                    + "so it has no inside, and a conductor is its inside",
                Observed = new ObservedValue(mesh.OpenEdges, "edges"),
                Suggestion = isStep
                    ? "export a solid body and not a sheet or a set of surfaces; if it is a solid, export it as STL instead"
                    : "export a solid body and not a sheet, and with the corners of neighboring triangles written as "
                    + "the same numbers: most CAD programs do both when asked for a watertight or manifold STL",
            });
            return null;
        }

        return common with
        {
            Shape = Electrode3DShape.Mesh,
            Mesh = mesh,
            Scale = scale,
            Turn = turn,
            OffsetX = offsetX.Value.SiValue,
            OffsetY = offsetY.Value.SiValue,
            OffsetZ = offsetZ.Value.SiValue,
        };
    }

    /// <summary>The shapes a hole may be: the convex ones, whose stretch of a segment is one interval.</summary>
    private static readonly string[] HoleShapes = ["box", "sphere", "cylinder"];

    /// <summary>Cuts an electrode's declared holes out of it, or says why one cannot be cut.</summary>
    /// <returns>The electrode with its holes, or null when a hole was refused.</returns>
    /// <remarks>
    /// A hole is compiled as the electrode of the same shape would be, so its bounds, radius
    /// and tilt are checked by the code that checks an electrode's, and then held to two
    /// things of its own: it is one of the convex shapes, and it reaches the electrode it is
    /// cut from. A hole clear of its electrode cuts nothing, which is a slip in a placement
    /// far more often than an intention.
    /// </remarks>
    private static CompiledElectrode3D? WithHoles(
        CompiledElectrode3D electrode,
        Electrode3DDocument declared,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (declared.Subtract is not { Count: > 0 } subtract)
        {
            return electrode;
        }

        var holes = new List<CompiledElectrode3D>(subtract.Count);
        var bounds = electrode.Bounds;
        var refused = false;

        for (var i = 0; i < subtract.Count; i++)
        {
            var hole = subtract[i];
            var at = $"{path}/subtract/{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

            if (hole.Shape is null || !HoleShapes.Contains(hole.Shape, StringComparer.Ordinal))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/shape",
                    Constraint =
                        $"a shape cut out of electrode '{electrode.Name}' is a box, a sphere or a cylinder, "
                        + $"and this one is {(hole.Shape is null ? "not given" : $"'{hole.Shape}'")}",
                    Suggestion =
                        "use \"box\", \"sphere\" or \"cylinder\"; a cut-out of another outline is written into "
                        + "the electrode's own prism or revolve outline",
                });

                refused = true;
                continue;
            }

            var compiled = CompileElectrode3D(
                new Electrode3DDocument
                {
                    Shape = hole.Shape,
                    MinX = hole.MinX, MinY = hole.MinY, MinZ = hole.MinZ,
                    MaxX = hole.MaxX, MaxY = hole.MaxY, MaxZ = hole.MaxZ,
                    CenterX = hole.CenterX, CenterY = hole.CenterY, CenterZ = hole.CenterZ,
                    Radius = hole.Radius, Axis = hole.Axis, Lower = hole.Lower, Upper = hole.Upper,
                    TiltAxis = hole.TiltAxis, TiltHalfTurns = hole.TiltHalfTurns,
                    Potential = new QuantityValue(0.0, "V"),
                },
                $"{electrode.Name} hole {i.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                at,
                [],
                p,
                errors);

            if (compiled is null)
            {
                refused = true;
                continue;
            }

            var cut = compiled.Bounds;

            if (cut.MinX > bounds.MaxX || cut.MaxX < bounds.MinX
                || cut.MinY > bounds.MaxY || cut.MaxY < bounds.MinY
                || cut.MinZ > bounds.MaxZ || cut.MaxZ < bounds.MinZ)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = at,
                    Constraint =
                        $"this shape is cut out of electrode '{electrode.Name}' and does not reach it: "
                        + "the two do not overlap along at least one axis, so it cuts nothing",
                    Suggestion = "check the hole's placement against the electrode's, or remove it",
                });

                refused = true;
                continue;
            }

            holes.Add(compiled);
        }

        return refused ? null : electrode with { Holes = holes };
    }

    /// <summary>Compiles one 3D electrode, its repeat already applied.</summary>
    /// <remarks>
    /// The name is handed in rather than read from the declaration, so that
    /// <see cref="ElectrodeName"/> is the one place an unnamed electrode is named.
    /// </remarks>
    private static CompiledElectrode3D? CompileElectrode3D(
        Electrode3DDocument electrode,
        string name,
        string path,
        IReadOnlyList<CompiledDrive> drives,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var length = Dimension.LengthDimension;
        var volt = Dimension.ElectricPotential;

        var potential = TryQuantity(electrode.Potential, $"{path}/potential", volt, p, errors);

        if (potential is null)
        {
            return null;
        }

        var common = new CompiledElectrode3D
        {
            Name = name,
            Shape = Electrode3DShape.Box,
            Potential = potential.Value.SiValue,
            Taps = Taps(electrode, drives, path, p, errors),
        };

        // A key that belongs to a mesh, on a shape that is not one, binds cleanly and would be
        // dropped: an offset that moves nothing, or a file hashed as an input and never read.
        if (electrode.Shape != "mesh")
        {
            var stray = electrode.File is not null ? "file"
                : electrode.FileUnit is not null ? "fileUnit"
                : electrode.OffsetX is not null ? "offsetX"
                : electrode.OffsetY is not null ? "offsetY"
                : electrode.OffsetZ is not null ? "offsetZ"
                : electrode.Scale is not null ? "scale"
                : electrode.ChordTolerance is not null ? "chordTolerance"
                : electrode.Rotate is not null ? "rotate"
                : null;

            if (stray is not null)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/{stray}",
                    Constraint = $"'{name}' is a {electrode.Shape ?? "(no shape)"}, and '{stray}' belongs to a mesh alone",
                    Observed = new ObservedValue(0.0, electrode.Shape ?? "(none)"),
                    Suggestion = "remove it, or make this electrode \"shape\": \"mesh\"; a typed shape is placed by its own lengths",
                });
                return null;
            }
        }

        switch (electrode.Shape)
        {
            case "box":
            {
                var minX = TryQuantity(electrode.MinX, $"{path}/minX", length, p, errors);
                var minY = TryQuantity(electrode.MinY, $"{path}/minY", length, p, errors);
                var minZ = TryQuantity(electrode.MinZ, $"{path}/minZ", length, p, errors);
                var maxX = TryQuantity(electrode.MaxX, $"{path}/maxX", length, p, errors);
                var maxY = TryQuantity(electrode.MaxY, $"{path}/maxY", length, p, errors);
                var maxZ = TryQuantity(electrode.MaxZ, $"{path}/maxZ", length, p, errors);

                if (minX is null || minY is null || minZ is null
                    || maxX is null || maxY is null || maxZ is null)
                {
                    return null;
                }

                if (minX.Value.SiValue > maxX.Value.SiValue
                    || minY.Value.SiValue > maxY.Value.SiValue
                    || minZ.Value.SiValue > maxZ.Value.SiValue)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = path,
                        Constraint =
                            $"box '{name}' is inverted, and an inverted box vanishes from the solve "
                            + "rather than failing",
                        Observed = new ObservedValue(maxX.Value.SiValue - minX.Value.SiValue, "m"),
                        Suggestion = "check the expressions that derive the bounds",
                    });

                    return null;
                }

                // Dimensionless, because a half turn is an angle expressed as a ratio and
                // the grammar has no unit for one - the same treatment a drive phase gets.
                var tilt = electrode.TiltHalfTurns is null
                    ? Quantity.Si(0.0, Dimension.Dimensionless)
                    : TryQuantity(
                        electrode.TiltHalfTurns, $"{path}/tiltHalfTurns",
                        Dimension.Dimensionless, p, errors);

                if (tilt is null)
                {
                    return null;
                }

                var tiltAxis = electrode.TiltAxis switch
                {
                    null or "z" => CylinderAxis.Z,
                    "x" => CylinderAxis.X,
                    "y" => CylinderAxis.Y,
                    _ => (CylinderAxis?)null,
                };

                if (tiltAxis is null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/tiltAxis",
                        Constraint = "a tilt axis must be 'x', 'y' or 'z'",
                        Observed = new ObservedValue(0.0, electrode.TiltAxis ?? "(none)"),
                        Suggestion =
                            "'z' when omitted; the tilt is about that axis through the box's "
                            + "own center, in half turns",
                    });

                    return null;
                }

                // A tilt is stated as an angle, and an angle beyond a half turn describes a
                // box already describable the short way round. Refused rather than wrapped,
                // because a document meaning 0.05 and writing 5 has made a unit mistake -
                // and the whole point of half turns is that the unit is not guessable from
                // the number.
                if (Math.Abs(tilt.Value.SiValue) > 0.5)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/tiltHalfTurns",
                        Constraint =
                            $"box '{name}' declares a tilt of {tilt.Value.SiValue:G4} half "
                            + "turns, and every orientation is reachable within half a turn "
                            + "either way",
                        Observed = new ObservedValue(tilt.Value.SiValue, "1"),
                        Suggestion =
                            "half turns, not degrees or radians: 1.0 is half a turn, so a "
                            + "right angle is 0.5 and a 200 um convergence over 350 mm is "
                            + "1.8e-4",
                    });

                    return null;
                }

                return common with
                {
                    Shape = Electrode3DShape.Box,
                    MinX = minX.Value.SiValue,
                    MinY = minY.Value.SiValue,
                    MinZ = minZ.Value.SiValue,
                    MaxX = maxX.Value.SiValue,
                    MaxY = maxY.Value.SiValue,
                    MaxZ = maxZ.Value.SiValue,
                    TiltAxis = tiltAxis.Value,
                    TiltHalfTurns = tilt.Value.SiValue,
                };
            }

            case "sphere":
            case "cylinder":
            {
                // A TILT IS A BOX'S PROPERTY, AND IS REFUSED RATHER THAN DROPPED HERE.
                // The properties live on the shared electrode document, so a sphere or a
                // cylinder declaring one binds cleanly and the unrecognized-property
                // refusal never fires - leaving a document that validates, solves, and
                // answers a different question than the one it appears to ask. That is the
                // failure the strict key checking exists to prevent, reached through a
                // recognized key that is meaningless for this shape.
                if (electrode.TiltHalfTurns is not null || electrode.TiltAxis is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/{(electrode.TiltHalfTurns is not null ? "tiltHalfTurns" : "tiltAxis")}",
                        Constraint =
                            $"'{name}' is a {electrode.Shape} and only a box may be tilted",
                        Observed = new ObservedValue(0.0, electrode.Shape ?? "(none)"),
                        Suggestion =
                            "remove the tilt, or describe this electrode as a box - a sphere "
                            + "is unchanged by rotation and a cylinder is oriented by 'axis'",
                    });

                    return null;
                }

                var centerX = TryQuantity(electrode.CenterX, $"{path}/centerX", length, p, errors);
                var centerY = TryQuantity(electrode.CenterY, $"{path}/centerY", length, p, errors);
                var radius = TryQuantity(electrode.Radius, $"{path}/radius", length, p, errors);

                var centerZ = electrode.CenterZ is null
                    ? Quantity.Si(0.0, length)
                    : TryQuantity(electrode.CenterZ, $"{path}/centerZ", length, p, errors);

                if (centerX is null || centerY is null || centerZ is null || radius is null)
                {
                    return null;
                }

                if (radius.Value.SiValue <= 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/radius",
                        Constraint = $"'{name}' must have positive radius",
                        Observed = new ObservedValue(radius.Value.SiValue, "m"),
                        Suggestion = "supply a positive radius",
                    });

                    return null;
                }

                if (electrode.Shape == "sphere")
                {
                    return common with
                    {
                        Shape = Electrode3DShape.Sphere,
                        CenterX = centerX.Value.SiValue,
                        CenterY = centerY.Value.SiValue,
                        CenterZ = centerZ.Value.SiValue,
                        Radius = radius.Value.SiValue,
                    };
                }

                var lower = TryQuantity(electrode.Lower, $"{path}/lower", length, p, errors);
                var upper = TryQuantity(electrode.Upper, $"{path}/upper", length, p, errors);

                if (lower is null || upper is null)
                {
                    return null;
                }

                var axis = electrode.Axis switch
                {
                    null or "z" => CylinderAxis.Z,
                    "x" => CylinderAxis.X,
                    "y" => CylinderAxis.Y,
                    _ => (CylinderAxis?)null,
                };

                if (axis is null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/axis",
                        Constraint = "a cylinder axis must be 'x', 'y' or 'z'",
                        Observed = new ObservedValue(0.0, electrode.Axis ?? "(none)"),
                        Suggestion = "'z' when omitted; the center is then given as centerX and centerY",
                    });

                    return null;
                }

                if (upper.Value.SiValue <= lower.Value.SiValue)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = path,
                        Constraint = $"cylinder '{name}' must have upper above lower along its axis",
                        Observed = new ObservedValue(upper.Value.SiValue - lower.Value.SiValue, "m"),
                        Suggestion = "check the expressions that derive the ends",
                    });

                    return null;
                }

                return common with
                {
                    Shape = Electrode3DShape.Cylinder,
                    CenterX = centerX.Value.SiValue,
                    CenterY = centerY.Value.SiValue,
                    CenterZ = centerZ.Value.SiValue,
                    Radius = radius.Value.SiValue,
                    Axis = axis.Value,
                    Lower = lower.Value.SiValue,
                    Upper = upper.Value.SiValue,
                };
            }

            case "prism":
            {
                if (electrode.TiltHalfTurns is not null || electrode.TiltAxis is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/{(electrode.TiltHalfTurns is not null ? "tiltHalfTurns" : "tiltAxis")}",
                        Constraint = $"'{name}' is a prism and only a box may be tilted",
                        Observed = new ObservedValue(0.0, "prism"),
                        Suggestion = "a prism is oriented by 'axis' and shaped by its vertices; write the tilt into the outline",
                    });
                    return null;
                }

                var vertices = CompileVertices(electrode.Vertices, name, path, p, errors);
                var lower = TryQuantity(electrode.Lower, $"{path}/lower", length, p, errors);
                var upper = TryQuantity(electrode.Upper, $"{path}/upper", length, p, errors);

                if (vertices is null || lower is null || upper is null)
                {
                    return null;
                }

                var axis = electrode.Axis switch
                {
                    null or "z" => CylinderAxis.Z,
                    "x" => CylinderAxis.X,
                    "y" => CylinderAxis.Y,
                    _ => (CylinderAxis?)null,
                };

                if (axis is null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/axis",
                        Constraint = "a prism axis must be 'x', 'y' or 'z'",
                        Observed = new ObservedValue(0.0, electrode.Axis ?? "(none)"),
                        Suggestion = "'z' when omitted; the vertices are then (x, y)",
                    });
                    return null;
                }

                if (upper.Value.SiValue <= lower.Value.SiValue)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = path,
                        Constraint = $"prism '{name}' must have upper above lower along its axis",
                        Observed = new ObservedValue(upper.Value.SiValue - lower.Value.SiValue, "m"),
                        Suggestion = "check the expressions that derive the ends",
                    });
                    return null;
                }

                return common with
                {
                    Shape = Electrode3DShape.Prism,
                    Vertices = vertices,
                    Axis = axis.Value,
                    Lower = lower.Value.SiValue,
                    Upper = upper.Value.SiValue,
                };
            }

            case "revolve":
            {
                if (electrode.TiltHalfTurns is not null || electrode.TiltAxis is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/{(electrode.TiltHalfTurns is not null ? "tiltHalfTurns" : "tiltAxis")}",
                        Constraint = $"'{name}' is a revolve and only a box may be tilted",
                        Observed = new ObservedValue(0.0, "revolve"),
                        Suggestion =
                            "a revolve is oriented by 'axis' and swept by 'fromHalfTurns' and 'toHalfTurns'",
                    });

                    return null;
                }

                if (electrode.Lower is not null || electrode.Upper is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/{(electrode.Lower is not null ? "lower" : "upper")}",
                        Constraint =
                            $"'{name}' is a revolve, which is swept through an angle rather than extruded along a length",
                        Observed = new ObservedValue(0.0, "revolve"),
                        Suggestion =
                            "use 'fromHalfTurns' and 'toHalfTurns'; a profile extruded along a line is a 'prism'",
                    });

                    return null;
                }

                var vertices = CompileVertices(electrode.Vertices, name, path, p, errors);

                // Dimensionless, because a half turn is an angle expressed as a ratio - the
                // same reading the box tilt takes.
                var from = electrode.FromHalfTurns is null
                    ? Quantity.Si(0.0, Dimension.Dimensionless)
                    : TryQuantity(
                        electrode.FromHalfTurns, $"{path}/fromHalfTurns",
                        Dimension.Dimensionless, p, errors);

                var to = electrode.ToHalfTurns is null
                    ? Quantity.Si(2.0, Dimension.Dimensionless)
                    : TryQuantity(
                        electrode.ToHalfTurns, $"{path}/toHalfTurns",
                        Dimension.Dimensionless, p, errors);

                if (vertices is null || from is null || to is null)
                {
                    return null;
                }

                var axis = electrode.Axis switch
                {
                    null or "z" => CylinderAxis.Z,
                    "x" => CylinderAxis.X,
                    "y" => CylinderAxis.Y,
                    _ => (CylinderAxis?)null,
                };

                if (axis is null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/axis",
                        Constraint = "a revolve axis must be 'x', 'y' or 'z'",
                        Observed = new ObservedValue(0.0, electrode.Axis ?? "(none)"),
                        Suggestion = "'z' when omitted; the vertices are then (radius, z)",
                    });

                    return null;
                }

                // A PROFILE MAY NOT CROSS ITS OWN AXIS. Revolving a vertex at a negative
                // radius sweeps it back through the solid the positive side already made, so
                // the result overlaps itself and no signed distance describes it - the
                // surface would be inside the body. Refused rather than folded to the
                // absolute value, because a profile written across the axis is a mistake
                // about what the coordinates mean rather than a shape somebody wanted.
                if (vertices.Any(v => v.X < 0.0))
                {
                    var worst = vertices.Min(v => v.X);

                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/vertices",
                        Constraint =
                            $"revolve '{name}' has a vertex at a negative radius, and a profile revolved "
                            + "across its own axis sweeps a solid that overlaps itself",
                        Observed = new ObservedValue(worst, "m"),
                        Suggestion =
                            "the first vertex coordinate is the distance from the axis and the second the "
                            + "position along it; a profile straddling the axis is two electrodes, or a prism",
                    });

                    return null;
                }

                var sweep = Math.Abs(to.Value.SiValue - from.Value.SiValue);

                if (sweep <= 0.0 || sweep > 2.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = path,
                        Constraint =
                            $"revolve '{name}' must sweep more than nothing and no more than a full turn",
                        Observed = new ObservedValue(sweep, "half turns"),
                        Suggestion =
                            "two half turns is the whole ring; past that the solid would wrap over itself",
                    });

                    return null;
                }

                return common with
                {
                    Shape = Electrode3DShape.Revolve,
                    Vertices = vertices,
                    Axis = axis.Value,
                    FromHalfTurns = Math.Min(from.Value.SiValue, to.Value.SiValue),
                    ToHalfTurns = Math.Max(from.Value.SiValue, to.Value.SiValue),
                };
            }

            case "mesh":
                if (electrode.TiltHalfTurns is not null || electrode.TiltAxis is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/{(electrode.TiltHalfTurns is not null ? "tiltHalfTurns" : "tiltAxis")}",
                        Constraint = $"'{name}' is a mesh and only a box may be tilted",
                        Observed = new ObservedValue(0.0, "mesh"),
                        Suggestion = "turn a mesh with \"rotate\", a list of turns about the coordinate axes, and not with a box's tilt",
                    });
                    return null;
                }

                return CompileMesh(electrode, common, name, path, p, errors);

            default:
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/shape",
                    Constraint =
                        "an electrode shape must be 'box', 'sphere', 'cylinder', 'prism', 'revolve' or 'mesh'",
                    Observed = new ObservedValue(0.0, electrode.Shape ?? "(none)"),
                    Suggestion =
                        "a box is a plate or a housing, a cylinder is a rod or a tube, a sphere is a bead, "
                        + "a prism is any outline given a length, a revolve is one given a turn, "
                        + "a mesh is a part exported from CAD as an STL file",
                });

                return null;
        }
    }

    private static CompiledField? CompileSolved3D(
        SolvedField3DDocument? solve,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        IReadOnlyList<PhaseSurface> timeline,
        List<EinzelError> errors)
    {
        if (solve is null)
        {
            errors.Add(Missing(path, "a solved3d field needs a solve3d block",
                "give it a box, a cell size, and at least one electrode"));
            return null;
        }

        var length = Dimension.LengthDimension;

        var minX = TryQuantity(solve.MinX, $"{path}/minX", length, p, errors);
        var minY = TryQuantity(solve.MinY, $"{path}/minY", length, p, errors);
        var minZ = TryQuantity(solve.MinZ, $"{path}/minZ", length, p, errors);
        var maxX = TryQuantity(solve.MaxX, $"{path}/maxX", length, p, errors);
        var maxY = TryQuantity(solve.MaxY, $"{path}/maxY", length, p, errors);
        var maxZ = TryQuantity(solve.MaxZ, $"{path}/maxZ", length, p, errors);
        var cell = TryQuantity(solve.CellSize, $"{path}/cellSize", length, p, errors);

        if (minX is null || minY is null || minZ is null
            || maxX is null || maxY is null || maxZ is null || cell is null)
        {
            return null;
        }

        // FINITE FIRST. A literal is refused as non-finite when it is read, but a derived
        // bound or cell size is an expression's result, and the square root of a negative
        // ratio or a division by a parameter set to zero gives NaN or infinity. Every
        // comparison with NaN is false, so `max <= min` and `cell <= 0` below both let it
        // through - and the mesh arithmetic then threw from inside validation, which the CLI
        // can only report as a defect in the engine. An infinite cell size was quieter and
        // worse: it validated and solved on a three-node mesh.
        var nonFinite = false;

        foreach (var (name, bound) in new[]
        {
            ("minX", minX.Value), ("maxX", maxX.Value), ("minY", minY.Value),
            ("maxY", maxY.Value), ("minZ", minZ.Value), ("maxZ", maxZ.Value), ("cellSize", cell.Value),
        })
        {
            if (!double.IsFinite(bound.SiValue))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/{name}",
                    Constraint = "a solve domain bound and its cell size must be finite numbers",
                    Observed = new ObservedValue(bound.SiValue, "m"),
                    Suggestion =
                        "check the expression it is computed from: a division by a parameter set to "
                        + "zero, or the square root of a negative ratio, gives no number at all",
                });

                nonFinite = true;
            }
        }

        if (nonFinite)
        {
            return null;
        }

        // Finite bounds can still be an infinite extent apart - a subtraction of two very
        // large numbers of opposite sign overflows - and an infinite span is no more a mesh
        // than an infinite bound is.
        if (maxX.Value.SiValue <= minX.Value.SiValue
            || maxY.Value.SiValue <= minY.Value.SiValue
            || maxZ.Value.SiValue <= minZ.Value.SiValue
            || !double.IsFinite(maxX.Value.SiValue - minX.Value.SiValue)
            || !double.IsFinite(maxY.Value.SiValue - minY.Value.SiValue)
            || !double.IsFinite(maxZ.Value.SiValue - minZ.Value.SiValue))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = path,
                Constraint = "a solve domain must have positive, finite extent on every axis",
                Observed = new ObservedValue(maxX.Value.SiValue - minX.Value.SiValue, "m"),
                Suggestion = "check that each max exceeds its min",
            });

            return null;
        }

        if (cell.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/cellSize",
                Constraint = "a cell size must be positive",
                Observed = new ObservedValue(cell.Value.SiValue, "m"),
                Suggestion = "supply a positive spacing, for example {\"value\": 0.2, \"unit\": \"mm\"}",
            });

            return null;
        }

        // THE MESH IS ARITHMETIC ON THE DOCUMENT, so a mesh too large to solve is refused
        // here rather than discovered by the solver. It was discovered by the solver, and
        // late: the guard sat in the field constructor, a solve builds its conductor mask
        // first, and the refusal then arrived as an argument exception the CLI could only
        // call a defect in the engine - after `validate` had passed the model and `estimate`
        // had priced it. The same rounding rule and the same limit the grid uses, so the
        // three verbs cannot disagree. Accumulated rather than returned, so a document with
        // this and another mistake is told about both in one pass.
        var spanX = maxX.Value.SiValue - minX.Value.SiValue;
        var spanY = maxY.Value.SiValue - minY.Value.SiValue;
        var spanZ = maxZ.Value.SiValue - minZ.Value.SiValue;
        var (countX, countY, countZ) = VolumeMesh.Counts(spanX, spanY, spanZ, cell.Value.SiValue);

        if (VolumeMesh.Product(countX, countY, countZ) > VolumeMesh.MaximumNodes)
        {
            errors.Add(VolumeMesh.Refusal(
                $"{path}/cellSize",
                countX, countY, countZ,
                spanX, spanY, spanZ,
                cell.Value.SiValue,
                solve.CellSize?.Unit));
        }

        // Before the electrodes, because an electrode's taps name the generators they
        // are taps on. It read the other way round when a solve could only have one.
        var drives = Drives(solve.Drive, solve.Drives, path, p, errors);

        var electrodes = new List<CompiledElectrode3D>();
        var taken = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < (solve.Electrodes?.Count ?? 0); i++)
        {
            var before = electrodes.Count;
            Expand3D(solve.Electrodes![i], i, $"{path}/electrodes/{i}", drives, p, electrodes, errors);
            DistinctNames(electrodes.Skip(before).Select(e => e.Name), i, taken, $"{path}/electrodes", errors);
        }

        if (electrodes.Count == 0 && errors.Count == 0)
        {
            errors.Add(Missing($"{path}/electrodes",
                "a solved3d field needs at least one electrode",
                "add a box, a sphere or a cylinder"));
        }

        var stages = CompileStages3D(solve, timeline, electrodes, drives, errors);

        // The same refusal the plane path makes, and for the same reason: two conductors
        // in one place at two potentials is ill-posed, and the mask keeps whichever was
        // written last. Checked after expansion, because a repeated electrode only
        // overlaps itself once its copies exist - which is exactly the case this found
        // on its first run, a repeated drift stripe buried in the board behind it. And
        // after the stages, because what an electrode holds is what a stage changes.
        ElectrodeOverlap3D.Check(electrodes, stages, path, errors);

        if (drives.Count == 0 && electrodes.Any(e => e.IsDriven))
        {
            var driven = electrodes.First(e => e.IsDriven);

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/drive",
                Constraint =
                    $"electrode '{driven.Name}' declares a drive amplitude, but the solve declares no drive",
                Observed = new ObservedValue(driven.DriveAmplitude, "V"),
                Suggestion = "add a drive block with a frequency, or use 'potential' for a static electrode",
            });
        }

        if (errors.Count > 0)
        {
            return null;
        }

        // Six faces, each Dirichlet unless declared otherwise. A grounded box is the safe
        // default and is a third electrode; a document whose geometry is invariant along an
        // axis says so by declaring that axis's faces Neumann.
        //
        // THE SAME PARSER THE PLANE PATH USES. `Boundary` already reads exactly this
        // vocabulary, with the same error code and suggestion, and it accumulates rather
        // than returning on the first bad face - so a document with two wrong face names is
        // told about both in one pass instead of taking two rounds to fix.
        var faces = new[]
        {
            Boundary(solve.LowerXEdge, $"{path}/lowerXEdge", errors),
            Boundary(solve.UpperXEdge, $"{path}/upperXEdge", errors),
            Boundary(solve.LowerYEdge, $"{path}/lowerYEdge", errors),
            Boundary(solve.UpperYEdge, $"{path}/upperYEdge", errors),
            Boundary(solve.LowerZEdge, $"{path}/lowerZEdge", errors),
            Boundary(solve.UpperZEdge, $"{path}/upperZEdge", errors),
        };

        // Mirroring is optional, and a mid-plane outside the solved box is a mistake worth
        // naming: the reflected half would sit somewhere other than against the solved one.
        double? reflect = null;

        if (solve.ReflectAboutX is not null)
        {
            var plane = TryQuantity(solve.ReflectAboutX, $"{path}/reflectAboutX", length, p, errors);

            if (plane is null)
            {
                return null;
            }

            if (plane.Value.SiValue < minX.Value.SiValue || plane.Value.SiValue > maxX.Value.SiValue)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/reflectAboutX",
                    Constraint =
                        $"the mirror plane is at {plane.Value.SiValue:G6} m, outside the solved "
                        + $"box [{minX.Value.SiValue:G6}, {maxX.Value.SiValue:G6}] - the reflected "
                        + "half would not meet the solved one",
                    Observed = new ObservedValue(plane.Value.SiValue, "m"),
                    Suggestion =
                        "put it at the edge of the domain the half is solved over, usually maxX, "
                        + "and declare that face neumann so the plane is a symmetry plane",
                });

                return null;
            }

            reflect = plane.Value.SiValue;
        }

        return new CompiledField
        {
            Kind = CompiledFieldKind.Solved3D,
            Solve3D = new CompiledSolvedField3D
            {
                MinX = minX.Value.SiValue,
                MinY = minY.Value.SiValue,
                MinZ = minZ.Value.SiValue,
                MaxX = maxX.Value.SiValue,
                MaxY = maxY.Value.SiValue,
                MaxZ = maxZ.Value.SiValue,
                CellSize = cell.Value.SiValue,
                Tolerance = solve.Tolerance,
                Drives = drives,
                Stages = stages,
                Electrodes = electrodes,
                Faces = faces,
                ReflectAboutX = reflect,
            },
        };
    }

    /// <summary>This volume element's electrodes, as they stand during each phase.</summary>
    /// <remarks>
    /// The same timeline the plane elements get. A sequence is the instrument's, so a
    /// model mixing a cross-section and a volume switches both at the same instants and
    /// against the same parameter values.
    /// </remarks>
    private static List<CompiledStage3D> CompileStages3D(
        SolvedField3DDocument solve,
        IReadOnlyList<PhaseSurface> timeline,
        IReadOnlyList<CompiledElectrode3D> baseline,
        IReadOnlyList<CompiledDrive> drives,
        List<EinzelError> errors)
    {
        var stages = new List<CompiledStage3D>();

        if (timeline.Count == 0 || solve.Electrodes is not { } declaredElectrodes)
        {
            return stages;
        }

        foreach (var phase in timeline)
        {
            var electrodes = new List<CompiledElectrode3D>();

            for (var i = 0; i < declaredElectrodes.Count; i++)
            {
                Expand3D(
                    declaredElectrodes[i], i, $"{phase.Path}/electrodes/{i}", drives,
                    phase.Surface, electrodes, errors);
            }

            if (!SameGeometry3D(baseline, electrodes, phase.Name, phase.Path, errors))
            {
                continue;
            }

            List<CompiledElectrode3D>? endElectrodes = null;
            if (phase.EndSurface is not null && phase.MidSurface is not null)
            {
                endElectrodes = [];
                var midElectrodes = new List<CompiledElectrode3D>();
                var ignored = new List<EinzelError>();
                for (var i = 0; i < declaredElectrodes.Count; i++)
                {
                    Expand3D(declaredElectrodes[i], i, $"{phase.Path}/electrodes/{i}", drives, phase.EndSurface, endElectrodes, ignored);
                    Expand3D(declaredElectrodes[i], i, $"{phase.Path}/electrodes/{i}", drives, phase.MidSurface, midElectrodes, ignored);
                }

                if (!SameGeometry3D(baseline, endElectrodes, phase.Name, phase.Path, errors)
                    || !RampIsLinear(Excitations(electrodes), Excitations(midElectrodes), Excitations(endElectrodes), phase.Name, phase.Path, errors))
                {
                    continue;
                }
            }

            stages.Add(new CompiledStage3D(phase.Name, phase.DurationSeconds, electrodes) { EndElectrodes = endElectrodes });
        }

        return stages;
    }

    /// <summary>Whether two compiled electrodes are the same shape in the same place, holes included.</summary>
    /// <remarks>
    /// Every number that places metal: the shape's own, how a box is turned, how far an
    /// outline is swept, and each hole by the same test. A turn and a sweep were not
    /// compared before holes were added, so a stage that changed either passed.
    /// </remarks>
    private static bool SamePlace3D(CompiledElectrode3D a, CompiledElectrode3D b) => ElectrodePlacement.Same(a, b);

    /// <summary>Whether two compilations put the same metal in the same places.</summary>
    private static bool SameGeometry3D(
        IReadOnlyList<CompiledElectrode3D> baseline,
        List<CompiledElectrode3D> staged,
        string stage,
        string path,
        List<EinzelError> errors)
    {
        if (baseline.Count != staged.Count)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/set",
                Constraint =
                    $"stage '{stage}' changes how many electrodes there are, from {baseline.Count} to {staged.Count}",
                Observed = new ObservedValue(staged.Count, "electrodes"),
                Suggestion = "a stage may change what an electrode holds, not whether it exists",
            });

            return false;
        }

        for (var i = 0; i < baseline.Count; i++)
        {
            var a = baseline[i];
            var b = staged[i];

            var moved = !SamePlace3D(a, b);

            if (moved)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/set",
                    Constraint =
                        $"stage '{stage}' moves electrode '{a.Name}', and a sequence may only change "
                        + "what an electrode holds, not where it is",
                    Observed = new ObservedValue(0.0, a.Name),
                    Suggestion =
                        "set only the parameters that reach potentials, amplitudes and phases; a stage that "
                        + "moves metal would need its own solve and its own grid",
                });

                return false;
            }
        }

        return true;
    }

    private static CompiledField? CompileSolvedField(
        SolvedFieldDocument? solve,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        IReadOnlyList<PhaseSurface> timeline,
        List<EinzelError> errors)
    {
        if (solve is null)
        {
            errors.Add(Missing(path, "a solved field must declare its domain and electrodes",
                "add a \"solve\" object with bounds, cellSize, and electrodes"));
            return null;
        }

        var length = Dimension.LengthDimension;
        var minX = TryQuantity(solve.MinX, $"{path}/minX", length, p, errors);
        var minY = TryQuantity(solve.MinY, $"{path}/minY", length, p, errors);
        var maxX = TryQuantity(solve.MaxX, $"{path}/maxX", length, p, errors);
        var maxY = TryQuantity(solve.MaxY, $"{path}/maxY", length, p, errors);
        var cell = TryQuantity(solve.CellSize, $"{path}/cellSize", length, p, errors);

        if (minX is null || minY is null || maxX is null || maxY is null || cell is null)
        {
            return null;
        }

        // Finite bounds can still be an infinite extent apart - two very large numbers of
        // opposite sign overflow when subtracted - and an infinite span is no mesh; the plane's
        // rounding below would otherwise be asked to count the intervals across one.
        if (maxX.Value.SiValue <= minX.Value.SiValue
            || maxY.Value.SiValue <= minY.Value.SiValue
            || !double.IsFinite(maxX.Value.SiValue - minX.Value.SiValue)
            || !double.IsFinite(maxY.Value.SiValue - minY.Value.SiValue))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = path,
                Constraint = "the solve domain must have positive, finite extent in both directions",
                Suggestion = "check that maxX exceeds minX and maxY exceeds minY",
            });
            return null;
        }

        if (cell.Value.SiValue <= 0.0 || !double.IsFinite(cell.Value.SiValue))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/cellSize",
                Constraint = "the cell size must be a positive, finite length",
                Observed = new ObservedValue(cell.Value.SiValue, "m"),
                Suggestion = "about a thirtieth of the smallest feature is a reasonable start",
            });
            return null;
        }

        // The plane's own rounding and the volume's limit, refused here rather than as an
        // integer overflow in the builder: see PlaneMesh. Accumulated rather than returned, so
        // a document with this and another mistake hears about both.
        {
            var spanX = maxX.Value.SiValue - minX.Value.SiValue;
            var spanY = maxY.Value.SiValue - minY.Value.SiValue;
            var (countX, countY) = PlaneMesh.Counts(spanX, spanY, cell.Value.SiValue);

            if (PlaneMesh.Product(countX, countY) > VolumeMesh.MaximumNodes)
            {
                errors.Add(PlaneMesh.Refusal(
                    $"{path}/cellSize", spanX, spanY, cell.Value.SiValue, solve.CellSize?.Unit));
            }
        }

        if (solve.Electrodes is null || solve.Electrodes.Count == 0)
        {
            errors.Add(Missing($"{path}/electrodes", "a solved field needs at least one electrode",
                "add an electrode with a shape and a potential"));
            return null;
        }

        // Before the electrodes, because a tap names the generator it is on and the
        // name has to resolve to something.
        var drives = Drives(solve.Drive, solve.Drives, path, p, errors);

        var electrodes = new List<CompiledElectrode>();
        var taken = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < solve.Electrodes.Count; i++)
        {
            var before = electrodes.Count;
            Expand(solve.Electrodes[i], i, $"{path}/electrodes/{i}", drives, p, electrodes, errors);
            DistinctNames(electrodes.Skip(before).Select(e => e.Name), i, taken, $"{path}/electrodes", errors);
        }

        var reflect = solve.ReflectAboutX is null
            ? (double?)null
            : TryQuantity(solve.ReflectAboutX, $"{path}/reflectAboutX", length, p, errors)?.SiValue;

        var stages = CompileStages(solve, timeline, electrodes, drives, errors);

        // Two conductors in one place at two potentials is ill-posed, and the mask
        // keeps whichever was written last - so the solve would return the field of
        // a geometry nobody described. Checked after expansion, because a repeated
        // electrode only overlaps itself once its copies exist; and after the stages,
        // because what an electrode holds is what a stage changes.
        ElectrodeOverlap.Check(electrodes, stages, path, errors);

        var symmetry = Symmetry(solve.Symmetry, $"{path}/symmetry", errors);

        // Reported here, before the electrodes are compiled, so that a geometry which is
        // also invalid for some other reason cannot hide it. Burying a refusal behind an
        // unrelated one makes a document take two rounds to fix and gives no reason for
        // the second - the same mistake the region check made on a solved element.
        if (solve.TiltHalfTurns is not null && symmetry == SolveSymmetry.Cylindrical)
        {
            var declared = TryQuantity(
                solve.TiltHalfTurns, $"{path}/tiltHalfTurns", Dimension.Dimensionless, p, errors);
            if (declared is not null && declared.Value.SiValue != 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = "TILT_NOT_AVAILABLE",
                    Path = $"{path}/tiltHalfTurns",
                    Constraint = "an axisymmetric solve may not tilt its extrusion axis - it "
                        + "stands for a body of revolution about x, and tilting the half-plane "
                        + "about y does not rotate that body",
                    Observed = new ObservedValue(declared.Value.SiValue, "1"),
                    Suggestion = "use a translational cross-section, or tilt the electrodes",
                    Severity = ErrorSeverity.Error,
                });
            }
        }

        // The axis is at y = 0 and a radius cannot be negative. Refused rather
        // than folded, because a domain drawn across the axis is a different
        // intent from one drawn beside it and guessing which would be worse than
        // asking.
        if (symmetry == SolveSymmetry.Cylindrical && minY is { } radialFloor && radialFloor.SiValue < 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/minY",
                Constraint = "a cylindrical solve has y as the radius, so the domain cannot reach below zero",
                Observed = new ObservedValue(radialFloor.SiValue, "m"),
                Suggestion =
                    "set minY to 0 to include the axis, or to a positive radius for an annulus; "
                    + "x is the axis of rotation",
            });
        }

        var left = Boundary(solve.LeftEdge, $"{path}/leftEdge", errors);
        var right = Boundary(solve.RightEdge, $"{path}/rightEdge", errors);
        var bottom = Boundary(solve.BottomEdge, $"{path}/bottomEdge", errors);
        var top = Boundary(solve.TopEdge, $"{path}/topEdge", errors);

        // An amplitude with no generator behind it is a document that thinks it
        // declared RF and did not. Silence here is the expensive kind.
        if (drives.Count == 0 && electrodes.Any(e => e.IsDriven))
        {
            var driven = electrodes.First(e => e.IsDriven);

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/drive",
                Constraint =
                    $"electrode '{driven.Name}' declares a drive amplitude, but the solve declares no drive",
                Observed = new ObservedValue(driven.DriveAmplitude, "V"),
                Suggestion =
                    "add a drive block with a frequency, or remove the amplitude and use "
                    + "'potential' for a static electrode",
            });
        }

        if (errors.Count > 0)
        {
            return null;
        }

        // The extrusion-axis tilt. Refused on a cylindrical solve rather than ignored:
        // rotating a half-plane about y is not a rotation of the body it stands for, so a
        // document asking for it is asking for something that does not exist.
        var tilt = solve.TiltHalfTurns is null
            ? Quantity.Si(0.0, Dimension.Dimensionless)
            : TryQuantity(solve.TiltHalfTurns, $"{path}/tiltHalfTurns", Dimension.Dimensionless, p, errors);
        var tiltCenterX = solve.TiltCenterX is null
            ? Quantity.Si(0.5 * (minX.Value.SiValue + maxX.Value.SiValue), Dimension.LengthDimension)
            : TryQuantity(solve.TiltCenterX, $"{path}/tiltCenterX", Dimension.LengthDimension, p, errors);
        var tiltCenterZ = solve.TiltCenterZ is null
            ? Quantity.Si(0.0, Dimension.LengthDimension)
            : TryQuantity(solve.TiltCenterZ, $"{path}/tiltCenterZ", Dimension.LengthDimension, p, errors);

        if (tilt is null || tiltCenterX is null || tiltCenterZ is null)
        {
            return null;
        }

        if (errors.Count > 0)
        {
            return null;
        }

        return new CompiledField
        {
            Kind = CompiledFieldKind.Solved2D,
            Solve = new CompiledSolvedField
            {
                TiltHalfTurns = tilt.Value.SiValue,
                TiltCenterX = tiltCenterX.Value.SiValue,
                TiltCenterZ = tiltCenterZ.Value.SiValue,
                MinX = minX.Value.SiValue,
                MinY = minY.Value.SiValue,
                MaxX = maxX.Value.SiValue,
                MaxY = maxY.Value.SiValue,
                CellSize = cell.Value.SiValue,
                Symmetry = symmetry,
                Drives = drives,
                Stages = stages,
                LeftEdge = left,
                RightEdge = right,
                BottomEdge = bottom,
                TopEdge = top,
                Electrodes = electrodes,
                BoundaryIsDiscontinuous = solve.BoundaryIsDiscontinuous,
                Tolerance = solve.Tolerance,
                ReflectAboutX = reflect,
            },
        };
    }


    /// <summary>
    /// Every generator a solve declares, from either the singular or the plural form.
    /// </summary>
    /// <remarks>
    /// Both spellings exist because nearly every device has one drive and making it
    /// a list of one would be ceremony on every template. Declaring both is refused
    /// rather than merged: a document that says a geometry has one drive and also
    /// says it has three is not a document with a default to fall back on.
    /// </remarks>
    private static List<CompiledDrive> Drives(
        DriveDocument? single,
        IReadOnlyList<DriveDocument>? several,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (single is not null && several is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/drives",
                Constraint = "a solve declares either 'drive' or 'drives', not both",
                Suggestion = "keep 'drives' and move the single drive into it as the first entry, "
                    + "or delete 'drives' if one generator is all this geometry has",
            });

            return [];
        }

        if (single is not null)
        {
            var one = Drive(single, $"{path}/drive", p, errors);

            return one is null ? [] : [one];
        }

        if (several is null)
        {
            return [];
        }

        var compiled = new List<CompiledDrive>(several.Count);

        for (var k = 0; k < several.Count; k++)
        {
            var built = Drive(several[k], $"{path}/drives/{k}", p, errors);

            if (built is null)
            {
                continue;
            }

            var name = several[k].Name ?? string.Empty;

            if (name.Length == 0 && several.Count > 1)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/drives/{k}/name",
                    Constraint =
                        "every generator needs a name when a geometry declares more than one, "
                        + "because an electrode taps them by name",
                    Suggestion = "add a \"name\", for example \"main\" or \"excitation\"",
                });

                continue;
            }

            if (compiled.Exists(d => d.Name == name))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/drives/{k}/name",
                    Constraint = $"two generators are both called '{name}'",
                    Observed = new ObservedValue(k, "index"),
                    Suggestion = "give each generator a distinct name; an electrode taps them by "
                        + "name and a duplicate makes the tap ambiguous",
                });

                continue;
            }

            compiled.Add(built with { Name = name });
        }

        return compiled;
    }

    /// <summary>
    /// How one electrode is connected to the generators, from either spelling.
    /// </summary>
    /// <remarks>
    /// Read for every electrode whether or not the geometry declares a drive, so
    /// that an amplitude on a static solve is caught where it is written rather than
    /// silently ignored - which is the failure mode that makes someone spend an
    /// afternoon wondering why the RF is not doing anything.
    /// </remarks>
    private static List<CompiledTap> Taps(
        ITappedElectrode electrode,
        IReadOnlyList<CompiledDrive> drives,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (electrode.Taps is null)
        {
            var (amplitude, phase) = Tap(electrode, path, p, errors);

            return amplitude == 0.0 ? [] : [new CompiledTap(0, amplitude, phase)];
        }



        if (electrode.DriveAmplitude is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/taps",
                Constraint =
                    "an electrode declares either 'driveAmplitude' or 'taps', not both",
                Suggestion = "move the amplitude and phase into the first tap, or delete 'taps' "
                    + "if this electrode is fed by one generator",
            });

            return [];
        }

        var taps = new List<CompiledTap>(electrode.Taps.Count);

        for (var k = 0; k < electrode.Taps.Count; k++)
        {
            var tap = electrode.Taps[k];
            var at = $"{path}/taps/{k}";

            var index = 0;

            if (tap.Drive is { } named)
            {
                index = -1;

                for (var d = 0; d < drives.Count; d++)
                {
                    if (string.Equals(drives[d].Name, named, StringComparison.Ordinal))
                    {
                        index = d;
                        break;
                    }
                }

                if (index < 0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{at}/drive",
                        Constraint = $"no generator is called '{named}'",
                        Observed = new ObservedValue(drives.Count, "declared generator(s)"),
                        Suggestion = drives.Count == 0
                            ? "declare a 'drives' block naming the generators before tapping one"
                            : "the declared generators are: "
                                + string.Join(", ", drives.Select(d => $"'{d.Name}'")),
                    });

                    continue;
                }
            }
            else if (drives.Count > 1)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/drive",
                    Constraint =
                        $"this geometry declares {drives.Count} generators, so a tap must name "
                        + "which one it is on",
                    Suggestion = "add \"drive\": with one of "
                        + string.Join(", ", drives.Select(d => $"'{d.Name}'")),
                });

                continue;
            }

            var amplitude = tap.Amplitude is null
                ? 0.0
                : TryQuantity(
                    tap.Amplitude, $"{at}/amplitude",
                    Dimension.ElectricPotential, p, errors)?.SiValue ?? 0.0;

            if (amplitude == 0.0)
            {
                // A tap of zero volts is a wire that carries nothing. Dropped rather
                // than refused, because a template that ramps an amplitude over a
                // repeat index will legitimately produce one at the ends.
                continue;
            }

            taps.Add(new CompiledTap(index, amplitude, Phase(tap.Phase, $"{at}/phase", p, errors)));
        }

        return taps;
    }

    /// <summary>How one electrode taps the drive: amplitude and phase.</summary>
    /// <remarks>
    /// Read for every electrode whether or not the geometry declares a drive, so
    /// that an amplitude on a static solve is caught where it is written rather
    /// than silently ignored - which is the failure mode that makes someone spend
    /// an afternoon wondering why the RF is not doing anything.
    /// </remarks>
    private static (double Amplitude, double Phase) Tap(
        ITappedElectrode electrode,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var amplitude = electrode.DriveAmplitude is null
            ? 0.0
            : TryQuantity(
                electrode.DriveAmplitude, $"{path}/driveAmplitude",
                Dimension.ElectricPotential, p, errors)?.SiValue ?? 0.0;

        return (amplitude, Phase(electrode.DrivePhase, $"{path}/drivePhase", p, errors));
    }

    /// <summary>
    /// A drive phase, as a fraction of a cycle, resolved through the parameters.
    /// </summary>
    /// <remarks>
    /// Dimensionless, because a fraction of a cycle is. That makes it one of the
    /// few places a bare number is legitimate, and the units grammar already treats
    /// "1" as the dimensionless unit - so an expression over the repeat index reads
    /// as <c>{"expression": "ring / ringsPerWave"}</c> with no unit to argue about.
    /// </remarks>
    private static double Phase(
        QuantityValue? declared,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (declared is null)
        {
            return 0.0;
        }

        var resolved = TryQuantity(declared, path, Dimension.Dimensionless, p, errors);

        if (resolved is null)
        {
            return 0.0;
        }

        var phase = resolved.Value.SiValue;

        if (!double.IsFinite(phase))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = path,
                Constraint = "a drive phase is a fraction of a cycle and must be finite",
                Observed = new ObservedValue(phase, "1"),
                Suggestion = "use 0 for in phase and 0.5 for antiphase",
            });
        }

        return phase;
    }

    private static CompiledDrive? Drive(
        DriveDocument? drive,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (drive is null)
        {
            return null;
        }

        var frequency = TryQuantity(drive.Frequency, $"{path}/frequency", Dimension.Frequency, p, errors);

        if (frequency is null)
        {
            return null;
        }

        if (frequency.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/frequency",
                Constraint = "a drive frequency must be positive",
                Observed = new ObservedValue(frequency.Value.SiValue, "Hz"),
                Suggestion = "supply a positive frequency, for example {\"value\": 1, \"unit\": \"MHz\"}",
            });

            return null;
        }

        var waveform = drive.Waveform switch
        {
            null or "sinusoid" => DriveWaveform.Sinusoid,
            "rectangular" => DriveWaveform.Rectangular,
            _ => (DriveWaveform?)null,
        };

        if (waveform is null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/waveform",
                Constraint = "a drive waveform must be 'sinusoid' or 'rectangular'",
                Observed = new ObservedValue(0.0, drive.Waveform ?? "(none)"),
                Suggestion =
                    "'sinusoid' is what a resonant circuit produces and gives the Mathieu equation; "
                    + "'rectangular' is what a switching supply produces and gives Meissner's",
            });

            return null;
        }

        var duty = drive.DutyCycle ?? 0.5;

        if (duty is <= 0.0 or >= 1.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/dutyCycle",
                Constraint = "a duty cycle is the fraction of a cycle spent high, strictly between 0 and 1",
                Observed = new ObservedValue(duty, "1"),
                Suggestion = "0.5 is a balanced square wave; 0.61 is a typical digital mass-filter setting",
            });

            return null;
        }

        return new CompiledDrive(frequency.Value.SiValue, waveform.Value, duty);
    }

    private static SolveSymmetry Symmetry(string? declared, string path, List<EinzelError> errors)
    {
        switch (declared)
        {
            case null or "translational":
                return SolveSymmetry.Translational;

            case "cylindrical":
                return SolveSymmetry.Cylindrical;

            default:
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = path,
                    Constraint = "a solve symmetry must be 'translational' or 'cylindrical'",
                    Observed = new ObservedValue(0.0, declared),
                    Suggestion =
                        "'translational' extrudes the cross-section along the third axis and is the "
                        + "default; 'cylindrical' rotates it about the x axis, with y as the radius",
                });

                return SolveSymmetry.Translational;
        }
    }

    private static BoundaryKind Boundary(string? declared, string path, List<EinzelError> errors)
    {
        switch (declared)
        {
            case null or "dirichlet":
                return BoundaryKind.Dirichlet;

            case "neumann":
                return BoundaryKind.Neumann;

            default:
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = path,
                    Constraint = "an edge condition must be 'dirichlet' or 'neumann'",
                    Observed = new ObservedValue(0.0, declared),
                    Suggestion = "'neumann' is a symmetry plane; omit the field for 'dirichlet'",
                });
                return BoundaryKind.Dirichlet;
        }
    }

    /// <summary>
    /// Compiles one declared electrode into the electrodes it stands for.
    /// </summary>
    /// <remarks>
    /// One, unless it declares a repeat, in which case the index is bound as an
    /// ordinary parameter and every expression on the electrode sees it. That is
    /// what keeps a stack of two hundred rings a parametric document rather than a
    /// generated one: the placements are still expressions, so a sweep can still
    /// move them. <paramref name="position"/> is where the declaration sits in its
    /// solve's list, which is what an unnamed electrode is called after.
    /// </remarks>
    private static void Expand(
        ElectrodeDocument declared,
        int position,
        string path,
        IReadOnlyList<CompiledDrive> drives,
        IReadOnlyDictionary<string, Quantity> p,
        List<CompiledElectrode> into,
        List<EinzelError> errors)
    {
        var name = ElectrodeName(declared.Name, position);

        if (declared.Repeat is not { } repeat)
        {
            var single = CompileElectrode(declared, name, path, drives, p, errors);

            if (single is not null && WithPlaneHoles(single, declared, path, p, errors) is { } cut)
            {
                into.Add(cut with { Transparent = declared.Transparent });
            }

            return;
        }

        var count = TryQuantity(repeat.Count, $"{path}/repeat/count", Dimension.Dimensionless, p, errors);

        if (count is null)
        {
            return;
        }

        var copies = (int)Math.Round(count.Value.SiValue);

        if (copies < 1 || Math.Abs(count.Value.SiValue - copies) > 1e-9)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/repeat/count",
                Constraint = "a repeat count must be a whole number of at least one",
                Observed = new ObservedValue(count.Value.SiValue, "1"),
                Suggestion = "use a parameter that evaluates to a whole number, for example 24",
            });

            return;
        }

        var index = repeat.Index ?? "index";

        if (p.ContainsKey(index))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/repeat/index",
                Constraint = $"'{index}' is already a declared parameter, and binding it here would shadow it",
                Observed = new ObservedValue(0.0, index),
                Suggestion = "choose another index name, such as 'ring' or 'plate'",
            });

            return;
        }

        for (var k = 0; k < copies; k++)
        {
            var scoped = new Dictionary<string, Quantity>(p, StringComparer.Ordinal)
            {
                [index] = Quantity.Si(k, Dimension.Dimensionless),
            };

            // Named by position so a loss itemization, a channel report or an error
            // says which one - "ring-17" rather than "ring", seventeen times.
            var copy = CompileElectrode(
                declared with { Repeat = null },
                $"{name}-{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                $"{path}/repeat/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                drives,
                scoped,
                errors);

            if (copy is not null
                && WithPlaneHoles(
                    copy,
                    declared,
                    $"{path}/repeat/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                    scoped,
                    errors) is { } cut)
            {
                into.Add(cut with { Transparent = declared.Transparent });
            }
        }
    }

    /// <summary>The shapes a hole in a cross-section electrode may be.</summary>
    private static readonly string[] PlaneHoleShapes = ["rectangle", "disk"];

    /// <summary>Compiles the shapes cut out of a cross-section electrode and attaches them.</summary>
    /// <returns>The electrode with its holes, or null when a hole was refused.</returns>
    /// <remarks>
    /// The cross-section's half of the volume electrode's holes, held to the same things: a
    /// hole is compiled as the electrode of the same shape would be, so its bounds and radius
    /// are checked by the code that checks an electrode's; it is one of the convex shapes;
    /// it has an inside, which a rectangle of no width does not; and it reaches the electrode
    /// it is cut from, since a hole clear of its electrode cuts nothing and is a slip in a
    /// placement far more often than an intention.
    /// </remarks>
    private static CompiledElectrode? WithPlaneHoles(
        CompiledElectrode electrode,
        ElectrodeDocument declared,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (declared.Subtract is not { Count: > 0 } subtract)
        {
            return electrode;
        }

        if (electrode.Shape == ElectrodeShape.EdgeProfile)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/subtract",
                Constraint =
                    $"'{electrode.Name}' is an edge profile, which is the edge of its solve and has no "
                    + "metal to cut a shape out of",
                Suggestion = "remove 'subtract', or write the conductor as a rectangle, a disk or a polygon",
            });

            return null;
        }

        var holes = new List<CompiledElectrode>(subtract.Count);
        var bounds = PlaneBounds(electrode);
        var refused = false;

        for (var i = 0; i < subtract.Count; i++)
        {
            var hole = subtract[i];
            var at = $"{path}/subtract/{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

            if (hole.Shape is null || !PlaneHoleShapes.Contains(hole.Shape, StringComparer.Ordinal))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/shape",
                    Constraint =
                        $"a shape cut out of electrode '{electrode.Name}' is a rectangle or a disk, "
                        + $"and this one is {(hole.Shape is null ? "not given" : $"'{hole.Shape}'")}",
                    Suggestion = LegacySpelling.ModelValueNow("shape", hole.Shape) is { } holeNow
                        ? LegacySpelling.RespelledValueAdvice(hole.Shape!, holeNow)
                        : "use \"rectangle\" or \"disk\"; a cut-out of another outline that opens on a face "
                            + "is written into the electrode's own polygon",
                });

                refused = true;
                continue;
            }

            var compiled = CompileElectrode(
                new ElectrodeDocument
                {
                    Shape = hole.Shape,
                    MinX = hole.MinX, MinY = hole.MinY, MaxX = hole.MaxX, MaxY = hole.MaxY,
                    CenterX = hole.CenterX, CenterY = hole.CenterY, Radius = hole.Radius,
                    Potential = new QuantityValue(0.0, "V"),
                },
                $"{electrode.Name} hole {i.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                at,
                [],
                p,
                errors);

            if (compiled is null)
            {
                refused = true;
                continue;
            }

            var cut = PlaneBounds(compiled);

            // A rectangle of no width is a line, which as an electrode is a thin plate and as
            // a hole is nothing.
            if (cut.MaxX <= cut.MinX || cut.MaxY <= cut.MinY)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = at,
                    Constraint =
                        $"this shape is cut out of electrode '{electrode.Name}' and has no inside: "
                        + "it is no wider than a line, so it cuts nothing",
                    Observed = new ObservedValue(
                        Math.Min(cut.MaxX - cut.MinX, cut.MaxY - cut.MinY), "m"),
                    Suggestion = "give the hole a width and a height, or remove it",
                });

                refused = true;
                continue;
            }

            if (cut.MinX > bounds.MaxX || cut.MaxX < bounds.MinX
                || cut.MinY > bounds.MaxY || cut.MaxY < bounds.MinY)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = at,
                    Constraint =
                        $"this shape is cut out of electrode '{electrode.Name}' and does not reach it: "
                        + "the two do not overlap along at least one axis, so it cuts nothing",
                    Suggestion = "check the hole's placement against the electrode's, or remove it",
                });

                refused = true;
                continue;
            }

            holes.Add(compiled);
        }

        return refused ? null : electrode with { Holes = holes };
    }

    /// <summary>The box round a cross-section electrode that has an inside.</summary>
    private static (double MinX, double MinY, double MaxX, double MaxY) PlaneBounds(CompiledElectrode electrode) =>
        electrode.Shape == ElectrodeShape.Disk
            ? (electrode.CenterX - electrode.Radius, electrode.CenterY - electrode.Radius,
                electrode.CenterX + electrode.Radius, electrode.CenterY + electrode.Radius)
            : (electrode.MinX, electrode.MinY, electrode.MaxX, electrode.MaxY);

    /// <summary>Whether two compiled cross-section shapes are the same shape in the same place.</summary>
    private static bool SamePlace(CompiledElectrode a, CompiledElectrode b) => ElectrodePlacement.Same(a, b);

    /// <summary>What an electrode is called: its own name, or one made from its position.</summary>
    /// <remarks>
    /// <para>
    /// <b>A name is an electrode's identity within its solve, so an unnamed one cannot share
    /// a default.</b> Every unnamed electrode used to be called <c>electrode</c>. A driven or
    /// sequenced geometry builds its channels from a map keyed by name, so two unnamed plates
    /// at +2 V and -2 V became one entry holding -2 V and were solved at the same potential:
    /// the deflector they make was switched off, on a model that validated, solved and
    /// converged. A static geometry was right only because it builds its mask electrode by
    /// electrode; an ion lost on either plate was still reported as striking one surface.
    /// </para>
    /// <para>
    /// After the position in the list rather than a counter of unnamed ones, so the name
    /// matches the path an error gives (<c>electrode-3</c> is <c>/electrodes/3</c>) and does
    /// not change when another electrode gains or loses a name.
    /// </para>
    /// </remarks>
    private static string ElectrodeName(string? declared, int position) =>
        declared ?? $"electrode-{position.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Refuses a name already taken in this solve by an earlier declaration.
    /// </summary>
    /// <param name="names">What declaration <paramref name="position"/> compiled to, its repeat copies included.</param>
    /// <param name="position">Where that declaration sits in the solve's list.</param>
    /// <param name="taken">Every name compiled so far, and the declaration it came from.</param>
    /// <param name="path">The solve's electrode list, for an error path (AGT-3).</param>
    /// <param name="errors">Where a refusal goes.</param>
    /// <remarks>
    /// <para>
    /// <b>Within one solve, not across the model.</b> Two field elements may declare the same
    /// metal - the Astral's two mirror solves each carry all twenty-two boards, one holding
    /// the near mirror's potentials and one the far's - and there a shared name is right,
    /// because it is one conductor and an ion striking it struck one surface. The channels
    /// are built per solve, so it is only within one that a shared name changes a field.
    /// </para>
    /// <para>
    /// Refused for a static geometry too, although its field is right: ACC-5 itemizes losses
    /// by name, so two plates sharing one are reported as one surface, and a static model
    /// would otherwise change from valid to wrong the day somebody drives it.
    /// </para>
    /// <para>
    /// One complaint per pair of declarations however many of their names collide, so two
    /// repeated rings of two hundred sharing a base name read as one mistake rather than two
    /// hundred.
    /// </para>
    /// </remarks>
    private static void DistinctNames(
        IEnumerable<string> names,
        int position,
        Dictionary<string, int> taken,
        string path,
        List<EinzelError> errors)
    {
        var collisions = new Dictionary<int, (string First, int Count)>();

        foreach (var name in names)
        {
            if (taken.TryGetValue(name, out var earlier))
            {
                collisions[earlier] = collisions.TryGetValue(earlier, out var seen)
                    ? (seen.First, seen.Count + 1)
                    : (name, 1);

                continue;
            }

            taken[name] = position;
        }

        foreach (var (earlier, (first, count)) in collisions)
        {
            var more = count > 1
                ? $", and {(count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} more of their names collide"
                : string.Empty;

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/{position.ToString(System.Globalization.CultureInfo.InvariantCulture)}/name",
                Constraint =
                    $"electrodes {earlier.ToString(System.Globalization.CultureInfo.InvariantCulture)} and "
                    + $"{position.ToString(System.Globalization.CultureInfo.InvariantCulture)} in this solve are "
                    + $"both called '{first}'{more}. A name is what identifies an electrode in a solve: a "
                    + "driven or sequenced geometry builds its channels from it, so the two would be solved "
                    + "holding the same potential, and an ion lost on either would be reported as one surface",
                Observed = new ObservedValue(earlier, "index"),
                Suggestion =
                    "give each a distinct name. An unnamed electrode is called 'electrode-N' after its "
                    + "place in the list, and the copies of a repeated one 'name-0', 'name-1' and so on",
            });
        }
    }

    /// <summary>Compiles one electrode, its repeat already applied.</summary>
    /// <remarks>
    /// The name is handed in rather than read from the declaration, so that
    /// <see cref="ElectrodeName"/> is the one place an unnamed electrode is named.
    /// </remarks>
    private static CompiledElectrode? CompileElectrode(
        ElectrodeDocument electrode,
        string name,
        string path,
        IReadOnlyList<CompiledDrive> drives,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var length = Dimension.LengthDimension;
        var volt = Dimension.ElectricPotential;

        switch (electrode.Shape)
        {
            case "rectangle":
            {
                var minX = TryQuantity(electrode.MinX, $"{path}/minX", length, p, errors);
                var minY = TryQuantity(electrode.MinY, $"{path}/minY", length, p, errors);
                var maxX = TryQuantity(electrode.MaxX, $"{path}/maxX", length, p, errors);
                var maxY = TryQuantity(electrode.MaxY, $"{path}/maxY", length, p, errors);
                var potential = TryQuantity(electrode.Potential, $"{path}/potential", volt, p, errors);
                var taps = Taps(electrode, drives, path, p, errors);

                if (minX is null || minY is null || maxX is null || maxY is null || potential is null)
                {
                    return null;
                }

                // An inverted rectangle is not an empty electrode, it is a
                // disappeared one: the rasterizer walks from a higher index to a
                // lower one, marks nothing, and the solve proceeds as though the
                // electrode were never declared. That is reachable from ordinary
                // parameter arithmetic - a derived half-width that goes negative
                // when a gap grows past a radius - so it is exactly the kind of
                // silent geometry failure a tolerance sweep would attribute to
                // physics. The disk case has always rejected a non-positive
                // radius; this is the same check for the other primitive.
                //
                // Equality is allowed. A rectangle of zero extent in one axis is a
                // line segment, which is how an infinitely thin plate is written -
                // the mirror template's cap is one - and cut cells resolve it
                // exactly. Only min strictly greater than max is nonsense.
                if (minX.Value.SiValue > maxX.Value.SiValue
                    || minY.Value.SiValue > maxY.Value.SiValue)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = path,
                        Constraint =
                            $"rectangle '{name}' is inverted: it needs minX <= maxX and minY <= maxY, "
                            + "and an inverted one vanishes from the solve rather than failing",
                        Observed = new ObservedValue(
                            maxX.Value.SiValue - minX.Value.SiValue,
                            "m of width, by "
                            + (maxY.Value.SiValue - minY.Value.SiValue).ToString(
                                "G6", System.Globalization.CultureInfo.InvariantCulture)
                            + " m of height"),
                        Suggestion =
                            "check the expressions that derive the bounds; a derived half-width "
                            + "can go negative when one parameter grows past another",
                    });

                    return null;
                }

                return new CompiledElectrode
                    {
                        Name = name,
                        Shape = ElectrodeShape.Rectangle,
                        MinX = minX.Value.SiValue,
                        MinY = minY.Value.SiValue,
                        MaxX = maxX.Value.SiValue,
                        MaxY = maxY.Value.SiValue,
                        Potential = potential.Value.SiValue,
                        Taps = taps,
                    };
            }

            case "disk":
            {
                var centerX = TryQuantity(electrode.CenterX, $"{path}/centerX", length, p, errors);
                var centerY = TryQuantity(electrode.CenterY, $"{path}/centerY", length, p, errors);
                var radius = TryQuantity(electrode.Radius, $"{path}/radius", length, p, errors);
                var potential = TryQuantity(electrode.Potential, $"{path}/potential", volt, p, errors);
                var taps = Taps(electrode, drives, path, p, errors);

                if (centerX is null || centerY is null || radius is null || potential is null)
                {
                    return null;
                }

                if (radius.Value.SiValue <= 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/radius",
                        Constraint = "a disk electrode must have positive radius",
                        Observed = new ObservedValue(radius.Value.SiValue, "m"),
                        Suggestion = "supply a positive radius",
                    });
                    return null;
                }

                return new CompiledElectrode
                {
                    Name = name,
                    Shape = ElectrodeShape.Disk,
                    CenterX = centerX.Value.SiValue,
                    CenterY = centerY.Value.SiValue,
                    Radius = radius.Value.SiValue,
                    Potential = potential.Value.SiValue,
                    Taps = taps,
                };
            }

            case "polygon":
            {
                var potential = TryQuantity(electrode.Potential, $"{path}/potential", volt, p, errors);
                var taps = Taps(electrode, drives, path, p, errors);

                var vertices = CompileVertices(electrode.Vertices, name, path, p, errors);

                if (vertices is null || potential is null)
                {
                    return null;
                }

                return new CompiledElectrode
                {
                    Name = name,
                    Shape = ElectrodeShape.Polygon,
                    Vertices = vertices,
                    MinX = vertices.Min(v => v.X),
                    MinY = vertices.Min(v => v.Y),
                    MaxX = vertices.Max(v => v.X),
                    MaxY = vertices.Max(v => v.Y),
                    Potential = potential.Value.SiValue,
                    Taps = taps,
                };
            }

            case "edgeProfile":
            {
                if (electrode.Profile is null || electrode.Profile.Count < 2)
                {
                    errors.Add(Missing($"{path}/profile",
                        "an edge profile needs at least two points to interpolate between",
                        "add a list of {at, potential} pairs"));
                    return null;
                }

                var edge = electrode.Edge switch
                {
                    "left" => GridEdge.Left,
                    "right" => GridEdge.Right,
                    "bottom" => GridEdge.Bottom,
                    "top" => GridEdge.Top,
                    _ => (GridEdge?)null,
                };

                if (edge is null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{path}/edge",
                        Constraint = "an edge profile must name one of: left, right, bottom, top",
                        Observed = new ObservedValue(0.0, electrode.Edge ?? "null"),
                        Suggestion = "'top' and 'bottom' are the facing boards of a planar geometry",
                    });
                    return null;
                }

                var points = new List<(double At, double Potential)>(electrode.Profile.Count);

                for (var k = 0; k < electrode.Profile.Count; k++)
                {
                    var at = TryQuantity(electrode.Profile[k].At, $"{path}/profile/{k}/at", length, p, errors);
                    var potential = TryQuantity(
                        electrode.Profile[k].Potential, $"{path}/profile/{k}/potential", volt, p, errors);

                    if (at is not null && potential is not null)
                    {
                        points.Add((at.Value.SiValue, potential.Value.SiValue));
                    }
                }

                if (points.Count != electrode.Profile.Count)
                {
                    return null;
                }

                points.Sort((a, b) => a.At.CompareTo(b.At));

                return new CompiledElectrode
                {
                    Name = name,
                    Shape = ElectrodeShape.EdgeProfile,
                    Edge = edge.Value,
                    Profile = points,
                };
            }

            default:
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/shape",
                    Constraint = "an electrode must declare one of: rectangle, disk, polygon, edgeProfile",
                    Observed = new ObservedValue(0.0, electrode.Shape ?? "null"),
                    Suggestion = LegacySpelling.ModelValueNow("shape", electrode.Shape) is { } now
                        ? LegacySpelling.RespelledValueAdvice(electrode.Shape!, now)
                        : "'disk' is a round rod in cross-section, 'polygon' is any other outline, 'edgeProfile' is a printed board",
                });
                return null;
        }
    }

    /// <summary>
    /// Compiles a declared outline - single vertices and runs - into distinct vertices in
    /// meters, refusing what would vanish or be ambiguous in a solve. Shared by the polygon
    /// and the prism, which are the same outline with and without a length.
    /// </summary>
    private static List<(double X, double Y)>? CompileVertices(
        IReadOnlyList<VertexDocument>? declared,
        string name,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var length = Dimension.LengthDimension;
        if (declared is null || declared.Count == 0)
        {
            errors.Add(Missing($"{path}/vertices",
                "a polygon needs at least three vertices to enclose anything",
                "add a list of {x, y} vertices in order round the outline"));
            return null;
        }

        var vertices = new List<(double X, double Y)>(declared.Count);
        var complete = true;
        for (var k = 0; k < declared.Count; k++)
        {
            var declaredVertex = declared[k];
            var vertexPath = $"{path}/vertices/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

            if (declaredVertex.Count is null)
            {
                var vx = TryQuantity(declaredVertex.X, $"{vertexPath}/x", length, p, errors);
                var vy = TryQuantity(declaredVertex.Y, $"{vertexPath}/y", length, p, errors);
                if (vx is not null && vy is not null)
                {
                    vertices.Add((vx.Value.SiValue, vy.Value.SiValue));
                }
                else
                {
                    complete = false;
                }

                continue;
            }

            // A run: the same pair of expressions evaluated with an index bound
            // from zero to count - 1. This is how a curved face is written -
            // the hyperbola of a quadrupole rod is one run of twenty-five points
            // rather than twenty-five copies of the same formula - and it is the
            // repeat mechanism's idea applied inside one electrode.
            var count = TryQuantity(declaredVertex.Count, $"{vertexPath}/count", Dimension.Dimensionless, p, errors);
            if (count is null)
            {
                complete = false;
                continue;
            }

            var points = (int)Math.Round(count.Value.SiValue);
            if (points < 2 || Math.Abs(count.Value.SiValue - points) > 1e-9)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{vertexPath}/count",
                    Constraint = "a vertex run needs a whole count of at least two",
                    Observed = new ObservedValue(count.Value.SiValue, "1"),
                    Suggestion = "a run of one point is a point - write it without a count",
                });
                complete = false;
                continue;
            }

            var index = declaredVertex.Index ?? "index";
            if (p.ContainsKey(index))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{vertexPath}/index",
                    Constraint = $"'{index}' is already a declared parameter, and binding it here would shadow it",
                    Observed = new ObservedValue(0.0, index),
                    Suggestion = "choose another index name, such as 'k' or 'point'",
                });
                complete = false;
                continue;
            }

            for (var i = 0; i < points; i++)
            {
                var scoped = new Dictionary<string, Quantity>(p, StringComparer.Ordinal)
                {
                    [index] = Quantity.Si(i, Dimension.Dimensionless),
                };
                var vx = TryQuantity(declaredVertex.X, $"{vertexPath}/x", length, scoped, errors);
                var vy = TryQuantity(declaredVertex.Y, $"{vertexPath}/y", length, scoped, errors);
                if (vx is null || vy is null)
                {
                    // One report per run rather than one per point: the same
                    // expression fails the same way at every index.
                    complete = false;
                    break;
                }

                vertices.Add((vx.Value.SiValue, vy.Value.SiValue));
            }
        }

        if (!complete)
        {
            return null;
        }

        if (vertices.Count < 3)
        {
            errors.Add(Missing($"{path}/vertices",
                "a polygon needs at least three vertices to enclose anything",
                "add a list of {x, y} vertices in order round the outline"));
            return null;
        }

        // Consecutive vertices in the same place are merged. A parametric outline
        // produces them whenever a feature collapses - a slot of zero height puts
        // the channel's two corners on one point - exactly as a rectangle of zero
        // extent is a legitimate infinitely thin plate. A zero-length edge is
        // harmless to the signed distance (it is a point) and to the crossing test
        // (its determinant is zero and it is skipped), so nothing downstream
        // needs it gone; it is removed so the vertex count below means distinct
        // vertices.
        for (var k = vertices.Count - 1; k >= 0 && vertices.Count > 1; k--)
        {
            var next = vertices[(k + 1) % vertices.Count];
            if (vertices[k].X == next.X && vertices[k].Y == next.Y)
            {
                vertices.RemoveAt(k);
            }
        }

        if (vertices.Count < 3)
        {
            errors.Add(Missing($"{path}/vertices",
                "a polygon needs at least three distinct vertices to enclose anything",
                "add a list of {x, y} vertices in order round the outline"));
            return null;
        }

        // Zero area is a polygon that has collapsed to a line: it fixes no
        // node and cuts no link, so it vanishes from the solve exactly as an
        // inverted rectangle does.
        var twiceArea = 0.0;
        for (var k = 0; k < vertices.Count; k++)
        {
            var a = vertices[k];
            var b = vertices[(k + 1) % vertices.Count];
            twiceArea += (a.X * b.Y) - (b.X * a.Y);
        }

        if (twiceArea == 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/vertices",
                Constraint = $"polygon '{name}' encloses no area, and a polygon with no area vanishes from the solve rather than failing",
                Observed = new ObservedValue(0.0, "m^2"),
                Suggestion = "check the expressions that place the vertices; a derived width can go to zero when one parameter reaches another",
            });
            return null;
        }

        // A self-intersecting outline has no single inside: the even-odd rule
        // gives one answer and a winding rule another, and a solver handed
        // either would return the field of a geometry nobody described.
        if (SelfIntersects(vertices, out var edgeA, out var edgeB))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/vertices",
                Constraint = $"polygon '{name}' crosses itself: the edge from vertex {edgeA} crosses the edge from vertex {edgeB}",
                Observed = new ObservedValue(vertices.Count, "vertices"),
                Suggestion = "order the vertices round the outline; a bow-tie is two triangles, not one polygon",
            });
            return null;
        }

        return vertices;
    }

    /// <summary>
    /// Whether any two non-adjacent edges of a closed outline cross properly.
    /// </summary>
    /// <remarks>
    /// Proper crossings only: two edges meeting at a shared vertex are adjacent and
    /// skipped, and an edge touching another at an endpoint is a degenerate outline
    /// rather than a self-crossing one. Quadratic in the vertex count, which for the
    /// tens of vertices a curved face needs costs nothing.
    /// </remarks>
    private static bool SelfIntersects(List<(double X, double Y)> v, out int edgeA, out int edgeB)
    {
        var n = v.Count;
        for (var i = 0; i < n; i++)
        {
            var (ax, ay) = v[i];
            var (bx, by) = v[(i + 1) % n];
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1)
                {
                    continue;   // the closing edge is adjacent to the first
                }

                var (cx, cy) = v[j];
                var (dx, dy) = v[(j + 1) % n];
                var d1 = ((bx - ax) * (cy - ay)) - ((by - ay) * (cx - ax));
                var d2 = ((bx - ax) * (dy - ay)) - ((by - ay) * (dx - ax));
                var d3 = ((dx - cx) * (ay - cy)) - ((dy - cy) * (ax - cx));
                var d4 = ((dx - cx) * (by - cy)) - ((dy - cy) * (bx - cx));
                if (((d1 > 0.0 && d2 < 0.0) || (d1 < 0.0 && d2 > 0.0))
                    && ((d3 > 0.0 && d4 < 0.0) || (d3 < 0.0 && d4 > 0.0)))
                {
                    edgeA = i;
                    edgeB = j;
                    return true;
                }
            }
        }

        edgeA = -1;
        edgeB = -1;
        return false;
    }


    private static (Vec3 Point, Vec3 Normal, double? Radius)? ValidateDetector(DetectorDocument? detector, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (detector is null)
        {
            errors.Add(Missing("/detector", "a model must declare the surface that ends the flight",
                "add a \"detector\" object with \"planePoint\" and \"normal\""));
            return null;
        }

        var point = TryVector(detector.PlanePoint, "/detector/planePoint", Dimension.LengthDimension, p, errors);
        var normal = TryDirection(detector.Normal, "/detector/normal", errors, p);

        var radiusValid = TryDetectorRadius(detector.Radius, "/detector/radius", p, errors, out var radius);

        return point is null || normal is null || !radiusValid ? null : (point.Value, normal.Value, radius);
    }

    /// <summary>
    /// Reads a detector's optional radius: absent is no radius, and anything but a positive,
    /// finite length is refused.
    /// </summary>
    /// <returns>False when a radius was written and is not usable.</returns>
    private static bool TryDetectorRadius(
        QuantityValue? declared,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors,
        out double? radius)
    {
        // Optional, and absent is not zero: no radius means the whole plane collects, which
        // is what every document before 0.16 said by saying nothing.
        radius = null;

        if (declared is null)
        {
            return true;
        }

        var value = TryQuantity(declared, path, Dimension.LengthDimension, p, errors);

        if (value is null)
        {
            return false;
        }

        if (!(value.Value.SiValue > 0.0) || double.IsInfinity(value.Value.SiValue))
        {
            // Written so that NaN is refused too: every comparison with it is false.
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = path,
                Constraint = "a detector's radius must be a positive, finite length; a detector "
                    + "of no size collects nothing",
                Observed = new ObservedValue(value.Value.SiValue, "m"),
                Suggestion = "give the radius of the collecting disk about planePoint, or omit "
                    + "\"radius\" for a plane that collects everywhere",
            });

            return false;
        }

        radius = value.Value.SiValue;
        return true;
    }

    /// <summary>
    /// The further detector planes a detector declares, validated.
    /// </summary>
    /// <remarks>
    /// A plane needs a name, because its arrivals and the ions that miss its radius are
    /// reported under one, and the name must be nobody else's: not another plane's, not an
    /// electrode's (a loss on that electrode would be itemized under the same words), and
    /// not the words the detector's own plane goes by. Refused where the run steps a density
    /// in any phase, as collecting electrodes are and for the same reason: a density has one
    /// collecting face. A radius is held for the whole run, as the detector's own is.
    /// </remarks>
    private static List<CompiledDetectorPlane> ValidateFurtherPlanes(
        DetectorDocument? detector,
        IReadOnlyList<CompiledField>? fields,
        IReadOnlyCollection<string> modes,
        IReadOnlyList<PhaseSurface> timeline,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (detector?.Planes is not { Count: > 0 } declared)
        {
            return [];
        }

        if (modes.Contains("diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/detector/planes",
                Constraint = "further detector planes are counted where trajectories are flown; this "
                    + "run steps a density in at least one phase, which collects on one face of its grid",
                Suggestion = "remove \"planes\" and read what each edge of the density grid took from "
                    + "the run's losses, or fly the model as trajectories",
            });

            return [];
        }

        var electrodes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var field in fields ?? [])
        {
            electrodes.UnionWith(field.Solve?.Electrodes.Select(e => e.Name) ?? []);
            electrodes.UnionWith(field.Solve3D?.Electrodes.Select(e => e.Name) ?? []);
        }

        var planes = new List<CompiledDetectorPlane>(declared.Count);
        var taken = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < declared.Count; i++)
        {
            var path = $"/detector/planes/{i}";
            var plane = declared[i];
            var before = errors.Count;

            if (plane is null)
            {
                errors.Add(Missing(path, "a further detector plane must be an object",
                    "give it a \"name\", a \"planePoint\" and a \"normal\""));
                continue;
            }

            var name = plane.Name;

            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(Missing($"{path}/name",
                    "a further detector plane must have a name: its arrivals are reported under it",
                    "add a \"name\", such as \"detectorLeft\""));
            }
            else if (string.Equals(name, CompiledModel.DetectorPlaneName, StringComparison.Ordinal)
                || !taken.Add(name)
                || electrodes.Contains(name))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/name",
                    Constraint = string.Equals(name, CompiledModel.DetectorPlaneName, StringComparison.Ordinal)
                        ? $"'{name}' is what the detector's own plane is reported as, so arrivals at the two "
                            + "could not be told apart"
                        : electrodes.Contains(name)
                            ? $"'{name}' is also the name of an electrode, so an arrival at the plane and a "
                                + "loss on the electrode would be reported under the same words"
                            : $"'{name}' is the name of an earlier detector plane, so arrivals at the two "
                                + "could not be told apart",
                    Suggestion = "give this plane a name of its own",
                });
            }

            var point = TryVector(plane.PlanePoint, $"{path}/planePoint", Dimension.LengthDimension, p, errors);
            var normal = TryDirection(plane.Normal, $"{path}/normal", errors, p);
            var radiusValid = TryDetectorRadius(plane.Radius, $"{path}/radius", p, errors, out var radius);

            if (radiusValid && radius is { } held)
            {
                DetectorRadiusHeld(plane.Radius, $"{path}/radius", held, timeline, errors);
            }

            if (errors.Count == before && point is not null && normal is not null)
            {
                planes.Add(new CompiledDetectorPlane(name!, point.Value, normal.Value, radius));
            }
        }

        return planes;
    }

    /// <summary>The planes a run records its ions at, compiled.</summary>
    /// <remarks>
    /// Refused where no single ion is flown along its own path: a run that steps a density in
    /// any phase has no crossings to record, and a packet whose ions push on each other is
    /// advanced on one shared step, which cannot be cut to end on a plane each member reaches
    /// at its own instant. Refused, and not ignored: a document that asks for a recording and
    /// gets a result with none in it would read as a beam that never reached the plane.
    /// </remarks>
    private static List<CompiledRecordingPlane> ValidateRecording(
        RecordDocument? record,
        TransportDocument? transport,
        IReadOnlyCollection<string> modes,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (record?.Planes is not { Count: > 0 } declared)
        {
            return [];
        }

        if (modes.Contains("diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/record/planes",
                Constraint = "ions are recorded at a plane where trajectories are flown; this run steps a "
                    + "density in at least one phase, and a density has no ion to record crossing anything",
                Suggestion = "remove \"record\", or fly the model as trajectories; a density's shape at an "
                    + "instant is drawn by 'einzel render section --at-us'",
            });

            return [];
        }

        if (transport?.SpaceCharge is "direct" or "pic")
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/record/planes",
                Constraint = $"with \"spaceCharge\": \"{transport.SpaceCharge}\" the packet advances on one shared "
                    + "step, which cannot be cut to end on a plane each ion reaches at its own instant",
                Suggestion = "remove \"record\", or set \"spaceCharge\" to \"none\" to record the ions flown "
                    + "one at a time",
            });

            return [];
        }

        var planes = new List<CompiledRecordingPlane>(declared.Count);
        var taken = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < declared.Count; i++)
        {
            var path = $"/record/planes/{i}";
            var plane = declared[i];
            var before = errors.Count;

            if (plane is null)
            {
                errors.Add(Missing(path, "a recording plane must be an object",
                    "give it a \"name\", a \"planePoint\" and a \"normal\""));
                continue;
            }

            var name = plane.Name;

            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(Missing($"{path}/name",
                    "a recording plane must have a name: its crossings are reported under it",
                    "add a \"name\", such as \"slitExit\""));
            }
            else if (!taken.Add(name))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/name",
                    Constraint = $"'{name}' is the name of an earlier recording plane, so crossings of the two "
                        + "could not be told apart",
                    Suggestion = "give this plane a name of its own",
                });
            }

            var point = TryVector(plane.PlanePoint, $"{path}/planePoint", Dimension.LengthDimension, p, errors);
            var normal = TryDirection(plane.Normal, $"{path}/normal", errors, p);

            if (errors.Count == before && point is not null && normal is not null)
            {
                planes.Add(new CompiledRecordingPlane(name!, point.Value, normal.Value));
            }
        }

        return planes;
    }

    /// <summary>
    /// The electrodes a detector names as collectors, expanded to the names ions are reported
    /// against.
    /// </summary>
    /// <remarks>
    /// A name has to be an electrode's, or a typo would declare a detector that never collects
    /// and the run would say only that fewer ions arrived. A name also stands for every
    /// electrode named with it and a hyphen after - a repeat's copies <c>stem-0</c>,
    /// <c>stem-1</c>, or the pieces one conductor is written as. Refused where the
    /// run steps a density in any phase: a density's strikes are its named losses, and counting
    /// some of them as arrivals there is not built.
    /// </remarks>
    private static HashSet<string> ValidateCollectors(
        DetectorDocument? detector,
        IReadOnlyList<CompiledField>? fields,
        IReadOnlyCollection<string> modes,
        List<EinzelError> errors)
    {
        var collectors = new HashSet<string>(StringComparer.Ordinal);

        if (detector?.Collectors is not { Count: > 0 } declared)
        {
            return collectors;
        }

        if (modes.Contains("diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/detector/collectors",
                Constraint = "electrodes that collect are counted where trajectories are flown; this "
                    + "run steps a density in at least one phase, where a strike is a named loss",
                Suggestion = "remove \"collectors\" and read what each surface took from the run's "
                    + "losses, or fly the model as trajectories",
            });

            return collectors;
        }

        var names = new List<string>();
        var transparent = new HashSet<string>(StringComparer.Ordinal);

        foreach (var field in fields ?? [])
        {
            names.AddRange(field.Solve?.Electrodes.Select(e => e.Name) ?? []);
            names.AddRange(field.Solve3D?.Electrodes.Select(e => e.Name) ?? []);
            transparent.UnionWith(field.Solve?.Electrodes.Where(e => e.Transparent).Select(e => e.Name) ?? []);
            transparent.UnionWith(field.Solve3D?.Electrodes.Where(e => e.Transparent).Select(e => e.Name) ?? []);
        }

        for (var i = 0; i < declared.Count; i++)
        {
            var name = declared[i];

            // Its own name, or the stem several electrodes share before a hyphen: "ring" for a
            // repeat's ring-0, ring-1, and "dynode" for dynode-1a, dynode-1b.
            var named = names
                .Where(n => string.Equals(n, name, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(name)
                        && n.StartsWith(name + "-", StringComparison.Ordinal)))
                .ToList();

            // A transparent electrode stops nothing, so it collects nothing: a name that covers
            // only such electrodes is refused, and one that covers solid ones too collects on those.
            var matched = named.Where(n => !transparent.Contains(n)).ToList();

            if (named.Count > 0 && matched.Count == 0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"/detector/collectors/{i}",
                    Constraint = $"'{named[0]}' is transparent, so no ion ends on it and it would collect nothing",
                    Suggestion = "collect on a solid electrode behind the grid, or remove \"transparent\"",
                });

                continue;
            }

            if (matched.Count == 0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"/detector/collectors/{i}",
                    Constraint = $"'{name}' is not the name of an electrode in any solved element, so "
                        + "it would collect nothing",
                    Suggestion = names.Count > 0
                        ? "name one of: " + string.Join(", ", names.Distinct(StringComparer.Ordinal).Take(12))
                        : "this model has no solved element, and so no electrode to collect on",
                });

                continue;
            }

            foreach (var match in matched)
            {
                collectors.Add(match);
            }
        }

        return collectors;
    }

    /// <summary>
    /// Refuses a phase that sets a parameter the detector's radius is written over.
    /// </summary>
    /// <remarks>
    /// The radius is compiled once, off the base surface, and every counting path - each
    /// trajectory leg and each diffusive collecting window - reads that one value. A phase
    /// that resized it would validate and then count against the baseline disk throughout,
    /// so it is refused at the phase, as a stage that moves an electrode is: a stage may
    /// change what the instrument holds, not where it is or how big its parts are. Both
    /// ends of a ramp are asked, since a ramp may only reach a different radius at its end.
    /// </remarks>
    private static void DetectorRadiusHeld(
        QuantityValue? declared,
        string radiusPath,
        double baseline,
        IReadOnlyList<PhaseSurface> timeline,
        List<EinzelError> errors)
    {
        foreach (var phase in timeline)
        {
            foreach (var surface in new[] { phase.Surface, phase.EndSurface })
            {
                if (surface is null)
                {
                    continue;
                }

                // Swallowed: the base compile already reported anything wrong with the radius
                // itself, and a phase surface that does not resolve has been reported by the
                // timeline.
                var ignored = new List<EinzelError>();
                var staged = TryQuantity(declared, radiusPath, Dimension.LengthDimension, surface, ignored);

                if (staged is null || staged.Value.SiValue.Equals(baseline))
                {
                    continue;
                }

                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = phase.Path,
                    Constraint = $"stage '{phase.Name}' sets a parameter that changes the detector's radius"
                        + (radiusPath == "/detector/radius" ? ", " : $" at {radiusPath}, ")
                        + $"from {baseline.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)} m to "
                        + $"{staged.Value.SiValue.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)} m, and the radius is held for the "
                        + "whole run: a stage may change what the instrument holds, not the size of its parts",
                    Observed = new ObservedValue(staged.Value.SiValue, "m"),
                    Suggestion = $"keep the parameters {radiusPath} is written over out of every stage, or "
                        + "write the radius as a literal",
                });

                break;
            }
        }
    }

    private sealed record TransportValues(
        string Mode,
        double RelativeTolerance,
        double MaximumFlightTime,
        double SampleInterval,
        CompiledGas Gas,
        CompiledMobility? Mobility,
        CompiledDensityGrid? DensityGrid,
        string SpaceCharge,
        CompiledSpaceChargeGrid? SpaceChargeGrid,
        CompiledDensityStep DensityStep);

    /// <summary>Every transport mode this run uses, the model's and every phase's.</summary>
    /// <remarks>
    /// A phase that names no mode keeps the model's, so the model's is always in the set.
    /// What this adds is the modes a sequence introduces - which is what makes a
    /// requirement like "the diffusive mode needs a gas" attach to the run rather than to
    /// one declaration in it.
    /// </remarks>
    private static HashSet<string> Modes(
        ModelDocument document, IReadOnlyList<PhaseSurface> timeline)
    {
        var modes = new HashSet<string>(StringComparer.Ordinal);

        if (document.Transport?.Mode is { } declared)
        {
            modes.Add(declared);
        }

        foreach (var phase in timeline)
        {
            modes.Add(phase.Mode ?? document.Transport?.Mode ?? "trajectory");
        }

        return modes;
    }

    private static TransportValues? ValidateTransport(TransportDocument? transport, IReadOnlyDictionary<string, Quantity> p, HashSet<string> modes, List<EinzelError> errors)
    {
        if (transport is null)
        {
            errors.Add(Missing("/transport", "a model must declare its transport mode and limits",
                "add a \"transport\" object with \"mode\" and \"maximumFlightTime\""));
            return null;
        }

        if (transport.Mode is not ("trajectory" or "diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/mode",
                Constraint = "a transport mode is one of 'trajectory' or 'diffusion'",
                Observed = new ObservedValue(0.0, transport.Mode),
                Suggestion = transport.Mode == "statisticalDiffusion"
                    ? "statistical diffusion is spelled \"diffusion\""
                    : "'trajectory' below about 1e-2 mbar, 'diffusion' above about 1e-3",
            });
            return null;
        }

        if (transport.RelativeTolerance is <= 0.0 or > 1e-3 || !double.IsFinite(transport.RelativeTolerance))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/relativeTolerance",
                Constraint = "the relative tolerance must lie in (0, 1e-3]",
                Observed = new ObservedValue(transport.RelativeTolerance, "1"),
                Suggestion = "1e-11 is the default and meets ACC-1 with margin on an analytic mirror",
            });
            return null;
        }

        if (transport.MaximumFlightTime is null)
        {
            errors.Add(Missing("/transport/maximumFlightTime",
                "a flight-time ceiling is required, so a mis-specified model cannot run forever",
                "add {\"value\": 1, \"unit\": \"ms\"}"));
            return null;
        }

        var ceiling = TryQuantity(
            transport.MaximumFlightTime, "/transport/maximumFlightTime", Dimension.TimeDimension, p, errors);

        if (ceiling is null)
        {
            return null;
        }

        if (ceiling.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/maximumFlightTime",
                Constraint = "the flight-time ceiling must be positive",
                Observed = new ObservedValue(transport.MaximumFlightTime.Value, transport.MaximumFlightTime.Unit),
                Suggestion = "supply a positive ceiling, for example {\"value\": 1, \"unit\": \"ms\"}",
            });
            return null;
        }

        var sample = ceiling.Value.SiValue / 2000.0;

        if (transport.SampleInterval is not null)
        {
            var declared = TryQuantity(
                transport.SampleInterval, "/transport/sampleInterval", Dimension.TimeDimension, p, errors);

            if (declared is null)
            {
                return null;
            }

            if (declared.Value.SiValue <= 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = "/transport/sampleInterval",
                    Constraint = "the trajectory sampling interval must be positive",
                    Observed = new ObservedValue(transport.SampleInterval.Value, transport.SampleInterval.Unit),
                    Suggestion = "omit it to sample the flight at about two thousand points",
                });
                return null;
            }

            sample = declared.Value.SiValue;
        }

        var gas = ValidateGas(transport.Gas, p, errors);

        if (gas is null)
        {
            return null;
        }

        var mobility = ValidateMobility(transport.Mobility, "/transport/mobility", gas, p, errors);
        var densityGrid = ValidateDensityGrid(transport.DensityGrid, p, errors);

        if (modes.Contains("diffusion"))
        {
            if (!gas.IsPresent)
            {
                errors.Add(Missing("/transport/gas",
                    "the diffusive mode describes ions moving through a gas, so there has to be one",
                    "add a gas block, or use \"mode\": \"trajectory\" for vacuum"));
                return null;
            }

            if (mobility is null)
            {
                errors.Add(Missing("/transport/mobility",
                    "the diffusive mode needs a mobility, and the gas declares no cross section "
                    + "to derive one from",
                    "add {\"zeroField\": {\"value\": 2.0, \"unit\": \"cm^2/(V s)\"}}, or give the "
                    + "gas a crossSection"));
                return null;
            }
        }

        if (transport.SpaceCharge is not ("none" or "direct" or "pic" or "meanField"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceCharge",
                Constraint = "space charge is modeled by one of the methods this build has",
                Observed = new ObservedValue(0.0, transport.SpaceCharge),
                Suggestion = "\"none\" flies each ion through a field that does not know the others "
                    + "exist; \"direct\" sums every pair, which is the reference method and costs "
                    + "the square of the trajectory count; \"pic\" deposits the packet onto its own "
                    + "grid and solves once, which is cheaper above about 850 trajectories and "
                    + "dearer below; \"meanField\" solves the density's own charge as a potential on "
                    + "the grid it is already tracked on, which is the diffusive mode's method",
            });

            return null;
        }

        // A method that cannot act is refused rather than ignored. "direct" and "pic" fly
        // particles and there are none in a density; "meanField" is a continuum and there is
        // no continuum in a set of trajectories. A sequenced model may legitimately use both
        // modes, so the test is against the modes the run actually reaches rather than
        // against the declared one - the same question the diffusive requirements ask.
        var particleMethod = transport.SpaceCharge is "direct" or "pic";
        var meanFieldMethod = transport.SpaceCharge is "meanField";
        var anyTrajectory = modes.Contains("trajectory");
        var anyDiffusion = modes.Contains("diffusion");

        if ((particleMethod && !anyTrajectory) || (meanFieldMethod && !anyDiffusion))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceCharge",
                Constraint = particleMethod
                    ? $"'{transport.SpaceCharge}' pushes trajectories on one another and this run has "
                        + "none: every phase is diffusive, which computes a density"
                    : "'meanField' solves the charge of a density and this run has none: every phase "
                        + "is a trajectory",
                Observed = new ObservedValue(0.0, transport.SpaceCharge),
                Suggestion = particleMethod
                    ? "use \"meanField\" for a diffusive run, or give the model a trajectory phase"
                    : "use \"direct\" or \"pic\" for a trajectory run, or set "
                        + "\"transport\": { \"mode\": \"diffusion\" }",
            });

            return null;
        }

        var chargeGrid = SpaceChargeGrid(transport, errors);
        var densityStep = DensityStep(transport, modes, errors);

        return new TransportValues(
            transport.Mode, transport.RelativeTolerance, ceiling.Value.SiValue, sample,
            gas, mobility, densityGrid, transport.SpaceCharge, chargeGrid, densityStep);
    }

    /// <summary>
    /// Refuses a space-charge model that has nothing to compute or cannot be run.
    /// </summary>
    /// <remarks>
    /// Two ways to ask for the mutual force and not get it, both of which would
    /// otherwise run and report a number: a single trajectory has nobody to push
    /// on, and a packet with no spatial extent has an unbounded self-field rather
    /// than a large one. Refusing is better than either, because each would produce
    /// a result that looks like the one asked for. A declared gas used to be a third
    /// refusal, because the packet integrator had no collision hook; it has one now,
    /// and the run reports what a macroparticle's collision stands for.
    /// </remarks>
    /// <summary>
    /// Validates the density time-stepping choice, and refuses one that does nothing.
    /// </summary>
    /// <remarks>
    /// Only the diffusive mode has a density to step, so a block against a trajectory
    /// model is refused rather than ignored - the same rule an unrecognized property
    /// follows. A gain above one against the explicit scheme is refused for a sharper
    /// reason: the explicit scheme is bounded by its own stability limit and cannot
    /// take a longer step, so honoring the block would mean silently ignoring half of
    /// it, and the author would conclude the scheme is slow rather than that the
    /// request went nowhere.
    /// </remarks>
    private static CompiledDensityStep DensityStep(
        TransportDocument transport, HashSet<string> modes, List<EinzelError> errors)
    {
        var fallback = new CompiledDensityStep("explicit", 1.0);

        if (transport.DensityStep is not { } step)
        {
            return fallback;
        }

        if (!modes.Contains("diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/densityStep",
                Constraint =
                    "only the diffusive mode has a density to step, and no phase of this "
                    + $"run is diffusive - the model asks for '{transport.Mode}'",
                Observed = new ObservedValue(0.0, transport.Mode),
                Suggestion = "set \"mode\": \"diffusion\" to use this block, or remove it",
            });

            return fallback;
        }

        if (step.Scheme is not ("explicit" or "implicit"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/densityStep/scheme",
                Constraint = "a density is stepped by one of the schemes this build has",
                Observed = new ObservedValue(0.0, step.Scheme),
                Suggestion = "\"explicit\" is forward Euler, bounded by the faster of the "
                    + "diffusion and Courant limits; \"implicit\" is backward Euler, which has "
                    + "no stability limit and charges Gauss-Seidel sweeps instead",
            });

            return fallback;
        }

        var gain = step.Gain ?? 1.0;

        if (gain < 1.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/densityStep/gain",
                Constraint = "a gain below one asks for a shorter step than stability needs, "
                    + "which costs accuracy nothing and time everything",
                Observed = new ObservedValue(gain, "1"),
                Suggestion = "1 steps at the stability limit; the shipped funnel runs 10.8x "
                    + "faster at 64 for 0.108% error",
            });

            return fallback;
        }

        if (gain > 1.0 && !string.Equals(step.Scheme, "implicit", StringComparison.Ordinal))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/densityStep/gain",
                Constraint =
                    "the explicit scheme is bounded by its own stability limit and cannot take "
                    + "a longer step",
                Observed = new ObservedValue(gain, "1"),
                Suggestion = "set \"scheme\": \"implicit\" to use a gain, or remove it",
            });

            return fallback;
        }

        return errors.Count > 0 ? fallback : new CompiledDensityStep(step.Scheme, gain);
    }

    /// <summary>Validates the particle-in-cell grid, and refuses one that does nothing.</summary>
    /// <remarks>
    /// A block declared against a method that cannot use it is refused rather than
    /// ignored, which is the same rule an unrecognized property already follows: a
    /// document that configures a solve it is not running has been misunderstood by
    /// its author, and silence is the expensive answer.
    /// </remarks>
    private static CompiledSpaceChargeGrid? SpaceChargeGrid(
        TransportDocument transport, List<EinzelError> errors)
    {
        if (transport.SpaceChargeGrid is not { } grid)
        {
            return string.Equals(transport.SpaceCharge, "pic", StringComparison.Ordinal)
                ? new CompiledSpaceChargeGrid(32, 4.0, 0.05)
                : null;
        }

        if (!string.Equals(transport.SpaceCharge, "pic", StringComparison.Ordinal))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceChargeGrid",
                Constraint =
                    "only the particle-in-cell method uses a grid, and this model asks for "
                    + $"'{transport.SpaceCharge}'",
                Observed = new ObservedValue(0.0, transport.SpaceCharge),
                Suggestion = "set \"spaceCharge\": \"pic\" to use this block, or remove it",
            });

            return null;
        }

        var nodes = grid.Nodes ?? 32;
        var padding = grid.Padding ?? 4.0;
        var refresh = grid.RefreshTolerance ?? 0.05;

        if (nodes < 8)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceChargeGrid/nodes",
                Constraint = "a packet needs at least eight nodes across its box to be resolved at all",
                Observed = new ObservedValue(nodes, "1"),
                Suggestion = "32 is the default and resolves a packet's radius with a few cells",
            });
        }
        else if (PicNodes(nodes) > VolumeMesh.MaximumNodes)
        {
            // The same limit a solve3d meets, and for the same reason it is refused here: the
            // packet's grid is a volume solve, allocated by the same field type, so past the
            // limit it would have reached the same argument exception mid-run - after its mask.
            var intervals = VolumeMesh.Intervals(2.0, 2.0 / nodes);
            var most = VolumeMesh.MostNodesAcrossACube;

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.GridTooLarge,
                Path = "/transport/spaceChargeGrid/nodes",
                Constraint = string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"a volume solve may hold at most {VolumeMesh.MaximumNodes:N0} nodes, and "
                    + $"{nodes} nodes across rounds up to {intervals} intervals a side, which is "
                    + $"{PicNodes(nodes):N0}"),
                Observed = new ObservedValue(PicNodes(nodes), "nodes"),
                Suggestion = string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{most} is the most that fits, {PicNodes(most):N0} nodes; above it the count "
                    + $"rounds to the next power of two"),
            });
        }

        if (padding <= 1.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceChargeGrid/padding",
                Constraint =
                    "the box must be wider than the packet, or its grounded walls are inside the charge",
                Observed = new ObservedValue(padding, "1"),
                Suggestion = "4 is the default: a box four RMS radii across, which stands in for "
                    + "free space well because the packet sits at its center",
            });
        }

        if (refresh <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceChargeGrid/refreshTolerance",
                Constraint = "a tolerance of zero re-solves at every stage, which is what the grid "
                    + "method exists to avoid",
                Observed = new ObservedValue(refresh, "1"),
                Suggestion = "0.05 is the default: re-solve when the packet's RMS radius has moved "
                    + "five percent",
            });
        }

        return errors.Count > 0 ? null : new CompiledSpaceChargeGrid(nodes, padding, refresh);
    }

    /// <summary>Nodes in a particle-in-cell grid declared with this many nodes across.</summary>
    /// <remarks>
    /// The packet's grid is a cube meshed at its width over the declared count, by the same
    /// rounding every volume grid uses - so this asks that rule, rather than cubing the count,
    /// which would be the declared number and not the one allocated.
    /// </remarks>
    private static long PicNodes(int nodes) => VolumeMesh.Nodes(2.0, 2.0, 2.0, 2.0 / nodes);

    private static void ValidateSpaceChargeIsComputable(CompiledModel model, List<EinzelError> errors)
    {
        if (!model.ModelsSpaceCharge)
        {
            return;
        }

        // A model of several species has at least two ions between them however few each has.
        if (model.Cloud.Ions < 2 && !model.IsFlownMixture)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceCharge",
                Constraint = "the mutual force needs at least two trajectories to act between",
                Observed = new ObservedValue(model.Cloud.Ions, "1"),
                Suggestion = "declare a source cloud with \"ions\" of 2 or more, or set "
                    + "\"spaceCharge\": \"none\"",
            });
        }

        var extent = (model.Cloud.TransverseSpreadM * model.Cloud.TransverseSpreadM * 2.0)
            + (model.Cloud.LongitudinalSpreadM * model.Cloud.LongitudinalSpreadM);

        if (extent <= 0.0 && model.Cloud.Ions >= 2)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud",
                Constraint = "a packet at a single point has an unbounded self-field, not a large one",
                Observed = new ObservedValue(0.0, "m"),
                Suggestion = "give the cloud a transverseSpread or a longitudinalSpread",
            });
        }

    }


    /// <summary>Validates a declared mixture, and the ways of declaring one twice.</summary>
    /// <remarks>
    /// <para>
    /// A mixture is not a convenience over running a model several times: the populations are
    /// coupled through the potential their total charge raises, which is a thing no sequence of
    /// separate runs computes. So what has to be true of the document is that each population is
    /// completely described - what it is, how it moves, how much of it there is - and that
    /// nothing anywhere else claims to describe the same thing.
    /// </para>
    /// <para>
    /// <b>Every refusal here is a document saying two things.</b> <c>ion</c> beside
    /// <c>species</c> says two different things about what is being transported;
    /// <c>transport.mobility</c> beside <c>species</c> says how "the" ion moves when there
    /// is no "the" ion; a cloud population beside species populations says how many ions
    /// there are twice. None has a reading under which one is a default for the other, so
    /// none is merged.
    /// </para>
    /// </remarks>
    private static List<CompiledSpecies> ValidateSpecies(
        ModelDocument document,
        CompiledGas gas,
        IReadOnlyCollection<string> modes,
        IReadOnlyList<PhaseSurface> timeline,
        SourceValues?[] sources,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var declared = document.Species;

        if (declared is null || declared.Count == 0)
        {
            return [];
        }

        if (document.Ion is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "a model declares either one ion or several species, never both",
                Suggestion = "remove \"ion\", or remove \"species\" and describe the single ion with "
                    + "\"ion\" and \"transport\": { \"mobility\": ... }",
            });
            return [];
        }

        if (document.Transport?.Mobility is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/mobility",
                Constraint = "a mixture carries a mobility per species, so there is no single one "
                    + "for this to be",
                Suggestion = "move it onto the species it belongs to, or omit it and let each "
                    + "species derive its own from the gas cross section",
            });
            return [];
        }

        // A run that steps no density flies each species as trajectories through the one
        // field (schema 0.28): the masses do not act on one another there, so it is the
        // single-ion run made once a species. What such a run cannot use is refused below.
        var flown = !modes.Contains("diffusion");

        // The cloud's spatial spread still shapes every species' seed - that is geometry, and one
        // source really does emit them all from one place. Its POPULATION is the singular form of
        // exactly what each species now declares, so a document carrying both says how many ions
        // there are twice.
        if (document.Source?.Cloud?.Population is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/cloud/population",
                Constraint = "a mixture's populations are declared per species, so the source cannot "
                    + "also declare one",
                Observed = new ObservedValue(document.Source.Cloud.Population.Value, "1"),
                Suggestion = "remove it; the cloud's spreads still set the shape every species is "
                    + "seeded with",
            });
            return [];
        }

        // The same said on a recording every species starts from.
        if (document.Source?.Recorded?.Population is { } held)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/recorded/population",
                Constraint = "a mixture's populations are declared per species, so the recording cannot "
                    + "also declare one",
                Observed = new ObservedValue(held, "1"),
                Suggestion = "remove it, and say how many ions there are with each species' \"population\"",
            });
            return [];
        }

        // A mixture in a timeline is stepped as densities through every phase: there is no
        // conversion of several populations to trajectories and back, so a phase that flies
        // trajectories is refused by name rather than run as the first population.
        //
        // Asked of the resolved timeline, which is the model's `sequence` or a solve's `stages`,
        // whichever declares it: a staged timeline with a trajectory stage is the same run.
        var phaseModes = timeline
            .Select(phase => phase.Mode ?? document.Transport?.Mode ?? "trajectory");

        if (!flown && phaseModes.Any(mode => !string.Equals(mode, "diffusion", StringComparison.Ordinal)))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "several ion populations are stepped as densities in every phase or flown "
                    + "as trajectories in every phase; this timeline has phases of both kinds",
                Suggestion = "set every phase's mode to \"diffusion\", or every phase's to "
                    + "\"trajectory\", or run that sequence with a single \"ion\"",
            });
            return [];
        }

        if (declared.Count < 2)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "a mixture is two or more populations; one is an ion",
                Observed = new ObservedValue(declared.Count, "1"),
                Suggestion = "add the other populations, or describe this one with \"ion\" and "
                    + "\"transport\": { \"mobility\": ... }",
            });
            return [];
        }

        var compiled = new List<CompiledSpecies>(declared.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < declared.Count; i++)
        {
            var member = declared[i];
            var at = $"/species/{i}";

            if (string.IsNullOrWhiteSpace(member.Name))
            {
                errors.Add(Missing($"{at}/name",
                    "every species needs a name, because a mixture's results are reported by it",
                    "add {\"name\": \"peptide-2+\"}"));
                continue;
            }

            // A source of its own is where a species flown as trajectories starts. Stepped as
            // densities, every population is seeded from the one shape the model's source
            // gives, so a source here would be read by nothing: refused, not ignored.
            if (member.Source is not null && !flown)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/source",
                    Constraint = $"species '{member.Name}' declares a source of its own, and this run steps "
                        + "its species as densities, which are all seeded from the model's one source",
                    Suggestion = "remove it and declare the model's \"source\"; a source for each species "
                        + "is for a run that flies trajectories in every phase",
                });
                continue;
            }

            // The same statement as a population on the model's cloud beside species, made on
            // this species' own cloud or recording: how many ions there are is the species'
            // \"population\".
            if ((member.Source?.Cloud?.Population ?? member.Source?.Recorded?.Population) is { } packet)
            {
                var where = member.Source?.Cloud?.Population is not null ? "cloud" : "recorded";

                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/source/{where}/population",
                    Constraint = $"species '{member.Name}': a mixture's populations are declared per species, "
                        + "so the species' " + (where == "cloud" ? "cloud" : "recording") + " cannot also declare one",
                    Observed = new ObservedValue(packet, "1"),
                    Suggestion = $"remove it, and say how many ions there are with {at}/population",
                });
                continue;
            }

            if (!seen.Add(member.Name))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/name",
                    Constraint = "species names have to be distinct, because results are reported "
                        + "under them",
                    Observed = new ObservedValue(0.0, member.Name),
                    Suggestion = "give this one a different name",
                });
                continue;
            }

            if (member.ChargeNumber == 0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/chargeNumber",
                    Constraint = "an ion cannot have zero charge",
                    Observed = new ObservedValue(0, "1"),
                    Suggestion = "use 1 for a singly charged cation",
                });
                continue;
            }

            if (member.MassToCharge is null)
            {
                errors.Add(Missing($"{at}/massToCharge",
                    "the species' mass-to-charge ratio is required",
                    "add {\"value\": 500, \"unit\": \"Da\"}"));
                continue;
            }

            var massToCharge = TryQuantity(
                member.MassToCharge, $"{at}/massToCharge", Dimension.MassDimension, p, errors);

            if (massToCharge is null)
            {
                continue;
            }

            if (massToCharge.Value.SiValue <= 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/massToCharge",
                    Constraint = "mass-to-charge must be positive",
                    Observed = new ObservedValue(member.MassToCharge.Value, member.MassToCharge.Unit),
                    Suggestion = "supply a positive mass-to-charge ratio",
                });
                continue;
            }

            // Required, not defaulted. What a mixture is for is that the populations push on one
            // another, and a population defaulted to zero would be present in the separation and
            // absent from the space charge - the two halves of the same run disagreeing about
            // whether it is there.
            var rate = Optional(
                member.Rate, $"{at}/rate", Dimension.Dimensionless / Dimension.TimeDimension, p, errors);

            if (rate is null)
            {
                continue;
            }

            if (rate.Value < 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/rate",
                    Constraint = "a beam's rate cannot be negative",
                    Observed = new ObservedValue(rate.Value, "1/s"),
                    Suggestion = "omit it for a packet alone",
                });
                continue;
            }

            // Flown as trajectories, a species is the cloud's ion count of them: a beam is a
            // density's, and a population is only how many real ions each trajectory stands
            // for, which may be left unsaid.
            if (flown)
            {
                if (rate.Value > 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{at}/rate",
                        Constraint = "a beam of a species is ions added to a density as it is stepped, "
                            + "and this run flies trajectories in every phase",
                        Observed = new ObservedValue(rate.Value, "1/s"),
                        Suggestion = "remove the rate; a source that launches over a time is "
                            + "\"birthWindow\" on the cloud",
                    });
                    continue;
                }

                if (member.Population is < 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{at}/population",
                        Constraint = "a population cannot be negative",
                        Observed = new ObservedValue(member.Population.Value, "1"),
                        Suggestion = "omit it, or say how many ions of this species there are",
                    });
                    continue;
                }

                // A mobility is not needed to fly an ion; one that is declared is still checked.
                compiled.Add(new CompiledSpecies(
                    member.Name,
                    massToCharge.Value.SiValue * Math.Abs(member.ChargeNumber),
                    Quantity.From(member.ChargeNumber, "e").SiValue,
                    ValidateMobility(member.Mobility, $"{at}/mobility", gas, p, errors),
                    member.Population ?? 0.0,
                    0.0)
                {
                    DeclaredPopulation = member.Population,
                    Source = sources[i] is { } own
                        ? new CompiledSource(own.Position, own.Direction, own.Potential, own.EnergyFraction, own.Cloud)
                        : null,
                });
                continue;
            }

            // A species fed by a beam may begin empty; one with neither a packet nor a beam is
            // not there at all.
            var population = member.Population ?? 0.0;

            if (population < 0.0 || (population == 0.0 && !(rate.Value > 0.0)))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/population",
                    Constraint = "every species in a mixture needs a population, because the "
                        + "populations are what act on one another",
                    Observed = new ObservedValue(population, "1"),
                    Suggestion = "add {\"population\": 1e6}",
                });
                continue;
            }

            var mobility = ValidateMobility(member.Mobility, $"{at}/mobility", gas, p, errors);

            if (mobility is null)
            {
                errors.Add(Missing($"{at}/mobility",
                    $"'{member.Name}' has no mobility and none can be derived: the gas declares no "
                    + "cross section",
                    "declare a mobility on the species, or give the gas a cross section"));
                continue;
            }

            compiled.Add(new CompiledSpecies(
                member.Name,
                massToCharge.Value.SiValue * Math.Abs(member.ChargeNumber),
                Quantity.From(member.ChargeNumber, "e").SiValue,
                mobility,
                population,
                rate.Value) { DeclaredPopulation = member.Population });
        }

        return compiled;
    }

    /// <summary>Validates the declared mobility, or derives one from the gas.</summary>
    /// <remarks>
    /// TRN-1 wants it declared. Deriving it from a cross section is offered because a
    /// model that already declares one for the event-driven mode should not have to
    /// declare a second independent number to run the diffusive one - and because the
    /// two modes then describe the same gas, which is what REG-3's comparison needs
    /// to mean anything. The derivation is marked, so a result computed from it can
    /// say so.
    /// </remarks>
    private static CompiledMobility? ValidateMobility(
        MobilityDocument? declaredMobility,
        string path,
        CompiledGas gas,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (declaredMobility?.ZeroField is null)
        {
            // Mason-Schamp, from the cross section, when there is one.
            if (!gas.IsPresent || gas.CrossSectionSi <= 0.0)
            {
                return null;
            }

            return new CompiledMobility(0.0, 0.0, 50.0, Derived: true);
        }

        var declared = declaredMobility;

        var zeroField = TryQuantity(
            declared.ZeroField, path + "/zeroField", Dimension.Mobility, p, errors);

        if (zeroField is null)
        {
            return null;
        }

        if (zeroField.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = path + "/zeroField",
                Constraint = "a mobility must be positive",
                Suggestion = "an ion drifts along the field, not against it; the charge sign is "
                    + "carried by the ion rather than by the mobility",
            });
            return null;
        }

        return new CompiledMobility(
            zeroField.Value.SiValue, declared.Alpha, declared.ValidToTownsend, Derived: false);
    }

    /// <summary>Validates the declared density grid, if there is one.</summary>
    private static CompiledDensityGrid? ValidateDensityGrid(
        DensityGridDocument? grid, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (grid is null)
        {
            return null;
        }

        var minX = TryQuantity(grid.MinX, "/transport/densityGrid/minX", Dimension.LengthDimension, p, errors);
        var minY = TryQuantity(grid.MinY, "/transport/densityGrid/minY", Dimension.LengthDimension, p, errors);
        var maxX = TryQuantity(grid.MaxX, "/transport/densityGrid/maxX", Dimension.LengthDimension, p, errors);
        var maxY = TryQuantity(grid.MaxY, "/transport/densityGrid/maxY", Dimension.LengthDimension, p, errors);

        if (minX is null || minY is null || maxX is null || maxY is null)
        {
            return null;
        }

        if (maxX.Value.SiValue <= minX.Value.SiValue || maxY.Value.SiValue <= minY.Value.SiValue)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/densityGrid",
                Constraint = "a density grid needs a positive extent in both directions",
                Suggestion = "check that maxX exceeds minX and maxY exceeds minY",
            });
            return null;
        }

        if (PlaneMesh.Product(PlaneMesh.RoundUp(grid.IntervalsX) + 1, PlaneMesh.RoundUp(grid.IntervalsY) + 1)
            > VolumeMesh.MaximumNodes)
        {
            errors.Add(PlaneMesh.GridRefusal("/transport/densityGrid", grid.IntervalsX, grid.IntervalsY));
            return null;
        }

        return new CompiledDensityGrid(
            minX.Value.SiValue, minY.Value.SiValue, maxX.Value.SiValue, maxY.Value.SiValue,
            Math.Max(4, grid.IntervalsX), Math.Max(4, grid.IntervalsY));
    }

    /// <summary>Validates the background gas, if one is declared.</summary>
    /// <remarks>
    /// Every field a model may omit has a defensible default except the ones that
    /// decide the physics. A gas with a model and no pressure, or a hard-sphere
    /// model and no cross section, is refused rather than silently treated as
    /// vacuum - a run that quietly ignores a declared gas is the failure that
    /// looks most like success.
    /// </remarks>
    private static CompiledGas? ValidateGas(
        GasDocument? gas, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (gas is null || gas.Model == "none")
        {
            return CompiledGas.Vacuum;
        }

        if (gas.Model is not ("hardSphere" or "langevin"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/gas/model",
                Constraint = "a collision model is one of 'none', 'hardSphere', or 'langevin'",
                Observed = new ObservedValue(0.0, gas.Model),
                Suggestion = "'hardSphere' below about 1e-5 mbar, 'langevin' from there to about "
                    + "1e-2 mbar; the mobility description above that is not built",
            });
            return null;
        }

        var pressure = Required(
            gas.Pressure, "/transport/gas/pressure", Dimension.Pressure, p, errors,
            "a gas must declare its pressure", "add {\"value\": 1e-6, \"unit\": \"mbar\"}");

        var mass = Required(
            gas.Mass, "/transport/gas/mass", Dimension.MassDimension, p, errors,
            "a gas must declare the mass of one neutral",
            "add {\"value\": 28.0134, \"unit\": \"Da\"} for nitrogen");

        var temperature = gas.Temperature is null
            ? Quantity.Si(300.0, Dimension.TemperatureDimension)
            : TryQuantity(gas.Temperature, "/transport/gas/temperature",
                Dimension.TemperatureDimension, p, errors);

        var crossSection = gas.CrossSection is null
            ? Quantity.Si(0.0, Dimension.Area)
            : TryQuantity(gas.CrossSection, "/transport/gas/crossSection", Dimension.Area, p, errors);

        var falloff = gas.CrossSectionSpeedExponent is null
            ? Quantity.Si(0.0, Dimension.Dimensionless)
            : TryQuantity(gas.CrossSectionSpeedExponent, "/transport/gas/crossSectionSpeedExponent",
                Dimension.Dimensionless, p, errors);

        var polarizability = gas.Polarizability is null
            ? Quantity.Si(0.0, Dimension.Volume)
            : TryQuantity(gas.Polarizability, "/transport/gas/polarizability", Dimension.Volume, p, errors);

        if (pressure is null || mass is null || temperature is null
            || crossSection is null || falloff is null || polarizability is null)
        {
            return null;
        }

        // At one the collision rate stops depending on speed, which is polarization capture and has
        // a model of its own; past it the rate falls with speed and the scheduler's bound is no bound.
        if (falloff.Value.SiValue is not (>= 0.0 and < 1.0))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/gas/crossSectionSpeedExponent",
                Constraint = "the power a cross section falls with is at least 0 and less than 1",
                Observed = new ObservedValue(falloff.Value.SiValue, "1"),
                Suggestion = "0 is a rigid sphere and about 0.25 a peptide in helium; for a collision rate that does "
                    + "not depend on speed set \"model\": \"langevin\"",
            });
            return null;
        }

        if (gas.Model != "hardSphere" && falloff.Value.SiValue > 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/gas/crossSectionSpeedExponent",
                Constraint = "only the hard-sphere model has a cross section to fall with speed",
                Observed = new ObservedValue(falloff.Value.SiValue, "1"),
                Suggestion = "leave it out, or set \"model\": \"hardSphere\"",
            });
            return null;
        }

        if (pressure.Value.SiValue <= 0.0 || temperature.Value.SiValue <= 0.0 || mass.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/gas",
                Constraint = "a gas needs a positive pressure, temperature, and neutral mass",
                Suggestion = "set \"model\": \"none\" for vacuum rather than a pressure of zero",
            });
            return null;
        }

        if (gas.Model == "hardSphere" && crossSection.Value.SiValue <= 0.0)
        {
            errors.Add(Missing("/transport/gas/crossSection",
                "the hard-sphere model needs a collision cross section",
                "add {\"value\": 250, \"unit\": \"Å^2\"}, which is a mid-size peptide in nitrogen"));
            return null;
        }

        if (gas.Model == "langevin" && polarizability.Value.SiValue <= 0.0)
        {
            errors.Add(Missing("/transport/gas/polarizability",
                "the Langevin model needs the neutral's polarizability volume",
                "add {\"value\": 1.74, \"unit\": \"Å^3\"} for nitrogen"));
            return null;
        }

        var drift = gas.DriftVelocity is null
            ? Vec3.Zero
            : TryVector(gas.DriftVelocity, "/transport/gas/driftVelocity", Dimension.Velocity, p, errors)
                ?? Vec3.Zero;

        if (gas.VelocityField is { } flow && string.IsNullOrWhiteSpace(flow.Path))
        {
            errors.Add(Missing(
                "/transport/gas/velocityField/path",
                "a velocity field names the file it is read from",
                "add {\"path\": \"flow.vti\"}, relative to this model. VTK ImageData with ASCII "
                + "data, which is what 'einzel export' writes and what ParaView saves with the "
                + "Ascii box ticked"));

            return null;
        }

        var pressureScale = 1.0;

        if (gas.PressureField is { } graded)
        {
            if (string.IsNullOrWhiteSpace(graded.Path))
            {
                errors.Add(Missing(
                    "/transport/gas/pressureField/path",
                    "a pressure field names the file it is read from",
                    "add {\"path\": \"pressure.vti\", \"unit\": \"Pa\"}, relative to this "
                    + "model. VTK ImageData with ASCII data, which is what 'einzel export' writes "
                    + "and what ParaView saves with the Ascii box ticked"));

                return null;
            }

            // Required rather than defaulted to pascals, and this is section 9's own
            // argument rather than a new one: a file read as pascals when it holds
            // mbar is a gas a hundred times too thin, which is entirely plausible and
            // never announces itself. Vacuum work is quoted in mbar and torr at least
            // as often as in pascals.
            if (string.IsNullOrWhiteSpace(graded.Unit))
            {
                errors.Add(Missing(
                    "/transport/gas/pressureField/unit",
                    "a pressure field states what its numbers are in",
                    "add \"unit\": \"Pa\", or \"mbar\", or \"torr\". A whole array is no less "
                    + "ambiguous than a single number, and this is the same rule that makes "
                    + "{\"energy\": 4000} a validation error"));

                return null;
            }

            if (!UnitRegistry.TryResolve(graded.Unit!, out var unit) || unit is null)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.UnitsUnknown,
                    Path = "/transport/gas/pressureField/unit",
                    Constraint = $"'{graded.Unit}' is not a unit this engine knows",
                    Suggestion = "use 'Pa', 'mbar' or 'torr'",
                });

                return null;
            }

            if (unit.Dimension != Dimension.Pressure)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.UnitsIncompatible,
                    Path = "/transport/gas/pressureField/unit",
                    Constraint = $"'{graded.Unit}' is not a pressure",
                    Suggestion = "use 'Pa', 'mbar' or 'torr'. The field holds pressures, which "
                        + "become number densities through n = p/kT at the declared temperature",
                });

                return null;
            }

            pressureScale = unit.SiFactor;
        }

        return new CompiledGas
        {
            Model = gas.Model,
            PressureSi = pressure.Value.SiValue,
            TemperatureK = temperature.Value.SiValue,
            MassSi = mass.Value.SiValue,
            CrossSectionSi = crossSection.Value.SiValue,
            CrossSectionSpeedExponent = falloff.Value.SiValue,
            PolarizabilitySi = polarizability.Value.SiValue,
            DriftVelocitySi = drift,
            VelocityFieldPath = gas.VelocityField?.Path,
            VelocityFieldArray = gas.VelocityField?.Array,
            PressureFieldPath = gas.PressureField?.Path,
            PressureFieldArray = gas.PressureField?.Array,
            PressureFieldScale = pressureScale,
            Seed = gas.Seed,
        };
    }

    private static Quantity? Required(
        QuantityValue? value,
        string path,
        Dimension dimension,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors,
        string constraint,
        string suggestion)
    {
        if (value is null)
        {
            errors.Add(Missing(path, constraint, suggestion));
            return null;
        }

        return TryQuantity(value, path, dimension, p, errors);
    }

    /// <summary>
    /// Refuses a source that starts on or inside a conductor.
    /// </summary>
    /// <remarks>
    /// <para>
    /// GRD-4: validity is checked, not assumed. This is knowable from the declared
    /// geometry alone - an electrode's signed distance is arithmetic on the numbers
    /// in the document - so there is no reason to leave it to the integrator, which
    /// finds out by absorbing the ion at step zero.
    /// </para>
    /// <para>
    /// Left to the integrator it produced the worst shape of answer this project
    /// has: <c>validate</c> said OK and exit 0, <c>solve</c> said converged and
    /// exit 0, and only <c>run</c> objected. An agent asked to produce a model that
    /// validates and solves would have shipped one whose ion dies immediately and
    /// had two clean bills of health saying otherwise.
    /// </para>
    /// <para>
    /// Found by an agent attempting the acceptance suite, on the shipped quadrupole
    /// template, by changing the one parameter that template exists to have changed.
    /// </para>
    /// </remarks>
    private static void ValidateSourceIsNotInsideMetal(CompiledModel model, List<EinzelError> errors)
    {
        // A recorded packet's position is the mean of its ions, where there need be no ion at
        // all: ions recorded round a central electrode have their mean inside it. So its ions
        // are asked. Only some of them in metal is a beam wider than its opening, which flies
        // and says so on the run; all of them is a recording put in the wrong place.
        if (model.Cloud.Recorded is { } recorded)
        {
            var (inMetal, first) = model.RecordedInMetal();

            if (inMetal == recorded.Count)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = "/source/recorded",
                    Constraint =
                        $"every one of the {recorded.Count} recorded ions starts inside an electrode, the first in "
                        + $"'{first}', so all are absorbed before they move",
                    Observed = new ObservedValue(inMetal, "1"),
                    Suggestion = "move the recording into the space the ions fly through with its \"pivot\", "
                        + "\"position\" and \"rotate\"",
                });
            }

            return;
        }

        if (model.ConductorAt(model.SourcePosition) is not { } name)
        {
            return;
        }

        errors.Add(new EinzelError
        {
            Code = ErrorCodes.ValueOutOfBounds,
            Path = "/source/position",
            Constraint =
                $"the source starts inside electrode '{name}', so the ion is "
                + "absorbed before it moves",
            Observed = new ObservedValue(model.SourcePosition.X, "m"),
            Suggestion = "move the source into the space the ions fly through. If this "
                + "model came from a template, check whether a placement is written as a "
                + "bare length while the geometry around it is parametric - changing the "
                + "geometry then moves the metal and leaves the source behind",
        });
    }

    private static void ValidateGeometryConsistency(CompiledModel model, List<EinzelError> errors)
    {
        ValidateSourceIsNotInsideMetal(model, errors);
        ValidateSpaceChargeIsComputable(model, errors);

        // GRD-4: validity is checked, not assumed. An ion launched on the wrong
        // side of its own detector never flies, and the resulting zero flight time
        // looks like a physics answer rather than a geometry mistake.
        var signedDistance = Vec3.Dot(model.SourcePosition - model.DetectorPoint, model.DetectorNormal);

        if (signedDistance < 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/position",
                Constraint = "the source must start on the positive side of the detector plane",
                Observed = new ObservedValue(signedDistance, "m"),
                Suggestion = "reverse /detector/normal, or move the source to the other side of the plane",
            });
        }

        // The same of every further plane, and strictly: a flight ends where the least of the
        // signed distances reaches zero, so a source on or behind a further plane would be at
        // that detector before it moved, or could never reach the others.
        for (var i = 0; i < model.FurtherDetectorPlanes.Count; i++)
        {
            var plane = model.FurtherDetectorPlanes[i];
            var distance = Vec3.Dot(model.SourcePosition - plane.Point, plane.Normal);

            if (!(distance > 0.0))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = "/source/position",
                    Constraint = $"the source must start on the positive side of detector plane '{plane.Name}', "
                        + "and not on it",
                    Observed = new ObservedValue(distance, "m"),
                    Suggestion = $"reverse /detector/planes/{i}/normal, or move the source or the plane",
                });
            }
        }

        if (Vec3.Dot(model.SourceDirection, model.DetectorNormal) > 0.0 && signedDistance >= 0.0)
        {
            // Launching directly away from the detector is legal — a reflectron
            // does exactly that — but only if something turns the ion around.
            // A magnet turns an ion round without doing work on it - a 180 degree sector
            // launches away from its detector by design - so it counts here although it can
            // never accelerate an ion from rest.
            var hasMirror = CanAccelerate(model.Fields)
                || model.Fields.Any(f => f.TurnsAnIon);

            if (!hasMirror)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = "/source/direction",
                    Constraint =
                        "the ion is launched away from the detector and no field element can turn it around",
                    Observed = new ObservedValue(Vec3.Dot(model.SourceDirection, model.DetectorNormal), "1"),
                    Suggestion = "reverse /source/direction, or add a retarding field element",
                });
            }
        }
    }

    private static Quantity? TryQuantity(
        QuantityValue? value, string path, Dimension expected,
        IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (value is null)
        {
            errors.Add(Missing(path, $"a quantity of dimension {expected} is required here",
                "supply {\"value\": ..., \"unit\": \"...\"}"));
            return null;
        }

        try
        {
            return value.ToQuantity(path, expected, p);
        }
        catch (EinzelException failure)
        {
            errors.Add(failure.Error.At(path));
            return null;
        }
    }

    private static Vec3? TryVector(
        VectorValue? value, string path, Dimension expected,
        IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (value is null)
        {
            errors.Add(Missing(path, $"a vector of dimension {expected} is required here",
                "supply {\"value\": [x, y, z], \"unit\": \"...\"}"));
            return null;
        }

        try
        {
            return value.ToVec3(path, expected, p);
        }
        catch (EinzelException failure)
        {
            errors.Add(failure.Error.At(path));
            return null;
        }
    }

    private static Vec3? TryDirection(
        DirectionValue? value,
        string path,
        List<EinzelError> errors,
        IReadOnlyDictionary<string, Quantity>? parameters = null)
    {
        if (value is null)
        {
            errors.Add(Missing(path, "a direction is required here", "supply {\"value\": [1, 0, 0]}"));
            return null;
        }

        try
        {
            return parameters is null
                ? value.ToUnitVector(path)
                : value.ToUnitVector(path, parameters);
        }
        catch (EinzelException failure)
        {
            errors.Add(failure.Error.At(path));
            return null;
        }
    }

    private static EinzelError Missing(string path, string constraint, string suggestion) => new()
    {
        Code = ErrorCodes.SchemaInvalid,
        Path = path,
        Constraint = constraint,
        Suggestion = suggestion,
    };
}
