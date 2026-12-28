using Einzel.Core.Model;
using Einzel.Fields.Solved;

using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A volume solve whose first choice of coarse levels fails finishes on the other one.
/// </summary>
/// <remarks>
/// <para>
/// The solver has two hierarchies: coarse levels rebuilt from the geometry, cheap and tried
/// first where they reach a small bottom, and coarse levels formed from the fine operator,
/// which hold three times the memory and converge on everything tried. The choice is made
/// from the geometry before anything is solved, and it can be wrong: a bar running through a
/// slab whose two large faces are mirrors is given the cheap hierarchy, and on it the residual
/// stops falling after one cycle. The solve then gave up at 45 percent of its first residual
/// after four cycles and reported that it had not converged, on a geometry the other hierarchy
/// solves in ten.
/// </para>
/// <para>
/// Found by solving a cross-section's square as a prism in a volume, to compare the two
/// interpolants; nothing shipped is such a geometry.
/// </para>
/// </remarks>
public sealed class HierarchyFallbackTests(ITestOutputHelper output)
{
    private const double Cell = 0.04 / 64;
    private const double Applied = 1000.0;

    /// <summary>A square bar along z in a slab 40 mm square, grounded round its edge, mirrors above and below.</summary>
    private static Geometry3D Bar(double startX, double startY, int thick = 8)
    {
        var body = new CompiledElectrode3D
        {
            Name = "bar", Shape = Electrode3DShape.Box,
            MinX = startX * Cell, MaxX = (startX + 9.4) * Cell,
            MinY = startY * Cell, MaxY = (startY + 9.4) * Cell,
            MinZ = -1.0, MaxZ = 1.0,
            Potential = Applied,
        };

        var mirror = EdgeCondition.Neumann;
        var ground = EdgeCondition.Dirichlet;

        return new Geometry3D(0.0, 0.0, 0.0, 0.04, 0.04, thick * Cell, Cell, [body], 1e-9)
        {
            Faces = [ground, ground, ground, ground, mirror, mirror],
        };
    }

    private (ScalarField3D Potential, SolveReport Report) Solve(
        Geometry3D geometry, bool? galerkin, string what, bool rebuiltFirst = false)
    {
        PoissonSolver3D.RebuiltFirstForTest.Value = rebuiltFirst;

        var mask = GeometryBuilder3D.BuildMask(geometry, GeometryBuilder3D.BuildGrid(geometry));
        var solved = PoissonSolver3D.Solve(
            mask, geometry.Tolerance, 200, GeometryBuilder3D.Coarsener(geometry), galerkin: galerkin);

        var report = solved.Report;

        output.WriteLine(
            $"{what}: converged {report.Converged} after {report.Cycles} cycles at {report.FinalResidual / report.InitialResidual:E2}, "
            + $"from the fine operator {report.Galerkin}, switched {report.SwitchedHierarchy}");

        return solved;
    }

    private static double WorstDifference(ScalarField3D a, ScalarField3D b)
    {
        var worst = 0.0;

        for (var n = 0; n < a.Values.Length; n++)
        {
            worst = Math.Max(worst, Math.Abs(a.Values[n] - b.Values[n]));
        }

        return worst;
    }

