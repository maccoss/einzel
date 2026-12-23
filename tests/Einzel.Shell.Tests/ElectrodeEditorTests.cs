using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>Moving, copying, removing and adding electrodes from the window.</summary>
public sealed class ElectrodeEditorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-editor").FullName;
    private readonly string _path;
    private readonly ShellSession _session;
    private readonly ElectrodeEditor _editor;

    public ElectrodeEditorTests()
    {
        _path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(_path, "template", "einzel-lens");
        _session = new ShellSession(_path, new JournalAuthor("tester", AuthorKind.Human));
        _editor = new ElectrodeEditor(_session);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static ElectrodeHolding Clicked(string name) => new(name, 0, false, []);

    /// <summary>
    /// Every change made here is journaled as a command line, and those lines run on the model as it
    /// was opened make the model as it is.
    /// </summary>
    [Fact]
    public void WhatWasDoneCanBeDoneAgainFromTheJournal()
    {
        var before = File.ReadAllText(_path);

        _editor.Select(Clicked("center"));
        Assert.True(_editor.MoveBy([0.30000000000000004, 0.0, 0.0]));
        Assert.True(_editor.Move("-1.5", "", null));

        var form = _editor.Form(0, "rectangle");
        form.Single(f => f.Key == "name").Value = "guard ring";
        form.Single(f => f.Key == "volts").Value = "-12.5";
        Assert.True(_editor.Add(0, "rectangle", form), _editor.Status);
        Assert.Equal(("guard ring", 0), _editor.Made);

        _editor.Select(Clicked("guard ring"));
        Assert.True(_editor.MoveBy([0.7, -0.4, 0.0]), _editor.Status);
        Assert.True(_editor.Copy("3", "", ""), _editor.Status);
        Assert.Equal(("guard ring2", 0), _editor.Made);
        Assert.True(_editor.Remove());

        var made = File.ReadAllText(_path);
        var commands = _session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel electrode", StringComparison.Ordinal)).ToList();

        Assert.Equal(6, commands.Count);
        Assert.Equal(6, _session.Journal.Entries.Count);

        File.WriteAllText(_path, before);

        foreach (var command in commands)
        {
            // Split as a shell does, where a quoted name with a space is one word.
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(_path));
    }

    /// <summary>What cannot stand changes nothing and says why; what is typed wrong is said to be.</summary>
    [Fact]
    public void WhatCannotStandChangesNothing()
    {
        var before = File.ReadAllText(_path);

        _editor.Select(Clicked("center"));
        Assert.False(_editor.MoveBy([20.0, 0.0, 0.0]));
        Assert.Contains("because then 'center' and 'exit' occupy the same space", _editor.Status, StringComparison.Ordinal);

        Assert.False(_editor.Move("1,5", "", ""));
        Assert.Contains("'1,5' is not one", _editor.Status, StringComparison.Ordinal);
        Assert.False(_editor.Move("", " ", null));
        Assert.Contains("at least one axis", _editor.Status, StringComparison.Ordinal);

        var form = _editor.Form(0, "disk");
        form.Single(f => f.Key == "radius").Value = "wide";
        Assert.False(_editor.Add(0, "disk", form));
        Assert.Contains("Radius is a number, and 'wide' is not one", _editor.Status, StringComparison.Ordinal);

        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Empty(_session.Journal.Entries);

        // And undo takes back the one that did.
        Assert.True(_editor.MoveBy([1.0, 0.0, 0.0]));
        _session.Undo();
        Assert.Equal(before, File.ReadAllText(_path));
    }

    /// <summary>The form asks for what the shape needs, in the words for where it goes.</summary>
    [Fact]
    public void TheFormAsksForWhatTheShapeNeeds()
    {
        Assert.Equal("ring", ElectrodeEditor.ShapeName("rectangle", radial: true));
        Assert.Equal("rectangle", ElectrodeEditor.ShapeName("rectangle", radial: false));
        Assert.Equal(["Name", "Potential, V", "Middle along, mm", "Middle outward, mm", "Size along, mm", "Size outward, mm"], _editor.Form(0, "rectangle").Select(f => f.Label));

        var volume = Path.Combine(_root, "gap.json");
        ProjectCommands.New(volume, "example", "parallel-plate-gap-3d");
        var other = new ElectrodeEditor(new ShellSession(volume, new JournalAuthor("tester", AuthorKind.Human)));

        Assert.Equal(["name", "volts", "at0", "at1", "at2", "radius", "length", "axis"], other.Form(0, "cylinder").Select(f => f.Key));
        Assert.True(other.Add(0, "cylinder", other.Form(0, "cylinder")), other.Status);
    }

    /// <summary>What is said about the electrode chosen: which ways it goes, and that a set goes together.</summary>
    [Fact]
    public void WhatIsSaidOfTheElectrodeChosen()
    {
        _editor.Select(Clicked("center"));
        Assert.Equal(["along", "outward", null], "xyz".Select(_editor.AxisLabel));
        Assert.Null(_editor.About);

        _editor.Select(null);
        Assert.Null(_editor.Target);
        Assert.False(_editor.MoveBy([1.0, 0.0, 0.0]));

        var funnel = Path.Combine(_root, "funnel.json");
        ProjectCommands.New(funnel, "template", "ion-funnel");
        var set = new ElectrodeEditor(new ShellSession(funnel, new JournalAuthor("tester", AuthorKind.Human)));
        set.Select(Clicked("ring-7"));
        Assert.Contains("ring is one of a set of 24", set.About, StringComparison.Ordinal);
    }

    /// <summary>
    /// A drag moves the electrode only while Move is in and only where it starts on it; any other
    /// button or key means what it always did.
    /// </summary>
    [Fact]
    public void OnlyADragOfTheElectrodeMovesIt()
    {
        Assert.Equal(ViewportDrag.Electrode, ViewportGestures.On(ViewportDrag.Turn, moving: true, onSelected: true));
        Assert.Equal(ViewportDrag.Turn, ViewportGestures.On(ViewportDrag.Turn, moving: false, onSelected: true));
        Assert.Equal(ViewportDrag.Turn, ViewportGestures.On(ViewportDrag.Turn, moving: true, onSelected: false));
        Assert.Equal(ViewportDrag.Move, ViewportGestures.On(ViewportDrag.Move, moving: true, onSelected: true));
        Assert.Equal(ViewportDrag.ZoomBox, ViewportGestures.On(ViewportDrag.ZoomBox, moving: true, onSelected: true));
    }

    /// <summary>An electrode just added is selected by the first picture it is in, once.</summary>
    [Fact]
    public void WhatWasAddedIsSelectedWhenItIsDrawn()
    {
        var selection = new ElectrodeSelection();
        selection.Show(ViewportCommand.Execute(_path));
        selection.Click(ViewportElectrodes.Of(ViewportCommand.Execute(_path)).First(e => e.Name == "exit"));

        selection.Expect(("center", 0));
        Assert.Equal("exit", selection.Selected!.Name);
        selection.Show(ViewportCommand.Execute(_path));
        Assert.Equal("center", selection.Selected!.Name);

        selection.Click(null);
        selection.Show(ViewportCommand.Execute(_path));
        Assert.Null(selection.Selected);
    }
}
