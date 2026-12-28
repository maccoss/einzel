using Einzel.Core.Errors;

namespace Einzel.Core.Model;

/// <summary>
/// Refuses two conductors that occupy the same space and disagree about what they
/// hold.
/// </summary>
/// <remarks>
/// <para>
/// A Dirichlet mask is built by writing each electrode's nodes in turn, so where
/// two overlap the last one written wins. Where both hold the same potential and
/// the same drive that is harmless and often deliberate - a shape assembled from
/// overlapping primitives is a legitimate way to build a fillet or a shoulder. Where
/// they <em>disagree</em> it is ill-posed: the region is simultaneously at +V and
/// -V, the solve silently picks one, and the field it returns is the field of a
/// geometry nobody described.
/// </para>
/// <para>
/// Found by building a multipole guide. Denison's rod ratio of 1.1468 is the
/// classical value for a <em>quadrupole</em>, and applying it to six or eight rods
/// puts them through one another - the rods at 1.1468 need a center circle 9.17 mm
/// across and a hexapole gives them 8.59 mm. That solved, converged in eight cycles,
/// and produced an acceptance measurement that was really a measurement of rods
/// closing in on the axis.
/// </para>
/// <para>
/// Only the shape pairs that can be tested exactly are tested: disk against disk,
/// rectangle against rectangle, and disk against rectangle. An edge profile lives on
/// the domain boundary and is skipped, which is a stated gap rather than an
/// oversight - a boundary profile and an interior electrode that touch are a
/// different question from two interior conductors intersecting.
/// </para>
/// </remarks>
public static class ElectrodeOverlap
{
    /// <summary>Checks a solved 2D geometry for contradictory overlaps.</summary>
    /// <param name="electrodes">The compiled electrodes, in declaration order.</param>
    /// <param name="stages">The timed states, empty when the geometry holds one.</param>
    /// <param name="path">JSON Pointer to the solve block, for the error object.</param>
    /// <param name="errors">Where a violation is recorded.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// <b>Over every state the instrument has, not over the one it is declared in.</b>
    /// A stage may change what an electrode holds - that is what a stage is for - and
    /// may not change where it is, which <c>SameGeometry</c> enforces. So "do these two
    /// agree" has as many answers as there are states, and asking it of the base state
    /// alone is a proxy that stops being equivalent the moment a document declares a
    /// sequence: two conductors sharing metal at one potential while held, and at two
    /// while pushing, would be a field of a geometry nobody described for exactly the
    /// duration of the push. The geometry is fixed across states, so the intersection
    /// test is still done once per pair.
    /// </remarks>
    public static void Check(
        IReadOnlyList<CompiledElectrode> electrodes,
        IReadOnlyList<CompiledStage> stages,
        string path,
        List<EinzelError> errors)
    {
        ArgumentNullException.ThrowIfNull(electrodes);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(errors);

        var states = StatesOf(electrodes, stages);

        for (var i = 0; i < electrodes.Count; i++)
        {
            for (var j = i + 1; j < electrodes.Count; j++)
            {
                var disagreeing = states.FirstOrDefault(s => !Agrees(s[i], s[j]));

                if (disagreeing is null || !Intersects(electrodes[i], electrodes[j]))
                {
                    continue;
                }

                var a = disagreeing[i];
                var b = disagreeing[j];

                var when = ReferenceEquals(disagreeing, electrodes)
                    ? string.Empty
                    : $" during '{Named(stages, disagreeing)}'";

                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{path}/electrodes",
                    Constraint =
                        $"'{a.Name}' and '{b.Name}' occupy the same space and hold different "
                        + $"excitations{when}: {Describe(a)} against {Describe(b)}",
                    Suggestion =
                        "two conductors cannot be in one place at two potentials, and a mask built "
                        + "from them keeps whichever was written last - so the solve would return "
                        + "the field of a geometry nobody described. Move them apart or make them "
                        + "agree. A common cause is a rod ratio carried over from a different pole "
                        + "count: the largest non-overlapping ratio is sin(pi/N) / (1 - sin(pi/N)), "
                        + "which is 2.414 for four rods, 1.000 for six and 0.620 for eight",
                });

                // One report per geometry rather than one per pair: a ratio that is
                // wrong makes every adjacent pair wrong, and a list of nine
                // identical complaints is harder to read than one.
                return;
            }
        }
    }

    /// <summary>Every state a geometry's electrodes are ever in.</summary>
    /// <param name="electrodes">The compiled electrodes, in declaration order.</param>
    /// <param name="stages">The timed states, empty when the geometry holds one.</param>
    /// <returns>
    /// The declared state first, then each stage, then each ramping stage's far end, each
    /// indexed as <paramref name="electrodes"/> is.
    /// </returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// Public so the one other question asked of a pair - whether a mesh node sits on a
    /// face they share - is asked over the same states rather than a second list of them.
    /// Base first, so an unsequenced geometry is reported exactly as it was before stages
    /// were considered.
    /// </remarks>
    public static IReadOnlyList<IReadOnlyList<CompiledElectrode>> StatesOf(
        IReadOnlyList<CompiledElectrode> electrodes, IReadOnlyList<CompiledStage> stages)
    {
        ArgumentNullException.ThrowIfNull(electrodes);
        ArgumentNullException.ThrowIfNull(stages);

        return IHeldElectrode.States(electrodes, stages.Select(stage => (stage.Electrodes, stage.EndElectrodes)));
    }

    /// <summary>Which stage a set of electrodes came from, for the message.</summary>
    private static string Named(
        IReadOnlyList<CompiledStage> stages, IReadOnlyList<CompiledElectrode> state)
    {
        foreach (var stage in stages)
        {
            if (ReferenceEquals(stage.Electrodes, state)
                || ReferenceEquals(stage.EndElectrodes, state))
            {
                return stage.Name;
            }
        }

        return "a stage";
    }

    /// <summary>Whether two electrodes hold the same thing, so overlapping is harmless.</summary>
    /// <param name="a">One electrode.</param>
    /// <param name="b">The other.</param>
    /// <returns>Whether the potential and every tap agree exactly.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// Over <em>every</em> tap, not over the first. An electrode may be fed by more
    /// than one generator, and comparing <c>DriveAmplitude</c> - which is the first
    /// tap - would call two electrodes identical when they agreed about the main RF
    /// and differed about a supplementary excitation. The mask keeps whichever was
    /// written last, so that is a field of a geometry nobody described, arrived at
    /// through the one check that exists to prevent it.
    /// </remarks>
    public static bool Agrees(CompiledElectrode a, CompiledElectrode b) => IHeldElectrode.Agree(a, b);

    private static string Describe(CompiledElectrode e) =>
        e.IsDriven
            ? $"{e.Potential:G6} V DC with "
                + string.Join(
                    ", ",
                    e.Taps.Select(t =>
                        $"{t.Amplitude:G6} V of drive {t.Drive} at phase {t.Phase:G4}"))
            : $"{e.Potential:G6} V";

    /// <summary>Whether two electrodes share any point.</summary>
    /// <remarks>
    /// Exact for the pairs it handles, and false for the pairs it does not. A test
    /// that guessed at an edge profile would be a test that sometimes refuses a
    /// legitimate geometry, which is worse than one that sometimes misses.
    /// </remarks>
    private static bool Intersects(CompiledElectrode a, CompiledElectrode b) =>
        SolidsIntersect(a, b) && ((a.Holes.Count == 0 && b.Holes.Count == 0) || SharesMetal(a, b));

    /// <summary>How many points a side the search for shared metal asks.</summary>
    private const int WitnessSteps = 96;

    /// <summary>
    /// Whether two electrodes whose declared shapes overlap still share metal once their
    /// holes are cut: a rod through a bore overlaps the block as declared and none of its
    /// metal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A search for a point strictly inside both, and not a proof that there is none</b>,
    /// which is the volume check's answer to the same question and for the same reason: this
    /// guard may miss an overlap and must never refuse a geometry that has none. A point
    /// inside both is a proof; finding none is "no violation found".
    /// </para>
    /// <para>
    /// Asked on a lattice over the box the two share, which is as small as the smaller of
    /// them, so a thin rod in a wide block is searched at the rod's own scale. Shared metal
    /// thinner than a ninety-sixth of that box can be missed. "Strictly inside" is by a
    /// billionth of the box, so a rod that just fits its bore, wall to wall, shares nothing.
    /// </para>
    /// </remarks>
    private static bool SharesMetal(CompiledElectrode a, CompiledElectrode b)
    {
        var (aMinX, aMinY, aMaxX, aMaxY) = Box(a);
        var (bMinX, bMinY, bMaxX, bMaxY) = Box(b);

        var minX = Math.Max(aMinX, bMinX);
        var minY = Math.Max(aMinY, bMinY);
        var maxX = Math.Min(aMaxX, bMaxX);
        var maxY = Math.Min(aMaxY, bMaxY);

        if (maxX < minX || maxY < minY)
        {
            return false;
        }

        var tolerance = 1e-9 * Math.Max(Math.Max(maxX - minX, maxY - minY), double.Epsilon);

        // Cell middles, so no probe lies on the box's own edge, where a face often is.
        for (var j = 0; j < WitnessSteps; j++)
        {
            var y = minY + ((j + 0.5) * (maxY - minY) / WitnessSteps);

            for (var i = 0; i < WitnessSteps; i++)
            {
                var x = minX + ((i + 0.5) * (maxX - minX) / WitnessSteps);

                if (a.SignedDistance(x, y) < -tolerance && b.SignedDistance(x, y) < -tolerance)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The box round a shape that has an inside.</summary>
    private static (double MinX, double MinY, double MaxX, double MaxY) Box(CompiledElectrode electrode) =>
        electrode.Shape == ElectrodeShape.Disk
            ? (electrode.CenterX - electrode.Radius, electrode.CenterY - electrode.Radius,
                electrode.CenterX + electrode.Radius, electrode.CenterY + electrode.Radius)
            : (electrode.MinX, electrode.MinY, electrode.MaxX, electrode.MaxY);

    /// <summary>Whether the two shapes as declared, their holes not yet cut, overlap.</summary>
    private static bool SolidsIntersect(CompiledElectrode a, CompiledElectrode b) =>
        (a.Shape, b.Shape) switch
        {
            (ElectrodeShape.Disk, ElectrodeShape.Disk) => DiskDisk(a, b),
            (ElectrodeShape.Rectangle, ElectrodeShape.Rectangle) => RectangleRectangle(a, b),
            (ElectrodeShape.Disk, ElectrodeShape.Rectangle) => DiskRectangle(a, b),
            (ElectrodeShape.Rectangle, ElectrodeShape.Disk) => DiskRectangle(b, a),
            (ElectrodeShape.Polygon, ElectrodeShape.Polygon) => PolygonPolygon(a.Vertices, b.Vertices),
            (ElectrodeShape.Polygon, ElectrodeShape.Disk) => PolygonDisk(a, b),
            (ElectrodeShape.Disk, ElectrodeShape.Polygon) => PolygonDisk(b, a),
            (ElectrodeShape.Polygon, ElectrodeShape.Rectangle) => PolygonPolygon(a.Vertices, Corners(b)),
            (ElectrodeShape.Rectangle, ElectrodeShape.Polygon) => PolygonPolygon(Corners(a), b.Vertices),
            _ => false,
        };

    private static IReadOnlyList<(double X, double Y)> Corners(CompiledElectrode rectangle) =>
        [(rectangle.MinX, rectangle.MinY), (rectangle.MaxX, rectangle.MinY), (rectangle.MaxX, rectangle.MaxY), (rectangle.MinX, rectangle.MaxY)];

    /// <summary>
    /// Whether a disk's interior reaches into a polygon: its center is nearer the
    /// polygon than its radius. Tangency is allowed, as for two disks.
    /// </summary>
    private static bool PolygonDisk(CompiledElectrode polygon, CompiledElectrode disk) =>
        polygon.SolidDistance(disk.CenterX, disk.CenterY) < disk.Radius * (1.0 - 1e-12);

    /// <summary>
    /// Whether two polygons share interior: an edge of one crosses an edge of the
    /// other properly, or a vertex or the middle of an edge of one lies strictly inside the other.
    /// </summary>
    /// <remarks>
    /// Proper crossings and strict containment, so two polygons sharing an edge -
    /// the two halves of a slotted rod with the slot closed, say - are tangent
    /// rather than overlapping, which is the same allowance two touching disks get.
    /// A vertex on the other's surface, to rounding, counts as touching.
    /// </remarks>
    private static bool PolygonPolygon(IReadOnlyList<(double X, double Y)> a, IReadOnlyList<(double X, double Y)> b)
    {
        var slack = Slack(a, b);

        for (var i = 0; i < a.Count; i++)
        {
            var (ax, ay) = a[i];
            var (bx, by) = a[(i + 1) % a.Count];
            for (var j = 0; j < b.Count; j++)
            {
                var (cx, cy) = b[j];
                var (dx, dy) = b[(j + 1) % b.Count];
                var d1 = ((bx - ax) * (cy - ay)) - ((by - ay) * (cx - ax));
                var d2 = ((bx - ax) * (dy - ay)) - ((by - ay) * (dx - ax));
                var d3 = ((dx - cx) * (ay - cy)) - ((dy - cy) * (ax - cx));
                var d4 = ((dx - cx) * (by - cy)) - ((dy - cy) * (bx - cx));

                // Each is a distance from the other's line times that line's length, so each
                // is held to the slack times that length: an end this near is on the line.
                var nearA = slack * Math.Sqrt(((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay)));
                var nearC = slack * Math.Sqrt(((dx - cx) * (dx - cx)) + ((dy - cy) * (dy - cy)));

                if (((d1 > nearA && d2 < -nearA) || (d1 < -nearA && d2 > nearA))
                    && ((d3 > nearC && d4 < -nearC) || (d3 < -nearC && d4 > nearC)))
                {
                    return true;
                }
            }
        }

        // The middles of the edges too: two outlines of one height overlapping end to end have
        // every corner on the other's edge, and no edge crosses another.
        return StrictlyInside([.. a, .. Middles(a)], b) || StrictlyInside([.. b, .. Middles(b)], a);
    }

    private static IEnumerable<(double X, double Y)> Middles(IReadOnlyList<(double X, double Y)> outline) =>
        outline.Select((p, k) => (0.5 * (p.X + outline[(k + 1) % outline.Count].X), 0.5 * (p.Y + outline[(k + 1) % outline.Count].Y)));

    private static bool StrictlyInside(IReadOnlyList<(double X, double Y)> points, IReadOnlyList<(double X, double Y)> outline)
    {
        var probe = new CompiledElectrode { Name = "probe", Shape = ElectrodeShape.Polygon, Vertices = outline };
        var scale = 0.0;
        foreach (var (x, y) in outline)
        {
            scale = Math.Max(scale, Math.Max(Math.Abs(x), Math.Abs(y)));
        }

        // Strictly, with a tolerance scaled to the geometry: a shared vertex lands
        // at a distance of rounding noise, not of zero.
        var tolerance = 1e-12 * Math.Max(scale, 1e-12);
        foreach (var (x, y) in points)
        {
            if (probe.SignedDistance(x, y) < -tolerance)
            {
                return true;
            }
        }

        return false;
    }

    private static bool DiskDisk(CompiledElectrode a, CompiledElectrode b)
    {
        var dx = a.CenterX - b.CenterX;
        var dy = a.CenterY - b.CenterY;
        var reach = a.Radius + b.Radius;

        // Strictly inside, so two rods exactly touching are allowed: tangency is a
        // legitimate design and a floating-point equality is a poor thing to refuse
        // on.
        return (dx * dx) + (dy * dy) < reach * reach * (1.0 - 1e-12);
    }

    /// <summary>
    /// Whether two rectangles share area. Flush is allowed as tangency is, and flush is to
    /// rounding: a face at 0.1 + 0.2 and one at 0.3 are the same face written two ways.
    /// </summary>
    private static bool RectangleRectangle(CompiledElectrode a, CompiledElectrode b)
    {
        var slack = Slack(Corners(a), Corners(b));

        return a.MinX < b.MaxX - slack && b.MinX < a.MaxX - slack && a.MinY < b.MaxY - slack && b.MinY < a.MaxY - slack;
    }

    /// <summary>How near two surfaces are the same surface: rounding, at the size of the coordinates it happens in.</summary>
    private static double Slack(IReadOnlyList<(double X, double Y)> a, IReadOnlyList<(double X, double Y)> b) =>
        1e-12 * a.Concat(b).Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));

    private static bool DiskRectangle(CompiledElectrode disk, CompiledElectrode rectangle)
    {
        var x = Math.Clamp(disk.CenterX, rectangle.MinX, rectangle.MaxX);
        var y = Math.Clamp(disk.CenterY, rectangle.MinY, rectangle.MaxY);

        var dx = disk.CenterX - x;
        var dy = disk.CenterY - y;

        return (dx * dx) + (dy * dy) < disk.Radius * disk.Radius * (1.0 - 1e-12);
    }
}
