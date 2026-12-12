using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Magnetic;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// The interpolant an imported magnetic field is read through, against fields SAMPLED from
/// closed forms: what it reproduces exactly, what it gets wrong by a closed form, and the
/// order its error falls at.
/// </summary>
/// <remarks>
/// Every expectation is the formula the samples were taken from, evaluated at points between
/// the nodes. Nothing is compared with a solved field, which would carry an error of its own
/// larger than the one being measured.
/// </remarks>
public sealed class SampledMagneticFieldTests(ITestOutputHelper output)
{
    private static ImportedFluxDensity Sample(
        int count, double origin, double spacing, Func<double, double, double, Vec3> exact)
    {
        var nodes = count * count * count;
        var bx = new double[nodes];
        var by = new double[nodes];
        var bz = new double[nodes];

        for (var k = 0; k < count; k++)
        {
            for (var j = 0; j < count; j++)
            {
                for (var i = 0; i < count; i++)
                {
                    var b = exact(origin + (i * spacing), origin + (j * spacing), origin + (k * spacing));
                    var n = i + (count * (j + (count * k)));
                    (bx[n], by[n], bz[n]) = (b.X, b.Y, b.Z);
                }
            }
        }

        return new ImportedFluxDensity(
            "sampled", "none", "B", count, count, count,
            new Vec3(origin, origin, origin), new Vec3(spacing, spacing, spacing), bx, by, bz);
    }

    private static IEnumerable<Vec3> Points(double low, double high, int count, int seed)
    {
        var random = new Random(seed);

        for (var n = 0; n < count; n++)
        {
            yield return new Vec3(
                low + ((high - low) * random.NextDouble()),
                low + ((high - low) * random.NextDouble()),
                low + ((high - low) * random.NextDouble()));
        }
    }

    private static double Worst(IMagneticField field, Func<double, double, double, Vec3> exact, IEnumerable<Vec3> points)
    {
        var worst = 0.0;

        foreach (var point in points)
        {
            worst = Math.Max(worst, (field.MagneticFieldAt(in point) - exact(point.X, point.Y, point.Z)).Length);
        }

        return worst;
    }

    /// <summary>Samples of a uniform field are that field everywhere, to the bit.</summary>
    [Fact]
    public void AUniformFieldIsReproducedExactly()
    {
        var b = new Vec3(0.25, -0.5, 0.125);
        var field = new SampledMagneticField(Sample(5, -0.2, 0.1, (_, _, _) => b));

        foreach (var point in Points(-0.2, 0.2, 500, 3))
        {
            Assert.Equal(b, field.MagneticFieldAt(in point));
        }
    }

    /// <summary>
    /// A field linear in position is reproduced to rounding everywhere in the map, the
    /// outermost cells included, where the stencil's missing node is continued in a line.
    /// </summary>
    [Fact]
    public void ALinearFieldIsReproducedInEveryCell()
    {
        static Vec3 Exact(double x, double y, double z) =>
            new(1.0 + (2.0 * x) - y + (3.0 * z), 0.5 - x + (4.0 * y), -2.0 + z - (0.25 * x));

        var field = new SampledMagneticField(Sample(6, -0.3, 0.12, Exact));

        // The whole box, so most points are in a cell on a face, an edge or a corner.
        var worst = Worst(field, Exact, Points(-0.3, 0.3, 2000, 5));

        output.WriteLine($"linear field, whole box: worst error {worst:E2} T of about 3 T");
        Assert.True(worst < 1e-13, $"worst {worst:E2}");
    }

    /// <summary>
    /// A field at most quadratic along each axis is reproduced to rounding wherever the
    /// stencil is whole: Catmull-Rom's tangents are centered differences, which are exact for
    /// a quadratic.
    /// </summary>
    [Fact]
    public void AFieldQuadraticAlongEachAxisIsReproducedAwayFromTheMapsEdge()
    {
        static Vec3 Exact(double x, double y, double z) => new(
            1.0 + (x * x) - (0.5 * y * y) + (x * y * z) + (3.0 * x * x * y * y * z * z),
            (2.0 * x * y) - (z * z) + (x * x * z),
            (y * y * z * z) - (4.0 * x) + (x * x * y));

        // Nodes at -0.5 ... 0.5 in steps of 0.1; the cells with a whole stencil span -0.4 ... 0.4.
        var field = new SampledMagneticField(Sample(11, -0.5, 0.1, Exact));
        var inside = Worst(field, Exact, Points(-0.4, 0.4, 2000, 7));

        output.WriteLine($"quadratic along each axis, cells with a whole stencil: worst error {inside:E2} T");
        Assert.True(inside < 1e-14, $"worst {inside:E2}");

        // The control: in the outermost cells the continued node is a line through the last
        // two, and a quadratic is not a line, so the same field is NOT reproduced there.
        var edge = Worst(field, Exact, Points(0.41, 0.49, 500, 9));

        output.WriteLine($"the same in the outermost cells: worst error {edge:E2} T");
        Assert.True(edge > 1e-6, $"an edge cell reproduced a quadratic: {edge:E2}");
    }

