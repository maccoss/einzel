using System.Globalization;

namespace Einzel.Commands;

/// <summary>Where ions start, are detected or are recorded, as the picture marks it.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Name">The ion whose own source it is, or the plane's name; null for the model's source and the plane the detector always has.</param>
/// <param name="PointMm">Where, in millimeters.</param>
/// <param name="Direction">The way the ions set off, the way the detector faces, or the way through a recording plane.</param>
/// <param name="RadiusMm">How far a detector reaches from that point, or null where it has no edge.</param>
public sealed record PlacedMark(
    PlaceKind Kind, string? Name, IReadOnlyList<double> PointMm, IReadOnlyList<double> Direction, double? RadiusMm)
{
    /// <summary>The box of a magnet and what is in it; null for anything else.</summary>
    public MagnetMark? Magnet { get; init; }

    /// <summary>What it is called at the head of its card.</summary>
    public string Title => (Kind, Name) switch
    {
        (PlaceKind.Source, null) => "Ion source",
        (PlaceKind.Source, _) => $"Source of {Name}",
        (PlaceKind.Detector, null) => "Detector",
        (PlaceKind.Detector, _) => $"Detector {Name}",
        (PlaceKind.Magnet, _) => char.ToUpperInvariant(Name![0]) + Name[1..],
        // One the window named is "plane 1" already.
        _ => Name!.StartsWith("plane ", StringComparison.Ordinal) ? $"Recording {Name}" : $"Recording plane {Name}",
    };

    /// <summary>The axes moving it along changes anything: all of them, or for a plane with no edge those it does not lie along.</summary>
    public string Axes => Kind is PlaceKind.Source or PlaceKind.Magnet || RadiusMm is not null
        ? "xyz"
        : string.Concat("xyz".Where((_, a) => Math.Abs(Direction[a]) > 1e-9));

    /// <summary>What it is and where, a line each, for a window and a terminal alike.</summary>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Lines()
    {
        var at = string.Create(CultureInfo.InvariantCulture, $"x {PointMm[0] + 0.0:0.###}, y {PointMm[1] + 0.0:0.###}, z {PointMm[2] + 0.0:0.###} mm");

        return Kind switch
        {
            PlaceKind.Magnet when Magnet is { } magnet => Lines(magnet),
            PlaceKind.Source => [$"Ions start at {at}, heading {Heading}."],
            PlaceKind.Detector =>
            [
                $"At {at}, facing {Heading}. A flight ends here.",
                RadiusMm is { } radius
                    ? string.Create(CultureInfo.InvariantCulture, $"It reaches {radius:0.###} mm from there. An ion that passes farther out has missed it.")
                    : "It has no edge, so an ion that reaches it anywhere has arrived.",
            ],
            _ => [$"At {at}. Each ion is recorded as it crosses, and flies on. The way through is {Heading}."],
        };
    }

    private List<string> Lines(MagnetMark magnet)
    {
        static string Said(double v) => (v + 0.0).ToString("0.###", CultureInfo.InvariantCulture);

        var strength = magnet.Tesla.ToString("G4", CultureInfo.InvariantCulture);
        var box = string.Join(", ", Enumerable.Range(0, 3).Select(a => $"{"xyz"[a]} {Said(magnet.LowMm[a])} to {Said(magnet.HighMm[a])}")) + " mm";
        var lines = new List<string>
        {
            magnet.Direction is not null ? $"{strength} T, {Heading}, in the box {box}, and none outside it."
                : !magnet.FromFile ? $"It has no strength yet. Its box is {box}."
                : $"Read from a file, up to {strength} T, in the box {box}.",
        };

        if (magnet.TurnRadiusMm is { } radius)
        {
            lines.Add($"An ion that enters it square to the field, as fast as it was launched, goes round in a circle of {radius.ToString("G4", CultureInfo.InvariantCulture)} mm radius.");
        }

        return lines;
    }

    /// <summary>Whether another is the same thing, wherever it stands.</summary>
    /// <param name="other">The other, or null.</param>
    /// <returns>True where they are.</returns>
    public bool Same(PlacedMark? other) => other is not null && other.Kind == Kind && other.Name == Name;

    /// <summary>The way it points, in words where that is along an axis.</summary>
    public string Heading => Enumerable.Range(0, 3).Where(a => Math.Abs(Direction[a]) > 1e-9).ToList() is [var one]
        ? $"along {(Direction[one] < 0.0 ? "-" : string.Empty)}{"xyz"[one]}"
        : string.Create(CultureInfo.InvariantCulture, $"({Direction[0] + 0.0:0.###}, {Direction[1] + 0.0:0.###}, {Direction[2] + 0.0:0.###})");
}

