using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
    /// <summary>
    /// What a phase's own numbers may be written as: a study's name for that number, and nothing else.
    /// </summary>
    /// <remarks>
    /// A stage duration is a wall-clock time, not a design dimension, so it does
    /// not name parameters - and giving it the surface would let it name one that
    /// the stage itself is about to change. A study varies a value by making a
    /// parameter of it, called by its place in the document. That one has a slash in
    /// its name, stands for this number alone, and no phase can change it.
    /// </remarks>
    private static Dictionary<string, Quantity> Varied(IReadOnlyDictionary<string, Quantity> parameters) =>
        parameters.Where(p => p.Key.Contains('/', StringComparison.Ordinal)).ToDictionary(StringComparer.Ordinal);

    private static readonly Dictionary<string, QuantityValue> NoOverrides = new(StringComparer.Ordinal);

    /// <summary>
    /// One phase of the instrument's timeline: what it is called, how long it lasts,
    /// and the parameter surface that holds during it.
    /// </summary>
    /// <param name="Name">What the phase is for.</param>
    /// <param name="DurationSeconds">How long it lasts.</param>
    /// <param name="Surface">Every parameter, as it stands during the phase.</param>
    /// <param name="Path">Where it was declared, for reporting.</param>
    /// <param name="Mode">The transport mode it names, or null to keep the model's.</param>
    /// <param name="EndSurface">Where the ramped parameters end, when the phase ramps; null when it holds.</param>
    /// <param name="MidSurface">The surface midway through a ramp, for the linearity check; null when the phase holds.</param>
    /// <param name="Ramps">The parameters the phase declares a ramp on, with their start and end values; null when it holds.</param>
    /// <remarks>
    /// <b>The surface is resolved once, for the whole instrument.</b> That is the fix for
    /// the defect this replaced: stages used to be compiled per element, so a stage
    /// setting a model parameter moved only its own element's electrodes and left every
    /// other element at its baseline - two electrodes written as the same expression
    /// holding 900 V and 300 V, on a model that validated cleanly.
    /// </remarks>
    internal sealed record PhaseSurface(
        string Name,
        double DurationSeconds,
        IReadOnlyDictionary<string, Quantity> Surface,
        string Path,
        string? Mode,
        IReadOnlyDictionary<string, Quantity>? EndSurface = null,
        IReadOnlyDictionary<string, Quantity>? MidSurface = null,
        IReadOnlyList<CompiledRamp>? Ramps = null);

    /// <summary>
    /// The instrument's timeline, resolved once, from wherever it is declared.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Section 9 says an instrument is a timed state machine, and the emphasis is on
    /// <i>instrument</i>: a phase holds across the whole model, not across one electrode
    /// assembly. So this is gathered before any element is compiled and handed to all of
    /// them, which is what makes a stage's parameter reach every expression written over
    /// it.
    /// </para>
    /// <para>
    /// Errors are reported here rather than per element. A stage whose set is malformed is
    /// one mistake in the document, and reporting it once per field element would turn a
    /// single typo into a wall of identical complaints.
    /// </para>
    /// </remarks>
    internal static List<PhaseSurface> Timeline(
        ModelDocument document,
        IReadOnlyDictionary<string, Quantity> parameters,
        StageResolver restage,
        List<EinzelError> errors,
        out string path)
    {
        var phases = new List<PhaseSurface>();
        var elapsed = 0.0;
        var declared = Declared(document, errors, out path);
        var varied = Varied(parameters);

        // EACH PHASE'S SURFACE RESOLVED AGAINST ITS OWN ERRORS. The parameter surface refuses to
        // resolve into a list that already holds an error - any error, from anywhere - so a phase
        // after one mistake, or a phase whose own duration was just refused, resolved to nothing
        // and was skipped with its set, its ramp and its mode unchecked. Its own failures still
        // join the document's - once each: a mistake on the parameter surface itself is met by
        // every phase that resolves it, and by a ramp's two ends again, and one mistake is one error.
        // But that error is at the parameter, so it names the phases that met it: which of them
        // supplied the value is the thing to fix.
        var surfaceErrors = new Dictionary<(string Code, string Path, string Constraint), (int Index, List<string> Phases)>();

        IReadOnlyDictionary<string, Quantity>? Resolved(IReadOnlyDictionary<string, Quantity> set, string stagePath)
        {
            var own = new List<EinzelError>();
            var surface = restage(set, own);

            foreach (var error in own)
            {
                var key = (error.Code, error.Path ?? string.Empty, error.Constraint ?? string.Empty);

                if (!surfaceErrors.TryGetValue(key, out var met))
                {
                    met = (errors.Count, new List<string>());
                    surfaceErrors[key] = met;
                    errors.Add(error);
                }

                if (!met.Phases.Contains(stagePath))
                {
                    met.Phases.Add(stagePath);
                }

                errors[met.Index] = error with
                {
                    Constraint = $"{error.Constraint} - met by the phase{(met.Phases.Count == 1 ? string.Empty : "s")} at {string.Join(", ", met.Phases)}",
                };
            }

            return surface;
        }

        if (declared is null)
        {
            return phases;
        }

        // A REFUSED DURATION LEAVES THE PHASES AFTER IT TO BE MEASURED AGAINST SOMETHING. A negative
        // one is taken at its magnitude - the fix it most likely wants - and every later refusal
        // says it assumed that, so one validation reports both mistakes. One with no usable
        // magnitude (zero, or no number at all) leaves the time unknown, and the later phases'
        // lengths are not judged against a start nobody can state.
        string? assumed = null;
        var unknown = false;

        for (var k = 0; k < declared.Count; k++)
        {
            var stage = declared[k];
            var stagePath = $"{path}/{k.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var name = stage.Name ?? $"stage {k}";

            var duration = TryQuantity(
                stage.Duration,
                $"{stagePath}/duration",
                Dimension.TimeDimension,
                varied,
                errors);

            // The phase's length, where its duration is usable; null where it is refused.
            double? usable = duration is { } declaredDuration
                && double.IsFinite(declaredDuration.SiValue) && declaredDuration.SiValue > 0.0
                ? declaredDuration.SiValue
                : null;
            var tooShort = false;

            if (usable is { } seconds)
            {
                // IT MUST END AFTER IT STARTS, measured by the arithmetic the run itself uses: the
                // schedule and both sequenced fields add durations up from zero, and a leg is the
                // difference of two of those sums. A phase short enough to vanish in the sum - a
                // femtosecond after a microsecond - has an end equal to its start, which the field
                // refused as two boundaries at one instant, an internal error, exit 6. That is
                // refused here, at the duration. A phase that survives the sum however short is
                // not: the integrator reaches a switch or a ceiling closer than its smallest step,
                // and a density has no smallest step at all.
                //
                // THE TIME BEFORE THE NEXT PHASE IS THIS ONE'S END WHATEVER ELSE IS WRONG WITH IT:
                // a phase refused below for a set, a ramp or a mode still lasts what it says, and
                // the run the document is corrected into adds it up. Advanced here, before any of
                // those refusals, so the next phase's length is measured against the time it
                // really starts at.
                var ends = elapsed + seconds;
                var length = ends - elapsed;
                var before = elapsed;
                elapsed = ends;

                // Refused, and the rest of the phase still checked: a document with a phase of no
                // length and a mistake in its set, its ramp or its mode has two mistakes, and
                // reporting one makes it take two rounds to fix. Kept out of the schedule below.
                tooShort = !unknown && !(length > 0.0);

                if (tooShort)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{stagePath}/duration",
                        Constraint = string.Create(
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"a phase must end after it starts, and added up as the run adds it to the "
                            + $"{before:G6} s before it, this one lasts no time at all - its end is its start{assumed}"),
                        Observed = new ObservedValue(seconds, "s"),
                        Suggestion = "make the phase long enough to be resolved against the time before "
                            + "it, or remove it",
                    });
                }
            }
            else
            {
                // A REFUSED DURATION is reported and the rest of the phase - its set, its ramp, its
                // mode - is still checked, so a document with both mistakes hears of both in one
                // round. The phase is kept out of the schedule below.
                if (duration is { } refused && double.IsFinite(refused.SiValue) && refused.SiValue < 0.0 && !unknown)
                {
                    elapsed += -refused.SiValue;
                    assumed ??= string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $" (assuming phase {k} lasts {-refused.SiValue:G6} s once its own duration is fixed)");
                }
                else if (duration is not { SiValue: 0.0 })
                {
                    // A zero duration advances the time by exactly zero, which is known; only one
                    // with no number at all leaves where the next phase starts unknown.
                    unknown = true;
                }

                if (duration is { } stated)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{stagePath}/duration",
                        Constraint = double.IsFinite(stated.SiValue)
                            ? "a stage must last a positive time"
                            : "a stage must last a finite time, and this duration is not a finite number",
                        Observed = new ObservedValue(stated.SiValue, "s"),
                        Suggestion = "give the stage a duration, for example {\"value\": 100, \"unit\": \"us\"}",
                    });
                }
            }

            var set = new Dictionary<string, Quantity>(StringComparer.Ordinal);

            // The surface works a formula out whatever it is handed, so the phase was let change nothing and nobody was told.
            foreach (var (how, parameter) in (stage.Set ?? NoOverrides).Keys.Select(p => ("set", p)).Concat((stage.Ramp ?? NoOverrides).Keys.Select(p => ("ramp", p))))
            {
                if (document.Parameters?.GetValueOrDefault(parameter)?.Expression is { } formula)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{stagePath}/{how}/{parameter}",
                        Constraint = $"'{parameter}' is worked out as {formula}, so what a phase gives it would never be used",
                        Suggestion = "have the phase change a parameter the formula is written over, or give this one a value of its own",
                    });
                }
            }

            foreach (var (parameter, value) in stage.Set ?? NoOverrides)
            {
                // Refused rather than read as its absent literal, which is what
                // happened: only Value was consulted, so an expression here resolved
                // silently to zero and a stage that was supposed to apply a kilovolt
                // applied nothing. The model still validated, still solved, and the run
                // reported an ion that never moved.
                //
                // Refused rather than supported, because what a stage set should mean
                // when it is an expression is a design question - the surface it would
                // evaluate against is the one the stage is in the middle of changing.
                if (value.Expression is { } studied && varied.TryGetValue(studied, out var tried))
                {
                    set[parameter] = tried;
                    continue;
                }

                if (value.Expression is not null)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{stagePath}/set/{parameter}",
                        Constraint = "a stage sets a parameter to a value, not to an expression",
                        Suggestion = "write the number and its unit. An expression here would "
                            + "have to be evaluated against the parameter surface the stage is "
                            + "itself changing, and what that should mean is not settled",
                    });

                    continue;
                }

                try
                {
                    set[parameter] = Quantity.From(value.Value, value.Unit);
                }
                catch (EinzelException failure)
                {
                    errors.Add(failure.Error with { Path = $"{stagePath}/set/{parameter}" });
                }
            }

            var surface = Resolved(set, stagePath);

            if (surface is null)
            {
                continue;
            }

            // A ramp names where each parameter ends; where it starts is whatever the
            // start surface says, whether the phase set it or inherited it. The end
            // and midpoint surfaces are resolved here so the derived parameters follow,
            // exactly as they do for a set.
            IReadOnlyDictionary<string, Quantity>? endSurface = null;
            IReadOnlyDictionary<string, Quantity>? midSurface = null;
            List<CompiledRamp>? ramps = null;
            if (stage.Ramp is { Count: > 0 } ramp)
            {
                var endSet = new Dictionary<string, Quantity>(set, StringComparer.Ordinal);
                var midSet = new Dictionary<string, Quantity>(set, StringComparer.Ordinal);
                ramps = new List<CompiledRamp>(ramp.Count);
                var rampOk = true;
                foreach (var (parameter, value) in ramp)
                {
                    Quantity? tried = value.Expression is { } studied && varied.TryGetValue(studied, out var one) ? one : null;

                    if (value.Expression is not null && tried is null)
                    {
                        errors.Add(new EinzelError
                        {
                            Code = ErrorCodes.SchemaInvalid,
                            Path = $"{stagePath}/ramp/{parameter}",
                            Constraint = "a ramp ends a parameter at a value, not at an expression",
                            Suggestion = "write the number and its unit, as a set does",
                        });
                        rampOk = false;
                        continue;
                    }
                    if (!surface.TryGetValue(parameter, out var start))
                    {
                        errors.Add(new EinzelError
                        {
                            Code = ErrorCodes.SchemaInvalid,
                            Path = $"{stagePath}/ramp/{parameter}",
                            Constraint = $"'{parameter}' is not a declared parameter, so there is nothing to ramp",
                            Observed = new ObservedValue(0.0, parameter),
                            Suggestion = "ramp a parameter the document declares; a derived parameter follows the ones it is written over",
                        });
                        rampOk = false;
                        continue;
                    }
                    try
                    {
                        var end = tried ?? Quantity.From(value.Value, value.Unit);
                        if (end.Dimension != start.Dimension)
                        {
                            errors.Add(new EinzelError
                            {
                                Code = ErrorCodes.SchemaInvalid,
                                Path = $"{stagePath}/ramp/{parameter}",
                                Constraint = $"'{parameter}' has dimension {start.Dimension} and the ramp's end value has {end.Dimension}",
                                Suggestion = "give the end value in the parameter's own unit",
                            });
                            rampOk = false;
                            continue;
                        }
                        endSet[parameter] = end;
                        midSet[parameter] = Quantity.Si(0.5 * (start.SiValue + end.SiValue), start.Dimension);

                        // Recorded by the name the document used, in declaration order, so a
                        // consumer reading the schedule can tell a ramped parameter from a
                        // derived one that merely moved with it.
                        ramps.Add(new CompiledRamp(parameter, start, end));
                    }
                    catch (EinzelException failure)
                    {
                        errors.Add(failure.Error with { Path = $"{stagePath}/ramp/{parameter}" });
                        rampOk = false;
                    }
                }
                if (!rampOk)
                {
                    continue;
                }
                endSurface = Resolved(endSet, stagePath);
                midSurface = Resolved(midSet, stagePath);
                if (endSurface is null || midSurface is null)
                {
                    continue;
                }
            }

            if (stage.Mode is not null and not ("trajectory" or "diffusion"))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{stagePath}/mode",
                    Constraint = "a transport mode is one of 'trajectory' or 'diffusion'",
                    Observed = new ObservedValue(0.0, stage.Mode),
                    Suggestion = "omit it to keep the model's own transport mode, which is "
                        + "what a phase does with anything it does not name",
                });

                continue;
            }

            if (tooShort || usable is not { } lasting)
            {
                continue;
            }

            phases.Add(new PhaseSurface(
                name, lasting, surface, stagePath, stage.Mode, endSurface, midSurface, ramps));
        }

        return phases;
    }

    /// <summary>Where the timeline is declared, and a refusal if it is in two places.</summary>
    /// <remarks>
    /// <para>
    /// <c>sequence</c> on the model is the spelling that says what it means - the
    /// timeline belongs to the instrument. <c>stages</c> on a solve is the older one and
    /// still works, because it is what the shipped sequenced example is written in and
    /// because a single-element model has no ambiguity to resolve.
    /// </para>
    /// <para>
    /// <b>Declaring both is refused rather than merged</b>, and two elements each
    /// declaring stages likewise. A document that says the instrument has one timeline
    /// and also another is not a document with a default to fall back on - the same
    /// argument that refuses a geometry declaring both <c>drive</c> and <c>drives</c>.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<StageDocument>? Declared(
        ModelDocument document, List<EinzelError> errors, out string path)
    {
        path = "/sequence";

        var staged = new List<int>();
        var fields = document.Fields ?? [];

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Solve?.Stages is { Count: > 0 }
                || fields[i].Solve3d?.Stages is { Count: > 0 })
            {
                staged.Add(i);
            }
        }

        if (document.Sequence is { Count: 0 })
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/sequence",
                Constraint = "the model declares a sequence with no phases in it",
                Suggestion = "give the sequence at least one phase with a duration, or "
                    + "remove it. An empty timeline reads exactly like no timeline, and a "
                    + "generator that filtered every phase out should not look the same as "
                    + "a document that never had one",
            });

            return null;
        }

        var sequence = document.Sequence is { Count: > 0 } ? document.Sequence : null;

        if (sequence is not null && staged.Count > 0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/sequence",
                Constraint = "the model declares a sequence and element "
                    + $"{staged[0]} also declares stages",
                Suggestion = "an instrument has one timeline. Keep the model's "
                    + "\"sequence\", or the element's \"stages\", not both",
            });

            return null;
        }

        if (sequence is not null)
        {
            return sequence;
        }

        if (staged.Count == 0)
        {
            return null;
        }

        if (staged.Count > 1)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"/fields/{staged[1]}/solve/stages",
                Constraint = "more than one element declares stages, and an instrument "
                    + $"has one timeline: elements {string.Join(", ", staged)} each declare "
                    + "them",
                Suggestion = "move the timeline to the model's \"sequence\", which is where "
                    + "it belongs when more than one element is involved. Two timelines over "
                    + "the same parameters would each switch at their own instants, and the "
                    + "document would say two things about what the instrument is doing",
            });

            return null;
        }

        var only = staged[0];

        // Whichever actually has phases, not whichever is non-null. An element carrying
        // both a solve and a solve3d - with an explicitly empty "stages": [] on one of
        // them - would otherwise return the empty list through the ?? and drop the real
        // timeline silently, since an empty list is not null.
        if (fields[only].Solve3d?.Stages is { Count: > 0 } volume)
        {
            path = $"/fields/{only}/solve3d/stages";

            return volume;
        }

        path = $"/fields/{only}/solve/stages";

        return fields[only].Solve?.Stages;
    }

    /// <summary>The timeline as the run sees it: durations, modes, and instants.</summary>
    /// <remarks>
    /// Cumulative, because what the integrator needs is when each phase <em>ends</em>
    /// rather than how long it lasts, and computing that once here keeps every consumer
    /// from accumulating it again and rounding differently.
    /// </remarks>
    private static List<CompiledPhase> Schedule(
        List<PhaseSurface> timeline, string modelMode)
    {
        var phases = new List<CompiledPhase>(timeline.Count);
        var elapsed = 0.0;

        foreach (var phase in timeline)
        {
            elapsed += phase.DurationSeconds;

            phases.Add(new CompiledPhase(
                phase.Name, phase.DurationSeconds, phase.Mode ?? modelMode, elapsed,
                phase.Ramps ?? []));
        }

        return phases;
    }

    /// <summary>This element's electrodes, as they stand during each phase.</summary>
    /// <remarks>
    /// <para>
    /// Every element gets the same timeline, so a stage's parameter reaches every
    /// expression written over it rather than only those in the element that happened to
    /// declare the stage.
    /// </para>
    /// <para>
    /// A stage sets parameters, and parameters reach everything - which is what
    /// makes them the right vocabulary and also what makes a check necessary. Move
    /// a plate between stages and the mask changes, so every stage would need its
    /// own basis solves and its own grid; the field would still be computed, and it
    /// would be wrong in a way nothing else would catch.
    /// </para>
    /// <para>
    /// So the rule is exact and stated: a stage may change what an electrode
    /// <em>holds</em> - its potential, its drive amplitude, its phase - and nothing
    /// about where it is. Anything else is refused, naming the electrode and the
    /// stage.
    /// </para>
    /// </remarks>
    private static List<CompiledStage> CompileStages(
        SolvedFieldDocument solve,
        IReadOnlyList<PhaseSurface> timeline,
        IReadOnlyList<CompiledElectrode> baseline,
        IReadOnlyList<CompiledDrive> drives,
        List<EinzelError> errors) =>
        solve.Electrodes is not { } declared ? [] : Staged(
            timeline,
            baseline,
            (phase, surface, found) =>
            {
                var into = new List<CompiledElectrode>();

                for (var i = 0; i < declared.Count; i++)
                {
                    Expand(declared[i], i, $"{phase.Path}/electrodes/{i}", drives, surface, into, found);
                }

                return into;
            },
            StageChanges,
            (phase, electrodes, end) => new CompiledStage(phase.Name, phase.DurationSeconds, electrodes) { EndElectrodes = end },
            errors);

    /// <summary>What a set of electrodes is at each phase, checked to be the same metal throughout.</summary>
    /// <typeparam name="TElectrode">The plane's electrode or the volume's.</typeparam>
    /// <typeparam name="TStage">The stage that holds them.</typeparam>
    /// <param name="timeline">The phases.</param>
    /// <param name="baseline">The electrodes as the model declares them.</param>
    /// <param name="compile">Compiles the electrodes over one set of parameter values.</param>
    /// <param name="difference">What a stage may not change about an electrode and has, or null.</param>
    /// <param name="stage">Makes the stage from its electrodes, and those at its end where it ramps.</param>
    /// <param name="errors">Where errors go.</param>
    /// <returns>The stages.</returns>
    private static List<TStage> Staged<TElectrode, TStage>(
        IReadOnlyList<PhaseSurface> timeline,
        IReadOnlyList<TElectrode> baseline,
        Func<PhaseSurface, IReadOnlyDictionary<string, Quantity>, List<EinzelError>, List<TElectrode>> compile,
        Func<TElectrode, TElectrode, string, string, EinzelError?> difference,
        Func<PhaseSurface, List<TElectrode>, List<TElectrode>?, TStage> stage,
        List<EinzelError> errors)
        where TElectrode : IHeldElectrode
    {
        var stages = new List<TStage>();

        foreach (var phase in timeline)
        {
            var electrodes = compile(phase, phase.Surface, errors);

            if (!SameGeometry(baseline, electrodes, phase, difference, errors))
            {
                continue;
            }

            List<TElectrode>? end = null;

            if (phase.EndSurface is not null && phase.MidSurface is not null)
            {
                // What is wrong with an electrode was said where the phase begins.
                var ignored = new List<EinzelError>();
                end = compile(phase, phase.EndSurface, ignored);
                var middle = compile(phase, phase.MidSurface, ignored);

                if (!SameGeometry(baseline, end, phase, difference, errors)
                    || !RampIsLinear(Excitations(electrodes), Excitations(middle), Excitations(end), phase.Name, phase.Path, errors))
                {
                    continue;
                }
            }

            stages.Add(stage(phase, electrodes, end));
        }

        return stages;
    }

    private static List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> Excitations<TElectrode>(List<TElectrode> electrodes)
        where TElectrode : IHeldElectrode =>
        [.. electrodes.Select(e => (e.Name, e.Potential, e.Taps))];

    private static bool RampIsLinear(
        List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> start,
        List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> mid,
        List<(string Name, double Potential, IReadOnlyList<CompiledTap> Taps)> end,
        string stage,
        string path,
        List<EinzelError> errors)
    {
        if (mid.Count != start.Count || end.Count != start.Count)
        {
            return true;   // SameGeometry has already complained
        }

        for (var i = 0; i < start.Count; i++)
        {
            var a = start[i];
            var m = mid[i];
            var b = end[i];

            static bool Linear(double s, double m, double e)
            {
                var scale = Math.Max(Math.Max(Math.Abs(s), Math.Abs(e)), 1e-12);
                return Math.Abs(m - (0.5 * (s + e))) <= 1e-9 * scale;
            }

            if (!Linear(a.Potential, m.Potential, b.Potential))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{path}/ramp",
                    Constraint =
                        $"stage '{stage}' ramps a parameter that electrode '{a.Name}' depends on non-linearly: "
                        + $"its potential at the midpoint is {m.Potential:G6} V, not the {0.5 * (a.Potential + b.Potential):G6} V midway between its ends",
                    Observed = new ObservedValue(m.Potential, "V"),
                    Suggestion =
                        "a ramp is linear in time and exact only where the potentials are linear in the ramped "
                        + "parameter; write this curve as more phases, or ramp the quantity the potential is linear in",
                });
                return false;
            }

            if (a.Taps.Count != b.Taps.Count || a.Taps.Count != m.Taps.Count)
            {
                return true;   // a differing tap structure is caught by the drive validation
            }

            for (var k = 0; k < a.Taps.Count; k++)
            {
                if (a.Taps[k].Phase != b.Taps[k].Phase)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/ramp",
                        Constraint = $"stage '{stage}' moves the drive phase of electrode '{a.Name}' from {a.Taps[k].Phase:G6} to {b.Taps[k].Phase:G6}",
                        Observed = new ObservedValue(b.Taps[k].Phase, "cycles"),
                        Suggestion = "a ramped phase is a frequency shift, which a linear interpolation of amplitudes cannot express; ramp amplitudes and potentials only",
                    });
                    return false;
                }

                if (!Linear(a.Taps[k].Amplitude, m.Taps[k].Amplitude, b.Taps[k].Amplitude))
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{path}/ramp",
                        Constraint =
                            $"stage '{stage}' ramps a parameter that the drive amplitude of electrode '{a.Name}' depends on non-linearly: "
                            + $"{m.Taps[k].Amplitude:G6} V at the midpoint against {0.5 * (a.Taps[k].Amplitude + b.Taps[k].Amplitude):G6} V midway between its ends",
                        Observed = new ObservedValue(m.Taps[k].Amplitude, "V"),
                        Suggestion = "write this curve as more phases, or ramp the quantity the amplitude is linear in",
                    });
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Whether two compilations put the same metal in the same places.</summary>
    private static bool SameGeometry<TElectrode>(
        IReadOnlyList<TElectrode> baseline,
        List<TElectrode> staged,
        PhaseSurface phase,
        Func<TElectrode, TElectrode, string, string, EinzelError?> difference,
        List<EinzelError> errors)
    {
        if (baseline.Count != staged.Count)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{phase.Path}/set",
                Constraint =
                    $"stage '{phase.Name}' changes how many electrodes there are, from {baseline.Count} to {staged.Count}",
                Observed = new ObservedValue(staged.Count, "electrodes"),
                Suggestion = "a stage may change what an electrode holds, not whether it exists",
            });

            return false;
        }

        for (var i = 0; i < baseline.Count; i++)
        {
            if (difference(baseline[i], staged[i], phase.Name, phase.Path) is { } changed)
            {
                errors.Add(changed);

                return false;
            }
        }

        return true;
    }

    /// <summary>What a stage changes about an electrode of a cross-section that it may not, or null.</summary>
    private static EinzelError? StageChanges(CompiledElectrode a, CompiledElectrode b, string stage, string path)
    {
        // An edge profile keeps its volts in its profile, and the channel decomposition
        // weights a solved pattern by a scalar - so a profile that differs between two
        // stages is two spatial patterns wearing one coefficient, and the second stage
        // would silently run the first one's field. Refused rather than approximated:
        // scaling every point by one factor WOULD be expressible, and is not detected
        // here, so the message names the whole restriction rather than half of it.
        if (!a.Profile.SequenceEqual(b.Profile))
        {
            return new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = $"{path}/set",
                Constraint =
                    $"stage '{stage}' changes the profile on edge electrode '{a.Name}', which a "
                    + "sequenced solve cannot express: a profile is a spatial pattern and a stage "
                    + "may only re-weight one",
                Observed = new ObservedValue(b.Profile.Count, "profile points"),
                Suggestion =
                    "hold the profile fixed and put what the stage changes on an ordinary "
                    + "electrode, whose potential a stage may set freely",
            };
        }

        // Its holes too: a stage that moved or resized a bore would change the metal as
        // surely as one that moved the electrode.
        return SamePlace(a, b) ? null : Moved(a.Name, stage, path);
    }

    private static EinzelError Moved(string electrode, string stage, string path) => new()
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = $"{path}/set",
        Constraint =
            $"stage '{stage}' moves electrode '{electrode}', and a sequence may only change "
            + "what an electrode holds, not where it is",
        Observed = new ObservedValue(0.0, electrode),
        Suggestion =
            "set only the parameters that reach potentials, amplitudes and phases; a stage that "
            + "moves metal would need its own solve and its own grid",
    };
}
