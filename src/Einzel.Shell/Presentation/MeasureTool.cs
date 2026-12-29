using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>Measuring a distance on the picture: what a click and the pointer mean while it is on, and what the card says.</summary>
/// <remarks>
/// Which place a click stands for is <see cref="ViewportMeasure"/>'s. Nothing about the model changes, so nothing is journaled; the field along the
/// line is the Line tab's, and <c>einzel probe --line-mm</c> gives it and the length.
/// </remarks>
public sealed class MeasureTool
{
    private ViewportOutcome? _scene;
    private MeasuredPoint? _from;
    private MeasuredPoint? _to;
    private MeasuredPoint? _over;
    private bool _missed;

    /// <summary>Whether a click is an end of a line, and not a question about what it is on.</summary>
    public bool Active { get; private set; }

    /// <summary>The line measured, or to where the pointer is while its other end is still to be clicked; null before the first click.</summary>
    public MeasuredLine? Line => _from is { } from && (_to ?? _over) is { } to ? new MeasuredLine(from, to) : null;

    /// <summary>Whether both ends have been clicked.</summary>
    public bool Done => _to is not null;

    /// <summary>What to draw: the ends there are, or the place a click now would take.</summary>
    public IReadOnlyList<MeasuredPoint> Drawn => Line is { } line ? [line.From, line.To]
        : _from is { } from ? [from]
        : Active && _over is { } over ? [over]
        : [];

    /// <summary>What to do next, for the card.</summary>
    public string Hint => _missed ? "There is nothing of the instrument there. Click an electrode, a mark or the plane the field is drawn on."
        : _from is null ? "Click the place to measure from. Near the edge of an electrode it is taken at the edge."
        : _to is null ? "Now click the other end. Drag to turn the picture first if you need to."
        : "Click again to measure something else.";

    /// <summary>Turns it on or off; off, what was measured goes.</summary>
    /// <param name="on">Whether it is on.</param>
    public void Turn(bool on)
    {
        Active = on;
        Clear();
    }

    /// <summary>Takes a click.</summary>
    /// <param name="at">The place, or null where the click was on nothing.</param>
    public void Click(MeasuredPoint? at)
    {
        _missed = Active && at is null;

        if (!Active || at is null)
        {
            return;
        }

        (_from, _to) = _from is null || Done ? (at, null) : (_from, at);
    }

    /// <summary>Takes where the pointer is.</summary>
    /// <param name="at">The place a click there would take, or null.</param>
    public void Over(MeasuredPoint? at) => _over = Active ? at : null;

    /// <summary>Takes in a newly drawn scene. What was measured in another is gone, since an electrode it went to may have moved.</summary>
    /// <param name="scene">The scene, or null.</param>
    public void Show(ViewportOutcome? scene)
    {
        if (!ReferenceEquals(_scene, scene))
        {
            _scene = scene;
            Clear();
        }
    }

    private void Clear() => (_from, _to, _over, _missed) = (null, null, null, false);
}
