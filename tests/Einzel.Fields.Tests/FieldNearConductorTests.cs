using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// How accurate the interpolated field is as a function of distance from a conductor's
/// surface, against a closed form.
/// </summary>
/// <remarks>
/// <para>
/// The solve puts a curved surface between nodes to second order (cut cells). The field an
/// ion flies through is not the nodes but an interpolant over them, and an interpolant's
/// stencil near a conductor reaches nodes inside the metal. Those hold the conductor's
/// potential, which is the right value for the solve and the wrong one for a smooth
/// interpolant: the potential's slope is finite outside the surface and zero inside, so a
/// cubic through both sides fits a kink.
/// </para>
/// <para>
/// The geometry is the coaxial one of <see cref="CutCellTests"/>: a round rod in a box whose
/// edges carry the exact logarithmic potential, so the exact field is A / r everywhere
/// outside the rod and the error measured is the engine's alone. Sampled on 720 rays at set
/// distances from the surface, in cells, so the table reads the same at every mesh.
/// </para>
/// </remarks>
public sealed class FieldNearConductorTests(ITestOutputHelper output)
{
    private const double Applied = 1000.0;
    private const double InnerRadius = 0.005;
    private const double OuterHalfWidth = 0.02;

    private static readonly double[] DistancesInCells = [0.1, 0.25, 0.5, 0.75, 1.0, 1.5, 2.0, 3.0, 4.0, 8.0];

    internal static CompiledSolvedField Coaxial(double cellSize)
    {
        var a = Applied / Math.Log(InnerRadius / OuterHalfWidth);
        var b = -a * Math.Log(OuterHalfWidth);

        double Exact(double x, double y) => (a * Math.Log(Math.Sqrt((x * x) + (y * y)))) + b;

        const int Samples = 2049;
        var profiles = new List<CompiledElectrode>();

        foreach (var edge in (ReadOnlySpan<GridEdge>)[GridEdge.Left, GridEdge.Right, GridEdge.Bottom, GridEdge.Top])
        {
            var points = new List<(double At, double Potential)>(Samples);

            for (var k = 0; k < Samples; k++)
            {
                var along = -OuterHalfWidth + (2.0 * OuterHalfWidth * k / (Samples - 1));

                var potential = edge switch
                {
                    GridEdge.Left => Exact(-OuterHalfWidth, along),
                    GridEdge.Right => Exact(OuterHalfWidth, along),
                    GridEdge.Bottom => Exact(along, -OuterHalfWidth),
                    _ => Exact(along, OuterHalfWidth),
                };

                points.Add((along, potential));
            }

            profiles.Add(new CompiledElectrode
            {
                Name = $"outer-{edge}",
                Shape = ElectrodeShape.EdgeProfile,
                Edge = edge,
                Profile = points,
            });
        }

        return new CompiledSolvedField
        {
            MinX = -OuterHalfWidth,
            MinY = -OuterHalfWidth,
            MaxX = OuterHalfWidth,
            MaxY = OuterHalfWidth,
            CellSize = cellSize,
            Tolerance = 1e-12,
            Electrodes =
            [
                new CompiledElectrode
                {
                    Name = "rod",
                    Shape = ElectrodeShape.Disc,
                    CentreX = 0.0,
                    CentreY = 0.0,
                    Radius = InnerRadius,
                    Potential = Applied,
                },
                .. profiles,
            ],
        };
    }

    /// <summary>
    /// The worst and the RMS relative error of the field over 720 rays, at each distance from
    /// the rod's surface, for one mesh.
    /// </summary>
    internal static (double Worst, double Rms)[] FieldErrors(int intervals, out double spacing)
    {
        var solve = Coaxial(2.0 * OuterHalfWidth / intervals);
        var field = GeometryBuilder.Build(solve).Field;
        var h = GeometryBuilder.BuildGrid(solve).SpacingX;
        spacing = h;

        var a = Applied / Math.Log(InnerRadius / OuterHalfWidth);
        var errors = new (double, double)[DistancesInCells.Length];

        for (var d = 0; d < DistancesInCells.Length; d++)
        {
            var r = InnerRadius + (DistancesInCells[d] * h);
            var worst = 0.0;
            var sum = 0.0;
            const int Rays = 720;

            for (var k = 0; k < Rays; k++)
            {
                // Offset from the axes, where a ray runs along a line of nodes.
                var angle = 2.0 * Math.PI * (k + 0.37) / Rays;
                var at = new Einzel.Core.Geometry.Vec3(r * Math.Cos(angle), r * Math.Sin(angle), 0.0);

                var e = field.ElectricFieldAt(in at);

                // E = -grad(a ln r) = -(a / r) r_hat.
                var exactX = -a / r * Math.Cos(angle);
                var exactY = -a / r * Math.Sin(angle);

                var miss = Math.Sqrt(((e.X - exactX) * (e.X - exactX)) + ((e.Y - exactY) * (e.Y - exactY)))
                    / Math.Abs(a / r);

                worst = Math.Max(worst, miss);
                sum += miss * miss;
            }

            errors[d] = (worst, Math.Sqrt(sum / Rays));
        }

        return errors;
    }

