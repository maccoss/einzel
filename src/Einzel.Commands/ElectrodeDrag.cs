namespace Einzel.Commands;

/// <summary>How far a drag across the picture takes an electrode, or one face of it.</summary>
/// <param name="Axis">The axis it goes along: <c>x</c>, <c>y</c> or <c>z</c>, or <c>r</c> for a radius.</param>
/// <param name="Mm">How far, in millimeters, in the model's own direction; or how many degrees about the axis, where <see cref="Facing"/> or <see cref="Turned"/> is set.</param>
/// <param name="ByMm">The same as x, y and z, as <see cref="ElectrodeCommand.Move"/> takes it.</param>
public sealed record ElectrodeStep(char Axis, double Mm, IReadOnlyList<double> ByMm)
{
    /// <summary>
    /// The face that goes, of <see cref="ElectrodeCommand.Faces"/>, where the electrode is being resized and
    /// <see cref="Mm"/> is how much larger it is; null where the whole of it goes.
    /// </summary>
    public string? Face { get; init; }

    /// <summary>What is done to one corner of its outline, where that is what goes; <see cref="Mm"/> is then the farther of the two ways it goes.</summary>
    public CornerChange? Corner { get; init; }

    /// <summary>The way a source, a detector or a plane is turned to point, where it is turned and not moved.</summary>
    public IReadOnlyList<double>? Facing { get; init; }

    /// <summary>Whether the electrode is turned about its own middle, by <see cref="Mm"/> degrees about <see cref="Axis"/>, and not moved.</summary>
    public bool Turned { get; init; }

    /// <summary>Whether another step takes the electrode to the same place.</summary>
    /// <param name="other">The other, or null.</param>
    /// <returns>True where they are the same change.</returns>
    public bool Same(ElectrodeStep? other) => other is not null && other.Face == Face && other.Turned == Turned && (!Turned || other.Axis == Axis) && (Corner is null ? other.Corner is null : Corner.Same(other.Corner)) && (Facing is null ? other.Facing is null : other.Facing?.SequenceEqual(Facing) == true) && other.ByMm.SequenceEqual(ByMm) && other.Mm == Mm;
}

/// <summary>
/// Turns a drag of the mouse into a move of an electrode, and draws where it would go.
/// </summary>
/// <remarks>
/// <para>
/// <b>One axis at a time.</b> A picture has two directions and an instrument three, so in an angled
/// view a free drag has no one meaning. An electrode goes along whichever of its axes runs most
/// nearly the way the mouse went, and a second drag does the other. It is also what is wanted: a
/// plate is brought nearer or moved across, seldom both at once.
/// </para>
/// <para>
/// <b>In round steps.</b> A step is one, two or five times a power of ten, whichever is a few pixels
/// at this zoom, so a drag gives 1.5 mm and not 1.4837. Zoom in for a finer one, or type it.
/// </para>
/// </remarks>
public static class ElectrodeDrag
{
    /// <summary>The fewest pixels a step covers.</summary>
    public const double StepPixels = 3.0;

    /// <summary>
    /// An axis seen more nearly end on than this, against the least foreshortened one, is not dragged
    /// along: a pixel of it would be many millimeters.
    /// </summary>
    public const double SeenAtLeast = 0.25;

    private static readonly double[] Steps = [1.0, 2.0, 5.0, 10.0];

    /// <summary>The move a drag asks for.</summary>
    /// <param name="electrode">What is being dragged.</param>
    /// <param name="grabbedMm">The point of it the drag began on.</param>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The move, or null where the electrode cannot go any way this view shows.</returns>
    public static ElectrodeStep? Along(
        DeclaredElectrode electrode, (double X, double Y, double Z) grabbedMm, IReadOnlyList<double> matrix,
        double widthPx, double heightPx, double acrossPx, double downPx)
    {
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(matrix);

        double[] grabbed = [grabbedMm.X, grabbedMm.Y, grabbedMm.Z];

        return Along(
            electrode.Axes.Select(axis => (axis, axis == 'y' && electrode.Radial
                ? Outward(matrix, grabbed)
                : Direction(electrode, "xyz".IndexOf(axis, StringComparison.Ordinal), grabbed))),
            matrix, widthPx, heightPx, acrossPx, downPx);
    }

