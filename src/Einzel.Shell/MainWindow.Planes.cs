using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The planes ions are recorded at, above the flight's settings.</summary>
public sealed partial class MainWindow
{
    private PlanesViewModel? _planes;

    private void WirePlanes()
    {
        var list = this.FindControl<ItemsControl>("Planes")!;

        list.AddHandler(InputElement.KeyDownEvent, OnPlaneKey, RoutingStrategies.Tunnel);
        WireLeaving(list, TakePlaneName);
        list.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: PlaneRow row } && !TakeLeft())
            {
                Planed(planes => planes.Planes.FirstOrDefault(r => r.Place == row.Place) is { } now && planes.Remove(now));
            }
        }, RoutingStrategies.Bubble);

        this.FindControl<Button>("PlaneAdd")!.Click += (_, _) => Planed(planes => planes.Add());
    }

    private void OnPlaneKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: PlaneRow row } box || e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            box.Text = row.Name;
        }

        TakePlaneName(box);
        e.Handled = true;
    }

    // Whether what was typed was refused.
    private bool TakePlaneName(TextBox box)
    {
        if (box.DataContext is PlaneRow row && (box.Text ?? string.Empty) != row.Name && !Planed(planes => planes.Rename(row, box.Text)))
        {
            box.Text = row.Name;
            return _planes?.Refused.Length > 0;
        }

        return false;
    }

    /// <summary>Shows the planes where the flight's settings are what is listed.</summary>
    private void ShowPlanes()
    {
        _planes?.Refresh();
        this.FindControl<StackPanel>("PlanesPart")!.IsVisible = _tree is { } tree && tree.Group == ModelSettings.Flight && string.IsNullOrWhiteSpace(tree.Search);
    }

    /// <summary>Makes a change to the planes, and redraws what follows from it or says why it was not made.</summary>
    private bool Planed(Func<PlanesViewModel, bool> change)
    {
        if (_planes is not { } planes || _tree is null || _gate.Busy)
        {
            return false;
        }

        var changed = change(planes);

        this.FindControl<TextBlock>("PlanesRefused")!.IsVisible = planes.Refused.Length > 0;
        Text("PlanesRefused", planes.Refused);

        if (changed)
        {
            Edited();
        }

        return changed;
    }
}
