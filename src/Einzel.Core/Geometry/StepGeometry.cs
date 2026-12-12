namespace Einzel.Core.Geometry;

/// <summary>A placement: a point and three perpendicular unit directions.</summary>
internal readonly record struct StepFrame(Vec3 Origin, Vec3 X, Vec3 Y, Vec3 Z)
{
    /// <summary>Makes a frame from a point, an axis and a rough reference direction.</summary>
    /// <param name="origin">The point.</param>
    /// <param name="axis">The z direction, or null for the coordinate z.</param>
    /// <param name="reference">Roughly the x direction, or null for any direction square to the axis.</param>
    /// <returns>The frame, its directions exactly perpendicular.</returns>
    public static StepFrame From(Vec3 origin, Vec3? axis, Vec3? reference)
    {
        var z = (axis ?? Vec3.UnitZ).Normalized();
        var rough = reference ?? (Math.Abs(z.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY);
        var x = rough - (z * Vec3.Dot(rough, z));

        if (x.Length < 1e-12)
        {
            rough = Math.Abs(z.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY;
            x = rough - (z * Vec3.Dot(rough, z));
        }

        x = x.Normalized();
        return new StepFrame(origin, x, Vec3.Cross(z, x), z);
    }

    /// <summary>A point's coordinates in this frame.</summary>
    /// <param name="point">The point.</param>
    /// <returns>Its three coordinates along x, y and z from the origin.</returns>
    public (double X, double Y, double Z) Local(Vec3 point)
    {
        var d = point - Origin;
        return (Vec3.Dot(d, X), Vec3.Dot(d, Y), Vec3.Dot(d, Z));
    }

    /// <summary>The point with these coordinates in this frame.</summary>
    /// <param name="x">Along x.</param>
    /// <param name="y">Along y.</param>
    /// <param name="z">Along z.</param>
    /// <returns>The point.</returns>
    public Vec3 Global(double x, double y, double z) => Origin + (X * x) + (Y * y) + (Z * z);
}

/// <summary>A curve an edge of a STEP solid lies on.</summary>
internal abstract class StepCurve
{
    /// <summary>
    /// The points of the curve from one of an edge's ends to the other, close enough together
    /// that the straight pieces between them stay within the tolerance of the curve.
    /// </summary>
    /// <param name="from">Where the edge starts. Returned exactly, as the first point.</param>
    /// <param name="to">Where it ends. Returned exactly, as the last point.</param>
    /// <param name="alongCurve">Whether the edge runs the way the curve does.</param>
    /// <param name="tolerance">How far a straight piece may stand from the curve.</param>
    /// <returns>The points, ends included.</returns>
    public abstract List<Vec3> Between(Vec3 from, Vec3 to, bool alongCurve, double tolerance);

    /// <summary>The largest angle a straight piece of a circle may span.</summary>
    /// <param name="radius">The circle's radius.</param>
    /// <param name="tolerance">How far the piece may stand from the circle.</param>
    /// <returns>The angle, never more than a thirty-second of a turn.</returns>
    public static double Step(double radius, double tolerance)
    {
        var ratio = radius > 0.0 ? tolerance / radius : 1.0;
        var angle = ratio >= 1.0 ? Math.PI : 2.0 * Math.Acos(1.0 - ratio);
        return Math.Min(angle, Math.PI / 16.0);
    }
}

/// <summary>A straight line: the edge is its two ends.</summary>
internal sealed class StepLine : StepCurve
{
    /// <inheritdoc/>
    public override List<Vec3> Between(Vec3 from, Vec3 to, bool alongCurve, double tolerance) => [from, to];
}

/// <summary>A circle or an ellipse.</summary>
internal sealed class StepConic(StepFrame frame, double alongX, double alongY) : StepCurve
{
    /// <inheritdoc/>
    public override List<Vec3> Between(Vec3 from, Vec3 to, bool alongCurve, double tolerance)
    {
        var start = Angle(from);
        var end = Angle(to);
        const double Full = 2.0 * Math.PI;

        // An edge whose two ends are one point is the whole curve.
        var whole = from == to || (from - to).Length <= 1e-9 * Math.Max(alongX, alongY);

        if (whole)
        {
            end = alongCurve ? start + Full : start - Full;
        }
        else if (alongCurve)
        {
            while (end <= start)
            {
                end += Full;
            }
        }
        else
        {
            while (end >= start)
            {
                end -= Full;
            }
        }

        var pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(end - start) / Step(Math.Max(alongX, alongY), tolerance)));
        var points = new List<Vec3>(pieces + 1) { from };

        for (var i = 1; i < pieces; i++)
        {
            var t = start + ((end - start) * i / pieces);
            points.Add(frame.Global(alongX * Math.Cos(t), alongY * Math.Sin(t), 0.0));
        }

        points.Add(to);
        return points;
    }

    private double Angle(Vec3 point)
    {
        var (x, y, _) = frame.Local(point);
        return Math.Atan2(y / alongY, x / alongX);
    }
}

