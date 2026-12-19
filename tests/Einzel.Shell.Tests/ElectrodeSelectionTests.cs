using Einzel.Commands;
using Einzel.Core.Results;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>The electrode card's decisions, checked without a window.</summary>
public sealed class ElectrodeSelectionTests
{
    /// <summary>A click selects, a click on the background clears, and nothing is hidden by either.</summary>
    [Fact]
    public void AClickSelectsAndTheBackgroundClears()
    {
        var card = new ElectrodeSelection();
        card.Show(Scene(("plate", 100.0), ("lens", 200.0)));

        card.Click(Holding("lens", 200.0));

        Assert.Equal("lens", card.Selected?.Name);
        Assert.Null(card.HiddenText);

        card.Click(null);

        Assert.Null(card.Selected);
        Assert.Empty(card.Hidden);
    }

    /// <summary>Hiding hands the viewport a new set, deselects, and says what is missing until it is back.</summary>
    [Fact]
    public void HidingIsSaidForAsLongAsItLasts()
    {
        var card = new ElectrodeSelection();
        card.Show(Scene(("plate", 100.0), ("lens", 200.0)));

        var before = card.Hidden;
        card.Click(Holding("lens", 200.0));
        card.Hide();

        Assert.NotSame(before, card.Hidden);
        Assert.Empty(before);
        Assert.Equal(["lens"], card.Hidden);
        Assert.Null(card.Selected);
        Assert.Equal("1 hidden: lens", card.HiddenText);

        // Selecting something else does not stop the line being true.
        card.Click(Holding("plate", 100.0));
        Assert.Equal("1 hidden: lens", card.HiddenText);

        card.ShowAll();
        Assert.Empty(card.Hidden);
        Assert.Null(card.HiddenText);
    }

    /// <summary>One ring offers to hide its stack; a lone plate offers nothing of the kind.</summary>
    [Fact]
    public void ARingOffersToHideItsStack()
    {
        var card = new ElectrodeSelection();
        card.Show(Scene(("ring-0", 1.0), ("ring-1", 2.0), ("ring-2", 3.0), ("ring-3", 4.0), ("ring-10", 5.0), ("plate", 0.0)));

        card.Click(Holding("plate", 0.0));
        Assert.Null(card.GroupText);

        card.Click(Holding("ring-2", 3.0));
        Assert.Equal("Hide ring (all 5)", card.GroupText);

        card.HideGroup();
        Assert.Equal(["ring-0", "ring-1", "ring-10", "ring-2", "ring-3"], card.Hidden.Order(StringComparer.Ordinal));
        Assert.Equal("5 hidden: ring-0, ring-1, ring-2, ring-3 and 1 more", card.HiddenText);
    }

    /// <summary>
    /// After an edit the card shows what the electrode holds now and the hidden stay hidden; a
    /// name the model no longer has is forgotten, and another model starts with everything shown.
    /// </summary>
    [Fact]
    public void TheCardFollowsAnEdit()
    {
        var card = new ElectrodeSelection();
        card.Show(Scene(("plate", 100.0), ("lens", 200.0), ("cap", 0.0)));
        card.Click(Holding("plate", 100.0));
        card.Hide();
        card.Click(Holding("cap", 0.0));
        card.Hide();
        card.Click(Holding("lens", 200.0));

        card.Show(Scene(("plate", 100.0), ("lens", 350.0)));

        Assert.Equal(350.0, card.Selected?.States[0].HighestVolts);
        Assert.Equal(["plate"], card.Hidden);

        card.Show(null);

        Assert.Null(card.Selected);
        Assert.Empty(card.Hidden);
    }

    /// <summary>A hand that shakes is clicking; one that travels is dragging.</summary>
    [Theory]
    [InlineData(0.0, 0.0, true)]
    [InlineData(2.0, -2.0, true)]
    [InlineData(4.0, 0.0, false)]
    [InlineData(3.0, 3.0, false)]
    public void AClickIsAPressThatStaysPut(double across, double down, bool click) =>
        Assert.Equal(click, ViewportGestures.IsClick(100.0, 50.0, 100.0 + across, 50.0 + down));

    private static ElectrodeHolding Holding(string name, double volts) =>
        new(name, 0, Transparent: false, [new ElectrodeState(null, volts, volts, [])]);

    private static ViewportOutcome Scene(params (string Name, double Volts)[] electrodes) =>
        new(
            ModelPath: "probe.json",
            Trajectories: [],
            ProducesTrajectories: true,
            LowestEnergyEv: null,
            HighestEnergyEv: null,
            Conductors:
            [
                .. electrodes.Select(e => new ConductorSurface(
                    e.Name, e.Volts, 0.0, [0, 0, 0, 1, 0, 0, 0, 1, 0], [0, 0, 1, 0, 0, 1, 0, 0, 1], [0, 1, 2])
                {
                    Holding = Holding(e.Name, e.Volts),
                }),
            ],
            Equipotentials: [],
            LowestPotentialVolts: null,
            HighestPotentialVolts: null,
            Density: [],
            PeakDensityPerCubicMeter: null,
            DensityAtUs: null,
            Ends: null,
            Warnings: Array.Empty<ValidityWarning>());
}
