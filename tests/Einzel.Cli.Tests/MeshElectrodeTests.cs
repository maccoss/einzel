using Einzel.Commands;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// An electrode read from an STL file (<c>"shape": "mesh"</c>, schema 0.22; scaled and turned, 0.23), through the command line.
/// </summary>
/// <remarks>
/// The model is the corpus's two square plates, with one of them taken away and put back as
/// a file: twelve triangles that are the same box. So the run has an answer the mesh code
/// had no part in - the flight time of the model as shipped, with the plate typed.
/// </remarks>
public sealed class MeshElectrodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-mesh-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The twelve triangles of a box, as a text STL in millimeters.</summary>
    private static string BoxStl(double x0, double y0, double z0, double x1, double y1, double z1, int leaveOut = -1)
    {
        double[][] p =
        [
            [x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0],
            [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1],
        ];

        int[][] faces =
        [
            [0, 2, 1], [0, 3, 2], [4, 5, 6], [4, 6, 7],
            [0, 1, 5], [0, 5, 4], [2, 3, 7], [2, 7, 6],
            [1, 2, 6], [1, 6, 5], [3, 0, 4], [3, 4, 7],
        ];

        var text = new StringBuilder("solid plate\n");

        for (var f = 0; f < faces.Length; f++)
        {
            if (f == leaveOut)
            {
                continue;
            }

            text.Append(" facet normal 0 0 0\n  outer loop\n");

            foreach (var corner in faces[f])
            {
                text.Append(CultureInfo.InvariantCulture, $"   vertex {p[corner][0]:R} {p[corner][1]:R} {p[corner][2]:R}\n");
            }

            text.Append("  endloop\n endfacet\n");
        }

        return text.Append("endsolid plate\n").ToString();
    }

    /// <summary>
    /// The corpus plates, with the far plate read from <c>parts/upper.stl</c>: the plate as a
    /// box centered on the origin, moved to its place by an offset.
    /// </summary>
    private string Plates(Action<JsonObject, JsonObject>? edit = null, string? stl = null, bool writeFile = true)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var folder = Path.Combine(_root, "models");
        var path = Path.Combine(folder, "plates-" + Guid.NewGuid().ToString("N")[..8] + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "parallel-plate-gap-3d").Exit);

        if (writeFile)
        {
            Directory.CreateDirectory(Path.Combine(folder, "parts"));

            // 40 mm square and 1 mm thick, as the example's plate is, about its own middle.
            File.WriteAllText(Path.Combine(folder, "parts", "upper.stl"), stl ?? BoxStl(-20, -20, -0.5, 20, 20, 0.5));
        }

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        model["schemaVersion"] = "0.23";

        var electrodes = model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray();
        var typed = electrodes.Select(e => e!.AsObject()).Single(e => (string?)e["name"] == "upper");
        var mesh = new JsonObject
        {
            ["name"] = "upper",
            ["shape"] = "mesh",
            ["file"] = "parts/upper.stl",
            ["fileUnit"] = "mm",
            ["offsetZ"] = new JsonObject { ["expression"] = "halfGap + plateThickness / 2", ["unit"] = "mm" },
            ["potential"] = typed["potential"]!.DeepClone(),
        };

        electrodes[electrodes.IndexOf(typed)] = mesh;

        edit?.Invoke(model, mesh);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    /// <summary>
    /// What is wrong with a model or a file it reads is said of a surface as the validator says it,
    /// though the files are looked at first to know a surface held is still of them.
    /// </summary>
    [Theory]
    [InlineData("a part another program holds")]
    [InlineData("a path that is none")]
    [InlineData("a species that is null")]
    [InlineData("no document")]
    public void ASurfaceRefusesAsTheValidatorDoes(string wrong)
    {
        var path = Plates((model, mesh) =>
        {
            if (wrong == "a path that is none")
            {
                mesh["file"] = "parts/up\0per.stl";
            }
            else if (wrong == "a species that is null")
            {
                model["species"] = new JsonArray(null, null);
            }
        });

        if (wrong == "no document")
        {
            File.WriteAllText(path, "{ not json");
        }

        var request = new SurfaceRequest(Samples: 21);
        using var holding = wrong == "a part another program holds"
            ? new FileStream(Path.Combine(_root, "models", "parts", "upper.stl"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            : null;

        var expected = Record.Exception(() => SurfaceCommand.Sample(path, request));
        var said = Record.Exception(() => SurfacePicture.Of(path, request));

        Assert.NotNull(expected);
        Assert.IsType(expected.GetType(), said);
        Assert.Equal(expected.Message, said!.Message);
    }

    /// <summary>A surface held is of the part's file as well as of the model: rewritten, it is not drawn again.</summary>
    [Fact]
    public void ASurfaceHeldIsNotOfAPartRewritten()
    {
        var path = Plates();
        var text = File.ReadAllText(path);
        var request = new SurfaceRequest(Samples: 21);
        var held = SurfacePicture.Of(path, request);

        Assert.True(held.IsOf(text, request));

        File.WriteAllText(Path.Combine(_root, "models", "parts", "upper.stl"), BoxStl(-10, -10, -0.5, 10, 10, 0.5));

        Assert.False(held.IsOf(text, request));
    }

    [Fact]
    public void APlateReadFromAFileFliesAsThePlateTyped()
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var typedPath = Path.Combine(_root, "models", "typed.json");

        Assert.Equal(0, Invoke("new", typedPath, "--from-example", "parallel-plate-gap-3d").Exit);

        var typed = Run(typedPath).GetProperty("flightTime").GetProperty("value").GetDouble();
        var read = Run(Plates()).GetProperty("flightTime").GetProperty("value").GetDouble();

        output.WriteLine($"plate typed: {typed:R} us; plate read from an STL file: {read:R} us ({(read - typed) / typed:E2})");

        // The closed form the example is held to is sqrt(2 d m / (q E)) = 0.910572113 us.
        Assert.InRange(typed, 0.9105, 0.9106);
        Assert.True(Math.Abs(read - typed) <= 1e-9 * typed, $"{read:R} against {typed:R}");
    }

    [Fact]
    public void TheFileIsRecordedWithTheRunAndAChangedFileIsDrift()
    {
        var path = Plates();
        var run = Run(path);
        var inputs = run.GetProperty("manifest").GetProperty("inputHashes");

        Assert.Contains(inputs.EnumerateObject(), input => input.Name.EndsWith("parts/upper.stl", StringComparison.Ordinal));

        var (clean, cleanOut, _) = Invoke("verify", "--project", _root);

        Assert.True(clean == 0, cleanOut);

        // The same plate a tenth of a millimeter thicker: another part.
        File.WriteAllText(Path.Combine(_root, "models", "parts", "upper.stl"), BoxStl(-20, -20, -0.5, 20, 20, 0.6));

        var (changed, changedOut, changedError) = Invoke("verify", "--project", _root);

        output.WriteLine(changedOut + changedError);

        Assert.NotEqual(0, changed);
        Assert.Contains("upper.stl", changedOut + changedError, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingFileIsRefusedAtTheFile()
    {
        var errors = Errors(Validate(Plates(writeFile: false)));

        Assert.Contains(errors, e => e.Code == "IO_REFUSED" && e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal));
    }

    [Fact]
    public void AFileWithNoUnitIsRefused()
    {
        var errors = Errors(Validate(Plates((_, mesh) => mesh.Remove("fileUnit"))));

        Assert.Contains(errors, e => e.Code == "UNITS_REQUIRED" && e.Path.EndsWith("/electrodes/1/fileUnit", StringComparison.Ordinal));
    }

    [Fact]
    public void AUnitThatIsNotALengthIsRefused()
    {
        var errors = Errors(Validate(Plates((_, mesh) => mesh["fileUnit"] = "V")));

        Assert.Contains(errors, e => e.Code == "UNITS_INCOMPATIBLE" && e.Path.EndsWith("/electrodes/1/fileUnit", StringComparison.Ordinal));
    }

    [Fact]
    public void ASurfaceThatIsNotClosedIsRefusedWithItsOpenEdges()
    {
        var errors = Errors(Validate(Plates(stl: BoxStl(-20, -20, -0.5, 20, 20, 0.5, leaveOut: 0))));

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal)
            && e.Constraint.Contains("not a closed surface: 3 of its edges", StringComparison.Ordinal));
    }

    [Fact]
    public void AFileThatIsNotAnStlFileIsRefused()
    {
        var errors = Errors(Validate(Plates(stl: "{ \"not\": \"an STL file\" }")));

        Assert.Contains(errors, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal));
    }

    /// <summary>A mesh is not turned: a tilt on one is refused, where it used to validate and be solved unturned.</summary>
    [Fact]
    public void ATiltOnAMeshIsRefused()
    {
        var errors = Errors(Validate(Plates((_, mesh) =>
        {
            mesh["tiltAxis"] = "z";
            mesh["tiltHalfTurns"] = new JsonObject { ["value"] = 0.1, ["unit"] = "" };
        })));

        Assert.Contains(errors, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/1/tiltHalfTurns", StringComparison.Ordinal));
    }

    /// <summary>A key that belongs to a mesh is refused on a typed shape, where it was accepted and dropped.</summary>
    [Theory]
    [InlineData("offsetZ")]
    [InlineData("file")]
    [InlineData("fileUnit")]
    [InlineData("scale")]
    [InlineData("rotate")]
    public void AMeshKeyOnATypedShapeIsRefused(string key)
    {
        var errors = Errors(Validate(Plates((model, _) =>
        {
            var typed = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject();

            Assert.NotEqual("mesh", (string?)typed["shape"]);

            typed[key] = key switch
            {
                "offsetZ" => new JsonObject { ["value"] = 1.0, ["unit"] = "mm" },
                "file" => "parts/upper.stl",
                "scale" => new JsonObject { ["value"] = 2.0, ["unit"] = "1" },
                "rotate" => new JsonArray(new JsonObject { ["about"] = "z", ["halfTurns"] = new JsonObject { ["value"] = 0.5, ["unit"] = "1" } }),
                _ => "mm",
            };
        })));

        Assert.Contains(errors, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/0/" + key, StringComparison.Ordinal));
    }

    /// <summary>
    /// A part rewritten with the same length and the same date is read again: the surface is
    /// held by what the file contains.
    /// </summary>
    [Fact]
    public void AFileRewrittenAtTheSameLengthAndDateIsReadAgain()
    {
        var path = Plates();
        var stl = Path.Combine(Path.GetDirectoryName(path)!, "parts", "upper.stl");
        var written = File.GetLastWriteTimeUtc(stl);
        var good = File.ReadAllText(stl);

        Assert.Empty(Errors(Validate(path)));

        // One corner of one triangle moved, in the same number of characters: the surface no
        // longer closes. The date is put back, so only the bytes say the file changed.
        var first = good.IndexOf("vertex 20 ", StringComparison.Ordinal);
        var broken = good[..first] + "vertex 21 " + good[(first + "vertex 20 ".Length)..];

        Assert.Equal(good.Length, broken.Length);

        File.WriteAllText(stl, broken);
        File.SetLastWriteTimeUtc(stl, written);

        Assert.Contains(Errors(Validate(path)), e => e.Constraint.Contains("not a closed surface", StringComparison.Ordinal));

        File.WriteAllText(stl, good);
        File.SetLastWriteTimeUtc(stl, written);

        Assert.Empty(Errors(Validate(path)));
    }

    /// <summary>A model's folder given relative to the working directory resolves; it is not an exception.</summary>
    [Fact]
    public void AFolderGivenRelativeToTheWorkingDirectoryResolves()
    {
        var path = Plates();

        // A folder beside the working directory, so its relative name is a plain one whatever
        // drive the temporary folder is on.
        var folder = "mesh-relative-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "parts"));
            File.Copy(Path.Combine(Path.GetDirectoryName(path)!, "parts", "upper.stl"), Path.Combine(folder, "parts", "upper.stl"));

            var validation = Einzel.Core.Model.ModelValidator.Validate(
                Einzel.Io.ModelJson.Parse(File.ReadAllText(path)), null, folder);

            Assert.True(validation.Model is not null, string.Join("; ", validation.Errors.Select(e => e.Constraint)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The unit named is the unit applied: the same file read as inches is another plate.</summary>
    [Fact]
    public void TheUnitNamedIsTheUnitApplied()
    {
        // In meters the plate is forty meters across and overlaps the other plate, which
        // holds another potential: refused as two conductors in one place.
        var errors = Errors(Validate(Plates((_, mesh) => mesh["fileUnit"] = "m")));

        Assert.NotEmpty(errors);
        Assert.Empty(Errors(Validate(Plates())));
    }

    /// <summary>A shape may be cut out of a part read from a file, as out of any electrode.</summary>
    [Fact]
    public void AHoleMayBeCutInAPartReadFromAFile()
    {
        var path = Plates((model, mesh) =>
        {
            var parameters = model["parameters"]!.AsObject();

            parameters["clear"] = new JsonObject { ["value"] = 1.0, ["unit"] = "mm" };
            parameters["behindPlate"] = new JsonObject { ["value"] = 3.0, ["unit"] = "mm" };
            parameters["boreRadius"] = new JsonObject { ["value"] = 2.0, ["unit"] = "mm" };

            model["detector"]!["planePoint"] = new JsonObject
            {
                ["expression"] = new JsonArray("0", "0", "halfGap + plateThickness + behindPlate"),
                ["unit"] = "mm",
            };

            mesh["subtract"] = new JsonArray(new JsonObject
            {
                ["shape"] = "cylinder",
                ["axis"] = "z",
                ["centerX"] = new JsonObject { ["expression"] = "0", ["unit"] = "mm" },
                ["centerY"] = new JsonObject { ["expression"] = "0", ["unit"] = "mm" },
                ["radius"] = new JsonObject { ["expression"] = "boreRadius", ["unit"] = "mm" },
                ["lower"] = new JsonObject { ["expression"] = "halfGap - clear", ["unit"] = "mm" },
                ["upper"] = new JsonObject { ["expression"] = "halfGap + plateThickness + clear", ["unit"] = "mm" },
            });
        });

        var run = Run(path);

        Assert.Equal("StopConditionMet", run.GetProperty("outcome").GetString());
        Assert.Equal(9.0, run.GetProperty("finalPositionMm")[2].GetDouble(), 6);
    }

    /// <summary>A stage may not move a part read from a file, as it may not move any electrode.</summary>
    [Fact]
    public void AStageThatMovesAMeshIsRefused()
    {
        var errors = Errors(Validate(Plates((model, mesh) =>
        {
            model["parameters"]!["shift"] = new JsonObject { ["value"] = 0.0, ["unit"] = "mm" };
            mesh["offsetX"] = new JsonObject { ["expression"] = "shift", ["unit"] = "mm" };

            model["fields"]![0]!["solve3d"]!["stages"] = new JsonArray(
                new JsonObject { ["name"] = "hold", ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" } },
                new JsonObject
                {
                    ["name"] = "shifted",
                    ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
                    ["set"] = new JsonObject { ["shift"] = new JsonObject { ["value"] = 0.5, ["unit"] = "mm" } },
                });
        })));

        Assert.Contains(errors, e => e.Constraint.Contains("'shifted'", StringComparison.Ordinal)
            && e.Constraint.Contains("upper", StringComparison.Ordinal));
    }

    /// <summary>
    /// The plate written at half its size with its thickness along x, and made the plate
    /// again by a scale of two and a quarter turn about y, each from a parameter: it flies
    /// as the plate typed.
    /// </summary>
    [Fact]
    public void APlateWrittenSmallerAndAnotherWayUpFliesAsThePlateTyped()
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var typedPath = Path.Combine(_root, "models", "typed-turned.json");

        Assert.Equal(0, Invoke("new", typedPath, "--from-example", "parallel-plate-gap-3d").Exit);

        // 20 mm square and half a millimeter thick, the thickness along x.
        var path = Plates(
            (model, mesh) =>
            {
                model["parameters"]!["partScale"] = new JsonObject { ["value"] = 2.0, ["unit"] = "1" };
                model["parameters"]!["quarter"] = new JsonObject { ["value"] = 0.5, ["unit"] = "1" };

                mesh["scale"] = new JsonObject { ["expression"] = "partScale", ["unit"] = "1" };
                mesh["rotate"] = new JsonArray(
                    new JsonObject { ["about"] = "y", ["halfTurns"] = new JsonObject { ["expression"] = "quarter", ["unit"] = "1" } });
            },
            stl: BoxStl(-0.25, -10, -10, 0.25, 10, 10));

        var typed = Run(typedPath).GetProperty("flightTime").GetProperty("value").GetDouble();
        var read = Run(path).GetProperty("flightTime").GetProperty("value").GetDouble();

        output.WriteLine($"plate typed: {typed:R} us; plate read at half size on its edge, scaled and turned: {read:R} us ({(read - typed) / typed:E2})");

        Assert.InRange(typed, 0.9105, 0.9106);
        Assert.True(Math.Abs(read - typed) <= 1e-9 * typed, $"{read:R} against {typed:R}");

        // Without the turn the plate stands on its edge across the beam, and the model is another one.
        var unturned = Plates(
            (_, mesh) => mesh["scale"] = new JsonObject { ["value"] = 2.0, ["unit"] = "1" },
            stl: BoxStl(-0.25, -10, -10, 0.25, 10, 10));

        var (_, stdout, _) = Invoke("run", unturned, "--json", "--progress", "0", "--project", _root);

        Assert.DoesNotContain(read.ToString("R", CultureInfo.InvariantCulture), stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// One file is four rods under a repeat: each copy turned a quarter turn further than the
    /// last by an expression over the repeat's index, with the potentials alternating.
    /// </summary>
    /// <remarks>
    /// The rod's file has it beside the z axis along x. Asked where each rod is, the model
    /// answers with the copy by name; and between them the field is a quadrupole's, zero on
    /// the diagonal and of one sign toward each pair.
    /// </remarks>
    [Fact]
    public void OneFileIsFourRodsUnderARepeat()
    {
        var path = Plates(
            (model, mesh) =>
            {
                var electrodes = model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray();

                foreach (var other in electrodes.Where(e => !ReferenceEquals(e, mesh)).ToList())
                {
                    electrodes.Remove(other);
                }

                mesh["name"] = "rod";
                mesh.Remove("offsetZ");
                mesh["repeat"] = new JsonObject { ["count"] = new JsonObject { ["value"] = 4, ["unit"] = "1" }, ["index"] = "k" };
                mesh["rotate"] = new JsonArray(
                    new JsonObject { ["about"] = "z", ["halfTurns"] = new JsonObject { ["expression"] = "k / 2", ["unit"] = "1" } });
                model["parameters"]!["rodVolts"] = new JsonObject { ["value"] = 100.0, ["unit"] = "V" };
                mesh["potential"] = new JsonObject { ["expression"] = "rodVolts * (1 - 2 * mod(k, 2))", ["unit"] = "V" };
            },
            stl: BoxStl(2.25, -0.75, -4, 3.75, 0.75, 4));

        JsonElement At(string point)
        {
            var (exit, stdout, stderr) = Invoke("probe", path, "--at-mm", point, "--json");

            Assert.True(exit == 0 && stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

            return JsonDocument.Parse(stdout).RootElement.GetProperty("samples")[0].Clone();
        }

        foreach (var (point, rod) in new[] { ("3,0,0", "rod-0"), ("0,3,0", "rod-1"), ("-3,0,0", "rod-2"), ("0,-3,0", "rod-3") })
        {
            var sample = At(point);

            Assert.Equal("inside-conductor", sample.GetProperty("status").GetString());
            Assert.Equal(rod, sample.GetProperty("conductor").GetString());
        }

        var towardPlus = At("1,0,0").GetProperty("potentialV").GetDouble();
        var towardMinus = At("0,1,0").GetProperty("potentialV").GetDouble();
        var diagonal = At("1,1,0").GetProperty("potentialV").GetDouble();

        output.WriteLine($"toward a +100 V rod {towardPlus:F3} V, toward a -100 V rod {towardMinus:F3} V, on the diagonal {diagonal:E2} V");

        Assert.True(towardPlus > 5.0, $"{towardPlus:F3} V");
        Assert.Equal(-towardPlus, towardMinus, 6);
        Assert.True(Math.Abs(diagonal) < 1e-6, $"{diagonal:E2} V");
    }

    /// <summary>A scale is a number above zero: zero is no part and a negative one is a mirror image.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void AScaleThatIsNotAboveZeroIsRefused(double scale)
    {
        var errors = Errors(Validate(Plates((_, mesh) => mesh["scale"] = new JsonObject { ["value"] = scale, ["unit"] = "1" })));

        Assert.Contains(errors, e => e.Code == "VALUE_OUT_OF_BOUNDS" && e.Path.EndsWith("/electrodes/1/scale", StringComparison.Ordinal));
    }

    /// <summary>A scale is a plain number, not a length.</summary>
    [Fact]
    public void AScaleWithAUnitIsRefused()
    {
        var errors = Errors(Validate(Plates((_, mesh) => mesh["scale"] = new JsonObject { ["value"] = 2.0, ["unit"] = "mm" })));

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/1/scale", StringComparison.Ordinal));
    }

    /// <summary>A turn names a coordinate axis and says how far, and is refused at whichever it lacks.</summary>
    [Theory]
    [InlineData("w", true, "/rotate/0/about")]
    [InlineData(null, true, "/rotate/0/about")]
    [InlineData("z", false, "/rotate/0/halfTurns")]
    public void ATurnThatDoesNotSayWhatItIsIsRefused(string? about, bool howFar, string at)
    {
        var errors = Errors(Validate(Plates((_, mesh) =>
        {
            var turn = new JsonObject();

            if (about is not null)
            {
                turn["about"] = about;
            }

            if (howFar)
            {
                turn["halfTurns"] = new JsonObject { ["value"] = 0.5, ["unit"] = "1" };
            }

            mesh["rotate"] = new JsonArray(turn);
        })));

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/1" + at, StringComparison.Ordinal));
    }

    /// <summary>A stage may not turn or resize a part, as it may not move one.</summary>
    [Theory]
    [InlineData("rotate")]
    [InlineData("scale")]
    public void AStageThatTurnsOrResizesAMeshIsRefused(string what)
    {
        var errors = Errors(Validate(Plates((model, mesh) =>
        {
            model["parameters"]!["knob"] = new JsonObject { ["value"] = 1.0, ["unit"] = "1" };

            if (what == "rotate")
            {
                mesh["rotate"] = new JsonArray(
                    new JsonObject { ["about"] = "z", ["halfTurns"] = new JsonObject { ["expression"] = "knob", ["unit"] = "1" } });
            }
            else
            {
                mesh["scale"] = new JsonObject { ["expression"] = "knob", ["unit"] = "1" };
            }

            model["fields"]![0]!["solve3d"]!["stages"] = new JsonArray(
                new JsonObject { ["name"] = "hold", ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" } },
                new JsonObject
                {
                    ["name"] = "changed",
                    ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
                    ["set"] = new JsonObject { ["knob"] = new JsonObject { ["value"] = 1.25, ["unit"] = "1" } },
                });
        })));

        Assert.Contains(errors, e => e.Constraint.Contains("'changed'", StringComparison.Ordinal)
            && e.Constraint.Contains("upper", StringComparison.Ordinal));
    }

    /// <summary>The schema an agent reads carries the scale and the turns, with what each means.</summary>
    [Fact]
    public void TheSchemaCarriesTheScaleAndTheTurns()
    {
        var (exit, stdout, _) = Invoke("schema");

        Assert.Equal(0, exit);
        Assert.Contains("\"rotate\"", stdout, StringComparison.Ordinal);
        Assert.Contains("\"halfTurns\"", stdout, StringComparison.Ordinal);
        Assert.Contains("\"about\"", stdout, StringComparison.Ordinal);
        Assert.Contains("how many times its file", stdout, StringComparison.Ordinal);
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(exit == 0 && stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static JsonElement Validate(string path)
    {
        var (exit, stdout, stderr) = Invoke("validate", path, "--json");

        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static List<(string Code, string Path, string Constraint)> Errors(JsonElement outcome) =>
        outcome.TryGetProperty("errors", out var errors)
            ? [.. errors.EnumerateArray().Select(e => (
                e.GetProperty("code").GetString()!, e.GetProperty("path").GetString()!, e.GetProperty("constraint").GetString()!))]
            : [];

    private static (int Exit, string Stdout, string Stderr) Invoke(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
