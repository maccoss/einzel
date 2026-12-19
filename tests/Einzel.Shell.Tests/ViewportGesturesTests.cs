using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What the mouse means over the viewport, checked without a window.</summary>
public sealed class ViewportGesturesTests
{
    /// <summary>Each combination of button and key means one thing.</summary>
    /// <remarks>
    /// The right and middle buttons move the picture whatever else is held or armed. With the
    /// left button: Ctrl or an armed box draws a box, Shift moves, and nothing turns.
    /// </remarks>
    [Theory]
    [InlineData(false, false, false, false, false, ViewportDrag.Turn)]
    [InlineData(false, false, true, false, false, ViewportDrag.Move)]
    [InlineData(true, false, false, false, false, ViewportDrag.Move)]
    [InlineData(false, true, false, false, false, ViewportDrag.Move)]
    [InlineData(false, false, false, true, false, ViewportDrag.ZoomBox)]
    [InlineData(false, false, false, false, true, ViewportDrag.ZoomBox)]
    [InlineData(false, false, true, true, false, ViewportDrag.ZoomBox)]
    [InlineData(true, false, false, true, true, ViewportDrag.Move)]
    [InlineData(false, true, true, false, true, ViewportDrag.Move)]
    public void EachButtonAndKeyMeansOneThing(
        bool right, bool middle, bool shift, bool control, bool boxArmed, ViewportDrag expected) =>
        Assert.Equal(expected, ViewportGestures.DragFor(right, middle, shift, control, boxArmed));

    /// <summary>The corners and the middle of the viewport, in clip coordinates.</summary>
    [Theory]
    [InlineData(0.0, 0.0, -1.0, 1.0)]
    [InlineData(800.0, 600.0, 1.0, -1.0)]
    [InlineData(400.0, 300.0, 0.0, 0.0)]
    [InlineData(200.0, 450.0, -0.5, -0.5)]
    public void APixelIsAPlaceFromMinusOneToOneWithUpPositive(double x, double y, double clipX, double clipY)
    {
        var (across, up) = ViewportGestures.Clip(x, y, 800.0, 600.0);

        Assert.Equal(clipX, across, 12);
        Assert.Equal(clipY, up, 12);
    }

    /// <summary>A viewport with no size yet gives finite places.</summary>
    [Fact]
    public void AViewportWithNoSizeGivesFinitePlaces()
    {
        var (across, up) = ViewportGestures.Clip(0.0, 0.0, 0.0, 0.0);

        Assert.True(double.IsFinite(across));
        Assert.True(double.IsFinite(up));
    }

    /// <summary>A click with an unsteady hand is not a box.</summary>
    [Theory]
    [InlineData(100.0, 100.0, 103.0, 180.0, false)]
    [InlineData(100.0, 100.0, 180.0, 103.0, false)]
    [InlineData(100.0, 100.0, 106.0, 106.0, true)]
    [InlineData(100.0, 100.0, 20.0, 30.0, true)]
    [InlineData(100.0, 100.0, 100.0, 100.0, false)]
    public void ABoxNeedsBothSides(double fromX, double fromY, double toX, double toY, bool expected) =>
        Assert.Equal(expected, ViewportGestures.IsBox(fromX, fromY, toX, toY));
}
