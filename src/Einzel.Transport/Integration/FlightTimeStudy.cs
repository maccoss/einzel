using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields;

namespace Einzel.Transport.Integration;

/// <summary>
/// A flight time reported with the convergence evidence behind it.
/// </summary>
/// <param name="FlightTime">The GRD-1 envelope: value, interval, evidence, warnings.</param>
/// <param name="Runs">The individual integrations, finest last, for diagnostics.</param>
public sealed record FlightTimeStudyResult(Measured FlightTime, IReadOnlyList<TrajectoryResult> Runs);

/// <summary>
/// Integrates the same trajectory at successively tighter tolerances and reports
/// the flight time with a convergence bound.
/// </summary>
/// <remarks>
/// <para>
/// This is where a raw integration becomes a reportable result. A single run
/// yields a number and no way to know whether it is converged; spec section 19
/// requires "every physics test at two mesh densities and two tolerances,
/// asserting observed convergence order against nominal", and GRD-4 requires
/// validity to be checked rather than assumed. Refining the tolerance and
/// watching the answer stop moving is the cheapest form of both.
/// </para>
/// <para>
/// On what the interval means. For an adaptive integrator with local error
/// control, the global error is expected to fall roughly in proportion to the
/// tolerance, so the nominal order with respect to tolerance refinement is one.
/// The reported half-width is the residual between the two finest runs, which is
/// conservative: Richardson would divide it by the refinement ratio less one.
/// The confidence level is quoted as 1.0 because this is a deterministic
/// convergence bound rather than a statistical interval — an important
/// distinction when the same envelope also carries Class S results, where the
/// interval really is a 95 percent confidence interval over an ensemble.
/// </para>
/// </remarks>
public static class FlightTimeStudy
{
    /// <summary>
    /// Tolerance levels the ladder runs, and so the flights one evaluation of a
    /// single-ion figure costs. Three is the minimum that yields an observed order.
    /// </summary>
    /// <remarks>
    /// Public because the cost estimate has to charge the right number: it charged the
    /// study's ion count for every figure, which for this ladder was seven flights billed
    /// for every three flown.
    /// </remarks>
    public const int DefaultRefinements = 3;

    /// <summary>Nominal convergence order with respect to tolerance refinement.</summary>
    public const double NominalOrder = 1.0;

    /// <summary>ACC-4: energy drift in a static field is budgeted at 1 ppm.</summary>
    /// <remarks>
    /// Public because a flight flown outside the ladder - the mesh estimate's companion -
    /// has to be held to the same budget, and a second copy of the number is how two
    /// budgets come to differ.
    /// </remarks>
    public const double EnergyDriftBudget = 1e-6;

