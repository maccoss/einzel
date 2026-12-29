using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>
/// The bar under the picture that plays the ions along their paths: where it is, whether it is
/// running and how fast.
/// </summary>
/// <remarks>
/// <para>
/// <b>Where each ion is, and how the time is divided, are <see cref="FlightPlayback"/>'s.</b> This holds
/// what a person does to it. The window hands it the time that has passed and draws the instant it says.
/// </para>
/// <para>
/// <b>The rate is always said</b> (<see cref="Rate"/>), running or stopped: how much slower than the ion
/// this is cannot be seen from watching it.
/// </para>
/// </remarks>
public sealed class PlaybackControl
{
    /// <summary>The speeds there are to choose from, as multiples of the ordinary one.</summary>
    public static IReadOnlyList<double> Speeds { get; } = [0.05, 0.1, 0.25, 0.5, 1.0, 2.0, 4.0];

    // One press of a step button, as a share of the stretch the instant is in.
    private const double StepShare = 0.02;

    private double _seconds;

    /// <summary>The speeds as the bar lists them.</summary>
    public static IReadOnlyList<string> SpeedNames { get; } =
        [.. Speeds.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s:G}x"))];

    /// <summary>What there is to play, or null where the picture has no flights.</summary>
    public FlightPlayback? Flights { get; private set; }

    /// <summary>Whether the bar is open and the ions drawn.</summary>
    public bool On { get; private set; }

    /// <summary>Whether time is passing.</summary>
    public bool Running { get; private set; }

    /// <summary>How many times the ordinary speed it plays at.</summary>
    public double Speed { get; private set; } = 1.0;

    /// <summary>The instant shown, in microseconds of flight; null where no ions are drawn.</summary>
    public double? AtUs => On && Flights is { } flights ? flights.AtUs(_seconds) : null;

    /// <summary>How far through the playing it is, from zero to one: where the slider stands.</summary>
    public double Fraction => Flights is { } flights ? Math.Clamp(_seconds / flights.Seconds, 0.0, 1.0) : 0.0;

    /// <summary>The instant and what the instrument is doing at it.</summary>
    public string Clock => AtUs is { } us ? Flights!.Clock(us) : string.Empty;

    /// <summary>How fast the instants go by.</summary>
    public string Rate => AtUs is { } us ? Flights!.Rate(us, Speed) : string.Empty;

    /// <summary>How many ions are in flight at the instant, and how many have stopped or not set out.</summary>
    public string Count
    {
        get
        {
            if (AtUs is not { } us)
            {
                return string.Empty;
            }

            var flying = Flights!.Ions(us).Count;

            return flying == 1 ? "1 ion in flight" : string.Create(CultureInfo.InvariantCulture, $"{flying} ions in flight");
        }
    }

    /// <summary>What the button that starts and stops it says.</summary>
    public string PlayText => Running ? "Pause" : AtEnd ? "Play again" : "Play";

    private bool AtEnd => Flights is { } flights && _seconds >= flights.Seconds;

    /// <summary>Takes in a picture: the instant is kept where the new flights reach it.</summary>
    /// <param name="outcome">The bundle now drawn, or null for none.</param>
    /// <remarks>
    /// An edit draws the instrument again, and somebody watching the ions pass a slit wants to see the
    /// same instant of the new flight. Where there is nothing to play any more, the bar closes.
    /// </remarks>
    public void Take(ViewportOutcome? outcome)
    {
        var at = AtUs;

        Flights = outcome is null ? null : FlightPlayback.Of(outcome);

        if (Flights is not { } flights)
        {
            On = false;
            Running = false;
            _seconds = 0.0;
            return;
        }

        _seconds = at is { } us ? Math.Min(flights.SecondsAt(us), flights.Seconds) : 0.0;
    }

    /// <summary>Opens the bar and starts from the beginning, or closes it.</summary>
    /// <param name="on">Whether to play.</param>
    public void Open(bool on)
    {
        On = on && Flights is not null;
        Running = On;
        _seconds = 0.0;
    }

    /// <summary>Opens the bar and plays from an instant of the flight.</summary>
    /// <param name="us">The instant, in microseconds.</param>
    public void From(double us)
    {
        if (Flights is not { } flights)
        {
            return;
        }

        _seconds = Math.Clamp(flights.SecondsAt(us), 0.0, flights.Seconds);
        On = true;
        Running = !AtEnd;
    }

    /// <summary>Starts or stops the time; at the end, starts again from the beginning.</summary>
    public void Toggle()
    {
        if (!On)
        {
            return;
        }

        if (!Running && AtEnd)
        {
            _seconds = 0.0;
        }

        Running = !Running;
    }

    /// <summary>Lets time pass, while it is running; stops at the end.</summary>
    /// <param name="seconds">How long has passed on the clock on the wall.</param>
    /// <returns>Whether the instant shown changed.</returns>
    public bool Pass(double seconds)
    {
        if (!Running || Flights is not { } flights || !(seconds > 0.0))
        {
            return false;
        }

        _seconds = Math.Min(_seconds + (seconds * Speed), flights.Seconds);
        Running = _seconds < flights.Seconds;

        return true;
    }

    /// <summary>Goes a little forward or back, and stops there.</summary>
    /// <param name="forward">Which way.</param>
    /// <remarks>A fiftieth of the stretch the instant is in, which is a different length of flight in each phase.</remarks>
    public void Step(bool forward)
    {
        if (Flights is not { } flights || !On)
        {
            return;
        }

        Running = false;

        // Every phase is as long on the screen, so a step is the same share of whichever it goes into.
        _seconds = Math.Clamp(_seconds + ((forward ? StepShare : -StepShare) * flights.Stretches[0].PlaySeconds), 0.0, flights.Seconds);
    }

    /// <summary>Goes to a place on the slider, and goes on running if it was.</summary>
    /// <param name="fraction">From zero to one.</param>
    public void Seek(double fraction)
    {
        if (Flights is { } flights)
        {
            _seconds = Math.Clamp(fraction, 0.0, 1.0) * flights.Seconds;
        }
    }

    /// <summary>Chooses a speed.</summary>
    /// <param name="speed">One of <see cref="Speeds"/>.</param>
    public void Choose(double speed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(speed);

        Speed = speed;
    }
}
