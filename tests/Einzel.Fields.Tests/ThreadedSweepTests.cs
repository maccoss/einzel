using System.Runtime.InteropServices;

using Einzel.Core.Model;
using Einzel.Fields.Solved;

using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A volume solve whose loops are spread across threads is the solve on one thread, to the bit.
/// </summary>
/// <remarks>
/// <para>
/// The solver shares out the rows of a level across threads wherever the result cannot depend
/// on the order rows are taken in: one color of the seven-point red-black sweep, the residual's
/// values, and the transfers between levels (<see cref="SweepThreads"/>). "Cannot depend" is a
/// claim about every one of those loops, so it is tested on whole solves, where any of them
/// going wrong moves the potential, the residual or the cycle count.
/// </para>
/// <para>
/// <b>The number of threads is forced, not taken from the machine</b>, and so is the smallest
/// level threaded, which is set to nothing: every level of every cycle goes through the
/// threaded loops, down to the twenty-seven node bottom of a Galerkin hierarchy. A runner with
/// four cores then runs these exactly as a workstation with sixteen does, short of how many
/// rows are in flight at one instant.
/// </para>
/// <para>
/// And the sweep that is <em>not</em> threaded has a test saying why: a Galerkin level's
/// twenty-seven point sweep reads nodes of its own parity, so its result depends on its loop's
/// order, shown here by taking the planes in the other order.
/// </para>
/// </remarks>
public sealed class ThreadedSweepTests(ITestOutputHelper output)
{
    /// <summary>The geometries, and the hierarchy each is solved on.</summary>
    /// <returns>A name, and whether to ask for the Galerkin hierarchy; null leaves it to the solver.</returns>
    public static TheoryData<string, bool?, int> Solves()
    {
        var rows = new TheoryData<string, bool?, int>();

        foreach (var degree in new[] { 2, 3, 4, 16 })
        {
            rows.Add("plates", null, degree);
            rows.Add("sphere", null, degree);
            rows.Add("mirrored", true, degree);
            rows.Add("mirrored", false, degree);
        }

        return rows;
    }

    /// <summary>
    /// Forced onto several threads at every level, a solve returns the potential, the residuals
    /// and the cycle count it returns on one.
    /// </summary>
    /// <param name="name">Which geometry.</param>
    /// <param name="galerkin">Which hierarchy, or null for the solver's own choice.</param>
    /// <param name="degree">How many threads.</param>
    [Theory]
    [MemberData(nameof(Solves))]
    public void AThreadedSolveIsTheSerialSolveToTheBit(string name, bool? galerkin, int degree)
    {
        var (serial, said) = Solve(name, galerkin, new SweepThreads.Forced(1, 0));
        var (threaded, saidThreaded) = Solve(name, galerkin, new SweepThreads.Forced(degree, 0));

        output.WriteLine(
            $"{name}: {serial.Grid.NodeCount:N0} nodes, galerkin {said.Galerkin}, {said.Levels} level(s) below the finest, "
            + $"coarsest {said.CoarsestNodes:N0}, {said.Cycles} cycles, {said.Sweeps} sweeps; residual "
            + $"{said.FinalResidual:R} on one thread and {saidThreaded.FinalResidual:R} on {degree}");

        // Which hierarchy each geometry is here to exercise, so that neither goes untested
        // because the solver's choice moved.
        Assert.Equal(name != "sphere" && galerkin != false, said.Galerkin);
        Assert.True(said.Converged, "the solve did not converge, so it is not the solve a run makes");
        Assert.True(said.Levels >= 1, "no coarse level, so no transfer was exercised");

        Assert.Equal(said.Cycles, saidThreaded.Cycles);
        Assert.Equal(said.Sweeps, saidThreaded.Sweeps);
        Assert.Equal(said.Levels, saidThreaded.Levels);
        Assert.Equal(said.Galerkin, saidThreaded.Galerkin);
        Assert.Equal(Bits(said.InitialResidual), Bits(saidThreaded.InitialResidual));
        Assert.Equal(Bits(said.FinalResidual), Bits(saidThreaded.FinalResidual));

        Assert.Equal(0, NodesThatDiffer(serial, threaded));
    }

    /// <summary>
    /// Left to the machine - its processors and the shipped smallest level - a solve is the solve
    /// on one thread.
    /// </summary>
    /// <param name="name">Which geometry.</param>
    [Theory]
    [InlineData("plates")]
    [InlineData("sphere")]
    public void ASolveAsShippedIsTheSerialSolveToTheBit(string name)
    {
        var (serial, said) = Solve(name, null, new SweepThreads.Forced(1, 0));
        var (shipped, saidShipped) = Solve(name, null, null);

        output.WriteLine(
            $"{name}: {Environment.ProcessorCount} processor(s), levels of {SweepThreads.MinimumNodes:N0} nodes "
            + $"and more threaded; {said.Cycles} cycles either way");

        Assert.Equal(said.Cycles, saidShipped.Cycles);
        Assert.Equal(Bits(said.FinalResidual), Bits(saidShipped.FinalResidual));
        Assert.Equal(0, NodesThatDiffer(serial, shipped));
    }

