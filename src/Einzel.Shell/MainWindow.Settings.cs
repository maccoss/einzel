using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The settings, tried on the picture before they are kept.</summary>
public sealed partial class MainWindow
{
    /// <summary>How long typing has to rest before what is typed is drawn: 350 is not 3, then 35.</summary>
    private static readonly TimeSpan TypingRests = TimeSpan.FromMilliseconds(300);

    private readonly SettingTrial _trial = new();
    private readonly Coalescing _trying;
    private readonly DispatcherTimer _typed = new() { Interval = TypingRests };

    // The box being typed in, the slider's stretch for it, and whether the slider has hold of it.
    private TextBox? _editing;
    private SettingRange? _range;
    private SettingRange? _rangeOfKept;
    private string? _rangeOf;
    private bool _sliding;
    private bool _placingSlider;

    // What the picture on the screen is of, while it is of a value being tried.
    private double? _tried;
    private string? _triedSays;

    private void WireSettings()
    {
        _parameters.AddHandler(TextBox.TextChangedEvent, OnValueTyped, RoutingStrategies.Bubble);
        _typed.Tick += (_, _) =>
        {
            _typed.Stop();
            _ = _trying.RequestAsync();
        };

        var slider = this.FindControl<Slider>("SettingSlider")!;

        slider.ValueChanged += (_, _) => OnSlid(slider);

        // The thumb and the track answer the mouse themselves, so the ends of a drag are asked for whoever handled them.
        slider.AddHandler(PointerPressedEvent, (_, _) => _sliding = _editing is not null, RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(PointerReleasedEvent, (_, _) => LetGoOfSlider(), RoutingStrategies.Bubble | RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.PointerCaptureLost += (_, _) => LetGoOfSlider();
        this.FindControl<Button>("ScanThis")!.Click += (_, _) => ScanEdited();
    }

    /// <summary>Opens Scan on the setting being typed into, once what is typed is kept.</summary>
    private void ScanEdited()
    {
        if (_editing is not { DataContext: ParameterRow row } box || _scan is not { } scan)
        {
            return;
        }

        Commit(box);

        var panels = this.FindControl<TabControl>("Panels")!;
        panels.SelectedItem = panels.Items.OfType<TabItem>().First(t => t.Header is "Scan");
        ReadIfUnread();
        TakeScanBoxes();
        scan.Vary(row.Varied);
        FillScanBoxes();
    }

    /// <summary>Puts the slider under the setting being typed into.</summary>
    private void ShowSlider(TextBox? box)
    {
        _editing = box;

        // The last stretch is kept when the box goes, since the rows are made again by every edit.
        if (box?.DataContext is ParameterRow row)
        {
            _range = SettingRange.Again(row, row.Name == _rangeOf ? _range : null);
            _rangeOf = row.Name;
            _rangeOfKept = _range;
        }

        this.FindControl<Grid>("SettingSlide")!.IsVisible = box is not null && _range is not null;
        this.FindControl<Button>("ScanThis")!.IsVisible = box?.DataContext is ParameterRow { Scannable: true };

        if (box?.DataContext is ParameterRow { Value: { } value } of)
        {
            LayOutSlider(of, value);
        }
    }

    /// <summary>Lays the slider out over its stretch, at a value.</summary>
    private void LayOutSlider(ParameterRow of, double value)
    {
        if (_range is not { } range)
        {
            return;
        }

        var slider = this.FindControl<Slider>("SettingSlider")!;

        _placingSlider = true;
        (slider.Minimum, slider.Maximum) = (range.Low, range.High);
        _placingSlider = false;
        PlaceSlider(value);

        Text("SettingLow", SettingRange.Written(range.Low));
        Text("SettingHigh", SettingRange.Written(range.High) + (of.UnitShown.Length > 0 ? " " + of.UnitShown : string.Empty));
    }

    /// <summary>Forgets the slider with the model it was of: the next may have a setting of the same name.</summary>
    private void ForgetSlider()
    {
        _sliding = false;
        (_range, _rangeOf, _rangeOfKept) = (null, null, null);
        ShowSlider(null);
    }

    /// <summary>Puts the slider where a value is, which is not somebody sliding it.</summary>
    private void PlaceSlider(double value)
    {
        if (_sliding)
        {
            return;
        }

        _placingSlider = true;
        this.FindControl<Slider>("SettingSlider")!.Value = value;
        _placingSlider = false;
    }

    private void OnSlid(Slider slider)
    {
        if (_placingSlider || _range is not { } range || _editing is not { } box)
        {
            return;
        }

        box.Text = SettingRange.Written(range.Snap(slider.Value));
        TryValue(box, wait: false);
    }

    /// <summary>Keeps what the slider was let go at, and stays in the same setting for the next go.</summary>
    private void LetGoOfSlider()
    {
        if (!_sliding)
        {
            return;
        }

        _sliding = false;

        if (_editing is not { DataContext: ParameterRow row } box)
        {
            return;
        }

        Commit(box);
        GoTo(row.Name);
    }

    /// <summary>Puts the cursor in a setting's box, once an edit has made the rows again.</summary>
    private void GoTo(string name) => Dispatcher.UIThread.Post(
        () => _parameters.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(box => box is TextBox or ComboBox && box.DataContext is ParameterRow row && row.Name == name && box.IsEffectivelyVisible)?.Focus(),
        DispatcherPriority.Background);

    /// <summary>Goes to the setting a warning says to change, from its button.</summary>
    private void OnGoes(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (e.Source is not Button { DataContext: string label } button || !button.Classes.Contains("goes"))
        {
            return;
        }

        if (_tree?.Called(label) is not { } row)
        {
            _status.Text = $"This model has no \"{label}\" to set.";
            return;
        }

        GoTo(row);
    }

    // In whichever group it is listed, and whatever was being searched for.
    private void GoTo(ParameterRow row)
    {
        this.FindControl<TextBox>("ParameterSearch")!.Text = string.Empty;
        this.FindControl<ListBox>("SettingGroups")!.SelectedItem = row.Group;
        GoTo(row.Name);
    }

    private void OnValueTyped(object? sender, TextChangedEventArgs e)
    {
        // A box filled in by the list is not somebody typing.
        if (e.Source is TextBox box && ReferenceEquals(box, _editing) && !_sliding)
        {
            TryValue(box, wait: true);
        }
    }

    /// <summary>Steps the value in a box, for the arrow keys.</summary>
    /// <param name="box">The box.</param>
    /// <param name="steps">How many steps, and which way.</param>
    /// <returns>Whether there was a value to step.</returns>
    private bool StepValue(TextBox box, int steps)
    {
        if (box.DataContext is not ParameterRow row || _range is not { } range || _rangeOf != row.Name)
        {
            return false;
        }

        var from = _trial.Row == row ? _trial.Value : row.Value!.Value;

        (var to, _range) = range.Stepped(row, from, steps);
        LayOutSlider(row, to);
        box.Text = SettingRange.Written(to);
        TryValue(box, wait: false);

        return true;
    }

    /// <summary>Tries what a box says on the picture.</summary>
    private void TryValue(TextBox box, bool wait)
    {
        if (_gate.Busy || _tree is not { } tree || box.DataContext is not ParameterRow row || !tree.Parameters.Contains(row))
        {
            return;
        }

        var another = _trial.Take(row, box.Text);

        var at = _trial.Row is null ? row.Value ?? 0.0 : _trial.Value;

        if (_range is { } range && _rangeOf == row.Name && !range.Holds(at))
        {
            // Typed past the end of the slider, which is made again round what was typed.
            _range = SettingRange.Round(row, at) ?? range;
            LayOutSlider(row, at);
        }

        PlaceSlider(at);

        if (_trial.Row is null)
        {
            LeaveTrial();
            return;
        }

        if (!another)
        {
            return;
        }

        SayTrial();
        _typed.Stop();

        if (wait)
        {
            _typed.Start();
        }
        else
        {
            _ = _trying.RequestAsync();
        }
    }

    /// <summary>Puts back the picture and the line from before anything was tried.</summary>
    private void LeaveTrial()
    {
        var shown = _tried is not null;

        _typed.Stop();
        _trial.Forget();
        (_tried, _triedSays) = (null, null);

        if (_range != _rangeOfKept && _editing?.DataContext is ParameterRow { Value: { } value } row && row.Name == _rangeOf)
        {
            // A value typed past its end had made the slider longer.
            _range = _rangeOfKept;
            LayOutSlider(row, value);
        }

        if (Dragged)
        {
            return;
        }

        // Leaving a box nothing was tried in is no reason to touch the picture: after a value is kept, the
        // one on the screen is already of it.
        if (shown)
        {
            ShowUnmoved();
        }

        SaidBefore();
    }

    /// <summary>Ends a trial whose value is now the model's: the picture stays until the redraw takes its place.</summary>
    private void KeptTrial()
    {
        _typed.Stop();
        _trial.Forget();
        (_tried, _triedSays, _saidBefore) = (null, null, null);
    }

    /// <summary>Tries a value put in a box while the model was being redrawn, now that it has been.</summary>
    private void TryAfterRedraw()
    {
        if (_trial.Row is null)
        {
            return;
        }

        // The redraw took the picture's place, and the line's: where it failed the line says why, and that stays.
        (_tried, _triedSays, _saidBefore) = (null, null, null);

        if (!_current)
        {
            return;
        }

        SayTrial();
        _ = _trying.RequestAsync();
    }

    private void SayTrial()
    {
        if (_trial.Says(_sliding, _tried == _trial.Value ? _triedSays : _play.On ? "stop playing the ions to see it"
            : !_current && !_redraw.Busy ? "no picture of it, since the model as it was last kept could not be drawn"
            : null) is not { } says)
        {
            return;
        }

        _saidBefore ??= (_status.Text, ToolTip.GetTip(_status));
        _status.Text = says;
    }

    /// <summary>Draws the instrument with the setting at the value being tried, where that is quick enough.</summary>
    /// <remarks>One at a time, each of the value there is when it starts, as for an electrode being dragged.</remarks>
    private async Task TryOnceAsync()
    {
        if (_trial.Row is not { } row || _trial.MaySolve() is not { } solve || _session is not { } session || _drawn is not { } standing
            || Dragged || _redraw.Busy || !_current || _play.On || _gate.Busy || _tried == _trial.Value)
        {
            return;
        }

        var (path, value, asked, most) = (session.Journal.ModelPath, _trial.Value, _cut.Asked, _trial.MostGrowth);
        var picture = await Task.Run(() => SettingTrial.Draw(path, session.Solves, row.Name, value, solve, most)).ConfigureAwait(true);

        // The model was changed or another opened meanwhile, and how long this took is of neither.
        if (!ReferenceEquals(session, _session) || !ReferenceEquals(standing, _drawn) || !_current)
        {
            return;
        }

        _trial.Drew(row.Name, picture);

        var cut = picture.Scene is { } open ? await CutLikeThisAsync(open).ConfigureAwait(true) : null;

        if (!ReferenceEquals(row, _trial.Row) || !ReferenceEquals(standing, _drawn) || !_current || Dragged || _play.On)
        {
            return;
        }

        if (picture.Scene is { } scene)
        {
            ShowInstead(scene, cut, asked);
            _electrodes.Look(scene);
            (_tried, _triedSays) = (value, Words.Picture(scene) + Worst(scene.Warnings));
        }
        else if (picture.Refused is { } why)
        {
            // The last value there was a picture of stays on the screen, and the line says it is not this one.
            (_tried, _triedSays) = (value, $"not drawn: {why}");
        }

        SayTrial();
    }
}
