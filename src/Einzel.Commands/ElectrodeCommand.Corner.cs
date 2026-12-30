using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>One entry of an electrode's outline.</summary>
/// <param name="Number">Its number, counted from one round the outline.</param>
/// <param name="AtMm">
/// Where it is in the first copy, along the two axes the outline is drawn on; null for a curve, and where the model does not validate.
/// </param>
/// <param name="Points">How many points it stands for: one for a corner, more for a curve written once.</param>
public sealed record ElectrodeCorner(int Number, IReadOnlyList<double>? AtMm, int Points);

/// <summary>What is to be done to one corner of an electrode's outline.</summary>
/// <param name="Number">The corner, counted from one.</param>
/// <param name="ByMm">How far it goes along the two axes the outline is drawn on, in millimeters.</param>
public sealed record CornerChange(int Number, IReadOnlyList<double> ByMm)
{
    /// <summary>Whether a new corner is made after this one, half way to the next, and it is that one that goes.</summary>
    public bool Adds { get; init; }

    /// <summary>Whether the corner is taken out.</summary>
    public bool Removes { get; init; }

    /// <summary>The axis the outline runs along, for a box, which has an outline three ways; null where the shape has one.</summary>
    public string? Along { get; init; }

    /// <summary>Whether another change does the same.</summary>
    /// <param name="other">The other, or null.</param>
    /// <returns>True where they are the same change.</returns>
    public bool Same(CornerChange? other) => other is not null && other.Number == Number && other.Adds == Adds && other.Removes == Removes
        && other.Along == Along && other.ByMm.SequenceEqual(ByMm);
}

/// <summary>Shaping an electrode by the corners of its outline.</summary>
public static partial class ElectrodeCommand
{
    /// <summary>One point of an outline, in millimeters, and the entry it comes from, counted from zero.</summary>
    internal readonly record struct OutlinePoint(double A, double B, int Entry, bool Corner);

    /// <summary>Moves one corner of an electrode's outline, adds one or takes one out.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name shapes the whole repeated set.</param>
    /// <param name="change">What to do.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// <para>
    /// <b>A rectangle becomes an outline of four corners the first time one of them is changed</b>, and a box one that runs along
    /// an axis. The formulas that place its sides are the formulas of its corners, so what moved it or made it longer still does.
    /// </para>
    /// <para>
    /// A corner is moved by the rule an electrode is: a setting that places it and nothing else is changed, and otherwise it is given one of its
    /// own, called after its number. Where a corner before it is added or taken out its number changes, and the setting's name with it.
    /// </para>
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or it has no such corner.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Corner(string modelPath, string name, CornerChange change, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(change);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        Require(
            change.ByMm.Count == 2 && change.ByMm.All(double.IsFinite), FlagPath.Of("by-mm"),
            "a corner goes a finite distance along each of the two axes the outline is drawn on", "give a,b in millimeters");
        Require(
            change.Adds || change.Removes || change.ByMm.Any(d => d != 0.0), FlagPath.Of("by-mm"),
            "the move is nothing along either axis", "give a distance other than zero");
        Require(
            !change.Removes || (!change.Adds && change.ByMm.All(d => d == 0.0)), FlagPath.Of("remove"),
            "a corner that is taken out is not added or moved as well", "do one at a time");

        edit.Corner(target, change);

        return edit.Finish("corner", target);
    }

    /// <summary>The axes an electrode's outline can run along, as letters: none where it cannot be shaped by its corners.</summary>
    /// <remarks>A cross-section's is z. A prism's is its own, and a box has three to choose from.</remarks>
    private static string OutlinesOf(JsonObject solve, JsonObject shape, bool volume) =>
        Turned(solve) || shape["tiltHalfTurns"] is not null ? string.Empty
        : ((string?)shape["shape"], volume) switch
        {
            ("rectangle" or "polygon", false) => "z",
            ("prism", true) => (string?)shape["axis"] ?? "z",
            ("box", true) => "xyz",
            _ => string.Empty,
        };

