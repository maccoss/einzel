using Einzel.Core;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Transport;
using Einzel.Fields;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;

namespace Einzel.Commands;

/// <summary>One population at the end of one phase of a sequenced mixture run.</summary>
/// <param name="Name">Which population.</param>
/// <param name="Population">Real ions of it in the tracked region when the phase ended.</param>
/// <param name="CentroidMm">Where it was, x then y.</param>
/// <param name="SpreadMm">Its standard deviation, x then y, or null where none of it is left.</param>
/// <param name="Collected">Real ions of it that reached the detector during the phase.</param>
/// <param name="Injected">Real ions of it a beam added during the phase.</param>
public sealed record SpeciesPhase(
    string Name,
    double Population,
    IReadOnlyList<double> CentroidMm,
    IReadOnlyList<double>? SpreadMm,
    double Collected,
    double Injected);

/// <summary>What became of one population over a whole sequenced run.</summary>
/// <param name="Name">Which population.</param>
/// <param name="Mobility">The mobility it was stepped with, derived or declared.</param>
/// <param name="Launched">Real ions of it the run began with, as declared.</param>
/// <param name="Injected">Real ions of it a beam added over the run.</param>
/// <param name="Arrived">Real ions of it that reached the detector.</param>
/// <param name="Losses">Every other way it left, by named surface.</param>
/// <param name="Arrivals">When it arrived and how much, on the instrument's clock: its spectrum.</param>
/// <param name="FinalDensity">Its density when the run ended.</param>
public sealed record SequencedSpecies(
    string Name,
    CompiledMobility Mobility,
    double Launched,
    double Injected,
    double Arrived,
    IReadOnlyList<WeightedLoss> Losses,
    IReadOnlyList<(double TimeSeconds, double Ions)> Arrivals,
    DensityField FinalDensity);

