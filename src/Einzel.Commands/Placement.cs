using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>A position in a model that is written as a formula.</summary>
/// <param name="Expression">The formula.</param>
/// <param name="Rewrite">Puts another in its place.</param>
/// <param name="Index">What counts its vertices, where it stands for several.</param>
/// <param name="Count">How many it stands for.</param>
internal sealed record WrittenPlace(string Expression, Action<string> Rewrite, string? Index = null, int Count = 1);

/// <summary>Moves something whose position is written as formulas, and leaves it written as formulas.</summary>
/// <remarks>
/// One rule for everything that can be dragged in the picture: an electrode, the ion source, a detector, a recording plane.
/// Where one free setting places it along an axis and nothing else in the document uses it, that setting is changed.
/// Where its two ends each have such a setting, both are. Otherwise it is given a shift of its own, a setting added to each formula that places it, which the next move then finds.
/// </remarks>
internal static class Placement
{
    /// <summary>Moves it along one axis.</summary>
    /// <param name="root">The document, which is changed.</param>
    /// <param name="values">What each setting comes to, or null where they do not work out.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="stem">What the name of a setting of its own starts with.</param>
    /// <param name="axis">Which axis: 0, 1 or 2.</param>
    /// <param name="by">How far, in meters.</param>
    /// <param name="written">The formulas that place it along that axis; none where numbers did, and were changed.</param>
    /// <param name="repeat">What counts its copies, where it is repeated.</param>
    /// <param name="copies">How many there are.</param>
    /// <returns>What changed, a line each.</returns>
    internal static IReadOnlyList<string> Move(
        JsonObject root, IReadOnlyDictionary<string, Quantity>? values, string name, string stem, int axis, double by,
        IReadOnlyList<WrittenPlace> written, string? repeat = null, int copies = 1)
    {
        var letter = "xyz"[axis];
        var said = $"{name} {Said(1e3 * by)} mm along {letter}";

        return written.Count == 0
            ? [$"{said}: its position is written as numbers, which were changed"]
            : Change(
                root, values, said, stem + "Shift" + char.ToUpperInvariant(letter), $"How far '{name}' has been moved along {letter} from where the model's other settings put it.",
                $"added to the formulas that place {name}", by, written, repeat, copies);
    }

    /// <summary>Makes what some formulas come to larger by a length, by the one setting that does that and nothing else, or by one of its own.</summary>
    /// <param name="root">The document, which is changed.</param>
    /// <param name="values">What each setting comes to, or null where they do not work out.</param>
    /// <param name="said">What is being done, for the lines that say what changed.</param>
    /// <param name="own">What a setting of its own is called.</param>
    /// <param name="about">What that setting says of itself.</param>
    /// <param name="added">What it was added to.</param>
    /// <param name="by">How much, in meters.</param>
    /// <param name="written">The formulas.</param>
    /// <param name="repeat">What counts its copies, where it is repeated.</param>
    /// <param name="copies">How many there are.</param>
    /// <returns>What changed, a line each.</returns>
    internal static IReadOnlyList<string> Change(
        JsonObject root, IReadOnlyDictionary<string, Quantity>? values, string said, string own, string about, string added, double by,
        IReadOnlyList<WrittenPlace> written, string? repeat = null, int copies = 1)
    {
        var changed = new List<string>();
        var parameters = Parameters(root);

        void Set(string which)
        {
            var parameter = parameters[which]!.AsObject();
            var old = (double)parameter["value"]!;
            var now = Tidy(old + (by / UnitRegistry.Resolve((string)parameter["unit"]!).SiFactor));

            parameter["value"] = now;
            changed.Add($"{said}: {which} {Said(old)} to {Said(now)} {(string)parameter["unit"]!}");
        }

        if (Placing(root, values, written, by, repeat, copies) is not { } setting)
        {
            // Two ends each with a setting of its own, as a ring has its two radii: both go.
            if (written.Count == 2 && written.Select(w => Placing(root, values, [w], by, repeat, copies)).ToList() is [{ } one, { } other])
            {
                Set(one);
                Set(other);

                return changed;
            }

            setting = Unused(root, own);
            parameters[setting] = Setting(0.0, "mm", about);

            foreach (var place in written)
            {
                place.Rewrite(With(place.Expression, 1, setting));
            }

            changed.Add($"new setting {setting}, {added}");
        }

        Set(setting);

        return changed;
    }

    /// <summary>
    /// The free setting that places these quantities and nothing else: changing it by a distance moves
    /// every one of them by exactly that distance. Null where there is none.
    /// </summary>
    /// <remarks>
    /// Asked of the distance it is to go and of every copy and vertex, not of a small step of the
    /// first: <c>max(place, stop)</c> follows <c>place</c> until it reaches the stop, and an electrode
    /// sent past it would have been reported as moved and stood short.
    /// </remarks>
    private static string? Placing(
        JsonObject root, IReadOnlyDictionary<string, Quantity>? known, IReadOnlyList<WrittenPlace> written, double by, string? repeat, int copies)
    {
        if (known is not { } values)
        {
            return null;
        }

        var candidates = written
            .Select(w => ExpressionEvaluator.References(w.Expression).ToHashSet(StringComparer.Ordinal))
            .Aggregate((a, b) => [.. a.Intersect(b, StringComparer.Ordinal)]);

        var parameters = Parameters(root);

        foreach (var name in candidates.Order(StringComparer.Ordinal))
        {
            if (parameters[name] is not JsonObject { } declared || declared["value"] is null
                || !values.TryGetValue(name, out var stands)
                || stands.Dimension != Dimension.LengthDimension
                || SetByAPhase(root, name)
                || Within(root, name) != written.Sum(w => Count(w.Expression, name)))
            {
                continue;
            }

            if (written.All(w => Follows(w, name)))
            {
                return name;
            }
        }

        return null;

        bool Follows(WrittenPlace w, string name)
        {
            var at = new Dictionary<string, Quantity>(values, StringComparer.Ordinal);
            var stands = values[name];

            for (var place = 0; place < copies * w.Count; place++)
            {
                if (repeat is not null)
                {
                    at[repeat] = Quantity.From(place / w.Count, "1");
                }

                if (w.Index is not null)
                {
                    at[w.Index] = Quantity.From(place % w.Count, "1");
                }

                try
                {
                    // Both ways as well as the way asked: a setting that only happens to answer
                    // here is not the one that places it.
                    foreach (var step in new[] { by, 1e-3, -2e-3 })
                    {
                        at[name] = stands;
                        var from = ExpressionEvaluator.Evaluate(w.Expression, at, "/placement").SiValue;
                        at[name] = Quantity.From(stands.SiValue + step, "m");
                        var to = ExpressionEvaluator.Evaluate(w.Expression, at, "/placement").SiValue;

                        if (!(Math.Abs(to - from - step) <= 1e-9 * Math.Abs(step)))
                        {
                            return false;
                        }
                    }
                }
                catch (EinzelException)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
