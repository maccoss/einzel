using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The lists above the settings: the kinds of ion over the ions', the magnets over the field's, and the planes ions are recorded at over the flight's.</summary>
public sealed partial class MainWindow
{
    // Each list is a box a row, a button that adds one, a line that says what was refused, and the part they are in.
    private readonly NamedList _kinds = new("IonKinds", "IonAdd", "IonKindsRefused", "IonKindsPart", ModelSettings.Ions);
    private readonly NamedList _planes = new("Planes", "PlaneAdd", "PlanesRefused", "PlanesPart", ModelSettings.Flight);
    private readonly NamedList _magnets = new("Magnets", "MagnetAdd", "MagnetsRefused", "MagnetsPart", ModelSettings.Field);

    private void WireNamedList(NamedList named)
    {
        var list = this.FindControl<ItemsControl>(named.List)!;

        list.AddHandler(InputElement.KeyDownEvent, (_, e) => OnNameKey(named, e), RoutingStrategies.Tunnel);
        WireLeaving(list, box => TakeName(named, box));
        list.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: NamedRow row } && !TakeLeft())
            {
                Change(named, model => model.Rows.FirstOrDefault(r => r.Place == row.Place) is { } now && model.Remove(now));
            }
        }, RoutingStrategies.Bubble);

        this.FindControl<Button>(named.Adds)!.Click += (_, _) => Change(named, model => model.Add());
    }

    private void OnNameKey(NamedList named, KeyEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: NamedRow row } box || e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            box.Text = row.Name;
        }

        TakeName(named, box);
        e.Handled = true;
    }

    // Whether what was typed was refused.
    private bool TakeName(NamedList named, TextBox box)
    {
        if (box.DataContext is NamedRow row && (box.Text ?? string.Empty) != row.Name && !Change(named, model => model.Rename(row, box.Text)))
        {
            box.Text = row.Name;
            return named.Model?.Refused.Length > 0;
        }

        return false;
    }

    /// <summary>Shows a list where the settings it goes with are what is listed.</summary>
    private void ShowNamedList(NamedList named)
    {
        named.Model?.Refresh();
        this.FindControl<StackPanel>(named.Part)!.IsVisible = _tree is { } tree && tree.Group == named.Group && string.IsNullOrWhiteSpace(tree.Search);
    }

    /// <summary>Shows a newly opened model's list.</summary>
    private void OpenNamedList(NamedList named, NamedListViewModel model)
    {
        named.Model = model;
        Items(named.List, model.Rows);
        Text(named.Refused, string.Empty);
    }

    /// <summary>Makes a change to a list, and redraws what follows from it or says why it was not made.</summary>
    private bool Change(NamedList named, Func<NamedListViewModel, bool> change)
    {
        if (named.Model is not { } model || _tree is null || _gate.Busy)
        {
            return false;
        }

        var changed = change(model);

        this.FindControl<TextBlock>(named.Refused)!.IsVisible = model.Refused.Length > 0;
        Text(named.Refused, model.Refused);

        if (changed)
        {
            Edited();
        }

        return changed;
    }

    /// <summary>One of the lists: the names of its controls, the settings it is shown with, and the open model's.</summary>
    private sealed class NamedList(string list, string adds, string refused, string part, string group)
    {
        public string List { get; } = list;

        public string Adds { get; } = adds;

        public string Refused { get; } = refused;

        public string Part { get; } = part;

        public string Group { get; } = group;

        public NamedListViewModel? Model { get; set; }
    }
}
