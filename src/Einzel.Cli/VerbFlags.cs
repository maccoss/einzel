using Einzel.Core.Model;

namespace Einzel.Cli;

/// <summary>A flag whose value is a path: the only flags <see cref="CommandLine.PathValue"/> reads.</summary>
public enum PathOption
{
    /// <summary><c>--out</c>, a file to write.</summary>
    Out,

    /// <summary><c>--csv</c>, a table to write.</summary>
    Csv,

    /// <summary><c>--input</c>, a file to read.</summary>
    Input,

    /// <summary><c>--project</c>, the project folder.</summary>
    Project,

    /// <summary><c>--from-model</c>, a model to copy, or to try an extension on or make one for.</summary>
    FromModel,
}

/// <summary>The flags one verb reads, and how many positional arguments it takes.</summary>
/// <param name="Switches">Flags that take no value.</param>
/// <param name="Values">Flags that take a value.</param>
/// <param name="Refused">
/// Spellings the verb knows only to refuse with an explanation of its own - a bare
/// <c>--at</c> where <c>--at-mm</c> is meant - so they are neither unknown nor checked for a value
/// here.
/// </param>
/// <param name="Positionals">The most positional arguments the verb takes, its sub-verb included.</param>
/// <param name="Optional">
/// Flags that take a value which may be left off: bare, the flag means its default.
/// <c>--progress</c> is one - reporting is on unless turned off, so the flag alone asks for the
/// default interval, as it always did.
/// </param>
public sealed record VerbFlags(
    IReadOnlySet<string> Switches,
    IReadOnlySet<string> Values,
    IReadOnlySet<string> Refused,
    int Positionals,
    IReadOnlySet<string> Optional)
{
    /// <summary>
    /// The fewest positional arguments the verb needs, its sub-verb included: a model, a study, a
    /// name. Zero for a verb whose argument has a default (<c>test</c> reads the current folder).
    /// </summary>
    /// <remarks>
    /// Read by <c>Program.CommandLineProblem</c> under <c>--json</c>, where a verb given too few
    /// printed its usage to stderr and left an agent nothing on stdout to parse.
    /// </remarks>
    public int Required { get; init; }

    /// <summary>
    /// Flags that may be given more than once, each occurrence meaning "and also":
    /// <c>outline --set a=1 --set b=2</c>. Any other flag given twice is refused, because one of
    /// the two was going to be dropped without a word - <c>--project a --project b</c> ran in b.
    /// </summary>
    /// <remarks>
    /// <c>VerbFlagsTests</c> holds this to the flags the source reads through
    /// <see cref="CommandLine.Values"/>, the only reader that sees every occurrence.
    /// </remarks>
    public IReadOnlySet<string> Repeatable { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Every flag the verb reads, the global ones included and refused spellings left out, in order.</summary>
    public IReadOnlyList<string> Read =>
        [.. Switches.Concat(Values).Concat(Optional).Concat(Global).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Whether a flag never takes a value for this verb.</summary>
    /// <param name="flag">The flag, without its dashes.</param>
    /// <returns>True for the verb's switches and the global ones.</returns>
    public bool IsSwitch(string flag) => Switches.Contains(flag) || Global.Contains(flag);

    /// <summary>
    /// The flag this verb reads that a mistyped one most likely meant, or null where none is close.
    /// </summary>
    /// <param name="flag">The flag as typed, without its dashes.</param>
    /// <returns>The nearest flag the verb reads, without dashes, or null.</returns>
    /// <remarks>
    /// The same spelling in another case, then one that the typed flag begins or is begun by
    /// (<c>--output</c> for <c>--out</c>), then the fewest single-character slips - a letter
    /// added, dropped, changed, or two swapped. At most two slips, and at most one for a flag of
    /// three letters or fewer than six: <c>--vtuu</c> is <c>--vtu</c>, and <c>--to</c> is not
    /// <c>--at</c>. Ties go to the first in order, so the answer does not depend on a set's order.
    /// </remarks>
    public string? Nearest(string flag) => NearestOf(flag, Read);

    /// <summary>The word in a list that a mistyped one most likely meant, or null where none is close.</summary>
    /// <param name="typed">The word as typed.</param>
    /// <param name="known">The words it may have meant.</param>
    /// <returns>The nearest, or null.</returns>
    public static string? NearestOf(string typed, IEnumerable<string> known)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(known);

        var candidates = known.Order(StringComparer.Ordinal).ToList();

        if (typed.Length == 0)
        {
            return null;
        }

        if (candidates.FirstOrDefault(c => string.Equals(c, typed, StringComparison.OrdinalIgnoreCase)) is { } cased)
        {
            return cased;
        }

        string? best = null;
        var least = int.MaxValue;

        foreach (var candidate in candidates)
        {
            var slips = Slips(typed.ToUpperInvariant(), candidate.ToUpperInvariant());
            var allowed = Math.Max(typed.Length, candidate.Length) >= 6 ? 2 : 1;

            // Among equally near flags, the one the typed flag begins with or is the beginning
            // of: --height-mm-per-vv is one slip from --height-mm-per-v and from
            // --height-mm-per-ev, and it is the first with a letter held down.
            if (slips <= allowed && (slips < least || (slips == least && !Begins(typed, best!) && Begins(typed, candidate))))
            {
                best = candidate;
                least = slips;
            }
        }

        return best ?? candidates.FirstOrDefault(c => c.Length >= 3 && typed.Length >= 3 && Begins(typed, c));
    }

    private static bool Begins(string typed, string candidate) =>
        typed.StartsWith(candidate, StringComparison.OrdinalIgnoreCase) || candidate.StartsWith(typed, StringComparison.OrdinalIgnoreCase);

    // The optimal-string-alignment distance: insertions, deletions, substitutions, and a swap of
    // two neighbors, each counted once.
    private static int Slips(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];

        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }

    /// <summary>Whether the verb knows this flag at all.</summary>
    /// <param name="flag">The flag, without its dashes.</param>
    /// <returns>True for a switch, a flag that takes a value or may, a refused spelling, or a global flag.</returns>
    public bool Knows(string flag) =>
        Global.Contains(flag) || Switches.Contains(flag) || Values.Contains(flag) || Optional.Contains(flag) || Refused.Contains(flag);

    /// <summary>
    /// Flags every verb accepts: <c>--json</c> (CLI-1 - a verb with nothing to put in JSON still
    /// accepts it, so an agent need not special-case one). <c>--help</c> is not listed because it
    /// never reaches a verb: a command line asking for it is answered with the verb's help
    /// (<see cref="VerbHelp"/>), generated from this registry, and the verb does not run.
    /// </summary>
    public static readonly IReadOnlySet<string> Global = new HashSet<string>(StringComparer.Ordinal) { "json" };

    /// <summary>
    /// Every flag whose value is a path, and whether it names a file (true) or a folder (false), in
    /// the order a suggestion names them.
    /// </summary>
    /// <remarks>
    /// The one statement of which flags are paths, keyed by <see cref="PathOption"/>, so a path is
    /// read with <see cref="CommandLine.PathValue"/> and a flag that is not marked cannot be named
    /// there at all - it does not compile. A value of spaces is refused for these and no others,
    /// and a stray argument's suggestion names the first file flag a verb has.
    /// </remarks>
    public static readonly IReadOnlyList<(PathOption Key, string Flag, bool File)> Paths =
    [
        (PathOption.Out, "out", true),
        (PathOption.Csv, "csv", true),
        (PathOption.Input, "input", true),
        (PathOption.FromModel, "from-model", true),
        (PathOption.Project, "project", false),
    ];

    /// <summary>The path flags' names, for a lookup made once.</summary>
    public static readonly IReadOnlySet<string> PathNames = Paths.Select(p => p.Flag).ToHashSet(StringComparer.Ordinal);

    /// <summary>The flags that name a file, in the order a suggestion names them.</summary>
    public static readonly IReadOnlyList<string> FileNames = [.. Paths.Where(p => p.File).Select(p => p.Flag)];

    /// <summary>A path flag's name on the command line.</summary>
    /// <param name="key">The flag.</param>
    /// <returns>Its name, without dashes.</returns>
    public static string NameOf(PathOption key) => Paths.First(p => p.Key == key).Flag;

    /// <summary>Whether a flag's value is a path.</summary>
    /// <param name="flag">The flag, without its dashes.</param>
    /// <returns>True for a flag in <see cref="Paths"/>.</returns>
    public static bool IsPath(string flag) => PathNames.Contains(flag);

    /// <summary>The verbs that have sub-verbs.</summary>
    public static readonly IReadOnlySet<string> Families =
        new HashSet<string>(StringComparer.Ordinal) { "render", "ext", "agents", "electrode", "phase", "ion", "plane", "magnet", "source", "detector", "gas", "parameter" };

    /// <summary>
    /// Every verb's flags, keyed by the verb - or, where it has sub-verbs that read different
    /// flags, by the verb and the sub-verb (<c>render surface</c>, <c>ext test</c>,
    /// <c>agents setup</c>). One flag set for all of a verb's sub-verbs accepted
    /// <c>ext list --kind y</c> and <c>agents tasks --dry-run</c>, flags nothing read.
    /// </summary>
    /// <remarks>
    /// The one statement of which flags a verb reads. <c>VerbFlagsTests</c> reads each handler's
    /// source, through every helper it calls, and fails when a handler reads a flag this does not
    /// list or this lists a flag the handler does not read - so it cannot drift from the verbs.
    /// A flag a verb does not read is refused by name: it used to be accepted and ignored, which
    /// is how a mistyped <c>--no-scales</c> drew the scale anyway with exit 0.
    /// </remarks>
    public static readonly IReadOnlyDictionary<string, VerbFlags> ByVerb = new Dictionary<string, VerbFlags>(StringComparer.Ordinal)
    {
        ["init"] = Of(["dry-run"], ["vcs"], 1),
        ["new"] = Of(["dry-run"], ["from-example", "from-model", "from-template"], 1, required: 1),
        ["validate"] = Of([], [], 1, required: 1),
        ["outline"] = Of(["dry-run"], ["set"], 1, required: 1) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "set" } },
        ["electrode list"] = Of([], [], 2, required: 2),
        ["electrode add"] = Of(
            ["copy", "dry-run"], ["at-mm", "axis", "element", "file", "file-unit", "from-deg", "inner-mm", "length-mm", "name", "outer-mm", "radius-mm", "shape", "size-mm", "to-deg", "volts"], 2, required: 2),
        ["electrode copy"] = Of(["dry-run"], ["as", "by-mm", "element", "name"], 2, required: 2),
        ["electrode move"] = Of(["dry-run"], ["by-mm", "element", "name"], 2, required: 2),
        ["electrode resize"] = Of(["dry-run"], ["element", "face", "grow-deg", "grow-mm", "name"], 2, required: 2),
        ["electrode corner"] = Of(["add", "dry-run", "remove"], ["along", "by-mm", "corner", "element", "name"], 2, required: 2),
        ["electrode turn"] = Of(["dry-run"], ["about", "degrees", "element", "name"], 2, required: 2),
        ["electrode set"] = Of(["dry-run"], ["drive", "element", "name", "rf-mhz", "rf-volts", "volts"], 2, required: 2),
        ["electrode cut"] = Of(["dry-run"], ["at-mm", "element", "name", "radius-mm", "size-mm", "through"], 2, required: 2),
        ["electrode fill"] = Of(["dry-run"], ["element", "hole", "name"], 2, required: 2),
        ["electrode repeat"] = Of(["alternate", "dry-run"], ["by-mm", "count", "element", "name", "step-volts"], 2, required: 2),
        ["electrode rename"] = Of(["dry-run"], ["as", "element", "name"], 2, required: 2),
        ["electrode remove"] = Of(["dry-run"], ["element", "name"], 2, required: 2),
        ["ion add"] = Of(["dry-run"], ["charge", "mz", "name"], 2, required: 2),
        ["ion rename"] = Of(["dry-run"], ["ion", "name"], 2, required: 2),
        ["ion remove"] = Of(["dry-run"], ["ion"], 2, required: 2),
        ["plane add"] = Of(["dry-run"], ["at-mm", "facing", "name"], 2, required: 2),
        ["plane rename"] = Of(["dry-run"], ["name", "plane"], 2, required: 2),
        ["plane move"] = Of(["dry-run"], ["by-mm", "plane"], 2, required: 2),
        ["plane turn"] = Of(["dry-run"], ["facing", "plane"], 2, required: 2),
        ["plane remove"] = Of(["dry-run"], ["plane"], 2, required: 2),
        ["magnet add"] = Of(["dry-run"], ["from-mm", "tesla", "to-mm"], 2, required: 2),
        ["magnet move"] = Of(["dry-run"], ["by-mm", "magnet"], 2, required: 2),
        ["magnet resize"] = Of(["dry-run"], ["face", "grow-mm", "magnet"], 2, required: 2),
        ["magnet remove"] = Of(["dry-run"], ["magnet"], 2, required: 2),
        ["source list"] = Of([], [], 2, required: 2),
        ["source from"] = Of(["dry-run", "in-place"], ["file", "plane", "way"], 2, required: 2),
        ["source reset"] = Of(["dry-run"], [], 2, required: 2),
        ["source move"] = Of(["dry-run"], ["by-mm", "ion"], 2, required: 2),
        ["source turn"] = Of(["dry-run"], ["facing", "ion"], 2, required: 2),
        ["detector move"] = Of(["dry-run"], ["by-mm", "plane"], 2, required: 2),
        ["detector turn"] = Of(["dry-run"], ["facing", "plane"], 2, required: 2),
        ["detector size"] = Of(["dry-run", "no-edge"], ["radius-mm", "plane"], 2, required: 2),
        ["parameter add"] = Of(["dry-run"], ["about", "formula", "name", "unit", "value"], 2, required: 2),
        ["parameter tie"] = Of(["dry-run"], ["formula", "name"], 2, required: 2),
        ["parameter free"] = Of(["dry-run"], ["name", "value"], 2, required: 2),
        ["parameter remove"] = Of(["dry-run"], ["name"], 2, required: 2),
        ["gas flow"] = Of(["copy", "dry-run", "remove"], ["array", "file"], 2, required: 2),
        ["gas pressure"] = Of(["copy", "dry-run", "remove"], ["array", "file", "unit"], 2, required: 2),
        ["phase list"] = Of([], [], 2, required: 2),
        ["phase add"] = Of(["dry-run"], ["after", "before", "duration-us", "hold", "mode", "name", "ramp"], 2, required: 2) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "hold", "ramp" } },
        ["phase set"] = Of(["dry-run"], ["duration-us", "hold", "mode", "phase", "ramp", "rename"], 2, required: 2) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "hold", "ramp" } },
        ["phase remove"] = Of(["dry-run"], ["phase"], 2, required: 2),
        ["project"] = Of([], ["project"], 1),
        ["estimate"] = Of(["no-calibrate"], ["threshold", "snapshots", "project"], 1, required: 1),
        ["solve"] = Of([], [], 1, required: 1),
        ["probe"] = Of(["dry-run"], ["at-mm", "line-mm", "to-mm", "samples", "at-us", "csv", "of", "out"], 1, ["at", "line", "to"], required: 1),
        ["run"] = Of(["vtu"], ["project"], 1, optional: ["progress"], required: 1),
        ["sweep"] = Of(["dry-run", "normal", "start-from-solved"], ["draws", "figure", "ions", "project", "seed", "tolerance"], 1, required: 1) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "tolerance" } },
        ["optimize"] = Of(["dry-run"], ["also", "figure", "from", "ions", "look", "parameter", "project", "sense", "target", "to", "tries"], 1, required: 1) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "also" } },
        [LegacySpelling.OptimizeVerb] = Of(["dry-run"], ["also", "figure", "from", "ions", "look", "parameter", "project", "sense", "target", "to", "tries"], 1, required: 1) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "also" } },
        ["scan"] = Of(["dry-run", "log"], ["also", "figure", "from", "ions", "parameter", "points", "project", "to"], 1, required: 1) with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "also" } },
        ["boundary"] = Of(["dry-run"], ["figure", "from", "inside", "ions", "parameter", "project", "threshold", "to"], 1, required: 1),
        ["preview"] = Of([], [], 1, required: 1),
        ["test"] = Of([], ["project"], 1),
        ["expect"] = Of(["dry-run", "remove"], ["about", "figure", "project", "tolerance", "unit", "value"], 1, required: 1),
        ["verify"] = Of([], ["project"], 1),
        ["report"] = Of(["dry-run"], ["out", "project"], 1),
        ["export"] = Of(["composite", "dry-run", "mesh"], ["at-us", "box-mm", "out", "project", "step-mm"], 1, required: 1),
        ["compare"] = Of([], ["ions"], 1, required: 1),
        ["mesh"] = Of([], [], 1, required: 1),
        ["regime"] = Of([], ["samples"], 1, required: 1),
        ["schema"] = Of(["study", "units"], ["field"], 0),
        ["templates"] = Of([], [], 1),
        ["examples"] = Of([], [], 1),
        ["agents-md"] = Of(["dry-run"], ["project"], 1),
        ["agents"] = Of([], [], 0),
        ["agents tasks"] = Of([], [], 2, required: 1),
        ["agents setup"] = Of(["dry-run"], [], 3, required: 3),
        ["agents score"] = Of([], [], 3, required: 3),
        ["doctor"] = Of(["check-card"], ["project"], 1),
        ["ext"] = Of([], ["project"], 0),
        ["ext list"] = Of([], ["project"], 1, required: 1),
        ["ext test"] = Of([], ["from-model", "input", "project"], 2, required: 2),
        ["ext register"] = Of(["dry-run"], ["from-model", "kind", "project"], 2, required: 2),
        ["render section"] = Of(
            ["dry-run", "no-trajectory"],
            ["at-us", "caption", "equipotentials", "format", "offset-mm", "out", "plane", "project", "width-mm"],
            2,
            optional: ["progress"], required: 2),
        ["render still"] = Of(["dry-run", "no-scale", "see-through", "through-metal"], ["camera", "color-ions", "cut", "cut-color", "cut-keeps", "cut-lines", "cut-tilt", "height-px", "hide", "ion", "ions-at-us", "measure-mm", "offset-mm", "out", "project", "select-at-us", "select-ion", "view", "width-px"], 2, required: 2)
            with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "hide" } },
        ["render film"] = Of(["dry-run", "no-scale", "see-through", "through-metal"], ["camera", "color-ions", "cut", "cut-color", "cut-keeps", "cut-lines", "cut-tilt", "fps", "height-px", "hide", "ion", "measure-mm", "offset-mm", "out", "project", "select-ion", "speed", "view", "width-px"], 2, required: 2)
            with { Repeatable = new HashSet<string>(StringComparer.Ordinal) { "hide" } },
        ["render surface"] = Of(
            ["cycle-mean", "dry-run", "ions", "no-scale"],
            ["at-us", "box-mm", "camera", "color-ions", "csv", "height", "height-mm-per-ev", "height-mm-per-v", "height-px", "mesh-lines",
                "offset-mm", "out", "plane", "project", "relief", "samples", "view", "width-px"],
            2,
            ["offset", "box", "at", "height-mm"], required: 2),
        ["render plot"] = Of(["dry-run"], ["bins", "csv", "format", "of", "out", "project", "width-mm"], 2, required: 2),
        ["render animation"] = Of(["dry-run"], ["caption", "format", "fps", "out", "project", "width-mm"], 2, optional: ["progress"], required: 2),
    };

    /// <summary>The flags of the verb a command line names, or null where it names none this knows.</summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <returns>The verb's key and its flags, or null.</returns>
    public static (string Key, VerbFlags Flags)? For(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count == 0)
        {
            return null;
        }

        // A sub-verb reads its own flags: render's kinds, ext's and agents' actions. A verb
        // given a word that is none of its sub-verbs is left to its own usage, as it always was;
        // one given none at all is itself - `ext` alone lists, `agents` alone shows the tasks,
        // and `render` alone has no entry and prints what it takes.
        var sub = SubVerb(args);

        // An implicit section - `render --dry-run m.json`, a first word after the flags that is
        // no kind - reads the section's flags, with one positional fewer since no kind word is
        // there. It read none, so `render --dry-run m.json --widht-mm 80` drew the default width
        // with exit 0, and a stray second model was accepted.
        if (IsImplicitSection(args, sub))
        {
            var section = ByVerb["render section"];
            return ("render section", section with { Positionals = section.Positionals - 1, Required = section.Required - 1 });
        }

        var key = sub is not null ? args[0] + " " + sub : args[0];

        return ByVerb.TryGetValue(key, out var flags) ? (key, flags) : null;
    }

    /// <summary>
    /// The sub-verb a command line names where its verb has no such sub-verb, or null: what
    /// <c>ext bogus</c> and <c>agents bogus</c> name, and <c>render bogus</c> where the word comes
    /// first. A word after flags under <c>render</c> is the model of an implicit section, not this.
    /// </summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <returns>The word, or null.</returns>
    public static string? UnknownSubVerb(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var sub = SubVerb(args);

        return sub is null || ByVerb.ContainsKey(args[0] + " " + sub) || IsImplicitSection(args, sub) ? null : sub;
    }

    /// <summary>The sub-verbs a verb has, in order; empty for a verb with none.</summary>
    /// <param name="verb">The verb.</param>
    /// <returns>Each sub-verb's word.</returns>
    public static IReadOnlyList<string> SubVerbsOf(string verb)
    {
        ArgumentNullException.ThrowIfNull(verb);

        var prefix = verb + " ";
        return [.. ByVerb.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => k[prefix.Length..]).Order(StringComparer.Ordinal)];
    }

    // Render's own rule (Program.Render): a first word that is no kind, found after flags, is the
    // model of an implicit section; the same word in first place is an unknown kind.
    private static bool IsImplicitSection(IReadOnlyList<string> args, string? sub) =>
        args[0] == "render" && sub is not null && !ByVerb.ContainsKey("render " + sub) && args[1].StartsWith('-');

    /// <summary>The sub-verb a command line names, for a verb that has them.</summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <returns>
    /// For a verb in <see cref="Families"/>, the first argument that is neither a flag
    /// nor the value of one; null for any other verb, or where there is none.
    /// </returns>
    /// <remarks>
    /// The first word after the verb, flags and their values skipped - not the word in second
    /// place. Reading the second place made <c>einzel ext --json list</c> the bare <c>ext</c>,
    /// whose registry entry takes no positional, so <c>list</c> was refused as a stray argument,
    /// where it had always worked. A flag takes the next word as its value unless it is a switch
    /// in some sub-verb of this verb (or <c>--json</c>, <c>--help</c>), or is written
    /// <c>--flag=value</c> - the rule <see cref="CommandLine.Parse"/> applies once the sub-verb is
    /// known.
    /// </remarks>
    public static string? SubVerb(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count < 2 || !Families.Contains(args[0]))
        {
            return null;
        }

        var (switches, optional) = Family(args[0])!.Value;

        for (var i = 1; i < args.Count; i++)
        {
            var argument = args[i];

            // `-h` is help, as the parser reads it, so it is skipped like --help: stopping at it
            // made `ext -h list` the whole family's help and `ext -h bogus` no refusal at all. A
            // -h that is a flag's value never gets here - the flag before it consumed it.
            if (argument == "-h")
            {
                continue;
            }

            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                // A single dash is not a flag here and never was a sub-verb: it is left to the
                // verb's usage, as `ext -x` always was.
                return argument.StartsWith('-') ? null : argument;
            }

            var name = argument[2..];

            if (name.Contains('=', StringComparison.Ordinal) || name is "json" or "help" || switches.Contains(name))
            {
                continue;
            }

            // A flag that takes a value consumes the next word, unless that word is a flag - or
            // the flag's value may be left off and the word does not parse as a number:
            // `render --progress section m.json` is a bare --progress before the kind. The
            // parser's rule (CommandNumber.Parses), so the two cannot read one line two ways.
            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                && (!optional.Contains(name) || CommandNumber.Parses(args[i + 1])))
            {
                i++;
            }
        }

        return null;
    }

    /// <summary>
    /// The switches and the flags whose value may be left off, across every sub-verb of a verb
    /// that has them: what a command line naming no sub-verb is read with.
    /// </summary>
    /// <param name="verb">The verb.</param>
    /// <returns>The two sets; null for a verb with no sub-verbs.</returns>
    /// <remarks>
    /// One statement for <see cref="SubVerb"/>, which skips flags by it, and for
    /// <see cref="CommandLine.Parse"/>, which reads an implicit section by it: the two read
    /// <c>render --dry-run m.json</c> differently before, and the parser took the model as the
    /// switch's value.
    /// </remarks>
    public static (IReadOnlySet<string> Switches, IReadOnlySet<string> Optional)? Family(string verb)
    {
        ArgumentNullException.ThrowIfNull(verb);

        if (!Families.Contains(verb))
        {
            return null;
        }

        var prefix = verb + " ";
        var members = ByVerb
            .Where(e => e.Key == verb || e.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(e => e.Value)
            .ToList();

        // A switch for the family only where no member reads it as taking a value: with the
        // sub-verb not yet known, skipping a flag as a switch when the sub-verb turns out to read
        // its value would find the value as the sub-verb, and Parse - which asks the sub-verb's
        // own table once it is known - would read the line another way. No such flag exists
        // today, and VerbFlagsTests fails if one is added; this keeps the two readings agreeing
        // if it ever is.
        var taking = members.SelectMany(f => f.Values.Concat(f.Optional)).ToHashSet(StringComparer.Ordinal);

        return (
            members.SelectMany(f => f.Switches).Where(s => !taking.Contains(s)).ToHashSet(StringComparer.Ordinal),
            members.SelectMany(f => f.Optional).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every flag any sub-verb of a verb reads, as one set: what a command line naming the verb
    /// and no sub-verb is checked against, so <c>render --zzz</c> is refused by name where no
    /// kind of render reads it.
    /// </summary>
    /// <param name="verb">The verb.</param>
    /// <returns>The union, taking any number of arguments; null for a verb with no sub-verbs.</returns>
    public static VerbFlags? Union(string verb)
    {
        ArgumentNullException.ThrowIfNull(verb);

        if (Family(verb) is null)
        {
            return null;
        }

        var prefix = verb + " ";
        var members = ByVerb.Where(e => e.Key == verb || e.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(e => e.Value).ToList();

        return new VerbFlags(
            members.SelectMany(f => f.Switches).ToHashSet(StringComparer.Ordinal),
            members.SelectMany(f => f.Values).ToHashSet(StringComparer.Ordinal),
            members.SelectMany(f => f.Refused).ToHashSet(StringComparer.Ordinal),
            int.MaxValue,
            members.SelectMany(f => f.Optional).ToHashSet(StringComparer.Ordinal))
        {
            Repeatable = members.SelectMany(f => f.Repeatable).ToHashSet(StringComparer.Ordinal),
        };
    }

    private static VerbFlags Of(
        string[] switches, string[] values, int positionals, string[]? refused = null, string[]? optional = null, int required = 0) =>
        new(
            new HashSet<string>(switches, StringComparer.Ordinal),
            new HashSet<string>(values, StringComparer.Ordinal),
            new HashSet<string>(refused ?? [], StringComparer.Ordinal),
            positionals,
            new HashSet<string>(optional ?? [], StringComparer.Ordinal))
        {
            Required = required,
        };
}
