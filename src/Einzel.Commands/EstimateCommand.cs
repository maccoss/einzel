using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Fields.Solved;

namespace Einzel.Commands;

/// <summary>What one field element will cost to solve.</summary>
public sealed record ElementEstimate
{
    /// <summary>Which field element of the model this is.</summary>
    public required int Index { get; init; }

    /// <summary>The field type.</summary>
    public required string Type { get; init; }

    /// <summary>Node counts, x then y.</summary>
    public required IReadOnlyList<int> Nodes { get; init; }

    /// <summary>Total nodes.</summary>
    /// <remarks>
    /// A long rather than an int, because a volume grid can hold more nodes than an int
    /// counts and truncating that would report a huge solve as a small one - which is
    /// the failure this whole estimate exists to prevent.
    /// </remarks>
    public required long NodeCount { get; init; }

    /// <summary>The most this element's solve holds live at once, in mebibytes.</summary>
    /// <remarks>
    /// The solver's own statement of what it allocates (<c>SolveMemoryModel</c>), measured
    /// against real builds: about 150 bytes a node for a volume solve on the Galerkin
    /// hierarchy, 51 on the rediscretized one, 153 for a plane solve, plus 8 a node for each
    /// basis channel solved before the last. It was 48 for all three, which put the Astral at
    /// a 1 mm cell at 3.1 GiB where it needed 15.3, and needs 9.5 now that the cut links hold
    /// their cut arms alone.
    /// </remarks>
    public required double MemoryMiB { get; init; }

    /// <summary>Estimated seconds to solve.</summary>
    public required double Seconds { get; init; }

    /// <summary>The cell size the document asked for, in meters.</summary>
    public double RequestedCell { get; init; }

    /// <summary>The cell size each axis actually got, in meters.</summary>
    /// <remarks>
    /// <b>Never coarser than requested, and often much finer.</b> Each axis rounds its own
    /// interval count up to a power of two, so a domain whose extents are not near powers
    /// of two is meshed finer than asked on every axis - and the node count is the product
    /// of three such roundings. On a 635 x 48 x 350 mm analyzer at a requested 1 mm that is
    /// 0.62 x 0.75 x 0.68 mm and <b>3.2x the nodes</b>, silently.
    /// </remarks>
    public IReadOnlyList<double> Spacing { get; init; } = [];
}

/// <summary>What a study multiplies its model's cost by.</summary>
/// <remarks>
/// A study is the operation somebody actually plans a multi-day run against, and
/// <c>estimate</c> took a model - so the number it gave was the cost of one evaluation
/// out of a search that declares hundreds. The multiplier needs no pilot and no run: a
/// study file <b>states</b> its own scan points, draw count or optimizer budget.
/// </remarks>
public sealed record StudyEstimate
{
    /// <summary>The study file, as an absolute path.</summary>
    public required string StudyPath { get; init; }

    /// <summary>Which of the four drivers this study runs.</summary>
    public required string Kind { get; init; }

    /// <summary>How many times the figure of merit is evaluated.</summary>
    public required int Evaluations { get; init; }

    /// <summary>
    /// Whether that count is a ceiling the search may stop short of, or a number it will
    /// certainly reach.
    /// </summary>
    /// <remarks>
    /// A scan computes every point it declares; an optimizer stops when it converges and
    /// a bisection when its bracket closes. Reporting a ceiling as a certainty would
    /// overstate a search that usually converges early, and reporting a certainty as a
    /// ceiling would let somebody plan for less work than there is.
    /// </remarks>
    public required bool EvaluationsAreACeiling { get; init; }

    /// <summary>How many trajectories one evaluation flies.</summary>
    public required int Members { get; init; }

    /// <summary>
    /// How many flights at the declared tolerance those cost: <see cref="Members"/>, but for a figure read off the
    /// convergence ladder, whose three flights are each at a tenth of the tolerance of the one before.
    /// </summary>
    public required double FlightsBilled { get; init; }

    /// <summary>What one evaluation costs on its own, in seconds.</summary>
    public required double SecondsPerEvaluation { get; init; }

    /// <summary>
    /// How long the study takes, counted in evaluations made one after another. The study's
    /// <see cref="EstimateOutcome.Seconds"/> is this times <see cref="SecondsPerEvaluation"/>, and
    /// <see cref="EstimateOutcome.WarmUpSeconds"/> once.
    /// </summary>
    /// <remarks>
    /// Less than <see cref="Evaluations"/> where enough run at once, and not <see cref="InFlight"/> times
    /// less: see <see cref="Sweeps.Parallelism.Elapsed"/>. A scan's and a sweep's have the model as declared in
    /// them, which is evaluated once by itself before the rest and is not in that count.
    /// </remarks>
    public required double ElapsedEvaluations { get; init; }

    /// <summary>How many evaluations hold memory at once.</summary>
    /// <remarks>
    /// <para>
    /// A scan and a tolerance sweep run their evaluations in parallel, up to the study's
    /// <c>maxParallelism</c> or one per processor, and every evaluation in flight compiles its
    /// own model and solves its own field. They start together, so their solves overlap, and
    /// the study's peak is this many times one evaluation's. An optimization and a boundary
    /// search evaluate one point at a time, so this is one for them.
    /// </para>
    /// <para>
    /// <b>The memory changes with this and the answer does not</b>: draws are made in seed
    /// order and rows are written by index, so a study at one and at sixteen is the same study.
    /// That is what makes lowering it the right response to a peak that will not fit.
    /// </para>
    /// </remarks>
    public required int InFlight { get; init; }

    /// <summary>
    /// One evaluation's peak live memory, in mebibytes, at the dearest of the nominal and the ends
    /// of the study's range; the study's <see cref="EstimateOutcome.MemoryMiB"/> is this times
    /// <see cref="InFlight"/>.
    /// </summary>
    /// <remarks>
    /// The largest rather than the nominal, because a study that varies the mesh varies what an
    /// evaluation holds and the memory has to fit at every point it visits.
    /// </remarks>
    public required double MemoryMiBPerEvaluation { get; init; }

    /// <summary>
    /// What the study holds once for all of its evaluations, in mebibytes: the solved fields a sweep starts
    /// from, where it says <c>startFromSolved</c>, and otherwise nothing.
    /// </summary>
    public double MemoryMiBHeld { get; init; }

    /// <summary>How the evaluation count was arrived at.</summary>
    public required string Basis { get; init; }
}

/// <summary>What a model will cost to run.</summary>
public sealed record EstimateOutcome
{
    /// <summary>The model file, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>One entry per field element, in document order.</summary>
    public required IReadOnlyList<ElementEstimate> Elements { get; init; }

    /// <summary>Estimated total seconds.</summary>
    public required double Seconds { get; init; }

    /// <summary>Estimated peak live memory, in mebibytes.</summary>
    /// <remarks>
    /// <para>
    /// <b>What has to fit, not what the process will show.</b> Elements are built in order and
    /// each keeps its solved potentials, so this is the largest of what every earlier element
    /// retains plus what the next one holds while it solves.
    /// </para>
    /// <para>
    /// For a study it is one evaluation's peak times how many evaluations are in flight at
    /// once - see <see cref="StudyEstimate.InFlight"/>.
    /// </para>
    /// <para>
    /// The collector frees a large array lazily when memory is plentiful, so the working set
    /// of a real run is higher - 1.6x on the Astral at 4 mm, and 2.1 to 4.5x on the plane and
    /// volume templates <c>tools/memory-harness</c> measures - and it gives that back under
    /// pressure: the same Astral solve completed under a hard heap limit 7 percent above this.
    /// What the process may reach is <see cref="ProcessMemoryMiB"/>.
    /// </para>
    /// </remarks>
    public required double MemoryMiB { get; init; }

    /// <summary>What the whole process may grow to while there is memory to spare, in mebibytes.</summary>
    /// <remarks>
    /// <para>
    /// <b>What a task manager shows, and an upper figure.</b> <see cref="MemoryMiB"/> is what has to
    /// fit: runs of the shipped templates and of five meshed finer, from 1 MiB to 4.2 GiB, never went
    /// past 75 MiB and twice that, and six under a hard heap limit all finished in 1.2 times it. The 75 is the program itself, and the
    /// rest is arrays the collector has not taken back yet.
    /// </para>
    /// <para>
    /// <b>Of the process that is estimating</b>, since the collector's setting decides it: the
    /// command line and the server ask it to conserve memory and the window does not, where the
    /// largest reached 3.4 times.
    /// </para>
    /// </remarks>
    public double ProcessMemoryMiB => ProcessMemory(MemoryMiB, GC.GetConfigurationVariables());

    /// <summary>What a process holding <paramref name="live"/> may grow to, under a collector set as <paramref name="collector"/> says.</summary>
    internal static double ProcessMemory(double live, IReadOnlyDictionary<string, object> collector) =>
        75.0 + (live * (collector.TryGetValue("GCConserveMem", out var set) && Convert.ToInt64(set, System.Globalization.CultureInfo.InvariantCulture) > 0 ? 2.0 : 3.5));

    /// <summary>Whether this exceeds the cost threshold and should be confirmed.</summary>
    public required bool AboveThreshold { get; init; }

    /// <summary>What the threshold is, in seconds.</summary>
    public required double ThresholdSeconds { get; init; }

    /// <summary>How the estimate was arrived at, so it can be argued with.</summary>
    public required string Basis { get; init; }

    /// <summary>
    /// What one trajectory costs, of <see cref="Seconds"/>.
    /// </summary>
    /// <remarks>
    /// Split out because a study flies many trajectories through <em>one</em> solve, so
    /// the two terms scale differently and a total cannot be multiplied as a whole.
    /// </remarks>
    public double TrajectorySeconds { get; init; }

    /// <summary>
    /// How many flights of <see cref="TrajectorySeconds"/> a run's trajectories cost: the convergence ladder its flight
    /// time comes from, whose tighter flights cost more than one each, and one for each ion of a cloud.
    /// </summary>
    public double FlightsBilled { get; init; }

    /// <summary>
    /// What this process spent on the solver before its code was compiled and up to speed, of <see cref="Seconds"/>.
    /// </summary>
    /// <remarks>
    /// Paid once by whatever solves first, so a run and a study are each billed it once and a study's evaluations are
    /// not. Zero where nothing was timed, and in a process that has already timed a solve.
    /// </remarks>
    public double WarmUpSeconds { get; init; }

    /// <summary>What <see cref="FlightsBilled"/> has in it for the ladder alone, which is what a study's flight time is billed.</summary>
    internal double LadderFlights { get; init; } = EstimateCommand.LadderFlights;

    /// <summary>
    /// What advancing the packet against its own field costs, of <see cref="Seconds"/>; zero
    /// where the model has no space charge.
    /// </summary>
    /// <remarks>
    /// Split out for a study whose figure flies the cloud as one packet through the instrument
    /// without walking its sequence: that evaluation pays the packet and not the run's density.
    /// </remarks>
    public double SelfFieldSeconds { get; init; }

    /// <summary>
    /// What estimating the mesh's share of the flight time's interval costs, of
    /// <see cref="Seconds"/>: every solved element solved again at twice the cell size, and
    /// one more flight. Zero where a run makes no such estimate.
    /// </summary>
    /// <remarks>
    /// Split out because it is paid once by <c>einzel run</c> and not at all by a study,
    /// whose figures of merit fly the declared mesh alone - so a study subtracts it rather
    /// than multiplying it by its evaluation count, and reports zero here.
    /// </remarks>
    public double MeshCompanionSeconds { get; init; }

    /// <summary>
    /// Whether what the trajectories cost was measured. Where it was not - every pilot failed - the
    /// seconds leave the flights out, and <see cref="AboveThreshold"/> is set so the gate refuses
    /// rather than pass a figure that is missing a term.
    /// </summary>
    public bool TrajectoryMeasured { get; init; } = true;

    /// <summary>The study this costs, or null when a model was costed directly.</summary>
    public StudyEstimate? Study { get; init; }

    /// <summary>Whether a diffusive run steps through a cycle average, and so caches a well per species.</summary>
    /// <remarks>
    /// Internal, and so never serialized: it is how <see cref="EstimateCommand.ForStudy"/> costs the
    /// density at the ends of a study's range without building the field again to find out.
    /// </remarks>
    internal bool CycleAveraged { get; init; }

    /// <summary>What stepping the density costs, of <see cref="Seconds"/>; zero where the run steps none.</summary>
    /// <remarks>Internal, and so never serialized: <see cref="EstimateCommand.Say"/> names the part that takes the time by it.</remarks>
    internal double DensitySeconds { get; init; }

    /// <summary>
    /// The run's peak memory without the mesh companion's build, in mebibytes; null where the
    /// estimate made no such distinction and <see cref="MemoryMiB"/> is it.
    /// </summary>
    /// <remarks>
    /// Internal, and so never serialized: a study's evaluations never build the companion, and
    /// <see cref="EstimateCommand.ForStudy"/> starts its range from this rather than from a peak
    /// the companion may have set, which a range that only takes maxima could never take out.
    /// </remarks>
    internal double? DeclaredMemoryMiB { get; init; }

    /// <summary>
    /// How far a typical one of the repeated pilots is above the cheapest, as a fraction of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>How firm the number is, which was measured and then discarded.</b> GRD-1 asks that
    /// a quantitative result carry a measure of its own uncertainty, and an estimate somebody
    /// plans a multi-day run against is such a result - the more so since it stopped being a
    /// quoted constant and started being measured on the machine that will do the work.
    /// </para>
    /// <para>
    /// Zero means nothing was repeated, not that the number is exact: a documented rate, an
    /// uncalibrated estimate, or a pilot so expensive that the repeat budget allowed one
    /// attempt all report zero, and the basis says which. Taking the cheapest of several is
    /// what makes this a floor rather than a confidence interval - it is the observed spread
    /// of runs on an otherwise idle machine, and says nothing about a loaded one.
    /// </para>
    /// </remarks>
    public double PilotSpread { get; init; }
}

/// <summary>
/// Estimates what a model costs before running it.
/// </summary>
/// <remarks>
/// <para>
/// GRD-8 gates operations above a cost threshold. Gating needs a number to gate
/// on, and it has to be available without doing the work - which rules out
/// anything measured and leaves a model of the cost.
/// </para>
/// <para>
/// The model here is deliberately crude and deliberately explicit about being
/// crude: multigrid work is proportional to node count, with a constant measured
/// on this codebase's own solves. It reports the basis it used alongside the
/// number so a caller can see it is an estimate and not a measurement. An
/// estimate presented with the same confidence as a result is worse than no
/// estimate, and this is the same argument GRD-1 makes about bare numbers.
/// </para>
/// <para>
/// It is honest about what it does not cover: trajectory integration cost depends
/// on the path, which depends on the field, which is the thing not yet solved.
/// </para>
/// </remarks>
public static class EstimateCommand
{
    /// <summary>
    /// Seconds per million nodes for a converged multigrid solve.
    /// </summary>
    /// <remarks>
    /// What the dearest shipped templates, the funnel and the TIMS front end, take on one processor. On 24 cores
    /// they take 3 and most templates 1; this is quoted only where nothing was timed, for a computer nobody has
    /// measured, and an estimate that runs under is worse than one that runs over.
    /// </remarks>
    private const double SecondsPerMegaNode = 13.0;

    /// <summary>
    /// The same figure for a volume solve, when nothing better has been measured.
    /// </summary>
    /// <remarks>
    /// Three times what the dearest shipped template, <c>linear-ion-trap-3d</c>, takes on one processor, which is 5.2.
    /// On 24 cores it takes 1.6 and the others 0.3 to 1. It was 65, from a solver several rounds slower.
    /// </remarks>
    private const double VolumeSecondsPerMegaNode = 15.0;

    /// <summary>How much coarser the calibration pilot is than the solve it stands for.</summary>
    /// <remarks>
    /// Two in each direction, so a plane pilot is a quarter of the nodes and a volume pilot
    /// an eighth. Extrapolating on node count is sound because multigrid cycle counts are
    /// grid-independent - measured at 8/7/7/7 from 32 to 256 intervals - so the work per
    /// node is what stays fixed as the mesh changes, and that is the thing being measured.
    /// </remarks>
    private const double PilotCoarsening = 2.0;

    /// <summary>Below this the pilot measured the clock rather than the solve.</summary>
    /// <remarks>
    /// It was 15 ms, against the noise of a solve whose code was still being compiled. Once that is
    /// over (<see cref="Settled"/>) a solve of 2 ms repeats to a few percent, and falling back
    /// there billed a small cross-section five times what it takes.
    /// </remarks>
    private const double PilotFloorMs = 0.5;

    /// <summary>How much coarser than the pilot the solves that only warm the code up are.</summary>
    private const double WarmingCoarsening = 2.0;

    /// <summary>The most solves made only to warm the code up.</summary>
    private const int WarmingPasses = 3;

    /// <summary>
    /// How long to stand aside between solves while the code is warming, in milliseconds: the runtime puts optimized code
    /// in place once a tenth of a second has gone by with nothing new to compile.
    /// </summary>
    private const int WarmingPauseMs = 120;

    /// <summary>The most times a pilot is solved.</summary>
    private const int SettlingPasses = 12;

    /// <summary>How many passes in a row are no faster before the pilot is called settled.</summary>
    /// <remarks>
    /// Two were not enough: a sweep shared among threads stays at two to three times what it comes to for a pass or two
    /// before its optimized code arrives, and one estimate in three of the volume models stopped there.
    /// </remarks>
    private const int PassesNoFaster = 3;

    /// <summary>A pass has to be this much of the best before it to count as faster.</summary>
    private const double StillFaster = 0.9;

    /// <summary>What piloting the elements after the first may cost in all, in milliseconds.</summary>
    private const double ElementPilotBudgetMs = 3000.0;

    /// <summary>A pilot flight this cheap is flown again at the ladder's tighter tolerances, to count their steps, in seconds.</summary>
    private const double LadderPilotSeconds = 0.25;

    /// <summary>How much of the declared flight a trajectory pilot actually flies.</summary>
    /// <remarks>
    /// A twentieth, which is enough to leave the launch transient behind on the models
    /// here and cheap enough to run inside an estimate. If the ion finishes inside it -
    /// arrives, or strikes something - there is nothing to extrapolate and the pilot IS
    /// the answer.
    /// </remarks>
    private const double PilotFlightFraction = 0.05;

    /// <summary>A bound on the pilot itself, so an estimate cannot become the run.</summary>
    private const int PilotStepCeiling = 400_000;

    /// <summary>Above this, GRD-8 asks for confirmation rather than proceeding.</summary>
    /// <remarks>
    /// <para>
    /// The default. GRD-8's own wording is "a configurable cost threshold", and a gate whose
    /// number cannot be moved is not a gate, it is an opinion: somebody who knows their study
    /// is worth an hour has no way to say so, and the observed response was to shrink the
    /// study instead. So <see cref="Execute"/> and <see cref="ForStudy"/> each take it.
    /// </para>
    /// <para>
    /// <b>A parameter, not a setting.</b> It was a public mutable static, which <c>--threshold</c>
    /// moved and nothing put back - so in any process running more than one estimate, the
    /// next one passed or refused on a number nobody had given it. A test asking for 1e12
    /// made another test's cost gate pass. Passed in, it cannot outlive the call it was meant
    /// for, and there is nothing for a caller to remember to restore.
    /// </para>
    /// </remarks>
    public const double ThresholdSeconds = 30.0;

    /// <summary>
    /// Cell updates per second for a diffusive step, in millions.
    /// </summary>
    /// <remarks>
    /// Used only where no trial steps are timed (<see cref="TimeSteps"/>). Whole runs of the shipped
    /// funnel and TIMS analyzer step 46 to 56 million on the workstation this was measured on; less
    /// than half of that is used, for a slower machine, because an estimate that runs under is worse
    /// than one that runs over: the first is discovered by waiting. It was 2.4, from a stepper that
    /// recomputed two exponentials a face a step.
    /// </remarks>
    private const double MegaCellsPerSecond = 20.0;

    /// <summary>How long the timed steps of a density have to take before their time is believed, in milliseconds.</summary>
    private const double StepPilotMs = 60.0;

    /// <summary>
    /// Times the run's own density steps, over its own grid, through its own field.
    /// </summary>
    /// <param name="model">The model, whose timeline says which phase to step in.</param>
    /// <param name="grid">The density grid.</param>
    /// <param name="built">The solved field.</param>
    /// <param name="gas">The gas.</param>
    /// <param name="species">The ion.</param>
    /// <param name="mobility">Its mobility.</param>
    /// <param name="spanSeconds">The time the run steps over, which bounds the steps there are to take.</param>
    /// <returns>
    /// Seconds a step takes over a whole run, how many steps were timed, how long one of those took,
    /// and how far the repeats spread; null where the run has too few to time.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>The difference between two short runs</b>, one of a single step and one of many, so that
    /// what a run does once - seeding, sampling the field at every node, averaging the RF - is not
    /// read as the price of a step.
    /// </para>
    /// <para>
    /// <b>In a phase that moves the field, where there is one.</b> A ramp samples the field and
    /// assembles the operator again at every step, which costs several times the step, and the
    /// step count this multiplies is the whole timeline's.
    /// </para>
    /// <para>
    /// <b>The first steps are the cheapest</b>, so what they took is not what is billed. Every pass
    /// slows as the packet spreads (<see cref="LaterSteps"/>), and an implicit step comes to need
    /// more sweeps (<see cref="SweepsPerStep"/>) - which is billed where a step is its sweeps, and
    /// not in a ramp, where it is the assembly.
    /// </para>
    /// </remarks>
    private static (double SecondsPerStep, int Steps, double Timed, double Spread)? TimeSteps(
        CompiledModel model,
        Grid2D grid,
        Fields.IElectrostaticField built,
        Transport.Collisions.BackgroundGas gas,
        Transport.IonSpecies species,
        Transport.Diffusion.Mobility mobility,
        double spanSeconds)
    {
        var cylindrical = model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical);
        var density = DiffusionRun.Seed(model, grid, cylindrical);
        var (absorbers, _) = DiffusionRun.Absorb(model, grid, density);
        var edges = DiffusionRun.EdgesFor(model, grid);

        // The phases by their first and last instants, two of each (DiffusiveInstants).
        var instants = DiffusiveInstants(model.Phases);
        var startedAt = instants[0];
        var span = spanSeconds;
        Func<double, Fields.IElectrostaticField>? fieldAt = null;

