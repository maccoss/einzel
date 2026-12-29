using System.IO;

using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>
/// The extension manager's own decisions, which are LIC-2's second half: an extension
/// carries a license and the manager surfaces it.
/// </summary>
/// <remarks>
/// The listing itself is <see cref="ExtensionCommand"/>'s. What is pinned here is what a
/// reader sees, and two of those matter more than the rest: an <b>undeclared</b> license
/// says so rather than showing blank, and the sandbox's <b>unenforced</b> containment
/// reaches the pane. The second is the one a window would most plausibly drop, since it is
/// a safety statement with no row of its own.
/// </remarks>
public sealed class ExtensionsViewModelTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-shell-ext", Guid.NewGuid().ToString("N"));

    private readonly string _elsewhere = Path.Combine(
        Path.GetTempPath(), "einzel-shell-loose", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }

        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, recursive: true);
        }
    }

    private string Project()
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));
        return Path.Combine(_root, "models", "reflectron.json");
    }

    private ShellSession Session() =>
        new(Project(), new JournalAuthor("test", AuthorKind.Human));

    /// <summary>Scaffolds an extension, then optionally strips its declared license.</summary>
    private void Register(string name, bool withLicense)
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["ext", "register", name, "--project", _root]));

        var manifest = Path.Combine(_root, "extensions", name, "extension.json");
        Assert.True(File.Exists(manifest), manifest);

        if (withLicense)
        {
            return;
        }

        // An extension that declares nothing. This is the case the pane exists for, and
        // `ext register` scaffolds a license precisely so it is not the default.
        var text = File.ReadAllText(manifest);
        using var document = System.Text.Json.JsonDocument.Parse(text);
        var stripped = new System.Text.Json.Nodes.JsonObject();

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (string.Equals(property.Name, "license", StringComparison.Ordinal))
            {
                continue;
            }

            stripped[property.Name] = System.Text.Json.Nodes.JsonNode.Parse(property.Value.GetRawText());
        }

        File.WriteAllText(manifest, stripped.ToJsonString());
    }

    /// <summary>
    /// LIC-2: a declared license is shown, and an undeclared one says NOT DECLARED rather
    /// than showing an empty cell. A reader cannot recompute this field for themselves, so
    /// the extension most worth asking about must not be the one whose row is quietest.
    /// </summary>
    [Fact]
    public void AnUndeclaredLicenseSaysSoRatherThanShowingNothing()
    {
        var session = Session();
        Register("declared", withLicense: true);
        Register("silent", withLicense: false);

        var manager = new ExtensionsViewModel(session);
        Assert.True(manager.Refresh());

        var declared = Assert.Single(manager.Extensions, e => e.Name == "declared");
        var silent = Assert.Single(manager.Extensions, e => e.Name == "silent");

        output.WriteLine($"declared: '{declared.License}' (declared {declared.LicenseDeclared})");
        output.WriteLine($"silent:   '{silent.License}' (declared {silent.LicenseDeclared})");
        output.WriteLine($"status:   {manager.Status}");

        Assert.True(declared.LicenseDeclared);
        Assert.NotEqual("NOT DECLARED", declared.License);
        Assert.False(string.IsNullOrWhiteSpace(declared.License));

        Assert.False(silent.LicenseDeclared);
        Assert.Equal("NOT DECLARED", silent.License);

        Assert.Equal(1, manager.Undeclared);
        Assert.Contains("no declared license", manager.Status, StringComparison.Ordinal);
    }

    /// <summary>
    /// The containment gaps reach the pane. `einzel ext list` prints them on stderr on every
    /// listing, because a containment measure claimed and not applied is worse than one
    /// absent and known to be; a window that dropped them would be the shell weakening a
    /// statement the command layer refuses to weaken.
    /// </summary>
    [Fact]
    public void WhatTheSandboxDoesNotEnforceReachesThePane()
    {
        var session = Session();
        Register("sandboxed", withLicense: true);

        var manager = new ExtensionsViewModel(session);
        Assert.True(manager.Refresh());

        foreach (var gap in manager.Unenforced)
        {
            output.WriteLine($"not enforced: {gap}");
        }

        Assert.NotEmpty(manager.Unenforced);

        // The three the runner names. Asserted by substance rather than by count, so adding
        // a fourth gap does not fail this and removing one of these does.
        var all = string.Join(" ", manager.Unenforced).ToUpperInvariant();
        Assert.Contains("NETWORK", all, StringComparison.Ordinal);
        Assert.Contains("ANY FILE", all, StringComparison.Ordinal);
        Assert.Contains("MEMORY", all, StringComparison.Ordinal);

        // Each in a sentence, and none left out: a measure this has no words for is shown as the command prints it.
        Assert.Equal(session.Extensions().UnenforcedContainment.Count, manager.Unenforced.Count);
        Assert.All(manager.Unenforced, said => Assert.StartsWith("It ", said, StringComparison.Ordinal));

        // The enum name as the command reports it; the pane counts sandboxed case-insensitively.
        Assert.Equal("sandboxed", Assert.Single(manager.Extensions).Trust, ignoreCase: true);
    }

    /// <summary>A model saved anywhere has its extensions beside it, as it has its results and studies.</summary>
    /// <remarks>
    /// The window refused these alone, saying that the model was in no project, of a folder whose results its Project tab
    /// was listing. The way out it offered was to make a project and copy the model into it.
    /// </remarks>
    [Fact]
    public void AModelSavedAnywhereCanHaveAnExtension()
    {
        _ = Session();

        // Out of the project, and not only out of its models folder: a project is found by walking up.
        Directory.CreateDirectory(_elsewhere);
        var loose = Path.Combine(_elsewhere, "loose.json");
        File.Copy(Path.Combine(_root, "models", "reflectron.json"), loose);

        var session = new ShellSession(loose, new JournalAuthor("test", AuthorKind.Human));
        var manager = new ExtensionsViewModel(session);

        Assert.False(manager.Refresh());
        Assert.Contains("press Make", manager.Status, StringComparison.Ordinal);

        Assert.True(manager.Make("mine"), manager.Status);
        output.WriteLine(manager.Status);

        Assert.Equal("mine", Assert.Single(manager.Extensions).Name);
        Assert.True(File.Exists(Path.Combine(_elsewhere, "extensions", "mine", "extension.py")));

        // The same folder everything else of the model's is in, and where a study looks for it.
        Assert.Equal(Path.GetFullPath(session.Project().Root), Path.GetFullPath(_elsewhere));
        Assert.Contains(StudyCommand.Choices(loose).Figures, f => f.Name == "ext:mine");
    }

    /// <summary>
    /// Amendment 25: every shell action is journaled as the CLI invocation that would
    /// reproduce it, so a human's session hands over to an agent in one vocabulary.
    /// </summary>
    [Fact]
    public void ReadingTheListIsJournaledAsTheCommandThatWouldReproduceIt()
    {
        var session = Session();
        Register("declared", withLicense: true);

        Assert.True(new ExtensionsViewModel(session).Refresh());

        var commands = session.Actions.Select(a => a.Command).ToList();
        output.WriteLine(string.Join("\n", commands));

        Assert.Contains($"einzel ext list --project {_root}", commands);
    }

    /// <summary>
    /// An extension is made, tried on the open model and offered to a scan, each journaled as the command that does it. Its own
    /// error reaches the reader.
    /// </summary>
    [Fact]
    public async Task AFigureOfOnesOwnIsMadeTriedAndScanned()
    {
        var session = Session();
        var view = new ExtensionsViewModel(session);

        Assert.False(view.Make("  "));
        Assert.False(view.Make("two words"));
        Assert.Contains("cannot be an extension's name", view.Status, StringComparison.Ordinal);
        Assert.Empty(view.Extensions);

        Assert.True(view.Make(" sharpness "), view.Status);
        Assert.Contains("Scan offers it as ext:sharpness", view.Status, StringComparison.Ordinal);
        Assert.Contains($"einzel ext register sharpness --from-model {session.Journal.ModelPath} --project {_root}", session.Actions.Select(a => a.Command));

        Assert.False(view.Make("sharpness"));
        Assert.Contains("already exists", view.Status, StringComparison.Ordinal);

        Einzel.Cli.Tests.ExtensionRoom.Give(_root, "sharpness");

        var row = Assert.Single(view.Extensions);
        Assert.True(await view.TryAsync(row), view.Tried);
        output.WriteLine(view.Tried);
        Assert.StartsWith("sharpness answered -8", view.Tried, StringComparison.Ordinal);
        Assert.Contains("It was given resolvingPower 8", view.Tried, StringComparison.Ordinal);
        Assert.Contains(", flightTime 1.01805E-05, in SI units.", view.Tried, StringComparison.Ordinal);
        Assert.Equal($"einzel ext test sharpness --from-model {session.Journal.ModelPath} --project {_root}", session.Actions[^1].Command);

        var scan = new ScanViewModel(session);
        scan.Refresh();
        Assert.Equal("Computed by extension 'sharpness', not by the engine.", scan.Figures.Single(f => f.Name == "ext:sharpness").Description);

        // What it answers is read as a study reads it, and what it says when it fails is its author's to see.
        var file = Path.Combine(session.ExtensionFolder(row.Directory), "extension.py");
        await File.WriteAllTextAsync(file, "def run(payload):\n    return {'answer': 1}\n");
        Assert.False(await view.TryAsync(row));
        output.WriteLine(view.Tried);
        Assert.Contains("value", view.Tried, StringComparison.Ordinal);

        await File.WriteAllTextAsync(file, "def run(payload):\n    raise ValueError('not yet written')\n");
        Assert.False(await view.TryAsync(row));
        Assert.Contains("not yet written", view.Tried, StringComparison.Ordinal);

        // One of a kind that gives no number is not offered as a figure, and a manifest that cannot be read keeps no model from being scanned.
        Assert.Equal(0, Einzel.Cli.Program.Main(["ext", "register", "shape", "--kind", "geometry", "--project", _root]));
        scan.Refresh();
        Assert.Equal(["ext:sharpness"], scan.Figures.Where(f => f.Name.StartsWith("ext:", StringComparison.Ordinal)).Select(f => f.Name));

        await File.WriteAllTextAsync(Path.Combine(_root, "extensions", "shape", "extension.json"), "{");
        scan.Refresh();
        Assert.Contains(scan.Figures, f => f.Name == "flightTime");
    }

    /// <summary>One is made for the model that is open, and for no model in particular where that one has a mistake in it.</summary>
    [Fact]
    public async Task OneIsMadeForTheModelThatIsOpen()
    {
        Project();
        var tube = Path.Combine(_root, "models", "tube.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", tube, "--from-example", "drift-tube-diffusion"]));

        var view = new ExtensionsViewModel(new ShellSession(tube, new JournalAuthor("test", AuthorKind.Human)));
        Assert.True(view.Make("arriving"), view.Status);
        Einzel.Cli.Tests.ExtensionRoom.Give(_root, "arriving");
        Assert.True(await view.TryAsync(Assert.Single(view.Extensions)), view.Tried);
        Assert.Contains("It was given transmission", view.Tried, StringComparison.Ordinal);

        var wrong = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(tube))!;
        wrong["source"] = null;
        await File.WriteAllTextAsync(tube, wrong.ToJsonString());
        var session = new ShellSession(tube, new JournalAuthor("test", AuthorKind.Human));
        var mended = new ExtensionsViewModel(session);
        Assert.True(mended.Make("later"), mended.Status);
        Assert.Contains($"einzel ext register later --project {_root}", session.Actions.Select(a => a.Command));
    }

    /// <summary>One that was made where the list cannot be read says both, and a manifest that is held open is said and not thrown.</summary>
    [Fact]
    public void WhatKeepsTheListFromBeingReadIsSaid()
    {
        var session = Session();
        var view = new ExtensionsViewModel(session);
        var broken = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "extensions", "broken")).FullName, "extension.json");
        File.WriteAllText(broken, "{");

        Assert.True(view.Make("sharpness"));
        output.WriteLine(view.Status);
        Assert.StartsWith("made sharpness, and the extensions cannot be listed: ", view.Status, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_root, "extensions", "sharpness", "extension.json")));

        using var held = new FileStream(broken, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.False(view.Refresh());
        Assert.NotEmpty(view.Status);
    }
}
