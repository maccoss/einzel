using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>What a change to the planes ions are recorded at would do, or did.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Action">add, rename or remove.</param>
/// <param name="Name">The plane's name, after the change.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed, a line each.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record PlaneEditOutcome(
    string ModelPath, string Action, string Name, bool Applied, IReadOnlyList<string> Changed, IReadOnlyList<EinzelError> Errors);

/// <summary>
/// Adds, names and removes the planes ions are recorded at as they cross: <c>einzel plane</c>, and the window's Flight settings.
/// </summary>
/// <remarks>
/// A detector ends a flight, so it says what the ions were doing in one place. These are for everywhere else, and what they record
/// is what another model can start its ions from. Where each is and the way it faces are settings (<see cref="ModelSettings"/>).
/// </remarks>
public static class PlaneCommand
{
    /// <summary>The planes a model records its ions at.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>Their names, in order.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static IReadOnlyList<string> Names(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        return [.. (ModelJson.Parse(File.ReadAllText(modelPath)).Record?.Planes ?? []).Select((plane, i) => NameOf(plane?.Name, i))];
    }

    /// <summary>Adds a plane.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="atMm">A point on it, or null for half way to the detector from the source, or from the last plane on that way.</param>
    /// <param name="facing">Which way is through it, or null for toward the detector, parallel to it.</param>
    /// <param name="name">What to call it, or null for a name none has.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, PlaneEditOutcome Outcome) Add(
        string modelPath, IReadOnlyList<double>? atMm = null, IReadOnlyList<double>? facing = null, string? name = null)
    {
        var edit = new Editing(modelPath);

        name ??= Enumerable.Range(edit.Planes.Count + 1, edit.Planes.Count + 1)
            .Select(n => string.Create(CultureInfo.InvariantCulture, $"plane {n}")).First(n => !edit.Taken(n));
        edit.Free(name);

        if (atMm is null || facing is null)
        {
            var (middle, way) = edit.HalfWay();
            (atMm, facing) = (atMm ?? middle, facing ?? way);
        }

        edit.Planes.Add((JsonNode)new JsonObject
        {
            ["name"] = name,
            ["planePoint"] = new JsonObject { ["value"] = Three(atMm), ["unit"] = "mm" },
            ["normal"] = new JsonObject { ["value"] = Three(facing) },
        });
        edit.Say($"added {name}, at {Said(atMm)} mm, facing {Said(facing)}");

        return edit.Finish("add", name);
    }

    /// <summary>Gives a plane another name, which its crossings are reported by.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="plane">Which, by name or by number from 1.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such plane, or another has the name.</exception>
    public static (string Text, PlaneEditOutcome Outcome) Rename(string modelPath, string plane, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var edit = new Editing(modelPath);
        var at = edit.Find(plane);
        var was = edit.NameAt(at);

        if (name != was)
        {
            edit.Free(name);
            edit.Planes[at]!["name"] = name;
            edit.Say($"called {was} {name}");
        }

        return edit.Finish("rename", name);
    }

    /// <summary>Removes a plane.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="plane">Which, by name or by number from 1.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such plane.</exception>
    public static (string Text, PlaneEditOutcome Outcome) Remove(string modelPath, string plane)
    {
        var edit = new Editing(modelPath);
        var at = edit.Find(plane);
        var name = edit.NameAt(at);

        edit.Planes.RemoveAt(at);
        edit.Say($"removed {name}");

        return edit.Finish("remove", name);
    }

    private static string NameOf(string? name, int at) =>
        string.IsNullOrWhiteSpace(name) ? string.Create(CultureInfo.InvariantCulture, $"plane {at + 1}") : name;

    // Adding nothing makes the zero that a turn of -1 left negative an ordinary one.
    private static JsonArray Three(IReadOnlyList<double> at) => new(at[0] + 0.0, at[1] + 0.0, at[2] + 0.0);

    private static string Said(IReadOnlyList<double> at) =>
        string.Join(", ", at.Select(c => (c + 0.0).ToString("0.######", CultureInfo.InvariantCulture)));

    private static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = FlagPath.Of(flag),
        Constraint = constraint,
        Suggestion = suggestion,
    });

    private sealed class Editing
    {
        private readonly string _path;
        private readonly JsonObject _root;
        private readonly ModelValidation _before;
        private readonly List<string> _changed = [];

        public Editing(string modelPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

            _path = Path.GetFullPath(modelPath);

            var document = ModelJson.Parse(File.ReadAllText(_path));

            _before = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));
            _root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();
            Planes = _root["record"]?["planes"] as JsonArray ?? [];
        }

        public JsonArray Planes { get; }

        public string NameAt(int at) => NameOf((string?)Planes[at]?["name"], at);

        public bool Taken(string name) => Enumerable.Range(0, Planes.Count).Any(i => NameAt(i) == name);

        public void Say(string line) => _changed.Add(line);

        public void Free(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Taken(name))
            {
                throw Refused(
                    "name",
                    string.IsNullOrWhiteSpace(name) ? "what crosses a plane is reported by its name" : $"the model has a plane called '{name}' already",
                    "give this one another name");
            }
        }

        public int Find(string plane)
        {
            ArgumentNullException.ThrowIfNull(plane);

            if (ByNumber.Find(plane, Planes.Count, marked: true) is { } said)
            {
                return said;
            }

            var named = Enumerable.Range(0, Planes.Count).Where(i => NameAt(i) == plane).ToList();

            if (named.Count == 1)
            {
                return named[0];
            }

            if (ByNumber.Find(plane, Planes.Count, marked: false) is { } place)
            {
                return place;
            }

            throw Refused(
                "plane",
                named.Count == 0 ? $"the model has no plane called '{plane}'" : $"{named.Count} planes are called '{plane}'",
                Planes.Count == 0
                    ? "add one with 'einzel plane add'"
                    : "it has " + string.Join(", ", Enumerable.Range(0, Planes.Count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i + 1} {NameAt(i)}"))));
        }

        /// <summary>
        /// The middle of what is left of the way from the source to the detector past the planes already on it, and the way
        /// through one lying as the detector does. Where source and detector are one place, a little ahead of it.
        /// </summary>
        public (double[] Middle, double[] Way) HalfWay()
        {
            if (_before.Model is not { } model)
            {
                throw new EinzelException(_before.Errors);
            }

            var way = model.DetectorPoint - model.SourcePosition;
            var far = way.Length > 1e-6;
            var direction = far ? way / way.Length : model.SourceDirection;

            // On top of another it would record the same ions again and be drawn as one with it.
            var past = model.RecordingPlanes
                .Select(plane => Vec3.Dot(plane.Point - model.SourcePosition, way) / way.LengthSquared)
                .Where(part => part is > 0.0 and < 1.0)
                .DefaultIfEmpty(0.0)
                .Max();
            var middle = model.SourcePosition + (far ? way * (0.5 * (past + 1.0)) : direction * (0.01 * (Planes.Count + 1)));

            // A source a little off the axis would tilt it. The detector says how a plane across the beam lies, unless the
            // straight way to it runs along it, as it does where the ions turn round on the way.
            if (Vec3.Dot(model.DetectorNormal, direction) < -0.5)
            {
                direction = model.DetectorNormal * -1.0;
            }

            return (
                [Math.Round(middle.X * 1e3, 6), Math.Round(middle.Y * 1e3, 6), Math.Round(middle.Z * 1e3, 6)],
                [Math.Round(direction.X, 6), Math.Round(direction.Y, 6), Math.Round(direction.Z, 6)]);
        }

        public (string Text, PlaneEditOutcome Outcome) Finish(string action, string name)
        {
            if (Planes.Count == 0)
            {
                _root.Remove("record");
            }
            else if (Planes.Parent is null)
            {
                _root["record"] = new JsonObject { ["planes"] = Planes };
            }

            var document = ModelJson.Parse(_root.ToJsonString());
            var after = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));
            var applied = after.IsValid || !_before.IsValid;

            return (ModelJson.Write(document), new PlaneEditOutcome(_path, action, name, applied, applied ? _changed : [], after.Errors));
        }
    }
}