    /// <summary>
    /// Both channels of a driven geometry, built through the builder a run uses, are the same on
    /// several threads as on one.
    /// </summary>
    [Fact]
    public void ADrivenBuildIsTheSameOnSeveralThreads()
    {
        var geometry = SolveMemoryTests.TwoChannelPlates(0.0005);

        IReadOnlyList<GeometryBuilder3D.ChannelSolve> Build(SweepThreads.Forced forced)
        {
            SweepThreads.ForTest.Value = forced;

            try
            {
                return GeometryBuilder3D.SolveChannels(geometry);
            }
            finally
            {
                SweepThreads.ForTest.Value = null;
            }
        }

        var serial = Build(new SweepThreads.Forced(1, 0));
        var threaded = Build(new SweepThreads.Forced(5, 0));

        Assert.Equal(2, serial.Count);
        Assert.Equal(serial.Count, threaded.Count);

        for (var channel = 0; channel < serial.Count; channel++)
        {
            Assert.Equal(serial[channel].Report.Cycles, threaded[channel].Report.Cycles);
            Assert.Equal(Bits(serial[channel].Report.FinalResidual), Bits(threaded[channel].Report.FinalResidual));
            Assert.Equal(0, NodesThatDiffer(serial[channel].Potential, threaded[channel].Potential));
        }
    }