/// <summary>Finds, outlines and drags the marks of a picture that stand for a source, a detector or a recording plane.</summary>
/// <remarks>
/// Taken hold of by its lines and not by the area inside them: a detector's circle may be the widest thing in the picture, and the
/// electrodes seen through it are clicked far more often. One axis at a time and in round steps, as an electrode goes (<see cref="ElectrodeDrag"/>).
/// </remarks>
public static class ViewportMarks
{
    /// <summary>How near a line of a mark the pointer has to be, in pixels.</summary>
    public const double ReachPx = 6.0;

    /// <summary>Everything a picture marks.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <returns>The marks, in the order drawn.</returns>
    public static IReadOnlyList<PlacedMark> Of(ViewportOutcome scene) => [.. ViewportPicture.Marks(scene).Select(m => m.Mark)];

    /// <summary>The mark at a place on the picture.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="picture">Its layers, as drawn, for what metal is in front.</param>
    /// <param name="camera">The matrix the picture is drawn with.</param>
    /// <param name="marks">The matrix its marks are drawn with, which a cut moves in front of its plane.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="xPx">The place, from the left.</param>
    /// <param name="yPx">From the top.</param>
    /// <param name="after">One already selected, which another within reach comes after: two may stand at one place.</param>
    /// <returns>The nearest within reach that can be seen there, or the next farther one than that selected and then the nearest again; null for none.</returns>
    public static PlacedMark? At(
        ViewportOutcome scene, IReadOnlyList<PictureLayer> picture, double[] camera, double[] marks,
        double widthPx, double heightPx, double xPx, double yPx, PlacedMark? after = null)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(marks);

        var near = ViewportPicture.Marks(scene)
            .Select(m => (m.Mark, Nearest: Nearest(m.Lines, marks, widthPx, heightPx, xPx, yPx)))
            .Where(m => m.Nearest.Px <= ReachPx)
            .OrderBy(m => m.Nearest.Px)
            .ToList();

        if (near.Count == 0)
        {
            return null;
        }

        // Asked at the point of the line and not at the pointer: beside a line that runs along an electrode's edge the pointer may be on the metal.
        var shows = Seen(picture, camera, widthPx / heightPx);
        var seen = near.Where(m => shows(m.Nearest.Clip)).Select(m => m.Mark);

        if (after is null)
        {
            return seen.FirstOrDefault();
        }

        var all = seen.ToList();

