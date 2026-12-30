using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One parameter, or one of the model's other settings, as a row in the model tree.</summary>
/// <remarks>
/// <para>
/// A view of what <see cref="OutlineCommand"/> reported, and nothing more. This holds no
/// idea of what a parameter means, what its bounds imply, or whether a value is
/// reasonable - all of that is the engine's, reached through the command layer (UI-1).
/// </para>
/// <para>
/// <b>The unit is not decoration.</b> §16 asks for units on every field, and §9's rule
/// that <c>{"energy": 4000}</c> is a validation error exists because unit ambiguity is
/// the commonest source of silent wrongness. A row that showed 7 without saying
/// millimeters would be reintroducing exactly that at the point of entry.
/// </para>
/// </remarks>
public sealed partial class ParameterRow(ParameterOutline outline)
{
    /// <summary>The group a declared parameter is in, which is what the author of the model made to be changed.</summary>
    public const string Instrument = "Instrument";

    /// <summary>The row of a value the model gives outside its parameters.</summary>
    /// <param name="setting">What the outline says of it.</param>
    /// <param name="by">The parameter that gives it and nothing else, which is then what its box changes; null where none does.</param>
    /// <returns>The row.</returns>
    public static ParameterRow For(SettingOutline setting, ParameterOutline? by = null)
    {
        ArgumentNullException.ThrowIfNull(setting);

        return new ParameterRow(by is { Value: not null }
            ? by with { Name = setting.Path, Description = setting.Description, Used = true }
            : new ParameterOutline(
                setting.Path, setting.Value, setting.Expression, setting.Unit, setting.ResolvedSi,
                setting.Minimum, setting.Maximum, setting.Description, setting.Editable))
        {
            SetBy = by?.Name,
            Label = setting.Label,
            Group = setting.Group,
            Whole = setting.Whole,
            Choices = setting.Choices ?? [],
            Choice = setting.Choice,
            Scannable = setting.Variable || by is not null,
            Reads = setting.Reads ?? string.Empty,
        };
    }

    /// <summary>The model's own setting that gives it, which is what its box changes; null for one that is itself.</summary>
    public string? SetBy { get; private init; }

    /// <summary>What a study calls it.</summary>
    public string Varied => SetBy ?? Name;

    /// <summary>What a number with no unit is a number of, or empty.</summary>
    public string Reads { get; private init; } = string.Empty;

    /// <summary>What it is listed with.</summary>
    public string Group { get; private init; } = Instrument;

    /// <summary>Whether it is one the author made to be changed, rather than a value the model just gives.</summary>
    public bool Declared => Group == Instrument;

    /// <summary>Whether a scan can vary it: not a count, a formula or what the model does not give.</summary>
    public bool Scannable { get; private init; } = outline is { Editable: true, Value: not null, HeldByPhases: false };

    /// <summary>Whether it counts something.</summary>
    public bool Whole { get; private init; }

    /// <summary>The words it may hold, as the document writes them; none for a number.</summary>
    public IReadOnlyList<string> Choices { get; private init; } = [];

    /// <summary>The word it holds.</summary>
    public string? Choice { get; private init; }

    /// <summary>The words as they are shown.</summary>
    public IReadOnlyList<string> ChoicesShown => [.. Choices.Select(c => Words.Choice(Name, c))];

    /// <summary>Which of them it holds.</summary>
    public int ChoiceIndex => Choices.ToList().IndexOf(Choice ?? string.Empty);

    /// <summary>What an empty box means, shown in it.</summary>
    public string Blank => Words.Blank(Name);

    /// <summary>Whether it is chosen from a list.</summary>
    public bool Chosen => Choices.Count > 0;

    /// <summary>Whether it is a number typed in a box.</summary>
    public bool Typed => Editable && !Chosen;

    /// <summary>What the parameter is called.</summary>
    public string Name { get; } = outline.Name;

    /// <summary>Its value, or the expression that derives it.</summary>
    public string Shown { get; } = outline.Expression
        ?? (outline.Value is { } given ? Written(given) : null)
        ?? string.Empty;

    /// <summary>Its value in that unit; null for a calculated one.</summary>
    public double? Value { get; } = outline.Editable ? outline.Value : null;

