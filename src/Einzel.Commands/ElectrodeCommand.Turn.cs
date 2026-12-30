using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

public static partial class ElectrodeCommand
{
    // A setting in degrees is held in radians, and the format counts half turns.
    private const string PerHalfTurn = "3.141592653589793";

    /// <summary>Turns an electrode about its own middle.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name turns every copy of a repeated set, each about its own middle.</param>
    /// <param name="about">The axis to turn it about: <c>x</c>, <c>y</c> or <c>z</c>.</param>
    /// <param name="degrees">How far, counterclockwise as seen looking back along that axis.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// Any shape of a volume but a sphere can be turned, about one axis after another. How far is a setting of the electrode's own, so it
    /// can be typed over or scanned; the next turn about the same axis changes that setting.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or its shape cannot be turned that way.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Turn(string modelPath, string name, string about, double degrees, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(about);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        Require(AxisNames.Contains(about, StringComparer.Ordinal), FlagPath.Of("about"), "an electrode is turned about x, y or z", "give one of the three");
        Require(
            double.IsFinite(degrees) && degrees != 0.0 && Math.Abs(degrees) <= 360.0, FlagPath.Of("degrees"),
            "a turn is a number of degrees other than zero, and no more than all the way round", "give degrees, less than zero for clockwise");

        edit.Turn(target, about, degrees);

