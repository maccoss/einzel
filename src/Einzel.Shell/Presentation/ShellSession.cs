using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>
/// One action a person took in the window, as the command line that would do it.
/// </summary>
/// <param name="Command">The invocation, exactly as it would be typed.</param>
/// <param name="Entry">What the journal recorded, when the action changed the model.</param>
/// <remarks>
/// <para>
/// <b>Amendment 25, which strengthens AGT-2.</b> Every shell action must be expressible
/// as a CLI invocation and journaled as one. That is not a logging convenience: it
/// means a capability with no command spelling <em>cannot be added to the window</em>,
/// and a person's session hands over to an agent in the same vocabulary.
/// </para>
/// <para>
/// The thing to review when the window grows is the in-process path acquiring an argument
/// the command form has no spelling for. That is the moment the amendment is being
/// broken, and it will look like a convenience at the time.
/// </para>
/// </remarks>
public sealed record ShellAction(string Command, JournalEntry? Entry);

/// <summary>What the viewport shows, as a still needs it to draw the same picture.</summary>
/// <param name="Camera">Where it looks from and what fills it.</param>
/// <param name="WidthPx">The picture's width, in pixels.</param>
/// <param name="HeightPx">Its height.</param>
/// <param name="Hidden">The electrodes left out of it.</param>
/// <param name="Cut">The plane it is cut open on, or null.</param>
/// <param name="SeeThrough">Whether the metal is drawn translucent.</param>
/// <param name="ThroughMetal">Whether flights hidden by metal are drawn through it.</param>
/// <param name="IonsAtUs">The instant the ions are drawn at, in microseconds, or null where only their paths are.</param>
/// <param name="ColoredBy">What the flights are colored by.</param>
public sealed record PictureOnScreen(
    StillCamera Camera,
    int WidthPx,
    int HeightPx,
    IReadOnlySet<string> Hidden,
    ViewportCut? Cut,
    bool SeeThrough,
    bool ThroughMetal = false,
    double? IonsAtUs = null,
    FlightColoring ColoredBy = FlightColoring.Energy);

/// <summary>
/// What the window is looking at: one model, one journal, one set of commands.
/// </summary>
/// <remarks>
/// <para>
/// <b>UI-1 is the whole design of this type.</b> The shell owns layout, input, the
/// interactive viewport and the update check; it owns no physics, no validation rules, no
/// file format knowledge and no render output. So this holds a
/// <see cref="SessionJournal"/> and calls command objects, and contains not one line that
/// knows what a model means.
/// </para>
/// <para>
/// <b>The same journal the MCP server writes into</b>, which is what makes a shared
/// session shared rather than two parties with two histories. When the shell hosts the
/// MCP tools in process, an agent's edit and a person's edit land on one stack, and
/// either can reverse the other with both names on the record (MCP-1, GRD-9).
/// </para>
/// <para>
/// Every mutation goes through the journal rather than through the file, so a change made
/// in the window is undoable by the agent connected to it and vice versa. Writing the
/// file directly would be the shortest spelling and would silently make the session
/// one-sided - the seam this project has dropped evidence at five times, in the one place
/// where the evidence is the point.
/// </para>
/// </remarks>
public sealed class ShellSession
{
    private readonly List<ShellAction> _actions = [];

    /// <summary>Opens a model in the window.</summary>
    /// <param name="modelPath">The model to work on.</param>
    /// <param name="person">Who is at the keyboard.</param>
    /// <exception cref="ArgumentNullException"><paramref name="person"/> is null.</exception>
    /// <exception cref="EinzelException">The document does not validate.</exception>
    /// <remarks>
    /// <para>
    /// <b>Opening is recorded as <c>einzel validate</c>.</b> Opening a model changes nothing,
    /// so there is no mutation to journal and no verb called "open" to invent - Amendment 25
    /// asks for the invocation that would reproduce what the window did, and what the window
    /// does on opening is read and check the document. The same line whether the model was
    /// named on the command line or picked from the window's Open dialog, because it is the
    /// same act.
    /// </para>
    /// </remarks>
    public ShellSession(string modelPath, JournalAuthor person)
        : this(modelPath, person, leading: null)
    {
    }

    private ShellSession(string modelPath, JournalAuthor person, string? leading)
    {
        ArgumentNullException.ThrowIfNull(person);

        Journal = new SessionJournal(modelPath);
        Person = person;

        if (leading is not null)
        {
            Record(leading, entry: null);
        }

        Record($"einzel validate {Quoted(Journal.ModelPath)}", entry: null);
    }

    /// <summary>Writes a new model from a shipped template or example, and opens it.</summary>
    /// <param name="destination">Where the model is to be written. Must not exist.</param>
    /// <param name="source">Whether <paramref name="name"/> is a device template or an example.</param>
    /// <param name="name">The template or example, as <c>einzel templates</c> or <c>einzel examples</c> lists it.</param>
    /// <param name="person">Who is at the keyboard.</param>
    /// <returns>A session on the new model, whose first action is the command that wrote it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="person"/> is null.</exception>
    /// <exception cref="EinzelException">
    /// The name is not one the catalog carries, or something is already at the destination -
    /// the command refuses to overwrite a model, and the window says so rather than asking.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Through the same command object <c>einzel new</c> calls</b>, so the window cannot
    /// make a model the command line could not: an example brings its test and its data files
    /// with it here exactly as it does there, and an existing file is refused here exactly as
    /// it is there.
    /// </para>
    /// <para>
    /// <b>Journaled as the real spelling</b> -
    /// <c>einzel new &lt;path&gt; --from-template &lt;name&gt;</c> or <c>--from-example</c> -
    /// and then <c>einzel validate</c>, which is what opening it does. Somebody reading the
    /// session's commands can run them in order and arrive at the same file.
    /// </para>
    /// </remarks>
    public static ShellSession New(
        string destination, ModelSource source, string name, JournalAuthor person)
    {
        return New(destination, source, name, person, static s => s);
    }

