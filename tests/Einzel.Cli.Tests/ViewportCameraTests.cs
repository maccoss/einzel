using Einzel.Commands;
using Einzel.Core.Results;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The window's camera: turning between named views, and keeping a watched packet in frame.
/// </summary>
/// <remarks>
/// <para>
/// <b>The defect these guard against lived in a control that could not be tested.</b> The
/// window unioned each new view's frame with the previous view's, which are boxes in
/// different view coordinates, so the frame grew on every click of a named view and never
/// shrank. Taken out into <see cref="ViewportCamera"/> it is checked here without a GL
/// context.
/// </para>
/// </remarks>
public sealed class ViewportCameraTests(ITestOutputHelper output)
{
    private static readonly (double Azimuth, double Elevation) Iso = ViewportPicture.Views["iso"];
    private static readonly (double Azimuth, double Elevation) Side = ViewportPicture.Views["side"];
    private static readonly (double Azimuth, double Elevation) Front = ViewportPicture.Views["front"];

    /// <summary>
    /// Turning to another view and back gives the frame the camera started with, however many
    /// times it is done, and each view is framed as tightly as if it had been opened there.
    /// </summary>
    /// <remarks>
    /// The side view of a cube two millimeters across is one millimeter half-height. Carrying
    /// the iso box's corners into it made that about two, and each further round trip larger
    /// again.
    /// </remarks>
    [Fact]
    public void TurningAwayAndBackGivesTheFrameYouStartedWith()
    {
        var scene = Scene(Box(-1.0, 1.0), density: null);
        var camera = new ViewportCamera(scene, Iso);
        var opening = camera.Framing;

        for (var trip = 0; trip < 5; trip++)
        {
            var side = camera.Turn(Side);

            output.WriteLine($"trip {trip}: side half height {side.HalfHeightMm:F6} mm, "
                + $"half width {side.HalfWidthMm:F6} mm");

            Assert.Equal(1.0, side.HalfHeightMm, 9);
            Assert.Equal(1.0, side.HalfWidthMm, 9);

            var iso = camera.Turn(Iso);

            Assert.Equal(opening.HalfWidthMm, iso.HalfWidthMm, 9);
            Assert.Equal(opening.HalfHeightMm, iso.HalfHeightMm, 9);
            Assert.Equal(opening.HalfDepthMm, iso.HalfDepthMm, 9);
        }
    }

    /// <summary>
    /// A packet that drifted out of the box the scene opened in stays in frame when the
    /// camera turns - the reason the window keeps anything from before a turn at all.
    /// </summary>
    [Fact]
    public void APacketThatDriftedStaysInFrameWhenTheCameraTurns()
    {
        var scene = Scene(Box(-1.0, 1.0), density: null);
        var camera = new ViewportCamera(scene, Iso);

        // A frame of the run with the packet thirty millimeters downstream of everything the
        // scene held.
        camera.Take(Scene(Box(-1.0, 1.0), Shell(30.0, 40.0)));

        foreach (var view in new[] { Side, Front, Iso, Side })
        {
            var matrix = camera.Turn(view).Matrix(1.6);

            foreach (var (x, y, z) in new[] { (30.0, -1.0, -1.0), (40.0, 1.0, 1.0), (-1.0, -1.0, -1.0) })
            {
                var cx = (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12];
                var cy = (matrix[1] * x) + (matrix[5] * y) + (matrix[9] * z) + matrix[13];

                Assert.InRange(cx, -1.0, 1.0);
                Assert.InRange(cy, -1.0, 1.0);
            }
        }

        // And turning after a watch is as repeatable as turning before one.
        var first = camera.Turn(Side);
        camera.Turn(Iso);
        var again = camera.Turn(Side);

        Assert.Equal(first.HalfWidthMm, again.HalfWidthMm, 9);
        Assert.Equal(first.HalfHeightMm, again.HalfHeightMm, 9);
    }

