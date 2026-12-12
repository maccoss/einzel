namespace Einzel.Core.Geometry;

/// <summary>Turns one face of a STEP solid into triangles.</summary>
/// <remarks>
/// <para>
/// <b>The boundary is given, and is not added to.</b> A face's edges are divided into points
/// once, by whoever reads the solid, and both faces an edge lies between are handed the same
/// points. This divides the face into triangles whose corners on the boundary are exactly
/// those, so two faces meet without a gap, and adds points only inside the face, where a
/// curved surface needs them to stay within the tolerance.
/// </para>
/// <para>
/// <b>Worked in the surface's own two numbers.</b> A point of the boundary is given its
/// parameters on the surface, the face becomes a flat polygon in them, and that is what is
/// divided. On a surface that comes back on itself the polygon has to be cut open first:
/// a face right round a cylinder is cut along a line from one of its boundaries to the
/// other, and one that reaches a sphere's pole or a cone's tip has the pole as a whole side
/// of its polygon, every point of that side being the one point in space.
/// </para>
/// </remarks>
internal sealed class StepFace
{
    private const double Turn = 2.0 * Math.PI;

    /// <summary>
    /// The most triangles one face is cut into. A tolerance that asks for more is nearly
    /// always a slip of a unit, and is refused in seconds where it would otherwise take all
    /// the memory there is.
    /// </summary>
    private const int MostTriangles = 2_000_000;

    private readonly StepSurface _surface;
    private readonly double _tolerance;
    private readonly bool _flip;
    private readonly bool _reverse;
    private readonly double _rowStep;
    private readonly List<double> _u = [];
    private readonly List<double> _v = [];
    private readonly List<double> _x = [];
    private readonly List<double> _y = [];
    private readonly List<Vec3> _p = [];

    private StepFace(StepSurface surface, bool sameSense, bool reverse, double tolerance)
    {
        _reverse = reverse;
        _surface = surface;
        _tolerance = tolerance;
        _flip = !sameSense;
        _rowStep = StepCurve.Step(surface.LengthOfU, tolerance);
    }

    /// <summary>Adds a face's triangles to a list.</summary>
    /// <param name="surface">The surface the face lies on.</param>
    /// <param name="loops">The face's boundaries, each a closed run of points in the order the face gives it.</param>
    /// <param name="sameSense">Whether the face's outward side is the surface's own.</param>
    /// <param name="reversed">Whether the shell the face belongs to is used inside out, as the wall of a hollow is.</param>
    /// <param name="tolerance">How far a triangle may stand from the surface.</param>
    /// <param name="corners">Where the triangles go, nine numbers each, their corners counterclockwise seen from outside the solid.</param>
    /// <exception cref="FormatException">The face is bounded in a way this does not divide.</exception>
    public static void Facet(
        StepSurface surface,
        IReadOnlyList<List<Vec3>> loops,
        bool sameSense,
        bool reversed,
        double tolerance,
        List<double> corners)
    {
        var cleaned = new List<List<Vec3>>();

        foreach (var loop in loops)
        {
            var kept = Clean(loop);

            if (kept.Count >= 3)
            {
                cleaned.Add(kept);
            }
        }

        var face = new StepFace(surface, sameSense, reversed, tolerance);
        var rings = face.Rings(cleaned);

        if (rings.Exists(r => r.TurnsV != 0))
        {
            if (rings.Exists(r => r.Turns != 0))
            {
                throw new FormatException(
                    $"a face on a {surface.Kind} has a boundary that goes round it both ways at once, which this reader does not divide");
            }

            // The boundaries go round the other way: the same face with its two numbers
            // changed over, which also changes which side is which.
            surface = new StepTurned(surface);
            face = new StepFace(surface, !sameSense, reversed, tolerance);
            rings = face.Rings(cleaned);
        }

        face.Divide(rings, corners);
    }

