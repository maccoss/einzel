using Einzel.Core.Geometry;
using Einzel.Core.Model;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Core.Tests;

/// <summary>
/// A part read from a file, scaled, turned and moved, against the typed box it becomes.
/// </summary>
/// <remarks>
/// A box written as twelve triangles, turned, is a box turned, and a typed box may be tilted
/// about any one axis. So everything asked of a placed mesh here has an answer from code the
/// placement has no part in: the box's own distance and entry, in closed form.
/// </remarks>
public sealed class MeshPlacementTests(ITestOutputHelper output)
{
    private static CompiledElectrode3D Part(double[] triangles, double scale, Rotation3 turn, double x, double y, double z) =>
        new()
        {
            Name = "part", Shape = Electrode3DShape.Mesh,
            Mesh = TriangleMesh.FromTriangles(triangles),
            Scale = scale, Turn = turn,
            OffsetX = x, OffsetY = y, OffsetZ = z,
        };

    /// <summary>How far apart two electrodes' distances and entries are, at the worst of many points and segments.</summary>
    private (double Distance, double Entry, int Met) Apart(CompiledElectrode3D a, CompiledElectrode3D b, int seed, double slack = 0.0)
    {
        var random = new Random(seed);
        var box = b.Bounds;

        double Next(double low, double high)
        {
            var span = high - low;

            return low - span + (random.NextDouble() * 3.0 * span);
        }

        (double, double, double) Point() => (Next(box.MinX, box.MaxX), Next(box.MinY, box.MaxY), Next(box.MinZ, box.MaxZ));

        var distance = 0.0;
        var entry = 0.0;
        var met = 0;

        for (var n = 0; n < 20_000; n++)
        {
            var (x, y, z) = Point();

            distance = Math.Max(distance, Math.Abs(a.SignedDistance(x, y, z) - b.SignedDistance(x, y, z)));

            var (tx, ty, tz) = Point();
            var first = a.FirstEntry(x, y, z, tx, ty, tz, slack);
            var second = b.FirstEntry(x, y, z, tx, ty, tz, slack);

            // A segment that grazes an edge to a rounding may be met by one and missed by the
            // other; one that starts or ends well clear of the surface is met by both or neither.
            if (first.HasValue != second.HasValue)
            {
                var graze = Math.Min(Math.Abs(b.SignedDistance(x, y, z)), Math.Abs(b.SignedDistance(tx, ty, tz)));

                Assert.True(graze < 1e-9 || Clearance(b, x, y, z, tx, ty, tz) < 1e-9, "one electrode is entered and the other is not");
                continue;
            }

            if (first.HasValue)
            {
                met++;
                entry = Math.Max(entry, Math.Abs(first.Value - second!.Value));
            }
        }

        output.WriteLine($"distance within {distance:E2}, entry within {entry:E2} on {met} of 20,000 segments");

        return (distance, entry, met);
    }

    /// <summary>The least distance from a segment to an electrode's surface, by sampling it.</summary>
    private static double Clearance(CompiledElectrode3D electrode, double x, double y, double z, double tx, double ty, double tz)
    {
        var least = double.MaxValue;

        for (var k = 0; k <= 2000; k++)
        {
            var f = k / 2000.0;

            least = Math.Min(least, Math.Abs(electrode.SignedDistance(x + (f * (tx - x)), y + (f * (ty - y)), z + (f * (tz - z)))));
        }

        return least;
    }

