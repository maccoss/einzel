using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// How accurate the interpolated field of a volume solve is as a function of distance from a
/// conductor's surface, against a closed form. It records a defect that is still open.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FieldNearConductorTests"/> measured this for a cross-section and the plane
/// interpolant was fixed: beside a conductor the interpolant's stencil reaches nodes inside the
/// metal, which hold the conductor's potential, and a cubic through both sides is fitted
/// through the kink where the potential goes flat. The volume interpolant reads the same kind
/// of stencil, sixty-four nodes of it, and was left as it was. This is the same measurement in
/// a volume.
/// </para>
/// <para>
/// The geometry has a closed form with nothing approximated: a sphere at a potential inside a
/// grounded block with a concentric spherical cavity cut out of it, so between the two
/// surfaces the field is radial and goes as one over the radius squared. Sampled along two
/// thousand directions at set distances from the inner sphere, in cells, so the table reads
/// the same at every mesh.
/// </para>
/// <para>
/// <b>The near-surface assertions say the defect is there</b>, as measured on the day this was
/// written: within a cell of the surface the error does not fall as the mesh is refined. They
/// fail on the day the volume interpolant is fixed, and are to be replaced then by the bound
/// the fix reaches. The far-field assertion is the control: two cells and more from the
/// surface the error does fall with the mesh, so what is measured near the surface is the
/// interpolant's stencil and not the solve.
/// </para>
/// </remarks>
public sealed class FieldNearConductor3DTests(ITestOutputHelper output)
{
    private const double Applied = 1000.0;
    private const double InnerRadius = 0.005;
    private const double CavityRadius = 0.016;
    private const double HalfWidth = 0.02;

    private static readonly double[] DistancesInCells = [0.1, 0.25, 0.5, 0.75, 1.0, 1.5, 2.0, 3.0, 4.0];

    /// <summary>The worst relative error of the field at each distance, over the directions.</summary>
    private double[] WorstFieldError(int intervals)
    {
        var inner = new CompiledElectrode3D
        {
            Name = "inner",
            Shape = Electrode3DShape.Sphere,
            Radius = InnerRadius,
            Potential = Applied,
        };

        var outer = new CompiledElectrode3D
        {
            Name = "outer",
            Shape = Electrode3DShape.Box,
            MinX = -0.025, MinY = -0.025, MinZ = -0.025,
            MaxX = 0.025, MaxY = 0.025, MaxZ = 0.025,
            Potential = 0.0,
            Holes = [new CompiledElectrode3D { Name = "cavity", Shape = Electrode3DShape.Sphere, Radius = CavityRadius }],
        };

        var cell = 2.0 * HalfWidth / intervals;
        var geometry = new Geometry3D(
            -HalfWidth, -HalfWidth, -HalfWidth, HalfWidth, HalfWidth, HalfWidth, cell, [inner, outer], 1e-11);

        var (field, report) = GeometryBuilder3D.Build(geometry);

        Assert.True(report.Converged, $"the solve at {intervals} intervals did not converge");

        // Between concentric spheres at V and 0: E = V / (1/a - 1/b) / r^2, radial.
        var strength = Applied / ((1.0 / InnerRadius) - (1.0 / CavityRadius));
        var random = new Random(7);
        var worst = new double[DistancesInCells.Length];

        for (var n = 0; n < 2000; n++)
        {
            double x, y, z, squared;

            do
            {
                x = (2.0 * random.NextDouble()) - 1.0;
                y = (2.0 * random.NextDouble()) - 1.0;
                z = (2.0 * random.NextDouble()) - 1.0;
                squared = (x * x) + (y * y) + (z * z);
            }
            while (squared > 1.0 || squared < 1e-3);

            var scale = 1.0 / Math.Sqrt(squared);

            x *= scale;
            y *= scale;
            z *= scale;

            for (var d = 0; d < DistancesInCells.Length; d++)
            {
                var radius = InnerRadius + (DistancesInCells[d] * cell);
                var at = new Vec3(radius * x, radius * y, radius * z);
                var measured = field.ElectricFieldAt(in at);
                var exact = strength / (radius * radius);

                var dx = measured.X - (exact * x);
                var dy = measured.Y - (exact * y);
                var dz = measured.Z - (exact * z);

                worst[d] = Math.Max(worst[d], Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) / exact);
            }
        }

        output.WriteLine($"{intervals} intervals, cell {cell * 1e3:F4} mm, {report.Cycles} cycles");

        for (var d = 0; d < DistancesInCells.Length; d++)
        {
            output.WriteLine($"  {DistancesInCells[d],5:F2} cells from the surface: field wrong by up to {worst[d] * 100.0,7:F3} %");
        }

        return worst;
    }

    /// <summary>
    /// Within a cell of the surface the field is wrong by tens of percent at every mesh, and two
    /// cells and more from it the error falls as the mesh is refined.
    /// </summary>
    [Fact]
    public void WithinACellOfTheSurfaceTheErrorDoesNotFallWithTheMesh()
    {
        var coarse = WorstFieldError(32);
        var middle = WorstFieldError(64);
        var fine = WorstFieldError(128);

        var half = Array.IndexOf(DistancesInCells, 0.5);
        var one = Array.IndexOf(DistancesInCells, 1.0);
        var four = Array.IndexOf(DistancesInCells, 4.0);

        // The control: away from the surface the solve and the interpolant converge.
        Assert.True(middle[four] < 0.5 * coarse[four], $"four cells out: {coarse[four]:P3} then {middle[four]:P3}");
        Assert.True(fine[four] < 0.5 * middle[four], $"four cells out: {middle[four]:P3} then {fine[four]:P3}");
        Assert.True(fine[four] < 0.005, $"four cells out at 128 intervals: {fine[four]:P3}");

        // THE OPEN DEFECT. These fail when the volume interpolant is fixed; replace them then
        // with the bound the fix reaches.
        foreach (var error in (ReadOnlySpan<double[]>)[coarse, middle, fine])
        {
            Assert.True(error[half] > 0.15, $"half a cell out the error is {error[half]:P2}: the defect has been fixed, and this test is to say so");
            Assert.True(error[one] > 0.08, $"one cell out the error is {error[one]:P2}: the defect has been fixed, and this test is to say so");
        }

        Assert.True(fine[half] > 0.8 * coarse[half], "half a cell out the error fell with the mesh");
    }
}
