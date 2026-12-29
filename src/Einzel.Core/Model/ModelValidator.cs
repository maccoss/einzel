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
public static partial class ModelValidator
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
        var timeline = Timeline(document, p, Restage, fieldErrors, out var timelinePath);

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
        var transport = ValidateTransport(document.Transport, p, modes, document.Species is { Count: > 0 }, errors);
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
            Mobility = transport.Mobility ?? (mixture.Count > 0 ? mixture[0].Mobility : null),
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
            Suggestion = "move the source to where the ions fly, or the electrode away from it. "
                + "A place given as a number stays where it is when the electrodes round it "
                + "are moved; one given by a formula follows them",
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

    private static double? TryRatio(RatioValue value, string path, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        try
        {
            return value.Resolve(path, p);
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
        IReadOnlyDictionary<string, Quantity> parameters)
    {
        if (value is null)
        {
            errors.Add(Missing(path, "a direction is required here", "supply {\"value\": [1, 0, 0]}"));
            return null;
        }

        try
        {
            return value.ToUnitVector(path, parameters);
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
