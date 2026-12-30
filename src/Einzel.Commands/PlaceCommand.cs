using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;
using static Einzel.Commands.Refusal;

namespace Einzel.Commands;

/// <summary>What stands at a place in an instrument beside its electrodes.</summary>
public enum PlaceKind
{
    /// <summary>Where the ions start.</summary>
    Source,

    /// <summary>A plane of the detector, where flights end.</summary>
    Detector,

    /// <summary>A plane ions are recorded at as they cross it.</summary>
    Plane,

    /// <summary>A magnet's box.</summary>
    Magnet,
}

/// <summary>
/// Moves where the ions start, where they are detected and where they are recorded, and a magnet: <c>einzel source move</c>,
/// <c>einzel detector move</c>, <c>einzel plane move</c> and <c>einzel magnet move</c>, and what the window does when one is dragged.
/// </summary>
/// <remarks>
/// By the rule an electrode is moved by (<see cref="Placement"/>), since nearly every shipped instrument places these by formulas too:
/// a formula is never replaced by a number. <c>einzel outline --set</c> gives one a new place, and refuses where a formula does.
/// </remarks>
public static class PlaceCommand
{
    /// <summary>Moves one.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="kind">What it is.</param>
    /// <param name="name">
    /// Which: the ion a source of its own belongs to, a plane's name, or a magnet's. Null for the model's own source, and for the plane the detector always has.
    /// </param>
    /// <param name="byMm">How far along x, y and z, in millimeters.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such thing, or the distance is not one.</exception>
    public static (string Text, NamedEditOutcome Outcome) Move(string modelPath, PlaceKind kind, string? name, IReadOnlyList<double> byMm)
    {
        ArgumentNullException.ThrowIfNull(byMm);

        if (byMm.Count is not (2 or 3) || !byMm.All(double.IsFinite))
        {
            throw Refused("by-mm", "a move is a finite distance along each axis", "give x,y or x,y,z in millimeters");
        }

        if (byMm.All(d => d == 0.0))
        {
            throw Refused("by-mm", "the move is nothing along every axis", "give a distance other than zero");
        }

        var edit = new Editing(modelPath);

        if (kind == PlaceKind.Magnet)
        {
            return edit.Finish(edit.MoveMagnet(name ?? string.Empty, byMm));
        }

        var (vector, stem, called) = edit.Find(kind, name);

        edit.Move(vector, stem, called, byMm);

        return edit.Finish(called);
    }

    /// <summary>Points one another way: where the ions set off to, which way a detector faces, which way through a plane counts as through.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="kind">What to turn.</param>
    /// <param name="name">Which, as for <see cref="Move"/>.</param>
    /// <param name="facing">How much of the way is along x, y and z.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// All three parts at once: written one at a time, the way from x to z goes through a direction of no length, which is refused.
    /// A detector the ions would then start behind is swung round to be as far from them as it was, since no flight reaches the
    /// back of one, and one without an edge has no other way it can be moved first.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such thing, or the way is not one.</exception>
    public static (string Text, NamedEditOutcome Outcome) Turn(string modelPath, PlaceKind kind, string? name, IReadOnlyList<double> facing)
    {
        ArgumentNullException.ThrowIfNull(facing);

        if (kind == PlaceKind.Magnet)
        {
            throw Refused("facing", "a magnet's box is square to the axes and is not turned", "which way its field points is a setting: how strong it is along x, y and z");
        }

        if (facing.Count != 3 || !facing.All(double.IsFinite) || facing.All(d => d == 0.0))
        {
            throw Refused("facing", "a way is how much of it is along x, y and z, and not nothing along all three", "give x,y,z such as 0,0,1");
        }

        var edit = new Editing(modelPath);

        return edit.Finish(edit.Turn(kind, name, facing), "turn");
    }

    /// <summary>Makes a detector larger or smaller, or has it collect wherever its plane is reached.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">A further plane's name, or null for the plane the detector always has.</param>
    /// <param name="radiusMm">How far from its middle it reaches, in millimeters; null for a detector with no edge.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>A radius worked out by a formula stays one, as a place does (<see cref="Placement"/>). One with no edge has it taken out.</remarks>
    /// <exception cref="EinzelException">There is no such plane, or the radius is not a length more than nothing.</exception>
    public static (string Text, NamedEditOutcome Outcome) Size(string modelPath, string? name, double? radiusMm)
    {
        if (radiusMm is { } mm && !(double.IsFinite(mm) && mm > 0.0))
        {
            throw Refused("radius-mm", "a detector's radius is a finite length more than nothing", "give millimeters, or leave it with no edge");
        }

        var edit = new Editing(modelPath);

        return edit.Finish(edit.Size(name, radiusMm), "size");
    }

