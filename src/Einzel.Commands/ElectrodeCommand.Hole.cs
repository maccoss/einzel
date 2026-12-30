using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>A hole to cut right through an electrode.</summary>
public sealed record NewHole
{
    /// <summary>The radius of a round one, in millimeters.</summary>
    public double? RadiusMm { get; init; }

    /// <summary>The size of a rectangular one along the two axes it does not go along, in the order x, y, z, in millimeters.</summary>
    public IReadOnlyList<double>? SizeMm { get; init; }

    /// <summary>The axis it goes along: <c>x</c>, <c>y</c> or <c>z</c>. Null for the one the electrode is thinnest along.</summary>
    public string? Through { get; init; }

    /// <summary>A place it goes through, in millimeters. Null for where the ions would meet the electrode, or its middle.</summary>
    public IReadOnlyList<double>? AtMm { get; init; }
}

/// <summary>Where a hole would go, had nobody said.</summary>
/// <param name="Through">The axis it goes along.</param>
/// <param name="AtMm">A place it goes through, as x, y and z in millimeters.</param>
/// <param name="AcrossMm">How large the electrode is along each of the other two axes.</param>
public sealed record HolePlace(string Through, IReadOnlyList<double> AtMm, IReadOnlyList<double> AcrossMm);

public static partial class ElectrodeCommand
{
    /// <summary>Cuts a hole right through an electrode.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name cuts every copy of a repeated set.</param>
    /// <param name="hole">The hole.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// Where the electrode is placed by formulas the hole is placed from its middle and goes past both its faces by its own
    /// width, so that it stays where it is in the electrode, and stays open, when a setting of the electrode's is changed.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or it cannot have that hole.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Cut(string modelPath, string name, NewHole hole, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(hole);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        edit.Cut(target, hole);

