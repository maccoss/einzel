using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What the window makes of the figures worked out on a finer mesh.</summary>
public sealed class CheckMeshTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-check-mesh", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ShellSession Lens(string example = "einzel-lens")
    {
        var path = Path.Combine(_root, "models", example + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-example", example]));

        return new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
    }

    private static List<FigureRow> Figures(ResultsViewModel results) => [.. results.Rows.OfType<FigureRow>()];

    /// <summary>Beside each figure of a run is what it is on the finer mesh, and the journal has the command.</summary>
    [Fact]
    public async Task EachFigureSaysHowFarItMoves()
    {
        var session = Lens();
        var results = new ResultsViewModel(session);
        Assert.True(await results.RefreshAsync(preview: false));
        Assert.All(Figures(results), row => Assert.False(row.StaysWithin || row.MovesBeyond));

        var said = await results.CheckMeshAsync();

        Assert.StartsWith("einzel mesh ", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.StartsWith("At half the cell size (", said, StringComparison.Ordinal);

        var found = MeshCommand.Execute(session.Journal.ModelPath).Figures;
        Assert.Equal(found.Select(f => f.Name).Order(), Figures(results).Select(r => r.Name).Order());

        foreach (var row in Figures(results))
        {
            var figure = found.Single(f => f.Name == row.Name);
            Assert.Equal((figure.Beyond, !figure.Beyond), (row.MovesBeyond, row.StaysWithin));
            Assert.Contains("at half the cell size", row.FinerMesh, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(MeshCommand.Move(figure), row.FinerMesh, StringComparison.Ordinal);
        }

        // What the run said beside its figures is not said again above them.
        Assert.All(results.Warnings.Where(w => !w.ForTheRecord), w => Assert.DoesNotContain(w.Says, said, StringComparison.Ordinal));

        // Of the model as it was, and gone with the figures it was beside.
        Assert.True(await results.RefreshAsync(preview: false));
        Assert.All(Figures(results), row => Assert.Empty(row.FinerMesh));
    }

    /// <summary>It is not written beside a preview's figure, nor beside those of the model before an edit, and is said all the same.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FiguresOfSomethingElseAreLeftAlone(bool preview)
    {
        var session = Lens();
        var results = new ResultsViewModel(session);
        Assert.True(await results.RefreshAsync(preview));

        if (!preview)
        {
            File.WriteAllText(session.Journal.ModelPath, OutlineCommand.With(session.Journal.ModelPath, "ion/massToCharge", "600"));
        }

        Assert.StartsWith("At half the cell size (", await results.CheckMeshAsync(), StringComparison.Ordinal);
        Assert.All(Figures(results), row => Assert.Empty(row.FinerMesh));
    }

    /// <summary>With no run on show, what qualifies the figures is said with the answer; and with nothing to check, why.</summary>
    [Fact]
    public async Task WithNothingOnShowWhatQualifiesItIsSaid()
    {
        var session = Lens();
        File.WriteAllText(session.Journal.ModelPath, File.ReadAllText(session.Journal.ModelPath).Replace(
            "\"mode\": \"trajectory\",",
            "\"mode\": \"trajectory\", \"gas\": { \"model\": \"hardSphere\", \"pressure\": { \"value\": 1e-4, \"unit\": \"mbar\" }, \"mass\": { \"value\": 28, \"unit\": \"Da\" }, \"crossSection\": { \"value\": 200, \"unit\": \"\u00c5^2\" } },",
            StringComparison.Ordinal));

        Assert.Contains("met other molecules", await new ResultsViewModel(session).CheckMeshAsync(), StringComparison.Ordinal);
        Assert.Contains("no mesh to check", await new ResultsViewModel(Lens("single-stage-reflectron")).CheckMeshAsync(), StringComparison.Ordinal);
    }

    /// <summary>A check that was stopped says so, and writes nothing beside the figures.</summary>
    [Fact]
    public async Task AStoppedCheckLeavesTheFigures()
    {
        var results = new ResultsViewModel(Lens());
        Assert.True(await results.RefreshAsync(preview: false));

        using var stop = new CancellationTokenSource();
        Assert.Equal("Stopped before both meshes were done.", await results.CheckMeshAsync(_ => stop.Cancel(), stop.Token));
        Assert.True(results.MeshCheckStopped);
        Assert.All(Figures(results), row => Assert.Empty(row.FinerMesh));

        await results.CheckMeshAsync();
        Assert.False(results.MeshCheckStopped);
        Assert.All(Figures(results), row => Assert.NotEmpty(row.FinerMesh));
    }
}
