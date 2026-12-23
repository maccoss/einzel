using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Sweeps;

namespace Einzel.Sweeps.Tests;

/// <summary>A search that looks over its whole range first, and one for a value, on functions whose answers are arithmetic.</summary>
public sealed class OptimizerLookTests
{
    private static ModelDocument Model(params (string Name, double Value)[] parameters) => new()
    {
        SchemaVersion = "0.2",
        Name = "surrogate",
        Parameters = parameters.ToDictionary(
            p => p.Name, p => new ParameterDocument { Value = p.Value, Unit = "1", Minimum = 0.0, Maximum = 10.0 }, StringComparer.Ordinal),
        Ion = new IonDocument { MassToCharge = new QuantityValue(500.0, "Da"), ChargeNumber = 1 },
        Source = new SourceDocument
        {
            Position = new VectorValue([0.0, 0.0, 0.0], "mm"),
            Direction = new DirectionValue([1.0, 0.0, 0.0]),
            AccelerationPotential = new QuantityValue(100.0, "V"),
        },
        Fields = [new FieldDocument { Type = "fieldFree" }],
        Detector = new DetectorDocument
        {
            PlanePoint = new VectorValue([100.0, 0.0, 0.0], "mm"),
            Normal = new DirectionValue([-1.0, 0.0, 0.0]),
        },
        Transport = new TransportDocument { MaximumFlightTime = new QuantityValue(1.0, "ms") },
    };

    private static OptimizationResult Search(
        Func<double, double?> of,
        OptimizationSettings settings,
        ObjectiveSense sense = ObjectiveSense.Maximize,
        double from = 1.0,
        Action<OptimizationTry>? tried = null,
        CancellationToken stopping = default) => Optimizer.Run(
            Model(("x", from)), [new DesignVariable("x")], m => of(m.Parameters.Parameters["x"].Value.SiValue), sense, settings: settings, tried: tried, stopping: stopping);

    private static double Of(Measured measured)
    {
        var (value, _, _, _) = measured;

        return value.SiValue;
    }

    private static readonly OptimizationSettings Looking = new() { Look = 11, MaximumEvaluations = 80, Restarts = 0 };

    /// <summary>Of two peaks the higher is found, though the model stands on the lower; without looking, the lower is.</summary>
    [Fact]
    public void TheHigherOfTwoPeaksIsFound()
    {
        static double? Peaks(double x) => Math.Exp(-Math.Pow(x - 1.3, 2.0)) + (2.0 * Math.Exp(-Math.Pow((x - 7.4) / 0.8, 2.0)));

        Assert.Equal(1.3, Of(Search(Peaks, Looking with { Look = 0 }).Best["x"]), 1e-2);

        var found = Search(Peaks, Looking);

        Assert.Equal(7.4, Of(found.Best["x"]), 1e-2);
        Assert.Equal(2.0, Of(found.Objective), 1e-3);
        Assert.True(found.Converged);

        // The model's own place, then the range from end to end, then the search.
        Assert.Equal(found.Evaluations, found.Tried.Count);
        Assert.Equal(1.0, found.Tried[0].Parameters["x"]);
        Assert.Equal(Enumerable.Range(0, 11).Select(k => (double)k), found.Tried.Skip(1).Take(11).Select(t => t.Parameters["x"]));
        Assert.All(found.Tried, t => Assert.Equal(Peaks(t.Parameters["x"]), t.FigureOfMerit));
        Assert.All(found.Tried.Skip(12), t => Assert.InRange(t.Parameters["x"], 6.0, 9.0));
    }

    /// <summary>However many are looked at together, the search is the same one.</summary>
    [Fact]
    public void TheAnswerDoesNotDependOnHowManyRunAtOnce()
    {
        static double? Bumpy(double x) => Math.Sin(3.0 * x) + (0.1 * x);

        var one = Search(Bumpy, Looking with { MaxParallelism = 1 });
        var many = Search(Bumpy, Looking with { MaxParallelism = 8 });

        Assert.Equal(one.Tried.Select(t => (t.Parameters["x"], t.FigureOfMerit)), many.Tried.Select(t => (t.Parameters["x"], t.FigureOfMerit)));
        Assert.Equal(Of(one.Best["x"]), Of(many.Best["x"]));
    }

    /// <summary>
    /// Where the figure is as good all along a stretch the middle of it is given, with the stretch as the
    /// interval; equal places with a peak between them are not a stretch, and the peak is climbed.
    /// </summary>
    [Fact]
    public void TheMiddleOfAFlatTopIsGiven()
    {
        // One at each of 3, 4, 5, 6 and 7, and falling away outside; and one alone at 0, which comes first.
        var flat = Search(x => x is >= 2.6 and <= 7.4 or 0.0 ? 1.0 : 0.2, Looking);

        Assert.Equal(5.0, Of(flat.Best["x"]));
        Assert.Equal((3.0, 7.0), (flat.Best["x"].Uncertainty.LowerSi, flat.Best["x"].Uncertainty.UpperSi));
        Assert.Contains(flat.Warnings, w => w.Code == "optimizer.flat");
        Assert.Equal(13, flat.Evaluations);

        var between = Search(x => -Math.Pow(x - 4.5, 2.0), Looking);

        Assert.Equal(4.5, Of(between.Best["x"]), 1e-6);
        Assert.DoesNotContain(between.Warnings, w => w.Code == "optimizer.flat");
    }

