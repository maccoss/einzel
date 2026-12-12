using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Fields;

namespace Einzel.Transport.Integration;

/// <summary>
/// A scalar function of the ion's state whose descending zero crossing ends the
/// integration.
/// </summary>
/// <param name="state">The current state.</param>
/// <returns>
/// A value that is positive while the flight continues and becomes negative once
/// the ion has passed the stopping surface.
/// </returns>
/// <remarks>
/// A signed distance to a detector plane is the usual case. The integrator lands
/// on the zero exactly rather than at the end of whichever step happened to cross
/// it, which matters because the crossing time is the measurement.
/// </remarks>
public delegate double TrajectoryStopFunction(in PhaseState state);

/// <summary>
/// Adaptive-step trajectory integration through a static electric field.
/// </summary>
/// <remarks>
/// <para>
/// The scalar reference implementation. CMP-1: it is never deleted or allowed to
/// rot, because every SIMD or GPU path is tested against it.
/// </para>
/// <para>
/// Five things here are specified rather than chosen, and each addresses a
/// distinct way a flight time goes wrong: Dormand-Prince 5(4) with per-step error
/// control for truncation error, Neumaier compensation for accumulation error in
/// the time total, analytic advance through field-free regions so most of a
/// multi-reflection path contributes no integration error at all, exact landing
/// on declared field discontinuities so no step straddles one, and a forced step
/// cap while decelerating so the turning point is resolved.
/// </para>
/// <para>
/// The inner loop allocates nothing. Spec section 22 lists GC pauses in long runs
/// as a risk that is "preventable with allocation discipline from the start", and
/// <c>AllocationTests</c> asserts that allocation does not grow with step count.
/// </para>
/// </remarks>
public static class TrajectoryIntegrator
{
    // Below this, an analytic drift advance is not worth taking and would risk
    // stalling against a boundary the ion is already sitting on. At 1e-13 m the
    // skipped time is under 1e-17 s for any ion of interest, twelve orders below
    // the ACC-1 budget on a microsecond flight.
    private const double DegenerateDriftDistance = 1e-13;

