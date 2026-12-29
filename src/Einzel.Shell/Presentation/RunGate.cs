namespace Einzel.Shell.Presentation;

/// <summary>The runs that hold the model for the length of the physics.</summary>
public enum HeavyRun
{
    /// <summary>A watched run filling the viewport as it goes.</summary>
    Watch,

    /// <summary>The results panel running or previewing the model.</summary>
    Results,

    /// <summary>The regime panel walking the model's path.</summary>
    Regime,

    /// <summary>The model worked out as single ions and as a density.</summary>
    Compare,

    /// <summary>The figures worked out on a finer mesh.</summary>
    Mesh,

    /// <summary>The scan panel varying a parameter.</summary>
    Scan,

    /// <summary>The project panel running its tests, or a file being written that has a field to solve.</summary>
    Project,
}

/// <summary>
/// Admits one long run at a time, and stops it when asked.
/// </summary>
/// <remarks>
/// <para>
/// <b>One at a time, because each holds a whole solve.</b> A watch, a full run and a regime
/// walk each build the field and step the transport, and two started side by side hold two
/// sets of working buffers for no picture anybody asked for - on a volume model that is the
/// difference between a run that fits and one that does not. The window used to keep a flag
/// per run and enable each button on its own flag alone, so Watch stayed pressable while the
/// results panel ran and the results stayed pressable while a watch ran.
/// </para>
/// <para>
/// <b>All three can be stopped, and none of them at once.</b> A watch is told where its
/// transport asks whether a frame is wanted, once a step. A full run and a regime walk used
/// to go through command objects that took no token, so this gate offered no Stop for them
/// rather than a button that would appear to work and not; they take one now. But stopping
/// is cooperative in all three - nothing here can interrupt a field solve part way - so what
/// Stop promises differs by run, and <see cref="StoppingStatus"/> says which promise is
/// being kept.
/// </para>
/// <para>
/// Single-threaded by design: begun, stopped and ended on the window's thread, which is what
/// makes plain fields enough.
/// </para>
/// </remarks>
public sealed class RunGate : IDisposable
{
    private CancellationTokenSource? _stopping;
    private bool _disposed;

    /// <summary>Raised when what is running, or whether it can be stopped, changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The run in flight, or null.</summary>
    public HeavyRun? Running { get; private set; }

    /// <summary>Whether a run is in flight.</summary>
    public bool Busy => Running is not null;

    /// <summary>Whether a run is in flight and has not already been asked to stop.</summary>
    public bool CanStop => Running is not null && _stopping is { IsCancellationRequested: false };

    /// <summary>Whether the run in flight has been asked to stop and has not yet ended.</summary>
    public bool StopRequested => Running is not null && _stopping is { IsCancellationRequested: true };

    /// <summary>What the status line should say between Stop and the run ending, or null.</summary>
    /// <remarks>
    /// <para>
    /// <b>Stop is only heard between pieces of work.</b> A watch's transport asks once a step
    /// whether to go on, and the field solve before the first step takes no token at all, so
    /// pressing Stop during the solve changes nothing visible until the solve has finished.
    /// Leaving the line at "solving, then stepping" beside a grayed-out button reads as a
    /// Stop that did nothing; this says what will happen and when, and stays true until the
    /// run ends.
    /// </para>
    /// <para>
    /// <b>Said per run, because the wait differs.</b> A full run is heard where it reports
    /// and between two figures of merit, and one figure can be a field solve and a cloud of
    /// flights; a regime walk is heard at each step of its flight. One sentence for all three
    /// would promise the wrong wait for two of them.
    /// </para>
    /// </remarks>
    public string? StoppingStatus => StopRequested
        ? Running switch
        {
            HeavyRun.Results =>
                "stopping - the run ends where it next reports or between two figures of merit; "
                + "a field solve, a cloud's flight and a figure being measured cannot be "
                + "interrupted part way, so this can take as long as the longest of them does. "
                + "A run that has already finished keeps the result it stored, and a preview "
                + "is one piece of work and finishes",
            HeavyRun.Regime =>
                "stopping - the walk ends at the flight's next step, or when the field solve in "
                + "progress finishes; a solve cannot be interrupted part way, so this can take "
                + "as long as the solve does",
            HeavyRun.Compare =>
                "stopping - the comparison ends after the ion in flight, at the density's next step, or when the field "
                + "solve in progress finishes",
            HeavyRun.Mesh =>
                "stopping - the check ends when the field solve or the figure in progress finishes",
            HeavyRun.Scan =>
                "stopping - the scan ends when the points under way have finished; no more are "
                + "started, and nothing is stored",
            HeavyRun.Project =>
                "stopping - the tests end when the one under way has finished; a file being written is one piece of "
                + "work and finishes",
            _ =>
                "stopping - the run ends when the field solve or the step in progress finishes; "
                + "a solve cannot be interrupted part way, so this can take as long as the solve does",
        }
        : null;

    /// <summary>Starts a run, unless one is already going.</summary>
    /// <param name="run">Which run.</param>
    /// <returns>
    /// A lease to dispose when the run has ended, carrying the token the run should watch; or
    /// null when another run holds the gate, in which case nothing has started.
    /// </returns>
    public RunLease? TryBegin(HeavyRun run)
    {
        if (Busy || _disposed)
        {
            return null;
        }

        Running = run;
        _stopping = new CancellationTokenSource();

        var lease = new RunLease(this, _stopping);

        Changed?.Invoke(this, EventArgs.Empty);

        return lease;
    }

    /// <summary>Asks the run in flight to stop, if it has not been asked already.</summary>
    /// <returns>Whether a stop was delivered.</returns>
    public bool Stop()
    {
        if (!CanStop)
        {
            return false;
        }

        _stopping!.Cancel();
        Changed?.Invoke(this, EventArgs.Empty);

        return true;
    }

    /// <summary>Asks whatever is running to stop, because the window is going away.</summary>
    /// <remarks>
    /// A watch outliving its window would keep stepping a transport nobody can see - hours
    /// of a core on a driven diffusive model - and so would a full run or a regime walk.
    /// Each is told as Stop would tell it, and ends where it next hears; a field solve in
    /// progress is not interrupted, but its worker is a background thread, so it does not
    /// keep the process alive once the window has closed.
    /// </remarks>
    public void Abandon() => _stopping?.Cancel();

    /// <summary>Stops what is running, as <see cref="Abandon"/> does, and admits nothing more.</summary>
    public void Dispose()
    {
        _disposed = true;
        Abandon();
    }

    internal void End(CancellationTokenSource stopping)
    {
        if (!ReferenceEquals(stopping, _stopping))
        {
            return;
        }

        _stopping = null;
        Running = null;
        stopping.Dispose();

        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A run admitted by a <see cref="RunGate"/>, until it is disposed.</summary>
public sealed class RunLease : IDisposable
{
    private readonly RunGate _gate;
    private readonly CancellationTokenSource _stopping;
    private bool _ended;

    internal RunLease(RunGate gate, CancellationTokenSource stopping)
    {
        _gate = gate;
        _stopping = stopping;
        Stopping = stopping.Token;
    }

    /// <summary>Canceled when somebody asks the run to stop.</summary>
    public CancellationToken Stopping { get; }

    /// <summary>Whether the run has ended and the gate been given back.</summary>
    public bool Ended => _ended;

    /// <summary>Ends the run, freeing the gate for the next.</summary>
    public void Dispose()
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        _gate.End(_stopping);
    }
}
