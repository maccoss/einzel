using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>Whether a model's ions start as another model's run recorded them, and which recorded ions there are to start from.</summary>
/// <remarks>Each change is <c>einzel source</c>, journaled as that line and undone like any other.</remarks>
public sealed class RecordedSourceViewModel
{
    private readonly ShellSession _session;

    /// <summary>Shows where the ions of a session's model come from.</summary>
    /// <param name="session">The session.</param>
    public RecordedSourceViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        Refresh();
    }

    /// <summary>What the ions start from, as a sentence, or empty where the model describes its source.</summary>
    public string From { get; private set; } = string.Empty;

    /// <summary>What there is to choose from, or null where nothing is being asked.</summary>
    public IReadOnlyList<RecordedChoice>? Choices { get; private set; }

    /// <summary>What to do where nothing is recorded, or why the last change was not made, or empty.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Reads where the ions come from again.</summary>
    public void Refresh()
    {
        try
        {
            From = SourceCommand.List(_session.Journal.ModelPath).From is { } now ? $"This model starts from {now}." : string.Empty;
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            // The tree above says what is wrong with the document.
            From = string.Empty;
        }
    }

    /// <summary>Asks which recorded ions, of those the project holds.</summary>
    public void Ask()
    {
        Status = string.Empty;

        try
        {
            var there = SourceCommand.List(_session.Journal.ModelPath);

            Choices = there.Choices;
            Status = there.Unread.Count > 0 ? "Not read: " + string.Join("; ", there.Unread)
                : Choices.Count > 0 ? string.Empty
                : "No other model of this project has recorded any ions. Open the model they come from, choose Record ions at a plane "
                    + "under Flight, and press Run; then come back here.";
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            Status = ElectrodeEditor.Why(unread);
        }
    }

    /// <summary>Asks which of the ions in one file.</summary>
    /// <param name="file">A crossings table.</param>
    public void Ask(string file)
    {
        try
        {
            Choices = SourceCommand.In(file);
            Status = Choices.Count > 0 ? string.Empty : "No ion crossed a plane in that run.";
        }
        catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
        {
            Status = $"Not read: {ElectrodeEditor.Why(unread)}.";
        }
    }

    /// <summary>Asks nothing any more.</summary>
    public void Forget() => (Choices, Status) = (null, string.Empty);

    /// <summary>Starts the ions from those chosen.</summary>
    /// <param name="chosen">Which of <see cref="Choices"/>.</param>
    /// <param name="inPlace">Whether to leave them where they were recorded.</param>
    /// <returns>Whether the model changed.</returns>
    public bool Use(int chosen, bool inPlace)
    {
        if (Choices is not { } choices || chosen < 0 || chosen >= choices.Count)
        {
            Status = "Choose which ions first.";
            return false;
        }

        var one = choices[chosen];

        return Do(
            path => SourceCommand.From(path, one.File, one.Plane, one.Way, inPlace),
            path => one.Plane.Contains('"', StringComparison.Ordinal)
                ? null
                : $"einzel source from {path} --file {ShellSession.Quoted(one.File)} --plane {ShellSession.Quoted(one.Plane)} --way {one.Way}"
                    + (inPlace ? " --in-place" : string.Empty));
    }

    /// <summary>Describes the source again.</summary>
    /// <returns>Whether the model changed.</returns>
    public bool Reset() => Do(SourceCommand.Reset, path => $"einzel source reset {path}");

    private bool Do(Func<string, (string Text, SourceEditOutcome Outcome)> change, Func<string, string?> command)
    {
        var why = CommandEdit.Make(
            _session,
            path =>
            {
                var (text, outcome) = change(path);

                return new(text, outcome.Applied ? outcome.Changed[^1] : string.Empty, outcome.Applied, outcome.Errors);
            },
            command);

        if (why.Length > 0)
        {
            Status = why;
            return false;
        }

        Forget();
        Refresh();

        return true;
    }
}