    /// <summary>A camera nobody has touched draws exactly the fitted frame.</summary>
    /// <remarks>
    /// To the bit, because a still of the same view is drawn from <see cref="Framing.Matrix"/>
    /// and the window and the still must not frame one model differently until somebody moves
    /// the mouse.
    /// </remarks>
    [Fact]
    public void AnUntouchedCameraDrawsExactlyTheFittedFrame()
    {
        var camera = new ViewportCamera(Scene(Box(-1.0, 1.0), density: null), Iso);

        Assert.Equal(camera.Framing.Matrix(1.6), camera.Matrix(1.6));
    }

    /// <summary>Zooming keeps the point under the cursor where it is, and spreads the rest.</summary>
    /// <remarks>
    /// The point zoomed toward is the one pointed at; a zoom about the middle of the screen
    /// would slide it away under the cursor, which is what makes zooming feel like a fight.
    /// </remarks>
    [Fact]
    public void ZoomingKeepsThePointUnderTheCursorWhereItIs()
    {
        var camera = new ViewportCamera(Scene(Box(-1.0, 1.0), density: null), Iso);

        var (px, py) = Clip(camera.Matrix(1.6), (0.5, 0.3, -0.2));
        var (qx, qy) = Clip(camera.Matrix(1.6), (-0.4, -0.6, 0.7));

        camera.ZoomAbout(2.5, px, py);

        var (px2, py2) = Clip(camera.Matrix(1.6), (0.5, 0.3, -0.2));
        var (qx2, qy2) = Clip(camera.Matrix(1.6), (-0.4, -0.6, 0.7));

        output.WriteLine($"pointed at ({px:F6}, {py:F6}) -> ({px2:F6}, {py2:F6})");

        Assert.Equal(px, px2, 12);
        Assert.Equal(py, py2, 12);
        Assert.Equal(2.5 * (qx - px), qx2 - px2, 12);
        Assert.Equal(2.5 * (qy - py), qy2 - py2, 12);
        Assert.Equal(2.5, camera.Zoom, 12);
    }

    /// <summary>Panning moves every point across the screen by the same amount.</summary>
    [Fact]
    public void PanningMovesEveryPointByTheSameAmount()
    {
        var camera = new ViewportCamera(Scene(Box(-1.0, 1.0), density: null), Side);
        var points = new[] { (0.5, 0.3, -0.2), (-1.0, 1.0, 1.0), (0.0, 0.0, 0.0) };

        var before = points.Select(p => Clip(camera.Matrix(1.0), p)).ToList();

        camera.ZoomAbout(3.0, 0.2, -0.1);
        var zoomed = points.Select(p => Clip(camera.Matrix(1.0), p)).ToList();

        camera.PanBy(0.25, -0.4);
        var panned = points.Select(p => Clip(camera.Matrix(1.0), p)).ToList();

        for (var i = 0; i < points.Length; i++)
        {
            Assert.Equal(zoomed[i].X + 0.25, panned[i].X, 12);
            Assert.Equal(zoomed[i].Y - 0.4, panned[i].Y, 12);
        }

        Assert.NotEqual(before[0], panned[0]);
    }

    /// <summary>
    /// An orbit turns the instrument in place at the size it was, and loses none of it to the
    /// near or far plane.
    /// </summary>
    /// <remarks>
    /// <para>
    /// On a rod a hundred millimeters long and two across, because that is the shape a refit
    /// would mistreat: seen side-on it fills the width, and refitted end-on it is two
    /// millimeters across and would fill the screen. Turned by the mouse it must stay the
    /// size it was, which is what "turning it" means to the person holding it.
    /// </para>
    /// <para>
    /// The control is <see cref="ViewportCamera.Turn"/> to the same angle, which does refit,
    /// so the test would pass vacuously if the two happened to agree.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnOrbitTurnsInPlaceAtTheSizeItWas()
    {
        var scene = Scene(Rod(), density: null);
        var camera = new ViewportCamera(scene, Side);
        var side = camera.Framing;

        var refitted = new ViewportCamera(scene, Side).Turn(Front);

        Assert.True(
            refitted.HalfWidthMm < 0.1 * side.HalfWidthMm,
            $"the control: a refit end-on is {refitted.HalfWidthMm:F3} mm across against {side.HalfWidthMm:F3}");

        for (var step = 1; step <= 6; step++)
        {
            var turned = camera.Orbit(15.0, 7.0);

            Assert.Equal(side.HalfWidthMm, turned.HalfWidthMm, 12);
            Assert.Equal(side.HalfHeightMm, turned.HalfHeightMm, 12);
            Assert.Equal(side.CenterMm, turned.CenterMm);

            var matrix = camera.Matrix(1.6);

            foreach (var corner in RodCorners())
            {
                var z = (matrix[2] * corner.X) + (matrix[6] * corner.Y) + (matrix[10] * corner.Z) + matrix[14];

                Assert.InRange(z, -1.0, 1.0);
            }
        }

        output.WriteLine($"after the orbit: azimuth {camera.View.Azimuth}, elevation {camera.View.Elevation}");

        Assert.Equal((90.0, 42.0), camera.View);
    }

