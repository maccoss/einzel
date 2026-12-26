using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>A setting's value, tried on the picture before it is kept.</summary>
public sealed class SettingTrialTests : IDisposable
{
    private static readonly TimeSpan Quick = MovePreview.Longest / 10;
    private static readonly TimeSpan Slow = MovePreview.Longest * 10;

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-trial").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (string Path, ShellSession Session, ModelTreeViewModel Tree) Opened(string kind, string name)
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, kind, name);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));

        return (path, session, new ModelTreeViewModel(session));
    }

    private static ParameterRow Row(ModelTreeViewModel tree, string name) => tree.Parameters.Single(p => p.Name == name);

    private static ParameterRow Row(
        double value, double? least = null, double? most = null, string unit = "V", string? calculated = null) =>
        new(new ParameterOutline("x", value, calculated, unit, null, least, most, null, calculated is null));

    private static double[] Points(ViewportOutcome scene) => [.. scene.Trajectories.SelectMany(t => t.PointsMm).SelectMany(p => p)];

    /// <summary>
    /// A voltage and a size are both drawn as they will be once kept, to the bit, and trying them writes nothing,
    /// journals nothing and holds nothing.
    /// </summary>
    [Theory]
    [InlineData("centerPotential", 350.0)]
    [InlineData("gap", 7.0)]
    public async Task WhatIsTriedIsWhatIsKept(string name, double value)
    {
        var (path, session, tree) = Opened("template", "einzel-lens");
        var standing = await session.ViewportAsync();
        var (before, actions, solved) = (File.ReadAllBytes(path), session.Actions.Count, session.Solves.Solved);

        var tried = SettingTrial.Draw(path, session.Solves, name, value, solve: true);

        Assert.Null(tried.Refused);
        Assert.False(tried.NotHeld);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(actions, session.Actions.Count);
        Assert.Empty(session.Journal.Entries);
        Assert.Equal(solved, session.Solves.Solved);

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, name), SettingRange.Written(value)));
        var kept = await session.ViewportAsync();

        Assert.Equal(Points(kept), Points(tried.Scene!));
        Assert.Equal(kept.Warnings, tried.Scene!.Warnings);
        Assert.NotEqual(Points(standing), Points(tried.Scene));
    }

    /// <summary>Where no field may be solved, a voltage is still drawn from the held ones, and a size is not drawn.</summary>
    [Theory]
    [InlineData("template", "einzel-lens", "centerPotential", 350.0, "gap", 7.0)]
    [InlineData("example", "parallel-plate-gap-3d", "appliedVolts", 640.0, "gap", 11.0)]
    public async Task WithoutSolvingAVoltageFollowsAndASizeDoesNot(
        string kind, string model, string voltage, double volts, string size, double length)
    {
        var (path, session, _) = Opened(kind, model);

        // Nothing is held yet.
        Assert.True(SettingTrial.Draw(path, session.Solves, voltage, volts, solve: false).NotHeld);

        _ = await session.ViewportAsync();
        var tried = SettingTrial.Draw(path, session.Solves, voltage, volts, solve: false);

        Assert.False(tried.NotHeld);
        Assert.Contains(tried.Scene!.Warnings, w => w.Code == "field.reused");

        var refused = SettingTrial.Draw(path, session.Solves, size, length, solve: false);

        Assert.True(refused.NotHeld);
        Assert.Null(refused.Scene);
        Assert.Null(refused.Refused);
    }

    /// <summary>However many sizes are tried, the model they are tried on is still held.</summary>
    [Fact]
    public async Task TryingSizesDoesNotPushOutTheModel()
    {
        var (path, session, _) = Opened("template", "einzel-lens");
        _ = await session.ViewportAsync();

        for (var k = 0; k < Einzel.Fields.Solved.SolveReuse.Geometries + 1; k++)
        {
            Assert.NotNull(SettingTrial.Draw(path, session.Solves, "gap", 6.0 + (0.25 * k), solve: true).Scene);
        }

        Assert.False(SettingTrial.Draw(path, session.Solves, "centerPotential", 350.0, solve: false).NotHeld);
    }

    /// <summary>A value the model cannot have is a reason and not a picture.</summary>
    [Fact]
    public void AValueTheModelCannotHaveIsAReason()
    {
        var (path, session, _) = Opened("template", "einzel-lens");
        var tried = SettingTrial.Draw(path, session.Solves, "gap", -1e6, solve: true);

        Assert.Null(tried.Scene);
        Assert.False(tried.NotHeld);
        Assert.False(string.IsNullOrWhiteSpace(tried.Refused));
    }

    /// <summary>What is half typed changes nothing, and what the model already holds ends the trial.</summary>
    [Fact]
    public void OnlyAnotherNumberIsTried()
    {
        var trial = new SettingTrial();
        var row = Row(300.0);

        Assert.False(trial.Take(row, ""));
        Assert.False(trial.Take(row, "-"));
        Assert.False(trial.Take(row, "3,5"));
        Assert.False(trial.Take(row, "NaN"));
        Assert.Null(trial.Row);

        Assert.True(trial.Take(row, " 350 "));
        Assert.Equal(350.0, trial.Value);
        Assert.False(trial.Take(row, "350.0"));

        // Half of the next one: the last number stands.
        Assert.False(trial.Take(row, "3e"));
        Assert.Equal((row, 350.0), (trial.Row, trial.Value));

        Assert.False(trial.Take(row, row.Shown));
        Assert.Null(trial.Row);

        Assert.False(trial.Take(Row(1.0, calculated: "a * 2"), "5"));
        Assert.Null(trial.Row);
    }

    /// <summary>A quick model solves; a slow one uses what is held, setting by setting; one slow to fly waits.</summary>
    [Fact]
    public void WhetherThePictureFollowsIsMeasured()
    {
        var trial = new SettingTrial();
        var row = Row(300.0);

        trial.Redrew(Quick, TimeSpan.Zero, solved: true);
        Assert.Null(trial.MaySolve());

        trial.Take(row, "350");
        Assert.True(trial.MaySolve());

        // A field of minutes and the rest quick.
        trial.Redrew(Slow, Slow - Quick, solved: true);
        Assert.False(trial.MaySolve());
        Assert.DoesNotContain("waits", trial.Says(false, null)!, StringComparison.Ordinal);

        // A redraw from what is held is quick, and says nothing of a solve.
        trial.Redrew(Quick, TimeSpan.Zero, solved: false);
        Assert.False(trial.MaySolve());

        // This setting's fields are not held; asked once, until the model is redrawn.
        trial.Drew("x", new TriedPicture(null, null, NotHeld: true, Quick), solved: false);
        Assert.Null(trial.MaySolve());
        Assert.Contains("waits", trial.Says(false, null)!, StringComparison.Ordinal);
        trial.Redrew(Slow, Slow - Quick, solved: true);
        Assert.False(trial.MaySolve());

        // Slow for its flights, whoever makes the field.
        trial.Redrew(Slow, Quick, solved: true);
        Assert.Null(trial.MaySolve());

        trial.Redrew(Quick, TimeSpan.Zero, solved: true);
        Assert.True(trial.MaySolve());
        trial.Reset();
        trial.Take(row, "350");
        Assert.Null(trial.MaySolve());
    }

    /// <summary>A picture from held fields that turns out slow stops the next one, and says nothing of a solve.</summary>
    [Fact]
    public async Task ASlowTriedPictureStopsTheNext()
    {
        var (_, session, _) = Opened("template", "einzel-lens");
        var scene = await session.ViewportAsync();
        var trial = new SettingTrial();

        trial.Redrew(Slow, Slow - Quick, solved: true);
        trial.Take(Row(300.0), "350");
        trial.Drew("x", new TriedPicture(scene, null, NotHeld: false, Slow), solved: false);
        Assert.Null(trial.MaySolve());

        trial.Redrew(Quick, TimeSpan.Zero, solved: true);
        trial.Drew("x", new TriedPicture(scene, null, NotHeld: false, Slow), solved: true);
        Assert.False(trial.Solved.Follows);
        Assert.True(trial.FromHeld.Follows);
    }

    /// <summary>The line names the setting, its value and unit, and how to keep it.</summary>
    [Fact]
    public void TheLineSaysHowToKeepIt()
    {
        var trial = new SettingTrial();

        Assert.Null(trial.Says(false, "drawn"));
        trial.Take(Row(300.0), "350");

        Assert.Equal("Trying x at 350 V: Enter to keep it, Esc to go back   ·   drawn", trial.Says(false, "drawn"));
        Assert.Equal("Trying x at 350 V: let go to keep it   ·   drawn", trial.Says(true, "drawn"));
    }

    /// <summary>The slider runs as far each way as the value is from zero, inside the bounds, in round steps.</summary>
    [Theory]
    [InlineData(300.0, null, null, "V", 0.0, 600.0, 2.0)]
    [InlineData(300.0, -10000.0, 400.0, "V", 0.0, 400.0, 2.0)]
    [InlineData(-300.0, null, -50.0, "V", -600.0, -50.0, 2.0)]
    [InlineData(0.0, -500.0, 2000.0, "V", -200.0, 200.0, 2.0)]
    [InlineData(0.0, null, null, "V", -1.0, 1.0, 0.01)]
    [InlineData(500.0, null, 400.0, "V", 0.0, 500.0, 5.0)]
    [InlineData(12.0, 1.0, null, "", 1.0, 24.0, 1.0)]
    [InlineData(0.5, null, null, "", 0.0, 1.0, 0.005)]
    public void TheSliderRunsRoundTheValue(
        double value, double? least, double? most, string unit, double low, double high, double step)
    {
        var range = SettingRange.Round(Row(value, least, most, unit))!.Value;

        Assert.Equal((low, high), (range.Low, range.High));
        Assert.Equal(step, range.Step, 1e-12);
    }

    /// <summary>A calculated setting has no slider, nor one its bounds leave no room.</summary>
    [Fact]
    public void WhatCannotBeChangedHasNoSlider()
    {
        Assert.Null(SettingRange.Round(Row(3.0, calculated: "a * 2")));
        Assert.Null(SettingRange.Round(Row(3.0, 3.0, 3.0)));
    }

    /// <summary>Coming back to a setting finds the slider as it was, until its value has left it.</summary>
    [Fact]
    public void TheSliderKeepsItsRangeWhileTheValueIsOnIt()
    {
        var had = SettingRange.Round(Row(350.0));

        Assert.Equal(had, SettingRange.Again(Row(5.0), had));
        Assert.Equal(had, SettingRange.Again(Row(0.0), had));
        Assert.Equal(SettingRange.Round(Row(900.0)), SettingRange.Again(Row(900.0), had));
        Assert.Equal(SettingRange.Round(Row(-5.0)), SettingRange.Again(Row(-5.0), had));
        Assert.Equal(had, SettingRange.Again(Row(350.0), null));
        Assert.Null(SettingRange.Again(Row(5.0, calculated: "a * 2"), had));
    }

    /// <summary>What the slider puts in the box is round, within its ends, and read back as the same number.</summary>
    [Fact]
    public void WhatTheSliderWritesIsRound()
    {
        var range = new SettingRange(0.0, 403.0, 5.0);

        Assert.Equal(350.0, range.Snap(351.7));
        Assert.Equal(403.0, range.Snap(402.9));
        Assert.Equal(0.0, range.Snap(-20.0));
        Assert.Equal("0.3", SettingRange.Written(new SettingRange(0.0, 1.0, 0.1).Snap(0.31)));
        Assert.Equal("0", SettingRange.Written(-0.0));
    }
}
