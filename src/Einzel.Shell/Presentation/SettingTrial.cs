using System.Diagnostics;
using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The stretch a setting's slider covers, and the step it and the arrow keys take.</summary>
/// <param name="Low">The slider's left end.</param>
/// <param name="High">Its right end.</param>
/// <param name="Step">One step.</param>
public readonly record struct SettingRange(double Low, double High, double Step)
{
    /// <summary>The stretch round a setting's value.</summary>
    /// <param name="row">The setting.</param>
    /// <returns>The stretch, or null for a calculated setting, which has nothing to slide.</returns>
    /// <remarks>
    /// As far each way as the value is from zero, within its bounds, and not from bound to bound: a lens at
    /// 350 V allowed ten thousand either way would move by sixty volts a pixel. A setting at zero has a tenth
    /// of what its bounds allow, or one of its unit where it has none.
    /// </remarks>
    public static SettingRange? Round(ParameterRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (!row.Editable || row.Value is not { } value || !double.IsFinite(value))
        {
            return null;
        }

        var reach = Math.Abs(value);

        if (reach == 0.0)
        {
            reach = Math.Max(Math.Abs(row.Minimum ?? 0.0), Math.Abs(row.Maximum ?? 0.0)) / 10.0;
            reach = reach > 0.0 ? reach : 1.0;
        }

        // Already past a bound, the value is still on its own slider.
        var low = Math.Min(value, Math.Max(value - reach, row.Minimum ?? double.NegativeInfinity));
        var high = Math.Max(value, Math.Min(value + reach, row.Maximum ?? double.PositiveInfinity));

        // One, two or five of a decade, a hundred or so to the reach. A plain whole number is likely a
        // count, and there is no half of a ring.
        var rough = reach / 100.0;
        var decade = Math.Pow(10.0, Math.Floor(Math.Log10(rough)));
        var step = (rough / decade) switch { < 1.5 => 1.0, < 3.5 => 2.0, < 7.5 => 5.0, _ => 10.0 } * decade;

        if (row.UnitShown.Length == 0 && value == Math.Round(value) && reach >= 2.0)
        {
            step = Math.Max(1.0, step);
        }

        return high > low ? new SettingRange(low, high, step) : null;
    }

    /// <summary>The stretch for a setting that is being come back to.</summary>
    /// <param name="row">The setting.</param>
    /// <param name="last">The one it had, or null.</param>
    /// <returns>
    /// The one it had while its value is on it: made afresh each time one is let go, a slider taken near zero
    /// would have shrunk to nothing, and there would be no sliding back.
    /// </returns>
    public static SettingRange? Again(ParameterRow row, SettingRange? last) =>
        Round(row) is { } afresh
            ? last is { } had && row.Value >= had.Low && row.Value <= had.High ? had : afresh
            : null;

    /// <summary>The nearest value a whole number of steps from zero, within the stretch.</summary>
    /// <param name="value">A value.</param>
    /// <returns>The round one, or an end of the stretch.</returns>
    public double Snap(double value) => Math.Clamp(Math.Round(value / Step) * Step, Low, High);

    /// <summary>A value as it is put in the box.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The number, with a point for the decimal whatever the machine's language.</returns>
    public static string Written(double value) =>
        (value == 0.0 ? 0.0 : value).ToString("G6", CultureInfo.InvariantCulture);
}

/// <summary>A setting's new value while it is only being tried: in the box, and in the picture, and not in the model.</summary>
/// <remarks>
/// <para>
/// A value used to do nothing until Enter, so finding the voltage that focuses was typing, waiting and typing
/// again. Tried, it is drawn as it is typed, stepped with the arrow keys or slid; the model, the journal and
/// the undo stack hear of it once, when it is kept.
/// </para>
/// <para>
/// <b>Two reasons a picture can follow.</b> The model solves in a second or less, as for an electrode being dragged
/// (<see cref="MovePreview.Longest"/>); or the fields the session holds add up to the one asked for, which is how
/// a voltage is redrawn, and is quick on a volume that takes minutes to solve. Otherwise the picture waits
/// for the value to be kept, and the line says so.
/// </para>
/// </remarks>
public sealed class SettingTrial
{
    private readonly HashSet<string> _unheld = new(StringComparer.Ordinal);

    /// <summary>The setting being tried, or null.</summary>
    public ParameterRow? Row { get; private set; }

    /// <summary>The value being tried.</summary>
    public double Value { get; private set; }

    /// <summary>How long a picture takes that has its fields solved.</summary>
    public MovePreview Solved { get; } = new();

    /// <summary>How long a picture takes that has its fields added up from those held.</summary>
    public MovePreview FromHeld { get; } = new();

