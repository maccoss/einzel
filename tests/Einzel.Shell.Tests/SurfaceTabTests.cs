using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>The Surface tab: what it accepts, and the line it leaves in the journal.</summary>
public sealed class SurfaceTabTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-surface-tab", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// An empty offset is the middle, a number is millimeters, and anything else is refused saying
    /// what was typed; the plane the model suggests is asked for as none.
    /// </summary>
    [Theory]
    [InlineData("", null, null)]
    [InlineData("  ", null, null)]
    [InlineData("12.5", 12.5, null)]
    [InlineData(" -3 ", -3.0, null)]
    [InlineData("1e-3", 1e-3, null)]
    [InlineData("abc", null, "'abc' is not a number")]
    [InlineData("1e999", null, "'1e999' is not a number")]
    [InlineData("3,5", null, "'3,5' is not a number")]
    public void TheOffsetIsANumberOrTheMiddle(string typed, double? offset, string? refused)
    {
        var tab = new SurfaceViewModel { Offset = typed };
        var (request, problem) = tab.Request();

        if (refused is null)
        {
            Assert.Null(problem);
            Assert.Equal(offset, request!.OffsetMm);
            Assert.Null(request.Plane);
        }
        else
        {
            Assert.Null(request);
            Assert.Contains(refused, problem, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An edit made while a surface is drawn is known when the draw ends, so the picture is shown as
    /// of an earlier model; one made before the draw started is not held against it.
    /// </summary>
    [Fact]
    public void AnEditDuringADrawDatesIt()
    {
        var tab = new SurfaceViewModel();

        tab.NoteEdit();

        var started = tab.Edits;

        Assert.False(tab.EditedSince(started));

        tab.NoteEdit();

        Assert.True(tab.EditedSince(started));
        Assert.False(tab.EditedSince(tab.Edits));
    }

    /// <summary>The choices reach the request as the command spells them.</summary>
    [Fact]
    public void TheChoicesReachTheRequest()
    {
        var tab = new SurfaceViewModel { Plane = "yz", Height = "energy", CycleMean = true, View = "side" };
        var (request, _) = tab.Request();

        Assert.Equal("yz", request!.Plane);
        Assert.Equal(SurfaceHeight.Energy, request.Height);
        Assert.True(request.CycleMean);

        var line = SurfaceViewModel.Command("m.json", request with { OffsetMm = 0.1 + 0.2 }, "side", 320, 200);

        Assert.Equal("einzel render surface m.json --plane yz --offset-mm 0.30000000000000004 --height energy --cycle-mean --view side --width-px 320 --height-px 200", line);
        Assert.Equal(SurfaceCommand.Views.Keys, SurfaceViewModel.Views);
    }

    /// <summary>
    /// The surface drawn from the tab is written where the command writes it, and the line the journal
    /// keeps, run, writes the same file byte for byte.
    /// </summary>
    [Fact]
    public async Task TheJournaledLineDrawsTheSameSurface()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var tab = new SurfaceViewModel { Plane = "xy", Offset = "0.5", View = "side" };
        var (request, _) = tab.Request();

        var drawn = await session.SurfaceAsync(request!, tab.View, 300, 186);

        Assert.Equal(Path.Combine(_root, "figures", "lens.surface.png"), drawn.Artifact);
        Assert.Equal(0.5, drawn.OffsetMm);

        var first = File.ReadAllBytes(drawn.Artifact);
        File.Delete(drawn.Artifact);

        var line = session.Actions[^1].Command;
        output.WriteLine(line);
        output.WriteLine(SurfaceViewModel.Said(drawn));

        Assert.StartsWith("einzel render surface ", line, StringComparison.Ordinal);

        var words = line["einzel ".Length..].Split(' ').Select(w => w.Trim('"')).ToArray();

        Assert.Equal(0, Einzel.Cli.Program.Main(words));
        Assert.Equal(first, File.ReadAllBytes(drawn.Artifact));
        Assert.Contains("xy plane at z = 0.5 mm", SurfaceViewModel.Said(drawn), StringComparison.Ordinal);
    }
}