    /// <summary>
    /// On one thread a sweep and a residual allocate nothing; shared out, they allocate the loop
    /// they are handed to, which is the control that this can see an allocation.
    /// </summary>
    /// <remarks>
    /// The threaded loops hold a lambda, and a lambda's captures are allocated when the method
    /// holding it is entered, whichever branch is taken. So each is a method of its own, and
    /// this is what fails when one is written back into the loop it serves.
    /// </remarks>
    [Fact]
    public void OnOneThreadASweepAllocatesNothing()
    {
        var geometry = SolveMemoryTests.Sphere(0.000625);
        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var mask = GeometryBuilder3D.BuildMask(geometry, grid);

        var potential = new ScalarField3D(grid);
        var source = new ScalarField3D(grid);
        var residual = new ScalarField3D(grid);

        mask.ApplyTo(potential);

        long Allocated(SweepThreads.Forced forced)
        {
            SweepThreads.ForTest.Value = forced;

            try
            {
                var before = GC.GetAllocatedBytesForCurrentThread();

                for (var sweep = 0; sweep < 8; sweep++)
                {
                    PoissonSolver3D.SmoothForTest(potential, source, mask);
                    PoissonSolver3D.ResidualForTest(potential, source, mask, residual);
                }

                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            finally
            {
                SweepThreads.ForTest.Value = null;
            }
        }

        // Once before anything is counted, so that compiling the loops is in no window; and the
        // least of five windows, since the runtime charges one-off work to whichever it lands in.
        Allocated(new SweepThreads.Forced(1, 0));
        Allocated(new SweepThreads.Forced(4, 0));

        var onOne = Enumerable.Range(0, 5).Select(_ => Allocated(new SweepThreads.Forced(1, 0))).Min();
        var onFour = Enumerable.Range(0, 5).Select(_ => Allocated(new SweepThreads.Forced(4, 0))).Min();

        output.WriteLine($"eight sweeps and residuals: {onOne} bytes on one thread, {onFour} bytes shared across four");

        Assert.Equal(0, onOne);
        Assert.True(onFour > 0, "the threaded loops allocated nothing on this thread, so this cannot see a closure");
    }

    /// <summary>
    /// One processor, or a level under the smallest worth sharing out, is the serial path; a
    /// forced degree is used as given.
    /// </summary>
    [Fact]
    public void OneProcessorOrASmallLevelIsSweptOnOneThread()
    {
        Assert.Equal(1, SweepThreads.DegreeFor(1_000_000, processors: 1, SweepThreads.MinimumNodes));
        Assert.Equal(1, SweepThreads.DegreeFor(SweepThreads.MinimumNodes - 1, processors: 16, SweepThreads.MinimumNodes));
        Assert.Equal(16, SweepThreads.DegreeFor(SweepThreads.MinimumNodes, processors: 16, SweepThreads.MinimumNodes));
        Assert.Equal(4, SweepThreads.DegreeFor(1_000_000, processors: 4, SweepThreads.MinimumNodes));

        SweepThreads.ForTest.Value = new SweepThreads.Forced(3, 100);

        try
        {
            Assert.Equal(3, SweepThreads.DegreeFor(100));
            Assert.Equal(1, SweepThreads.DegreeFor(99));
        }
        finally
        {
            SweepThreads.ForTest.Value = null;
        }

        Assert.Equal(
            Environment.ProcessorCount > 1 ? Environment.ProcessorCount : 1,
            SweepThreads.DegreeFor(SweepThreads.MinimumNodes));
    }

    /// <summary>
    /// The loop over rows visits every row of a grid exactly once, whatever the grid's shape.
    /// </summary>
    [Fact]
    public void EveryRowIsVisitedOnce()
    {
        foreach (var (countX, countY, countZ) in new[] { (5, 3, 9), (3, 17, 3), (9, 3, 33), (3, 64, 64) })
        {
            var grid = new Grid3D(0.0, 0.0, 0.0, 1.0, 1.0, 1.0, countX, countY, countZ);
            var visits = new int[countY * countZ];

            SweepThreads.OverRows(grid, 7, (j, k) => Interlocked.Increment(ref visits[j + (countY * k)]));

            Assert.All(visits, count => Assert.Equal(1, count));
        }
    }

    /// <summary>
    /// A Galerkin level's sweep depends on the order of its loop, which is why it is not shared
    /// out: the same sweep with its planes taken in the other order is another iterate.
    /// </summary>
    /// <remarks>
    /// The sweep is written out again here, in the solver's order and in the other, and the
    /// first is held to the solver's own to the bit - so what is reordered is the solver's sweep
    /// and not something like it. The seven-point sweep of the finest level passes the same
    /// reordering unchanged, which is the control: it is what two colors buy, and a
    /// twenty-seven point row does not have it, because its twelve edge neighbors have the
    /// node's own parity.
    /// </remarks>
    [Fact]
    public void AGalerkinSweepDependsOnItsOrderAndASevenPointSweepDoesNot()
    {
        var geometry = SolveMemoryTests.Plates(0.0005);
        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var mask = GeometryBuilder3D.BuildMask(geometry, grid);

        var potential = new ScalarField3D(grid);
        mask.ApplyTo(potential);

        var level = GalerkinOperator3D.Form(OperatorStencil3D.Assemble(mask, potential), mask, grid.Coarsen());

        // The reason, counted: rows that read a node of their own parity.
        var coupled = 0;

        for (var node = 0; node < level.Grid.NodeCount; node++)
        {
            for (var entry = 0; entry < GalerkinOperator3D.Entries; entry++)
            {
                var (di, dj, dk) = GalerkinOperator3D.Offset(entry);

                if (entry != GalerkinOperator3D.Centre && ((di + dj + dk) & 1) == 0 && level.Coefficient((int)node, entry) != 0.0)
                {
                    coupled++;
                    break;
                }
            }
        }

        Assert.True(coupled > 0, "no row reads a node of its own parity, so this level would be order-independent");

        var rhs = Noise(level.Grid, 17);
        var start = Noise(level.Grid, 29);

        var solver = Copy(start);
        GalerkinHierarchy3D.SmoothForTest(level, solver, rhs);

        var inOrder = Copy(start);
        GalerkinSweep(level, inOrder, rhs, planesAscending: true);

        var reversed = Copy(start);
        GalerkinSweep(level, reversed, rhs, planesAscending: false);

        var differing = NodesThatDiffer(inOrder, reversed);

        output.WriteLine(
            $"first Galerkin level, {level.Grid.NodeCount:N0} nodes: {coupled:N0} rows read their own parity; "
            + $"with the planes taken in the other order {differing:N0} nodes differ");

        Assert.Equal(0, NodesThatDiffer(solver, inOrder));
        Assert.True(differing > 0, "the Galerkin sweep gave the same bits in either order");

        // The control: the finest level's seven-point sweep, forwards on one thread and shared
        // out across five, from the same start.
        var source = Noise(grid, 41);
        var fineStart = Noise(grid, 53);
        mask.ApplyTo(fineStart);

        var onOne = Copy(fineStart);
        var onFive = Copy(fineStart);

        SweepThreads.ForTest.Value = new SweepThreads.Forced(1, 0);

        try
        {
            PoissonSolver3D.SmoothForTest(onOne, source, mask);

            SweepThreads.ForTest.Value = new SweepThreads.Forced(5, 0);

            PoissonSolver3D.SmoothForTest(onFive, source, mask);
        }
        finally
        {
            SweepThreads.ForTest.Value = null;
        }

        Assert.True(NodesThatDiffer(fineStart, onOne) > 0, "the sweep changed nothing, so it compared nothing");
        Assert.Equal(0, NodesThatDiffer(onOne, onFive));
    }

    /// <summary>The solver's Galerkin sweep written out again, with the order of its planes a choice.</summary>
    private static void GalerkinSweep(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs, bool planesAscending)
    {
        var grid = op.Grid;

        for (var color = 0; color < 2; color++)
        {
            for (var plane = 0; plane < grid.CountZ; plane++)
            {
                var k = planesAscending ? plane : grid.CountZ - 1 - plane;

                for (var j = 0; j < grid.CountY; j++)
                {
                    for (var i = 0; i < grid.CountX; i++)
                    {
                        if (((i + j + k) & 1) != color)
                        {
                            continue;
                        }

                        var node = grid.Index(i, j, k);
                        var diagonal = op.Diagonal(node);

                        if (diagonal == 0.0)
                        {
                            continue;
                        }

                        var sum = rhs[i, j, k];

                        for (var entry = 0; entry < GalerkinOperator3D.Entries; entry++)
                        {
                            var coefficient = op.Coefficient(node, entry);

                            if (entry == GalerkinOperator3D.Centre || coefficient == 0.0)
                            {
                                continue;
                            }

                            var (di, dj, dk) = GalerkinOperator3D.Offset(entry);

                            var ni = i + di;
                            var nj = j + dj;
                            var nk = k + dk;

                            if (ni < 0 || nj < 0 || nk < 0
                                || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ)
                            {
                                continue;
                            }

                            sum += coefficient * solution[ni, nj, nk];
                        }

                        solution[i, j, k] = -sum / diagonal;
                    }
                }
            }
        }
    }

    private static (ScalarField3D Potential, SolveReport Report) Solve(
        string name, bool? galerkin, SweepThreads.Forced? forced)
    {
        var geometry = name switch
        {
            "plates" => SolveMemoryTests.Plates(0.0005),
            "sphere" => SolveMemoryTests.Sphere(0.000625),
            _ => Mirrored(),
        };

        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var mask = GeometryBuilder3D.BuildMask(geometry, grid);

        // A charge density for the geometry that has mirrors, so the right-hand side is
        // exercised as well; none for the two that are solved as a run solves them.
        var source = name == "mirrored" ? Noise(grid, 7) : null;

        SweepThreads.ForTest.Value = forced;

        try
        {
            return PoissonSolver3D.Solve(
                mask, 1e-10, 200, GeometryBuilder3D.Coarsener(geometry), source: source, galerkin: galerkin);
        }
        finally
        {
            SweepThreads.ForTest.Value = null;
        }
    }

    /// <summary>
    /// An off-center sphere in a box of three different spacings with three mirror faces, so the
    /// aspect factors and the reflected ghost nodes are in the sweeps.
    /// </summary>
    private static Geometry3D Mirrored() => new(
        0.0, 0.0, 0.0, 0.016, 0.010, 0.006, 0.0005,
        [
            new CompiledElectrode3D
            {
                Name = "ball",
                Shape = Electrode3DShape.Sphere,
                CentreX = 0.0062,
                CentreY = 0.0041,
                CentreZ = 0.0033,
                Radius = 0.0017,
                Potential = 100.0,
            },
        ])
    {
        Faces =
        [
            EdgeCondition.Dirichlet, EdgeCondition.Neumann,
            EdgeCondition.Neumann, EdgeCondition.Dirichlet,
            EdgeCondition.Dirichlet, EdgeCondition.Neumann,
        ],
    };

    /// <summary>Values that follow no pattern of the grid, the same on every run.</summary>
    private static ScalarField3D Noise(Grid3D grid, uint seed)
    {
        var field = new ScalarField3D(grid);
        var values = field.Values;
        var state = seed;

        for (var node = 0; node < values.Length; node++)
        {
            state = (state * 1664525u) + 1013904223u;
            values[node] = ((state >> 8) / (double)(1 << 24)) - 0.5;
        }

        return field;
    }

    private static ScalarField3D Copy(ScalarField3D field) => field.Clone();

    private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    /// <summary>How many nodes of two fields differ in any bit.</summary>
    private static int NodesThatDiffer(ScalarField3D one, ScalarField3D other)
    {
        var a = MemoryMarshal.Cast<double, long>(one.Values);
        var b = MemoryMarshal.Cast<double, long>(other.Values);

        Assert.Equal(a.Length, b.Length);

        var differing = 0;

        for (var node = 0; node < a.Length; node++)
        {
            if (a[node] != b[node])
            {
                differing++;
            }
        }

        return differing;
    }
}