    /// <summary>A quarter turn is exact: the entries are 0 and 1, and an axis goes onto an axis.</summary>
    [Fact]
    public void AQuarterTurnPutsAnAxisExactlyOnAnAxis()
    {
        // Counterclockwise looking back along the axis: x to y about z, y to z about x, z to x about y.
        Assert.Equal((0.0, 1.0, 0.0), Rotation3.About(2, 0.5).Apply(1.0, 0.0, 0.0));
        Assert.Equal((0.0, 0.0, 1.0), Rotation3.About(0, 0.5).Apply(0.0, 1.0, 0.0));
        Assert.Equal((1.0, 0.0, 0.0), Rotation3.About(1, 0.5).Apply(0.0, 0.0, 1.0));

        Assert.Equal((-1.0, -2.0, 3.0), Rotation3.About(2, 1.0).Apply(1.0, 2.0, 3.0));

        var turn = Rotation3.About(0, 0.137).Then(Rotation3.About(2, -0.42)).Then(Rotation3.About(1, 0.9));
        var (x, y, z) = turn.Apply(0.3, -1.1, 2.7);
        var (bx, by, bz) = turn.Undo(x, y, z);

        Assert.Equal(0.3, bx, 14);
        Assert.Equal(-1.1, by, 14);
        Assert.Equal(2.7, bz, 14);

        // A rotation keeps lengths.
        Assert.Equal(Math.Sqrt((0.3 * 0.3) + (1.1 * 1.1) + (2.7 * 2.7)), Math.Sqrt((x * x) + (y * y) + (z * z)), 14);
    }

    /// <summary>Turns are applied in the order they are written, and the order matters.</summary>
    [Fact]
    public void TurnsAreAppliedInTheOrderWritten()
    {
        var aboutXThenZ = Rotation3.About(0, 0.5).Then(Rotation3.About(2, 0.5));
        var aboutZThenX = Rotation3.About(2, 0.5).Then(Rotation3.About(0, 0.5));

        // y goes to z about x, and z stays put about z.
        Assert.Equal((0.0, 0.0, 1.0), aboutXThenZ.Apply(0.0, 1.0, 0.0));

        // y goes to minus x about z, and minus x stays put about x.
        Assert.Equal((-1.0, 0.0, 0.0), aboutZThenX.Apply(0.0, 1.0, 0.0));
    }

    /// <summary>
    /// A part scaled by two, turned a quarter turn about z and moved is the typed box it
    /// becomes: the same distance, the same entry, the same box round it.
    /// </summary>
    /// <remarks>
    /// The file's box has a corner at the origin and not its middle, so a turn in the wrong
    /// sense, or a scale applied after the move, puts the part somewhere else.
    /// </remarks>
    [Fact]
    public void APartScaledTurnedAndMovedIsTheBoxItBecomes()
    {
        // From (0,0,0) to (1,2,0.5); twice the size, (0,0,0) to (2,4,1); a quarter turn about
        // z takes x to y and y to minus x, (-4,0,0) to (0,2,1); and then moved.
        var part = Part(TriangleMeshTests.Box(0, 0, 0, 1, 2, 0.5), 2.0, Rotation3.About(2, 0.5), 10.0, -3.0, 5.0);

        var box = new CompiledElectrode3D
        {
            Name = "box", Shape = Electrode3DShape.Box,
            MinX = 6.0, MaxX = 10.0, MinY = -3.0, MaxY = -1.0, MinZ = 5.0, MaxZ = 6.0,
        };

        Assert.Equal(box.Bounds, part.Bounds);
        Assert.Equal(box.Centre, part.Centre);
        Assert.Equal(box.CharacteristicSize, part.CharacteristicSize);

        var (distance, entry, met) = Apart(part, box, seed: 21);

        Assert.True(met > 1_000);
        Assert.True(distance <= 1e-12, $"{distance:E2}");
        Assert.True(entry <= 1e-12, $"{entry:E2}");
    }

    /// <summary>
    /// A part tipped by an angle that is no quarter turn is the typed box tilted by it, about
    /// each axis: the sense of a turn is the sense of a box's tilt.
    /// </summary>
    [Theory]
    [InlineData(0, 0.137)]
    [InlineData(1, -0.31)]
    [InlineData(2, 0.42)]
    public void APartTippedIsTheBoxTilted(int axis, double halfTurns)
    {
        var part = Part(TriangleMeshTests.Box(-1, -2, -0.5, 1, 2, 0.5), 1.0, Rotation3.About(axis, halfTurns), 0.7, -0.4, 1.9);

        var box = new CompiledElectrode3D
        {
            Name = "box", Shape = Electrode3DShape.Box,
            MinX = -0.3, MaxX = 1.7, MinY = -2.4, MaxY = 1.6, MinZ = 1.4, MaxZ = 2.4,
            TiltAxis = (CylinderAxis)axis, TiltHalfTurns = halfTurns,
        };

        var (bx0, by0, bz0, bx1, by1, bz1) = box.Bounds;
        var (px0, py0, pz0, px1, py1, pz1) = part.Bounds;

        // The part's box is worked out from its corners, and is the tilted box's own.
        Assert.Equal(bx0, px0, 12);
        Assert.Equal(by0, py0, 12);
        Assert.Equal(bz0, pz0, 12);
        Assert.Equal(bx1, px1, 12);
        Assert.Equal(by1, py1, 12);
        Assert.Equal(bz1, pz1, 12);

        // Its thinnest half-extent is the plate's own, however it is tipped.
        Assert.Equal(0.5, part.CharacteristicSize, 12);

        var (distance, entry, met) = Apart(part, box, seed: 30 + axis);

        Assert.True(met > 1_000);
        Assert.True(distance <= 1e-12, $"{distance:E2}");
        Assert.True(entry <= 1e-12, $"{entry:E2}");
    }

