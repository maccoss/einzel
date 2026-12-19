using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>The cut bar's decisions, checked without a window, on a lens that is solved once.</summary>
public sealed class CutControlTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-cutbar", Guid.NewGuid().ToString("N"));
    private readonly ViewportOutcome _lens;

    /// <summary>Draws the lens.</summary>
    public CutControlTests()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-template", "einzel-lens"]));
        _lens = ViewportCommand.Execute(path);
    }

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Nothing is cut until it is asked for, and closing it leaves nothing cut.</summary>
    [Fact]
    public void NothingIsCutUntilItIsAskedFor()
    {
        var bar = new CutControl();

        Assert.Null(bar.Making(_lens, null)());

        bar.Open(true);
        bar.Show(bar.Making(_lens, null)());

        Assert.Equal("xy", bar.Cut?.Plane);
        Assert.Equal("z = 0.00 mm", bar.Text);

        bar.Open(false);

        Assert.Null(bar.Cut);
        Assert.Equal(string.Empty, bar.Text);

        // An answer that arrives after it was closed is not shown.
        var late = new CutControl();
        late.Open(true);
        var made = late.Making(_lens, null)();
        late.Open(false);
        late.Show(made);

        Assert.Null(late.Cut);
    }

    /// <summary>The side chosen when the plane is chosen is kept while it moves and the camera turns.</summary>
    /// <remarks>
    /// The second camera looks from the other side, which would choose the other side's metal if it
    /// were asked again. Turning it round does, and turning it round twice is where it began.
    /// </remarks>
    [Fact]
    public void TheSideIsKeptUntilItIsTurnedRound()
    {
        var front = Framing.Measure(_lens, 0.0, 0.0).Matrix(1.5);
        var back = Framing.Measure(_lens, 180.0, 0.0).Matrix(1.5);
        var bar = new CutControl();

        bar.Open(true);
        bar.Show(bar.Making(_lens, front)());

        var side = bar.Cut!.KeepsPositive;

        Assert.NotEqual(side, bar.Cut.Facing(back).KeepsPositive);

        bar.Move(1.5);
        bar.Show(bar.Making(_lens, back)());

        Assert.Equal(1.5, bar.Cut!.OffsetMm);
        Assert.Equal(side, bar.Cut.KeepsPositive);
        Assert.Equal(!side, bar.Cut.LinesOnPositive);

        bar.TurnRound();
        bar.Show(bar.Making(_lens, back)());

        Assert.Equal(!side, bar.Cut!.KeepsPositive);

        // The lines stay on the face they were on.
        Assert.Equal(!side, bar.Cut.LinesOnPositive);

        bar.TurnRound();
        bar.Show(bar.Making(_lens, back)());

        Assert.Equal(side, bar.Cut!.KeepsPositive);
    }

    /// <summary>Another plane starts in the middle, open toward the viewer; the same one again stays put.</summary>
    [Fact]
    public void AnotherPlaneStartsInTheMiddle()
    {
        var matrix = Framing.Measure(_lens, 90.0, 0.0).Matrix(1.5);
        var bar = new CutControl();

        bar.Open(true);
        bar.Show(bar.Making(_lens, matrix)());
        bar.Move(2.0);
        bar.TurnRound();

        // What filling the bar in does: names the plane already drawn.
        bar.Choose("xy");
        Assert.Equal(2.0, bar.OffsetMm);

        bar.Choose("yz");
        bar.Show(bar.Making(_lens, matrix)());

        var cut = bar.Cut!;

        Assert.Equal("yz", cut.Plane);
        Assert.Equal(0.5 * (cut.LowestOffsetMm + cut.HighestOffsetMm), cut.OffsetMm, 9);
        Assert.Equal(cut.Facing(matrix).KeepsPositive, cut.KeepsPositive);
    }

    /// <summary>A plane past the end of an instrument that an edit shortened is brought back to its end.</summary>
    [Fact]
    public void APlanePastTheEndIsBroughtBack()
    {
        var bar = new CutControl();

        bar.Open(true);
        bar.Choose("yz");
        bar.Move(1e4);
        bar.Show(bar.Making(_lens, null)());

        Assert.Equal(bar.Cut!.HighestOffsetMm, bar.Cut.OffsetMm);

        bar.Forget();

        Assert.False(bar.On);
        Assert.Null(bar.Plane);
        Assert.Null(bar.OffsetMm);
    }

    /// <summary>What was asked for when the making began is what is made.</summary>
    [Fact]
    public void AMoveMadeMeanwhileIsNotInTheAnswer()
    {
        var bar = new CutControl();

        bar.Open(true);
        bar.Move(1.0);

        var making = bar.Making(_lens, null);

        bar.Move(3.0);

        Assert.Equal(1.0, making()!.OffsetMm);
    }
}
