using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>One copy of a ring in a volume, or of a part of one, as it is before it is turned.</summary>
/// <param name="Name">The copy's name.</param>
/// <param name="Metal">What the model makes of it.</param>
internal sealed record RingPart(string Name, CompiledElectrode3D Metal)
{
    /// <summary>The axis it runs along: 0, 1 or 2.</summary>
    public int Along => (int)Metal.Axis;

    /// <summary>The radius of its bore, in millimeters.</summary>
    public double InnerMm => 1e3 * Metal.Vertices.Min(v => v.X);

    /// <summary>How far out from its axis it goes, in millimeters.</summary>
    public double OuterMm => 1e3 * Metal.Vertices.Max(v => v.X);

    /// <summary>Whether it goes all the way round.</summary>
    public bool Whole => Metal.ToHalfTurns - Metal.FromHalfTurns >= 2.0;

    /// <summary>The way out from its axis to the middle of its metal, along x, y and z.</summary>
    public double[] Outward
    {
        get
        {
            var (a, b) = ElectrodeCommand.Across(Along);
            var middle = 0.5 * (Metal.FromHalfTurns + Metal.ToHalfTurns);
            var way = new double[3];
            (way[a], way[b]) = (double.CosPi(middle), double.SinPi(middle));
            return way;
        }
    }

    /// <summary>The middle of its axis, in millimeters.</summary>
    public double[] OnItsAxis
    {
        get
        {
            double[] at = [1e3 * Metal.CenterX, 1e3 * Metal.CenterY, 1e3 * Metal.CenterZ];
            at[Along] += 0.5e3 * (Metal.Vertices.Min(v => v.Y) + Metal.Vertices.Max(v => v.Y));
            return at;
        }
    }

    /// <summary>The box round it with one of its radii changed.</summary>
    /// <param name="face">Which: <see cref="ElectrodeCommand.Radius"/> or <see cref="ElectrodeCommand.Inside"/>, or any other for as it is.</param>
    /// <param name="growMm">How much more metal there is at it, in millimeters.</param>
    /// <returns>Its lowest and highest corners, in millimeters.</returns>
    public (double[] Low, double[] High) Box(string? face, double growMm)
    {
        var outer = Metal.Vertices.Max(v => v.X);
        var b = (Metal with
        {
            Vertices = [.. Metal.Vertices.Select(v => (v.X == outer
                ? v.X + (face == ElectrodeCommand.Radius ? 1e-3 * growMm : 0.0)
                : Math.Max(0.0, v.X - (face == ElectrodeCommand.Inside ? 1e-3 * growMm : 0.0)), v.Y))],
            Holes = [],
        }).Bounds;

        return ([1e3 * b.MinX, 1e3 * b.MinY, 1e3 * b.MinZ], [1e3 * b.MaxX, 1e3 * b.MaxY, 1e3 * b.MaxZ]);
    }
}

/// <summary>A ring in a volume, or a part of one: a rectangle swept about an axis.</summary>
public static partial class ElectrodeCommand
{
    /// <summary>What a rectangle swept about an axis of a volume is called when it is added; the document calls it a <c>revolve</c>.</summary>
    public const string Ring = "ring";

    /// <summary>The face of a ring in a volume that is its bore.</summary>
    public const string Inside = "bore";

    /// <summary>The numbers that make a swept outline a ring, by the side each places.</summary>
    /// <param name="Inner">The two that say how wide its bore is.</param>
    /// <param name="Outer">The two that say how far out it goes.</param>
    /// <param name="Low">The two at its lower end.</param>
    /// <param name="High">The two at its upper end.</param>
    private sealed record RingSides(JsonObject[] Inner, JsonObject[] Outer, JsonObject[] Low, JsonObject[] High);

