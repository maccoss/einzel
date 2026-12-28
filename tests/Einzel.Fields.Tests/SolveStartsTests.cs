using Einzel.Core.Model;
using Einzel.Fields.Solved;

using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A solve that starts from another field ends where one from nothing does, whatever it started from.
/// </summary>
public sealed class SolveStartsTests(ITestOutputHelper output)
{
    private const double Tolerance = 1e-9;

    private static Geometry3D Volume(double applied = 1000.0) => new(
        0.0, 0.0, 0.0, 0.032, 0.032, 0.032, 0.001,
        [
            new CompiledElectrode3D
            {
                Name = "block", Shape = Electrode3DShape.Box,
                MinX = 0.0103, MaxX = 0.0207, MinY = 0.0103, MaxY = 0.0207, MinZ = 0.0103, MaxZ = 0.0207,
                Potential = applied,
            },
        ],
        Tolerance);

    private static DirichletMask Plane()
    {
        var grid = new Grid2D(0.0, 0.0, 0.001, 0.001, 65, 65);
        var mask = new DirichletMask(grid);
        mask.FixDirichletEdges((_, _) => 0.0);
        mask.FixRectangle(20, 20, 30, 40, 1000.0);

        return mask;
    }

    private (double[] Values, SolveReport Report) Solve(bool volume, double[]? nearby)
    {
        SolveReport report;
        double[] values;

        if (volume)
        {
            var geometry = Volume();
            var mask = GeometryBuilder3D.BuildMask(geometry, GeometryBuilder3D.BuildGrid(geometry));
            var solved = PoissonSolver3D.Solve(mask, Tolerance, 200, GeometryBuilder3D.Coarsener(geometry), nearby: nearby);
            (values, report) = (solved.Potential.Values.ToArray(), solved.Report);
        }
        else
        {
            var solved = PoissonSolver2D.Solve(Plane(), Tolerance, 400, nearby: nearby);
            (values, report) = (solved.Potential.Values.ToArray(), solved.Report);
        }

        output.WriteLine($"{(volume ? "volume" : "plane")}: {report.Cycles} cycles, {report.InitialResidual:E3} to {report.FinalResidual:E3}");
        Assert.True(report.Converged);

        return (values, report);
    }

    // In volts, of 1000: a residual a billionth of the first leaves a few hundred-thousandths of one.
    private static double Worst(double[] one, double[] other) => one.Zip(other, (a, b) => Math.Abs(a - b)).Max();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABadStartCostsCyclesAndNotAccuracy(bool volume)
    {
        var (cold, from) = Solve(volume, null);

        // A thousand times the applied potential, everywhere: the residual it starts with is far over the
        // usual one, and a tolerance relative to that would stop early.
        var (rough, bad) = Solve(volume, [.. cold.Select(_ => 1e6)]);

        Assert.Equal(from.InitialResidual, bad.InitialResidual);
        Assert.True(bad.FinalResidual <= Tolerance * from.InitialResidual);
        Assert.True(bad.Cycles > from.Cycles);
        Assert.InRange(Worst(cold, rough), 0.0, 1e-4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGoodStartIsNotAskedForMoreDigits(bool volume)
    {
        var (cold, from) = Solve(volume, null);
        var (near, good) = Solve(volume, [.. cold.Select(v => v * 1.0001)]);

        Assert.InRange(good.Cycles, 1, from.Cycles - 2);
        Assert.InRange(Worst(cold, near), 0.0, 1e-4);

        // The answer itself: nothing is left to do.
        var (same, done) = Solve(volume, cold);

        Assert.Equal(0, done.Cycles);
        Assert.Equal(cold, same);
    }

    [Fact]
    public void ASolveThatStoppedShortIsNotStartedFrom()
    {
        var grid = new Grid2D(0.0, 0.0, 1.0, 1.0, 3, 3);
        var kept = new SolvedPotentials();
        kept.Keep(0, grid, new double[9], converged: false);
        kept.Keep(1, grid, new double[9], converged: true);

        Assert.Null(kept.On(grid, 0));
        Assert.NotNull(kept.On(grid, 1));
        Assert.Null(kept.On(new Grid2D(0.0, 0.0, 1.0, 1.0001, 3, 3), 1));
        Assert.Null(kept.On(new Grid2D(0.1, 0.0, 1.0, 1.0, 3, 3), 1));
    }
}
