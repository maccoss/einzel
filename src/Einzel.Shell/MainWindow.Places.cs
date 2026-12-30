using Avalonia.Controls;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The card of the source, detector or recording plane that was clicked: layout and input, and no decision.</summary>
public sealed partial class MainWindow
{
    private PlaceEditor? _places;

    // Whether the drag that is going on is of one of these.
    private bool _placing;

    // By which of its handles, where it is by one: the one that turns it, or a detector's edge.
    private ElectrodeHandle? _placeHandle;

    // Whose card is open, so that what was typed for one is not left for the next.
    private PlacedMark? _placeShown;
    private bool _fillingPlace;
    private (string? Name, string? Radius)? _sizeShown;

    private void WirePlaces()
    {
        this.FindControl<Button>("PlaceBy")!.Click += (_, _) => Placed(places => places.Move(PlaceBox("X").Text, PlaceBox("Y").Text, PlaceBox("Z").Text));

        var way = this.FindControl<ComboBox>("PlaceWay")!;

        way.ItemsSource = PlaceEditor.Ways;
        way.SelectionChanged += (_, _) =>
        {
            if (!_fillingPlace && way.SelectedIndex >= 0)
            {
                Placed(places => places.Turn(way.SelectedIndex));
            }
        };
        this.FindControl<Button>("RemovePlace")!.Click += (_, _) => Placed(places => places.Remove());
        this.FindControl<Button>("PlaceSettings")!.Click += (_, _) =>
        {
            if (_places?.Setting is { } setting && _tree?.Parameters.FirstOrDefault(p => p.Name == setting) is { } row)
            {
                GoTo(row);
            }
        };
        this.FindControl<Button>("PlaceSizeSet")!.Click += (_, _) => Placed(places => places.Size(PlaceBox("Size").Text));
        this.FindControl<Button>("PlaceNoEdge")!.Click += (_, _) => Placed(places => places.TakeEdgeAway());
        PlaceBox("Size").KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                Placed(places => places.Size(PlaceBox("Size").Text));
            }
        };
    }

    private TextBox PlaceBox(string axis) => this.FindControl<TextBox>("Place" + axis)!;

    /// <summary>Selects one, or none.</summary>
    private void ShowPlace(PlacedMark? mark)
    {
        _places?.Click(mark);
        ShowPlaceCard();
    }

    /// <summary>Makes a change to one and redraws, or shows why it was not made.</summary>
    /// <param name="change">Makes it, and says whether the model changed.</param>
    private void Placed(Func<PlaceEditor, bool> change)
    {
        if (_places is not { } places)
        {
            return;
        }

        if (_gate.Busy)
        {
            Show("PlaceStatus", "Not while something is running. Stop it first, or wait for it.");
            return;
        }

        if (change(places))
        {
            ClearPlaceBoxes();
            _sizeShown = null;
            Edited();
        }

        ShowPlaceCard();
    }

    private void ClearPlaceBoxes()
    {
        foreach (var axis in new[] { "X", "Y", "Z" })
        {
            PlaceBox(axis).Text = string.Empty;
        }
    }

    private void ShowPlaceCard()
    {
        var mark = _places?.Selected;

        if (mark?.Same(_placeShown) != true)
        {
            ClearPlaceBoxes();
        }

        _placeShown = mark;

        this.FindControl<Border>("PlaceCard")!.IsVisible = mark is not null;
        Text("PlaceName", mark?.Title ?? string.Empty);
        Text("PlaceSays", mark is null ? string.Empty : string.Join(Environment.NewLine, mark.Lines()));
        Text("PlaceWayLabel", _places?.WayLabel ?? string.Empty);
        _fillingPlace = true;
        this.FindControl<ComboBox>("PlaceWay")!.SelectedIndex = _places?.Way ?? -1;
        _fillingPlace = false;
        Text("PlaceHint", _places?.Hint ?? string.Empty);
        Show("PlaceStatus", _places?.Refused);

        foreach (var axis in "xyz")
        {
            this.FindControl<StackPanel>("PlaceGo" + char.ToUpperInvariant(axis))!.IsVisible = mark?.Axes.Contains(axis, StringComparison.Ordinal) == true;
        }

        // What was typed stays while it is refused, and gives way when the detector's size has changed.
        this.FindControl<StackPanel>("PlaceSizeRow")!.IsVisible = _places?.Sized == true;
        this.FindControl<Button>("PlaceNoEdge")!.IsVisible = _places?.Edged == true;

        if ((mark?.Name, _places?.SizeShown) is var size && size != _sizeShown)
        {
            _sizeShown = size;
            PlaceBox("Size").Text = _places?.SizeShown;
        }

        this.FindControl<StackPanel>("PlaceWayRow")!.IsVisible = _places?.Turnable == true;
        this.FindControl<Button>("PlaceSettings")!.IsVisible = _places?.Setting is not null;
        this.FindControl<Button>("RemovePlace")!.IsVisible = _places?.Removable == true;
        ShowGhost();
    }

    /// <summary>Whether a place on the picture is on the one selected, which a drag from there moves.</summary>
    private bool OnPlace(Avalonia.Point at)
    {
        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        return !_gate.Busy && _places?.Selected is not null && _view is { Ghost: { } ghost } view
            && view.CurrentMatrix(width / Math.Max(1.0, height)) is { } matrix
            && (ViewportMarks.Holds(ghost(matrix, width, height).Lines, at.X, at.Y) || PlaceHandleAt(at) is not null);
    }

    /// <summary>The handle of the one selected at a place on the picture, or null.</summary>
    private ElectrodeHandle? PlaceHandleAt(Avalonia.Point at)
    {
        var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

        return _places?.Selected is not null && _view is { Ghost: { } ghost } view
            && view.CurrentMatrix(width / Math.Max(1.0, height)) is { } matrix
            ? ElectrodeHandles.At(ghost(matrix, width, height).Handles, at.X, at.Y)
            : null;
    }
}
