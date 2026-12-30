namespace Einzel.Commands;

/// <summary>The outline of the selected electrode on the picture: its corners to take hold of, and where a drag takes them.</summary>
/// <remarks>
/// <para>
/// <b>A corner goes both ways at once</b>, where an electrode goes along one axis: the outline is flat, so wherever it is seen well
/// enough to be drawn on the mouse says where on it a corner goes.
/// </para>
/// <para>
/// <b>On the end nearer the viewer</b>, for one that runs along an axis, since the other end's corners would be behind its metal.
/// </para>
/// </remarks>
internal static class ElectrodeOutline
{
    /// <summary>How long an edge has to be on the picture for a handle at its middle, in pixels.</summary>
    internal const double EdgePixels = 48.0;

    // One corner of the outline where it stands, with a drag's change made.
    private readonly record struct Point(double A, double B, int Entry, bool Corner);

    /// <summary>The outline whose plane a view shows best, of those an electrode has.</summary>
    internal static char? Seen(DeclaredElectrode electrode, IReadOnlyList<double> matrix, double widthPx, double heightPx) =>
        electrode.Outlines.Length == 0 ? null : electrode.Outlines.MaxBy(along => Math.Round(Math.Abs(Area(Ways(electrode, along, matrix, widthPx, heightPx))), 6));

    /// <summary>The handles of the corners, and of the places between them where one can be made.</summary>
    internal static IReadOnlyList<ElectrodeHandle> Handles(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, ElectrodeHolding selected, DeclaredElectrode electrode, char along,
        ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var points = Standing(electrode, selected.Name, along, step);
        var (one, two) = Ways(electrode, along, matrix, widthPx, heightPx);
        var scale = ElectrodeDrag.Scale(matrix, widthPx, heightPx);

        // Seen from its edge there is no telling where on it the mouse is.
        if (points.Count < 3 || !(Math.Abs(Area((one, two))) >= ElectrodeDrag.SeenAtLeast * scale * scale)
            || Ends(scene, hidden, selected, electrode, along, step) is not { } ends)
        {
            return [];
        }

        var place = Place(electrode, along, matrix, widthPx, heightPx);
        var near = Depth(electrode, along, matrix, ends.Low) <= Depth(electrode, along, matrix, ends.High) ? ends.Low : ends.High;
        (double X, double Y)[] at = [.. points.Select(p => place(p.A, p.B, near))];
        var turned = Math.Sign(at.Select((p, i) => (p.X * at[(i + 1) % at.Length].Y) - (at[(i + 1) % at.Length].X * p.Y)).Sum());
        var handles = new List<ElectrodeHandle>();
        var number = electrode.Outlines.Length > 1 ? along.ToString() : null;

        // Which way is out of the metal from an edge; nothing where it has no length on the picture.
        (double X, double Y) Out(int i)
        {
            var (from, to) = (at[i], at[(i + 1) % at.Length]);
            var (x, y) = (turned * (to.Y - from.Y), -turned * (to.X - from.X));
            var length = Math.Sqrt((x * x) + (y * y));

            return length > 1e-9 ? (x / length, y / length) : (0.0, 0.0);
        }

        void Add((double X, double Y) from, (double X, double Y) way, CornerChange change) => handles.Add(new ElectrodeHandle(
            string.Empty, from.X + (ElectrodeHandles.StandoffPixels * way.X), from.Y + (ElectrodeHandles.StandoffPixels * way.Y), one.X, one.Y)
        {
            Corner = change,
            AcrossTooPx = two.X,
            DownTooPx = two.Y,
        });

        for (var i = 0; i < points.Count; i++)
        {
            if (!points[i].Corner)
            {
                continue;
            }

            var (before, after) = (Out((i + at.Length - 1) % at.Length), Out(i));
            var (x, y) = (before.X + after.X, before.Y + after.Y);
            var length = Math.Sqrt((x * x) + (y * y));

            Add(at[i], length > 1e-6 ? (x / length, y / length) : after, new CornerChange(points[i].Entry + 1, [0.0, 0.0]) { Along = number });

            var next = (i + 1) % at.Length;

            // None while one is dragged: they would run along beside it.
            if (step?.Corner is null && points[next].Corner
                && Math.Sqrt(Math.Pow(at[next].X - at[i].X, 2) + Math.Pow(at[next].Y - at[i].Y, 2)) >= EdgePixels)
            {
                Add((0.5 * (at[i].X + at[next].X), 0.5 * (at[i].Y + at[next].Y)), after, new CornerChange(points[i].Entry + 1, [0.0, 0.0]) { Adds = true, Along = number });
            }
        }

        return handles;
    }

