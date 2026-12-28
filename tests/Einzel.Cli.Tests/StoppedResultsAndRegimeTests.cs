using Einzel.Commands;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A results request and a regime walk can be told to stop, stop where they are told, and
/// leave nothing behind that claims more than happened.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every stop here is asked for from inside the work, at a known place</b> - from the
/// listener the command reports to, on a line that says what it is doing. A stop asked for
/// after a delay is a race the test can lose on a fast machine and then pass while measuring
/// nothing, and one asked for before the call starts shows only that the command looks at its
/// token on the way in.
/// </para>
/// <para>
/// <b>And every one asserts what did not happen afterwards, not only the exception.</b> A
/// token that reached no further than the thread the work was started on still ends in a
/// cancellation if anything at all looks at it later; what tells a stop from a run that
/// finished and then said it had been stopped is the line that was never announced, the
/// figure that was never begun and the file that was never written.
/// </para>
/// <para>
/// A stop asked for from inside the listener is asked for while the work just announced is
/// under way, which is how a person's arrives. The commands ask before they tell, so it is
/// heard at the next place they ask - never part way through the work in hand.
/// </para>
/// </remarks>
public sealed class StoppedResultsAndRegimeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-stopped", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static (int ExitCode, string Stdout, string Stderr) Cli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }

    /// <summary>The reflectron <c>einzel init</c> scaffolds: analytic, one ion, well under a second.</summary>
    private string Scaffolded()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        var path = Path.Combine(_root, "models", "reflectron.json");

        Assert.True(File.Exists(path), "einzel init no longer scaffolds models/reflectron.json");

        return path;
    }

    private string Example(string name)
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        var path = Path.Combine(_root, "models", $"{name}.json");

        Assert.Equal(0, Cli("new", path, "--from-example", name).ExitCode);

        return path;
    }

    /// <summary>
    /// A packet drifting down a tube in a gas: stepped as a density, a few hundred steps of it.
    /// </summary>
    private string DriftTube()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        var path = Path.Combine(_root, "models", "tube.json");

        File.WriteAllText(path, DriftTubes.Cartesian(
            ion: """
                "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
                """,
            mobility: """
                "mobility": { "zeroField": { "value": 0.09, "unit": "m^2/(V s)" } },
                """,
            flightMicroseconds: 1500.0));

        return path;
    }

    /// <summary>Every manifest and result under the project's results folder.</summary>
    private string[] Stored()
    {
        var results = Path.Combine(_root, "results");

        return Directory.Exists(results)
            ? [.. Directory.EnumerateFiles(results, "*.manifest.json"),
               .. Directory.EnumerateFiles(results, "*.result.json")]
            : [];
    }

    /// <summary>A request already stopped does nothing at all, full run or preview.</summary>
    /// <remarks>
    /// The preview is the case that needs the check on the way in: a full run would still be
    /// stopped at the first thing it reports, but a preview reports nothing, so without that
    /// check it runs to its end and returns as though nobody had asked.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResultsRequestAlreadyStoppedDoesNothing(bool preview)
    {
        var model = Scaffolded();

        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        var heard = new List<string>();

        var stopped = Assert.Throws<ResultsStoppedException>(() => ResultsCommand.Execute(
            model,
            preview,
            progress: new RunProgress(0.0, heard.Add),
            stopping: stopping.Token));

        Assert.False(stopped.RunStored);
        Assert.Equal(stopping.Token, stopped.CancellationToken);
        Assert.Empty(heard);
        Assert.Empty(Stored());
    }

    /// <summary>
    /// A run asked to stop while it solves is not told its field is solved, does not go on to
    /// fly, and stores neither a manifest nor a result - and the same model run again
    /// afterwards does all three.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The stop is asked for on the line that announces the solve, so it arrives while the
    /// solve is under way and is heard where the run next reports: at the end of the solve.
    /// What shows it was heard there is the line that never comes. A run that ignored the
    /// token until it had finished would announce that the field is solved, fly, store its
    /// pair, and only then be told it had been stopped - and would say
    /// <see cref="ResultsStoppedException.RunStored"/>.
    /// </para>
    /// <para>
    /// The second run is the control that makes the empty folder mean something: the same
    /// call, unstopped, announces that the field is solved and leaves a pair that
    /// <c>einzel verify</c> accepts. It also shows a stopped run leaves the model runnable.
    /// </para>
    /// </remarks>
    [Fact]
    public void AResultsRunStoppedAsItSolvesStoresNothing()
    {
        var model = Scaffolded();

        using var stopping = new CancellationTokenSource();

        var heard = new List<string>();

        var stopped = Assert.Throws<ResultsStoppedException>(() => ResultsCommand.Execute(
            model,
            progress: new RunProgress(0.0, line =>
            {
                heard.Add(line.Trim());

                if (line.Contains("solving the field", StringComparison.Ordinal))
                {
                    stopping.Cancel();
                }
            }),
            stopping: stopping.Token));

        output.WriteLine("stopped run heard: " + string.Join(" | ", heard));

        Assert.False(stopped.RunStored);

        // THE ASSERTIONS. Exactly the one line, and nothing on disk.
        Assert.Single(heard);
        Assert.Contains("solving the field", heard[0], StringComparison.Ordinal);
        Assert.Empty(Stored());

        // The control.
        var whole = new List<string>();
        var outcome = ResultsCommand.Execute(model, progress: new RunProgress(0.0, whole.Add));

        Assert.Contains(whole, l => l.Contains("is solved", StringComparison.Ordinal));
        Assert.Contains(
            outcome.Classes.SelectMany(c => c.Figures),
            f => f.Name == "flightTime" && f.Measured is not null);
        Assert.Equal(2, Stored().Length);
        Assert.Equal(0, Cli("verify", _root).ExitCode);
    }

    /// <summary>
    /// A stop asked for while a figure is being measured ends the request before the next
    /// figure is begun, and leaves the finished run's pair whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The count is the assertion.</b> Each figure is announced as it is begun, so the
    /// number of announcements is the number of figures begun. Asked to stop on the third, a
    /// request that hears it begins three; one that ignores it begins all of them.
    /// </para>
    /// <para>
    /// <b>And the pair on disk is a finished run's, because the run did finish.</b> The run
    /// is the first half of a results request and writes its manifest and result as its own
    /// last act, before any figure; stopping the figures does not un-run it. So the
    /// exception says <see cref="ResultsStoppedException.RunStored"/>, and what is stored
    /// passes <c>einzel verify</c> - both files, each vouching for the other.
    /// </para>
    /// </remarks>
    [Fact]
    public void AResultsRunStoppedBetweenFiguresMeasuresNoMoreOfThem()
    {
        const int StopOn = 3;

        var model = Scaffolded();
        var figures = FiguresOfMerit.All.Count;

        Assert.True(figures > StopOn + 1, $"only {figures} figures, so stopping on the third proves little");

        using var stopping = new CancellationTokenSource();

        var begun = new List<string>();

        var stopped = Assert.Throws<ResultsStoppedException>(() => ResultsCommand.Execute(
            model,
            progress: new RunProgress(0.0, line =>
            {
                if (!line.Contains("measuring", StringComparison.Ordinal))
                {
                    return;
                }

                begun.Add(line.Trim());

                if (begun.Count == StopOn)
                {
                    stopping.Cancel();
                }
            }),
            stopping: stopping.Token));

        output.WriteLine($"{begun.Count} of {figures} figures begun: " + string.Join(" | ", begun));

        Assert.True(
            stopped.RunStored,
            "the run had finished before any figure was begun, and the stop said it had stored nothing");

        // THE ASSERTION. A command that ignored the token between figures begins all of them.
        Assert.Equal(StopOn, begun.Count);

        // The run that finished is stored whole, and vouched for.
        Assert.Equal(2, Stored().Length);
        Assert.Equal(0, Cli("verify", _root).ExitCode);
    }

    /// <summary>
    /// A run that steps a density is stopped while it steps, at the next report after the
    /// stop is asked for, and stores no result - only the checkpoint that says it did not
    /// finish.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is the run Stop matters most for</b>: a driven diffusive window is hundreds of
    /// thousands of steps whatever each costs, and without a report to be told at it would
    /// hear nothing between the end of its solve and its own end. The reports are as often
    /// as the caller's progress asks for, here every step.
    /// </para>
    /// <para>
    /// <b>The count against the whole run is the assertion</b>, as it is for a stopped watch:
    /// the same run unstopped reports several hundred times, and this one three.
    /// </para>
    /// <para>
    /// <b>What it leaves is what an interrupted <c>einzel run</c> leaves</b>: no manifest and
    /// no result, and the checkpoint the run was writing, which says in its own note that the
    /// run did not finish. The whole run afterwards removes it.
    /// </para>
    /// </remarks>
    [Fact]
    public void ADensityRunIsStoppedWhileItStepsAndLeavesOnlyItsCheckpoint()
    {
        const int StopOn = 3;

        var model = DriftTube();
        var checkpoint = Path.Combine(_root, "results", "tube.progress.json");

        using var stopping = new CancellationTokenSource();

        var reports = 0;

        var stopped = Assert.Throws<ResultsStoppedException>(() => ResultsCommand.Execute(
            model,
            progress: new RunProgress(1e-9, line =>
            {
                // A RUN THAT GETS AS FAR AS ITS FIGURES WAS NOT STOPPED WHILE IT STEPPED - it
                // was never asked, or did not hear. Ended here rather than left to finish,
                // because the figures of this model are flown through two millibar of gas:
                // minutes of a test that has already failed, which is how both of these
                // guards were first met.
                if (line.Contains("measuring", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"the run finished its stepping after {reports} report(s) without being stopped");
                }

                // A report from the stepping, as distinct from the two lines about the solve.
                if (!line.Contains(" steps", StringComparison.Ordinal))
                {
                    return;
                }

                if (++reports == StopOn)
                {
                    stopping.Cancel();
                }

                if (reports > StopOn)
                {
                    throw new InvalidOperationException(
                        "the run reported its stepping again after it had been asked to stop");
                }
            }),
            stopping: stopping.Token));

        Assert.False(stopped.RunStored);
        Assert.Equal(StopOn, reports);
        Assert.Empty(Stored());

        Assert.True(File.Exists(checkpoint), "the stopped run left no checkpoint to say it had not finished");
        Assert.Contains("did not finish", File.ReadAllText(checkpoint), StringComparison.Ordinal);

        // The control: the same run, through the command a results request calls, unstopped.
        var whole = 0;

        var (run, _) = RunCommand.Execute(
            model,
            new ProjectLayout(_root),
            exportVtu: false,
            timestampUtc: DateTimeOffset.UtcNow,
            progress: new RunProgress(1e-9, line =>
            {
                if (line.Contains(" steps", StringComparison.Ordinal))
                {
                    whole++;
                }
            }));

        output.WriteLine($"stopped after {reports} reports; the whole run makes {whole}");

        Assert.NotNull(run);
        Assert.True(whole > 10 * StopOn, $"the whole run made only {whole} reports");
        Assert.Equal(2, Stored().Length);
        Assert.False(File.Exists(checkpoint), "the finished run left the stopped run's checkpoint behind");
    }

    /// <summary>A walk already stopped does nothing, not even read its model.</summary>
    /// <remarks>
    /// Shown with a model that is not there: a walk that looked at its token only after
    /// reading would fail to find the file instead.
    /// </remarks>
    [Fact]
    public void ARegimeWalkAlreadyStoppedReadsNothing()
    {
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        var heard = new List<string>();

        Assert.Throws<OperationCanceledException>(() => RegimeCommand.Execute(
            Path.Combine(_root, "models", "not-there.json"),
            announce: heard.Add,
            stopping: stopping.Token));

        Assert.Empty(heard);
    }

    /// <summary>
    /// A walk asked to stop while it solves is told the field is solved and flies nothing.
    /// </summary>
    /// <remarks>
    /// The solve cannot be interrupted, so the stop is heard when it ends - and what shows
    /// that is the flight never being announced. A walk that did not ask there would announce
    /// the flight and be stopped inside it instead.
    /// </remarks>
    [Fact]
    public void ARegimeWalkStoppedAsItSolvesDoesNotFly()
    {
        var model = Example("gas-flow-carry");

        using var stopping = new CancellationTokenSource();

        var heard = new List<string>();

        Assert.Throws<OperationCanceledException>(() => RegimeCommand.Execute(
            model,
            samples: 32,
            announce: line =>
            {
                heard.Add(line.Trim());

                if (line.Contains("solving the field", StringComparison.Ordinal))
                {
                    stopping.Cancel();
                }
            },
            stopping: stopping.Token));

        output.WriteLine(string.Join(" | ", heard));

        Assert.Equal(2, heard.Count);
        Assert.Contains("is solved", heard[1], StringComparison.Ordinal);
        Assert.DoesNotContain(heard, l => l.Contains("flying", StringComparison.Ordinal));
    }

    /// <summary>
    /// A walk asked to stop while it flies is stopped in flight: the path is never flown to
    /// its end, and no profile comes back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The flight is where a walk spends its time once the field is solved</b> - a
    /// collisional flight is a step per collision - and it reports to nobody, so the token is
    /// asked through the one thing the integrator evaluates at every step: the detector's
    /// stop function.
    /// </para>
    /// <para>
    /// The stop is asked for on the line that announces the flight, after which the walk asks
    /// nowhere but inside the flight. So a walk whose flights did not ask would fly both to
    /// the end, say so, and return a profile as though nobody had asked - which is what the
    /// control shows the same call doing with no stop.
    /// </para>
    /// </remarks>
    [Fact]
    public void ARegimeWalkStoppedAsItFliesIsStoppedInFlight()
    {
        var model = Example("gas-flow-carry");

        using var stopping = new CancellationTokenSource();

        var heard = new List<string>();

        Assert.Throws<OperationCanceledException>(() => RegimeCommand.Execute(
            model,
            samples: 32,
            announce: line =>
            {
                heard.Add(line.Trim());

                if (line.Contains("flying the path", StringComparison.Ordinal))
                {
                    stopping.Cancel();
                }
            },
            stopping: stopping.Token));

        output.WriteLine(string.Join(" | ", heard));

        Assert.Contains(heard, l => l.Contains("flying the path", StringComparison.Ordinal));
        Assert.DoesNotContain(heard, l => l.Contains("is flown", StringComparison.Ordinal));

        // The control: the same walk with a token nobody cancels flies to the end.
        using var never = new CancellationTokenSource();

        var whole = new List<string>();
        var profile = RegimeCommand.Execute(model, samples: 32, announce: whole.Add, stopping: never.Token);

        Assert.Contains(whole, l => l.Contains("is flown", StringComparison.Ordinal));
        Assert.NotEmpty(profile.Samples);
    }

    /// <summary>A walk that can be stopped and is not gives the profile it always gave.</summary>
    /// <remarks>
    /// The stop is asked through the flight's own stop function, which is the one place it
    /// could change an answer. It must not: same points, same numbers, to the bit.
    /// </remarks>
    [Fact]
    public void BeingStoppableChangesNoProfile()
    {
        var model = Example("gas-flow-carry");

        using var never = new CancellationTokenSource();

        var plain = RegimeCommand.Execute(model, samples: 32);
        var stoppable = RegimeCommand.Execute(model, samples: 32, stopping: never.Token);

        Assert.Equal(plain.Samples.Count, stoppable.Samples.Count);

        for (var i = 0; i < plain.Samples.Count; i++)
        {
            Assert.Equal(plain.Samples[i].TimeUs, stoppable.Samples[i].TimeUs);
            Assert.Equal(plain.Samples[i].PositionMm, stoppable.Samples[i].PositionMm);
            Assert.Equal(plain.Samples[i].SpeedMs, stoppable.Samples[i].SpeedMs);
            Assert.Equal(plain.Samples[i].Knudsen, stoppable.Samples[i].Knudsen);
        }
    }

    /// <summary>
    /// The second, coarser run of a density hears a stop while it steps, as the first does. It is an eighth of the run or
    /// less, which of a run of hours is not nothing.
    /// </summary>
    [Fact]
    public void TheCoarserRunOfADensityIsStoppedWhileItSteps()
    {
        var model = DriftTube();
        using var stopping = new CancellationTokenSource();
        var (again, after) = (false, 0);

        var stopped = Assert.Throws<ResultsStoppedException>(() => ResultsCommand.Execute(
            model,
            progress: new RunProgress(1e-9, line =>
            {
                if (line.Contains("stepping the density again", StringComparison.Ordinal))
                {
                    again = true;
                }
                else if (again && ++after == 2)
                {
                    stopping.Cancel();
                }
            }),
            stopping: stopping.Token));

        Assert.True(stopped.RunStored);
        Assert.Equal(2, after);
        Assert.NotEmpty(Stored());
    }

    /// <summary>A stop that comes between what the coarser run says is heard before the figures are given.</summary>
    [Fact]
    public void AStopAfterTheCoarserRunsLastReportIsHeard()
    {
        using var stopping = new CancellationTokenSource();
        var (again, after) = (false, 0);

        // An interval nothing reaches, so the second run says that it begins and that it has taken a
        // step, and no more. A stop is listened for before a line is passed on, so one asked for on
        // hearing the last of them is heard by nothing in the run.
        Assert.Throws<ResultsStoppedException>(() => ResultsCommand.Execute(
            DriftTube(),
            progress: new RunProgress(1e9, line =>
            {
                if (line.Contains("stepping the density again", StringComparison.Ordinal))
                {
                    again = true;
                }
                else if (again)
                {
                    after++;
                    stopping.Cancel();
                }
            }),
            stopping: stopping.Token));

        Assert.Equal(1, after);
    }
}
