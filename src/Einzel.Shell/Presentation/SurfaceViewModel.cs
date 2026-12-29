using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>What the Surface tab asks <c>einzel render surface</c> for, checked without a window.</summary>
/// <remarks>
/// <para>
/// <b>The picture is the command's, and the tab draws nothing of its own.</b> The potential drawn as
/// height above a plane is composed and rasterized by <see cref="SurfacePicture"/>, which is what
/// <c>einzel render surface</c> writes, from any angle. So the tab and the command line cannot
/// disagree about the picture, and the line the journal keeps draws the file again.
/// </para>
/// <para>
/// <b>What a person types is checked here</b>: an offset is a number of millimeters or nothing, and
/// nothing is the middle of the domain along the plane's normal, as on the command line. Everything
/// else is chosen from a list the command layer gives.
/// </para>
/// </remarks>
public sealed class SurfaceViewModel
{
    /// <summary>The planes to choose from, the first meaning the one the model suggests.</summary>
    public static IReadOnlyList<string> Planes { get; } = ["model's own", "xy", "xz", "yz"];

    /// <summary>What the height can stand for, in the words <c>--height</c> takes.</summary>
    public static IReadOnlyList<string> Heights => SurfaceHeight.Spellings;

    /// <summary>The views the surface can be drawn from, as the command names them.</summary>
    public static IReadOnlyList<string> Views { get; } = [.. SurfaceCommand.Views.Keys];

    /// <summary>The same views, called what the buttons over the instrument call them.</summary>
    public static IReadOnlyList<string> ViewNames { get; } = [.. Views.Select(NameOf)];

    /// <summary>What the tab says before anything is drawn.</summary>
    public const string Start = "Draw shows the potential on a plane as a landscape, high where the voltage is high, with the ions running over it.";

    /// <summary>What a view is called in the window.</summary>
    /// <param name="view">One of <see cref="Views"/>.</param>
    /// <returns>Its name.</returns>
    public static string NameOf(string view) => view switch
    {
        "iso" => "3D",
        "side" => "Side",
        "front" => "End",
        "top" => "Top",
        _ => view,
    };

    /// <summary>The plane chosen, one of <see cref="Planes"/>.</summary>
    public string Plane { get; set; } = "model's own";

    /// <summary>The offset typed, in millimeters; empty for the middle.</summary>
    public string Offset { get; set; } = string.Empty;

    /// <summary>What the height stands for, one of <see cref="Heights"/>.</summary>
    public string Height { get; set; } = "potential";

    /// <summary>Whether to draw the potential averaged over one drive cycle.</summary>
    public bool CycleMean { get; set; }

    /// <summary>The view, one of <see cref="Views"/>.</summary>
    public string View { get; set; } = "iso";

    /// <summary>Whether the model's ions are drawn running over the surface.</summary>
    public bool Ions { get; set; } = true;

    /// <summary>What the ions are colored by, mass-to-charge or how they ended; null for black.</summary>
    public FlightColoring? ColoredBy { get; set; }

    /// <summary>Where the surface is looked at from, once it has been turned by hand; null for <see cref="View"/>.</summary>
    public SurfaceCamera? Turned { get; private set; }

    /// <summary>Where the surface is looked at from.</summary>
    public SurfaceCamera Camera => Turned ?? SurfaceCamera.Of(View);

    /// <summary>Turns the surface as a drag asks.</summary>
    /// <param name="across">Pixels the mouse moved right.</param>
    /// <param name="down">Pixels it moved down.</param>
    /// <remarks>The near side follows the mouse, both ways, as the instrument does in the viewport.</remarks>
    public void Drag(double across, double down)
    {
        var (azimuth, elevation) = ViewportGestures.TurnFor(across, down);

        Turned = Camera.Turned(azimuth, elevation);
    }

    /// <summary>Goes to a named view, leaving nothing of the mouse behind.</summary>
    /// <param name="view">One of <see cref="Views"/>.</param>
    public void Look(string view)
    {
        View = view;
        Turned = null;
    }

    private (SurfaceCamera Camera, bool Ions, FlightColoring? ColoredBy)? _saved;

    /// <summary>Whether the file last written is of the surface as it is looked at now, with its ions as they are or without them.</summary>
    /// <remarks>What ions that are not on the picture are colored by does not make it another.</remarks>
    public bool IsSaved => _saved == (Camera, Ions, Ions ? ColoredBy : null);

    /// <summary>Whether the view shown can be saved: there is a surface, of the model as it is, that its file is not of.</summary>
    /// <param name="held">Whether a surface is on the tab.</param>
    /// <param name="dated">Whether the model was edited since it was taken.</param>
    /// <returns>True where <b>Save view</b> has something to write, after a save that failed too.</returns>
    public bool CanSave(bool held, bool dated) => held && !dated && !IsSaved;

    /// <summary>Notes where the picture last written was drawn from.</summary>
    /// <param name="camera">Its angles.</param>
    /// <param name="ions">Whether the ions are on it.</param>
    /// <param name="coloredBy">What they are colored by; null for black.</param>
    public void NoteSaved(SurfaceCamera camera, bool ions, FlightColoring? coloredBy = null) => _saved = (camera, ions, ions ? coloredBy : null);

