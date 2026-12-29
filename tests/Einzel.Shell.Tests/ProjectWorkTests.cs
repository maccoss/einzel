using System.IO;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What the Save and New menus and the project's buttons do, without the window.</summary>
public sealed class ProjectWorkTests : IDisposable
{
    private static readonly JournalAuthor Person = new("test", AuthorKind.Human);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-project-work", Guid.NewGuid().ToString("N"));

    public ProjectWorkTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string In(params string[] parts) => Path.Combine([_root, .. parts]);

    private ShellSession Project() => ShellSession.NewProject(In("project"), Person);

    /// <summary>What a journaled line does when somebody runs it.</summary>
    internal static int Replay(string line)
    {
        Assert.StartsWith("einzel ", line, StringComparison.Ordinal);

        var words = System.Text.RegularExpressions.Regex.Matches(line["einzel ".Length..], "\"([^\"]*)\"|(\\S+)")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToArray();

        return Einzel.Cli.Program.Main(words);
    }

    /// <summary>A project is made in an empty folder, opens on its first model, and is the line it is journaled as.</summary>
    [Fact]
    public void AProjectIsMadeInAnEmptyFolder()
    {
        var session = Project();

        Assert.EndsWith("reflectron.json", session.Journal.ModelPath, StringComparison.Ordinal);
        Assert.True(File.Exists(session.Journal.ModelPath));
        Assert.StartsWith("einzel init ", session.Actions[0].Command, StringComparison.Ordinal);

        Directory.CreateDirectory(In("documents"));
        File.WriteAllText(In("documents", "letter.txt"), "mine");
        var refused = Assert.Throws<EinzelException>(() => ShellSession.NewProject(In("documents"), Person));
        Assert.Contains("empty folder", refused.Error.Constraint, StringComparison.Ordinal);
        Assert.Single(Directory.GetFileSystemEntries(In("documents")));
    }

    /// <summary>A copy is opened, and the model it was made from is left as it is.</summary>
    [Fact]
    public void ACopyIsMadeAndOpened()
    {
        var from = Project().Journal.ModelPath;
        var copy = ShellSession.New(In("a copy.json"), ModelSource.Model, from, Person);
        var tree = new ModelTreeViewModel(copy);

        Assert.Contains("--from-model", copy.Actions[0].Command, StringComparison.Ordinal);
        Assert.Equal(ParameterEdit.Applied, tree.Commit(tree.Parameters.Single(p => p.Name == "turningDepth"), "40"));
        Assert.NotEqual(File.ReadAllText(from), File.ReadAllText(copy.Journal.ModelPath));

        File.Delete(copy.Journal.ModelPath);
        Assert.Equal(0, Replay(copy.Actions[0].Command));
        Assert.Equal(File.ReadAllText(from), File.ReadAllText(copy.Journal.ModelPath));
    }