    /// <summary>The two axes an outline that runs along another is drawn on, in the model's order.</summary>
    /// <param name="along">The axis it runs along: 0, 1 or 2.</param>
    internal static (int A, int B) Across(int along) => along == 0 ? (1, 2) : along == 1 ? (0, 2) : (0, 1);

    /// <summary>The outline of one copy, point by point, or null where it cannot be worked out.</summary>
    private static List<OutlinePoint>? OutlineOf(
        JsonObject shape, int along, IReadOnlyDictionary<string, Quantity> values, int copy, (double[] Low, double[] High) box)
    {
        if (shape["vertices"] is not JsonArray vertices)
        {
            var (a, b) = Across(along);
            var (low, high) = box;

            return [new(low[a], low[b], 0, true), new(high[a], low[b], 1, true), new(high[a], high[b], 2, true), new(low[a], high[b], 3, true)];
        }

        var scope = new Dictionary<string, Quantity>(values, StringComparer.Ordinal);
        var points = new List<OutlinePoint>();

        if (shape["repeat"] is JsonObject repeat)
        {
            scope[(string?)repeat["index"] ?? "index"] = Quantity.From(copy, "1");
        }

        try
        {
            for (var entry = 0; entry < vertices.Count; entry++)
            {
                if (vertices[entry] is not JsonObject { } vertex || vertex["x"] is not JsonObject x || vertex["y"] is not JsonObject y)
                {
                    return null;
                }

                var run = vertex["count"] is JsonObject count ? (int)Math.Round(Worth(count, scope)) : 1;

                for (var i = 0; i < run; i++)
                {
                    if (vertex["count"] is not null)
                    {
                        scope[(string?)vertex["index"] ?? "index"] = Quantity.From(i, "1");
                    }

                    points.Add(new OutlinePoint(1e3 * Worth(x, scope), 1e3 * Worth(y, scope), entry, vertex["count"] is null));
                }

                if (vertex["count"] is not null)
                {
                    scope.Remove((string?)vertex["index"] ?? "index");
                }
            }
        }
        catch (EinzelException)
        {
            return null;
        }

        return points;
    }