    /// <summary>A loop without repeated points and without the stretches it goes out along and straight back.</summary>
    private static List<Vec3> Clean(List<Vec3> loop)
    {
        var points = new List<Vec3>(loop);

        // A seam is an edge a boundary runs along and then back along. In the surface's two
        // numbers its two sides are a turn apart; as points in space they are one line, and
        // a boundary that is nothing else has no extent. Taking one out can leave the points
        // either side of it the same point, so both are looked for until neither is found.
        var changed = true;

        while (changed && points.Count >= 2)
        {
            changed = false;

            for (var i = 0; i < points.Count && points.Count >= 2; i++)
            {
                var next = (i + 1) % points.Count;

                if (points[i] == points[next])
                {
                    points.RemoveAt(next);
                    changed = true;
                    i--;
                }
            }

            for (var i = 0; i < points.Count && points.Count >= 3; i++)
            {
                var before = points[(i + points.Count - 1) % points.Count];
                var second = (i + 1) % points.Count;

                if (before == points[second])
                {
                    points.RemoveAt(Math.Max(i, second));
                    points.RemoveAt(Math.Min(i, second));
                    changed = true;
                    break;
                }
            }
        }

        return points.Count >= 3 ? points : [];
    }

    private sealed class Ring(List<int> ids, int turns, int turnsV)
    {
        public List<int> Ids { get; } = ids;

        public int Turns { get; set; } = turns;

        public int TurnsV { get; } = turnsV;
    }

    private int Add(double u, double v, Vec3 p)
    {
        _u.Add(u);
        _v.Add(v);
        _x.Add(u * _surface.LengthOfU);
        _y.Add(v * _surface.LengthOfV);
        _p.Add(p);
        return _p.Count - 1;
    }

    private void Shift(int id, double du, double dv)
    {
        _u[id] += du;
        _v[id] += dv;
        _x[id] = _u[id] * _surface.LengthOfU;
        _y[id] = _v[id] * _surface.LengthOfV;
    }

    private void Shift(Ring ring, double du, double dv)
    {
        foreach (var id in ring.Ids)
        {
            Shift(id, du, dv);
        }
    }

    private List<Ring> Rings(List<List<Vec3>> loops)
    {
        var rings = new List<Ring>();

        foreach (var loop in loops)
        {
            var ring = Parameters(loop);

            if (ring is null)
            {
                continue;
            }

            if (_flip)
            {
                ring.Ids.Reverse();
                ring.Turns = -ring.Turns;
            }

            rings.Add(ring);
        }

        return rings;
    }

