using System.Text.Json;
using System.Text.Json.Nodes;
using Einzel.Library;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Every shipped device template runs end to end through <c>einzel run</c> at its defaults.
/// </summary>
/// <remarks>
/// <para>
/// Nothing checked that before: the templates' own tests compute what they are about from the
/// template's fields, and validation is not a run. So <c>pnnl-ion-funnel</c>, whose detector sat
/// inside a grid ending a millimetre short of it, was refused by every run for as long as it took
/// somebody to try one - while the literature register went on quoting its threshold.
/// </para>
/// <para>
/// Four templates cost minutes to hours at their defaults (the PNNL funnel and the three TIMS
/// templates, diffusive runs over milliseconds). They run with every phase duration and the
/// flight-time ceiling at a thousandth, which still exercises everything a run checks and builds
/// before it steps; what it does not exercise is the long run itself. A template is shortened
/// where its own estimate is over the cost gate's threshold, and wherever it steps a density - the estimate cannot see
/// a diffusive run's drift limit and passed <c>tims-tandem</c> as seconds while it ran for hours -
/// so every other template is run exactly as shipped.
/// </para>
/// </remarks>
public sealed class EveryTemplateRunsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-templates-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Templates()
    {
        var data = new TheoryData<string>();

        foreach (var name in DeviceTemplates.Names())
        {
            data.Add(name);
        }

        return data;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void TheTemplatesAreThere()
    {
        // Guards the theory against an empty enumeration, which would pass with nothing run.
        Assert.True(DeviceTemplates.Names().Count >= 20, $"{DeviceTemplates.Names().Count} templates");
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void TheTemplateRunsAtItsDefaults(string template)
    {
        Assert.Equal(0, Run("init", _root).Exit);

        var model = Path.Combine(_root, "models", $"{template}.json");
        Assert.Equal(0, Run("new", model, "--from-template", template).Exit);

        // Under --json the estimate exits 0 above the threshold and says so in the document,
        // so the gate is read from aboveThreshold, not from the exit code.
        var (estimateExit, estimate, _) = Run("estimate", model, "--json");
        Assert.True(estimateExit == 0, $"estimate exited {estimateExit}: {estimate}");

        var root = JsonDocument.Parse(estimate).RootElement;
        var seconds = root.GetProperty("seconds").GetDouble();
        var aboveThreshold = root.GetProperty("aboveThreshold").GetBoolean();
        // A diffusive run is shortened whatever its estimate says: the drift limit needs a field
        // the estimate has not solved, so for the TIMS templates it reads four orders low
        // (seconds against hours) and passes the gate.
        var shortened = aboveThreshold || UsesDiffusion(model);

        if (shortened)
        {
            Shorten(model, 1e-3);
        }

        var (exit, stdout, stderr) = Run("run", model);

        output.WriteLine($"{template}: estimated {seconds:G3} s{(shortened ? ", run at a thousandth of its time" : string.Empty)}, exit {exit}");

        Assert.True(exit == 0, $"{template} exited {exit}:\n{stdout}\n{stderr}");
        Assert.DoesNotContain("INTERNAL_ERROR", stdout + stderr, StringComparison.Ordinal);
        Assert.True(
            File.Exists(Path.Combine(_root, "results", $"{template}.result.json")),
            $"{template} wrote no result");
    }

    /// <summary>A template whose flight-time ceiling is an expression can be shortened too.</summary>
    /// <remarks>
    /// Whether a template is shortened turns on its estimate, which is measured on the machine
    /// running the test, so a slower runner shortens templates a faster one runs whole. The
    /// 3-D linear trap's ceiling is its hold time by expression; on the Linux runner its estimate
    /// crossed the threshold and the test found nothing it could scale.
    /// </remarks>
    [Fact]
    public void ATemplateWhoseCeilingIsAnExpressionCanBeShortened()
    {
        Assert.Equal(0, Run("init", _root).Exit);

        var model = Path.Combine(_root, "models", "trap.json");
        Assert.Equal(0, Run("new", model, "--from-template", "linear-ion-trap-3d").Exit);

        Shorten(model, 1e-3);

        Assert.Contains("(holdTime) * 0.001", File.ReadAllText(model), StringComparison.Ordinal);
        Assert.Equal(0, Run("validate", model).Exit);
    }

    // Whether any "mode" in the document - the model's own or a phase's - is diffusion.
    private static bool UsesDiffusion(string path)
    {
        static bool Walk(JsonNode? node) => node switch
        {
            JsonObject o => o.Any(p => (p.Key == "mode" && p.Value is JsonValue v && v.TryGetValue<string>(out var m) && m == "diffusion") || Walk(p.Value)),
            JsonArray a => a.Any(Walk),
            _ => false,
        };

        return Walk(JsonNode.Parse(File.ReadAllText(path)));
    }

    // Every duration and the flight-time ceiling, scaled, whether written as a value or as an
    // expression. Which templates are shortened depends on this machine's speed - the estimate
    // is measured - so any template may be, and every spelling of a duration must be scalable.
    private static void Shorten(string path, double factor)
    {
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        var scaled = 0;

        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var (key, value) in o.ToList())
                    {
                        if (key is "duration" or "maximumFlightTime" && value is JsonObject q && q["value"] is JsonValue v)
                        {
                            q["value"] = v.GetValue<double>() * factor;
                            scaled++;
                        }
                        else if (key is "duration" or "maximumFlightTime" && value is JsonObject e && e["expression"] is JsonValue x)
                        {
                            // A duration written over the parameters (linear-ion-trap-3d's ceiling is
                            // its hold time) is scaled as an expression: the factor is dimensionless.
                            e["expression"] = string.Create(
                                System.Globalization.CultureInfo.InvariantCulture,
                                $"({x.GetValue<string>()}) * {factor:R}");
                            scaled++;
                        }
                        else
                        {
                            Walk(value);
                        }
                    }

                    break;

                case JsonArray a:
                    foreach (var item in a)
                    {
                        Walk(item);
                    }

                    break;
            }
        }

        Walk(document);
        Assert.True(scaled > 0, $"nothing to shorten in {path}");
        File.WriteAllText(path, document.ToJsonString());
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
