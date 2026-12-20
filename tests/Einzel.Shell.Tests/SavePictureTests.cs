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
        bar.Show(bar.Making(scene, camera.Matrix(1.5))(), bar.Asked);
        bar.TurnRound();
        bar.Show(bar.Making(scene, camera.Matrix(1.5))(), bar.Asked);

        var picture = new PictureOnScreen(
            camera.Still(1.5), 240, 160, new HashSet<string>(StringComparer.Ordinal) { "entrance" }, bar.Cut, SeeThrough: true);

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

        var again = Path.Combine(_root, "figures", "again.png");
        var words = Words(line["einzel ".Length..]).Select(w => w == saved ? again : w).ToArray();

        Assert.Equal(0, Einzel.Cli.Program.Main(words));
        Assert.Equal(File.ReadAllBytes(saved), File.ReadAllBytes(again));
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
