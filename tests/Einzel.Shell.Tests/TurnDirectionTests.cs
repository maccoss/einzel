using Einzel.Commands;
using Einzel.Render;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>Which way a drag turns what is looked at, in the viewport and on the Surface tab.</summary>
public sealed class TurnDirectionTests
{
    /// <summary>
    /// What is nearest the viewer goes the way the mouse goes, from above and from below, from every
    /// side.
    /// </summary>
    /// <remarks>
    /// <b>Which corner is near is asked of the picture, not of where it is on the screen.</b> A red
    /// speck at one corner of a cube and a blue one at the far end of the line of sight through
    /// it are drawn on top of each other, and the one that hides the other is the near one. The lowest corner on
    /// the screen is the near one only from above, and taking it for that from below is how
    /// the viewport came to turn the wrong way.
    /// </remarks>
    [Theory]
    [InlineData(-32.0, -24.0)]
    [InlineData(-32.0, 24.0)]
    [InlineData(0.0, -5.0)]
    [InlineData(140.0, -60.0)]
    [InlineData(-100.0, 40.0)]
    public void WhatIsNearFollowsTheMouse(double azimuth, double elevation)
    {
        (double X, double Y, double Z)[] corners =
            [.. from x in new[] { -1.0, 1.0 } from y in new[] { -1.0, 1.0 } from z in new[] { -1.0, 1.0 } select (x, y, z)];

        // Turned about the middle at one size, as the viewport turns.
        var framing = Framing.Around(corners, azimuth, elevation);
        var matrix = framing.Matrix(1.0);

        double Clip(double[] m, int row, (double X, double Y, double Z) p) =>
            (m[row] * p.X) + (m[4 + row] * p.Y) + (m[8 + row] * p.Z) + m[12 + row];

        // The unit vector the depth runs along, and a point at each end of it: one hides the other.
        var length = Math.Sqrt((matrix[2] * matrix[2]) + (matrix[6] * matrix[6]) + (matrix[10] * matrix[10]));
        var one = (X: matrix[2] / length, Y: matrix[6] / length, Z: matrix[10] / length);
        var other = (X: -one.X, Y: -one.Y, Z: -one.Z);
        var near = Hides(matrix, one, other) ? one : other;

        Assert.NotEqual(Hides(matrix, one, other), Hides(matrix, other, one));

        (double Across, double Down) Moved(double across, double down)
        {
            var (a, e) = ViewportGestures.TurnFor(across, down);
            var turned = (framing with { Azimuth = azimuth + a, Elevation = elevation + e }).Matrix(1.0);

            return (Clip(turned, 0, near) - Clip(matrix, 0, near), Clip(matrix, 1, near) - Clip(turned, 1, near));
        }

        Assert.True(Moved(10, 0).Across > 0.0);
        Assert.True(Moved(-10, 0).Across < 0.0);
        Assert.True(Moved(0, 10).Down > 0.0);
        Assert.True(Moved(0, -10).Down < 0.0);
    }

    /// <summary>Two strokes from one spot are not a double click; two clicks are, straight after a stroke too.</summary>
    [Fact]
    public void TwoStrokesAreNotADoubleClick()
    {
        var clicks = new DoubleClicks();

        clicks.Press();
        Assert.True(clicks.Possible);

        clicks.Drag();
        clicks.Press();
        Assert.False(clicks.Possible);
        Assert.False(clicks.Dragged);

        clicks.Press();
        Assert.True(clicks.Possible);
    }

    /// <summary>Whether a speck at one place is drawn over a speck at another, by the picture's own rasterizer.</summary>
    private static bool Hides(double[] matrix, (double X, double Y, double Z) red, (double X, double Y, double Z) blue)
    {
        const int Size = 101;

        static RasterLine Speck((double X, double Y, double Z) p, double r, double b) =>
            new([p.X - 0.05, p.Y, p.Z, p.X + 0.05, p.Y, p.Z], r, 0.0, b);

        var rgb = Rasterizer.Draw(
            [new RasterLayer([], [Speck(red, 1.0, 0.0), Speck(blue, 0.0, 1.0)], 1.0, WritesDepth: true)],
            matrix,
            new RasterLighting(static (_, _, _) => 1.0, 1.0),
            (1.0, 1.0, 1.0),
            Size,
            Size,
            lineWidth: 5.0);

        var middle = 3 * (((Size / 2) * Size) + (Size / 2));

        Assert.True(rgb[middle] < 100 || rgb[middle + 2] < 100, "nothing was drawn in the middle");

        return rgb[middle] > rgb[middle + 2];
    }
}