        // One that is not among them is at minus one, and the nearest comes after it.
        return all.Count == 0 ? null : all[(all.FindIndex(after.Same) + 1) % all.Count];
    }

    /// <summary>Whether a point of a line of the picture can be seen, and so be taken hold of.</summary>
    /// <param name="picture">The picture's layers, as drawn.</param>
    /// <param name="camera">The matrix it is drawn with.</param>
    /// <param name="aspect">Its width over its height.</param>
    /// <returns>Answers it for a point in clip coordinates.</returns>
    internal static Func<(double X, double Y, double Z), bool> Seen(IReadOnlyList<PictureLayer> picture, double[] camera, double aspect)
    {
        // Drawn over the metal, what is behind it can be seen. Nothing is drawn over a cut.
        var over = picture.TakeWhile(layer => !layer.Behind).Count();
        var solid = picture.Skip(over < picture.Count ? over : 0).Where(layer => layer.WritesDepth && layer.Meshes.Count > 0).ToList();

        return at =>
        {
            var hit = ViewportPick.At(solid, camera, aspect, at.X, at.Y, (0.0, 0.0, 0.0));

            return !hit.OnSurface
                || at.Z <= (camera[2] * hit.PointMm.X) + (camera[6] * hit.PointMm.Y) + (camera[10] * hit.PointMm.Z) + camera[14] + 1e-6;
        };
    }

    /// <summary>A mark's lines where a drag would put it, on the picture.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="mark">Which.</param>
    /// <param name="step">The move, or null for where it is.</param>
    /// <param name="matrix">The matrix its marks are drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>Each line as x and y pairs in pixels, from the top left.</returns>
    public static IReadOnlyList<IReadOnlyList<double>> Outline(
        ViewportOutcome scene, PlacedMark mark, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(matrix);

        var by = step?.ByMm ?? [0.0, 0.0, 0.0];
        var turned = Turning(mark, step);
        var grown = SideOf(mark, step);
        var larger = Radius(mark, step) is { } now && mark.RadiusMm is { } was ? now / was : 1.0;

        return
        [
            .. ViewportPicture.Marks(scene).Where(m => m.Mark.Same(mark)).Take(1).SelectMany(m => m.Lines).Select(line =>
                (IReadOnlyList<double>)[.. Enumerable.Range(0, line.PointsMm.Count / 3).SelectMany(i =>
                {
                    var at = turned([.. Enumerable.Range(0, 3).Select(a => mark.PointMm[a] + (larger * (line.PointsMm[(3 * i) + a] - mark.PointMm[a])))]);

                    if (grown is { } side)
                    {
                        // The side goes, the one across from it stays, and the arrow between them stays between.
                        var from = line.PointsMm[(3 * i) + side.Axis];
                        at[side.Axis] += side.By * (from == side.At ? 1.0 : from == side.Across ? 0.0 : 0.5);
                    }

                    var (x, y, _) = Clip(matrix, at[0] + by[0], at[1] + by[1], at[2] + by[2]);

                    return new[] { 0.5 * widthPx * (1.0 + x), 0.5 * heightPx * (1.0 - y) };
                })]),
        ];
    }

    /// <summary>Whether a place on the picture is on a mark that is selected, which is drawn over whatever is in front of it.</summary>
    /// <param name="outline">Its lines, from <see cref="Outline"/>.</param>
    /// <param name="xPx">The place, from the left.</param>
    /// <param name="yPx">From the top.</param>
    /// <returns>True within <see cref="ReachPx"/> of one of them.</returns>
    public static bool Holds(IReadOnlyList<IReadOnlyList<double>> outline, double xPx, double yPx)
    {
        ArgumentNullException.ThrowIfNull(outline);

        return outline.Any(line => Enumerable.Range(1, Math.Max(0, (line.Count / 2) - 1))
            .Any(i => Along(line[(2 * i) - 2], line[(2 * i) - 1], line[2 * i], line[(2 * i) + 1], xPx, yPx).Px <= ReachPx));
    }

    /// <summary>The move a drag of a mark asks for.</summary>
    /// <param name="mark">Which.</param>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The move, or null where it cannot go any way this view shows.</returns>
    public static ElectrodeStep? Drag(
        PlacedMark mark, IReadOnlyList<double> matrix, double widthPx, double heightPx, double acrossPx, double downPx)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(matrix);

        return ElectrodeDrag.Along(
            mark.Axes.Select(axis => (axis, Enumerable.Range(0, 3).Select(a => "xyz"[a] == axis ? 1.0 : 0.0).ToArray())),
            matrix, widthPx, heightPx, acrossPx, downPx);
    }

    /// <summary>The place to take hold of a mark by to turn it: at the end of its arrow.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="mark">Which.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix its marks are drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>The handle, or null where the mark points nearly at the viewer or away, so that a pixel would be many degrees.</returns>
    public static ElectrodeHandle? TurnHandle(
        ViewportOutcome scene, PlacedMark mark, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(matrix);

        // Its box is square to the axes whatever way its field points.
        if (mark.Kind == PlaceKind.Magnet)
        {
            return null;
        }

        var arm = Arm(scene, mark, matrix, widthPx, heightPx);
        var by = step?.ByMm ?? [0.0, 0.0, 0.0];
        double[] at = [mark.PointMm[0] + by[0], mark.PointMm[1] + by[1], mark.PointMm[2] + by[2]];
        var (x, y) = Pixel(matrix, widthPx, heightPx, at, step?.Facing ?? mark.Direction, arm);
        var (x0, y0) = Pixel(matrix, widthPx, heightPx, at, mark.Direction, 0.0);
        var seen = Math.Sqrt(Math.Pow(x - x0, 2) + Math.Pow(y - y0, 2));

        // While it is being turned it is shown wherever it has got to.
        return step?.Facing is null && !(seen >= ElectrodeDrag.SeenAtLeast * arm * ElectrodeDrag.Scale(matrix, widthPx, heightPx))
            ? null
            : new ElectrodeHandle(TurnFace, x, y, 0.0, 0.0);
    }

    /// <summary>How far a detector reaches once a drag has made it larger or smaller; null where it has no edge.</summary>
    /// <param name="mark">Which.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <returns>The radius in millimeters.</returns>
    public static double? Radius(PlacedMark mark, ElectrodeStep? step)
    {
        ArgumentNullException.ThrowIfNull(mark);

        return mark.RadiusMm is { } radius && step?.Face == ElectrodeCommand.Radius ? ModelFormulas.Tidy(radius + step.Mm) : mark.RadiusMm;
    }

    // The side of a magnet that a drag has taken somewhere: where it was, where the one across from it is, and how far it went along its axis.
    private static (int Axis, double At, double Across, double By)? SideOf(PlacedMark mark, ElectrodeStep? step)
    {
        if (mark.Magnet is not { } magnet || step?.Face is not { } face)
        {
            return null;
        }

        var axis = "xyz".IndexOf(face[^1], StringComparison.Ordinal);

        return face[0] == 'h' ? (axis, magnet.HighMm[axis], magnet.LowMm[axis], step.Mm) : (axis, magnet.LowMm[axis], magnet.HighMm[axis], -step.Mm);
    }

    /// <summary>The places to take hold of a magnet by to make it larger or smaller: off the middle of each side.</summary>
    /// <param name="mark">Which.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix its marks are drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>One for each side this view shows from the side; none for a magnet read from a file, which is as large as the file says.</returns>
    public static IReadOnlyList<ElectrodeHandle> SideHandles(
        PlacedMark mark, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(matrix);

        if (mark.Magnet is not { FromFile: false } magnet)
        {
            return [];
        }

        double[] low = [.. magnet.LowMm.Zip(step?.ByMm ?? [0.0, 0.0, 0.0], (v, by) => v + by)];
        double[] high = [.. magnet.HighMm.Zip(step?.ByMm ?? [0.0, 0.0, 0.0], (v, by) => v + by)];

        if (SideOf(mark, step) is { } side)
        {
            (step!.Face![0] == 'h' ? high : low)[side.Axis] += side.By;
        }

        return
        [
            .. PlaceCommand.Sides.Select(face =>
            {
                var (axis, end) = ("xyz".IndexOf(face[^1], StringComparison.Ordinal), face[0] == 'h');
                double[] at = [.. low.Zip(high, (a, b) => 0.5 * (a + b))];
                double[] way = [0.0, 0.0, 0.0];
                (at[axis], way[axis]) = end ? (high[axis], 1.0) : (low[axis], -1.0);

                return ElectrodeHandles.Off(face, at, way, matrix, widthPx, heightPx);
            }).OfType<ElectrodeHandle>(),
        ];
    }

    /// <summary>The place to take hold of a detector by to make it larger or smaller: off its edge, where this view shows it widest.</summary>
    /// <param name="mark">Which.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix its marks are drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="turn">The handle it is turned by, to be kept clear of.</param>
    /// <returns>The handle, or null for one with no edge.</returns>
    public static ElectrodeHandle? SizeHandle(
        PlacedMark mark, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx, ElectrodeHandle? turn = null)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(matrix);

        if (Radius(mark, step) is not { } radius || step?.Facing is not null)
        {
            return null;
        }

        var by = step?.ByMm ?? [0.0, 0.0, 0.0];
        var (cx, cy) = Pixel(matrix, widthPx, heightPx, [.. mark.PointMm.Zip(by, (p, b) => p + b)], mark.Direction, 0.0);

        // The way across it that is longest on the screen: of all the ways round, cos t of one and sin t of another square to it.
        var (u, v) = ViewportPicture.Across(Unit(mark.Direction) is var n ? (n[0], n[1], n[2]) : default);
        var (ux, uy) = Way(u);
        var (vx, vy) = Way(v);
        var at = 0.5 * Math.Atan2(2.0 * ((ux * vx) + (uy * vy)), (ux * ux) + (uy * uy) - (vx * vx) - (vy * vy));
        var (x, y) = ((Math.Cos(at) * ux) + (Math.Sin(at) * vx), (Math.Cos(at) * uy) + (Math.Sin(at) * vy));

        // The upper of its two ends, and the right one of two as high.
        if (y > 1e-9 || (Math.Abs(y) <= 1e-9 && x < 0.0))
        {
            (x, y) = (-x, -y);
        }

        var length = Math.Sqrt((x * x) + (y * y));

        ElectrodeHandle End(double way)
        {
            var out1 = way * (radius + (ElectrodeHandles.StandoffPixels / length));

            return new ElectrodeHandle(ElectrodeCommand.Radius, cx + (out1 * x), cy + (out1 * y), way * x, way * y);
        }

        var upper = End(1.0);

        return turn is not null && Math.Sqrt(Math.Pow(upper.XPx - turn.XPx, 2) + Math.Pow(upper.YPx - turn.YPx, 2)) < ElectrodeTurn.ClearPixels ? End(-1.0) : upper;

        (double X, double Y) Way((double X, double Y, double Z) d) => (
            0.5 * widthPx * ((matrix[0] * d.X) + (matrix[4] * d.Y) + (matrix[8] * d.Z)),
            -0.5 * heightPx * ((matrix[1] * d.X) + (matrix[5] * d.Y) + (matrix[9] * d.Z)));
    }

    /// <summary>The change of a detector's size, or of a magnet's at one side, a drag of its handle asks for.</summary>
    /// <param name="mark">Which.</param>
    /// <param name="handle">The handle, as it was when the drag began.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The change, in the round steps an electrode's is in; never to nothing.</returns>
    public static ElectrodeStep Resize(PlacedMark mark, ElectrodeHandle handle, double acrossPx, double downPx)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(handle);

        var step = ElectrodeHandles.Drag(handle, acrossPx, downPx);
        var least = ElectrodeDrag.StepMm(Math.Sqrt((handle.AcrossPx * handle.AcrossPx) + (handle.DownPx * handle.DownPx)));

        // Pulled in past its middle, or a side past the one across from it, it stops one step short of it, or where it was if it is smaller than a step already.
        return (mark.RadiusMm ?? (SideOf(mark, step) is { } side ? Math.Abs(side.At - side.Across) : null)) is { } room && room + step.Mm < 1e-9
            ? step with { Mm = Math.Min(0.0, ModelFormulas.Tidy(least - room)) }
            : step;
    }

    /// <summary>A mark that is selected, as it is drawn over the picture: its lines, the handle it is turned by and a line joining the two, and those a detector or a magnet is made larger by.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="mark">Which.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix its marks are drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>The lines, and the handles there are.</returns>
    public static (IReadOnlyList<IReadOnlyList<double>> Lines, IReadOnlyList<ElectrodeHandle> Handles) Selected(
        ViewportOutcome scene, PlacedMark mark, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var lines = Outline(scene, mark, step, matrix, widthPx, heightPx);

        var handle = TurnHandle(scene, mark, step, matrix, widthPx, heightPx);
        IReadOnlyList<ElectrodeHandle> size = SizeHandle(mark, step, matrix, widthPx, heightPx, handle) is { } edge ? [edge] : SideHandles(mark, step, matrix, widthPx, heightPx);

        if (handle is null)
        {
            return (lines, size);
        }

        var by = step?.ByMm ?? [0.0, 0.0, 0.0];
        var (x, y) = Pixel(matrix, widthPx, heightPx, [.. mark.PointMm.Zip(by, (p, b) => p + b)], mark.Direction, 0.0);

        // A detector has no arrow of its own, and a handle standing off from it by itself belongs to nothing.
        return ([.. lines, [x, y, handle.XPx, handle.YPx]], [handle, .. size]);
    }

    /// <summary>What the handle a mark is turned by has in place of a face.</summary>
    public const string TurnFace = "turn";

    /// <summary>The turn a drag of a mark's handle asks for.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="mark">Which.</param>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The turn: whole degrees about one of the model's axes, whichever brings the handle nearest the mouse, or onto an axis where it is near one.</returns>
    /// <remarks>
    /// About one axis at a time, as a move goes along one: a turn about the way the picture is looked at would leave a detector in a tilted view facing
    /// a way nobody could have meant.
    /// </remarks>
    public static ElectrodeStep? Turn(
        ViewportOutcome scene, PlacedMark mark, IReadOnlyList<double> matrix, double widthPx, double heightPx, double acrossPx, double downPx)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(matrix);

        var arm = Arm(scene, mark, matrix, widthPx, heightPx);
        var longest = arm * ElectrodeDrag.Scale(matrix, widthPx, heightPx);
        var (cx, cy) = Pixel(matrix, widthPx, heightPx, mark.PointMm, mark.Direction, 0.0);
        var (hx, hy) = Pixel(matrix, widthPx, heightPx, mark.PointMm, mark.Direction, arm);
        var (tx, ty) = (hx + acrossPx - cx, hy + downPx - cy);
        var far = Math.Sqrt((tx * tx) + (ty * ty));

        // It is the way the mouse is in that counts once it is past where the handle can reach.
        if (far > longest)
        {
            (tx, ty) = (tx * longest / far, ty * longest / far);
        }

        var from = Unit(mark.Direction);
        var best = (Score: double.PositiveInfinity, Axis: 0, Facing: from);

        for (var axis = 0; axis < 3; axis++)
        {
            for (var degrees = -180; degrees <= 180; degrees++)
            {
                var facing = About(axis, degrees, from);
                var (x, y) = Pixel(matrix, widthPx, heightPx, mark.PointMm, facing, arm);

                // Two ways may look alike, one toward the viewer and one away: the smaller turn is meant.
                var score = Math.Sqrt(Math.Pow(x - cx - tx, 2) + Math.Pow(y - cy - ty, 2)) + (0.01 * Math.Abs(degrees));

                if (score < best.Score)
                {
                    best = (score, axis, facing);
                }
            }
        }

        var way = OntoAnAxis(best.Facing);
        var turned = Math.Acos(Math.Clamp((from[0] * way[0]) + (from[1] * way[1]) + (from[2] * way[2]), -1.0, 1.0)) * 180.0 / Math.PI;

        return new ElectrodeStep("xyz"[best.Axis], Math.Round(turned, 1), [0.0, 0.0, 0.0]) { Facing = way };
    }

    // Within three degrees of an axis is on it.
    private static double[] OntoAnAxis(double[] way)
    {
        var axis = Enumerable.Range(0, 3).MaxBy(a => Math.Abs(way[a]));

        return Math.Abs(way[axis]) >= Math.Cos(3.0 * Math.PI / 180.0)
            ? [.. Enumerable.Range(0, 3).Select(a => a == axis ? Math.Sign(way[a]) : 0.0)]
            : [.. way.Select(d => Math.Round(d, 6) + 0.0)];
    }

    private static double[] About(int axis, int degrees, double[] way)
    {
        var (c, s) = (double.CosPi(degrees / 180.0), double.SinPi(degrees / 180.0));
        var (b, d) = ((axis + 1) % 3, (axis + 2) % 3);
        double[] turned = [.. way];
        (turned[b], turned[d]) = ((c * way[b]) - (s * way[d]), (s * way[b]) + (c * way[d]));

        return turned;
    }

    private static double[] Unit(IReadOnlyList<double> way)
    {
        var length = Math.Sqrt(way.Sum(d => d * d));

        return [.. way.Select(d => d / length)];
    }

    // How far out the handle is, in millimeters: past the end of the arrow, and far enough on the screen to be turned by.
    private static double Arm(ViewportOutcome scene, PlacedMark mark, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var way = Unit(mark.Direction);
        var arrow = ViewportPicture.Marks(scene).Where(m => m.Mark.Same(mark)).Take(1).SelectMany(m => m.Lines)
            .SelectMany(line => Enumerable.Range(0, line.PointsMm.Count / 3).Select(i => Enumerable.Range(0, 3).Sum(a => way[a] * (line.PointsMm[(3 * i) + a] - mark.PointMm[a]))))
            .DefaultIfEmpty(0.0).Max();

        return Math.Max(arrow + (ElectrodeHandles.StandoffPixels / ElectrodeDrag.Scale(matrix, widthPx, heightPx)), ShortestArmPx / ElectrodeDrag.Scale(matrix, widthPx, heightPx));
    }

    private const double ShortestArmPx = 48.0;

    private static (double X, double Y) Pixel(
        IReadOnlyList<double> matrix, double widthPx, double heightPx, IReadOnlyList<double> at, IReadOnlyList<double> way, double arm)
    {
        var d = Unit(way);
        var (x, y, _) = Clip(matrix, at[0] + (arm * d[0]), at[1] + (arm * d[1]), at[2] + (arm * d[2]));

        return (0.5 * widthPx * (1.0 + x), 0.5 * heightPx * (1.0 - y));
    }

    // Takes a point of a mark to where it is once the mark is turned: the least turn from the way it pointed to the way it does.
    private static Func<double[], double[]> Turning(PlacedMark mark, ElectrodeStep? step)
    {
        if (step?.Facing is not { } facing)
        {
            return at => at;
        }

        var (from, to) = (Unit(mark.Direction), Unit(facing));
        var along = (from[0] * to[0]) + (from[1] * to[1]) + (from[2] * to[2]);
        var axis = "xyz".IndexOf(step.Axis, StringComparison.Ordinal);
        double[] k = Cross(from, to);

        return at =>
        {
            double[] q = [.. at.Zip(mark.PointMm, (a, p) => a - p)];
            var once = Cross(k, q);
            var twice = Cross(k, once);

            // Right round, which no turn is the least of: about the axis it was turned about.
            return along < -1.0 + 1e-9
                ? [.. Enumerable.Range(0, 3).Select(a => mark.PointMm[a] + (a == axis ? q[a] : -q[a]))]
                : [.. Enumerable.Range(0, 3).Select(a => mark.PointMm[a] + q[a] + once[a] + (twice[a] / (1.0 + along)))];
        };
    }

    private static double[] Cross(double[] a, double[] b) =>
        [(a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0])];

    private static (double Px, (double X, double Y, double Z) Clip) Nearest(
        IReadOnlyList<PictureLine> lines, double[] matrix, double widthPx, double heightPx, double xPx, double yPx)
    {
        var best = (Px: double.PositiveInfinity, Clip: (X: 0.0, Y: 0.0, Z: 0.0));

        foreach (var line in lines)
        {
            for (var i = 3; i + 2 < line.PointsMm.Count; i += 3)
            {
                var a = Clip(matrix, line.PointsMm[i - 3], line.PointsMm[i - 2], line.PointsMm[i - 1]);
                var b = Clip(matrix, line.PointsMm[i], line.PointsMm[i + 1], line.PointsMm[i + 2]);
                var (px, part) = Along(
                    0.5 * widthPx * (1.0 + a.X), 0.5 * heightPx * (1.0 - a.Y), 0.5 * widthPx * (1.0 + b.X), 0.5 * heightPx * (1.0 - b.Y), xPx, yPx);

                if (px < best.Px)
                {
                    best = (px, (a.X + (part * (b.X - a.X)), a.Y + (part * (b.Y - a.Y)), a.Z + (part * (b.Z - a.Z))));
                }
            }
        }

        return best;
    }

    // How far a place is from a stretch of line, and how much of the way along it the nearest point is.
    internal static (double Px, double Part) Along(double x0, double y0, double x1, double y1, double x, double y)
    {
        var (dx, dy) = (x1 - x0, y1 - y0);
        var square = (dx * dx) + (dy * dy);
        var part = square > 0.0 ? Math.Clamp((((x - x0) * dx) + ((y - y0) * dy)) / square, 0.0, 1.0) : 0.0;

        return (Math.Sqrt(Math.Pow(x - x0 - (part * dx), 2) + Math.Pow(y - y0 - (part * dy), 2)), part);
    }

    internal static (double X, double Y, double Z) Clip(IReadOnlyList<double> m, double x, double y, double z) => (
        (m[0] * x) + (m[4] * y) + (m[8] * z) + m[12],
        (m[1] * x) + (m[5] * y) + (m[9] * z) + m[13],
        (m[2] * x) + (m[6] * y) + (m[10] * z) + m[14]);
}
