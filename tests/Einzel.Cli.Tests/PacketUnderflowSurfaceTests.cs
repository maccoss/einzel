using System.Text.Json;

namespace Einzel.Cli.Tests;

/// <summary>
/// A cloud the integrator gave up on part way says so on the numbers read off it.
/// </summary>
/// <remarks>
/// <para>
/// The space-charge packet advances on one shared step and now ends every member still in
/// flight as a step-size underflow when that step cannot meet its tolerance at the smallest
/// size, as a single trajectory does. Those members were counted in the loss table under
/// "step size underflow", beside the electrodes ions struck, and the transmission, the peak and
/// the emittance were then computed from whoever was left - with nothing on any of them saying
/// the integration had stopped.
/// </para>
/// <para>
/// The model is a mirror whose cap sits a millimeter deep, flown at a relative tolerance of
/// 1e-14: the packet crosses the declared plane on a step it cannot land on, and at that
/// tolerance no step down to the smallest meets it. That is not a tolerance anyone should ask
/// for. It is the cheapest way a model document has to make the integrator give up.
/// </para>
/// </remarks>
public sealed class PacketUnderflowSurfaceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-tests", Guid.NewGuid().ToString("N"));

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

    // Behind the source, so every ion that comes back out of the mirror arrives.
    private const string Behind = """
        "planePoint": { "value": [-10, 0, 0], "unit": "mm" },
            "normal": { "value": [1, 0, 0] }
        """;

    // Steeply tilted just in front of the cap's plane: an ion off axis on the positive z side
    // crosses it before it reaches the plane and arrives, one on the negative side does not and
    // reaches the plane, where at 1e-14 the packet gives up. So some ions arrive and the rest are
    // stopped by the integrator - the case in which there is still a number to carry a warning on.
    private const string Tilted = """
        "planePoint": { "value": [49.9, 0, 0], "unit": "mm" },
            "normal": { "value": [-1, 0, -100] }
        """;

    private string Mirror(string tolerance, string detector = Behind)
    {
        Assert.Equal(0, Run("init", _root).ExitCode);

        var path = Path.Combine(_root, "models", "mirror.json");

        File.WriteAllText(path, $$"""
        {
          "schemaVersion": "0.5",
          "name": "mirror",
          "description": "A shallow mirror flown by a space-charge packet.",
          "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0, 0, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 4, "unit": "kV" },
            "cloud": {
              "ions": 8, "population": 8, "seed": 3,
              "transverseSpread": { "value": 0.3, "unit": "mm" },
              "longitudinalSpread": { "value": 0.3, "unit": "mm" }
            }
          },
          "fields": [
            {
              "type": "halfSpaceUniform",
              "planePoint": { "value": [50, 0, 0], "unit": "mm" },
              "inwardNormal": { "value": [1, 0, 0] },
              "capPotential": { "value": 4.4, "unit": "kV" },
              "turningDepth": { "value": 1, "unit": "mm" }
            }
          ],
          "detector": {
            {{detector}}
          },
          "transport": {
            "mode": "trajectory",
            "maximumFlightTime": { "value": 100, "unit": "us" },
            "relativeTolerance": {{tolerance}},
            "spaceCharge": "direct"
          }
        }
        """);

        return path;
    }

    private static JsonElement[] EnsembleWarnings(string stdout) =>
        JsonDocument.Parse(stdout).RootElement
            .GetProperty("ensemble")
            .GetProperty("transmission")
            .GetProperty("warnings")
            .EnumerateArray()
            .ToArray();

    [Fact]
    public void AnIntegrationThatStoppedPartWayIsAViolationOnTheEnsemble()
    {
        var (exitCode, stdout, _) = Run("run", Mirror("1e-14"), "--json");

        var incomplete = EnsembleWarnings(stdout).Single(
            w => w.GetProperty("code").GetString() == "ensemble.integration-incomplete");

        Assert.Equal("ValidityViolation", incomplete.GetProperty("severity").GetString());
        Assert.Contains("StepSizeUnderflow", incomplete.GetProperty("message").GetString(), StringComparison.Ordinal);

        // The engine did not compute what the document describes, so the run is not complete.
        Assert.False(JsonDocument.Parse(stdout).RootElement.GetProperty("completed").GetBoolean());
        Assert.NotEqual(0, exitCode);
    }

    /// <summary>
    /// The confined fraction carries the warning as the transmission beside it does: a member
    /// the integrator gave up on is not held, so the fraction is lowered for a numerical reason.
    /// </summary>
    [Fact]
    public void TheConfinedFractionCarriesTheWarningToo()
    {
        var (_, stdout, _) = Run("run", Mirror("1e-14"), "--json");

        var confined = JsonDocument.Parse(stdout).RootElement
            .GetProperty("ensemble")
            .GetProperty("confined")
            .GetProperty("warnings")
            .EnumerateArray();

        Assert.Contains(confined, w => w.GetProperty("code").GetString() == "ensemble.integration-incomplete");
    }

    /// <summary>
    /// A figure measured with no reporting callback - which is how <c>einzel results</c> asks for
    /// every figure - still carries the warning on its envelope.
    /// </summary>
    [Fact]
    public void AMeasuredFigureCarriesTheWarningWithNoCallback()
    {
        var path = Mirror("1e-14", Tilted);
        var (model, errors) = Einzel.Core.Model.ModelValidator.Validate(
            Einzel.Io.ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.Empty(errors);

        var measured = Einzel.Commands.FiguresOfMerit.Measure("transmission", model!);

        // Some of the cloud arrived, so there is a transmission to measure - and it is of the
        // ions the integrator did not give up on.
        Assert.NotNull(measured);
        var (transmission, _, _, _) = measured;
        Assert.True(transmission.SiValue is > 0.0 and < 1.0, $"transmission {transmission.SiValue}");
        Assert.Contains(measured.Warnings, w => w.Code == "ensemble.integration-incomplete");
    }

    [Fact]
    public void ACloudFlownToItsEndCarriesNoSuchWarning()
    {
        var (exitCode, stdout, _) = Run("run", Mirror("1e-11"), "--json");

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain(
            EnsembleWarnings(stdout), w => w.GetProperty("code").GetString() == "ensemble.integration-incomplete");
    }
}
