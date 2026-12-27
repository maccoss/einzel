using System.Collections.ObjectModel;
using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>One thing wrong with the text, as the tab lists it.</summary>
/// <param name="Where">Its line, or nothing where the text has no such place.</param>
/// <param name="Says">What is wrong, and what to do about it.</param>
/// <param name="Place">Where to put the cursor.</param>
public sealed record TextNote(string Where, string Says, TextPlace? Place);

/// <summary>The model's text while it is being edited, and what it comes to.</summary>
/// <remarks>
/// <para>
/// The settings pane reaches what most people change. The rest of a model - a polygon's corners, a sequence, a third
/// species - is reachable by editing the document, and this is where that is done without leaving the window.
/// </para>
/// <para>
/// <b>Nothing is written until it is kept</b>, and keeping it is one edit in the journal that Undo takes back. Text that
/// reads and does not validate can be kept, as a value typed in the settings can; text that is not a model document cannot,
/// since no other part of the window would have anything to show.
/// </para>
/// </remarks>
public sealed class ModelTextViewModel
{
    private readonly ShellSession _session;

    /// <summary>The model as it was when the text was last the model's, to know whether either has moved.</summary>
    private string _from;

    /// <summary>What was warned of last, and nothing once there has been typing since.</summary>
    private string? _warnedOfLeaving;

    /// <summary>Whether <see cref="Status"/> is an answer to something asked, which a check that ends later does not take away.</summary>
    private bool _answered;

    private (string Text, string Model)? _warnedOfReplacing;

    /// <summary>Starts from a session's model.</summary>
    /// <param name="session">The session whose journal an edit goes through.</param>
    public ModelTextViewModel(ShellSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        _from = session.Journal.Content;
        Text = Plain(_from);
        Says();
    }

    /// <summary>The text as it is in the box, with a line feed for a line's end.</summary>
    public string Text { get; private set; }

    /// <summary>Whether the text is not what the model is.</summary>
    public bool Edited => !string.Equals(Text, Plain(_from), StringComparison.Ordinal);

    /// <summary>One line on how the text stands.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Whether <see cref="Status"/> is about something wrong.</summary>
    public bool Wrong { get; private set; }

    /// <summary>What is wrong, in the order of the text.</summary>
    public ObservableCollection<TextNote> Problems { get; } = [];

    /// <summary>What the format says of the place the cursor is in.</summary>
    public FieldHelp? Help { get; private set; }

    /// <summary>What may be written at the place the cursor is in, one to a line.</summary>
    public ObservableCollection<string> Fields { get; } = [];

    /// <summary>Takes what is in the box.</summary>
    /// <param name="text">The text, whatever it ends its lines with.</param>
    /// <returns>Whether it is different from what was held.</returns>
    public bool Type(string? text)
    {
        var typed = Plain(text ?? string.Empty);

        if (typed == Text)
        {
            return false;
        }

        Text = typed;
        _warnedOfLeaving = null;
        Says();

        return true;
    }

    /// <summary>Judges the text, which reads the files a model names and so is done off the window's thread.</summary>
    /// <returns>The text judged, and the judgment, to be handed to <see cref="Judged"/>.</returns>
    public Func<(string Text, TextCheck Check)> Judging()
    {
        var (path, text) = (_session.Journal.ModelPath, Text);

        return () => (text, ModelText.Check(path, text));
    }

    /// <summary>Shows a judgment, unless the text has moved on since.</summary>
    /// <param name="of">The text judged.</param>
    /// <param name="check">What it came to.</param>
    /// <returns>Whether it is shown.</returns>
    public bool Judged(string of, TextCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);

        if (of != Text)
        {
            return false;
        }

        Problems.Clear();

