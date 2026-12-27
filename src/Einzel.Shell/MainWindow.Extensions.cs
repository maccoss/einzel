using Avalonia.Controls;
using Avalonia.Input;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>Making a figure of one's own, and trying it on the model that is open.</summary>
public sealed partial class MainWindow
{
    private void WireExtensions()
    {
        this.FindControl<Button>("ExtensionMake")!.Click += (_, _) => MakeExtension();
        Box("ExtensionName").KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                MakeExtension();
            }
        };

        this.FindControl<ItemsControl>("ExtensionGrid")!.AddHandler(Button.ClickEvent, (_, e) =>
        {
            switch (e.Source)
            {
                case Button { Tag: "try", DataContext: ExtensionRow row }:
                    _ = TryExtensionAsync(row);
                    break;

                case Button { Tag: "folder", DataContext: ExtensionRow row }:
                    _ = OpenExtensionAsync(row);
                    break;
            }
        });
    }

    private void MakeExtension()
    {
        if (_extensions is not { } extensions)
        {
            return;
        }

        try
        {
            if (extensions.Make(Box("ExtensionName").Text))
            {
                Box("ExtensionName").Text = string.Empty;

                // Scan lists the project's own figures, so it has one more.
                _read.Remove("Scan");
            }

            Text("ExtensionStatus", extensions.Status);
            Text("ExtensionInterpreter", extensions.Interpreter);
        }
        catch (Exception refused)
        {
            Text("ExtensionStatus", "Could not make it: " + Reason(refused));
        }

        _tree?.RefreshHistory();
    }

    private async Task TryExtensionAsync(ExtensionRow row)
    {
        using var lease = _gate.TryBegin(HeavyRun.Project);

        if (lease is null || _extensions is not { } extensions)
        {
            return;
        }

        var said = this.FindControl<TextBlock>("ProjectStatus")!.Text;
        SayTried("trying " + row.Name + "...");

        try
        {
            _ = await extensions.TryAsync(row).ConfigureAwait(true);
            SayTried(extensions.Tried);
        }
        catch (Exception refused)
        {
            SayTried("Could not try it: " + Reason(refused));
        }
        finally
        {
            TakeBackStopping("ProjectStatus", said);
            HeardTooLate(stopped: false);
        }

        _tree?.RefreshHistory();
    }

    private void SayTried(string text)
    {
        Text("ExtensionTried", text);
        this.FindControl<SelectableTextBlock>("ExtensionTried")!.IsVisible = text.Length > 0;
    }

    // The folder and not the file: Windows runs a Python file that is opened.
    private async Task OpenExtensionAsync(ExtensionRow row)
    {
        try
        {
            if (_session is { } session && await StorageProvider.TryGetFolderFromPathAsync(new Uri(session.ExtensionFolder(row.Directory))).ConfigureAwait(true) is { } folder)
            {
                await Launcher.LaunchFileAsync(folder).ConfigureAwait(true);
            }
        }
        catch (Exception refused)
        {
            Text("ExtensionStatus", "Could not open the folder: " + Reason(refused));
        }
    }
}
