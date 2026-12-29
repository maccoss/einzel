using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Numerics;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Solved;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;

namespace Einzel.Commands;

/// <summary>What a diffusive run produced.</summary>
/// <param name="Result">The raw solver outcome.</param>
/// <param name="Mobility">The mobility used, and whether it was declared or derived.</param>
/// <param name="Grid">The grid the density was tracked on.</param>
/// <param name="Launched">Ions in the initial density.</param>
/// <param name="Warnings">Warnings the result carries.</param>
public sealed record DiffusiveOutcome(
    DiffusionResult Result,
    CompiledMobility Mobility,
    Grid2D Grid,
    double Launched,
    IReadOnlyList<ValidityWarning> Warnings);


/// <summary>What a mixture run of a model document did, per population and overall.</summary>
/// <param name="Result">The mixture solver's own result.</param>
/// <param name="Mobilities">
/// The mobility each species actually ran with, in the order declared - the derived value where
/// the document left it to be derived, so a report can say what was used rather than what was
/// asked for.
/// </param>
/// <param name="Grid">The region the densities were tracked over, shared.</param>
/// <param name="Launched">How many real ions of each species were seeded, in the same order.</param>
/// <param name="Warnings">Everything qualifying the run.</param>
public sealed record MixtureOutcome(
    MixtureResult Result,
    IReadOnlyList<CompiledMobility> Mobilities,
    Grid2D Grid,
    IReadOnlyList<double> Launched,
    IReadOnlyList<ValidityWarning> Warnings);

