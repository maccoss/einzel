using Einzel.Core.Model;
using System.Globalization;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Cli;

public static partial class Program
{
    /// <summary>The model's declared parameter surface, and whether it validates.</summary>
    /// <remarks>
    /// <para>
    /// <b>A verb rather than a shell method, because AGT-2 says nothing exists only in
    /// the shell.</b> The window needs this to build a model tree without parsing the
    /// document itself, which UI-1 forbids it from knowing how to do - and an agent needs
    /// exactly the same thing for exactly the same reason. `einzel schema` says what a
    /// model <em>may</em> contain; this says what one <em>does</em>.
    /// </para>
    /// <para>
    /// It answers for a document that does not validate too, with the errors alongside.
    /// That is what live validation needs: a person editing a parameter into an invalid
    /// state must still see the tree, rather than have it vanish until they undo what
    /// they typed.
    /// </para>
    /// </remarks>
    private static int Outline(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel outline <model.json> [--set <parameter or setting>=<value>]... [--json] [--dry-run]");

            return (int)ExitCode.ValidationFailure;
        }

        var model = options.Positional[0];

        // Setting one is the same verb, because reading the knobs and turning one are the
        // same conversation. The value is in the parameter's own declared unit: a person
        // editing a 5 mm radius types 7, and demanding 0.007 would ask them to do the
        // conversion the format exists to make unnecessary.
        // `--set` with nothing after it never reaches here: it is a flag that takes a value
        // given none, which the command line refuses for every verb before the verb runs.
        // Every occurrence, not the last. `--set a=1 --set b=2` under a last-wins read
        // applies b, drops a, exits 0 and says nothing - which is how an agent that
        // batched two edits lost one and believed both had landed.
        var assignments = options.Values("set");

        // What a dry run outlines: the document it would have written, so it reports the
        // same bounds and errors - and exits the same way - as the run that writes.
        string? wouldWrite = null;

        // What the written parameters held before, so an edit that leaves the model invalid can
        // say how to put it back.
        var putBack = new List<string>();

        if (assignments.Count > 0)
        {
            var edited = File.ReadAllText(Path.GetFullPath(model));
            var original = edited;
            var applied = new List<(string Name, string Value)>(assignments.Count);

            // A gas brings what else is a gas's with it, and so goes before anything given beside it.
            foreach (var assignment in assignments.OrderBy(a => GasIn(a) is null))
            {
                var split = assignment?.IndexOf('=', StringComparison.Ordinal) ?? -1;

                if (assignment is null || split <= 0)
                {
                    Refuse(options, "set", $"--set takes <parameter>=<value>, for example --set inscribedRadius=7, and '{assignment}' is not that");
                    return (int)ExitCode.ValidationFailure;
                }

                var name = assignment[..split];

                var value = assignment[(split + 1)..];

                // A parameter is a number, and the model's other settings know what each takes.
                if (!ModelSettings.Is(name))
                {
                    if (!TryNumber(value, out var number))
                    {
                        Refuse(
                            options,
                            "set",
                            $"'{value}' is not a number. The value is in the "
                            + "parameter's own declared unit, so write the magnitude alone");

                        return (int)ExitCode.ValidationFailure;
                    }

                    value = number.ToString("R", CultureInfo.InvariantCulture);
                }

                edited = OutlineCommand.With(model, name, value, edited);
                applied.Add((name, value));
            }

            var aside = assignments.Select(GasIn).LastOrDefault(g => g is not null) is { } gas
                ? ModelSettings.WithTheGas(edited, gas, [.. applied.Select(a => a.Name)]) : [];

            // CLI-4: --dry-run says what would be written and writes nothing. This wrote,
            // and two agents in the acceptance run hit it - one of them lost a model
            // mid-task to the flag they had reached for in order to be careful. A
            // --dry-run that mutates is worse than none, because it is the flag people
            // use when they want to be safe.
            if (options.Has("dry-run"))
            {
                foreach (var (name, value) in applied)
                {
                    Console.Error.WriteLine(
                        $"would set {name} to {Shown(value)}");
                }

                Aside(aside);
                Console.Error.WriteLine($"would write {model} - nothing was written");
                wouldWrite = edited;
            }
            else
            {
                var previous = OutlineCommand.Execute(model);

                foreach (var name in applied.Select(a => a.Name).Distinct(StringComparer.Ordinal))
                {
                    if (previous.Parameters.FirstOrDefault(p => p.Name == name) is { Value: { } old })
                    {
                        putBack.Add("--set " + ShellWord(string.Create(CultureInfo.InvariantCulture, $"{name}={old:R}")));
                    }
                }

                // A setting may have brought a block with it that the model did not have, and going back takes that
                // out. Where nothing spells the way back there is no line, rather than one that goes somewhere else.
                if (applied.Any(a => ModelSettings.Is(a.Name)))
                {
                    putBack = [.. (OutlineCommand.SetsBetween(edited, original) ?? [])
                        .Select(s => "--set " + ShellWord($"{s.Name}={s.Value}"))];
                }

                File.WriteAllText(Path.GetFullPath(model), edited);

                // A mutating command whose output is indistinguishable from a read-only
                // one is how an edit goes unnoticed, and it is what made the dry-run bug
                // invisible for three commands.
                foreach (var (name, value) in applied)
                {
                    Console.Error.WriteLine(
                        $"set {name} to {Shown(value)}");
                }

                Aside(aside);
                Console.Error.WriteLine($"wrote {model}");
            }
        }

