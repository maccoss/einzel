using System.Diagnostics;

using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>
/// A redraw after a voltage edit adds up fields the session already solved; a redraw after
/// a geometry edit solves.
/// </summary>
public sealed class RedrawReuseTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-shell-reuse", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task AVoltageEditRedrawsFromTheHeldFieldAndAGeometryEditSolves()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", "lens.json");

        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-template", "einzel-lens"]));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var tree = new ModelTreeViewModel(session);

        var clock = Stopwatch.StartNew();
        var first = await session.ViewportAsync();
        var solving = clock.Elapsed;

        Assert.Equal((1, 0), (session.Solves.Solved, session.Solves.Reused));
        Assert.DoesNotContain(first.Warnings, w => w.Code == "field.reused");

        // The lens's one voltage: every value of it is a multiple of the field held.
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "centerPotential"), "350"));

        clock.Restart();
        var second = await session.ViewportAsync();
        var reusing = clock.Elapsed;

        Assert.Equal((1, 1), (session.Solves.Solved, session.Solves.Reused));
        Assert.Contains(second.Warnings, w => w.Code == "field.reused");

        output.WriteLine($"redraw with a solve {solving.TotalMilliseconds:F0} ms, from the held field {reusing.TotalMilliseconds:F0} ms");

        // The picture is the one a fresh solve draws: the same paths end in the same place.
        var fresh = ViewportCommand.Execute(path);

        Assert.DoesNotContain(fresh.Warnings, w => w.Code == "field.reused");
        Assert.Equal(fresh.Trajectories.Count, second.Trajectories.Count);
        Assert.NotEmpty(fresh.Trajectories);

        for (var k = 0; k < fresh.Trajectories.Count; k++)
        {
            var a = fresh.Trajectories[k].PointsMm[^1];
            var b = second.Trajectories[k].PointsMm[^1];

            Assert.Equal(fresh.Trajectories[k].Fate, second.Trajectories[k].Fate);

            for (var axis = 0; axis < 3; axis++)
            {
                Assert.Equal(a[axis], b[axis], 1e-6);
            }
        }

        // Where an electrode is, is another geometry.
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "gap"), "7"));
        _ = await session.ViewportAsync();

        Assert.Equal((2, 1), (session.Solves.Solved, session.Solves.Reused));

        // And nothing but the redraw uses what is held.
        _ = await session.ResultsAsync(preview: true);
        Assert.Equal((2, 1), (session.Solves.Solved, session.Solves.Reused));
    }

    /// <summary>The same in a volume, where a solve is what a redraw waits on.</summary>
    [Fact]
    public async Task AVolumeModelRedrawsFromTheHeldFieldToo()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", "plates.json");

        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-example", "parallel-plate-gap-3d"]));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var tree = new ModelTreeViewModel(session);

        var clock = Stopwatch.StartNew();
        _ = await session.ViewportAsync();
        var solving = clock.Elapsed;

        Assert.Equal((1, 0), (session.Solves.Solved, session.Solves.Reused));
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "appliedVolts"), "640"));

        clock.Restart();
        var second = await session.ViewportAsync();
        var reusing = clock.Elapsed;

        Assert.Equal((1, 1), (session.Solves.Solved, session.Solves.Reused));
        Assert.Contains(second.Warnings, w => w.Code == "field.reused");

        output.WriteLine($"volume redraw with a solve {solving.TotalMilliseconds:F0} ms, from the held field {reusing.TotalMilliseconds:F0} ms");

        var fresh = ViewportCommand.Execute(path);

        Assert.NotEmpty(fresh.Trajectories);

        for (var k = 0; k < fresh.Trajectories.Count; k++)
        {
            var a = fresh.Trajectories[k].PointsMm[^1];
            var b = second.Trajectories[k].PointsMm[^1];

            for (var axis = 0; axis < 3; axis++)
            {
                Assert.Equal(a[axis], b[axis], 1e-6);
            }
        }

        // A wider gap is another geometry.
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "gap"), "12"));
        _ = await session.ViewportAsync();
        Assert.Equal((2, 1), (session.Solves.Solved, session.Solves.Reused));
    }

    private static ParameterRow Row(ModelTreeViewModel tree, string name) =>
        tree.Parameters.Single(p => p.Name == name);
}
