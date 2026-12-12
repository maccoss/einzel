using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A shape cut out of a cross-section electrode: where it is there is no metal, to every
/// consumer, through the two queries an electrode answers.
/// </summary>
/// <remarks>
/// <para>
/// The checks are against things the hole code has no part in. A slot through a plate is the
/// two plates it leaves, which are ordinary rectangles: the same points are metal, a segment
/// meets metal at the same fraction, and the two mesh to the same fixed nodes and the same
/// cut arms. A rod in a bored block is a coaxial line, whose potential is a logarithm
/// whatever shape the block is outside the bore.
/// </para>
/// <para>
/// The bore is the case an outline cannot write - metal all the way round a hole - and so
/// the one this exists for.
/// </para>
/// </remarks>
public sealed class PlaneElectrodeHoleTests(ITestOutputHelper output)
{
    private const double Mm = 1e-3;

    private static CompiledElectrode Rectangle(
        string name, double x0, double y0, double x1, double y1, double volts = 0.0) =>
        new()
        {
            Name = name,
            Shape = ElectrodeShape.Rectangle,
            MinX = x0 * Mm, MinY = y0 * Mm, MaxX = x1 * Mm, MaxY = y1 * Mm,
            Potential = volts,
        };

    private static CompiledElectrode Disc(string name, double x, double y, double radius, double volts = 0.0) =>
        new()
        {
            Name = name,
            Shape = ElectrodeShape.Disc,
            CentreX = x * Mm, CentreY = y * Mm, Radius = radius * Mm,
            Potential = volts,
        };

    /// <summary>A plate 8 mm by 1 mm with a 2 mm slot through its middle, carried past both faces.</summary>
    private static CompiledElectrode SlottedPlate(double volts, double slotHalfHeight = 1.0) =>
        Rectangle("plate", -4, -0.5, 4, 0.5, volts) with
        {
            Holes = [Rectangle("slot", -1, -slotHalfHeight, 1, slotHalfHeight)],
        };

    private static CompiledElectrode[] TwoPlates(double volts) =>
    [
        Rectangle("left", -4, -0.5, -1, 0.5, volts),
        Rectangle("right", 1, -0.5, 4, 0.5, volts),
    ];

