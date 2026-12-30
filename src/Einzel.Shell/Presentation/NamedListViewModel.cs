using System.Collections.ObjectModel;
using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>One of a model's list of things that each have a name, by the name its results are reported by.</summary>
/// <param name="Noun">What one is called: an ion, or a plane.</param>
/// <param name="Place">Which it is, from 1.</param>
/// <param name="Name">What it is called.</param>
public sealed record NamedRow(string Noun, int Place, string Name)
{
    /// <summary>What the box is for, for a reader that cannot see where it is.</summary>
    public string Label => string.Create(CultureInfo.InvariantCulture, $"name of {Noun} {Place}");

    /// <summary>What else tells which it is, or empty.</summary>
    public string Note { get; init; } = string.Empty;

    /// <summary>What the button does, for the same reason.</summary>
    public string Removes => $"Remove {Name}";
}

/// <summary>A model's list of things that each have a name, above their settings: named, removed, and another added.</summary>
/// <remarks>
/// Each change is a command, journaled as that line and undone like any other. The command is the noun
/// (<c>einzel ion</c>, <c>einzel plane</c>), and the flag that says which is the noun too.
/// </remarks>
public abstract class NamedListViewModel
{
    private readonly ShellSession _session;
    private readonly string _noun;

    /// <summary>Shows a list of a session's model.</summary>
    /// <param name="session">The session.</param>
    /// <param name="noun">What one is called, which is its command.</param>
    protected NamedListViewModel(ShellSession session, string noun)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        _noun = noun;
        Refresh();
    }

    /// <summary>What is shown.</summary>
    public ObservableCollection<NamedRow> Rows { get; } = [];

    /// <summary>Why the last change was not made, or empty.</summary>
    public string Refused { get; private set; } = string.Empty;

    /// <summary>Reads the list again.</summary>
    public void Refresh()
    {
        IReadOnlyList<string> names = [], notes = [];

        try
        {
            names = Read(_session.Journal.ModelPath);
            notes = Notes(_session.Journal.ModelPath);
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            // The tree above says what is wrong with the document.
        }

        var rows = names.Select((name, i) => new NamedRow(_noun, i + 1, name) { Note = notes.ElementAtOrDefault(i) ?? string.Empty }).ToList();

        // Left alone where nothing changed, so a box being typed in is not replaced under the cursor.
        if (!rows.SequenceEqual(Rows))
        {
            Rows.Clear();

            foreach (var row in rows)
            {
                Rows.Add(row);
            }
        }
    }

    /// <summary>Adds one, whose place and the rest are then settings.</summary>
    /// <returns>Whether the model changed.</returns>
    public abstract bool Add();

    /// <summary>Gives one the name typed.</summary>
    /// <param name="row">Which.</param>
    /// <param name="typed">What was typed.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Rename(NamedRow row, string? typed)
    {
        ArgumentNullException.ThrowIfNull(row);

        var name = (typed ?? string.Empty).Trim();

        return Rows.Contains(row) && typed != row.Name && name != row.Name && Do(
            path => Renamed(path, Which(row), name),
            path => $"einzel {_noun} rename {path} --{_noun}{ShellSession.Given(Which(row))} --name{ShellSession.Given(name)}");
    }

    /// <summary>Removes one.</summary>
    /// <param name="row">Which.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Remove(NamedRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Rows.Contains(row) && Do(
            path => Removed(path, Which(row)),
            path => $"einzel {_noun} remove {path} --{_noun}{ShellSession.Given(Which(row))}");
    }

    /// <summary>The names to show, in order.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>The names.</returns>
    protected abstract IReadOnlyList<string> Read(string modelPath);

    /// <summary>What else tells which each is, in the same order, where a name is not enough.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>The notes, or none.</returns>
    protected virtual IReadOnlyList<string> Notes(string modelPath) => [];

    /// <summary>What the rename command makes of the model.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="which">Which, as a command line has it.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The document as it would be, and what changed.</returns>
    /// <exception cref="NotSupportedException">These go by their number, and have no box to type a name in.</exception>
    protected virtual (string Text, NamedEditOutcome Outcome) Renamed(string modelPath, string which, string name) => throw new NotSupportedException();

    /// <summary>What the remove command makes of the model.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="which">Which, as a command line has it.</param>
    /// <returns>The document as it would be, and what changed.</returns>
    protected abstract (string Text, NamedEditOutcome Outcome) Removed(string modelPath, string which);

    /// <summary>Makes a change with the command's own code, and journals it as that command's line.</summary>
    /// <param name="change">Makes it, given the model's path.</param>
    /// <param name="command">The line that makes the same change.</param>
    /// <returns>Whether the model changed.</returns>
    protected bool Do(Func<string, (string Text, NamedEditOutcome Outcome)> change, Func<string, string> command)
    {
        var name = string.Empty;

        Refused = CommandEdit.Make(
            _session,
            path =>
            {
                var (text, outcome) = change(path);
                name = outcome.Name;

                return new(text, outcome is { Applied: true, Changed: [.., var last] } ? last : string.Empty, outcome.Applied, outcome.Errors);
            },
            path => name.Contains('"', StringComparison.Ordinal) ? null : command(path));

        if (Refused.Length == 0)
        {
            Refresh();
        }

        return Refused.Length == 0;
    }

    // By its name, which is what the journal is read by, or by its number where the name would not do.
    private string Which(NamedRow row) => Rows.Count(r => r.Name == row.Name) == 1 && !row.Name.Contains('"', StringComparison.Ordinal) && !row.Name.StartsWith('#')
        ? row.Name
        : string.Create(CultureInfo.InvariantCulture, $"#{row.Place}");
}