    /// <summary>Runs the study.</summary>
    /// <param name="initialState">Starting position and velocity, in SI.</param>
    /// <param name="species">The ion's mass and charge.</param>
    /// <param name="field">The field to integrate through.</param>
    /// <param name="settings">The coarsest settings; tolerances tighten from here.</param>
    /// <param name="stopWhenNegative">The stopping surface.</param>
    /// <param name="refinements">
    /// How many tolerance levels to run. Three is the minimum that yields an
    /// observed order as well as a residual.
    /// </param>
    /// <param name="refinementRatio">Factor by which tolerances tighten each level.</param>
    /// <returns>The flight time and the runs behind it.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Fewer than two refinements, or a ratio not greater than one.
    /// </exception>
    /// <param name="collisions">
    /// Makes a fresh collision sampler for each refinement level, or null for a
    /// flight in vacuum.
    /// </param>
    /// <param name="left">Whether an ion whose time ran out had left the instrument, where somebody can say.</param>
    /// <remarks>
    /// <para>
    /// In a gas the interval this study produces is <em>not</em> the uncertainty on
    /// the answer. It measures how far the integrator is from its own limit, and a
    /// collisional flight time also carries a stochastic spread that refining the
    /// tolerance does nothing to. Worse, the two are not independent: a slightly
    /// different state at a scheduling instant maps the same uniform draw to a
    /// slightly different collision time, and that difference compounds.
    /// </para>
    /// <para>
    /// So a collisional single-ion flight time is qualified where it is reported,
    /// and the number with an honest interval is the ensemble one.
    /// </para>
    /// </remarks>
    public static FlightTimeStudyResult Run(
        PhaseState initialState,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction stopWhenNegative,
        int refinements = DefaultRefinements,
        double refinementRatio = 10.0,
        Func<Collisions.CollisionSampler>? collisions = null,
        Func<TrajectoryResult, bool>? left = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(stopWhenNegative);
        ArgumentOutOfRangeException.ThrowIfLessThan(refinements, 2);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(refinementRatio, 1.0);

        var runs = new List<TrajectoryResult>(refinements);
        var warnings = new List<ValidityWarning>();

        // Accumulated across every refinement rather than read off the last one.
        // Each level gets a fresh sampler, so keeping only the final one would drop
        // an exceeded bound that happened at a coarser tolerance - which is the same
        // failure this reporting exists to fix, one level in. A flag that is true on
        // any level describes the study.
        var boundExceeded = false;
        var sampledOutsideFlow = false;
        var sampledOutsideDensity = false;

        for (var level = 0; level < refinements; level++)
        {
            // The VELOCITY floor is held; the relative tolerance and the position floor
            // refine. The asymmetry is measured rather than assumed: tightening the
            // velocity floor alone reproduces the failure below, and tightening the
            // position floor alone does not.
            //
            // A floor states what is negligible, and for velocity that does not change
            // because a more accurate answer was asked for. Scaled, the deepest rung
            // reached 1e-11 m/s - ten picometers per second, against thermal speeds of
            // hundreds of meters - which is not an accuracy requirement but round-off.
            // And it is load-bearing: this floor is what stops ErrorNorm being a
            // position-error controller, which section 11's findings turn on.
            //
            // What scaling it cost: an ion at rest when a field switches on could not be
            // integrated at all. The normalized velocity error is then unsatisfiable at
            // any step size, so the step halves 63 times and reports StepSizeUnderflow -
            // a numerical failure standing in for ordinary physics, the same sentence
            // the collision path already carries. A pulsed-extraction trap is the
            // archetype, and it could not be run.
            //
            // The reflectron's flight time is bit-identical either way; its interval
            // narrows seventeenfold, from a saturated floor to a measured residual.
            var refined = Refined(settings, level, refinementRatio);

            // A fresh sampler per refinement, from the same seed, so each level
            // draws the same sequence of uniforms and the comparison is of the
            // integrator rather than of the dice.
            var sampler = collisions?.Invoke();

            runs.Add(TrajectoryIntegrator.Integrate(
                initialState, species, field, refined, stopWhenNegative, collisions: sampler));

            // Read here, where the sampler that produced them is still in scope, so
            // there is no later place for them to be lost.
            boundExceeded |= sampler is { BoundExceeded: true };
            sampledOutsideFlow |= sampler is { SampledOutsideFlow: true };
            sampledOutsideDensity |= sampler is { SampledOutsideDensity: true };
        }

        warnings.AddRange(CollisionWarnings(boundExceeded, sampledOutsideDensity, sampledOutsideFlow));

        foreach (var run in runs)
        {
            if (EndedElsewhere(run.Outcome, run.StruckSurface, left?.Invoke(run) == true) is { } elsewhere)
            {
                warnings.Add(elsewhere);

                break;
            }
        }

        var finest = runs[^1];
        var (residual, atResolution) = ConvergenceResidual(runs);

        if (atResolution)
        {
            warnings.Add(new ValidityWarning(
                "convergence.at-resolution",
                $"the two finest refinements agreed to within one unit in the last place, so this "
                + $"interval is a floor set by double precision rather than a measured convergence. "
                + $"The value is at least as good as {residual:G3} s says; how much better is not "
                + "knowable from a comparison of two numbers this close",
                WarningSeverity.Provenance));
        }

        var observedOrder = ObservedOrder(runs, refinementRatio);

        // An order fitted to differences at round-off is fitting noise. The guard
        // used to key on a residual of exactly zero, so an unperturbed model was
        // quiet and any perturbation of it tripped the warning on every draw - which
        // two independent readers reported as spurious before any test did.
        if (!atResolution && double.IsFinite(observedOrder) && observedOrder < NominalOrder * 0.5)
        {
            // WHAT THE FLOOR IS DEPENDS ON WHETHER THE FIELD HAS A GRID, and the field
            // knows. This prescribed "a finer grid rather than a tighter tolerance" to
            // every reader, including one flying an analytic half-space, where there is no
            // grid to refine and the advice cannot be taken. An agent in the acceptance run
            // had it fire on 578 of 1505 evaluations of exactly that model and had to spend
            // a deliberate second pass establishing that the answer it was about to quote
            // was sound. A warning that cannot be acted on is one that teaches people to
            // skim, which is the last thing an unsuppressible class should do.
            warnings.Add(new ValidityWarning(
                "CONVERGENCE_ORDER_BELOW_NOMINAL",
                $"observed order {observedOrder:G3} against nominal {NominalOrder:G3} on tolerance "
                + "refinement: the flight time stopped improving as fast as the tolerance tightened, "
                + $"which is what a floor other than the integrator looks like. {ConvergenceFloorAdvice(field)}",
                WarningSeverity.Qualified));
        }

        var energyDrift = runs.Max(r => r.MaximumRelativeEnergyDrift);

        if (energyDrift > EnergyDriftBudget)
        {
            warnings.Add(new ValidityWarning(
                "ENERGY_DRIFT_EXCEEDS_BUDGET",
                $"relative energy drift {energyDrift:G3} exceeds the ACC-4 budget of {EnergyDriftBudget:G3}",
                WarningSeverity.ValidityViolation));
        }

        var value = Quantity.Si(finest.FlightTimeSeconds, Dimension.TimeDimension);
        var halfWidth = Quantity.Si(residual, Dimension.TimeDimension);

        var measured = new Measured(
            value,
            UncertaintyInterval.Symmetric(value, halfWidth, confidenceLevel: 1.0),
            new Evidence.Convergence(
                Measure: "integrator tolerance",
                ObservedOrder: observedOrder,
                NominalOrder: NominalOrder,
                ResidualSi: residual),
            warnings);

        return new FlightTimeStudyResult(measured, runs);
    }

