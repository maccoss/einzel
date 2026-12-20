using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Transport.Integration;

namespace Einzel.Transport.Interaction;

/// <summary>What became of one macroparticle in a packet.</summary>
/// <param name="Outcome">How its flight ended.</param>
/// <param name="FlightTimeSeconds">When, if it reached the stopping surface.</param>
/// <param name="FinalState">Where it was and where it was going when it stopped.</param>
/// <param name="StruckSurface">Which electrode absorbed it, if one did.</param>
public readonly record struct PacketMember(
    TrajectoryOutcome Outcome,
    double FlightTimeSeconds,
    PhaseState FinalState,
    string? StruckSurface);

/// <summary>What a self-consistent packet flight produced.</summary>
/// <param name="Members">One entry per macroparticle, in launch order.</param>
/// <param name="Steps">Steps the whole packet took.</param>
/// <param name="RejectedSteps">Steps the error controller threw away.</param>
/// <param name="MaximumInteractionImbalance">
/// The largest relative imbalance of the mutual force, over every stage of every
/// step. Zero when the ions were flown independently. With image charges
/// (<see cref="ImageChargeField"/>) it includes the image force, which the electrodes balance
/// and the packet does not, so it is not small and is not a check of anything.
/// </param>
/// <remarks>
/// <b>On the imbalance, and on the invariant it is not.</b> Newton's third law
/// makes the mutual accelerations sum to zero, so this is a running check that the
/// pairwise sum stayed balanced for the whole flight - including as members are
/// absorbed and drop out of it, which is where an indexing error would show.
/// <para>
/// It is deliberately <em>not</em> the packet's total momentum. That is conserved
/// only in free flight with nothing absorbed: an applied field is an external
/// force and a detector removes momentum along with the ion carrying it, so a
/// momentum drift measured across a real flight is dominated by two effects that
/// are not errors. Asserting on it would have been asserting that mirrors do not
/// reflect.
/// </para>
/// </remarks>
public sealed record PacketResult(
    IReadOnlyList<PacketMember> Members,
    int Steps,
    int RejectedSteps,
    double MaximumInteractionImbalance)
{
    /// <summary>
    /// Real collisions applied across the packet, summed over every macroparticle;
    /// zero for a flight in vacuum.
    /// </summary>
    public int Collisions { get; init; }
}

/// <summary>
/// Advances a whole packet together, so the ions can push on each other.
/// </summary>
/// <remarks>
/// <para>
/// The engine's ordinary loop flies one ion to its detector, then the next. That
/// is exactly right when the ions do not interact and structurally incapable of
/// space charge when they do: ion 1 has already landed before ion 2 is launched,
/// so there is no instant at which both exist. Modeling the mutual force means
/// inverting the loop — advance every ion one step, recompute their shared field,
/// repeat — which is what this does and why it is a separate integrator rather
/// than a flag on the existing one.
/// </para>
/// <para>
/// <b>Written beside the single-ion path, not by generalizing it.</b>
/// <see cref="TrajectoryIntegrator"/> carries every validated number in this
/// engine, and refactoring a numerical core known to be right in order to add a
/// case next to it is how those numbers get quietly lost. The same choice was made
/// for the three-dimensional solver, for the same reason.
/// </para>
/// <para>
/// <b>The step is shared, and it has to be.</b> An adaptive controller per ion
/// would have each of them at a different instant, and a mutual force computed
/// between ions at different times is not a force between anything. So the error
/// norm is the worst over the packet and every macroparticle takes the same step —
/// which costs accuracy on the easy ions and is the price of the interaction being
/// meaningful at all.
/// </para>
/// <para>
/// <b>Dormand-Prince, with the interaction evaluated at every stage.</b> The seven
/// stages sample the field at seven different states, and the mutual part of that
/// field depends on where the <em>other</em> ions are at that same stage. Freezing
/// the interaction across a step and only refreshing it between steps is the
/// cheaper thing and it drops the method to first order in the part that matters,
/// so the stages are evaluated over the whole packet at once.
/// </para>
/// </remarks>
public static class PacketIntegrator
{
    /// <summary>
    /// Below this many macroparticles the applied-field loop runs serially whatever it
    /// costs, because starting a parallel loop over a handful of items cannot pay.
    /// </summary>
    private const int MinimumParallelMembers = 16;

    /// <summary>
    /// A first stage slower than this is worth spreading across cores. Starting a parallel
    /// loop costs some tens of microseconds, so the threshold is several times that: a
    /// solved volume is far above it and an analytic formula far below.
    /// </summary>
    private const double ParallelStageSeconds = 150e-6;

    // How far on the flight side of the stop surface a straight-line landing may be left, as
    // a fraction of the surface's change over the step, before the crossing is looked for
    // again. A landing on one plane is on it to a rounding, sixteen digits; this is nine.
    private const double LandingSlack = 1e-9;

    /// <summary>Flies a packet, with the ions pushing on each other.</summary>
    /// <param name="launch">Starting state of each macroparticle.</param>
    /// <param name="species">The ion's mass and charge.</param>
    /// <param name="field">The applied field.</param>
    /// <param name="interaction">The mutual force, or null to fly them independently.</param>
    /// <param name="settings">Tolerances and ceilings.</param>
    /// <param name="stopWhenNegative">The stopping surface.</param>
    /// <param name="collisions">
    /// One gas sampler per macroparticle, or null for a flight in vacuum. Each
    /// macroparticle collides on its own schedule; what is shared is the step, which
    /// is cut to land on whichever collision comes next across the packet.
    /// </param>
    /// <returns>What became of each macroparticle.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="launch"/> is empty, or <paramref name="collisions"/> does not
    /// have one sampler per macroparticle.
    /// </exception>
    /// <remarks>
    /// <para>
    /// A collision is an instant, so it lands the way it lands on a single
    /// trajectory: the time is known and the step is cut to it. With a packet the
    /// cut is to the earliest scheduled collision of any active member, so a dense
    /// gas costs steps in proportion to the packet's total collision rate. That is
    /// the honest price of a shared step; the alternative - applying each collision
    /// at the end of whatever step contained it - would put every scattered velocity
    /// a fraction of a step from where it happened, and the mutual force that this
    /// integrator exists to compute is evaluated at those positions.
    /// </para>
    /// <para>
    /// A macroparticle standing for many ions scatters them all together. The
    /// kinematics are those of one ion against one neutral, so the velocity
    /// distribution the packet relaxes to is the ion's, sampled at as many points as
    /// there are macroparticles rather than as there are ions. The drag and the
    /// diffusion are right; the fluctuations are those of the smaller sample.
    /// </para>
    /// </remarks>
    public static PacketResult Fly(
        IReadOnlyList<PhaseState> launch,
        IonSpecies species,
        IElectrostaticField field,
        ISelfField? interaction,
        IntegrationSettings settings,
        TrajectoryStopFunction stopWhenNegative,
        IReadOnlyList<Collisions.CollisionSampler>? collisions = null)
    {
        ArgumentNullException.ThrowIfNull(launch);

        var members = new IonSpecies[launch.Count];
        Array.Fill(members, species);

        return Fly(launch, members, field, interaction, settings, stopWhenNegative, collisions);
    }

