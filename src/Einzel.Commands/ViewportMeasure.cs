using System.Globalization;

using Einzel.Core.Geometry;
using Einzel.Core.Model;

namespace Einzel.Commands;

/// <summary>One end of a distance measured on the picture.</summary>
/// <param name="PointMm">Where it is, in millimeters.</param>
/// <param name="On">What it is on, in words, or null where there is nothing.</param>
/// <param name="Decimals">How many digits after the point a millimeter is worth at the scale the picture is drawn at.</param>
public sealed record MeasuredPoint((double X, double Y, double Z) PointMm, string? On, int Decimals)
{
    /// <summary>The axes, of "xyz", along which it is where the model declares something and not where a hand clicked.</summary>
    public string Exact { get; init; } = string.Empty;
}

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
    /// <remarks>
    /// Between two declared places as declared, whatever a pixel is worth. A step the other way that is less than the picture shows is left out, as it is
    /// from <see cref="Lines"/>: nobody clicks twice at one height.
    /// </remarks>
    public string Length => AsDeclared
        ? Text(Math.Sqrt(Enumerable.Range(0, 3).Sum(a => Rounded(a) * Rounded(a))), Declared)
        : Text(LengthMm, Decimals);

    /// <summary>What it goes between and how far along each axis, in words, a line each.</summary>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Lines() =>
    [
        .. From.On is null && To.On is null ? Array.Empty<string>()
            : From.On == To.On ? [$"Both ends on {From.On}"]
            : [$"From {From.On ?? "open space"} to {To.On ?? "open space"}"],
        $"x {Said(0)}, y {Said(1)}, z {Said(2)} mm",
    ];

    /// <summary>It for a saved picture, which writes the same length.</summary>
    /// <returns>The distance.</returns>
    public MeasuredSpan Span()
    {
        // As far as a millionth of a micron, which is no less than a picture shows and can be read in a command line.
        static double Short(double mm) => double.Parse(mm.ToString("0.#########", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + 0.0;

        // A step left out of the length is left out of the line too.
        double Along(int axis, double from, double to) => Short(AsDeclared && Rounded(axis) == 0.0 ? from : to);
        var (from, to) = (From.PointMm, To.PointMm);

        return new MeasuredSpan(
            (Short(from.X), Short(from.Y), Short(from.Z)), (Along(0, from.X, to.X), Along(1, from.Y, to.Y), Along(2, from.Z, to.Z)), AsDeclared ? Declared : Decimals);
    }

    // What a declared length is shown to, in digits after the point.
    private const int Declared = MeasuredSpan.MostDigits;

    private bool AsDeclared => Enumerable.Range(0, 3).All(a => Exactly(a) || Rounded(a) == 0.0);

    // The coarser of the two: turned and enlarged between the clicks, the line is no better than its worse end.
    private int Decimals => Math.Min(From.Decimals, To.Decimals);

    private bool Exactly(int axis) => From.Exact.Contains("xyz"[axis], StringComparison.Ordinal) && To.Exact.Contains("xyz"[axis], StringComparison.Ordinal);

    // Rounded first, so that a millionth the other way is not "-0".
    private double Rounded(int axis) => Math.Round(ByMm[axis], Exactly(axis) ? Declared : Decimals, MidpointRounding.AwayFromZero) + 0.0;

    private string Said(int axis) => Rounded(axis).ToString("0.######", CultureInfo.InvariantCulture);

    internal static string Text(double mm, int decimals) =>
        Math.Round(mm, decimals, MidpointRounding.AwayFromZero).ToString("0.######", CultureInfo.InvariantCulture) + " mm";
}

/// <summary>Finds the places a distance is measured between, and where the line between them is drawn.</summary>
/// <remarks>
/// <para>
/// <b>An end near the edge of an electrode is put on the edge.</b> A pixel of a whole instrument is a tenth of a millimeter or more, and what
/// is measured is mostly a gap or a bore, so two clicks a pixel out would read 1.9 for the 2 mm somebody declared. The face is where the model
/// declares it (<see cref="ConductorSurface.CornersMm"/>) and not where it is drawn, which for a round rod is a little short of its side.
/// The edge of a hole is where its wall meets the electrode's surface, and the sides of a box that is turned are its own.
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

        // Its middle, whether or not a line of it runs there: a detector with a radius is drawn as a circle.
        var shows = ViewportMarks.Seen(picture, matrix, aspect);

        if (ViewportMarks.Of(scene)
            .Select(m => (Mark: m, At: (X: m.PointMm[0], Y: m.PointMm[1], Z: m.PointMm[2])))
            .Select(m => (m.Mark, m.At, Px: Apart(marks, widthPx, heightPx, m.At, xPx, yPx)))
            .Where(m => m.Px <= ReachPx)
            .OrderBy(m => m.Px)
            .FirstOrDefault(m => shows(ViewportMarks.Clip(marks, m.At.X, m.At.Y, m.At.Z))) is { Mark: { } mark } taken)
        {
            return new MeasuredPoint(taken.At, "the " + char.ToLowerInvariant(mark.Title[0]) + mark.Title[1..], decimals) { Exact = "xyz" };
        }

        var index = ScreenIndex.Of(picture, matrix);

        (PickedPoint? Picked, ElectrodeHolding? Metal) Seen(double x, double y)
        {
            var (clipX, clipY) = ((2.0 * x / widthPx) - 1.0, 1.0 - (2.0 * y / heightPx));
            var picked = index.At(clipX, clipY, out var known);

            return known && picked is null ? (null, null) : Looked(picked ?? ViewportReading.Picked(picture, camera, aspect, clipX, clipY));
        }

        (PickedPoint Picked, ElectrodeHolding? Metal) Looked(PickedPoint picked) => (picked, ViewportElectrodes.At(scene, hidden, picked, cut));

        // Where nothing is under the pointer its depth is wanted too, and only the whole picture says that.
        var here = Seen(xPx, yPx) is { Picked: { } under } on ? (Picked: under, on.Metal) : Looked(ViewportReading.Picked(
            picture, camera, aspect, (2.0 * xPx / widthPx) - 1.0, 1.0 - (2.0 * yPx / heightPx)));

        // Just off an electrode is meant for its edge as much as just on it is.
        // So is just inside a hole, where the metal under the pointer is whatever stands behind it.
        double Deepness((double X, double Y, double Z) p) => (matrix[2] * p.X) + (matrix[6] * p.Y) + (matrix[10] * p.Z);

        var behind = here.Metal is null ? double.PositiveInfinity : Deepness(here.Picked.PointMm) - 1e-3;

        List<(PickedPoint Picked, ElectrodeHolding? Metal)> Round(double px) =>
        [
            .. Enumerable.Range(0, 8)
                .Select(i => Seen(xPx + (px * Math.Cos(0.25 * Math.PI * i)), yPx + (px * Math.Sin(0.25 * Math.PI * i))))
                .Where(b => b.Metal is not null && b.Metal.Name != here.Metal?.Name && Deepness(b.Picked!.PointMm) < behind)
                .Select(b => (b.Picked!, b.Metal)),
        ];

        // Farther out where the nearer look finds none: a corner of a volume electrode is drawn cut off by up to a cell of its mesh.
        var beside = Round(0.6 * ReachPx) is { Count: > 0 } near ? near : Round(ReachPx);

        beside.Add(here);

        var shown = ViewportPicture.Shown(scene, hidden);

        // Under the pointer, as deep as a point beside it: what is taken from beside is which electrode and how far away. On a cut it is where the pointer meets the plane.
        (double X, double Y, double Z) Under(PickedPoint beside)
        {
            (double X, double Y, double Z) Deep(double depth) => ViewportPick.Unproject(matrix, (2.0 * xPx / widthPx) - 1.0, 1.0 - (2.0 * yPx / heightPx), depth);

            var p = beside.PointMm;
            var depth = (matrix[2] * p.X) + (matrix[6] * p.Y) + (matrix[10] * p.Z) + matrix[14];

            if (On(beside) is not { } plane)
            {
                return Deep(depth);
            }

            var (a, b) = (Deep(depth), Deep(depth + 1.0));
            var (from, by) = (plane.On(a.X, a.Y, a.Z), plane.On(b.X, b.Y, b.Z) - plane.On(a.X, a.Y, a.Z));

            return by == 0.0 ? p : Deep(depth + ((plane.Level - from) / by));
        }

        // The plane a point is on, which an edge taken from there must be on too.
        ViewportCut? On(PickedPoint p) => p is { OnSurface: true, Layer: "cut" } ? cut : null;

        var view = new Look(matrix, widthPx, heightPx, xPx, yPx);

        // Whether a place can be seen. A hole is drawn a little larger than it is, and so never hides its own edge.
        bool InSight((double X, double Y, double Z) at)
        {
            var (x, y) = Pixel(matrix, widthPx, heightPx, at);
            var there = Seen(x, y);

            return there.Metal is null || Deepness(there.Picked!.PointMm) > Deepness(at) - 1e-3;
        }

        // A copy across a mirror and the pieces of a board carry one name, and each has edges of its own.
        var edges = beside.Where(b => b.Metal is not null).Select(b => (b.Metal!.Name, Edge: OnEdge(
            shown.Where(s => s.Holding is { } h && h.Name == b.Metal.Name && h.Element == b.Metal.Element),
            Under(b.Picked), b.Picked.PointMm, view, On(b.Picked), InSight))).Where(e => e.Edge is not null).ToList();

        if (edges.Count > 0)
        {
            // An edge before the face the pointer is on, which is no distance away.
            var (name, edge) = edges.OrderByDescending(e => e.Edge!.Value.Edge).ThenBy(e => view.Off(e.Edge!.Value.At)).First();

            return new MeasuredPoint(edge!.Value.At, name, decimals) { Exact = edge.Value.Exact };
        }

        if (here.Metal is { } metal)
        {
            return new MeasuredPoint(here.Picked.PointMm, metal.Name, decimals);
        }

        if (ViewportReading.Where(here.Picked, null, matrix, (2.0 * xPx / widthPx) - 1.0, 1.0 - (2.0 * yPx / heightPx), cut) is not { } open)
        {
            return null;
        }

        // A cross-section looked at end on has its metal drawn as outlines, which nothing can be picked by.
        return OnEdge(shown.Where(s => s.RimsMm.Count > 0), open, open, view, On(here.Picked), InSight) is { } outline
            ? new MeasuredPoint(outline.At, outline.Name, decimals) { Exact = outline.Exact }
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

    /// <summary>A place on a picture, and how far from it others are.</summary>
    private readonly record struct Look(double[] Matrix, double WidthPx, double HeightPx, double XPx, double YPx)
    {
        /// <summary>How many pixels a millimeter is, across the line of sight.</summary>
        public double PxPerMm => 0.5 * HeightPx * Math.Sqrt((Matrix[1] * Matrix[1]) + (Matrix[5] * Matrix[5]) + (Matrix[9] * Matrix[9]));

        /// <summary>The same view of places given on other axes.</summary>
        public Look Through(Func<(double X, double Y, double Z), (double X, double Y, double Z)> back)
        {
            var m = Matrix;
            double[] Seen((double X, double Y, double Z) p) =>
                [.. Enumerable.Range(0, 4).Select(row => (m[row] * p.X) + (m[4 + row] * p.Y) + (m[8 + row] * p.Z) + m[12 + row])];

            var start = Seen(back((0.0, 0.0, 0.0)));
            var axes = new[] { (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0) }.SelectMany(a => Seen(back(a)).Zip(start, (v, s) => v - s));

            return this with { Matrix = [.. axes, .. start] };
        }

        /// <summary>The place on the picture as deep as a point is.</summary>
        public (double X, double Y, double Z) Under((double X, double Y, double Z) point) => ViewportPick.Unproject(
            Matrix, (2.0 * XPx / WidthPx) - 1.0, 1.0 - (2.0 * YPx / HeightPx),
            Deep(point));

        /// <summary>How deep a point is in the picture; less is nearer the viewer.</summary>
        public double Deep((double X, double Y, double Z) point) => (Matrix[2] * point.X) + (Matrix[6] * point.Y) + (Matrix[10] * point.Z) + Matrix[14];

        /// <summary>How many pixels from the place a point is drawn.</summary>
        public double Off((double X, double Y, double Z) point) => Apart(Matrix, WidthPx, HeightPx, point, XPx, YPx);

        /// <summary>How much of an axis's length this view shows: one across the line of sight and nothing along it.</summary>
        public double Shows(int axis) =>
            Math.Sqrt(Math.Pow(0.5 * WidthPx * Matrix[4 * axis], 2) + Math.Pow(0.5 * HeightPx * Matrix[(4 * axis) + 1], 2)) / PxPerMm;
    }

    /// <summary>The point of the surfaces' edges nearest to a place on the picture, or null where none is within reach.</summary>
    /// <remarks>
    /// <b>Near on the picture is not near.</b> The two faces of a plate seen square on are at one place there, and so is the image of a lens across a mirror
    /// seen along the axis. The one behind is not asked for where their axis points at the viewer, and of two edges
    /// that look the same the one that is nearer is taken.
    /// </remarks>
    private static (string Name, (double X, double Y, double Z) At, string Exact, bool Edge)? OnEdge(
        IEnumerable<ConductorSurface> surfaces, (double X, double Y, double Z) point, (double X, double Y, double Z) metal, Look view, ViewportCut? plane,
        Func<(double X, double Y, double Z), bool> inSight) => OnEdge(surfaces, point, metal, view, plane, inSight, null);

    /// <param name="surfaces">The surfaces.</param>
    /// <param name="point">The place, on the axes the surfaces are on.</param>
    /// <param name="metal">Where the metal was seen, at the pointer or beside it.</param>
    /// <param name="view">The view of those axes.</param>
    /// <param name="plane">The plane an edge has to be on, or null.</param>
    /// <param name="inSight">Whether a place in the instrument can be seen.</param>
    /// <param name="placed">Where a place on those axes is in the instrument, where they are not its own.</param>
    private static (string Name, (double X, double Y, double Z) At, string Exact, bool Edge)? OnEdge(
        IEnumerable<ConductorSurface> surfaces, (double X, double Y, double Z) point, (double X, double Y, double Z) metal, Look view, ViewportCut? plane,
        Func<(double X, double Y, double Z), bool> inSight, Func<(double X, double Y, double Z), (double X, double Y, double Z)>? placed)
    {
        var found = new List<(double Px, double Mm, string Name, (double X, double Y, double Z) At, string Exact, bool Edge)>();

        bool Stays((double X, double Y, double Z) at) => plane is null || Math.Abs(OffPlane(plane, placed, at)) <= 1e-6 * (1.0 + Math.Abs(plane.Level));

        foreach (var surface in surfaces)
        {
            var (at, exact, moved, edge) = (point, string.Empty, false, false);

            // A turned shape is asked along its own axes, where it is upright, and what is found there is turned back.
            if (surface.Solid is { Shape: not Electrode3DShape.Mesh } solid && solid.TurnedBy(aboutMiddle: true) is { } turn)
            {
                var own = OwnAxes(surface, solid, turn);

                if (OnEdge([own.Surface], own.Into(point), own.Into(metal), view.Through(own.Back), plane, inSight, own.Back) is { } side)
                {
                    found.Add((view.Off(own.Back(side.At)), Far(side.At, own.Into(point)), surface.Name, own.Back(side.At), string.Empty, side.Edge));
                }

                continue;
            }

            // Its faces are asked for as though no hole were cut, and are not taken where one is: slid to the metal beside it, a face would end on the edge of the hole.
            var sides = surface.Solid is { Holes.Count: > 0 } cut ? surface with { OffMm = Distance(surface, cut with { Holes = [] }) } : surface;

            // One of each pair of opposite faces, the nearer: both sides of a thin plate may be within reach.
            if (surface.CornersMm is var (low, high) && surface.OffMm is not null)
            {
                // How deep a cross-section is drawn is the picture's own choice, so its ends are not faces.
                for (var a = 0; a < low.Length; a++)
                {
                    var turned = surface.Ring && a == 1;

                    // Of a pair that points at the viewer only the one in front can be what was clicked, and right there: the drawing is a little short of it.
                    var facing = !turned && view.Shows(a) < 0.1;
                    var reach = facing ? Math.Min(ReachPx, view.Off(at) + 0.5) : ReachPx;
                    var pair = !facing ? [low[a], high[a]] : new[] { view.Matrix[(4 * a) + 2] < 0.0 ? high[a] : low[a] };
                    var declared = Declared(surface, at);
                    var faces = pair
                        .Where(face => !turned || face > 0.0)
                        .Select(face => Onto(sides, declared, a, face))
                        .OfType<double[]>()
                        .Select(to => (To: to, At: Placed(surface, at, to)))
                        .Where(f => view.Off(f.At) <= reach && Stays(f.At) && (ReferenceEquals(sides, surface) || surface.OffMm(f.At.X, f.At.Y, f.At.Z) <= 1e-6))
                        .OrderBy(f => Math.Round(2.0 * view.Off(f.At))).ThenBy(f => Far(f.At, at))
                        .ToList();

                    if (faces.Count > 0)
                    {
                        exact = Known(surface, declared, faces[0], a, exact);
                        (at, moved) = (faces[0].At, true);
                        // Seen from its edge a face is a line, and an edge anywhere along it.
                        edge |= !facing && (view.Shows(a) > 0.995 || !Amid(sides, faces[0].To, a));
                    }
                }
            }

            if (!moved && (OnProfile(surface, at) ?? OnRim(surface, [at.X, at.Y, at.Z])) is { } rim && view.Off((rim[0], rim[1], rim[2])) <= ReachPx && Stays((rim[0], rim[1], rim[2])))
            {
                (at, moved, edge) = ((rim[0], rim[1], rim[2]), true, true);
            }

            // Of an edge of the electrode and one of a hole in it, the nearer; a plate seen from its edge has both on one line, and its own is the one in front.
            // A face alone is where the pointer is on it, and no edge.
            foreach (var (hole, known) in HoleEdges(surface, point, metal, view, plane, placed))
            {
                if (view.Off(hole) <= ReachPx && Stays(hole) && (!edge || view.Off(hole) < view.Off(at) - 0.5)
                    && (plane is not null || inSight(placed?.Invoke(hole) ?? hole)))
                {
                    (at, exact, moved, edge) = (hole, known, true, true);
                }
            }

            if (moved)
            {
                found.Add((view.Off(at), Far(at, point), surface.Name, at, exact, edge));
            }
        }

        return found.Count == 0 ? null
            : found.OrderByDescending(f => f.Edge).ThenBy(f => Math.Round(2.0 * f.Px)).ThenBy(f => f.Mm).Select(f => (f.Name, f.At, f.Exact, f.Edge)).First();
    }

    /// <summary>How far a place is from a cut, along the way the cut faces.</summary>
    private static double OffPlane(
        ViewportCut plane, Func<(double X, double Y, double Z), (double X, double Y, double Z)>? placed, (double X, double Y, double Z) at)
    {
        var (x, y, z) = placed?.Invoke(at) ?? at;

        return plane.On(x, y, z) - plane.Level;
    }

    /// <summary>A turned shape on the axes it is upright on, with the way there and back.</summary>
    private static (ConductorSurface Surface, Func<(double X, double Y, double Z), (double X, double Y, double Z)> Into,
        Func<(double X, double Y, double Z), (double X, double Y, double Z)> Back) OwnAxes(ConductorSurface surface, CompiledElectrode3D solid, TurnAbout turn)
    {
        // A mirror image is the electrode seen across the mirror, so it goes through there both ways.
        double Across(double x) => surface.MirrorMm is { } mirror ? (2.0 * mirror) - x : x;

        (double X, double Y, double Z) Into((double X, double Y, double Z) p)
        {
            var (x, y, z) = turn.Undo(1e-3 * Across(p.X), 1e-3 * p.Y, 1e-3 * p.Z);

            return (1e3 * x, 1e3 * y, 1e3 * z);
        }

        (double X, double Y, double Z) Back((double X, double Y, double Z) p)
        {
            var (x, y, z) = turn.Apply(1e-3 * p.X, 1e-3 * p.Y, 1e-3 * p.Z);

            return (Across(1e3 * x), 1e3 * y, 1e3 * z);
        }

        var upright = solid.Unturned(aboutMiddle: true);
        var (minX, minY, minZ, maxX, maxY, maxZ) = upright.Bounds;

        return (
            surface with
            {
                Solid = upright,
                MirrorMm = null,
                CornersMm = (
                    [1e3 * minX, 1e3 * minY, 1e3 * minZ],
                    [1e3 * maxX, 1e3 * maxY, 1e3 * maxZ]),
                OffMm = (x, y, z) => 1e3 * upright.SignedDistance(1e-3 * x, 1e-3 * y, 1e-3 * z),
            },
            Into,
            Back);
    }

    /// <summary>The nearest place on the edge of each hole in an electrode, with the axes it is known along.</summary>
    /// <remarks>
    /// <b>An edge is where two surfaces meet</b>: the electrode's, or a cut's plane, and the hole's wall. Both are distances the model declares, so the place is
    /// closed in on from the pointer by what each says of how far there is to go. That holds for a hole of any shape in an electrode of any, a bore
    /// through the round side of a rod included. The electrode's own distance then says whether there is an edge there, since another hole may have taken it.
    /// </remarks>
    private static IEnumerable<((double X, double Y, double Z) At, string Exact)> HoleEdges(
        ConductorSurface surface, (double X, double Y, double Z) point, (double X, double Y, double Z) seen, Look view, ViewportCut? plane,
        Func<(double X, double Y, double Z), (double X, double Y, double Z)>? placed)
    {
        if (surface.Solid is not { Holes.Count: > 0 } metal || surface.OffMm is not { } off)
        {
            yield break;
        }

        var whole = metal with { Holes = [] };
        double Across(double x) => surface.MirrorMm is { } mirror ? (2.0 * mirror) - x : x;

        Func<double[], double> To(CompiledElectrode3D of)
        {
            var distance = Distance(surface, of);
            return q => distance(q[0], q[1], q[2]);
        }

        Func<double[], double> face = plane is null ? To(whole) : q => OffPlane(plane, placed, (q[0], q[1], q[2]));

        foreach (var hole in metal.Holes)
        {
            var wall = To(hole);

            // The hole has two ends, and the depth that was asked from is that of whatever metal was beside the pointer: so from the front and the back of the electrode too,
            // and from the metal itself: off the side of the electrode, across a notch in it, there is no telling from the pointer which face the notch ends on.
            List<(double X, double Y, double Z)> ends = plane is null && surface.CornersMm is var (low, high)
                ? [point, view.Under(Corner(low, high, view, true)), view.Under(Corner(low, high, view, false)), seen]
                : [point];

            // The far one may be nearer the pointer and out of sight, and the near one is then the one that was meant: both, the likelier first.
            foreach (var settled in ends.Select(Settled).OfType<double[]>().OrderBy(e => Math.Round(2.0 * view.Off((e[0], e[1], e[2])))).ThenBy(e => view.Deep((e[0], e[1], e[2]))))
            {
                if (Edge(settled) is { } edge)
                {
                    yield return edge;
                }
            }

            // From under the pointer again, as deep as what was found, until it is the place on the edge that looks nearest.
            double[]? Settled((double X, double Y, double Z) from)
            {
                var found = Meeting(face, wall, [from.X, from.Y, from.Z]);

                for (var again = 0; again < 20 && found is not null && plane is null; again++)
                {
                    var last = found;
                    var (x, y, z) = view.Under((found[0], found[1], found[2]));
                    var next = Meeting(face, wall, [x, y, z]);

                    // Each is nearer than the one before, until there is no nearer. One that is not has gone to another part of the edge.
                    if (next is null || !(view.Off((next[0], next[1], next[2])) < view.Off((last[0], last[1], last[2])) - 1e-6))
                    {
                        break;
                    }

                    found = next;
                }

                return found;
            }

            ((double X, double Y, double Z) At, string Exact)? Edge(double[] q)
            {
                // The width of a round hole is between two places on its edge that lie along an axis, and a click is seldom quite at either.
                if (hole is { Shape: Electrode3DShape.Cylinder, TurnedWith: null })
                {
                    double[] middle = [Across(1e3 * hole.CenterX), 1e3 * hole.CenterY, 1e3 * hole.CenterZ];
                    var along = Enumerable.Range(0, 3).Where(a => a != (int)hole.Axis);
                    var widest = along.SelectMany(a => new[] { -1.0, 1.0 }.Select(way => (double[])
                        [.. q.Select((v, i) => i == (int)hole.Axis ? v : i == a ? middle[i] + (way * 1e3 * hole.Radius) : middle[i])]))
                        .Select(w => Meeting(face, wall, w)).OfType<double[]>()
                        .Where(w => view.Off((w[0], w[1], w[2])) <= ReachPx)
                        .MinBy(w => view.Off((w[0], w[1], w[2])));

                    q = widest ?? q;
                }

                if (Math.Abs(off(q[0], q[1], q[2])) > 1e-6)
                {
                    return null;
                }

                // Where the model has a number for it: a face of the electrode's own, a side of the hole, or level with a round one's middle.
                var exact = string.Empty;

                for (var a = 0; a < 3; a++)
                {
                    if (Numbers(whole, a, false).Concat(Numbers(hole, a, true)).Select(v => a == 0 ? Across(v) : v).Where(v => Math.Abs(v - q[a]) < 1e-6).Take(1).ToList() is [var declared])
                    {
                        q[a] = declared;
                        exact += "xyz"[a];
                    }
                }

                return ((q[0], q[1], q[2]), exact);
            }
        }
    }

    /// <summary>The corner of a box nearest the viewer, or farthest.</summary>
    private static (double X, double Y, double Z) Corner(double[] low, double[] high, Look view, bool nearest)
    {
        double Of(int a) => (view.Matrix[(4 * a) + 2] < 0.0) == nearest ? high[a] : low[a];

        return (Of(0), Of(1), Of(2));
    }

    /// <summary>Whether a place on a face of a volume electrode is in the middle of it: flat metal every way, which is no edge however it is looked at.</summary>
    private static bool Amid(ConductorSurface surface, double[] at, int axis)
    {
        const double Step = 1e-3;

        return surface.Solid is not null && Enumerable.Range(0, 3).Where(a => a != axis).All(a => new[] { -Step, Step }.All(by =>
        {
            double[] beside = [.. at];
            beside[a] += by;
            return surface.OffMm!(beside[0], beside[1], beside[2]) <= 1e-7;
        }));
    }

    /// <summary>How far a place is from an electrode, or from its mirror image where the surface is that.</summary>
    private static Func<double, double, double, double> Distance(ConductorSurface surface, CompiledElectrode3D of) =>
        (x, y, z) => 1e3 * of.SignedDistance(1e-3 * (surface.MirrorMm is { } mirror ? (2.0 * mirror) - x : x), 1e-3 * y, 1e-3 * z);

    /// <summary>The places along an axis a shape has a side at, in millimeters, and for a round hole its middle and the ends of its width.</summary>
    private static IEnumerable<double> Numbers(CompiledElectrode3D shape, int axis, bool hole)
    {
        if (shape.TurnedWith is not null)
        {
            return [];
        }

        var middle = new[] { shape.CenterX, shape.CenterY, shape.CenterZ }[axis];

        double[] numbers = shape.Shape switch
        {
            Electrode3DShape.Box when shape.TiltHalfTurns == 0.0 =>
                [new[] { shape.MinX, shape.MinY, shape.MinZ }[axis], new[] { shape.MaxX, shape.MaxY, shape.MaxZ }[axis]],
            Electrode3DShape.Cylinder or Electrode3DShape.Prism when axis == (int)shape.Axis => [shape.Lower, shape.Upper],
            // The flat ends of a swept outline: two of its corners, one after the other, as far along.
            Electrode3DShape.Revolve when axis == (int)shape.Axis =>
                [.. shape.Vertices.Zip([.. shape.Vertices.Skip(1), shape.Vertices[0]]).Where(e => e.First.Y == e.Second.Y).Select(e => middle + e.First.Y).Distinct()],
            Electrode3DShape.Cylinder when hole => [middle, middle - shape.Radius, middle + shape.Radius],
            _ => [],
        };

        return numbers.Select(v => 1e3 * v);
    }

    /// <summary>The place near another where two distances are both nothing, or null where none is found.</summary>
    /// <remarks>Each step is the shortest that would bring both to nothing were they flat, which on flat sides is the only one needed.</remarks>
    private static double[]? Meeting(Func<double[], double> one, Func<double[], double> other, double[] from)
    {
        const double H = 1e-4;
        double[] at = [.. from];

        double[] Slope(Func<double[], double> of) =>
        [
            .. Enumerable.Range(0, 3).Select(a =>
            {
                double[] low = [.. at], high = [.. at];
                (low[a], high[a]) = (at[a] - H, at[a] + H);
                return (of(high) - of(low)) / (2.0 * H);
            }),
        ];

        for (var step = 0; step < 30; step++)
        {
            var (f, g) = (one(at), other(at));

            if (Math.Abs(f) < 1e-9 && Math.Abs(g) < 1e-9)
            {
                return at;
            }

            var (u, v) = (Slope(one), Slope(other));
            var (uu, uv, vv) = (Dot(u, u), Dot(u, v), Dot(v, v));
            var det = (uu * vv) - (uv * uv);

            // The two face one way: the end of a hole beside the face it goes through, where they do not meet.
            if (!(det > 1e-6))
            {
                return null;
            }

            var (p, r) = (((f * vv) - (g * uv)) / det, ((g * uu) - (f * uv)) / det);

            for (var a = 0; a < 3; a++)
            {
                at[a] -= (p * u[a]) + (r * v[a]);
            }
        }

        return null;

        static double Dot(double[] a, double[] b) => (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]);
    }

    /// <summary>A place in the coordinates an electrode is declared in: x and the distance from the axis for one turned about it.</summary>
    private static double[] Declared(ConductorSurface surface, (double X, double Y, double Z) at) =>
        surface.Ring ? [at.X, Math.Sqrt((at.Y * at.Y) + (at.Z * at.Z))] : [at.X, at.Y, at.Z];

    /// <summary>The other way: a place declared, on the same side of the axis as another.</summary>
    private static (double X, double Y, double Z) Placed(ConductorSurface surface, (double X, double Y, double Z) beside, double[] to)
    {
        if (!surface.Ring)
        {
            return (to[0], to[1], to[2]);
        }

        var from = Math.Sqrt((beside.Y * beside.Y) + (beside.Z * beside.Z));

        return from > 0.0 ? (to[0], beside.Y * to[1] / from, beside.Z * to[1] / from) : (to[0], to[1], 0.0);
    }

    /// <summary>The axes a place is known along after a move, of what the move put it at and what was known before.</summary>
    private static string Known(ConductorSurface surface, double[] from, (double[] To, (double X, double Y, double Z) At) moved, int axis, string before)
    {
        bool Put(int a) => a == axis || moved.To[a] != from[a];

        if (!surface.Ring)
        {
            return string.Concat("xyz".Where((c, a) => Put(a) || before.Contains(c, StringComparison.Ordinal)));
        }

        // A distance from the axis is a place along y or z only where the other is nothing.
        return string.Concat("xyz".Where((c, a) => before.Contains(c, StringComparison.Ordinal)
            || (a == 0 ? Put(0) : Put(1) && Math.Abs(a == 1 ? moved.At.Z : moved.At.Y) < 1e-9)));
    }

    /// <summary>The nearest point of the surface of a body turned about the axis, in the plane through the axis a point is in.</summary>
    private static double[]? OnProfile(ConductorSurface surface, (double X, double Y, double Z) at)
    {
        if (!surface.Ring || surface.OffMm is not { } off)
        {
            return null;
        }

        var place = Declared(surface, at);

        // Down the slope of its distance, which is one in one: a step lands on a straight side, and a few on a curved one.
        for (var step = 0; step < 12; step++)
        {
            var d = off(place[0], place[1], 0.0);

            if (Math.Abs(d) < 1e-9)
            {
                break;
            }

            const double H = 1e-5;
            var (gx, gr) = (
                (off(place[0] + H, place[1], 0.0) - off(place[0] - H, place[1], 0.0)) / (2.0 * H),
                (off(place[0], place[1] + H, 0.0) - off(place[0], place[1] - H, 0.0)) / (2.0 * H));
            var square = (gx * gx) + (gr * gr);

            if (!(square > 1e-6))
            {
                return null;
            }

            place = [place[0] - (d * gx / square), Math.Abs(place[1] - (d * gr / square))];
        }

        if (!(Math.Abs(off(place[0], place[1], 0.0)) < 1e-6))
        {
            return null;
        }

        var (x, y, z) = Placed(surface, at, place);

        return [x, y, z];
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

    /// <summary>Puts a place onto a face of the box round an electrode, where the electrode is there: the side of a round rod touches its box along a line.</summary>
    /// <param name="surface">The electrode's surface.</param>
    /// <param name="from">The place, as the electrode is declared: x and the distance from the axis for one turned about it.</param>
    /// <param name="axis">The axis the face is square to.</param>
    /// <param name="face">Where the face is along it.</param>
    /// <returns>The place level with it where that is on the electrode, or slid along the face to where it is; null where that finds none.</returns>
    /// <remarks>
    /// The electrode's own distance is asked and never the drawing, whose corners are cut off by up to a cell of its mesh.
    /// </remarks>
    private static double[]? Onto(ConductorSurface surface, double[] from, int axis, double face)
    {
        var (low, high) = surface.CornersMm!.Value;
        var near = 1e-7 * (1.0 + Math.Abs(face));
        var free = Enumerable.Range(0, low.Length).Where(a => a != axis).ToList();
        double[] level = [.. from.Select((v, a) => a < low.Length ? Math.Clamp(v, low[a], high[a]) : v)];
        level[axis] = face;

        double Off(double[] q) => surface.OffMm!(q[0], q[1], surface.Ring ? 0.0 : q[2]);

        double[] With(double[] q, int a, double value)
        {
            double[] to = [.. q];
            to[a] = value;
            return to;
        }

        // Inside only where the metal runs on past the box it is solved in, whose edge is then its face.
        if (Off(level) <= near)
        {
            return level;
        }

        // Where along one axis it is nearest: its middle, for all that are the same either side, and otherwise closed in on.
        double[] Nearest(double[] q, int a)
        {
            if (Off(With(q, a, 0.5 * (low[a] + high[a]))) <= near)
            {
                return With(q, a, 0.5 * (low[a] + high[a]));
            }

            var (lo, hi) = (low[a], high[a]);

            for (var i = 0; i < 80; i++)
            {
                var (one, two) = (lo + ((hi - lo) / 3.0), hi - ((hi - lo) / 3.0));
                (lo, hi) = Off(With(q, a, one)) <= Off(With(q, a, two)) ? (lo, two) : (one, hi);
            }

            return With(q, a, 0.5 * (lo + hi));
        }

        // One axis at a time, which leaves a place along a rod where it was.
        var slid = new List<double[]>();

        foreach (var a in free)
        {
            var there = Nearest(level, a);

            if (Off(there) > near)
            {
                continue;
            }

            // Back toward where it came from as far as the electrode goes; a curved side has only the one place.
            var (on, off) = (there[a], level[a]);

            for (var i = 0; i < 60; i++)
            {
                var middle = 0.5 * (on + off);
                (on, off) = Off(With(level, a, middle)) <= near ? (middle, off) : (on, middle);
            }

            slid.Add(Math.Abs(on - there[a]) <= 0.02 * (high[a] - low[a]) ? there : With(level, a, on));
        }

        if (slid.Count > 0)
        {
            return slid.MinBy(q => free.Sum(a => Math.Abs(q[a] - level[a])));
        }

        // A ball touches at one point, off along both.
        var tip = level;

        for (var i = 0; i < 3; i++)
        {
            tip = free.Aggregate(tip, Nearest);
        }

        return Off(tip) <= near ? tip : null;
    }

    private static double Far((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));

    private static double Apart(double[] matrix, double widthPx, double heightPx, (double X, double Y, double Z) point, double xPx, double yPx)
    {
        var (x, y) = Pixel(matrix, widthPx, heightPx, point);

        return Math.Sqrt(((x - xPx) * (x - xPx)) + ((y - yPx) * (y - yPx)));
    }
}
