using System.Buffers.Binary;
using System.Globalization;

namespace Einzel.Core.Geometry;

/// <summary>
/// A closed surface of triangles, as read from an STL file, that answers the two questions a
/// conductor is asked: how far a point is from it and on which side, and where a segment
/// first enters it.
/// </summary>
/// <remarks>
/// <para>
/// This is what lets an electrode be a shape nobody typed. A CAD program writes the surface;
/// the solver's cut cells, an ion's strike and a drawing then need only the queries here,
/// which every typed primitive already provides in closed form.
/// </para>
/// <para>
/// <b>Exact for the triangles, and no better than them.</b> The distance is the true distance
/// to the nearest triangle and the entry is the true first crossing of one, so a mesh is
/// resolved as sharply as a typed shape with the same faces. A curved part is as round as its
/// export made it: a cylinder written as sixty flat facets is a sixty-sided prism here, and
/// refining the solve converges on the prism.
/// </para>
/// <para>
/// <b>The surface must be closed.</b> Inside and outside are decided by counting how many
/// times a ray from the point crosses the surface, which means nothing for a surface with a
/// hole in it, so every edge must be shared by exactly two triangles
/// (<see cref="OpenEdges"/>). Which way each triangle faces is not used.
/// </para>
/// <para>
/// <b>Reading a format carries no obligation.</b> STL is a published layout of numbers, read
/// here by code written for the purpose; no library is linked (LIC-1, RND-13).
/// </para>
/// </remarks>
public sealed class TriangleMesh
{
    /// <summary>Triangles a leaf of the search tree holds at the most.</summary>
    private const int LeafSize = 4;

    /// <summary>How far outside a triangle's edge, in its own barycentric units, still counts as on it.</summary>
    private const double EdgeTolerance = 1e-9;

    // Nine numbers a triangle: three corners, x y z each, in meters, in tree order.
    private readonly double[] _corners;

    // The search tree, flat. Six numbers a node for its box; a node with a count is a leaf
    // holding that many triangles from `first`, and otherwise its children are `first` and
    // `first + 1`.
    private readonly double[] _boxes;
    private readonly int[] _first;
    private readonly int[] _count;

    private TriangleMesh(double[] corners, int openEdges, int degenerate)
    {
        _corners = corners;
        OpenEdges = openEdges;
        Degenerate = degenerate;

        var triangles = corners.Length / 9;
        var boxes = new List<double>(12 * Math.Max(1, triangles / LeafSize));
        var first = new List<int>();
        var count = new List<int>();

        MinX = MinY = MinZ = double.PositiveInfinity;
        MaxX = MaxY = MaxZ = double.NegativeInfinity;

        for (var i = 0; i < corners.Length; i += 3)
        {
            MinX = Math.Min(MinX, corners[i]);
            MaxX = Math.Max(MaxX, corners[i]);
            MinY = Math.Min(MinY, corners[i + 1]);
            MaxY = Math.Max(MaxY, corners[i + 1]);
            MinZ = Math.Min(MinZ, corners[i + 2]);
            MaxZ = Math.Max(MaxZ, corners[i + 2]);
        }

        if (triangles > 0)
        {
            Build(0, triangles, boxes, first, count);
        }

        _boxes = [.. boxes];
        _first = [.. first];
        _count = [.. count];
    }

    /// <summary>How many triangles the surface has.</summary>
    public int Triangles => _corners.Length / 9;

    /// <summary>
    /// How many edges are not shared by exactly two triangles. Zero for a closed surface,
    /// which is the only kind whose inside is defined.
    /// </summary>
    public int OpenEdges { get; }

    /// <summary>How many triangles of no area the file held, which were left out.</summary>
    public int Degenerate { get; }

    /// <summary>Lower x bound, in meters.</summary>
    public double MinX { get; }

    /// <summary>Lower y bound, in meters.</summary>
    public double MinY { get; }

    /// <summary>Lower z bound, in meters.</summary>
    public double MinZ { get; }

    /// <summary>Upper x bound, in meters.</summary>
    public double MaxX { get; }

    /// <summary>Upper y bound, in meters.</summary>
    public double MaxY { get; }

    /// <summary>Upper z bound, in meters.</summary>
    public double MaxZ { get; }

    // The boxes of the surface turned, by the turn: asked for by every query that culls
    // on an electrode's box, and a walk over every corner to work out.
    private readonly Dictionary<Rotation3, (double, double, double, double, double, double)> _turned = [];

