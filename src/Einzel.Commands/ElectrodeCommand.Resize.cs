using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

namespace Einzel.Commands;

/// <summary>Making an electrode larger or smaller at one of its faces.</summary>
public static partial class ElectrodeCommand
{
    /// <summary>The face of a disk, a sphere or a cylinder that is all the way round it.</summary>
    public const string Radius = "radius";

    /// <summary>Every face an electrode may have, as a command line spells it.</summary>
    /// <remarks>
    /// Named by the axis and which end of it, since left and right are the picture's. In a cross-section
    /// turned into rings <c>high-y</c> is the outside of the ring and <c>low-y</c> its bore.
    /// </remarks>
    public static IReadOnlyList<string> Faces { get; } = ["low-x", "high-x", "low-y", "high-y", "low-z", "high-z", Radius];

    /// <summary>Makes an electrode larger or smaller at one face, leaving its other faces where they are.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name resizes the whole repeated set.</param>
    /// <param name="face">Which face, of <see cref="Faces"/>.</param>
    /// <param name="growMm">How much larger, in millimeters: how far the face goes outward, and less than zero for smaller.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// Written by the rule a move is: a formula stays a formula. The settings changed are ones only this
    /// electrode's size and place use, where one or two of them give the change; otherwise the face is given
    /// a setting of its own.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or it has no such face.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Resize(
        string modelPath, string name, string face, double growMm, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(face);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        Require(
            double.IsFinite(growMm) && growMm != 0.0, FlagPath.Of("grow-mm"),
            "a change of size is a finite distance other than zero", "give millimeters, less than zero to make it smaller");

        edit.Resize(target, face, 1e-3 * growMm);

