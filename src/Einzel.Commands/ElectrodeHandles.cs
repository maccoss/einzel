namespace Einzel.Commands;

/// <summary>A place on the picture to take hold of one face of an electrode by.</summary>
/// <param name="Face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
/// <param name="XPx">Where it is, in pixels from the left.</param>
/// <param name="YPx">From the top.</param>
/// <param name="AcrossPx">How far right on the picture the face goes for each millimeter larger.</param>
/// <param name="DownPx">How far down.</param>
public sealed record ElectrodeHandle(string Face, double XPx, double YPx, double AcrossPx, double DownPx)
{
    /// <summary>The corner it takes hold of, or makes between two, where it is a corner's and not a face's; <see cref="Face"/> is blank then.</summary>
    public CornerChange? Corner { get; init; }

    /// <summary>How far right a corner goes for each millimeter along the second of its outline's axes.</summary>
    public double AcrossTooPx { get; init; }

    /// <summary>How far down.</summary>
    public double DownTooPx { get; init; }

    /// <summary>From the electrode's corner to it, in pixels, and the same a quarter turn on, for the one it is turned by.</summary>
    internal (double X, double Y, double QuarterX, double QuarterY) Stem { get; init; }

    /// <summary>What it turns the electrode about, where that is what it does; null for any other.</summary>
    public ElectrodeTurning? Turning { get; init; }

    /// <summary>
    /// How far round the part of a ring goes that it makes longer or shorter, where that is what it does; null for any other. The handle is then taken round the ring's axis: the way
    /// across and down are from the axis to it, and those too are the same a quarter turn on.
    /// </summary>
    public RingSweep? Sweep { get; init; }

    /// <summary>Whether it is drawn as the one chosen.</summary>
    public bool Chosen { get; init; }
}

/// <summary>A part of a ring, seen from the end of it that is held.</summary>
/// <param name="AtDegrees">The angle that end is at.</param>
/// <param name="GoesDegrees">How far round the part goes.</param>
public sealed record RingSweep(double AtDegrees, double GoesDegrees);

/// <summary>Turns a drag of one face of an electrode into a change of its size.</summary>
/// <remarks>
/// <para>
/// <b>By a handle standing off the face, and not by the edge itself.</b> A plate is often a few pixels
/// thick, and with its edges taking hold of its size there would be nowhere left to move it by. The
/// handle is off the metal, so an electrode of any size can be moved and resized at any zoom.
/// </para>
/// <para>
/// <b>On the electrode and not on its mirror image</b>, whose faces are the same ones the other way round.
/// </para>
/// </remarks>
public static class ElectrodeHandles
{
    /// <summary>How far from its face a handle stands, in pixels.</summary>
    public const double StandoffPixels = 10.0;

    /// <summary>How near the mouse has to be to a handle to take hold of it, in pixels.</summary>
    public const double ReachPixels = 8.0;

    /// <summary>The handles of the selected electrode.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="hidden">Names left out of it.</param>
    /// <param name="selected">The electrode drawn as selected.</param>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="step">How far a drag has taken it, or null.</param>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="outline">
    /// The axis its outline runs along, of <see cref="DeclaredElectrode.Outlines"/>, where it is being shaped by its corners; null where by its faces.
    /// </param>
    /// <returns>
    /// One for each corner of the outline and one between each two, where it is given, and none of them where the view shows the outline from its edge. Then one for each face it can be resized at that this view shows from the side; none for a face seen
    /// nearly square on, since a pixel of it would be many millimeters. Last the one it is turned by, unless it is being shaped by its corners.
    /// </returns>
    public static IReadOnlyList<ElectrodeHandle> Of(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, ElectrodeHolding selected, DeclaredElectrode electrode,
        ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx, char? outline = null)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(matrix);

        var box = ViewportPicture.Selection(scene, hidden, selected);

        if (box.Count == 0 || electrode.Parts.Count == 0)
        {
            return [];
        }

        // The sides of one that is turned are where they were before the turn and then turned with it, and a move takes them on from there.
        var own = electrode.OwnOf(selected.Name);
        var part = own is { } o ? (selected.Name, o.Low, o.High) : PartOf(electrode, selected.Name);
        var (low, high) = own is not null && step?.Face is null ? (part.Low, part.High) : Stands(electrode, selected.Name, step, part.Low, part.High);
        double[] middle = [.. low.Zip(high, (a, b) => 0.5 * (a + b))];

