namespace Einzel.Commands;

/// <summary>What a handle turns an electrode about, and from where.</summary>
/// <param name="About">The axis: <c>x</c>, <c>y</c> or <c>z</c>.</param>
/// <param name="FromDegrees">How far it is turned about that axis already; zero where that is no one angle, as it may be turned about several.</param>
/// <param name="AlikeDegrees">After how far it is the same shape in the same place again.</param>
public sealed record ElectrodeTurning(char About, double FromDegrees, double AlikeDegrees);

/// <summary>Turns an electrode about its own middle by a drag across the picture, and draws it as it would be.</summary>
/// <remarks>
/// <para>
/// <b>About one of the model's axes, the one that points most nearly at the viewer.</b> That is the turn a drag round the electrode looks like, and
/// any other would need a tilt no single command writes.
/// </para>
/// <para>
/// <b>To whole degrees, and square where it is nearly so.</b> The angle that comes out is the whole number, and not only what is added to it, so
/// a plate at 17.3 degrees goes to 20 and back to square. A finer angle is typed.
/// </para>
/// </remarks>
public static class ElectrodeTurn
{
    /// <summary>How far past the electrode's corner the handle stands, in pixels.</summary>
    public const double StandoffPixels = 18.0;

    /// <summary>The least it stands from the middle, in pixels, where a degree is still half a pixel.</summary>
    public const double ShortestArmPixels = 34.0;

    /// <summary>The least it is from any other handle, in pixels, so that a press between two takes the one meant.</summary>
    public const double ClearPixels = 2.0 * ElectrodeHandles.ReachPixels;

    /// <summary>The least the mouse goes round for it to be a turn at all, in degrees.</summary>
    public const double LeastPulled = 0.5;

    /// <summary>How near square an electrode is made square, in degrees.</summary>
    public const double SquareWithin = 3.0;

