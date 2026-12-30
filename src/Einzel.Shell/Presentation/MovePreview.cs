using System.Diagnostics;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>What the instrument does with an electrode where a drag has taken it.</summary>
/// <param name="Scene">The picture, or null where the electrode cannot stand there.</param>
/// <param name="Refused">Why it cannot, or null where it can.</param>
/// <param name="Took">How long the picture took.</param>
public sealed record MovedPicture(ViewportOutcome? Scene, string? Refused, TimeSpan Took);

/// <summary>Whether the picture follows an electrode while it is dragged.</summary>
/// <remarks>
/// <para>
/// A picture is a field solve and the ions' flights: tens of milliseconds for a lens, minutes for a
/// volume. So it follows the drag only where the model's last picture was quick, and for any other only
/// the outline moves, as it did before.
/// </para>
/// <para>
/// <b>Judged by the slowest picture since one was last solved in full.</b> A redraw after a voltage edit, or
/// after an electrode is put back where it was, adds up fields the session holds and says nothing of what a
/// solve costs, and a solve once started is not stopped: one begun by mistake on a large model would run
/// beside the redraw the drop asks for.
/// </para>
/// </remarks>
public sealed class MovePreview
{
    /// <summary>The longest a picture may take and still be drawn while the electrode is dragged.</summary>
    /// <remarks>
    /// Past a second the picture is of somewhere the electrode left long ago. The steps between are
    /// carried by the outline, which is always where the mouse is.
    /// </remarks>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(1.0);

    private TimeSpan? _slowest;

    /// <summary>Whether pictures are drawn during a drag.</summary>
    public bool Follows => _slowest is { } took && took <= Longest;

    /// <summary>The slowest picture since one was solved in full, or null before the first.</summary>
    public TimeSpan? Slowest => _slowest;

    /// <summary>Forgets what the last model's pictures took.</summary>
    public void Forget() => _slowest = null;

    /// <summary>Takes in how long a picture took.</summary>
    /// <param name="took">How long.</param>
    /// <param name="solved">Whether it was a redraw that took no field from those the session holds.</param>
    public void Drew(TimeSpan took, bool solved) =>
        _slowest = solved || _slowest is not { } before || took > before ? took : before;

    /// <summary>Draws a session's model with an electrode moved, turned, resized or reshaped, changing nothing.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="electrode">The electrode.</param>
    /// <param name="step">How far it, or one face of it, has been taken.</param>
    /// <returns>The picture <see cref="ShellSession.ViewportAsync"/> would give after the same change, or why there is none.</returns>
    /// <remarks>
    /// Not journaled, because nothing is done: the change is, when the electrode is dropped. Both halves are
    /// the commands' own, what <c>einzel electrode</c> would write and the redraw after it.
    /// </remarks>
    public static MovedPicture Draw(string modelPath, DeclaredElectrode electrode, ElectrodeStep step)
    {
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(step);

        var clock = Stopwatch.StartNew();

        try
        {
            var (text, outcome) = step.Turned
                ? ElectrodeCommand.Turn(modelPath, electrode.Name, step.Axis.ToString(), step.Mm, electrode.Element)
                : step.Corner is { } corner
                ? ElectrodeCommand.Corner(modelPath, electrode.Name, corner, electrode.Element)
                : step.Face is { } face
                ? ElectrodeCommand.Resize(modelPath, electrode.Name, face, step.Mm, electrode.Element)
                : ElectrodeCommand.Move(modelPath, electrode.Name, step.ByMm, electrode.Element);

            return outcome.Applied
                ? new MovedPicture(ViewportCommand.ExecuteText(modelPath, text), null, clock.Elapsed)
                : new MovedPicture(null, outcome.Errors[0].Constraint, clock.Elapsed);
        }
        catch (Exception refused)
        {
            // Whatever it was: nobody waits for this picture, so what is not said here is said nowhere.
            return new MovedPicture(null, ElectrodeEditor.Why(refused), clock.Elapsed);
        }
    }
}
