using Avalonia.Controls;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The page a window with no model open shows.</summary>
public sealed partial class MainWindow
{
    private readonly RecentModels _recent = RecentModels.OfThisUser();

    private void WireStart()
    {
        this.FindControl<Button>("StartOpen")!.Click += (_, _) => _ = OpenFromPickerAsync();
        this.FindControl<Button>("StartProject")!.Click += (_, _) => _ = NewProjectAsync();

        this.FindControl<ItemsControl>("StartRecent")!.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: StartEntry entry })
            {
                Open(entry.Key);
            }
        });

        foreach (var list in new[] { "StartBoxes", "StartInstruments" })
        {
            this.FindControl<ItemsControl>(list)!.AddHandler(Button.ClickEvent, (_, e) =>
            {
                if (e.Source is Button { DataContext: StartEntry entry })
                {
                    _ = CreateAsync(ModelSource.Template, entry.Key);
                }
            });
        }
    }

    /// <summary>Shows the page, or takes it away for good once a model is open.</summary>
    private void ShowStart(bool show)
    {
        var page = this.FindControl<Border>("StartPanel")!;

        page.IsVisible = show;

        if (!show)
        {
            return;
        }

        // Listed as each is found to be there still, which is after the window has opened.
        this.FindControl<StackPanel>("StartRecentPart")!.IsVisible = false;
        _ = StartPage.FindRecentAsync(_recent.Paths, recent =>
        {
            this.FindControl<ItemsControl>("StartRecent")!.ItemsSource = recent;
            this.FindControl<StackPanel>("StartRecentPart")!.IsVisible = true;
        });

        try
        {
            this.FindControl<ItemsControl>("StartBoxes")!.ItemsSource = StartPage.Boxes(_catalog.Templates);
            this.FindControl<ItemsControl>("StartInstruments")!.ItemsSource = StartPage.Instruments(_catalog.Templates);
        }
        catch (Exception refused)
        {
            _status.Text = "Could not read the catalog: " + Reason(refused);
        }
    }
}
