using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Io;

using static Einzel.Commands.Refusal;

namespace Einzel.Commands;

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

        return [.. (ModelJson.Parse(File.ReadAllText(modelPath)).Record?.Planes ?? []).Select((plane, i) => NamedListEditing.NameOf(plane?.Name, "plane", i))];
    }

    /// <summary>Adds a plane.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="atMm">A point on it, or null for half way to the detector from the source, or from the last plane on that way.</param>
    /// <param name="facing">Which way is through it, or null for toward the detector, parallel to it.</param>
    /// <param name="name">What to call it, or null for a name none has.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, NamedEditOutcome Outcome) Add(
        string modelPath, IReadOnlyList<double>? atMm = null, IReadOnlyList<double>? facing = null, string? name = null)
    {
        var edit = new Editing(modelPath);

        name ??= edit.Unused();
        edit.Free(name);

        if (atMm is null || facing is null)
        {
            var (middle, way) = edit.HalfWay();
            (atMm, facing) = (atMm ?? middle, facing ?? way);
        }

        edit.Items.Add((JsonNode)new JsonObject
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
    public static (string Text, NamedEditOutcome Outcome) Rename(string modelPath, string plane, string name) =>
        new Editing(modelPath).Rename(plane, name);

    /// <summary>Removes a plane.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="plane">Which, by name or by number from 1.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such plane.</exception>
    public static (string Text, NamedEditOutcome Outcome) Remove(string modelPath, string plane)
    {
        var edit = new Editing(modelPath);

        return edit.Finish("remove", edit.TakeOut(plane));
    }

    // Adding nothing makes the zero that a turn of -1 left negative an ordinary one.
    private static JsonArray Three(IReadOnlyList<double> at) => new(at[0] + 0.0, at[1] + 0.0, at[2] + 0.0);

    private static string Said(IReadOnlyList<double> at) =>
        string.Join(", ", at.Select(c => (c + 0.0).ToString("0.######", CultureInfo.InvariantCulture)));

    private sealed class Editing(string modelPath) : NamedListEditing(modelPath, "plane", "a", "what crosses a plane is reported by its name")
    {
        private JsonArray? _planes;

        public override JsonArray Items => _planes ??= Root["record"]?["planes"] as JsonArray ?? [];

        protected override EinzelException NoneOf(string which) =>
            Refused("plane", $"the model has no plane called '{which}'", "add one with 'einzel plane add'");

        /// <summary>
        /// The middle of what is left of the way from the source to the detector past the planes already on it, and the way
        /// through one lying as the detector does. Where source and detector are one place, a little ahead of it.
        /// </summary>
        public (double[] Middle, double[] Way) HalfWay()
        {
            if (Before.Model is not { } model)
            {
                throw new EinzelException(Before.Errors);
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
            var middle = model.SourcePosition + (far ? way * (0.5 * (past + 1.0)) : direction * (0.01 * (Items.Count + 1)));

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

        public override (string Text, NamedEditOutcome Outcome) Finish(string action, string name)
        {
            if (Items.Count == 0)
            {
                Root.Remove("record");
            }
            else if (Items.Parent is null)
            {
                Root["record"] = new JsonObject { ["planes"] = Items };
            }

            return base.Finish(action, name);
        }
    }
}
