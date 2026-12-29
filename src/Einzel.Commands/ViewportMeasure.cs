using System.Globalization;

using Einzel.Core.Geometry;

namespace Einzel.Commands;

/// <summary>One end of a distance measured on the picture.</summary>
/// <param name="PointMm">Where it is, in millimeters.</param>
/// <param name="On">What it is on, in words, or null where there is nothing.</param>
/// <param name="Decimals">How many digits after the point a millimeter is worth at the scale the picture is drawn at.</param>
public sealed record MeasuredPoint((double X, double Y, double Z) PointMm, string? On, int Decimals);

/// <summary>The straight line between two places on the picture.</summary>
/// <param name="From">Where it starts.</param>
/// <param name="To">Where it ends.</param>
public sealed record MeasuredLine(MeasuredPoint From, MeasuredPoint To)
{
    /// <summary>How long it is, in millimeters.</summary>
    public double LengthMm => Math.Sqrt(ByMm.Sum(d => d * d));

    /// <summary>How far it goes along x, y and z, in millimeters.</summary>
    public IReadOnlyList<double> ByMm { get; } =
        [To.PointMm.X - From.PointMm.X, To.PointMm.Y - From.PointMm.Y, To.PointMm.Z - From.PointMm.Z];

    /// <summary>Its length, in words.</summary>
    public string Length => Said(LengthMm) + " mm";

    /// <summary>What it goes between and how far along each axis, in words, a line each.</summary>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Lines() =>
    [
        .. From.On is null && To.On is null ? Array.Empty<string>()
            : From.On == To.On ? [$"Both ends on {From.On}"]
            : [$"From {From.On ?? "open space"} to {To.On ?? "open space"}"],
        $"x {Said(ByMm[0])}, y {Said(ByMm[1])}, z {Said(ByMm[2])} mm",
    ];

    // Rounded first, so that a millionth the other way is not "-0".
    private string Said(double mm) =>
        (Math.Round(mm, Math.Max(From.Decimals, To.Decimals)) + 0.0).ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>Finds the places a distance is measured between, and where the line between them is drawn.</summary>
/// <remarks>
/// <para>
/// <b>An end near the edge of an electrode is put on the edge.</b> A pixel of a whole instrument is a tenth of a millimeter or more, and what
/// is measured is mostly a gap or a bore, so two clicks a pixel out would read 1.9 for the 2 mm somebody declared. The face is where the model
/// declares it (<see cref="ConductorSurface.CornersMm"/>) and not where it is drawn, which for a round rod is a little short of its side.
/// </para>
/// <para>
/// <b>Elsewhere it is the point <see cref="ViewportReading"/> reads</b>: on the metal, on the cut, or on the plane z = 0.
/// </para>
/// </remarks>
public static class ViewportMeasure
{
    /// <summary>How near an edge or the middle of a mark has to be to be taken, in pixels.</summary>
    public const double ReachPx = 7.0;