    /// <summary>Integrates one ion until the stop condition or a limit is reached.</summary>
    /// <param name="initialState">Starting position and velocity, in SI.</param>
    /// <param name="species">The ion's mass and charge.</param>
    /// <param name="field">The field to integrate through.</param>
    /// <param name="settings">Tolerances and limits.</param>
    /// <param name="stopWhenNegative">
    /// Optional stopping surface. When null, <see cref="IntegrationSettings.MaximumFlightTime"/>
    /// must be finite.
    /// </param>
    /// <param name="recorder">
    /// Optional trajectory sampler for rendering and export (TRJ-1). Supplying
    /// one makes the run allocate in proportion to the sample count; omitting it
    /// keeps the inner loop allocation-free.
    /// </param>
    /// <param name="collisions">
    /// Optional gas sampler. Supplying one makes the flight collisional; omitting
    /// it is a flight in vacuum, and the arithmetic of a vacuum flight is unchanged
    /// to the last bit by this parameter existing.
    /// </param>
    /// <param name="crossings">
    /// Optional planes to record the ion at as it passes through them; see
    /// <see cref="PlaneCrossings"/>. The flight is landed on each crossing and goes on. Omitted,
    /// or with no plane crossed, the flight is unchanged to the last bit.
    /// </param>
    /// <returns>The trajectory outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">The run is unbounded: no stop condition and no flight-time ceiling.</exception>
    public static TrajectoryResult Integrate(
        PhaseState initialState,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction? stopWhenNegative = null,
        TrajectoryRecorder? recorder = null,
        Collisions.CollisionSampler? collisions = null,
        PlaneCrossings? crossings = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(settings);
        // A start that is not a number has nowhere to go: refused here, by name, rather than flown
        // with a clock and a position that cannot meet any stop condition.
        if (!double.IsFinite(initialState.Position.X) || !double.IsFinite(initialState.Position.Y)
            || !double.IsFinite(initialState.Position.Z) || !double.IsFinite(initialState.Velocity.X)
            || !double.IsFinite(initialState.Velocity.Y) || !double.IsFinite(initialState.Velocity.Z))
        {
            throw new ArgumentException(
                "the launch position and velocity must be finite numbers", nameof(initialState));
        }


        if (stopWhenNegative is null && double.IsPositiveInfinity(settings.MaximumFlightTime))
        {
            throw new ArgumentException(
                "an integration needs either a stop condition or a finite MaximumFlightTime",
                nameof(settings));
        }

        // Hoisted out of the loop: constructing this per step would allocate a
        // closure per step, which is exactly what the allocation discipline in
        // spec section 11 forbids.
        var boundarySurface = BoundarySurfaceFor(field);

        // Where a field tracks several discontinuity members, the buffers their measures are read
        // into, made once per flight so the step loop allocates nothing.
        var members = field.DiscontinuityMembers > 1 ? new MemberScratch(field) : null;

        // Conductors, when the field has any. Expressed as a stopping surface
        // because that is exactly what an electrode is - the ion stops on it - and
        // reusing the machinery means it lands on the surface rather than a step
        // short of it or a step inside it.
        //
        // Sound because a gridded field already caps the step at its own cell
        // spacing, so a step cannot arc into an electrode and back out again
        // between two samples: the chord and the arc differ by far less than an
        // electrode is thick.
        var conductors = field as IConductorBounded;

        TrajectoryStopFunction? conductorSurface = conductors is null
            ? null
            : (in PhaseState state) =>
            {
                var position = state.Position;
                return conductors.SignedDistanceToConductor(in position);
            };

        var chargeToMass = species.ChargeToMassSi;
        var state = initialState;

        // The first collision is scheduled from the launch state. A sampler that
        // scheduled lazily at the first step would miss an ion that struck an
        // electrode inside its own mean free path.
        collisions?.Start(0.0, initialState.Velocity.Length);

        // A source inside an electrode has nowhere to go, and reporting it as a
        // zero-length flight would look like an instrument that loses everything
        // rather than a model that puts its source in the metal.
        if (conductorSurface is not null && conductorSurface(in state) < 0.0)
        {
            var launchPoint = state.Position;

            return new TrajectoryResult
            {
                FinalState = state,
                FlightTimeSeconds = 0.0,
                TimeCompensation = 0.0,
                Outcome = TrajectoryOutcome.StruckElectrode,
                StruckSurface = conductors!.ConductorAt(in launchPoint),
                AcceptedSteps = 0,
                RejectedSteps = 0,
                FieldEvaluations = 0,
                AnalyticDriftDistance = 0.0,

                // NaN, for the same reason as below and more strongly: this ion never
                // flew, so its drift is not merely unmeasured, it is meaningless. Zero
                // would be the best possible value of a diagnostic that had no chance to
                // say anything.
                MaximumRelativeEnergyDrift = double.NaN,
            };
        }

        var time = default(CompensatedSum);
        long fieldEvaluations = 0;
        var analyticDistance = 0.0;
        var accepted = 0;
        var rejected = 0;

        var initialEnergy = TotalEnergy(in state, species, field, ref fieldEvaluations);
        var energyScale = Math.Abs(initialEnergy);

        // NOT ZERO WHEN THERE IS NOTHING TO MEASURE AGAINST. An ion launched at rest at
        // zero potential has a total energy of exactly zero, so there is no scale to form
        // a relative drift against and the tracking below returns without doing anything -
        // which used to leave this at its initial 0.0 and print "energy drift 0.00E+000
        // relative (ACC-4 budget 1e-6)". That reads as four orders inside budget and means
        // NOT MEASURED, which is the more dangerous of the two by far.
        //
        // Every at-rest launch here was affected: the accelerating gap, the sequenced
        // extraction, the Paul trap, the rectilinear trap. Absent rather than zero is the
        // rule this project already applies to an undefined Twiss orientation and to a peak
        // width with fewer than two arrivals, and NaN is what the driven branch below
        // already uses for the same reason.
        var maximumEnergyDrift = energyScale > 0.0 ? 0.0 : double.NaN;

        // The speed the ion would have at zero potential. In a mirror this is the
        // drift-region speed, which is the natural yardstick for the turning-point
        // cap because it does not collapse as the ion slows.
        var characteristicSpeed = energyScale > 0.0
            ? Math.Sqrt(2.0 * energyScale / species.MassSi)
            : state.Speed;

        recorder?.Offer(0.0, in state, force: true);

        var derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
        fieldEvaluations++;

        // A LAUNCH SPEED TOO SMALL TO MATTER IS NO SPEED. Released where the potential is a
        // rounding residue rather than exactly zero - 1e-14 V inside a solved lens held at earth -
        // the total energy gives a characteristic speed of a fraction of a millimetre a second.
        // Neither resting-path guard then applied, and the turning-point cap, that speed over the
        // deceleration, held the flight to 4.8 million steps over 5 us. So a launch whose speed is
        // under a hundredth of what the field gives it across one resolution length is taken as
        // at rest: the speed it was launched with cannot shape its first cell. A hundredth is a
        // choice; a thermal ion in a trap sits at around a tenth and is unaffected. Only where
        // the field declares a resolution, which is where the resting path has a length to use.
        //
        // Or one that would carry the ion under a hundredth of a resolution length over the whole
        // flight - which needs no field at the launch, so it also catches a field that is zero
        // there (a staged extraction switched on later) or is itself a residue of the same
        // nominally-zero superposition, where the test against the launch field never fires.
        //
        // And a launch taken as at rest has no energy scale either: the drift divided by a
        // 1e-14 V residue read in the thousands where an exact-zero launch reads not measured.
        if (characteristicSpeed > 0.0
            && double.IsFinite(field.ResolutionLength) && field.ResolutionLength > 0.0
            && ((derivative.Acceleration.Length is var launchAcceleration && launchAcceleration > 0.0
                    && characteristicSpeed < 0.01 * Math.Sqrt(2.0 * launchAcceleration * field.ResolutionLength))
                || characteristicSpeed * settings.MaximumFlightTime < 0.01 * field.ResolutionLength))
        {
            characteristicSpeed = 0.0;
            energyScale = 0.0;
            maximumEnergyDrift = double.NaN;
        }

        // A step may not outrun the field's own resolution. Computed once: the
        // resolution is a property of the field, not of where the ion is.
        var resolutionStep = settings.ResolutionCellsPerStep > 0.0 && characteristicSpeed > 0.0
            ? settings.ResolutionCellsPerStep * field.ResolutionLength / characteristicSpeed
            : double.PositiveInfinity;

        // UNLESS THE LAUNCH GIVES NO SPEED. Released at rest at zero potential the total energy is
        // zero, so is the characteristic speed, and the cap above is infinite for the whole flight:
        // 96 resolution lengths in one step from rest in a uniform field, and a review probe's ion
        // held at earth then pushed through a solved lens arrived 4.6 per cent early. Then the cap
        // is taken each step from the speed and acceleration the ion has now - what the space-
        // charge packet does (PacketIntegrator) - and a step that carried the ion more than two of
        // these lengths is refused after the fact, for a field ramping up from zero, where at the
        // first step there is neither speed nor acceleration to predict from. A launch with a speed
        // keeps the cap above and takes the steps it always took.
        var restingLength = characteristicSpeed > 0.0 || !(settings.ResolutionCellsPerStep > 0.0)
            || !double.IsFinite(field.ResolutionLength) || !(field.ResolutionLength > 0.0)
            ? 0.0
            : settings.ResolutionCellsPerStep * field.ResolutionLength;

        // A step may not outrun the drive either, and the failure is the same one
        // in a different variable. An embedded error estimate compares two
        // solutions of the problem it was given; if every stage of a step lands on
        // the same phase of the cycle both agree and the step is accepted as
        // accurate. It was accurate for the field it was shown. It was not shown
        // the field.
        var driven = field as ITimeVaryingField;

        var periodStep = driven is not null
            ? driven.ShortestPeriodSeconds / StepsPerRfPeriod
            : double.PositiveInfinity;

        // The same argument for a magnet, with the cyclotron period in place of the RF
        // one. An ion in B is on a circle of period 2 pi m / (|q| B) whatever its energy, and
        // a step that spanned a large part of a turn would have its embedded estimate compare
        // two solutions that both cut the chord. Taken per step from |B| WHERE THE ION IS
        // (LocalMagneticCaps), not once from a global bound: a bound summed over two
        // disjoint magnets would cap at the period of a field that exists nowhere, and a
        // small magnet would cap every step of a long field-free beamline. Without a magnet,
        // or wherever B at the ion is zero, the cap is infinite and min(x, +inf) = x leaves
        // the step unchanged to the bit.
        var magnetic = field as Einzel.Fields.Magnetic.IMagneticField;

        // Computed once, since neither of these changes mid-flight.
        //
        // The turning-point cap is off for a driven field because an oscillating
        // ion is at a velocity minimum twice per cycle, so the cap fires
        // continuously and the step collapses. A collisional flight has the same
        // shape for a different reason: an ion thermalising in gas spends its whole
        // life near a velocity minimum, and it is briefly at one after every
        // collision that reverses it.
        //
        // The symptom is not a slow run, it is a wrong outcome. An ion drifting in
        // 1 mbar of nitrogen underflowed after eight steps and 32 ns of a 300 us
        // flight, and reported StepSizeUnderflow - a numerical failure standing in
        // for ordinary physics. The measured evidence in section 11's own findings
        // is that the cap does not help and slightly hurts even where it does fire
        // harmlessly.
        //
        // A magnet is the third case, and the one decided per step rather than once. The
        // magnetic force is perpendicular to the velocity, so v . a is zero to rounding and
        // the cap's "decelerating" test fires on the sign of a round-off - and in crossed E
        // and B an ion on a cycloid is at a velocity minimum once per gyration, which is the
        // RF argument exactly. But that is true only where B acts: a zero flux density, or a
        // bounded magnet the ion is not inside, exerts nothing, and switching the cap off for
        // the whole flight there changed a reflectron's step sequence for a magnet it never
        // entered. So the cap is off only on steps that start where B at the ion is non-zero.
        var stepSettings = driven is null && collisions is null
            ? settings
            : settings with { TurningPointStepFactor = 0.0 };

        var inMagnetSettings = magnetic is null
            ? stepSettings
            : stepSettings with { TurningPointStepFactor = 0.0 };

        var (capSettings, localPeriodStep) = LocalMagneticCaps(
            in state, magnetic, species, stepSettings, inMagnetSettings, periodStep);

        var step = Math.Min(
            Math.Min(InitialStep(settings, in derivative, characteristicSpeed), resolutionStep), localPeriodStep);
        var outcome = TrajectoryOutcome.MaximumStepsExceeded;
        string? struckSurface = null;

        // A stopping surface is not armed until the flight has been on its
        // positive side. An ion launched exactly on the surface — which is the
        // normal case when one leg of a periodic flight ends where the next
        // begins — would otherwise either stop immediately or, if round-off put
        // it a hair past, never stop at all.
        var armed = stopWhenNegative is null || stopWhenNegative(in state) > 0.0;

        // Which side of each recording plane the flight starts on.
        crossings?.Settle(in state);

        while (accepted < settings.MaximumSteps)
        {
            if (!armed && stopWhenNegative!(in state) > 0.0)
            {
                armed = true;
            }

            var activeStop = armed ? stopWhenNegative : null;

            if (settings.UseAnalyticDrift
                && TryAnalyticDrift(
                    ref state, ref time, field, settings, activeStop,
                    recorder, collisions, crossings, ref analyticDistance, out var stoppedOnDrift))
            {
                members?.Forget();
                derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
                fieldEvaluations++;

                if (stoppedOnDrift)
                {
                    outcome = TrajectoryOutcome.StopConditionMet;
                    break;
                }

                if (time.Total >= settings.MaximumFlightTime)
                {
                    outcome = TrajectoryOutcome.MaximumFlightTimeReached;
                    break;
                }

                continue;
            }

            // The turning-point cap does not apply to a driven field, and applying
            // it is fatal rather than merely wasteful. It exists because a
            // position-error controller can under-refine at an isolated velocity
            // minimum, such as an ion turning in a mirror. An ion in an
            // oscillating field is at a velocity minimum twice per cycle: turning
            // points are its normal condition, not an event, so the cap fires
            // continuously and drives the step to underflow. Measured: nineteen
            // steps and a quarter of one cycle before the integration gave up.
            (capSettings, localPeriodStep) = LocalMagneticCaps(
                in state, magnetic, species, stepSettings, inMagnetSettings, periodStep);
            step = ApplyStepCaps(
                step, capSettings, in state, in derivative, characteristicSpeed, resolutionStep);

            if (restingLength > 0.0)
            {
                step = Math.Min(step, TravelStep(state.Velocity.Length, derivative.Acceleration.Length, restingLength));
            }

            step = Math.Min(Math.Min(step, settings.MaximumFlightTime - time.Total), localPeriodStep);

            if (magnetic is not null)
            {
                step = ShortOfTheNextMagnet(step, in state, in derivative, magnetic);
            }

            // A sequencer switches state at known times, and a step that spans one
            // averages two different fields into a single answer. Unlike a boundary
            // in space this needs no root-find - the time is known - so the step is
            // simply cut to land on it. The next step then starts in the new state,
            // with the derivative recomputed there.
            var switchAt = double.PositiveInfinity;

            if (driven is not null)
            {
                switchAt = driven.NextSwitchAfter(time.Total);

                // A step that would end a billionth of its own length short of the switch is the
                // step to the switch. Left as it is, it ends beside a jump without being told so, and
                // the sliver after it is a step of its own: a drive whose edges fall on the steps'
                // own cadence - a twentieth of a period at a time, from an edge - did that at every edge.
                if (double.IsFinite(switchAt) && switchAt - time.Total <= step * (1.0 + 1e-9))
                {
                    step = switchAt - time.Total;
                }
            }

            // A collision is an instant, so it is the same kind of event as a
            // sequencer switch and lands the same way: the time is known, so the
            // step is cut to it rather than root-found. A step that spanned one
            // would average the velocity before and after a discontinuity that is
            // the entire physics being modelled.
            var collisionDue = false;

            if (collisions is not null && double.IsFinite(collisions.NextEventSeconds))
            {
                var toEvent = collisions.NextEventSeconds - time.Total;

                if (toEvent < settings.MinimumStep)
                {
                    // Closer than the integrator can resolve. Applying it here
                    // rather than cutting the step to nothing keeps a dense gas from
                    // presenting as step-size underflow, which would look like a
                    // numerical failure and is a physical rate.
                    var here = state.Velocity;
                    var at = state.Position;

                    if (collisions.Collide(time.Total, in at, ref here))
                    {
                        members?.Forget();
                        state = new PhaseState(state.Position, here);
                        derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
                        fieldEvaluations++;
                        RebaseEnergy(
                            in state, species, field, ref initialEnergy, ref energyScale,
                            ref maximumEnergyDrift, ref fieldEvaluations);
                    }

                    continue;
                }

                if (toEvent <= step)
                {
                    step = toEvent;
                    collisionDue = true;
                }
            }

            // Written so a step that is not a number counts as below the smallest: a field that is
            // not a number at the launch gives a first step that is not one either.
            if (!(step >= settings.MinimumStep))
            {
                // A CEILING CLOSER THAN THE SMALLEST STEP IS REACHED. Whatever left the clock
                // there - an analytic drift whose run over speed misses the ceiling by an ulp, a
                // step snapped onto a switch an ulp before it - no step can be taken across what
                // is left, and no step needs to be: the flight has used its time. Asked as
                // "reached or past" this was an underflow an ulp short of the ceiling.
                if (settings.MaximumFlightTime - time.Total < settings.MinimumStep)
                {
                    outcome = TrajectoryOutcome.MaximumFlightTimeReached;
                    break;
                }

                // And a switch closer than the smallest step is reached the same way: the clock
                // is set onto it, exactly as the field reported it, and the flight goes on in the
                // phase starting there - so the next switch asked for is the one after, and the
                // derivative and the member measures are the new phase's. The ion moves by less
                // than the smallest step's worth in the time skipped.
                if (double.IsFinite(switchAt) && switchAt - time.Total < settings.MinimumStep)
                {
                    time.Restart(switchAt);
                    members?.Forget();
                    derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
                    fieldEvaluations++;

                    // The step had been cut to the switch; the new phase starts from a proposal
                    // of its own, as a flight does, and is capped again at the top of the loop.
                    step = Math.Min(InitialStep(settings, in derivative, characteristicSpeed), resolutionStep);
                    continue;
                }

                outcome = TrajectoryOutcome.StepSizeUnderflow;
                break;
            }

            // A step cut to end exactly on a switch belongs to the phase ending there. Its last
            // stages are asked that phase, not the one starting: sampled across the jump, the
            // error estimate read it as error and refused the step, and the next and the next,
            // each shorter, until one underflowed an attosecond short of the switch - which is
            // where a trajectory leg ending at a field change with its ions still in flight
            // stopped. Any other step is untouched.
            //
            // Which step that is, is structural: the one whose length is the cut to the switch,
            // compared with the very expression it was cut to - and the switch is handed on as
            // the field reported it, so nothing downstream asks whether a sum landed on it.
            var endsOnSwitch = double.IsFinite(switchAt) && step == switchAt - time.Total;

            // And the same for the ceiling, which a step is cut to in the same way: the sum of the
            // steps need not land on it either, and an ulp short of it the flight is offered a step
            // of an ulp, below the smallest, and ends as an underflow rather than at the ceiling.
            var endsOnCeiling = step == settings.MaximumFlightTime - time.Total;

            DormandPrince54.Step(
                in state, in derivative, step, field, chargeToMass,
                out var candidate, out var errorPosition, out var errorVelocity, out var candidateDerivative,
                time.Total,
                endsOnSwitch ? switchAt : double.NaN);
            fieldEvaluations += DormandPrince54.Evaluations(field, endsOnSwitch);

            var error = ErrorNorm(in state, in candidate, in errorPosition, in errorVelocity, settings);

            // NOT "error > 1.0", which is false for NaN: a step through a field that is not a
            // number has an error norm that is not a number, and that test ACCEPTED it. The clock
            // became NaN, no stop condition can be met at a time that is not a number, and the
            // flight ran to its step budget - twenty million steps, once a rung of the tolerance
            // ladder, which is what made `einzel run` on a 0/0 potential look like a hang. Such a
            // step is refused and shrunk by the most the controller allows, so a field that stops
            // being a number part way ends the flight there as a step-size underflow.
            if (!(error <= 1.0))
            {
                rejected++;
                step *= double.IsFinite(error)
                    ? Math.Max(settings.MinimumStepShrink, settings.SafetyFactor * Math.Pow(error, -0.2))
                    : settings.MinimumStepShrink;
                continue;
            }

            // Measured rather than predicted: see restingLength. Two lengths rather than one, so a
            // step the prediction capped at one is not refused because the acceleration grew a
            // little over it.
            if (restingLength > 0.0)
            {
                // Displacement alone misses a step that went out and came back: a(t) = A u (1 - 2u)
                // carried an ion 350 lengths out and nearly home in one step. The speed at either
                // end times the step bounds what such a step covered; an excursion that starts
                // and ends at rest within one step is still not seen, and nothing here claims it.
                var traveled = Math.Max(
                    (candidate.Position - state.Position).Length,
                    Math.Max(state.Velocity.Length, candidate.Velocity.Length) * step);

                // No exemption at the smallest step: refused there, the step drops below the
                // smallest and the flight ends as an underflow rather than carrying the ion thirty
                // lengths on a step the check exists to refuse.
                if (traveled > 2.0 * restingLength)
                {
                    rejected++;
                    step *= Math.Max(settings.MinimumStepShrink, restingLength / traveled);
                    continue;
                }
            }

            // The step is accurate enough. Three surfaces can still cut it short,
            // and the earliest wins: the field's own discontinuity, which the ion
            // must land on so that no step straddles it; an electrode, which
            // absorbs it; and the stopping surface, which ends the flight.
            var boundaryStep = BoundaryLandingStep(
                in state, in derivative, in candidate, step, field, chargeToMass, time.Total,
                boundarySurface, members, ref fieldEvaluations);

            var stopStep = StopLandingStep(
                in state, in derivative, in candidate, step, field, chargeToMass, time.Total,
                activeStop, ref fieldEvaluations);

            var conductorStep = StopLandingStep(
                in state, in derivative, in candidate, step, field, chargeToMass, time.Total,
                conductorSurface, ref fieldEvaluations);

            // A recording plane reached before any of them: the step ends on it, the ion is
            // recorded there, and the flight goes on. Strictly before, so a plane lying in the
            // detector's or in a conductor's face does not take the landing that ends the flight.
            var crossingStep = CrossingLandingStep(
                in state, in derivative, in candidate, step, field, chargeToMass, time.Total,
                crossings, out var crossingPlane, ref fieldEvaluations);

            if (crossingStep < boundaryStep && crossingStep < stopStep && crossingStep < conductorStep)
            {
                var landsOnSwitch = endsOnSwitch && crossingStep == step;

                DormandPrince54.Step(
                    in state, in derivative, crossingStep, field, chargeToMass,
                    out var onPlane, out _, out _, out _, time.Total,
                    landsOnSwitch ? switchAt : double.NaN);
                fieldEvaluations += DormandPrince54.Evaluations(field, landsOnSwitch);

                time.Add(crossingStep);
                Land(ref time, landsOnSwitch, switchAt, endsOnCeiling && crossingStep == step, settings);

                // The members' measures were read at the end of the whole step, which this
                // one is not.
                members?.Forget();

                state = onPlane;
                accepted++;
                recorder?.Offer(time.Total, in state, force: true);
                crossings!.Land(crossingPlane, time.Total, in state);
                TrackEnergyDrift(
                    in state, species, field, initialEnergy, energyScale, ref maximumEnergyDrift, ref fieldEvaluations);

                // A plane lying in the stopping surface, landed on a rounding before it: the
                // flight has reached both, and a stopping surface the ion is no longer on the
                // positive side of would never be landed on.
                if (activeStop is not null && activeStop(in state) <= 0.0)
                {
                    outcome = TrajectoryOutcome.StopConditionMet;
                    break;
                }

                derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
                fieldEvaluations++;

                if (time.Total >= settings.MaximumFlightTime)
                {
                    outcome = TrajectoryOutcome.MaximumFlightTimeReached;
                    break;
                }

                continue;
            }

            // Ordered ahead of the detector because an ion that hits metal on the
            // way to a detector did not reach it. Behind the field boundary,
            // because an electrode cannot be on the far side of a discontinuity
            // the ion has not crossed yet.
            if (double.IsFinite(conductorStep) && conductorStep <= boundaryStep
                && !(double.IsFinite(stopStep) && stopStep < conductorStep))
            {
                var landsOnSwitch = endsOnSwitch && conductorStep == step;

                DormandPrince54.Step(
                    in state, in derivative, conductorStep, field, chargeToMass,
                    out var absorbed, out _, out _, out _, time.Total,
                    landsOnSwitch ? switchAt : double.NaN);
                fieldEvaluations += DormandPrince54.Evaluations(field, landsOnSwitch);

                time.Add(conductorStep);
                Land(ref time, landsOnSwitch, switchAt, endsOnCeiling && conductorStep == step, settings);
                state = absorbed;
                accepted++;
                recorder?.Offer(time.Total, in state, force: true);

                var impact = state.Position;
                struckSurface = conductors!.ConductorAt(in impact);
                outcome = TrajectoryOutcome.StruckElectrode;
                break;
            }

            if (double.IsFinite(stopStep) && stopStep <= boundaryStep)
            {
                var landsOnSwitch = endsOnSwitch && stopStep == step;

                DormandPrince54.Step(
                    in state, in derivative, stopStep, field, chargeToMass,
                    out var landed, out _, out _, out _, time.Total,
                    landsOnSwitch ? switchAt : double.NaN);
                fieldEvaluations += DormandPrince54.Evaluations(field, landsOnSwitch);

                time.Add(stopStep);
                Land(ref time, landsOnSwitch, switchAt, endsOnCeiling && stopStep == step, settings);
                state = landed;
                accepted++;
                recorder?.Offer(time.Total, in state, force: true);
                TrackEnergyDrift(
                    in state, species, field, initialEnergy, energyScale, ref maximumEnergyDrift, ref fieldEvaluations);
                outcome = TrajectoryOutcome.StopConditionMet;
                break;
            }

            if (double.IsFinite(boundaryStep))
            {
                var landsOnSwitch = endsOnSwitch && boundaryStep == step;

                DormandPrince54.Step(
                    in state, in derivative, boundaryStep, field, chargeToMass,
                    out var onBoundary, out _, out _, out _, time.Total,
                    landsOnSwitch ? switchAt : double.NaN);
                fieldEvaluations += DormandPrince54.Evaluations(field, landsOnSwitch);

                time.Add(boundaryStep);
                Land(ref time, landsOnSwitch, switchAt, endsOnCeiling && boundaryStep == step, settings);

                if (landsOnSwitch)
                {
                    members?.Forget();
                }

                state = onBoundary;
                accepted++;
                recorder?.Offer(time.Total, in state, force: true);
                TrackEnergyDrift(
                    in state, species, field, initialEnergy, energyScale, ref maximumEnergyDrift, ref fieldEvaluations);

                // The field on the far side is a different function, so the
                // cached derivative is stale.
                derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
                fieldEvaluations++;
                continue;
            }

            time.Add(step);

            // ON THE SWITCH, EXACTLY: the step was its length, but adding it need not give the
            // switch back to the bit, and a clock an ulp short of it is asked for the same switch
            // again next and offered a step of an ulp. The time is set to the instant the field
            // reported, so the next switch asked for is the one after.
            //
            // Only where the sum missed: where it landed, the running sum is left exactly as it
            // was, so every flight that never needed this is bit-identical. And onto the ceiling,
            // whether or not the step also ended on a switch: a switch and the ceiling can be equal
            // by difference from where the step started and still differ by an ulp, and a clock
            // left on the switch is a flight that has not reached its time.
            Land(ref time, endsOnSwitch, switchAt, endsOnCeiling, settings);

            state = candidate;
            derivative = candidateDerivative;
            accepted++;
            recorder?.Offer(time.Total, in state, force: false);
            crossings?.Settle(in state);

            TrackEnergyDrift(
                in state, species, field, initialEnergy, energyScale, ref maximumEnergyDrift, ref fieldEvaluations);

            // A step that ended on a sequencer switch ends where the field changes state, so the
            // measures read at its end are not the next step's start (MemberScratch). Asked of the
            // step that was taken, not of the cut once made to the switch: a collision closer than
            // the switch cuts the step again, and that step ends where nothing changed.
            if (endsOnSwitch)
            {
                members?.Forget();
            }

            // Only on the plain full step. A step cut short by an electrode, a
            // detector or a field discontinuity did not reach the collision, and
            // applying it there would scatter an ion that had already stopped.
            if (collisionDue)
            {
                var velocity = state.Velocity;
                var at = state.Position;

                if (collisions!.Collide(time.Total, in at, ref velocity))
                {
                    members?.Forget();
                    state = new PhaseState(state.Position, velocity);

                    // The velocity is discontinuous, so every cached derivative and
                    // the step estimate built from it are stale.
                    derivative = DormandPrince54.Derivative(in state, field, chargeToMass, time.Total);
                    fieldEvaluations++;
                    recorder?.Offer(time.Total, in state, force: true);
                    RebaseEnergy(
                        in state, species, field, ref initialEnergy, ref energyScale,
                        ref maximumEnergyDrift, ref fieldEvaluations);
                }
            }

            if (time.Total >= settings.MaximumFlightTime)
            {
                outcome = TrajectoryOutcome.MaximumFlightTimeReached;
                break;
            }

            var growth = error > 0.0
                ? settings.SafetyFactor * Math.Pow(error, -0.2)
                : settings.MaximumStepGrowth;

            step *= Math.Clamp(growth, settings.MinimumStepShrink, settings.MaximumStepGrowth);
        }

        return new TrajectoryResult
        {
            FinalState = state,
            FlightTimeSeconds = time.Total,
            TimeCompensation = time.Compensation,
            Outcome = outcome,
            StruckSurface = struckSurface,
            AcceptedSteps = accepted,
            RejectedSteps = rejected,
            FieldEvaluations = fieldEvaluations,
            AnalyticDriftDistance = analyticDistance,
            MaximumRelativeEnergyDrift = maximumEnergyDrift,
        };
    }