/// <summary>A B-spline curve, rational or not.</summary>
internal sealed class StepSpline : StepCurve
{
    private readonly int _degree;
    private readonly Vec3[] _points;
    private readonly double[]? _weights;
    private readonly double[] _knots;

    /// <summary>Makes a spline.</summary>
    /// <param name="degree">Its degree.</param>
    /// <param name="points">Its control points.</param>
    /// <param name="weights">A weight a control point, or null where they are all one.</param>
    /// <param name="knots">Its knots, each written as many times as it counts.</param>
    public StepSpline(int degree, Vec3[] points, double[]? weights, double[] knots)
    {
        if (degree < 1 || points.Length <= degree || knots.Length != points.Length + degree + 1
            || (weights is not null && weights.Length != points.Length))
        {
            throw new FormatException("a B-spline curve's degree, control points and knots do not fit together");
        }

        _degree = degree;
        _points = points;
        _weights = weights;
        _knots = knots;
    }

    private double First => _knots[_degree];

    private double Last => _knots[_points.Length];

    /// <summary>The point of the curve at a parameter.</summary>
    /// <param name="t">The parameter, held to the curve's range.</param>
    /// <returns>The point.</returns>
    public Vec3 At(double t)
    {
        t = Math.Clamp(t, First, Last);
        var span = _degree;

        while (span < _points.Length - 1 && t >= _knots[span + 1])
        {
            span++;
        }

        // De Boor's recurrence, in four numbers a point so that weights are carried with it.
        Span<double> d = stackalloc double[4 * (_degree + 1)];

        for (var j = 0; j <= _degree; j++)
        {
            var w = _weights?[span - _degree + j] ?? 1.0;
            var p = _points[span - _degree + j];
            d[4 * j] = p.X * w;
            d[(4 * j) + 1] = p.Y * w;
            d[(4 * j) + 2] = p.Z * w;
            d[(4 * j) + 3] = w;
        }

        for (var r = 1; r <= _degree; r++)
        {
            for (var j = _degree; j >= r; j--)
            {
                var low = _knots[span - _degree + j];
                var high = _knots[span + 1 + j - r];
                var a = high > low ? (t - low) / (high - low) : 0.0;

                for (var k = 0; k < 4; k++)
                {
                    d[(4 * j) + k] = ((1.0 - a) * d[(4 * (j - 1)) + k]) + (a * d[(4 * j) + k]);
                }
            }
        }

        var weight = d[(4 * _degree) + 3];
        return new Vec3(d[4 * _degree] / weight, d[(4 * _degree) + 1] / weight, d[(4 * _degree) + 2] / weight);
    }

