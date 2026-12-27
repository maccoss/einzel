using System.Globalization;

namespace Einzel.Commands;

/// <summary>The angles a potential surface is looked at from.</summary>
/// <param name="Azimuth">Turn about the vertical, in degrees, as a named view's.</param>
/// <param name="Elevation">Tilt, in degrees: minus 90 looks straight down on the surface.</param>
/// <remarks>
/// Two numbers where a still's camera (<see cref="StillCamera"/>) has seven: a surface is always
/// drawn whole, so there is no region to name.
/// </remarks>
public readonly record struct SurfaceCamera(double Azimuth, double Elevation)
{
    /// <summary>The angles as <c>--camera</c> takes them, each number so that it reads back to the same double.</summary>
    public string Spelling => string.Create(CultureInfo.InvariantCulture, $"{Azimuth:R},{Elevation:R}");

    /// <summary>The angles of a named view.</summary>
    /// <param name="view">One of <see cref="SurfaceCommand.Views"/>.</param>
    /// <returns>Its angles.</returns>
    /// <exception cref="KeyNotFoundException">There is no such view.</exception>
    public static SurfaceCamera Of(string view)
    {
        var (azimuth, elevation) = SurfaceCommand.Views[view];

        return new SurfaceCamera(azimuth, elevation);
    }

    /// <summary>Makes a camera from its two numbers.</summary>
    /// <param name="numbers">Azimuth and elevation, in degrees.</param>
    /// <param name="camera">The camera, where they describe one.</param>
    /// <param name="problem">What is wrong with them, where they do not.</param>
    /// <returns>Whether they describe a camera.</returns>
    public static bool TryFrom(IReadOnlyList<double> numbers, out SurfaceCamera camera, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(numbers);

        camera = default;
        problem = null;

        if (numbers.Count != 2 || !double.IsFinite(numbers[0]) || !double.IsFinite(numbers[1]))
        {
            problem = "a surface's camera is two numbers separated by a comma, azimuth and elevation in degrees";
            return false;
        }

        if (Math.Abs(numbers[1]) > 90.0)
        {
            problem = string.Create(
                CultureInfo.InvariantCulture,
                $"the camera's elevation is {numbers[1]:G} degrees, and it is from -90, straight down, to 90");
            return false;
        }

        camera = new SurfaceCamera(numbers[0], numbers[1]);

        return true;
    }

    /// <summary>The camera turned further, stopping at straight down and straight up.</summary>
    /// <param name="azimuth">Degrees about the vertical.</param>
    /// <param name="elevation">Degrees of tilt.</param>
    /// <returns>The new camera, its azimuth from minus 180 to 180.</returns>
    public SurfaceCamera Turned(double azimuth, double elevation) =>
        new(ViewportCamera.Wrap(Azimuth + azimuth), Math.Clamp(Elevation + elevation, -90.0, 90.0));
}