    /// <summary>The move a drag asks for of something that may go some ways and not others.</summary>
    /// <param name="ways">The axes it may go along, each with which way in space that is.</param>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="acrossPx">How far right the mouse has gone.</param>
    /// <param name="downPx">How far down.</param>
    /// <returns>The move, or null where it cannot go any way this view shows.</returns>
    internal static ElectrodeStep? Along(
        IEnumerable<(char Axis, double[] Way)> ways, IReadOnlyList<double> matrix,
        double widthPx, double heightPx, double acrossPx, double downPx)
    {
        var seen = new List<(char Axis, double X, double Y, double Length)>();

        foreach (var (axis, d) in ways)
        {
            var x = 0.5 * widthPx * ((matrix[0] * d[0]) + (matrix[4] * d[1]) + (matrix[8] * d[2]));
            var y = -0.5 * heightPx * ((matrix[1] * d[0]) + (matrix[5] * d[1]) + (matrix[9] * d[2]));

            seen.Add((axis, x, y, Math.Sqrt((x * x) + (y * y))));
        }

        // The scale of the picture: every axis the instrument has, not only those this may go along.
        var scale = Scale(matrix, widthPx, heightPx);

        seen.RemoveAll(s => !(s.Length >= SeenAtLeast * scale) || s.Length == 0.0);

        if (seen.Count == 0)
        {
            return null;
        }

        var best = seen.MaxBy(s => Math.Abs((s.X * acrossPx) + (s.Y * downPx)) / s.Length);
        var step = StepMm(best.Length);
        var mm = Math.Round(((best.X * acrossPx) + (best.Y * downPx)) / (best.Length * best.Length) / step) * step;

        // The rounding of the product, not of the drag: 3 steps of 0.1 are 0.3.
        mm = Math.Round(mm, 9);

        var by = new double[3];
        by["xyz".IndexOf(best.Axis, StringComparison.Ordinal)] = mm;

        return new ElectrodeStep(best.Axis, mm, by);
    }

    /// <summary>How many pixels a millimeter covers along whichever axis of the instrument is seen best.</summary>
    internal static double Scale(IReadOnlyList<double> matrix, double widthPx, double heightPx) =>
        Enumerable.Range(0, 3).Max(a => Math.Sqrt(
            Math.Pow(0.5 * widthPx * matrix[4 * a], 2) + Math.Pow(0.5 * heightPx * matrix[(4 * a) + 1], 2)));

    /// <summary>The round step for a scale.</summary>
    /// <param name="pixelsPerMm">How many pixels a millimeter covers.</param>
    /// <returns>One, two or five times a power of ten, covering at least <see cref="StepPixels"/>.</returns>
    public static double StepMm(double pixelsPerMm)
    {
        var least = StepPixels / pixelsPerMm;
        var decade = Math.Pow(10.0, Math.Floor(Math.Log10(least)));

        return Steps.First(m => m * decade >= least * (1.0 - 1e-9)) * decade;
    }

