using System.Globalization;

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

    /// <summary>With the corners open, another box shows the outline the view is along, as the first did; one chosen by hand stays while the box does.</summary>
    [Fact]
    public void AnotherBoxShowsTheOutlineTheViewIsAlong()
    {
        var path = Path.Combine(_root, "boxes.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        Assert.Equal(0, Einzel.Cli.Program.Main(["electrode", "add", path, "--name", "other", "--shape", "box", "--at-mm", "20,0,0", "--size-mm", "4,8,8", "--volts", "0"]));
        var editor = new ElectrodeEditor(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        double[] side = [.. new ViewportCamera(ViewportCommand.Execute(path), ViewportPicture.Views["side"]).Matrix(1.5)];

        editor.Select(Clicked("plate"));
        editor.See(side, 900, 600);
        Assert.Equal('z', editor.Outline);
        editor.Select(Clicked("other"));
        Assert.Equal('x', editor.Outline);
        editor.See(side, 900, 600);
        Assert.Equal('z', editor.Outline);

        editor.Outline = 'y';
        editor.Select(Clicked("other"));
        editor.See(side, 900, 600);
        Assert.Equal('y', editor.Outline);
        editor.CornersPutAway();
        editor.See(side, 900, 600);
        Assert.Equal('z', editor.Outline);
    }

    /// <summary>A ring with RF is offered a row that alternates, and the line journaled says so.</summary>
    [Fact]
    public void ARowOfRingsWithRfAlternates()
    {
        var path = Path.Combine(_root, "guide.json");
        ProjectCommands.New(path, "template", "empty-round-box");
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "ringSizeX=2"]));

        // A generator in the field, and none of it on this ring.
        Assert.Equal(0, Einzel.Cli.Program.Main(["electrode", "set", path, "--name", "ring", "--rf-volts", "40", "--rf-mhz", "1"]));
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "ringAmplitude=0"]));
        var editor = new ElectrodeEditor(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        editor.Select(Clicked("ring"));
        Assert.False(editor.Alternates);

        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "ringAmplitude=40"]));
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        editor = new ElectrodeEditor(session);
        editor.Select(Clicked("ring"));
        Assert.True(editor.Alternates);
        Assert.True(editor.Repeat(editor.RowForm(), true), editor.Status);
        Assert.EndsWith(" --alternate", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Contains("mod(copy, 2)", File.ReadAllText(path), StringComparison.Ordinal);
    }

    /// <summary>A ring is shaped into a cone from its card and by a drag, each change a command that makes the same file when it is run again.</summary>
    [Theory]
    [InlineData("empty-round-box", "ring", null)]
    [InlineData("empty-3d-box", "plate", 'y')]
    public void AnElectrodeIsShapedByItsCorners(string template, string name, char? along)
    {
        var path = Path.Combine(_root, "shaped.json");
        ProjectCommands.New(path, "template", template);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        var made = File.ReadAllText(path);

        editor.Select(Clicked(name));
        Assert.True(editor.HasCorners);
        Assert.Null(editor.OutlineHeld(false));
        Assert.Equal(along is null ? 0 : 3, editor.OutlineWays.Count);
        editor.Outline = along;
        Assert.Equal(along ?? 'z', editor.OutlineHeld(true));
        Assert.Equal(["corner 1", "corner 2", "corner 3", "corner 4"], editor.Corners.Select(c => c.Label));

        // Where it is, and somewhere else.
        editor.Choose(2);
        var form = editor.CornerForm();
        Assert.Equal(along is null ? ["Along the axis, mm", "From the axis, mm"] : ["x, mm", "z, mm"], form.Select(f => f.Label));
        Assert.False(editor.PutCorner(form));
        form[0].Value = Moved(form[0].Value, 2.5);
        Assert.True(editor.PutCorner(form), editor.Status);
        editor.Select(Clicked(name));
        Assert.Equal(2, editor.Corner);
        Assert.Equal(form.Select(f => f.Value), editor.CornerForm().Select(f => f.Value));

        // An outline shows its corners without being asked.
        Assert.NotNull(editor.OutlineHeld(false));

        Assert.True(editor.AddCorner(), editor.Status);
        editor.Select(Clicked(name));
        Assert.Equal(3, editor.Corner);
        Assert.Equal(5, editor.Corners.Count);

        var step = new ElectrodeStep('c', 1.0, [0.0, 0.0, 0.0]) { Corner = new CornerChange(3, [1.0, -0.5]) };
        Assert.Equal(along is null ? "corner 3 +1 mm along the axis, -0.5 mm out from the axis" : "corner 3 +1 mm along x, -0.5 mm along z", editor.Said(step));
        Assert.True(editor.Make(step), editor.Status);
        Assert.StartsWith("a new corner after corner 3, +1 mm", editor.Said(step with { Corner = step.Corner with { Adds = true } }), StringComparison.Ordinal);
        editor.Select(Clicked(name));

        // The last one taken out leaves the one before it chosen.
        editor.Choose(5);
        Assert.True(editor.RemoveCorner(), editor.Status);
        editor.Select(Clicked(name));
        Assert.Equal(4, editor.Corner);
        Assert.Equal(4, editor.Corners.Count);

        form = editor.CornerForm();
        form[1].Value = "far";
        Assert.False(editor.PutCorner(form));
        Assert.True(editor.Refused);

        var now = File.ReadAllText(path);
        File.WriteAllText(path, made);

        var commands = session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel electrode corner", StringComparison.Ordinal)).ToList();

        foreach (var command in commands)
        {
            Assert.Equal(0, Einzel.Cli.Program.Main([.. command.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(w => w.Trim('"'))]));
        }

        Assert.Equal(4, commands.Count);

        // Each is said whole in the history, both ways a corner went and that one was made or taken out.
        Assert.Equal(
            [$"{name}: corner 2 +2.5 mm", $"{name}: a new corner after corner 2, half way to the next", $"{name}: corner 3 +1 mm", $"{name}: corner 5 taken out"],
            session.Journal.Entries.Select(e => e.Description.Split(" along")[0]));
        Assert.EndsWith(editor.Said(step), session.Journal.Entries[2].Description, StringComparison.Ordinal);
        Assert.Equal(now, File.ReadAllText(path));

        static string Moved(string shown, double by) =>
            (double.Parse(shown, CultureInfo.InvariantCulture) + by).ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>A curve in an outline is listed and cannot be moved, and one of a set is shaped by where that one is.</summary>
    [Fact]
    public void ACurveIsNotACorner()
    {
        var path = Path.Combine(_root, "trap.json");
        ProjectCommands.New(path, "template", "linear-ion-trap");
        var editor = new ElectrodeEditor(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));

        // The form opens on the first that can be moved, for each electrode chosen.
        editor.Select(Clicked("detectorLeft"));
        editor.Choose(4);
        editor.Select(Clicked("rodXPlusUpper"));
        Assert.Equal(2, editor.Corner);
        Assert.True(editor.CornerMoves);
        editor.Choose(4);
        editor.Select(Clicked("detectorLeft"));
        Assert.Equal(1, editor.Corner);
        editor.Select(Clicked("rodXPlusUpper"));
        var curve = editor.Corners.Single(c => c.Label.Contains("a curve of", StringComparison.Ordinal));
        editor.Choose(curve.Number);
        Assert.False(editor.CornerMoves);
        Assert.Empty(editor.CornerForm());
        Assert.False(editor.PutCorner([]));

        ProjectCommands.New(Path.Combine(_root, "funnel.json"), "template", "ion-funnel");
        editor = new ElectrodeEditor(new ShellSession(Path.Combine(_root, "funnel.json"), new JournalAuthor("tester", AuthorKind.Human)));
        editor.Select(Clicked("ring-0"));
        var first = editor.CornerForm()[0].Value;
        editor.Select(Clicked("ring-3"));
        Assert.NotEqual(first, editor.CornerForm()[0].Value);
    }

    /// <summary>What was left as it was shown stays to the last digit, the history says a move whole, and another electrode starts afresh.</summary>
    [Fact]
    public void OnlyWhatWasTypedMoves()
    {
        var path = Path.Combine(_root, "trap.json");
        ProjectCommands.New(path, "template", "linear-ion-trap");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);

        // Corner 5 of this rod is at 5.751953125 mm along x, which its box shows to six places.
        editor.Select(Clicked("rodXPlusUpper"));
        editor.Choose(5);
        var form = editor.CornerForm();
        form[1].Value = "0.2";
        Assert.True(editor.PutCorner(form), editor.Status);
        Assert.Contains("--by-mm 0,0.075", session.Actions.Last(a => a.Command.StartsWith("einzel electrode", StringComparison.Ordinal)).Command, StringComparison.Ordinal);

        path = Path.Combine(_root, "box.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        editor = new ElectrodeEditor(session);
        editor.Select(Clicked("plate"));
        Assert.True(editor.Copy("0", "-22", "0"), editor.Status);
        editor.Outline = 'y';
        editor.Select(Clicked("plate2"));
        Assert.Equal('x', editor.Outline);

        editor.Select(Clicked("plate"));
        Assert.True(editor.Move("1", "0.5", "0"), editor.Status);
        var said = session.Journal.Entries[^1].Description;
        Assert.Contains("1 mm along x", said, StringComparison.Ordinal);
        Assert.Contains("0.5 mm along y", said, StringComparison.Ordinal);
    }

    /// <summary>A second frequency is made from the card, by the command line it journals, and the other electrodes have a box for it.</summary>
    [Fact]
    public void ASecondFrequencyIsMadeFromTheCard()
    {
        // A field with no RF is given its first by the box, and has no use for this.
        _editor.Select(Clicked("center"));
        Assert.False(_editor.TakesAnother);
        Assert.False(_editor.AddGenerator(_editor.GeneratorForm()));

        var path = Path.Combine(_root, "rods.json");
        ProjectCommands.New(path, "template", "quadrupole-rf");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        var before = File.ReadAllText(path);
        editor.Select(Clicked("rodXPlus"));
        Assert.True(editor.TakesAnother);

        // Nothing is made without the volts.
        var form = editor.GeneratorForm();
        Assert.Equal(["excite", "0.1", ""], form.Select(f => f.Value));
        Assert.False(editor.AddGenerator(form));
        Assert.Contains("volts", editor.Status, StringComparison.Ordinal);

        form[^1].Value = "4";
        Assert.True(editor.AddGenerator(form), editor.Status);
        editor.Select(Clicked("rodXPlus"));
        Assert.Contains(editor.Holds, h => h == ("excite", "Amplitude of 'excite', V", "4"));
        Assert.Equal("excite2", editor.GeneratorForm()[0].Value);
        var line = session.Actions[^1].Command;
        var made = File.ReadAllText(path);

        editor.Select(Clicked("rodXMinus"));
        Assert.Contains(editor.Holds, h => h == ("excite", "Amplitude of 'excite', V", "0"));
        Assert.True(editor.SetVolts("excite", "-4"), editor.Status);

        // The line journaled does what the card did.
        File.WriteAllText(path, before);
        Assert.Equal(0, ProjectWorkTests.Replay(line));
        Assert.Equal(made, File.ReadAllText(path));

        // And with names that look like flags.
        File.WriteAllText(path, before);
        session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        editor = new ElectrodeEditor(session);
        editor.Select(Clicked("rodXPlus"));
        Assert.True(editor.Rename("--rod"), editor.Status);
        before = File.ReadAllText(path);
        editor.Select(Clicked("--rod"));
        form[0].Value = "--tickle";
        Assert.True(editor.AddGenerator(form), editor.Status);
        made = File.ReadAllText(path);
        File.WriteAllText(path, before);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. session.Actions[^1].Command.Split(' ').Skip(1).Select(w => w.Trim('"'))]));
        Assert.Equal(made, File.ReadAllText(path));
    }

    /// <summary>A row is made from the card, by the command line it journals, and what is no number of electrodes is said.</summary>
    [Fact]
    public void ARowIsMadeFromTheCard()
    {
        var path = Path.Combine(_root, "rings.json");
        ProjectCommands.New(path, "template", "empty-round-box");
        Assert.Equal(0, Einzel.Cli.Program.Main(["outline", path, "--set", "ringSizeX=4"]));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        var before = File.ReadAllText(path);

        Assert.Empty(editor.RowForm());
        editor.Select(Clicked("ring"));
        Assert.True(editor.Repeats);
        Assert.False(editor.Alternates);

        // 48 to 52 mm of a box 100 long.
        var form = editor.RowForm();
        Assert.Equal([("count", "5"), ("by0", "8"), ("by1", "0"), ("step", "0")], form.Select(f => (f.Key, f.Value)));

        foreach (var no in new[] { "1", "2.5", "1001" })
        {
            form[0].Value = no;
            Assert.False(editor.Repeat(form, false));
            Assert.Contains("whole number, 2 to 1000", editor.Status, StringComparison.Ordinal);
        }

        form[0].Value = "3";
        form.Single(f => f.Key == "step").Value = "-12.5";
        Assert.True(editor.Repeat(form, false), editor.Status);
        Assert.Equal(("ring-0", 0), editor.Made);

        editor.Select(Clicked("ring-1"));
        Assert.Equal("ring", editor.Target!.Name);
        Assert.False(editor.Repeats);
        Assert.Empty(editor.RowForm());
        Assert.False(editor.Repeat(form, false));

        var made = File.ReadAllText(path);
        var command = Assert.Single(session.Actions.Select(a => a.Command), c => c.StartsWith("einzel electrode repeat", StringComparison.Ordinal));
        File.WriteAllText(path, before);
        Assert.Equal(0, Einzel.Cli.Program.Main(command.Split(' ')[1..].Select(w => w.Trim('"')).ToArray()));
        Assert.Equal(made, File.ReadAllText(path));
    }

    /// <summary>One that is turned is cut from the card too, along its own axes, which the card says; the line that did it does it again.</summary>
    [Fact]
    public void AHoleIsCutInATurnedOneFromTheCard()
    {
        var path = Path.Combine(_root, "tilted.json");
        ProjectCommands.New(path, "template", "empty-3d-box");

        var editor = new ElectrodeEditor(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        editor.Select(Clicked("plate"));
        Assert.Null(editor.HoleNote);

        File.WriteAllText(path, ElectrodeCommand.Turn(path, "plate", "z", 33.0).Text);
        var before = File.ReadAllText(path);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        editor = new ElectrodeEditor(session);
        editor.Select(Clicked("plate"));
        Assert.Contains("'plate' is turned", editor.HoleNote, StringComparison.Ordinal);

        // The boxes are of the plate as it was: 30 by 4 by 18 about (50, 11, 0).
        Assert.Equal(1, editor.HoleWay);
        Assert.Equal(["4.5", "50", "0"], editor.HoleForm(0, 1).Select(f => f.Value));
        Assert.True(editor.Cut(1, editor.HoleForm(0, 1)), editor.Status);

        var made = File.ReadAllText(path);
        Assert.Contains("holesTurn", made, StringComparison.Ordinal);
        var command = Assert.Single(session.Actions.Select(a => a.Command), c => c.StartsWith("einzel electrode cut", StringComparison.Ordinal));
        File.WriteAllText(path, before);
        Assert.Equal(0, Einzel.Cli.Program.Main(command.Split(' ')[1..].Select(w => w.Trim('"')).ToArray()));
        Assert.Equal(made, File.ReadAllText(path));
    }

    /// <summary>
    /// A hole is offered where the ions meet the electrode, the thin way through it; one is cut and filled in from the card, and the
    /// lines that did it do it again.
    /// </summary>
    [Fact]
    public void AHoleIsCutAndFilledFromTheCard()
    {
        var path = Path.Combine(_root, "plate.json");
        ProjectCommands.New(path, "template", "empty-3d-box");

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        var before = File.ReadAllText(path);

        editor.Select(Clicked("plate"));
        Assert.Equal(["through x", "through y", "through z"], editor.HoleWays);
        Assert.Equal(1, editor.HoleWay);
        Assert.Empty(editor.Holes);

        // 30 by 4 by 18 mm about (50, 11, 0).
        Assert.Equal([("radius", "Radius, mm", "4.5"), ("at0", "Middle x, mm", "50"), ("at2", "Middle z, mm", "0")],
            editor.HoleForm(0, 1).Select(f => (f.Key, f.Label, f.Value)));
        Assert.Equal([("Size y, mm", "2"), ("Size z, mm", "9"), ("Middle y, mm", "11"), ("Middle z, mm", "0")],
            editor.HoleForm(1, 0).Select(f => (f.Label, f.Value)));

        var round = editor.HoleForm(0, 1);
        round[1].Value = "wide";
        Assert.False(editor.Cut(1, round));
        Assert.Equal("Middle x is a number, and 'wide' is not one.", editor.Status);
        round[1].Value = "45";
        Assert.True(editor.Cut(1, round), editor.Status);

        var slot = editor.HoleForm(1, 1);
        slot.Single(f => f.Key == "at0").Value = "58";
        slot.Single(f => f.Key == "size0").Value = "3";
        editor.Select(Clicked("plate"));
        Assert.Equal(["the hole"], editor.Holes);
        Assert.True(editor.Cut(1, slot), editor.Status);
        editor.Select(Clicked("plate"));
        Assert.Equal(["hole 1", "hole 2"], editor.Holes);
        Assert.True(editor.Fill(0), editor.Status);
        editor.Select(Clicked("plate"));
        Assert.Equal(["the hole"], editor.Holes);
        Assert.False(editor.Fill(1));

        var made = File.ReadAllText(path);
        var commands = session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel electrode", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, commands.Count);
        File.WriteAllText(path, before);

        foreach (var command in commands)
        {
            Assert.Equal(0, Einzel.Cli.Program.Main(command.Split(' ')[1..].Select(w => w.Trim('"')).ToArray()));
        }

        Assert.Equal(made, File.ReadAllText(path));

        // A ring has a bore, and nowhere to cut.
        ProjectCommands.New(Path.Combine(_root, "round.json"), "template", "empty-round-box");
        var rings = new ElectrodeEditor(new ShellSession(Path.Combine(_root, "round.json"), new JournalAuthor("tester", AuthorKind.Human)));
        rings.Select(Clicked(ElectrodeCommand.List(Path.Combine(_root, "round.json")).Electrodes[0].Name));
        Assert.Empty(rings.HoleWays);
        Assert.Equal(-1, rings.HoleWay);
        Assert.Empty(rings.HoleForm(0, 0));
    }

    /// <summary>What is offered first in a cross-section is a slit that the ions fly through.</summary>
    /// <remarks>It had been half of the plate each way: a pocket inside the metal, with the ions still stopped at its face.</remarks>
    [Theory]
    [InlineData("1,32", 17.0, new[] { "3", "8" })]
    [InlineData("40,2", 50.0, new[] { "10", "6" })]
    public void InACrossSectionTheHoleOfferedGoesRightThrough(string size, double x, string[] sizes)
    {
        var path = Path.Combine(_root, "slit.json");
        ProjectCommands.New(path, "template", "empty-flat-box");
        Assert.Equal(0, Einzel.Cli.Program.Main(
            ["electrode", "add", path, "--name", "exit", "--shape", "rectangle", "--at-mm", string.Create(CultureInfo.InvariantCulture, $"{x},-2"), "--size-mm", size, "--volts", "0"]));

        var editor = new ElectrodeEditor(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        editor.Select(Clicked("exit"));

        Assert.Equal(1, editor.HoleKind);

        var slit = editor.HoleForm(editor.HoleKind, 0);
        Assert.Equal(sizes, slit.Where(f => f.Key.StartsWith("size", StringComparison.Ordinal)).Select(f => f.Value));
        Assert.True(editor.Cut(0, slit), editor.Status);

        // Nothing is left of the plate on the line through the middle of the slit, from one face to the other and beyond.
        var model = Einzel.Core.Model.ModelValidator.Validate(Einzel.Io.ModelJson.Parse(File.ReadAllText(path))).Model!;
        var plate = model.Fields[0].Solve!.Electrodes.Single(e => e.Name == "exit");
        var thin = size.StartsWith('1') ? (X: 1.0, Y: 0.0) : (X: 0.0, Y: 1.0);
        var middle = slit.Where(f => f.Key.StartsWith("at", StringComparison.Ordinal)).Select(f => double.Parse(f.Value, CultureInfo.InvariantCulture)).ToArray();

        for (var mm = -2.0; mm <= 2.0; mm += 0.05)
        {
            Assert.True(plate.SignedDistance((middle[0] + (mm * thin.X)) * 1e-3, (middle[1] + (mm * thin.Y)) * 1e-3) > 0.0, $"{mm}");
        }

        Assert.True(plate.Contains((middle[0] + (6.0 * thin.Y)) * 1e-3, (middle[1] + (6.0 * thin.X)) * 1e-3));
    }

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
        Assert.Null(_editor.Made);
        Assert.True(_editor.Move("-1.5", "", null));

        var form = _editor.Form(0, "rectangle");
        form.Single(f => f.Key == "name").Value = "guard ring";
        form.Single(f => f.Key == "volts").Value = "-12.5";
        Assert.True(_editor.Add(0, "rectangle", form), _editor.Status);
        Assert.Equal(("guard ring", 0), _editor.Made);

        _editor.Select(Clicked("guard ring"));
        Assert.True(_editor.MoveBy([0.7, -0.4, 0.0]), _editor.Status);
        Assert.True(_editor.Resize("high-y", " 0.35 "), _editor.Status);
        Assert.Null(_editor.Made);
        Assert.True(_editor.Make(new ElectrodeStep('x', -0.05, [0.0, 0.0, 0.0]) { Face = "low-x" }), _editor.Status);
        Assert.True(_editor.SetVolts(null, " 33.5 "), _editor.Status);
        Assert.Null(_editor.Made);
        Assert.True(_editor.Copy("3", "", ""), _editor.Status);
        Assert.Equal(("guard ring2", 0), _editor.Made);
        Assert.True(_editor.Remove());

        var made = File.ReadAllText(_path);
        var commands = _session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel electrode", StringComparison.Ordinal)).ToList();

        Assert.Equal(9, commands.Count);
        Assert.Equal(9, _session.Journal.Entries.Count);

        File.WriteAllText(_path, before);

        foreach (var command in commands)
        {
            // Split as a shell does, where a quoted name with a space is one word.
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(_path));
    }

    /// <summary>
    /// There is a box for each thing an electrode holds and only for those, and setting one is journaled as the line that
    /// sets the same.
    /// </summary>
    [Fact]
    public void WhatAnElectrodeHoldsIsSetByItself()
    {
        _editor.Select(Clicked("center"));
        Assert.Equal([((string?)null, "Potential, V", "500"), ("", "RF amplitude, V", "0")], _editor.Holds);
        Assert.False(_editor.SetVolts(null, "high"));
        Assert.Contains("'high' is not one", _editor.Status, StringComparison.Ordinal);
        Assert.False(_editor.SetVolts(null, "500.0"));
        Assert.Empty(_editor.Status);
        Assert.False(_editor.SetVolts("rf", "5"));
        Assert.Empty(_session.Journal.Entries);

        var trap = Path.Combine(_root, "trap.json");
        ProjectCommands.New(trap, "template", "linear-ion-trap");
        var before = File.ReadAllText(trap);
        var session = new ShellSession(trap, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);

        editor.Select(Clicked("rodYPlusLeft"));
        var rf = editor.Holds.Single(h => h.Drive == "rf");
        Assert.Equal("Amplitude of 'rf', V", rf.Label);
        Assert.True(editor.SetVolts("rf", "300"), editor.Status);
        Assert.Contains("Only 'rodYPlusLeft' was changed", editor.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("rfAmplitude", editor.Status, StringComparison.Ordinal);
        Assert.False(editor.Refused);
        editor.Select(Clicked("rodYPlusLeft"));
        Assert.Equal("300", editor.Holds.Single(h => h.Drive == "rf").Value);
        Assert.NotEmpty(editor.Status);

        var made = File.ReadAllText(trap);
        var line = session.Actions.Select(a => a.Command).Single(c => c.StartsWith("einzel electrode set", StringComparison.Ordinal));
        File.WriteAllText(trap, before);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(w => w.Trim('"'))]));
        Assert.Equal(made, File.ReadAllText(trap));

        // A note on a change is gone once the change is undone; a refusal is told from one.
        File.WriteAllText(trap, before);
        session = new ShellSession(trap, new JournalAuthor("tester", AuthorKind.Human));
        editor = new ElectrodeEditor(session);
        editor.Select(Clicked("rodYPlusLeft"));
        Assert.True(editor.SetVolts("rf", "300"), editor.Status);
        session.Undo();
        editor.Select(Clicked("rodYPlusLeft"));
        Assert.Empty(editor.Status);
        Assert.False(editor.SetVolts("rf", "x"));
        Assert.True(editor.Refused);
        editor.Select(Clicked("rodYPlusLeft"));
        Assert.True(editor.Refused);

        // RF for an electrode of a field that has none makes the generator, and the line journaled does the same.
        var lens = Path.Combine(_root, "plain.json");
        ProjectCommands.New(lens, "template", "einzel-lens");
        before = File.ReadAllText(lens);
        session = new ShellSession(lens, new JournalAuthor("tester", AuthorKind.Human));
        editor = new ElectrodeEditor(session);
        editor.Select(Clicked("center"));
        Assert.False(editor.SetVolts("", "0"));
        Assert.True(editor.SetVolts("", "150"), editor.Status);
        Assert.Contains("generator at 1 MHz", editor.Status, StringComparison.Ordinal);
        Assert.Contains("rf frequency", editor.Status, StringComparison.OrdinalIgnoreCase);
        editor.Select(Clicked("center"));
        Assert.Equal([((string?)null, "Potential, V", "500"), ("", "RF amplitude, V", "150")], editor.Holds);

        // The next is on the same one.
        editor.Select(Clicked("entrance"));
        Assert.True(editor.SetVolts("", "-150"), editor.Status);
        made = File.ReadAllText(lens);
        File.WriteAllText(lens, before);

        foreach (var one in session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel electrode set", StringComparison.Ordinal)))
        {
            Assert.Equal(0, Einzel.Cli.Program.Main([.. one.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(w => w.Trim('"'))]));
        }

        Assert.Equal(made, File.ReadAllText(lens));

        // A printed board has no box for it.
        var pair = Path.Combine(_root, "pair.json");
        ProjectCommands.New(pair, "template", "planar-mirror-pair");
        var boards = new ElectrodeEditor(new ShellSession(pair, new JournalAuthor("tester", AuthorKind.Human)));
        boards.Select(Clicked(ElectrodeCommand.List(pair).Electrodes.First(e => e.Shape == "edgeProfile").Name));
        Assert.NotNull(boards.Target);
        Assert.Empty(boards.Holds);

        // Rings that differ in their potential have none to set, and can still all be given the same RF.
        var analyzer = Path.Combine(_root, "analyzer.json");
        ProjectCommands.New(analyzer, "template", "tims-analyzer");
        var ring = ElectrodeCommand.List(analyzer).Electrodes.First(e => e.Copies > 1 && e.Volts is null);
        var chain = new ElectrodeEditor(new ShellSession(analyzer, new JournalAuthor("tester", AuthorKind.Human)));
        chain.Select(Clicked(ring.Name + "-3"));
        Assert.Equal([("", "RF amplitude, V", "0")], chain.Holds);
        Assert.True(chain.SetVolts("", "80"), chain.Status);

        // A stack whose rings differ has nothing that is one number.
        var stack = Path.Combine(_root, "funnel.json");
        ProjectCommands.New(stack, "template", "ion-funnel");
        var rings = new ElectrodeEditor(new ShellSession(stack, new JournalAuthor("tester", AuthorKind.Human)));
        rings.Select(Clicked("ring-3"));
        Assert.Empty(rings.Holds);
        Assert.Contains("under Instrument", rings.HoldsAbout, StringComparison.Ordinal);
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

    /// <summary>One ring of a stack is still the one selected after the stack is moved; a copy of the stack is selected.</summary>
    [Fact]
    public void TheRingMovedStaysSelected()
    {
        var funnel = Path.Combine(_root, "stack.json");
        ProjectCommands.New(funnel, "template", "traveling-wave-guide");
        var editor = new ElectrodeEditor(new ShellSession(funnel, new JournalAuthor("tester", AuthorKind.Human)));
        var selection = new ElectrodeSelection();

        selection.Show(ViewportCommand.Execute(funnel));
        var ring = ViewportElectrodes.Of(ViewportCommand.Execute(funnel)).First(e => e.Name.EndsWith("-7", StringComparison.Ordinal));
        selection.Click(ring);
        editor.Select(selection.Selected);

        Assert.True(editor.MoveBy([0.0, 0.05, 0.0]), editor.Status);
        selection.Expect(editor.Made);
        selection.Show(ViewportCommand.Execute(funnel));
        Assert.Equal(ring.Name, selection.Selected!.Name);
    }

    /// <summary>
    /// A model file that is held by another program, or gone, is a reason on the card and not an
    /// exception out of a click, which would take the window with it.
    /// </summary>
    [Fact]
    public void AFileThatCannotBeReadIsAReason()
    {
        _editor.Select(Clicked("center"));
        var form = _editor.Form(0, "rectangle");

        void AllRefused(string says)
        {
            foreach (var change in new Func<bool>[]
            {
                () => _editor.MoveBy([1.0, 0.0, 0.0]), () => _editor.Copy("1", "", ""), _editor.Remove, () => _editor.Add(0, "rectangle", form),
            })
            {
                Assert.False(change());
                Assert.StartsWith("Not done: ", _editor.Status, StringComparison.Ordinal);
                Assert.Contains(says, _editor.Status, StringComparison.Ordinal);
            }
        }

        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            AllRefused("lens.json");
            Assert.Empty(_editor.Elements);
        }

        // Written to only at the end of a change, and that is refused the same way.
        File.SetAttributes(_path, FileAttributes.ReadOnly);

        try
        {
            if (OperatingSystem.IsWindows())
            {
                AllRefused("lens.json");
            }
        }
        finally
        {
            File.SetAttributes(_path, FileAttributes.Normal);
        }

        Assert.True(_editor.MoveBy([1.0, 0.0, 0.0]), _editor.Status);
        File.Delete(_path);
        AllRefused("lens.json");

        _editor.Select(Clicked("center"));
        Assert.Contains("cannot be read just now", _editor.About, StringComparison.Ordinal);
    }

    /// <summary>The form asks for what the shape needs, in the words for where it goes.</summary>
    [Fact]
    public void TheFormAsksForWhatTheShapeNeeds()
    {
        Assert.Equal("ring", ElectrodeEditor.ShapeName("rectangle", radial: true));
        Assert.Equal("rectangle", ElectrodeEditor.ShapeName("rectangle", radial: false));
        Assert.Equal(["Name", "Potential, V", "Middle along, mm", "Length along, mm", "Inner radius, mm", "Outer radius, mm"], _editor.Form(0, "rectangle").Select(f => f.Label));
        Assert.Equal(["Name", "Potential, V", "Middle along, mm", "Middle from the axis, mm", "Radius, mm"], _editor.Form(0, "disk").Select(f => f.Label));

        // As filled in, and the line journaled for it makes the same ring.
        var before = File.ReadAllText(_path);
        var form = _editor.Form(0, "rectangle").ToList();
        string[] typed = ["guard", "12", "33", "2", "7.5", "11"];
        foreach (var (field, value) in form.Zip(typed))
        {
            field.Value = value;
        }

        Assert.True(_editor.Add(0, "rectangle", form), _editor.Status);
        var guard = ElectrodeCommand.List(_path).Electrodes.Single(e => e.Name == "guard");
        Assert.Equal([32.0, 7.5, 34.0, 11.0], guard.LowMm!.Concat(guard.HighMm!).Select(v => Math.Round(v, 9)));
        var made = File.ReadAllText(_path);
        Assert.Contains("--at-mm 33 --volts 12 --name guard --size-mm 2 --inner-mm 7.5 --outer-mm 11", _session.Actions[^1].Command, StringComparison.Ordinal);
        _session.Undo();
        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Equal(made, ElectrodeCommand.Add(_path, new NewElectrode("rectangle", [33.0]) { Name = "guard", Volts = 12.0, SizeMm = [2.0], InnerMm = 7.5, OuterMm = 11.0 }).Text);

        var volume = Path.Combine(_root, "gap.json");
        ProjectCommands.New(volume, "example", "parallel-plate-gap-3d");
        var other = new ElectrodeEditor(new ShellSession(volume, new JournalAuthor("tester", AuthorKind.Human)));

        Assert.Equal(["name", "volts", "at0", "at1", "at2", "radius", "length", "axis"], other.Form(0, "cylinder").Select(f => f.Key));
        Assert.True(other.Add(0, "cylinder", other.Form(0, "cylinder")), other.Status);
    }

    /// <summary>A ring in a volume is asked for by its bore, its outside and its length, and a curved plate by where it begins and ends as well.</summary>
    [Fact]
    public void ACurvedPlateIsAdded()
    {
        var path = Path.Combine(_root, "sector.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        var empty = File.ReadAllText(path);

        var form = editor.Form(0, "ring").ToList();
        Assert.Equal(["name", "volts", "at0", "at1", "at2", "inner", "outer", "length", "axis", "from", "to"], form.Select(f => f.Key));

        // As it is offered, all the way round, and nothing in the model of angles.
        Assert.True(editor.Add(0, "ring", form), editor.Status);
        Assert.DoesNotContain("HalfTurns", File.ReadAllText(path), StringComparison.Ordinal);
        session.Undo();
        Assert.Equal(empty, File.ReadAllText(path));

        form = [.. editor.Form(0, "ring")];
        string[] typed = ["outer", "8", "45", "-2", "0", "6", "7", "5", "z", "0", "90"];
        foreach (var (field, value) in form.Zip(typed))
        {
            field.Value = value;
        }

        Assert.True(editor.Add(0, "ring", form), editor.Status);
        Assert.Contains(
            "--shape ring --element 0 --at-mm 45,-2,0 --volts 8 --name outer --inner-mm 6 --outer-mm 7 --length-mm 5 --axis z --from-deg 0 --to-deg 90",
            session.Actions[^1].Command, StringComparison.Ordinal);
        var made = ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == "outer");
        Assert.Equal([45.0, -2.0, -2.5, 52.0, 5.0, 2.5], made.LowMm!.Concat(made.HighMm!).Select(v => Math.Round(v, 9)));

        form[9].Value = "late";
        Assert.False(editor.Add(0, "ring", form));
    }

    /// <summary>A change of size that cannot stand, or is not a number, changes nothing and says why.</summary>
    [Fact]
    public void ASizeThatCannotBeSaysWhy()
    {
        var before = File.ReadAllText(_path);

        Assert.False(_editor.Resize("high-x", 1.0));
        _editor.Select(Clicked("center"));

        foreach (var (typed, why) in new[] { ("", "number of millimeters"), ("wide", "number of millimeters"), ("0", "other than zero"), ("20", "occupy the same space"), ("-24", "nothing would be left") })
        {
            Assert.False(_editor.Resize("high-x", typed));
            Assert.Contains(why, _editor.Status, StringComparison.Ordinal);
        }

        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Empty(_session.Journal.Entries);
    }

    /// <summary>What a drag has done is said in the electrode's own terms: a ring has a bore and an outside.</summary>
    [Fact]
    public void ADragSaysWhatItHasDone()
    {
        _editor.Select(Clicked("center"));

        string Grown(string face, double mm) => _editor.Said(new ElectrodeStep(face[^1], mm, [0.0, 0.0, 0.0]) { Face = face });

        Assert.Equal("+1.5 mm outward", _editor.Said(new ElectrodeStep('y', 1.5, [0.0, 1.5, 0.0])));
        Assert.Equal("1.5 mm larger at its outside", Grown("high-y", 1.5));
        Assert.Equal("0.2 mm smaller at its bore", Grown("low-y", -0.2));
        Assert.Equal("0.2 mm larger at its low x side", Grown("low-x", 0.2));
        Assert.Equal("1 mm smaller in radius", Grown(ElectrodeCommand.Radius, -1.0));
        Assert.Equal("12 degrees longer where it ends", Grown(ElectrodeCommand.Ends, 12.0));
        Assert.Equal("5 degrees shorter where it begins", Grown(ElectrodeCommand.Begins, -5.0));
    }

    /// <summary>A curved plate is made longer from its card by degrees, and the line journaled is the command that does it.</summary>
    [Fact]
    public void ACurvedPlateIsMadeLongerByDegrees()
    {
        var path = Path.Combine(_root, "arc.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        File.WriteAllText(path, ElectrodeCommand.Add(
            path, new NewElectrode("ring", [50.0, 0.0, 0.0]) { Name = "arc", InnerMm = 4.0, OuterMm = 6.0, LengthMm = 4.0, Axis = "z", FromDegrees = 10.0, ToDegrees = 90.0, Volts = 5.0 }).Text);

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        editor.Select(Clicked("arc"));

        Assert.Equal(["where it begins", "where it ends"], ElectrodeCommand.Find(path, "arc", 0)!.Faces.TakeLast(2).Select(editor.FaceName));
        Assert.Equal("mm mm deg deg", string.Join(' ', ElectrodeCommand.Find(path, "arc", 0)!.Faces.TakeLast(4).Select(ElectrodeEditor.GrowsBy)));

        Assert.False(editor.Resize("ends", "wide"));
        Assert.Contains("number of degrees", editor.Status, StringComparison.Ordinal);

        Assert.True(editor.Resize("ends", "15"), editor.Status);
        Assert.EndsWith("--name arc --element 0 --face ends --grow-deg 15", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Contains("arcEndsAt 90 to 105 deg", session.Journal.Entries[^1].Description, StringComparison.Ordinal);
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

        // The picture stays up while the model is broken, and its rings can still be asked about.
        File.WriteAllText(funnel, OutlineCommand.WithParameter(funnel, "ringPitch", -5.0));
        set.Select(Clicked("ring-7"));
        Assert.Equal("ring", set.Target?.Name);
        Assert.Contains("all of it moves together", set.About, StringComparison.Ordinal);

        set.Select(Clicked("gone"));
        Assert.Contains("has no gone", set.About, StringComparison.Ordinal);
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

    /// <summary>A potential that is another setting's is refused by that setting's name and what it would be, and not by the number typed alone.</summary>
    [Fact]
    public void ARefusalNamesTheSettingItIsOf()
    {
        _editor.Select(Clicked("center"));

        Assert.False(_editor.SetVolts(null, "30000"));
        Assert.StartsWith("Not done, because then center potential would be 30000 V, and ", _editor.Status, StringComparison.Ordinal);
    }

    /// <summary>A path with something in it that a command line reads as more than a letter is quoted, and the line runs.</summary>
    /// <param name="folder">The folder the model is in.</param>
    [Theory]
    [InlineData("a&b")]
    [InlineData("(lab) $x")]
    [InlineData("one;two")]
    public void APathIsQuotedWhereItHasTo(string folder)
    {
        var path = Path.Combine(_root, folder, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        editor.Select(Clicked("center"));

        Assert.True(editor.SetVolts(null, "450"), editor.Status);
        Assert.Contains($"\"{path}\"", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{_path}\"", _session.Actions.Select(a => a.Command));
    }

    /// <summary>An edit put back is journaled as the command that made it, which nothing else can say of a new electrode.</summary>
    [Fact]
    public void WhatIsPutBackIsTheCommandThatMadeIt()
    {
        _editor.Select(Clicked("center"));
        Assert.True(_editor.Copy("3", "", ""), _editor.Status);

        var made = (File.ReadAllText(_path), _session.Actions[^1].Command);
        Assert.StartsWith("einzel electrode copy ", made.Command, StringComparison.Ordinal);

        _session.Undo();
        _session.Redo();

        Assert.Equal(made, (File.ReadAllText(_path), _session.Actions[^1].Command));
    }

    /// <summary>An electrode called something else stays selected, by a line of the journal, and why one was not goes with the next change.</summary>
    [Fact]
    public void AnElectrodeIsRenamedFromItsCard()
    {
        _editor.Select(Clicked("center"));
        Assert.False(_editor.Rename("center"));
        Assert.False(_editor.Rename("entrance"));
        Assert.True(_editor.Refused);
        Assert.Contains("already", _editor.Status, StringComparison.Ordinal);

        _editor.Select(Clicked("center"));
        Assert.True(_editor.Refused);

        Assert.True(_editor.Rename(" middle ring "), _editor.Status);
        Assert.Equal(("middle ring", 0), _editor.Made);
        Assert.EndsWith("--name center --element 0 --as \"middle ring\"", _session.Actions[^1].Command, StringComparison.Ordinal);

        _editor.Select(Clicked("middle ring"));
        Assert.NotNull(_editor.Target);

        Assert.False(_editor.Move("far", null, null));
        Assert.True(_editor.Refused);
        _session.Edit("something else", ElectrodeCommand.Move(_session.Journal.ModelPath, "middle ring", [0.1, 0.0]).Text);
        _editor.Select(Clicked("middle ring"));
        Assert.Empty(_editor.Status);
    }

    /// <summary>What can be turned lists the axes it turns about, and a turn is journaled as the command that makes it; the lens's rings list none.</summary>
    [Fact]
    public void AnElectrodeIsTurnedByWhatIsTyped()
    {
        _editor.Select(Clicked("center"));
        Assert.Empty(_editor.TurnWays);
        Assert.False(_editor.Turn(0, "5"));

        var path = Path.Combine(_root, "box.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);

        editor.Select(Clicked("plate"));
        Assert.Equal(["about x", "about y", "about z"], editor.TurnWays);

        foreach (var typed in new[] { "", "a bit", null })
        {
            Assert.False(editor.Turn(1, typed));
            Assert.Contains("number of degrees", editor.Status, StringComparison.Ordinal);
        }

        Assert.False(editor.Turn(3, "5"));
        Assert.True(editor.Turn(1, " -12.5 "), editor.Status);
        Assert.EndsWith(" --name plate --element 0 --about y --degrees -12.5", session.Actions[^1].Command, StringComparison.Ordinal);

        editor.Select(Clicked("plate"));
        Assert.Equal(["about x", "about y", "about z"], editor.TurnWays);
    }

    /// <summary>What a card's box holds may be a formula, with the settings called what the list calls them, and the card says it is one.</summary>
    [Theory]
    [InlineData("= rod RF / 2")]
    [InlineData("rodRF / 2")]
    public void WhatAnElectrodeHoldsCanFollowASetting(string typed)
    {
        var tree = new ModelTreeViewModel(_session);
        Assert.True(tree.Add("rod RF", "300", "V"), tree.Status);
        Assert.Contains(tree.Parameters, p => p.Label == "rod RF");

        var before = File.ReadAllText(_path);
        _editor.Select(Clicked("center"));
        Assert.Null(_editor.FormulaOf(null));
        Assert.True(_editor.SetVolts(null, typed), _editor.Status);
        Assert.True(_editor.SetVolts(string.Empty, "= -rod RF"), _editor.Status);
        _editor.Select(Clicked("center"));

        Assert.Equal([((string?)null, "Potential, V", "150"), ("", "RF amplitude, V", "-300")], _editor.Holds);
        Assert.Equal(("= rodRF / 2", "= -rodRF"), (_editor.FormulaOf(null), _editor.FormulaOf(string.Empty)));

        var made = File.ReadAllText(_path);
        File.WriteAllText(_path, before);

        foreach (var line in _session.Actions.Select(a => a.Command).Where(c => c.StartsWith("einzel electrode set", StringComparison.Ordinal)))
        {
            Assert.Equal(0, Einzel.Cli.Program.Main([.. System.Text.RegularExpressions.Regex.Matches(line, "\"([^\"]*)\"|\\S+").Skip(1).Select(m => m.Value.Trim('"'))]));
        }

        Assert.Equal(made, File.ReadAllText(_path));
    }

    /// <summary>The form for a new electrode takes a formula as a card does, and says on itself, and not on the selected electrode's card, what it refuses.</summary>
    [Fact]
    public void ANewElectrodeCanFollowASetting()
    {
        var tree = new ModelTreeViewModel(_session);
        Assert.True(tree.Add("ring step", "10", "V"), tree.Status);

        var (element, volume, _) = _editor.Elements[0];
        var shape = ElectrodeCommand.Shapes(volume)[0];
        ElectrodeField[] Filled(string volts) => [.. _editor.Form(element, shape).Select(f => new ElectrodeField(f.Key, f.Label, f.Key == "volts" ? volts : f.Key == "name" ? "back" : f.Value))];

        _editor.Select(Clicked("center"));
        Assert.False(_editor.Add(element, shape, Filled("many")));
        Assert.Equal(("Potential is a number, and 'many' is not one. Or start with = for a formula.", true, true), (_editor.Status, _editor.Refused, _editor.StatusOfAdding));

        // Typed over, it is the card's own again.
        Assert.False(_editor.SetVolts(null, "many"));
        Assert.False(_editor.StatusOfAdding);

        Assert.True(_editor.Add(element, shape, Filled("= 9 * ring step")), _editor.Status);
        Assert.False(_editor.StatusOfAdding);
        Assert.Equal("9 * ringStep", ElectrodeCommand.List(_path).Electrodes.Single(e => e.Name == "back").Formula);
        Assert.Contains("--volts \"= 9 * ringStep\"", _session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>What a formula gives already is said to come from it, where the box had been left as it was with no word.</summary>
    [Fact]
    public void TheValueAFormulaGivesIsSaidToBeTheFormulas()
    {
        _editor.Select(Clicked("entrance"));
        Assert.True(_editor.SetVolts(null, "= centerPotential / 2"), _editor.Status);
        _editor.Select(Clicked("entrance"));

        var before = File.ReadAllText(_path);
        var held = _editor.Holds.Single(h => h.Drive is null).Value;

        Assert.False(_editor.SetVolts(null, held));
        Assert.Contains("goes on following it", _editor.Status, StringComparison.Ordinal);
        Assert.Contains("/ 2", _editor.Status, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(_path));
    }

    /// <summary>A name that looks like a flag is journaled so that the line runs, and one with a quote in it is not journaled as a line at all.</summary>
    [Fact]
    public void AnAwkwardNameIsJournaledSoThatItRuns()
    {
        var start = File.ReadAllText(_path);

        _editor.Select(Clicked("entrance"));
        Assert.True(_editor.Rename("--first"), _editor.Status);

        var line = _session.Actions[^1].Command;
        var renamed = File.ReadAllText(_path);

        Assert.EndsWith(" --as=--first", line, StringComparison.Ordinal);

        // The line, run on the model as it was, makes the model there is.
        File.WriteAllText(_path, start);
        Assert.Equal(0, Einzel.Cli.Program.Main([.. line.Split(' ').Skip(1).Select(w => w.Trim('"'))]));
        Assert.Equal(renamed, File.ReadAllText(_path));

        // The old name is in the line as well as the new one.
        var path = Path.Combine(_root, "quoted.json");
        File.WriteAllText(path, start.Replace("\"entrance\"", "\"en\\\"t\"", StringComparison.Ordinal));
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        editor.Select(Clicked("en\"t"));
        Assert.True(editor.Rename("plain"), editor.Status);
        Assert.DoesNotContain("electrode rename", session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>A form filled in again takes the new values, except where somebody had typed.</summary>
    [Fact]
    public void AFormFilledInAgainKeepsWhatWasTyped()
    {
        ElectrodeField Box(string key, string value) => new(key, key, value);

        var kept = ElectrodeEditor.Kept([Box("x", "50"), Box("y", "7"), Box("d", "2")], ["50", "10", "2"], [Box("x", "53"), Box("y", "10"), Box("d", "3")]);

        Assert.Equal([("x", "53"), ("y", "7"), ("d", "3")], kept.Select(f => (f.Key, f.Value)));

        // Boxes for another shape of hole are other boxes.
        Assert.Equal(["4"], ElectrodeEditor.Kept([Box("x", "9")], ["50"], [Box("width", "4")]).Select(f => f.Value));
    }

}