    /// <inheritdoc/>
    public override List<Vec3> Between(Vec3 from, Vec3 to, bool alongCurve, double tolerance)
    {
        var size = (At(First) - At(0.5 * (First + Last))).Length + (At(Last) - At(0.5 * (First + Last))).Length;
        var near = Math.Max(1e-7 * size, 1e-12);
        double start;
        double end;

        if ((from - to).Length <= near && (At(First) - At(Last)).Length <= near)
        {
            // A closed curve used whole.
            (start, end) = alongCurve ? (First, Last) : (Last, First);
        }
        else
        {
            start = Nearest(from);
            end = Nearest(to);

            if (alongCurve != (end > start))
            {
                throw new FormatException(
                    "an edge runs along a B-spline curve from a later point of it to an earlier one, which this reader does not follow");
            }
        }

        // Each knot interval is halved before the pieces are judged, so that a curve whose
        // middle happens to lie on its chord is still looked at.
        var breaks = new List<double> { start };
        var low = Math.Min(start, end);
        var high = Math.Max(start, end);
        var inner = new List<double>();

        for (var i = _degree; i <= _points.Length; i++)
        {
            if (i > _degree && _knots[i] > _knots[i - 1])
            {
                inner.Add(0.5 * (_knots[i] + _knots[i - 1]));
            }

            inner.Add(_knots[i]);
        }

        inner.RemoveAll(k => k <= low || k >= high);
        inner.Sort();

        if (end < start)
        {
            inner.Reverse();
        }

        breaks.AddRange(inner);
        breaks.Add(end);

        var points = new List<Vec3> { from };

        for (var i = 1; i < breaks.Count; i++)
        {
            var a = i == 1 ? from : At(breaks[i - 1]);
            var b = i == breaks.Count - 1 ? to : At(breaks[i]);
            Refine(breaks[i - 1], a, breaks[i], b, tolerance, 0, points);
            points.Add(b);
        }

        return points;
    }

    private void Refine(double t0, Vec3 p0, double t1, Vec3 p1, double tolerance, int depth, List<Vec3> points)
    {
        var middle = 0.5 * (t0 + t1);
        var on = At(middle);

        if (depth >= 16 || ((on - ((p0 + p1) * 0.5)).Length <= tolerance
            && (At(0.5 * (t0 + middle)) - ((p0 * 0.75) + (p1 * 0.25))).Length <= tolerance))
        {
            return;
        }

        Refine(t0, p0, middle, on, tolerance, depth + 1, points);
        points.Add(on);
        Refine(middle, on, t1, p1, tolerance, depth + 1, points);
    }

    private double Nearest(Vec3 point)
    {
        var pieces = 64 * (_points.Length - _degree);
        var best = First;
        var least = double.PositiveInfinity;

        for (var i = 0; i <= pieces; i++)
        {
            var t = First + ((Last - First) * i / pieces);
            var d = (At(t) - point).LengthSquared;

            if (d < least)
            {
                least = d;
                best = t;
            }
        }

        var width = (Last - First) / pieces;
        var lo = Math.Max(First, best - width);
        var hi = Math.Min(Last, best + width);

        // The distance has one low place in this short stretch, found by narrowing on it.
        for (var i = 0; i < 80; i++)
        {
            var a = lo + ((hi - lo) / 3.0);
            var b = hi - ((hi - lo) / 3.0);

            if ((At(a) - point).LengthSquared < (At(b) - point).LengthSquared)
            {
                hi = b;
            }
            else
            {
                lo = a;
            }
        }

        return 0.5 * (lo + hi);
    }
}

/// <summary>A surface a face of a STEP solid lies on, as a map from two numbers to a point.</summary>
/// <remarks>
/// Each is written so that the direction of growing u crossed with that of growing v is the
/// surface's own outward side as the standard gives it, which is what a face's "same sense"
/// is said against.
/// </remarks>
internal abstract class StepSurface
{
    /// <summary>What the surface is called in a message.</summary>
    public abstract string Kind { get; }