    /// <summary>Tilting stops at straight up and straight down.</summary>
    [Fact]
    public void TiltingStopsAtTheVertical()
    {
        var camera = new ViewportCamera(Scene(Box(-1.0, 1.0), density: null), Side);

        camera.Orbit(0.0, 400.0);
        Assert.Equal(90.0, camera.View.Elevation);

        camera.Orbit(0.0, -1000.0);
        Assert.Equal(-90.0, camera.View.Elevation);

        camera.Orbit(370.0, 0.0);
        Assert.Equal(10.0, camera.View.Azimuth, 12);
    }

    /// <summary>A fit, or a named view, leaves nothing of the mouse behind.</summary>
    /// <remarks>
    /// Compared with a camera opened at that view and never touched, to the bit: a named view
    /// is exact, and one that kept a little of an earlier zoom would be a different picture
    /// every time it was pressed.
    /// </remarks>
    [Fact]
    public void AFitLeavesNothingOfTheMouseBehind()
    {
        var scene = Scene(Rod(), density: null);
        var camera = new ViewportCamera(scene, Iso);

        camera.Orbit(33.0, -12.0);
        camera.ZoomAbout(4.0, 0.3, 0.2);
        camera.PanBy(-0.5, 0.1);

        camera.Fit(Front);

        Assert.Equal(new ViewportCamera(scene, Front).Matrix(1.6), camera.Matrix(1.6));
        Assert.Equal(1.0, camera.Zoom);

        camera.ZoomAbout(2.0, 0.0, 0.0);
        camera.Fit();

        Assert.Equal(new ViewportCamera(scene, Front).Matrix(1.6), camera.Matrix(1.6));
    }

    /// <summary>An edit's new camera keeps where the person was looking.</summary>
    [Fact]
    public void AnEditKeepsTheZoom()
    {
        var scene = Scene(Box(-1.0, 1.0), density: null);
        var before = new ViewportCamera(scene, Side);

        before.ZoomAbout(5.0, 0.4, -0.3);

        var after = new ViewportCamera(scene, Side);
        after.KeepZoomFrom(before);

        Assert.Equal(before.Matrix(1.2), after.Matrix(1.2));
        Assert.Equal(5.0, after.Zoom, 12);
    }