    /// <summary>Makes a magnet's box larger or smaller at one side; the side across from it stays where it is.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="magnet">Which, as <c>magnet 1</c> or by number from 1.</param>
    /// <param name="face">Which side, of <see cref="Sides"/>.</param>
    /// <param name="growMm">How much larger, in millimeters; less than zero for smaller.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>A side worked out by a formula stays one, as a place does (<see cref="Placement"/>).</remarks>
    /// <exception cref="EinzelException">There is no such magnet or side, or the magnet has none of its own.</exception>
    public static (string Text, NamedEditOutcome Outcome) Resize(string modelPath, string magnet, string face, double growMm)
    {
        if (!Sides.Contains(face, StringComparer.Ordinal))
        {
            throw Refused("face", $"a magnet has no side '{face}'", "it has " + string.Join(", ", Sides));
        }

        if (!double.IsFinite(growMm) || growMm == 0.0)
        {
            throw Refused("grow-mm", "how much larger is a finite distance other than nothing", "give millimeters, less than zero for smaller");
        }

        var edit = new Editing(modelPath);

        return edit.Finish(edit.ResizeMagnet(magnet, face, growMm), "resize");
    }

    /// <summary>The sides of a magnet's box, called as an electrode's faces are.</summary>
    public static IReadOnlyList<string> Sides { get; } = [.. ElectrodeCommand.Faces.Where(f => f.Contains('-', StringComparison.Ordinal))];

    private sealed class Editing : ModelEditing
    {
        private readonly Dictionary<string, Quantity>? _values;

        public Editing(string modelPath)
            : base(modelPath) =>
            _values = (Before.Model?.Parameters ?? ParameterSurface.Resolve(Document.Parameters, null, []))
                ?.Values().ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        /// <summary>What places one, what a setting of its own is called by, and what it is called.</summary>
        public (JsonObject Vector, string Stem, string Called) Find(PlaceKind kind, string? name) => kind switch
        {
            PlaceKind.Source => Source(name),
            PlaceKind.Detector when name is null => (
                Root["detector"]?["planePoint"] as JsonObject ?? throw Nowhere("/detector/planePoint", "the model does not say where its detector is"),
                "detector",
                "the detector"),
            PlaceKind.Detector => Named("detector", name, "the detector has no further plane", "leave --plane out for the plane it always has"),
            _ => Named("record", name ?? string.Empty, "the model has no recording plane", "add one with 'einzel plane add'"),
        };

        public void Move(JsonObject vector, string stem, string called, IReadOnlyList<double> byMm)
        {
            var given = vector["expression"] as JsonArray ?? vector["value"] as JsonArray
                ?? throw Nowhere("/", $"where {called} is does not read as three numbers or three formulas");
            var formulas = vector["expression"] is JsonArray;

            for (var axis = 0; axis < byMm.Count; axis++)
            {
                if (byMm[axis] == 0.0)
                {
                    continue;
                }

                while (given.Count <= axis)
                {
                    given.Add(formulas ? "0" : (JsonNode)0.0);
                }

                var by = 1e-3 * byMm[axis];
                var written = new List<WrittenPlace>();

                if (formulas)
                {
                    var at = axis;

                    written.Add(new WrittenPlace(given[at]?.ToString() ?? "0", formula => given[at] = formula));
                }
                else
                {
                    given[axis] = Tidy((double)given[axis]! + (by / UnitRegistry.Resolve((string?)vector["unit"] ?? string.Empty).SiFactor));
                }

                foreach (var line in Placement.Move(Root, _values, called, stem, axis, by, written))
                {
                    Say(line);
                }
            }
        }

        public string MoveMagnet(string which, IReadOnlyList<double> byMm)
        {
            var (field, called) = MagnetCommand.Find(Root, which);

            // One read from a file is as large as the file says, and stands where its offset puts it.
            if ((string?)field["type"] == "importedMagnetic")
            {
                if (field["offset"] is not JsonObject)
                {
                    field["offset"] = new JsonObject { ["value"] = new JsonArray(0.0, 0.0, 0.0), ["unit"] = "mm" };
                }

                Move(field["offset"]!.AsObject(), StemOf(called), called, byMm);
                return called;
            }

            var box = BoxOf(field, called);

            for (var axis = 0; axis < byMm.Count; axis++)
            {
                if (byMm[axis] == 0.0)
                {
                    continue;
                }

                var by = 1e-3 * byMm[axis];
                var written = new List<WrittenPlace>();

                foreach (var side in new[] { "min", "max" })
                {
                    if (Shift(box, side + "XYZ"[axis], called, by) is { } formula)
                    {
                        written.Add(formula);
                    }
                }

                foreach (var line in Placement.Move(Root, _values, called, StemOf(called), axis, by, written))
                {
                    Say(line);
                }
            }

            return called;
        }

