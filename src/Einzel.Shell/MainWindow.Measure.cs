using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>Measuring a distance: its button and card, and no decision.</summary>
public sealed partial class MainWindow
{
    private static readonly Cursor Aim = new(StandardCursorType.Cross);

    private readonly MeasureTool _measure = new();

    private void WireMeasure()
    {
        var button = this.FindControl<ToggleButton>("MeasureButton")!;

        button.IsCheckedChanged += (_, _) =>
        {
            _measure.Turn(button.IsChecked == true);
            ShowMeasure();
        };

        this.FindControl<Button>("MeasureField")!.Click += (_, _) => FieldAlongMeasured();
        this.FindControl<Button>("MeasureDone")!.Click += (_, _) => button.IsChecked = false;
    }

    /// <summary>Puts the tool away.</summary>
    /// <returns>Whether it was out.</returns>
    private bool LeaveMeasure()
    {
        if (!_measure.Active)
        {
            return false;
        }

        this.FindControl<ToggleButton>("MeasureButton")!.IsChecked = false;
        return true;
    }

    private MeasuredPoint? MeasuredAt(Avalonia.Point at) => _view?.MeasuredAt(at.X, at.Y);

    private void ShowMeasure()
    {
        this.FindControl<Border>("MeasureCard")!.IsVisible = _measure.Active;
        Show("MeasureLength", _measure.Line?.Length);
        Show("MeasureSays", _measure.Line is { } line ? string.Join(Environment.NewLine, line.Lines()) : null);
        Text("MeasureHint", _measure.Hint);
        this.FindControl<Button>("MeasureField")!.IsVisible = _measure.Done;

        if (_view is { } view)
        {
            view.Measured = _measure.Drawn;
        }
    }

    /// <summary>Takes in whatever scene is on the screen now, tried or kept, or none, for what is drawn over it.</summary>
    private void OnScreen(ViewportOutcome? scene)
    {
        _measure.Show(scene);
        ShowMeasure();
        Following(scene);
    }

    /// <summary>Opens the Line tab on the line measured.</summary>
    private void FieldAlongMeasured()
    {
        if (_measure.Line is not { } line)
        {
            return;
        }

        // The tab is in the panels that Picture only puts away.
        this.FindControl<ToggleButton>("PictureOnly")!.IsChecked = false;
        _line.Between(line);
        this.FindControl<TabItem>("LineTab")!.IsSelected = true;
        ShowLine();
        FillLine(all: true);
    }
}