        static void Aside(IReadOnlyList<string> notes)
        {
            foreach (var note in notes)
            {
                Console.Error.WriteLine($"note: {note}");
            }
        }

        static NamedGas? GasIn(string? assignment) =>
            assignment?.IndexOf('=', StringComparison.Ordinal) is > 0 and var at && ModelSettings.IsGasMass(assignment[..at]) ? NamedGas.Called(assignment[(at + 1)..]) : null;

        var outline = OutlineCommand.Execute(model, wouldWrite);

        // Exit 1 after a write reads as "the edit failed" and it did not: the value is in the
        // file, because a model is allowed to be invalid while it is being edited (taint, never
        // block). Said once, on stderr in both modes, with the command that undoes it.
        if (assignments.Count > 0 && !outline.Valid)
        {
            Console.Error.WriteLine(
                options.Has("dry-run")
                    ? "the edit would leave the model failing validation, so this exits 1 as the write would"
                    : "the edit was written, and the model now fails validation: exit 1 reports the model, "
                        + "not a failed edit"
                        + (putBack.Count > 0
                            ? $". To put it back: einzel outline {ShellWord(model)} {string.Join(' ', putBack)}"
                            : string.Empty));
        }

        if (options.Has("json"))
        {
            Console.Out.Write(CommandJson.Write(outline));

            return (int)(outline.Valid ? ExitCode.Success : ExitCode.ValidationFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        Console.Out.WriteLine($"{outline.Name ?? "(unnamed)"}  schema {outline.SchemaVersion}");

        foreach (var parameter in outline.Parameters)
        {
            // The value and its unit are two halves of one statement and never appear
            // apart, which is GRD-1's habit applied to an input rather than a result.
            var shown = parameter.Expression is { } expression
                ? expression
                : parameter.Value is { } given ? InFull(given) : string.Empty;

            var bounds = OutlineCommand.BoundsText(parameter);

            Console.Out.WriteLine(string.Create(
                invariant,
                $"  {parameter.Name,-20} {shown,-32} {parameter.Unit,-8}"
                + $"{(bounds is null ? string.Empty : "  " + bounds)}"
                + $"{(parameter.Editable ? string.Empty : "  (derived)")}"
                + $"{(parameter.HeldByPhases ? "  (every phase sets its own)" : string.Empty)}"));
        }

        // What the model gives outside its parameters, and is set by the path in front of it.
        foreach (var group in outline.Settings.GroupBy(s => s.Group))
        {
            Console.Out.WriteLine();
            Console.Out.WriteLine(group.Key.ToLowerInvariant());

            foreach (var setting in group)
            {
                var shown = setting.Expression
                    ?? setting.Choice
                    ?? (setting.Value is { } number ? InFull(number) : null)
                    ?? "-";

                Console.Out.WriteLine(
                    $"  {setting.Path,-34} {shown,-18} {(setting.Unit == "1" ? string.Empty : setting.Unit),-8}"
                    + (setting.Choices is { } words ? "  " + string.Join(" | ", words)
                        : setting.SetBy is { } by ? $"  (sets {by})"
                        : !setting.Editable ? "  (derived)"
                        : !setting.Declared ? "  (not declared)"
                        : string.Empty)
                    + (setting.Reads is { } reads ? $"  ({reads})" : string.Empty));
            }
        }

        if (outline.Valid)
        {
            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine();

        foreach (var error in outline.Errors)
        {
            Console.Error.WriteLine($"  [{error.Code}] {error.Path}: {error.Constraint}");
        }

        return (int)ExitCode.ValidationFailure;
    }

    /// <summary>A value just set, as a person reads it: a number as the model has it, a word as it is.</summary>
    private static string Shown(string value) => CommandNumber.Parses(value, out var number) ? InFull(number) : value;

    // To six figures a seed read 2.02401E+07, which typed back is another seed.
    private static string InFull(double value) => Math.Abs(value) < 1e15 && value == Math.Truncate(value)
        ? (value + 0.0).ToString("0", CultureInfo.InvariantCulture)
        : value.ToString("G15", CultureInfo.InvariantCulture);

    private static int Validate(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel validate <model.json> [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = RunCommand.Validate(options.Positional[0]);

        if (options.Has("json"))
        {
            Console.Out.Write(CommandJson.Write(outcome));
            return (int)outcome.ExitCode;
        }

        if (outcome.Valid)
        {
            Console.Out.WriteLine($"OK  {outcome.ModelPath}");
            Console.Out.WriteLine($"    schema {outcome.SchemaVersion}, {outcome.ModelHash}");
            return (int)ExitCode.Success;
        }

        Console.Error.WriteLine($"{outcome.Errors.Count} problem(s) in {outcome.ModelPath}:");
        Console.Error.WriteLine();

        for (var i = 0; i < outcome.Errors.Count; i++)
        {
            WriteError(outcome.Errors[i], outcome.Lines[i]);
        }

        return (int)outcome.ExitCode;
    }

    private static int Run(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel run <model.json> [--vtu] [--json] [--project <dir>] "
                + "[--progress <seconds>]");
            return (int)ExitCode.ValidationFailure;
        }

        var modelPath = Path.GetFullPath(options.Positional[0]);
        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);
        var project = new ProjectLayout(root);

        // WATCHED BY DEFAULT, and that is the decision rather than the plumbing. A flag
        // somebody has to remember is a flag that is not set on the run that gets killed -
        // and three attempts at the TIMS front-end sequence were lost with nothing on disk
        // to say how far they had got, the last of them to a Windows update. Thirty
        // seconds, so a run of a few seconds says one thing and an eight-hour run says a
        // thousand; `--progress 0` asks for silence.
        if (!TryProgress(options, out var progress))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var (run, validation) = RunCommand.Execute(
            modelPath,
            project,
            exportVtu: options.Has("vtu"),
            timestampUtc: DateTimeOffset.UtcNow,

            // Diagnostics on stderr (CLI-2), so a caller piping `--json` gets the result
            // document and nothing else however long the run took to produce it.
            progress: progress);

        if (run is null)
        {
            if (options.Has("json"))
            {
                Console.Out.Write(CommandJson.Write(validation));
            }
            else
            {
                Console.Error.WriteLine($"{validation.Errors.Count} problem(s) in {validation.ModelPath}:");
                Console.Error.WriteLine();

                foreach (var error in validation.Errors)
                {
                    WriteError(error);
                }
            }

            return (int)validation.ExitCode;
        }

        if (options.Has("json"))
        {
            Console.Out.Write(CommandJson.Write(run));
        }
        else
        {
            WriteRun(run);
        }

        // A regime violation outranks an incomplete flight, because it explains it:
        // an ion that never reaches the detector at 1 mbar has not failed to
        // converge, it has been described by the wrong physics. CLI-3 gives the two
        // distinct codes so a caller can tell them apart without parsing anything,
        // and REG-2 is what code 2 is for.
        if (run.FlightTime.Warnings.Any(
            w => w.Code.StartsWith("regime.", StringComparison.Ordinal)
                && w.Severity == nameof(WarningSeverity.ValidityViolation)))
        {
            return (int)ExitCode.RegimeViolation;
        }

        // A run that ended anywhere but the detector is a convergence failure, not
        // a success with a caveat. A diffusive run has no detector to end at - it
        // evolves a density for the declared time and reports where the ions went -
        // so it succeeds by finishing, and what it transmitted is a figure rather
        // than an outcome. A sequenced run is the same: it succeeds by completing its
        // sequence, and where the ions went is in the phase table.
        //
        // This list is now three long, and every entry was added after a working run
        // reported itself as a failure - the diffusive one, then this. A run that
        // finished what it was asked to do is a success, and the thing to ask is
        // whether it finished rather than which mode it was in.
        // The question, rather than a list of the outcome names that answered it when
        // this line was written. That list had to be widened once for diffusive runs and
        // once for sequenced ones, and still called six of the thirty-seven shipped
        // examples failures - three traps and thermalizations ending at their declared
        // hold, and three deliberate losses that are the control halves of pairs.
        return run.Completed ? (int)ExitCode.Success : (int)ExitCode.ConvergenceFailure;
    }