    /// <summary>Flies a packet of several species, with the ions pushing on each other.</summary>
    /// <param name="launch">Starting state of each macroparticle.</param>
    /// <param name="species">The mass and charge of each macroparticle's ion, in the same order.</param>
    /// <param name="field">The applied field.</param>
    /// <param name="interaction">
    /// The mutual force, or null to fly them independently. It has to know the species too:
    /// one built for a packet of one mass gives every member that mass.
    /// </param>
    /// <param name="settings">Tolerances and ceilings.</param>
    /// <param name="stopWhenNegative">The stopping surface.</param>
    /// <param name="collisions">One gas sampler per macroparticle, or null for a flight in vacuum.</param>
    /// <returns>What became of each macroparticle, in the order launched.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="launch"/> is empty, or <paramref name="species"/> or
    /// <paramref name="collisions"/> does not have one entry per macroparticle.
    /// </exception>
    /// <remarks>
    /// The same loop as a packet of one species, which calls this: what differs between the
    /// members is the one ratio the applied field acts through, and a packet whose members are
    /// all alike computes exactly what it did when that ratio was a single number.
    /// </remarks>
    public static PacketResult Fly(
        IReadOnlyList<PhaseState> launch,
        IReadOnlyList<IonSpecies> species,
        IElectrostaticField field,
        ISelfField? interaction,
        IntegrationSettings settings,
        TrajectoryStopFunction stopWhenNegative,
        IReadOnlyList<Collisions.CollisionSampler>? collisions = null)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(species);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(stopWhenNegative);

        if (launch.Count == 0)
        {
            throw new ArgumentException("a packet needs at least one macroparticle", nameof(launch));
        }

        if (species.Count != launch.Count)
        {
            throw new ArgumentException(
                $"a packet of {launch.Count} needs the species of each macroparticle, not {species.Count}",
                nameof(species));
        }

        if (collisions is not null && collisions.Count != launch.Count)
        {
            throw new ArgumentException(
                $"a packet of {launch.Count} needs one gas sampler per macroparticle, not {collisions.Count}",
                nameof(collisions));
        }

        var count = launch.Count;
        var chargeToMass = new double[count];

        for (var k = 0; k < count; k++)
        {
            chargeToMass[k] = species[k].ChargeSi / species[k].MassSi;
        }

        var bounded = field as IConductorBounded;
        var driven = field as ITimeVaryingField;

        // THE MAGNETIC HALF OF THE LORENTZ FORCE, q v x B, carried over from the single-ion path
        // rather than written again: every stage's derivative is DormandPrince54.Derivative, the
        // function that path steps with, so the cross product, its sign and the one
        // multiplication by q/m are the same code. What this integrator adds is what a stage
        // needs to be told (which side of each magnet face its step started on, per member) and
        // the two step limits a magnet brings (a twentieth of a cyclotron turn where a member is
        // in B, and stopping short of the first member to reach a magnet face). Without a magnet
        // none of it is computed and every call below is the one it was.
        var magnetic = field as Einzel.Fields.Magnetic.IMagneticField;
        var sides = magnetic is null ? null : new Vec3[count];
        var faceCount = magnetic?.MagneticDiscontinuityMembers ?? 0;
        var turnsPerCoulombTesla = new double[count];

        for (var k = 0; k < count; k++)
        {
            turnsPerCoulombTesla[k] = species[k].MassSi > 0.0 && species[k].ChargeSi != 0.0
                ? Math.Abs(species[k].ChargeSi) / (2.0 * Math.PI * species[k].MassSi)
                : 0.0;
        }

        // A magnet turns a packet as it turns the beam: a bunch that was long along x is long
        // along y a quarter turn later, with the same RMS radius. A self-field that holds its
        // answer between refreshes is told, so it refreshes on the packet's orientation as well.
        if (magnetic is not null)
        {
            interaction?.FollowOrientation();
        }

        var state = new PhaseState[count];
        var active = new bool[count];
        var outcome = new TrajectoryOutcome[count];
        var flightTime = new double[count];
        var struck = new string?[count];

        for (var k = 0; k < count; k++)
        {
            state[k] = launch[k];
            active[k] = true;
            outcome[k] = TrajectoryOutcome.MaximumFlightTimeReached;
        }

        var time = 0.0;
        var steps = 0;
        var rejected = 0;
        var imbalance = 0.0;
        var collided = 0;

        if (collisions is not null)
        {
            for (var k = 0; k < count; k++)
            {
                collisions[k].Start(0.0, state[k].Velocity.Length);
            }
        }

        // The applied field's own resolution caps the step for the same reason it
        // does on a single trajectory: a gridded field cannot be sampled coarser
        // than it is stored, however smooth the answer looks.
        var resolutionCap = field.ResolutionLength > 0.0
            ? field.ResolutionLength / Math.Max(SpeedScale(state), double.Epsilon)
            : double.PositiveInfinity;

        // A step may not outrun the drive, for the reason the single-ion path gives and with
        // its number: an embedded error estimate compares two solutions of the field it was
        // shown, and a step whose every stage lands on the same phase of the cycle was shown a
        // constant one. Infinite for a field that is not driven, and min(x, +inf) leaves every
        // static packet's steps exactly as they were.
        var periodCap = driven is not null
            ? driven.ShortestPeriodSeconds / TrajectoryIntegrator.StepsPerRfPeriod
            : double.PositiveInfinity;

        var scratch = new Vec3[count];
        var trial = new PhaseState[count];
        var derivative = new PhaseDerivative[count];
        var work = new Workspace(count, derivative);

        // Time the first stage and decide from it whether to use the machine. A tricubic
        // gather over a solved volume costs a thousand times an analytic formula, so the
        // member count alone cannot say whether spreading the loop across cores pays for
        // the twenty microseconds or so it costs to start one.
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        StartDerivatives(
            state, active, field, magnetic, sides, chargeToMass, interaction, time, scratch, work.Positions,
            derivative, parallel: false, ref imbalance);
        var stageSeconds = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;

        work.Parallel = settings.Members switch
        {
            PacketParallelism.Serial => false,
            PacketParallelism.Parallel => Environment.ProcessorCount > 1,
            _ => count >= MinimumParallelMembers
                && Environment.ProcessorCount > 1
                && stageSeconds > ParallelStageSeconds,
        };

        var step = Math.Min(
            Math.Min(InitialStep(settings, derivative, state), resolutionCap), settings.MaximumStep);

        var underflowed = false;

