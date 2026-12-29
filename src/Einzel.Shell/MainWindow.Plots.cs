using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <content>The plots of a stored run, and the scan panel.</content>
public sealed partial class MainWindow
{
    /// <summary>Whether a list has nothing in it, for the sentence that stands in its place.</summary>
    public static readonly FuncValueConverter<int, bool> IsNone = new(count => count == 0);

    /// <summary>A setting's or a figure's name as the settings list and the results write it.</summary>
    public static readonly FuncValueConverter<string, string> InWords = new(name => name is null ? string.Empty : Words.Of(name));

    /// <summary>What a box for a parameter's tolerance is called, for somebody who hears the window.</summary>
    public static readonly FuncValueConverter<string, string> ToleranceOf = new(name => name is null ? string.Empty : "Tolerance of " + Words.Of(name));

    private RunPlotViewModel? _runPlot;
    private ScanViewModel? _scan;

    // Set while the panel's own values are being put in its controls, so that a list being
    // filled is not taken for somebody choosing from it.
    private bool _filling;

    /// <summary>Connects the plot and scan controls, once.</summary>
    private void WirePlots()
    {
        var kind = Combo("RunPlotKind");

        kind.SelectionChanged += (_, _) =>
        {
            if (!_filling && kind.SelectedItem is string of && _runPlot is not null && of != _runPlot.Plot?.Of)
            {
                _runPlot.Refresh(of);
                ShowRunPlot();
            }
        };

        this.FindControl<Button>("RunPlotSave")!.Click += (_, _) => _ = SaveAsync(_runPlot?.Plot, "ResultsStatus");
        this.FindControl<Button>("ScanSave")!.Click += (_, _) => _ = SaveAsync(_scan?.Plot, "ScanStatus");
        this.FindControl<Button>("ScanRun")!.Click += (_, _) => _ = ScanAsync();
        this.FindControl<Button>("ScanAddAlso")!.Click += (_, _) =>
        {
            _scan?.AddAlso();
            ShowAlso();
        };
        this.FindControl<Button>("ScanUse")!.Click += (_, _) => UseBest();

        Combo("ScanKind").ItemsSource = ScanViewModel.Kinds;
        Combo("ScanKind").SelectedIndex = 0;
        Combo("ScanKind").SelectionChanged += (_, _) =>
        {
            if (!_filling && _scan is { } scan && Combo("ScanKind").SelectedIndex is var chosen and >= 0)
            {
                scan.Kind = (StudyKind)chosen;
                ShowKind();
            }
        };

        Combo("ScanGoal").ItemsSource = ScanViewModel.Goals;
        Combo("ScanGoal").SelectionChanged += (_, _) => ShowTarget();

        // Another figure has another goal, and another unit for the value to come near to.
        Combo("ScanFigure").SelectionChanged += (_, _) =>
        {
            if (!_filling)
            {
                TakeScanBoxes();
                FillScanBoxes();
            }
        };

        this.FindControl<ScrollViewer>("ScanScroll")!.AddHandler(TextInputEvent, OnTypedInList, RoutingStrategies.Tunnel);

        Combo("ScanParameterBox").SelectionChanged += (_, _) =>
        {
            if (!_filling && Combo("ScanParameterBox").SelectedItem is ScanParameter chosen)
            {
                // What has been typed and chosen so far is taken first, or the other boxes would
                // go back to what the panel last knew.
                TakeScanBoxes();
                _scan?.Choose(chosen);
            }
        };

        Combo("ScanStored").SelectionChanged += (_, _) =>
        {
            if (!_filling)
            {
                _scan?.Show(Combo("ScanStored").SelectedItem as StoredScan);
            }
        };
    }

    private readonly TypeAhead _ahead = new();

    /// <summary>Goes to the entry of a list that starts with what is typed while it has the focus, open or closed.</summary>
    /// <remarks>
    /// A list looks for what is typed by itself, in what its entries are as text. That is what a list of words shows, and is nothing
    /// like what these show, so this comes first.
    /// </remarks>
    private void OnTypedInList(object? sender, TextInputEventArgs e)
    {
        if (e.Text is not { Length: > 0 } typed || e.Source is TextBox
            || (e.Source as ILogical)?.GetSelfAndLogicalAncestors().OfType<ComboBox>().FirstOrDefault() is not { } list)
        {
            return;
        }

        var entries = list.Items.Select(item => item switch
        {
            ScanParameter p => Words.Of(p.Name),
            FigureOfMeritInfo f => Words.Of(f.Name),
            StoredScan s => s.Name,
            _ => item?.ToString() ?? string.Empty,
        }).ToList();

        if (_ahead.Next(list, entries, list.SelectedIndex, typed, DateTime.UtcNow) is { } found)
        {
            list.SelectedIndex = found;
            e.Handled = true;
        }
    }

