using Einzel.Fields;
using Einzel.Fields.Solved;

namespace Einzel.Commands;

/// <summary>
/// A session's solved fields, kept so that a redraw after a voltage change adds up what is
/// held instead of solving again.
/// </summary>
/// <remarks>
/// <para>
/// A window redraws after every edit, and most edits to a working model are to what an
/// electrode holds, not to where it is. The field is linear in what is applied, so once a
/// geometry has been solved at enough voltages to span the ones being tried - two values of
/// one voltage, a few more for several - every further redraw is a sum
/// (<see cref="SolveReuse"/>). A geometry edit is another geometry and is solved.
/// </para>
/// <para>
/// <b>For pictures, not for numbers of record.</b> A reused field is within the solve's
/// tolerance of a fresh one and is not the same bits, and says so on what it produced
/// (<c>field.reused</c>). Nothing a command line runs is ever inside one of these, so the
/// command a session journals for a redraw computes the same picture from a fresh solve.
/// </para>
/// </remarks>
public sealed class HeldSolves
{
    private readonly SolveReuse _reuse = new();

    /// <summary>How many solves in this session were answered from what was held.</summary>
    public int Reused => _reuse.Reused;

    /// <summary>How many solves in this session were done and kept.</summary>
    public int Solved => _reuse.Solved;

    /// <summary>
    /// Makes these the solves in use in the calling flow, and in work it starts, until the
    /// result is disposed.
    /// </summary>
    /// <returns>What ends the use.</returns>
    public IDisposable Begin() => _reuse.Use();

    /// <summary>Draws a model as it stands, from the held fields where they answer, and holds what it solves.</summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>The picture, and how much of the time it took was its field.</returns>
    public (ViewportOutcome Outcome, TimeSpan Field) Redraw(string modelPath)
    {
        using var held = Begin();
        using var timed = PhaseClock.Read(out var phases);

        return (ViewportCommand.Execute(modelPath), TimeSpan.FromMilliseconds(phases.Milliseconds("field")));
    }

    /// <summary>How many times the work of solving a model's field another version of it is.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="text">The document as it would be.</param>
    /// <returns>The ratio by the declared meshes; one where neither solves anything.</returns>
    /// <remarks>
    /// Arithmetic on the boxes, as <c>einzel estimate</c> does it: nothing is built and nothing solved, so
    /// it can be asked before a solve that could not be stopped.
    /// </remarks>
    public static double Growth(string modelPath, string text)
    {
        var absolute = Path.GetFullPath(modelPath);
        var (now, then) = (EstimateCommand.SolveWork(ModelFile.Compiled(absolute)), EstimateCommand.SolveWork(ModelFile.Compiled(absolute, text)));

        return now > 0.0 ? then / now : then > 0.0 ? double.PositiveInfinity : 1.0;
    }

    /// <summary>Draws a model as it would be, from the held fields where they answer, and keeps nothing of it.</summary>
    /// <param name="modelPath">The model, for resolving what it references.</param>
    /// <param name="text">The document as it would be.</param>
    /// <param name="solve">Whether a field that is not held may be solved, which on a volume is minutes.</param>
    /// <returns>The picture; null where a field is not held and may not be solved.</returns>
    /// <remarks>
    /// For something being tried in a window. A voltage is the held fields added up, whatever the size of the
    /// model; a size is another geometry, and is only as quick as its solve.
    /// </remarks>
    public ViewportOutcome? Try(string modelPath, string text, bool solve)
    {
        using var looking = _reuse.Use(solve ? SolveReuse.Purpose.Look : SolveReuse.Purpose.LookOnly);

        try
        {
            return ViewportCommand.ExecuteText(modelPath, text);
        }
        catch (Exception stopped) when (NotHeldException.Is(stopped))
        {
            return null;
        }
    }
}
