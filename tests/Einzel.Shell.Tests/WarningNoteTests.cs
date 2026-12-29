using Einzel.Commands;
using Einzel.Core.Results;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What the window says of a warning, and that none is left out for being put in words.</summary>
public sealed class WarningNoteTests
{
    private static readonly ValidityWarning[] Four =
    [
        new("beam.continuous", "added 500 ions", WarningSeverity.Provenance),
        new("mesh.not-in-interval", "at a 0.25 mm cell", WarningSeverity.Qualified),
        new("field.not-converged", "stopped at 1e-3", WarningSeverity.ValidityViolation),
        new("spacecharge.ignored", "a limit of 11 ions", WarningSeverity.ValidityViolation),
    ];

    /// <summary>Every warning has a note, what is wrong first, with its numbers and its code behind it.</summary>
    [Fact]
    public void EveryWarningIsListedWorstFirst()
    {
        var notes = WarningNote.Of(Four).ToList();

        Assert.Equal(["stopped at 1e-3 (field.not-converged)", "a limit of 11 ions (spacecharge.ignored)", "at a 0.25 mm cell (mesh.not-in-interval)", "added 500 ions (beam.continuous)"], notes.Select(n => n.Detail));
        Assert.Equal([true, true, false, false], notes.Select(n => n.Wrong));
        Assert.Equal([false, false, false, true], notes.Select(n => n.ForTheRecord));
        Assert.Equal(Words.Advice(WarningWords.Of("spacecharge.ignored")!.Do!), notes[1].Do);
        Assert.Equal(string.Empty, notes[3].Do);
        Assert.All(notes, n => Assert.DoesNotContain(n.Says, n.Detail, StringComparison.Ordinal));

        var told = new List<string?>();
        notes[0].PropertyChanged += (_, e) => told.Add(e.PropertyName);
        Assert.False(notes[0].Open);
        notes[0].Open = true;
        Assert.Equal([nameof(WarningNote.Open)], told);
    }

    /// <summary>Two warnings that come to the same words are one note, which keeps what the engine said of each. One that is worse is another.</summary>
    [Fact]
    public void WhatIsSaidTwiceIsListedOnce()
    {
        ValidityWarning flight = new("mesh.not-in-interval", "on this flight time", WarningSeverity.Qualified);
        var notes = WarningNote.Of([flight, .. Four, flight, flight with { Severity = WarningSeverity.ValidityViolation }]).ToList();

        Assert.Equal(5, notes.Count);
        Assert.Equal(
            "on this flight time (mesh.not-in-interval)" + Environment.NewLine + Environment.NewLine + "at a 0.25 mm cell (mesh.not-in-interval)",
            notes.Single(n => n.Severity == WarningSeverity.Qualified).Detail);
    }

    /// <summary>Advice to choose something calls it what the list in the window does, and every such piece of advice is one the window can put so.</summary>
    [Fact]
    public void AdviceCallsAChoiceWhatTheListDoes()
    {
        Assert.Equal("Set \"ions push on each other\" to \"yes, every pair\", or lower \"ions in the packet\".", new WarningNote(new("spacecharge.ignored", "m", WarningSeverity.ValidityViolation)).Do);

        var named = 0;

        foreach (var code in WarningWords.Codes)
        {
            var said = WarningWords.Of(code)!.Text;
            var put = Words.Advice(said);

            if (System.Text.RegularExpressions.Regex.IsMatch(said, "\"(?: back)? to [a-z]"))
            {
                named++;
                Assert.Matches("\"(?: back)? to \"", put);
                Assert.DoesNotMatch("\"(?: back)? to [a-z]", put);
            }
            else
            {
                Assert.Equal(said, put);
            }
        }

        Assert.True(named >= 8, $"{named}");
    }

    /// <summary>A setting the advice names has a button, and the button a row to go to; a word to set it to is not one.</summary>
    [Fact]
    public void AdviceLeadsToTheSettingItNames()
    {
        Assert.Equal(["ions push on each other", "ions in the packet"], new WarningNote(new("spacecharge.ignored", "m", WarningSeverity.ValidityViolation)).Settings);
        Assert.Empty(new WarningNote(new("beam.continuous", "m", WarningSeverity.Provenance)).Settings);

        var root = Directory.CreateTempSubdirectory("einzel-goes-").FullName;

        try
        {
            var path = Path.Combine(root, "lens.json");
            Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-template", "einzel-lens"]));

            var tree = new ModelTreeViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
            tree.Refresh();

            Assert.Equal("source/cloud/ions", tree.Called("ions flown")!.Name);
            Assert.Null(tree.Called("density step length"));

            // Two kinds of ion have an m/z each, and the first one's is gone to.
            Assert.Equal(0, Einzel.Cli.Program.Main(["ion", "add", path, "--name", "heavy", "--mz", "800"]));
            tree = new ModelTreeViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
            tree.Refresh();

            Assert.StartsWith("m/z of ", tree.Called("m/z")!.Label, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A status line has the first thing wrong and what to do, counts the rest, and is silent about what is not wrong.</summary>
    [Fact]
    public void AStatusLineSaysWhatIsWrong()
    {
        var first = WarningWords.Of("field.not-converged")!.Text;

        Assert.Equal(string.Empty, WarningNote.Worst(Four[..2]));
        Assert.Equal(first, WarningNote.Worst(Four[..3]));
        Assert.Equal(first + " There is 1 more warning.", WarningNote.Worst(Four));
        Assert.Equal(first, WarningNote.Worst([.. Four[..3], Four[2]]));
        Assert.Null(WarningNote.InFull([]));
        Assert.Equal(3, WarningNote.InFull(Four)!.Split(Environment.NewLine + Environment.NewLine).Length - 1);
    }

    /// <summary>What is said of every run for the record is said otherwise where it makes the result wrong.</summary>
    [Fact]
    public void AMeshThatMakesThePushWrongSaysSo()
    {
        var record = new WarningNote(new("spacecharge.grid-resolution", "0.92 of the spacing", WarningSeverity.Provenance));
        var wrong = new WarningNote(new("spacecharge.grid-resolution", "3.7 of the spacing. Try 64 nodes", WarningSeverity.ValidityViolation));

        Assert.Empty(record.Do);
        Assert.Contains("is wrong", wrong.Says, StringComparison.Ordinal);
        Assert.Contains("nodes", wrong.Do, StringComparison.Ordinal);

        // More ions help a mesh that is too fine and make one that is too coarse worse, and the words are said of both.
        Assert.DoesNotContain("ions", wrong.Do, StringComparison.Ordinal);
        Assert.Contains("64 nodes", wrong.Detail, StringComparison.Ordinal);
        Assert.StartsWith(wrong.Says, WarningNote.Worst([new("spacecharge.grid-resolution", "m", WarningSeverity.ValidityViolation)]), StringComparison.Ordinal);
    }

    /// <summary>A code this build has no words for is said as the engine said it, and one code for two things is two sentences.</summary>
    [Fact]
    public void WhatHasNoWordsKeepsItsOwn()
    {
        Assert.Equal("something new", new WarningNote(new("made.up", "something new", WarningSeverity.Qualified)).Says);

        var gaveUp = new WarningNote(new("TRAJECTORY_INCOMPLETE", "m", WarningSeverity.ValidityViolation));
        var held = new WarningNote(new("TRAJECTORY_INCOMPLETE", "m", WarningSeverity.Qualified));

        Assert.Contains("gave up", gaveUp.Says, StringComparison.Ordinal);
        Assert.DoesNotContain("gave up", held.Says, StringComparison.Ordinal);
    }
}
