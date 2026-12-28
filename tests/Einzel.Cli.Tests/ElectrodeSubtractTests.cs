using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A shape cut out of a volume electrode (<c>subtract</c>, schema 0.21), through the command line.
/// </summary>
/// <remarks>
/// The model is the corpus's two square plates 10 mm apart, with the detector moved behind
/// the far plate. With the plate whole the ion released between them ends on it; with a hole
/// in it on the ion's line, the ion goes through and reaches the detector. That is the whole
/// claim, and neither half comes from this engine.
/// </remarks>
public sealed class ElectrodeSubtractTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-subtract-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static JsonObject Length(string expression) =>
        new() { ["expression"] = expression, ["unit"] = "mm" };

    /// <summary>A bore of the given radius through the far plate, on the ion's line.</summary>
    /// <remarks>
    /// Every length is a parameter, because the expression grammar has no unit literals: a
    /// bare 2 is a number and not two millimeters.
    /// </remarks>
    private static JsonObject Bore(string radius = "boreRadius", string shape = "cylinder", string centerX = "0") => new()
    {
        ["shape"] = shape,
        ["axis"] = "z",
        ["centerX"] = Length(centerX),
        ["centerY"] = Length("0"),
        ["radius"] = Length(radius),
        ["lower"] = Length("halfGap - clear"),
        ["upper"] = Length("halfGap + plateThickness + clear"),
    };

    private static JsonObject Millimeters(double value) => new() { ["value"] = value, ["unit"] = "mm" };

    private string Plates(Action<JsonObject, JsonArray>? edit)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var path = Path.Combine(_root, "models", "plates-" + Guid.NewGuid().ToString("N")[..8] + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "parallel-plate-gap-3d").Exit);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        model["schemaVersion"] = "0.21";

        var parameters = model["parameters"]!.AsObject();

        parameters["clear"] = Millimeters(1.0);
        parameters["behindPlate"] = Millimeters(3.0);
        parameters["boreRadius"] = Millimeters(2.0);
        parameters["wideBore"] = Millimeters(2.5);
        parameters["offLine"] = Millimeters(10.0);
        parameters["rodRadius"] = Millimeters(1.0);

        // The detector goes 3 mm behind the far plate, so reaching it means passing the plate.
        model["detector"]!["planePoint"] = new JsonObject
        {
            ["expression"] = new JsonArray("0", "0", "halfGap + plateThickness + behindPlate"),
            ["unit"] = "mm",
        };

        var electrodes = model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray();

        edit?.Invoke(model, electrodes);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private static JsonObject Upper(JsonArray electrodes) =>
        electrodes.Select(e => e!.AsObject()).Single(e => (string?)e["name"] == "upper");

    [Fact]
    public void AnIonGoesThroughAHoleAndEndsOnThePlateWithoutOne()
    {
        var whole = Run(Plates(null));
        var holed = Run(Plates((_, electrodes) => Upper(electrodes)["subtract"] = new JsonArray(Bore())));

        var wholeEnd = whole.GetProperty("finalPositionMm")[2].GetDouble();
        var holedEnd = holed.GetProperty("finalPositionMm")[2].GetDouble();

        output.WriteLine(
            $"whole plate: {whole.GetProperty("outcome").GetString()} at z = {wholeEnd:F4} mm; "
            + $"with a 2 mm bore: {holed.GetProperty("outcome").GetString()} at z = {holedEnd:F4} mm");

        // The plate's near face is at halfGap = 5 mm and the detector at 5 + 1 + 3 = 9 mm.
        Assert.Equal("StruckElectrode", whole.GetProperty("outcome").GetString());
        Assert.Equal(5.0, wholeEnd, 6);
        Assert.Equal("StopConditionMet", holed.GetProperty("outcome").GetString());
        Assert.Equal(9.0, holedEnd, 6);
    }

    [Fact]
    public void AHoleOffTheIonsLineLeavesThePlateInItsWay()
    {
        var run = Run(Plates((_, electrodes) =>
            Upper(electrodes)["subtract"] = new JsonArray(Bore(centerX: "offLine"))));

        Assert.Equal("StruckElectrode", run.GetProperty("outcome").GetString());
        Assert.Equal(5.0, run.GetProperty("finalPositionMm")[2].GetDouble(), 6);
    }

    [Fact]
    public void AHoleThatIsNotAConvexShapeIsRefusedAtItsShape()
    {
        var errors = Errors(Validate(Plates((_, electrodes) =>
            Upper(electrodes)["subtract"] = new JsonArray(Bore(shape: "prism")))));

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/1/subtract/0/shape", StringComparison.Ordinal)
            && e.Constraint.Contains("'prism'", StringComparison.Ordinal));
    }

    [Fact]
    public void AHoleThatDoesNotReachItsElectrodeIsRefused()
    {
        var errors = Errors(Validate(Plates((_, electrodes) =>
            Upper(electrodes)["subtract"] = new JsonArray(Bore(centerX: "plateHalfWidth + offLine")))));

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/1/subtract/0", StringComparison.Ordinal)
            && e.Constraint.Contains("does not reach it", StringComparison.Ordinal));
    }

    [Fact]
    public void AHolesOwnMistakeIsLocatedInTheHole()
    {
        var errors = Errors(Validate(Plates((_, electrodes) =>
        {
            var bore = Bore();

            bore["radius"] = new JsonObject { ["value"] = 2.0, ["unit"] = "V" };
            Upper(electrodes)["subtract"] = new JsonArray(bore);
        })));

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/1/subtract/0/radius", StringComparison.Ordinal));
    }

    /// <summary>
    /// A stage may change what an electrode holds and not where its metal is, and a hole is
    /// where metal is not.
    /// </summary>
    [Fact]
    public void AStageThatMovesAHoleIsRefused()
    {
        var path = Plates((model, electrodes) =>
        {
            Upper(electrodes)["subtract"] = new JsonArray(Bore());

            model["fields"]![0]!["solve3d"]!["stages"] = new JsonArray(
                new JsonObject
                {
                    ["name"] = "hold",
                    ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
                },
                new JsonObject
                {
                    ["name"] = "wider",
                    ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
                    ["set"] = new JsonObject
                    {
                        ["boreRadius"] = new JsonObject { ["value"] = 3.0, ["unit"] = "mm" },
                    },
                });
        });

        var errors = Errors(Validate(path));

        foreach (var (errorPath, constraint) in errors)
        {
            output.WriteLine($"{errorPath}: {constraint}");
        }

        Assert.Contains(errors, e => e.Constraint.Contains("'wider'", StringComparison.Ordinal)
            && e.Constraint.Contains("upper", StringComparison.Ordinal));
    }

    /// <summary>
    /// A stage that turns a box is refused as one that moves it is: the turn was not compared
    /// until holes made the comparison one function.
    /// </summary>
    [Fact]
    public void AStageThatTurnsABoxIsRefused()
    {
        var path = Plates((model, electrodes) =>
        {
            model["parameters"]!["turn"] = new JsonObject { ["value"] = 0.0, ["unit"] = "1" };

            var upper = Upper(electrodes);

            upper["tiltAxis"] = "y";
            upper["tiltHalfTurns"] = new JsonObject { ["expression"] = "turn", ["unit"] = "1" };

            model["fields"]![0]!["solve3d"]!["stages"] = new JsonArray(
                new JsonObject
                {
                    ["name"] = "hold",
                    ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
                },
                new JsonObject
                {
                    ["name"] = "turned",
                    ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
                    ["set"] = new JsonObject { ["turn"] = new JsonObject { ["value"] = 0.001, ["unit"] = "1" } },
                });
        });

        var errors = Errors(Validate(path));

        foreach (var (errorPath, constraint) in errors)
        {
            output.WriteLine($"{errorPath}: {constraint}");
        }

        Assert.Contains(errors, e => e.Constraint.Contains("'turned'", StringComparison.Ordinal)
            && e.Constraint.Contains("upper", StringComparison.Ordinal));
    }

    /// <summary>
    /// A rod through a bore at another potential shares no metal with the plate, and is
    /// refused as sharing it when the bore is not there.
    /// </summary>
    [Fact]
    public void ARodThroughABoreIsAllowedAndThroughSolidMetalIsNot()
    {
        static JsonObject Rod() => new()
        {
            ["name"] = "rod",
            ["shape"] = "cylinder",
            ["axis"] = "z",
            ["centerX"] = Length("offLine"),
            ["centerY"] = Length("0"),
            ["radius"] = Length("rodRadius"),
            ["lower"] = Length("halfGap - clear - clear"),
            ["upper"] = Length("halfGap + plateThickness + clear + clear"),
            ["potential"] = new JsonObject { ["value"] = 100.0, ["unit"] = "V" },
        };

        var through = Validate(Plates((_, electrodes) =>
        {
            Upper(electrodes)["subtract"] = new JsonArray(Bore(radius: "wideBore", centerX: "offLine"));
            electrodes.Add(Rod());
        }));

        var solid = Validate(Plates((_, electrodes) => electrodes.Add(Rod())));

        Assert.Empty(Errors(through));
        Assert.Contains(Errors(solid), e => e.Constraint.Contains("rod", StringComparison.Ordinal)
            && e.Constraint.Contains("upper", StringComparison.Ordinal));
    }

    /// <summary>A model with no hole is written back with no mention of one.</summary>
    [Fact]
    public void AModelWithNoHoleIsWrittenWithoutOne()
    {
        var path = Plates(null);

        var (exit, stdout, stderr) = Invoke("outline", path, "--set", "gap=10");

        Assert.True(exit == 0, stdout + stderr);
        Assert.DoesNotContain("subtract", File.ReadAllText(path), StringComparison.Ordinal);
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static JsonElement Validate(string path)
    {
        var (exit, stdout, stderr) = Invoke("validate", path, "--json");

        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static List<(string Path, string Constraint)> Errors(JsonElement outcome) =>
        outcome.TryGetProperty("errors", out var errors)
            ? [.. errors.EnumerateArray().Select(e => (e.GetProperty("path").GetString()!, e.GetProperty("constraint").GetString()!))]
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

    /// <summary>A sheet cuts nothing, and is refused as a line is in the plane; the same shape with a thickness is a hole.</summary>
    [Theory]
    [InlineData("halfGap", false)]
    [InlineData("halfGap + plateThickness", true)]
    public void AHoleWithNoThicknessIsRefused(string upper, bool cuts)
    {
        foreach (var shape in new[] { "cylinder", "box" })
        {
            var hole = new JsonObject { ["shape"] = shape };

            if (shape == "box")
            {
                (hole["minX"], hole["maxX"]) = (Length("-boreRadius"), Length("boreRadius"));
                (hole["minY"], hole["maxY"]) = (Length("-boreRadius"), Length("boreRadius"));
                (hole["minZ"], hole["maxZ"]) = (Length("halfGap"), Length(upper));
            }
            else
            {
                hole = Bore();
                (hole["lower"], hole["upper"]) = (Length("halfGap"), Length(upper));
            }

            var model = Plates((_, electrodes) => Upper(electrodes)["subtract"] = new JsonArray(hole));

            if (cuts)
            {
                Assert.Equal(0, Invoke("validate", model).Exit);
                continue;
            }

            var refusal = Assert.Single(Errors(Validate(model)));

            Assert.EndsWith("/electrodes/1/subtract/0", refusal.Path, StringComparison.Ordinal);
            output.WriteLine(refusal.Constraint);
        }
    }
}