    /// <summary>A turn about a point leaves that point where it was on the screen.</summary>
    /// <remarks>
    /// <para>
    /// The point of turning about what is pointed at. Zoomed in on one end of a rod and
    /// turned about the rod's middle, the end swings out of the picture; turned about the end
    /// it stays under the cursor at every angle, whatever zoom and shift the camera has.
    /// </para>
    /// <para>
    /// The control is the same turns about the frame's center, where the same point must
    /// move: a camera that ignored the pivot passes neither half.
    /// </para>
    /// </remarks>
    [Fact]
    public void ATurnAboutAPointLeavesThatPointWhereItWas()
    {
        var scene = Scene(Rod(), density: null);
        var pivot = (X: 40.0, Y: 0.5, Z: 1.0);

        var camera = new ViewportCamera(scene, Side);
        camera.ZoomAbout(6.0, 0.7, 0.1);
        camera.PanBy(-0.2, 0.05);

        var control = new ViewportCamera(scene, Side);
        control.ZoomAbout(6.0, 0.7, 0.1);
        control.PanBy(-0.2, 0.05);

        var side = camera.Framing;
        var before = Clip(camera.Matrix(1.6), pivot);
        var depthBefore = side.DepthOf(pivot);
        var farthest = 0.0;

        for (var step = 1; step <= 8; step++)
        {
            var turned = camera.Orbit(25.0, step % 2 == 0 ? 11.0 : -4.0, pivot);
            control.Orbit(25.0, step % 2 == 0 ? 11.0 : -4.0);

            var after = Clip(camera.Matrix(1.6), pivot);

            Assert.Equal(before.X, after.X, 10);
            Assert.Equal(before.Y, after.Y, 10);

            // Its depth is kept too, so the pivot is neither brought forward nor pushed back.
            Assert.Equal(depthBefore, turned.DepthOf(pivot), 9);

            // And the scale: a turn is not a refit.
            Assert.Equal(side.HalfWidthMm, turned.HalfWidthMm, 12);
            Assert.Equal(side.HalfHeightMm, turned.HalfHeightMm, 12);

            var moved = Clip(control.Matrix(1.6), pivot);

            farthest = Math.Max(farthest, Math.Max(Math.Abs(moved.X - before.X), Math.Abs(moved.Y - before.Y)));
        }

        output.WriteLine($"about its own center the same point moved up to {farthest:F3} of the half-screen");

        Assert.True(farthest > 0.5, $"the control: {farthest:F3}");
        Assert.Equal(control.View, camera.View);
    }

    /// <summary>
    /// After turning about a point far from the middle, the whole instrument is still between
    /// the near and far planes.
    /// </summary>
    /// <remarks>
    /// A rod seen end-on has a frame two millimeters across and a hundred deep. Turned half
    /// way round about its near end the rod lies wholly on the other side of that end, up to
    /// a hundred and fifty millimeters from the frame's center where the frame reached a
    /// hundred: without the frame's depth being measured again the far end is cut off. About
    /// the center nothing leaves, which is why the first camera never measured it.
    /// </remarks>
    [Fact]
    public void ATurnAboutOneEndKeepsTheWholeInstrumentInDepth()
    {
        var scene = Scene(Rod(), density: null);
        var camera = new ViewportCamera(scene, Front);
        var end = (X: 50.0, Y: 0.0, Z: 0.0);

        var deepest = 0.0;

        for (var step = 0; step < 12; step++)
        {
            camera.Orbit(15.0, 0.0, end);

            var matrix = camera.Matrix(1.6);

            foreach (var corner in RodCorners())
            {
                var z = (matrix[2] * corner.X) + (matrix[6] * corner.Y) + (matrix[10] * corner.Z) + matrix[14];

                Assert.InRange(z, -1.0, 1.0);
            }

            deepest = Math.Max(deepest, RodCorners().Max(corner => Math.Abs(camera.Framing.DepthOf(corner))));
        }

        output.WriteLine($"the rod reached {deepest:F1} mm from the frame's center along the line of sight");

        // The case is only a test if the rod went further than the opening frame's depth holds.
        Assert.True(deepest > 2.0 * 50.0, $"{deepest:F1} mm");
    }

    /// <summary>A fit after a turn about a point is still exact.</summary>
    [Fact]
    public void AFitAfterATurnAboutAPointIsExact()
    {
        var scene = Scene(Rod(), density: null);
        var camera = new ViewportCamera(scene, Iso);

        camera.Orbit(71.0, -23.0, (45.0, 1.0, -1.0));
        camera.ZoomTo(-0.2, -0.3, 0.4, 0.1);

        camera.Fit(Front);

        Assert.Equal(new ViewportCamera(scene, Front).Matrix(1.6), camera.Matrix(1.6));
        Assert.Equal(new ViewportCamera(scene, Front).Framing, camera.Framing);

        // And an edit after the fit refits, as for a camera never turned: the fit is what a
        // person presses to give the frame back.
        camera.ZoomAbout(2.0, 0.0, 0.0);

        var edited = new ViewportCamera(Scene(Box(-3.0, 3.0), density: null), Front);
        edited.KeepZoomFrom(camera);

        var untouched = new ViewportCamera(Scene(Box(-3.0, 3.0), density: null), Front);
        untouched.ZoomAbout(2.0, 0.0, 0.0);

        Assert.Equal(untouched.Matrix(1.6), edited.Matrix(1.6));
    }

