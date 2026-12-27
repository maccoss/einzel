using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>What a change to a model's own settings would do, or did.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Action">add, tie, free or remove.</param>
/// <param name="Name">The setting.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed, a line each.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record ParameterEditOutcome(
    string ModelPath, string Action, string Name, bool Applied, IReadOnlyList<string> Changed, IReadOnlyList<EinzelError> Errors);

/// <summary>
/// Adds, ties, frees and removes a model's parameters: <c>einzel parameter</c>, and a formula typed in the window's settings.
/// </summary>
/// <remarks>
/// <para>
/// A parameter holds a number or a formula over the others, and which of the two is what only the file could change. Two
/// tubes to be kept at one voltage are one setting and a formula, and without this they are two numbers somebody has to
/// remember to change together.
/// </para>
/// <para>
/// A parameter's number is <c>einzel outline --set</c>, which still refuses one worked out by a formula: a value typed over a
/// formula by mistake would untie it without a word. A change that would leave a valid model invalid is not applied.
/// </para>
/// </remarks>
public static class ParameterCommand
{
    /// <summary>Adds a parameter holding a number or a formula.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">What to call it: letters, digits and underscores, a letter first.</param>
    /// <param name="unit">Its unit, <c>1</c> for a plain number.</param>
    /// <param name="value">Its value in that unit, or null where it is worked out.</param>
    /// <param name="formula">What works it out, or null where it is a number.</param>
    /// <param name="about">What it means, or null.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, ParameterEditOutcome Outcome) Add(
        string modelPath, string name, string unit, double? value, string? formula = null, string? about = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(unit);

        var edit = new Editing(modelPath);

        edit.MayBeCalled(name);

        if (!UnitRegistry.TryResolve(unit, out _))
        {
            throw Refused("unit", $"'{unit}' is not a unit", "'einzel schema --units' lists them, and 1 is a plain number's");
        }

        if (value is null == formula is null)
        {
            throw Refused("value", "a setting holds a number or a formula, and one of the two is needed", "give --value or --formula");
        }

        if (value is { } given && !double.IsFinite(given))
        {
            throw Refused("value", "a setting's value is a finite number", "give one that is");
        }

        var made = new JsonObject();

        if (formula is null)
        {
            made["value"] = value;
        }
        else
        {
            made["expression"] = Formula(formula);
        }

        made["unit"] = unit;

        if (!string.IsNullOrWhiteSpace(about))
        {
            made["description"] = about.Trim();
        }

        edit.Parameters[name] = made;
        edit.Say($"added {name}, " + (formula is null
            ? string.Create(CultureInfo.InvariantCulture, $"{value:G6}") + (unit == "1" ? string.Empty : " " + unit)
            : "worked out as " + Formula(formula)));