    private static TrajectoryStopFunction BoundarySurfaceFor(IElectrostaticField field) =>
        (in PhaseState state) =>
        {
            var position = state.Position;
            return field.SignedDistanceToDiscontinuity(in position);
        };

    /// <summary>
    /// How finely a step must resolve the drive.
    /// </summary>
    /// <remarks>
    /// Twenty steps to a cycle. The integrator is fifth order, so this is far
    /// more than accuracy alone would need; it is set by the fact that the error
    /// estimator cannot see a phase it never sampled, which no order of accuracy
    /// repairs.
    /// <para>
    /// Internal rather than private so that the packet integrator, which is written beside
    /// this one rather than through it, is held to the same number and not to a copy of it.
    /// </para>
    /// </remarks>
    internal const double StepsPerRfPeriod = 20.0;

    /// <summary>
    /// The largest fraction of a cyclotron turn a step may span: one twentieth, 18 degrees.
    /// </summary>
    /// <remarks>
    /// The same twenty steps a cycle the RF cap uses, for the same reason: it is a guard
    /// against an error estimate fooled by a step comparable to the period, not the thing
    /// that sets accuracy. At 18 degrees a turn the fifth-order local error of a circle is
    /// of order (pi/10)^6 / 720, about 1e-6 of the radius per step, so at the tolerances
    /// this engine runs (1e-8 and tighter) the error controller is what binds and the cap
    /// only bites when a tolerance is loose or when an ion enters a magnet from a long
    /// field-free step that the controller has grown.
    /// </remarks>
    private const double StepsPerCyclotronPeriod = 20.0;

