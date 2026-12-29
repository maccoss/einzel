using Einzel.Core.Model;
using System.Globalization;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Cli;

/// <summary>The CLI entry point.</summary>
/// <remarks>
/// <para>
/// Spec section 15 makes this the primary surface, and section 6 makes it a peer
/// of the MCP server and the shell rather than a layer under them. Everything
/// here is argument parsing and formatting; the work happens in Einzel.Commands,
/// which the other two surfaces call identically (AGT-2).
/// </para>
/// <para>
/// Arguments are parsed by hand rather than with a library. The surface is small,
/// and PERF-8 budgets 500 ms from cold start to first output with no network call
/// in that path — a budget worth not spending on a parser's reflection.
/// </para>
/// </remarks>
public static partial class Program
{
    /// <summary>Runs the CLI.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>A process exit code (CLI-3).</returns>
    public static int Main(string[] args)
    {
        // Whether this call has written anything to stdout, so that a refusal raised after a verb
        // wrote its own result does not add a second document to it. The console's writer is
        // swapped for a counting one - once, by the first call in the process to enter, shared by
        // every call running, and put back by the last to leave - and each write through it marks
        // the call running on the writing flow, so the flag is this call's own (StdoutTally).
        using var tally = StdoutTally.Enter();

        // Under --json every way a call can fail ends in one JSON document on stdout. Asked of
        // the parsed command line, as every verb asks it, so --json=true is --json here too - and
        // parsed once, inside the try below, so a failure in the parse is caught like any other.
        // Until it has parsed, the raw words are all there is to ask: a parse that throws still
        // ends in one document for a caller who asked for one.
        var json = args is not null && args.Any(a => a is "--json" || (a?.StartsWith("--json=", StringComparison.Ordinal) ?? false));

        void Refuse(string code, string constraint, string? suggestion = null) =>
            WriteRefusal(json, [new EinzelError { Code = code, Path = "/", Constraint = constraint, Suggestion = suggestion }]);

        // Kept outside the try, so a refusal raised later can say where a word stood on the line.
        CommandLine? options = null;

        try
        {
            options = args is { Length: > 0 } ? CommandLine.Parse(args) : null;
            json = options?.Has("json") ?? json;

            return Dispatch(args!, options);
        }
        catch (EinzelException failure)
        {
            // Every error, not the first: a command that validated on its way to something
            // else found them all, and a caller fixing one per round trip is a caller who was
            // told less than the platform knew.
            foreach (var error in failure.Errors)
            {
                Console.Error.WriteLine(error.ToString());
            }

            // And under --json the same errors on stdout (AGT-3), whichever layer raised them.
            // A refusal made here in the command line was already JSON; one thrown from a command
            // - a relief of zero, a box written backwards, a destination that cannot be written -
            // left an agent an empty stream and an exit code.
            WriteRefusal(json, failure.Errors);

            // CLI-3 wants a distinct exit code per failure class, and the class is
            // in the error rather than in how it reached here. A regime violation
            // raised as a refusal is the same finding as one raised as a warning on
            // a completed run, and a caller branching on the exit code should not
            // have to know which route it took.
            return (int)ExitFor(failure.Error);
        }
        catch (FileNotFoundException failure)
        {
            // A file that is not there because a word meant as --progress's value was read as the
            // model - `run --progress 5s` - says it may have been, rather than only that 5s does
            // not exist. Only for a word that could be a mistyped number: a model path with a
            // typo in it after a bare --progress is just a model path with a typo.
            var note = options is null ? null : BareFollowerNote(options, f => SamePath(f.Word, failure.FileName) && LooksNumeric(f.Word));
            var message = note is null ? failure.Message : $"{failure.Message.TrimEnd('.')}; {note}";

            Console.Error.WriteLine(message);
            Refuse(ErrorCodes.SchemaInvalid, message, "check the path; it is read relative to the directory the command is run from");
            return (int)ExitCode.ValidationFailure;
        }
        catch (DirectoryNotFoundException failure)
        {
            Console.Error.WriteLine(failure.Message);
            Refuse(ErrorCodes.SchemaInvalid, failure.Message, "check the path; it is read relative to the directory the command is run from");
            return (int)ExitCode.ValidationFailure;
        }
        catch (IOException failure)
        {
            Console.Error.WriteLine(failure.Message);
            Refuse(ErrorCodes.InternalError, failure.Message);
            return (int)ExitCode.InternalError;
        }
        catch (UnauthorizedAccessException failure)
        {
            Console.Error.WriteLine(failure.Message);
            Refuse(ErrorCodes.InternalError, failure.Message);
            return (int)ExitCode.InternalError;
        }
#pragma warning disable CA1031 // The process boundary is exactly where a catch-all belongs.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            // A defect in the platform, which AGT-3 classes as always a bug
            // report. The type and the stack are what makes it reportable, so they
            // are printed rather than swallowed - but on stderr, and behind a
            // distinct exit code, so a caller can tell an engine defect from a bad
            // model without parsing anything.
            Console.Error.WriteLine($"{ErrorCodes.InternalError}: {failure.GetType().Name}: {failure.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine("This is a defect in einzel, not in your model. Please report it with the");
            Console.Error.WriteLine($"command you ran and this trace, against engine {EngineBuild.Version}:");
            Console.Error.WriteLine();
            Console.Error.WriteLine(failure.StackTrace);
            Refuse(
                ErrorCodes.InternalError,
                $"{failure.GetType().Name}: {failure.Message}",
                $"this is a defect in einzel, not in your model; please report it with the command and the trace on stderr, against engine {EngineBuild.Version}");
            return (int)ExitCode.InternalError;
        }
    }

