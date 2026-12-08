using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The conversion dynodes behind the linear ion trap's two slits, against Figure 3 of Schwartz,
/// Senko and Syka (2002): ions leaving anywhere along the slot at 100 eV and at 10 keV all land
/// on the dynode.
/// </summary>
/// <remarks>
/// The figure is a top view, so it gives the dynode's footprint and where the ions land and not
/// how high the dynode sits; the heights are fitted to the landing points and the bands here are
/// the figure's values with the fit's residual: about 26 mm behind the rod at 100 eV, where the
/// model lands 30 to 32, and about 44 mm at 10 keV, where it lands 43 to 44. The ions start just
/// behind the rod with a set energy, as the paper's did, so the trap's own mesh is coarsened.
/// Launched from the end of the slot, the hardest place: from its middle they land at 30.3 and
/// 42.8 mm.
/// </remarks>
public sealed class LinearIonTrapDynodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-lit-dynode-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(100.0, 13.5, 26.0, 34.0)]
    [InlineData(10000.0, 13.5, 40.0, 47.0)]
    public void AnIonLeavingTheSlotLandsOnTheDynode(double energyVolts, double alongSlotMm, double nearest, double farthest)
    {
        var right = Land(+1, energyVolts, alongSlotMm);
        var left = Land(-1, energyVolts, alongSlotMm);

        output.WriteLine($"{energyVolts} eV from z = {alongSlotMm} mm: {right.Surface} at {right.BehindRod:F1} mm behind the rod, z = {right.Z:F1}; {left.Surface} at {left.BehindRod:F1}, z = {left.Z:F1}");

        Assert.StartsWith("dynodeRight", right.Surface);
        Assert.StartsWith("dynodeLeft", left.Surface);
        Assert.InRange(right.BehindRod, nearest, farthest);

        // The two detectors are mirror images, each on a mesh of its own.
        Assert.Equal(right.BehindRod, left.BehindRod, 0.5);
        Assert.Equal(right.Z, left.Z, 0.5);

        // The round dynode draws the ions toward its middle along the slot.
        Assert.True(Math.Abs(right.Z) <= Math.Abs(alongSlotMm) * 0.75);
    }

    private (string Surface, double BehindRod, double Z) Land(int side, double energyVolts, double alongSlotMm)
    {
        var name = $"{(side > 0 ? "right" : "left")}-{energyVolts}-{alongSlotMm}";
        var model = JsonNode.Parse(Einzel.Library.DeviceTemplates.Read("linear-ion-trap-3d"))!.AsObject();
        var parameters = model["parameters"]!.AsObject();

        parameters["cellSize"]!["value"] = 2.0;
        parameters["launchZ"] = new JsonObject { ["value"] = alongSlotMm, ["unit"] = "mm", ["description"] = "test: where along the slot" };

        var sign = side > 0 ? "" : "-";
        var source = model["source"]!.AsObject();
        source["position"] = new JsonObject
        {
            ["expression"] = new JsonArray($"{sign}(domainHalfWidth + 0.2 * housingClearance)", "0", "launchZ"),
            ["unit"] = "mm",
        };
        source["direction"] = new JsonObject { ["value"] = new JsonArray(side, 0, 0) };
        source["accelerationPotential"] = new JsonObject { ["value"] = energyVolts, ["unit"] = "V" };
        model["transport"]!.AsObject().Remove("gas");

        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", name + ".json");
        File.WriteAllText(path, model.ToJsonString());

        var (exit, stdout, stderr) = Run("run", path, "--json", "--progress", "0", "--project", _root);
        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        using var document = JsonDocument.Parse(stdout);

        // The per-ion ledger names the surface an ion ended on; the template's cloud is one ion.
        var landed = document.RootElement.GetProperty("ensemble").GetProperty("events")[0];
        Assert.Equal("StruckElectrode", landed.GetProperty("outcome").GetString());

        // The dynodes are the template's detectors (detector.collectors), so an ion that lands
        // on one has arrived, and the run says where.
        var ensemble = document.RootElement.GetProperty("ensemble");
        Assert.Equal(1, ensemble.GetProperty("arrived").GetInt32());
        Assert.StartsWith(side > 0 ? "dynodeRight" : "dynodeLeft", ensemble.GetProperty("arrivedAt")[0].GetProperty("surface").GetString());

        var rodBack = 12.75;

        return (
            landed.GetProperty("surface").GetString() ?? "",
            Math.Abs(landed.GetProperty("xMm").GetDouble()) - rodBack,
            landed.GetProperty("zMm").GetDouble());
    }

    private static (int Exit, string Stdout, string Stderr) Run(params string[] args)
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