    /// <summary>
    /// The two step decisions a magnet changes, taken from the flux density where the ion is:
    /// the turning-point cap is off and the cyclotron cap applies only where B there is
    /// non-zero.
    /// </summary>
    /// <remarks>
    /// One evaluation of B per step, and only for a magnetised field; every model without a
    /// magnet takes the first return and is unchanged to the bit. A bounded magnet answers
    /// zero outside its box, so its edge is respected without being special-cased here.
    /// </remarks>
    private static (IntegrationSettings Settings, double PeriodStep) LocalMagneticCaps(
        in PhaseState state,
        Einzel.Fields.Magnetic.IMagneticField? magnetic,
        IonSpecies species,
        IntegrationSettings outside,
        IntegrationSettings inside,
        double periodStep)
    {
        if (magnetic is null)
        {
            return (outside, periodStep);
        }

        var position = state.Position;
        var fluxDensity = magnetic.MagneticFieldAt(in position).Length;

        if (!(fluxDensity > 0.0))
        {
            return (outside, periodStep);
        }

        if (species.ChargeSi == 0.0)
        {
            return (inside, periodStep);
        }

        var cyclotronPeriod = 2.0 * Math.PI * species.MassSi / (Math.Abs(species.ChargeSi) * fluxDensity);

        return (inside, Math.Min(periodStep, cyclotronPeriod / StepsPerCyclotronPeriod));
    }

