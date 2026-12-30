using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>Shaping the selected electrode by the corners of its outline.</summary>
public sealed partial class ElectrodeEditor
{
    // The copy that was clicked, whose corners are the ones shown.
    private string? _copy;

    /// <summary>Whether the selected electrode can be shaped by its corners.</summary>
    public bool HasCorners => Target?.Outlines.Length > 0;

    /// <summary>The ways the selected electrode can be looked along to see an outline of it; empty where it has only the one.</summary>
    public IReadOnlyList<string> OutlineWays => Target is { Outlines.Length: > 1 } t ? [.. t.Outlines.Select(a => $"seen along {a}")] : [];

    /// <summary>The axis the outline being shaped runs along, or null where there is none.</summary>
    public char? Outline
    {
        get => Target is { Outlines.Length: > 0 } t ? t.Outlines.Contains(field ?? ' ', StringComparison.Ordinal) ? field : t.Outlines[0] : null;
        set;
    }

    // Whether the outline shown was chosen for this electrode, by the view or by hand.
    private bool _outlined;

    /// <summary>Shapes a box by the outline it is looked at along, once: another electrode asks again, and one chosen by hand stays.</summary>
    /// <param name="matrix">The matrix the picture is drawn with, column by column.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    public void See(IReadOnlyList<double> matrix, double widthPx, double heightPx)
    {
        if (!_outlined && Target is { } target)
        {
            Outline = ElectrodeHandles.OutlineSeen(target, matrix, widthPx, heightPx);
            _outlined = true;
        }
    }

    /// <summary>Has the view asked again the next time an electrode is shaped by its corners.</summary>
    public void CornersPutAway() => _outlined = false;

    /// <summary>The outline whose corners have handles in the picture, or null where the electrode's sides have.</summary>
    /// <param name="asked">Whether it is being shaped by its corners.</param>
    /// <returns>
    /// The axis it runs along. A rectangle and a box have sides to take hold of until their corners are asked for, since moving one makes them
    /// something else; an outline has nothing but its corners, and shows them.
    /// </returns>
    public char? OutlineHeld(bool asked) => asked || Target?.Shape is "polygon" or "prism" ? Outline : null;

    /// <summary>The handles with the corner chosen marked.</summary>
    /// <param name="handles">The handles.</param>
    /// <param name="asked">Whether the electrode is being shaped by its corners.</param>
    /// <returns>The same handles, the one of the corner chosen marked where one is.</returns>
    public IReadOnlyList<ElectrodeHandle> Marked(IReadOnlyList<ElectrodeHandle> handles, bool asked) =>
        asked ? [.. handles.Select(h => h.Corner is { Adds: false } c && c.Number == Corner ? h with { Chosen = true } : h)] : handles;

    /// <summary>The corner chosen, counted from one.</summary>
    public int Corner { get; private set; } = 1;

    /// <summary>The corners of the outline, as the card lists them.</summary>
    public IReadOnlyList<(int Number, string Label)> Corners =>
    [
        .. Outlined.Select(c => (c.Number, c.AtMm is null ? $"{c.Number}: a curve of {c.Points} points" : $"corner {c.Number}")),
    ];

    private IReadOnlyList<ElectrodeCorner> Outlined => Target is { } t && Outline is { } along ? t.CornersAlong(along, _copy) : [];

    /// <summary>Whether the corner chosen can be moved: one that is a curve is changed by the settings of its formula.</summary>
    public bool CornerMoves => Outlined.Any(c => c.Number == Corner && c.AtMm is not null);

    /// <summary>Chooses a corner.</summary>
    /// <param name="number">Which, counted from one.</param>
    public void Choose(int number) => Corner = Math.Clamp(number, 1, Math.Max(1, Outlined.Count));

    /// <summary>The boxes that say where the corner chosen is.</summary>
    /// <returns>One for each axis the outline is drawn on; none for a curve.</returns>
    public IReadOnlyList<ElectrodeField> CornerForm() =>
        Outlined.FirstOrDefault(c => c.Number == Corner)?.AtMm is { } at
            ? [.. at.Select((mm, i) => new ElectrodeField("at" + i, $"{CornerAxis(i)}, mm", Shown(mm)))]
            : [];