/// <summary>The kinds of ion a model flies, where there are several. A model's only ion has no name and cannot be removed.</summary>
/// <param name="session">The session.</param>
public sealed class IonKindsViewModel(ShellSession session) : NamedListViewModel(session, "ion")
{
    private double? _last;

    /// <summary>Adds a kind a fifth heavier than the last, near enough to compare and far enough to see. Its m/z is then a setting.</summary>
    /// <returns>Whether the model changed.</returns>
    public override bool Add()
    {
        var mz = double.Parse(((_last ?? 500.0) * 1.2).ToString("G4", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        return Do(
            path => IonCommand.Add(path, mz),
            path => string.Create(CultureInfo.InvariantCulture, $"einzel ion add {path} --mz {mz:R}"));
    }

    /// <inheritdoc/>
    protected override IReadOnlyList<string> Read(string modelPath)
    {
        _last = null;

        var kinds = IonCommand.Kinds(modelPath);

        _last = kinds.Count > 0 ? kinds[^1].MassToChargeDa : null;

        return kinds.Count > 1 ? [.. kinds.Select(k => k.Name)] : [];
    }

    /// <inheritdoc/>
    protected override (string Text, NamedEditOutcome Outcome) Renamed(string modelPath, string which, string name) =>
        IonCommand.Rename(modelPath, which, name);

    /// <inheritdoc/>
    protected override (string Text, NamedEditOutcome Outcome) Removed(string modelPath, string which) =>
        IonCommand.Remove(modelPath, which);
}

/// <summary>The planes a model records its ions at.</summary>
/// <param name="session">The session.</param>
public sealed class PlanesViewModel(ShellSession session) : NamedListViewModel(session, "plane")
{
    /// <summary>Adds a plane half way to the detector, from the source or from the last one. Where it is and the way through it are then settings.</summary>
    /// <returns>Whether the model changed.</returns>
    public override bool Add() => Do(path => PlaneCommand.Add(path), path => $"einzel plane add {path}");

    /// <inheritdoc/>
    protected override IReadOnlyList<string> Read(string modelPath) => PlaneCommand.Names(modelPath);

    /// <inheritdoc/>
    protected override (string Text, NamedEditOutcome Outcome) Renamed(string modelPath, string which, string name) =>
        PlaneCommand.Rename(modelPath, which, name);

    /// <inheritdoc/>
    protected override (string Text, NamedEditOutcome Outcome) Removed(string modelPath, string which) =>
        PlaneCommand.Remove(modelPath, which);
}

/// <summary>The magnets of a model.</summary>
/// <param name="session">The session.</param>
public sealed class MagnetsViewModel(ShellSession session) : NamedListViewModel(session, "magnet")
{
    /// <summary>Adds a magnet half way to the detector that turns the model's ion by about 30 degrees. How strong it is and where its sides are are then settings.</summary>
    /// <returns>Whether the model changed.</returns>
    public override bool Add() => Do(path => MagnetCommand.Add(path), path => $"einzel magnet add {path}");

    /// <inheritdoc/>
    protected override IReadOnlyList<string> Read(string modelPath) => MagnetCommand.Names(modelPath);

    /// <inheritdoc/>
    protected override IReadOnlyList<string> Notes(string modelPath) =>
        [.. MagnetCommand.Fields(modelPath).Select(f => string.Create(CultureInfo.InvariantCulture, $"field {f} in the settings below"))];

    /// <inheritdoc/>
    protected override (string Text, NamedEditOutcome Outcome) Removed(string modelPath, string which) => MagnetCommand.Remove(modelPath, which);
}