        return edit.Finish("turn", target);
    }

    /// <summary>The axes a shape can be turned about by itself.</summary>
    private static string TurnsOf(JsonObject solve, JsonObject shape, bool volume, bool square) => WhyNot(solve, shape, volume, square, null) is null
        ? string.Concat(AxisNames.Where(a => WhyNot(solve, shape, volume, square, a) is null))
        : string.Empty;

    // Whether an electrode, and every copy of it, stands as it did before it was turned at all: an angle of nothing is none.
    private static bool Square(CompiledModel? model, int element, JsonObject shape, string name) =>
        model?.Fields[element].Solve3D is { } volume
            ? volume.Electrodes.Where(e => Names(name, shape["repeat"] is not null, e.Name)).All(e => Math.Abs(e.TiltHalfTurns) < 1e-12 && e.Turn.IsNone && e.TurnedWith is not { Turn.IsNone: false })
            : shape["tiltHalfTurns"] is null && shape["rotate"] is not JsonArray { Count: > 0 };

    private static bool HolesTurn(JsonObject shape) => (bool?)shape["holesTurn"] == true;

    private static bool HasHoles(JsonObject shape) => shape["subtract"] is JsonArray { Count: > 0 };

    private static bool HasAngle(JsonObject shape) => shape["tiltHalfTurns"] is not null || shape["rotate"] is JsonArray { Count: > 0 };

    // A setting that an electrode's angle and its holes are both worked out from, which is how a hole was made to turn before one could be said to.
    private static string? FollowedBy(JsonObject shape)
    {
        if (!HasHoles(shape) || HolesTurn(shape) || !HasAngle(shape))
        {
            return null;
        }

        var declared = shape.Root["parameters"] as JsonObject ?? [];
        var angle = Behind(shape["tiltHalfTurns"]).Concat(Behind(shape["rotate"]));
        var holes = Behind(shape["subtract"]);

        return angle.LastOrDefault(holes.Contains);

        List<string> Behind(JsonNode? node)
        {
            var found = new List<string>();
            Add(node);
            return found;

            void Add(JsonNode? at)
            {
                foreach (var child in at switch { JsonObject o => o.Select(p => p.Value), JsonArray a => a, _ => [] })
                {
                    Add(child);
                }

                if (at is not JsonObject quantity || quantity["expression"] is not JsonValue written || !written.TryGetValue<string>(out var formula))
                {
                    return;
                }

                foreach (var name in Editing.NamesIn(formula).Where(n => declared.ContainsKey(n) && !found.Contains(n)).ToList())
                {
                    found.Add(name);
                    Add(declared[name]);
                }
            }
        }
    }

    // Why a shape cannot be turned about an axis, or about any where none is given.
    private static (string Constraint, string Suggestion)? WhyNot(JsonObject solve, JsonObject shape, bool volume, bool square, string? about)
    {
        var kind = (string?)shape["shape"];

        if (!volume)
        {
            return Turned(solve)
                ? ("its whole cross-section is turned already", "change that by its settings")
                : ("it is part of a cross-section, whose shapes are not turned one by one", "draw it as a polygon at the angle wanted, or model it in three dimensions");
        }

        if (kind == "sphere")
        {
            return ("it is a sphere, which is the same every way round", "move it instead");
        }

        // Round about the axis it lies along, for as long as it lies along one.
        if (about is not null && about == ((string?)shape["axis"] ?? "z") && !HasHoles(shape) && !HasAngle(shape)
            && (kind == "cylinder" || (kind == "revolve" && shape["fromHalfTurns"] is null && shape["toHalfTurns"] is null)))
        {
            return ($"it is round about {about}, and would be the same", $"turn it about {string.Join(" or ", AxisNames.Where(a => a != about))}");
        }

        if (FollowedBy(shape) is { } setting)
        {
            return ($"its holes are turned with it by formulas of their own, of '{setting}', and would be turned twice", $"change '{setting}', which turns both");
        }

        // Its place says where it is now, and there is no saying where that is in the electrode but for a hole square to it.
        if (HasHoles(shape) && !HolesTurn(shape) && !square)
        {
            return ("it has a hole that was cut while it was turned, and the hole would not turn with it",
                "fill the hole and cut it again: it then turns with it");
        }

        return null;
    }

    private sealed partial class Editing
    {
        public void Turn(Target target, string about, double degrees)
        {
            if (WhyNot(target.Solve, target.Electrode, target.Volume, Square(target), about) is { } why)
            {
                throw Refusal(FlagPath.Of("about"), $"'{target.Name}' cannot be turned about {about}: {why.Constraint}", why.Suggestion);
            }

            HolesGoWith(target);

            if ((string?)target.Electrode["shape"] == "mesh")
            {
                TurnPart(target, about, degrees);
            }
            else if ((string?)target.Electrode["shape"] != "box" || target.Electrode["rotate"] is not null
                || (target.Electrode["tiltHalfTurns"] is not null && ((string?)target.Electrode["tiltAxis"] ?? "z") != about))
            {
                TurnShape(target, about, degrees);
            }
            else
            {
                TurnBox(target, about, degrees);
            }

            _changed.Insert(0, $"{target.Name} turned {Said(degrees)} degrees about {about}, about its own middle");
        }

        // From here on the holes of an electrode turn with it, whatever turns it.
        private void HolesGoWith(Target target)
        {
            if (!HasHoles(target.Electrode) || HolesTurn(target.Electrode))
            {
                return;
            }

            if (HasAngle(target.Electrode))
            {
                _notes.Add($"the holes in '{target.Name}' turn with it from now on, by whichever setting it is turned");
            }

            target.Electrode["holesTurn"] = true;
        }

        public bool Square(Target target) => ElectrodeCommand.Square(_before.Model, target.Element, target.Electrode, target.Name);

        private void TurnBox(Target target, string about, double degrees)
        {
            var was = target.Electrode["tiltHalfTurns"] as JsonObject;

            var said = _changed.Count;
            var angle = Angle(target, was, about, degrees);

            // Turned back to where it was first, it is a box that was never turned: it can be cut, resized, and turned about another axis.
            if (NamesIn(Formula(angle)!) is [var own] && (string?)angle["expression"] == $"{own} / {PerHalfTurn}" && (double)Parameters[own]!["value"]! == 0.0)
            {
                _changed.RemoveRange(said, _changed.Count - said);

                if (was is not null && Formula(was) is not null)
                {
                    _changed.Add($"{own} is gone, as it stands square again");
                }

                Parameters.Remove(own);
                target.Electrode.Remove("tiltAxis");
                target.Electrode.Remove("tiltHalfTurns");
                target.Electrode.Remove("holesTurn");
                return;
            }

            if (was is null)
            {
                _notes.Add($"while '{target.Name}' is turned it has no corners to shape: turn it back for that");
            }

            target.Electrode["tiltAxis"] = about;
            target.Electrode["tiltHalfTurns"] = angle;
        }

        // Any shape but a part from a file, by the list of turns that says any angle at all. A box is tilted about one axis for as long as one is enough.
        private void TurnShape(Target target, string about, double degrees)
        {
            var shape = target.Electrode;

            if (!Tilted(shape) && (string?)shape["shape"] == "prism")
            {
                _notes.Add($"while '{target.Name}' is turned it has no corners to shape: turn it back for that");
            }

            if (shape["tiltHalfTurns"] is JsonObject tilt)
            {
                shape["rotate"] = new JsonArray(new JsonObject { ["about"] = (string?)shape["tiltAxis"] ?? "z", ["halfTurns"] = tilt.DeepClone() });
                shape.Remove("tiltAxis");
                shape.Remove("tiltHalfTurns");
            }

            TurnOnce(target, about, degrees);

            var turns = shape["rotate"]!.AsArray();
            var angle = turns[^1]!["halfTurns"]!.AsObject();

            // Turned back to where it was before the last of them, it is as though that had not been.
            if (NamesIn(Formula(angle) ?? string.Empty) is [var own] && (string?)angle["expression"] == $"{own} / {PerHalfTurn}" && (double)Parameters[own]!["value"]! == 0.0)
            {
                turns.RemoveAt(turns.Count - 1);
                _changed.RemoveAll(c => c.StartsWith($"new setting {own},", StringComparison.Ordinal) || c.StartsWith($"{own} ", StringComparison.Ordinal));
                _changed.Add($"{own} is gone, as it is turned back about {about}");
                Parameters.Remove(own);
            }

            if (turns.Count == 0)
            {
                shape.Remove("rotate");
                shape.Remove("holesTurn");
            }
        }

        private void TurnPart(Target target, string about, double degrees)
        {
            if ((string?)target.Electrode["rotateAbout"] != "middle")
            {
                // One already turned about its file's origin is moved to where that put it, and is turned about its middle from there.
                if (target.Electrode["rotate"] is JsonArray { Count: > 0 })
                {
                    Require(
                        _before.Model is not null, FlagPath.Of("name"),
                        $"where the middle of '{target.Name}' is is not known while the model does not validate", "put right what 'einzel validate' says first");

                    var swings = _before.Model!.Fields[target.Element].Solve3D!.Electrodes
                        .Where(e => Names(target.Name, target.Electrode["repeat"] is not null, e.Name))
                        .Select(e => ModelValidator.Swing(e.Mesh!, e.Scale, e.Turn)).ToList();

                    Require(
                        swings.All(s => Math.Abs(s.X - swings[0].X) + Math.Abs(s.Y - swings[0].Y) + Math.Abs(s.Z - swings[0].Z) < 1e-9), FlagPath.Of("name"),
                        $"the copies of '{target.Name}' are each turned a different way about their file's origin", "turn them by the angle written in the model's text");

                    double[] back = [.. new[] { swings[0].X, swings[0].Y, swings[0].Z }.Select(d => Tidy(-1e3 * d))];

                    for (var a = 0; a < 3; a++)
                    {
                        if (back[a] != 0.0)
                        {
                            target.Electrode["offset" + AxisNames[a].ToUpperInvariant()] ??= new JsonObject { ["value"] = 0.0, ["unit"] = "mm" };
                        }
                    }

                    if (back.Any(d => d != 0.0))
                    {
                        Move(target, back);
                    }
                }

                target.Electrode["rotateAbout"] = "middle";
            }

            TurnOnce(target, about, degrees);
        }

        // One more turn at the end of an electrode's list, or more of the last where that is about the same axis.
        private void TurnOnce(Target target, string about, double degrees)
        {
            if (target.Electrode["rotate"] is not JsonArray turns)
            {
                target.Electrode["rotate"] = turns = [];
            }

            if (turns.Count > 0 && turns[^1] is JsonObject last && (string?)last["about"] == about)
            {
                last["halfTurns"] = Angle(target, last["halfTurns"] as JsonObject, about, degrees);
            }
            else
            {
                turns.Add(new JsonObject { ["about"] = about, ["halfTurns"] = Angle(target, null, about, degrees) });
            }
        }

        /// <summary>An angle with a turn added: by its own setting where it has one, and one made for it where not.</summary>
        private JsonObject Angle(Target target, JsonObject? was, string about, double degrees)
        {
            var written = Formula(was);

            // One made here before, which nothing else uses.
            if (written is not null && NamesIn(written).FirstOrDefault(n => IsAngle(n) && Within(_root, n) == 1) is { } own)
            {
                var angle = Parameters[own]!.AsObject();
                var old = (double)angle["value"]!;
                var now = Short(old + degrees);

                angle["value"] = now;
                _changed.Add($"{own} {Said(old)} to {Said(now)} deg");
                return was!.DeepClone().AsObject();
            }

            // A number is taken into the setting.
            var before = was is null || written is not null ? 0.0 : 180.0 * (double)was["value"]!;
            var setting = Unused(Stem(target.Name) + "TurnedAbout" + about.ToUpperInvariant());

            Parameters[setting] = Setting(Short(before + degrees), "deg", $"How far '{target.Name}' is turned about {about}, counterclockwise.");
            _changed.Add($"new setting {setting}, {Said(Short(before + degrees))} deg");

            return Formula(written is null ? $"{setting} / {PerHalfTurn}" : $"({written}) + {setting} / {PerHalfTurn}");

            bool IsAngle(string n) => Parameters[n] is JsonObject p && (string?)p["unit"] == "deg" && p["value"] is not null
                && (written == $"{n} / {PerHalfTurn}" || written.EndsWith($" + {n} / {PerHalfTurn}", StringComparison.Ordinal));

            // The short way round, which for a box that is tilted is a quarter turn at most: half a turn on it is the same box, unless there is a hole in it.
            double Short(double d)
            {
                var round = (string?)target.Electrode["shape"] != "box" || target.Electrode["rotate"] is not null || HasHoles(target.Electrode) ? 360.0 : 180.0;
                var half = d - (round * Math.Round(d / round));

                return Tidy(half);
            }
        }

        internal static List<string> NamesIn(string expression)
        {
            var names = new List<string>();
            Words(expression, w => { names.Add(w); return w; });

            return names;
        }
    }
}
