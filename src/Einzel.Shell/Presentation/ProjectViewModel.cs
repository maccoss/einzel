using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One model in the project, as a row.</summary>
public sealed class ProjectRow
{
    /// <summary>Creates a row from a model's state.</summary>
    /// <param name="model">The model.</param>
    /// <param name="open">Whether it is the one the window has open.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <param name="fullPath">The model's file.</param>
    public ProjectRow(ProjectModel model, bool open, string fullPath = "")
    {
        ArgumentNullException.ThrowIfNull(model);

        Path = model.Path;
        FullPath = fullPath;
        Open = open;

        // Four states, kept apart because each calls for something different: invalid is a
        // thing to fix, stale is a thing to re-run, never-run is where every model starts,
        // and current is the only one that needs nothing.
        (State, Severity) =
            !model.Valid ? ("invalid", "bad")
            : !model.Ran ? ("not run", "neutral")
            : model.Current ? ("up to date", "good")
            : (model.OnlySome is null ? "out of date" : "partly old", "warn");

        Detail = model.Problem
            ?? model.OnlySome
            ?? (model.Drift.Count > 0 ? string.Join("; ", model.Drift) : null)
            ?? (model.Notes.Count > 0 ? string.Join("; ", model.Notes) : null)
            ?? (model.Ran ? "the stored result still stands" : "no stored result");

        // The mode only where it is not the default, since a column reading "trajectory"
        // on every row is one a reader learns to skip - and then misses the diffusive one.
        Mode = model.TransportMode is { } mode && mode != "trajectory" ? mode : string.Empty;
    }

    /// <summary>Where it is, relative to the project root.</summary>
    public string Path { get; }

    /// <summary>The model's file.</summary>
    public string FullPath { get; }

    /// <summary>Whether there is another model here to open.</summary>
    public bool CanOpen => !Open && FullPath.Length > 0;

    /// <summary>Whether its state is a thing to fix.</summary>
    /// <remarks>
    /// The severity as yes-or-no questions, which is what a style selector can ask. Four
    /// fixed colors keyed on the state word would paint "not run" like a problem, and it is
    /// where every model starts.
    /// </remarks>
    public bool Bad => Severity == "bad";

    /// <summary>Whether its state is a thing to re-run.</summary>
    public bool Warn => Severity == "warn";

    /// <summary>Whether its state needs nothing.</summary>
    public bool Good => Severity == "good";

    /// <summary>Whether the window has this one open.</summary>
    public bool Open { get; }

    /// <summary>invalid, not run, out of date, partly old or up to date.</summary>
    public string State { get; }

    /// <summary>How the state should read: bad, warn, neutral or good.</summary>
    public string Severity { get; }

    /// <summary>Why, in one line.</summary>
    public string Detail { get; }

    /// <summary>The transport mode, where it is not the default.</summary>
    public string Mode { get; }
}

/// <summary>What came of one test, or of asking about one stored result.</summary>
/// <param name="State">passed, failed, up to date or out of date.</param>
/// <param name="Severity">bad, warn or good.</param>
/// <param name="Name">The test, or the result.</param>
/// <param name="Detail">Each figure it compared, or what has moved under it.</param>
public sealed record CheckRow(string State, string Severity, string Name, string Detail)
{
    /// <summary>Whether it is a thing to fix.</summary>
    public bool Bad => Severity == "bad";

    /// <summary>Whether it is a thing to run again.</summary>
    public bool Warn => Severity == "warn";

    /// <summary>Whether it needs nothing.</summary>
    public bool Good => Severity == "good";

    /// <summary>A test and what came of it.</summary>
    /// <param name="test">The test.</param>
    /// <returns>Its row.</returns>
    public static CheckRow Of(TestResult test)
    {
        ArgumentNullException.ThrowIfNull(test);

        var lines = test.Failure is { } failure
            ? [failure]
            : test.Assertions.Select(a =>
                (a.Observed is { } observed
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Words.Of(a.FigureOfMerit)} {Words.WithUnit(observed.ToString("G8", CultureInfo.InvariantCulture), a.Unit)}: {a.Expected:G8} expected, within {Part(a.Tolerance)}")
                        + (a.Passed || a.RelativeError is not { } off ? string.Empty : $"; it is off by {Part(off)}")
                    : $"{Words.Of(a.FigureOfMerit)}: nothing arrived, so there is no value to compare")
                + string.Concat(a.Warnings.Select(w => ". " + Words.Advice(WarningWords.Of(w).Text))));