/// <summary>
/// Turns a model document into a density problem and runs it.
/// </summary>
/// <remarks>
/// <para>
/// The wiring REG-1's second mode needed and did not have: a source becomes an
/// initial density, a detector becomes a collecting boundary, and an electrode
/// becomes a region ions are absorbed in. None of that is physics - the solver was
/// already validated - but without it the mode was reachable from code and not from
/// a model file, which is the difference between a capability and a feature.
/// </para>
/// <para>
/// Two dimensions only. A diffusive run is a time-stepped solve over a whole grid
/// rather than one path through it, so the third dimension costs the cube rather
/// than the square - and the devices this mode is for, funnels and stacked rings,
/// are axisymmetric anyway.
/// </para>
/// </remarks>
public static class DiffusionRun
{
    /// <summary>Runs a model in the diffusive mode.</summary>
    /// <param name="model">The validated model.</param>
    /// <param name="field">The field, already built.</param>
    /// <param name="fieldWarnings">Warnings the field carries.</param>
    /// <param name="resolved">
    /// The gas with any declared velocity field already loaded, or null when the
    /// caller has no model directory to resolve one against.
    /// </param>
    /// <returns>What happened.</returns>
    /// <param name="scheme">Which time discretization to step the density with.</param>
    /// <param name="stepGain">
    /// How many times the explicit stability limit to step, for the implicit scheme.
    /// </param>
    /// <param name="snapshotSeconds">
    /// Instants to record the density at, in seconds and in order, or null for none.
    /// What lets a figure show the packet in flight rather than the empty box a
    /// finished run leaves.
    /// </param>
    /// <param name="progress">
    /// Told how far the solve has got while it is still going, or null to run silently.
    /// Nothing it is handed reaches the solve, so a watched run and an unwatched one are
    /// bit-identical.
    /// </param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model cannot be expressed as a density problem, or it declares a velocity
    /// field the caller did not resolve.
    /// </exception>
    public static DiffusiveOutcome Execute(
        CompiledModel model,
        IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        BackgroundGas? resolved = null,
        Transport.Diffusion.StepScheme scheme = Transport.Diffusion.StepScheme.Explicit,
        double stepGain = 1.0,
        IReadOnlyList<double>? snapshotSeconds = null,
        IDensityProgress? progress = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(field);

        // The single ion a mixture reads as is nobody's: the first population's mass, with a mobility
        // derived from the gas because the declared ones are each species' own.
        if (model.IsMixture)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = $"this steps one ion population and the model declares {model.Species.Count}, "
                    + "so what it gave would be the density of an ion that is none of them",
                Suggestion = "run the model with 'einzel run', which steps every population, or give "
                    + "this a copy that declares one ion",
            });
        }

        var species = IonSpecies.FromModel(model);

        // No guard here for an unresolved imported field: BackgroundGas.FromModel
        // refuses one itself, so the check lives at the function that cannot read a
        // file rather than at each of its callers. A guard per call site is how the
        // one naming only velocityField came to be silent about a pressure field.
        var gas = resolved ?? DeclaredFlight.GasFor(model);

        var declared = model.Mobility
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/mobility",
                Constraint = "the diffusive mode needs a mobility",
                Suggestion = "declare one, or give the gas a cross section to derive it from",
            });

        // A derived mobility is computed here rather than in validation, because
        // Mason-Schamp needs the ion and validation does not have it assembled yet.
        var mobility = declared.Derived
            ? Mobility.FromCrossSection(gas, species)
            : new Mobility(declared.ZeroFieldSi, declared.Alpha, declared.ValidToTownsend);

        var used = declared with { ZeroFieldSi = mobility.ZeroFieldSi };

        var grid = GridFor(model);
        var cylindrical = model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical);

        var density = Seed(model, grid, cylindrical);
        var launched = density.Population();

        var (absorbers, seedLoss) = Absorb(model, grid, density);

        var edges = EdgesFor(model, grid);

        var warnings = new List<ValidityWarning>(fieldWarnings);
        warnings.AddRange(DetectorWindowWarnings(model, edges));

        var effective = Effective(ref field, species, mobility, gas, atSeconds: 0.0);

        // The model's own choice, unless a caller overrode it - which is how a study
        // measuring the two schemes against each other on one document works.
        var chosen = scheme;
        var gain = stepGain;

        if (scheme == Transport.Diffusion.StepScheme.Explicit && stepGain == 1.0)
        {
            chosen = model.DensityStep.IsImplicit
                ? Transport.Diffusion.StepScheme.Implicit
                : Transport.Diffusion.StepScheme.Explicit;

            gain = model.DensityStep.Gain;
        }

        var selfField = SelfFieldFor(model, grid, absorbers, edges, species);

        // Measured before the run, because the run steps this array in place and the seed's
        // own width is half of what says whether the mesh resolves the packet.
        var seeded = density.Spread();

        var beam = BeamFor(model, grid, cylindrical);

        var result = DriftDiffusion.Run(
            density, field, gas, mobility, species, model.MaximumFlightTimeSi, edges, absorbers,
            scheme: chosen, stepGain: gain, snapshotSeconds: snapshotSeconds,
            selfField: selfField, progress: progress, source: beam);

        if (selfField is not null)
        {
            warnings.AddRange(SelfFieldWarnings(selfField, result, gas));
        }

        // What the beam added joins what the run began with: the ledger closes on the two.
        launched += result.Injected;
        warnings.AddRange(BeamWarnings(beam, result.Injected, result.ElapsedSeconds));

        // The seed's overlap with metal joins the same ledger the run fills, so the
        // itemization adds back up to the launched population.
        if (seedLoss.Count > 0)
        {
            var merged = new Dictionary<string, double>(result.Lost, StringComparer.Ordinal);

            foreach (var (where, ions) in seedLoss)
            {
                merged[where] = merged.GetValueOrDefault(where) + ions;
            }

            result = result with { Lost = merged };
        }

        warnings.AddRange(RegimeWarnings(gas, mobility, field, grid, declared));
        warnings.AddRange(StepWarnings(result));
        warnings.AddRange(ResolutionWarnings(grid, seeded, result, launched));

        if (effective is not null)
        {
            warnings.AddRange(EffectiveFieldWarnings(effective, grid));
        }

        return new DiffusiveOutcome(result, used, grid, launched, warnings);
    }


    /// <summary>Runs a model that declares several ion populations.</summary>
    /// <param name="model">The validated model, which must declare a mixture.</param>
    /// <param name="field">The applied field.</param>
    /// <param name="fieldWarnings">Whatever building that field had to say.</param>
    /// <param name="resolved">A gas already resolved against the model's directory, if there is one.</param>
    /// <param name="scheme">Explicit or implicit, overriding the document's own choice.</param>
    /// <param name="stepGain">The implicit gain, overriding the document's.</param>
    /// <returns>What became of each population.</returns>
    /// <exception cref="EinzelException">The model does not declare a mixture.</exception>
    /// <remarks>
    /// <para>
    /// <b>Every shared piece is the same function the single-species path calls</b> - the grid,
    /// the seed shape, the absorbers, the edges, the gas, the self-field. Only what is genuinely
    /// per species is computed per species: the mobility, and the cycle-averaged well, which
    /// depends on mass and damping and so differs between populations in the same RF.
    /// </para>
    /// <para>
    /// <b>Every species is seeded from the one source, scaled to its own population.</b> That is
    /// what a real source does - one packet of mixed ions enters the instrument - and it means
    /// a mixture needs no per-species geometry in the document. What separates them afterwards
    /// is their mobility, which is the point.
    /// </para>
    /// <param name="progress">
    /// Told how far the solve has got while it is still going, or null to run silently.
    /// Nothing it is handed reaches the solve, so a watched run and an unwatched one are
    /// bit-identical.
    /// </param>
    /// <param name="snapshotSeconds">
    /// Instants, ascending, at which to keep a copy of every population's density; null for none.
    /// </param>
    /// </remarks>
    public static MixtureOutcome ExecuteMixture(
        CompiledModel model,
        IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        BackgroundGas? resolved = null,
        Transport.Diffusion.StepScheme scheme = Transport.Diffusion.StepScheme.Explicit,
        double stepGain = 1.0,
        IDensityProgress? progress = null,
        IReadOnlyList<double>? snapshotSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(field);

        if (!model.IsMixture)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "a mixture run needs a model that declares several ion populations",
                Suggestion = "declare a \"species\" list, or run this model through the "
                    + "single-species path",
            });
        }

        var gas = resolved ?? DeclaredFlight.GasFor(model);

        var grid = GridFor(model);
        var cylindrical = model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical);

        // One density a species, each the source's shape scaled to its population - made in a
        // frame of its own, so that the shape is gone when they come back (see SeedEach).
        var (seeds, absorbers, seedLoss, shapePopulation) = SeedEach(model, grid, cylindrical);
        var edges = EdgesFor(model, grid);

        var warnings = new List<ValidityWarning>(fieldWarnings);
        warnings.AddRange(DetectorWindowWarnings(model, edges));

        var beams = BeamsFor(model, grid, cylindrical);
        var members = new List<MixtureMember>(model.Species.Count);
        var mobilities = new List<CompiledMobility>(model.Species.Count);
        var launched = new List<double>(model.Species.Count);

        for (var s = 0; s < model.Species.Count; s++)
        {
            var declared = model.Species[s];
            var (species, mobility) = MemberOf(declared, gas);

            mobilities.Add(declared.SteppedMobility with { ZeroFieldSi = mobility.ZeroFieldSi });

            var seeded = seeds[s];

            launched.Add(seeded.Population());

            // The well this species feels, where the field is driven. Its own, because the
            // pseudopotential is built from charge, mass and momentum-transfer rate - which is
            // why MixtureDiffusion refuses a shared one.
            var seen = field;
            var effective = Effective(ref seen, species, mobility, gas, atSeconds: 0.0);

            if (effective is not null)
            {
                warnings.AddRange(EffectiveFieldWarnings(effective, grid));
            }

            members.Add(new MixtureMember(declared.Name, species, mobility, seeded, seen, Source: beams[s]));
        }

        var chosen = scheme;
        var gain = stepGain;

        if (scheme == Transport.Diffusion.StepScheme.Explicit && stepGain == 1.0)
        {
            chosen = model.DensityStep.IsImplicit
                ? Transport.Diffusion.StepScheme.Implicit
                : Transport.Diffusion.StepScheme.Explicit;

            gain = model.DensityStep.Gain;
        }

        // One self-field over the sum of q_s n_s, which is the whole reason these run together.
        // Built with the first species' charge, which it uses only as a default the mixture
        // overload never reads.
        var selfField = SelfFieldFor(model, grid, absorbers, edges, members[0].Species);

        var result = MixtureDiffusion.Run(
            members, field, gas, model.MaximumFlightTimeSi, edges, absorbers,
            scheme: chosen, stepGain: gain, selfField: selfField, progress: progress,
            snapshotSeconds: snapshotSeconds);

        if (SeedOverlapWarning(seedLoss, shapePopulation) is { } overlap)
        {
            warnings.Add(overlap);
        }

        // What each beam added, and what part of it landed in metal at the source: the same
        // two things a single-ion run with a beam says.
        foreach (var member in result.Species.Where(member => member.Injected > 0.0))
        {
            warnings.Add(new ValidityWarning(
                "beam.continuous",
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"a continuous beam added {member.Injected:G6} ions of '{member.Name}' over ")
                + string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{result.ElapsedSeconds * 1e6:G6} us, on top of the packet it began with; its counts are of ")
                + "the two together, and no transit time is reported for it, since an arrival is timed "
                + "from the start of the run and not from when that ion reached the source",
                WarningSeverity.Provenance));
        }

        if (BeamInConductorWarning(beams.FirstOrDefault(beam => beam is not null)) is { } inMetal)
        {
            warnings.Add(inMetal);
        }

        warnings.Add(new ValidityWarning(
            "mixture.populations",
            $"{model.Species.Count} ion populations were stepped together, sharing one field and "
            + $"one step of {result.StepSeconds * 1e9:F3} ns set by '{result.StepSetBy}'. They are "
            + "coupled through the potential their total charge raises and through nothing else, "
            + (selfField is null
                ? "and no mean field was asked for - so on this run they are independent, and the "
                  + "result is what several separate runs would give"
                : $"and that field was solved {result.SelfFieldSolves} time(s), peaking at "
                  + $"{result.PeakSelfPotentialVolts:G4} V over a net "
                  + $"{result.NetChargeSi:G4} C"),
            WarningSeverity.Provenance));

        return new MixtureOutcome(result, mobilities, grid, launched, warnings);
    }

    /// <summary>Runs a density for a picture, which has room for one: a mixture's populations are added together.</summary>
    /// <param name="model">The validated model, with no sequence.</param>
    /// <param name="field">The applied field.</param>
    /// <param name="snapshotSeconds">Instants, ascending, to keep the density at.</param>
    /// <param name="progress">Told how far the solve has got, or null.</param>
    /// <returns>The density at each instant and at the end.</returns>
    internal static DrawnDensity ForDrawing(
        CompiledModel model,
        IElectrostaticField field,
        IReadOnlyList<double>? snapshotSeconds = null,
        IDensityProgress? progress = null)
    {
        if (!model.IsMixture)
        {
            var run = Execute(model, field, [], snapshotSeconds: snapshotSeconds, progress: progress);

            return new DrawnDensity(run.Result.Snapshots, run.Result.Density, run.Result.ElapsedSeconds, run.Warnings);
        }

        var mixture = ExecuteMixture(model, field, [], progress: progress, snapshotSeconds: snapshotSeconds);

        return new DrawnDensity(
            [.. mixture.Result.Snapshots.Select(shot => new DensitySnapshot(shot.RequestedSeconds, shot.AtSeconds, Summed(shot.Densities)))],
            Summed([.. mixture.Result.Species.Select(member => member.Density)]),
            mixture.Result.ElapsedSeconds,
            mixture.Warnings);
    }

    /// <summary>Says that a picture's one density is of every population together; null for a model with one.</summary>
    internal static ValidityWarning? DrawnSummed(CompiledModel model) =>
        !model.IsMixture
            ? null
            : new ValidityWarning(
                "render.species-summed",
                $"the density drawn is that of all {model.Species.Count} ion populations together ("
                + string.Join(", ", model.Species.Select(member => member.Name))
                + "): where any ion is, whichever it is. 'einzel render section' contours each apart",
                WarningSeverity.Provenance);

    /// <summary>The populations' densities added together: where any ion is, whichever it is.</summary>
    internal static DensityField Summed(IReadOnlyList<DensityField> densities)
    {
        var total = densities[0].Clone();
        var grid = total.Grid;

        for (var s = 1; s < densities.Count; s++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var k = 0; k < grid.CountX; k++)
                {
                    total[k, j] += densities[s][k, j];
                }
            }
        }

        return total;
    }

    /// <summary>
    /// What the time discretization cost and bought, reported either way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// REG-2's rule on a different quantity: reported whether or not anything crosses
    /// a threshold, because a reader who sees "3.1 sweeps a step" knows the run was
    /// checked and one who sees nothing cannot tell that from its not having been.
    /// </para>
    /// <para>
    /// The number that decides whether the implicit scheme was worth using is
    /// <b>sweeps per step</b>, and it is only knowable afterwards. Below about ten it
    /// is a bargain - the step is long by Courant's standard and still short by
    /// diffusion's, which is the driven case this exists for. Above it the sweeps are
    /// buying back what the longer step saved, and past the explicit step count they
    /// have bought back more.
    /// </para>
    /// <para>
    /// Backward Euler is first order, so the accuracy cost is stated as the gain
    /// rather than estimated: the error is linear in it, measured over 5 us on the
    /// shipped funnel at 0.008, 0.028, 0.108, 0.427 and 1.673 percent for gains of 4,
    /// 16, 64, 256 and 1024 - and <em>falling</em> over a longer flight rather than
    /// accumulating, 0.057 percent at gain 64 over 50 us. Nothing here measures the
    /// accuracy of a step it has not taken, and saying so is better than an estimate
    /// with no evidence under it.
    /// </para>
    /// </remarks>
    private static List<ValidityWarning> StepWarnings(DiffusionResult result)
    {
        if (result.Scheme != Transport.Diffusion.StepScheme.Implicit)
        {
            return [];
        }

        var perStep = result.Steps > 0 ? result.Sweeps / (double)result.Steps : 0.0;

        var warnings = new List<ValidityWarning>
        {
            new(
                "diffusion.implicit-step",
                $"the density was stepped implicitly at {result.StepGain:N0}x the explicit "
                + $"stability limit - {result.StepSeconds * 1e9:F3} ns - taking {result.Steps:N0} "
                + $"steps at {perStep:F1} Gauss-Seidel sweeps each, so about "
                + $"{perStep / result.StepGain:P0} of the explicit work. Backward Euler is first "
                + "order, so the time-discretization "
                + $"error is about {result.StepGain:N0}x what the explicit scheme would leave",
                WarningSeverity.Provenance),
        };

        // Past this the sweeps are buying back what the step saved. Ten is where the
        // measured funnel case stops being a bargain: it runs at 3 to 5 sweeps a step
        // and 10.8x the speed, while a problem already at its diffusion limit reaches
        // 88 sweeps a step and comes out slower than stepping explicitly.
        if (perStep >= result.StepGain)
        {
            warnings.Add(new ValidityWarning(
                "diffusion.implicit-not-paying",
                $"{perStep:F1} Gauss-Seidel sweeps a step against a gain of {result.StepGain:N0} "
                + "means the inner solve cost more than the longer step saved. That happens when "
                + "the explicit limit was already the diffusion one rather than Courant's - the "
                + "implicit scheme only pays where drift sets the step. Try the explicit scheme, "
                + "or a smaller gain",
                WarningSeverity.ValidityViolation));
        }

        if (result.WorstSweepChange > 1e-8)
        {
            warnings.Add(new ValidityWarning(
                "diffusion.implicit-unconverged",
                "an implicit step stopped with its last Gauss-Seidel sweep still moving the "
                + $"density by {result.WorstSweepChange:E2} of its peak, rather than converging. "
                + "The density is still non-negative - every term in the sweep is - but the ion "
                + "ledger is only closed to about that, because what conservation needs is the "
                + "converged answer",
                WarningSeverity.ValidityViolation));
        }

        return warnings;
    }

    /// <summary>The grid the density is tracked on.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="EinzelException">There is no region to track a density over.</exception>
    /// <remarks>
    /// The declared one, or the solved field's own domain, which is nearly always
    /// what is wanted and is the only choice an analytic model cannot make for
    /// itself. A model with neither is refused rather than given a guessed box: a
    /// density tracked over the wrong region loses its ions to a boundary that is
    /// not there in the instrument.
    /// </remarks>
    public static Grid2D GridFor(CompiledModel model)
    {
        if (model.DensityGrid is { } declared)
        {
            return Grid2D.OverBox(
                declared.MinX, declared.MinY, declared.MaxX, declared.MaxY,
                RoundUp(declared.IntervalsX), RoundUp(declared.IntervalsY));
        }

        foreach (var element in model.Fields)
        {
            if (element.Solve is { } solve)
            {
                return Grid2D.OverBox(solve.MinX, solve.MinY, solve.MaxX, solve.MaxY, 256, 128);
            }
        }

        throw new EinzelException(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = "/transport/densityGrid",
            Constraint = "there is no region to track a density over: the model declares no "
                + "solved2d field to take a domain from, and no densityGrid of its own",
            Suggestion = "add a densityGrid with minX, minY, maxX and maxY",
        });
    }

    // The plane's rounding rule, shared with the validator, which refuses a grid this would
    // overflow. The doubling loop this replaced overflowed an int for a count past 2^30 and never
    // ended.
    private static int RoundUp(int intervals) => (int)Math.Min(PlaneMesh.RoundUp(intervals), 1L << 30);

    /// <summary>
    /// The source cloud as an initial density.
    /// </summary>
    /// <remarks>
    /// A Gaussian at the source position with the cloud's declared spreads, holding
    /// the declared population. A cloud with no spread becomes one cell, which is
    /// the honest translation - the model said the ions start at a point, and the
    /// cell is as close to a point as the grid can express.
    /// </remarks>
    /// <summary>
    /// The field a density is actually stepped through: cycle-averaged where it is driven.
    /// </summary>
    /// <param name="field">
    /// The assembled field, replaced by its effective form when it is driven.
    /// </param>
    /// <param name="species">The ion, whose charge and mass set the quiver.</param>
    /// <param name="mobility">The mobility, which the damping rate comes from.</param>
    /// <param name="gas">The gas, whose density grades the damping.</param>
    /// <returns>The ponderomotive field, or null when there is nothing driven.</returns>
    /// <remarks>
    /// <para>
    /// <b>A driven structure has no static field to step a density through</b>, and
    /// sampling one at a chosen instant gives the RF at that phase - a field that exists
    /// for no length of time. What a slow ion in a gas experiences is the cycle average.
    /// </para>
    /// <para>
    /// This is what the 1e-2 to 10 mbar band needed: trajectory integration is outside
    /// its validity there and the diffusive mode could not see a drive at all, so an ion
    /// funnel or a traveling-wave guide - the devices that actually run at those
    /// pressures - had no mode that described them.
    /// </para>
    /// <para>
    /// <b>Shared with the sequenced path rather than written twice.</b> A sequenced run's
    /// diffusive phase stepped a driven geometry through a snapshot of the RF at the
    /// phase's first instant, which is the fifth time in this project a time-varying
    /// quantity reached through a time-free interface has answered at an arbitrary
    /// instant instead of failing. Two call sites and one wrapper is what stops there
    /// being a sixth.
    /// </para>
    /// </remarks>
    /// <param name="atSeconds">
    /// The instant on the instrument's timeline whose operating point the cycle average is
    /// taken at. A sequenced geometry holds its stage and its ramp fraction here while the
    /// drive keeps oscillating; one with no sequence has a single operating point already
    /// and is untouched. Required rather than defaulted, because a caller that does not
    /// know which operating point it means has no safe guess available to it.
    /// </param>
    internal static Transport.Diffusion.PonderomotiveField? Effective(
        ref Fields.IElectrostaticField field,
        IonSpecies species,
        Mobility mobility,
        BackgroundGas gas,
        double atSeconds)
    {
        // Gated on HAVING A DRIVE rather than on implementing the time-varying interface,
        // and the difference is a DC ramp. A ramped solved geometry is time-varying with
        // no oscillation in it, and its shortest period is infinite; averaging it over a
        // cycle would produce NaN, silently, in the diffusive leg of every ramped
        // sequence. What a slow ion feels from a ramp is the field at this instant.
        if (field is not ITimeVaryingField driven || !double.IsFinite(driven.ShortestPeriodSeconds))
        {
            return field as Transport.Diffusion.PonderomotiveField;
        }

        // THE OPERATING POINT IS HELD BEFORE THE CYCLE IS AVERAGED. A pseudopotential
        // asks what an ion feels from a field that repeats; a ramp does not repeat, so a
        // ramp still advancing inside the averaging window puts a drift into the mean
        // square of the oscillation, where it is indistinguishable from quiver. The
        // comment above already says this for a field whose ONLY time dependence is a
        // ramp - "what a slow ion feels from a ramp is the field at this instant" - and
        // the case it did not cover is a ramp superposed WITH a drive, which is every
        // elution scan. Measured before the fix at 1.9e-5 of the well per step on the
        // shipped TIMS analyzer, and it is why the well cache saved nothing there.
        //
        // The instant is required rather than defaulted: a caller that does not know
        // which operating point it means cannot be given a safe guess, and for a field
        // with no sequence in it this is `this` and costs nothing.
        driven = driven.AtOperatingPoint(atSeconds);

        var rate = Transport.Diffusion.PonderomotiveField.CollisionRateFromMobility(
            species.ChargeSi, species.MassSi, mobility.ZeroFieldSi);

        // The momentum-transfer rate goes as the density, since mobility goes as its
        // reciprocal - so a graded gas grades the damping, and with it the depth of the
        // pseudopotential well. Passed only where the gas actually varies, so an
        // ungraded model takes the constant path and is bit-identical.
        var effective = new Transport.Diffusion.PonderomotiveField(
            driven,
            species.ChargeSi,
            species.MassSi,
            rate,
            collisionRateAt: gas.IsGraded
                ? point => rate * gas.NumberDensityAt(in point) / gas.NumberDensitySi
                : null);

        field = effective;

        return effective;
    }

    /// <summary>
    /// The model's continuous beam on a grid, or null where it declares none.
    /// </summary>
    /// <remarks>
    /// One ion of the beam has the shape the packet is seeded with - the source's position and
    /// the cloud's spreads - so the two are the same source said two ways: what is there at the
    /// start, and what keeps arriving. The part of the shape inside a conductor is removed, as
    /// the seed's is, and <see cref="DensitySource.Fraction"/> says how much was left.
    /// </remarks>
    internal static DensitySource? BeamFor(CompiledModel model, Grid2D grid, bool cylindrical)
    {
        if (!(model.Cloud.RateIonsPerSecond > 0.0))
        {
            return null;
        }

        var shape = BeamShape(model, grid, cylindrical);

        return new DensitySource(shape, model.Cloud.RateIonsPerSecond);
    }

    /// <summary>Where one ion of a beam appears: the source's seed, of population one, less what lands in metal.</summary>
    internal static DensityField BeamShape(CompiledModel model, Grid2D grid, bool cylindrical)
    {
        var shape = Seed(model, grid, cylindrical);
        var seeded = shape.Population();

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                shape[i, j] /= seeded;
            }
        }

        _ = Absorb(model, grid, shape);

        return shape;
    }

    /// <summary>One declared population as the solver takes it: its ion and its mobility.</summary>
    /// <remarks>
    /// Mason-Schamp for this species' mass where the document left the mobility to be derived,
    /// not a number shared across the mixture.
    /// </remarks>
    internal static (IonSpecies Species, Mobility Mobility) MemberOf(CompiledSpecies declared, BackgroundGas gas)
    {
        var species = IonSpecies.Create(
            Quantity.Si(declared.MassSi, Dimension.MassDimension),
            Quantity.Si(declared.ChargeSi, Dimension.Charge));

        var stepped = declared.SteppedMobility;

        var mobility = stepped.Derived
            ? Mobility.FromCrossSection(gas, species)
            : new Mobility(stepped.ZeroFieldSi, stepped.Alpha, stepped.ValidToTownsend);

        return (species, mobility);
    }

    /// <summary>A beam per species, sharing one shape, or null for a species with no rate.</summary>
    internal static DensitySource?[] BeamsFor(CompiledModel model, Grid2D grid, bool cylindrical)
    {
        var beams = new DensitySource?[model.Species.Count];

        if (!model.Species.Any(member => member.RateIonsPerSecond > 0.0))
        {
            return beams;
        }

        var shape = BeamShape(model, grid, cylindrical);

        for (var s = 0; s < beams.Length; s++)
        {
            if (model.Species[s].RateIonsPerSecond > 0.0)
            {
                beams[s] = new DensitySource(shape, model.Species[s].RateIonsPerSecond);
            }
        }

        return beams;
    }

    /// <summary>Refuses a transit time asked of a model with a continuous beam.</summary>
    /// <remarks>
    /// One refusal for every reader of a diffusive run's arrivals as a transit: the arrivals
    /// of a beam are timed from the start of the run, so their mean says how long the run was.
    /// </remarks>
    internal static void RefuseTransitOfABeam(CompiledModel model, string asker)
    {
        if (!(model.Cloud.RateIonsPerSecond > 0.0) && !model.Species.Any(member => member.RateIonsPerSecond > 0.0))
        {
            return;
        }

        throw new EinzelException(new EinzelError
        {
            Code = ErrorCodes.RegimeInvalid,
            Path = "/source/cloud/rate",
            Constraint = $"{asker} reads a transit time, and a continuous beam has none: an arrival is "
                + "timed from the start of the run and not from when that ion reached the source",
            Observed = new ObservedValue(model.Cloud.RateIonsPerSecond, "1/s"),
            Suggestion = "remove the rate to time a packet, or read what the fed instrument holds "
                + "and delivers from 'einzel run'",
        });
    }

    /// <summary>
    /// The warning a mixture earns when its source overlaps a conductor, or null when it does not.
    /// </summary>
    /// <remarks>One function for the sequenced and the unsequenced mixture run, so that the same
    /// document cannot warn in one and stay silent in the other.</remarks>
    internal static ValidityWarning? SeedOverlapWarning(
        IReadOnlyDictionary<string, double> seedLoss, double shapePopulation) =>
        seedLoss.Count == 0
            ? null
            : new ValidityWarning(
                "mixture.seed-overlaps-metal",
                "the source overlaps a conductor, so every species lost part of its seed to it "
                + $"before the run began: {string.Join(", ", seedLoss.Select(l => $"{l.Key} {l.Value / shapePopulation:P2}"))} "
                + "of each population",
                WarningSeverity.ValidityViolation);

    /// <summary>
    /// The warning a beam earns when part of it lands inside a conductor at the source, or null.
    /// </summary>
    internal static ValidityWarning? BeamInConductorWarning(DensitySource? beam) =>
        beam is null || beam.Fraction >= 0.999
            ? null
            : new ValidityWarning(
                "beam.source-in-conductor",
                $"{(1.0 - beam.Fraction).ToString("P1", System.Globalization.CultureInfo.InvariantCulture)} of the beam lands inside a conductor at the "
                + "source and is not added, so the rate reaching the gas is that much below the declared one; "
                + "move the source or narrow its spreads",
                WarningSeverity.Qualified);

    /// <summary>What a run with a beam says about it: how many ions arrived, and what was lost at the source.</summary>
    internal static IEnumerable<ValidityWarning> BeamWarnings(DensitySource? beam, double injected, double seconds)
    {
        if (beam is null)
        {
            yield break;
        }

        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        yield return new ValidityWarning(
            "beam.continuous",
            $"a continuous beam of {beam.IonsPerSecond.ToString("G4", invariant)} ions a second added "
            + $"{injected.ToString("G6", invariant)} ions over {(seconds * 1e6).ToString("G6", invariant)} us, on top "
            + "of the packet the run began with; every count this run reports is of the two together, and no "
            + "transit time is reported, since an arrival is timed from the start of the run and not from "
            + "when that ion reached the source",
            WarningSeverity.Provenance);

        if (BeamInConductorWarning(beam) is { } inMetal)
        {
            yield return inMetal;
        }
    }

    internal static DensityField Seed(CompiledModel model, Grid2D grid, bool cylindrical)
    {
        var density = new DensityField(grid, cylindrical);

        var population = model.Cloud.Population ?? Math.Max(1, model.Cloud.Ions);

        var centerX = model.SourcePosition.X;
        var centerY = model.SourcePosition.Y;

        // The spreads are declared transverse and longitudinal to the beam, and the
        // beam here runs along whichever axis the source direction mostly does.
        var alongX = Math.Abs(model.SourceDirection.X) >= Math.Abs(model.SourceDirection.Y);

        var spreadX = alongX ? model.Cloud.LongitudinalSpreadM : model.Cloud.TransverseSpreadM;
        var spreadY = alongX ? model.Cloud.TransverseSpreadM : model.Cloud.LongitudinalSpreadM;

        spreadX = Math.Max(spreadX, 0.5 * grid.SpacingX);
        spreadY = Math.Max(spreadY, 0.5 * grid.SpacingY);

        var total = 0.0;

        for (var j = 0; j < grid.CountY; j++)
        {
            var dy = (grid.Y(j) - centerY) / spreadY;

            for (var i = 0; i < grid.CountX; i++)
            {
                var dx = (grid.X(i) - centerX) / spreadX;
                var weight = Math.Exp(-0.5 * ((dx * dx) + (dy * dy)));

                density[i, j] = weight;
                total += weight * density.CellVolume(j);
            }
        }

        if (total <= 0.0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/position",
                Constraint = "the source is outside the region the density is tracked over",
                Suggestion = "move the source inside the density grid, or widen the grid",
            });
        }

        // Normalized so the field holds exactly the declared population, whatever
        // the grid did to the Gaussian at its edges.
        var scale = population / total;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                density[i, j] *= scale;
            }
        }

        return density;
    }

    /// <summary>
    /// One seeded density for each species of a mixture: the source's shape, emptied where it
    /// overlaps metal and scaled to each species' population.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One shape for them all, because one source emits them all: a mixture that seeded each
    /// species from its own geometry would be a model of several instruments.
    /// </para>
    /// <para>
    /// <b>The last species is seeded in the shape itself and every other in a copy of it</b>,
    /// so that no shape is held beside the densities made from it - one more density for the
    /// whole run, which the estimate does not bill and nothing reads again; unoptimized code
    /// keeps a local to the end of its method, and a mixture in a Debug build read 504 bytes a
    /// node where 496 are billed. Done here, in a frame of its own, so that what the shape has
    /// become is not reachable under its old name by the code that steps the species.
    /// </para>
    /// </remarks>
    /// <exception cref="EinzelException">The source seeds no density inside the tracked region.</exception>
    internal static (List<DensityField> Seeds, AbsorbingCells Absorbers, IReadOnlyDictionary<string, double> SeedLoss, double ShapePopulation)
        SeedEach(CompiledModel model, Grid2D grid, bool cylindrical)
    {
        var shape = Seed(model, grid, cylindrical);
        var shapePopulation = shape.Population();

        if (shapePopulation <= 0.0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source",
                Constraint = "the source seeded no density, so there is nothing to scale per species",
                Suggestion = "check the source position lies inside the tracked region",
            });
        }

        var (absorbers, seedLoss) = Absorb(model, grid, shape);
        var seeds = new List<DensityField>(model.Species.Count);

        for (var s = 0; s < model.Species.Count; s++)
        {
            var seeded = s == model.Species.Count - 1 ? shape : shape.Clone();
            var scale = model.Species[s].Population / shapePopulation;

            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    seeded[i, j] *= scale;
                }
            }

            seeds.Add(seeded);
        }

        return (seeds, absorbers, seedLoss, shapePopulation);
    }

    /// <summary>
    /// Whether any electrode claims a node of the density grid - which is whether a run keeps the
    /// map of which conductor owns each node (<see cref="Absorb"/> keeps it exactly then).
    /// </summary>
    /// <remarks>
    /// The estimate asks this rather than whether a solve declares an electrode at all: a grid
    /// that lies clear of every conductor builds the map, finds nothing in it, and lets it go.
    /// It stops at the first claim, and the scan visits only the nodes inside each electrode's
    /// own bounding box, so the answer costs a few nodes where a conductor reaches the grid and
    /// nothing where it does not.
    /// </remarks>
    internal static bool AnyElectrodeClaims(CompiledModel model, Grid2D grid) =>
        ConductorNodes(model, grid).Any();

    /// <summary>
    /// Every node of the density grid inside a conductor, electrode by electrode in declaration
    /// order and row by row within one - the one scan both <see cref="Absorb"/> and
    /// <see cref="AnyElectrodeClaims"/> read, so the map billed and the map kept cannot disagree.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <param name="grid">The density grid.</param>
    /// <returns>
    /// Each declaration's place among all of the model's electrodes, the electrode, and a node it
    /// contains; a node inside two comes once for each. The place, not the instance, says which
    /// declaration a node belongs to: two declarations may share one compiled electrode.
    /// </returns>
    /// <remarks>
    /// Only the nodes inside an electrode's bounding box, widened by a node each way, are asked:
    /// none outside it can be inside the conductor, and an edge profile, which holds no interior
    /// at all, is not asked about any.
    /// </remarks>
    internal static IEnumerable<(int Declaration, CompiledElectrode Electrode, int I, int J)> ConductorNodes(
        CompiledModel model, Grid2D grid)
    {
        var declaration = -1;

        foreach (var element in model.Fields)
        {
            foreach (var electrode in element.Solve?.Electrodes ?? [])
            {
                declaration++;

                if (Box(electrode) is not var (minX, minY, maxX, maxY))
                {
                    continue;
                }

                // Clamped as doubles before they become indices, so a box far off the grid - or one
                // without bounds - cannot overflow on the way.
                var fromI = (int)Math.Clamp(Math.Floor((minX - grid.X(0)) / grid.SpacingX) - 1.0, 0.0, grid.CountX);
                var toI = (int)Math.Clamp(Math.Ceiling((maxX - grid.X(0)) / grid.SpacingX) + 1.0, -1.0, grid.CountX - 1);
                var fromJ = (int)Math.Clamp(Math.Floor((minY - grid.Y(0)) / grid.SpacingY) - 1.0, 0.0, grid.CountY);
                var toJ = (int)Math.Clamp(Math.Ceiling((maxY - grid.Y(0)) / grid.SpacingY) + 1.0, -1.0, grid.CountY - 1);

                for (var j = fromJ; j <= toJ; j++)
                {
                    for (var i = fromI; i <= toI; i++)
                    {
                        if (electrode.Contains(grid.X(i), grid.Y(j)))
                        {
                            yield return (declaration, electrode, i, j);
                        }
                    }
                }
            }
        }
    }

    /// <summary>An electrode's bounding box, or null for one with no interior to contain a node.</summary>
    /// <param name="electrode">The electrode.</param>
    /// <returns>Its extent in meters, or null for an edge profile.</returns>
    /// <exception cref="InvalidOperationException">A shape this does not know.</exception>
    /// <remarks>
    /// A shape added to the format is refused here rather than given a box: the scan visits only
    /// what is inside it, so a guessed box would drop conductor nodes and an unbounded one would
    /// hide that the decision was never made.
    /// </remarks>
    internal static (double MinX, double MinY, double MaxX, double MaxY)? Box(CompiledElectrode electrode) =>
        electrode.Shape switch
        {
            ElectrodeShape.Rectangle => (electrode.MinX, electrode.MinY, electrode.MaxX, electrode.MaxY),
            ElectrodeShape.Disk => (
                electrode.CenterX - electrode.Radius,
                electrode.CenterY - electrode.Radius,
                electrode.CenterX + electrode.Radius,
                electrode.CenterY + electrode.Radius),
            ElectrodeShape.Polygon when electrode.Vertices.Count > 0 => (
                electrode.Vertices.Min(v => v.X),
                electrode.Vertices.Min(v => v.Y),
                electrode.Vertices.Max(v => v.X),
                electrode.Vertices.Max(v => v.Y)),
            ElectrodeShape.EdgeProfile or ElectrodeShape.Polygon => null,
            _ => throw new InvalidOperationException(
                $"electrode '{electrode.Name}' is a {electrode.Shape}, which the conductor scan has no bounding box for"),
        };

    /// <summary>
    /// The conductors, as cells that keep absorbing, plus whatever the seed already
    /// had inside them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ACC-5 wants transmission itemized by loss surface, and in this description a
    /// loss is density that flowed into metal rather than an ion that stopped moving.
    /// The mask is built once and handed to the solver, which empties those cells at
    /// every step - so an electrode is a boundary for the whole run rather than only
    /// for the seed. Before this, a funnel's rings shaped the field and then let the
    /// density pass straight through them, which made every diffusive transmission
    /// figure an upper bound with nothing saying so.
    /// </para>
    /// <para>
    /// The seed's own overlap is returned rather than discarded. It used to be
    /// silently deleted after the launched population had already been counted, so
    /// launched, collected, remaining and the named losses did not add up - and an
    /// itemization that does not add up is worse than none, because it reads as
    /// complete.
    /// </para>
    /// </remarks>
    internal static (AbsorbingCells Cells, IReadOnlyDictionary<string, double> SeedLoss) Absorb(
        CompiledModel model, Grid2D grid, DensityField density)
    {
        var names = new List<string>();
        // The size of the grid, so from the one place such arrays come from.
        var owner = GridArrays.New<int>(grid.CountX * grid.CountY);

        Array.Fill(owner, -1);

        var seedLoss = new Dictionary<string, double>(StringComparer.Ordinal);

        CompiledElectrode? current = null;
        var at = -1;
        var index = 0;
        var claimed = false;
        var screened = false;

        foreach (var (declaration, electrode, i, j) in ConductorNodes(model, grid))
        {
            // A new declaration: the last one is named if it claimed anything, and this one takes
            // the next name's index. By declaration, not by instance - two declarations sharing
            // one compiled electrode are two, as they were when each had a loop of its own.
            if (declaration != at)
            {
                if (claimed)
                {
                    names.Add(current!.Name);
                }

                current = electrode;
                at = declaration;
                index = names.Count;
                claimed = false;
            }

            var k = (j * grid.CountX) + i;

            // An ideal grid takes no ions and bills for none. It is still metal to the density's
            // own field, which is held at zero on it; an absorbing electrode over the same node
            // claims it as usual.
            if (electrode.Transparent)
            {
                if (owner[k] == -1)
                {
                    owner[k] = AbsorbingCells.Screen;
                    screened = true;
                }

                continue;
            }

            // First claim wins, so two overlapping electrodes do not
            // both bill for the same ions. Which one is arbitrary and
            // does not matter: the cell absorbs either way, and the
            // total is right.
            if (owner[k] >= 0)
            {
                continue;
            }

            owner[k] = index;
            claimed = true;

            if (density[i, j] > 0.0)
            {
                seedLoss[electrode.Name] =
                    seedLoss.GetValueOrDefault(electrode.Name)
                    + (density[i, j] * density.CellVolume(j));

                density[i, j] = 0.0;
            }
        }

        if (claimed)
        {
            names.Add(current!.Name);
        }

        return names.Count > 0 || screened
            ? (new AbsorbingCells(owner, names), seedLoss)
            : (AbsorbingCells.None, seedLoss);
    }

    /// <summary>
    /// What happens at each edge, from where the detector is.
    /// </summary>
    /// <remarks>
    /// The edge the detector faces collects; a cylindrical solve reflects at its
    /// axis, because there is nowhere for an ion on the axis to go; everything else
    /// absorbs. Reflecting where the instrument has a wall would make ions bounce
    /// off vacuum.
    /// </remarks>

    /// <summary>
    /// The density's own self-field, where the model asks for one, or null where it does not.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <param name="grid">The tracked region.</param>
    /// <param name="absorbers">The conductors inside it, which screen the self-potential.</param>
    /// <param name="edges">What each domain edge does, which decides its condition here.</param>
    /// <param name="species">The ion, for its charge.</param>
    /// <returns>The solver, or null.</returns>
    /// <remarks>
    /// Shared between the wholly diffusive path and a sequenced run's diffusive legs, because
    /// this is the seam that has been dropped four times in this project: a capability wired
    /// into one of the two and not the other gives a model that runs, answers, and quietly
    /// leaves out the physics it was asked for.
    /// </remarks>
    internal static Transport.Diffusion.DensitySelfField? SelfFieldFor(
        CompiledModel model,
        Grid2D grid,
        AbsorbingCells absorbers,
        DriftDiffusion.DomainEdges edges,
        IonSpecies species) =>
        model.ModelsMeanField
            ? new Transport.Diffusion.DensitySelfField(
                grid,
                model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical),
                absorbers,
                edges,
                species.ChargeSi)
            : null;

    /// <summary>What a mean-field run has to say about the charge it modeled.</summary>
    /// <param name="selfField">The solver the run used.</param>
    /// <param name="result">What the run produced.</param>
    /// <param name="gas">The gas, for its temperature.</param>
    /// <returns>The warnings, which is one.</returns>
    /// <remarks>
    /// Reported whether or not it crosses a threshold, per REG-2: a reader who sees a peak
    /// self-potential of a millivolt against a thermal 26 mV knows the packet's own charge was
    /// asked about and did not matter, and one who sees nothing cannot tell that from its
    /// never having been modeled. The comparison is against kT/q rather than against the
    /// applied field, because what the self-potential competes with in setting a held cloud's
    /// width is the thermal energy - a well is only as sharp as the temperature lets it be.
    /// </remarks>
    internal static List<ValidityWarning> SelfFieldWarnings(
        Transport.Diffusion.DensitySelfField selfField,
        DiffusionResult result,
        BackgroundGas gas)
    {
        const double Boltzmann = 1.380649e-23;
        const double Charge = 1.602176634e-19;

        var thermal = Boltzmann * gas.TemperatureK / Charge;
        var occupied = 0;
        var density = result.Density;

        for (var j = 0; j < density.Grid.CountY; j++)
        {
            for (var i = 0; i < density.Grid.CountX; i++)
            {
                if (density[i, j] > 0.0)
                {
                    occupied++;
                }
            }
        }

        var perCell = occupied > 0 ? result.Remaining / occupied : 0.0;

        var warnings = new List<ValidityWarning>();

        // `DensitySelfField` keeps its SolveReport with a comment saying it must not be
        // discarded, and until now nothing read it - so a self-potential that stopped short of
        // its tolerance was indistinguishable from one that met it. That is the seam this
        // project has dropped evidence at four times before, met a fifth, and in my own code
        // written the same night. A validity violation rather than provenance because an
        // unconverged self-field taints everything downstream of it: the drift, the exponent
        // the flux is built from, and the stability limit the step comes from are all built
        // from a potential that is not the one the charge actually raises.
        if (selfField.Report is { Converged: false } report)
        {
            warnings.Add(new ValidityWarning(
                "spacecharge.self-field-unconverged",
                $"the density's own potential stopped after {report.Cycles} V-cycles at a residual "
                + $"of {report.FinalResidual:E2} against an initial {report.InitialResidual:E2} - a "
                + $"convergence factor of {report.ConvergenceFactor:F3} - rather than reaching its "
                + "tolerance. Every quantity built from that potential carries the shortfall",
                WarningSeverity.ValidityViolation));
        }

        warnings.Add(
            new ValidityWarning(
                "spacecharge.mean-field",
                $"the density's own charge was solved as a potential on the tracked grid and added to the "
                + $"applied one: {result.SelfFieldSolves} solve(s), peak {result.PeakSelfPotentialVolts:G4} V "
                + $"against a thermal kT/q of {thermal:G4} V, so the packet's own charge is "
                + $"{result.PeakSelfPotentialVolts / thermal:G3} times the energy scale that sets a held "
                + $"cloud's width. The continuum treatment holds while a cell holds many ions, and here it "
                + $"holds about {perCell:G3} over {occupied} occupied cell(s) - where that falls below one "
                + "the field is being built from lumps rather than from a density, which is the same limit "
                + "the particle-in-cell deposit has. No bound is asserted on it, because none has been "
                + "measured",
                WarningSeverity.Provenance));

        return warnings;
    }

    internal static DriftDiffusion.DomainEdges EdgesFor(CompiledModel model, Grid2D grid)
    {
        var cylindrical = model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical);

        var axis = cylindrical || grid.OriginY >= 0.0 ? Escape.Reflecting : Escape.Absorbing;

        var normal = model.DetectorNormal;
        var alongX = normal.X != 0.0 && normal.Y == 0.0 && normal.Z == 0.0;
        var alongY = normal.Y != 0.0 && normal.X == 0.0 && normal.Z == 0.0 && !cylindrical;
        var face = alongX
            ? (normal.X < 0.0 ? grid.X(grid.CountX - 1) : grid.OriginX)
            : (normal.Y < 0.0 ? grid.Y(grid.CountY - 1) : grid.OriginY);
        var position = alongX ? model.DetectorPoint.X : model.DetectorPoint.Y;
        var scale = Math.Max(Math.Max(Math.Abs(face), Math.Abs(position)),
            Math.Max(grid.SpacingX, grid.SpacingY));
        if ((!alongX && !alongY) || Math.Abs(position - face) > 1e-12 * scale)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/detector",
                Constraint = "diffusive collection requires a detector coincident with a grid face and normal to it; cylindrical grids support axial detector planes only",
                Observed = new ObservedValue(position, "m"),
                Suggestion = "align the detector with the corresponding densityGrid boundary, or change that boundary to the detector position; internal and oblique detectors are not supported",
            });
        }

        // The detector normal points back toward the source, so the edge it faces is
        // the one in the opposite direction.
        var edges = Math.Abs(normal.X) >= Math.Abs(normal.Y)
            ? (normal.X < 0.0
                ? new DriftDiffusion.DomainEdges(Escape.Absorbing, Escape.Collecting, axis, Escape.Absorbing)
                : new DriftDiffusion.DomainEdges(Escape.Collecting, Escape.Absorbing, axis, Escape.Absorbing))
            : (normal.Y < 0.0
                ? new DriftDiffusion.DomainEdges(Escape.Absorbing, Escape.Absorbing, axis, Escape.Collecting)
                : new DriftDiffusion.DomainEdges(Escape.Absorbing, Escape.Absorbing, Escape.Collecting, Escape.Absorbing));

        return DetectorWindow(model, grid, cylindrical, alongX, axis == Escape.Reflecting) is { } window
            ? edges with { Window = window }
            : edges;
    }

    /// <summary>The code of the note that a density met a declared detector radius as a strip.</summary>
    internal const string RadiusAsStripCode = "detector.radius-as-strip";

    /// <summary>
    /// The part of the collecting face a declared detector radius leaves as detector, or
    /// null where none is declared or it covers the whole face.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A density is collected across a face of its grid, cell by cell, so the radius is
    /// honored there as a window on that face: a cell whose node lies farther than the
    /// radius from the detector point, measured along the face, gives its ions to the loss
    /// <c>missed the detector</c> and not to the collected count. That is the same sentence
    /// the trajectory mode says of an ion - it crossed the plane, outside the detector - so
    /// the extent is not declared and then dropped by one of the two modes.
    /// </para>
    /// <para>
    /// <b>Exact on a cylindrical grid</b>, whose face coordinate is the radius, provided the
    /// detector point is on the axis; off it the disk is not a figure of revolution and the
    /// model is refused. <b>A strip on a cross-section</b>, whose density is uniform along
    /// z and so has no third coordinate to measure a disk in:
    /// <see cref="DetectorWindowWarnings"/> says so on the run.
    /// </para>
    /// </remarks>
    private static DriftDiffusion.CollectingWindow? DetectorWindow(
        CompiledModel model, Grid2D grid, bool cylindrical, bool alongX, bool mirrored)
    {
        if (model.DetectorRadiusSi is not { } radius)
        {
            return null;
        }

        var point = model.DetectorPoint;
        var spacing = alongX ? grid.SpacingY : grid.SpacingX;

        if (cylindrical && Math.Sqrt((point.Y * point.Y) + (point.Z * point.Z)) > 1e-9 * spacing)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/detector/radius",
                Constraint = "on a cylindrical density grid a detector with a radius must be centered "
                    + "on the axis: a disk about an off-axis point is not a figure of revolution",
                Observed = new ObservedValue(Math.Sqrt((point.Y * point.Y) + (point.Z * point.Z)), "m"),
                Suggestion = "put /detector/planePoint on the axis, or omit /detector/radius",
            });
        }

        // A MIRRORED HALF COLLECTS FOR ITS IMAGE TOO. A cross-section whose grid starts at or
        // above y = 0 has a reflecting edge there, and every cell on the collecting face stands
        // for its mirror image as well - so a strip about a point off that edge would collect a
        // second strip about the point's image, roughly doubling the count, while a trajectory
        // run measures one disk. The window is the declared disk only when it is centered on
        // the mirror, and anything else is refused, as an off-axis disk on a cylindrical grid is.
        if (!cylindrical && mirrored && alongX && Math.Abs(point.Y - grid.OriginY) > 1e-9 * spacing)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/detector/radius",
                Constraint = "on a density grid that is a mirrored half - its lower y edge reflecting - a "
                    + "detector with a radius must be centered on that edge: every collected cell stands "
                    + "for its mirror image too, so a strip about any other point would also collect a "
                    + "second strip about the image",
                Observed = new ObservedValue(point.Y - grid.OriginY, "m"),
                Suggestion = "put /detector/planePoint's y on the density grid's minY, extend the grid "
                    + "below y = 0 so its lower edge absorbs, or omit /detector/radius",
            });
        }

        var center = cylindrical ? 0.0 : (alongX ? point.Y : point.X);
        var (low, high) = alongX
            ? (grid.OriginY, grid.Y(grid.CountY - 1))
            : (grid.OriginX, grid.X(grid.CountX - 1));

        // A node exactly on the edge of the disk is on the detector whichever way the last
        // bit of its coordinate fell.
        var halfWidth = radius + (1e-9 * spacing);

        return Math.Max(Math.Abs(low - center), Math.Abs(high - center)) <= halfWidth
            ? null
            : new DriftDiffusion.CollectingWindow(center, halfWidth, DetectorTally.MissedChannel);
    }

    /// <summary>
    /// What a diffusive run has to say about how it applied a declared detector radius:
    /// nothing, or the one note that a cross-section's density met it as a strip - whether
    /// the strip is narrower than the collecting face or covers all of it.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <param name="edges">The edges <see cref="EdgesFor"/> returned for it.</param>
    /// <returns>Empty, or the note.</returns>
    internal static IReadOnlyList<ValidityWarning> DetectorWindowWarnings(
        CompiledModel model, DriftDiffusion.DomainEdges edges)
    {
        if (model.DetectorRadiusSi is not { } radius
            || model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical))
        {
            return [];
        }

        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        // A STRIP WIDE ENOUGH TO COVER THE FACE IS STILL A STRIP. The density then loses
        // nothing to the radius, while a trajectory run of the same model rejects a crossing
        // whose z puts it outside the disk - so the two modes still count different detectors,
        // and the note is owed here as much as where the strip is narrower than the face.
        if (edges.Window is not { } window)
        {
            return
            [
                new ValidityWarning(
                    RadiusAsStripCode,
                    "the detector's radius of "
                    + $"{(radius * 1e3).ToString("G4", invariant)} mm reaches past both ends of the "
                    + "density grid's collecting face, so as a strip it covers the whole face and the "
                    + "density loses nothing to it. A cross-section's density is uniform along z and has "
                    + "no third coordinate to measure a disk in; a trajectory run of the same model "
                    + "measures the disk, and rejects a crossing whose z puts it outside, so the two "
                    + "modes do not count the same detector here",
                    WarningSeverity.Qualified),
            ];
        }

        return
        [
            new ValidityWarning(
                RadiusAsStripCode,
                "the detector's radius of "
                + $"{(radius * 1e3).ToString("G4", invariant)} mm was applied to the "
                + "density as a strip of that half-width about "
                + $"{(window.Center * 1e3).ToString("G4", invariant)} mm on the collecting face, not as a "
                + "disk: a cross-section's density is uniform along z and has no third coordinate to "
                + "measure a disk in. Density crossing the face outside the strip is the loss '"
                + DetectorTally.MissedChannel + "'. A trajectory run of the same model measures the "
                + "disk, so the two modes do not count the same detector here",
                WarningSeverity.Qualified),
        ];
    }

    /// <summary>
    /// What the effective-potential approximation is doing, and where it stops
    /// describing anything.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both reported whether or not they cross a threshold, per REG-2: a reader who
    /// sees a suppression of 0.98 knows the question was asked, and one who sees
    /// nothing cannot tell that from its not having been asked.
    /// </para>
    /// <para>
    /// The suppression is the interesting one. Every textbook writes the
    /// pseudopotential as q^2 E0^2 / (4 m Omega^2), and at the pressures these
    /// devices run at that is an overestimate by the factor reported here - the
    /// quiver is damped, so the round trip through the field gradient leaves less
    /// net force. Quoting the collisionless well for a funnel at a few mbar is a
    /// mistake this makes visible rather than one it commits.
    /// </para>
    /// </remarks>
    internal static List<ValidityWarning> EffectiveFieldWarnings(
        Transport.Diffusion.PonderomotiveField field, Grid2D grid)
    {
        var warnings = new List<ValidityWarning>();

        // The worst quiver anywhere on the grid, against the cell it sits in. The
        // effective potential averages over that excursion and only describes
        // something if the field is roughly linear across it.
        var worst = 0.0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                worst = Math.Max(
                    worst, field.QuiverAmplitude(new Vec3(grid.X(i), grid.Y(j), 0.0)));
            }
        }

        // The mesh that represents the FIELD, not the density grid. The average over an
        // excursion describes something if the field is roughly linear across it, and what
        // sets how finely the field is known is the solve it came from: a quiver larger than
        // a solve cell is being averaged over interpolation. An analytic field has no mesh
        // and reports an infinite resolution, so a purely analytic drive never trips this -
        // its validity is the adiabatic one, quiver against the scale the field itself varies
        // on, which for a quadrupole is a Mathieu q and is reported by the field. The density
        // grid used to stand in here, and a fine density grid then reported an RF as
        // unresolved when nothing about the field had changed.
        var cell = field.OscillatingResolutionLength;
        var mesh = double.IsFinite(cell)
            ? $"against the {cell * 1e3:G3} mm cell the oscillating field is resolved on"
            : "and the oscillating field is analytic, so there is no mesh it could exceed";

        warnings.Add(new ValidityWarning(
            "rf.effective-potential",
            $"the drive is modeled as an effective potential: the cycle-averaged well a slow ion "
            + $"feels, not the field at any instant. Collisions damp the quiver and weaken that well "
            + $"by a factor of {field.Suppression:G4} against the collisionless "
            + $"q^2 E^2 / (4 m Omega^2) that is usually quoted, at a momentum-transfer rate of "
            + $"{field.CollisionRateSi:G4} /s against a drive of {field.AngularFrequencySi:G4} rad/s. "
            + $"The largest quiver on this grid is {worst * 1e3:G3} mm, {mesh}",
            WarningSeverity.Provenance));

        if (worst > cell)
        {
            warnings.Add(new ValidityWarning(
                "rf.quiver-exceeds-mesh",
                $"the ion is swept {worst * 1e3:G3} mm back and forth by the drive, which is further "
                + $"than the {cell * 1e3:G3} mm cell the oscillating field is resolved on. Averaging "
                + "over an excursion only describes something if the field is roughly linear across "
                + "it, and here the excursion is larger than the mesh that represents the field. "
                + "Refine the density grid, or raise the drive frequency, or accept that the ion's "
                + "real motion is the whole story rather than a wobble about a drift",
                WarningSeverity.ValidityViolation));
        }

        return warnings;
    }

    /// <summary>
    /// What the neutral gas is doing, reported whether or not it is doing anything.
    /// </summary>
    /// <remarks>
    /// <para>
    /// GAS-1 asks a gas region for a bulk velocity field, and spec figure 4 makes it
    /// required rather than optional above about 1e-2 mbar. The specification is
    /// unusually direct about why: the field "is easy to omit and hard to notice
    /// missing: at funnel pressures the neutral jet off the inlet capillary drags
    /// ions and frequently dominates the axial DC gradient".
    /// </para>
    /// <para>
    /// So both cases are named. A model that declares a flow gets the number that
    /// says whether the gas or the field is carrying its ions; one that declares
    /// none, at a pressure where the specification says it should have, gets told -
    /// because a stationary gas is a modeling choice and it does not look like one
    /// in the output. It is exactly REG-2's argument: a reader who sees the ratio
    /// knows the question was asked, and one who sees nothing cannot tell that from
    /// its not having been asked.
    /// </para>
    /// </remarks>
    private static List<ValidityWarning> FlowWarnings(
        BackgroundGas gas,
        Mobility mobility,
        double strongestFieldSi,
        double pressureMbar,
        Grid2D grid)
    {
        var warnings = new List<ValidityWarning>();

        // An imported field covers the box it was solved on, and the tracked region
        // need not be the same box. Outside it the edge value continues, which is
        // right for a stream and wrong for the end of a jet - and nothing in the
        // samples says which. So the overhang is reported rather than absorbed: the
        // honest statement is how much of the answer was continued from an edge.
        if (gas.Flow is SampledGasFlow sampled)
        {
            var fraction = sampled.FractionOutside(
                new Vec3(grid.OriginX, grid.OriginY, 0.0),
                new Vec3(
                    grid.OriginX + (grid.SpacingX * (grid.CountX - 1)),
                    grid.OriginY + (grid.SpacingY * (grid.CountY - 1)),
                    0.0));

            warnings.Add(new ValidityWarning(
                "gas.flow-imported",
                $"the neutral velocity is read from an imported field spanning "
                + $"{sampled.MinimumSi.X * 1e3:G4} to {sampled.MaximumSi.X * 1e3:G4} mm axially and "
                + $"{sampled.MinimumSi.Y * 1e3:G4} to {sampled.MaximumSi.Y * 1e3:G4} mm across. "
                + (fraction > 0.0
                    ? $"{fraction:P1} of the tracked region lies outside it, where the edge value "
                        + "is continued rather than measured - right for a stream through a tube, "
                        + "wrong for the end of a jet, and the samples do not say which"
                    : "The tracked region lies wholly inside it"),
                fraction > 0.0 ? WarningSeverity.Qualified : WarningSeverity.Provenance));
        }

        // REG-2: reported whether or not it crosses a threshold. A reader who sees the
        // range knows the run was checked; one who sees nothing cannot tell that from
        // its not having been checked.
        if (gas.Density is SampledGasDensity graded)
        {
            var outside = graded.FractionOutside(
                new Vec3(grid.OriginX, grid.OriginY, 0.0),
                new Vec3(
                    grid.OriginX + (grid.SpacingX * (grid.CountX - 1)),
                    grid.OriginY + (grid.SpacingY * (grid.CountY - 1)),
                    0.0));

            var kt = Transport.Collisions.BackgroundGas.BoltzmannSi * gas.TemperatureK;
            var lowMbar = graded.LowestNumberDensitySi * kt / 100.0;
            var highMbar = graded.HighestNumberDensitySi * kt / 100.0;

            warnings.Add(new ValidityWarning(
                "gas.pressure-imported",
                $"the gas density is read from an imported field spanning {lowMbar:G4} to "
                + $"{highMbar:G4} mbar, a factor of "
                + $"{graded.HighestNumberDensitySi / graded.LowestNumberDensitySi:G3}. The "
                + $"declared pressure of {pressureMbar:G3} mbar is the reference the mobility "
                + "belongs to, and mobility goes as the reciprocal of density, so the ion drifts "
                + $"{pressureMbar / highMbar:G3} times as fast where the gas is densest and "
                + $"{pressureMbar / lowMbar:G3} times where it is thinnest. "
                + (outside > 0.0
                    ? $"{outside:P1} of the tracked region lies outside the field, where the edge "
                        + "value is continued rather than measured - and a pressure gradient is "
                        + "steepest at the ends of a pumped region, which is where continuing it "
                        + "is most likely to be wrong"
                    : "The tracked region lies wholly inside it"),
                outside > 0.0 ? WarningSeverity.Qualified : WarningSeverity.Provenance));
        }

        // The fastest the field can push an ion anywhere on this grid, which is what
        // a bulk gas speed has to be read against. Taken at the THINNEST gas, because
        // mobility goes as the reciprocal of density and the fastest drift is where
        // there is least to collide with - reading the declared mobility here would
        // understate it wherever the field is thinner than declared.
        // At zero field, so this changes only with the density and is bit-identical
        // to the zero-field mobility it used to read wherever no field is imported.
        var drift = mobility.At(
            0.0, gas.LowestNumberDensitySi, gas.NumberDensitySi) * strongestFieldSi;

        if (gas.IsFlowing)
        {
            var bulk = gas.FastestBulkSpeedSi;

            warnings.Add(new ValidityWarning(
                "gas.flow",
                $"the neutral gas moves at up to {bulk:G4} m/s, against a field drift of at most "
                + $"{drift:G4} m/s on this grid"
                + (drift > 0.0
                    ? $" - a ratio of {bulk / drift:G3}. "
                        + (bulk > drift
                            ? "The gas is carrying these ions, not the field"
                            : "The field dominates, and the flow is a correction")
                    : ". There is no field here, so the flow is the whole transport"),
                WarningSeverity.Provenance));

            return warnings;
        }

        if (pressureMbar > Transport.Collisions.RegimeDiagnostics.DiffusiveMbar)
        {
            warnings.Add(new ValidityWarning(
                "gas.stationary-above-flow-threshold",
                $"at {pressureMbar:G3} mbar this model's gas is standing still, and spec figure 4 "
                + $"puts a neutral velocity field among the things a description above "
                + $"{Transport.Collisions.RegimeDiagnostics.DiffusiveMbar:G1} mbar requires rather "
                + "than merely benefits from. At these pressures the jet off an inlet capillary "
                + "frequently dominates the axial DC gradient, so a stationary gas can understate "
                + "the transport badly - a funnel is pushed through by its gas, and this one is "
                + "not being pushed. Declare 'transport.gas.driftVelocity' if the instrument has a "
                + "flow through it",
                WarningSeverity.Qualified));
        }

        return warnings;
    }

    /// <summary>What a gas too thin for a density to describe earns, or null where it is not.</summary>
    internal static ValidityWarning? TooThin(BackgroundGas gas)
    {
        var pressureMbar = gas.PressureSi / 1e2;

        return pressureMbar >= RegimeDiagnostics.OverlapMbar ? null : new ValidityWarning(
            "regime.diffusion-below-validity",
            $"at {pressureMbar:G3} mbar an ion may cross this instrument without colliding at "
            + "all, and a density that diffuses is the wrong description of that. Trajectory "
            + "integration is the mode for this pressure",
            WarningSeverity.ValidityViolation);
    }

    /// <summary>Warnings a diffusive run carries, per REG-2 and TRN-1.</summary>
    private static List<ValidityWarning> RegimeWarnings(
        BackgroundGas gas,
        Mobility mobility,
        IElectrostaticField field,
        Grid2D grid,
        CompiledMobility declared)
    {
        var warnings = new List<ValidityWarning>();

        if (declared.Derived)
        {
            warnings.Add(new ValidityWarning(
                "mobility.derived",
                $"the mobility used, {mobility.ZeroFieldSi:G4} m^2/(V s), was derived from the gas "
                + "cross section by Mason-Schamp rather than declared. It carries the cross "
                + "section's uncertainty plus a first-order Chapman-Enskog approximation, and it "
                + "is field-independent, so it will overstate the drift wherever the ion is "
                + "heated. TRN-1 wants this measured and declared",
                WarningSeverity.Qualified));
        }

        var pressureMbar = gas.PressureSi / 1e2;

        if (TooThin(gas) is { } thin)
        {
            warnings.Add(thin);
        }

        // The worst reduced field anywhere on the grid, which is where a low-field
        // mobility stops describing the ion.
        var worst = 0.0;

        for (var j = 0; j < grid.CountY; j += 4)
        {
            for (var i = 0; i < grid.CountX; i += 4)
            {
                var point = new Vec3(grid.X(i), grid.Y(j), 0.0);
                var electric = field.ElectricFieldAt(in point);

                worst = Math.Max(worst, Math.Sqrt((electric.X * electric.X) + (electric.Y * electric.Y)));
            }
        }

        warnings.AddRange(FlowWarnings(gas, mobility, worst, pressureMbar, grid));

        // E/N is worst where the gas is thinnest, so the check reads the lowest
        // density in the field rather than the declared one. It pairs the strongest
        // field anywhere with the thinnest gas anywhere, which need not occur at the
        // same place - conservative on purpose, since this is a validity check and the
        // question it answers is whether the mobility is being extrapolated anywhere.
        // Identical to the declared density where no field is imported.
        var thinnest = gas.LowestNumberDensitySi;

        if (!mobility.IsWithinFit(worst, thinnest))
        {
            var townsend = worst / (thinnest * Mobility.Townsend);

            warnings.Add(new ValidityWarning(
                "mobility.outside-fit",
                $"the field reaches {townsend:G3} townsend somewhere on this grid, past the "
                + $"{mobility.ValidToTownsend:G3} the mobility was fitted to. Beyond it the ion is "
                + "heated by the field and drifts more slowly than a thermal mobility says - a "
                + "low-field value overstated the drift by 1.4 times at 166 townsend in this "
                + "engine's own cross-mode check",
                WarningSeverity.ValidityViolation));
        }

        return warnings;
    }

    /// <summary>How many cells the packet is wide, and whether that is enough.</summary>
    /// <param name="grid">The tracked grid.</param>
    /// <param name="seeded">The spread the run started with, in meters.</param>
    /// <param name="result">What the run did, for the density and the surviving population.</param>
    /// <param name="launched">Ions seeded, against which survival is judged.</param>
    /// <returns>One note on every run, and a violation where the mesh is too coarse.</returns>
    /// <remarks>
    /// <para>
    /// <b>REG-2's rule on a new quantity: reported whether or not it crosses a threshold.</b>
    /// A reader who sees eleven cells per sigma knows the width was checked; one who sees
    /// nothing cannot tell that from its not having been checked.
    /// </para>
    /// <para>
    /// <b>The threshold is measured rather than chosen.</b> On the shipped TIMS analyzer's own
    /// operating point, refining 256 to 512 to 1024 intervals gives arrival widths of 133.52,
    /// 114.55 and 107.31 us - an observed order of 1.39 extrapolating to 102.8 - at 2.7, 5.3
    /// and 10.6 cells per sigma. So about 30 percent wide at three cells, 11 percent at
    /// five, 4 percent at ten. Four cells is where the error passes a fifth, and that is the
    /// bar.
    /// </para>
    /// <para>
    /// <b>What this cannot see.</b> The packet is measured at its seed and at the end, and a
    /// TIMS analyzer's is narrowest in between, parked at its balance point - the equilibrium
    /// `sigma_z^2 = (kT/q)/|dE/dx|` the register carries, which is narrower than either. So
    /// this is a floor on the coarseness, not a certificate: a run that passes here may still
    /// have been under-resolved at its narrowest. Sampling every step would cost a full grid
    /// pass per step, which is the reason it is not done.
    /// </para>
    /// <para>
    /// <b>And the error is in the width alone.</b> The same refinement moves the elution
    /// voltage by 0.14 percent - 21.119, 21.141, 21.149 V - so a figure that is a position,
    /// a transit time or a transmission is not at risk here, and one that is a width or a
    /// resolving power is.
    /// </para>
    /// </remarks>
    private static List<ValidityWarning> ResolutionWarnings(
        Grid2D grid, (double X, double Y) seeded, DiffusionResult result, double launched)
    {
        // THE END STATE COUNTS ONLY IF IT IS STILL A PACKET. A run that collected almost
        // everything leaves a sliver against the collecting face, and a second moment taken
        // over that is the width of the residue rather than of anything that was ever an ion
        // cloud - which read as 0.3 cells on the corpus drift tube, where the seed is 3.2.
        // This project has met the same shape twice before, contouring a density orders below
        // one ion and reporting an onset from a Boltzmann tail.
        var survived = launched > 0.0 && result.Remaining / launched >= 0.01;

        var widths = survived
            ? new[] { seeded.X, result.Density.Spread().X }
            : [seeded.X];

        // The narrowest of the moments this can see, since that is the one the mesh has most
        // trouble with.
        var axial = widths.Where(w => w > 0.0).DefaultIfEmpty(0.0).Min();

        if (!(axial > 0.0))
        {
            return [];
        }

        var cells = axial / grid.SpacingX;

        var warnings = new List<ValidityWarning>
        {
            new(
                "diffusion.packet-resolution",
                $"the packet is {cells:F1} cells wide along the axis at its narrowest of the two "
                + $"instants this is measured at - {axial * 1e3:F4} mm of spread on a "
                + $"{grid.SpacingX * 1e3:F4} mm cell"
                + (survived
                    ? " - the seed and the end state"
                    : ", which is the seed alone: too little was left at the end for its "
                      + "width to be a packet's rather than a residue's")
                + ". Widths and resolving powers are the "
                + "figures this bears on; a position, a transit time or a transmission is not "
                + "at risk from it",
                WarningSeverity.Provenance),
        };

        if (cells < 4.0)
        {
            warnings.Add(new ValidityWarning(
                "diffusion.packet-under-resolved",
                $"{cells:F1} cells across the packet is too few for its width to be the "
                + "model's rather than the mesh's. Measured on the shipped TIMS analyzer: "
                + "2.7 cells gives an arrival width 30 percent wide, 5.3 gives 11 percent "
                + "and 10.6 gives 4, converging at an observed order of 1.39. Raise "
                + "'densityGrid.intervalsX' until the width stops moving - the elution "
                + "voltage will not move with it, so only the width and anything derived "
                + "from it is affected",
                WarningSeverity.ValidityViolation));
        }

        return warnings;
    }

}