        return edit.Finish("cut", target);
    }

    /// <summary>Takes a hole out of an electrode, which leaves metal there.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The electrode's name.</param>
    /// <param name="hole">Which hole, counted from 1; null where it has only one.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such electrode, or it has no such hole.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Fill(string modelPath, string name, int? hole = null, int? element = null)
    {
        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        edit.Fill(target, hole);

        return edit.Finish("fill", target);
    }

    /// <summary>Where a hole in an electrode would go: along the axis given or the one it is thinnest along, where the ions meet it or else at its middle.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The electrode's name.</param>
    /// <param name="element">The field element.</param>
    /// <param name="through">The axis it is to go along, or null.</param>
    /// <returns>The place, or null where the electrode can have no hole cut in it.</returns>
    public static HolePlace? SuggestHole(string modelPath, string name, int element, string? through = null)
    {
        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        return CutsOf(target.Solve, target.Electrode, target.Volume, edit.Square(target)) is { Length: > 0 } axes && (through is null || axes.Contains(through, StringComparison.Ordinal))
            ? edit.HoleAt(target, through) : null;
    }

    /// <summary>The axes a hole may be cut along.</summary>
    private static string CutsOf(JsonObject solve, JsonObject shape, bool volume, bool square) =>
        WhyWhole(solve, shape, volume, square) is not null ? string.Empty : volume ? "xyz" : "z";

    // Why an electrode can have no hole cut in it.
    private static (string Constraint, string Suggestion)? WhyWhole(JsonObject solve, JsonObject shape, bool volume, bool square) =>
        !volume && Rings(solve) ? ("it is turned round the axis, and the hole in it is its bore",
            (string?)shape["shape"] != "rectangle" ? "its outline says how wide the bore is, in the model's text"
            : "make it smaller at low-y with 'electrode resize', which widens the bore; one that is solid to the axis has none, so add one in its place with --inner-mm, the bore's radius")
        : Turned(solve) ? ("its whole cross-section is turned", "write the hole in the model's text")
        : shape["tiltHalfTurns"] is not null || (HolesTurn(shape) && !square)
            ? ("it is turned, and a hole goes along x, y or z", "turn it back to where it was first, cut the hole, and turn it again: the hole turns with it")
        : !volume && (string?)shape["shape"] is not ("rectangle" or "disk" or "polygon") ? ("it is a printed board, which has no thickness to cut", "give it a strip at another potential")
        : null;

    private sealed partial class Editing
    {
        public void Cut(Target target, NewHole hole)
        {
            if (WhyWhole(target.Solve, target.Electrode, target.Volume, Square(target)) is { } why)
            {
                throw Refusal(FlagPath.Of("name"), $"no hole can be cut in '{target.Name}': {why.Constraint}", why.Suggestion);
            }

            var axes = CutsOf(target.Solve, target.Electrode, target.Volume, Square(target));

            Require(
                hole.Through is not { } asked || (asked.Length == 1 && axes.Contains(asked, StringComparison.Ordinal)), FlagPath.Of("through"),
                axes == "z" ? "a cross-section is the same all along z, so a hole in it goes along z" : "a hole goes along x, y or z",
                axes == "z" ? "leave --through out" : "give one of the three");
            Require(
                hole.RadiusMm is null != hole.SizeMm is null, FlagPath.Of(hole.RadiusMm is null ? "radius-mm" : "size-mm"),
                "a hole is round and has a radius, or is rectangular and has two sizes", "give --radius-mm, or --size-mm with two numbers");
            Require(
                hole.RadiusMm is not { } round || (double.IsFinite(round) && round > 0.0), FlagPath.Of("radius-mm"),
                "a hole's radius is a positive length", "give it in millimeters");
            Require(
                hole.SizeMm is null || (hole.SizeMm.Count == 2 && hole.SizeMm.All(s => double.IsFinite(s) && s > 0.0)), FlagPath.Of("size-mm"),
                "a rectangular hole has two sizes, one along each axis it does not go along", "give two positive lengths in millimeters, in the order x, y, z");

            var parts = Parts(target);
            var place = HoleAt(target, hole.Through);
            var through = Array.IndexOf(AxisNames, place.Through);
            int[] across = [.. Enumerable.Range(0, 3).Where(a => a != through)];
            var at = hole.AtMm ?? place.AtMm;

            Require(
                (at.Count == 3 || (at.Count == 2 && !target.Volume)) && at.All(double.IsFinite), FlagPath.Of("at-mm"),
                $"a place the hole goes through is {(target.Volume ? 3 : 2)} numbers here", $"give {(target.Volume ? "x,y,z" : "x,y")} in millimeters");

            double Half(int k) => hole.RadiusMm ?? (0.5 * hole.SizeMm![k]);

            for (var k = 0; k < 2; k++)
            {
                var a = across[k];

                Require(
                    at[a] + Half(k) > parts[0].Low[a] && at[a] - Half(k) < parts[0].High[a], FlagPath.Of("at-mm"),
                    $"the hole would miss '{target.Name}'",
                    $"it runs from {Said(parts[0].Low[a])} to {Said(parts[0].High[a])} mm along {AxisNames[a]}");
            }

            var metal = parts.Count == 0 ? null : MetalOf(target, holes: true);
            var reach = 1e-3 * (hole.RadiusMm ?? double.Hypot(Half(0), Half(1)));

            Require(
                metal is null || Meets(metal, [.. at.Select(v => 1e-3 * v)], parts[0], through, reach), FlagPath.Of("at-mm"),
                $"the hole would touch no metal: '{target.Name}' does not fill the box it is in, and there is none of it there",
                "give a place where there is, with --at-mm; the outline in the window's picture shows where");

            var number = Holes(target).Count + 1;
            var called = number == 1 ? "Hole" : "Hole" + number.ToString(CultureInfo.InvariantCulture);
            var stem = Stem(target.Name) + called;
            var made = new List<string>();
            var cut = new JsonObject { ["shape"] = target.Volume ? hole.RadiusMm is null ? "box" : "cylinder" : hole.RadiusMm is null ? "rectangle" : "disk" };

            string Set(string what, double mm, string about)
            {
                var setting = Unused(stem + what);

                Parameters[setting] = Setting(Tidy(mm), "mm", about);
                made.Add(setting);
                return setting;
            }

            // Its middle along one of the axes it does not go along.
            string Middle(int a)
            {
                var letter = AxisNames[a].ToUpperInvariant();

                return MiddleOf(target.Electrode, a) is { } own
                    ? Sum(own, '+', Set(letter, at[a] - (0.5 * (parts[0].Low[a] + parts[0].High[a])), $"How far the middle of the hole in '{target.Name}' is from the middle of '{target.Name}', along {AxisNames[a]}."))
                    : Set("Center" + letter, Same(a) ? at[a] : double.NaN, $"The middle of the hole in '{target.Name}', along {AxisNames[a]}.");
            }

            // Whether every copy is in one place along an axis, as one number for all of them has to suppose.
            bool Same(int a)
            {
                Require(
                    parts.All(p => Math.Abs(p.Low[a] - parts[0].Low[a]) <= AxisMm && Math.Abs(p.High[a] - parts[0].High[a]) <= AxisMm), FlagPath.Of("name"),
                    $"the copies of '{target.Name}' are in different places along {AxisNames[a]}, and their shape gives no place to put a hole in each from", "write the holes in the model's text");
                return true;
            }

            var middles = across.Select(Middle).ToList();
            string wide;

            if (hole.RadiusMm is { } radius)
            {
                for (var k = 0; k < 2; k++)
                {
                    cut["center" + AxisNames[across[k]].ToUpperInvariant()] = Formula(middles[k]);
                }

                wide = Set("Radius", radius, $"The radius of the hole in '{target.Name}'.");
                cut["radius"] = Formula(wide);
            }
            else
            {
                wide = string.Empty;

                for (var k = 0; k < 2; k++)
                {
                    var letter = AxisNames[across[k]].ToUpperInvariant();
                    var size = wide = Set("Size" + letter, hole.SizeMm![k], $"The size of the hole in '{target.Name}' along {AxisNames[across[k]]}.");

                    cut["min" + letter] = Formula($"{middles[k]} - {size} / 2");
                    cut["max" + letter] = Formula($"{middles[k]} + {size} / 2");
                }
            }

            if (target.Volume)
            {
                var letter = place.Through.ToUpperInvariant();
                var (from, to) = hole.RadiusMm is null ? ("min" + letter, "max" + letter) : ("lower", "upper");

                // The format asks for a cylinder's middle along its own axis too.
                if (hole.RadiusMm is not null)
                {
                    cut["axis"] = place.Through;
                    cut["center" + letter] = MiddleOf(target.Electrode, through) is { } middle ? Formula(middle)
                        : new JsonObject { ["value"] = Tidy(0.5 * (parts[0].Low[through] + parts[0].High[through])), ["unit"] = "mm" };
                }

                // Past each face, so that nothing turns on whether two formulas for one place agree to the last bit.
                if (EndsOf(target.Electrode, through) is ({ } low, { } high))
                {
                    cut[from] = Formula(Sum(low, '-', wide));
                    cut[to] = Formula(Sum(high, '+', wide));
                }
                else
                {
                    _ = Same(through);

                    var (near, far) = (parts[0].Low[through], parts[0].High[through]);

                    cut[from] = new JsonObject { ["value"] = Tidy((2.0 * near) - far), ["unit"] = "mm" };
                    cut[to] = new JsonObject { ["value"] = Tidy((2.0 * far) - near), ["unit"] = "mm" };
                }
            }

            if (target.Electrode["subtract"] is not JsonArray holes)
            {
                target.Electrode["subtract"] = holes = [];
            }

            holes.Add(cut);

            // One that was turned and has been turned back keeps the setting it was turned by, which is there to be typed over or scanned.
            if (target.Volume && HasAngle(target.Electrode) && Square(target))
            {
                if (FollowedBy(target.Electrode) is { } setting)
                {
                    _notes.Add($"the other holes in '{target.Name}' are turned with it by formulas of '{setting}', and this one is not");
                }
                else if (holes.Count > 1)
                {
                    HolesGoWith(target);
                }
                else
                {
                    target.Electrode["holesTurn"] = true;
                }
            }

            _changed.Add(
                $"a {(hole.RadiusMm is { } r ? $"round hole {Said(2.0 * r)} mm across" : $"rectangular hole {Said(hole.SizeMm![0])} by {Said(hole.SizeMm[1])} mm")} "
                + $"cut through {target.Name} along {place.Through}, at {string.Join(", ", across.Select(a => $"{AxisNames[a]} {Said(at[a])}"))} mm");
            _changed.Add($"new settings {string.Join(", ", made)}");

            if (target.Volume && !Square(target))
            {
                _notes.Add($"'{target.Name}' is turned, and the hole is cut where it stands now: it cannot be turned further with this hole in it. One cut before it is turned goes round with it");
            }
        }

        public void Fill(Target target, int? which)
        {
            var holes = Holes(target);

            Require(holes.Count > 0, FlagPath.Of("name"), $"'{target.Name}' has no hole cut in it", "'einzel electrode list' says how many each has");
            Require(
                which is not null || holes.Count == 1, FlagPath.Of("hole"), $"'{target.Name}' has {holes.Count} holes", $"say which with --hole, 1 to {holes.Count}");
            Require(
                which is null || (which >= 1 && which <= holes.Count), FlagPath.Of("hole"), $"'{target.Name}' has no hole {which}",
                holes.Count == 1 ? "it has one" : $"they are numbered 1 to {holes.Count}");

            var hole = holes[(which ?? 1) - 1]!;
            var own = Parameters.Select(p => p.Key).Where(k => Refers(hole, k)).ToList();

            holes.Remove(hole);

            if (holes.Count == 0)
            {
                target.Electrode.Remove("subtract");

                // A box may be at an angle that only one with holes has.
                if ((string?)target.Electrode["shape"] == "mesh")
                {
                    target.Electrode.Remove("holesTurn");
                }
            }

            _changed.Add($"{(which is null ? "the hole" : $"hole {which}")} in {target.Name} filled");
            Sweep(own);
        }

        /// <summary>Where a hole would go through the target.</summary>
        public HolePlace HoleAt(Target target, string? through)
        {
            var (_, low, high) = Parts(target)[0];
            var along = through is not null ? Array.IndexOf(AxisNames, through)
                : target.Volume ? Enumerable.Range(0, 3).MinBy(a => high[a] - low[a]) : 2;
            double[] at = [.. Enumerable.Range(0, 3).Select(a => a < low.Length ? 0.5 * (low[a] + high[a]) : 0.0)];
            int[] across = [.. Enumerable.Range(0, 3).Where(a => a != along)];

            if (target.Volume)
            {
                var (source, way) = (_before.Model!.SourcePosition, _before.Model.SourceDirection);
                double[] from = [1e3 * source.X, 1e3 * source.Y, 1e3 * source.Z], heading = [way.X, way.Y, way.Z];

                // Where the line the ions set off along goes through it, if it does.
                if (heading[along] != 0.0 && (at[along] - from[along]) / heading[along] is >= 0.0 and var far)
                {
                    double[] met = [.. Enumerable.Range(0, 3).Select(a => a == along ? at[a] : Tidy(from[a] + (far * heading[a])))];

                    if (across.All(a => met[a] > low[a] && met[a] < high[a]))
                    {
                        at = met;
                    }
                }
            }

            // Something bent, or a triangle, need not have its middle in it.
            if (MetalOf(target, holes: false) is { } metal && !Meets(metal, [.. at.Select(v => 1e-3 * v)], Parts(target)[0], along, 0.0))
            {
                at = Deepest(metal, low, high, along, at);
            }

            return new HolePlace(AxisNames[along], [.. at.Select(Tidy)], [.. across.Select(a => high[a] - low[a])]);
        }

        // How far a point is from the metal of the first of the target's copies, in meters and less than nothing inside; with or without its holes.
        private Func<double, double, double, double>? MetalOf(Target target, bool holes)
        {
            var several = target.Electrode["repeat"] is not null;

            if (_before.Model!.Fields[target.Element].Solve3D is { } volume)
            {
                var part = volume.Electrodes.First(e => Names(target.Name, several, e.Name));
                part = holes ? part : part with { Holes = [] };
                return part.SignedDistance;
            }

            if (_before.Model.Fields[target.Element].Solve?.Electrodes.FirstOrDefault(e => Names(target.Name, several, e.Name)) is not { } flat)
            {
                return null;
            }

            flat = holes ? flat : flat with { Holes = [] };
            return (x, y, _) => flat.SignedDistance(x, y);
        }

        // Whether metal comes within a distance of a line right through an electrode's box. Each step is as far as there is known to be none.
        private static bool Meets(Func<double, double, double, double> metal, double[] at, (string Name, double[] Low, double[] High) part, int along, double within)
        {
            if (along >= part.Low.Length)
            {
                return metal(at[0], at[1], 0.0) < within;
            }

            var (from, to) = (1e-3 * part.Low[along], 1e-3 * part.High[along]);
            var least = 1e-4 * (to - from);

            for (var s = from; s <= to;)
            {
                double[] p = [.. at];
                p[along] = s;

                var clear = metal(p[0], p[1], p[2]) - within;

                if (clear < 0.0)
                {
                    return true;
                }

                s += Math.Max(clear, least);
            }

            return false;
        }

        // The place furthest inside the metal of an electrode, of a grid through its box, in millimeters.
        private static double[] Deepest(Func<double, double, double, double> metal, double[] low, double[] high, int along, double[] otherwise)
        {
            const int Places = 24;
            var (best, depth) = (otherwise, 0.0);

            for (var n = 0; n < (low.Length == 3 ? Places * Places * Places : Places * Places); n++)
            {
                int[] cell = [n % Places, n / Places % Places, n / (Places * Places)];
                double[] p = [.. Enumerable.Range(0, 3).Select(a => a < low.Length ? low[a] + ((high[a] - low[a]) * (cell[a] + 0.5) / Places) : 0.0)];

                if (metal(1e-3 * p[0], 1e-3 * p[1], 1e-3 * p[2]) is var d && d < depth)
                {
                    (best, depth) = (p, d);
                }
            }

            best = [.. best];

            if (along < low.Length)
            {
                best[along] = otherwise[along];
            }

            return best;
        }

        private List<(string Name, double[] Low, double[] High)> Parts(Target target)
        {
            Require(
                _before.Model is not null, FlagPath.Of("name"),
                $"where '{target.Name}' is is not known while the model does not validate", "put right what 'einzel validate' says first");

            return PartsOf(_before.Model!, target.Element, target.Name, target.Electrode["repeat"] is not null);
        }

        private static JsonArray Holes(Target target) => target.Electrode["subtract"] as JsonArray ?? [];

        // The formula for the middle of an electrode along an axis, or null where its shape or its numbers give none.
        private static string? MiddleOf(JsonObject shape, int axis)
        {
            if (EndsOf(shape, axis) is not ({ } low, { } high))
            {
                return null;
            }

            // As an electrode added is written: a middle, and half its size either way.
            const string LessHalf = " - ", MoreHalf = " + ";

            return low.IndexOf(LessHalf, StringComparison.Ordinal) is > 0 and var i && low[..i] is var middle && middle.All(char.IsLetterOrDigit)
                && low[(i + LessHalf.Length)..] is var half && !AddsUp(half) && high == middle + MoreHalf + half
                ? middle : $"({Sum(low, '+', high)}) / 2";
        }

        // Whether a formula has a term added or taken away outside brackets, which would be of the middle and not of the size.
        private static bool AddsUp(string formula)
        {
            var deep = 0;

            foreach (var c in formula)
            {
                deep += c switch { '(' => 1, ')' => -1, _ => 0 };

                if (deep == 0 && c is '+' or '-')
                {
                    return true;
                }
            }

            return false;
        }

        // A bare 0 stands for a length where it is the whole of a formula and nowhere in one.
        private static string Sum(string first, char sign, string second)
        {
            static string Whole(string formula) => formula.All(char.IsLetterOrDigit) ? formula : $"({formula})";

            return ExpressionEvaluator.IsZero(second) ? first
                : !ExpressionEvaluator.IsZero(first) ? $"{Whole(first)} {sign} {Whole(second)}"
                : sign == '-' ? "-" + Whole(second) : second;
        }

        // The formulas an electrode ends by along an axis, or nulls where its shape or its numbers give none.
        private static (string? Low, string? High) EndsOf(JsonObject shape, int axis)
        {
            var letter = AxisNames[axis].ToUpperInvariant();
            var lies = ((string?)shape["axis"] ?? "z") == AxisNames[axis];

            string? Written(string key) => Formula(shape[key]);

            (string?, string?) Between(string low, string high) => Written(low) is { } a && Written(high) is { } b ? (a, b) : (null, null);

            (string?, string?) Round() => Written("center" + letter) is { } middle && Written("radius") is { } radius
                ? (Sum(middle, '-', radius), Sum(middle, '+', radius)) : (null, null);

            return (string?)shape["shape"] switch
            {
                "rectangle" or "box" => Between("min" + letter, "max" + letter),
                "cylinder" when !lies => Round(),
                "cylinder" or "prism" when lies => Between("lower", "upper"),
                "disk" or "sphere" => Round(),
                _ => (null, null),
            };
        }
    }
}
