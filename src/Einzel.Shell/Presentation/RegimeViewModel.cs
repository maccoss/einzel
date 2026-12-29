using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One point on the path, as a row.</summary>
public sealed class RegimeRow
{
    /// <summary>Creates a row from a sampled point.</summary>
    /// <param name="sample">The point.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sample"/> is null.</exception>
    public RegimeRow(RegimeSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        Time = Fixed(sample.TimeUs, 2);
        Position = Fixed(sample.PositionMm[0], 2);
        Speed = Fixed(sample.SpeedMs, 1);
        Pressure = General(sample.PressureMbar);
        MeanFreePath = General(sample.MeanFreePathMm);
        GasPath = General(sample.GasMeanFreePathMm);
        Knudsen = General(sample.Knudsen);
        PerCycle = sample.CollisionsPerRfCycle is { } cycle ? General(cycle) : "-";
        ReducedField = General(sample.ReducedFieldTd);
        Violations = string.Join(", ", sample.Violations);

        // The highlight §16 asks for. A violated point is not a worse point, it is a point
        // where the description being used does not apply - so it is marked rather than
        // ranked.
        Violated = sample.Violations.Count > 0;
    }

    /// <summary>When, in microseconds.</summary>
    public string Time { get; }

    /// <summary>Where along the axis, in millimeters.</summary>
    public string Position { get; }

    /// <summary>How fast, in meters per second.</summary>
    public string Speed { get; }

    /// <summary>Local pressure, in millibar.</summary>
    public string Pressure { get; }

    /// <summary>How far the ion goes there between collisions, in millimeters.</summary>
    public string MeanFreePath { get; }

    /// <summary>How far a molecule of the gas goes there before it meets another, in millimeters.</summary>
    public string GasPath { get; }

    /// <summary>The gas's own free path over the width the profile gives.</summary>
    public string Knudsen { get; }

    /// <summary>Collisions per drive cycle, or a dash where undriven.</summary>
    public string PerCycle { get; }

    /// <summary>The local field over the local density, in townsend.</summary>
    public string ReducedField { get; }

    /// <summary>Which REG-2 warnings this point earns.</summary>
    public string Violations { get; }

    /// <summary>Whether the selected description fails here.</summary>
    public bool Violated { get; }

    private static string Fixed(double value, int places) =>
        value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string General(double value) =>
        double.IsFinite(value) ? value.ToString("G4", CultureInfo.InvariantCulture) : "inf";
}

/// <summary>A stretch of path over which one thing is wrong, as a row.</summary>
public sealed class ExcursionRow
{
    /// <summary>Creates a row from an excursion.</summary>
    /// <param name="excursion">The stretch.</param>
    /// <exception cref="ArgumentNullException"><paramref name="excursion"/> is null.</exception>
    public ExcursionRow(RegimeExcursion excursion)
    {
        ArgumentNullException.ThrowIfNull(excursion);

        Code = excursion.Code;
        Says = Words.Advice(WarningWords.Of(excursion.Code)?.Text ?? excursion.Message);
        Severity = excursion.Severity;
        Message = excursion.Message;

        Where = string.Create(
            CultureInfo.InvariantCulture,
            $"{excursion.FromMm:F1} to {excursion.ToMm:F1} mm "
            + $"({excursion.FromUs:F1} to {excursion.ToUs:F1} us)");
    }

    /// <summary>What it means and what to do, in words.</summary>
    public string Says { get; }

    /// <summary>Which REG-2 warning.</summary>
    public string Code { get; }

    /// <summary>How bad, as GRD-3 grades it.</summary>
    public string Severity { get; }

    /// <summary>Between where and where.</summary>
    public string Where { get; }

    /// <summary>What it says.</summary>
    public string Message { get; }
}

/// <summary>
/// The governing dimensionless numbers along a path, violations highlighted (§16).
/// </summary>
/// <remarks>
/// <para>
/// <b>The excursions are the point, not the table.</b> A run already reports these numbers
/// and does it at the worst place anywhere in the gas, which is the right answer for a
/// warning and tells nobody what to change. What this view adds is <em>where</em>: a
/// funnel whose entrance is at 10 mbar and whose exit is at 0.1 mbar is in two different
/// regimes, and a single verdict describes neither.
/// </para>
/// <para>
/// It computes nothing. Where a regime boundary lies is spec figure 4's, and a window
/// deciding it for itself would be a second copy of that figure to keep in step (UI-1).
/// </para>
/// </remarks>
public sealed class RegimeViewModel : INotifyPropertyChanged
{
    private readonly ShellSession _session;
    private string _status = "Check says whether the way this model is calculated holds at its gas pressure, all along the flight.";
    private bool _stopped;

    // What the rows on show are, in the words used when they were filled in, or null while
    // there are none - so a stopped walk can say what is still being shown.
    private string? _shown;

    /// <summary>Opens the inspector over a session.</summary>
    /// <param name="session">The session, which owns the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public RegimeViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The path, in flight order.</summary>
    public ObservableCollection<RegimeRow> Samples { get; } = [];

    /// <summary>Where the selected description does not hold.</summary>
    public ObservableCollection<ExcursionRow> Excursions { get; } = [];

    /// <summary>What applies to the profile as a whole (GRD-2).</summary>
    public ObservableCollection<WarningNote> Warnings { get; } = [];