    /// <summary>An edit keeps a frame that was turned by hand, exactly.</summary>
    /// <remarks>
    /// <para>
    /// A camera turned about a point has a center carried away from the middle of the
    /// instrument and the half-extents of the view it was turned from. Refitting the edited
    /// scene at the same angles and laying the old zoom over it would show a different part
    /// of the instrument after every edit, so the frame itself is carried over.
    /// </para>
    /// <para>
    /// The control is a camera that was only zoomed: it refits, as it always did, which for a
    /// rod turned to another angle is a different frame.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnEditKeepsAFrameTurnedByHand()
    {
        var scene = Scene(Rod(), density: null);
        var before = new ViewportCamera(scene, Side);

        before.ZoomAbout(8.0, 0.6, 0.0);
        before.Orbit(64.0, 18.0, (40.0, 1.0, 1.0));

        var after = new ViewportCamera(scene, before.View);
        after.KeepZoomFrom(before);

        Assert.Equal(before.Matrix(1.6), after.Matrix(1.6));
        Assert.Equal(before.View, after.View);

        // A second edit carries it again: the new camera knows it was turned by hand.
        var again = new ViewportCamera(scene, after.View);
        again.KeepZoomFrom(after);

        Assert.Equal(before.Matrix(1.6), again.Matrix(1.6));

        // A larger instrument after the edit is still wholly between the near and far planes.
        var longer = Scene(Rod() with { VerticesMm = [.. Rod().VerticesMm.Select(v => 4.0 * v)] }, density: null);
        var grown = new ViewportCamera(longer, before.View);
        grown.KeepZoomFrom(before);

        var matrix = grown.Matrix(1.6);

        foreach (var corner in RodCorners())
        {
            var z = (matrix[2] * 4.0 * corner.X) + (matrix[6] * 4.0 * corner.Y) + (matrix[10] * 4.0 * corner.Z) + matrix[14];

            Assert.InRange(z, -1.0, 1.0);
        }

        // The control: without a turn, an edit refits, and a fit at this angle is not this frame.
        Assert.NotEqual(new ViewportCamera(scene, before.View).Framing, before.Framing);
    }

