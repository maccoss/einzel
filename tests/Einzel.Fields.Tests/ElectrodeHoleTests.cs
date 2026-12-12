using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A shape cut out of a volume electrode, against the geometry it has to reduce to.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here is a number this engine produced and then had enshrined. A slot cut right
/// through a plate leaves two plates, which the format could always write; a bore through a
/// disc leaves a ring, which a revolved rectangle already is. So each cut electrode has an
/// uncut twin made by code that knows nothing of holes, and the two must agree.
/// </para>
/// </remarks>
public sealed class ElectrodeHoleTests(ITestOutputHelper output)
{
    private const double Mm = 1e-3;

    private static CompiledElectrode3D Box(
        string name, double x0, double y0, double z0, double x1, double y1, double z1, double volts = 0.0) =>
        new()
        {
            Name = name,
            Shape = Electrode3DShape.Box,
            MinX = x0 * Mm, MinY = y0 * Mm, MinZ = z0 * Mm,
            MaxX = x1 * Mm, MaxY = y1 * Mm, MaxZ = z1 * Mm,
            Potential = volts,
        };

    private static CompiledElectrode3D Cylinder(
        string name, double radius, double lower, double upper, double volts = 0.0, double centreX = 0.0) =>
        new()
        {
            Name = name,
            Shape = Electrode3DShape.Cylinder,
            Axis = CylinderAxis.Z,
            CentreX = centreX * Mm,
            Radius = radius * Mm,
            Lower = lower * Mm,
            Upper = upper * Mm,
            Potential = volts,
        };

    /// <summary>A plate with a slot cut right through it, past every face the slot meets.</summary>
    private static CompiledElectrode3D SlottedPlate(double volts) =>
        Box("plate", -4, -4, -0.5, 4, 4, 0.5, volts) with
        {
            Holes = [Box("slot", -1, -5, -1, 1, 5, 1)],
        };

    /// <summary>The two plates that slot leaves.</summary>
    private static CompiledElectrode3D[] TwoPlates(double volts) =>
    [
        Box("left", -4, -4, -0.5, -1, 4, 0.5, volts),
        Box("right", 1, -4, -0.5, 4, 4, 0.5, volts),
    ];

    /// <summary>A disc with a bore through it.</summary>
    private static CompiledElectrode3D BoredDisc(double volts) =>
        Cylinder("disc", 4, -0.5, 0.5, volts) with { Holes = [Cylinder("bore", 1.5, -1, 1)] };

    /// <summary>The same ring as a rectangle turned about z.</summary>
    private static CompiledElectrode3D Ring(double volts) =>
        new()
        {
            Name = "ring",
            Shape = Electrode3DShape.Revolve,
            Axis = CylinderAxis.Z,
            Vertices = [(1.5 * Mm, -0.5 * Mm), (4 * Mm, -0.5 * Mm), (4 * Mm, 0.5 * Mm), (1.5 * Mm, 0.5 * Mm)],
            FromHalfTurns = 0.0,
            ToHalfTurns = 2.0,
            Potential = volts,
        };

    private static double? Earliest(IEnumerable<double?> entries)
    {
        double? first = null;

        foreach (var entry in entries)
        {
            if (entry is { } at && (first is null || at < first))
            {
                first = at;
            }
        }

        return first;
    }

