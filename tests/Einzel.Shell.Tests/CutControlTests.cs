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

    /// <summary>The camera the window opens a model in.</summary>
    private double[] Iso
    {
        get
        {
            var (azimuth, elevation) = ViewportPicture.Views["iso"];

            return new ViewportCamera(_lens, (azimuth, elevation)).Matrix(1.0);
        }
    }

    /// <summary>Makes the cut asked for and shows it, as the window does with nothing in between.</summary>
    private void Take(CutControl bar, double[] matrix)
    {
        var asked = bar.Asked;
        bar.Show(bar.Making(_lens, matrix)(), asked);
    }

    /// <summary>Nothing is cut until it is asked for, and closing it leaves nothing cut.</summary>
    [Fact]
    public void NothingIsCutUntilItIsAskedFor()
    {
        var bar = new CutControl();

        Assert.Null(bar.Making(_lens, Iso)());

        bar.Open(true);
        Take(bar, Iso);

        Assert.Equal("xy", bar.Cut?.Plane);
        Assert.Equal("z = 0.00 mm", bar.Text);

        bar.Open(false);

        Assert.Null(bar.Cut);
        Assert.Equal(string.Empty, bar.Text);

        // An answer that arrives after it was closed is not shown.
        var late = new CutControl();
        late.Open(true);
        var asked = late.Asked;
        var made = late.Making(_lens, Iso)();
        late.Open(false);
        late.Show(made, asked);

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
        Take(bar, front);

        var side = bar.Cut!.KeepsPositive;

        Assert.NotEqual(side, bar.Cut.Facing(back).KeepsPositive);

        bar.Move(1.5);
        Take(bar, back);

        Assert.Equal(1.5, bar.Cut!.OffsetMm);
        Assert.Equal(side, bar.Cut.KeepsPositive);
        Assert.Equal(!side, bar.Cut.LinesOnPositive);

        bar.TurnRound();
        Take(bar, back);

        Assert.Equal(!side, bar.Cut!.KeepsPositive);

        // The lines stay on the face they were on.
        Assert.Equal(!side, bar.Cut.LinesOnPositive);

        bar.TurnRound();
        Take(bar, back);

        Assert.Equal(side, bar.Cut!.KeepsPositive);
    }

    /// <summary>Another plane starts in the middle, open toward the viewer; the same one again stays put.</summary>
    [Fact]
    public void AnotherPlaneStartsInTheMiddle()
    {
        var matrix = Framing.Measure(_lens, 90.0, 0.0).Matrix(1.5);
        var bar = new CutControl();

        bar.Open(true);
        Take(bar, matrix);
        bar.Move(2.0);
        bar.TurnRound();

        // What filling the bar in does: names the plane already drawn.
        bar.Choose("xy");
        Assert.Equal(2.0, bar.OffsetMm);

        bar.Choose("yz");
        Take(bar, matrix);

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
        Take(bar, Iso);

        Assert.Equal(bar.Cut!.HighestOffsetMm, bar.Cut.OffsetMm);

        bar.Forget();

        Assert.False(bar.On);
        Assert.Null(bar.Plane);
        Assert.Null(bar.OffsetMm);
    }

    /// <summary>A tilt keeps the side and the place, and another plane starts without one.</summary>
    [Fact]
    public void ATiltIsKeptUntilAnotherPlaneIsChosen()
    {
        var bar = new CutControl();
        bar.Open(true);
        bar.Choose("yz");
        bar.Move(48.0);
        Take(bar, Iso);

        var keeps = bar.Cut!.KeepsPositive;
        var asked = bar.Asked;

        bar.Lean(new CutTilt(0.0, 30.0));
        Assert.Equal(asked + 1, bar.Asked);
        bar.Lean(new CutTilt(0.0, 30.0));
        Assert.Equal(asked + 1, bar.Asked);
        Take(bar, Iso);

        Assert.Equal(new CutTilt(0.0, 30.0), bar.Cut!.Tilt);
        Assert.Equal(48.0, bar.Cut.OffsetMm);
        Assert.Equal(keeps, bar.Cut.KeepsPositive);
        Assert.Equal("about y: 0\u00b0", bar.FirstTiltText);
        Assert.Equal("about z: 30\u00b0", bar.SecondTiltText);

        // Moved and turned round, it leans as it did.
        bar.Move(60.0);
        bar.TurnRound();
        Take(bar, Iso);

        Assert.Equal(new CutTilt(0.0, 30.0), bar.Cut!.Tilt);
        Assert.Equal(!keeps, bar.Cut.KeepsPositive);

        bar.Choose("xy");
        Take(bar, Iso);

        Assert.True(bar.Cut!.Tilt.None);
        Assert.True(bar.Tilt.None);
    }

    /// <summary>Facing the viewer turns the plane square to them, open toward them, and leaves it where it was moved to.</summary>
    [Fact]
    public void ThePlaneIsTurnedToFaceTheViewer()
    {
        var bar = new CutControl();
        bar.Open(true);
        bar.Choose("yz");
        bar.Move(48.0);
        Take(bar, Iso);

        // From in front and a little to one side: the plane nearest to that is still yz.
        var matrix = new ViewportCamera(_lens, (110.0, -15.0)).Matrix(1.0);
        bar.Face(matrix);
        Take(bar, matrix);

        var cut = bar.Cut!;

        Assert.Equal("yz", cut.Plane);
        Assert.Equal(48.0, cut.OffsetMm);

        // The viewer is along (cos e sin a, -sin e, cos e cos a) = (0.908, 0.259, -0.330), and x turned by
        // A about y and then B about z is (cos A cos B, cos A sin B, -sin A).
        Assert.Equal(new CutTilt(19.3, 15.9), cut.Tilt);

        // It had opened toward the other end, where the first view is from.
        Assert.Equal(cut.Facing(matrix).KeepsPositive, cut.KeepsPositive);
        Assert.NotEqual(cut.Facing(Iso).KeepsPositive, cut.KeepsPositive);

        // And turned round since, it is open toward the viewer again.
        bar.TurnRound();
        bar.Face(matrix);
        Take(bar, matrix);

        Assert.Equal(cut.KeepsPositive, bar.Cut!.KeepsPositive);

        // From the side, it is another plane, and goes where that one is put.
        var side = new ViewportCamera(_lens, (0.0, 0.0)).Matrix(1.0);
        bar.Face(side);
        Take(bar, side);

        Assert.Equal("xy", bar.Cut!.Plane);
        Assert.Equal(0.0, bar.Cut.OffsetMm);
        Assert.True(bar.Cut.Tilt.None);
        Assert.Null(bar.OffsetMm);
    }

    /// <summary>A cut asked for before Face me says nothing about which side to open, though it is of the same plane.</summary>
    [Fact]
    public void FacingTheViewerIsNotAnsweredByACutAlreadyBeingMade()
    {
        var bar = new CutControl();
        bar.Open(true);
        bar.Choose("yz");
        bar.Move(48.0);
        Take(bar, new ViewportCamera(_lens, (-70.0, -15.0)).Matrix(1.0));

        var other = new ViewportCamera(_lens, (110.0, -15.0)).Matrix(1.0);
        bar.Lean(new CutTilt(5.0, 0.0));
        var (asked, making) = (bar.Asked, bar.Making(_lens, other));

        bar.Face(other);
        bar.Show(making(), asked);
        Assert.True(bar.Owed);
        Assert.NotEqual(bar.Cut!.Facing(other).KeepsPositive, bar.Cut.KeepsPositive);

        Take(bar, other);
        Assert.Equal(bar.Cut!.Facing(other).KeepsPositive, bar.Cut.KeepsPositive);
        Assert.Equal(48.0, bar.Cut.OffsetMm);
    }

    /// <summary>Facing the viewer straight after another plane is chosen does not take the last plane's place for its own.</summary>
    [Fact]
    public void FacingTheViewerJustAfterChoosingAPlaneStartsInItsMiddle()
    {
        var bar = new CutControl();
        bar.Open(true);
        bar.Choose("yz");
        bar.Move(80.0);
        Take(bar, Iso);

        var end = new ViewportCamera(_lens, (10.0, -10.0)).Matrix(1.0);
        bar.Choose("xy");
        bar.Face(end);
        Take(bar, end);

        Assert.Equal("xy", bar.Cut!.Plane);
        Assert.Equal(0.0, bar.Cut.OffsetMm);
        Assert.False(bar.Cut.Tilt.None);
    }

    /// <summary>One slider sets one tilt: the other is what was last asked for, drawn or not.</summary>
    [Fact]
    public void ATiltTakenOffStaysOff()
    {
        var bar = new CutControl();
        bar.Open(true);
        bar.Choose("yz");
        bar.LeanFirst(30.0);
        bar.LeanSecond(-20.0);
        Assert.Equal(new CutTilt(30.0, -20.0), bar.Tilt);
        bar.LeanFirst(25.0);
        Assert.Equal(new CutTilt(25.0, -20.0), bar.Tilt);
        Take(bar, Iso);

        // Nothing drawn since, so the sliders still show the tilt that was taken off.
        bar.Lean(default);
        bar.LeanSecond(10.0);
        Assert.Equal(new CutTilt(0.0, 10.0), bar.Tilt);

        bar.Choose("xz");
        bar.LeanFirst(5.0);
        Assert.Equal(new CutTilt(5.0, 0.0), bar.Tilt);
    }

    /// <summary>What was asked for when the making began is what is made.</summary>
    [Fact]
    public void AMoveMadeMeanwhileIsNotInTheAnswer()
    {
        var bar = new CutControl();

        bar.Open(true);
        bar.Move(1.0);

        var making = bar.Making(_lens, Iso);

        bar.Move(3.0);

        Assert.Equal(1.0, making()!.OffsetMm);
    }

    /// <summary>
    /// A change asked for while a cut was being made is owed until a cut that answers it is shown,
    /// and closing one is never undone by an answer that was on its way.
    /// </summary>
    /// <remarks>
    /// The redraw after an edit makes the new scene's cut in the background. A slider moved or
    /// the cut closed meanwhile was set aside and then forgotten, which left a picture cut open
    /// under a button that said it was not.
    /// </remarks>
    [Fact]
    public void AChangeMadeMeanwhileIsOwed()
    {
        var bar = new CutControl();

        Assert.False(bar.Owed);

        bar.Open(true);
        Assert.True(bar.Owed);

        Take(bar, Iso);
        Assert.False(bar.Owed);

        foreach (var change in (Action[])[() => bar.Move(2.0), bar.TurnRound, () => bar.Choose("yz"), () => bar.Open(false)])
        {
            var asked = bar.Asked;
            var made = bar.Making(_lens, Iso)();

            change();
            bar.Show(made, asked);

            Assert.True(bar.Owed);

            Take(bar, Iso);
            Assert.False(bar.Owed);
        }

        Assert.Null(bar.Cut);
    }

    /// <summary>The first cut opens toward the camera it will be seen from, on every plane.</summary>
    [Fact]
    public void TheFirstCutOpensTowardTheView()
    {
        foreach (var plane in CutControl.Planes)
        {
            var bar = new CutControl();

            bar.Open(true);
            bar.Choose(plane);
            Take(bar, Iso);

            var deeper = Iso[2 + (4 * (plane == "xy" ? 2 : plane == "xz" ? 1 : 0))] > 0.0;

            Assert.Equal(deeper, bar.Cut!.KeepsPositive);
        }
    }

    /// <summary>What reading the plane found is said by code, with the words behind it, and nothing where it found nothing.</summary>
    [Fact]
    public void TheBarSaysWhatThePlaneFound()
    {
        var bar = new CutControl();

        bar.Open(true);
        Take(bar, Iso);

        var clean = bar.Cut! with { Warnings = [] };
        bar.Show(clean, bar.Asked);

        Assert.Null(bar.Warned);
        Assert.Null(bar.WarnedInFull);

        bar.Show(
            clean with
            {
                Warnings =
                [
                    new("render.plateau-disagrees", "the ring reads 657 V", Einzel.Core.Results.WarningSeverity.ValidityViolation),
                    new("probe.refused", "3 points refused", Einzel.Core.Results.WarningSeverity.Qualified),
                ],
            },
            bar.Asked);

        Assert.Equal(
            WarningWords.Of("render.plateau-disagrees")!.Says + " " + WarningWords.Of("probe.refused")!.Says, bar.Warned);
        Assert.Contains("(render.plateau-disagrees)", bar.WarnedInFull, StringComparison.Ordinal);
        Assert.Contains("657 V", bar.WarnedInFull, StringComparison.Ordinal);
        Assert.Contains("3 points", bar.WarnedInFull, StringComparison.Ordinal);
    }

    /// <summary>
    /// Coloring by strength is asked for like any other change, is kept when the plane is moved or
    /// changed, and is what the cut made says.
    /// </summary>
    [Fact]
    public void ColoringByStrengthIsAskedForAndKept()
    {
        var bar = new CutControl();
        bar.Open(true);
        Take(bar, Iso);

        Assert.False(bar.Cut!.ByStrength);

        var asked = bar.Asked;
        bar.ColorByStrength(true);

        Assert.Equal(asked + 1, bar.Asked);
        Assert.True(bar.Owed);

        Take(bar, Iso);

        Assert.True(bar.Cut!.ByStrength);
        Assert.NotNull(bar.Cut.StrengthScale);

        bar.Move(10.0);
        Take(bar, Iso);
        Assert.True(bar.Cut!.ByStrength);

        bar.Choose("xz");
        Take(bar, Iso);
        Assert.True(bar.Cut!.ByStrength);

        // Asking for what is already so asks for nothing.
        asked = bar.Asked;
        bar.ColorByStrength(true);
        Assert.Equal(asked, bar.Asked);

        bar.ColorByStrength(false);
        Take(bar, Iso);
        Assert.False(bar.Cut!.ByStrength);
    }
}
