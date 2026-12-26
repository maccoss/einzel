using Einzel.Compute;
using Einzel.Fields.Solved;

using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A volume solve with its finest level on a graphics card gives the processor's answer to the last
/// bit (CMP-1), and one whose card is missing or fails gives it too.
/// </summary>
/// <remarks>
/// <b>Run on a stand-in where there is no card.</b> ILGPU compiles the same kernels for the
/// processor, so a build server checks their arithmetic and their indexing; what it cannot check is
/// a driver's compiler, which is what a machine with a card adds here and what every process checks
/// for itself before it uses one.
/// </remarks>
public sealed class CardSolveTests(ITestOutputHelper output)
{
    /// <summary>The kernels run on the processor, and on this machine's card if it has one.</summary>
    public static TheoryData<string> Cards => ["stand-in", "card"];

    [Theory]
    [MemberData(nameof(Cards))]
    public void EitherHierarchyGivesTheProcessorsBits(string which)
    {
        if (Card(which) is not { } card)
        {
            return;
        }

        foreach (var galerkin in new[] { false, true })
        {
            foreach (var sourced in new[] { false, true })
            {
                var mask = CardCheck.Mesh();
                var source = sourced ? CardCheck.Source(mask.Grid) : null;

                var (expected, reference) = On(null, () => PoissonSolver3D.Solve(mask, 1e-9, source: source, galerkin: galerkin));
                var (actual, report) = On(card, () => PoissonSolver3D.Solve(mask, 1e-9, source: source, galerkin: galerkin));

                output.WriteLine($"{which}, Galerkin {galerkin}, source {sourced}: {report.Cycles} cycles, {report.FinalResidual:R}");

                Assert.Null(reference.Device);
                Assert.Equal(card.Name, report.Device);
                Assert.True(CardCheck.Same(expected.Values, actual.Values));

                // Everything the solve says of itself, the norms among it, but where it ran.
                Assert.Equal(Said(reference), Said(report));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void AMeshThatCannotBeCoarsenedIsRelaxedToTheSameBits(string which)
    {
        if (Card(which) is not { } card)
        {
            return;
        }

        // An even number of nodes along one axis: no coarser grid, so all the work is on the finest.
        var grid = new Grid3D(0.0, 0.0, 0.0, 1e-3, 1e-3, 1.3e-3, 12, 9, 10);
        var mask = new DirichletMask3D(grid) { LowerX = EdgeCondition.Neumann };

        mask.Fix(5, 4, 4, 100.0);
        mask.Fix(6, 4, 4, -30.0);

        var (expected, reference) = On(null, () => PoissonSolver3D.Solve(mask, 1e-8, 3));
        var (actual, report) = On(card, () => PoissonSolver3D.Solve(mask, 1e-8, 3));

        Assert.Equal(card.Name, report.Device);
        Assert.Equal(grid.NodeCount, (int)report.CoarsestNodes);
        Assert.True(CardCheck.Same(expected.Values, actual.Values));
        Assert.Equal(Said(reference), Said(report));
    }

    [Fact]
    public void ACardIsNotLookedForUnlessTheMeshIsLargeEnough()
    {
        using var card = new Disposing(GraphicsCard.StandIn());

        var mask = CardCheck.Mesh();

        CardSolve.ForTest.Value = new CardSolve.Forced(card.Value, mask.Grid.NodeCount + 1);

        Assert.Null(PoissonSolver3D.Solve(mask, 1e-3).Report.Device);

        CardSolve.ForTest.Value = new CardSolve.Forced(card.Value, mask.Grid.NodeCount);

        Assert.NotNull(PoissonSolver3D.Solve(mask, 1e-3).Report.Device);
    }

    [Fact]
    public async Task ASolveThatFindsTheCardTakenRunsOnTheProcessor()
    {
        var card = GraphicsCard.StandIn();
        var mask = CardCheck.Mesh();

        using (card.TryTake())
        {
            var report = await Task.Run(() => On(card, () => PoissonSolver3D.Solve(mask, 1e-3)).Report);

            Assert.Null(report.Device);
        }

        Assert.NotNull(On(card, () => PoissonSolver3D.Solve(mask, 1e-3)).Report.Device);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(40)]
    public void ACardThatFailsPartOfTheWayLeavesTheProcessorsAnswer(int after)
    {
        var card = GraphicsCard.StandIn();
        var mask = CardCheck.Mesh();

        var (expected, reference) = On(null, () => PoissonSolver3D.Solve(mask, 1e-9));

        card.FailAfterForTest = after;

        var (actual, report) = On(card, () => PoissonSolver3D.Solve(mask, 1e-9));

        Assert.Null(report.Device);
        Assert.Contains("it failed while", card.Refusal, StringComparison.Ordinal);
        Assert.True(CardCheck.Same(expected.Values, actual.Values));
        Assert.Equal(Said(reference), Said(report));

        // And is not asked again.
        card.FailAfterForTest = null;
        Assert.Null(On(card, () => PoissonSolver3D.Solve(mask, 1e-3)).Report.Device);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACardThatFailsBeforeASolveStartsLeavesTheProcessorsAnswerAndIsGivenBack(bool taking)
    {
        var card = GraphicsCard.StandIn();
        var mask = CardCheck.Mesh();

        // A solve on it first: what fails is a card that worked, as after a driver is reset.
        Assert.NotNull(On(card, () => PoissonSolver3D.Solve(mask, 1e-3)).Report.Device);

        var (expected, reference) = On(null, () => PoissonSolver3D.Solve(mask, 1e-9));

        card.FailTakingForTest = taking;
        card.FailMemoryForTest = !taking;

        var (actual, report) = On(card, () => PoissonSolver3D.Solve(mask, 1e-9));

        Assert.Null(report.Device);
        Assert.Contains(
            taking ? "it failed while being taken" : "it failed while saying how much memory",
            card.Refusal,
            StringComparison.Ordinal);
        Assert.True(CardCheck.Same(expected.Values, actual.Values));
        Assert.Equal(Said(reference), Said(report));

        // Refused, and not also left looking busy.
        card.FailTakingForTest = false;

        using var again = card.TryTake();

        Assert.NotNull(again);
    }

    [Fact]
    public void TheCheckPassesTheKernelsAndCatchesOneThatRoundsOnce()
    {
        Assert.Null(CardCheck.Difference(GraphicsCard.StandIn()));

        var contracting = GraphicsCard.StandIn();

        contracting.DisturbForTest = true;

        Assert.Equal("its arithmetic differs from the processor's", CardCheck.Difference(contracting));
    }

    [Fact]
    public void WhateverThisMachineHasIsListedWithAReasonOrUsed()
    {
        foreach (var device in GraphicsCard.Devices)
        {
            output.WriteLine($"{device.Name} through {device.Through}, {device.MemoryBytes >> 20} MiB: {device.Refusal ?? "used"}");
        }

        Assert.Equal(GraphicsCard.Preferred is null ? 0 : 1, GraphicsCard.Devices.Count(device => device.Refusal is null));
    }

    /// <summary>
    /// The one asked for, or null where this machine has no card. A card that is there and refused
    /// is a failure and not an absence: the first version of these tests returned early for both,
    /// and passed while the card's arithmetic was wrong.
    /// </summary>
    private GraphicsCard? Card(string which)
    {
        if (which != "card")
        {
            return GraphicsCard.StandIn();
        }

        var card = CardSolve.Usable();

        output.WriteLine(card is null ? "no card on this machine: nothing checked here" : $"on {card.Name}");
        Assert.True(card is not null || !CardSolve.Allowed || GraphicsCard.Preferred is null, GraphicsCard.Preferred?.Refusal);

        return card;
    }

    private static T On<T>(GraphicsCard? card, Func<T> solve)
    {
        var before = CardSolve.ForTest.Value;

        CardSolve.ForTest.Value = new CardSolve.Forced(card);

        try
        {
            return solve();
        }
        finally
        {
            CardSolve.ForTest.Value = before;
        }
    }

    private static string Said(SolveReport report) => (report with { Device = null, Warnings = [] }).ToString();

    private sealed class Disposing(GraphicsCard card) : IDisposable
    {
        public GraphicsCard Value { get; } = card;

        public void Dispose() => CardSolve.ForTest.Value = null;
    }
}