    /// <summary>
    /// Keeps a step that starts outside every magnet from carrying the ion clean through one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A step takes B from the side of each face it starts on, so a step that begins outside a
    /// magnet integrates straight through it, and if it also leaves the magnet before it ends
    /// the sign product sees two crossings as none: the magnet is skipped and nothing says so.
    /// Where the field outside is uniform the controller grows the step to the whole beamline,
    /// so that is not a corner case. So the step is cut to reach no further than the middle of
    /// the next magnet along the velocity: it may cross the entrance, and lands on it, but not
    /// the exit. The middle rather than the entrance, because a cut to the entrance would
    /// approach it in a geometric sequence of ever shorter steps.
    /// </para>
    /// <para>
    /// The time allowed is the time to cover that distance at the present speed with the
    /// present acceleration all along the ray, <c>2d / (v + sqrt(v^2 + 2 a d))</c>: an ion
    /// accelerating toward a 2 mm magnet in a uniform field otherwise overshoots its middle by
    /// more than its thickness. Exact for a straight, uniformly accelerated path and
    /// conservative for any other; inside a magnet, or with no magnet ahead, the step is
    /// returned unchanged.
    /// </para>
    /// </remarks>
    private static double ShortOfTheNextMagnet(
        double step, in PhaseState state, in PhaseDerivative derivative, Einzel.Fields.Magnetic.IMagneticField magnetic)
    {
        var speed = state.Speed;

        if (!(speed > 0.0))
        {
            return step;
        }

        var position = state.Position;

        if (magnetic.MagneticFieldAt(in position).LengthSquared > 0.0)
        {
            return step;
        }

        var direction = state.Velocity / speed;
        var distance = magnetic.MagnetHalfwayLength(in position, in direction);

        if (!double.IsFinite(distance))
        {
            return step;
        }

        var acceleration = derivative.Acceleration.Length;
        var reach = 2.0 * distance / (speed + Math.Sqrt((speed * speed) + (2.0 * acceleration * distance)));

        return Math.Min(step, reach);
    }

    private static double BoundaryLandingStep(
        in PhaseState state,
        in PhaseDerivative derivative,
        in PhaseState candidate,
        double step,
        IElectrostaticField field,
        double chargeToMass,
        double timeSeconds,
        TrajectoryStopFunction boundarySurface,
        MemberScratch? members,
        ref long fieldEvaluations)
    {
        if (members is not null)
        {
            return MemberLandingStep(
                in state, in derivative, in candidate, step, field, chargeToMass, timeSeconds, members,
                ref fieldEvaluations);
        }

        var before = boundarySurface(in state);
        fieldEvaluations++;

        // Smooth field, or the ion is sitting exactly on the boundary having just
        // landed on it. In the second case it is leaving, and the next step will
        // see a non-zero value.
        if (!double.IsFinite(before) || before == 0.0)
        {
            return double.PositiveInfinity;
        }

        var after = boundarySurface(in candidate);
        fieldEvaluations++;

        if (!double.IsFinite(after) || Math.Sign(after) == Math.Sign(before))
        {
            return double.PositiveInfinity;
        }

        return LandingStep(
            in state, in derivative, step, field, chargeToMass, new Delegated(boundarySurface, Math.Sign(before)), timeSeconds,
            ref fieldEvaluations);
    }

    // The members' measures at a step's start and end, and the start's marked copy the bisection
    // tests against. A step's end is reused as the next step's start only while nothing but the
    // integrator's own advance has happened between them: the measures are functions of position
    // within a step (IElectrostaticField.MemberDistancesToDiscontinuity), and a landed sequencer
    // switch, a collision or an analytic drift is something else, so each forgets the end.
    private sealed class MemberScratch
    {
        public MemberScratch(IElectrostaticField field)
        {
            var count = field.DiscontinuityMembers;
            Start = new double[count];
            End = new double[count];
            Marked = new double[count];
            Probe = new double[count];
            Inside = new double[count];
            Gates = new int[count];
            field.DiscontinuityMemberGates(Gates);
        }

        public double[] Start { get; set; }

        public double[] End { get; set; }

        // The start's measures for the members that change sign over the step, not a number for the
        // rest: what the bisection compares each probe's signs with.
        public double[] Marked { get; }

        // Where the bisection reads a probe. Swapped with Inside when the probe is on the start side,
        // rather than copied.
        public double[] Probe { get; set; }

        // The members at the bisection's last probe on the start side of the crossing - the inner side
        // of the landing's bracket - once InsideRead says one has been read.
        public double[] Inside { get; set; }

        public bool InsideRead { get; set; }

        // For each member, the member whose surface bounds where it is finite, or -1
        // (IElectrostaticField.DiscontinuityMemberGates): a property of the field, read once.
        public int[] Gates { get; }

        // Where End was read, if it still holds that point's measures and nothing has happened since
        // but the step that ended there.
        public Vec3? EndAt { get; set; }

        public void Forget() => EndAt = null;
    }

