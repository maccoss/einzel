using Einzel.Core.Model;
using System.Text;

namespace Einzel.Cli;

/// <summary>One flag in a verb's help.</summary>
/// <param name="Flag">The flag as typed, dashes included.</param>
/// <param name="Value">
/// Whether it takes a value: <c>none</c> for a switch, <c>required</c>, or <c>optional</c> where
/// the flag alone means its default.
/// </param>
/// <param name="Repeatable">Whether it may be given more than once.</param>
public sealed record VerbHelpFlag(string Flag, string Value, bool Repeatable);

/// <summary>One verb's help: what it is typed as, and every flag it reads.</summary>
/// <param name="Verb">The verb, with its sub-verb where it has one.</param>
/// <param name="Usage">Its lines from <c>einzel --help</c>, the first being what is typed.</param>
/// <param name="Flags">Every flag it reads, in order. Any other is refused.</param>
public sealed record VerbHelpEntry(string Verb, IReadOnlyList<string> Usage, IReadOnlyList<VerbHelpFlag> Flags);

/// <summary>
/// What <c>einzel &lt;verb&gt; --help</c> answers: the verb's lines from the top-level help and
/// the flags it reads, taken from the registry the command line is checked against.
/// </summary>
/// <remarks>
/// <para>
/// <b>Generated from <see cref="VerbFlags.ByVerb"/>, so the flags a verb is said to read are the
/// flags it is allowed to be given.</b> A flag added to the registry is in the help the same
/// day, and one that is not there cannot be listed: the list is the registry's own. The hand-
/// written lines above it come from the top-level help, and
/// <c>UnknownFlagTests.TheTopLevelHelpNamesOnlyFlagsItsVerbsRead</c> holds every flag written on
/// them to the same registry.
/// </para>
/// <para>
/// What it does not carry is a sentence per flag: the registry says which flags a verb reads
/// and whether each takes a value, and nothing about what they mean. <c>docs/cli.md</c> does.
/// </para>
/// </remarks>
/// <param name="Verbs">
/// One entry for a verb; one per sub-verb for a verb that has them and was named with none
/// (<c>einzel render --help</c>).
/// </param>
public sealed record VerbHelp(IReadOnlyList<VerbHelpEntry> Verbs)
{
    /// <summary>The help for the verb a command line names, or null where it names none this knows.</summary>
    /// <param name="args">The raw arguments, verb first.</param>
    /// <param name="usage">The top-level help text, whose lines for the verb are quoted.</param>
    /// <returns>The help, or null for an unknown verb, which is refused as one.</returns>
    public static VerbHelp? For(IReadOnlyList<string> args, string usage)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(usage);

        if (args.Count == 0)
        {
            return null;
        }

        var verb = args[0];
        var found = VerbFlags.For(args);

        // A verb with sub-verbs, named with none or with one it does not have: every sub-verb,
        // so `render --help` shows all four kinds where it showed the section's usage alone - and
        // the verb's own entry where it runs bare (`ext --project p` lists), whose flags are
        // accepted and so are listed.
        if (VerbFlags.Family(verb) is not null && (VerbFlags.SubVerb(args) is null || found is null))
        {
            var prefix = verb + " ";

            return new VerbHelp(
                [
                    .. VerbFlags.ByVerb
                        .Where(e => e.Key == verb || e.Key.StartsWith(prefix, StringComparison.Ordinal))
                        .OrderBy(e => e.Key, StringComparer.Ordinal)
                        .Select(e => Entry(e.Key, e.Value, usage)),
                ]);
        }

        return found is var (key, flags) ? new VerbHelp([Entry(key, flags, usage)]) : null;
    }

    /// <summary>Every command's help, in the registry's order: what <c>einzel --help --json</c> writes.</summary>
    /// <param name="usage">The top-level help text, whose lines for each verb are quoted.</param>
    /// <returns>One entry per verb and sub-verb the registry has.</returns>
    public static VerbHelp All(string usage)
    {
        ArgumentNullException.ThrowIfNull(usage);

        return new VerbHelp(
            [.. VerbFlags.ByVerb.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => Entry(e.Key, e.Value, usage))]);
    }

    /// <summary>The help as text, for a terminal.</summary>
    /// <returns>Each verb's usage lines and its flags.</returns>
    public string Text()
    {
        var text = new StringBuilder();

        foreach (var entry in Verbs)
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            if (entry.Usage.Count == 0)
            {
                text.Append("usage: einzel ").Append(entry.Verb).Append('\n');
            }

            for (var i = 0; i < entry.Usage.Count; i++)
            {
                // The top-level help sets what a line does beside what is typed, in a column;
                // here each has a line of its own.
                var line = entry.Usage[i];
                var gap = i == 0 ? line.IndexOf("  ", StringComparison.Ordinal) : -1;

                text.Append(i == 0 ? "usage: einzel " : "       ").Append(gap < 0 ? line : line[..gap]).Append('\n');

                if (gap >= 0)
                {
                    text.Append("       ").Append(line[gap..].Trim()).Append('\n');
                }
            }

            text.Append("flags ").Append(entry.Verb).Append(" reads:\n");

            foreach (var flag in entry.Flags)
            {
                text.Append("  ").Append(flag.Flag);
                text.Append(flag.Value switch { "required" => " <value>", "optional" => " [<value>]", _ => string.Empty });
                text.Append(flag.Repeatable ? "   (may be given more than once)" : string.Empty);
                text.Append('\n');
            }
        }

        text.Append("\nAny other flag is refused, and so is one of these given twice unless it says otherwise.\n");
        text.Append("'einzel --help' lists every command.\n");

        return text.ToString();
    }

    private static VerbHelpEntry Entry(string key, VerbFlags flags, string usage) =>
        new(
            key,
            Lines(key, usage),
            [
                .. flags.Read.Select(f => new VerbHelpFlag(
                    "--" + f,
                    flags.Optional.Contains(f) ? "optional" : flags.Values.Contains(f) ? "required" : "none",
                    flags.Repeatable.Contains(f))),
            ]);

    /// <summary>
    /// A verb's lines in the top-level help: the line that begins with it and the indented lines
    /// under that one. A sub-verb with no line of its own (<c>ext test</c>) quotes its verb's.
    /// </summary>
    internal static IReadOnlyList<string> Lines(string key, string usage)
    {
        // The spelling the help lists; the other is kept working and not advertised.
        var listed = key == LegacySpelling.OptimizeVerb ? "optimize" : key;
        var lines = usage.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        foreach (var name in new[] { listed, listed.Split(' ')[0] })
        {
            var at = Array.FindIndex(lines, l => l.StartsWith("  " + name + " ", StringComparison.Ordinal) || l == "  " + name);

            if (at < 0)
            {
                continue;
            }

            var found = new List<string> { lines[at].Trim() };

            for (var i = at + 1; i < lines.Length && lines[i].StartsWith("        ", StringComparison.Ordinal); i++)
            {
                found.Add(lines[i].Trim());
            }

            return found;
        }

        return [];
    }
}
