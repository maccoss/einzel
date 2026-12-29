using System.ComponentModel;
using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Results;

namespace Einzel.Shell.Presentation;

/// <summary>A warning as the window shows it: what it means, what to do, and the engine's own words behind a button.</summary>
/// <remarks>
/// Every warning is still listed. What changed is what is read first: whether the result can be
/// used and what to change, and not the code to look that up by. The message has the numbers and
/// the code is what the documentation is indexed by, so both are one press away.
/// </remarks>
public sealed partial class WarningNote : INotifyPropertyChanged
{
    private bool _open;

    /// <summary>Makes a note of a warning.</summary>
    /// <param name="warning">The warning.</param>
    public WarningNote(ValidityWarning warning)
    {
        ArgumentNullException.ThrowIfNull(warning);

        var words = WarningWords.Of(warning);

        Severity = warning.Severity;
        Says = words.Says;
        Do = Words.Advice(words.Do ?? string.Empty);
        Settings = [.. Quoted().Matches(words.Do ?? string.Empty).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];
        Detail = $"{warning.Message} ({warning.Code})";
    }

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Quoted();

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>How bad it is.</summary>
    public WarningSeverity Severity { get; }

    /// <summary>What it means, as a sentence.</summary>
    public string Says { get; }

    /// <summary>What to do about it, or nothing.</summary>
    public string Do { get; }

    /// <summary>The settings it says to change, as the list of settings calls them, each with a button that goes to it.</summary>
    public IReadOnlyList<string> Settings { get; }

    /// <summary>The engine's own words, with the numbers, and the code.</summary>
    public string Detail { get; private init; }

    /// <summary>Whether the result cannot be relied on as it stands.</summary>
    public bool Wrong => Severity == WarningSeverity.ValidityViolation;

    /// <summary>Whether it says how something was done, and not that anything is amiss.</summary>
    public bool ForTheRecord => Severity is WarningSeverity.Provenance or WarningSeverity.Advisory;

    /// <summary>Whether the detail is on show.</summary>
    public bool Open
    {
        get => _open;
        set
        {
            _open = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Open)));
        }
    }

    /// <summary>Notes of a list of warnings: what is wrong first, and what is only for the record last.</summary>
    /// <param name="warnings">What the command layer reported.</param>
    /// <returns>
    /// One note for each thing said, those of one kind in the order they came. Two warnings that come to the same words and the same
    /// advice are one note, with what the engine said of each in its detail: read down the list, the second was a repeat.
    /// </returns>
    public static IEnumerable<WarningNote> Of(IEnumerable<ValidityWarning> warnings) =>
        warnings.GroupBy(w => new WarningNote(w) is var n ? (n.Severity, n.Says, n.Do) : default)
            .Select(same => new WarningNote(same.First())
            {
                Detail = string.Join(Environment.NewLine + Environment.NewLine, same.Select(w => new WarningNote(w).Detail).Distinct(StringComparer.Ordinal)),
            })
            .OrderBy(n => n.Wrong ? 0 : n.ForTheRecord ? 2 : 1);

    /// <summary>What is wrong with a result, for the end of a status line: the first thing, and how many more there are.</summary>
    /// <param name="warnings">What the command layer reported.</param>
    /// <returns>The words, or nothing where the result can be relied on.</returns>
    /// <remarks>
    /// Only what GRD-3 makes unsuppressible for being outside the validity of the model: a status
    /// line that carried every note would teach the reader to skim the one kind that must be read.
    /// </remarks>
    public static string Worst(IEnumerable<ValidityWarning> warnings)
    {
        var wrong = Of(warnings).Where(n => n.Wrong).DistinctBy(n => n.Says).ToList();

        return wrong.Count switch
        {
            0 => string.Empty,
            1 => $"{wrong[0].Says} {wrong[0].Do}".TrimEnd(),
            _ => $"{wrong[0].Says} {wrong[0].Do}".TrimEnd() + $" There {(wrong.Count == 2 ? "is 1 more warning" : $"are {wrong.Count - 1} more warnings")}.",
        };
    }

    /// <summary>The engine's own words for every warning, for a tip.</summary>
    /// <param name="warnings">What the command layer reported.</param>
    /// <returns>A paragraph for each, or null where there is none.</returns>
    public static string? InFull(IEnumerable<ValidityWarning> warnings)
    {
        var all = string.Join(Environment.NewLine + Environment.NewLine, Of(warnings).Select(n => n.Detail));

        return all.Length > 0 ? all : null;
    }
}
