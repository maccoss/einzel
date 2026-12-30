using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>The card of the source, detector or recording plane that was clicked.</summary>
public sealed class PlaceEditorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-place").FullName;
    private readonly string _path;
    private readonly ShellSession _session;
    private readonly PlaceEditor _editor;

    public PlaceEditorTests()
    {
        _path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(_path, "template", "einzel-lens");
        File.WriteAllText(_path, PlaneCommand.Add(_path, null, null, "way out").Text);
        _session = new ShellSession(_path, new JournalAuthor("tester", AuthorKind.Human));
        _editor = new PlaceEditor(_session);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private PlacedMark Mark(PlaceKind kind) => ViewportMarks.Of(ViewportCommand.Execute(_path)).First(m => m.Kind == kind);

    /// <summary>Each change is journaled as a command line, and those lines make the same model of the one that was opened.</summary>
    [Fact]
    public void WhatWasDoneCanBeDoneAgainFromTheJournal()
    {
        var before = File.ReadAllText(_path);

        _editor.Click(Mark(PlaceKind.Source));
        Assert.True(_editor.MoveBy([0.0, 0.30000000000000004, 0.0]), _editor.Refused);
        Assert.False(_editor.Remove());
        _editor.Click(Mark(PlaceKind.Detector));
        Assert.True(_editor.Move(" 1.5", "", null), _editor.Refused);
        _editor.Click(Mark(PlaceKind.Plane));
        Assert.True(_editor.MoveBy([-2.0, 0.0, 0.0]), _editor.Refused);
        Assert.True(_editor.Remove(), _editor.Refused);

        var made = File.ReadAllText(_path);
        var commands = _session.Actions.Select(a => a.Command).Where(c => c.Contains(" move ", StringComparison.Ordinal) || c.Contains(" remove ", StringComparison.Ordinal)).ToList();

        Assert.Equal(4, commands.Count);
        Assert.Contains("--plane \"way out\"", commands[2], StringComparison.Ordinal);

        File.WriteAllText(_path, before);

        foreach (var command in commands)
        {
            var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(made, File.ReadAllText(_path));
    }

    /// <summary>A magnet is added from its list, moved and removed from its card, and each is a command; it is not pointed, and its strength is a setting there is.</summary>
    [Fact]
    public void AMagnetIsMovedAndRemovedFromItsCard()
    {
        var before = File.ReadAllText(_path);
        var list = new MagnetsViewModel(_session);
        Assert.Empty(list.Rows);
        Assert.True(list.Add(), list.Refused);
        Assert.Equal("Remove magnet 1", Assert.Single(list.Rows).Removes);

        // Its settings are called by the number of the field, which is not the number of the magnet.
        Assert.Equal("field 2 in the settings below", list.Rows[0].Note);
        Assert.Contains(new ModelTreeViewModel(_session).Parameters, p => p.Label == "magnetic field z of field 2");

        _editor.Click(Mark(PlaceKind.Magnet));
        Assert.False(_editor.Turnable);
        Assert.False(_editor.Sized);
        Assert.DoesNotContain("round handle", _editor.Hint, StringComparison.Ordinal);
        Assert.Contains(new ModelTreeViewModel(_session).Parameters, p => p.Name == _editor.Setting && p.Label.StartsWith("magnetic field z", StringComparison.Ordinal));

        var scene = ViewportCommand.Execute(_path);
        double[] flat = [0.02, 0, 0, 0, 0, 0.02, 0, 0, 0, 0, 0.001, 0, -1.0, 0, 0, 1];
        var (lines, handles) = ViewportMarks.Selected(scene, _editor.Selected!, null, flat, 800, 600);
        Assert.Equal(["low-x", "high-x", "low-y", "high-y"], handles.Select(h => h.Face));
        Assert.Contains("square handle", _editor.Hint, StringComparison.Ordinal);
        Assert.Equal(9, lines.Count(line => line.All(double.IsFinite)));

        // A side of it is dragged as an electrode's face is.
        var mark = _editor.Selected!;
        var side = ViewportMarks.Resize(mark, handles[1], 2.0 * handles[1].AcrossPx, 0.0);
        Assert.Equal("Magnet 1: 2 mm larger at its high x side", _editor.Said(side));
        var during = PlaceEditor.Draw(_path, _session.Solves, mark, side, solve: true);
        Assert.Equal(mark.Magnet!.HighMm[0] + 2.0, during.Scene!.Ends!.Magnets[0].HighMm[0], 9);
        Assert.True(_editor.Make(side), _editor.Refused);
        Assert.EndsWith(" --magnet \"magnet 1\" --face high-x --grow-mm 2", _session.Actions[^1].Command, StringComparison.Ordinal);

        Assert.True(_editor.Move("1", null, "-2"), _editor.Refused);
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.Equal("Magnet 1", _editor.Selected?.Title);
        Assert.True(_editor.Remove(), _editor.Refused);
        list.Refresh();
        Assert.Empty(list.Rows);
        Assert.Equal(before, File.ReadAllText(_path));

        string[] said = ["einzel magnet add ", "einzel magnet move ", "einzel magnet remove "];
        Assert.All(said, s => Assert.Contains(_session.Actions, a => a.Command.StartsWith(s, StringComparison.Ordinal)));
        Assert.Contains(_session.Actions, a => a.Command.EndsWith("--magnet \"magnet 1\" --by-mm 1,0,-2", StringComparison.Ordinal));
    }

    /// <summary>What is selected stays selected in the next picture, where it is by then, and goes when it is no longer there.</summary>
    [Fact]
    public void TheSameThingStaysSelected()
    {
        _editor.Click(Mark(PlaceKind.Plane));
        var was = _editor.Selected!.PointMm[0];

        Assert.True(_editor.Removable);
        Assert.True(_editor.MoveBy([3.0, 0.0, 0.0]));
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.Equal(was + 3.0, _editor.Selected!.PointMm[0], 9);

        Assert.True(_editor.Remove());

        // Gone at once: pressed again before the picture is drawn, nothing else is taken out.
        Assert.Null(_editor.Selected);
        Assert.False(_editor.Remove());
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.Null(_editor.Selected);
        Assert.Equal(string.Empty, _editor.Hint);
        Assert.False(_editor.MoveBy([1.0, 0.0, 0.0]));
    }

    /// <summary>What is typed for an axis the card has no box for goes nowhere.</summary>
    [Fact]
    public void OnlyTheAxesOfferedAreMovedAlong()
    {
        _editor.Click(Mark(PlaceKind.Detector));
        Assert.Equal("x", _editor.Selected!.Axes);
        Assert.True(_editor.Move("1", "5", "not a number"), _editor.Refused);
        Assert.EndsWith("--by-mm 1,0,0", _session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.False(_editor.Move("", "5", ""));
    }

    /// <summary>What was typed that is no distance says so and changes nothing; the next click clears it.</summary>
    [Fact]
    public void WhatIsNoDistanceIsSaid()
    {
        var before = File.ReadAllText(_path);
        _editor.Click(Mark(PlaceKind.Detector));

        Assert.False(_editor.Move("a bit", "", ""));
        Assert.Contains("'a bit'", _editor.Refused, StringComparison.Ordinal);
        Assert.False(_editor.Move("", "", ""));
        Assert.Contains("at least one axis", _editor.Refused, StringComparison.Ordinal);

        // Behind the source, where the model would not be one.
        Assert.False(_editor.Move("-5000", "", ""));
        Assert.NotEmpty(_editor.Refused);
        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Empty(_session.Journal.Entries);

        _editor.Click(Mark(PlaceKind.Source));
        Assert.Empty(_editor.Refused);
    }

    /// <summary>The picture during a drag is the one after the drop, from fields already held, and nothing is written for it.</summary>
    [Fact]
    public async Task ThePictureDuringTheDragIsThePictureAfterTheDrop()
    {
        await _session.ViewportAsync();

        var before = File.ReadAllText(_path);
        var step = new ElectrodeStep('y', 0.25, [0.0, 0.25, 0.0]);
        var mark = Mark(PlaceKind.Source);
        var during = PlaceEditor.Draw(_path, _session.Solves, mark, step, solve: false);

        Assert.Null(during.Refused);
        Assert.NotNull(during.Scene);
        Assert.Equal(before, File.ReadAllText(_path));

        _editor.Click(mark);
        Assert.True(_editor.MoveBy(step.ByMm), _editor.Refused);

        static IEnumerable<double> Points(ViewportOutcome scene) => scene.Trajectories.SelectMany(t => t.PointsMm).SelectMany(p => p);
        var after = await _session.ViewportAsync();

        Assert.Equal(Points(after), Points(during.Scene!));

        // Behind the source the detector cannot be, and the drag says so.
        var refused = PlaceEditor.Draw(_path, _session.Solves, Mark(PlaceKind.Detector), new ElectrodeStep('x', -5000, [-5000, 0, 0]), solve: true);

        Assert.Null(refused.Scene);
        Assert.False(string.IsNullOrWhiteSpace(refused.Refused));
    }

    /// <summary>A drag's line says what is dragged, how far, and which way.</summary>
    [Fact]
    public void ADragSaysHowFar()
    {
        _editor.Click(Mark(PlaceKind.Detector));

        Assert.Equal("Detector: +2.5 mm x", _editor.Said(new ElectrodeStep('x', 2.5, [2.5, 0, 0])));
        Assert.Contains("cannot go", _editor.Said(null), StringComparison.Ordinal);
    }

    /// <summary>One is pointed along an axis from a list, which says which way it is pointed now, and the journal has the line that does it.</summary>
    [Fact]
    public void ItIsPointedFromAList()
    {
        _editor.Click(Mark(PlaceKind.Source));
        Assert.Equal(("along x", "Ions set off"), (PlaceEditor.Ways[_editor.Way], _editor.WayLabel));

        // The same way again is no change, and nor is nothing chosen.
        Assert.False(_editor.Turn(_editor.Way) || _editor.Turn(-1));
        Assert.Empty(_session.Journal.Entries);

        for (var way = 1; way < PlaceEditor.Ways.Count; way++)
        {
            Assert.True(_editor.Turn(way), _editor.Refused);
            Assert.Contains("einzel source turn ", _session.Actions[^1].Command, StringComparison.Ordinal);
            _editor.Click(Mark(PlaceKind.Source));
            Assert.Equal(way, _editor.Way);
        }

        Assert.EndsWith(" --facing 0,0,-1", _session.Actions[^1].Command, StringComparison.Ordinal);

        _editor.Click(Mark(PlaceKind.Detector));
        Assert.Equal(("along -x", "Faces"), (PlaceEditor.Ways[_editor.Way], _editor.WayLabel));
        File.WriteAllText(_path, PlaceCommand.Turn(_path, PlaceKind.Detector, null, [1, 1, 0]).Text);
        _editor.Click(Mark(PlaceKind.Detector));
        Assert.Equal(-1, _editor.Way);
    }

    /// <summary>Why something was not done goes once the model is another, and not before.</summary>
    [Fact]
    public void ARefusalGoesWithTheModelItWasAbout()
    {
        _editor.Click(Mark(PlaceKind.Source));
        Assert.False(_editor.Move("far", null, null));
        Assert.NotEmpty(_editor.Refused);
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.NotEmpty(_editor.Refused);

        _session.Edit("something else", PlaceCommand.Move(_path, PlaceKind.Detector, null, [1, 0, 0]).Text);
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.Empty(_editor.Refused);
    }

    /// <summary>A drag of its handle is drawn while it is dragged, said in degrees, and made as the command that turns it.</summary>
    [Fact]
    public void ADragOfItsHandleTurnsIt()
    {
        var mark = Mark(PlaceKind.Source);
        var step = new ElectrodeStep('z', 5.7, [0.0, 0.0, 0.0]) { Facing = [0.995, 0.0995, 0.0] };

        _editor.Click(mark);
        Assert.Equal("Ion source: turned 5.7\u00b0, (0.995, 0.1, 0)", _editor.Said(step));
        Assert.False(step.Same(step with { Facing = null }));
        Assert.False(step.Same(step with { Facing = [1.0, 0.0, 0.0] }));
        Assert.True(step.Same(step with { Facing = [0.995, 0.0995, 0.0] }));

        var during = PlaceEditor.Draw(_path, _session.Solves, mark, step, solve: true);
        Assert.Null(during.Refused);
        Assert.Equal(0.0995, ViewportMarks.Of(during.Scene!).First(mark.Same).Direction[1], 4);

        Assert.True(_editor.Make(step), _editor.Refused);
        Assert.EndsWith(" --facing 0.995,0.0995,0", _session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.True(_editor.Make(new ElectrodeStep('y', 0.1, [0.0, 0.1, 0.0])), _editor.Refused);
        Assert.Contains(" move ", _session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>A detector's size is typed, dragged and taken away, and each is a line that does the same again.</summary>
    [Fact]
    public void ADetectorIsSizedFromItsCard()
    {
        _editor.Click(Mark(PlaceKind.Source));
        Assert.False(_editor.Sized);
        Assert.False(_editor.Size("3"));

        _editor.Click(Mark(PlaceKind.Detector));
        Assert.True(_editor.Sized);
        Assert.False(_editor.Edged);
        Assert.Equal(string.Empty, _editor.SizeShown);
        Assert.False(_editor.TakeEdgeAway());

        foreach (var typed in new[] { "", "wide", "0", "-2", "NaN", null })
        {
            Assert.False(_editor.Size(typed));
            Assert.Contains("more than nothing", _editor.Refused, StringComparison.Ordinal);
        }

        var before = File.ReadAllText(_path);

        Assert.True(_editor.Size(" 6.5"), _editor.Refused);
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.Equal("6.5", _editor.SizeShown);
        Assert.Contains("square handle", _editor.Hint, StringComparison.Ordinal);

        var step = new ElectrodeStep('r', 1.5, [0.0, 0.0, 0.0]) { Face = ElectrodeCommand.Radius };
        Assert.EndsWith("reaches 8 mm from its middle", _editor.Said(step), StringComparison.Ordinal);
        Assert.True(_editor.Make(step), _editor.Refused);
        _editor.Show(ViewportCommand.Execute(_path));
        Assert.Equal("8", _editor.SizeShown);

        var sized = File.ReadAllText(_path);

        Assert.True(_editor.TakeEdgeAway(), _editor.Refused);

        var lines = _session.Actions.Select(a => a.Command).Where(c => c.Contains("detector size", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, lines.Count);
        Assert.EndsWith("--no-edge", lines[2], StringComparison.Ordinal);

        File.WriteAllText(_path, before);

        foreach (var line in lines.Take(2))
        {
            var words = line.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        }

        Assert.Equal(sized, File.ReadAllText(_path));
    }

    /// <summary>A further plane of the detector is sized by its name, in the line that is journaled and in the picture that follows the drag.</summary>
    [Fact]
    public void AFurtherPlaneIsSizedByItsName()
    {
        var path = Path.Combine(_root, "marks.json");
        File.WriteAllText(path, File.ReadAllText(_path).Replace(
            "\"detector\": {", "\"detector\": { \"planes\": [ { \"name\": \"far side\", \"planePoint\": { \"value\": [-20, 0, 0], \"unit\": \"mm\" }, \"normal\": { \"value\": [1, 0, 0] }, \"radius\": { \"value\": 5, \"unit\": \"mm\" } } ],",
            StringComparison.Ordinal));

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new PlaceEditor(session);
        var mark = ViewportMarks.Of(ViewportCommand.Execute(path)).Single(m => m.Name == "far side");
        var step = new ElectrodeStep('r', 1.5, [0.0, 0.0, 0.0]) { Face = ElectrodeCommand.Radius };

        var drawn = PlaceEditor.Draw(path, session.Solves, mark, step, solve: true);
        Assert.Equal(6.5, ViewportMarks.Of(drawn.Scene!).Single(m => m.Name == "far side").RadiusMm!.Value, 9);

        editor.Click(mark);
        Assert.True(editor.Make(step), editor.Refused);
        editor.Show(ViewportCommand.Execute(path));
        Assert.Equal("6.5", editor.SizeShown);
        Assert.True(editor.TakeEdgeAway(), editor.Refused);

        Assert.All(
            session.Actions.Select(a => a.Command).Where(c => c.Contains("detector size", StringComparison.Ordinal)),
            c => Assert.Contains("--plane \"far side\"", c, StringComparison.Ordinal));
        Assert.Equal(2, session.Actions.Count(a => a.Command.Contains("detector size", StringComparison.Ordinal)));
    }
}