        return edit.Finish("add", name);
    }

    /// <summary>Has a parameter worked out from others, whatever it held before.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="formula">What works it out, with or without an equals sign in front.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such parameter, or the formula is empty.</exception>
    public static (string Text, ParameterEditOutcome Outcome) Tie(string modelPath, string name, string formula)
    {
        ArgumentNullException.ThrowIfNull(formula);

        var edit = new Editing(modelPath);
        var parameter = edit.Find(name);

        if (edit.PhaseHolding(name) is { } phase)
        {
            throw Refused(
                "name",
                $"{phase} gives '{name}' a value of its own, and a setting worked out from others has none to give",
                $"have the phase change a setting the formula is over, or take it out of the phase first with 'einzel phase set --hold {name}=none' or --ramp");
        }

        parameter.Remove("value");
        parameter["expression"] = Formula(formula);
        edit.Say($"{name} is worked out as {Formula(formula)}");

        return edit.Finish("tie", name);
    }

    /// <summary>Has a parameter hold a number in place of its formula.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The number, in its own unit, or null for what the formula comes to.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such parameter, or it holds a number already.</exception>
    public static (string Text, ParameterEditOutcome Outcome) Free(string modelPath, string name, double? value = null)
    {
        var edit = new Editing(modelPath);
        var parameter = edit.Find(name);

        if (parameter["expression"] is null)
        {
            throw Refused("name", $"'{name}' holds a number already", "'einzel outline --set' gives it another");
        }

        if ((value ?? edit.ComesTo(name)) is not { } number || !double.IsFinite(number))
        {
            throw Refused("value", $"what '{name}' comes to cannot be worked out, or is not a number", "say what it is to hold with --value");
        }

        parameter.Remove("expression");
        parameter["value"] = number;
        edit.Say(string.Create(CultureInfo.InvariantCulture, $"{name} is {number:G6}, and no longer worked out"));

        return edit.Finish("free", name);
    }

    /// <summary>Removes a parameter nothing uses.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such parameter, or something is worked out from it.</exception>
    public static (string Text, ParameterEditOutcome Outcome) Remove(string modelPath, string name)
    {
        var edit = new Editing(modelPath);

        edit.Find(name);

        if (edit.Used.Contains(name))
        {
            throw Refused("name", $"'{name}' is in use: {edit.UserOf(name)}", "change what uses it first");
        }

        edit.Parameters.Remove(name);
        edit.Say($"removed {name}");

        return edit.Finish("remove", name);
    }

    /// <summary>What a setting described in a few words is called in a model: <c>tubeGap</c> for "tube gap".</summary>
    /// <param name="words">The words.</param>
    /// <returns>Them run together, each but the first with a capital. Empty where there is no letter or digit in them.</returns>
    public static string NameFrom(string words)
    {
        ArgumentNullException.ThrowIfNull(words);

        var parts = new string([.. words.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return string.Concat(parts.Select((w, i) => (i == 0 ? char.ToLowerInvariant(w[0]) : char.ToUpperInvariant(w[0])) + w[1..]));
    }

    /// <summary>The one edit of this command that takes one document to another.</summary>
    /// <param name="before">The document as it was.</param>
    /// <param name="after">As it became.</param>
    /// <returns>What <c>einzel parameter</c> is to be given after the model's path, a flag and its value by turns, or null where no one edit does it.</returns>
    /// <remarks>
    /// Undoing one of these edits is another of them, and a list of commands that leaves it out cannot be run to the same model.
    /// What is returned has been carried out on the first document and compared with the second.
    /// </remarks>
    public static (string Action, IReadOnlyList<string> Arguments)? Between(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        JsonObject was;
        JsonObject now;

        try
        {
            was = JsonNode.Parse(ModelJson.Write(ModelJson.Parse(before)))!.AsObject();
            now = JsonNode.Parse(ModelJson.Write(ModelJson.Parse(after)))!.AsObject();
        }
        catch (EinzelException)
        {
            return null;
        }

        var held = was["parameters"] as JsonObject ?? [];
        var holds = now["parameters"] as JsonObject ?? [];
        var moved = held.Select(p => p.Key).Union(holds.Select(p => p.Key)).Where(k => !JsonNode.DeepEquals(held[k], holds[k])).ToList();

        if (moved is not [var name] || (held[name] is not null && held[name] is not JsonObject) || (holds[name] is not null && holds[name] is not JsonObject))
        {
            return null;
        }

        var (old, made) = (held[name] as JsonObject, holds[name] as JsonObject);
        var (value, formula) = (made?["value"], (string?)made?["expression"]);
        var arguments = new List<string> { "--name", name };
        JsonObject? would = null;

        if (made is not null)
        {
            would = old?.DeepClone().AsObject() ?? new JsonObject { ["unit"] = made["unit"]?.DeepClone() };
            would.Remove("value");
            would.Remove("expression");

            if (old is null)
            {
                arguments.AddRange(["--unit", (string?)made["unit"] ?? "1"]);
            }

            if (formula is not null)
            {
                would["expression"] = formula;
                arguments.AddRange(["--formula", formula]);
            }
            else if (value is not null)
            {
                would["value"] = value.DeepClone();
                arguments.AddRange(["--value", value.GetValue<double>().ToString("R", CultureInfo.InvariantCulture)]);
            }

            if (old is null && (string?)made["description"] is { } about)
            {
                would["description"] = about;
                arguments.AddRange(["--about", about]);
            }
        }

        var parameters = held.DeepClone().AsObject();
        parameters.Remove(name);

        if (would is not null)
        {
            parameters[name] = would;
        }

        was["parameters"] = parameters;
        now["parameters"] = holds.DeepClone();

        return !JsonNode.DeepEquals(was, now) || old?["expression"] is null && made is not null && old is not null && formula is null
            ? null
            : (made is null ? "remove" : old is null ? "add" : formula is not null ? "tie" : "free", arguments);
    }

    /// <summary>The parameters something in a document is worked out from, or a phase sets.</summary>
    /// <param name="document">The document.</param>
    /// <returns>Their names, and any other name a formula has in it.</returns>
    public static IReadOnlySet<string> InUse(ModelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return UsedIn(JsonNode.Parse(ModelJson.Write(document))!);
    }

    private static HashSet<string> UsedIn(JsonNode root) => Walk(root, string.Empty)
        .SelectMany(n => n.Key switch
        {
            "expression" => Formulas(n.Value).SelectMany(ExpressionEvaluator.References),
            "set" or "ramp" when n.Value is JsonObject phase => phase.Select(p => p.Key),
            _ => [],
        })
        .ToHashSet(StringComparer.Ordinal);

    // A scalar's formula is a string and a vector's is a list of them.
    private static IEnumerable<string> Formulas(JsonNode? node) => node switch
    {
        JsonArray several => several.Select(v => v?.ToString() ?? string.Empty),
        { } one => [one.ToString()],
        null => [],
    };

    private static IEnumerable<(string Path, string Key, JsonNode? Value)> Walk(JsonNode? node, string path) => node switch
    {
        JsonObject holder => holder.SelectMany(p => Walk(p.Value, $"{path}/{p.Key}").Prepend(($"{path}/{p.Key}", p.Key, p.Value))),
        JsonArray list => list.SelectMany((v, i) => Walk(v, string.Create(CultureInfo.InvariantCulture, $"{path}/{i}"))),
        _ => [],
    };

    // A person used to a spreadsheet writes the equals sign, and the document does not.
    private static string Formula(string formula)
    {
        var text = formula.Trim().TrimStart('=').Trim();

        return text.Length > 0 ? text : throw Refused("formula", "a formula is needed", "for example --formula \"boreRadius * 2\"");
    }

    private static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = FlagPath.Of(flag),
        Constraint = constraint,
        Suggestion = suggestion,
    });

    private sealed class Editing
    {
        private readonly string _path;
        private readonly JsonObject _root;
        private readonly ModelValidation _before;
        private readonly List<string> _changed = [];

        public Editing(string modelPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

            _path = Path.GetFullPath(modelPath);

            var document = ModelJson.Parse(File.ReadAllText(_path));

            _before = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));
            _root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();
            Parameters = _root["parameters"] as JsonObject ?? [];
            Used = UsedIn(_root);
        }

        public JsonObject Parameters { get; }

        public HashSet<string> Used { get; }

        public void Say(string line) => _changed.Add(line);

        public JsonObject Find(string name)
        {
            ArgumentNullException.ThrowIfNull(name);

            return Parameters[name] as JsonObject ?? throw Refused(
                "name",
                ModelSettings.Is(name) ? $"'{name}' is a setting every model has, and only a model's own are worked out from others" : $"the model has no setting called '{name}'",
                Parameters.Count > 0 ? "it has " + string.Join(", ", Parameters.Select(p => p.Key)) : "add one with 'einzel parameter add'");
        }

        public void MayBeCalled(string name)
        {
            if (name.Length == 0 || !char.IsLetter(name[0]) || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
            {
                throw Refused("name", $"'{name}' cannot be used in a formula", "letters, digits and underscores, with a letter first, such as boreRadius");
            }

            if (Parameters.ContainsKey(name))
            {
                throw Refused("name", $"the model has a setting called '{name}' already", "give this one another name");
            }

            // An index counts a repeated electrode's copies, and a setting of the same name would be hidden by it.
            if (Walk(_root, string.Empty).Any(n => n.Key == "index" && n.Value is JsonValue index && index.TryGetValue(out string? counts) && counts == name))
            {
                throw Refused("name", $"'{name}' counts the copies of a repeated electrode", "give this one another name");
            }
        }

        /// <summary>What a parameter works out to in its own unit, without the last digits of the working.</summary>
        public double? ComesTo(string name) =>
            _before.Model is { } model && model.Parameters.Parameters.TryGetValue(name, out var resolved)
                && OutlineCommand.InDeclaredUnit(resolved.Value.SiValue, (string?)Parameters[name]?["unit"]) is { } value
                ? double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                : null;

        /// <summary>The first phase that holds or ramps a parameter, or null.</summary>
        public string? PhaseHolding(string name) => Walk(_root, string.Empty)
            .Where(n => n.Key is "set" or "ramp" && n.Value is JsonObject held && held.ContainsKey(name))
            .Select(n => (string?)n.Value!.Parent!["name"] is { Length: > 0 } called ? $"the phase '{called}'" : $"the phase at {n.Path[..n.Path.LastIndexOf('/')]}")
            .FirstOrDefault();

        /// <summary>Something that uses a parameter, as a person would look for it.</summary>
        public string UserOf(string name)
        {
            foreach (var (path, key, value) in Walk(_root, string.Empty))
            {
                if (key == "expression" && Formulas(value).Any(f => ExpressionEvaluator.References(f).Contains(name, StringComparer.Ordinal)))
                {
                    return path.StartsWith("/parameters/", StringComparison.Ordinal)
                        ? $"{path.Split('/')[2]} is worked out from it"
                        : $"{path[..^"/expression".Length]} is";
                }
            }

            return "a phase sets it";
        }

        public (string Text, ParameterEditOutcome Outcome) Finish(string action, string name)
        {
            _root["parameters"] = Parameters.Parent is null ? Parameters : Parameters.DeepClone();

            var document = ModelJson.Parse(_root.ToJsonString());
            var after = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));
            var applied = after.IsValid || !_before.IsValid;

            return (ModelJson.Write(document), new ParameterEditOutcome(_path, action, name, applied, applied ? _changed : [], [.. after.Errors.Select(Said)]));
        }

        // A length and a plain number cannot be added, and the number that was meant had a unit there was no way to write.
        private EinzelError Said(EinzelError error) =>
            !error.Path.StartsWith("/parameters/", StringComparison.Ordinal) ? error
            : error.Code == ErrorCodes.UnitsIncompatible
                ? error with { Suggestion = "a number in a formula has no unit; add a setting that holds it, with its unit, and use its name" }

            // The engine names those it had worked out by then, which is some of them.
            : error.Constraint.EndsWith("is not a declared parameter", StringComparison.Ordinal)
                ? error with { Suggestion = "the model has " + string.Join(", ", Parameters.Select(p => p.Key)) }
            : error;
    }
}
