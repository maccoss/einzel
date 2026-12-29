using Einzel.Commands;
using Einzel.Core.Errors;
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

        // Called what the buttons over the instrument are, in the same order as the views they stand for.
        Assert.Equal(["3D", "Side", "End", "Top"], SurfaceViewModel.ViewNames.Order(StringComparer.Ordinal).OrderBy(n => n == "Top" ? 3 : n == "End" ? 2 : n == "Side" ? 1 : 0));
        Assert.Equal(SurfaceViewModel.Views.Select(SurfaceViewModel.NameOf), SurfaceViewModel.ViewNames);
        tab.Look("front");
        Assert.StartsWith("the End view", tab.TurnedSaid, StringComparison.Ordinal);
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

        var (drawn, _) = await session.SurfaceAsync(request!, tab.View, 300, 186);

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

    /// <summary>With the model edited since, the surface handed back is the one the file was written from, not the one held.</summary>
    [Fact]
    public async Task TheSurfaceHandedBackIsTheOneWritten()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var (request, _) = new SurfaceViewModel().Request();
        var (first, held) = await session.SurfaceAsync(request!, "iso", 300, 186);

        var text = File.ReadAllText(model);
        var edited = text.Replace("500", "750", StringComparison.Ordinal);
        Assert.NotEqual(text, edited);
        File.WriteAllText(model, edited);

        var (second, again) = await session.SurfaceAsync(request!, "iso", 300, 186, held: held);

        Assert.NotEqual(first.Highest, second.Highest);
        Assert.NotSame(held, again);
        Assert.Equal(second.ModelHash, again.ModelHash);
    }

    /// <summary>
    /// The ions are drawn unless they are turned off, the file is not of a picture that differs in them, and
    /// the journaled line draws them too.
    /// </summary>
    [Fact]
    public async Task TheIonsAreOnThePictureAndInTheLine()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var tab = new SurfaceViewModel();
        var (request, _) = tab.Request();

        Assert.True(tab.Ions);

        var (drawn, held) = await session.SurfaceAsync(request!, tab.View, 300, 186, ions: tab.Ions);
        var line = session.Actions[^1].Command;
        var first = File.ReadAllBytes(drawn.Artifact);

        Assert.Contains(" --ions ", line, StringComparison.Ordinal);
        Assert.Contains("1 ion over it", SurfaceViewModel.Said(drawn), StringComparison.Ordinal);

        File.Delete(drawn.Artifact);
        Assert.Equal(0, Einzel.Cli.Program.Main(["render", "surface", model, "--ions", "--width-px", "300", "--height-px", "186"]));
        Assert.Equal(first, File.ReadAllBytes(drawn.Artifact));

        tab.NoteSaved(tab.Camera, tab.Ions);
        tab.Ions = false;
        Assert.True(tab.CanSave(held: true, dated: false));

        var (without, again) = await session.SurfaceAsync(request!, tab.View, 300, 186, held: held, ions: tab.Ions);

        Assert.Same(held, again);
        Assert.NotEqual(first, File.ReadAllBytes(without.Artifact));
        Assert.DoesNotContain("--ions", session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>
    /// The color chosen for the ions is in the line the journal keeps, which draws the same file; and it makes the
    /// view one to save only while the ions are on it.
    /// </summary>
    [Fact]
    public async Task TheColorOfTheIonsIsInTheLine()
    {
        Assert.Equal(["mz", "fate"], Enumerable.Range(1, Words.SurfaceColorings.Count - 1).Select(k => FlightColors.Spelling((FlightColoring)k)));

        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var tab = new SurfaceViewModel { ColoredBy = FlightColoring.Fate };
        var (request, _) = tab.Request();

        var (drawn, held) = await session.SurfaceAsync(request!, tab.View, 300, 186, ions: tab.Ions, coloredBy: tab.ColoredBy);
        var first = File.ReadAllBytes(drawn.Artifact);

        Assert.Contains(" --ions --color-ions fate ", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Equal("arrived 1", Assert.Single(StopKeyRow.RowsFor(held.Ions, tab.ColoredBy)).Text);
        Assert.Empty(StopKeyRow.RowsFor(held.Ions, null));
        Assert.Empty(StopKeyRow.RowsFor((SurfaceIons?)null, FlightColoring.Fate));

        File.Delete(drawn.Artifact);
        Assert.Equal(0, Einzel.Cli.Program.Main(["render", "surface", model, "--ions", "--color-ions", "fate", "--width-px", "300", "--height-px", "186"]));
        Assert.Equal(first, File.ReadAllBytes(drawn.Artifact));

        tab.NoteSaved(tab.Camera, tab.Ions, tab.ColoredBy);
        Assert.True(tab.IsSaved);

        tab.ColoredBy = FlightColoring.MassToCharge;
        Assert.False(tab.IsSaved);

        // With no ions on the picture their color makes no other picture of it.
        tab.Ions = false;
        tab.NoteSaved(tab.Camera, tab.Ions, tab.ColoredBy);
        tab.ColoredBy = null;
        Assert.True(tab.IsSaved);
        Assert.DoesNotContain("color", SurfaceViewModel.Command("m.json", request!, "iso", 300, 186, ions: false, coloredBy: FlightColoring.Fate), StringComparison.Ordinal);
    }

    /// <summary>A picture that cannot be written is refused before the plane is asked for, let alone solved.</summary>
    [Fact]
    public async Task ADestinationThatCannotBeWrittenIsRefusedFirst()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));
        Directory.CreateDirectory(Path.Combine(_root, "figures", "lens.surface.png"));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));

        // Refused itself once anything is sampled, so whichever is said was looked at first.
        var refused = await Assert.ThrowsAsync<EinzelException>(() => session.SurfaceAsync(new SurfaceRequest(Samples: 1), "iso", 300, 186));

        output.WriteLine(refused.Message);
        Assert.Contains("lens.surface.png", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A view turned can be saved until it is, and not for a model edited since, or with nothing drawn.</summary>
    [Fact]
    public void AViewCanBeSavedUntilItIs()
    {
        var tab = new SurfaceViewModel();

        tab.NoteSaved(tab.Camera, tab.Ions);
        Assert.False(tab.CanSave(held: true, dated: false));

        tab.Drag(20, 0);
        Assert.True(tab.CanSave(held: true, dated: false));
        Assert.False(tab.CanSave(held: true, dated: true));
        Assert.False(tab.CanSave(held: false, dated: false));

        tab.NoteSaved(tab.Camera, tab.Ions);
        Assert.False(tab.CanSave(held: true, dated: false));
    }

    /// <summary>
    /// A surface turned by the mouse and saved is written as it was turned, from the one held; the line
    /// the journal keeps says the angles, and run, writes the same file.
    /// </summary>
    [Fact]
    public async Task ASurfaceTurnedAndSavedIsTheJournaledLines()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var tab = new SurfaceViewModel();
        var (request, _) = tab.Request();
        var (_, held) = await session.SurfaceAsync(request!, tab.View, 300, 186);

        tab.NoteSaved(tab.Camera, tab.Ions);
        tab.Drag(33, -17);

        Assert.False(tab.IsSaved);

        var (drawn, again) = await session.SurfaceAsync(request!, tab.View, 300, 186, tab.Turned, held);

        // The field was not solved a second time for a view of the same surface.
        Assert.Same(held, again);
        Assert.Equal(tab.Camera.Spelling, drawn.Camera);

        var first = File.ReadAllBytes(drawn.Artifact);
        var line = session.Actions[^1].Command;

        Assert.Contains(" --camera " + tab.Camera.Spelling + " ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("--view", line, StringComparison.Ordinal);

        File.Delete(drawn.Artifact);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. line["einzel ".Length..].Split(' ').Select(w => w.Trim('"'))]));
        Assert.Equal(first, File.ReadAllBytes(drawn.Artifact));
    }

    /// <summary>A drag turns from the view chosen, adds up, and is undone by choosing a view.</summary>
    [Fact]
    public void ADragTurnsAndAViewUndoesIt()
    {
        var tab = new SurfaceViewModel { View = "side" };

        tab.NoteSaved(tab.Camera, tab.Ions);
        Assert.True(tab.IsSaved);
        Assert.Null(tab.Turned);

        tab.Drag(10, 0);
        tab.Drag(10, -5);

        Assert.Equal(-20 * ViewportGestures.DegreesPerPixel, tab.Camera.Azimuth, 12);
        Assert.Equal(5 * ViewportGestures.DegreesPerPixel, tab.Camera.Elevation, 12);
        Assert.Contains("turned to -8 degrees round and 2 of tilt", tab.TurnedSaid, StringComparison.Ordinal);

        tab.Look("side");

        Assert.True(tab.IsSaved);

        tab.Look("top");

        Assert.False(tab.IsSaved);
        Assert.Equal(SurfaceCamera.Of("top"), tab.Camera);
        Assert.StartsWith("the Top view", tab.TurnedSaid, StringComparison.Ordinal);
    }
}
