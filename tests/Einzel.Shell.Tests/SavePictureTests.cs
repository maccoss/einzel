using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>Saving the picture on the screen, and the line the journal keeps for it.</summary>
/// <remarks>
/// The claim is Amendment 25's: what the window did can be done again from the command line. A view
/// turned and zoomed by hand had no spelling until a still could take a camera, so the test runs the
/// line the journal kept and asks for the same file, byte for byte.
/// </remarks>
public sealed class SavePictureTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-save-picture", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// A picture turned about a point, zoomed, cut open, turned round and colored by the field's
    /// strength, with an electrode hidden, is written; and the journaled command, run, writes the same bytes.
    /// </summary>
    [Fact]
    public async Task TheJournaledLineDrawsTheSamePicture()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var scene = await session.ViewportAsync();

        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);
        camera.Orbit(-25.0, 15.0, (60.0, 3.0, 0.0));
        camera.ZoomAbout(2.2, 0.15, -0.1);

        var bar = new CutControl();
        bar.Open(true);
        bar.ColorByStrength(true);
        bar.Lean(new CutTilt(-12.3, 25.0));
        bar.Show(bar.Making(scene, camera.Matrix(1.5))(), bar.Asked);
        bar.TurnRound();
        bar.Show(bar.Making(scene, camera.Matrix(1.5))(), bar.Asked);

        var picture = new PictureOnScreen(
            camera.Still(1.5), 240, 160, new HashSet<string>(StringComparer.Ordinal) { "entrance" }, bar.Cut, SeeThrough: true, IonsAtUs: 3.3, ColoredBy: FlightColoring.MassToCharge);

        var saved = Path.Combine(_root, "figures", "saved.png");
        Assert.Equal(saved, await session.SavePictureAsync(picture, saved));

        var line = session.Actions[^1].Command;
        output.WriteLine(line);

        Assert.StartsWith("einzel render still ", line, StringComparison.Ordinal);
        Assert.Contains("--camera " + picture.Camera.Spelling, line, StringComparison.Ordinal);
        Assert.Contains("--cut-keeps " + (bar.Cut!.KeepsPositive ? "positive" : "negative"), line, StringComparison.Ordinal);
        Assert.Contains("--hide entrance", line, StringComparison.Ordinal);
        Assert.Contains("--see-through", line, StringComparison.Ordinal);
        Assert.Contains("--cut-color field", line, StringComparison.Ordinal);
        Assert.Contains("--cut-tilt -12.3,25 ", line, StringComparison.Ordinal);
        Assert.Contains("--ions-at-us 3.3 ", line, StringComparison.Ordinal);
        Assert.Contains("--color-ions mz ", line, StringComparison.Ordinal);

        var again = Path.Combine(_root, "figures", "again.png");
        var words = Words(line["einzel ".Length..]).Select(w => w == saved ? again : w).ToArray();

        Assert.Equal(0, Einzel.Cli.Program.Main(words));
        Assert.Equal(File.ReadAllBytes(saved), File.ReadAllBytes(again));
    }

    /// <summary>The line the journal keeps for a redraw can be run, for a model of several species as for one of one ion.</summary>
    [Theory]
    [InlineData("\"ion\": { \"massToCharge\": { \"value\": 500, \"unit\": \"Da\" }, \"chargeNumber\": 1 }", 1)]
    [InlineData("\"species\": [ { \"name\": \"a\", \"massToCharge\": { \"value\": 200, \"unit\": \"Da\" }, \"chargeNumber\": 1 }, { \"name\": \"b\", \"massToCharge\": { \"value\": 900, \"unit\": \"Da\" }, \"chargeNumber\": 1 } ]", 2)]
    public async Task TheJournaledRedrawRuns(string ions, int flights)
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "beam.json");

        File.WriteAllText(model, $$"""
            {
              "schemaVersion": "0.36", "name": "beam", {{ions}},
              "source": { "position": { "value": [0, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                          "accelerationPotential": { "value": 10, "unit": "V" } },
              "fields": [ { "type": "fieldFree" } ],
              "detector": { "planePoint": { "value": [40, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
              "transport": { "mode": "trajectory", "relativeTolerance": 1e-9, "maximumFlightTime": { "value": 500, "unit": "us" } }
            }
            """);

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));

        Assert.Equal(flights, (await session.ViewportAsync()).Trajectories.Count);

        var line = session.Actions[^1].Command;
        output.WriteLine(line);

        Assert.Equal(0, Einzel.Cli.Program.Main([.. Words(line["einzel ".Length..])]));
    }

    /// <summary>A film saved from the window is the one its journaled line makes, no wider than it need be, and of the whole flight.</summary>
    [Fact]
    public async Task TheJournaledLineMakesTheSameFilm()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-example", "free-flight"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var camera = new ViewportCamera(await session.ViewportAsync(), ViewportPicture.Views["iso"]);
        var picture = new PictureOnScreen(camera.Still(4.0), 4 * ShellSession.WidestFilm, ShellSession.WidestFilm, new HashSet<string>(), null, SeeThrough: false, IonsAtUs: 3.3, ColoredBy: FlightColoring.Fate);
        var saved = Path.Combine(_root, "figures", "saved.gif");

        Assert.Equal(saved, await session.SaveFilmAsync(picture, 4.0, saved));

        var line = session.Actions[^1].Command;
        output.WriteLine(line);

        Assert.StartsWith("einzel render film ", line, StringComparison.Ordinal);
        Assert.Contains("--width-px 960 --height-px 240 ", line, StringComparison.Ordinal);
        Assert.Contains("--speed 4 ", line, StringComparison.Ordinal);
        Assert.Contains("--color-ions fate ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("--ions-at-us", line, StringComparison.Ordinal);

        var again = Path.Combine(_root, "figures", "again.gif");
        Assert.Equal(0, Einzel.Cli.Program.Main([.. Words(line["einzel ".Length..]).Select(w => w == saved ? again : w)]));
        Assert.Equal(File.ReadAllBytes(saved), File.ReadAllBytes(again));
    }

    /// <summary>
    /// A cut opened from one side and then looked at from the other is saved with its lines on the
    /// face the window draws them on, which is not the face a still would choose from there.
    /// </summary>
    [Fact]
    public async Task ACutTurnedPastKeepsTheWindowsFace()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));

        var session = new ShellSession(model, new JournalAuthor("tester", AuthorKind.Human));
        var scene = await session.ViewportAsync();

        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);
        var bar = new CutControl();
        bar.Open(true);
        bar.Show(bar.Making(scene, camera.Matrix(1.5))(), bar.Asked);

        // Half round, past the plane, and the window draws the cut again as it does after a turn.
        camera.Orbit(180.0, 0.0, (48.0, 0.0, 0.0));
        bar.Show(bar.Making(scene, camera.Matrix(1.5))(), bar.Asked);

        var window = bar.Cut!;
        var still = window.Facing(camera.Matrix(1.5));

        // The precondition: left to itself a still from here would put the lines on the other face.
        Assert.NotEqual(window.LinesOnPositive, still.LinesOnPositive);

        var picture = new PictureOnScreen(camera.Still(1.5), 240, 160, new HashSet<string>(StringComparer.Ordinal), window, SeeThrough: false, ThroughMetal: true,
            Measured: new MeasuredLine(new MeasuredPoint((1.0 / 3.0, 2.0, 0.0), null, 2), new MeasuredPoint((40.0, -5.0 / 7.0, 0.0), null, 2)).Span(), Selected: new SelectedIon(1, null, 10.0 / 3.0));
        var saved = Path.Combine(_root, "figures", "turned.png");
        await session.SavePictureAsync(picture, saved);

        var line = session.Actions[^1].Command;
        output.WriteLine(line);

        var face = window.LinesOnPositive ? "positive" : "negative";
        Assert.Contains("--cut-lines " + face, line, StringComparison.Ordinal);
        Assert.Contains("--through-metal", line, StringComparison.Ordinal);
        Assert.Contains(" --measure-mm 0.333333333,2,0:40,-0.714285714,0:2 --select-ion 1 --select-at-us 3.33333", line, StringComparison.Ordinal);

        // The file saved is the one its line draws.
        var again = Path.Combine(_root, "figures", "turned-again.png");
        Assert.Equal(0, Einzel.Cli.Program.Main([.. Words(line["einzel ".Length..]).Select(w => w == saved ? again : w)]));
        Assert.Equal(File.ReadAllBytes(saved), File.ReadAllBytes(again));

        var drawn = StillCommand.Execute(
            model,
            PlotCommand.ProjectOf(model),
            width: 240,
            height: 160,
            dryRun: true,
            cut: window.Plane,
            cutOffsetMm: window.OffsetMm,
            camera: picture.Camera,
            cutKeepsPositive: window.KeepsPositive,
            cutLinesPositive: window.LinesOnPositive);

        Assert.Equal(face, drawn.CutLines);
        Assert.Equal(window.KeepsPositive ? "positive" : "negative", drawn.CutKeeps);
    }

    /// <summary>A saved picture of a watched frame says it is not that frame.</summary>
    [Fact]
    public void ASavedPictureOfAWatchedFrameSaysSo()
    {
        Assert.Equal("saved a.png", ShellSession.SavedPictureSaid("a.png", watchedFrame: false));
        Assert.Contains("not the watched frame", ShellSession.SavedPictureSaid("a.png", watchedFrame: true), StringComparison.Ordinal);
    }

    /// <summary>A key entry says what the mark means and how many flights it is on.</summary>
    [Fact]
    public void AKeyEntryReadsAsAWordAndACount()
    {
        var row = new StopKeyRow(new ViewportPicture.StopKeyEntry("arrived", 0.1, 0.52, 0.22, 12));

        Assert.Equal("arrived 12", row.Text);
        Assert.Equal(Avalonia.Media.Color.FromRgb(26, 133, 56), ((Avalonia.Media.SolidColorBrush)row.Swatch).Color);
    }

    private static List<string> Words(string line)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        var any = false;

        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (c == ' ' && !quoted)
            {
                if (any || current.Length > 0)
                {
                    words.Add(current.ToString());
                }

                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
            }
        }

        if (any || current.Length > 0)
        {
            words.Add(current.ToString());
        }

        return words;
    }
}
