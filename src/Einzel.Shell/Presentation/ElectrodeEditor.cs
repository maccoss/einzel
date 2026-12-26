using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One box of the form an electrode is added with.</summary>
/// <param name="key">What it is, for the code that reads the form.</param>
/// <param name="label">What it says beside the box.</param>
/// <param name="value">What it starts with.</param>
public sealed class ElectrodeField(string key, string label, string value)
{
    /// <summary>What it is, for the code that reads the form.</summary>
    public string Key { get; } = key;

    /// <summary>What it says beside the box.</summary>
    public string Label { get; } = label;

    /// <summary>What is typed in it.</summary>
    public string Value { get; set; } = value;
}

/// <summary>Moving, resizing, copying, removing and adding electrodes from the window.</summary>
/// <remarks>
/// What is typed is read here and nothing else is decided: how a move is written into a model, and
/// whether it may stand, are <see cref="ElectrodeCommand"/>'s, which <c>einzel electrode</c> asks too.
/// Each change is journaled as that command's line.
/// </remarks>
public sealed class ElectrodeEditor
{
    private readonly ShellSession _session;
    private string? _missing;

    /// <summary>Edits the electrodes of a session's model.</summary>
    /// <param name="session">The session.</param>
    public ElectrodeEditor(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <summary>The declaration of the selected electrode, or null where none is selected.</summary>
    public DeclaredElectrode? Target { get; private set; }

    /// <summary>What the last change did, or why it was not made.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>
    /// The electrode the last change made, to be selected once it is drawn; null where it made none, as a
    /// move does not.
    /// </summary>
    public (string Name, int Element)? Made { get; private set; }

    /// <summary>What to know before moving the selected electrode, or null where there is nothing to say.</summary>
    public string? About => Target switch
    {
        null => _missing,
        { Axes.Length: 0 } t => $"{t.Name} cannot be moved by itself: its place is set by the box its field is solved in.",
        { Copies: > 1 } t => $"{t.Name} is one of a set of {t.Copies} written once, so they all move together.",
        { Repeated: true } t => $"{t.Name} is a set written once, so all of it moves together.",
        _ => null,
    };

    /// <summary>What the box for an axis is called, or null where the selected electrode does not go that way.</summary>
    /// <param name="axis"><c>x</c>, <c>y</c> or <c>z</c>.</param>
    /// <returns>The label.</returns>
    public string? AxisLabel(char axis) => Target is not { } t || !t.Axes.Contains(axis, StringComparison.Ordinal)
        ? null
        : t.Radial ? axis == 'x' ? "along" : "outward" : axis.ToString();

    /// <summary>Takes in what is selected.</summary>
    /// <param name="selected">The electrode, or null.</param>
    public void Select(ElectrodeHolding? selected)
    {
        var was = Target;

        try
        {
            Target = selected is null ? null : ElectrodeCommand.Find(_session.Journal.ModelPath, selected.Name, selected.Element);
            _missing = selected is null || Target is not null
                ? null
                : $"The model as it is now has no {selected.Name}. The picture is of the model before it changed.";
        }
        catch (Exception unreadable) when (Unreadable(unreadable))
        {
            // The document is being changed by somebody else; there is nothing to move until it reads.
            Target = null;
            _missing = $"The model cannot be read just now: {Why(unreadable)}.";
        }

        // What the last change had to say stays while it is still about what is selected.
        if (Target is null || was is null || (Target.Name, Target.Element) != (was.Name, was.Element))
        {
            Status = string.Empty;
        }
    }

    /// <summary>Moves the selected electrode by what was typed.</summary>
    /// <param name="x">Along x, in millimeters; nothing typed is no move that way.</param>
    /// <param name="y">Along y.</param>
    /// <param name="z">Along z.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Move(string? x, string? y, string? z) => Typed(x, y, z) is { } by && MoveBy(by);

    /// <summary>Moves the selected electrode.</summary>
    /// <param name="byMm">How far along x, y and z, in millimeters.</param>
    /// <returns>Whether the model changed.</returns>
    public bool MoveBy(IReadOnlyList<double> byMm)
    {
        ArgumentNullException.ThrowIfNull(byMm);

        return Target is { } t && Do(
            () => ElectrodeCommand.Move(_session.Journal.ModelPath, t.Name, byMm, t.Element),
            path => $"einzel electrode move {path} --name {ShellSession.Quoted(t.Name)} --element {t.Element} --by-mm {Written(byMm)}");
    }

    /// <summary>Makes the selected electrode larger or smaller at one face, by what was typed.</summary>
    /// <param name="face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
    /// <param name="grow">How much larger, in millimeters; less than zero for smaller.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Resize(string face, string? grow)
    {
        if (Number(grow) is { } mm)
        {
            return Resize(face, mm);
        }

        Status = "How much larger is a number of millimeters, less than zero for smaller.";
        return false;
    }

    /// <summary>Makes the selected electrode larger or smaller at one face.</summary>
    /// <param name="face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
    /// <param name="growMm">How much larger, in millimeters; less than zero for smaller.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Resize(string face, double growMm) => Target is { } t && Do(
        () => ElectrodeCommand.Resize(_session.Journal.ModelPath, t.Name, face, growMm, t.Element),
        path => $"einzel electrode resize {path} --name {ShellSession.Quoted(t.Name)} --element {t.Element} --face {face} --grow-mm {Written(growMm)}");