        public string ResizeMagnet(string which, string face, double growMm)
        {
            var (field, called) = MagnetCommand.Find(Root, which);

            if ((string?)field["type"] == "importedMagnetic")
            {
                throw Refused("magnet", $"{called} is read from a file and is as large as the file says", "move it, or put another file in its place");
            }

            var (end, axis) = (face[0] == 'h' ? "max" : "min", face[^1]);
            var along = end == "max" ? growMm : -growMm;
            var said = $"{called} {Said(Math.Abs(growMm))} mm {(growMm > 0.0 ? "larger" : "smaller")} at {face}";

            if (Shift(BoxOf(field, called), end + char.ToUpperInvariant(axis), called, 1e-3 * along) is not { } written)
            {
                Say($"{said}: that side is written as a number, which was changed");
                return called;
            }

            foreach (var line in Placement.Change(
                Root, _values, said, StemOf(called) + (end == "max" ? "High" : "Low") + char.ToUpperInvariant(axis) + "Shift",
                $"How far the {face} side of '{called}' has been moved along {axis} from where the model's other settings put it.", $"added to the formula for that side of {called}",
                1e-3 * along, [written]))
            {
                Say(line);
            }

            return called;
        }

        private static JsonObject BoxOf(JsonObject field, string called) => field["region"] as JsonObject
            ?? throw Refused("magnet", $"{called} has no sides: it is everywhere", "give it a 'region' in the model's text first");

        // Moves a side that is a number, or gives the formula there is to change.
        private static WrittenPlace? Shift(JsonObject box, string key, string called, double by)
        {
            if (box[key] is not JsonObject quantity)
            {
                throw Nowhere("/fields", $"the model does not say where a side of {called} is: '{key}' is missing", "give it one in the model's text first");
            }

            if ((string?)quantity["expression"] is { } formula)
            {
                return new WrittenPlace(formula, now => quantity["expression"] = now);
            }

            quantity["value"] = Tidy((double)quantity["value"]! + (by / UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty).SiFactor));

            return null;
        }