        if (middle.Length == 2)
        {
            // How deep a cross-section is drawn is the picture's own choice.
            var depth = box[0].PointsMm.Where((_, i) => i % 3 == 2).ToList();
            middle = [.. middle, 0.5 * (depth.Min() + depth.Max())];
        }

        var outward = ElectrodeDrag.Outward(matrix, [0.0, 0.0, 0.0]);
        var handles = new List<ElectrodeHandle>();

        if (outline is { } along)
        {
            handles.AddRange(ElectrodeOutline.Handles(scene, hidden, selected, electrode, along, step, matrix, widthPx, heightPx));
        }

        double[] Out(double x, double r) => [x, r * outward[1], r * outward[2]];

        (double X, double Y) Along(double[] d) => (
            0.5 * widthPx * ((matrix[0] * d[0]) + (matrix[4] * d[1]) + (matrix[8] * d[2])),
            -0.5 * heightPx * ((matrix[1] * d[0]) + (matrix[5] * d[1]) + (matrix[9] * d[2])));

        void Add(string face, double[] at, double[] way, double room = double.MaxValue)
        {
            if (own is { } turned)
            {
                (at, way) = (turned.Place(at), turned.Way(way));
                at = step is { Face: null } ? [.. at.Zip(step.ByMm, (v, by) => v + by)] : at;
            }

            if (Off(face, at, way, matrix, widthPx, heightPx, room) is { } handle)
            {
                handles.Add(handle);
            }
        }

        // Where a part of a ring begins or ends, off it the way it would grow. It is held round the axis, so in a view that shows the ring from its edge there is nothing to hold.
        void OfAnEnd(RingPart ring, string face, double[] axis)
        {
            var (at, way) = face == ElectrodeCommand.Ends ? (ring.Metal.ToHalfTurns, 1.0) : (ring.Metal.FromHalfTurns, -1.0);
            var (r, off) = (0.5 * (ring.InnerMm + ring.OuterMm), way * StandoffPixels / ElectrodeDrag.Scale(matrix, widthPx, heightPx));
            var (across, on) = (ring.OutAt(at), ring.OutAt(at + 0.5));
            double[] arm = [.. across.Zip(on, (u, t) => (r * u) + (off * t))], quarter = [.. across.Zip(on, (u, t) => (r * t) - (off * u))];

            if (own is { } turned)
            {
                (axis, arm, quarter) = (turned.Place(axis), turned.Way(arm), turned.Way(quarter));
                axis = step is { Face: null } ? [.. axis.Zip(step.ByMm, (v, by) => v + by)] : axis;
            }

            var ((x, y), (qx, qy), (px, py)) = (Along(arm), Along(quarter), Along(axis));
            var full = arm.Sum(v => v * v) * Math.Pow(ElectrodeDrag.Scale(matrix, widthPx, heightPx), 2);

            if (Math.Abs((x * qy) - (y * qx)) < ElectrodeDrag.SeenAtLeast * full)
            {
                return;
            }

            handles.Add(new ElectrodeHandle(face, (0.5 * widthPx * (1.0 + matrix[12])) + px + x, (0.5 * heightPx * (1.0 - matrix[13])) + py + y, x, y)
            {
                AcrossTooPx = qx, DownTooPx = qy, Sweep = new RingSweep(180.0 * at, 180.0 * (ring.Metal.ToHalfTurns - ring.Metal.FromHalfTurns)),
            });
        }

