using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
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
                var normal = TryDirection(field.InwardNormal, $"{path}/inwardNormal", errors, p);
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
}
