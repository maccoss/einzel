using Einzel.Cli;
using Einzel.Commands;
using Einzel.Core.Errors;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>A distance and one ion's path, drawn over a picture.</summary>
public sealed class PictureNotesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-notes").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static MeasuredSpan? Read(string text) => MeasuredSpan.Parse(text, w => double.TryParse(w, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null);

    /// <summary>A length is written to the digits asked for, or to as many as its ends are given to.</summary>
    [Theory]
    [InlineData("0,0,0:0,5.7,0", "5.7 mm")]
    [InlineData("0,0,0:3,4,0", "5 mm")]
    [InlineData("0,0,0:1,1,0", "1.41 mm")]
    [InlineData("0,0,0:1,1,0:4", "1.4142 mm")]
    [InlineData("0,0,0:10,0,0", "10 mm")]
    [InlineData("0.125,0,0:10,0,0", "9.875 mm")]
    [InlineData("0,0,0:1.26,0,0:0", "1 mm")]
    [InlineData("0,0,0:12e-1,0,0", "1.2 mm")]
    [InlineData("0,0,0:1.5e1,0,0", "15 mm")]
    public void TheLengthIsWritten(string spelled, string length)
    {
        var span = Read(spelled)!;

        Assert.Equal(length, span.Length);
        Assert.Equal(span, Read(span.Spelling));
    }

    /// <summary>What is not two different places is not one.</summary>
    [Theory]
    [InlineData("0,0,0")]
    [InlineData("0,0:1,1")]
    [InlineData("1,1,1:1,1,1")]
    [InlineData("0,0,0:1,0,x")]
    [InlineData("0,0,0:1,0,0:7")]
    [InlineData("0,0,0:1,0,0:-1")]
    [InlineData("0,0,0:1,0,0:2:3")]
    public void WhatIsNoDistanceIsRefused(string spelled) => Assert.Null(Read(spelled));

    /// <summary>The words keep clear of the line at any slope, and on the picture.</summary>
    [Fact]
    public void TheWordsKeepClearOfTheLine()
    {
        const double Wide = 60.0;
        const double Tall = 16.0;

        for (var degrees = 0; degrees < 360; degrees += 7)
        {
            var (dx, dy) = (100.0 * Math.Cos(degrees * Math.PI / 180.0), 100.0 * Math.Sin(degrees * Math.PI / 180.0));
            var (x, y) = PictureNotes.Beside((400.0 - dx, 300.0 - dy), (400.0 + dx, 300.0 + dy), Wide, Tall, 10.0, 800.0, 600.0);
            var nearest = new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) }
                .Select(c => (((x + (0.5 * c.Item1 * Wide) - 400.0) * dy) - ((y + (0.5 * c.Item2 * Tall) - 300.0) * dx)) / 100.0).ToList();

            Assert.True(nearest.TrueForAll(d => d >= 9.99) || nearest.TrueForAll(d => d <= -9.99), $"{degrees} degrees: {string.Join(", ", nearest)}");
            Assert.True(y <= 300.0 + 1e-9);
        }

        var (left, top) = PictureNotes.Beside((0.0, 0.0), (10.0, 0.0), Wide, Tall, 10.0, 800.0, 600.0);
        Assert.Equal((35.0, 11.0), (left, top));
    }

    /// <summary>Each is drawn where the picture's own projection has it, reported, and refused where there is none.</summary>
    [Fact]
    public void BothAreDrawnAndReported()
    {
        var model = Path.Combine(_root, "models", "lens.json");
        Directory.CreateDirectory(Path.GetDirectoryName(model)!);
        ProjectCommands.New(model, "template", "einzel-lens");
        var project = PlotCommand.ProjectOf(model);

        byte[] Drawn(MeasuredSpan? measured, SelectedIon? selected, out StillOutcome outcome, FilmRequest? film = null, double? at = null)
        {
            var file = Path.Combine(_root, film is null ? "a.png" : "a.gif");
            outcome = StillCommand.Execute(model, project, "side", 320, 200, outputPath: file, measured: measured, selected: selected, film: film, ionsAtUs: at);
            return File.ReadAllBytes(file);
        }

        var plain = Drawn(null, null, out var none);
        Assert.Null(none.Measured);
        Assert.Null(none.SelectedIon);

        var line = Drawn(new MeasuredSpan((0, 0, 0), (0, 5.7, 0), 1), null, out var measured);
        Assert.Equal("5.7 mm", measured.Measured!.Length);
        Assert.Equal(5.7, measured.Measured.LengthMm, 12);
        Assert.NotEqual(plain, line);
        Assert.Contains("--measure-mm 0,0,0:0,5.7,0:1", System.Text.Encoding.Latin1.GetString(line), StringComparison.Ordinal);

        var path = Drawn(null, new SelectedIon(1), out var ion);
        Assert.NotEqual(plain, path);
        Assert.Contains("It reached the detector", string.Join(' ', ion.SelectedIon!.Says), StringComparison.Ordinal);
        Assert.Contains("one ion's", System.Text.Encoding.Latin1.GetString(path), StringComparison.Ordinal);

        // At the instant the ions are drawn at, unless another is asked for.
        Drawn(null, new SelectedIon(1), out var with, at: 3.0);
        Assert.Equal(3.0, with.SelectedIon!.AtUs, 9);
        Drawn(null, new SelectedIon(1, null, 2.0), out var other, at: 3.0);
        Assert.Equal(2.0, other.SelectedIon!.AtUs, 9);

        var film = Drawn(null, null, out _, new FilmRequest(8.0, 5));
        Assert.NotEqual(film, Drawn(null, new SelectedIon(1), out _, new FilmRequest(8.0, 5)));

        var refused = Assert.Throws<EinzelException>(() => Drawn(null, new SelectedIon(7), out _));
        Assert.Contains("the only one is number 1", refused.Message, StringComparison.Ordinal);
        Assert.Throws<EinzelException>(() => Drawn(null, new SelectedIon(1, "x"), out _));
    }

    /// <summary>Of several kinds, each numbered from 1, which is meant has to be said.</summary>
    [Fact]
    public void OfSeveralKindsWhichIsSaid()
    {
        var model = Path.Combine(_root, "lens.json");
        ProjectCommands.New(model, "template", "einzel-lens");
        var scene = ViewportCommand.Execute(model);
        var flight = scene.Trajectories[0];
        var two = scene with { Trajectories = [flight with { Species = "a" }, flight with { Species = "b" }] };

        Assert.Contains("one of a, b", Assert.Throws<EinzelException>(() => PictureNotes.Find(two, new SelectedIon(1), null)).Message, StringComparison.Ordinal);
        Assert.Contains("a, b", Assert.Throws<EinzelException>(() => PictureNotes.Find(two, new SelectedIon(1, "c"), null)).Message, StringComparison.Ordinal);
        Assert.Equal(1, PictureNotes.Find(two, new SelectedIon(1, "b"), null).Path);
    }
}
