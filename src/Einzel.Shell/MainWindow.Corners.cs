using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>Shaping an electrode by its corners: layout and input, and no decision.</summary>
public sealed partial class MainWindow
{
    // The corner the boxes are of, and what they were filled in with.
    private (string Name, int Element, char? Outline, int Corner)? _cornered;
    private IReadOnlyList<string> _cornerOffered = [];
    private bool _fillingCorners;

    private bool Cornering => this.FindControl<StackPanel>("CornerCard")!.IsVisible;

    private void WireCorners()
    {
        var shaping = this.FindControl<ToggleButton>("ShapeCorners")!;
        var which = this.FindControl<ComboBox>("CornerWhich")!;
        var way = this.FindControl<ComboBox>("CornerOutline")!;

        this.FindControl<ItemsControl>("CornerFields")!.ItemTemplate = this.FindControl<ItemsControl>("AddFields")!.ItemTemplate;
        shaping.IsCheckedChanged += (_, _) =>
        {
            // A box is shaped by the outline it is looked at along, until another is asked for.
            if (shaping.IsChecked == true && _editor is { Target: { } target } editor && _view?.CurrentMatrix(_host.Bounds.Width / Math.Max(1.0, _host.Bounds.Height)) is { } matrix)
            {
                editor.Outline = ElectrodeHandles.OutlineSeen(target, matrix, _host.Bounds.Width, _host.Bounds.Height);
            }

            FormAsked(shaping, "CutHole", "RepeatElectrode");
            ShowGhost();
        };
        which.SelectionChanged += (_, _) => CornerAsked(e => e.Choose(which.SelectedIndex + 1));
        way.SelectionChanged += (_, _) => CornerAsked(e => e.Outline = way.SelectedIndex >= 0 ? e.Target?.Outlines[way.SelectedIndex] : null);
        this.FindControl<Button>("CornerPut")!.Click += (_, _) =>
            Edited(_editor?.PutCorner(this.FindControl<ItemsControl>("CornerFields")!.ItemsSource as IReadOnlyList<ElectrodeField> ?? []));
        this.FindControl<Button>("CornerAdd")!.Click += (_, _) => Edited(_editor?.AddCorner());
        this.FindControl<Button>("CornerRemove")!.Click += (_, _) => Edited(_editor?.RemoveCorner());
        this.FindControl<Button>("CornerDone")!.Click += (_, _) => shaping.IsChecked = false;
    }

    private void CornerAsked(Action<ElectrodeEditor> choose)
    {
        if (!_fillingCorners && _editor is { } editor)
        {
            choose(editor);
            ShowCornerForm();
            ShowGhost();
        }
    }

    /// <summary>Opens the boxes for a corner clicked in the picture.</summary>
    private void ChooseCorner(int number)
    {
        _editor?.Choose(number);
        this.FindControl<ToggleButton>("ShapeCorners")!.IsChecked = true;
        ShowCornerForm();
    }

    /// <summary>Shows the boxes for a corner while the electrode is shaped by them: what is typed stays while it is the same corner's.</summary>
    private void ShowCornerForm()
    {
        var shaping = this.FindControl<ToggleButton>("ShapeCorners")!;
        var has = _editor?.HasCorners == true;

        shaping.IsVisible = has;
        this.FindControl<StackPanel>("CornerCard")!.IsVisible = has && shaping.IsChecked == true;

        if (!Cornering || _editor is not { Target: { } target } editor)
        {
            _cornered = null;
            return;
        }

        var (which, way) = (this.FindControl<ComboBox>("CornerWhich")!, this.FindControl<ComboBox>("CornerOutline")!);
        IReadOnlyList<string> corners = [.. editor.Corners.Select(c => c.Label)];

        _fillingCorners = true;
        way.ItemsSource = editor.OutlineWays;
        way.IsVisible = editor.OutlineWays.Count > 0;
        way.SelectedIndex = editor.Outline is { } along ? target.Outlines.IndexOf(along, StringComparison.Ordinal) : -1;

        if (which.ItemsSource is not IReadOnlyList<string> listed || !listed.SequenceEqual(corners))
        {
            which.ItemsSource = corners;
        }

        which.SelectedIndex = editor.Corner - 1;
        _fillingCorners = false;

        var fresh = editor.CornerForm();
        var now = (target.Name, target.Element, editor.Outline, editor.Corner);

        if (_cornered != now || !fresh.Select(f => f.Value).SequenceEqual(_cornerOffered))
        {
            Items("CornerFields", _cornered == now && this.FindControl<ItemsControl>("CornerFields")!.ItemsSource is IReadOnlyList<ElectrodeField> shown
                ? ElectrodeEditor.Kept(shown, _cornerOffered, fresh)
                : fresh);
            _cornerOffered = [.. fresh.Select(f => f.Value)];
            _cornered = now;
        }

        this.FindControl<Button>("CornerPut")!.IsVisible = editor.CornerMoves;
        this.FindControl<Button>("CornerAdd")!.IsVisible = editor.CornerMoves;
        this.FindControl<Button>("CornerRemove")!.IsVisible = editor.CornerMoves;
        Show("CornerCurve", editor.CornerMoves ? null : "This one is a curve written as a formula: the settings it uses, under Instrument, change it.");
    }
}
