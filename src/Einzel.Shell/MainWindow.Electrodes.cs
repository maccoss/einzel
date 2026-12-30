using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>Moving, resizing, copying, removing and adding electrodes: layout and input, and no decision.</summary>
public sealed partial class MainWindow
{
    private ElectrodeEditor? _editor;

    // Where the drag that is moving an electrode began on it, or the handle of the face it is moving, and
    // how far it has come.
    private (double X, double Y, double Z)? _grabbed;
    private ElectrodeHandle? _handle;
    private ElectrodeStep? _step;
    private (string? Text, object? Tip)? _saidBefore;
    private bool _fillingForm;

    // The picture that follows the drag: whether there is one, how far the electrode is in the last that
    // was drawn or refused, what that said, and which drag it is of.
    private readonly Coalescing _follow;
    private ElectrodeStep? _followed;
    private string? _followedSays;
    private readonly DragPicture _dragged = new();
    private int _dragCount;

    private void WireElectrodes()
    {
        var moving = this.FindControl<ToggleButton>("MoveElectrode")!;

        moving.IsCheckedChanged += (_, _) => ShowMoving();
        this.FindControl<Button>("MoveBy")!.Click += (_, _) => Edited(_editor?.Move(By("X"), By("Y"), By("Z")));
        this.FindControl<Button>("CopyBy")!.Click += (_, _) => Edited(_editor?.Copy(By("X"), By("Y"), By("Z")));
        this.FindControl<ComboBox>("ResizeFace")!.SelectionChanged += (_, _) => this.FindControl<TextBlock>("GrowUnit")!.Text = ElectrodeEditor.GrowsBy(Resizing);
        this.FindControl<Button>("ResizeBy")!.Click += (_, _) => Edited(Resizing is { } face ? _editor?.Resize(face, this.FindControl<TextBox>("GrowBy")!.Text) : null);
        this.FindControl<Button>("TurnBy")!.Click += (_, _) => Edited(_editor?.Turn(this.FindControl<ComboBox>("TurnAbout")!.SelectedIndex, this.FindControl<TextBox>("TurnDegrees")!.Text));
        this.FindControl<Button>("RenameElectrode")!.Click += (_, _) => Edited(_editor?.Rename(this.FindControl<TextBox>("ElectrodeCalled")!.Text));
        this.FindControl<Button>("RemoveElectrode")!.Click += (_, _) => Edited(_editor?.Remove());

        WireCorners();
        WireHoles();
        WireCards();
        WireRows();
        WireDrives();

        var adding = this.FindControl<ToggleButton>("AddElectrode")!;
        var where = this.FindControl<ComboBox>("AddTo")!;
        var shape = this.FindControl<ComboBox>("AddShape")!;

        adding.IsCheckedChanged += (_, _) => ShowAdding(adding.IsChecked == true);
        where.SelectionChanged += (_, _) => FillShapes();
        shape.SelectionChanged += (_, _) => FillForm();
        this.FindControl<Button>("AddNow")!.Click += (_, _) => AddElectrodeNow();
        this.FindControl<Button>("ChoosePart")!.Click += (_, _) => _ = ChoosePartAsync();

        var unit = this.FindControl<ComboBox>("PartUnit")!;

        unit.ItemsSource = PartPicker.Units;
        unit.SelectionChanged += (_, _) => _ = ReadPartAsync(p => p.InAsync(unit.SelectedIndex));
        this.FindControl<Button>("AddCancel")!.Click += (_, _) => adding.IsChecked = false;
    }

    private string? By(string axis) => this.FindControl<TextBox>("By" + axis)!.Text;

    private readonly PartPicker _part = new();

    private bool Dragged => _grabbed is not null || _handle is not null || _placing;

    // The face chosen to be resized at by typing.
    private string? Resizing =>
        _editor?.Target?.Faces is { } faces && this.FindControl<ComboBox>("ResizeFace")!.SelectedIndex is >= 0 and var i && i < faces.Count
            ? faces[i]
            : null;

    /// <summary>Takes in a new session, or a selection or model that has changed.</summary>
    private void SelectForEditing()
    {
        _editor?.Select(_electrodes.Selected);

        if (_electrodes.Selected is null)
        {
            this.FindControl<ToggleButton>("MoveElectrode")!.IsChecked = false;
        }

        ShowMoving();
    }

    private bool Moving => this.FindControl<ToggleButton>("MoveElectrode")!.IsChecked == true && !_gate.Busy;

