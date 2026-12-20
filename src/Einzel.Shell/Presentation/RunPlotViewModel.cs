using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>
/// The plots of the open model's stored run: when its ions arrived, and where.
/// </summary>
/// <remarks>
/// Of the run the project has stored, and not of what the results panel last computed, because a
/// preview stores nothing and has no distribution. So a model run last week opens with its peak
/// there to see, and one edited since says the plot is of the model as it was.
/// </remarks>
public sealed class RunPlotViewModel
{
    private readonly ShellSession _session;

    /// <summary>Opens the plots over a session.</summary>
    /// <param name="session">The session, which owns the model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    public RunPlotViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
    }

    /// <summary>The plots there are to choose from, or none.</summary>
    public IReadOnlyList<string> Kinds => Plot?.Available ?? [];

    /// <summary>The plot on show, or null.</summary>
    public PlotOutcome? Plot { get; private set; }

    /// <summary>Why there is none, or empty.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Reads the stored run again.</summary>
    /// <param name="of">Which plot, or null for the one on show, or the first.</param>
    /// <returns>Whether there is one to show.</returns>
    public bool Refresh(string? of = null)
    {
        Status = string.Empty;

        if (_session.StoredResult() is not { } stored)
        {
            Plot = null;

            return false;
        }

        // The kind on show is kept where the run still has it: a run that has just replaced a
        // cloud by one ion has no landing pattern, and asking for one would show nothing.
        foreach (var wanted in new[] { of ?? Plot?.Of, null }.Distinct())
        {
            try
            {
                Plot = PlotCommand.Read(stored, wanted);

                return true;
            }
            catch (Exception refused) when (refused is EinzelException or System.IO.IOException)
            {
                Plot = null;
                Status = refused is EinzelException refusal ? refusal.Error.Constraint : refused.Message;
            }
        }

        return false;
    }
}
