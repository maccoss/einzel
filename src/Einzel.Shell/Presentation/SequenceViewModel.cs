using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>Which thing about a phase a box holds.</summary>
public enum PhasePart
{
    /// <summary>Its name.</summary>
    Name,

    /// <summary>How long it lasts.</summary>
    Duration,

    /// <summary>What it sets a setting to.</summary>
    Holds,

    /// <summary>What it ramps a setting to.</summary>
    RampsTo,
}

/// <summary>One box of a phase.</summary>
/// <param name="Phase">Which phase, by its number from 1.</param>
/// <param name="Part">What of it.</param>
/// <param name="Setting">Which setting, for a part that is of one.</param>
/// <param name="Shown">What the model holds, as the box shows it.</param>
/// <param name="Blank">What an empty box means.</param>
/// <param name="Label">What it is called, for a screen reader.</param>
public sealed record PhaseBox(int Phase, PhasePart Part, string? Setting, string Shown, string Blank, string Label);

/// <summary>One setting a phase changes.</summary>
/// <param name="Phase">Which phase, by its number from 1.</param>
/// <param name="Name">The parameter.</param>
/// <param name="Label">The same in words.</param>
/// <param name="Unit">The unit of both boxes.</param>
/// <param name="Holds">What it is set to.</param>
/// <param name="RampsTo">What it is ramped to.</param>
/// <param name="Drops">What the button that takes it out of the phase does, for a screen reader.</param>
public sealed record PhaseSettingRow(int Phase, string Name, string Label, string Unit, PhaseBox Holds, PhaseBox RampsTo, string Drops);

/// <summary>One phase, as a row on the timeline.</summary>
public sealed class PhaseRow
{
    /// <summary>The ways of following ions, as they are offered, in the order of <see cref="PhaseCommand.Modes"/>.</summary>
    public static readonly IReadOnlyList<string> Follows = ["followed as the model does", "followed as single ions", "followed as a density"];

    /// <summary>Creates a row from a declared phase.</summary>
    /// <param name="phase">The phase.</param>
    /// <param name="totalUs">The whole sequence's length, for the bar.</param>
    /// <param name="declared">The same phase as the document gives it.</param>
    /// <param name="settable">What a phase of this model can change.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public PhaseRow(SequencePhase phase, double totalUs, DeclaredPhase declared, IReadOnlyList<PhaseSetting> settable)
    {
        ArgumentNullException.ThrowIfNull(phase);
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(settable);

        Place = declared.Place;
        Name = phase.Name;
        Which = phase.Name == $"phase {Place}" ? phase.Name : $"{phase.Name}, phase {Place}";
        NameBox = new PhaseBox(Place, PhasePart.Name, null, phase.Name, "name", $"name of phase {Place}");
        Duration = new PhaseBox(Place, PhasePart.Duration, null, Number(phase.DurationUs), "how long", $"how long {Which} lasts, in microseconds");
        ModeIndex = declared.Mode is { } own ? Math.Max(0, PhaseCommand.Modes.ToList().IndexOf(own)) : 0;
        Settings =
        [
            .. declared.Settings.Select(s =>
            {
                var label = Words.Of(s.Name);

                return new PhaseSettingRow(
                    Place, s.Name, label, s.Unit is "1" ? string.Empty : s.Unit,
                    new PhaseBox(Place, PhasePart.Holds, s.Name, s.Holds is { } holds ? Number(holds) : string.Empty, s.Starts is { } starts ? Number(starts) : string.Empty, $"{label} in {Which}"),
                    new PhaseBox(Place, PhasePart.RampsTo, s.Name, s.RampsTo is { } to ? Number(to) : string.Empty, "holds", $"{label} at the end of {Which}"),
                    $"leave {label} to the model in {Which}");
            }),
        ];
        Addable = [.. settable.Where(s => declared.Settings.All(d => d.Name != s.Name))];
        AddableShown = [.. Addable.Select(s => Words.Of(s.Name))];
        Mode = phase.Mode;
        ModeChanged = phase.ModeChanged;

        Span = string.Create(
            CultureInfo.InvariantCulture,
            $"{phase.StartsAtUs:G6} to {phase.EndsAtUs:G6} us ({phase.DurationUs:G4})");

        // What the phase moves, which is the information a timeline carries that a table of
        // settings does not - a sequenced instrument repeats most of its state from one
        // phase to the next, so the two rows that change are the ones worth reading.
        // Electrodes that come to hold the same are said together: a trap's rods are driven in pairs.
        var news = phase.Electrodes.Where(e => e.Changed)
            .GroupBy(e => e.News)
            .Select(g => $"{Few([.. g.Select(e => e.Name).Distinct()])} -> {g.Key}")
            .Concat(phase.Fields.Where(f => f.News.Length > 0).Select(f => $"the field of {f.Element} -> {f.News}"))
            .ToList();

        // A stack of rings each at a voltage of its own is not read ring by ring.
        Changes = news.Count > 0
            ? "as it starts: " + string.Join("; ", news.Take(Said)) + (news.Count > Said ? $"; and {news.Count - Said} more" : string.Empty)
            : declared.Settings.Any(s => s.RampsTo is not null) ? string.Empty

            // Nothing comes before the first, and what it sets is listed above.
            : declared.Place == 1 && declared.Settings.Count > 0 ? string.Empty
            : "nothing changes as it starts";

        // Proportional to duration, so the eye reads the schedule rather than the row
        // count. A hold of a microsecond beside a flight of a hundred is the shape of a
        // pulsed extraction and a table of equal rows hides it.
        Width = totalUs > 0.0 ? Math.Max(2.0, 320.0 * phase.DurationUs / totalUs) : 2.0;
    }

