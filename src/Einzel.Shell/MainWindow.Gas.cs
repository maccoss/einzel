using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The flow and the pressure of the gas read from files, above its settings.</summary>
public sealed partial class MainWindow
{
    private GasFilesViewModel? _gasFiles;

    private void WireGasFiles()
    {
        this.FindControl<ItemsControl>("GasFiles")!.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: GasFileRow row } button)
            {
                if (button.Tag is "remove")
                {
                    GasFiled(files => files.Remove(row));
                }
                else
                {
                    _ = ChooseGasFileAsync(row.Field);
                }
            }
        }, RoutingStrategies.Bubble);

        var (array, unit) = (this.FindControl<ComboBox>("GasFileArray")!, this.FindControl<ComboBox>("GasFileUnit")!);

        unit.ItemsSource = GasFilesViewModel.Units;
        this.FindControl<Button>("GasFileUse")!.Click += (_, _) => _ = ReadGasFileAsync(files => files.AnswerAsync(array.SelectedIndex, unit.SelectedIndex));
        this.FindControl<Button>("GasFileCancel")!.Click += (_, _) => GasFiled(files =>
        {
            files.Forget();
            return false;
        });
    }

    private async Task ChooseGasFileAsync(GasField field)
    {
        if (_gate.Busy)
        {
            return;
        }

        var of = _gasFiles;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = field == GasField.Pressure ? "The pressure of the gas" : "The flow of the gas",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("VTK ImageData") { Patterns = ["*.vti"] }, FilePickerFileTypes.All],
        }).ConfigureAwait(true);

        // Another model may have been opened while the picker was up, and the file was chosen for the last.
        if (files is [var file] && file.TryGetLocalPath() is { } path && ReferenceEquals(of, _gasFiles))
        {
            this.FindControl<ComboBox>("GasFileUnit")!.SelectedIndex = -1;
            await ReadGasFileAsync(f => f.OfferAsync(field, path)).ConfigureAwait(true);
        }
    }

    /// <summary>Reads a file for the gas behind the gate, so that nothing else changes the model or flies it meanwhile.</summary>
    private async Task ReadGasFileAsync(Func<GasFilesViewModel, Task<bool>> read)
    {
        if (_gasFiles is not { } files)
        {
            return;
        }

        var said = this.FindControl<TextBlock>("ProjectStatus")!.Text;
        var changed = false;

        using (var lease = _gate.TryBegin(HeavyRun.Project))
        {
            if (lease is null)
            {
                return;
            }

            try
            {
                var reading = read(files);

                ShowGasFiles();
                changed = await reading.ConfigureAwait(true);
            }
            catch (Exception refused)
            {
                _status.Text = "Could not read the file: " + Reason(refused);
            }
            finally
            {
                TakeBackStopping("ProjectStatus", said);
                HeardTooLate(stopped: false);
            }
        }

        if (changed && ReferenceEquals(files, _gasFiles))
        {
            Edited();
        }
        else
        {
            ShowGasFiles();
        }
    }

    /// <summary>Shows what the gas has from files where its settings are what is listed.</summary>
    private void ShowGasFiles()
    {
        if (_gasFiles is not { } files)
        {
            return;
        }

        files.Refresh();

        this.FindControl<StackPanel>("GasFilesPart")!.IsVisible =
            files.Rows.Count > 0 && _tree is { } tree && tree.Group == ModelSettings.Gas && string.IsNullOrWhiteSpace(tree.Search);
        this.FindControl<Border>("GasFileAsk")!.IsVisible = files.Asked is not null;

        if (files.Asked is { } asked)
        {
            var array = this.FindControl<ComboBox>("GasFileArray")!;

            this.FindControl<TextBlock>("GasFileArrayAsk")!.IsVisible = array.IsVisible = asked.AsksArray;
            this.FindControl<TextBlock>("GasFileUnitAsk")!.IsVisible = this.FindControl<ComboBox>("GasFileUnit")!.IsVisible = asked.AsksUnit;
            Text("GasFileArrayAsk", asked.ArrayAsked);

            if (!ReferenceEquals(array.ItemsSource, asked.Arrays))
            {
                array.ItemsSource = asked.Arrays;
                array.SelectedIndex = -1;
            }
        }

        var says = this.FindControl<TextBlock>("GasFileSays")!;

        (says.Text, says.IsVisible, says.Foreground) = (files.Status, files.Status.Length > 0, Brush(files.Refused ? "#F2A07A" : "#9FB0C0"));
    }

    /// <summary>Makes a change to what the gas has from files, and redraws what follows from it or says why it was not made.</summary>
    private void GasFiled(Func<GasFilesViewModel, bool> change)
    {
        if (_gasFiles is not { } files || _gate.Busy)
        {
            return;
        }

        if (change(files))
        {
            Edited();
        }
        else
        {
            ShowGasFiles();
        }
    }
}
