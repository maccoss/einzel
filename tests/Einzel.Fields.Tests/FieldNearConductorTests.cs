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

    /// <summary>
    /// An ideal grid is flown through with no step in the potential at either face: inside it
    /// the potential is the grid's own and there is no field.
    /// </summary>
    /// <remarks>
    /// The cross-section's half of the volume's test of the same name, which says what is
    /// placed where and why. Read from the nodes as solved, the inside of a grid whose face
    /// lay half way between two lines of nodes stood 0.1875 of the gap's field times a cell
    /// from the potential just outside it.
    /// </remarks>
    [Theory]
    [InlineData(20.3, 2.3)]
    [InlineData(20.5, 2.0)]
    [InlineData(20.0, 2.0)]
    [InlineData(21.0, 1.0)]
    [InlineData(20.7, 1.1)]
    [InlineData(20.3, 0.3)]
    public void ThroughAnIdealGridThePotentialHasNoStep(double startCells, double thickCells)
    {
        const double Cell = 0.000625;
        const double Far = 0.0317;

        var left = startCells * Cell;
        var right = left + (thickCells * Cell);

        CompiledElectrode Plate(string name, double from, double to, double potential, bool transparent = false) => new()
        {
            Name = name, Shape = ElectrodeShape.Rectangle,
            MinX = from, MaxX = to, MinY = -0.001, MaxY = 0.011, Potential = potential, Transparent = transparent,
        };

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
            Electrodes = [Plate("near", -0.001, 0.0, 0.0), Plate("grid", left, right, Applied, transparent: true), Plate("far", Far, 0.045, 0.0)],
        };

        var field = GeometryBuilder.Build(solve).Field;

        double Potential(double x) => field.PotentialAt(new Einzel.Core.Geometry.Vec3(x, 0.0053, 0.0));

        var before = Applied / left;
        var after = Applied / (Far - right);
        var steepest = Math.Max(before, after);

        const double Stride = Cell / 64.0;

        var worst = 0.0;
        var last = Potential(left - (2.0 * Cell));

        for (var x = left - (2.0 * Cell) + Stride; x <= right + (2.0 * Cell); x += Stride)
        {
            var here = Potential(x);

            worst = Math.Max(worst, Math.Abs(here - last));
            last = here;
        }

        var nearStep = Potential(left + 1e-9) - Potential(left - 1e-9);
        var farStep = Potential(right - 1e-9) - Potential(right + 1e-9);

        output.WriteLine(
            $"a grid from {startCells} to {startCells + thickCells} cells: the potential steps by {nearStep:E2} V at its near face and {farStep:E2} V at its far one, "
            + $"where the gaps' fields times a cell are {before * Cell:F1} and {after * Cell:F1} V; no two readings a sixty-fourth of a cell apart differ by more than {worst:F4} V");

        Assert.True(worst < 1.5 * steepest * Stride, $"two readings a sixty-fourth of a cell apart differ by {worst:F4} V, where the field allows {steepest * Stride:F4}");
        Assert.True(Math.Abs(nearStep) < 1e-5 * before * Cell, $"the potential steps by {nearStep:F4} V at the near face");
        Assert.True(Math.Abs(farStep) < 1e-5 * after * Cell, $"the potential steps by {farStep:F4} V at the far face");

        if (thickCells < 1.0)
        {
            return;
        }

        Assert.Equal(-before, field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(left - (0.02 * Cell), 0.0053, 0.0)).X, before * 1e-6);
        Assert.Equal(after, field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(right + (0.02 * Cell), 0.0053, 0.0)).X, after * 1e-6);

        foreach (var depth in new[] { 0.02, 0.25, 0.5, 0.75, 0.98 })
        {
            var inside = new Einzel.Core.Geometry.Vec3(left + (depth * thickCells * Cell), 0.0053, 0.0);

            Assert.Equal(Applied, field.PotentialAt(in inside), 1e-6);
            Assert.True(field.ElectricFieldAt(in inside).Length < 1e-6 * steepest, $"a field of {field.ElectricFieldAt(in inside).Length:E2} V/m inside the grid");
        }
    }

    /// <summary>
    /// A plate with its faces on lines of nodes is continued from, whether or not the mesh
    /// cuts a link anywhere.
    /// </summary>
    /// <remarks>
    /// A model written in round numbers on a round mesh puts every face on a line of nodes,
    /// and then no link is cut: each arm ends on a surface. The continuation was built only
    /// where some link was cut, so such a mesh got none, and the field a fiftieth of a cell
    /// from a face was the cubic through the kink. The first row has a far plate off the
    /// lines, which cuts links and always had a continuation; in the rest nothing is cut. The
    /// last is one plate a cell thick alone between the domain's two grounded edges.
    /// </remarks>
    [Theory]
    [InlineData(21.0, 2.0, 50.72)]
    [InlineData(21.0, 2.0, 51.0)]
    [InlineData(21.0, 6.0, 51.0)]
    [InlineData(21.0, 1.0, 51.0)]
    [InlineData(21.0, 1.0, 64.0)]
    public void AFaceOnALineOfNodesIsContinuedFrom(double startCells, double thickCells, double farCells)
    {
        const double Cell = 0.000625;

        var left = startCells * Cell;
        var right = left + (thickCells * Cell);
        var far = farCells * Cell;

        CompiledElectrode Plate(string name, double from, double to, double potential) => new()
        {
            Name = name, Shape = ElectrodeShape.Rectangle,
            MinX = from, MaxX = to, MinY = -0.001, MaxY = 0.011, Potential = potential,
        };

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
            Electrodes = [Plate("near", -0.001, 0.0, 0.0), Plate("plate", left, right, Applied), Plate("far", far, 0.045, 0.0)],
        };

        var field = GeometryBuilder.Build(solve).Field;

        var nearSide = -Applied / left;
        var farSide = Applied / (far - right);

        foreach (var cells in new[] { 0.02, 0.3, 0.9, 1.5, 2.5 })
        {
            var before = field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(left - (cells * Cell), 0.0053, 0.0)).X;
            var after = field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(right + (cells * Cell), 0.0053, 0.0)).X;

            output.WriteLine($"{cells,5:F2} cells from the plate: {before:F3} and {after:F3} V/m against {nearSide:F3} and {farSide:F3}");

            Assert.Equal(nearSide, before, Math.Abs(nearSide) * 1e-6);
            Assert.Equal(farSide, after, Math.Abs(farSide) * 1e-6);
        }
    }

    /// <summary>
    /// Where an ideal grid is thinner than a cell and passes between two lines of nodes, its
    /// cells are read from the nodes as solved on both sides of its faces; and where the field
    /// beside a grid is not uniform there is no step at its faces either.
    /// </summary>
    /// <remarks>
    /// The cross-section's half of the volume's test of the same name: one grid, 2.3 cells
    /// thick over the lower half of the gap and three tenths of a cell over the upper, as an
    /// outline of six corners.
    /// </remarks>
    [Fact]
    public void WhereAGridPassesThroughItsCellsThereIsNoStepEither()
    {
        const double Cell = 0.000625;
        const double Far = 0.0317;
        const double Left = 20.3 * Cell;
        const double Thin = 20.6 * Cell;
        const double Right = 22.6 * Cell;
        const double CutBack = 0.0051;

        CompiledElectrode Plate(string name, double from, double to) => new()
        {
            Name = name, Shape = ElectrodeShape.Rectangle,
            MinX = from, MaxX = to, MinY = -0.001, MaxY = 0.011, Potential = 0.0,
        };

        var grid = new CompiledElectrode
        {
            Name = "grid", Shape = ElectrodeShape.Polygon, Potential = Applied, Transparent = true,
            Vertices = [(Left, -0.001), (Right, -0.001), (Right, CutBack), (Thin, CutBack), (Thin, 0.011), (Left, 0.011)],

            // The box the outline is rasterized over, which a compiled model works out.
            MinX = Left, MaxX = Right, MinY = -0.001, MaxY = 0.011,
        };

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
            Electrodes = [Plate("near", -0.001, 0.0), grid, Plate("far", Far, 0.045)],
        };

        var field = GeometryBuilder.Build(solve).Field;

        var allowed = 1e-5 * Applied / Left * Cell;

        double Read(double x, double y) => field.PotentialAt(new Einzel.Core.Geometry.Vec3(x, y, 0.0));
        double Step(double face, double y) => Read(face + 1e-9, y) - Read(face - 1e-9, y);

        // The thick half, three cells below where it is cut back.
        const double Thick = CutBack - (3.0 * Cell);

        Assert.True(Math.Abs(Step(Left, Thick)) < allowed, $"a step of {Step(Left, Thick):F4} V into the thick half");
        Assert.True(Math.Abs(Step(Right, Thick)) < allowed, $"a step of {Step(Right, Thick):F4} V out of the thick half");
        Assert.Equal(Applied, Read(0.5 * (Left + Right), Thick), 1e-9);

        // In the quarter of a cell where the inside is joined to the outside, the field is the
        // slope of the potential read there.
        var across = 1e-4 * Cell;
        var slope = (Read(Right - (0.1 * Cell) + across, Thick) - Read(Right - (0.1 * Cell) - across, Thick)) / (2.0 * across);
        var pushed = field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(Right - (0.1 * Cell), Thick, 0.0)).X;

        output.WriteLine($"a tenth of a cell inside the thick half's far face the field is {pushed:F1} V/m and the potential's slope {slope:F1} V/m");

        Assert.True(Math.Abs(slope) > 50.0, $"nothing to join: the potential's slope there is {slope:F2} V/m");
        Assert.Equal(-slope, pushed, Math.Abs(slope) * 1e-3);

        // The thin half, well above it: the nodes as solved, on both sides of both faces.
        const double Above = CutBack + (4.0 * Cell);

        var within = Read(0.5 * (Left + Thin), Above);

        output.WriteLine(
            $"through the thin half the potential steps by {Step(Left, Above):E2} V going in and {Step(Thin, Above):E2} V coming out, "
            + $"and reads {within:F3} V inside a grid at {Applied:F0}");

        Assert.True(Math.Abs(Step(Left, Above)) < allowed, $"a step of {Step(Left, Above):F4} V into the thin half");
        Assert.True(Math.Abs(Step(Thin, Above)) < allowed, $"a step of {Step(Thin, Above):F4} V out of the thin half");
        Assert.True(Math.Abs(within - Applied) > 1.0, $"the thin half reads {within:F4} V, the grid's own potential, where its cells are read as solved");
    }

    /// <summary>
    /// A grid whose face is written on a line of nodes is the grid's from that line on, though
    /// the node is a rounding from where the face was written.
    /// </summary>
    /// <remarks>
    /// The mesh's forty-fourth node from a millimeter below zero, a quarter of a millimeter
    /// apart, is at 0.009999999999999998 and the face was written at 0.01. The mask fixes that
    /// node as the grid's, by a comparison with a billionth of a cell to spare. Asked exactly
    /// whether that corner was inside the grid, the cell between the face and the next line was
    /// not wholly the grid's, and was read from the nodes as solved: half the gap's field just
    /// inside the face and 1.8 V from the grid's potential a third of the way across the cell,
    /// with the test of the same thing on a mesh from zero - whose nodes are exact - passing.
    /// Found by a flight that did not move when it should have.
    /// </remarks>
    [Fact]
    public void AGridWrittenOnALineOfNodesIsTheGridsFromThatLineOn()
    {
        const double Cell = 0.00025;
        const double Face = 0.010;

        CompiledElectrode Plate(string name, double from, double to, double potential, bool transparent = false) => new()
        {
            Name = name, Shape = ElectrodeShape.Rectangle,
            MinX = from, MaxX = to, MinY = -0.005, MaxY = 0.005, Potential = potential, Transparent = transparent,
        };

        var solve = new CompiledSolvedField
        {
            MinX = -0.001,
            MinY = -0.004,
            MaxX = 0.031,
            MaxY = 0.004,
            CellSize = Cell,
            BottomEdge = BoundaryKind.Neumann,
            TopEdge = BoundaryKind.Neumann,
            Tolerance = 1e-12,
            Electrodes = [Plate("plate", -0.002, 0.0, Applied), Plate("grid", Face, Face + (2.0 * Cell), 0.0, transparent: true), Plate("back", 0.030, 0.032, 0.0)],
        };

        var mesh = GeometryBuilder.BuildGrid(solve);

        // The case: a node the face was written on, and not exactly there.
        Assert.NotEqual(Face, mesh.X(44));
        Assert.Equal(Face, mesh.X(44), 1e-15);

        var field = GeometryBuilder.Build(solve).Field;
        var gap = Applied / Face;

        foreach (var inside in new[] { 1e-9, 1e-6, 0.1 * Cell, 0.4 * Cell, 0.9 * Cell, 1.5 * Cell })
        {
            var at = new Einzel.Core.Geometry.Vec3(Face + inside, 0.0003, 0.0);

            output.WriteLine($"{inside / Cell:F4} cells inside the face: {field.PotentialAt(in at):E2} V and {field.ElectricFieldAt(in at).Length:E2} V/m");

            Assert.Equal(0.0, field.PotentialAt(in at), 1e-6);
            Assert.True(field.ElectricFieldAt(in at).Length < 1e-6 * gap, $"a field of {field.ElectricFieldAt(in at).Length:E2} V/m {inside / Cell:F4} cells inside the grid");
        }

        // And the gap's own field up to the face.
        Assert.Equal(gap, field.ElectricFieldAt(new Einzel.Core.Geometry.Vec3(Face - (0.02 * Cell), 0.0003, 0.0)).X, gap * 1e-6);
    }
}
