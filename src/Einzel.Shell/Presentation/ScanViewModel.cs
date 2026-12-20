using System.Collections.ObjectModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>A scan the project has stored, as a list offers it.</summary>
/// <param name="Path">The stored document.</param>
/// <param name="Name">What it is called in the list.</param>
public sealed record StoredScan(string Path, string Name);

/// <summary>
/// Varies one parameter over a range and shows how a figure of merit moves.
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
    public FigureOfMeritInfo? Figure { get; set; }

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
    public string Status { get; private set; } = "choose what to vary and what to read, then Scan";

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
        if (Parameter is null || Figure is null)
        {
            Say("there is nothing to scan: the model declares no parameter that can be varied");
            return null;
        }

        var unit = Parameter.Unit is "1" or "" ? "a number" : $"a number of {Parameter.Unit}";

        if (Number(From) is not { } from)
        {
            Say($"the start of the range is {unit}, written with a point, and '{From}' is not one");
            return null;
        }

        if (Number(To) is not { } to)
        {
            Say($"the end of the range is {unit}, written with a point, and '{To}' is not one");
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

        return new ScanRequest(Parameter.Name, from, to, Figure.Name, points, Logarithmic);
    }

    /// <summary>Runs the scan the boxes describe, filling in the curve as it goes.</summary>
    /// <param name="post">
    /// Runs something on the window's thread. The points finish on others, and everything this
    /// shows changes on that one.
    /// </param>
    /// <param name="stopping">Canceled to stop, which is heard between points.</param>
    /// <returns>Whether a scan finished and was stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="post"/> is null.</exception>
    public async Task<bool> RunAsync(Action<Action> post, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(post);

        Stopped = false;

        if (Request() is not { } request)
        {
            return false;
        }

        // What was on show is another scan's, and left there it would be taken for this one's -
        // by a stop most of all, which says that what is shown is what this one had drawn.
        Plot = null;
        Rows = [];

        Say("working out the model as it stands, then the points...");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var running = true;

        ScanProgress? newest = null;
        var queued = 0;

        // One showing waits at a time, and it shows the newest there is when its turn comes. The
        // points of a quick scan finish faster than a window draws them, and a showing queued for
        // each leaves it working through the last minute's while nothing else is heard, Stop
        // included.
        void Reached(ScanProgress reached)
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
            var left = clock.Elapsed.TotalSeconds / reached.Done * (reached.Points - reached.Done);

            Take(PlotCommand.OfScan(reached.SoFar.StudyPath, reached.SoFar), string.Create(
                CultureInfo.InvariantCulture,
                $"{reached.Done} of {reached.Points} points")
                + (reached.Done < reached.Points ? ", about " + EstimateCommand.Duration(left) + " to go" : string.Empty));
        }

        try
        {
            var outcome = await _session.ScanAsync(request, Reached, stopping).ConfigureAwait(true);
            running = false;

            ReadStored();

            var stored = outcome.Artifacts.Count > 0
                ? Stored.FirstOrDefault(s => s.Name == StudyName(outcome))
                : null;

            if (stored is null)
            {
                Take(PlotCommand.OfScan(outcome.StudyPath, outcome));
            }
            else
            {
                Show(stored);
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

    private static string StudyName(ScanOutcome outcome) => System.IO.Path.GetFileNameWithoutExtension(outcome.StudyPath);

    private void ReadStored() => Replace(
        Stored,
        _session.StoredScans().Select(path => new StoredScan(
            path, System.IO.Path.GetFileName(path)[..^".scan.json".Length])));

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

        Say(status ?? plot.Notes[0] + (plot.ModelChanged
            ? " - the model has been edited since"
            : string.Empty));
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
