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

        this.FindControl<Button>("ResultsCost")!.Click += (_, _) => _ = SayAsync("trying a small part of it...", async s => EstimateCommand.Say(await s.EstimateAsync().ConfigureAwait(true)));
        this.FindControl<Button>("ResultsSolve")!.Click += (_, _) => _ = SayAsync("solving the field...", async s => string.Join(' ', SolveCommand.Say(await s.SolveAsync().ConfigureAwait(true))));
        this.FindControl<Button>("ResultsMesh")!.Click += (_, _) => _ = CheckMeshAsync();
        this.FindControl<Button>("CompareRun")!.Click += (_, _) => _ = CompareAsync();
    }

    private void ForgetCompare()
    {
        _compare.Forget();
        Text("CompareStatus", string.Empty);
    }

    /// <summary>Says a line over the comparison shown, and that it is of the model before an edit where it is.</summary>
    private void SayCompared(string line) => Text("CompareStatus", line + (_compare.IsDated ? Dated : string.Empty));

    /// <summary>Says something of the model beside the button that would run it: what a run would take, or how its field solved.</summary>
    private async Task SayAsync(string doing, Func<ShellSession, Task<string>> ask)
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

        var said = this.FindControl<TextBlock>("ResultsStatus")!.Text;
        Text("ResultsCostSays", doing);

        try
        {
            var asking = ask(session);
            _tree?.RefreshHistory();

            Text("ResultsCostSays", await asking.ConfigureAwait(true));
        }
        catch (Exception refused)
        {
            Text("ResultsCostSays", "Could not work that out: " + Reason(refused));
        }
        finally
        {
            TakeBackStopping("ResultsStatus", said);
            HeardTooLate(stopped: false);
        }
    }

    /// <summary>Works the figures out on a finer mesh, and says above them and beside each how far they move.</summary>
    private async Task CheckMeshAsync()
    {
        if (_session is not { } session || _results is not { } results)
        {
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Mesh);

        if (lease is null)
        {
            return;
        }

        Text("ResultsCostSays", "checking the mesh...");

        try
        {
            var checking = results.CheckMeshAsync(Doing("ResultsCostSays", "checking the mesh", lease), lease.Stopping);
            var of = session.Journal.Content;
            _tree?.RefreshHistory();

            var said = await checking.ConfigureAwait(true);

            if (ReferenceEquals(session, _session))
            {
                Text("ResultsCostSays", said + (session.Journal.Content == of ? string.Empty : Dated));
            }

            if (results.MeshCheckStopped)
            {
                _status.Text = said;
            }
        }
        catch (Exception refused)
        {
            Text("ResultsCostSays", "Could not check the mesh: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(results.MeshCheckStopped);
        }
    }

    private async Task CompareAsync()
    {
        if (_session is not { } session)
        {
            return;
        }

        if (CompareViewModel.Ions(Box("CompareIons").Text?.Trim(), out var wanted) is not { } ions)
        {
            SayCompared(wanted!);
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
            SayCompared(_compare.Status);

            if (_compare.Stopped)
            {
                _status.Text = _compare.Status;
            }
        }
        catch (Exception refused)
        {
            SayCompared("Could not compare them: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(_compare.Stopped);
        }
    }
}
