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

    /// <summary>A pilot is repeated past a plateau, and what the slow passes took over the settled ones is its warming up.</summary>
    /// <remarks>
    /// The passes are 100, 100, 100 and then 10 ms. Two passes no faster than the first is where a sweep shared among
    /// threads waits for its optimized code, so stopping there gives ten times the figure.
    /// </remarks>
    [Fact]
    public void APilotIsRepeatedUntilItIsNoFaster()
    {
        var passes = 0;
        var warming = 0;

        var (milliseconds, warmUp, spread) = EstimateCommand.Settled(
            () => warming++, () => Thread.Sleep(passes++ < 3 ? 100 : 10), cold: true);

        output.WriteLine($"{passes} passes: {milliseconds:F1} ms, {warmUp:F0} ms warming up, spreading {spread:P0}");

        Assert.Equal(3, warming);
        Assert.InRange(milliseconds, 9.0, 60.0);
        Assert.InRange(warmUp, 3 * 40.0, 1000.0);

        // The three slow passes are in the warming up and not in how firm the figure is: ten times the settled ones.
        Assert.InRange(spread, 0.0, 5.0);
    }

    /// <summary>Code already warm is timed without standing aside for it, and nothing is billed for warming it.</summary>
    [Fact]
    public void WarmCodeIsNotWarmedAgain()
    {
        var warming = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var (_, warmUp, _) = EstimateCommand.Settled(() => warming++, () => { }, cold: false);

        Assert.Equal(0, warming);
        Assert.Equal(0.0, warmUp);
        Assert.True(clock.ElapsedMilliseconds < 1000, $"{clock.ElapsedMilliseconds} ms to time nothing");
    }

    /// <summary>A mesh the warming solve cannot hold an electrode on does not stop the pilot from being timed.</summary>
    [Fact]
    public void AWarmingSolveThatIsRefusedLeavesThePilot()
    {
        var (milliseconds, _, _) = EstimateCommand.Settled(
            () => throw new InvalidOperationException("too coarse, for a test"), () => Thread.Sleep(5), cold: true);

        Assert.InRange(milliseconds, 4.0, 60.0);
    }

    /// <summary>Each solved element is billed what it was timed at, and not what the first was.</summary>
    [Fact]
    public void EachElementIsTimedByItself()
    {
        var costed = EstimateCommand.Execute(Template("linear-ion-trap-3d"));
        var rates = costed.Elements.Select(e => e.Seconds / (e.NodeCount / 1e6)).ToList();

        output.WriteLine(string.Join(", ", rates.Select(r => $"{r:F2} s per million nodes")));

        // The first is driven through more solves than the other two and holds the dynodes: about twice their rate.
        Assert.Equal(3, rates.Count);
        Assert.True(rates[0] > 1.2 * rates[1] && rates[0] > 1.2 * rates[2], "the first element is the dear one");
        Assert.Contains("the dearest of the 3, each timed by itself", costed.Basis, StringComparison.Ordinal);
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