    /// <summary>The sides of a swept outline that is a rectangle square to its axis; null for any other, and where its numbers do not work out.</summary>
    private static RingSides? SidesOf(JsonObject shape, Func<JsonObject, double?> at)
    {
        const double Alike = 1e-12;

        if ((string?)shape["shape"] != "revolve" || shape["vertices"] is not JsonArray { Count: 4 } written)
        {
            return null;
        }

        var corners = new List<(JsonObject X, JsonObject Y, double R, double H)>();

        foreach (var one in written)
        {
            if (one is not JsonObject corner || corner["count"] is not null || corner["x"] is not JsonObject x || corner["y"] is not JsonObject y
                || at(x) is not { } r || at(y) is not { } h)
            {
                return null;
            }

            corners.Add((x, y, r, h));
        }

        var (inner, outer) = (corners.Min(c => c.R), corners.Max(c => c.R));
        var (low, high) = (corners.Min(c => c.H), corners.Max(c => c.H));

        // Each corner of the rectangle once, and in order round it: the same four crossed over are two triangles.
        bool Same(double a, double b) => Math.Abs(a - b) <= Alike;
        var square = outer - inner > Alike && high - low > Alike
            && corners.All(c => (Same(c.R, inner) || Same(c.R, outer)) && (Same(c.H, low) || Same(c.H, high)))
            && Enumerable.Range(0, 4).All(i => Same(corners[i].R, corners[(i + 1) % 4].R) != Same(corners[i].H, corners[(i + 1) % 4].H));

        return !square ? null : new RingSides(
            [.. corners.Where(c => Same(c.R, inner)).Select(c => c.X)], [.. corners.Where(c => Same(c.R, outer)).Select(c => c.X)],
            [.. corners.Where(c => Same(c.H, low)).Select(c => c.Y)], [.. corners.Where(c => Same(c.H, high)).Select(c => c.Y)]);
    }

    /// <summary>The numbers that place one face of a ring, the ones across from it, and which way along them is outward; null where it has no such face.</summary>
    private static (JsonObject[] Goes, JsonObject[] Stays, int Outward)? RingFace(JsonObject shape, RingSides sides, string face)
    {
        var along = (string?)shape["axis"] ?? "z";

        return face == Radius ? (sides.Outer, sides.Inner, 1)
            : face == Inside ? (sides.Inner, sides.Outer, -1)
            : face == "low-" + along ? (sides.Low, sides.High, -1)
            : face == "high-" + along ? (sides.High, sides.Low, 1)
            : null;
    }

    private static List<RingPart> RingsOf(CompiledModel model, int element, string name, bool repeated) =>
        [.. (model.Fields[element].Solve3D?.Electrodes ?? []).Where(e => Names(name, repeated, e.Name)).Select(e => new RingPart(e.Name, e.Unturned(aboutMiddle: true)))];

    // The faces of a ring that can be moved by themselves; one that reaches its axis has no bore.
    private static IReadOnlyList<string> RingFaces(JsonObject solve, JsonObject shape, RingSides sides, bool solid) =>
        Turned(solve) || Stuck(shape) ? [] : [.. Faces.Where(f => RingFace(shape, sides, f) is not null && !(solid && f == Inside))];

    // What a number of an electrode comes to for the first of its copies, in meters; null where it does not work out.
    private static double? ValueOf(JsonObject quantity, IReadOnlyDictionary<string, Quantity> known, JsonObject electrode)
    {
        if ((string?)quantity["expression"] is not { } expression)
        {
            return (double?)quantity["value"] * UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty).SiFactor;
        }

        var scope = new Dictionary<string, Quantity>(known, StringComparer.Ordinal);

        if (electrode["repeat"] is JsonObject repeat)
        {
            scope[(string?)repeat["index"] ?? "index"] = Quantity.From(0, "1");
        }

