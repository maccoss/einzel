using System.Diagnostics;
using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The source, detector, recording plane or magnet that was clicked in the picture: what its card says, and moving it.</summary>
/// <remarks>
/// How a move is written into a model, and whether it may stand, are <see cref="PlaceCommand"/>'s, which <c>einzel source move</c>,
/// <c>einzel detector move</c>, <c>einzel plane move</c> and <c>einzel magnet move</c> ask too. Each change is journaled as that command's line.
/// </remarks>
public sealed class PlaceEditor
{
    private readonly ShellSession _session;

    /// <summary>Edits the places of a session's model.</summary>
    /// <param name="session">The session.</param>
    public PlaceEditor(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <summary>What is selected, where the picture last drawn of the model has it, or null.</summary>
    public PlacedMark? Selected { get; private set; }

    /// <summary>Why the last change was not made, or empty.</summary>
    public string Refused
    {
        get;
        private set => (field, _said) = (value, _session.Journal.Entries.Count);
    } = string.Empty;

    // How long the journal was when that was said: it is about the model as it was then.
    private int _said;

    /// <summary>The ways one can be pointed by name: along each axis, and against it.</summary>
    public static IReadOnlyList<string> Ways { get; } = ["along x", "along -x", "along y", "along -y", "along z", "along -z"];

    /// <summary>Whether it is pointed one way: a magnet's box is not turned, and which way its field goes is in its settings.</summary>
    public bool Turnable => Selected is { Kind: not PlaceKind.Magnet };

    /// <summary>The setting its strength is changed by, as the list names it; null for anything but a magnet with one.</summary>
    public string? Setting => Selected?.Magnet is { FromFile: false } magnet
        ? string.Create(CultureInfo.InvariantCulture, $"fields/{magnet.Element}/fluxDensity/{"xyz"[Enumerable.Range(0, 3).MaxBy(a => Math.Abs(Selected.Direction[a]))]}")
        : null;

    /// <summary>What pointing the selected one does, for the label beside the list.</summary>
    public string WayLabel => Selected?.Kind switch
    {
        PlaceKind.Source => "Ions set off",
        PlaceKind.Detector => "Faces",
        _ => "The way through is",
    };

    /// <summary>Which of <see cref="Ways"/> the selected one points, or -1 where it is none of them.</summary>
    public int Way => Selected is { } mark ? Ways.ToList().IndexOf(mark.Heading) : -1;

    /// <summary>Points it another way.</summary>
    /// <param name="way">Which of <see cref="Ways"/>.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Turn(int way)
    {
        if (Selected is null || way < 0 || way >= Ways.Count || way == Way)
        {
            return false;
        }

        double[] facing = [0.0, 0.0, 0.0];
        facing[way / 2] = way % 2 == 0 ? 1.0 : -1.0;

        return Turn(facing);
    }

    private bool Turn(IReadOnlyList<double> facing) => Selected is { } mark && Do(
        path => PlaceCommand.Turn(path, mark.Kind, mark.Name, facing),
        path => $"einzel {Verb(mark.Kind)} turn {path}{Which(mark)} --facing {string.Join(',', facing.Select(d => d.ToString("R", CultureInfo.InvariantCulture)))}");

    /// <summary>Does what a drag asked for: moves it, or turns it.</summary>
    /// <param name="step">The drag.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Make(ElectrodeStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Facing is { } facing ? Turn(facing)
            : step.Face == ElectrodeCommand.Radius && Selected is { } mark ? Size(ViewportMarks.Radius(mark, step))
            : step.Face is { } side ? Resize(side, step.Mm)
            : MoveBy(step.ByMm);
    }

    private bool Resize(string side, double growMm) => Selected is { Magnet: not null } mark && Do(
        path => PlaceCommand.Resize(path, mark.Name!, side, growMm),
        path => $"einzel magnet resize {path}{Which(mark)} --face {side} --grow-mm {growMm.ToString("R", CultureInfo.InvariantCulture)}");

    /// <summary>Whether it has a size to set: a detector does, though it may have no edge yet.</summary>
    public bool Sized => Selected?.Kind == PlaceKind.Detector;

