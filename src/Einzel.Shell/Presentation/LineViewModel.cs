using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Geometry;

namespace Einzel.Shell.Presentation;

/// <summary>What the Line tab draws: the potential, or the field's strength, along a line.</summary>
/// <remarks>
/// <para>
/// <b>Read from the field the picture was drawn from</b>, by <see cref="ProbeLine.Along"/>, so nothing is
/// solved for it and it follows a model being changed as the picture does. A figure saved is
/// <c>einzel probe</c>'s, from the model on disk.
/// </para>
/// <para>
/// <b>A line is chosen before it is typed.</b> One through the place the ions start, the way they set off
/// or along an axis, fills the boxes; typing in a box makes it the typed one, which another
/// picture of the same model does not move.
/// </para>
/// </remarks>
public sealed class LineViewModel
{
    /// <summary>How many places along the line are read.</summary>
    public const int Places = 401;

    /// <summary>The lines to choose from; the last is whatever is typed.</summary>
    public static IReadOnlyList<string> Ways { get; } = ["the way ions start", "along x", "along y", "along z", "as typed"];

    /// <summary>What can be drawn, in words, in the order of <see cref="ProbeLine.Kinds"/>.</summary>
    public static IReadOnlyList<string> Shows { get; } = ["potential", "field strength"];

    private static readonly int Typed = Ways.Count - 1;

    private ViewportOutcome? _scene;
    private ViewportOutcome? _owed;

    /// <summary>Which of <see cref="Ways"/> the line is.</summary>
    public int Way { get; private set; }

    /// <summary>Which of <see cref="Shows"/> is drawn.</summary>
    public int Showing { get; private set; }

    /// <summary>Where the line starts, as it is in its box.</summary>
    public string From { get; private set; } = string.Empty;

    /// <summary>Where it ends.</summary>
    public string To { get; private set; } = string.Empty;

    /// <summary>When, in microseconds, as typed; empty for the start.</summary>
    public string At { get; private set; } = string.Empty;

    /// <summary>Whether there is a time to ask for: the field is driven, or goes through stages.</summary>
    public bool Timed => ProbeLine.Varies(_scene);

    /// <summary>The graph, or null where there is none to draw.</summary>
    public PlotOutcome? Plot { get; private set; }

    /// <summary>What to say of it, or what is wrong with what was typed.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>The line drawn, or null.</summary>
    public ProbeRequest? Request { get; private set; }

    /// <summary>What is drawn, as the command line names it.</summary>
    public string Of => ProbeLine.Kinds[Showing];

    /// <summary>Keeps the scene now in the picture, to be read when the line is looked at.</summary>
    /// <param name="scene">The scene, or null. One with no field in hand, as a frame of a watched run is, leaves the one kept.</param>
    public void Owe(ViewportOutcome? scene) => _owed = ProbeLine.HasField(scene) ? scene : _owed;

    /// <summary>Reads the line from the scene kept, if it has not been.</summary>
    /// <returns>Whether there was one.</returns>
    public bool Look()
    {
        if (_owed is not { } scene)
        {
            return false;
        }

        _owed = null;
        Look(scene);

        return true;
    }

    /// <summary>Whether a box may be given its text: not while somebody is in the middle of typing in it.</summary>
    /// <param name="focused">Whether the box has the keyboard.</param>
    /// <param name="holds">What it holds.</param>
    /// <param name="put">What it was last given.</param>
    /// <param name="text">What it would be given.</param>
    /// <returns>False where what it holds was typed and not yet taken.</returns>
    public static bool MayFill(bool focused, string? holds, string? put, string text) =>
        !focused || (holds ?? string.Empty) == (put ?? string.Empty) || holds == text;

    /// <summary>Takes the scene now in the picture.</summary>
    /// <param name="scene">The scene, or null. One with no field in hand, as a frame of a watched run is, leaves the graph as it was.</param>
    public void Look(ViewportOutcome? scene)
    {
        if (scene is null || ProbeLine.Across(scene) is null)
        {
            return;
        }

        _scene = scene;
        Fill();
        Draw();
    }

    /// <summary>Forgets the model: another is opened. The way chosen is kept, and a line typed for the last one is not.</summary>
    public void Forget()
    {
        (_scene, _owed, Plot, Request, Status, From, To, At) = (null, null, null, null, string.Empty, string.Empty, string.Empty, string.Empty);
        Way = Way == Typed ? 0 : Way;
    }

    /// <summary>Chooses a line.</summary>
    /// <param name="way">One of <see cref="Ways"/>, by its place.</param>
    public void Choose(int way)
    {
        Way = Math.Clamp(way, 0, Typed);
        Fill();
        Draw();
    }

