using System.Text.Json;
using Einzel.Fields.Solved;

namespace Einzel.Cli.Tests;

/// <summary>
/// A solve whose nodes left the range of what was applied says so on every surface that
/// reads the field: <c>solve</c>, <c>run</c>, <c>preview</c>, <c>export</c>, a figure, and a
/// study.
/// </summary>
/// <remarks>
/// <para>
/// The check is one pass in the solver; what this project has lost before is the evidence
/// between there and a reader, so each consumer is driven end to end. The solvers are
/// correct and no document makes one produce such a field, so
/// <see cref="MaximumPrinciple.DisturbForTest"/> moves one node after the last cycle - ten
/// volts in a box whose electrodes hold two - and the commands are run as a user runs them.
/// </para>
/// <para>
/// Every test has the same control: the same command on the same model, undisturbed, says
/// nothing of it.
/// </para>
/// </remarks>
public sealed class MaximumPrincipleSurfaceTests : IDisposable
{
    private const string Code = "field.outside-applied-range";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        MaximumPrinciple.DisturbForTest.Value = null;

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

    /// <summary>Runs a command twice: as it is, and with one corner node of every solve moved to ten volts.</summary>
    private static ((int ExitCode, string Stdout, string Stderr) Clean, (int ExitCode, string Stdout, string Stderr) Disturbed)
        Both(params string[] args)
    {
        var clean = Run(args);

        // A node on the domain's edge, in a corner: as far from the ion as the box allows, so
        // the flight is the one the clean run flew and only the finding differs. A megavolt on
        // the axis is a violation too, and loses the ion before a study has a nominal to rank.
        MaximumPrinciple.DisturbForTest.Value = values => values[^2] = 10.0;

        try
        {
            return (clean, Run(args));
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }
    }

    /// <summary>Two plates at +-2 V either side of an ion flying along the axis a cross-section repeats on.</summary>
    private const string Deflector = """
    {
      "schemaVersion": "0.14",
      "name": "deflector",
      "parameters": {
        "plateVolts": { "value": 2, "unit": "V", "minimum": 1, "maximum": 3 }
      },
      "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
      "source": {
        "position": { "value": [0, 0, 0], "unit": "mm" },
        "direction": { "value": [0, 0, 1] },
        "accelerationPotential": { "value": 1000, "unit": "V" }
      },
      "fields": [{
        "type": "solved2d",
        "solve": {
          "minX": { "value": -12, "unit": "mm" }, "maxX": { "value": 12, "unit": "mm" },
          "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
          "cellSize": { "value": 0.25, "unit": "mm" },
          "electrodes": [
            { "name": "upper", "shape": "rectangle",
              "minX": { "value": -8, "unit": "mm" }, "maxX": { "value": 8, "unit": "mm" },
              "minY": { "value": 2.1, "unit": "mm" }, "maxY": { "value": 3.1, "unit": "mm" },
              "potential": { "expression": "plateVolts", "unit": "V" } },
            { "name": "lower", "shape": "rectangle",
              "minX": { "value": -8, "unit": "mm" }, "maxX": { "value": 8, "unit": "mm" },
              "minY": { "value": -3.1, "unit": "mm" }, "maxY": { "value": -2.1, "unit": "mm" },
              "potential": { "expression": "-plateVolts", "unit": "V" } }
          ]
        }
      }],
      "detector": { "planePoint": { "value": [0, 0, 50], "unit": "mm" }, "normal": { "value": [0, 0, -1] } },
      "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 20, "unit": "us" } }
    }
    """;

    private string Write()
    {
        Assert.Equal(0, Run("init", _root).ExitCode);
        var path = Path.Combine(_root, "models", "deflector.json");
        File.WriteAllText(path, Deflector);
        return path;
    }