        return new CheckRow(test.Passed ? "passed" : "failed", test.Passed ? "good" : "bad", test.Name, string.Join('\n', lines));
    }

    /// <summary>A stored result and whether it is still the answer.</summary>
    /// <param name="result">The result.</param>
    /// <returns>Its row.</returns>
    public static CheckRow Of(VerifiedResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return new CheckRow(
            result.Current ? "up to date" : "out of date",
            result.Current ? "good" : "warn",
            result.Manifest,
            string.Join('\n', result.Drift.Concat(result.Notes).DefaultIfEmpty("the stored result still stands")));
    }

    /// <summary>A row for one thing asked of the computer.</summary>
    /// <param name="check">The check.</param>
    /// <returns>The row.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
    public static CheckRow Of(DoctorCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);

        return new CheckRow(check.Ok ? "ok" : "missing", check.Ok ? "good" : "warn", check.Check, check.Detail);
    }

    // A part in a million is read as easily as a percent, and 0.0001 percent is not.
    private static string Part(double part)
    {
        var (amount, what) = Math.Abs(part) >= 1e-4 ? (Math.Abs(part) * 100.0, "percent") : (Math.Abs(part) * 1e6, "parts per million");
        var text = amount.ToString("G3", CultureInfo.InvariantCulture);

        return text + " " + (text == "1" ? what.Replace("parts", "part", StringComparison.Ordinal) : what);
    }
}

/// <summary>
/// The project the open model belongs to, and the state of each part of it (§16).
/// </summary>
/// <remarks>
/// <para>
/// §16 asks for model-drift and engine-drift state, which <c>einzel verify</c> computes
/// and separates: an edited model or a changed solver-behavior version invalidates a
/// result, while a different engine build with identical numerics does not.
/// </para>
/// <para>
/// <b>What verify cannot answer is what has never been run.</b> It walks the manifests, so
/// a model with no result is reported by neither its success nor its failure - and that is
/// the state most models in a working project are in. <see cref="ProjectCommand"/> adds it.
/// </para>
/// <para>
/// The root is found from the open model by the command layer, not here: UI-1 puts project
/// layout outside the shell along with the rest of the file format, and a window that knew
/// where <c>models/</c> sits would grow its own idea of what a project is.
/// </para>
/// </remarks>
public sealed class ProjectViewModel : INotifyPropertyChanged
{
    private readonly ShellSession _session;
    private string _status = "not yet read";

    /// <summary>Opens the view over a session.</summary>
    /// <param name="session">The session, which owns the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public ProjectViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The models, ordered by path.</summary>
    public ObservableCollection<ProjectRow> Models { get; } = [];

    /// <summary>Studies, figures, tests and extensions, as lines.</summary>
    public ObservableCollection<string> Contents { get; } = [];

    /// <summary>What the reader needs alongside it (GRD-2).</summary>
    public ObservableCollection<WarningNote> Warnings { get; } = [];

    /// <summary>What came of the tests, or of the stored results, whichever was asked last.</summary>
    public ObservableCollection<CheckRow> Checks { get; } = [];

    /// <summary>Whether what was asked last ended by being stopped.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Runs the project's tests.</summary>
    /// <param name="doing">Told what it is doing, from the run's thread.</param>
    /// <param name="stopping">Heard between tests.</param>
    /// <returns>Whether every test passed.</returns>
    /// <remarks>What was shown stays until there is something to put in its place, and a run stopped has nothing.</remarks>
    public async Task<bool> TestAsync(Action<string>? doing, CancellationToken stopping)
    {
        Stopped = false;

        try
        {
            var outcome = await _session.TestAsync(
                (name, done, of) => doing?.Invoke(string.Create(CultureInfo.InvariantCulture, $"test {done + 1} of {of}: {name}")),
                stopping).ConfigureAwait(true);

            Show(outcome.Tests.Select(CheckRow.Of));

            // None is not a pass: the command exits as a failure for it.
            Status = outcome.Tests.Count == 0
                ? "this project has no tests. A model made from an example under New... brings one with it"
                : string.Create(CultureInfo.InvariantCulture, $"{outcome.Passed} of {outcome.Tests.Count} tests passed");

            return outcome.AllPassed;
        }
        catch (OperationCanceledException)
        {
            (Status, Stopped) = ("the tests were stopped", true);

            return false;
        }
    }

