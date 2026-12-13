using System.Globalization;
using System.Text;

using Einzel.Core.Geometry;

namespace Einzel.Core.Tests;

/// <summary>
/// Writes solids as STEP files, record by record, the way a CAD program lays them out:
/// vertices, edges on curves, loops of edges, faces on surfaces, a closed shell, a solid.
/// </summary>
/// <remarks>
/// Written from the standard's own definitions and sharing no code with the reader, so that a
/// solid read back with the volume its formula gives says the reader understood the file and
/// not that the two agree with each other. Which way a loop runs is worked out here from the
/// standard's rule (the face is on the left of its boundary, seen from outside), not from
/// what the reader accepts.
/// </remarks>
internal sealed class StepSolids
{
    private readonly StringBuilder _data = new();
    private readonly List<int> _faces = [];
    private readonly Dictionary<(int, int), int> _straight = [];
    private int _next = 100;

    /// <summary>A number as a STEP file writes one: always with a point.</summary>
    public static string N(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".";
    }

    public int Add(string body)
    {
        var id = _next++;
        _data.Append(CultureInfo.InvariantCulture, $"#{id} = {body};\n");
        return id;
    }

    public int Point(Vec3 p) => Add($"CARTESIAN_POINT('',({N(p.X)},{N(p.Y)},{N(p.Z)}))");

    public int Direction(Vec3 d) => Add($"DIRECTION('',({N(d.X)},{N(d.Y)},{N(d.Z)}))");

    public int Vertex(Vec3 p) => Add($"VERTEX_POINT('',#{Point(p)})");

    public int Frame(Vec3 origin, Vec3 axis, Vec3 reference) =>
        Add($"AXIS2_PLACEMENT_3D('',#{Point(origin)},#{Direction(axis)},#{Direction(reference)})");

