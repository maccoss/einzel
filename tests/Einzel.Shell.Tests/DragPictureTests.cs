using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What the cut bar holds while an electrode is dragged, and after the drag is taken back.</summary>
public sealed class DragPictureTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-drag").FullName;
    private readonly ViewportOutcome _lens;
    private readonly double[] _from;
    private readonly CutControl _bar = new();
    private readonly DragPicture _drag = new();

    /// <summary>Draws the lens, cut open.</summary>
    public DragPictureTests()
    {
        var path = Path.Combine(_root, "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-template", "einzel-lens"]));
        _lens = ViewportCommand.Execute(path);

        var (azimuth, elevation) = ViewportPicture.Views["iso"];
        _from = new ViewportCamera(_lens, (azimuth, elevation)).Matrix(1.0);
        _bar.Open(true);
        _bar.Show(Made(), _bar.Asked);
    }

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ViewportCut? Made() => _bar.Making(_lens, _from)();

    /// <summary>A drag taken back leaves the bar with the cut from before it, and nothing owed.</summary>
    [Fact]
    public void ADragTakenBackGivesTheCutBack()
    {
        var before = _bar.Cut;

        _drag.Show(_lens, Made(), _bar.Asked, _bar);
        Assert.Same(_lens, _drag.Scene);
        Assert.NotSame(before, _bar.Cut);

        // The second picture of a drag is not what goes back.
        _drag.Show(_lens, Made(), _bar.Asked, _bar);

        Assert.True(_drag.TakeBack(_bar));
        Assert.Null(_drag.Scene);
        Assert.Same(before, _bar.Cut);
        Assert.False(_bar.Owed);
        Assert.False(_drag.TakeBack(_bar));
    }

    /// <summary>A plane moved just before the drag, and answered only in its picture, is owed when that goes.</summary>
    [Fact]
    public void ACutAskedForBeforeTheFirstPictureIsOwedAfterwards()
    {
        _bar.Move(2.0);
        _drag.Show(_lens, Made(), _bar.Asked, _bar);
        Assert.False(_bar.Owed);

        Assert.True(_drag.TakeBack(_bar));
        Assert.True(_bar.Owed);
    }

    /// <summary>And so is one moved while the drag's picture was up.</summary>
    [Fact]
    public void ACutAskedForDuringTheDragIsOwedAfterwards()
    {
        _drag.Show(_lens, Made(), _bar.Asked, _bar);
        _bar.Move(2.0);
        _bar.Show(Made(), _bar.Asked);
        Assert.False(_bar.Owed);

        Assert.True(_drag.TakeBack(_bar));
        Assert.True(_bar.Owed);

        // A picture whose cut was begun before the move does not answer it either.
        _drag.Show(_lens, Made(), _bar.Asked - 1, _bar);
        Assert.True(_bar.Owed);
    }

    /// <summary>A redraw takes the drag's place, and nothing goes back.</summary>
    [Fact]
    public void ARedrawTakesItsPlace()
    {
        _drag.Show(_lens, Made(), _bar.Asked, _bar);
        _drag.Forget();
        var now = _bar.Cut;

        Assert.False(_drag.TakeBack(_bar));
        Assert.Same(now, _bar.Cut);
    }
}