    /// <summary>
    /// A person looking at the whole instrument keeps a view turned by hand through an edit
    /// that leaves the instrument where it was, and gets a refit when the edit made it reach
    /// further.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every drag turns the camera by hand, a few pixels of one included. Keeping the frame
    /// after any of them, whatever the edit did, drew the far end of a lengthened tube off the
    /// screen, where before the camera could turn about a point the picture refitted. So a
    /// camera that is neither zoomed nor moved refits when what is drawn reaches somewhere it
    /// did not, and is left alone when it does not - an edit to a voltage, say.
    /// </para>
    /// <para>
    /// The control is in the test: the kept frame would have put a corner of the longer rod
    /// outside the picture, or the refit would be about nothing.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnEditRefitsAWholeViewOnlyWhenTheInstrumentReachesFurther()
    {
        var scene = Scene(Rod(), density: null);
        var before = new ViewportCamera(scene, Side);

        before.Orbit(3.0, 2.0, (40.0, 1.0, 1.0));

        // The same instrument at another voltage reaches where it did: the view is kept.
        var recharged = Scene(Rod() with { PotentialVolts = 250.0 }, density: null);
        var kept = new ViewportCamera(recharged, before.View);
        kept.KeepZoomFrom(before);

        Assert.Equal(before.Matrix(1.6), kept.Matrix(1.6));

        // And so is one a thousandth longer, which is inside the room a frame is drawn with.
        var barely = Scene(Rod() with { VerticesMm = [.. Rod().VerticesMm.Select(v => 1.001 * v)] }, density: null);
        var still = new ViewportCamera(barely, before.View);
        still.KeepZoomFrom(before);

        Assert.Equal(before.Matrix(1.6), still.Matrix(1.6));

        // Twice as long, it reaches further: the edit's camera fits it at the turned angles.
        var longer = Scene(Rod() with { VerticesMm = [.. Rod().VerticesMm.Select(v => 2.0 * v)] }, density: null);
        var refitted = new ViewportCamera(longer, before.View);
        refitted.KeepZoomFrom(before);

        Assert.Equal(new ViewportCamera(longer, before.View).Matrix(1.6), refitted.Matrix(1.6));

        var cutOff = RodCorners().Max(corner =>
        {
            var (x, y) = Clip(before.Matrix(1.6), (2.0 * corner.X, 2.0 * corner.Y, 2.0 * corner.Z));

            return Math.Max(Math.Abs(x), Math.Abs(y));
        });

        var shown = RodCorners().Max(corner =>
        {
            var (x, y) = Clip(refitted.Matrix(1.6), (2.0 * corner.X, 2.0 * corner.Y, 2.0 * corner.Z));

            return Math.Max(Math.Abs(x), Math.Abs(y));
        });

        output.WriteLine($"the longer rod's farthest corner: {cutOff:F3} of the half-screen in the kept frame, {shown:F3} refitted");

        Assert.True(cutOff > 1.0, $"the control: {cutOff:F3}");
        Assert.True(shown <= 1.0, $"{shown:F3}");

        // A refitted camera is no longer one turned by hand: the next edit refits as any does,
        // and zoomed in it still grows to hold a watched packet, as a camera opened at these
        // angles and never turned does.
        var next = new ViewportCamera(scene, before.View);
        next.KeepZoomFrom(refitted);

        Assert.Equal(new ViewportCamera(scene, before.View).Matrix(1.6), next.Matrix(1.6));

        var opened = new ViewportCamera(longer, before.View);
        var drifting = Scene(Rod() with { VerticesMm = [.. Rod().VerticesMm.Select(v => 2.0 * v)] }, Shell(200.0, 300.0));

        opened.ZoomAbout(2.0, 0.0, 0.0);
        refitted.ZoomAbout(2.0, 0.0, 0.0);

        Assert.Equal(opened.Take(drifting), refitted.Take(drifting));
        Assert.True(refitted.Framing.HalfWidthMm > 1.5 * new ViewportCamera(longer, before.View).Framing.HalfWidthMm);

        // Moved across the screen without zooming is looking at a part too, and is kept.
        before.PanBy(0.3, 0.0);

        var moved = new ViewportCamera(longer, before.View);
        moved.KeepZoomFrom(before);

        Assert.Equal(before.Matrix(1.6)[..2], moved.Matrix(1.6)[..2]);
        Assert.Equal(before.Matrix(1.6)[12..14], moved.Matrix(1.6)[12..14]);
    }