    private static int Dispatch(string[] args, CommandLine? parsed)
    {
        if (args.Length == 0)
        {
            Console.Out.Write(Usage);
            return (int)ExitCode.Success;
        }

        if (args[0] is "-h" or "--help" or "help" or "--version")
        {
            return TopLevel(args, parsed!);
        }

        // A flag every verb reads, written in front of the verb: the parser skips the first word,
        // so `einzel --json run m.json` was "unknown command '--json'", with nothing on stdout
        // although JSON was asked for. Refused naming where it goes, as JSON, since it was.
        if (args[0] is "--json" || args[0].StartsWith("--json=", StringComparison.Ordinal))
        {
            var misplaced = new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/args/0",
                Constraint = $"'{args[0]}' stands where the command goes",
                Suggestion = "write --json after the command, as 'einzel <command> ... --json'",
            };

            Console.Error.WriteLine(misplaced.ToString());
            WriteRefusal(json: true, [misplaced]);
            return (int)ExitCode.ValidationFailure;
        }

        // Parsed once, by Main, inside its catch: parsed again here, a failure in the parse
        // would have escaped the catch-all the first time and never reached here.
        var options = parsed!;

        // --help after a verb is that verb's help and nothing else: the verb does not run. It
        // was "left to the verb", and most verbs never looked - `einzel test --help` ran the
        // tests, `einzel init --help` made a project where it stood, and since a command line
        // asking for help was not checked either, `run m.json --vtuu --help` ran the model. The
        // request is held to itself first (HelpProblem): the rest of the line is not read.
        if (options.Has("help") && VerbHelp.For(args, Usage) is { } help)
        {
            if (Malformed(args, options))
            {
                return (int)ExitCode.ValidationFailure;
            }

            Console.Out.Write(options.Has("json") ? CommandJson.Write(help) : help.Text());
            return (int)ExitCode.Success;
        }

