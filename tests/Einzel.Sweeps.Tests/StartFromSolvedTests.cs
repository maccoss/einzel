using System.Collections.Concurrent;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Fields.Solved;
using Einzel.Sweeps;

using Xunit.Abstractions;

namespace Einzel.Sweeps.Tests;

/// <summary>A tolerance sweep whose solves start from the ones it has done: the same answers for fewer cycles.</summary>
public sealed class StartFromSolvedTests(ITestOutputHelper output)
{
    private sealed record Flown(ToleranceStudyResult Result, IReadOnlyDictionary<(double Plate, double Volts), SolveReport> Solves)
    {
        public double[] Figures => [.. Result.Draws.Select(d => d.FigureOfMerit!.Value)];

        public int Cycles => Solves.Values.Sum(r => r.Cycles);
    }

    private static PerturbationChannel Channel(string name, double halfWidth, string unit) => new(name, Quantity.From(halfWidth, unit));

    /// <summary>The potential a third of the way across, in volts, of a grounded wall and a plate that moves.</summary>
    private Flown Sweep(
        bool startFromSolved, PerturbationChannel[] channels, bool oneAtATime = true, int parallelism = 4, ModelDocument? model = null)
    {
        var solves = new ConcurrentDictionary<(double, double), SolveReport>();

        double? Evaluate(CompiledModel compiled)
        {
            var solve = GeometryBuilder.SolveChannels(compiled.Fields[0].Solve!)[0];
            solves[(compiled.Parameters["plateX"].SiValue, compiled.Parameters["applied"].SiValue)] = solve.Report;

            return solve.Potential[13, solve.Potential.Grid.CountY / 2];
        }

        var result = ToleranceStudy.Run(
            model ?? SensitivityFieldTests.Model(), channels, Evaluate, draws: 12, seed: 5, oneAtATime,
            maxParallelism: parallelism, startFromSolved: startFromSolved);

        var flown = new Flown(result, solves);
        output.WriteLine($"started from solved {startFromSolved}: {flown.Cycles} cycles in {solves.Count} solves");

        return flown;
    }

    private static double Worst(Flown one, Flown other) => one.Figures.Zip(other.Figures, (a, b) => Math.Abs(a - b)).Max();

    [Fact]
    public void TheAnswersAreTheSameForFewerCycles()
    {
        PerturbationChannel[] channels = [Channel("plateX", 0.1, "mm"), Channel("applied", 20.0, "V")];
        var plain = Sweep(false, channels);
        var quick = Sweep(true, channels);

        output.WriteLine($"worst difference {Worst(plain, quick):E3} V of 1000");

        Assert.InRange(Worst(plain, quick), 0.0, 1e-4);
        Assert.True(quick.Cycles < 0.8 * plain.Cycles);

        // The model as declared is solved from nothing either way, to the bit.
        Assert.Equal(plain.Result.Nominal, quick.Result.Nominal);
        Assert.Equal(
            plain.Result.Sensitivity.Select(s => s.Parameter), quick.Result.Sensitivity.Select(s => s.Parameter));
        Assert.All(
            plain.Result.Sensitivity.Zip(quick.Result.Sensitivity), s => Assert.Equal(s.First.Swing, s.Second.Swing, 1e-4));

        Assert.DoesNotContain(plain.Solves.Values, r => r.Warnings.Any(w => w.Code == SolveStarts.Code));
        Assert.Equal(quick.Solves.Count - 1, quick.Solves.Values.Count(r => r.Warnings.Any(w => w.Code == SolveStarts.Code)));
    }

    /// <summary>A voltage's answer is a straight line, so what is learned of it leaves nothing to solve.</summary>
    [Fact]
    public void AVoltageIsLearnedOnce()
    {
        PerturbationChannel[] channels = [Channel("applied", 20.0, "V")];
        var learned = Sweep(true, channels);
        var untaught = Sweep(true, channels, oneAtATime: false);

        // Two ends and the nominal, and hardly a cycle for any draw.
        var draws = learned.Solves.Where(s => learned.Result.Draws.Any(d => d.Parameters["applied"].SiValue == s.Key.Volts)).ToList();
        Assert.Equal(12, draws.Count);
        Assert.All(draws, d => Assert.InRange(d.Value.Cycles, 0, 1));

        // With no attribution there is only the nominal to start from, which is still worth something.
        Assert.All(untaught.Solves.Where(s => s.Key.Volts != 1000.0), d => Assert.True(d.Value.Cycles > 1));
        Assert.InRange(Worst(learned, untaught), 0.0, 1e-4);
    }

    /// <summary>Where a draw starts is settled before any of them, so how many run at once changes nothing.</summary>
    [Fact]
    public void HowManyRunAtOnceChangesNoBit()
    {
        PerturbationChannel[] channels = [Channel("plateX", 0.1, "mm"), Channel("applied", 20.0, "V")];
        var one = Sweep(true, channels, parallelism: 1);
        var many = Sweep(true, channels, parallelism: 8);

        Assert.Equal(one.Figures, many.Figures);
        Assert.Equal(one.Result.Sensitivity, many.Result.Sensitivity);
    }

    /// <summary>A parameter that moves the mesh leaves nothing to start from, and its solves are the ones they were.</summary>
    [Fact]
    public void AMeshThatMovesIsSolvedFromNothing()
    {
        var model = SensitivityFieldTests.Model();
        var solve = model.Fields![0].Solve!;
        model = model with
        {
            Fields = [model.Fields[0] with { Solve = solve with { MaxX = new QuantityValue(0.0, "mm") { Expression = "plateX * 1.5" } } }],
        };

        PerturbationChannel[] channels = [Channel("plateX", 0.1, "mm")];
        var plain = Sweep(false, channels, model: model);
        var quick = Sweep(true, channels, model: model);

        Assert.Equal(plain.Figures, quick.Figures);
        Assert.DoesNotContain(quick.Solves.Values, r => r.Warnings.Any(w => w.Code == SolveStarts.Code));
    }
}
