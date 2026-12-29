using System.Globalization;

namespace Einzel.Core.Geometry;

/// <summary>A solid read from a STEP file, as triangles.</summary>
/// <param name="Corners">The triangles, nine numbers each, in meters.</param>
/// <param name="UnitMeters">What one unit of the file's lengths is, in meters.</param>
/// <param name="UnitFromFile">Whether the file said so itself.</param>
/// <param name="ToleranceMeters">How far a triangle may stand from the surface it was cut from.</param>
/// <param name="Solids">How many closed shells the file's solids have between them.</param>
/// <param name="Faces">How many faces were divided.</param>
internal sealed record StepPart(
    double[] Corners,
    double UnitMeters,
    bool UnitFromFile,
    double ToleranceMeters,
    int Solids,
    int Faces);

/// <summary>Reads the solids of a STEP file (ISO 10303-21, AP203, AP214 or AP242) as a closed surface of triangles.</summary>
/// <remarks>
/// <para>
/// <b>What is read.</b> A solid as a CAD program writes one: shells of faces, each face a
/// stretch of a surface bounded by edges. Faces on planes, cylinders, cones, spheres, tori and
/// B-spline surfaces are read; edges may be straight, circular, elliptical or B-spline
/// curves. A face on any other surface (one of revolution or of extrusion, an offset) is
/// refused by name, and so is a file that places parts in an assembly. Such a part is exported as STL.
/// </para>
/// <para>
/// <b>Closed by construction.</b> Each edge is divided into points once and both faces it
/// lies between are given those points, so the triangles of two faces meet corner to corner
/// and the surface has no gap for <see cref="TriangleMesh.OpenEdges"/> to find.
/// </para>
/// <para>
/// <b>As round as the tolerance.</b> A curved face becomes flat triangles standing no further
/// than the chord tolerance from it, and no circle is cut into fewer than thirty-two sides.
/// The triangles' corners are on the true surface, so the solid they bound is inside a convex
/// part by up to the tolerance and never outside it.
/// </para>
/// <para>
/// <b>Reading a format carries no obligation.</b> This is written for the purpose from the
/// published layout; no library is linked (LIC-1, RND-13).
/// </para>
/// </remarks>
internal sealed class StepReader
{
    private readonly StepFile _file;
    private readonly Dictionary<int, List<Vec3>> _edges = [];
    private readonly double _angleUnit;
    private double _tolerance;

    private StepReader(StepFile file)
    {
        _file = file;
        _angleUnit = Unit("PLANE_ANGLE_UNIT", "RADIAN").Value ?? 1.0;
    }

    /// <summary>Whether these bytes begin as a STEP file does.</summary>
    /// <param name="bytes">A file's contents.</param>
    /// <returns>True for a STEP file.</returns>
    public static bool Looks(ReadOnlySpan<byte> bytes) => StepFile.Looks(bytes);

    /// <summary>Reads a file's solids.</summary>
    /// <param name="bytes">The file's contents.</param>
    /// <param name="unitMeters">
    /// What the model says one unit of the file's lengths is, or null to take the file's own
    /// word. Where both speak they must agree.
    /// </param>
    /// <param name="toleranceMeters">
    /// How far a triangle may stand from a curved face, or null for one two-thousandth of the
    /// part's size.
    /// </param>
    /// <returns>The triangles.</returns>
    /// <exception cref="FormatException">The file is not a STEP file this reads, and why.</exception>
    public static StepPart Read(byte[] bytes, double? unitMeters, double? toleranceMeters)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var reader = new StepReader(StepFile.Parse(bytes));
        var (fromFile, conflicting) = reader.Unit("LENGTH_UNIT", "METRE");

        if (conflicting)
        {
            throw new FormatException("the file gives its lengths in more than one unit, which this reader does not sort out");
        }

        if (fromFile is null && unitMeters is null)
        {
            throw new StepUnitException();
        }

        if (fromFile is not null && unitMeters is not null
            && Math.Abs(fromFile.Value - unitMeters.Value) > 1e-9 * fromFile.Value)
        {
            throw new FormatException(string.Create(
                CultureInfo.InvariantCulture,
                $"the file says one unit of its lengths is {fromFile.Value:R} m and the model's fileUnit says {unitMeters.Value:R} m"));
        }