    /// <summary>The handle an electrode is turned by.</summary>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="copy">The name of the copy drawn as selected.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="others">The handles of its faces, to be kept clear of.</param>
    /// <returns>
    /// The handle, standing off the corner that is highest and farthest right, or the next where that is on another handle; null where the electrode cannot be turned, or this view shows the
    /// turn from its edge.
    /// </returns>
    public static ElectrodeHandle? Handle(
        DeclaredElectrode electrode, string copy, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx,
        IReadOnlyList<ElectrodeHandle> others)
    {
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(others);

        if (electrode.Turns.Length == 0 || electrode.Blocks.Count == 0)
        {
            return null;
        }

        var axis = Toward(electrode.Turns, matrix);

        if (axis < 0)
        {
            return null;
        }

        var (b, c) = ((axis + 1) % 3, (axis + 2) % 3);
        var (middle, low, high, stands, round) = Block(electrode, copy);

        // Seen along the axis a box is tilted about, its sides are lines and it stands at an angle. Any other way, a turned shape is taken corner by corner.
        var own = electrode.OwnOf(copy);
        var flat = own is null || (stands != 0.0 && round == axis);
        stands = flat ? stands : 0.0;

        // A turn going on is drawn from where it began, and a move takes the handle along.
        var turned = step is { Turned: true } ? step.Mm : 0.0;
        double[] at = [.. middle.Select((m, a) => m + (step is { Turned: false, Face: null } ? step.ByMm[a] : 0.0))];

        (double X, double Y) Way(double[] d) => (
            0.5 * widthPx * ((matrix[0] * d[0]) + (matrix[4] * d[1]) + (matrix[8] * d[2])),
            -0.5 * heightPx * ((matrix[1] * d[0]) + (matrix[5] * d[1]) + (matrix[9] * d[2])));

        // A place in the plane it turns in, from what it turns about and along its own sides, on the picture as it stands now and a quarter turn on.
        (double X, double Y, double QuarterX, double QuarterY) From(double alongB, double alongC)
        {
            var from = new double[3];
            (from[b], from[c]) = (alongB, alongC);
            from = About(axis, stands, from);
            var (x, y) = Way(from);
            var (qx, qy) = Way(About(axis, 90.0, from));

            return (x, y, qx, qy);
        }

        var scale = ElectrodeDrag.Scale(matrix, widthPx, heightPx);
        var (px, py) = Way(at);
        var (ox, oy) = ((0.5 * widthPx * (1.0 + matrix[12])) + px, (0.5 * heightPx * (1.0 - matrix[13])) + py);

        // The corners, the highest and farthest right first.
        var corners = (!flat ? OfThePart(own!.Value.Low, own.Value.High, own.Value.Place, own.Value.Way)
            : new[] { (B: 1.0, C: 1.0), (B: -1.0, C: 1.0), (B: -1.0, C: -1.0), (B: 1.0, C: -1.0) }.Select(s => (s.B, s.C, AtB: s.B > 0.0 ? high[b] : low[b], AtC: s.C > 0.0 ? high[c] : low[c])))
            .OrderByDescending(s => { var k = From(s.AtB, s.AtC); return Math.Round(k.X - k.Y, 6); }).ToList();

        // It may have been turned about several axes, and then all eight corners of its box are in different places here. Each is stood off along the box's own diagonal.
        IEnumerable<(double B, double C, double AtB, double AtC)> OfThePart(double[] from, double[] to, Func<double[], double[]> place, Func<double[], double[]> way)
        {
            for (var k = 0; k < 8; k++)
            {
                double[] end = [(k & 1) == 0 ? 1.0 : -1.0, (k & 2) == 0 ? 1.0 : -1.0, (k & 4) == 0 ? 1.0 : -1.0];
                double[] out3 = way(end), corner = place([.. end.Select((e, a) => e > 0.0 ? to[a] : from[a])]);
                var length = Math.Sqrt(0.5 * ((out3[b] * out3[b]) + (out3[c] * out3[c])));

                if (length > 0.1)
                {
                    yield return (out3[b] / length, out3[c] / length, corner[b] - middle[b], corner[c] - middle[c]);
                }
            }
        }

        // Off the corner between its two sides, and not on along the way from the middle, which for a long plate is beside the handle of its end.
        // In an angled view another handle may still be there: then off the next corner, and then farther out.
        var places = Enumerable.Range(1, 3).SelectMany(times => corners.Select(s =>
        {
            var off = times * Math.Max(StandoffPixels, ShortestArmPixels - (scale * Math.Sqrt((s.AtB * s.AtB) + (s.AtC * s.AtC)))) / scale / Math.Sqrt(2.0);

            return (Arm: From(s.AtB + (s.B * off), s.AtC + (s.C * off)), Stem: From(s.B * off, s.C * off));
        })).ToList();

        double Room(double x, double y) => others.Count == 0 ? double.MaxValue
            : others.Min(h => Math.Sqrt(((h.XPx - ox - x) * (h.XPx - ox - x)) + ((h.YPx - oy - y) * (h.YPx - oy - y))));

        var clear = places.FindIndex(p => Room(p.Arm.X, p.Arm.Y) >= ClearPixels);
        var (arm, stem) = clear >= 0 ? places[clear] : places.MaxBy(p => Room(p.Arm.X, p.Arm.Y));
        var (ux, uy, vx, vy) = arm;
        var (cos, sin) = (double.CosPi(turned / 180.0), double.SinPi(turned / 180.0));

        return new ElectrodeHandle(
            ViewportMarks.TurnFace,
            ox + (cos * ux) + (sin * vx),
            oy + (cos * uy) + (sin * vy),
            ux, uy)
        {
            AcrossTooPx = vx,
            DownTooPx = vy,
            Stem = stem,
            Turning = new ElectrodeTurning("xyz"[axis], stands, flat && electrode is { Shape: "box", Holes: 0 } ? 180.0 : 360.0),
        };
    }