    /// <summary>
    /// A cubic is not reproduced, and the error is a closed form: <c>c h^3 t (1 - t) (1 - 2t)</c>
    /// at a fraction <c>t</c> of the way across a cell of size <c>h</c>.
    /// </summary>
    /// <remarks>
    /// A cubic Hermite segment with exact end slopes is the cubic. Catmull-Rom's slope at a
    /// node is the centered difference, which for <c>c x^3</c> is <c>c (3 x^2 + h^2)</c>: too
    /// steep by <c>c h^2</c> at both ends. The two Hermite slope functions add up to
    /// <c>t (1 - t) (1 - 2t)</c>, times the cell size. So the claim "a cubic is interpolated
    /// exactly" is false for this interpolant, and by exactly this much.
    /// </remarks>
    [Fact]
    public void ACubicIsOffByItsClosedFormError()
    {
        const double C = 7.0;
        const double H = 0.1;

        static Vec3 Exact(double x, double y, double z) => new(C * x * x * x, C * y * y * y, C * z * z * z);

        var field = new SampledMagneticField(Sample(11, -0.5, H, Exact));
        var worstAgainstFormula = 0.0;
        var largest = 0.0;

        foreach (var point in Points(-0.4, 0.4, 2000, 11))
        {
            var b = field.MagneticFieldAt(in point);

            foreach (var (coordinate, value) in new[] { (point.X, b.X), (point.Y, b.Y), (point.Z, b.Z) })
            {
                var cells = (coordinate + 0.5) / H;
                var t = cells - Math.Floor(cells);
                var predicted = C * H * H * H * t * (1.0 - t) * (1.0 - (2.0 * t));
                var measured = value - (C * coordinate * coordinate * coordinate);

                largest = Math.Max(largest, Math.Abs(measured));
                worstAgainstFormula = Math.Max(worstAgainstFormula, Math.Abs(measured - predicted));
            }
        }

        // The largest the closed form reaches is c h^3 sqrt(3) / 18, at t = (3 - sqrt(3)) / 6.
        var peak = C * H * H * H * Math.Sqrt(3.0) / 18.0;

        output.WriteLine(
            $"cubic: largest error {largest:E4} T against a closed-form peak of {peak:E4}; "
            + $"error less its closed form, worst {worstAgainstFormula:E2} T");

        Assert.True(worstAgainstFormula < 1e-14, $"worst {worstAgainstFormula:E2}");
        Assert.InRange(largest, 0.9 * peak, peak * (1.0 + 1e-9));
    }

    /// <summary>
    /// For a smooth field that is no polynomial the error falls as the cube of the spacing
    /// where the stencil is whole.
    /// </summary>
    [Fact]
    public void ASmoothFieldConvergesAtThirdOrderAwayFromTheMapsEdge()
    {
        static Vec3 Exact(double x, double y, double z) => new(
            Math.Sin(3.0 * x) * Math.Cos(2.0 * y) * Math.Exp(z),
            Math.Cos(4.0 * x) * Math.Exp(-y) * Math.Sin(2.5 * z),
            Math.Exp(0.5 * x) * Math.Sin(3.5 * y) * Math.Cos(3.0 * z));

        var points = Points(0.3, 0.7, 4000, 13).ToList();
        var errors = new List<double>();

        foreach (var intervals in new[] { 8, 16, 32, 64 })
        {
            var field = new SampledMagneticField(Sample(intervals + 1, 0.0, 1.0 / intervals, Exact));
            errors.Add(Worst(field, Exact, points));
        }

        var orders = Enumerable.Range(1, errors.Count - 1).Select(n => Math.Log2(errors[n - 1] / errors[n])).ToList();

        output.WriteLine(
            "interior, 8 / 16 / 32 / 64 intervals: worst error "
            + string.Join(" / ", errors.Select(e => e.ToString("E3", System.Globalization.CultureInfo.InvariantCulture)))
            + " T; observed order "
            + string.Join(" / ", orders.Select(o => o.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))));

