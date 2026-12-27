using System.Collections.ObjectModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One kind of ion, by the name its results are reported by.</summary>
/// <param name="Place">Which it is, from 1.</param>
/// <param name="Name">What it is called.</param>
public sealed record IonKindRow(int Place, string Name)
{
    /// <summary>What the box is for, for a reader that cannot see where it is.</summary>
    public string Label => string.Create(CultureInfo.InvariantCulture, $"name of ion {Place}");

    /// <summary>What the button does, for the same reason.</summary>
    public string Removes => $"Remove {Name}";
}

/// <summary>The kinds of ion a model flies, above their settings: named, removed, and another added.</summary>
/// <remarks>Each change is <c>einzel ion</c>, journaled as that line and undone like any other.</remarks>
public sealed class IonKindsViewModel
{
    private readonly ShellSession _session;
    private double? _last;

    /// <summary>Shows the ions of a session's model.</summary>
    /// <param name="session">The session.</param>
    public IonKindsViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        Refresh();
    }

    /// <summary>The kinds there are where there are several. A model's only ion has no name and cannot be removed.</summary>
    public ObservableCollection<IonKindRow> Kinds { get; } = [];

    /// <summary>Why the last change was not made, or empty.</summary>
    public string Refused { get; private set; } = string.Empty;

    /// <summary>Reads the kinds again.</summary>
    public void Refresh()
    {
        IReadOnlyList<IonKind> kinds = [];

        try
        {
            kinds = IonCommand.Kinds(_session.Journal.ModelPath);
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            // The tree above says what is wrong with the document.
        }

        _last = kinds.Count > 0 ? kinds[^1].MassToChargeDa : null;

        IReadOnlyList<IonKindRow> rows = kinds.Count > 1 ? [.. kinds.Select(k => new IonKindRow(k.Place, k.Name))] : [];

        // Left alone where nothing changed, so a box being typed in is not replaced under the cursor.
        if (!rows.SequenceEqual(Kinds))
        {
            Kinds.Clear();

            foreach (var row in rows)
            {
                Kinds.Add(row);
            }
        }
    }

    /// <summary>Adds a kind a fifth heavier than the last, near enough to compare and far enough to see. Its m/z is then a setting.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool Add()
    {
        var mz = double.Parse(((_last ?? 500.0) * 1.2).ToString("G4", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        return Do(
            path => IonCommand.Add(path, mz),
            path => string.Create(CultureInfo.InvariantCulture, $"einzel ion add {path} --mz {mz:R}"));
    }

    /// <summary>Gives a kind the name typed.</summary>
    /// <param name="row">The kind.</param>
    /// <param name="typed">What was typed.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Rename(IonKindRow row, string? typed)
    {
        ArgumentNullException.ThrowIfNull(row);

        var name = (typed ?? string.Empty).Trim();

        return Kinds.Contains(row) && name != row.Name && Do(
            path => IonCommand.Rename(path, Which(row), name),
            path => $"einzel ion rename {path} --ion {ShellSession.Quoted(Which(row))} --name {ShellSession.Quoted(name)}");
    }

    /// <summary>Removes a kind.</summary>
    /// <param name="row">The kind.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Remove(IonKindRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Kinds.Contains(row) && Do(
            path => IonCommand.Remove(path, Which(row)),
            path => $"einzel ion remove {path} --ion {ShellSession.Quoted(Which(row))}");
    }

    // By its name, which is what the journal is read by, or by its number where the name would not do.
    private string Which(IonKindRow row) => Kinds.Count(k => k.Name == row.Name) == 1 && !row.Name.Contains('"', StringComparison.Ordinal)
        ? row.Name
        : row.Place.ToString(CultureInfo.InvariantCulture);

    private bool Do(Func<string, (string Text, IonEditOutcome Outcome)> change, Func<string, string> command)
    {
        Refused = string.Empty;

        try
        {
            var (text, outcome) = change(_session.Journal.ModelPath);

            if (!outcome.Applied)
            {
                Refused = $"Not done, because then {outcome.Errors[0].Constraint}.";
                return false;
            }

            var line = command(ShellSession.Quoted(_session.Journal.ModelPath));

            // A name with a quote in it has no spelling on a command line here.
            _ = outcome.Name.Contains('"', StringComparison.Ordinal)
                ? _session.Edit(outcome.Changed[^1], text)
                : _session.Edit(outcome.Changed[^1], text, line);
            Refresh();

            return true;
        }
        catch (Exception refused) when (ElectrodeEditor.Unreadable(refused))
        {
            Refused = $"Not done: {ElectrodeEditor.Why(refused)}" + ((refused as EinzelException)?.Error.Suggestion is { } how ? $" - {how}." : ".");
            return false;
        }
    }
}