    /// <summary>Whether the surface is flat, so that a triangle between three of its points lies in it.</summary>
    public virtual bool Flat => false;

    /// <summary>Whether u comes back to where it started after a whole turn.</summary>
    public virtual bool TurnsInU => false;

    /// <summary>Whether v does.</summary>
    public virtual bool TurnsInV => false;

    /// <summary>A length that one unit of u is worth, for comparing it with v.</summary>
    public virtual double LengthOfU => 1.0;

    /// <summary>A length that one unit of v is worth.</summary>
    public virtual double LengthOfV => 1.0;

    /// <summary>
    /// Whether the surface is straight along v, as a cylinder and a cone are: a triangle may
    /// then be as long that way as the face is, and only its width across matters.
    /// </summary>
    public virtual bool StraightAlongV => false;

    /// <summary>The point at two parameters.</summary>
    /// <param name="u">The first.</param>
    /// <param name="v">The second.</param>
    /// <returns>The point.</returns>
    public abstract Vec3 At(double u, double v);

    /// <summary>The parameters of a point on the surface.</summary>
    /// <param name="point">The point.</param>
    /// <param name="nearU">A value u is to be taken near, where it could be any of several a turn apart, or has none.</param>
    /// <param name="nearV">The same for v.</param>
    /// <returns>The parameters.</returns>
    public abstract (double U, double V) Of(Vec3 point, double nearU, double nearV);

    /// <summary>Whether u means nothing at this point: on the axis of a cone or a sphere.</summary>
    /// <param name="point">The point.</param>
    /// <returns>True where u could be anything.</returns>
    public virtual bool OnAxis(Vec3 point) => false;

    /// <summary>
    /// The value of v at which the surface closes to a point, going from a given v in the
    /// direction of growing (or falling) v: a sphere's poles and a cone's tip. Null where it
    /// does not.
    /// </summary>
    /// <param name="upward">Whether v is growing.</param>
    /// <param name="from">The value of v to go from.</param>
    /// <returns>The value of v there, or null.</returns>
    public virtual double? ClosesAt(bool upward, double from) => null;

    /// <summary>
    /// Whether a face on this surface with one boundary that does not go round it is the
    /// part inside that boundary whichever way the boundary is written. True of a cylinder
    /// and a cone, which have no other side to be on; not of a sphere or a torus.
    /// </summary>
    public virtual bool OneSided => false;

    /// <summary>An angle moved by whole turns to be as near another as it can.</summary>
    /// <param name="angle">The angle.</param>
    /// <param name="near">What it is to be near.</param>
    /// <returns>The moved angle.</returns>
    protected static double Near(double angle, double near) =>
        angle + (2.0 * Math.PI * Math.Round((near - angle) / (2.0 * Math.PI)));
}

/// <summary>A plane.</summary>
internal sealed class StepPlane(StepFrame frame) : StepSurface
{
    /// <inheritdoc/>
    public override string Kind => "plane";

    /// <inheritdoc/>
    public override bool Flat => true;

    /// <inheritdoc/>
    public override Vec3 At(double u, double v) => frame.Global(u, v, 0.0);

    /// <inheritdoc/>
    public override (double U, double V) Of(Vec3 point, double nearU, double nearV)
    {
        var (x, y, _) = frame.Local(point);
        return (x, y);
    }
}

/// <summary>A cylinder (no slope) or a cone.</summary>
internal sealed class StepCone(StepFrame frame, double radius, double slope) : StepSurface
{
    /// <inheritdoc/>
    public override string Kind => slope == 0.0 ? "cylinder" : "cone";

    /// <inheritdoc/>
    public override bool TurnsInU => true;

    /// <inheritdoc/>
    public override double LengthOfU => Math.Max(radius, 1e-30);

    /// <inheritdoc/>
    public override Vec3 At(double u, double v)
    {
        var r = radius + (v * slope);
        return frame.Global(r * Math.Cos(u), r * Math.Sin(u), v);
    }