    /// <summary>How far it reaches, for its box; empty where it has no edge.</summary>
    public string SizeShown => Selected?.RadiusMm is { } radius ? radius.ToString("0.######", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>Whether it has an edge that can be taken away.</summary>
    public bool Edged => Sized && Selected?.RadiusMm is not null;

    /// <summary>Makes it as large as was typed.</summary>
    /// <param name="typed">How far it is to reach from its middle, in millimeters.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Size(string? typed)
    {
        if (double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var radius) && double.IsFinite(radius) && radius > 0.0)
        {
            return Size(radius);
        }

        Refused = "How far it reaches is a number of millimeters more than nothing." + (Edged ? " Press No edge to have it collect wherever its plane is reached." : string.Empty);
        return false;
    }

    /// <summary>Has it collect wherever its plane is reached.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool TakeEdgeAway() => Edged && Size((double?)null);

    private bool Size(double? radius) => Sized && Selected is { } mark && Do(
        path => PlaceCommand.Size(path, mark.Name, radius),
        path => radius is { } mm
            ? $"einzel detector size {path}{Which(mark)} --radius-mm {mm.ToString("R", CultureInfo.InvariantCulture)}"
            : $"einzel detector size {path}{Which(mark)} --no-edge");

    /// <summary>What to do with it, for the card.</summary>
    public string Hint => Selected is not { } mark ? string.Empty
        : mark.Magnet is { FromFile: false } ? "Drag it in the picture by one of its edges, or a square handle to make it larger or smaller at that side. Or type how far in millimeters:"
        : !Turnable ? "Drag it in the picture by one of its edges, or type how far in millimeters:"
        : Edged ? "Drag it in the picture, the square handle off its edge to change its size, or the round one at the end of its line to turn it. Or type how far in millimeters:"
        : mark.Axes.Length == 3 ? "Drag it in the picture, or the round handle at the end of its line to turn it. Or type how far in millimeters:"
        : $"Drag it in the picture, or the round handle at the end of its line to turn it. Or type how far in millimeters. It has no edge, so only {string.Join(" and ", mark.Axes.ToCharArray())} makes a difference:";

    /// <summary>Whether it can be taken out from its card: a recording plane and a magnet can, and a model cannot do without the others.</summary>
    public bool Removable => Selected?.Kind is PlaceKind.Plane or PlaceKind.Magnet;

    /// <summary>Takes in what was clicked.</summary>
    /// <param name="mark">The mark, or null for none.</param>
    public void Click(PlacedMark? mark)
    {
        Selected = mark;
        Refused = string.Empty;
    }

    /// <summary>Takes in a newly drawn scene of the model: the same thing stays selected, wherever it is now.</summary>
    /// <param name="scene">The scene, or null when the window has none.</param>
    public void Show(ViewportOutcome? scene)
    {
        Selected = Selected is { } was && scene is not null ? ViewportMarks.Of(scene).FirstOrDefault(was.Same) : null;

        if (_said != _session.Journal.Entries.Count)
        {
            Refused = string.Empty;
        }
    }

    /// <summary>Moves it by what was typed.</summary>
    /// <param name="x">Along x, in millimeters; nothing typed is no move that way.</param>
    /// <param name="y">Along y.</param>
    /// <param name="z">Along z.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Move(string? x, string? y, string? z)
    {
        // Only the axes the card has a box for: a move along another would be written into the model and seen nowhere.
        string? Offered(char axis, string? typed) => Selected?.Axes.Contains(axis, StringComparison.Ordinal) == true ? typed : null;

        if (ElectrodeEditor.Distances(out var why, Offered('x', x), Offered('y', y), Offered('z', z)) is { } by)
        {
            return MoveBy(by);
        }

        Refused = why;
        return false;
    }

    /// <summary>Moves it.</summary>
    /// <param name="byMm">How far along x, y and z, in millimeters.</param>
    /// <returns>Whether the model changed.</returns>
    public bool MoveBy(IReadOnlyList<double> byMm)
    {
        ArgumentNullException.ThrowIfNull(byMm);

        return Selected is { } mark && Do(
            path => PlaceCommand.Move(path, mark.Kind, mark.Name, byMm),
            path => $"einzel {Verb(mark.Kind)} move {path}{Which(mark)} --by-mm {string.Join(',', byMm.Select(d => d.ToString("R", CultureInfo.InvariantCulture)))}");
    }

