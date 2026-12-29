namespace Einzel.Shell.Presentation;

/// <summary>What dragging across the viewport does.</summary>
public enum ViewportDrag
{
    /// <summary>Turns the instrument about the point the drag began on.</summary>
    Turn,

    /// <summary>Moves the picture across the screen.</summary>
    Move,

    /// <summary>Draws a rectangle that is enlarged to fill the viewport when the drag ends.</summary>
    ZoomBox,

    /// <summary>Moves the selected electrode, or one face of it.</summary>
    Electrode,
}

/// <summary>
/// What the mouse means over the viewport, decided where it can be tested without a window.
/// </summary>
/// <remarks>
/// <para>
/// The window holds layout and input and nothing else, so which button and which key mean
/// what is here, and the window only reads the mouse and asks. The camera's arithmetic is in
/// <c>ViewportCamera</c>.
/// </para>
/// <para>
/// <b>Every gesture has a spelling that needs no second mouse button and no keyboard</b>, since a
/// laptop's trackpad has one button and a right-button drag on one is awkward: Shift moves
/// the picture, and the Zoom box button arms a box for the next drag.
/// </para>
/// </remarks>
public static class ViewportGestures
{
    /// <summary>
    /// The smallest side, in pixels, of a dragged rectangle that is taken as a box to enlarge.
    /// </summary>
    /// <remarks>
    /// A press and release with the hand not quite still is a click, not a request to enlarge
    /// a rectangle three pixels across four thousand times.
    /// </remarks>
    public const double SmallestBoxPixels = 6.0;

    /// <summary>How far, in pixels, the mouse may wander between a press and a release and still be a click.</summary>
    /// <remarks>
    /// Below it nothing turns or moves: a click asks what an electrode is, and answering it with
    /// the instrument a degree round from where it was would be an answer nobody asked for.
    /// </remarks>
    public const double ClickPixels = 4.0;

    /// <summary>Whether the mouse is still close enough to where it was pressed to be a click.</summary>
    /// <param name="fromX">Where it was pressed, in pixels.</param>
    /// <param name="fromY">Where it was pressed, in pixels.</param>
    /// <param name="toX">Where it is.</param>
    /// <param name="toY">Where it is.</param>
    /// <returns>True within <see cref="ClickPixels"/>.</returns>
    public static bool IsClick(double fromX, double fromY, double toX, double toY) =>
        Math.Sqrt(((toX - fromX) * (toX - fromX)) + ((toY - fromY) * (toY - fromY))) < ClickPixels;

    /// <summary>How far a drag across one pixel turns what is looked at, in degrees.</summary>
    /// <remarks>
    /// About a half turn across a typical viewport, which is enough to go from the side view
    /// to the end view in one sweep and small enough to set an angle by eye.
    /// </remarks>
    public const double DegreesPerPixel = 0.4;

    /// <summary>What a drag that turns adds to the camera's angles.</summary>
    /// <param name="across">Pixels the mouse moved right.</param>
    /// <param name="down">Pixels it moved down.</param>
    /// <returns>Degrees of azimuth and of elevation.</returns>
    /// <remarks>
    /// <b>The near side follows the mouse, both ways</b>, as if taken hold of. The viewer is in the direction
    /// (cos e sin a, -sin e, cos e cos a), so a larger azimuth carries what is near to the left and a
    /// larger elevation carries it up: both are the mouse's movement with the sign changed. It was the
    /// other way round, having been checked by eye against the lowest corner of a plate while the
    /// first iso view looked up from underneath, where the lowest corner is the far one.
    /// </remarks>
    public static (double Azimuth, double Elevation) TurnFor(double across, double down) =>
        (-DegreesPerPixel * across, -DegreesPerPixel * down);

    /// <summary>How much a double click on the instrument enlarges it.</summary>
    public const double DoubleClickZoom = 2.5;

    /// <summary>What a drag that starts now does.</summary>
    /// <param name="right">Whether the right button is down.</param>
    /// <param name="middle">Whether the middle button is down.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="control">Whether Ctrl, or Command on a Mac, is held.</param>
    /// <param name="boxArmed">Whether the Zoom box button is pressed in.</param>
    /// <returns>The kind of drag.</returns>
    /// <remarks>
    /// The right and middle buttons always move the picture, whatever is armed or held: they
    /// mean one thing. With the left button, Ctrl or an armed box draws a box, Shift moves,
    /// and nothing held turns.
    /// </remarks>
    public static ViewportDrag DragFor(bool right, bool middle, bool shift, bool control, bool boxArmed)
    {
        if (right || middle)
        {
            return ViewportDrag.Move;
        }

        if (control || boxArmed)
        {
            return ViewportDrag.ZoomBox;
        }

        return shift ? ViewportDrag.Move : ViewportDrag.Turn;
    }

    /// <summary>What a drag does once it is known what it began on.</summary>
    /// <param name="drag">What the buttons and keys say.</param>
    /// <param name="moving">Whether the selected electrode is being moved: the card's Change button is in.</param>
    /// <param name="onSelected">Whether the drag began on the selected electrode, or on a handle of it.</param>
    /// <returns>A move of the electrode in place of a turn; anything else as it was.</returns>
    /// <remarks>
    /// Only on the electrode itself, so the instrument can still be turned to see where it is going,
    /// and only once asked for, so nobody moves a rod of a trap while meaning to look at it.
    /// </remarks>
    public static ViewportDrag On(ViewportDrag drag, bool moving, bool onSelected) =>
        drag == ViewportDrag.Turn && moving && onSelected ? ViewportDrag.Electrode : drag;

    /// <summary>A point of the viewport in clip coordinates.</summary>
    /// <param name="x">Pixels from the left edge.</param>
    /// <param name="y">Pixels from the top edge.</param>
    /// <param name="width">The viewport's width in pixels.</param>
    /// <param name="height">The viewport's height in pixels.</param>
    /// <returns>Across and up, each from minus one to one, up being positive.</returns>
    public static (double X, double Y) Clip(double x, double y, double width, double height) =>
        ((2.0 * x / Math.Max(1.0, width)) - 1.0, 1.0 - (2.0 * y / Math.Max(1.0, height)));

    /// <summary>Whether a dragged rectangle is large enough to be a box to enlarge.</summary>
    /// <param name="fromX">Where the drag began, in pixels.</param>
    /// <param name="fromY">Where the drag began, in pixels.</param>
    /// <param name="toX">Where it ended.</param>
    /// <param name="toY">Where it ended.</param>
    /// <returns>True where both sides are at least <see cref="SmallestBoxPixels"/>.</returns>
    public static bool IsBox(double fromX, double fromY, double toX, double toY) =>
        Math.Abs(toX - fromX) >= SmallestBoxPixels && Math.Abs(toY - fromY) >= SmallestBoxPixels;
}