    /// <summary>A boundary as points in the surface's two numbers.</summary>
    private Ring? Parameters(List<Vec3> loop)
    {
        var count = loop.Count;
        var firstOnAxis = -1;
        var offAxis = 0;

        for (var i = 0; i < count; i++)
        {
            if (_surface.OnAxis(loop[i]))
            {
                firstOnAxis = firstOnAxis < 0 ? i : firstOnAxis;
            }
            else
            {
                offAxis++;
            }
        }

        if (offAxis == 0)
        {
            return null;
        }

        if (firstOnAxis < 0)
        {
            var ids = new List<int>(count);
            var (u, v) = _surface.Of(loop[0], 0.0, 0.0);
            var (u0, v0) = (u, v);
            ids.Add(Add(u, v, loop[0]));

            for (var i = 1; i < count; i++)
            {
                (u, v) = _surface.Of(loop[i], u, v);
                ids.Add(Add(u, v, loop[i]));
            }

            var (uc, vc) = _surface.Of(loop[0], u, v);

            return new Ring(
                ids,
                _surface.TurnsInU ? (int)Math.Round((uc - u0) / Turn) : 0,
                _surface.TurnsInV ? (int)Math.Round((vc - v0) / Turn) : 0);
        }

        // The boundary passes through a point where the first number means nothing: a pole
        // or a tip. It is taken as stretches between such points. Each stretch is all of a
        // piece; how many whole turns one stretch stands from the next is not, and is settled
        // by which choice makes the face the side its boundary says it is.
        var runs = new List<List<(double U, double V, Vec3 P)>>();
        var gaps = new List<Vec3>();
        var current = new List<(double U, double V, Vec3 P)>();

        for (var k = 1; k <= count; k++)
        {
            var point = loop[(firstOnAxis + k) % count];

            if (_surface.OnAxis(point))
            {
                if (current.Count > 0)
                {
                    runs.Add(current);
                    gaps.Add(point);
                    current = [];
                }
                else if (gaps.Count > 0)
                {
                    gaps[^1] = point;
                }

                continue;
            }

            var (u, v) = current.Count == 0
                ? _surface.Of(point, 0.0, 0.0)
                : _surface.Of(point, current[^1].U, current[^1].V);
            current.Add((u, v, point));
        }

        if (runs.Count > 4)
        {
            throw new FormatException(
                $"a face on a {_surface.Kind} has a boundary through its axis more than four times, which this reader does not divide");
        }

        var choices = 1;

        for (var i = 1; i < runs.Count; i++)
        {
            choices *= 3;
        }

        var shifts = new double[runs.Count];
        var best = new double[runs.Count];
        var bestArea = double.NaN;

        for (var choice = 0; choice < choices; choice++)
        {
            var code = choice;
            shifts[0] = 0.0;

            for (var j = 1; j < runs.Count; j++)
            {
                var end = runs[j - 1][^1].U + shifts[j - 1];
                var nearest = Turn * Math.Round((end - runs[j][0].U) / Turn);
                shifts[j] = nearest + (Turn * ((code % 3) - 1));
                code /= 3;
            }

            // The area the boundary goes round, with each pole as a level side.
            var area = 0.0;
            var (px, py) = (0.0, 0.0);
            var started = false;
            var (sx, sy) = (0.0, 0.0);

            void Corner(double u, double v)
            {
                var (x, y) = (u * _surface.LengthOfU, v * _surface.LengthOfV);

                if (started)
                {
                    area += (px * y) - (x * py);
                }
                else
                {
                    (sx, sy) = (x, y);
                    started = true;
                }

                (px, py) = (x, y);
            }

            for (var j = 0; j < runs.Count; j++)
            {
                foreach (var (u, v, _) in runs[j])
                {
                    Corner(u + shifts[j], v);
                }

                var level = _surface.Of(gaps[j], 0.0, runs[j][^1].V).V;
                var nextRun = (j + 1) % runs.Count;
                Corner(runs[j][^1].U + shifts[j], level);
                Corner(runs[nextRun][0].U + shifts[nextRun], level);
            }

            area += (px * sy) - (sx * py);
            area = _flip ? -area : area;

            var better = double.IsNaN(bestArea)
                || (area > 0.0 && (bestArea <= 0.0 || area < bestArea))
                || (area <= 0.0 && bestArea <= 0.0 && Math.Abs(area) < Math.Abs(bestArea));

            if (better)
            {
                bestArea = area;
                shifts.CopyTo(best, 0);
            }
        }

        var made = new List<int>();

        for (var j = 0; j < runs.Count; j++)
        {
            foreach (var (u, v, p) in runs[j])
            {
                made.Add(Add(u + best[j], v, p));
            }

            var level = _surface.Of(gaps[j], 0.0, runs[j][^1].V).V;
            var nextRun = (j + 1) % runs.Count;
            made.AddRange(Level(runs[j][^1].U + best[j], runs[nextRun][0].U + best[nextRun], level, gaps[j]));
        }

        return new Ring(made, 0, 0);
    }

    /// <summary>A side of a polygon that is one point in space: a pole or a tip, from one value of u to another.</summary>
    private List<int> Level(double from, double to, double v, Vec3 point)
    {
        var pieces = (int)Math.Ceiling(Math.Abs(to - from) / _rowStep);
        var ids = new List<int>(pieces + 1) { Add(from, v, point) };

        for (var i = 1; i <= pieces; i++)
        {
            ids.Add(Add(from + ((to - from) * i / pieces), v, point));
        }

        return ids;
    }

    private double TwiceArea(IReadOnlyList<int> ring) => StepPolygon.TwiceArea(_x, _y, ring);

    private double MeanV(Ring ring)
    {
        var sum = 0.0;

        foreach (var id in ring.Ids)
        {
            sum += _v[id];
        }

        return sum / ring.Ids.Count;
    }

    private double MeanU(List<int> ids)
    {
        var sum = 0.0;

        foreach (var id in ids)
        {
            sum += _u[id];
        }

        return sum / ids.Count;
    }