    /// <summary>How many changes are said before the rest are counted.</summary>
    private const int Said = 6;

    private static string Few(IReadOnlyList<string> names) =>
        names.Count <= Said ? string.Join(", ", names) : $"{names[0]} to {names[^1]} ({names.Count} electrodes)";

    // As short as it can be written and still be the same number.
    private static string Number(double value) => value.ToString("G15", CultureInfo.InvariantCulture);

    /// <summary>Which phase it is, from 1.</summary>
    public int Place { get; }

    /// <summary>What the phase is for.</summary>
    public string Name { get; }

    /// <summary>What tells it from every other phase, since two may have one name.</summary>
    private string Which { get; }

    /// <summary>What its list of settings is called, for a screen reader, which hears one of these for every phase.</summary>
    public string Takes => $"change a setting in {Which}";

    /// <summary>What its list of ways to follow the ions is called.</summary>
    public string Followed => $"how the ions are followed in {Which}";

    /// <summary>What its button for another phase does.</summary>
    public string AddsAfter => $"add a phase after {Which}";

    /// <summary>What its button to remove it does.</summary>
    public string Removes => $"remove {Which}";

    /// <summary>The box for its name.</summary>
    public PhaseBox NameBox { get; }

    /// <summary>The box for how long it lasts.</summary>
    public PhaseBox Duration { get; }

    /// <summary>What it changes.</summary>
    public IReadOnlyList<PhaseSettingRow> Settings { get; }

    /// <summary>What it could change and does not.</summary>
    public IReadOnlyList<PhaseSetting> Addable { get; }

    /// <summary>The same in words.</summary>
    public IReadOnlyList<string> AddableShown { get; }

    /// <summary>Whether there is anything more it could change.</summary>
    public bool CanAdd => Addable.Count > 0;

    /// <summary>How its ions are followed, as a place in <see cref="Follows"/>.</summary>
    public int ModeIndex { get; }

    /// <summary>When it runs.</summary>
    public string Span { get; }

    /// <summary>The transport mode it is described in.</summary>
    public string Mode { get; }

    /// <summary>Whether that differs from the phase before (SEQ-1's boundary).</summary>
    public bool ModeChanged { get; }

    /// <summary>What it moves, or that it holds.</summary>
    public string Changes { get; }

    /// <summary>How wide to draw its bar, in device units.</summary>
    public double Width { get; }
}

/// <summary>
/// The instrument as a timed state machine (§16's sequence editor).
/// </summary>
/// <remarks>
/// <para>
/// Every change is <see cref="PhaseCommand"/>'s, journaled as the <c>einzel phase</c> line that makes it, so it is undone
/// as any other edit is.
/// </para>
/// <para>
/// The timeline is <see cref="SequenceCommand"/>'s, because which phases exist and what
/// each holds is compiled from the document and UI-1 puts that outside the shell.
/// </para>
/// </remarks>
public sealed class SequenceViewModel : INotifyPropertyChanged
{
    private readonly ShellSession _session;
    private string _status = "not yet read";

