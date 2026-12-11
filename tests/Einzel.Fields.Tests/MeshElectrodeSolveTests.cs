using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A solve round a part made of triangles, against the solve round the shape the triangles
/// approximate.
/// </summary>
/// <remarks>
/// A sphere of flat facets is inside the true sphere by the sag of a facet, so its field
/// differs from the sphere's by about that much of the potential's slope at the surface, and
/// the difference falls as the facets are refined. Both solves share a mesh, so what is
/// compared is the two conductors and nothing else.
/// </remarks>
public sealed class MeshElectrodeSolveTests(ITestOutputHelper output)
{
    private const double Mm = 1e-3;

    /// <summary>A sphere as a grid of latitude and longitude, every corner on the sphere.</summary>
    private static double[] Facets(double radius, int bands)
    {
        var corners = new List<double>();

        double[] At(int band, int slice)
        {
            if (band == 0)
            {
                return [0.0, 0.0, radius];
            }

            if (band == bands)
            {
                return [0.0, 0.0, -radius];
            }

            var polar = Math.PI * band / bands;
            var around = 2.0 * Math.PI * (slice % (2 * bands)) / (2 * bands);

            return [radius * Math.Sin(polar) * Math.Cos(around), radius * Math.Sin(polar) * Math.Sin(around), radius * Math.Cos(polar)];
        }

        for (var band = 0; band < bands; band++)
        {
            for (var slice = 0; slice < 2 * bands; slice++)
            {
                var (a, b, c, d) = (At(band, slice), At(band + 1, slice), At(band + 1, slice + 1), At(band, slice + 1));

                if (band > 0)
                {
                    corners.AddRange([.. a, .. b, .. d]);
                }

                if (band < bands - 1)
                {
                    corners.AddRange([.. b, .. c, .. d]);
                }
            }
        }

        return [.. corners];
    }

    private static Geometry3D Around(CompiledElectrode3D electrode) =>
        new(-6 * Mm, -6 * Mm, -6 * Mm, 6 * Mm, 6 * Mm, 6 * Mm, 0.5 * Mm, [electrode]);

    [Fact]
    public void ASphereOfFacetsSolvesToTheSpheresFieldAsTheFacetsAreRefined()
    {
        var (exact, _) = GeometryBuilder3D.Build(Around(new CompiledElectrode3D
        {
            Name = "sphere", Shape = Electrode3DShape.Sphere, Radius = 2 * Mm, Potential = 100.0,
        }));

        var random = new Random(5);
        var points = Enumerable.Range(0, 1_500)
            .Select(_ => new Vec3(((random.NextDouble() * 10) - 5) * Mm, ((random.NextDouble() * 10) - 5) * Mm, ((random.NextDouble() * 10) - 5) * Mm))
            .Where(p => Math.Sqrt((p.X * p.X) + (p.Y * p.Y) + (p.Z * p.Z)) > 2.6 * Mm)
            .ToArray();

        var apart = new List<double>();

        foreach (var bands in new[] { 8, 16, 32 })
        {
            var mesh = TriangleMesh.FromTriangles(Facets(2 * Mm, bands));
            var clock = System.Diagnostics.Stopwatch.StartNew();

            var (field, report) = GeometryBuilder3D.Build(Around(new CompiledElectrode3D
            {
                Name = "facets", Shape = Electrode3DShape.Mesh, Mesh = mesh, Potential = 100.0,
            }));

            var worst = points.Max(p => Math.Abs(field.PotentialAt(p) - exact.PotentialAt(p)));

            output.WriteLine(
                $"{bands} bands, {mesh.Triangles} triangles: within {worst:F4} V of the sphere's field at {points.Length} points "
                + $"({report.Cycles} cycles, {clock.Elapsed.TotalSeconds:F1} s)");

            Assert.True(report.Converged);
            apart.Add(worst);
        }

        // The coarsest is the sag of a 22.5 degree facet, 1.9 percent of the radius, and each
        // halving of the facets brings the field nearer.
        Assert.True(apart[0] < 5.0, $"{apart[0]:F3} V");
        Assert.True(apart[1] < apart[0] / 2.0, $"{apart[1]:F4} against {apart[0]:F4}");
        Assert.True(apart[2] < apart[1] / 2.0, $"{apart[2]:F4} against {apart[1]:F4}");
    }