    private void Divide(List<Ring> rings, List<double> corners)
    {
        var kind = _surface.Kind;

        if (rings.Count == 0 && _surface.TurnsInU && _surface.TurnsInV)
        {
            Whole(corners);
            return;
        }

        var round = rings.FindAll(r => r.Turns != 0);
        var plain = rings.FindAll(r => r.Turns == 0);
        List<int> outline;
        var holes = new List<List<int>>();

        if (round.Count == 0 && (_surface.Flat || _surface.OneSided || !_surface.TurnsInU))
        {
            // Nothing to be on the other side of: the largest boundary is the outline and
            // the rest are holes in it, whichever way each was written.
            if (plain.Count == 0)
            {
                throw new FormatException($"a face on a {kind} has no boundary");
            }

            plain.Sort((p, q) => Math.Abs(TwiceArea(q.Ids)).CompareTo(Math.Abs(TwiceArea(p.Ids))));
            outline = plain[0].Ids;
            plain.RemoveAt(0);
            Place(plain, MeanU(outline), double.NaN);
        }
        else if (round.Count == 0)
        {
            var outer = plain.FindAll(r => TwiceArea(r.Ids) > 0.0);

            if (outer.Count > 1)
            {
                throw new FormatException($"a face on a {kind} has more than one outer boundary");
            }

            if (outer.Count == 1)
            {
                outline = outer[0].Ids;
                plain.Remove(outer[0]);
                Place(plain, MeanU(outline), _surface.TurnsInV ? MeanV(outer[0]) : double.NaN);
            }
            else
            {
                // Every boundary is a hole: the face is the whole surface but for them.
                var down = _surface.ClosesAt(false, 0.0);
                var up = _surface.ClosesAt(true, 0.0);

                if (down is null || up is null)
                {
                    throw new FormatException(
                        $"a face is the whole of a {kind} but for holes in it, which this reader does not divide");
                }

                var start = Clear(null, plain);
                outline = Band(null, null, start, down.Value, up.Value);
                Place(plain, start + Math.PI, double.NaN);
            }
        }
        else
        {
            if (round.Count > 2)
            {
                throw new FormatException($"a face on a {kind} has more than two boundaries that go right round it");
            }

            Ring? lower;
            Ring? upper;
            double? lowerAt = null;
            double? upperAt = null;

            if (round.Count == 2)
            {
                if (_surface.TurnsInV)
                {
                    // On a torus either of the two bands between two rings is a face, and
                    // only the way the rings are written says which.
                    if (round[0].Turns == round[1].Turns)
                    {
                        throw new FormatException("a face on a torus has two boundaries going round it the same way");
                    }

                    (lower, upper) = round[0].Turns > 0 ? (round[0], round[1]) : (round[1], round[0]);
                    var gap = MeanV(upper) - MeanV(lower);
                    var lift = (Turn * Math.Ceiling(-gap / Turn)) + (gap % Turn == 0.0 ? Turn : 0.0);
                    Shift(upper, 0.0, lift);
                }
                else
                {
                    (lower, upper) = MeanV(round[0]) <= MeanV(round[1]) ? (round[0], round[1]) : (round[1], round[0]);
                }
            }
            else
            {
                var only = round[0];
                var level = MeanV(only);
                var above = _surface.ClosesAt(true, level);
                var below = _surface.ClosesAt(false, level);

                if (above is not null && below is not null)
                {
                    // A sphere: the face is the cap on the side the boundary is written for.
                    (lower, upper) = only.Turns > 0 ? (only, null) : ((Ring?)null, only);
                    (lowerAt, upperAt) = only.Turns > 0 ? (null, above) : (below, (double?)null);
                }
                else if (above is not null)
                {
                    (lower, upper, upperAt) = (only, null, above);
                }
                else if (below is not null)
                {
                    (lower, upper, lowerAt) = (null, only, below);
                }
                else
                {
                    throw new FormatException(
                        $"a face on a {kind} has one boundary that goes right round it and nothing to end it on the other side");
                }
            }

            Orient(lower, 1);
            Orient(upper, -1);
            var start = Clear(lower ?? upper, plain);
            outline = Band(lower, upper, start, lowerAt ?? 0.0, upperAt ?? 0.0);
            Place(plain, start + Math.PI, _surface.TurnsInV ? 0.5 * (MeanV(lower!) + MeanV(upper!)) : double.NaN);
        }

        if (TwiceArea(outline) < 0.0)
        {
            outline.Reverse();
        }

        foreach (var hole in plain)
        {
            if (TwiceArea(hole.Ids) > 0.0)
            {
                hole.Ids.Reverse();
            }

            holes.Add(hole.Ids);
        }

        var triangles = StepPolygon.Divide(_x, _y, outline, holes);
        Check(triangles, outline, holes);

        if (!_surface.Flat)
        {
            triangles = Refine(Flip(triangles, first: true));
        }

        Emit(triangles, corners);
    }