    /// <summary>Asks whether each stored result is still the answer.</summary>
    /// <returns>Whether every one is.</returns>
    public async Task<bool> VerifyAsync()
    {
        Stopped = false;

        var outcome = await _session.VerifyAsync().ConfigureAwait(true);

        Show(outcome.Results.Select(CheckRow.Of));

        Status = outcome.Results.Count == 0
            ? "nothing has been run in this project yet, so there are no results to check"
            : string.Create(CultureInfo.InvariantCulture, $"{outcome.Current} of {outcome.Results.Count} stored results still stand");

        return outcome.AllCurrent;
    }

    /// <summary>Asks whether this computer has what Einzel uses.</summary>
    /// <returns>Whether it has everything.</returns>
    public async Task<bool> DoctorAsync()
    {
        Stopped = false;

        var outcome = await _session.DoctorAsync().ConfigureAwait(true);

        // What New... lists already is not listed here again.
        Show(outcome.Checks.Where(c => !(c.Ok && c.Check is "templates" or "examples" or "schema descriptions")).Select(CheckRow.Of));

        var wanting = outcome.Checks.Count(c => !c.Ok);

        Status = wanting == 0
            ? "this computer has everything Einzel uses"
            : string.Create(CultureInfo.InvariantCulture, $"{wanting} {(wanting == 1 ? "thing is" : "things are")} missing or out of date; the rest works without {(wanting == 1 ? "it" : "them")}");

        return outcome.Healthy;
    }

    private void Show(IEnumerable<CheckRow> rows)
    {
        Checks.Clear();

        // What needs something done about it first.
        foreach (var row in rows.OrderBy(r => r.Good))
        {
            Checks.Add(row);
        }
    }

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

    /// <summary>Re-reads the project.</summary>
    /// <returns>Whether anything in it needs attention.</returns>
    public bool Refresh()
    {
        ProjectOutcome outcome;

        try
        {
            outcome = _session.Project();
        }
        catch (EinzelException refusal)
        {
            Models.Clear();
            Contents.Clear();
            Warnings.Clear();

            // AGT-3's error is already a recovery instruction, so it is shown rather than
            // reworded.
            Status = refusal.Error.Constraint
                + (refusal.Error.Suggestion is { } how ? $" - {how}" : string.Empty);

            return false;
        }

        var open = _session.Journal.ModelPath;

        Models.Clear();

        foreach (var model in outcome.Models)
        {
            var file = System.IO.Path.GetFullPath(System.IO.Path.Combine(outcome.Root, model.Path));

            Models.Add(new ProjectRow(
                model, string.Equals(file, System.IO.Path.GetFullPath(open), StringComparison.OrdinalIgnoreCase), file));
        }

        Contents.Clear();

        foreach (var (one, many, items) in new (string, string, IReadOnlyList<string>)[]
        {
            ("study", "studies", outcome.Studies),
            ("figure", "figures", outcome.Figures),
            ("test", "tests", outcome.Tests),
            ("extension", "extensions", outcome.ExtensionNames),
        })
        {
            if (items.Count > 0)
            {
                Contents.Add($"{items.Count} {(items.Count == 1 ? one : many)}: {string.Join(", ", items)}");
            }
        }

        foreach (var orphan in outcome.Orphans)
        {
            Contents.Add($"a result whose model is gone: {orphan.Manifest}");
        }

        Warnings.Clear();

        foreach (var note in WarningNote.Of(outcome.Warnings))
        {
            Warnings.Add(note);
        }

        var wrong = outcome.Models.Count(m => !m.Valid) + outcome.Drifted;

        Status = string.Create(
            CultureInfo.InvariantCulture,
            $"{outcome.Root} - {outcome.Models.Count} model{(outcome.Models.Count == 1 ? string.Empty : "s")}, {outcome.NeverRun} never run, "
            + $"{outcome.Drifted} with results out of date");

        return wrong == 0;
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