    [Fact]
    public void SolveReportsItAsAViolationNamingTheElement()
    {
        var model = Write();

        var (clean, disturbed) = Both("solve", model, "--json");

        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.Equal(0, clean.ExitCode);

        using var document = JsonDocument.Parse(disturbed.Stdout);

        // The residual met its tolerance and the field is still not a solution: the two are
        // said separately, and the verb fails on either.
        Assert.True(document.RootElement.GetProperty("converged").GetBoolean());
        Assert.False(document.RootElement.GetProperty("withinAppliedRange").GetBoolean());
        Assert.Equal(4, disturbed.ExitCode);

        var warning = Assert.Single(
            document.RootElement.GetProperty("warnings").EnumerateArray(),
            w => w.GetProperty("code").GetString() == Code);

        Assert.False(warning.GetProperty("isSuppressible").GetBoolean());
        Assert.StartsWith(
            "field element 0 (solved2d): 1 of ",
            warning.GetProperty("message").GetString(),
            StringComparison.Ordinal);

        // What was applied is the two plates and the grounded box, and nothing else.
        Assert.Contains("-2 V to 2 V", warning.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void SolvePrintsItOnStandardError()
    {
        var model = Write();

        var (clean, disturbed) = Both("solve", model);

        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.Contains($"[ValidityViolation] {Code}", disturbed.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain(Code, disturbed.Stdout, StringComparison.Ordinal);
        Assert.Equal(0, clean.ExitCode);
        Assert.Equal(4, disturbed.ExitCode);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("preview")]
    public void AFlightCarriesItOntoTheResult(string verb)
    {
        var model = Write();

        var (clean, disturbed) = Both(verb, model, "--json");

        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.Contains(Code, disturbed.Stdout, StringComparison.Ordinal);
        Assert.Contains("field element 0 (solved2d)", disturbed.Stdout, StringComparison.Ordinal);

        // Taint, never block: the flight is the one the clean run flew, and exits as it did.
        Assert.Equal(clean.ExitCode, disturbed.ExitCode);
    }

    [Fact]
    public void AFlightPrintsItOnStandardError()
    {
        var model = Write();

        var (clean, disturbed) = Both("run", model);

        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.Contains(Code, disturbed.Stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExportedFieldIsRefused(bool composite)
    {
        // Export refuses an unconverged channel because a file of it would look like a result,
        // and a field outside the range of what was applied is worse than unconverged: the
        // same refusal, naming what was found, and no file. The composite export samples the
        // summed field by another path and is held to the same rule.
        var model = Write();
        string[] args = composite ? ["export", model, "--composite", "--json"] : ["export", model, "--json"];

        var clean = Run(args);

        Assert.Equal(0, clean.ExitCode);
        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.NotEmpty(Directory.GetFiles(_root, "*.vti", SearchOption.AllDirectories));

        foreach (var file in Directory.GetFiles(_root, "*.vti", SearchOption.AllDirectories))
        {
            File.Delete(file);
        }

        MaximumPrinciple.DisturbForTest.Value = values => values[^2] = 10.0;

        (int ExitCode, string Stdout, string Stderr) disturbed;

        try
        {
            disturbed = Run(args);
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }

        Assert.Equal(4, disturbed.ExitCode);
        Assert.Contains(Code, disturbed.Stdout + disturbed.Stderr, StringComparison.Ordinal);
        Assert.Contains("CONVERGENCE_FAILED", disturbed.Stdout + disturbed.Stderr, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_root, "*.vti", SearchOption.AllDirectories));
    }

    [Fact]
    public void AProjectTestNamesItWhenItRefuses()
    {
        // `einzel test` evaluates through the bare build, which refuses a field it cannot taint.
        // The refusal must name what was found, not send the reader to a residual that met its
        // tolerance. Expected flight: 50 mm at sqrt(2 qV/m) for 1000 V and 100 Da, 1.138 us.
        var model = Write();

        File.WriteAllText(Path.Combine(_root, "tests", "deflector.json"), """
        {
          "model": "../models/deflector.json",
          "expect": [{ "figureOfMerit": "flightTime", "value": 1.138, "unit": "us", "tolerance": 0.01 }]
        }
        """);

        var (clean, disturbed) = Both("test", _root, "--json");

        Assert.True(clean.ExitCode == 0, $"{clean.Stdout}{clean.Stderr}");
        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.NotEqual(0, disturbed.ExitCode);
        Assert.Contains(Code, disturbed.Stdout + disturbed.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("residual and the convergence factor", disturbed.Stdout + disturbed.Stderr, StringComparison.Ordinal);
        Assert.True(File.Exists(model));
    }

    [Fact]
    public void AFigureCarriesIt()
    {
        var model = Write();

        var (clean, disturbed) = Both("render", "section", model, "--json");

        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);
        Assert.Contains(Code, disturbed.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void AStudyCountsItOverItsEvaluations()
    {
        Write();

        var study = Path.Combine(_root, "studies", "tol.json");
        Directory.CreateDirectory(Path.GetDirectoryName(study)!);
        File.WriteAllText(study, """
        {
          "model": "../models/deflector.json",
          "figureOfMerit": "flightTime",
          "channels": [
            { "parameter": "plateVolts", "distribution": "normal", "halfWidth": 0.1, "unit": "V" }
          ],
          "draws": 2, "seed": 5, "oneAtATime": false
        }
        """);

        var (clean, disturbed) = Both("sweep", study, "--project", _root, "--json");

        Assert.DoesNotContain(Code, clean.Stdout + clean.Stderr, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(disturbed.Stdout);

        Assert.True(
            document.RootElement.TryGetProperty("warnings", out var warnings),
            $"exit {disturbed.ExitCode}: {disturbed.Stdout}{disturbed.Stderr}");

        var warning = Assert.Single(
            warnings.EnumerateArray(),
            w => w.GetProperty("code").GetString() == Code);

        Assert.False(warning.GetProperty("isSuppressible").GetBoolean());
        Assert.Contains("evaluations)", warning.GetProperty("message").GetString()!, StringComparison.Ordinal);
    }
}