    /// <summary>Writes triangles out with the face's outward side to the left of each one's corners.</summary>
    private void Emit(List<(int A, int B, int C)> triangles, List<double> corners)
    {
        foreach (var (a, b, c) in triangles)
        {
            Put(corners, _p[a]);
            Put(corners, _p[_flip != _reverse ? c : b]);
            Put(corners, _p[_flip != _reverse ? b : c]);
        }
    }

    /// <summary>
    /// A face that is the whole of a surface that comes back on itself both ways, a torus:
    /// a net of points round it each way, with nothing to cut open.
    /// </summary>
    private void Whole(List<double> corners)
    {
        var across = (int)Math.Ceiling(Turn / StepCurve.Step(_surface.LengthOfU, 0.5 * _tolerance));
        var round = (int)Math.Ceiling(Turn / StepCurve.Step(_surface.LengthOfV, 0.5 * _tolerance));
        var ids = new int[across, round];

        for (var i = 0; i < across; i++)
        {
            for (var j = 0; j < round; j++)
            {
                var (u, v) = (Turn * i / across, Turn * j / round);
                ids[i, j] = Add(u, v, _surface.At(u, v));
            }
        }

        var triangles = new List<(int, int, int)>(2 * across * round);

        for (var i = 0; i < across; i++)
        {
            for (var j = 0; j < round; j++)
            {
                var (i1, j1) = ((i + 1) % across, (j + 1) % round);
                triangles.Add((ids[i, j], ids[i1, j], ids[i1, j1]));
                triangles.Add((ids[i, j], ids[i1, j1], ids[i, j1]));
            }
        }

        Emit(triangles, corners);
    }

    private static void Put(List<double> corners, Vec3 p)
    {
        corners.Add(p.X);
        corners.Add(p.Y);
        corners.Add(p.Z);
    }

    private static void Orient(Ring? ring, int turns)
    {
        if (ring is not null && ring.Turns != turns)
        {
            ring.Ids.Reverse();
            ring.Turns = turns;
        }
    }

    /// <summary>Moves holes by whole turns to where the outline is.</summary>
    private void Place(List<Ring> holes, double nearU, double nearV)
    {
        foreach (var hole in holes)
        {
            var du = _surface.TurnsInU ? Turn * Math.Round((nearU - MeanU(hole.Ids)) / Turn) : 0.0;
            var dv = _surface.TurnsInV && !double.IsNaN(nearV) ? Turn * Math.Round((nearV - MeanV(hole)) / Turn) : 0.0;

            if (du != 0.0 || dv != 0.0)
            {
                Shift(hole, du, dv);
            }
        }
    }

    /// <summary>
    /// A value of u at which a face that goes right round its surface can be cut open without
    /// cutting through a hole.
    /// </summary>
    private double Clear(Ring? along, List<Ring> holes)
    {
        var spans = new List<(double From, double Width)>();

        foreach (var hole in holes)
        {
            var low = double.PositiveInfinity;
            var high = double.NegativeInfinity;

            foreach (var id in hole.Ids)
            {
                low = Math.Min(low, _u[id]);
                high = Math.Max(high, _u[id]);
            }

            spans.Add((low, high - low));
        }

        double Room(double u)
        {
            var least = double.PositiveInfinity;

            foreach (var (from, width) in spans)
            {
                var into = (u - from) % Turn;
                into = into < 0.0 ? into + Turn : into;
                least = Math.Min(least, into <= width ? -1.0 : Math.Min(into - width, Turn - into));
            }

            return least;
        }

        var best = double.NaN;
        var bestRoom = double.NegativeInfinity;

        if (along is not null)
        {
            // The cut starts at one of the boundary's own points.
            foreach (var id in along.Ids)
            {
                var room = Room(_u[id]);

                if (room > bestRoom)
                {
                    bestRoom = room;
                    best = _u[id];
                }
            }
        }
        else
        {
            for (var i = 0; i < 720; i++)
            {
                var u = Turn * i / 720;
                var room = Room(u);

                if (room > bestRoom)
                {
                    bestRoom = room;
                    best = u;
                }
            }
        }

        if (bestRoom < 0.0)
        {
            throw new FormatException(
                $"a face that goes right round a {_surface.Kind} has holes all the way round it, which this reader does not divide");
        }

        return best;
    }

