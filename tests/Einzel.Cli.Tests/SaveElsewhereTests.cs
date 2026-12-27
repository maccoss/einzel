using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Cli.Tests;

/// <summary>A model copied, and an instrument written where somebody asked for it.</summary>
public sealed class SaveElsewhereTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-elsewhere", Guid.NewGuid().ToString("N"));

    public SaveElsewhereTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var (stdout, stderr, previousOut, previousError) = (new StringWriter(), new StringWriter(), Console.Out, Console.Error);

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

    private string In(params string[] parts) => Path.Combine([_root, .. parts]);

    private string New(string flag, string name)
    {
        var path = In("from", name + ".json");
        Assert.Equal(0, Run("new", path, flag, name).ExitCode);

        return path;
    }

    /// <summary>A model that reads a gas from a file beside it.</summary>
    private string Reading(string relative)
    {
        var path = New("--from-example", "drift-tube-gas-flow");
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        document["transport"]!["gas"]!["velocityField"] = new JsonObject { ["path"] = relative };
        File.WriteAllText(path, document.ToJsonString());

        var gas = Path.GetFullPath(relative, Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(Path.GetDirectoryName(gas)!);
        File.WriteAllText(gas, "the gas");

        return path;
    }

    private static string RefusedAt(params string[] args)
    {
        var (code, stdout, stderr) = Run([.. args, "--json"]);
        Assert.NotEqual(0, code);

        using var error = JsonDocument.Parse(stdout.Length > 0 ? stdout : stderr);

        return stdout + stderr;
    }

    /// <summary>The copy is the same text, whatever state the model is in, and nothing is written over.</summary>
    [Fact]
    public void ACopyIsTheModelsOwnText()
    {
        var from = New("--from-template", "einzel-lens");

        // Not a model that validates: half-finished work is what a copy is most wanted of.
        var document = JsonNode.Parse(File.ReadAllText(from))!;
        document["ion"]!["chargeNumber"] = 0;
        File.WriteAllText(from, document.ToJsonString());
        Assert.NotEqual(0, Run("validate", from).ExitCode);

        var to = In("copies", "mine.json");

        Assert.Equal(0, Run("new", to, "--from-model", from, "--dry-run").ExitCode);
        Assert.False(File.Exists(to));
        Assert.Equal(0, Run("new", to, "--from-model", from).ExitCode);
        Assert.Equal(File.ReadAllText(from), File.ReadAllText(to));

        File.WriteAllText(to, "work");
        RefusedAt("new", to, "--from-model", from);
        Assert.Equal("work", File.ReadAllText(to));
        RefusedAt("new", In("copies", "other.json"), "--from-model", In("nowhere.json"));
    }

    /// <summary>What a model reads goes with it, to the same place beside the copy.</summary>
    [Fact]
    public void WhatAModelReadsIsCopiedWithIt()
    {
        var from = Reading("gas/flow.vti");
        var to = In("copies", "mine.json");
        var gas = In("copies", "gas", "flow.vti");

        var (_, dry, _) = Run("new", to, "--from-model", from, "--dry-run");
        Assert.Contains(gas, dry, StringComparison.Ordinal);
        Assert.False(File.Exists(gas));

        Assert.Equal(0, Run("new", to, "--from-model", from).ExitCode);
        Assert.Equal("the gas", File.ReadAllText(gas));

        // The same file already there is used, and is not one this wrote.
        var again = ProjectCommands.New(In("copies", "again.json"), "model", from);
        Assert.Empty(again.Companions);

        // Another of that name is somebody's.
        File.WriteAllText(gas, "a wind");
        Assert.Contains("another file of that name", RefusedAt("new", In("copies", "third.json"), "--from-model", from), StringComparison.Ordinal);
        Assert.Equal("a wind", File.ReadAllText(gas));
        Assert.False(File.Exists(In("copies", "third.json")));

        // And a copy that could not run is not made.
        File.Delete(In("from", "gas", "flow.vti"));
        Assert.Contains("could not be run", RefusedAt("new", In("elsewhere", "mine.json"), "--from-model", from), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("elsewhere")));

        // In the same folder it is the same file, and nothing is copied.
        Assert.Equal(0, Run("new", In("copies", "beside.json"), "--from-model", In("copies", "mine.json")).ExitCode);
    }

    /// <summary>A single file is written where it was asked for, and only one named as what it is.</summary>
    [Fact]
    public void AnExportGoesWhereItWasAsked()
    {
        var model = New("--from-template", "einzel-lens");
        var (obj, vti) = (In("out", "lens.obj"), In("out", "lens.vti"));

        Assert.Equal(0, Run("export", model, "--mesh", "--out", obj, "--dry-run").ExitCode);
        Assert.False(File.Exists(obj));
        Assert.Equal(0, Run("export", model, "--mesh", "--out", obj).ExitCode);
        Assert.Contains("center", File.ReadAllText(obj), StringComparison.Ordinal);

        Assert.Equal(0, Run("export", model, "--composite", "--step-mm", "4", "--out", vti).ExitCode);
        Assert.Contains("potential_V", File.ReadAllText(vti), StringComparison.Ordinal);

        // A place nothing can be written to is refused before anything is solved, so by a dry run too.
        Directory.CreateDirectory(In("out", "folder.vti"));
        Assert.Contains("--out", RefusedAt("export", model, "--composite", "--out", In("out", "folder.vti"), "--dry-run"), StringComparison.Ordinal);

        var before = File.ReadAllText(model);
        RefusedAt("export", model, "--mesh", "--out", In("out", "lens.stl"));
        RefusedAt("export", model, "--composite", "--out", model);
        Assert.Contains("--composite or --mesh", RefusedAt("export", model, "--out", vti), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(model));
    }

    /// <summary>A named plane is the one drawn, moved by what was asked, with the long way across the page.</summary>
    [Fact]
    public void ASectionIsCutOnTheNamedPlane()
    {
        var quadrupole = New("--from-template", "segmented-quadrupole");
        var project = new ProjectLayout(_root);

        RenderOutcome Drawn(string? plane, double offset = 0.0) =>
            RenderCommand.Section(quadrupole, project, new RenderSpec { Model = quadrupole, Trajectory = false }, In("out.svg"), plane: plane, offsetMm: offset);

        string Svg(string? plane, double offset = 0.0)
        {
            _ = Drawn(plane, offset);

            return File.ReadAllText(In("out.svg"));
        }

        // The model's own is xz with z across, which is what the long way comes to for a rod set along z.
        Assert.Equal(Svg(null), Svg("xz"));
        Assert.NotEqual(Svg("xz"), Svg("yz"));

        // Across the rods between two sections there is no metal, and through the middle there is.
        Assert.NotEqual(Svg("xy", 30.0), Svg("xy", 0.0));
        Assert.Contains("one of xy, xz, yz", Assert.Throws<EinzelException>(() => Drawn("zz")).Error.Constraint, StringComparison.Ordinal);

        var flat = New("--from-template", "quadrupole");
        Assert.Contains("nothing to see", RefusedAt("render", "section", flat, "--plane", "xz", "--dry-run"), StringComparison.Ordinal);
        Assert.Contains("--plane", RefusedAt("render", "section", quadrupole, "--offset-mm", "3", "--dry-run"), StringComparison.Ordinal);
    }

    /// <summary>The tests say which they are on, and stop between one and the next with no verdict.</summary>
    [Fact]
    public void TheTestsSayWhereTheyAreAndStop()
    {
        var root = In("project");
        Assert.Equal(0, Run("init", root).ExitCode);
        Assert.Equal(0, Run("new", In("project", "models", "free.json"), "--from-example", "free-flight").ExitCode);

        var heard = new List<string>();
        var outcome = TestCommand.Execute(root, (name, done, of) => heard.Add($"{name} {done} {of}"), CancellationToken.None);

        Assert.True(outcome.AllPassed);
        Assert.Equal(outcome.Tests.Count, heard.Count);
        Assert.Equal(2, heard.Count);
        Assert.EndsWith(" 0 2", heard[0], StringComparison.Ordinal);
        Assert.EndsWith(" 1 2", heard[1], StringComparison.Ordinal);

        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => TestCommand.Execute(root, (_, _, _) => stop.Cancel(), stop.Token));
    }
}
