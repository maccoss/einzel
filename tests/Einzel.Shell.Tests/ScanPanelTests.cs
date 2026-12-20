using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>The scan panel and the plots of a stored run, without a window.</summary>
public sealed class ScanPanelTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-scan-panel", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ShellSession Open(string flag, string name)
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", name + ".json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, flag, name]));

        return new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
    }

    // What the window's dispatcher does: one thing at a time, in order.
    private static Action<Action> OneAtATime()
    {
        var gate = new Lock();

        return change =>
        {
            lock (gate)
            {
                change();
            }
        };
    }

    private static ScanViewModel Focus(ShellSession session, string from = "400", string to = "600", string points = "3")
    {
        var scan = new ScanViewModel(session);
        scan.Refresh();
        scan.Choose(scan.Parameters.Single(p => p.Name == "centerPotential"));
        scan.Figure = scan.Figures.Single(f => f.Name == "axisCrossing");
        (scan.From, scan.To, scan.Points) = (from, to, points);

        return scan;
    }

    /// <summary>
    /// The curve fills in, ends as the stored scan, and the line journaled for it makes the same
    /// scan when it is typed.
    /// </summary>
    [Fact]
    public async Task AScanFillsInAndItsCommandMakesItAgain()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);
        var seen = new List<string>();

        scan.Changed += (_, _) => seen.Add($"{scan.Status} | {scan.Plot?.Series[0].X.Count}");

        Assert.True(await scan.RunAsync(OneAtATime()), scan.Status);
        seen.ForEach(output.WriteLine);

        Assert.Contains(seen, s => s.StartsWith("1 of 3 points, about", StringComparison.Ordinal) && s.EndsWith("| 1", StringComparison.Ordinal));
        Assert.Equal(129.115873, scan.Plot!.Series[0].Y[1]!.Value, 2e-5);
        Assert.Equal(3, scan.Rows.Count);

        var stored = Assert.Single(scan.Stored);
        Assert.Equal(stored.Path, scan.Plot.SourcePath);

        var line = session.Actions[^1].Command;
        output.WriteLine(line);

        var before = scan.Plot.Series[0].Y;
        File.Delete(stored.Path);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. line.Split(' ').Skip(1)]));
        Assert.Equal(before, PlotCommand.Read(stored.Path).Series[0].Y);
    }

    /// <summary>A report the window gets round to after the scan has ended changes nothing.</summary>
    [Fact]
    public async Task AReportThatComesLateChangesNothing()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"));
        var late = new System.Collections.Concurrent.ConcurrentQueue<Action>();

        Assert.True(await scan.RunAsync(late.Enqueue));
        var (plot, status) = (scan.Plot, scan.Status);

        // One waits at a time, however many points finish while the window is busy.
        Assert.Single(late);

        foreach (var change in late)
        {
            change();
        }

        Assert.Same(plot, scan.Plot);
        Assert.Equal(status, scan.Status);
    }

    /// <summary>What is not a number, or not a scan, is said by name and runs nothing.</summary>
    [Theory]
    [InlineData("4,00", "600", "3", "start of the range")]
    [InlineData("400", "", "3", "end of the range")]
    [InlineData("400", "600", "1", "two points or more")]
    [InlineData("400", "600", "3.5", "two points or more")]
    [InlineData("NaN", "600", "3", "start of the range")]
    public async Task WhatIsTypedWrongIsSaidAndRunsNothing(string from, string to, string points, string said)
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session, from, to, points);
        var actions = session.Actions.Count;

        Assert.False(await scan.RunAsync(OneAtATime()));
        Assert.Contains(said, scan.Status, StringComparison.Ordinal);
        Assert.Equal(actions, session.Actions.Count);
    }

    /// <summary>A refusal from the scan itself is a status line.</summary>
    [Fact]
    public async Task ARefusedScanIsAStatusLine()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"), "500", "500");

        Assert.False(await scan.RunAsync(OneAtATime()));
        output.WriteLine(scan.Status);
        Assert.Null(scan.Plot);
        Assert.Empty(scan.Stored);
    }

    /// <summary>A stopped scan keeps the points it had, stores nothing and says both.</summary>
    [Fact]
    public async Task AStoppedScanKeepsItsPointsAndStoresNothing()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"), points: "400");
        using var stopping = new CancellationTokenSource();

        scan.Changed += (_, _) =>
        {
            if (scan.Rows.Count > 0)
            {
                stopping.Cancel();
            }
        };

        Assert.False(await scan.RunAsync(OneAtATime(), stopping.Token));
        output.WriteLine($"{scan.Rows.Count} points: {scan.Status}");

        Assert.True(scan.Stopped);
        Assert.InRange(scan.Rows.Count, 1, 399);
        Assert.StartsWith("stopped - what it had drawn is kept", scan.Status, StringComparison.Ordinal);
        Assert.Empty(scan.Stored);
    }

    /// <summary>An edit keeps what was chosen and typed, and dates the curve on show.</summary>
    [Fact]
    public async Task AnEditKeepsTheChoicesAndDatesTheCurve()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);
        await scan.RunAsync(OneAtATime());

        Assert.True(new ModelTreeViewModel(session).Set("boreRadius", 5.5));
        scan.Refresh();

        Assert.Equal(("centerPotential", "axisCrossing", "400", "600", "3"), (scan.Parameter!.Name, scan.Figure!.Name, scan.From, scan.To, scan.Points));
        Assert.Contains("edited since", scan.Status, StringComparison.Ordinal);
        Assert.Contains(scan.Plot!.Warnings, w => w.Code == PlotCommand.ModelChangedCode);
    }

    /// <summary>
    /// A model opens on the plots of its last run; a run with none has none, and the plot is
    /// saved by the command that is journaled.
    /// </summary>
    [Fact]
    public async Task TheStoredRunsPlotsAreThereAndCanBeSaved()
    {
        var session = Open("--from-example", "slit-transmission");
        var plots = new RunPlotViewModel(session);

        Assert.False(plots.Refresh());
        Assert.Empty(plots.Kinds);

        Assert.True(await new ResultsViewModel(session).RefreshAsync(preview: false));
        Assert.True(plots.Refresh());
        Assert.Equal([PlotCommand.Arrivals, PlotCommand.Landing], plots.Kinds);
        Assert.Equal(PlotCommand.Arrivals, plots.Plot!.Of);

        // The kind on show is kept when it is read again.
        Assert.True(plots.Refresh(PlotCommand.Landing));
        Assert.True(plots.Refresh());
        Assert.Equal(PlotCommand.Landing, plots.Plot.Of);

        var saved = Path.Combine(_root, "landing.svg");
        session.SavePlot(plots.Plot, saved);
        var figure = File.ReadAllText(saved);
        File.Delete(saved);

        var line = session.Actions[^1].Command;
        output.WriteLine(line);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. line.Split(' ').Skip(1)]));
        Assert.Equal(figure, File.ReadAllText(saved));
    }
}