    /// <summary>
    /// The outline of a face that goes right round its surface, cut open at one value of u:
    /// along its lower boundary, up the cut, back along its upper boundary and down the cut.
    /// </summary>
    private List<int> Band(Ring? lower, Ring? upper, double start, double lowerAt, double upperAt)
    {
        List<int> bottom;

        if (lower is not null)
        {
            var count = lower.Ids.Count;
            var s = 0;

            for (var i = 1; i < count; i++)
            {
                if (Math.Abs(_u[lower.Ids[i]] - start) < Math.Abs(_u[lower.Ids[s]] - start))
                {
                    s = i;
                }
            }

            bottom = new List<int>(count + 1);

            for (var k = 0; k < count; k++)
            {
                var index = (s + k) % count;

                if (index < s)
                {
                    Shift(lower.Ids[index], Turn, 0.0);
                }

                bottom.Add(lower.Ids[index]);
            }

            var first = bottom[0];
            start = _u[first];
            bottom.Add(Add(_u[first] + Turn, _v[first], _p[first]));
        }
        else
        {
            bottom = Level(start, start + Turn, lowerAt, _surface.At(start, lowerAt));
        }

        List<int> top;

        if (upper is not null)
        {
            var count = upper.Ids.Count;
            var target = start + Turn;
            var t = 0;
            var least = double.PositiveInfinity;

            for (var i = 0; i < count; i++)
            {
                var u = _u[upper.Ids[i]];
                var off = Math.Abs(u + (Turn * Math.Round((target - u) / Turn)) - target);

                if (off < least)
                {
                    least = off;
                    t = i;
                }
            }

            var move = Turn * Math.Round((target - _u[upper.Ids[t]]) / Turn);
            top = new List<int>(count + 1);

            for (var k = 0; k < count; k++)
            {
                var index = (t + k) % count;
                Shift(upper.Ids[index], move - (index < t ? Turn : 0.0), 0.0);
                top.Add(upper.Ids[index]);
            }

            var first = top[0];
            top.Add(Add(_u[first] - Turn, _v[first], _p[first]));
        }
        else
        {
            top = Level(start + Turn, start, upperAt, _surface.At(start, upperAt));
        }

        // The cut: the same points in space going up on the right as coming down on the left.
        var a = bottom[^1];
        var b = top[0];
        var pieces = 1;

        while (pieces < 4096 && !Close(a, b, pieces))
        {
            pieces *= 2;
        }

        var outline = new List<int>(bottom);
        var back = new List<int>();

        for (var i = 1; i < pieces; i++)
        {
            var f = (double)i / pieces;
            var u = _u[a] + ((_u[b] - _u[a]) * f);
            var v = _v[a] + ((_v[b] - _v[a]) * f);
            var p = _surface.At(u, v);
            outline.Add(Add(u, v, p));
            back.Add(Add(u - Turn, v, p));
        }

        outline.AddRange(top);
        back.Reverse();
        outline.AddRange(back);
        return outline;
    }

    private bool Close(int a, int b, int pieces)
    {
        var before = _p[a];

        for (var i = 1; i <= pieces; i++)
        {
            var f = (double)i / pieces;
            var half = (i - 0.5) / pieces;
            var here = i == pieces ? _p[b] : _surface.At(_u[a] + ((_u[b] - _u[a]) * f), _v[a] + ((_v[b] - _v[a]) * f));
            var on = _surface.At(_u[a] + ((_u[b] - _u[a]) * half), _v[a] + ((_v[b] - _v[a]) * half));

            if ((on - ((before + here) * 0.5)).Length > _tolerance)
            {
                return false;
            }

            before = here;
        }

        return true;
    }

    private void Check(List<(int A, int B, int C)> triangles, List<int> outline, List<List<int>> holes)
    {
        var whole = TwiceArea(outline);

        foreach (var hole in holes)
        {
            whole += TwiceArea(hole);
        }

        var sum = 0.0;
        var backward = 0.0;

        foreach (var (a, b, c) in triangles)
        {
            var twice = ((_x[b] - _x[a]) * (_y[c] - _y[a])) - ((_y[b] - _y[a]) * (_x[c] - _x[a]));
            sum += twice;
            backward += Math.Min(twice, 0.0);
        }

        if (!(Math.Abs(sum - whole) <= 1e-7 * Math.Abs(whole)) || !(-backward <= 1e-7 * Math.Abs(whole)))
        {
            throw new FormatException(
                $"a face on a {_surface.Kind} could not be divided into triangles that cover it exactly once");
        }
    }

