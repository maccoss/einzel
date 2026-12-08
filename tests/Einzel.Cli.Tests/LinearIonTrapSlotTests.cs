using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Scan-out through the linear ion trap's ejection slits: the cut-away behind each slit has to
/// taper open toward the detector, and the mesh has to resolve the slit.
/// </summary>
/// <remarks>
/// <para>
/// The slit's depth is published - US 6,797,950 gives 1.0 mm for the 0.25 mm slit - and the
/// shape of the metal behind it is not, beyond later patents saying the slots open outward. The
/// template's taper is fitted against the patent's "greater than 80 per cent" and the 2002
/// paper's predicted 88: on 2,000 cooled ions at 128 cells per field radius the shipped shape
/// passes 80.6 per cent and the same cut-away with parallel walls 62.9, the difference landing on
/// the cut-away's walls.
/// </para>
/// <para>
/// Run here on 400 ions, so each fraction carries about two and a half points of counting error
/// and the assertions leave room for it. The ions start as a cooled cloud on the axis rather than
/// at the template's 0.3 mm launch offset, which puts a sixth of them on the rod face beside the
/// slit before the slit's shape has any say.
/// </para>
/// </remarks>
public sealed class LinearIonTrapSlotTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-lit-slot-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Three runs of 400 ions: the shipped taper and the same cut-away with parallel walls, both
    /// at 128 cells per field radius, and the shipped taper at the template's default 32.
    /// </summary>
    /// <remarks>
    /// The 0.25 mm slit is two cells wide at 32 cells per field radius and the scan-out read
    /// there is low by about fifteen points; 128 is converged (256 moves it 0.8 of a point).
    /// </remarks>
    [Fact]
    public void ATaperedCutAwayPassesWhatParallelWallsCatchOnAMeshThatResolvesTheSlit()
    {
        Assert.Equal(0, Run("init", _root).Exit);

        var tapered = ScanOut("tapered", cellsPerRadius: 128, reliefBackRatio: null);
        var parallel = ScanOut("parallel", cellsPerRadius: 128, reliefBackRatio: 8.0);
        var coarse = ScanOut("coarse", cellsPerRadius: 32, reliefBackRatio: null);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"scan-out through both slits: tapered {tapered:P1}, parallel walls {parallel:P1}, tapered at 32 cells {coarse:P1}"));

        Assert.InRange(tapered, 0.72, 0.90);
        Assert.True(tapered - parallel > 0.08, "the taper is what the cut-away's walls would otherwise catch");
        Assert.True(tapered - coarse > 0.07, "the slit needs more than two cells across it");
    }

    /// <summary>
    /// A wide slit or a narrow rod still makes an outline that does not cross itself: the
    /// cut-away's corners are held inside the rod's side.
    /// </summary>
    [Theory]
    [InlineData("slotXPlus", 0.75)]
    [InlineData("slotXMinus", 2.0)]
    [InlineData("rodHalfWidth", 3.0)]
    public void TheCutAwayStaysInsideTheRod(string parameter, double value)
    {
        Assert.Equal(0, Run("init", _root).Exit);

        foreach (var template in new[] { "linear-ion-trap", "stellar-ion-trap", "linear-ion-trap-3d" })
        {
            var model = JsonNode.Parse(Einzel.Library.DeviceTemplates.Read(template))!.AsObject();
            model["parameters"]![parameter]!["value"] = value;

            var path = Path.Combine(_root, "models", template + "-" + parameter + ".json");
            File.WriteAllText(path, model.ToJsonString());

            var (exit, stdout, stderr) = Run("validate", path);

            Assert.True(exit == 0, template + ": " + stdout + stderr);
        }
    }

    // Both slits count: the +x slit has the detector plane and the -x slit's absorber is declared
    // a collector, so the run's own count of arrivals is the scan-out.
    private double ScanOut(string name, int cellsPerRadius, double? reliefBackRatio)
    {
        var model = JsonNode.Parse(Einzel.Library.DeviceTemplates.Read("linear-ion-trap"))!.AsObject();
        var parameters = model["parameters"]!.AsObject();

        void Set(string parameter, double value) => parameters[parameter]!["value"] = value;

        Set("rfAmplitude", 913.08);     // an effective q of 0.875
        Set("exciteAmplitude", 13.5);   // the paper's 3 V + 20 mV per m/z, at m/z 524
        Set("launchOffset", 0.0);
        Set("cellsPerRadius", cellsPerRadius);

        if (reliefBackRatio is { } back)
        {
            Set("reliefBackRatio", back);
        }

        var cloud = model["source"]!["cloud"]!.AsObject();
        cloud["ions"] = 400;
        cloud["transverseSpread"] = new JsonObject { ["value"] = 0.04, ["unit"] = "mm" };
        cloud["longitudinalSpread"] = new JsonObject { ["value"] = 0.04, ["unit"] = "mm" };

        var path = Path.Combine(_root, "models", name + ".json");
        File.WriteAllText(path, model.ToJsonString());

        var (exit, stdout, stderr) = Run("run", path, "--json", "--progress", "0");

        Assert.True(exit == 0, stderr);

        using var document = JsonDocument.Parse(stdout);
        var ensemble = document.RootElement.GetProperty("ensemble");
        var launched = ensemble.GetProperty("launched").GetInt32();
        var through = ensemble.GetProperty("arrived").GetInt32();

        // And it says how many came through each slit, which add up to it.
        var each = ensemble.GetProperty("arrivedAt").EnumerateArray()
            .ToDictionary(at => at.GetProperty("surface").GetString()!, at => at.GetProperty("ions").GetInt32());

        Assert.Equal(through, each.Values.Sum());
        Assert.True(each.GetValueOrDefault("detectorLeft") > 0, "nothing came through the -x slit");
        Assert.True(each.GetValueOrDefault("the detector plane") > 0, "nothing came through the +x slit");

        Assert.Equal(400, launched);

        return (double)through / launched;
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