    // The two axes the outline is drawn on, as they are called for this electrode.
    private string CornerAxis(int which) => (Target?.Radial, Outline, which) switch
    {
        (true, _, 0) => "Along the axis",
        (true, _, _) => "From the axis",
        (_, 'x', 0) => "y",
        (_, 'z', 1) => "y",
        (_, _, 0) => "x",
        _ => "z",
    };

    /// <summary>Puts the corner chosen where was typed.</summary>
    /// <param name="form">The boxes, filled in.</param>
    /// <returns>Whether the model changed.</returns>
    public bool PutCorner(IReadOnlyList<ElectrodeField> form)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (Target is null || form.Count == 0 || Outlined.FirstOrDefault(c => c.Number == Corner)?.AtMm is not { } at || Numbers(form) is not { } numbers)
        {
            return false;
        }

        // Compared as it is shown: a box holds fewer figures of a place than it may have.
        double[] by = [.. at.Select((mm, i) => Shown(mm) == Shown(numbers["at" + i]) ? 0.0 : Math.Round(numbers["at" + i] - mm, 9))];

        return by.Any(d => d != 0.0) && Shape(new CornerChange(Corner, by) { Along = OutlineAsked });
    }

    /// <summary>Makes another corner half way from the one chosen to the next, and chooses it.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool AddCorner() => Shape(new CornerChange(Corner, [0.0, 0.0]) { Adds = true, Along = OutlineAsked });

    /// <summary>Takes the corner chosen out of the outline.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool RemoveCorner() => Shape(new CornerChange(Corner, [0.0, 0.0]) { Removes = true, Along = OutlineAsked });

    // Which outline is meant, where the shape has more than one.
    private string? OutlineAsked => Target?.Outlines.Length > 1 ? Outline?.ToString() : null;

    private bool Shape(CornerChange change)
    {
        if (Target is not { } t)
        {
            return false;
        }

        var made = Do(
            () => ElectrodeCommand.Corner(_session.Journal.ModelPath, t.Name, change, t.Element),
            path => $"einzel electrode corner {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --corner {change.Number}"
                + (change.Removes ? " --remove" : (change.Adds ? " --add" : string.Empty) + $" --by-mm {Written(change.ByMm)}")
                + (change.Along is { } along ? $" --along {along}" : string.Empty),
            said: $"{t.Name}: {Said(change)}");

        if (made)
        {
            Corner = change.Adds ? change.Number + 1 : change.Number;
        }

        return made;
    }

    private string Said(CornerChange change)
    {
        string Way(int which) => CornerAxis(which) switch
        {
            "Along the axis" => "along the axis",
            "From the axis" => "out from the axis",
            var axis => $"along {axis}",
        };

        if (change.Removes)
        {
            return $"corner {change.Number} taken out";
        }

        var by = string.Join(", ", change.ByMm.Select((mm, i) => string.Create(CultureInfo.InvariantCulture, $"{mm:+0.######;-0.######;0} mm {Way(i)}")));

        return change.Adds ? $"a new corner after corner {change.Number}" + (change.ByMm.All(d => d == 0.0) ? ", half way to the next" : $", {by} from half way to the next") : $"corner {change.Number} {by}";
    }

    // Another electrode is started on at its first corner, and one with fewer than it had at its last.
    private void KeepCorner(DeclaredElectrode? was)
    {
        if (Target is { } now && (was is null || (was.Name, was.Element) != (now.Name, now.Element)))
        {
            // Its first that can be moved: a rod may begin with the curve of its face.
            Outline = null;
            _outlined = false;
            Corner = Outlined.FirstOrDefault(c => c.AtMm is not null)?.Number ?? 1;
        }

        if (Target is not null)
        {
            Choose(Corner);
        }
    }
}