    private static CompiledSolvedField Around(double halfWidth, double halfHeight, double cell, params CompiledElectrode[] electrodes) =>
        new()
        {
            MinX = -halfWidth * Mm, MinY = -halfHeight * Mm, MaxX = halfWidth * Mm, MaxY = halfHeight * Mm,
            CellSize = cell * Mm,
            Tolerance = 1e-12,
            Electrodes = electrodes,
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

    /// <summary>The same points are metal, and a segment meets metal at the same place.</summary>
    [Fact]
    public void ASlotThroughAPlateIsMetWhereTheTwoPlatesItLeavesAre()
    {
        var cut = SlottedPlate(100.0);
        var pair = TwoPlates(100.0);
        var random = new Random(20261211);

        double Next() => ((random.NextDouble() * 12.0) - 6.0) * Mm;

        var met = 0;
        var worst = 0.0;

        for (var n = 0; n < 20_000; n++)
        {
            var (ax, ay) = (Next(), Next() / 4.0);
            var (bx, by) = (Next(), Next() / 4.0);

            Assert.Equal(pair.Any(plate => plate.SignedDistance(ax, ay) < 0.0), cut.SignedDistance(ax, ay) < 0.0);
            Assert.Equal(pair.Any(plate => plate.Contains(ax, ay)), cut.Contains(ax, ay));

            var expected = Earliest(pair.Select(plate => plate.FirstEntry(ax, ay, bx, by)));
            var actual = cut.FirstEntry(ax, ay, bx, by);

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
    /// The two mesh alike: the same nodes fixed, the same arms cut at the same fractions,
    /// holding the same potentials.
    /// </summary>
    /// <remarks>
    /// Three ways round. Faces between lines of nodes, which is the ordinary case. Faces on
    /// lines of nodes, where which side a node or an arm is on is a rule and the hole has to
    /// keep the rule a rectangle's own face keeps. And a slot written to end exactly on the
    /// faces it opens through, on lines of nodes, where the mouth has to be open.
    /// </remarks>
    [Theory]
    [InlineData(6.0, 3.0, 1.0, false, "faces between lines of nodes")]
    [InlineData(8.0, 4.0, 1.0, true, "faces on lines of nodes")]
    [InlineData(8.0, 4.0, 0.5, true, "a flush slot, on lines of nodes")]
    public void ASlotThroughAPlateMeshesAsTheTwoPlatesItLeaves(
        double halfWidth, double halfHeight, double slotHalfHeight, bool onLines, string what)
    {
        var cut = Around(halfWidth, halfHeight, 0.25, SlottedPlate(100.0, slotHalfHeight));
        var pair = Around(halfWidth, halfHeight, 0.25, TwoPlates(100.0));

        var grid = GeometryBuilder.BuildGrid(cut);
        var mask = GeometryBuilder.BuildMask(cut, grid);
        var other = GeometryBuilder.BuildMask(pair, GeometryBuilder.BuildGrid(pair));

        // Node by node and arm by arm. An arm that ends on a fixed node is the same arm
        // whether it is recorded as cut there or not cut at all, and which of the two a
        // rounding gives is not a property of the geometry: so a fraction within a billionth
        // of the whole arm is the whole arm.
        var differing = 0;
        var cutArms = 0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                if (mask.IsFixed(i, j) != other.IsFixed(i, j))
                {
                    differing++;
                    output.WriteLine($"node ({grid.X(i) / Mm:G6}, {grid.Y(j) / Mm:G6}) mm: cut {mask.IsFixed(i, j)}, pair {other.IsFixed(i, j)}");
                    continue;
                }

                if (mask.IsFixed(i, j))
                {
                    Assert.Equal(other.ValueAt(i, j), mask.ValueAt(i, j));
                    continue;
                }

                foreach (var direction in Enum.GetValues<StencilDirection>())
                {
                    var (f, g) = (mask.Cuts?.Fraction(i, j, direction) ?? 1.0, other.Cuts?.Fraction(i, j, direction) ?? 1.0);

                    if (Math.Abs(f - g) > 1e-9)
                    {
                        differing++;
                        output.WriteLine($"arm from ({grid.X(i) / Mm:G6}, {grid.Y(j) / Mm:G6}) mm {direction}: cut {f:R}, pair {g:R}");
                    }
                    else if (f < 1.0 - 1e-9)
                    {
                        cutArms++;
                        Assert.Equal(other.Cuts!.Potential(i, j, direction), mask.Cuts!.Potential(i, j, direction));
                    }
                }
            }
        }

        Assert.Equal(0, differing);
        Assert.Equal(other.FixedCount, mask.FixedCount);

        // Off the lines of nodes nothing is decided by a rounding, and the two are the same
        // to the bit: the same operator, holding the same values in the same order.
        if (onLines)
        {
            output.WriteLine(
                $"{what}: {grid.CountX} x {grid.CountY} nodes at {grid.SpacingX / Mm:G4} mm, {mask.FixedCount} fixed, "
                + $"{cutArms} arms cut short of a node, the same in both");

            Assert.Equal(0.25 * Mm, grid.SpacingX, 15);
            return;
        }

        Assert.True(
            ((IReusableMask)mask).SameOperatorAs(other),
            $"{what}: the two meshes fix different nodes or cut an arm at a different fraction");

        var first = new double[mask.BoundaryLength];
        var second = new double[other.BoundaryLength];

        mask.ReadBoundary(first);
        other.ReadBoundary(second);

        output.WriteLine(
            $"{what}: {grid.CountX} x {grid.CountY} nodes at {grid.SpacingX / Mm:G4} mm, {mask.FixedCount} fixed, "
            + $"{mask.Cuts?.CutCount ?? 0} arms cut, the same in both");

        Assert.True(mask.FixedCount > 50, "too few nodes are fixed for the comparison to mean anything");
        Assert.Equal(second, first);
    }

    /// <summary>
    /// A rod in a bored block is a coaxial line: the potential between them is
    /// <c>V ln(b / r) / ln(b / a)</c>, whatever the block is outside its bore.
    /// </summary>
    /// <remarks>
    /// The block fills its solve, so everything outside the bore is metal and the only free
    /// space is the annulus. Nothing here can be written without a hole: an outline cannot
    /// close round one. The error is asked to fall with the mesh, which is what says the
    /// bore's wall is where it was written and not on the nearest line of nodes.
    /// </remarks>
    [Fact]
    public void ARodInABoredBlockHasTheCoaxialField()
    {
        const double rod = 2.0;
        const double bore = 8.0;
        const double applied = 100.0;

        var errors = new List<double>();

        foreach (var cell in new[] { 0.3, 0.15, 0.075 })
        {
            var solve = Around(
                9.6, 9.6, cell,
                Rectangle("block", -11, -11, 11, 11) with { Holes = [Disc("bore", 0, 0, bore)] },
                Disc("rod", 0, 0, rod, applied));

            var (field, report) = GeometryBuilder.Build(solve);
            var worst = 0.0;

            for (var k = 0; k < 360; k++)
            {
                var turn = 2.0 * k / 360.0;

                foreach (var r in new[] { 3.0, 4.0, 5.0, 6.0, 7.0 })
                {
                    var at = new Vec3(r * Mm * double.CosPi(turn), r * Mm * double.SinPi(turn), 0.0);
                    var exact = applied * Math.Log(bore / r) / Math.Log(bore / rod);

                    worst = Math.Max(worst, Math.Abs(field.PotentialAt(at) - exact));
                }
            }

            var grid = GeometryBuilder.BuildGrid(solve);

            output.WriteLine(
                $"{grid.CountX - 1} intervals ({grid.SpacingX / Mm:G4} mm): worst {worst:E2} V of {applied} over 1,800 points, "
                + $"{report.Cycles} cycles, converged {report.Converged}");

            Assert.True(report.Converged);
            Assert.Empty(report.Warnings);

            errors.Add(worst);
        }

        // Second order: a quarter each halving, and asked for at least a half.
        Assert.True(errors[1] < 0.5 * errors[0], $"{errors[0]:E2} to {errors[1]:E2} V");
        Assert.True(errors[2] < 0.5 * errors[1], $"{errors[1]:E2} to {errors[2]:E2} V");
        Assert.True(errors[2] < 0.02, $"{errors[2]:E2} V at the finest mesh");
    }

    /// <summary>
    /// A disc less a disc is a ring: the nodes in the hole are free, the nodes in the wall
    /// are the ring's, and inside a ring held at one potential the solved potential is that
    /// potential.
    /// </summary>
    [Fact]
    public void ADiscLessADiscIsARing()
    {
        var ring = Disc("ring", 0, 0, 6, 100.0) with { Holes = [Disc("bore", 0, 0, 3)] };
        var solve = Around(9.6, 9.6, 0.3, ring);

        var grid = GeometryBuilder.BuildGrid(solve);
        var mask = GeometryBuilder.BuildMask(solve, grid);

        var (free, wall) = (0, 0);

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                var r = Math.Sqrt((grid.X(i) * grid.X(i)) + (grid.Y(j) * grid.Y(j))) / Mm;

                if (r < 2.9)
                {
                    free++;
                    Assert.False(mask.IsFixed(i, j), $"a node {r:F2} mm from the middle, in the bore, is fixed");
                }
                else if (r is > 3.1 and < 5.9)
                {
                    wall++;
                    Assert.True(mask.IsFixed(i, j), $"a node {r:F2} mm from the middle, in the wall, is free");
                    Assert.Equal(100.0, mask.ValueAt(i, j));
                }
            }
        }

