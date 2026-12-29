using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>What one generator gives an electrode.</summary>
/// <param name="Drive">The generator's name; empty for the only one of a field that does not name it.</param>
/// <param name="Volts">
/// Its amplitude there, less than zero for the opposite phase; null where the copies of a repeated electrode
/// have different ones, or the model does not validate.
/// </param>
public sealed record DeclaredSupply(string Drive, double? Volts)
{
    /// <summary>What works its amplitude out, where that is more than a setting of its own; null where it is not.</summary>
    public string? Formula { get; init; }
}

/// <summary>What an electrode is to hold: a number of volts, or what works it out.</summary>
/// <param name="Number">The volts, where there is no formula.</param>
/// <param name="Formula">A formula over the model's settings, with or without an equals sign in front; null for a number.</param>
public readonly record struct ElectrodeVolts(double Number, string? Formula = null)
{
    /// <summary>A number of volts.</summary>
    /// <param name="volts">The number.</param>
    public static implicit operator ElectrodeVolts(double volts) => new(volts);

    /// <summary>What a formula comes to.</summary>
    /// <param name="formula">The formula.</param>
    /// <returns>It, to be worked out by the model.</returns>
    public static ElectrodeVolts From(string formula) => new(double.NaN, formula);

    internal bool Usable => Formula is null ? double.IsFinite(Number) : Formula.Trim().TrimStart('=').Trim().Length > 0;
}

