using Einzel.Core.Model;
using Einzel.Fields.Solved;

namespace Einzel.Fields.Tests;

/// <summary>
/// What the face slack must not do: move a crossing it was not written for. Each case is a
/// segment meeting a conductor at a fraction fixed by arithmetic - where a straight line crosses
/// a row, or where a vertex sits along it - with a face within the slack of the segment's line
/// that the slack could mistake for a crossing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Three ways a widened comparison moved an entry, all found in review.</b> An interval
/// between crossings decided at its midpoint called a segment grazing a side "in it" from
/// where the segment began, so a free node was given an entry of zero and its real cut was
/// discarded. The widened span of a polygon edge accepted where the edge's <i>line</i> crosses
/// the segment, which for an edge nearly along the segment is up to a cell from the vertex the
/// widening was for: before a corner the segment has not reached, or on an arm that never
/// reaches the conductor. And the warning for a face just off a plane of nodes looked only
/// beside a link floored at the minimum fraction, which a strip thinner than a cell lying beside
/// a line of nodes does not have.
/// </para>
/// </remarks>
public sealed class FaceSlackEntryTests
{
    private const double Millimeter = 1e-3;

    /// <summary>
    /// A prism whose side runs at 2.5e-9 to an arm along y = 0, crossing it at x = 0.6 mm: the
    /// arm from x = 0 to 1 mm enters at 0.6 of its length, and starts 1.5e-12 m off the side,
    /// outside a slack of 1e-12 m.
    /// </summary>
    [Fact]
    public void APrismSideGrazedFromOutsideTheSlackIsEnteredWhereItIsCrossed()
    {
        static double Line(double x) => 1.5e-12 - (2.5e-9 * x);

        var prism = new CompiledElectrode3D
        {
            Name = "prism", Shape = Electrode3DShape.Prism, Potential = 1.0, Axis = CylinderAxis.Z,
            Lower = -Millimeter, Upper = Millimeter,
            Vertices =
            [
                (-Millimeter, Line(-Millimeter)), (2 * Millimeter, Line(2 * Millimeter)),
                (2 * Millimeter, Millimeter), (-Millimeter, Millimeter),
            ],
        };

        foreach (var slack in new[] { 0.0, 1e-12 })
        {
            var entry = prism.FirstEntry(0.0, 0.0, 0.0, Millimeter, 0.0, 0.0, slack);

            Assert.NotNull(entry);
            Assert.Equal(1.5e-12 / 2.5e-9 / Millimeter, entry.Value, 9);
        }
    }

    /// <summary>
    /// The same graze on a revolved outline: a cone whose face falls 2.5e-9 per unit radius,
    /// crossing the plane z = 0 at 0.6 mm along an arm that starts 1.5e-12 m off it.
    /// </summary>
    [Fact]
    public void ARevolvedFaceGrazedFromOutsideTheSlackIsEnteredWhereItIsCrossed()
    {
        const double start = 5 * Millimeter;

        static double Face(double r) => 1.5e-12 - (2.5e-9 * (r - start));

        var revolve = new CompiledElectrode3D
        {
            Name = "revolve", Shape = Electrode3DShape.Revolve, Potential = 1.0, Axis = CylinderAxis.Z,
            Vertices =
            [
                (start - Millimeter, Face(start - Millimeter)), (start + (2 * Millimeter), Face(start + (2 * Millimeter))),
                (start + (2 * Millimeter), Millimeter), (start - Millimeter, Millimeter),
            ],
            FromHalfTurns = 0.0, ToHalfTurns = 2.0,
        };

        foreach (var slack in new[] { 0.0, 1e-12 })
        {
            var entry = revolve.FirstEntry(start, 0.0, 0.0, start + Millimeter, 0.0, 0.0, slack);

            Assert.NotNull(entry);
            Assert.Equal(0.6, entry.Value, 6);
        }
    }

    /// <summary>
    /// A polygon whose top edge leaves a vertex 1e-13 m below the arm and falls 1e-9 per unit
    /// length: within a slack of 1e-12 m at the vertex, at x = 0.3 mm, so the arm enters there.
    /// The edge's line crosses the arm 0.1 mm earlier, where there is no conductor.
    /// </summary>
    [Fact]
    public void APolygonVertexWithinTheSlackIsEnteredAtTheVertexNotWhereItsEdgeExtends()
    {
        var polygon = new CompiledElectrode
        {
            Name = "polygon", Shape = ElectrodeShape.Polygon, Potential = 1.0,
            Vertices =
            [
                (0.3 * Millimeter, -1e-13), (5.6 * Millimeter, -5.4e-12),
                (5.6 * Millimeter, -Millimeter), (0.3 * Millimeter, -Millimeter),
            ],
            MinX = 0.3 * Millimeter, MaxX = 5.6 * Millimeter, MinY = -Millimeter, MaxY = -1e-13,
        };

        var entry = polygon.FirstEntry(0.0, 0.0, Millimeter, 0.0, 1e-12);

        Assert.NotNull(entry);
        Assert.Equal(0.3, entry.Value, 9);
    }