    /// <summary>
    /// Along twenty thousand segments in every direction, a plate with a slot through it is
    /// first met exactly where the nearer of the two plates the slot leaves is first met, and
    /// a point is inside one exactly when it is inside the other.
    /// </summary>
    [Fact]
    public void ASlotThroughAPlateIsMetWhereTheTwoPlatesItLeavesAre()
    {
        var cut = SlottedPlate(100.0);
        var pair = TwoPlates(100.0);
        var random = new Random(20261209);

        double Next() => ((random.NextDouble() * 12.0) - 6.0) * Mm;

        var met = 0;
        var worst = 0.0;

        for (var n = 0; n < 20_000; n++)
        {
            var (ax, ay, az) = (Next(), Next(), Next() / 4.0);
            var (bx, by, bz) = (Next(), Next(), Next() / 4.0);

            var inCut = cut.SignedDistance(ax, ay, az) < 0.0;
            var inPair = pair.Any(plate => plate.SignedDistance(ax, ay, az) < 0.0);

            Assert.Equal(inPair, inCut);

            var expected = Earliest(pair.Select(plate => plate.FirstEntry(ax, ay, az, bx, by, bz)));
            var actual = cut.FirstEntry(ax, ay, az, bx, by, bz);

            Assert.Equal(expected.HasValue, actual.HasValue);

            if (expected is { } e && actual is { } a)
            {
                met++;
                worst = Math.Max(worst, Math.Abs(e - a));
            }
        }

        output.WriteLine($"{met} of 20,000 segments meet the metal; the two answers differ by at most {worst:E2} of a segment");

        Assert.True(met > 2_000, $"only {met} segments met the metal, so the comparison is of misses");
        Assert.True(worst <= 1e-12, $"the entries differ by {worst:E2}");
    }

    /// <summary>
    /// The mesh made from a plate with a slot through it is the mesh made from the two plates
    /// the slot leaves: the same nodes fixed, every stencil arm cut at the same fraction, and
    /// the same potentials on them, to the bit.
    /// </summary>
    [Fact]
    public void ASlotThroughAPlateMeshesAsTheTwoPlatesItLeaves()
    {
        static Geometry3D Around(params CompiledElectrode3D[] electrodes) =>
            new(-6 * Mm, -6 * Mm, -3 * Mm, 6 * Mm, 6 * Mm, 3 * Mm, 0.5 * Mm, electrodes);

        var cut = Around(SlottedPlate(100.0));
        var pair = Around(TwoPlates(100.0));

        var grid = GeometryBuilder3D.BuildGrid(cut);
        var mask = GeometryBuilder3D.BuildMask(cut, grid);
        var other = GeometryBuilder3D.BuildMask(pair, GeometryBuilder3D.BuildGrid(pair));

        Assert.True(SameOperator(mask, other), "the two meshes fix different nodes or cut an arm at a different fraction");

        var first = Boundary(mask);
        var second = Boundary(other);

        output.WriteLine(
            $"{grid.CountX} x {grid.CountY} x {grid.CountZ} nodes: {mask.FixedCount} fixed, {mask.Cuts?.CutCount ?? 0} arms cut, the same in both");

        Assert.True(mask.Cuts is { CutCount: > 100 }, "too few arms are cut for the comparison to mean anything");
        Assert.Equal(second, first);
    }

    private static bool SameOperator(DirichletMask3D one, DirichletMask3D two) => ((IReusableMask)one).SameOperatorAs(two);

    private static double[] Boundary(DirichletMask3D mask)
    {
        var values = new double[mask.BoundaryLength];

        mask.ReadBoundary(values);

        return values;
    }

