namespace Einzel.Sweeps;

/// <summary>How many evaluations a study driver runs at once.</summary>
/// <remarks>
/// <para>
/// One rule, read by the drivers that run evaluations in parallel and by the cost estimate that
/// bills their memory. Every evaluation in flight compiles its own model and solves its own
/// field, so the number in flight multiplies a study's peak memory - and the estimate restated
/// this rule rather than asking for it, which is how an estimate and the thing it estimates part
/// company: the same argument that has <c>einzel estimate</c> and <c>einzel run</c> call one
/// function for a diffusive step.
/// </para>
/// <para>
/// <see cref="Optimizer"/> and <see cref="BoundarySearch"/> evaluate one point at a time and do
/// not use it.
/// </para>
/// </remarks>
public static class Parallelism
{
    /// <summary>The degree of parallelism a driver runs at.</summary>
    /// <param name="maxParallelism">What the study declares, or null for one per processor.</param>
    /// <returns>At least one.</returns>
    public static int Degree(int? maxParallelism) =>
        Math.Max(1, maxParallelism ?? Environment.ProcessorCount);

    /// <summary>How many of a phase's evaluations are in flight at once.</summary>
    /// <param name="evaluations">How many evaluations the phase runs in parallel.</param>
    /// <param name="maxParallelism">What the study declares, or null for one per processor.</param>
    /// <returns>
    /// The degree of parallelism, capped by the work: a five-point scan on a sixteen-core machine
    /// has five in flight. At least one.
    /// </returns>
    public static int InFlight(int evaluations, int? maxParallelism) =>
        Math.Min(Degree(maxParallelism), Math.Max(1, evaluations));

    /// <summary>How long a phase takes, counted in evaluations made one after another.</summary>
    /// <param name="evaluations">How many evaluations the phase runs in parallel.</param>
    /// <param name="maxParallelism">What the study declares, or null for one per processor.</param>
    /// <returns>The count itself where they run one or two at a time, and otherwise less.</returns>
    /// <remarks>
    /// <para>
    /// <b>The least that running them together was measured to save</b>, seven tenths of the square root of
    /// how many run at once, since what reads this is a cost gate and an estimate that runs under is the
    /// worse one. They do not go as many times as fast as there are of them: a volume solve or a cloud on
    /// its own is already spread over the processors, and solves side by side wait for the same memory.
    /// </para>
    /// <para>
    /// On a 24-core machine, told to use 4 to 32 processors, four at once saved 1.5 to 2.7 times, eight 2
    /// to 3, sixteen 3.4 to 5 and thirty-two 6 to 11, over plane and volume models with one flight an
    /// evaluation and with many. Stepping a density saved 5.9 times for eight, and meshes solved on one
    /// graphics card 1.6 for four. This says 1.4, 2, 2.8 and 4.
    /// </para>
    /// <para>More at once than there are processors saves nothing more.</para>
    /// </remarks>
    public static double Elapsed(int evaluations, int? maxParallelism) =>
        evaluations / Math.Max(1.0, 0.7 * Math.Sqrt(Math.Min(InFlight(evaluations, maxParallelism), Environment.ProcessorCount)));
}
