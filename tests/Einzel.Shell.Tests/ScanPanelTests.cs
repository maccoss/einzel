using System.Globalization;

using Einzel.Commands;
using Einzel.Io;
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
    /// The mass, the gas and the start can be varied beside the parameters, called what the settings call them, and the
    /// best value found goes into the model where that setting is.
    /// </summary>
    [Fact]
    public async Task TheIonIsVariedFromThePanel()
    {
        var session = Open("--from-example", "free-flight");
        var scan = new ScanViewModel(session);
        scan.Refresh();

        var mass = scan.Parameters.Single(p => p.Name == "ion/massToCharge");
        Assert.Equal("m/z", Words.Of(mass.Name));

        // After what the author of the model declared, so what is offered first is as it was.
        Assert.DoesNotContain('/', scan.Parameters.TakeWhile(p => p != mass).FirstOrDefault()?.Name ?? string.Empty);

        scan.Choose(mass);
        Assert.Equal((0.5 * mass.Value, 1.5 * mass.Value), (double.Parse(scan.From, CultureInfo.InvariantCulture), double.Parse(scan.To, CultureInfo.InvariantCulture)));

        scan.Figure = scan.Figures.Single(f => f.Name == "flightTime");
        scan.Points = "3";
        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);

        Assert.Equal(("m/z", mass.Unit), (scan.Plot!.X.Label, scan.Plot.X.Unit));
        Assert.Equal(3, scan.Rows.Count);
        Assert.Contains("--parameter ion/massToCharge", session.Actions[^1].Command, StringComparison.Ordinal);

        // The heaviest is the slowest, and its time is asked for back.
        scan.Kind = StudyKind.Best;
        scan.Goal = SearchGoal.Nearest;
        scan.Target = scan.Plot.Series[0].Y[2]!.Value.ToString("R", CultureInfo.InvariantCulture);
        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        Assert.StartsWith("best: m/z ", scan.Status, StringComparison.Ordinal);

        var tree = new ModelTreeViewModel(session);
        Assert.True(tree.Use(scan.Best), tree.Status);
        Assert.Equal(1.5 * mass.Value, ModelJson.Parse(File.ReadAllText(session.Journal.ModelPath)).Ion!.MassToCharge!.Value, 1.0);
    }

    /// <summary>
    /// A second setting makes a scan a map: it fills in pair by pair, every pair is a line, the line journaled makes the
    /// same one, and it is shown again from what was stored.
    /// </summary>
    [Fact]
    public async Task ASecondSettingMakesAMap()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);

        Assert.True(scan.CanAddAlso);
        Assert.True(scan.AddAlso());
        Assert.False(scan.CanAddAlso);

        var second = scan.Also[0];
        second.Parameter = second.Offered.Single(p => p.Name == "launchRadius");
        (second.From, second.To) = ("1", "x");
        Assert.Null(scan.Request());
        Assert.Contains("is two numbers of mm", scan.Status, StringComparison.Ordinal);

        second.To = "2";
        scan.Points = "317";
        Assert.Null(scan.Request());
        Assert.Contains("ask for 316 or fewer", scan.Status, StringComparison.Ordinal);

        scan.Points = "3";
        var seen = new List<(int Read, string Status)>();
        scan.Changed += (_, _) => seen.Add((scan.Rows.Count, scan.Status));
        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);

        Assert.Contains(seen, s => s.Status.Contains(" of 9 points", StringComparison.Ordinal));
        Assert.StartsWith("9 of 9 pairs gave a value", scan.Status, StringComparison.Ordinal);
        Assert.Equal([1.0, 1.5, 2.0], scan.Plot!.Map!.Y);
        Assert.Equal(9, scan.Rows.Count);
        Assert.Empty(scan.Best);

        // The lens's own ray at 500 V crosses where the tutorial's does.
        Assert.Equal(129.115873, scan.Plot.Map.Values[1]!.Value, 2e-5);

        var line = session.Actions[^1].Command;
        Assert.Contains(" --also launchRadius=1:2", line, StringComparison.Ordinal);
        var stored = Assert.Single(session.StoredScans());
        var before = File.ReadAllText(stored);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. System.Text.RegularExpressions.Regex.Matches(line["einzel ".Length..], "'[^']*'|\\S+").Select(m => m.Value.Trim('\''))]));
        Assert.Equal(before, File.ReadAllText(stored));

        // Two more settings are a search's, and a scan says so.
        scan.Kind = StudyKind.Best;
        Assert.True(scan.AddAlso());
        scan.Kind = StudyKind.Scan;
        Assert.Null(scan.Request());
        Assert.Contains("two settings at most", scan.Status, StringComparison.Ordinal);

        scan.Also.Clear();
        Assert.Null(scan.Request()!.Also);
        var again = new ScanViewModel(session);
        again.Refresh();
        again.Show(again.Stored[0]);
        Assert.Equal(9, again.Rows.Count);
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
        scan.Changed += (_, _) => seen.Add($"{scan.Status} | {string.Join(',', scan.Best)}");

        Assert.True(await scan.SearchAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);

        // 500 V is where it is, by the tutorial's own run of the lens.
        Assert.Contains(seen, s => s.Contains("of 60 tries at most, about", StringComparison.Ordinal) && s.EndsWith("| ", StringComparison.Ordinal));
        Assert.Equal("centerPotential", scan.Best[0].Parameter);
        Assert.Equal(500.0, scan.Best[0].Value, 0.2);
        Assert.Equal(scan.Best[0].Value.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + " V", scan.Best[0].Text);
        Assert.StartsWith("best: center potential 5", scan.Status.Replace("499", "5", StringComparison.Ordinal), StringComparison.Ordinal);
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
        Assert.Equal(600.0, scan.Best[0].Value, 1e-3);

        // Put in the model, it is an edit like one typed.
        var tree = new ModelTreeViewModel(session);
        Assert.True(tree.Use(scan.Best));
        Assert.Equal(scan.Best[0].Value, tree.Parameters.Single(p => p.Name == "centerPotential").Shown is { } shown ? double.Parse(shown, System.Globalization.CultureInfo.InvariantCulture) : 0.0);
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

        Assert.StartsWith("best: center potential 0.", scan.Status, StringComparison.Ordinal);
        Assert.Equal(500.0, scan.Best[0].Value, 1.0);
        Assert.EndsWith(" V", scan.Best[0].Text, StringComparison.Ordinal);

        Run("transmission", string.Empty, 0.1, 0.2);
        Assert.Equal(0, Einzel.Cli.Program.Main(["optimize", study]));
        scan.Refresh();
        scan.Show(Assert.Single(scan.Stored));
        output.WriteLine(scan.Status);

        Assert.StartsWith("no best center potential: transmission is 1 at every value tried", scan.Status, StringComparison.Ordinal);
        Assert.Contains(WarningWords.Of("optimizer.no-difference")!.Text, scan.Status, StringComparison.Ordinal);
        Assert.Empty(scan.Best);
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
        Assert.Empty(scan.Best);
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

    // The words of a journaled line as a command line, quotes and all.
    private static int Again(string line) => Einzel.Cli.Program.Main(
        [.. System.Text.RegularExpressions.Regex.Matches(line["einzel ".Length..], "'[^']*'|\"[^\"]*\"|\\S+").Select(m => m.Value.Trim('\'', '"'))]);

    /// <summary>
    /// Two settings searched together are found, drawn try by try and used as one edit; the line journaled finds them
    /// again, and a setting varied twice is said before anything is run.
    /// </summary>
    [Fact]
    public async Task SeveralSettingsAreSearchedTogether()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session, "400", "600");
        (scan.Kind, scan.Target) = (StudyKind.Best, "150");

        Assert.True(scan.AddAlso());
        var row = Assert.Single(scan.Also);
        Assert.NotEqual("centerPotential", row.Parameter!.Name);

        row.Parameter = scan.Parameters.Single(p => p.Name == "centerPotential");
        Assert.False(scan.Described());
        Assert.Contains("center potential is to be varied twice", scan.Status, StringComparison.Ordinal);

        row.Parameter = scan.Parameters.Single(p => p.Name == "gap");
        Assert.Equal(("3", "9", "mm"), (row.From, row.To, row.Unit));
        row.To = "wide";
        Assert.False(scan.Described());
        Assert.Contains("the range of gap", scan.Status, StringComparison.Ordinal);
        (row.From, row.To) = ("4", "8");

        // An edit elsewhere leaves the row and what was typed in it.
        scan.Refresh();
        Assert.Equal(("gap", "4", "8"), (scan.Also[0].Parameter!.Name, scan.Also[0].From, scan.Also[0].To));

        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);

        Assert.Equal(["centerPotential", "gap"], scan.Best.Select(b => b.Parameter));
        Assert.StartsWith("best: center potential ", scan.Status, StringComparison.Ordinal);
        Assert.Equal(scan.Plot!.Series[0].X.Count, scan.Rows.Count);

        // The line only ever goes toward what was asked for.
        var far = scan.Plot.Series[1].Y.Select(y => Math.Abs(y!.Value - 150.0)).ToList();
        Assert.Equal(far.OrderDescending(), far);
        Assert.Equal(far.Min(), scan.Plot.Series[0].Y.Min(y => Math.Abs(y!.Value - 150.0)));

        var line = session.Actions[^1].Command;
        Assert.Contains(" --also gap=4:8", line, StringComparison.Ordinal);
        var stored = Assert.Single(session.StoredScans());
        var before = File.ReadAllText(stored);
        Assert.Equal(0, Again(line));
        Assert.Equal(before, File.ReadAllText(stored));

        // One edit, so one undo takes both back.
        var tree = new ModelTreeViewModel(session);
        var text = File.ReadAllText(session.Journal.ModelPath);
        Assert.True(tree.Use(scan.Best));
        Assert.All(scan.Best, b => Assert.Contains($"{b.Value:R}", File.ReadAllText(session.Journal.ModelPath), StringComparison.Ordinal));
        Assert.True(tree.Undo());
        Assert.Equal(text, File.ReadAllText(session.Journal.ModelPath));
    }

    /// <summary>Where a figure crosses a value is found from the boxes, and the line journaled finds it again.</summary>
    [Fact]
    public async Task AnEdgeIsFoundFromTheBoxes()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session, "300", "600");
        scan.Kind = StudyKind.Edge;

        Assert.False(scan.Described());
        Assert.Contains("the value for axis crossing to cross is a number of mm", scan.Status, StringComparison.Ordinal);

        scan.Threshold = "150";
        var seen = new List<string>();
        scan.Changed += (_, _) => seen.Add(scan.Status);

        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);

        Assert.Contains(seen, s => s.Contains("tries at most, about", StringComparison.Ordinal));
        Assert.StartsWith("edge: center potential 45", scan.Status, StringComparison.Ordinal);
        Assert.Equal(150.0, scan.Plot!.Reference!.Value);
        Assert.InRange(scan.Plot.Upright!.Value, 455.0, 460.0);

        // The edge is offered to the model, as a best value is.
        var found = Assert.Single(scan.Best);
        Assert.Equal(("centerPotential", Math.Round(scan.Plot.Upright.Value, 3)), (found.Parameter, Math.Round(found.Value, 3)));

        var line = session.Actions[^1].Command;
        Assert.StartsWith("einzel boundary ", line, StringComparison.Ordinal);
        var stored = Assert.Single(session.StoredScans());
        var before = File.ReadAllText(stored);
        Assert.Equal(0, Again(line));
        Assert.Equal(before, File.ReadAllText(stored));

        // A value it does not cross is said with what each end gave, in the units on the screen, and finds nothing to offer.
        scan.Threshold = "1000";
        Assert.False(await scan.DoAsync(OneAtATime()));
        Assert.Empty(scan.Best);
        Assert.DoesNotContain(scan.Plot?.Notes ?? [], n => n.Contains("interval", StringComparison.Ordinal));
        Assert.StartsWith("axis crossing does not cross", scan.Status, StringComparison.Ordinal);
        Assert.Contains("Use Scan a range (on the Scan tab)", scan.Status, StringComparison.Ordinal);
        output.WriteLine(scan.Status);
        Assert.Contains("does not cross 1000 mm", scan.Status, StringComparison.Ordinal);
        Assert.Contains("335.", scan.Status, StringComparison.Ordinal);
    }

    /// <summary>A value found for a setting outside the parameters goes into the model, and is called there what the list calls it.</summary>
    [Fact]
    public async Task AnEdgeOfASettingGoesInTheModel()
    {
        var session = Open("--from-template", "empty-flat-box");
        var scan = new ScanViewModel(session);
        scan.Refresh();
        scan.Kind = StudyKind.Edge;
        scan.Choose(scan.Parameters.Single(p => p.Name == "source/direction/y"));
        scan.Figure = scan.Figures.Single(f => f.Name == "landingY");
        (scan.From, scan.To, scan.Threshold) = ("0", "0.1", "0");

        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);

        var tree = new ModelTreeViewModel(session);
        Assert.True(tree.Use(scan.Best), tree.Status);
        Assert.StartsWith("set heading y to ", session.Actions[^1].Entry!.Description, StringComparison.Ordinal);

        var (model, _) = Einzel.Core.Model.ModelValidator.Validate(Einzel.Io.ModelJson.Parse(File.ReadAllText(session.Journal.ModelPath)));
        Assert.InRange(FiguresOfMerit.Evaluator("landingY")(model!)!.Value * 1e3, -0.02, 0.02);
    }

    /// <summary>The inside of an edge is the side a figure is good on, so that where it stops existing is the other.</summary>
    [Theory]
    [InlineData("transmission", "above")]
    [InlineData("flightTime", "above")]
    [InlineData("arrivalSpread", "below")]
    public void TheInsideIsTheGoodSide(string figure, string inside)
    {
        var scan = Focus(Open("--from-template", "einzel-lens"));
        scan.Figure = scan.Figures.Single(f => f.Name == figure);
        scan.Threshold = "0.5";

        Assert.Equal(inside, scan.EdgeRequest()!.Inside);
    }

    /// <summary>
    /// Only what has a tolerance is varied, the spread fills in, what each does alone is listed, and the line journaled
    /// builds the same instruments.
    /// </summary>
    [Fact]
    public async Task TolerancesAreCheckedFromTheBoxes()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);
        (scan.Kind, scan.Draws) = (StudyKind.Tolerances, "20");

        Assert.Equal(scan.Parameters.Select(p => p.Name), scan.Tolerances.Select(t => t.Parameter.Name));
        Assert.False(scan.Described());
        Assert.Contains("no parameter has a tolerance yet", scan.Status, StringComparison.Ordinal);

        ToleranceRow Row(string name) => scan.Tolerances.Single(t => t.Parameter.Name == name);

        Row("boreRadius").HalfWidth = "0,05";
        Assert.False(scan.Described());
        Assert.Contains("the tolerance of bore radius is a number of mm", scan.Status, StringComparison.Ordinal);

        Row("boreRadius").HalfWidth = "0.05";
        Row("centerPotential").HalfWidth = "5";
        Row("gap").HalfWidth = "0";
        scan.Refresh();
        Assert.Equal("0.05", Row("boreRadius").HalfWidth);
        Assert.Equal(["boreRadius", "centerPotential"], scan.ToleranceRequest()!.Tolerances.Select(t => t.Parameter).Order());

        scan.Draws = "1";
        Assert.False(scan.Described());
        scan.Draws = "20";

        var seen = new List<string>();
        scan.Changed += (_, _) => seen.Add(scan.Status);
        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        output.WriteLine(scan.Status);
        scan.Rows.ToList().ForEach(output.WriteLine);

        // Four more than were asked for: each tolerance alone, at both of its ends.
        Assert.Contains(seen, s => s.Contains("of 24 instruments", StringComparison.Ordinal));
        Assert.StartsWith("built exactly, axis crossing is 129.116 mm", scan.Status, StringComparison.Ordinal);
        Assert.Equal(20.0, scan.Plot!.Series[0].Y.Sum());
        Assert.Equal(2, scan.Rows.Count);
        Assert.StartsWith("center potential alone", scan.Rows[0], StringComparison.Ordinal);

        var line = session.Actions[^1].Command;
        Assert.Contains(" --tolerance centerPotential=5", line, StringComparison.Ordinal);
        var stored = Assert.Single(session.StoredScans());
        var before = File.ReadAllText(stored);
        Assert.Equal(0, Again(line));
        Assert.Equal(before, File.ReadAllText(stored));

        // The other spread is another set of instruments.
        scan.Normal = true;
        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        Assert.EndsWith(" --normal", session.Actions[^1].Command, StringComparison.Ordinal);

        // The quicker way is the same question of the same file, and the journal's command asks for it too.
        (scan.Normal, scan.StartFromSolved) = (false, true);
        Assert.True(await scan.DoAsync(OneAtATime()), scan.Status);
        Assert.EndsWith(" --start-from-solved", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.StartsWith("built exactly, axis crossing is 129.116 mm", scan.Status, StringComparison.Ordinal);
        Assert.Contains("\"startFromSolved\": true", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(stored)!, "..", "studies")))), StringComparison.Ordinal);
        Assert.NotEqual(before, File.ReadAllText(stored));
    }

    /// <summary>A sweep whose instruments all lose the ion ends in a sentence, and not in a fault of the window.</summary>
    [Fact]
    public async Task ASweepWithNothingToReadSaysSo()
    {
        var session = Open("--from-template", "einzel-lens");
        Assert.True(new ModelTreeViewModel(session).Set("launchRadius", 0.0));

        var scan = Focus(session);
        (scan.Kind, scan.Draws) = (StudyKind.Tolerances, "5");
        scan.Tolerances.Single(t => t.Parameter.Name == "centerPotential").HalfWidth = "5";

        // On the axis from the start, an ion never comes to cross it.
        Assert.False(await scan.DoAsync(OneAtATime()) && scan.Plot is not null);
        output.WriteLine(scan.Status);
        Assert.Null(scan.Plot);
        Assert.NotEmpty(scan.Status);
    }

    /// <summary>Until an instrument has given a value there is a count and no picture, and where none ever does it is said.</summary>
    [Fact]
    public async Task InstrumentsThatCannotBeBuiltAreCountedAndNotDrawn()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"));
        (scan.Kind, scan.Draws) = (StudyKind.Tolerances, "5");

        // Nearly every draw is past what the model allows the radius to be.
        scan.Tolerances.Single(t => t.Parameter.Name == "launchRadius").HalfWidth = "100000";

        var counted = 0;
        scan.Changed += (_, _) => counted += scan.Plot is null && scan.Status.Contains(" of 7 instruments", StringComparison.Ordinal) ? 1 : 0;

        await scan.DoAsync(OneAtATime());
        output.WriteLine(scan.Status);
        Assert.True(counted > 0);
        Assert.Null(scan.Plot);
        Assert.Contains("no draw gave a value", scan.Status, StringComparison.Ordinal);
    }

    /// <summary>A sweep that is stopped stores nothing.</summary>
    [Fact]
    public async Task AStoppedSweepStoresNothing()
    {
        var session = Open("--from-template", "einzel-lens");
        var scan = Focus(session);
        (scan.Kind, scan.Draws) = (StudyKind.Tolerances, "5000");
        scan.Tolerances.Single(t => t.Parameter.Name == "centerPotential").HalfWidth = "5";

        using var stop = new CancellationTokenSource();
        scan.Changed += (_, _) =>
        {
            if (scan.Plot is not null)
            {
                stop.Cancel();
            }
        };

        Assert.False(await scan.DoAsync(OneAtATime(), stop.Token));
        output.WriteLine(scan.Status);
        Assert.True(scan.Stopped);
        Assert.Empty(session.StoredScans());
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(_root, "studies")), f => f.Contains("tolerances", StringComparison.Ordinal));
    }

    /// <summary>A plot that takes long to draw is not drawn again until nine times as long has gone by, or drawing is all the window would do.</summary>
    [Fact]
    public async Task ASlowPlotIsNotDrawnForEveryPoint()
    {
        const int Drawing = 40;
        var scan = Focus(Open("--from-template", "einzel-lens"), points: "24");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var gate = new Lock();
        var waiting = new Queue<Action>();
        var drawn = new List<long>();

        // As a dispatcher does: what one thing posts comes after what that thing asked to have drawn.
        void Post(Action change)
        {
            lock (gate)
            {
                waiting.Enqueue(change);

                if (waiting.Count > 1)
                {
                    return;
                }

                while (waiting.TryPeek(out var next))
                {
                    var before = scan.Plot;
                    next();

                    if (scan.Plot != before)
                    {
                        drawn.Add(clock.ElapsedMilliseconds);
                        Thread.Sleep(Drawing);
                    }

                    waiting.Dequeue();
                }
            }
        }

        Assert.True(await scan.RunAsync(Post), scan.Status);

        Assert.NotEmpty(drawn);
        Assert.All(drawn.Zip(drawn.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 9 * Drawing, long.MaxValue));
    }

    /// <summary>The same setting read from the model again is the one the list has, and leaves what was typed beside it alone.</summary>
    [Fact]
    public void ARowTakesItsSettingFromTheListAsItIsNow()
    {
        var row = new AlsoVaried { Parameter = new ScanParameter("gap", "mm", 6.0, 3.0, 9.0, null) };
        (row.From, row.To) = ("4", "8");
        var now = new ScanParameter("gap", "mm", 6.0, 3.0, 9.0, null);

        row.Parameter = now;

        Assert.Same(now, row.Parameter);
        Assert.Equal(("4", "8"), (row.From, row.To));

        row.Parameter = null;
        Assert.Same(now, row.Parameter);
    }

    /// <summary>Scan opens on the setting it was asked of, with a range round its value, for whatever is being done that varies one.</summary>
    [Fact]
    public void ASettingIsScannedFromBesideItsBox()
    {
        var scan = Focus(Open("--from-template", "einzel-lens"));

        scan.Kind = StudyKind.Edge;
        Assert.True(scan.Vary("ion/massToCharge"));
        Assert.Equal(("ion/massToCharge", StudyKind.Edge), (scan.Parameter!.Name, scan.Kind));

        var (from, to) = (double.Parse(scan.From, CultureInfo.CurrentCulture), double.Parse(scan.To, CultureInfo.CurrentCulture));
        Assert.InRange(scan.Parameter.Value, from, to);

        // The range typed for a setting is not lost by asking for it again.
        scan.From = "80";
        Assert.True(scan.Vary("ion/massToCharge"));
        Assert.Equal("80", scan.From);

        // The tolerances are of every setting at once, so asking for one is asking for something else.
        scan.Kind = StudyKind.Tolerances;
        Assert.True(scan.Vary("centerPotential"));
        Assert.Equal(StudyKind.Scan, scan.Kind);

        Assert.False(scan.Vary("ion/nothing"));
        Assert.Equal("centerPotential", scan.Parameter!.Name);
        Assert.Contains("not one of the numbers", scan.Status, StringComparison.Ordinal);
    }

    /// <summary>What the list offers to scan is what can be scanned, and all of it.</summary>
    [Theory]
    [InlineData("einzel-lens")]
    [InlineData("quadrupole-rf")]
    [InlineData("ion-funnel")]
    [InlineData("lcq-ion-trap")]
    public void EveryNumberInTheListCanBeScanned(string name)
    {
        var session = Open("--from-template", name);
        var tree = new ModelTreeViewModel(session);
        var scan = new ScanViewModel(session);
        scan.Refresh();

        Assert.Equal(scan.Parameters.Select(p => p.Name).Order(), tree.Parameters.Where(r => r.Scannable).Select(r => r.Varied).Distinct().Order());
        Assert.All(tree.Parameters.Where(r => r.Scannable), r => Assert.True(scan.Vary(r.Varied), r.Name));
    }

    /// <summary>What the figure chosen is stands under its name, in whole sentences and in no word only the file or the specification has.</summary>
    [Fact]
    public void EveryFigureIsDescribedUnderItsName()
    {
        foreach (var figure in FiguresOfMerit.All)
        {
            var said = ScanViewModel.InShort(figure.Description);

            Assert.True(said.Length is > 20 and < 420 && figure.Description.StartsWith(said, StringComparison.Ordinal) && said[^1] == '.', $"{figure.Name}: {said}");
            Assert.DoesNotMatch("[a-z][A-Z][a-z]", said);
            Assert.DoesNotContain("The same", said, StringComparison.Ordinal);
            Assert.True(said.Length == figure.Description.Length || figure.Description[said.Length] == ' ', figure.Name);
        }

        Assert.Equal("It is a. Then b.", ScanViewModel.InShort("It is a. Then b."));
        Assert.Equal("a in 1 + b + ..., where b is c. Zero is good.", ScanViewModel.InShort("a in 1 + b + ..., where b is c. Zero is good. X" + new string('x', 300) + "."));
        Assert.Equal("a in 1 + b + .... Zero is 0.5 good.", ScanViewModel.InShort("a in 1 + b + .... Zero is 0.5 good."));

        // One that is a magnitude says that it is.
        Assert.All(FiguresOfMerit.All.Where(f => f.Name.StartsWith("focusingC", StringComparison.Ordinal)), f => Assert.StartsWith("Magnitude of", ScanViewModel.InShort(f.Description), StringComparison.Ordinal));
    }

    /// <summary>A box nobody has come to yet is said to be empty, and one with a word in it is told what is wrong with the word.</summary>
    [Fact]
    public void AnEmptyBoxIsSaidToBeEmpty()
    {
        var scan = new ScanViewModel(Open("--from-template", "einzel-lens"));
        scan.Refresh();
        scan.Kind = StudyKind.Edge;
        scan.Threshold = " ";

        Assert.Null(scan.EdgeRequest());
        Assert.EndsWith(", and nothing is typed yet", scan.Status, StringComparison.Ordinal);

        scan.Threshold = "high ";

        Assert.Null(scan.EdgeRequest());
        Assert.EndsWith(", written with a point, and 'high' is not one", scan.Status, StringComparison.Ordinal);
    }

    /// <summary>The range offered for a setting goes round the value it has now, and one that was typed is left.</summary>
    [Fact]
    public void TheRangeOfferedFollowsTheValue()
    {
        var session = Open("--from-template", "einzel-lens");
        var tree = new ModelTreeViewModel(session);
        var scan = Focus(session);

        Assert.True(scan.Vary("boreRadius"));
        Assert.True(tree.Set("boreRadius", 10));
        scan.Refresh();
        Assert.True(scan.Vary("boreRadius"));

        var (from, to) = (double.Parse(scan.From, CultureInfo.CurrentCulture), double.Parse(scan.To, CultureInfo.CurrentCulture));
        Assert.Equal((5.0, 15.0), (from, to));

        scan.To = "11";
        Assert.True(tree.Set("boreRadius", 6));
        scan.Refresh();
        Assert.True(scan.Vary("boreRadius"));
        Assert.Equal((5.0, "11"), (double.Parse(scan.From, CultureInfo.CurrentCulture), scan.To));
    }
}
