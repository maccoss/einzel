using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>Typing in a list goes to the entry that starts with it.</summary>
public sealed class TypeAheadTests
{
    private static readonly string[] Entries = ["box length", "box height", "bore radius", "m/z", "charge", "mesh"];

    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>What is typed together finds the entry that starts with all of it, or has a word that does.</summary>
    [Theory]
    [InlineData("m/z", 3)]
    [InlineData("MES", 5)]
    [InlineData("box h", 1)]
    [InlineData("radius", 2)]
    [InlineData("b", 1)]
    [InlineData("q", null)]
    [InlineData(" ", null)]
    public void TheEntryThatStartsWithItIsFound(string typed, int? found)
    {
        var ahead = new TypeAhead();
        int? last = null;

        foreach (var letter in typed)
        {
            last = ahead.Next(Entries, Entries, 0, letter.ToString(), Start);
        }

        Assert.Equal(found, last);
    }

    /// <summary>One letter pressed again goes on to the next entry with it, and from the last to the first.</summary>
    [Fact]
    public void OneLetterAgainGoesOn()
    {
        var ahead = new TypeAhead();

        Assert.Equal(0, ahead.Next(Entries, Entries, 3, "b", Start));
        Assert.Equal(1, ahead.Next(Entries, Entries, 0, "b", Start));
        Assert.Equal(2, ahead.Next(Entries, Entries, 1, "b", Start));
        Assert.Equal(0, ahead.Next(Entries, Entries, 2, "b", Start));
        Assert.Equal(1, ahead.Next(Entries, Entries, 0, "b", Start + (2.0 * TypeAhead.Together)));
    }

    /// <summary>A letter after a pause, or in another list, starts again.</summary>
    [Fact]
    public void APauseOrAnotherListStartsAgain()
    {
        var ahead = new TypeAhead();
        var other = Entries.ToArray();

        Assert.Equal(3, ahead.Next(Entries, Entries, 0, "m", Start));
        Assert.Equal(4, ahead.Next(Entries, Entries, 3, "c", Start + (1.1 * TypeAhead.Together)));
        Assert.Equal(5, ahead.Next(other, other, 0, "mesh", Start + (1.1 * TypeAhead.Together)));
        Assert.Null(ahead.Next(other, [], -1, "m", Start + (3.0 * TypeAhead.Together)));
    }
}
