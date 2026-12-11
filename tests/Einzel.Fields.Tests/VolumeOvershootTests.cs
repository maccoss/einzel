using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;

using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// How far the interpolated potential stands above what a conductor holds, scanned densely:
/// beside the edges of a body in a volume, where a conductor meets a grounded wall, and round
/// a square in a plane for comparison.
/// </summary>
/// <remarks>
/// <para>
/// The potential outside a conductor is nowhere above what the conductor holds. A cubic
/// through nodes is, a little, and the volume's test of that
/// (<c>RoundEdgesAndRimsTheFieldIsContinuousAndWithinWhatIsApplied</c>) samples three lines a
/// cell and no nearer the surface than a twentieth of a cell: it reads half a percent at most.
/// Five points a cell each way, as near the surface as they fall, read <b>four percent beside
/// the edges of a cube, at 32 intervals and at 64</b>, and ten percent beside a round post
/// where it meets a grounded wall. The same scan round a square in a plane reads a fifth of a
/// percent.
/// </para>
/// <para>
/// It is within about a third of a cell of the surface and a cell of an edge, so an ion there
/// is about to strike; the interpolant with no continuation reads three percent <em>low</em>
/// at the same points, so the volume's continuation has not made the size of the error there
/// worse, and it has not made it better. Two rules that removed it in a plane were tried in
/// the volume and are not kept: asking every line a node is offered whether it is at a corner
/// took the rod from 4.1 to 1.9 percent and left the cube at 3.3, and took the field a tenth
/// of a cell from a sphere four cells in radius from 6 percent out to 87; leaving a free node
/// out of its line where the surface is within half a cell of it as well, in place of a
/// quarter, put the field beside a sphere eight cells in radius 27 percent out.
/// </para>
/// <para>
/// These tests hold the measurement and not a requirement. Each bound has a floor as well as
/// a ceiling: when the volume's interpolant is repaired beside an edge the floor fails, and
/// the bound the repair reaches replaces it.
/// </para>
/// </remarks>
public sealed class VolumeOvershootTests(ITestOutputHelper output)
{
    private const double Applied = 1000.0;
    private const double Half = 0.01;

    private static CompiledElectrode3D Body(string kind, double cell) => kind switch
    {
        "rod" => new CompiledElectrode3D
        {
            Name = kind, Shape = Electrode3DShape.Cylinder, Axis = CylinderAxis.Z, Radius = 0.00213,
            Lower = -0.0047, Upper = 0.0044, CentreX = 0.0003, CentreY = -0.0002, Potential = Applied,
        },
        "cube" => new CompiledElectrode3D
        {
            Name = kind, Shape = Electrode3DShape.Box,
            MinX = -0.0040, MaxX = 0.0042, MinY = -0.0043, MaxY = 0.0039, MinZ = -0.00517, MaxZ = 0.00543, Potential = Applied,
        },
        "cube on planes of nodes" => new CompiledElectrode3D
        {
            Name = kind, Shape = Electrode3DShape.Box,
            MinX = -0.005, MaxX = 0.005, MinY = -0.005, MaxY = 0.005, MinZ = -0.005, MaxZ = 0.005, Potential = Applied,
        },

        // Standing on the grounded +y face and carried a cell past it, as a conductor that
        // meets a grounded face is advised to be written.
        "round post on a wall" => new CompiledElectrode3D
        {
            Name = kind, Shape = Electrode3DShape.Cylinder, Axis = CylinderAxis.Y, Radius = 0.00213,
            Lower = 0.00313, Upper = Half + cell, CentreX = 0.0003, CentreZ = -0.0002, Potential = Applied,
        },
        "square post on a wall" => new CompiledElectrode3D
        {
            Name = kind, Shape = Electrode3DShape.Box,
            MinX = -0.0020, MaxX = 0.0022, MinY = 0.00313, MaxY = Half + cell, MinZ = -0.0023, MaxZ = 0.0019, Potential = Applied,
        },
        _ => throw new ArgumentException(kind),
    };

    /// <summary>
    /// The highest potential read in free space within three cells of the body and more than
    /// a cell from every wall, five points a cell each way.
    /// </summary>
    private static (double Highest, Vec3 AtCells, double DistanceCells) Highest(string kind, int intervals)
    {
        var cell = 2.0 * Half / intervals;
        var body = Body(kind, cell);
        var (field, report) = GeometryBuilder3D.Build(new Geometry3D(-Half, -Half, -Half, Half, Half, Half, cell, [body], 1e-10));

        Assert.True(report.Converged, $"the {kind} did not converge at {intervals} intervals");

        var grid = field.Grid;
        var h = grid.SpacingX;
        var highest = double.NegativeInfinity;
        Vec3 where = default;

        const int Per = 5;

        for (var k = 0; k < (grid.CountZ - 1) * Per; k++)
        {
            var z = grid.Z(0) + ((k + 0.37) * h / Per);

            for (var j = 0; j < (grid.CountY - 1) * Per; j++)
            {
                var y = grid.Y(0) + ((j + 0.41) * h / Per);

                for (var i = 0; i < (grid.CountX - 1) * Per; i++)
                {
                    var x = grid.X(0) + ((i + 0.43) * h / Per);
                    var distance = body.SignedDistance(x, y, z);

                    if (distance <= 0.0 || distance > 3.0 * h
                        || Half - Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) < h)
                    {
                        continue;
                    }

                    var at = new Vec3(x, y, z);
                    var potential = field.PotentialAt(in at);

                    if (potential > highest)
                    {
                        highest = potential;
                        where = at;
                    }
                }
            }
        }

