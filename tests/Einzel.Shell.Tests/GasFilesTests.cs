using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>The flow and the pressure of the gas from files, over the gas's settings.</summary>
public sealed class GasFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-gas-files").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Array(string name, int components, string one) =>
        $"<DataArray Name=\"{name}\" NumberOfComponents=\"{components}\" format=\"ascii\">{string.Join(' ', Enumerable.Repeat(one, 4))}</DataArray>";

    private string Vti(string name, params string[] arrays)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "downloads")).FullName, name);
        File.WriteAllText(path, "<VTKFile type=\"ImageData\"><ImageData WholeExtent=\"0 1 0 1 0 0\" Origin=\"0 0 0\" Spacing=\"0.1 0.01 1\">"
            + "<PointData>" + string.Concat(arrays) + "</PointData></ImageData></VTKFile>");

        return path;
    }

    private (ShellSession Session, GasFilesViewModel Files, string Path) Open(string template)
    {
        var project = Path.Combine(_root, "project");
        InitCommand.Execute(project, withGit: false);
        var path = Path.Combine(project, "models", template + ".json");
        ProjectCommands.New(path, "template", template);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));

        return (session, new GasFilesViewModel(session), path);
    }

    /// <summary>
    /// A flow is taken as it is chosen, where only one array could be it. A pressure is asked about, and its unit is never supposed. The
    /// journal's lines run on the model as it was opened make the model as it is.
    /// </summary>
    [Fact]
    public void AFileIsReadOnceWhatItDoesNotSayIsSaid()
    {
        var (session, files, path) = Open("tims-analyzer");
        var before = File.ReadAllText(path);
        var file = Vti("cfd run.vti", Array("p", 1, "2"), Array("U", 3, "120 0 0"), Array("T", 1, "300"));

        Assert.Equal(["still", "the same everywhere"], files.Rows.Select(r => r.Says));

        Assert.True(files.Offer(GasField.Flow, file), files.Status);
        Assert.Null(files.Asked);
        Assert.Contains("120 to 120 m/s", files.Status, StringComparison.Ordinal);
        Assert.Contains("Copied cfd run.vti to beside the model", files.Status, StringComparison.Ordinal);
        Assert.Equal("cfd run.vti, U", files.Rows[0].Says);

        Assert.False(files.Offer(GasField.Pressure, file));
        Assert.Equal(["p", "T"], files.Asked!.Arrays);
        Assert.True(files.Asked is { AsksArray: true, AsksUnit: true });
        Assert.False(files.Answer(0, -1));
        Assert.Equal((true, "Choose what the numbers are in. The file does not say."), (files.Refused, files.Status));
        Assert.False(files.Answer(-1, 0));
        Assert.NotNull(files.Asked);
        Assert.Single(session.Journal.Entries);
        Assert.True(files.Answer(0, 0), files.Status);
        Assert.Null(files.Asked);
        Assert.Equal("cfd run.vti, p in mbar", files.Rows[1].Says);
        Assert.True(files.Remove(files.Rows[0]), files.Status);
        Assert.False(files.Remove(files.Rows[0]));
        Assert.Equal("still", files.Rows[0].Says);

        var made = File.ReadAllText(path);
        var commands = session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel gas", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, commands.Count);
        File.WriteAllText(path, before);
        File.Delete(Path.Combine(Path.GetDirectoryName(path)!, "cfd run.vti"));

        foreach (var command in commands)
        {
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(path));

        // Undone, what was said of it is not said of what there is now.
        session.Undo();
        files.Refresh();
        Assert.True(files.Rows[0].Given);
        Assert.Equal(string.Empty, files.Status);
    }

    /// <summary>One array alone is not asked about, and its unit is.</summary>
    [Fact]
    public void APressureAloneIsAskedItsUnit()
    {
        var (_, files, _) = Open("tims-analyzer");
        var file = Vti("p.vti", Array("p", 1, "200"));

        Assert.False(files.Offer(GasField.Pressure, file));
        Assert.True(files.Asked is { AsksArray: false, AsksUnit: true });
        Assert.True(files.Answer(-1, 1), files.Status);
        Assert.Equal("p.vti, p in Pa", files.Rows[1].Says);

        files.Offer(GasField.Pressure, file);
        files.Forget();
        Assert.Null(files.Asked);
        Assert.False(files.Answer(0, 0));
    }

    /// <summary>A file that could be neither is refused for that, without a question first, and a model with no gas has nothing to give one to.</summary>
    [Fact]
    public void WhatCannotBeUsedIsSaidAtOnce()
    {
        var (session, files, _) = Open("tims-analyzer");

        Assert.False(files.Offer(GasField.Pressure, Vti("u.vti", Array("U", 3, "1 0 0"))));
        Assert.Null(files.Asked);
        Assert.True(files.Refused);
        Assert.Contains("one number at each place", files.Status, StringComparison.Ordinal);
        Assert.False(files.Offer(GasField.Flow, Path.Combine(_root, "none.vti")));
        Assert.Contains("there is no file", files.Status, StringComparison.Ordinal);
        Assert.Empty(session.Journal.Entries);

        var lens = Path.Combine(_root, "lens.json");
        ProjectCommands.New(lens, "template", "einzel-lens");
        Assert.Empty(new GasFilesViewModel(new ShellSession(lens, new JournalAuthor("tester", AuthorKind.Human))).Rows);
    }
}
