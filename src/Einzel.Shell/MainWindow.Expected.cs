using Avalonia.Controls;
using Avalonia.Interactivity;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>A figure made a test of the project, from where it is read.</summary>
public sealed partial class MainWindow
{
    private void WireExpected() =>
        this.FindControl<ItemsControl>("ResultsList")!.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: FigureRow row, Tag: "keep" or "remove" } button)
            {
                _ = ExpectAsync(row, keep: button.Tag is "keep");
            }
        });

    private async Task ExpectAsync(FigureRow row, bool keep)
    {
        if (_results is not { } results)
        {
            return;
        }

        // It is measured the way the test will measure it, which may be a field to solve.
        using var lease = _gate.TryBegin(HeavyRun.Project);

        if (lease is null)
        {
            return;
        }

        var said = this.FindControl<TextBlock>("ProjectStatus")!.Text;
        Text("ResultsStatus", keep ? "measuring it as the test will..." : "taking the test away...");

        try
        {
            if (await (keep ? results.ExpectAsync(row) : results.ForgetAsync(row)).ConfigureAwait(true))
            {
                row.Expecting = false;
                _read.Remove("Project");
            }

            Text("ResultsStatus", results.Status + (!_resultsShown && results.Rows.Count > 0 ? Dated : string.Empty));
        }
        catch (Exception refused)
        {
            Text("ResultsStatus", "The test was not changed: " + Reason(refused));
        }
        finally
        {
            TakeBackStopping("ProjectStatus", said);
            HeardTooLate(stopped: false);
        }

        _tree?.RefreshHistory();
    }
}
