using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Core.Geometry;
using Einzel.Core.Tests;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// An electrode read from a STEP file (<c>"shape": "mesh"</c> naming one, schema 0.29), through the command line.
/// </summary>
/// <remarks>
/// The model is the corpus's two square plates with one of them taken away and put back as a
/// STEP file of the same box, so the run has an answer the reader had no part in: the flight
/// time of the model as shipped, with the plate typed. The files a CAD program wrote are held
/// to that program's own measures in <c>Einzel.Core.Tests</c>; one of them is run here.
/// </remarks>
public sealed class StepElectrodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-step-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The corpus plate, 40 mm square and 1 mm thick about its own middle, as a STEP file.</summary>
    private static byte[] PlateStep(string unit = "mm", double thickness = 1.0) =>
        StepSolids.Box(new Vec3(-20, -20, -thickness / 2), new Vec3(20, 20, thickness / 2), unit);

    private string Plates(Action<JsonObject, JsonObject>? edit = null, byte[]? file = null, string name = "upper.step")
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var folder = Path.Combine(_root, "models");
        var path = Path.Combine(folder, "plates-" + Guid.NewGuid().ToString("N")[..8] + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "parallel-plate-gap-3d").Exit);
        Directory.CreateDirectory(Path.Combine(folder, "parts"));
        File.WriteAllBytes(Path.Combine(folder, "parts", name), file ?? PlateStep());

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var electrodes = model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray();
        var typed = electrodes.Select(e => e!.AsObject()).Single(e => (string?)e["name"] == "upper");
        var mesh = new JsonObject
        {
            ["name"] = "upper",
            ["shape"] = "mesh",
            ["file"] = "parts/" + name,
            ["offsetZ"] = new JsonObject { ["expression"] = "halfGap + plateThickness / 2", ["unit"] = "mm" },
            ["potential"] = typed["potential"]!.DeepClone(),
        };

        model["schemaVersion"] = "0.29";
        electrodes[electrodes.IndexOf(typed)] = mesh;
        edit?.Invoke(model, mesh);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    [Fact]
    public void APlateReadFromAStepFileFliesAsThePlateTyped()
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var typedPath = Path.Combine(_root, "models", "typed.json");

        Assert.Equal(0, Invoke("new", typedPath, "--from-example", "parallel-plate-gap-3d").Exit);

        var typed = Run(typedPath).GetProperty("flightTime").GetProperty("value").GetDouble();

        // The file's own unit, with none given; the same given and agreeing; and the same
        // plate written in inches in a file that says so.
        var read = Run(Plates()).GetProperty("flightTime").GetProperty("value").GetDouble();
        var told = Run(Plates((_, mesh) => mesh["fileUnit"] = "mm")).GetProperty("flightTime").GetProperty("value").GetDouble();
        var inches = Run(Plates(file: StepSolids.Box(
            new Vec3(-20 / 25.4, -20 / 25.4, -0.5 / 25.4), new Vec3(20 / 25.4, 20 / 25.4, 0.5 / 25.4), "inch")))
            .GetProperty("flightTime").GetProperty("value").GetDouble();

        output.WriteLine($"plate typed: {typed:R} us; from a STEP file: {read:R} us ({(read - typed) / typed:E2}); in inches: {inches:R} us ({(inches - typed) / typed:E2})");

        // The closed form the example is held to is sqrt(2 d m / (q E)) = 0.910572113 us.
        Assert.InRange(typed, 0.9105, 0.9106);
        Assert.True(Math.Abs(read - typed) <= 1e-9 * typed, $"{read:R} against {typed:R}");
        Assert.Equal(read, told);
        Assert.True(Math.Abs(inches - typed) <= 1e-9 * typed, $"{inches:R} against {typed:R}");
    }

    [Fact]
    public void AStepFilesUnitIsItsOwnAndAModelThatDisagreesIsRefused()
    {
        // A plate written in millimeters, in a model that says meters.
        var clash = Errors(Validate(Plates((_, mesh) => mesh["fileUnit"] = "m")));

        Assert.Contains(clash, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal)
            && e.Constraint.Contains("0.001 m", StringComparison.Ordinal) && e.Constraint.Contains("fileUnit says 1 m", StringComparison.Ordinal));

        // A file that does not say, in a model that does not either: the unit is required, as for STL.
        var silent = Errors(Validate(Plates(file: PlateStep("none"))));

        Assert.Contains(silent, e => e.Code == "UNITS_REQUIRED" && e.Path.EndsWith("/electrodes/1/fileUnit", StringComparison.Ordinal));

        // And with it given, the file is read in it.
        Assert.Empty(Errors(Validate(Plates((_, mesh) => mesh["fileUnit"] = "mm", PlateStep("none")))));

        // A file named as STEP that is not one is an STL file, and must be given its unit.
        var misnamed = Errors(Validate(Plates(file: Encoding.ASCII.GetBytes("solid plate\nendsolid plate\n"))));

        Assert.Contains(misnamed, e => e.Code == "UNITS_REQUIRED" && e.Path.EndsWith("/electrodes/1/fileUnit", StringComparison.Ordinal));

        // A STEP file under another name is still read as what it is.
        Assert.Empty(Errors(Validate(Plates((_, mesh) => mesh["fileUnit"] = "mm", name: "upper.dat"))));
    }

    [Fact]
    public void TheChordToleranceBelongsToAStepFileAndIsALengthAboveZero()
    {
        Assert.Empty(Errors(Validate(Plates((_, mesh) => mesh["chordTolerance"] = Length(0.01)))));

        var zero = Errors(Validate(Plates((_, mesh) => mesh["chordTolerance"] = Length(0))));
        var volts = Errors(Validate(Plates((_, mesh) => mesh["chordTolerance"] = new JsonObject { ["value"] = 1, ["unit"] = "V" })));
        var tiny = Errors(Validate(Plates((_, mesh) => mesh["chordTolerance"] = Length(1e-9))));

        Assert.Contains(zero, e => e.Code == "VALUE_OUT_OF_BOUNDS" && e.Path.EndsWith("/electrodes/1/chordTolerance", StringComparison.Ordinal));
        Assert.Contains(volts, e => e.Path.EndsWith("/electrodes/1/chordTolerance", StringComparison.Ordinal));
        Assert.Contains(tiny, e => e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal)
            && e.Constraint.Contains("ten-millionth", StringComparison.Ordinal));

        // On an STL file it would change nothing, and on a typed shape it means nothing.
        var stl = Errors(Validate(Plates(
            (_, mesh) =>
            {
                mesh["fileUnit"] = "mm";
                mesh["chordTolerance"] = Length(0.01);
            },
            Encoding.ASCII.GetBytes("solid plate\nendsolid plate\n"),
            "upper.stl")));
        var typed = Errors(Validate(Plates((model, _) =>
            model["fields"]![0]!["solve3d"]!["electrodes"]![0]!["chordTolerance"] = Length(0.01))));

        Assert.Contains(stl, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/1/chordTolerance", StringComparison.Ordinal));
        Assert.Contains(typed, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/0/chordTolerance", StringComparison.Ordinal));
    }

    [Fact]
    public void WhatTheReaderDoesNotReadIsRefusedAtTheFileByName()
    {
        var text = Encoding.ASCII.GetString(PlateStep());

        var assembly = Errors(Validate(Plates(file: Encoding.ASCII.GetBytes(text.Replace(
            "ENDSEC;\nEND-ISO", "#9000 = NEXT_ASSEMBLY_USAGE_OCCURRENCE('1','','',#1,#2,$);\nENDSEC;\nEND-ISO", StringComparison.Ordinal)))));
        var open = Errors(Validate(Plates(file: Encoding.ASCII.GetBytes(DropOneFace(text)))));
        var cut = Errors(Validate(Plates(file: Encoding.ASCII.GetBytes(text[..(text.Length / 2)]))));

        Assert.Contains(assembly, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal)
            && e.Constraint.Contains("assembly", StringComparison.Ordinal));
        Assert.Contains(open, e => e.Code == "VALUE_OUT_OF_BOUNDS" && e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal)
            && e.Constraint.Contains("not a closed surface", StringComparison.Ordinal));
        Assert.Contains(cut, e => e.Code == "SCHEMA_INVALID" && e.Path.EndsWith("/electrodes/1/file", StringComparison.Ordinal)
            && e.Constraint.Contains("STEP file", StringComparison.Ordinal));
    }

    /// <summary>The file with the last face left out of its shell: a box with no lid.</summary>
    private static string DropOneFace(string text)
    {
        var shell = text.IndexOf("CLOSED_SHELL('',(", StringComparison.Ordinal);
        var end = text.IndexOf("))", shell, StringComparison.Ordinal);
        var lastComma = text.LastIndexOf(',', end);

        return text[..lastComma] + text[end..];
    }

    [Fact]
    public void TheFileIsRecordedWithTheRunAndAChangedFileIsDrift()
    {
        var path = Plates();
        var inputs = Run(path).GetProperty("manifest").GetProperty("inputHashes");

        Assert.Contains(inputs.EnumerateObject(), input => input.Name.EndsWith("parts/upper.step", StringComparison.Ordinal));
        Assert.Equal(0, Invoke("verify", "--project", _root).Exit);

        // The same plate a tenth of a millimeter thicker: another part.
        File.WriteAllBytes(Path.Combine(_root, "models", "parts", "upper.step"), PlateStep(thickness: 1.1));

        var (changed, changedOut, changedError) = Invoke("verify", "--project", _root);

        Assert.NotEqual(0, changed);
        Assert.Contains("upper.step", changedOut + changedError, StringComparison.Ordinal);
    }

    [Fact]
    public void ATubeACadProgramWroteIsAnElectrode()
    {
        // The middle tube of the lens SolidCraft wrote: rounded mouths on tori, chamfers on
        // cones and two holes drilled across it, meeting it in B-spline curves. Its bore is
        // 5 mm in radius and its outside 12 mm, from x = 36 to 60 mm.
        var folder = Path.Combine(_root, "models");

        Assert.Equal(0, Invoke("init", _root).Exit);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Data", "solidcraft", "Centre.step"), Path.Combine(folder, "Centre.step"));

        var path = Path.Combine(folder, "tube.json");

        File.WriteAllText(path, """
            {
              "schemaVersion": "0.29",
              "name": "one tube from a CAD program",
              "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
              "source": { "position": { "value": [30, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                          "accelerationPotential": { "value": 1000, "unit": "V" } },
              "detector": { "planePoint": { "value": [66, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
              "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 1, "unit": "ms" } },
              "fields": [ { "type": "solved3d", "solve3d": {
                "minX": { "value": 28, "unit": "mm" }, "maxX": { "value": 68, "unit": "mm" },
                "minY": { "value": -14, "unit": "mm" }, "maxY": { "value": 14, "unit": "mm" },
                "minZ": { "value": -14, "unit": "mm" }, "maxZ": { "value": 14, "unit": "mm" },
                "cellSize": { "value": 1, "unit": "mm" },
                "electrodes": [ { "name": "tube", "shape": "mesh", "file": "Centre.step", "potential": { "value": 100, "unit": "V" } } ]
              } } ]
            }
            """);

        Assert.Empty(Errors(Validate(path)));

        (string Status, string Conductor, double Volts) At(string point)
        {
            var (exit, stdout, stderr) = Invoke("probe", path, "--at-mm", point, "--json");

            Assert.True(exit == 0, stdout + stderr);

            var row = JsonDocument.Parse(stdout).RootElement.GetProperty("samples")[0];

            return (
                row.GetProperty("status").GetString()!,
                row.TryGetProperty("conductor", out var conductor) ? conductor.GetString() ?? string.Empty : string.Empty,
                row.GetProperty("potentialV").GetDouble());
        }

        // In the wall is in the metal; on the axis in the bore is free space, near the tube's potential.
        var wall = At("48,8.5,6");
        var bore = At("48,0,0");
        var hole = At("48,0,8.5");

        output.WriteLine($"in the wall: {wall}; in the bore: {bore}; in a drilled hole: {hole}");
        Assert.Equal("inside-conductor", wall.Status);
        Assert.Equal("tube", wall.Conductor);
        Assert.Equal(100.0, wall.Volts);
        Assert.Equal("ok", bore.Status);
        Assert.InRange(bore.Volts, 90.0, 100.0);
        Assert.Equal("ok", hole.Status);
        Assert.InRange(hole.Volts, 90.0, 100.0);
    }

    private static JsonObject Length(double millimeters) => new() { ["value"] = millimeters, ["unit"] = "mm" };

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