    public int Line(Vec3 from, Vec3 to) =>
        Add($"LINE('',#{Point(from)},#{Add($"VECTOR('',#{Direction((to - from).Normalized())},1.)")})");

    public int Circle(int frame, double radius) => Add($"CIRCLE('',#{frame},{N(radius)})");

    public int Edge(int from, int to, int curve, bool same = true) =>
        Add($"EDGE_CURVE('',#{from},#{to},#{curve},{(same ? ".T." : ".F.")})");

    /// <summary>The straight edge between two vertices, made once and used either way round.</summary>
    public (int Edge, bool Forward) Straight(int a, Vec3 at, int b, Vec3 bt)
    {
        if (_straight.TryGetValue((a, b), out var made))
        {
            return (made, true);
        }

        if (_straight.TryGetValue((b, a), out made))
        {
            return (made, false);
        }

        made = Edge(a, b, Line(at, bt));
        _straight[(a, b)] = made;
        return (made, true);
    }

    /// <summary>A whole circle as one edge from a vertex back to itself.</summary>
    public (int Edge, int Vertex) Ring(Vec3 center, Vec3 axis, Vec3 reference, double radius)
    {
        var vertex = Vertex(center + (reference.Normalized() * radius));
        return (Edge(vertex, vertex, Circle(Frame(center, axis, reference), radius)), vertex);
    }

    public int Loop(params (int Edge, bool Forward)[] edges)
    {
        var oriented = new List<string>();

        foreach (var (edge, forward) in edges)
        {
            oriented.Add("#" + Add($"ORIENTED_EDGE('',*,*,#{edge},{(forward ? ".T." : ".F.")})"));
        }

        return Add($"EDGE_LOOP('',({string.Join(",", oriented)}))");
    }

    public int Outer(int loop, bool orientation = true) =>
        Add($"FACE_OUTER_BOUND('',#{loop},{(orientation ? ".T." : ".F.")})");

    public int Inner(int loop, bool orientation = true) =>
        Add($"FACE_BOUND('',#{loop},{(orientation ? ".T." : ".F.")})");

    public int Face(int surface, bool same, params int[] bounds)
    {
        var id = Add($"ADVANCED_FACE('',({string.Join(",", bounds.Select(b => "#" + b))}),#{surface},{(same ? ".T." : ".F.")})");
        _faces.Add(id);
        return id;
    }

    public int Plane(Vec3 origin, Vec3 normal, Vec3 reference) => Add($"PLANE('',#{Frame(origin, normal, reference)})");

    public int Cylinder(Vec3 origin, Vec3 axis, Vec3 reference, double radius) =>
        Add($"CYLINDRICAL_SURFACE('',#{Frame(origin, axis, reference)},{N(radius)})");

    public int Cone(Vec3 origin, Vec3 axis, Vec3 reference, double radius, double halfAngle) =>
        Add($"CONICAL_SURFACE('',#{Frame(origin, axis, reference)},{N(radius)},{N(halfAngle)})");

    public int Sphere(Vec3 origin, double radius) =>
        Add($"SPHERICAL_SURFACE('',#{Frame(origin, Vec3.UnitZ, Vec3.UnitX)},{N(radius)})");

    public int Torus(Vec3 origin, double major, double minor) =>
        Add($"TOROIDAL_SURFACE('',#{Frame(origin, Vec3.UnitZ, Vec3.UnitX)},{N(major)},{N(minor)})");

    /// <summary>The faces added since the last shell, as a closed shell.</summary>
    public int Shell()
    {
        var id = Add($"CLOSED_SHELL('',({string.Join(",", _faces.Select(f => "#" + f))}))");
        _faces.Clear();
        return id;
    }

    /// <summary>The file, with the faces added so far as one solid.</summary>
    public byte[] File(string unit = "m") => File(Shell(), [], unit);

    /// <summary>The file, for a solid with hollows in it.</summary>
    public byte[] File(int outer, int[] hollows, string unit = "m", double degrees = 0.0)
    {
        if (hollows.Length == 0)
        {
            Add($"MANIFOLD_SOLID_BREP('',#{outer})");
        }
        else
        {
            var walls = hollows.Select(h => "#" + Add($"ORIENTED_CLOSED_SHELL('',*,#{h},.F.)"));
            Add($"BREP_WITH_VOIDS('',#{outer},({string.Join(",", walls)}))");
        }

        if (unit != "none")
        {
            int length;

            if (unit == "inch")
            {
                var milli = Add("( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) )");
                var measure = Add($"LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(25.4),#{milli})");
                var exponents = Add("DIMENSIONAL_EXPONENTS(1.,0.,0.,0.,0.,0.,0.)");
                length = Add($"( CONVERSION_BASED_UNIT('INCH',#{measure}) LENGTH_UNIT() NAMED_UNIT(#{exponents}) )");
            }
            else
            {
                length = Add($"( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT({(unit == "mm" ? ".MILLI." : "$")},.METRE.) )");
            }

            var angle = Add("( NAMED_UNIT(*) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.) )");

            if (degrees != 0.0)
            {
                var measure = Add($"PLANE_ANGLE_MEASURE_WITH_UNIT(PLANE_ANGLE_MEASURE({N(degrees)}),#{angle})");
                var exponents = Add("DIMENSIONAL_EXPONENTS(0.,0.,0.,0.,0.,0.,0.)");
                angle = Add($"( CONVERSION_BASED_UNIT('DEGREE',#{measure}) NAMED_UNIT(#{exponents}) PLANE_ANGLE_UNIT() )");
            }

            var solid = Add("( NAMED_UNIT(*) SI_UNIT($,.STERADIAN.) SOLID_ANGLE_UNIT() )");
            var doubt = Add($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-07),#{length},'distance_accuracy_value','confusion accuracy')");

            Add(
                $"( GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{doubt})) "
                + $"GLOBAL_UNIT_ASSIGNED_CONTEXT((#{length},#{angle},#{solid})) REPRESENTATION_CONTEXT('Context #1','3D Context with UNIT and UNCERTAINTY') )");
        }

        var text =
            "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('a test solid; it''s written by hand'),'2;1');\n"
            + "FILE_NAME('solid.step','2026-12-12T00:00:00',(''),(''),'','','');\n"
            + "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\n/* the solid */\nDATA;\n"
            + _data + "ENDSEC;\nEND-ISO-10303-21;\n";

        return Encoding.ASCII.GetBytes(text);
    }

    /// <summary>Adds the six faces of a box, with holes through its two faces across z if any are given.</summary>
    public void BoxFaces(Vec3 low, Vec3 high, int[]? holesBelow = null, int[]? holesAbove = null)
    {
        var at = new Vec3[8];
        var vertex = new int[8];

        for (var i = 0; i < 8; i++)
        {
            at[i] = new Vec3((i & 1) != 0 ? high.X : low.X, (i & 2) != 0 ? high.Y : low.Y, (i & 4) != 0 ? high.Z : low.Z);
            vertex[i] = Vertex(at[i]);
        }

        // Each face's corners counterclockwise seen from outside, as bits x, y, z.
        (Vec3 Normal, int[] Corners)[] sides =
        [
            (-Vec3.UnitX, [0b000, 0b100, 0b110, 0b010]),
            (Vec3.UnitX, [0b001, 0b011, 0b111, 0b101]),
            (-Vec3.UnitY, [0b000, 0b001, 0b101, 0b100]),
            (Vec3.UnitY, [0b010, 0b110, 0b111, 0b011]),
            (-Vec3.UnitZ, [0b000, 0b010, 0b011, 0b001]),
            (Vec3.UnitZ, [0b100, 0b101, 0b111, 0b110]),
        ];

        foreach (var (normal, corners) in sides)
        {
            var edges = new (int, bool)[4];

            for (var k = 0; k < 4; k++)
            {
                var (a, b) = (corners[k], corners[(k + 1) % 4]);
                edges[k] = Straight(vertex[a], at[a], vertex[b], at[b]);
            }

            var bounds = new List<int> { Outer(Loop(edges)) };

            if (normal == -Vec3.UnitZ && holesBelow is not null)
            {
                bounds.AddRange(holesBelow);
            }

            if (normal == Vec3.UnitZ && holesAbove is not null)
            {
                bounds.AddRange(holesAbove);
            }

            Face(Plane(at[corners[0]], normal, (at[corners[1]] - at[corners[0]]).Normalized()), true, [.. bounds]);
        }
    }

    /// <summary>
    /// A box whose top is written as a B-spline surface: straight along its first number (two
    /// control points) and of the second degree along its second, with the middle control
    /// points on the line between the ends, so that it is the plane all the same.
    /// </summary>
    public static byte[] BoxWithASplineTop(Vec3 low, Vec3 high)
    {
        var s = new StepSolids();
        s.BoxFaces(low, high);

        // The top face is the last one made: its plane is written again as a spline surface.
        var rows = new List<string>();

        foreach (var x in new[] { low.X, high.X })
        {
            var row = new[] { low.Y, 0.5 * (low.Y + high.Y), high.Y }.Select(y => "#" + s.Point(new Vec3(x, y, high.Z)));
            rows.Add("(" + string.Join(",", row) + ")");
        }

        var surface = s.Add(
            $"B_SPLINE_SURFACE_WITH_KNOTS('',1,2,({string.Join(",", rows)}),.UNSPECIFIED.,.F.,.F.,.F.,(2,2),(3,3),(0.,1.),(0.,1.),.UNSPECIFIED.)");
        var text = s._data.ToString();
        var face = text.LastIndexOf("ADVANCED_FACE", StringComparison.Ordinal);
        var plane = text.LastIndexOf(",#", text.IndexOf(",.T.)", face, StringComparison.Ordinal), StringComparison.Ordinal);
        var end = text.IndexOf(",.T.)", face, StringComparison.Ordinal);

        s._data.Clear().Append(text[..plane]).Append(System.Globalization.CultureInfo.InvariantCulture, $",#{surface}").Append(text[end..]);
        return s.File();
    }

    public static byte[] Box(Vec3 low, Vec3 high, string unit = "m")
    {
        var s = new StepSolids();
        s.BoxFaces(low, high);
        return s.File(unit);
    }

    /// <summary>A cylinder along z from the origin, its side one face closed by a seam.</summary>
    public static byte[] Rod(double radius, double height, string unit = "m")
    {
        var s = new StepSolids();
        var (below, vb) = s.Ring(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, radius);
        var (above, vt) = s.Ring(new Vec3(0, 0, height), Vec3.UnitZ, Vec3.UnitX, radius);
        var seam = s.Edge(vb, vt, s.Line(new Vec3(radius, 0, 0), new Vec3(radius, 0, height)));

        s.Face(
            s.Cylinder(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, radius),
            true,
            s.Outer(s.Loop((below, true), (seam, true), (above, false), (seam, false))));
        s.Face(s.Plane(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((below, false))));
        s.Face(s.Plane(new Vec3(0, 0, height), Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((above, true))));
        return s.File(unit);
    }

    /// <summary>A cone cut off: one radius at z = 0 and a smaller one at the height.</summary>
    public static byte[] Frustum(double below, double above, double height, double degrees = 0.0)
    {
        var s = new StepSolids();
        var (lower, vb) = s.Ring(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, below);
        var (upper, vt) = s.Ring(new Vec3(0, 0, height), Vec3.UnitZ, Vec3.UnitX, above);
        var seam = s.Edge(vb, vt, s.Line(new Vec3(below, 0, 0), new Vec3(above, 0, height)));
        var angle = Math.Atan((below - above) / height);

        // A cone widens along its axis, so one that narrows upward has its axis downward.
        s.Face(
            s.Cone(new Vec3(0, 0, height), -Vec3.UnitZ, Vec3.UnitX, above, degrees != 0.0 ? angle / degrees : angle),
            true,
            s.Outer(s.Loop((lower, true), (seam, true), (upper, false), (seam, false))));
        s.Face(s.Plane(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((lower, false))));
        s.Face(s.Plane(new Vec3(0, 0, height), Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((upper, true))));
        return s.File(s.Shell(), [], "m", degrees);
    }

    /// <summary>A whole cone, its tip either the end of a seam or a boundary of one point.</summary>
    public static byte[] Cone(double radius, double height, bool tipAsLoop)
    {
        var s = new StepSolids();
        var (lower, vb) = s.Ring(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, radius);
        var tip = s.Vertex(new Vec3(0, 0, height));
        var surface = s.Cone(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX, radius, Math.Atan(radius / height));

        if (tipAsLoop)
        {
            s.Face(surface, true, s.Outer(s.Loop((lower, true))), s.Inner(s.Add($"VERTEX_LOOP('',#{tip})")));
        }
        else
        {
            var seam = s.Edge(vb, tip, s.Line(new Vec3(radius, 0, 0), new Vec3(0, 0, height)));
            s.Face(surface, true, s.Outer(s.Loop((lower, true), (seam, true), (seam, false))));
        }

        s.Face(s.Plane(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((lower, false))));
        return s.File();
    }

    /// <summary>Adds a whole sphere as one face, bounded by a seam from pole to pole run both ways.</summary>
    public void BallFace(Vec3 center, double radius)
    {
        var south = Vertex(center - (Vec3.UnitZ * radius));
        var north = Vertex(center + (Vec3.UnitZ * radius));

        // The half circle through +x: from the south pole a quarter turn before +x to the north one after.
        var seam = Edge(south, north, Circle(Frame(center, -Vec3.UnitY, Vec3.UnitX), radius));
        Face(Sphere(center, radius), true, Outer(Loop((seam, true), (seam, false))));
    }

    public static byte[] Ball(double radius)
    {
        var s = new StepSolids();
        s.BallFace(Vec3.Zero, radius);
        return s.File();
    }

    /// <summary>The part of a sphere above a level, or the part below it.</summary>
    public static byte[] Cap(double radius, double level, bool above, bool boundReversed = false)
    {
        var s = new StepSolids();
        var around = Math.Sqrt((radius * radius) - (level * level));
        var (edge, _) = s.Ring(new Vec3(0, 0, level), Vec3.UnitZ, Vec3.UnitX, around);

        // Seen from outside with the face on the left, the boundary of the upper part runs
        // counterclockwise about z and that of the lower part clockwise.
        // The same boundary may be written the other way round and marked as reversed.
        s.Face(
            s.Sphere(Vec3.Zero, radius),
            true,
            boundReversed ? s.Outer(s.Loop((edge, !above)), orientation: false) : s.Outer(s.Loop((edge, above))));
        s.Face(s.Plane(new Vec3(0, 0, level), above ? -Vec3.UnitZ : Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((edge, !above))));
        return s.File();
    }

    /// <summary>A whole torus as one face, bounded by its two seams each run both ways.</summary>
    public static byte[] Donut(double major, double minor)
    {
        var s = new StepSolids();
        var corner = s.Vertex(new Vec3(major + minor, 0, 0));
        var around = s.Edge(corner, corner, s.Circle(s.Frame(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX), major + minor));
        var across = s.Edge(corner, corner, s.Circle(s.Frame(new Vec3(major, 0, 0), -Vec3.UnitY, Vec3.UnitX), minor));

        s.Face(
            s.Torus(Vec3.Zero, major, minor),
            true,
            s.Outer(s.Loop((around, true), (across, true), (around, false), (across, false))));
        return s.File();
    }

    /// <summary>A quarter of a torus with a flat end at each cut, as a pipe bend is.</summary>
    public static byte[] Elbow(double major, double minor, bool seam)
    {
        var s = new StepSolids();
        var (first, v0) = s.Ring(new Vec3(major, 0, 0), -Vec3.UnitY, Vec3.UnitX, minor);
        var (second, v1) = s.Ring(new Vec3(0, major, 0), Vec3.UnitX, Vec3.UnitY, minor);
        var torus = s.Torus(Vec3.Zero, major, minor);

        // With the face on the left seen from outside, the boundary at the first cut runs
        // against its circle and the one at the second cut runs with it.
        if (seam)
        {
            var along = s.Edge(v0, v1, s.Circle(s.Frame(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX), major + minor));
            s.Face(torus, true, s.Outer(s.Loop((along, true), (second, true), (along, false), (first, false))));
        }
        else
        {
            s.Face(torus, true, s.Outer(s.Loop((first, false))), s.Inner(s.Loop((second, true))));
        }

        s.Face(s.Plane(new Vec3(major, 0, 0), -Vec3.UnitY, Vec3.UnitX), true, s.Outer(s.Loop((first, true))));
        s.Face(s.Plane(new Vec3(0, major, 0), -Vec3.UnitX, Vec3.UnitY), true, s.Outer(s.Loop((second, false))));
        return s.File();
    }

    /// <summary>A plate with a round hole through it along z.</summary>
    public static byte[] Plate(double width, double depth, double thickness, double hole, string unit = "m")
    {
        var s = new StepSolids();
        var (below, vb) = s.Ring(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, hole);
        var (above, vt) = s.Ring(new Vec3(0, 0, thickness), Vec3.UnitZ, Vec3.UnitX, hole);
        var seam = s.Edge(vb, vt, s.Line(new Vec3(hole, 0, 0), new Vec3(hole, 0, thickness)));

        s.BoxFaces(
            new Vec3(-width / 2, -depth / 2, 0),
            new Vec3(width / 2, depth / 2, thickness),
            [s.Inner(s.Loop((below, true)))],
            [s.Inner(s.Loop((above, false)))]);

        // The wall of the hole faces its axis, the other way from the cylinder it lies on.
        s.Face(
            s.Cylinder(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, hole),
            false,
            s.Outer(s.Loop((below, false), (seam, true), (above, true), (seam, false))));
        return s.File(unit);
    }

    /// <summary>
    /// A rod along z with a round hole drilled right across it along x. The curves the hole
    /// meets the rod in are neither circles nor ellipses, and are written as a CAD program
    /// writes such a curve: a B-spline, here one of straight pieces through points of the
    /// true curve.
    /// </summary>
    public static byte[] Drilled(double radius, double height, double hole, int pieces)
    {
        var s = new StepSolids();
        var middle = height / 2;

        // The seam is at +y, clear of the holes, which are at +x and -x.
        var (below, vb) = s.Ring(Vec3.Zero, Vec3.UnitZ, Vec3.UnitY, radius);
        var (above, vt) = s.Ring(new Vec3(0, 0, height), Vec3.UnitZ, Vec3.UnitY, radius);
        var seam = s.Edge(vb, vt, s.Line(new Vec3(0, radius, 0), new Vec3(0, radius, height)));

        int Mouth(double side)
        {
            var points = new List<string>();
            Vec3 At(int k)
            {
                var angle = 2 * Math.PI * (k % pieces) / pieces;
                var y = hole * Math.Cos(angle);
                return new Vec3(side * Math.Sqrt((radius * radius) - (y * y)), y, middle + (hole * Math.Sin(angle)));
            }

            for (var k = 0; k <= pieces; k++)
            {
                points.Add("#" + s.Point(At(k)));
            }

            var counts = string.Join(",", Enumerable.Range(0, pieces + 1).Select(k => k == 0 || k == pieces ? "2" : "1"));
            var knots = string.Join(",", Enumerable.Range(0, pieces + 1).Select(k => N(k)));
            var curve = s.Add(
                $"B_SPLINE_CURVE_WITH_KNOTS('',1,({string.Join(",", points)}),.UNSPECIFIED.,.T.,.F.,({counts}),({knots}),.UNSPECIFIED.)");
            var vertex = s.Vertex(At(0));
            return s.Edge(vertex, vertex, curve);
        }

        var front = Mouth(1.0);
        var back = Mouth(-1.0);

        s.Face(
            s.Cylinder(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX, radius),
            true,
            s.Outer(s.Loop((below, true), (seam, true), (above, false), (seam, false))),
            s.Inner(s.Loop((front, false))),
            s.Inner(s.Loop((back, true))));
        s.Face(
            s.Cylinder(new Vec3(0, 0, middle), Vec3.UnitX, Vec3.UnitY, hole),
            false,
            s.Outer(s.Loop((front, true))),
            s.Inner(s.Loop((back, false))));
        s.Face(s.Plane(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((below, false))));
        s.Face(s.Plane(new Vec3(0, 0, height), Vec3.UnitZ, Vec3.UnitX), true, s.Outer(s.Loop((above, true))));
        return s.File();
    }

    /// <summary>A cube with a round hollow in the middle of it.</summary>
    public static byte[] Hollow(double side, double radius)
    {
        var s = new StepSolids();
        s.BoxFaces(new Vec3(-side / 2, -side / 2, -side / 2), new Vec3(side / 2, side / 2, side / 2));
        var outer = s.Shell();
        s.BallFace(Vec3.Zero, radius);
        return s.File(outer, [s.Shell()]);
    }
}
