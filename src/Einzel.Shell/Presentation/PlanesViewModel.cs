using System.Collections.ObjectModel;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>One plane ions are recorded at, by the name its crossings are reported by.</summary>
/// <param name="Place">Which it is, from 1.</param>
/// <param name="Name">What it is called.</param>
public sealed record PlaneRow(int Place, string Name)
{
    /// <summary>What the box is for, for a reader that cannot see where it is.</summary>
    public string Label => $"name of plane {Place}";

    /// <summary>What the button does, for the same reason.</summary>
    public string Removes => $"Remove {Name}";
}

/// <summary>The planes a model records its ions at, above the flight's settings: named, removed, and another added.</summary>
/// <remarks>Each change is <c>einzel plane</c>, journaled as that line and undone like any other.</remarks>
public sealed class PlanesViewModel
{
    private readonly ShellSession _session;

    /// <summary>Shows the planes of a session's model.</summary>
    /// <param name="session">The session.</param>
    public PlanesViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        Refresh();
    }

    /// <summary>The planes there are.</summary>
    public ObservableCollection<PlaneRow> Planes { get; } = [];

    /// <summary>Why the last change was not made, or empty.</summary>
    public string Refused { get; private set; } = string.Empty;

    /// <summary>Reads the planes again.</summary>
    public void Refresh()
    {
        IReadOnlyList<PlaneRow> rows = [];

        try
        {
            rows = [.. PlaneCommand.Names(_session.Journal.ModelPath).Select((name, i) => new PlaneRow(i + 1, name))];
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            // The tree above says what is wrong with the document.
        }

        // Left alone where nothing changed, so a box being typed in is not replaced under the cursor.
        if (!rows.SequenceEqual(Planes))
        {
            Planes.Clear();

            foreach (var row in rows)
            {
                Planes.Add(row);
            }
        }
    }

    /// <summary>Adds a plane half way to the detector, from the source or from the last one. Where it is and the way through it are then settings.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool Add() => Do(path => PlaneCommand.Add(path), path => $"einzel plane add {path}");

    /// <summary>Gives a plane the name typed.</summary>
    /// <param name="row">The plane.</param>
    /// <param name="typed">What was typed.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Rename(PlaneRow row, string? typed)
    {
        ArgumentNullException.ThrowIfNull(row);

        var name = (typed ?? string.Empty).Trim();

        return Planes.Contains(row) && typed != row.Name && name != row.Name && Do(
            path => PlaneCommand.Rename(path, Which(row), name),
            path => $"einzel plane rename {path} --plane {ShellSession.Quoted(Which(row))} --name {ShellSession.Quoted(name)}");
    }

    /// <summary>Removes a plane.</summary>
    /// <param name="row">The plane.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Remove(PlaneRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Planes.Contains(row) && Do(
            path => PlaneCommand.Remove(path, Which(row)),
            path => $"einzel plane remove {path} --plane {ShellSession.Quoted(Which(row))}");
    }

    // By its name, which is what the journal is read by, or by its number where the name would not do.
    private string Which(PlaneRow row) => Planes.Count(p => p.Name == row.Name) == 1 && !row.Name.Contains('"', StringComparison.Ordinal) && !row.Name.StartsWith('#')
        ? row.Name
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"#{row.Place}");

    private bool Do(Func<string, (string Text, PlaneEditOutcome Outcome)> change, Func<string, string> command)
    {
        var name = string.Empty;

        Refused = CommandEdit.Make(
            _session,
            path =>
            {
                var (text, outcome) = change(path);
                name = outcome.Name;

                return new(text, outcome.Applied ? outcome.Changed[^1] : string.Empty, outcome.Applied, outcome.Errors);
            },
            path => name.Contains('"', StringComparison.Ordinal) ? null : command(path));

        if (Refused.Length == 0)
        {
            Refresh();
        }

        return Refused.Length == 0;
    }
}