    /// <summary>
    /// A bore through a disc is the ring a rectangle turned about the axis makes: the two are
    /// first met at the same place along any segment, and solve to the same field.
    /// </summary>
    /// <remarks>
    /// The ring's entry code is the revolve's - cones, discs and cylinders from a profile's
    /// edges - and shares nothing with a cylinder's or with the walk along a segment that
    /// cuts a hole. Its faces are the same four surfaces, so the agreement asked for is that of
    /// two exact answers computed two ways.
    /// </remarks>
    [Fact]
    public void ABoreThroughADiscIsTheRingARevolveMakes()
    {
        var bored = BoredDisc(100.0);
        var ring = Ring(100.0);
        var random = new Random(4242);

        double Next() => ((random.NextDouble() * 12.0) - 6.0) * Mm;

        var met = 0;
        var worst = 0.0;

        for (var n = 0; n < 20_000; n++)
        {
            var (ax, ay, az) = (Next(), Next(), Next() / 4.0);
            var (bx, by, bz) = (Next(), Next(), Next() / 4.0);

            var a = bored.FirstEntry(ax, ay, az, bx, by, bz);
            var e = ring.FirstEntry(ax, ay, az, bx, by, bz);

            Assert.Equal(e.HasValue, a.HasValue);

            if (a is { } actual && e is { } expected)
            {
                met++;
                worst = Math.Max(worst, Math.Abs(actual - expected));
            }
        }

        static Geometry3D Around(CompiledElectrode3D electrode) =>
            new(-6 * Mm, -6 * Mm, -3 * Mm, 6 * Mm, 6 * Mm, 3 * Mm, 0.5 * Mm, [electrode]);

        var (cutField, cutReport) = GeometryBuilder3D.Build(Around(bored));
        var (ringField, _) = GeometryBuilder3D.Build(Around(ring));

        var apart = 0.0;
        var inBore = 0.0;

        for (var n = 0; n < 2_000; n++)
        {
            var at = new Vec3(Next() * 0.9, Next() * 0.9, Next() * 0.2);

            apart = Math.Max(apart, Math.Abs(cutField.PotentialAt(at) - ringField.PotentialAt(at)));
        }

        // In the middle of the bore the potential is below the disc's: there is no metal there.
        inBore = cutField.PotentialAt(new Vec3(0, 0, 0));

        output.WriteLine(
            $"{met} segments met the ring; entries differ by at most {worst:E2}; the two solved fields by at most {apart:E2} V of 100; "
            + $"{inBore:F3} V at the middle of the bore ({cutReport.Cycles} cycles)");

        Assert.True(met > 2_000, $"only {met} segments met the metal");
        Assert.True(worst <= 1e-9, $"the entries differ by {worst:E2}");
        Assert.True(apart <= 1e-6, $"the fields differ by {apart:E2} V");
        Assert.InRange(inBore, 50.0, 99.9);
    }

    /// <summary>
    /// A point in a hole is outside the electrode, by the hole's own distance; a point in the
    /// metal is inside; and the distance never claims more room than there is.
    /// </summary>
    [Fact]
    public void TheDistanceIsPositiveInAHoleAndNeverMoreThanTheTruth()
    {
        var bored = BoredDisc(0.0);

        // On the axis, in the middle of the bore: the nearest metal is the bore's wall, 1.5 mm
        // off. What is reported is the hole's own depth there, 1 mm to the end of the cylinder
        // that cuts it - an end that is no surface of anything. Positive, and not more than
        // the truth, which is all that is claimed.
        Assert.Equal(1.0 * Mm, bored.SignedDistance(0, 0, 0), 12);

        // In the metal, between the bore and the rim, a quarter of a millimeter under a face.
        Assert.Equal(-0.25 * Mm, bored.SignedDistance(2.75 * Mm, 0, 0.25 * Mm), 12);

        // Outside altogether, above the disc over the bore: the truth is the distance to the
        // bore's upper rim, and what is reported may be less and may not be more.
        var above = bored.SignedDistance(0, 0, 2 * Mm);
        var truth = Math.Sqrt((1.5 * 1.5) + (1.5 * 1.5)) * Mm;

        Assert.InRange(above, 0.5 * Mm, truth + 1e-15);
    }

    /// <summary>
    /// A segment lying in the plane of a hole's wall is in the metal, however the wall rounds:
    /// the side a node on a face is given.
    /// </summary>
    [Fact]
    public void AnArmInThePlaneOfAHolesWallIsInTheMetal()
    {
        var cut = SlottedPlate(100.0);
        const double slack = 1e-12;

        foreach (var nudge in new[] { -1e-15, 0.0, 1e-15 })
        {
            // Along y in the plane x = 1 mm, the slot's wall, through the plate's thickness.
            var x = (1 * Mm) + nudge;
            var entry = cut.FirstEntry(x, -3 * Mm, 0, x, 3 * Mm, 0, slack);

            Assert.Equal(0.0, entry);
        }

        // And well inside the slot the same segment meets nothing.
        Assert.Null(cut.FirstEntry(0, -3 * Mm, 0, 0, 3 * Mm, 0, slack));
    }