    /// <summary>
    /// A watched run leaves a view that was turned by hand and zoomed in on a part where it
    /// is across the screen, and still keeps its packet between the near and far planes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Turned half way round about one end of the rod, the frame is centered a rod's length
    /// from the rod's middle. Growing it to hold a run's frame is a union with a box round
    /// the instrument, which is twice as wide and centered between the two: the picture
    /// shrank and the end the person had zoomed in on moved. The control is the same turn
    /// with no zoom, where the frame does grow, since that person is looking at all of it.
    /// </para>
    /// <para>
    /// The packet is put half a meter away along the line of sight, further than the frame's
    /// depth reaches, so the second half fails for a camera that changed nothing at all.
    /// </para>
    /// </remarks>
    [Fact]
    public void AWatchedRunLeavesAZoomedTurnedViewWhereItIs()
    {
        var far = new DensityShell(
            DensityPerCubicMeter: 1e10,
            DecadesBelowPeak: 0,
            VerticesMm: [-40.0, -1.0, 500.0, -30.0, -1.0, 500.0, -30.0, 1.0, 500.0, -40.0, 1.0, 500.0],
            Normals: [.. Enumerable.Repeat(0.0, 12)],
            Triangles: [0, 1, 2, 0, 2, 3]);

        var scene = Scene(Rod(), density: null);
        var running = Scene(Rod(), far);
        var end = (X: 50.0, Y: 0.0, Z: 0.0);

        var camera = new ViewportCamera(scene, Side);
        camera.ZoomAbout(6.0, 0.9, 0.0);
        camera.Orbit(180.0, 0.0, end);

        var before = camera.Matrix(1.6);

        camera.Take(running);

        var after = camera.Matrix(1.6);

        foreach (var column in new[] { 0, 4, 8, 12 })
        {
            Assert.Equal(before[column], after[column]);
            Assert.Equal(before[column + 1], after[column + 1]);
        }

        foreach (var index in Enumerable.Range(0, 4))
        {
            var z = (after[2] * far.VerticesMm[3 * index]) + (after[6] * far.VerticesMm[(3 * index) + 1])
                + (after[10] * far.VerticesMm[(3 * index) + 2]) + after[14];
            var was = (before[2] * far.VerticesMm[3 * index]) + (before[6] * far.VerticesMm[(3 * index) + 1])
                + (before[10] * far.VerticesMm[(3 * index) + 2]) + before[14];

            Assert.True(Math.Abs(was) > 1.0, $"the control: the packet was at clip depth {was:F2} before");
            Assert.InRange(z, -1.0, 1.0);
        }

        // Fit is how the rest is asked for, and it holds the packet the run drifted into.
        var fitted = camera.Fit();

        Assert.True(fitted.HalfDepthMm > 200.0 || fitted.HalfWidthMm > 200.0 || fitted.HalfHeightMm > 200.0);

        // The control: turned the same way and not zoomed, the frame grows to hold the run.
        var whole = new ViewportCamera(scene, Side);
        whole.Orbit(180.0, 0.0, end);

        var narrow = whole.Framing.HalfWidthMm;
        var grown = whole.Take(running).HalfWidthMm;

        output.WriteLine($"not zoomed, the frame's half-width went from {narrow:F1} to {grown:F1} mm");

        Assert.True(grown > 1.5 * narrow, $"{narrow:F1} to {grown:F1}");
    }

    /// <summary>A box dragged over the picture is enlarged until it fills the viewport.</summary>
    /// <remarks>
    /// The middle of the box goes to the middle of the screen, the side that binds reaches the
    /// edges exactly and the other side stays inside. Checked on the model points that were
    /// drawn at the box's corners, found by inverting the matrix before the zoom.
    /// </remarks>
    [Theory]
    [InlineData(-0.5, 0.1, 0.0, 0.3, 4.0)]
    [InlineData(0.2, -0.9, 0.4, 0.1, 2.0)]
    [InlineData(0.6, 0.6, -0.4, -0.4, 2.0)]
    public void ABoxIsEnlargedUntilItFillsTheViewport(double x0, double y0, double x1, double y1, double factor)
    {
        var camera = new ViewportCamera(Scene(Rod(), density: null), Iso);
        camera.ZoomAbout(1.5, -0.3, 0.2);

        var matrix = camera.Matrix(1.6);
        var first = ViewportPick.Unproject(matrix, x0, y0, 0.0);
        var second = ViewportPick.Unproject(matrix, x1, y1, 0.0);
        var zoomBefore = camera.Zoom;

        Assert.True(camera.ZoomTo(x0, y0, x1, y1));

        var a = Clip(camera.Matrix(1.6), first);
        var b = Clip(camera.Matrix(1.6), second);

        output.WriteLine($"corners now at ({a.X:F4}, {a.Y:F4}) and ({b.X:F4}, {b.Y:F4}), zoom {camera.Zoom / zoomBefore:F4}x");

        Assert.Equal(factor, camera.Zoom / zoomBefore, 10);
        Assert.Equal(0.0, a.X + b.X, 10);
        Assert.Equal(0.0, a.Y + b.Y, 10);
        Assert.Equal(1.0, Math.Max(Math.Abs(a.X), Math.Abs(a.Y)), 10);
        Assert.InRange(Math.Min(Math.Abs(a.X), Math.Abs(a.Y)), 0.0, 1.0);
    }

    /// <summary>A box with no width or no height changes nothing.</summary>
    [Fact]
    public void ABoxWithNoSizeChangesNothing()
    {
        var camera = new ViewportCamera(Scene(Rod(), density: null), Iso);
        camera.ZoomAbout(3.0, 0.1, 0.1);

        var before = camera.Matrix(1.6);

        Assert.False(camera.ZoomTo(0.2, 0.2, 0.2, 0.7));
        Assert.False(camera.ZoomTo(0.2, 0.2, 0.9, 0.2));
        Assert.False(camera.ZoomTo(double.NaN, 0.2, 0.9, 0.5));
        Assert.Equal(before, camera.Matrix(1.6));
    }