        var unit = fromFile ?? unitMeters!.Value;

        foreach (var record in reader._file.Records)
        {
            if (record.Has("NEXT_ASSEMBLY_USAGE_OCCURRENCE") || record.Has("MAPPED_ITEM"))
            {
                throw new FormatException(
                    "the file is an assembly, with parts placed in it, which this reader does not put together; "
                    + "export each part on its own, or the whole as one STL file");
            }
        }

        var shells = reader.Shells();

        if (shells.Count == 0)
        {
            throw new FormatException("the file holds no solid: no MANIFOLD_SOLID_BREP, BREP_WITH_VOIDS or FACETED_BREP");
        }

        var size = reader.Size();

        if (toleranceMeters is { } asked && !(asked > 0.0))
        {
            throw new FormatException("the chord tolerance is not above zero");
        }

        reader._tolerance = toleranceMeters is null ? size / 2000.0 : toleranceMeters.Value / unit;

        if (!(reader._tolerance > 0.0) || !double.IsFinite(reader._tolerance))
        {
            throw new FormatException("the file's solid has no size");
        }

        if (reader._tolerance < 1e-7 * size)
        {
            throw new FormatException(string.Create(
                CultureInfo.InvariantCulture,
                $"the chord tolerance is under a ten-millionth of the part's size ({size * unit:G4} m), which would be more triangles than can be held"));
        }

        var corners = new List<double>();
        var faces = 0;

        foreach (var (shell, reversed) in shells)
        {
            foreach (var reference in List(Part(shell, "CLOSED_SHELL", "OPEN_SHELL")[1]))
            {
                var face = reader._file.At(reference);

                try
                {
                    reader.Face(face, reversed, corners);
                }
                catch (FormatException failure)
                {
                    throw new FormatException(
                        $"face #{face.Id.ToString(CultureInfo.InvariantCulture)}: {failure.Message}", failure);
                }

                faces++;
            }
        }

        var scaled = corners.ToArray();

        for (var i = 0; i < scaled.Length; i++)
        {
            scaled[i] *= unit;
        }