    /// <summary>The outline as lines on the picture, x and y pairs in pixels: both ends of it, and the edges between them.</summary>
    internal static IReadOnlyList<IReadOnlyList<double>> Lines(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, ElectrodeHolding selected, DeclaredElectrode electrode, char along,
        ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var points = Standing(electrode, selected.Name, along, step);

        if (points.Count < 3 || Ends(scene, hidden, selected, electrode, along, step) is not { } ends)
        {
            return [];
        }

        var place = Place(electrode, along, matrix, widthPx, heightPx);
        double[] ways = electrode.Radial ? [1.0, -1.0] : [ends.Low, ends.High];
        var lines = new List<IReadOnlyList<double>>();

        foreach (var end in ways)
        {
            lines.Add([.. points.Append(points[0]).SelectMany(p => { var (x, y) = place(p.A, p.B, end); return new[] { x, y }; })]);
        }

        foreach (var p in points.Where(p => p.Corner && !electrode.Radial))
        {
            var (from, to) = (place(p.A, p.B, ends.Low), place(p.A, p.B, ends.High));
            lines.Add([from.X, from.Y, to.X, to.Y]);
        }

        return lines;
    }

    /// <summary>The change a drag of a corner's handle asks for, in round steps each way.</summary>
    internal static ElectrodeStep Drag(ElectrodeHandle handle, CornerChange change, double acrossPx, double downPx)
    {
        // Two directions on the picture and how far the mouse went: two equations.
        var area = (handle.AcrossPx * handle.DownTooPx) - (handle.DownPx * handle.AcrossTooPx);
        var a = Round(((acrossPx * handle.DownTooPx) - (downPx * handle.AcrossTooPx)) / area, handle.AcrossPx, handle.DownPx);
        var b = Round(((handle.AcrossPx * downPx) - (handle.DownPx * acrossPx)) / area, handle.AcrossTooPx, handle.DownTooPx);

        return new ElectrodeStep('c', Math.Max(Math.Abs(a), Math.Abs(b)), [0.0, 0.0, 0.0]) { Corner = change with { ByMm = [a, b] } };

        static double Round(double mm, double x, double y)
        {
            var step = ElectrodeDrag.StepMm(Math.Sqrt((x * x) + (y * y)));

            return Math.Round(Math.Round(mm / step) * step, 9);
        }
    }

    // The corners of one copy, a drag's change made: of the whole electrode, or of one corner of it.
    private static List<Point> Standing(DeclaredElectrode electrode, string copy, char along, ElectrodeStep? step)
    {
        if (!electrode.Drawn.TryGetValue(along, out var copies) || copies.Count == 0)
        {
            return [];
        }

        var (first, second) = ElectrodeCommand.Across("xyz".IndexOf(along, StringComparison.Ordinal));
        var by = step is { Face: null, Corner: null } ? step.ByMm : [0.0, 0.0, 0.0];
        var which = Math.Max(0, electrode.Parts.ToList().FindIndex(p => p.Name == copy));
        var points = copies[Math.Min(which, copies.Count - 1)].Select(p => new Point(p.A + by[first], p.B + by[second], p.Entry, p.Corner)).ToList();

        if (step?.Corner is not { } change || points.FindIndex(p => p.Entry == change.Number - 1) is not (>= 0 and var at))
        {
            return points;
        }

        var held = points[at];

        if (change.Adds)
        {
            var next = points[(at + 1) % points.Count];

            points.Insert(at + 1, new Point((0.5 * (held.A + next.A)) + change.ByMm[0], (0.5 * (held.B + next.B)) + change.ByMm[1], held.Entry, true));
        }
        else
        {
            points[at] = held with { A = held.A + change.ByMm[0], B = held.B + change.ByMm[1] };
        }

        return points;
    }

