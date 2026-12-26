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
public static class Program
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
    /// What to do about an argument a verb does not take, said in that verb's own flags.
    /// </summary>
    /// <remarks>
    /// One sentence for every verb named <c>--out</c> and <c>--no-scale</c>, which most verbs do
    /// not have: <c>einzel run m.json --vtu out.vtu</c> was told to use <c>--out</c>, which
    /// <c>run</c> then refused. The stray argument is nearly always a value given to a switch
    /// or a file given without its flag, so the suggestion names the verb's own switches and
    /// its own flags that take a value.
    /// </remarks>
    // The flags that name a file, from the one declaration of path flags.
    private static IReadOnlyList<string> FileFlags => VerbFlags.FileNames;

    /// <summary>
    /// What a refusal says about words read as arguments because they followed a bare flag whose
    /// value may be left off and did not parse as a number; null where there were none.
    /// </summary>
    /// <param name="options">The parsed command line.</param>
    /// <param name="mentioned">Which such words the refusal could be right about.</param>
    /// <returns>The sentence, conditional - the word may have been meant as either - or null.</returns>
    internal static string? BareFollowerNote(CommandLine options, Func<(string Flag, string Word, int Positional), bool> mentioned)
    {
        var words = options.BareFollowers
            .Where(mentioned)
            .Select(f =>
                $"if '{f.Word}' was meant as --{f.Flag}'s value, it is not a number and was read as an argument instead: "
                + $"write --{f.Flag}=<{(f.Flag == "progress" ? "seconds" : "value")}> or --{f.Flag} <number>")
            .ToList();

        return words.Count == 0 ? null : string.Join("; ", words);
    }

    // Units a number on this command line is written in, which after a number and a point mark a
    // typo rather than a file extension: '2.ms' is two milliseconds mistyped, not a file called 2
    // of type ms. Compared ignoring case, which here costs nothing: a typo has no case to get
    // right, 'MS' is no unit a command line would mean, and 2.MS is the same slip as 2.ms. That
    // some of these are also real extensions - .ps, .s, .m - is settled by the rules below, not
    // by leaving them out.
    private static readonly HashSet<string> UnitSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "s", "ms", "us", "µs", "ns", "ps", "m", "mm", "um", "µm", "nm", "V", "kV", "mV", "Hz", "kHz", "MHz", "eV", "keV",
    };

    private static readonly System.Buffers.SearchValues<char> Letters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ");

    // A number as the part of a word before its unit: a sign, then digits with at most one point.
    private static readonly System.Text.RegularExpressions.Regex Numeral =
        new(@"^[+-]?(\d+\.?\d*|\.\d+)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Whether a word could be a mistyped number, so a refusal may say it was perhaps meant as a
    /// flag's value - and is not a path.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="exists">
    /// Whether a file or folder of that name is there; by default asked of the disk, relative to
    /// the directory the command is run from, as the word would be read.
    /// </param>
    /// <returns>
    /// False for anything that is there on disk, has a separator in it, or ends in an extension of
    /// two letters or more that is not a unit after a number; otherwise whether it leads like a
    /// number - a digit first, or a sign or a point and then a digit: '5s', '0,5', '-2x', '1.e5x'.
    /// </returns>
    /// <remarks>
    /// A unit after a point makes a typo only where what comes before the point is a number:
    /// '2.ms', '5.MM', '1.kV' - but 'trap.ps' is a PostScript file and 'fit.m' a script. And a
    /// word that names something on disk is that thing, whatever it looks like: '1.ps' beside a
    /// file called 1.ps is the file. A note about a model name that happens to start with a digit
    /// would send somebody to fix a word that was right.
    /// </remarks>
    internal static bool LooksNumeric(string word, Func<string, bool>? exists = null)
    {
        if (word.IndexOfAny(['/', '\\']) >= 0)
        {
            return false;
        }

        exists ??= OnDisk;

        if (exists(word))
        {
            return false;
        }

        // A number, a point and a unit - '2.ms', '5.MM', '1.kV' - is a number with a typo in it:
        // checked before the extension rule, which would take any two letters for a file.
        var extension = Path.GetExtension(word);

        if (UnitSuffixes.Contains(extension.TrimStart('.')) && Numeral.IsMatch(word[..^extension.Length]))
        {
            return true;
        }

        // An extension of two letters or more, all letters - .json, .txt, .msh, .py, .ps after a
        // name - makes it a file name. Not one letter, nor one with a digit in it: '2.s' and
        // '1.e5x' are a unit typo and an exponent. A named list of extensions missed the files
        // people actually have.
        if (extension.Length > 2 && extension.AsSpan(1).IndexOfAnyExcept(Letters) < 0)
        {
            return false;
        }

        return LeadsLikeANumber(word);
    }

    // Relative to the working directory on purpose: that is where the command itself resolves a
    // relative path, so the hint says what the command will do with the word. Reviewed and kept.
    private static bool OnDisk(string word)
    {
        try
        {
            return File.Exists(word) || Directory.Exists(word);
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A digit first, or a sign or a point and then a digit.
    private static bool LeadsLikeANumber(string word)
    {
        var body = word.Length > 0 && word[0] is '+' or '-' ? word[1..] : word;
        body = body.Length > 0 && body[0] == '.' ? body[1..] : body;
        return body.Length > 0 && char.IsAsciiDigit(body[0]);
    }

    private static bool SamePath(string word, string? missing)
    {
        if (missing is null)
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(word),
                Path.GetFullPath(missing),
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>The refusal of a flag a verb does not read, naming the nearest one it does.</summary>
    private static EinzelError UnknownFlag(string key, VerbFlags flags, string flag)
    {
        var reads = $"the flags {key} reads are {Listed(flags.Read)}; 'einzel {key} --help' says what each takes";
        var nearest = flags.Nearest(flag);

        return new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = FlagPath.Of(flag),
            Constraint = flag == "dry-run"
                ? $"unknown flag --dry-run for {key}: {key} has no --dry-run, and a dry run of it is not built"
                : $"unknown flag --{flag} for {key}",
            Suggestion = flag == "dry-run"
                ? $"to see what {key} would do without writing anything, 'einzel preview <model.json>' evaluates the model and 'einzel estimate <model.json>' states what it would cost; {reads}"
                : nearest is null ? reads : $"did you mean --{nearest}? {reads}",
        };
    }

    /// <summary>
    /// The flag a word written with one dash stands for - <c>-vtu</c>, <c>-dryrun</c>,
    /// <c>-out=x.svg</c> - or null where it is not one: no dash, a number, a name with a dot or a
    /// slash in it, or a word near no flag the verb reads.
    /// </summary>
    private static string? OneDashFlag(string word, VerbFlags flags)
    {
        if (word.Length < 2 || word[0] != '-' || !char.IsAsciiLetter(word[1]))
        {
            return null;
        }

        var cut = word.IndexOf('=', StringComparison.Ordinal);
        var name = cut < 0 ? word[1..] : word[1..cut];

        return name.All(c => char.IsAsciiLetter(c) || c == '-') ? flags.Nearest(name) : null;
    }

    // Flag names as a refusal lists them: sorted, each with its dashes.
    private static string Listed(IEnumerable<string> names) =>
        string.Join(", ", names.Order(StringComparer.Ordinal).Select(n => "--" + n));

    internal static string PositionalSuggestion(string key, VerbFlags flags)
    {

        var switches = flags.Switches.Concat(VerbFlags.Global).ToList();
        var valued = flags.Values.Concat(flags.Optional).ToList();
        var file = FileFlags.FirstOrDefault(flags.Values.Contains);

        var text = $"{key}'s switches take no value ({Listed(switches)}), so an argument after one is a stray";

        if (valued.Count > 0)
        {
            text += $"; its flags that take a value are {Listed(valued)}";
        }

        if (file is not null)
        {
            text += $", and a file to write is --{file} <file>";
        }

        return text;
    }

    /// <summary>
    /// Refuses a command line for what one of its flags says, naming the flag.
    /// </summary>
    /// <param name="options">The parsed command line.</param>
    /// <param name="flag">The flag at fault, without its dashes.</param>
    /// <param name="constraint">What the flag takes, and what it was given, in the user's own text.</param>
    /// <param name="suggestion">What to type instead, where there is something to say.</param>
    /// <returns>Always false, so a reader can return it.</returns>
    /// <remarks>
    /// The one way a flag's value is refused, so every such refusal exits 1, is located at
    /// <c>/args/--flag</c>, and under <c>--json</c> is on stdout as JSON as well (AGT-3) - a
    /// reader that wrote its own sentence to stderr left an agent an empty stream to parse.
    /// </remarks>
    private static bool Refuse(CommandLine options, string flag, string constraint, string? suggestion = null) =>
        Refuse(
            options,
            new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = FlagPath.Of(flag),
                Constraint = constraint,
                Suggestion = suggestion,
            });

    internal static bool Refuse(CommandLine options, EinzelError refusal)
    {
        // CLI-2's split, and AGT-3's: the reason on stderr, and under --json the same error as
        // JSON on stdout, so an agent gets a machine-readable refusal and not an empty stream.
        Console.Error.WriteLine(refusal.ToString());
        WriteRefusal(options.Has("json"), [refusal]);

        return false;
    }

    /// <summary>
    /// Writes a refusal as JSON on stdout under <c>--json</c>, unless this call has already
    /// written to stdout: the one place a refusal document is written, so there is one rule for
    /// when.
    /// </summary>
    /// <remarks>
    /// Main had its own copy that asked the call's tally, and the flag readers' copy did not ask
    /// it, so a reader refusing after the verb had written its result added a second document
    /// to stdout - which no JSON reader can parse.
    /// </remarks>
    private static void WriteRefusal(bool json, IReadOnlyList<EinzelError> errors)
    {
        if (json && !StdoutTally.WrittenByThisCall)
        {
            Console.Out.Write(CommandJson.Write(new CommandLineRefusal { Errors = [.. errors] }));
        }
    }

    // A study records no instants, so a bare --snapshots on one is told to leave the flag out, as
    // every other refusal of it on a study is - giving it a value would only be refused next.
    private static bool StudyDecidesTheSuggestion(string key, string flag) => key == "estimate" && flag == "snapshots";

    // Whether the command line's first argument can name a file at all.
    private static bool NamesAFile(CommandLine options) =>
        options.Positional.Count > 0 && !string.IsNullOrWhiteSpace(options.Positional[0]);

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

    /// <summary>Refuses an estimate with one error, as JSON under --json and prose otherwise.</summary>
    private static int RefuseEstimate(bool json, EinzelError error)
    {
        if (json)
        {
            Console.Out.Write(CommandJson.Write(new EstimateRefusal([error])));
        }
        else
        {
            Console.Error.WriteLine(error.ToString());
        }

        return (int)ExitFor(error);
    }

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

        Console.Out.Write(CatalogCommand.Schema());
        return (int)ExitCode.Success;
    }

    private static int Sweep(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel sweep <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        var studyPath = Path.GetFullPath(options.Positional[0]);
        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(studyPath);
        var outcome = StudyCommand.Sweep(studyPath, new ProjectLayout(root), options.Has("dry-run"));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"would sweep {outcome.Draws} draws of {outcome.FigureOfMerit.Name} over {outcome.ModelPath}"));

            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.FigureOfMerit.Name}  nominal {outcome.Nominal:G8} {outcome.FigureOfMerit.Unit}, "
            + $"{outcome.Succeeded} of {outcome.Draws} draws arrived"));

        if (outcome.Distribution is { } distribution)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"          {distribution.Value:G6} +/- "
                + $"{(distribution.Uncertainty.Upper - distribution.Uncertainty.Lower) / 2.0:G3} "
                + $"{distribution.Unit} ({distribution.Uncertainty.ConfidenceLevel:P0} CI)"));

            // GRD-2: warnings travel to every surface, including this one.
            foreach (var warning in distribution.Warnings)
            {
                var stream = warning.Suppressible ? Console.Out : Console.Error;
                stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
            }
        }

        // What the draws themselves earned, which is a different set: the
        // distribution's warnings are about the distribution, and these are about
        // the flights it was computed from.
        Warn(outcome.Warnings);

        if (outcome.Sensitivity.Count > 0)
        {
            // Section 13 calls this the actual deliverable: not whether the
            // tolerance suffices, but which parameter binds first.
            Console.Out.WriteLine();
            Console.Out.WriteLine(
                $"which parameter binds first (figure in {outcome.FigureOfMerit.Unit}, "
                + "swing is the larger departure from nominal):");

            foreach (var channel in outcome.Sensitivity)
            {
                // The two ends as well as the swing, because a swing alone does not
                // say which direction hurts, and a channel whose low end is missing
                // is one where the ion stopped arriving - which is the finding, not
                // a gap in the table.
                var band = channel is { Low: { } low, High: { } high }
                    ? string.Create(invariant, $"{low:G8} .. {high:G8}")
                    : "one end did not arrive";

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  {channel.Parameter,-24} swing {channel.Swing:G4}   [{band}]"));
            }
        }

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return (int)ExitCode.Success;
    }

    private static int Scan(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel scan <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("       einzel scan <model.json> --parameter <name> --from <x> --to <y> --figure <name>");
            Console.Error.WriteLine("              [--points N] [--log] [--ions N] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("  --from, --to  in the parameter's own declared unit, as 'einzel outline' lists it");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryScanRequest(options, out var request))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var said = System.Diagnostics.Stopwatch.StartNew();

        // Said every half minute and no oftener, on stderr, as a run's progress is.
        void Progress(ScanProgress reached)
        {
            if (said.Elapsed.TotalSeconds >= 30.0)
            {
                said.Restart();
                Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{reached.Done} of {reached.Points} points"));
            }
        }

        ScanOutcome outcome;

        try
        {
            outcome = request is null
                ? StudyCommand.Scan(given, layout, options.Has("dry-run"), Progress)
                : StudyCommand.Scan(given, request, layout, options.Has("dry-run"), Progress);
        }
        catch (EinzelException refused) when (request is not null && refused.Error.Path is ("/scan/parameter" or "/figureOfMerit"))
        {
            // Nobody wrote the study these are places in: what was typed is the flag.
            throw new EinzelException(refused.Error with
            {
                Path = refused.Error.Path == "/figureOfMerit" ? "/args/--figure" : "/args/--parameter",
            });
        }

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"would scan {outcome.Parameter} over {outcome.FigureOfMerit.Name} in "
                + $"{outcome.ModelPath}"));

            if (request is not null)
            {
                Console.Out.WriteLine($"would write {outcome.StudyPath}");
            }

            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.Parameter} / {outcome.Unit}      {outcome.FigureOfMerit.Name} / "
            + $"{outcome.FigureOfMerit.Unit}"));

        foreach (var point in outcome.Points)
        {
            // A point with no figure prints its reason rather than a blank. On a
            // stability scan that reason is the result - the ion was lost, and where.
            var figure = point.FigureOfMerit is { } value
                ? string.Create(invariant, $"{value,18:G8}")
                : $"{"-",18}  {Short(point.Failure)}";

            Console.Out.WriteLine(string.Create(invariant, $"{point.Value,14:G8}  {figure}"));
        }

        Console.Out.WriteLine();

        if (outcome.Nominal is { } nominal)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"nominal {nominal:G8} {outcome.FigureOfMerit.Unit} at the model's own value"));
        }

        if (outcome.Steepest is { } steepest)
        {
            // Not a boundary: where the figure moves fastest on the grid actually
            // computed, and how coarse that grid is there. ACC-6 wants one part in
            // five hundred of the scan, so the fraction is what says whether this
            // scan resolved anything.
            var change = steepest.FigureVanishes
                ? "the figure stops existing"
                : string.Create(invariant, $"the figure moves {steepest.Change:G4}");

            Console.Out.WriteLine(string.Create(
                invariant,
                $"steepest between {steepest.Low:G8} and {steepest.High:G8} {outcome.Unit}: {change}"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"  that interval is 1 part in {1.0 / Math.Max(steepest.WidthFraction, 1e-12):F0} of the "
                + $"scan; ACC-6 asks for 1 in 500"));
        }

        Warn(outcome.Warnings);

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return (int)ExitCode.Success;
    }

    private static string? FlagOf(string? path) => path switch
    {
        "/variables/0/parameter" => "parameter",
        "/figureOfMerit" => "figure",
        "/maximumEvaluations" => "tries",
        "/sense" or "/target" or "/look" => path[1..],
        _ => null,
    };

    /// <summary>
    /// The search a command line describes, or null where it names a study file instead.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="request">The search, or null.</param>
    /// <returns>False where what was given does not describe one, which has been said.</returns>
    private static bool TryOptimizeRequest(CommandLine options, out OptimizeRequest? request)
    {
        request = null;

        if (!TryNumberFlag(options, "from", "a number in the parameter's own unit", out var from)
            || !TryNumberFlag(options, "to", "a number in the parameter's own unit", out var to)
            || !TryNumberFlag(options, "target", "a number in the figure's own unit", out var target)
            || !TryWholeFlag(options, "look", OptimizeRequest.UsualLook, 3, StudyCommand.MostScanPoints, out var look, "a whole number of places")
            || !TryWholeFlag(options, "tries", Math.Max(OptimizeRequest.UsualTries, look + 45), 7, 10 * StudyCommand.MostScanPoints, out var tries, "a whole number of tries")
            || !TryWholeFlag(options, "ions", 0, 1, 10_000_000, out var ions, "a whole number of ions"))
        {
            return false;
        }

        var parameter = options.Value("parameter");
        var figure = options.Value("figure");
        var sense = options.Value("sense");

        if (sense is not null and not ("minimize" or "maximize"))
        {
            return Refuse(options, "sense", $"--sense is minimize or maximize, not '{sense}'.");
        }

        (string Flag, bool Given, string Why)[] needed =
        [
            ("parameter", parameter is not null, "names what to vary"),
            ("from", from is not null, "says where the range starts"),
            ("to", to is not null, "says where it ends"),
            ("figure", figure is not null, "names the figure of merit to make best: one of "
                + string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))),
        ];

        // None of it: the file is a study, which says all this for itself.
        if (!needed.Any(n => n.Given) && !options.Has("sense") && !options.Has("target")
            && !options.Has("look") && !options.Has("tries") && !options.Has("ions"))
        {
            return true;
        }

        foreach (var (flag, given, why) in needed)
        {
            if (!given)
            {
                return Refuse(options, flag, $"a search described on the command line needs --{flag}, which {why}.");
            }
        }

        request = new OptimizeRequest(
            parameter!, from!.Value, to!.Value, figure!, sense, target, look, tries, ions > 0 ? ions : null);

        return true;
    }

    /// <summary>
    /// The scan a command line describes, or null where it names a study file instead.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="request">The scan, or null.</param>
    /// <returns>False where what was given does not describe one, which has been said.</returns>
    private static bool TryScanRequest(CommandLine options, out ScanRequest? request)
    {
        request = null;

        if (!TryNumberFlag(options, "from", "a number in the parameter's own unit", out var from)
            || !TryNumberFlag(options, "to", "a number in the parameter's own unit", out var to)
            || !TryWholeFlag(options, "points", 11, 2, StudyCommand.MostScanPoints, out var points, "a whole number of points")
            || !TryWholeFlag(options, "ions", 0, 1, 10_000_000, out var ions, "a whole number of ions"))
        {
            return false;
        }

        var parameter = options.Value("parameter");
        var figure = options.Value("figure");

        (string Flag, bool Given, string Why)[] needed =
        [
            ("parameter", parameter is not null, "names what to vary"),
            ("from", from is not null, "says where to start"),
            ("to", to is not null, "says where to end"),
            ("figure", figure is not null, "names the figure of merit to read: one of "
                + string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))),
        ];

        // None of it: the file is a study, which says all this for itself.
        if (!needed.Any(n => n.Given) && !options.Has("points") && !options.Has("ions") && !options.Has("log"))
        {
            return true;
        }

        foreach (var (flag, given, why) in needed)
        {
            if (!given)
            {
                return Refuse(options, flag, $"a scan described on the command line needs --{flag}, which {why}.");
            }
        }

        request = new ScanRequest(
            parameter!, from!.Value, to!.Value, figure!, points, options.Has("log"), ions > 0 ? ions : null);

        return true;
    }

    private static int Boundary(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel boundary <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        var studyPath = Path.GetFullPath(options.Positional[0]);
        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(studyPath);
        var outcome = StudyCommand.Boundary(studyPath, new ProjectLayout(root), options.Has("dry-run"));

        if (options.Has("json"))
        {
            return Emit(outcome, outcome.Converged ? ExitCode.Success : ExitCode.ConvergenceFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"would bisect for {outcome.Parameter} where {outcome.FigureOfMerit.Name} crosses "
                + $"{outcome.Threshold:G6} in {outcome.ModelPath}"));

            return (int)ExitCode.Success;
        }

        if (outcome.Boundary is { } boundary)
        {
            // The bracket, not a value with an error bar. A bisection proves
            // containment; the midpoint is a convention laid over it, and printing
            // the midpoint alone would quote the boundary more precisely than it was
            // measured.
            Console.Out.WriteLine(string.Create(
                invariant,
                $"{outcome.Parameter,-14} {boundary.Value:G8} {outcome.Unit}, "
                + $"bracketed [{boundary.Uncertainty.Lower:G8}, {boundary.Uncertainty.Upper:G8}]"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{"where",-14} {outcome.FigureOfMerit.Name} crosses {outcome.Threshold:G6} "
                + $"{outcome.FigureOfMerit.Unit} (inside is {outcome.Inside})"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{"resolved",-14} 1 part in {1.0 / Math.Max(outcome.ResolvedFraction, 1e-12):F0} of "
                + $"the range in {outcome.Evaluations} evaluations; ACC-6 asks for 1 in 500, and a "
                + $"grid would cost 501"));

            // Whether or not the check found anything. A reader who sees the line
            // knows the single-crossing assumption was tested; one who sees nothing
            // cannot tell that from its never having been tested (REG-2).
            Console.Out.WriteLine(outcome.SecondCrossingSi is { } flip
                ? string.Create(
                    invariant,
                    $"{"but",-14} the figure crosses back at {flip:G8} SI, so this is one edge of "
                    + $"several rather than the edge of the region ({outcome.Probes} probe(s))")
                : string.Create(
                    invariant,
                    $"{"confirmed",-14} {outcome.Probes} probe(s) outside the bracket found no second "
                    + $"crossing"));
        }

        Warn(outcome.Warnings);

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return outcome.Converged ? (int)ExitCode.Success : (int)ExitCode.ConvergenceFailure;
    }

    /// <summary>The first line of a failure, for a table cell.</summary>
    private static string Short(string? failure)
    {
        if (string.IsNullOrWhiteSpace(failure))
        {
            return "no figure";
        }

        var line = failure.ReplaceLineEndings(" ").Trim();

        return line.Length <= 72 ? line : line[..69] + "...";
    }

    private static int Optimize(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel optimize <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("       einzel optimize <model.json> --parameter <name> --from <x> --to <y> --figure <name>");
            Console.Error.WriteLine("              [--sense minimize|maximize | --target <value>] [--look N] [--tries N] [--ions N]");
            Console.Error.WriteLine("              [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("  --from, --to  in the parameter's own declared unit, as 'einzel outline' lists it");
            Console.Error.WriteLine("  --target      a value to come near to, in the figure's own unit");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryOptimizeRequest(options, out var request))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var said = System.Diagnostics.Stopwatch.StartNew();

        // Said every half minute and no oftener, on stderr, as a run's progress is.
        void Progress(SearchProgress reached)
        {
            if (said.Elapsed.TotalSeconds >= 30.0)
            {
                said.Restart();
                Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{reached.Done} tried, of {reached.AtMost} at most"));
            }
        }

        OptimizeOutcome outcome;

        try
        {
            outcome = request is null
                ? StudyCommand.Optimize(given, layout, options.Has("dry-run"), Progress)
                : StudyCommand.Optimize(given, request, layout, options.Has("dry-run"), Progress);
        }
        catch (EinzelException refused) when (request is not null && FlagOf(refused.Error.Path) is { } flag)
        {
            // Nobody wrote the study these are places in: what was typed is the flag.
            throw new EinzelException(refused.Error with { Path = "/args/--" + flag });
        }

        if (options.Has("json"))
        {
            return Emit(outcome, outcome.Converged ? ExitCode.Success : ExitCode.ConvergenceFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(
                $"would {(outcome.Target is { } aim ? string.Create(CultureInfo.InvariantCulture, $"come near {aim:G8} {outcome.FigureOfMerit.Unit} of") : outcome.Sense.ToLowerInvariant())} {outcome.FigureOfMerit.Name} "
                + $"by {outcome.Algorithm} over {outcome.ModelPath}");

            if (request is not null)
            {
                Console.Out.WriteLine($"would write {outcome.StudyPath}");
            }

            return (int)ExitCode.Success;
        }

        foreach (var (name, measured) in outcome.Best)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"{name,-24} {measured.Value:G8} +/- "
                + $"{(measured.Uncertainty.Upper - measured.Uncertainty.Lower) / 2.0:G3} {measured.Unit}"));
        }

        var aimed = outcome.Target is { } asked
            ? string.Create(invariant, $"asked for {asked:G6}")
            : outcome.Sense.ToLowerInvariant() + "d";

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.FigureOfMerit.Name,-24} {outcome.Objective.Value:G6} {outcome.Objective.Unit} "
            + $"({aimed})"));

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.Algorithm}: {outcome.Evaluations} evaluations, {outcome.Failures} failed, "
            + $"converged {outcome.Converged}"));

        foreach (var warning in outcome.Objective.Warnings)
        {
            var stream = warning.Suppressible ? Console.Out : Console.Error;
            stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        // What the evaluations earned on the way. An optimizer walks towards
        // whatever scores best, so a corner of the box where the solve stops
        // converging is somewhere it will actively go - and it used to arrive there
        // silently.
        Warn(outcome.Warnings);

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return (int)(outcome.Converged ? ExitCode.Success : ExitCode.ConvergenceFailure);
    }

    /// <summary>A population limit, rendered so a limit below ten ions keeps a figure.</summary>
    /// <remarks>
    /// The same rendering the warning uses, so the summary line and the warning
    /// beneath it do not quote the same quantity as 5 and as 4.7.
    /// </remarks>
    private static string Capacity(double limit) => limit switch
    {
        < 1.0 => limit.ToString("F2", CultureInfo.InvariantCulture),
        < 10.0 => limit.ToString("F1", CultureInfo.InvariantCulture),
        _ => limit.ToString("N0", CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Prints warnings, advisories on stdout and everything else on stderr.
    /// </summary>
    /// <remarks>
    /// CLI-2 puts results on stdout and diagnostics on stderr, and GRD-3 makes only
    /// an advisory suppressible - so the split by severity is the same split by
    /// stream, and a caller redirecting stdout still sees what qualified the number.
    /// </remarks>
    private static void Warn(IReadOnlyList<ValidityWarning> warnings)
    {
        foreach (var warning in warnings)
        {
            var stream = warning.IsSuppressible ? Console.Out : Console.Error;
            stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }
    }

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
                "usage: einzel new <model.json> --from-template <name> | --from-example <name> [--dry-run]");
            return (int)ExitCode.ValidationFailure;
        }

        var (kind, name) = options.Value("from-template") is { } template
            ? ("template", template)
            : options.Value("from-example") is { } example
                ? ("example", example)
                : (null, null);

        if (kind is null || name is null)
        {
            return UsageRefusal(
                options,
                "give one of --from-template <name> or --from-example <name>\n"
                + "run 'einzel templates' or 'einzel examples' to see what there is\n",
                "new needs one of --from-template <name> or --from-example <name>");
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
                invariant, $"{study.Kind,-13} {study.Evaluations} evaluations{bound}"));

            // Beside the count, because the time multiplies by that and the memory by this.
            Console.Out.WriteLine(string.Create(
                invariant,
                $"in flight     {study.InFlight} at once, {EstimateCommand.MemorySize(study.MemoryMiBPerEvaluation)} each"));
        }

        Console.Out.WriteLine(string.Create(
            invariant, $"total         {EstimateCommand.Duration(outcome.Seconds)}, peak {EstimateCommand.MemorySize(outcome.MemoryMiB)}"));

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
        + "                                 [--csv <file>] [--dry-run] [--json]\n"
        + "the potential and electric field of the field a run flies through, at one point or along a\n"
        + "line (both ends included, N >= 2, 21 by default)\n"
        + "  --at-mm / --line-mm / --to-mm  coordinates in millimeters: the unit is in the flag's name\n"
        + "  --at-us  the instant, in microseconds, for a driven or sequenced field (it is the field at\n"
        + "           t = 0 and says so when not given)\n";

    private static bool TryVec3(string? text, out Core.Geometry.Vec3 value)
    {
        value = default;

        if (!TryNumbers(text, 3, out var v))
        {
            return false;
        }

        value = new Core.Geometry.Vec3(v[0], v[1], v[2]);
        return true;
    }

    /// <summary>Reads exactly <paramref name="count"/> comma-separated numbers, in the invariant culture.</summary>
    /// <remarks>One parser for a point, a rectangle and a box, so the three cannot come to read a number differently.</remarks>
    private static bool TryNumbers(string? text, int count, out double[] values)
    {
        values = [];

        if (text is null)
        {
            return false;
        }

        var parts = text.Split(',', StringSplitOptions.TrimEntries);

        if (parts.Length != count)
        {
            return false;
        }

        var parsed = new double[count];

        for (var i = 0; i < count; i++)
        {
            if (!TryNumber(parts[i], out parsed[i]))
            {
                return false;
            }
        }

        values = parsed;
        return true;
    }

    /// <summary>
    /// One number as a command line writes it: the invariant culture, and finite.
    /// </summary>
    /// <remarks>
    /// Through <see cref="CommandNumber.Parses(string, out double)"/>, the one rule for what parses
    /// as a number, then finite; <see cref="TryWhole"/> is the only place this file parses a whole one (<c>FlagValuesAreReadByTheReadersTests</c> holds it to that): a
    /// <c>Parse</c> beside them throws a typo through to the handler for defects in the engine,
    /// exit 6, and a second <c>TryParse</c> is a second rule for what a number looks like.
    /// "NaN" and "Infinity" parse and are no measurement, so they are refused with the typos.
    /// </remarks>
    private static bool TryNumber(string text, out double value) =>
        CommandNumber.Parses(text, out value) && double.IsFinite(value);

    /// <summary>
    /// One whole number as a command line writes it: digits and nothing else, within a range.
    /// </summary>
    /// <remarks>
    /// Digits alone - no sign, no space, no exponent, no separator. No whole-number flag here has
    /// a negative in its domain (each is a count or a size), so a sign is a typo; and "+241" or
    /// " 1600" accepted is a second spelling of a number nobody documented.
    /// </remarks>
    private static bool TryWhole(string text, int minimum, int maximum, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && value >= minimum
        && value <= maximum;

    private static string WholeRange(int minimum, int maximum) =>
        maximum == int.MaxValue
            ? string.Create(CultureInfo.InvariantCulture, $"{minimum} or more")
            : string.Create(CultureInfo.InvariantCulture, $"from {minimum} to {maximum}");

    /// <summary>
    /// Reads an optional numeric flag. False, with the reason on stderr, when it was given and
    /// is not a number, or given with no value; true with a null value when it was not given.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="flag">The flag, without its dashes.</param>
    /// <param name="what">What it takes, as the message says it: "a number", "a time in microseconds".</param>
    /// <param name="value">The number, or null when the flag is absent.</param>
    /// <param name="suggestion">What to type instead, where there is something to say.</param>
    private static bool TryNumberFlag(CommandLine options, string flag, string what, out double? value, string? suggestion = null)
    {
        value = null;

        if (options.Value(flag) is not { } text)
        {
            return true;
        }

        if (TryNumber(text, out var parsed))
        {
            value = parsed;
            return true;
        }

        return Refuse(options, flag, $"--{flag} takes {what}, and '{text}' is not one.", suggestion);
    }

    /// <summary>
    /// Reads an optional whole-number flag: digits alone, within the flag's own range.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="flag">The flag, without its dashes.</param>
    /// <param name="otherwise">The value when the flag is absent.</param>
    /// <param name="minimum">The least it may be: 0 for a count that may be none, 1 for one that may not.</param>
    /// <param name="maximum">The most it may be.</param>
    /// <param name="value">The number, or <paramref name="otherwise"/>.</param>
    /// <param name="what">What it counts, as the message says it: "a whole number of pixels".</param>
    private static bool TryWholeFlag(
        CommandLine options, string flag, int otherwise, int minimum, int maximum, out int value, string what = "a whole number")
    {
        value = otherwise;

        if (options.Value(flag) is not { } text)
        {
            return true;
        }

        if (TryWhole(text, minimum, maximum, out var parsed))
        {
            value = parsed;
            return true;
        }

        return Refuse(
            options,
            flag,
            $"--{flag} takes {what} {WholeRange(minimum, maximum)}, written as digits alone, and '{text}' is not one.");
    }

    /// <summary>
    /// Reads a flag that is one of a few words. False, refused by name with the words it takes,
    /// when it was given anything else; true with a null value when it was not given.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="flag">The flag, without its dashes.</param>
    /// <param name="choices">The words it takes, as documented.</param>
    /// <param name="value">The word as documented, whatever case it was typed in; null when absent.</param>
    /// <param name="exact">True where case matters, as it does for a view or a plane.</param>
    /// <remarks>
    /// A flag that fell back to a default on an unknown word - <c>--format pfd</c> drew an SVG,
    /// <c>--kind objectiv</c> registered an objective, <c>--vcs hg</c> made no repository - said
    /// nothing about having ignored what was typed.
    /// </remarks>
    private static bool TryChoiceFlag(
        CommandLine options, string flag, IEnumerable<string> choices, out string? value, bool exact = false)
    {
        value = null;

        if (options.Value(flag) is not { } text)
        {
            return true;
        }

        var comparison = exact ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        value = choices.FirstOrDefault(c => string.Equals(c, text, comparison));

        return value is not null
            || Refuse(options, flag, $"--{flag} is one of {string.Join(", ", choices)}, and '{text}' is none of them.");
    }

    /// <summary>
    /// <c>--samples N</c> along the longer side, or <c>--samples NxM</c> for the longer side and
    /// then the shorter.
    /// </summary>
    private static bool TrySurfaceSamples(CommandLine options, out int samples, out int? deep)
    {
        samples = SurfaceCommand.DefaultSamples;
        deep = null;

        if (options.Value("samples") is not { } text)
        {
            return true;
        }

        var parts = text.Split('x');

        // How it is written, and no more: how many samples a surface may have is the surface's
        // own rule (SurfaceCommand.Check), stated there once.
        if (parts.Length is 1 or 2
            && TryWhole(parts[0], 0, int.MaxValue, out var longer))
        {
            samples = longer;

            if (parts.Length == 1)
            {
                return true;
            }

            if (TryWhole(parts[1], 0, int.MaxValue, out var shorter))
            {
                deep = shorter;
                return true;
            }
        }

        return Refuse(
            options,
            "samples",
            $"--samples takes a whole number, or NxM for the longer side and then the shorter, written as digits alone, and '{text}' is neither.");
    }

    /// <summary>The pixel size of a raster picture, from <c>--width-px</c> and <c>--height-px</c>.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="what">What is being drawn, for the message: "a still", "a surface picture".</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="usualWidth">What the width is unless given.</param>
    /// <param name="usualHeight">What the height is unless given.</param>
    private static bool TryPictureSize(CommandLine options, string what, out int width, out int height, int usualWidth = 1600, int usualHeight = 1000)
    {
        height = 0;
        var pixels = $"a whole number of pixels ({what} is between 16 and 8192 pixels on each side)";

        return TryWholeFlag(options, "width-px", usualWidth, 16, 8192, out width, pixels)
            && TryWholeFlag(options, "height-px", usualHeight, 16, 8192, out height, pixels);
    }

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

        if (!TryNumberFlag(options, "at-us", "a time in microseconds", out var at))
        {
            return (int)ExitCode.ValidationFailure;
        }

        // The table's destination before the field is built: a directory, or the model itself, is
        // known without solving anything.
        if (options.PathValue(PathOption.Csv) is { } csvFirst)
        {
            ArtifactFiles.CheckAll([("csv", csvFirst)], options.Positional[0]);
        }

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

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        if (outcome.InstantUs is { } t)
        {
            Console.Out.WriteLine(string.Create(invariant, $"field at t = {t:G6} us"));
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

        Console.Out.WriteLine(string.Create(
            invariant,
            $"flight time   {outcome.FlightTime.Value:F4} {outcome.FlightTime.Unit} (preview)"));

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
                Console.Error.WriteLine($"       {failure}");
                continue;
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

        foreach (var (label, items) in new[]
        {
            ("studies", outcome.Studies),
            ("figures", outcome.Figures),
            ("tests", outcome.Tests),
            ("extensions", outcome.ExtensionNames),
        })
        {
            if (items.Count > 0)
            {
                Console.Out.WriteLine($"{items.Count} {label}: {string.Join(", ", items)}");
            }
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine(
            $"{outcome.Models.Count} models, {outcome.NeverRun} never run, "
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

        // The page goes at the project root rather than into results/, and that is not
        // cosmetic: results/ is what `verify` walks and what this reads, so a report
        // written there would become an input to the next one.
        var target = options.PathValue(PathOption.Out)
            ?? Path.Combine(outcome.Root, "report.html");

        var page = ReportPage.Write(outcome, Path.GetFileName(outcome.Root.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));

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
                : run.NotRendered is not null ? "study"
                : run.Result is null ? "NOANSWER"
                : run.Current ? "ok" : "STALE";

            // A study's answer is not a fault, so it does not go to stderr with the ones
            // that need doing something about.
            var stream = mark is "ok" or "study" ? Console.Out : Console.Error;

            stream.WriteLine(
                $"{mark,-9}{run.Manifest,-46}{run.Numbers.Count,3} number(s), "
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
                + (outcome.NotRendered > 0
                    ? $"; {outcome.NotRendered} study answer(s) this page does not draw"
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
            Console.Error.WriteLine("usage: einzel export <model.json> [--mesh | --composite] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("writes the solved potential field as VTK ImageData for ParaView");
            Console.Error.WriteLine("  --mesh  write the conductor surfaces as Wavefront OBJ instead,");
            Console.Error.WriteLine("          one named object per electrode, for any 3D renderer");
            Console.Error.WriteLine("  --composite  sample the field a run flies through (all elements summed) on a");
            Console.Error.WriteLine("          regular grid and write potential and E together, at one instant:");
            Console.Error.WriteLine("          [--box-mm x0,y0,z0,x1,y1,z1] [--step-mm s] [--at-us t]");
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

            outcome = ExportCommand.Composite(modelPath, layout, boxMin, boxMax, step, instant, dryRun);
        }
        else
        {
            outcome = options.Has("mesh")
                ? ExportCommand.Mesh(modelPath, layout, dryRun)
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

    /// <summary>
    /// Draws a model, headlessly: vector sections and animations, and raster stills.
    /// </summary>
    /// <remarks>
    /// <c>still</c> was named here and refused for as long as nothing rasterized, because
    /// "not built yet" and "you spelled it wrong" are different problems. It is built now,
    /// and it draws what the interactive viewport draws.
    /// </remarks>
    private static int Render(string[] args, CommandLine options)
    {
        // The kind wherever the flags are (`render --dry-run surface m.json`), as VerbFlags.For
        // reads it. A first word that is no kind, after flags, is the model of an implicit
        // section, as it always was: `render --out x.svg m.json`.
        var kind = VerbFlags.SubVerb(args) is { } word
            && (word is "section" or "still" or "film" or "animation" or "surface" or "plot" || !args[1].StartsWith('-'))
            ? word
            : null;

        if (kind is "still")
        {
            return Still(options);
        }

        if (kind is "film")
        {
            return FilmOf(options);
        }

        if (kind is "animation")
        {
            return Animation(options);
        }

        if (kind is "surface")
        {
            return Surface(options);
        }

        if (kind is "plot")
        {
            return Plot(options);
        }

        var positional = kind is null ? options.Positional : options.Positional.Skip(1).ToList();

        // `render` alone names no kind: every kind's usage, where it printed the section's alone
        // and a reader could not learn from it that stills, surfaces and animations exist.
        if (kind is null && positional.Count == 0)
        {
            return UsageRefusal(options, VerbHelp.For(["render"], Usage)!.Text(), "render needs a kind and a model");
        }

        if (kind is not (null or "section") || positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel render section <model.json | figures/spec.json> [--out <file>] "
                + "[--at-us <t>] [--progress <seconds>]");
            Console.Error.WriteLine(
                "       [--format svg|pdf] [--equipotentials N] [--width-mm W] [--no-trajectory]");
            Console.Error.WriteLine(
                "       [--caption <text>] [--at-us <t>] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("draws a plane through the instrument as line work");
            Console.Error.WriteLine(
                "  --at-us  the instant to draw a driven field, or a diffusive density, at");
            Console.Error.WriteLine(
                "  --width-mm  the page width in millimeters of paper (160 is a page, 80 a column), not a window onto the model");

            return UsageRefusal(options, string.Empty, kind is null && positional.Count == 0 ? "render needs a kind and a model" : "render section needs a model");
        }

        // TryParse rather than Parse: "5us" is the caller's mistake, and Parse threw it through
        // to the handler for defects in the engine, exit 6.
        if (!TryNumberFlag(options, "at-us", "a time in microseconds", out var sectionAt)
            || !TryNumberFlag(options, "width-mm", "a width in millimeters", out var sectionWidth)
            || !TryWholeFlag(options, "equipotentials", 0, 0, 1000, out var sectionLevels, "a whole number of contour levels")
            || !TryChoiceFlag(options, "format", FormatNames, out var sectionFormat))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(positional[0]);

        // A render spec names its own model (RND-2), so either may be handed in and
        // the spec is the one that travels with the paper.
        var isSpec = ReadsAsSpec(given);

        var (spec, modelPath) = isSpec
            ? RenderCommand.ReadSpec(given)
            : (new RenderSpec { Model = given }, ModelPath: given);

        spec = spec with
        {
            Format = FormatOf(sectionFormat, spec.Format),
            WidthMm = sectionWidth ?? spec.WidthMm,
            Equipotentials = options.Has("equipotentials") ? sectionLevels : spec.Equipotentials,
            Trajectory = !options.Has("no-trajectory") && spec.Trajectory,
            Caption = options.Value("caption") ?? spec.Caption,

            // The unit is in the flag's name, which is how --width-mm already does it.
            // A bare --at would be ambiguous between microseconds and seconds by a
            // factor of a million, and this is the same rule that makes {"energy": 4000}
            // a validation error in a model document.
            AtSeconds = sectionAt is { } at ? at * 1e-6 : spec.AtSeconds,
            InstantFromFlag = sectionAt is not null,
        };

        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        if (!TryProgress(options, out var sectionProgress))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = RenderCommand.Section(
            modelPath, new ProjectLayout(root), spec, options.PathValue(PathOption.Out), options.Has("dry-run"),
            sectionProgress, isSpec ? given : null);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {artifact}" : $"would write {artifact}");
        }

        Console.Out.WriteLine(
            $"{outcome.PageMm[0]:F0} by {outcome.PageMm[1]:F0} mm, "
            + $"{outcome.Paths.Values.Sum()} paths, {outcome.TextRuns} labels");

        Console.Out.WriteLine(
            $"decimated to {outcome.DecimationToleranceMm:G3} mm; trajectory "
            + $"{outcome.TrajectoryPointsSampled} points to {outcome.TrajectoryPoints}");

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Draws a stored result as a graph: arrival times, a landing pattern, a scan.</summary>
    private static int Plot(CommandLine options)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel render plot <results/x.result.json | results/x.scan.json | model.json>");
            Console.Error.WriteLine(
                "       [--of " + string.Join("|", PlotCommand.Kinds) + "] [--bins N] [--out <file>] [--csv <file>]");
            Console.Error.WriteLine(
                "       [--format svg|pdf] [--width-mm W] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("draws what a run or a scan stored; a model stands for its last run");

            return (int)ExitCode.ValidationFailure;
        }

        if (!TryChoiceFlag(options, "of", PlotCommand.Kinds, out var of)
            || !TryWholeFlag(options, "bins", 0, PlotCommand.FewestBins, PlotCommand.MostBins, out var bins, "a whole number of bins")
            || !TryNumberFlag(options, "width-mm", "a width in millimeters", out var width)
            || !TryChoiceFlag(options, "format", FormatNames, out var format))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(positional[0]);

        // A stored document is in a project's results folder, so the project is the folder that
        // is in, whether or not there are models beside it.
        var holder = Path.GetDirectoryName(given);
        var layout = new ProjectLayout(
            options.PathValue(PathOption.Project)
            ?? (string.Equals(Path.GetFileName(holder), "results", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(holder)
                : null)
            ?? InferProjectRoot(given));

        var outcome = PlotCommand.Write(
            PlotCommand.Read(PlotCommand.Stored(given, layout), of, bins > 0 ? bins : null),
            layout,
            options.PathValue(PathOption.Out),
            format is null ? null : FormatOf(format, FigureFormat.Svg),
            options.PathValue(PathOption.Csv),
            width ?? PlotCommand.DefaultWidthMm,
            options.Has("dry-run"));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {artifact}" : $"would write {artifact}");
        }

        Console.Out.WriteLine(outcome.Title);

        foreach (var note in outcome.Notes)
        {
            Console.Out.WriteLine("  " + note);
        }

        if (outcome.Available.Count > 1)
        {
            Console.Out.WriteLine("  can also be drawn with --of " + string.Join(" or ", outcome.Available.Where(a => a != outcome.Of)));
        }

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Draws a model to a PNG, as the interactive viewport would show it.</summary>
    /// <remarks>
    /// <para>
    /// The pixel sizes carry their unit in the flag's name, the way <c>--width-mm</c> and
    /// <c>--at-us</c> do: a bare <c>--width</c> beside a section's millimeters would be one
    /// word meaning two things in one verb.
    /// </para>
    /// <para>
    /// Warnings go to stderr (CLI-2) and into the PNG itself (GRD-2), and a validity
    /// violation also puts a hatched band across the bottom of the picture (RND-11).
    /// </para>
    /// </remarks>
    private static int Still(CommandLine options) =>
        TryNumberFlag(options, "ions-at-us", "a number of microseconds", out var ionsAt)
            ? Picture(options, ionsAt, film: null)
            : (int)ExitCode.ValidationFailure;

    /// <summary>Films the ions moving along their paths: the still's picture, at one instant after another, as a GIF.</summary>
    private static int FilmOf(CommandLine options)
    {
        if (!TryNumberFlag(options, "speed", "a number of times the ordinary speed", out var speed)
            || !TryWholeFlag(options, "fps", 0, 1, 50, out var fps, "a whole number of frames per second"))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return Picture(options, ionsAt: null, new FilmRequest(speed ?? 1.0, fps > 0 ? fps : null));
    }

    /// <summary>What a still and a film have in common: the picture.</summary>
    private static int Picture(CommandLine options, double? ionsAt, FilmRequest? film)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.WriteLine(
                $"usage: einzel render {(film is null ? "still <model.json> [--out <file.png>]" : "film <model.json> [--out <file.gif>] [--speed n] [--fps n]")} "
                + "[--view " + string.Join("|", ViewportPicture.Views.Keys) + "]");
            Console.Error.WriteLine(
                "       [--camera az,el,x,y,z,half-width,half-height]");
            Console.Error.WriteLine(
                $"       [--width-px N] [--height-px N] [--see-through] [--through-metal] {(film is null ? "[--ions-at-us t] " : string.Empty)}[--hide <electrode>]...");
            Console.Error.WriteLine(
                "       [--cut xy|xz|yz [--offset-mm d] [--cut-tilt a,b] [--cut-keeps positive|negative] [--cut-lines positive|negative] [--cut-color potential|field]]");
            Console.Error.WriteLine(
                "       [--no-scale] [--dry-run] [--json]");

            return (int)ExitCode.ValidationFailure;
        }

        var modelPath = positional[0];
        if (!TryChoiceFlag(options, "view", ViewportPicture.Views.Keys, out var named, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var view = named ?? "iso";

        if (!TryPictureSize(
                options, film is null ? "a still" : "a film", out var width, out var height, film is null ? 1600 : 960, film is null ? 1000 : 600)
            || !TryChoiceFlag(options, "cut", ["xy", "xz", "yz"], out var cut, exact: true)
            || !TryNumberFlag(options, "offset-mm", "a number of millimeters", out var cutOffset)
            || !TryChoiceFlag(options, "cut-keeps", ["positive", "negative"], out var keeps, exact: true)
            || !TryChoiceFlag(options, "cut-color", ["potential", "field"], out var colored, exact: true)
            || !TryChoiceFlag(options, "cut-lines", ["positive", "negative"], out var lines, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && cutOffset is not null)
        {
            Refuse(options, "offset-mm", "--offset-mm says where along its normal the cutting plane is, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && colored is not null)
        {
            Refuse(options, "cut-color", "--cut-color says what the cutting plane is colored by, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && keeps is not null)
        {
            Refuse(options, "cut-keeps", "--cut-keeps says which side of the cutting plane keeps its metal, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && lines is not null)
        {
            Refuse(options, "cut-lines", "--cut-lines says which face of the cutting plane the equipotentials are drawn on, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        CutTilt tilt = default;

        if (options.Value("cut-tilt") is { } leaning)
        {
            if (cut is null)
            {
                Refuse(options, "cut-tilt", "--cut-tilt says how far the cutting plane is turned out of xy, xz or yz, and there is no plane: give --cut with it");

                return (int)ExitCode.ValidationFailure;
            }

            var turns = leaning.Split(',').Select(w => CommandNumber.Parses(w.Trim(), out var n) ? n : double.NaN).ToList();

            if (turns.Count != 2 || !turns.TrueForAll(double.IsFinite))
            {
                Refuse(
                    options,
                    "cut-tilt",
                    $"--cut-tilt is two numbers of degrees, about the plane's first axis and then about its second; got '{leaning}'",
                    "for example --cut xz --cut-tilt 0,45, the xz plane turned 45 degrees about z");

                return (int)ExitCode.ValidationFailure;
            }

            tilt = new CutTilt(turns[0], turns[1]);
        }

        StillCamera? camera = null;

        if (options.Value("camera") is { } spelled)
        {
            if (named is not null)
            {
                Refuse(options, "camera", "--camera and --view both say where to look from: give one", "leave --view out; a camera names its own angles");

                return (int)ExitCode.ValidationFailure;
            }

            // Each number by the command line's own reader, as every number it is given is read.
            var words = spelled.Split(',');
            var numbers = words.Select(w => CommandNumber.Parses(w.Trim(), out var n) ? n : double.NaN).ToList();

            if (!StillCamera.TryFrom(numbers, out camera, out var problem, words))
            {
                Refuse(options, "camera", problem!, "for example --camera -32,24,0,0,0,40,25, which the window's Save picture writes for you");

                return (int)ExitCode.ValidationFailure;
            }
        }

        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        var outcome = StillCommand.Execute(
            modelPath,
            new ProjectLayout(root),
            view,
            width,
            height,
            options.Has("see-through"),
            options.PathValue(PathOption.Out),
            options.Has("dry-run"),
            scale: !options.Has("no-scale"),
            hide: [.. options.Values("hide").OfType<string>()],
            cut: cut,
            cutOffsetMm: cutOffset,
            camera: camera,
            cutKeepsPositive: keeps is null ? null : keeps == "positive",
            cutByStrength: colored == "field",
            cutLinesPositive: lines is null ? null : lines == "positive",
            cutTilt: tilt,
            throughMetal: options.Has("through-metal"),
            ionsAtUs: ionsAt,
            film: film);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(outcome.Written ? $"wrote {outcome.Artifact}" : $"would write {outcome.Artifact}");

        Console.Out.WriteLine(
            $"{outcome.Width} by {outcome.Height} px, "
            + (outcome.Camera is null ? $"{outcome.View} view" : "from the camera given")
            + (outcome.SeeThrough ? ", conductors translucent" : string.Empty)
            + (outcome.FlightsThroughMetal ? ", flights behind metal drawn pale" : string.Empty)
            + $"; {outcome.Electrodes} electrodes, {outcome.FieldLevels} equipotential levels, "
            + $"{outcome.Trajectories} trajectories, {outcome.DensityShells} density contours"
            + (outcome.ScaleMm is { } arm
                ? $"; ruler arms {ScaleIndicator.Format(arm)} along {string.Join(", ", outcome.ScaleAxes)}, {outcome.ScaleCorner}"
                : string.Empty)
            + (outcome.Cut is { } plane ? string.Create(CultureInfo.InvariantCulture, $"; cut on {plane} at {outcome.CutOffsetMm:G6} mm{(outcome.CutTilt is { } turned ? ", " + new CutTilt(turned[0], turned[1]).Words(plane) : string.Empty)}") : string.Empty)
            + (outcome.IonsAtUs is { } shown ? string.Create(CultureInfo.InvariantCulture, $"; {outcome.IonsInFlight} ions in flight at {shown:G6} us") : string.Empty)
            + (outcome.Film is { } filmed ? string.Create(CultureInfo.InvariantCulture, $"; {filmed.Frames} frames over {filmed.Seconds:0.#} s, from {filmed.FromUs:G5} to {filmed.ToUs:G5} us") : string.Empty)
            + (outcome.Hidden.Count > 0 ? $"; hidden: {string.Join(", ", outcome.Hidden)}" : string.Empty)
            + (outcome.Tainted ? "; marked with a hatched band for a validity violation" : string.Empty));

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>The usage of <c>einzel render surface</c>.</summary>
    private const string SurfaceUsage =
        """
        usage: einzel render surface <model.json> [--plane xy|xz|yz] [--offset-mm d]
               [--box-mm a0,b0,a1,b1] [--samples N|NxM] [--mesh-lines N]
               [--height potential|energy] [--relief F] [--height-mm-per-v X | --height-mm-per-ev X]
               [--at-us t] [--cycle-mean] [--view iso|side|front|top]
               [--width-px N] [--height-px N] [--out <file.png>] [--csv <file>] [--no-scale] [--dry-run] [--json]
        draws the potential on a plane as height above it (SIMION's potential-energy view)
          --plane        the plane; a cross-section or axisymmetric model defaults to its own (xy),
                         a volume to the plane through its middle normal to its thinnest side
          --offset-mm    how far along the plane's normal; by default the middle of the domain
                         (z = 0 for a 2-D model's own xy plane)
          --box-mm       the rectangle sampled, in the plane's own axis order (for xz: x0,z0,x1,z1)
          --samples      along the longer side (241), or NxM for the longer side and then the
                         shorter; by default the shorter gets square cells, and never fewer than 61
          --height       potential (volts, the default) or energy: q*phi for the model's ion, in eV
          --relief       the drawn height of the whole range as a fraction of the longer side (0.35)
          --at-us        the instant to draw a driven or sequenced field at
          --cycle-mean   the potential averaged over one drive cycle: for a sinusoidal drive, the DC;
                         refused for a field with no drive, which has no cycle to average
          --no-scale     leave the vertical scale off the picture (it is also left off, and
                         reported absent, in --view top and where a small picture has no room)
          --csv          also write the sampled values, one row per node

        """;

    /// <summary>Draws a model's potential on a plane as a height field, to a PNG.</summary>
    /// <remarks>
    /// Every number carries its unit in the flag's name, as <c>probe</c> does; the height scale
    /// is in the PNG's text, in <c>--json</c>, and on the picture.
    /// </remarks>
    private static int Surface(CommandLine options)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.Write(SurfaceUsage);
            return (int)ExitCode.ValidationFailure;
        }

        foreach (var bare in new[] { "offset", "box", "at", "height-mm" })
        {
            if (options.Has(bare))
            {
                Refuse(options, bare, $"--{bare} has no unit; see the usage for the spelling with the unit in its name.");
                Console.Error.Write(SurfaceUsage);
                return (int)ExitCode.ValidationFailure;
            }
        }

        var invariant = CultureInfo.InvariantCulture;

        if (!TryNumberFlag(options, "offset-mm", "a number of millimeters", out var offset)
            || !TryNumberFlag(options, "relief", "a number", out var relief)
            || !TryNumberFlag(options, "height-mm-per-v", "a number of millimeters per volt", out var perVolt)
            || !TryNumberFlag(options, "height-mm-per-ev", "a number of millimeters per electronvolt", out var perEv)
            || !TryNumberFlag(options, "at-us", "a time in microseconds", out var at)
            || !TrySurfaceSamples(options, out var samples, out var deepSamples)
            || !TryWholeFlag(options, "mesh-lines", SurfaceCommand.DefaultMeshLines, SurfaceCommand.MinimumMeshLines, int.MaxValue, out var meshLines, "a whole number of mesh lines")
            || !TryPictureSize(options, "a surface picture", out var width, out var height)
            || !TryChoiceFlag(options, "height", SurfaceHeight.Spellings, out var heightGiven, exact: true)
            || !TryChoiceFlag(options, "view", SurfaceCommand.Views.Keys, out var named, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var heightKind = SurfaceHeight.Parse(heightGiven ?? SurfaceHeight.Spellings[0]);

        // Two ways of saying how tall, and the usage offers them as alternatives: with an
        // explicit scale the relief changed nothing and said nothing.
        if (relief is not null && (perVolt ?? perEv) is not null)
        {
            var scaleFlag = perVolt is not null ? "height-mm-per-v" : "height-mm-per-ev";

            Refuse(
                options,
                "relief",
                $"--relief and --{scaleFlag} both say how tall the surface is drawn, and only one can: with --{scaleFlag} the relief would be ignored.",
                $"give --relief, a fraction of the longer side, or --{scaleFlag}, an explicit scale - not both");
            return (int)ExitCode.ValidationFailure;
        }

        // The unit of an explicit scale must match what the height is, or it is the ambiguity
        // a unit in the flag's name exists to prevent.
        if ((perVolt is not null && heightKind == SurfaceHeight.Energy)
            || (perEv is not null && heightKind == SurfaceHeight.Potential))
        {
            Refuse(
                options,
                perVolt is not null ? "height-mm-per-v" : "height-mm-per-ev",
                "--height-mm-per-v goes with --height potential and --height-mm-per-ev with --height energy.");
            return (int)ExitCode.ValidationFailure;
        }

        IReadOnlyList<double>? box = null;

        if (options.Value("box-mm") is { } boxText)
        {
            if (!TryNumbers(boxText, 4, out var numbers))
            {
                Refuse(options, "box-mm", $"--box-mm takes four numbers, a0,b0,a1,b1, in millimeters in the plane's own axis order (no spaces), and '{boxText}' is not that.");
                return (int)ExitCode.ValidationFailure;
            }

            box = numbers;
        }

        var view = named ?? "iso";

        var request = new SurfaceRequest(
            options.Value("plane"),
            offset,
            box,
            samples,
            meshLines,
            heightKind,
            relief ?? SurfaceCommand.DefaultRelief,
            perVolt ?? perEv,
            at,
            options.Has("cycle-mean"),
            deepSamples);

        var modelPath = positional[0];
        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        // Every flag error the command raises is located at its flag already (FlagPath), as every
        // other verb's is: this verb alone used to translate pointers of its own.
        var outcome = SurfaceCommand.Execute(
            modelPath,
            new ProjectLayout(root),
            request,
            view,
            width,
            height,
            options.PathValue(PathOption.Out),
            options.Has("dry-run"),
            scale: !options.Has("no-scale"),
            csvPath: options.PathValue(PathOption.Csv));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(outcome.Written ? $"wrote {outcome.Artifact}" : $"would write {outcome.Artifact}");

        if (outcome.Csv is { } csvWritten)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {csvWritten}" : $"would write {csvWritten}");
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.Height} on the {outcome.Plane} plane at {outcome.OffsetMm:G6} mm: {outcome.AcrossAxis} {outcome.AcrossMm[0]:G6} to {outcome.AcrossMm[1]:G6} mm across, {outcome.DeepAxis} {outcome.DeepMm[0]:G6} to {outcome.DeepMm[1]:G6} mm deep, {outcome.Samples[0]} by {outcome.Samples[1]} samples ({outcome.StepsMm[0]:G4} by {outcome.StepsMm[1]:G4} mm)"));
        var when = outcome.CycleMean
            ? string.Create(invariant, $"; cycle mean over {outcome.CycleMeanWindowUs:G6} us")
            : outcome.InstantUs is { } t ? string.Create(invariant, $"; at t = {t:G6} us") : string.Empty;
        Console.Out.WriteLine(string.Create(
            invariant,
            $"height {outcome.HeightMmPerUnit:G4} mm per {outcome.Unit} ({outcome.UnitsPerMm:G4} {outcome.Unit} per drawn mm); values {outcome.Lowest:G6} to {outcome.Highest:G6} {outcome.Unit}{when}"));

        if (!outcome.ScaleDrawn && !options.Has("no-scale"))
        {
            Console.Out.WriteLine(
                "the scale is not on the picture: there is nothing to scale or it does not fit at this size; "
                + "the scale above is in the PNG's text");
        }

        foreach (var plateau in outcome.Plateaus)
        {
            Console.Out.WriteLine(string.Create(
                invariant, $"  plateau {plateau.Conductor}: {plateau.PotentialV:G6} V ({plateau.Samples} samples)"));
        }

        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>
    /// Draws a flight as a numbered sequence of vector frames (RND-7).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A render spec, never a bare model, and that is the requirement enforcing
    /// itself through the interface.</b> RND-7 says an animation "declares an explicit
    /// non-linear time mapping ... neither part is optional", so there is deliberately
    /// no <c>--rate</c> flag: the only way to ask for an animation is to have written
    /// down how it compresses time. A convenience flag would have made the hidden
    /// compression the easy case.
    /// </para>
    /// <para>
    /// <c>--fps</c> is offered because a frame rate is a property of the playback
    /// device rather than of the physics, and changing it changes no claim the
    /// animation makes.
    /// </para>
    /// </remarks>
    private static int Animation(CommandLine options)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel render animation <spec.json> [--out <dir>] [--format svg|pdf] "
                + "[--fps <n>] [--progress <seconds>]");
            Console.Error.WriteLine(
                "       [--fps N] [--width-mm W] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine(
                "draws a flight as numbered vector frames on the spec's declared time mapping");
            Console.Error.WriteLine();
            Console.Error.WriteLine(
                "An animation needs a render spec, not a bare model: RND-7 requires the time "
                + "mapping to be declared, so there is no flag that supplies one.");

            return (int)ExitCode.ValidationFailure;
        }

        // Before the file is opened, as the section reads its own: a typo in a flag is the
        // caller's mistake whatever the file holds, and Parse threw it through to the handler
        // for defects in the engine, exit 6.
        if (!TryNumberFlag(options, "width-mm", "a width in millimeters", out var width)
            || !TryWholeFlag(options, "fps", 0, 1, 1000, out var fps, "a whole number of frames per second")
            || !TryChoiceFlag(options, "format", FormatNames, out var format)
            || !TryProgress(options, out var animationProgress))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(positional[0]);

        if (!ReadsAsSpec(given))
        {
            Console.Error.WriteLine(
                $"{given} reads as a model, and an animation needs a render spec that declares "
                + "its time mapping.");

            Console.Error.WriteLine(
                "Write one with an \"animation\" block: {\"renderSpecVersion\": \"0.1\", \"model\": \"...\", \"animation\": "
                + "{\"framesPerSecond\": 30, \"phases\": [{\"until\": {\"value\": 10, "
                + "\"unit\": \"us\"}, \"rate\": {\"value\": 1, \"unit\": \"us/s\"}}]}}");

            return (int)ExitCode.ValidationFailure;
        }

        var (spec, modelPath) = RenderCommand.ReadSpec(given);

        spec = spec with
        {
            Format = FormatOf(format, spec.Format),
            WidthMm = width ?? spec.WidthMm,
            Caption = options.Value("caption") ?? spec.Caption,
            Animation = options.Has("fps") && spec.Animation is { } declared
                ? declared with { FramesPerSecond = fps }
                : spec.Animation,
        };

        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        var outcome = RenderCommand.Animation(
            modelPath, new ProjectLayout(root), spec, options.PathValue(PathOption.Out), options.Has("dry-run"),
            animationProgress, given);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        // The directory and a count, not three hundred lines of "wrote". A frame list
        // is what --json is for.
        var directory = Path.GetDirectoryName(outcome.Artifacts[0]);

        Console.Out.WriteLine(
            outcome.Written
                ? $"wrote {outcome.Frames} frames to {directory}"
                : $"would write {outcome.Frames} frames to {directory}");

        Console.Out.WriteLine(
            $"{outcome.PlaybackSeconds:F2} s of playback, "
            + $"{outcome.PageMm[0]:F0} by {outcome.PageMm[1]:F0} mm each");

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Whether a file is a render spec rather than a model.</summary>
    /// <remarks>
    /// By what it declares, not by where it sits: a spec carries
    /// <c>renderSpecVersion</c> and a model carries <c>schemaVersion</c>. Guessing
    /// from the folder would make <c>figures/</c> load-bearing, and a file moved is
    /// then a file broken.
    /// </remarks>
    private static bool ReadsAsSpec(string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && (document.RootElement.TryGetProperty("renderSpecVersion", out _)
                    || document.RootElement.TryGetProperty("kind", out _));
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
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

    private const string ElectrodeUsage =
        "usage: einzel electrode list <model.json>\n"
        + "       einzel electrode move <model.json> --name <name> --by-mm x,y[,z]\n"
        + "       einzel electrode copy <model.json> --name <name> --by-mm x,y[,z] [--as <name>]\n"
        + "       einzel electrode add <model.json> --shape <shape> --at-mm x,y[,z] --volts <v> [--name <name>]\n"
        + "                            --size-mm x,y[,z] | --radius-mm <r> [--length-mm <l> --axis x|y|z]\n"
        + "       einzel electrode remove <model.json> --name <name>\n"
        + "each but list also takes [--element <n>] [--dry-run], and all take [--json]\n";

    private static int Electrode(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "list":
                return ElectrodeList(options);
            case "move":
                return ElectrodeMove(options);
            case "copy":
                return ElectrodeCopy(options);
            case "add":
                return ElectrodeAdd(options);
            case "remove":
                return ElectrodeRemove(options);
            default:
                return UsageRefusal(options, ElectrodeUsage, "electrode needs an action and a model");
        }
    }

    private static int ElectrodeList(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode list needs a model");
        }

        var outcome = ElectrodeCommand.List(options.Positional[1]);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        static string Corner(IReadOnlyList<double> mm) =>
            "(" + string.Join(", ", mm.Select(v => v.ToString("G5", CultureInfo.InvariantCulture))) + ")";

        foreach (var e in outcome.Electrodes)
        {
            var copies = e.Copies > 1 ? $" x{e.Copies}" : string.Empty;
            var place = e.LowMm is { } low && e.HighMm is { } high ? $"{Corner(low)} to {Corner(high)} mm" : "place not known: the model does not validate";
            var moves = e.Axes.Length == 0 ? "cannot be moved" : "moves along " + string.Join(", ", e.Axes.AsEnumerable());

            Console.Out.WriteLine($"  {e.Name + copies,-28} {e.Shape,-11} element {e.Element}  {place}  {moves}");
        }

        if (outcome.Electrodes.Count == 0)
        {
            Console.Out.WriteLine("no electrodes: the model's fields are formulas");
        }

        return (int)ExitCode.Success;
    }

    private static int ElectrodeMove(CommandLine options) =>
        Named(options, "move", out var model, out var name, out var element) && TryBy(options, out var by)
            ? Finish(options, ElectrodeCommand.Move(model, name, by, element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeCopy(CommandLine options) =>
        Named(options, "copy", out var model, out var name, out var element) && TryBy(options, out var by)
            ? Finish(options, ElectrodeCommand.Copy(model, name, by, options.Value("as"), element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeRemove(CommandLine options) =>
        Named(options, "remove", out var model, out var name, out var element)
            ? Finish(options, ElectrodeCommand.Remove(model, name, element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeAdd(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode add needs a model");
        }

        if (!TryChoiceFlag(options, "shape", ElectrodeCommand.Shapes(true).Concat(ElectrodeCommand.Shapes(false)), out var shape)
            || !TryPlaceFlag(options, "at-mm", out var at)
            || !TryPlaceFlag(options, "size-mm", out var size)
            || !TryNumberFlag(options, "radius-mm", "a length in millimeters", out var radius)
            || !TryNumberFlag(options, "length-mm", "a length in millimeters", out var length)
            || !TryNumberFlag(options, "volts", "a potential in volts", out var volts)
            || !TryChoiceFlag(options, "axis", ["x", "y", "z"], out var axis)
            || !TryElement(options, out var element))
        {
            return (int)ExitCode.ValidationFailure;
        }

        foreach (var (flag, given) in new (string, bool)[] { ("shape", shape is not null), ("at-mm", at is not null), ("volts", volts is not null) })
        {
            if (!given)
            {
                return UsageRefusal(options, ElectrodeUsage, $"electrode add needs --{flag}", FlagPath.Of(flag));
            }
        }

        return Finish(options, ElectrodeCommand.Add(options.Positional[1], new NewElectrode(shape!, at!)
        {
            Name = options.Value("name"),
            Element = element,
            SizeMm = size,
            RadiusMm = radius,
            LengthMm = length,
            Axis = axis,
            Volts = volts!.Value,
        }));
    }

    /// <summary>The model, the electrode's name and its field element, for an action on an electrode there is.</summary>
    private static bool Named(CommandLine options, string action, out string model, out string name, out int? element)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        name = options.Value("name") ?? string.Empty;
        element = null;

        if (model.Length == 0 || name.Length == 0)
        {
            UsageRefusal(
                options, ElectrodeUsage, $"electrode {action} needs {(model.Length == 0 ? "a model" : "--name")}",
                model.Length == 0 ? "/args" : FlagPath.Of("name"));
            return false;
        }

        return TryElement(options, out element);
    }

    private static bool TryElement(CommandLine options, out int? element)
    {
        element = null;

        if (!TryWholeFlag(options, "element", -1, 0, int.MaxValue, out var given, "a field element's place in the model, counted from zero:"))
        {
            return false;
        }

        element = given < 0 ? null : given;
        return true;
    }

    private static bool TryBy(CommandLine options, out double[] by)
    {
        by = [];

        if (!TryPlaceFlag(options, "by-mm", out var given))
        {
            return false;
        }

        if (given is null)
        {
            UsageRefusal(options, ElectrodeUsage, "say how far with --by-mm", FlagPath.Of("by-mm"));
            return false;
        }

        by = given;
        return true;
    }

    /// <summary>Two or three numbers in millimeters: x and y, and z in a volume.</summary>
    private static bool TryPlaceFlag(CommandLine options, string flag, out double[]? place)
    {
        place = null;

        if (options.Value(flag) is not { } text)
        {
            return true;
        }

        if (TryNumbers(text, 2, out var two))
        {
            place = two;
            return true;
        }

        if (TryNumbers(text, 3, out var three))
        {
            place = three;
            return true;
        }

        return Refuse(options, flag, $"--{flag} takes x,y or x,y,z in millimeters, and '{text}' is not that");
    }

    /// <summary>Writes the model an edit made, unless it was refused or only asked about, and reports it.</summary>
    private static int Finish(CommandLine options, (string Text, ElectrodeEditOutcome Outcome) edit)
    {
        var (text, outcome) = edit;
        var dry = options.Has("dry-run");

        if (outcome.Applied && !dry)
        {
            ArtifactFiles.WriteAll([(null, outcome.ModelPath, new System.Text.UTF8Encoding(false).GetBytes(text))]);
        }

        if (options.Has("json"))
        {
            Emit(outcome);
        }
        else
        {
            foreach (var line in outcome.Changed)
            {
                Console.Out.WriteLine($"  {line}");
            }
        }

        foreach (var note in outcome.Notes)
        {
            Console.Error.WriteLine($"note: {note}");
        }

        foreach (var error in outcome.Errors)
        {
            Console.Error.WriteLine(error.ToString());
        }

        Console.Error.WriteLine(
            !outcome.Applied ? $"not done, and {outcome.ModelPath} is as it was: the model would not validate"
            : dry ? $"would write {outcome.ModelPath} - nothing was written"
            : $"wrote {outcome.ModelPath}");

        return (int)(outcome.Errors.Count == 0 ? ExitCode.Success : ExitCode.ValidationFailure);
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
                "usage: einzel ext test <name> [--input <file.json>] [--project <dir>] [--json]");
            return (int)ExitCode.ValidationFailure;
        }

        System.Text.Json.Nodes.JsonNode? payload = new System.Text.Json.Nodes.JsonObject();

        if (options.PathValue(PathOption.Input) is { } file)
        {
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
        }

        var outcome = ExtensionCommand.Test(project, rest[0], payload);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(
            $"{outcome.Name} {outcome.Version} returned in {outcome.ElapsedMs:F0} ms:");

        Console.Out.WriteLine(outcome.Output?.ToJsonString() ?? "null");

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
                + "sequence|interchange] [--project <dir>] [--dry-run] [--json]");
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

        var created = ExtensionCommand.Register(project, rest[0], kind, options.Has("dry-run"));

        foreach (var file in created)
        {
            Console.Out.WriteLine(options.Has("dry-run") ? $"would write {file}" : $"wrote {file}");
        }

        return (int)ExitCode.Success;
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
                "usage: einzel outline <model.json> [--set <parameter>=<value>]... [--json] [--dry-run]");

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
            var applied = new List<(string Name, double Value)>(assignments.Count);

            foreach (var assignment in assignments)
            {
                var split = assignment?.IndexOf('=', StringComparison.Ordinal) ?? -1;

                if (assignment is null || split <= 0)
                {
                    Refuse(options, "set", $"--set takes <parameter>=<value>, for example --set inscribedRadius=7, and '{assignment}' is not that");
                    return (int)ExitCode.ValidationFailure;
                }

                var name = assignment[..split];

                if (!TryNumber(assignment[(split + 1)..], out var value))
                {
                    Refuse(
                        options,
                        "set",
                        $"'{assignment[(split + 1)..]}' is not a number. The value is in the "
                        + "parameter's own declared unit, so write the magnitude alone");

                    return (int)ExitCode.ValidationFailure;
                }

                edited = OutlineCommand.WithParameter(model, name, value, edited);
                applied.Add((name, value));
            }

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
                        string.Create(CultureInfo.InvariantCulture, $"would set {name} to {value:G6}"));
                }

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

                File.WriteAllText(Path.GetFullPath(model), edited);

                // A mutating command whose output is indistinguishable from a read-only
                // one is how an edit goes unnoticed, and it is what made the dry-run bug
                // invisible for three commands.
                foreach (var (name, value) in applied)
                {
                    Console.Error.WriteLine(
                        string.Create(CultureInfo.InvariantCulture, $"set {name} to {value:G6}"));
                }

                Console.Error.WriteLine($"wrote {model}");
            }
        }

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
                : string.Create(invariant, $"{parameter.Value:G6}");

            var bounds = OutlineCommand.BoundsText(parameter);

            Console.Out.WriteLine(string.Create(
                invariant,
                $"  {parameter.Name,-20} {shown,-32} {parameter.Unit,-8}"
                + $"{(bounds is null ? string.Empty : "  " + bounds)}"
                + $"{(parameter.Editable ? string.Empty : "  (derived)")}"));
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

        foreach (var error in outcome.Errors)
        {
            WriteError(error);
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
                        $"  lost        {loss.Ions:N0} on {loss.Surface} "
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

    private static void WriteError(EinzelError error)
    {
        Console.Error.WriteLine($"  {error.Code}");
        Console.Error.WriteLine($"    at         {error.Path}");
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
          schema [--study | --units]    the model format, or the study format, as JSON Schema; or the unit symbols
          templates [name]              list device templates, or print one
          examples [name]               list example models, or print one

        working:
          init [dir] [--vcs git]        create a project directory
          new <model.json>              create a model from a template or an example
                --from-template <name> | --from-example <name>
          validate <model.json>         check units, bounds, and regime validity
          outline <model.json>          the declared parameters, with units and bounds
                --set <name>=<value>    change one, in its own declared unit
          electrode list <model.json>   the electrodes, where each is and which way it can move
          electrode move <model.json> --name <name> --by-mm x,y[,z]
          electrode copy <model.json> --name <name> --by-mm x,y[,z] [--as <name>]
          electrode add <model.json> --shape <shape> --at-mm x,y[,z] --volts <v> [--name <name>]
                --size-mm x,y[,z] | --radius-mm <r> [--length-mm <l> --axis x|y|z]
          electrode remove <model.json> --name <name>
          estimate <model.json>         what a run will cost, without running it
          solve <model.json>            solve the fields only, and report how they went
          probe <model.json>            the potential and field at a point, or along a line
                --at-mm x,y,z | --line-mm x,y,z --to-mm x,y,z [--samples N] [--at-us t]
          run <model.json> [--vtu]      run a model; --vtu also writes a ParaView trajectory
          preview <model.json>          a fast, deliberately inexact look
          test [dir]                    run the project's tests
          verify [dir]                  are the stored results still the answer?
          project [dir]                 what the project holds, and the state of each model
          report [dir] [--out <f>]      an account of what has been run, as one HTML page
          sweep <study.json>            tolerance Monte Carlo, and which parameter binds first
          scan <study.json>             one parameter across a range, one row per point
          scan <model.json>             the same, described here and written down as a study
                --parameter <name> --from <x> --to <y> --figure <name> [--points N] [--log]
          boundary <study.json>         bisect onto a stability boundary (Class B, ACC-6)
          optimize <study.json>         search the declared parameters for a better design
          optimize <model.json>         the best value of one parameter, described here
                --parameter <name> --from <x> --to <y> --figure <name>
                [--sense minimize|maximize | --target <value>] [--look N] [--tries N]
          export <model.json>           write the solved field as VTK ImageData
                --composite             the summed field and E at one instant, on a grid
          compare <model.json>          run both transport modes and report the disagreement
          render section <model.json>   draw a plane through the instrument as SVG or PDF
          render animation <spec.json>  frames on a declared playback mapping (RND-7)
          render still <model.json>     the 3D viewport's picture of the instrument, as a PNG
          render film <model.json>      the same picture with its ions moving, as a GIF
          render surface <model.json>   the potential on a plane drawn as height, as a PNG
          render plot <result or scan>  a stored result as a graph: arrival times, landing, a scan
                --of arrivals|landing|scan [--bins N] [--csv <f>] [--format svg|pdf]
          ext list | test | register    the extension authoring loop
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

    /// <summary>How often a render's own transport should report, from the command line.</summary>
    /// <remarks>
    /// <b>Watched by default, at the same thirty seconds a run uses.</b> A render of a
    /// sequenced model runs that model's whole sequence, so the flag that is not set is the
    /// flag that is missing from the render that gets killed - the same argument that made
    /// `einzel run` watch by default. Diagnostics on stderr (CLI-2), so `--json` still gets
    /// the result document and nothing else. `--progress 0` asks for silence.
    /// </remarks>
    /// <param name="options">The parsed command line.</param>
    /// <param name="progress">The interval and where to send it.</param>
    /// <returns>True where the flag parsed, false where it did not and was complained about.</returns>
    private static bool TryProgress(CommandLine options, out RunProgress? progress)
    {
        progress = null;

        // Bare, --progress is the default interval, as it is when absent: reporting is on
        // unless turned off, so the flag alone says nothing new and is not a mistake. That it
        // may be bare is the registry's statement (VerbFlags.Optional), which is what lets the
        // command line through; read here, a flag with no value is simply absent.
        if (!TryNumberFlag(options, "progress", "an interval in seconds", out var interval, "Use 0 to turn it off."))
        {
            return false;
        }

        // Zero is the documented silence; a negative interval is not a second spelling of it. It
        // was accepted and meant off, so `--progress -5` - a typo for 5 as often as anything -
        // ran an eight-hour job with no checkpoint and nothing said.
        if (interval < 0.0)
        {
            return Refuse(
                options,
                "progress",
                string.Create(CultureInfo.InvariantCulture, $"--progress takes an interval in seconds, and {interval:G} is negative."),
                "Use 0 to turn it off, or a positive number of seconds.");
        }

        progress = new RunProgress(interval ?? 30.0, Console.Error.WriteLine);
        return true;
    }

    /// <summary>The figure formats <c>--format</c> names.</summary>
    private static readonly string[] FormatNames = ["svg", "pdf"];

    /// <summary>What <c>init --vcs</c> names: a repository, or none, which is also the default.</summary>
    private static readonly string[] VcsNames = ["git", "none"];

    private static FigureFormat FormatOf(string? named, FigureFormat otherwise) =>
        named is null ? otherwise : named == "pdf" ? FigureFormat.Pdf : FigureFormat.Svg;

}