    // A field tracking several discontinuity measures: a crossing is any one of them changing sign,
    // and the earliest is landed on, by one bisection whose test is whether any member that changed
    // sign over the step has changed sign yet. Combined into one sign instead, two members changing
    // sign at one place cancel - two abutting solve domains, two halves of a reflection meeting at
    // their plane - and a real surface is crossed with no landing (Stage 4's rule 1). With one member
    // changing in a step, the test is that member's sign, which changes exactly where the combined
    // sign did, so a flight crossing one surface per step lands where it always did. Every member is
    // read in one pass (MemberDistancesToDiscontinuity), counted as one evaluation, and a point read
    // at the end of one step is not read again at the start of the next unless something other than
    // the step happened there (MemberScratch).
    private static double MemberLandingStep(
        in PhaseState state,
        in PhaseDerivative derivative,
        in PhaseState candidate,
        double step,
        IElectrostaticField field,
        double chargeToMass,
        double timeSeconds,
        MemberScratch members,
        ref long fieldEvaluations)
    {
        var from = state.Position;
        var to = candidate.Position;

        if (members.EndAt is { } known && known == from)
        {
            // The last step's end is this one's start: its buffer becomes the start, and the start's
            // becomes the end the next read goes into.
            (members.Start, members.End) = (members.End, members.Start);
        }
        else
        {
            field.MemberDistancesToDiscontinuity(in from, members.Start);
            fieldEvaluations++;
        }

        members.EndAt = null;
        var start = members.Start;
        var end = members.End;

        // Nothing to cross where every member is not a number or is on its surface, and then no
        // second pass.
        // An infinity counts: it is a sign like any other, and plus infinity at the start and a
        // finite negative measure at the end is a crossing.
        var any = false;

        foreach (var value in start)
        {
            any |= !double.IsNaN(value) && value != 0.0;
        }

        if (!any)
        {
            return double.PositiveInfinity;
        }

        field.MemberDistancesToDiscontinuity(in to, end);
        fieldEvaluations++;
        members.EndAt = to;

        // This step's crossings are marked in a copy of the start, which the bisection compares its
        // probes with.
        var crossing = false;
        var marked = members.Marked;
        var gates = members.Gates;

        for (var k = 0; k < start.Length; k++)
        {
            // Sitting on this member's surface having just landed there, or not changing sign over
            // the step: left out of the bisection's test, marked as not a number. An infinity is a
            // sign like any other: a member infinite at one end and finite at the other has changed
            // sign or not by the signs alone - unless the change is between finite and infinite and
            // the step starts on the surface of the member that gates it: then it changed at the face
            // the step starts on, which was the last landing, and is no crossing of its own.
            var gate = gates[k];
            marked[k] = double.IsNaN(start[k]) || start[k] == 0.0 || double.IsNaN(end[k]) || Math.Sign(end[k]) == Math.Sign(start[k])
                || (gate >= 0 && start[gate] == 0.0 && double.IsInfinity(start[k]) != double.IsInfinity(end[k]))
                ? double.NaN
                : start[k];
            crossing |= !double.IsNaN(marked[k]);
        }

        if (!crossing)
        {
            return double.PositiveInfinity;
        }

        // The bisection lands on the earliest crossing among the marked members. A member that is
        // finite only inside a box can cross its own surface and leave the box in one step reading
        // the same sign at both ends - positive, negative inside, plus infinity outside - and is not
        // marked; but its finite, changed sign is there at the inner side of the box landing's
        // bracket. So the members read there are asked again, and any that is finite and of the other
        // sign from the start joins the marked set and the bisection is repeated over the step as far
        // as that landing. The inner side is the bisection's last probe on the start side; where it
        // had none - its first probe fell exactly on the surface, or every probe was past - the
        // bracket up to the landing is bisected again with a probe on the surface counted as past,
        // so the inner side is the last start-side probe below the landing, as close to it as the
        // bisection resolves. A read at a fixed fraction short of the landing - it was one part in
        // 10^9 - is short of an inner surface closer to the face than that, and straddled it.
        members.InsideRead = false;
        var landing = LandingStep(
            in state, in derivative, step, field, chargeToMass, new Members(field, marked, members), timeSeconds,
            ref fieldEvaluations);

        while (true)
        {
            if (!members.InsideRead)
            {
                LandingStep(
                    in state, in derivative, landing, field, chargeToMass, new Members(field, marked, members, onIsPast: true), timeSeconds,
                    ref fieldEvaluations);

                // No probe on the start side even below the landing: nothing between the start and
                // the landing to read but the start, whose members are what the marked set began from.
                if (!members.InsideRead)
                {
                    return landing;
                }
            }

            var inside = members.Inside;
            var joined = false;

            for (var k = 0; k < start.Length; k++)
            {
                if (double.IsNaN(marked[k]) && !double.IsNaN(start[k]) && start[k] != 0.0
                    && double.IsFinite(inside[k]) && inside[k] != 0.0 && Math.Sign(inside[k]) != Math.Sign(start[k]))
                {
                    marked[k] = start[k];
                    joined = true;
                }
            }

            if (!joined)
            {
                return landing;
            }

            members.InsideRead = false;
            landing = LandingStep(
                in state, in derivative, landing, field, chargeToMass, new Members(field, marked, members), timeSeconds,
                ref fieldEvaluations);
        }
    }

    // What a landing bisects on: which side of the crossing a probe is - zero exactly on it, one on
    // the side the step started, minus one past it - without allocating per crossing.
    private interface ILandingSurface
    {
        int Side(in PhaseState state);
    }

    private readonly struct Delegated(TrajectoryStopFunction surface, int startSign) : ILandingSurface
    {
        public int Side(in PhaseState state)
        {
            var value = surface(in state);
            return value == 0.0 ? 0 : Math.Sign(value) == startSign ? 1 : -1;
        }
    }

    // Past the crossing as soon as any member that changes sign over the step has changed it: the
    // earliest of them. Every member is asked whether it is past before any is asked whether it is
    // exactly on its surface: a probe exactly on a later member's surface, with an earlier member
    // already past, is past - returned as on, it landed on the later surface and straddled the
    // earlier. An infinity reads by its sign. With onIsPast, a probe on a surface is past too: the
    // bisection then closes on the surface from the start side, for the inner side of its bracket.
    private readonly struct Members(IElectrostaticField field, double[] marked, MemberScratch scratch, bool onIsPast = false) : ILandingSurface
    {
        public int Side(in PhaseState state)
        {
            var position = state.Position;
            var probe = scratch.Probe;
            field.MemberDistancesToDiscontinuity(in position, probe);

            var on = false;

            for (var k = 0; k < marked.Length; k++)
            {
                if (double.IsNaN(marked[k]) || double.IsNaN(probe[k]))
                {
                    continue;
                }

                if (probe[k] == 0.0)
                {
                    on = true;
                }
                else if (Math.Sign(probe[k]) != Math.Sign(marked[k]))
                {
                    return -1;
                }
            }

            if (on)
            {
                return onIsPast ? -1 : 0;
            }

            // On the start side: this reading becomes the inner side of the bracket so far, by
            // swapping the two buffers rather than copying one into the other.
            (scratch.Probe, scratch.Inside) = (scratch.Inside, scratch.Probe);
            scratch.InsideRead = true;
            return 1;
        }
    }

    private static double StopLandingStep(
        in PhaseState state,
        in PhaseDerivative derivative,
        in PhaseState candidate,
        double step,
        IElectrostaticField field,
        double chargeToMass,
        double timeSeconds,
        TrajectoryStopFunction? stopWhenNegative,
        ref long fieldEvaluations)
    {
        if (stopWhenNegative is null)
        {
            return double.PositiveInfinity;
        }

        var before = stopWhenNegative(in state);

        if (before <= 0.0 || stopWhenNegative(in candidate) > 0.0)
        {
            return double.PositiveInfinity;
        }

        return LandingStep(
            in state, in derivative, step, field, chargeToMass, new Delegated(stopWhenNegative, Math.Sign(before)), timeSeconds,
            ref fieldEvaluations);
    }