    private ComboBox Combo(string name) => this.FindControl<ComboBox>(name)!;

    private TextBox Box(string name) => this.FindControl<TextBox>(name)!;

    /// <summary>Puts a newly opened model's plots and scan panel in place of the last one's.</summary>
    private void AdoptPlots(ShellSession session)
    {
        _runPlot = new RunPlotViewModel(session);
        // What somebody was doing is what they go on doing with another model.
        _scan = new ScanViewModel(session) { Kind = _scan?.Kind ?? StudyKind.Scan };
        _scan.Changed += (_, _) => ShowScan();
        _scan.Offered += (_, _) => FillScanBoxes();

        ShowRunPlot();
        FillScanBoxes();
        ShowScan();
    }

    /// <summary>Reads the stored run's plot again, and shows it or takes it down.</summary>
    private void RefreshRunPlot()
    {
        _runPlot?.Refresh();
        ShowRunPlot();
    }

    private void ShowRunPlot()
    {
        var plot = _runPlot?.Plot;

        this.FindControl<DockPanel>("RunPlotArea")!.IsVisible = plot is not null;
        this.FindControl<PlotView>("RunPlot")!.Plot = plot;

        Filling(() =>
        {
            var kind = Combo("RunPlotKind");
            kind.ItemsSource = _runPlot?.Kinds;
            kind.SelectedItem = plot?.Of;
        });
    }

    /// <summary>Puts what the panel offers in its boxes.</summary>
    private void FillScanBoxes()
    {
        if (_scan is not { } scan)
        {
            return;
        }

        Filling(() =>
        {
            Choices("ScanParameterBox", scan.Parameters, scan.Parameter);
            Choices("ScanFigure", scan.Figures, scan.Figure);

            Box("ScanFrom").Text = scan.From;
            Box("ScanTo").Text = scan.To;
            Box("ScanPoints").Text = scan.Points;
            this.FindControl<CheckBox>("ScanLog")!.IsChecked = scan.Logarithmic;
            Combo("ScanGoal").SelectedIndex = (int)scan.Goal;
            Box("ScanTarget").Text = scan.Target;
            Box("ScanThreshold").Text = scan.Threshold;
            Box("ScanDraws").Text = scan.Draws;
            this.FindControl<CheckBox>("ScanNormal")!.IsChecked = scan.Normal;
            this.FindControl<CheckBox>("ScanFromSolved")!.IsChecked = scan.StartFromSolved;
            Combo("ScanKind").SelectedIndex = (int)scan.Kind;

            this.FindControl<ItemsControl>("ScanAlso")!.ItemsSource = scan.Also;
            this.FindControl<ItemsControl>("ScanTolerances")!.ItemsSource = scan.Tolerances;
        });

        ShowKind();
        ShowTarget();

        Show("ScanFigureAbout", scan.FigureAbout);
        this.FindControl<TextBlock>("ScanUnit")!.Text = scan.Parameter?.Unit is { } unit and not "1" ? unit : string.Empty;
    }

    /// <summary>The boxes of what is to be done, and no others.</summary>
    private void ShowKind()
    {
        var kind = _scan?.Kind ?? StudyKind.Scan;

        void Only(string row, bool there) => this.FindControl<Control>(row)!.IsVisible = there;

        Only("ScanVaryRow", kind != StudyKind.Tolerances);
        Only("ScanAlsoRow", kind is StudyKind.Best or StudyKind.Scan);
        ShowAlso();
        Only("ScanPointsRow", kind == StudyKind.Scan);
        Only("ScanTolerancesRow", kind == StudyKind.Tolerances);
        Only("ScanGoalRow", kind == StudyKind.Best);
        Only("ScanThresholdRow", kind == StudyKind.Edge);

        ToolTip.SetTip(this.FindControl<Button>("ScanRun")!, kind switch
        {
            StudyKind.Best => "Look over the range and close in on the best values (einzel optimize)",
            StudyKind.Edge => "Close in on where the figure crosses the value (einzel boundary)",
            StudyKind.Tolerances => "Build instruments within the tolerances and see how the figure spreads (einzel sweep)",
            _ => "Read the figure at evenly spaced points (einzel scan)",
        });
    }