/// <summary>Setting what an electrode holds.</summary>
public static partial class ElectrodeCommand
{
    /// <summary>Sets what an electrode holds, leaving what every other electrode holds as it is.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name sets the whole repeated set.</param>
    /// <param name="volts">The constant potential it is to hold, a number or a formula, or null to leave that.</param>
    /// <param name="rfVolts">The amplitude it is to have from a generator, or null to leave that.</param>
    /// <param name="drive">Which generator, or null where its field has one; the name of the one to make, where a frequency is given.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <param name="rfMegahertz">The frequency of a generator to make, the field's first or another beside those it has; null to use one it has.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// Written by the rule a move is. The setting changed is one that only this electrode's potential uses;
    /// where it is worked out from settings other electrodes use too, it is given an offset of its own, so that
    /// one rod of a pair can be trimmed and the pair still follow what sets them both. A formula is how it comes to follow
    /// them: it goes in the electrode's own setting where it has one, and in the electrode where it has not.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode or generator, or it has no one potential.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) SetVolts(
        string modelPath, string name, ElectrodeVolts? volts, ElectrodeVolts? rfVolts = null, string? drive = null, int? element = null,
        double? rfMegahertz = null)
    {
        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        Require(volts is not null || rfVolts is not null, FlagPath.Of("volts"), "there is nothing to set", "give a potential in volts, an amplitude, or both");
        Require(drive is null || rfVolts is not null, FlagPath.Of("rf-volts"), "a generator was named and no amplitude given", "give --rf-volts with --drive");
        Require(rfMegahertz is null || rfVolts is not null, FlagPath.Of("rf-volts"), "a frequency was given and no amplitude", "give --rf-volts with --rf-mhz");
        Require(
            rfMegahertz is null || (double.IsFinite(rfMegahertz.Value) && rfMegahertz.Value > 0.0), FlagPath.Of("rf-mhz"), "a frequency is more than zero",
            "give it in megahertz: 0.5 is 500 kHz");

        if (volts is { } dc)
        {
            Require(dc.Usable, FlagPath.Of("volts"), "a potential is a finite number or a formula", "give it in volts, or as = and a formula");
            edit.Hold(target, dc);
        }

        if (rfVolts is { } amplitude)
        {
            Require(
                amplitude.Usable, FlagPath.Of("rf-volts"), "an amplitude is a finite number or a formula",
                "give it in volts, less than zero for the opposite phase, or as = and a formula");

            if (rfMegahertz is { } frequency)
            {
                drive = edit.Generate(target, drive, frequency, amplitude.Number);
            }

            edit.Drive(target, drive, amplitude);
        }

        return edit.Finish("set", target);
    }

    // The generators of a field, by name; one that has none is called by nothing.
    private static string[] DrivesOf(JsonObject solve) =>
        solve["drives"] is JsonArray several ? [.. several.OfType<JsonObject>().Select(d => (string?)d["name"] ?? string.Empty)]
        : solve["drive"] is JsonObject one ? [(string?)one["name"] ?? string.Empty]
        : [];

    // What every copy holds, or null where they differ.
    private static double? Common(IEnumerable<double> values) => values.Distinct().Take(2).ToList() is [var one] ? one + 0.0 : null;

    // What a declaration holds, read from the model it compiles to.
    private static (double? Volts, IReadOnlyList<DeclaredSupply> Supplies) HeldBy(
        CompiledModel? model, JsonObject root, JsonObject solve, JsonObject electrode, int element, string name, bool repeated)
    {
        var drives = DrivesOf(solve);
        List<(double Volts, IReadOnlyList<CompiledTap> Taps)> held = model is null ? []
            : model.Fields[element].Solve3D is { } volume
                ? [.. volume.Electrodes.Where(e => Names(name, repeated, e.Name)).Select(e => (e.Potential, e.Taps))]
                : [.. (model.Fields[element].Solve?.Electrodes ?? [])
                    .Where(e => e.Shape != ElectrodeShape.EdgeProfile && Names(name, repeated, e.Name)).Select(e => (e.Potential, e.Taps))];

        return (Common(held.Select(h => h.Volts)),
        [
            // One that taps a generator twice, at two phases, has no one amplitude from it.
            .. drives.Select((d, i) => new DeclaredSupply(d, held.Any(h => h.Taps.Count(t => t.Drive == i) > 1)
                ? null : Common(held.Select(h => h.Taps.Where(t => t.Drive == i).Sum(t => t.Amplitude)))) { Formula = WorkedOutAs(root, TapOf(electrode, drives, i)) }),
        ]);
    }

    // The amplitude an electrode has from one generator, as it is written; null where it has none, or has two.
    private static JsonNode? TapOf(JsonObject electrode, string[] drives, int which) => electrode["taps"] is JsonArray taps
        ? taps.OfType<JsonObject>().Where(t => ((string?)t["drive"] ?? drives[0]) == drives[which]).Take(2).ToList() is [var one] ? one["amplitude"] : null
        : which == 0 ? electrode["driveAmplitude"] : null;

    /// <summary>What works a potential out, where that is not a number of its own.</summary>
    /// <remarks>
    /// One that is a setting nothing else uses is that setting's number, or its formula. One that is a setting others use too is worth
    /// saying: changing it changes them.
    /// </remarks>
    private static string? WorkedOutAs(JsonObject root, JsonNode? quantity) =>
        quantity is not JsonObject || (string?)quantity["expression"] is not { } expression || ExpressionEvaluator.IsZero(expression) ? null
        : Parameters(root)[expression.Trim()] is JsonObject own && Within(root, expression.Trim()) == 1 ? (string?)own["expression"]
        : expression;

    private sealed partial class Editing
    {
        private readonly List<string> _notes = [];

        /// <summary>Sets the constant potential of an electrode.</summary>
        public void Hold(Target target, ElectrodeVolts volts)
        {
            Require(
                (string?)target.Electrode["shape"] != "edgeProfile", FlagPath.Of("name"),
                $"'{target.Name}' is a printed board, which holds a different potential at each place along it",
                "change the settings its potentials are worked out from");

            SetTo(target, target.Electrode, "potential", volts, "Potential", "holds", "potential", "volts");
        }

        /// <summary>Gives a field a generator, a sinusoid whose frequency is a setting: its first, or another beside those it has.</summary>
        /// <returns>What it is called, or null for a first one that was given no name.</returns>
        /// <remarks>
        /// A trap needs a second: the one that holds the ions, and a slower one across a pair of its electrodes that ions swinging in step
        /// with it are thrown out by. An electrode names the generator it is connected to once there are two, so one that had no name is given one.
        /// </remarks>
        public string? Generate(Target target, string? name, double megahertz, double volts)
        {
            var drives = DrivesOf(target.Solve);
            var called = name?.Trim();

            Require(
                volts != 0.0, FlagPath.Of("rf-volts"), "a generator that gives nothing is no use to an electrode", "give an amplitude in volts");
            Require(
                (string?)target.Electrode["shape"] != "edgeProfile", FlagPath.Of("name"),
                $"'{target.Name}' is a printed board, which holds a different potential at each place along it", "give the RF to an electrode that holds one");
            Require(
                drives.Length == 0 || !string.IsNullOrEmpty(called), FlagPath.Of("drive"), $"the field '{target.Name}' is in has a generator already",
                "leave --rf-mhz out to use it, or name another to make with --drive, such as --drive excite");
            Require(
                called is null || called.Any(char.IsAsciiLetterOrDigit), FlagPath.Of("drive"), $"'{called}' is no name for a generator", "use letters and digits, such as excite");
            Require(
                !drives.Contains(called), FlagPath.Of("drive"), $"there is a generator called '{called}' already",
                "leave --rf-mhz out to use it, or give the new one another name");

            var frequency = Unused(called is null ? "rfFrequency" : StemOf(called, "rf") + "Frequency");
            var made = new JsonObject { ["frequency"] = Formula(frequency), ["waveform"] = "sinusoid" };

            Parameters[frequency] = Setting(megahertz, "MHz", called is null ? "The frequency of the RF." : $"The frequency of the generator '{called}'.");

            if (called is not null)
            {
                made.Insert(0, "name", called);
            }

            if (drives.Length == 0)
            {
                target.Solve.Remove("drives");
                target.Solve["drive"] = made;
                _notes.Add($"the field had no RF, and has a generator at {Said(megahertz)} MHz now; {frequency} changes that");
            }
            else
            {
                Together(target.Solve, called!).Add(made);
                _notes.Add($"the field has another generator, '{called}', at {Said(megahertz)} MHz; {frequency} changes that, and every electrode has an amplitude from it");
            }

            _changed.Add($"new generator{(called is null ? string.Empty : $" '{called}'")} at {Said(megahertz)} MHz: new setting {frequency}");

            return called;
        }

        // A field's generators as a list, which is how more than one is written. The only one there was may have had no name, and needs one there.
        private JsonArray Together(JsonObject solve, string beside)
        {
            if (solve["drives"] is JsonArray several)
            {
                return several;
            }

            var first = solve["drive"]!.DeepClone().AsObject();

            if (string.IsNullOrEmpty((string?)first["name"]))
            {
                var name = beside == "rf" ? "main" : "rf";

                first.Remove("name");
                first.Insert(0, "name", name);

                // An electrode may have been connected to it as the one generator there was, which it no longer is.
                foreach (var tap in (solve["electrodes"] as JsonArray ?? []).SelectMany(e => e?["taps"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    if (string.IsNullOrEmpty((string?)tap["drive"]))
                    {
                        tap.Remove("drive");
                        tap.Insert(0, "drive", name);
                    }
                }

                _changed.Add($"the generator there was is called '{name}'");
            }

            var at = solve.IndexOf("drive");
            var list = new JsonArray { first };

            solve.RemoveAt(at);
            solve.Insert(at, "drives", list);

            return list;
        }

        /// <summary>Sets the amplitude an electrode has from one generator, connecting it where it is not connected.</summary>
        public void Drive(Target target, string? drive, ElectrodeVolts volts)
        {
            var drives = DrivesOf(target.Solve);

            Require(
                (string?)target.Electrode["shape"] != "edgeProfile", FlagPath.Of("name"),
                $"'{target.Name}' is a printed board, which holds a different potential at each place along it, and none of them from a generator", "give the RF to an electrode that holds one");
            Require(
                drives.Length > 0, FlagPath.Of("rf-volts"), $"the field '{target.Name}' is in has no generator",
                "give the frequency of one to make with --rf-mhz");
            Require(
                drive is not null || drives.Length == 1, FlagPath.Of("drive"), $"the field '{target.Name}' is in has {drives.Length} generators",
                $"say which with --drive: {string.Join(", ", drives)}");

            var which = drive is null ? 0 : Array.IndexOf(drives, drive);

            Require(which >= 0, FlagPath.Of("drive"), $"there is no generator called '{drive}'", $"there is {string.Join(", ", drives.Select(d => d.Length == 0 ? "one with no name, so leave --drive out" : d))}");

            var called = drives[which].Length == 0 ? string.Empty : char.ToUpperInvariant(Stem(drives[which])[0]) + Stem(drives[which])[1..];
            var about = drives[which].Length == 0 ? "RF amplitude" : $"amplitude from '{drives[which]}'";
            var (holder, key) = Tapped(target, drives, which, volts.Number);

            SetTo(target, holder, key, volts, called + "Amplitude", $"has {about}", about, "rf-volts");
        }

        // Where the amplitude from a generator is written, making somewhere where the electrode is not connected to it.
        private static (JsonObject Holder, string Key) Tapped(Target target, string[] drives, int which, double volts)
        {
            var electrode = target.Electrode;

            if (electrode["taps"] is not JsonArray taps)
            {
                // The short form is the first generator.
                if (which == 0)
                {
                    return (electrode, "driveAmplitude");
                }

                taps = [];

                if (volts == 0.0)
                {
                    return (new JsonObject(), "amplitude");
                }

                if (electrode["driveAmplitude"] is { } amplitude)
                {
                    var first = new JsonObject { ["drive"] = drives[0], ["amplitude"] = amplitude.DeepClone() };

                    if (electrode["drivePhase"] is { } phase)
                    {
                        first["phase"] = phase.DeepClone();
                    }

                    taps.Add(first);
                }

                electrode.Remove("driveAmplitude");
                electrode.Remove("drivePhase");
                electrode["taps"] = taps;
            }

            var mine = taps.OfType<JsonObject>().Where(t => ((string?)t["drive"] ?? drives[0]) == drives[which]).ToList();

            Require(
                mine.Count <= 1, FlagPath.Of("rf-volts"), $"'{target.Name}' is connected to that generator {mine.Count} times, each at its own phase",
                "change the settings those amplitudes are worked out from");

            if (mine.Count == 1)
            {
                return (mine[0], "amplitude");
            }

            var tap = new JsonObject();

            if (volts != 0.0)
            {
                tap["drive"] = drives[which];
                taps.Add(tap);
            }

            return (tap, "amplitude");
        }

        // The setting a new electrode's potential is, a number or a formula.
        private static JsonObject Held(ElectrodeVolts volts, string about)
        {
            Require(volts.Usable, FlagPath.Of("volts"), "a potential is a finite number or a formula", "give it in volts, or as = and a formula");

            var setting = Setting(volts.Number, "V", about);

            if (volts.Formula is { } typed)
            {
                setting.Remove("value");
                setting["expression"] = typed.Trim().TrimStart('=').Trim();
            }

            return setting;
        }

        // Has what an electrode holds worked out from the model's settings.
        private void TieTo(Target target, JsonObject holder, string key, string typed, string about, string flag)
        {
            var formula = typed.Trim().TrimStart('=').Trim();
            var was = Formula(holder[key]);

            // A phase that drives it through a setting the new formula does not come from would go on setting that and change nothing here.
            foreach (var lost in PhasedIn(was ?? "0").Except(PhasedIn(formula)))
            {
                var others = Solves().SelectMany(s => s.Solve["electrodes"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(e => e != target.Electrode).Any(e => Expressions(e).Any(x => PhasedIn(x).Contains(lost)));

                Require(
                    others, FlagPath.Of(flag), $"a phase of the sequence sets {lost}, which gives '{target.Name}' its {about}",
                    $"take {lost} out of the phases first, or have them set what the formula is over");
                _notes.Add($"a phase of the sequence sets {lost}, which '{target.Name}' no longer follows");
            }

            _changed.Add($"the {about} of {target.Name} is worked out as {formula}");

            // A setting that is this electrode's alone is what its author, or this command, made for the purpose.
            if (was?.Trim() is { } own && Parameters[own] is JsonObject declared && Uses(own) == 1)
            {
                Require(
                    !SetByAPhase(own), FlagPath.Of(flag), $"a phase of the sequence sets {own}, which gives '{target.Name}' its {about}",
                    $"take {own} out of the phases first, or have them set what the formula is over");

                declared.Remove("value");
                declared["expression"] = formula;
                _changed.Add($"by its setting {own}");
                return;
            }

            holder[key] = Formula(formula);

            // How far it was trimmed from the others is no use once it is worked out afresh.
            Sweep(ExpressionEvaluator.References(was ?? "0").Where(s => s.StartsWith(Stem(target.Name), StringComparison.Ordinal) && s.Contains("Offset", StringComparison.Ordinal)).ToList());

            foreach (var left in ExpressionEvaluator.References(was ?? "0").Distinct(StringComparer.Ordinal).Where(s => Parameters.ContainsKey(s) && Uses(s) == 0 && !SetByAPhase(s)))
            {
                _notes.Add($"nothing uses the setting {left} any longer");
            }
        }

        private void SetTo(
            Target target, JsonObject holder, string key, ElectrodeVolts wanted, string suffix, string holds, string about, string flag)
        {
            if (wanted.Formula is { } typed)
            {
                TieTo(target, holder, key, typed, about, flag);
                return;
            }

            var volts = wanted.Number;
            var quantity = holder[key] as JsonObject;
            var each = quantity is null ? [0.0] : Copies(target).Select(copy => At(target, quantity, copy)).ToList();

            Require(
                each.Count > 0 && each.All(v => v is not null), FlagPath.Of(flag), $"the {about} of '{target.Name}' cannot be worked out as the model is",
                "mend the model first: einzel validate says what is wrong");

            var from = each[0]!.Value;

            Require(
                each.All(v => v!.Value == from), FlagPath.Of(flag),
                $"the {each.Count} copies of '{target.Name}' do not all have the same {about}, so there is no one value to set",
                $"change what it is worked out from: {string.Join(", ", ExpressionEvaluator.References(Formula(quantity) ?? string.Empty).Where(Parameters.ContainsKey))}");

            // Nothing to do, and said rather than refused: with two things to set, one of them may be right already.
            if (from == volts)
            {
                _changed.Add($"{target.Name} {holds} {Said(volts)} V already");
                return;
            }

            var said = $"{target.Name} {holds} {Said(volts)} V, from {Said(from)}";

            if (Formula(quantity) is not { } expression)
            {
                if (quantity is null)
                {
                    var added = Unused(Stem(target.Name) + suffix);

                    Parameters[added] = Setting(volts, "V", $"The {about} of '{target.Name}'.");
                    holder[key] = Formula(added);
                    _changed.Add($"{said}: new setting {added}");
                    return;
                }

                quantity["value"] = Tidy(volts / UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty).SiFactor);
                _changed.Add($"{said}: it is written as a number, which was changed");
                return;
            }

            if (Phased(expression) is { } phased)
            {
                _notes.Add($"a phase of the sequence sets {phased}, so '{target.Name}' may hold something else during it");
            }

            if (Alone(target, quantity!, expression, from, volts) is not { } setting)
            {
                setting = Unused(Stem(target.Name) + suffix + "Offset");
                Parameters[setting] = Setting(
                    volts - from, "V", $"How far the {about} of '{target.Name}' is from what the model's other settings give it.");
                quantity!["expression"] = With(expression, 1, setting);
                _changed.Add($"new setting {setting}, added to the formula for the {about} of {target.Name}");
                _changed.Add($"{said}: {setting} {Said(volts - from)} V");

                if (ExpressionEvaluator.References(expression).SelectMany(Under).Where(Parameters.ContainsKey).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } others)
                {
                    _notes.Add($"only '{target.Name}' was changed; to change everything that goes with it, change {string.Join(", ", others)}");
                }

                return;
            }

            var parameter = Parameters[setting]!.AsObject();

            _changed.Add($"{said}: {setting} {Said((double)parameter["value"]!)} to {Said(_found)} {(string)parameter["unit"]!}");
            parameter["value"] = _found;
        }

        // What a setting comes from, where it is a formula nothing but this electrode uses; otherwise the setting.
        private IEnumerable<string> Under(string setting) =>
            Uses(setting) == 1 && Formula(Parameters[setting]) is { } formula ? ExpressionEvaluator.References(formula) : [setting];

        // What the setting Alone names is to be, in its own unit.
        private double _found;

        /// <summary>
        /// The free setting that gives this potential and is used by nothing else, with what it is to be left in
        /// <c>_found</c>; null where there is none.
        /// </summary>
        /// <remarks>
        /// Found from the slope and then asked at the value wanted, for every copy, so a formula that is not a straight
        /// line, or that stops at a limit on the way, is not taken for one.
        /// </remarks>
        private string? Alone(Target target, JsonObject quantity, string expression, double from, double volts)
        {
            foreach (var name in ExpressionEvaluator.References(expression).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                if (Parameters[name] is not JsonObject declared || declared["value"] is null
                    || !_values!.TryGetValue(name, out var stands) || stands.Dimension != Dimension.ElectricPotential
                    || SetByAPhase(name) || Uses(name) != Count(expression, name))
                {
                    continue;
                }

                try
                {
                    _values[name] = Quantity.From(stands.SiValue + 1.0, "V");

                    if (At(target, quantity, 0) is not { } moved || moved == from)
                    {
                        continue;
                    }

                    var unit = UnitRegistry.Resolve((string)declared["unit"]!).SiFactor;
                    _found = Tidy((stands.SiValue + ((volts - from) / (moved - from))) / unit);
                    _values[name] = Quantity.From(_found * unit, "V");

                    if (double.IsFinite(_found) && Copies(target).All(copy => At(target, quantity, copy) is { } now
                        && Math.Abs(now - volts) <= 1e-9 * Math.Max(1.0, Math.Abs(volts))))
                    {
                        return name;
                    }
                }
                finally
                {
                    _values[name] = stands;
                }
            }

            return null;
        }

        // A setting a phase sets that a formula comes from, directly or through others; null where there is none.
        private string? Phased(string expression) => PhasedIn(expression).FirstOrDefault();

        // All of them.
        private List<string> PhasedIn(string expression)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var left = new Queue<string>(ExpressionEvaluator.References(expression));

            while (left.TryDequeue(out var name))
            {
                if (!seen.Add(name) || Parameters[name] is not JsonObject declared)
                {
                    continue;
                }

                if (SetByAPhase(name))
                {
                    found.Add(name);
                }

                foreach (var under in Formula(declared) is { } own ? ExpressionEvaluator.References(own) : [])
                {
                    left.Enqueue(under);
                }
            }

            return found;
        }
    }
}
