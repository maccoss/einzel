using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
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
        List<EinzelError> errors) =>
        Repeated(declared.Name, declared.Repeat, position, path, p, "3", "'rod' or 'section'", errors, (name, at, values) =>
        {
            if (CompileElectrode3D(declared with { Repeat = null }, name, at, drives, values, errors) is { } one
                && WithHoles(one, declared, at, values, errors) is { } cut)
            {
                into.Add(cut with { Transparent = declared.Transparent });
            }
        });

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

        if (electrode.RotateAbout is not (null or "origin" or "middle"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/rotateAbout",
                Constraint = $"mesh '{name}' is turned about its file's origin or about its own middle",
                Observed = new ObservedValue(0.0, electrode.RotateAbout),
                Suggestion = "give \"origin\" or \"middle\"; \"origin\" when omitted",
            });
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

        // Turned about its middle, the middle stays where it was.
        var (shiftX, shiftY, shiftZ) = electrode.RotateAbout == "middle" && !turn.IsIdentity ? Swing(mesh, scale, turn) : default;

        return common with
        {
            Shape = Electrode3DShape.Mesh,
            Mesh = mesh,
            Scale = scale,
            Turn = turn,
            OffsetX = offsetX.Value.SiValue + shiftX,
            OffsetY = offsetY.Value.SiValue + shiftY,
            OffsetZ = offsetZ.Value.SiValue + shiftZ,
        };
    }

    /// <summary>How far turning a part about its file's origin carries its middle, taken back.</summary>
    /// <param name="mesh">The part, as its file has it.</param>
    /// <param name="scale">How many times that size it is.</param>
    /// <param name="turn">How it is turned.</param>
    /// <returns>What to move it by for its middle to stay where it was, in meters.</returns>
    public static (double X, double Y, double Z) Swing(Geometry.TriangleMesh mesh, double scale, in Geometry.Rotation3 turn)
    {
        ArgumentNullException.ThrowIfNull(mesh);

        var (x, y, z) = (0.5 * scale * (mesh.MinX + mesh.MaxX), 0.5 * scale * (mesh.MinY + mesh.MaxY), 0.5 * scale * (mesh.MinZ + mesh.MaxZ));
        var (turnedX, turnedY, turnedZ) = turn.Apply(x, y, z);

        return (x - turnedX, y - turnedY, z - turnedZ);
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
    /// <para>
    /// Holes that turn with it are held to it as it stands before the turn, so that whether a model is refused does not
    /// change as the angle is scanned.
    /// </para>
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
        var turned = declared.HolesTurn ? electrode.TurnedBy(declared.RotateAbout == "middle") : null;
        var bounds = turned is null ? electrode.Bounds : electrode.Unturned(declared.RotateAbout == "middle").Bounds;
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

            // The shape's own extents and not its bounds, which a tilt gives a thickness to.
            var thinnest = compiled.Shape switch
            {
                Electrode3DShape.Box => Math.Min(
                    compiled.MaxX - compiled.MinX,
                    Math.Min(compiled.MaxY - compiled.MinY, compiled.MaxZ - compiled.MinZ)),
                Electrode3DShape.Cylinder => Math.Min(2.0 * compiled.Radius, Math.Abs(compiled.Upper - compiled.Lower)),
                _ => 2.0 * compiled.Radius,
            };

            // As in the plane: a sheet as an electrode is a thin plate, and as a hole is nothing.
            if (thinnest <= 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = at,
                    Constraint =
                        $"this shape is cut out of electrode '{electrode.Name}' and has no inside: "
                        + "it is no thicker than a sheet, so it cuts nothing",
                    Observed = new ObservedValue(thinnest, "m"),
                    Suggestion = "give the hole a thickness along every axis, or remove it",
                });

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

            holes.Add(turned is null ? compiled : compiled with { TurnedWith = turned });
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
        if (CompileShape3D(electrode, name, path, drives, p, errors) is not { } compiled)
        {
            return null;
        }

        if (electrode.Rotate is null || compiled.Shape == Electrode3DShape.Mesh)
        {
            return compiled;
        }

        if (compiled.Shape == Electrode3DShape.Sphere || electrode.TiltHalfTurns is not null || electrode.TiltAxis is not null)
        {
            var sphere = compiled.Shape == Electrode3DShape.Sphere;

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/rotate",
                Constraint = sphere
                    ? $"'{name}' is a sphere, which is the same every way round"
                    : $"'{name}' has both a tilt and a list of turns, and one of them says how it stands",
                Observed = new ObservedValue(0.0, electrode.Shape ?? "(none)"),
                Suggestion = sphere ? "remove it" : "write the tilt as the first of the turns, and remove \"tiltAxis\" and \"tiltHalfTurns\"",
            });
            return null;
        }

        if (Turns(electrode.Rotate, path, $"'{name}'", p, errors) is not { } turn)
        {
            return null;
        }

        var (x, y, z) = compiled.TurnsAbout;

        return turn.IsIdentity ? compiled : compiled with { TurnedWith = new Geometry.TurnAbout(turn, x, y, z) };
    }

    /// <summary>The shape an electrode declares, before any <c>rotate</c> of it but a mesh's.</summary>
    private static CompiledElectrode3D? CompileShape3D(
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
                : electrode.RotateAbout is not null ? "rotateAbout"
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

        // A sphere has no angle, so holes said to turn with one would be said to do what nothing does.
        if (electrode.HolesTurn && electrode.Shape is "sphere")
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"{path}/holesTurn",
                Constraint = $"'{name}' is a {electrode.Shape ?? "(no shape)"}, which has no angle for its holes to turn by",
                Observed = new ObservedValue(0.0, electrode.Shape ?? "(none)"),
                Suggestion = "remove it; every other shape can be turned",
            });
            return null;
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
                //
                // With holes that turn with it, a box half way round is another one: its
                // hole is on the other side.
                var most = electrode.HolesTurn ? 1.0 : 0.5;

                if (Math.Abs(tilt.Value.SiValue) > most)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/tiltHalfTurns",
                        Constraint =
                            $"box '{name}' declares a tilt of {tilt.Value.SiValue:G4} half "
                            + "turns, and every orientation is reachable within "
                            + (electrode.HolesTurn ? "one " : "half of one ") + "either way",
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
                            electrode.Shape == "sphere"
                                ? "remove the tilt: a sphere is the same every way round"
                                : "turn it with \"rotate\", a list of turns about the coordinate axes; 'axis' says which way it lies before them",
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
                        Suggestion = "turn it with \"rotate\", a list of turns about the coordinate axes; 'axis' says which way it lies before them",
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
                            "turn it with \"rotate\", a list of turns about the coordinate axes; 'axis' says which way it lies before them",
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

                // Where its axis stands: nothing said is through the origin, which is all there was before schema 0.40.
                Quantity? Standing(QuantityValue? written, string key) =>
                    written is null ? Quantity.Si(0.0, length) : TryQuantity(written, $"{path}/{key}", length, p, errors);

                var (centerX, centerY, centerZ) = (Standing(electrode.CenterX, "centerX"), Standing(electrode.CenterY, "centerY"), Standing(electrode.CenterZ, "centerZ"));

                if (vertices is null || from is null || to is null || centerX is null || centerY is null || centerZ is null)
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
                    CenterX = centerX.Value.SiValue,
                    CenterY = centerY.Value.SiValue,
                    CenterZ = centerZ.Value.SiValue,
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
                "a field solved in a volume needs at least one electrode",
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
        List<EinzelError> errors) =>
        solve.Electrodes is not { } declared ? [] : Staged(
            timeline,
            baseline,
            (phase, surface, found) =>
            {
                var into = new List<CompiledElectrode3D>();

                for (var i = 0; i < declared.Count; i++)
                {
                    Expand3D(declared[i], i, $"{phase.Path}/electrodes/{i}", drives, surface, into, found);
                }

                return into;
            },
            (a, b, name, path) => ElectrodePlacement.Same(a, b) ? null : Moved(a.Name, name, path),
            (phase, electrodes, end) => new CompiledStage3D(phase.Name, phase.DurationSeconds, electrodes) { EndElectrodes = end },
            errors);
}