    /// <summary>Takes a recording plane or a magnet out of the model.</summary>
    /// <returns>Whether the model changed.</returns>
    /// <remarks>It is not selected from then on, though the picture still has it: a second press would find its name gone and might read it as another's number.</remarks>
    public bool Remove()
    {
        var removed = Removable && Selected is { Name: { } name } mark && Do(
            path => mark.Kind == PlaceKind.Magnet ? MagnetCommand.Remove(path, name) : PlaneCommand.Remove(path, name),
            path => $"einzel {Verb(mark.Kind)} remove {path}{Which(mark)}");

        if (removed)
        {
            Selected = null;
        }

        return removed;
    }

    /// <summary>What a drag has done so far, in words.</summary>
    /// <param name="step">The drag, or null where it cannot go any way the view shows.</param>
    /// <returns>What it is, how far it has gone and along which axis.</returns>
    public string Said(ElectrodeStep? step) => (Selected?.Title ?? string.Empty) + (step is null
        ? " cannot go any way this view shows. Turn the picture, or type how far."
        : step.Facing is { } facing ? string.Create(CultureInfo.InvariantCulture, $": turned {step.Mm:0.#}\u00b0, {(Selected is { } mark ? (mark with { Direction = facing }).Heading : string.Empty)}")
        : step.Face == ElectrodeCommand.Radius && Selected is { } sized ? string.Create(CultureInfo.InvariantCulture, $": reaches {ViewportMarks.Radius(sized, step):0.######} mm from its middle")
        : step.Face is { } side ? $": {ElectrodeEditor.Grown(side, step.Mm)}"
        : string.Create(CultureInfo.InvariantCulture, $": {step.Mm:+0.######;-0.######;0} mm {step.Axis}"));

    /// <summary>Draws a session's model with one of these moved, changing nothing.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="held">The fields the session holds, which such a move seldom changes.</param>
    /// <param name="mark">Which.</param>
    /// <param name="step">How far it has been taken.</param>
    /// <param name="solve">Whether a field that is not held may be solved.</param>
    /// <returns>The picture the redraw would give after the same change, or why there is none; neither where a field would have to be solved.</returns>
    public static MovedPicture Draw(string modelPath, HeldSolves held, PlacedMark mark, ElectrodeStep step, bool solve)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(step);

        var clock = Stopwatch.StartNew();

        try
        {
            var (text, outcome) = step.Facing is { } facing
                ? PlaceCommand.Turn(modelPath, mark.Kind, mark.Name, facing)
                : step.Face == ElectrodeCommand.Radius ? PlaceCommand.Size(modelPath, mark.Name, ViewportMarks.Radius(mark, step))
                : step.Face is { } side ? PlaceCommand.Resize(modelPath, mark.Name ?? string.Empty, side, step.Mm)
                : PlaceCommand.Move(modelPath, mark.Kind, mark.Name, step.ByMm);

            return outcome.Applied
                ? new MovedPicture(held.Try(modelPath, text, solve), null, clock.Elapsed)
                : new MovedPicture(null, outcome.Errors[0].Constraint, clock.Elapsed);
        }
        catch (Exception refused)
        {
            // Whatever it was: nobody waits for this picture, so what is not said here is said nowhere.
            return new MovedPicture(null, ElectrodeEditor.Why(refused), clock.Elapsed);
        }
    }

    private static string Verb(PlaceKind kind) => kind switch
    {
        PlaceKind.Source => "source",
        PlaceKind.Detector => "detector",
        PlaceKind.Magnet => "magnet",
        _ => "plane",
    };

    private static string Which(PlacedMark mark) =>
        mark.Name is { } name ? $" --{mark.Kind switch { PlaceKind.Source => "ion", PlaceKind.Magnet => "magnet", _ => "plane" }}{ShellSession.Given(name)}" : string.Empty;

    private bool Do(Func<string, (string Text, NamedEditOutcome Outcome)> change, Func<string, string> command)
    {
        Refused = CommandEdit.Make(
            _session,
            path =>
            {
                var (text, outcome) = change(path);

                return new(text, outcome is { Applied: true, Changed: [.., var last] } ? last : string.Empty, outcome.Applied, outcome.Errors);
            },
            // A name with a quote in it has no spelling on a command line here.
            path => Selected?.Name?.Contains('"', StringComparison.Ordinal) == true ? null : command(path));

        return Refused.Length == 0;
    }
}