    /// <inheritdoc/>
    public override (double U, double V) Of(Vec3 point, double nearU, double nearV)
    {
        var (x, y, z) = frame.Local(point);
        return OnAxis(point) ? (nearU, z) : (Near(Math.Atan2(y, x), nearU), z);
    }

    /// <inheritdoc/>
    public override bool OnAxis(Vec3 point)
    {
        var (x, y, z) = frame.Local(point);
        return Math.Sqrt((x * x) + (y * y)) <= 1e-9 * (Math.Abs(radius) + Math.Abs(z * slope) + 1e-300);
    }

    /// <inheritdoc/>
    public override double? ClosesAt(bool upward, double from)
    {
        if (slope == 0.0)
        {
            return null;
        }

        var tip = -radius / slope;
        return (upward ? tip > from : tip < from) ? tip : null;
    }

    /// <inheritdoc/>
    public override bool OneSided => true;

    /// <inheritdoc/>
    public override bool StraightAlongV => true;
}

/// <summary>A sphere.</summary>
internal sealed class StepSphere(StepFrame frame, double radius) : StepSurface
{
    /// <inheritdoc/>
    public override string Kind => "sphere";

    /// <inheritdoc/>
    public override bool TurnsInU => true;

    /// <inheritdoc/>
    public override double LengthOfU => radius;

    /// <inheritdoc/>
    public override double LengthOfV => radius;

    /// <inheritdoc/>
    public override Vec3 At(double u, double v) =>
        frame.Global(radius * Math.Cos(v) * Math.Cos(u), radius * Math.Cos(v) * Math.Sin(u), radius * Math.Sin(v));

    /// <inheritdoc/>
    public override (double U, double V) Of(Vec3 point, double nearU, double nearV)
    {
        var (x, y, z) = frame.Local(point);

        // By the angle and not by the height alone, so that a point off the sphere is given
        // the numbers of the point of the sphere under it.
        var v = Math.Atan2(z, Math.Sqrt((x * x) + (y * y)));
        return OnAxis(point) ? (nearU, v) : (Near(Math.Atan2(y, x), nearU), v);
    }

    /// <inheritdoc/>
    public override bool OnAxis(Vec3 point)
    {
        var (x, y, _) = frame.Local(point);
        return Math.Sqrt((x * x) + (y * y)) <= 1e-9 * radius;
    }

    /// <inheritdoc/>
    public override double? ClosesAt(bool upward, double from) => upward ? Math.PI / 2.0 : -Math.PI / 2.0;
}

/// <summary>A torus.</summary>
internal sealed class StepTorus(StepFrame frame, double major, double minor) : StepSurface
{
    /// <inheritdoc/>
    public override string Kind => "torus";

    /// <inheritdoc/>
    public override bool TurnsInU => true;

    /// <inheritdoc/>
    public override bool TurnsInV => true;

    /// <inheritdoc/>
    public override double LengthOfU => major + minor;

    /// <inheritdoc/>
    public override double LengthOfV => minor;

    /// <inheritdoc/>
    public override Vec3 At(double u, double v)
    {
        var r = major + (minor * Math.Cos(v));
        return frame.Global(r * Math.Cos(u), r * Math.Sin(u), minor * Math.Sin(v));
    }

    /// <inheritdoc/>
    public override (double U, double V) Of(Vec3 point, double nearU, double nearV)
    {
        var (x, y, z) = frame.Local(point);
        var r = Math.Sqrt((x * x) + (y * y));
        return (Near(Math.Atan2(y, x), nearU), Near(Math.Atan2(z, r - major), nearV));
    }
}

/// <summary>A surface with its two parameters changed over, so that the one that turns is first.</summary>
internal sealed class StepTurned(StepSurface inner) : StepSurface
{
    /// <inheritdoc/>
    public override string Kind => inner.Kind;

    /// <inheritdoc/>
    public override bool TurnsInU => inner.TurnsInV;