        while (AnyActive(active) && time < settings.MaximumFlightTime && steps < settings.MaximumSteps)
        {
            // What the field allows a step to span, whatever the error estimate says: its
            // resolution at the launch speed, a twentieth of its drive, and one resolution length
            // at the speed and acceleration the packet has now.
            var fieldLimit = Math.Min(
                Math.Min(resolutionCap, periodCap), ToCrossOneResolutionLength(state, derivative, active, field));

            // And what the self-field allows, where it holds something a step may outrun.
            // Infinite for the pairwise sum and the packet's own grid, so their steps are the
            // steps they were.
            if (interaction is not null && interaction.TravelLimit is var travel && travel < double.PositiveInfinity)
            {
                fieldLimit = Math.Min(fieldLimit, ToCross(state, derivative, active, travel));
            }

            // A twentieth of a cyclotron turn, for the member in the strongest B: the single-ion
            // path's cap and its number, for its reason - an error estimate comparing two
            // solutions that both cut the chord. Part of what the field allows, so a turn faster
            // than twenty smallest steps is an underflow here as there.
            if (magnetic is not null)
            {
                fieldLimit = Math.Min(
                    fieldLimit, TwentiethOfTheFastestTurn(state, active, magnetic, sides!, turnsPerCoulombTesla));
            }

            step = Math.Min(step, Math.Min(fieldLimit, settings.MaximumFlightTime - time));
            step = Math.Min(step, ToNearestDiscontinuity(state, active, field));

            if (magnetic is not null)
            {
                step = Math.Min(step, ToNearestMagnetFace(state, derivative, active, magnetic, sides!));
            }

            // A sequencer switches state at known times, as on a single trajectory: the shared
            // step is cut to land on the switch rather than span it. A step across one samples
            // two fields as one, and the error estimate refuses it again and again, each time
            // shorter, until the step reaches the smallest and is accepted across the jump.
            var switchAt = driven?.NextSwitchAfter(time) ?? double.PositiveInfinity;

            // A step that would end a billionth of its own length short of the switch is the
            // step to the switch. Left as it is, it ends beside a jump without being told so, and
            // the sliver after it is a step of its own: a drive whose edges fall on the steps'
            // own cadence - a twentieth of a period at a time, from an edge - did that at every edge.
            if (double.IsFinite(switchAt) && switchAt - time <= step * (1.0 + 1e-9))
            {
                step = switchAt - time;
            }

            if (collisions is not null)
            {
                // The earliest collision of any active member is the next event the
                // packet has to land on. One closer than the integrator can resolve is
                // applied here rather than stepped to, so a dense gas presents as a
                // physical rate and not as step-size underflow.
                var toEvent = ToNextCollision(collisions, active, time);

                if (toEvent < settings.MinimumStep)
                {
                    collided += ApplyDueCollisions(collisions, state, active, time, settings.MinimumStep);
                    StartDerivatives(
                        state, active, field, magnetic, sides, chargeToMass, interaction, time, scratch,
                        work.Positions, derivative, work.Parallel, ref imbalance);
                    continue;
                }

                step = Math.Min(step, toEvent);
            }

            // Structural, as on a single trajectory: the step whose length is the cut to the switch,
            // compared with the very expression it was cut to. A collision closer than the switch
            // cut it again, and that step ends where nothing changes.
            var endsOnSwitch = double.IsFinite(switchAt) && step == switchAt - time;
            var endsOnCeiling = step == settings.MaximumFlightTime - time;

            // A FIELD THAT ASKS FOR LESS THAN THE SMALLEST STEP. The error controller's own shrink
            // is floored at the smallest step, but the caps above are not: a drive faster than
            // twenty smallest steps a period, or a resolution length crossed in less than one,
            // asks for a step the settings say cannot be taken. The single-ion path reports
            // StepSizeUnderflow there before it steps; this stepped on below the floor with an
            // ordinary outcome. Decided from the field's limit and not from the error norm, which
            // can be well inside tolerance on a step the field says is too long to trust - that
            // is the whole reason the caps exist. A sliver cut to a switch or to the ceiling is
            // exempt, as it is below.
            if (fieldLimit < settings.MinimumStep && !(endsOnSwitch || endsOnCeiling))
            {
                underflowed = true;
                break;
            }

            var error = Advance(
                state, active, derivative, step, field, sides, chargeToMass, interaction, time,
                endsOnSwitch ? switchAt : double.NaN,
                scratch, trial, work, out var trialDerivative, ref imbalance);

            var norm = ErrorNorm(error, trial, active, settings);

            // Asked as "not within tolerance" rather than "norm > 1.0", which is false for NaN: a
            // step through a field that is not a number was accepted and the packet's clock became
            // NaN, as on the single-ion path (NonFiniteFlightTests). Shrunk by the most the
            // controller allows, it reaches the smallest step and stops below.
            if (!(norm <= 1.0) && step > settings.MinimumStep)
            {
                rejected++;
                step = Math.Max(
                    settings.MinimumStep,
                    step * (double.IsFinite(norm) ? Math.Max(0.2, 0.9 * Math.Pow(norm, -0.2)) : 0.2));
                continue;
            }

            // THE SMALLEST STEP, AND STILL ABOVE TOLERANCE. There is nothing shorter to try, and
            // taking this one would carry the packet on with an error nobody bounded and an
            // ordinary outcome at the end of it - which is what this did, where a single
            // trajectory reports StepSizeUnderflow. The step is shared, so the packet stops as
            // one: every member still in flight is where it was when the controller gave up.
            //
            // Not a step that is short only because it was cut to a switch or to the ceiling
            // closer than the smallest step. The single-ion path reaches those without a step at
            // all; here the sliver is stepped, and the members move by less than the smallest
            // step's worth across it whatever its error estimate says.
            // The sliver is exempt for an error it cannot reduce, not for one that is not a number:
            // a step through a field that is not a number moves the members by NaN however short
            // it is, and exempting it ended the packet as a completed flight at NaN.
            if (!(norm <= 1.0)
                && !((endsOnSwitch || endsOnCeiling) && step < settings.MinimumStep && double.IsFinite(norm)))
            {
                underflowed = true;
                break;
            }

            // HOW FAR THE STEP ACTUALLY WENT. The travel cap is a prediction from the speed and
            // the acceleration at the step's start, and it is blind to an acceleration that
            // starts at zero: a member at rest in a field ramping up from nothing has neither,
            // the cap is infinite, and the error estimate - exact for a field linear in time -
            // accepts a step across dozens of resolution lengths, with no stage between the
            // electrodes it passed. So the step is measured after it is taken, and one that
            // carried a member more than twice the length the cap allows is refused and shrunk to
            // what it should have been. Twice, not once: a cap-limited step whose acceleration
            // grew a little over the step goes slightly past one length, and refusing that would
            // only spend steps; what this catches is the step the prediction had no basis for.
            if (step > settings.MinimumStep
                && FarthestTravel(state, trial, active, field) is var traveled
                && traveled > MaximumTravelLengths * field.ResolutionLength)
            {
                rejected++;
                step = Math.Max(settings.MinimumStep, step * 0.9 * field.ResolutionLength / traveled);
                continue;
            }

            // DID THE STEP CARRY A MEMBER THROUGH A MAGNET'S FACE. The cap that stops a step short
            // of a face is a prediction too, from the speed and the acceleration at the step's
            // start, and for the same member the travel cap is blind to - at rest in a field that
            // is ramping up from nothing - it predicts no arrival at all. Every stage of that step
            // took B from the side it started on, so a member carried into a magnet has felt none
            // of it, and one carried clean through a thin magnet never will. So each magnet's
            // surface is asked on which side each member started and ended, one magnet at a time
            // (two crossed together cancel in a product of signs), the straight line a member
            // that started outside every magnet took is asked whether it met one, and a step that
            // put a member across a face it did not start on is refused and cut to end short of
            // the crossing; the caps then have a speed to work with. A member within a picometer
            // of a face is stepping through it, as it is meant to.
            if (faceCount > 0 && step > settings.MinimumStep
                && FirstFaceCrossed(state, trial, active, magnetic!, faceCount) is var crossedAt
                && crossedAt < 1.0)
            {
                rejected++;
                step = Math.Max(settings.MinimumStep, step * Math.Max(0.1, 0.9 * crossedAt));
                continue;
            }

            // ON THE SWITCH, EXACTLY, and on the ceiling: the step was the difference, but the sum
            // need not give the instant back to the bit. A clock an ulp short of a switch is
            // asked for the same switch next, and the derivatives below would be built from the
            // phase that has ended. Only where the sum missed, so every packet that never needed
            // this is bit-identical. Decided before the members are, so one that strikes or stops
            // at the step's end records the same instant as one still in flight.
            var stepEnd = time + step;

            if (endsOnSwitch && stepEnd != switchAt)
            {
                stepEnd = switchAt;
            }

            if (endsOnCeiling && stepEnd < settings.MaximumFlightTime)
            {
                stepEnd = settings.MaximumFlightTime;
            }

            // Landing on the stopping surface: each macroparticle crosses at its
            // own instant inside the step, so the crossing is bracketed per ion
            // rather than for the packet. What is shared is the step, not the exit.
            for (var k = 0; k < count; k++)
            {
                if (!active[k])
                {
                    continue;
                }

                var before = stopWhenNegative(in state[k]);
                var after = stopWhenNegative(in trial[k]);

                if (before > 0.0 && after <= 0.0 && magnetic is not null
                    && magnetic.MagneticFieldAt(state[k].Position, in sides![k]).LengthSquared > 0.0)
                {
                    // IN A MAGNET THE PATH BETWEEN TWO STEPS IS AN ARC, and the straight-line
                    // landing below puts the member on the chord: a sagitta short, r (dtheta)^2 / 8,
                    // which at four hundred steps a turn is thirty parts in a million of the
                    // radius and a part in 1e5 of the flight time. So the crossing is looked for
                    // along the cubic through both ends of the step with the velocity and the
                    // acceleration each end already has (fourth order in the step), by bisection
                    // on the stop surface's sign, as a detector of several planes is. Only for a
                    // member this step turned - one in a magnetic field - so every other packet,
                    // and a member outside a magnet or in one with no flux density, lands where
                    // it did.
                    var low = 0.0;
                    var high = 1.0;

                    for (var halving = 0; halving < 64; halving++)
                    {
                        var middle = 0.5 * (low + high);

                        if (middle <= low || middle >= high)
                        {
                            break;
                        }

                        var probe = AlongTheStep(
                            in state[k], in derivative[k], in trial[k], in trialDerivative[k], step, middle);

                        if (stopWhenNegative(in probe) <= 0.0)
                        {
                            high = middle;
                        }
                        else
                        {
                            low = middle;
                        }
                    }

                    active[k] = false;
                    outcome[k] = TrajectoryOutcome.StopConditionMet;
                    flightTime[k] = high >= 1.0 ? stepEnd : time + (high * step);
                    state[k] = high >= 1.0
                        ? trial[k]
                        : AlongTheStep(in state[k], in derivative[k], in trial[k], in trialDerivative[k], step, high);
                    continue;
                }

                if (before > 0.0 && after <= 0.0)
                {
                    var fraction = before / (before - after);
                    var landed = Interpolate(state[k], trial[k], fraction);

                    // Exact for one plane: its distance is linear along the chord. A detector
                    // of several planes stops on the least of their distances, which bends
                    // where the nearest plane changes within the step, and the straight-line
                    // estimate then lands short of the plane crossed. Asked, and where the
                    // landing is still clearly on the flight side the crossing is bisected
                    // for along the same chord. One plane never takes this branch - its
                    // landing is on the plane to a rounding - so its numbers are unchanged.
                    if (fraction < 1.0 && stopWhenNegative(in landed) > LandingSlack * (before - after))
                    {
                        var low = fraction;
                        var high = 1.0;

                        for (var halving = 0; halving < 64; halving++)
                        {
                            var middle = 0.5 * (low + high);

                            if (middle <= low || middle >= high)
                            {
                                break;
                            }

                            var probe = Interpolate(state[k], trial[k], middle);

                            if (stopWhenNegative(in probe) <= 0.0)
                            {
                                high = middle;
                            }
                            else
                            {
                                low = middle;
                            }
                        }

                        fraction = high;
                        landed = Interpolate(state[k], trial[k], fraction);
                    }

                    active[k] = false;
                    outcome[k] = TrajectoryOutcome.StopConditionMet;
                    flightTime[k] = fraction >= 1.0 ? stepEnd : time + (fraction * step);
                    state[k] = landed;
                    continue;
                }

                if (bounded is not null && bounded.SignedDistanceToConductor(trial[k].Position) < 0.0)
                {
                    active[k] = false;
                    outcome[k] = TrajectoryOutcome.StruckElectrode;
                    flightTime[k] = stepEnd;
                    state[k] = trial[k];
                    struck[k] = bounded.ConductorAt(trial[k].Position);
                    continue;
                }

                state[k] = trial[k];
                derivative[k] = trialDerivative[k];
            }

            time = stepEnd;
            steps++;
            var taken = step;

            if (collisions is not null)
            {
                // The step was cut to land on the earliest collision, so whichever
                // members are due scatter now, at the positions they have actually
                // reached, before the derivatives are rebuilt from the new velocities.
                collided += ApplyDueCollisions(collisions, state, active, time, settings.MinimumStep);
            }

            step = Math.Min(
                Math.Min(resolutionCap, settings.MaximumStep),
                step * Math.Clamp(0.9 * Math.Pow(Math.Max(norm, 1e-10), -0.2), 0.2, 5.0));

            // A self-field that holds something between evaluations renews it here, between
            // steps, so the stages of one step read one field. Nothing for the pairwise sum
            // and for the packet's own grid.
            if (interaction is not null)
            {
                for (var k = 0; k < count; k++)
                {
                    work.Positions[k] = state[k].Position;
                }

                interaction.StepTaken(work.Positions, active);
            }

            // Every macroparticle that left took its charge with it, so the
            // interaction has changed and the derivatives are stale.
            StartDerivatives(
                state, active, field, magnetic, sides, chargeToMass, interaction, time, scratch, work.Positions,
                derivative, work.Parallel, ref imbalance);

            // A step cut to a switch closer than the smallest step says nothing about the scale of
            // the phase starting there, and growing from it - five-fold a step - would take dozens
            // of steps to reach that scale again. The new phase starts from a proposal of its own,
            // as a flight does and as the single-ion path does at such a switch.
            if (endsOnSwitch && taken < settings.MinimumStep)
            {
                step = Math.Min(
                    Math.Min(InitialStep(settings, derivative, state), resolutionCap), settings.MaximumStep);
            }
        }

