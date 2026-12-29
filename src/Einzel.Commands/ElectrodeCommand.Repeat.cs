using System.Text.Json.Nodes;

using Einzel.Core.Errors;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>How an electrode is to be made into a row of itself.</summary>
/// <param name="Count">How many there are to be, the one there is included.</param>
/// <param name="ByMm">How far each is from the one before, along x, y and, in a volume, z, in millimeters.</param>
public sealed record ElectrodeRow(int Count, IReadOnlyList<double> ByMm)
{
    /// <summary>How much higher the potential of each is than of the one before, in volts.</summary>
    public double StepVolts { get; init; }

    /// <summary>Whether every other one has its RF in the opposite phase.</summary>
    public bool Alternate { get; init; }
}

public static partial class ElectrodeCommand
{
    /// <summary>The most electrodes one is made into: far more than any stack has, and few enough to be drawn and solved.</summary>
    public const int MostCopies = 1000;

    /// <summary>Makes an electrode the first of a row of electrodes like it.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; those of the row are called <c>name-0</c>, <c>name-1</c> and so on.</param>
    /// <param name="row">The row.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// The row is one declaration, as in the shipped ion funnel: how many there are, how far apart, and the step in potential are
    /// settings, and moving, resizing or cutting one does it to all of them.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or it cannot be repeated so.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Repeat(string modelPath, string name, ElectrodeRow row, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(row);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        edit.Repeat(target, row);

