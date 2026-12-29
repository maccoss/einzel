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
public sealed record StoredScan(string Path, string Name)
{
    /// <summary>Its name in words, which is what a list of these reads out.</summary>
    /// <returns>The words.</returns>
    public override string ToString() => Name;
}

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
/// Asks how a figure of merit moves with the model's settings: over a range, where it is best, where it crosses a
/// value, and what the tolerances of building do to it.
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
public sealed partial class ScanViewModel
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

    /// <summary>What the panel can be asked to do, in the order of <see cref="StudyKind"/>.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
        ["Scan a range", "Find the best values", "Find where it crosses a value", "Check building tolerances"];

    /// <summary>What it is asked to do.</summary>
    public StudyKind Kind { get; set; }

    /// <summary>The settings varied besides the first: any number by a search, and one by a scan, which is then a map.</summary>
    public ObservableCollection<AlsoVaried> Also { get; } = [];

    /// <summary>Whether another setting can be varied along with those there are.</summary>
    public bool CanAddAlso => Kind == StudyKind.Best || (Kind == StudyKind.Scan && Also.Count == 0);

    /// <summary>Every parameter, with the most it may be off by; one left empty is held exactly.</summary>
    public ObservableCollection<ToleranceRow> Tolerances { get; } = [];

    /// <summary>The value to find where the figure crosses, as typed, in the figure's unit.</summary>
    public string Threshold { get; set; } = string.Empty;

    /// <summary>How many instruments to build within the tolerances, as typed.</summary>
    public string Draws { get; set; } = SweepRequest.UsualDraws.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether a tolerance is one standard deviation rather than a limit.</summary>
    public bool Normal { get; set; }

    /// <summary>Whether each field is solved starting from the ones already solved, which is faster.</summary>
    public bool StartFromSolved { get; set; }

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

    /// <summary>What the figure chosen is: as many whole sentences of its description as are read at a glance, and one at least.</summary>
    public string FigureAbout => _figure is { } figure ? InShort(figure.Description) : string.Empty;

    /// <summary>The start of a figure's description, in whole sentences.</summary>
    /// <param name="description">The description.</param>
    /// <returns>As many sentences as are read at a glance, and one at least.</returns>
    public static string InShort(string description)
    {
        ArgumentNullException.ThrowIfNull(description);

        const int glance = 260;
        var end = 0;

        foreach (var stop in SentenceEnd().Matches(description).Select(m => m.Index + 1))
        {
            if (end > 0 && stop > glance)
            {
                break;
            }

            end = stop;
        }

        return end > 0 ? description[..end] : description;
    }

    // A full stop before a capital or at the end, and not one of an ellipsis's.
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\.\.)\.(?=\s\p{Lu}|$)|(?<=\.\.\.)\.(?=\s\p{Lu}|$)")]
    private static partial System.Text.RegularExpressions.Regex SentenceEnd();

    /// <summary>The goals as they are offered, in the order of <see cref="SearchGoal"/>.</summary>
    public static IReadOnlyList<string> Goals { get; } = ["the largest", "the smallest", "the nearest to"];

    /// <summary>What the best value is, for a search.</summary>
    public SearchGoal Goal { get; set; }

    /// <summary>The value to come near to, as typed, in the figure's unit.</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>The best value of each setting the search on show varied, or none where what is on show is not one that found any.</summary>
    /// <remarks>
    /// In the unit the model declares the parameter in, which is what putting it there takes. A
    /// study somebody wrote may be in another: volts, for a setting in kilovolts.
    /// </remarks>
    public IReadOnlyList<FoundBest> Best
    {
        get
        {
            var found = new List<FoundBest>();

            foreach (var best in Plot?.Best ?? [])
            {
                // Some of them without the others are not what was found.
                if (Parameters.FirstOrDefault(p => p.Name == best.Parameter) is not { } parameter)
                {
                    return [];
                }

                var text = Text(Quantity.From(best.Value, best.Unit).In(parameter.Unit));

                found.Add(new FoundBest(parameter.Name, double.Parse(text, CultureInfo.InvariantCulture), Words.WithUnit(text, parameter.Unit)));
            }

            return found;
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
    public string Status { get; private set; } = "Choose what to do, what to vary and what to read, then Start.";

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

        // What was typed for a parameter stays with it, and one the model no longer has goes.
        var typed = Tolerances.ToDictionary(t => t.Parameter.Name, t => t.HalfWidth);
        Replace(Tolerances, Parameters.Select(p => new ToleranceRow(p) { HalfWidth = typed.GetValueOrDefault(p.Name, string.Empty) }));

        foreach (var row in Also.ToList())
        {
            if (Parameters.FirstOrDefault(p => p.Name == row.Parameter?.Name) is { } still)
            {
                Replace(row.Offered, Parameters);
                row.Parameter = still;
            }
            else
            {
                Also.Remove(row);
            }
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
        Suggest(parameter);
    }

    // The range last put in the boxes and not typed there.
    private (string From, string To)? _suggested;

    private void Suggest(ScanParameter parameter)
    {
        (From, To) = (Text(parameter.From), Text(parameter.To));
        _suggested = (From, To);

        Offered?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes a setting to vary by its name, from beside the box it is typed in.</summary>
    /// <param name="name">The setting's name.</param>
    /// <returns>Whether it can be varied; where it cannot, the status says so.</returns>
    /// <remarks>A range is scanned, a best value looked for or an edge found, whichever was chosen; a tolerance check varies no one setting.</remarks>
    public bool Vary(string name)
    {
        if (Parameters.FirstOrDefault(p => p.Name == name) is not { } chosen)
        {
            Say($"{NameWords.Of(name)} is not one of the numbers a scan can vary");
            return false;
        }

        if (Kind == StudyKind.Tolerances)
        {
            Kind = StudyKind.Scan;
        }

        // Chosen already, it has the range round the value it had then. One that somebody typed is theirs.
        if (chosen == Parameter && _suggested == (From, To))
        {
            Suggest(chosen);
        }

        Choose(chosen);
        return true;
    }

    /// <summary>Adds a setting for a search to vary, one that is not varied already.</summary>
    /// <returns>Whether there was one left.</returns>
    public bool AddAlso()
    {
        if (Parameters.FirstOrDefault(p => p.Name != Parameter?.Name && Also.All(a => a.Parameter?.Name != p.Name)) is not { } free)
        {
            Say("every parameter there is is varied already");
            return false;
        }

        var row = new AlsoVaried();
        Replace(row.Offered, Parameters);
        row.Parameter = free;
        Also.Add(row);

        return true;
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

        if (Others() is not { } also)
        {
            return null;
        }

        if (also.Count > 1)
        {
            Say("a scan varies two settings at most: take one of the rows away, or find the best values over all of them");
            return null;
        }

        if (also.Count > 0 && (long)points * points > StudyCommand.MostScanPoints)
        {
            Say(string.Create(
                CultureInfo.InvariantCulture,
                $"{points} points of each is {(long)points * points} runs, and a scan has {StudyCommand.MostScanPoints} at most: ask for {(int)Math.Sqrt(StudyCommand.MostScanPoints)} or fewer"));
            return null;
        }

        return new ScanRequest(Parameter!.Name, range.From, range.To, Figure!.Name, points, Logarithmic) { Also = also.FirstOrDefault() };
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

        if (Others() is not { } also)
        {
            return null;
        }

        double? target = null;

        if (Goal == SearchGoal.Nearest)
        {
            target = Number(Target);

            if (target is null)
            {
                Say($"what {Words.Of(Figure!.Name)} should come near to is {NumberOf(Figure.Unit)}, {NotOne(Target)}");
                return null;
            }
        }

        return new OptimizeRequest(
            Parameter!.Name,
            range.From,
            range.To,
            Figure!.Name,
            Goal switch { SearchGoal.Largest => "maximize", SearchGoal.Smallest => "minimize", _ => null },
            target)
        {
            Also = also,
            Tries = OptimizeRequest.UsualTriesFor(1 + also.Count),
        };
    }

    // The rows of what else is varied, or null where one does not read, which has been said.
    private List<SearchedParameter>? Others()
    {
        var also = new List<SearchedParameter>();

        foreach (var row in Also)
        {
            var name = Words.Of(row.Parameter!.Name);

            if (row.Parameter.Name == Parameter!.Name || also.Any(a => a.Parameter == row.Parameter.Name))
            {
                Say($"{name} is to be varied twice: choose another in one of the rows, or take the row away");
                return null;
            }

            if (Number(row.From) is not { } low || Number(row.To) is not { } high)
            {
                Say($"the range of {name} is two numbers{(row.Unit.Length > 0 ? " of " + row.Unit : string.Empty)}, written with a point, and '{row.From}' to '{row.To}' is not");
                return null;
            }

            also.Add(new SearchedParameter(row.Parameter.Name, low, high));
        }

        return also;
    }

    /// <summary>The search for an edge the boxes describe, or null where they do not describe one.</summary>
    /// <returns>The search; where it is null, <see cref="Status"/> says which box and why.</returns>
    /// <remarks>
    /// Which side counts as inside matters only where the figure stops existing, which is always outside: the side it
    /// is good on is the other one.
    /// </remarks>
    public BoundaryRequest? EdgeRequest()
    {
        if (Range() is not { } range)
        {
            return null;
        }

        if (Number(Threshold) is not { } threshold)
        {
            Say($"the value for {Words.Of(Figure!.Name)} to cross is {NumberOf(Figure.Unit)}, {NotOne(Threshold)}");
            return null;
        }

        return new BoundaryRequest(
            Parameter!.Name, range.From, range.To, Figure!.Name, threshold, Figure.LargerIsBetter || Figure.ForAValue ? "above" : "below");
    }

    /// <summary>The tolerance sweep the boxes describe, or null where they do not describe one.</summary>
    /// <returns>The sweep; where it is null, <see cref="Status"/> says which box and why.</returns>
    public SweepRequest? ToleranceRequest()
    {
        if (Figure is null || Tolerances.Count == 0)
        {
            Say("there is nothing to vary: the model declares no parameter that can be");
            return null;
        }

        var given = new List<ParameterTolerance>();

        foreach (var row in Tolerances.Where(t => !string.IsNullOrWhiteSpace(t.HalfWidth)))
        {
            if (Number(row.HalfWidth) is not { } half || half < 0.0)
            {
                Say($"the tolerance of {Words.Of(row.Parameter.Name)} is {NumberOf(row.Parameter.Unit)}, {NotOne(row.HalfWidth)}");
                return null;
            }

            // Nothing is what it means: this one is held exactly.
            if (half > 0.0)
            {
                given.Add(new ParameterTolerance(row.Parameter.Name, half));
            }
        }

        if (given.Count == 0)
        {
            Say("no parameter has a tolerance yet: type the most it may be off by next to each one that is not held exactly");
            return null;
        }

        if (!int.TryParse(Draws.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var draws) || draws < 2 || draws > StudyCommand.MostScanPoints)
        {
            Say(string.Create(CultureInfo.InvariantCulture, $"how many to build is a whole number from 2 to {StudyCommand.MostScanPoints}, and '{Draws}' is not one"));
            return null;
        }

        return new SweepRequest(given, Figure.Name, draws, Normal: Normal, StartFromSolved: StartFromSolved);
    }

    /// <summary>Whether the boxes describe what is to be done; where they do not, <see cref="Status"/> says why.</summary>
    /// <returns>Whether they do.</returns>
    public bool Described() => Kind switch
    {
        StudyKind.Best => SearchRequest() is not null,
        StudyKind.Edge => EdgeRequest() is not null,
        StudyKind.Tolerances => ToleranceRequest() is not null,
        _ => Request() is not null,
    };

    /// <summary>Does what the panel is asked to, filling in the plot as it goes.</summary>
    /// <param name="post">Runs something on the window's thread.</param>
    /// <param name="stopping">Canceled to stop, which is heard between one evaluation and the next.</param>
    /// <returns>Whether it finished and was stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="post"/> is null.</exception>
    public Task<bool> DoAsync(Action<Action> post, CancellationToken stopping = default) => Kind switch
    {
        StudyKind.Best => SearchAsync(post, stopping),
        StudyKind.Edge => EdgeAsync(post, stopping),
        StudyKind.Tolerances => TolerancesAsync(post, stopping),
        _ => RunAsync(post, stopping),
    };

    private static string NumberOf(string unit) => unit is "1" or "" ? "a number" : $"a number of {unit}";

    // What is said of a box that holds no number: "'' is not one" is no help to somebody who has not come to it yet.
    private static string NotOne(string typed) =>
        string.IsNullOrWhiteSpace(typed) ? "and nothing is typed yet" : $"written with a point, and '{typed.Trim()}' is not one";

    private (double From, double To)? Range()
    {
        if (Parameter is null || Figure is null)
        {
            Say("there is nothing to vary: the model declares no parameter that can be");
            return null;
        }

        if (Number(From) is not { } from)
        {
            Say($"the start of the range is {NumberOf(Parameter.Unit)}, {NotOne(From)}");
            return null;
        }

        if (Number(To) is not { } to)
        {
            Say($"the end of the range is {NumberOf(Parameter.Unit)}, {NotOne(To)}");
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

    /// <summary>Finds where the figure crosses the value in the box, filling in the curve as it goes.</summary>
    /// <param name="post">Runs something on the window's thread.</param>
    /// <param name="stopping">Canceled to stop, which is heard between one try and the next.</param>
    /// <returns>Whether a search finished and was stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="post"/> is null.</exception>
    public Task<bool> EdgeAsync(Action<Action> post, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(post);

        return EdgeRequest() is not { } request
            ? Nothing()
            : FillAsync(
                post,
                "tries at most",
                async reached =>
                {
                    var outcome = await _session.EdgeAsync(
                        request, p => reached(new Going(p.Done, p.AtMost, () => PlotCommand.OfEdge(p.SoFar.StudyPath, p.SoFar))), stopping).ConfigureAwait(true);

                    return (outcome.StudyPath, outcome.Artifacts.Count > 0, () => PlotCommand.OfEdge(outcome.StudyPath, outcome));
                });
    }

    /// <summary>Builds instruments within the tolerances in the boxes, filling in how they are spread as it goes.</summary>
    /// <param name="post">Runs something on the window's thread.</param>
    /// <param name="stopping">Canceled to stop, which is heard between one instrument and the next.</param>
    /// <returns>Whether a sweep finished and was stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="post"/> is null.</exception>
    public Task<bool> TolerancesAsync(Action<Action> post, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(post);

        return ToleranceRequest() is not { } request
            ? Nothing()
            : FillAsync(
                post,
                "instruments",
                async reached =>
                {
                    var outcome = await _session.TolerancesAsync(
                        request,
                        p => reached(new Going(p.Done, p.Of, () => p.SoFar.Drawn.Any(d => d.FigureOfMerit is not null)
                            ? PlotCommand.OfSpread(p.SoFar.StudyPath, p.SoFar)
                            : null)),
                        stopping).ConfigureAwait(true);

                    return (outcome.StudyPath, outcome.Artifacts.Count > 0, () => PlotCommand.OfSpread(outcome.StudyPath, outcome));
                });
    }

    private Task<bool> Nothing()
    {
        Stopped = false;

        return Task.FromResult(false);
    }

    /// <summary>How far a study has got, with the plot of it drawn only if it is shown, and null where there is nothing to draw yet.</summary>
    private sealed record Going(int Done, int AtMost, Func<PlotOutcome?> Plot);

    private async Task<bool> FillAsync(
        Action<Action> post, string counted, Func<Action<Going>, Task<(string StudyPath, bool Kept, Func<PlotOutcome> Plot)>> run)
    {
        Stopped = false;

        // What was on show is another scan's, and left there it would be taken for this one's -
        // by a stop most of all, which says that what is shown is what this one had drawn.
        Plot = null;
        Rows = [];

        Say("working out the model as it stands...");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var running = true;

        Going? newest = null;
        var queued = 0;

        // A map of tens of thousands of cells takes longer to draw than a point takes to finish, and drawn for each it is
        // all the window does. Between two drawings the window has nine times as long as the last one took.
        var drawn = 0L;
        var again = 0L;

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

            var status = string.Create(CultureInfo.InvariantCulture, $"{reached.Done} of {reached.AtMost} {counted}")
                + (reached.Done < reached.AtMost ? ", about " + EstimateCommand.Duration(left) + " to go" : string.Empty);

            if (clock.ElapsedMilliseconds < again)
            {
                Say(status);
            }
            else if (reached.Plot() is { } sofar)
            {
                drawn = clock.ElapsedMilliseconds;
                Take(sofar, status);

                // Posted behind the drawing this asks for, so it is timed with it.
                post(() => again = clock.ElapsedMilliseconds + (9 * (clock.ElapsedMilliseconds - drawn)));
            }
            else
            {
                Say(status);
            }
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

        Rows = plot.Map is { } map ? Cells(plot, map) : plot.Series[0].Mark == PlotMark.Bars ? [.. plot.Notes.Skip(1)] : Lines(plot);

        // What qualifies the answer, in words, once there is one. Those are sentences, and the note is not.
        var said = plot.Notes[0] + (plot.ModelChanged ? " - the model has been edited since" : string.Empty);
        var qualified = plot.QualifiedBy();

        Say(status ?? (qualified.Count == 0 ? said : $"{said}. {string.Join(' ', qualified)}"));
    }

    // Each pair as a line, a row of the map at a time, and one with no value with why.
    private static List<string> Cells(PlotOutcome plot, PlotMap map)
    {
        var why = plot.Gaps.Where(g => g.Y is not null).DistinctBy(g => (g.X, g.Y)).ToDictionary(g => (g.X, g.Y!.Value), g => g.Why);
        var lines = new List<string>();

        for (var k = 0; k < map.Values.Count; k++)
        {
            var (x, y) = (map.X[k % map.X.Count], map.Y[k / map.X.Count]);
            var place = string.Create(CultureInfo.InvariantCulture, $"{x,12:G6}  {y,12:G6}  ");

            // One a scan has not come to yet is not a pair with nothing to say.
            if (map.Values[k] is { } value)
            {
                lines.Add(place + string.Create(CultureInfo.InvariantCulture, $"{value,14:G7}"));
            }
            else if (why.TryGetValue((x, y), out var reason))
            {
                lines.Add(place + Words.Failure(reason));
            }
        }

        return lines;
    }

    // Each point as a line, in the order of the axis, and one with no value with why.
    private static IReadOnlyList<string> Lines(PlotOutcome plot)
    {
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
                    + Words.Failure(why.GetValueOrDefault(curve.X[i], "no value"));
        }

        return [.. at.Values];
    }

    private void Say(string status)
    {
        Status = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string Reason(Exception error) => Words.Refusal(error);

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