    // Where the outline's two ends are along the axis it runs along: a cross-section's are the picture's own choice.
    private static (double Low, double High)? Ends(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, ElectrodeHolding selected, DeclaredElectrode electrode, char along, ElectrodeStep? step)
    {
        if (electrode.Radial)
        {
            return (1.0, 1.0);
        }

        var axis = "xyz".IndexOf(along, StringComparison.Ordinal);

        if (electrode.Parts.Count > 0 && electrode.Parts[0].Low.Length > axis)
        {
            var part = ElectrodeHandles.PartOf(electrode, selected.Name);
            var (low, high) = ElectrodeHandles.Stands(electrode, selected.Name, step, part.Low, part.High);

            return (low[axis], high[axis]);
        }

        var box = ViewportPicture.Selection(scene, hidden, selected);

        if (box.Count == 0)
        {
            return null;
        }

        var deep = box[0].PointsMm.Where((_, i) => i % 3 == 2).ToList();

        return (deep.Min(), deep.Max());
    }

    private static double Depth(DeclaredElectrode electrode, char along, IReadOnlyList<double> matrix, double end) =>
        electrode.Radial ? 0.0 : matrix[(4 * "xyz".IndexOf(along, StringComparison.Ordinal)) + 2] * end;

    private static double Area(((double X, double Y) One, (double X, double Y) Two) ways) => (ways.One.X * ways.Two.Y) - (ways.One.Y * ways.Two.X);

    // Which way in space each of the outline's two directions is. A ring's second is outward, as this picture shows it.
    private static (double[] One, double[] Two) Directions(DeclaredElectrode electrode, char along, IReadOnlyList<double> matrix)
    {
        var (first, second) = ElectrodeCommand.Across("xyz".IndexOf(along, StringComparison.Ordinal));
        var (one, two) = (new double[3], new double[3]);

        (one[first], two[second]) = (1.0, 1.0);

        return (one, electrode.Radial ? ElectrodeDrag.Outward(matrix, [0.0, 0.0, 0.0]) : two);
    }

    private static ((double X, double Y) One, (double X, double Y) Two) Ways(
        DeclaredElectrode electrode, char along, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var (one, two) = Directions(electrode, along, matrix);

        return (Pixels(one, matrix, widthPx, heightPx), Pixels(two, matrix, widthPx, heightPx));
    }

    private static (double X, double Y) Pixels(double[] d, IReadOnlyList<double> matrix, double widthPx, double heightPx) => (
        0.5 * widthPx * ((matrix[0] * d[0]) + (matrix[4] * d[1]) + (matrix[8] * d[2])),
        -0.5 * heightPx * ((matrix[1] * d[0]) + (matrix[5] * d[1]) + (matrix[9] * d[2])));

    // Where a point of the outline is on the picture. A ring's end is which side of the axis, 1 or -1.
    private static Func<double, double, double, (double X, double Y)> Place(
        DeclaredElectrode electrode, char along, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var (one, two) = Directions(electrode, along, matrix);
        var axis = "xyz".IndexOf(along, StringComparison.Ordinal);

        return (a, b, end) =>
        {
            double[] at = [.. one.Zip(two, (p, q) => (a * p) + (b * q * (electrode.Radial ? end : 1.0)))];

            if (!electrode.Radial)
            {
                at[axis] += end;
            }

            var (x, y) = Pixels(at, matrix, widthPx, heightPx);

            return ((0.5 * widthPx * (1.0 + matrix[12])) + x, (0.5 * heightPx * (1.0 - matrix[13])) + y);
        };
    }
}