    /// <summary>The box round the selected electrode, where a drag would put it, as lines on the picture; its own outline while a corner is dragged.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="hidden">Names left out of it.</param>
    /// <param name="selected">The electrode drawn as selected.</param>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="step">The move, or the change of size; null for where it is.</param>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <returns>Each line as x and y pairs in pixels, from the top left.</returns>
    public static IReadOnlyList<IReadOnlyList<double>> Outline(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, ElectrodeHolding selected, DeclaredElectrode electrode,
        ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(electrode);
        ArgumentNullException.ThrowIfNull(matrix);

        if (step?.Corner is { } corner && electrode.Outlines.Length > 0)
        {
            return ElectrodeOutline.Lines(
                scene, hidden, selected, electrode, corner.Along?[0] ?? electrode.Outlines[0], step, matrix, widthPx, heightPx);
        }

        var lines = new List<IReadOnlyList<double>>();
        var byMm = step?.ByMm ?? [0.0, 0.0, 0.0];

        // Four lines a box, the first of them round its two ends, so its middle is that line's.
        foreach (var box in ViewportPicture.Selection(scene, hidden, selected).Chunk(4))
        {
            var ends = box[0].PointsMm;
            double[] low = [.. Enumerable.Range(0, 3).Select(a => ends.Where((_, i) => i % 3 == a).Min())];
            double[] high = [.. Enumerable.Range(0, 3).Select(a => ends.Where((_, i) => i % 3 == a).Max())];
            double[] middle = [.. low.Zip(high, (a, b) => 0.5 * (a + b))];
            var off = ViewportPicture.StandoffWithin([.. high.Zip(low, (b, a) => b - a)]);

            if ((step is { Turned: true } && electrode.Blocks.Count > 0) || electrode.Own.Count > 0)
            {
                lines.AddRange(ElectrodeTurn.Taken(box, electrode, selected.Name, step).Select(line => OnPicture(line, matrix, widthPx, heightPx)));
                break;
            }

            // One box for the electrode and its image where they meet at the mirror, and then each end goes its own way.
            var both = electrode.MirrorXMm is { } plane && low[0] + off < plane - 1e-9 && high[0] - off > plane + 1e-9;

            double[] Taken(double x, double y, double z)
            {
                x += Direction(electrode, 0, both ? [x, y, z] : middle)[0] * byMm[0];

                if (step?.Face is not null)
                {
                    return [.. ElectrodeHandles.Grown(electrode, selected.Name, step, low, high, [x, y, z])];
                }

                // A ring moved out is a larger ring: its box grows on every side.
                return electrode.Radial
                    ? [x, y + (Math.Sign(y) * byMm[1]), z + (Math.Sign(z) * byMm[1])]
                    : [x, y + byMm[1], z + (byMm.Count > 2 ? byMm[2] : 0.0)];
            }

            // The box stands off its metal by a share of the metal's size, which a resize changes.
            var (first, last) = (Taken(low[0], low[1], low[2]), Taken(high[0], high[1], high[2]));
            var further = ViewportPicture.StandoffWithin([.. last.Zip(first, (b, a) => Math.Abs(b - a))]) - off;

            foreach (var line in box)
            {
                var drawn = new double[line.PointsMm.Count / 3 * 2];

                for (var i = 0; i < drawn.Length / 2; i++)
                {
                    double[] from = [line.PointsMm[3 * i], line.PointsMm[(3 * i) + 1], line.PointsMm[(3 * i) + 2]];
                    var taken = Taken(from[0], from[1], from[2]);
                    var (x, y, z) = (
                        taken[0] + (Math.Sign(from[0] - middle[0]) * further),
                        taken[1] + (Math.Sign(from[1] - middle[1]) * further),
                        taken[2] + (Math.Sign(from[2] - middle[2]) * further));

                    drawn[2 * i] = 0.5 * widthPx * (1.0 + (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12]);
                    drawn[(2 * i) + 1] = 0.5 * heightPx * (1.0 - (matrix[1] * x) - (matrix[5] * y) - (matrix[9] * z) - matrix[13]);
                }

                lines.Add(drawn);
            }
        }

        return lines;
    }

    /// <summary>An electrode that is selected, as it is drawn over the picture: its outline, its handles, and a line from it to the one it is turned by.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="hidden">Names left out of it.</param>
    /// <param name="selected">The electrode drawn as selected.</param>
    /// <param name="electrode">Its declaration.</param>
    /// <param name="step">What a drag has done to it, or null.</param>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="outline">The axis its outline runs along, where it is being shaped by its corners.</param>
    /// <returns>The lines and the handles.</returns>
    public static (IReadOnlyList<IReadOnlyList<double>> Lines, IReadOnlyList<ElectrodeHandle> Handles) Selected(
        ViewportOutcome scene, IReadOnlySet<string>? hidden, ElectrodeHolding selected, DeclaredElectrode electrode,
        ElectrodeStep? step, IReadOnlyList<double> matrix, double widthPx, double heightPx, char? outline = null)
    {
        var lines = Outline(scene, hidden, selected, electrode, step, matrix, widthPx, heightPx);
        var handles = ElectrodeHandles.Of(scene, hidden, selected, electrode, step, matrix, widthPx, heightPx, outline);

        return (handles.FirstOrDefault(h => h.Turning is not null) is { } turn ? [.. lines, ElectrodeTurn.Stem(turn, step)] : lines, handles);
    }

    private static double[] OnPicture(double[] pointsMm, IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        var drawn = new double[pointsMm.Length / 3 * 2];

        for (var i = 0; i < drawn.Length / 2; i++)
        {
            var (x, y, z) = (pointsMm[3 * i], pointsMm[(3 * i) + 1], pointsMm[(3 * i) + 2]);

            drawn[2 * i] = 0.5 * widthPx * (1.0 + (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12]);
            drawn[(2 * i) + 1] = 0.5 * heightPx * (1.0 - (matrix[1] * x) - (matrix[5] * y) - (matrix[9] * z) - matrix[13]);
        }

        return drawn;
    }