        // On the metal: the middle of a ring's box is in its bore, or for a part of one beside it.
        void OfARing(RingPart ring, string face)
        {
            ring = ring.Grown(step?.Face, step?.Mm ?? 0.0);

            var (inner, outer) = (ring.InnerMm, ring.OuterMm);
            var way = !ring.Whole ? ring.Outward : Enumerable.Range(0, 3).Where(a => a != ring.Along)
                .Select(a => Unit(a, 1.0)).MaxBy(d => { var (x, y) = Along(d); return Math.Round((x * x) + (y * y), 6); })!;

            // Where it has been taken to; one that is turned is taken there after its turn.
            double[] axis = [.. ring.OnItsAxis.Select((v, a) => a == ring.Along ? middle[a] : own is null && step is { Face: null } ? v + step.ByMm[a] : v)];
            double[] Off(double r) => [.. axis.Zip(way, (m, d) => m + (r * d))];

            if (ElectrodeCommand.GoesRound(face))
            {
                OfAnEnd(ring, face, axis);
            }
            else if (face == ElectrodeCommand.Radius)
            {
                Add(face, Off(outer), way);
            }
            else if (face == ElectrodeCommand.Inside)
            {
                // Never past the axis, as for a bore in a cross-section.
                Add(face, Off(inner), [.. way.Select(d => -d)], 0.5 * inner);
            }
            else
            {
                var end = face[0] == 'h';
                var at = Off(0.5 * (inner + outer));
                at[ring.Along] = end ? high[ring.Along] : low[ring.Along];
                Add(face, at, Unit(ring.Along, end ? 1.0 : -1.0));
            }
        }

        // One with sides of its own to move has its corners in their place while it is shaped by them.
        foreach (var face in outline is null || electrode.Shape == "prism" ? electrode.Faces : [])
        {
            if (RingOf(electrode, selected.Name) is { } ring)
            {
                OfARing(ring, face);
                continue;
            }

            if (face == ElectrodeCommand.Radius)
            {
                var r = 0.5 * Enumerable.Range(0, low.Length).Where(a => Round(electrode, a)).Min(a => high[a] - low[a]);

                if (electrode.Radial)
                {
                    Add(face, Out(middle[0], high[1]), outward);
                    continue;
                }

                // Whichever way across it this view shows best.
                var across = Enumerable.Range(0, low.Length).Where(a => Round(electrode, a))
                    .Select(a => Unit(a, 1.0)).MaxBy(d => { var (x, y) = Along(d); return Math.Round((x * x) + (y * y), 6); })!;

                Add(face, [.. middle.Zip(across, (m, d) => m + (r * d))], across);
                continue;
            }

            var axis = "xyz".IndexOf(face[^1], StringComparison.Ordinal);
            var end = face[0] == 'h';
            var sign = end ? 1.0 : -1.0;

            if (!electrode.Radial)
            {
                double[] at = [.. middle];
                at[axis] = end ? high[axis] : low[axis];
                Add(face, at, Unit(axis, sign));
            }
            else if (axis == 0)
            {
                // On the metal of the ring, not in its bore where the ions are.
                Add(face, Out(end ? high[0] : low[0], 0.5 * (Math.Max(0.0, low[1]) + high[1])), Unit(0, sign));
            }
            else if (end)
            {
                Add(face, Out(middle[0], high[1]), outward);
            }
            else if (low[1] > 0.0)
            {
                // Never past the axis, where a narrow bore's handle would be on the other side of it.
                Add(face, Out(middle[0], low[1]), [.. outward.Select(v => -v)], 0.5 * low[1]);
            }
        }

        if (outline is null && step?.Face is null && ElectrodeTurn.Handle(electrode, selected.Name, step, matrix, widthPx, heightPx, handles) is { } turn)
        {
            // While it is being turned its faces are nowhere the model has them, and there is one thing to hold: off the corner it was off before.
            if (step is { Turned: true })
            {
                return [turn];
            }

            handles.Add(turn);
        }