    /// <summary>The least it declares it may be, or null.</summary>
    public double? Minimum { get; } = outline.Minimum;

    /// <summary>The most it declares it may be, or null.</summary>
    public double? Maximum { get; } = outline.Maximum;

    /// <summary>The unit its value is in.</summary>
    public string Unit { get; } = outline.Unit ?? string.Empty;

    /// <summary>The bounds it declares, as a phrase, or empty when it declares none.</summary>
    public string Bounds { get; } = OutlineCommand.BoundsText(outline) ?? string.Empty;

    /// <summary>Whether every phase gives it a value of its own, so that nothing typed here changes anything.</summary>
    public bool Held { get; } = outline.HeldByPhases;

    /// <summary>A value the model gives, as it is written: every digit of a whole number, which may be a seed, and ten of any other.</summary>
    internal static string Written(double value) => Math.Abs(value) < 1e15 && value == Math.Truncate(value)
        ? (value + 0.0).ToString("0", CultureInfo.InvariantCulture)
        : value.ToString("G10", CultureInfo.InvariantCulture);

    /// <summary>What it means, with each word it may hold called what the list beside it calls it.</summary>
    public string Description => Choices.Count == 0 ? _description
        : WordOf().Replace(_description, w => Choices.Contains(w.Value, StringComparer.Ordinal) && Words.Choice(Name, w.Value) is var shown && shown != w.Value ? $"\"{shown}\"" : w.Value);

    private readonly string _description = outline.Description ?? string.Empty;

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex WordOf();

    /// <summary>Whether a person may type into it.</summary>
    public bool Editable { get; } = outline.Editable;

    /// <summary>What a calculated parameter currently comes to, in the unit it is declared in.</summary>
    /// <remarks>
    /// In the column a typed value would be in, with its unit beside it, so a calculated
    /// length reads in the same millimeters as the lengths it was calculated from. It was
    /// shown in SI - "0.012 m" under a box holding 5 in mm - which is right and is a
    /// conversion for the reader to do. SI only where the declared unit is not known.
    /// </remarks>
    public string Calculated { get; } = outline.Editable || outline.ResolvedSi is not { } si
        ? string.Empty
        : OutlineCommand.InDeclaredUnit(si, outline.Unit) is { } declared
            ? declared.ToString("G6", CultureInfo.InvariantCulture)
            : si.ToString("G6", CultureInfo.InvariantCulture) + SiUnit(outline.Unit);

    /// <summary>The unit as it is shown: nothing for a plain number, which the format writes as 1.</summary>
    public string UnitShown => Unit == "1" ? string.Empty : Unit;

    /// <summary>The name in words.</summary>
    public string Label { get; private init; } = Words.Of(outline.Name);

    /// <summary>Whether it is one of the model's own settings that is worked out from others, whose formula may be typed over.</summary>
    public bool Tied => !Editable && Declared;

    /// <summary>Whether it is worked out from settings of the group <see cref="Instrument"/>, which is where it is changed.</summary>
    public bool Elsewhere => !Editable && !Declared;

    /// <summary>What the button that goes there does, for a reader that cannot see where it is.</summary>
    public string Leads => $"Change what {Label} is worked out from";

    /// <summary>What its box holds: the value, or the formula as somebody would type it.</summary>
    public string InBox => Tied ? "= " + Shown : Shown;

    /// <summary>Whether nothing in the model uses it, so that it may be taken out.</summary>
    public bool Removable { get; } = !outline.Used;

    /// <summary>What the button that takes it out does, for a reader that cannot see where it is.</summary>
    public string Removes => $"Remove {Label}";

    /// <summary>What the box a formula is in holds, for the same reason.</summary>
    public string Works => $"formula of {Label}";

    /// <summary>The line under the row: its bounds, what a number with no unit is of, or what a setting that is not the model's own is calculated from.</summary>
    public string Detail => SetBy is { } by ? string.Join("; ", new[] { Bounds, Reads, $"the same as {Words.Of(by)}, under {Instrument}" }.Where(t => t.Length > 0))
        : Editable || Tied ? (Held ? "each phase sets this: see " + ModelSettings.Phases : Declared ? Bounds : Reads)
        : "= " + Shown + (Declared ? string.Empty : ", under " + Instrument);

