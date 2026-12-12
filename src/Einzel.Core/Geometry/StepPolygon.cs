namespace Einzel.Core.Geometry;

/// <summary>Divides a flat polygon with holes into triangles whose corners are its own points.</summary>
/// <remarks>
/// <para>
/// No point is added and none is left out, which is the property a face of a solid needs:
/// the points along a face's boundary are shared with the faces next to it, so a triangle
/// corner that is not one of them, or one of them that is no triangle's corner, is a gap in
/// the surface.
/// </para>
/// <para>
/// A hole is joined to the outline by a cut to a point of it that the hole can see, which
/// makes one outline of the two (Eberly, "Triangulation by Ear Clipping"), and the outline
/// is then cut down an ear at a time. The triangles' areas are added up and compared with
/// the polygon's by the caller, so a division that went wrong is refused and not used.
/// </para>
/// </remarks>
internal static class StepPolygon
{
    /// <summary>Twice the signed area of a ring: positive when it runs counterclockwise.</summary>
    /// <param name="x">Every point's first coordinate.</param>
    /// <param name="y">Every point's second coordinate.</param>
    /// <param name="ring">The ring's points, in order, the last joined to the first.</param>
    /// <returns>Twice the area, signed.</returns>
    public static double TwiceArea(IReadOnlyList<double> x, IReadOnlyList<double> y, IReadOnlyList<int> ring)
    {
        var sum = 0.0;

        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            sum += (x[a] * y[b]) - (x[b] * y[a]);
        }

