using Avalonia.Controls;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>What a run would cost, and the two ways of working a model out side by side.</summary>
public sealed partial class MainWindow
{
    private readonly CompareViewModel _compare = new();

    private void WireCompare()
    {
        Box("CompareIons").Text = CompareViewModel.StartingIons;
        Items("CompareRows", _compare.Rows);
        Items("CompareWarnings", _compare.Warnings);

        this.FindControl<Button>("ResultsCost")!.Click += (_, _) => _ = CostAsync();
        this.FindControl<Button>("CompareRun")!.Click += (_, _) => _ = CompareAsync();
    }

    private void ForgetCompare()
    {
        _compare.Forget();
        Text("CompareStatus", string.Empty);
    }

    /// <summary>Says what a run would take, beside the button that would start it.</summary>
    private async Task CostAsync()
    {
        if (_session is not { } session)
        {
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Results);

        if (lease is null)
        {
            return;
        }

        Text("ResultsCostSays", "trying a small part of it...");

        try
        {
            var estimating = session.EstimateAsync();
            _tree?.RefreshHistory();

            Text("ResultsCostSays", EstimateCommand.Say(await estimating.ConfigureAwait(true)));
        }
        catch (Exception refused)
        {
            Text("ResultsCostSays", "Could not work that out: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(stopped: false);
        }
    }

    private async Task CompareAsync()
    {
        if (_session is not { } session)
        {
            return;
        }

        if (_compare.Ions(Box("CompareIons").Text?.Trim()) is not { } ions)
        {
            Text("CompareStatus", _compare.Status);
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Compare);

        if (lease is null)
        {
            return;
        }

        Text("CompareStatus", "starting...");

        try
        {
            var comparing = session.CompareAsync(ions, Doing("CompareStatus", "comparing", lease), lease.Stopping);
            _tree?.RefreshHistory();

            await _compare.ShowAsync(comparing).ConfigureAwait(true);
            Text("CompareStatus", _compare.Status);

            if (_compare.Stopped)
            {
                _status.Text = _compare.Status;
            }
        }
        catch (Exception refused)
        {
            Text("CompareStatus", "Could not compare them: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(_compare.Stopped);
        }
    }
}