        foreach (var (place, error) in check.Problems)
        {
            Problems.Add(new TextNote(
                place is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"line {place.Line}"),
                error.Constraint + (error.Suggestion is { Length: > 0 } how ? " - " + how : string.Empty),
                place));
        }

        if (!_answered)
        {
            Says(check);
        }

        return true;
    }

    /// <summary>Says what the format has at the cursor.</summary>
    /// <param name="at">The character the cursor is before.</param>
    public void Look(int at)
    {
        // Whoever moves about in the text has gone back to it, and is told again when they next leave.
        _warnedOfLeaving = null;

        var help = ModelText.HelpAt(Text, at);

        if (help.Path == Help?.Path)
        {
            return;
        }

        Help = help;
        Fields.Clear();

        foreach (var field in help.Fields)
        {
            Fields.Add($"{field.Name}: {field.Type}{(field.Description is { } means ? ". " + means : string.Empty)}");
        }
    }

    /// <summary>The next place some words are, from after a place and round to the start again.</summary>
    /// <param name="words">What to look for, capitals or not.</param>
    /// <param name="after">The character to look from.</param>
    public TextPlace? Next(string? words, int after)
    {
        if (string.IsNullOrEmpty(words))
        {
            return null;
        }

        after = Math.Clamp(after, 0, Text.Length);

        var found = Text.IndexOf(words, after, StringComparison.OrdinalIgnoreCase);

        if (found < 0)
        {
            found = Text.IndexOf(words, StringComparison.OrdinalIgnoreCase);
        }

        return found < 0
            ? null
            : new TextPlace(1 + Text.AsSpan(0, found).Count('\n'), found - Text.LastIndexOf('\n', Math.Max(0, found - 1)), found, words.Length);
    }

    /// <summary>Makes the text the model, as one edit.</summary>
    /// <returns>Whether it was written.</returns>
    /// <remarks>
    /// Where the model was changed elsewhere in the window since the text was begun, the first request says so and the
    /// second replaces it: both are the person's own work, and only they know which is wanted. Undo has the other either way.
    /// </remarks>
    public bool Keep()
    {
        if (!Edited)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(Text))
        {
            Refuse("Not kept: there is nothing here to make a model of. Put back brings the model's text back.");

            return false;
        }

        var now = _session.Journal.Content;

        if (now != _from && _warnedOfReplacing != (Text, now))
        {
            _warnedOfReplacing = (Text, now);
            Refuse("The model has been changed since this text was begun. Keep again replaces that change with this text, and Undo brings it back; Put back drops this text.");

            return false;
        }

        try
        {
            _session.Edit("edit the model's text", Ended(Text, now));
        }
        catch (EinzelException refused)
        {
            Refuse("Not kept: " + refused.Error.Constraint.TrimEnd('.') + ".");

            return false;
        }

        _from = _session.Journal.Content;
        Says();

        return true;
    }

    /// <summary>Drops what was typed and shows the model as it is.</summary>
    public void PutBack()
    {
        _from = _session.Journal.Content;
        Text = Plain(_from);
        Problems.Clear();
        Says();
    }

    /// <summary>Follows a change made to the model elsewhere, unless there is typing it would take away.</summary>
    /// <returns>Whether the text is now different.</returns>
    public bool Follow()
    {
        if (Edited || _from == _session.Journal.Content)
        {
            return false;
        }

        PutBack();

        return true;
    }

    /// <summary>Whether the window may leave this model. Asked once with typing not kept, it says so; asked again, it may.</summary>
    /// <param name="leaving">What would be done, as in "opening another model". Being warned of one is not being warned of another.</param>
    public bool MayLeave(string leaving)
    {
        if (!Edited || _warnedOfLeaving == leaving)
        {
            return true;
        }

        _warnedOfLeaving = leaving;
        Refuse($"The text has changes that are not kept. Keep them or put them back first; {leaving} once more drops them.");

        return false;
    }

    /// <summary>Why a restart into a new version has to wait, or null where nothing here would be lost by one.</summary>
    public string? HoldsRestart => Edited
        ? "the model's text has changes that are not kept. Keep them or put them back in the Text tab, then restart"
        : null;

    private void Refuse(string why) => (Status, Wrong, _answered) = (why, true, true);

    private void Says(TextCheck? check = null)
    {
        _answered = false;
        (Status, Wrong) = (Edited, check) switch
        {
            (false, null or { Valid: true }) => ("The model as it is. Type to change it; nothing is written until you keep it.", false),
            (true, null) => ("Changed, not kept.", false),
            (true, { Valid: true }) => ("Changed, not kept. It is a valid model.", false),
            (_, { Reads: false }) => ("This cannot be read as a model yet, so it cannot be kept.", true),
            (true, _) => ("Changed, not kept. It would not run as it is; it can be kept and put right later.", true),
            _ => ("The model does not validate.", true),
        };
    }

    /// <summary>A line's end is one character while it is edited, so that a place is the same in the box and out of it.</summary>
    private static string Plain(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>The text with the line ends the file had, or an edit of one line would be a change to every line.</summary>
    private static string Ended(string text, string file) =>
        file.Contains("\r\n", StringComparison.Ordinal) ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text;
}
