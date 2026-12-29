using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>A setting of one's own added to the model, and one nothing uses taken out.</summary>
public sealed partial class MainWindow
{
    private void WireNewSetting()
    {
        var open = this.FindControl<ToggleButton>("NewSettingOpen")!;

        open.IsCheckedChanged += (_, _) =>
        {
            this.FindControl<StackPanel>("NewSetting")!.IsVisible = open.IsChecked == true;

            if (open.IsChecked == true)
            {
                var units = this.FindControl<ComboBox>("NewSettingUnit")!;

                (units.ItemsSource, units.SelectedIndex) = (_tree?.Units, 0);
                this.FindControl<TextBox>("NewSettingName")!.Focus();
            }
        };

        this.FindControl<Button>("NewSettingAdd")!.Click += (_, _) => AddSetting();

        foreach (var name in new[] { "NewSettingName", "NewSettingValue" })
        {
            this.FindControl<TextBox>(name)!.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    e.Handled = true;

                    if (e.Key == Key.Enter)
                    {
                        AddSetting();
                    }
                    else
                    {
                        open.IsChecked = false;
                    }
                }
            };
        }

        // A warning is listed on several tabs.
        AddHandler(Button.ClickEvent, OnGoes, RoutingStrategies.Bubble);

        _parameters.AddHandler(Button.ClickEvent, (_, e) =>
        {
            switch ((e.Source as Button)?.DataContext)
            {
                case ParameterRow { Elsewhere: true } row when _tree?.WorkedOutFrom(row) is { } from:
                    // Listed where the search is cleared, which choosing the group that is chosen already does not do.
                    this.FindControl<TextBox>("ParameterSearch")!.Text = string.Empty;
                    this.FindControl<ListBox>("SettingGroups")!.SelectedItem = ParameterRow.Instrument;

                    if (!from.Editable)
                    {
                        this.FindControl<CheckBox>("ShowCalculated")!.IsChecked = true;
                    }

                    GoTo(from.Name);
                    break;

                case ParameterRow { Removable: true } row:
                    Settle(tree => tree.Remove(row));
                    break;
            }
        }, RoutingStrategies.Bubble);
    }

    /// <summary>Shows the way to add a setting where the model's own are what is listed.</summary>
    private void ShowNewSetting() =>
        this.FindControl<StackPanel>("NewSettingPart")!.IsVisible =
            _tree is { } tree && tree.Group == ParameterRow.Instrument && string.IsNullOrWhiteSpace(tree.Search);

    private void AddSetting()
    {
        var (name, value) = (this.FindControl<TextBox>("NewSettingName")!, this.FindControl<TextBox>("NewSettingValue")!);

        if (Settle(tree => tree.Add(name.Text, value.Text, this.FindControl<ComboBox>("NewSettingUnit")!.SelectedItem as string)))
        {
            (name.Text, value.Text) = (string.Empty, string.Empty);
            this.FindControl<ToggleButton>("NewSettingOpen")!.IsChecked = false;
        }
    }

    private bool Settle(Func<ModelTreeViewModel, bool> change)
    {
        if (_tree is not { } tree || _gate.Busy)
        {
            return false;
        }

        var changed = change(tree);

        Committed(changed ? ParameterEdit.Applied : ParameterEdit.Refused, () => { });

        return changed;
    }
}