    /// <summary>A double click brings the spot to the middle and enlarges it, within the zoom's bounds.</summary>
    [Fact]
    public void CenteringBringsTheSpotToTheMiddle()
    {
        var camera = new ViewportCamera(Scene(Rod(), density: null), Iso);
        camera.PanBy(0.1, -0.2);

        var spot = ViewportPick.Unproject(camera.Matrix(1.6), 0.45, -0.35, 0.0);
        var other = ViewportPick.Unproject(camera.Matrix(1.6), 0.55, -0.35, 0.0);

        camera.CenterOn(0.45, -0.35, 2.5);

        var middle = Clip(camera.Matrix(1.6), spot);
        var beside = Clip(camera.Matrix(1.6), other);

        Assert.Equal(0.0, middle.X, 10);
        Assert.Equal(0.0, middle.Y, 10);
        Assert.Equal(0.25, beside.X, 10);
        Assert.Equal(2.5, camera.Zoom, 12);

        // Bounded as the wheel is: asking for a millionfold stops at ten thousand.
        camera.CenterOn(0.0, 0.0, 1e6);

        Assert.Equal(1e4, camera.Zoom, 6);
        Assert.Equal(0.0, Clip(camera.Matrix(1.6), spot).X, 6);
    }

    private static (double X, double Y) Clip(double[] m, (double X, double Y, double Z) p) =>
        ((m[0] * p.X) + (m[4] * p.Y) + (m[8] * p.Z) + m[12],
         (m[1] * p.X) + (m[5] * p.Y) + (m[9] * p.Z) + m[13]);

    private static (double X, double Y, double Z)[] RodCorners() =>
    [
        (-50.0, -1.0, -1.0), (50.0, -1.0, -1.0), (50.0, 1.0, -1.0), (-50.0, 1.0, -1.0),
        (-50.0, -1.0, 1.0), (50.0, -1.0, 1.0), (50.0, 1.0, 1.0), (-50.0, 1.0, 1.0),
    ];

    private static ConductorSurface Rod() =>
        new(
            Name: "rod",
            PotentialVolts: 0.0,
            DriveAmplitudeVolts: 0.0,
            VerticesMm: [.. RodCorners().SelectMany(c => new[] { c.X, c.Y, c.Z })],
            Normals: [.. Enumerable.Repeat(0.0, 24)],
            Triangles: [0, 1, 2, 0, 2, 3]);

    private static DensityShell Shell(double low, double high) =>
        new(
            DensityPerCubicMeter: 1e10,
            DecadesBelowPeak: 0,
            VerticesMm: [low, -1.0, -1.0, high, -1.0, -1.0, high, 1.0, 1.0, low, 1.0, 1.0],
            Normals: [.. Enumerable.Repeat(0.0, 12)],
            Triangles: [0, 1, 2, 0, 2, 3]);

    private static ConductorSurface Box(double low, double high) =>
        new(
            Name: "box",
            PotentialVolts: 0.0,
            DriveAmplitudeVolts: 0.0,
            VerticesMm:
            [
                low, low, low, high, low, low, high, high, low, low, high, low,
                low, low, high, high, low, high, high, high, high, low, high, high,
            ],
            Normals: [.. Enumerable.Repeat(0.0, 24)],
            Triangles: [0, 1, 2, 0, 2, 3]);

    private static ViewportOutcome Scene(ConductorSurface conductor, DensityShell? density) =>
        new(
            ModelPath: "probe.json",
            Trajectories: [],
            ProducesTrajectories: density is null,
            LowestEnergyEv: null,
            HighestEnergyEv: null,
            Conductors: [conductor],
            Equipotentials: [],
            LowestPotentialVolts: null,
            HighestPotentialVolts: null,
            Density: density is null ? [] : [density],
            PeakDensityPerCubicMeter: null,
            DensityAtUs: null,
            Ends: null,
            Warnings: Array.Empty<ValidityWarning>());
}
