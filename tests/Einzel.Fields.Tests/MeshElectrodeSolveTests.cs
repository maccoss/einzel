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
}