    /// <summary>
    /// A slack is a length where the electrode is, not in its file: a segment that runs
    /// beside a face of a part scaled by two is met within the slack and not beyond it.
    /// </summary>
    [Theory]
    [InlineData(0.8e-6, true)]
    [InlineData(1.5e-6, false)]
    public void ASlackIsALengthInTheWorld(double above, bool met)
    {
        // A unit box scaled by two: its top face is at z = 2, from x = 0 to 2.
        var part = Part(TriangleMeshTests.Box(0, 0, 0, 1, 1, 1), 2.0, Rotation3.Identity, 0.0, 0.0, 0.0);

        var entry = part.FirstEntry(-2.0, 1.0, 2.0 + above, 4.0, 1.0, 2.0 + above, 1e-6);

        Assert.Equal(met, entry.HasValue);

        if (met)
        {
            // It comes over the face a third of the way along.
            Assert.Equal(1.0 / 3.0, entry!.Value, 5);
        }
    }

    /// <summary>
    /// With no scale and no turn a part answers exactly as it did before it could have
    /// either: the surface asked at the point less the offset, to the bit.
    /// </summary>
    [Fact]
    public void APartNeitherScaledNorTurnedAnswersToTheBitAsItDid()
    {
        var triangles = TriangleMeshTests.Sphere(1.3, 8);
        var part = Part(triangles, 1.0, Rotation3.Identity, 0.25, -0.5, 0.125);
        var surface = part.Mesh!;
        var random = new Random(8);

        for (var n = 0; n < 2_000; n++)
        {
            double Next() => (random.NextDouble() * 6.0) - 3.0;

            var (x, y, z) = (Next(), Next(), Next());
            var (tx, ty, tz) = (Next(), Next(), Next());

            Assert.Equal(surface.SignedDistance(x - 0.25, y + 0.5, z - 0.125), part.SignedDistance(x, y, z));

            Assert.Equal(
                surface.FirstEntry(x - 0.25, y + 0.5, z - 0.125, tx - 0.25, ty + 0.5, tz - 0.125, 1e-7),
                part.FirstEntry(x, y, z, tx, ty, tz, 1e-7));
        }
    }

    /// <summary>
    /// A sphere scaled is the sphere of that radius: the distance grows with the part, and
    /// a turn of it changes nothing a sphere of facets does not itself have.
    /// </summary>
    [Fact]
    public void ADistanceGrowsWithThePart()
    {
        var unit = TriangleMesh.FromTriangles(TriangleMeshTests.Sphere(1.0, 16));
        var part = Part(TriangleMeshTests.Sphere(1.0, 16), 3.0, Rotation3.About(1, 0.2), 0.0, 0.0, 0.0);
        var turn = Rotation3.About(1, 0.2);
        var random = new Random(4);

        for (var n = 0; n < 2_000; n++)
        {
            double Next() => (random.NextDouble() * 12.0) - 6.0;

            var (x, y, z) = (Next(), Next(), Next());
            var (fx, fy, fz) = turn.Undo(x, y, z);

            Assert.Equal(3.0 * unit.SignedDistance(fx / 3.0, fy / 3.0, fz / 3.0), part.SignedDistance(x, y, z), 12);
        }
    }
}