        var members = new PacketMember[count];

        for (var k = 0; k < count; k++)
        {
            if (active[k])
            {
                outcome[k] = underflowed
                    ? TrajectoryOutcome.StepSizeUnderflow
                    : steps >= settings.MaximumSteps
                        ? TrajectoryOutcome.MaximumStepsExceeded
                        : TrajectoryOutcome.MaximumFlightTimeReached;

                flightTime[k] = time;
            }

            members[k] = new PacketMember(outcome[k], flightTime[k], state[k], struck[k]);
        }

        return new PacketResult(members, steps, rejected, imbalance) { Collisions = collided };
    }

    /// <summary>Seconds from now to the earliest scheduled collision of any active member.</summary>
    private static double ToNextCollision(
        IReadOnlyList<Collisions.CollisionSampler> collisions, bool[] active, double time)
    {
        var earliest = double.PositiveInfinity;

        for (var k = 0; k < active.Length; k++)
        {
            if (active[k] && collisions[k].NextEventSeconds < earliest)
            {
                earliest = collisions[k].NextEventSeconds;
            }
        }

        return earliest - time;
    }

    /// <summary>
    /// Scatters every active member whose collision is due at this instant, and
    /// returns how many actually scattered.
    /// </summary>
    /// <remarks>
    /// Due means within half a minimum step of now: the step was cut to the event's
    /// own time, so the two agree to rounding, and a tolerance of one ulp would let
    /// an event fall between two steps and be landed on again next time round with
    /// the packet a step further along.
    /// </remarks>
    private static int ApplyDueCollisions(
        IReadOnlyList<Collisions.CollisionSampler> collisions,
        PhaseState[] state,
        bool[] active,
        double time,
        double minimumStep)
    {
        var scattered = 0;
        var horizon = time + (0.5 * minimumStep);

        for (var k = 0; k < active.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var sampler = collisions[k];

            while (sampler.NextEventSeconds <= horizon)
            {
                var velocity = state[k].Velocity;
                var position = state[k].Position;

                if (sampler.Collide(time, in position, ref velocity))
                {
                    state[k] = new PhaseState(position, velocity);
                    scattered++;
                }
            }
        }

        return scattered;
    }

    /// <summary>
    /// Every buffer a step needs, allocated once for a flight.
    /// </summary>
    /// <remarks>
    /// CMP-1 asks that the inner loop allocate nothing, so that a garbage collection
    /// cannot interrupt a run. This one allocated twenty-two arrays per step - six stage
    /// derivatives, a staged state, an error vector, a position copy per stage, and the
    /// weight lists each stage was called with - which for a packet of a few hundred over
    /// a few hundred thousand steps is a great deal of garbage for no reason.
    /// <para>
    /// The stage weight lists are constant, not merely poolable: which derivative buffer
    /// each Runge-Kutta stage reads is fixed by the tableau, and the buffers themselves
    /// are stable across steps, so the lists are built once here and never rebuilt.
    /// </para>
    /// </remarks>
    private sealed class Workspace
    {
        public Workspace(int count, PhaseDerivative[] k1)
        {
            K2 = new PhaseDerivative[count];
            K3 = new PhaseDerivative[count];
            K4 = new PhaseDerivative[count];
            K5 = new PhaseDerivative[count];
            K6 = new PhaseDerivative[count];
            K7 = new PhaseDerivative[count];
            Staged = new PhaseState[count];
            Error = new Vec3[2 * count];
            Positions = new Vec3[count];

            Terms2 = [(DormandPrince54.A21, k1)];
            Terms3 = [(DormandPrince54.A31, k1), (DormandPrince54.A32, K2)];
            Terms4 = [(DormandPrince54.A41, k1), (DormandPrince54.A42, K2), (DormandPrince54.A43, K3)];
            Terms5 = [(DormandPrince54.A51, k1), (DormandPrince54.A52, K2), (DormandPrince54.A53, K3), (DormandPrince54.A54, K4)];
            Terms6 = [(DormandPrince54.A61, k1), (DormandPrince54.A62, K2), (DormandPrince54.A63, K3), (DormandPrince54.A64, K4), (DormandPrince54.A65, K5)];
            TermsResult = [(DormandPrince54.B1, k1), (DormandPrince54.B3, K3), (DormandPrince54.B4, K4), (DormandPrince54.B5, K5), (DormandPrince54.B6, K6)];
            TermsError =
            [
                (DormandPrince54.E1, k1), (DormandPrince54.E3, K3), (DormandPrince54.E4, K4),
                (DormandPrince54.E5, K5), (DormandPrince54.E6, K6), (DormandPrince54.E7, K7),
            ];
        }

        public PhaseDerivative[] K2 { get; }

        public PhaseDerivative[] K3 { get; }

        public PhaseDerivative[] K4 { get; }

        public PhaseDerivative[] K5 { get; }

        public PhaseDerivative[] K6 { get; }

        public PhaseDerivative[] K7 { get; }

        public PhaseState[] Staged { get; }

        public Vec3[] Error { get; }

        public Vec3[] Positions { get; }

        /// <summary>
        /// Whether the applied-field evaluations are spread across cores. Set once, from a
        /// measurement of the first stage rather than from the member count: what decides
        /// it is members times cost-per-sample, and only one of those is known in advance.
        /// </summary>
        public bool Parallel { get; set; }

        public (double Weight, PhaseDerivative[] Derivative)[] Terms2 { get; }

        public (double Weight, PhaseDerivative[] Derivative)[] Terms3 { get; }

        public (double Weight, PhaseDerivative[] Derivative)[] Terms4 { get; }

        public (double Weight, PhaseDerivative[] Derivative)[] Terms5 { get; }

        public (double Weight, PhaseDerivative[] Derivative)[] Terms6 { get; }

        public (double Weight, PhaseDerivative[] Derivative)[] TermsResult { get; }

        public (double Weight, PhaseDerivative[] Derivative)[] TermsError { get; }
    }

    /// <summary>One Dormand-Prince step over the whole packet.</summary>
    /// <remarks>
    /// The tableau is the same one <see cref="TrajectoryIntegrator"/> uses, applied
    /// a stage at a time across the packet instead of a step at a time down one
    /// trajectory. Written out here rather than shared, because the shared version
    /// evaluates the field for one state and this has to evaluate it for all of
    /// them before any of them can move.
    /// </remarks>
    private static Vec3[] Advance(
        PhaseState[] state,
        bool[] active,
        PhaseDerivative[] k1,
        double step,
        IElectrostaticField field,
        Vec3[]? sides,
        double[] chargeToMass,
        ISelfField? interaction,
        double time,
        double switchSeconds,
        Vec3[] scratch,
        PhaseState[] result,
        Workspace work,
        out PhaseDerivative[] resultDerivative,
        ref double imbalance)
    {
        // The last two stages sit at the step's end, which on a switch is the next phase's first
        // instant. The step belongs to the phase ending, so there they ask it, at the switch as
        // the field reported it rather than at time + step, a sum that need not equal it.
        var endsOnSwitch = !double.IsNaN(switchSeconds);
        var end = endsOnSwitch ? switchSeconds : time + step;

        var count = state.Length;
        var staged = work.Staged;
        var parallel = work.Parallel;

        Stage(state, active, staged, step, work.Terms2);
        Derivatives(staged, active, field, sides, chargeToMass, interaction, time + (DormandPrince54.C2 * step), scratch, work.Positions, work.K2, parallel, ref imbalance);

        Stage(state, active, staged, step, work.Terms3);
        Derivatives(staged, active, field, sides, chargeToMass, interaction, time + (DormandPrince54.C3 * step), scratch, work.Positions, work.K3, parallel, ref imbalance);

        Stage(state, active, staged, step, work.Terms4);
        Derivatives(staged, active, field, sides, chargeToMass, interaction, time + (DormandPrince54.C4 * step), scratch, work.Positions, work.K4, parallel, ref imbalance);

        Stage(state, active, staged, step, work.Terms5);
        Derivatives(staged, active, field, sides, chargeToMass, interaction, time + (DormandPrince54.C5 * step), scratch, work.Positions, work.K5, parallel, ref imbalance);

        Stage(state, active, staged, step, work.Terms6);
        Derivatives(
            staged, active, field, sides, chargeToMass, interaction, end, scratch, work.Positions, work.K6, parallel, ref imbalance,
            before: endsOnSwitch);

        Stage(state, active, result, step, work.TermsResult);
        Derivatives(
            result, active, field, sides, chargeToMass, interaction, end, scratch, work.Positions, work.K7, parallel, ref imbalance,
            before: endsOnSwitch);

        Stage(state, active, staged, step, work.TermsError);

        var error = work.Error;

        for (var k = 0; k < count; k++)
        {
            error[k] = result[k].Position - staged[k].Position;
            error[count + k] = result[k].Velocity - staged[k].Velocity;
        }

        resultDerivative = work.K7;

        return error;
    }

    private static void Stage(
        PhaseState[] origin,
        bool[] active,
        PhaseState[] target,
        double step,
        (double Weight, PhaseDerivative[] Derivative)[] terms)
    {
        for (var k = 0; k < origin.Length; k++)
        {
            if (!active[k])
            {
                target[k] = origin[k];
                continue;
            }

            var position = origin[k].Position;
            var velocity = origin[k].Velocity;

            foreach (var (weight, derivative) in terms)
            {
                position += derivative[k].Velocity * (step * weight);
                velocity += derivative[k].Acceleration * (step * weight);
            }

            target[k] = new PhaseState(position, velocity);
        }
    }

    /// <summary>Velocity and acceleration for every member: applied field plus mutual force.</summary>
    /// <remarks>
    /// <para>
    /// The applied-field loop is where a packet run on a solved geometry spends its time,
    /// and every member's evaluation is independent: it reads a field that holds no
    /// mutable state and writes only its own slot. So it may be spread across cores, and
    /// the result is <b>bit-identical however many run it</b> - nothing is summed across
    /// members, so no rounding order can change. That is asserted rather than assumed.
    /// </para>
    /// <para>
    /// The mutual force is not parallelized here. It is a single call over the whole
    /// packet that already vectorizes internally, and splitting a symmetric sum across
    /// threads would make the accumulation order depend on the thread count.
    /// </para>
    /// </remarks>
    private static void Derivatives(
        PhaseState[] state,
        bool[] active,
        IElectrostaticField field,
        Vec3[]? sides,
        double[] chargeToMass,
        ISelfField? interaction,
        double time,
        Vec3[] scratch,
        Vec3[] positions,
        PhaseDerivative[] into,
        bool parallel,
        ref double imbalance,
        bool before = false)
    {
        for (var k = 0; k < state.Length; k++)
        {
            scratch[k] = default;
        }

        if (interaction is not null)
        {
            for (var k = 0; k < state.Length; k++)
            {
                positions[k] = state[k].Position;
            }

            interaction.Accumulate(positions, active, scratch);

            // Newton's third law, checked rather than assumed, at every stage of
            // every step. It costs one pass over an array against a sum that is
            // already quadratic, and it is the one statement about this sum that is
            // exactly true no matter what the applied field is doing.
            var total = default(Vec3);
            var magnitude = 0.0;

            for (var k = 0; k < state.Length; k++)
            {
                // A force and not an acceleration: members of different masses answer equal
                // and opposite forces with unequal accelerations. One for a packet of one mass.
                var force = scratch[k] * interaction.ForcePerAcceleration(k);

                total += force;
                magnitude += force.Length;
            }

            if (magnitude > 0.0)
            {
                imbalance = Math.Max(imbalance, total.Length / magnitude);
            }
        }

        if (parallel)
        {
            AppliedInParallel(state, active, field, sides, chargeToMass, time, before, scratch, into);
            return;
        }

        // The serial loop is written out rather than shared with the parallel branch, and
        // this method contains no lambda at all. Both are deliberate. A lambda anywhere in
        // a method allocates its display class when the method is *entered*, not when the
        // branch holding it is taken: the compiler hoists every captured variable up front.
        // With seven captures that is 72 bytes on every one of the seven stages of every
        // step - 504 bytes a step, measured, and invariant with the member count, which is
        // what gave it away - in the loop CMP-1 asks to allocate nothing. So the lambda
        // lives in its own method, where it costs one closure per call on a path that only
        // runs when the call is worth hundreds of microseconds.
        for (var k = 0; k < state.Length; k++)
        {
            if (!active[k])
            {
                into[k] = default;
                continue;
            }

            // With a magnet, B on the side of each magnet face this member's STEP started on
            // (see MagneticSides); without one, the call this always was.
            var applied = sides is null
                ? DormandPrince54.Derivative(in state[k], field, chargeToMass[k], time, before)
                : DormandPrince54.Derivative(in state[k], field, chargeToMass[k], time, in sides[k], before);

            into[k] = new PhaseDerivative(applied.Velocity, applied.Acceleration + scratch[k]);
        }
    }

    /// <summary>The applied-field loop, spread across cores.</summary>
    /// <remarks>
    /// Its own method so that <see cref="Derivatives"/> holds no lambda and so allocates
    /// no closure on the serial path. See the comment there.
    /// </remarks>
    private static void AppliedInParallel(
        PhaseState[] state,
        bool[] active,
        IElectrostaticField field,
        Vec3[]? sides,
        double[] chargeToMass,
        double time,
        bool before,
        Vec3[] scratch,
        PhaseDerivative[] into) =>
        System.Threading.Tasks.Parallel.For(0, state.Length, k =>
        {
            if (!active[k])
            {
                into[k] = default;
                return;
            }

            var applied = sides is null
                ? DormandPrince54.Derivative(in state[k], field, chargeToMass[k], time, before)
                : DormandPrince54.Derivative(in state[k], field, chargeToMass[k], time, in sides[k], before);

            into[k] = new PhaseDerivative(applied.Velocity, applied.Acceleration + scratch[k]);
        });

    /// <summary>
    /// The derivatives a step starts from: each member's side of every magnet face is taken
    /// afresh from where it is and where it is going, and then the derivatives are evaluated.
    /// </summary>
    /// <remarks>
    /// One function for the two, so the sides a step's later stages are handed are the sides
    /// its first stage was evaluated with, and a place that rebuilds the derivatives - after a
    /// step, after a collision - cannot leave the sides of the state before it.
    /// </remarks>
    private static void StartDerivatives(
        PhaseState[] state,
        bool[] active,
        IElectrostaticField field,
        Einzel.Fields.Magnetic.IMagneticField? magnetic,
        Vec3[]? sides,
        double[] chargeToMass,
        ISelfField? interaction,
        double time,
        Vec3[] scratch,
        Vec3[] positions,
        PhaseDerivative[] into,
        bool parallel,
        ref double imbalance)
    {
        if (magnetic is not null)
        {
            MagneticSides(state, active, field, magnetic, sides!);
        }

        Derivatives(
            state, active, field, sides, chargeToMass, interaction, time, scratch, positions, into, parallel,
            ref imbalance);
    }

    /// <summary>
    /// How near a magnet's face a member is taken to be on it and going through: the distance
    /// <see cref="ToNearestDiscontinuity"/> and <see cref="ToNearestMagnetFace"/> stop capping at.
    /// </summary>
    private const double OnTheFace = 1e-12;

    /// <summary>
    /// How far ahead along its velocity a member on a magnet's face is asked which side it is
    /// going to: a nanometer, a thousand times <see cref="OnTheFace"/>, so a member that close
    /// and crossing at any angle steeper than a twentieth of a degree is across.
    /// </summary>
    private const double AcrossTheFace = 1e-9;

    /// <summary>
    /// For each member, the point whose side of every magnet face its next step takes B from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The single-ion rule (<c>DormandPrince54.SideOf</c>): every stage of a step takes B as it
    /// is held on the side the step STARTED on, a hair ahead along the velocity, so a step whose
    /// stages straddle a hard edge - Dormand-Prince stage 4 reaches outside the step - integrates
    /// one smooth field.
    /// </para>
    /// <para>
    /// <b>What differs here is how a face is crossed.</b> The single-ion path steps across a
    /// face, sees the sign change and lands on it exactly, so the next step starts on the face
    /// and a hair ahead is across. A shared step cannot land every member on a surface each
    /// reaches at its own instant; it stops short of the first arrival, each step closing most
    /// of what is left, until a member is within a picometer of the face, and then steps on
    /// (<see cref="ToNearestDiscontinuity"/>). A hair ahead of a member a picometer short is
    /// still short, and the step that carries it through would take the near side's B for its
    /// whole length - no field at all for the first step inside a magnet. So a member that
    /// close to a face is asked a nanometer ahead, which is across for a member going through
    /// and on its own side for one going away.
    /// </para>
    /// </remarks>
    private static void MagneticSides(
        PhaseState[] state,
        bool[] active,
        IElectrostaticField field,
        Einzel.Fields.Magnetic.IMagneticField magnetic,
        Vec3[] sides)
    {
        for (var k = 0; k < state.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var side = DormandPrince54.SideOf(in state[k], field);
            var speed = state[k].Speed;

            if (speed > 0.0)
            {
                var position = state[k].Position;
                var distance = Math.Abs(magnetic.SignedDistanceToMagneticDiscontinuity(in position));

                if (distance <= OnTheFace)
                {
                    side = position + (state[k].Velocity * (AcrossTheFace / speed));
                }
            }

            sides[k] = side;
        }
    }

    /// <summary>
    /// A twentieth of the cyclotron period of the member that turns fastest, in seconds, or
    /// positive infinity where no member is in a magnetic field.
    /// </summary>
    /// <remarks>
    /// From B where each member is, on the side its step will take it from, and not from a bound
    /// on B anywhere: the single-ion path found that a global bound caps every step of a long
    /// beamline at the period of a magnet the ion is not in.
    /// </remarks>
    private static double TwentiethOfTheFastestTurn(
        PhaseState[] state,
        bool[] active,
        Einzel.Fields.Magnetic.IMagneticField magnetic,
        Vec3[] sides,
        double[] turnsPerCoulombTesla)
    {
        var turnsPerSecond = 0.0;

        for (var k = 0; k < state.Length; k++)
        {
            if (active[k])
            {
                var position = state[k].Position;
                turnsPerSecond = Math.Max(
                    turnsPerSecond, turnsPerCoulombTesla[k] * magnetic.MagneticFieldAt(in position, in sides[k]).Length);
            }
        }

        return turnsPerSecond > 0.0
            ? 1.0 / (turnsPerSecond * TrajectoryIntegrator.StepsPerCyclotronPeriod)
            : double.PositiveInfinity;
    }

    /// <summary>
    /// How long until the first member can have reached the face of a magnet, from the speed
    /// and the acceleration it has now.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="ToNearestDiscontinuity"/> already stops a step short of every declared jump,
    /// a magnet's faces among them, at the distance over the speed. That is not a bound for a
    /// member that is speeding up, and it is no cap at all for one at rest: an ion released
    /// from rest in an electric field and pulled into a magnet would be carried through the
    /// face inside a step, and through the far face too if the magnet is thin - the case the
    /// single-ion path keeps a step short of the middle of the next magnet for
    /// (<c>ShortOfTheNextMagnet</c>). Here the step stops short of the entrance itself, so the
    /// one cap does both jobs: the time to cover the distance to the nearest face with the
    /// present speed and the present acceleration both along it, <c>2d / (v + sqrt(v^2 + 2 a
    /// d))</c>, which is never longer than the true time to reach it.
    /// </para>
    /// <para>
    /// Only for a magnet, so a packet with none takes the steps it took.
    /// </para>
    /// </remarks>
    private static double ToNearestMagnetFace(
        PhaseState[] state,
        PhaseDerivative[] derivative,
        bool[] active,
        Einzel.Fields.Magnetic.IMagneticField magnetic,
        Vec3[] sides)
    {
        var soonest = double.PositiveInfinity;

        for (var k = 0; k < state.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var position = state[k].Position;
            var distance = Math.Abs(magnetic.SignedDistanceToMagneticDiscontinuity(in position));

            // ON A FACE AND GOING THROUGH IT, the member is no distance from the face it is
            // on, and the next face is somewhere ahead: the far side of a magnet 2 mm thick, for
            // one. Left uncapped, the first step inside went as far as the cyclotron cap lets
            // it, 28 mm at these speeds, with the magnet's B applied all the way - past the far
            // face and on. So the distance is taken where the member's side was taken, a
            // nanometer ahead, and the step ends about that far in; from there the distance to
            // the nearest face doubles each step until the next face is the nearer. A member
            // that is still on the face a nanometer on is running along it, and capping that
            // would hold it to a picometer a step for as long as it does.
            if (distance <= OnTheFace)
            {
                distance = Math.Abs(magnetic.SignedDistanceToMagneticDiscontinuity(in sides[k]));

                if (distance <= OnTheFace)
                {
                    continue;
                }
            }

            if (!double.IsFinite(distance))
            {
                continue;
            }

            var speed = state[k].Speed;
            var acceleration = derivative[k].Acceleration.Length;
            var denominator = speed + Math.Sqrt((speed * speed) + (2.0 * acceleration * distance));

            if (denominator > 0.0)
            {
                soonest = Math.Min(soonest, 2.0 * distance / denominator);
            }
        }

        return soonest;
    }

    /// <summary>
    /// The fraction of a trial step at which the first member crossed a magnet's face it did not
    /// start on, by a straight line between the step's ends; one where none did.
    /// </summary>
    /// <remarks>
    /// Two questions, because a magnet's box is one surface. Leaving a magnet, or entering one
    /// and staying, changes the sign of that magnet's distance. Passing clean through one does
    /// not, so a member that started outside every magnet is also asked how far its straight
    /// line runs before B acts.
    /// </remarks>
    private static double FirstFaceCrossed(
        PhaseState[] state,
        PhaseState[] trial,
        bool[] active,
        Einzel.Fields.Magnetic.IMagneticField magnetic,
        int faces)
    {
        var first = 1.0;

        for (var k = 0; k < state.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var from = state[k].Position;
            var to = trial[k].Position;

            // One surface at a time and no buffer for them: this runs once a step, and a field
            // has a handful of magnets.
            for (var face = 0; face < faces; face++)
            {
                var b = magnetic.MagneticMemberDistanceToDiscontinuity(face, in from);
                var a = magnetic.MagneticMemberDistanceToDiscontinuity(face, in to);

                if (double.IsFinite(b) && double.IsFinite(a) && Math.Abs(b) > OnTheFace
                    && ((b > 0.0 && a < 0.0) || (b < 0.0 && a > 0.0)))
                {
                    first = Math.Min(first, Math.Abs(b) / (Math.Abs(b) + Math.Abs(a)));
                }
            }

            // A magnet's box is one surface, in and out, so a member carried clean through a
            // thin one starts and ends outside it and no sign has changed. For a member that
            // started where there is no B, the straight line to where it ended is asked how far
            // it runs before any magnet (the slab method the analytic drift uses).
            if (magnetic.MagneticFieldAt(in from).LengthSquared > 0.0)
            {
                continue;
            }

            var chord = to - from;
            var length = chord.Length;

            if (length > 0.0)
            {
                var direction = chord / length;
                var run = magnetic.MagnetFreeRunLength(in from, in direction);

                if (run > OnTheFace && run < length)
                {
                    first = Math.Min(first, run / length);
                }
            }
        }

        return first;
    }

    private static double ErrorNorm(
        Vec3[] error, PhaseState[] trial, bool[] active, IntegrationSettings settings)
    {
        var count = trial.Length;
        var worst = 0.0;

        for (var k = 0; k < count; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var positionScale = settings.AbsolutePositionTolerance
                + (settings.RelativeTolerance * trial[k].Position.Length);

            var velocityScale = settings.AbsoluteVelocityTolerance
                + (settings.RelativeTolerance * trial[k].Velocity.Length);

            worst = Math.Max(worst, error[k].Length / Math.Max(positionScale, double.Epsilon));
            worst = Math.Max(worst, error[count + k].Length / Math.Max(velocityScale, double.Epsilon));
        }

        return worst;
    }

    private static PhaseState Interpolate(in PhaseState from, in PhaseState to, double fraction) =>
        new(
            from.Position + ((to.Position - from.Position) * fraction),
            from.Velocity + ((to.Velocity - from.Velocity) * fraction));

    /// <summary>
    /// The state a fraction of the way through a step, on the cubic that has the step's two end
    /// states and their rates of change.
    /// </summary>
    /// <remarks>
    /// Hermite interpolation of the position from the two positions and velocities, and of the
    /// velocity from the two velocities and accelerations. Its error goes as the fourth power of
    /// the step where a straight line's goes as the second, which is what a landing on a curved
    /// path needs: see where the flight lands a member in a magnet.
    /// </remarks>
    private static PhaseState AlongTheStep(
        in PhaseState from,
        in PhaseDerivative fromRate,
        in PhaseState to,
        in PhaseDerivative toRate,
        double step,
        double fraction)
    {
        var s = fraction;
        var s2 = s * s;
        var s3 = s2 * s;

        var atFrom = (2.0 * s3) - (3.0 * s2) + 1.0;
        var slopeFrom = (s3 - (2.0 * s2) + s) * step;
        var atTo = (-2.0 * s3) + (3.0 * s2);
        var slopeTo = (s3 - s2) * step;

        return new PhaseState(
            (from.Position * atFrom) + (fromRate.Velocity * slopeFrom) + (to.Position * atTo) + (toRate.Velocity * slopeTo),
            (from.Velocity * atFrom) + (fromRate.Acceleration * slopeFrom) + (to.Velocity * atTo) + (toRate.Acceleration * slopeTo));
    }

    private static bool AnyActive(bool[] active)
    {
        foreach (var flag in active)
        {
            if (flag)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// How long until the first macroparticle reaches a declared field jump.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two problems, one cap. A field-free region has no acceleration, so the
    /// embedded error estimate correctly reports that an enormous step was accurate
    /// for a straight line and the packet sails through the next electrode without
    /// ever sampling it - the same failure the single-ion path meets and solves with
    /// its own resolution cap. And Dormand-Prince stage 4 carries a coefficient of
    /// -56/15, so a stage can fall outside the step interval and land on the wrong
    /// side of a jump even when both endpoints are inside it.
    /// </para>
    /// <para>
    /// The single-ion path lands on the jump exactly. This one cannot: a shared step
    /// cannot land exactly on a surface that each macroparticle reaches at its own
    /// instant. Stopping short of the first arrival is the honest weaker guarantee -
    /// every stage stays on the side it started - and it is why this integrator is
    /// documented as the reference method for space charge rather than as a
    /// replacement for the one that carries the engine's accuracy numbers.
    /// </para>
    /// </remarks>
    private static double ToNearestDiscontinuity(
        PhaseState[] state, bool[] active, IElectrostaticField field)
    {
        // An ion sitting exactly on the surface would cap the step at zero and the
        // integrator would never move again. A picometer is far below the finest
        // geometry this engine can represent - grids are micrometers at best - so
        // treating an ion this close as already across costs nothing and breaks the
        // deadlock.
        const double AlreadyThere = OnTheFace;

        var soonest = double.PositiveInfinity;

        for (var k = 0; k < state.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var distance = Math.Abs(field.SignedDistanceToDiscontinuity(state[k].Position));

            if (!double.IsFinite(distance) || distance <= AlreadyThere)
            {
                continue;
            }

            var speed = state[k].Velocity.Length;

            if (speed > 0.0)
            {
                soonest = Math.Min(soonest, distance / speed);
            }
        }

        return soonest;
    }

    /// <summary>
    /// How long until the first macroparticle has traveled one resolution length of the field,
    /// from the speed and the acceleration it has now.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The cap computed at launch is the resolution length over the packet's fastest speed
    /// <em>at launch</em>, and it is the right cap only for a packet that never goes faster. A
    /// packet released at rest - which is what a pulsed extraction, a trap and a thermalized
    /// cloud all are - has no launch speed, so that cap is infinite and stays infinite however
    /// fast the field then makes it. Through a region with no field the error estimate reports,
    /// correctly, that any step is accurate for a straight line, the step grows five-fold each
    /// time, and an element a few cells long is crossed with no stage inside it.
    /// </para>
    /// <para>
    /// So the cap is taken again at every step, per member, as the time to cover one resolution
    /// length: the positive root of v t + a t^2 / 2 = L, with the magnitudes of the velocity and
    /// the acceleration so that it is a bound whatever their directions. Written as
    /// 2L / (v + sqrt(v^2 + 2aL)), which is L / v where nothing accelerates, sqrt(2L / a) from
    /// rest, and has no cancellation in between. A member with neither speed nor acceleration
    /// goes nowhere and caps nothing.
    /// </para>
    /// <para>
    /// One length rather than the several the single-ion path allows, because this integrator
    /// looks for an electrode only where a step ends: the single-ion path root-finds along the
    /// chord and this one cannot, for the reason given on <see cref="ToNearestDiscontinuity"/>.
    /// It is the launch cap's own convention, kept.
    /// </para>
    /// <para>
    /// A field with no resolution length - an analytic one - returns infinity, so a packet in
    /// such a field takes exactly the steps it took before this existed.
    /// </para>
    /// </remarks>
    private static double ToCrossOneResolutionLength(
        PhaseState[] state, PhaseDerivative[] derivative, bool[] active, IElectrostaticField field)
    {
        var length = field.ResolutionLength;

        if (!(length > 0.0) || double.IsPositiveInfinity(length))
        {
            return double.PositiveInfinity;
        }

        return ToCross(state, derivative, active, length);
    }

    /// <summary>
    /// The soonest any active member can cover a length, from the speed and the acceleration it
    /// has now: the rule of <see cref="ToCrossOneResolutionLength"/>, for a length given.
    /// </summary>
    private static double ToCross(PhaseState[] state, PhaseDerivative[] derivative, bool[] active, double length)
    {
        var soonest = double.PositiveInfinity;

        for (var k = 0; k < state.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var speed = state[k].Velocity.Length;
            var acceleration = derivative[k].Acceleration.Length;
            var denominator = speed + Math.Sqrt((speed * speed) + (2.0 * acceleration * length));

            if (denominator > 0.0)
            {
                soonest = Math.Min(soonest, 2.0 * length / denominator);
            }
        }

        return soonest;
    }

    /// <summary>
    /// How many resolution lengths an accepted step may carry a member before it is refused as
    /// one the travel cap had no basis for.
    /// </summary>
    private const double MaximumTravelLengths = 2.0;

    /// <summary>
    /// The farthest any active member moved over a trial step, or zero for a field with no
    /// finite resolution length, where there is nothing to measure it against.
    /// </summary>
    private static double FarthestTravel(
        PhaseState[] state, PhaseState[] trial, bool[] active, IElectrostaticField field)
    {
        var length = field.ResolutionLength;

        if (!(length > 0.0) || double.IsPositiveInfinity(length))
        {
            return 0.0;
        }

        var farthest = 0.0;

        for (var k = 0; k < state.Length; k++)
        {
            if (active[k])
            {
                farthest = Math.Max(farthest, (trial[k].Position - state[k].Position).Length);
            }
        }

        return farthest;
    }

    /// <summary>A first step, when the caller did not name one.</summary>
    /// <remarks>
    /// The same heuristic the single-ion path uses - a thousandth of the time the
    /// field would take to change the packet's speed appreciably - taken over the
    /// worst macroparticle, because the step is shared and the worst one sets it.
    /// A packet with no acceleration gets a harmless nanosecond, which the
    /// controller grows within a few steps.
    /// </remarks>
    private static double InitialStep(
        IntegrationSettings settings, PhaseDerivative[] derivative, PhaseState[] state)
    {
        if (settings.InitialStep > 0.0)
        {
            return settings.InitialStep;
        }

        var speed = SpeedScale(state);
        var shortest = double.PositiveInfinity;

        foreach (var one in derivative)
        {
            var acceleration = one.Acceleration.Length;

            if (acceleration > 0.0 && speed > 0.0)
            {
                shortest = Math.Min(shortest, 1e-3 * speed / acceleration);
            }
        }

        return double.IsFinite(shortest) ? shortest : 1e-9;
    }

    private static double SpeedScale(PhaseState[] state)
    {
        var fastest = 0.0;

        foreach (var one in state)
        {
            fastest = Math.Max(fastest, one.Velocity.Length);
        }

        return fastest;
    }
}
