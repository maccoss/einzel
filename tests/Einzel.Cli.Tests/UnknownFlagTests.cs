using System.Text.Json;
using System.Text.RegularExpressions;

using Einzel.Core.Errors;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Every verb and sub-verb refuses a flag it does not read naming the one that was meant, a
/// flag given twice, a switch given a value and a flag with no name - and answers
/// <c>--help</c> from the same registry without running.
/// </summary>
/// <remarks>
/// <para>
/// <b>The model format refuses an unknown key (SPEC.md Amendment 14) because a misspelled one
/// that is ignored gives a default the author did not ask for.</b> The command line is the same
/// surface one level up: <c>einzel run m.json --vtuu</c> ran with defaults and exited 0. The
/// flag registry closed that for a flag no verb reads; what this holds is the rest - the
/// refusal says which flag was meant, a second occurrence is not dropped without a word, and
/// <c>--help</c> no longer switches every check off and runs the verb.
/// </para>
/// <para>
/// <b>Every expectation is the registry's own statement</b> (<see cref="VerbFlags.ByVerb"/>)
/// or arithmetic on a spelling: a flag with its last letter doubled is one slip from itself.
/// The verbs are enumerated twice, from the registry and from the dispatcher's source, and the
/// two are held to each other with a count, so neither an empty enumeration nor a verb that
/// dispatches without a table can pass.
/// </para>
/// </remarks>
public sealed class UnknownFlagTests(ITestOutputHelper output)
{
    /// <summary>Verbs that have sub-verbs and no table of their own: checked against their sub-verbs' flags.</summary>
    private static readonly string[] Families = ["render"];

