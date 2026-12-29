using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>Which side of the picture a card stands on.</summary>
public sealed class CardSideTests
{
    private static IReadOnlyList<IReadOnlyList<double>> Box(double x0, double y0, double x1, double y1) =>
        [[x0, y0, x1, y0, x1, y1, x0, y1, x0, y0]];

    private static bool At(CardSide side, object? about, IReadOnlyList<IReadOnlyList<double>> outline, bool taken = false) =>
        side.For(about, outline, 300.0, 400.0, 900.0, taken);

    /// <summary>It goes to the right for a thing it would cover on the left, and back for one it would cover there.</summary>
    [Fact]
    public void ItStandsWhereItCoversLeast()
    {
        var side = new CardSide();

        Assert.False(At(side, "a", Box(400, 100, 500, 200)));
        Assert.True(At(side, "b", Box(250, 100, 500, 200)));

        // Clear of both sides it stays where it is.
        Assert.True(At(side, "c", Box(400, 100, 500, 200)));
        Assert.False(At(side, "d", Box(550, 100, 700, 200)));

        // Below the card is not under it.
        Assert.False(At(side, "e", Box(50, 450, 200, 500)));

        // Under both, it is the side with less of it.
        Assert.True(At(side, "f", Box(0, 100, 650, 200)));
        Assert.False(At(side, "g", Box(250, 100, 900, 200)));
    }

    /// <summary>It stays while it is about the same thing, wherever that goes, and with nothing selected.</summary>
    [Fact]
    public void ItStaysPut()
    {
        var side = new CardSide();

        Assert.True(At(side, ("rod", 0, false), Box(100, 100, 200, 200)));
        Assert.True(At(side, ("rod", 0, false), Box(700, 100, 800, 200)));
        Assert.True(At(side, null, []));

        // Moving it makes the card taller, which is looked at afresh.
        Assert.False(At(side, ("rod", 0, true), Box(700, 100, 800, 200)));
    }

    /// <summary>The form an electrode is added with stands on the right, so the cards do not; once it is gone they are free to.</summary>
    [Fact]
    public void ItGivesWayToTheFormForAdding()
    {
        var side = new CardSide();

        Assert.True(At(side, "a", Box(100, 100, 200, 200)));
        Assert.False(At(side, "a", Box(100, 100, 200, 200), taken: true));
        Assert.True(At(side, "a", Box(100, 100, 200, 200)));
    }
}