    /// <summary>The place to measure from at a point of the picture.</summary>
    /// <param name="scene">The scene the picture was composed from.</param>
    /// <param name="hidden">The names left out of that picture.</param>
    /// <param name="picture">The picture, as drawn.</param>
    /// <param name="camera">The camera it is drawn from.</param>
    /// <param name="marks">The matrix its marks are drawn with, which a cut moves in front of its plane.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="xPx">The place, from the left.</param>
    /// <param name="yPx">From the top.</param>
    /// <param name="cut">The plane that picture was cut on, or null.</param>
    /// <returns>The place, or null where the pointer is on no point of the instrument.</returns>
    public static MeasuredPoint? At(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, IReadOnlyList<PictureLayer> picture, ViewportCamera camera, double[] marks,
        double widthPx, double heightPx, double xPx, double yPx, ViewportCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(marks);

        var aspect = widthPx / heightPx;
        var matrix = camera.Matrix(aspect);
        var decimals = ViewportReading.DecimalsFor(matrix);

        if (ViewportMarks.At(scene, picture, matrix, marks, widthPx, heightPx, xPx, yPx) is { } mark
            && Apart(marks, widthPx, heightPx, (mark.PointMm[0], mark.PointMm[1], mark.PointMm[2]), xPx, yPx) <= ReachPx)
        {
            return new MeasuredPoint(
                (mark.PointMm[0], mark.PointMm[1], mark.PointMm[2]), "the " + char.ToLowerInvariant(mark.Title[0]) + mark.Title[1..], decimals);
        }

        (PickedPoint Picked, ElectrodeHolding? Metal) Look(double x, double y)
        {
            var (clipX, clipY) = ((2.0 * x / widthPx) - 1.0, 1.0 - (2.0 * y / heightPx));
            var picked = ViewportReading.Picked(picture, camera, aspect, clipX, clipY);

            return (picked, ViewportElectrodes.At(scene, hidden, picked, cut));
        }

        var here = Look(xPx, yPx);

        // Just off an electrode is meant for its edge as much as just on it is.
        var beside = here.Metal is not null ? [here]
            : Enumerable.Range(0, 8).Select(i => Look(
                xPx + (0.6 * ReachPx * Math.Cos(0.25 * Math.PI * i)), yPx + (0.6 * ReachPx * Math.Sin(0.25 * Math.PI * i))));

        var shown = ViewportPicture.Shown(scene, hidden);

        // Under the pointer, as deep as a point beside it: what is taken from beside is which electrode and how far away.
        (double X, double Y, double Z) Under((double X, double Y, double Z) p) => ViewportPick.Unproject(
            matrix, (2.0 * xPx / widthPx) - 1.0, 1.0 - (2.0 * yPx / heightPx), (matrix[2] * p.X) + (matrix[6] * p.Y) + (matrix[10] * p.Z) + matrix[14]);

        // A copy across a mirror and the pieces of a board carry one name, and each has edges of its own.
        var edges = beside.Where(b => b.Metal is not null).Select(b => (b.Metal!.Name, Edge: OnEdge(
            shown.Where(s => s.Holding is { } h && h.Name == b.Metal.Name && h.Element == b.Metal.Element),
            Under(b.Picked.PointMm), matrix, widthPx, heightPx, xPx, yPx))).Where(e => e.Edge is not null).ToList();

        if (edges.Count > 0)
        {
            var (name, edge) = edges.MinBy(e => Apart(matrix, widthPx, heightPx, e.Edge!.Value.At, xPx, yPx));

            return new MeasuredPoint(edge!.Value.At, name, decimals);
        }

        if (here.Metal is { } on)
        {
            return new MeasuredPoint(here.Picked.PointMm, on.Name, decimals);
        }

        if (ViewportReading.Where(here.Picked, null, matrix, (2.0 * xPx / widthPx) - 1.0, 1.0 - (2.0 * yPx / heightPx), cut) is not { } open)
        {
            return null;
        }

        // A cross-section looked at end on has its metal drawn as outlines, which nothing can be picked by.
        return OnEdge(shown.Where(s => s.RimsMm.Count > 0), open, matrix, widthPx, heightPx, xPx, yPx) is { } outline
            ? new MeasuredPoint(outline.At, outline.Name, decimals)
            : new MeasuredPoint(
                open, scene.Probe?.At(0, new Vec3(open.X, open.Y, open.Z), 0.0) is { Status: ProbeStatus.InsideConductor } inside ? inside.Conductor : null, decimals);
    }

    /// <summary>Where a place is on the picture.</summary>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="point">The place, in millimeters.</param>
    /// <returns>Pixels from the left and from the top.</returns>
    public static (double X, double Y) Pixel(IReadOnlyList<double> matrix, double widthPx, double heightPx, (double X, double Y, double Z) point)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        return (
            0.5 * widthPx * (1.0 + (matrix[0] * point.X) + (matrix[4] * point.Y) + (matrix[8] * point.Z) + matrix[12]),
            0.5 * heightPx * (1.0 - (matrix[1] * point.X) - (matrix[5] * point.Y) - (matrix[9] * point.Z) - matrix[13]));
    }

    /// <summary>The point of the surfaces' edges nearest to a place on the picture, or null where none is within reach.</summary>
    private static (string Name, (double X, double Y, double Z) At)? OnEdge(
        IEnumerable<ConductorSurface> surfaces, (double X, double Y, double Z) point, double[] matrix, double widthPx, double heightPx, double xPx, double yPx)
    {
        (double Px, string Name, (double, double, double) At)? best = null;

        double Off(double[] at) => Apart(matrix, widthPx, heightPx, (at[0], at[1], at[2]), xPx, yPx);

        foreach (var surface in surfaces)
        {
            double[] at = [point.X, point.Y, point.Z];
            var moved = false;

            // One of each pair, the nearer: both sides of a thin plate may be within reach.
            foreach (var pair in Faces(surface))
            {
                var to = pair.Select(move => move(at)).MinBy(Off)!;

                if (Off(to) <= ReachPx)
                {
                    (at, moved) = (to, true);
                }
            }

            if (!moved && OnRim(surface, at) is { } rim && Off(rim) <= ReachPx)
            {
                (at, moved) = (rim, true);
            }

            if (moved && (best is null || Off(at) < best.Value.Px))
            {
                best = (Off(at), surface.Name, (at[0], at[1], at[2]));
            }
        }

        return best is { } found ? (found.Name, found.At) : null;
    }