    /// <inheritdoc/>
    public override bool TurnsInV => inner.TurnsInU;

    /// <inheritdoc/>
    public override double LengthOfU => inner.LengthOfV;

    /// <inheritdoc/>
    public override double LengthOfV => inner.LengthOfU;

    /// <inheritdoc/>
    public override Vec3 At(double u, double v) => inner.At(v, u);

    /// <inheritdoc/>
    public override (double U, double V) Of(Vec3 point, double nearU, double nearV)
    {
        var (u, v) = inner.Of(point, nearV, nearU);
        return (v, u);
    }
}

/// <summary>A B-spline surface, rational or not: the free-form face of a CAD solid.</summary>
/// <remarks>
/// <para>
/// A point's two numbers are found by search: the nearest of a net of points kept over the
/// surface, and the place a previous answer suggests, are each walked downhill to the
/// nearest point of the surface, and the better is taken. So the surface must not come back
/// on itself; a face right round a closed one is bounded by a seam, which makes it a patch
/// with two edges in one place, and that is read.
/// </para>
/// </remarks>
internal sealed class StepSplineSurface : StepSurface
{
    private readonly int _degreeU;
    private readonly int _degreeV;
    private readonly int _countU;
    private readonly int _countV;
    private readonly Vec3[] _points;
    private readonly double[]? _weights;
    private readonly double[] _knotsU;
    private readonly double[] _knotsV;
    private readonly double[] _netU;
    private readonly double[] _netV;
    private readonly Vec3[] _net;
    private readonly double _lengthOfU;
    private readonly double _lengthOfV;

    /// <summary>Makes a surface.</summary>
    /// <param name="degreeU">Its degree along u.</param>
    /// <param name="degreeV">Its degree along v.</param>
    /// <param name="countU">How many control points it has along u.</param>
    /// <param name="points">Its control points, those along v for the first along u, then for the second.</param>
    /// <param name="weights">A weight a control point, or null where they are all one.</param>
    /// <param name="knotsU">Its knots along u, each written as many times as it counts.</param>
    /// <param name="knotsV">Its knots along v.</param>
    public StepSplineSurface(
        int degreeU,
        int degreeV,
        int countU,
        Vec3[] points,
        double[]? weights,
        double[] knotsU,
        double[] knotsV)
    {
        var countV = countU > 0 ? points.Length / countU : 0;

        if (degreeU < 1 || degreeV < 1 || degreeU > 12 || degreeV > 12 || countU <= degreeU || countV <= degreeV
            || countU * countV != points.Length
            || knotsU.Length != countU + degreeU + 1 || knotsV.Length != countV + degreeV + 1
            || (weights is not null && weights.Length != points.Length))
        {
            throw new FormatException("a B-spline surface's degrees, control points and knots do not fit together");
        }

        (_degreeU, _degreeV, _countU, _countV) = (degreeU, degreeV, countU, countV);
        (_points, _weights, _knotsU, _knotsV) = (points, weights, knotsU, knotsV);

        _netU = Net(knotsU, degreeU, countU);
        _netV = Net(knotsV, degreeV, countV);
        _net = new Vec3[_netU.Length * _netV.Length];

        for (var i = 0; i < _netU.Length; i++)
        {
            for (var j = 0; j < _netV.Length; j++)
            {
                _net[(i * _netV.Length) + j] = At(_netU[i], _netV[j]);
            }
        }

        // What one unit of each number is worth, from the net's own lengths each way.
        double along = 0.0, across = 0.0;

        for (var i = 0; i < _netU.Length; i++)
        {
            for (var j = 0; j < _netV.Length; j++)
            {
                if (i > 0)
                {
                    along += (_net[(i * _netV.Length) + j] - _net[((i - 1) * _netV.Length) + j]).Length;
                }

                if (j > 0)
                {
                    across += (_net[(i * _netV.Length) + j] - _net[(i * _netV.Length) + j - 1]).Length;
                }
            }
        }

        _lengthOfU = Math.Max(along / _netV.Length / (_netU[^1] - _netU[0]), 1e-300);
        _lengthOfV = Math.Max(across / _netU.Length / (_netV[^1] - _netV[0]), 1e-300);
    }