        return new StepPart(scaled, unit, fromFile is not null, reader._tolerance * unit, shells.Count, faces);
    }

    private static IReadOnlyList<StepValue> Part(StepRecord record, params string[] names)
    {
        foreach (var name in names)
        {
            if (record.Part(name) is { } arguments)
            {
                return arguments;
            }
        }

        throw new FormatException(
            $"record #{record.Id.ToString(CultureInfo.InvariantCulture)} is a {record.Name} where a {names[0]} was expected");
    }

    private static IReadOnlyList<StepValue> List(StepValue value) =>
        value.Kind == StepKind.List ? value.Items : throw new FormatException("a list is expected where the file has something else");

    private static double Number(StepValue value) => value.Kind switch
    {
        StepKind.Number => value.Number,
        StepKind.Typed when value.Items.Count == 1 => Number(value.Items[0]),
        _ => throw new FormatException("a number is expected where the file has something else"),
    };

    private static bool Flag(StepValue value) =>
        value.Kind == StepKind.Word && value.Text is "T" or "F"
            ? value.IsTrue
            : throw new FormatException("a .T. or .F. is expected where the file has something else");

    /// <summary>What one of the file's units of a kind is in the standard one, read from its unit contexts.</summary>
    private (double? Value, bool Conflicting) Unit(string kind, string standard)
    {
        double? found = null;

        foreach (var record in _file.Records)
        {
            if (record.Part("GLOBAL_UNIT_ASSIGNED_CONTEXT") is not { } context)
            {
                continue;
            }

            foreach (var argument in context)
            {
                if (argument.Kind != StepKind.List)
                {
                    continue;
                }

                foreach (var reference in argument.Items)
                {
                    if (reference.Kind != StepKind.Reference || !_file[reference.Id].Has(kind))
                    {
                        continue;
                    }

                    var factor = Factor(_file[reference.Id], standard, 0);

                    if (factor is null)
                    {
                        continue;
                    }

                    if (found is not null && Math.Abs(found.Value - factor.Value) > 1e-9 * found.Value)
                    {
                        return (null, true);
                    }

                    found = factor;
                }
            }
        }

        return (found, false);
    }

    private double? Factor(StepRecord unit, string standard, int depth)
    {
        if (depth > 8)
        {
            return null;
        }

        if (unit.Part("SI_UNIT") is { } si)
        {
            // The prefix and the name are the last two arguments, however the record is written.
            if (si.Count < 2 || si[^1].Kind != StepKind.Word || si[^1].Text != standard)
            {
                return null;
            }

            return si[^2].Kind != StepKind.Word
                ? 1.0
                : si[^2].Text switch
                {
                    "EXA" => 1e18,
                    "PETA" => 1e15,
                    "TERA" => 1e12,
                    "GIGA" => 1e9,
                    "MEGA" => 1e6,
                    "KILO" => 1e3,
                    "HECTO" => 1e2,
                    "DECA" => 1e1,
                    "DECI" => 1e-1,
                    "CENTI" => 1e-2,
                    "MILLI" => 1e-3,
                    "MICRO" => 1e-6,
                    "NANO" => 1e-9,
                    "PICO" => 1e-12,
                    "FEMTO" => 1e-15,
                    "ATTO" => 1e-18,
                    _ => null,
                };
        }

        if (unit.Part("CONVERSION_BASED_UNIT") is { } conversion)
        {
            foreach (var argument in conversion)
            {
                if (argument.Kind != StepKind.Reference)
                {
                    continue;
                }

                var measure = _file[argument.Id];

                if (measure.Arguments.Count == 2 && measure.Arguments[1].Kind == StepKind.Reference
                    && measure.Arguments[0].Kind is StepKind.Number or StepKind.Typed)
                {
                    return Number(measure.Arguments[0]) * Factor(_file[measure.Arguments[1].Id], standard, depth + 1);
                }
            }
        }

        return null;
    }

    private List<(StepRecord Shell, bool Reversed)> Shells()
    {
        var shells = new List<(StepRecord Shell, bool Reversed)>();
        var seen = new HashSet<int>();

        void Take(StepValue reference)
        {
            var shell = _file.At(reference);
            var reversed = false;

            if (shell.Part("ORIENTED_CLOSED_SHELL") is { } oriented)
            {
                // The shell is the last record referred to, and the flag after it says
                // whether it is used inside out, as the wall of a hollow is.
                reversed = oriented.Count > 0 && oriented[^1].Kind == StepKind.Word && !oriented[^1].IsTrue;

                for (var i = oriented.Count - 1; i >= 0; i--)
                {
                    if (oriented[i].Kind == StepKind.Reference)
                    {
                        shell = _file[oriented[i].Id];
                        break;
                    }
                }
            }

            Part(shell, "CLOSED_SHELL", "OPEN_SHELL");

            if (seen.Add(shell.Id))
            {
                shells.Add((shell, reversed));
            }
        }

        foreach (var record in _file.Records)
        {
            if (record.Part("BREP_WITH_VOIDS") is { } voided && voided.Count >= 3)
            {
                Take(voided[1]);

                foreach (var hollow in List(voided[2]))
                {
                    Take(hollow);
                }
            }
            else if ((record.Part("MANIFOLD_SOLID_BREP") ?? record.Part("FACETED_BREP")) is { } solid && solid.Count >= 2)
            {
                Take(solid[1]);
            }
        }

        if (shells.Count == 0)
        {
            // Some programs write a solid as a model of shells; whether it is closed is found out later.
            foreach (var record in _file.Records)
            {
                if (record.Part("SHELL_BASED_SURFACE_MODEL") is { } model && model.Count >= 2)
                {
                    foreach (var shell in List(model[1]))
                    {
                        Take(shell);
                    }
                }
            }
        }

        // In the file's order, so that the same file always gives the same triangles.
        shells.Sort((a, b) => a.Shell.Id.CompareTo(b.Shell.Id));
        return shells;
    }

    /// <summary>How large the part is, roughly: the diagonal of a box round its corners and its round surfaces.</summary>
    private double Size()
    {
        var low = new Vec3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        var high = new Vec3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

        void Grow(Vec3 p, double by)
        {
            low = new Vec3(Math.Min(low.X, p.X - by), Math.Min(low.Y, p.Y - by), Math.Min(low.Z, p.Z - by));
            high = new Vec3(Math.Max(high.X, p.X + by), Math.Max(high.Y, p.Y + by), Math.Max(high.Z, p.Z + by));
        }

        foreach (var record in _file.Records)
        {
            if (record.Part("VERTEX_POINT") is { } vertex && vertex.Count >= 2)
            {
                Grow(Point(_file.At(vertex[1])), 0.0);
            }
            else if (record.Name is "CIRCLE" or "SPHERICAL_SURFACE" or "CYLINDRICAL_SURFACE" && record.Arguments.Count >= 3)
            {
                Grow(Frame(_file.At(record.Arguments[1])).Origin, Math.Abs(Number(record.Arguments[2])));
            }
            else if (record.Name == "TOROIDAL_SURFACE" && record.Arguments.Count >= 4)
            {
                Grow(
                    Frame(_file.At(record.Arguments[1])).Origin,
                    Math.Abs(Number(record.Arguments[2])) + Math.Abs(Number(record.Arguments[3])));
            }
        }

        return (high - low).Length;
    }

    // In the file's own unit, whichever that is.
    private const double FarthestPoint = 1e7;

    private static Vec3 Point(StepRecord record)
    {
        var numbers = List(Part(record, "CARTESIAN_POINT")[1]);

        // A digit lost or gained in the file makes a part the size of a planet, whose faces are then cut up without end.
        if (numbers.Any(n => !(Math.Abs(Number(n)) <= FarthestPoint)))
        {
            throw new FormatException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"a point is farther than {FarthestPoint:G1} from the file's origin, which no part is"));
        }

        return numbers.Count switch
        {
            3 => new Vec3(Number(numbers[0]), Number(numbers[1]), Number(numbers[2])),
            2 => new Vec3(Number(numbers[0]), Number(numbers[1]), 0.0),
            _ => throw new FormatException("a point has neither two coordinates nor three"),
        };
    }

    private static Vec3 Direction(StepRecord record)
    {
        var numbers = List(Part(record, "DIRECTION")[1]);

        if (numbers.Count != 3)
        {
            throw new FormatException("a direction does not have three components");
        }

        var direction = new Vec3(Number(numbers[0]), Number(numbers[1]), Number(numbers[2]));

        return direction.Length > 0.0 ? direction : throw new FormatException("a direction has no length");
    }

    private StepFrame Frame(StepRecord record)
    {
        var arguments = Part(record, "AXIS2_PLACEMENT_3D");

        return StepFrame.From(
            Point(_file.At(arguments[1])),
            arguments.Count > 2 && arguments[2].Kind == StepKind.Reference ? Direction(_file.At(arguments[2])) : null,
            arguments.Count > 3 && arguments[3].Kind == StepKind.Reference ? Direction(_file.At(arguments[3])) : null);
    }

    /// <summary>The surface a face lies on, and whether it is written here the other way up from the file.</summary>
    private (StepSurface Surface, bool Turned) Surface(StepRecord record)
    {
        var a = record.Arguments;
        StepSplineSurface? free = null;

        if (record.IsComplex && record.Part("B_SPLINE_SURFACE") is { } basis
            && record.Part("B_SPLINE_SURFACE_WITH_KNOTS") is { } knotted)
        {
            var weights = record.Part("RATIONAL_B_SPLINE_SURFACE") is { } rational ? rational[0] : null;
            free = Spline(basis[0], basis[1], basis[2], knotted[0], knotted[1], knotted[2], knotted[3], weights);
        }
        else if (!record.IsComplex && record.Name == "B_SPLINE_SURFACE_WITH_KNOTS")
        {
            free = Spline(a[1], a[2], a[3], a[8], a[9], a[10], a[11], null);
        }

        if (free is not null)
        {
            // A surface straight along its first number is read with the two changed over,
            // so that its triangles can be long along the straight; that turns it over.
            return free.StraightAlongU && !free.StraightAlongV ? (free.Transposed(), true) : (free, false);
        }

        return (Analytic(record), false);
    }

    private StepSplineSurface Spline(
        StepValue degreeU,
        StepValue degreeV,
        StepValue points,
        StepValue countsU,
        StepValue countsV,
        StepValue valuesU,
        StepValue valuesV,
        StepValue? weights)
    {
        var rows = List(points);
        var control = new List<Vec3>();
        var weight = weights is null ? null : new List<double>();

        for (var i = 0; i < rows.Count; i++)
        {
            foreach (var reference in List(rows[i]))
            {
                control.Add(Point(_file.At(reference)));
            }

            if (weights is not null)
            {
                weight!.AddRange(Numbers(List(weights)[i]));
            }
        }

        return new StepSplineSurface(
            (int)Number(degreeU),
            (int)Number(degreeV),
            rows.Count,
            [.. control],
            weight is null ? null : [.. weight],
            Knots(countsU, valuesU),
            Knots(countsV, valuesV));
    }

    private static double[] Knots(StepValue counts, StepValue values)
    {
        var count = Numbers(counts);
        var value = Numbers(values);

        if (count.Length != value.Length)
        {
            throw new FormatException("a B-spline has a different number of knots and of counts of them");
        }

        var knots = new List<double>();

        for (var i = 0; i < value.Length; i++)
        {
            for (var k = 0; k < (int)count[i]; k++)
            {
                knots.Add(value[i]);
            }
        }

        return [.. knots];
    }

    private StepSurface Analytic(StepRecord record)
    {
        var a = record.Arguments;

        switch (record.IsComplex ? string.Empty : record.Name)
        {
            case "PLANE":
                return new StepPlane(Frame(_file.At(a[1])));

            case "CYLINDRICAL_SURFACE":
                return new StepCone(Frame(_file.At(a[1])), Positive(a[2], "a cylinder's radius"), 0.0);

            case "CONICAL_SURFACE":
            {
                var radius = Number(a[2]);
                var angle = Number(a[3]) * _angleUnit;

                if (!(radius >= 0.0) || !(angle > 0.0) || !(angle < Math.PI / 2.0))
                {
                    throw new FormatException("a cone's radius is below zero, or its half angle is not between nothing and a quarter turn");
                }

                return new StepCone(Frame(_file.At(a[1])), radius, Math.Tan(angle));
            }

            case "SPHERICAL_SURFACE":
                return new StepSphere(Frame(_file.At(a[1])), Positive(a[2], "a sphere's radius"));

            case "TOROIDAL_SURFACE":
            {
                var major = Positive(a[2], "a torus's large radius");
                var minor = Positive(a[3], "a torus's small radius");

                return minor < major
                    ? new StepTorus(Frame(_file.At(a[1])), major, minor)
                    : throw new FormatException("a torus's tube is as wide as its ring or wider, which this reader does not facet");
            }
        }

        throw new FormatException(
            $"the face lies on a {record.Name}, and this reader facets planes, cylinders, cones, spheres, tori and "
            + "B-spline surfaces only; export the part as STL, which every CAD program can write");
    }

    private static double Positive(StepValue value, string what)
    {
        var number = Number(value);
        return number > 0.0 && double.IsFinite(number) ? number : throw new FormatException($"{what} is not above zero");
    }

    /// <summary>The curve an edge lies on, and whether it is to be followed backward.</summary>
    private (StepCurve Curve, bool Backward) Curve(StepRecord record, int depth = 0)
    {
        if (depth > 8)
        {
            throw new FormatException("a curve refers to itself");
        }

        var a = record.Arguments;

        if (record.IsComplex)
        {
            if (record.Part("B_SPLINE_CURVE") is { } basis && record.Part("B_SPLINE_CURVE_WITH_KNOTS") is { } knotted)
            {
                var weights = record.Part("RATIONAL_B_SPLINE_CURVE") is { } rational ? Numbers(rational[0]) : null;
                return (Spline(basis[0], basis[1], knotted[0], knotted[1], weights), false);
            }

            throw new FormatException("an edge lies on a curve this reader does not follow");
        }

        switch (record.Name)
        {
            case "LINE":
                return (new StepLine(), false);

            case "CIRCLE":
            {
                var radius = Positive(a[2], "a circle's radius");
                return (new StepConic(Frame(_file.At(a[1])), radius, radius), false);
            }

            case "ELLIPSE":
                return (
                    new StepConic(
                        Frame(_file.At(a[1])),
                        Positive(a[2], "an ellipse's first half-axis"),
                        Positive(a[3], "an ellipse's second half-axis")),
                    false);

            case "B_SPLINE_CURVE_WITH_KNOTS":
                return (Spline(a[1], a[2], a[6], a[7], null), false);

            case "SURFACE_CURVE" or "SEAM_CURVE" or "INTERSECTION_CURVE":
                return Curve(_file.At(a[1]), depth + 1);

            case "TRIMMED_CURVE":
            {
                var (curve, backward) = Curve(_file.At(a[1]), depth + 1);
                return (curve, backward != !Flag(a[4]));
            }
        }

        throw new FormatException(
            $"an edge lies on a {record.Name}, and this reader follows lines, circles, ellipses and B-spline curves only");
    }

    private static double[] Numbers(StepValue list)
    {
        var items = List(list);
        var numbers = new double[items.Count];

        for (var i = 0; i < numbers.Length; i++)
        {
            numbers[i] = Number(items[i]);
        }

        return numbers;
    }

    private StepSpline Spline(StepValue degree, StepValue points, StepValue counts, StepValue values, double[]? weights)
    {
        var references = List(points);
        var control = new Vec3[references.Count];

        for (var i = 0; i < control.Length; i++)
        {
            control[i] = Point(_file.At(references[i]));
        }

        return new StepSpline((int)Number(degree), control, weights, Knots(counts, values));
    }

    private Vec3 Vertex(StepValue reference) => Point(_file.At(Part(_file.At(reference), "VERTEX_POINT")[1]));

    /// <summary>An edge's points from its first end to its second, worked out once.</summary>
    private List<Vec3> Edge(StepRecord edge)
    {
        if (_edges.TryGetValue(edge.Id, out var points))
        {
            return points;
        }

        var a = Part(edge, "EDGE_CURVE");
        var (curve, backward) = Curve(_file.At(a[3]));
        points = curve.Between(Vertex(a[1]), Vertex(a[2]), Flag(a[4]) != backward, _tolerance);
        _edges[edge.Id] = points;
        return points;
    }

    private List<Vec3> Loop(StepRecord bound)
    {
        var a = Part(bound, "FACE_OUTER_BOUND", "FACE_BOUND");
        var loop = _file.At(a[1]);
        var points = new List<Vec3>();

        if (loop.Part("VERTEX_LOOP") is { } single)
        {
            // A boundary that is one point: the tip of a cone or the pole of a sphere.
            points.Add(Vertex(single[1]));
        }
        else if (loop.Part("POLY_LOOP") is { } polygon)
        {
            foreach (var reference in List(polygon[1]))
            {
                points.Add(Point(_file.At(reference)));
            }
        }
        else
        {
            foreach (var reference in List(Part(loop, "EDGE_LOOP")[1]))
            {
                var oriented = Part(_file.At(reference), "ORIENTED_EDGE");
                var edge = Edge(_file.At(oriented[3]));

                // Every point but the last, which is the next edge's first.
                if (Flag(oriented[4]))
                {
                    for (var i = 0; i < edge.Count - 1; i++)
                    {
                        points.Add(edge[i]);
                    }
                }
                else
                {
                    for (var i = edge.Count - 1; i > 0; i--)
                    {
                        points.Add(edge[i]);
                    }
                }
            }
        }

        if (!Flag(a[2]))
        {
            points.Reverse();
        }

        return points;
    }

    private void Face(StepRecord face, bool reversed, List<double> corners)
    {
        var a = Part(face, "ADVANCED_FACE", "FACE_SURFACE");
        var loops = new List<List<Vec3>>();

        foreach (var bound in List(a[1]))
        {
            loops.Add(Loop(_file.At(bound)));
        }

        var (surface, turned) = Surface(_file.At(a[2]));
        StepFace.Facet(surface, loops, Flag(a[3]) != turned, reversed, _tolerance, corners);
    }
}

/// <summary>A STEP file that does not say what unit its lengths are in, read with nothing else to say so.</summary>
internal sealed class StepUnitException : FormatException
{
    /// <summary>Makes the exception.</summary>
    public StepUnitException()
        : base("the file does not say what unit its lengths are in")
    {
    }
}
