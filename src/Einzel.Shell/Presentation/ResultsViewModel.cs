using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;

namespace Einzel.Shell.Presentation;

/// <summary>One figure, as a row under its class.</summary>
/// <remarks>
/// <b>Every part of the envelope is a column, not a tooltip.</b> §16 says results carry
/// uncertainty and warnings alongside the value and <em>never behind a disclosure
/// control</em>, which is the one requirement in that section most easily violated by
/// somebody who has not read §4 — a value is small and an envelope is bulky, and putting
/// the bulk behind a chevron is the natural thing to do and the wrong one.
/// </remarks>
public sealed class FigureRow : INotifyPropertyChanged
{
    private readonly double _measured;
    private readonly string _unit;
    private ExpectationDocument? _expected;
    private bool _expecting;

    /// <summary>Creates a row from what the command reported.</summary>
    /// <param name="figure">The figure, which has a value.</param>
    /// <param name="above">What is said once above the list, of this figure among others, and is pointed at here and not said again.</param>
    /// <exception cref="ArgumentNullException"><paramref name="figure"/> is null.</exception>
    /// <exception cref="ArgumentException">There is no value for it; see <see cref="AbsentFigures"/>.</exception>
    public FigureRow(ReportedFigure figure, IReadOnlyCollection<string>? above = null)
    {
        ArgumentNullException.ThrowIfNull(figure);

        Name = figure.Name;
        Description = figure.Description;

        var measured = figure.Measured
            ?? throw new ArgumentException("a row is of a figure that was measured; the others share a line a reason", nameof(figure));

        (_measured, _unit) = (measured.Value, measured.Unit);
        Value = Words.WithUnit(Number(measured.Value), measured.Unit);
        ExpectedValue = Number(measured.Value);
        ExpectedWithin = Usual;

        // From a value to itself is no range, whether nothing was compared or there is nothing to be unsure of: the basis says which.
        Uncertainty = IntervalWords.Of(measured.Value, measured.Lower, measured.Upper, Number) is { } interval
            ? string.Create(CultureInfo.InvariantCulture, $"{interval}, at {measured.ConfidenceLevel:P0}")
            : string.Empty;

        Evidence = measured.Basis;

        // What qualifies the number, beside it; what is only for the record is in the tip and in the list.
        Said = Qualified(figure);
        Warnings = Beside(Said, above ?? []);
        WarnedInFull = WarningNote.InFull(measured.Warnings);
    }

    /// <summary>What is said beside a figure's number: what qualifies it and has not been said above it, and that there is more where there is.</summary>
    /// <param name="said">All that qualifies it, in words.</param>
    /// <param name="above">What has been said once of most of the figures.</param>
    /// <returns>The words; empty where nothing qualifies it.</returns>
    public static string Beside(IReadOnlyList<string> said, IReadOnlyCollection<string> above)
    {
        ArgumentNullException.ThrowIfNull(said);

        var own = said.Except(above, StringComparer.Ordinal).ToList();

        return own.Count == said.Count ? string.Join(" ", own)
            : own.Count == 0 ? "As said above."
            : string.Join(" ", own) + " And as said above.";
    }

    /// <summary>What qualifies a figure's number, in words: all but what is only for the record.</summary>
    /// <param name="figure">The figure.</param>
    /// <returns>A sentence each, or none.</returns>
    public static IReadOnlyList<string> Qualified(ReportedFigure figure) =>
        [.. WarningNote.Of(figure?.Measured?.Warnings ?? []).Where(n => !n.ForTheRecord).Select(n => n.Says).Distinct(StringComparer.Ordinal)];

    /// <summary>The kind of ion it is of, where the model flies several, or null.</summary>
    public string? OfIon { get; init; }

    /// <summary>Whether the project can have a test of it: a test names a figure and a model, which is not enough where each kind of ion has its own.</summary>
    public bool CanBeTested => OfIon is null;

    /// <summary>Its name in the figure-of-merit registry.</summary>
    public string Name { get; }

    /// <summary>The name in words.</summary>
    public string Label => Words.Of(Name);

    /// <summary>The name as a study writes it, and what the figure is.</summary>
    public string About => Name + (Description.Length > 0 ? " - " + Description : string.Empty);

    /// <summary>Its magnitude with its unit.</summary>
    public string Value { get; }

