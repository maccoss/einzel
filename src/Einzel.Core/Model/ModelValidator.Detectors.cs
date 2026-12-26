using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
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
}