    private void ShowMoving()
    {
        var about = _editor?.About;

        this.FindControl<StackPanel>("ElectrodeMoving")!.IsVisible = Moving && _electrodes.Selected is not null;
        this.FindControl<TextBlock>("MoveHint")!.Text = _editor?.DragHint ?? string.Empty;
        Show("MoveAbout", about);

        foreach (var axis in "xyz")
        {
            var letter = char.ToUpperInvariant(axis);
            var label = _editor?.AxisLabel(axis);

            this.FindControl<StackPanel>("Go" + letter)!.IsVisible = label is not null;
            this.FindControl<TextBlock>("Label" + letter)!.Text = label;
        }

        ShowFaces();
        ShowHolds();
        ShowDriveForm();
        ShowGhost();
        this.FindControl<Button>("RemoveElectrode")!.IsVisible = _editor?.Target is not null;
        this.FindControl<Button>("MoveBy")!.IsVisible = this.FindControl<Button>("CopyBy")!.IsVisible = _editor?.Target?.Axes.Length > 0;
        Show("MoveStatus", _editor?.StatusOfAdding == true ? null : _editor?.Status);
        this.FindControl<TextBlock>("MoveStatus")!.Foreground = new SolidColorBrush(
            _editor?.Refused == true ? Color.FromRgb(0x8A, 0x2A, 0x2A) : Color.FromRgb(0x50, 0x58, 0x60));
    }

    // The electrode and the values the boxes were made for.
    private (string? Name, int? Element, IReadOnlyList<(string? Drive, string Label, string Value)> Holds) _boxed = (null, null, []);

