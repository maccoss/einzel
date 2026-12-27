using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>What about the gas may be read from a file, and the file it is read from.</summary>
/// <param name="Field">Which it is.</param>
/// <param name="File">The file, as the model names it, or empty where the gas is the same everywhere.</param>
/// <param name="Array">Which of the file's arrays, or empty.</param>
/// <param name="Unit">What a pressure's numbers are in, or empty.</param>
/// <param name="Moves">Whether the model gives the gas one velocity everywhere.</param>
public sealed record GasFileRow(GasField Field, string File, string Array, string Unit, bool Moves = false)
{
    /// <summary>What it is called.</summary>
    public string Label => Field == GasField.Pressure ? "pressure from place to place" : "flow of the gas";

    /// <summary>Whether it is read from a file.</summary>
    public bool Given => File.Length > 0;

    /// <summary>What it is, in words.</summary>
    public string Says => !Given
        ? Field == GasField.Pressure || Moves ? "the same everywhere" : "still"
        : File + (Array.Length > 0 ? $", {Array}" : string.Empty) + (Unit.Length > 0 ? $" in {Unit}" : string.Empty);

    /// <summary>What the first button does, for a reader that cannot see where it is.</summary>
    public string Chooses => $"Read the {Label} from a file";

    /// <summary>What the second does.</summary>
    public string Removes => $"Stop reading the {Label} from a file";
}

/// <summary>What has to be said about a file before it can be read.</summary>
/// <param name="Field">What it is to be.</param>
/// <param name="File">The file.</param>
/// <param name="Arrays">The arrays it could be.</param>
public sealed record GasFileQuestion(GasField Field, string File, IReadOnlyList<string> Arrays)
{
    /// <summary>Whether there is a choice of array.</summary>
    public bool AsksArray => Arrays.Count > 1;

    /// <summary>Whether the numbers need a unit.</summary>
    public bool AsksUnit => Field == GasField.Pressure;

    /// <summary>The question about the array.</summary>
    public string ArrayAsked => $"Which part of {Path.GetFileName(File)} is the {(AsksUnit ? "pressure" : "velocity")}?";
}

/// <summary>The flow and the pressure of the gas, read from files, over the gas's settings.</summary>
/// <remarks>
/// Each change is <c>einzel gas</c>, journaled as that line. A pressure's unit is asked for and nothing is chosen
/// beforehand, since a wrong one gives a gas a hundred times too thin that looks like any other. A file outside the
/// project is copied to beside the model, which is said.
/// </remarks>
public sealed class GasFilesViewModel
{
    /// <summary>What a pressure may be in.</summary>
    public static IReadOnlyList<string> Units { get; } = ["mbar", "Pa", "Torr"];

    private readonly ShellSession _session;