    /// <summary>A value is come as near to as the figure goes, from either side, and the figure reported is the figure.</summary>
    [Theory]
    [InlineData(20.0, 7.36806, false)] // the cube root of 400
    [InlineData(0.05, 1.0, false)]
    [InlineData(60.0, 10.0, true)]
    [InlineData(-1.0, 0.0, true)]
    public void ATargetIsComeNearTo(double target, double at, bool missed)
    {
        var found = Search(x => x * x * x / 20.0, Looking with { Target = target }, from: 4.0);

        Assert.Equal(at, Of(found.Best["x"]), 2e-3);
        Assert.Equal(at * at * at / 20.0, Of(found.Objective), 0.03);
        Assert.Equal(missed, found.Warnings.Any(w => w.Code == "optimizer.target-not-reached"));
        Assert.Equal(Of(found.Objective), found.History[^1].Objective);
    }

    /// <summary>
    /// The model's own value working in a window too narrow for the look to find is kept: a stretch that is equally
    /// bad is not a best one.
    /// </summary>
    [Fact]
    public void AStretchWorseThanTheModelItselfIsNotTheAnswer()
    {
        var found = Search(x => x is > 1.2 and < 1.4 ? 0.75 : 0.0, Looking, from: 1.3);

        Assert.Equal(1.3, Of(found.Best["x"]), 0.05);
        Assert.Equal(0.75, Of(found.Objective));
        Assert.DoesNotContain(found.Warnings, w => w.Code == "optimizer.flat");
    }

    /// <summary>Where every value tried is alike there is no best one, which is said, and the model's own is given.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void ValuesAllAlikeHaveNoBest(double everywhere)
    {
        var found = Search(_ => everywhere, Looking, from: 3.3);

        Assert.Equal(3.3, Of(found.Best["x"]), 1e-9);
        Assert.Contains(found.Warnings, w => w.Code == "optimizer.no-difference");
        Assert.DoesNotContain(found.Warnings, w => w.Code == "optimizer.flat");
        Assert.Equal((0.0, 10.0), (found.Best["x"].Uncertainty.LowerSi, found.Best["x"].Uncertainty.UpperSi));
    }

    /// <summary>
    /// Where the model's own value is outside the range it was not tried and is not what is given, which is the end nearest it;
    /// and nothing led to that end, so it is not said that the search was stopped there.
    /// </summary>
    [Theory]
    [InlineData(1.0, 4.0, false)]
    [InlineData(9.0, 6.0, false)]
    [InlineData(4.0, 4.0, true)]
    public void ValuesAllAlikeWithTheModelOutsideTheRangeGiveItsNearerEnd(double own, double given, bool inside)
    {
        var found = Optimizer.Run(
            Model(("x", own)),
            [new DesignVariable("x", Quantity.From(4.0, "1"), Quantity.From(6.0, "1"))],
            _ => 0.0,
            ObjectiveSense.Maximize,
            settings: Looking);
        var said = Assert.Single(found.Warnings, w => w.Code == "optimizer.no-difference").Message;

        Assert.Equal(given, Of(found.Best["x"]), 1e-9);
        Assert.Equal(inside, said.Contains("the model's own among them", StringComparison.Ordinal));
        Assert.Equal(!inside, said.Contains("the end of the range nearest the model's own is reported in x", StringComparison.Ordinal));
        Assert.DoesNotContain(found.Warnings, w => w.Code == "optimizer.optimum-at-bound");
    }

    /// <summary>
    /// A figure of a few microseconds is come as near to as one of a few units: how small it is in SI does not end the search
    /// early, and a value inside what was found is not said to be out of reach.
    /// </summary>
    [Theory]
    [InlineData(14e-6)]
    [InlineData(9e-6)]
    [InlineData(2e-6)]
    public void ASmallFigureIsAimedAtAsCloselyAsALargeOne(double target)
    {
        // A flight time against an accelerating voltage of a hundredth of the range to all of it.
        var settings = Looking with { Look = 15, MaximumEvaluations = 60, ParameterTolerance = 2e-4, ObjectiveTolerance = 1e-4, Target = target };
        var found = Search(x => 5e-6 / Math.Sqrt(0.1 + x), settings, ObjectiveSense.Minimize, from: 5.0);

        Assert.Equal(target, Of(found.Objective), 2e-3 * target);
        Assert.True(found.Converged, $"{found.Evaluations} tries");
        Assert.DoesNotContain(found.Warnings, w => w.Code == "optimizer.target-not-reached");

        // Known to lie between two of the places looked at, it takes a handful more to get there.
        Assert.InRange(found.Evaluations, 17, 30);
    }

