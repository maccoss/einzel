using Avalonia.Controls;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The card of the ion whose path was clicked: layout and input, and no decision.</summary>
public sealed partial class MainWindow
{
    private readonly FlightSelection _flight = new();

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

        // Read by the time something else is selected too, and the two cards together cover a good part of the picture.
        this.FindControl<TextBlock>("FlightHint")!.IsVisible = _electrodes.Selected is null && _places?.Selected is null;

        var behind = this.FindControl<Button>("FlightBehind")!;
        behind.Content = _flight.BehindText;
        behind.IsVisible = _flight.Behind is not null;

        _ions?.Select(ion);
    }
}
