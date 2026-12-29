using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>The Sequence tab: an instrument's phases, changed in boxes.</summary>
public sealed class SequenceTabTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-sequence-tab").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (ShellSession Session, SequenceViewModel Sequence, string Path) Open(string template)
    {
        var path = Path.Combine(_root, template + ".json");
        ProjectCommands.New(path, "template", template);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var sequence = new SequenceViewModel(session);
        sequence.Refresh();

        return (session, sequence, path);
    }

    private static bool Done(SequenceViewModel sequence, Func<bool> change)
    {
        var done = change();
        sequence.Refresh();

        return done;
    }

    private static PhaseSettingRow Row(SequenceViewModel sequence, int phase, string setting) =>
        sequence.Phases[phase].Settings.Single(s => s.Name == setting);

    /// <summary>
    /// Every change made here is journaled as a command line, and those lines run on the model as it was opened make the
    /// model as it is. Undone, each goes.
    /// </summary>
    [Fact]
    public void WhatWasDoneCanBeDoneAgainFromTheJournal()
    {
        var (session, sequence, path) = Open("tims-front-end");
        var before = File.ReadAllText(path);

        Assert.True(Done(sequence, () => sequence.Commit(sequence.Phases[0].Duration, " 5000 ")), sequence.Refused);
        Assert.True(Done(sequence, () => sequence.Commit(sequence.Phases[1].NameBox, "hold still")), sequence.Refused);
        Assert.True(Done(sequence, () => sequence.Commit(Row(sequence, 1, "gatePotential").Holds, "27.5")), sequence.Refused);
        Assert.True(Done(sequence, () => sequence.Commit(Row(sequence, 1, "exitPotential").RampsTo, "0.1")), sequence.Refused);
        Assert.True(Done(sequence, () => sequence.Add(sequence.Phases[1])), sequence.Refused);
        Assert.Equal("0.1", Row(sequence, 2, "exitPotential").Holds.Shown);
        Assert.True(Done(sequence, () => sequence.Take(sequence.Phases[0], sequence.Phases[0].AddableShown.ToList().IndexOf("rf amplitude"))), sequence.Refused);
        Assert.Equal("100", Row(sequence, 0, "rfAmplitude").Holds.Shown);
        Assert.True(Done(sequence, () => sequence.Commit(Row(sequence, 3, "exitPotential").RampsTo, "")), sequence.Refused);
        Assert.True(Done(sequence, () => sequence.Drop(Row(sequence, 1, "exitPotential"))), sequence.Refused);
        Assert.DoesNotContain(sequence.Phases[1].Settings, s => s.Name == "exitPotential");
        Assert.True(Done(sequence, () => sequence.Follow(sequence.Phases[3], 2)), sequence.Refused);
        Assert.Equal(2, sequence.Phases[3].ModeIndex);
        Assert.True(Done(sequence, () => sequence.Remove(sequence.Phases[2])), sequence.Refused);
        Assert.True(Done(sequence, () => sequence.Add()), sequence.Refused);
        Assert.Equal(["fill", "hold still", "ramp", "phase 4"], sequence.Phases.Select(p => p.Name));

        var made = File.ReadAllText(path);
        var commands = session.Actions.Select(a => a.Command)
            .Where(c => c.StartsWith("einzel phase", StringComparison.Ordinal) && !c.StartsWith("einzel phase list", StringComparison.Ordinal)).ToList();

        Assert.Equal(11, commands.Count);
        Assert.Equal(11, session.Journal.Entries.Count);
        Assert.Contains(commands, c => c.EndsWith("--phase \"hold still\" --hold gatePotential=27.5", StringComparison.Ordinal));

        File.WriteAllText(path, before);

        foreach (var command in commands)
        {
            // Split as a shell does, where a quoted name with a space is one word.
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(path));
    }

    /// <summary>An instrument with no phases is told what one is for, and is given its first.</summary>
    [Fact]
    public void AnInstrumentWithNoPhasesIsGivenOne()
    {
        var (session, sequence, path) = Open("einzel-lens");
        var before = File.ReadAllText(path);

        Assert.Empty(sequence.Phases);
        Assert.Contains("Add a phase", sequence.Status, StringComparison.Ordinal);

        Assert.True(Done(sequence, () => sequence.Add()), sequence.Refused);
        var phase = Assert.Single(sequence.Phases);
        Assert.Equal(("phase 1", "10", "1 phase over 10 us"), (phase.Name, phase.Duration.Shown, sequence.Status));
        Assert.Equal(["center potential"], phase.AddableShown);
        Assert.Equal("nothing changes as it starts", phase.Changes);

        // Going somewhere through it is not standing still.
        Assert.True(Done(sequence, () => sequence.Take(sequence.Phases[0], 0)), sequence.Refused);
        Assert.False(sequence.Phases[0].CanAdd);
        Assert.True(Done(sequence, () => sequence.Commit(Row(sequence, 0, "centerPotential").RampsTo, "12")), sequence.Refused);
        Assert.Equal(string.Empty, sequence.Phases[0].Changes);

        while (session.Journal.CanUndo)
        {
            session.Undo();
        }

        Assert.Equal(before, File.ReadAllText(path));
    }

    /// <summary>Rings that come to one voltage are said together, and a stack each at its own is not read out ring by ring.</summary>
    [Fact]
    public void ALongStackIsNotReadOutRingByRing()
    {
        var (_, sequence, _) = Open("tims-tandem");
        var transfer = sequence.Phases.Single(p => p.Name == "transfer").Changes;

        Assert.StartsWith("as it starts: ring-0 to ring-35 (36 electrodes) -> 0 V; ring-36 -> ", transfer, StringComparison.Ordinal);
        Assert.Matches("; and [0-9]+ more$", transfer);
        Assert.True(transfer.Length < 240, transfer);
    }

    /// <summary>Of two phases with one name, the one whose row was used is changed, and the journal says which by its number.</summary>
    [Fact]
    public void OfTwoPhasesWithOneNameTheRowsOwnIsChanged()
    {
        var (_, _, path) = Open("tims-front-end");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"name\": \"ramp\"", "\"name\": \"trap\"", StringComparison.Ordinal));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var sequence = new SequenceViewModel(session);
        sequence.Refresh();
        Assert.Equal(["fill", "trap", "trap"], sequence.Phases.Select(p => p.Name));

        Assert.True(Done(sequence, () => sequence.Commit(sequence.Phases[2].Duration, "5000")), sequence.Refused);
        Assert.Equal(["10000", "300", "5000"], sequence.Phases.Select(p => p.Duration.Shown));
        Assert.Contains(" --phase \"#3\" --duration-us 5000", string.Join("\n", session.Actions.Select(a => a.Command)), StringComparison.Ordinal);
    }

    /// <summary>What is not taken changes nothing and is said; a box left as it was, or one whose row is gone, says nothing.</summary>
    [Fact]
    public void WhatIsNotTakenIsSaid()
    {
        var (session, sequence, _) = Open("tims-front-end");
        var trap = sequence.Phases[1];

        foreach (var (box, typed, says) in new[]
        {
            (trap.Duration, "soon", "'soon' is not a number"),
            (trap.Duration, "", "is not a number"),
            (trap.Duration, "-3", "greater than zero"),
            (trap.NameBox, "", "something in it"),
            (trap.NameBox, "fill", "called 'fill' already"),
            (trap.Settings[0].Holds, "1e999", "is not a number"),
        })
        {
            Assert.False(sequence.Commit(box, typed));
            Assert.Contains(says, sequence.Refused, StringComparison.Ordinal);
        }

        // A formula's field cannot ramp, which only the whole model knows.
        Assert.True(Done(sequence, () => sequence.Take(sequence.Phases[1], sequence.Phases[1].AddableShown.ToList().IndexOf("rf amplitude"))));
        Assert.False(sequence.Commit(Row(sequence, 1, "rfAmplitude").RampsTo, "12"));
        Assert.StartsWith("Not done, because then ", sequence.Refused, StringComparison.Ordinal);

        Assert.Single(session.Journal.Entries);
        Assert.False(sequence.Commit(trap.Duration, "7"));
        Assert.False(sequence.Commit(sequence.Phases[1].Duration, " 300 "));
        Assert.False(sequence.Remove(trap));
        Assert.False(sequence.Follow(sequence.Phases[1], sequence.Phases[1].ModeIndex));
        Assert.Single(session.Journal.Entries);
    }

    /// <summary>
    /// A press on a row whose box was typed in is of the row as it is once that is taken. A name with a space at its end is
    /// not a change because it was looked at.
    /// </summary>
    [Fact]
    public void ARowIsFoundAgainAfterTheEditThatMadeItAnew()
    {
        var (session, sequence, path) = Open("tims-front-end");
        var (phase, setting) = (sequence.Phases[2], sequence.Phases[2].Settings[0]);

        Assert.True(Done(sequence, () => sequence.Commit(phase.Duration, "5000")));
        Assert.False(sequence.Remove(phase));
        Assert.Same(sequence.Phases[2], sequence.Now(phase));
        Assert.Same(sequence.Phases[2].Settings[0], sequence.Now(setting));
        Assert.True(Done(sequence, () => sequence.Drop(sequence.Now(setting)!)), sequence.Refused);
        Assert.Null(sequence.Now(setting));

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"name\": \"ramp\"", "\"name\": \"ramp \"", StringComparison.Ordinal));
        var spaced = new SequenceViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        spaced.Refresh();
        Assert.Equal("ramp ", spaced.Phases[2].NameBox.Shown);
        Assert.False(spaced.Commit(spaced.Phases[2].NameBox, "ramp "));
        Assert.Empty(spaced.Refused);
        Assert.Equal(2, session.Journal.Entries.Count);
    }

    /// <summary>A screen reader is told which phase each box, list and button is of, where two phases have one name as well.</summary>
    [Fact]
    public void NoTwoControlsOfTheTimelineHaveOneName()
    {
        // Only a file can have two of one name: the window does not give a phase another's.
        var (_, sequence, path) = Open("tims-front-end");
        var model = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        model["sequence"]![1]!["name"] = model["sequence"]![0]!["name"]!.GetValue<string>();
        File.WriteAllText(path, model.ToJsonString());
        sequence.Refresh();
        Assert.Equal(sequence.Phases[0].Name, sequence.Phases[1].Name);

        List<string> names =
        [
            .. sequence.Phases.SelectMany(p => new[] { p.NameBox.Label, p.Duration.Label, p.Takes, p.Followed, p.AddsAfter, p.Removes }),
            .. sequence.Phases.SelectMany(p => p.Settings).SelectMany(s => new[] { s.Holds.Label, s.RampsTo.Label, s.Drops }),
        ];

        Assert.True(names.Count > sequence.Phases.Count * 6);
        Assert.Equal(names, names.Distinct());
    }
}