/// <summary>
/// Several ion populations stepped together through a timeline (SEQ-1 for a mixture).
/// </summary>
/// <remarks>
/// <para>
/// What a mobility analyser exists to do is separate a mixture, and what a tandem one adds is
/// doing it while a beam keeps arriving. Both need the populations in one run: they share one
/// self-field, and a spectrum of one species at a time says nothing about how the others'
/// charge moved it.
/// </para>
/// <para>
/// <b>Every phase is diffusive</b> - validation refuses a mixture with a trajectory phase - so
/// there is no conversion here, only the walk: each phase hands its densities to the next.
/// Each species feels its own cycle-averaged well in a driven structure, built by the same
/// helper the single-species leg uses, and where the field moves over a phase each is
/// re-sampled every step from its own field at that instant.
/// </para>
/// <para>
/// The totals are reported in the shape a single-species sequenced run has, so everything
/// that reads one - the phase table, the checkpoint, the report - reads this; what is per
/// species rides beside them.
/// </para>
/// </remarks>
internal static class SequencedMixtureRun
{
    internal static SequencedOutcome Execute(
        CompiledModel model,
        IElectrostaticField field,
        BackgroundGas gas,
        IRunProgress? progress,
        int? phaseLimit,
        IReadOnlyList<double>? snapshotSeconds = null)
    {
        var grid = DiffusionRun.GridFor(model);
        var cylindrical = model.Fields.Any(f => f.Solve?.Symmetry == SolveSymmetry.Cylindrical);
        var count = model.Species.Count;

        var (seeds, absorbers, seedLoss, shapePopulation) = DiffusionRun.SeedEach(model, grid, cylindrical);
        var edges = DiffusionRun.EdgesFor(model, grid);
        var beams = DiffusionRun.BeamsFor(model, grid, cylindrical);

        var warnings = new List<ValidityWarning>();
        warnings.AddRange(DiffusionRun.DetectorWindowWarnings(model, edges));

        // The same two things the unsequenced mixture says of its source, from the same helpers.
        if (DiffusionRun.SeedOverlapWarning(seedLoss, shapePopulation) is { } overlap)
        {
            warnings.Add(overlap);
        }

        var snapshots = new List<DensitySnapshot>(snapshotSeconds?.Count ?? 0);

        var ions = new IonSpecies[count];
        var mobilities = new Mobility[count];
        var densities = new DensityField[count];
        var arrived = new double[count];
        var injected = new double[count];
        var lost = new Dictionary<string, double>[count];
        var arrivals = new List<(double TimeSeconds, double Ions)>[count];

        for (var s = 0; s < count; s++)
        {
            (ions[s], mobilities[s]) = DiffusionRun.MemberOf(model.Species[s], gas);
            densities[s] = seeds[s];
            lost[s] = new Dictionary<string, double>(StringComparer.Ordinal);
            arrivals[s] = [];

            // What the seed left in metal, scaled as the seed was: a loss with a name, so each
            // species' ledger closes on the population it declared.
            foreach (var (where, shapeIons) in seedLoss)
            {
                lost[s][where] = shapeIons * model.Species[s].Population / shapePopulation;
            }
        }

        var scheme = model.DensityStep.IsImplicit ? StepScheme.Implicit : StepScheme.Explicit;
        var gain = model.DensityStep.IsImplicit ? model.DensityStep.Gain : 1.0;

        var outcomes = new List<PhaseOutcome>(model.Phases.Count);
        var started = 0.0;
        var solves = 0;
        var peak = 0.0;

        for (var i = 0; i < model.Phases.Count; i++)
        {
            var phase = model.Phases[i];

            progress?.Entering(phase.Name, i + 1, model.Phases.Count, phase.DurationSeconds);

            var shared = SequencedRun.Instant(field, started, phase.EndsAtSeconds);
            var members = new List<MixtureMember>(count);
            var from = started;

            for (var s = 0; s < count; s++)
            {
                var species = ions[s];
                var mobility = mobilities[s];

                var seen = shared;
                var effective = DiffusionRun.Effective(ref seen, species, mobility, gas, started);

                if (effective is not null)
                {
                    foreach (var warning in DiffusionRun.EffectiveFieldWarnings(effective, grid))
                    {
                        if (!warnings.Any(w => w.Code == warning.Code))
                        {
                            warnings.Add(warning);
                        }
                    }
                }

                // Whether the field this species steps through moves over the phase, asked as the
                // single-species leg asks it: of the cycle average, one tick inside the end.
                Func<double, IElectrostaticField>? fieldAt = null;

                if (field is ITimeVaryingField
                    && SequencedRun.Moves(
                        field, densities[s], grid, started, started + phase.DurationSeconds, species, mobility, gas))
                {
                    fieldAt = elapsed =>
                    {
                        var now = SequencedRun.Instant(field, from + elapsed);
                        _ = DiffusionRun.Effective(ref now, species, mobility, gas, from + elapsed);
                        return now;
                    };
                }

                members.Add(new MixtureMember(
                    model.Species[s].Name, species, mobility, densities[s], seen, fieldAt, beams[s]));
            }

            var selfField = DiffusionRun.SelfFieldFor(model, grid, absorbers, edges, ions[0]);

            // The instants this phase answers for, on its own clock: half-open at its end, the
            // last phase unbounded, and one landing on its start snapped to it - the rules the
            // single-ion walk follows, for the reasons it gives.
            var last = i == model.Phases.Count - 1;
            var mine = snapshotSeconds?
                .Where(at => at >= started && (last || at < phase.EndsAtSeconds))
                .Select(at => at - started <= Math.Abs(phase.DurationSeconds) * 1e-9 ? 0.0 : at - started)
                .ToList();

            var result = MixtureDiffusion.Run(
                members, shared, gas, phase.DurationSeconds, edges, absorbers,
                scheme: scheme, stepGain: gain, selfField: selfField, progress: progress,
                snapshotSeconds: mine is { Count: > 0 } ? mine : null);

            foreach (var shot in result.Snapshots)
            {
                snapshots.Add(new DensitySnapshot(
                    started + shot.RequestedSeconds, started + shot.AtSeconds, Sum(shot.Densities, grid)));
            }

            // An instant at the very end of the phase is served by what the phase ended with,
            // where the steps landed a rounding short of it.
            if (mine is { Count: > 0 } && result.Snapshots.Count < mine.Count)
            {
                var served = result.Snapshots.Select(s => s.RequestedSeconds).ToHashSet();

                foreach (var at in mine.Where(at => !served.Contains(at)
                    && at <= result.ElapsedSeconds + (Math.Abs(phase.DurationSeconds) * 1e-9)))
                {
                    snapshots.Add(new DensitySnapshot(
                        started + at,
                        started + result.ElapsedSeconds,
                        Sum([.. result.Species.Select(member => member.Density)], grid)));
                }
            }

            solves += result.SelfFieldSolves;
            peak = Math.Max(peak, result.PeakSelfPotentialVolts);

            var rows = new List<SpeciesPhase>(count);
            var held = 0.0;
            var collected = 0.0;
            var added = 0.0;
            var weightedX = 0.0;
            var weightedY = 0.0;
            var secondX = 0.0;
            var secondY = 0.0;

            for (var s = 0; s < count; s++)
            {
                var member = result.Species[s];

                densities[s] = member.Density;
                arrived[s] += member.Collected;
                injected[s] += member.Injected;

                foreach (var (where, amount) in member.Losses)
                {
                    lost[s][where] = lost[s].GetValueOrDefault(where) + amount;
                }

                foreach (var (at, amount) in member.Arrivals)
                {
                    arrivals[s].Add((started + at, amount));
                }

                var (cx, cy) = member.Density.Centroid();
                var (sx, sy) = member.Density.Spread();

                rows.Add(new SpeciesPhase(
                    member.Name, member.Population, [cx * 1e3, cy * 1e3],
                    member.Population > 0.0 ? [sx * 1e3, sy * 1e3] : null,
                    member.Collected, member.Injected));

                held += member.Population;
                collected += member.Collected;
                added += member.Injected;
                weightedX += member.Population * cx;
                weightedY += member.Population * cy;

                // Second moments about the origin, so the pooled width is of the summed density.
                if (member.Population > 0.0)
                {
                    secondX += member.Population * ((sx * sx) + (cx * cx));
                    secondY += member.Population * ((sy * sy) + (cy * cy));
                }
            }

            IReadOnlyList<double>? pooled = null;

            if (held > 0.0)
            {
                var meanX = weightedX / held;
                var meanY = weightedY / held;

                pooled =
                [
                    Math.Sqrt(Math.Max(0.0, (secondX / held) - (meanX * meanX))) * 1e3,
                    Math.Sqrt(Math.Max(0.0, (secondY / held) - (meanY * meanY))) * 1e3,
                ];
            }

            outcomes.Add(new PhaseOutcome(
                phase.Name, phase.Mode, phase.DurationSeconds, phase.EndsAtSeconds,
                held, 0,
                held > 0.0 ? [weightedX / held * 1e3, weightedY / held * 1e3] : [0.0, 0.0],
                pooled, false, 0, [],
                result.Assemblies, 0,
                model.ModelsMeanField ? result.SelfFieldSolves : null,
                model.ModelsMeanField ? result.PeakSelfPotentialVolts : null,
                result.Steps,
                added > 0.0 ? added : null)
            {
                Species = rows,
            });

            progress?.Completed(outcomes[^1]);
            started = phase.EndsAtSeconds;

            if (phaseLimit is { } limit && outcomes.Count >= limit)
            {
                break;
            }
        }

        warnings.Add(new ValidityWarning(
            "mixture.populations",
            $"{count} ion populations were stepped together through {outcomes.Count} phase(s), sharing "
            + "one field and one step. They are coupled through the potential their total charge raises "
            + "and through nothing else, "
            + (model.ModelsMeanField
                ? $"and that field was solved {solves} time(s), peaking at {peak:G4} V"
                : "and no mean field was asked for - so on this run they are independent, and the "
                  + "result is what several separate runs would give"),
            WarningSeverity.Provenance));

        if (injected.Any(amount => amount > 0.0))
        {
            warnings.Add(new ValidityWarning(
                "beam.continuous",
                "a continuous beam added "
                + string.Join(", ", Enumerable.Range(0, count)
                    .Where(s => injected[s] > 0.0)
                    .Select(s => string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"{injected[s]:G6} ions of '{model.Species[s].Name}'")))
                + " on top of the packets the run began with; every count this run reports is of the "
                + "two together, and an arrival is timed from the start of the run, not from when that "
                + "ion reached the source",
                WarningSeverity.Provenance));

            if (DiffusionRun.BeamInConductorWarning(beams.FirstOrDefault(beam => beam is not null)) is { } inMetal)
            {
                warnings.Add(inMetal);
            }
        }