        Assert.All(orders, order => Assert.InRange(order, 2.8, 3.2));
        Assert.True(errors[^1] < 2e-5, $"finest {errors[^1]:E2}");
    }

    /// <summary>
    /// In the outermost cells the continued node costs an order: the error there falls as the
    /// square of the spacing. Stated and measured, since an ion entering a map crosses them.
    /// </summary>
    [Fact]
    public void InTheOutermostCellsTheOrderIsSecond()
    {
        static Vec3 Exact(double x, double y, double z) => new(
            Math.Sin(3.0 * x) * Math.Cos(2.0 * y) * Math.Exp(z),
            Math.Cos(4.0 * x) * Math.Exp(-y) * Math.Sin(2.5 * z),
            Math.Exp(0.5 * x) * Math.Sin(3.5 * y) * Math.Cos(3.0 * z));

        var errors = new List<double>();

        foreach (var intervals in new[] { 8, 16, 32, 64 })
        {
            var h = 1.0 / intervals;
            var field = new SampledMagneticField(Sample(intervals + 1, 0.0, h, Exact));

            // Always inside the first cell along x, whatever the mesh.
            var points = Points(0.3, 0.7, 2000, 17).Select(p => new Vec3(h * (0.1 + (0.8 * (p.X - 0.3) / 0.4)), p.Y, p.Z));
            errors.Add(Worst(field, Exact, points));
        }

        var orders = Enumerable.Range(1, errors.Count - 1).Select(n => Math.Log2(errors[n - 1] / errors[n])).ToList();

        output.WriteLine(
            "first cell along x, 8 / 16 / 32 / 64 intervals: worst error "
            + string.Join(" / ", errors.Select(e => e.ToString("E3", System.Globalization.CultureInfo.InvariantCulture)))
            + " T; observed order "
            + string.Join(" / ", orders.Select(o => o.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))));

        Assert.All(orders, order => Assert.InRange(order, 1.8, 2.2));
    }

    /// <summary>The interpolated field and its slope are continuous across a cell face (ACC-3).</summary>
    [Fact]
    public void TheFieldAndItsSlopeAreContinuousAcrossACellFace()
    {
        static Vec3 Exact(double x, double y, double z) => new(
            Math.Sin(9.0 * x) * Math.Cos(7.0 * y), Math.Exp(3.0 * z) * x, Math.Cos(8.0 * z + y));

        var field = new SampledMagneticField(Sample(9, 0.0, 0.125, Exact));
        const double Step = 1e-7;
        var worstJump = 0.0;
        var worstKink = 0.0;

        foreach (var point in Points(0.2, 0.8, 300, 19))
        {
            // The face x = 0.5 between two cells.
            var on = new Vec3(0.5, point.Y, point.Z);
            var before = field.MagneticFieldAt(new Vec3(0.5 - Step, point.Y, point.Z));
            var further = field.MagneticFieldAt(new Vec3(0.5 - (2.0 * Step), point.Y, point.Z));
            var after = field.MagneticFieldAt(new Vec3(0.5 + Step, point.Y, point.Z));
            var beyond = field.MagneticFieldAt(new Vec3(0.5 + (2.0 * Step), point.Y, point.Z));
            var at = field.MagneticFieldAt(in on);

            worstJump = Math.Max(worstJump, Math.Max((at - before).Length, (after - at).Length));

            // One-sided slopes either side of the face. A trilinear interpolant's differ by
            // the change of slope between two cells, of order one here.
            var left = (before - further) * (1.0 / Step);
            var right = (beyond - after) * (1.0 / Step);
            worstKink = Math.Max(worstKink, (right - left).Length);
        }

        output.WriteLine($"across a cell face: field steps by at most {worstJump:E2} T over 1e-7 m, slope by {worstKink:E2} T/m");

        Assert.True(worstJump < 1e-5, $"jump {worstJump:E2}");
        Assert.True(worstKink < 1e-3, $"kink {worstKink:E2}");
    }

    /// <summary>
    /// The bounded field is the map inside its box and nothing outside, the box is the one
    /// declared jump, and an offset moves both.
    /// </summary>
    [Fact]
    public void OutsideTheBoxThereIsNoFieldAndTheBoxIsTheOneDeclaredJump()
    {
        var b = new Vec3(0.0, 0.0, 0.5);
        var samples = Sample(3, 0.0, 0.1, (_, _, _) => b);
        var offset = new Vec3(1.0, -2.0, 0.5);
        IMagneticField field = SampledMagneticField.Bounded(samples, offset);

        Assert.Equal(b, field.MagneticFieldAt(new Vec3(1.1, -1.9, 0.6)));
        Assert.Equal(b, field.MagneticFieldAt(new Vec3(1.0, -2.0, 0.5)));
        Assert.Equal(Vec3.Zero, field.MagneticFieldAt(new Vec3(0.1, 0.1, 0.1)));
        Assert.Equal(Vec3.Zero, field.MagneticFieldAt(new Vec3(1.2000001, -1.9, 0.6)));

        Assert.Equal(1, field.MagneticDiscontinuityMembers);
        Assert.Equal(-0.05, field.MagneticMemberDistanceToDiscontinuity(0, new Vec3(1.05, -1.9, 0.6)), 1e-15);
        Assert.Equal(0.3, field.MagneticMemberDistanceToDiscontinuity(0, new Vec3(1.5, -1.9, 0.6)), 1e-15);

        // Straight along +x from 0.4 m before the box: 0.4 m of flight no magnet acts on.
        Assert.Equal(0.4, field.MagnetFreeRunLength(new Vec3(0.6, -1.9, 0.6), new Vec3(1.0, 0.0, 0.0)), 1e-15);
        Assert.Equal(0.0, field.MagnetFreeRunLength(new Vec3(1.1, -1.9, 0.6), new Vec3(1.0, 0.0, 0.0)));
    }

    /// <summary>
    /// With an offset the map is read at the point less the offset: a field that varies is
    /// what shows it, since samples of a uniform one read the same wherever they are asked.
    /// </summary>
    [Fact]
    public void AnOffsetMovesTheFieldAndNotOnlyItsBox()
    {
        static Vec3 Exact(double x, double y, double z) => new(x, 2.0 * y, 3.0 * z);

        var offset = new Vec3(0.5, -0.25, 2.0);
        IMagneticField field = SampledMagneticField.Bounded(Sample(4, 0.0, 0.1, Exact), offset);

        foreach (var local in Points(0.01, 0.29, 200, 23))
        {
            var world = local + offset;
            Assert.True((field.MagneticFieldAt(in world) - Exact(local.X, local.Y, local.Z)).Length < 1e-15);
        }
    }

    /// <summary>A map of zeros acts nowhere: no jump, and it bounds no drift.</summary>
    [Fact]
    public void AMapOfZerosIsAsAbsentAsNoMagnet()
    {
        IMagneticField field = SampledMagneticField.Bounded(Sample(3, 0.0, 0.1, (_, _, _) => Vec3.Zero), Vec3.Zero);

        Assert.Equal(0.0, field.MaximumFluxDensity);
        Assert.Equal(double.PositiveInfinity, field.MagneticMemberDistanceToDiscontinuity(0, new Vec3(0.05, 0.05, 0.05)));
        Assert.Equal(double.PositiveInfinity, field.MagnetFreeRunLength(new Vec3(-1.0, 0.05, 0.05), new Vec3(1.0, 0.0, 0.0)));
    }

    /// <summary>What the samples say of themselves: their peak, and the largest on the box's faces.</summary>
    [Fact]
    public void TheLargestSampleOnTheFacesIsTheLargestOnTheFaces()
    {
        // |B| = 1 - r^2 about the middle of a unit box of five nodes an axis: 1 at the middle
        // node, and on the faces largest at a face's middle, 1 - 0.25.
        var samples = Sample(5, 0.0, 0.25, (x, y, z) =>
            new Vec3(0.0, 0.0, 1.0 - (((x - 0.5) * (x - 0.5)) + ((y - 0.5) * (y - 0.5)) + ((z - 0.5) * (z - 0.5)))));

        Assert.Equal(1.0, samples.PeakTesla, 1e-15);
        Assert.Equal(0.75, samples.FacePeakTesla, 1e-15);
    }
}
