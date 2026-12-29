using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

namespace Einzel.Commands;

/// <summary>The formulas and settings of a model document, as an edit reads and writes them.</summary>
internal static class ModelFormulas
{
    /// <summary>A name for a setting that nothing in the document has.</summary>
    internal static string Unused(JsonObject root, string wanted)
    {
        var name = wanted;

        // An index bound by a repeat would shadow a setting of the same name.
        for (var n = 2; Parameters(root).ContainsKey(name) || Within(root, name) > 0 || Bound(root).Contains(name, StringComparer.Ordinal); n++)
        {
            name = wanted + n.ToString(CultureInfo.InvariantCulture);
        }

        return name;
    }

    private static IEnumerable<string> Bound(JsonObject root) =>
        Walk(root).Where(n => n.Key == "index").Select(n => (string?)n.Value).OfType<string>().Append("index");

    /// <summary>A name as the start of a setting's: letters and digits, the words run together.</summary>
    /// <param name="name">The name.</param>
    /// <param name="otherwise">What goes before one that starts with something other than a letter.</param>
    internal static string StemOf(string name, string otherwise = "plane")
    {
        var words = new string([.. name.Select(c => char.IsLetterOrDigit(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var stem = string.Concat(words.Select((w, i) => i == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));

        return stem.Length == 0 || !char.IsLetter(stem[0]) ? otherwise + stem : stem;
    }

    /// <summary>Whether a phase of the sequence sets or ramps a setting.</summary>
    internal static bool SetByAPhase(JsonObject root, string setting) =>
        Walk(root).Any(n => n.Key is "set" or "ramp" && n.Value is JsonObject values && values.ContainsKey(setting));

    /// <summary>A document's settings, made where it has none.</summary>
    internal static JsonObject Parameters(JsonObject root)
    {
        if (root["parameters"] is not JsonObject declared)
        {
            declared = [];
            root["parameters"] = declared;
        }

        return declared;
    }

    /// <summary>A formula with a setting added to it, or taken from it where the way is less than zero.</summary>
    /// <remarks>
    /// A zero written by itself stands for a length, and inside a sum it is a plain number that no length can be added to.
    /// </remarks>
    internal static string With(string formula, int way, string setting) => ExpressionEvaluator.IsZero(formula)
        ? (way > 0 ? string.Empty : "-") + setting
        : $"({formula}) {(way > 0 ? "+" : "-")} {setting}";

    internal static JsonObject Setting(double value, string unit, string about) =>
        new() { ["value"] = Tidy(value), ["unit"] = unit, ["description"] = about };

    internal static int Within(JsonNode node, string setting) => Expressions(node).Sum(e => Count(e, setting));

    internal static bool Refers(JsonNode node, string setting) => Within(node, setting) > 0;

    internal static int Count(string expression, string setting)
    {
        var count = 0;
        Words(expression, w => { count += w == setting ? 1 : 0; return w; });
        return count;
    }

    // A scalar's expression is a string and a vector's is a list of them.
    internal static IEnumerable<string> Expressions(JsonNode node) =>
        Walk(node).Where(n => n.Key == "expression").SelectMany(n => n.Value switch
        {
            JsonArray several => several.Select(v => v?.ToString() ?? string.Empty),
            { } one => [one.ToString()],
            _ => [],
        });

    internal static IEnumerable<(string Key, JsonNode? Value)> Walk(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject members:
                foreach (var (key, value) in members)
                {
                    yield return (key, value);

                    foreach (var below in Walk(value))
                    {
                        yield return below;
                    }
                }

                break;

            case JsonArray items:
                foreach (var below in items.SelectMany(Walk))
                {
                    yield return below;
                }

                break;
        }
    }

    // An expression with each word replaced, a word being what the evaluator reads as one.
    internal static string Words(string expression, Func<string, string> replace)
    {
        var text = new System.Text.StringBuilder(expression.Length);

        for (var i = 0; i < expression.Length;)
        {
            if (!char.IsLetter(expression[i]) && expression[i] != '_')
            {
                // A number's exponent is not a word: 1e3.
                var digits = char.IsAsciiDigit(expression[i]);
                text.Append(expression[i++]);

                while (digits && i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] == '.'))
                {
                    text.Append(expression[i++]);
                }

                continue;
            }

            var start = i;

            while (i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] == '_'))
            {
                i++;
            }

            text.Append(replace(expression[start..i]));
        }

        return text.ToString();
    }

    // Twelve digits: 0.1 and 0.2 make 0.3 in the document rather than 0.30000000000000004, and
    // nothing a person or a mesh can tell apart is lost.
    internal static double Tidy(double value) =>
        double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    internal static string Said(double mm) => string.Create(CultureInfo.InvariantCulture, $"{mm:G6}");
}