    /// <summary>The twelve triangles of an axis-aligned box.</summary>
    private static double[] Box(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        double[][] p =
        [
            [x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0],
            [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1],
        ];

        int[][] faces =
        [
            [0, 2, 1], [0, 3, 2], [4, 5, 6], [4, 6, 7],
            [0, 1, 5], [0, 5, 4], [2, 3, 7], [2, 7, 6],
            [1, 2, 6], [1, 6, 5], [3, 0, 4], [3, 4, 7],
        ];

        return [.. faces.SelectMany(f => f.SelectMany(i => p[i]))];
    }

    /// <summary>
    /// One file, four rods: a rod read from a file and turned by quarter turns about the axis
    /// solves to the field of the four rods typed, and the four share one surface.
    /// </summary>
    /// <remarks>
    /// The use a turn is for. The rod's file has it beside the axis along x; each further rod
    /// is the same file turned a quarter turn more, and the potentials alternate, so the
    /// field between them is a quadrupole's. A quarter turn is exact, so the turned rods'
    /// faces are where the typed boxes' are and the two solves agree to rounding.
    /// </remarks>
    [Fact]
    public void FourRodsFromOneFileTurnedSolveAsTheFourRodsTyped()
    {
        // A rod 1.5 mm square and 8 mm long, its near face 2.25 mm from the z axis.
        var rod = TriangleMesh.FromTriangles(Box(2.25 * Mm, -0.75 * Mm, -4 * Mm, 3.75 * Mm, 0.75 * Mm, 4 * Mm));

        var read = new List<CompiledElectrode3D>();
        var typed = new List<CompiledElectrode3D>();

        for (var quarter = 0; quarter < 4; quarter++)
        {
            var volts = quarter % 2 == 0 ? 100.0 : -100.0;

            read.Add(new CompiledElectrode3D
            {
                Name = $"read-{quarter}", Shape = Electrode3DShape.Mesh, Mesh = rod,
                Turn = Rotation3.About(2, 0.5 * quarter), Potential = volts,
            });

            var (x0, y0, x1, y1) = quarter switch
            {
                0 => (2.25, -0.75, 3.75, 0.75),
                1 => (-0.75, 2.25, 0.75, 3.75),
                2 => (-3.75, -0.75, -2.25, 0.75),
                _ => (-0.75, -3.75, 0.75, -2.25),
            };

            typed.Add(new CompiledElectrode3D
            {
                Name = $"typed-{quarter}", Shape = Electrode3DShape.Box,
                MinX = x0 * Mm, MaxX = x1 * Mm, MinY = y0 * Mm, MaxY = y1 * Mm, MinZ = -4 * Mm, MaxZ = 4 * Mm,
                Potential = volts,
            });

            Assert.Equal(typed[^1].Bounds, read[^1].Bounds);
        }

        Assert.All(read, electrode => Assert.Same(rod, electrode.Mesh));

        Geometry3D Around(IReadOnlyList<CompiledElectrode3D> electrodes) =>
            new(-6 * Mm, -6 * Mm, -6 * Mm, 6 * Mm, 6 * Mm, 6 * Mm, 0.4 * Mm, electrodes);

        var (fromFile, report) = GeometryBuilder3D.Build(Around(read));
        var (fromBoxes, _) = GeometryBuilder3D.Build(Around(typed));

        Assert.True(report.Converged);

        var random = new Random(9);
        var apart = 0.0;
        var largest = 0.0;

        for (var n = 0; n < 2_000; n++)
        {
            var at = new Vec3(((random.NextDouble() * 4) - 2) * Mm, ((random.NextDouble() * 4) - 2) * Mm, ((random.NextDouble() * 6) - 3) * Mm);
            var exact = fromBoxes.PotentialAt(at);

            apart = Math.Max(apart, Math.Abs(fromFile.PotentialAt(at) - exact));
            largest = Math.Max(largest, Math.Abs(exact));
        }

        output.WriteLine($"four rods from one file, turned: within {apart:E2} V of the four typed, where the field reaches {largest:F1} V");

        // A quadrupole between the rods and not nothing: the control for the comparison.
        Assert.True(largest > 20.0, $"{largest:F2} V");
        Assert.True(apart < 1e-6, $"{apart:E2} V");

        // And on the diagonal, where a quadrupole of alternating rods is at zero.
        Assert.True(Math.Abs(fromFile.PotentialAt(new Vec3(1 * Mm, 1 * Mm, 0.0))) < 1e-6);
    }
}
