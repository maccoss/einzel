using Avalonia.Controls;
using Avalonia.Platform.Storage;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>Starting the ions from what another model's run recorded, above their settings.</summary>
public sealed partial class MainWindow
{
    private RecordedSourceViewModel? _recorded;

    private void WireRecorded()
    {
        var choices = this.FindControl<ComboBox>("RecordedChoices")!;

        this.FindControl<Button>("RecordedStart")!.Click += (_, _) => Recorded(source =>
        {
            source.Ask();
            return false;
        });
        this.FindControl<Button>("RecordedFile")!.Click += (_, _) => _ = ChooseRecordingAsync();
        this.FindControl<Button>("RecordedCancel")!.Click += (_, _) => Recorded(source =>
        {
            source.Forget();
            return false;
        });
        this.FindControl<Button>("RecordedUse")!.Click += (_, _) =>
            Recorded(source => source.Use(choices.SelectedIndex, this.FindControl<CheckBox>("RecordedInPlace")!.IsChecked == true));
        this.FindControl<Button>("RecordedReset")!.Click += (_, _) => Recorded(source => source.Reset());
    }

    private async Task ChooseRecordingAsync()
    {
        if (_gate.Busy)
        {
            return;
        }

        var of = _recorded;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "The ions a run recorded",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Recorded ions") { Patterns = ["*.crossings.csv"] }, FilePickerFileTypes.All],
        }).ConfigureAwait(true);

        // Another model may have been opened while the picker was up, and the file was chosen for the last.
        if (files is [var file] && file.TryGetLocalPath() is { } path && ReferenceEquals(of, _recorded))
        {
            Recorded(source =>
            {
                source.Ask(path);
                return false;
            });
        }
    }

    /// <summary>Shows where the ions come from, where their settings are what is listed.</summary>
    private void ShowRecorded()
    {
        if (_recorded is not { } source)
        {
            return;
        }

        source.Refresh();

        var choices = this.FindControl<ComboBox>("RecordedChoices")!;
        var given = source.Choices;

        this.FindControl<StackPanel>("RecordedPart")!.IsVisible =
            _tree is { } tree && tree.Group == ModelSettings.Ions && string.IsNullOrWhiteSpace(tree.Search);
        this.FindControl<Border>("RecordedAsk")!.IsVisible = given is not null;
        this.FindControl<StackPanel>("RecordedWhich")!.IsVisible = this.FindControl<Button>("RecordedUse")!.IsVisible = given is { Count: > 0 };
        this.FindControl<Button>("RecordedStart")!.IsVisible = given is null;
        this.FindControl<Button>("RecordedStart")!.Content = source.From.Length > 0 ? "Start from other recorded ions..." : "Start from recorded ions...";
        this.FindControl<Button>("RecordedReset")!.IsVisible = source.From.Length > 0 && given is null;

        if (given is not null && !ReferenceEquals(choices.Tag, given))
        {
            choices.Tag = given;
            choices.ItemsSource = given.Select(choice => char.ToUpperInvariant(choice.Said[0]) + choice.Said[1..]).ToList();
            choices.SelectedIndex = given.Count == 1 ? 0 : -1;

            // An answer to the last question, and ticked it would leave these where the other instrument's coordinates have them.
            this.FindControl<CheckBox>("RecordedInPlace")!.IsChecked = false;
        }

        this.FindControl<TextBlock>("RecordedFrom")!.IsVisible = source.From.Length > 0;
        Text("RecordedFrom", source.From);
        this.FindControl<TextBlock>("RecordedStatus")!.IsVisible = source.Status.Length > 0;
        Text("RecordedStatus", source.Status);
    }

    /// <summary>Makes a change to where the ions come from, and redraws what follows from it or says why it was not made.</summary>
    private void Recorded(Func<RecordedSourceViewModel, bool> change)
    {
        if (_recorded is not { } source || _gate.Busy)
        {
            return;
        }

        if (change(source))
        {
            Edited();
        }
        else
        {
            ShowRecorded();
        }
    }
}