    /// <summary>
    /// How far the middle of the straight side between two points stands from the surface:
    /// to the point of the surface under it, not to the point half way between the two in the
    /// surface's own numbers, which on a cone lies to one side of it and would have every
    /// slanting side cut again for standing off sideways.
    /// </summary>
    /// <remarks>
    /// Only for a side that is short round the surface. Two points a whole turn apart are
    /// one point in space, and the straight side between them has no length and stands off
    /// nothing, while in the surface's numbers it runs right round: such a side is measured
    /// to the point half way round, which is far, so that it is cut.
    /// </remarks>
    private double Sag(int a, int b)
    {
        var (halfU, halfV) = (0.5 * (_u[a] + _u[b]), 0.5 * (_v[a] + _v[b]));
        var middle = (_p[a] + _p[b]) * 0.5;
        var across = (_surface.At(halfU, halfV) - middle).Length;

        if (across <= _tolerance
            || (_surface.TurnsInU && Math.Abs(_u[a] - _u[b]) > Math.PI / 2)
            || (_surface.TurnsInV && Math.Abs(_v[a] - _v[b]) > Math.PI / 2))
        {
            return across;
        }

        var (u, v) = _surface.Of(middle, halfU, halfV);
        return (_surface.At(u, v) - middle).Length;
    }

    /// <summary>
    /// Halves every side inside the face that stands too far from the surface, until none
    /// does. Sides on the boundary are left: their points are the neighbouring face's too.
    /// </summary>
    private List<(int A, int B, int C)> Refine(List<(int A, int B, int C)> triangles)
    {
        for (var pass = 0; pass < 24; pass++)
        {
            var uses = new Dictionary<(int, int), int>();

            foreach (var (a, b, c) in triangles)
            {
                Count(uses, a, b);
                Count(uses, b, c);
                Count(uses, c, a);
            }

            var middles = new Dictionary<(int, int), int>();

            foreach (var (side, used) in uses)
            {
                if (used == 2 && Sag(side.Item1, side.Item2) > _tolerance)
                {
                    var (a, b) = side;
                    var u = 0.5 * (_u[a] + _u[b]);
                    var v = 0.5 * (_v[a] + _v[b]);
                    middles[side] = Add(u, v, _surface.At(u, v));
                }
            }

            if (middles.Count == 0)
            {
                break;
            }

            var next = new List<(int, int, int)>(triangles.Count * 2);

            foreach (var (a, b, c) in triangles)
            {
                var ab = Middle(middles, a, b);
                var bc = Middle(middles, b, c);
                var ca = Middle(middles, c, a);
                var split = (ab >= 0 ? 1 : 0) + (bc >= 0 ? 1 : 0) + (ca >= 0 ? 1 : 0);

                if (split == 0)
                {
                    next.Add((a, b, c));
                }
                else if (split == 3)
                {
                    next.Add((a, ab, ca));
                    next.Add((ab, b, bc));
                    next.Add((ca, bc, c));
                    next.Add((ab, bc, ca));
                }
                else if (split == 1)
                {
                    // Turned so that the halved side is the first.
                    var (p, q, r, m) = ab >= 0 ? (a, b, c, ab) : bc >= 0 ? (b, c, a, bc) : (c, a, b, ca);
                    next.Add((p, m, r));
                    next.Add((m, q, r));
                }
                else
                {
                    // Turned so that the side left whole is the last.
                    var (p, q, r, m, n) = ca < 0 ? (a, b, c, ab, bc) : ab < 0 ? (b, c, a, bc, ca) : (c, a, b, ca, ab);
                    next.Add((m, q, n));
                    next.Add((p, m, n));
                    next.Add((p, n, r));
                }
            }

            if (next.Count > MostTriangles)
            {
                throw new FormatException(
                    $"a face on a {_surface.Kind} would be cut into more than 2,000,000 triangles at this chord tolerance; "
                    + "ask for a looser one, and check it is in the unit meant");
            }

            triangles = Flip(next, first: false);
        }

        return triangles;
    }

