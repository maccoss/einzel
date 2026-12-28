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
/// And the sweep that is shared out <em>in order</em> has a test saying why: a Galerkin level's
/// twenty-seven point sweep reads nodes of its own parity, so its result depends on its loop's
/// order, shown here by taking the planes in the other order. The loop that keeps the order is
/// tested by itself, row against neighboring row.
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
            rows.Add("sphere", false, degree);
            rows.Add("mirrored", true, degree);
            rows.Add("mirrored", false, degree);
            rows.Add("thin", null, degree);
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
        Assert.Equal(galerkin != false, said.Galerkin);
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

                if (entry != GalerkinOperator3D.Center && ((di + dj + dk) & 1) == 0 && level.Coefficient((int)node, entry) != 0.0)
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

    /// <summary>
    /// A Galerkin level's sweep shared out across threads is the sweep written out here, to the
    /// bit; and the operator it sweeps, formed on several threads, is the one formed on one.
    /// </summary>
    /// <param name="degree">How many threads.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(16)]
    public void AGalerkinLevelIsFormedAndSweptTheSameOnSeveralThreads(int degree)
    {
        var geometry = SolveMemoryTests.Plates(0.0005);
        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var mask = GeometryBuilder3D.BuildMask(geometry, grid);
        var fine = OperatorStencil3D.Assemble(mask, null);

        (GalerkinOperator3D First, GalerkinOperator3D Second) Form()
        {
            var first = GalerkinOperator3D.Form(fine, mask, grid.Coarsen());

            return (first, GalerkinOperator3D.Form(first, first.Grid.Coarsen()));
        }

        var one = Forced(new SweepThreads.Forced(1, 0), Form);
        var several = Forced(new SweepThreads.Forced(degree, 0), Form);

        Assert.True(one.First.Coefficients.ContainsAnyExcept(0.0), "an operator of zeros compares nothing");
        Assert.True(MemoryMarshal.AsBytes(one.First.Coefficients).SequenceEqual(MemoryMarshal.AsBytes(several.First.Coefficients)));
        Assert.True(MemoryMarshal.AsBytes(one.Second.Coefficients).SequenceEqual(MemoryMarshal.AsBytes(several.Second.Coefficients)));

        var rhs = Noise(one.First.Grid, 17);
        var written = Noise(one.First.Grid, 29);
        var threaded = Copy(written);

        // Several, since what a sweep gets wrong by a race it need not get wrong the first time.
        for (var sweep = 0; sweep < 20; sweep++)
        {
            GalerkinSweep(one.First, written, rhs, planesAscending: true);

            Forced(
                new SweepThreads.Forced(degree, 0),
                () =>
                {
                    GalerkinHierarchy3D.SmoothForTest(one.First, threaded, rhs);
                    return 0;
                });

            Assert.Equal(0, NodesThatDiffer(written, threaded));
        }
    }

    /// <summary>
    /// A coarse column copied from an earlier one that saw the same rows is the column worked out,
    /// to the bit, on every level of a hierarchy.
    /// </summary>
    /// <param name="name">Which geometry: thin plates, or a curved surface with cut arms, three spacings and mirror faces.</param>
    /// <param name="degree">How many threads, each of which keeps a column of its own.</param>
    [Theory]
    [InlineData("plates", 1)]
    [InlineData("plates", 5)]
    [InlineData("cut", 1)]
    [InlineData("cut", 5)]
    public void ACopiedCoarseColumnIsTheOneWorkedOut(string name, int degree)
    {
        var mask = CardCheck.Mesh();

        if (name == "plates")
        {
            var geometry = SolveMemoryTests.Plates(0.0005);

            mask = GeometryBuilder3D.BuildMask(geometry, GeometryBuilder3D.BuildGrid(geometry));
        }

        var fine = OperatorStencil3D.Assemble(mask, null);

        List<GalerkinOperator3D> Levels(bool copyRepeats)
        {
            var levels = new List<GalerkinOperator3D>
            {
                GalerkinOperator3D.Form(fine, mask, mask.Grid.Coarsen(), copyRepeats),
            };

            while (levels[^1].Grid.CanCoarsen)
            {
                levels.Add(GalerkinOperator3D.Form(levels[^1], levels[^1].Grid.Coarsen(), copyRepeats));
            }

            return levels;
        }

        var worked = Forced(new SweepThreads.Forced(degree, 0), () => Levels(copyRepeats: false));
        var copied = Forced(new SweepThreads.Forced(degree, 0), () => Levels(copyRepeats: true));

        output.WriteLine($"{name}: {mask.Grid.NodeCount} nodes, {worked.Count} coarse levels");
        Assert.True(worked.Count > 1, "a single coarse level leaves the second way of forming one unchecked");

        foreach (var (one, other) in worked.Zip(copied))
        {
            Assert.True(MemoryMarshal.AsBytes(one.Coefficients).SequenceEqual(MemoryMarshal.AsBytes(other.Coefficients)));
        }
    }

    /// <summary>
    /// The first level formed from a few planes of the fine operator at a time is the one formed
    /// from all of it, to the bit, however many planes there are.
    /// </summary>
    /// <param name="planes">Cells along z: fewer than are held at once, and enough for several parts.</param>
    /// <param name="degree">How many threads.</param>
    [Theory]
    [InlineData(4, 1)]
    [InlineData(8, 4)]
    [InlineData(16, 4)]
    [InlineData(64, 1)]
    [InlineData(64, 4)]
    public void AFewPlanesAtATimeFormTheSameLevel(int planes, int degree)
    {
        const double cell = 0.0005;

        var ball = new CompiledElectrode3D
        {
            Name = "ball", Shape = Electrode3DShape.Sphere,
            CenterX = 0.0041, CenterY = 0.0037, CenterZ = 0.4 * planes * cell, Radius = Math.Min(0.0021, 0.3 * planes * cell),
            Potential = 100.0,
        };

        var geometry = new Geometry3D(0.0, 0.0, 0.0, 0.008, 0.008, planes * cell, cell, [ball], 1e-8)
        {
            Faces = [.. Enumerable.Repeat(EdgeCondition.Dirichlet, 5), EdgeCondition.Neumann],
        };

        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var mask = GeometryBuilder3D.BuildMask(geometry, grid);

        Assert.Equal(planes + 1, grid.CountZ);
        Assert.True(mask.Cuts is { CutCount: > 0 });

        var whole = GalerkinOperator3D.Form(OperatorStencil3D.Assemble(mask, null), mask, grid.Coarsen());
        var parts = Forced(new SweepThreads.Forced(degree, 0), () => GalerkinOperator3D.Form(mask, grid.Coarsen()));

        Assert.True(whole.Coefficients.ContainsAnyExcept(0.0));
        Assert.True(MemoryMarshal.AsBytes(whole.Coefficients).SequenceEqual(MemoryMarshal.AsBytes(parts.Coefficients)));
    }

    /// <summary>
    /// An entry of a coarse row that would reach off the grid is zero, which is the only thing
    /// keeping the sweep's neighbors on it.
    /// </summary>
    [Fact]
    public void NoCoarseRowReachesOffTheGrid()
    {
        var geometry = Mirrored();
        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var mask = GeometryBuilder3D.BuildMask(geometry, grid);
        var level = GalerkinOperator3D.Form(OperatorStencil3D.Assemble(mask, null), mask, grid.Coarsen());
        var off = 0;

        while (true)
        {
            var on = level.Grid;

            for (var node = 0; node < on.NodeCount; node++)
            {
                var (i, j, k) = (node % on.CountX, node / on.CountX % on.CountY, node / on.CountX / on.CountY);

                for (var entry = 0; entry < GalerkinOperator3D.Entries; entry++)
                {
                    var (di, dj, dk) = GalerkinOperator3D.Offset(entry);

                    if (i + di < 0 || j + dj < 0 || k + dk < 0
                        || i + di >= on.CountX || j + dj >= on.CountY || k + dk >= on.CountZ)
                    {
                        off++;
                        Assert.Equal(0.0, level.Coefficient(node, entry));
                    }
                }
            }

            if (!on.CanCoarsen)
            {
                break;
            }

            level = GalerkinOperator3D.Form(level, on.Coarsen());
        }

        Assert.True(off > 0, "no entry reaches off the grid, so nothing was asked");
    }

    /// <summary>
    /// Every row in the ordered loop starts after the rows a plain loop would have finished
    /// before it, of those it touches, and before the others have started.
    /// </summary>
    /// <remarks>
    /// Rows take unequal times on purpose, the earlier planes longest, so that a thread which
    /// did not wait would run past the one in front.
    /// </remarks>
    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(32)]
    public void TheOrderedLoopKeepsTheOrderOfEveryPairOfNeighboringRows(int degree)
    {
        var grid = new Grid3D(0, 0, 0, 1, 1, 1, 3, 17, 23);
        var state = new int[grid.CountY * grid.CountZ];
        var wrong = 0;
        var together = 0;
        var most = 0;

        int State(int j, int k) =>
            j < 0 || k < 0 || j >= grid.CountY || k >= grid.CountZ ? -1 : Volatile.Read(ref state[j + (grid.CountY * k)]);

        SweepThreads.OverRowsInOrder(grid, degree, (j, k) =>
        {
            var now = Interlocked.Increment(ref together);
            int seen;

            while ((seen = Volatile.Read(ref most)) < now)
            {
                Interlocked.CompareExchange(ref most, now, seen);
            }

            Interlocked.Increment(ref state[j + (grid.CountY * k)]);

            for (var again = 0; again < 2; again++)
            {
                foreach (var (nj, nk) in new[] { (j - 1, k), (j - 1, k - 1), (j, k - 1), (j + 1, k - 1) })
                {
                    if (State(nj, nk) is not (-1 or 2))
                    {
                        Interlocked.Increment(ref wrong);
                    }
                }

                foreach (var (nj, nk) in new[] { (j + 1, k), (j - 1, k + 1), (j, k + 1), (j + 1, k + 1) })
                {
                    if (State(nj, nk) is not (-1 or 0))
                    {
                        Interlocked.Increment(ref wrong);
                    }
                }

                Thread.SpinWait(200 * (1 + ((grid.CountZ - k) % 5)));
            }

            Interlocked.Decrement(ref together);
            Interlocked.Increment(ref state[j + (grid.CountY * k)]);
        });

        output.WriteLine($"{degree} threads: {most} rows at once at most");

        Assert.Equal(0, wrong);
        Assert.All(state, s => Assert.Equal(2, s));
    }

    /// <summary>A row that throws ends the ordered loop, and its exception is the loop's.</summary>
    [Fact]
    public async Task ARowThatThrowsEndsTheOrderedLoop()
    {
        var grid = new Grid3D(0, 0, 0, 1, 1, 1, 3, 17, 23);

        var behind = false;

        var loop = Task.Run(() => SweepThreads.OverRowsInOrder(
            grid, 8, (j, k) =>
            {
                if (j == 3 && k == 4)
                {
                    Volatile.Write(ref behind, true);
                }

                if (j == 5 && k == 3)
                {
                    // Only once the plane behind has done all it can: it then waits on this row,
                    // which never finishes, and only being told of the failure ends its wait.
                    SpinWait.SpinUntil(() => Volatile.Read(ref behind), TimeSpan.FromSeconds(10));

                    throw new InvalidOperationException("row");
                }
            }));

        Assert.Same(loop, await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(30))));

        var thrown = await Assert.ThrowsAsync<AggregateException>(() => loop);

        Assert.Contains(thrown.Flatten().InnerExceptions, e => e is InvalidOperationException);
    }

    /// <summary>
    /// A geometry meshed on several threads is the one meshed on one, and the one the reference
    /// loops mesh; and so is what its potential is continued into the metal as.
    /// </summary>
    /// <param name="name">Which geometry.</param>
    [Theory]
    [InlineData("plates")]
    [InlineData("sphere")]
    [InlineData("mirrored")]
    public void AGeometryIsMeshedAndContinuedTheSameOnSeveralThreads(string name)
    {
        var geometry = Named(name);
        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var (potential, _) = Solve(name, null, new SweepThreads.Forced(1, 0));

        (DirichletMask3D Mask, ConductorExtension3D? Into) Mesh()
        {
            var mask = GeometryBuilder3D.BuildMask(geometry, grid);

            return (mask, ConductorExtension3D.Build(potential, mask));
        }

        var reference = GeometryBuilder3D.BuildMask(geometry, grid, null, MaskCulling.None);
        var one = Forced(new SweepThreads.Forced(1, 0), Mesh);

        Assert.True(one.Mask.InteriorFixedCount > 0 && one.Into is { Nodes: > 0, Cells: > 0 }, "nothing to compare");

        for (var again = 0; again < 5; again++)
        {
            var several = Forced(new SweepThreads.Forced(7, 0), Mesh);

            foreach (var (mask, against) in new[] { (several.Mask, one.Mask), (several.Mask, reference) })
            {
                Assert.Equal(against.FixedCount, mask.FixedCount);
                Assert.Equal(against.InteriorFixedCount, mask.InteriorFixedCount);

                var (held, heldAgainst) = (new ScalarField3D(grid), new ScalarField3D(grid));
                mask.ApplyTo(held);
                against.ApplyTo(heldAgainst);
                Assert.Equal(0, NodesThatDiffer(held, heldAgainst));

                for (var node = 0; node < grid.NodeCount; node++)
                {
                    Assert.Equal(against.IsFixedAt(node), mask.IsFixedAt(node));
                }

                Assert.Equal(against.Cuts is null, mask.Cuts is null);

                if (mask.Cuts is { } cuts)
                {
                    Assert.True(cuts.SameFractionsAs(against.Cuts!));

                    var (volts, voltsAgainst) = (new double[cuts.CutCount], new double[cuts.CutCount]);
                    cuts.ReadPotentials(volts);
                    against.Cuts!.ReadPotentials(voltsAgainst);
                    Assert.Equal(voltsAgainst, volts);
                }
            }

            var (into, intoOne) = (several.Into!, one.Into!);

            Assert.Equal((intoOne.Nodes, intoOne.TwoSided, intoOne.Cells, intoOne.SidedCells), (into.Nodes, into.TwoSided, into.Cells, into.SidedCells));

            var (cube, cubeOne) = (new double[ConductorExtension3D.Stencil], new double[ConductorExtension3D.Stencil]);

            for (var k = 0; k < grid.CountZ - 1; k++)
            {
                for (var j = 0; j < grid.CountY - 1; j++)
                {
                    for (var i = 0; i < grid.CountX - 1; i++)
                    {
                        Assert.Equal(intoOne.TryGet(i, j, k, cubeOne), into.TryGet(i, j, k, cube));
                        Assert.True(MemoryMarshal.AsBytes<double>(cubeOne).SequenceEqual(MemoryMarshal.AsBytes<double>(cube)));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Metal that runs out through a mirror plane has fixed nodes on a face, which are counted
    /// apart, and the count is the reference's whichever thread fixed which.
    /// </summary>
    /// <remarks>
    /// Five nodes to a row and thousands of rows, so that threads add to the counts often enough
    /// to be caught at it.
    /// </remarks>
    [Fact]
    public void MetalThroughAnOpenFaceIsCountedTheSameOnSeveralThreads()
    {
        var geometry = new Geometry3D(
            0.0, 0.0, 0.0, 0.002, 0.064, 0.064, 0.0005,
            [
                new CompiledElectrode3D
                {
                    Name = "bar", Shape = Electrode3DShape.Box, Potential = 100.0,
                    MinX = -0.001, MinY = 0.002, MinZ = 0.002, MaxX = 0.003, MaxY = 0.062, MaxZ = 0.062,
                },
            ])
        {
            Faces =
            [
                EdgeCondition.Neumann, EdgeCondition.Neumann,
                EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
                EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
            ],
        };

        var grid = GeometryBuilder3D.BuildGrid(geometry);
        var reference = GeometryBuilder3D.BuildMask(geometry, grid, null, MaskCulling.None);

        // 121 by 121 rows of metal: five nodes each, three of them on no face.
        Assert.Equal(3 * 121 * 121, reference.InteriorFixedCount);

        for (var again = 0; again < 100; again++)
        {
            var mask = Forced(new SweepThreads.Forced(16, 0), () => GeometryBuilder3D.BuildMask(geometry, grid));

            Assert.Equal((reference.FixedCount, reference.InteriorFixedCount), (mask.FixedCount, mask.InteriorFixedCount));
        }
    }

    private static T Forced<T>(SweepThreads.Forced forced, Func<T> work)
    {
        SweepThreads.ForTest.Value = forced;

        try
        {
            return work();
        }
        finally
        {
            SweepThreads.ForTest.Value = null;
        }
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

                            if (entry == GalerkinOperator3D.Center || coefficient == 0.0)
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

    private static Geometry3D Named(string name) => name switch
    {
        "plates" => SolveMemoryTests.Plates(0.0005),
        "sphere" => SolveMemoryTests.Sphere(0.000625),
        "thin" => SolveMemoryTests.UprightSlab(0.064),
        _ => Mirrored(),
    };

    private static (ScalarField3D Potential, SolveReport Report) Solve(
        string name, bool? galerkin, SweepThreads.Forced? forced)
    {
        var geometry = Named(name);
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
                CenterX = 0.0062,
                CenterY = 0.0041,
                CenterZ = 0.0033,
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
