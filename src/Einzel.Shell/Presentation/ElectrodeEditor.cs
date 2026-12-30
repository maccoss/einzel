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
public sealed partial class ElectrodeEditor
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
    public string Status
    {
        get;
        private set => (field, _said, StatusOfAdding) = (value, _session.Journal.Entries.Count, false);
    } = string.Empty;

    /// <summary>Whether <see cref="Status"/> is why the form for a new electrode was refused, which is no business of the selected one's card.</summary>
    public bool StatusOfAdding { get; private set; }

    /// <summary>Whether <see cref="Status"/> is why something was not done, rather than a note on what was.</summary>
    public bool Refused => Status.Length > 0 && !_noted;

    // Whether what is shown is a note on what was done, and how long the journal was when it was said.
    private bool _noted;
    private int _said;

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

        _copy = selected?.Name;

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

        // What the last change had to say stays while it is still about what is selected, and still the last change.
        if (Target is null || was is null || (Target.Name, Target.Element) != (was.Name, was.Element)
            || _said != _session.Journal.Entries.Count)
        {
            Status = string.Empty;
            _noted = false;
        }

        KeepCorner(was);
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
            path => $"einzel electrode move {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --by-mm {Written(byMm)}");
    }

    /// <summary>Makes the selected electrode larger or smaller at one face, by what was typed.</summary>
    /// <param name="face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
    /// <param name="grow">How much larger, in <see cref="GrowsBy"/>; less than zero for smaller.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Resize(string face, string? grow)
    {
        if (Number(grow) is { } much)
        {
            return Resize(face, much);
        }

        _noted = false;
        Status = ElectrodeCommand.GoesRound(face)
            ? "How much longer is a number of degrees, less than zero for shorter."
            : "How much larger is a number of millimeters, less than zero for smaller.";
        return false;
    }

    /// <summary>Makes the selected electrode larger or smaller at one face.</summary>
    /// <param name="face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
    /// <param name="grow">How much larger, in <see cref="GrowsBy"/>; less than zero for smaller.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Resize(string face, double grow) => Target is { } t && Do(
        () => ElectrodeCommand.Resize(_session.Journal.ModelPath, t.Name, face, grow, t.Element),
        path => ElectrodeCommand.GoesRound(face)
            ? $"einzel electrode resize {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --face {face} --grow-deg {Written(grow)}"
            : $"einzel electrode resize {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --face {face} --grow-mm {Written(grow)}");

    /// <summary>What a face is made larger by: degrees where a part of a ring begins or ends, and millimeters anywhere else.</summary>
    /// <param name="face">The face, or null for none.</param>
    /// <returns>The unit, as it stands beside the box.</returns>
    public static string GrowsBy(string? face) => ElectrodeCommand.GoesRound(face) ? "deg" : "mm";

    /// <summary>What can be done to the selected electrode by dragging, above the boxes for how far; empty where it cannot be moved.</summary>
    public string DragHint => Target is not { Axes.Length: > 0 } t ? string.Empty
        : "Drag it in the picture"
            + (t.Faces.Count > 0 ? ", or one of its square handles to change its size" : OutlineHeld(false) is not null ? ", or one of its corners to change its shape" : string.Empty)
            + (t.Turns.Length > 0 ? ", or the round handle off its corner to turn it" : string.Empty)
            + ". Or type how far, in millimeters:";

    /// <summary>The axes the selected electrode can be turned about, as the card lists them.</summary>
    public IReadOnlyList<string> TurnWays => [.. (Target?.Turns ?? string.Empty).Select(a => $"about {a}")];

    /// <summary>Turns the selected electrode about its own middle, by what was typed.</summary>
    /// <param name="way">Which of <see cref="TurnWays"/>.</param>
    /// <param name="typed">How far, in degrees.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Turn(int way, string? typed)
    {
        if (Target is not { } t || way < 0 || way >= t.Turns.Length)
        {
            return false;
        }

        if (Number(typed) is not { } degrees)
        {
            _noted = false;
            Status = "How far to turn it is a number of degrees, less than zero for clockwise.";
            return false;
        }

        return TurnBy(t.Turns[way], degrees);
    }

    private bool TurnBy(char about, double degrees) => Target is { } t && Do(
            () => ElectrodeCommand.Turn(_session.Journal.ModelPath, t.Name, about.ToString(), degrees, t.Element),
            path => $"einzel electrode turn {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --about {about} --degrees {Written(degrees)}");

    /// <summary>Does what a drag asked for: a move, a turn, or a change of size or shape.</summary>
    /// <param name="step">The drag.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Make(ElectrodeStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Turned ? TurnBy(step.Axis, step.Mm) : step.Corner is { } corner ? Shape(corner) : step.Face is { } face ? Resize(face, step.Mm) : MoveBy(step.ByMm);
    }

    /// <summary>What a face of the selected electrode is called.</summary>
    /// <param name="face">The face, of <see cref="ElectrodeCommand.Faces"/>.</param>
    /// <returns>Which axis it is across and which end of it; for a ring, its bore and its outside.</returns>
    public string FaceName(string face) => FaceName(face, Target?.Radial == true);

    private static string FaceName(string face, bool radial)
    {
        ArgumentNullException.ThrowIfNull(face);

        return (face, radial) switch
        {
            (ElectrodeCommand.Radius, _) => "radius",
            (ElectrodeCommand.Inside, _) => "bore",
            (ElectrodeCommand.Begins, _) => "where it begins",
            (ElectrodeCommand.Ends, _) => "where it ends",
            ("low-y", true) => "bore",
            ("high-y", true) => "outside",
            _ => $"{face.Split('-')[0]} {face[^1]} side",
        };
    }

    /// <summary>How much larger something is at a face, in words.</summary>
    /// <param name="face">Which.</param>
    /// <param name="much">How much, less than zero for smaller.</param>
    /// <param name="radial">Whether its y sides are a ring's bore and outside.</param>
    /// <returns>As in "2 mm larger at its high x side".</returns>
    internal static string Grown(string face, double much, bool radial = false) => ElectrodeCommand.GoesRound(face)
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(much):0.######} degrees {(much < 0.0 ? "shorter" : "longer")} {FaceName(face, radial)}")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(much):0.######} mm {(much < 0.0 ? "smaller" : "larger")} {(face == ElectrodeCommand.Radius ? "in" : "at its")} {FaceName(face, radial)}");

    /// <summary>What a drag has done so far, in words.</summary>
    /// <param name="step">The drag.</param>
    /// <returns>How far, and along which axis or at which face.</returns>
    public string Said(ElectrodeStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        if (step.Corner is { } corner)
        {
            return Said(corner);
        }

        if (step.Turned)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{step.Mm:+0.######;-0.######;0} degrees about {step.Axis}");
        }

        return step.Face is { } face
            ? Grown(face, step.Mm, Target?.Radial == true)
            : string.Create(CultureInfo.InvariantCulture, $"{step.Mm:+0.######;-0.######;0} mm {AxisLabel(step.Axis)}");
    }

    /// <summary>
    /// What the selected electrode holds that can be set by itself: its constant potential, and an amplitude for each
    /// generator of its field, or for one to be made where the field has none.
    /// </summary>
    /// <remarks>
    /// The key is the generator's name, and null for the constant potential. One whose copies hold different values has no
    /// box for it: there is no one number to put there.
    /// </remarks>
    public IReadOnlyList<(string? Drive, string Label, string Value)> Holds => Target is not { } t ? [] :
    [
        .. t.Volts is { } dc ? new (string?, string, string)[] { (null, "Potential, V", Shown(dc)) } : [],
        .. t.Supplies.Where(s => s.Volts is not null)
            .Select(s => ((string?)s.Drive, s.Drive.Length == 0 ? "RF amplitude, V" : $"Amplitude of '{s.Drive}', V", Shown(s.Volts!.Value))),
        .. NoRf ? new (string?, string, string)[] { (string.Empty, "RF amplitude, V", "0") } : [],
    ];

    /// <summary>The frequency a field's first generator is made with, in megahertz: a middling one, and a setting from then on.</summary>
    public const double FirstMegahertz = 1.0;

    /// <summary>Whether another generator can be given to the selected electrode's field, beside those it has.</summary>
    public bool TakesAnother => Target is { Supplies.Count: > 0 } t && (t.Volts is not null || t.Copies > 1);

    /// <summary>The boxes another generator is made from.</summary>
    /// <returns>Its name, its frequency, and what the selected electrode has from it.</returns>
    /// <remarks>It starts a tenth of the way to the frequency the first one is made with, where ions held by that one may swing.</remarks>
    public IReadOnlyList<ElectrodeField> GeneratorForm() =>
    [
        new("name", "Name", Enumerable.Range(1, 99).Select(i => i == 1 ? "excite" : $"excite{i}").First(name => Target?.Supplies.Any(s => s.Drive == name) != true)),
        new("frequency", "Frequency, MHz", Written(FirstMegahertz / 10.0)),
        new("amplitude", "Amplitude here, V", string.Empty),
    ];

    /// <summary>Makes another generator for the selected electrode's field, and connects the electrode to it.</summary>
    /// <param name="form">The boxes, filled in.</param>
    /// <returns>Whether the model changed.</returns>
    /// <remarks>
    /// The other electrodes have a box for it from then on. A pair driven against each other is one given an amplitude and the other
    /// the same with a minus sign.
    /// </remarks>
    public bool AddGenerator(IReadOnlyList<ElectrodeField> form)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (Target is not { } t || !TakesAnother)
        {
            return false;
        }

        string Typed(string key) => form.FirstOrDefault(f => f.Key == key)?.Value?.Trim() ?? string.Empty;

        if (Number(Typed("frequency")) is not { } frequency || Volts(Typed("amplitude")) is not { } volts)
        {
            _noted = false;
            Status = "Another frequency needs a number of megahertz, and the volts this electrode has at it.";
            return false;
        }

        var called = Typed("name");

        return Do(
            () => ElectrodeCommand.SetVolts(_session.Journal.ModelPath, t.Name, null, volts, called, t.Element, frequency),
            path => $"einzel electrode set {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --rf-volts {Written(volts)} --drive{ShellSession.Given(called)} --rf-mhz {Written(frequency)}",
            called);
    }

    /// <summary>What works out one of the things the selected electrode holds, as the settings list writes it; null where it is a number of its own.</summary>
    /// <param name="drive">Which, of <see cref="Holds"/>.</param>
    /// <returns>An equals sign and the formula, or null.</returns>
    public string? FormulaOf(string? drive) =>
        (drive is null ? Target?.Formula : Target?.Supplies.FirstOrDefault(s => s.Drive == drive)?.Formula) is { } formula ? "= " + formula : null;

    // Whether the selected electrode could have RF and its field has no generator. One of its own with no one potential is a printed board, which could not.
    private bool NoRf => Target is { Supplies.Count: 0 } t && (t.Volts is not null || t.Copies > 1);

    /// <summary>Why there is no box for something the selected electrode holds, or null where there is one for everything.</summary>
    public string? HoldsAbout => Target is { Copies: > 1 } t && (t.Volts is null || t.Supplies.Any(s => s.Volts is null))
        ? "Its copies do not all hold the same, so what they hold is changed by the settings under Instrument."
        : null;

    /// <summary>Sets one of the things the selected electrode holds, by what was typed.</summary>
    /// <param name="drive">Which, of <see cref="Holds"/>: a generator's name, or null for the constant potential.</param>
    /// <param name="typed">The volts, or a formula over the model's settings.</param>
    /// <returns>Whether the model changed.</returns>
    public bool SetVolts(string? drive, string? typed)
    {
        if (Target is not { } t || Holds.FirstOrDefault(h => h.Drive == drive) is not { Label: not null } held)
        {
            return false;
        }

        if (Volts(typed) is not { } volts)
        {
            _noted = false;
            Status = $"What it holds is a number of volts, and '{typed?.Trim()}' is not one. Or start with = for a formula.";
            return false;
        }

        // Compared as it is shown: the box holds six figures of a value that may have more.
        if (volts.Formula is null && Shown(volts.Number) == held.Value)
        {
            Status = FormulaOf(drive) is { } formula ? $"It is that already, by the formula {formula}, and goes on following it." : string.Empty;
            return false;
        }

        if (drive is not null && NoRf)
        {
            return Do(
                () => ElectrodeCommand.SetVolts(_session.Journal.ModelPath, t.Name, null, volts, null, t.Element, FirstMegahertz),
                path => $"einzel electrode set {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --rf-volts {Written(volts)} --rf-mhz {Written(FirstMegahertz)}");
        }

        return Do(
            () => drive is null
                ? ElectrodeCommand.SetVolts(_session.Journal.ModelPath, t.Name, volts, element: t.Element)
                : ElectrodeCommand.SetVolts(_session.Journal.ModelPath, t.Name, null, volts, drive, t.Element),
            path => drive is null
                ? $"einzel electrode set {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --volts {Written(volts)}"
                : $"einzel electrode set {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --rf-volts {Written(volts)}"
                    + (drive.Length == 0 ? string.Empty : $" --drive{ShellSession.Given(drive)}"),
            drive);
    }

    // A number, or a formula with the settings called what the list calls them.
    private ElectrodeVolts? Volts(string? typed)
    {
        if (Number(typed) is { } number)
        {
            return number;
        }

        try
        {
            return ParameterCommand.FormulaFrom(typed ?? string.Empty, ParameterCommand.Names(_session.Journal.ModelPath)) is { } formula
                ? ElectrodeVolts.From(formula)
                : null;
        }
        catch (Exception unreadable) when (Unreadable(unreadable))
        {
            return null;
        }
    }

    private static string Written(ElectrodeVolts volts) => volts.Formula is { } formula ? $"\"{formula}\"" : Written(volts.Number);

    /// <summary>Puts a copy of the selected electrode where a move by what was typed would put it.</summary>
    /// <param name="x">Along x, in millimeters.</param>
    /// <param name="y">Along y.</param>
    /// <param name="z">Along z.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Copy(string? x, string? y, string? z) => Target is { } t && Typed(x, y, z) is { } by && Do(
        () => ElectrodeCommand.Copy(_session.Journal.ModelPath, t.Name, by, name: null, t.Element),
        path => $"einzel electrode copy {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --by-mm {Written(by)}");

    /// <summary>Gives the selected electrode another name.</summary>
    /// <param name="name">What to call it.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Rename(string? name)
    {
        var called = name?.Trim() ?? string.Empty;

        return Target is { } t && called != t.Name && Do(
            () => ElectrodeCommand.Rename(_session.Journal.ModelPath, t.Name, called, t.Element),
            path => $"einzel electrode rename {path} --name{ShellSession.Given(t.Name)} --element {t.Element} --as{ShellSession.Given(called)}");
    }

    /// <summary>Removes the selected electrode.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool Remove() => Target is { } t && Do(
        () => ElectrodeCommand.Remove(_session.Journal.ModelPath, t.Name, t.Element),
        path => $"einzel electrode remove {path} --name{ShellSession.Given(t.Name)} --element {t.Element}");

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

    /// <summary>A form filled in again for the same thing changed, with what somebody typed in it kept.</summary>
    /// <param name="shown">The boxes as they are.</param>
    /// <param name="offered">What they were filled in with.</param>
    /// <param name="fresh">The boxes as they would be made now.</param>
    /// <returns>The new boxes; one whose value is not what it was filled in with has the value typed.</returns>
    public static IReadOnlyList<ElectrodeField> Kept(IReadOnlyList<ElectrodeField> shown, IReadOnlyList<string> offered, IReadOnlyList<ElectrodeField> fresh)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(offered);
        ArgumentNullException.ThrowIfNull(fresh);

        return
        [
            .. fresh.Select((f, i) => new ElectrodeField(
                f.Key, f.Label, i < shown.Count && i < offered.Count && shown[i].Key == f.Key && shown[i].Value != offered[i] ? shown[i].Value : f.Value)),
        ];
    }

    /// <summary>What a shape is called where it is to go.</summary>
    /// <param name="shape">The shape, as the document spells it.</param>
    /// <param name="radial">Whether its cross-section is turned into rings.</param>
    /// <returns>A ring where that is what a rectangle or a disk makes.</returns>
    public static string ShapeName(string shape, bool radial) => (shape, radial) switch
    {
        ("rectangle", true) => "ring",
        ("disk", true) => "ring of round wire",
        ("mesh", _) => "part from a file",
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
        var ring = place.Radial && shape == "rectangle";
        var form = new List<ElectrodeField> { new("name", "Name", string.Empty), new("volts", "Potential, V", "0") };

        form.AddRange(Enumerable.Range(0, ring ? 1 : axes)
            .Select(a => new ElectrodeField("at" + a, place.Radial && a == 1 ? "Middle from the axis, mm" : $"Middle {Way(a)}, mm", Written(start.AtMm[a]))));

        if (ring)
        {
            var half = start.SizeMm![1] / 2.0;

            form.Add(new ElectrodeField("size0", "Length along, mm", Written(start.SizeMm[0])));
            form.Add(new ElectrodeField("inner", "Inner radius, mm", Written(Math.Max(0.0, start.AtMm[1] - half))));
            form.Add(new ElectrodeField("outer", "Outer radius, mm", Written(start.AtMm[1] + half)));
        }
        else if (shape is "rectangle" or "box")
        {
            form.AddRange(Enumerable.Range(0, axes).Select(a => new ElectrodeField("size" + a, $"Size {Way(a)}, mm", Written(start.SizeMm![a]))));
        }
        else if (shape == ElectrodeCommand.Ring)
        {
            form.Add(new ElectrodeField("inner", "Inner radius, mm", Written(start.InnerMm ?? 0.5)));
            form.Add(new ElectrodeField("outer", "Outer radius, mm", Written(start.OuterMm ?? 1.0)));
        }
        else
        {
            form.Add(new ElectrodeField("radius", "Radius, mm", Written(start.RadiusMm!.Value)));
        }

        if (shape is "cylinder" or ElectrodeCommand.Ring)
        {
            form.Add(new ElectrodeField("length", "Length, mm", Written(start.LengthMm!.Value)));
            form.Add(new ElectrodeField("axis", "Runs along x, y or z", start.Axis!));
        }

        // All the way round to begin with, and a part of one by changing either.
        if (shape == ElectrodeCommand.Ring)
        {
            form.Add(new ElectrodeField("from", "Begins at, degrees round it", "0"));
            form.Add(new ElectrodeField("to", "Ends at, degrees round it", "360"));
        }

        return form;
    }

    /// <summary>The boxes to fill in for a part read from a file, filled in with where its file puts it.</summary>
    /// <param name="part">The part.</param>
    /// <returns>The boxes, in order; none while the part cannot be read.</returns>
    public static IReadOnlyList<ElectrodeField> Form(PartLook? part) => part is not { AsksUnit: false } ? [] :
    [
        new("name", "Name", Path.GetFileNameWithoutExtension(part.File)),
        new("volts", "Potential, V", "0"),
        .. Enumerable.Range(0, 3).Select(a => new ElectrodeField("at" + a, $"Middle {"xyz"[a]}, mm", Placed(part, a))),
    ];

    private static string Placed(PartLook part, int axis) => Written(Math.Round(0.5 * (part.LowMm[axis] + part.HighMm[axis]), 4) + 0.0);

    /// <summary>Adds a part read from a file, copied to beside the model where the model's project does not reach it.</summary>
    /// <param name="element">The field element it goes in.</param>
    /// <param name="part">The part.</param>
    /// <param name="unit">What its lengths were said to be in, or null where its file says.</param>
    /// <param name="form">The boxes as filled in.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Add(int element, PartLook part, string? unit, IReadOnlyList<ElectrodeField> form)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(form);

        if (Numbers(form) is not { } numbers || Volts(form) is not { } volts)
        {
            return OfTheForm(false);
        }

        // Left as it was filled in, it is where the file puts it to the last digit, and not where a box rounded it to.
        var moved = Enumerable.Range(0, 3).Any(a => form.First(f => f.Key == "at" + a).Value.Trim() != Placed(part, a));
        var name = form.First(f => f.Key == "name").Value.Trim();
        var copy = FileCopy.Outside(_session.Journal.ModelPath, part.File);
        FileCopy? placed = null;

        var wanted = new NewElectrode("mesh", moved ? [.. Enumerable.Range(0, 3).Select(a => numbers["at" + a])] : [])
        {
            Name = name.Length == 0 ? null : name,
            Element = element,
            Volts = volts,
            File = part.File,
            FileUnit = unit,
            CopyFile = copy,
        };

        var did = Do(
            () =>
            {
                var made = ElectrodeCommand.Add(_session.Journal.ModelPath, wanted);

                made.Outcome.Copy?.Place();
                placed = made.Outcome.Copy;

                return made;
            },
            path => $"einzel electrode add {path} --shape mesh --file {ShellSession.Quoted(part.File)} --element {element} --volts {Written(wanted.Volts)}"
                + (unit is null ? string.Empty : $" --file-unit {unit}")
                + (moved ? $" --at-mm {Written(wanted.AtMm)}" : string.Empty)
                + (wanted.Name is { } called ? $" --name{ShellSession.Given(called)}" : string.Empty)
                + (copy ? " --copy" : string.Empty));

        if (!did && placed is not null)
        {
            try
            {
                placed.TakeBack();
            }
            catch (Exception kept) when (Unreadable(kept))
            {
                Status += $" {Path.GetFileName(placed.To)} was copied to beside the model, and could not be taken away again.";
            }
        }

        return OfTheForm(did);
    }

    /// <summary>Adds the electrode a form describes.</summary>
    /// <param name="element">The field element it goes in.</param>
    /// <param name="shape">The shape.</param>
    /// <param name="form">The boxes as filled in.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Add(int element, string shape, IReadOnlyList<ElectrodeField> form)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (Numbers(form) is not { } numbers || Volts(form) is not { } volts)
        {
            return OfTheForm(false);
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
            InnerMm = One("inner"),
            OuterMm = One("outer"),
            RadiusMm = One("radius"),
            LengthMm = One("length"),
            Axis = form.FirstOrDefault(f => f.Key == "axis")?.Value.Trim(),
            FromDegrees = One("from"),
            ToDegrees = One("to"),
            Volts = volts,
        };

        return OfTheForm(Do(
            () => ElectrodeCommand.Add(_session.Journal.ModelPath, wanted),
            path => $"einzel electrode add {path} --shape {shape} --element {element} --at-mm {Written(wanted.AtMm)} --volts {Written(wanted.Volts)}"
                + (wanted.Name is { } called ? $" --name{ShellSession.Given(called)}" : string.Empty)
                + (wanted.SizeMm is { } size ? $" --size-mm {Written(size)}" : string.Empty)
                + (wanted.InnerMm is { } inner ? $" --inner-mm {Written(inner)} --outer-mm {Written(wanted.OuterMm!.Value)}" : string.Empty)
                + (wanted.RadiusMm is { } radius ? $" --radius-mm {Written(radius)}" : string.Empty)
                + (wanted.LengthMm is { } length ? $" --length-mm {Written(length)} --axis {wanted.Axis}" : string.Empty)
                + (wanted.FromDegrees is { } from ? $" --from-deg {Written(from)} --to-deg {Written(wanted.ToDegrees!.Value)}" : string.Empty)));
    }

    // What is said of adding one is about the form, and not about the electrode whose card is up.
    private bool OfTheForm(bool did)
    {
        StatusOfAdding = !did;
        return did;
    }

    // What the form's potential box holds, or null with what is wrong with it said.
    private ElectrodeVolts? Volts(IReadOnlyList<ElectrodeField> form)
    {
        var field = form.First(f => f.Key == "volts");

        if (Volts(field.Value) is { } volts)
        {
            return volts;
        }

        _noted = false;
        Status = $"{field.Label.Split(',')[0]} is a number, and '{field.Value.Trim()}' is not one. Or start with = for a formula.";
        return null;
    }

    // What is typed in a form's boxes, or null with the first that is no number said.
    private Dictionary<string, double>? Numbers(IReadOnlyList<ElectrodeField> form)
    {
        var numbers = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var field in form.Where(f => f.Key is not ("name" or "axis" or "volts")))
        {
            if (Number(field.Value) is not { } value)
            {
                _noted = false;
                Status = $"{field.Label.Split(',')[0]} is a number, and '{field.Value.Trim()}' is not one.";
                return null;
            }

            numbers[field.Key] = value;
        }

        return numbers;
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

    // An electrode's potential is often another setting's: the bounds are that one's, and are not of the number typed.
    private static string Of(EinzelError why)
    {
        const string parameters = "/parameters/";

        if (!why.Path.StartsWith(parameters, StringComparison.Ordinal))
        {
            return why.Constraint;
        }

        var name = Words.Of(why.Path[parameters.Length..].Split('/')[0]);

        return why.Observed is { } was
            ? string.Create(CultureInfo.InvariantCulture, $"{name} would be {was.Value:G6} {was.Unit}, and {why.Constraint}")
            : $"for {name}, {why.Constraint}";
    }

    private bool Do(Func<(string Text, ElectrodeEditOutcome Outcome)> change, Func<string, string> command, string? drive = null, string? said = null)
    {
        _noted = false;

        try
        {
            var (text, outcome) = change();

            if (!outcome.Applied)
            {
                var why = outcome.Errors[0];
                Status = $"Not done, because then {Of(why)}."
                    + (why.Path.StartsWith("/fields/", StringComparison.Ordinal) && why.Suggestion is { } how ? $" {char.ToUpperInvariant(how[0])}{Words.AsTyped(how)[1..]}." : string.Empty);
                return false;
            }

            // A move along two axes is two changes, and the history says both.
            var lines = outcome.Changed.Where(c => c.StartsWith(outcome.Name, StringComparison.Ordinal)).ToList();
            var described = said ?? (lines.Count == 0 ? $"{outcome.Action} {outcome.Name}" : outcome.Action == "move" ? string.Join("; ", lines) : lines[^1]);

            // A name with a quote in it has no spelling on a command line here, whether it is the new one, the one it had or a generator's.
            _ = new[] { outcome.Name, Target?.Name, drive }.Any(n => n?.Contains('"', StringComparison.Ordinal) == true)
                ? _session.Edit(described, text)
                : _session.Edit(described, text, command(ShellSession.Quoted(_session.Journal.ModelPath)));
            Made = outcome.Action is "add" or "copy" or "rename" or "repeat" ? (outcome.Repeated ? outcome.Name + "-0" : outcome.Name, outcome.Element) : null;
            _noted = true;
            Status = string.Join(" ", outcome.Notes.Select(n => char.ToUpperInvariant(n[0]) + SettingName().Replace(n[1..], m => Words.Of(m.Value)) + "."));

            return true;
        }
        catch (Exception refused) when (Unreadable(refused))
        {
            // The file held by another program, or on a drive that has gone, is a reason to show
            // like any other: thrown out of a click it would take the window and its undo with it.
            Status = $"Not done: {Words.Refusal(refused)}.";
            return false;
        }
    }

    // A setting as the model spells it, to be written as the list beside the picture does. An electrode's name is in quotes.
    [System.Text.RegularExpressions.GeneratedRegex("(?<!['A-Za-z])[a-z]+(?:[A-Z][A-Za-z0-9]*)+(?!['A-Za-z0-9])")]
    private static partial System.Text.RegularExpressions.Regex SettingName();

    internal static bool Unreadable(Exception e) => e is EinzelException or System.IO.IOException or UnauthorizedAccessException;

    /// <summary>Why something could not be done, from inside whatever gathered it up on its way from work done side by side.</summary>
    internal static string Why(Exception e) => e is AggregateException { InnerException: { } first }
        ? Why(first)
        : (e as EinzelException)?.Error.Constraint ?? e.Message.TrimEnd('.');

    private double[]? Typed(params string?[] axes)
    {
        if (Distances(out var why, axes) is { } by)
        {
            return by;
        }

        _noted = false;
        Status = why;
        return null;
    }

    /// <summary>The distances typed in a box for each axis, or null with why there are none.</summary>
    internal static double[]? Distances(out string why, params string?[] axes)
    {
        var by = new double[3];

        why = string.Empty;

        for (var a = 0; a < 3; a++)
        {
            if (string.IsNullOrWhiteSpace(axes[a]))
            {
                continue;
            }

            if (Number(axes[a]!) is not { } value)
            {
                why = $"How far is a number of millimeters, and '{axes[a]!.Trim()}' is not one.";
                return null;
            }

            by[a] = value;
        }

        if (by.All(d => d == 0.0))
        {
            why = "Type how far to go along at least one axis.";
            return null;
        }

        return by;
    }

    // The document's own way of writing a number: a point, and no grouping.
    private static double? Number(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private static string Shown(double volts) => volts.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Written(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Written(IReadOnlyList<double> values) => string.Join(',', values.Select(Written));
}
