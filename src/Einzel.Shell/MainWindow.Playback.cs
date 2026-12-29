using System.Diagnostics;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The bar that plays the ions along their paths.</summary>
/// <remarks>What it does to the time is <see cref="PlaybackControl"/>'s; this passes it the time and draws the instant.</remarks>
public sealed partial class MainWindow
{
    private readonly PlaybackControl _play = new();
    private readonly Stopwatch _sinceTick = new();
    private DispatcherTimer? _ticking;
    private IonOverlay? _ions;
    private bool _fillingPlay;

    private void WirePlay()
    {
        var open = this.FindControl<ToggleButton>("PlayIons")!;
        var speed = this.FindControl<ComboBox>("PlaySpeed")!;
        var at = this.FindControl<Slider>("PlayAt")!;

        speed.ItemsSource = PlaybackControl.SpeedNames;
        speed.SelectedIndex = PlaybackControl.Speeds.ToList().IndexOf(_play.Speed);

        open.IsCheckedChanged += (_, _) =>
        {
            if (!_fillingPlay)
            {
                _play.Open(open.IsChecked == true);
                ShowPlay();
            }
        };

        this.FindControl<Button>("PlayToggle")!.Click += (_, _) => { _play.Toggle(); ShowPlay(); };
        this.FindControl<Button>("PlayBack")!.Click += (_, _) => { _play.Step(forward: false); ShowPlay(); };
        this.FindControl<Button>("PlayOn")!.Click += (_, _) => { _play.Step(forward: true); ShowPlay(); };

        this.FindControl<Button>("SaveFilm")!.Click += (_, _) => _ = SavePictureAsync(film: true);

        speed.SelectionChanged += (_, _) =>
        {
            if (speed.SelectedIndex >= 0)
            {
                _play.Choose(PlaybackControl.Speeds[speed.SelectedIndex]);
                ShowPlay();
            }
        };

        at.ValueChanged += (_, e) =>
        {
            if (!_fillingPlay)
            {
                _play.Seek(e.NewValue);
                ShowPlay();
            }
        };

        _ticking = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) =>
        {
            var passed = _sinceTick.Elapsed.TotalSeconds;
            _sinceTick.Restart();

            // A window held up for a moment - a dialog, a long redraw - goes on from where it was, and not
            // from where it would have been.
            if (_play.Pass(Math.Min(passed, 0.25)))
            {
                ShowPlay();
            }
        });
        _ticking.Stop();
    }

    /// <summary>Takes in a picture that has been drawn.</summary>
    private void PlayedAgain(ViewportOutcome? outcome)
    {
        _play.Take(outcome);

        var open = this.FindControl<ToggleButton>("PlayIons")!;
        open.IsEnabled = _play.Flights is not null;
        ShowPlay();
    }

    /// <summary>Draws the instant and fills in the bar.</summary>
    private void ShowPlay()
    {
        if (_view is { } view)
        {
            view.Playing = _play.On;
        }

        _ions?.Show(_play.Flights, _play.AtUs);

        if (_flight.Selected is not null)
        {
            _flight.Follow(_play.AtUs);
            ShowFlight();
        }

        if (_play.Running && _ticking is { IsEnabled: false })
        {
            _sinceTick.Restart();
            _ticking.Start();
        }
        else if (!_play.Running)
        {
            _ticking?.Stop();
        }

        _fillingPlay = true;

        try
        {
            this.FindControl<ToggleButton>("PlayIons")!.IsChecked = _play.On;
            this.FindControl<StackPanel>("PlayBar")!.IsVisible = _play.On;
            this.FindControl<Slider>("PlayAt")!.Value = _play.Fraction;
            this.FindControl<Button>("PlayToggle")!.Content = _play.PlayText;
            Text("PlayClock", _play.Clock);
            Text("PlayCount", _play.Count);
            Text("PlayRate", _play.Rate);
        }
        finally
        {
            _fillingPlay = false;
        }
    }
}