    /// <summary>
    /// The worst jump in the field, and in the potential, across the faces between cells
    /// within three cells of the rod: the field's as a fraction of the field there, the
    /// potential's as a fraction of the field times the cell.
    /// </summary>
    internal static (double Field, double Potential) JumpsAcrossFaces(int intervals)
    {
        var solve = Coaxial(2.0 * OuterHalfWidth / intervals);
        var field = GeometryBuilder.Build(solve).Field;
        var grid = GeometryBuilder.BuildGrid(solve);
        var h = grid.SpacingX;
        var a = Applied / Math.Log(InnerRadius / OuterHalfWidth);
        var step = 1e-7 * h;

        var worstField = 0.0;
        var worstPotential = 0.0;

        void Across(double x, double y, bool vertical)
        {
            var r = Math.Sqrt((x * x) + (y * y));

            if (r < InnerRadius + (0.05 * h) || r > InnerRadius + (3.0 * h))
            {
                return;
            }

            var before = new Einzel.Core.Geometry.Vec3(vertical ? x - step : x, vertical ? y : y - step, 0.0);
            var after = new Einzel.Core.Geometry.Vec3(vertical ? x + step : x, vertical ? y : y + step, 0.0);

            var scale = Math.Abs(a / r);
            var jump = (field.ElectricFieldAt(in after) - field.ElectricFieldAt(in before)).Length / scale;
            var lift = Math.Abs(field.PotentialAt(in after) - field.PotentialAt(in before)) / (scale * h);

            worstField = Math.Max(worstField, jump);
            worstPotential = Math.Max(worstPotential, lift);
        }

        for (var i = 1; i < grid.CountX - 1; i++)
        {
            for (var j = 0; j < grid.CountY - 1; j++)
            {
                foreach (var along in new[] { 0.13, 0.5, 0.87 })
                {
                    Across(grid.X(i), grid.Y(j) + (along * h), vertical: true);
                    Across(grid.X(j) + (along * h), grid.Y(i), vertical: false);
                }
            }
        }

        return (worstField, worstPotential);
    }

    /// <summary>
    /// Neighboring cells agree on the metal nodes they share, so the interpolant has no step
    /// where they meet.
    /// </summary>
    /// <remarks>
    /// Worked out in each cell's own stencil alone, a metal node's continued value differed
    /// between two cells that share it - a line reaching it from just outside one stencil
    /// counted for the neighbor and not for it - and the field stepped by 5.9 / 1.1 / 0.4
    /// percent of itself at 64 / 128 / 256 intervals, the potential by a thousandth of a
    /// cell's worth: an energy error at every face an ion crossed beside metal.
    /// </remarks>
    [Fact]
    public void TheFieldIsContinuousAcrossCellFacesBesideTheSurface()
    {
        foreach (var intervals in new[] { 64, 128, 256 })
        {
            var (jump, lift) = JumpsAcrossFaces(intervals);

            output.WriteLine($"{intervals,4} intervals: field jumps by at most {jump:E2} of itself, the potential by {lift:E2} of a cell's worth");

            // Two points 2e-7 of a cell apart: a continuous field differs between them by its
            // own slope over that distance, and the potential by 2e-7 of a cell's worth.
            Assert.True(jump < 1e-5, $"the field steps by {jump:E2} of itself across a cell face at {intervals} intervals");
            Assert.True(lift < 1e-6, $"the potential steps by {lift:E2} of a cell's worth across a cell face at {intervals} intervals");
        }
    }

    [Fact]
    public void TheFieldBesideACurvedSurfaceConvergesAtSecondOrder()
    {
        var tables = new List<(int Intervals, double Spacing, (double Worst, double Rms)[] Errors)>();

        foreach (var intervals in new[] { 64, 128, 256 })
        {
            var errors = FieldErrors(intervals, out var spacing);
            tables.Add((intervals, spacing, errors));
        }

        output.WriteLine("relative error of the field, worst (rms) over 720 rays");
        output.WriteLine("cells from surface   " + string.Join("   ", tables.Select(t => $"{t.Intervals,4} ({t.Spacing * 1e3:F3} mm)   ")));

        for (var d = 0; d < DistancesInCells.Length; d++)
        {
            output.WriteLine(
                $"{DistancesInCells[d],18:F2}   "
                + string.Join("   ", tables.Select(t => $"{t.Errors[d].Worst:E2} ({t.Errors[d].Rms:E2})")));
        }

        // Read from the nodes alone, the field within a cell of the surface was wrong by 12 to
        // 55 percent at every one of these meshes. Continued into the metal it is good to a
        // percent on the finest, at every distance.
        for (var d = 0; d < DistancesInCells.Length; d++)
        {
            Assert.True(
                tables[^1].Errors[d].Worst < 0.01,
                $"{DistancesInCells[d]} cells from the surface the field is off by {tables[^1].Errors[d].Worst:P2} on the finest mesh");
        }

        // And it converges there: halving the cell twice takes the error a tenth of a cell
        // from the surface down by more than eight, where a kink left it where it was.
        var nearest = Array.IndexOf(DistancesInCells, 0.1);

        Assert.True(
            tables[0].Errors[nearest].Worst / tables[^1].Errors[nearest].Worst > 8.0,
            "the error beside the surface does not fall with the mesh");
    }

