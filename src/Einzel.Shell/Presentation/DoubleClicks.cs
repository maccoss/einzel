namespace Einzel.Shell.Presentation;

/// <summary>Tells a double click from two drags that began close together.</summary>
/// <remarks>
/// The toolkit counts presses: a second one soon after the first and near it is a double click,
/// whatever the mouse did between them. Turning an instrument in several short strokes from one spot
/// is exactly that, and it was enlarged or fitted again in the middle of being turned.
/// </remarks>
public sealed class DoubleClicks
{
    private bool _afterDrag;

    /// <summary>Whether the mouse has dragged since the last press.</summary>
    public bool Dragged { get; private set; }

    /// <summary>Whether the last press may be the second of a double click: the one before it did not drag.</summary>
    public bool Possible => !_afterDrag;

    /// <summary>Notes a press.</summary>
    public void Press() => (_afterDrag, Dragged) = (Dragged, false);

    /// <summary>Notes that the mouse has dragged since the press.</summary>
    public void Drag() => Dragged = true;
}