    /// <summary>
    /// The bar off the planes of nodes: the cheap hierarchy stalls, and left to choose the
    /// solver finishes on the other and reaches the same field.
    /// </summary>
    [Theory]
    [InlineData(8)]
    [InlineData(32)]
    public void ASolveThatStallsFinishesOnTheOtherHierarchy(int thick)
    {
        var geometry = Bar(20.3, 14.4, thick);

        var cheap = Solve(geometry, galerkin: false, "rebuilt from the geometry");
        var robust = Solve(geometry, galerkin: true, "formed from the fine operator");
        var chosen = Solve(geometry, galerkin: null, "started on the cheap one", rebuiltFirst: true);

        // The defect the fallback is for, held so that it is known when the cheap hierarchy
        // is repaired: this assertion fails on that day and the fallback loses its example.
        Assert.False(cheap.Report.Converged, "the hierarchy rebuilt from the geometry now converges on the bar");
        Assert.False(cheap.Report.SwitchedHierarchy, "a caller that names a hierarchy gets that one");
        Assert.True(cheap.Report.Cycles < 10, $"it gave up after {cheap.Report.Cycles} cycles, so it ran out of cycles and did not stall");

        Assert.True(robust.Report.Converged);
        Assert.False(robust.Report.SwitchedHierarchy);

        Assert.True(chosen.Report.Converged, "left to choose, the solver did not converge on the bar");
        Assert.True(chosen.Report.SwitchedHierarchy);
        Assert.True(chosen.Report.Galerkin);

        var apart = WorstDifference(chosen.Potential, robust.Potential);

        output.WriteLine($"the two converged fields differ by at most {apart:E2} V of {Applied:F0}");

        Assert.True(apart < 1e-4, $"the field after the switch is {apart:E2} V from the field solved on the fine operator's hierarchy alone");
    }

    /// <summary>
    /// A solve that does not stall but runs out of cycles is finished the same way: the bar
    /// with two of its faces on planes of nodes, which the cheap hierarchy takes to two parts
    /// in ten million in its two hundred cycles.
    /// </summary>
    [Fact]
    public void ASolveThatRunsOutOfCyclesFinishesOnTheOtherHierarchy()
    {
        var bar = Bar(20.3, 14.4, thick: 16);
        var body = bar.Electrodes[0] with { MinX = 20.0 * Cell, MaxX = 30.0 * Cell };
        var geometry = bar with { Electrodes = [body] };

        var cheap = Solve(geometry, galerkin: false, "rebuilt from the geometry");
        var chosen = Solve(geometry, galerkin: null, "started on the cheap one", rebuiltFirst: true);

        Assert.False(cheap.Report.Converged, "the hierarchy rebuilt from the geometry now converges here");
        Assert.Equal(200, cheap.Report.Cycles);

        Assert.True(chosen.Report.Converged);
        Assert.True(chosen.Report.SwitchedHierarchy);
        Assert.True(chosen.Report.Cycles > 200, "the second hierarchy has a cycle budget of its own");
    }

    /// <summary>
    /// The control: a solve the cheap hierarchy converges on does not switch, and is the solve
    /// it always was, to the bit.
    /// </summary>
    [Fact]
    public void ASolveThatConvergesIsUntouched()
    {
        var body = new CompiledElectrode3D
        {
            Name = "cube", Shape = Electrode3DShape.Box,
            MinX = -0.0040, MaxX = 0.0042, MinY = -0.0043, MaxY = 0.0039, MinZ = -0.00517, MaxZ = 0.00543,
            Potential = Applied,
        };

        var geometry = new Geometry3D(-0.01, -0.01, -0.01, 0.01, 0.01, 0.01, 0.000625, [body], 1e-9);

        var cheap = Solve(geometry, galerkin: false, "rebuilt from the geometry");
        var chosen = Solve(geometry, galerkin: null, "started on the cheap one", rebuiltFirst: true);

        Assert.True(cheap.Report.Converged);
        Assert.True(chosen.Report.Converged);
        Assert.False(chosen.Report.Galerkin);
        Assert.False(chosen.Report.SwitchedHierarchy);
        Assert.Equal(cheap.Report.Cycles, chosen.Report.Cycles);
        Assert.Equal(0.0, WorstDifference(cheap.Potential, chosen.Potential));
    }

