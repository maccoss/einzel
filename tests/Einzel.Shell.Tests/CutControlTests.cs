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

        Assert.Equal("render.plateau-disagrees, probe.refused", bar.Warned);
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
