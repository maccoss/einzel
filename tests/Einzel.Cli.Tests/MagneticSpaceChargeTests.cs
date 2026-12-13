using System.Text.Json;
using System.Text.Json.Nodes;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Transport;

namespace Einzel.Cli.Tests;

/// <summary>
/// A magnetic field with space charge, through the document and the command line: it validates
/// and runs where it was refused, every ion of the packet arrives when the closed form says,
/// and what still cannot apply a magnet is still refused by name.
/// </summary>
public sealed class MagneticSpaceChargeTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-magnetic-space-charge", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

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
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }

    /// <summary>
    /// The corpus's cyclotron example with a cloud: a disc of ions a millimeter across, all
    /// launched along +x from the plane x = 0 at one speed, pushing on each other.
    /// </summary>
    private static JsonObject Cyclotron(string method, long population, bool longitudinal, double spreadMm = 1.0)
    {
        var document = JsonNode.Parse(ExampleModels.Read("cyclotron"))!.AsObject();

        var cloud = JsonNode.Parse(
            $$"""
            {
              "ions": 24,
              "population": {{population}},
              "seed": 7,
              "transverseSpread": { "value": {{spreadMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}}, "unit": "mm" }
            }
            """)!.AsObject();

        if (longitudinal)
        {
            cloud["longitudinalSpread"] = JsonNode.Parse("""{ "value": 1.0, "unit": "mm" }""");
        }

        document["source"]!["cloud"] = cloud;
        document["transport"]!["spaceCharge"] = method;

        return document;
    }

    private string Write(string name, JsonObject document)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, $"{name}.json");
        File.WriteAllText(path, document.ToJsonString());
        return path;
    }

    private static ModelValidation Validate(JsonObject document) =>
        ModelValidator.Validate(ModelJson.Parse(document.ToJsonString()));

    [Theory]
    [InlineData("direct")]
    [InlineData("pic")]
    public void SpaceChargeInAMagnetValidates(string method)
    {
        var validation = Validate(Cyclotron(method, 24, longitudinal: true));

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.Constraint)));
    }

    [Fact]
    public void ADirectSumPacketInAMagnetRunsAndArrivesWhenTheClosedFormSays()
    {
        // Every ion starts on the plane x = 0 moving along +x at one speed, so each first
        // crosses the detector plane, half a radius behind, seven twelfths of a turn later:
        // (7/6) pi m / (q B), with no energy in it. One real ion spread over twenty-four
        // trajectories millimeters apart: the mutual push is worth parts in 1e9 of the time.
        var path = Write("cyclotron-direct", Cyclotron("direct", 1, longitudinal: false, spreadMm: 5.0));

        var run = Run("run", path, "--json");

        Assert.True(run.ExitCode == 0, run.Stderr + run.Stdout);

        var species = IonSpecies.FromMassToCharge(100.0, 1);
        var expectedUs = 1e6 * 7.0 * Math.PI * species.MassSi / (6.0 * species.ChargeSi * 0.5);

        using var result = JsonDocument.Parse(run.Stdout);
        var ensemble = result.RootElement.GetProperty("ensemble");

        Assert.Equal(24, ensemble.GetProperty("launched").GetInt32());
        Assert.Equal(24, ensemble.GetProperty("arrived").GetInt32());

        var events = ensemble.GetProperty("events").EnumerateArray().ToList();
        Assert.Equal(24, events.Count);

        foreach (var one in events)
        {
            // 5e-8: the mutual push is worth parts in 1e9 here and the landing is on the arc.
            // A landing on the chord between two steps is 1.4e-5 late; with B ignored no ion
            // arrives at all.
            Assert.Equal("StopConditionMet", one.GetProperty("outcome").GetString());
            Assert.Equal(1.0, one.GetProperty("timeUs").GetDouble() / expectedUs, 7);
        }

        // And the run says the packet was pushed: the magnet did not quietly send it down the
        // independent-ion path.
        Assert.Contains("spacecharge.modelled", run.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void AGridPacketInAMagnetRuns()
    {
        var path = Write("cyclotron-pic", Cyclotron("pic", 24_000, longitudinal: true));

        var run = Run("run", path, "--json");

        Assert.True(run.ExitCode == 0, run.Stderr + run.Stdout);

        using var result = JsonDocument.Parse(run.Stdout);
        var ensemble = result.RootElement.GetProperty("ensemble");

        Assert.Equal(24, ensemble.GetProperty("arrived").GetInt32());
        Assert.Contains("on a grid", run.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void AChargedPacketArrivesLaterSpreadThanAnUnchargedOne()
    {
        // The control that the mutual force acts inside the magnet at all: the same packet
        // with a million times the charge arrives over a wider spread of times.
        double Spread(long population)
        {
            var path = Write($"cyclotron-{population}", Cyclotron("direct", population, longitudinal: true));
            var run = Run("run", path, "--json");

            Assert.True(run.ExitCode == 0, run.Stderr + run.Stdout);

            using var result = JsonDocument.Parse(run.Stdout);
            var times = result.RootElement.GetProperty("ensemble").GetProperty("events").EnumerateArray()
                .Select(e => e.GetProperty("timeUs").GetDouble()).ToList();

            return times.Max() - times.Min();
        }

        var light = Spread(24);
        var heavy = Spread(24_000_000);

        Assert.True(heavy > 1.5 * light, $"spread {heavy:E3} us charged against {light:E3} us uncharged");
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("pic")]
    public void ADensityPhaseInAMagnetIsStillRefusedByName(string method)
    {
        var document = Cyclotron(method, 24, longitudinal: true);
        document["sequence"] = JsonNode.Parse(
            """
            [
              { "name": "thermalise", "duration": { "value": 1, "unit": "us" }, "mode": "diffusion" },
              { "name": "fly", "duration": { "value": 49, "unit": "us" }, "mode": "trajectory" }
            ]
            """);

        var validation = Validate(document);

        Assert.Contains(
            validation.Errors,
            e => e.Path == "/fields/0" && e.Code == ErrorCodes.RegimeInvalid
                && e.Constraint.Contains("diffusive mode", StringComparison.Ordinal));

        var run = Run("run", Write($"density-phase-{method}", document));

        Assert.Equal(2, run.ExitCode);
        Assert.Contains("diffusive mode", run.Stdout + run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AWhollyDiffusiveModelWithAMagnetIsStillRefused()
    {
        var document = JsonNode.Parse(ExampleModels.Read("drift-tube-diffusion"))!.AsObject();
        document["schemaVersion"] = "0.15";
        document["transport"]!["spaceCharge"] = "meanField";
        document["fields"]!.AsArray().Add(JsonNode.Parse(
            """{ "type": "uniformMagnetic", "fluxDensity": { "value": [0, 0, 0.1], "unit": "T" } }"""));

        Assert.Contains(
            Validate(document).Errors,
            e => e.Path == "/fields/1" && e.Code == ErrorCodes.RegimeInvalid
                && e.Constraint.Contains("diffusive mode", StringComparison.Ordinal));

        Assert.Equal(2, Run("run", Write("diffusive-magnet", document)).ExitCode);
    }
}
