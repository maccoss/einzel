using System.Globalization;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A conductor's planar face lying on a plane of mesh nodes is one mesh whichever way its
/// arithmetic rounds, and that mesh is the limit from the conductor's side of the plane.
/// </summary>
/// <remarks>
/// <para>
/// <b>What was wrong.</b> A stencil arm lying in the plane of a face either ends at the
/// conductor's side face or runs past it to a node a cell away, and which was decided by an
/// exact comparison of the arm's constant coordinate with the face's - the last bit of an
/// expression against <c>origin + index * spacing</c>. The raster asked the same question with
/// a different expression, the rounding of a quotient. So a face written on a row of nodes was
/// one of two meshes, differing by volts, with nothing to say which.
/// </para>
/// <para>
/// <b>What is asserted, and against what.</b> Nothing here is a number this engine produced
/// and then had written down. The masks either side of a rounding are compared bit for bit;
/// the cut an arm in the plane must carry is the declared distance to the side face, which is
/// arithmetic; the on-plane potential is compared with the potentials a millionth and a
/// ten-thousandth of a cell inside the conductor's side, where the slope between them is what
/// an honest continuous function is allowed to move; and which of the two limits is the better
/// one is settled against a mesh sixteen times finer.
/// </para>
/// <para>
/// <b>What is not claimed, and is asserted as not claimed.</b> The field still steps as a face
/// leaves a plane of nodes on the side away from the conductor. That is a property of cut
/// links on axis-aligned arms - an arm from beyond the face's edge crosses nothing once the
/// plane is outside the metal - and no tolerance removes it. The last test pins the step and
/// the warning that now marks the band beside it, so that neither goes unnoticed.
/// </para>
/// </remarks>
public sealed class FaceOnNodePlaneTests(ITestOutputHelper output)
{
    private const double Applied = 100.0;

    /// <summary>The offsets, in cells, that are a rounding and nothing more.</summary>
    private static readonly double[] Roundings = [-1e-10, -1e-12, 1e-12, 1e-10];

    /// <summary>How far a cut fraction may move between two geometries a rounding apart.</summary>
    private const double ARounding = 1e-9;

    // ---------------------------------------------------------------- cross-sections

    private static CompiledSolvedField Frame(double cell = 0.001) => new()
    {
        MinX = -0.0075, MinY = -0.0075, MaxX = 0.0085, MaxY = 0.0085,
        CellSize = cell,
        Tolerance = 1e-12,
        Electrodes = [],
    };

