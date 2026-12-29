using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>
/// The panels that run the model do it in the background, and say what they ran.
/// </summary>
/// <remarks>
/// <para>
/// <b>The WPF shell ran these on its UI thread behind a wait cursor</b>, which on a volume
/// model is minutes of a window that does not answer. The cross-platform one awaits them, so
/// what is checked here is that the background path reports the same thing the foreground one
/// did, is recorded as the same command (Amendment 25), and turns a refusal into a status line
/// rather than an exception the window would have to catch.
/// </para>
/// </remarks>
public sealed class PanelTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-shell-panels", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ShellSession Open(string example)
    {
        if (!Directory.Exists(Path.Combine(_root, "models")))
        {
            Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));
        }

        var path = Path.Combine(_root, "models", example + ".json");

        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-example", example]));

        return new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
    }

    /// <summary>A run in the background reports its figures and is recorded as the run.</summary>
    [Fact]
    public async Task AResultsRunInTheBackgroundIsRecordedAsTheRun()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);

        Assert.True(await results.RefreshAsync(preview: false));

        output.WriteLine(results.Status);

        var flight = Assert.Single(results.Rows.OfType<FigureRow>(), f => f.Name == "flightTime");

        Assert.EndsWith(" us", flight.Value, StringComparison.Ordinal);
        Assert.False(results.Tainted);
        Assert.Contains(results.Rows, r => r is FigureClassHeader);

        // Everything measured, then everything that was not, with its reason.
        var absent = results.Rows.OfType<AbsentFigures>().ToList();

        Assert.Equal(absent, results.Rows.TakeLast(absent.Count));
        Assert.Equal(absent.Count, absent.Select(a => a.Why).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(absent, a => a.Why == "This run did not produce it");
        Assert.Contains("spot size", Assert.Single(absent, a => a.Why == "It is of a cloud of ions, and the model flies one").Which, StringComparison.Ordinal);

        // Each figure once, on its row or in the line.
        Assert.Equal(
            FiguresOfMerit.All.Select(f => Words.Of(f.Name)).Order(StringComparer.Ordinal),
            results.Rows.OfType<FigureRow>().Select(f => f.Label).Concat(absent.SelectMany(a => a.Which.Split(", "))).Order(StringComparer.Ordinal));
        Assert.Contains(session.Actions, a => a.Command == $"einzel run {session.Journal.ModelPath}");
        Assert.StartsWith("give or take ", flight.Uncertainty, StringComparison.Ordinal);
        Assert.All(results.Rows.OfType<FigureRow>().Where(r => r.Uncertainty.Contains(" to ", StringComparison.Ordinal)), r => Assert.NotEqual(r.Uncertainty.Split(' ')[0], r.Uncertainty.Split(' ')[2].TrimEnd(',')));
        Assert.Contains(results.Rows, r => r is FigureClassHeader { Heading: "About one packet's arrival", Beside: "", Tip: "Accuracy class T" });
    }

    /// <summary>
    /// What qualifies most of the figures is said once above them, naming those it is not of, and each it is of still
    /// says that it is qualified: nothing that qualifies a number is lost, and none of it is said of another.
    /// </summary>
    [Fact]
    public async Task WhatQualifiesMostFiguresIsSaidOnceAboveThem()
    {
        var path = Path.Combine(_root, "deflected.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "platePotential=60"]));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var results = new ResultsViewModel(session);

        Assert.True(await results.RefreshAsync(preview: false), results.Status);

        // The same run, asked what each of its figures carries.
        var carried = (await session.ResultsAsync(preview: false)).Classes.SelectMany(c => c.Figures).Where(f => f.Measured is not null)
            .ToDictionary(f => Words.Of(f.Name), FigureRow.Qualified, StringComparer.Ordinal);
        var above = results.Rows.OfType<OfMostFigures>().ToList();
        var figures = results.Rows.OfType<FigureRow>().ToList();

        output.WriteLine(string.Join("\n", above) + "\n" + string.Join("\n", figures.Select(f => f.Name + ": " + f.Warnings)));
        Assert.Contains(above, a => a.Says.Contains("crossed the detector's plane outside the instrument", StringComparison.Ordinal));
        Assert.All(above, a => Assert.True(results.Rows.IndexOf(a) < results.Rows.IndexOf(figures[0])));
        Assert.Contains(above, a => a.Of.Contains(" but ", StringComparison.Ordinal));

        foreach (var figure in figures)
        {
            var not = above.Where(a => a.Of.Split(" but ").ElementAtOrDefault(1)?.Split(", ").Contains(figure.Label) == true).ToList();
            var said = above.Except(not).ToList();

            Assert.Equal(
                carried[figure.Label].Order(StringComparer.Ordinal),
                said.Select(a => a.Says).Concat(carried[figure.Label].Where(s => figure.Warnings.Contains(s, StringComparison.Ordinal))).Order(StringComparer.Ordinal));
            Assert.Equal(said.Count > 0, figure.Warnings.EndsWith("s said above.", StringComparison.Ordinal));
        }
    }

    /// <summary>What half of the figures carry or fewer, or one alone, stays with them.</summary>
    [Fact]
    public void WhatFewerCarryIsNotSaidOfMost()
    {
        IReadOnlyList<(string, IReadOnlyList<string>)> Of(params string[] says) =>
            [.. says.Select((s, i) => ($"figure {i}", (IReadOnlyList<string>)s.Select(c => c.ToString()).ToList()))];

        Assert.Equal(
            [new("Of all the figures below but figure 3, figure 4", "a"), new OfMostFigures("Of all the figures below", "c")],
            OfMostFigures.Among(Of("abc", "abc", "ac", "c", "c"), null));
        Assert.Empty(OfMostFigures.Among(Of("a", "a", "b", "b"), null));
        Assert.Empty(OfMostFigures.Among(Of("a"), null));
        string Beside(params string[] said) => FigureRow.Beside(said, ["a"]);

        Assert.Equal(string.Empty, Beside());
        Assert.Equal("It is so. It is thus.", Beside("It is so.", "It is thus."));
        Assert.Equal("It is thus. And as said above.", Beside("It is thus.", "a"));
        Assert.Equal("As said above.", Beside("a"));
        Assert.Equal("Of all the figures of heavy", Assert.Single(OfMostFigures.Among(Of("a", "a"), "heavy")).Of);
    }

    /// <summary>With several kinds of ion, what is said once is said of one kind's figures and names it.</summary>
    [Fact]
    public async Task WhatQualifiesMostFiguresOfOneIonNamesIt()
    {
        var path = Path.Combine(_root, "two.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "platePotential=60"]));
        File.WriteAllText(path, IonCommand.Add(path, 2000.0, name: "heavy").Text);

        var results = new ResultsViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));

        Assert.True(await results.RefreshAsync(preview: false), results.Status);

        var heavy = results.Rows.IndexOf(results.Rows.OfType<IonHeader>().Single(h => h.Name == "heavy"));
        var above = results.Rows.OfType<OfMostFigures>().ToList();

        output.WriteLine(string.Join("\n", above));
        Assert.Contains(above, a => results.Rows.IndexOf(a) > heavy);
        Assert.All(above, a => Assert.Equal(results.Rows.IndexOf(a) > heavy, a.Of.StartsWith("Of all the figures of heavy", StringComparison.Ordinal)));
    }

    /// <summary>A quick look says that a run gives the rest, and gives no range where it compared nothing.</summary>
    [Fact]
    public async Task AQuickLookSaysWhatItLeftOut()
    {
        var results = new ResultsViewModel(Open("single-stage-reflectron"));

        Assert.True(await results.RefreshAsync(preview: true), results.Status);

        var flight = Assert.Single(results.Rows.OfType<FigureRow>());
        Assert.Equal(("flightTime", string.Empty), (flight.Name, flight.Uncertainty));
        Assert.Equal("nothing has been compared to find how far off it is", flight.Evidence);

        var absent = Assert.Single(results.Rows.OfType<AbsentFigures>());
        Assert.Equal("A quick look gives the flight time alone, and a run gives those of these that the model has", absent.Why);
        Assert.Contains(results.Rows, r => r is FigureClassHeader { Heading: "Not worked out by a quick look", Beside: "" });
    }

    /// <summary>
    /// A model of two kinds of ion has the figures of each under its name, with nothing offered that cannot be done
    /// with them: a project's test names a figure and a model, and here there are two of each figure.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachKindOfIonHasItsFiguresUnderItsName(bool preview)
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);
        Assert.True(await results.ExpectAsync(results.Rows.OfType<FigureRow>().Single(f => f.Name == "flightTime")), results.Status);

        File.WriteAllText(session.Journal.ModelPath, IonCommand.Add(session.Journal.ModelPath, 2000.0, name: "heavy").Text);

        Assert.True(await results.RefreshAsync(preview), results.Status);
        output.WriteLine(results.Status);

        var headings = results.Rows.OfType<IonHeader>().ToList();
        Assert.Equal("heavy", headings[^1].Name);
        Assert.Equal("m/z 2000", headings[^1].What);
        Assert.Equal(2, headings.Count);
        Assert.IsType<IonHeader>(results.Rows[0]);
        Assert.Contains(" figures reported for 2 kinds of ion", results.Status, StringComparison.Ordinal);

        var flights = results.Rows.OfType<FigureRow>().Where(f => f.Name == "flightTime").ToList();
        Assert.Equal(headings.Select(h => h.Name), flights.Select(f => f.OfIon));
        Assert.True(results.Rows.IndexOf(flights[0]) < results.Rows.IndexOf(headings[1]));
        Assert.All(flights, f => Assert.False(f.CanBeTested || f.HasTest || f.Misses));
        Assert.Contains(results.Rows, r => r is FigureClassHeader { Heading: var heading } && heading == (preview ? "Not worked out by a quick look" : "Not reported for this ion"));
    }

    /// <summary>A figure is made a test where it is read, changed there, and taken away there.</summary>
    [Fact]
    public async Task AFigureIsMadeATestWhereItIsRead()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);

        FigureRow Flight() => Assert.Single(results.Rows.OfType<FigureRow>(), f => f.Name == "flightTime");

        var row = Flight();
        Assert.False(row.HasTest);
        Assert.Equal(string.Empty, row.Tested);
        Assert.Equal("Make it a test: flight time", row.AsksOf);
        Assert.True(row.CanBeTested);
        Assert.Equal("1", row.ExpectedWithin);

        // Left as shown it is what the model gives, to every digit, and not the six that are shown.
        Assert.True(await results.ExpectAsync(row), results.Status);
        Assert.StartsWith("flight time should be 10.1805 us within 1%", results.Status, StringComparison.Ordinal);
        Assert.Equal($"einzel expect {session.Journal.ModelPath} --figure flightTime --tolerance 0.01", session.Actions[^1].Command);
        Assert.NotEqual(10.1805, session.Expected()["flightTime"].Value);
        Assert.True(row.HasTest);
        Assert.Equal("as tested: should be 10.1805 us within 1%", row.Tested);
        Assert.Equal("Change the test", row.Asks);
        Assert.True(row is { Misses: false, Holds: true });

        row.ExpectedValue = "12";
        row.ExpectedWithin = "5 %";
        Assert.True(await results.ExpectAsync(row), results.Status);
        Assert.Contains("does not hold", results.Status, StringComparison.Ordinal);
        Assert.EndsWith("--value 12 --tolerance 0.05", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.False(Assert.Single((await session.TestAsync(null, CancellationToken.None)).Tests, t => t.Path.Contains("-flightTime", StringComparison.Ordinal)).Passed);

        // Read again, it says so still, and its boxes hold what the test does.
        await results.RefreshAsync(preview: true);
        row = Flight();
        Assert.Equal("not as tested: should be 12 us within 5%", row.Tested);
        Assert.True(row is { Misses: true, Holds: false });
        Assert.Equal(("12", "5"), (row.ExpectedValue, row.ExpectedWithin));

        // One written in another unit is held to in that unit, and offered in the one on show.
        row.Take(new ExpectationDocument { FigureOfMerit = "flightTime", Value = 10180.0, Unit = "ns", Tolerance = 0.001 });
        Assert.True(row.Holds);
        Assert.Equal("10.18", row.ExpectedValue);
        Assert.Equal("as tested: should be 10180 ns within 0.1%", row.Tested);

        // Only how far off it may be is changed: the number stays the test's, to every digit, though the one measured looks the same.
        row.Take(new ExpectationDocument { FigureOfMerit = "flightTime", Value = 10.18050001, Unit = "us", Tolerance = 0.01 });
        Assert.Equal("10.1805", row.ExpectedValue);
        row.ExpectedWithin = "2";
        Assert.True(await results.ExpectAsync(row), results.Status);
        Assert.Equal((10.18050001, 0.02), (session.Expected()["flightTime"].Value, session.Expected()["flightTime"].Tolerance));

        Assert.True(await results.ForgetAsync(row), results.Status);
        Assert.Equal("flight time is no longer tested.", results.Status);
        Assert.True(row is { HasTest: false, Holds: false, Misses: false });
        Assert.Empty(session.Expected());
        Assert.False(await results.ForgetAsync(row));
        Assert.Contains("there is no test", results.Status, StringComparison.Ordinal);
    }

    /// <summary>
    /// A figure that should be nothing is held to an amount, as no percentage of nothing is one.
    /// </summary>
    [Fact]
    public async Task WhatShouldBeZeroIsHeldToAnAmount()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);

        var row = Assert.Single(results.Rows.OfType<FigureRow>(), f => f.Name == "turnAroundTime");
        (row.ExpectedValue, row.ExpectedWithin) = ("0", "0.5");

        Assert.True(await results.ExpectAsync(row), results.Status);
        output.WriteLine($"{session.Actions[^1].Command}: {row.Tested}");

        Assert.Equal(0.5, session.Expected()["turnAroundTime"].Tolerance);
        Assert.Equal(("0", "0.5"), (row.ExpectedValue, row.ExpectedWithin));
        Assert.True(row.Holds);
    }

    /// <summary>What is not a number is said in words, and nothing is written.</summary>
    /// <param name="value">What it should be.</param>
    /// <param name="within">How far off.</param>
    /// <param name="says">What is said.</param>
    [Theory]
    [InlineData("ten", "1", "say what flight time should be in us")]
    [InlineData("", "1", "is not a number")]
    [InlineData("10", "0", "a percentage above zero")]
    [InlineData("10", "-1", "a percentage above zero")]
    [InlineData("10", "some", "a percentage above zero")]
    public async Task WhatIsNotATestIsSaidInWords(string value, string within, string says)
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: true);

        var row = Assert.Single(results.Rows.OfType<FigureRow>(), f => f.Name == "flightTime");
        (row.ExpectedValue, row.ExpectedWithin) = (value, within);
        var actions = session.Actions.Count;

        Assert.False(await results.ExpectAsync(row));
        Assert.Contains(says, results.Status, StringComparison.Ordinal);
        Assert.Equal(actions, session.Actions.Count);
        Assert.Empty(session.Expected());
    }

    /// <summary>What is shown is what the test measures, in the same unit, for every figure of a cloud and of one ion.</summary>
    /// <param name="example">The model.</param>
    [Theory]
    [InlineData("single-stage-reflectron")]
    [InlineData("slit-transmission")]
    [InlineData("thermal-emittance")]
    [InlineData("drift-tube-diffusion")]
    public async Task WhatIsShownIsWhatATestMeasures(string example)
    {
        var session = Open(example);
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);

        var rows = results.Rows.OfType<FigureRow>().ToList();
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var found = (await session.ExpectAsync(row.Name, null, 0.01)).Found!;
            output.WriteLine($"{row.Name}: shown {row.Value}, tested {found.Observed} {found.Unit}");

            Assert.Equal(row.UnitShown, found.Unit == "1" ? string.Empty : found.Unit);
            var shown = double.Parse(row.ExpectedValue, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(Math.Abs(shown - found.Observed!.Value), 0.0, (1e-2 * Math.Abs(shown)) + 1e-9);
        }
    }

    /// <summary>A preview in the background is marked as one, and recorded as one.</summary>
    /// <remarks>GRD-5: a preview number that looks like a run number is the failure the tier exists to prevent.</remarks>
    [Fact]
    public async Task APreviewInTheBackgroundIsMarkedAsOne()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);

        await results.RefreshAsync(preview: true);

        Assert.True(results.Tainted);
        Assert.Contains("a quick look", results.Status, StringComparison.Ordinal);
        Assert.Contains(session.Actions, a => a.Command == $"einzel preview {session.Journal.ModelPath}");
    }

    /// <summary>A model that does not validate is refused in a status line, not an exception.</summary>
    [Fact]
    public async Task ARefusalComesBackAsAStatusLine()
    {
        var session = Open("single-stage-reflectron");
        var tree = new ModelTreeViewModel(session);

        Assert.Equal(
            ParameterEdit.Applied,
            tree.Commit(tree.Parameters.Single(p => p.Name == "turningDepth"), "500"));

        var results = new ResultsViewModel(session);
        var regime = new RegimeViewModel(session);

        Assert.False(await results.RefreshAsync(preview: false));
        Assert.False(await regime.RefreshAsync());

        output.WriteLine(results.Status);

        Assert.Contains("bounds", results.Status, StringComparison.Ordinal);
        Assert.Contains("bounds", regime.Status, StringComparison.Ordinal);
        Assert.Empty(results.Rows);
        Assert.Empty(regime.Samples);
    }

    /// <summary>How much of the flight is doubtful is counted along the path, and why is counted apart.</summary>
    [Theory]
    [InlineData("--", "holds in its gas all along the flight, at each of the 2 points looked at.")]
    [InlineData("a-aa-", "is doubtful at 3 of the 5 points looked at along the flight, in 2 stretches.")]
    [InlineData("-ab-", "is doubtful at 2 of the 4 points looked at along the flight, in one stretch, for 2 reasons.")]
    [InlineData("ab", "is doubtful all along the flight, at each of the 2 points looked at, for 2 reasons.")]
    [InlineData("", "No point was looked at.")]
    public void WhatTheGasMakesDoubtfulIsCountedAlongTheFlight(string path, string said)
    {
        var samples = path.Select((c, i) => new RegimeSample(i, [i, 0.0, 0.0], 1.0, 1.0, 1.0, 1.0, 1.0, null, 1.0, c == '-' ? [] : [c.ToString()])).ToList();
        var excursions = path.Where(c => c != '-').Select(c => new RegimeExcursion(c.ToString(), "m", "Qualified", 0.0, 1.0, 0.0, 1.0, 1)).ToList();

        Assert.Contains(said, RegimeViewModel.Describe(new RegimeProfile("m.json", "trajectory", 5.0, samples, excursions, [])), StringComparison.Ordinal);
    }

    /// <summary>The regime walk in the background reads the gas along the path.</summary>
    [Fact]
    public async Task TheRegimeIsWalkedInTheBackground()
    {
        var session = Open("gas-flow-carry");
        var regime = new RegimeViewModel(session);

        Assert.True(await regime.RefreshAsync());

        output.WriteLine(regime.Status);

        Assert.NotEmpty(regime.Samples);
        Assert.Equal(regime.Excursions.Count == 0, regime.Status.StartsWith("The way this model is calculated holds", StringComparison.Ordinal));
        Assert.Contains(regime.Excursions.Count == 0 ? $"each of the {regime.Samples.Count} points" : $"of the {regime.Samples.Count} points", regime.Status, StringComparison.Ordinal);
        Assert.Contains(session.Actions, a => a.Command == $"einzel regime {session.Journal.ModelPath}");
    }

    /// <summary>The manifests and results stored under the project.</summary>
    private string[] Stored()
    {
        var results = Path.Combine(_root, "results");

        return Directory.Exists(results)
            ? [.. Directory.EnumerateFiles(results, "*.manifest.json"),
               .. Directory.EnumerateFiles(results, "*.result.json")]
            : [];
    }

    /// <summary>
    /// Stop, pressed while the results panel runs, ends the run, leaves the panel showing
    /// what it showed before, and says so - and the panel runs again afterwards.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Stopped the way the window stops it</b>: through the gate that admitted the run,
    /// whose token the view model was handed, from inside the run - on the line saying the
    /// field is being solved. The token reaching only the start of the task would let the run
    /// finish, fill the panel with a full run's figures and store a manifest; none of that
    /// may have happened.
    /// </para>
    /// <para>
    /// <b>What was shown before is a preview</b>, so that "left as it was" has something to
    /// be wrong about: the rows are the very objects the preview put there, the taint that
    /// marks them as a preview is still up, and the status names them. Some of a run's
    /// figures under a line saying "stopped" would be a table nobody could tell from a whole
    /// one.
    /// </para>
    /// <para>
    /// Nothing is journaled for the stop, as nothing is for a stopped watch: the one line
    /// added is the run that was started.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AStoppedResultsRunLeavesWhatWasShownAndSaysSo()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);

        await results.RefreshAsync(preview: true);

        var rows = results.Rows.ToList();
        var warnings = results.Warnings.ToList();
        var shown = results.Status;
        var actions = session.Actions.Count;

        Assert.NotEmpty(rows);
        Assert.True(results.Tainted);

        using var gate = new RunGate();
        using var lease = gate.TryBegin(HeavyRun.Results)!;

        Assert.True(gate.CanStop);

        var heard = new List<string>();

        var reported = await results.RefreshAsync(
            preview: false,
            doing: line =>
            {
                heard.Add(line.Trim());

                if (line.Contains("solving the field", StringComparison.Ordinal))
                {
                    Assert.True(gate.Stop());
                }
            },
            stopping: lease.Stopping);

        output.WriteLine(results.Status);
        output.WriteLine("heard: " + string.Join(" | ", heard));

        Assert.False(reported);
        Assert.True(results.Stopped);
        Assert.False(results.RunStoredBeforeStop);

        // The run was stopped, not finished and then called stopped.
        Assert.Single(heard);
        Assert.Empty(Stored());

        // What was shown is still shown: the same rows, the same warnings, the same taint.
        Assert.Equal(rows.Count, results.Rows.Count);
        Assert.All(rows.Zip(results.Rows), pair => Assert.Same(pair.First, pair.Second));
        Assert.Equal(warnings, results.Warnings);
        Assert.True(results.Tainted);

        Assert.StartsWith("stopped", results.Status, StringComparison.Ordinal);
        Assert.Contains("stored no result", results.Status, StringComparison.Ordinal);
        Assert.Contains(shown, results.Status, StringComparison.Ordinal);

        // One action: the run that was started. The stop is not a command.
        Assert.Equal(actions + 1, session.Actions.Count);
        Assert.Equal($"einzel run {session.Journal.ModelPath}", session.Actions[^1].Command);

        lease.Dispose();

        // And it works again.
        Assert.True(await results.RefreshAsync(preview: false));
        Assert.False(results.Stopped);
        Assert.False(results.Tainted);
        Assert.Contains(results.Rows.OfType<FigureRow>(), f => f.Name == "flightTime");
        Assert.Equal(2, Stored().Length);
    }

    /// <summary>
    /// A stop that arrives after the run itself has finished leaves that run stored, and the
    /// panel says a result is in the project that it is not showing.
    /// </summary>
    /// <remarks>
    /// A full results request is a run and then the figures measured after it. The run stores
    /// its manifest and result as its own last act; the figures are stored nowhere. Stopped
    /// among the figures, "stopped" alone would hide a result that is now in the project - so
    /// the view model says which stop it was, and the window re-reads the project tab on it.
    /// </remarks>
    [Fact]
    public async Task AResultsRunStoppedAmongItsFiguresSaysItsRunIsStored()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);

        using var stopping = new CancellationTokenSource();

        var begun = 0;

        var reported = await results.RefreshAsync(
            preview: false,
            doing: line =>
            {
                if (line.Contains("measuring", StringComparison.Ordinal) && Interlocked.Increment(ref begun) == 2)
                {
                    stopping.Cancel();
                }
            },
            stopping: stopping.Token);

        output.WriteLine(results.Status);

        Assert.False(reported);
        Assert.True(results.Stopped);
        Assert.True(results.RunStoredBeforeStop);
        Assert.Equal(2, begun);

        Assert.Empty(results.Rows);
        Assert.Contains("is stored", results.Status, StringComparison.Ordinal);
        Assert.Contains("no figures are shown", results.Status, StringComparison.Ordinal);
        Assert.Equal(2, Stored().Length);

        // It is a statement about that stop, and does not outlive it: the next run, which is
        // not stopped, is not one whose result is in the project unseen.
        Assert.True(await results.RefreshAsync(preview: false));
        Assert.False(results.Stopped);
        Assert.False(results.RunStoredBeforeStop);
    }

    /// <summary>
    /// Stop, pressed while the regime panel walks, ends the walk in flight and leaves the
    /// profile that was shown before.
    /// </summary>
    /// <remarks>
    /// Asked for on the line that announces the flight, after which the walk asks nowhere but
    /// inside the flight - so a token that did not reach the flight would let the walk finish
    /// and replace the rows.
    /// </remarks>
    [Fact]
    public async Task AStoppedRegimeWalkLeavesWhatWasShownAndSaysSo()
    {
        var session = Open("gas-flow-carry");
        var regime = new RegimeViewModel(session);

        Assert.True(await regime.RefreshAsync());

        var samples = regime.Samples.ToList();
        var shown = regime.Status;

        using var gate = new RunGate();
        using var lease = gate.TryBegin(HeavyRun.Regime)!;

        var heard = new List<string>();

        var walked = await regime.RefreshAsync(
            doing: line =>
            {
                heard.Add(line.Trim());

                if (line.Contains("flying the path", StringComparison.Ordinal))
                {
                    Assert.True(gate.Stop());
                }
            },
            stopping: lease.Stopping);

        output.WriteLine(regime.Status);

        Assert.False(walked);
        Assert.True(regime.Stopped);
        Assert.DoesNotContain(heard, l => l.Contains("is flown", StringComparison.Ordinal));

        Assert.Equal(samples.Count, regime.Samples.Count);
        Assert.All(samples.Zip(regime.Samples), pair => Assert.Same(pair.First, pair.Second));

        Assert.StartsWith("stopped", regime.Status, StringComparison.Ordinal);
        Assert.Contains(shown, regime.Status, StringComparison.Ordinal);

        lease.Dispose();

        Assert.True(await regime.RefreshAsync());
        Assert.False(regime.Stopped);
        Assert.Equal(shown, regime.Status);
    }

    /// <summary>
    /// A stopped run says "still showing the earlier figures" only while there are some: after
    /// a refusal has emptied the panel, it says nothing is shown.
    /// </summary>
    /// <remarks>
    /// The line names what is on show by remembering it, and a refusal clears the rows. A
    /// memory the refusal did not clear would have the panel claim figures it had just taken
    /// down - of a model that was refused.
    /// </remarks>
    [Fact]
    public async Task AStopAfterARefusalDoesNotClaimFiguresThatAreNoLongerShown()
    {
        var session = Open("single-stage-reflectron");
        var tree = new ModelTreeViewModel(session);
        var results = new ResultsViewModel(session);
        var regime = new RegimeViewModel(session);

        // Something on show in both panels.
        await results.RefreshAsync(preview: true);
        await regime.RefreshAsync();

        Assert.NotEmpty(results.Rows);

        // A refusal empties them.
        Assert.Equal(
            ParameterEdit.Applied,
            tree.Commit(tree.Parameters.Single(p => p.Name == "turningDepth"), "500"));

        Assert.False(await results.RefreshAsync(preview: false));
        Assert.False(await regime.RefreshAsync());
        Assert.Empty(results.Rows);

        // The model is put right, and the next run is stopped before it starts.
        Assert.True(tree.Undo());

        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        Assert.False(await results.RefreshAsync(preview: false, stopping: stopping.Token));
        Assert.False(await regime.RefreshAsync(stopping: stopping.Token));

        output.WriteLine(results.Status);
        output.WriteLine(regime.Status);

        Assert.True(results.Stopped);
        Assert.True(regime.Stopped);
        Assert.Contains("no figures are shown", results.Status, StringComparison.Ordinal);
        Assert.Contains("no profile is shown", regime.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("still showing", results.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("still showing", regime.Status, StringComparison.Ordinal);
    }

    /// <summary>
    /// "Stopped" is about the last refresh and no earlier one: a refresh that fails in a way
    /// the view model does not handle is not left wearing the previous refresh's stop.
    /// </summary>
    /// <remarks>
    /// The window reads <see cref="ResultsViewModel.Stopped"/> after the refresh whatever
    /// became of it, to decide what its status lines say. The failure here is a listener that
    /// throws, which is neither a refusal nor a stop and so reaches the caller as it is.
    /// </remarks>
    [Fact]
    public async Task StoppedIsAboutTheLastRefreshAndNoEarlierOne()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        var regime = new RegimeViewModel(session);

        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        Assert.False(await results.RefreshAsync(preview: false, stopping: stopping.Token));
        Assert.False(await regime.RefreshAsync(stopping: stopping.Token));
        Assert.True(results.Stopped);
        Assert.True(regime.Stopped);

        static void Failing(string line) => throw new InvalidOperationException("the listener failed");

        await Assert.ThrowsAsync<InvalidOperationException>(() => results.RefreshAsync(preview: false, Failing));
        await Assert.ThrowsAsync<InvalidOperationException>(() => regime.RefreshAsync(Failing));

        Assert.False(results.Stopped);
        Assert.False(regime.Stopped);

        // And a refresh nobody stopped does not go on saying the one before it was.
        Assert.False(await results.RefreshAsync(preview: false, stopping: stopping.Token));
        Assert.False(await regime.RefreshAsync(stopping: stopping.Token));
        Assert.True(results.Stopped);
        Assert.True(regime.Stopped);

        await results.RefreshAsync(preview: true);
        await regime.RefreshAsync();

        Assert.False(results.Stopped);
        Assert.False(regime.Stopped);

        // A stopped preview says it is the preview that was not made - it stores nothing, so
        // "stored no result" would be true of it and beside the point - and the preview
        // already on show is still marked as one.
        Assert.False(await results.RefreshAsync(preview: true, stopping: stopping.Token));
        Assert.True(results.Stopped);
        Assert.Contains("the preview was not made", results.Status, StringComparison.Ordinal);
        Assert.Contains("a quick look", results.Status, StringComparison.Ordinal);
        Assert.True(results.Tainted);
    }

    /// <summary>A model's state is colored by what it calls for, and "not run" by nothing.</summary>
    /// <remarks>
    /// The window colors the state word by these, so a fresh project, where every model is
    /// "not run", must read as neither a problem nor a success.
    /// </remarks>
    [Fact]
    public void NotRunIsNeitherAProblemNorASuccess()
    {
        var session = Open("single-stage-reflectron");
        var project = new ProjectViewModel(session);

        project.Refresh();

        var row = Assert.Single(project.Models, m => m.Open);

        Assert.Equal("not run", row.State);
        Assert.False(row.Bad);
        Assert.False(row.Warn);
        Assert.False(row.Good);
    }

    /// <summary>After an edit a figure on show is of the model before it, and it is that figure that is kept.</summary>
    /// <param name="outside">Whether the edit is somebody else's, in the file.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsOnShowIsWhatIsKept(bool outside)
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);
        var row = Assert.Single(results.Rows.OfType<FigureRow>(), f => f.Name == "flightTime");

        var path = outside ? session.Journal.ModelPath : Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, session.Journal.Content);
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "turningDepth=40"]));

        if (!outside)
        {
            session.Edit("deeper", File.ReadAllText(path));
            File.Delete(path);
        }

        Assert.True(await results.ExpectAsync(row), results.Status);
        Assert.Equal(row.Measured, session.Expected()["flightTime"].Value);
        Assert.Contains("does not hold", results.Status, StringComparison.Ordinal);
        Assert.True(row.Holds);
    }

    /// <summary>A figure that comes to nothing is offered a small amount to be off by, in its unit, and one that does not a percentage.</summary>
    [Fact]
    public void WhatComesToNothingIsOfferedAnAmount()
    {
        static FigureRow Row(double value) =>
            new(new ReportedFigure("flightTime", "Class T", string.Empty, new FigureEnvelope(value, "us", value, value, 0.95, "convergence", []), null));

        var nothing = Row(0.0);
        Assert.Equal(("0", "0.01", "us"), (nothing.ExpectedValue, nothing.ExpectedWithin, nothing.WithinShown));
        Assert.Null(nothing.Reads(out _, out var tolerance));
        Assert.Equal(0.01, tolerance);

        var row = Row(12.0);
        Assert.Equal(("1", "%"), (row.ExpectedWithin, row.WithinShown));
        row.ExpectedValue = "0.0";
        Assert.Equal(("0.01", "us"), (row.ExpectedWithin, row.WithinShown));
        row.ExpectedWithin = "x";
        Assert.Contains("how far from zero it may be: a number above zero in us", row.Reads(out _, out _), StringComparison.Ordinal);

        // What somebody typed is theirs, whatever it is now of.
        row.ExpectedWithin = "3";
        row.ExpectedValue = "11";
        Assert.Equal(("3", "%"), (row.ExpectedWithin, row.WithinShown));
    }

    /// <summary>Another figure's test kept or taken away leaves what is typed here, and this one's taken away leaves nothing of it.</summary>
    [Fact]
    public async Task WhatIsTypedForAnotherFigureStays()
    {
        var session = Open("single-stage-reflectron");
        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);

        var rows = results.Rows.OfType<FigureRow>().ToList();
        var (row, other) = (rows.Single(f => f.Name == "flightTime"), rows.First(f => f.Name != "flightTime"));

        row.ExpectedValue = "12";
        Assert.True(await results.ExpectAsync(row), results.Status);
        row.ExpectedValue = "13";
        other.ExpectedWithin = "7";
        Assert.True(await results.ExpectAsync(other), results.Status);
        Assert.Equal("13", row.ExpectedValue);

        Assert.True(await results.ForgetAsync(row), results.Status);
        Assert.Equal(("10.1805", "1"), (row.ExpectedValue, row.ExpectedWithin));
        Assert.Equal("7", other.ExpectedWithin);
    }

    /// <summary>What is wrong with a figure is said where it is made a test, and not only when the tests are run.</summary>
    [Fact]
    public async Task ATestOfAFigureThatIsNotSoundSaysSo()
    {
        var session = Open("single-stage-reflectron");
        var text = File.ReadAllText(session.Journal.ModelPath);
        var loose = System.Text.RegularExpressions.Regex.Replace(text, "\"relativeTolerance\": *[0-9.eE-]+", "\"relativeTolerance\": 1e-3");
        Assert.NotEqual(text, loose);
        File.WriteAllText(session.Journal.ModelPath, loose);
        session.Journal.Reconcile();

        var results = new ResultsViewModel(session);
        await results.RefreshAsync(preview: false);
        Assert.True(await results.ExpectAsync(results.Rows.OfType<FigureRow>().Single(f => f.Name == "flightTime")), results.Status);

        var warned = WarningNote.Worst((await session.TestAsync(null, CancellationToken.None)).Tests.Single(t => t.Path.Contains("-flightTime", StringComparison.Ordinal)).Assertions.SelectMany(o => o.Warnings));
        Assert.NotEqual(string.Empty, warned);
        Assert.EndsWith(" " + warned, results.Status, StringComparison.Ordinal);
    }
}
