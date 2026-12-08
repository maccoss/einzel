using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Electrodes that are detectors too (<c>detector.collectors</c>, schema 0.19), through
/// <c>einzel run</c>.
/// </summary>
/// <remarks>
/// The model is the corpus slit: a Gaussian beam of sigma 1 mm through a slit of half-width
/// 1 mm between two grounded jaws, so the field is exactly zero and where each ion ends is
/// geometry. erf(1/root 2) = 0.68269 of the beam passes, and by symmetry half of the rest
/// lands on each jaw: 0.15866. Declaring a jaw a collector must move exactly the ions that
/// struck it from the losses to the arrivals and change nothing else.
/// </remarks>
public sealed class DetectorCollectorTests(ITestOutputHelper output) : IDisposable
{
    private const double Through = 0.682689492;
    private const double OnOneJaw = (1.0 - Through) / 2.0;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-collect-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void AStrikeOnACollectorIsAnArrivalAndNothingElseMoves()
    {
        var plain = Ensemble(Run(Slit()));
        var one = Ensemble(Run(Slit("slitUpper")));
        var both = Ensemble(Run(Slit("slitUpper", "slitLower")));

        var launched = plain.GetProperty("launched").GetInt32();
        var passed = plain.GetProperty("arrived").GetInt32();
        var upper = Loss(plain, "slitUpper");
        var lower = Loss(plain, "slitLower");

        output.WriteLine($"of {launched}: {passed} through, {upper} on the upper jaw, {lower} on the lower");

        // The geometry, to four standard errors of a binomial count.
        Assert.InRange(passed / (double)launched, Through - Sigma(Through, launched), Through + Sigma(Through, launched));
        Assert.InRange(upper / (double)launched, OnOneJaw - Sigma(OnOneJaw, launched), OnOneJaw + Sigma(OnOneJaw, launched));

        // With no collector declared there is one detector and no itemization of arrivals.
        Assert.False(plain.TryGetProperty("arrivedAt", out _));

        // One jaw collecting: its ions arrive, the other jaw's are still lost.
        Assert.Equal(passed + upper, one.GetProperty("arrived").GetInt32());
        Assert.Equal(0, Loss(one, "slitUpper"));
        Assert.Equal(lower, Loss(one, "slitLower"));
        Assert.Equal(upper, At(one, "slitUpper"));
        Assert.Equal(passed, At(one, "the detector plane"));

        // Both: every ion arrives somewhere, and the transmission says so.
        Assert.Equal(launched, both.GetProperty("arrived").GetInt32());
        Assert.Equal(0, both.GetProperty("losses").GetArrayLength());
        Assert.Equal(1.0, both.GetProperty("transmission").GetProperty("value").GetDouble(), 12);
    }

    [Fact]
    public void ACollectorThatCannotCollectIsRefusedByName()
    {
        // A name that is no electrode's would declare a detector that never collects.
        var unknown = Run(Slit("slitUper"), expectRun: false);

        Assert.Contains(Errors(unknown), e => e == "/detector/collectors/0");

        // A density's strikes are its named losses.
        var diffusive = Run(Slit(["slitUpper"], model =>
        {
            model["transport"]!["mode"] = "diffusion";
        }), expectRun: false);

        Assert.Contains(Errors(diffusive), e => e == "/detector/collectors");
    }

    private static double Sigma(double p, int n) => 4.0 * Math.Sqrt(p * (1.0 - p) / n);

    private static int Loss(JsonElement ensemble, string surface) =>
        ensemble.GetProperty("losses").EnumerateArray()
            .Where(l => l.GetProperty("surface").GetString() == surface)
            .Sum(l => l.GetProperty("ions").GetInt32());

    private static int At(JsonElement ensemble, string surface) =>
        ensemble.GetProperty("arrivedAt").EnumerateArray()
            .Where(l => l.GetProperty("surface").GetString() == surface)
            .Sum(l => l.GetProperty("ions").GetInt32());

    private string Slit(params string[] collectors) => Slit(collectors, null);

    private string Slit(string[] collectors, Action<JsonObject>? edit)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var name = "slit-" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(_root, "models", name + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "slit-transmission").Exit);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["schemaVersion"] = "0.19";

        if (collectors.Length > 0)
        {
            model["detector"]!["collectors"] = new JsonArray([.. collectors.Select(c => (JsonNode)c)]);
        }

        edit?.Invoke(model);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private static JsonElement Ensemble(JsonElement run) => run.GetProperty("ensemble");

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

    private static List<string> Errors(JsonElement run) =>
        run.TryGetProperty("errors", out var errors)
            ? [.. errors.EnumerateArray().Select(e => e.GetProperty("path").GetString()!)]
            : [];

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
