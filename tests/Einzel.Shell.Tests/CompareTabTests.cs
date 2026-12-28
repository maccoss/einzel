using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What a run would cost, and a model worked out both ways, without a window.</summary>
public sealed class CompareTabTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-compare-tab", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ShellSession Session(string flag, string name)
    {
        var path = Path.Combine(_root, name + ".json");
        Directory.CreateDirectory(_root);
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, flag, name]));

        return new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
    }

    private static ComparisonOutcome Said(double? apart, double? errors) => new()
    {
        ModelPath = "m", ModelHash = "h", PressureMbar = 0.005, InOverlapBand = true, Ions = 60, TrajectoryTransitUs = 200.0,
        TrajectoryStandardErrorUs = 1.0, TrajectoryTransmission = 1.0, DiffusionTransmission = 0.5, DiffusionTransitUs = 201.0,
        DifferenceUs = apart, RelativeDifference = apart / 200.0, StandardErrors = errors, Warnings = [],
    };

    /// <summary>A drift tube is the same worked out both ways, its warnings come with it, and the journal's line is the command.</summary>
    [Fact]
    public async Task ADriftTubeIsWorkedOutBothWays()
    {
        var session = Session("--from-example", "drift-tube-diffusion");
        var compare = new CompareViewModel();
        var doing = new List<string>();

        Assert.True(await compare.ShowAsync(session.CompareAsync(CompareViewModel.Ions("40", out _)!.Value, line => { lock (doing) { doing.Add(line); } })));

        Assert.EndsWith(" --ions 40", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Equal(["40 single ions", "a spreading density"], compare.Rows.Select(r => r.How));
        Assert.Contains("\u00b1", compare.Rows[0].Took, StringComparison.Ordinal);
        Assert.All(compare.Rows, r => Assert.Equal("100% arrived", r.Arrived));
        Assert.Contains(compare.Warnings, w => w.Detail.Contains("regime.comparison-outside-band", StringComparison.Ordinal));
        Assert.Contains("us apart", compare.Status, StringComparison.Ordinal);
        Assert.Contains("flying ion 40 of 40", doing);

        // A stop leaves what was found before it.
        using var stop = new CancellationTokenSource();
        var again = session.CompareAsync(100_000, _ => stop.Cancel(), stop.Token);

        Assert.False(await compare.ShowAsync(again));
        Assert.True(compare.Stopped);
        Assert.Equal(2, compare.Rows.Count);
        Assert.Contains("earlier comparison is still shown", compare.Status, StringComparison.Ordinal);
    }

    /// <summary>A stop asked for while the density is followed is heard there, and not at its end.</summary>
    [Fact]
    public void AStopIsHeardByTheDensity()
    {
        var session = Session("--from-example", "drift-tube-diffusion");
        using var stop = new CancellationTokenSource();
        var after = new List<string>();

        Assert.Throws<OperationCanceledException>(() => ModeComparison.Execute(
            session.Journal.ModelPath,
            2,
            line =>
            {
                if (stop.IsCancellationRequested)
                {
                    after.Add(line);
                }

                if (line == "flying ion 2 of 2")
                {
                    stop.Cancel();
                }
            },
            stop.Token));

        Assert.Empty(after);
    }

    /// <summary>A model in vacuum is refused in words, with the rows of an earlier one gone.</summary>
    [Fact]
    public async Task AVacuumHasNothingToCompare()
    {
        var compare = new CompareViewModel();
        compare.Rows.Add(new CompareRow("a", "b", "c"));

        Assert.False(await compare.ShowAsync(Session("--from-template", "einzel-lens").CompareAsync(60)));
        Assert.Empty(compare.Rows);
        Assert.False(compare.Stopped);
        Assert.Contains("nothing to compare in vacuum", compare.Status, StringComparison.Ordinal);
    }

    /// <summary>Only a number of ions that has a scatter is flown.</summary>
    /// <param name="typed">What was typed.</param>
    /// <param name="read">What it is read as.</param>
    [Theory]
    [InlineData("2", 2)]
    [InlineData("1000000", 1_000_000)]
    [InlineData("1", null)]
    [InlineData("1000001", null)]
    [InlineData("sixty", null)]
    [InlineData("-60", null)]
    [InlineData(null, null)]
    public void TheNumberOfIonsIsRead(string? typed, int? read)
    {
        Assert.Equal(read, CompareViewModel.Ions(typed, out var wanted));
        Assert.Equal(read is null, wanted?.Contains("from 2 to 1000000", StringComparison.Ordinal) == true);
    }

    /// <summary>A difference is put down to the number of ions flown only where that explains it.</summary>
    [Fact]
    public void ADifferenceIsSaidForWhatItIs()
    {
        Assert.EndsWith("no more than 60 ions can tell apart.", ModeComparison.Say(Said(1.0, 1.9)), StringComparison.Ordinal);
        Assert.EndsWith("more than the scatter of 60 ions explains.", ModeComparison.Say(Said(1.0, 2.1)), StringComparison.Ordinal);
        Assert.Equal("The two are 1 us apart (0.5%).", ModeComparison.Say(Said(1.0, null)));
        Assert.Equal("The two are 1570 us apart (790%).", ModeComparison.Say(Said(1571.0, null)));
        Assert.Contains("cannot be compared", ModeComparison.Say(Said(null, null)), StringComparison.Ordinal);
    }

    /// <summary>A field that solved is said to have, with its mesh; one that did not is said first; and a formula has nothing to solve.</summary>
    [Fact]
    public async Task HowTheFieldSolvedIsSaidInWords()
    {
        var session = Session("--from-template", "quadrupole-rf");
        var solved = await session.SolveAsync();
        var element = solved.Elements[0];

        Assert.StartsWith("einzel solve ", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Equal(
            [
                "The field is solved: it settled, and nowhere is it beyond what the electrodes hold.",
                $"A mesh of {element.Nodes[0]} x {element.Nodes[1]} points, {element.SpacingMm[0]:G3} x {element.SpacingMm[1]:G3} mm apart.",
                "Whether that is fine enough, only a finer one can say: make the cells half the size, and the figures should hardly move.",
            ],
            SolveCommand.Say(solved));

        // Two patterns of one field share a mesh, and a second field has its own.
        var two = SolveCommand.Say(solved with
        {
            Elements = [element, element with { Channel = 1, Converged = false, RelativeResidual = 0.25, Cycles = 40 }, element with { Index = 1, Nodes = [9, 9, 17], SpacingMm = [1.0, 1.0, 0.5] }],
        });
        Assert.Equal("The field of element 1 did not settle: 0.25 of the first error is left after 40 cycles. Do not rely on a run of it.", two[0]);
        Assert.StartsWith("Element 1: a mesh of ", two[1], StringComparison.Ordinal);
        Assert.Equal("Element 2: a mesh of 9 x 9 x 17 points, 1 x 1 x 0.5 mm apart.", two[2]);
        Assert.Equal(4, two.Count);

        var beyond = SolveCommand.Say(solved with
        {
            Warnings = [new Einzel.Core.Results.ValidityWarning(Einzel.Fields.Solved.MaximumPrinciple.Code, "beyond", Einzel.Core.Results.WarningSeverity.ValidityViolation)],
        });
        Assert.StartsWith("The field is beyond what the electrodes hold", beyond[0], StringComparison.Ordinal);

        // A mesh with nodes where two conductors touch settles, and that is not all there is to say of it.
        var shared = SolveCommand.Say(solved with
        {
            Warnings = [new Einzel.Core.Results.ValidityWarning("mesh.node-on-shared-face", "77 mesh nodes", Einzel.Core.Results.WarningSeverity.Qualified)],
        });
        Assert.StartsWith("The field is solved", shared[0], StringComparison.Ordinal);
        Assert.Equal(WarningWords.Of("mesh.node-on-shared-face")!.Text, shared[1]);

        var formula = Session("--from-example", "free-flight");
        var refused = await Assert.ThrowsAsync<Einzel.Core.Errors.EinzelException>(formula.SolveAsync);
        Assert.Contains("no field to solve", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>What a run costs is said with which part of it takes the time, and what was not timed is not left out quietly.</summary>
    [Fact]
    public async Task ACostIsSaidInWords()
    {
        var session = Session("--from-template", "quadrupole-rf");

        // How far this computer's own timings came apart is not the same twice.
        var estimate = await session.EstimateAsync() with { PilotSpread = 0.0 };

        Assert.StartsWith("einzel estimate ", session.Actions[^1].Command, StringComparison.Ordinal);

        var element = estimate.Elements[0] with { Seconds = 90.0 };

        Assert.Equal(
            "A run takes about 2 min here, and 3.0 MiB of memory, or up to 85.5 MiB if this computer has it to spare. Most of that is solving the field.",
            EstimateCommand.Say(estimate with { Seconds = 100.0, MemoryMiB = 3.0, Elements = [element], TrajectoryMeasured = true }));
        Assert.EndsWith(
            "Most of that is following the ions.",
            EstimateCommand.Say(estimate with { Seconds = 200.0, Elements = [element], TrajectoryMeasured = true }),
            StringComparison.Ordinal);
        Assert.StartsWith("A run takes less than a second", EstimateCommand.Say(estimate with { Seconds = 0.9, TrajectoryMeasured = true }), StringComparison.Ordinal);
        Assert.StartsWith(
            "A run takes longer than 0 s, and how much longer is not known", EstimateCommand.Say(estimate with { Seconds = 0.1, TrajectoryMeasured = false }), StringComparison.Ordinal);
    }

    /// <summary>A comparison of the model before an edit goes on being said to be, whatever is asked for after it.</summary>
    [Fact]
    public async Task AnEditDatesAComparisonUntilAnotherIsMade()
    {
        var compare = new CompareViewModel();
        compare.Edited();
        Assert.False(compare.IsDated);

        Assert.True(await compare.ShowAsync(Task.FromResult(Said(1.0, null) with { TrajectoryTransitUs = 123_456.0, TrajectoryStandardErrorUs = 1234.0 })));
        Assert.False(compare.IsDated);
        Assert.Equal("123460 \u00b1 1200 us", compare.Rows[0].Took);

        compare.Edited();
        Assert.True(compare.IsDated);

        // Neither a stop nor a number that is not one makes it any newer, or says anything else of it.
        Assert.Null(CompareViewModel.Ions("many", out _));
        Assert.Equal(ModeComparison.Say(Said(1.0, null)), compare.Status);
        Assert.False(await compare.ShowAsync(Task.FromCanceled<ComparisonOutcome>(new CancellationToken(canceled: true))));
        Assert.True(compare.IsDated);

        // One begun before an edit and finished after it is of the model before.
        var under = new TaskCompletionSource<ComparisonOutcome>();
        var showing = compare.ShowAsync(under.Task);
        compare.Edited();
        under.SetResult(Said(2.0, null));
        Assert.True(await showing);
        Assert.True(compare.IsDated);

        Assert.True(await compare.ShowAsync(Task.FromResult(Said(1.0, null))));
        Assert.False(compare.IsDated);
    }
}
