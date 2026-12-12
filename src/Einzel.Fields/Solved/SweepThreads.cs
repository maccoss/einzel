namespace Einzel.Fields.Solved;

/// <summary>
/// Whether a level of a volume solve is swept on one thread or on several, and the loop that
/// spreads its rows of nodes across them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only loops whose result cannot depend on the order rows are visited in come here</b>, so a
/// solve is the same to the last bit on one thread and on sixteen. Those are one color of the
/// seven-point red-black sweep, where every node written reads only nodes of the other color;
/// the residual's values, each written from the potential alone; and the transfers between
/// levels, each of which writes a node from the other level alone. The residual's norm is a
/// sum, and a sum's rounding depends on how it is divided, so it is added up afterwards on the
/// calling thread in node order. The sweep of a Galerkin level is not order-independent - a
/// twenty-seven point row reads nodes of its own color - and stays on one thread; see
/// <see cref="GalerkinHierarchy3D"/>.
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
}