    private static (int ExitCode, string Stdout, string Stderr) Cli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }

    // Program is in several files, Program.cs and Program.*.cs beside it.
    private static string ProgramSource() => string.Join(
        "\n",
        Directory.GetFiles(Path.GetDirectoryName(ProgramPath())!, "Program*.cs").Order(StringComparer.Ordinal).Select(File.ReadAllText));

    private static string ProgramPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var program = Path.Combine(directory.FullName, "src", "Einzel.Cli", "Program.cs");

            if (File.Exists(program))
            {
                return program;
            }
        }

        throw new InvalidOperationException("src/Einzel.Cli/Program.cs was not found above the test assembly");
    }

    /// <summary>Every key the command line is checked against, and the flags each reads.</summary>
    private static List<(string Key, VerbFlags Flags)> Verbs()
    {
        var verbs = VerbFlags.ByVerb.Select(e => (e.Key, e.Value)).ToList();

        verbs.AddRange(Families.Select(f => (f, VerbFlags.Union(f)!)));

        return [.. verbs.OrderBy(v => v.Item1, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The enumeration the other tests walk is the whole CLI: every verb the dispatcher's switch
    /// names is in it, and it is not empty.
    /// </summary>
    [Fact]
    public void EveryDispatchedVerbHasAFlagTable()
    {
        var dispatched = Regex
            .Matches(ProgramSource(), """^\s*"(?<primary>[a-z-]+)"(?<aliases>(?:\s+or\s+"[a-z-]+")*)\s*=>\s*[A-Z]\w*\((?:args, )?options""", RegexOptions.Multiline)
            .SelectMany(m => Regex.Matches(m.Value, "\"([a-z-]+)\"").Select(w => w.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        output.WriteLine($"{dispatched.Count} dispatched: {string.Join(", ", dispatched)}");

        // The control: a scan that matched nothing would hold every verb to nothing.
        Assert.True(dispatched.Count >= 27, $"only {dispatched.Count} verbs were read off the dispatcher");
        Assert.Contains("run", dispatched);
        Assert.Contains("optimize", dispatched);

        var tabled = Verbs().Select(v => v.Key.Split(' ')[0]).ToHashSet(StringComparer.Ordinal);

        // The sub-verb switches (agents' and ext's actions) match the same pattern; they are
        // tabled under their verb.
        var subVerbs = VerbFlags.ByVerb.Keys.Where(k => k.Contains(' ', StringComparison.Ordinal)).Select(k => k.Split(' ')[1]).ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain(dispatched, v => !tabled.Contains(v) && !subVerbs.Contains(v));
        Assert.True(Verbs().Count >= 38, $"only {Verbs().Count} verbs and sub-verbs are tabled");
    }

    /// <summary>
    /// Every verb, given each of its own flags with the last letter doubled, refuses it as
    /// unknown at that flag and says which flag was meant.
    /// </summary>
    [Fact]
    public void EveryVerbRefusesAMisspelledFlagAndNamesTheOneMeant()
    {
        var walked = 0;
        var verbs = 0;

        foreach (var (key, flags) in Verbs())
        {
            verbs++;

            foreach (var flag in flags.Read)
            {
                var typo = flag + flag[^1];

                if (flags.Knows(typo))
                {
                    continue;
                }

                var problem = Program.CommandLineProblem([.. key.Split(' '), "--" + typo]);

                Assert.True(problem is not null, $"einzel {key} --{typo} was not refused");
                Assert.Equal(ErrorCodes.SchemaInvalid, problem!.Code);
                Assert.Equal("/args/--" + typo, problem.Path);
                Assert.Contains($"unknown flag --{typo} for {key}", problem.Constraint, StringComparison.Ordinal);
                Assert.True(
                    problem.Suggestion?.StartsWith($"did you mean --{flag}?", StringComparison.Ordinal) ?? false,
                    $"einzel {key} --{typo}: {problem.Suggestion}");
                Assert.Contains($"'einzel {key} --help'", problem.Suggestion, StringComparison.Ordinal);
                walked++;
            }

            // And a flag that is near nothing is refused without a guess.
            var far = Program.CommandLineProblem([.. key.Split(' '), "--qqqqqqqq"]);

            Assert.Equal("/args/--qqqqqqqq", far?.Path);
            Assert.DoesNotContain("did you mean", far!.Suggestion, StringComparison.Ordinal);
        }

        output.WriteLine($"{walked} misspelled flags over {verbs} verbs");

        Assert.True(verbs >= 38, $"only {verbs} verbs were walked");
        Assert.True(walked >= 100, $"only {walked} misspelled flags were walked");
    }

    /// <summary>
    /// Through the process boundary, for every verb: exit 1, nothing on stdout without
    /// <c>--json</c>, and under it one JSON document carrying AGT-3's fields at the flag.
    /// </summary>
    [Fact]
    public void TheRefusalIsAValidationFailureOnStderrAndJsonUnderJson()
    {
        var ran = 0;

        foreach (var (key, _) in Verbs())
        {
            string[] line = [.. key.Split(' '), "--jsno"];
            var (code, stdout, stderr) = Cli(line);

            Assert.True(code == 1, $"einzel {key} --jsno exited {code}: {stderr}");
            Assert.Equal(string.Empty, stdout);
            Assert.Contains("SCHEMA_INVALID at /args/--jsno: unknown flag --jsno", stderr, StringComparison.Ordinal);
            Assert.Contains("did you mean --json?", stderr, StringComparison.Ordinal);

            (code, stdout, _) = Cli([.. line, "--json"]);

            Assert.Equal(1, code);

            using var document = JsonDocument.Parse(stdout);
            var error = document.RootElement.GetProperty("errors")[0];

            Assert.False(document.RootElement.GetProperty("ran").GetBoolean());
            Assert.Equal("SCHEMA_INVALID", error.GetProperty("code").GetString());
            Assert.Equal("/args/--jsno", error.GetProperty("path").GetString());
            Assert.Contains("unknown flag --jsno", error.GetProperty("constraint").GetString(), StringComparison.Ordinal);
            Assert.StartsWith("did you mean --json?", error.GetProperty("suggestion").GetString(), StringComparison.Ordinal);
            ran++;
        }

        Assert.True(ran >= 38, $"only {ran} verbs were run");
    }

    /// <summary>The spellings the suggestion is for, and the ones it must not guess at.</summary>
    /// <param name="typed">The flag as typed.</param>
    /// <param name="verb">The verb it was given to.</param>
    /// <param name="meant">The flag suggested, or null where none is close.</param>
    [Theory]
    [InlineData("vtuu", "run", "vtu")]
    [InlineData("vt", "run", "vtu")]
    [InlineData("JSON", "run", "json")]
    [InlineData("Vtu", "run", "vtu")]
    [InlineData("widht-mm", "render section", "width-mm")]
    [InlineData("no-scales", "render still", "no-scale")]
    [InlineData("dryrun", "sweep", "dry-run")]
    [InlineData("output", "render section", "out")]
    [InlineData("proj", "run", "project")]
    [InlineData("x", "run", null)]
    [InlineData("frames", "run", null)]
    public void TheNearestFlagIsOneOrTwoSlipsAwayOrAPrefix(string typed, string verb, string? meant)
    {
        // Two slips from a two-letter flag is not a suggestion: --to is not --at.
        Assert.Null(VerbFlags.NearestOf("to", ["at", "json"]));

        Assert.Equal(meant, VerbFlags.ByVerb[verb].Nearest(typed));
    }

    /// <summary>
    /// A flag given twice is refused on every verb, at the flag, unless the registry says it
    /// repeats - and the flags that repeat are exactly the ones read through every occurrence.
    /// </summary>
    [Fact]
    public void AFlagGivenTwiceIsRefusedUnlessItRepeats()
    {
        var refused = 0;
        var repeated = 0;

        foreach (var (key, flags) in VerbFlags.ByVerb)
        {
            foreach (var flag in flags.Read)
            {
                string[] once = flags.IsSwitch(flag) ? ["--" + flag] : ["--" + flag, "1"];
                var problem = Program.CommandLineProblem([.. key.Split(' '), .. once, .. once]);

                if (flags.Repeatable.Contains(flag))
                {
                    Assert.DoesNotContain("times", problem?.Constraint ?? string.Empty, StringComparison.Ordinal);
                    repeated++;
                    continue;
                }

                Assert.True(problem is not null, $"einzel {key} --{flag} --{flag} was not refused");
                Assert.Equal("/args/--" + flag, problem!.Path);
                Assert.Contains($"--{flag} was given 2 times, and {key} reads it once", problem.Constraint, StringComparison.Ordinal);
                refused++;
            }
        }

        output.WriteLine($"{refused} refused, {repeated} repeatable");

        Assert.True(refused >= 100, $"only {refused} repeated flags were walked");
        Assert.True(repeated >= 1, "no flag repeats, so the exemption was not exercised");

        // Which flags repeat is the source's statement: the ones read through Values, the only
        // reader that sees every occurrence. One listed and read through Value would keep the
        // last and drop the rest; one read through Values and not listed could never be given twice.
        var read = Regex.Matches(ProgramSource(), """options\.Values\("([a-z-]+)"\)""").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var listed = VerbFlags.ByVerb.Values.SelectMany(f => f.Repeatable).ToHashSet(StringComparer.Ordinal);

        // --help is read through Values for the opposite reason: to refuse it given twice. It is
        // in no verb's table, since it never reaches a verb.
        Assert.True(read.Remove("help"), "--help is no longer read through Values, so it can be given twice unrefused");

        // --json likewise, on a request for help or the version, which answer before a verb's
        // table is consulted; on a verb that runs, the table refuses it given twice.
        Assert.True(read.Remove("json"), "--json is no longer read through Values, so help can be asked for with it twice unrefused");
        Assert.NotEmpty(read);
        Assert.True(listed.SetEquals(read), $"repeatable {string.Join(",", listed)} but read through Values: {string.Join(",", read)}");

        // Two different values are both named: which one would have won is what was hidden.
        var two = Program.CommandLineProblem(["run", "m.json", "--project", "a", "--project", "b"]);

        Assert.Contains("'a' and 'b'", two!.Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// A switch given a value other than <c>true</c> is refused on every verb: it was read as the
    /// switch being on, so <c>--json=false</c> wrote JSON and <c>--dry-run=false</c> was a dry run.
    /// </summary>
    [Fact]
    public void ASwitchGivenAValueIsRefused()
    {
        var walked = 0;

        foreach (var (key, flags) in VerbFlags.ByVerb)
        {
            foreach (var flag in flags.Read.Where(flags.IsSwitch))
            {
                var problem = Program.CommandLineProblem([.. key.Split(' '), $"--{flag}=false"]);

                Assert.Equal("/args/--" + flag, problem?.Path);
                Assert.Contains($"--{flag} is a switch and takes no value, and was given 'false'", problem!.Constraint, StringComparison.Ordinal);

                // =true is the switch, as it has been (docs/cli.md): never refused at the switch.
                Assert.NotEqual("/args/--" + flag, Program.CommandLineProblem([.. key.Split(' '), $"--{flag}=true"])?.Path);
                walked++;
            }
        }

        Assert.True(walked >= 50, $"only {walked} switches were walked");
    }

    /// <summary>A bare <c>--</c> is refused as a command line on every verb, where it was an internal error, exit 6.</summary>
    [Fact]
    public void AFlagWithNoNameIsRefusedNotAnInternalError()
    {
        var ran = 0;

        foreach (var (key, _) in Verbs())
        {
            // A name of only spaces is no name either: it reached FlagPath.Of("  ") the same way.
            foreach (var nameless in new[] { "--", "--=x", "--  ", "-- =x" })
            {
                var (code, stdout, stderr) = Cli([.. key.Split(' '), nameless]);

                Assert.True(code == 1, $"einzel {key} {nameless} exited {code}: {stderr}");
                Assert.Equal(string.Empty, stdout);
                Assert.Contains("SCHEMA_INVALID at /args: '--' with no name after it is not a flag", stderr, StringComparison.Ordinal);
                ran++;
            }
        }

        Assert.True(ran >= 152, $"only {ran} command lines were run");

        // The same in front of the verb, where --version and --help read the line themselves.
        foreach (var first in new[] { "--version", "--help", "help" })
        {
            foreach (var nameless in new[] { "--", "--=x", "--  " })
            {
                var (code, stdout, stderr) = Cli(first, nameless, "--json");

                Assert.True(code == 1, $"einzel {first} {nameless} exited {code}: {stderr}");
                using var document = JsonDocument.Parse(stdout);
                Assert.Equal("/args/1", document.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
            }
        }
    }

    /// <summary>
    /// <c>--help</c> after every verb is that verb's help on stdout, exit 0: it lists every flag
    /// the registry says the verb reads, names no flag the verb would refuse, and under
    /// <c>--json</c> is the same list as a document.
    /// </summary>
    [Fact]
    public void HelpAfterAVerbListsExactlyTheFlagsTheVerbReads()
    {
        var ran = 0;

        // A verb with sub-verbs, asked for help with none named, answers for all of them
        // (AFamilysHelpShowsEverySubVerb), so `ext` and `agents` alone are not asked here.
        foreach (var (key, flags) in VerbFlags.ByVerb.Where(e => VerbFlags.Family(e.Key) is null).Select(e => (e.Key, e.Value)))
        {
            var (code, stdout, stderr) = Cli([.. key.Split(' '), "--help"]);

            Assert.True(code == 0, $"einzel {key} --help exited {code}: {stderr}");
            Assert.Equal(string.Empty, stderr);
            Assert.StartsWith("usage: einzel ", stdout, StringComparison.Ordinal);

            var named = Regex.Matches(stdout, @"(?<![\w-])--([a-z][a-z-]*)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

            named.Remove("help");

            // Accepted, so documented; documented - on the hand-written line quoted from the
            // top-level help as much as in the generated list - so accepted.
            Assert.True(
                named.SetEquals(flags.Read),
                $"einzel {key} --help names {string.Join(",", named.Order())} and {key} reads {string.Join(",", flags.Read)}");

            (code, stdout, _) = Cli([.. key.Split(' '), "--help", "--json"]);

            Assert.Equal(0, code);

            using var document = JsonDocument.Parse(stdout);
            var entry = document.RootElement.GetProperty("verbs")[0];

            Assert.Equal(key, entry.GetProperty("verb").GetString());
            Assert.Equal(flags.Read.Select(f => "--" + f), entry.GetProperty("flags").EnumerateArray().Select(f => f.GetProperty("flag").GetString()));

            foreach (var flag in entry.GetProperty("flags").EnumerateArray())
            {
                var name = flag.GetProperty("flag").GetString()![2..];
                var expected = flags.Optional.Contains(name) ? "optional" : flags.Values.Contains(name) ? "required" : "none";

                Assert.Equal(expected, flag.GetProperty("value").GetString());
                Assert.Equal(flags.Repeatable.Contains(name), flag.GetProperty("repeatable").GetBoolean());
            }

            ran++;
        }

        Assert.True(ran >= 35, $"only {ran} verbs were asked for help");
    }

    /// <summary>
    /// Every flag written on a verb's lines of <c>einzel --help</c> is one that verb reads, and
    /// every sub-verb of every family the registry has is listed there.
    /// </summary>
    [Fact]
    public void TheTopLevelHelpNamesOnlyFlagsItsVerbsRead()
    {
        var (_, help, _) = Cli("--help");
        var lines = help.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var checkedFlags = 0;
        string? key = null;

        foreach (var line in lines)
        {
            if (line.Length > 2 && line.StartsWith("  ", StringComparison.Ordinal) && line[2] != ' ')
            {
                var words = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);

                key = words.Length > 1 && VerbFlags.ByVerb.ContainsKey(words[0] + " " + words[1]) ? words[0] + " " + words[1]
                    : VerbFlags.ByVerb.ContainsKey(words[0]) ? words[0]
                    : null;
            }
            else if (!line.StartsWith("        ", StringComparison.Ordinal))
            {
                key = null;
            }

            if (key is null)
            {
                continue;
            }

            foreach (Match flag in Regex.Matches(line, @"(?<![\w-])--([a-z][a-z-]*)"))
            {
                Assert.True(VerbFlags.ByVerb[key].Knows(flag.Groups[1].Value), $"einzel --help writes --{flag.Groups[1].Value} on {key}'s line, and {key} refuses it: {line.Trim()}");
                checkedFlags++;
            }
        }

        output.WriteLine($"{checkedFlags} flags on verb lines");

        Assert.True(checkedFlags >= 10, $"only {checkedFlags} flags were found on the help's verb lines");

        // Each family's sub-verbs, on a line of the family's own: `render still` has a line, and
        // ext's actions share one (`ext list | test | register`).
        var families = 0;

        foreach (var verb in VerbFlags.ByVerb.Keys.Where(k => k.Contains(' ', StringComparison.Ordinal)).Select(k => k.Split(' ')[0]).Distinct(StringComparer.Ordinal))
        {
            var own = lines.Where(l => l.StartsWith($"  {verb} ", StringComparison.Ordinal)).Select(l => l.Split("  ", StringSplitOptions.RemoveEmptyEntries)[0]).ToList();

            foreach (var sub in VerbFlags.SubVerbsOf(verb))
            {
                Assert.True(
                    own.Any(l => Regex.IsMatch(l, $@"(^{verb} |\| ){Regex.Escape(sub)}( |$)")),
                    $"einzel --help does not list '{verb} {sub}'");
            }

            families++;
        }

        Assert.Equal(VerbFlags.Families.Count, families);
    }

    /// <summary>
    /// A verb with sub-verbs, named with none, answers <c>--help</c> with every sub-verb - and
    /// <c>render</c> alone prints the same, where it printed the section's usage only.
    /// </summary>
    [Fact]
    public void AFamilysHelpShowsEverySubVerb()
    {
        foreach (var verb in VerbFlags.Families)
        {
            var (code, stdout, _) = Cli(verb, "--help");

            Assert.Equal(0, code);
            Assert.NotEmpty(VerbFlags.SubVerbsOf(verb));

            foreach (var sub in VerbFlags.SubVerbsOf(verb))
            {
                Assert.Contains($"flags {verb} {sub} reads:", stdout, StringComparison.Ordinal);
            }

            // A family that runs bare - `ext --project p` lists - has its own flags listed too:
            // accepted, so documented.
            if (VerbFlags.ByVerb.TryGetValue(verb, out var own))
            {
                using var document = JsonDocument.Parse(Cli(verb, "--help", "--json").Stdout);
                var entry = document.RootElement.GetProperty("verbs").EnumerateArray().Single(v => v.GetProperty("verb").GetString() == verb);

                Assert.Equal(own.Read.Select(f => "--" + f), entry.GetProperty("flags").EnumerateArray().Select(f => f.GetProperty("flag").GetString()));
                Assert.Contains($"flags {verb} reads:", stdout, StringComparison.Ordinal);
            }
        }

        Assert.True(VerbFlags.ByVerb.ContainsKey("ext") && VerbFlags.ByVerb.ContainsKey("agents"), "the bare family entries this asks about are gone");

        var (bare, bareOut, bareErr) = Cli("render");

        Assert.Equal(1, bare);
        Assert.Equal(string.Empty, bareOut);

        foreach (var kind in VerbFlags.SubVerbsOf("render"))
        {
            Assert.Contains($"flags render {kind} reads:", bareErr, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Asking for help does not run the verb: no project is made, no test is run, and a command
    /// line that would have been refused - a model that is not there, a misspelled flag - is
    /// answered with the help instead of being run with the flag ignored.
    /// </summary>
    [Fact]
    public void AskingForHelpRunsNothing()
    {
        var root = Path.Combine(Path.GetTempPath(), "einzel-help", Guid.NewGuid().ToString("N"));
        var fresh = Path.Combine(root, "made");

        try
        {
            Directory.CreateDirectory(root);

            var (code, stdout, _) = Cli("init", fresh, "--help");

            Assert.Equal(0, code);
            Assert.False(Directory.Exists(fresh), "einzel init <dir> --help made the project");
            Assert.Contains("flags init reads:", stdout, StringComparison.Ordinal);

            // A project with one test in it: `test --help` ran the tests and printed their results.
            Assert.Equal(0, Cli("init", fresh).ExitCode);
            (code, stdout, _) = Cli("test", "--project", fresh, "--help");

            Assert.Equal(0, code);
            Assert.DoesNotContain("tests passed", stdout, StringComparison.Ordinal);
            Assert.Contains("flags test reads:", stdout, StringComparison.Ordinal);

            // The model ran, with --vtuu ignored, and wrote its results.
            var model = Path.Combine(fresh, "models", "reflectron.json");
            var before = Directory.GetFiles(fresh, "*", SearchOption.AllDirectories).Length;

            (code, stdout, _) = Cli("run", model, "--vtuu", "--help");

            Assert.Equal(0, code);
            Assert.DoesNotContain("flight time", stdout, StringComparison.Ordinal);
            Assert.Equal(before, Directory.GetFiles(fresh, "*", SearchOption.AllDirectories).Length);

            // The control: without --help the same line is the refusal, and the model does run
            // when nothing is wrong with the line - so "wrote nothing" above is about --help.
            Assert.Equal(1, Cli("run", model, "--vtuu").ExitCode);
            Assert.Equal(0, Cli("run", model, "--progress", "0").ExitCode);
            Assert.True(Directory.GetFiles(fresh, "*", SearchOption.AllDirectories).Length > before);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// A flag written with one dash is refused at the word, on every verb, naming the flag: it
    /// was read as an argument, and the refusal blamed the argument after it.
    /// </summary>
    [Fact]
    public void AFlagWrittenWithOneDashIsRefusedAtTheWord()
    {
        var walked = 0;

        foreach (var (key, flags) in VerbFlags.ByVerb)
        {
            var words = key.Split(' ');

            foreach (var flag in flags.Read)
            {
                var problem = Program.CommandLineProblem([.. words, "-" + flag]);

                // The sub-verb is the first positional, so the word is the one after it.
                Assert.True(problem is not null, $"einzel {key} -{flag} was not refused");
                Assert.Equal($"/args/{words.Length - 1}", problem!.Path);
                Assert.Equal($"'-{flag}' is written with one dash, and a flag takes two", problem.Constraint);
                Assert.StartsWith($"did you mean --{flag}?", problem.Suggestion, StringComparison.Ordinal);
                walked++;
            }
        }

        Assert.True(walked >= 100, $"only {walked} one-dash flags were walked");

        // The line that started it: the model was blamed, and is not now.
        var first = Program.CommandLineProblem(["run", "-vtu", "m.json"]);

        Assert.Equal("/args/0", first!.Path);
        Assert.DoesNotContain("m.json", first.Constraint, StringComparison.Ordinal);

        // A misspelled one, and one given its value with an equals sign.
        Assert.StartsWith("did you mean --dry-run?", Program.CommandLineProblem(["sweep", "s.json", "-dryrun"])!.Suggestion, StringComparison.Ordinal);
        Assert.StartsWith("did you mean --out?", Program.CommandLineProblem(["report", "-out=r.html"])!.Suggestion, StringComparison.Ordinal);

        // The controls: a word with a dash that is no flag is what it was - a number, a file
        // whose name begins with a dash, a letter near nothing.
        foreach (var word in new[] { "-5", "-1e3", "-vtu.json", "./-vtu", "-x", "-qqqqqqqq", "-" })
        {
            Assert.DoesNotContain("one dash", Program.CommandLineProblem(["run", word])?.Constraint ?? string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Every command the shell journals (SPEC.md Amendment 25) is one the CLI would read: a verb
    /// it has, with flags that verb reads, each given once.
    /// </summary>
    /// <remarks>
    /// Read off the shell's source, because the journal is written as string literals there and
    /// a flag added to one is checked by nothing else: the shell does not start the CLI, so a
    /// journaled line the CLI refuses fails no shell test. A flag the line takes from a
    /// variable (<c>einzel new ... {flag} ...</c>) is tried as every string in the same file
    /// that is a flag and nothing else. The MCP server journals no command lines at all.
    /// </remarks>
    [Fact]
    public void EveryCommandTheShellJournalsIsOneTheCliReads()
    {
        var program = new FileInfo(ProgramPath());
        var shell = Path.Combine(program.Directory!.Parent!.FullName, "Einzel.Shell");
        var read = 0;
        var flagged = 0;
        var refused = new List<string>();
        var notVerbs = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var file in Directory.GetFiles(shell, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            var loose = Regex.Matches(text, "\"(--[a-z][a-z-]*)\"").Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

            foreach (Match literal in Regex.Matches(text, "\"einzel ([a-z][a-z-]*(?: [^\"]*)?)\""))
            {
                // An interpolated hole is one word: a path, a name - or, named `flag`, a flag.
                // One that follows a flag with no space between brings its own separator.
                var spaced = Regex.Replace(literal.Groups[1].Value, @"(--[a-z][a-z-]*)\{", "$1 {");
                var words = Regex.Replace(spaced, @"\{(?!flag\})[^}]*\}", "x").Split(' ', StringSplitOptions.RemoveEmptyEntries);

                if (!VerbFlags.ByVerb.ContainsKey(words[0]) && VerbFlags.Family(words[0]) is null)
                {
                    notVerbs.Add(words[0]);
                    continue;
                }

                var lines = words.Contains("{flag}")
                    ? loose.Select(f => words.Select(w => w == "{flag}" ? f : w).ToArray()).ToList()
                    : [words];

                Assert.NotEmpty(lines);

                foreach (var line in lines)
                {
                    read++;
                    flagged += line.Count(w => w.StartsWith("--", StringComparison.Ordinal));

                    if (Program.CommandLineProblem(line) is { } problem)
                    {
                        refused.Add($"{Path.GetFileName(file)}: einzel {string.Join(' ', line)}: {problem.Constraint}");
                    }
                }
            }
        }

        output.WriteLine($"{read} journaled command lines, {flagged} flags");

        Assert.True(read >= 12, $"only {read} journaled command lines were read off the shell");
        Assert.True(flagged >= 3, $"only {flagged} flags were found on them");
        Assert.True(refused.Count == 0, "the shell journals command lines the CLI refuses:\n" + string.Join("\n", refused));

        // Every journaled line names a verb the CLI has. `einzel undo` was journaled and was
        // no verb; undo is now recorded as the --set that reverses it.
        Assert.Empty(notVerbs);
        Assert.Equal("/args/--progres", Program.CommandLineProblem(["run", "x", "--progres", "5"])?.Path);
    }

    /// <summary>An unknown command says which was meant where one is close.</summary>
    [Fact]
    public void AnUnknownCommandNamesTheNearest()
    {
        var (code, _, stderr) = Cli("rnu", "m.json");

        Assert.Equal(1, code);
        Assert.Contains("unknown command 'rnu' (did you mean 'run'?)", stderr, StringComparison.Ordinal);

        (_, _, stderr) = Cli("bogus");

        Assert.Contains("unknown command 'bogus'\n", stderr.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>einzel --version</c> and <c>einzel --help</c> refuse a word after them they do not
    /// read, where they answered and dropped it; <c>--json</c> is the one they accept.
    /// </summary>
    [Theory]
    [InlineData("--version", "--zzz")]
    [InlineData("--version", "run")]
    [InlineData("--help", "--zzz")]
    [InlineData("-h", "--zzz")]
    [InlineData("help", "--vtu")]
    [InlineData("--help", "rnu")]
    public void TheTopLevelHelpAndVersionRefuseAWordTheyDoNotRead(string first, string extra)
    {
        var (code, stdout, stderr) = Cli(first, extra);

        Assert.Equal((int)ExitCode.ValidationFailure, code);
        Assert.Contains(extra, stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("usage: einzel <command>", stdout, StringComparison.Ordinal);

        (code, stdout, _) = Cli(first, extra, "--json");

        Assert.Equal((int)ExitCode.ValidationFailure, code);
        using var document = JsonDocument.Parse(stdout);
        Assert.Equal(ErrorCodes.SchemaInvalid, document.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());

        // The control: the word alone, or with --json, is still answered.
        Assert.Equal(0, Cli(first).ExitCode);
        Assert.Equal(0, Cli(first, "--json").ExitCode);
    }

    /// <summary><c>einzel help run</c> is <c>einzel run --help</c>, where it was the top-level help.</summary>
    [Theory]
    [InlineData("help")]
    [InlineData("--help")]
    [InlineData("-h")]
    public void HelpBeforeAVerbIsThatVerbsHelp(string first)
    {
        var (code, stdout, _) = Cli(first, "run");

        Assert.Equal(0, code);
        Assert.Equal(Cli("run", "--help").Stdout, stdout);

        (code, stdout, _) = Cli(first, "render", "still");

        Assert.Equal(0, code);
        Assert.Equal(Cli("render", "still", "--help").Stdout, stdout);
    }

    /// <summary>
    /// <c>-h</c> after a verb is that verb's help, as it is in front of one: it was read as an
    /// argument, so <c>einzel init -h</c> made a project in a folder called <c>-h</c> and
    /// <c>einzel test -h</c> took it as the project to test.
    /// </summary>
    [Fact]
    public void ShortHelpAfterAVerbIsThatVerbsHelp()
    {
        var walked = 0;

        foreach (var key in VerbFlags.ByVerb.Keys)
        {
            var words = key.Split(' ');
            var (code, stdout, stderr) = Cli([.. words, "-h"]);

            Assert.True(code == 0, $"einzel {key} -h exited {code}: {stderr}");
            Assert.Equal(Cli([.. words, "--help"]).Stdout, stdout);
            Assert.Null(Program.CommandLineProblem([.. words, "-h"]));
            walked++;
        }

        Assert.True(walked >= 35, $"only {walked} verbs were asked for -h");

        var root = Path.Combine(Path.GetTempPath(), "einzel-help", Guid.NewGuid().ToString("N"));
        var previous = Environment.CurrentDirectory;

        try
        {
            Directory.CreateDirectory(root);
            Environment.CurrentDirectory = root;

            Assert.Equal(0, Cli("init", "-h").ExitCode);
            Assert.False(Directory.Exists(Path.Combine(root, "-h")), "einzel init -h made a project called -h");
            Assert.Empty(Directory.GetFileSystemEntries(root));
        }
        finally
        {
            Environment.CurrentDirectory = previous;
            Directory.Delete(root, recursive: true);
        }

        // The control: -h as a flag's value is that value, not a request for help.
        Assert.Equal("/args/--zzz", Program.CommandLineProblem(["report", "--out", "-h", "--zzz"])?.Path);
    }

    /// <summary>
    /// A request for help is held to what it is itself: <c>--help</c> given a value or given
    /// twice, and a sub-verb the verb does not have, are refused as they are on any flag; the
    /// rest of the line is not read.
    /// </summary>
    [Theory]
    [InlineData("/args/--help", "run", "m.json", "--help=no")]
    [InlineData("/args/--help", "run", "m.json", "--help=--vtuu")]
    [InlineData("/args/--help", "run", "m.json", "--help", "--help")]
    [InlineData("/args/0", "ext", "bogus", "--help")]
    [InlineData("/args/0", "agents", "bogus", "--help")]
    [InlineData("/args/1", "help", "ext", "bogus")]
    [InlineData("/args/0", "ext", "-h", "bogus")]
    [InlineData("/args/--help", "help", "run", "--help=no")]
    [InlineData("/args/--help", "help", "run", "--help")]
    [InlineData("/args/--help", "--help", "run", "--help", "--help")]
    [InlineData("/args/--help", "-h", "-h")]
    [InlineData("/args/--json", "run", "--help", "--json=false")]
    [InlineData("/args/--json", "run", "--help", "--json", "--json")]
    [InlineData("/args/--json", "help", "run", "--json=false")]
    [InlineData("/args/--json", "--version", "--json", "--json")]
    [InlineData("/args/--json", "--help", "--json", "--json")]
    [InlineData("/args/--json", "--version", "--json=false")]
    public void AHelpRequestIsHeldToItself(string path, params string[] args)
    {
        var (code, stdout, stderr) = Cli([.. args, "--json"]);

        Assert.True(code == (int)ExitCode.ValidationFailure, $"einzel {string.Join(' ', args)} exited {code}: {stdout}");
        Assert.DoesNotContain("flags ", stdout, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(stdout);
        Assert.Equal(path, document.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
        Assert.NotEmpty(stderr);

        // The controls: --help=true is --help, as --json=true is --json, and a sub-verb the verb
        // has is answered.
        Assert.Equal(0, Cli("run", "m.json", "--help=true").ExitCode);
        Assert.Equal(0, Cli("ext", "list", "--help").ExitCode);
        Assert.Equal(0, Cli("help", "ext", "list").ExitCode);
        Assert.Equal(0, Cli("run", "--help", "--json=true").ExitCode);
        Assert.Equal(0, Cli("--version", "--json=true").ExitCode);
    }

    /// <summary>
    /// <c>--json=false</c> on a request for help or the version is refused, as on any verb that
    /// runs: the help paths asked whether --json was there, true for any value, and wrote JSON.
    /// </summary>
    [Theory]
    [InlineData("run", "--help", "--json=false")]
    [InlineData("help", "run", "--json=false")]
    [InlineData("--help", "--json=no")]
    public void AHelpRequestRefusesAJsonSwitchGivenAValue(params string[] args)
    {
        var (code, _, stderr) = Cli(args);

        Assert.Equal((int)ExitCode.ValidationFailure, code);
        Assert.Contains("at /args/--json: --json is a switch and takes no value", stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>-h</c> before a sub-verb is read as <c>--help</c> is: <c>ext -h list</c> is list's help,
    /// where the sub-verb scan stopped at the single dash and answered with every ext action.
    /// </summary>
    [Fact]
    public void ShortHelpBeforeASubVerbIsThatSubVerbsHelp()
    {
        Assert.Equal("list", VerbFlags.SubVerb(["ext", "-h", "list"]));
        Assert.Equal(Cli("ext", "list", "--help").Stdout, Cli("ext", "-h", "list").Stdout);
        Assert.Equal(Cli("render", "still", "--help").Stdout, Cli("render", "-h", "still").Stdout);

        // The control: -h as a flag's value is that value, and the sub-verb after it is still found.
        Assert.Equal("list", VerbFlags.SubVerb(["ext", "--project", "-h", "list"]));
    }

    /// <summary>
    /// A word <c>einzel --version</c> or <c>einzel help</c> refuses is located at its own place
    /// on the line, wherever <c>--json</c> stands.
    /// </summary>
    [Theory]
    [InlineData("/args/2", "--version", "--json", "zzz")]
    [InlineData("/args/2", "help", "--json", "rnu")]
    [InlineData("/args/1", "help", "rnu", "--json")]
    [InlineData("/args/--zzz", "--help", "--json", "--zzz")]
    public void ATopLevelRefusalIsLocatedAtItsWord(string path, params string[] args)
    {
        var (code, stdout, _) = Cli(args);

        Assert.Equal((int)ExitCode.ValidationFailure, code);

        using var document = JsonDocument.Parse(stdout);
        Assert.Equal(path, document.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    /// <summary>
    /// <c>einzel --version --json</c> and <c>einzel --help --json</c> write JSON (CLI-1): the
    /// version, and every verb's help from the registry.
    /// </summary>
    [Fact]
    public void TheTopLevelHelpAndVersionWriteJsonUnderJson()
    {
        var (code, stdout, _) = Cli("--version", "--json");

        Assert.Equal(0, code);
        using (var version = JsonDocument.Parse(stdout))
        {
            Assert.Equal(Cli("--version").Stdout.Trim(), version.RootElement.GetProperty("version").GetString());
        }

        (code, stdout, _) = Cli("--help", "--json");

        Assert.Equal(0, code);
        using var help = JsonDocument.Parse(stdout);
        var verbs = help.RootElement.GetProperty("verbs").EnumerateArray().Select(v => v.GetProperty("verb").GetString()).ToList();

        Assert.Equal(VerbFlags.ByVerb.Keys.Order(StringComparer.Ordinal), verbs);
    }

    /// <summary>
    /// A flag that every verb reads, written in front of the verb, is refused naming where it
    /// goes - and under <c>--json</c> as JSON, which it asked for - where it was called an
    /// unknown command with nothing on stdout.
    /// </summary>
    [Theory]
    [InlineData("--json", "--help")]
    [InlineData("--json", "run", "m.json")]
    [InlineData("--json=true")]
    public void AGlobalFlagBeforeTheVerbIsRefusedAsJson(params string[] args)
    {
        var (code, stdout, stderr) = Cli(args);

        Assert.Equal((int)ExitCode.ValidationFailure, code);
        Assert.DoesNotContain("unknown command", stderr, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(stdout);
        var error = document.RootElement.GetProperty("errors")[0];

        Assert.Equal("/args/0", error.GetProperty("path").GetString());
        Assert.Contains("after the command", error.GetProperty("suggestion").GetString(), StringComparison.Ordinal);
    }
}
