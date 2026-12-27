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
    public async Task AFileIsReadOnceWhatItDoesNotSayIsSaid()
    {
        var (session, files, path) = Open("tims-analyzer");
        var before = File.ReadAllText(path);
        var file = Vti("cfd run.vti", Array("p", 1, "2"), Array("U", 3, "120 0 0"), Array("T", 1, "300"));

        Assert.Equal(["the same everywhere", "the same everywhere"], files.Rows.Select(r => r.Says));

        Assert.True(await files.OfferAsync(GasField.Flow, file), files.Status);
        Assert.Null(files.Asked);
        Assert.Contains("120 to 120 m/s", files.Status, StringComparison.Ordinal);
        Assert.Contains("Copied cfd run.vti to beside the model", files.Status, StringComparison.Ordinal);
        Assert.Equal("cfd run.vti, U", files.Rows[0].Says);

        Assert.False(await files.OfferAsync(GasField.Pressure, file));
        Assert.Equal(["p", "T"], files.Asked!.Arrays);
        Assert.True(files.Asked is { AsksArray: true, AsksUnit: true });
        Assert.False(await files.AnswerAsync(0, -1));
        Assert.Equal((true, "Choose what the numbers are in. The file does not say."), (files.Refused, files.Status));
        Assert.False(await files.AnswerAsync(-1, 0));
        Assert.NotNull(files.Asked);
        Assert.Single(session.Journal.Entries);
        Assert.True(await files.AnswerAsync(0, 0), files.Status);
        Assert.Null(files.Asked);
        Assert.Equal("cfd run.vti, p in mbar", files.Rows[1].Says);
        Assert.True(files.Remove(files.Rows[0]), files.Status);
        Assert.False(files.Remove(files.Rows[0]));
        Assert.Equal("the same everywhere", files.Rows[0].Says);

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
    public async Task APressureAloneIsAskedItsUnit()
    {
        var (_, files, _) = Open("tims-analyzer");
        var file = Vti("p.vti", Array("p", 1, "200"));

        Assert.False(await files.OfferAsync(GasField.Pressure, file));
        Assert.True(files.Asked is { AsksArray: false, AsksUnit: true });
        Assert.True(await files.AnswerAsync(-1, 1), files.Status);
        Assert.Equal("p.vti, p in Pa", files.Rows[1].Says);

        await files.OfferAsync(GasField.Pressure, file);
        files.Forget();
        Assert.Null(files.Asked);
        Assert.False(await files.AnswerAsync(0, 0));
    }

    /// <summary>A file that could be neither is refused for that, without a question first, and a model with no gas has nothing to give one to.</summary>
    [Fact]
    public async Task WhatCannotBeUsedIsSaidAtOnce()
    {
        var (session, files, _) = Open("tims-analyzer");

        Assert.False(await files.OfferAsync(GasField.Pressure, Vti("u.vti", Array("U", 3, "1 0 0"))));
        Assert.Null(files.Asked);
        Assert.True(files.Refused);
        Assert.Contains("one number at each place", files.Status, StringComparison.Ordinal);
        Assert.False(await files.OfferAsync(GasField.Flow, Path.Combine(_root, "none.vti")));
        Assert.Contains("there is no file", files.Status, StringComparison.Ordinal);
        Assert.Empty(session.Journal.Entries);

        var lens = Path.Combine(_root, "lens.json");
        ProjectCommands.New(lens, "template", "einzel-lens");
        Assert.Empty(new GasFilesViewModel(new ShellSession(lens, new JournalAuthor("tester", AuthorKind.Human))).Rows);
    }

    /// <summary>A gas that is given no velocity stands still.</summary>
    [Fact]
    public void AGasWithNoVelocityIsStill()
    {
        var (_, _, path) = Open("tims-analyzer");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["transport"]!["gas"]!["driftVelocity"] = null;
        File.WriteAllText(path, root.ToJsonString());

        Assert.Equal(["still", "the same everywhere"], new GasFilesViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human))).Rows.Select(r => r.Says));
    }

    /// <summary>The file is read away from the thread that asked, and what is being read is said meanwhile.</summary>
    [Fact]
    public async Task WhatIsBeingReadIsSaid()
    {
        var (_, files, _) = Open("tims-analyzer");
        var reading = files.OfferAsync(GasField.Flow, Vti("cfd.vti", Array("U", 3, string.Join(' ', Enumerable.Repeat("1 0 0", 200_000)))));

        Assert.False(reading.IsCompleted);
        Assert.Equal((false, "Reading cfd.vti..."), (files.Refused, files.Status));
        Assert.False(await reading);
        Assert.Contains("the extent", files.Status, StringComparison.Ordinal);
    }

    /// <summary>A change that is not made leaves no copy, whether the model could not be written or was changed while the file was read.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoCopyIsLeftOfAChangeNotMade(bool changed)
    {
        var (session, files, path) = Open("tims-analyzer");
        var beside = Path.Combine(Path.GetDirectoryName(path)!, "p.vti");
        Assert.False(await files.OfferAsync(GasField.Pressure, Vti("p.vti", Array("p", 1, "200"))));

        // As the window's thread is: what follows the reading waits its turn on it.
        var turns = new Turns();
        var was = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(turns);
        Task<bool> answered;

        try
        {
            answered = files.AnswerAsync(-1, 1);
            var next = turns.Next();
            Assert.True(File.Exists(beside));

            if (changed)
            {
                session.Edit("a note", File.ReadAllText(path) + "\n");
            }
            else
            {
                File.SetAttributes(path, FileAttributes.ReadOnly);
            }

            next();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(was);
            File.SetAttributes(path, FileAttributes.Normal);
        }

        Assert.True(answered.IsCompleted);
        Assert.False(await answered);
        Assert.True(files.Refused);
        Assert.False(File.Exists(beside));
        Assert.Null(GasFieldCommand.Of(path, GasField.Pressure));
    }

    private sealed class Turns : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _waiting = [];

        public override void Post(SendOrPostCallback d, object? state) => _waiting.Add(() => d(state));

        public Action Next() => _waiting.TryTake(out var next, TimeSpan.FromMinutes(2)) ? next : throw new TimeoutException();
    }
}