    /// <summary>What a flight time says where the ion did not reach the stopping surface.</summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="struck">The electrode it ended on, where that is known.</param>
    /// <param name="left">Whether it had left the instrument when its time ran out.</param>
    /// <returns>The warning, or null where the ion arrived.</returns>
    /// <remarks>
    /// The severity says which of two different things happened, because they
    /// were previously the same one. An ion that struck an electrode or was
    /// still held when the declared flight time elapsed is a RESULT - the
    /// integration did what the document asked, and the transmission, the
    /// itemized losses and `confined` say what became of it. An integration
    /// that underflowed its step floor or exhausted its step budget did not
    /// finish, and its numbers stop part way for a numerical reason.
    /// </remarks>
    public static ValidityWarning? EndedElsewhere(TrajectoryOutcome outcome, string? struck = null, bool left = false)
    {
        if (outcome == TrajectoryOutcome.StopConditionMet)
        {
            return null;
        }

        var completed = outcome.Completed();

        return new ValidityWarning(
            "TRAJECTORY_INCOMPLETE",
            left
                ? "the ion left the instrument: it was outside everything the model describes when its time ran out, on a line that comes "
                  + "neither back into it nor to a detector, so this is the time the flight was given and not one the ion took"
                : completed
                ? $"an integration ended as {outcome}{(struck is null ? string.Empty : $" on '{struck}'")} rather than reaching the "
                  + "stopping surface. The run is complete and this is its result: "
                  + "see the transmission, the itemized losses and, for a trap, the "
                  + "confined fraction"
                : $"an integration ended as {outcome}, which is the integrator "
                  + "giving up rather than the ion arriving anywhere: the trajectory "
                  + "stops part way and there is no bound on how far off it is",
            completed
                ? WarningSeverity.Qualified
                : WarningSeverity.ValidityViolation);
    }

