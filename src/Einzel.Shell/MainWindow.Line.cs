using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The Line tab: what the field does along a line.</summary>
public sealed partial class MainWindow
{
    private readonly LineViewModel _line = new();

    /// <summary>Connects the Line tab's controls.</summary>
    private void WireLine()
    {
        Filling(() =>
        {
            Combo("LineOfBox").ItemsSource = LineViewModel.Shows;
            Combo("LineOfBox").SelectedIndex = _line.Showing;
            Combo("LineWay").ItemsSource = LineViewModel.Ways;
            Combo("LineWay").SelectedIndex = _line.Way;
        });

        Combo("LineOfBox").SelectionChanged += (_, _) => LineChosen(() => _line.Show(Combo("LineOfBox").SelectedIndex));
        Combo("LineWay").SelectionChanged += (_, _) => LineChosen(() => _line.Choose(Combo("LineWay").SelectedIndex));

        foreach (var box in new[] { Box("LineFrom"), Box("LineTo"), Box("LineAt") })
        {
            box.LostFocus += (_, _) => LineTyped();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    LineTyped();
                    e.Handled = true;
                }
            };
        }

        this.FindControl<Button>("LineSave")!.Click += (_, _) => _ = SaveLineAsync();
    }

    private void LineTyped() =>
        LineChosen(() => _line.Type(Box("LineFrom").Text ?? string.Empty, Box("LineTo").Text ?? string.Empty, Box("LineAt").Text ?? string.Empty));

    private void LineChosen(Action change)
    {
        if (_filling)
        {
            return;
        }

        change();
        FillLine();
    }

    /// <summary>Takes the picture now shown, to be read when the tab is looked at.</summary>
    /// <remarks>Read only for a tab that is open: a dragged electrode is a picture many times a second.</remarks>
    private void LineOf(ViewportOutcome? scene)
    {
        _line.Owe(scene);
        ShowLine();
    }

    private void ShowLine()
    {
        if (this.FindControl<TabItem>("LineTab")!.IsSelected && _line.Look())
        {
            FillLine();
        }
    }

    /// <summary>Clears the tab when another model is opened.</summary>
    private void ForgetLine()
    {
        _line.Forget();
        FillLine(all: true);
    }

    private void FillLine(bool all = false)
    {
        void Put(string name, string text)
        {
            var box = Box(name);

            if (all || LineViewModel.MayFill(box.IsFocused, box.Text, box.Tag as string, text))
            {
                (box.Text, box.Tag) = (text, text);
            }
        }

        Filling(() =>
        {
            Combo("LineWay").SelectedIndex = _line.Way;
            Put("LineFrom", _line.From);
            Put("LineTo", _line.To);
            Put("LineAt", _line.At);
        });

        this.FindControl<TextBlock>("LineAtLabel")!.IsVisible = _line.Timed;
        this.FindControl<StackPanel>("LineAtRow")!.IsVisible = _line.Timed;

        var plot = this.FindControl<PlotView>("LinePlot")!;
        plot.Plot = _line.Plot;
        plot.IsVisible = _line.Plot is not null;

        this.FindControl<Button>("LineSave")!.IsEnabled = _line.Request is not null;
        Text("LineStatus", _line.Status);
    }

    /// <summary>Asks where to put the graph and writes it there, from the model on disk.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Started from a click with nobody awaiting it, so a failure is said on the tab rather than lost.")]
    private async Task SaveLineAsync()
    {
        if (_session is not { } session || _line.Request is not { } request)
        {
            return;
        }

        var of = _line.Of;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save this plot",
            SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(session.Journal.ModelPath) + "." + of + ".svg",
            DefaultExtension = "svg",
            FileTypeChoices =
            [
                new FilePickerFileType("SVG drawing") { Patterns = ["*.svg"] },
                new FilePickerFileType("PDF") { Patterns = ["*.pdf"] },
            ],
        }).ConfigureAwait(true);

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        Text("LineStatus", "saving...");

        try
        {
            var written = await session.SaveLineAsync(request, of, path).ConfigureAwait(true);
            Text("LineStatus", "saved " + written);
        }
        catch (Exception refused)
        {
            Text("LineStatus", "Could not save it: " + Reason(refused));
        }

        _tree?.RefreshHistory();
    }
}