    /// <summary>Makes a box for each thing the selected electrode holds, leaving them alone while they are for the same thing.</summary>
    private void ShowHolds()
    {
        IReadOnlyList<(string? Drive, string Label, string Value)> holds =
            [.. (_editor?.Holds ?? []).Select(h => (h.Drive, h.Label + (_editor!.FormulaOf(h.Drive) is { } formula ? "\n" + formula : string.Empty), h.Value))];
        var name = _editor?.Target?.Name;
        var element = _editor?.Target?.Element;
        var rows = this.FindControl<StackPanel>("ElectrodeSetting")!;

        Show("SettingAbout", _editor?.HoldsAbout);

        // What is half typed is not thrown away by a redraw.
        if (_boxed.Name == name && _boxed.Element == element && _boxed.Holds.SequenceEqual(holds))
        {
            return;
        }

        if (_boxed.Name != name || _boxed.Element != element)
        {
            this.FindControl<TextBox>("ElectrodeCalled")!.Text = name;
        }

        // Setting one of two does not take away what is typed for the other.
        var typedFor = _boxed.Name == name && _boxed.Element == element && _boxed.Holds.Count == rows.Children.Count
            ? _boxed.Holds.Zip(rows.Children.Select(r => ((r as DockPanel)?.Children[0] as StackPanel)?.Children[0] as TextBox))
                .Where(b => holds.Contains(b.First) && b.Second?.Text is { } text && text != b.First.Value).ToDictionary(b => b.First, b => b.Second!.Text!)
            : [];

        _boxed = (name, element, holds);
        rows.Children.Clear();

        foreach (var hold in holds)
        {
            var (drive, label, value) = hold;
            var box = new TextBox { Text = typedFor.GetValueOrDefault(hold, value), Width = 76, MinHeight = 26, Padding = new(5, 3), FontSize = 12 };
            var set = new Button { Content = "Set" };

            AutomationProperties.SetName(box, label.Split('\n')[0]);
            ToolTip.SetTip(box, "A number of volts, or = and a formula, such as = rod voltage");
            ToolTip.SetTip(set, drive is null
                ? "Change what this electrode alone holds"
                : "Change the amplitude this electrode alone has. Less than zero is the opposite phase.");
            set.Click += (_, _) => Edited(_editor?.SetVolts(drive, box.Text));
            box.KeyDown += (_, key) =>
            {
                if (key.Key == Key.Enter)
                {
                    key.Handled = true;
                    Edited(_editor?.SetVolts(drive, box.Text));
                }
            };

            var row = new DockPanel();
            var typed = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

            typed.Children.Add(box);
            typed.Children.Add(set);
            DockPanel.SetDock(typed, Dock.Right);
            row.Children.Add(typed);
            row.Children.Add(new TextBlock
            {
                Text = label, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0x38, 0x40)),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0),
            });
            rows.Children.Add(row);
        }
    }

    /// <summary>Lists the faces of the selected electrode and the axes it turns about, keeping what was chosen.</summary>
    private void ShowFaces()
    {
        List("ElectrodeResizing", "ResizeFace", [.. (_editor?.Target?.Faces ?? []).Select(f => _editor!.FaceName(f))]);
        List("ElectrodeTurning", "TurnAbout", _editor?.TurnWays ?? []);
        List("ElectrodeFilling", "FillWhich", _editor?.Holes ?? []);
        ShowCornerForm();
        ShowHoleForm();
        ShowRowForm();
    }

    // The electrode the boxes for a hole were made for.
    private (string Name, int Element)? _holed;

    private void WireHoles()
    {
        var cutting = this.FindControl<ToggleButton>("CutHole")!;
        var kind = this.FindControl<ComboBox>("HoleKind")!;
        var way = this.FindControl<ComboBox>("HoleThrough")!;

        kind.ItemsSource = ElectrodeEditor.HoleKinds;
        kind.SelectedIndex = 0;
        this.FindControl<ItemsControl>("HoleFields")!.ItemTemplate = this.FindControl<ItemsControl>("AddFields")!.ItemTemplate;

        cutting.IsCheckedChanged += (_, _) => FormAsked(cutting, "RepeatElectrode", "ShapeCorners");
        kind.SelectionChanged += (_, _) => FillHoleForm();
        way.SelectionChanged += (_, _) => FillHoleForm();
        this.FindControl<Button>("CutCancel")!.Click += (_, _) => cutting.IsChecked = false;
        this.FindControl<Button>("FillHole")!.Click += (_, _) => Edited(_editor?.Fill(this.FindControl<ComboBox>("FillWhich")!.SelectedIndex));
        this.FindControl<Button>("CutNow")!.Click += (_, _) =>
        {
            var cut = _editor?.Cut(way.SelectedIndex, this.FindControl<ItemsControl>("HoleFields")!.ItemsSource as IReadOnlyList<ElectrodeField> ?? []);

            if (cut == true)
            {
                cutting.IsChecked = false;
            }

            Edited(cut);
        };
    }

    /// <summary>Shows the boxes for a hole while one is being cut, made afresh for another electrode and kept for the same one.</summary>
    private void ShowHoleForm()
    {
        var cutting = this.FindControl<ToggleButton>("CutHole")!;
        var ways = _editor?.HoleWays ?? [];
        var target = _editor?.Target is { } t && ways.Count > 0 ? (t.Name, t.Element) : ((string, int)?)null;
        var show = cutting.IsChecked == true && target is not null;

        cutting.IsVisible = target is not null;
        this.FindControl<StackPanel>("HoleCard")!.IsVisible = show;
        Show("HoleNote", show ? _editor!.HoleNote : null);

        if (!show)
        {
            _holed = null;
        }
        else if (_holed != target)
        {
            _holed = target;

            var way = this.FindControl<ComboBox>("HoleThrough")!;

            way.ItemsSource = ways;
            way.IsVisible = ways.Count > 1;
            way.SelectedIndex = _editor!.HoleWay;
            this.FindControl<ComboBox>("HoleKind")!.SelectedIndex = _editor.HoleKind;
            FillHoleForm();
        }
        else if (HoleFieldsNow() is { } fresh && this.FindControl<ItemsControl>("HoleFields")!.ItemsSource is IReadOnlyList<ElectrodeField> shown
            && !fresh.Select(f => f.Value).SequenceEqual(_holeOffered))
        {
            // It was moved or resized with the boxes open: what nobody typed follows it.
            Items("HoleFields", ElectrodeEditor.Kept(shown, _holeOffered, fresh));
            _holeOffered = [.. fresh.Select(f => f.Value)];
        }
    }

    // What the boxes for a hole were filled in with.
    private IReadOnlyList<string> _holeOffered = [];

    private IReadOnlyList<ElectrodeField>? HoleFieldsNow() =>
        _editor?.HoleForm(this.FindControl<ComboBox>("HoleKind")!.SelectedIndex, this.FindControl<ComboBox>("HoleThrough")!.SelectedIndex);

    // The electrode the boxes for a row were made for.
    private (string Name, int Element)? _rowed;

    private void WireRows()
    {
        var repeating = this.FindControl<ToggleButton>("RepeatElectrode")!;

        this.FindControl<ItemsControl>("RowFields")!.ItemTemplate = this.FindControl<ItemsControl>("AddFields")!.ItemTemplate;
        repeating.IsCheckedChanged += (_, _) => FormAsked(repeating, "CutHole", "ShapeCorners");
        this.FindControl<Button>("RepeatCancel")!.Click += (_, _) => repeating.IsChecked = false;
        this.FindControl<Button>("RepeatNow")!.Click += (_, _) =>
        {
            var made = _editor?.Repeat(
                this.FindControl<ItemsControl>("RowFields")!.ItemsSource as IReadOnlyList<ElectrodeField> ?? [],
                this.FindControl<CheckBox>("RowAlternate") is { IsVisible: true, IsChecked: true });

            if (made == true)
            {
                repeating.IsChecked = false;
            }

            Edited(made);
        };
    }

    // The electrode the boxes for another generator were made for.
    private (string Name, int Element)? _driven;

    private void WireDrives()
    {
        var another = this.FindControl<ToggleButton>("AnotherDrive")!;

        this.FindControl<ItemsControl>("DriveFields")!.ItemTemplate = this.FindControl<ItemsControl>("AddFields")!.ItemTemplate;
        another.IsCheckedChanged += (_, _) => ShowDriveForm();
        this.FindControl<Button>("DriveCancel")!.Click += (_, _) => another.IsChecked = false;
        this.FindControl<Button>("DriveNow")!.Click += (_, _) =>
        {
            var made = _editor?.AddGenerator(this.FindControl<ItemsControl>("DriveFields")!.ItemsSource as IReadOnlyList<ElectrodeField> ?? []);

            if (made == true)
            {
                another.IsChecked = false;
            }

            Edited(made);
        };
    }

    /// <summary>Shows the boxes for another generator while one is being made, made afresh for another electrode and kept for the same one.</summary>
    private void ShowDriveForm()
    {
        var another = this.FindControl<ToggleButton>("AnotherDrive")!;
        var target = _editor is { TakesAnother: true, Target: { } t } ? (t.Name, t.Element) : ((string, int)?)null;
        var show = another.IsChecked == true && target is not null;

        another.IsVisible = target is not null;
        this.FindControl<StackPanel>("DriveCard")!.IsVisible = show;

        if (!show)
        {
            _driven = null;
        }
        else if (_driven != target)
        {
            _driven = target;
            Items("DriveFields", _editor!.GeneratorForm());
        }
    }

    /// <summary>One form at a time: asking for any puts the others away.</summary>
    private void FormAsked(ToggleButton asked, params string[] others)
    {
        foreach (var other in asked.IsChecked == true ? others : [])
        {
            this.FindControl<ToggleButton>(other)!.IsChecked = false;
        }

        ShowCornerForm();
        ShowHoleForm();
        ShowRowForm();
    }

    /// <summary>Shows the boxes for a row while one is being made, made afresh for another electrode and kept for the same one.</summary>
    private void ShowRowForm()
    {
        var repeating = this.FindControl<ToggleButton>("RepeatElectrode")!;
        var target = _editor is { Repeats: true, Target: { } t } ? (t.Name, t.Element) : ((string, int)?)null;
        var show = repeating.IsChecked == true && target is not null;

        repeating.IsVisible = target is not null;
        this.FindControl<StackPanel>("RowCard")!.IsVisible = show;
        this.FindControl<StackPanel>("ElectrodeShaping")!.IsVisible = !show && !Cornering && !this.FindControl<StackPanel>("HoleCard")!.IsVisible;

        if (!show)
        {
            _rowed = null;
            return;
        }

        this.FindControl<CheckBox>("RowAlternate")!.IsVisible = _editor!.Alternates;

        if (_rowed != target)
        {
            _rowed = target;
            this.FindControl<CheckBox>("RowAlternate")!.IsChecked = _editor.Alternates;
            Items("RowFields", _editor.RowForm());
        }
    }

    private void FillHoleForm()
    {
        if (_holed is not null && HoleFieldsNow() is { } fields)
        {
            _holeOffered = [.. fields.Select(f => f.Value)];
            Items("HoleFields", fields);
        }
    }

    private void List(string row, string list, IReadOnlyList<string> names)
    {
        var choice = this.FindControl<ComboBox>(list)!;

        this.FindControl<StackPanel>(row)!.IsVisible = names.Count > 0;

        if (choice.ItemsSource is not IReadOnlyList<string> listed || !listed.SequenceEqual(names))
        {
            // What was chosen stays chosen where it is still listed: a second turn is mostly about the axis of the first.
            var chosen = choice.SelectedItem as string;

            choice.ItemsSource = names;
            choice.SelectedIndex = names.Count > 0 ? Math.Max(0, names.ToList().IndexOf(chosen ?? string.Empty)) : -1;
        }
    }

    private void Show(string name, string? text)
    {
        var line = this.FindControl<TextBlock>(name)!;

        line.Text = text;
        line.IsVisible = !string.IsNullOrEmpty(text);
    }

    /// <summary>Redraws after a change to an electrode, or shows why it was not made.</summary>
    /// <param name="changed">Whether the model changed; null where there is none.</param>
    private void Edited(bool? changed)
    {
        if (_tree is null || _editor is null || changed is null)
        {
            return;
        }

        if (changed == true)
        {
            foreach (var axis in "XYZ")
            {
                this.FindControl<TextBox>("By" + axis)!.Text = string.Empty;
            }

            this.FindControl<TextBox>("GrowBy")!.Text = string.Empty;
            this.FindControl<TextBox>("TurnDegrees")!.Text = string.Empty;

            _electrodes.Expect(_editor.Made);
            Edited();
        }

        ShowMoving();
    }

    private void ShowAdding(bool show)
    {
        this.FindControl<Border>("AddCard")!.IsVisible = show && _editor is not null;
        PutCards();

        if (!show || _editor is null)
        {
            return;
        }

        Show("AddStatus", null);

        var where = this.FindControl<ComboBox>("AddTo")!;
        var elements = _editor.Elements;

        // Asked only where there is a choice.
        where.ItemsSource = elements.Select(e => $"field {e.Element}, {(e.Volume ? "a volume" : e.Radial ? "rings" : "a cross-section")}").ToList();
        where.IsVisible = elements.Count > 1;
        this.FindControl<StackPanel>("AddForm")!.IsVisible = elements.Count > 0;

        if (elements.Count == 0)
        {
            Show("AddStatus", "This model's fields are formulas, with no electrodes to add to. Start from an instrument that has some.");
            return;
        }

        var selected = _electrodes.Selected?.Element;
        where.SelectedIndex = -1;
        where.SelectedIndex = Math.Max(0, elements.ToList().FindIndex(e => e.Element == selected));
    }

    private (int Element, bool Volume, bool Radial)? AddingTo =>
        _editor?.Elements is { } elements && this.FindControl<ComboBox>("AddTo")!.SelectedIndex is >= 0 and var i && i < elements.Count
            ? elements[i]
            : null;

    private string? AddingShape =>
        AddingTo is { } to && this.FindControl<ComboBox>("AddShape")!.SelectedIndex is >= 0 and var i && i < ElectrodeCommand.Shapes(to.Volume).Count
            ? ElectrodeCommand.Shapes(to.Volume)[i]
            : null;

    private void FillShapes()
    {
        if (AddingTo is not { } to)
        {
            return;
        }

        var shape = this.FindControl<ComboBox>("AddShape")!;

        shape.ItemsSource = ElectrodeCommand.Shapes(to.Volume).Select(s => ElectrodeEditor.ShapeName(s, to.Radial)).ToList();
        shape.SelectedIndex = 0;
        FillForm();
    }

    // Whether the boxes on show are a part's.
    private bool _formOfPart;

    private void FillForm()
    {
        if (_fillingForm || AddingTo is not { } to || AddingShape is not { } shape)
        {
            return;
        }

        _fillingForm = true;

        try
        {
            var part = shape == "mesh";

            this.FindControl<StackPanel>("AddPart")!.IsVisible = part;
            this.FindControl<Button>("AddNow")!.IsEnabled = !part || _part.Look is not null;
            this.FindControl<ComboBox>("PartUnit")!.IsVisible = _part.AsksUnit;
            Show("PartSays", _part.Refused ? null : _part.Says);
            Show("AddStatus", part && _part.Refused ? _part.Says : null);

            // Another file or unit is another size, and the same name and potential.
            var form = part ? ElectrodeEditor.Form(_part.Look) : _editor!.Form(to.Element, shape);
            var was = part && _formOfPart ? this.FindControl<ItemsControl>("AddFields")!.ItemsSource as IReadOnlyList<ElectrodeField> : null;

            foreach (var field in form.Where(f => f.Key is "name" or "volts"))
            {
                field.Value = was?.FirstOrDefault(f => f.Key == field.Key)?.Value ?? field.Value;
            }

            _formOfPart = part;
            Items("AddFields", form);
        }
        finally
        {
            _fillingForm = false;
        }
    }

    private async Task ChoosePartAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "A part to add as an electrode",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Parts, STL or STEP") { Patterns = ["*.stl", "*.step", "*.stp", "*.p21"] }, FilePickerFileTypes.All,
            ],
        }).ConfigureAwait(true);

        if (files is [var file] && file.TryGetLocalPath() is { } path)
        {
            this.FindControl<ComboBox>("PartUnit")!.SelectedIndex = -1;
            await ReadPartAsync(p => p.OfferAsync(path)).ConfigureAwait(true);
        }
    }

    private async Task ReadPartAsync(Func<PartPicker, Task<bool>> read)
    {
        var reading = read(_part);

        if (!reading.IsCompleted)
        {
            FillForm();
        }

        if (await reading.ConfigureAwait(true) && AddingShape == "mesh")
        {
            FillForm();
        }
    }

    private void AddElectrodeNow()
    {
        if (_editor is null || _gate.Busy || AddingTo is not { } to
            || AddingShape is not { } shape
            || this.FindControl<ItemsControl>("AddFields")!.ItemsSource is not IReadOnlyList<ElectrodeField> form)
        {
            return;
        }

        var added = shape != "mesh" ? _editor.Add(to.Element, shape, form)
            : _part.Look is { } part && _editor.Add(to.Element, part, _part.Unit, form);

        if (added)
        {
            this.FindControl<ToggleButton>("AddElectrode")!.IsChecked = false;
        }
        else
        {
            Show("AddStatus", _editor.Status);
        }

        Edited(added);
    }

    /// <summary>Whether a drag that starts here is one of the selected electrode.</summary>
    private bool OnSelected(double clipX, double clipY, Avalonia.Point at)
    {
        if (_electrodes.Selected is not { } selected || _view is not { } view)
        {
            return false;
        }

        if (view.ElectrodeAt(clipX, clipY) is { } under && under.Element == selected.Element && under.Name == selected.Name)
        {
            return true;
        }

        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        return view.Ghost is { } outline && view.CurrentMatrix(width / Math.Max(1.0, height)) is { } matrix
            && ElectrodeDrag.Holds(outline(matrix, width, height).Lines, width, height, at.X, at.Y);
    }

    /// <summary>The handle of the selected electrode at a place on the picture, or null.</summary>
    private ElectrodeHandle? HandleAt(Avalonia.Point at)
    {
        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        return Moving && _view is { Ghost: { } ghost } view && view.CurrentMatrix(width / Math.Max(1.0, height)) is { } matrix
            ? ElectrodeHandles.At(ghost(matrix, width, height).Handles, at.X, at.Y)
            : null;
    }

    /// <summary>Outlines the electrode being moved, where it is or where the drag has taken it.</summary>
    private void ShowGhost()
    {
        if (_view is not { } view)
        {
            return;
        }

        // The scene the window was last given: the view takes it up only when it next draws, and
        // until then its own is the instrument before the move.
        view.Ghost = _places?.Selected is { } mark && _drawn is { } marked
            ? (matrix, width, height) => ViewportMarks.Selected(marked, mark, _step, view.OnFlights(matrix), width, height)
            : Moving && _editor?.Target is { } target && _electrodes.Selected is { } selected && _drawn is { } scene
            ? (matrix, width, height) =>
            {
                var (lines, handles) = ElectrodeDrag.Selected(scene, _electrodes.Hidden, selected, target, _step, matrix, width, height, _editor.OutlineHeld(Cornering));

                return (lines, _editor.Marked(handles, Cornering));
            }
            : null;

        PutCards();
    }

    /// <summary>Stands the cards on the side of the picture where they do not cover what they are about.</summary>
    private void PutCards()
    {
        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        // Mid drag the thing is where the hand has it, and the card stays.
        if (Dragged || _view is not { } view || _drawn is not { } scene || view.CurrentMatrix(width / Math.Max(1.0, height)) is not { } matrix)
        {
            return;
        }

        var cards = this.FindControl<StackPanel>("Cards")!;
        var (about, outline) = _places?.Selected is { } mark
            ? ((object?)(mark.Kind, mark.Name), ViewportMarks.Outline(scene, mark, null, view.OnFlights(matrix), width, height))
            : _electrodes.Selected is { } selected && _editor?.Target is { } target
            ? ((selected.Name, selected.Element), ElectrodeDrag.Outline(scene, _electrodes.Hidden, selected, target, null, matrix, width, height))
            : (null, []);

        // Now, and not at the next layout: it would be seen on one side and then on the other. All of it, since measuring the
        // cards alone gives the size they had before a row was shown: what is above a changed control is told of it by a layout.
        cards.UpdateLayout();

        var side = _side.For(about, outline, cards.DesiredSize.Width, cards.DesiredSize.Height, width, this.FindControl<Border>("AddCard")!.IsVisible, Moving)
            ? HorizontalAlignment.Right
            : HorizontalAlignment.Left;

        cards.HorizontalAlignment = side;

        foreach (var card in cards.Children)
        {
            card.HorizontalAlignment = side;
        }

        cards.RenderTransform = new TranslateTransform(_side.Moved.X, _side.Moved.Y);
    }

    /// <summary>Lets the cards be dragged off what they are over, by the bar above them.</summary>
    private void WireCards()
    {
        var (grip, cards) = (this.FindControl<Border>("CardGrip")!, this.FindControl<StackPanel>("Cards")!);
        (Avalonia.Point At, (double X, double Y) Moved)? from = null;

        // Shown with any of them. The one for measuring is there with nothing selected.
        foreach (var card in cards.Children.Where(c => c != grip))
        {
            card.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty)
                {
                    grip.IsVisible = cards.Children.Any(c => c != grip && c.IsVisible);
                }
            };
        }

        grip.PointerPressed += (_, e) =>
        {
            from = (e.GetPosition(this), _side.Moved);
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (from is not { } start)
            {
                return;
            }

            var by = e.GetPosition(this) - start.At;

            _side.Move((start.Moved.X + by.X, start.Moved.Y + by.Y), cards.DesiredSize.Width, _host.Bounds.Width, _host.Bounds.Height);
            cards.RenderTransform = new TranslateTransform(_side.Moved.X, _side.Moved.Y);
            e.Handled = true;
        };
        grip.PointerReleased += (_, e) =>
        {
            from = null;
            e.Pointer.Capture(null);
        };
        grip.PointerCaptureLost += (_, _) => from = null;
    }

    private readonly CardSide _side = new();

    private void DragElectrode(Avalonia.Point at)
    {
        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        if (!Dragged || _view is not { } view || view.CurrentMatrix(width / Math.Max(1.0, height)) is not { } matrix)
        {
            return;
        }

        var (across, down) = (at.X - _dragStart.X, at.Y - _dragStart.Y);

        _step = _placing ? _places?.Selected is { } mark 
                ? _placeHandle?.Face == ViewportMarks.TurnFace && _drawn is { } marks ? ViewportMarks.Turn(marks, mark, matrix, width, height, across, down)
                    : _placeHandle is { } edge ? ViewportMarks.Resize(mark, edge, across, down)
                    : ViewportMarks.Drag(mark, matrix, width, height, across, down)
                : null
            : _editor?.Target is not { } target ? null
            : _handle is { } handle ? ElectrodeHandles.Drag(handle, across, down)
            : _grabbed is { } grabbed ? ElectrodeDrag.Along(target, grabbed, matrix, width, height, across, down)
            : null;
        ShowGhost();

        SayHowFar();
        _ = _follow.RequestAsync();
    }

    /// <summary>Says how far the electrode has been taken, and what it does there once that is known.</summary>
    private void SayHowFar()
    {
        var follows = _step is { } now && now.Same(_followed) ? _followedSays : null;

        if (_placing)
        {
            _saidBefore ??= (_status.Text, ToolTip.GetTip(_status));
            _status.Text = _places?.Said(_step) + follows;
            return;
        }

        if (_editor?.Target is not { } target)
        {
            return;
        }

        _saidBefore ??= (_status.Text, ToolTip.GetTip(_status));
        _status.Text = _step is { } said
            ? $"{target.Name}: {_editor.Said(said)}" + follows
            : $"{target.Name} cannot go any way this view shows. Turn the picture, or type how far.";
    }

    /// <summary>Draws the instrument with the electrode where the drag has it, where that is quick enough.</summary>
    /// <remarks>
    /// One at a time, each of where the electrode is when it starts, so the picture is never more than
    /// one behind. Not while the ions are playing: they fly along the paths of the picture before.
    /// </remarks>
    private async Task FollowOnceAsync()
    {
        var (target, mark) = (_editor?.Target, _placing ? _places?.Selected : null);
        var solve = _trial.Solved.Follows;

        // Where ions start and end seldom has to do with the field, so those held serve where solving one would be too slow.
        if (!Dragged || _session is not { } session || (target is null && mark is null) || _drawn is not { } standing
            || _step is not { } step || !(solve || (mark is not null && _trial.FromHeld.Follows)) || _redraw.Busy || !_current || _play.On)
        {
            return;
        }

        if (step.Mm == 0.0)
        {
            ShowUnmoved();
            return;
        }

        if (step.Same(_followed))
        {
            return;
        }

        var (path, drag, asked) = (session.Journal.ModelPath, _dragCount, _cut.Asked);
        var moved = await Task.Run(() => mark is not null
            ? PlaceEditor.Draw(path, session.Solves, mark, step, solve)
            : MovePreview.Draw(path, target!, step)).ConfigureAwait(true);

        var cut = moved.Scene is { } open ? await CutLikeThisAsync(open).ConfigureAwait(true) : null;

        if (moved.Scene is not null)
        {
            (solve ? _trial.Solved : _trial.FromHeld).Drew(moved.Took, solved: false);
        }

        // Dropped, or another model opened, or the instrument redrawn meanwhile: this is a picture of nothing now.
        if (!Dragged || drag != _dragCount || !ReferenceEquals(session, _session) || !ReferenceEquals(standing, _drawn) || _view is null)
        {
            return;
        }

        _followed = step;

        if (moved.Scene is { } scene)
        {
            ShowInstead(scene, cut, asked);
            _followedSays = "   ·   " + Words.Picture(scene) + Worst(scene.Warnings);
        }
        else
        {
            _followedSays = moved.Refused is { } why ? $"   ·   not there: {why}" : "   ·   the picture waits until you let go";
        }

        SayHowFar();
    }

    /// <summary>The cut that is open, made in a scene that is only being tried; null where none is, or it cannot be.</summary>
    private async Task<ViewportCut?> CutLikeThisAsync(ViewportOutcome scene)
    {
        if (!_cut.On)
        {
            return null;
        }

        try
        {
            return await Task.Run(_cut.Making(scene, Matrix(scene))).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // The plane does not meet the instrument as it would be. The redraw after says so.
            return null;
        }
    }

    /// <summary>Shows the instrument as it would be in place of the instrument as it is.</summary>
    /// <param name="scene">The instrument as it would be.</param>
    /// <param name="cut">Its cut, or null.</param>
    /// <param name="asked"><see cref="CutControl.Asked"/> when the picture was begun.</param>
    private void ShowInstead(ViewportOutcome scene, ViewportCut? cut, int asked)
    {
        _dragged.Show(scene, cut, asked, _cut);
        _view?.ShowMoved(scene, _cut.Cut);
        OnScreen(scene);
        ShowCut();
        ShowLegend(scene);
        CutIfOwed();
    }

    /// <summary>Gives the line at the foot of the window back what it said before a drag or a trial.</summary>
    private void SaidBefore()
    {
        if (_saidBefore is not { } before)
        {
            return;
        }

        _status.Text = before.Text;

        // With the tip it had. Whatever the last line would have brought goes with that line.
        ToolTip.SetTip(_status, before.Tip);
        _statusTip = null;
        _saidBefore = null;
    }

    /// <summary>Puts back the picture from before the drag.</summary>
    private void ShowUnmoved()
    {
        _followed = null;
        _followedSays = null;

        if (_view is not { } view || _drawn is not { } scene || !_dragged.TakeBack(_cut))
        {
            return;
        }

        view.ShowMoved(scene, _cut.Cut);
        OnScreen(scene);

        // A run watched before the drag had left its last frame there, which is not in the scene.
        if (_watched is { } frame)
        {
            view.Show(frame);
        }

        _electrodes.LookedEnough(scene);
        ShowCut();
        ShowLegend(_watched ?? scene);

        // The line had followed the electrode, and a watched frame has no field to put it back from.
        LineOf(scene);
        CutIfOwed();
    }

    private void DropElectrode(bool moved)
    {
        var (step, placing) = (_step, _placing);

        _placing = false;
        _placeHandle = null;
        _grabbed = null;
        _handle = null;
        _step = null;
        _followed = null;
        _followedSays = null;
        _dragCount++;

        // The line below was saying how far; it goes back to what the picture ended with.
        SaidBefore();

        ShowGhost();

        // Where it was dropped is on the screen already, or nearly; the redraw takes its place.
        var made = moved && step is { Mm: not 0.0 } && !_gate.Busy ? placing ? _places?.Make(step) : _editor?.Make(step) : null;

        if (made != true)
        {
            ShowUnmoved();
        }

        if (!placing)
        {
            Edited(made);
            return;
        }

        // The electrode last added is not what this was about, and must not be selected by it.
        if (made == true)
        {
            Edited();
        }

        // Why it went back, where it could not be put there.
        ShowPlaceCard();
    }
}
