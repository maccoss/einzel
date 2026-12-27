using System.Text.Json;

namespace Einzel.Cli.Tests;

/// <summary>
/// The extension authoring loop, driven through the command surface.
/// </summary>
/// <remarks>
/// Section 5 opens with the reason this exists: agents must extend the platform,
/// not only drive it, and an extension path requiring C#, a compile and a restart
/// is not usable in a loop. So what is under test is the loop - scaffold, call,
/// read what came back - rather than the runner, which has its own tests.
/// </remarks>
public sealed class ExtensionSurfaceTests : IDisposable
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

    private void Project()
    {
        Assert.Equal(0, Run("init", _root).ExitCode);
    }

    [Fact]
    public void RegisterScaffoldsAnExtensionThatRunsImmediately()
    {
        // The same rule 'einzel init' follows: what is scaffolded works. An agent
        // with a template that runs can change one thing and see what happens; an
        // agent with a stub has to fix somebody else's code before it can start.
        Project();

        var (exitCode, stdout, _) = Run("ext", "register", "shortest", "--project", _root);

        Assert.Equal(0, exitCode);
        Assert.Contains("extension.json", stdout, StringComparison.Ordinal);

        ExtensionRoom.Give(_root, "shortest");

        var payload = Path.Combine(_root, "payload.json");

        File.WriteAllText(payload, """
        { "parameters": {}, "figures": { "resolvingPower": 8347.0 } }
        """);

        var (testCode, testOut, testErr) = Run(
            "ext", "test", "shortest", "--project", _root, "--input", payload, "--json");

        Assert.Equal(0, testCode);

        using var document = JsonDocument.Parse(testOut);
        var root = document.RootElement;

        Assert.Equal("shortest", root.GetProperty("name").GetString());
        Assert.Equal(-8347.0, root.GetProperty("output").GetProperty("value").GetDouble(), 1e-9);

        Assert.True(root.GetProperty("elapsedMs").GetDouble() > 0.0);
        Assert.Empty(testErr);
    }

    /// <summary>
    /// An extension is tried on a model as a study would call it: its settings in SI and the figures it asks for. With no model
    /// every figure is null, which is what it is handed for a design that lost its beam, and it runs.
    /// </summary>
    [Fact]
    public void AnExtensionIsTriedOnAModel()
    {
        Project();
        Assert.Equal(0, Run("ext", "register", "shortest", "--project", _root).ExitCode);
        ExtensionRoom.Give(_root, "shortest");

        var model = Path.Combine(_root, "models", "reflectron.json");
        var (exit, stdout, stderr) = Run("ext", "test", "shortest", "--project", _root, "--from-model", model, "--json");

        Assert.Equal((0, string.Empty), (exit, stderr));

        var told = JsonDocument.Parse(stdout).RootElement;
        var figures = told.GetProperty("input").GetProperty("figures");

        Assert.Equal(0.05, told.GetProperty("input").GetProperty("parameters").GetProperty("turningDepth").GetDouble(), 1e-12);
        Assert.Equal(1.01805e-5, figures.GetProperty("flightTime").GetDouble(), 1e-9);
        Assert.Equal(-figures.GetProperty("resolvingPower").GetDouble(), told.GetProperty("output").GetProperty("value").GetDouble());

        // A study of one point is handed the same.
        var (_, scanned, _) = Run("scan", model, "--parameter", "capPotential", "--from", "4", "--to", "4.4", "--points", "2", "--figure", "ext:shortest", "--project", _root, "--json");
        Assert.Equal(told.GetProperty("output").GetProperty("value").GetDouble(), JsonDocument.Parse(scanned).RootElement.GetProperty("points")[0].GetProperty("figureOfMerit").GetDouble());

        var (blankExit, blank, said) = Run("ext", "test", "shortest", "--project", _root);
        Assert.Equal(0, blankExit);
        Assert.Contains("no ions arrived", blank, StringComparison.Ordinal);
        Assert.Contains("--from-model", said, StringComparison.Ordinal);

        var both = Run("ext", "test", "shortest", "--project", _root, "--from-model", model, "--input", model);
        Assert.Equal(1, both.ExitCode);
        Assert.Contains("give one of them", both.Stderr, StringComparison.Ordinal);
    }

    /// <summary>A name that is no folder's, or cannot follow <c>ext:</c>, makes nothing anywhere.</summary>
    [Theory]
    [InlineData("../outside")]
    [InlineData("two words")]
    [InlineData("-dash")]
    [InlineData("a/b")]
    public void ANameThatCannotBeOneMakesNothing(string name)
    {
        Project();

        var refused = Assert.Throws<Einzel.Core.Errors.EinzelException>(() => Einzel.Commands.ExtensionCommand.Register(new Einzel.Project.ProjectLayout(_root), name));

        Assert.Equal("/name", refused.Error.Path);
        Assert.False(Directory.Exists(Path.Combine(_root, "outside")));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "extensions"), "extension.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void AnExtensionResultCannotPassAsFirstParty()
    {
        // GRD-6. A figure of merit computed by somebody's Python has to stay
        // distinguishable from one the engine computed, however far downstream it
        // travels.
        Project();
        Assert.Equal(0, Run("ext", "register", "attributed", "--project", _root).ExitCode);
        ExtensionRoom.Give(_root, "attributed");

        var payload = Path.Combine(_root, "payload.json");
        File.WriteAllText(payload, """{ "figures": { "resolvingPower": 1000.0 } }""");

        var (_, stdout, _) = Run(
            "ext", "test", "attributed", "--project", _root, "--input", payload, "--json");

        var warnings = JsonDocument.Parse(stdout).RootElement
            .GetProperty("warnings")
            .EnumerateArray()
            .ToArray();

        var attribution = warnings.Single(w => w.GetProperty("code").GetString() == "extension.attributed");

        Assert.Contains("attributed", attribution.GetProperty("message").GetString()!, StringComparison.Ordinal);

        // And EXT-3's gap is stated, non-suppressibly, on every sandboxed result.
        var isolation = warnings.Single(
            w => w.GetProperty("code").GetString() == "extension.isolation-incomplete");

        Assert.False(isolation.GetProperty("suppressible").GetBoolean());
    }

    [Fact]
    public void ListReportsWhatTheSandboxDoesNotDo()
    {
        // Claiming containment that is not applied is worse than having none and
        // saying so: the first makes somebody run untrusted code they would
        // otherwise have read first.
        Project();

        var (exitCode, stdout, stderr) = Run("ext", "list", "--project", _root, "--json");
        Assert.Equal(0, exitCode);

        var unenforced = JsonDocument.Parse(stdout).RootElement
            .GetProperty("unenforcedContainment")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();

        Assert.Contains(unenforced, u => u.StartsWith("no network", StringComparison.Ordinal));
        Assert.Contains(unenforced, u => u.StartsWith("filesystem confinement", StringComparison.Ordinal));

        // Also on the human path, on stderr where a diagnostic belongs.
        var (_, _, plain) = Run("ext", "list", "--project", _root);

        Assert.Contains("does NOT enforce", plain + stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExtensionOutsideTheEngineRangeIsRefusedByName()
    {
        // EXT-8's check, on the path that uses it. The updater that would report
        // this before an update is applied is not built; the comparison is.
        Project();

        var folder = Path.Combine(_root, "extensions", "ancient");
        Directory.CreateDirectory(folder);

        File.WriteAllText(Path.Combine(folder, "extension.json"), """
        {
          "name": "ancient",
          "version": "0.1.0",
          "kind": "objective",
          "entry": "extension.py",
          "engineMaximum": "0.0.1"
        }
        """);

        File.WriteAllText(Path.Combine(folder, "extension.py"), """
        def run(payload):
            return {"value": 0.0}
        """);

        var (_, stdout, _) = Run("ext", "list", "--project", _root, "--json");

        var entry = JsonDocument.Parse(stdout).RootElement
            .GetProperty("extensions")
            .EnumerateArray()
            .Single();

        Assert.Contains("untested", entry.GetProperty("incompatibility").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownExtensionSaysWhatToDoInstead()
    {
        // AGT-3: an error is a recovery instruction.
        Project();

        var (exitCode, stdout, stderr) = Run("ext", "test", "nowhere", "--project", _root);

        Assert.NotEqual(0, exitCode);

        var text = stdout + stderr;

        Assert.Contains("no extension named 'nowhere'", text, StringComparison.Ordinal);
        Assert.Contains("ext register nowhere", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOptimizerCanDriveAPythonObjective()
    {
        // Section 13: the optimizer composes objectives from section 12, which may
        // be Python extensions. This is that sentence, end to end - a study naming
        // ext:name, an optimizer that does not know the difference, and a result.
        Project();
        Assert.Equal(0, Run("ext", "register", "shortest", "--project", _root).ExitCode);
        ExtensionRoom.Give(_root, "shortest");

        var model = Path.Combine(_root, "models", "quad.json");
        Assert.Equal(0, Run("new", model, "--from-template", "quadrupole").ExitCode);

        var study = Path.Combine(_root, "studies", "objective.json");
        Directory.CreateDirectory(Path.GetDirectoryName(study)!);

        File.WriteAllText(study, """
        {
          "model": "../models/quad.json",
          "figureOfMerit": "ext:shortest",
          "variables": [
            { "parameter": "rodRatio", "minimum": 1.05, "maximum": 1.25, "unit": "1" }
          ],
          "sense": "minimize",
          "algorithm": "nelderMead",
          "maximumEvaluations": 4,
          "ions": 5,
          "seed": 3
        }
        """);

        var (exitCode, stdout, _) = Run("optimize", study, "--project", _root, "--json");

        // Four evaluations will not meet a tolerance, so the search exits with
        // ConvergenceFailure and says why. That is the honest code for a
        // budget-limited search and is not what this test is about; what matters is
        // that the optimizer drove a Python objective at all.
        Assert.Equal((int)Einzel.Core.Errors.ExitCode.ConvergenceFailure, exitCode);

        var root = JsonDocument.Parse(stdout).RootElement;

        Assert.Equal("ext:shortest", root.GetProperty("figureOfMerit").GetProperty("name").GetString());
        Assert.True(root.GetProperty("evaluations").GetInt32() > 0);
    }

    /// <summary>What the engine's own figures earn on their way to an extension is reported with its answer, by a trial and by a study.</summary>
    [Fact]
    public void WhatTheFiguresEarnedIsReported()
    {
        Project();
        Assert.Equal(0, Run("ext", "register", "shortest", "--project", _root).ExitCode);
        ExtensionRoom.Give(_root, "shortest");

        var model = Path.Combine(_root, "models", "reflectron.json");
        string[] scan = ["scan", model, "--parameter", "capPotential", "--from", "4", "--to", "4.1", "--points", "2", "--project", _root, "--json", "--figure"];
        var own = Codes(Run([.. scan, "resolvingPower"]).Stdout);
        var extended = Codes(Run([.. scan, "ext:shortest"]).Stdout);

        Assert.Contains("ENSEMBLE_SMALL", own);
        Assert.Subset(extended.ToHashSet(), own.ToHashSet());

        // Each of two figures earns it, and it is said once.
        var path = Path.Combine(_root, "extensions", "shortest", "extension.json");
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        manifest["figures"] = new System.Text.Json.Nodes.JsonArray("resolvingPower", "resolvingPower");
        File.WriteAllText(path, manifest.ToJsonString());
        var tried = Codes(Run("ext", "test", "shortest", "--project", _root, "--from-model", model, "--json").Stdout);

        Assert.Single(tried, c => c == "ENSEMBLE_SMALL");
        Assert.Contains("extension.attributed", tried);

        static List<string> Codes(string json) =>
            [.. JsonDocument.Parse(json).RootElement.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!)];
    }

    /// <summary>A Python file somebody wrote is not replaced, whether or not there is a manifest beside it.</summary>
    [Fact]
    public void AFileThatIsThereIsNotReplaced()
    {
        Project();
        var written = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "extensions", "mine")).FullName, "extension.py");
        File.WriteAllText(written, "# a day's work");

        var refused = Run("ext", "register", "mine", "--project", _root);

        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("extension.py already exists", refused.Stderr, StringComparison.Ordinal);
        Assert.Equal("# a day's work", File.ReadAllText(written));
        Assert.False(File.Exists(Path.Combine(_root, "extensions", "mine", "extension.json")));
    }

    /// <summary>
    /// One made for a model that steps a density starts from a figure a density has, and runs on it. One that asks for a figure the model
    /// has none of is refused by naming where it asks.
    /// </summary>
    [Fact]
    public void OneIsMadeForTheModelItIsToBeTriedOn()
    {
        Project();
        var tube = Path.Combine(_root, "models", "tube.json");
        Assert.Equal(0, Run("new", tube, "--from-example", "drift-tube-diffusion").ExitCode);
        Assert.Equal(0, Run("ext", "register", "arriving", "--from-model", tube, "--project", _root).ExitCode);
        Assert.Equal(0, Run("ext", "register", "sharpest", "--project", _root).ExitCode);
        Assert.Equal(0, Run("ext", "register", "flown", "--from-model", Path.Combine(_root, "models", "reflectron.json"), "--project", _root).ExitCode);
        ExtensionRoom.Give(_root, "arriving");
        ExtensionRoom.Give(_root, "sharpest");

        Assert.Equal(["transmission"], Figures("arriving"));
        Assert.Equal(["resolvingPower", "flightTime"], Figures("sharpest"));
        Assert.Equal(["resolvingPower", "flightTime"], Figures("flown"));

        var (exit, stdout, stderr) = Run("ext", "test", "arriving", "--from-model", tube, "--project", _root, "--json");
        Assert.True(exit == 0, stderr);
        var told = JsonDocument.Parse(stdout).RootElement;
        var transmission = told.GetProperty("input").GetProperty("figures").GetProperty("transmission").GetDouble();
        Assert.True(transmission > 0.0);
        Assert.Equal(-transmission, told.GetProperty("output").GetProperty("value").GetDouble(), 1e-12);

        var refused = Run("ext", "test", "sharpest", "--from-model", tube, "--project", _root);
        Assert.Equal(1, refused.ExitCode);
        Assert.Contains("'sharpest' asks for it, in the \"figures\" of its extension.json", refused.Stderr, StringComparison.Ordinal);

        IEnumerable<string> Figures(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "extensions", name, "extension.json")))
            .RootElement.GetProperty("figures").EnumerateArray().Select(f => f.GetString()!);
    }

    /// <summary>A manifest that writes null for what it has none of is one that asks for nothing.</summary>
    [Fact]
    public void ANullInAManifestIsNothingAskedFor()
    {
        Project();
        Assert.Equal(0, Run("ext", "register", "bare", "--project", _root).ExitCode);
        var path = Path.Combine(_root, "extensions", "bare", "extension.json");
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        manifest["figures"] = null;
        manifest["resources"] = null;
        File.WriteAllText(path, manifest.ToJsonString());

        var read = Einzel.Extensions.ExtensionCatalog.Discover(Path.Combine(_root, "extensions")).Single().Manifest;

        Assert.Empty(read.Figures);
        Assert.Equal(new Einzel.Extensions.ExtensionResources().TimeoutMs, read.Resources.TimeoutMs);
    }

    /// <summary>What an extension prints as it runs is said to whoever tried it.</summary>
    [Fact]
    public void WhatItWroteIsSaid()
    {
        Project();
        Assert.Equal(0, Run("ext", "register", "chatty", "--project", _root).ExitCode);
        ExtensionRoom.Give(_root, "chatty");
        File.WriteAllText(
            Path.Combine(_root, "extensions", "chatty", "extension.py"),
            "import sys\ndef run(payload):\n    print('it got here', file=sys.stderr)\n    return {'value': 1.0}\n");

        var outcome = Einzel.Commands.ExtensionCommand.Test(new Einzel.Project.ProjectLayout(_root), "chatty", null);

        Assert.Contains("It wrote: it got here", Einzel.Commands.ExtensionCommand.Say(outcome));
    }

    /// <summary>A manifest that another program holds open leaves the figures there are to choose from.</summary>
    [Fact]
    public void AManifestThatCannotBeOpenedKeepsNoFigureBack()
    {
        Project();
        var folder = Path.Combine(_root, "extensions");
        Assert.Equal(0, Run("ext", "register", "held", "--project", _root).ExitCode);
        Assert.Single(Einzel.Commands.ExtensionObjective.Offered(folder));

        using var held = new FileStream(Path.Combine(folder, "held", "extension.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Empty(Einzel.Commands.ExtensionObjective.Offered(folder));
    }
}
