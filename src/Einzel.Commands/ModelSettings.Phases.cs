using System.Globalization;

using Einzel.Core.Model;

namespace Einzel.Commands;

/// <content>What a model gives about its timeline: how long each phase lasts, and what it changes.</content>
public static partial class ModelSettings
{
    /// <summary>The group the lengths of the phases and what each changes are in.</summary>
    public const string Phases = "Phases";

    // Of the timeline that is the instrument's. The older one, written in a solve, is edited in the file.
    private static IEnumerable<Definition> PhaseSettings(ModelDocument document)
    {
        for (var i = 0; i < (document.Sequence?.Count ?? 0); i++)
        {
            if (document.Sequence![i] is not { } phase)
            {
                continue;
            }

            var at = string.Create(CultureInfo.InvariantCulture, $"/sequence/{i}");
            var called = string.IsNullOrWhiteSpace(phase.Name) ? Numbered(i) : phase.Name;

            yield return PhaseLength(at, called, phase.Duration?.Unit);

            foreach (var (how, given) in new[] { ("set", phase.Set), ("ramp", phase.Ramp) })
            {
                foreach (var (name, value) in given ?? new Dictionary<string, QuantityValue>())
                {
                    // A name with a slash in it would be read as a place further in.
                    if (!Is(name))
                    {
                        yield return PhaseValue($"{at}/{how}/{name}", called, value?.Unit);
                    }
                }
            }
        }
    }

    private static string Numbered(int phase) => string.Create(CultureInfo.InvariantCulture, $"phase {phase + 1}");

    private static Definition PhaseLength(string at, string called, string? unit) =>
        new(at + "/duration", Phases, "length of " + called, Kind.Quantity, unit ?? "us", null,
            "How long the phase lasts. What comes after it starts that much later.") { Minimum = 0, Optional = false };

    private static Definition PhaseValue(string path, string called, string? unit)
    {
        var steps = path.Split('/');

        return steps[^2] == "ramp"
            ? new(path, Phases, $"{NameWords.Of(steps[^1])} at the end of {called}", Kind.Quantity, unit ?? "1", null,
                "What the setting has reached as the phase ends, having gone there steadily from where it stood as the phase began.") { Optional = false }
            : new(path, Phases, $"{NameWords.Of(steps[^1])} in {called}", Kind.Quantity, unit ?? "1", null,
                "What the setting is as the phase starts, whatever it is outside the phases.") { Optional = false };
    }

    // From the place alone, so the phase is numbered and not named.
    private static string? PhaseLabel(string name) => Pointer(name).Split('/')[1..] switch
    {
        ["sequence", var which, "duration"] when Place(which) is { } i => PhaseLength(string.Empty, Numbered(i), null).Label,
        ["sequence", var which, "set" or "ramp", _] when Place(which) is { } i => PhaseValue(Pointer(name), Numbered(i), null).Label,
        _ => null,
    };

    private static int? Place(string which) => int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : null;

    /// <summary>The parameters every phase gives a value of its own, so that nothing ever uses the one the model gives.</summary>
    /// <param name="document">The model.</param>
    /// <returns>Their names; none where there are no phases.</returns>
    /// <remarks>
    /// The last phase's values stay when it is over, so there is no time outside the phases. One that the ions or the gas come from
    /// as well is not held: those are what the model's own value makes them, all through the run. A ramp starts from where the
    /// setting stood and is not such a value.
    /// </remarks>
    internal static IReadOnlySet<string> HeldByEveryPhase(ModelDocument document)
    {
        if (document.Sequence is not { Count: > 0 } phases)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var held = phases.Select(p => (p?.Set?.Keys ?? []).ToHashSet(StringComparer.Ordinal)).Aggregate((a, b) => [.. a.Intersect(b)]);

        if (held.Count > 0)
        {
            held.ExceptWith(PhaseCommand.OutsideThePhases(document));
        }

        return held;
    }
}