        if (Malformed(args, options))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return args[0] switch
        {
            "init" => Init(options),
            "new" => New(options),
            "validate" => Validate(options),
            "outline" => Outline(options),
            "electrode" => Electrode(args, options),
            "phase" => Phase(args, options),
            "ion" => Ion(args, options),
            "plane" => Plane(args, options),
            "source" => Source(args, options),
            "detector" => Detector(args, options),
            "parameter" => Parameter(args, options),
            "gas" => GasField(args, options),
            "project" => Project(options),
            "estimate" => Estimate(options),
            "solve" => Solve(options),
            "probe" => Probe(options),
            "run" => Run(options),
            "sweep" => Sweep(options),
            "optimize" or "optimise" => Optimize(options), // legacy-spelling: still accepted, not advertised
            "scan" => Scan(options),
            "boundary" => Boundary(options),
            "preview" => Preview(options),
            "test" => Test(options),
            "expect" => Expect(options),
            "verify" => Verify(options),
            "report" => Report(options),
            "export" => Export(options),
            "render" => Render(args, options),
            "ext" => Ext(args, options),
            "compare" => Compare(options),
            "schema" => Schema(options),
            "templates" => Catalog(options, "template"),
            "examples" => Catalog(options, "example"),
            "agents-md" => AgentsMd(options),
            "agents" => Agents(args, options),
            "doctor" => Doctor(options),
            _ => Unknown(args[0], options),
        };
    }

    /// <summary>
    /// Refuses, before a known verb does anything, a flag it does not read, a value-taking flag
    /// given no value, and more positional arguments than it takes - naming each.
    /// </summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <param name="options">The parsed command line.</param>
    /// <returns>True when the command line was refused; the reason is on stderr, and on stdout as JSON under --json.</returns>
    /// <remarks>
    /// Asked of the verb's own flags (<see cref="VerbFlags.ByVerb"/>), so a flag is called
    /// "unknown" only where that verb does not read it and "takes a value" only where it is one
    /// that verb reads as a value. An unknown command is left to the "unknown command" answer;
    /// <c>render</c> with no kind is held to every flag any kind reads; and a command line asking
    /// for <c>--help</c> never gets here - <see cref="Dispatch"/> answers it with the verb's help
    /// (<see cref="VerbHelp"/>) before anything is checked or run.
    /// </remarks>
    private static bool Malformed(string[] args, CommandLine options) =>
        CommandLineProblem(args, options) is { } refusal && !Refuse(options, refusal);

    /// <summary>
    /// What is wrong with a command line before its verb runs, or null where nothing is: a flag
    /// the verb does not read, a flag that takes a value given none, an argument too many.
    /// </summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <returns>The refusal, located at the flag or the argument; null for a command line the verb is handed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    /// <remarks>
    /// Public so that a command line written down somewhere - in a suggestion, a usage line, a
    /// page of the documentation - can be held to what the CLI accepts: an error that said "see
    /// 'einzel schema --units'" named a flag nothing read.
    /// </remarks>
    public static EinzelError? CommandLineProblem(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return CommandLineProblem(args, CommandLine.Parse(args));
    }

    /// <summary>A sub-verb the verb does not have, refused naming those it has; null where there is none.</summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <param name="path">Where the verb stands on the line as the user typed it.</param>
    private static EinzelError? UnknownSubVerbError(IReadOnlyList<string> args, string path)
    {
        if (VerbFlags.UnknownSubVerb(args) is not { } unknown)
        {
            return null;
        }

        var (article, noun) = args[0] == "render" ? ("a", "kind") : ("an", "action");
        var whose = args[0].EndsWith('s') ? args[0] + "'" : args[0] + "'s";

        return new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = path,
            Constraint = $"'{unknown}' is not {article} {noun} {args[0]} has",
            Suggestion = $"{whose} {noun}s are {string.Join(", ", VerbFlags.SubVerbsOf(args[0]))}"
                + (args[0] == "render" ? "; a model given after the flags is drawn as a section, as in 'einzel render --dry-run <model.json>'" : string.Empty),
        };
    }

    /// <summary>
    /// What is wrong with a request for help itself, or null: <c>--help</c> given a value other
    /// than <c>true</c>, or more than once, as any switch is refused; and a sub-verb the verb does
    /// not have, which answered with every sub-verb's help.
    /// </summary>
    /// <remarks>
    /// Nothing else on the line is read: help wins, and lists the flags the verb does read, so
    /// <c>run m.json --vtuu --help</c> is run's help. What is checked is only what the help request
    /// is made of - a switch, and the command it names.
    /// </remarks>
    private static EinzelError? HelpProblem(IReadOnlyList<string> args, CommandLine options, string verbPath) =>
        HelpRequestProblem(options, leading: 0) ?? UnknownSubVerbError(args, verbPath);

    /// <summary>
    /// What is wrong with the switches a request for help or the version is made of, or null:
    /// <c>--help</c> or <c>--json</c> given a value other than <c>true</c>, or given more than once.
    /// </summary>
    /// <param name="options">The parsed command line.</param>
    /// <param name="leading">
    /// Requests for help written as the first word, which the parser does not read: one for
    /// <c>einzel help run</c>, so <c>einzel help run --help</c> is help asked for twice, as
    /// <c>einzel run --help --help</c> is.
    /// </param>
    /// <remarks>
    /// <c>--json</c> is checked because the answer is written by it: a help path asked
    /// <c>options.Has("json")</c>, true for any value, so <c>run --help --json=false</c> wrote JSON
    /// where the same switch on a verb that runs is refused.
    /// </remarks>
    private static EinzelError? HelpRequestProblem(CommandLine options, int leading)
    {
        var given = options.Values("help");

        if (given.FirstOrDefault(v => v is not null && v != "true") is { } value)
        {
            return new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = FlagPath.Of("help"),
                Constraint = $"--help is a switch and takes no value, and was given '{value}'",
                Suggestion = "write --help alone",
            };
        }

        if (given.Count + leading > 1)
        {
            return new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = FlagPath.Of("help"),
                Constraint = $"help was asked for {given.Count + leading} times",
                Suggestion = leading > 0 ? "ask for help once, as 'einzel help <command>' or 'einzel <command> --help'" : "give --help once",
            };
        }

        var json = options.Values("json");

        if (json.FirstOrDefault(v => v is not null && v != "true") is { } format)
        {
            return new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = FlagPath.Of("json"),
                Constraint = $"--json is a switch and takes no value, and was given '{format}'",
                Suggestion = "write --json alone to turn it on, and leave it out to leave it off",
            };
        }

        if (json.Count > 1)
        {
            return new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = FlagPath.Of("json"),
                Constraint = $"--json was given {json.Count} times",
                Suggestion = "give --json once",
            };
        }

        return null;
    }

    private static EinzelError? CommandLineProblem(string[] args, CommandLine options)
    {
        if (options.Has("help"))
        {
            return HelpProblem(args, options, "/args/0");
        }

        // A sub-verb its verb does not have, refused naming those it has: with no flag table to
        // check against, the flags after it went unchecked.
        if (UnknownSubVerbError(args, "/args/0") is { } unknown)
        {
            return unknown;
        }

        // A bare `--`, or `--=x`: a flag with no name. Not the end-of-options mark other tools
        // read it as - nothing here reads it so - and it reached FlagPath.Of("") as an internal
        // error, exit 6, on every verb.
        // A name of only spaces - `"-- "`, `"-- =x"` - is no name either, and reached
        // FlagPath.Of the same way.
        if (options.Flags.Any(string.IsNullOrWhiteSpace))
        {
            return new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/args",
                Constraint = "'--' with no name after it is not a flag, and einzel does not read it as the end of the flags",
                Suggestion = "leave it out; an argument that begins with a dash is written with its folder, as ./-name.json",
            };
        }

        if (VerbFlags.For(args) is not var (key, flags))
        {
            // A verb with sub-verbs given none - `render --zzz` - has no table of its own, and
            // its flags went unchecked on the way to a usage that did not mention them. Held to
            // every flag any of its sub-verbs reads: one that none reads is refused by name.
            return args.Length > 0 && VerbFlags.Union(args[0]) is { } union
                ? options.Flags.Where(f => !union.Knows(f)).Select(f => UnknownFlag(args[0], union, f)).FirstOrDefault()
                : null;
        }

        EinzelError? refusal = null;

        foreach (var flag in options.Flags)
        {
            if (!flags.Knows(flag))
            {
                refusal = UnknownFlag(key, flags, flag);
                break;
            }

            // A flag given twice, where the verb reads it once: one of the two was dropped
            // without a word - the last won, so `--project a --project b` ran in b and
            // `--width-mm 80 ... --width-mm 160` drew 160. Refused, as the model format refuses a
            // key written twice; only a flag that means "and also" (--set) may repeat.
            var times = options.Values(flag).Count;

            if (times > 1 && !flags.Repeatable.Contains(flag) && !flags.Refused.Contains(flag))
            {
                var given = options.Values(flag).Where(v => v is not null).Distinct(StringComparer.Ordinal).ToList();

                refusal = new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = FlagPath.Of(flag),
                    Constraint = $"--{flag} was given {times} times, and {key} reads it once"
                        + (given.Count > 1 ? $" (it was given {string.Join(" and ", given.Select(v => $"'{v}'"))})" : string.Empty),
                    Suggestion = $"give --{flag} once",
                };
                break;
            }

            // A switch given a value. `--json=true` is --json, as it has been; any other value
            // was read as the switch being on - `--json=false` wrote JSON, `--vtu=no` wrote the
            // file, `--dry-run=false` was a dry run.
            if (flags.IsSwitch(flag) && options.Value(flag) is { } on && on != "true")
            {
                refusal = new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = FlagPath.Of(flag),
                    Constraint = $"--{flag} is a switch and takes no value, and was given '{on}'",
                    Suggestion = $"write --{flag} alone to turn it on, and leave it out to leave it off",
                };
                break;
            }

            // Every occurrence, not the last: `--set --set r=7` gave the first --set no value and
            // only the second was asked. And an empty value is no value: `--out=` (or `--out ""`)
            // handed the empty string to a reader that made a path of it, and Path.GetFullPath("")
            // came out as an internal error, exit 6. A flag whose value may be left off may be
            // bare, but given a value, an empty one is none. Empty only: a single space is a value
            // somebody may mean - a caption, a label - and a reader that cannot take one refuses
            // it itself.
            var values = options.Values(flag);

            // A file named by nothing but spaces names no file: refused at its flag, where the
            // path reader would have made one of it and failed inside the engine.
            var path = VerbFlags.IsPath(flag) ? values.FirstOrDefault(v => v is { Length: > 0 } && string.IsNullOrWhiteSpace(v)) : null;

            if (path is not null)
            {
                refusal = new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = FlagPath.Of(flag),
                    Constraint = $"--{flag} takes a path, and '{path}' is only spaces",
                    Suggestion = $"give --{flag} a file or folder by name",
                };
                break;
            }

            var emptied = values.Any(v => v is { Length: 0 });

            if ((flags.Values.Contains(flag) && values.Any(v => v is null)) || ((flags.Values.Contains(flag) || flags.Optional.Contains(flag)) && emptied))
            {
                // Whether the file is a study decides what a bare --snapshots is told, and asking
                // means reading it: done only for an argument that can name a file. A blank one is
                // the mistake to report, and is, below. With no argument at all there is nothing to
                // read and nothing else to report first, so the flag is refused here by name:
                // skipping it too left `estimate --snapshots` to the usage, which said nothing about it.
                if (StudyDecidesTheSuggestion(key, flag) && options.Positional.Count > 0 && !NamesAFile(options))
                {
                    continue;
                }

                var study = StudyDecidesTheSuggestion(key, flag) && NamesAFile(options) && IsStudy(options.Positional[0]);

                refusal = new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = FlagPath.Of(flag),
                    Constraint = emptied
                        ? $"--{flag} takes a value, and the one given is empty"
                        : $"--{flag} takes a value, and none was given (the next argument is a flag, or there is none)",
                    Suggestion = study
                        ? "leave out --snapshots: a study records no instants"
                        : $"give --{flag} its value, as --{flag} <value>",
                };
                break;
            }
        }

        // A flag written with one dash: `run -vtu m.json`. Only two dashes make a flag, so -vtu
        // was read as an argument and the refusal blamed the word after it ("run was given
        // 'm.json', which it does not take"). Refused at the word itself, where it is - or is a
        // slip or two from - a flag the verb reads. A file whose name begins with a dash and is
        // near no flag is left as it was.
        if (refusal is null && options.Positional.Select((p, i) => (p, i)).FirstOrDefault(a => OneDashFlag(a.p, flags) is not null) is { p: not null } dashed)
        {
            refusal = new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/args/" + dashed.i.ToString(CultureInfo.InvariantCulture),
                Constraint = $"'{dashed.p}' is written with one dash, and a flag takes two",
                Suggestion = $"did you mean --{OneDashFlag(dashed.p, flags)}? the flags {key} reads are {Listed(flags.Read)}",
            };
        }

        // An argument of nothing, or only spaces, is no model, file or name: `run ""` reached
        // Path.GetFullPath("") and exited 6. Refused at its place among the arguments.
        if (refusal is null && options.Positional.Select((p, i) => (p, i)).FirstOrDefault(a => string.IsNullOrWhiteSpace(a.p)) is { p: not null } blank)
        {
            refusal = new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/args/" + blank.i.ToString(CultureInfo.InvariantCulture),
                Constraint = blank.p.Length == 0
                    ? $"argument {blank.i} to {key} is empty"
                    : $"argument {blank.i} to {key} is only spaces",
                Suggestion = "give the file or the name the argument stands for",
            };
        }

        if (refusal is null && options.Positional.Count > flags.Positionals)
        {
            // Where a word read as an argument followed a bare flag whose value may be left off,
            // the refusal says it may have been meant as the value: `run --progress 5s m.json`
            // blamed m.json alone, where the word to fix is 5s. Only where that can be right - the
            // word is itself one of the surplus, or could be a mistyped number - so `run
            // --progress m.json extra` says nothing about m.json, which was the model. Nothing is
            // reassigned; the line is refused either way.
            var surplus = flags.Positionals;
            var note = BareFollowerNote(options, f => f.Positional >= surplus || LooksNumeric(f.Word));

            refusal = new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = $"/args/{flags.Positionals}",
                Constraint = $"{key} was given {string.Join(", ", options.Positional.Skip(flags.Positionals).Select(p => $"'{p}'"))}, which it does not take"
                    + (note is null ? string.Empty : $"; {note}"),
                Suggestion = PositionalSuggestion(key, flags),
            };
        }

        // Too few arguments: under --json, refused here, because each verb's own answer is its
        // usage on stderr and an agent was left an empty stdout to parse. Without --json the
        // verb still prints that usage, which says what the arguments are - the better answer
        // for a person, and the one `einzel <verb>` has always given.
        if (refusal is null && options.Has("json") && options.Positional.Count < flags.Required)
        {
            var words = key.Count(c => c == ' ');
            var need = flags.Required - words;
            var given = Math.Max(0, options.Positional.Count - words);

            refusal = new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/args",
                Constraint = $"{key} needs {need} argument{(need == 1 ? string.Empty : "s")} and was given {given}",
                Suggestion = $"'einzel {key} --help' says what {(need == 1 ? "it is" : "they are")}",
            };
        }

        return refusal;
    }

    /// <summary>
    /// A verb's usage, on stderr, for a command line it cannot run - and under <c>--json</c> the
    /// refusal as JSON on stdout too, so an agent is not left an empty stream to parse.
    /// </summary>
    /// <param name="options">The parsed command line.</param>
    /// <param name="usage">The usage text, written as it is.</param>
    /// <param name="constraint">What the command line lacks, for the JSON refusal.</param>
    /// <param name="path">Where the refusal is located.</param>
    /// <returns>The validation-failure exit code.</returns>
    /// <remarks>
    /// For what <see cref="CommandLineProblem(string[], CommandLine)"/> cannot see from the registry:
    /// a verb with no table (<c>render</c> alone, an unknown command) and a requirement between
    /// flags (<c>probe</c> needs one of <c>--at-mm</c> and <c>--line-mm</c>).
    /// </remarks>
    private static int UsageRefusal(CommandLine options, string usage, string constraint, string path = "/args")
    {
        Console.Error.Write(usage);
        WriteRefusal(
            options.Has("json"),
            [
                new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = path,
                    Constraint = constraint,
                    Suggestion = "the usage is on stderr; 'einzel --help' lists the verbs",
                },
            ]);

        return (int)ExitCode.ValidationFailure;
    }

    /// <summary>
    /// <c>einzel --help</c> and <c>einzel --version</c>, which read nothing after them but
    /// <c>--json</c> - and a verb, after help, whose help it then is.
    /// </summary>
    /// <remarks>
    /// Both answered whatever followed and dropped it: <c>einzel --version --zzz</c> printed the
    /// version, and <c>einzel help run</c> printed the top-level help where the verb's was asked
    /// for. A word they do not read is refused as any verb refuses one.
    /// </remarks>
    private static int TopLevel(string[] args, CommandLine options)
    {
        // The switches the request is made of, held as a verb's help holds them: `--version
        // --json --json` and `help run --json=false` were answered, the second as JSON. A
        // leading help word counts toward help asked for twice.
        if (HelpRequestProblem(options, leading: args[0] is "--version" ? 0 : 1) is { } request)
        {
            Refuse(options, request);
            return (int)ExitCode.ValidationFailure;
        }

        var rest = args.Skip(1).Where(a => a is not "--json" && a != "--json=true").ToArray();

        // Where the first word it does not read stands on the line as typed: rest has --json
        // taken out, so its own index is not the line's.
        var at = rest.Length > 0 ? "/args/" + Array.IndexOf(args, rest[0], 1).ToString(CultureInfo.InvariantCulture) : "/args/1";

        if (args[0] is not "--version" && rest.Length > 0 && !rest[0].StartsWith('-'))
        {
            if (VerbHelp.For(rest, Usage) is { } help)
            {
                // Held to what `<command> --help` is held to: a sub-verb the command does not have
                // is refused, where it answered with every sub-verb. The words after the command
                // are not read, as they are not after --help.
                if (UnknownSubVerbError(rest, at) is { } unknown)
                {
                    Refuse(options, unknown);
                    return (int)ExitCode.ValidationFailure;
                }

                Console.Out.Write(options.Has("json") ? CommandJson.Write(help) : help.Text());
                return (int)ExitCode.Success;
            }

            return Unknown(rest[0], options, at);
        }

        if (rest.Length > 0)
        {
            var word = rest[0];

            // A flag with no name - `--`, `--=x`, or only spaces - has no flag path: located at
            // its place on the line, where FlagPath.Of("") was an internal error, exit 6.
            var name = word.StartsWith("--", StringComparison.Ordinal) ? word[2..].Split('=')[0] : null;
            var known = args[0] is "--version" ? "--version" : "--help";

            Refuse(
                options,
                new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = string.IsNullOrWhiteSpace(name) ? at : FlagPath.Of(name),
                    Constraint = $"'{args[0]}' reads no '{word}'; it takes nothing after it but --json"
                        + (known == "--help" ? " or a command" : string.Empty),
                    Suggestion = known == "--help"
                        ? "'einzel <command> --help' lists the flags a command reads"
                        : $"drop '{word}'",
                });

            return (int)ExitCode.ValidationFailure;
        }

        // CLI-1: under --json, a document - the version, or every command's help from the
        // registry - where both wrote their text whatever was asked.
        var json = options.Has("json");

        if (args[0] is "--version")
        {
            Console.Out.Write(json ? CommandJson.Write(new VersionOutcome(EngineBuild.Version)) : EngineBuild.Version + Environment.NewLine);
        }
        else
        {
            Console.Out.Write(json ? CommandJson.Write(VerbHelp.All(Usage)) : Usage);
        }

        return (int)ExitCode.Success;
    }

    /// <summary>What <c>einzel --version --json</c> writes.</summary>
    /// <param name="Version">The engine version, as <c>einzel --version</c> prints it.</param>
    private sealed record VersionOutcome(string Version);

    private static int Unknown(string verb, CommandLine options, string path = "/args/0")
    {
        var nearest = VerbFlags.NearestOf(verb.TrimStart('-'), VerbFlags.ByVerb.Keys.Select(k => k.Split(' ')[0]).Distinct(StringComparer.Ordinal));
        var meant = nearest is null ? string.Empty : $" (did you mean '{nearest}'?)";

        return UsageRefusal(
            options, $"unknown command '{verb}'{meant}\n" + Usage, $"'{verb}' is not a command einzel has{meant}", path);
    }

    /// <summary>The exit code for a refusal, by the class of its error (CLI-3).</summary>
    internal static ExitCode ExitFor(EinzelError error) => error.Code switch
    {
        ErrorCodes.RegimeInvalid => ExitCode.RegimeViolation,
        ErrorCodes.ConvergenceFailed => ExitCode.ConvergenceFailure,

        // Both had their own exit code documented and none returned it: an extension written for
        // another engine (UPD-5 asks the mismatch to exit distinctly) and an extension past its
        // time limit exited 1, as though the document were malformed.
        ErrorCodes.EnginePinMismatch => ExitCode.EnginePinMismatch,
        ErrorCodes.CostGateRefused => ExitCode.CostGateRefused,
        ErrorCodes.InternalError => ExitCode.InternalError,
        _ => ExitCode.ValidationFailure,
    };

    /// <summary>What <c>einzel estimate --json</c> writes when it refuses: the AGT-3 errors.</summary>
    /// <param name="Errors">Every error, the first being the one that decided the exit code.</param>
    private sealed record EstimateRefusal(IReadOnlyList<EinzelError> Errors);

    /// <summary>
    /// Writes a command result as JSON, for CLI-2.
    /// </summary>
    /// <remarks>
    /// Results on stdout so a caller may pipe it straight to a parser without
    /// filtering. Diagnostics go to stderr everywhere else in this file for the
    /// same reason.
    /// </remarks>
    private static int Emit<T>(T outcome, ExitCode code = ExitCode.Success)
    {
        Console.Out.Write(CommandJson.Write(outcome));
        return (int)code;
    }

    private static int Schema(CommandLine options)
    {
        // The schema is JSON whether or not --json was asked for; the flag is
        // accepted and ignored rather than refused, because an agent that passes
        // it to every verb should not have to special-case this one.
        if (options.Has("study"))
        {
            Console.Out.Write(CatalogCommand.StudySchema());
            return (int)ExitCode.Success;
        }

        // The unit symbols a document may use, from the registry that reads them. An unknown
        // unit's error has always said "see the unit list from 'einzel schema --units'", and
        // there was no such list: the flag was read by nothing.
        if (options.Has("units"))
        {
            var units = Einzel.Core.Units.UnitRegistry.All
                .OrderBy(u => u.Dimension.ToString(), StringComparer.Ordinal)
                .ThenBy(u => u.SiFactor)
                .ThenBy(u => u.Symbol, StringComparer.Ordinal)
                .Select(u => new UnitJson { Symbol = u.Symbol, Dimension = u.Dimension.ToString(), SiFactor = u.SiFactor })
                .ToList();

            if (options.Has("json"))
            {
                return Emit(new UnitsOutcome { Units = units });
            }

            Console.Out.WriteLine($"{"symbol",-12} {"dimension (SI base units)",-28} one of it in SI");

            foreach (var unit in units)
            {
                Console.Out.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"{unit.Symbol,-12} {unit.Dimension,-28} {unit.SiFactor}"));
            }

            Console.Out.WriteLine("symbols are case-sensitive; the micro sign may be written µ or μ");
            return (int)ExitCode.Success;
        }

        if (options.Value("field") is { } field)
        {
            if (ModelText.Help(field) is not { } help)
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = "/args/--field",
                    Constraint = $"the model format has nothing at '{field}'",
                    Suggestion = "name a place as an error does, with a number for a place in a list: source/cloud or fields/0/solve. 'einzel schema --field /' lists where to begin",
                });
            }

            if (options.Has("json"))
            {
                return Emit(help);
            }

            Console.Out.WriteLine($"{help.Path}  {help.Type}");
            Console.Out.WriteLine(help.Description);

            foreach (var held in help.Fields)
            {
                Console.Out.WriteLine($"  {held.Name,-24} {held.Type,-24} {held.Description}");
            }

            return (int)ExitCode.Success;
        }

        Console.Out.Write(CatalogCommand.Schema());
        return (int)ExitCode.Success;
    }

    private static void WriteError(EinzelError error, int? line = null)
    {
        Console.Error.WriteLine($"  {error.Code}");
        Console.Error.WriteLine($"    at         {error.Path}{(line is { } on ? string.Create(CultureInfo.InvariantCulture, $", line {on}") : string.Empty)}");
        Console.Error.WriteLine($"    constraint {error.Constraint}");

        if (error.Observed is not null)
        {
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"    observed   {error.Observed.Value:G6} {error.Observed.Unit}"));
        }

        if (!string.IsNullOrEmpty(error.Suggestion))
        {
            Console.Error.WriteLine($"    try        {error.Suggestion}");
        }

        Console.Error.WriteLine();
    }

    /// <summary>
    /// Walks up from a model file looking for a project root, so that
    /// <c>einzel run models/x.json</c> works from anywhere inside a project.
    /// </summary>
    /// <summary>
    /// The project a file belongs to: the nearest ancestor holding a
    /// <c>models</c> directory, or failing that the file's own directory.
    /// </summary>
    /// <remarks>
    /// The fallback used to be the working directory, which put results wherever
    /// the caller happened to be standing rather than anywhere near the thing they
    /// ran. A study kept in a scratch folder and run from a source tree wrote
    /// <c>results/</c> into the source tree and said only "wrote results\x.json",
    /// which is both surprising and hard to trace back. A file's own directory is
    /// the closest thing to a project when it is not in one - PRJ-1's unit of work
    /// is a directory, and this picks the directory that at least contains the
    /// input.
    /// </remarks>
    private static string InferProjectRoot(string modelPath)
    {
        var directory = new FileInfo(modelPath).Directory;

        for (var at = directory; at is not null; at = at.Parent)
        {
            if (Directory.Exists(Path.Combine(at.FullName, "models")))
            {
                return at.FullName;
            }
        }

        return directory?.FullName ?? Directory.GetCurrentDirectory();
    }

    internal const string Usage =
        """
        einzel - open-source, agent-native ion optics

        usage: einzel <command> [arguments]

        starting out:
          doctor [dir] [--check-card]   check the installation, and a project if given
                                        (--check-card also tries the graphics card; about a second)
          schema [--study | --units | --field <path>]
                                        the model format, or the study format, as JSON Schema; the unit
                                        symbols; or what one place in a model may hold
          templates [name]              list device templates, or print one
          examples [name]               list example models, or print one

        working:
          init [dir] [--vcs git]        create a project directory
          new <model.json>              create a model from a template or an example
                --from-template <name> | --from-example <name> | --from-model <model.json>
          validate <model.json>         check units, bounds, and regime validity
          outline <model.json>          its parameters, ions, gas and flight, with units
                --set <name>=<value>    change one, in its own declared unit
          electrode list <model.json>   the electrodes, where each is and which way it can move
          electrode move <model.json> --name <name> --by-mm x,y[,z]
          electrode resize <model.json> --name <name> --face <face> --grow-mm <d>
          electrode turn <model.json> --name <name> --about x|y|z --degrees <d>
          electrode set <model.json> --name <name> [--volts <v>] [--rf-volts <v> [--drive <generator> | --rf-mhz <f>]]
          electrode copy <model.json> --name <name> --by-mm x,y[,z] [--as <name>]
          electrode add <model.json> --shape <shape> --at-mm x,y[,z] --volts <v> [--name <name>]
                --size-mm x,y[,z] | --radius-mm <r> [--length-mm <l> --axis x|y|z]
                for a ring: --at-mm x --size-mm x --inner-mm <r> --outer-mm <r>
          electrode cut <model.json> --name <name> --radius-mm <r> | --size-mm <a>,<b> [--through x|y|z] [--at-mm x,y,z]
          electrode fill <model.json> --name <name> [--hole <n>]
          electrode repeat <model.json> --name <name> --count <n> --by-mm x,y[,z] [--step-volts <v>] [--alternate]
          electrode rename <model.json> --name <name> --as <name>
          electrode remove <model.json> --name <name>
          ion add <model.json> --mz <Da> [--charge <n>] [--name <name>]
          ion rename <model.json> --ion <ion> --name <name>
          ion remove <model.json> --ion <ion>
          plane add <model.json> [--at-mm x,y,z] [--facing x,y,z] [--name <name>]
                record each ion that crosses a plane, and let it fly on
          plane rename <model.json> --plane <plane> --name <name>
          plane move <model.json> --plane <plane> --by-mm x,y[,z]
          plane turn <model.json> --plane <plane> --facing x,y,z
          plane remove <model.json> --plane <plane>
          source list <model.json>      what recorded ions the model could start from
          source from <model.json> --file <recording.csv> [--plane <plane>] [--way through|back] [--in-place]
                start its ions as another model's run recorded them
          source reset <model.json>     describe them again, as a cloud like the one recorded
          source move <model.json> --by-mm x,y[,z] [--ion <ion>]
          source turn <model.json> --facing x,y,z [--ion <ion>]
          detector move <model.json> --by-mm x,y[,z] [--plane <plane>]
          detector turn <model.json> --facing x,y,z [--plane <plane>]
          parameter add <model.json> --name <name> --unit <unit> --value <v> | --formula <formula>
          parameter tie <model.json> --name <name> --formula <formula>
          parameter free <model.json> --name <name> [--value <v>]
          parameter remove <model.json> --name <name>
          gas flow <model.json> --file <flow.vti> [--array <name>] [--copy]
          gas pressure <model.json> --file <pressure.vti> --unit <unit> [--array <name>] [--copy]
          phase list <model.json>       the phases the instrument is operated through
          phase add <model.json> --duration-us <t> [--name <name>] [--after <phase> | --before <phase>]
          phase set <model.json> --phase <phase> [--duration-us <t>] [--rename <name>]
                [--hold <parameter>=<value>] [--ramp <parameter>=<value>] [--mode model|trajectory|diffusion]
          phase remove <model.json> --phase <phase>
          estimate <model.json>         what a run will cost, without running it
          solve <model.json>            solve the fields only, and report how they went
          probe <model.json>            the potential and field at a point, or along a line
                --at-mm x,y,z | --line-mm x,y,z --to-mm x,y,z [--samples N] [--at-us t]
          run <model.json> [--vtu]      run a model; --vtu also writes a ParaView trajectory
          preview <model.json>          a fast, deliberately inexact look
          test [dir]                    run the project's tests
          expect <model.json> --figure <name> [--value <v>] [--tolerance <fraction>]
          expect <model.json> --figure <name> --remove
          verify [dir]                  are the stored results still the answer?
          project [dir]                 what the project holds, and the state of each model
          report [dir] [--out <f>]      an account of what has been run, as one HTML page
          sweep <study.json>            tolerance Monte Carlo, and which parameter binds first
          sweep <model.json>            the same, described here and written down as a study
                --tolerance <name>=<most it is off by>... --figure <name> [--draws N] [--normal]
                [--start-from-solved]
          scan <study.json>             one parameter across a range, one row per point
          scan <model.json>             the same, described here and written down as a study
                --parameter <name> --from <x> --to <y> --figure <name> [--points N] [--log]
          boundary <study.json>         bisect onto a stability boundary (Class B, ACC-6)
          boundary <model.json>         where a figure crosses a value, described here
                --parameter <name> --from <x> --to <y> --figure <name> --threshold <value>
          optimize <study.json>         search the declared parameters for a better design
          optimize <model.json>         the best value of a parameter or several, described here
                --parameter <name> --from <x> --to <y> --figure <name> [--also <name>=<x>:<y>]...
                [--sense minimize|maximize | --target <value>] [--look N] [--tries N]
          export <model.json>           write the solved field as VTK ImageData
                --composite             the summed field and E at one instant, on a grid
          compare <model.json>          run both transport modes and report the disagreement
          render section <model.json>   draw a plane through the instrument as SVG or PDF
          render animation <spec.json>  frames on a declared playback mapping (RND-7)
          render still <model.json>     the 3D viewport's picture of the instrument, as a PNG
          render film <model.json>      the same picture with its ions moving, as a GIF
          render surface <model.json>   the potential on a plane drawn as height, as a PNG
          render plot <result or scan>  a stored result as a graph: arrival times, landing, a study
                --of arrivals|landing|scan|spread [--bins N] [--csv <f>] [--format svg|pdf]
          ext list | test | register    the extension authoring loop
          ext test <name>               try one: --from-model <model.json> hands it what a study would
          ext register <name>           make one: --from-model <model.json> starts it from a figure that model has
          agents-md [dir]               regenerate the platform layer of AGENTS.md

        release tooling:
          agents tasks [name]           the acceptance suite: list tasks, or print one's prompt
          agents setup <task> <dir>     prepare a project for an agent to attempt a task
          agents score <task> <dir>     score what the agent left behind
          --version                     print the engine version

        options:
          --json                        machine-readable output
          --dry-run                     say what would be written, and write nothing
          --project <dir>               project root; inferred from the model path otherwise

        Results go to stdout, diagnostics to stderr. Exit codes: 0 success,
        1 validation failure, 2 regime violation, 3 cost-gate refusal,
        4 convergence failure, 5 engine-pin mismatch, 6 internal error.

        """;
}
