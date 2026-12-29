using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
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
    /// A box and an imported part are the shapes the format can turn. How far is a setting of the electrode's own, so it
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
    private static string TurnsOf(JsonObject solve, JsonObject shape, bool volume) => WhyNot(solve, shape, volume, null) is null
        ? string.Concat(AxisNames.Where(a => WhyNot(solve, shape, volume, a) is null))
        : string.Empty;

    // Why a shape cannot be turned about an axis, or about any where none is given.
    private static (string Constraint, string Suggestion)? WhyNot(JsonObject solve, JsonObject shape, bool volume, string? about)
    {
        var kind = (string?)shape["shape"];

        if (!volume)
        {
            return Turned(solve)
                ? ("its whole cross-section is turned already", "change that by its settings")
                : ("it is part of a cross-section, whose shapes are not turned one by one", "draw it as a polygon at the angle wanted, or model it in three dimensions");
        }

        if (kind == "mesh")
        {
            return null;
        }

        if (kind != "box")
        {
            return kind switch
            {
                "sphere" => ("it is a sphere, which is the same every way round", "move it instead"),
                "cylinder" => ($"it is a cylinder, which can lie only along x, y or z, and lies along {(string?)shape["axis"] ?? "z"}", "add one along another axis and remove this one"),
                _ => ($"its shape is '{kind}', which has no angle of its own in the format", "import it as a part, which can be turned"),
            };
        }

        if (shape["subtract"] is JsonArray { Count: > 0 })
        {
            return ("it has a hole in it, and the hole would not turn with it", "import it as a part, which turns with its holes");
        }

        var now = (string?)shape["tiltAxis"] ?? "z";

        return about is not null && shape["tiltHalfTurns"] is not null && about != now
            ? ($"it is turned about {now} already, and a box can be turned about one axis only", $"turn it about {now}, or back to where it was first")
            : null;
    }

    private sealed partial class Editing
    {
        public void Turn(Target target, string about, double degrees)
        {
            if (WhyNot(target.Solve, target.Electrode, target.Volume, about) is { } why)
            {
                throw Refusal(FlagPath.Of("about"), $"'{target.Name}' cannot be turned about {about}: {why.Constraint}", why.Suggestion);
            }

            if ((string?)target.Electrode["shape"] == "mesh")
            {
                TurnPart(target, about, degrees);
            }
            else
            {
                TurnBox(target, about, degrees);
            }

            _changed.Insert(0, $"{target.Name} turned {Said(degrees)} degrees about {about}, about its own middle");
        }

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
                return;
            }

            target.Electrode["tiltAxis"] = about;
            target.Electrode["tiltHalfTurns"] = angle;
        }

        private void TurnPart(Target target, string about, double degrees)
        {
            // The format turns a part about its file's origin, which may be nowhere near it, so it is moved back to where its middle was.
            Require(
                _before.Model is not null, FlagPath.Of("name"),
                $"where the middle of '{target.Name}' is is not known while the model does not validate", "put right what 'einzel validate' says first");

            var parts = PartsOf(_before.Model!, target.Element, target.Name, target.Electrode["repeat"] is not null);
            var axis = Array.IndexOf(AxisNames, about);
            var (b, c) = ((axis + 1) % 3, (axis + 2) % 3);

            // From the origin of its file to its middle, in meters.
            double Arm(int a) => (0.5e-3 * (parts[0].Low[a] + parts[0].High[a]))
                - (target.Electrode["offset" + AxisNames[a].ToUpperInvariant()] is JsonObject offset ? At(target, offset, 0) ?? 0.0 : 0.0);

            var (u, v) = (Arm(b), Arm(c));
            var (cos, sin) = (double.CosPi(degrees / 180.0), double.SinPi(degrees / 180.0));
            var back = new double[3];
            back[b] = Tidy(1e3 * (u - ((cos * u) - (sin * v))));
            back[c] = Tidy(1e3 * (v - ((sin * u) + (cos * v))));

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

            foreach (var a in new[] { b, c })
            {
                var key = "offset" + AxisNames[a].ToUpperInvariant();

                // Less than a picometer is the arithmetic's.
                if (Math.Abs(back[a]) < 1e-9)
                {
                    back[a] = 0.0;
                }
                else if (target.Electrode[key] is null)
                {
                    target.Electrode[key] = new JsonObject { ["value"] = 0.0, ["unit"] = "mm" };
                }
            }

            Move(target, back);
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

            // The short way round, which for a box is a quarter turn at most: half a turn on it is the same box.
            double Short(double d)
            {
                var round = (string?)target.Electrode["shape"] == "mesh" ? 360.0 : 180.0;
                var half = d - (round * Math.Round(d / round));

                return Tidy(half);
            }
        }

        private static List<string> NamesIn(string expression)
        {
            var names = new List<string>();
            Words(expression, w => { names.Add(w); return w; });

            return names;
        }
    }
}
