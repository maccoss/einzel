using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The Sequence tab: the phases an instrument is operated through, each in boxes.</summary>
public sealed partial class MainWindow
{
    private void WireSequence()
    {
        var list = this.FindControl<ItemsControl>("PhaseList")!;

        // On the list and not in the template, for the reason the settings are.
        list.AddHandler(InputElement.KeyDownEvent, OnPhaseKey, RoutingStrategies.Tunnel);
        WireLeaving(list, TakePhase);
        list.AddHandler(Button.ClickEvent, OnPhaseButton, RoutingStrategies.Bubble);
        list.AddHandler(SelectingItemsControl.SelectionChangedEvent, OnPhaseChoice, RoutingStrategies.Bubble);

        this.FindControl<Button>("SequenceAdd")!.Click += (_, _) => Phased(sequence => sequence.Add());
    }

    private void OnPhaseKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: PhaseBox held } box)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            TakePhase(box);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            box.Text = held.Shown;
            e.Handled = true;
        }
    }

    // Whether what was typed was refused.
    private bool TakePhase(TextBox box)
    {
        if (box.DataContext is not PhaseBox held || (box.Text ?? string.Empty) == held.Shown)
        {
            return false;
        }

        if (!Phased(sequence => sequence.Commit(held, box.Text)))
        {
            // Two values for one thing, with nothing saying which is real, is what the row is read again to prevent.
            box.Text = held.Shown;
            return _sequence?.Refused.Length > 0;
        }

        return false;
    }

    private void OnPhaseButton(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { Tag: var does, DataContext: var of })
        {
            return;
        }

        // The box left to press it first, unless that says something that has to be read. The button goes with its row.
        if (TakeLeft())
        {
            return;
        }

        switch (does, of)
        {
            case ("drop", PhaseSettingRow setting):
                Phased(sequence => sequence.Now(setting) is { } now && sequence.Drop(now));
                break;

            case ("add", PhaseRow row):
                Phased(sequence => sequence.Now(row) is { } now && sequence.Add(now));
                break;

            case ("remove", PhaseRow row):
                Phased(sequence => sequence.Now(row) is { } now && sequence.Remove(now));
                break;
        }
    }

    // After the list has closed itself: an edit replaces the row it is in.
    private void OnPhaseChoice(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source is not ComboBox { DataContext: PhaseRow row, SelectedIndex: >= 0 } list)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_sequence?.Phases.Contains(row) != true || !ReferenceEquals(list.DataContext, row) || list.SelectedIndex < 0)
            {
                return;
            }

            var (takes, chosen) = (list.Tag is "take", list.SelectedIndex);
            var name = takes ? row.Addable[chosen].Name : string.Empty;

            if (!takes && chosen == row.ModeIndex)
            {
                return;
            }

            // The box left to choose it first, after which the row is another and may have more to choose from.
            if (TakeLeft() || !Phased(sequence => sequence.Now(row) is { } now
                && (takes ? sequence.Take(now, now.Addable.ToList().FindIndex(s => s.Name == name)) : sequence.Follow(now, chosen))))
            {
                list.SelectedIndex = takes ? -1 : row.ModeIndex;
            }
        });
    }

    /// <summary>Makes a change to the sequence, and redraws what follows from it or says why it was not made.</summary>
    private bool Phased(Func<SequenceViewModel, bool> change)
    {
        if (_sequence is not { } sequence || _tree is null || _gate.Busy)
        {
            return false;
        }

        var changed = change(sequence);

        this.FindControl<TextBlock>("SequenceRefused")!.IsVisible = sequence.Refused.Length > 0;
        Text("SequenceRefused", sequence.Refused);

        if (changed)
        {
            Edited();
        }

        return changed;
    }
}