    /// <summary>
    /// A polygon whose nearest vertex is 1.2 cells along the arm's line and half a thousandth
    /// of a cell off it, with an edge rising at a thousandth: within a slack of a thousandth of
    /// a cell, the edge's line crosses the arm at 0.7, and the conductor is nowhere on the arm.
    /// </summary>
    [Fact]
    public void APolygonEdgeExtendedOntoAnArmItNeverReachesIsNotACrossing()
    {
        const double h = Millimeter;

        var polygon = new CompiledElectrode
        {
            Name = "polygon", Shape = ElectrodeShape.Polygon, Potential = 1.0,
            Vertices = [(1.2 * h, 0.0005 * h), (11.2 * h, 0.0105 * h), (11.2 * h, 5 * h), (1.2 * h, 5 * h)],
            MinX = 1.2 * h, MaxX = 11.2 * h, MinY = 0.0005 * h, MaxY = 5 * h,
        };

        Assert.Null(polygon.FirstEntry(0.0, 0.0, h, 0.0, 1e-3 * h));

        // The control: the same arm carried on to the vertex enters there.
        var longer = polygon.FirstEntry(0.0, 0.0, 2 * h, 0.0, 1e-3 * h);

        Assert.NotNull(longer);
        Assert.Equal(0.6, longer.Value, 9);
    }

    /// <summary>
    /// A strip a third of a cell wide, a millionth of a cell beside a column of nodes, with no
    /// node anywhere near it and no link floored: the arm along the column passes it from each
    /// end, and moving the strip onto the column cuts both.
    /// </summary>
    [Fact]
    public void AStripThinnerThanACellBesideAColumnIsWarnedOf()
    {
        var frame = new CompiledSolvedField
        {
            MinX = -0.0075, MinY = -0.0075, MaxX = 0.0085, MaxY = 0.0085,
            CellSize = Millimeter, Tolerance = 1e-12, Electrodes = [],
        };
        var grid = GeometryBuilder.BuildGrid(frame);
        var h = grid.SpacingX;

        CompiledSolvedField Strip(double cells) => frame with
        {
            Electrodes =
            [
                new CompiledElectrode
                {
                    Name = "strip", Shape = ElectrodeShape.Rectangle, Potential = 100.0,
                    MinX = grid.X(10) + (cells * h), MaxX = grid.X(12) + (0.4 * h),
                    MinY = grid.Y(10) + (0.3 * h), MaxY = grid.Y(10) + (0.6 * h),
                },
            ],
        };

        var beside = Strip(1e-6);
        var mask = GeometryBuilder.BuildMask(beside, grid);

        // Nothing floored: the precondition the search used to require is absent.
        Assert.True(mask.Cuts!.SmallestFraction > CutLinks.MinimumFraction);

        var found = FaceBesideNodePlane.Find(beside, grid, mask);

        Assert.NotNull(found);
        Assert.Equal("strip", found.Electrode);
        Assert.Equal(2, found.Arms);
        Assert.Equal(1e-6, found.OffsetCells, 9);

        // On the column, the arm is cut 0.3 from below and 0.4 from above: the step.
        var on = GeometryBuilder.BuildMask(Strip(0.0), grid);

        Assert.Equal(0.3, on.Cuts!.Fraction(10, 10, StencilDirection.North), 9);
        Assert.Equal(0.4, on.Cuts.Fraction(10, 11, StencilDirection.South), 9);
        Assert.Null(FaceBesideNodePlane.Find(Strip(0.0), grid, on));

        // Clear of the band, quiet.
        Assert.Null(FaceBesideNodePlane.Find(Strip(1e-2), grid, GeometryBuilder.BuildMask(Strip(1e-2), grid)));
    }

    /// <summary>The volume half: a box thinner than a cell, a millionth of a cell beside a plane of nodes.</summary>
    [Fact]
    public void ABoxThinnerThanACellBesideAPlaneIsWarnedOf()
    {
        var empty = new Geometry3D(-0.0075, -0.0075, -0.0075, 0.0085, 0.0085, 0.0085, Millimeter, [], 1e-10);
        var grid = GeometryBuilder3D.BuildGrid(empty);
        var h = grid.SpacingX;

        Geometry3D Thin(double cells) => new(
            -0.0075, -0.0075, -0.0075, 0.0085, 0.0085, 0.0085, Millimeter,
            [
                new CompiledElectrode3D
                {
                    Name = "thin", Shape = Electrode3DShape.Box, Potential = 100.0,
                    MinX = grid.X(10) + (cells * h), MaxX = grid.X(12) + (0.4 * h),
                    MinY = grid.Y(10) + (0.3 * h), MaxY = grid.Y(10) + (0.6 * h),
                    MinZ = grid.Z(10) - (0.5 * h), MaxZ = grid.Z(10) + (0.5 * h),
                },
            ],
            1e-10);

        DirichletMask3D Mask(Geometry3D geometry) => GeometryBuilder3D.BuildMask(geometry, grid);

        var beside = Thin(1e-6);
        var mask = Mask(beside);

        Assert.True(mask.Cuts!.SmallestFraction > CutLinks3D.MinimumFraction);

        var found = FaceBesideNodePlane.Find(beside, grid, mask);

        Assert.NotNull(found);
        Assert.Equal("thin", found.Electrode);
        Assert.Equal(2, found.Arms);
        Assert.Equal(1e-6, found.OffsetCells, 9);

        var on = Mask(Thin(0.0));

        Assert.Equal(0.3, on.Cuts!.Fraction(10, 10, 10, Arm3D.North, out _), 9);
        Assert.Null(FaceBesideNodePlane.Find(Thin(0.0), grid, on));
        Assert.Null(FaceBesideNodePlane.Find(Thin(1e-2), grid, Mask(Thin(1e-2))));
    }
}
