using System.Text.Json.Nodes;
using Einzel.Commands;

namespace Einzel.Cli.Tests;

/// <summary>
/// <c>einzel run</c> on a model in gas reports no energy-drift violation the collisions caused.
/// </summary>
/// <remarks>
/// <para>
/// The accelerating-gap example - a uniform field - launched at 100 V into a millibar of nitrogen.
/// Measured against the launch energy, its nominal flight drifted by order one and carried
/// <c>ENERGY_DRIFT_EXCEEDS_BUDGET</c>, a non-suppressible violation the collisions caused; measured
/// between collisions, where the field is static and energy is conserved, it is inside budget.
/// </para>
/// <para>
/// A field is needed: in a field-free gas the flight between collisions is an exact straight
/// line with no integration step to measure drift at, which is why <c>gas-flow-carry</c> and
/// <c>thermalisation</c> never showed this.
/// </para>
/// </remarks>
public sealed class GasEnergyDriftRunTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-gasdrift-" + Guid.NewGuid().ToString("N"));

    public GasEnergyDriftRunTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void AGasRunCarriesNoDriftViolationTheCollisionsCaused()
    {
        var model = JsonNode.Parse(ExampleModels.Read("accelerating-gap"))!.AsObject();
        model["schemaVersion"] = Core.Model.ModelSchema.CurrentVersion;
        model["source"]!["accelerationPotential"] = new JsonObject { ["value"] = 100.0, ["unit"] = "V" };
        model["transport"]!["gas"] = new JsonObject
        {
            ["model"] = "langevin",
            ["pressure"] = new JsonObject { ["value"] = 1.0, ["unit"] = "mbar" },
            ["mass"] = new JsonObject { ["value"] = 28.0134, ["unit"] = "Da" },
            ["polarizability"] = new JsonObject { ["value"] = 1.74, ["unit"] = "Å^3" },
            ["seed"] = 20261207,
        };

        var file = Path.Combine(_root, "gap-in-gas.json");
        File.WriteAllText(file, model.ToJsonString());

        var (exit, stdout, stderr) = Run("run", file, "--json");

        // Exit 2 is the regime check: a millibar is past trajectory integration's validity, which
        // is said separately and is not what this asks. Dense enough to collide inside the gap.
        Assert.True(exit is 0 or 2, $"run exited {exit}: {stderr}");
        Assert.Contains("\"collisionsPerFlight\"", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("ENERGY_DRIFT_EXCEEDS_BUDGET", stdout, StringComparison.Ordinal);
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
}