    /// <inheritdoc/>
    public override string Kind => "B-spline surface";

    /// <inheritdoc/>
    public override double LengthOfU => _lengthOfU;

    /// <inheritdoc/>
    public override double LengthOfV => _lengthOfV;

    /// <inheritdoc/>
    public override bool StraightAlongV => _degreeV == 1 && _countV == 2;

    /// <summary>Whether the surface is straight along u: two control points and the first degree that way.</summary>
    public bool StraightAlongU => _degreeU == 1 && _countU == 2;

    /// <summary>The same surface with its two numbers changed over.</summary>
    /// <returns>The surface, u for v.</returns>
    public StepSplineSurface Transposed()
    {
        var points = new Vec3[_points.Length];
        var weights = _weights is null ? null : new double[_points.Length];

        for (var i = 0; i < _countU; i++)
        {
            for (var j = 0; j < _countV; j++)
            {
                points[(j * _countU) + i] = _points[(i * _countV) + j];

                if (weights is not null)
                {
                    weights[(j * _countU) + i] = _weights![(i * _countV) + j];
                }
            }
        }

        return new StepSplineSurface(_degreeV, _degreeU, _countV, points, weights, _knotsV, _knotsU);
    }

    /// <summary>The numbers a net of points is kept at: four to each stretch between knots.</summary>
    private static double[] Net(double[] knots, int degree, int count)
    {
        var at = new List<double>();

        for (var i = degree; i < count; i++)
        {
            if (knots[i + 1] <= knots[i])
            {
                continue;
            }

            for (var k = 0; k < 4; k++)
            {
                at.Add(knots[i] + ((knots[i + 1] - knots[i]) * k / 4.0));
            }
        }

        at.Add(knots[count]);

        return at.Count >= 2 ? [.. at] : throw new FormatException("a B-spline surface has no extent along one of its two numbers");
    }

    /// <summary>The stretch between knots a number lies in, and the weights of the control points that act there.</summary>
    private static int Basis(double[] knots, int degree, int count, double t, Span<double> basis)
    {
        var span = degree;

        while (span < count - 1 && t >= knots[span + 1])
        {
            span++;
        }

        // The NURBS Book's algorithm A2.2: each degree's weights from the one below.
        Span<double> left = stackalloc double[degree + 1];
        Span<double> right = stackalloc double[degree + 1];
        basis[0] = 1.0;

        for (var j = 1; j <= degree; j++)
        {
            left[j] = t - knots[span + 1 - j];
            right[j] = knots[span + j] - t;
            var saved = 0.0;

            for (var r = 0; r < j; r++)
            {
                var denominator = right[r + 1] + left[j - r];
                var term = denominator != 0.0 ? basis[r] / denominator : 0.0;
                basis[r] = saved + (right[r + 1] * term);
                saved = left[j - r] * term;
            }

            basis[j] = saved;
        }

        return span;
    }

    /// <inheritdoc/>
    public override Vec3 At(double u, double v)
    {
        u = Math.Clamp(u, _knotsU[_degreeU], _knotsU[_countU]);
        v = Math.Clamp(v, _knotsV[_degreeV], _knotsV[_countV]);

        Span<double> alongU = stackalloc double[_degreeU + 1];
        Span<double> alongV = stackalloc double[_degreeV + 1];
        var spanU = Basis(_knotsU, _degreeU, _countU, u, alongU);
        var spanV = Basis(_knotsV, _degreeV, _countV, v, alongV);
        double x = 0.0, y = 0.0, z = 0.0, w = 0.0;

        for (var i = 0; i <= _degreeU; i++)
        {
            for (var j = 0; j <= _degreeV; j++)
            {
                var index = ((spanU - _degreeU + i) * _countV) + spanV - _degreeV + j;
                var weight = alongU[i] * alongV[j] * (_weights?[index] ?? 1.0);
                x += weight * _points[index].X;
                y += weight * _points[index].Y;
                z += weight * _points[index].Z;
                w += weight;
            }
        }

        return new Vec3(x / w, y / w, z / w);
    }