    /// <summary>
    /// Three parallel plates, the middle one a single cell thick and held at a potential, the
    /// outer two grounded at different distances: the exact field is uniform in each gap and
    /// different in the two, right up to each face.
    /// </summary>
    /// <remarks>
    /// The sharp check, since a ramp is reproduced exactly by the solve and by any polynomial
    /// continuation of it: the field a fiftieth of a cell from either face of the thin plate
    /// has to be the gap's own. A node inside the plate has a different continuation for
    /// each face, which is why the continuation is kept per cell.
    /// </remarks>
    [Fact]
    public void TheFieldOnEachSideOfAThinPlateIsThatSidesOwn()
    {
        const double Cell = 0.000625;
        const double Left = 0.0131;
        const double Right = Left + (1.3 * Cell);
        const double Far = 0.0317;

        var solve = new CompiledSolvedField
        {
            MinX = 0.0,
            MinY = 0.0,
            MaxX = 0.04,
            MaxY = 0.01,
            CellSize = Cell,
            BottomEdge = BoundaryKind.Neumann,
            TopEdge = BoundaryKind.Neumann,
            Tolerance = 1e-13,
            Electrodes =
            [
                new CompiledElectrode
                {
                    Name = "near", Shape = ElectrodeShape.Rectangle,
                    MinX = -0.001, MaxX = 0.0, MinY = -0.001, MaxY = 0.011, Potential = 0.0,
                },
                new CompiledElectrode
                {
                    Name = "plate", Shape = ElectrodeShape.Rectangle,
                    MinX = Left, MaxX = Right, MinY = -0.001, MaxY = 0.011, Potential = Applied,
                },
                new CompiledElectrode
                {
                    Name = "far", Shape = ElectrodeShape.Rectangle,
                    MinX = Far, MaxX = 0.045, MinY = -0.001, MaxY = 0.011, Potential = 0.0,
                },
            ],
        };

        var field = GeometryBuilder.Build(solve).Field;
        var h = GeometryBuilder.BuildGrid(solve).SpacingX;

        // E = -dV/dx: the potential rises to the plate on its near side and falls from it on the far one.
        var nearSide = -Applied / Left;
        var farSide = Applied / (Far - Right);

        output.WriteLine($"cell {h * 1e3:F4} mm; exact field {nearSide:F1} V/m before the plate, {farSide:F1} V/m after");

        foreach (var cells in new[] { 0.02, 0.3, 0.9, 1.5, 2.5 })
        {
            var before = field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(Left - (cells * h), 0.005, 0.0)).X;
            var after = field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(Right + (cells * h), 0.005, 0.0)).X;

            output.WriteLine($"{cells,5:F2} cells from the plate: {before:F3} and {after:F3} V/m");

            Assert.Equal(nearSide, before, Math.Abs(nearSide) * 1e-6);
            Assert.Equal(farSide, after, Math.Abs(farSide) * 1e-6);
        }
    }

    /// <summary>
    /// Away from every conductor nothing is continued, and the field is the nodes' own to the bit.
    /// </summary>
    [Fact]
    public void ClearOfEveryConductorTheFieldIsUnchangedToTheBit()
    {
        var solve = Coaxial(2.0 * OuterHalfWidth / 128);
        var grid = GeometryBuilder.BuildGrid(solve);
        var mask = GeometryBuilder.BuildMask(solve, grid);
        var (potential, _) = PoissonSolver2D.Solve(
            mask, solve.Tolerance, maximumCycles: 400, coarsen: c => GeometryBuilder.BuildMask(solve, c));

        var plain = new BicubicInterpolant(potential);
        var extension = ConductorExtension.Build(potential, mask);
        var continued = new BicubicInterpolant(potential, extension);

        Assert.NotNull(extension);
        output.WriteLine($"{extension.Cells} of {(grid.CountX - 1) * (grid.CountY - 1)} cells carry a continued stencil");

        var compared = 0;

        for (var k = 0; k < 4000; k++)
        {
            var angle = 2.0 * Math.PI * k / 4000.0;
            var r = InnerRadius + ((3.5 + (40.0 * k / 4000.0)) * grid.SpacingX);
            var x = r * Math.Cos(angle);
            var y = r * Math.Sin(angle);

            if (Math.Abs(x) > OuterHalfWidth - (3.0 * grid.SpacingX) || Math.Abs(y) > OuterHalfWidth - (3.0 * grid.SpacingX))
            {
                continue;
            }

            plain.Gradient(x, y, out var px, out var py);
            continued.Gradient(x, y, out var cx, out var cy);

            Assert.Equal(plain.Value(x, y), continued.Value(x, y));
            Assert.Equal(px, cx);
            Assert.Equal(py, cy);
            compared++;
        }

        Assert.True(compared > 3000, $"only {compared} points were compared");
    }
}