        for (var k = 0; k + 1 < instants.Count && built is Fields.ITimeVaryingField; k += 2)
        {
            if (SequencedRun.Moves(built, density, grid, instants[k], Math.BitIncrement(instants[k + 1]), species, mobility, gas))
            {
                startedAt = instants[k];
                span = instants[k + 1] - startedAt;
                fieldAt = SequencedRun.Moving(built, startedAt, species, mobility, gas);
                break;
            }
        }

        var seen = SequencedRun.Instant(built, startedAt);
        _ = DiffusionRun.Effective(ref seen, species, mobility, gas, startedAt);

        Transport.Diffusion.DiffusionResult Step(int most) => Transport.Diffusion.DriftDiffusion.Run(
            density, seen, gas, mobility, species, span, edges, absorbers, most,
            model.DensityStep.IsImplicit ? Transport.Diffusion.StepScheme.Implicit : Transport.Diffusion.StepScheme.Explicit,
            model.DensityStep.IsImplicit ? model.DensityStep.Gain : 1.0,
            fieldAt: fieldAt);

        static long Passes(Transport.Diffusion.DiffusionResult took) => Math.Max(took.Sweeps, took.Steps);

        var first = 0L;
        var once = CheapestMilliseconds(() => first = Passes(Step(1)));

        for (var most = 9; ; most *= 4)
        {
            var steps = 0;
            var passes = 0L;

            void Many()
            {
                var took = Step(most);
                (steps, passes) = (took.Steps, Passes(took));
            }

            // Once, to find how many are enough to time, and only those again for the cheapest.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Many();

            var (milliseconds, spread) = clock.Elapsed.TotalMilliseconds - once >= StepPilotMs
                ? Repeat(Many)
                : (0.0, 0.0);

            if (milliseconds - once >= StepPilotMs && passes > first)
            {
                var timed = (milliseconds - once) / 1000.0 / (steps - 1);
                var sweeps = (passes - first) / (double)(steps - 1);
                var later = model.DensityStep.IsImplicit && fieldAt is null ? Math.Max(1.0, SweepsPerStep / sweeps) : 1.0;

                return (timed * later * LaterSteps, steps - 1, timed, spread);
            }

            if (steps < most)
            {
                // The whole run is over in less than it takes to time it.
                return null;
            }
        }
    }

    /// <summary>What a diffusive run holds per density node and per species: the arrays it keeps.</summary>
    /// <remarks>
    /// <para>
    /// <b>248 bytes a node, which is its arrays and nothing else.</b> The seed, the density and
    /// the next step, 24; six coefficients, 48; the face operator, 176 - four faces of four
    /// doubles, two flags and the name of whatever a leaving face is lost to, and one outward
    /// rate. Read from inside the run at each of those arrays as it is allocated
    /// (<c>DiffusiveMemoryTests</c>): 248.00 as a slope between 129 by 129 and 257 by 257 on a
    /// drift tube, with under 6 kB of the run's whole live set outside them.
    /// </para>
    /// <para>
    /// This was 263, a slope between two readings of 248 and 259 taken by a thread sampling the
    /// heap; 216 of it was attributed and the rest was not. The unattributed part was the face
    /// names, 32, and the 15 over was the sampler: the stepping loop was then making 224 bytes
    /// of garbage a node a step, and a reading taken while it did read some of that as held.
    /// Before that it was 16 - "two density fields, current and next".
    /// </para>
    /// <para>
    /// <b>Every configuration that changes what a run holds is a term, and every term is read.</b>
    /// The implicit scheme adds <see cref="PreparedStepBytesPerNode"/> (287.76 to 288.35 against 288). A phase
    /// that ramps re-assembles its operator into the arrays it has and holds the same, through
    /// the sequenced path (250.93 to 252.34 against 252 with its conductors' map). A run through
    /// a cycle average adds <see cref="WellCacheBytesPerNode"/> a species (287.75 to 288.39
    /// against 288). Each species of a mixture holds all of it again (495.91 to 496.09 against
    /// 496). A mean-field solve is <see cref="SelfFieldBytesPerNode"/> on top, and
    /// <see cref="MixtureChargeBytesPerNode"/> more for a mixture (565.19 to 565.35 against 566).
    /// A run with conductors in it holds <see cref="AbsorberMapBytesPerNode"/>, and each
    /// recorded instant <see cref="SnapshotBytesPerNode"/>.
    /// </para>
    /// <para>
    /// <b>Per species, all of it.</b> A mixture gives every species its own walker - its
    /// density, next step and seed, its coefficients, its face operator and its well - and
    /// measured on a 513 by 129 grid one species held 248.5 bytes a node and each species added
    /// 247.6 and then 248.3: nothing of this is shared. Charged once whatever the species
    /// count, a three-species run was billed a third of what it holds.
    /// </para>
    /// </remarks>
    private static double DiffusiveBytesPerNode => (3 * sizeof(double)) + (6 * sizeof(double)) + FaceOperatorBytesPerNode;

    /// <summary>The face operator: four faces of four doubles, two flags and a name, and one outward rate.</summary>
    /// <remarks>
    /// The name is a reference, so its size is the pointer's: eight bytes on a 64-bit process,
    /// four on a 32-bit one.
    /// </remarks>
    private static readonly double FaceOperatorBytesPerNode =
        (4 * ((4 * sizeof(double)) + (2 * sizeof(bool)) + IntPtr.Size)) + sizeof(double);

    /// <summary>What the implicit scheme keeps beside the face operator: a pull for each of four faces, and a divisor.</summary>
    private const double PreparedStepBytesPerNode = 5.0 * sizeof(double);

    /// <summary>How many copies of a density one recorded instant holds at the most.</summary>
    /// <remarks>
    /// One for a single population. A mixture walked through a timeline copies every
    /// population at the instant and holds those until the phase ends, when their sum - the one
    /// copy kept to the end of the run - has been made beside them: a copy a species and one
    /// more. That is the most, reached when every instant falls in one phase, and it is
    /// counted from the code (`MixtureDiffusion.Run`, `SequencedMixtureRun`), not measured.
    /// </remarks>
    internal static int SnapshotCopies(CompiledModel model) =>
        model.IsMixture ? model.Species.Count + 1 : 1;

    /// <summary>One recorded instant: a copy of the density, kept until the run returns.</summary>
    /// <remarks>
    /// Read at 280.00 bytes a node with four instants recorded against 248.00 with none
    /// (<c>DiffusiveMemoryTests</c>). A run records none; a render asks for one, an animation
    /// for one a frame, and each is held to the end.
    /// </remarks>
    private const double SnapshotBytesPerNode = sizeof(double);

    /// <summary>A continuous beam's shape: one more density, kept for the run.</summary>
    /// <remarks>
    /// <c>DiffusionRun.BeamFor</c> seeds one ion of the beam on the density grid and the run
    /// adds a multiple of it after every step, so it is held beside the stepped densities
    /// until the run returns. Charged once, like the conductors' map: the species of a mixture share one shape.
    /// By the array's size; no measured run carries a beam.
    /// </remarks>
    private const double BeamShapeBytesPerNode = sizeof(double);

    /// <summary>The map of which conductor owns each node, an integer a node, held once for the run.</summary>
    /// <remarks>
    /// Built for every run and kept only where a solved element's conductors are there to absorb:
    /// the drift tube with a bore reads 252.00 bytes a node where the bare one reads 248.00.
    /// Charged by the test the run keeps it by - only where an electrode claims a node of the
    /// density grid (<c>DiffusionRun.AnyElectrodeClaims</c>) - so a grid clear of every conductor
    /// is charged nothing for it.
    /// </remarks>
    private const double AbsorberMapBytesPerNode = sizeof(int);

    /// <summary>What mean-field space charge adds to a diffusive run, per density node, measured.</summary>
    /// <remarks>
    /// <para>
    /// Live-set sampled (<c>tools/memory-harness</c>, <c>sweep.py meanfield --live</c>) on the
    /// drift-tube example over a 5 us flight: 309.8, 309.4 and 309.3 bytes a node at 66 k, 263 k
    /// and 1.05 M nodes against 248.4, 248.1 and 248.0 for the same run without it - 61.3 to
    /// 61.4 on top, flat across a sixteenfold range.
    /// </para>
    /// <para>
    /// 25 of it is what the self-field keeps for the whole run: its potential, the density it
    /// was last solved for, and a Dirichlet mask of a flag and a value. The rest is its Poisson
    /// solve, and <b>a run of one step does not see that part</b>: the first solve is done before
    /// the stepping loop, when the step's own arrays do not yet exist, and reads 25. Every later
    /// refresh solves inside the loop, on top of them - which is the peak.
    /// </para>
    /// <para>
    /// <b>Once, not per species.</b> A mixture solves one field for its summed charge; measured
    /// with two species it adds 69.3 and 69.4, the 61 once plus <see cref="MixtureChargeBytesPerNode"/>
    /// for the summed charge itself.
    /// </para>
    /// </remarks>
    private const double SelfFieldBytesPerNode = 62.0;

    /// <summary>The summed charge density a mixture's self-field is solved for.</summary>
    private const double MixtureChargeBytesPerNode = sizeof(double);

    /// <summary>The ponderomotive well cache, five arrays over the density grid.</summary>
    /// <remarks>Built only when the run steps through a cycle average.</remarks>
    private const double WellCacheBytesPerNode = 5.0 * sizeof(double);

    /// <summary>
    /// Gauss-Seidel sweeps an implicit density step is assumed to take.
    /// </summary>
    /// <remarks>
    /// Over the whole of the shipped PNNL funnel's run, 7.9. Its first steps take about 3, while the
    /// packet is compact, which is also what a short run of the funnel measured at gains from 4
    /// to 256 (4.9 at 1024) and what was billed here until a whole run was compared.
    /// It is <em>not</em> a property of the gain: what decides it is how far past
    /// the diffusion limit the step lands, and on a problem already at that limit it
    /// reaches 88.7. So this is the figure for the case the implicit scheme exists for
    /// - a drift-limited driven structure - and the basis says as much rather than
    /// implying the number is general.
    /// </remarks>
    private const double SweepsPerStep = 8.0;

    /// <summary>What a pass over the grid costs over a whole run, against the first ones, which are those timed.</summary>
    /// <remarks>
    /// The same arithmetic on every cell at every step, and it slows as the packet spreads: on the
    /// shipped TIMS analyzer the first 14,000 of 70,001 steps take about 200 us each and the last
    /// 40,000 about 340, against 142 for the ones an estimate times. A sweep of the PNNL funnel's
    /// implicit steps is 270 against 134.
    /// </remarks>
    private const double LaterSteps = 2.2;

    /// <summary>How many times to repeat a pilot before taking the cheapest.</summary>
    private const int PilotAttempts = 5;

    /// <summary>The most repeats of a pilot so short that this many cost nothing worth counting.</summary>
    private const int ShortPilotAttempts = 40;

    /// <summary>What <see cref="ShortPilotAttempts"/> may cost in all, in milliseconds.</summary>
    /// <remarks>
    /// Five passes of a flight of 1 ms are over before any of its code has been optimized, and gave
    /// two to five times what the flight takes in a study.
    /// </remarks>
    private const double ShortPilotBudgetMs = 600.0;

    /// <summary>Repeats a pilot while repeating is cheap, and reports the cheapest run.</summary>
    /// <remarks>
    /// <para>
    /// <b>The cheapest, because the work is a floor.</b> A single timing of a short pilot is
    /// mostly jitting and scheduling: the plane rate on the shipped mirror pair swung between
    /// 14.9 and 29.0 s per million nodes run to run, a factor of two straight into the
    /// estimate. The same statistic, for the same reason, as
    /// <c>AllocationDoesNotGrowWithStepCount</c>.
    /// </para>
    /// <para>
    /// <b>Self-limiting in the right direction.</b> The repeat stops once the pilot has cost
    /// about a second, so a short pilot - the noisy one - is repeated and cheap, while a long
    /// one is already well measured and is not repeated at all. That keeps the estimate from
    /// becoming a run.
    /// </para>
    /// </remarks>
    private static double CheapestMilliseconds(Action work) => Repeat(work).Cheapest;

    /// <summary>Repeats a pilot and reports both the cheapest run and how far they spread.</summary>
    /// <param name="work">The pilot.</param>
    /// <returns>The cheapest run in milliseconds, and the dearest as a fraction of it.</returns>
    /// <remarks>
    /// <b>The spread is known here and was being thrown away.</b> GRD-1 asks that a
    /// quantitative result carry a measure of how firm it is, and an estimate somebody plans
    /// a multi-day run against is exactly such a result - the more so now that it is measured
    /// on the machine rather than quoted from a constant. A single attempt reports a spread
    /// of zero, which is the honest answer: nothing was repeated, so nothing is known about
    /// the variation.
    /// </remarks>
    private static (double Cheapest, double Spread) Repeat(Action work)
    {
        var passes = new List<double>();
        var spent = 0.0;

        while (passes.Count < PilotAttempts ? spent < PilotRepeatBudgetMs : passes.Count < ShortPilotAttempts && spent < ShortPilotBudgetMs)
        {
            passes.Add(Timed(work));
            spent += passes[^1];
        }

        return (passes.Min(), Spread(passes));
    }

    /// <summary>What one pass of some work takes, in milliseconds.</summary>
    private static double Timed(Action work)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        work();

        return clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>How far the later half of some passes are above the cheapest of them, by their median.</summary>
    /// <remarks>
    /// The later half, since the first passes run code that is still being compiled and how much slower that is
    /// says nothing of how firm the figure is.
    /// </remarks>
    private static double Spread(List<double> passes) => Above(passes.Skip(passes.Count / 2), passes.Min());

    /// <summary>How far the median of some passes is above the cheapest of all, as a fraction of it.</summary>
    /// <remarks>
    /// Not the dearest: one pass in which the computer did something else is not the work differing, and had an
    /// estimate say its timings differed by 1,414 percent where all the others agreed.
    /// </remarks>
    private static double Above(IEnumerable<double> passes, double cheapest)
    {
        var sorted = passes.Order().ToList();
        var median = 0.5 * (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]);

        return cheapest > 0.0 ? (median - cheapest) / cheapest : 0.0;
    }

    /// <summary>What a test has the solver's warming up cost, in place of what it did.</summary>
    private static readonly AsyncLocal<Budget?> ForcedWarmUp = new();

    /// <summary>Has the solver's code take <paramref name="seconds"/> to warm up, in the calling flow, until disposed.</summary>
    /// <param name="seconds">How long; what it really takes depends on what the process ran before.</param>
    /// <returns>What restores what was in force before, when disposed.</returns>
    internal static IDisposable WarmUpForTest(double seconds) => Override(ForcedWarmUp, new Budget(seconds));

    /// <summary>The ways through the solver this process has timed until they were no faster.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Warm = new(StringComparer.Ordinal);

    /// <summary>Which way through the solver an element's solve takes, which is which code has to be compiled for it.</summary>
    /// <param name="element">A solved element.</param>
    /// <param name="plan">What its solve holds, which says which coarse levels it is solved on.</param>
    /// <returns>A name for the way.</returns>
    internal static string SolverPath(CompiledField element, SolveMemory? plan) =>
        element.Solve3D is not null
            ? plan is { Galerkin: true } ? "volume, levels from the operator" : "volume, levels from the geometry"
            : $"plane, {element.Solve?.Symmetry}";

    /// <summary>Times a pilot as <see cref="Settled"/> does, warming its code up unless this process has.</summary>
    /// <param name="path">The way through the solver it takes, as <see cref="SolverPath"/> names it.</param>
    /// <param name="warming">A smaller solve that takes the same way, returning its milliseconds.</param>
    /// <param name="pilot">The pilot, returning its milliseconds.</param>
    /// <param name="standAside">What is done between passes; a pause where omitted.</param>
    /// <returns>As <see cref="Settled"/>.</returns>
    /// <remarks>
    /// A pilot cut off by its budget has not shown its code to be warm, so the next one is not taken to be.
    /// </remarks>
    internal static (double Milliseconds, double WarmUp, double Spread, bool NoFaster) TimedOn(
        string path, Func<double> warming, Func<double> pilot, Action? standAside = null)
    {
        var timed = Settled(warming, pilot, !Warm.ContainsKey(path), standAside);

        if (timed.NoFaster)
        {
            Warm[path] = true;
        }

        return timed;
    }

    /// <summary>Times a pilot solve once the code it runs has settled, and says what getting there cost.</summary>
    /// <param name="warming">A smaller solve of the same kind, returning its milliseconds.</param>
    /// <param name="pilot">The pilot, returning its milliseconds.</param>
    /// <param name="cold">Whether this process has yet to time a solve of this kind.</param>
    /// <param name="standAside">What is done between passes of cold code; a pause where omitted.</param>
    /// <returns>
    /// The cheapest pass in milliseconds; what the slower ones before the settled ones took over what they would have, warm;
    /// how far a typical settled pass is above the cheapest; and whether it stopped for being no faster and not for its budget.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>The first solves of a process run code the runtime has not optimized</b>, and optimized code is put in place only
    /// once nothing new has been compiled for a tenth of a second. Five repeats back to back within a
    /// second never got there: they gave 12.7 s per million nodes on <c>linear-ion-trap-3d</c> and 9.5 on
    /// <c>lcq-ion-trap</c>, where a study runs at 1.4, so every evaluation was billed the compiling.
    /// </para>
    /// <para>
    /// <b>So it stands aside between passes, and stops when <see cref="PassesNoFaster"/> in a row are no faster.</b> The first few are on a mesh
    /// coarser again, which runs the same code for an eighth of the work.
    /// </para>
    /// <para>
    /// <b>What it cost is not thrown away.</b> A run in a new process pays it too, once, and that is most of what a small
    /// model's run takes.
    /// </para>
    /// </remarks>
    internal static (double Milliseconds, double WarmUp, double Spread, bool NoFaster) Settled(
        Func<double> warming, Func<double> pilot, bool cold, Action? standAside = null)
    {
        standAside ??= () => Thread.Sleep(WarmingPauseMs);

        var small = new List<double>();
        var passes = new List<double>();

        try
        {
            while (cold && small.Count < WarmingPasses && small.Sum() < PilotRepeatBudgetMs)
            {
                small.Add(warming());
                standAside();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // An electrode this mesh cannot hold; the pilot's may.
        }

        var best = double.PositiveInfinity;
        var stale = 0;

        var budget = cold ? ColdPilotBudgetMs : PilotRepeatBudgetMs;

        while (stale < PassesNoFaster && passes.Count < SettlingPasses && passes.Sum() < budget)
        {
            if (cold && passes.Count > 0)
            {
                standAside();
            }

            passes.Add(pilot());
            stale = passes[^1] < StillFaster * best ? 0 : stale + 1;
            best = Math.Min(best, passes[^1]);
        }

        // Of the passes before the ones that were no faster: a slow one among those is the computer's doing.
        var over = small.Sum(took => took - small.Min()) + passes.SkipLast(stale).Sum(took => took - best);

        return (best, cold ? over : 0.0, Above(passes.TakeLast(PassesNoFaster), best), stale >= PassesNoFaster);
    }

    /// <summary>How long the repeats may cost in total before settling for what is measured.</summary>
    private const double PilotRepeatBudgetMs = 1000.0;

    /// <summary>The same for a pilot whose code is still being compiled, in milliseconds.</summary>
    /// <remarks>
    /// A first pass of <c>ion-processor-3d</c> takes three times what the later ones do. Where it came to just over a
    /// second it was the only one, and one estimate in a dozen billed 7.9 s for a solve of 2.9.
    /// </remarks>
    private const double ColdPilotBudgetMs = 3000.0;

    /// <summary>
    /// The most a declared-resolution pilot's solve may be estimated to cost before an estimate
    /// declines to fly one, in seconds: the same second the pilots' own repeats are allowed.
    /// </summary>
    private const double DeclaredPilotSolveBudgetSeconds = PilotRepeatBudgetMs / 1000.0;

    /// <summary>
    /// Set within a test, through <see cref="DeclaredPilotSolveBudgetForTest"/>, to the budget a
    /// declared-resolution pilot's solve is held to in place of the shipped one.
    /// </summary>
    private static readonly AsyncLocal<Budget?> ForcedDeclaredBudget = new();

    /// <summary>A budget in seconds, boxed so a test seam can hold one or none.</summary>
    /// <param name="Seconds">The budget.</param>
    private sealed record Budget(double Seconds);

    /// <summary>
    /// Holds a declared-resolution pilot's solve to <paramref name="seconds"/> in the calling flow
    /// until disposed. The solve's estimate is a rate measured on this machine at this moment, so
    /// which side of the shipped second a small model falls on depends on how loaded the machine
    /// is; a test of what either side says sets the budget and takes the machine out of it.
    /// </summary>
    /// <param name="seconds">The budget: infinity to always fly the pilot, zero never to.</param>
    /// <returns>What restores the budget that was in force before, when disposed.</returns>
    internal static IDisposable DeclaredPilotSolveBudgetForTest(double seconds) =>
        Override(ForcedDeclaredBudget, new Budget(seconds));

    /// <summary>What a model's solves are worth beside another's, at the documented rates: arithmetic, nothing timed.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>Nodes times channels, a volume's weighted by what it costs beside a plane's.</returns>
    internal static double SolveWork(CompiledModel model) =>
        DeclaredSolveSeconds(model, SecondsPerMegaNode, VolumeSecondsPerMegaNode);

    /// <summary>What solving every element at the declared mesh is estimated to cost, in seconds.</summary>
    /// <param name="model">The validated model.</param>
    /// <param name="planeSecondsPerMegaNode">The plane rate measured or documented above.</param>
    /// <param name="volumeSecondsPerMegaNode">The volume rate.</param>
    /// <returns>
    /// The sum over the solved elements of rate times nodes times basis channels; arithmetic on
    /// the boxes and the drives, nothing solved.
    /// </returns>
    /// <remarks>
    /// A driven or staged geometry is one solve per basis channel, each over the whole mesh, so the
    /// channel count multiplies the cost - taken from the same statement the memory figure is built
    /// from (<see cref="Plans"/>), which decomposes the drives and the stages once.
    /// </remarks>
    internal static double DeclaredSolveSeconds(
        CompiledModel model, double planeSecondsPerMegaNode, double volumeSecondsPerMegaNode) =>
        DeclaredSolveSeconds(model, Plans(model), planeSecondsPerMegaNode, volumeSecondsPerMegaNode);

    /// <summary>What solving every element at the declared mesh is estimated to cost, from statements already made.</summary>
    /// <param name="model">The validated model.</param>
    /// <param name="plans">Each element's solve statement, as <see cref="Plans"/> gives them.</param>
    /// <param name="planeSecondsPerMegaNode">The plane rate.</param>
    /// <param name="volumeSecondsPerMegaNode">The volume rate.</param>
    /// <returns>The sum over the solved elements of rate times nodes times basis channels.</returns>
    private static double DeclaredSolveSeconds(
        CompiledModel model, List<SolveMemory?> plans, double planeSecondsPerMegaNode, double volumeSecondsPerMegaNode)
    {
        var total = 0.0;

        for (var index = 0; index < model.Fields.Count; index++)
        {
            if (plans[index] is not { } plan)
            {
                continue;
            }

            var rate = model.Fields[index].Solve3D is not null ? volumeSecondsPerMegaNode : planeSecondsPerMegaNode;

            total += rate * plan.Nodes * Math.Max(1, plan.Channels) / 1e6;
        }

        return total;
    }

    /// <summary>Whether one evaluation of a study's figure is a whole sequenced run.</summary>
    /// <param name="figureOfMerit">The study's figure, or an extension objective's name.</param>
    /// <param name="studyPath">The study file, whose project holds the extension when none is given.</param>
    /// <param name="projectRoot">The project the study runs in, as the study verbs are given it, or null.</param>
    /// <returns>
    /// The registry's answer for a built-in figure; for an extension objective, whether any figure
    /// its manifest declares reads the sequenced run.
    /// </returns>
    /// <remarks>
    /// An extension is handed every figure its manifest declares, each evaluated on the model - so
    /// one that declares a transit is handed a whole sequenced run per evaluation, and costs one.
    /// An extension that cannot be found is refused, at <c>/figureOfMerit</c>, as the study itself
    /// would refuse it - and asked whether or not the estimate calibrates, so the answer does not
    /// depend on how it was asked.
    /// </remarks>
    internal static bool ReadsTheSequencedRun(string? figureOfMerit, string studyPath, string? projectRoot = null)
    {
        if (!ExtensionObjective.Names(figureOfMerit))
        {
            return FiguresOfMerit.ReadsTheSequencedRun(figureOfMerit);
        }

        var project = projectRoot is not null
            ? new Project.ProjectLayout(projectRoot)
            : Project.ProjectLayout.Of(studyPath);

        return ExtensionObjective.DeclaredFigures(figureOfMerit!, project.Extensions)
            .Any(FiguresOfMerit.ReadsTheSequencedRun);
    }

    /// <summary>How long a phase's trajectory leg lasts, as the run computes it.</summary>
    /// <param name="phase">The phase, or null for no phase.</param>
    /// <param name="startsAt">When it begins on the instrument's timeline, as the run takes it.</param>
    /// <returns>Its end less its start, and infinity for no phase.</returns>
    /// <remarks>
    /// <c>SequencedRun</c> flies a leg to <c>phase.EndsAtSeconds - started</c>; asked here by the
    /// same subtraction, so the pilot's ceiling is the leg's to the bit.
    /// </remarks>
    internal static double Leg(CompiledPhase? phase, double startsAt) =>
        phase is null ? double.PositiveInfinity : phase.EndsAtSeconds - startsAt;

    /// <summary>What the integration costs, measured by flying a little of it.</summary>
    /// <param name="model">The validated model.</param>
    /// <param name="coarsening">How much coarser the pilot field is than the real one.</param>
    /// <param name="windowSeconds">How much flight to fly, or null for the pilot fraction.</param>
    /// <returns>Estimated seconds for the whole flight, and how that was arrived at.</returns>
    /// <remarks>
    /// <para>
    /// <b>This term used to be left out entirely</b>, on the argument that its cost "depends
    /// on the path, which depends on the field this has not solved yet". That is true and it
    /// is not a reason to report nothing: for a multi-reflection analyzer the flight is the
    /// dominant cost, and an estimate that silently omits the dominant term is worse than no
    /// estimate. GRD-8 asks for a number available without doing the work, not for a number
    /// covering only the part that was easy to predict.
    /// </para>
    /// <para>
    /// So it is <b>measured rather than modeled</b>: fly a twentieth of the declared flight
    /// and scale by how much of it was covered. Step size is chosen by the controller from
    /// the field the ion is actually in, so no formula predicts it - but the ion will tell
    /// you if you ask it for a moment.
    /// </para>
    /// <para>
    /// <b>Flown through a coarsened field, which biases the answer downward.</b> A gridded
    /// field caps the step by its own cell size, so a coarser field permits longer steps and
    /// fewer of them wherever the integration is resolution-limited rather than
    /// tolerance-limited. The caveat is stated rather than corrected by a factor, because
    /// which of the two limits binds depends on the model.
    /// </para>
    /// </remarks>
    /// <param name="spanSeconds">
    /// The simulated time the run spends as trajectories (<see cref="Spans"/>), which the pilot
    /// is scaled to; the whole declared flight when omitted.
    /// </param>
    /// <param name="phase">
    /// The phase of a sequenced run the pilot flies through, or null to fly from the start of
    /// the flight. A sequenced run's trajectory leg starts at its phase's start, against the
    /// instrument as it is then (<c>SequencedRun</c> shifts the field the same way), so a pilot
    /// flown from zero would time the phases before it - a hold with nothing pushing, say -
    /// and scale that to the extraction.
    /// </param>
    /// <param name="built">
    /// The coarsened model and its field, solved once by the caller and shared by every phase it
    /// pilots - the geometry cannot change between phases - or null to solve them here.
    /// </param>
    /// <param name="startsAt">
    /// When that phase begins: the end of the phase before it, as the run takes it, and zero for
    /// the first or for no phase.
    /// </param>
    private static Pilot PilotFlight(
        CompiledModel model,
        double coarsening,
        double? windowSeconds = null,
        double? spanSeconds = null,
        CompiledPhase? phase = null,
        (CompiledModel Model, Fields.IElectrostaticField Field)? built = null,
        double startsAt = 0.0)
    {
        try
        {
            if (ForcedPilot.Value?.Invoke(coarsening) is { } forced)
            {
                return forced;
            }

            var (coarse, solved) = built ?? Coarsened(model, coarsening);

            // The run's own shift and the run's own leg, so the pilot and the leg see one instrument.
            var field = SequencedRun.Instant(solved, startsAt, phase?.EndsAtSeconds ?? double.PositiveInfinity);

            var species = Transport.IonSpecies.FromModel(coarse);

            var launch = new Transport.PhaseState(
                coarse.SourcePosition, coarse.SourceDirection * coarse.LaunchSpeedSi());

            var detector = Transport.Integration.DetectorSurface.Of(coarse);

            var span = spanSeconds ?? coarse.MaximumFlightTimeSi;

            if (ForcedPilotOverSpan.Value?.Invoke(span) is { } spanned)
            {
                return spanned;
            }

            // Inside the phase flown: past its end the field is the next phase's. Measured as the
            // run measures its leg - the phase's end on the instrument's timeline less when it
            // starts - rather than the declared duration, which differs from that by the rounding
            // of the sum: longer by an ulp, the pilot's ceiling sits past the switch the leg
            // reports at its end, and the pilot flies into the next phase the leg never enters.
            var window = Math.Min(
                windowSeconds ?? (span * PilotFlightFraction),
                Leg(phase, startsAt));

            var settings = new Transport.Integration.IntegrationSettings
            {
                RelativeTolerance = coarse.RelativeTolerance,
                MaximumFlightTime = window,
                MaximumSteps = PilotStepCeiling,
            };

            // A DECLARED GAS TAKES PART. Without this the pilot flew in vacuum and the
            // basis still said "the whole flight, measured", so a model at 1e-2 mbar was
            // costed by a flight that schedules none of the thousands of collisions the
            // real one does - and the estimate ran under, which is the direction
            // Amendment 33 exists to prevent. The same silent substitution RunCommand's
            // own comment warns against, and that this repo already fixed once for the
            // regime inspector.
            //
            // A fresh sampler per attempt, because CheapestMilliseconds repeats the flight
            // and a shared one would let the second attempt continue the first's draws -
            // a different trajectory, timed as though it were the same one.
            var gas = DeclaredFlight.GasFor(coarse);

            Transport.Integration.TrajectoryResult flown = default!;

            var pilotSeconds = CheapestMilliseconds(
                () => flown = Transport.Integration.TrajectoryIntegrator.Integrate(
                    launch,
                    species,
                    field,
                    settings,
                    detector,
                    collisions: DeclaredFlight.Collisions(coarse, gas, species)))
                / 1000.0;
            var covered = flown.FlightTimeSeconds;

            // WHAT THE LADDER'S TIGHTER FLIGHTS COST, counted in steps a second of flight. By the step
            // controller's exponent three flights cost 5.1 of the first; the Astral's cost 6.0, and an ion whose
            // step the drive or the mesh holds takes the same at each and costs 3.
            var (ladder, finest) = (LadderFlights, CompanionFlightFactor);

            if (pilotSeconds < LadderPilotSeconds && flown.AcceptedSteps > 0 && covered > 0.0)
            {
                var pace = flown.AcceptedSteps / covered;

                (ladder, finest) = (1.0, 1.0);

                for (var rung = 1; rung < Transport.Integration.FlightTimeStudy.DefaultRefinements; rung++)
                {
                    var tighter = Transport.Integration.TrajectoryIntegrator.Integrate(
                        launch, species, field, Transport.Integration.FlightTimeStudy.Refined(settings, rung), detector,
                        collisions: DeclaredFlight.Collisions(coarse, gas, species));

                    finest = tighter.FlightTimeSeconds > 0.0
                        ? Math.Max(1.0, tighter.AcceptedSteps / tighter.FlightTimeSeconds / pace)
                        : finest;
                    ladder += finest;
                }
            }

            // Arrived or absorbed inside the window: the flight is over, so this is not an
            // extrapolation at all - it is the measurement.
            // Its cost is for the time it flew, which is less than the phase where the ion
            // arrived early - the rate another phase is charged at is per simulated second covered.
            if (flown.Outcome is Transport.Integration.TrajectoryOutcome.StopConditionMet
                or Transport.Integration.TrajectoryOutcome.StruckElectrode)
            {
                return new(
                    pilotSeconds,
                    $"the whole flight, measured: it ended as {flown.Outcome} after "
                    + $"{covered * 1e6:G4} us and {flown.AcceptedSteps:N0} steps",
                    true,
                    covered) { Ladder = ladder, Finest = finest };
            }

            if (covered <= 0.0)
            {
                return new(0.0, "not measured: the pilot flight covered no time at all", false, 0.0);
            }

            var scale = span / covered;

            return new(
                pilotSeconds * scale,
                $"{flown.AcceptedSteps:N0} steps over {covered * 1e6:G4} us took "
                + $"{pilotSeconds * 1000.0:F0} ms, scaled to "
                + (phase is not null
                    ? $"its {span * 1e6:G4} us, flown from the source through phase '{phase.Name}' as it is from {startsAt * 1e6:G4} us"
                    : spanSeconds is null
                        ? $"the declared {span * 1e6:G4} us"
                        : $"the {span * 1e6:G4} us the run spends as trajectories")
                + (coarsening == 1.0
                    ? ". Flown through the field solved at the declared mesh, the run's own"
                    : ". Flown through a field solved at "
                        + $"{coarsening:G2}x the cell size, so this is a FLOOR wherever the step is "
                        + "capped by resolution rather than by tolerance"),
                true,
                span) { Ladder = ladder, Finest = finest };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new(0.0, $"not measured: a pilot flight could not be flown ({exception.GetType().Name})", false, 0.0);
        }
    }

    /// <summary>What a pilot found a stretch of trajectory flight costs.</summary>
    /// <param name="Seconds">The cost, in seconds of this machine.</param>
    /// <param name="How">How it was arrived at, for the basis.</param>
    /// <param name="Measured">Whether anything was measured; where not, the cost is unknown rather than nothing.</param>
    /// <param name="CoveredSeconds">
    /// The simulated time <paramref name="Seconds"/> is the cost of: the span scaled to, or the
    /// flight itself where the ion arrived or struck before the span was over. Read of one phase's
    /// pilot, to charge the rest per simulated second flown; zero for a sum over phases.
    /// </param>
    internal readonly record struct Pilot(double Seconds, string How, bool Measured, double CoveredSeconds)
    {
        /// <summary>How many of this flight the convergence ladder's flights cost together.</summary>
        public double Ladder { get; init; } = LadderFlights;

        /// <summary>How many of this flight the ladder's finest costs.</summary>
        public double Finest { get; init; } = CompanionFlightFactor;
    }

    /// <summary>
    /// What the convergence ladder's flights cost beside one at the declared tolerance, by the step controller's exponent of a
    /// fifth: 1, 1.58 and 2.51.
    /// </summary>
    internal static readonly double LadderFlights =
        Enumerable.Range(0, Transport.Integration.FlightTimeStudy.DefaultRefinements).Sum(rung => Math.Pow(10.0, 0.2 * rung));

    /// <summary>
    /// Set within a test, through <see cref="PilotsForTestBy"/>, to what a pilot flight at a
    /// coarsening reports - or null for that pilot to be flown.
    /// </summary>
    private static readonly AsyncLocal<Func<double, Pilot?>?> ForcedPilot = new();

    /// <summary>
    /// Makes every pilot flight in the calling flow fail until disposed, which is how a test
    /// reaches what the estimate does with a cost it could not measure: no model fails to fly
    /// that the run itself would fly.
    /// </summary>
    /// <returns>What restores pilots when disposed.</returns>
    internal static IDisposable FailPilotsForTest() =>
        PilotsForTest(new Pilot(0.0, "not measured: pilot flights are made to fail for a test", false, 0.0));

    /// <summary>
    /// Makes every pilot flight in the calling flow report <paramref name="pilot"/> until disposed,
    /// so a test can hold the flight term at a known value and check the arithmetic around it.
    /// </summary>
    /// <param name="pilot">What each pilot reports.</param>
    /// <returns>What restores the pilots that were in force before, when disposed.</returns>
    internal static IDisposable PilotsForTest(Pilot pilot) => PilotsForTestBy(_ => pilot);

    /// <summary>
    /// Makes each pilot flight in the calling flow report what <paramref name="pilot"/> says for
    /// its coarsening, or be flown where that is null, until disposed.
    /// </summary>
    /// <param name="pilot">What a pilot at a coarsening reports, or null to fly it.</param>
    /// <returns>What restores the pilots that were in force before, when disposed.</returns>
    internal static IDisposable PilotsForTestBy(Func<double, Pilot?> pilot) => Override(ForcedPilot, pilot);

    /// <summary>
    /// Set within a test, through <see cref="PilotsForTestOverSpan"/>, to what a pilot over a span of
    /// simulated time reports - or null for that pilot to be flown.
    /// </summary>
    private static readonly AsyncLocal<Func<double, Pilot?>?> ForcedPilotOverSpan = new();

    /// <summary>
    /// Makes each pilot flight in the calling flow report what <paramref name="pilot"/> says for the
    /// span of simulated time it is scaled to, until disposed - so a test can see which flight was
    /// piloted, not only that one was.
    /// </summary>
    /// <param name="pilot">What a pilot over a span reports, or null to fly it.</param>
    /// <returns>What restores the pilots that were in force before, when disposed.</returns>
    internal static IDisposable PilotsForTestOverSpan(Func<double, Pilot?> pilot) => Override(ForcedPilotOverSpan, pilot);

    /// <summary>Sets a test seam in the calling flow until disposed.</summary>
    /// <typeparam name="T">What the seam holds.</typeparam>
    /// <param name="slot">The seam.</param>
    /// <param name="value">What to put in it.</param>
    /// <returns>What puts back the value that was in force when it was set, nested or not.</returns>
    private static Restoring<T> Override<T>(AsyncLocal<T?> slot, T? value)
        where T : class
    {
        var before = slot.Value;
        slot.Value = value;
        return new Restoring<T>(slot, before);
    }

    /// <summary>Puts back what a test seam held when an override was taken.</summary>
    /// <typeparam name="T">What the seam holds.</typeparam>
    /// <param name="slot">The seam.</param>
    /// <param name="before">What was in force.</param>
    private sealed class Restoring<T>(AsyncLocal<T?> slot, T? before) : IDisposable
        where T : class
    {
        /// <inheritdoc/>
        public void Dispose() => slot.Value = before;
    }

    /// <summary>The model with every solve coarsened, and its field solved once.</summary>
    private static (CompiledModel Model, Fields.IElectrostaticField Field) Coarsened(CompiledModel model, double coarsening)
    {
        var coarse = model with
        {
            Fields = [.. model.Fields.Select(f => f with
            {
                Solve = f.Solve is null ? null : f.Solve with { CellSize = f.Solve.CellSize * coarsening },
                Solve3D = f.Solve3D is null ? null : f.Solve3D with { CellSize = f.Solve3D.CellSize * coarsening },
            })],
        };

        var (field, _) = Fields.FieldAssembly.BuildReported(coarse);

        return (coarse, field);
    }

    /// <summary>How the documented rate describes itself when nothing was measured.</summary>
    private static string Documented(double rate) =>
        $"{rate:G3} s per million nodes, the documented rate for this engine's own machine - "
        + "nothing was measured here, so treat it as a scale rather than a time";


    /// <summary>What a solve costs per node ON THIS MACHINE, measured rather than quoted.</summary>
    /// <param name="pilot">A function that solves a copy so many times coarser and returns its node count.</param>
    /// <param name="fallback">The documented rate, used when the pilot is too quick to time.</param>
    /// <param name="path">The way through the solver it takes, as <see cref="SolverPath"/> names it.</param>
    /// <returns>
    /// The rate in seconds per million nodes, how it was arrived at, how far the passes spread, what was spent warming up,
    /// and whether the rate was measured.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>A hardcoded rate is a statement about the machine it was measured on.</b> This one
    /// was 13 s per million nodes, taken from the shipped templates on a developer box, and
    /// it is what an estimate on somebody else's hardware would have been quoting. GRD-8
    /// wants a number available without doing the work; it does not want a number about the
    /// wrong computer.
    /// </para>
    /// <para>
    /// <b>Calibrated on the model's own geometry, coarsened</b>, rather than on a fabricated
    /// pilot. The rate is not a property of the solver alone: a boundary-value problem
    /// converges faster per node than one with interior electrodes, which is exactly the
    /// spread the old constant papered over by taking the larger figure. Coarsening the real
    /// geometry keeps the electrodes, the boundary conditions and the difficulty, so what is
    /// measured is this solve on this machine.
    /// </para>
    /// <para>
    /// A pilot too quick to time measures the scheduler, so below a floor the documented
    /// constant is used and the basis line says which it was.
    /// </para>
    /// </remarks>
    private static (double Rate, string How, double Spread, double WarmUpMs, bool Measured) CalibrateRate(
        Func<double, long> pilot, double fallback, string path)
    {
        try
        {
            var nodes = 0L;

            var (milliseconds, warmUp, spread, _) = TimedOn(
                path,
                () => Timed(() => pilot(PilotCoarsening * WarmingCoarsening)),
                () => Timed(() => nodes = pilot(PilotCoarsening)));

            if (nodes <= 0 || milliseconds < PilotFloorMs)
            {
                return (
                    fallback,
                    $"{fallback:G3} s per million nodes, the documented rate: a pilot solve of "
                    + $"{nodes:N0} nodes took {milliseconds:F1} ms, too little to time",
                    0.0,
                    warmUp,
                    false);
            }

            var rate = milliseconds / 1000.0 / (nodes / 1e6);

            return (
                rate,
                $"{rate:G3} s per million nodes, measured on this machine by solving this "
                + $"geometry at {PilotCoarsening:G2}x the cell size - {nodes:N0} nodes in "
                + $"{milliseconds:G3} ms, repeats spreading {spread:P0} - and extrapolated on "
                + "node count, which holds because multigrid cycle counts are grid-independent",
                spread,
                warmUp,
                true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A coarsened geometry can fail where the real one would not: an electrode too
            // small to be represented at twice the cell size is refused by the same guard
            // that protects a real solve. That is the pilot being unrepresentative, not the
            // model being wrong, so it falls back rather than failing the estimate.
            return (
                fallback,
                $"{fallback:G3} s per million nodes, the documented rate: this geometry does "
                + "not survive being coarsened for a pilot, so nothing was measured here",
                0.0,
                0.0,
                false);
        }
    }

    /// <summary>What the solved elements of a model cost a node, each of them and the dearest.</summary>
    /// <param name="PerElement">Seconds per million nodes of each field element, zero for one that is not solved.</param>
    /// <param name="Dearest">The dearest of them, or the documented rate where there is none.</param>
    /// <param name="How">How that was arrived at; empty where the model has no element of the kind.</param>
    /// <param name="Spread">How far the pilots' passes spread, at most.</param>
    /// <param name="WarmUpSeconds">What was spent before the solver's code was up to speed.</param>
    /// <param name="Timed">Which elements' rates are their own, timed here; the others' are documented or a neighbor's.</param>
    private sealed record SolveRates(
        IReadOnlyList<double> PerElement,
        double Dearest,
        string How,
        double Spread,
        double WarmUpSeconds,
        IReadOnlySet<int> Timed);

    /// <summary>What a test has each solved element timed at, null for one that could not be.</summary>
    private static readonly AsyncLocal<Func<int, double?>?> ForcedRates = new();

    /// <summary>
    /// Has each solved element of the calling flow's estimates timed at what <paramref name="rate"/> says, until disposed,
    /// so that what is done with the rates can be checked without a clock.
    /// </summary>
    /// <param name="rate">Seconds per million nodes of the element at an index, or null for one that cannot be coarsened.</param>
    /// <returns>What restores what was in force before, when disposed.</returns>
    internal static IDisposable RatesForTest(Func<int, double?> rate) => Override(ForcedRates, rate);

    /// <summary>Times every plane, or every volume, of a model.</summary>
    /// <param name="model">The model.</param>
    /// <param name="plans">What each element's solve holds.</param>
    /// <param name="volume">Whether the volumes are asked about, or the planes.</param>
    /// <param name="calibrate">Whether to time anything, or quote the documented rate.</param>
    /// <returns>The rates.</returns>
    /// <remarks>
    /// Each by itself: a rate has in it how many channels a geometry is driven through and how much metal it holds, and
    /// the first element's stood for all. On <c>linear-ion-trap-3d</c> the first costs twice what the
    /// others do. Past <see cref="ElementPilotBudgetMs"/> the rest are billed at the dearest timed.
    /// </remarks>
    private static SolveRates RatesOf(CompiledModel model, List<SolveMemory?> plans, bool volume, bool calibrate)
    {
        var documented = volume ? VolumeSecondsPerMegaNode : SecondsPerMegaNode;
        var rates = new double[model.Fields.Count];
        var solved = Enumerable.Range(0, rates.Length)
            .Where(i => volume ? model.Fields[i].Solve3D is not null : model.Fields[i].Solve is not null)
            .ToList();

        if (solved.Count == 0 || !calibrate)
        {
            solved.ForEach(i => rates[i] = documented);

            return new(rates, documented, solved.Count == 0 ? string.Empty : Documented(documented), 0.0, 0.0, new HashSet<int>());
        }

        var pilots = new List<(double Rate, string How, double Spread, double WarmUpMs, bool Measured)>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var since = 0.0;

        foreach (var index in solved)
        {
            // The first is timed whatever it takes, and what it takes is not the others' budget.
            if (pilots.Count > 1 && clock.Elapsed.TotalMilliseconds - since > ElementPilotBudgetMs)
            {
                break;
            }

            pilots.Add(ForcedRates.Value is { } forced
                ? (forced(index) ?? documented, "a rate, for a test", 0.0, 0.0, forced(index) is not null)
                : CalibrateRate(
                    coarser => Coarser(model.Fields[index], coarser), documented, SolverPath(model.Fields[index], plans[index])));
            since = pilots.Count == 1 ? clock.Elapsed.TotalMilliseconds : since;
        }

        // Of the ones measured, where any was: an element that would not coarsen is nearer to its neighbors than to
        // a rate from another machine.
        var from = pilots.Any(p => p.Measured) ? pilots.Where(p => p.Measured) : pilots;
        var dearest = from.MaxBy(p => p.Rate);

        for (var i = 0; i < solved.Count; i++)
        {
            rates[solved[i]] = i < pilots.Count && pilots[i].Measured ? pilots[i].Rate : dearest.Rate;
        }

        return new(
            rates,
            dearest.Rate,
            dearest.How + (solved.Count > 1 ? $"; the dearest of the {solved.Count}, {(pilots.Count < solved.Count ? $"{pilots.Count} of which were" : "each")} timed by itself" : string.Empty),
            pilots.Max(p => p.Spread),
            ForcedWarmUp.Value?.Seconds ?? (pilots.Sum(p => p.WarmUpMs) / 1000.0),
            solved.Where((_, i) => i < pilots.Count && pilots[i].Measured).ToHashSet());
    }

    /// <summary>Solves one element on a coarser mesh, and returns the nodes of it.</summary>
    private static long Coarser(CompiledField element, double coarser)
    {
        if (element.Solve3D is { } volume)
        {
            var geometry = Fields.Solved.Geometry3D.Of(volume) with { CellSize = volume.CellSize * coarser };

            _ = Fields.Solved.GeometryBuilder3D.BuildField(geometry);

            return Fields.Solved.GeometryBuilder3D.BuildGrid(geometry).NodeCount;
        }

        var plane = element.Solve! with { CellSize = element.Solve!.CellSize * coarser };

        _ = Fields.Solved.GeometryBuilder.Build(plane);

        return Fields.Solved.GeometryBuilder.BuildGrid(plane).NodeCount;
    }


    /// <summary>Estimates a model's cost.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <returns>The estimate.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is null or blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">The model does not validate.</exception>
    /// <param name="calibrate">
    /// Whether to measure this machine by solving a coarsened copy of the model's own
    /// geometry, rather than quoting the documented rates. On by default: an estimate is
    /// worth having about the computer that will do the work. Turned off, the verb keeps
    /// PERF-8's cold-start budget, which a pilot solve does not.
    /// </param>
    /// <param name="threshold">
    /// Seconds above which the estimate says the operation should be confirmed.
    /// </param>
    /// <param name="availableMemoryBytes">
    /// What the process may use, for the comparison the basis makes with the model's peak; this
    /// machine's when omitted. A parameter for the reason <paramref name="threshold"/> is one:
    /// so the comparison can be checked without a machine that is short of memory.
    /// </param>
    /// <param name="snapshots">
    /// How many instants a diffusive run is to record its density at, each a copy of the density
    /// it holds to the end. None for <c>einzel run</c>; a render at an instant asks for one and
    /// an animation for one a frame.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="snapshots"/> is negative.</exception>
    public static EstimateOutcome Execute(
        string modelPath,
        bool calibrate = true,
        double threshold = ThresholdSeconds,
        long? availableMemoryBytes = null,
        int snapshots = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshots);

        var absolute = Path.GetFullPath(modelPath);
        var document = Io.ModelJson.Parse(File.ReadAllText(absolute));
        var validation = ModelValidator.Validate(
            document, null, Path.GetDirectoryName(absolute));

        if (!validation.IsValid)
        {
            throw new Core.Errors.EinzelException(validation.Errors);
        }

        // Several species flown as trajectories: the run solves once and flies each species as
        // a single-ion run, so it is billed one model's estimate and every further species'
        // flights and mesh companion. Each is estimated as the model the run flies it as.
        if (validation.Model!.IsFlownMixture)
        {
            var mixture = validation.Model!;

            var each = Enumerable.Range(0, mixture.Species.Count)
                .Select(i => Estimate(absolute, mixture.ForSpecies(i), calibrate, threshold, availableMemoryBytes, snapshots))
                .ToList();

            // Pushing on each other they are one packet, whose sum is over every pair in it: the
            // square of all the trajectories together and not the sum of each species' square.
            var (charge, chargeBasis) = mixture.ModelsSpaceCharge
                ? SelfField(mixture.ForSpecies(0) with
                {
                    Cloud = mixture.ForSpecies(0).Cloud with
                    {
                        Ions = Enumerable.Range(0, mixture.Species.Count).Sum(i => mixture.ForSpecies(i).Cloud.Ions),
                    },
                })
                : (0.0, string.Empty);

            var further = each.Skip(1).Sum(one => (one.FlightsBilled * one.TrajectorySeconds) + one.MeshCompanionSeconds);
            var total = each[0].Seconds + further + charge - (mixture.ModelsSpaceCharge ? each[0].SelfFieldSeconds : 0.0);
            var measured = each.All(one => one.TrajectoryMeasured);

            return each[0] with
            {
                Seconds = total,
                MemoryMiB = each.Max(one => one.MemoryMiB),
                AboveThreshold = total > threshold || !measured,
                TrajectorySeconds = each.Sum(one => one.TrajectorySeconds),
                MeshCompanionSeconds = each.Sum(one => one.MeshCompanionSeconds),
                TrajectoryMeasured = measured,
                SelfFieldSeconds = charge,
                Basis = mixture.ModelsSpaceCharge
                    ? each[0].Basis + string.Create(
                        Inv,
                        $" Species: the model declares {mixture.Species.Count}, flown as one packet through the one solved field. For all of them together: {chargeBasis}")
                    : each[0].Basis + string.Create(
                    Inv,
                    $" Species: the model declares {mixture.Species.Count}, each flown alone through the one solved field; the flights and the mesh companion are billed once a species, the solve once."),
            };
        }

        return Estimate(absolute, validation.Model!, calibrate, threshold, availableMemoryBytes, snapshots);
    }

    /// <summary>The estimate of one validated model that flies one ion or steps densities.</summary>
    private static EstimateOutcome Estimate(
        string absolute,
        CompiledModel model,
        bool calibrate,
        double threshold,
        long? availableMemoryBytes,
        int snapshots)
    {
        // A recorded instant is a copy of a density, so a run that steps none records none. Asked
        // of every mode the run uses, as the billing below is: a trajectory model whose sequence
        // enters a diffusive phase records densities there.
        var spans = Spans(model);

        //
        // Located at the flag, which is the mistake, in the spelling the command's other options
        // are located by (an export's step and box are "/step" and "/box"): the model is fine.
        if (snapshots > 0 && spans.DiffusiveSeconds <= 0.0)
        {
            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.SchemaInvalid,
                Path = Einzel.Core.Errors.FlagPath.Of("snapshots"),
                Constraint = string.Create(
                    Inv,
                    $"recorded instants are copies of a diffusive run's density, and this run uses no diffusive mode ({string.Join(", ", model.Modes.Order(StringComparer.Ordinal))}), so {snapshots} of them cannot apply"),
                Suggestion = "leave out --snapshots, or estimate a model that steps a density",
            });
        }

        var elements = new List<ElementEstimate>();
        var seconds = 0.0;

        // What every solved element holds, from the solver's own statement. The model's peak is
        // composed from these by `Timeline`, which a study also asks at the ends of its range.
        var plans = Plans(model);
        (int Index, SolveMemory Memory)? largest = null;

        // Measured, and only for the kinds this model contains: a plane-only model
        // must not pay for a volume pilot it will never use.
        var planeRate = RatesOf(model, plans, volume: false, calibrate);
        var volumeRate = RatesOf(model, plans, volume: true, calibrate);

        double Rate(int index) => planeRate.PerElement[index] + volumeRate.PerElement[index];

        // The flight, measured rather than omitted. Only a trajectory run has one: a
        // diffusive run's cost is the density stepping, which is estimated below from the
        // stability limits and needs no pilot.
        var trajectory = calibrate && spans.TrajectorySeconds > 0.0
            ? Pilots(model, spans)
            : new Pilot(0.0, string.Empty, Measured: true, CoveredSeconds: 0.0);

        // A PILOT THAT FAILED COARSENED IS FLOWN AGAIN AS DECLARED before anything is refused:
        // coarsening is this estimate's own economy, and a field solved at twice the cell can fail
        // where the model's own does not - the gate would then refuse a run that takes
        // milliseconds for a reason that is nothing to do with it. Still a pilot, a fraction of
        // the flight, so bounded as the coarse one was; only if this fails too is the cost unknown.
        //
        // BUT ONLY WHERE THAT SOLVE IS CHEAP. Flying at the declared resolution solves the model's
        // own field, which is the run's whole solve - minutes or hours on a volume geometry - and
        // an estimate that does the work it is estimating has stopped being one (GRD-8 gates on a
        // number available without doing the work). So it is tried only where the declared solve
        // is itself estimated within a pilot's budget, and otherwise the failure is reported as it
        // is, for the gate to refuse.
        if (!trajectory.Measured && calibrate && spans.TrajectorySeconds > 0.0)
        {
            // Every channel is in a rate timed on the element, as its pilot solves them all. One that is documented or a
            // neighbor's knows nothing of how many this one has.
            var declaredSolve = Enumerable.Range(0, plans.Count).Sum(i => plans[i] is { } plan
                ? Rate(i) * plan.Nodes / 1e6
                    * (planeRate.Timed.Contains(i) || volumeRate.Timed.Contains(i) ? 1 : Math.Max(1, plan.Channels))
                : 0.0);
            var budget = ForcedDeclaredBudget.Value?.Seconds ?? DeclaredPilotSolveBudgetSeconds;

            if (declaredSolve <= budget)
            {
                var declared = Pilots(model, spans, coarsening: 1.0);

                trajectory = declared with
                {
                    How = declared.Measured
                        ? $"the pilot at {PilotCoarsening:G2}x the cell size could not be measured "
                        + $"({trajectory.How}), so it was flown at the declared resolution: {declared.How}"
                        : $"NOT MEASURED at {PilotCoarsening:G2}x the cell size ({trajectory.How}), "
                        + $"nor at the declared resolution ({declared.How})",
                };
            }
            else
            {
                trajectory = trajectory with
                {
                    How = string.Create(
                        Inv,
                        $"NOT MEASURED at {PilotCoarsening:G2}x the cell size ({trajectory.How}), and not "
                        + $"flown at the declared resolution: its solve is estimated at {declaredSolve:G3} s, "
                        + $"over the {budget:G3} s an estimate spends on a pilot"),
                };
            }
        }

        // A CLOUD FLIES ONCE PER ION THROUGH ONE SOLVED FIELD, so the flight is paid as many
        // times as there are ions and the solve is paid once. Costing a single trajectory
        // was silently short by the ion count - the shipped rectilinear trap declares 2000
        // of them - which is the same defect this command already had for studies, where
        // the number was short by the evaluation count.
        //
        // Not multiplied for a diffusive run, which steps a density and produces no
        // trajectories at all, nor for a space-charge run, which advances the whole packet
        // in lockstep so its members are not independent flights. In both the model's own
        // cost already IS the whole run.
        var members = Flown(model, spans);
        var billedFlights = RunFlights(model, spans, trajectory.Ladder);

        seconds += billedFlights * trajectory.Seconds;

        var basis = string.Join(
            " ",
            new[]
            {
                planeRate.How.Length > 0 ? "Plane solves: " + planeRate.How + "." : string.Empty,
                volumeRate.How.Length > 0 ? "Volume solves: " + volumeRate.How + "." : string.Empty,
                trajectory.How.Length > 0 ? "Trajectory: " + trajectory.How + "." : string.Empty,

                billedFlights > members && trajectory.Seconds > 0.0
                    ? string.Create(
                        Inv,
                        $"A run flies the nominal ion {Transport.Integration.FlightTimeStudy.DefaultRefinements} times, each at a tenth of the tolerance of the one before, for the flight time's interval: {trajectory.Ladder:G3} times that.")
                    : string.Empty,

                // The figure is of one processor, which is the direction that cannot
                // under-bill: how far several divide it depends on the machine's real cores
                // and on what else is running, and nothing here measures either.
                members >= FiguresOfMerit.FewestIonsAcrossCores
                    ? string.Create(
                        Inv,
                        $"Cloud: the {members} flights are billed as one processor would make them; the run makes them on every processor, so its wall clock is below the trajectory share by up to the number of cores.")
                    : string.Empty,
            }.Where(part => part.Length > 0));

        for (var index = 0; index < model.Fields.Count; index++)
        {
            var element = model.Fields[index];

            // A volume solve is the most expensive thing a model can ask for and was
            // costed at zero, because this loop tested `Solve` and never `Solve3D` - so
            // `estimate` reported "0.00 s" for the one element whose cost the gate exists
            // to gate on. GRD-8 wants a number available without doing the work, and a
            // number that is always nought is worse than none: it reads as an answer.
            if (element.Solve3D is { } volume)
            {
                // The whole geometry, drives and stages included, though nothing here is
                // solved: BuildGrid is arithmetic on the box, and the memory statement needs
                // the channel count, which is a decomposition of the drives and the stages. A
                // geometry copied without them reads as one channel whatever it declares.
                var space = Fields.Solved.GeometryBuilder3D.BuildGrid(Fields.Solved.Geometry3D.Of(volume));

                var volumeNodes = space.NodeCount;

                var volumeSeconds = Rate(index) * volumeNodes / 1e6;

                // THE SOLVER'S OWN STATEMENT OF WHAT IT HOLDS, not a constant here. This was
                // 48 bytes a node - three fields and some restriction buffers - and a volume
                // solve held five times that: the conductor mask and cut links storing all
                // six arms of every node were 105 bytes before a field was allocated, and the
                // Galerkin hierarchy then stores the fine operator and forms its first coarse
                // level from it. Measured at 241.8 bytes a node on the Astral then, and 150.8
                // with the cut links stored over their cut arms, and 132.2 once forming that level
                // took no scratch over the fine grid; the Astral at a 1 mm cell was billed 3.1 GiB
                // and needs about 8.3.
                var volumePlan = plans[index]!;
                var volumeMemory = volumePlan.PeakBytes / Mebibyte;

                if (largest is null || volumePlan.PeakBytes > largest.Value.Memory.PeakBytes)
                {
                    largest = (index, volumePlan);
                }

                elements.Add(new ElementEstimate
                {
                    Index = index,
                    Type = element.Kind.ToString(),
                    Nodes = [space.CountX, space.CountY, space.CountZ],
                    NodeCount = volumeNodes,
                    MemoryMiB = volumeMemory,
                    Seconds = volumeSeconds,
                    RequestedCell = volume.CellSize,
                    Spacing = [space.SpacingX, space.SpacingY, space.SpacingZ],
                });

                seconds += volumeSeconds;

                continue;
            }

            if (element.Solve is null)
            {
                elements.Add(new ElementEstimate
                {
                    Index = index,
                    Type = element.Kind.ToString(),
                    Nodes = [],
                    NodeCount = 0,
                    MemoryMiB = 0.0,
                    Seconds = 0.0,
                });

                continue;
            }

            // Building the grid is arithmetic on the declared box, so asking it
            // how big it will be costs nothing and beats estimating the estimate.
            var grid = GeometryBuilder.BuildGrid(element.Solve);
            var nodes = grid.NodeCount;
            var elementSeconds = Rate(index) * nodes / 1e6;

            // Three times the 48 bytes a node this used to assume, for the same reason as a
            // volume: the mask and four cut-link arms were not in it, nor the coarse levels,
            // which a plane V-cycle rebuilds from the geometry and holds all at once at the
            // bottom of the V. Measured at 143 to 150 bytes a node.
            var planePlan = plans[index]!;
            var elementMemory = planePlan.PeakBytes / Mebibyte;

            if (largest is null || planePlan.PeakBytes > largest.Value.Memory.PeakBytes)
            {
                largest = (index, planePlan);
            }

            elements.Add(new ElementEstimate
            {
                Index = index,
                Type = element.Kind.ToString(),
                Nodes = [grid.CountX, grid.CountY],
                NodeCount = nodes,
                MemoryMiB = elementMemory,
                Seconds = elementSeconds,
                RequestedCell = element.Solve.CellSize,
                Spacing = [grid.SpacingX, grid.SpacingY],
            });

            seconds += elementSeconds;
        }

        // A diffusive run is a time-stepped solve over a whole grid, and its step is
        // set by stability rather than declared - so unlike trajectory integration
        // its cost is knowable before the run, and unlike a field solve it is the
        // dominant term rather than a preamble.
        double? diffusiveMemory = null;
        var cycleAveraged = false;
        var densitySeconds = 0.0;
        var stepSpread = 0.0;

        // Whenever the run steps a density anywhere, not only when the model's own mode is
        // diffusive: a trajectory model whose sequence enters a diffusive phase holds the same
        // working set there, and was billed nothing for it - snapshots included.
        //
        // Over the diffusive phases alone where the run is walked phase by phase, and added to
        // the basis rather than put in its place: the solve and trajectory lines above are
        // still in the number.
        if (spans.DiffusiveSeconds > 0.0)
        {
            var diffusive = Diffusive(
                model,
                spans.DiffusiveSeconds,
                calibrate,
                snapshots);

            seconds += diffusive.Seconds;
            densitySeconds = diffusive.Seconds;
            diffusiveMemory = diffusive.MemoryMiB;
            cycleAveraged = diffusive.Averaged;
            stepSpread = diffusive.Spread;
            basis = basis.Length > 0 ? basis + " " + diffusive.Basis : diffusive.Basis;
        }

        if (spans.TrajectorySeconds > 0.0 && spans.DiffusiveSeconds > 0.0)
        {
            basis = basis + string.Create(
                Inv,
                $" The sequence spends {spans.TrajectorySeconds * 1e6:G4} us as trajectories and "
                + $"{spans.DiffusiveSeconds * 1e6:G4} us as a density, and each is costed over its "
                + $"own phases.");
        }

        // The density is stepped over the solved fields, which stay live for the whole run.
        var memory = Timeline(plans, diffusiveMemory);
        var declaredMemory = memory;

        // THE COMPANION IS SOLVED WHILE THE DECLARED FIELD IS STILL LIVE - the run still has
        // the ensemble and REG-2 to fly through it - so its build peak goes on top of
        // everything the declared elements retain, not beside them.
        var companion = MeshUncertainty.Attempted(model);

        if (companion)
        {
            memory = Math.Max(memory, CompanionPeakMiB(model, plans));
        }

        var firmness = Math.Max(stepSpread, Math.Max(planeRate.Spread, volumeRate.Spread));

        if (firmness > 0.0)
        {
            basis = basis + string.Create(
                Inv,
                $" Repeating the pilots on this machine spread {firmness:P0} of the cheapest, "
                + $"which is how firm this number is - on an idle machine, and a floor rather "
                + $"than a confidence interval.");
        }

        if (members > 1)
        {
            basis = basis + string.Create(
                Inv,
                $" The source declares a cloud of {members} ions, which fly independently "
                + $"through one solved field - so the solve is paid once and the flight "
                + $"{members} times.");
        }

        var mesh = MeshNote(elements);

        if (mesh.Length > 0)
        {
            basis = basis + " " + mesh;
        }

        var held = MemoryNote(largest, elements);

        if (held.Length > 0)
        {
            basis = basis + " " + held;
        }

        var fits = CapacityNote(memory, availableMemoryBytes ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

        if (fits.Length > 0)
        {
            basis = basis + " " + fits;
        }

        // THE COMPANION SOLVE A RUN MAKES TO PUT THE MESH IN ITS INTERVAL: every solved
        // element again at twice the cell size, and the nominal ion flown once through it.
        // Billed under the same conditions the run tests before it solves anything, at the
        // same rates as the declared solves, from the companion's own node counts - which
        // the grid's rounding makes a quarter in a plane and an eighth in a volume, less a
        // little, since a grid keeps one node more than half on each axis.
        var companionSeconds = 0.0;

        if (companion)
        {
            foreach (var (index, _, companionNodes) in MeshUncertainty.CompanionNodes(model))
            {
                companionSeconds += Rate(index) * companionNodes / 1e6;
            }

            var companionSolves = companionSeconds;

            // FLOWN AT THE LADDER'S FINEST RUNG, not at the declared tolerance the pilot used:
            // two decades tighter. Counted from the pilot flown there, or where that was too long to
            // fly again the step controller's exponent of a fifth.
            var companionFlight = trajectory.Seconds * trajectory.Finest;

            companionSeconds += companionFlight;
            seconds += companionSeconds;

            basis = basis + string.Create(
                Inv,
                $" A run also solves every meshed element again at {MeshUncertainty.CellRatio:G2}x the "
                + $"cell size ({companionSolves:G3} s) and flies the nominal ion through that once at "
                + $"the convergence ladder's finest tolerance ({companionFlight:G3} s, the pilot scaled "
                + $"by {trajectory.Finest:G3} for the tighter tolerance), to estimate the mesh's "
                + $"share of the flight time's interval; a study's figures of merit do not.");
        }

        var selfFieldSeconds = 0.0;

        if (model.ModelsSpaceCharge)
        {
            var (chargeSeconds, chargeBasis) = SelfField(model);

            selfFieldSeconds = chargeSeconds;
            seconds += chargeSeconds;
            basis = basis + " " + chargeBasis;

            if (model.ImageCharges)
            {
                var (imageSeconds, imageBasis) = ImageCharges(model, volumeRate.Dearest);

                selfFieldSeconds += imageSeconds;
                seconds += imageSeconds;
                basis = basis + " " + imageBasis;
            }
        }

        // PAID ONCE, BY WHATEVER SOLVES FIRST: the runtime runs a method unoptimized until it has been called enough, and a
        // small model's whole run is over before it is.
        var warmUp = planeRate.WarmUpSeconds + volumeRate.WarmUpSeconds;

        if (warmUp > 0.0)
        {
            seconds += warmUp;
            basis += string.Create(
                Inv,
                $" The first solves here took {warmUp:G3} s longer than the same solves later, while the program's code was compiled; that is paid once and it is in the total.");
        }

        return new EstimateOutcome
        {
            ModelPath = absolute,
            Elements = elements,
            Seconds = seconds,
            MemoryMiB = memory,
            DeclaredMemoryMiB = declaredMemory,

            // A trajectory cost that could not be measured is not a cost of nothing: the gate
            // refuses rather than pass a number that leaves out the flights.
            AboveThreshold = seconds > threshold || !trajectory.Measured,
            ThresholdSeconds = threshold,
            Basis = basis,
            TrajectorySeconds = trajectory.Seconds,
            FlightsBilled = billedFlights,
            LadderFlights = trajectory.Ladder,
            WarmUpSeconds = warmUp,
            SelfFieldSeconds = selfFieldSeconds,
            MeshCompanionSeconds = companionSeconds,
            TrajectoryMeasured = trajectory.Measured,
            PilotSpread = Math.Max(planeRate.Spread, volumeRate.Spread),
            CycleAveraged = cycleAveraged,
            DensitySeconds = densitySeconds,
        };
    }

    /// <summary>What each field element holds while it solves and after, or null where nothing is solved.</summary>
    /// <remarks>
    /// The solver's own statement (<see cref="SolveMemoryModel"/>), not a constant here. Arithmetic
    /// on the declaration: nothing is built, which is what lets a study ask it of the values at the
    /// ends of its range as cheaply as of the nominal.
    /// </remarks>
    private static List<SolveMemory?> Plans(CompiledModel model) =>
        [.. model.Fields.Select(element => element switch
        {
            { Solve3D: { } volume } => Fields.Solved.GeometryBuilder3D.Memory(Fields.Solved.Geometry3D.Of(volume)),
            { Solve: { } plane } => GeometryBuilder.Memory(plane),
            _ => (SolveMemory?)null,
        })];

    /// <summary>What a model's fields take while they are solved, in mebibytes.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The peak, in mebibytes.</returns>
    internal static double FieldMemoryMiB(CompiledModel model) => Timeline(Plans(model), null);

    /// <summary>A model's peak, in mebibytes, from what its elements hold and its density run.</summary>
    /// <param name="plans">Each element's statement, in document order, as <see cref="Plans"/> gives them.</param>
    /// <param name="diffusiveMiB">What a diffusive run holds over the solved fields, or null for none.</param>
    /// <returns>The peak, in mebibytes.</returns>
    /// <remarks>
    /// Elements are built in document order and each keeps its solved potentials while the next
    /// is solving, so the peak is the largest of what every earlier element retains plus what the
    /// next one holds - not the largest element's alone. A density is stepped through all of them,
    /// so it goes on top of everything they retain.
    /// </remarks>
    private static double Timeline(IReadOnlyList<SolveMemory?> plans, double? diffusiveMiB) =>
        Timeline(plans, diffusiveMiB, 0.0);

    /// <summary>
    /// What a run peaks at while it solves the mesh companion: everything the declared
    /// elements retain, with the companion's own elements built on top of it, in mebibytes.
    /// </summary>
    internal static double CompanionPeakMiB(CompiledModel model, IReadOnlyList<SolveMemory?> declared) =>
        Timeline(
            Plans(MeshUncertainty.Coarsened(model)),
            null,
            declared.Sum(plan => plan?.RetainedBytes ?? 0.0));

    /// <summary>
    /// How much more the companion flight costs than the pilot: the step controller's
    /// exponent is a fifth, and the ladder's finest rung is
    /// <c>10^(DefaultRefinements - 1)</c> tighter than the declared tolerance.
    /// </summary>
    internal static readonly double CompanionFlightFactor =
        Math.Pow(Math.Pow(10.0, Transport.Integration.FlightTimeStudy.DefaultRefinements - 1), 0.2);

    private static double Timeline(IReadOnlyList<SolveMemory?> plans, double? diffusiveMiB, double alreadyRetainedBytes)
    {
        var retained = alreadyRetainedBytes;
        var peak = 0.0;

        foreach (var plan in plans)
        {
            if (plan is null)
            {
                continue;
            }

            peak = Math.Max(peak, (retained + plan.PeakBytes) / Mebibyte);
            retained += plan.RetainedBytes;
        }

        return diffusiveMiB is { } density
            ? Math.Max(peak, (retained / Mebibyte) + density)
            : peak;
    }

    /// <summary>Below this many evaluations, sampling the range costs too much of the run.</summary>
    /// <remarks>
    /// From the arithmetic rather than by taste. A sample is one solve and one flight, and
    /// an evaluation is one solve and <c>members</c> flights, so three samples cost roughly
    /// one and a half evaluations. Against twenty that is about 7 percent of the run, and
    /// against the hundreds a real optimization declares it is under one.
    /// </remarks>
    private const int ExtremeSamplingThreshold = 20;

    /// <summary>The parameter values a study will actually visit the extremes of.</summary>
    /// <remarks>
    /// <para>
    /// A scan and a boundary search declare a range; an optimization declares a box. A
    /// tolerance sweep declares neither - its channels perturb <em>around</em> the nominal
    /// by a tolerance, so the nominal is already the right place to measure and there is
    /// nothing to sample.
    /// </para>
    /// <para>
    /// One variable at a time for an optimization rather than every corner, because corners
    /// are exponential in the variable count and the estimate must stay small against the
    /// study. Capped for the same reason.
    /// </para>
    /// </remarks>
    private static List<IReadOnlyDictionary<string, Core.Units.Quantity>> Extremes(
        StudyDocument study)
    {
        static IReadOnlyDictionary<string, Core.Units.Quantity> At(
            string parameter, double value, string unit) =>
            new Dictionary<string, Core.Units.Quantity>(StringComparer.Ordinal)
            {
                [parameter] = Core.Units.Quantity.From(value, unit),
            };

        if (study.Scan is { Parameter: { } scanned, Unit: { } scanUnit })
        {
            // A scan of two is at its costliest at a corner, and there are four.
            return study.Scan.Against is { Parameter: { } second, Unit: { } secondUnit } against
                ?
                [
                    .. from a in new[] { study.Scan.From, study.Scan.To }
                       from b in new[] { against.From, against.To }
                       select new Dictionary<string, Core.Units.Quantity>(At(second, b, secondUnit), StringComparer.Ordinal)
                       {
                           [scanned] = Core.Units.Quantity.From(a, scanUnit),
                       },
                ]
                : [At(scanned, study.Scan.From, scanUnit), At(scanned, study.Scan.To, scanUnit)];
        }

        if (study.Boundary is { Parameter: { } bounded, Unit: { } boundUnit })
        {
            return [At(bounded, study.Boundary.From, boundUnit), At(bounded, study.Boundary.To, boundUnit)];
        }

        if (study.Variables is { Count: > 0 } variables)
        {
            var samples = new List<IReadOnlyDictionary<string, Core.Units.Quantity>>();

            foreach (var variable in variables.Take(MaximumSampledVariables))
            {
                if (variable is { Parameter: { } name, Minimum: { } low, Maximum: { } high, Unit: { } unit })
                {
                    samples.Add(At(name, low, unit));
                    samples.Add(At(name, high, unit));
                }
            }

            return samples;
        }

        return [];
    }

    /// <summary>How many of an optimization's variables to sample the extremes of.</summary>
    private const int MaximumSampledVariables = 3;

    /// <summary>The nominal, expressed as a sample that overrides nothing.</summary>
    private static readonly Dictionary<string, Core.Units.Quantity> EmptyOverrides =
        new(StringComparer.Ordinal);

    /// <summary>The mean pilot flight over the nominal and the values a study will visit.</summary>
    /// <remarks>
    /// <b>The mean rather than the worst</b>, because a study visits its whole range and
    /// pays the average of it - reporting the worst would gate a job on a cost it never
    /// incurs. The spread is reported alongside, since a range that varies several-fold is
    /// something the reader should know about whatever the mean is.
    /// </remarks>
    private static (double Flight, string Spread, bool Measured) SampledFlight(
        Core.Model.ModelDocument document,
        string? directory,
        double nominal,
        List<IReadOnlyDictionary<string, Core.Units.Quantity>> samples,
        bool wholeInstrument = false)
    {
        // No early return on an empty list: the nominal is measured the same way whether or
        // not there are extremes to go with it, which is what keeps the flight term one
        // quantity at every study length.
        var flights = new List<double>();

        // THE WHOLE DECLARED FLIGHT, not the pilot fraction, and the nominal is resampled
        // the same way so every sample is the same measurement. A fraction of a flight has
        // to be extrapolated, and the only length available to extrapolate against is the
        // declared *maximum* - which is a ceiling rather than an expectation. The nominal
        // ion happened to arrive inside the fraction and the extremes did not, so they were
        // scaled by the whole ceiling and the estimate came out 3.4x over. A study samples
        // few points against many evaluations, so it can afford the real thing.
        foreach (var overrides in samples.Prepend(EmptyOverrides))
        {
            // A sample outside the parameter's declared bounds is refused by validation,
            // which is the model being right rather than the estimate being wrong - so it
            // is skipped and the others still inform the mean.
            var validation = ModelValidator.Validate(document, overrides, directory);

            if (validation.Model is { } compiled)
            {
                // AT THE REAL CELL SIZE, not the pilot's coarsening. Coarsening exists to
                // make the *solve* cheap when it is the only measurement being taken; here
                // a solve is paid per sample regardless, and a flight through a coarser
                // field takes a different number of steps - which is precisely the quantity
                // being measured. Sampling is already gated on the study being long enough
                // to absorb this.
                // A run walked phase by phase is flown phase by phase here too, each over its own
                // whole duration, as the model's own estimate is - not from zero over the whole
                // flight, which would fly whatever comes first and scale it to everything.
                var spans = Spans(compiled);
                var (seconds, _, measured, _) = spans.TrajectoryPhases.Count > 0 && !wholeInstrument
                    ? Pilots(compiled, spans, coarsening: 1.0, whole: true)
                    : PilotFlight(compiled, 1.0, compiled.MaximumFlightTimeSi);

                // Measured is measured, whatever it cost: a flight cheap enough to round to nothing
                // is a flight that costs nothing, not one nobody could fly.
                if (measured)
                {
                    flights.Add(seconds);
                }
            }
        }

        if (flights.Count == 0)
        {
            // Not even the nominal could be flown - fall back to what the model estimate
            // measured, which says in its own basis how it was arrived at, and say that this
            // measured nothing: the model's own figure may be unmeasured too.
            return (nominal, string.Empty, false);
        }

        var mean = flights.Average();

        if (flights.Count == 1)
        {
            // The nominal alone, measured the same way the sampled case measures it. There
            // is no range to report a spread across, and the caller says why.
            return (mean, string.Empty, true);
        }

        var ratio = flights.Max() / Math.Max(flights.Min(), double.Epsilon);

        return (
            mean,
            $" The flight was sampled at {flights.Count} points across the study's own range "
            + $"and averaged, because a study that varies the geometry varies its own cost: "
            + $"here the dearest point was {ratio:F1}x the cheapest.",
            true);
    }


    /// <summary>Costs a study: what its model costs, times what its driver declares.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="calibrate">Whether to measure this machine rather than quote a constant.</param>
    /// <param name="threshold">
    /// Seconds above which the estimate says the study should be confirmed.
    /// </param>
    /// <param name="availableMemoryBytes">
    /// What the process may use, for the comparison with the study's peak; this machine's when
    /// omitted. As on <see cref="Execute"/>, so the comparison can be checked anywhere.
    /// </param>
    /// <param name="projectRoot">
    /// The project the study runs in, whose extensions an <c>ext:</c> objective is found among -
    /// the root the study verbs are given, <c>--project</c> or the one around the study. Null
    /// for the one around the study.
    /// </param>
    /// <returns>The estimate, carrying the model's own breakdown and the study multiplier.</returns>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">The study or its model is invalid.</exception>
    /// <remarks>
    /// <para>
    /// <b>The multiplier needs no pilot.</b> Every driver declares its own extent - a scan
    /// its points, a sweep its draws, an optimizer and a bisection their evaluation
    /// ceilings - so this is arithmetic over numbers already written in the file, which is
    /// what makes it free where the per-evaluation cost is measured.
    /// </para>
    /// <para>
    /// <b>One solve, many trajectories.</b> An evaluation solves the field once and flies
    /// every ensemble member through it, so the two terms are multiplied separately: a
    /// study is <c>evaluations x (solve + members x flight)</c>, not <c>evaluations x</c>
    /// the model's total. Costing it the second way overstates a nine-member figure by
    /// most of eight solves per evaluation.
    /// </para>
    /// <para>
    /// <b>The time multiplies by the evaluation count and the memory by the evaluations in
    /// flight.</b> The memory was one evaluation's, unmultiplied, so a scan running sixteen
    /// points at once was billed for one of them - and the comment beside the parallel loop
    /// said 1.6 GiB each, which was 34 million nodes at the old 48 bytes a node and went stale
    /// with the constant it was computed from.
    /// </para>
    /// </remarks>
    public static EstimateOutcome ForStudy(
        string studyPath,
        bool calibrate = true,
        double threshold = ThresholdSeconds,
        long? availableMemoryBytes = null,
        string? projectRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studyPath);

        var (study, modelPath, absolute) = StudyCommand.Load(studyPath);
        var model = Execute(modelPath, calibrate, threshold, availableMemoryBytes);

        var (kind, evaluations, ceiling, how) = Extent(study);

        // Whichever ensemble the figure will actually fly. A declared cloud wins,
        // because that is what the figures fly when there is one - the study's own
        // ion count is the fallback the deterministic energy sweep uses.
        var document = StudyBinding.Of(study, Io.ModelJson.Parse(File.ReadAllText(modelPath)));
        var directory = Path.GetDirectoryName(modelPath);

        // EVERY DRIVER RE-COMPILES THE DOCUMENT PER EVALUATION, because that is how an
        // override reaches the geometry - the parameter surface is re-resolved and every
        // expression re-expanded. It is not free and it is not part of the solve, so a
        // study costed as solves and flights alone runs under: on the shipped mirror pair
        // that term was 1.44x of the whole estimate.
        //
        // Cheapest of three, because the property is a floor and the runtime charges
        // one-off costs to whichever window they fire in.
        // ONE REPEAT POLICY, and the compilation it produced is the one that is kept.
        // A hand-rolled loop here meant two policies - this one always ran three times with
        // no budget while `CheapestMilliseconds` repeats up to five within a second - and a
        // fifth Validate whose only purpose was to hand back a result the last timed
        // iteration already had. For a model with an imported gas or pressure field every
        // one of those resolves and reads that file from disk.
        ModelValidation validation = default!;

        var compile = CheapestMilliseconds(
            () => validation = ModelValidator.Validate(document, null, directory)) / 1000.0;

        // HOW MANY FLIGHTS AN EVALUATION COSTS IS THE FIGURE OF MERIT'S ANSWER, not the
        // study's ion count. This charged the ion count for every figure, which is right
        // for an ensemble and wrong for the rest: `flightTime` is one ion down a three-rung
        // convergence ladder, so a tolerance sweep of the shipped reflectron was costed at
        // 29 s against a measured 1.08 s. The gate then called it expensive and an agent
        // shrank its study to get past a number that was wrong - the gate degrading the
        // work it exists to protect.
        var members = FiguresOfMerit.FlightsPerEvaluation(
            study.FigureOfMerit,
            study.Ions,
            validation.Model is { Cloud.IsCloud: true } compiled ? compiled.Cloud.Ions : null);

        // WHETHER AN EVALUATION IS A PACKET OR AN ENSEMBLE OF INDEPENDENT IONS, and the
        // two cost completely differently.
        //
        // The ordinary case flies `members` independent ions through one solved field, so
        // the solve is paid once and the flight `members` times. But a diffusive run steps
        // a density and a space-charge run advances the whole packet in lockstep: in both,
        // what `Execute` already costed IS one whole evaluation, flights included. Adding
        // `members x flight` on top of those double-counts the very work they describe -
        // and for a diffusive model the flights do not exist at all, since that mode
        // produces no trajectories (TRN-2, RND-8).
        var wholeRun = validation.Model is { } run
            && (run.ModelsSpaceCharge || Spans(run).DiffusiveSeconds > 0.0);

        // SAMPLED WHERE THE STUDY WILL GO, not only at the nominal. A study that varies
        // the geometry varies its own cost, and on the shipped mirror pair a separation
        // scan ran 2.2x dearer at one end than at the other - so an estimate taken at the
        // declared values alone came out 0.57x of the real scan, which is the direction
        // that matters. Almost all of that variation is the flight (the solve's node count
        // moved 4 percent across the same range), so it is the flight that is resampled.
        //
        // THE THRESHOLD GATES THE EXTREMES, NOT THE MEASUREMENT. Both paths go through
        // SampledFlight, which always flies the nominal at the full window and the real cell
        // size, so the flight term means one thing at every study length. Gating the whole
        // measurement instead made it a coarsened extrapolation below the threshold and a
        // full-fidelity mean above it - so a 19-point and a 21-point scan over one model
        // were costed in different currencies and the per-evaluation figure jumped at a
        // boundary that has nothing to do with the model.
        //
        // What the threshold still buys is the extremes: two extra pilots are worth spending
        // against hundreds of evaluations and not against a handful. The nominal costs one
        // evaluation's worth of measurement, which a study of any length can absorb.
        // A RUN WALKED PHASE BY PHASE flies its trajectory phases as part of the one whole run,
        // so its flights are not `members` ions a figure of merit asks for - but they are still
        // flights, piloted phase by phase in the model's figure at its declared values, and the
        // study goes elsewhere. So they are re-flown the same way, phase by phase, across the
        // study's own range, and the model's share of them replaced by that mean.
        var sequencedFlights = wholeRun
            && validation.Model is { } sequenced
            && Spans(sequenced) is { TrajectoryPhases.Count: > 0 }
            && calibrate;

        // WHAT ONE EVALUATION FLIES. The model's own figure carries its cloud's flights (`flown`
        // of them, one packet under space charge, whose lockstep cost is already in that figure).
        // A figure read off the sequenced run - a transit, a mobility resolving power - IS that
        // run, so it flies the sequence's flights and a packet stays a packet. Any other figure
        // flies its own `members` through the instrument outside the sequence, as unsequenced; a
        // space-charge model's ensemble is a packet whatever asked for it, and is not
        // re-billed as independent flights.
        //
        // Asked first, and whatever else is true, so a study naming an extension the project does
        // not hold is refused with or without --no-calibrate.
        var readsTheRun = ReadsTheSequencedRun(study.FigureOfMerit, absolute, projectRoot);
        var runsTheSequence = sequencedFlights && readsTheRun;

        // SPACE CHARGE DOES NOT MAKE A FIGURE WALK THE SEQUENCE. A figure that flies the cloud flies
        // it as one packet through the whole instrument (FlyCloud advances it in lockstep) and
        // steps no density; one that flies single ions - flightTime's ladder - flies them without
        // the packet at all. It was billed the whole run, density included, because the model had
        // space charge.
        var packet = sequencedFlights && !runsTheSequence
            && validation.Model!.ModelsSpaceCharge && FiguresOfMerit.FliesTheCloud(study.FigureOfMerit);

        // NOT "the model's pilot measured something": where it failed its trajectory figure is
        // zero, and gating the re-flight on that left a study billing no flights at all.
        //
        // AND THE FLIGHT THE EVALUATION MAKES: a figure outside the sequence flies each ion through
        // the whole instrument, from launch to the flight's ceiling, so that is the flight
        // piloted - not the sequence's trajectory phases, which it never walks.
        var (flight, spread, sampled) = wholeRun && !sequencedFlights
            ? (0.0, string.Empty, model.TrajectoryMeasured)
            : SampledFlight(
                document,
                directory,
                model.TrajectorySeconds,
                evaluations >= ExtremeSamplingThreshold ? Extremes(study) : [],
                wholeInstrument: sequencedFlights && !runsTheSequence);

        var flown = validation.Model is { } compiledModel ? Flown(compiledModel, Spans(compiledModel)) : 1;
        var billed = runsTheSequence ? flown : packet ? 1 : members;

        // A FIGURE THAT DOES NOT WALK THE SEQUENCE DOES NOT STEP ITS DENSITY. It solves the field
        // and flies its own ions through the instrument, so that is all it is billed: the solves,
        // and its flights. It was billed the whole run's density stepping on top.
        var solves = model.Elements.Sum(element => element.Seconds);

        // What one run of the model costs WITHOUT the companion solve it makes for the mesh's
        // share of its interval: an evaluation is a figure of merit through the declared
        // mesh, and multiplying the companion by the evaluation count would bill solves no
        // study makes.
        //
        // Nor the ladder the run's flight time is read off, or what the process pays once to have its code compiled,
        // which the study is billed once.
        var runSeconds = model.Seconds - model.MeshCompanionSeconds - model.WarmUpSeconds
            - ((model.FlightsBilled - flown) * model.TrajectorySeconds);

        // Three flights of the ladder are not three of the first: each is at a tenth of the tolerance of the one before.
        var flights = !(wholeRun && (!sequencedFlights || runsTheSequence)) && FiguresOfMerit.IsReadOffTheLadder(study.FigureOfMerit)
            ? model.LadderFlights
            : billed;

        var perEvaluation = sequencedFlights && !runsTheSequence
            ? compile + solves + (packet ? flight + model.SelfFieldSeconds : flights * flight)
            : sequencedFlights || !wholeRun
            ? compile + runSeconds - (flown * model.TrajectorySeconds) + (flights * flight)
            : compile + runSeconds;

        // NOT THE COUNT. A scan and a sweep run their evaluations side by side, and one billed as
        // though they queued was quoted 14 minutes for half a minute's work.
        var elapsed = Elapsed(study, kind, evaluations);
        var seconds = (elapsed * perEvaluation) + model.WarmUpSeconds;

        // Where the flights were sampled across the range, those are what the study bills, so a
        // model whose own pilot failed is measured by them; where nothing could be flown at all,
        // the cost leaves the flights out and says so, and the gate refuses it.
        var trajectoryMeasured = sampled;

        var each = packet
            ? $"solves the field ({solves:F2} s) and advances its cloud as one packet through the whole "
            + "instrument, launch to ceiling, against its own field - it does not walk the sequence, "
            + "so the density the run steps is not billed"
            : sequencedFlights && !runsTheSequence
            ? $"solves the field ({solves:F2} s) and flies the {billed} trajector{(billed == 1 ? "y" : "ies")} "
            + "its figure of merit flies outside the sequence, each piloted through the whole "
            + "instrument from launch to the flight's ceiling where the study goes - it does not "
            + "walk the sequence, so the density the run steps is not billed"
            : sequencedFlights
            ? "is one whole run of the model, its trajectory phases piloted phase by phase over "
            + "their own durations where the study goes rather than at the declared values alone, "
            + (runsTheSequence
                ? $"for the {billed} trajector{(billed == 1 ? "y" : "ies")} the sequence flies"
                + (validation.Model!.ModelsSpaceCharge ? ", advanced as one packet" : string.Empty)
                : $"for the {billed} trajector{(billed == 1 ? "y" : "ies")} its figure of merit flies "
                + "outside the sequence")
            : wholeRun
            ? "is one whole run of the model - a density stepped, or a packet advanced in "
            + "lockstep - so its flights are already inside the figure above and are not "
            + "counted again"
            : $"solves once and flies {members} "
            + $"trajector{(members == 1 ? "y" : "ies")} through that one field";

        var basis = model.Basis
            + $" This is a study: {how} Each evaluation re-compiles the document "
            + $"({compile * 1000.0:F0} ms, measured) and {each}, so it costs "
            + $"{perEvaluation:F2} s, and {evaluations} of them{(kind is "scan" or "sweep" ? ", after the model as declared by itself," : string.Empty)} cost {Duration(seconds)}"
            + (elapsed < evaluations
                ? string.Create(Inv, $": some run at once, so all of it is billed as {elapsed:F1} one after another, by the least that running them together was measured to save.")
                : ".")
            + spread
            + (ceiling
                ? " That count is a ceiling the search may stop short of."
                : " Every one of those evaluations is computed.")
            + Unsampled(wholeRun, spread, evaluations, Extremes(study).Count)
            + (trajectoryMeasured
                ? string.Empty
                : " What the trajectories cost is NOT MEASURED - no pilot could be flown, at the "
                + "declared values or across the study's range - so this leaves them out, and the "
                + "gate refuses it rather than pass a study billed without its flights.")
            + (model.WarmUpSeconds > 0.0
                ? " Process start is not included, and compiling the solver's code is, once: fixed costs, "
                : " Process start and just-in-time compilation are not included - a fixed cost, ")
            + "which is negligible for a long study and is not for a short one.";

        // THE LARGEST OVER THE RANGE, NOT THE NOMINAL. A study that varies the mesh varies what
        // an evaluation holds - a cell-size scan to half the cell is four times the plane nodes -
        // and the flight above is already sampled where the study goes. Memory is arithmetic on
        // the declaration, so every end is costed whatever the study's length, and it is the
        // largest rather than the mean because it has to fit at every point, where the time is
        // paid on average.
        //
        // And from the declared mesh alone: an evaluation never builds the mesh companion a run
        // makes, so a peak the companion set is no evaluation's, and taking maxima over the range
        // could never remove it - multiplied by the evaluations in flight besides.
        var nominalMemory = model.DeclaredMemoryMiB ?? model.MemoryMiB;

        var (memoryPerEvaluation, dearest) = RangeMemory(
            document, directory, nominalMemory, model.CycleAveraged, Extremes(study));

        var (inFlight, concurrency) = InFlight(study, kind);
        var starts = kind == "sweep" && study.StartFromSolved
            ? StartsMiB(validation.Model!, study.OneAtATime ? study.Channels?.Count ?? 0 : 0, inFlight)
            : default;

        memoryPerEvaluation += starts.Each;

        var memory = (memoryPerEvaluation * inFlight) + starts.Held;

        basis += StudyMemoryNote(kind, inFlight, concurrency, memoryPerEvaluation, memoryPerEvaluation * inFlight);

        if (starts.Held > 0.0)
        {
            basis += $" It also holds {Size(starts.Held * Mebibyte)} of solved fields for the draws to start from. The time is "
                + "billed as though each solve started from nothing.";
        }

        if (dearest.Length > 0)
        {
            basis += string.Create(
                Inv,
                $" One evaluation's peak is taken at the dearest end of the study's range, where "
                + $"{dearest} is varied: {Size(memoryPerEvaluation * Mebibyte)} there against "
                + $"{Size(nominalMemory * Mebibyte)} at the declared values.");
        }

        var fits = CapacityNote(
            memory,
            availableMemoryBytes ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            "the study's peak");

        // The model's own comparison is already on the basis; this one is said only when the
        // study holds more than the model does.
        if (memory > model.MemoryMiB && fits.Length > 0)
        {
            basis = basis + " " + fits;
        }

        return model with
        {
            Seconds = seconds,
            MemoryMiB = memory,
            DeclaredMemoryMiB = memory,

            // No evaluation solves the companion, and the total above leaves it out; a
            // breakdown that still named its cost would not add up to the operation costed.
            MeshCompanionSeconds = 0.0,
            FlightsBilled = flights,
            AboveThreshold = seconds > threshold || !trajectoryMeasured,
            TrajectoryMeasured = trajectoryMeasured,
            Basis = basis,

            // The flight the arithmetic above actually used, not the nominal pilot it
            // started from. Leaving the nominal here made the record contradict itself:
            // a caller deriving the solve term as Seconds/Evaluations - Members x this
            // got a number that did not reconcile, silently, because both fields look
            // equally authoritative.
            TrajectorySeconds = wholeRun && !sequencedFlights ? 0.0 : flight,
            Study = new StudyEstimate
            {
                StudyPath = absolute,
                Kind = kind,
                Evaluations = evaluations,
                EvaluationsAreACeiling = ceiling,
                Members = sequencedFlights ? billed : members,
                FlightsBilled = wholeRun && !sequencedFlights ? members : flights,
                SecondsPerEvaluation = perEvaluation,
                ElapsedEvaluations = elapsed,
                InFlight = inFlight,
                MemoryMiBPerEvaluation = memoryPerEvaluation,
                MemoryMiBHeld = starts.Held,
                Basis = how,
            },
        };
    }

    /// <summary>How many places an optimization looks at, side by side: what its budget leaves after the start, which it evaluates alone.</summary>
    private static int Looked(StudyDocument study, int evaluations) => Math.Clamp(study.Look, 0, evaluations - 1);

    /// <summary>How long a study takes, counted in evaluations made one after another, asked of the drivers.</summary>
    /// <param name="study">The study.</param>
    /// <param name="kind">Which driver runs it.</param>
    /// <param name="evaluations">How many evaluations it makes.</param>
    /// <returns>The count. A search is one at a time but for the look over its range it may start with.</returns>
    private static double Elapsed(StudyDocument study, string kind, int evaluations)
    {
        var look = kind == "optimization" ? Looked(study, evaluations) : 0;

        return kind switch
        {
            "scan" => Sweeps.ParameterScan.Elapsed(evaluations, study.MaxParallelism),
            "sweep" => Sweeps.ToleranceStudy.Elapsed(study.Draws, study.Channels?.Count ?? 0, study.OneAtATime, study.MaxParallelism),
            _ => evaluations - look + Sweeps.Parallelism.Elapsed(look, study.MaxParallelism),
        };
    }

    /// <summary>How many of a study's evaluations hold memory at once, and why.</summary>
    /// <remarks>
    /// <para>
    /// <b>Asked of the drivers, not restated.</b> <see cref="Sweeps.ParameterScan.InFlight"/> and
    /// <see cref="Sweeps.ToleranceStudy.InFlight"/> sit beside the parallel loops they describe and
    /// read the same <see cref="Sweeps.Parallelism.Degree"/> those loops run at, so a change to how
    /// a driver runs reaches its estimate. The optimizers and the boundary search evaluate one point
    /// at a time.
    /// </para>
    /// <para>
    /// <b>Capped by the work, not only by the setting.</b> A five-point scan on a sixteen-core
    /// machine has five evaluations in flight, not sixteen; a sweep's two phases run one after
    /// the other, so it holds the wider of the two.
    /// </para>
    /// </remarks>
    private static (int Count, string Why) InFlight(StudyDocument study, string kind)
    {
        // A search is one at a time but for the look over its range that it may start with.
        if (kind is not ("scan" or "sweep") && !(kind == "optimization" && study.Look > 0))
        {
            return (1, string.Empty);
        }

        var setting = Sweeps.Parallelism.Degree(study.MaxParallelism);

        var source = study.MaxParallelism is { } declared
            ? string.Create(Inv, $"maxParallelism {declared}")
            : string.Create(Inv, $"one per processor on this machine, {setting}, since the study sets no maxParallelism");

        var count = kind == "scan"
            ? Sweeps.ParameterScan.InFlight(Pairs(study.Scan!), study.MaxParallelism)
            : kind == "optimization" ? Sweeps.Parallelism.InFlight(Looked(study, Math.Max(study.MaximumEvaluations, 1)), study.MaxParallelism)
            : Sweeps.ToleranceStudy.InFlight(
                study.Draws, study.Channels?.Count ?? 0, study.OneAtATime, study.MaxParallelism);

        return count < setting
            ? (count, string.Create(Inv, $"every one it has to run at once, {count}, which is fewer than {source}"))
            : (count, source);
    }

    /// <summary>The largest one evaluation holds over the nominal and the ends of a study's range.</summary>
    /// <param name="document">The model document the study varies.</param>
    /// <param name="directory">Where the document was read from, for any file it references.</param>
    /// <param name="nominalMiB">What the nominal holds, from the model's own estimate.</param>
    /// <param name="averaged">Whether the nominal's diffusive run steps through a cycle average.</param>
    /// <param name="extremes">The overrides at each end of the range, as <see cref="Extremes"/> gives them.</param>
    /// <returns>The largest peak, and which parameters reached it - empty when the nominal is largest.</returns>
    /// <remarks>
    /// <para>
    /// The same statements and the same timeline <see cref="Execute"/> bills, asked of each end:
    /// nothing is solved, so this costs a validation per end. An end the model's bounds refuse is
    /// skipped, as the flight sampling skips it - the study would refuse that point too.
    /// </para>
    /// <para>
    /// <b>The cycle average is the nominal's.</b> Whether a run caches a well per species depends on
    /// whether its assembled field oscillates, which takes building the field to know; a scanned
    /// scalar does not change which elements are driven, and the well is 56 bytes a node either way.
    /// </para>
    /// <para>
    /// <b>Each end alone, not their combinations</b>, as the flight is sampled: an optimization over
    /// two variables that both grow the mesh is largest at a corner this does not visit.
    /// </para>
    /// </remarks>
    private static (double MiB, string Dearest) RangeMemory(
        Core.Model.ModelDocument document,
        string? directory,
        double nominalMiB,
        bool averaged,
        List<IReadOnlyDictionary<string, Core.Units.Quantity>> extremes)
    {
        var largest = nominalMiB;
        var dearest = string.Empty;

        foreach (var overrides in extremes)
        {
            if (ModelValidator.Validate(document, overrides, directory).Model is not { } compiled)
            {
                continue;
            }

            double? density = Spans(compiled).DiffusiveSeconds > 0.0
                ? DiffusiveMemoryMiB(compiled, DiffusionRun.GridFor(compiled), averaged)
                : null;

            var peak = Timeline(Plans(compiled), density);

            if (peak > largest)
            {
                largest = peak;
                dearest = string.Join(" and ", overrides.Keys);
            }
        }

        return (largest, dearest);
    }

    /// <summary>What starting a sweep's solves from solved fields holds, over what the evaluations hold anyway.</summary>
    /// <param name="model">The model the sweep varies.</param>
    /// <param name="channels">How many channels' answers are learned; none without the attribution.</param>
    /// <param name="inFlight">How many evaluations run at once.</param>
    /// <returns>What is held once, and what each evaluation in flight holds besides, in mebibytes.</returns>
    /// <remarks>
    /// Every solved potential of one evaluation, for the nominal and for each channel, and one more for each
    /// channel being learned, whose two ends are held until the second is done. Each evaluation makes the
    /// potential it starts from, one array over the largest mesh.
    /// </remarks>
    internal static (double Held, double Each) StartsMiB(CompiledModel model, int channels, int inFlight)
    {
        var plans = Plans(model).OfType<SolveMemory>().ToList();

        if (plans.Count == 0)
        {
            return default;
        }

        var potentials = plans.Sum(plan => (double)plan.Nodes * plan.Channels) * sizeof(double) / Mebibyte;
        var sets = 1 + channels + Math.Min(channels, inFlight);

        return (sets * potentials, plans.Max(plan => plan.Nodes) * sizeof(double) / Mebibyte);
    }

    /// <summary>Says what a study's peak memory is and what multiplies it.</summary>
    /// <returns>A sentence for the basis line, beginning with a space.</returns>
    private static string StudyMemoryNote(
        string kind, int inFlight, string concurrency, double perEvaluationMiB, double totalMiB)
    {
        if (inFlight <= 1)
        {
            return kind is "scan" or "sweep"
                ? $" Memory: this {kind} runs one evaluation at a time ({concurrency}), so its peak is one evaluation's."
                : $" Memory: {(kind == "boundary" ? "a boundary search" : "an optimization")} evaluates one point at a time, so its peak is one evaluation's.";
        }

        return string.Create(
            Inv,
            $" Memory: this {kind} runs {inFlight} evaluations at once ({concurrency}), and each "
            + $"compiles and solves its own model; they start together, so their solves overlap, and "
            + $"the peak is {inFlight} x {Size(perEvaluationMiB * Mebibyte)} = {Size(totalMiB * Mebibyte)}. "
            + $"A lower maxParallelism in the study file lowers it and changes no result.");
    }

    /// <summary>The points of a scan, of one parameter or of every pair of two.</summary>
    private static int Pairs(ScanDocument scan) =>
        (int)Math.Clamp((long)Math.Max(scan.Points, 1) * Math.Max(scan.Against?.Points ?? 1, 1), 1L, int.MaxValue);

    /// <summary>How many evaluations a study's declared driver will make.</summary>
    /// <remarks>
    /// Read from the file rather than from the driver, deliberately: the point of an
    /// estimate is to be available <em>before</em> the work, and every one of these
    /// numbers is stated in the document.
    /// </remarks>
    private static (string Kind, int Evaluations, bool Ceiling, string How) Extent(
        StudyDocument study)
    {
        if (study.Scan is { } scan)
        {
            return ("scan", Pairs(scan), false,
                scan.Against is { } against
                    ? $"a scan of {scan.Points} by {against.Points} points over '{scan.Parameter}' and '{against.Parameter}'."
                    : $"a scan of {scan.Points} points over '{scan.Parameter}'.");
        }

        if (study.Boundary is { } boundary)
        {
            // A bisection's real cost is about log2 of the bracket over the resolution,
            // plus the confirmation walk - but what it will not exceed is its own
            // declared budget, and a ceiling is the honest thing for a plan to hold.
            return ("boundary", Math.Max(boundary.MaximumEvaluations, 1), true,
                $"a boundary search along '{boundary.Parameter}', budgeted at "
                + $"{boundary.MaximumEvaluations} evaluations - a bisection usually needs "
                + "about eleven plus its confirmation walk, so this is an upper bound.");
        }

        if (study.Variables is { Count: > 0 })
        {
            return ("optimization", Math.Max(study.MaximumEvaluations, 1), true,
                $"an optimization over {study.Variables.Count} variables by "
                + $"{study.Algorithm}, budgeted at {study.MaximumEvaluations} evaluations.");
        }

        var channels = study.Channels?.Count ?? 0;

        // Attribution is two more evaluations per channel, at that channel's extremes.
        var attribution = study.OneAtATime ? 2 * channels : 0;

        return ("sweep", Math.Max(study.Draws + attribution, 1), false,
            $"a tolerance sweep of {study.Draws} draws over {channels} "
            + $"channel{(channels == 1 ? string.Empty : "s")}"
            + (attribution > 0
                ? $", plus {attribution} more for one-at-a-time attribution."
                : "."));
    }

    /// <summary>Why the study's range was not sampled, when it was not.</summary>
    /// <remarks>
    /// Three different reasons, and the first version of this said the same wrong thing for
    /// two of them. A 504-evaluation tolerance sweep is not "too short to be worth sampling":
    /// its channels perturb <em>around</em> the nominal, so the nominal is already the right
    /// place to measure and there is nothing to sample. Saying otherwise invites somebody to
    /// lengthen a study that would gain nothing from it.
    /// </remarks>
    private static string Unsampled(bool wholeRun, string spread, int evaluations, int samples)
    {
        if (spread.Length > 0)
        {
            return string.Empty;
        }

        if (wholeRun)
        {
            return " The flight was not sampled across the range, because an evaluation here "
                + "is one whole run and has no separable flight term.";
        }

        if (samples == 0)
        {
            return " The flight was not sampled across a range, because this study declares "
                + "none - its draws perturb around the model's declared values, which is "
                + "where the flight was measured.";
        }

        return string.Create(
            Inv,
            $" Costed at the model's declared parameter values: a study that varies the "
            + $"geometry varies its own cost, and at {evaluations} evaluations this one is "
            + $"too short to spend {samples} extra pilots sampling the range.");
    }

    /// <summary>Seconds as something a person can plan against.</summary>
    /// <param name="seconds">The duration, in seconds.</param>
    /// <returns>The duration in whatever unit a reader can act on.</returns>
    /// <remarks>
    /// GRD-8's number is read to decide whether to start the work now or overnight, and
    /// "108,000 s" does not answer that question while "1 day 6 h" does. Public because the
    /// CLI prints the same quantity beside the basis sentence that contains it, and two
    /// spellings of one duration on one page is a reader's problem before it is a
    /// maintenance one.
    /// </remarks>
    public static string Duration(double seconds) => seconds switch
    {
        < 90.0 => $"{seconds:F0} s",
        < 5400.0 => $"{seconds / 60.0:F0} min",
        < 172800.0 => $"{seconds / 3600.0:F1} h",
        _ => $"{seconds / 86400.0:F1} days",
    };

    /// <summary>What a run of the model costs, in a sentence or two for somebody deciding whether to press Run.</summary>
    /// <param name="outcome">The estimate of a model.</param>
    /// <returns>How long, how much memory, which part takes the time, and how far the timings it is made from agreed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outcome"/> is null.</exception>
    public static string Say(EstimateOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var memory = $"{MemorySize(outcome.MemoryMiB)} of memory, or up to {MemorySize(outcome.ProcessMemoryMiB)} if this computer has it to spare";

        if (!outcome.TrajectoryMeasured)
        {
            return $"A run takes longer than {Duration(outcome.Seconds)}, and how much longer is not known: a trial flight did not "
                + $"get far enough to time. It needs {memory}.";
        }

        if (outcome.Seconds < 1.0)
        {
            return $"A run takes less than a second here, and {memory}.";
        }

        // The warming up is the solver's.
        var field = outcome.Elements.Sum(e => e.Seconds) + outcome.WarmUpSeconds;
        var ions = outcome.Seconds - field - outcome.DensitySeconds;

        var (most, what) = field >= Math.Max(ions, outcome.DensitySeconds) ? (field, "solving the field")
            : outcome.DensitySeconds > ions ? (outcome.DensitySeconds, "following the density of the ions")
            : (ions, "following the ions");

        return $"A run takes about {Duration(outcome.Seconds)} here, and {memory}. "
            + (most >= 0.5 * outcome.Seconds ? "Most" : "The largest part") + $" of that is {what}."
            + (outcome.PilotSpread >= 0.005
                ? string.Create(Inv, $" Timed more than once, the same work differed by {outcome.PilotSpread * 100.0:F0}%, and on a busy computer it differs by more.")
                : string.Empty);
    }

    /// <summary>Says when a grid is much finer than the document asked for, and what to ask instead.</summary>
    /// <remarks>
    /// <para>
    /// <b>The cost of a mesh is a step function of the cell size.</b> Each axis rounds its
    /// own interval count up to a power of two, so a request landing just over a power of
    /// two pays double on that axis - and the node count is the product of one such
    /// rounding an axis. A 635 x 48 x 350 mm analyzer at a requested 1 mm gets 1025 x 65 x 513
    /// nodes at 0.62 x 0.75 x 0.68 mm: <b>34.2 M where the request implies 10.7 M</b>.
    /// </para>
    /// <para>
    /// <b>That is not waste - it is a finer mesh than was asked for</b>, and the distinction
    /// matters because nothing here is wrong. What somebody planning a multi-day run needs
    /// is the other half: on that analyzer, asking for <b>1.5 mm instead of 1.0 costs 7.8x
    /// less</b>, because all three axes drop together. A rule of thumb cannot find that, so
    /// the candidate is evaluated with the same arithmetic the grid uses.
    /// </para>
    /// </remarks>
    private static string MeshNote(IReadOnlyList<ElementEstimate> elements)
    {
        // The largest solve in the model, since that is the one worth tuning.
        ElementEstimate? worst = null;

        foreach (var element in elements)
        {
            if (element.Spacing.Count > 0 && (worst is null || element.NodeCount > worst.NodeCount))
            {
                worst = element;
            }
        }

        if (worst is null || worst.RequestedCell <= 0.0 || worst.Spacing.Count != worst.Nodes.Count)
        {
            return string.Empty;
        }

        // A rounding of less than about a fifth is not worth a sentence.
        if (worst.Spacing.Min() > 0.8 * worst.RequestedCell)
        {
            return string.Empty;
        }

        // The extent each axis actually spans: its spacing times its interval count.
        var extents = new double[worst.Spacing.Count];

        for (var axis = 0; axis < extents.Length; axis++)
        {
            extents[axis] = worst.Spacing[axis] * (worst.Nodes[axis] - 1);
        }

        // Every request at which some axis drops a power of two, evaluated exactly rather
        // than reasoned about: the boundary is where extent / h is a power of two, and a
        // candidate sitting on it can land the wrong side by a rounding. A first version did
        // not ask, which made the suggestion a no-op - 1.24 mm was offered against a 1 mm
        // request and produced the identical mesh.
        //
        // The cheapest candidate wins rather than the nearest, and it is bounded: spacings
        // differ by at most 2:1 by construction, so the coarsest candidate is at most twice
        // the largest spacing and no axis can drop more than a couple of powers. The
        // resulting node count and ratio are both reported, so the trade is on the page
        // rather than implied.
        //
        // And each is the size as it will be printed, rounded up: the reader asks for the three
        // figures on the page, and rounding to the nearest put 1.501 mm on it as 1.5, which is
        // below the boundary and left that axis as it was under a promise of half.
        //
        // The next size up is asked about as well. Where the boundary is itself a round number,
        // which side of it that number falls is a rounding in the box's own extent: 139 mm less
        // 91 is a rounding more than 48, so 1.5 mm does not halve it and 1.51 does.
        var best = worst.NodeCount;
        var at = 0.0;

        foreach (var spacing in worst.Spacing)
        {
            foreach (var millimeters in PrintableFrom(2.0 * spacing))
            {
                // Converted as a document's own value is, so the size asked about is the size
                // a reader gets by typing it.
                var nodes = NodesAt(extents, Quantity.From(millimeters, "mm").SiValue);

                if (nodes < best)
                {
                    best = nodes;
                    at = millimeters;
                }
            }
        }

        var achieved = string.Join(
            " x ", worst.Spacing.Select(m => (m * 1e3).ToString("G3", Inv)));

        var roundings = extents.Length == 2 ? "two" : "three";

        var note = string.Create(
            Inv,
            $"The mesh is {achieved} mm against a requested {worst.RequestedCell * 1e3:G3} mm, "
            + $"because each axis rounds its interval count up to a power of two - finer than "
            + $"asked for on every axis, never coarser, with the node count the product of "
            + $"{roundings} such roundings.");

        if (at <= 0.0 || best >= worst.NodeCount)
        {
            return note;
        }

        return note + string.Create(
            Inv,
            $" Cost is therefore a step function of the cell size: asking for "
            + $"{at:G3} mm would give {best / 1e6:G3} M nodes against "
            + $"{worst.NodeCount / 1e6:G3} M, which is {(double)worst.NodeCount / best:F1}x less.");
    }

    /// <summary>Bytes in a mebibyte, the unit the estimate reports memory in.</summary>
    private const double Mebibyte = 1024.0 * 1024.0;

    /// <summary>A byte count, spelled the way the table beside it spells it.</summary>
    private static string Size(double bytes) => MemorySize(bytes / Mebibyte);

    /// <summary>A memory figure in mebibytes, as something a person sizes a machine against.</summary>
    /// <param name="mebibytes">The figure, in mebibytes - the unit the estimate reports it in.</param>
    /// <returns>Mebibytes to one decimal below a gibibyte, gibibytes to one decimal above.</returns>
    /// <remarks>
    /// Public for the reason <see cref="Duration"/> is: the CLI prints the same quantity beside
    /// the basis sentence that contains it, and two spellings of one number on one page is a
    /// reader's problem. "15630.5 MiB" answers "will this fit in 16 GB" less directly than
    /// "15.3 GiB" does.
    /// </remarks>
    public static string MemorySize(double mebibytes) => mebibytes switch
    {
        < 1024.0 => string.Create(Inv, $"{mebibytes:F1} MiB"),
        _ => string.Create(Inv, $"{mebibytes / 1024.0:F1} GiB"),
    };

    /// <summary>Says what the largest solve holds and why.</summary>
    /// <param name="largest">The element whose solve holds the most, and what it holds.</param>
    /// <param name="elements">The per-element estimates, for the element's kind.</param>
    /// <returns>A sentence for the basis line, or empty when nothing is solved.</returns>
    /// <remarks>
    /// <para>
    /// <b>The basis of the memory number, stated for the same reason the time's is.</b> This
    /// figure was 48 bytes a node with nothing on the page to say so, and it was a fifth of
    /// what a volume solve holds. A number somebody sizes a machine against has to say what it
    /// counted. Whether the peak fits this machine is <see cref="CapacityNote"/>'s.
    /// </para>
    /// </remarks>
    private static string MemoryNote(
        (int Index, SolveMemory Memory)? largest,
        IReadOnlyList<ElementEstimate> elements)
    {
        if (largest is not { } found || found.Memory.Nodes <= 0)
        {
            return string.Empty;
        }

        var plan = found.Memory;
        var volume = elements.FirstOrDefault(e => e.Index == found.Index)?.Nodes.Count == 3;
        var perNode = plan.PeakBytes / plan.Nodes;

        var hierarchy = !volume
            ? string.Empty
            : plan.Galerkin
                ? " on the Galerkin multigrid hierarchy"
                : " on the rediscretized multigrid hierarchy";

        var channels = plan.Channels > 1
            ? string.Create(
                Inv, $" with {plan.Channels} basis channels solved one at a time, each keeping its potential")
            : string.Empty;

        var parts = volume && plan.Galerkin
            ? ", and the stored operator while its first coarse level is formed"
            : ", and the coarse levels";

        var note = string.Create(
                Inv,
                $"Memory: field {found.Index} holds {Size(plan.PeakBytes)} at its peak, {perNode:F0} bytes a node")
            + hierarchy
            + channels
            + " - the conductor mask and its cut links, three fields"
            + parts
            + ", counted from what the solver allocates and measured against real builds. That is "
            + "the live set, which is what has to fit; a run's working set is higher on a machine "
            + "with memory to spare, because the collector frees large arrays lazily.";

        return note;
    }

    /// <summary>Says whether the model's peak fits what this process may use, when it is close.</summary>
    /// <param name="peakMiB">The model's peak, in mebibytes.</param>
    /// <param name="available">What the process may use, in bytes; nothing is said when unknown.</param>
    /// <param name="subject">Whose peak it is, as the sentence names it - a study's is several models'.</param>
    /// <returns>A sentence for the basis line, or empty when the peak is under half of it.</returns>
    /// <remarks>
    /// <para>
    /// <b>Only when it matters</b> - above half of what the process may use - so an ordinary
    /// estimate carries no statement about the hardware, and one that is about to run out of
    /// memory says so before the run rather than twenty minutes in.
    /// </para>
    /// <para>
    /// <b>Asked of the model's peak, whatever holds it.</b> This was the tail of the solved-field
    /// explanation, so a model with nothing solved - a diffusive run through an analytic field,
    /// which holds 248 bytes a density node and more for every species - never reached it, and
    /// a run that would not fit was priced without a word.
    /// </para>
    /// </remarks>
    private static string CapacityNote(double peakMiB, long available, string subject = "the model's peak")
    {
        var peak = peakMiB * Mebibyte;

        if (available <= 0 || peak <= 0.5 * available)
        {
            return string.Empty;
        }

        var share = peak / available;

        return string.Create(
                Inv, $"Memory: {subject} is {share:P0} of the {Size(available)} this process may use on this machine")
            + (share >= 1.0 ? ", so it will not fit here." : ", which leaves little room.");
    }

    /// <summary>How many nodes a requested cell size produces over a solve's extents.</summary>
    /// <remarks>
    /// The rule the grid is built by, called rather than restated. This file had a copy of it
    /// that allowed one interval an axis, where a plane grid takes no fewer than four and a
    /// volume no fewer than two, so an axis already at its minimum was counted as halving and
    /// the saving came out too large: 3.3x promised and 2.0x delivered on a 100 by 1 mm plane.
    /// </remarks>
    private static long NodesAt(double[] extents, double cell)
    {
        if (extents.Length == 3)
        {
            return Core.Numerics.VolumeMesh.Nodes(extents[0], extents[1], extents[2], cell);
        }

        var (x, y) = Core.Numerics.PlaneMesh.Counts(extents[0], extents[1], cell);

        return Core.Numerics.PlaneMesh.Product(x, y);
    }

    /// <summary>The first two sizes in three figures of millimeters at or above a cell size.</summary>
    /// <param name="cell">A cell size, in meters.</param>
    /// <returns>Two sizes in millimeters, each exactly what its printed text reads back as.</returns>
    /// <remarks>
    /// A size three figures already hold comes first: the comparison allows a billionth, since
    /// 1.5 mm worked out from a spacing is 1.5 to a rounding. That can leave it a rounding short
    /// of the size asked about, which is why the one after it is given too.
    /// </remarks>
    private static double[] PrintableFrom(double cell)
    {
        var millimeters = cell * 1e3;
        var exponent = (int)Math.Floor(Math.Log10(millimeters)) - 2;
        var digits = (long)Math.Ceiling(millimeters / Math.Pow(10.0, exponent) * (1.0 - 1e-9));

        // Rounded up past three figures: 999.6 is 1000, and the size after it 1010.
        if (digits >= 1000)
        {
            digits = 100;
            exponent++;
        }

        return [Read(digits), Read(digits + 1)];

        double Read(long figures) => double.Parse(string.Create(Inv, $"{figures}E{exponent}"), Inv);
    }

    /// <summary>Invariant formatting, because a basis line travels.</summary>
    private static System.Globalization.CultureInfo Inv =>
        System.Globalization.CultureInfo.InvariantCulture;


    /// <summary>What the mutual force will cost, by whichever method computes it.</summary>
    /// <remarks>
    /// <para>
    /// GRD-8 gates an operation above a cost threshold and needs a number to gate
    /// on without doing the work. Direct space charge is the first thing here whose
    /// cost is <em>quadratic</em> in a number a user types: raising a cloud from 150
    /// trajectories to 2,000 is a factor of 178, and 87 seconds becomes four hours.
    /// A linear intuition is exactly wrong, so the basis says so in words.
    /// </para>
    /// <para>
    /// <b>Particle-in-cell is linear in that same number and is not simply cheaper.</b>
    /// It pays for one Poisson solve per refresh whatever the cloud, so below the
    /// crossing the reference method is faster - and an estimate that reported the
    /// asymptotics would recommend the approximation exactly where it loses. Both are
    /// costed in the same currency, pair-equivalents a stage, so their ratio at a
    /// given cloud is something the basis can state rather than imply.
    /// </para>
    /// <para>
    /// The step count is the one thing here that is not knowable in advance - it is
    /// whatever the adaptive controller decides - so it is taken from the flight
    /// time and a step scale, and the estimate is an order of magnitude rather than
    /// the exact number the diffusive estimate can give.
    /// </para>
    /// </remarks>
    private static (double Seconds, string Basis) SelfField(CompiledModel model)
    {
        var trajectories = Math.Max(model.Cloud.Ions, 2);
        var pairs = 0.5 * trajectories * (trajectories - 1.0);
        var steps = EstimatedSteps;

        // Seven Dormand-Prince stages, each evaluating the mutual force.
        //
        // Measured on this codebase: 150 trajectories through the rectilinear trap
        // took 87 s over roughly eleven thousand steps, which is 8.7e8 pair
        // evaluations. Rounded to one figure, because it is a rate on one machine.
        double Cost(double workPerStage) => workPerStage * StagesPerStep * steps / PairsPerSecond;

        var nodes = model.SpaceChargeGrid?.Nodes ?? 32;

        // Two terms, because the node count is now something a document sets and the
        // one it scales is the one that dominates. The gather is linear in the cloud;
        // the solve is cubic in the node count and does not see the cloud at all.
        var gridWork =
            (PicGatherPerTrajectory * trajectories)
            + (PicSolveWork * Math.Pow(nodes / (double)PicCalibrationNodes, 3.0));

        if (!string.Equals(model.SpaceChargeMode, "pic", StringComparison.Ordinal))
        {
            var basis =
                $"Space charge is summed over every pair: {trajectories:N0} trajectories give {pairs:N0} "
                + $"pairs, {StagesPerStep} stages a step and about {steps:N0} steps, at {PairsPerSecond:G2} "
                + "pair evaluations a second. THE COST IS QUADRATIC IN THE TRAJECTORY COUNT, so doubling "
                + "the cloud quadruples this - the linear intuition is exactly wrong here. Lower "
                + "\"ions\" and raise \"population\" to keep the packet's charge while computing fewer "
                + "of them."
                + (trajectories > PicCrossingTrajectories
                    ? $" Above about {PicCrossingTrajectories:N0} trajectories the grid method is the "
                        + $"cheaper one - here by about {pairs / gridWork:N1}x - so \"spaceCharge\": "
                        + "\"pic\" is worth considering, bearing in mind that this one is the reference "
                        + "it was validated against."
                    : string.Empty);

            return (Cost(pairs), basis);
        }

        // Linear in the cloud and cubic in the node count, calibrated on two things
        // actually measured: the two methods cross near 850 macroparticles at 32 nodes,
        // and the work there splits about 43 to 57 between solving and gathering.
        // Anchoring on measurements rather than on a fitted rate keeps the number a
        // reader acts on exact.
        var picBasis =
            $"Space charge is deposited onto a grid and solved: {trajectories:N0} trajectories, "
            + $"{StagesPerStep} stages a step and about {steps:N0} steps. THE COST IS LINEAR IN THE "
            + "TRAJECTORY COUNT AND CUBIC IN THE NODE COUNT, so doubling the cloud doubles the "
            + "gather while the solve is paid for whatever the cloud - which is why it is not "
            + "simply cheaper than the sum: at the default "
            + $"{PicCalibrationNodes} nodes the two methods cross near "
            + $"{PicCrossingTrajectories:N0} trajectories"
            + (gridWork > pairs
                ? $", and here the pairwise sum is about {gridWork / pairs:N1}x faster. "
                    + $"\"spaceCharge\": \"direct\" is also the reference method."
                : $", and this cloud is above it by about {pairs / gridWork:N1}x.")
            + (nodes == PicCalibrationNodes
                ? string.Empty
                : $" THE SOLVE IS CUBIC IN THE NODE COUNT: {nodes} nodes rather than "
                    + $"{PicCalibrationNodes} is "
                    + $"{Math.Pow(nodes / (double)PicCalibrationNodes, 3.0):N1}x that part of the "
                    + "work, and a finer grid is not a better answer here - accuracy has an optimum "
                    + "near one cell per mean macroparticle spacing.");

        return (Cost(gridWork), picBasis);
    }

    /// <summary>What solving for a packet's image charges adds, and on what basis.</summary>
    /// <param name="model">A model that declares image charges.</param>
    /// <param name="secondsPerMillionNodes">The volume solve rate measured on this machine, or the fallback.</param>
    /// <returns>The seconds, and the sentence that says how they were arrived at.</returns>
    /// <remarks>
    /// One Laplace solve on the element's own mesh for each renewal of the image potential,
    /// billed at the rate the element's own solve is billed at. <b>The number of renewals is
    /// an estimate and is said to be</b>: the potential is renewed when the packet has moved a
    /// tenth of its clearance from the nearest conductor, so the count is the path over a tenth
    /// of the clearance, and neither is known before the flight. What is used is the straight
    /// line from the source to the detector and the clearance at the source, never less than a
    /// cell. A packet that is held - a trap - moves its centroid little and renews for its
    /// change of size instead, which this does not count; one that passes close to an electrode
    /// renews more often there than this says.
    /// </remarks>
    private static (double Seconds, string Basis) ImageCharges(CompiledModel model, double secondsPerMillionNodes)
    {
        var geometry = FiguresOfMerit.ImageGeometry(model);
        var nodes = Fields.Solved.GeometryBuilder3D.BuildGrid(geometry).NodeCount;

        var fraction = Transport.Interaction.ImageChargeField.DefaultMoveFraction;
        var clearance = Math.Max(
            Fields.Solved.ImageChargeSolver3D.Clearance(geometry, model.SourcePosition), geometry.CellSize);
        var path = (model.DetectorPoint - model.SourcePosition).Length;
        var renewals = Math.Max(1.0, Math.Ceiling(path / (fraction * clearance)));

        var each = secondsPerMillionNodes * nodes / 1e6;

        return (
            renewals * each,
            string.Create(
                Inv,
                $"IMAGE CHARGES: the potential of the charge the packet draws onto the electrodes is solved "
                + $"for on the volume element's own mesh ({nodes:N0} nodes, about {each:G3} s a solve at the "
                + $"rate above) and solved again each time the packet has moved {fraction:G2} of its clearance "
                + $"from the nearest conductor. AN ESTIMATE OF HOW OFTEN, NOT A COUNT: {renewals:N0} solve(s), "
                + $"from the {path * 1e3:G4} mm straight line between the source and the detector and the "
                + $"{clearance * 1e3:G3} mm clearance at the source. A packet that passes closer to an "
                + $"electrode than that is solved for more often there, and a held one for its change of "
                + $"size and not its travel; the run reports the number it made."));
    }

    /// <summary>Dormand-Prince stages that each evaluate the mutual force.</summary>
    private const int StagesPerStep = 7;

    /// <summary>Pair evaluations a second, measured on this codebase's own runs.</summary>
    private const double PairsPerSecond = 1e7;

    /// <summary>Where the grid method starts beating the pairwise sum.</summary>
    /// <remarks>
    /// Measured rather than derived: 0.16x at 250 macroparticles, 0.42x at 500, 1.21x
    /// at 1,000, 3.21x at 2,000. It is the number worth stating because it is the one
    /// a reader acts on - quoting the asymptotics alone would recommend the
    /// approximation exactly where it loses.
    /// </remarks>
    private const double PicCrossingTrajectories = 850.0;

    /// <summary>The node count the crossing was measured at.</summary>
    private const int PicCalibrationNodes = 32;

    /// <summary>
    /// How the grid method's work splits between gathering and solving, at the
    /// calibration node count.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Measured by running the same packet at 16, 32, 64 and 128 nodes and at 200 and
    /// 800 macroparticles - eight points, two knobs. A two-term fit of
    /// <c>solves x c_solve x nodes^3 + calls x c_gather x N</c> lands within 12% at
    /// every point except the smallest grid, where a per-solve overhead the model does
    /// not carry becomes visible. At 32 nodes and the crossing cloud that split is
    /// about 43% solve to 57% gather.
    /// </para>
    /// <para>
    /// It matters because the two scale with different things: 200 macroparticles took
    /// <b>0.99 s at 16 nodes and 124 s at 128</b>, a factor of 126 for a knob a
    /// document can now set. An estimate blind to it would gate on a number missing
    /// its dominant term.
    /// </para>
    /// </remarks>
    private const double PicSolveFraction = 0.43;

    /// <summary>
    /// The solve's work at <see cref="PicCalibrationNodes"/>, in pair-equivalents.
    /// </summary>
    private const double PicSolveWork =
        PicSolveFraction * 0.5 * PicCrossingTrajectories * (PicCrossingTrajectories - 1.0);

    /// <summary>
    /// The gather's work per trajectory, in the pairwise sum's own currency.
    /// </summary>
    /// <remarks>
    /// Both constants are pinned by one measured fact and one measured ratio: at
    /// <see cref="PicCrossingTrajectories"/> and <see cref="PicCalibrationNodes"/> the
    /// two methods cost the same, and <see cref="PicSolveFraction"/> says how that
    /// total divides. Costing both in pair-equivalents is what lets the estimate
    /// compare them at all, and ties the model to something measured rather than to a
    /// rate that was fitted.
    /// </remarks>
    private const double PicGatherPerTrajectory =
        (1.0 - PicSolveFraction) * 0.5 * (PicCrossingTrajectories - 1.0);

    /// <summary>
    /// Steps a packet flight takes, as an order of magnitude.
    /// </summary>
    /// <remarks>
    /// The one quantity here that is not knowable before the run: it is whatever the
    /// adaptive controller decides. Ten thousand is what the shipped templates take.
    /// </remarks>
    private const double EstimatedSteps = 1e4;

    /// <summary>How many independent flights the trajectories the run flies are: a cloud's ions, or one.</summary>
    /// <remarks>
    /// One function for the model's estimate and a study's, so the trajectory share a study
    /// takes out of the model's figure is the share the model put in.
    /// </remarks>
    private static int Flown(CompiledModel model, TransportSpans spans) =>
        model.Cloud.IsCloud && !model.ModelsSpaceCharge && spans.TrajectorySeconds > 0.0
            ? Math.Max(1, model.Cloud.Ions)
            : 1;

    /// <summary>How many flights at the declared tolerance a run's trajectories cost.</summary>
    /// <param name="model">The model.</param>
    /// <param name="spans">Its time by transport mode.</param>
    /// <param name="ladder">What the convergence ladder costs, in those flights.</param>
    /// <returns>The ladder its flight time comes from, and one for each ion of a cloud; a sequenced run flies no ladder.</returns>
    private static double RunFlights(CompiledModel model, TransportSpans spans, double ladder)
    {
        var flown = Flown(model, spans);

        return model.NeedsSequencedTransport || spans.TrajectorySeconds <= 0.0 ? flown : flown > 1 ? flown + ladder : ladder;
    }

    /// <summary>The most trajectory phases of a sequence piloted one by one.</summary>
    /// <remarks>
    /// Each pilot is a short flight, a fraction of a second at most, so a handful keeps the estimate
    /// cheap; past it the longest are piloted and the rest are charged at the dearest rate any
    /// pilot measured, the direction that cannot under-bill what was piloted.
    /// </remarks>
    private const int MostPilotedPhases = 8;

    /// <summary>The instants a run's drift limit is read at: each diffusive phase's start and its last instant.</summary>
    /// <param name="phases">The timeline, or none for a run that is not sequenced.</param>
    /// <returns>The instants, or zero alone where nothing is sequenced or no diffusive phase has a length.</returns>
    /// <remarks>
    /// A phase starts where the one before it ended, as the run takes it: recomputed as its end
    /// less its duration it can land an ulp inside the phase before and read that one's field. And a
    /// phase with no length has no instants: the last before an end that is also its start would
    /// be in the phase before. With a length, the last instant before the end is never before
    /// the start, so it needs no clamp.
    /// </remarks>
    internal static List<double> DiffusiveInstants(IReadOnlyList<CompiledPhase> phases) =>
        phases.Count == 0
            ? [0.0]
            : Enumerable.Range(0, phases.Count)
                .Where(i => phases[i].Mode == "diffusion"
                    && phases[i].EndsAtSeconds > CompiledPhase.StartOf(phases, i))
                .SelectMany(i => new[]
                {
                    CompiledPhase.StartOf(phases, i),
                    Math.BitDecrement(phases[i].EndsAtSeconds),
                })
                .DefaultIfEmpty(0.0)
                .ToList();

    /// <summary>
    /// The least fraction of its phase a pilot's rate is taken over, so one that ended at once is
    /// not read as its setup cost per nanosecond of flight.
    /// </summary>
    private const double LeastCoveredFraction = 0.1;

    /// <summary>
    /// What a run's trajectories cost: one pilot over its whole flight, or for a sequence one pilot
    /// through each trajectory phase over that phase's own duration, summed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Each phase by its own field.</b> A sequence's trajectory legs fly different instruments -
    /// a hold with nothing pushing, then an extraction - and one pilot through the first, scaled
    /// to all of them, billed the extraction at the hold's rate. Each is flown through its own
    /// field, shifted to its start as the run's leg is, and costed over its own duration.
    /// </para>
    /// <para>
    /// <b>Each flown from the source.</b> The run's leg starts wherever the packet is when the
    /// phase begins, which no estimate knows without running the phases before it; the pilot
    /// starts at the source, as declared. That is said in the basis rather than presented as the
    /// packet's own flight.
    /// </para>
    /// </remarks>
    /// <param name="model">The model.</param>
    /// <param name="spans">Its time by transport mode.</param>
    /// <param name="coarsening">How much coarser the pilots' field is solved than declared.</param>
    /// <param name="whole">Fly each phase for its whole duration rather than a fraction of it.</param>
    /// <returns>
    /// What the trajectories cost, how that was arrived at, and whether any of it was measured:
    /// where nothing could be flown the cost is unknown, which the caller must not read as nothing.
    /// </returns>
    private static Pilot Pilots(
        CompiledModel model, TransportSpans spans, double coarsening = PilotCoarsening, bool whole = false)
    {
        (CompiledModel Model, Fields.IElectrostaticField Field) built;

        // Solved once, whatever the phase count: a stage changes what electrodes hold and never
        // where they are, so every phase flies the same geometry, shifted to its own start.
        try
        {
            built = Coarsened(model, coarsening);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new(0.0, $"not measured: the pilots' field could not be solved ({exception.GetType().Name})", false, 0.0);
        }

        if (spans.TrajectoryPhases.Count == 0)
        {
            return PilotFlight(
                model,
                coarsening,
                windowSeconds: whole ? spans.TrajectorySeconds : null,
                spanSeconds: spans.TrajectorySeconds,
                built: built);
        }

        return PhasePilots(
            spans.TrajectoryPhases,
            phase =>
            {
                // The leg the run flies, end less start, which is the declared duration only to
                // the rounding of the sum.
                var startsAt = CompiledPhase.StartOf(model.Phases, phase);
                var leg = Leg(phase, startsAt);

                return PilotFlight(
                    model,
                    coarsening,
                    windowSeconds: whole ? leg : null,
                    spanSeconds: leg,
                    phase: phase,
                    built: built,
                    startsAt: startsAt);
            });
    }

    /// <summary>
    /// The trajectory phases' cost from a pilot through each of the longest of them, the rest and
    /// any whose pilot failed charged at the dearest rate measured.
    /// </summary>
    /// <param name="phases">The trajectory phases, in timeline order.</param>
    /// <param name="fly">Pilots one phase: its cost, how, and whether it was measured.</param>
    /// <returns>The cost, how it was arrived at, and whether any of it was measured.</returns>
    /// <remarks>
    /// <b>Never nothing for what could not be flown.</b> A failed pilot used to bill its phase
    /// nothing and leave the dearest rate where it was, so a sequence whose every pilot failed
    /// was billed nothing for its trajectories. Where none measured anything the cost is reported
    /// as unknown, for the gate to refuse rather than pass.
    /// </remarks>
    internal static Pilot PhasePilots(IReadOnlyList<CompiledPhase> phases, Func<CompiledPhase, Pilot> fly)
    {
        // By index, not by value: two phases declared alike are two phases and both are flown.
        var indices = Enumerable.Range(0, phases.Count).ToList();
        var piloted = indices
            .OrderByDescending(i => phases[i].DurationSeconds)
            .Take(MostPilotedPhases)
            .ToHashSet();

        var seconds = 0.0;
        var dearest = 0.0;
        var anyMeasured = false;
        var unmeasured = 0.0;
        var lines = new List<string>();

        foreach (var i in indices.Where(piloted.Contains))
        {
            var phase = phases[i];
            var (phaseSeconds, how, measured, flew) = fly(phase);

            if (measured && flew > 0.0)
            {
                seconds += phaseSeconds;
                anyMeasured = true;

                // Per simulated second the pilot actually covered: one whose ion arrived early
                // flew less than its phase, and dividing by the phase understated the rate. But
                // not per less than a tenth of the phase: a pilot that struck at once timed its
                // own setup over almost no flight, and that ratio, extrapolated to the phases
                // charged at it, billed nanoseconds of flight as milliseconds of setup each.
                dearest = Math.Max(
                    dearest,
                    phaseSeconds / Math.Max(flew, phase.DurationSeconds * LeastCoveredFraction));
                lines.Add(string.Create(Inv, $"phase '{phase.Name}', {phaseSeconds:G3} s: {how}"));
            }
            else
            {
                unmeasured += phase.DurationSeconds;
                lines.Add(string.Create(Inv, $"phase '{phase.Name}': {how}"));
            }
        }

        var unpiloted = indices.Where(i => !piloted.Contains(i)).Sum(i => phases[i].DurationSeconds);

        if (!anyMeasured)
        {
            return new(
                0.0,
                "NOT MEASURED: no trajectory phase's pilot could be flown, so what the trajectories "
                + "cost is unknown, not zero - " + string.Join("; ", lines),
                false,
                0.0);
        }

        if (unpiloted + unmeasured > 0.0)
        {
            seconds += dearest * (unpiloted + unmeasured);
            lines.Add(string.Create(
                Inv,
                $"{(unpiloted + unmeasured) * 1e6:G4} us of trajectory phases not piloted or not "
                + $"measured, at the dearest rate piloted"));
        }

        return new(
            seconds,
            $"each trajectory phase piloted through its own field over its own duration, each "
            + $"flown from the source rather than from where the packet is when the phase begins - "
            + string.Join("; ", lines),
            true,

            // A sum of phases is the cost of the trajectory time as a whole; what each phase's
            // pilot covered is used above, phase by phase, and nothing reads a total of it.
            0.0);
    }

    /// <summary>How long a run flies trajectories and how long it steps a density.</summary>
    /// <param name="TrajectorySeconds">Simulated time spent as trajectories.</param>
    /// <param name="DiffusiveSeconds">Simulated time spent as a density.</param>
    /// <param name="TrajectoryPhases">
    /// For a run walked phase by phase, the phases flown as trajectories, each piloted through its
    /// own field over its own duration; empty for a run flown whole, which is piloted from the
    /// start of its flight.
    /// </param>
    private readonly record struct TransportSpans(
        double TrajectorySeconds, double DiffusiveSeconds, IReadOnlyList<CompiledPhase> TrajectoryPhases);

    /// <summary>
    /// The one decomposition of a run's time by transport mode, which every part of an estimate
    /// reads: the trajectory pilot, the density stepping, whether a study's evaluation is one
    /// whole run, and the basis text.
    /// </summary>
    /// <remarks>
    /// A run that is not walked phase by phase flies its whole declared flight in its own mode,
    /// a sequence of trajectory phases included - the integrator asks the field for the instant
    /// it is at. A run that is (<see cref="CompiledModel.NeedsSequencedTransport"/>) spends each
    /// phase in that phase's mode for that phase's duration and stops at the end of the last,
    /// so each mode is costed over its own phases and nothing over the other's: a trajectory
    /// pilot scaled over the whole flight beside density steps over the diffusive phases paid
    /// those phases twice, and a diffusive model whose sequence leaves the density was billed
    /// density steps through its trajectory phases.
    /// </remarks>
    private static TransportSpans Spans(CompiledModel model)
    {
        if (!model.NeedsSequencedTransport)
        {
            return model.TransportMode == "diffusion"
                ? new(0.0, model.MaximumFlightTimeSi, [])
                : new(model.MaximumFlightTimeSi, 0.0, []);
        }

        var diffusive = model.Phases.Where(p => p.Mode == "diffusion").Sum(p => p.DurationSeconds);
        var trajectory = model.Phases.Where(p => p.Mode != "diffusion").Sum(p => p.DurationSeconds);

        return new(trajectory, diffusive, [.. model.Phases.Where(p => p.Mode != "diffusion")]);
    }

    /// <summary>
    /// What a diffusive run will cost, from the mesh and the mobility alone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The step is bounded from above by the diffusion limit, which needs no field:
    /// D comes from the mobility and the temperature, and the mesh is declared. The
    /// drift limit needs the field, which is the thing not solved yet, so the real
    /// step can only be smaller and the real cost only larger - which is stated
    /// rather than left for someone to discover by waiting.
    /// </para>
    /// <para>
    /// The direction of the pressure dependence is the part worth reading. D goes as
    /// one over pressure, so a <em>thinner</em> gas diffuses faster, needs a smaller
    /// step, and costs more. That is the opposite of the event-driven mode, where a
    /// thinner gas means fewer collisions, and the opposite of most people's
    /// intuition about which regime is expensive.
    /// </para>
    /// </remarks>
    /// <param name="model">The model.</param>
    /// <param name="spanSeconds">How long the density is stepped for (<see cref="Spans"/>).</param>
    /// <param name="calibrate">Whether to time the run's own steps on this machine (<see cref="TimeSteps"/>).</param>
    /// <param name="snapshots">How many instants the density is recorded at.</param>
    private static (double Seconds, double MemoryMiB, string Basis, bool Averaged, double Spread) Diffusive(
        CompiledModel model, double spanSeconds, bool calibrate, int snapshots = 0)
    {
        var grid = DiffusionRun.GridFor(model);

        // Resolved, because an imported pressure field changes the mobility and so
        // the stability limit, which is the whole number this function reports. An
        // estimate taken in a gas the model does not declare is an estimate of a
        // different run - and GRD-8 exists to be relied on before the work is done.
        var gas = DeclaredFlight.GasFor(model);
        var species = Transport.IonSpecies.FromModel(model);

        var declaredMobility = model.Mobility is { Derived: false } given
            ? new Transport.Diffusion.Mobility(
                given.ZeroFieldSi, given.Alpha, given.ValidToTownsend)
            : Transport.Diffusion.Mobility.FromCrossSection(gas, species);

        // At the thinnest gas ON THIS GRID, when the density varies. Mobility goes
        // as the reciprocal of density, so both stability limits - the Courant one on
        // the drift and the diffusive one - are set where there is least to collide
        // with, and the run finds that worst case from its own per-node arrays.
        //
        // Over the tracked grid rather than over the whole imported field, and the
        // difference is not academic: a field solved on a larger box may be thinner
        // somewhere no ion is tracked through, and taking its minimum over-predicted
        // a shipped case by 50% - 2,252 steps against 1,502 - because the field ran to
        // 0.5 mbar while the grid only reached 0.75. GRD-8's claim is that estimate
        // and run agree exactly, so the two have to be asking about the same region.
        //
        // At the declared density this is ZeroFieldSi exactly - the ratio is 1.0 and
        // a zero field makes the expansion term one - so an ungraded model is
        // bit-identical to what it was and skips the sweep entirely.
        var thinnestOnGrid = gas.NumberDensitySi;

        if (gas.IsGraded)
        {
            thinnestOnGrid = double.PositiveInfinity;

            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    thinnestOnGrid = Math.Min(
                        thinnestOnGrid,
                        gas.NumberDensityAt(new Core.Geometry.Vec3(grid.X(i), grid.Y(j), 0.0)));
                }
            }
        }

        var mobility = declaredMobility.At(0.0, thinnestOnGrid, gas.NumberDensitySi);

        var diffusion = Transport.Diffusion.Mobility.DiffusionSi(
            gas.TemperatureK, species.ChargeSi, mobility);

        // THE DRIFT LIMIT IS INCLUDED, AND THE FIELD IS SOLVED TO GET IT.
        //
        // This used to be evaluated only where every element was analytic, on the argument
        // that "solving the field to estimate the cost of the run defeats the purpose of
        // estimating". That is sound in general and wrong for this mode, by four orders: on
        // the shipped TIMS front end it reported **8 s against an actual 197,000**, because
        // the drift limit is not a refinement here - it IS the cost. The ramped phase steps
        // at about 56 ns where the diffusion limit alone allows 1.26e-4 s, a factor of 2,236.
        //
        // The trade only looks bad against the estimate's own runtime. Against what is being
        // estimated it is free, and the reason is structural rather than empirical: **a
        // diffusive run cannot be cheaper than its own solve**, since it must solve the same
        // field and then step through it thousands of times. So solving here costs at most
        // the run's unavoidable floor - 1.81 s of 197,000 on that model - and the estimate
        // reports what it spent so the reader can see the price.
        var solveWatch = System.Diagnostics.Stopwatch.StartNew();
        var (built, _) = Fields.FieldAssembly.BuildReported(model);
        solveWatch.Stop();

        var sign = Math.Sign(species.ChargeSi);
        var fastestDrift = 0.0;

        // THE EFFECTIVE FIELD, which is what the run drifts a density through. A driven
        // geometry reached through the time-free interface answers at an arbitrary instant -
        // the peak of the RF rather than its cycle average - and this sampled it that way,
        // which is the ninth appearance of that defect here and the first in the cost gate.
        // `Effective` is the same wrapper `DiffusionRun` installs, so the two now sample one
        // field; where there is no drive it returns the field unchanged.
        //
        // At every phase boundary as well as at zero. The potential is linear in the channel
        // weights and a ramp is linear in time, so a phase's extremes are at its ends and the
        // fastest drift anywhere in the sequence is at one of them. Sampling only t = 0 would
        // have been right for a sequence that ramps DOWN and an under-estimate for one that
        // ramps up, which is the unsafe direction for a gate.
        //
        // The DIFFUSIVE phases' own instants, from the same decomposition as everything else
        // (Spans): their starts and the last instant inside each - at a boundary the field is the
        // next phase's. An extraction flown as trajectories pushes with a field a held density
        // never feels, and reading the drift limit there shrank the hold's step by orders of
        // magnitude and billed it accordingly.
        var instants = DiffusiveInstants(model.Phases);

        // Whether the run will step through a cycle average, which is also whether it builds
        // the ponderomotive well cache - seven arrays over the density grid.
        var averaged = false;

        foreach (var atSeconds in instants)
        {
            // The instrument as it is at that instant, by the run's own shift. The bare field
            // answers its time-free questions at zero, so without the shift every instant read
            // the first phase's field - and only a driven field, through the cycle average,
            // ever saw the instant at all.
            // Unbounded and safe: asked only time-free questions and its cycle average, never a switch.
            var field = SequencedRun.Instant(built, atSeconds);
            averaged |= DiffusionRun.Effective(ref field, species, declaredMobility, gas, atSeconds) is not null;

            // Every node where the gas is graded, every other one where it is not. The run
            // samples all of them; a stride is harmless on a field that is smooth between
            // nodes, and the mobility is what varies fastest where the gas does.
            var stride = gas.IsGraded ? 1 : 2;

            for (var j = 0; j < grid.CountY; j += stride)
            {
                for (var i = 0; i < grid.CountX; i += stride)
                {
                    var point = new Core.Geometry.Vec3(grid.X(i), grid.Y(j), 0.0);
                    var electric = field.ElectricFieldAt(in point);

                    var local = gas.IsGraded
                        ? declaredMobility.At(
                            0.0, gas.NumberDensityAt(in point), gas.NumberDensitySi)
                        : mobility;

                    fastestDrift = Math.Max(
                        fastestDrift,
                        Transport.Diffusion.DriftDiffusion.CrossingRate(
                            grid, sign * local * electric.X, sign * local * electric.Y));
                }
            }
        }

        // The same weight the run will use, from the same function, so the estimate
        // and the run cannot disagree about what a step is. On the axis of a
        // cylindrical solve it is four, and an estimate that assumed a plane would
        // report a quarter of the steps.
        var cylindrical = model.Fields.Any(
            f => f.Solve?.Symmetry == Core.Model.SolveSymmetry.Cylindrical);

        var weight = new Transport.Diffusion.DensityField(grid, cylindrical).LargestRadialWeight();

        var (stable, limit) = Transport.Diffusion.DriftDiffusion.StepFor(
            grid, diffusion, fastestDrift, weight);

        // The implicit scheme steps past the stability limit and pays Gauss-Seidel
        // sweeps for it, so both halves have to enter the estimate or it is an
        // estimate of a run nobody asked for. Ignoring the gain would over-state the
        // cost by that factor - the safe direction, but GRD-8 gates on this number and
        // a gate that refuses a run costing a minute is as wrong as one that waves
        // through an hour.
        var implicitly = model.DensityStep.IsImplicit;

        var step = implicitly ? stable * model.DensityStep.Gain : stable;

        var steps = Math.Max(1.0, Math.Ceiling(spanSeconds / step));

        // A sweep costs about what an explicit step costs - it is the same pass over the same
        // coefficients - so this is the multiplier on the work and not a small correction.
        var sweeps = implicitly ? SweepsPerStep : 1.0;

        var speciesCount = Math.Max(1, model.Species.Count);
        var timed = calibrate ? TimeSteps(model, grid, built, gas, species, declaredMobility, spanSeconds) : null;

        // Each species steps a density of its own.
        var seconds = speciesCount * steps
            * (timed?.SecondsPerStep ?? sweeps * grid.NodeCount / (MegaCellsPerSecond * 1e6));

        // Measured, not the two density fields this used to count. A step holds the seed, the
        // density and the next one, six stored coefficients a node and the face operator -
        // four faces of four doubles and two flags, which is Amendment 49's workspace - and
        // the run holds more than those name.
        // Once per declared species: each steps its own density through its own coefficients,
        // face operator and well, and nothing of the working set is shared between them.
        var memory = DiffusiveMemoryMiB(model, grid, averaged, snapshots);
        var selfField = SelfFieldBytes(model);

        return (
            seconds,
            memory,
            $"diffusive run: {grid.CountX} by {grid.CountY} nodes"
            + (speciesCount > 1
                ? $", {speciesCount} species each holding its own density and coefficients over all of them"
                : string.Empty)
            + (model.ModelsMeanField
                ? string.Create(Inv, $", with one mean-field self-field over the grid at {selfField:F0} bytes a node")
                : string.Empty)
            + (snapshots > 0
                ? string.Create(Inv, $", and {snapshots} recorded instant(s), each {(SnapshotCopies(model) > 1 ? $"up to {SnapshotCopies(model)} copies of a density (one a species until its phase ends, and their sum kept to the end)" : "a copy of the density kept to the end")}")
                : string.Empty)
            + $", a stability-limited step of "
            + $"{stable:G3} s set by {limit}, "
            + (implicitly
                ? $"stepped implicitly at {model.DensityStep.Gain:N0}x that - {step:G3} s - so "
                    + $"about {steps:N0} steps"
                    + (timed is null ? $" at an assumed {sweeps:F1} Gauss-Seidel sweeps each" : string.Empty)
                    + " over "
                : $"so about {steps:N0} steps over ")
            + $"{spanSeconds * 1e6:G4} us"
            + (model.NeedsSequencedTransport ? " of diffusive phases" : string.Empty)
            + (timed is { } pilot
                ? string.Create(
                    Inv,
                    $", at {pilot.Timed * 1e6:G3} us a step, measured on this machine by taking the first {pilot.Steps:N0}, and billed at {pilot.SecondsPerStep * 1e6:G3} because later ones cost more as the packet spreads. ")
                : $", at {MegaCellsPerSecond:G2} million cell updates per second, the documented rate: "
                    + (calibrate ? "the whole run is over too soon to time its steps. " : "no steps were timed. "))
            + $"Both stability limits are included. The field was solved to get the drift one, "
            + $"which cost {solveWatch.Elapsed.TotalSeconds:F2} s of this estimate - a diffusive "
            + "run cannot be cheaper than its own solve, so that is bounded by the run's floor, "
            + "and omitting it used to make this number four orders low on a ramped model. "
            + $"Sampled at {instants.Count} instant(s) - zero, or each diffusive phase's start and end - through "
            + "the cycle-averaged field the run drifts through, not the instantaneous one."
            + (implicitly
                ? " How many Gauss-Seidel sweeps a step takes is the one quantity here that is not "
                    + "knowable in advance - it depends on how far past the DIFFUSION limit the step "
                    + "lands, not on the gain itself, and rises as the packet spreads - so "
                    + "this is an order of magnitude where the explicit estimate counts the steps exactly."
                : string.Empty)
            + " Note that the diffusion coefficient goes as one over pressure: a thinner gas is "
            + "MORE expensive here, not less",
            averaged,
            timed?.Spread ?? 0.0);
    }

    /// <summary>What a diffusive run holds over its density grid, in mebibytes.</summary>
    /// <param name="model">The compiled model.</param>
    /// <param name="grid">The density grid, as <see cref="DiffusionRun.GridFor"/> gives it.</param>
    /// <param name="averaged">Whether the run steps through a cycle average, which caches a well per species.</param>
    /// <returns>The run's own working set, on top of whatever its solved fields hold.</returns>
    /// <remarks>
    /// Once per declared species, each stepping its own density through its own coefficients, face
    /// operator and well - nothing of that is shared - and once for the conductors' map and the
    /// self-field, which are what the species do share.
    /// </remarks>
    /// <param name="snapshots">How many instants the density is recorded at.</param>
    private static double DiffusiveMemoryMiB(CompiledModel model, Grid2D grid, bool averaged, int snapshots = 0)
    {
        var speciesCount = Math.Max(1, model.Species.Count);

        // By the test the run applies: the map is kept only where an electrode claims a node of
        // the density grid, and a grid clear of every conductor lets it go.
        var absorbers = DiffusionRun.AnyElectrodeClaims(model, grid)
            ? AbsorberMapBytesPerNode
            : 0.0;

        return grid.NodeCount
            * ((speciesCount * (DiffusiveBytesPerNode
                    + (averaged ? WellCacheBytesPerNode : 0.0)
                    + (model.DensityStep.IsImplicit ? PreparedStepBytesPerNode : 0.0)))
                + absorbers + SelfFieldBytes(model) + (snapshots * SnapshotBytesPerNode * SnapshotCopies(model))
                + (model.Cloud.RateIonsPerSecond > 0.0 || model.Species.Any(member => member.RateIonsPerSecond > 0.0)
                    ? BeamShapeBytesPerNode
                    : 0.0))
            / Mebibyte;
    }

    /// <summary>What mean-field space charge holds per density node, or nothing without it.</summary>
    /// <remarks>
    /// The self-field is a single solve for the species' summed charge, so it is charged once,
    /// and a mixture adds the array that sum is formed in.
    /// </remarks>
    private static double SelfFieldBytes(CompiledModel model) =>
        model.ModelsMeanField
            ? SelfFieldBytesPerNode + (model.Species.Count > 1 ? MixtureChargeBytesPerNode : 0.0)
            : 0.0;
}
