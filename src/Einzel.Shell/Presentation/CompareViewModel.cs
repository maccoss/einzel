using System.Collections.ObjectModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One of the two ways a model was worked out, as a row.</summary>
/// <param name="How">Which way.</param>
/// <param name="Took">How long the ions took to arrive.</param>
/// <param name="Arrived">How many of them did.</param>
public sealed record CompareRow(string How, string Took, string Arrived);

/// <summary>The model as single ions beside the model as a density, on the Gas check tab.</summary>
/// <remarks>What agreement amounts to is the command layer's sentence; this lays it out (UI-1).</remarks>
public sealed class CompareViewModel
{
    /// <summary>What the ions box holds to begin with, which is the command's own number.</summary>
    public const string StartingIons = "60";

    /// <summary>The two, or none.</summary>
    public ObservableCollection<CompareRow> Rows { get; } = [];

    /// <summary>What has to be known before the two are believed (GRD-2).</summary>
    public ObservableCollection<WarningNote> Warnings { get; } = [];

    /// <summary>What was found, or why nothing was.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Whether the last comparison was stopped, so the rows are what they were before it.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Whether the model has been edited since the comparison shown was begun.</summary>
    public bool IsDated => Rows.Count > 0 && _comparedAt != _edits;

    // How many edits there have been, and how many when the comparison shown was begun.
    private int _edits;
    private int _comparedAt;

    /// <summary>Hears that the model was edited, which dates the comparison shown and one under way.</summary>
    public void Edited() => _edits++;

    /// <summary>Reads the ions box.</summary>
    /// <param name="typed">What it holds.</param>
    /// <param name="wanted">What is wrong with it, or null. Not <see cref="Status"/>, which is of the comparison shown.</param>
    /// <returns>The number, or null.</returns>
    public static int? Ions(string? typed, out string? wanted)
    {
        wanted = null;

        if (int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var ions) && ions is >= 2 and <= 1_000_000)
        {
            return ions;
        }

        wanted = $"The number of ions is a whole number from 2 to 1000000, and '{typed}' is not one.";

        return null;
    }

    /// <summary>Waits for a comparison and shows it.</summary>
    /// <param name="comparing">The comparison under way.</param>
    /// <returns>Whether there is a new one to show.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="comparing"/> is null.</exception>
    public async Task<bool> ShowAsync(Task<ComparisonOutcome> comparing)
    {
        ArgumentNullException.ThrowIfNull(comparing);

        Stopped = false;
        var begun = _edits;

        try
        {
            Show(await comparing.ConfigureAwait(true));
            _comparedAt = begun;

            return true;
        }
        catch (EinzelException refusal)
        {
            Forget();
            Status = refusal.Error.Constraint + (refusal.Error.Suggestion is { } how ? $" - {how}" : string.Empty);
        }
        catch (OperationCanceledException)
        {
            Stopped = true;
            Status = "Stopped before both ways were done" + (Rows.Count > 0 ? "; the earlier comparison is still shown." : ".");
        }

        return false;
    }

    /// <summary>Forgets a comparison, for another model.</summary>
    public void Forget()
    {
        Rows.Clear();
        Warnings.Clear();
        Status = string.Empty;
        Stopped = false;
    }

    private void Show(ComparisonOutcome outcome)
    {
        Rows.Clear();
        Warnings.Clear();

        static string Time(double? us, double? give) => us is not { } t ? "no time"
            : ModeComparison.Rounded(t, 5) + (give is { } g ? $" \u00b1 {ModeComparison.Rounded(g, 2)}" : string.Empty) + " us";

        static string Share(double of) => string.Create(CultureInfo.InvariantCulture, $"{of * 100.0:F0}% arrived");

        Rows.Add(new CompareRow(
            $"{outcome.Ions} single ions", Time(outcome.TrajectoryTransitUs, outcome.TrajectoryStandardErrorUs), Share(outcome.TrajectoryTransmission)));
        Rows.Add(new CompareRow("a spreading density", Time(outcome.DiffusionTransitUs, null), Share(outcome.DiffusionTransmission)));

        foreach (var note in WarningNote.Of(outcome.Said()))
        {
            Warnings.Add(note);
        }

        Status = ModeComparison.Say(outcome);
    }
}