    /// <summary>
    /// A hole written to end exactly on the face it opens through is open there, whichever
    /// way the two round: a segment down the middle of it meets no metal.
    /// </summary>
    /// <remarks>
    /// The advice is to carry a hole past the face. A hole that stops on it is still the
    /// commonest way to write one, and its end and the face are two expressions that agree
    /// to a rounding.
    /// </remarks>
    [Fact]
    public void AHoleEndingOnTheFaceItOpensThroughIsOpen()
    {
        foreach (var nudge in new[] { -1e-19, 0.0, 1e-19 })
        {
            var cut = Box("plate", -4, -4, -0.5, 4, 4, 0.5) with
            {
                Holes =
                [
                    Box("slot", -1, -5, -0.5, 1, 5, 0.5) with { MinZ = (-0.5 * Mm) + nudge, MaxZ = (0.5 * Mm) - nudge },
                ],
            };

            // One cell long, as a stencil arm is, ending in the middle of the slot.
            Assert.Null(cut.FirstEntry(0, 0, -0.75 * Mm, 0, 0, 0, 1e-12));

            // And beside the slot the plate is met at its face.
            Assert.Equal(0.25 / 0.75, cut.FirstEntry(2 * Mm, 0, -0.75 * Mm, 2 * Mm, 0, 0, 1e-12)!.Value, 12);
        }
    }

    /// <summary>A plate with a slot written to end exactly on both of the plate's faces.</summary>
    private static CompiledElectrode3D FlushSlot() =>
        Box("plate", -4, -4, -0.5, 4, 4, 0.5, 100.0) with { Holes = [Box("slot", -1, -5, -0.5, 1, 5, 0.5)] };

    /// <summary>
    /// A segment right through a hole that ends on both faces meets nothing: not on the way
    /// in, and not on the way out, where the hole's far end is the solid's own face.
    /// </summary>
    [Fact]
    public void ASegmentThroughAFlushHoleMeetsNothingOnTheWayOut()
    {
        var cut = FlushSlot();

        Assert.Null(cut.FirstEntry(0, 0, -0.75 * Mm, 0, 0, 0.75 * Mm, 1e-12));
        Assert.Null(cut.FirstEntry(0.5 * Mm, 1 * Mm, -2 * Mm, 0.5 * Mm, 1 * Mm, 2 * Mm));

        // A hole that stops inside the metal is still closed at its end: a blind slot half
        // way through the plate is met at its floor, exactly.
        var blind = Box("plate", -4, -4, -0.5, 4, 4, 0.5) with { Holes = [Box("slot", -1, -5, -1, 1, 5, 0)] };

        Assert.Equal(0.5, blind.FirstEntry(0, 0, -0.75 * Mm, 0, 0, 0.75 * Mm, 1e-12)!.Value, 15);
    }

    /// <summary>
    /// A point on the mouth of a flush hole is open and a point on its wall is metal, however
    /// either rounds - so a row of mesh nodes on the plate's face is not a sheet across the hole.
    /// </summary>
    [Fact]
    public void TheMouthOfAFlushHoleIsOpenAndItsWallIsMetal()
    {
        var cut = FlushSlot();
        const double slack = 1e-12;

        foreach (var nudge in new[] { -1e-15, 0.0, 1e-15 })
        {
            // On the plate's face, in the middle of the slot: the mouth.
            Assert.False(cut.Contains(0, 0, (-0.5 * Mm) + nudge, slack));
            Assert.False(cut.Contains(0.5 * Mm, 2 * Mm, (0.5 * Mm) + nudge, slack));

            // On the slot's wall, half way through the plate: metal.
            Assert.True(cut.Contains((1 * Mm) + nudge, 0, 0, slack));

            // On the plate's face, clear of the slot: metal, as it always was.
            Assert.True(cut.Contains(3 * Mm, 0, (-0.5 * Mm) + nudge, slack));
        }

        // And an arm lying in the face across the mouth meets the metal at the slot's edge.
        Assert.Null(cut.FirstEntry(-0.5 * Mm, 0, -0.5 * Mm, 0.5 * Mm, 0, -0.5 * Mm, slack));
        Assert.Equal(0.5, cut.FirstEntry(0, 0, -0.5 * Mm, 2 * Mm, 0, -0.5 * Mm, slack)!.Value, 9);
    }

