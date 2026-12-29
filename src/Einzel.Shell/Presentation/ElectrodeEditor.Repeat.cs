using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>Making the selected electrode the first of a row.</summary>
public sealed partial class ElectrodeEditor
{
    /// <summary>Whether the selected electrode can be made the first of a row.</summary>
    public bool Repeats => Target?.Repeats == true;

    /// <summary>Whether the selected electrode has RF, which every other one of a row may have in the opposite phase.</summary>
    public bool Alternates => Repeats && Target!.Supplies.Any(s => s.Volts is not null and not 0.0);

    /// <summary>The boxes to fill in for a row, filled in with one that there is room for.</summary>
    /// <returns>The boxes, in order; none where the electrode cannot be repeated.</returns>
    public IReadOnlyList<ElectrodeField> RowForm()
    {
        if (Target is not { Repeats: true } t || RowStart(t) is not { } start)
        {
            return [];
        }

        return
        [
            new("count", "How many in all", start.Count.ToString(CultureInfo.InvariantCulture)),
            .. "xyz".Select((a, i) => (Axis: a, i, Label: AxisLabel(a))).Where(a => a.Label is not null)
                .Select(a => new ElectrodeField("by" + a.i, $"Apart {a.Label}, mm", Written(start.ByMm[a.i]))),
            new("step", "Each higher by, V", "0"),
        ];
    }

    /// <summary>Makes the selected electrode the first of the row a form describes.</summary>
    /// <param name="form">The boxes as filled in.</param>
    /// <param name="alternate">Whether every other one has its RF in the opposite phase.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Repeat(IReadOnlyList<ElectrodeField> form, bool alternate)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (Target is not { Repeats: true } t || form.Count == 0 || Numbers(form) is not { } numbers)
        {
            return false;
        }

        if (numbers["count"] is var count && (count != Math.Round(count) || count is < 2 or > ElectrodeCommand.MostCopies))
        {
            _noted = false;
            Status = $"How many in all is a whole number, 2 to {ElectrodeCommand.MostCopies}.";
            return false;
        }

        var row = new ElectrodeRow((int)count, [.. Enumerable.Range(0, t.LowMm?.Count ?? 3).Select(a => numbers.GetValueOrDefault("by" + a))])
        {
            StepVolts = numbers["step"],
            Alternate = alternate,
        };

        return Do(
            () => ElectrodeCommand.Repeat(_session.Journal.ModelPath, t.Name, row, t.Element),
            path => $"einzel electrode repeat {path} --name {ShellSession.Quoted(t.Name)} --element {t.Element} --count {row.Count} --by-mm {Written(row.ByMm)}"
                + (row.StepVolts == 0.0 ? string.Empty : $" --step-volts={Written(row.StepVolts)}")
                + (row.Alternate ? " --alternate" : string.Empty));
    }

    private ElectrodeRow? RowStart(DeclaredElectrode t)
    {
        try
        {
            return ElectrodeCommand.SuggestRow(_session.Journal.ModelPath, t.Name, t.Element);
        }
        catch (Exception unreadable) when (Unreadable(unreadable))
        {
            return null;
        }
    }
}