    /// <summary>
    /// A plate whose lower face is <paramref name="cells"/> of a cell above row 8 of the
    /// one-millimeter mesh, and whose other three faces are well between rows and columns.
    /// </summary>
    private static CompiledSolvedField Plate(double cells, bool polygon = false, double cell = 0.001)
    {
        var coarse = GeometryBuilder.BuildGrid(Frame());
        var h = coarse.SpacingX;

        var (x0, x1) = (coarse.X(5) + (0.3 * h), coarse.X(10) + (0.6 * h));
        var (y0, y1) = (coarse.Y(8) + (cells * h), coarse.Y(12) + (0.4 * h));

        var plate = polygon
            ? new CompiledElectrode
            {
                Name = "plate", Shape = ElectrodeShape.Polygon, Potential = Applied,
                Vertices = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)],
                MinX = x0, MaxX = x1, MinY = y0, MaxY = y1,
            }
            : new CompiledElectrode
            {
                Name = "plate", Shape = ElectrodeShape.Rectangle, Potential = Applied,
                MinX = x0, MaxX = x1, MinY = y0, MaxY = y1,
            };

        return Frame(cell) with { Electrodes = [plate] };
    }

    private static DirichletMask Mask(CompiledSolvedField solve, double? slack = null)
    {
        var grid = GeometryBuilder.BuildGrid(solve);

        return GeometryBuilder.BuildMask(solve, grid, null, slack ?? GeometryBuilder.FaceSlack(grid));
    }

    private static ScalarField2D Solved(CompiledSolvedField solve)
    {
        var (potential, report) = PoissonSolver2D.Solve(
            Mask(solve), solve.Tolerance, maximumCycles: 400, coarsen: coarse => GeometryBuilder.BuildMask(solve, coarse));

        Assert.True(report.Converged);

        return potential;
    }

    /// <summary>
    /// A rounding either side of the row is the same mask, bit for bit, as the face on the
    /// row - for a rectangle and for the same plate written as a polygon - and the row's nodes
    /// under the face are in the conductor with the arm from beside it cut at the side face.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFaceOnARowIsOneMaskWhicheverWayItRounds(bool polygon)
    {
        var on = Mask(Plate(0.0, polygon));

        foreach (var cells in Roundings)
        {
            Assert.Equal(0, Differences(on, Mask(Plate(cells, polygon)), ARounding));
        }

        // The raster and the cut links agree: the row under the face is conductor, and the arm
        // along the row from the node beside the plate ends at the plate's side face, which is
        // declared 0.3 of a cell from that node on the left and 0.4 on the right.
        for (var i = 6; i <= 10; i++)
        {
            Assert.True(on.IsFixed(i, 8));
            Assert.Equal(Applied, on.ValueAt(i, 8));
        }

        Assert.False(on.IsFixed(5, 8));
        Assert.False(on.IsFixed(11, 8));
        Assert.Equal(0.3, on.Cuts!.Fraction(5, 8, StencilDirection.East), 9);
        Assert.Equal(0.4, on.Cuts.Fraction(11, 8, StencilDirection.West), 9);
        Assert.Equal(Applied, on.Cuts.Potential(5, 8, StencilDirection.East));
    }

    /// <summary>
    /// A polygon edge meant to lie along a row of nodes but written slightly slanted - both
    /// ends within the slack of the row, its line crossing the row just before the plate's
    /// corner - is the face on the row, and the arm along the row still ends at the corner.
    /// </summary>
    /// <remarks>
    /// The widened span that lets an arm in the plane of one edge meet the next edge at their
    /// shared vertex is the slack over the denominator, and for an edge nearly parallel to the
    /// arm that is wide enough to accept the two lines' crossing wherever it falls. Here it
    /// falls a fifth of a cell along the arm, a tenth of a cell short of the corner, so an
    /// edge collinear to within the slack must be passed over rather than crossed - or the arm
    /// is cut at 0.2 of a cell against a face whose corner is at 0.3.
    /// </remarks>
    [Fact]
    public void AnEdgeAlongTheRowToWithinTheSlackIsNotCrossedShortOfTheCorner()
    {
        var level = Plate(0.0, polygon: true);
        var plate = level.Electrodes[0];
        var grid = GeometryBuilder.BuildGrid(level);
        var h = grid.SpacingX;

        var (x0, x1) = (plate.MinX, plate.MaxX);
        var row = grid.Y(8);

        // The edge's line crosses the row at x0 - 0.1 h: a drop of delta at x0 and of delta
        // plus epsilon at x1, with delta (x1 - x0) / epsilon = 0.1 h. Both ends lie within
        // 5.4e-13 m of the row, inside the 1e-12 m slack of a millimeter cell.
        const double delta = 1e-14;
        var epsilon = delta * (x1 - x0) / (0.1 * h);
        Assert.True(delta + epsilon < GeometryBuilder.FaceSlack(grid));

        var slanted = level with
        {
            Electrodes =
            [
                plate with
                {
                    Vertices = [(x0, row - delta), (x1, row - delta - epsilon), (x1, plate.MaxY), (x0, plate.MaxY)],
                    MinY = row - delta - epsilon,
                },
            ],
        };

        var mask = Mask(slanted);

        Assert.Equal(0.3, mask.Cuts!.Fraction(5, 8, StencilDirection.East), 9);
        Assert.Equal(0, Differences(Mask(level), mask, ARounding));
    }

    /// <summary>
    /// The control that says the test above is about the slack: built with the exact
    /// comparison every mask used before it, the same two roundings are two different masks.
    /// </summary>
    [Fact]
    public void WithTheExactComparisonARoundingIsTwoMasks()
    {
        var below = Mask(Plate(-1e-12), slack: 0.0);
        var above = Mask(Plate(+1e-12), slack: 0.0);

        var differences = Differences(below, above, ARounding);

        output.WriteLine($"exact comparison, a rounding either side of the row: {differences} places differ");

        Assert.True(differences > 0);

        // And the one the slack takes is the one in which the row is in the conductor.
        Assert.Equal(0, Differences(below, Mask(Plate(0.0)), ARounding));
    }

    /// <summary>
    /// A plate with no face near a line of nodes has the mask the exact comparison built, to
    /// the bit: the slack widens a comparison and moves no surface.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFaceBetweenRowsIsTheMaskItAlwaysWas(bool polygon)
    {
        foreach (var cells in new[] { -0.37, 0.01, 0.37 })
        {
            Assert.Equal(0, Differences(Mask(Plate(cells, polygon), slack: 0.0), Mask(Plate(cells, polygon))));
        }
    }

    /// <summary>
    /// The solved field with the face on the row is the continuous extension of the fields
    /// with the row inside the conductor: approached from that side it moves by the slope and
    /// no more, and a mesh sixteen times finer says that is the better of the two limits.
    /// </summary>
    [Fact]
    public void OnTheRowIsTheLimitFromTheConductorsSide()
    {
        // The node beside the plate's lower left corner, on the row the face lies on.
        double At(double cells) => Solved(Plate(cells))[5, 8];

        var on = At(0.0);
        var inside = new[] { -1e-2, -1e-3, -1e-4, -1e-6 }.Select(c => (Cells: c, Value: At(c))).ToArray();

        foreach (var (cells, value) in inside)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"face {cells,8:G3} cells from the row: {value:F6} V; on the row {on:F6} V"));
        }

        // The slope, from two offsets a hundredth and a ten-thousandth of a cell inside.
        var slope = Math.Abs(inside[0].Value - inside[2].Value) / (1e-2 - 1e-4);

        Assert.True(slope > 0.0);

        // Each nearer offset is within twice what the slope accounts for, and the rounding
        // offsets are the same number.
        Assert.InRange(Math.Abs(on - inside[1].Value), 0.0, 2.0 * slope * 1e-3);
        Assert.InRange(Math.Abs(on - inside[2].Value), 0.0, 2.0 * slope * 1e-4);
        Assert.InRange(Math.Abs(on - inside[3].Value), 0.0, 2.0 * slope * 1e-6);

        foreach (var cells in Roundings)
        {
            Assert.Equal(on, At(cells), 8);
        }

        // Which limit is right: the same plate on a mesh sixteen times finer, read at the same
        // point a hundredth of a coarse cell either side of the row. The face is on a row of
        // that mesh too, and a hundredth of a coarse cell is 0.16 of a fine one, so the fine
        // mesh straddles its own step there - not a continuous reference, but one whose step
        // is first order in its own cell and so a small fraction of the coarse one. Both of
        // its values must then be nearer the coarse on-row value than the coarse value beside
        // the row.
        double Fine(double cells)
        {
            var solve = Plate(cells, cell: 0.001 / 16.0);
            var grid = GeometryBuilder.BuildGrid(solve);

            Assert.Equal(16.0, GeometryBuilder.BuildGrid(Frame()).SpacingX / grid.SpacingX, 9);

            return Solved(solve)[5 * 16, 8 * 16];
        }

        var (fineInside, fineOutside) = (Fine(-1e-2), Fine(+1e-2));
        var beside = At(+1e-6);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"sixteen times finer: {fineInside:F4} V and {fineOutside:F4} V a hundredth of a coarse cell either side; "
            + $"coarse on the row {on:F4} V, coarse a millionth of a cell clear of it {beside:F4} V"));

        // The fine mesh's own step: a sixteenth of the cell, so of order a sixteenth of the
        // coarse step; an eighth is the bound, and 0.40 V against 10.67 V is what it measures.
        Assert.True(
            Math.Abs(fineInside - fineOutside) < Math.Abs(beside - on) / 8.0,
            "the fine reference steps across its row by more than a first-order error on a sixteenth of the cell");

        foreach (var reference in new[] { fineInside, fineOutside })
        {
            Assert.True(
                Math.Abs(on - reference) < 0.5 * Math.Abs(beside - reference),
                "the limit taken on the row is not the nearer of the two to the fine mesh");
        }
    }

    /// <summary>
    /// What a tolerance does not remove, pinned: a face clear of the row on the side away from
    /// the conductor is a different mesh by volts, and the engine says so in the band where
    /// the cut links do not resolve the clearance.
    /// </summary>
    [Fact]
    public void BesideTheRowIsStillAStepAndIsWarnedOf()
    {
        double At(double cells) => Solved(Plate(cells))[5, 8];

        FaceBesideNodePlane? Beside(double cells)
        {
            var solve = Plate(cells);
            var grid = GeometryBuilder.BuildGrid(solve);

            return FaceBesideNodePlane.Find(solve, grid, GeometryBuilder.BuildMask(solve, grid));
        }

        var step = Math.Abs(At(+1e-6) - At(0.0));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"face a millionth of a cell clear of the row: the node beside its corner moves {step:F3} V of {Applied}"));

        // A volt of a hundred is five orders past anything a millionth of a cell is worth on a
        // slope. Asserted so that a change which removes the step revisits the warning.
        Assert.True(step > 1.0);

        // Warned of where the floor hides the clearance; quiet on the row, inside the
        // conductor's side, and where the clearance is resolved.
        foreach (var cells in new[] { 1e-6, 1e-4, 9e-4 })
        {
            var found = Beside(cells);

            Assert.NotNull(found);
            Assert.Equal("plate", found.Electrode);

            // One arm from each side of the plate, along the row.
            Assert.Equal(2, found.Arms);
            Assert.Equal(FaceBesideNodePlane.Code, found.ToWarning().Code);
            Assert.False(found.ToWarning().IsSuppressible);
        }

        foreach (var cells in new[] { 0.0, 1e-12, -1e-12, -1e-6, -1e-2, 1e-2, 0.3 })
        {
            Assert.Null(Beside(cells));
        }
    }

    // ---------------------------------------------------------------------- volumes

    private static Geometry3D Box(params CompiledElectrode3D[] electrodes) =>
        new(-0.0075, -0.0075, -0.0075, 0.0085, 0.0085, 0.0085, 0.001, electrodes, 1e-10);

    /// <summary>Every volume primitive with a planar face, each with one face on a plane of nodes.</summary>
    /// <param name="shape">Which primitive and which of its faces.</param>
    /// <param name="cells">How far that face is from the plane, in cells, toward the outside of the conductor's far side.</param>
    private static Geometry3D Volume(string shape, double cells)
    {
        var grid = GeometryBuilder3D.BuildGrid(Box());
        var h = grid.SpacingX;

        // The plane of nodes each face is planted on, moved by the offset.
        var plane = grid.Z(8) + (cells * h);
        var top = grid.Z(12) + (0.4 * h);

        var electrode = shape switch
        {
            "box" => new CompiledElectrode3D
            {
                Name = shape, Shape = Electrode3DShape.Box, Potential = Applied,
                MinX = grid.X(5) + (0.3 * h), MaxX = grid.X(10) + (0.6 * h),
                MinY = grid.Y(4) + (0.2 * h), MaxY = grid.Y(11) + (0.7 * h),
                MinZ = plane, MaxZ = top,
            },
            "cylinder cap" => new CompiledElectrode3D
            {
                Name = shape, Shape = Electrode3DShape.Cylinder, Potential = Applied, Axis = CylinderAxis.Z,
                CentreX = grid.X(8) + (0.13 * h), CentreY = grid.Y(8) + (0.21 * h), Radius = 3.3 * h,
                Lower = plane, Upper = top,
            },
            "cylinder side" => new CompiledElectrode3D
            {
                // Not a planar face, but the same question: the axis through node column
                // (8, 8) and a radius of three whole cells put the line of nodes (11, 8, k) on
                // the side, so the arms along z from there lie in it. The caps sit between
                // planes, so the arm from below the lower cap meets the rim and is cut there
                // or not according to the radius's last bit. A positive offset shrinks it.
                Name = shape, Shape = Electrode3DShape.Cylinder, Potential = Applied, Axis = CylinderAxis.Z,
                CentreX = grid.X(8), CentreY = grid.Y(8), Radius = (3.0 - cells) * h,
                Lower = grid.Z(4) + (0.3 * h), Upper = top,
            },
            "prism cap" => new CompiledElectrode3D
            {
                Name = shape, Shape = Electrode3DShape.Prism, Potential = Applied, Axis = CylinderAxis.Z,
                Lower = plane, Upper = top,
                Vertices =
                [
                    (grid.X(5) + (0.3 * h), grid.Y(5) + (0.2 * h)), (grid.X(10) + (0.6 * h), grid.Y(6) + (0.1 * h)),
                    (grid.X(11) + (0.2 * h), grid.Y(10) + (0.7 * h)), (grid.X(7) + (0.4 * h), grid.Y(11) + (0.3 * h)),
                ],
            },
            "prism side" => new CompiledElectrode3D
            {
                Name = shape, Shape = Electrode3DShape.Prism, Potential = Applied, Axis = CylinderAxis.X,
                Lower = grid.X(5) + (0.3 * h), Upper = grid.X(10) + (0.6 * h),

                // Along x the outline is in (y, z): its lower side lies in the plane.
                Vertices =
                [
                    (grid.Y(4) + (0.2 * h), plane), (grid.Y(11) + (0.7 * h), plane),
                    (grid.Y(10) + (0.3 * h), top), (grid.Y(5) + (0.6 * h), top),
                ],
            },
            "revolve flat face" => new CompiledElectrode3D
            {
                Name = shape, Shape = Electrode3DShape.Revolve, Potential = Applied, Axis = CylinderAxis.Z,
                CentreX = grid.X(8) + (0.13 * h), CentreY = grid.Y(8) + (0.21 * h),
                Vertices = [(1.3 * h, plane), (3.6 * h, plane), (3.2 * h, top), (1.7 * h, top)],
                FromHalfTurns = 0.0, ToHalfTurns = 2.0,
            },
            "revolve end cap" => new CompiledElectrode3D
            {
                // A quarter turn about x from the +y direction: its first cap is the half-plane
                // z = the axis's z, which is planted on the plane of nodes.
                Name = shape, Shape = Electrode3DShape.Revolve, Potential = Applied, Axis = CylinderAxis.X,
                CentreY = grid.Y(8) + (0.21 * h), CentreZ = plane,
                Vertices =
                [
                    (1.3 * h, grid.X(5) + (0.3 * h)), (4.6 * h, grid.X(5) + (0.3 * h)),
                    (4.6 * h, grid.X(10) + (0.6 * h)), (1.3 * h, grid.X(10) + (0.6 * h)),
                ],
                FromHalfTurns = 0.0, ToHalfTurns = 0.5,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        return Box(electrode);
    }

    private static DirichletMask3D Mask(Geometry3D geometry, double? slack = null)
    {
        var grid = GeometryBuilder3D.BuildGrid(geometry);

        return GeometryBuilder3D.BuildMask(
            geometry, grid, null, MaskCulling.Bounds, slack ?? GeometryBuilder3D.FaceSlack(grid));
    }

    /// <summary>
    /// For every volume primitive with a planar face: a rounding either side of the plane of
    /// nodes is the same mask as the face on it, there are nodes of that plane in the
    /// conductor, and the exact comparison called the same two roundings different meshes.
    /// </summary>
    [Theory]
    [InlineData("box")]
    [InlineData("cylinder cap")]
    [InlineData("cylinder side")]
    [InlineData("prism cap")]
    [InlineData("prism side")]
    [InlineData("revolve flat face")]
    [InlineData("revolve end cap")]
    public void AVolumeFaceOnAPlaneIsOneMaskWhicheverWayItRounds(string shape)
    {
        var on = Mask(Volume(shape, 0.0));
        var grid = on.Grid;

        var held = 0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                held += on.IsFixed(i, j, 8) && on.Value(i, j, 8) == Applied ? 1 : 0;
            }
        }

        Assert.True(held > 0, $"{shape}: no node of the plane is in the conductor");

        // A curved side has arms tangent to it as well as arms lying in it: the y arm along
        // x = 11 grazes the cylinder at node (11, 8), and a tangent root moves as the square
        // root of the radius's rounding - 7e-8 of a cell for a trillionth of one, 2e-5 for a
        // ten-billionth. That is the root being continuous, not a coin: the cut and the fixed
        // node it ends against hold the same potential. So the tolerance on a fraction is the
        // square root of the largest rounding for that face alone.
        var within = shape == "cylinder side" ? 1e-4 : ARounding;

        foreach (var cells in Roundings)
        {
            Assert.Equal(0, Differences(on, Mask(Volume(shape, cells)), within));
        }

        var exact = Differences(
            Mask(Volume(shape, -1e-12), slack: 0.0), Mask(Volume(shape, +1e-12), slack: 0.0), within);

        output.WriteLine($"{shape}: {held} nodes of the plane held; the exact comparison differs across a rounding in {exact} places");

        // A revolved outline's end cap is found by an angle, and the exact comparison already
        // answers a rounding either side of it alike; every other face here was a coin.
        if (shape != "revolve end cap")
        {
            Assert.True(exact > 0, $"{shape}: the exact comparison never told the two roundings apart, so this is not a test of the slack");
        }

        // Off the plane the slack changes nothing, to the bit.
        foreach (var cells in new[] { -0.37, 0.01, 0.37 })
        {
            Assert.Equal(0, Differences(Mask(Volume(shape, cells), slack: 0.0), Mask(Volume(shape, cells))));
        }
    }

    /// <summary>
    /// The volume half of the continuity claim: the arm in the plane from the node beside a
    /// box is cut at the box's side face, and the solved potential there is the limit of the
    /// potentials with the plane inside the box.
    /// </summary>
    [Fact]
    public void OnThePlaneIsTheLimitFromTheConductorsSideInAVolume()
    {
        var on = Mask(Volume("box", 0.0));

        Assert.False(on.IsFixed(5, 7, 8));
        Assert.True(on.IsFixed(6, 7, 8));
        Assert.Equal(0.3, on.Cuts!.Fraction(5, 7, 8, Arm3D.East, out var holds), 9);
        Assert.Equal(Applied, holds);

        double At(double cells)
        {
            var geometry = Volume("box", cells);

            var (potential, report) = PoissonSolver3D.Solve(
                Mask(geometry), geometry.Tolerance, maximumCycles: 200, coarsen: GeometryBuilder3D.Coarsener(geometry));

            Assert.True(report.Converged);

            return potential[5, 7, 8];
        }

        var value = At(0.0);
        var (hundredth, tenThousandth, millionth) = (At(-1e-2), At(-1e-4), At(-1e-6));
        var slope = Math.Abs(hundredth - tenThousandth) / (1e-2 - 1e-4);
        var beside = At(+1e-6);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"box, node beside the face's edge: {hundredth:F6} / {tenThousandth:F6} / {millionth:F6} V at 1e-2 / 1e-4 / 1e-6 cells "
            + $"inside, {value:F6} V on the plane, {beside:F6} V a millionth of a cell clear of it"));

        Assert.True(slope > 0.0);
        Assert.InRange(Math.Abs(value - tenThousandth), 0.0, (2.0 * slope * 1e-4) + 1e-7);
        Assert.InRange(Math.Abs(value - millionth), 0.0, (2.0 * slope * 1e-6) + 1e-7);

        // The step that remains on the far side, and its warning.
        Assert.True(Math.Abs(beside - value) > 1.0);

        var clear = Volume("box", +1e-6);
        var grid = GeometryBuilder3D.BuildGrid(clear);
        var found = FaceBesideNodePlane.Find(clear, grid, GeometryBuilder3D.BuildMask(clear, grid));

        Assert.NotNull(found);
        Assert.Equal("box", found.Electrode);
        Assert.Null(FaceBesideNodePlane.Find(Volume("box", 0.0), grid, GeometryBuilder3D.BuildMask(Volume("box", 0.0), grid)));
    }

    // ---------------------------------------------------------------------- helpers

    private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    /// <summary>How many fixed flags, fixed values, cut fractions and cut potentials differ.</summary>
    /// <remarks>
    /// With <paramref name="within"/> at zero this is bit for bit. Two geometries a rounding
    /// apart cannot be that: an arm arriving square on the moved face is cut a rounding
    /// short of the node it ends on in one and reaches the node in the other, which is the
    /// same mesh to that rounding. So across a rounding the fixed flags and every held value
    /// must still match exactly, and a cut fraction may move by the rounding and no more -
    /// where the coin this is about moved one by tenths of a cell and flipped the flags.
    /// </remarks>
    private static int Differences(DirichletMask a, DirichletMask b, double within = 0.0)
    {
        var grid = a.Grid;
        var differences = 0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                if (a.IsFixed(i, j) != b.IsFixed(i, j) || Bits(a.ValueAt(i, j)) != Bits(b.ValueAt(i, j)))
                {
                    differences++;
                }

                foreach (var direction in Enum.GetValues<StencilDirection>())
                {
                    var (fa, fb) = (a.Cuts?.Fraction(i, j, direction) ?? 1.0, b.Cuts?.Fraction(i, j, direction) ?? 1.0);

                    if (Math.Abs(fa - fb) > within
                        || (fa < 1.0 && fb < 1.0
                            && Bits(a.Cuts!.Potential(i, j, direction)) != Bits(b.Cuts!.Potential(i, j, direction))))
                    {
                        differences++;
                    }
                }
            }
        }

        return differences;
    }

    /// <summary>The volume half of the same count.</summary>
    private static int Differences(DirichletMask3D a, DirichletMask3D b, double within = 0.0)
    {
        var grid = a.Grid;
        var differences = 0;

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    if (a.IsFixed(i, j, k) != b.IsFixed(i, j, k) || Bits(a.Value(i, j, k)) != Bits(b.Value(i, j, k)))
                    {
                        differences++;
                    }

                    foreach (var arm in Enum.GetValues<Arm3D>())
                    {
                        var heldA = 0.0;
                        var heldB = 0.0;
                        var fa = a.Cuts?.Fraction(i, j, k, arm, out heldA) ?? 1.0;
                        var fb = b.Cuts?.Fraction(i, j, k, arm, out heldB) ?? 1.0;

                        if (Math.Abs(fa - fb) > within || (fa < 1.0 && fb < 1.0 && Bits(heldA) != Bits(heldB)))
                        {
                            differences++;
                        }
                    }
                }
            }
        }

        return differences;
    }
}
