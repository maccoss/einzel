using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>The planes ions are recorded at, over the flight's settings.</summary>
public sealed class PlanesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-shell-planes").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// Planes are added, named and removed here, and the journal's lines run on the model as it was opened make the model as it is.
    /// Undone, each goes.
    /// </summary>
    [Fact]
    public void WhatWasDoneCanBeDoneAgainFromTheJournal()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var before = File.ReadAllText(path);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var planes = new PlanesViewModel(session);

        Assert.Empty(planes.Rows);
        Assert.True(planes.Add(), planes.Refused);
        Assert.True(planes.Add(), planes.Refused);
        Assert.True(planes.Rename(planes.Rows[1], " after the lens "), planes.Refused);
        Assert.True(planes.Remove(planes.Rows[0]), planes.Refused);
        Assert.Equal([new NamedRow("plane", 1, "after the lens")], planes.Rows);

        // Leaving a box with the name it had is no change, and nothing to undo.
        var done = session.Actions.Count;
        Assert.False(planes.Rename(planes.Rows[0], "after the lens"));
        Assert.Equal(done, session.Actions.Count);
        Assert.Contains(new ModelTreeViewModel(session).Parameters, p => p.Label == "position x of after the lens");

        // A name taken already is not given again, and the reason is said.
        Assert.True(planes.Add(), planes.Refused);
        Assert.False(planes.Rename(planes.Rows[1], "after the lens"));
        Assert.Contains("already", planes.Refused, StringComparison.Ordinal);

        var made = File.ReadAllText(path);
        var commands = session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel plane", StringComparison.Ordinal)).ToList();
        Assert.Equal(5, commands.Count);
        File.WriteAllText(path, before);

        foreach (var command in commands)
        {
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(path));

        while (session.Journal.CanUndo)
        {
            session.Undo();
        }

        Assert.Equal(before, File.ReadAllText(path));
    }

    /// <summary>Results says when, where and how fast the ions crossed, and that none crossed one they never reach.</summary>
    [Fact]
    public async Task ResultsSaysWhatCrossed()
    {
        var path = Path.Combine(_root, "slit.json");
        ProjectCommands.New(path, "example", "free-flight");
        File.WriteAllText(path, PlaneCommand.Add(path, name: "middle").Text);
        File.WriteAllText(path, PlaneCommand.Add(path, [-1500.0, 0.0, 0.0], [1.0, 0.0, 0.0], "behind").Text);
        var results = new ResultsViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));

        Assert.True(await results.RefreshAsync(preview: false), results.Status);

        var rows = results.Rows.OfType<CrossingRow>().ToList();
        Assert.Equal(["middle", "behind"], rows.Select(r => r.Plane));
        Assert.Equal("1 ion through it", rows[0].Crossed);
        Assert.Matches(@"^at [0-9.]+ us, [0-9.]+ eV, around \(-500, 0, 0\) mm$", rows[0].Said);
        Assert.Equal(new CrossingRow("behind", "No ion crossed it", string.Empty), rows[1]);

        // Where more than one crossed there is a spread, and which way they went is said.
        var many = CrossingRow.Of("exit", "coming back", new PlaneDirectionJson
        {
            Crossings = 9, Ions = 4, MeanTimeUs = 12.3456789, TimeSpreadUs = 0.0123456, MeanPositionMm = [1.0, 2.5, 0.0], PositionSpreadMm = 0.25,
            MeanEnergyEv = 1000.0, EnergySpreadEv = 0.5,
        });
        Assert.Equal("4 ions coming back, 9 crossings in all", many.Crossed);
        Assert.Equal("at 12.3457 \u00B1 0.0123 us, 1000 \u00B1 0.5 eV, around (1, 2.5, 0) mm, 0.25 mm wide", many.Said);

        Assert.Null(CrossingRow.Cut(0));
        Assert.StartsWith("1 ion crossed so often that only its", CrossingRow.Cut(1)!.Crossed, StringComparison.Ordinal);
        Assert.StartsWith("3 ions crossed so often that only their", CrossingRow.Cut(3)!.Crossed, StringComparison.Ordinal);
    }
}
