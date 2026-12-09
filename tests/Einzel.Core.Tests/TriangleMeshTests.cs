using System.Globalization;
using System.Text;

using Einzel.Core.Geometry;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Core.Tests;

/// <summary>
/// A closed triangle surface, against shapes whose distance and entry are closed form.
/// </summary>
/// <remarks>
/// A box written as twelve triangles is a box, so everything asked of the mesh there has an
/// exact answer the mesh code has no part in. A sphere written as triangles is not a sphere,
/// and how far off it is has a closed form too: the flat facets sag inside the sphere by an
/// amount that falls fourfold when the facets are halved.
/// </remarks>
public sealed class TriangleMeshTests(ITestOutputHelper output)
{
    /// <summary>The twelve triangles of an axis-aligned box.</summary>
    internal static double[] Box(double x0, double y0, double z0, double x1, double y1, double z1)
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

    /// <summary>A sphere as a grid of latitude and longitude, every corner on the sphere.</summary>
    internal static double[] Sphere(double radius, int bands)
    {
        var corners = new List<double>();

        double[] At(int band, int slice)
        {
            // The poles are one point each, whatever the slice: computed once so that the
            // triangles round it share its corners to the bit.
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

            return
            [
                radius * Math.Sin(polar) * Math.Cos(around),
                radius * Math.Sin(polar) * Math.Sin(around),
                radius * Math.Cos(polar),
            ];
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

    private static double BoxDistance(double x, double y, double z)
    {
        // The unit box from -1 to 1 on x, -2 to 2 on y, -0.5 to 0.5 on z.
        var dx = Math.Max(-1 - x, x - 1);
        var dy = Math.Max(-2 - y, y - 2);
        var dz = Math.Max(-0.5 - z, z - 0.5);

        if (dx <= 0 && dy <= 0 && dz <= 0)
        {
            return Math.Max(dx, Math.Max(dy, dz));
        }

        return Math.Sqrt(Math.Pow(Math.Max(dx, 0), 2) + Math.Pow(Math.Max(dy, 0), 2) + Math.Pow(Math.Max(dz, 0), 2));
    }

    [Fact]
    public void ABoxOfTrianglesIsABox()
    {
        var mesh = TriangleMesh.FromTriangles(Box(-1, -2, -0.5, 1, 2, 0.5));
        var random = new Random(11);
        var worst = 0.0;

        Assert.Equal(12, mesh.Triangles);
        Assert.Equal(0, mesh.OpenEdges);

        for (var n = 0; n < 20_000; n++)
        {
            var (x, y, z) = ((random.NextDouble() * 6) - 3, (random.NextDouble() * 8) - 4, (random.NextDouble() * 3) - 1.5);

            worst = Math.Max(worst, Math.Abs(mesh.SignedDistance(x, y, z) - BoxDistance(x, y, z)));
        }

        output.WriteLine($"signed distance to a box of twelve triangles differs from the box's own by at most {worst:E2}");

        Assert.True(worst <= 1e-12, $"{worst:E2}");
    }

    [Fact]
    public void ASegmentEntersABoxOfTrianglesWhereItEntersTheBox()
    {
        var mesh = TriangleMesh.FromTriangles(Box(-1, -2, -0.5, 1, 2, 0.5));
        var random = new Random(12);
        var met = 0;
        var worst = 0.0;

        for (var n = 0; n < 20_000; n++)
        {
            double Next(double span) => (random.NextDouble() * 2 * span) - span;

            var (ax, ay, az) = (Next(3), Next(4), Next(1.5));
            var (bx, by, bz) = (Next(3), Next(4), Next(1.5));

            // The box's own entry: the slab intervals on each axis, intersected.
            double low = 0, high = 1;
            var hit = true;

            foreach (var (from, to, lower, upper) in new[] { (ax, bx, -1.0, 1.0), (ay, by, -2.0, 2.0), (az, bz, -0.5, 0.5) })
            {
                var a = (lower - from) / (to - from);
                var b = (upper - from) / (to - from);

                low = Math.Max(low, Math.Min(a, b));
                high = Math.Min(high, Math.Max(a, b));
                hit &= low <= high;
            }

            var actual = mesh.FirstEntry(ax, ay, az, bx, by, bz, 0.0);

            Assert.Equal(hit, actual.HasValue);

            if (hit)
            {
                met++;
                worst = Math.Max(worst, Math.Abs(actual!.Value - low));
            }
        }

        output.WriteLine($"{met} of 20,000 segments enter; the entry differs from the box's by at most {worst:E2}");

        Assert.True(met > 2_000);
        Assert.True(worst <= 1e-12, $"{worst:E2}");
    }

    /// <summary>
    /// A sphere of flat facets lies inside the sphere by the sag of a facet, which falls
    /// fourfold when the facets are halved; and it never lies outside.
    /// </summary>
    /// <summary>
    /// A segment that runs beside a face within the slack, without crossing it, meets the mesh
    /// where it comes over the face - as it meets a typed box, whose test grows by the slack.
    /// </summary>
    /// <remarks>
    /// A face a rounding off a plane of mesh nodes is the ordinary case for a part read from a
    /// file. The segment runs along x at a height over the box's top face: from x = -1 to 2 over
    /// a box from 0 to 1, so it comes over the face a third of the way along.
    /// </remarks>
    [Theory]
    [InlineData(0.5e-6, true)]
    [InlineData(0.9e-6, true)]
    [InlineData(2e-6, false)]
    [InlineData(1e-3, false)]
    public void ASegmentBesideAFaceWithinTheSlackMeetsIt(double above, bool met)
    {
        // A micrometer on a one-meter box: far more than the crossing test's own allowance at
        // a triangle's edge, which is a billionth of the triangle, so what is met here is met
        // by the slack and by nothing else.
        const double slack = 1e-6;

        var mesh = TriangleMesh.FromTriangles(Box(0, 0, 0, 1, 1, 1));
        var entry = mesh.FirstEntry(-1, 0.4, 1 + above, 2, 0.4, 1 + above, slack);

        output.WriteLine($"{above:E1} above the face: {(entry.HasValue ? entry.Value.ToString("R") : "not met")}");

        Assert.Equal(met, entry.HasValue);

        if (met)
        {
            // Within the slack of the edge at x = 0, which is a third of the way along three meters.
            Assert.Equal(1.0 / 3.0, entry!.Value, 1e-6);
        }

        // With no slack allowed it is a miss at every one of these heights.
        Assert.Null(mesh.FirstEntry(-1, 0.4, 1 + above, 2, 0.4, 1 + above, 0.0));
    }

    [Fact]
    public void ASphereOfTrianglesConvergesOnTheSphereAtTheRateOfItsFacets()
    {
        var random = new Random(13);
        var points = Enumerable.Range(0, 4_000)
            .Select(_ => ((random.NextDouble() * 4) - 2, (random.NextDouble() * 4) - 2, (random.NextDouble() * 4) - 2))
            .ToArray();

        var errors = new List<double>();

        foreach (var bands in new[] { 8, 16, 32 })
        {
            var mesh = TriangleMesh.FromTriangles(Sphere(1.0, bands));
            var worst = 0.0;
            var outside = 0.0;

            Assert.Equal(0, mesh.OpenEdges);

            foreach (var (x, y, z) in points)
            {
                var exact = Math.Sqrt((x * x) + (y * y) + (z * z)) - 1.0;
                var difference = mesh.SignedDistance(x, y, z) - exact;

                worst = Math.Max(worst, Math.Abs(difference));
                outside = Math.Min(outside, difference);
            }

            output.WriteLine($"{bands} bands, {mesh.Triangles} triangles: within {worst:E3} of the sphere");

            // The facets are chords of the sphere, so the mesh is inside it everywhere.
            Assert.True(outside >= -1e-12, $"the mesh reads {-outside:E2} outside the sphere somewhere");

            errors.Add(worst);
        }

        // The sag of a chord subtending an angle a is 1 - cos(a / 2), which is a squared over
        // eight: halve the angle and it falls by four.
        Assert.InRange(errors[0] / errors[1], 3.5, 4.5);
        Assert.InRange(errors[1] / errors[2], 3.5, 4.5);
        Assert.True(errors[0] <= 1.0 - Math.Cos(Math.PI / 8) + 1e-3);
    }

    /// <summary>
    /// A point whose first ray leaves through a corner or along a seam of the surface is still
    /// inside: such a ray meets several triangles at one place and its count means nothing,
    /// which is what the second ray is for.
    /// </summary>
    [Fact]
    public void APointWhoseRayLeavesThroughACornerIsStillInside()
    {
        var mesh = TriangleMesh.FromTriangles(Box(-1, -2, -0.5, 1, 2, 0.5));

        // The first direction Inside asks along.
        var (dx, dy, dz) = (0.8017837257372732, 0.5345224838248488, 0.2672612419124244);
        var asked = 0;

        // Every corner, the middle of every edge and the middle of every face's diagonal,
        // each backed off along that direction to a point inside the box.
        foreach (var x in new[] { -1.0, 0.0, 1.0 })
        {
            foreach (var y in new[] { -2.0, 0.0, 2.0 })
            {
                foreach (var z in new[] { -0.5, 0.0, 0.5 })
                {
                    foreach (var back in new[] { 0.05, 0.2, 0.4 })
                    {
                        var (px, py, pz) = (x - (back * dx), y - (back * dy), z - (back * dz));

                        if (Math.Abs(px) >= 1 || Math.Abs(py) >= 2 || Math.Abs(pz) >= 0.5)
                        {
                            continue;
                        }

                        asked++;

                        Assert.True(mesh.Inside(px, py, pz), $"({px}, {py}, {pz}) is inside the box");
                    }
                }
            }
        }

        Assert.True(asked >= 12, $"only {asked} points were asked");
    }

    [Fact]
    public void ASurfaceWithATriangleMissingSaysHowManyEdgesAreOpen()
    {
        var box = Box(-1, -1, -1, 1, 1, 1);
        var mesh = TriangleMesh.FromTriangles(box.AsSpan(9));

        Assert.Equal(11, mesh.Triangles);
        Assert.Equal(3, mesh.OpenEdges);
    }

    [Fact]
    public void ATriangleOfNoAreaIsLeftOutAndCounted()
    {
        double[] sliver = [0, 0, 0, 1, 0, 0, 1, 0, 0];
        var mesh = TriangleMesh.FromTriangles([.. Box(-1, -1, -1, 1, 1, 1), .. sliver]);

        Assert.Equal(12, mesh.Triangles);
        Assert.Equal(1, mesh.Degenerate);
        Assert.Equal(0, mesh.OpenEdges);
    }

    /// <summary>
    /// A text file and a binary file of the same box are the same box, and the unit the
    /// caller names is the one applied.
    /// </summary>
    [Fact]
    public void ATextFileAndABinaryFileAreTheSameSurface()
    {
        var folder = Path.Combine(Path.GetTempPath(), "einzel-stl-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(folder);

        try
        {
            var corners = Box(-1, -2, -0.5, 1, 2, 0.5);
            var text = Path.Combine(folder, "box.stl");
            var binary = Path.Combine(folder, "box-binary.stl");

            File.WriteAllText(text, Ascii(corners));
            File.WriteAllBytes(binary, BinaryStl(corners));

            var fromText = TriangleMesh.Read(text, 1e-3);
            var fromBinary = TriangleMesh.Read(binary, 1e-3);

            foreach (var mesh in new[] { fromText, fromBinary })
            {
                Assert.Equal(12, mesh.Triangles);
                Assert.Equal(0, mesh.OpenEdges);
                Assert.Equal(-1e-3, mesh.MinX, 12);
                Assert.Equal(2e-3, mesh.MaxY, 12);

                // A quarter of a millimeter under the top face, in millimeters as the file is.
                Assert.Equal(-0.25e-3, mesh.SignedDistance(0, 0, 0.25e-3), 9);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFileThatIsNotAnStlFileIsRefused()
    {
        var path = Path.Combine(Path.GetTempPath(), "einzel-not-stl-" + Guid.NewGuid().ToString("N") + ".stl");

        File.WriteAllText(path, "{ \"this\": \"is JSON\" }");

        try
        {
            Assert.Throws<FormatException>(() => TriangleMesh.Read(path, 1e-3));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AskingAMeshAllocatesNothing()
    {
        var mesh = TriangleMesh.FromTriangles(Sphere(1.0, 16));

        double Sweep()
        {
            var sum = 0.0;

            for (var n = 0; n < 500; n++)
            {
                var x = ((n % 40) - 20) * 0.1;

                sum += mesh.SignedDistance(x, 0.3, 0.1);
                sum += mesh.FirstEntry(-2, x, 0.1, 2, x, 0.2, 1e-12) ?? 0.0;
            }

            return sum;
        }

        Sweep();

        var least = long.MaxValue;

        for (var window = 0; window < 5; window++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            Sweep();

            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, least);
    }

    internal static string Ascii(double[] corners)
    {
        var text = new StringBuilder("solid box\n");

        for (var i = 0; i < corners.Length; i += 9)
        {
            text.Append(" facet normal 0 0 0\n  outer loop\n");

            for (var c = 0; c < 9; c += 3)
            {
                text.Append(CultureInfo.InvariantCulture, $"   vertex {corners[i + c]:R} {corners[i + c + 1]:R} {corners[i + c + 2]:R}\n");
            }

            text.Append("  endloop\n endfacet\n");
        }

        return text.Append("endsolid box\n").ToString();
    }

    internal static byte[] BinaryStl(double[] corners)
    {
        var bytes = new byte[84 + (50 * (corners.Length / 9))];

        BitConverter.TryWriteBytes(bytes.AsSpan(80, 4), (uint)(corners.Length / 9));

        for (var t = 0; t < corners.Length / 9; t++)
        {
            for (var c = 0; c < 9; c++)
            {
                BitConverter.TryWriteBytes(bytes.AsSpan(84 + (50 * t) + 12 + (4 * c), 4), (float)corners[(9 * t) + c]);
            }
        }

        return bytes;
    }
}