        return handles;
    }

    /// <summary>A handle standing off a face.</summary>
    /// <param name="face">Which.</param>
    /// <param name="at">The middle of it, in millimeters.</param>
    /// <param name="way">Outward.</param>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="room">How far off it may stand, in millimeters.</param>
    /// <returns>The handle, or null for a face seen nearly square on.</returns>
    internal static ElectrodeHandle? Off(
        string face, IReadOnlyList<double> at, IReadOnlyList<double> way, IReadOnlyList<double> matrix, double widthPx, double heightPx, double room = double.MaxValue)
    {
        (double X, double Y) Along(IReadOnlyList<double> d) => (
            0.5 * widthPx * ((matrix[0] * d[0]) + (matrix[4] * d[1]) + (matrix[8] * d[2])),
            -0.5 * heightPx * ((matrix[1] * d[0]) + (matrix[5] * d[1]) + (matrix[9] * d[2])));

        var (x, y) = Along(way);
        var length = Math.Sqrt((x * x) + (y * y));

        if (!(length >= ElectrodeDrag.SeenAtLeast * ElectrodeDrag.Scale(matrix, widthPx, heightPx)) || length == 0.0)
        {
            return null;
        }

        var (px, py) = Along(at);
        var off = Math.Min(StandoffPixels, room * length) / length;

        return new ElectrodeHandle(
            face,
            (0.5 * widthPx * (1.0 + matrix[12])) + px + (off * x),
            (0.5 * heightPx * (1.0 - matrix[13])) + py + (off * y),
            x, y);
    }

    /// <summary>The axis that the outline a view shows best runs along.</summary>
    /// <param name="electrode">The electrode.</param>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>The axis, or null for one that cannot be shaped by its corners.</returns>
    public static char? OutlineSeen(DeclaredElectrode electrode, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(matrix);

        return ElectrodeOutline.Seen(electrode, matrix, widthPx, heightPx);
    }

    /// <summary>The handle at a place on the picture.</summary>
    /// <param name="handles">The handles, from <see cref="Of"/>.</param>
    /// <param name="xPx">The place, from the left.</param>
    /// <param name="yPx">From the top.</param>
    /// <returns>The nearest within <see cref="ReachPixels"/>, or null.</returns>
    public static ElectrodeHandle? At(IReadOnlyList<ElectrodeHandle> handles, double xPx, double yPx)
    {
        ArgumentNullException.ThrowIfNull(handles);

        double Far(ElectrodeHandle h) => Math.Sqrt(((h.XPx - xPx) * (h.XPx - xPx)) + ((h.YPx - yPx) * (h.YPx - yPx)));

        return handles.Where(h => Far(h) <= ReachPixels).MinBy(Far);
    }

    /// <summary>The change of size a drag of a handle asks for, in the round steps a move goes in.</summary>
    /// <param name="handle">The handle, as it was when the drag began.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The change; <see cref="ElectrodeStep.Mm"/> is how much larger.</returns>
    public static ElectrodeStep Drag(ElectrodeHandle handle, double acrossPx, double downPx)
    {
        ArgumentNullException.ThrowIfNull(handle);

        if (handle.Corner is { } corner)
        {
            return ElectrodeOutline.Drag(handle, corner, acrossPx, downPx);
        }

        if (handle.Turning is { } turning)
        {
            return ElectrodeTurn.Drag(handle, turning, acrossPx, downPx);
        }

        if (handle.Sweep is { } sweep)
        {
            return new ElectrodeStep(' ', ElectrodeTurn.Longer(handle, sweep, acrossPx, downPx), [0.0, 0.0, 0.0]) { Face = handle.Face };
        }

        var square = (handle.AcrossPx * handle.AcrossPx) + (handle.DownPx * handle.DownPx);
        var step = ElectrodeDrag.StepMm(Math.Sqrt(square));
        var mm = Math.Round(Math.Round(((handle.AcrossPx * acrossPx) + (handle.DownPx * downPx)) / square / step) * step, 9);

        return new ElectrodeStep(handle.Face is ElectrodeCommand.Radius or ElectrodeCommand.Inside ? 'r' : handle.Face[^1], mm, [0.0, 0.0, 0.0]) { Face = handle.Face };
    }

    /// <summary>Where a point of the box round an electrode goes when a face does.</summary>
    /// <param name="electrode">The electrode.</param>
    /// <param name="copy">The name of the copy drawn.</param>
    /// <param name="step">The change of size.</param>
    /// <param name="low">The box's lowest corner.</param>
    /// <param name="high">Its highest.</param>
    /// <param name="point">The point.</param>
    /// <returns>The point as it would be.</returns>
    internal static double[] Grown(DeclaredElectrode electrode, string copy, ElectrodeStep step, double[] low, double[] high, double[] point)
    {
        double[] at = [.. point];
        double Side(int a) => point[a] >= 0.5 * (low[a] + high[a]) ? 1.0 : -1.0;

        if (electrode.Parts.Count == 0)
        {
            return at;
        }

        var part = PartOf(electrode, copy);

        if (RingOf(electrode, copy) is { } ring && ElectrodeCommand.OfARing(step.Face))
        {
            // The box round a part of a ring goes at one side and not at another, and its bore can be one of its sides.
            var (was, now) = (ring.Box(null, 0.0), ring.Box(step.Face, step.Mm));

            for (var a = 0; a < 3; a++)
            {
                double Shown(double v) => Math.Clamp(v, electrode.Solved?.Low[a] ?? double.MinValue, electrode.Solved?.High[a] ?? double.MaxValue);
                var (down, up) = (Shown(now.Low[a]) - Shown(was.Low[a]), Shown(now.High[a]) - Shown(was.High[a]));

                // An image in x is the same box the other way round.
                if (a == 0 && electrode.MirrorXMm is { } across && ((0.5 * (low[0] + high[0])) - across) * ((0.5 * (was.Low[0] + was.High[0])) - across) < 0.0)
                {
                    (down, up) = (-up, -down);
                }

                at[a] += Side(a) > 0.0 ? up : down;
            }

            return at;
        }

        // How far a face goes on the picture, which shows none of the metal past the box the field is
        // solved in: an electrode reaching beyond it is as large as before until its face comes inside.
        double Goes(int axis, double end)
        {
            var (face, wall) = end > 0.0
                ? (part.High[axis], electrode.Solved?.High[axis] ?? double.MaxValue)
                : (-part.Low[axis], -electrode.Solved?.Low[axis] ?? double.MaxValue);

            return Math.Min(face + step.Mm, wall) - Math.Min(face, wall);
        }

        bool Moves(int axis, double end) => step.Face == ElectrodeCommand.Radius
            ? electrode.Radial || Round(electrode, axis)
            : step.Face == (end > 0.0 ? "high-" : "low-") + "xyz"[axis];

        if (electrode.Radial)
        {
            // Its box is round the outside, which the bore says nothing of.
            for (var a = 1; a < 3 && Moves(1, 1.0); a++)
            {
                at[a] += Side(a) * Goes(1, 1.0);
            }
        }

        for (var axis = 0; axis < (electrode.Radial ? 1 : part.Low.Length); axis++)
        {
            var end = Side(axis);

            if (axis == 0 && electrode.MirrorXMm is { } plane)
            {
                // The other end of an image is the same face; and where the box reaches across the
                // mirror, each end of it is the one away from the mirror.
                var home = (double)Math.Sign((0.5 * (part.Low[0] + part.High[0])) - plane);

                end = low[0] < plane - 1e-9 && high[0] > plane + 1e-9 ? home
                    : Math.Sign((0.5 * (low[0] + high[0])) - plane) * home < 0.0 ? -end
                    : end;
            }

            at[axis] += Moves(axis, end) ? Side(axis) * Goes(axis, end) : 0.0;
        }

        return at;
    }

    private static RingPart? RingOf(DeclaredElectrode electrode, string copy) =>
        electrode.Rings.Count == 0 ? null : electrode.Rings.FirstOrDefault(r => r.Name == copy, electrode.Rings[0]);

    // The copy that was clicked, where the declaration stands for several.
    internal static (string Name, double[] Low, double[] High) PartOf(DeclaredElectrode electrode, string copy) =>
        electrode.Parts.FirstOrDefault(p => p.Name == copy, electrode.Parts[0]);

    // The corners of one copy, in the model's own axes or a turned one's, with a drag's change made.
    internal static (double[] Low, double[] High) Stands(DeclaredElectrode electrode, string copy, ElectrodeStep? step, double[] low, double[] high)
    {
        (low, high) = ([.. low], [.. high]);

        if (ElectrodeCommand.OfARing(step?.Face) && RingOf(electrode, copy) is { } ring)
        {
            return ring.Box(step!.Face, step.Mm);
        }

        for (var a = 0; step is not null && a < low.Length; a++)
        {
            var round = step.Face == ElectrodeCommand.Radius && (electrode.Radial || Round(electrode, a));

            low[a] += step.Face is null ? step.ByMm[a] : round || step.Face == "low-" + "xyz"[a] ? -step.Mm : 0.0;
            high[a] += step.Face is null ? step.ByMm[a] : round || step.Face == "high-" + "xyz"[a] ? step.Mm : 0.0;
        }

        return (low, high);
    }

    // Whether a shape's radius reaches along an axis: every way but the one a cylinder runs.
    private static bool Round(DeclaredElectrode electrode, int axis) => !electrode.Faces.Contains("low-" + "xyz"[axis], StringComparer.Ordinal);

    private static double[] Unit(int axis, double length)
    {
        var way = new double[3];
        way[axis] = length;
        return way;
    }
}