    /// <inheritdoc/>
    public override (double U, double V) Of(Vec3 point, double nearU, double nearV)
    {
        var best = 0;
        var least = double.PositiveInfinity;

        for (var k = 0; k < _net.Length; k++)
        {
            var d = (_net[k] - point).LengthSquared;

            if (d < least)
            {
                least = d;
                best = k;
            }
        }

        var (u, v, off) = Down(point, _netU[best / _netV.Length], _netV[best % _netV.Length]);
        var (hintU, hintV, hintOff) = Down(point, nearU, nearV);

        // The place a previous answer led to is kept where it is as good, so that along a
        // seam, where two edges of the surface are one line, a boundary stays on its side.
        var size = (_lengthOfU * (_netU[^1] - _netU[0])) + (_lengthOfV * (_netV[^1] - _netV[0]));
        return hintOff <= off + (1e-9 * size) ? (hintU, hintV) : (u, v);
    }

    /// <summary>Walks from a place on the surface to the nearest place to a point, by Gauss and Newton's steps.</summary>
    private (double U, double V, double Off) Down(Vec3 point, double u, double v)
    {
        var (lowU, highU) = (_netU[0], _netU[^1]);
        var (lowV, highV) = (_netV[0], _netV[^1]);
        u = Math.Clamp(u, lowU, highU);
        v = Math.Clamp(v, lowV, highV);
        var (stepU, stepV) = (1e-6 * (highU - lowU), 1e-6 * (highV - lowV));
        var here = At(u, v);
        var off = (here - point).Length;

        for (var pass = 0; pass < 40; pass++)
        {
            // The surface's slopes each way, by differences taken inward at an edge.
            var du = (At(Math.Min(u + stepU, highU), v) - At(Math.Max(u - stepU, lowU), v))
                / (Math.Min(u + stepU, highU) - Math.Max(u - stepU, lowU));
            var dv = (At(u, Math.Min(v + stepV, highV)) - At(u, Math.Max(v - stepV, lowV)))
                / (Math.Min(v + stepV, highV) - Math.Max(v - stepV, lowV));
            var miss = point - here;
            var (a, b, c) = (Vec3.Dot(du, du), Vec3.Dot(du, dv), Vec3.Dot(dv, dv));
            var (p, q) = (Vec3.Dot(du, miss), Vec3.Dot(dv, miss));
            var determinant = (a * c) - (b * b);

            if (!(determinant > 1e-30 * (1.0 + (a * c))))
            {
                break;
            }

            var moveU = ((c * p) - (b * q)) / determinant;
            var moveV = ((a * q) - (b * p)) / determinant;
            var moved = false;

            // A step that does not come nearer is halved until it does.
            for (var cut = 0; cut < 12; cut++)
            {
                var (tryU, tryV) = (Math.Clamp(u + moveU, lowU, highU), Math.Clamp(v + moveV, lowV, highV));
                var there = At(tryU, tryV);
                var tryOff = (there - point).Length;

                if (tryOff < off)
                {
                    (u, v, here, off, moved) = (tryU, tryV, there, tryOff, true);
                    break;
                }

                (moveU, moveV) = (0.5 * moveU, 0.5 * moveV);
            }

            if (!moved || (Math.Abs(moveU) <= 1e-14 * (highU - lowU) && Math.Abs(moveV) <= 1e-14 * (highV - lowV)))
            {
                break;
            }
        }

        return (u, v, off);
    }
}