        return edit.Finish("repeat", target);
    }

    /// <summary>A row an electrode could be the first of: along the way the ions set off, with gaps as wide as it is, as many as there is room for and no more than five.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The electrode's name.</param>
    /// <param name="element">The field element.</param>
    /// <returns>The row, or null where the electrode cannot be repeated.</returns>
    public static ElectrodeRow? SuggestRow(string modelPath, string name, int element)
    {
        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        return Repeats(target.Solve, target.Electrode, target.Volume) ? edit.RowOf(target) : null;
    }

    private static bool Repeats(JsonObject solve, JsonObject shape, bool volume) =>
        shape["repeat"] is null && !Turned(solve) && Enumerable.Range(0, 3).Any(a => Slots(shape, volume, a) is { Count: > 0 });

    private sealed partial class Editing
    {
        public void Repeat(Target target, ElectrodeRow row)
        {
            var name = target.Name;
            var dimensions = target.Volume ? 3 : 2;

            if (target.Electrode["repeat"] is JsonObject already)
            {
                throw Refusal(
                    FlagPath.Of("name"), $"'{name}' is a row of electrodes already",
                    (Formula(already["count"]) is { } counted && Parameters.ContainsKey(counted) ? $"change the setting '{counted}'" : "change its count in the model's text") + " to have more or fewer of them");
            }

            Require(!Turned(target.Solve), FlagPath.Of("name"), $"'{name}' cannot be repeated: its whole cross-section is turned", "write the repeat in the model's text");
            Require(row.Count is >= 2 and <= MostCopies, FlagPath.Of("count"), $"a row is of 2 to {MostCopies} electrodes", "give how many there are to be, the one there is included");
            Require(
                row.ByMm.Count == dimensions && row.ByMm.All(double.IsFinite) && row.ByMm.Any(d => d != 0.0), FlagPath.Of("by-mm"),
                $"how far apart they are is {dimensions} numbers here, not all of them zero", dimensions == 3 ? "give x,y,z in millimeters" : "give x,y in millimeters");
            Require(
                !TakenNames(target.Solve).Any(n => n != name && Names(name, true, n)), FlagPath.Of("name"), $"there is an electrode called '{name}-' and a number already, which the row would need for its own",
                "rename one of them first");
            Require(double.IsFinite(row.StepVolts), FlagPath.Of("step-volts"), "a step in potential is a finite number", "give it in volts");

            // The format refuses these too, at such length that what to do about it is hard to find.
            if ((string?)target.Electrode["shape"] is "rectangle" or "box" && target.Electrode["tiltHalfTurns"] is null && _before.Model is not null
                && Parts(target)[0] is var (_, low, high) && Enumerable.Range(0, dimensions).All(a => Math.Abs(row.ByMm[a]) < high[a] - low[a] - AxisMm))
            {
                var most = Enumerable.Range(0, dimensions).MaxBy(a => Math.Abs(row.ByMm[a]));

                throw Refusal(
                    FlagPath.Of("by-mm"), $"each would stand partly inside the one before: '{name}' is {Said(high[most] - low[most])} mm along {AxisNames[most]}",
                    "put them farther apart than that, or make it smaller first");
            }

            var index = Unused("copy");
            var stem = Stem(name);
            var count = New("Count", row.Count, "1", $"How many of '{name}' there are.");

            for (var axis = 0; axis < dimensions; axis++)
            {
                if (row.ByMm[axis] == 0.0)
                {
                    continue;
                }

                var slots = Slots(target.Electrode, target.Volume, axis);
                var letter = AxisNames[axis];

                Require(slots is { Count: > 0 }, FlagPath.Of("by-mm"), $"'{name}' cannot be repeated along {letter}", "it cannot be moved that way, and 'einzel electrode list' says which way it can");

                var pitch = New("Pitch" + letter.ToUpperInvariant(), row.ByMm[axis], "mm", $"How far apart the electrodes of '{name}' are along {letter}.");

                foreach (var (holder, key, _) in slots!)
                {
                    // A part read from a file stands at its own origin until it is given an offset.
                    if (holder[key] is null && !key.StartsWith("offset", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Rewrite(holder, key, old => Plus(old, $"{index} * {pitch}"));
                }
            }

            if (row.StepVolts != 0.0)
            {
                var step = New("StepVolts", row.StepVolts, "V", $"How much higher the potential of each of '{name}' is than of the one before.");

                Rewrite(target.Electrode, "potential", old => Plus(old, $"{index} * {step}"));
            }

            if (row.Alternate)
            {
                var amplitudes = (target.Electrode["taps"] as JsonArray ?? []).OfType<JsonObject>().Select(t => (Holder: t, Key: "amplitude"))
                    .Append((Holder: target.Electrode, Key: "driveAmplitude")).Where(a => a.Holder[a.Key] is not null).ToList();

                Require(amplitudes.Count > 0, FlagPath.Of("alternate"), $"'{name}' has no RF to be in the opposite phase", "give it some first, with 'electrode set --rf-volts'");

                foreach (var (holder, key) in amplitudes)
                {
                    Rewrite(holder, key, old => $"{(old.All(char.IsLetterOrDigit) ? old : $"({old})")} * (1 - 2 * mod({index}, 2))");
                }
            }

            target.Electrode["repeat"] = new JsonObject { ["count"] = Formula(count), ["index"] = index };
            _changed.Insert(0, $"{name} is {row.Count} electrodes now, {name}-0 to {name}-{row.Count - 1}, each {string.Join(", ", row.ByMm.Select(Said))} mm from the one before");

            string New(string what, double value, string unit, string about)
            {
                var setting = Unused(stem + what);

                Parameters[setting] = Setting(value, unit, about);
                _changed.Add($"new setting {setting}, {Said(value)}{(unit == "1" ? string.Empty : " " + unit)}");
                return setting;
            }

            // A number has no way to be added to in a formula, which knows no units, so it becomes a setting first.
            void Rewrite(JsonObject holder, string key, Func<string, string> with)
            {
                var old = Formula(holder[key]);

                if (old is null && holder[key] is JsonObject number && (double?)number["value"] is { } value)
                {
                    old = value == 0.0 && key.StartsWith("offset", StringComparison.Ordinal) ? "0"
                        : New(char.ToUpperInvariant(key[0]) + key[1..], value, (string)number["unit"]!, $"The {NameWords.Of(key)} of the first of '{name}'.");
                }

                holder[key] = Formula(with(old ?? "0"));
            }

            static string Plus(string old, string term) => With(old, 1, term);
        }

        public ElectrodeRow RowOf(Target target)
        {
            var (_, low, high) = Parts(target)[0];
            var box = BoxOf(_before.Model!, target.Element)!.Value;
            var way = _before.Model!.SourceDirection;
            double[] heading = [Math.Abs(way.X), Math.Abs(way.Y), Math.Abs(way.Z)];
            var along = Enumerable.Range(0, low.Length).Where(a => Slots(target.Electrode, target.Volume, a) is not null).MaxBy(a => heading[a]);
            var pitch = Tidy(2.0 * (high[along] - low[along]));
            var room = (int)Math.Floor((box.High[along] - high[along]) / pitch + 1e-9) + 1;

            return new ElectrodeRow(Math.Clamp(room, 2, 5), [.. Enumerable.Range(0, low.Length).Select(a => a == along ? pitch : 0.0)]);
        }
    }
}