    /// <summary>The settings a rung of the ladder flies at.</summary>
    /// <param name="settings">The coarsest settings.</param>
    /// <param name="level">The rung, zero for the coarsest.</param>
    /// <param name="refinementRatio">Factor by which tolerances tighten each level.</param>
    /// <returns>The settings with the relative tolerance and the position floor tightened.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is null.</exception>
    /// <remarks>
    /// Public so that a second flight meant to be compared with the finest rung - the same
    /// ion through a coarser solve, which is how the mesh's share of an interval is
    /// estimated - is flown at that rung's settings rather than at a restatement of them.
    /// The velocity floor is held; see the remarks in <see cref="Run"/>.
    /// </remarks>
    public static IntegrationSettings Refined(
        IntegrationSettings settings, int level, double refinementRatio = 10.0)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var scale = Math.Pow(refinementRatio, -level);

        return settings with
        {
            RelativeTolerance = settings.RelativeTolerance * scale,
            AbsolutePositionTolerance = settings.AbsolutePositionTolerance * scale,
        };
    }

    /// <summary>
    /// What the floor a refinement ladder has reached is likely to be, given the field it
    /// was flown through.
    /// </summary>
    /// <param name="field">The field the ladder was flown through.</param>
    /// <returns>A sentence naming the likely floor and what to do about it.</returns>
    /// <remarks>
    /// <para>
    /// <c>CONVERGENCE_ORDER_BELOW_NOMINAL</c> prescribed "a finer grid rather than a tighter
    /// tolerance" to every reader, including one flying an analytic half-space, where there
    /// is no grid to refine and the advice cannot be taken. An agent in the acceptance run
    /// had it fire on 578 of 1505 evaluations of exactly that model and had to spend a
    /// deliberate second pass establishing that the answer it was about to quote was sound.
    /// GRD-3 makes this class unsuppressible, and a warning that cannot be acted on teaches
    /// people to skim the one class that must never be skimmed.
    /// </para>
    /// <para>
    /// Separate from the warning so it can be tested for what it is. The floor a ladder
    /// reaches is a fit to noise, so which side of the order threshold a given model lands
    /// on is not a stable quantity to build a test on - but which advice a field earns is
    /// exactly determined, and that is the part this branch is responsible for.
    /// </para>
    /// </remarks>
    public static string ConvergenceFloorAdvice(IElectrostaticField field)
    {
        ArgumentNullException.ThrowIfNull(field);

        return double.IsFinite(field.ResolutionLength) && field.ResolutionLength > 0.0
            ? "in a solved field this is usually the interpolation error, and the fix is a "
                + "finer grid rather than a tighter tolerance"
            : "this field is analytic, so there is no grid to refine: the floor is the "
                + "arithmetic itself, or a discontinuity the ladder is straddling. Compare the "
                + "residual against the value before treating it as an error";
    }


    /// <summary>
    /// The convergence residual a ladder of runs supports, and whether it collapsed.
    /// </summary>
    /// <param name="runs">The runs, coarsest first, at least two.</param>
    /// <returns>
    /// The half-width to report, and whether it is a floor set by double precision
    /// rather than a measured convergence.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="runs"/> is null.</exception>
    /// <exception cref="ArgumentException">There are fewer than two runs.</exception>
    /// <remarks>
    /// <para>
    /// The residual is the difference between the two finest runs. When they agree to
    /// within one unit in the last place the pair says nothing about how far either is
    /// from the truth, so it falls back to the whole ladder, and to one ulp if even that
    /// collapses.
    /// </para>
    /// <para>
    /// <b>A zero here is what GRD-1 exists to prevent.</b> It is not "no uncertainty" -
    /// it is an uncertainty smaller than the comparison can see - and it printed as
    /// "+/- 0", which a reader takes for an exact number and a paper cannot defend. An
    /// agent asked to quote a defensible result refused one and measured its own ladder
    /// instead, which is the right instinct and should not have been necessary.
    /// </para>
    /// <para>
    /// Named and public because it is the rule rather than a step: buried inside the
    /// study it could only be exercised by finding a model whose rungs happen to agree
    /// to the bit, and the model that used to do that only did so because the ladder was
    /// over-tightening a floor it no longer touches.
    /// </para>
    /// </remarks>
    public static (double ResidualSi, bool AtResolution) ConvergenceResidual(
        IReadOnlyList<TrajectoryResult> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        if (runs.Count < 2)
        {
            throw new ArgumentException(
                $"a convergence residual needs at least two runs and was given {runs.Count}",
                nameof(runs));
        }

        var finest = runs[^1];
        var residual = Math.Abs(runs[^2].FlightTimeSeconds - finest.FlightTimeSeconds);

        // One unit in the last place of the answer: the smallest difference this
        // arithmetic can express, and therefore the smallest uncertainty it can
        // honestly claim.
        var resolution = Math.Abs(finest.FlightTimeSeconds) is var magnitude and > 0.0
            ? Math.BitIncrement(magnitude) - magnitude
            : double.Epsilon;

        return residual <= resolution
            ? (Math.Max(
                Math.Abs(runs[0].FlightTimeSeconds - finest.FlightTimeSeconds), resolution), true)
            : (residual, false);
    }

    /// <summary>Reports collision-rate bounds and extrapolation for any transport caller (GRD-2).</summary>
    /// <param name="boundExceeded">Whether a sampled rate exceeded its scheduling bound.</param>
    /// <param name="sampledOutsideDensity">Whether a collision used extrapolated pressure.</param>
    /// <param name="sampledOutsideFlow">Whether a collision used extrapolated flow.</param>
    /// <returns>Non-suppressible warnings, in deterministic order.</returns>
    public static IReadOnlyList<ValidityWarning> CollisionWarnings(
        bool boundExceeded, bool sampledOutsideDensity, bool sampledOutsideFlow)
    {
        var warnings = new List<ValidityWarning>();
        if (boundExceeded)
        {
            warnings.Add(new ValidityWarning(
                "collisions.rate-underestimated",
                "a sampled relative speed exceeded the null-collision bound, so the collision rate "
                + "was too low for at least one event and every result that depends on it is "
                + "biased. The bound is the true rate plus a fixed headroom in thermal speeds, and "
                + "an ion far faster than thermal outruns it",
                WarningSeverity.ValidityViolation));
        }

        if (sampledOutsideDensity)
        {
            warnings.Add(new ValidityWarning(
                "gas.pressure-extrapolated",
                "at least one collision was drawn outside the imported pressure field, where the "
                + "density is the edge value continued rather than anything that was measured. A "
                + "pressure gradient is steepest at the ends of a pumped region, which is exactly "
                + "where continuing the last plane is most likely to be wrong - and every "
                + "collision rate, mean free path and mobility there is scaled by it",
                WarningSeverity.Qualified));
        }

        if (sampledOutsideFlow)
        {
            warnings.Add(new ValidityWarning(
                "gas.flow-extrapolated",
                "at least one collision was drawn outside the imported velocity field, where the "
                + "flow is the edge value continued rather than anything that was measured. That "
                + "is right for a stream and wrong for the end of a jet, and the samples cannot "
                + "say which",
                WarningSeverity.Qualified));
        }

        return warnings;
    }

    private static double ObservedOrder(List<TrajectoryResult> runs, double ratio)
    {
        if (runs.Count < 3)
        {
            return double.NaN;
        }

        var coarse = Math.Abs(runs[^3].FlightTimeSeconds - runs[^2].FlightTimeSeconds);
        var fine = Math.Abs(runs[^2].FlightTimeSeconds - runs[^1].FlightTimeSeconds);

        // Already at round-off: the differences carry no order information, and
        // reporting a number derived from noise would be worse than saying so.
        if (fine <= 0.0 || coarse <= 0.0)
        {
            return double.PositiveInfinity;
        }

        return Math.Log(coarse / fine) / Math.Log(ratio);
    }
}
