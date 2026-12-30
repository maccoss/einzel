namespace Einzel.Commands;

/// <summary>What a handle turns an electrode about, and from where.</summary>
/// <param name="About">The axis: <c>x</c>, <c>y</c> or <c>z</c>.</param>
/// <param name="FromDegrees">How far it is turned about that axis already; zero for a part from a file, which may be turned about several.</param>
/// <param name="AlikeDegrees">After how far it is the same shape in the same place again.</param>
public sealed record ElectrodeTurning(char About, double FromDegrees, double AlikeDegrees);

/// <summary>Turns an electrode about its own middle by a drag across the picture, and draws it as it would be.</summary>
/// <remarks>
/// <para>
/// <b>About one of the model's axes, the one that points most nearly at the viewer.</b> That is the turn a drag round the electrode looks like, and
/// any other would need a tilt no single command writes. A box turned already goes on about the axis it is turned about, as the format has it.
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

    /// <summary>How near square an electrode is made square, in degrees.</summary>
    public const double SquareWithin = 3.0;

    /// <summary>The handle an electrode is turned by.</summary>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="copy">The name of the copy drawn as selected.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>
    /// The handle, standing off the corner that is highest and farthest right; null where the electrode cannot be turned, or this view shows the
    /// turn from its edge.
    /// </returns>
    public static ElectrodeHandle? Handle(
        DeclaredElectrode electrode, string copy, ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(matrix);

        if (electrode.Turns.Length == 0 || electrode.Parts.Count == 0)
        {
            return null;
        }

        var axis = Toward(electrode.Turns, matrix);

        if (axis < 0)
        {
            return null;
        }

        var (b, c) = ((axis + 1) % 3, (axis + 2) % 3);
        var (middle, half, stands) = Block(electrode, copy);

        // A turn going on is drawn from where it began, and a move takes the handle along.
        var turned = step is { Turned: true } ? step.Mm : 0.0;
        double[] at = [.. middle.Select((m, a) => m + (step is { Turned: false, Face: null } ? step.ByMm[a] : 0.0))];

        (double X, double Y) Way(double[] d) => (
            0.5 * widthPx * ((matrix[0] * d[0]) + (matrix[4] * d[1]) + (matrix[8] * d[2])),
            -0.5 * heightPx * ((matrix[1] * d[0]) + (matrix[5] * d[1]) + (matrix[9] * d[2])));

        // A place in the plane it turns in, from its middle and along its own sides, on the picture as it stands now and a quarter turn on.
        (double X, double Y, double QuarterX, double QuarterY) From(double alongB, double alongC)
        {
            var from = new double[3];
            (from[b], from[c]) = (alongB, alongC);
            from = About(axis, stands, from);
            var (x, y) = Way(from);
            var (qx, qy) = Way(About(axis, 90.0, from));

            return (x, y, qx, qy);
        }

        var (sb, sc) = new[] { (1.0, 1.0), (-1.0, 1.0), (-1.0, -1.0), (1.0, -1.0) }
            .MaxBy(s => { var k = From(s.Item1 * half[b], s.Item2 * half[c]); return Math.Round(k.X - k.Y, 6); });

        // Off the corner between its two sides, and not on along the way from the middle, which for a long plate is beside the handle of its end.
        var scale = ElectrodeDrag.Scale(matrix, widthPx, heightPx);
        var off = Math.Max(StandoffPixels, ShortestArmPixels - (scale * Math.Sqrt((half[b] * half[b]) + (half[c] * half[c])))) / scale / Math.Sqrt(2.0);
        var (ux, uy, vx, vy) = From(sb * (half[b] + off), sc * (half[c] + off));
        var (cos, sin) = (double.CosPi(turned / 180.0), double.SinPi(turned / 180.0));
        var (px, py) = Way(at);

        return new ElectrodeHandle(
            ViewportMarks.TurnFace,
            (0.5 * widthPx * (1.0 + matrix[12])) + px + (cos * ux) + (sin * vx),
            (0.5 * heightPx * (1.0 - matrix[13])) + py + (cos * uy) + (sin * vy),
            ux, uy)
        {
            AcrossTooPx = vx,
            DownTooPx = vy,
            Stem = From(sb * off, sc * off),
            Turning = new ElectrodeTurning("xyz"[axis], stands, electrode.Boxes.Count > 0 ? 180.0 : 360.0),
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
        // Where the mouse is, as so much of the way the handle pointed and so much of a quarter turn on from that.
        var (x, y) = (handle.AcrossPx + acrossPx, handle.DownPx + downPx);
        var whole = (handle.AcrossPx * handle.DownTooPx) - (handle.DownPx * handle.AcrossTooPx);
        var along = ((x * handle.DownTooPx) - (y * handle.AcrossTooPx)) / whole;
        var quarter = ((handle.AcrossPx * y) - (handle.DownPx * x)) / whole;
        var stands = turning.FromDegrees + (Math.Atan2(quarter, along) * 180.0 / Math.PI);
        var square = 90.0 * Math.Round(stands / 90.0);
        var degrees = Math.Round((Math.Abs(stands - square) <= SquareWithin ? square : Math.Round(stands)) - turning.FromDegrees, 9);

        // Half way round, a box is the box it was.
        return new ElectrodeStep(turning.About, degrees % turning.AlikeDegrees == 0.0 ? 0.0 : degrees, [0.0, 0.0, 0.0]) { Turned = true };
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

    /// <summary>The box round an electrode as a turn would have it, as lines on the picture.</summary>
    /// <param name="box">Its lines as it is, from <see cref="ViewportPicture.Selection"/>: four.</param>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="copy">The name of the copy drawn as selected.</param>
    /// <param name="step">The turn.</param>
    /// <param name="mirrored">Whether this is its mirror image across a plane in x, which goes round the other way but for a turn about x.</param>
    /// <returns>The same lines, in millimeters.</returns>
    internal static IEnumerable<double[]> Taken(IReadOnlyList<PictureLine> box, DeclaredElectrode electrode, string copy, ElectrodeStep step, bool mirrored)
    {
        var axis = "xyz".IndexOf(step.Axis, StringComparison.Ordinal);
        var (middle, half, stands) = Block(electrode, copy);
        var ends = box[0].PointsMm;
        double[] low = [.. Enumerable.Range(0, 3).Select(a => ends.Where((_, i) => i % 3 == a).Min())];
        double[] high = [.. Enumerable.Range(0, 3).Select(a => ends.Where((_, i) => i % 3 == a).Max())];

        // Of the drawn metal, since that may end at the box its field is solved in, and an image is somewhere else.
        double[] center = mirrored ? [2.0 * electrode.MirrorXMm!.Value - middle[0], middle[1], middle[2]] : middle;
        var off = ViewportPicture.StandoffWithin([.. high.Zip(low, (h, l) => h - l)]);
        var degrees = (mirrored && axis != 0 ? -1.0 : 1.0) * (stands + step.Mm);

        foreach (var line in box)
        {
            var taken = new double[line.PointsMm.Count];

            for (var i = 0; i < taken.Length; i += 3)
            {
                double[] corner = [.. Enumerable.Range(0, 3).Select(a => (line.PointsMm[i + a] > 0.5 * (low[a] + high[a]) ? 1.0 : -1.0) * (half[a] + off))];
                var at = About(axis, degrees, corner);

                for (var a = 0; a < 3; a++)
                {
                    taken[i + a] = center[a] + at[a];
                }
            }

            yield return taken;
        }
    }

    // One copy's middle, half its sides before it was turned, and how far it is turned. A part from a file has the box round it as it is.
    private static (double[] Middle, double[] Half, double Degrees) Block(DeclaredElectrode electrode, string copy)
    {
        var part = ElectrodeHandles.PartOf(electrode, copy);
        var own = electrode.Boxes.FirstOrDefault(b => b.Name == part.Name);
        var (low, high) = own.Low is null ? (part.Low, part.High) : (own.Low, own.High);

        return ([.. low.Zip(high, (l, h) => 0.5 * (l + h))], [.. low.Zip(high, (l, h) => 0.5 * (h - l))], own.Low is null ? 0.0 : own.Degrees);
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
