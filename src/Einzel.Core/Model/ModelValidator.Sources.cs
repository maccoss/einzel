using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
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

        if (TryRatio(source.EnergyFraction, "/source/energyFraction", p, errors) is not { } offset)
        {
            return null;
        }

        if (offset <= -1.0 || !double.IsFinite(offset))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/energyFraction",
                Constraint = "the energy offset must be finite and greater than -1, so the ion has positive energy",
                Observed = new ObservedValue(offset, "1"),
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
                position.Value, direction.Value, potential.Value.SiValue, offset, cloud);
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

        // One of the whole energy or more has one ion in six drawn with less than none, and launched at rest. It is a percentage or a number
        // of electronvolts that was meant.
        if (TryRatio(cloud.EnergyFractionSpread, "/source/cloud/energyFractionSpread", p, errors) is not { } spread)
        {
            return null;
        }

        if (spread < 0.0 || spread >= 1.0 || !double.IsFinite(spread))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud/energyFractionSpread",
                Constraint = "an energy spread is a fraction of the nominal energy, from 0 and less than 1",
                Observed = new ObservedValue(spread, "1"),
                Suggestion = "use 0.01 for one percent, or omit it for a monoenergetic cloud; for a spread in eV, divide it by the energy in eV",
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
            EnergyFractionSpread = spread,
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
}