    /// <summary>
    /// Changes the side two triangles share for the other diagonal of the four-sided shape
    /// they make, wherever that leaves both better shaped (Lawson's flips, which end in the
    /// Delaunay triangulation). Sides on the boundary are never changed.
    /// </summary>
    /// <remarks>
    /// Cutting ears off a polygon gives long slivers, and halving a sliver's sides gives
    /// more slivers: without this a rod was thirty thousand triangles where a few hundred
    /// stand as near its surface. On a surface that is straight one way the shapes are
    /// judged with that way squeezed almost flat, so that triangles come out long along the
    /// straight and narrow across the curve.
    /// </remarks>
    private List<(int A, int B, int C)> Flip(List<(int A, int B, int C)> triangles, bool first)
    {
        var t = triangles.ToArray();
        var squeeze = _surface.StraightAlongV ? 1e-3 : 1.0;
        var across = new Dictionary<(int, int), int>(t.Length * 3);
        var touched = new bool[t.Length];

        double Turned(int a, int b, int c) =>
            ((_x[b] - _x[a]) * (_y[c] - _y[a]) * squeeze) - ((_y[b] - _y[a]) * squeeze * (_x[c] - _x[a]));

        bool Better(int a, int b, int c, int d)
        {
            // The two triangles the other diagonal makes must both be the right way up.
            var size = Math.Abs(Turned(a, b, c)) + Math.Abs(Turned(b, a, d));

            if (!(Turned(a, d, c) > 1e-13 * size) || !(Turned(d, b, c) > 1e-13 * size))
            {
                return false;
            }

            // And the fourth point must be inside the circle through the other three.
            var (ax, ay) = (_x[a] - _x[d], (_y[a] - _y[d]) * squeeze);
            var (bx, by) = (_x[b] - _x[d], (_y[b] - _y[d]) * squeeze);
            var (cx, cy) = (_x[c] - _x[d], (_y[c] - _y[d]) * squeeze);
            var (a2, b2, c2) = ((ax * ax) + (ay * ay), (bx * bx) + (by * by), (cx * cx) + (cy * cy));
            var inside = (ax * ((by * c2) - (b2 * cy))) - (ay * ((bx * c2) - (b2 * cx))) + (a2 * ((bx * cy) - (by * cx)));
            var scale = a2 + b2 + c2;
            return inside > 1e-13 * scale * scale;
        }

        for (var i = 0; i < t.Length; i++)
        {
            across[(t[i].A, t[i].B)] = i;
            across[(t[i].B, t[i].C)] = i;
            across[(t[i].C, t[i].A)] = i;
        }

        // Every triangle is looked at once, and again whenever one of its sides changes.
        var waiting = new Stack<int>(t.Length);

        for (var i = t.Length - 1; i >= 0; i--)
        {
            waiting.Push(i);
            touched[i] = true;
        }

        // Exact arithmetic ends by itself; rounding might not, so the work is bounded: by the
        // square of the count for the triangles ears were cut into, which may be as far from
        // well shaped as triangles can be, and by a multiple of it after that, when only the
        // triangles round each new point have changed.
        var allowed = first ? ((long)t.Length * t.Length) + 4096 : (64L * t.Length) + 4096;

        for (var budget = allowed; waiting.Count > 0 && budget > 0; budget--)
        {
            var i = waiting.Pop();
            touched[i] = false;

            for (var k = 0; k < 3; k++)
            {
                var (a, b, c) = k == 0 ? t[i] : k == 1 ? (t[i].B, t[i].C, t[i].A) : (t[i].C, t[i].A, t[i].B);

                if (!across.TryGetValue((b, a), out var j) || j == i)
                {
                    continue;
                }

                var d = t[j].A != a && t[j].A != b ? t[j].A : t[j].B != a && t[j].B != b ? t[j].B : t[j].C;

                if (d == c || !Better(a, b, c, d))
                {
                    continue;
                }

                t[i] = (a, d, c);
                t[j] = (d, b, c);
                across.Remove((a, b));
                across.Remove((b, a));
                across[(a, d)] = i;
                across[(d, c)] = i;
                across[(b, c)] = j;
                across[(c, d)] = j;

                if (!touched[j])
                {
                    waiting.Push(j);
                    touched[j] = true;
                }

                waiting.Push(i);
                touched[i] = true;
                break;
            }
        }

        return [.. t];
    }

    private static void Count(Dictionary<(int, int), int> uses, int a, int b)
    {
        var side = a < b ? (a, b) : (b, a);
        uses[side] = uses.GetValueOrDefault(side) + 1;
    }

    private static int Middle(Dictionary<(int, int), int> middles, int a, int b) =>
        middles.TryGetValue(a < b ? (a, b) : (b, a), out var id) ? id : -1;
}
