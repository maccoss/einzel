using Einzel.Commands;
using Einzel.Project;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>Starting a model's ions from recorded ones, over the ions' settings.</summary>
public sealed class RecordedSourceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-shell-recorded").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Model(string name)
    {
        var path = Path.Combine(_root, "models", name + ".json");
        ProjectCommands.New(path, "example", "free-flight");

        return path;
    }

    /// <summary>
    /// One model is had to record, another to start from that, and to describe its source again: all in the window, and each a line
    /// that does the same. Before there is a recording, what to do for one is said.
    /// </summary>
    [Fact]
    public void OneModelStartsWhereAnotherRecorded()
    {
        var (first, second) = (Model("first"), Model("second"));
        var before = File.ReadAllText(second);
        var session = new ShellSession(second, new JournalAuthor("tester", AuthorKind.Human));
        var source = new RecordedSourceViewModel(session);

        source.Ask();
        Assert.Empty(source.Choices!);
        Assert.Contains("Record ions at a plane", source.Status, StringComparison.Ordinal);

        var recording = new PlanesViewModel(new ShellSession(first, new JournalAuthor("tester", AuthorKind.Human)));
        Assert.True(recording.Add(), recording.Refused);
        RunCommand.Execute(first, new ProjectLayout(_root), false, DateTimeOffset.UnixEpoch);

        source.Ask();
        Assert.Equal("the ion going through plane 1 in first", Assert.Single(source.Choices!).Said);
        Assert.Empty(source.Status);
        Assert.False(source.Use(-1, false));
        Assert.Equal("Choose which ions first.", source.Status);

        Assert.True(source.Use(0, true), source.Status);
        Assert.Equal("This model starts from the ions recorded at plane 1 in first.", source.From);
        Assert.Null(source.Choices);

        // Not by any row of a source described, and by those of a recording.
        var labels = new ModelTreeViewModel(session).Parameters.Select(p => p.Label).ToList();
        Assert.Contains("start x", labels);
        Assert.Contains("clock starts at", labels);
        Assert.DoesNotContain("accelerating voltage", labels);

        Assert.True(source.Reset(), source.Status);
        Assert.Empty(source.From);

        source.Ask(Path.Combine(_root, "results", "first.crossings.csv"));
        Assert.True(source.Use(0, false), source.Status);

        var made = File.ReadAllText(second);
        var commands = session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel source", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, commands.Count);
        File.WriteAllText(second, before);

        foreach (var command in commands)
        {
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(second));

        while (session.Journal.CanUndo)
        {
            session.Undo();
        }

        Assert.Equal(before, File.ReadAllText(second));
    }

    /// <summary>A file that is no recording, and ions that are not the model's, are said and change nothing.</summary>
    [Fact]
    public void WhatCannotBeIsSaid()
    {
        var path = Model("second");
        var before = File.ReadAllText(path);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var source = new RecordedSourceViewModel(session);
        var file = Path.Combine(_root, "other.csv");

        File.WriteAllText(file, "a,b\n1,2\n");
        source.Ask(file);
        Assert.Null(source.Choices);
        Assert.Contains("column 'plane'", source.Status, StringComparison.Ordinal);

        File.WriteAllText(file, "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s,kinetic_energy_eV,charge\nout,0,1,1,2,0,0,0,20000,0,0,9000,1\n");
        source.Ask(file);
        Assert.False(source.Use(0, false));
        Assert.StartsWith("Not done", source.Status, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(path));

        // A name no command line here can hold is started from all the same, and no line that would not work is written down.
        File.WriteAllText(file, "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s\n\"a \"\"slit\"\"\",0,1,1,2,0,0,0,20000,0,0\n");
        source.Ask(file);
        Assert.Equal("a \"slit\"", Assert.Single(source.Choices!).Plane);
        Assert.True(source.Use(0, true), source.Status);
        Assert.DoesNotContain(session.Actions, a => a.Command.StartsWith("einzel source", StringComparison.Ordinal));

        source.Forget();
        Assert.Null(source.Choices);
        Assert.Empty(source.Status);
    }
}