    /// <summary>What the tab says of a surface looked at from somewhere its file is not.</summary>
    public string TurnedSaid => Turned is { } turned
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"turned to {turned.Azimuth:F0} degrees round and {turned.Elevation:F0} of tilt; Save view writes it, a double click goes back")
        : $"the {NameOf(View)} view; Save view writes it";

    /// <summary>How many edits the model has had while the tab has known it.</summary>
    /// <remarks>
    /// <b>Counted rather than flagged, because a draw runs in the background.</b> The tree stays
    /// open while a surface is drawn, and an edit made then dates the picture the draw is about to
    /// show, which a flag on the picture already shown cannot say: there is none yet. A draw notes
    /// the count when it starts and asks <see cref="EditedSince"/> when it ends.
    /// </remarks>
    public int Edits { get; private set; }

    /// <summary>Notes that the model has been edited.</summary>
    public void NoteEdit() => Edits++;

    /// <summary>Whether the model has been edited since a count was taken.</summary>
    /// <param name="count"><see cref="Edits"/> when the draw started.</param>
    /// <returns>True where the picture the draw gives is of an earlier model.</returns>
    public bool EditedSince(int count) => Edits != count;

    /// <summary>What was asked for, or why it cannot be.</summary>
    /// <returns>The request, or null and a sentence saying what is wrong with what was typed.</returns>
    public (SurfaceRequest? Request, string? Problem) Request()
    {
        double? offset = null;

        if (!string.IsNullOrWhiteSpace(Offset))
        {
            if (!double.TryParse(Offset.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mm) || !double.IsFinite(mm))
            {
                return (null, $"The offset is a number of millimeters, or nothing for the middle of the instrument; '{Offset.Trim()}' is not a number.");
            }

            offset = mm;
        }

        return (new SurfaceRequest(
            Plane: Plane == Planes[0] ? null : Plane,
            OffsetMm: offset,
            Height: SurfaceHeight.Parse(Height),
            CycleMean: CycleMean), null);
    }

    /// <summary>The command line that draws a request, as the journal keeps it.</summary>
    /// <param name="modelPath">The model, written as it is to be typed.</param>
    /// <param name="request">What is drawn.</param>
    /// <param name="view">The view.</param>
    /// <param name="width">The picture's width, in pixels.</param>
    /// <param name="height">Its height.</param>
    /// <param name="camera">The angles, where the surface was turned by hand; null for <paramref name="view"/>.</param>
    /// <param name="ions">Whether the ions are drawn on it.</param>
    /// <param name="coloredBy">What they are colored by; null for black.</param>
    /// <returns>The line, every number written so that it reads back to the same double.</returns>
    public static string Command(string modelPath, SurfaceRequest request, string view, int width, int height, SurfaceCamera? camera = null, bool ions = false, FlightColoring? coloredBy = null)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(request);

        return string.Create(CultureInfo.InvariantCulture, $"einzel render surface {modelPath}")
            + (request.Plane is { } plane ? " --plane " + plane : string.Empty)
            + (request.OffsetMm is { } offset ? string.Create(CultureInfo.InvariantCulture, $" --offset-mm {offset:R}") : string.Empty)
            + " --height " + (request.Height == SurfaceHeight.Energy ? "energy" : "potential")
            + (request.CycleMean ? " --cycle-mean" : string.Empty)
            + (ions ? " --ions" + (coloredBy is { } by ? " --color-ions " + FlightColors.Spelling(by) : string.Empty) : string.Empty)
            + string.Create(CultureInfo.InvariantCulture, $" {(camera is { } from ? "--camera " + from.Spelling : "--view " + view)} --width-px {width} --height-px {height}");
    }

    /// <summary>What the tab says about a picture drawn.</summary>
    /// <param name="drawn">What the command drew.</param>
    /// <returns>One line: the plane, what the height is, and what qualifies it.</returns>
    public static string Said(SurfaceOutcome drawn)
    {
        ArgumentNullException.ThrowIfNull(drawn);

        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{drawn.Plane} plane at {drawn.NormalAxisOf()} = {drawn.OffsetMm:G6} mm; height is {drawn.Height} in {drawn.Unit}, from {drawn.Lowest:G4} to {drawn.Highest:G4}")
            + (drawn.CycleMean ? ", averaged over a drive cycle" : drawn.InstantUs is { } at ? string.Create(CultureInfo.InvariantCulture, $", at t = {at:G6} us") : string.Empty)
            + (drawn.IonsDrawn is { } ions
                ? string.Create(CultureInfo.InvariantCulture, $"; {(ions == drawn.IonsFlown ? $"{ions}" : $"{ions} of {drawn.IonsFlown}")} ion{(drawn.IonsFlown == 1 ? string.Empty : "s")} over it")
                : string.Empty);

        if (drawn.Tainted)
        {
            line += " · marked with a hatched band";
        }

        return drawn.WarningCodes.Count > 0
            ? line + ". " + string.Join(" ", drawn.WarningCodes.Select(c => WarningWords.Of(c)?.Says ?? c))
            : line;
    }
}

/// <summary>A small helper for the axis a surface's plane is normal to.</summary>
internal static class SurfaceOutcomeAxis
{
    /// <summary>The axis the plane is normal to: the one of x, y and z that is neither across nor deep.</summary>
    public static string NormalAxisOf(this SurfaceOutcome drawn) =>
        drawn.AcrossAxis != "x" && drawn.DeepAxis != "x" ? "x"
            : drawn.AcrossAxis != "y" && drawn.DeepAxis != "y" ? "y"
            : "z";
}