    /// <summary>
    /// The mesh of a plate with a flush slot is the mesh of the two plates the slot leaves,
    /// with the plate's faces on planes of nodes: the case a sheet across the mouth would show in.
    /// </summary>
    [Fact]
    public void AFlushSlotOnPlanesOfNodesMeshesAsTheTwoPlatesItLeaves()
    {
        // 16 intervals of 0.5 mm on z from -4 to 4, so z = -0.5 and 0.5 are node planes.
        static Geometry3D Around(params CompiledElectrode3D[] electrodes) =>
            new(-6 * Mm, -6 * Mm, -4 * Mm, 6 * Mm, 6 * Mm, 4 * Mm, 0.5 * Mm, electrodes);

        var cut = Around(FlushSlot());
        var pair = Around(TwoPlates(100.0));

        var grid = GeometryBuilder3D.BuildGrid(cut);
        var mask = GeometryBuilder3D.BuildMask(cut, grid);
        var other = GeometryBuilder3D.BuildMask(pair, GeometryBuilder3D.BuildGrid(pair));

        Assert.Equal(0.5 * Mm, grid.SpacingZ, 15);
        Assert.Equal(other.FixedCount, mask.FixedCount);
        Assert.True(SameOperator(mask, other), "the two meshes fix different nodes or cut an arm at a different fraction");
        Assert.Equal(Boundary(other), Boundary(mask));
    }