    /// <summary>The turn a drag of the handle asks for.</summary>
    /// <param name="handle">The handle, as it was when the drag began.</param>
    /// <param name="turning">What it turns about.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The turn that has the handle point where the mouse is, seen in the plane it goes round in.</returns>
    internal static ElectrodeStep Drag(ElectrodeHandle handle, ElectrodeTurning turning, double acrossPx, double downPx)
    {
        var pulled = Pulled(handle, acrossPx, downPx);

        // Brought back to where it was taken hold of, it is left as it was, at whatever angle that is.
        if (Math.Abs(pulled) < LeastPulled)
        {
            return new ElectrodeStep(turning.About, 0.0, [0.0, 0.0, 0.0]) { Turned = true };
        }

        var degrees = Math.Round(Rounded(turning.FromDegrees + pulled) - turning.FromDegrees, 9);

        // Half way round, a box with no hole in it is the box it was.
        return new ElectrodeStep(turning.About, degrees % turning.AlikeDegrees == 0.0 ? 0.0 : degrees, [0.0, 0.0, 0.0]) { Turned = true };
    }

    // How far round the mouse has taken a handle, in degrees: where it is, as so much of the way the handle pointed and so much of a quarter turn on from that.
    private static double Pulled(ElectrodeHandle handle, double acrossPx, double downPx)
    {
        var (x, y) = (handle.AcrossPx + acrossPx, handle.DownPx + downPx);
        var whole = (handle.AcrossPx * handle.DownTooPx) - (handle.DownPx * handle.AcrossTooPx);
        var along = ((x * handle.DownTooPx) - (y * handle.AcrossTooPx)) / whole;
        var quarter = ((handle.AcrossPx * y) - (handle.DownPx * x)) / whole;

        return Math.Atan2(quarter, along) * 180.0 / Math.PI;
    }

    // A whole number of degrees, and square where it is near it.
    private static double Rounded(double degrees)
    {
        var square = 90.0 * Math.Round(degrees / 90.0);

        return Math.Abs(degrees - square) <= SquareWithin ? square : Math.Round(degrees);
    }

    /// <summary>The least a drag leaves of a part of a ring, and of the gap in it, in degrees.</summary>
    public const double LeastLeft = 1.0;

    /// <summary>How much longer a drag of one end of a part of a ring makes it.</summary>
    /// <param name="handle">The handle, as it was when the drag began.</param>
    /// <param name="sweep">How far round the part goes, and where that end is.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>Degrees, less than zero for shorter: the end is where the mouse is, seen from the axis, and never past the other end.</returns>
    internal static double Longer(ElectrodeHandle handle, RingSweep sweep, double acrossPx, double downPx)
    {
        var pulled = Pulled(handle, acrossPx, downPx);

        if (Math.Abs(pulled) < LeastPulled)
        {
            return 0.0;
        }

        var way = handle.Face == ElectrodeCommand.Ends ? 1.0 : -1.0;
        var (least, most) = (Math.Min(0.0, LeastLeft - sweep.GoesDegrees), Math.Max(0.0, 360.0 - LeastLeft - sweep.GoesDegrees));

        // More than half way round one way is less than half the other to whoever only sees where the mouse is; only one of the two leaves a part of a ring. In the last degree
        // before the other end it stops.
        var grow = way * pulled;
        grow = grow >= most + LeastLeft ? grow - 360.0 : grow <= least - LeastLeft ? grow + 360.0 : grow;

        return Math.Round(Math.Clamp(way * (Rounded(sweep.AtDegrees + (way * grow)) - sweep.AtDegrees), least, most), 9);
    }

    /// <summary>The line that joins the handle to the electrode's corner, so that it is seen to belong to it.</summary>
    /// <param name="handle">The handle.</param>
    /// <param name="step">The turn going on, or null.</param>
    /// <returns>Its two ends, in pixels.</returns>
    internal static double[] Stem(ElectrodeHandle handle, ElectrodeStep? step)
    {
        var turned = step is { Turned: true } ? step.Mm / 180.0 : 0.0;
        var (cos, sin) = (double.CosPi(turned), double.SinPi(turned));
        var (x, y) = ((cos * handle.Stem.X) + (sin * handle.Stem.QuarterX), (cos * handle.Stem.Y) + (sin * handle.Stem.QuarterY));

        return [handle.XPx - x, handle.YPx - y, handle.XPx, handle.YPx];
    }

