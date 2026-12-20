using System.Globalization;

namespace Einzel.Commands;

/// <summary>
/// A camera as a still can be told it: where it looks from, and the region of the instrument
/// that fills the picture.
/// </summary>
/// <param name="Azimuth">Turn about the vertical, in degrees, as a named view's.</param>
/// <param name="Elevation">Tilt above the horizontal, in degrees.</param>
/// <param name="CenterMm">The point of the model at the middle of the picture, in millimeters.</param>
/// <param name="HalfWidthMm">Half the width of the region shown, in millimeters, across the screen.</param>
/// <param name="HalfHeightMm">Half its height, up the screen.</param>
/// <remarks>
/// <para>
/// <b>Why a still needs one.</b> Amendment 25 asks that what a person does in the window can be
/// written down as a command, and a view turned and zoomed by hand had no such spelling: a still
/// took a named view only, so the picture on the screen could not be made again from the command
/// line or by an agent. This is that spelling. <see cref="ViewportCamera.Still"/> reads it off the
/// window's camera, and <c>einzel render still --camera</c> draws from it.
/// </para>
/// <para>
/// <b>The region shown, and not a zoom and a pan.</b> A zoom and a pan are laid over a frame
/// fitted to one scene, so the same numbers mean another picture after an edit. A center and two
/// half-extents in millimeters mean the same picture of any version of the model. A still of
/// another shape shows the least more that holds the whole region, so nothing that was on the
/// screen is cut off.
/// </para>
/// </remarks>
public sealed record StillCamera(
    double Azimuth,
    double Elevation,
    (double X, double Y, double Z) CenterMm,
    double HalfWidthMm,
    double HalfHeightMm)
{
    /// <summary>How many numbers a spelling has.</summary>
    private const int Count = 7;

    /// <summary>
    /// The camera as <c>--camera</c> takes it: azimuth, elevation, the center's x, y and z, the
    /// half-width and the half-height, separated by commas.
    /// </summary>
    /// <remarks>
    /// Each number round-trips, so a still drawn from the spelling is the window's picture to the
    /// last bit of the matrix, and not to the six figures a person would type.
    /// </remarks>
    public string Spelling => string.Join(
        ",",
        new[] { Azimuth, Elevation, CenterMm.X, CenterMm.Y, CenterMm.Z, HalfWidthMm, HalfHeightMm }
            .Select(n => n.ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>Reads a spelling.</summary>
    /// <param name="text">What was given.</param>
    /// <param name="camera">The camera, where it reads.</param>
    /// <param name="problem">What is wrong with it, where it does not.</param>
    /// <returns>Whether it reads.</returns>
    /// <remarks>
    /// Seven numbers separated by commas, each in the invariant culture, then <see cref="TryFrom"/>.
    /// The command line reads the numbers with its own reader, as it reads every number it is given,
    /// and hands them to <see cref="TryFrom"/>; this is the same for anything else holding a spelling.
    /// </remarks>
    public static bool TryParse(string? text, out StillCamera? camera, out string? problem)
    {
        camera = null;

        var parts = (text ?? string.Empty).Split(',');
        var numbers = new double[parts.Length];

        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
            {
                numbers[i] = double.NaN;
            }
        }

        return TryFrom(numbers, out camera, out problem, parts);
    }

    /// <summary>Makes a camera from its seven numbers, in the order a spelling gives them.</summary>
    /// <param name="numbers">Azimuth, elevation, the center's x, y and z, the half-width and the half-height.</param>
    /// <param name="camera">The camera, where they describe one.</param>
    /// <param name="problem">What is wrong with them, where they do not.</param>
    /// <param name="words">The words the numbers were read from, to quote in a refusal; null to quote the numbers.</param>
    /// <returns>Whether they describe a camera.</returns>
    /// <remarks>
    /// Refused: not seven numbers, a number that is not finite (a word that did not read is not a
    /// number), an elevation past straight up or down, and a region with no width or height. An
    /// azimuth is any angle, as a turn is.
    /// </remarks>
    public static bool TryFrom(
        IReadOnlyList<double> numbers, out StillCamera? camera, out string? problem, IReadOnlyList<string>? words = null)
    {
        ArgumentNullException.ThrowIfNull(numbers);

        camera = null;

        if (numbers.Count != Count)
        {
            problem = $"a camera is {Count} numbers separated by commas - azimuth and elevation in degrees, "
                + $"the center's x, y and z, and the half-width and half-height, in millimeters - and this is {numbers.Count}";
            return false;
        }

        for (var i = 0; i < Count; i++)
        {
            if (!double.IsFinite(numbers[i]))
            {
                var said = words is not null && i < words.Count
                    ? words[i].Trim()
                    : numbers[i].ToString(CultureInfo.InvariantCulture);

                problem = $"the camera's {Names[i]} is '{said}', which is not a finite number";
                return false;
            }
        }

        if (Math.Abs(numbers[1]) > 90.0)
        {
            problem = string.Create(
                CultureInfo.InvariantCulture,
                $"the camera's elevation is {numbers[1]:G} degrees, and it is from -90 to 90");
            return false;
        }

        if (!(numbers[5] > 0.0) || !(numbers[6] > 0.0))
        {
            problem = string.Create(
                CultureInfo.InvariantCulture,
                $"the camera shows a region {2.0 * numbers[5]:G} by {2.0 * numbers[6]:G} mm, and both must be more than nothing");
            return false;
        }

        camera = new StillCamera(numbers[0], numbers[1], (numbers[2], numbers[3], numbers[4]), numbers[5], numbers[6]);
        problem = null;

        return true;
    }

    private static readonly string[] Names =
        ["azimuth", "elevation", "center x", "center y", "center z", "half-width", "half-height"];
}
