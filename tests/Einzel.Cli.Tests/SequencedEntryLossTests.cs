using System.Text.Json;
using System.Text.Json.Nodes;

namespace Einzel.Cli.Tests;

/// <summary>
/// A packet seeded partly inside a conductor loses that part by name, whether the run is
/// stepped whole or as a sequence (ACC-5: every launched ion appears exactly once).
/// </summary>
/// <remarks>
/// The sequenced leg emptied the cells inside metal and dropped the count, so its ledger was
/// short by whatever the seed overlapped. Found on the tandem mobility tunnel, whose
/// two-millimetre launch cloud puts exp(-2) of itself outside a four-millimetre bore: 100,000
/// launched, 82,003 held, 3,642 on named rings and 14,355 nowhere.
/// </remarks>
public sealed class SequencedEntryLossTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-entry-loss-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void ASequencedRunNamesWhatItsSeedLeftInMetal()
    {
        var whole = Run(sequenced: false);
        var phased = Run(sequenced: true);

        var wholeLoss = Loss(whole.GetProperty("diffusion").GetProperty("losses"));
        var phasedLoss = Loss(phased.GetProperty("sequence").GetProperty("losses"));

        // A grounded plate half a sigma off the seed's centre: 0.3085 of a 1 mm Gaussian lies past it.
        Assert.InRange(wholeLoss, 2700.0, 3500.0);
        // The wholly diffusive result reports whole ions.
        Assert.Equal(wholeLoss, phasedLoss, 1.0);

        // And the sequenced ledger closes on what was launched.
        var sequence = phased.GetProperty("sequence");
        var held = sequence.GetProperty("phases")[0].GetProperty("population").GetDouble();
        var arrived = sequence.GetProperty("arrivedIons").GetDouble();
        var lost = sequence.GetProperty("losses").EnumerateArray().Sum(l => l.GetProperty("ions").GetDouble());

        Assert.Equal(10000.0, held + arrived + lost, 0.5);
    }

    private static double Loss(JsonElement losses) =>
        losses.EnumerateArray()
            .Where(l => l.GetProperty("surface").GetString() == "plate")
            .Sum(l => l.GetProperty("ions").GetDouble());

    private JsonElement Run(bool sequenced)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var path = Path.Combine(_root, "models", sequenced ? "phased.json" : "whole.json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "drift-tube-diffusion").Exit);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["schemaVersion"] = "0.17";
        model["transport"]!["maximumFlightTime"] = new JsonObject { ["value"] = 50, ["unit"] = "us" };

        // Everything grounded, so the solve adds no field: only its metal matters.
        model["fields"]!.AsArray().Add(JsonNode.Parse("""
            { "type": "solved2d", "solve": {
                "minX": { "value": -2, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" },
                "minY": { "value": -6, "unit": "mm" }, "maxY": { "value": 6, "unit": "mm" },
                "cellSize": { "value": 0.25, "unit": "mm" }, "boundaryIsDiscontinuous": false,
                "electrodes": [ { "name": "plate", "shape": "rectangle",
                    "minX": { "value": -1, "unit": "mm" }, "maxX": { "value": 5, "unit": "mm" },
                    "minY": { "value": 0.5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } } ] } }
            """));

        if (sequenced)
        {
            model["sequence"] = new JsonArray(
                new JsonObject { ["name"] = "only", ["duration"] = new JsonObject { ["value"] = 50, ["unit"] = "us" } });
        }

        File.WriteAllText(path, model.ToJsonString());

        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(exit == 0, stdout + stderr);

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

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
