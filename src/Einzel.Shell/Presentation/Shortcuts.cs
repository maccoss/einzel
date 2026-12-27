namespace Einzel.Shell.Presentation;

/// <summary>What a key pressed with a modifier asks the window for.</summary>
public enum Shortcut
{
    /// <summary>Nothing of the window's.</summary>
    None,

    /// <summary>Take back the last change to the model.</summary>
    Undo,

    /// <summary>Open a model.</summary>
    Open,

    /// <summary>Find a setting.</summary>
    Find,

    /// <summary>Keep the text being edited.</summary>
    Keep,
}

/// <summary>Which keys the window answers to.</summary>
public static class Shortcuts
{
    /// <summary>The shortcut a key is, given everything held with it.</summary>
    /// <param name="key">The letter pressed, upper case.</param>
    /// <param name="control">Whether Control is held.</param>
    /// <param name="command">Whether Command, the Windows key or its like is held.</param>
    /// <param name="alt">Whether Alt is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <returns>The shortcut, or none.</returns>
    /// <remarks>
    /// <b>Control or Command alone, and nothing else with it.</b> Windows reports the AltGr key
    /// as Control and Alt together, so a rule that only asked for Control would open a file
    /// dialog on somebody typing the o with an accent of a Polish keyboard. And Shift with
    /// Control and Z is redo wherever there is one, which is not to undo once more.
    /// </remarks>
    public static Shortcut For(char key, bool control, bool command, bool alt, bool shift) =>
        control == command || alt || shift
            ? Shortcut.None
            : key switch
            {
                'Z' => Shortcut.Undo,
                'O' => Shortcut.Open,
                'F' => Shortcut.Find,
                'S' => Shortcut.Keep,
                _ => Shortcut.None,
            };
}
