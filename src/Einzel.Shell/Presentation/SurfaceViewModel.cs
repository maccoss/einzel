using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>What the Surface tab asks <c>einzel render surface</c> for, checked without a window.</summary>
/// <remarks>
/// <para>
/// <b>The picture is the command's, and the tab draws nothing of its own.</b> The potential drawn as
/// height above a plane is composed and rasterized by <see cref="SurfaceCommand"/>, which writes the
/// PNG the command line writes by default, and the tab shows that file. So the tab and the command
/// line cannot disagree about the picture, and the line the journal keeps draws it again.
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
    /// <returns>The line, every number written so that it reads back to the same double.</returns>
    public static string Command(string modelPath, SurfaceRequest request, string view, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(request);

        return string.Create(CultureInfo.InvariantCulture, $"einzel render surface {modelPath}")
            + (request.Plane is { } plane ? " --plane " + plane : string.Empty)
            + (request.OffsetMm is { } offset ? string.Create(CultureInfo.InvariantCulture, $" --offset-mm {offset:R}") : string.Empty)
            + " --height " + (request.Height == SurfaceHeight.Energy ? "energy" : "potential")
            + (request.CycleMean ? " --cycle-mean" : string.Empty)
            + string.Create(CultureInfo.InvariantCulture, $" --view {view} --width-px {width} --height-px {height}");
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
            + (drawn.CycleMean ? ", averaged over a drive cycle" : drawn.InstantUs is { } at ? string.Create(CultureInfo.InvariantCulture, $", at t = {at:G6} us") : string.Empty);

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
