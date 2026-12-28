using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Fields;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>A run, and a project's tests, solve each field they need once.</summary>
/// <remarks>Counted rather than timed: how many fields are assembled does not depend on the machine.</remarks>
public sealed class OneFieldARunTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-one-field", Guid.NewGuid().ToString("N"));

    private readonly string _model;
    private readonly ProjectLayout _project;

    /// <summary>A project with a lens in it, whose source is a warm cloud.</summary>
    public OneFieldARunTests()
    {
        Assert.Equal(0, Program.Main(["init", _root]));
        _model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Program.Main(["new", _model, "--from-template", "einzel-lens"]));
        _project = new ProjectLayout(_root);

        var document = JsonNode.Parse(File.ReadAllText(_model))!;
        document["source"]!["cloud"] = JsonNode.Parse(
            """{ "ions": 6, "seed": 3, "temperature": { "value": 300, "unit": "K" } }""");
        File.WriteAllText(_model, document.ToJsonString());
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// The nominal ion, the cloud and its turn-around time fly through one field, and the estimate
    /// of what the mesh is worth through one more on a mesh twice as coarse.
    /// </summary>
    [Fact]
    public void ARunSolvesTheDeclaredMeshOnce()
    {
        using var counting = FieldAssembly.CountBuildsForTest(out var builds);

        var run = RunCommand.Execute(_model, _project, exportVtu: false, DateTimeOffset.UnixEpoch).Run!;

        Assert.Equal(6, run.Ensemble!.Launched);
        Assert.NotNull(run.Ensemble.TurnAroundFwhmNs);
        Assert.Equal(2, builds.Builds);
    }

    /// <summary>Two tests of one model solve it once, and a change to the model between them is seen.</summary>
    [Fact]
    public void TestsOfOneModelSolveItOnce()
    {
        foreach (var kept in Directory.GetFiles(_project.Tests, "*.json", SearchOption.AllDirectories))
        {
            File.Delete(kept);
        }

        foreach (var name in (string[])["first", "second"])
        {
            File.WriteAllText(
                Path.Combine(_project.Tests, name + ".json"),
                """{ "model": "../models/lens.json", "expect": [ { "figureOfMerit": "transmission", "value": 1.0, "unit": "1", "tolerance": 0.01 } ] }""");
        }

        using var counting = FieldAssembly.CountBuildsForTest(out var builds);

        var together = TestCommand.Execute(_root);

        Assert.Equal(2, together.Tests.Count);
        Assert.True(together.AllPassed, string.Join("; ", together.Tests.Select(t => t.Failure)));
        Assert.Equal(1, builds.Builds);

        // Halfway through, the lens is written again: the second test is of what is there now.
        TestCommand.Execute(
            _root,
            (_, done, _) =>
            {
                if (done == 1)
                {
                    File.AppendAllText(_model, "\n");
                }
            },
            CancellationToken.None);

        Assert.Equal(3, builds.Builds);
    }
}
