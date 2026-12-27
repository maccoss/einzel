using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>A setting a phase changes.</summary>
/// <param name="Name">The parameter.</param>
/// <param name="Unit">The unit it is declared in, and both values are in.</param>
/// <param name="Holds">What the phase sets it to, or null where it starts at what the model gives it.</param>
/// <param name="RampsTo">What it has reached at the phase's end, or null where it holds.</param>
/// <param name="Starts">What it is as the phase starts, set or not.</param>
public sealed record PhaseSetting(string Name, string Unit, double? Holds, double? RampsTo, double? Starts);

/// <summary>One phase, as the document gives it.</summary>
/// <param name="Place">Which it is, from 1.</param>
/// <param name="Name">What it is called.</param>
/// <param name="DurationUs">How long it lasts, or null where the document does not say.</param>
/// <param name="Mode">How its ions are followed, or null for the model's own way.</param>
/// <param name="Settings">What it changes, by name.</param>
public sealed record DeclaredPhase(int Place, string Name, double? DurationUs, string? Mode, IReadOnlyList<PhaseSetting> Settings);

/// <summary>What <c>einzel phase list</c> found.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Phases">Its phases, in order; none where the instrument holds one state throughout.</param>
/// <param name="Settable">The settings a phase can change, each at what the model gives it: those that say what an electrode holds and not where it is.</param>
public sealed record PhaseListOutcome(string ModelPath, IReadOnlyList<DeclaredPhase> Phases, IReadOnlyList<PhaseSetting> Settable);

/// <summary>What a change to a phase would do, or did.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Action">add, set or remove.</param>
/// <param name="Name">The phase's name, after the change.</param>
/// <param name="Place">Which it is, from 1.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed, a line each.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record PhaseEditOutcome(
    string ModelPath, string Action, string Name, int Place, bool Applied, IReadOnlyList<string> Changed, IReadOnlyList<EinzelError> Errors);

/// <summary>What to change about a phase. Anything left null stays as it is.</summary>
public sealed record PhaseChange
{
    /// <summary>A new name.</summary>
    public string? Name { get; init; }

    /// <summary>How long it lasts, in microseconds.</summary>
    public double? DurationUs { get; init; }

    /// <summary>What it sets, each in the parameter's own unit; null for a value leaves that one to the model.</summary>
    public IReadOnlyList<(string Setting, double? Value)> Holds { get; init; } = [];

    /// <summary>What it ramps, and where each has got to at its end; null for a value holds it instead.</summary>
    public IReadOnlyList<(string Setting, double? Value)> Ramps { get; init; } = [];

    /// <summary>One of <see cref="PhaseCommand.Modes"/>.</summary>
    public string? Mode { get; init; }
}

/// <summary>Adds, changes and removes the phases an instrument is operated through: <c>einzel phase</c>, and the window's Sequence tab.</summary>
/// <remarks>
/// <para>
/// A phase sets parameters and not electrodes, so what is changed here is a duration and some values, and everything the
/// model derives from them follows. <see cref="SequenceCommand"/> says what that comes to, electrode by electrode.
/// </para>
/// <para>
/// <b>A phase added starts as the one before it ends.</b> The format gives a setting a phase does not name the value it has
/// outside the sequence, so an empty phase after a ramp would jump back to where the ramp began, which nobody asks for by
/// adding a phase.
/// </para>
/// <para>
/// A change that would leave a valid model invalid is not applied, as with an electrode.
/// </para>
/// </remarks>
public static class PhaseCommand
{
    /// <summary>The model's own way of following ions, which is what a phase that names none has.</summary>
    public const string ModelsOwn = "model";

    /// <summary>The ways a phase's ions can be followed.</summary>
    public static readonly IReadOnlyList<string> Modes = [ModelsOwn, "trajectory", "diffusion"];

    // What an electrode holds. Everything else about one is where it is.
    private static readonly string[] Held = ["potential", "driveAmplitude", "drivePhase", "taps"];

    /// <summary>Every phase a model declares.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>The phases, as written.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static PhaseListOutcome List(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var edit = new Editing(modelPath);