    /// <summary>The nearest point of a cross-section's outline, at the depth asked about.</summary>
    private static double[]? OnRim(ConductorSurface surface, double[] at)
    {
        (double Square, double[] At)? best = null;

        foreach (var rim in surface.RimsMm)
        {
            for (var i = 3; i + 2 < rim.Count; i += 3)
            {
                var (dx, dy) = (rim[i] - rim[i - 3], rim[i + 1] - rim[i - 2]);
                var square = (dx * dx) + (dy * dy);
                var part = square > 0.0 ? Math.Clamp((((at[0] - rim[i - 3]) * dx) + ((at[1] - rim[i - 2]) * dy)) / square, 0.0, 1.0) : 0.0;
                double[] to = [rim[i - 3] + (part * dx), rim[i - 2] + (part * dy), at[2]];
                var off = Math.Pow(to[0] - at[0], 2) + Math.Pow(to[1] - at[1], 2);

                if (best is null || off < best.Value.Square)
                {
                    best = (off, to);
                }
            }
        }

        return best?.At;
    }

    /// <summary>For each pair of opposite faces of a surface that stand square to an axis, what putting a point on either makes of the point.</summary>
    private static IEnumerable<Func<double[], double[]>[]> Faces(ConductorSurface surface)
    {
        // A printed board has no faces, and its outline is found as any other is.
        if (surface.CornersMm is not var (low, high))
        {
            yield break;
        }

        // How deep a cross-section is drawn is the picture's own choice, so its ends are not faces.
        for (var a = 0; a < (surface.Ring ? 1 : low.Length); a++)
        {
            yield return [Onto(surface, a, low[a], end: false), Onto(surface, a, high[a], end: true)];
        }

        if (surface.Ring)
        {
            // One that reaches the axis has no bore.
            yield return [.. new[] { low[1], high[1] }.Where(r => r > 0.0).Select<double, Func<double[], double[]>>(r => p =>
            {
                var from = Math.Sqrt((p[1] * p[1]) + (p[2] * p[2]));

                return from > 0.0 ? [p[0], p[1] * r / from, p[2] * r / from] : p;
            })];
        }
    }

    /// <summary>Puts a point onto a face, and not only level with it: the side of a round rod touches its box along a line.</summary>
    /// <remarks>
    /// The electrode's own distance says whether level with it is on it. The drawing is asked only where it is not, since the corners of a volume are
    /// drawn cut off by up to a cell of its mesh.
    /// </remarks>
    private static Func<double[], double[]> Onto(ConductorSurface surface, int axis, double face, bool end)
    {
        var vertices = surface.VerticesMm;
        var drawn = end ? double.MinValue : double.MaxValue;

        for (var i = axis; i < vertices.Count; i += 3)
        {
            drawn = end ? Math.Max(drawn, vertices[i]) : Math.Min(drawn, vertices[i]);
        }

        double[] low = [double.MaxValue, double.MaxValue, double.MaxValue];
        double[] high = [double.MinValue, double.MinValue, double.MinValue];
        var near = 1e-6 * (1.0 + Math.Abs(face));

        for (var i = 0; i + 2 < vertices.Count; i += 3)
        {
            for (var a = 0; a < 3 && Math.Abs(vertices[i + axis] - drawn) <= near; a++)
            {
                low[a] = Math.Min(low[a], vertices[i + a]);
                high[a] = Math.Max(high[a], vertices[i + a]);
            }
        }

        // Where the side is curved the drawing falls short of it, between two vertices: its middle is where it touches.
        for (var a = 0; a < 3 && Math.Abs(drawn - face) > near; a++)
        {
            if (a < 2 || surface.RimsMm.Count == 0)
            {
                low[a] = high[a] = 0.5 * (low[a] + high[a]);
            }
        }

        return p =>
        {
            double[] to = [.. p];
            to[axis] = face;

            // Inside only where the metal runs on past the box it is solved in, whose edge is then its face.
            if (surface.Ring || surface.OffMm?.Invoke(to[0], to[1], to[2]) <= near)
            {
                return to;
            }

            to = [.. p.Select((v, i) => Math.Clamp(v, low[i], high[i]))];
            to[axis] = face;
            return to;
        };
    }

    private static double Apart(double[] matrix, double widthPx, double heightPx, (double X, double Y, double Z) point, double xPx, double yPx)
    {
        var (x, y) = Pixel(matrix, widthPx, heightPx, point);

        return Math.Sqrt(((x - xPx) * (x - xPx)) + ((y - yPx) * (y - yPx)));
    }
}
