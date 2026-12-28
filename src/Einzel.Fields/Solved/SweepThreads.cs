using Einzel.Core.Numerics;
namespace Einzel.Fields.Solved;

/// <summary>
/// Whether a level of a volume solve is swept on one thread or on several, and the loop that
/// spreads its rows of nodes across them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only loops whose result cannot depend on the order rows are visited in are shared out
/// freely</b>, so a solve is the same to the last bit on one thread and on sixteen. Those are one color of the
/// seven-point red-black sweep, where every node written reads only nodes of the other color;
/// the residual's values, each written from the potential alone; and the transfers between
/// levels, each of which writes a node from the other level alone. The residual's norm is a
/// sum, and a sum's rounding depends on how it is divided, so it is added up afterwards on the
/// calling thread in node order. The sweep of a Galerkin level is not order-independent - a
/// twenty-seven point row reads nodes of its own color - and has a loop that keeps the order
/// any two neighboring rows had, <see cref="OverRowsInOrder"/>.
/// </para>
/// <para>
/// <b>Rows, not planes.</b> A row is the nodes along x at one (y, z). A grid that is thin along
/// z has too few planes to share out - the C-trap's coarse level is seventeen - and every grid
/// has rows enough. The loop hands out contiguous runs of rows, so a thread still works through
/// a slab.
/// </para>
/// <para>
/// <b>Nothing the size of a grid is allocated here or on any thread but the caller's</b>, and
/// with one processor nothing is allocated at all: <see cref="DegreeFor(long)"/> answers one,
/// and the callers keep their loops over rows in a method that has no lambda in it. A lambda's
/// captures are allocated when its method is entered, whichever branch is taken, so each
/// threaded loop is a method of its own (<c>docs/lessons.md</c>, "A lambda in a branch that is
/// never taken still allocates, on every call").
/// </para>
/// </remarks>
internal static class SweepThreads
{
    /// <summary>The fewest nodes a level may have and still be spread across threads.</summary>
    /// <remarks>
    /// Measured, not derived: handing a loop to the pool costs some tens of microseconds, which
    /// is what one color of a sweep over a few thousand nodes takes on one thread, and on a
    /// machine with other work to do the workers may not come at once. One sweep of a level of
    /// 9,537 nodes or more was faster shared out in every run, three times at eight threads; a
    /// level of 4,913 or fewer was faster in one run and up to three times slower in the next.
    /// The levels this lets in are the ones that matter: a bottom level of ten or twenty
    /// thousand nodes is relaxed up to four hundred sweeps a cycle, and on the C-trap as
    /// shipped that is three quarters of the solve.
    /// See <c>docs/numerics.md</c>, "A threaded red-black sweep, measured".
    /// </remarks>
    internal const long MinimumNodes = 8_000;

    /// <summary>
    /// For tests alone: the number of threads to use and the smallest level to use them on, in
    /// place of what the machine and <see cref="MinimumNodes"/> say. Per asynchronous flow, so
    /// tests running beside each other do not see it; null everywhere else.
    /// </summary>
    internal static readonly AsyncLocal<Forced?> ForTest = new();

    /// <summary>What <see cref="ForTest"/> holds.</summary>
    /// <param name="Degree">How many threads a level's loops may use; one is the serial path.</param>
    /// <param name="MinimumNodes">The smallest level that is threaded.</param>
    internal sealed record Forced(int Degree, long MinimumNodes);

    /// <summary>How many threads the loops over a level of this many nodes may use.</summary>
    /// <param name="nodes">The level's node count.</param>
    /// <returns>One for the serial path, which allocates nothing; otherwise more.</returns>
    internal static int DegreeFor(long nodes) =>
        ForTest.Value is { } forced
            ? DegreeFor(nodes, forced.Degree, forced.MinimumNodes)
            : DegreeFor(nodes, Environment.ProcessorCount, MinimumNodes);

    /// <summary>The rule behind <see cref="DegreeFor(long)"/>, on stated numbers.</summary>
    /// <param name="nodes">The level's node count.</param>
    /// <param name="processors">How many processors there are to use.</param>
    /// <param name="minimumNodes">The smallest level that is threaded.</param>
    /// <returns>One, or <paramref name="processors"/>.</returns>
    internal static int DegreeFor(long nodes, int processors, long minimumNodes) =>
        processors > 1 && nodes >= minimumNodes ? processors : 1;

    /// <summary>Runs <paramref name="row"/> once for every row of a grid, across threads.</summary>
    /// <param name="grid">The grid whose rows are visited.</param>
    /// <param name="degree">The most threads to use at once.</param>
    /// <param name="row">
    /// What to do with the row at node indices (j, k) along y and z. It must write nothing
    /// another row's call reads, or the result would depend on the schedule.
    /// </param>
    internal static void OverRows(Grid3D grid, int degree, Action<int, int> row)
    {
        var countY = grid.CountY;

        Parallel.For(
            0,
            countY * grid.CountZ,
            new ParallelOptions { MaxDegreeOfParallelism = degree },
            index => row(index % countY, index / countY));
    }