        var total = Sum(densities, grid);

        var lostTotal = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var ledger in lost)
        {
            foreach (var (where, amount) in ledger)
            {
                lostTotal[where] = lostTotal.GetValueOrDefault(where) + amount;
            }
        }

        var species_ = new List<SequencedSpecies>(count);

        for (var s = 0; s < count; s++)
        {
            species_.Add(new SequencedSpecies(
                model.Species[s].Name,
                model.Species[s].SteppedMobility with { ZeroFieldSi = mobilities[s].ZeroFieldSi },
                model.Species[s].Population,
                injected[s],
                arrived[s],
                [.. lost[s].OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new WeightedLoss(pair.Key, pair.Value))],
                arrivals[s],
                densities[s]));
        }

        return new SequencedOutcome(
            outcomes,
            0,
            warnings,
            arrived.Sum(),
            [.. lostTotal.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new WeightedLoss(pair.Key, pair.Value))],
            [.. arrivals.SelectMany(list => list).OrderBy(entry => entry.TimeSeconds)])
        {
            FinalDensity = total,
            Snapshots = snapshots,
            PhasesDeclared = model.Phases.Count,
            Species = species_,
        };
    }

    /// <summary>The populations' densities added together: where any ion is, whichever it is.</summary>
    private static DensityField Sum(IReadOnlyList<DensityField> densities, Einzel.Fields.Solved.Grid2D grid)
    {
        var total = densities[0].Clone();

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
}
