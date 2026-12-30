using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

using static Einzel.Commands.Refusal;

namespace Einzel.Commands;

/// <summary>
/// Adds and removes a magnet, a box with the same magnetic field all through it: <c>einzel magnet</c>, and the window's Field settings.
/// </summary>
/// <remarks>
/// How strong it is and where its sides are is settings (<see cref="ModelSettings"/>), and it is moved as a detector is (<see cref="PlaceCommand"/>).
/// The format gives a field no name, so magnets go by their number among the magnets.
/// </remarks>
public static class MagnetCommand
{
    // What a magnet added with nothing said turns the model's ion by, as the sine of the angle: 30 degrees.
    private const double Bend = 0.5;

    // For an ion that starts at rest, whose bend cannot be worked out.
    private const double OrdinaryTesla = 0.1;

    /// <summary>The magnets of a model.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>What each is called, in order.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static IReadOnlyList<string> Names(string modelPath) => [.. Fields(modelPath).Select((_, at) => NameAt(at))];

    /// <summary>Which of a model's fields each magnet is, counted from 1 as the names of its settings count them.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>The number of each, in order.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static IReadOnlyList<int> Fields(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        return [.. (ModelJson.Parse(File.ReadAllText(modelPath)).Fields ?? []).Select((f, at) => (IsMagnet(f?.Type), at + 1)).Where(f => f.Item1).Select(f => f.Item2)];
    }

    /// <summary>Adds a magnet.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="tesla">Its flux density along x, y and z, or null for one that turns the model's ion by about 30 degrees.</param>
    /// <param name="fromMm">The box's lowest corner, or null for a cube half way from the source to the detector.</param>
    /// <param name="toMm">Its highest corner; given with <paramref name="fromMm"/> or not at all.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, NamedEditOutcome Outcome) Add(
        string modelPath, IReadOnlyList<double>? tesla = null, IReadOnlyList<double>? fromMm = null, IReadOnlyList<double>? toMm = null)
    {
        if (fromMm is null != toMm is null)
        {
            throw Refused(fromMm is null ? "from-mm" : "to-mm", "a box has two corners, and one was given", "give both, or neither for a box half way to the detector");
        }

        if (tesla is not null && (tesla.Count != 3 || !tesla.All(double.IsFinite) || tesla.All(b => b == 0.0)))
        {
            throw Refused("tesla", "a magnet's field is how strong it is along x, y and z, and not nothing along all three", "give x,y,z such as 0,0,0.1");
        }

        if (fromMm is not null && !(fromMm.Count == 3 && toMm!.Count == 3 && fromMm.Zip(toMm, (a, b) => double.IsFinite(a) && double.IsFinite(b) && a < b).All(ok => ok)))
        {
            throw Refused("to-mm", "each side of the box has to be past the one across from it", "give the lowest corner with --from-mm and the highest with --to-mm");
        }

        return new Editing(modelPath).Add(tesla, fromMm, toMm);
    }

    /// <summary>Removes a magnet.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="magnet">Which, as <c>magnet 1</c> or by number from 1.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such magnet.</exception>
    public static (string Text, NamedEditOutcome Outcome) Remove(string modelPath, string magnet)
    {
        ArgumentNullException.ThrowIfNull(magnet);

        return new Editing(modelPath).Remove(magnet);
    }

    /// <summary>What the magnets of a compiled model are marked by in the picture; one that fills all space has no sides to mark.</summary>
    /// <param name="model">The model.</param>
    /// <returns>Each with its box, in order.</returns>
    internal static IReadOnlyList<MagnetMark> Marks(CompiledModel model)
    {
        var marks = new List<MagnetMark>();
        var number = 0;

        foreach (var (field, at) in model.Fields.Select((field, at) => (field, at)).Where(f => f.field.IsMagnetic))
        {
            number++;

            if ((field.ImportedFlux?.Box(field.ImportedOffset) ?? field.Region) is not { } box)
            {
                continue;
            }

            var read = field.ImportedFlux is not null;
            var strength = read ? field.ImportedFlux!.PeakTesla : field.FluxDensity.Length;

            marks.Add(new MagnetMark(
                NameAt(number - 1), at,
                [1e3 * box.MinX, 1e3 * box.MinY, 1e3 * box.MinZ], [1e3 * box.MaxX, 1e3 * box.MaxY, 1e3 * box.MaxZ],
                read || strength == 0.0 ? null : [field.FluxDensity.X / strength, field.FluxDensity.Y / strength, field.FluxDensity.Z / strength],
                strength,
                read || strength == 0.0 || model.LaunchSpeedSi() == 0.0 ? null : 1e3 * Radius(model, strength))
            {
                FromFile = read,
            });
        }

        return marks;
    }

    /// <summary>What a magnet is called.</summary>
    /// <param name="at">Its place among the magnets, from 0.</param>
    /// <returns>Its name.</returns>
    internal static string NameAt(int at) => NamedListEditing.NameOf(null, "magnet", at);

    /// <summary>One magnet of a document.</summary>
    /// <param name="root">The document.</param>
    /// <param name="which">Which, as <c>magnet 1</c> or by number from 1.</param>
    /// <returns>Its field element, and what it is called.</returns>
    /// <exception cref="EinzelException">There is no such magnet.</exception>
    internal static (JsonObject Field, string Called) Find(JsonObject root, string which)
    {
        var magnets = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => IsMagnet((string?)f["type"])).ToList();
        var named = Enumerable.Range(0, magnets.Count).Where(i => NameAt(i) == which).Select(i => (int?)i).FirstOrDefault();

        return (named ?? ByNumber.Find(which, magnets.Count, marked: true) ?? ByNumber.Find(which, magnets.Count, marked: false)) is { } at
            ? (magnets[at], NameAt(at))
            : throw (magnets.Count == 0
                ? Refused("magnet", "the model has no magnet", "add one with 'einzel magnet add'")
                : Refused("magnet", $"the model has no magnet called '{which}'", "it has " + string.Join(", ", Enumerable.Range(0, magnets.Count).Select(NameAt))));
    }

    private static bool IsMagnet(string? type) => type is "uniformMagnetic" or "importedMagnetic";

    // The circle the model's ion goes round in, at the speed it is launched at and square to the field.
    private static double Radius(CompiledModel model, double tesla) =>
        model.MassSi * model.LaunchSpeedSi() / (Math.Abs(model.ChargeSi) * tesla);

    private sealed class Editing(string modelPath) : ModelEditing(modelPath)
    {
        public (string Text, NamedEditOutcome Outcome) Add(IReadOnlyList<double>? tesla, IReadOnlyList<double>? fromMm, IReadOnlyList<double>? toMm)
        {
            if (Before.Model is not { } model)
            {
                throw new EinzelException(Before.Errors);
            }

            var way = model.DetectorPoint - model.SourcePosition;
            var far = way.Length > 1e-6;
            var direction = model.SourceDirection.Normalized();

            if (fromMm is null)
            {
                // As wide every way as a third of the way there, so there is flight before it and after it.
                var side = Tidy(far ? 1e3 * way.Length / 3.0 : 20.0);
                var middle = model.SourcePosition + (far ? way * 0.5 : direction * (1e-3 * side));

                double[] at = [1e3 * middle.X, 1e3 * middle.Y, 1e3 * middle.Z];
                fromMm = [.. at.Select(m => Math.Round(m - (0.5 * side), 3))];
                toMm = [.. at.Select(m => Math.Round(m + (0.5 * side), 3))];
            }

            if (tesla is null)
            {
                // Out of the picture as it is first seen, unless the ions go that way.
                var along = Math.Abs(direction.Z) < 0.8 ? 2 : 1;
                double[] d = [direction.X, direction.Y, direction.Z];
                var most = Enumerable.Range(0, 3).MaxBy(a => Math.Abs(d[a]));
                var through = 1e-3 * (toMm![most] - fromMm[most]);
                var strength = model.LaunchSpeedSi() > 0.0 ? Tidy(Bend * Radius(model, 1.0) / through) : OrdinaryTesla;

                tesla = [.. Enumerable.Range(0, 3).Select(a => a == along ? strength : 0.0)];
            }

            var fields = Root["fields"] as JsonArray ?? [];

            if (fields.Parent is null)
            {
                Root["fields"] = fields;
            }

            var name = NameAt(fields.OfType<JsonObject>().Count(f => IsMagnet((string?)f["type"])));
            var region = new JsonObject();

            for (var axis = 0; axis < 3; axis++)
            {
                region["min" + "XYZ"[axis]] = new JsonObject { ["value"] = fromMm[axis] + 0.0, ["unit"] = "mm" };
                region["max" + "XYZ"[axis]] = new JsonObject { ["value"] = toMm![axis] + 0.0, ["unit"] = "mm" };
            }

            fields.Add((JsonNode)new JsonObject
            {
                ["type"] = "uniformMagnetic",
                ["fluxDensity"] = new JsonObject { ["value"] = new JsonArray(tesla[0] + 0.0, tesla[1] + 0.0, tesla[2] + 0.0), ["unit"] = "T" },
                ["region"] = region,
            });
            Say($"added {name}, from {Said(fromMm)} to {Said(toMm!)} mm, {Said(tesla)} T");

            return Finish("add", name);
        }

        public (string Text, NamedEditOutcome Outcome) Remove(string which)
        {
            var (field, called) = Find(Root, which);
            var fields = field.Parent!.AsArray();

            fields.Remove(field);

            if (fields.Count == 0)
            {
                // A model has at least one, and space with nothing in it is one.
                fields.Add((JsonNode)new JsonObject { ["type"] = "fieldFree" });
            }

            Say($"removed {called}");

            return Finish("remove", called);
        }

        private (string Text, NamedEditOutcome Outcome) Finish(string action, string name)
        {
            var (text, applied, changed, errors) = Finished();

            return (text, new NamedEditOutcome(ModelPath, action, name, applied, changed, errors));
        }

        // To two figures: what was worked out is a place to start from, and is read as one.
        private static double Tidy(double value) => double.Parse(value.ToString("G2", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        private static string Said(IReadOnlyList<double> at) => string.Join(", ", at.Select(c => (c + 0.0).ToString("0.######", CultureInfo.InvariantCulture)));
    }
}