        try
        {
            return ExpressionEvaluator.Evaluate(expression, scope, "/electrode").SiValue;
        }
        catch (EinzelException)
        {
            return null;
        }
    }

    private sealed partial class Editing
    {
        // A rectangle swept about an axis. Where it is along that axis is in its outline, so that its ends are written as a cylinder's are and are moved by the same rule.
        private Target AddRing(NewElectrode wanted, int element, JsonObject solve)
        {
            Require(
                wanted.AtMm.Count == 3 && wanted.AtMm.All(double.IsFinite), FlagPath.Of("at-mm"), "the middle is 3 numbers here", "give x,y,z in millimeters: the middle of the ring's axis");
            Require(wanted.File is null, FlagPath.Of("file"), "a ring is not read from a file", "a part that is has --shape mesh");
            Require(
                wanted is { InnerMm: >= 0.0, OuterMm: { } far } && double.IsFinite(far) && far > wanted.InnerMm, FlagPath.Of("outer-mm"),
                "a ring goes from an inner radius to a larger outer one", "give both, --inner-mm and --outer-mm, neither less than 0");

            var along = Array.IndexOf(AxisNames, wanted.Axis);

            Require(along >= 0, FlagPath.Of("axis"), "a ring's axis runs along x, y or z", "give --axis");
            Require(
                wanted.LengthMm is { } long_ && double.IsFinite(long_) && long_ > 0.0, FlagPath.Of("length-mm"), "a ring needs a length along its axis", "give --length-mm, a positive length in millimeters");
            Require(
                wanted.FromDegrees is null == wanted.ToDegrees is null, FlagPath.Of(wanted.FromDegrees is null ? "from-deg" : "to-deg"),
                "a part of a ring goes from one angle to another", "give both, or neither for a whole ring");

            var sweep = Math.Abs((wanted.ToDegrees ?? 360.0) - (wanted.FromDegrees ?? 0.0));

            Require(
                sweep is > 0.0 and <= 360.0, FlagPath.Of("to-deg"), "a ring goes more than no way round, and no more than once",
                "give two angles in degrees that are different and no more than 360 apart");

            var name = wanted.Name ?? FreshName(solve, Ring);
            var stem = Stem(name);

            Require(!string.IsNullOrWhiteSpace(name), FlagPath.Of("name"), "an electrode's name cannot be blank", "give a word");
            RequireFree(solve, name);

            string Its(string what, double value, string unit, string about)
            {
                var setting = Unused(stem + what);
                Parameters[setting] = Setting(value, unit, about);
                return setting;
            }

            var electrode = new JsonObject { ["name"] = name, ["shape"] = "revolve", ["axis"] = AxisNames[along] };
            string[] middle = [.. Enumerable.Range(0, 3).Select(a => Its("Center" + AxisNames[a].ToUpperInvariant(), wanted.AtMm[a], "mm", $"The middle of the axis of '{name}' along {AxisNames[a]}."))];

            foreach (var axis in Enumerable.Range(0, 3).Where(a => a != along))
            {
                electrode["center" + AxisNames[axis].ToUpperInvariant()] = Formula(middle[axis]);
            }

            var inner = Its("InnerRadius", wanted.InnerMm!.Value, "mm", $"The radius of the bore of '{name}'.");
            var outer = Its("OuterRadius", wanted.OuterMm!.Value, "mm", $"How far '{name}' reaches from its axis.");
            var length = Its("Length", wanted.LengthMm!.Value, "mm", $"The length of '{name}'.");

            JsonObject Corner(string radius, char way) => new() { ["x"] = Formula(radius), ["y"] = Formula($"{middle[along]} {way} {length} / 2") };

            electrode["vertices"] = new JsonArray(Corner(inner, '-'), Corner(outer, '-'), Corner(outer, '+'), Corner(inner, '+'));

            // All the way round is what the format means by saying nothing.
            if (sweep < 360.0)
            {
                electrode["fromHalfTurns"] = Formula($"{Its("BeginsAt", wanted.FromDegrees!.Value, "deg", $"Where '{name}' begins, round its axis.")} / {PerHalfTurn}");
                electrode["toHalfTurns"] = Formula($"{Its("EndsAt", wanted.ToDegrees!.Value, "deg", $"Where '{name}' ends, round its axis.")} / {PerHalfTurn}");
            }

            var potential = Unused(stem + "Potential");
            Parameters[potential] = Held(wanted.Volts, $"The potential of '{name}'.");
            electrode["potential"] = Formula(potential);

            Append(solve, electrode);
            _changed.Add($"new {(sweep < 360.0 ? "part of a ring" : Ring)} {name}, set by {string.Join(", ", Parameters.Select(p => p.Key).Where(k => Uses(k) > 0 && Refers(electrode, k)))}");

            return new Target(element, true, solve, electrode, name);
        }
    }
}