    private static void WriteRun(RunOutcome run)
    {
        var invariant = CultureInfo.InvariantCulture;

        // Several species flown as trajectories: each is a single-ion run and is printed as
        // one, under its name. The run as a whole has no flight time to print above them.
        if (run.Flown is { } flown)
        {
            foreach (var member in flown)
            {
                var sign = member.ChargeNumber > 0 ? "+" : string.Empty;
                var count = member.Population is { } population
                    ? string.Create(invariant, $", {population:G6} ions")
                    : string.Empty;

                var from = member.SourcePositionMm is { Count: 3 } at
                    ? string.Create(invariant, $", from its own source at ({at[0]:G6}, {at[1]:G6}, {at[2]:G6}) mm")
                    : string.Empty;

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"species       {member.Name}: m/z {member.MassToChargeDa:G9}, charge {sign}{member.ChargeNumber}{count}{from}"));

                WriteRun(new RunOutcome
                {
                    Manifest = run.Manifest,
                    FlightTime = member.FlightTime,
                    Outcome = member.Outcome,
                    Completed = member.Completed,
                    FinalPositionMm = member.FinalPositionMm,
                    MaximumRelativeEnergyDrift = member.MaximumRelativeEnergyDrift,
                    Regime = member.Regime,
                    AcceptedSteps = member.AcceptedSteps,
                    AnalyticDriftDistanceM = member.AnalyticDriftDistanceM,
                    Artifacts = [],
                    HasFlightTime = true,
                    Ensemble = member.Ensemble,
                    Recorded = member.Recorded,
                });
            }

