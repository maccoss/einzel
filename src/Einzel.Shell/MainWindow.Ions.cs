using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The kinds of ion, above the settings of each.</summary>
public sealed partial class MainWindow
{
    private IonKindsViewModel? _kinds;

    private void WireIonKinds()
    {
        var list = this.FindControl<ItemsControl>("IonKinds")!;

        list.AddHandler(InputElement.KeyDownEvent, OnIonKey, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.LostFocusEvent, (_, e) => TakeIonName(e.Source as TextBox), RoutingStrategies.Bubble);
        list.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: IonKindRow row })
            {
                Ionized(kinds => kinds.Remove(row));
            }
        }, RoutingStrategies.Bubble);

        this.FindControl<Button>("IonAdd")!.Click += (_, _) => Ionized(kinds => kinds.Add());
    }

    private void OnIonKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: IonKindRow row } box || e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            box.Text = row.Name;
        }

        TakeIonName(box);
        e.Handled = true;
    }

    private void TakeIonName(TextBox? box)
    {
        if (box?.DataContext is IonKindRow row && (box.Text ?? string.Empty).Trim() != row.Name && !Ionized(kinds => kinds.Rename(row, box.Text)))
        {
            box.Text = row.Name;
        }
    }

    /// <summary>Shows the kinds where the ions' settings are what is listed.</summary>
    private void ShowIonKinds()
    {
        _kinds?.Refresh();
        this.FindControl<StackPanel>("IonKindsPart")!.IsVisible = _tree is { } tree && tree.Group == ModelSettings.Ions && string.IsNullOrWhiteSpace(tree.Search);
    }

    /// <summary>Makes a change to the kinds of ion, and redraws what follows from it or says why it was not made.</summary>
    private bool Ionized(Func<IonKindsViewModel, bool> change)
    {
        if (_kinds is not { } kinds || _tree is null || _gate.Busy)
        {
            return false;
        }

        var changed = change(kinds);

        this.FindControl<TextBlock>("IonKindsRefused")!.IsVisible = kinds.Refused.Length > 0;
        Text("IonKindsRefused", kinds.Refused);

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
