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
    private static int Catalog(CommandLine options, string kind)
    {
        // With a name, emit that artifact; without, list what there is.
        if (options.Positional.Count > 0)
        {
            Console.Out.Write(CatalogCommand.Read(kind, options.Positional[0], "/args/0"));
            return (int)ExitCode.Success;
        }

        var outcome = kind == "template" ? CatalogCommand.Templates() : CatalogCommand.Examples();

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        foreach (var entry in outcome.Entries)
        {
            Console.Out.WriteLine(entry.Name);

            if (!string.IsNullOrEmpty(entry.Description))
            {
                Console.Out.WriteLine($"    {Wrap(entry.Description)}");
            }
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Truncates a description to one readable terminal line.</summary>
    private static string Wrap(string text)
    {
        const int Width = 96;

        if (text.Length <= Width)
        {
            return text;
        }

        var cut = text.LastIndexOf(' ', Width);
        return text[..(cut > 0 ? cut : Width)] + "...";
    }

    private static int New(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel new <model.json> --from-template <name> | --from-example <name> | --from-model <model.json> [--dry-run]");
            return (int)ExitCode.ValidationFailure;
        }

        var (kind, name) = options.Value("from-template") is { } template
            ? ("template", template)
            : options.Value("from-example") is { } example
                ? ("example", example)
                : options.PathValue(PathOption.FromModel) is { } model
                    ? ("model", model)
                    : (null, null);

        if (kind is null || name is null)
        {
            return UsageRefusal(
                options,
                "give one of --from-template <name>, --from-example <name> or --from-model <model.json>\n"
                + "run 'einzel templates' or 'einzel examples' to see what there is\n",
                "new needs one of --from-template <name>, --from-example <name> or --from-model <model.json>");
        }

        // Located at the flag that named it, as every other flag error is (FlagPath).
        var outcome = ProjectCommands.New(options.Positional[0], kind, name, options.Has("dry-run"), FlagPath.Of("from-" + kind));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(outcome.Written
            ? $"wrote {outcome.Path} from {outcome.Source}"
            : $"would write {outcome.Path} from {outcome.Source}");

        foreach (var companion in outcome.Companions)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {companion}, which the model reads" : $"would write {companion}, which the model reads");
        }

        // An example brings its own assertion, so say where it landed - otherwise
        // the file appears in tests/ with nothing having mentioned it.
        if (outcome.TestPath is { } test)
        {
            Console.Out.WriteLine(outcome.Written
                ? $"wrote {test} - run 'einzel test' to check it"
                : $"would write {test}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>
    /// The agent acceptance suite: list the tasks, set one up, score an attempt.
    /// </summary>
    /// <remarks>
    /// A development and release tool rather than something a modeling session
    /// reaches for, but it lives behind the same command objects as everything
    /// else (AGT-2) so a harness can drive it the same way. The agent under test
    /// is never given this verb - it gets a project directory and the rest of the
    /// CLI, which is the situation being measured.
    /// </remarks>
    private static int Agents(string[] args, CommandLine options)
    {
        // The sub-verb is the first word that is not a flag or a flag's value, wherever the
        // flags are: `agents --json tasks` is `agents tasks`, as VerbFlags.For reads it.
        var action = VerbFlags.SubVerb(args) ?? "tasks";

        return action switch
        {
            "tasks" => AgentTasks(options),
            "setup" => AgentSetup(options),
            "score" => AgentScore(options),
            _ => AgentUsage(action, options),
        };
    }

    private static int AgentUsage(string action, CommandLine options) =>
        UsageRefusal(
            options,
            $"unknown agents action '{action}'\n"
            + "usage: einzel agents tasks [name]\n"
            + "       einzel agents setup <task> <dir>\n"
            + "       einzel agents score <task> <dir>\n",
            $"'{action}' is not an action agents has",
            "/args/1");

    private static int AgentTasks(CommandLine options)
    {
        // "agents tasks" leaves the action in the positional list, so a named
        // task is the second one.
        var name = options.Positional.Count > 1 ? options.Positional[1] : null;

        if (name is not null)
        {
            var task = AgentSuite.Find(name);

            if (options.Has("json"))
            {
                return Emit(new
                {
                    task.Name,
                    Track = task.Track.ToString(),
                    task.Deliverable,
                    task.Rationale,
                    task.Prompt,
                });
            }

            // The prompt alone on stdout, so a harness can pipe it straight to an
            // agent without stripping anything.
            Console.Out.Write(task.Prompt);
            return (int)ExitCode.Success;
        }

        if (options.Has("json"))
        {
            return Emit(AgentSuite.All.Select(t => new
            {
                t.Name,
                Track = t.Track.ToString(),
                t.Deliverable,
                t.Rationale,
                t.Prompt,
            }));
        }

        foreach (var task in AgentSuite.All)
        {
            Console.Out.WriteLine($"{task.Name,-28} {task.Track,-11} -> {task.Deliverable}");
        }

        return (int)ExitCode.Success;
    }

    private static int AgentSetup(CommandLine options)
    {
        if (options.Positional.Count < 3)
        {
            Console.Error.WriteLine("usage: einzel agents setup <task> <dir>");
            return (int)ExitCode.ValidationFailure;
        }

        var task = AgentSuite.Find(options.Positional[1]);
        var root = Path.GetFullPath(options.Positional[2]);

        if (options.Has("dry-run"))
        {
            Console.Out.WriteLine($"would prepare {root} for '{task.Name}'");
            return (int)ExitCode.Success;
        }

        var layout = AgentSuite.Prepare(task, root);

        Console.Out.WriteLine($"prepared {layout.Root} for '{task.Name}'");
        Console.Out.WriteLine($"the agent should leave {task.Deliverable}");
        return (int)ExitCode.Success;
    }

    private static int AgentScore(CommandLine options)
    {
        if (options.Positional.Count < 3)
        {
            Console.Error.WriteLine("usage: einzel agents score <task> <dir>");
            return (int)ExitCode.ValidationFailure;
        }

        var score = AgentSuite.Score(options.Positional[1], options.Positional[2]);

        if (options.Has("json"))
        {
            return Emit(score, score.Passed ? ExitCode.Success : ExitCode.ValidationFailure);
        }

        foreach (var check in score.Checks)
        {
            var mark = check.Passed ? "ok  " : "FAIL";
            var stream = check.Passed ? Console.Out : Console.Error;
            stream.WriteLine($"{mark} {check.Name}");
            stream.WriteLine($"       {check.Detail}");
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine($"{score.Task} ({score.Track}): {(score.Passed ? "passed" : "failed")}");

        return (int)(score.Passed ? ExitCode.Success : ExitCode.ValidationFailure);
    }

    private static int AgentsMd(CommandLine options)
    {
        var root = options.PathValue(PathOption.Project) ?? (options.Positional.Count > 0 ? options.Positional[0] : ".");
        var outcome = ProjectCommands.AgentsMd(root, options.Has("dry-run"));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(outcome.Written
            ? $"wrote {outcome.Path} ({outcome.Source})"
            : $"would write {outcome.Path} ({outcome.Source})");

        return (int)ExitCode.Success;
    }

    private static int Doctor(CommandLine options)
    {
        var root = options.PathValue(PathOption.Project) ?? (options.Positional.Count > 0 ? options.Positional[0] : null);

        if (root is null && Directory.Exists("models"))
        {
            root = ".";
        }

        var checkCard = options.Has("check-card");

        if (options.Has("json"))
        {
            var all = ProjectCommands.Doctor(root, checkCard);

            return Emit(all, all.Healthy ? ExitCode.Success : ExitCode.ValidationFailure);
        }

        var outcome = ProjectCommands.Doctor(root, checkCard, check =>
        {
            var mark = check.Ok ? "ok  " : "WARN";
            var stream = check.Ok ? Console.Out : Console.Error;
            stream.WriteLine($"{mark} {check.Check,-20} {check.Detail}");
        });

        return (int)(outcome.Healthy ? ExitCode.Success : ExitCode.ValidationFailure);
    }

    /// <summary>What a project holds, and the state of each part of it.</summary>
    /// <remarks>
    /// <para>
    /// A peer of <c>verify</c> rather than a replacement for it. Verify answers "do the
    /// stored results still stand" and walks the manifests to do it, which makes it
    /// structurally blind to a model nobody has run - the state most models in a working
    /// project are in.
    /// </para>
    /// <para>
    /// Exit code follows the same rule verify uses: a drifted result is a project that has
    /// moved on rather than an engine failure, and a model that does not validate is a
    /// thing to fix. A model that has simply never been run is neither, so it does not
    /// change the exit code.
    /// </para>
    /// </remarks>
    private static int Project(CommandLine options)
    {
        var root = options.PathValue(PathOption.Project)
            ?? (options.Positional.Count > 0 ? options.Positional[0] : ".");

        var outcome = ProjectCommand.Execute(root);

        var wrong = outcome.Models.Count(m => !m.Valid) + outcome.Drifted;
        var code = wrong == 0 ? ExitCode.Success : ExitCode.ValidationFailure;

        if (options.Has("json"))
        {
            // Warnings go out in the wire form every other verb uses: the severity as a
            // name and GRD-3's suppressibility spelled out. Serializing the engine's own
            // record here would emit the severity as a bare integer and drop
            // `suppressible` entirely - a reader could not tell a note from a violation,
            // which is the one thing GRD-3 is about.
            //
            // The outcome keeps the engine record rather than the wire one because the
            // shell reads it too, and a property typed from Einzel.Io would pull the file
            // format into the window (UI-1). Same reason ResultsCommand has FigureEnvelope.
            return Emit(
                new
                {
                    outcome.Root,
                    outcome.Models,
                    outcome.Studies,
                    outcome.Figures,
                    outcome.Tests,
                    outcome.ExtensionNames,
                    outcome.Orphans,
                    outcome.NeverRun,
                    outcome.Drifted,
                    Warnings = outcome.Warnings.Select(w => new Io.WarningJson
                    {
                        Code = w.Code,
                        Message = w.Message,
                        Severity = w.Severity.ToString(),
                        Suppressible = w.IsSuppressible,
                    }).ToList(),
                },
                code);
        }

        Console.Out.WriteLine(outcome.Root);
        Console.Out.WriteLine();

        if (outcome.Models.Count == 0)
        {
            Console.Out.WriteLine("no models");
        }

        foreach (var model in outcome.Models)
        {
            // Three states, kept apart because they call for different things: invalid is
            // a thing to fix, stale is a thing to re-run, and never-run is neither - it is
            // simply where a model starts.
            var mark =
                !model.Valid ? "INVALID"
                : !model.Ran ? "not run"
                : model.Current ? "ok     "
                : "STALE  ";

            var stream = model.Valid && (model.Current || !model.Ran)
                ? Console.Out
                : Console.Error;

            stream.WriteLine(
                $"{mark} {model.Path}"
                + (model.TransportMode is { } mode and not "trajectory" ? $"  [{mode}]" : string.Empty));

            if (model.Problem is { } why)
            {
                Console.Error.WriteLine($"        {why}");
            }

            if (model.OnlySome is { } some)
            {
                Console.Error.WriteLine($"        {some}");
            }

            foreach (var drift in model.Drift)
            {
                Console.Error.WriteLine($"        {drift}");
            }

            foreach (var note in model.Notes)
            {
                Console.Out.WriteLine($"        note: {note}");
            }
        }

        foreach (var orphan in outcome.Orphans)
        {
            Console.Error.WriteLine($"ORPHAN  {orphan.Manifest} - {orphan.Model}");
        }

        Console.Out.WriteLine();

        foreach (var (one, many, items) in new[]
        {
            ("study", "studies", outcome.Studies),
            ("figure", "figures", outcome.Figures),
            ("test", "tests", outcome.Tests),
            ("extension", "extensions", outcome.ExtensionNames),
        })
        {
            if (items.Count > 0)
            {
                Console.Out.WriteLine($"{items.Count} {(items.Count == 1 ? one : many)}: {string.Join(", ", items)}");
            }
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine(
            $"{outcome.Models.Count} model{(outcome.Models.Count == 1 ? string.Empty : "s")}, {outcome.NeverRun} never run, "
            + $"{outcome.Drifted} with a result that no longer stands");

        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)code;
    }

    private static int Verify(CommandLine options)
    {
        var root = options.PathValue(PathOption.Project)
            ?? (options.Positional.Count > 0 ? options.Positional[0] : ".");

        var outcome = VerifyCommand.Execute(root);

        if (options.Has("json"))
        {
            return Emit(outcome, outcome.AllCurrent ? ExitCode.Success : ExitCode.ValidationFailure);
        }

        if (outcome.Results.Count == 0)
        {
            Console.Out.WriteLine($"no stored results under {outcome.Root}");
            return (int)ExitCode.Success;
        }

        foreach (var result in outcome.Results)
        {
            var mark = result.Current ? "ok  " : "STALE";
            var stream = result.Current ? Console.Out : Console.Error;
            stream.WriteLine($"{mark} {result.Manifest}");

            foreach (var drift in result.Drift)
            {
                Console.Error.WriteLine($"       {drift}");
            }

            foreach (var note in result.Notes)
            {
                Console.Out.WriteLine($"       note: {note}");
            }
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine($"{outcome.Current} of {outcome.Results.Count} results still stand");

        // A stale result is not an engine failure, it is a project that has moved
        // on; the exit code says so without a caller parsing anything.
        return (int)(outcome.AllCurrent ? ExitCode.Success : ExitCode.ValidationFailure);
    }

    /// <summary>An account of a project's runs, for a person to read (Amendment 43).</summary>
    /// <remarks>
    /// <para>
    /// A verb rather than a shell view, so AGT-2 holds: nothing exists only in the window,
    /// and an agent asking what a night of runs produced gets the same account through
    /// <c>--json</c> that a person gets as a page.
    /// </para>
    /// <para>
    /// <b>The page is written and not opened.</b> Launching a browser would make this the
    /// one verb with a side effect outside the project, and a report generated on a
    /// headless machine over ssh is exactly the case that wants the file and not the
    /// window.
    /// </para>
    /// </remarks>
    private static int Report(CommandLine options)
    {
        var root = options.PathValue(PathOption.Project)
            ?? (options.Positional.Count > 0 ? options.Positional[0] : ".");

        var outcome = ReportCommand.Execute(root);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var target = options.PathValue(PathOption.Out) ?? ReportCommand.UsualPath(outcome);
        var page = ReportCommand.Page(outcome);

        if (options.Has("dry-run"))
        {
            Console.Out.WriteLine(
                $"would write {target} ({outcome.Runs.Count} run(s), {page.Length:N0} bytes)");

            return (int)ExitCode.Success;
        }

        // A named directory is created rather than refused, since `--out reports/tonight.html`
        // is the obvious way to keep a series of them and failing on the first is a poor
        // answer. The default target's directory is the project root and always exists.
        ArtifactFiles.WriteText(options.PathValue(PathOption.Out) is null ? null : "out", target, page);

        foreach (var run in outcome.Runs)
        {
            var mark = run.Unreadable is not null ? "BROKEN"
                : run.Study is not null && run.Current ? "study"
                : run.Result is null ? "NOANSWER"
                : run.Current ? "ok" : "STALE";

            // A study's answer is not a fault, so it does not go to stderr with the ones
            // that need doing something about.
            var stream = mark is "ok" or "study" ? Console.Out : Console.Error;

            stream.WriteLine(
                $"{mark,-9}{run.Manifest,-46}{(run.Study is { } study ? "  " + study.Kind : $"{run.Numbers.Count,3} number(s)")}, "
                + $"{run.Warnings.Count} warning(s)"
                // Only where there is a timeline, since a beamline has none and a count of
                // zero phases on every ordinary run is the kind of line a reader learns to
                // skip past - taking the ones that mean something with it.
                + (run.Phases.Count > 0 ? $", {run.Phases.Count} phase(s)" : ""));
        }

        // Diagnostics on stderr and the result on stdout (CLI-2), so a caller piping this
        // gets the path and nothing else.
        if (outcome.Runs.Count > 0)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine(
                $"{outcome.Current} of {outcome.Runs.Count} run(s) still stand"
                + (outcome.WithoutResult > 0
                    ? $"; {outcome.WithoutResult} stored no result document"
                    : "")
                + (outcome.Unreadable > 0
                    ? $"; {outcome.Unreadable} stored one this build cannot read"
                    : "")
                + (outcome.Interrupted > 0
                    ? $"; {outcome.Interrupted} did not finish, or has not yet"
                    : ""));
        }

        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        Console.Out.WriteLine(target);

        return (int)ExitCode.Success;
    }

    private static int Export(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel export <model.json> [--mesh | --composite [--out <file>]] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("writes the solved potential field as VTK ImageData for ParaView");
            Console.Error.WriteLine("  --mesh  write the conductor surfaces as Wavefront OBJ instead,");
            Console.Error.WriteLine("          one named object per electrode, for any 3D renderer");
            Console.Error.WriteLine("  --composite  sample the field a run flies through (all elements summed) on a");
            Console.Error.WriteLine("          regular grid and write potential and E together, at one instant:");
            Console.Error.WriteLine("          [--box-mm x0,y0,z0,x1,y1,z1] [--step-mm s] [--at-us t]");
            Console.Error.WriteLine("  --out   where to write either of those, in place of .einzel/. The solved field");
            Console.Error.WriteLine("          is a file for each part of it, and has no one name to give");
            return (int)ExitCode.ValidationFailure;
        }

        var modelPath = Path.GetFullPath(options.Positional[0]);
        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);
        var layout = new ProjectLayout(root);
        var dryRun = options.Has("dry-run");

        // A mesh and a field volume are different artifacts about the same model, so this
        // is a choice of what to export rather than of how - which is why it is a flag on
        // 'export' and not a verb of its own.
        ExportOutcome outcome;
        var to = options.PathValue(PathOption.Out);

        if (to is not null && !options.Has("composite") && !options.Has("mesh"))
        {
            Refuse(options, "out", "--out names one file, and the solved field is written as one for each part of it. Give --composite or --mesh with it");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Has("composite"))
        {
            Core.Geometry.Vec3? boxMin = null;
            Core.Geometry.Vec3? boxMax = null;

            if (options.Value("box-mm") is { } box)
            {
                if (!TryNumbers(box, 6, out var v))
                {
                    Refuse(options, "box-mm", $"--box-mm takes six numbers, x0,y0,z0,x1,y1,z1, in millimeters (no spaces), and '{box}' is not that.");
                    return (int)ExitCode.ValidationFailure;
                }

                boxMin = new Core.Geometry.Vec3(v[0], v[1], v[2]);
                boxMax = new Core.Geometry.Vec3(v[3], v[4], v[5]);
            }

            if (!TryNumberFlag(options, "step-mm", "a number of millimeters", out var step)
                || !TryNumberFlag(options, "at-us", "a number of microseconds", out var instant))
            {
                return (int)ExitCode.ValidationFailure;
            }

            outcome = ExportCommand.Composite(modelPath, layout, boxMin, boxMax, step, instant, dryRun, to);
        }
        else
        {
            outcome = options.Has("mesh")
                ? ExportCommand.Mesh(modelPath, layout, dryRun, to)
                : ExportCommand.Vtu(modelPath, layout, dryRun);
        }

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {artifact}" : $"would write {artifact}");
        }

        if (outcome.Grid is { } grid)
        {
            Console.Out.WriteLine(grid);
        }

        // The files carry these in their headers; the terminal says them too, on stderr, so
        // somebody who never opens the header in a text editor still hears them (GRD-2).
        Warn(outcome.Warnings);

        return (int)ExitCode.Success;
    }

    /// <summary>The extension authoring loop: list, test, register.</summary>
    private static int Ext(string[] args, CommandLine options)
    {
        // The sub-verb wherever the flags are: `ext --json list` and `ext --project p list` are
        // `ext list`, as VerbFlags.For reads them.
        var action = VerbFlags.SubVerb(args) ?? "list";

        // Each action is a handler of its own, as each of render's kinds is: the flags one reads
        // are its own, and the registry is keyed by the action.
        if (action == "list")
        {
            return ExtList(options);
        }

        if (action == "test")
        {
            return ExtTest(options);
        }

        if (action == "register")
        {
            return ExtRegister(options);
        }

        return UsageRefusal(
            options,
            $"unknown 'ext' action '{action}'\nusage: einzel ext list | test <name> | register <name>\n",
            $"'{action}' is not an action ext has",
            "/args/1");
    }

    private static ProjectLayout ExtProject(CommandLine options) =>
        new(options.PathValue(PathOption.Project) ?? InferProjectRoot(Directory.GetCurrentDirectory()));

    private static int ExtList(CommandLine options)
    {
        var project = ExtProject(options);

        var outcome = ExtensionCommand.List(project);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(
            $"engine {outcome.EngineVersion}, interpreter {outcome.Interpreter ?? "NOT FOUND"}");

        if (outcome.Extensions.Count == 0)
        {
            Console.Out.WriteLine("no extensions installed");
        }

        foreach (var entry in outcome.Extensions)
        {
            // LIC-2. An extension is third-party code run against this engine,
            // and a missing license is printed as MISSING rather than left off the
            // line: the one extension worth asking about must not look like the
            // ones that answered.
            Console.Out.WriteLine(
                $"  {entry.Name} {entry.Version}  {entry.Kind}/{entry.Trust}"
                + $"  license {entry.License ?? "NOT DECLARED"}"
                + $"{(entry.Incompatibility is null ? string.Empty : "  INCOMPATIBLE: " + entry.Incompatibility)}");
        }

        // EXT-3 asks for OS-level isolation this build does not apply, and
        // somebody deciding whether to run agent-authored code needs to know
        // that before they run it rather than after.
        Console.Error.WriteLine();
        Console.Error.WriteLine("the subprocess runner does NOT enforce:");

        foreach (var gap in outcome.UnenforcedContainment)
        {
            Console.Error.WriteLine($"  - {gap}");
        }

        return (int)ExitCode.Success;
    }

    private static int ExtTest(CommandLine options)
    {
        var project = ExtProject(options);
        var rest = options.Positional.Skip(1).ToList();

        if (rest.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel ext test <name> [--from-model <model.json> | --input <file.json>] [--project <dir>] [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        var given = options.PathValue(PathOption.FromModel);
        ExtensionTestOutcome outcome;

        if (options.PathValue(PathOption.Input) is { } file)
        {
            if (given is not null)
            {
                Refuse(options, "from-model", "--input gives what to hand the extension, and --from-model works it out from a model: give one of them");
                return (int)ExitCode.ValidationFailure;
            }

            System.Text.Json.Nodes.JsonNode? payload;
            var text = File.ReadAllText(Path.GetFullPath(file));

            try
            {
                payload = System.Text.Json.Nodes.JsonNode.Parse(text);
            }
            catch (System.Text.Json.JsonException malformed)
            {
                // The caller's file, not a defect in the engine: it was exit 6.
                Refuse(options, "input", $"--input takes a JSON file, and '{file}' does not read as JSON: {malformed.Message}");
                return (int)ExitCode.ValidationFailure;
            }

            outcome = ExtensionCommand.Test(project, rest[0], payload);
        }
        else
        {
            outcome = ExtensionCommand.TestOnModel(project, rest[0], given);
        }

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(
            $"{outcome.Name} {outcome.Version} returned in {outcome.ElapsedMs:F0} ms:");

        Console.Out.WriteLine(outcome.Output?.ToJsonString() ?? "null");

        if (given is null && !options.Has("input"))
        {
            Console.Error.WriteLine("it was handed no settings and no figures; --from-model <model.json> hands it a model's, as a study does");
        }

        if (outcome.Diagnostics is { } diagnostics)
        {
            Console.Error.Write(diagnostics);
        }

        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    private static int ExtRegister(CommandLine options)
    {
        var project = ExtProject(options);
        var rest = options.Positional.Skip(1).ToList();

        if (rest.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel ext register <name> [--kind objective|analysis|geometry|"
                + "sequence|interchange] [--from-model <model.json>] [--project <dir>] [--dry-run] [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        var kinds = Enum.GetValues<Einzel.Extensions.ExtensionKind>();

        if (!TryChoiceFlag(options, "kind", kinds.Select(k => k.ToString().ToLowerInvariant()), out var kindName))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var kind = kindName is null
            ? Einzel.Extensions.ExtensionKind.Objective
            : kinds.First(k => string.Equals(k.ToString(), kindName, StringComparison.OrdinalIgnoreCase));

        var created = ExtensionCommand.Register(project, rest[0], kind, options.Has("dry-run"), options.PathValue(PathOption.FromModel));

        foreach (var file in created)
        {
            Console.Out.WriteLine(options.Has("dry-run") ? $"would write {file}" : $"wrote {file}");
        }

        return (int)ExitCode.Success;
    }

    private static int Init(CommandLine options)
    {
        var root = options.Positional.Count > 0 ? options.Positional[0] : ".";

        if (!TryChoiceFlag(options, "vcs", VcsNames, out var vcs, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Has("dry-run"))
        {
            Console.Out.WriteLine($"would create a project at {Path.GetFullPath(root)}");
            return (int)ExitCode.Success;
        }

        var outcome = InitCommand.Execute(root, withGit: vcs == "git");

        if (options.Has("json"))
        {
            Console.Out.Write(CommandJson.Write(outcome));
            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine(outcome.AlreadyExisted
            ? $"Project already present at {outcome.Root}; missing pieces added."
            : $"Created project at {outcome.Root}");

        foreach (var item in outcome.Created)
        {
            Console.Out.WriteLine($"  {item}");
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine("Next: einzel run models/reflectron.json --vtu");
        return (int)ExitCode.Success;
    }

    /// <summary>A word as a command printed for pasting carries it.</summary>
    /// <remarks>
    /// Left bare when it holds only characters no shell treats specially; otherwise single-quoted,
    /// which PowerShell and POSIX shells both read literally - so a path with a space, a
    /// <c>$</c> or a backslash pastes as itself rather than as something the shell expanded
    /// (from review). An embedded single quote is written the POSIX way, <c>'\''</c>.
    /// </remarks>
    internal static string ShellWord(string word) =>
        word.Length > 0 && word.All(c => char.IsAsciiLetterOrDigit(c) || "_-.,/:=+@%".Contains(c, StringComparison.Ordinal))
            ? word
            : "'" + word.Replace("'", @"'\''", StringComparison.Ordinal) + "'";
}
