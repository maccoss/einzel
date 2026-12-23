using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>Moving, copying, removing and adding electrodes: layout and input, and no decision.</summary>
public sealed partial class MainWindow
{
    private ElectrodeEditor? _editor;

    // Where the drag that is moving an electrode began on it, and how far it has come.
    private (double X, double Y, double Z)? _grabbed;
    private ElectrodeStep? _step;
    private string? _saidBefore;
    private bool _fillingForm;

    private void WireElectrodes()
    {
        var moving = this.FindControl<ToggleButton>("MoveElectrode")!;

        moving.IsCheckedChanged += (_, _) => ShowMoving();
        this.FindControl<Button>("MoveBy")!.Click += (_, _) => Edited(_editor?.Move(By("X"), By("Y"), By("Z")));
        this.FindControl<Button>("CopyBy")!.Click += (_, _) => Edited(_editor?.Copy(By("X"), By("Y"), By("Z")));
        this.FindControl<Button>("RemoveElectrode")!.Click += (_, _) => Edited(_editor?.Remove());

        var adding = this.FindControl<ToggleButton>("AddElectrode")!;
        var where = this.FindControl<ComboBox>("AddTo")!;
        var shape = this.FindControl<ComboBox>("AddShape")!;

        adding.IsCheckedChanged += (_, _) => ShowAdding(adding.IsChecked == true);
        where.SelectionChanged += (_, _) => FillShapes();
        shape.SelectionChanged += (_, _) => FillForm();
        this.FindControl<Button>("AddNow")!.Click += (_, _) => AddElectrodeNow();
        this.FindControl<Button>("AddCancel")!.Click += (_, _) => adding.IsChecked = false;
    }

    private string? By(string axis) => this.FindControl<TextBox>("By" + axis)!.Text;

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
        this.FindControl<TextBlock>("MoveHint")!.Text = _editor?.Target?.Axes.Length > 0
            ? "Drag it in the picture, or type how far in millimeters:"
            : string.Empty;
        Show("MoveAbout", about);

        foreach (var axis in "xyz")
        {
            var letter = char.ToUpperInvariant(axis);
            var label = _editor?.AxisLabel(axis);

            this.FindControl<StackPanel>("Go" + letter)!.IsVisible = label is not null;
            this.FindControl<TextBlock>("Label" + letter)!.Text = label;
        }

        ShowGhost();
        this.FindControl<Button>("RemoveElectrode")!.IsVisible = _editor?.Target is not null;
        this.FindControl<Button>("MoveBy")!.IsVisible = this.FindControl<Button>("CopyBy")!.IsVisible = _editor?.Target?.Axes.Length > 0;
        Show("MoveStatus", _editor?.Status);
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

            _electrodes.Expect(_editor.Made);
            _current = false;
            _tree.Refresh();
            ShowTree(refused: false);
            Changed();
            _ = _redraw.RequestAsync();
        }

        ShowMoving();
    }

    private void ShowAdding(bool show)
    {
        this.FindControl<Border>("AddCard")!.IsVisible = show && _editor is not null;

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

    private void FillForm()
    {
        if (_fillingForm || AddingTo is not { } to || AddingShape is not { } shape)
        {
            return;
        }

        _fillingForm = true;

        try
        {
            Items("AddFields", _editor!.Form(to.Element, shape));
        }
        finally
        {
            _fillingForm = false;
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

        var added = _editor.Add(to.Element, shape, form);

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
            && ElectrodeDrag.Holds(outline(matrix, width, height), width, height, at.X, at.Y);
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
        view.Ghost = Moving && _editor?.Target is { } target && _electrodes.Selected is { } selected && _drawn is { } scene
            ? (matrix, width, height) => ElectrodeDrag.Outline(
                scene, _electrodes.Hidden, selected, target, _step?.ByMm ?? [0.0, 0.0, 0.0], matrix, width, height)
            : null;
    }

    private void DragElectrode(Avalonia.Point at)
    {
        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        if (_grabbed is not { } grabbed || _editor?.Target is not { } target || _view is not { } view
            || view.CurrentMatrix(width / Math.Max(1.0, height)) is not { } matrix)
        {
            return;
        }

        _step = ElectrodeDrag.Along(target, grabbed, matrix, width, height, at.X - _dragStart.X, at.Y - _dragStart.Y);
        ShowGhost();

        _saidBefore ??= _status.Text;
        _status.Text = _step is { } said
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{target.Name}: {said.Mm:+0.######;-0.######;0} mm {_editor.AxisLabel(said.Axis)}")
            : $"{target.Name} cannot go any way this view shows. Turn the picture, or type how far.";
    }

    private void DropElectrode(bool moved)
    {
        var step = _step;

        _grabbed = null;
        _step = null;

        // The line below was saying how far; it goes back to what the picture ended with.
        if (_saidBefore is { } before)
        {
            _status.Text = before;
            _saidBefore = null;
        }

        ShowGhost();

        if (moved && step is { Mm: not 0.0 } && !_gate.Busy)
        {
            Edited(_editor?.MoveBy(step.ByMm));
        }
    }
}
