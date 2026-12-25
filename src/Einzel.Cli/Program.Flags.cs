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