    /// <summary>What somebody pointing at the row, or typing in it, is told: the name as the document has it, and what it means.</summary>
    public string About => (Declared ? Name : Label) + (Description.Length > 0 ? " - " + Description : string.Empty);

    /// <summary>Whether a search finds the row, by its name, the name in words, or what it means.</summary>
    /// <param name="text">What was typed; every word of it has to be found.</param>
    /// <returns>True where it does, and for an empty search.</returns>
    public bool Matches(string? text) => Finds(text, described: true);

    /// <summary>Whether a search finds the row by its name alone.</summary>
    /// <param name="text">What was typed.</param>
    /// <returns>True where every word of it is in the name.</returns>
    public bool IsNamed(string? text) => Finds(text, described: false);

    private bool Finds(string? text, bool described) =>
        (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            Name.Contains(word, StringComparison.OrdinalIgnoreCase)
            || Label.Contains(word, StringComparison.OrdinalIgnoreCase)
            || (described && (Description.Contains(word, StringComparison.OrdinalIgnoreCase) || _description.Contains(word, StringComparison.OrdinalIgnoreCase))));

    /// <summary>What a screen reader says about the row's value box beyond its name.</summary>
    /// <remarks>
    /// <para>
    /// The unit and the bounds, because those are what the label and the line beneath it show
    /// a sighted reader and neither is part of the box. A value read out as "50" without
    /// "millimeters" is the unit ambiguity §9 refuses in a document, met at the keyboard.
    /// </para>
    /// <para>
    /// A ratio's unit is written <c>1</c>, which is right in a document and reads as "in 1"
    /// aloud, so it is said as what it means.
    /// </para>
    /// </remarks>
    public string Help => Name + ", " + (Unit.Length > 0 && Unit != "1" ? "in " + Unit : Reads.Length > 0 ? Reads : "dimensionless")
        + (Bounds.Length > 0 ? ", " + Bounds : string.Empty);

    /// <summary>The SI unit a declared unit reduces to, as a suffix.</summary>
    /// <remarks>
    /// Asked of the unit registry rather than mapped here, because which SI unit a
    /// dimension has is format knowledge and UI-1 puts that outside the shell. A unit the
    /// registry does not know reduces to nothing, and the value is then shown bare rather
    /// than with a guess.
    /// </remarks>
    private static string SiUnit(string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared))
        {
            return string.Empty;
        }

        var symbol = OutlineCommand.SiUnitOf(declared);

        return string.IsNullOrEmpty(symbol) ? string.Empty : " " + symbol;
    }
}

/// <summary>What became of a value typed into the model tree.</summary>
public enum ParameterEdit
{
    /// <summary>The text is what the row already shows, so nothing was done.</summary>
    Unchanged,

    /// <summary>The edit went through the journal and the tree was re-read.</summary>
    Applied,

    /// <summary>Nothing was applied, and <see cref="ModelTreeViewModel.Status"/> says why.</summary>
    Refused,
}

/// <summary>
/// The model tree: what the model declares, editable, validated as it is typed (§16).
/// </summary>
/// <remarks>
/// <para>
/// <b>It knows no file format.</b> UI-1 puts format knowledge outside the shell, so the
/// tree is whatever <c>einzel outline</c> reported and an edit is whatever
/// <c>OutlineCommand.WithParameter</c> produced. A window that parsed the document to
/// build a tree would be growing its own idea of what a model is, and the two would come
/// to disagree.
/// </para>
/// <para>
/// <b>Every edit goes through the journal</b>, not to the file, so a change made here is
/// undoable by an agent connected to the same session and vice versa (MCP-1, GRD-9).
/// </para>
/// <para>
/// <b>Validation is live and never blocks.</b> A parameter typed out of bounds leaves the
/// tree standing with the error against it, because a tree that vanished when the value
/// went invalid would disappear exactly when it is most needed. That is the same
/// taint-never-block rule the rest of the platform follows, applied to input.
/// </para>
/// </remarks>
public sealed partial class ModelTreeViewModel : INotifyPropertyChanged
{
    private readonly ShellSession _session;
    private string _status = string.Empty;
    private string _search = string.Empty;
    private bool _showCalculated;
    private string _group = ParameterRow.Instrument;
    private bool _valid;

