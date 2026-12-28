using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>The kinds of ion, over the settings of each.</summary>
public sealed class IonKindsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-ion-kinds").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// Ions are added, named, changed and removed here, and the journal's lines run on the model as it was opened make the
    /// model as it is. Undone, each goes.
    /// </summary>
    [Fact]
    public void WhatWasDoneCanBeDoneAgainFromTheJournal()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var before = File.ReadAllText(path);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var ions = new IonKindsViewModel(session);

        // One ion has no name to change and is not to be removed.
        Assert.Empty(ions.Rows);
        Assert.True(ions.Add(), ions.Refused);
        Assert.Equal(["ion 1", "ion 2"], ions.Rows.Select(k => k.Name));
        Assert.Equal([500.0, 600.0], IonCommand.Kinds(path).Select(k => k.MassToChargeDa!.Value));

        Assert.True(ions.Rename(ions.Rows[1], " the dimer "), ions.Refused);
        Assert.True(ions.Add(), ions.Refused);
        Assert.Equal(720.0, IonCommand.Kinds(path)[2].MassToChargeDa);
        Assert.True(ions.Remove(ions.Rows[0]), ions.Refused);
        Assert.Equal(["the dimer", "ion 3"], ions.Rows.Select(k => k.Name));

        // Each kind's m/z is among the settings, under its name.
        var tree = new ModelTreeViewModel(session);
        Assert.Contains(tree.Parameters, p => p.Label.Contains("the dimer", StringComparison.Ordinal));

        var made = File.ReadAllText(path);
        var commands = session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel ion", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, commands.Count);
        File.WriteAllText(path, before);

        foreach (var command in commands)
        {
            // Split as a shell does, where a quoted name with a space is one word.
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(path));

        while (session.Journal.CanUndo)
        {
            session.Undo();
        }

        ions.Refresh();
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Empty(ions.Rows);
    }

    /// <summary>Ions whose names are blank are listed by number, and are named and removed here, which mends the model.</summary>
    [Fact]
    public void IonsWithBlankNamesAreNamedAndRemoved()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");

        foreach (var name in new[] { "first", "second" })
        {
            File.WriteAllText(path, IonCommand.Add(path, 900.0, name: name).Text);
        }

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"first\"", "\"\"", StringComparison.Ordinal).Replace("\"second\"", "\"\"", StringComparison.Ordinal));

        var ions = new IonKindsViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        Assert.Equal(["ion 1", "ion 2", "ion 3"], ions.Rows.Select(k => k.Name));
        Assert.False(ions.Rename(ions.Rows[1], "ion 3"));
        Assert.True(ions.Rename(ions.Rows[1], "dimer"), ions.Refused);
        Assert.True(ions.Remove(ions.Rows[2]), ions.Refused);
        Assert.Equal(["ion 1", "dimer"], ions.Rows.Select(k => k.Name));
        Assert.True(Einzel.Core.Model.ModelValidator.Validate(Einzel.Io.ModelJson.Parse(File.ReadAllText(path)), null, _root).IsValid);
    }

    /// <summary>What is not taken changes nothing and is said, and what changes nothing says nothing.</summary>
    [Fact]
    public void WhatIsNotTakenIsSaid()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var ions = new IonKindsViewModel(session);
        Assert.True(ions.Add());
        var was = ions.Rows[1];

        Assert.False(ions.Rename(was, "ion 1"));
        Assert.Contains("called 'ion 1' already", ions.Refused, StringComparison.Ordinal);
        Assert.False(ions.Rename(was, "  "));
        Assert.False(ions.Rename(was, "ion 2 "));
        Assert.Single(session.Journal.Entries);

        // A row that has gone is nobody's.
        Assert.True(ions.Remove(was));
        Assert.False(ions.Remove(was));
        Assert.Equal(2, session.Journal.Entries.Count);
    }
}
