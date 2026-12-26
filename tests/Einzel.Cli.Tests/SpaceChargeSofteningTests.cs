using System.Text.Json;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A direct-sum space-charge run reports its softening against the packet's thinnest
/// dimension: a violation when the softening exceeds it, provenance when it does not.
/// </summary>
/// <remarks>
/// The case that found it: forty macroparticles along ten millimeters of a linear trap's
/// axis and fifty microns across it. The mean spacing, set by the RMS radius, was 1.7 mm -
/// thirty-four times the transverse size - so the force across the packet was softened to
/// almost nothing and a scan with 4,000 ions came back identical to one with none, with no
/// word said. A limit of the method is reported whether or not it bites.
/// </remarks>
public sealed class SpaceChargeSofteningTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void AThinLinePacketIsWarnedAndACompactOneIsNot()
    {
        var (init, _, _) = Run("init", _root);
        Assert.Equal(0, init);

        var thin = Warnings(Model(transverseMm: 0.05, longitudinalMm: 10.0), "thin");
        var compact = Warnings(Model(transverseMm: 0.5, longitudinalMm: 0.5), "compact");

        var thinSoftening = Assert.Single(thin, w => w.Code == "spacecharge.softening");
        var compactSoftening = Assert.Single(compact, w => w.Code == "spacecharge.softening");
        output.WriteLine($"thin:    [{thinSoftening.Severity}] {thinSoftening.Message}");
        output.WriteLine($"compact: [{compactSoftening.Severity}] {compactSoftening.Message}");

        Assert.Equal("ValidityViolation", thinSoftening.Severity);
        Assert.Contains("exceeds the packet's thin dimension", thinSoftening.Message, StringComparison.Ordinal);
        Assert.Equal("Provenance", compactSoftening.Severity);
    }

    /// <summary>
    /// A packet whose trajectories stand for so many ions that two of them scatter off each other
    /// harder than thermal motion says so, and the number of trajectories it asks for is enough.
    /// </summary>
    /// <remarks>
    /// The case that found it: 128 trajectories for two million ions in the linear trap put a
    /// peak 1 Da low with nothing said, at a pair energy 26 times kT.
    /// </remarks>
    [Fact]
    public void TrajectoriesThatStandForTooManyIonsSaySoAndNameHowManyWouldDo()
    {
        var (init, _, _) = Run("init", _root);
        Assert.Equal(0, init);

        const double Spread = 0.5e-3;
        const double Population = 500_000.0;

        // e^2 / (4 pi eps0 kT) at 300 K, from the constants rather than from the engine.
        var bjerrum = 1.602176634e-19 * 1.602176634e-19 / (4.0 * Math.PI * 8.8541878128e-12 * 1.380649e-23 * 300.0);
        double Ratio(int ions) => Population / ions * bjerrum / (Math.Sqrt(5.0) * Spread / Math.Cbrt(ions));

        var enough = (int)Math.Ceiling(20 * Math.Pow(Ratio(20), 1.5));
        output.WriteLine($"20 trajectories: {Ratio(20):F3} times kT; {enough} would bring it to {Ratio(enough):F4}");
        Assert.InRange(Ratio(20), 2.0, 5.0);

        var few = Warnings(Model(0.5, 0.5, 20, (int)Population), "few");
        var warned = Assert.Single(few, w => w.Code == "spacecharge.clumps");
        output.WriteLine($"[{warned.Severity}] {warned.Message}");

        Assert.Equal("Qualified", warned.Severity);
        Assert.Contains($"{Ratio(20).ToString("G3", System.Globalization.CultureInfo.InvariantCulture)} times their thermal energy", warned.Message, StringComparison.Ordinal);
        Assert.Contains($"about {enough} trajectories", warned.Message, StringComparison.Ordinal);

        Assert.Contains(Warnings(Model(0.5, 0.5, enough - 5, (int)Population), "short"), w => w.Code == "spacecharge.clumps");
        Assert.DoesNotContain(Warnings(Model(0.5, 0.5, enough, (int)Population), "enough"), w => w.Code == "spacecharge.clumps");
    }

    /// <summary>
    /// A packet launched with no thermal motion, in no gas, has nothing to hold the clumping
    /// against, and says that it was not judged; one whose trajectories are single ions has nothing to say.
    /// </summary>
    [Fact]
    public void APacketWithNoThermalMotionSaysItsClumpingWasNotJudged()
    {
        var (init, _, _) = Run("init", _root);
        Assert.Equal(0, init);

        static string Cold(string model)
        {
            const string Warm = "\"temperature\": { \"value\": 300, \"unit\": \"K\" },";
            Assert.Contains(Warm, model, StringComparison.Ordinal);
            return model.Replace(Warm, string.Empty, StringComparison.Ordinal);
        }

        var many = Warnings(Cold(Model(0.5, 0.5, 20, 500_000)), "cold");
        var said = Assert.Single(many, w => w.Code == "spacecharge.clumps-unjudged");
        output.WriteLine($"[{said.Severity}] {said.Message}");

        Assert.Equal("Provenance", said.Severity);
        Assert.Contains("the charge of 2.5E+04 ions", said.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(many, w => w.Code == "spacecharge.clumps");
        Assert.DoesNotContain(Warnings(Cold(Model(0.5, 0.5, 20, 20)), "single"), w => w.Code.StartsWith("spacecharge.clumps", StringComparison.Ordinal));
        Assert.DoesNotContain(Warnings(Model(0.5, 0.5, 20, 500_000), "warm"), w => w.Code == "spacecharge.clumps-unjudged");
    }

    private List<(string Code, string Severity, string Message)> Warnings(string modelJson, string tag)
    {
        var path = Path.Combine(_root, "models", $"{tag}.json");
        File.WriteAllText(path, modelJson);
        var (exit, stdout, stderr) = Run("run", path, "--json");
        Assert.True(exit == 0 || exit == 2 || exit == 4, $"{tag}: exit {exit}: {stderr}");
        using var result = JsonDocument.Parse(stdout);
        var list = new List<(string, string, string)>();
        // Warnings travel on the quantities (GRD-2), not at the top of the document: the
        // space-charge ones ride on the ensemble's transmission.
        foreach (var w in result.RootElement.GetProperty("ensemble").GetProperty("transmission").GetProperty("warnings").EnumerateArray())
        {
            list.Add((w.GetProperty("code").GetString()!, w.GetProperty("severity").GetString()!, w.GetProperty("message").GetString()!));
        }

        return list;
    }

    /// <summary>Twenty macroparticles for two thousand ions drifting in a weak uniform field, in vacuum.</summary>
    private static string Model(double transverseMm, double longitudinalMm, int ions = 20, int population = 2000) => $$"""
    {
      "schemaVersion": "0.9",
      "name": "softening",
      "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
      "source": {
        "position": { "value": [2, 0, 0], "unit": "mm" },
        "direction": { "value": [1, 0, 0] },
        "accelerationPotential": { "value": 1, "unit": "V" },
        "cloud": { "ions": {{ions}}, "population": {{population}}, "temperature": { "value": 300, "unit": "K" },
                   "transverseSpread": { "value": {{transverseMm}}, "unit": "mm" },
                   "longitudinalSpread": { "value": {{longitudinalMm}}, "unit": "mm" }, "seed": 11 }
      },
      "fields": [ { "type": "uniform", "field": { "value": [100.0, 0, 0], "unit": "V/m" } } ],
      "detector": { "planePoint": { "value": [40, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
      "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 200, "unit": "us" }, "spaceCharge": "direct" }
    }
    """;

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var exitCode = Program.Main(args);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
