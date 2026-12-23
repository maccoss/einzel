using System.Collections.ObjectModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Core.Units;

namespace Einzel.Shell.Presentation;

/// <summary>A scan the project has stored, as a list offers it.</summary>
/// <param name="Path">The stored document.</param>
/// <param name="Name">What it is called in the list.</param>
public sealed record StoredScan(string Path, string Name);

/// <summary>What the best value of a figure is.</summary>
public enum SearchGoal
{
    /// <summary>The largest there is.</summary>
    Largest,

    /// <summary>The smallest there is.</summary>
    Smallest,

    /// <summary>The nearest to a value somebody types.</summary>
    Nearest,
}

/// <summary>The best value a search found, ready to put in the model.</summary>
/// <param name="Parameter">Which parameter.</param>
/// <param name="Value">Its value, in its own unit, to as many figures as are written.</param>
/// <param name="Text">The value with its unit.</param>
public sealed record FoundBest(string Parameter, double Value, string Text);

/// <summary>
/// Varies one parameter over a range and shows how a figure of merit moves, or finds where it is best.
/// </summary>
/// <remarks>
/// <para>
/// What a person types is checked here, where it is tested without a window: numbers parse the
/// same way whatever the machine's locale, and a box that does not hold one is said by name
/// rather than read as zero. What can be scanned, what can be read and what range to offer
/// first are the command layer's answers.
/// </para>
/// <para>
/// <b>The curve fills in as the points finish</b>, in the order of the scan whatever order they
/// finish in. A scan that is stopped keeps on screen the points it got and stores nothing, and
/// says both.
/// </para>
/// </remarks>
public sealed class ScanViewModel
{
    private readonly ShellSession _session;

    /// <summary>Opens the panel over a session.</summary>
    /// <param name="session">The session, which owns the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public ScanViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <summary>The parameters that can be varied.</summary>
    public ObservableCollection<ScanParameter> Parameters { get; } = [];

    /// <summary>The figures that can be read at each point.</summary>
    public ObservableCollection<FigureOfMeritInfo> Figures { get; } = [];

    /// <summary>The scans of this model the project has stored, newest first.</summary>
    public ObservableCollection<StoredScan> Stored { get; } = [];

    /// <summary>Each point on show, as a line.</summary>
    public IReadOnlyList<string> Rows { get; private set; } = [];

    /// <summary>What to vary, or null while nothing can be.</summary>
    public ScanParameter? Parameter { get; private set; }

    /// <summary>What to read at each point.</summary>
    /// <remarks>
    /// Another figure offers another goal: more of a transmission is better, less of a spread, and a
    /// flight time or a focus is neither and has a value somebody wants.
    /// </remarks>
    public FigureOfMeritInfo? Figure
    {
        get => _figure;
        set
        {
            if (value is not null && value.Name != _figure?.Name)
            {
                Goal = value.ForAValue ? SearchGoal.Nearest
                    : value.LargerIsBetter ? SearchGoal.Largest : SearchGoal.Smallest;
            }

            _figure = value;
        }
    }

    private FigureOfMeritInfo? _figure;

    /// <summary>The goals as they are offered, in the order of <see cref="SearchGoal"/>.</summary>
    public static IReadOnlyList<string> Goals { get; } = ["the largest", "the smallest", "the nearest to"];

    /// <summary>What the best value is, for a search.</summary>
    public SearchGoal Goal { get; set; }

    /// <summary>The value to come near to, as typed, in the figure's unit.</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>The best value of the search on show, or null where what is on show is not one that found any.</summary>
    /// <remarks>
    /// In the unit the model declares the parameter in, which is what putting it there takes. A
    /// study somebody wrote may be in another: volts, for a setting in kilovolts.
    /// </remarks>
    public FoundBest? Best
    {
        get
        {
            if (Plot is not { } plot
                || plot.Series.FirstOrDefault(s => s.Name == "best") is not { X: [var at] }
                || Parameters.FirstOrDefault(p => p.Name == plot.X.Label) is not { } parameter)
            {
                return null;
            }

            var text = Text(Quantity.From(at, plot.X.Unit).In(parameter.Unit));

            return new FoundBest(parameter.Name, double.Parse(text, CultureInfo.InvariantCulture), Words.WithUnit(text, parameter.Unit));
        }
    }

