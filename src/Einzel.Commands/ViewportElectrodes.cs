using System.Globalization;

using Einzel.Core.Geometry;
using Einzel.Core.Errors;
using Einzel.Core.Model;

namespace Einzel.Commands;

/// <summary>One supply an electrode is driven by.</summary>
/// <param name="Generator">The generator's name, or empty where a geometry has one and names none.</param>
/// <param name="AmplitudeVolts">This electrode's share of it, in volts, signed as declared.</param>
/// <param name="FrequencyHz">The generator's frequency, in hertz.</param>
/// <param name="PhaseCycles">Where in the cycle this electrode sits, as a fraction of one.</param>
public sealed record ElectrodeDrive(string Generator, double AmplitudeVolts, double FrequencyHz, double PhaseCycles);

/// <summary>What an electrode holds in one state of the instrument.</summary>
/// <param name="Phase">The sequence phase, or null where the instrument has one state.</param>
/// <param name="LowestVolts">The potential held, in volts; the lowest along a printed board.</param>
/// <param name="HighestVolts">The highest along a printed board; the same number for any other shape.</param>
/// <param name="Drives">Every supply it is driven by, in the order declared; empty where it is static.</param>
public sealed record ElectrodeState(
    string? Phase, double LowestVolts, double HighestVolts, IReadOnlyList<ElectrodeDrive> Drives)
{
    /// <summary>What it holds at the end of a phase that ramps; null where the phase holds.</summary>
    public ElectrodeState? Ends { get; init; }

    /// <summary>What is different of this since another state, in a few words.</summary>
    /// <param name="before">The other.</param>
    /// <returns>Only what differs, off whichever supply; empty where nothing does.</returns>
    /// <remarks>
    /// Every supply, since a trap that ejects its ions changes the second of two and nothing else. It was said to
    /// change nothing.
    /// </remarks>
    public string Since(ElectrodeState before)
    {
        ArgumentNullException.ThrowIfNull(before);

        var news = new List<string>();

        if (LowestVolts != before.LowestVolts || HighestVolts != before.HighestVolts)
        {
            news.Add(LowestVolts == HighestVolts
                ? string.Create(CultureInfo.InvariantCulture, $"{LowestVolts + 0.0:G4} V")
                : string.Create(CultureInfo.InvariantCulture, $"{LowestVolts + 0.0:G4} to {HighestVolts + 0.0:G4} V"));
        }

        // By name, since a supply at nothing is not in the list, and the next would be taken for it.
        var (these, those) = (ByName(Drives), ByName(before.Drives));

        foreach (var which in these.Keys.Union(those.Keys))
        {
            var (now, was) = (these.GetValueOrDefault(which), those.GetValueOrDefault(which));

            if (now == was)
            {
                continue;
            }

            // One it was on and is on no longer is at nothing.
            var supply = (now ?? was)!.Generator is { Length: > 0 } name ? $"{name} " : string.Empty;

            news.Add(string.Create(CultureInfo.InvariantCulture, $"{supply}{(now?.AmplitudeVolts ?? 0.0) + 0.0:G4} V drive")
                + (now is not null && was is not null && now.PhaseCycles != was.PhaseCycles
                    ? string.Create(CultureInfo.InvariantCulture, $" at {now.PhaseCycles:G4} of a cycle")
                    : string.Empty));
        }

        return string.Join(", ", news);
    }

    // One an electrode is wired to twice is told apart by which of the two it is.
    private static Dictionary<(string Generator, int Which), ElectrodeDrive> ByName(IReadOnlyList<ElectrodeDrive> drives) => drives
        .GroupBy(d => d.Generator, StringComparer.Ordinal)
        .SelectMany(g => g.Select((d, i) => (Key: (g.Key, i), Drive: d)))
        .ToDictionary(d => d.Key, d => d.Drive);
}