        return new PhaseListOutcome(edit.ModelPath, [.. Enumerable.Range(0, edit.Phases.Count).Select(edit.Declared)],
        [
            .. edit.Settable().Select(edit.Standing),
        ]);
    }

    /// <summary>Adds a phase.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="phase">What it is to be; its duration is needed.</param>
    /// <param name="after">The phase it follows, by name or by number from 1; null for the last.</param>
    /// <param name="before">The phase it goes before instead.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, PhaseEditOutcome Outcome) Add(string modelPath, PhaseChange phase, string? after = null, string? before = null)
    {
        ArgumentNullException.ThrowIfNull(phase);

        Require(phase.DurationUs is not null, "duration-us", "a phase lasts some time", "give it in microseconds");
        Require(after is null || before is null, "before", "a phase goes after one or before one", "give --after or --before");

        var edit = new Editing(modelPath);
        var at = before is not null ? edit.Find(before, "before") : after is not null ? edit.Find(after, "after") + 1 : edit.Phases.Count;

        edit.Insert(at, phase.Name);
        edit.Change(at, phase with { Name = null });

        return edit.Finish("add", at);
    }

    /// <summary>Changes a phase.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="phase">Which, by name or by number from 1.</param>
    /// <param name="change">What to change.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, PhaseEditOutcome Outcome) Set(string modelPath, string phase, PhaseChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var edit = new Editing(modelPath);
        var at = edit.Find(phase, "phase");

        edit.Change(at, change);

        return edit.Finish("set", at);
    }

    /// <summary>Removes a phase. A model whose last one goes holds one state throughout.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="phase">Which, by name or by number from 1.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such phase.</exception>
    public static (string Text, PhaseEditOutcome Outcome) Remove(string modelPath, string phase)
    {
        var edit = new Editing(modelPath);
        var at = edit.Find(phase, "phase");

        return edit.Finish("remove", at);
    }

    private static void Require(bool holds, string flag, string constraint, string suggestion)
    {
        if (!holds)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = FlagPath.Of(flag),
                Constraint = constraint,
                Suggestion = suggestion,
            });
        }
    }

    private static string Said(double value) => string.Create(CultureInfo.InvariantCulture, $"{value:G6}");

    private static double Tidy(double value) =>
        double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private sealed class Editing
    {
        private readonly JsonObject _root;
        private readonly bool _stood;
        private readonly Dictionary<string, Quantity> _values;
        private readonly List<string> _changed = [];

        // Where the timeline is written: the model's own, or the one element's that has it.
        private readonly JsonObject _holder;
        private readonly string _key;

        public Editing(string modelPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

            ModelPath = Path.GetFullPath(modelPath);

            var document = ModelJson.Parse(File.ReadAllText(ModelPath));
            var before = ModelValidator.Validate(document, null, Path.GetDirectoryName(ModelPath));

            _stood = before.IsValid;
            _values = (before.Model?.Parameters ?? ParameterSurface.Resolve(document.Parameters, null, []))
                ?.Values().ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) ?? [];
            _root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();

            var solves = (_root["fields"] as JsonArray ?? []).OfType<JsonObject>()
                .SelectMany(f => new[] { f["solve"] as JsonObject, f["solve3d"] as JsonObject }).OfType<JsonObject>();

            (_holder, _key) = _root["sequence"] is null && solves.FirstOrDefault(s => s["stages"] is JsonArray { Count: > 0 }) is { } staged
                ? (staged, "stages")
                : (_root, "sequence");
            Phases = _holder[_key] as JsonArray ?? [];
        }

        public string ModelPath { get; }

        public JsonArray Phases { get; }

        private JsonObject Parameters => _root["parameters"] as JsonObject ?? [];

        private string NameOf(int at) => (string?)Phases[at]!["name"] ?? string.Create(CultureInfo.InvariantCulture, $"stage {at}");

        public DeclaredPhase Declared(int at)
        {
            var phase = Phases[at]!;
            var (set, ramp) = (phase["set"] as JsonObject, phase["ramp"] as JsonObject);
            var names = (set ?? []).Concat(ramp ?? []).Select(p => p.Key).Distinct(StringComparer.Ordinal);

            return new DeclaredPhase(at + 1, NameOf(at), In(phase["duration"], "us"), (string?)phase["mode"],
            [
                .. names.Select(name =>
                {
                    var unit = (string?)Parameters[name]?["unit"] ?? (string?)(set?[name] ?? ramp?[name])?["unit"] ?? string.Empty;
                    var holds = In(set?[name], unit);

                    return new PhaseSetting(name, unit, holds, In(ramp?[name], unit), holds ?? Outside(name, unit));
                }),
            ]);
        }

        // A value the document gives, in a unit, or null for none, a formula, or one of some other kind.
        private static double? In(JsonNode? quantity, string unit)
        {
            if (quantity?["value"] is not { } value || quantity["expression"] is not null)
            {
                return null;
            }

            try
            {
                var given = (string?)quantity["unit"] ?? string.Empty;

                return given == unit ? (double)value : Tidy(Quantity.From((double)value, given).In(unit));
            }
            catch (EinzelException)
            {
                // Not a unit, or not this kind of one, which the validator says.
                return null;
            }
        }

        public PhaseSetting Standing(string name)
        {
            var unit = (string?)Parameters[name]?["unit"] ?? string.Empty;

            return new PhaseSetting(name, unit, null, null, Outside(name, unit));
        }

        private double? Outside(string name, string unit) =>
            _values.TryGetValue(name, out var stands) ? Tidy(stands.SiValue / UnitRegistry.Resolve(unit).SiFactor) : null;

        public int Find(string phase, string flag)
        {
            ArgumentNullException.ThrowIfNull(phase);

            if (ByNumber.Find(phase, Phases.Count, marked: true) is { } said)
            {
                return said;
            }

            var named = Enumerable.Range(0, Phases.Count).Where(i => NameOf(i) == phase).ToList();

            if (named.Count == 0 && ByNumber.Find(phase, Phases.Count, marked: false) is { } place)
            {
                return place;
            }

            Require(
                named.Count > 0, flag, $"the model has no phase called '{phase}'",
                Phases.Count == 0 ? "it has none: add one with 'einzel phase add'" : "it has " + string.Join(", ", Enumerable.Range(0, Phases.Count).Select(NameOf)));
            Require(
                named.Count == 1, flag, $"{named.Count} phases are called '{phase}'",
                "say which by its number: " + string.Join(" or ", named.Select(i => string.Create(CultureInfo.InvariantCulture, $"#{i + 1}"))));

            return named[0];
        }

        public void Insert(int at, string? name)
        {
            name ??= Enumerable.Range(Phases.Count + 1, Phases.Count + 1)
                .Select(n => string.Create(CultureInfo.InvariantCulture, $"phase {n}")).First(n => !Taken(n));

            Require(!string.IsNullOrWhiteSpace(name), "name", "a phase's name has something in it", "say what it is for, as in 'fill'");
            Require(!Taken(name), "name", $"the model has a phase called '{name}' already", "give this one another name");

            var made = new JsonObject { ["name"] = name };
            var set = new JsonObject();

            if (at > 0)
            {
                var last = Phases[at - 1]!;

                foreach (var (setting, value) in (last["set"] as JsonObject ?? []).Concat(last["ramp"] as JsonObject ?? []))
                {
                    set[setting] = value?.DeepClone();
                }

                if (last["mode"] is { } mode)
                {
                    made["mode"] = mode.DeepClone();
                }
            }

            if (set.Count > 0)
            {
                made["set"] = set;
            }

            Phases.Insert(at, made);
            _holder[_key] = Phases;
            _changed.Add($"added {name}, {(at == 0 ? "at the start" : $"after {NameOf(at - 1)}")}");
        }

        private bool Taken(string name) => Enumerable.Range(0, Phases.Count).Any(i => NameOf(i) == name);

        public void Change(int at, PhaseChange change)
        {
            var phase = Phases[at]!.AsObject();

            if (change.Name is { } name && name != NameOf(at))
            {
                Require(!string.IsNullOrWhiteSpace(name), "rename", "a phase's name has something in it", "say what it is for, as in 'fill'");
                Require(!Taken(name), "rename", $"the model has a phase called '{name}' already", "give this one another name");

                _changed.Add($"{NameOf(at)} is called {name}");
                phase["name"] = name;
            }

            if (change.DurationUs is { } duration)
            {
                Require(double.IsFinite(duration) && duration > 0.0, "duration-us", "a phase lasts a time greater than zero", "give it in microseconds");

                var was = In(phase["duration"], "us");

                // One given in something that is no time is put right by this.
                var unit = was is null ? "us" : (string?)phase["duration"]?["unit"] ?? "us";

                phase["duration"] = new JsonObject { ["value"] = Tidy(Quantity.From(duration, "us").In(unit)), ["unit"] = unit };
                _changed.Add($"{NameOf(at)} lasts {Said(duration)} us" + (was is { } before ? $", from {Said(before)}" : string.Empty));
            }

            foreach (var (setting, value) in change.Holds)
            {
                Put(at, "set", "hold", setting, value);
            }

            foreach (var (setting, value) in change.Ramps)
            {
                Put(at, "ramp", "ramp", setting, value);
            }

            if (change.Mode is { } mode)
            {
                Require(Modes.Contains(mode), "mode", $"'{mode}' is not a way to follow ions", "it is one of " + string.Join(", ", Modes));

                phase.Remove("mode");

                if (mode != ModelsOwn)
                {
                    phase["mode"] = mode;
                }

                _changed.Add($"{NameOf(at)} follows ions {(mode == ModelsOwn ? "as the model does" : $"by {mode}")}");
            }
        }

        private void Put(int at, string block, string flag, string setting, double? value)
        {
            var phase = Phases[at]!.AsObject();
            var there = phase[block] as JsonObject;

            if (value is not { } to)
            {
                Require(there?.ContainsKey(setting) == true, flag, $"'{NameOf(at)}' does not {(block == "set" ? "set" : "ramp")} '{setting}'", "there is nothing to take out");
                there!.Remove(setting);

                if (there.Count == 0)
                {
                    phase.Remove(block);
                }

                _changed.Add($"{NameOf(at)} no longer {(block == "set" ? "sets" : "ramps")} {setting}");
                return;
            }

            var settable = Settable();

            Require(Parameters[setting] is JsonObject, flag, $"the model has no parameter '{setting}'", "a phase can change " + string.Join(", ", settable));

            var declared = Parameters[setting]!;

            Require(
                declared["expression"] is null, flag, $"'{setting}' is worked out as '{(string?)declared["expression"]}', so its value is the formula's",
                "a phase can change " + string.Join(", ", settable));
            Require(
                settable.Contains(setting), flag,
                Reached().Places.Contains(setting)
                    ? $"'{setting}' says something that stays as it is for the whole run - where an electrode is, how the field is driven, the ions or the gas - and a phase would change only the rest"
                    : $"nothing an electrode holds follows from '{setting}', so the phase would change nothing",
                "a phase can change " + string.Join(", ", settable));
            Require(double.IsFinite(to), flag, "a setting is a finite number", "give the magnitude in the parameter's own unit");

            var unit = (string?)declared["unit"] ?? string.Empty;

            if (there is null)
            {
                phase[block] = there = [];
            }

            there[setting] = new JsonObject { ["value"] = to, ["unit"] = unit };
            _changed.Add($"{NameOf(at)} {(block == "set" ? "sets" : "ramps")} {setting} to {Said(to)}{(unit is "" or "1" ? string.Empty : " " + unit)}");
        }

        /// <summary>The free parameters that say what an electrode holds, and nothing about where one is, the ions or the gas.</summary>
        public IReadOnlyList<string> Settable()
        {
            var (holds, places) = Reached();

            return
            [
                .. Parameters.Where(p => p.Value is JsonObject d && d["expression"] is null && !Pinned(d) && holds.Contains(p.Key) && !places.Contains(p.Key))
                    .Select(p => p.Key),
            ];

            // A constant of nature, or of the model, given a range of one value.
            static bool Pinned(JsonObject declared) =>
                declared["minimum"] is { } low && declared["maximum"] is { } high && (double)low == (double)high;
        }

        // What an electrode holds comes from, and what says where one is, how the field is driven, the ions or the gas.
        private (HashSet<string> Holds, HashSet<string> Places) Reached()
        {
            var (holds, places) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));

            foreach (var element in (_root["fields"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if ((element["solve"] ?? element["solve3d"]) is not JsonObject solve)
                {
                    // A field that is a formula has no metal to move.
                    Reach(element, holds);
                    continue;
                }

                foreach (var (key, value) in solve.Where(p => p.Key is not ("electrodes" or "stages")))
                {
                    Reach(value, places);
                }

                foreach (var (key, value) in (solve["electrodes"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(e => e))
                {
                    Reach(value, Held.Contains(key, StringComparer.Ordinal) ? holds : places);
                }
            }

            // The ion's mass may set a voltage, and it is the ion's: a phase that changed it would change the voltage alone.
            foreach (var (key, value) in _root.Where(p => p.Key is not ("fields" or "parameters" or "sequence")))
            {
                Reach(value, places);
            }

            return (holds, places);
        }

        // Every parameter a part of the document comes from, directly or through others.
        private void Reach(JsonNode? node, HashSet<string> found)
        {
            switch (node)
            {
                case JsonArray items:
                    foreach (var item in items)
                    {
                        Reach(item, found);
                    }

                    break;

                case JsonObject members:
                    foreach (var (key, value) in members)
                    {
                        if (key != "expression")
                        {
                            Reach(value, found);
                            continue;
                        }

                        foreach (var formula in value is JsonArray several ? several.Select(v => (string?)v) : [(string?)value])
                        {
                            foreach (var name in formula is null ? [] : ExpressionEvaluator.References(formula))
                            {
                                if (found.Add(name))
                                {
                                    Reach(Parameters[name], found);
                                }
                            }
                        }
                    }

                    break;
            }
        }

        public (string Text, PhaseEditOutcome Outcome) Finish(string action, int at)
        {
            var name = NameOf(at);

            if (action == "remove")
            {
                Phases.RemoveAt(at);
                _changed.Add($"removed {name}");

                if (Phases.Count == 0)
                {
                    _holder.Remove(_key);
                    _changed.Add("the instrument holds one state throughout");
                }
            }

            var document = ModelJson.Parse(_root.ToJsonString());
            var after = ModelValidator.Validate(document, null, Path.GetDirectoryName(ModelPath));
            var applied = after.IsValid || !_stood;

            return (ModelJson.Write(document), new PhaseEditOutcome(ModelPath, action, name, at + 1, applied, applied ? _changed : [], after.Errors));
        }
    }
}