        return sum;
    }

    /// <summary>Divides a polygon into triangles.</summary>
    /// <param name="x">Every point's first coordinate.</param>
    /// <param name="y">Every point's second coordinate.</param>
    /// <param name="outline">The outline, counterclockwise.</param>
    /// <param name="holes">The holes, each clockwise.</param>
    /// <returns>The triangles, three points each.</returns>
    public static List<(int A, int B, int C)> Divide(
        IReadOnlyList<double> x,
        IReadOnlyList<double> y,
        IReadOnlyList<int> outline,
        IReadOnlyList<IReadOnlyList<int>> holes)
    {
        var ring = new List<int>(outline);

        // The hole reaching furthest right is joined first: nothing can lie between it and
        // the outline to its right but the outline itself.
        var order = new List<IReadOnlyList<int>>(holes);
        order.Sort((p, q) => Rightmost(x, q).X.CompareTo(Rightmost(x, p).X));

        foreach (var hole in order)
        {
            Join(x, y, ring, hole);
        }

        return Clip(x, y, ring);
    }

    private static (double X, int At) Rightmost(IReadOnlyList<double> x, IReadOnlyList<int> ring)
    {
        var at = 0;

        for (var i = 1; i < ring.Count; i++)
        {
            if (x[ring[i]] > x[ring[at]])
            {
                at = i;
            }
        }

        return (x[ring[at]], at);
    }

    private static double Cross(IReadOnlyList<double> x, IReadOnlyList<double> y, int a, int b, int c) =>
        ((x[b] - x[a]) * (y[c] - y[a])) - ((y[b] - y[a]) * (x[c] - x[a]));

    private static void Join(IReadOnlyList<double> x, IReadOnlyList<double> y, List<int> ring, IReadOnlyList<int> hole)
    {
        var (mx, start) = Rightmost(x, hole);
        var m = hole[start];
        var my = y[m];

        // The nearest place to the right of the hole's rightmost point where the outline
        // crosses its level.
        var hitX = double.PositiveInfinity;
        var hit = -1;

        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];

            if ((y[a] > my) == (y[b] > my) && y[a] != my && y[b] != my)
            {
                continue;
            }

            if (y[a] == y[b])
            {
                continue;
            }

            var t = (my - y[a]) / (y[b] - y[a]);

            if (t < 0.0 || t > 1.0)
            {
                continue;
            }

            var at = x[a] + (t * (x[b] - x[a]));

            if (at >= mx && at < hitX)
            {
                hitX = at;
                hit = x[a] >= x[b] ? i : (i + 1) % ring.Count;
            }
        }

        if (hit < 0)
        {
            throw new FormatException("a hole in a face is not inside the face's outline");
        }

        // Between the hole's point, the crossing and the chosen end of the crossed side there
        // may be a point of the outline that hides that end; the one nearest the level is
        // the one the hole's point can see.
        var p = ring[hit];
        var best = hit;
        var bestSlope = double.PositiveInfinity;
        var bestDistance = double.PositiveInfinity;

        if (x[p] != hitX || y[p] != my)
        {
            for (var i = 0; i < ring.Count; i++)
            {
                var v = ring[i];

                if (x[v] < mx || (x[v] == x[p] && y[v] == y[p]) || !Within(mx, my, hitX, my, x[p], y[p], x[v], y[v]))
                {
                    continue;
                }

                var prev = ring[(i + ring.Count - 1) % ring.Count];
                var next = ring[(i + 1) % ring.Count];

                if (Cross(x, y, prev, v, next) > 0.0)
                {
                    // A point where the outline turns left cannot hide anything from inside.
                    continue;
                }

                var slope = Math.Abs(y[v] - my) / (x[v] - mx);
                var distance = ((x[v] - mx) * (x[v] - mx)) + ((y[v] - my) * (y[v] - my));

                if (slope < bestSlope || (slope == bestSlope && distance < bestDistance))
                {
                    bestSlope = slope;
                    bestDistance = distance;
                    best = i;
                }
            }
        }

        // Where the chosen point is in the outline more than once (an earlier cut ends there),
        // the place is the one whose corner the hole's point is inside.
        var chosen = ring[best];

        for (var i = 0; i < ring.Count; i++)
        {
            var v = ring[i];

            if (x[v] != x[chosen] || y[v] != y[chosen])
            {
                continue;
            }

            var prev = ring[(i + ring.Count - 1) % ring.Count];
            var next = ring[(i + 1) % ring.Count];

            if (InCorner(x, y, prev, v, next, mx, my))
            {
                best = i;
                break;
            }
        }

        var joined = new List<int>(ring.Count + hole.Count + 2);
        joined.AddRange(ring.GetRange(0, best + 1));

        for (var i = 0; i <= hole.Count; i++)
        {
            joined.Add(hole[(start + i) % hole.Count]);
        }

        joined.Add(ring[best]);
        joined.AddRange(ring.GetRange(best + 1, ring.Count - best - 1));
        ring.Clear();
        ring.AddRange(joined);
    }

    private static bool InCorner(
        IReadOnlyList<double> x,
        IReadOnlyList<double> y,
        int prev,
        int at,
        int next,
        double px,
        double py)
    {
        double Side(int a, int b) => ((x[b] - x[a]) * (py - y[a])) - ((y[b] - y[a]) * (px - x[a]));

        return Cross(x, y, prev, at, next) >= 0.0
            ? Side(prev, at) >= 0.0 && Side(at, next) >= 0.0
            : Side(prev, at) >= 0.0 || Side(at, next) >= 0.0;
    }

    private static bool Within(double ax, double ay, double bx, double by, double cx, double cy, double px, double py)
    {
        var d1 = ((bx - ax) * (py - ay)) - ((by - ay) * (px - ax));
        var d2 = ((cx - bx) * (py - by)) - ((cy - by) * (px - bx));
        var d3 = ((ax - cx) * (py - cy)) - ((ay - cy) * (px - cx));
        var negative = d1 < 0.0 || d2 < 0.0 || d3 < 0.0;
        var positive = d1 > 0.0 || d2 > 0.0 || d3 > 0.0;
        return !(negative && positive);
    }

    private static List<(int A, int B, int C)> Clip(IReadOnlyList<double> x, IReadOnlyList<double> y, List<int> ring)
    {
        var count = ring.Count;
        var triangles = new List<(int, int, int)>(Math.Max(0, count - 2));

        if (count < 3)
        {
            return triangles;
        }

        var prev = new int[count];
        var next = new int[count];

        for (var i = 0; i < count; i++)
        {
            prev[i] = (i + count - 1) % count;
            next[i] = (i + 1) % count;
        }

        var left = count;
        var at = 0;
        var since = 0;

        while (left > 3)
        {
            if (IsEar(x, y, ring, prev, next, at, strict: true))
            {
                Cut(at);
                since = 0;
                continue;
            }

            at = next[at];
            since++;

            if (since < left)
            {
                continue;
            }

            // No corner is plainly an ear, which happens where points lie in a line or on
            // one another. The corner that turns left most is cut whatever is near it; the
            // caller's check of the areas says whether that was right.
            var pick = at;
            var most = double.NegativeInfinity;
            var walk = at;

            for (var i = 0; i < left; i++)
            {
                var turn = Cross(x, y, ring[prev[walk]], ring[walk], ring[next[walk]]);
                var clear = IsEar(x, y, ring, prev, next, walk, strict: false);
                var score = clear ? turn : turn - double.MaxValue / 4.0;

                if (score > most)
                {
                    most = score;
                    pick = walk;
                }

                walk = next[walk];
            }

            at = pick;
            Cut(at);
            since = 0;
        }

        triangles.Add((ring[prev[at]], ring[at], ring[next[at]]));
        return triangles;

        void Cut(int ear)
        {
            triangles.Add((ring[prev[ear]], ring[ear], ring[next[ear]]));
            next[prev[ear]] = next[ear];
            prev[next[ear]] = prev[ear];
            at = prev[ear];
            left--;
        }
    }

    private static bool IsEar(
        IReadOnlyList<double> x,
        IReadOnlyList<double> y,
        List<int> ring,
        int[] prev,
        int[] next,
        int at,
        bool strict)
    {
        var a = ring[prev[at]];
        var b = ring[at];
        var c = ring[next[at]];
        var turn = Cross(x, y, a, b, c);

        if (strict ? turn <= 0.0 : turn < 0.0)
        {
            return false;
        }

        // Only a point where the outline turns right can lie inside an ear and spoil it.
        for (var walk = next[next[at]]; walk != prev[at]; walk = next[walk])
        {
            var p = ring[walk];

            if ((x[p] == x[a] && y[p] == y[a]) || (x[p] == x[b] && y[p] == y[b]) || (x[p] == x[c] && y[p] == y[c]))
            {
                continue;
            }

            if (Cross(x, y, ring[prev[walk]], p, ring[next[walk]]) > 0.0)
            {
                continue;
            }

            if (Within(x[a], y[a], x[b], y[b], x[c], y[c], x[p], y[p]))
            {
                return false;
            }
        }

        return true;
    }
}