        public string Turn(PlaceKind kind, string? name, IReadOnlyList<double> facing)
        {
            // What holds the place holds the way too.
            var (vector, _, called) = Find(kind, name);
            var holder = vector.Parent as JsonObject;

            if (kind == PlaceKind.Source && holder?.Parent is JsonObject source && source["recorded"] == holder)
            {
                throw Refused("facing", "its ions set off the way they were recorded", "turn them by the settings called 'ions turned about', or take the recording out");
            }

            var way = kind == PlaceKind.Source ? "direction" : "normal";

            if (holder![way]?["expression"] is JsonArray formulas)
            {
                Say($"{called} was pointed by a formula, ({string.Join(", ", formulas.Select(f => f?.ToString()))}), and is no longer");
            }

            // Adding nothing makes a negative zero an ordinary one.
            holder[way] = new JsonObject { ["value"] = new JsonArray(facing[0] + 0.0, facing[1] + 0.0, facing[2] + 0.0) };

            if (kind == PlaceKind.Detector && name is null && Before.Model is { } model)
            {
                var normal = new Vec3(facing[0], facing[1], facing[2]).Normalized();
                // How far apart they are, and not how far along the way it faces: turned a quarter it faces past the ions, a hair ahead of them.
                var ahead = (model.SourcePosition - model.DetectorPoint).Length;

                // In the plane is where one turned a quarter leaves the source, and rounding puts it on either side.
                if (Vec3.Dot(model.SourcePosition - model.DetectorPoint, normal) <= 1e-9 * ahead && Vec3.Dot(model.SourcePosition - model.DetectorPoint, model.DetectorNormal) > 0.0)
                {
                    var by = model.SourcePosition - (normal * ahead) - model.DetectorPoint;

                    Move(vector, "detector", called, [.. new[] { by.X, by.Y, by.Z }.Select(d => Tidy(1e3 * d))]);
                    Say($"{called} is swung round the ion source, {(1e3 * ahead).ToString("G6", CultureInfo.InvariantCulture)} mm from it as before");
                }
            }

            Say($"{called} {(kind == PlaceKind.Source ? "sends ions" : "faces")} along ({string.Join(", ", facing.Select(f => (f + 0.0).ToString("0.######", CultureInfo.InvariantCulture)))})");

            return called;
        }

        public string Size(string? name, double? radiusMm)
        {
            var (vector, stem, called) = Find(PlaceKind.Detector, name);
            var holder = (JsonObject)vector.Parent!;
            var had = holder["radius"] as JsonObject;
            var formula = (string?)had?["expression"];

            if (radiusMm is not { } mm)
            {
                holder.Remove("radius");
                Say(had is null ? $"{called} had no edge" : $"{called} has no edge now: an ion that reaches its plane anywhere has arrived");

                if (formula is not null)
                {
                    Say($"its radius was worked out as {formula}, and that is gone");
                }

                return called;
            }

            // Where a formula says it and what it comes to is not known, there is nothing to add a difference to.
            double? stands = formula is null || _values is null ? null : ExpressionEvaluator.Evaluate(formula, _values, "/detector/radius").SiValue;

            if (had is null || (double?)had["value"] is null || (formula is not null && stands is null))
            {
                holder["radius"] = new JsonObject { ["value"] = mm, ["unit"] = "mm" };
                Say($"{called} reaches {Said(mm)} mm from its middle");
            }
            else if (stands is { } now)
            {
                var by = Tidy((1e-3 * mm) - now);

                if (by != 0.0)
                {
                    foreach (var line in Placement.Change(
                        Root, _values, $"{called} {Said(1e3 * now)} to {Said(mm)} mm in radius", stem + "GrowRadius",
                        $"How much larger the radius of {called} has been made than the model's other settings make it.", "added to the formula for its radius",
                        by, [new WrittenPlace(formula!, written => had["expression"] = written)]))
                    {
                        Say(line);
                    }
                }
            }
            else
            {
                had["value"] = Tidy(1e-3 * mm / UnitRegistry.Resolve((string?)had["unit"] ?? string.Empty).SiFactor);
                Say($"{called} reaches {Said(mm)} mm from its middle");
            }

            return called;
        }

        public (string Text, NamedEditOutcome Outcome) Finish(string called, string action = "move")
        {
            var (text, applied, changed, errors) = Finished();

            return (text, new NamedEditOutcome(ModelPath, action, called, applied, changed, errors));
        }

        private (JsonObject Vector, string Stem, string Called) Source(string? ion)
        {
            var holder = Root["source"] as JsonObject;
            var (stem, called) = ("source", "the ion source");

            if (ion is not null)
            {
                var (kind, _, known) = Which(Root["species"], "ion", ion, "the model flies one kind of ion", "leave --ion out");

                ion = known;
                holder = kind["source"] as JsonObject
                    ?? throw Refused("ion", $"'{ion}' has no source of its own", "it starts where the model's ions do: leave --ion out to move that");
                (stem, called) = (StemOf(ion) + "Source", $"the source of {ion}");
            }

            if (holder is null)
            {
                throw Nowhere("/source", "the model has no source of its own", "say whose with --ion");
            }

            if (holder["recorded"] is JsonObject recorded)
            {
                // Left out, the point the ions are turned about stays where it was recorded.
                if (recorded["position"] is not JsonObject)
                {
                    recorded["position"] = recorded["pivot"]?.DeepClone() ?? new JsonObject { ["value"] = new JsonArray(0.0, 0.0, 0.0), ["unit"] = "mm" };
                }

                return (recorded["position"]!.AsObject(), stem, called);
            }

            return (holder["position"] as JsonObject ?? throw Nowhere("/source/position", "the model does not say where its ions start"), stem, called);
        }

        private (JsonObject Vector, string Stem, string Called) Named(string block, string name, string none, string otherwise)
        {
            var (plane, at, called) = Which(Root[block]?["planes"], "plane", name, none, otherwise);

            return (
                plane["planePoint"] as JsonObject ?? throw Nowhere($"/{block}/planes/{at}/planePoint", $"the model does not say where {called} is"),
                StemOf(called),
                called);
        }

        // By #2, then by name, then by 2, as the other commands that take one of a list have it.
        private static (JsonObject Item, int At, string Called) Which(JsonNode? list, string noun, string asked, string none, string otherwise)
        {
            var items = (list as JsonArray ?? []).OfType<JsonObject>().ToList();
            var names = items.Select((item, i) => NamedListEditing.NameOf((string?)item["name"], noun, i)).ToList();
            var at = ByNumber.Find(asked, items.Count, marked: true)
                ?? (names.IndexOf(asked) is >= 0 and var named ? named : ByNumber.Find(asked, items.Count, marked: false));

            return at is { } found
                ? (items[found], found, names[found])
                : throw (items.Count == 0
                    ? Refused(noun, none, otherwise)
                    : Refused(noun, $"there is no {noun} called '{asked}' there", "there are " + string.Join(", ", names)));
        }

        private static EinzelException Nowhere(string path, string constraint, string suggestion = "give it a place in the model first") =>
            Refused(path, constraint, suggestion);
    }
}