    /// <summary>
    /// Whether the last walk was stopped before it had a profile, so the rows are whatever
    /// they were before it.
    /// </summary>
    public bool Stopped
    {
        get => _stopped;
        private set
        {
            _stopped = value;
            Changed(nameof(Stopped));
        }
    }

    /// <summary>What the inspector is showing.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            Changed(nameof(Status));
        }
    }

    /// <summary>Walks the path in the background and reads the regime when it is done.</summary>
    /// <param name="doing">
    /// Told what the walk is doing as it does it, or null. Called on a background thread, so a
    /// window showing it marshals.
    /// </param>
    /// <param name="stopping">
    /// Canceled to stop the walk - by the window's Stop, through the gate that admitted it.
    /// </param>
    /// <returns>Whether there was a path to walk.</returns>
    /// <remarks>
    /// <para>
    /// The lists are filled on the caller's thread once the walk returns, so a window awaiting
    /// this on its UI thread never has a collection changed under it from another.
    /// </para>
    /// <para>
    /// <b>A stopped walk changes nothing that is shown.</b> There is no such thing as part of
    /// a profile - a path that ends where the walk was stopped would be reported as though it
    /// were the flight - so the rows stay what they were and <see cref="Status"/> says so.
    /// </para>
    /// </remarks>
    public async Task<bool> RefreshAsync(
        Action<string>? doing = null, CancellationToken stopping = default)
    {
        // Of this walk, from the moment it starts, and nowhere else: a walk that shows a
        // profile, one that is refused and one that fails in a way nothing here catches have
        // all, equally, not been stopped - and the last of those passes through no other code
        // of this class, so resetting it where a profile is shown would leave that walk
        // wearing the previous one's stop.
        Stopped = false;

        try
        {
            return Show(await _session.RegimeAsync(doing, stopping).ConfigureAwait(true));
        }
        catch (EinzelException refusal)
        {
            return Refused(refusal);
        }
        catch (OperationCanceledException)
        {
            Stopped = true;

            Status = "stopped - the path was not walked to its end" + (_shown is { } before
                ? "; still showing the earlier profile (" + before + ")"
                : "; no profile is shown");

            return false;
        }
    }

    private bool Refused(EinzelException refusal)
    {
        Samples.Clear();
        Excursions.Clear();
        Warnings.Clear();
        _shown = null;

        Status = Words.Refusal(refusal);

        return false;
    }

    private bool Show(RegimeProfile profile)
    {
        Samples.Clear();

        foreach (var sample in profile.Samples)
        {
            Samples.Add(new RegimeRow(sample));
        }

        Excursions.Clear();

        foreach (var excursion in profile.Excursions)
        {
            Excursions.Add(new ExcursionRow(excursion));
        }

        Warnings.Clear();

        foreach (var note in WarningNote.Of(profile.Warnings))
        {
            Warnings.Add(note);
        }

        Status = Describe(profile);

        // A stopped check says what is still on show, and an empty profile is nothing on show.
        _shown = profile.Samples.Count > 0 ? Status : null;

        return profile.Samples.Count > 0;
    }

    /// <summary>What the profile says, in a phrase.</summary>
    /// <param name="profile">The profile.</param>
    /// <returns>One or two sentences.</returns>
    /// <remarks>
    /// An empty profile is a statement rather than an absence, and which statement matters:
    /// a vacuum has no regime numbers, and a diffusive model has no path to report them
    /// along. Both are on the record as warnings, which are shown under this.
    /// </remarks>
    public static string Describe(RegimeProfile profile)
    {
        if (profile.Samples.Count == 0)
        {
            return "No point was looked at.";
        }

        var points = profile.Samples.Count;
        var violated = profile.Samples.Count(s => s.Violations.Count > 0);

        // A stretch is of the path. One that is doubtful for three reasons is three excursions.
        var stretches = profile.Samples.Where((s, i) => s.Violations.Count > 0 && (i == 0 || profile.Samples[i - 1].Violations.Count == 0)).Count();
        var reasons = profile.Excursions.Select(e => e.Code).Distinct(StringComparer.Ordinal).Count();

        var verdict = violated == 0
            ? $"The way this model is calculated holds in its gas all along the flight, at each of the {points} points looked at."
            : (violated == points
                ? $"The way this model is calculated is doubtful all along the flight, at each of the {points} points looked at"
                : $"The way this model is calculated is doubtful at {violated} of the {points} points looked at along the flight, in {(stretches == 1 ? "one stretch" : $"{stretches} stretches")}")
                + (reasons > 1 ? $", for {reasons} reasons." : ".");

        return verdict + $" The Knudsen number is the gas's own free path over the {Length(profile.ApertureMm)} mm it has between the metal.";
    }

    /// <summary>A length in millimeters, without exponent notation for ordinary sizes.</summary>
    /// <remarks>
    /// "1E+03 mm" is a correct rendering of a meter and an unreadable one. G-format reaches
    /// for an exponent at four significant figures, which is exactly the range instrument
    /// dimensions live in.
    /// </remarks>
    private static string Length(double millimeters) =>
        millimeters.ToString(
            Math.Abs(millimeters) is >= 0.01 and < 100_000.0 ? "0.###" : "G3",
            CultureInfo.InvariantCulture);

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