        return edit.Finish("resize", target);
    }

    // The faces of a shape that can be moved by themselves.
    private static IEnumerable<string> FacesOf(JsonObject solve, JsonObject shape, bool volume) =>
        Faces.Where(f => FaceOf(solve, shape, volume, f) is not null);

    /// <summary>
    /// The quantity that places a face, the ones the other end and the middle are placed by, and which way
    /// along it is outward; null where the shape has no such face to move.
    /// </summary>
    private static (string Key, string? Opposite, string? Middle, int Outward)? FaceOf(
        JsonObject solve, JsonObject shape, bool volume, string face)
    {
        var kind = (string?)shape["shape"];

        // The faces of a cross-section turned as a whole, and of a box tilted about its middle, do not
        // face along the instrument's axes, and moving one would move the middle it is tilted about.
        if (Turned(solve) || shape["tiltHalfTurns"] is not null)
        {
            return null;
        }

        if (face == Radius)
        {
            return kind is "disk" or "sphere" or "cylinder" ? (Radius, null, null, 1) : null;
        }

        var axis = Array.IndexOf(AxisNames, face[^1..]);
        var high = face.StartsWith("high-", StringComparison.Ordinal);

        if (axis < 0 || (!volume && axis == 2) || !Faces.Contains(face, StringComparer.Ordinal))
        {
            return null;
        }

        var letter = AxisNames[axis].ToUpperInvariant();
        var (low, top, middle) = kind switch
        {
            "rectangle" or "box" => ("min" + letter, "max" + letter, null),
            "cylinder" when AxisNames[axis] == ((string?)shape["axis"] ?? "z") => ("lower", "upper", "center" + letter),
            "prism" when AxisNames[axis] == ((string?)shape["axis"] ?? "z") => ("lower", "upper", null),
            _ => ((string?)null, (string?)null, (string?)null),
        };

        return low is null ? null : high ? (top!, low, middle, 1) : (low, top, middle, -1);
    }

    private sealed partial class Editing
    {
        // Settings, with how much each is to change by, in meters.
        private sealed record Change(IReadOnlyList<(string Setting, double By)> Settings);

        public void Resize(Target target, string face, double grow)
        {
            if (FaceOf(target.Solve, target.Electrode, target.Volume, face) is not { } at
                || target.Electrode[at.Key] is not JsonObject quantity)
            {
                var has = FacesOf(target.Solve, target.Electrode, target.Volume).ToList();

                throw Refusal(
                    FlagPath.Of("face"), $"'{target.Name}' has no face '{face}' that can be moved by itself",
                    has.Count > 0 ? $"it has {string.Join(", ", has)}"
                    : Turned(target.Solve) || target.Electrode["tiltHalfTurns"] is not null ? "it is tilted, so its faces are not along the instrument's axes: change its settings instead"
                    : $"its shape is '{(string?)target.Electrode["shape"]}', whose size is in its own settings");
            }

            var by = at.Outward * grow;
            var said = $"{target.Name} {Said(1e3 * Math.Abs(grow))} mm {(grow > 0.0 ? "larger" : "smaller")} at {face}";

            if (quantity["expression"] is null)
            {
                var unit = UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty);

                quantity["value"] = Tidy((double)quantity["value"]! + (by / unit.SiFactor));
                _changed.Add($"{said}: that face is written as a number, which was changed");
                return;
            }

            if (Sizing(target, at.Key, at.Opposite, at.Middle, by) is not { } change)
            {
                var setting = Unused(Stem(target.Name) + "Grow" + (face == Radius ? "Radius" : string.Concat(face.Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..]))));

                Parameters[setting] = Setting(
                    0.0, "mm", $"How much larger '{target.Name}' has been made at {face} than the model's other settings make it.");
                quantity["expression"] = $"({(string)quantity["expression"]!}) {(at.Outward > 0 ? "+" : "-")} {setting}";
                _changed.Add($"new setting {setting}, added to the formula for that face of {target.Name}");
                change = new Change([(setting, grow)]);
            }

            var each = change.Settings.Select(c =>
            {
                var parameter = Parameters[c.Setting]!.AsObject();
                var old = (double)parameter["value"]!;
                var now = Tidy(old + (c.By / UnitRegistry.Resolve((string)parameter["unit"]!).SiFactor));

                parameter["value"] = now;
                return $"{c.Setting} {Said(old)} to {Said(now)} {(string)parameter["unit"]!}";
            });

            _changed.Add($"{said}: {string.Join(", ", each)}");
        }

        /// <summary>
        /// The one or two free settings that move this face by a distance and leave the opposite one where it
        /// is; null where there are none.
        /// </summary>
        /// <remarks>
        /// Two, because a size is as often written as a middle and a length, which is how <c>add</c> writes
        /// one: a face goes out by a millimeter where the length grows by one and the middle goes by half.
        /// Only settings nothing else in the document uses, the same as for a move, and found the same way,
        /// by asking the formulas of every copy and at the distance wanted.
        /// </remarks>
        private Change? Sizing(Target target, string key, string? opposite, string? middle, double by)
        {
            if (_values is not { } values)
            {
                return null;
            }

            string? Formula(string? of) => of is null ? null : (string?)target.Electrode[of]?["expression"];

            var face = Formula(key)!;
            var other = Formula(opposite);

            // A cylinder's middle along its own axis is asked for by the format and says nothing its ends
            // do not, so it may go with them.
            string[] mine = [.. new[] { face, other, Formula(middle) }.OfType<string>()];
            var free = ExpressionEvaluator.References(face).Union(ExpressionEvaluator.References(other ?? "0"), StringComparer.Ordinal)
                .Where(n => Parameters[n] is JsonObject declared && declared["value"] is not null
                    && values.TryGetValue(n, out var stands) && stands.Dimension == Dimension.LengthDimension
                    && !SetByAPhase(n) && Uses(n) == mine.Sum(e => Count(e, n)))
                .Order(StringComparer.Ordinal).ToList();

            foreach (var name in free)
            {
                // How far the face goes for each meter of the setting: a half, where the setting is a diameter.
                if (Moved(target, face, [(name, 1e-3)]) is { } went && went != 0.0
                    && Works(target, face, other, [(name, by * 1e-3 / went)], by))
                {
                    return new Change([(name, by * 1e-3 / went)]);
                }
            }

            if (other is null)
            {
                return null;
            }

            for (var i = 0; i < free.Count; i++)
            {
                for (var j = i + 1; j < free.Count; j++)
                {
                    if (Moved(target, face, [(free[i], 1e-3)]) is not { } a || Moved(target, face, [(free[j], 1e-3)]) is not { } b
                        || Moved(target, other, [(free[i], 1e-3)]) is not { } c || Moved(target, other, [(free[j], 1e-3)]) is not { } d
                        || Math.Abs((a * d) - (b * c)) <= 1e-9 * (Math.Abs(a * d) + Math.Abs(b * c)))
                    {
                        continue;
                    }

                    var scale = by * 1e-3 / ((a * d) - (b * c));
                    (string, double)[] both = [(free[i], d * scale), (free[j], -c * scale)];

                    if (Works(target, face, other, both, by))
                    {
                        return new Change(both);
                    }
                }
            }

            return null;
        }

        // Whether a change does what is wanted in every copy, there and at other distances both ways: a
        // setting that only happens to answer here is not the one that sets the size.
        private bool Works(Target target, string face, string? other, (string Setting, double By)[] change, double by) =>
            new[] { by, 1e-3, -2e-3 }.All(step =>
            {
                (string, double)[] scaled = [.. change.Select(c => (c.Setting, c.By * step / by))];

                return Follows(target, face, scaled, step) && (other is null || Follows(target, other, scaled, 0.0));
            });

        private bool Follows(Target target, string expression, (string Setting, double By)[] change, double want)
        {
            var scale = change.Max(c => Math.Abs(c.By));

            return Copies(target).All(copy => Moved(target, expression, change, copy) is { } went && Math.Abs(went - want) <= 1e-9 * scale);
        }

        private IEnumerable<int> Copies(Target target) =>
            Enumerable.Range(0, target.Electrode["repeat"] is JsonObject repeat ? Whole(repeat["count"]) : 1);

        // How far a formula goes when settings are changed, for one copy; null where it cannot be worked out.
        private double? Moved(Target target, string expression, (string Setting, double By)[] change, int copy = 0)
        {
            var at = new Dictionary<string, Quantity>(_values!, StringComparer.Ordinal);

            if (target.Electrode["repeat"] is JsonObject repeat)
            {
                at[(string?)repeat["index"] ?? "index"] = Quantity.From(copy, "1");
            }

            try
            {
                var from = ExpressionEvaluator.Evaluate(expression, at, "/electrode").SiValue;

                foreach (var (setting, by) in change)
                {
                    at[setting] = Quantity.From(at[setting].SiValue + by, "m");
                }

                return ExpressionEvaluator.Evaluate(expression, at, "/electrode").SiValue - from;
            }
            catch (EinzelException)
            {
                return null;
            }
        }
    }
}