        return (highest, new Vec3(where.X / h, where.Y / h, where.Z / h), body.SignedDistance(where.X, where.Y, where.Z) / h);
    }

    /// <summary>Beside the edges of a body the dense scan reads percents above what is applied, and a finer mesh does not lower it.</summary>
    [Theory]
    [InlineData("cube", 32, 1.030, 1.055)]
    [InlineData("cube", 64, 1.030, 1.055)]
    [InlineData("cube on planes of nodes", 32, 1.020, 1.045)]
    [InlineData("rod", 32, 1.030, 1.055)]
    public void BesideAnEdgeTheInterpolantStandsAboveWhatIsApplied(string kind, int intervals, double floor, double ceiling)
    {
        var (highest, at, distance) = Highest(kind, intervals);

        output.WriteLine(
            $"{kind} at {intervals} intervals: reads up to {highest:F1} V of {Applied:F0}, "
            + $"at ({at.X:F2}, {at.Y:F2}, {at.Z:F2}) cells, {distance:F3} of a cell from the surface");

        Assert.True(highest < ceiling * Applied, $"the interpolant reads {highest:F1} V beside a {kind} held at {Applied:F0}: worse than measured");
        Assert.True(
            highest > floor * Applied,
            $"the interpolant reads {highest:F1} V beside a {kind}: better than the {(floor - 1.0) * 100.0:F1} percent this test holds as "
            + "measured, so the volume's interpolant has been repaired beside an edge and this bound is to be replaced by the one it reaches");
        Assert.True(distance < 0.5, $"the highest reading is {distance:F2} cells from the surface, and was within a tenth of one");
    }

    /// <summary>
    /// Where a conductor meets a grounded wall the potential steps, and more than a cell from
    /// the wall the interpolant still reads a tenth above the conductor beside a round post.
    /// </summary>
    [Theory]
    [InlineData("round post on a wall", 32, 1.07, 1.13)]
    [InlineData("round post on a wall", 64, 1.07, 1.13)]
    [InlineData("square post on a wall", 32, 1.05, 1.10)]
    public void WhereAConductorMeetsAGroundedWallItStandsFurtherAbove(string kind, int intervals, double floor, double ceiling)
    {
        var (highest, at, distance) = Highest(kind, intervals);
        var fromWall = (intervals / 2.0) - at.Y;

        output.WriteLine(
            $"{kind} at {intervals} intervals: reads up to {highest:F1} V of {Applied:F0}, {fromWall:F2} cells from the wall "
            + $"and {distance:F3} of a cell from the post");

        Assert.True(highest < ceiling * Applied, $"the interpolant reads {highest:F1} V beside a {kind}: worse than measured");
        Assert.True(
            highest > floor * Applied,
            $"the interpolant reads {highest:F1} V beside a {kind}: better than measured, so this bound is to be replaced");
        Assert.True(fromWall > 1.0 && fromWall < 2.5, $"the highest reading is {fromWall:F2} cells from the wall");
    }

    /// <summary>The same scan round a square in a plane, where the continuation holds it to half a percent.</summary>
    [Theory]
    [InlineData(20.3, 14.4, 64, 1.004)]
    [InlineData(20.0, 14.0, 64, 1.006)]
    [InlineData(20.3, 14.4, 128, 1.001)]
    public void RoundASquareInAPlaneItStaysWithinHalfAPercent(double startX, double startY, int intervals, double ceiling)
    {
        var cell = 0.04 / 64;
        var body = new CompiledElectrode
        {
            Name = "body", Shape = ElectrodeShape.Rectangle,
            MinX = startX * cell, MaxX = (startX + 9.4) * cell,
            MinY = startY * cell, MaxY = (startY + 9.4) * cell,
            Potential = Applied,
        };

        var solve = new CompiledSolvedField
        {
            MinX = 0.0, MinY = 0.0, MaxX = 0.04, MaxY = 0.04, CellSize = 0.04 / intervals, Tolerance = 1e-12, Electrodes = [body],
        };

        var grid = GeometryBuilder.BuildGrid(solve);
        var field = GeometryBuilder.Build(solve).Field;
        var h = grid.SpacingX;
        var highest = double.NegativeInfinity;

        for (var j = 0; j < (grid.CountY - 1) * 7; j++)
        {
            var y = (j + 0.41) * h / 7;

            for (var i = 0; i < (grid.CountX - 1) * 7; i++)
            {
                var x = (i + 0.43) * h / 7;
                var distance = body.SignedDistance(x, y);

                if (distance > 0.0 && distance <= 3.0 * h)
                {
                    highest = Math.Max(highest, field.PotentialAt(new Vec3(x, y, 0.0)));
                }
            }
        }

        output.WriteLine($"a square from ({startX}, {startY}) cells at {intervals} intervals: reads up to {highest:F2} V of {Applied:F0}");

        Assert.True(highest < ceiling * Applied, $"the plane's interpolant reads {highest:F2} V beside a square held at {Applied:F0}");
    }
}
