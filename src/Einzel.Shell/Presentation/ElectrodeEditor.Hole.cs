using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>Cutting a hole in the selected electrode, and filling one in.</summary>
public sealed partial class ElectrodeEditor
{
    /// <summary>The kinds of hole, as the card lists them.</summary>
    public static IReadOnlyList<string> HoleKinds { get; } = ["round hole", "rectangular hole"];

    /// <summary>The kind of hole offered first for the selected electrode, of <see cref="HoleKinds"/>.</summary>
    /// <remarks>A round one in a solid. In a cross-section, which is the same all along z, what the ions fly through is a slit.</remarks>
    public int HoleKind => Target is { Cuts.Length: 1 } ? 1 : 0;

    /// <summary>The ways a hole can go through the selected electrode, as the card lists them; empty where none can be cut.</summary>
    /// <remarks>A cross-section has one, along z, which is no choice and is not asked about.</remarks>
    public IReadOnlyList<string> HoleWays => [.. (Target?.Cuts ?? string.Empty).Select(a => $"through {a}")];

    /// <summary>The way a hole goes unless another is chosen, of <see cref="HoleWays"/>: the one the electrode is thinnest along.</summary>
    public int HoleWay => Target is { Cuts: { Length: > 0 } cuts } && HoleStart(null) is { } start ? cuts.IndexOf(start.Through, StringComparison.Ordinal) : -1;

    /// <summary>What a hole's boxes mean where the selected electrode is turned; null where it is not.</summary>
    public string? HoleNote => Target is { Cuts.Length: > 0 } t && HoleStart(null) is { Turned: true }
        ? $"'{t.Name}' is turned: the hole goes along its own x, y or z, and turns with it. The middle is where it would be if '{t.Name}' were not turned."
        : null;

    /// <summary>The holes in the selected electrode, as the card lists them.</summary>
    public IReadOnlyList<string> Holes => Target is { Holes: > 0 and var n } ? n == 1 ? ["the hole"] : [.. Enumerable.Range(1, n).Select(i => $"hole {i}")] : [];

    /// <summary>The boxes to fill in for a hole, filled in with one that would do: where the ions go through, and a quarter of the way across.</summary>
    /// <param name="kind">Which of <see cref="HoleKinds"/>.</param>
    /// <param name="way">Which of <see cref="HoleWays"/>.</param>
    /// <returns>The boxes, in order; none where no hole can be cut.</returns>
    /// <remarks>
    /// A rectangle in a cross-section is a slit: out past both faces of the thin side, and a quarter of the long one. Half of
    /// each, as in a solid, is a pocket with metal all round it that no ion reaches.
    /// </remarks>
    public IReadOnlyList<ElectrodeField> HoleForm(int kind, int way)
    {
        if (Target is not { } t || way < 0 || way >= t.Cuts.Length || HoleStart(t.Cuts[way].ToString()) is not { } start)
        {
            return [];
        }

        var across = Across(t.Cuts[way]);
        var thin = start.AcrossMm[0] <= start.AcrossMm[1] ? 0 : 1;
        double Size(int k) => start.AcrossMm[k] * (t.Cuts.Length > 1 ? 0.5 : k == thin ? 3.0 : 0.25);
        string Some(double mm) => Written(double.Parse(mm.ToString("G2", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture));

        return
        [
            .. kind == 0
                ? new ElectrodeField[] { new("radius", "Radius, mm", Some(0.25 * start.AcrossMm.Min())) }
                : across.Select((a, k) => new ElectrodeField("size" + k, $"Size {"xyz"[a]}, mm", Some(Size(k)))),
            .. across.Select(a => new ElectrodeField("at" + a, $"Middle {"xyz"[a]}, mm", Written(start.AtMm[a]))),
        ];
    }

    /// <summary>Cuts the hole a form describes right through the selected electrode.</summary>
    /// <param name="way">Which of <see cref="HoleWays"/>.</param>
    /// <param name="form">The boxes as filled in.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Cut(int way, IReadOnlyList<ElectrodeField> form)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (Target is not { } t || way < 0 || way >= t.Cuts.Length || form.Count == 0 || Numbers(form) is not { } numbers)
        {
            return false;
        }

        var through = t.Cuts[way].ToString();

        // Where it is along the way it goes makes no difference to a hole right through.
        double[] at = [.. Enumerable.Range(0, t.LowMm?.Count ?? 3).Select(a => numbers.GetValueOrDefault("at" + a))];
        var hole = new NewHole
        {
            RadiusMm = numbers.TryGetValue("radius", out var radius) ? radius : null,
            SizeMm = numbers.TryGetValue("size0", out var first) ? [first, numbers["size1"]] : null,
            Through = through,
            AtMm = at,
        };

        return Do(
            () => ElectrodeCommand.Cut(_session.Journal.ModelPath, t.Name, hole, t.Element),
            path => $"einzel electrode cut {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --through {through} --at-mm {Written(at)}"
                + (hole.RadiusMm is { } r ? $" --radius-mm {Written(r)}" : $" --size-mm {Written(hole.SizeMm!)}"));
    }

    /// <summary>Fills in one of the holes in the selected electrode.</summary>
    /// <param name="which">Which of <see cref="Holes"/>.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Fill(int which) => Target is { } t && which >= 0 && which < t.Holes && Do(
        () => ElectrodeCommand.Fill(_session.Journal.ModelPath, t.Name, which + 1, t.Element),
        path => $"einzel electrode fill {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --hole {which + 1}");

    private static int[] Across(char through) => [.. Enumerable.Range(0, 3).Where(a => "xyz"[a] != through)];

    private HolePlace? HoleStart(string? through)
    {
        try
        {
            return Target is { } t ? ElectrodeCommand.SuggestHole(_session.Journal.ModelPath, t.Name, t.Element, through) : null;
        }
        catch (Exception unreadable) when (Unreadable(unreadable))
        {
            return null;
        }
    }
}
