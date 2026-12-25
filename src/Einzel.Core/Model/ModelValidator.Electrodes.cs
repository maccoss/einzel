using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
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
        List<EinzelError> errors) =>
        Repeated(declared.Name, declared.Repeat, position, path, p, "24", "'ring' or 'plate'", errors, (name, at, values) =>
        {
            if (CompileElectrode(declared with { Repeat = null }, name, at, drives, values, errors) is { } one
                && WithPlaneHoles(one, declared, at, values, errors) is { } cut)
            {
                into.Add(cut with { Transparent = declared.Transparent });
            }
        });

    /// <summary>
    /// Compiles what a repeat stands for: the declaration once, or once for each value of its index.
    /// </summary>
    /// <param name="declaredName">What the electrode is called, or null for its position.</param>
    /// <param name="repeat">The repeat, or null for a single electrode.</param>
    /// <param name="position">Where the declaration sits in its solve's list.</param>
    /// <param name="path">Where it is declared, for errors.</param>
    /// <param name="p">The parameters in scope.</param>
    /// <param name="count">A count to suggest.</param>
    /// <param name="names">Index names to suggest.</param>
    /// <param name="errors">Where errors go.</param>
    /// <param name="compile">Compiles one copy, given its name, its path and the parameters it sees.</param>
    private static void Repeated(
        string? declaredName,
        RepeatDocument? repeat,
        int position,
        string path,
        IReadOnlyDictionary<string, Quantity> p,
        string count,
        string names,
        List<EinzelError> errors,
        Action<string, string, IReadOnlyDictionary<string, Quantity>> compile)
    {
        var name = ElectrodeName(declaredName, position);

        if (repeat is null)
        {
            compile(name, path, p);

            return;
        }

        if (TryQuantity(repeat.Count, $"{path}/repeat/count", Dimension.Dimensionless, p, errors) is not { } declared)
        {
            return;
        }

        var copies = (int)Math.Round(declared.SiValue);

        if (copies < 1 || Math.Abs(declared.SiValue - copies) > 1e-9)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/repeat/count",
                Constraint = "a repeat count must be a whole number of at least one",
                Observed = new ObservedValue(declared.SiValue, "1"),
                Suggestion = $"use a parameter that evaluates to a whole number, for example {count}",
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
                Suggestion = $"choose another index name, such as {names}",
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
            var copy = k.ToString(System.Globalization.CultureInfo.InvariantCulture);

            compile($"{name}-{copy}", $"{path}/repeat/{copy}", scoped);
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
}
