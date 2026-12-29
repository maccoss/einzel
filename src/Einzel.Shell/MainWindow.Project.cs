using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The project's own buttons, and what the Save menu writes besides a picture.</summary>
public sealed partial class MainWindow
{
    private void WireProject()
    {
        this.FindControl<MenuItem>("NewProject")!.Click += (_, _) => _ = NewProjectAsync();
        this.FindControl<MenuItem>("SaveCopy")!.Click += (_, _) => _ = SaveCopyAsync();
        this.FindControl<MenuItem>("SaveSection")!.Click += (_, _) => _ = SaveSectionAsync();
        this.FindControl<MenuItem>("ExportField")!.Click += (_, _) => _ = ExportAsync(field: true);
        this.FindControl<MenuItem>("ExportMesh")!.Click += (_, _) => _ = ExportAsync(field: false);
        this.FindControl<Button>("ProjectTest")!.Click += (_, _) => _ = CheckProjectAsync("running the tests...", (p, lease) => p.TestAsync(Doing("ProjectStatus", "running", lease), lease.Stopping));
        this.FindControl<Button>("ProjectVerify")!.Click += (_, _) => _ = CheckProjectAsync("checking the stored results...", (p, _) => p.VerifyAsync());
        this.FindControl<Button>("ProjectDoctor")!.Click += (_, _) => _ = CheckProjectAsync("looking at this computer...", (p, _) => p.DoctorAsync());
        this.FindControl<Button>("ProjectReport")!.Click += (_, _) => _ = ReportAsync();

        this.FindControl<ItemsControl>("ProjectModels")!.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: ProjectRow { CanOpen: true } row })
            {
                Open(row.FullPath);
            }
        });
    }

    private async Task NewProjectAsync()
    {
        if (_gate.Busy)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose an empty folder for the project",
            AllowMultiple = false,
        }).ConfigureAwait(true);

        if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
        {
            Adopt(() => ShellSession.NewProject(path, Person()), "a project in " + path);
        }
    }

    private async Task SaveCopyAsync()
    {
        if (_session is not { } session || _gate.Busy)
        {
            return;
        }

        var from = session.Journal.ModelPath;

        if (await WhereAsync("Save a copy of this model", Path.GetFileNameWithoutExtension(from) + "-copy", overwrites: false, ("json", "Einzel model")).ConfigureAwait(true) is { } destination)
        {
            // Built inside New, so that a copy which cannot be opened is not left behind.
            Adopt(
                () => ShellSession.New(destination, ModelSource.Model, from, Person(), s =>
                {
                    _ = new ModelTreeViewModel(s);
                    return s;
                }),
                destination);
        }
    }

    private async Task SaveSectionAsync()
    {
        if (_session is not { } session)
        {
            return;
        }

        // What the picture is cut on when it is asked for, before the dialog.
        var cut = _cut.Cut;

        if (await WhereAsync("Save a drawing of a section", Stem(session) + ".section", overwrites: true, ("svg", "SVG drawing"), ("pdf", "PDF")).ConfigureAwait(true) is { } path)
        {
            await WriteAsync("drawing the section...", async () =>
            {
                var drawn = await session.SaveSectionAsync(cut, path).ConfigureAwait(true);

                return Saved(path, drawn.WarningCodes());
            }).ConfigureAwait(true);
        }
    }

    private async Task ExportAsync(bool field)
    {
        if (_session is not { } session)
        {
            return;
        }

        var kind = field ? ("vti", "VTK image data, which ParaView reads") : ("obj", "Wavefront OBJ, which 3D programs read");

        if (await WhereAsync(field ? "Save the field" : "Save the electrodes", Stem(session), overwrites: true, kind).ConfigureAwait(true) is { } path)
        {
            await WriteAsync(field ? "solving the field and writing it..." : "writing the electrodes...", async () =>
            {
                var written = await session.ExportAsync(field, path).ConfigureAwait(true);

                return Saved(path, written.Warnings.Select(w => w.Code));
            }).ConfigureAwait(true);
        }
    }

    private static string Stem(ShellSession session) => Path.GetFileNameWithoutExtension(session.Journal.ModelPath);

    /// <summary>What the status line says of a file written: where it is, and the first thing to know about it.</summary>
    private static string Saved(string path, IEnumerable<string> codes) =>
        "saved " + path + (codes.Select(c => WarningWords.Of(c)?.Text).FirstOrDefault(t => t is not null) is { } text ? "   ·   " + Words.Advice(text) : string.Empty);

    /// <summary>Asks where a file goes.</summary>
    /// <param name="title">The dialog's title.</param>
    /// <param name="name">The name it offers, without its extension.</param>
    /// <param name="overwrites">Whether what writes there replaces a file. Where it refuses to, asking whether to would be asking for a yes that changes nothing.</param>
    /// <param name="kinds">What the file can be, the usual one first.</param>
    /// <returns>The path, or null where the dialog was closed or the place is not on this machine.</returns>
    private async Task<string?> WhereAsync(string title, string name, bool overwrites, params (string Extension, string What)[] kinds)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = $"{name}.{kinds[0].Extension}",
            DefaultExtension = kinds[0].Extension,
            ShowOverwritePrompt = overwrites,
            FileTypeChoices = [.. kinds.Select(k => new FilePickerFileType(k.What) { Patterns = ["*." + k.Extension] })],
        }).ConfigureAwait(true);

        return file?.TryGetLocalPath();
    }

    /// <summary>Writes a file that may have a field to solve first, holding the gate a run holds.</summary>
    private async Task WriteAsync(string doing, Func<Task<string>> write)
    {
        using var lease = _gate.TryBegin(HeavyRun.Project);

        if (lease is null)
        {
            _status.Text = "Something else is running. Save it again once that has finished.";
            return;
        }

        var said = this.FindControl<TextBlock>("ProjectStatus")!.Text;
        _status.Text = doing;

        try
        {
            _status.Text = await write().ConfigureAwait(true);
        }
        catch (Exception refused)
        {
            _status.Text = "Could not save it: " + Reason(refused);
        }
        finally
        {
            TakeBackStopping("ProjectStatus", said);
        }

        _tree?.RefreshHistory();
    }

    private async Task CheckProjectAsync(string doing, Func<ProjectViewModel, RunLease, Task<bool>> check)
    {
        if (_project is not { } project)
        {
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Project);

        if (lease is null)
        {
            return;
        }

        Text("ProjectStatus", doing);

        try
        {
            _ = await check(project, lease).ConfigureAwait(true);

            Text("ProjectStatus", project.Status);
            this.FindControl<ScrollViewer>("ProjectChecksPart")!.IsVisible = project.Checks.Count > 0;

            if (project.Stopped)
            {
                _status.Text = project.Status;
            }
        }
        catch (Exception refused)
        {
            Text("ProjectStatus", "Could not check the project: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(project.Stopped);
        }

        _tree?.RefreshHistory();
    }

    private async Task ReportAsync()
    {
        if (_session is not { } session)
        {
            return;
        }

        Text("ProjectStatus", "writing the report...");

        try
        {
            var page = await session.ReportAsync().ConfigureAwait(true);

            Text("ProjectStatus", "wrote " + page);

            // A page nobody can open from here is still written, and the line says where.
            await Launcher.LaunchFileInfoAsync(new FileInfo(page)).ConfigureAwait(true);
        }
        catch (Exception refused)
        {
            Text("ProjectStatus", "Could not write the report: " + Reason(refused));
        }

        _tree?.RefreshHistory();
    }
}