    /// <summary>How many turns' boxes a mesh keeps before it forgets them all and starts again.</summary>
    private const int TurnsKept = 64;

    /// <summary>
    /// The smallest box round the surface after every corner is turned about the origin, in
    /// meters.
    /// </summary>
    /// <remarks>
    /// Worked out from the corners and not from the unturned box's eight: a box round a
    /// turned box is larger than the surface needs, by up to its own size for a thin plate
    /// tipped a little. Kept by the turn, since a part is asked for its box many times and
    /// turned in few ways; a study that sweeps an angle fills the store and empties it.
    /// </remarks>
    /// <param name="turn">The rotation the surface is put through.</param>
    /// <returns>Lower x, y and z, then upper x, y and z.</returns>
    public (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) BoundsTurned(in Rotation3 turn)
    {
        if (turn.IsIdentity)
        {
            return (MinX, MinY, MinZ, MaxX, MaxY, MaxZ);
        }

        lock (_turned)
        {
            if (_turned.TryGetValue(turn, out var kept))
            {
                return kept;
            }
        }

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;

        for (var corner = 0; corner < _corners.Length; corner += 3)
        {
            var (x, y, z) = turn.Apply(_corners[corner], _corners[corner + 1], _corners[corner + 2]);

            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            minZ = Math.Min(minZ, z);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
            maxZ = Math.Max(maxZ, z);
        }

        var box = (minX, minY, minZ, maxX, maxY, maxZ);

        lock (_turned)
        {
            if (_turned.Count >= TurnsKept)
            {
                _turned.Clear();
            }

            _turned[turn] = box;
        }

        return box;
    }

    /// <summary>Makes a mesh from triangles given as nine numbers each, in meters.</summary>
    /// <param name="corners">Three corners a triangle, x y z each.</param>
    /// <returns>The mesh.</returns>
    /// <exception cref="ArgumentException">The count is not a multiple of nine, or a number is not finite.</exception>
    public static TriangleMesh FromTriangles(ReadOnlySpan<double> corners)
    {
        if (corners.Length % 9 != 0)
        {
            throw new ArgumentException("a triangle is nine numbers", nameof(corners));
        }

        var kept = new List<double>(corners.Length);
        var degenerate = 0;

        // Corners are joined where they are the same three numbers, which is how an STL file
        // says two triangles meet: it has no list of shared points, only repeated ones.
        var points = new Dictionary<(double, double, double), int>();
        var edges = new Dictionary<(int, int), int>();

        Span<int> ids = stackalloc int[3];

        for (var i = 0; i < corners.Length; i += 9)
        {

            for (var c = 0; c < 3; c++)
            {
                var point = (corners[i + (3 * c)], corners[i + (3 * c) + 1], corners[i + (3 * c) + 2]);

                if (!double.IsFinite(point.Item1) || !double.IsFinite(point.Item2) || !double.IsFinite(point.Item3))
                {
                    throw new ArgumentException("a corner is not a finite number", nameof(corners));
                }

                if (!points.TryGetValue(point, out var id))
                {
                    id = points.Count;
                    points.Add(point, id);
                }

                ids[c] = id;
            }

            if (ids[0] == ids[1] || ids[1] == ids[2] || ids[0] == ids[2])
            {
                degenerate++;
                continue;
            }

            for (var c = 0; c < 9; c++)
            {
                kept.Add(corners[i + c]);
            }

            for (var c = 0; c < 3; c++)
            {
                var a = ids[c];
                var b = ids[(c + 1) % 3];
                var edge = a < b ? (a, b) : (b, a);

                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        }

        var open = edges.Values.Count(shared => shared != 2);

        return new TriangleMesh([.. kept], open, degenerate);
    }

    /// <summary>Reads an STL file, binary or text.</summary>
    /// <param name="path">The file.</param>
    /// <param name="unitMeters">What one unit of the file's coordinates is, in meters: an STL file does not say.</param>
    /// <returns>The mesh, in meters.</returns>
    /// <exception cref="FormatException">The file is not an STL file this reads.</exception>
    public static TriangleMesh Read(string path, double unitMeters)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Read(File.ReadAllBytes(path), unitMeters);
    }

