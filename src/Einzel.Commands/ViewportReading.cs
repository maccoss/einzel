using System.Globalization;

using Einzel.Core.Geometry;

namespace Einzel.Commands;

/// <summary>What is at the place in the picture somebody points at.</summary>
/// <param name="PointMm">The place, in millimeters.</param>
/// <param name="Electrode">The electrode there and what it holds, or null where there is none.</param>
/// <param name="PotentialVolts">The potential; null in metal.</param>
/// <param name="StrengthVPerM">The strength of the electric field; null in metal.</param>
/// <param name="AtStart">Whether the field varies in time, so that this is its start and not what is always there.</param>
/// <remarks>
/// <para>
/// <b>A place on a screen is a line through the instrument</b>, and a reading needs a point of it.
/// It is taken where something drawn says which: the metal pointed at, the plane the instrument is
/// cut on, or - with neither - the plane through z = 0 that the lines of equal potential are drawn on.
/// Seen edge on, that plane says nothing about where along it the pointer is, and there is no reading.
/// </para>
/// <para>
/// The numbers are <c>einzel probe --at-mm</c>'s for the same point, from the field the scene was
/// drawn from, so nothing is solved.
/// </para>
/// </remarks>
public sealed record ViewportReading(
    (double X, double Y, double Z) PointMm,
    ElectrodeHolding? Electrode,
    double? PotentialVolts,
    double? StrengthVPerM,
    bool AtStart)
{
    /// <summary>The least the z = 0 plane may be turned to the viewer and still be read, as the sine of the angle: about six degrees.</summary>
    private const double EdgeOn = 0.1;

    /// <summary>How many digits after the point a coordinate is worth at the scale the picture is drawn at.</summary>
    public int Decimals { get; init; } = 3;

    /// <summary>The place, in words.</summary>
    public string Place => string.Create(
        CultureInfo.InvariantCulture,
        $"x {Coordinate(PointMm.X)}, y {Coordinate(PointMm.Y)}, z {Coordinate(PointMm.Z)} mm");

    /// <summary>What is there, in words.</summary>
    public string What => Electrode is { } metal
        ? $"{metal.Name}: {metal.Lines()[0]}"
        : string.Create(CultureInfo.InvariantCulture, $"{PotentialVolts + 0.0:G5} V, {(StrengthVPerM ?? 0.0) * 1e-3:G4} V/mm")
            + (AtStart ? " at the start" : string.Empty);

    /// <summary>Reads the instrument at a place on the screen.</summary>
    /// <param name="scene">The scene the picture was composed from.</param>
    /// <param name="hidden">The names left out of that picture.</param>
    /// <param name="picture">The picture, as drawn.</param>
    /// <param name="camera">The camera it is drawn from.</param>
    /// <param name="aspect">Viewport width over height.</param>
    /// <param name="clipX">The place across, in clip coordinates.</param>
    /// <param name="clipY">The place up.</param>
    /// <param name="cut">The plane that picture was cut on, or null.</param>
    /// <returns>What is there, or null where the place is not a point of the instrument.</returns>
    /// <exception cref="ArgumentNullException">An argument other than the optional ones is null.</exception>
    public static ViewportReading? At(
        ViewportOutcome scene,
        IReadOnlySet<string>? hidden,
        IReadOnlyList<PictureLayer> picture,
        ViewportCamera camera,
        double aspect,
        double clipX,
        double clipY,
        ViewportCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(camera);

        if (scene.Probe is not { } probe)
        {
            return null;
        }

        var picked = Picked(picture, camera, aspect, clipX, clipY);
        var matrix = camera.Matrix(aspect);
        var metal = ViewportElectrodes.At(scene, hidden, picked, cut);

        if (Where(picked, metal, matrix, clipX, clipY, cut) is not { } point)
        {
            return null;
        }

        var sample = metal is null ? probe.At(0, new Vec3(point.X, point.Y, point.Z), 0.0) : null;

        // A cross-section seen along the direction it repeats in has its metal drawn as outlines,
        // which the line of sight goes between and the field does not.
        if (sample is { Status: ProbeStatus.InsideConductor })
        {
            metal = ViewportElectrodes.Of(scene).FirstOrDefault(h => h.Name == sample.Conductor);
        }

        if (metal is null && sample is not { Status: ProbeStatus.Ok, PotentialV: not null })
        {
            // Beside everything that is solved, or where the field gives no answer.
            return null;
        }

        return new ViewportReading(
            point, metal, metal is null ? sample!.PotentialV : null, metal is null ? sample!.FieldMagnitudeVPerM : null, probe.TimeVarying)
        {
            Decimals = DecimalsFor(matrix),
        };
    }

    /// <summary>What is under a place, of what can be pointed at: the ions are drawn over what is being read, and a packet is translucent.</summary>
    internal static PickedPoint Picked(IReadOnlyList<PictureLayer> picture, ViewportCamera camera, double aspect, double clipX, double clipY) =>
        camera.Pick([.. picture.Where(l => l.Name is "conductors" or "cut")], aspect, clipX, clipY);

    /// <summary>The point of the instrument a place on the screen stands for, or null where it stands for none.</summary>
    internal static (double X, double Y, double Z)? Where(
        PickedPoint picked, ElectrodeHolding? metal, double[] matrix, double clipX, double clipY, ViewportCut? cut) =>
        metal is not null || picked is { OnSurface: true, Layer: "cut" } ? picked.PointMm
            : cut is null && !picked.OnSurface ? OnDrawnPlane(matrix, clipX, clipY)
            : null;

    /// <summary>Where the line of sight through a place meets the plane the lines of equal potential are drawn on.</summary>
    internal static (double X, double Y, double Z)? OnDrawnPlane(double[] matrix, double clipX, double clipY)
    {
        var near = ViewportPick.Unproject(matrix, clipX, clipY, 0.0);
        var far = ViewportPick.Unproject(matrix, clipX, clipY, 1.0);
        var (dx, dy, dz) = (far.X - near.X, far.Y - near.Y, far.Z - near.Z);

        if (!(Math.Abs(dz) > EdgeOn * Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz))))
        {
            return null;
        }

        var along = -near.Z / dz;

        return (near.X + (along * dx), near.Y + (along * dy), 0.0);
    }

    /// <summary>Enough digits to tell a place from its neighbor a pixel away, and no more.</summary>
    internal static int DecimalsFor(double[] matrix)
    {
        // The length of the matrix's second row is clip units a millimeter, and a window is some
        // thousand pixels across two of them.
        var perMm = Math.Sqrt((matrix[1] * matrix[1]) + (matrix[5] * matrix[5]) + (matrix[9] * matrix[9]));

        return perMm > 0.0 ? Math.Clamp((int)Math.Ceiling(Math.Log10(500.0 * perMm)), 0, 6) : 3;
    }

    // A place that rounds to zero from below is zero, and not minus it.
    private string Coordinate(double value) =>
        (Math.Round(value, Decimals) + 0.0).ToString("F" + Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