    /// <summary>Opens the tree over a session.</summary>
    /// <param name="session">The session, which owns the journal and the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public ModelTreeViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;

        Refresh();

        // A model whose author declared nothing to change opens on what it does give, not on an empty list.
        if (Parameters.FirstOrDefault() is { Declared: false } first)
        {
            Group = first.Group;
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The parameters, in document order.</summary>
    public ObservableCollection<ParameterRow> Parameters { get; } = [];

    /// <summary>The parameters listed: those a search finds, calculated ones only when asked for.</summary>
    /// <remarks>
    /// A device has as many calculated parameters as free ones, and nothing can be typed into
    /// them, so they are left out until <see cref="ShowCalculated"/> - but a search looks
    /// through all of them, since somebody looking for a name wants to be told where it is.
    /// </remarks>
    public ObservableCollection<ParameterRow> Listed { get; } = [];

    /// <summary>What is typed in the search box.</summary>
    public string Search
    {
        get => _search;
        set
        {
            _search = value ?? string.Empty;
            List();
        }
    }

    /// <summary>Whether calculated parameters are listed without being searched for.</summary>
    public bool ShowCalculated
    {
        get => _showCalculated;
        set
        {
            _showCalculated = value;
            List();
        }
    }

    /// <summary>The groups there are, in the order they are offered: what the author made to be changed first.</summary>
    public IReadOnlyList<string> Groups => [.. Parameters.Select(p => p.Group).Prepend(ParameterRow.Instrument).Distinct()];

    /// <summary>Which group is listed. A search looks through them all.</summary>
    public string Group
    {
        get => _group;
        set
        {
            _group = value ?? ParameterRow.Instrument;
            List();
        }
    }

    /// <summary>How many of the parameters are listed, and which are not.</summary>
    public string ListedText
    {
        get
        {
            var group = Parameters.Where(p => p.Group == _group).ToList();
            var calculated = group.Count(p => !p.Editable);

            return string.IsNullOrWhiteSpace(_search)
                ? $"{group.Count - calculated} settings"
                    + (calculated > 0 ? $", {calculated} calculated from them" : string.Empty)
                : Listed.Count == 0
                    ? $"nothing matches '{_search.Trim()}'"
                    : $"{Listed.Count} of {Parameters.Count} match";
        }
    }

    /// <summary>What the journal says has happened, one line per entry.</summary>
    public ObservableCollection<string> Journal { get; } = [];

    /// <summary>
    /// Every action this session has taken, as the command line that would repeat it.
    /// </summary>
    /// <remarks>
    /// Amendment 25 in the window: a person can read what they just did as something
    /// they could have typed, and hand it to an agent unchanged.
    /// </remarks>
    public ObservableCollection<string> Commands { get; } = [];

    /// <summary>Whether the model validates as it stands.</summary>
    public bool Valid
    {
        get => _valid;
        private set
        {
            _valid = value;
            Changed(nameof(Valid));
        }
    }

    /// <summary>What validation had to say, or the model's name when it is happy.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            Changed(nameof(Status));
        }
    }

    /// <summary>Whether there is an edit that still stands, to be reversed.</summary>
    /// <remarks>
    /// The journal's answer rather than a count kept here, because an agent on the same
    /// session can make or reverse an edit between two of the window's.
    /// </remarks>
    public bool CanUndo => _session.Journal.CanUndo;

    /// <summary>Whether there is an edit that was undone and can be put back.</summary>
    public bool CanRedo => _session.Journal.CanRedo;

    /// <summary>Takes a value as a person typed it, and applies it if it says something.</summary>
    /// <param name="row">The row it was typed into.</param>
    /// <param name="text">What is in the box.</param>
    /// <returns>What became of it; <see cref="Status"/> says why when it was refused.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>Here rather than in the window, so it is tested where the window cannot be.</b>
    /// Every rule in it is one a person meets at the keyboard, and each has a way to be
    /// wrong that a test can see and a screenshot cannot: a box left as it was must record
    /// nothing, or tabbing through the tree writes a journal entry per row it passes.
    /// </para>
    /// <para>
    /// <b>Parsed invariantly, whatever the machine's locale</b>, because the document being
    /// edited is invariant: <c>1,5</c> is refused rather than read as fifteen, which is what
    /// a parser told to accept group separators would make of it.
    /// </para>
    /// <para>
    /// A derived parameter is refused by name before anything is parsed. Its value is its
    /// expression's, so there is nothing to set, and saying which parameters it is over is
    /// more use than saying the box is read-only.
    /// </para>
    /// </remarks>
    public ParameterEdit Commit(ParameterRow row, string? text)
    {
        ArgumentNullException.ThrowIfNull(row);

        var typed = text?.Trim() ?? string.Empty;

        if (string.Equals(typed, row.InBox, StringComparison.Ordinal))
        {
            return ParameterEdit.Unchanged;
        }

        typed = row.Declared ? AsFormula(typed) : typed;

        if (row.Declared && (typed.StartsWith('=') || row.Tied))
        {
            return Work(row, typed) ? ParameterEdit.Applied : ParameterEdit.Refused;
        }

        if (!row.Editable)
        {
            Status = $"{row.Name} is calculated, so its value is its expression's - "
                + $"set one of the parameters in {row.Shown}";

            return ParameterEdit.Refused;
        }

        // An emptied box takes the value out of the model, for those a model may do without.
        if (typed.Length == 0 && !row.Declared)
        {
            return Set($"left {row.Label} out", [(row.Name, ModelSettings.None)]) ? ParameterEdit.Applied : ParameterEdit.Refused;
        }

        if (typed.StartsWith('='))
        {
            Status = $"Only the settings under {ParameterRow.Instrument} are worked out by a formula; {row.Label} takes a number";

            return ParameterEdit.Refused;
        }

        if (!row.Declared && ModelSettings.IsGasMass(row.Name) && NamedGas.Called(typed) is { } gas)
        {
            if (!Set($"set the gas to {gas.Name}", [(row.Name, gas.Name)]))
            {
                return ParameterEdit.Refused;
            }

            // A cross section is of one ion in one gas, and the one there was measured in the other.
            if (Valid && Parameters.FirstOrDefault(p => p.Name == ModelSettings.GasCrossSection && p.InBox.Length > 0) is { } section)
            {
                Status = $"The gas is {gas.Name}. The {section.Label}, {section.Shown} {section.UnitShown}, is an ion's in one gas: enter this ion's in {gas.Name}.";
            }

            return ParameterEdit.Applied;
        }

        if (!double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            Status = $"'{typed}' is not a number"
                + (ModelSettings.IsGasMass(row.Name) ? ", nor one of the gases known by name: " + string.Join(", ", NamedGas.All.Select(g => g.Name)) : string.Empty)
                + $". {row.Name} is in "
                + (row.Unit.Length > 0 ? row.Unit : "no unit")
                + ", so write the magnitude alone, with a point for the decimal"
                + (row.Declared ? ", or start with = for a formula" : string.Empty);

            return ParameterEdit.Refused;
        }

        return Set(row.Name, value) ? ParameterEdit.Applied : ParameterEdit.Refused;
    }

    /// <summary>What may be typed in a row's box besides a number, said while it is being typed in.</summary>
    /// <param name="row">The row.</param>
    /// <returns>A phrase with an example of the model's own, or empty.</returns>
    public string Hint(ParameterRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.Tied ? "Type a number over the formula to set it by hand."
            : row is { Declared: true, Typed: true } && Parameters.FirstOrDefault(p => p.Declared && p.Editable && p.Unit == row.Unit && p.Name != row.Name) is { } other
                ? $"Or a formula: = {other.Name} * 2"
            : string.Empty;
    }

    /// <summary>The units a setting may be added in: the model's own first, then the common ones.</summary>
    public IReadOnlyList<string> Units =>
        [.. Parameters.Where(p => p.Declared && p.Unit.Length > 0).Select(p => p.Unit).Concat(["mm", "V", "us", "MHz", "eV", "K", "mbar", "deg", "1"]).Distinct(StringComparer.Ordinal)];

    /// <summary>Adds a setting to the model.</summary>
    /// <param name="words">What it is, in a word or a few.</param>
    /// <param name="typed">Its value, or an equals sign and a formula.</param>
    /// <param name="unit">Its unit.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Add(string? words, string? typed, string? unit)
    {
        var name = ParameterCommand.NameFrom(words ?? string.Empty);
        var (text, of) = (AsFormula(typed?.Trim() ?? string.Empty), unit ?? "1");

        if (name.Length == 0)
        {
            Status = "A setting needs a name, such as tube gap";
            return false;
        }

        if (text.StartsWith('='))
        {
            if (!Do(
                path => ParameterCommand.Add(path, name, of, value: null, formula: text),
                path => $"einzel parameter add {path} --name {name} --unit \"{of}\" --formula {Formula(text)}",
                $"Added. {Words.Of(name)} is worked out from the others."))
            {
                return false;
            }

            // Or the one just added would not be in the list.
            ShowCalculated = true;

            return true;
        }

        return Number(text, name, of) is { } value && Do(
            path => ParameterCommand.Add(path, name, of, value),
            path => string.Create(CultureInfo.InvariantCulture, $"einzel parameter add {path} --name {name} --unit \"{of}\" --value {value:R}"),
            $"Added. Nothing uses {name} until a formula does: type one in another setting's box, such as = {name} * 2");
    }

    /// <summary>The setting to change for one that is worked out from the model's own: the first its formula names.</summary>
    /// <param name="row">The setting worked out.</param>
    /// <returns>The one to change, itself worked out where it is a formula; null where the formula names none.</returns>
    public ParameterRow? WorkedOutFrom(ParameterRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Name().Matches(row.Shown).Select(m => Parameters.FirstOrDefault(p => p.Declared && p.Name == m.Value)).FirstOrDefault(p => p is not null);
    }

    /// <summary>The setting a piece of advice names, in this model.</summary>
    /// <param name="label">What the advice calls it, which is what the list does.</param>
    /// <returns>Its row; the first ion's where each kind of ion has its own; or null where this model has none.</returns>
    public ParameterRow? Called(string label)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);

        var given = Parameters.Where(p => !p.Declared).ToList();

        return given.Find(p => p.Label == label) ?? given.Find(p => p.Label.StartsWith(label + " of ", StringComparison.Ordinal));
    }

    [GeneratedRegex("[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Name();

    /// <summary>Takes out a setting nothing uses.</summary>
    /// <param name="row">The setting.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Remove(ParameterRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Do(
            path => ParameterCommand.Remove(path, row.Name),
            path => $"einzel parameter remove {path} --name {row.Name}",
            $"Removed {row.Label}.");
    }

    // A formula typed in a box, or a number typed over one.
    private bool Work(ParameterRow row, string typed)
    {
        if (typed.StartsWith('='))
        {
            if (!Do(
                path => ParameterCommand.Tie(path, row.Name, typed),
                path => $"einzel parameter tie {path} --name {row.Name} --formula {Formula(typed)}",
                $"{row.Label} is now worked out from the others. Type a number over its formula to set it by hand again."))
            {
                return false;
            }

            // Or the row just typed in would be gone from the list.
            ShowCalculated = true;

            return true;
        }

        return Number(typed, row.Name, row.Unit) is { } value && Do(
            path => ParameterCommand.Free(path, row.Name, value),
            path => string.Create(CultureInfo.InvariantCulture, $"einzel parameter free {path} --name {row.Name} --value {value:R}"),
            $"{row.Label} is set by hand, and no longer worked out.");
    }

    // What was typed, as a formula where it is one.
    private string AsFormula(string typed) => ParameterCommand.FormulaFrom(typed, [.. Parameters.Where(p => p.Declared).Select(p => p.Name)]) ?? typed;

    private static string Formula(string typed) => $"\"{typed.TrimStart('=').Trim()}\"";

    private double? Number(string typed, string name, string unit)
    {
        if (double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        Status = $"'{typed}' is not a number. {name} is in {(unit.Length > 0 && unit != "1" ? unit : "no unit")}, so write the magnitude alone, "
            + "with a point for the decimal, or start with = for a formula";

        return null;
    }

    private bool Do(Func<string, (string Text, NamedEditOutcome Outcome)> change, Func<string, string> command, string done)
    {
        try
        {
            var (text, outcome) = change(_session.Journal.ModelPath);

            if (!outcome.Applied)
            {
                Status = Because(outcome.Errors[0]);
                return false;
            }

            _session.Edit(outcome.Changed is [.., var last] ? last : $"{outcome.Action} {outcome.Name}", text, command(ShellSession.Quoted(_session.Journal.ModelPath)));
        }
        catch (Exception refusal) when (ElectrodeEditor.Unreadable(refusal))
        {
            Status = $"Not done: {Words.Refusal(refusal)}";
            return false;
        }

        Refresh();
        Status = Valid ? done : Status;

        return true;
    }

    private static string Because(EinzelError error) => $"Not done: {Words.Refusal(error)}";

    /// <summary>Commits a word chosen from a row's list.</summary>
    /// <param name="row">The row.</param>
    /// <param name="index">Which of its <see cref="ParameterRow.Choices"/>.</param>
    /// <returns>What became of it.</returns>
    /// <remarks>
    /// What the choice needs is set with it, as one edit that one undo takes back: a gas chosen with no pressure is a
    /// model that does not validate, and the window would answer a choice from its own list with an error.
    /// </remarks>
    public ParameterEdit Choose(ParameterRow row, int index)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (index < 0 || index >= row.Choices.Count || row.Choices[index] == row.Choice)
        {
            return ParameterEdit.Unchanged;
        }

        IReadOnlyList<(string Path, string Value)> with;

        try
        {
            with = ModelSettings.ToGoWith(File.ReadAllText(_session.Journal.ModelPath), row.Name, row.Choices[index]);
        }
        catch (Exception refusal) when (ElectrodeEditor.Unreadable(refusal))
        {
            Status = Words.Refusal(refusal);

            return ParameterEdit.Refused;
        }

        if (!Set($"set {row.Label} to {row.ChoicesShown[index]}", [(row.Name, row.Choices[index]), .. with]))
        {
            return ParameterEdit.Refused;
        }

        if (with.Count > 0 && Valid)
        {
            var also = with
                .Select(w => Parameters.FirstOrDefault(p => p.Name == w.Path))
                .OfType<ParameterRow>()
                .Select(p => $"{p.Label} {(p.Chosen && p.ChoiceIndex >= 0 ? p.ChoicesShown[p.ChoiceIndex] : p.Shown)} {p.UnitShown}".TrimEnd())
                .ToList();

            Status = also.Count == 0 ? Status : $"To go with it, this also set {string.Join(", ", also)}. Change them to suit.";
        }

        return ParameterEdit.Applied;
    }

    /// <summary>Sets one parameter and re-reads everything.</summary>
    /// <param name="name">Which parameter.</param>
    /// <param name="value">Its new magnitude, in its own declared unit.</param>
    /// <returns>Whether the edit was applied.</returns>
    /// <remarks>
    /// <para>
    /// A refused edit is reported and not applied, which is the journal's rule rather
    /// than the window's: in a shared session an invalid document is not one party's
    /// problem, because the other party's next action is against whatever is on disk.
    /// </para>
    /// <para>
    /// An edit that is merely <em>out of bounds</em> is a different thing and does apply
    /// - the model stays readable with the error against it. What is refused is a
    /// document that would not parse or that names a parameter the model does not have.
    /// </para>
    /// </remarks>
    public bool Set(string name, double value)
    {
        return Set(
            string.Create(CultureInfo.InvariantCulture, $"set {InTheList(name)} to {ParameterRow.Written(value)}"),
            [(name, value.ToString("R", CultureInfo.InvariantCulture))]);
    }

    // A setting is known by its label, and a parameter by the name a formula uses.
    private string InTheList(string name) => ModelSettings.Is(name) ? Parameters.FirstOrDefault(p => p.Name == name)?.Label ?? name : name;

    /// <summary>Puts the values a search found in the model, as one edit.</summary>
    /// <param name="best">The values.</param>
    /// <returns>Whether the edit was applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="best"/> is null.</exception>
    public bool Use(IReadOnlyList<FoundBest> best)
    {
        ArgumentNullException.ThrowIfNull(best);

        return best.Count > 0 && Set(
            "set " + string.Join(", ", best.Select(b => $"{InTheList(b.Parameter)} to {b.Text}")),
            [.. best.Select(b => (b.Parameter, b.Value.ToString("R", CultureInfo.InvariantCulture)))]);
    }

    private bool Set(string described, IReadOnlyList<(string Name, string Value)> values)
    {
        try
        {
            string? edited = null;

            foreach (var (name, value) in values)
            {
                edited = OutlineCommand.With(_session.Journal.ModelPath, name, value, edited);
            }

            _session.Edit(described, edited!);
        }
        catch (Exception refusal) when (ElectrodeEditor.Unreadable(refusal))
        {
            // AGT-3's error is already a recovery instruction, so the window shows it
            // rather than writing its own.
            Status = Words.Refusal(refusal);

            return false;
        }

        Refresh();

        return true;
    }

    /// <summary>Reverses the most recent edit that still stands.</summary>
    /// <returns>Whether there was one to reverse.</returns>
    public bool Undo() => Walked(_session.Undo);

    /// <summary>Puts back the edit undone last.</summary>
    /// <returns>Whether there was one to put back.</returns>
    public bool Redo() => Walked(_session.Redo);

    private bool Walked(Func<ShellAction> step)
    {
        var shown = _session.Journal.Content;

        try
        {
            step();
        }
        catch (Exception nothing) when (ElectrodeEditor.Unreadable(nothing))
        {
            // Looking for the step may have found the file changed by something else, and what is on show is not that.
            if (_session.Journal.Content != shown)
            {
                Refresh();
            }

            Status = ElectrodeEditor.Why(nothing);

            return false;
        }

        Refresh();

        return true;
    }

    // Whether the model has been read once, so that there is something to leave on show.
    private bool _read;

    /// <summary>Re-reads the model, the journal, and the commands.</summary>
    /// <remarks>
    /// Called after every action rather than incrementally patched. A tree is tens of
    /// rows and a person edits one at a time, so the cost is nothing and the alternative
    /// is two representations of one document that can disagree - which is the failure
    /// this whole design is arranged to avoid.
    /// </remarks>
    public void Refresh()
    {
        OutlineOutcome outline;

        try
        {
            outline = OutlineCommand.Execute(_session.Journal.ModelPath);
        }
        catch (Exception gone) when (_read && ElectrodeEditor.Unreadable(gone))
        {
            // Deleted, or held by another program, while it was open: said, and what was last read stays on show. One that never opened has nothing to stay.
            Status = $"The model can no longer be read: {Words.Refusal(gone)}";
            return;
        }

        _read = true;
        Parameters.Clear();

        foreach (var parameter in outline.Parameters)
        {
            Parameters.Add(new ParameterRow(parameter));
        }

        foreach (var setting in outline.Settings)
        {
            Parameters.Add(ParameterRow.For(setting, outline.Parameters.FirstOrDefault(p => p.Name == setting.SetBy)));
        }

        List();

        RefreshHistory();

        Valid = outline.Valid;

        Status = outline.Valid
            ? "Ready. Click a value to try others on the picture; Enter keeps one."
            : string.Join(
                " ", outline.Errors.Select(Words.Problem));
    }

    /// <summary>Re-reads the journal and the commands, and leaves the parameters alone.</summary>
    /// <remarks>
    /// For an action that records a command without changing the document - a redraw, a
    /// watch. Rebuilding the parameter rows then would take the keyboard out of whichever
    /// box a person is typing in, for no change to anything that box shows.
    /// </remarks>
    public void RefreshHistory()
    {
        Journal.Clear();

        foreach (var line in _session.Journal.Lines())
        {
            Journal.Add(line);
        }

        Commands.Clear();

        foreach (var action in _session.Actions)
        {
            Commands.Add(action.Command);
        }

        Changed(nameof(CanUndo));
        Changed(nameof(CanRedo));
    }

    private void List()
    {
        Listed.Clear();

        var searching = !string.IsNullOrWhiteSpace(_search);

        // By name first: a description says what a setting is measured against, so the word for
        // one setting is in the descriptions of others.
        foreach (var row in Parameters
            .Where(p => searching ? p.Matches(_search) : p.Group == _group && (p.Editable || _showCalculated || !p.Declared))
            .OrderBy(p => searching && !p.IsNamed(_search)))
        {
            Listed.Add(row);
        }

        Changed(nameof(ListedText));
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