    /// <summary>Shows what a session's model reads.</summary>
    /// <param name="session">The session.</param>
    public GasFilesViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        Refresh();
    }

    /// <summary>The flow and the pressure, or nothing where the model has no gas.</summary>
    public ObservableCollection<GasFileRow> Rows { get; } = [];

    /// <summary>What has to be said about the file last chosen, or null.</summary>
    public GasFileQuestion? Asked { get; private set; }

    /// <summary>Why the last change was not made, or what it did.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Whether the status says that a change was not made.</summary>
    public bool Refused { get; private set; }

    /// <summary>Reads again what the model names.</summary>
    public void Refresh()
    {
        IReadOnlyList<GasFileRow> rows = [];

        try
        {
            var model = _session.Journal.ModelPath;

            if (GasFieldCommand.HasGas(model))
            {
                var moves = GasFieldCommand.Moves(model);

                rows = [.. new[] { GasField.Flow, GasField.Pressure }.Select(f => GasFieldCommand.Of(model, f) is var (file, array, unit)
                    ? new GasFileRow(f, file, array ?? string.Empty, unit ?? string.Empty)
                    : new GasFileRow(f, string.Empty, string.Empty, string.Empty, f == GasField.Flow && moves))];
            }
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            // The tree above says what is wrong with the document.
        }

        if (!rows.SequenceEqual(Rows))
        {
            // What was said was of the gas as it was.
            (Status, Refused) = (string.Empty, false);
            Rows.Clear();

            foreach (var row in rows)
            {
                Rows.Add(row);
            }
        }

        if (Rows.Count == 0)
        {
            Asked = null;
        }
    }

    /// <summary>Takes a file somebody chose, or asks what has to be known of it first.</summary>
    /// <param name="field">What it is to be.</param>
    /// <param name="file">The file.</param>
    /// <returns>Whether the model changed.</returns>
    /// <remarks>
    /// The file is read away from the thread that asks, since a flow calculation's may be hundreds of megabytes. The model is changed on it.
    /// </remarks>
    public async Task<bool> OfferAsync(GasField field, string file)
    {
        (Asked, Status, Refused) = (null, $"Reading {Path.GetFileName(file)}...", false);

        var arrays = await Task.Run<IReadOnlyList<string>>(() =>
        {
            try
            {
                return GasFieldCommand.Arrays(field, file);
            }
            catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
            {
                // Taking it says why.
                return [];
            }
        }).ConfigureAwait(true);

        if (arrays.Count > 1 || (arrays.Count == 1 && field == GasField.Pressure))
        {
            (Asked, Status) = (new(field, file, arrays), string.Empty);

            return false;
        }

        // A file with nothing in it that this could be is refused for that, and not for a unit nobody was asked for.
        return await TakeAsync(field, file, arrays.Count == 1 ? arrays[0] : null, field == GasField.Pressure ? Units[0] : null).ConfigureAwait(true);
    }

    /// <summary>Takes the file that was asked about.</summary>
    /// <param name="array">Which of the arrays asked about, or less than zero where none was chosen.</param>
    /// <param name="unit">Which of <see cref="Units"/>, or less than zero.</param>
    /// <returns>Whether the model changed.</returns>
    public async Task<bool> AnswerAsync(int array, int unit)
    {
        if (Asked is not { } asked)
        {
            return false;
        }

        if ((asked.AsksArray && array < 0) || (asked.AsksUnit && unit < 0))
        {
            (Status, Refused) = (asked.AsksUnit && unit < 0 ? "Choose what the numbers are in. The file does not say." : "Choose which part of the file it is.", true);

            return false;
        }

        return await TakeAsync(asked.Field, asked.File, asked.Arrays[asked.AsksArray ? array : 0], asked.AsksUnit ? Units[unit] : null).ConfigureAwait(true);
    }

    /// <summary>Forgets the file that was asked about.</summary>
    public void Forget() => (Asked, Status, Refused) = (null, string.Empty, false);

    /// <summary>Has the gas be the same everywhere again.</summary>
    /// <param name="row">Which.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Remove(GasFileRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Rows.Contains(row) && row.Given && Do(
            path => GasFieldCommand.Remove(path, row.Field),
            path => row.Field == GasField.Pressure ? $"einzel gas pressure {path} --remove" : $"einzel gas flow {path} --remove");
    }

    private async Task<bool> TakeAsync(GasField field, string file, string? array, string? unit)
    {
        var model = _session.Journal.ModelPath;
        var entries = _session.Journal.Entries.Count;
        var copy = false;

        (Status, Refused) = ($"Reading {Path.GetFileName(file)}...", false);

        (string Text, GasFieldOutcome Outcome)? made = null;
        ExceptionDispatchInfo? unread = null;

        await Task.Run(() =>
        {
            try
            {
                copy = GasFieldCommand.Outside(model, file);

                var import = GasFieldCommand.Import(model, field, file, array, unit, copy);

                GasFieldCommand.Place(import.Outcome);
                made = import;
            }
            catch (Exception refused) when (ElectrodeEditor.Unreadable(refused))
            {
                unread = ExceptionDispatchInfo.Capture(refused);
            }
        }).ConfigureAwait(true);

        var did = Do(
            _ =>
            {
                unread?.Throw();

                // It was made of the model as it was when the reading began, and would undo what has been done since.
                return _session.Journal.Entries.Count == entries
                    ? made!.Value
                    : throw new IOException("the model was changed while the file was read. Choose the file again");
            },
            path => (field == GasField.Pressure
                    ? $"einzel gas pressure {path} --file {ShellSession.Quoted(file)}"
                    : $"einzel gas flow {path} --file {ShellSession.Quoted(file)}")
                + (array is null ? string.Empty : $" --array {ShellSession.Quoted(array)}")
                + (unit is null ? string.Empty : $" --unit {unit}")
                + (copy ? " --copy" : string.Empty));

        if (!did && made is var (_, outcome))
        {
            try
            {
                GasFieldCommand.TakeBack(outcome);
            }
            catch (Exception kept) when (ElectrodeEditor.Unreadable(kept))
            {
                Status += $" {Path.GetFileName(outcome.Copy!.To)} was copied to beside the model, and could not be taken away again.";
            }
        }

        return did;
    }

    private bool Do(Func<string, (string Text, GasFieldOutcome Outcome)> change, Func<string, string> command)
    {
        IReadOnlyList<string> did = [];

        var why = CommandEdit.Make(
            _session,
            path =>
            {
                var (text, outcome) = change(path);

                did = outcome.Changed;

                return new(text, did.Count > 0 ? did[0] : string.Empty, outcome.Applied, outcome.Errors);
            },
            command);

        if (why.Length > 0)
        {
            (Status, Refused) = (why, true);

            return false;
        }

        Asked = null;
        Refresh();
        (Status, Refused) = (string.Join(". ", did.Select(d => char.ToUpperInvariant(d[0]) + d[1..])) + ".", false);

        return true;
    }
}