        var (field, report) = GeometryBuilder.Build(solve);
        var inside = field.PotentialAt(new Vec3(0.4 * Mm, -0.7 * Mm, 0.0));
        var outside = field.PotentialAt(new Vec3(8.0 * Mm, 0.0, 0.0));

        output.WriteLine($"{free} nodes free in the bore, {wall} fixed in the wall; {inside:F6} V inside the ring, {outside:F2} V outside it");

        Assert.True(free > 200 && wall > 500);
        Assert.True(report.Converged);
        Assert.Equal(100.0, inside, 6);
        Assert.InRange(outside, 5.0, 80.0);
    }

    /// <summary>A polygon is cut as a rectangle is: the nodes in its hole are free.</summary>
    [Fact]
    public void APolygonMayBeCut()
    {
        var square = new CompiledElectrode
        {
            Name = "block",
            Shape = ElectrodeShape.Polygon,
            Vertices = [(-7 * Mm, -7 * Mm), (7 * Mm, -7 * Mm), (7 * Mm, 7 * Mm), (-7 * Mm, 7 * Mm)],
            MinX = -7 * Mm, MinY = -7 * Mm, MaxX = 7 * Mm, MaxY = 7 * Mm,
            Potential = 100.0,
            Holes = [Disc("bore", 0, 0, 4)],
        };

        var typed = Rectangle("block", -7, -7, 7, 7, 100.0) with { Holes = [Disc("bore", 0, 0, 4)] };

        var asPolygon = Around(9.6, 9.6, 0.3, square);
        var asRectangle = Around(9.6, 9.6, 0.3, typed);

        var grid = GeometryBuilder.BuildGrid(asPolygon);
        var mask = GeometryBuilder.BuildMask(asPolygon, grid);
        var other = GeometryBuilder.BuildMask(asRectangle, grid);

        var free = 0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                Assert.Equal(other.IsFixed(i, j), mask.IsFixed(i, j));

                var r = Math.Sqrt((grid.X(i) * grid.X(i)) + (grid.Y(j) * grid.Y(j))) / Mm;

                if (r < 3.9)
                {
                    free++;
                    Assert.False(mask.IsFixed(i, j));
                }
            }
        }

        Assert.True(free > 400, $"{free} nodes in the bore");
        Assert.Equal(other.FixedCount, mask.FixedCount);

        var (field, _) = GeometryBuilder.Build(asPolygon);
        var (reference, _) = GeometryBuilder.Build(asRectangle);
        var apart = 0.0;

        for (var k = 0; k < 200; k++)
        {
            var at = new Vec3(3.5 * Mm * double.CosPi(k / 100.0), 3.5 * Mm * double.SinPi(k / 100.0), 0.0);

            apart = Math.Max(apart, Math.Abs(field.PotentialAt(at) - reference.PotentialAt(at)));
        }

        output.WriteLine($"{free} nodes free in the bore; the polygon's field and the rectangle's differ by at most {apart:E2} V of 100");

        Assert.True(apart < 1e-6, $"{apart:E2} V");
    }

    /// <summary>
    /// In an axisymmetric solve a hole is turned round the axis with its electrode: a
    /// rectangle cut from a tube's wall is a groove, and meshes as the three rings it leaves.
    /// </summary>
    [Fact]
    public void AGrooveInATubeMeshesAsTheRingsItLeaves()
    {
        static CompiledSolvedField Tube(params CompiledElectrode[] electrodes) =>
            new()
            {
                MinX = 0.0, MinY = 0.0, MaxX = 12 * Mm, MaxY = 8 * Mm,
                CellSize = 0.3 * Mm,
                Symmetry = SolveSymmetry.Cylindrical,
                Tolerance = 1e-12,
                Electrodes = electrodes,
            };

        // A tube from 3 to 6 mm of radius, 1 to 11 mm along the axis, with a groove 2 mm long
        // cut 1.5 mm into its bore.
        var grooved = Tube(Rectangle("tube", 1, 3, 11, 6, 100.0) with { Holes = [Rectangle("groove", 5, 2, 7, 4.5)] });

        var rings = Tube(
            Rectangle("left", 1, 3, 5, 6, 100.0),
            Rectangle("right", 7, 3, 11, 6, 100.0),
            Rectangle("back", 5, 4.5, 7, 6, 100.0));

        var grid = GeometryBuilder.BuildGrid(grooved);
        var mask = GeometryBuilder.BuildMask(grooved, grid);
        var other = GeometryBuilder.BuildMask(rings, GeometryBuilder.BuildGrid(rings));

        Assert.True(((IReusableMask)mask).SameOperatorAs(other), "the two meshes differ");

        var first = new double[mask.BoundaryLength];
        var second = new double[other.BoundaryLength];

        mask.ReadBoundary(first);
        other.ReadBoundary(second);

        Assert.Equal(second, first);

        var (field, report) = GeometryBuilder.Build(grooved);
        var (reference, _) = GeometryBuilder.Build(rings);

        var inGroove = field.PotentialAt(new Vec3(6 * Mm, 3.5 * Mm, 0.0));
        var same = reference.PotentialAt(new Vec3(6 * Mm, 3.5 * Mm, 0.0));

        output.WriteLine(
            $"{grid.CountX} x {grid.CountY} nodes, {mask.FixedCount} fixed, {mask.Cuts?.CutCount ?? 0} arms cut; "
            + $"{inGroove:F6} V in the groove against {same:F6} ({report.Cycles} cycles)");

        Assert.True(mask.Cuts is { CutCount: > 20 });
        Assert.Equal(same, inGroove);
        Assert.InRange(inGroove, 60.0, 100.0);
    }

    /// <summary>
    /// The distance is positive in a hole and outside, negative in the metal, and never more
    /// than the distance to the nearest metal.
    /// </summary>
    [Fact]
    public void TheDistanceIsPositiveInAHoleAndNeverMoreThanTheTruth()
    {
        var bored = Rectangle("block", -10, -10, 10, 10) with { Holes = [Disc("bore", 0, 0, 8)] };

        // In a bore the nearest metal is the wall, and the distance is exactly that.
        Assert.Equal(8.0 * Mm, bored.SignedDistance(0.0, 0.0), 15);
        Assert.Equal(3.0 * Mm, bored.SignedDistance(5.0 * Mm, 0.0), 15);
        Assert.True(bored.SignedDistance(9.0 * Mm, 0.0) < 0.0);
        Assert.True(bored.SignedDistance(12.0 * Mm, 0.0) > 0.0);

        // In the slot of a plate, off the plate's own face, the nearest metal is a corner
        // and what is reported is less: a circle of the reported radius holds no metal.
        var cut = SlottedPlate(0.0);
        var pair = TwoPlates(0.0);
        var random = new Random(7);
        var asked = 0;

        for (var n = 0; n < 4_000; n++)
        {
            var (x, y) = (((random.NextDouble() * 12.0) - 6.0) * Mm, ((random.NextDouble() * 4.0) - 2.0) * Mm);
            var reported = cut.SignedDistance(x, y);

            if (reported <= 0.0)
            {
                continue;
            }

            asked++;

            for (var k = 0; k < 64; k++)
            {
                var (px, py) = (x + (0.999 * reported * double.CosPi(k / 32.0)), y + (0.999 * reported * double.SinPi(k / 32.0)));

                Assert.DoesNotContain(pair, plate => plate.SignedDistance(px, py) < 0.0);
            }
        }

        Assert.True(asked > 1_000);
    }

    /// <summary>A segment through a slot that ends on the faces it opens through meets nothing.</summary>
    [Fact]
    public void ASegmentThroughAFlushSlotMeetsNothing()
    {
        var flush = SlottedPlate(0.0, slotHalfHeight: 0.5);

        Assert.Null(flush.FirstEntry(0.0, -2 * Mm, 0.0, 2 * Mm));
        Assert.Null(flush.FirstEntry(0.5 * Mm, -2 * Mm, 0.5 * Mm, 2 * Mm));
        Assert.Null(flush.FirstEntry(0.5 * Mm, -2 * Mm, 0.5 * Mm, 2 * Mm, 1e-12));

        // Beside the slot the plate is met on its lower face, three eighths of the way.
        Assert.Equal(0.375, flush.FirstEntry(2 * Mm, -2 * Mm, 2 * Mm, 2 * Mm)!.Value, 12);

        // Along the plate's middle from inside the left half: metal at once, and from the
        // slot's middle the far wall, a third of the way to x = 3 mm.
        Assert.Equal(0.0, flush.FirstEntry(-2 * Mm, 0.0, 3 * Mm, 0.0)!.Value, 12);
        Assert.Equal(1.0 / 3.0, flush.FirstEntry(0.0, 0.0, 3 * Mm, 0.0)!.Value, 9);

        // The mouth is open and the wall is metal, to a node on either.
        Assert.False(flush.Contains(0.0, 0.5 * Mm, 1e-12));
        Assert.True(flush.Contains(1.0 * Mm, 0.0, 1e-12));
        Assert.True(flush.Contains(2.0 * Mm, 0.5 * Mm, 1e-12));
    }

    /// <summary>
    /// A segment lying along a hole's wall, inside the plate, is in the metal: the side a
    /// node on a face is given, whichever way the wall rounds.
    /// </summary>
    [Fact]
    public void ASegmentAlongAHolesWallIsInTheMetal()
    {
        const double slack = 1e-12;

        foreach (var cut in new[] { SlottedPlate(0.0), SlottedPlate(0.0, slotHalfHeight: 0.5) })
        {
            foreach (var nudge in new[] { -1e-15, 0.0, 1e-15 })
            {
                var x = (1.0 * Mm) + nudge;

                // Along the wall, wholly inside the plate: metal at once.
                Assert.Equal(0.0, cut.FirstEntry(x, -0.4 * Mm, x, 0.4 * Mm, slack));
                Assert.True(cut.Contains(x, 0.0, slack));

                // And a hair into the slot from the wall it is open all the way through.
                Assert.Null(cut.FirstEntry(x - (1e-6 * Mm), -2 * Mm, x - (1e-6 * Mm), 2 * Mm, slack));
            }
        }

        // An arm lying in the plate's face across the mouth of a flush slot is in the open:
        // it meets nothing between the slot's walls, and from the middle of the mouth it
        // meets the metal at the slot's edge, half way to x = 2 mm.
        var flush = SlottedPlate(0.0, slotHalfHeight: 0.5);

        foreach (var nudge in new[] { -1e-15, 0.0, 1e-15 })
        {
            var y = (0.5 * Mm) + nudge;

            Assert.Null(flush.FirstEntry(-0.5 * Mm, y, 0.5 * Mm, y, slack));
            Assert.Equal(0.5, flush.FirstEntry(0.0, y, 2 * Mm, y, slack)!.Value, 9);
        }
    }

    /// <summary>A hole narrower than the electrode is the feature a mesh has to hold.</summary>
    [Fact]
    public void ASmallHoleIsTheSmallestFeature()
    {
        var plate = Rectangle("plate", -4, -2, 4, 2);

        Assert.Equal(2.0 * Mm, plate.CharacteristicSize, 15);
        Assert.Equal(0.3 * Mm, (plate with { Holes = [Disc("bore", 0, 0, 0.3)] }).CharacteristicSize, 15);
        Assert.Equal(2.0 * Mm, (plate with { Holes = [Disc("bore", 0, 0, 3)] }).CharacteristicSize, 15);
    }

    /// <summary>The queries a mesh and a flight make allocate nothing.</summary>
    [Fact]
    public void MeetingACutElectrodeAllocatesNothing()
    {
        var cut = SlottedPlate(0.0) with
        {
            Holes = [Rectangle("slot", -1, -1, 1, 1), Disc("bore", 3, 0, 0.3)],
        };

        double Sweep()
        {
            var sum = 0.0;

            for (var n = 0; n < 2_000; n++)
            {
                var y = ((n % 80) - 40) * 0.02 * Mm;

                sum += cut.FirstEntry(-6 * Mm, y, 6 * Mm, y, 1e-12) ?? 0.0;
                sum += cut.SignedDistance(y, y);
                sum += cut.Contains(y, y, 1e-12) ? 1.0 : 0.0;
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

    /// <summary>With no hole every query answers as it did, to the bit.</summary>
    [Fact]
    public void AnElectrodeWithNoHoleIsUnchanged()
    {
        var shapes = new[]
        {
            Rectangle("plate", -4, -0.5, 4, 0.5),
            Disc("rod", 1, 0.5, 2),
            new CompiledElectrode
            {
                Name = "wedge",
                Shape = ElectrodeShape.Polygon,
                Vertices = [(-3 * Mm, -1 * Mm), (3 * Mm, -1 * Mm), (0.0, 2 * Mm)],
                MinX = -3 * Mm, MinY = -1 * Mm, MaxX = 3 * Mm, MaxY = 2 * Mm,
            },
        };

        var random = new Random(99);

        foreach (var plain in shapes)
        {
            // A hole far from everything asked about takes the path holes take and changes nothing.
            var far = plain with { Holes = [Disc("far", 500, 500, 1)] };
            var compared = 0;

            for (var n = 0; n < 2_000; n++)
            {
                double Next() => ((random.NextDouble() * 12.0) - 6.0) * Mm;

                var (ax, ay) = (Next(), Next());
                var (bx, by) = (Next(), Next());

                Assert.Equal(plain.SignedDistance(ax, ay), far.SignedDistance(ax, ay));
                Assert.Equal(plain.Contains(ax, ay), far.Contains(ax, ay));

                var here = plain.FirstEntry(ax, ay, bx, by);

                Assert.Equal(here, far.FirstEntry(ax, ay, bx, by));

                compared += here.HasValue ? 1 : 0;
            }

            Assert.True(compared > 300, $"{plain.Name}: only {compared} segments met it");
        }
    }
}