    /// <summary>The interval, or nothing where it goes from the value to itself.</summary>
    public string Uncertainty { get; }

    /// <summary>What stands behind the value.</summary>
    public string Evidence { get; }

    /// <summary>What qualifies it, in words, or nothing.</summary>
    public string Warnings { get; }

    /// <summary>Each thing that qualifies it, whether it is written out here or above.</summary>
    internal IReadOnlyList<string> Said { get; }

    /// <summary>What it is at half the cell size, or nothing where that has not been worked out.</summary>
    public string FinerMesh { get; private set; } = string.Empty;

    /// <summary>Whether that is further off than the interval beside the value.</summary>
    public bool MovesBeyond { get; private set; }

    /// <summary>Whether it was worked out and stays within the interval.</summary>
    public bool StaysWithin => FinerMesh.Length > 0 && !MovesBeyond && !MovesForEither;

    /// <summary>Whether it is of one ion in a gas and moved, which its interval does not judge.</summary>
    public bool MovesForEither { get; private set; }

    /// <summary>Takes in what it is on a finer mesh.</summary>
    /// <param name="checkedOn">The figure on both.</param>
    public void Take(MeshFigure checkedOn)
    {
        ArgumentNullException.ThrowIfNull(checkedOn);

        MovesBeyond = checkedOn.Beyond;
        MovesForEither = checkedOn.OneHistory && !checkedOn.Stays;
        FinerMesh = checkedOn.Finer is { } now && checkedOn.Moved is not null && !checkedOn.Stays
            ? $"{Words.WithUnit(Number(now.Value), now.Unit)} at half the cell size: {MeshCommand.Move(checkedOn)}"
            : $"At half the cell size: {MeshCommand.Move(checkedOn)}";

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    /// <summary>Every warning on it in the engine's own words, or null.</summary>
    public string? WarnedInFull { get; }

    /// <summary>What it measures.</summary>
    public string Description { get; }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Whether what it should be is being asked for.</summary>
    public bool Expecting
    {
        get => _expecting;
        set
        {
            _expecting = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Expecting)));
        }
    }

    /// <summary>What it should be, as typed: the value measured, until somebody types another.</summary>
    public string ExpectedValue
    {
        get => _expectedValue;
        set
        {
            var usual = Usual;
            _expectedValue = value;

            // One percent of a value and one of its unit are not the same offer, and only what was typed is anybody's choice.
            if (ExpectedWithin == usual)
            {
                ExpectedWithin = Usual;
            }

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpectedWithin)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WithinShown)));
        }
    }

    private string _expectedValue = string.Empty;

    /// <summary>The figure as it was measured, in the unit it is shown in.</summary>
    public double Measured => _measured;

    private bool OfNothing => double.TryParse(ExpectedValue.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var typed) && typed == 0.0;

    // How far off a test allows unless somebody says: a hundredth of the value, or of a value of zero a hundredth of its unit.
    private string Usual => ((OfNothing ? 1.0 : 100.0) * ExpectCommand.DefaultTolerance).ToString("G6", CultureInfo.InvariantCulture);

    /// <summary>What the amount it may be off by is in: percent, or of a value of zero the unit, as there is no part of nothing.</summary>
    public string WithinShown => OfNothing ? UnitShown : "%";

    // What the box was filled in with from the project's test.
    private string? _held;

    /// <summary>How far off it may be, as typed: a percentage, or of a value of zero the difference itself.</summary>
    public string ExpectedWithin { get; set; } = string.Empty;

    /// <summary>The unit, or nothing for a plain number.</summary>
    public string UnitShown => _unit == "1" ? string.Empty : _unit;

    /// <summary>What the project's test of it expects, and whether what is shown is that, or nothing where there is none.</summary>
    public string Tested => _expected is not { } expected ? string.Empty
        : $"{(Holds ? "as tested" : "not as tested")}: should be {ExpectCommand.Within(expected.Value, expected.Unit ?? _unit, expected.Tolerance)}";

    /// <summary>Whether what is shown is what the test expects.</summary>
    public bool Holds => _expected is { } expected && ExpectCommand.Holds(expected, _measured, _unit);

    /// <summary>Whether there is a test and what is shown is not what it expects.</summary>
    public bool Misses => HasTest && !Holds;

    /// <summary>Whether the project has a test of it.</summary>
    public bool HasTest => _expected is not null;

    /// <summary>What the button that asks says.</summary>
    public string Asks => HasTest ? "Change the test" : "Make it a test";

    /// <summary>The same for a reader that cannot see which figure it is beside.</summary>
    public string AsksOf => $"{Asks}: {Label}";

    /// <summary>Takes in what the project's test of it expects.</summary>
    /// <param name="expected">The expectation, or null where there is no test.</param>
    public void Take(ExpectationDocument? expected)
    {
        // Keeping another figure's test says nothing of this one, whose boxes may have been typed in.
        if (expected == _expected)
        {
            return;
        }

        _expected = expected;

        if (expected is null)
        {
            _held = null;
            ExpectedValue = Number(_measured);
            ExpectedWithin = Usual;
        }
        else
        {
            ExpectedValue = _held = Number(ExpectCommand.In(expected, _unit));
            ExpectedWithin = (expected.Value == 0.0 ? expected.Tolerance : 100.0 * expected.Tolerance).ToString("G6", CultureInfo.InvariantCulture);
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    /// <summary>Reads what was typed into what is asked for.</summary>
    /// <param name="value">What it should be, or null for what the model gives.</param>
    /// <param name="tolerance">How far off, as a test holds it.</param>
    /// <returns>What is wrong with it, or null.</returns>
    public string? Reads(out double? value, out double tolerance)
    {
        (value, tolerance) = (null, 0.0);

        if (!double.TryParse(ExpectedValue.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var typed) || !double.IsFinite(typed))
        {
            return $"'{ExpectedValue}' is not a number: say what {Label} should be{(UnitShown.Length > 0 ? " in " + UnitShown : string.Empty)}";
        }

        if (!double.TryParse(ExpectedWithin.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var within) || !(within > 0.0 && double.IsFinite(within)))
        {
            return typed == 0.0
                ? $"'{ExpectedWithin}' is not how far from zero it may be: a number above zero{(UnitShown.Length > 0 ? " in " + UnitShown : string.Empty)}, such as {Usual}"
                : $"'{ExpectedWithin}' is not how far off it may be: a percentage above zero, such as 1";
        }

        // Left as it was filled in, it is the test's own number, which has more digits than were shown; and as the measured
        // one is shown, it is the one measured. The test's comes first: where the two look the same they are still not the same.
        value = _expected is { } expected && ExpectedValue.Trim() == _held ? ExpectCommand.In(expected, _unit)
            : ExpectedValue.Trim() == Number(_measured) ? null
            : typed;
        tolerance = typed == 0.0 ? within : within / 100.0;

        return null;
    }

    /// <summary>A magnitude in as few characters as carry it.</summary>
    private static string Number(double value) =>
        value.ToString(
            Math.Abs(value) is > 1e-3 and < 1e6 ? "G6" : "G3", CultureInfo.InvariantCulture);
}

/// <summary>
/// Results by accuracy class, with the envelope alongside the value (§16).
/// </summary>
/// <remarks>
/// <para>
/// The grouping is <see cref="ResultsCommand"/>'s, because which class a figure is in is
/// §12's taxonomy and UI-1 puts that outside the shell. What is here is layout — and the
/// layout is the requirement: uncertainty and warnings beside the value, never behind a
/// disclosure control.
/// </para>
/// <para>
/// <b>A preview is marked as one.</b> GRD-5 taints the preview tier permanently, and a
/// preview number that looks like a run number is the failure the tier exists to prevent.
/// </para>
/// </remarks>
public sealed class ResultsViewModel : INotifyPropertyChanged
{
    private readonly ShellSession _session;
    private string _status = "no figures yet - Run computes them and stores the run, Preview is quicker and stores nothing";
    private bool _tainted;
    private bool _stopped;
    private bool _runStored;

    // What the rows on show are, in the words used when they were filled in, or null while
    // there are none. Kept apart from the status so a stopped refresh can say what is still
    // being shown after the status line has moved on to saying it was stopped.
    private string? _shown;

    // The model they are of, as it was written.
    private string? _of;

    /// <summary>Opens the results view over a session.</summary>
    /// <param name="session">The session, which owns the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public ResultsViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The figures, flattened with a header row per class.</summary>
    public ObservableCollection<object> Rows { get; } = [];

    /// <summary>What applies to the results as a whole (GRD-2).</summary>
    public ObservableCollection<WarningNote> Warnings { get; } = [];

    /// <summary>Whether these numbers are from the preview tier, and so tainted.</summary>
    public bool Tainted
    {
        get => _tainted;
        private set
        {
            _tainted = value;
            Changed(nameof(Tainted));
        }
    }

    /// <summary>
    /// Whether the last refresh was stopped before it had anything new to show, so the rows
    /// are whatever they were before it.
    /// </summary>
    public bool Stopped
    {
        get => _stopped;
        private set
        {
            _stopped = value;
            Changed(nameof(Stopped));
        }
    }

    /// <summary>
    /// Whether the last refresh, though stopped, had already finished its run and stored the
    /// manifest and result - so the project holds a result this view is not showing.
    /// </summary>
    public bool RunStoredBeforeStop => _stopped && _runStored;

    /// <summary>What the view is showing.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            Changed(nameof(Status));
        }
    }

    /// <summary>Writes a project test of a figure, as was typed beside it.</summary>
    /// <param name="row">The figure.</param>
    /// <returns>Whether there is now a test; <see cref="Status"/> says what of, or why not.</returns>
    public async Task<bool> ExpectAsync(FigureRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (row.Reads(out var value, out var tolerance) is { } wrong)
        {
            Status = wrong;
            return false;
        }

        return await TestedAsync(() =>
        {
            _session.Journal.Reconcile();

            // Left as shown, it is what is on show that is to be held to, and the model gives something else by now.
            return _session.ExpectAsync(row.Name, value ?? (_session.Journal.Content == _of ? null : row.Measured), tolerance);
        }).ConfigureAwait(true);
    }

    /// <summary>Takes away the project's test of a figure.</summary>
    /// <param name="row">The figure.</param>
    /// <returns>Whether it went.</returns>
    public Task<bool> ForgetAsync(FigureRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return TestedAsync(() => _session.ForgetExpectedAsync(row.Name));
    }

    private async Task<bool> TestedAsync(Func<Task<ExpectOutcome>> change)
    {
        try
        {
            var outcome = await change().ConfigureAwait(true);

            Status = $"{Words.Of(outcome.FigureOfMerit)}{ExpectCommand.Says(outcome)[outcome.FigureOfMerit.Length..]}."
                + (outcome.Found is null ? string.Empty : " Run tests, on the Project tab, asks again.")
                + (WarningNote.Worst(outcome.Found?.Warnings ?? []) is { Length: > 0 } warned ? " " + warned : string.Empty);
            Expect();

            return true;
        }
        catch (EinzelException refusal)
        {
            Status = Words.Refusal(refusal);
            return false;
        }
    }

    /// <summary>Says beside each figure what the project's test of it expects.</summary>
    private void Expect()
    {
        var held = _session.Expected();

        foreach (var row in Rows.OfType<FigureRow>().Where(row => row.CanBeTested))
        {
            row.Take(held.GetValueOrDefault(row.Name));
        }
    }

    /// <summary>Whether the last check of the mesh was stopped.</summary>
    public bool MeshCheckStopped { get; private set; }

    /// <summary>Works every figure out again at half the cell size, and says beside each one shown how far it moves.</summary>
    /// <param name="doing">Told what is being done as it is done, on a background thread, or null.</param>
    /// <param name="stopping">Canceled to stop it.</param>
    /// <returns>What came of it in a sentence or two, with what qualifies it.</returns>
    /// <remarks>
    /// The rows are written on only where they are a run's and of the model as it was checked: beside a preview's flight time, or a figure of
    /// the model before an edit, it would be a comparison with something else.
    /// </remarks>
    public async Task<string> CheckMeshAsync(Action<string>? doing = null, CancellationToken stopping = default)
    {
        try
        {
            MeshCheckStopped = false;

            var checking = _session.CheckMeshAsync(doing, stopping);
            var of = _session.Journal.Content;
            var outcome = await checking.ConfigureAwait(true);

            if (!Tainted && of == _of)
            {
                foreach (var row in Rows.OfType<FigureRow>())
                {
                    if (outcome.Figures.FirstOrDefault(f => f.Name == row.Name && f.Ion == row.OfIon) is { } found)
                    {
                        row.Take(found);
                    }
                }
            }

            // What the run of it said already is in the list below, or beside the figure it is of.
            var onShow = Warnings.Select(n => n.Says).Concat(Rows.OfType<FigureRow>().SelectMany(row => row.Said)).ToHashSet(StringComparer.Ordinal);
            var own = New(outcome.Warnings);
            var finer = New(outcome.FinerWarnings);

            return MeshCommand.Say(outcome) + own + (finer.Length > 0 ? " On the finer mesh:" + finer : string.Empty);

            string New(IEnumerable<ValidityWarning> warnings) => string.Concat(
                WarningNote.Of(warnings).Where(n => !n.ForTheRecord).Select(n => n.Says).Where(onShow.Add).Select(says => " " + says));
        }
        catch (EinzelException refusal)
        {
            return Words.Refusal(refusal);
        }
        catch (OperationCanceledException)
        {
            MeshCheckStopped = true;

            return "Stopped before both meshes were done.";
        }
    }

    /// <summary>Runs the model in the background and reads its figures when it is done.</summary>
    /// <param name="preview">Whether to use the cheap, permanently marked tier.</param>
    /// <param name="doing">
    /// Told what the run is doing as it does it, or null. Called on a background thread, so a
    /// window showing it marshals.
    /// </param>
    /// <param name="stopping">
    /// Canceled to stop the run - by the window's Stop, through the gate that admitted it.
    /// </param>
    /// <returns>Whether anything new was reported.</returns>
    /// <remarks>
    /// <para>
    /// The lists are filled on the caller's thread once the run returns, so a window awaiting
    /// this on its UI thread never has a collection changed under it from another.
    /// </para>
    /// <para>
    /// <b>A stopped run changes nothing that is shown.</b> The figures a stop interrupted are
    /// some of the figures, and some of the figures under a heading that says results would
    /// be a table nobody could tell from a whole one - so none of them is shown, the rows
    /// stay what they were, and <see cref="Status"/> says the run was stopped and what the
    /// rows still are. <see cref="RunStoredBeforeStop"/> says whether the run itself got as far as
    /// storing its result.
    /// </para>
    /// </remarks>
    public async Task<bool> RefreshAsync(
        bool preview, Action<string>? doing = null, CancellationToken stopping = default)
    {
        // Of this refresh, from the moment it starts, and nowhere else: a refresh that shows
        // figures, one that is refused and one that fails in a way nothing here catches have
        // all, equally, not been stopped - and the last of those passes through no other code
        // of this class, so resetting it where figures are shown would leave that refresh
        // wearing the previous one's stop.
        Stopped = false;

        try
        {
            return Show(await _session.ResultsAsync(preview, doing, stopping).ConfigureAwait(true));
        }
        catch (EinzelException refusal)
        {
            return Refused(refusal);
        }
        catch (OperationCanceledException stopped)
        {
            return WasStopped(preview, stopped is ResultsStoppedException { RunStored: true });
        }
    }

    /// <summary>Says the refresh was stopped, and leaves what is shown as it was.</summary>
    private bool WasStopped(bool preview, bool runStored)
    {
        _runStored = runStored;
        Stopped = true;

        var what = (preview, runStored) switch
        {
            (true, _) => "the preview was not made",
            (false, true) => "the run itself had finished and its result is stored, but the "
                + "figures measured after it were not all made",
            (false, false) => "the run did not finish, and stored no result",
        };

        Status = "stopped - " + what + (_shown is { } before
            ? "; still showing the earlier figures (" + before + ")"
            : "; no figures are shown");

        return false;
    }

    private bool Refused(EinzelException refusal)
    {
        Rows.Clear();
        Warnings.Clear();
        Tainted = false;
        _shown = null;

        Status = Words.Refusal(refusal);

        return false;
    }

    private bool Show(ResultsOutcome outcome)
    {
        _of = _session.Journal.Content;
        Rows.Clear();

        foreach (var ion in outcome.Ions)
        {
            Rows.Add(new IonHeader(ion.Name, "m/z " + ion.MassToChargeDa.ToString("0.####", CultureInfo.InvariantCulture)));
            List(ion.Classes, ion.Name, outcome.Preview);
            Record(ion.Recorded);
        }

        List(outcome.Classes, ofIon: null, outcome.Preview);
        Record(outcome.Recorded);

        Warnings.Clear();

        foreach (var note in WarningNote.Of(outcome.Warnings))
        {
            Warnings.Add(note);
        }

        Tainted = outcome.Preview;

        // What is listed, of one ion or of each.
        var figures = outcome.Classes.Concat(outcome.Ions.SelectMany(ion => ion.Classes)).SelectMany(c => c.Figures).ToList();
        var reported = figures.Count(f => f.Measured is not null);
        var tier = outcome.Preview ? " - a quick look, not a run" : string.Empty;
        var each = outcome.Ions.Count > 0
            ? string.Create(CultureInfo.InvariantCulture, $" for {outcome.Ions.Count} kinds of ion")
            : string.Empty;

        Status = string.Create(
            CultureInfo.InvariantCulture, $"{reported} of {figures.Count} figures reported{each}{tier}");

        _shown = Status;
        Expect();

        return reported > 0;
    }

    /// <summary>Lists what was recorded at each plane, a row for each way through it.</summary>
    private void Record(IReadOnlyList<PlaneRecordJson> planes)
    {
        if (planes.Count == 0)
        {
            return;
        }

        Rows.Add(new FigureClassHeader("At the planes ions were recorded at", "the mean, and how widely they are spread"));

        foreach (var plane in planes)
        {
            if (plane.AlongNormal is null && plane.AgainstNormal is null)
            {
                Rows.Add(new CrossingRow(plane.Name, "No ion crossed it", string.Empty));
            }

            foreach (var (way, said) in new[] { (plane.AlongNormal, "through it"), (plane.AgainstNormal, "coming back") })
            {
                if (way is not null)
                {
                    Rows.Add(CrossingRow.Of(plane.Name, said, way));
                }
            }
        }

        if (CrossingRow.Cut(planes[0].TruncatedIons) is { } cut)
        {
            Rows.Add(cut);
        }
    }

    /// <summary>Lists one ion's figures: those with a number, by class, and then those without.</summary>
    private void List(IReadOnlyList<FigureClass> classes, string? ofIon, bool preview)
    {
        // Said of most of the figures it is said once, where it is read before any of them. A sentence repeated in red
        // under each buried the numbers, and stopped being read.
        var all = classes.SelectMany(c => c.Figures).Where(f => f.Measured is not null)
            .Select(f => (f.Name, Says: FigureRow.Qualified(f))).ToList();
        var shared = OfMostFigures.Among([.. all.Select(f => (Words.Of(f.Name), f.Says))], ofIon);
        var above = shared.Select(s => s.Says).ToList();

        foreach (var said in shared)
        {
            Rows.Add(said);
        }

        foreach (var group in classes)
        {
            var measured = group.Figures.Where(f => f.Measured is not null).ToList();

            if (measured.Count == 0)
            {
                continue;
            }

            Rows.Add(new FigureClassHeader(group.Class == "-" ? "Other figures" : "About " + group.What, string.Empty)
            {
                Tip = group.Class == "-" ? null : "Accuracy class " + group.Class,
            });

            foreach (var figure in measured)
            {
                Rows.Add(new FigureRow(figure, above) { OfIon = ofIon });
            }
        }

        // Each still listed with its reason, after everything that has a number. Mixed in, in
        // the order of their names, a run opened on three rows saying what it had not produced.
        var absent = classes.SelectMany(c => c.Figures).Where(f => f.Measured is null).ToList();

        if (absent.Count > 0)
        {
            Rows.Add(new FigureClassHeader(
                preview ? "Not worked out by a quick look" : ofIon is null ? "Not reported for this model" : "Not reported for this ion",
                preview ? string.Empty : "with the reason"));

            // One line a reason: most models have a dozen figures that are about another kind of
            // instrument, and a row for each buried the few that were measured.
            foreach (var why in absent.GroupBy(f => f.Absent ?? "not reported", StringComparer.Ordinal))
            {
                Rows.Add(new AbsentFigures(
                    char.ToUpperInvariant(why.Key[0]) + why.Key[1..], string.Join(", ", why.Select(f => Words.Of(f.Name)))));
            }
        }
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

/// <summary>What qualifies most of the figures listed under it.</summary>
/// <param name="Of">Which of them, by naming those it does not.</param>
/// <param name="Says">The warning, in words.</param>
public sealed record OfMostFigures(string Of, string Says)
{
    /// <summary>What more than half of some figures carry, and at least two of them.</summary>
    /// <param name="figures">Each figure's name, in words, and what qualifies it.</param>
    /// <param name="ofIon">The ion they are of where there are several, or null.</param>
    /// <returns>One for each such warning, naming the figures that do not carry it.</returns>
    public static IReadOnlyList<OfMostFigures> Among(IReadOnlyList<(string Name, IReadOnlyList<string> Says)> figures, string? ofIon)
    {
        ArgumentNullException.ThrowIfNull(figures);

        return
        [
            .. from says in figures.SelectMany(f => f.Says).Distinct(StringComparer.Ordinal)
               let others = figures.Where(f => !f.Says.Contains(says, StringComparer.Ordinal)).Select(f => f.Name).ToList()
               where figures.Count - others.Count > Math.Max(1, others.Count)
               select new OfMostFigures(
                   $"Of all the figures {(ofIon is null ? "below" : "of " + ofIon)}{(others.Count == 0 ? string.Empty : " but " + string.Join(", ", others))}", says),
        ];
    }
}

/// <summary>The figures there is no number for, for one reason.</summary>
/// <param name="Why">The reason.</param>
/// <param name="Which">Their names, in words.</param>
public sealed record AbsentFigures(string Why, string Which);

/// <summary>What was recorded at a plane, of the ions that crossed it one way.</summary>
/// <param name="Plane">The plane's name.</param>
/// <param name="Crossed">How many crossed, and which way.</param>
/// <param name="Said">When, where and how fast, each with its spread where more than one crossed.</param>
public sealed record CrossingRow(string Plane, string Crossed, string Said)
{
    /// <summary>The row saying that some ions crossed more often than was recorded.</summary>
    /// <param name="ions">How many did.</param>
    /// <returns>The row, or null where none did.</returns>
    public static CrossingRow? Cut(int ions) => ions <= 0 ? null : new CrossingRow(
        string.Empty,
        ions == 1
            ? "1 ion crossed so often that only its first crossings are counted"
            : string.Create(CultureInfo.InvariantCulture, $"{ions} ions crossed so often that only their first crossings are counted"),
        string.Empty);

    /// <summary>The row of one way through a plane.</summary>
    /// <param name="plane">The plane's name.</param>
    /// <param name="way">Which way, in words that follow a number of ions.</param>
    /// <param name="at">What was recorded.</param>
    /// <returns>The row.</returns>
    public static CrossingRow Of(string plane, string way, PlaneDirectionJson at)
    {
        ArgumentNullException.ThrowIfNull(at);

        static string Number(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

        // One crossing has no spread, and that is not a spread of nothing.
        static string With(double? spread, string unit) => spread is { } wide ? $" \u00B1 {wide.ToString("G3", CultureInfo.InvariantCulture)} {unit}" : $" {unit}";

        var ions = at.Ions == 1 ? "1 ion" : string.Create(CultureInfo.InvariantCulture, $"{at.Ions} ions");
        var times = at.Crossings == at.Ions ? string.Empty : string.Create(CultureInfo.InvariantCulture, $", {at.Crossings} crossings in all");

        return new CrossingRow(
            plane,
            $"{ions} {way}{times}",
            $"at {Number(at.MeanTimeUs)}{With(at.TimeSpreadUs, "us")}, {Number(at.MeanEnergyEv)}{With(at.EnergySpreadEv, "eV")}, "
                + $"around ({string.Join(", ", at.MeanPositionMm.Select(p => p.ToString("0.####", CultureInfo.InvariantCulture)))}) mm"
                + (at.PositionSpreadMm is { } wide ? $", {wide.ToString("G3", CultureInfo.InvariantCulture)} mm wide" : string.Empty));
    }
}

/// <summary>The heading over one kind of ion's figures, where a model flies several.</summary>
/// <param name="Name">What the model calls it.</param>
/// <param name="What">What it is.</param>
public sealed record IonHeader(string Name, string What);

/// <summary>A class heading in the results list.</summary>
/// <param name="Heading">What the figures under it are about.</param>
/// <param name="What">More about them, or nothing.</param>
public sealed record FigureClassHeader(string Heading, string What)
{
    /// <summary>What follows the heading.</summary>
    public string Beside => What.Length == 0 ? string.Empty : " - " + What;

    /// <summary>The accuracy class §12 puts them in, or null.</summary>
    public string? Tip { get; init; }
}