    /// <summary>Opens the editor over a session.</summary>
    /// <param name="session">The session, which owns the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public SequenceViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The phases, in order.</summary>
    public ObservableCollection<PhaseRow> Phases { get; } = [];

    /// <summary>What the reader needs alongside the timeline (GRD-2).</summary>
    public ObservableCollection<WarningNote> Warnings { get; } = [];

    /// <summary>What the editor is showing.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            Changed(nameof(Status));
        }
    }

    /// <summary>Why the last change was not made; empty where it was.</summary>
    public string Refused { get; private set; } = string.Empty;

    /// <summary>Takes what was typed in a box.</summary>
    /// <param name="box">The box.</param>
    /// <param name="typed">What is in it.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Commit(PhaseBox box, string? typed)
    {
        ArgumentNullException.ThrowIfNull(box);

        // As it was shown, spaces and all.
        if ((typed ?? string.Empty) == box.Shown)
        {
            return false;
        }

        typed = typed?.Trim() ?? string.Empty;

        // A box of a row since replaced, leaving with what has been applied already.
        if (typed == box.Shown || !Stands(box))
        {
            return false;
        }

        if (box.Part == PhasePart.Name)
        {
            return Set(box.Phase, new PhaseChange { Name = typed }, (path, phase) => $"einzel phase set {path} --phase {phase} --rename {ShellSession.Quoted(typed)}");
        }

        double? value = null;

        if (typed.Length > 0 || box.Part == PhasePart.Duration)
        {
            if (!double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
            {
                Refused = $"'{typed}' is not a number.";
                return false;
            }

            value = number;
        }

        return box.Part switch
        {
            PhasePart.Duration => Set(box.Phase, new PhaseChange { DurationUs = value }, (path, phase) => $"einzel phase set {path} --phase {phase} --duration-us {Written(value)}"),
            PhasePart.Holds => Set(box.Phase, new PhaseChange { Holds = [(box.Setting!, value)] }, (path, phase) => $"einzel phase set {path} --phase {phase} --hold {box.Setting}={Written(value)}"),
            _ => Set(box.Phase, new PhaseChange { Ramps = [(box.Setting!, value)] }, (path, phase) => $"einzel phase set {path} --phase {phase} --ramp {box.Setting}={Written(value)}"),
        };
    }

    /// <summary>Has a phase change one more setting, starting from what the model gives it.</summary>
    /// <param name="row">The phase.</param>
    /// <param name="which">Which of <see cref="PhaseRow.Addable"/>.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Take(PhaseRow row, int which)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Phases.Contains(row) && which >= 0 && which < row.Addable.Count && row.Addable[which] is { Starts: { } starts, Name: var name }
            && Set(row.Place, new PhaseChange { Holds = [(name, starts)] }, (path, phase) => $"einzel phase set {path} --phase {phase} --hold {name}={Written(starts)}");
    }

    /// <summary>Leaves a setting to the model again.</summary>
    /// <param name="setting">The setting.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Drop(PhaseSettingRow setting)
    {
        ArgumentNullException.ThrowIfNull(setting);

        var holds = setting.Holds.Shown.Length > 0;
        var ramps = setting.RampsTo.Shown.Length > 0;

        return Set(
            setting.Phase,
            new PhaseChange { Holds = holds ? [(setting.Name, null)] : [], Ramps = ramps ? [(setting.Name, null)] : [] },
            (path, phase) => holds
                ? $"einzel phase set {path} --phase {phase} --hold {setting.Name}=none" + (ramps ? $" --ramp {setting.Name}=none" : string.Empty)
                : $"einzel phase set {path} --phase {phase} --ramp {setting.Name}=none");
    }

    /// <summary>Chooses how a phase's ions are followed.</summary>
    /// <param name="row">The phase.</param>
    /// <param name="which">Which of <see cref="PhaseRow.Follows"/>.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Follow(PhaseRow row, int which)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Phases.Contains(row) && which >= 0 && which < PhaseCommand.Modes.Count && which != row.ModeIndex
            && Set(row.Place, new PhaseChange { Mode = PhaseCommand.Modes[which] }, (path, phase) => $"einzel phase set {path} --phase {phase} --mode {PhaseCommand.Modes[which]}");
    }

    /// <summary>Adds a phase, as long as the one before it and starting as that one ends.</summary>
    /// <param name="after">The phase it follows, or null for the last there is.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Add(PhaseRow? after = null)
    {
        after ??= Phases.LastOrDefault();

        // Long enough to see beside most flights, and typed over at once.
        var us = after is null ? 10.0 : double.Parse(after.Duration.Shown, CultureInfo.InvariantCulture);

        return Do(
            path => PhaseCommand.Add(path, new PhaseChange { DurationUs = us }, after is null ? null : Which(after.Place)),
            path => $"einzel phase add {path} --duration-us {Written(us)}" + (after is null ? string.Empty : $" --after {ShellSession.Quoted(Which(after.Place))}"));
    }

    /// <summary>Removes a phase.</summary>
    /// <param name="row">The phase.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Remove(PhaseRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Phases.Contains(row) && Do(
            path => PhaseCommand.Remove(path, Which(row.Place)),
            path => $"einzel phase remove {path} --phase {ShellSession.Quoted(Which(row.Place))}");
    }

    /// <summary>The phase a row was of, as it is now that an edit has made the rows again.</summary>
    /// <param name="row">The row as it was.</param>
    /// <returns>The row there is, or null where there is none.</returns>
    public PhaseRow? Now(PhaseRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return Phases.Contains(row) ? row : Phases.FirstOrDefault(p => p.Place == row.Place);
    }

    /// <summary>The setting of a phase a row was of, likewise.</summary>
    /// <param name="setting">The row as it was.</param>
    /// <returns>The row there is, or null where the phase no longer changes it.</returns>
    public PhaseSettingRow? Now(PhaseSettingRow setting)
    {
        ArgumentNullException.ThrowIfNull(setting);

        return Phases.FirstOrDefault(p => p.Place == setting.Phase)?.Settings.FirstOrDefault(s => s.Name == setting.Name);
    }

    // By its name, which is what the journal is read by, or by its number where the name would not do.
    private string Which(int place)
    {
        var name = Phases[place - 1].Name;

        return Phases.Count(p => p.Name == name) == 1 && !name.Contains('"', StringComparison.Ordinal) && !name.StartsWith('#')
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"#{place}");
    }

    private bool Stands(PhaseBox box) => Phases.Any(p =>
        ReferenceEquals(p.NameBox, box) || ReferenceEquals(p.Duration, box) || p.Settings.Any(s => ReferenceEquals(s.Holds, box) || ReferenceEquals(s.RampsTo, box)));

    private static string Written(double? value) => value is { } v ? v.ToString("R", CultureInfo.InvariantCulture) : ModelSettings.None;

    private bool Set(int phase, PhaseChange change, Func<string, string, string> command) => Do(
        path => PhaseCommand.Set(path, Which(phase), change),
        path => command(path, ShellSession.Quoted(Which(phase))));

    private bool Do(Func<string, (string Text, PhaseEditOutcome Outcome)> change, Func<string, string> command)
    {
        var name = string.Empty;

        Refused = CommandEdit.Make(
            _session,
            path =>
            {
                var (text, outcome) = change(path);
                name = outcome.Name;

                return new(text, outcome.Applied ? outcome.Changed[0] : string.Empty, outcome.Applied, outcome.Errors);
            },
            path => name.Contains('"', StringComparison.Ordinal) ? null : command(path));

        return Refused.Length == 0;
    }

    /// <summary>Re-reads the declared timeline.</summary>
    /// <returns>Whether the model declares a sequence.</returns>
    public bool Refresh()
    {
        SequenceOutcome outcome;
        PhaseListOutcome declared;

        try
        {
            outcome = _session.Sequence();
            declared = PhaseCommand.List(_session.Journal.ModelPath);
        }
        catch (EinzelException refusal)
        {
            Phases.Clear();
            Warnings.Clear();

            Status = Words.Refusal(refusal);

            return false;
        }

        Phases.Clear();

        foreach (var phase in outcome.Phases)
        {
            Phases.Add(new PhaseRow(phase, outcome.TotalUs, declared.Phases[Phases.Count], declared.Settable));
        }

        Warnings.Clear();

        foreach (var note in WarningNote.Of(outcome.Warnings))
        {
            Warnings.Add(note);
        }

        Status = outcome.Sequenced
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{(outcome.Phases.Count == 1 ? "1 phase" : $"{outcome.Phases.Count} phases")} over {outcome.TotalUs:G6} us")
            : "This instrument holds one state for the whole run. Add a phase to operate it in steps, each with its own voltages.";

        return outcome.Sequenced;
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