    /// <summary>Takes in what is in a setting's box.</summary>
    /// <param name="row">The setting.</param>
    /// <param name="text">What its box says.</param>
    /// <returns>
    /// Whether there is another value to draw. A box that is empty or half typed changes nothing: the
    /// picture stays at the last number there was.
    /// </returns>
    public bool Take(ParameterRow row, string? text)
    {
        ArgumentNullException.ThrowIfNull(row);

        var typed = text?.Trim() ?? string.Empty;

        // As Commit reads it, so what is drawn is what would be kept.
        if (!row.Editable
            || !double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value))
        {
            return false;
        }

        if (string.Equals(typed, row.Shown, StringComparison.Ordinal))
        {
            Forget();
            return false;
        }

        if (ReferenceEquals(Row, row) && Value == value)
        {
            return false;
        }

        (Row, Value) = (row, value);

        return true;
    }

    /// <summary>Stops trying, whether the value was kept or not.</summary>
    public void Forget() => Row = null;

    /// <summary>Whether a picture of what is being tried may be drawn, and whether it may solve a field.</summary>
    /// <returns>True to solve, false to use held fields alone, null to wait for the value to be kept.</returns>
    public bool? MaySolve() =>
        Row is not { } row ? null
        : Solved.Follows ? true
        : FromHeld.Follows && !_unheld.Contains(row.Name) ? false
        : null;

    /// <summary>Takes in how a picture that was tried went.</summary>
    /// <param name="name">The setting.</param>
    /// <param name="picture">The picture.</param>
    /// <param name="solved">Whether it was allowed to solve.</param>
    public void Drew(string name, TriedPicture picture, bool solved)
    {
        ArgumentNullException.ThrowIfNull(picture);

        if (picture.NotHeld)
        {
            // Asked once and not for every value on the way: finding out costs the mesh.
            _unheld.Add(name);
        }
        else if (picture.Scene is not null)
        {
            (solved ? Solved : FromHeld).Drew(picture.Took, solved: false);
        }
    }

    /// <summary>Takes in a redraw of the model as it stands, after which more may be held.</summary>
    /// <param name="took">How long it took.</param>
    /// <param name="field">How much of that was the field.</param>
    /// <param name="solved">Whether it took no field from those held.</param>
    public void Redrew(TimeSpan took, TimeSpan field, bool solved)
    {
        _unheld.Clear();
        Solved.Drew(took, solved);

        // A redraw that solved says what the rest of a picture costs. One added up from held fields is
        // the very thing.
        FromHeld.Drew(!solved ? took : took > field ? took - field : TimeSpan.Zero, solved);
    }

    /// <summary>Forgets everything, for another model.</summary>
    public void Reset()
    {
        Forget();
        _unheld.Clear();
        Solved.Forget();
        FromHeld.Forget();
    }

    /// <summary>The line under the picture while a value is tried.</summary>
    /// <param name="sliding">Whether it is on the slider, where letting go keeps it.</param>
    /// <param name="picture">What the picture shows of it, or null while there is none.</param>
    /// <returns>The line, or null where nothing is being tried.</returns>
    public string? Says(bool sliding, string? picture)
    {
        if (Row is not { } row)
        {
            return null;
        }

        var value = SettingRange.Written(Value) + (row.UnitShown.Length > 0 ? " " + row.UnitShown : string.Empty);

        return $"Trying {row.Label} at {value}: {(sliding ? "let go" : "Enter")} to keep it"
            + (sliding ? string.Empty : ", Esc to go back")
            + (picture is not null ? "   ·   " + picture
                : MaySolve() is null ? "   ·   the picture waits for that, since the field has to be solved again"
                : string.Empty);
    }

    /// <summary>Draws a session's model with a setting at another value, changing nothing.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="held">The fields the session holds.</param>
    /// <param name="name">The setting.</param>
    /// <param name="value">Its value, in its own declared unit.</param>
    /// <param name="solve">Whether a field that is not held may be solved.</param>
    /// <returns>The picture the redraw would give were the value kept, or why there is none.</returns>
    public static TriedPicture Draw(string modelPath, HeldSolves held, string name, double value, bool solve)
    {
        ArgumentNullException.ThrowIfNull(held);

        var clock = Stopwatch.StartNew();

        try
        {
            var scene = held.Try(modelPath, OutlineCommand.WithParameter(modelPath, name, value), solve);

            return new TriedPicture(scene, null, NotHeld: scene is null, clock.Elapsed);
        }
        catch (Exception refused) when (ElectrodeEditor.Unreadable(refused))
        {
            return new TriedPicture(null, ElectrodeEditor.Why(refused), NotHeld: false, clock.Elapsed);
        }
    }
}

/// <summary>What the instrument does with a setting at a value being tried.</summary>
/// <param name="Scene">The picture, or null.</param>
/// <param name="Refused">Why the model cannot have that value, or null where it can.</param>
/// <param name="NotHeld">Whether there is no picture because a field would have had to be solved.</param>
/// <param name="Took">How long it took.</param>
public sealed record TriedPicture(ViewportOutcome? Scene, string? Refused, bool NotHeld, TimeSpan Took);
