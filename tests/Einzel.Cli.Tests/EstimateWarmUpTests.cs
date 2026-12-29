using Einzel.Commands;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>What an estimate times is a solve and a flight as a study makes them, and not the compiling of either.</summary>
/// <remarks>
/// The first solves of a process run code the runtime has not optimized. Five repeats within a second never got past
/// that, and <c>linear-ion-trap-3d</c> was billed 32 s for a run of 5.
/// </remarks>
public sealed class EstimateWarmUpTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-estimate-warm-up", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string name, string text)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, text);

        return path;
    }

    private string Template(string name) => Write(name, Library.DeviceTemplates.Read(name));

    // Passes that take what they are told to, the last of them again and again, and no clock.
    private static Func<double> Taking(params double[] milliseconds)
    {
        var pass = 0;

        return () => milliseconds[Math.Min(pass++, milliseconds.Length - 1)];
    }

    private static readonly Action Nothing = () => { };

    /// <summary>A pilot is repeated past a plateau, and what the slow passes took over the settled ones is its warming up.</summary>
    /// <remarks>
    /// Two passes no faster than the first is where a sweep shared among threads waits for its optimized code, so stopping
    /// there gives ten times the figure.
    /// </remarks>
    [Fact]
    public void APilotIsRepeatedUntilItIsNoFaster()
    {
        var aside = 0;
        var timed = EstimateCommand.Settled(Taking(30, 20, 20), Taking(100, 100, 100, 10, 11, 12, 11), cold: true, () => aside++);

        Assert.Equal(10.0, timed.Milliseconds);
        Assert.Equal(10.0 + (3 * 90.0), timed.WarmUp, 9);
        Assert.Equal(0.1, timed.Spread, 9);
        Assert.True(timed.NoFaster);

        // After each of the three on the coarser mesh, and between the seven of the pilot.
        Assert.Equal(3 + 6, aside);
    }

    /// <summary>One pass in which the computer did something else is neither the warming up nor how firm the figure is.</summary>
    [Fact]
    public void OneSlowPassIsNotTheWorkDiffering()
    {
        var timed = EstimateCommand.Settled(Taking(20), Taking(10, 10, 150, 10), cold: true, Nothing);

        Assert.Equal(10.0, timed.Milliseconds);
        Assert.Equal(0.0, timed.Spread);
        Assert.Equal(0.0, timed.WarmUp);
    }

    /// <summary>A first pass over a second is not the only one: it is the pass that says least.</summary>
    [Fact]
    public void ASlowFirstPassIsNotTheFigure()
    {
        Assert.Equal(370.0, EstimateCommand.Settled(Taking(100), Taking(1020, 370), cold: true, Nothing).Milliseconds);

        // Warm, a pass that long has said what there is to say.
        Assert.Equal(1020.0, EstimateCommand.Settled(Taking(100), Taking(1020, 370), cold: false, Nothing).Milliseconds);
    }

    /// <summary>Code already warm is timed without standing aside for it, and nothing is billed for warming it.</summary>
    [Fact]
    public void WarmCodeIsNotWarmedAgain()
    {
        var timed = EstimateCommand.Settled(
            () => throw new InvalidOperationException("warmed again"), Taking(12, 10), cold: false, () => Assert.Fail("stood aside"));

        Assert.Equal(10.0, timed.Milliseconds);
        Assert.Equal(0.0, timed.WarmUp);
    }

    /// <summary>A mesh the warming solve cannot hold an electrode on does not stop the pilot from being timed.</summary>
    [Fact]
    public void AWarmingSolveThatIsRefusedLeavesThePilot()
    {
        var timed = EstimateCommand.Settled(
            () => throw new InvalidOperationException("too coarse, for a test"), Taking(5), cold: true, Nothing);

        Assert.Equal(5.0, timed.Milliseconds);
    }

    /// <summary>A way through the solver is warm once a pilot on it was no faster, and not because one was tried.</summary>
    /// <remarks>
    /// One flag for all volumes, set by the first pilot whatever it did, had the next element's compiling billed as its
    /// solve, at every evaluation of a study.
    /// </remarks>
    [Fact]
    public void AWayThroughTheSolverIsWarmOnceItHasSettled()
    {
        var path = "a test's, " + Guid.NewGuid().ToString("N");
        var warming = 0;

        double Warming()
        {
            warming++;
            return 1.0;
        }

        // Two passes of 2 s are over the budget.
        Assert.False(EstimateCommand.TimedOn(path, Warming, Taking(2000), Nothing).NoFaster);
        Assert.Equal(3, warming);

        Assert.True(EstimateCommand.TimedOn(path, Warming, Taking(10), Nothing).NoFaster);
        Assert.Equal(6, warming);

        EstimateCommand.TimedOn(path, Warming, Taking(10), Nothing);
        Assert.Equal(6, warming);

        EstimateCommand.TimedOn(path + ", another", Warming, Taking(10), Nothing);
        Assert.Equal(9, warming);
    }

    /// <summary>Solves that run different code are different ways through the solver.</summary>
    [Fact]
    public void ADifferentSolverIsADifferentWay()
    {
        static Core.Model.CompiledField Solved(string template) =>
            Core.Model.ModelValidator.Validate(Io.ModelJson.Parse(Library.DeviceTemplates.Read(template))).Model!
                .Fields.First(f => f.Solve is not null || f.Solve3D is not null);

        var volume = Solved("linear-ion-trap-3d");
        var plan = Fields.Solved.GeometryBuilder3D.Memory(Fields.Solved.Geometry3D.Of(volume.Solve3D!));

        var ways = new[]
        {
            EstimateCommand.SolverPath(volume, plan),
            EstimateCommand.SolverPath(volume, plan with { Galerkin = !plan.Galerkin }),
            EstimateCommand.SolverPath(Solved("einzel-lens"), null),
            EstimateCommand.SolverPath(Solved("quadrupole"), null),
        };

        output.WriteLine(string.Join("; ", ways));
        Assert.Equal(4, ways.Distinct().Count());
    }

    /// <summary>Each solved element is billed what it was timed at, and not what the first was.</summary>
    [Fact]
    public void EachElementIsTimedByItself()
    {
        using (EstimateCommand.RatesForTest(index => index == 1 ? null : 5.0 - index))
        {
            var costed = EstimateCommand.Execute(Template("linear-ion-trap-3d"), threshold: 1e12);

            // The second could not be timed, and is billed as the dearest that was.
            Assert.Equal([5.0, 5.0, 3.0], costed.Elements.Select(e => Math.Round(e.Seconds / (e.NodeCount / 1e6), 9)));
            Assert.Contains("the dearest of the 3, each timed by itself", costed.Basis, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Where a rate was not timed on the element, the solve at the declared mesh is charged a rate a channel before an estimate
    /// decides to make it; a rate that was timed has the channels in it.
    /// </summary>
    [Fact]
    public void AnUntimedDeclaredSolveIsChargedItsChannels()
    {
        var path = Template("ion-funnel");
        var work = EstimateCommand.SolveWork(Core.Model.ModelValidator.Validate(Io.ModelJson.Parse(File.ReadAllText(path))).Model!);
        var failed = new EstimateCommand.Pilot(0.0, "not measured, for a test", false, 0.0);

        bool Flown(double? rate)
        {
            var asked = new System.Collections.Concurrent.ConcurrentBag<double>();

            // Between one channel at the documented rate and the funnel's two.
            using (EstimateCommand.RatesForTest(_ => rate))
            using (EstimateCommand.DeclaredPilotSolveBudgetForTest(0.75 * work))
            using (EstimateCommand.PilotsForTestBy(coarsening =>
            {
                asked.Add(coarsening);
                return failed;
            }))
            {
                EstimateCommand.Execute(path, threshold: 1e12);
            }

            return asked.Contains(1.0);
        }

        Assert.False(Flown(null));
        Assert.True(Flown(13.0));
    }

    /// <summary>A run is billed the warming up once, and says so; a study is billed it once and not at each evaluation.</summary>
    [Fact]
    public void WarmingUpIsBilledOnce()
    {
        const double WarmUp = 1000.0;

        var model = Template("quadrupole");
        var study = Write("study", """
            { "schemaVersion": "0.1", "name": "warm", "model": "quadrupole.json", "figureOfMerit": "flightTime",
              "scan": { "parameter": "inscribedRadius", "from": 4.9, "to": 5.1, "unit": "mm", "points": 3 } }
            """);

        using (EstimateCommand.WarmUpForTest(WarmUp))
        {
            var run = EstimateCommand.Execute(model, threshold: 1e12);
            var solves = run.Elements.Sum(e => e.Seconds);

            Assert.Equal(WarmUp, run.WarmUpSeconds);
            Assert.Equal(WarmUp + solves + (run.FlightsBilled * run.TrajectorySeconds) + run.MeshCompanionSeconds, run.Seconds, 9);
            Assert.Contains("that is paid once and it is in the total", run.Basis, StringComparison.Ordinal);

            var costed = EstimateCommand.ForStudy(study, calibrate: true, threshold: 1e12);

            Assert.InRange(costed.Study!.SecondsPerEvaluation, 0.0, 0.1 * WarmUp);
            Assert.Equal(WarmUp + (costed.Study.ElapsedEvaluations * costed.Study.SecondsPerEvaluation), costed.Seconds, 9);
            Assert.Contains("compiling the solver's code is, once", costed.Basis, StringComparison.Ordinal);
        }
    }

    /// <summary>A run flies the ladder its flight time's interval comes from, and is billed it.</summary>
    [Fact]
    public void ARunIsBilledItsLadder()
    {
        using (EstimateCommand.PilotsForTestBy(_ => new EstimateCommand.Pilot(1.0, "a second, for a test", true, 1e-6) { Ladder = 7.0, Finest = 4.0 }))
        {
            var run = EstimateCommand.Execute(Template("quadrupole"), threshold: 1e12);

            Assert.Equal(7.0, run.FlightsBilled);

            // The companion's one flight is at the ladder's finest tolerance.
            Assert.InRange(run.MeshCompanionSeconds, 4.0, 6.0);
            Assert.InRange(run.Seconds - run.WarmUpSeconds, 11.0, 14.0);

            // A study's flight time is read off the same ladder, once: the run's is taken out before it is put in.
            var study = Write("ladder", """
                { "schemaVersion": "0.1", "name": "ladder", "model": "quadrupole.json", "figureOfMerit": "flightTime",
                  "scan": { "parameter": "inscribedRadius", "from": 4.9, "to": 5.1, "unit": "mm", "points": 3 } }
                """);
            var costed = EstimateCommand.ForStudy(study, calibrate: true, threshold: 1e12);

            Assert.Equal(7.0, costed.Study!.FlightsBilled);
            Assert.InRange(costed.Study.SecondsPerEvaluation, 7.0, 9.0);
        }
    }

    /// <summary>The part of a run that is named as taking the time has the warming up with the solving it is of.</summary>
    [Fact]
    public void TheWarmingUpIsSaidAsSolving()
    {
        var run = EstimateCommand.Execute(Template("quadrupole")) with { Seconds = 10.0, WarmUpSeconds = 9.0 };

        Assert.Contains("Most of that is solving the field.", EstimateCommand.Say(run), StringComparison.Ordinal);
    }

    /// <summary>What the ladder's tighter flights cost is counted and not taken from the step controller's exponent.</summary>
    /// <remarks>
    /// The rods' field is on a mesh, which holds the ion's step for part of its flight whatever the tolerance: the three
    /// flights take 133, 176 and 213 steps, 3.9 of the first where the exponent says 5.1.
    /// </remarks>
    [Fact]
    public void TheLadderIsCounted()
    {
        var run = EstimateCommand.Execute(Template("quadrupole"));

        output.WriteLine($"billed as {run.FlightsBilled:F2} flights, against {EstimateCommand.LadderFlights:F2} by the exponent");

        Assert.InRange(EstimateCommand.LadderFlights, 5.09, 5.10);
        Assert.InRange(run.FlightsBilled, 3.0, 4.5);
    }
}