    /// <summary>What there is to say of a second setting: whether one can be added, and what it does.</summary>
    private void ShowAlso()
    {
        var add = this.FindControl<Button>("ScanAddAlso")!;
        add.IsVisible = _scan?.CanAddAlso == true;

        ToolTip.SetTip(add, _scan?.Kind == StudyKind.Scan
            ? "Read the figure at every pair of two settings, and draw it as a map"
            : "Search several settings together: the best of one often depends on another");

        this.FindControl<TextBlock>("ScanPointsOf")!.Text = _scan is { Kind: StudyKind.Scan, Also.Count: > 0 } ? "points of each" : "points";
        this.FindControl<CheckBox>("ScanLog")!.Content = _scan is { Kind: StudyKind.Scan, Also.Count: > 0 } ? "the first spaced by ratio" : "spaced by ratio";
    }

    private void OnAlsoRemoved(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is AlsoVaried row)
        {
            _scan?.Also.Remove(row);
            ShowAlso();
        }
    }

    /// <summary>The box for a value to come near to, there only for the goal that has one.</summary>
    private void ShowTarget()
    {
        var near = Combo("ScanGoal").SelectedIndex == (int)SearchGoal.Nearest;

        Box("ScanTarget").IsVisible = near;
        this.FindControl<TextBlock>("ScanTargetUnit")!.Text = near && _scan?.Figure?.Unit is { } unit and not "1" ? unit : string.Empty;
        this.FindControl<TextBlock>("ScanThresholdUnit")!.Text = _scan?.Figure?.Unit is { } of and not "1" ? of : string.Empty;
    }

    /// <summary>Puts the best value found in the model, as an edit like any other.</summary>
    private void UseBest()
    {
        if (_scan?.Best is not { Count: > 0 } best || _tree is null || _gate.Busy)
        {
            return;
        }

        var applied = _tree.Use(best);

        ShowTree(refused: !applied);

        if (applied)
        {
            _current = false;
            Changed();
            _ = _redraw.RequestAsync();
        }
    }

    // The lists are the panel's own and are refilled in place, so what is selected in each is put
    // back after.
    private void Choices(string name, System.Collections.IEnumerable items, object? chosen)
    {
        var combo = Combo(name);

        if (!ReferenceEquals(combo.ItemsSource, items))
        {
            combo.ItemsSource = items;
        }

        if (!Equals(combo.SelectedItem, chosen))
        {
            combo.SelectedItem = chosen;
        }
    }

    /// <summary>Shows the curve, its points and what the panel says, and leaves the boxes alone.</summary>
    private void ShowScan()
    {
        if (_scan is not { } scan)
        {
            return;
        }

        Filling(() => Choices("ScanStored", scan.Stored, scan.Stored.FirstOrDefault(s => s.Path == scan.Plot?.SourcePath)));

        Combo("ScanStored").IsVisible = scan.Stored.Count > 0;
        this.FindControl<Button>("ScanSave")!.IsEnabled = scan.Stored.Any(s => s.Path == scan.Plot?.SourcePath);

        var view = this.FindControl<PlotView>("ScanPlot")!;
        view.Plot = scan.Plot;
        view.IsVisible = scan.Plot is not null;

        // A map is read up as well as along, and has a longer account of itself above it.
        view.Height = scan.Plot?.Map is null ? 280.0 : 420.0;

        var use = this.FindControl<Button>("ScanUse")!;
        var best = scan.Best;
        use.IsVisible = best.Count > 0;
        use.Content = "Use " + string.Join(", ", best.Select(b => b.Text));

        Items("ScanRows", scan.Rows);

        Text("ScanStatus", scan.Status);
    }

    private void Filling(Action fill)
    {
        _filling = true;

        try
        {
            fill();
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>Takes what is in the boxes into the panel, as it stands when it is asked for.</summary>
    private void TakeScanBoxes()
    {
        if (_scan is null)
        {
            return;
        }

        _scan.From = Box("ScanFrom").Text ?? string.Empty;
        _scan.To = Box("ScanTo").Text ?? string.Empty;
        _scan.Points = Box("ScanPoints").Text ?? string.Empty;
        _scan.Logarithmic = this.FindControl<CheckBox>("ScanLog")!.IsChecked == true;
        _scan.Goal = (SearchGoal)Math.Max(Combo("ScanGoal").SelectedIndex, 0);
        _scan.Target = Box("ScanTarget").Text ?? string.Empty;
        _scan.Threshold = Box("ScanThreshold").Text ?? string.Empty;
        _scan.Draws = Box("ScanDraws").Text ?? string.Empty;
        _scan.Normal = this.FindControl<CheckBox>("ScanNormal")!.IsChecked == true;
        _scan.StartFromSolved = this.FindControl<CheckBox>("ScanFromSolved")!.IsChecked == true;

        // After the goal, which another figure changes.
        _scan.Figure = Combo("ScanFigure").SelectedItem as FigureOfMeritInfo ?? _scan.Figure;
    }

    /// <summary>Does what the panel describes, as a long run like any other.</summary>
    private async Task ScanAsync()
    {
        if (_scan is not { } scan || _session is null)
        {
            return;
        }

        TakeScanBoxes();

        if (!scan.Described())
        {
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Scan);

        if (lease is null)
        {
            return;
        }

        try
        {
            var running = scan.DoAsync(
                change => Dispatcher.UIThread.Post(() =>
                {
                    // A line queued behind a stop would say how much is left of a scan that is
                    // ending.
                    if (!lease.Ended && !_gate.StopRequested)
                    {
                        change();
                    }
                }),
                lease.Stopping);

            _tree?.RefreshHistory();

            if (await running.ConfigureAwait(true))
            {
                _read.Remove("Project");
            }
        }
        catch (Exception refused)
        {
            Text("ScanStatus", "Could not do that with this model: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(scan.Stopped);

            if (scan.Stopped)
            {
                _status.Text = scan.Status;
            }

            lease.Dispose();
            ReadIfUnread();
        }
    }

    /// <summary>Asks where to put the picture on the screen and writes it there as a PNG.</summary>
    /// <remarks>
    /// At the viewport's own size in device pixels, so the PNG is the picture on the screen and
    /// not a smaller copy of it, held to the still's range of 16 to 8192 pixels a side.
    /// </remarks>
    private Task SavePictureAsync() => SavePictureAsync(film: false);

    private async Task SavePictureAsync(bool film)
    {
        if (_session is not { } session || _view is not { } view || view.StillCamera() is not { } camera)
        {
            _status.Text = "There is no picture to save yet.";
            return;
        }

        var scaling = RenderScaling;
        var width = (int)Math.Clamp(Math.Round(view.Bounds.Width * scaling), 16, 8192);
        var height = (int)Math.Clamp(Math.Round(view.Bounds.Height * scaling), 16, 8192);

        // Taken now, before the dialog: what is saved is what was on the screen when it was asked for.
        var picture = new PictureOnScreen(camera, width, height, _electrodes.Hidden, _cut.Cut, _opacity < 1.0, _throughMetal, _play.AtUs, _coloredBy,
            _measure.Done ? _measure.Line?.Span() : null, _flight.Asked);
        var watched = _watched is not null;
        var speed = _play.Speed;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = film ? "Save the film" : "Save the picture",
            SuggestedFileName = Path.GetFileNameWithoutExtension(session.Journal.ModelPath) + (film ? ".gif" : ".png"),
            DefaultExtension = film ? "gif" : "png",
            FileTypeChoices = [film
                ? new FilePickerFileType("GIF, which slides and web pages play") { Patterns = ["*.gif"] }
                : new FilePickerFileType("PNG image") { Patterns = ["*.png"] }],
        }).ConfigureAwait(true);

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        _status.Text = film ? "filming the ions..." : "saving the picture...";

        try
        {
            var written = await (film ? session.SaveFilmAsync(picture, speed, path) : session.SavePictureAsync(picture, path)).ConfigureAwait(true);
            _status.Text = ShellSession.SavedPictureSaid(written, watched);
        }
        catch (Exception refused)
        {
            _status.Text = $"Could not save the {(film ? "film" : "picture")}: " + Reason(refused);
        }

        _tree?.RefreshHistory();
    }

    /// <summary>Asks where to put a plot and writes it there.</summary>
    /// <param name="plot">The plot, or null where there is none to save.</param>
    /// <param name="status">The panel's status line, which says what became of it.</param>
    private async Task SaveAsync(PlotOutcome? plot, string status)
    {
        if (plot is null || _session is not { } session)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save this plot",
            SuggestedFileName = Path.GetFileName(plot.SourcePath).Split('.')[0] + "." + plot.Of + ".svg",
            DefaultExtension = "svg",
            FileTypeChoices =
            [
                new FilePickerFileType("SVG drawing") { Patterns = ["*.svg"] },
                new FilePickerFileType("PDF") { Patterns = ["*.pdf"] },
            ],
        }).ConfigureAwait(true);

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            session.SavePlot(plot, path);
            Text(status, "saved " + path);
        }
        catch (Exception refused)
        {
            Text(status, "Could not save it: " + Reason(refused));
        }

        _tree?.RefreshHistory();
    }
}
