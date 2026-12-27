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
        list.AddHandler(InputElement.LostFocusEvent, (_, e) => TakePhase(e.Source as TextBox), RoutingStrategies.Bubble);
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

    private void TakePhase(TextBox? box)
    {
        if (box?.DataContext is not PhaseBox held || (box.Text ?? string.Empty).Trim() == held.Shown)
        {
            return;
        }

        if (!Phased(sequence => sequence.Commit(held, box.Text)))
        {
            // Two values for one thing, with nothing saying which is real, is what the row is read again to prevent.
            box.Text = held.Shown;
        }
    }

    private void OnPhaseButton(object? sender, RoutedEventArgs e)
    {
        switch (e.Source)
        {
            case Button { Tag: "drop", DataContext: PhaseSettingRow setting }:
                Phased(sequence => sequence.Drop(setting));
                break;

            case Button { Tag: "add", DataContext: PhaseRow row }:
                Phased(sequence => sequence.Add(row));
                break;

            case Button { Tag: "remove", DataContext: PhaseRow row }:
                Phased(sequence => sequence.Remove(row));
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

            var takes = list.Tag is "take";

            if ((takes || list.SelectedIndex != row.ModeIndex)
                && !Phased(sequence => takes ? sequence.Take(row, list.SelectedIndex) : sequence.Follow(row, list.SelectedIndex)))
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
            _current = false;
            _tree.Refresh();
            ShowTree(refused: false);
            Changed();
            _ = _redraw.RequestAsync();
        }

        return changed;
    }
}