    /// <summary>Does what a drag asked for: a move, or a change of size.</summary>
    /// <param name="step">The drag.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Make(ElectrodeStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Face is { } face ? Resize(face, step.Mm) : MoveBy(step.ByMm);
    }

    /// <summary>What a face of the selected electrode is called.</summary>
    /// <param name="face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
    /// <returns>Which axis it is across and which end of it; for a ring, its bore and its outside.</returns>
    public string FaceName(string face)
    {
        ArgumentNullException.ThrowIfNull(face);

        return (face, Target?.Radial) switch
        {
            (ElectrodeCommand.Radius, _) => "radius",
            ("low-y", true) => "bore",
            ("high-y", true) => "outside",
            _ => $"{face.Split('-')[0]} {face[^1]} side",
        };
    }

    /// <summary>What a drag has done so far, in words.</summary>
    /// <param name="step">The drag.</param>
    /// <returns>How far, and along which axis or at which face.</returns>
    public string Said(ElectrodeStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Face is { } face
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(step.Mm):0.######} mm {(step.Mm < 0.0 ? "smaller" : "larger")} {(face == ElectrodeCommand.Radius ? "in" : "at its")} {FaceName(face)}")
            : string.Create(CultureInfo.InvariantCulture, $"{step.Mm:+0.######;-0.######;0} mm {AxisLabel(step.Axis)}");
    }

    /// <summary>Puts a copy of the selected electrode where a move by what was typed would put it.</summary>
    /// <param name="x">Along x, in millimeters.</param>
    /// <param name="y">Along y.</param>
    /// <param name="z">Along z.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Copy(string? x, string? y, string? z) => Target is { } t && Typed(x, y, z) is { } by && Do(
        () => ElectrodeCommand.Copy(_session.Journal.ModelPath, t.Name, by, name: null, t.Element),
        path => $"einzel electrode copy {path} --name {ShellSession.Quoted(t.Name)} --element {t.Element} --by-mm {Written(by)}");

    /// <summary>Removes the selected electrode.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool Remove() => Target is { } t && Do(
        () => ElectrodeCommand.Remove(_session.Journal.ModelPath, t.Name, t.Element),
        path => $"einzel electrode remove {path} --name {ShellSession.Quoted(t.Name)} --element {t.Element}");

    /// <summary>The field elements an electrode can be added to; empty where the model has none, or does not read.</summary>
    public IReadOnlyList<(int Element, bool Volume, bool Radial)> Elements
    {
        get
        {
            try
            {
                return ElectrodeCommand.Elements(_session.Journal.ModelPath);
            }
            catch (Exception unreadable) when (Unreadable(unreadable))
            {
                return [];
            }
        }
    }

    /// <summary>What a shape is called where it is to go.</summary>
    /// <param name="shape">The shape, as the document spells it.</param>
    /// <param name="radial">Whether its cross-section is turned into rings.</param>
    /// <returns>A ring where that is what a rectangle or a disk makes.</returns>
    public static string ShapeName(string shape, bool radial) => (shape, radial) switch
    {
        ("rectangle", true) => "ring",
        ("disk", true) => "ring of round wire",
        _ => shape,
    };

    /// <summary>The boxes to fill in for a shape, filled in with something reasonable.</summary>
    /// <param name="element">The field element it is to go in.</param>
    /// <param name="shape">The shape.</param>
    /// <returns>The boxes, in order.</returns>
    public IReadOnlyList<ElectrodeField> Form(int element, string shape)
    {
        ArgumentNullException.ThrowIfNull(shape);

        var place = Elements.FirstOrDefault(e => e.Element == element);
        var start = Suggested(element, shape) ?? new NewElectrode(shape, place.Volume ? [0.0, 0.0, 0.0] : [0.0, 0.0])
        {
            SizeMm = place.Volume ? [1.0, 1.0, 1.0] : [1.0, 1.0], RadiusMm = 0.5, LengthMm = 1.0, Axis = "z",
        };

        var axes = place.Volume ? 3 : 2;
        string Way(int a) => place.Radial ? a == 0 ? "along" : "outward" : "xyz"[a].ToString();
        var form = new List<ElectrodeField> { new("name", "Name", string.Empty), new("volts", "Potential, V", "0") };

        form.AddRange(Enumerable.Range(0, axes).Select(a => new ElectrodeField("at" + a, $"Middle {Way(a)}, mm", Written(start.AtMm[a]))));

        if (shape is "rectangle" or "box")
        {
            form.AddRange(Enumerable.Range(0, axes).Select(a => new ElectrodeField("size" + a, $"Size {Way(a)}, mm", Written(start.SizeMm![a]))));
        }
        else
        {
            form.Add(new ElectrodeField("radius", "Radius, mm", Written(start.RadiusMm!.Value)));
        }

        if (shape == "cylinder")
        {
            form.Add(new ElectrodeField("length", "Length, mm", Written(start.LengthMm!.Value)));
            form.Add(new ElectrodeField("axis", "Runs along x, y or z", start.Axis!));
        }

        return form;
    }

    /// <summary>Adds the electrode a form describes.</summary>
    /// <param name="element">The field element it goes in.</param>
    /// <param name="shape">The shape.</param>
    /// <param name="form">The boxes as filled in.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Add(int element, string shape, IReadOnlyList<ElectrodeField> form)
    {
        ArgumentNullException.ThrowIfNull(form);

        var numbers = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var field in form.Where(f => f.Key is not ("name" or "axis")))
        {
            if (Number(field.Value) is not { } value)
            {
                Status = $"{field.Label.Split(',')[0]} is a number, and '{field.Value.Trim()}' is not one.";
                return false;
            }

            numbers[field.Key] = value;
        }

        double[]? Several(string key) => numbers.ContainsKey(key + "0")
            ? [.. Enumerable.Range(0, 3).Where(a => numbers.ContainsKey(key + a)).Select(a => numbers[key + a])]
            : null;
        double? One(string key) => numbers.TryGetValue(key, out var value) ? value : null;

        var name = form.First(f => f.Key == "name").Value.Trim();
        var wanted = new NewElectrode(shape, Several("at")!)
        {
            Name = name.Length == 0 ? null : name,
            Element = element,
            SizeMm = Several("size"),
            RadiusMm = One("radius"),
            LengthMm = One("length"),
            Axis = form.FirstOrDefault(f => f.Key == "axis")?.Value.Trim(),
            Volts = numbers["volts"],
        };

        return Do(
            () => ElectrodeCommand.Add(_session.Journal.ModelPath, wanted),
            path => $"einzel electrode add {path} --shape {shape} --element {element} --at-mm {Written(wanted.AtMm)} --volts {Written(wanted.Volts)}"
                + (wanted.Name is { } called ? $" --name {ShellSession.Quoted(called)}" : string.Empty)
                + (wanted.SizeMm is { } size ? $" --size-mm {Written(size)}" : string.Empty)
                + (wanted.RadiusMm is { } radius ? $" --radius-mm {Written(radius)}" : string.Empty)
                + (wanted.LengthMm is { } length ? $" --length-mm {Written(length)} --axis {wanted.Axis}" : string.Empty));
    }

    private NewElectrode? Suggested(int element, string shape)
    {
        try
        {
            return ElectrodeCommand.Suggest(_session.Journal.ModelPath, element, shape);
        }
        catch (Exception unreadable) when (Unreadable(unreadable))
        {
            return null;
        }
    }

    private bool Do(Func<(string Text, ElectrodeEditOutcome Outcome)> change, Func<string, string> command)
    {
        try
        {
            var (text, outcome) = change();

            if (!outcome.Applied)
            {
                var why = outcome.Errors[0];
                Status = $"Not done, because then {why.Constraint}.";
                return false;
            }

            var described = outcome.Changed.LastOrDefault(c => c.StartsWith(outcome.Name, StringComparison.Ordinal))
                ?? $"{outcome.Action} {outcome.Name}";

            // A name with a quote in it has no spelling on a command line here.
            _ = outcome.Name.Contains('"', StringComparison.Ordinal)
                ? _session.Edit(described, text)
                : _session.Edit(described, text, command(ShellSession.Quoted(_session.Journal.ModelPath)));
            Made = outcome.Action is "add" or "copy" ? (outcome.Repeated ? outcome.Name + "-0" : outcome.Name, outcome.Element) : null;
            Status = string.Join(" ", outcome.Notes.Select(n => char.ToUpperInvariant(n[0]) + n[1..] + "."));

            return true;
        }
        catch (Exception refused) when (Unreadable(refused))
        {
            // The file held by another program, or on a drive that has gone, is a reason to show
            // like any other: thrown out of a click it would take the window and its undo with it.
            Status = $"Not done: {Why(refused)}"
                + ((refused as EinzelException)?.Error.Suggestion is { } how ? $" - {how}." : ".");
            return false;
        }
    }

    internal static bool Unreadable(Exception e) => e is EinzelException or System.IO.IOException or UnauthorizedAccessException;

    /// <summary>Why something could not be done, from inside whatever gathered it up on its way from work done side by side.</summary>
    internal static string Why(Exception e) => e is AggregateException { InnerException: { } first }
        ? Why(first)
        : (e as EinzelException)?.Error.Constraint ?? e.Message.TrimEnd('.');

    private double[]? Typed(params string?[] axes)
    {
        var by = new double[3];

        for (var a = 0; a < 3; a++)
        {
            if (string.IsNullOrWhiteSpace(axes[a]))
            {
                continue;
            }

            if (Number(axes[a]!) is not { } value)
            {
                Status = $"How far is a number of millimeters, and '{axes[a]!.Trim()}' is not one.";
                return null;
            }

            by[a] = value;
        }

        if (by.All(d => d == 0.0))
        {
            Status = "Type how far to go along at least one axis.";
            return null;
        }

        return by;
    }

    // The document's own way of writing a number: a point, and no grouping.
    private static double? Number(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private static string Written(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Written(IReadOnlyList<double> values) => string.Join(',', values.Select(Written));
}