    /// <summary>
    /// A slot whose walls and whose plate's faces all lie on planes of nodes keeps the nodes
    /// along its rim: they are the corners of the two plates it leaves.
    /// </summary>
    /// <remarks>
    /// The case the flush test above does not reach, since its slot's walls are between
    /// planes. A node on the plate's face and on the slot's wall at once was taken for the
    /// slot's mouth and left free, so the slot meshed with its rim missing: two lines of nodes
    /// on each face.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotWithWallsOnPlanesOfNodesKeepsItsRim(bool flush)
    {
        // 32, 32 and 16 intervals of 0.5 mm, so x = -1 and 1 and z = -0.5 and 0.5 are planes of nodes.
        static Geometry3D Around(params CompiledElectrode3D[] electrodes) =>
            new(-8 * Mm, -8 * Mm, -4 * Mm, 8 * Mm, 8 * Mm, 4 * Mm, 0.5 * Mm, electrodes);

        var cut = Around(flush ? FlushSlot() : SlottedPlate(100.0));
        var pair = Around(TwoPlates(100.0));

        var grid = GeometryBuilder3D.BuildGrid(cut);
        var mask = GeometryBuilder3D.BuildMask(cut, grid);
        var other = GeometryBuilder3D.BuildMask(pair, GeometryBuilder3D.BuildGrid(pair));

        Assert.Equal(0.5 * Mm, grid.SpacingX, 15);
        Assert.Equal(0.5 * Mm, grid.SpacingZ, 15);

        var differing = 0;

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    if (mask.IsFixed(i, j, k) != other.IsFixed(i, j, k))
                    {
                        differing++;
                    }
                }
            }
        }

        output.WriteLine($"{(flush ? "flush" : "through")}: {mask.FixedCount} nodes fixed against {other.FixedCount}; {differing} differ");

        Assert.Equal(0, differing);
        Assert.Equal(other.FixedCount, mask.FixedCount);
    }

    /// <summary>
    /// The point a coarse level pins an electrode at is in its metal, with a hole through its
    /// middle or without one.
    /// </summary>
    [Fact]
    public void ThePointAnElectrodeIsPinnedAtIsMetal()
    {
        var bored = BoredDisc(100.0);
        var (x, y, z) = bored.Centre;

        output.WriteLine($"a bored disc is pinned at ({x / Mm:F3}, {y / Mm:F3}, {z / Mm:F3}) mm, {bored.SignedDistance(x, y, z) / Mm:F3} mm from its surface");

        Assert.True(bored.SignedDistance(x, y, z) < 0.0);

        // With no hole through the middle it is the middle, as it always was.
        Assert.Equal((0.0, 0.0, 0.0), Cylinder("disc", 4, -0.5, 0.5).Centre);
        Assert.Equal((0.0, 0.0, 0.0), (Cylinder("disc", 4, -0.5, 0.5) with { Holes = [Cylinder("off", 0.5, -1, 1, centreX: 3)] }).Centre);
    }

    /// <summary>A hole smaller than its electrode is the electrode's smallest feature.</summary>
    [Fact]
    public void ASmallHoleIsTheSmallestFeature()
    {
        Assert.Equal(0.5 * Mm, Box("plate", -4, -4, -0.5, 4, 4, 0.5).CharacteristicSize, 15);
        Assert.Equal(0.5 * Mm, BoredDisc(0.0).CharacteristicSize, 15);
        Assert.Equal(
            0.1 * Mm,
            (Cylinder("disc", 4, -0.5, 0.5) with { Holes = [Cylinder("pinhole", 0.1, -1, 1)] }).CharacteristicSize,
            15);
    }

    /// <summary>
    /// A hole is cut symmetrically: mirror a segment in the plane the electrode is symmetric
    /// about and it is met at the same fraction, to the bit.
    /// </summary>
    [Fact]
    public void ASymmetricHoleIsCutSymmetrically()
    {
        var bored = BoredDisc(0.0);
        var random = new Random(7);
        var compared = 0;

        for (var n = 0; n < 5_000; n++)
        {
            double Next() => ((random.NextDouble() * 10.0) - 5.0) * Mm;

            var (ax, ay, az) = (Next(), Next(), Next() / 4.0);
            var (bx, by, bz) = (Next(), Next(), Next() / 4.0);

            var here = bored.FirstEntry(ax, ay, az, bx, by, bz);
            var there = bored.FirstEntry(-ax, ay, az, -bx, by, bz);

            Assert.Equal(here, there);

            compared += here.HasValue ? 1 : 0;
        }

        Assert.True(compared > 500);
    }

    /// <summary>Asking where a segment meets a cut electrode allocates nothing.</summary>
    [Fact]
    public void MeetingACutElectrodeAllocatesNothing()
    {
        var cut = SlottedPlate(0.0) with
        {
            Holes = [Box("slot", -1, -5, -1, 1, 5, 1), Cylinder("bore", 0.5, -1, 1, centreX: 3)],
        };

        double Sweep()
        {
            var sum = 0.0;

            for (var n = 0; n < 2_000; n++)
            {
                var y = ((n % 80) - 40) * 0.1 * Mm;

                sum += cut.FirstEntry(-6 * Mm, y, 0.1 * Mm, 6 * Mm, y, 0.2 * Mm, 1e-12) ?? 0.0;
                sum += cut.SignedDistance(y, y, 0.0);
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

    /// <summary>With no hole an electrode answers exactly as it always did.</summary>
    [Fact]
    public void AnElectrodeWithNoHoleIsUnchanged()
    {
        var plain = Box("plate", -4, -4, -0.5, 4, 4, 0.5);
        var empty = plain with { Holes = [] };
        var random = new Random(99);

        for (var n = 0; n < 2_000; n++)
        {
            double Next() => ((random.NextDouble() * 12.0) - 6.0) * Mm;

            var (ax, ay, az) = (Next(), Next(), Next());
            var (bx, by, bz) = (Next(), Next(), Next());

            Assert.Equal(plain.SignedDistance(ax, ay, az), empty.SignedDistance(ax, ay, az));
            Assert.Equal(plain.FirstEntry(ax, ay, az, bx, by, bz), empty.FirstEntry(ax, ay, az, bx, by, bz));
        }
    }
}