            // What is about the run and not about one species of it; each species' own
            // warnings were printed with it.
            foreach (var warning in run.FlightTime.Warnings.Where(w => w.Code.StartsWith("mixture.", StringComparison.Ordinal)))
            {
                var stream = warning.Suppressible ? Console.Out : Console.Error;
                stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
            }

            Console.Out.WriteLine();

            foreach (var artifact in run.Artifacts)
            {
                Console.Out.WriteLine($"wrote {artifact}");
            }

            return;
        }
        var flight = run.FlightTime;
        var halfWidth = (flight.Uncertainty.Upper - flight.Uncertainty.Lower) / 2.0;

        // A density has no flight time, no energy drift and no final position: it
        // is a field over a whole grid, not an ion with a history. Those three
        // lines used to be printed anyway - the flight time as "NaN +/- NaN", and
        // the final position by indexing an empty list, which threw and reported a
        // diffusive run as a defect in einzel.
        //
        // Absent rather than not-a-number, which is the rule the rest of this surface
        // already follows: a reader cannot tell a missing measurement from a failed one
        // if both print the same way.
        //
        // Asked of the run rather than derived from which blocks it filled. This line was
        // `run.Diffusion is null`, then `run.Diffusion is null && run.Sequence is null` -
        // each revision adding the mode that had just been caught printing
        // `flight time NaN +/- NaN`, and a mixture would have been the third addition. A
        // list of the modes known when the line was written is not the question it is
        // asking, so the run answers the question instead.
        var trajectory = run.HasFlightTime;

        if (trajectory)
        {
            // GRD-1 in the terminal: the value never appears without what qualifies
            // it. ASCII rather than a plus-minus sign, because the console encoding
            // is not ours to assume and a mangled character in a reported
            // uncertainty is exactly the wrong place to be clever.
            Console.Out.WriteLine(string.Create(
                invariant,
                $"flight time   {flight.Value:F6} +/- {halfWidth:G3} {flight.Unit}"));
        }

        // A null observed order means the refinements agreed to the last bit, so
        // there is no order to report. Saying "converged to round-off" is the
        // honest rendering; printing an empty number would read as a missing
        // measurement rather than a perfect one.
        var convergence = flight.Evidence.ObservedOrder is { } order
            ? string.Create(invariant, $"observed order {order:G3} of {flight.Evidence.NominalOrder:G3}")
            : "residual at round-off, no order to resolve";

        if (trajectory)
        {
            Console.Out.WriteLine(
                $"              {flight.Evidence.Kind} in {flight.Evidence.Measure}, {convergence}");

            // Which of the two error sources the interval is made of. It carried the
            // integrator's alone and read as both; on a solved model the mesh is usually
            // the larger by orders of magnitude, so the split is printed rather than left
            // for a reader to infer from the width.
            if (flight.Evidence is { MeshResidual: { } meshResidual, Residual: { } integratorResidual })
            {
                var scale = Einzel.Core.Units.UnitRegistry.Resolve(flight.Unit).SiFactor;

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"              interval = integrator {integratorResidual / scale:G3} + mesh "
                    + $"{meshResidual / scale:G3} {flight.Unit}; the {flight.Evidence.Dominant} dominates"));
                Console.Out.WriteLine($"              mesh: {flight.Evidence.MeshMeasure}");
            }

            // Said in words rather than printed as NaN. There are two ways to have no
            // energy invariant to measure - a driven field does work deliberately, and an
            // ion launched at rest at zero potential has no scale to be relative to - and
            // both used to reach this line as a number that meant nothing.
            Console.Out.WriteLine(
                double.IsNaN(run.MaximumRelativeEnergyDrift)
                    ? "energy drift  not measured: no conserved scale, because the field "
                      + "does work or the ion started at rest at zero potential"
                    : string.Create(
                        invariant,
                        $"energy drift  {run.MaximumRelativeEnergyDrift:E2} relative (ACC-4 budget 1e-6)"));
        }

        if (run.Sequence is null)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"steps         {run.AcceptedSteps}, {run.AnalyticDriftDistanceM:F4} m advanced analytically"));
        }

        if (run.FinalPositionMm.Count > 0)
        {
            // A sequenced run has no single ion, so what this is is the packet's center
            // - said in the label rather than left for the reader to assume.
            var what = run.Sequence is null ? "final x      " : "packet center";

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{what} {run.FinalPositionMm[0]:F6} mm"));
        }

        if (run.Sequence is { } sequence)
        {
            Console.Out.WriteLine();

            foreach (var phase in sequence.Phases)
            {
                // The trajectory count and the population are different quantities, and
                // a conversion re-samples the first while carrying the second - so both
                // are shown, and a diffusive phase shows a dash rather than a zero,
                // because it has no trajectories rather than none left.
                var carried = phase.Mode == "trajectory"
                    ? phase.Trajectories.ToString(invariant)
                    : "-";
                // The width beside the center, because for a mobility analyzer the two
                // together are the measurement: where a packet parks is which mobility it
                // has, and how wide it is when the ramp releases it is the floor on the
                // resolving power. A dash rather than a zero where there is nothing to take
                // a width over, on the same argument as the trajectory count above.
                var wide = phase.SpreadMm is { Count: > 0 } spread
                    ? string.Create(invariant, $"{spread[0],7:F3}")
                    : "      -";

                // A phase the packet never reached has no center to report, which is a
                // different statement from a center at the origin - the same argument the
                // dash above makes for a trajectory count. Padded to the width of the
                // populated form so the `converted` marker stays in one column: this is a
                // table, and a row that is shorter than its neighbors moves the column.
                var center = phase.CentroidMm.Count > 0
                    ? string.Create(
                        invariant, $"x {phase.CentroidMm[0],8:F3} +- {wide} mm")
                    : "packet empty";

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  {phase.Name,-12} {phase.Mode,-11} to {phase.EndsAtUs,8:F2} us  "
                    + $"{phase.Population,10:G6} ions in {carried,5} trajectories  "
                    + $"{center,-24}"
                    + $"{(phase.Converted ? "  converted" : string.Empty)}"));
            }

            Console.Out.WriteLine();

            Console.Out.WriteLine(string.Create(
                invariant,
                $"sequence      {sequence.Conversions} mode conversion(s), "
                + $"{sequence.ArrivedIons:G6} ions arrived"));

            foreach (var loss in sequence.Losses)
            {
                Console.Out.WriteLine(string.Create(
                    invariant, $"  lost on {loss.Surface}: {loss.Ions:G6} ions"));
            }

            // Per population, where there are several: the totals above are their sums, and a
            // mixture is run to see them apart.
            foreach (var member in sequence.Species ?? [])
            {
                var derived = member.MobilityDerived ? " (derived)" : string.Empty;
                var when = member.MeanArrivalUs is { } mean
                    ? string.Create(invariant, $", arriving at {mean:F1} +- {member.ArrivalSpreadUs:F1} us")
                    : string.Empty;

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  {member.Name,-14} K {member.MobilitySi:G6} m2/(V s){derived}: "
                    + $"{member.Arrived:G6} arrived, {member.Remaining:G6} held, of "
                    + $"{member.Launched:G6} launched and {member.Injected:G6} injected{when}"));
            }
        }

        if (run.Mixture is { } mixture)
        {
            Console.Out.WriteLine();

            // Per species, because that is the whole of what a mixture run has to say: one
            // line of totals would be a report of the sum of two populations that were kept
            // apart on purpose.
            foreach (var member in mixture.Species)
            {
                var derived = member.MobilityDerived ? " (derived)" : string.Empty;

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  {member.Name,-14} K {member.MobilitySi:G6} m2/(V s){derived,-10}  "
                    + $"{member.Remaining:G6} of {member.Launched:G6} ions held, "
                    + $"{member.Transmission:P1} through, x {member.CentroidMm:F3} mm"));

                foreach (var loss in member.Losses)
                {
                    Console.Out.WriteLine(string.Create(
                        invariant, $"                 lost on {loss.Surface}: {loss.Ions} ions"));
                }
            }

            Console.Out.WriteLine();

            Console.Out.WriteLine(string.Create(
                invariant,
                $"mixture       {mixture.Species.Count} populations, {mixture.Steps} shared steps of "
                + $"{mixture.StepUs * 1e3:F3} ns set by '{mixture.StepSetBy}'"));

            // Absent rather than zero: a run that did not model the populations' charge and one
            // that modeled it and found none are different runs, and the second is worth
            // knowing about.
            Console.Out.WriteLine(
                mixture.SelfFieldSolves is { } solves
                    ? string.Create(
                        invariant,
                        $"space charge  {solves} solve(s), peak {mixture.PeakSelfPotentialVolts:G4} V "
                        + $"over a net {mixture.NetChargeSi:G4} C")
                    : "space charge  not modeled: the populations do not feel one another, so this "
                      + "is what separate runs would give");
        }

        if (run.Ensemble is { } ensemble)
        {
            Console.Out.WriteLine();

            Console.Out.WriteLine(string.Create(
                invariant,
                $"cloud         {ensemble.Arrived} of {ensemble.Launched} ions arrived, transmission "
                + $"{ensemble.Transmission.Value:P1} +/- "
                + $"{(ensemble.Transmission.Uncertainty.Upper - ensemble.Transmission.Uncertainty.Lower) / 2.0:P1}"));

            // Two widths, both named. They agree only for a Gaussian peak, and the
            // gap between them is the skew - so printing one of them beside a
            // resolving power computed from the other invites exactly the wrong
            // reconciliation.
            //
            // Absent, not zero, where fewer than two ions arrived: a peak needs two
            // points to have a width, and a printed 0.000 ns reads as an infinitely
            // sharp one. The transmission and the itemized losses above are still
            // reported, and they are the whole of what such a run has to say.
            if (ensemble.CentralWidthNs is { } central && ensemble.GaussianFwhmNs is { } gaussian)
            {
                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"peak          {central:F3} ns central half, "
                    + $"{gaussian:F3} ns Gaussian FWHM, skew {ensemble.Skewness:+0.00;-0.00;0.00}"));

                if (ensemble.TurnAroundFwhmNs is { } turnAround)
                {
                    Console.Out.WriteLine(string.Create(
                        invariant,
                        $"turn-around   {turnAround:F3} ns of that Gaussian width"));
                }
            }
            else
            {
                Console.Out.WriteLine(
                    "peak          none: fewer than two ions arrived, so there is no width to "
                    + "measure");
            }

            // Only when there is something to say. A beamline holds nothing at the end
            // of its run, and a line of zeros on every ordinary model would be noise -
            // but a TRAP arrives nowhere by design, and without this it reports a
            // transmission of zero and nothing else, which is what a trap that lost
            // every ion reports too.
            if (ensemble.Confined.Value is > 0.0)
            {
                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"confined      {ensemble.Confined.Value:P1} still inside at the end "
                    + $"of the run, having struck nothing"));
            }

            if (ensemble.ResolvingPower is { } resolving)
            {
                // Said in words when the peak has no width to resolve. The value is NaN
                // there rather than a number, because the honest answer is unbounded and
                // the previous one - zero - was the worst conceivable value standing in
                // for the best.
                Console.Out.WriteLine(
                    double.IsNaN(resolving.Value)
                        ? "resolving     unbounded: the arrivals carry no spread to resolve"
                        : string.Create(
                            invariant,
                            $"resolving     {resolving.Value:G6} +/- "
                            + $"{(resolving.Uncertainty.Upper - resolving.Uncertainty.Lower) / 2.0:G3}"
                            + $" (from the central half)"));
            }

            // Where they arrived, where there is more than one place to.
            foreach (var at in ensemble.ArrivedAt ?? [])
            {
                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  arrived     {at.Ions:N0} at {at.Surface} "
                    + $"({(double)at.Ions / ensemble.Launched:P1})"));
            }

            // ACC-5: never a bare percentage. A named surface says which one to
            // move; "transmission is 51 percent" says only that something is wrong.
            //
            // The ledger names an ion still flying when the time ran out beside the ones
            // that struck something, because every launched ion appears in it once. In
            // prose it is not "lost on" anything: for a trap it is the ion that was held,
            // and the confined line below says so.
            foreach (var loss in ensemble.Losses)
            {
                Console.Out.WriteLine(loss.Surface == FiguresOfMerit.StillInFlight
                    ? string.Create(
                        invariant,
                        $"  in flight   {loss.Ions:N0} at the time limit "
                        + $"({(double)loss.Ions / ensemble.Launched:P1})")
                    : string.Create(
                        invariant,
                        $"  lost        {loss.Ions:N0} {(loss.Surface == FiguresOfMerit.LeftTheInstrument ? "that" : "on")} {loss.Surface} "
                        + $"({(double)loss.Ions / ensemble.Launched:P1})"));
            }

            if (ensemble.EmittanceMmMrad is { } major)
            {
                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"emittance     {major:G4} x {ensemble.EmittanceMinorMmMrad:G4} mm.mrad, "
                    + $"normalized {ensemble.NormalizedEmittanceMmMrad:G4}"));

                // No alpha means no ellipse: every ion exactly parallel, so there
                // is no waist to be on one side of.
                var orientation = ensemble.PacketTwissAlpha switch
                {
                    > 0.0 => "still converging",
                    < 0.0 => "past the waist",
                    _ => "parallel",
                };

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"packet        {ensemble.PacketRadiusMm:F3} mm rms, alpha "
                    + $"{ensemble.PacketTwissAlpha:+0.00;-0.00;0.00} ({orientation})"));
            }

            // Reported whether or not it crosses a threshold: a number that only
            // appears when it is bad teaches nobody where the edge is.
            if (ensemble.SpaceChargePopulationLimit is > 0.0 and var held
                && ensemble.SpaceChargeTimingFraction is { } timingFraction)
            {
                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"space charge  {timingFraction / 1e-6:F2} ppm from "
                    + $"{ensemble.Population:N0} ions; this packet holds "
                    + $"{Capacity(held)} within the 1 ppm budget"));
            }

            foreach (var warning in (ensemble.ResolvingPower?.Warnings ?? [])
                .Concat(ensemble.Transmission.Warnings)
                .GroupBy(w => w.Code, StringComparer.Ordinal)
                .Select(g => g.First()))
            {
                var stream = warning.Suppressible ? Console.Out : Console.Error;
                stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
            }

            Console.Out.WriteLine();
        }

        // What was recorded at each declared plane, one direction at a time. A plane nothing
        // crossed is said too: an absence is the answer to "does the beam get this far".
        foreach (var plane in run.Recorded ?? [])
        {
            if (plane.Crossings == 0)
            {
                Console.Out.WriteLine($"recorded      {plane.Name}: no ion crossed it");
                continue;
            }

            // "+/- spread" where there is one: one crossing has no spread, and zero is a spread.
            static string Spread(double? spread, string format) =>
                spread is { } value ? " +/- " + value.ToString(format, CultureInfo.InvariantCulture) : string.Empty;

            foreach (var (way, label) in new[] { (plane.AlongNormal, "along its normal"), (plane.AgainstNormal, "against its normal") })
            {
                if (way is null)
                {
                    continue;
                }

                var where = way.MeanPositionMm;

                Console.Out.WriteLine(
                    $"recorded      {plane.Name}, {label}: "
                    + way.Crossings.ToString("N0", invariant) + (way.Crossings == 1 ? " crossing" : " crossings")
                    + (way.Crossings > 1 ? " by " + way.Ions.ToString("N0", invariant) + (way.Ions == 1 ? " ion" : " ions") : string.Empty));

                Console.Out.WriteLine(
                    "                at " + way.MeanTimeUs.ToString("G8", invariant) + Spread(way.TimeSpreadUs, "G3") + " us"
                    + ", about (" + where[0].ToString("G6", invariant) + ", " + where[1].ToString("G6", invariant)
                    + ", " + where[2].ToString("G6", invariant) + ") mm"
                    + (way.PositionSpreadMm is { } size ? " with " + size.ToString("G4", invariant) + " mm rms" : string.Empty)
                    + ", " + way.MeanEnergyEv.ToString("G7", invariant) + Spread(way.EnergySpreadEv, "G3") + " eV");
            }
        }

        if (run.Recorded is { Count: > 0 } recorded && recorded[0].TruncatedIons > 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"                {recorded[0].TruncatedIons:N0} ion(s) crossed so often that their record was stopped; "
                + $"the counts above are of what was recorded"));
        }

        if (run.Recorded is { Count: > 0 })
        {
            Console.Out.WriteLine();
        }

        Console.Out.WriteLine($"engine        {run.Manifest.EngineVersion}, model {run.Manifest.ModelHash[..14]}...");

        // GRD-2: warnings travel with the result to every surface, including this
        // one, and are never folded away behind a flag.
        foreach (var warning in flight.Warnings)
        {
            var stream = warning.Suppressible ? Console.Out : Console.Error;
            stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        Console.Out.WriteLine();

        foreach (var artifact in run.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }
    }
}