    /// <summary>Where to start, as typed, in the parameter's own unit.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>Where to end, as typed.</summary>
    public string To { get; set; } = string.Empty;

    /// <summary>How many points, as typed.</summary>
    public string Points { get; set; } = "11";

    /// <summary>Whether the points are spaced by ratio.</summary>
    public bool Logarithmic { get; set; }

    /// <summary>The curve on show, or null.</summary>
    public PlotOutcome? Plot { get; private set; }

    /// <summary>What the panel is showing, or why it is not.</summary>
    public string Status { get; private set; } = "Choose what to vary and what to read, then Scan for the curve or Find best for one value.";

    /// <summary>Whether the last scan was stopped.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Raised on the window's thread when the curve or the status has changed.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when the panel has something new to put in its boxes: another parameter's range,
    /// or the model's own list of what can be varied.
    /// </summary>
    /// <remarks>
    /// Apart from <see cref="Changed"/>, because what is in the boxes is the person's. Filled in
    /// again whenever the curve changed, they lost what had been typed each time a stored scan
    /// was shown, and twenty times a second while one ran.
    /// </remarks>
    public event EventHandler? Offered;

    /// <summary>Reads what the model as it stands can be scanned over, keeping what was chosen.</summary>
    /// <remarks>
    /// Called when the panel is opened and after an edit. A choice the model still has is kept,
    /// and a typed range with it; only a parameter being chosen puts a range in the boxes.
    /// </remarks>
    public void Refresh()
    {
        ScanChoices choices;

        try
        {
            choices = _session.ScanChoices();
        }
        catch (EinzelException refused)
        {
            Say(Reason(refused));
            return;
        }

        var (parameter, figure) = (Parameter?.Name, Figure?.Name);

        Replace(Parameters, choices.Parameters);
        Replace(Figures, choices.Figures);

        Figure = Figures.FirstOrDefault(f => f.Name == (figure ?? choices.Figure)) ?? Figures.FirstOrDefault();

        if (Parameters.FirstOrDefault(p => p.Name == parameter) is { } kept)
        {
            Parameter = kept;
        }
        else
        {
            Choose(Parameters.FirstOrDefault());
        }

        ReadStored();
        Offered?.Invoke(this, EventArgs.Empty);

        // A curve on show is read again, so one whose model has just been edited says so.
        if (Plot is { } shown && Stored.FirstOrDefault(s => s.Path == shown.SourcePath) is { } same)
        {
            Show(same);
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes a parameter to vary, and offers a range around its present value.</summary>
    /// <param name="parameter">The parameter, or null.</param>
    public void Choose(ScanParameter? parameter)
    {
        if (parameter is null || parameter == Parameter)
        {
            Parameter = parameter;
            return;
        }

        Parameter = parameter;
        From = Text(parameter.From);
        To = Text(parameter.To);

        Offered?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows a stored scan.</summary>
    /// <param name="scan">Which, or null to leave things as they are.</param>
    public void Show(StoredScan? scan)
    {
        if (scan is null)
        {
            return;
        }

        try
        {
            Take(PlotCommand.Read(scan.Path));
        }
        catch (Exception refused) when (refused is EinzelException or System.IO.IOException)
        {
            Say(Reason(refused));
        }
    }

    /// <summary>The scan the boxes describe, or null where they do not describe one.</summary>
    /// <returns>The scan; where it is null, <see cref="Status"/> says which box and why.</returns>
    public ScanRequest? Request()
    {
        if (Range() is not { } range)
        {
            return null;
        }

        if (!int.TryParse(Points.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var points) || points < 2)
        {
            Say($"a scan has two points or more, and '{Points}' is not a whole number of them");
            return null;
        }

        if (points > StudyCommand.MostScanPoints)
        {
            Say(string.Create(CultureInfo.InvariantCulture, $"a scan has {StudyCommand.MostScanPoints} points at most, and {points} were asked for"));
            return null;
        }

        return new ScanRequest(Parameter!.Name, range.From, range.To, Figure!.Name, points, Logarithmic);
    }

    /// <summary>The search the boxes describe, or null where they do not describe one.</summary>
    /// <returns>The search; where it is null, <see cref="Status"/> says which box and why.</returns>
    /// <remarks>The number of points is a scan's: a search looks at as many as it usually does and then closes in.</remarks>
    public OptimizeRequest? SearchRequest()
    {
        if (Range() is not { } range)
        {
            return null;
        }

        double? target = null;

        if (Goal == SearchGoal.Nearest)
        {
            target = Number(Target);

            if (target is null)
            {
                Say($"what {Words.Of(Figure!.Name)} should come near to is {Kind(Figure.Unit)}, written with a point, and '{Target}' is not one");
                return null;
            }
        }

        return new OptimizeRequest(
            Parameter!.Name,
            range.From,
            range.To,
            Figure!.Name,
            Goal switch { SearchGoal.Largest => "maximize", SearchGoal.Smallest => "minimize", _ => null },
            target);
    }

    private static string Kind(string unit) => unit is "1" or "" ? "a number" : $"a number of {unit}";

    private (double From, double To)? Range()
    {
        if (Parameter is null || Figure is null)
        {
            Say("there is nothing to vary: the model declares no parameter that can be");
            return null;
        }

        if (Number(From) is not { } from)
        {
            Say($"the start of the range is {Kind(Parameter.Unit)}, written with a point, and '{From}' is not one");
            return null;
        }

        if (Number(To) is not { } to)
        {
            Say($"the end of the range is {Kind(Parameter.Unit)}, written with a point, and '{To}' is not one");
            return null;
        }

        return (from, to);
    }

    /// <summary>Runs the scan the boxes describe, filling in the curve as it goes.</summary>
    /// <param name="post">
    /// Runs something on the window's thread. The points finish on others, and everything this
    /// shows changes on that one.
    /// </param>
    /// <param name="stopping">Canceled to stop, which is heard between points.</param>
    /// <returns>Whether a scan finished and was stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="post"/> is null.</exception>
    public Task<bool> RunAsync(Action<Action> post, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(post);

        return Request() is not { } request
            ? Nothing()
            : FillAsync(
                post,
                "points",
                async reached =>
                {
                    var outcome = await _session.ScanAsync(
                        request, p => reached(new Going(p.Done, p.Points, () => PlotCommand.OfScan(p.SoFar.StudyPath, p.SoFar))), stopping).ConfigureAwait(true);

                    return (outcome.StudyPath, outcome.Artifacts.Count > 0, () => PlotCommand.OfScan(outcome.StudyPath, outcome));
                });
    }

    /// <summary>Looks for the best value over the range in the boxes, filling in the curve as it goes.</summary>
    /// <param name="post">Runs something on the window's thread.</param>
    /// <param name="stopping">Canceled to stop, which is heard between one try and the next.</param>
    /// <returns>Whether a search finished and was stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="post"/> is null.</exception>
    public Task<bool> SearchAsync(Action<Action> post, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(post);

        return SearchRequest() is not { } request
            ? Nothing()
            : FillAsync(
                post,
                "tries at most",
                async reached =>
                {
                    var outcome = await _session.SearchAsync(
                        request, p => reached(new Going(p.Done, p.AtMost, () => PlotCommand.OfSearch(p.SoFar.StudyPath, p.SoFar))), stopping).ConfigureAwait(true);

                    return (outcome.StudyPath, outcome.Artifacts.Count > 0, () => PlotCommand.OfSearch(outcome.StudyPath, outcome));
                });
    }

    private Task<bool> Nothing()
    {
        Stopped = false;

        return Task.FromResult(false);
    }

    /// <summary>How far a scan or a search has got, with the plot of it drawn only if it is shown.</summary>
    private sealed record Going(int Done, int AtMost, Func<PlotOutcome> Plot);

    private async Task<bool> FillAsync(
        Action<Action> post, string counted, Func<Action<Going>, Task<(string StudyPath, bool Kept, Func<PlotOutcome> Plot)>> run)
    {
        Stopped = false;

        // What was on show is another scan's, and left there it would be taken for this one's -
        // by a stop most of all, which says that what is shown is what this one had drawn.
        Plot = null;
        Rows = [];

        Say("working out the model as it stands, then the points...");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var running = true;

        Going? newest = null;
        var queued = 0;

        // One showing waits at a time, and it shows the newest there is when its turn comes. The
        // points of a quick scan finish faster than a window draws them, and a showing queued for
        // each leaves it working through the last minute's while nothing else is heard, Stop
        // included.
        void Reached(Going reached)
        {
            Volatile.Write(ref newest, reached);

            if (Interlocked.Exchange(ref queued, 1) == 0)
            {
                post(Draw);
            }
        }

        void Draw()
        {
            // Before the newest is read: one that comes after has a showing of its own.
            Interlocked.Exchange(ref queued, 0);

            // One posted before the scan ended and run after it would put the curve back to what
            // it was part way through.
            if (!running)
            {
                return;
            }

            var reached = Volatile.Read(ref newest)!;
            var left = clock.Elapsed.TotalSeconds / reached.Done * (reached.AtMost - reached.Done);

            Take(reached.Plot(), string.Create(
                CultureInfo.InvariantCulture,
                $"{reached.Done} of {reached.AtMost} {counted}")
                + (reached.Done < reached.AtMost ? ", about " + EstimateCommand.Duration(left) + " to go" : string.Empty));
        }

        try
        {
            var (studyPath, kept, plot) = await run(Reached).ConfigureAwait(true);
            running = false;

            ReadStored();

            if (kept && Stored.FirstOrDefault(s => s.Name == System.IO.Path.GetFileNameWithoutExtension(studyPath)) is { } stored)
            {
                Show(stored);
            }
            else
            {
                Take(plot());
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            running = false;
            Stopped = true;

            Say(Plot is null
                ? "stopped before a point had finished - nothing was stored"
                : "stopped - what it had drawn is kept here, and nothing was stored");

            return false;
        }
        catch (EinzelException refused)
        {
            running = false;
            Say(Reason(refused));

            return false;
        }
    }

    private void ReadStored() => Replace(
        Stored,
        _session.StoredScans().Select(path => new StoredScan(
            path, System.IO.Path.GetFileNameWithoutExtension(System.IO.Path.GetFileNameWithoutExtension(path)))));

    private void Take(PlotOutcome plot, string? status = null)
    {
        Plot = plot;

        var curve = plot.Series[0];
        var at = new SortedList<double, string>();
        var why = new Dictionary<double, string>();

        foreach (var gap in plot.Gaps)
        {
            why[gap.X] = gap.Why;
        }

        for (var i = 0; i < curve.X.Count; i++)
        {
            at[curve.X[i]] = curve.Y[i] is { } y
                ? string.Create(CultureInfo.InvariantCulture, $"{curve.X[i],12:G6}  {y,14:G7}")
                : string.Create(CultureInfo.InvariantCulture, $"{curve.X[i],12:G6}  ")
                    + why.GetValueOrDefault(curve.X[i], "no value");
        }

        Rows = [.. at.Values];

        // What qualifies the answer, in words, once there is one.
        var qualified = plot.Warnings
            .Where(w => w.Severity is nameof(WarningSeverity.ValidityViolation) or nameof(WarningSeverity.Qualified) && w.Code != PlotCommand.ModelChangedCode)
            .Select(w => WarningWords.Of(w.Code)?.Text ?? w.Message)
            .Distinct(StringComparer.Ordinal);

        Say(status ?? string.Join(". ", [
            plot.Notes[0] + (plot.ModelChanged ? " - the model has been edited since" : string.Empty), .. qualified]));
    }

    private void Say(string status)
    {
        Status = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string Reason(Exception error) => error is EinzelException refusal
        ? refusal.Error.Constraint + (refusal.Error.Suggestion is { } how ? " - " + how : string.Empty)
        : error.Message;

    // The document's own way of writing a number: a point, and no grouping, so "1,5" is refused
    // rather than read as fifteen.
    private static double? Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : null;

    private static string Text(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

    private static void Replace<T>(ObservableCollection<T> list, IEnumerable<T> with)
    {
        var all = with.ToList();

        list.Clear();

        foreach (var item in all)
        {
            list.Add(item);
        }
    }
}