    /// <summary>
    /// Through the builder, which is how a run reaches the solver: metal in the box is solved on
    /// the hierarchy formed from the operator from the start, and nothing has to be finished.
    /// </summary>
    [Fact]
    public void ARunStartsOnTheHierarchyThatHolds()
    {
        var (_, report) = GeometryBuilder3D.Build(Bar(20.3, 14.4));

        Assert.True(report.Converged, $"the bar stopped at {report.FinalResidual / report.InitialResidual:E2} after {report.Cycles} cycles");
        Assert.True(report.Galerkin);
        Assert.False(report.SwitchedHierarchy);
        Assert.True(report.Cycles <= 12, $"it took {report.Cycles} cycles");
    }

    /// <summary>
    /// A solve's cycles do not depend on the mesh, which is what lets its time be told from a
    /// coarser one's.
    /// </summary>
    /// <remarks>
    /// The block and ball in a box took 43 cycles at one cell and 61 at half of it on the levels
    /// rebuilt from the geometry, which had a bottom small enough to be chosen; a segmented
    /// quadrupole 14 and 72, and a sweep of it took half as long again as its estimate.
    /// </remarks>
    [Fact]
    public void TheCyclesOfASolveDoNotDependOnTheMesh()
    {
        var block = new CompiledElectrode3D
        {
            Name = "block", Shape = Electrode3DShape.Box,
            MinX = 0.0035, MaxX = 0.0065, MinY = 0.0026, MaxY = 0.0036, MinZ = -0.0009, MaxZ = 0.0009,
            Potential = Applied,
        };

        var cycles = new List<int>();

        foreach (var cell in new[] { 0.0002, 0.0001 })
        {
            var geometry = new Geometry3D(0.0, -0.002, -0.002, 0.01, 0.005, 0.002, cell, [block], 1e-7);
            var cheap = Solve(geometry, galerkin: false, "rebuilt from the geometry").Report;
            var (_, report) = GeometryBuilder3D.BuildField(geometry);

            output.WriteLine($"cell {cell * 1e3} mm: a run takes {report.Cycles} cycles");
            Assert.True(cheap.Cycles > 2 * report.Cycles || !cheap.Converged, "the cheap hierarchy is no worse here, so this shows nothing");
            cycles.Add(report.Cycles);
        }

        Assert.All(cycles, count => Assert.InRange(count, 5, 14));
        Assert.InRange(cycles[1] - cycles[0], -3, 3);
    }

    /// <summary>
    /// A box thin on one axis between mirrors, whose descent stops at a bottom level thousands of
    /// nodes across, takes as few cycles as any other.
    /// </summary>
    /// <remarks>
    /// With only the bottom's few sweeps these ran out of their two hundred cycles, or took a
    /// hundred, where the hierarchy rebuilt from the geometry had taken tens.
    /// </remarks>
    [Theory]
    [InlineData(128, 128, "slab between mirrors")]
    [InlineData(128, 128, "quarter of a slab")]
    [InlineData(256, 32, "duct")]
    [InlineData(512, 4, "rail")]
    public void AThinBoxBetweenMirrorsConverges(int alongX, int alongY, string shape)
    {
        var (mirror, ground) = (EdgeCondition.Neumann, EdgeCondition.Dirichlet);
        var quarter = shape.StartsWith("quarter", StringComparison.Ordinal);

        var bar = new CompiledElectrode3D
        {
            Name = "bar", Shape = Electrode3DShape.Box,
            MinX = quarter ? -1.0 : 50.3 * Cell, MaxX = (quarter ? 20.4 : 70.4) * Cell,
            MinY = quarter || alongY == 4 ? -1.0 : 10.2 * Cell, MaxY = (alongY == 4 ? 1.6 : 20.6) * Cell,
            MinZ = -1.0, MaxZ = 1.0,
            Potential = Applied,
        };

        var geometry = new Geometry3D(0.0, 0.0, 0.0, alongX * Cell, alongY * Cell, 4 * Cell, Cell, [bar], 1e-8)
        {
            Faces = quarter
                ? [mirror, ground, mirror, ground, mirror, mirror]
                : [ground, ground, mirror, mirror, mirror, mirror],
        };

        var (_, report) = Solve(geometry, galerkin: null, shape);

        output.WriteLine($"{report.Levels} level(s), the lowest {report.CoarsestNodes:N0} nodes, {report.Sweeps} sweeps");

        Assert.True(report.CoarsestNodes > 2000, "the bottom is small, so this shows nothing");
        Assert.True(report.Converged);
        Assert.False(report.SwitchedHierarchy);
        Assert.InRange(report.Cycles, 1, 15);
    }