    // A recording plane, for a landing: on the side the step started while the measure is positive.
    private readonly struct Waypoint(PlaneCrossings crossings, int plane) : ILandingSurface
    {
        public int Side(in PhaseState state)
        {
            var value = crossings.Measure(plane, in state);
            return value == 0.0 ? 0 : value > 0.0 ? 1 : -1;
        }
    }

    /// <summary>
    /// The step at which the ion first reaches a recording plane it crosses over this step, and
    /// which plane; positive infinity where it crosses none.
    /// </summary>
    private static double CrossingLandingStep(
        in PhaseState state,
        in PhaseDerivative derivative,
        in PhaseState candidate,
        double step,
        IElectrostaticField field,
        double chargeToMass,
        double timeSeconds,
        PlaneCrossings? crossings,
        out int plane,
        ref long fieldEvaluations)
    {
        plane = -1;

        if (crossings is null || !crossings.Recording)
        {
            return double.PositiveInfinity;
        }

        var earliest = double.PositiveInfinity;

        for (var i = 0; i < crossings.Count; i++)
        {
            if (!(crossings.Measure(i, in state) > 0.0) || crossings.Measure(i, in candidate) > 0.0)
            {
                continue;
            }

            var at = LandingStep(
                in state, in derivative, step, field, chargeToMass, new Waypoint(crossings, i), timeSeconds,
                ref fieldEvaluations);

            if (at < earliest)
            {
                earliest = at;
                plane = i;
            }
        }

        return earliest;
    }

