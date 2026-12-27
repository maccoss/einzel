using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>The Line tab, without a window.</summary>
public sealed class LineTabTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-line-tab", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Model(string name)
    {
        var path = Path.Combine(_root, "models", name + ".json");

        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));
        }

        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-template", name]));

        return path;
    }

    /// <summary>A line is there before anything is typed, typing makes it the person's, and another picture moves the first and not the second.</summary>
    [Fact]
    public void ALineIsOfferedAndATypedOneStays()
    {
        var path = Model("einzel-lens");
        var scene = ViewportCommand.Execute(path);
        var line = new LineViewModel();

        line.Look(scene);
        Assert.NotNull(line.Plot);
        Assert.Equal(("0, 1, 0", "166, 1, 0", 0, false), (line.From, line.To, line.Way, line.Timed));

        // Leaving a box as it was is not typing in it.
        line.Type(line.From, line.To, line.At);
        Assert.Equal(0, line.Way);

        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "driftLength=50"]));
        var shorter = ViewportCommand.Execute(path);
        line.Look(shorter);
        Assert.Equal("116, 1, 0", line.To);

        // Either end typed over is a line of the person's own.
        line.Type(line.From, "40, 1, 0", string.Empty);
        Assert.Equal(LineViewModel.Ways.Count - 1, line.Way);
        line.Choose(0);
        Assert.Equal("116, 1, 0", line.To);

        line.Type("10 0 0", "40; 0; 0", string.Empty);
        Assert.Equal(LineViewModel.Ways.Count - 1, line.Way);
        Assert.Equal((10.0, 40.0), (line.Request!.FromMm.X, line.Request.ToMm!.Value.X));

        line.Look(scene);
        Assert.Equal(("10 0 0", "40; 0; 0"), (line.From, line.To));

        // With no picture to read, what was drawn stays.
        line.Look(null);
        Assert.NotNull(line.Plot);

        line.Forget();
        Assert.Equal((0, null, string.Empty), (line.Way, line.Plot, line.From));
    }

    /// <summary>What cannot be read is said in words, with no graph and nothing to save.</summary>
    /// <param name="from">The start.</param>
    /// <param name="to">The end.</param>
    /// <param name="at">The time.</param>
    /// <param name="says">What the tab says.</param>
    [Theory]
    [InlineData("0, 0", "0, 0, 10", "", "three numbers")]
    [InlineData("0, 0, 10", "0, zero, 10", "", "three numbers")]
    [InlineData("0, 0, 10", "0, 0, 10", "", "same place")]
    [InlineData("0, 0, 0", "0, 0, 10", "soon", "'soon' is not one")]
    [InlineData("0, 0, 0", "0, 0, 10", "-1", "'-1' is not one")]
    [InlineData("900, 0, 0", "990, 0, 0", "", "no field to draw there")]
    public void WhatCannotBeDrawnIsSaid(string from, string to, string at, string says)
    {
        var line = new LineViewModel();
        line.Look(ViewportCommand.Execute(Model("quadrupole-rf")));
        Assert.True(line.Timed);

        line.Type(from, to, at);

        Assert.Contains(says, line.Status, StringComparison.Ordinal);
        Assert.Null(line.Plot);
        Assert.Null(line.Request);
    }

    /// <summary>A time is read where there is one to ask for, and half a cycle on the potential is the other way up.</summary>
    [Fact]
    public void ADrivenFieldIsReadWhenAsked()
    {
        var line = new LineViewModel();
        line.Look(ViewportCommand.Execute(Model("quadrupole-rf")));
        line.Choose(1);
        var before = line.Plot!.Series[0].Y;

        line.Type(line.From, line.To, "0.5");
        Assert.Equal(1, line.Way);
        Assert.Equal(0.5, line.Request!.AtUs);

        Assert.All(before.Zip(line.Plot!.Series[0].Y), p => Assert.Equal(-(p.First ?? 0.0), p.Second ?? 0.0, 6));
    }

    /// <summary>A saved graph is journaled as the command that draws it again, to the byte.</summary>
    [Fact]
    public async Task ASavedGraphIsTheCommands()
    {
        var path = Model("quadrupole-rf");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var line = new LineViewModel();
        line.Look(ViewportCommand.Execute(path));
        line.Choose(2);
        line.Show(1);
        line.Type(line.From, line.To, "0.1");

        var figure = Path.Combine(_root, "figures", "across.svg");
        Assert.Equal(figure, await session.SaveLineAsync(line.Request!, line.Of, figure));

        var said = session.Actions[^1].Command;
        Assert.Contains("--of field", said, StringComparison.Ordinal);

        var saved = File.ReadAllBytes(figure);
        File.Delete(figure);

        var words = said.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        Assert.Equal(saved, File.ReadAllBytes(figure));
    }

    /// <summary>A frame of a watched run has no field, and does not take the place of the picture the line is still to be read from.</summary>
    [Fact]
    public async Task AWatchedFrameLeavesThePictureOwed()
    {
        var path = Path.Combine(_root, "tube.json");
        Directory.CreateDirectory(_root);
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-example", "drift-tube-diffusion"]));
        var scene = ViewportCommand.Execute(path);
        ViewportOutcome? frame = null;
        _ = await new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)).WatchAsync(new Watcher(f => frame ??= f, TimeSpan.Zero));
        Assert.NotNull(frame);
        Assert.True(ProbeLine.HasField(scene));
        Assert.False(ProbeLine.HasField(frame));

        var line = new LineViewModel();
        Assert.False(line.Look());
        line.Owe(scene);
        line.Owe(frame);
        line.Owe(null);
        Assert.True(line.Look());
        Assert.NotNull(line.Plot);

        // Read once, and not kept for another model.
        Assert.False(line.Look());
        line.Owe(scene);
        line.Forget();
        Assert.False(line.Look());
    }

    /// <summary>A box somebody is typing in is left alone, until what is typed has been taken.</summary>
    /// <param name="focused">Whether it has the keyboard.</param>
    /// <param name="holds">What it holds.</param>
    /// <param name="may">Whether it may be filled.</param>
    [Theory]
    [InlineData(true, "0, 1", false)]
    [InlineData(true, "", false)]
    [InlineData(true, "given", true)]
    [InlineData(true, "wanted", true)]
    [InlineData(false, "0, 1", true)]
    public void ABoxBeingTypedInIsLeft(bool focused, string holds, bool may) =>
        Assert.Equal(may, LineViewModel.MayFill(focused, holds, "given", "wanted"));
}
