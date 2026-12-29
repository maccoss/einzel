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
    /// <summary>Whether a file is a study rather than a model.</summary>
    /// <remarks>
    /// A study names the model it studies; a model names no model. That one property is
    /// an exact discriminator and needs no schema version, so a file from any earlier
    /// version is classified the same way.
    /// </remarks>
    private static bool IsStudy(string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("model", out var model)
                && model.ValueKind == System.Text.Json.JsonValueKind.String;
        }
        catch (Exception failure) when (
            failure is IOException or System.Text.Json.JsonException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException)
        {
            // Not readable, not a path or not JSON: let the model path report it properly, with
            // AGT-3's code and suggestion, rather than failing here as "not a study". Total, so
            // nothing a command line can spell ends here as an internal error.
            return false;
        }
    }

    private static int Estimate(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel estimate <model.json|study.json> [--threshold <seconds>] [--snapshots <instants>] [--project <dir>] [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        var path = options.Positional[0];

        // GRD-8 asks for a *configurable* threshold and it was a constant. Somebody who
        // knows their study is worth an hour needs a way to say so; without one the
        // observed response was to make the study smaller.
        var threshold = EstimateCommand.ThresholdSeconds;

        if (!TryNumberFlag(options, "threshold", "a positive number of seconds", out var seconds))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (seconds is { } declared)
        {
            if (declared <= 0.0)
            {
                Refuse(options, "threshold", $"--threshold takes a positive number of seconds, and '{options.Value("threshold")}' is not a positive number of seconds");
                return (int)ExitCode.ValidationFailure;
            }

            threshold = declared;
        }

        // Calibration is on unless refused: an estimate is worth having about the
        // machine that will do the work. --no-calibrate keeps PERF-8's cold-start
        // budget, which a pilot solve on a volume geometry does not.
        var calibrate = !options.Has("no-calibrate");

        // A study is costed as a study. Detected rather than declared by a flag,
        // because the file already says which it is and a flag would let the two
        // disagree - the cost of getting that wrong is a plan short by a factor of
        // the evaluation count.
        var isStudy = IsStudy(path);

        // How many instants a diffusive run is to record its density at: none for a run, one for
        // a render at an instant, one a frame for an animation. Each is a copy held to the end.
        var snapshots = 0;
        var json = options.Has("json");

        // Every refusal of the flag is an AGT-3 error located at it, refused as every flag reader
        // refuses: the reason on stderr, and under --json the same error as JSON on stdout.
        int RefuseSnapshots(string constraint, string suggestion)
        {
            Refuse(options, "snapshots", constraint, suggestion);
            return (int)ExitCode.ValidationFailure;
        }

        // --project names the project a study runs in, where an extension objective is found; a
        // model's estimate has no study and no objective, so the flag would be read by nothing.
        if (!isStudy && options.Has("project"))
        {
            Refuse(
                options,
                "project",
                "--project names the project a study runs in, for its extension objective, and a model's estimate has no study",
                "leave out --project, or estimate the study that names this model");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Has("snapshots"))
        {
            // A bare --snapshots never reaches here: the command line's reader refuses a value flag
            // given no value, at the flag, a study told to leave it out.
            var instants = options.Value("snapshots")!;

            if (!TryWhole(instants, 0, int.MaxValue, out snapshots))
            {
                return RefuseSnapshots(
                    $"--snapshots takes a whole number of instants, and '{instants}' is not one",
                    isStudy ? "leave out --snapshots: a study records no instants" : "give a whole number, as in --snapshots 60");
            }

            // A study records no instants, so it is refused any number but none - which is
            // exactly what a study records, so says nothing false. The number parsed, not the
            // text: `00` is none as well as `0` is.
            if (isStudy && snapshots > 0)
            {
                return RefuseSnapshots(
                    "--snapshots is about one diffusive run's recorded instants, and a study records none",
                    "leave out --snapshots, or estimate the model the study names");
            }
        }

        EstimateOutcome outcome;

        try
        {
            outcome = isStudy
                ? EstimateCommand.ForStudy(
                    path, calibrate, threshold,
                    projectRoot: options.PathValue(PathOption.Project) ?? InferProjectRoot(path))
                : EstimateCommand.Execute(path, calibrate, threshold, snapshots: snapshots);
        }
        catch (EinzelException refused) when (json)
        {
            // Under --json a refusal is JSON too, as every error the estimate found.
            Console.Out.Write(CommandJson.Write(new EstimateRefusal(refused.Errors)));

            return (int)ExitFor(refused.Error);
        }

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        foreach (var element in outcome.Elements)
        {
            // Any rank, not just two. A volume element used to fall through to
            // "analytic" here - which is not a shape, it is a claim that there is
            // nothing to solve, printed beside the largest solve in the model.
            var size = element.Nodes.Count > 0
                ? string.Join("x", element.Nodes)
                : "analytic";

            Console.Out.WriteLine(string.Create(
                invariant,
                $"field {element.Index}  {element.Type,-14} {size,-12} {element.Seconds,8:F2} s  {EstimateCommand.MemorySize(element.MemoryMiB),11}"));
        }

        if (outcome.Study is { } study)
        {
            var flown = study.Members == 1 ? "trajectory" : "trajectories";

            Console.Out.WriteLine(string.Create(
                invariant,
                $"per eval      {study.SecondsPerEvaluation:F2} s  (one solve, {study.Members} {flown})"));

            var bound = study.EvaluationsAreACeiling ? " at most" : string.Empty;

            Console.Out.WriteLine(string.Create(
                invariant, $"{study.Kind,-13} {study.Evaluations} evaluations{bound}{(study.ElapsedEvaluations < study.Evaluations ? $", in the time of {study.ElapsedEvaluations:F1}" : string.Empty)}"));

            // Beside the count, because the memory multiplies by this.
            var held = study.MemoryMiBHeld > 0.0 ? $", and {EstimateCommand.MemorySize(study.MemoryMiBHeld)} of fields to start from" : string.Empty;

            Console.Out.WriteLine(string.Create(
                invariant,
                $"in flight     {study.InFlight} at once, {EstimateCommand.MemorySize(study.MemoryMiBPerEvaluation)} each{held}"));
        }

        Console.Out.WriteLine(string.Create(
            invariant, $"total         {EstimateCommand.Duration(outcome.Seconds)}, peak {EstimateCommand.MemorySize(outcome.MemoryMiB)}"));

        // The peak is what has to fit, and is not what a task manager shows.
        Console.Out.WriteLine(string.Create(
            invariant, $"process       up to {EstimateCommand.MemorySize(outcome.ProcessMemoryMiB)} while there is memory to spare"));

        Console.Out.WriteLine();
        Console.Out.WriteLine($"basis: {outcome.Basis}");

        if (outcome.AboveThreshold)
        {
            // GRD-8: above the threshold this is a refusal to proceed *silently*, not a
            // refusal to proceed. `sweep` and the other study verbs run whatever this says;
            // what the gate buys is that the cost was seen first.
            //
            // Saying only "this is above the threshold" and exiting on a code named
            // cost-gate refusal reads as a prohibition, and an agent in the acceptance run
            // obeyed it: it cut a 2000-draw study to 1500 to get past a number that was
            // itself 26x too high. A gate that makes somebody shrink their work is doing
            // the opposite of its job, so it now says what it means and how to move it.
            var limit = string.Create(invariant, $"{outcome.ThresholdSeconds:F0}");

            Console.Error.WriteLine(
                $"this is above the {limit} s cost threshold, which is why this exits 3. "
                + "The study itself is not blocked - sweep, scan, boundary and optimize will "
                + "run it. Pass --threshold <seconds> to say the cost is expected");

            return (int)ExitCode.CostGateRefused;
        }

        return (int)ExitCode.Success;
    }

    private static int Solve(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel solve <model.json> [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = SolveCommand.Execute(options.Positional[0]);

        // A potential outside the range of what was applied is a failed solve whatever its
        // residual reached, and this verb's exit code is how a script asks whether the solve
        // can be trusted. A run that meets the same finding carries it and exits as it would
        // have (taint, never block); the verb whose whole job is the solve does not.
        var solved = outcome.Converged && outcome.WithinAppliedRange;

        if (options.Has("json"))
        {
            return Emit(outcome, solved ? ExitCode.Success : ExitCode.ConvergenceFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        // No empty case to print: SolveCommand refuses a model with nothing to solve
        // rather than returning an empty list, and a branch here answering exit 0 for
        // one would disagree with --json, whose Converged is false over no elements.

        // A driven element is one solve per basis channel, and --json says which is
        // which. Here each channel prints its own block, so without its number two
        // channels of one element read as the same solve printed twice, and a
        // "did not converge" cannot say which spatial pattern failed. The number is
        // the one --json carries, counted from zero. A static element has a single
        // channel and prints no number, since there is nothing to tell apart.
        var channels = outcome.Elements
            .GroupBy(e => e.Index)
            .ToDictionary(group => group.Key, group => group.Count());

        foreach (var element in outcome.Elements)
        {
            var label = channels[element.Index] > 1
                ? string.Create(invariant, $"field {element.Index} channel {element.Channel}")
                : string.Create(invariant, $"field {element.Index}");

            var shape = !element.SquareCells ? "stretched"
                : element.Dimensions == 3 ? "cubic"
                : "square";

            // Every axis the element has, not the first two. A volume printed as its
            // x and y alone reads as a plane: a 257x17x257 solve reported as 257x17
            // understates the node count by the whole third axis, and drops the z
            // spacing that says whether the cells are the size that was asked for.
            var nodes = string.Join("x", element.Nodes.Select(n => n.ToString(invariant)));
            var spacing = string.Join(
                " x ", element.SpacingMm.Select(s => s.ToString("F4", invariant)));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{label}  {nodes} at {spacing} mm ({shape})"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"          {element.Electrodes} electrode(s), {element.FixedNodes} fixed node(s), "
                + $"{element.CutLinks} cut link(s)"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"          {element.Cycles} cycles at factor {element.ConvergenceFactor:F4}, "
                + $"residual {element.RelativeResidual:E2} of initial"));

            // A cycle is not a unit of work, and it reads as one. At zero levels the
            // V-cycle never coarsened and the whole solve was relaxation on the finest
            // grid, which is a different answer to "how did it go" than a factor
            // alone suggests.
            var descent = element.Levels == 0
                ? "  <- not multigrid: it never coarsened"
                : string.Empty;

            Console.Out.WriteLine(string.Create(
                invariant,
                $"          {element.Levels} coarse level(s), {element.Sweeps:N0} sweep(s), "
                + $"coarsest {element.CoarsestNodes:N0} node(s){descent}"));

            Console.Out.WriteLine(string.Create(
                invariant, $"          peak |phi| {element.PeakPotentialVolts:G6} V"));

            if (element.Device is { } device)
            {
                Console.Out.WriteLine($"          finest level on {device}");
            }

            if (!element.Converged)
            {
                Console.Error.WriteLine($"{label} did not converge");
            }
        }

        Console.Out.WriteLine(string.Create(invariant, $"solved in {outcome.ElapsedMs:F0} ms"));

        Warn(outcome.Warnings);

        return (int)(solved ? ExitCode.Success : ExitCode.ConvergenceFailure);
    }


    private const string ProbeUsage =
        "usage: einzel probe <model.json> --at-mm x,y,z [--at-us <t>] [--json]\n"
        + "       einzel probe <model.json> --line-mm x,y,z --to-mm x,y,z [--samples N] [--at-us <t>]\n"
        + "                                 [--out <file.svg|file.pdf>] [--of potential|field]\n"
        + "                                 [--csv <file>] [--dry-run] [--json]\n"
        + "the potential and electric field of the field a run flies through, at one point or along a\n"
        + "line (both ends included, N >= 2, 21 by default)\n"
        + "  --at-mm / --line-mm / --to-mm  coordinates in millimeters: the unit is in the flag's name\n"
        + "  --at-us  the instant, in microseconds, for a driven or sequenced field (it is the field at\n"
        + "           t = 0 and says so when not given)\n"
        + "  --out    draws the line as a graph: the potential, or with --of field its strength\n";

    private static int Probe(CommandLine options)
    {
        // The bare spellings are refused by name rather than ignored: a number with no unit is the
        // ambiguity this project refuses everywhere else, and an agent that types --at 5,0,0 has
        // to be told which unit the flag wants, not given a silent default.
        foreach (var bare in new[] { "at", "line", "to" })
        {
            if (options.Has(bare))
            {
                Refuse(options, bare, $"--{bare} has no unit.", $"Say it in the flag's name: --{bare}-mm x,y,z (millimeters).");
                return (int)ExitCode.ValidationFailure;
            }
        }

        var invariant = CultureInfo.InvariantCulture;
        var hasPoint = options.Has("at-mm");
        var hasLine = options.Has("line-mm");

        if (options.Positional.Count == 0 || hasPoint == hasLine)
        {
            return UsageRefusal(
                options,
                ProbeUsage,
                options.Positional.Count == 0
                    ? "probe needs a model"
                    : hasPoint
                        ? "probe takes one of --at-mm and --line-mm, and was given both"
                        : "probe needs one of --at-mm x,y,z and --line-mm x,y,z");
        }

        var fromFlag = hasPoint ? "at-mm" : "line-mm";

        if (!TryVec3(options.Value(fromFlag), out var from))
        {
            Refuse(options, fromFlag, $"--{fromFlag} takes three numbers, x,y,z, in millimeters (no spaces), and '{options.Value(fromFlag)}' is not that.");
            return (int)ExitCode.ValidationFailure;
        }

        Core.Geometry.Vec3? to = null;
        var samples = 21;

        if (hasLine)
        {
            if (!TryVec3(options.Value("to-mm"), out var end))
            {
                Refuse(
                    options,
                    "to-mm",
                    options.Value("to-mm") is { } given
                        ? $"--to-mm takes three numbers, x,y,z, in millimeters (no spaces), and '{given}' is not that."
                        : "--line-mm needs --to-mm x,y,z, the other end, in millimeters.");
                return (int)ExitCode.ValidationFailure;
            }

            to = end;

            if (!TryWholeFlag(options, "samples", samples, 2, ProbeCommand.MaximumSamples, out samples, "a whole number of samples, both ends included,"))
            {
                return (int)ExitCode.ValidationFailure;
            }
        }
        else if (options.Has("to-mm") || options.Has("samples"))
        {
            Refuse(options, options.Has("to-mm") ? "to-mm" : "samples", "--to-mm and --samples describe a line; a point takes only --at-mm.");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Has("out") && !hasLine)
        {
            Refuse(options, "out", "--out draws what is along a line, and this is one point.", "Give the line's ends: --line-mm x,y,z --to-mm x,y,z.");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Has("of") && !options.Has("out"))
        {
            Refuse(options, "of", "--of says what --out draws, and there is no --out.", "Name the file to draw: --out <file.svg>.");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryChoiceFlag(options, "of", ProbeLine.Kinds, out var of))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryNumberFlag(options, "at-us", "a time in microseconds", out var at))
        {
            return (int)ExitCode.ValidationFailure;
        }

        // The table's destination before the field is built: a directory, or the model itself, is
        // known without solving anything.
        var destinations = new List<(string? Flag, string Path)>();

        if (options.PathValue(PathOption.Csv) is { } csvFirst)
        {
            destinations.Add(("csv", csvFirst));
        }

        if (options.PathValue(PathOption.Out) is { } outFirst)
        {
            destinations.Add(("out", outFirst));
        }

        ArtifactFiles.CheckAll(destinations, options.Positional[0]);

        var outcome = ProbeCommand.Execute(options.Positional[0], new ProbeRequest(from, to, samples, at));

        if (options.PathValue(PathOption.Csv) is { } csv)
        {
            var target = Path.GetFullPath(csv);

            if (!options.Has("dry-run"))
            {
                ArtifactFiles.WriteText("csv", target, ProbeCommand.ToCsv(outcome), options.Positional[0]);
            }

            Console.Error.WriteLine(options.Has("dry-run") ? $"would write {target}" : $"wrote {target}");
        }

        if (options.PathValue(PathOption.Out) is { } figure)
        {
            var drawn = PlotCommand.Write(
                ProbeLine.Graph(outcome, of), PlotCommand.ProjectOf(options.Positional[0]), figure, dryRun: options.Has("dry-run"));

            Console.Error.WriteLine((drawn.Written ? "wrote " : "would write ") + drawn.Artifacts[0]);
        }

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        if (outcome.InstantUs is { } t)
        {
            Console.Out.WriteLine(string.Create(invariant, $"field at t = {t:G6} us"));
        }

        if (outcome.LengthMm is { } length)
        {
            Console.Out.WriteLine(string.Create(invariant, $"line of {length:G8} mm"));
        }

        // B columns only where the model declares a magnet, which adds no phi and no E.
        var magnetic = outcome.Samples.Any(s => s.FluxDensityT is not null);

        Console.Out.WriteLine(
            "  #       x_mm       y_mm       z_mm     phi_V        Ex_V/m        Ey_V/m        Ez_V/m   "
            + (magnetic ? "      Bx_T          By_T          Bz_T   " : string.Empty) + "status");

        foreach (var s in outcome.Samples)
        {
            var phi = s.PotentialV is { } p ? p.ToString("G8", invariant) : "-";
            var e = s.FieldVPerM;
            var bt = s.FluxDensityT;
            var bColumns = !magnetic
                ? string.Empty
                : string.Create(
                    invariant,
                    $"{(bt is null ? "-" : bt[0].ToString("G6", invariant)),10} "
                    + $"{(bt is null ? "-" : bt[1].ToString("G6", invariant)),13} "
                    + $"{(bt is null ? "-" : bt[2].ToString("G6", invariant)),13}   ");
            var label = s.Status
                + (s.Conductor is not null && s.Status == ProbeStatus.InsideConductor
                    ? " (" + s.Conductor + ")"
                    : string.Empty)
                + (s.Note is null ? string.Empty : "  " + s.Note);

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{s.Index,3} {s.PositionMm[0],10:G6} {s.PositionMm[1],10:G6} {s.PositionMm[2],10:G6} "
                + $"{phi,12} {(e is null ? "-" : e[0].ToString("G6", invariant)),13} "
                + $"{(e is null ? "-" : e[1].ToString("G6", invariant)),13} "
                + $"{(e is null ? "-" : e[2].ToString("G6", invariant)),13}   "
                + $"{bColumns}{label}"));
        }

        // GRD-2: warnings reach this surface too.
        Warn(outcome.Warnings);

        return (int)ExitCode.Success;
    }

    private static int Preview(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel preview <model.json> [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = PreviewCommand.Execute(options.Positional[0]);

        if (options.Has("json"))
        {
            return Emit(
                outcome,
                outcome.Completed ? ExitCode.Success : ExitCode.ConvergenceFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        foreach (var (name, time) in outcome.Flown?.Select(ion => ($" of {ion.Name}", ion.FlightTime)) ?? [(string.Empty, outcome.FlightTime)])
        {
            Console.Out.WriteLine(string.Create(invariant, $"flight time   {time.Value:F4} {time.Unit}{name} (preview)"));
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"              {outcome.AcceptedSteps} steps at tolerance {outcome.RelativeTolerance:G3}, "
            + $"{outcome.ElapsedMs:F0} ms"));

        // GRD-5: the mark is not suppressible and does not depend on the caller
        // having thought to look for it.
        foreach (var warning in outcome.FlightTime.Warnings)
        {
            Console.Error.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)(outcome.Completed ? ExitCode.Success : ExitCode.ConvergenceFailure);
    }

    private static int Test(CommandLine options)
    {
        var root = options.PathValue(PathOption.Project)
            ?? (options.Positional.Count > 0 ? options.Positional[0] : ".");

        var outcome = TestCommand.Execute(root);

        if (options.Has("json"))
        {
            return Emit(outcome, outcome.AllPassed ? ExitCode.Success : ExitCode.ValidationFailure);
        }

        if (outcome.Tests.Count == 0)
        {
            // A green tick standing for no evidence at all - which this said in a
            // comment while returning success anyway. A caller that gates on the
            // exit code cannot tell "everything passed" from "there was nothing to
            // run", and those are opposite states.
            Console.Error.WriteLine($"no tests under {Path.Combine(outcome.Root, "tests")}");
            Console.Error.WriteLine(
                "a project with no tests is not a passing project, so this is not exit 0. "
                + "'einzel init' scaffolds one; 'einzel schema' describes what a test file holds");

            return (int)ExitCode.ValidationFailure;
        }

        var invariant = CultureInfo.InvariantCulture;

        foreach (var test in outcome.Tests)
        {
            var mark = test.Passed ? "ok  " : "FAIL";
            var stream = test.Passed ? Console.Out : Console.Error;
            stream.WriteLine($"{mark} {test.Name}");

            if (test.Failure is { } failure)
            {
                // And below it, what was found of the file before that.
                Console.Error.WriteLine($"       {failure}");
            }

            foreach (var assertion in test.Assertions)
            {
                if (assertion.Observed is not { } observed)
                {
                    Console.Error.WriteLine(string.Create(
                        invariant,
                        $"       {assertion.FigureOfMerit}: nothing arrived, so there is no value to compare"));

                    Warn(assertion.Warnings);
                    continue;
                }

                var line = string.Create(
                    invariant,
                    $"       {assertion.FigureOfMerit} {observed:G8} {assertion.Unit}, expected "
                    + $"{assertion.Expected:G8}, off by {assertion.RelativeError:E2} of "
                    + $"{assertion.Tolerance:E2} allowed");

                (assertion.Passed ? Console.Out : Console.Error).WriteLine(line);

                // GRD-2: what qualified the number is printed under it, a pass included.
                Warn(assertion.Warnings);
            }
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine($"{outcome.Passed} of {outcome.Tests.Count} tests passed");

        return (int)(outcome.AllPassed ? ExitCode.Success : ExitCode.ValidationFailure);
    }

    /// <summary>
    /// Runs both transport modes on one model and reports the disagreement.
    /// </summary>
    /// <remarks>
    /// REG-3 makes this a supported operation with its own report rather than
    /// something a careful user assembles by hand. In the overlap band both
    /// descriptions run and neither is obviously right; the engine's job is to say
    /// by how much they differ, not to pick one.
    /// </remarks>
    private static int Compare(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel compare <model.json> [--ions N] [--json]");
            Console.Error.WriteLine(
                "runs trajectory integration and statistical diffusion on the same model");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryWholeFlag(options, "ions", 60, 1, 1_000_000, out var ions, "a whole number of ions"))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = ModeComparison.Execute(Path.GetFullPath(options.Positional[0]), ions);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.PressureMbar:G3} mbar, "
            + $"{(outcome.InOverlapBand ? "inside" : "OUTSIDE")} the band where both modes apply"));

        Console.Out.WriteLine(string.Create(
            invariant,
            $"trajectory   {outcome.TrajectoryTransitUs:F3} +/- {outcome.TrajectoryStandardErrorUs:F3} us "
            + $"({outcome.Ions} ions, {outcome.TrajectoryTransmission:P0} arrived)"));

        Console.Out.WriteLine(string.Create(
            invariant,
            $"diffusion    {outcome.DiffusionTransitUs:F3} us "
            + $"({outcome.DiffusionTransmission:P0} arrived)"));

        if (outcome.DifferenceUs is not null)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"disagreement {outcome.DifferenceUs:F3} us, {outcome.RelativeDifference:P2}, "
                + $"{outcome.StandardErrors:F2} standard errors"));
        }

        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>How far each of a model's figures moves when its mesh is made twice as fine.</summary>
    /// <remarks>
    /// The window's Check mesh. A cloud's figures say that the mesh is not in their interval and to run them again on a finer one; this does that.
    /// </remarks>
    private static int Mesh(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel mesh <model.json> [--json]");
            Console.Error.WriteLine("works every figure out again at half the cell size, and says how far each one moves");
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = MeshCommand.Execute(
            options.Positional[0], options.Has("json") ? null : Console.Error.WriteLine);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        Console.Out.WriteLine(MeshCommand.Say(outcome));

        foreach (var ion in outcome.Figures.GroupBy(f => f.Ion))
        {
            if (ion.Key is { } name)
            {
                Console.Out.WriteLine(name);
            }

            foreach (var figure in ion)
            {
                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  {figure.Name,-24} {Given(figure.AsGiven),16} {Given(figure.Finer),16} {(figure.AsGiven ?? figure.Finer)!.Unit,-5} {MeshCommand.Move(figure)}"));
            }
        }

        Warn([.. outcome.Warnings, .. outcome.FinerWarnings.Select(w => w with { Message = "at half the cell size: " + w.Message })]);

        return (int)ExitCode.Success;

        string Given(FigureEnvelope? one) => one is null ? "-" : one.Value.ToString("G6", invariant);
    }

    /// <summary>Whether the way a model is calculated holds in its gas, all along the flight.</summary>
    /// <remarks>
    /// The window's Gas check. <c>run</c> reports the worst point anywhere in the gas; this says
    /// between where and where, which is what there is to change. It exits as a run does whose
    /// regime is violated, so a script asks the question by the code alone.
    /// </remarks>
    private static int Regime(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel regime <model.json> [--samples N] [--json]");
            Console.Error.WriteLine(
                "flies the ion and says where along its path the way it is calculated does not hold in the gas");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryWholeFlag(options, "samples", 128, 2, 100_000, out var samples, "a whole number of points, 2 or more"))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var profile = RegimeCommand.Execute(options.Positional[0], samples);

        var exit = profile.Excursions.Any(e => e.Severity == nameof(WarningSeverity.ValidityViolation))
            || profile.Warnings.Any(w => w.Severity == WarningSeverity.ValidityViolation && w.Code.StartsWith("regime.", StringComparison.Ordinal))
            ? ExitCode.RegimeViolation
            : ExitCode.Success;

        if (options.Has("json"))
        {
            return Emit(profile, exit);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (profile.Samples.Count > 0)
        {
            var doubtful = profile.Samples.Count(s => s.Violations.Count > 0);

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{profile.Samples.Count} points along the flight, {doubtful} where the '{profile.Mode}' mode is doubtful"));

            Range("pressure", profile.Samples.Select(s => s.PressureMbar), "mbar");
            Range("ion between collisions", profile.Samples.Select(s => s.MeanFreePathMm), "mm");
            Range("gas's own free path", profile.Samples.Select(s => s.GasMeanFreePathMm), "mm");
            Range(string.Create(invariant, $"Knudsen number over {profile.ApertureMm:G4} mm"), profile.Samples.Select(s => s.Knudsen), string.Empty);
            Range("collisions per RF cycle", profile.Samples.Select(s => s.CollisionsPerRfCycle).OfType<double>(), string.Empty);
            Range("field over gas", profile.Samples.Select(s => s.ReducedFieldTd), "Td");
        }

        foreach (var excursion in profile.Excursions)
        {
            Console.Error.WriteLine(string.Create(
                invariant,
                $"  [{excursion.Severity}] {excursion.Code} from {excursion.FromMm:G4} to {excursion.ToMm:G4} mm along the path "
                + $"({excursion.FromUs:G4} to {excursion.ToUs:G4} us): {excursion.Message}"));
        }

        Warn(profile.Warnings);

        return (int)exit;

        // The least and the most, since what decides is at one end of each.
        void Range(string what, IEnumerable<double> values, string unit)
        {
            var all = values.ToList();

            if (all.Count > 0)
            {
                Console.Out.WriteLine(string.Create(invariant, $"  {what,-34} {all.Min():G4} to {all.Max():G4} {unit}").TrimEnd());
            }
        }
    }
}