    /// <summary>A copy that will not open leaves nothing behind, neither itself nor what was copied with it.</summary>
    [Fact]
    public void ACopyThatDoesNotOpenIsNotLeft()
    {
        var from = In("from", "tube.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", from, "--from-example", "drift-tube-gas-flow"]));
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(from))!;
        document["transport"]!["gas"]!["velocityField"] = new System.Text.Json.Nodes.JsonObject { ["path"] = "flow.vti" };
        File.WriteAllText(from, document.ToJsonString());
        File.WriteAllText(In("from", "flow.vti"), "the gas");

        Assert.Throws<InvalidOperationException>(() => ShellSession.New<ShellSession>(
            In("to", "tube.json"), ModelSource.Model, from, Person, _ => throw new InvalidOperationException("no")));

        Assert.False(File.Exists(In("to", "tube.json")));
        Assert.False(File.Exists(In("to", "flow.vti")));
        Assert.True(File.Exists(In("from", "flow.vti")));
    }

    /// <summary>An edit is put back as the command that makes it.</summary>
    [Fact]
    public void AnEditIsPutBackAsACommand()
    {
        var session = Project();
        var tree = new ModelTreeViewModel(session);

        ParameterRow Depth() => tree.Parameters.Single(p => p.Name == "turningDepth");

        var before = Depth().Shown;
        Assert.False(tree.CanRedo);
        Assert.False(tree.Redo());
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Depth(), "40"));
        Assert.True(tree.Undo());
        Assert.Equal(before, Depth().Shown);
        Assert.True(tree.CanRedo);
        Assert.True(tree.Redo());
        Assert.Equal("40", Depth().Shown);
        Assert.False(tree.CanRedo);
        Assert.Contains("--set turningDepth=40", session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>Drawings and exports land where asked, and their lines make them again.</summary>
    [Fact]
    public async Task WhatIsSavedIsTheCommandsOwnFile()
    {
        var model = In("lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));
        var session = new ShellSession(model, Person);

        foreach (var (path, save) in new (string, Func<string, Task>)[]
        {
            (In("a section.svg"), p => session.SaveSectionAsync(null, p)),
            (In("section.pdf"), p => session.SaveSectionAsync(null, p)),
            (In("lens.obj"), p => session.ExportAsync(field: false, p)),
            (In("lens.vti"), p => session.ExportAsync(field: true, p)),
        })
        {
            await save(path);
            var written = await File.ReadAllBytesAsync(path);
            File.Delete(path);

            Assert.Equal(0, Replay(session.Actions[^1].Command));
            Assert.Equal(written, await File.ReadAllBytesAsync(path));
        }

        Assert.Equal("%PDF"u8.ToArray(), (await File.ReadAllBytesAsync(In("section.pdf")))[..4]);
    }

    /// <summary>The plane the picture is cut on is the plane drawn, and a tilted one is refused.</summary>
    [Fact]
    public async Task ADrawingIsCutWhereThePictureIs()
    {
        var model = In("lens.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", model, "--from-template", "einzel-lens"]));
        var session = new ShellSession(model, Person);

        ViewportCut Cut(CutTilt tilt) => new()
        {
            Plane = "xz", OffsetMm = 1.5, Tilt = tilt, LowestOffsetMm = -5.0, HighestOffsetMm = 5.0, Surface = null!,
        };

        await session.SaveSectionAsync(Cut(default), In("cut.svg"));
        Assert.Contains("--plane xz --offset-mm 1.5", session.Actions[^1].Command, StringComparison.Ordinal);

        var before = session.Actions.Count;
        var refused = await Assert.ThrowsAsync<EinzelException>(() => session.SaveSectionAsync(Cut(new CutTilt(10.0, 0.0)), In("tilted.svg")));
        Assert.Contains("tilted", refused.Error.Constraint, StringComparison.Ordinal);
        Assert.Equal(before, session.Actions.Count);
    }

    /// <summary>The tests are run and each is a row, with what is wrong first.</summary>
    [Fact]
    public async Task TheTestsAreRows()
    {
        var session = Project();
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", In("project", "models", "free.json"), "--from-example", "free-flight"]));
        var view = new ProjectViewModel(session);
        var heard = new List<string>();

        Assert.True(await view.TestAsync(heard.Add, CancellationToken.None));
        Assert.Equal("2 of 2 tests passed", view.Status);
        Assert.All(view.Checks, r => Assert.True(r.Good));
        Assert.Contains(view.Checks, r => r.Detail.Contains("flight time 10.180506 us: 10.180506 expected, within 1 part per million", StringComparison.Ordinal));
        Assert.All(view.Checks, r => Assert.DoesNotContain("off by", r.Detail, StringComparison.Ordinal));
        Assert.StartsWith("test 1 of 2: ", heard[0], StringComparison.Ordinal);

        // The reflectron is moved off what its test expects.
        var tree = new ModelTreeViewModel(session);
        Assert.Equal(ParameterEdit.Applied, tree.Commit(tree.Parameters.Single(p => p.Name == "turningDepth"), "40"));
        Assert.False(await view.TestAsync(null, CancellationToken.None));
        Assert.Equal("1 of 2 tests passed", view.Status);
        Assert.True(view.Checks[0].Bad);
        Assert.Matches("within 1 part per million; it is off by [0-9.]+ percent", view.Checks[0].Detail);
        Assert.True(view.Checks[1].Good);

        using var stop = new CancellationTokenSource();
        Assert.False(await view.TestAsync(_ => stop.Cancel(), stop.Token));
        Assert.Equal(("the tests were stopped", true), (view.Status, view.Stopped));
        Assert.Equal(2, view.Checks.Count);

        foreach (var file in Directory.GetFiles(In("project", "tests")))
        {
            File.Delete(file);
        }

        Assert.False(await view.TestAsync(null, CancellationToken.None));
        Assert.Contains("no tests", view.Status, StringComparison.Ordinal);
        Assert.False(view.Stopped);
        Assert.Empty(view.Checks);
    }

    /// <summary>A stored result says whether it still stands, and a page is written of what was run.</summary>
    [Fact]
    public async Task StoredResultsAreCheckedAndReported()
    {
        var session = Project();
        var view = new ProjectViewModel(session);

        Assert.True(await view.VerifyAsync());
        Assert.Contains("no results", view.Status, StringComparison.Ordinal);

        Assert.Equal(0, Einzel.Cli.Program.Main(["run", session.Journal.ModelPath]));
        Assert.True(await view.VerifyAsync());
        Assert.True(Assert.Single(view.Checks).Good);

        var tree = new ModelTreeViewModel(session);
        Assert.Equal(ParameterEdit.Applied, tree.Commit(tree.Parameters.Single(p => p.Name == "turningDepth"), "40"));
        Assert.False(await view.VerifyAsync());
        Assert.True(Assert.Single(view.Checks).Warn);

        var page = await session.ReportAsync();
        Assert.Equal(In("project", "report.html"), page);
        Assert.Contains("<html", await File.ReadAllTextAsync(page), StringComparison.Ordinal);
        Assert.StartsWith("einzel report ", session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>The computer is asked about with the project's own checks where there is a project, and what New... lists is left out.</summary>
    [Fact]
    public async Task ThisComputerIsLookedAt()
    {
        var session = Project();
        var project = new ProjectViewModel(session);
        var healthy = await project.DoctorAsync();

        Assert.StartsWith("einzel doctor --check-card --project ", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Contains(project.Checks, c => c.Name == "graphics card");
        Assert.Contains(project.Checks, c => c.Name == "models");
        Assert.DoesNotContain(project.Checks, c => c.Name == "templates");
        Assert.Equal(healthy, project.Checks.All(c => c.Good));
        Assert.Equal(healthy, project.Status == "this computer has everything Einzel uses");

        // What is missing comes first and is not said to be fine.
        var missing = CheckRow.Of(new Einzel.Commands.DoctorCheck("python interpreter", false, "not found"));
        Assert.Equal(("missing", true), (missing.State, missing.Warn));

        // A model on its own is not a project that lacks its folders.
        Einzel.Commands.ProjectCommands.New(In("alone.json"), "template", "einzel-lens");
        var alone = new ShellSession(In("alone.json"), new JournalAuthor("tester", AuthorKind.Human));
        var beside = new ProjectViewModel(alone);
        await beside.DoctorAsync();
        Assert.Equal("einzel doctor --check-card", alone.Actions[^1].Command);
        Assert.DoesNotContain(beside.Checks, c => c.Name == "models");
    }

    /// <summary>Another model in the project can be opened, and the open one has no button to.</summary>
    [Fact]
    public void AnotherModelCanBeOpenedFromItsRow()
    {
        var session = Project();
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", In("project", "models", "free.json"), "--from-example", "free-flight"]));
        var view = new ProjectViewModel(session);
        Assert.True(view.Refresh());

        var other = Assert.Single(view.Models, r => r.CanOpen);
        Assert.Equal(In("project", "models", "free.json"), other.FullPath);
        Assert.Single(view.Models, r => r.Open);
    }

    /// <summary>A setting added, tied, freed and taken out, and each of those taken back and put back, is a list of commands that makes the same model.</summary>
    [Fact]
    public void EveryStepBackAndForthOfASettingIsACommand()
    {
        var session = Project();
        var tree = new ModelTreeViewModel(session);
        var copy = In("copy.json");
        var start = session.Journal.Content;
        ParameterRow Row(string name) => tree.Parameters.Single(p => p.Name == name);

        Assert.True(tree.Add("spare depth", "3", "mm"), tree.Status);
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row("spareDepth"), "= turningDepth / 2"));
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row("spareDepth"), "4"));
        Assert.True(tree.Remove(Row("spareDepth")), tree.Status);

        for (var step = 0; step < 4; step++)
        {
            Assert.True(tree.Undo(), tree.Status);
        }

        for (var step = 0; step < 3; step++)
        {
            Assert.True(tree.Redo(), tree.Status);
        }

        foreach (var action in session.Actions.Where(a => a.Entry is not null))
        {
            File.WriteAllText(copy, action.Entry!.Before);
            Assert.StartsWith("einzel parameter ", action.Command, StringComparison.Ordinal);
            Assert.Equal(0, Replay(action.Command.Replace(session.Journal.ModelPath, copy, StringComparison.Ordinal)));
            Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse(Einzel.Io.ModelJson.Write(Einzel.Io.ModelJson.Parse(action.Entry.After))), System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(copy))), action.Command);
        }

        Assert.Equal(11, session.Actions.Count(a => a.Entry is not null));
        Assert.NotEqual(start, session.Journal.Content);
    }

    /// <summary>A redo refused because the file was changed by something else shows what it was changed to.</summary>
    [Fact]
    public void ARedoRefusedShowsWhatTheFileHolds()
    {
        var session = Project();
        var tree = new ModelTreeViewModel(session);
        ParameterRow Depth() => tree.Parameters.Single(p => p.Name == "turningDepth");

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Depth(), "40"));
        Assert.True(tree.Undo());
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", session.Journal.ModelPath, "--set", "turningDepth=33"]));

        Assert.False(tree.Redo());
        Assert.Contains("nothing to put back", tree.Status, StringComparison.Ordinal);
        Assert.Equal("33", Depth().Shown);
    }

    /// <summary>A setting added with a formula is in the list it was added to.</summary>
    [Fact]
    public void ASettingAddedWithAFormulaIsListed()
    {
        var tree = new ModelTreeViewModel(Project());

        Assert.True(tree.Add("half depth", "= turningDepth / 2", "mm"), tree.Status);
        Assert.Contains(tree.Listed, p => p.Name == "halfDepth");
        Assert.StartsWith("Added.", tree.Status, StringComparison.Ordinal);
    }

    /// <summary>A file a model names in two ways is one file, and is copied once.</summary>
    [Fact]
    public void AFileNamedTwoWaysIsCopiedOnce()
    {
        var from = In("from", "cad.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", from, "--from-example", "segmented-quad-cad"]));

        var text = File.ReadAllText(from);
        var named = System.Text.RegularExpressions.Regex.Match(text, "\"file\": *\"([^\"]+)\"");
        Assert.True(named.Success);

        var file = named.Groups[1].Value;
        var second = text.IndexOf(named.Value, named.Index + named.Length, StringComparison.Ordinal);
        Assert.True(second > 0);
        File.WriteAllText(from, text[..second] + named.Value.Replace(file, "./" + file, StringComparison.Ordinal) + text[(second + named.Length)..]);

        var made = ProjectCommands.New(In("to", "cad.json"), "model", from);

        Assert.Single(made.Companions, c => Path.GetFileName(c) == Path.GetFileName(file));
        Assert.Equal(File.ReadAllBytes(In("from", file)), File.ReadAllBytes(In("to", file)));
    }

    /// <summary>A copy that could not be finished takes back what it had made, a read-only file too, and says what stopped it.</summary>
    [Fact]
    public void AHalfMadeCopyIsTakenBack()
    {
        var from = In("from", "tube.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", from, "--from-example", "drift-tube-gas-flow"]));
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(from))!;
        document["transport"]!["gas"]!["velocityField"] = new System.Text.Json.Nodes.JsonObject { ["path"] = "flow.vti" };
        document["transport"]!["gas"]!["pressureField"] = new System.Text.Json.Nodes.JsonObject { ["path"] = "pressure.vti", ["unit"] = "Pa" };
        File.WriteAllText(from, document.ToJsonString());
        File.WriteAllText(In("from", "flow.vti"), "the gas");
        File.WriteAllText(In("from", "pressure.vti"), "how much of it");
        File.SetAttributes(In("from", "flow.vti"), FileAttributes.ReadOnly);

        try
        {
            using (new FileStream(In("from", "pressure.vti"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var refused = Assert.Throws<EinzelException>(() => ProjectCommands.New(In("to", "tube.json"), "model", from));
                Assert.Contains("pressure.vti", refused.Error.Constraint, StringComparison.Ordinal);
            }

            Assert.Empty(Directory.GetFiles(In("to")));

            // The window takes back a whole copy it could not open in the same way.
            Assert.Throws<InvalidOperationException>(() => ShellSession.New<ShellSession>(
                In("to", "tube.json"), ModelSource.Model, from, Person, _ => throw new InvalidOperationException("no")));
            Assert.Empty(Directory.GetFiles(In("to")));
        }
        finally
        {
            foreach (var path in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }
    }
}