    /// <summary>
    /// Writes a new model as <see cref="New(string, ModelSource, string, JournalAuthor)"/> does,
    /// opens it, and hands it to <paramref name="adopt"/> - and if anything after the write
    /// fails, removes exactly the files this call wrote.
    /// </summary>
    /// <typeparam name="T">What adopting produces.</typeparam>
    /// <param name="destination">Where the model is to be written. Must not exist.</param>
    /// <param name="source">Whether <paramref name="name"/> is a device template or an example.</param>
    /// <param name="name">The template or example.</param>
    /// <param name="person">Who is at the keyboard.</param>
    /// <param name="adopt">
    /// What the window does with the new session - for instance, building its model tree. A
    /// throw here is treated as the new model failing to open.
    /// </param>
    /// <returns>What <paramref name="adopt"/> returned.</returns>
    /// <remarks>
    /// <para>
    /// <b>A model that failed to open must not be left behind.</b> The command writes the model,
    /// an example's data files and its test before the session exists, so a failure afterwards
    /// left an orphan that blocked the obvious retry with "already exists" - a refusal about a
    /// file the person never got to see.
    /// </para>
    /// <para>
    /// <b>Only what this call created.</b> The model is refused by the command if it exists, so
    /// it is always new; the test path the command reports is one it found absent; an example's
    /// data file is removed only if it was not there before the call. Nothing that was already
    /// on disk is ever deleted.
    /// </para>
    /// </remarks>
    public static T New<T>(
        string destination, ModelSource source, string name, JournalAuthor person, Func<ShellSession, T> adopt)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(adopt);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var (kind, flag) = source switch
        {
            ModelSource.Template => ("template", "--from-template"),
            ModelSource.Example => ("example", "--from-example"),
            ModelSource.Model => ("model", "--from-model"),
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, "not a model source"),
        };

        var absolute = System.IO.Path.GetFullPath(destination);

        // Data files that did not exist before this call, and so are this call's to remove.
        var directory = System.IO.Path.GetDirectoryName(absolute) ?? absolute;
        var assets = source == ModelSource.Example
            ? ExampleModels.Assets(name).Select(a => System.IO.Path.Combine(directory, a)).Where(p => !System.IO.File.Exists(p)).ToList()
            : [];

        // The command refuses an existing model; that refusal must leave everything as it was.
        var modelExisted = System.IO.File.Exists(absolute);
        NewOutcome? outcome = null;

        try
        {
            outcome = ProjectCommands.New(destination, kind, name);

            return adopt(new ShellSession(
                outcome.Path, person, $"einzel new {Quoted(outcome.Path)} {flag} {Quoted(name)}"));
        }
        catch
        {
            if (!modelExisted)
            {
                RemoveCreated([absolute, .. assets, .. outcome?.Companions ?? [], .. outcome?.TestPath is { } test ? [test] : Array.Empty<string>()]);
            }

            throw;
        }
    }

    /// <summary>Makes a project in an empty folder, and opens the model it starts with.</summary>
    /// <param name="folder">The folder, which is there and has nothing in it.</param>
    /// <param name="person">Who is at the keyboard.</param>
    /// <returns>A session on the model <c>einzel init</c> writes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="person"/> is null.</exception>
    /// <exception cref="EinzelException">There is something in the folder already.</exception>
    /// <remarks>
    /// <b>An empty one, where the command takes any.</b> A folder is picked by pointing, and one place too
    /// high in the dialog is somebody's Documents, which would then have a <c>models</c> and a <c>results</c>
    /// among everything else in it.
    /// </remarks>
    public static ShellSession NewProject(string folder, JournalAuthor person)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var root = System.IO.Path.GetFullPath(folder);

        if (System.IO.Directory.Exists(root) && System.IO.Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = "/folder",
                Constraint = $"a new project needs an empty folder, and there is something in {root} already",
                Suggestion = "make a new folder in the dialog and choose that. To work on a project that is there, open one of its models",
            });
        }

        var made = InitCommand.Execute(root, withGit: false);
        var model = made.Created.First(c => c.EndsWith("reflectron.json", StringComparison.Ordinal));

        return new ShellSession(System.IO.Path.Combine(made.Root, model), person, $"einzel init {Quoted(made.Root)}");
    }

    /// <summary>Deletes files this session's creation wrote, best effort.</summary>
    /// <param name="paths">Files created by this call.</param>
    /// <remarks>
    /// A file that cannot be removed is left: the original failure is the one to report, and a
    /// second exception from tidying up would hide it.
    /// </remarks>
    private static void RemoveCreated(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                // A copy of a read-only file is read-only, and Windows does not delete one.
                System.IO.File.SetAttributes(path, System.IO.FileAttributes.Normal);
                System.IO.File.Delete(path);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The shared, attributed, linear journal (MCP-1).</summary>
    public SessionJournal Journal { get; }

    /// <summary>Who is at the keyboard.</summary>
    public JournalAuthor Person { get; }

    /// <summary>Every action this session has taken, as command lines.</summary>
    public IReadOnlyList<ShellAction> Actions => _actions;

    /// <summary>Validates the model as it stands.</summary>
    /// <returns>What the command object reported.</returns>
    /// <remarks>
    /// The shell does not know what makes a model valid and must not learn: UI-1 puts
    /// validation rules outside it, so this is a call to the same command object the CLI
    /// runs and the MCP server exposes.
    /// </remarks>
    public ValidateOutcome Validate()
    {
        Journal.Reconcile();

        Record($"einzel validate {Quoted(Journal.ModelPath)}", entry: null);

        return RunCommand.Validate(Journal.ModelPath);
    }

    /// <summary>Applies an edit made in the window.</summary>
    /// <param name="description">What the person did, in a phrase.</param>
    /// <param name="content">The document as they want it.</param>
    /// <returns>The action, with the journal entry it produced.</returns>
    /// <remarks>
    /// Through the journal, never through the file. A window that wrote the file itself
    /// would leave the agent connected to it unable to undo what the person just did, and
    /// the person unable to see what the agent did - two parties, two histories, which is
    /// exactly what a shared session is not.
    /// </remarks>
    public ShellAction Edit(string description, string content)
    {
        var entry = Journal.Apply(Person, description, content);

        return Record(Reproducing(entry), entry);
    }

    /// <summary>Applies an edit a command made, journaled as that command.</summary>
    /// <param name="description">What the person did, in a phrase.</param>
    /// <param name="content">The document as the command made it.</param>
    /// <param name="command">The <c>einzel</c> line that makes the same change to the same document.</param>
    /// <returns>The action, with the journal entry it produced.</returns>
    public ShellAction Edit(string description, string content, string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var entry = Journal.Apply(Person, description, content);

        return Record(command, entry);
    }

    /// <summary>Reverses the most recent edit that still stands.</summary>
    /// <returns>The action, with the journal entry it produced.</returns>
    /// <remarks>
    /// Recorded as what the reversal does to the document, which for a parameter edit is the
    /// <c>--set</c> that puts the old value back. There is no <c>einzel undo</c>: the CLI has
    /// no session to undo within, and this was once journaled as though it had.
    /// </remarks>
    public ShellAction Undo()
    {
        var entry = Journal.Undo(Person);

        return Record(Reproducing(entry), entry);
    }

    /// <summary>Puts back the edit undone last, while nothing has been changed since.</summary>
    /// <returns>The action, with the journal entry it produced.</returns>
    public ShellAction Redo()
    {
        var entry = Journal.Redo(Person);

        return Record(Reproducing(entry), entry);
    }

    /// <summary>The command that takes the document from an entry's before to its after.</summary>
    /// <remarks>
    /// Amendment 25: every shell action is journaled as the <c>einzel</c> invocation that
    /// would reproduce it, so the list is something an agent can run. A change that is
    /// parameter values and nothing else is <c>einzel outline --set</c>, each value written so
    /// it reads back to the same double. Anything else - an undo of an agent's rewrite, say -
    /// has no spelling, and the line says so as a comment rather than naming a command that
    /// would do something different.
    /// </remarks>
    private string Reproducing(JournalEntry entry)
    {
        var path = Quoted(Journal.ModelPath);

        var found = OutlineCommand.SetsBetween(entry.Before, entry.After);

        // What put this document in place of that one before does it again, whoever did it.
        if (found is null && _actions.LastOrDefault(a => a.Entry is { } earlier && earlier.Before == entry.Before && earlier.After == entry.After && !a.Command.StartsWith('#')) is { } same)
        {
            return same.Command;
        }

        if (found is null && ParameterCommand.Between(entry.Before, entry.After) is var (action, arguments) && !arguments.Any(a => a.Contains('"', StringComparison.Ordinal)))
        {
            return action switch
            {
                "add" => $"einzel parameter add {path} ",
                "tie" => $"einzel parameter tie {path} ",
                "free" => $"einzel parameter free {path} ",
                _ => $"einzel parameter remove {path} ",
            } + string.Join(' ', arguments.Select(Quoted));
        }

        // The CLI reads --set at its first '=', so a name holding one cannot be addressed;
        // nor can one holding a quote, which a command line has no way to carry here.
        if (found?.Any(s => s.Name.Contains('=', StringComparison.Ordinal) || s.Name.Contains('"', StringComparison.Ordinal)) == true)
        {
            found = null;
        }

        switch (found)
        {
            case null:
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"# entry {entry.Sequence} changed {path} beyond its parameter values; no einzel command reproduces it");

            case []:
                return $"einzel validate {path}";

            case var sets:
                var assignments = string.Join(
                    " --set ",
                    sets.Select(s => Quoted($"{s.Name}={s.Value}")));

                return $"einzel outline {path} --set {assignments}";
        }
    }

    /// <summary>Runs the preview tier over the model as it stands.</summary>
    /// <returns>The action, and the outcome under it.</returns>
    /// <remarks>
    /// AGT-5's cheap loop, which is what a window wants while somebody drags a slider.
    /// GRD-5 marks the result permanently, and the shell must show that mark rather than
    /// tidy it away - a preview number that looks like a run number is the failure the
    /// tier exists to prevent.
    /// </remarks>
    public (ShellAction Action, PreviewOutcome Outcome) Preview()
    {
        Journal.Reconcile();

        var outcome = PreviewCommand.Execute(Journal.ModelPath);

        return (Record($"einzel preview {Quoted(Journal.ModelPath)}", entry: null), outcome);
    }

    /// <summary>
    /// The fields this session has solved, which a redraw reuses when only voltages changed.
    /// </summary>
    public HeldSolves Solves { get; } = new();

    /// <summary>Reads what the interactive viewport should draw.</summary>
    /// <returns>The paths, or none with a reason (RND-8).</returns>
    /// <remarks>
    /// <para>
    /// Recorded as <c>einzel render still</c> rather than invented as a verb of its own.
    /// Amendment 25 requires every shell action to be expressible as a CLI invocation, and a
    /// still draws from this very outcome, so it draws whatever the window does. It was
    /// <c>render section</c>, which flies one ion and refuses the several species the window
    /// draws: the journal then held a line that could not be run.
    /// </para>
    /// <para>
    /// The window flies nothing itself: UI-1 puts physics outside the shell, so this is a
    /// call to the same command object anything else would use.
    /// </para>
    /// </remarks>
    public ViewportOutcome Viewport()
    {
        Journal.Reconcile();

        RecordRedraw();

        return ViewportCommand.Execute(Journal.ModelPath);
    }

    private void RecordRedraw() => Record($"einzel render still {Quoted(Journal.ModelPath)}", entry: null);

    /// <summary>Reads what the viewport should draw, without holding the caller's thread.</summary>
    /// <returns>The paths, or none with a reason (RND-8).</returns>
    /// <remarks>
    /// <para>
    /// <b>Because a redraw runs the transport.</b> That was always true and was always
    /// cheap, until the viewport learned to follow a model's sequence - a timed instrument
    /// steps its whole timeline, which for a mobility analyzer is minutes even truncated to
    /// its first phase. A window that stops answering for a minute is one somebody force
    /// quits.
    /// </para>
    /// <para>
    /// <b>The journal is reconciled on the caller's thread, not the worker's.</b> Only the
    /// command runs in the background, and it is handed the path rather than the journal -
    /// so an edit arriving while a transport is in flight cannot race a reconcile. That is
    /// GRD-9's subject: an unrecorded outside change breaks the undo chain, and doing the
    /// recording from two threads would be a way to produce one.
    /// </para>
    /// </remarks>
    public Task<ViewportOutcome> ViewportAsync()
    {
        Journal.Reconcile();

        RecordRedraw();

        // Captured, so the worker touches nothing the UI thread may be changing.
        var path = Journal.ModelPath;

        // A redraw after a voltage edit adds up fields this session has already solved for
        // the same geometry; only the redraw does, so results and runs always solve.
        return Task.Run(() =>
        {
            var (outcome, field) = Solves.Redraw(path);

            FieldTook = field;

            return outcome;
        });
    }

    /// <summary>How much of the last redraw was its field, read once that redraw is done.</summary>
    public TimeSpan FieldTook { get; private set; }

    /// <summary>Runs the model's transport, handing each frame back as it is drawn.</summary>
    /// <param name="frames">
    /// Told each frame. Called on a background thread, so a caller binding to it marshals.
    /// </param>
    /// <param name="wanted">
    /// Whether a frame is wanted now, given the steps taken and the wall-clock seconds
    /// since the last one. Asked once per step, so it must be cheap.
    /// </param>
    /// <param name="stopping">Watched for a request to give up.</param>
    /// <returns>The bundle the finished run leaves.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="frames"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>Watching is what one does instead of waiting.</b> <see cref="ViewportAsync"/>
    /// stops after the first phase because somebody is staring at a window; this walks the
    /// whole timeline, because the reason to start it is to see what the instrument does to
    /// a packet over all of it. A TIMS elution is twenty minutes, and twenty minutes of
    /// watching is a different proposition from twenty minutes of a frozen window.
    /// </para>
    /// <para>
    /// <b>Cancellation is checked rather than enforced.</b> A density step is not
    /// interruptible part way, so what stopping does is decline to take the next one - the
    /// run then ends where it stands and returns what it has. The alternative, aborting the
    /// thread, would leave the solver's buffers in a state nothing could describe.
    /// </para>
    /// </remarks>
    public Task<ViewportOutcome> WatchAsync(
        Action<ViewportOutcome> frames,
        Func<int, double, bool> wanted,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(wanted);

        return WatchAsync(new Relay(frames, wanted, stopping), stopping);
    }

    /// <summary>Runs the model's transport, telling a progress listener as it goes.</summary>
    /// <param name="progress">
    /// Asked whether a frame is wanted at every step and told each frame drawn. Called on a
    /// background thread, so a caller binding to it marshals.
    /// </param>
    /// <param name="stopping">
    /// Watched for a request to give up: before the run starts, and at every step after.
    /// A stopped watch ends in <see cref="OperationCanceledException"/>.
    /// </param>
    /// <returns>The bundle the finished run leaves.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="progress"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// For a window that decides its own cadence. The cross-platform shell keeps the last
    /// frame that still held a packet, because a run whose ions all arrived ends on an empty
    /// box, and that rule lives in the listener rather than here.
    /// </para>
    /// <para>
    /// <b>Through the session rather than straight to the command</b>, which is the whole
    /// difference: the journal is reconciled first and the action is recorded, so a watch
    /// started in the window is a line somebody can read and run. A window calling
    /// <see cref="ViewportCommand.Watch"/> itself did the same physics and left no record
    /// that it had.
    /// </para>
    /// </remarks>
    public Task<ViewportOutcome> WatchAsync(
        ViewportCommand.IViewportProgress progress,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        Journal.Reconcile();

        // Amendment 25: every shell action is expressible as a command line. This one is
        // `einzel run --progress`, which is the same transport writing a checkpoint instead
        // of a picture - the run is the same run, and what differs is who is told about it.
        Record($"einzel run {Quoted(Journal.ModelPath)} --progress 5", entry: null);

        var path = Journal.ModelPath;
        var listening = new Stoppable(progress, stopping);

        return Task.Run(() => ViewportCommand.Watch(path, listening), stopping);
    }

    /// <summary>Asks the run's own listener, after checking whether anybody still wants the run.</summary>
    /// <remarks>
    /// <para>
    /// <b>The token used to reach only the start.</b> <see cref="Task.Run(Action, CancellationToken)"/>
    /// declines to begin a task whose token is already canceled and does nothing once it has
    /// begun, so a window that passed its token here could stop a watch in the microsecond
    /// before it started and never after. The transport asks its listener once a step whether
    /// a frame is wanted, which is the one place a running watch can be told anything, so that
    /// is where the token is checked.
    /// </para>
    /// <para>
    /// Thrown rather than answered with "no frame", because "no frame" means carry on: the
    /// exception is what ends the run, at a step boundary, with the solver's buffers in a state
    /// that is simply where it stopped.
    /// </para>
    /// </remarks>
    private sealed class Stoppable(
        ViewportCommand.IViewportProgress inner,
        CancellationToken stopping) : ViewportCommand.IViewportProgress
    {
        public bool Wants(int steps, double timeSeconds)
        {
            stopping.ThrowIfCancellationRequested();

            return inner.Wants(steps, timeSeconds);
        }

        public void Reached(ViewportOutcome frame) => inner.Reached(frame);
    }

    /// <summary>Passes frames on, and declines them when nobody is waiting for one.</summary>
    private sealed class Relay(
        Action<ViewportOutcome> frames,
        Func<int, double, bool> wanted,
        CancellationToken stopping) : ViewportCommand.IViewportProgress
    {
        private readonly System.Diagnostics.Stopwatch _clock =
            System.Diagnostics.Stopwatch.StartNew();

        private double _lastAt = double.NegativeInfinity;

        public bool Wants(int steps, double timeSeconds)
        {
            stopping.ThrowIfCancellationRequested();

            return wanted(steps, _clock.Elapsed.TotalSeconds - _lastAt);
        }

        public void Reached(ViewportOutcome frame)
        {
            _lastAt = _clock.Elapsed.TotalSeconds;

            frames(frame);
        }
    }

    /// <summary>Runs the model and reports its figures by §12's accuracy class.</summary>
    /// <param name="preview">
    /// Whether to use the preview tier, which is cheaper, writes nothing, and is
    /// permanently marked (AGT-5, GRD-5).
    /// </param>
    /// <returns>The figures, grouped.</returns>
    /// <remarks>
    /// Recorded as the invocation that produced it, which for a full run writes a manifest
    /// and a result. That is correct rather than a side effect to apologize for: Amendment
    /// 25 requires every shell action to be expressible as a command line, and a view that
    /// computed the same numbers without leaving the record behind would be a capability
    /// the command line does not have.
    /// </remarks>
    public ResultsOutcome Results(bool preview = false)
    {
        var path = StartResults(preview);

        return ResultsCommand.Execute(path, preview);
    }

    /// <summary>
    /// How often, in wall-clock seconds, a run started from the results view reports where it
    /// has got to - which for a run that steps a density is how often it can be stopped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A density run hears a stop where it reports and nowhere else</b>, so this is the
    /// longest a person waits between pressing Stop and such a run ending, give or take the
    /// step in progress. Short enough to feel like an answer; long enough that the checkpoint
    /// each report writes is not most of what the run does.
    /// </para>
    /// <para>
    /// The same run <c>einzel run</c> does - which reports, and writes its checkpoint, every
    /// thirty seconds unless told otherwise - at a cadence suited to somebody watching a
    /// button. The cadence changes no answer: which steps report is set by the wall clock,
    /// and nothing reported reaches the solve.
    /// </para>
    /// </remarks>
    public const double RunReportSeconds = 2.0;

    /// <summary>Runs the model and reports its figures, without holding the caller's thread.</summary>
    /// <param name="preview">Whether to use the preview tier.</param>
    /// <param name="doing">
    /// Told what the run is doing as it does it - solving, stepping, which figure it is
    /// measuring - or null. Called on a background thread, so a caller binding to it marshals.
    /// </param>
    /// <param name="stopping">
    /// Watched for a request to give up. A stopped request ends in
    /// <see cref="ResultsStoppedException"/>, which says whether the run itself had finished.
    /// </param>
    /// <returns>The figures, grouped.</returns>
    /// <remarks>
    /// <para>
    /// A run is the length of the physics - seconds on a cross-section, minutes on a volume -
    /// and a window that ran it on its own thread stopped answering for that long. The journal
    /// is reconciled and the command recorded on the caller's thread, as
    /// <see cref="ViewportAsync"/> does, and only the command runs in the background.
    /// </para>
    /// <para>
    /// <b>The token goes to the command, not to <see cref="Task.Run(Action)"/>.</b> Handed
    /// only to the task it would decide whether the work starts and never be looked at again,
    /// which is the defect a watched run had. The command checks it before it reads anything,
    /// so a request already stopped does no work either way, and what the caller catches is
    /// the command's own exception, which says whether a run was stored.
    /// </para>
    /// <para>
    /// <b>A run that steps a density now reports as it goes</b>, every
    /// <see cref="RunReportSeconds"/>, because its reports are the only places it can be told
    /// to stop. With that comes what <c>einzel run</c> has always written while it works: a
    /// checkpoint beside where the result will go, removed when the run finishes and left
    /// when it does not - by a stop as by a closed window - saying in its own words that the
    /// run did not finish.
    /// </para>
    /// <para>
    /// <b>Stopping is cooperative</b>: heard where the run reports and between figures of
    /// merit, not part way through a field solve, a flight or a figure. See
    /// <see cref="ResultsCommand.Execute"/> for exactly where, and for what a stop leaves on
    /// disk - nothing new, or one finished run, never part of one.
    /// </para>
    /// <para>
    /// Nothing is journaled for the stop, as nothing is for a stopped watch: the line
    /// recorded is the run that was started, which is the command that would repeat it.
    /// </para>
    /// </remarks>
    public Task<ResultsOutcome> ResultsAsync(
        bool preview = false,
        Action<string>? doing = null,
        CancellationToken stopping = default)
    {
        var path = StartResults(preview);
        var progress = new RunProgress(RunReportSeconds, doing);

        return Task.Run(() => ResultsCommand.Execute(path, preview, progress: progress, stopping: stopping));
    }

    private string StartResults(bool preview)
    {
        Journal.Reconcile();

        Record(
            preview
                ? $"einzel preview {Quoted(Journal.ModelPath)}"
                : $"einzel run {Quoted(Journal.ModelPath)}",
            entry: null);

        return Journal.ModelPath;
    }

    /// <summary>Works out what a run would cost, without holding the caller's thread.</summary>
    /// <returns>The estimate, from a short trial of the model on this computer.</returns>
    public Task<EstimateOutcome> EstimateAsync()
    {
        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record($"einzel estimate {Quoted(path)}", entry: null);

        return Task.Run(() => EstimateCommand.Execute(path));
    }

    /// <summary>Solves the model's field and asks how it went, without holding the caller's thread.</summary>
    /// <returns>What each solve reported.</returns>
    public Task<SolveOutcome> SolveAsync()
    {
        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record($"einzel solve {Quoted(path)}", entry: null);

        return Task.Run(() => SolveCommand.Execute(path));
    }

    /// <summary>Works the model out as single ions and as a density, without holding the caller's thread.</summary>
    /// <param name="ions">How many ions to fly.</param>
    /// <param name="doing">Told what is being done as it is done, on a background thread, or null.</param>
    /// <param name="stopping">Heard between flights and at every step of the density.</param>
    /// <returns>What the two said.</returns>
    public Task<ComparisonOutcome> CompareAsync(
        int ions, Action<string>? doing = null, CancellationToken stopping = default)
    {
        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record($"einzel compare {Quoted(path)} --ions {ions.ToString(CultureInfo.InvariantCulture)}", entry: null);

        return Task.Run(() => ModeComparison.Execute(path, ions, doing, stopping));
    }

    /// <summary>What the model as it stands can be scanned over.</summary>
    /// <returns>The choices, each parameter with a range to start from.</returns>
    /// <remarks>Recorded as <c>einzel outline</c>, whose listing the choices are made from.</remarks>
    public ScanChoices ScanChoices()
    {
        Journal.Reconcile();

        Record($"einzel outline {Quoted(Journal.ModelPath)}", entry: null);

        return StudyCommand.Choices(Journal.ModelPath);
    }

    /// <summary>Varies one parameter over a range, without holding the caller's thread.</summary>
    /// <param name="request">What to vary, over what, and what to read.</param>
    /// <param name="reached">Told how far it has got as each point finishes, on a background thread.</param>
    /// <param name="stopping">Watched between points for a request to give up.</param>
    /// <returns>The scan.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <remarks>
    /// The command written down has every number in it, so the scan can be made again from the
    /// line alone. The study file it writes goes in the project, as the command's does.
    /// </remarks>
    public Task<ScanOutcome> ScanAsync(
        ScanRequest request, Action<ScanProgress>? reached = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Journal.Reconcile();

        Record(
            string.Create(
                CultureInfo.InvariantCulture,
                $"einzel scan {Quoted(Journal.ModelPath)} --parameter {Quoted(request.Parameter)} --from {request.From:R} --to {request.To:R} --points {request.Points} --figure {request.FigureOfMerit}")
                + (request.Also is { } also ? " --also " + Quoted(string.Create(CultureInfo.InvariantCulture, $"{also.Parameter}={also.From:R}:{also.To:R}")) : string.Empty)
                + (request.Logarithmic ? " --log" : string.Empty)
                + (request.Ions is { } ions ? string.Create(CultureInfo.InvariantCulture, $" --ions {ions}") : string.Empty),
            entry: null);

        var path = Journal.ModelPath;

        return Task.Run(() => StudyCommand.Scan(
            path, request, PlotCommand.ProjectOf(path), dryRun: false, reached, stopping));
    }

    /// <summary>Finds where a figure crosses a value, without holding the caller's thread.</summary>
    /// <param name="request">What to vary, over what, and which value of what.</param>
    /// <param name="reached">Told each time a place has been tried, on a background thread.</param>
    /// <param name="stopping">Watched between places for a request to give up.</param>
    /// <returns>The search.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public Task<BoundaryOutcome> EdgeAsync(
        BoundaryRequest request, Action<BoundaryProgress>? reached = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Journal.Reconcile();

        Record(
            string.Create(
                CultureInfo.InvariantCulture,
                $"einzel boundary {Quoted(Journal.ModelPath)} --parameter {Quoted(request.Parameter)} --from {request.From:R} --to {request.To:R} --figure {request.FigureOfMerit} --threshold {request.Threshold:R} --inside {request.Inside}")
                + (request.Ions is { } ions ? string.Create(CultureInfo.InvariantCulture, $" --ions {ions}") : string.Empty),
            entry: null);

        var path = Journal.ModelPath;

        return Task.Run(() => StudyCommand.Boundary(
            path, request, PlotCommand.ProjectOf(path), dryRun: false, reached, stopping));
    }

    /// <summary>Builds instruments within tolerances, without holding the caller's thread.</summary>
    /// <param name="request">What each parameter may be off by, and what to read.</param>
    /// <param name="reached">Told each time an instrument has been flown, on a background thread.</param>
    /// <param name="stopping">Watched between instruments for a request to give up.</param>
    /// <returns>The sweep.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public Task<SweepOutcome> TolerancesAsync(
        SweepRequest request, Action<SweepProgress>? reached = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Journal.Reconcile();

        Record(
            string.Create(
                CultureInfo.InvariantCulture,
                $"einzel sweep {Quoted(Journal.ModelPath)} --figure {request.FigureOfMerit} --draws {request.Draws} --seed {request.Seed}")
                + string.Concat(request.Tolerances.Select(t => " --tolerance " + Quoted(string.Create(CultureInfo.InvariantCulture, $"{t.Parameter}={t.HalfWidth:R}"))))
                + (request.Normal ? " --normal" : string.Empty)
                + (request.Ions is { } ions ? string.Create(CultureInfo.InvariantCulture, $" --ions {ions}") : string.Empty),
            entry: null);

        var path = Journal.ModelPath;

        return Task.Run(() => StudyCommand.Sweep(
            path, request, PlotCommand.ProjectOf(path), dryRun: false, reached, stopping));
    }

    /// <summary>Looks for the best value of one parameter or several, without holding the caller's thread.</summary>
    /// <param name="request">What to vary, over what, and what to make best.</param>
    /// <param name="reached">Told each time a place has been tried, on a background thread.</param>
    /// <param name="stopping">Watched between places for a request to give up.</param>
    /// <returns>The search.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public Task<OptimizeOutcome> SearchAsync(
        OptimizeRequest request, Action<SearchProgress>? reached = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Journal.Reconcile();

        Record(
            string.Create(
                CultureInfo.InvariantCulture,
                $"einzel optimize {Quoted(Journal.ModelPath)} --parameter {Quoted(request.Parameter)} --from {request.From:R} --to {request.To:R} --figure {request.FigureOfMerit} --look {request.Look} --tries {request.Tries}")
                + string.Concat(request.Also.Select(a => " --also " + Quoted(string.Create(CultureInfo.InvariantCulture, $"{a.Parameter}={a.From:R}:{a.To:R}"))))
                + (request.Sense is { } sense ? $" --sense {sense}" : string.Empty)
                + (request.Target is { } target ? string.Create(CultureInfo.InvariantCulture, $" --target {target:R}") : string.Empty)
                + (request.Ions is { } ions ? string.Create(CultureInfo.InvariantCulture, $" --ions {ions}") : string.Empty),
            entry: null);

        var path = Journal.ModelPath;

        return Task.Run(() => StudyCommand.Optimize(
            path, request, PlotCommand.ProjectOf(path), dryRun: false, reached, stopping));
    }

    /// <summary>The scans and searches of this model the project has stored, newest first.</summary>
    /// <returns>Their paths.</returns>
    public IReadOnlyList<string> StoredScans() =>
        PlotCommand.ScansOf(Journal.ModelPath, PlotCommand.ProjectOf(Journal.ModelPath));

    /// <summary>The stored result of this model's last run, or null where there is none.</summary>
    /// <returns>Its path, or null.</returns>
    public string? StoredResult()
    {
        var path = PlotCommand.ResultOf(Journal.ModelPath, PlotCommand.ProjectOf(Journal.ModelPath));

        return System.IO.File.Exists(path) ? path : null;
    }

    /// <summary>Writes a plot to a file, as <c>einzel render plot</c> does.</summary>
    /// <param name="plot">The plot.</param>
    /// <param name="destination">Where, ending in <c>.svg</c> or <c>.pdf</c>.</param>
    /// <returns>What was written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plot"/> is null.</exception>
    /// <remarks>
    /// Looking at a plot is not written down: it reads a file the window already lists and leaves
    /// nothing behind, and a line for each one glanced at would bury those that did something.
    /// </remarks>
    public PlotOutcome SavePlot(PlotOutcome plot, string destination)
    {
        ArgumentNullException.ThrowIfNull(plot);

        var written = PlotCommand.Save(plot, PlotCommand.ProjectOf(Journal.ModelPath), destination);

        Record($"einzel render plot {Quoted(plot.SourcePath)} --of {plot.Of} --out {Quoted(destination)}", entry: null);

        return written;
    }

    /// <summary>Writes the graph of the field along a line to a file, as <c>einzel probe --out</c> does.</summary>
    /// <param name="request">The line.</param>
    /// <param name="of">One of <see cref="ProbeLine.Kinds"/>.</param>
    /// <param name="destination">Where, ending in <c>.svg</c> or <c>.pdf</c>.</param>
    /// <returns>Where it was written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <remarks>Drawn from the model on disk by the line the journal keeps, in the background, as a saved picture is.</remarks>
    public Task<string> SaveLineAsync(ProbeRequest request, string of, string destination)
    {
        ArgumentNullException.ThrowIfNull(request);

        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record(LineViewModel.Command(Quoted(path), request, of, Quoted(destination)), entry: null);

        return Task.Run(() => PlotCommand.Save(
            ProbeLine.Graph(ProbeCommand.Execute(path, request), of), PlotCommand.ProjectOf(path), destination).Artifacts[0]);
    }

    /// <summary>Writes the picture on the screen to a PNG, as <c>einzel render still</c> does.</summary>
    /// <param name="picture">What is on the screen: the camera, the size, and what is hidden, cut and seen through.</param>
    /// <param name="destination">Where, ending in <c>.png</c>.</param>
    /// <returns>Where it was written.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>Recorded as the command that draws it again</b>, with the camera spelled out: a view turned
    /// and zoomed by hand had no command line until a still could take a camera, so this is the
    /// first time looking at the instrument from where a person put it is something an agent can do
    /// too (Amendment 25).
    /// </para>
    /// <para>
    /// The still is drawn by the command layer from the model on disk, as the window's picture is,
    /// so it is the same picture. What it does not carry is the box round an electrode clicked:
    /// that marks a question asked of the window, not something about the instrument.
    /// </para>
    /// <para>
    /// In the background, as a redraw is, with the journal reconciled and the command recorded on the
    /// caller's thread. Not from the fields this session holds for its redraws: the PNG is to be the
    /// one its journal line draws, to the byte, and a reused field is not.
    /// </para>
    /// </remarks>
    public Task<string> SavePictureAsync(PictureOnScreen picture, string destination) => DrawAsync(picture, destination, film: null);

    /// <summary>Films the ions of the picture on the screen, as <c>einzel render film</c> does.</summary>
    /// <param name="picture">What is on the screen. The instant it is at is not part of it: a film is of all of them.</param>
    /// <param name="speed">How many times the ordinary speed.</param>
    /// <param name="destination">Where, ending in <c>.gif</c>.</param>
    /// <returns>Where it was written.</returns>
    /// <remarks>
    /// In the shape the window has and no wider than <see cref="WidestFilm"/>, since a film is a picture for
    /// every twentieth of a second and is usually sent to somebody.
    /// </remarks>
    public Task<string> SaveFilmAsync(PictureOnScreen picture, double speed, string destination)
    {
        ArgumentNullException.ThrowIfNull(picture);

        var smaller = Math.Min(1.0, (double)WidestFilm / Math.Max(picture.WidthPx, picture.HeightPx));

        return DrawAsync(
            picture with
            {
                IonsAtUs = null,
                WidthPx = Math.Max(16, (int)Math.Round(picture.WidthPx * smaller)),
                HeightPx = Math.Max(16, (int)Math.Round(picture.HeightPx * smaller)),
            },
            destination,
            new FilmRequest(speed));
    }

    /// <summary>The longer side of a film saved from the window, in pixels, at most.</summary>
    public const int WidestFilm = 960;

    private Task<string> DrawAsync(PictureOnScreen picture, string destination, FilmRequest? film)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        Journal.Reconcile();

        var hidden = picture.Hidden.Order(StringComparer.Ordinal).ToList();
        var keeps = picture.Cut is { } kept ? (kept.KeepsPositive ? "positive" : "negative") : null;
        var lines = picture.Cut is { } faced ? (faced.LinesOnPositive ? "positive" : "negative") : null;
        var path = Journal.ModelPath;

        var size = string.Create(CultureInfo.InvariantCulture, $" --camera {picture.Camera.Spelling} --width-px {picture.WidthPx} --height-px {picture.HeightPx}");

        Record((film is null ? $"einzel render still {Quoted(Journal.ModelPath)}" : $"einzel render film {Quoted(Journal.ModelPath)}")
            + size
            + (picture.SeeThrough ? " --see-through" : string.Empty)
            + (picture.ThroughMetal ? " --through-metal" : string.Empty)
            + (picture.ColoredBy == FlightColoring.Energy ? string.Empty : " --color-ions " + FlightColors.Spelling(picture.ColoredBy))
            + (picture.IonsAtUs is { } at ? string.Create(CultureInfo.InvariantCulture, $" --ions-at-us {at:R}") : string.Empty)
            + string.Concat(hidden.Select(name => " --hide " + Quoted(name)))
            + (picture.Cut is { } cut
                ? string.Create(CultureInfo.InvariantCulture, $" --cut {cut.Plane} --offset-mm {cut.OffsetMm:R} --cut-keeps {keeps} --cut-lines {lines}")
                    + (cut.Tilt.None ? string.Empty : " --cut-tilt " + cut.Tilt.Spelling)
                    + (cut.ByStrength ? " --cut-color field" : string.Empty)
                : string.Empty)
            + (film is { } played ? string.Create(CultureInfo.InvariantCulture, $" --speed {played.Speed:R}") : string.Empty)
            + " --out " + Quoted(destination),
            entry: null);

        // Solved afresh rather than from the fields this session holds: a field added up from held
        // ones is within the solve's tolerance of a fresh one and not the same bits, and says so on
        // the picture, so a saved PNG would then differ from the one its own journal line draws.
        return Task.Run(() =>
        {
            return StillCommand.Execute(
                path,
                PlotCommand.ProjectOf(path),
                width: picture.WidthPx,
                height: picture.HeightPx,
                seeThrough: picture.SeeThrough,
                outputPath: destination,
                hide: hidden,
                cut: picture.Cut?.Plane,
                cutOffsetMm: picture.Cut?.OffsetMm,
                camera: picture.Camera,
                cutKeepsPositive: picture.Cut?.KeepsPositive,
                cutByStrength: picture.Cut?.ByStrength ?? false,
                cutLinesPositive: picture.Cut?.LinesOnPositive,
                cutTilt: picture.Cut?.Tilt ?? default,
                throughMetal: picture.ThroughMetal,
                ionsAtUs: picture.IonsAtUs,
                film: film,
                coloredBy: picture.ColoredBy).Artifact;
        });
    }

    /// <summary>Draws a section of the instrument as line work, as <c>einzel render section</c> does.</summary>
    /// <param name="cut">The plane the picture is cut on, or null for the model's own.</param>
    /// <param name="destination">Where, ending in <c>.svg</c> or <c>.pdf</c>.</param>
    /// <returns>What was drawn, with whatever qualifies it.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The plane is tilted, or the command refuses it.</exception>
    public Task<RenderOutcome> SaveSectionAsync(ViewportCut? cut, string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        if (cut is { Tilt.None: false })
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = "/plane",
                Constraint = "a drawing is made on a plane square to the axes, and the cut in the picture is tilted",
                Suggestion = "set the cut's tilt to zero, or save the picture instead",
            });
        }

        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record($"einzel render section {Quoted(path)}"
            + (cut is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" --plane {cut.Plane} --offset-mm {cut.OffsetMm:R}"))
            + (RenderCommand.IsPdf(destination) ? " --format pdf" : string.Empty)
            + " --out " + Quoted(destination),
            entry: null);

        return Task.Run(() => RenderCommand.SectionTo(
            path, PlotCommand.ProjectOf(path), destination, cut?.Plane, cut?.OffsetMm ?? 0.0));
    }

    /// <summary>Writes the instrument for another program to read, as <c>einzel export</c> does.</summary>
    /// <param name="field">Whether it is the field on a grid, for ParaView; otherwise the electrodes' surfaces.</param>
    /// <param name="destination">Where, ending in <c>.vti</c> for the field and <c>.obj</c> for the surfaces.</param>
    /// <returns>What was written.</returns>
    public Task<ExportOutcome> ExportAsync(bool field, string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record(
            field
                ? $"einzel export {Quoted(path)} --composite --out {Quoted(destination)}"
                : $"einzel export {Quoted(path)} --mesh --out {Quoted(destination)}",
            entry: null);

        return Task.Run(() => field
            ? ExportCommand.Composite(path, PlotCommand.ProjectOf(path), outputPath: destination)
            : ExportCommand.Mesh(path, PlotCommand.ProjectOf(path), outputPath: destination));
    }

    /// <summary>Runs the project's tests, as <c>einzel test</c> does.</summary>
    /// <param name="reached">Told which test it is on, how many are done and of how many, from the run's thread.</param>
    /// <param name="stopping">Heard between tests.</param>
    /// <returns>Every test and what came of it.</returns>
    public Task<TestOutcome> TestAsync(Action<string, int, int>? reached, CancellationToken stopping)
    {
        var root = PlotCommand.ProjectOf(Journal.ModelPath).Root;

        Record($"einzel test {Quoted(root)}", entry: null);

        return Task.Run(() => TestCommand.Execute(root, reached, stopping), stopping);
    }

    /// <summary>Writes a test of one of the model's figures into its project, as <c>einzel expect</c> does.</summary>
    /// <param name="figure">The figure.</param>
    /// <param name="value">What it should be in the figure's unit, or null for what the model gives now.</param>
    /// <param name="tolerance">How far off it may be, as a fraction.</param>
    /// <returns>The test, and whether it holds.</returns>
    public Task<ExpectOutcome> ExpectAsync(string figure, double? value, double tolerance)
    {
        Journal.Reconcile();

        var path = Journal.ModelPath;

        Record(
            $"einzel expect {Quoted(path)} --figure {figure}"
                + (value is { } given ? string.Create(CultureInfo.InvariantCulture, $" --value {given:R}") : string.Empty)
                + string.Create(CultureInfo.InvariantCulture, $" --tolerance {tolerance:R}"),
            entry: null);

        return Task.Run(() => ExpectCommand.Execute(path, figure, value, tolerance, PlotCommand.ProjectOf(path)));
    }

    /// <summary>Takes away the test of a figure, as <c>einzel expect --remove</c> does.</summary>
    /// <param name="figure">The figure.</param>
    /// <returns>Which file went.</returns>
    public Task<ExpectOutcome> ForgetExpectedAsync(string figure)
    {
        var path = Journal.ModelPath;

        Record($"einzel expect {Quoted(path)} --figure {figure} --remove", entry: null);

        return Task.Run(() => ExpectCommand.Remove(path, figure, PlotCommand.ProjectOf(path)));
    }

    /// <summary>What the project's tests expect of this model, by figure.</summary>
    /// <returns>Those written from a figure; one written by hand is on the Project tab only.</returns>
    public IReadOnlyDictionary<string, ExpectationDocument> Expected() =>
        ExpectCommand.Of(Journal.ModelPath, PlotCommand.ProjectOf(Journal.ModelPath));

    /// <summary>Asks whether each stored result is still the answer, as <c>einzel verify</c> does.</summary>
    /// <returns>Every stored result and what has moved under it.</returns>
    public Task<VerifyOutcome> VerifyAsync()
    {
        var root = PlotCommand.ProjectOf(Journal.ModelPath).Root;

        Record($"einzel verify {Quoted(root)}", entry: null);

        return Task.Run(() => VerifyCommand.Execute(root));
    }

    /// <summary>Asks whether this computer has what Einzel uses, trying the graphics card, as <c>einzel doctor</c> does.</summary>
    /// <returns>Every check, and those of the project where the model is in one.</returns>
    public Task<DoctorOutcome> DoctorAsync()
    {
        // A model on its own is not a project with something missing.
        var root = PlotCommand.ProjectOf(Journal.ModelPath).Root;
        var project = Directory.Exists(System.IO.Path.Combine(root, "models"));

        Record("einzel doctor --check-card" + (project ? $" --project {Quoted(root)}" : string.Empty), entry: null);

        return Task.Run(() => ProjectCommands.Doctor(project ? root : null, checkCard: true));
    }

    /// <summary>Writes the page that says what has been run, as <c>einzel report</c> does.</summary>
    /// <returns>Where it is.</returns>
    public Task<string> ReportAsync()
    {
        var root = PlotCommand.ProjectOf(Journal.ModelPath).Root;

        Record($"einzel report {Quoted(root)}", entry: null);

        return Task.Run(() =>
        {
            var report = ReportCommand.Execute(root);
            var path = ReportCommand.UsualPath(report);

            ArtifactFiles.WriteText(null, path, ReportCommand.Page(report));

            return path;
        });
    }

    /// <summary>Draws the potential on a plane as height above it, as <c>einzel render surface</c> does.</summary>
    /// <param name="request">The plane, the offset, what the height is and whether it is a cycle mean.</param>
    /// <param name="view">One of <see cref="SurfaceCommand.Views"/>.</param>
    /// <param name="width">The picture's width, in pixels, 16 to 8192.</param>
    /// <param name="height">Its height.</param>
    /// <param name="camera">The angles to look from, where the surface was turned by hand; null for <paramref name="view"/>.</param>
    /// <param name="held">
    /// The surface already taken, or null. Drawn again where the model, every file it reads and the
    /// request are the ones it was taken from; otherwise the field is solved afresh.
    /// </param>
    /// <param name="ions">Whether to fly the model's ions and draw them running over it.</param>
    /// <param name="coloredBy">What they are colored by; null for black.</param>
    /// <returns>
    /// What was drawn, its PNG where the command writes one by default, the project's figures; and the
    /// surface itself, to be drawn from other angles.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <remarks>
    /// Recorded as the command line that draws it, with no <c>--out</c>, because the picture is
    /// written where that line writes it: running the line again writes the same file. The journal
    /// is reconciled and the line recorded on the caller's thread, and the field is solved in the
    /// background.
    /// </remarks>
    public Task<(SurfaceOutcome Drawn, SurfacePicture Picture)> SurfaceAsync(
        SurfaceRequest request, string view, int width, int height, SurfaceCamera? camera = null, SurfacePicture? held = null, bool ions = false, FlightColoring? coloredBy = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        Journal.Reconcile();

        Record(SurfaceViewModel.Command(Quoted(Journal.ModelPath), request, view, width, height, camera, ions, coloredBy), entry: null);

        var path = Journal.ModelPath;

        return Task.Run(() => SurfaceCommand.Take(
            path, PlotCommand.ProjectOf(path), request, view, width, height, camera: camera, picture: held, ions: ions, coloredBy: coloredBy));
    }

    /// <summary>What the status line says once a picture is saved.</summary>
    /// <param name="written">Where it went.</param>
    /// <param name="watchedFrame">Whether the viewport was showing a frame of a watched run.</param>
    /// <returns>The line.</returns>
    /// <remarks>
    /// <b>A watched frame is not what was saved, and the line says so.</b> The still is drawn from
    /// the model by the command its journal line names, which draws the model's own instant; the
    /// packet of somebody's run part way along has no spelling there. Saying it beats a file that
    /// quietly shows another packet from the one on the screen.
    /// </remarks>
    public static string SavedPictureSaid(string written, bool watchedFrame) =>
        watchedFrame
            ? "saved " + written + " - drawn from the model as a still draws it: the packet is the model's own instant, not the watched frame on the screen"
            : "saved " + written;

    /// <summary>Reads REG-2's dimensionless numbers along the model's own path.</summary>
    /// <returns>The profile, and where the selected description does not hold.</returns>
    /// <remarks>
    /// Recorded as <c>einzel run</c>, because that is the invocation whose output carries
    /// the same numbers - a run reports them at the worst point in the gas, and this
    /// reports them where the ion actually goes. The window computes none of it: UI-1 puts
    /// physics outside the shell, and a viewport or an inspector deciding for itself where
    /// a regime boundary lies would be a second copy of spec figure 4.
    /// </remarks>
    public RegimeProfile Regime()
    {
        var path = StartRegime();

        return RegimeCommand.Execute(path);
    }

    /// <summary>Reads REG-2's numbers along the path, without holding the caller's thread.</summary>
    /// <param name="doing">
    /// Told what the walk is doing as it does it - solving, flying - or null. Called on a
    /// background thread, so a caller binding to it marshals.
    /// </param>
    /// <param name="stopping">
    /// Watched for a request to give up. A stopped walk ends in
    /// <see cref="OperationCanceledException"/> and leaves nothing behind.
    /// </param>
    /// <returns>The profile.</returns>
    /// <remarks>
    /// It flies the model, so it is the length of a run; see <see cref="ResultsAsync"/>, and
    /// for why the token goes to the command rather than to the task. A stop is heard once
    /// the field is solved and at every step of the flight; a walk writes nothing, so nothing
    /// is left behind.
    /// </remarks>
    public Task<RegimeProfile> RegimeAsync(
        Action<string>? doing = null,
        CancellationToken stopping = default)
    {
        var path = StartRegime();

        return Task.Run(() => RegimeCommand.Execute(path, announce: doing, stopping: stopping));
    }

    private string StartRegime()
    {
        Journal.Reconcile();

        Record($"einzel run {Quoted(Journal.ModelPath)}", entry: null);

        return Journal.ModelPath;
    }

    /// <summary>Reads the model's declared timeline.</summary>
    /// <returns>The phases, with what each holds.</returns>
    /// <remarks>
    /// Recorded as <c>einzel phase list</c>. What each electrode comes to in a phase is worked out
    /// from the compiled model, so a malformed phase is a validation error rather than something this
    /// view discovers.
    /// </remarks>
    public SequenceOutcome Sequence()
    {
        Journal.Reconcile();

        Record($"einzel phase list {Quoted(Journal.ModelPath)}", entry: null);

        return SequenceCommand.Execute(Journal.ModelPath);
    }

    /// <summary>Reads the project the open model belongs to.</summary>
    /// <returns>Its models, studies and figures, with the state of each.</returns>
    /// <remarks>
    /// <para>
    /// Recorded as <c>einzel project</c> (Amendment 25). The open model is one row of it,
    /// which is the point of the view: a person editing one model wants to know what else
    /// is here and whether any of it has been left behind by the edit.
    /// </para>
    /// <para>
    /// The root is found by walking up from the model, so a model kept outside any project
    /// falls back to its own directory rather than to whatever the shell happened to be
    /// launched from - the same rule <c>InferProjectRoot</c> was corrected to follow after
    /// a study wrote its results into an unrelated tree.
    /// </para>
    /// </remarks>
    public ProjectOutcome Project()
    {
        Journal.Reconcile();

        var outcome = ProjectCommand.ForModel(Journal.ModelPath);

        Record($"einzel project {Quoted(outcome.Root)}", entry: null);

        return outcome;
    }

    /// <summary>The extensions this project carries, and what the sandbox does not enforce.</summary>
    /// <returns>
    /// The listing, or null when the model does not sit inside a project - there is nowhere
    /// for an extension to live then, which is a different thing from having none.
    /// </returns>
    /// <remarks>
    /// LIC-2 asks that extensions carry their own licenses and that the manager surface
    /// them. The engine half was built with the manifest's <c>license</c> field; this is
    /// the half that shows it to somebody deciding whether to install one.
    /// </remarks>
    public ExtensionListOutcome? Extensions()
    {
        var layout = Einzel.Project.ProjectLayout.Find(Journal.ModelPath);

        if (layout is null)
        {
            return null;
        }

        var outcome = ExtensionCommand.List(layout);

        Record($"einzel ext list --project {Quoted(layout.Root)}", entry: null);

        return outcome;
    }

    /// <summary>Makes an extension that gives a study a number, as <c>einzel ext register</c> does.</summary>
    /// <param name="name">What to call it.</param>
    /// <returns>The files made.</returns>
    /// <exception cref="Einzel.Core.Errors.EinzelException">The model is in no project, the name cannot be one, or it is taken.</exception>
    public IReadOnlyList<string> NewExtension(string name)
    {
        var layout = ProjectForExtensions();
        var path = Journal.ModelPath;

        // It starts from a figure this model has. One with a mistake in it is no reason to refuse to make one.
        if (OutlineCommand.Execute(path).Valid)
        {
            var fitting = ExtensionCommand.Register(layout, name, modelPath: path);

            Record($"einzel ext register {Quoted(name)} --from-model {Quoted(path)} --project {Quoted(layout.Root)}", entry: null);

            return fitting;
        }

        var made = ExtensionCommand.Register(layout, name);

        Record($"einzel ext register {Quoted(name)} --project {Quoted(layout.Root)}", entry: null);

        return made;
    }

    /// <summary>Tries an extension on this model, as <c>einzel ext test</c> does.</summary>
    /// <param name="name">The extension.</param>
    /// <returns>What it answered.</returns>
    public Task<ExtensionTestOutcome> TryExtensionAsync(string name)
    {
        Journal.Reconcile();

        var layout = ProjectForExtensions();
        var path = Journal.ModelPath;

        Record($"einzel ext test {Quoted(name)} --from-model {Quoted(path)} --project {Quoted(layout.Root)}", entry: null);

        return Task.Run(() => ExtensionCommand.TestOnModel(layout, name, path));
    }

    /// <summary>Where the project keeps its extensions.</summary>
    /// <param name="directory">An extension's folder as it is listed, in the project.</param>
    /// <returns>The folder.</returns>
    public string ExtensionFolder(string directory) => System.IO.Path.Combine(ProjectForExtensions().Root, directory);

    private Einzel.Project.ProjectLayout ProjectForExtensions() =>
        Einzel.Project.ProjectLayout.Find(Journal.ModelPath)
        ?? throw new Einzel.Core.Errors.EinzelException(new Einzel.Core.Errors.EinzelError
        {
            Code = Einzel.Core.Errors.ErrorCodes.SchemaInvalid,
            Path = "/",
            Constraint = "this model is not in a project, and an extension belongs to one",
            Suggestion = "make a project with New..., and save a copy of the model in its models folder",
        });

    private ShellAction Record(string command, JournalEntry? entry)
    {
        var action = new ShellAction(command, entry);

        _actions.Add(action);

        return action;
    }

    /// <summary>A path as a command line would carry it.</summary>
    /// <remarks>
    /// Quoted only where it needs to be, because the point of writing the command down is
    /// that somebody can run it - and a path wrapped in quotes it does not need is one
    /// more thing between them and doing so.
    /// </remarks>
    internal static string Quoted(string path) =>
        path.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or ':' or '/' or '\\' or '=' or '+') && path.Length > 0 ? path : $"\"{path}\"";
}
