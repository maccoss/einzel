using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>What a command would make of a model.</summary>
/// <param name="Text">The document as it would be.</param>
/// <param name="What">What changed, in a phrase for the journal.</param>
/// <param name="Applied">Whether the change can stand.</param>
/// <param name="Errors">Why not, where it cannot.</param>
internal sealed record CommandMade(string Text, string What, bool Applied, IReadOnlyList<EinzelError> Errors);

/// <summary>Makes a change with a command's own code and journals it as that command's line, or says why it was not made.</summary>
internal static class CommandEdit
{
    /// <summary>Makes a change.</summary>
    /// <param name="session">Whose model it is.</param>
    /// <param name="change">Makes it, given the model's path. Nothing is written by it.</param>
    /// <param name="command">
    /// The line that makes the same change, given the model's path as a line has it, or null where something in it has no
    /// spelling on a command line here, as a name with a quote in it has none.
    /// </param>
    /// <returns>Why it was not made, or empty where it was.</returns>
    public static string Make(ShellSession session, Func<string, CommandMade> change, Func<string, string?> command)
    {
        try
        {
            var made = change(session.Journal.ModelPath);

            if (!made.Applied)
            {
                return $"Not done, because then {made.Errors[0].Constraint}.";
            }

            _ = command(ShellSession.Quoted(session.Journal.ModelPath)) is { } line
                ? session.Edit(made.What, made.Text, line)
                : session.Edit(made.What, made.Text);

            return string.Empty;
        }
        catch (Exception refused) when (ElectrodeEditor.Unreadable(refused))
        {
            return $"Not done: {ElectrodeEditor.Why(refused)}" + ((refused as EinzelException)?.Error.Suggestion is { } how ? $" - {how}." : ".");
        }
    }
}