    /// <summary>
    /// Runs <paramref name="row"/> once for every row of a grid, each thread with working space
    /// of its own.
    /// </summary>
    /// <typeparam name="TSpace">What a thread works in.</typeparam>
    /// <param name="grid">The grid whose rows are visited.</param>
    /// <param name="degree">The most threads to use at once; one visits them here, in order.</param>
    /// <param name="space">Makes a thread's working space.</param>
    /// <param name="row">As for the other overload, with the space of the thread it is on.</param>
    internal static void OverRows<TSpace>(
        Grid3D grid, int degree, Func<TSpace> space, Action<int, int, TSpace> row) =>
        OverRows(grid, 0, grid.CountZ, degree, space, row, static _ => { });

    /// <summary>The same over some of a grid's planes, handing each thread's space back at the end.</summary>
    /// <typeparam name="TSpace">What a thread works in.</typeparam>
    /// <param name="grid">The grid whose rows are visited.</param>
    /// <param name="first">The first plane along z.</param>
    /// <param name="planes">How many planes.</param>
    /// <param name="degree">The most threads to use at once; one visits them here, in order.</param>
    /// <param name="space">Makes or finds a thread's working space.</param>
    /// <param name="row">As for the other overloads.</param>
    /// <param name="done">Takes back a space no thread will use again.</param>
    internal static void OverRows<TSpace>(
        Grid3D grid,
        int first,
        int planes,
        int degree,
        Func<TSpace> space,
        Action<int, int, TSpace> row,
        Action<TSpace> done)
    {
        var countY = grid.CountY;
        var rows = countY * planes;

        if (degree <= 1)
        {
            var only = space();

            for (var index = 0; index < rows; index++)
            {
                row(index % countY, first + (index / countY), only);
            }

            done(only);

            return;
        }

        Parallel.For(
            0,
            rows,
            new ParallelOptions { MaxDegreeOfParallelism = degree },
            space,
            (index, _, own) =>
            {
                row(index % countY, first + (index / countY), own);
                return own;
            },
            done);
    }

    /// <summary>Runs <paramref name="body"/> once for each index below a count.</summary>
    /// <param name="count">How many there are.</param>
    /// <param name="degree">The most threads to use at once; one runs them here, in order.</param>
    /// <param name="body">What to do; it must write nothing another index's call reads.</param>
    internal static void Over(int count, int degree, Action<int> body)
    {
        if (degree <= 1)
        {
            for (var index = 0; index < count; index++)
            {
                body(index);
            }

            return;
        }

        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = degree }, body);
    }

    /// <summary>
    /// Runs <paramref name="row"/> once for every row of a grid, across threads, so that every
    /// row sees its neighbors exactly as a loop over z and then y would have left them.
    /// </summary>
    /// <param name="grid">The grid whose rows are visited.</param>
    /// <param name="degree">The most threads to use at once.</param>
    /// <param name="row">
    /// What to do with the row at (j, k). It may read what other rows within one step of it in
    /// y and z write, and must write its own row alone.
    /// </param>
    /// <remarks>
    /// <para>
    /// In the loop's order, row (j, k) comes after (j - 1, k) and after (j - 1, k - 1),
    /// (j, k - 1) and (j + 1, k - 1), and before its other four neighbors. So a plane is taken
    /// by one thread, in order, and each of its rows waits until the plane before has finished
    /// the row one further on. That is every ordering two neighboring rows have, so the result
    /// is the loop's to the bit.
    /// </para>
    /// <para>
    /// <b>It cannot wait for ever.</b> Planes are handed out in order, to threads already
    /// running, so the plane before the one a thread waits on is always being worked on or
    /// done - with one thread to be had, that thread does them all and waits for none. A row
    /// that throws says so to the others, which stop.
    /// </para>
    /// </remarks>
    internal static void OverRowsInOrder(Grid3D grid, int degree, Action<int, int> row)
    {
        var countY = grid.CountY;
        var countZ = grid.CountZ;

        // Each plane trails the one before by two rows, so no more than half a plane's rows
        // can be under way at once.
        var workers = Math.Min(degree, Math.Min(countZ, (countY + 1) / 2));

        // Rows finished, counted from the first plane's first, a cache line to each count so that
        // one thread's is not on the line another is writing. Planes finish in order, so those
        // under way are neighbors, no more than there are threads, and one more is read: a count
        // to each of that many is enough. One used again only ever says more than it did, and
        // is used again only when nobody waits on what it said.
        const int Apart = 8;

        var kept = degree + 1;
        var finished = GridArrays.New<long>(kept * Apart);
        var next = -1;
        var failed = false;

        Parallel.For(
            0,
            workers,
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            _ =>
            {
                while (true)
                {
                    var k = Interlocked.Increment(ref next);

                    if (k >= countZ)
                    {
                        return;
                    }

                    // How far the plane before had got when last looked at. The first has none
                    // before it to wait for.
                    var first = (long)k * countY;
                    var before = k == 0 ? long.MaxValue : 0L;

                    for (var j = 0; j < countY; j++)
                    {
                        var needed = first - countY + Math.Min(j + 2, countY);
                        var wait = new SpinWait();

                        while (before < needed)
                        {
                            if (Volatile.Read(ref failed))
                            {
                                return;
                            }

                            before = Volatile.Read(ref finished[(k - 1) % kept * Apart]);

                            if (before < needed)
                            {
                                wait.SpinOnce(sleep1Threshold: -1);
                            }
                        }

                        try
                        {
                            row(j, k);
                        }
                        catch
                        {
                            Volatile.Write(ref failed, true);
                            throw;
                        }

                        Volatile.Write(ref finished[k % kept * Apart], first + j + 1);
                    }
                }
            });
    }
}