    /// <summary>Reads an STL file's bytes, binary or text.</summary>
    /// <param name="bytes">The file's contents.</param>
    /// <param name="unitMeters">What one unit of the file's coordinates is, in meters.</param>
    /// <returns>The mesh, in meters.</returns>
    /// <exception cref="FormatException">The bytes are not an STL file this reads.</exception>
    public static TriangleMesh Read(byte[] bytes, double unitMeters)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var corners = Binary(bytes) ?? Text(bytes);

        for (var i = 0; i < corners.Length; i++)
        {
            corners[i] *= unitMeters;
        }

        return FromTriangles(corners);
    }

    /// <summary>A binary STL's corners, or null when the bytes are not one.</summary>
    /// <remarks>
    /// Eighty bytes of header, a count, and fifty bytes a triangle: a normal, three corners
    /// and two bytes of attribute, all little-endian single precision. Recognized by its
    /// length agreeing with its own count, which a text file's does not except by an accident
    /// of about one in four thousand million.
    /// </remarks>
    private static double[]? Binary(byte[] bytes)
    {
        if (bytes.Length < 84)
        {
            return null;
        }

        var triangles = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(80, 4));

        if (bytes.Length != 84 + (50L * triangles))
        {
            return null;
        }

        var corners = new double[9 * (int)triangles];

        for (var t = 0; t < (int)triangles; t++)
        {
            var at = 84 + (50 * t) + 12;

            for (var c = 0; c < 9; c++)
            {
                corners[(9 * t) + c] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(at + (4 * c), 4));
            }
        }

        return corners;
    }

    /// <summary>A text STL's corners: every <c>vertex x y z</c> line, three to a facet.</summary>
    private static double[] Text(byte[] bytes)
    {
        var text = System.Text.Encoding.ASCII.GetString(bytes);

        if (!text.AsSpan().TrimStart().StartsWith("solid", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException(
                "not an STL file: it does not begin with 'solid', and its length is not that of a binary STL with the triangle count it states");
        }

        var corners = new List<double>();
        var separators = new[] { ' ', '\t', '\r', '\n' };
        var tokens = text.Split(separators, StringSplitOptions.RemoveEmptyEntries);

        for (var i = 0; i < tokens.Length; i++)
        {
            if (!tokens[i].Equals("vertex", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i + 3 >= tokens.Length)
            {
                throw new FormatException("an STL vertex line is cut short");
            }

            for (var c = 1; c <= 3; c++)
            {
                if (!double.TryParse(tokens[i + c], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    throw new FormatException($"an STL vertex has '{tokens[i + c]}' where a number belongs");
                }

                corners.Add(value);
            }

            i += 3;
        }

        if (corners.Count % 9 != 0)
        {
            throw new FormatException(
                $"an STL file's vertices come three to a facet, and this one has {corners.Count / 3}");
        }

        return [.. corners];
    }

    /// <summary>Builds the tree over triangles <paramref name="from"/> to <paramref name="to"/>, returning its node.</summary>
    private int Build(int from, int to, List<double> boxes, List<int> first, List<int> count)
    {
        var node = first.Count;

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;

        for (var i = 9 * from; i < 9 * to; i += 3)
        {
            minX = Math.Min(minX, _corners[i]);
            maxX = Math.Max(maxX, _corners[i]);
            minY = Math.Min(minY, _corners[i + 1]);
            maxY = Math.Max(maxY, _corners[i + 1]);
            minZ = Math.Min(minZ, _corners[i + 2]);
            maxZ = Math.Max(maxZ, _corners[i + 2]);
        }

        boxes.AddRange([minX, minY, minZ, maxX, maxY, maxZ]);
        first.Add(from);
        count.Add(to - from);

        if (to - from <= LeafSize)
        {
            return node;
        }

        // Split across the longest side of the box, at the middle triangle by its centroid.
        var axis = maxX - minX >= maxY - minY && maxX - minX >= maxZ - minZ ? 0 : maxY - minY >= maxZ - minZ ? 1 : 2;
        var order = new int[to - from];
        var keys = new double[to - from];

        for (var t = from; t < to; t++)
        {
            order[t - from] = t;
            keys[t - from] = _corners[(9 * t) + axis] + _corners[(9 * t) + 3 + axis] + _corners[(9 * t) + 6 + axis];
        }

        Array.Sort(keys, order);

        var sorted = new double[9 * (to - from)];

        for (var n = 0; n < order.Length; n++)
        {
            Array.Copy(_corners, 9 * order[n], sorted, 9 * n, 9);
        }

        Array.Copy(sorted, 0, _corners, 9 * from, sorted.Length);

        var middle = from + ((to - from) / 2);

        // An inner node keeps where its two children are: the left in `first`, and the right
        // as a negative count, since the left subtree lies between them in the lists.
        var left = Build(from, middle, boxes, first, count);
        var right = Build(middle, to, boxes, first, count);

        first[node] = left;
        count[node] = -right;

        return node;
    }

    private bool IsLeaf(int node) => _count[node] > 0;

    private int Left(int node) => _first[node];

    private int Right(int node) => -_count[node];

    /// <summary>The squared distance from a point to a node's box, zero inside it.</summary>
    private double BoxDistance2(int node, double x, double y, double z)
    {
        var b = 6 * node;
        var dx = Math.Max(Math.Max(_boxes[b] - x, x - _boxes[b + 3]), 0.0);
        var dy = Math.Max(Math.Max(_boxes[b + 1] - y, y - _boxes[b + 4]), 0.0);
        var dz = Math.Max(Math.Max(_boxes[b + 2] - z, z - _boxes[b + 5]), 0.0);

        return (dx * dx) + (dy * dy) + (dz * dz);
    }

    /// <summary>The distance from a point to the surface, in meters, with no sign.</summary>
    /// <param name="x">x, in meters.</param>
    /// <param name="y">y, in meters.</param>
    /// <param name="z">z, in meters.</param>
    /// <returns>The distance to the nearest triangle.</returns>
    public double Distance(double x, double y, double z)
    {
        if (Triangles == 0)
        {
            return double.PositiveInfinity;
        }

        var best = double.PositiveInfinity;
        Span<int> stack = stackalloc int[64];
        var depth = 0;

        stack[depth++] = 0;

        while (depth > 0)
        {
            var node = stack[--depth];

            if (BoxDistance2(node, x, y, z) >= best)
            {
                continue;
            }

            if (IsLeaf(node))
            {
                for (var t = _first[node]; t < _first[node] + _count[node]; t++)
                {
                    best = Math.Min(best, TriangleDistance2(t, x, y, z));
                }

                continue;
            }

            // The nearer child last, so it is looked at first and prunes the other.
            var left = Left(node);
            var right = Right(node);

            if (BoxDistance2(left, x, y, z) <= BoxDistance2(right, x, y, z))
            {
                stack[depth++] = right;
                stack[depth++] = left;
            }
            else
            {
                stack[depth++] = left;
                stack[depth++] = right;
            }
        }

        return Math.Sqrt(best);
    }

    /// <summary>The squared distance from a point to one triangle.</summary>
    /// <remarks>
    /// The closest point of a triangle is a corner, a point on an edge, or a point in its
    /// face, and which is decided by the signs of six dot products (Ericson, Real-Time
    /// Collision Detection, 5.1.5).
    /// </remarks>
    private double TriangleDistance2(int triangle, double px, double py, double pz)
    {
        var i = 9 * triangle;
        double ax = _corners[i], ay = _corners[i + 1], az = _corners[i + 2];
        double abx = _corners[i + 3] - ax, aby = _corners[i + 4] - ay, abz = _corners[i + 5] - az;
        double acx = _corners[i + 6] - ax, acy = _corners[i + 7] - ay, acz = _corners[i + 8] - az;
        double apx = px - ax, apy = py - ay, apz = pz - az;

        var d1 = (abx * apx) + (aby * apy) + (abz * apz);
        var d2 = (acx * apx) + (acy * apy) + (acz * apz);

        if (d1 <= 0.0 && d2 <= 0.0)
        {
            return (apx * apx) + (apy * apy) + (apz * apz);
        }

        double bpx = apx - abx, bpy = apy - aby, bpz = apz - abz;
        var d3 = (abx * bpx) + (aby * bpy) + (abz * bpz);
        var d4 = (acx * bpx) + (acy * bpy) + (acz * bpz);

        if (d3 >= 0.0 && d4 <= d3)
        {
            return (bpx * bpx) + (bpy * bpy) + (bpz * bpz);
        }

        var vc = (d1 * d4) - (d3 * d2);

        if (vc <= 0.0 && d1 >= 0.0 && d3 <= 0.0)
        {
            var v = d1 / (d1 - d3);

            return Square(apx - (v * abx), apy - (v * aby), apz - (v * abz));
        }

        double cpx = apx - acx, cpy = apy - acy, cpz = apz - acz;
        var d5 = (abx * cpx) + (aby * cpy) + (abz * cpz);
        var d6 = (acx * cpx) + (acy * cpy) + (acz * cpz);

        if (d6 >= 0.0 && d5 <= d6)
        {
            return (cpx * cpx) + (cpy * cpy) + (cpz * cpz);
        }

        var vb = (d5 * d2) - (d1 * d6);

        if (vb <= 0.0 && d2 >= 0.0 && d6 <= 0.0)
        {
            var w = d2 / (d2 - d6);

            return Square(apx - (w * acx), apy - (w * acy), apz - (w * acz));
        }

        var va = (d3 * d6) - (d5 * d4);

        if (va <= 0.0 && d4 - d3 >= 0.0 && d5 - d6 >= 0.0)
        {
            var w = (d4 - d3) / ((d4 - d3) + (d5 - d6));

            return Square(bpx - (w * (acx - abx)), bpy - (w * (acy - aby)), bpz - (w * (acz - abz)));
        }

        var scale = 1.0 / (va + vb + vc);
        var s = vb * scale;
        var u = vc * scale;

        return Square(apx - (s * abx) - (u * acx), apy - (s * aby) - (u * acy), apz - (s * abz) - (u * acz));
    }

    private static double Square(double x, double y, double z) => (x * x) + (y * y) + (z * z);

    /// <summary>
    /// Where the line from a point along a direction crosses one triangle, as a multiple of
    /// the direction, or NaN when it does not.
    /// </summary>
    /// <remarks>Möller and Trumbore's test, with a triangle's edges counted as part of it.</remarks>
    private double Crossing(int triangle, double ox, double oy, double oz, double dx, double dy, double dz)
    {
        var i = 9 * triangle;
        double ax = _corners[i], ay = _corners[i + 1], az = _corners[i + 2];
        double e1x = _corners[i + 3] - ax, e1y = _corners[i + 4] - ay, e1z = _corners[i + 5] - az;
        double e2x = _corners[i + 6] - ax, e2y = _corners[i + 7] - ay, e2z = _corners[i + 8] - az;

        double px = (dy * e2z) - (dz * e2y), py = (dz * e2x) - (dx * e2z), pz = (dx * e2y) - (dy * e2x);
        var det = (e1x * px) + (e1y * py) + (e1z * pz);

        // Parallel to the triangle's plane, to within rounding of the three lengths in play.
        var scale = Math.Sqrt(Square(e1x, e1y, e1z) * Square(e2x, e2y, e2z) * Square(dx, dy, dz));

        if (Math.Abs(det) <= 1e-14 * scale)
        {
            return double.NaN;
        }

        var inverse = 1.0 / det;
        double tx = ox - ax, ty = oy - ay, tz = oz - az;
        var u = ((tx * px) + (ty * py) + (tz * pz)) * inverse;

        if (u < -EdgeTolerance || u > 1.0 + EdgeTolerance)
        {
            return double.NaN;
        }

        double qx = (ty * e1z) - (tz * e1y), qy = (tz * e1x) - (tx * e1z), qz = (tx * e1y) - (ty * e1x);
        var v = ((dx * qx) + (dy * qy) + (dz * qz)) * inverse;

        if (v < -EdgeTolerance || u + v > 1.0 + EdgeTolerance)
        {
            return double.NaN;
        }

        return ((e2x * qx) + (e2y * qy) + (e2z * qz)) * inverse;
    }

    /// <summary>
    /// Where a segment that does not cross a triangle first comes within a distance of it, as
    /// a fraction of the segment, or NaN when it never does.
    /// </summary>
    /// <remarks>
    /// Nearly every triangle is turned away by its plane: a segment whose two ends are on one
    /// side of the plane and both further from it than the distance cannot come that near the
    /// triangle. For the rest, the distance from a point moving along a line to a triangle is a
    /// convex function of where the point is, so its least value is found by narrowing an
    /// interval, and the first place it falls to the distance by halving between the start and
    /// there.
    /// </remarks>
    private double Beside(
        int triangle, double ox, double oy, double oz, double dx, double dy, double dz, double within)
    {
        var i = 9 * triangle;
        double ax = _corners[i], ay = _corners[i + 1], az = _corners[i + 2];
        double e1x = _corners[i + 3] - ax, e1y = _corners[i + 4] - ay, e1z = _corners[i + 5] - az;
        double e2x = _corners[i + 6] - ax, e2y = _corners[i + 7] - ay, e2z = _corners[i + 8] - az;
        double nx = (e1y * e2z) - (e1z * e2y), ny = (e1z * e2x) - (e1x * e2z), nz = (e1x * e2y) - (e1y * e2x);
        var length = Math.Sqrt(Square(nx, ny, nz));

        if (length > 0.0)
        {
            var start = (((ox - ax) * nx) + ((oy - ay) * ny) + ((oz - az) * nz)) / length;
            var end = start + (((dx * nx) + (dy * ny) + (dz * nz)) / length);

            if (start * end > 0.0 && Math.Min(Math.Abs(start), Math.Abs(end)) > within)
            {
                return double.NaN;
            }
        }

        var limit = within * within;

        double Away(double at) => TriangleDistance2(triangle, ox + (at * dx), oy + (at * dy), oz + (at * dz));

        // The least distance, by golden section on a convex function.
        const double golden = 0.6180339887498949;
        double low = 0.0, high = 1.0;
        var left = high - (golden * (high - low));
        var right = low + (golden * (high - low));
        double atLeft = Away(left), atRight = Away(right);

        for (var step = 0; step < 60 && Math.Min(atLeft, atRight) > limit; step++)
        {
            if (atLeft < atRight)
            {
                high = right;
                right = left;
                atRight = atLeft;
                left = high - (golden * (high - low));
                atLeft = Away(left);
            }
            else
            {
                low = left;
                left = right;
                atLeft = atRight;
                right = low + (golden * (high - low));
                atRight = Away(right);
            }
        }

        var nearest = atLeft < atRight ? left : right;

        if (Math.Min(atLeft, atRight) > limit)
        {
            return double.NaN;
        }

        // Within the distance at `nearest` and not at the start, which the caller has asked
        // about already: the first place it is, by halving.
        double outside = 0.0, inside = nearest;

        if (Away(outside) <= limit)
        {
            return 0.0;
        }

        for (var step = 0; step < 60; step++)
        {
            var middle = 0.5 * (outside + inside);

            if (Away(middle) <= limit)
            {
                inside = middle;
            }
            else
            {
                outside = middle;
            }
        }

        return inside;
    }

    /// <summary>Whether a line from a point along a direction can reach a node's box at a multiple from zero to <paramref name="reach"/>.</summary>
    private bool Reaches(
        int node, double ox, double oy, double oz, double dx, double dy, double dz, double reach, double grow = 0.0)
    {
        var b = 6 * node;
        var low = 0.0;
        var high = reach;

        return Slab(ox, dx, _boxes[b], _boxes[b + 3], ref low, ref high, grow)
            && Slab(oy, dy, _boxes[b + 1], _boxes[b + 4], ref low, ref high, grow)
            && Slab(oz, dz, _boxes[b + 2], _boxes[b + 5], ref low, ref high, grow);
    }

    private static bool Slab(
        double origin, double direction, double lower, double upper, ref double low, ref double high, double grow = 0.0)
    {
        // A little room either side, so a triangle lying in a face of its own box is not lost
        // to the rounding of the box test before its own test is asked - and the slack a
        // caller allows, so a segment passing beside a box within it is not turned away.
        var room = (1e-12 * (Math.Abs(lower) + Math.Abs(upper) + (upper - lower))) + grow;

        lower -= room;
        upper += room;

        if (direction == 0.0)
        {
            return origin >= lower && origin <= upper;
        }

        var a = (lower - origin) / direction;
        var b = (upper - origin) / direction;

        low = Math.Max(low, Math.Min(a, b));
        high = Math.Min(high, Math.Max(a, b));

        return low <= high;
    }

    /// <summary>How many times a ray from a point crosses the surface.</summary>
    private int CrossingsAlong(double x, double y, double z, double dx, double dy, double dz)
    {
        var crossings = 0;
        Span<int> stack = stackalloc int[64];
        var depth = 0;

        stack[depth++] = 0;

        while (depth > 0)
        {
            var node = stack[--depth];

            if (!Reaches(node, x, y, z, dx, dy, dz, double.PositiveInfinity))
            {
                continue;
            }

            if (IsLeaf(node))
            {
                for (var t = _first[node]; t < _first[node] + _count[node]; t++)
                {
                    if (Crossing(t, x, y, z, dx, dy, dz) > 0.0)
                    {
                        crossings++;
                    }
                }

                continue;
            }

            stack[depth++] = Left(node);
            stack[depth++] = Right(node);
        }

        return crossings;
    }

    /// <summary>Whether a point is inside the closed surface.</summary>
    /// <param name="x">x, in meters.</param>
    /// <param name="y">y, in meters.</param>
    /// <param name="z">z, in meters.</param>
    /// <returns>True inside.</returns>
    /// <remarks>
    /// A ray from inside a closed surface crosses it an odd number of times. A ray that meets
    /// an edge exactly meets two triangles there and would be counted twice or not at all, so
    /// two rays in directions no mesh is aligned with are asked, and a third where they
    /// disagree.
    /// </remarks>
    public bool Inside(double x, double y, double z)
    {
        if (Triangles == 0 || x < MinX || x > MaxX || y < MinY || y > MaxY || z < MinZ || z > MaxZ)
        {
            return false;
        }

        var first = (CrossingsAlong(x, y, z, 0.8017837257372732, 0.5345224838248488, 0.2672612419124244) & 1) == 1;
        var second = (CrossingsAlong(x, y, z, -0.3713906763541037, 0.7427813527082074, -0.5570860145311556) & 1) == 1;

        if (first == second)
        {
            return first;
        }

        return (CrossingsAlong(x, y, z, 0.1414213562373095, -0.5656854249492381, 0.8125) & 1) == 1;
    }

    /// <summary>The distance from a point to the surface: negative inside, positive outside.</summary>
    /// <param name="x">x, in meters.</param>
    /// <param name="y">y, in meters.</param>
    /// <param name="z">z, in meters.</param>
    /// <returns>The signed distance, in meters.</returns>
    public double SignedDistance(double x, double y, double z)
    {
        var distance = Distance(x, y, z);

        return Inside(x, y, z) ? -distance : distance;
    }

    /// <summary>Where a segment first enters the solid, as a fraction of the segment.</summary>
    /// <param name="fromX">Start x, in meters.</param>
    /// <param name="fromY">Start y, in meters.</param>
    /// <param name="fromZ">Start z, in meters.</param>
    /// <param name="toX">End x, in meters.</param>
    /// <param name="toY">End y, in meters.</param>
    /// <param name="toZ">End z, in meters.</param>
    /// <param name="slack">
    /// How near the surface a point of the segment may be and count as on it, in meters: the
    /// solid is met where the segment first comes within this of it, whether or not it goes
    /// on to cross the surface.
    /// </param>
    /// <returns>The fraction at which the solid is first met, or null when the segment misses it.</returns>
    /// <remarks>
    /// The slack holds along the whole segment, as it does for a box or a cylinder, whose
    /// tests grow the solid by it. A part's face lies a rounding off a plane of mesh nodes as
    /// often as on it - a binary STL holds single-precision corners - and an arm running in
    /// that plane must be met by the face whichever side the rounding fell.
    /// </remarks>
    public double? FirstEntry(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ, double slack)
    {
        if (Triangles == 0)
        {
            return null;
        }

        if (SignedDistance(fromX, fromY, fromZ) <= slack)
        {
            return 0.0;
        }

        var dx = toX - fromX;
        var dy = toY - fromY;
        var dz = toZ - fromZ;

        var first = double.PositiveInfinity;
        Span<int> stack = stackalloc int[64];
        var depth = 0;

        stack[depth++] = 0;

        while (depth > 0)
        {
            var node = stack[--depth];

            if (!Reaches(node, fromX, fromY, fromZ, dx, dy, dz, Math.Min(first, 1.0), slack))
            {
                continue;
            }

            if (IsLeaf(node))
            {
                for (var t = _first[node]; t < _first[node] + _count[node]; t++)
                {
                    var at = Crossing(t, fromX, fromY, fromZ, dx, dy, dz);

                    if (at >= 0.0 && at <= 1.0)
                    {
                        first = Math.Min(first, at);
                    }
                    else if (slack > 0.0)
                    {
                        // Not crossed, and perhaps passed beside within the slack.
                        var near = Beside(t, fromX, fromY, fromZ, dx, dy, dz, slack);

                        if (near < first)
                        {
                            first = near;
                        }
                    }
                }

                continue;
            }

            stack[depth++] = Left(node);
            stack[depth++] = Right(node);
        }

        return double.IsFinite(first) ? first : null;
    }
}
