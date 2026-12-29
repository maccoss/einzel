using Avalonia.Controls;
using Avalonia.Input;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The card of the ion whose path was clicked: layout and input, and no decision.</summary>
public sealed partial class MainWindow
{
    private readonly FlightSelection _flight = new();
    private bool _showingFlight;

    private void WireFlight()
    {
        this.FindControl<Button>("FlightPlay")!.Click += (_, _) =>
        {
            if (_flight.Selected is { } ion)
            {
                _play.From(ion.AtUs);
                ShowPlay();
            }
        };

        this.FindControl<Button>("FlightBehind")!.Click += (_, _) =>
        {
            var behind = _flight.Behind;
            _flight.WentBehind();
            _electrodes.Click(behind);
        };

        void Goes(string button, Action go) => this.FindControl<Button>(button)!.Click += (_, _) => Gone(go);

        Goes("FindIon", () => _flight.Find(_play.AtUs));
        Goes("FlightBefore", () => _flight.Step(-1, lost: false, _play.AtUs));
        Goes("FlightAfter", () => _flight.Step(1, lost: false, _play.AtUs));
        Goes("FlightLost", () => _flight.Step(1, lost: true, _play.AtUs));

        var number = this.FindControl<TextBox>("FlightNumber")!;
        number.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Gone(() => _flight.ByNumber(number.Text ?? string.Empty, _play.AtUs));
                number.SelectAll();
                e.Handled = true;
            }
        };

        // One typed and not gone to is not the one the card is about.
        number.LostFocus += (_, _) => number.Text = _flight.Number;

        var kind = this.FindControl<ComboBox>("FlightKind")!;
        kind.SelectionChanged += (_, _) =>
        {
            if (!_showingFlight && kind.SelectedItem is string chosen)
            {
                Gone(() => _flight.OfKind(chosen, _play.AtUs));
            }
        };
    }

    private void Gone(Action go)
    {
        go();
        ShowFlight();
    }

    /// <summary>Takes in whatever scene is on the screen now, tried or kept, or none.</summary>
    private void Following(ViewportOutcome? scene)
    {
        _flight.Show(scene);
        ShowFlight();
    }

    private void ShowFlight()
    {
        var ion = _flight.Selected;

        this.FindControl<Border>("FlightCard")!.IsVisible = ion is not null;
        Text("FlightName", ion?.Title ?? string.Empty);
        Text("FlightSays", ion is null ? string.Empty : string.Join(Environment.NewLine, ion.Lines()));

        this.FindControl<Button>("FindIon")!.IsEnabled = _flight.CanFind;
        this.FindControl<WrapPanel>("FlightOthers")!.IsVisible = _flight.Several;
        Text("FlightRefused", _flight.Refused ?? string.Empty);
        this.FindControl<TextBlock>("FlightRefused")!.IsVisible = _flight.Refused is not null;

        var number = this.FindControl<TextBox>("FlightNumber")!;

        // While the ions play this comes thirty times a second, and somebody may be typing.
        if (_flight.Refused is null && number.Tag as string != _flight.Number)
        {
            (number.Text, number.Tag) = (_flight.Number, _flight.Number);
        }

        var kinds = this.FindControl<ComboBox>("FlightKind")!;
        _showingFlight = true;

        if (kinds.ItemsSource is not IReadOnlyList<string> shown || !shown.SequenceEqual(_flight.Kinds))
        {
            kinds.ItemsSource = _flight.Kinds;
        }

        kinds.SelectedItem = ion?.Flight.Species;
        kinds.IsVisible = _flight.Kinds.Count > 0;
        _showingFlight = false;

        var lost = this.FindControl<Button>("FlightLost")!;
        lost.Content = _flight.LostText;
        lost.IsVisible = _flight.LostText is not null;

        // Read by the time something else is selected too, and the two cards together cover a good part of the picture.
        this.FindControl<TextBlock>("FlightHint")!.IsVisible = _electrodes.Selected is null && _places?.Selected is null;

        var behind = this.FindControl<Button>("FlightBehind")!;
        behind.Content = _flight.BehindText;
        behind.IsVisible = _flight.Behind is not null;

        _ions?.Select(ion);
    }
}