    /// <summary>
    /// Finds the step size at which a surface function crosses zero, by bisection
    /// on real Runge-Kutta steps.
    /// </summary>
    /// <remarks>
    /// Bisection rather than a secant method: each probe is a full step from the
    /// same starting state, so the landing carries the integrator's own accuracy
    /// rather than an interpolant's, and bisection cannot be defeated by the
    /// curvature near a turning point. It costs about fifty probes per landing,
    /// which against two landings per flight is not worth optimising.
    /// </remarks>
    private static double LandingStep<TSurface>(
        in PhaseState start,
        in PhaseDerivative startDerivative,
        double bracketingStep,
        IElectrostaticField field,
        double chargeToMass,
        TSurface surface,
        double timeSeconds,
        ref long fieldEvaluations)
        where TSurface : struct, ILandingSurface
    {
        var low = 0.0;
        var high = bracketingStep;

        for (var i = 0; i < 80; i++)
        {
            var mid = 0.5 * (low + high);

            if (mid <= low || mid >= high)
            {
                break;
            }

            DormandPrince54.Step(
                in start, in startDerivative, mid, field, chargeToMass,
                out var probe, out _, out _, out _, timeSeconds);
            fieldEvaluations += DormandPrince54.Evaluations(field);

            var side = surface.Side(in probe);

            if (side == 0)
            {
                return mid;
            }

            if (side > 0)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        return high;
    }

    /// <summary>Sets the clock onto a switch or the ceiling a landing step ended on, where the sum missed.</summary>
    /// <param name="time">The flight's clock, already advanced by the landing step.</param>
    /// <param name="onSwitch">Whether the landing step was the step cut to the switch.</param>
    /// <param name="switchAt">The switch, as the field reported it.</param>
    /// <param name="onCeiling">Whether the landing step was the step cut to the ceiling.</param>
    /// <param name="settings">The flight's settings.</param>
    /// <remarks>
    /// A surface reached exactly at the end of the step cut to a switch lands on the switch: the
    /// same step, so the same rule as the plain step - asked of the phase ending, and the clock set
    /// to the instant the field reported, so the next phase starts there and not an ulp short.
    /// </remarks>
    private static void Land(ref CompensatedSum time, bool onSwitch, double switchAt, bool onCeiling, IntegrationSettings settings)
    {
        if (onSwitch && time.Total != switchAt)
        {
            time.Restart(switchAt);
        }

        if (onCeiling && time.Total < settings.MaximumFlightTime)
        {
            time.Restart(settings.MaximumFlightTime);
        }
    }

    private static double InitialStep(
        IntegrationSettings settings, in PhaseDerivative derivative, double characteristicSpeed)
    {
        if (settings.InitialStep > 0.0)
        {
            return settings.InitialStep;
        }

        var acceleration = derivative.Acceleration.Length;

        // Field-free at the start: analytic drift will carry the ion to the first
        // boundary, so the guess only has to be harmless.
        var guess = acceleration > 0.0 && characteristicSpeed > 0.0
            ? 1e-3 * characteristicSpeed / acceleration
            : 1e-9;

        return Math.Min(guess, settings.MaximumStep);
    }

    /// <summary>
    /// The time to travel <paramref name="length"/> from speed <paramref name="speed"/> under
    /// acceleration <paramref name="acceleration"/>: L / v with no acceleration, sqrt(2L / a) from
    /// rest, and infinite with neither.
    /// </summary>
    private static double TravelStep(double speed, double acceleration, double length)
    {
        if (!(speed > 0.0) && !(acceleration > 0.0))
        {
            return double.PositiveInfinity;
        }

        return 2.0 * length / (speed + Math.Sqrt((speed * speed) + (2.0 * acceleration * length)));
    }

    private static double ApplyStepCaps(
        double step,
        IntegrationSettings settings,
        in PhaseState state,
        in PhaseDerivative derivative,
        double characteristicSpeed,
        double resolutionStep)
    {
        step = Math.Min(step, Math.Min(settings.MaximumStep, resolutionStep));

        if (settings.TurningPointStepFactor <= 0.0)
        {
            return step;
        }

        var acceleration = derivative.Acceleration.Length;

        if (acceleration <= 0.0)
        {
            return step;
        }

        // Only while decelerating. Accelerating away from a mirror is the
        // well-behaved half of the trajectory and does not need the cap.
        //
        // And only with a speed to scale it by. Released at rest at zero potential the
        // characteristic speed is zero, so the cap was zero and the first deceleration ended the
        // flight as an underflow; such a flight is capped per step by its resolution instead.
        if (Vec3.Dot(state.Velocity, derivative.Acceleration) >= 0.0 || !(characteristicSpeed > 0.0))
        {
            return step;
        }

        // Scaled by the larger of the launch's speed and the ion's own, now. The cap is for the
        // approach to a turning point, where the speed is falling toward zero; an ion moving
        // faster than it was launched is nowhere near one. A launch at a rounding-residue
        // potential in an analytic field has a launch speed of a fraction of a millimetre a
        // second and no resolution length to be judged at rest by, and scaled by that alone the
        // cap held it to femtosecond steps while it decelerated at kilometres a second - 4.8
        // million steps for a 5 us flight. Near a real turning point the ion's speed falls below
        // the launch's, so there the cap is what it always was.
        var speed = Math.Max(characteristicSpeed, state.Velocity.Length);

        return Math.Min(step, settings.TurningPointStepFactor * speed / acceleration);
    }

    private static bool TryAnalyticDrift(
        ref PhaseState state,
        ref CompensatedSum time,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction? stopWhenNegative,
        TrajectoryRecorder? recorder,
        Collisions.CollisionSampler? collisions,
        PlaneCrossings? crossings,
        ref double analyticDistance,
        out bool stopped)
    {
        stopped = false;

        var speed = state.Speed;

        if (speed <= 0.0)
        {
            return false;
        }

        var direction = state.Velocity / speed;
        var position = state.Position;
        var run = field.FieldFreeRunLength(in position, in direction);

        if (run <= DegenerateDriftDistance)
        {
            return false;
        }

        var remaining = settings.MaximumFlightTime - time.Total;

        // A scheduled collision bounds the drift as surely as the flight-time
        // ceiling does. Left out, an analytic advance jumps straight over it - and
        // this is the path a long field-free flight in a thin gas takes, which is
        // exactly the residual-gas case the hard-sphere model exists for.
        //
        // Bounding rather than disabling, because between two collisions the motion
        // really is a straight line: the analytic advance is not an approximation
        // that a gas invalidates, it is the exact solution over a shorter interval.
        if (collisions is not null && double.IsFinite(collisions.NextEventSeconds))
        {
            remaining = Math.Min(remaining, collisions.NextEventSeconds - time.Total);
        }

        if (remaining <= 0.0)
        {
            return false;
        }

        if (!double.IsPositiveInfinity(remaining))
        {
            run = Math.Min(run, remaining * speed);
        }

        if (double.IsPositiveInfinity(run))
        {
            if (stopWhenNegative is null)
            {
                // Field-free forever, no ceiling, and the stopping surface is not
                // yet armed. Integrating is always correct, only slower.
                return false;
            }

            // Unbounded field-free flight with no ceiling. Bracket against the
            // stopping surface instead.
            run = BracketUnboundedDrift(in state, in direction, speed, stopWhenNegative);
        }

        if (stopWhenNegative is not null)
        {
            var atEnd = Drift(in state, in direction, run);

            if (stopWhenNegative(in atEnd) <= 0.0)
            {
                // Straight-line motion, so the crossing distance can be found to
                // machine precision without a single field evaluation.
                run = BisectDrift(in state, in direction, run, stopWhenNegative);
                stopped = true;
            }
        }

        // A recording plane cuts the run as a stopping surface does, and the flight goes on from
        // it. Where a straight line meets a plane is arithmetic, so nothing is searched for. A
        // plane met exactly where the flight stops is not recorded: the flight ended there.
        var crossed = -1;

        if (crossings is not null)
        {
            var at = crossings.FirstAlong(in state, in direction, run, inclusive: !stopped, out crossed);

            if (crossed >= 0)
            {
                run = at;
                stopped = false;
            }
        }

        // Both ends of a straight segment, so a figure keeps its endpoints even
        // when the whole drift is a single advance.
        recorder?.Offer(time.Total, in state, force: true);

        state = Drift(in state, in direction, run);
        time.Add(run / speed);
        analyticDistance += run;

        recorder?.Offer(time.Total, in state, force: true);

        if (crossed >= 0)
        {
            crossings!.Land(crossed, time.Total, in state);
        }
        else
        {
            crossings?.Settle(in state);
        }

        return true;
    }

    private static PhaseState Drift(in PhaseState state, in Vec3 direction, double distance) =>
        new(state.Position + (direction * distance), state.Velocity);

    private static double BracketUnboundedDrift(
        in PhaseState state, in Vec3 direction, double speed, TrajectoryStopFunction stop)
    {
        // Grow geometrically until the surface is passed. Field-free and straight,
        // so this costs arithmetic only.
        var run = Math.Max(1.0, speed * 1e-9);

        for (var i = 0; i < 200; i++)
        {
            var probe = Drift(in state, in direction, run);

            if (stop(in probe) <= 0.0)
            {
                return run;
            }

            run *= 2.0;
        }

        return run;
    }

    private static double BisectDrift(
        in PhaseState state, in Vec3 direction, double upper, TrajectoryStopFunction stop)
    {
        var low = 0.0;
        var high = upper;

        // Straight-line geometry: 80 halvings takes the bracket to the last bit of
        // a double regardless of the starting span.
        for (var i = 0; i < 80; i++)
        {
            var mid = 0.5 * (low + high);

            if (mid <= low || mid >= high)
            {
                break;
            }

            var probe = Drift(in state, in direction, mid);

            if (stop(in probe) <= 0.0)
            {
                high = mid;
            }
            else
            {
                low = mid;
            }
        }

        return high;
    }

    private static double ErrorNorm(
        in PhaseState state,
        in PhaseState candidate,
        in Vec3 errorPosition,
        in Vec3 errorVelocity,
        IntegrationSettings settings)
    {
        var sum = 0.0;
        var atolX = settings.AbsolutePositionTolerance;
        var atolV = settings.AbsoluteVelocityTolerance;
        var rtol = settings.RelativeTolerance;

        sum += Component(errorPosition.X, state.Position.X, candidate.Position.X, atolX, rtol);
        sum += Component(errorPosition.Y, state.Position.Y, candidate.Position.Y, atolX, rtol);
        sum += Component(errorPosition.Z, state.Position.Z, candidate.Position.Z, atolX, rtol);
        sum += Component(errorVelocity.X, state.Velocity.X, candidate.Velocity.X, atolV, rtol);
        sum += Component(errorVelocity.Y, state.Velocity.Y, candidate.Velocity.Y, atolV, rtol);
        sum += Component(errorVelocity.Z, state.Velocity.Z, candidate.Velocity.Z, atolV, rtol);

        return Math.Sqrt(sum / 6.0);

        static double Component(double error, double before, double after, double absolute, double relative)
        {
            var scale = absolute + (relative * Math.Max(Math.Abs(before), Math.Abs(after)));
            var scaled = error / scale;
            return scaled * scaled;
        }
    }

    private static double TotalEnergy(
        in PhaseState state, IonSpecies species, IElectrostaticField field, ref long fieldEvaluations)
    {
        var position = state.Position;
        fieldEvaluations++;
        return (0.5 * species.MassSi * state.Velocity.LengthSquared)
            + (species.ChargeSi * field.PotentialAt(in position));
    }

    /// <summary>
    /// Takes the energy reference again after a collision, which changes the energy on purpose.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>ACC-4 measures the integrator, and between collisions the energy is conserved</b>, so
    /// that is where it is measured. Against the launch energy, every static-field flight in gas
    /// read a relative drift of order one - 10.8 for hard spheres and 2.5 for Langevin over 50 us
    /// at 1 Pa, against 2.8e-14 for the same ion in vacuum - and carried
    /// <c>ENERGY_DRIFT_EXCEEDS_BUDGET</c>, a non-suppressible violation that could not mean what it
    /// says. The maximum over all segments is kept, so one bad segment still shows.
    /// </para>
    /// <para>
    /// <b>The scale never shrinks.</b> It is the largest total energy the flight has had at a
    /// reference: a thermalised ion in a field can have a total energy passing near zero, and a
    /// drift relative to that would report the arithmetic of a small denominator, not the
    /// integrator. An ion released at rest at zero potential, which has no scale until something
    /// gives it one, is measured from its first collision on rather than not at all.
    /// </para>
    /// </remarks>
    internal static void RebaseEnergy(
        in PhaseState state,
        IonSpecies species,
        IElectrostaticField field,
        ref double initialEnergy,
        ref double energyScale,
        ref double maximumDrift,
        ref long fieldEvaluations)
    {
        // A driven field does work deliberately, so there is no conserved energy to track at all.
        if (field is ITimeVaryingField)
        {
            return;
        }

        initialEnergy = TotalEnergy(in state, species, field, ref fieldEvaluations);
        energyScale = Math.Max(energyScale, Math.Abs(initialEnergy));

        if (double.IsNaN(maximumDrift) && energyScale > 0.0)
        {
            maximumDrift = 0.0;
        }
    }

    /// <summary>
    /// Tracks the energy-conservation diagnostic, where there is one to track.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ACC-4 uses energy drift as a cheap check that the integrator is behaving,
    /// and it has caught real bugs. It rests entirely on the field being static:
    /// a conservative field does no net work, so any change in total energy is
    /// the integrator's error and nothing else.
    /// </para>
    /// <para>
    /// A driven field does work on the ion, deliberately and continuously - that
    /// is what it is for. There is no conserved quantity to compare against, so
    /// the drift is reported as not-a-number rather than as a large number.
    /// Reporting the change against the t = 0 potential would produce a figure
    /// that looks like a diagnostic, moves when the physics moves, and means
    /// nothing.
    /// </para>
    /// <para>
    /// What replaces it for RF is refinement: <c>FlightTimeStudy</c> integrates at
    /// three tolerances and reports the observed order, which tests the same thing
    /// without needing an invariant.
    /// </para>
    /// </remarks>
    internal static void TrackEnergyDrift(
        in PhaseState state,
        IonSpecies species,
        IElectrostaticField field,
        double initialEnergy,
        double energyScale,
        ref double maximumDrift,
        ref long fieldEvaluations)
    {
        if (field is ITimeVaryingField)
        {
            maximumDrift = double.NaN;
            return;
        }

        if (energyScale <= 0.0)
        {
            return;
        }

        var energy = TotalEnergy(in state, species, field, ref fieldEvaluations);
        var drift = Math.Abs(energy - initialEnergy) / energyScale;

        if (drift > maximumDrift)
        {
            maximumDrift = drift;
        }
    }
}
