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
    /// A search fills in the curve, marks the best on it and offers it to the model; the line journaled makes the same
    /// search, and what it stored is shown again with its best value.
    /// </summary>
    [Fact]
    public async Task TheBestValueIsFoundAndOffered()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session, "400", "600");

        // A focus is neither better long nor better short: what it has is a value somebody wants.
        Assert.Equal(SearchGoal.Nearest, scan.Goal);
        Assert.Null(scan.SearchRequest());
        Assert.Contains("axis crossing should come near to is a number of mm", scan.Status, StringComparison.Ordinal);

        scan.Target = "129.115873";

        var seen = new List<string>();
        scan.Changed += (_, _) => seen.Add($"{scan.Status} | {scan.Best}");

        Assert.True(await scan.SearchAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);

        // 500 V is where it is, by the tutorial's own run of the lens.
        Assert.Contains(seen, s => s.Contains("of 60 tries at most, about", StringComparison.Ordinal) && s.EndsWith("| ", StringComparison.Ordinal));
        Assert.Equal("centerPotential", scan.Best!.Parameter);
        Assert.Equal(500.0, scan.Best.Value, 0.2);
        Assert.Equal(scan.Best.Value.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + " V", scan.Best.Text);
        Assert.StartsWith("best: centerPotential 5", scan.Status.Replace("499", "5", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(129.115873, scan.Plot!.Reference!.Value);
        Assert.Equal(scan.Plot.Series[0].X.Order(), scan.Plot.Series[0].X);

        var line = session.Actions[^1].Command;
        output.WriteLine(line);
        Assert.StartsWith("einzel optimize ", line, StringComparison.Ordinal);
        Assert.Contains(" --target 129.115873", line, StringComparison.Ordinal);

        var stored = Assert.Single(session.StoredScans());
        var before = File.ReadAllText(stored);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. System.Text.RegularExpressions.Regex.Matches(line["einzel ".Length..], "'[^']*'|\\S+").Select(m => m.Value.Trim('\''))]));
        Assert.Equal(before, File.ReadAllText(stored));

        var again = new ScanViewModel(session);
        again.Refresh();
        again.Show(Assert.Single(again.Stored));
        Assert.Equal(scan.Best, again.Best);

        // Asked for a focus nearer than any of the range gives, it says so and where to look.
        scan.Target = "20";
        Assert.True(await scan.SearchAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);
        Assert.Contains(WarningWords.Of("optimizer.target-not-reached")!.Text, scan.Status, StringComparison.Ordinal);
        Assert.Contains(WarningWords.Of("optimizer.optimum-at-bound")!.Text, scan.Status, StringComparison.Ordinal);
        Assert.Equal(600.0, scan.Best!.Value, 1e-3);

        // Put in the model, it is an edit like one typed.
        var tree = new ModelTreeViewModel(session);
        Assert.True(tree.Set(scan.Best.Parameter, scan.Best.Value));
        Assert.Equal(scan.Best.Value, tree.Parameters.Single(p => p.Name == "centerPotential").Shown is { } shown ? double.Parse(shown, System.Globalization.CultureInfo.InvariantCulture) : 0.0);
    }

    /// <summary>
    /// A study in another unit than the model's offers its best value in the model's, and one that found every value alike
    /// offers none.
    /// </summary>
    [Fact]
    public void ABestValueIsOfferedInTheModelsUnit()
    {
        var session = Open("--from-template", "einzel-lens");
        var study = Path.Combine(_root, "studies", "by-hand.json");

        void Run(string figure, string goal, double from, double to) => File.WriteAllText(study, $$"""
            { "schemaVersion": "0.1", "model": "../models/einzel-lens.json", "figureOfMerit": "{{figure}}", {{goal}} "look": 5, "maximumEvaluations": 30, "ions": 3,
              "variables": [ { "parameter": "centerPotential", "minimum": {{from}}, "maximum": {{to}}, "unit": "kV" } ] }
            """);

        Run("axisCrossing", "\"target\": 129.115873,", 0.42, 0.6);
        Assert.Equal(0, Einzel.Cli.Program.Main(["optimize", study]));

        var scan = new ScanViewModel(session);
        scan.Refresh();
        scan.Show(Assert.Single(scan.Stored));

        Assert.StartsWith("best: centerPotential 0.", scan.Status, StringComparison.Ordinal);
        Assert.Equal(500.0, scan.Best!.Value, 1.0);
        Assert.EndsWith(" V", scan.Best.Text, StringComparison.Ordinal);

        Run("transmission", string.Empty, 0.1, 0.2);
        Assert.Equal(0, Einzel.Cli.Program.Main(["optimize", study]));
        scan.Refresh();
        scan.Show(Assert.Single(scan.Stored));
        output.WriteLine(scan.Status);

        Assert.StartsWith("no best centerPotential: transmission is 1 at every value tried", scan.Status, StringComparison.Ordinal);
        Assert.Contains(WarningWords.Of("optimizer.no-difference")!.Text, scan.Status, StringComparison.Ordinal);
        Assert.Null(scan.Best);
    }

    /// <summary>Another figure offers its own goal, a scan has no best value, and a stopped search stores nothing.</summary>
    [Fact]
    public async Task AGoalGoesWithItsFigure()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);

        scan.Figure = scan.Figures.Single(f => f.Name == "resolvingPower");
        Assert.Equal((SearchGoal.Largest, "maximize"), (scan.Goal, scan.SearchRequest()!.Sense));
        scan.Figure = scan.Figures.Single(f => f.Name == "arrivalSpread");
        Assert.Equal((SearchGoal.Smallest, "minimize"), (scan.Goal, scan.SearchRequest()!.Sense));

        // What a person chose stays through a refresh, which sets the same figure again.
        scan.Goal = SearchGoal.Largest;
        scan.Refresh();
        Assert.Equal(SearchGoal.Largest, scan.Goal);
        Assert.Equal(3, ScanViewModel.Goals.Count);

        scan.Figure = scan.Figures.Single(f => f.Name == "axisCrossing");
        scan.Target = "100";

        using var stop = new CancellationTokenSource();
        scan.Changed += (_, _) => stop.Cancel();

        Assert.False(await scan.SearchAsync(OneAtATime(), stop.Token));
        Assert.True(scan.Stopped);
        Assert.Null(scan.Best);
        Assert.Empty(session.StoredScans());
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

    /// <summary>
    /// Only another parameter, or the model's own list, puts anything in the boxes: a scan
    /// running, finishing or brought back leaves what has been typed alone.
    /// </summary>
    [Fact]
    public async Task ACurveLeavesTheBoxesAlone()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"));
        var offered = 0;
        var changed = 0;
        scan.Offered += (_, _) => offered++;
        scan.Changed += (_, _) => changed++;

        Assert.True(await scan.RunAsync(OneAtATime()));
        scan.Show(scan.Stored[0]);
        Assert.True(changed > 2);
        Assert.Equal(0, offered);

        // What was typed for the points and chosen to read stays through another parameter.
        (scan.Points, scan.Logarithmic) = ("41", true);
        scan.Choose(scan.Parameters.Single(p => p.Name == "beamEnergy"));

        Assert.Equal(1, offered);
        Assert.Equal(("500", "1500", "41", true, "axisCrossing"), (scan.From, scan.To, scan.Points, scan.Logarithmic, scan.Figure!.Name));
    }

    /// <summary>A scan stopped before a point is done does not pass the last curve off as its own.</summary>
    [Fact]
    public async Task AStopBeforeAnyPointShowsNoCurve()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"));
        Assert.True(await scan.RunAsync(OneAtATime()));
        Assert.NotNull(scan.Plot);

        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();

        Assert.False(await scan.RunAsync(OneAtATime(), stopping.Token));
        output.WriteLine(scan.Status);

        Assert.True(scan.Stopped);
        Assert.Null(scan.Plot);
        Assert.Empty(scan.Rows);
        Assert.StartsWith("stopped before a point had finished", scan.Status, StringComparison.Ordinal);

        // The finished one is still stored, and comes back.
        scan.Show(Assert.Single(scan.Stored));
        Assert.Equal(3, scan.Rows.Count);
    }

    /// <summary>Tens of thousands of points with no value are listed, each with why, in no time to notice.</summary>
    [Fact]
    public void ManyPointsWithNoValueAreListedQuickly()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);
        var outcome = StudyCommand.Scan(session.Journal.ModelPath, new ScanRequest("centerPotential", 400, 600, "axisCrossing", 3), PlotCommand.ProjectOf(session.Journal.ModelPath));
        scan.Refresh();

        var many = outcome with
        {
            Artifacts = [],
            Points = [.. Enumerable.Range(0, 50_000).Select(i => new ScanRow(i, null, $"lost {i}"))],
        };
        File.WriteAllText(scan.Stored[0].Path, CommandJson.Write(many));

        scan.Show(scan.Stored[0]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        scan.Show(scan.Stored[0]);
        output.WriteLine($"{scan.Rows.Count} rows in {clock.ElapsedMilliseconds} ms");

        Assert.Equal(50_000, scan.Rows.Count);
        Assert.EndsWith("lost 49999", scan.Rows[^1], StringComparison.Ordinal);

        // Searched for one by one these take over a billion comparisons, several seconds.
        Assert.True(clock.ElapsedMilliseconds < 2500, $"{clock.ElapsedMilliseconds} ms");
    }

    /// <summary>What is not a number, or not a scan, is said by name and runs nothing.</summary>
    [Theory]
    [InlineData("4,00", "600", "3", "start of the range")]
    [InlineData("400", "", "3", "end of the range")]
    [InlineData("400", "600", "1", "two points or more")]
    [InlineData("400", "600", "3.5", "two points or more")]
    [InlineData("NaN", "600", "3", "start of the range")]
    [InlineData("400", "600", "100001", "100000 points at most")]
    public async Task WhatIsTypedWrongIsSaidAndRunsNothing(string from, string to, string points, string said)
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session, from, to, points);
        var actions = session.Actions.Count;

        // Asked first: a scan of a hundred thousand points let through is an hour of them.
        Assert.Null(scan.Request());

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
