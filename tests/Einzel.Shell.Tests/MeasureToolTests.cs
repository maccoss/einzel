using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>What clicks mean while a distance is measured.</summary>
public sealed class MeasureToolTests : IDisposable
{
    private static readonly MeasuredPoint A = new((0.0, 0.0, 0.0), "one", 2);
    private static readonly MeasuredPoint B = new((3.0, 4.0, 0.0), "two", 2);
    private static readonly MeasuredPoint C = new((3.0, 4.0, 12.0), null, 2);

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-tool").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>The first click is one end, the second the other, and a third starts again.</summary>
    [Fact]
    public void TwoClicksAreALineAndAThirdStartsAgain()
    {
        var tool = new MeasureTool();

        tool.Click(A);
        tool.Over(A);
        Assert.Empty(tool.Drawn);

        tool.Turn(true);
        Assert.Contains("measure from", tool.Hint, StringComparison.Ordinal);
        tool.Over(B);
        Assert.Equal([B], tool.Drawn);
        Assert.Null(tool.Line);

        tool.Click(A);
        Assert.Contains("other end", tool.Hint, StringComparison.Ordinal);
        Assert.Equal("5 mm", tool.Line!.Length);
        Assert.False(tool.Done);
        tool.Over(null);
        Assert.Equal([A], tool.Drawn);

        tool.Click(B);
        tool.Over(C);
        Assert.True(tool.Done);
        Assert.Equal([A, B], tool.Drawn);

        tool.Click(C);
        Assert.False(tool.Done);
        Assert.Equal(C, tool.Drawn[0]);

        tool.Turn(false);
        Assert.Empty(tool.Drawn);
        Assert.Null(tool.Line);
    }

    /// <summary>A click on nothing says so and keeps the end there was; the next one that is on something clears it.</summary>
    [Fact]
    public void AClickOnNothingIsSaid()
    {
        var tool = new MeasureTool();
        tool.Turn(true);
        tool.Click(A);
        tool.Click(null);
        Assert.Contains("nothing of the instrument", tool.Hint, StringComparison.Ordinal);
        tool.Click(B);
        Assert.Equal("5 mm", tool.Line!.Length);
        Assert.DoesNotContain("nothing", tool.Hint, StringComparison.Ordinal);
    }

    /// <summary>A line goes when the model is drawn again, since what it went to may have moved; the same picture leaves it. The Line tab takes it.</summary>
    [Fact]
    public void AnotherPictureClearsItAndTheLineTabTakesIt()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var scene = ViewportCommand.Execute(path);
        var tool = new MeasureTool();

        tool.Turn(true);
        tool.Show(scene);
        tool.Click(A);
        tool.Click(new MeasuredPoint((100.0, -1e-9, 0.0), null, 2));
        tool.Show(scene);
        Assert.True(tool.Done);

        var line = new LineViewModel();
        line.Look(scene);
        line.Between(tool.Line!);
        Assert.Equal(("0, 0, 0", "100, 0, 0"), (line.From, line.To));
        Assert.Equal(LineViewModel.Ways[^1], LineViewModel.Ways[line.Way]);
        Assert.NotNull(line.Plot);

        tool.Show(ViewportCommand.Execute(path));
        Assert.False(tool.Done);
        Assert.True(tool.Active);
        Assert.Empty(tool.Drawn);
    }
}