    /// <summary>
    /// A start that already meets the tolerance forms no coarse levels, which a sweep of
    /// something the field does not depend on would pay for at every draw.
    /// </summary>
    [Fact]
    public void AStartThatIsAlreadySolvedFormsNoLevels()
    {
        var geometry = Bar(20.3, 14.4);
        var mask = GeometryBuilder3D.BuildMask(geometry, GeometryBuilder3D.BuildGrid(geometry));
        var (solved, _) = PoissonSolver3D.Solve(mask, 1e-10);

        using var reading = PhaseClock.Read(out var phases);

        var (_, report) = PoissonSolver3D.Solve(mask, 1e-8, nearby: solved.Values.ToArray());

        Assert.True(report.Converged);
        Assert.Equal(0, report.Cycles);
        Assert.Equal(mask.Grid.NodeCount, report.CoarsestNodes);
        Assert.Equal(0, phases.Count("coarse-operators"));

        // The control: a solve that has cycles to run does form them, under that name.
        _ = PoissonSolver3D.Solve(mask, 1e-8);
        Assert.Equal(1, phases.Count("coarse-operators"));
    }

    /// <summary>
    /// A grid two cells deep on one axis has no coarse level to be formed either way, and a solve
    /// of it that runs out of cycles says so rather than looking for one for ever.
    /// </summary>
    /// <remarks>
    /// The grid is made here because a model's is never fewer than four cells deep.
    /// </remarks>
    [Fact]
    public async Task ASolveWithNoOtherHierarchyStops()
    {
        var geometry = Bar(20.3, 14.4, thick: 2);
        var mask = GeometryBuilder3D.BuildMask(geometry, new Grid3D(0.0, 0.0, 0.0, Cell, Cell, Cell, 65, 65, 3));

        Assert.False(mask.Grid.CanCoarsen);

        var (_, report) = await Task.Run(() => PoissonSolver3D.Solve(mask, 1e-10, maximumCycles: 1)).WaitAsync(TimeSpan.FromMinutes(1));

        Assert.False(report.Converged);
        Assert.Equal(1, report.Cycles);
        Assert.False(report.SwitchedHierarchy);
    }

    /// <summary>Metal too thin to hold a node still takes the hierarchy its memory was stated for.</summary>
    [Fact]
    public void MetalThatHoldsNoNodeIsStillMetal()
    {
        var foil = new CompiledElectrode3D
        {
            Name = "foil", Shape = Electrode3DShape.Box,
            MinX = -0.004, MaxX = 0.004, MinY = -0.004, MaxY = 0.004, MinZ = 0.0002, MaxZ = 0.0004,
            Potential = Applied,
        };

        var geometry = new Geometry3D(-0.01, -0.01, -0.01, 0.01, 0.01, 0.01, 0.000625, [foil], 1e-9);
        var mask = GeometryBuilder3D.BuildMask(geometry, GeometryBuilder3D.BuildGrid(geometry));

        Assert.Equal(0, mask.InteriorFixedCount);
        Assert.True(mask.Cuts is { CutCount: > 0 });
        Assert.True(GeometryBuilder3D.Memory(geometry).Galerkin);

        var (_, report) = GeometryBuilder3D.BuildField(geometry);

        Assert.True(report.Galerkin);
        Assert.False(report.SwitchedHierarchy, "it began on the levels rebuilt from the geometry, which lose the foil");
    }
}
