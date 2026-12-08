using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A continuous beam declared on a model (<c>source.cloud.rate</c>), through <c>einzel run</c>.
/// </summary>
/// <remarks>
/// The model is the corpus drift tube, whose transit is a division: 38 mm at a declared
/// mobility of 0.09 m^2/(V s) in 2 kV/m is 211.1 us. Fed at a steady rate for seven
/// transits, the tube holds the rate times the transit and has been handed everything else.
/// </remarks>
public sealed class ContinuousBeamRunTests(ITestOutputHelper output) : IDisposable
{
    private const double Rate = 1.0e8;
    private const double ClosedFormTransitSeconds = 211.1e-6;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-beam-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void AFedDriftTubeHoldsTheRateTimesItsTransit()
    {
        var plain = Diffusion(Run(Tube(rate: null)));
        var fed = Run(Tube(Rate));
        var diffusion = Diffusion(fed);

        var seconds = diffusion.GetProperty("elapsedUs").GetDouble() * 1e-6;
        var packet = plain.GetProperty("launched").GetDouble();

        var launched = diffusion.GetProperty("launched").GetDouble();
        var injected = diffusion.GetProperty("injected").GetDouble();
        var remaining = diffusion.GetProperty("remaining").GetDouble();
        var collected = diffusion.GetProperty("collected").GetDouble();
        var lost = diffusion.GetProperty("losses").EnumerateArray().Sum(l => l.GetProperty("ions").GetDouble());

        output.WriteLine($"injected {injected:G9} of {Rate * seconds:G9}; held {remaining:G6}, which is {remaining / Rate * 1e6:F1} us of beam");

        // What the beam added is the rate times the time, and the run's count is the packet and
        // the beam together.
        Assert.Equal(Rate * seconds, injected, Rate * seconds * 1e-9);
        Assert.Equal(packet + injected, launched, launched * 1e-9);

        // Seven transits in, the packet is gone and what is held is the beam in flight.
        Assert.InRange(remaining / Rate, ClosedFormTransitSeconds * 0.97, ClosedFormTransitSeconds * 1.03);

        // The ledger closes on the two together; the named losses are printed as whole ions.
        Assert.Equal(launched, remaining + collected + lost, 10.0);

        // A beam's arrivals are not timed from when each ion set out, so no transit is printed.
        Assert.False(diffusion.TryGetProperty("meanTransitUs", out _));
        Assert.True(plain.TryGetProperty("meanTransitUs", out _));

        Assert.Contains("beam.continuous", Codes(fed));
        Assert.DoesNotContain("beam.continuous", Codes(Run(Tube(rate: null))));
    }

    [Fact]
    public void ASequencedRunAddsTheSameBeamInEveryPhase()
    {
        var whole = Diffusion(Run(Tube(Rate)));

        var sequenced = Run(Tube(Rate, model =>
        {
            model["sequence"] = new JsonArray(
                new JsonObject { ["name"] = "first", ["duration"] = new JsonObject { ["value"] = 500, ["unit"] = "us" } },
                new JsonObject { ["name"] = "second", ["duration"] = new JsonObject { ["value"] = 1000, ["unit"] = "us" } });
        }));

        var phases = sequenced.GetProperty("sequence").GetProperty("phases").EnumerateArray().ToList();

        Assert.Equal(Rate * 500e-6, phases[0].GetProperty("injected").GetDouble(), 1e-3);
        Assert.Equal(Rate * 1000e-6, phases[1].GetProperty("injected").GetDouble(), 1e-3);

        // The same tube stepped in two phases holds what it holds stepped in one.
        Assert.Equal(
            whole.GetProperty("remaining").GetDouble(),
            phases[1].GetProperty("population").GetDouble(),
            whole.GetProperty("remaining").GetDouble() * 1e-6);
    }

    [Fact]
    public void ABeamIsRefusedWhereItCannotAct()
    {
        // A trajectory run launches the ions it declares and would fly as though no beam had
        // been asked for.
        var trajectory = Run(Tube(Rate, model => model["transport"]!["mode"] = "trajectory"), expectRun: false);
        Assert.Contains(Errors(trajectory), e => e.Path == "/source/cloud/rate" && e.Code == "SCHEMA_INVALID");

        var negative = Run(Tube(-1.0), expectRun: false);
        Assert.Contains(Errors(negative), e => e.Path == "/source/cloud/rate");

        // A rate is a count over a time, and the unit has to say so.
        var length = Run(Tube(Rate, model => model["source"]!["cloud"]!["rate"]!["unit"] = "mm"), expectRun: false);
        Assert.Contains(Errors(length), e => e.Path == "/source/cloud/rate");
    }

    [Fact]
    public void ATransitTimeIsRefusedOfABeam()
    {
        // The example's own test asserts 'transitTime'; with a beam on there is none to assert,
        // and the mode comparison is of two transit times.
        var path = Tube(Rate);

        var compare = Invoke("compare", path, "--json");
        Assert.NotEqual(0, compare.Exit);
        Assert.Contains("/source/cloud/rate", compare.Stdout + compare.Stderr, StringComparison.Ordinal);

        // `new --from-example` wrote the example's test beside the model; point it at this one.
        var test = Directory.GetFiles(Path.Combine(_root, "tests"), Path.GetFileName(path)).Single();
        var tested = Invoke("test", "--project", _root, "--json");

        Assert.True(File.Exists(test));
        Assert.NotEqual(0, tested.Exit);
        Assert.Contains("continuous beam has none", tested.Stdout + tested.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void ARunWhoseEveryPhaseIsDiffusiveTakesABeamWhateverTheModelsOwnModeSays()
    {
        // The model's own mode is overridden by every phase, so no trajectory is flown and the
        // beam can act.
        var run = Run(Tube(Rate, model =>
        {
            model["transport"]!["mode"] = "trajectory";
            model["sequence"] = new JsonArray(
                new JsonObject { ["name"] = "only", ["mode"] = "diffusion", ["duration"] = new JsonObject { ["value"] = 400, ["unit"] = "us" } });
        }));

        var phase = run.GetProperty("sequence").GetProperty("phases")[0];

        Assert.Equal(Rate * 400e-6, phase.GetProperty("injected").GetDouble(), 1e-3);
    }

    private string Tube(double? rate, Action<JsonObject>? edit = null)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var name = "tube-" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(_root, "models", name + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "drift-tube-diffusion").Exit);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["schemaVersion"] = "0.17";

        if (rate is { } ions)
        {
            model["source"]!["cloud"]!["rate"] = new JsonObject { ["value"] = ions, ["unit"] = "1/s" };
        }

        edit?.Invoke(model);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private JsonElement Run(string path, bool expectRun = true)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        var root = JsonDocument.Parse(stdout).RootElement.Clone();

        if (expectRun)
        {
            Assert.True(exit == 0, stdout + stderr);
        }
        else
        {
            Assert.Equal(1, exit);
        }

        return root;
    }

    private static JsonElement Diffusion(JsonElement run) => run.GetProperty("diffusion");

    private static List<string> Codes(JsonElement run)
    {
        var codes = new List<string>();

        if (run.TryGetProperty("flightTime", out var flight) && flight.TryGetProperty("warnings", out var warnings))
        {
            codes.AddRange(warnings.EnumerateArray().Select(w => w.GetProperty("code").GetString()!));
        }

        return codes;
    }

    private static List<(string Code, string Path)> Errors(JsonElement run) =>
        [.. run.GetProperty("errors").EnumerateArray().Select(e => (e.GetProperty("code").GetString()!, e.GetProperty("path").GetString()!))];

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