    /// <summary>A value just under a flat top is on the slope beside it, and not the middle of the top for being nearest.</summary>
    [Theory]
    [InlineData(0.93, 4.65, false)]
    [InlineData(1.0, 7.5, true)]
    [InlineData(1.2, 7.5, true)]
    public void AValueJustUnderAFlatTopIsOnTheSlope(double target, double at, bool flat)
    {
        var found = Search(x => Math.Min(1.0, x / 5.0), Looking with { Target = target }, from: 9.0);

        // The top is seen from five and one seventh, so its middle is a little past seven and a half.
        Assert.Equal(at, Of(found.Best["x"]), flat ? 0.4 : 2e-3);
        Assert.Equal(flat, found.Warnings.Any(w => w.Code == "optimizer.flat"));
        Assert.Equal(target > 1.0, found.Warnings.Any(w => w.Code == "optimizer.target-not-reached"));
    }

    /// <summary>A figure that jumps past the value asked for is closed in on at the jump, and said not to give it.</summary>
    [Fact]
    public void AJumpPastTheTargetIsFound()
    {
        var found = Search(x => x < 6.21 ? 1.0 + (0.01 * x) : 3.0, Looking with { Target = 2.0, ParameterTolerance = 1e-4 }, from: 1.0);

        Assert.Equal(6.21, Of(found.Best["x"]), 2e-3);
        Assert.True(found.Converged, $"{found.Evaluations} tries");
        Assert.Contains(found.Warnings, w => w.Code == "optimizer.target-not-reached");
    }

    /// <summary>A model that gives nothing where it stands is searched all the same once its range is looked over, and a range with nothing in it is refused.</summary>
    [Fact]
    public void AModelThatDoesNotWorkWhereItStandsIsSearched()
    {
        var found = Search(x => x < 5.0 ? null : -Math.Pow(x - 7.7, 2.0), Looking);

        Assert.Equal(7.7, Of(found.Best["x"]), 1e-2);
        Assert.Null(found.Tried[0].FigureOfMerit);
        Assert.NotNull(found.Tried[0].Failure);

        var refused = Assert.Throws<EinzelException>(() => Search(_ => null, Looking));
        Assert.Contains("none of the 12 places", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>Two parameters are looked at in places that share no line, and the higher peak found.</summary>
    [Fact]
    public void TwoParametersAreLookedOver()
    {
        static double Peak(double x, double y, double a, double b, double high) => high * Math.Exp(-(Math.Pow(x - a, 2.0) + Math.Pow(y - b, 2.0)) / 3.0);

        var found = Optimizer.Run(
            Model(("x", 1.0), ("y", 1.0)),
            [new DesignVariable("x"), new DesignVariable("y")],
            m =>
            {
                var (x, y) = (m.Parameters.Parameters["x"].Value.SiValue, m.Parameters.Parameters["y"].Value.SiValue);
                return Peak(x, y, 1.0, 1.0, 1.0) + Peak(x, y, 8.0, 6.0, 3.0);
            },
            ObjectiveSense.Maximize,
            settings: Looking with { Look = 24, MaximumEvaluations = 200 });

        Assert.Equal(8.0, Of(found.Best["x"]), 1e-2);
        Assert.Equal(6.0, Of(found.Best["y"]), 1e-2);

        var looked = found.Tried.Skip(1).Take(24).ToList();
        Assert.Equal(24, looked.Select(t => t.Parameters["x"]).Distinct().Count());
        Assert.Equal(24, looked.Select(t => t.Parameters["y"]).Distinct().Count());
        Assert.Equal(5.0, looked[0].Parameters["x"], 12);
        Assert.Equal(10.0 / 3.0, looked[0].Parameters["y"], 12);
    }

    /// <summary>Each place is told of as it is done with, and one asked to stop stops there.</summary>
    [Fact]
    public void ItIsHeardAndCanBeStopped()
    {
        var told = new List<OptimizationTry>();
        var found = Search(x => -x * x, Looking, tried: told.Add);

        Assert.Equal(found.Evaluations, told.Count);

        using var stop = new CancellationTokenSource();
        told.Clear();

        Assert.ThrowsAny<OperationCanceledException>(() => Search(
            x => -Math.Pow(x - 3.3, 2.0),
            Looking,
            tried: t =>
            {
                told.Add(t);

                if (told.Count == 15)
                {
                    stop.Cancel();
                }
            },
            stopping: stop.Token));
        Assert.Equal(15, told.Count);
    }
}