    /// <summary>Chooses what is drawn.</summary>
    /// <param name="showing">One of <see cref="Shows"/>, by its place.</param>
    public void Show(int showing)
    {
        Showing = Math.Clamp(showing, 0, Shows.Count - 1);
        Draw();
    }

    /// <summary>Takes what is in the boxes.</summary>
    /// <param name="from">The start.</param>
    /// <param name="to">The end.</param>
    /// <param name="at">The time.</param>
    public void Type(string from, string to, string at)
    {
        if (from != From || to != To)
        {
            Way = Typed;
        }

        (From, To, At) = (from, to, at);
        Draw();
    }

    /// <summary>Takes a line measured on the picture, as one typed.</summary>
    /// <param name="line">The line.</param>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is null.</exception>
    public void Between(MeasuredLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        static string At((double X, double Y, double Z) p) => Written(new Vec3(p.X, p.Y, p.Z));

        (Way, From, To) = (Typed, At(line.From.PointMm), At(line.To.PointMm));
        Draw();
    }

    /// <summary>The command line that draws a line to a file, as the journal keeps it.</summary>
    /// <param name="modelPath">The model, written as it is to be typed.</param>
    /// <param name="request">The line.</param>
    /// <param name="of">One of <see cref="ProbeLine.Kinds"/>.</param>
    /// <param name="destination">The file, written as it is to be typed.</param>
    /// <returns>The line, every number written so that it reads back to the same double.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public static string Command(string modelPath, ProbeRequest request, string of, string destination)
    {
        ArgumentNullException.ThrowIfNull(request);

        static string Place(Vec3 at) => string.Create(CultureInfo.InvariantCulture, $"{at.X:R},{at.Y:R},{at.Z:R}");

        return $"einzel probe {modelPath} --line-mm {Place(request.FromMm)} --to-mm {Place(request.ToMm ?? request.FromMm)} --samples {request.Samples} --of {of} --out {destination}"
            + (request.AtUs is { } us ? string.Create(CultureInfo.InvariantCulture, $" --at-us {us:R}") : string.Empty);
    }

    private void Fill()
    {
        if (Way == Typed || _scene is not { } scene)
        {
            return;
        }

        if (ProbeLine.Across(scene, Way == 0 ? null : "xyz"[Way - 1].ToString()) is { } line)
        {
            (From, To) = (Written(line.FromMm), Written(line.ToMm));
        }
    }

    private static string Written(Vec3 at) => string.Create(
        CultureInfo.InvariantCulture, $"{Math.Round(at.X, 6) + 0.0:0.######}, {Math.Round(at.Y, 6) + 0.0:0.######}, {Math.Round(at.Z, 6) + 0.0:0.######}");

    private void Draw()
    {
        (Plot, Request) = (null, null);

        if (_scene is not { } scene)
        {
            Status = "There is no picture of this model yet.";
            return;
        }

        if (Place(From) is not { } from || Place(To) is not { } to)
        {
            Status = "Each end of the line is three numbers in millimeters, x, y and z: 0, 0, 10.";
            return;
        }

        if (from == to)
        {
            Status = "The two ends are the same place.";
            return;
        }

        double? at = null;

        if (Timed && !string.IsNullOrWhiteSpace(At))
        {
            if (Number(At) is not { } us || us < 0.0)
            {
                Status = $"The time is a number of microseconds from the start, and '{At.Trim()}' is not one.";
                return;
            }

            at = us;
        }

        try
        {
            var request = new ProbeRequest(from, to, Places, at);

            if (ProbeLine.Along(scene, request) is not { } read)
            {
                return;
            }

            var plot = ProbeLine.Graph(read, Of);

            if (plot.Series.All(s => s.Y.All(y => y is null)))
            {
                Status = "There is no field to draw there: " + string.Join("; ", plot.Notes) + ".";
                return;
            }

            (Plot, Request) = (plot, request);

            // What there is to say of it is written on it.
            Status = string.Empty;
        }
        catch (EinzelException refused)
        {
            Status = refused.Error.Constraint;
        }
    }

    private static double? Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    // By commas, spaces or both, as people type them.
    private static Vec3? Place(string text)
    {
        var parts = text.Split([',', ' ', ';', '\t'], StringSplitOptions.RemoveEmptyEntries);

        return parts.Length == 3 && Number(parts[0]) is { } x && Number(parts[1]) is { } y && Number(parts[2]) is { } z
            ? new Vec3(x, y, z)
            : null;
    }
}