/// <summary>An electrode of the model, as a person pointing at it would ask about it.</summary>
/// <param name="Name">The name the model author gave it.</param>
/// <param name="Element">Which field element declares it, counted from zero.</param>
/// <param name="Transparent">Whether it is an ideal grid, which ions pass through.</param>
/// <param name="States">
/// What it holds: one state, or one for each phase of a sequence where the phases differ.
/// </param>
/// <remarks>
/// <para>
/// <b>Every supply and every phase, not the first of each.</b> The color of an electrode in
/// the picture is one number, the peak it reaches off its first supply, which is what a ramp can
/// show. A trap's endcap that carries a supplementary excitation beside the main drive, or a
/// gate that is at ground until it opens, holds more than that, and reading one number off an
/// electrode that has several is a mistake this project has made repeatedly. So what a click
/// reports is worked out from the compiled electrode and not from its color.
/// </para>
/// </remarks>
public sealed record ElectrodeHolding(
    string Name, int Element, bool Transparent, IReadOnlyList<ElectrodeState> States)
{
    /// <summary>What it holds, in words: one line, or one for each phase.</summary>
    /// <returns>The lines, with units, for a window and a terminal alike.</returns>
    public IReadOnlyList<string> Lines()
    {
        var lines = States.Select(Line).ToList();

        if (Transparent)
        {
            lines.Add("an ideal grid: ions pass through");
        }

        return lines;
    }

    private static string Line(ElectrodeState state)
    {
        var start = Words(state);
        var text = state.Ends is { } ends ? $"{start}, ramping to {Words(ends)}" : start;

        return state.Phase is { } phase ? $"{phase}: {text}" : text;
    }

    private static string Words(ElectrodeState state)
    {
        var dc = state.LowestVolts == state.HighestVolts
            ? Volts(state.LowestVolts)
            : $"{Volts(state.LowestVolts)} to {Volts(state.HighestVolts)} along the board";

        if (state.Drives.Count == 0)
        {
            return dc;
        }

        return dc + " DC, " + string.Join(", ", state.Drives.Select(d =>
            (d.Generator.Length > 0 ? $"'{d.Generator}' " : string.Empty)
            + $"{Volts(d.AmplitudeVolts)} amplitude at {Hertz(d.FrequencyHz)}"
            + (Within(d.PhaseCycles) is var phase and not 0.0
                ? string.Create(CultureInfo.InvariantCulture, $", phase {phase:G4} cycle")
                : string.Empty)));
    }

    /// <summary>A phase within one cycle: a ramp of phases down a stack is declared without wrapping.</summary>
    private static double Within(double cycles)
    {
        var rounded = Math.Round(cycles, 4);

        return Math.Round(rounded - Math.Floor(rounded), 4);
    }

    private static string Volts(double value) =>
        string.Create(CultureInfo.InvariantCulture, $"{value + 0.0:G6} V");

    private static string Hertz(double value) => value switch
    {
        >= 1e6 => string.Create(CultureInfo.InvariantCulture, $"{value * 1e-6:G6} MHz"),
        >= 1e3 => string.Create(CultureInfo.InvariantCulture, $"{value * 1e-3:G6} kHz"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{value:G6} Hz"),
    };
}

/// <summary>
/// Which electrode is under the cursor, what it holds, and which are left out of the picture.
/// </summary>
/// <remarks>
/// In the command layer so that the window and <c>einzel render still</c> answer alike: what the
/// window hides, <c>--hide</c> hides, and what a click reports is in the still's JSON.
/// </remarks>
public static class ViewportElectrodes
{
    /// <summary>What each electrode of a cross-section holds in one phase, whether or not that is what it held before.</summary>
    /// <param name="solve">The solved geometry.</param>
    /// <param name="phase">Which phase, from zero.</param>
    internal static IEnumerable<(string Name, ElectrodeState State)> During(CompiledSolvedField solve, int phase) =>
        phase < solve.Stages.Count
            ? solve.Stages[phase].Electrodes.Select((e, i) =>
                (e.Name, State(e, solve.Drives) with { Ends = solve.Stages[phase].EndElectrodes is { } end ? State(end[i], solve.Drives) : null }))
            : solve.Electrodes.Select(e => (e.Name, State(e, solve.Drives)));

    /// <summary>What each electrode of a volume holds in one phase.</summary>
    /// <param name="solve">The solved geometry.</param>
    /// <param name="phase">Which phase, from zero.</param>
    internal static IEnumerable<(string Name, ElectrodeState State)> During(CompiledSolvedField3D solve, int phase) =>
        phase < solve.Stages.Count
            ? solve.Stages[phase].Electrodes.Select((e, i) =>
                (e.Name, State(e, solve.Drives) with { Ends = solve.Stages[phase].EndElectrodes is { } end ? State(end[i], solve.Drives) : null }))
            : solve.Electrodes.Select(e => (e.Name, State(e, solve.Drives)));

    private static ElectrodeState State(CompiledElectrode e, IReadOnlyList<CompiledDrive> drives) =>
        e.Shape == ElectrodeShape.EdgeProfile && e.Profile.Count > 0
            ? new ElectrodeState(null, e.Profile.Min(k => k.Potential), e.Profile.Max(k => k.Potential), Driven(e.Taps, drives))
            : new ElectrodeState(null, e.Potential, e.Potential, Driven(e.Taps, drives));

    private static ElectrodeState State(CompiledElectrode3D e, IReadOnlyList<CompiledDrive> drives) =>
        new(null, e.Potential, e.Potential, Driven(e.Taps, drives));

    /// <summary>What each electrode of a cross-section holds, in the order declared.</summary>
    /// <param name="solve">The solved geometry.</param>
    /// <param name="element">Which field element it is.</param>
    /// <returns>One entry an electrode.</returns>
    public static IReadOnlyList<ElectrodeHolding> Of(CompiledSolvedField solve, int element)
    {
        ArgumentNullException.ThrowIfNull(solve);

        return [.. solve.Electrodes.Select((e, i) => new ElectrodeHolding(
            e.Name, element, e.Transparent,
            Timeline(State(e, solve.Drives), [.. solve.Stages.Select(s => (s.Name, State(s.Electrodes[i], solve.Drives), s.EndElectrodes is { } end ? State(end[i], solve.Drives) : null))])))];
    }

    /// <summary>What each electrode of a volume holds, in the order declared.</summary>
    /// <param name="solve">The solved geometry.</param>
    /// <param name="element">Which field element it is.</param>
    /// <returns>One entry an electrode.</returns>
    public static IReadOnlyList<ElectrodeHolding> Of(CompiledSolvedField3D solve, int element)
    {
        ArgumentNullException.ThrowIfNull(solve);

        return [.. solve.Electrodes.Select((e, i) => new ElectrodeHolding(
            e.Name, element, e.Transparent,
            Timeline(State(e, solve.Drives), [.. solve.Stages.Select(s => (s.Name, State(s.Electrodes[i], solve.Drives), s.EndElectrodes is { } end ? State(end[i], solve.Drives) : null))])))];
    }

    /// <summary>The electrodes of a picture, one entry each, in the order drawn.</summary>
    /// <param name="outcome">What the command layer measured.</param>
    /// <returns>
    /// What each holds. A printed board's pieces and a mirror image are one electrode; two
    /// elements that each declare a name are two entries.
    /// </returns>
    public static IReadOnlyList<ElectrodeHolding> Of(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        return
        [
            .. ViewportOutcome.DrawnConductors(outcome.Conductors)
                .Select(c => c.Holding)
                .OfType<ElectrodeHolding>()
                .DistinctBy(h => (h.Element, h.Name)),
        ];
    }

    /// <summary>The electrode under a place on the screen.</summary>
    /// <param name="outcome">The scene the picture was composed from.</param>
    /// <param name="hidden">The names left out of that picture.</param>
    /// <param name="picture">The picture, as drawn.</param>
    /// <param name="camera">The camera it is drawn from.</param>
    /// <param name="aspect">Viewport width over height.</param>
    /// <param name="clipX">The place across, in clip coordinates.</param>
    /// <param name="clipY">The place up.</param>
    /// <param name="cut">The plane that picture was cut on, or null.</param>
    /// <returns>The electrode, or null where none is.</returns>
    /// <remarks>
    /// Asked through the density, which is drawn translucent: a person who clicks metal they can
    /// see through a packet is asking about the metal, and the shell in front of it is nothing
    /// anybody can be told the voltage of.
    /// </remarks>
    public static ElectrodeHolding? Under(
        ViewportOutcome outcome,
        IReadOnlySet<string>? hidden,
        IReadOnlyList<PictureLayer> picture,
        ViewportCamera camera,
        double aspect,
        double clipX,
        double clipY,
        ViewportCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(camera);

        var picked = camera.Pick([.. picture.Where(l => l.Name != "density")], aspect, clipX, clipY);

        return At(outcome, hidden, picked, cut)
            ?? (picked.OnSurface || cut is not null ? null : EndOn(outcome, hidden, camera.Matrix(aspect), clipX, clipY));
    }

    /// <summary>The electrode a line of sight goes through the inside of.</summary>
    /// <remarks>A cross-section seen along the way it repeats has its metal drawn as outlines, with nothing between them to click.</remarks>
    private static ElectrodeHolding? EndOn(ViewportOutcome outcome, IReadOnlySet<string>? hidden, double[] matrix, double clipX, double clipY) =>
        ViewportReading.OnDrawnPlane(matrix, clipX, clipY) is { } at
        && outcome.Probe?.At(0, new Vec3(at.X, at.Y, at.Z), 0.0) is { Status: ProbeStatus.InsideConductor } inside
        && hidden?.Contains(inside.Conductor ?? string.Empty) != true
            ? Of(outcome).FirstOrDefault(h => h.Name == inside.Conductor)
            : null;

    /// <summary>The electrode a pick landed on.</summary>
    /// <param name="outcome">The scene the picture was composed from.</param>
    /// <param name="hidden">The names left out of that picture, as given to <see cref="ViewportPicture.Compose"/>.</param>
    /// <param name="picked">What <see cref="ViewportPick.At"/> found in it.</param>
    /// <param name="cut">The plane that picture was cut on, or null.</param>
    /// <returns>The electrode, or null where the pick is on nothing or on something else.</returns>
    /// <remarks>
    /// The pick names a mesh of the layer by its place, so this counts the same surfaces the
    /// composition drew, by the same function.
    /// </remarks>
    public static ElectrodeHolding? At(
        ViewportOutcome outcome, IReadOnlySet<string>? hidden, PickedPoint? picked, ViewportCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (cut is not null && picked is { OnSurface: true, Layer: "cut" })
        {
            return CuttingPlane.At(outcome, hidden, cut, picked.Mesh);
        }

        if (picked is not { OnSurface: true, Layer: "conductors" })
        {
            return null;
        }

        var shown = ViewportPicture.Shown(outcome, hidden);

        return picked.Mesh >= 0 && picked.Mesh < shown.Count ? shown[picked.Mesh].Holding : null;
    }

    /// <summary>Whether a name covers an electrode: its own, or a stem the electrode's name carries on from.</summary>
    /// <param name="name">A name given by a person.</param>
    /// <param name="electrode">An electrode's name.</param>
    /// <returns>True for <c>ring</c> against <c>ring</c>, <c>ring-0</c> and <c>ring-17</c>, and not <c>ringmaster</c>.</returns>
    /// <remarks>The rule <c>detector.collectors</c> reads a name by, so one word means one set of metal.</remarks>
    public static bool Covers(string name, string electrode)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(electrode);

        return string.Equals(name, electrode, StringComparison.Ordinal)
            || electrode.StartsWith(name + "-", StringComparison.Ordinal);
    }

    /// <summary>The electrodes an electrode is one copy of, such as the rings of a stack.</summary>
    /// <param name="outcome">The scene.</param>
    /// <param name="electrode">The electrode's name.</param>
    /// <returns>
    /// The stem its name shares with others and their names, or null where it stands alone.
    /// </returns>
    public static (string Stem, IReadOnlyList<string> Names)? Group(ViewportOutcome outcome, string electrode)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(electrode);

        var cut = electrode.LastIndexOf('-');

        if (cut <= 0)
        {
            return null;
        }

        var stem = electrode[..cut];
        var names = Of(outcome).Select(h => h.Name).Where(n => Covers(stem, n)).Distinct(StringComparer.Ordinal).ToList();

        return names.Count > 1 ? (stem, names) : null;
    }

    /// <summary>The electrodes that names given on a command line leave out of a picture.</summary>
    /// <param name="model">The model.</param>
    /// <param name="names">The names, each an electrode's or a stem several share.</param>
    /// <returns>Every electrode name covered.</returns>
    /// <remarks>
    /// <b>An electrode's own name hides that electrode alone</b>, and a name that is no
    /// electrode's is a stem (<see cref="Covers"/>). The window hides by exact name and journals
    /// each one as <c>--hide</c>, so in a model with <c>lens</c> and <c>lens-ground</c>, hiding
    /// <c>lens</c> must not take <c>lens-ground</c> from the saved picture as well.
    /// </remarks>
    /// <exception cref="EinzelException">A name covers no electrode of the model, located at <c>--hide</c>.</exception>
    public static IReadOnlySet<string> Hidden(CompiledModel model, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(names);

        var all = model.Fields
            .SelectMany(f => (f.Solve?.Electrodes.Select(e => e.Name) ?? [])
                .Concat(f.Solve3D?.Electrodes.Select(e => e.Name) ?? []))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var hidden = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            var covered = all.Contains(name, StringComparer.Ordinal)
                ? [name]
                : all.Where(e => Covers(name, e)).ToList();

            if (covered.Count == 0)
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = FlagPath.Of("hide"),
                    Constraint = all.Count == 0
                        ? $"no electrode is named '{name}': this model declares no electrodes"
                        : $"no electrode is named '{name}', nor '{name}-' and something after",
                    Suggestion = all.Count == 0
                        ? "leave --hide out"
                        : "the electrodes are " + string.Join(", ", all.Take(20))
                            + (all.Count > 20 ? $" and {all.Count - 20} more" : string.Empty),
                });
            }

            hidden.UnionWith(covered);
        }

        return hidden;
    }

    private static List<ElectrodeDrive> Driven(IReadOnlyList<CompiledTap> taps, IReadOnlyList<CompiledDrive> drives) =>
    [
        .. taps
            .Where(t => t.Amplitude != 0.0 && t.Drive >= 0 && t.Drive < drives.Count)
            .Select(t => new ElectrodeDrive(drives[t.Drive].Name, t.Amplitude, drives[t.Drive].FrequencyHz, t.Phase)),
    ];

    /// <summary>One state where nothing changes over the sequence, otherwise one a phase.</summary>
    private static List<ElectrodeState> Timeline(
        ElectrodeState declared, List<(string Phase, ElectrodeState Start, ElectrodeState? End)> stages)
    {
        if (stages.Count == 0)
        {
            return [declared];
        }

        var first = stages[0].Start;

        if (stages.All(s => Same(s.Start, first) && (s.End is null || Same(s.End, first))))
        {
            return [first];
        }

        return
        [
            .. stages.Select(s => s.Start with
            {
                Phase = s.Phase,
                Ends = s.End is { } end && !Same(end, s.Start) ? end : null,
            }),
        ];
    }

    private static bool Same(ElectrodeState a, ElectrodeState b) =>
        a.LowestVolts == b.LowestVolts && a.HighestVolts == b.HighestVolts && a.Drives.SequenceEqual(b.Drives);
}
