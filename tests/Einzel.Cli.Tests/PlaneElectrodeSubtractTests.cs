using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A shape cut out of a cross-section electrode, from the document to the run: what the
/// validator refuses and where, and what a flight through one does.
/// </summary>
/// <remarks>
/// The corpus's slit is two grounded jaws, so its field is exactly zero and its
/// transmission is arithmetic. Written as one plate with a slot cut through it, it is the
/// same instrument, and has to give the same ions to the same places.
/// </remarks>
public sealed class PlaneElectrodeSubtractTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-plane-subtract-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static JsonObject Mm(double value) => new() { ["value"] = value, ["unit"] = "mm" };

    private static JsonObject MmOf(string expression) => new() { ["expression"] = expression, ["unit"] = "mm" };

    private static JsonObject Volts(double value) => new() { ["value"] = value, ["unit"] = "V" };

    private static JsonObject Plate(string name = "plate", double volts = 0.0) => new()
    {
        ["name"] = name,
        ["shape"] = "rectangle",
        ["minX"] = Mm(0), ["maxX"] = Mm(1), ["minY"] = Mm(-10), ["maxY"] = Mm(10),
        ["potential"] = Volts(volts),
    };

    /// <summary>A slot through the plate, a millimeter either side of the axis, carried past both faces.</summary>
    private static JsonObject Slot(double halfHeight = 1.0, double centreY = 0.0) => new()
    {
        ["shape"] = "rectangle",
        ["minX"] = Mm(-0.5), ["maxX"] = Mm(1.5),
        ["minY"] = Mm(centreY - halfHeight), ["maxY"] = Mm(centreY + halfHeight),
    };

    /// <summary>The electrode with these shapes cut out of it.</summary>
    private static JsonObject Cut(JsonObject electrode, params JsonNode[] holes)
    {
        electrode["subtract"] = new JsonArray(holes);
        return electrode;
    }

    private static JsonObject Disc(string? name, double x, double y, double radius, double? volts = null)
    {
        var disc = new JsonObject
        {
            ["shape"] = "disc",
            ["centreX"] = Mm(x), ["centreY"] = Mm(y), ["radius"] = Mm(radius),
        };

        if (name is not null)
        {
            disc["name"] = name;
            disc["potential"] = Volts(volts ?? 0.0);
        }

        return disc;
    }

    /// <summary>The corpus's slit, with its electrodes replaced.</summary>
    private string Slit(Action<JsonObject, JsonArray>? edit)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var path = Path.Combine(_root, "models", "slit-" + Guid.NewGuid().ToString("N")[..8] + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "slit-transmission").Exit);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        model["schemaVersion"] = "0.25";

        var electrodes = model["fields"]![0]!["solve"]!["electrodes"]!.AsArray();

        edit?.Invoke(model, electrodes);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    /// <summary>
    /// One plate with a slot through it passes the ions the two jaws pass and stops the
    /// rest: the same count arrives, and the plate takes what the two jaws took between them.
    /// </summary>
    [Fact]
    public void ASlottedPlateTransmitsWhatTheTwoJawsDo()
    {
        var jaws = Run(Slit(null));
        var slotted = Run(Slit((_, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Cut(Plate(), Slot()));
        }));

        var whole = Run(Slit((_, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Plate());
        }));

        static (int Arrived, int Lost) Count(JsonElement run)
        {
            var ensemble = run.GetProperty("ensemble");
            var lost = ensemble.GetProperty("losses").EnumerateArray().Sum(l => l.GetProperty("ions").GetInt32());

            return (ensemble.GetProperty("arrived").GetInt32(), lost);
        }

        var (jawArrived, jawLost) = Count(jaws);
        var (slotArrived, slotLost) = Count(slotted);
        var (wholeArrived, wholeLost) = Count(whole);

        output.WriteLine(
            $"two jaws: {jawArrived} arrive, {jawLost} lost; one slotted plate: {slotArrived} arrive, {slotLost} lost; "
            + $"the plate with no slot: {wholeArrived} arrive, {wholeLost} lost");

        Assert.Equal(2000, jawArrived + jawLost);
        Assert.InRange(jawArrived, 1300, 1430);
        Assert.Equal(jawArrived, slotArrived);
        Assert.Equal(jawLost, slotLost);

        // Every lost ion is the plate's, by name.
        var named = slotted.GetProperty("ensemble").GetProperty("losses").EnumerateArray().Single();

        Assert.Contains("plate", named.GetProperty("surface").GetString(), StringComparison.Ordinal);

        // And with no slot nothing arrives.
        Assert.Equal(0, wholeArrived);
        Assert.Equal(2000, wholeLost);
    }

    /// <summary>A slot off the beam's line leaves the plate in its way.</summary>
    [Fact]
    public void ASlotOffTheBeamsLineStopsTheBeam()
    {
        var run = Run(Slit((model, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Cut(Plate(), Slot(centreY: 7.0)));

            // One ion, on the axis.
            model["source"]!.AsObject().Remove("cloud");
        }));

        Assert.Equal("StruckElectrode", run.GetProperty("outcome").GetString());
        Assert.Equal(0.0, run.GetProperty("finalPositionMm")[0].GetDouble(), 6);
    }

    [Fact]
    public void AHoleThatIsNotARectangleOrADiscIsRefusedAtItsShape()
    {
        var errors = Errors(Validate(Slit((_, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Cut(Plate(), new JsonObject { ["shape"] = "polygon" }));
        })));

        var refusal = Assert.Single(errors);

        Assert.Equal("/fields/0/solve/electrodes/0/subtract/0/shape", refusal.Path);
        Assert.Contains("rectangle or a disc", refusal.Constraint, StringComparison.Ordinal);
    }

    [Fact]
    public void AHoleInAnEdgeProfileIsRefused()
    {
        var errors = Errors(Validate(Slit((_, electrodes) => electrodes.Add(new JsonObject
        {
            ["name"] = "board",
            ["shape"] = "edgeProfile",
            ["edge"] = "top",
            ["profile"] = new JsonArray(
                new JsonObject { ["at"] = Mm(-20), ["potential"] = Volts(0) },
                new JsonObject { ["at"] = Mm(20), ["potential"] = Volts(0) }),
            ["subtract"] = new JsonArray(Slot()),
        }))));

        foreach (var (path, constraint) in errors)
        {
            output.WriteLine($"{path}: {constraint}");
        }

        Assert.Contains(errors, e => e.Path.EndsWith("/electrodes/2/subtract", StringComparison.Ordinal)
            && e.Constraint.Contains("edge profile", StringComparison.Ordinal));
    }

    [Fact]
    public void AHoleThatDoesNotReachItsElectrodeIsRefused()
    {
        var errors = Errors(Validate(Slit((_, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Cut(Plate(), Disc(null, 8, 0, 1)));
        })));

        var refusal = Assert.Single(errors);

        Assert.Equal("/fields/0/solve/electrodes/0/subtract/0", refusal.Path);
        Assert.Contains("does not reach it", refusal.Constraint, StringComparison.Ordinal);
    }

    [Fact]
    public void AHoleWithNoInsideIsRefused()
    {
        var line = Slot();

        line["maxY"] = Mm(-1.0);

        var errors = Errors(Validate(Slit((_, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Cut(Plate(), line));
        })));

        var refusal = Assert.Single(errors);

        Assert.Equal("/fields/0/solve/electrodes/0/subtract/0", refusal.Path);
        Assert.Contains("no inside", refusal.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A mistake in a hole is reported at the hole's own property.</summary>
    [Fact]
    public void AHolesOwnMistakeIsLocatedInTheHole()
    {
        var disc = Disc(null, 0.5, 0, 1);

        disc.Remove("radius");

        var errors = Errors(Validate(Slit((_, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(Cut(Plate(), disc));
        })));

        Assert.Contains(errors, e => e.Path == "/fields/0/solve/electrodes/0/subtract/0/radius");
    }

    /// <summary>A stage may change what a plate holds, and not the hole through it.</summary>
    [Fact]
    public void AStageThatMovesAHoleIsRefused()
    {
        static JsonObject Stage(string name, JsonObject? set) =>
            set is null
                ? new JsonObject { ["name"] = name, ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" } }
                : new JsonObject { ["name"] = name, ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" }, ["set"] = set };

        string Staged(string parameter, JsonObject to) => Slit((model, electrodes) =>
        {
            model["parameters"] = new JsonObject
            {
                ["slotHalfHeight"] = Mm(1.0),
                ["plateVolts"] = Volts(0.0),
            };

            var slot = Slot();

            slot["minY"] = MmOf("-slotHalfHeight");
            slot["maxY"] = MmOf("slotHalfHeight");

            var plate = Plate();

            plate["potential"] = new JsonObject { ["expression"] = "plateVolts", ["unit"] = "V" };
            plate["subtract"] = new JsonArray(slot);

            electrodes.Clear();
            electrodes.Add(plate);

            model["fields"]![0]!["solve"]!["stages"] = new JsonArray(
                Stage("hold", null), Stage("changed", new JsonObject { [parameter] = to }));
        });

        var moved = Errors(Validate(Staged("slotHalfHeight", Mm(2.0))));
        var held = Errors(Validate(Staged("plateVolts", Volts(50.0))));

        foreach (var (path, constraint) in moved)
        {
            output.WriteLine($"{path}: {constraint}");
        }

        Assert.Contains(moved, e => e.Constraint.Contains("'changed'", StringComparison.Ordinal)
            && e.Constraint.Contains("moves electrode 'plate'", StringComparison.Ordinal));
        Assert.Empty(held);
    }

    /// <summary>
    /// A rod at another potential may pass through a bore and may not pass through the
    /// metal: the overlap check asks about the metal the hole leaves.
    /// </summary>
    [Fact]
    public void ARodThroughABoreIsAllowedAndThroughSolidMetalIsNot()
    {
        static JsonObject Block() => new()
        {
            ["name"] = "block",
            ["shape"] = "rectangle",
            ["minX"] = Mm(-6), ["maxX"] = Mm(6), ["minY"] = Mm(-6), ["maxY"] = Mm(6),
            ["potential"] = Volts(0),
        };

        string With(JsonObject block, JsonObject rod) => Slit((model, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(block);
            electrodes.Add(rod);

            // Off to one side, clear of the block.
            model["source"]!["position"] = new JsonObject { ["value"] = new JsonArray(-15, 8, 0), ["unit"] = "mm" };
        });

        var through = Errors(Validate(With(
            Cut(Block(), Disc(null, 0, 0, 3)), Disc("rod", 0, 0, 1, 100))));

        var fits = Errors(Validate(With(
            Cut(Block(), Disc(null, 0, 0, 1)), Disc("rod", 0, 0, 1, 100))));

        var solid = Errors(Validate(With(Block(), Disc("rod", 0, 0, 1, 100))));

        var beside = Errors(Validate(With(
            Cut(Block(), Disc(null, 3, 0, 2)), Disc("rod", -3, 0, 1, 100))));

        Assert.Empty(through);
        Assert.Empty(fits);
        Assert.Contains(solid, e => e.Constraint.Contains("rod", StringComparison.Ordinal)
            && e.Constraint.Contains("block", StringComparison.Ordinal));
        Assert.Contains(beside, e => e.Constraint.Contains("rod", StringComparison.Ordinal)
            && e.Constraint.Contains("block", StringComparison.Ordinal));
    }

    /// <summary>A repeated plate carries its hole, and the hole's expressions see the index.</summary>
    [Fact]
    public void ARepeatedPlateCarriesItsHole()
    {
        string Stack(string slotCentre) => Slit((model, electrodes) =>
        {
            electrodes.Clear();
            electrodes.Add(new JsonObject
            {
                ["name"] = "plate",
                ["shape"] = "rectangle",
                ["repeat"] = new JsonObject { ["count"] = new JsonObject { ["value"] = 3, ["unit"] = "1" }, ["index"] = "k" },
                ["minX"] = MmOf("4 * k * unit"), ["maxX"] = MmOf("(4 * k + 1) * unit"),
                ["minY"] = Mm(-10), ["maxY"] = Mm(10),
                ["potential"] = Volts(0),
                ["subtract"] = new JsonArray(new JsonObject
                {
                    ["shape"] = "rectangle",
                    ["minX"] = MmOf("(4 * k - 0.5) * unit"), ["maxX"] = MmOf("(4 * k + 1.5) * unit"),
                    ["minY"] = MmOf($"({slotCentre}) * unit - unit"), ["maxY"] = MmOf($"({slotCentre}) * unit + unit"),
                }),
            });

            model["parameters"] = new JsonObject { ["unit"] = Mm(1.0) };
            model["source"]!.AsObject().Remove("cloud");
        });

        // Every plate's slot on the axis: the ion goes through all three.
        var aligned = Run(Stack("0"));

        // Each plate's slot 4 mm further off the axis than the last: through the first, onto the second.
        var stepped = Run(Stack("4 * k"));

        Assert.Equal("StopConditionMet", aligned.GetProperty("outcome").GetString());
        Assert.Equal("StruckElectrode", stepped.GetProperty("outcome").GetString());
        Assert.Equal(4.0, stepped.GetProperty("finalPositionMm")[0].GetDouble(), 6);
    }

    /// <summary>The generated schema describes a cross-section hole.</summary>
    [Fact]
    public void TheSchemaCarriesIt()
    {
        var (exit, stdout, _) = Invoke("schema");

        Assert.Equal(0, exit);
        Assert.Contains("cut out of a cross-section electrode", stdout, StringComparison.Ordinal);
    }

    /// <summary>A model with no hole is written back with no mention of one.</summary>
    [Fact]
    public void AModelWithNoHoleIsWrittenWithoutOne()
    {
        var path = Slit((model, _) => model["parameters"] = new JsonObject { ["unit"] = Mm(1.0) });

        var (exit, stdout, stderr) = Invoke("outline", path, "--set", "unit=2");

        Assert.True(exit == 0, stdout + stderr);
        Assert.DoesNotContain("subtract", File.ReadAllText(path), StringComparison.Ordinal);
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(stdout.TrimStart().StartsWith('{') && !stdout.Contains("\"ran\": false", StringComparison.Ordinal), $"exit {exit}: {stdout}{stderr}");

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
}