    private static double Worth(JsonObject quantity, IReadOnlyDictionary<string, Quantity> values) =>
        (string?)quantity["expression"] is { } expression
            ? ExpressionEvaluator.Evaluate(expression, values, "/electrode").SiValue
            : (double)quantity["value"]! * UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty).SiFactor;

    private static List<ElectrodeCorner> CornersOf(JsonObject shape, IReadOnlyList<OutlinePoint>? first)
    {
        var entries = shape["vertices"] is JsonArray vertices ? vertices.Count : (string?)shape["shape"] == "rectangle" ? 4 : 0;

        return
        [
            .. Enumerable.Range(0, entries).Select(e =>
            {
                var points = first?.Where(p => p.Entry == e).ToList() ?? [];

                return new ElectrodeCorner(e + 1, points is [{ Corner: true } at] ? [at.A, at.B] : null, Math.Max(1, points.Count));
            }),
        ];
    }

    private sealed partial class Editing
    {
        public void Corner(Target target, CornerChange change)
        {
            var ways = OutlinesOf(target.Solve, target.Electrode, target.Volume);

            Require(
                ways.Length > 0, FlagPath.Of("name"), $"'{target.Name}' cannot be shaped by its corners",
                Turned(target.Solve) || target.Electrode["tiltHalfTurns"] is not null ? "it is turned: turn it back to where it was first, or change its settings"
                : $"its shape is '{(string?)target.Electrode["shape"]}', and a rectangle, a box, a polygon and a prism are the ones that can be");
            Require(
                change.Along is null || ways.Contains(change.Along, StringComparison.Ordinal), FlagPath.Of("along"),
                $"the outline of '{target.Name}' runs along {string.Join(" or ", ways.AsEnumerable())}", $"give {string.Join(" or ", ways.AsEnumerable())}");
            Require(
                change.Along is not null || ways.Length == 1, FlagPath.Of("along"),
                $"'{target.Name}' is a box, which has an outline whichever of its axes it is seen along", "say which with --along x, y or z");

            var along = "xyz".IndexOf(change.Along ?? ways, StringComparison.Ordinal);
            var vertices = Outlined(target, along);
            var place = change.Number - 1;

            Require(
                place >= 0 && place < vertices.Count, FlagPath.Of("corner"),
                $"'{target.Name}' has no corner {change.Number.ToString(CultureInfo.InvariantCulture)}", $"its outline has {vertices.Count}, counted from 1");

            var vertex = Plain(target, vertices, place);

            if (change.Removes)
            {
                Require(
                    vertices.OfType<JsonObject>().Sum(v => v["count"] is null ? 1 : Whole(v["count"])) > 3, FlagPath.Of("corner"),
                    $"'{target.Name}' has three corners, and two enclose nothing", "remove the electrode if it is not wanted");

                var own = Parameters.Select(p => p.Key).Where(k => Refers(vertex, k)).ToList();

                vertices.RemoveAt(place);
                _changed.Add($"{target.Name} corner {change.Number} taken out");
                Sweep(own);
                Renumber(target, vertices);
                return;
            }

            if (change.Adds)
            {
                vertex = Halfway(target, vertices, place);
                vertices.Insert(++place, vertex);
                _changed.Add($"{target.Name} has a new corner {place + 1}, half way from corner {place} to the next");
                Renumber(target, vertices);
            }

            var (a, b) = Across(along);

            Goes(target, vertex, place, "x", a, change.ByMm[0]);
            Goes(target, vertex, place, "y", b, change.ByMm[1]);

            if (Rings(target.Solve) && Copies(target).Any(copy => After(target, (JsonObject)vertex["y"]!, copy) is < -1e-12))
            {
                throw Refusal(
                    FlagPath.Of("by-mm"), $"corner {place + 1} of '{target.Name}' would be past the axis, which its outline is turned about",
                    "zero is on the axis, and as near as it can be");
            }
        }

        // What a quantity comes to with the settings as they have been changed.
        private double? After(Target target, JsonObject quantity, int copy)
        {
            if (_values is not { } values)
            {
                return null;
            }

            var now = new Dictionary<string, Quantity>(Scope(target, copy), StringComparer.Ordinal);

            foreach (var (name, declared) in Parameters)
            {
                if (declared?["value"] is JsonValue value && (string?)declared["unit"] is { } unit)
                {
                    now[name] = Quantity.From((double)value, unit);
                }
            }

            try
            {
                return Worth(quantity, now);
            }
            catch (EinzelException)
            {
                return null;
            }
        }

        // The corners of an electrode, those of a rectangle or a box made of the formulas for its sides.
        private JsonArray Outlined(Target target, int along)
        {
            var shape = target.Electrode;

            if (shape["vertices"] is JsonArray there)
            {
                return there;
            }

            var (a, b) = Across(along);

            JsonNode Side(string end, int axis) => shape[end + AxisNames[axis].ToUpperInvariant()]!.DeepClone();
            JsonObject Point(string x, string y) => new() { ["x"] = Side(x, a), ["y"] = Side(y, b) };

            var corners = new JsonArray(Point("min", "min"), Point("max", "min"), Point("max", "max"), Point("min", "max"));

            if (target.Volume)
            {
                _notes.Add($"'{target.Name}' cannot be turned any more, as only a box can: move its corners instead");
                (shape["axis"], shape["lower"], shape["upper"]) = (AxisNames[along], Side("min", along), Side("max", along));
                shape.Remove("tiltAxis");
            }

            foreach (var axis in AxisNames.Select(n => n.ToUpperInvariant()))
            {
                shape.Remove("min" + axis);
                shape.Remove("max" + axis);
            }

            _changed.Add($"{target.Name} was a {(string?)shape["shape"]}, and is an outline of four corners now");
            shape["shape"] = target.Volume ? "prism" : "polygon";
            shape["vertices"] = corners;

            return corners;
        }

        private static JsonObject Plain(Target target, JsonArray vertices, int place)
        {
            var vertex = vertices[place] as JsonObject;

            Require(
                vertex is { } && vertex["count"] is null, FlagPath.Of("corner"),
                $"corner {place + 1} of '{target.Name}' is a curve of points written once", "it is changed by the settings its formula uses");

            return vertex!;
        }

        /// <summary>A corner half way from one to the next.</summary>
        /// <remarks>
        /// Written as the first of the two with a setting of its own added, and not as the middle of both: then neither of them carries it
        /// along when it is dragged, and the electrode does when it is moved.
        /// </remarks>
        private JsonObject Halfway(Target target, JsonArray vertices, int place)
        {
            var (from, to) = (Plain(target, vertices, place), Plain(target, vertices, (place + 1) % vertices.Count));
            var vertex = new JsonObject();

            foreach (var key in new[] { "x", "y" })
            {
                var (start, end) = ((JsonObject)from[key]!, (JsonObject)to[key]!);

                Require(
                    At(target, start, 0) is not null && At(target, end, 0) is not null, FlagPath.Of("corner"),
                    $"where the corners of '{target.Name}' are is not known while the model does not validate", "put right what 'einzel validate' says first");

                var half = 0.5 * (At(target, end, 0)!.Value - At(target, start, 0)!.Value);
                var half0 = Math.Abs(half) <= 1e-12 ? 0.0 : half;
                var own = start.DeepClone().AsObject();

                vertex[key] = own;

                if (Formula(own) is not { } formula)
                {
                    own["value"] = Tidy((double)own["value"]! + (half0 / UnitRegistry.Resolve((string?)own["unit"] ?? string.Empty).SiFactor));
                    continue;
                }

                // The corner it is made from may have been moved by a setting of its own, which goes on being that one's.
                var moved = NamesIn(formula).Distinct(StringComparer.Ordinal).Where(n => IsOwn(target, n, out _, out _)).ToList();

                foreach (var setting in moved)
                {
                    var mine = Unused(setting);

                    Parameters[mine] = Parameters[setting]!.DeepClone();
                    Know(mine);
                    formula = Words(formula, w => w == setting ? mine : w);
                }

                if (half0 != 0.0)
                {
                    var shift = moved.Count > 0 ? NamesIn(formula).First(n => IsOwn(target, n, out _, out _)) : null;

                    if (shift is null)
                    {
                        shift = Unused($"{Stem(target.Name)}Corner{place + 2}Shift{"xyz"[AxisOf(target, key)].ToString().ToUpperInvariant()}");
                        Parameters[shift] = Setting(0.0, "mm", string.Empty);
                        formula = With(formula, 1, shift);
                    }

                    var parameter = Parameters[shift]!.AsObject();

                    parameter["value"] = Tidy((double)parameter["value"]! + (half0 / UnitRegistry.Resolve((string)parameter["unit"]!).SiFactor));
                    Know(shift);
                }

                own["expression"] = formula;
            }

            return vertex;
        }

        // A setting made since the document was read, for the formulas asked after it.
        private void Know(string setting)
        {
            if (_values is { } values && Parameters[setting] is JsonObject made && made["value"] is JsonValue value)
            {
                values[setting] = Quantity.From((double)value, (string)made["unit"]!);
            }
        }

        private static int AxisOf(Target target, string key)
        {
            var (a, b) = Across(target.Volume ? "xyz".IndexOf((string?)target.Electrode["axis"] ?? "z", StringComparison.Ordinal) : 2);

            return key == "x" ? a : b;
        }

        private void Goes(Target target, JsonObject vertex, int place, string key, int axis, double byMm)
        {
            if (byMm == 0.0)
            {
                return;
            }

            var quantity = (JsonObject)vertex[key]!;
            var written = new List<WrittenPlace>();

            if (Formula(quantity) is { } expression)
            {
                written.Add(new WrittenPlace(expression, formula => quantity["expression"] = formula));
            }
            else
            {
                quantity["value"] = Tidy((double)quantity["value"]! + (1e-3 * byMm / UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty).SiFactor));
            }

            var repeat = target.Electrode["repeat"] is JsonObject r ? (string?)r["index"] ?? "index" : null;

            _changed.AddRange(Placement.Move(
                _root, _values, $"{target.Name} corner {place + 1}", $"{Stem(target.Name)}Corner{place + 1}", axis, 1e-3 * byMm, written,
                repeat, repeat is null ? 1 : Whole(target.Electrode["repeat"]!["count"])));
            Describe(target, vertex, place);
        }

        // What a corner's own setting is for, said with the electrode's name as the other settings say it.
        private void Describe(Target target, JsonObject vertex, int place)
        {
            foreach (var setting in Parameters.Select(p => p.Key).Where(k => IsOwn(target, k, out _, out _) && Refers(vertex, k)).ToList())
            {
                IsOwn(target, setting, out _, out var rest);
                Parameters[setting]!["description"] = $"How far corner {place + 1} of '{target.Name}' is along {char.ToLowerInvariant(rest[5])} from where the model's other settings put it.";
            }
        }

        /// <summary>Whether a setting was made to move one corner of an electrode, the number in its name, and what follows that.</summary>
        private static bool IsOwn(Target target, string setting, out int number, out string rest)
        {
            var match = OwnSetting().Match(setting);

            (number, rest) = match.Success ? (int.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture), match.Groups[3].Value) : (0, string.Empty);

            return match.Success && match.Groups[1].Value == Stem(target.Name);
        }

        /// <summary>Calls the settings that move single corners by the numbers the corners have now.</summary>
        private void Renumber(Target target, JsonArray vertices)
        {
            var called = new List<(string Now, string Wanted)>();

            for (var place = 0; place < vertices.Count; place++)
            {
                foreach (var setting in Parameters.Select(p => p.Key).ToList())
                {
                    if (IsOwn(target, setting, out _, out var rest) && Refers(vertices[place]!, setting)
                        && Uses(setting) == Within(vertices[place]!, setting) && !SetByAPhase(setting))
                    {
                        called.Add((setting, $"{Stem(target.Name)}Corner{place + 1}{rest[..6]}"));
                    }
                }
            }

            called.RemoveAll(c => c.Now == c.Wanted);

            // By way of names nothing has, since each may want the one the next still goes by.
            var by = called.Select(c =>
            {
                var free = Unused(c.Now + "Was");
                Recall(c.Now, free);

                return (c.Now, Free: free, c.Wanted);
            }).ToList();

            foreach (var (now, free, wanted) in by)
            {
                var own = Unused(wanted);

                Recall(free, own);

                if (_before.Model?.Parameters.Values().ContainsKey(now) != false)
                {
                    _changed.Add($"setting {now} is called {own}, after the corner's number now");
                }
            }

            if (by.Exists(b => called.Exists(c => c.Wanted == b.Now)))
            {
                _notes.Add("corners were counted again, so a study that varies one by its setting's name may vary another corner now: look at which it names");
            }

            for (var place = 0; place < vertices.Count; place++)
            {
                Describe(target, (JsonObject)vertices[place]!, place);
            }
        }

        [GeneratedRegex("^(.+)Corner([0-9]{1,4})(Shift[XYZ][0-9]*)$")]
        private static partial Regex OwnSetting();
    }
}