    /// <summary>The box round an electrode that is turned or being turned, as a drag would have it, and round its mirror image where it has one, as lines on the picture.</summary>
    /// <param name="box">The lines of any box, from <see cref="ViewportPicture.Selection"/>: four.</param>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="copy">The name of the copy drawn as selected.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <returns>Four lines for each, in millimeters.</returns>
    /// <remarks>
    /// Of the electrode as it is declared and not as it is drawn: one that touches the mirror is drawn as one with its image, and the two go round apart. The
    /// image goes the other way but for a turn about x.
    /// </remarks>
    internal static IEnumerable<double[]> Taken(IReadOnlyList<PictureLine> box, DeclaredElectrode electrode, string copy, ElectrodeStep? step)
    {
        var own = electrode.OwnOf(copy);
        var part = own is { } o ? (o.Low, o.High) : ElectrodeHandles.PartOf(electrode, copy) is var p ? (p.Low, p.High) : default;
        var (low, high) = step?.Face is null ? part : ElectrodeHandles.Stands(electrode, copy, step, part.Low, part.High);
        var off = ViewportPicture.StandoffOf([.. high.Zip(low, (h, l) => h - l)]);
        var ends = box[0].PointsMm;
        double[] between = [.. Enumerable.Range(0, 3).Select(a => ends.Where((_, i) => i % 3 == a).Average())];

        double[] Goes(double[] at)
        {
            at = own?.Place(at) ?? at;

            if (step is not { Turned: true })
            {
                return step is { Face: null } ? [.. at.Zip(step.ByMm, (v, by) => v + by)] : at;
            }

            var middle = electrode.Blocks.FirstOrDefault(b => b.Name == copy, electrode.Blocks[0]).About;
            var from = About("xyz".IndexOf(step.Axis, StringComparison.Ordinal), step.Mm, [.. at.Zip(middle, (v, m) => v - m)]);

            return [.. from.Zip(middle, (v, m) => v + m)];
        }

        foreach (var mirrored in electrode.MirrorXMm is null ? new[] { false } : [false, true])
        {
            foreach (var line in box)
            {
                var taken = new double[line.PointsMm.Count];

                for (var i = 0; i < taken.Length; i += 3)
                {
                    var at = Goes([.. Enumerable.Range(0, 3).Select(a => line.PointsMm[i + a] > between[a] ? high[a] + off : low[a] - off)]);

                    at.CopyTo(taken, i);
                    taken[i] = mirrored ? (2.0 * electrode.MirrorXMm!.Value) - taken[i] : taken[i];
                }

                yield return taken;
            }
        }
    }

    // What one copy turns about, the box round it from there, and how far that box is turned already.
    private static (double[] Middle, double[] Low, double[] High, double Degrees, int Axis) Block(DeclaredElectrode electrode, string copy)
    {
        var (_, about, low, high, degrees, axis) = electrode.Blocks.FirstOrDefault(b => b.Name == copy, electrode.Blocks[0]);

        return (about, [.. low.Zip(about, (l, m) => l - m)], [.. high.Zip(about, (h, m) => h - m)], degrees, axis);
    }

    // The axis of those that points most nearly at the viewer or away; -1 where each is seen nearly from the side.
    private static int Toward(string axes, IReadOnlyList<double> matrix)
    {
        double[] right = [matrix[0], matrix[4], matrix[8]];
        double[] up = [matrix[1], matrix[5], matrix[9]];
        double[] sight = [(right[1] * up[2]) - (right[2] * up[1]), (right[2] * up[0]) - (right[0] * up[2]), (right[0] * up[1]) - (right[1] * up[0])];
        var whole = Math.Sqrt(sight.Sum(s => s * s));
        var best = axes.Select(a => "xyz".IndexOf(a, StringComparison.Ordinal)).MaxBy(a => Math.Round(Math.Abs(sight[a]) / whole, 6));

        return Math.Abs(sight[best]) >= ElectrodeDrag.SeenAtLeast * whole ? best : -1;
    }

    // Counterclockwise with the axis pointing at the viewer.
    private static double[] About(int axis, double degrees, double[] point)
    {
        var (cos, sin) = (double.CosPi(degrees / 180.0), double.SinPi(degrees / 180.0));
        var (b, c) = ((axis + 1) % 3, (axis + 2) % 3);
        double[] at = [.. point];
        (at[b], at[c]) = ((cos * point[b]) - (sin * point[c]), (sin * point[b]) + (cos * point[c]));

        return at;
    }
}