    /// <summary>
    /// Whether a place on the picture takes hold of an electrode by its outline, for one that cannot
    /// be clicked because it is inside others.
    /// </summary>
    /// <param name="outline">Its outline, from <see cref="Outline"/>.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="xPx">The place, from the left.</param>
    /// <param name="yPx">From the top.</param>
    /// <returns>
    /// True inside the outline of an electrode covering less than <see cref="HeldByOutline"/> of the
    /// picture. A larger one is taken hold of by its metal, or there would be nowhere left to turn
    /// the picture from.
    /// </returns>
    public static bool Holds(
        IReadOnlyList<IReadOnlyList<double>> outline, double widthPx, double heightPx, double xPx, double yPx)
    {
        ArgumentNullException.ThrowIfNull(outline);

        // A few pixels to spare, since the outline of a thin ring seen from its side is a line.
        const double Spare = 5.0;

        return outline.Chunk(4).Where(box => box.Length == 4).Any(box =>
        {
            var xs = box.SelectMany(l => l.Where((_, i) => i % 2 == 0)).ToList();
            var ys = box.SelectMany(l => l.Where((_, i) => i % 2 == 1)).ToList();

            return (xs.Max() - xs.Min()) * (ys.Max() - ys.Min()) < HeldByOutline * widthPx * heightPx
                && xPx >= xs.Min() - Spare && xPx <= xs.Max() + Spare && yPx >= ys.Min() - Spare && yPx <= ys.Max() + Spare;
        });
    }

    /// <summary>The share of the picture an electrode may cover and still be held by its outline.</summary>
    public const double HeldByOutline = 0.05;

    // Which way in space the part of the electrode at a point goes when the declaration goes along an axis.
    private static double[] Direction(DeclaredElectrode electrode, int axis, double[] at)
    {
        if (axis == 0)
        {
            // The mirror image goes the other way.
            var image = electrode is { MirrorXMm: { } plane, LowMm: { } low, HighMm: { } high }
                && Math.Sign(at[0] - plane) * Math.Sign((0.5 * (low[0] + high[0])) - plane) < 0;

            return [image ? -1.0 : 1.0, 0.0, 0.0];
        }

        return axis == 1 ? [0.0, 1.0, 0.0] : [0.0, 0.0, 1.0];
    }

    /// <summary>Which way in space is outward for a ring, as this picture shows it.</summary>
    /// <remarks>
    /// Straight across the ring's axis on the screen, toward the side it was taken hold of. The way
    /// from the axis to the very point taken hold of points at the viewer for the near side of a tube,
    /// so a tube grabbed by its middle could not be made wider at all. Looking along the axis there is
    /// no such way across, and there the point taken hold of does say which way is out.
    /// </remarks>
    internal static double[] Outward(IReadOnlyList<double> matrix, double[] at)
    {
        double[] right = [matrix[0], matrix[4], matrix[8]];
        double[] up = [matrix[1], matrix[5], matrix[9]];

        // The line of sight, and what is square both to it and to x.
        var sight = (
            X: (right[1] * up[2]) - (right[2] * up[1]),
            Y: (right[2] * up[0]) - (right[0] * up[2]),
            Z: (right[0] * up[1]) - (right[1] * up[0]));
        var whole = Math.Sqrt((sight.X * sight.X) + (sight.Y * sight.Y) + (sight.Z * sight.Z));
        var (y, z) = (sight.Z, -sight.Y);
        var across = Math.Sqrt((y * y) + (z * z));

        if (!(across > SeenAtLeast * whole))
        {
            var r = Math.Sqrt((at[1] * at[1]) + (at[2] * at[2]));

            return r > 0.0 ? [0.0, at[1] / r, at[2] / r] : [0.0, 1.0, 0.0];
        }

        (y, z) = (y / across, z / across);

        // Taken hold of on the axis itself, outward is up the screen.
        var side = (y * at[1]) + (z * at[2]);
        var upward = (up[1] * y) + (up[2] * z);
        var sign = Math.Abs(side) > 1e-9 ? Math.Sign(side) : upward < 0.0 ? -1.0 : 1.0;

        return [0.0, sign * y, sign * z];
    }
}
