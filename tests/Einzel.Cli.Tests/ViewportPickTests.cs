using Einzel.Commands;
using Einzel.Core.Results;
using Einzel.Render;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// What a person is pointing at in the picture, which is what the camera turns about.
/// </summary>
/// <remarks>
/// <para>
/// The expectations are points written down in the test and the rasterizer's own picture of
/// the same layers: which of two surfaces is in front is read off a drawn pixel, so the pick
/// is held to what is seen and not to a second statement of the camera's depth convention.
/// </para>
/// </remarks>
public sealed class ViewportPickTests(ITestOutputHelper output)
{
    private static readonly (double Azimuth, double Elevation) Side = ViewportPicture.Views["side"];
    private static readonly (double Azimuth, double Elevation) Iso = ViewportPicture.Views["iso"];

    /// <summary>Pointing at a place on a surface gives that place.</summary>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-7.25, 2.5)]
    [InlineData(9.0, -2.75)]
    public void ThePointUnderTheCursorIsThePointDrawnThere(double x, double y)
    {
        var scene = Scene(Plate("plate", 100.0, 3.0, -10.0, 10.0, -3.0, 3.0));
        var picture = ViewportPicture.Compose(scene);

        foreach (var view in new[] { Side, Iso, (Azimuth: 133.0, Elevation: -41.0) })
        {
            var camera = new ViewportCamera(scene, view);
            camera.ZoomAbout(1.7, 0.2, -0.1);
            camera.PanBy(0.05, 0.02);

            var matrix = camera.Matrix(1.5);
            var (clipX, clipY) = Clip(matrix, (x, y, 3.0));

            var picked = camera.Pick(picture, 1.5, clipX, clipY);

            output.WriteLine($"view {view}: picked {picked.PointMm} on {picked.Layer}");

            Assert.True(picked.OnSurface);
            Assert.Equal("conductors", picked.Layer);
            Assert.Equal(0, picked.Mesh);
            Assert.Equal(x, picked.PointMm.X, 9);
            Assert.Equal(y, picked.PointMm.Y, 9);
            Assert.Equal(3.0, picked.PointMm.Z, 9);
        }
    }

    /// <summary>Of two surfaces one behind the other, the one picked is the one drawn.</summary>
    /// <remarks>
    /// <para>
    /// Which is in front is asked of the rasterizer: the two plates are drawn together and
    /// each alone, and the plate whose own picture has the same middle pixel as the picture
    /// of both is the one in front. The pick must name that plate. Looked at from the other
    /// side the answer has to change, which is the control: a pick that always took the first
    /// mesh, or the larger depth, passes one of the two views and not both.
    /// </para>
    /// </remarks>
    [Fact]
    public void OfTwoSurfacesTheOneDrawnInFrontIsPicked()
    {
        var scene = Scene(
            Plate("near", 100.0, 5.0, -10.0, 10.0, -3.0, 3.0),
            Plate("far", -100.0, 0.0, -10.0, 10.0, -3.0, 3.0));

        var metal = ViewportPicture.Compose(scene).Single(layer => layer.Name == "conductors");
        var seen = new List<int>();

        foreach (var view in new[] { Side, (Azimuth: Side.Azimuth + 180.0, Side.Elevation) })
        {
            var camera = new ViewportCamera(scene, view);
            var matrix = camera.Matrix(1.5);

            byte[] Draw(IReadOnlyList<PictureMesh> meshes) => Rasterizer.Draw(
                [StillCommand.Raster(metal with { Meshes = meshes })],
                matrix,
                new RasterLighting(ViewportPicture.Brightness, ViewportPicture.LineBrightness),
                ColorRamp.Ground,
                300,
                200);

            static (byte, byte, byte) Middle(byte[] rgb) =>
                (rgb[3 * ((100 * 300) + 150)], rgb[(3 * ((100 * 300) + 150)) + 1], rgb[(3 * ((100 * 300) + 150)) + 2]);

            var both = Middle(Draw(metal.Meshes));
            var first = Middle(Draw([metal.Meshes[0]]));
            var second = Middle(Draw([metal.Meshes[1]]));

            Assert.NotEqual(first, second);

            var drawn = both == first ? 0 : 1;

            Assert.Equal(drawn == 0 ? first : second, both);

            var picked = camera.Pick([metal], 1.5, 0.0, 0.0);

            output.WriteLine($"view {view}: drawn in front is mesh {drawn}, picked mesh {picked.Mesh} at z = {picked.PointMm.Z}");

            Assert.True(picked.OnSurface);
            Assert.Equal(drawn, picked.Mesh);
            Assert.Equal(drawn == 0 ? 5.0 : 0.0, picked.PointMm.Z, 9);

            seen.Add(drawn);
        }

        Assert.Equal(2, seen.Distinct().Count());
    }

    /// <summary>
    /// Pointing at empty space gives the place on the line of sight at the depth of whatever
    /// is drawn nearest the cursor.
    /// </summary>
    /// <remarks>
    /// Two plates side by side at different depths, seen from the side so that depth is z.
    /// In the gap between them, nearer the left plate the point is at the left plate's depth
    /// and nearer the right plate at the right one's. A fallback to one fixed depth gives the
    /// same z both times.
    /// </remarks>
    [Fact]
    public void PointingAtEmptySpaceTakesTheDepthOfWhatIsNearest()
    {
        var scene = Scene(
            Plate("left", 100.0, 0.0, -10.0, -2.0, -3.0, 3.0),
            Plate("right", -100.0, 8.0, 2.0, 10.0, -3.0, 3.0));

        var picture = ViewportPicture.Compose(scene);
        var camera = new ViewportCamera(scene, Side);
        var matrix = camera.Matrix(1.5);

        foreach (var (x, depth) in new[] { (-1.0, 0.0), (1.0, 8.0) })
        {
            var (clipX, clipY) = Clip(matrix, (x, 0.5, 0.0));
            var picked = camera.Pick(picture, 1.5, clipX, clipY);

            output.WriteLine($"at x = {x}: {picked.PointMm}, on a surface {picked.OnSurface}");

            Assert.False(picked.OnSurface);
            Assert.Null(picked.Layer);
            Assert.Equal(x, picked.PointMm.X, 9);
            Assert.Equal(0.5, picked.PointMm.Y, 9);
            Assert.Equal(depth, picked.PointMm.Z, 9);
        }
    }

    /// <summary>A drawn line counts as something near, though a line is never hit.</summary>
    /// <remarks>
    /// A model with no electrodes is drawn as its flight paths alone, and a person turning
    /// that picture is looking at the paths.
    /// </remarks>
    [Fact]
    public void ALineNearTheCursorGivesItsDepth()
    {
        var path = new PictureLine([-10.0, 0.0, 7.0, 10.0, 0.0, 7.0], 0.0, 0.0, 0.0);
        var picture = new[] { new PictureLayer("paths", [], [path], 1.0, WritesDepth: true) };
        var matrix = new Framing((0.0, 0.0, 0.0), 10.0, 5.0, 10.0, 0.0, 0.0).Matrix(1.5);

        var picked = ViewportPick.At(picture, matrix, 1.5, 0.0, 0.0, (0.0, 0.0, -3.0));

        Assert.False(picked.OnSurface);
        Assert.Equal(7.0, picked.PointMm.Z, 9);
    }

    /// <summary>Nearest means nearest on the screen, in pixels, in a window that is not square.</summary>
    /// <remarks>
    /// Clip coordinates run two units across a window whatever its shape, so in a window half
    /// again as wide as it is tall a tenth of a unit across is more pixels than an eighth of a
    /// unit up. A point 0.10 across is the nearer in clip units and the farther on screen.
    /// </remarks>
    [Fact]
    public void NearestIsMeasuredInPixels()
    {
        // This frame draws x at 1/10.8 and y at 1/7.2 of a clip unit a millimeter.
        var matrix = new Framing((0.0, 0.0, 0.0), 10.0, 5.0, 10.0, 0.0, 0.0).Matrix(1.5);

        var across = new PictureLine([1.08, 0.0, 3.0, 9.0, 0.0, 3.0], 0.0, 0.0, 0.0);
        var up = new PictureLine([0.0, 0.864, -4.0, 0.0, 4.0, -4.0], 0.0, 0.0, 0.0);
        var picture = new[] { new PictureLayer("paths", [], [across, up], 1.0, WritesDepth: true) };

        Assert.Equal(0.10, (matrix[0] * 1.08) + matrix[12], 12);
        Assert.Equal(0.12, (matrix[5] * 0.864) + matrix[13], 12);

        var picked = ViewportPick.At(picture, matrix, 1.5, 0.0, 0.0, (0.0, 0.0, 0.0));

        Assert.Equal(-4.0, picked.PointMm.Z, 9);
    }

    /// <summary>With nothing drawn in view, the depth is the middle of the scene's.</summary>
    [Fact]
    public void WithNothingInViewTheDepthIsTheMiddleOfTheScene()
    {
        var scene = Scene(
            Plate("left", 100.0, 0.0, -10.0, -2.0, -3.0, 3.0),
            Plate("right", -100.0, 8.0, 2.0, 10.0, -3.0, 3.0));

        var camera = new ViewportCamera(scene, Side);

        // Turned a quarter turn about one point and back about another: the side view again,
        // with the frame's center carried away from the middle of the scene, so that the
        // middle of the scene and the middle of the frame are different depths.
        camera.Orbit(90.0, 0.0, (-10.0, 0.0, 0.0));
        camera.Orbit(-90.0, 0.0, (10.0, 0.0, 8.0));

        Assert.Equal(Side, camera.View);
        Assert.True(Math.Abs(camera.Framing.CenterMm.Z - 4.0) > 5.0, $"{camera.Framing.CenterMm}");

        // Far into empty space, so that neither plate is on screen.
        camera.ZoomAbout(4000.0, 0.0, 0.0);

        var picked = camera.Pick(ViewportPicture.Compose(scene), 1.5, 0.3, -0.2);

        output.WriteLine($"picked {picked.PointMm}");

        Assert.False(picked.OnSurface);
        Assert.Equal(4.0, picked.PointMm.Z, 9);

        var (clipX, clipY) = Clip(camera.Matrix(1.5), picked.PointMm);

        Assert.Equal(0.3, clipX, 9);
        Assert.Equal(-0.2, clipY, 9);
    }

    /// <summary>A layer that is not drawn is not picked, and a surface outside the frame's depth is not either.</summary>
    [Fact]
    public void WhatIsNotDrawnIsNotPicked()
    {
        var mesh = new PictureMesh(
            [-5.0, -5.0, 2.0, 5.0, -5.0, 2.0, 5.0, 5.0, 2.0, -5.0, 5.0, 2.0],
            [.. Enumerable.Repeat(0.0, 12)],
            [0, 1, 2, 0, 2, 3],
            1.0, 0.0, 0.0);

        var framing = new Framing((0.0, 0.0, 0.0), 10.0, 5.0, 10.0, 0.0, 0.0);
        var matrix = framing.Matrix(1.5);

        var shown = ViewportPick.At(
            [new PictureLayer("conductors", [mesh], [], 1.0, WritesDepth: true)], matrix, 1.5, 0.0, 0.0, (0.0, 0.0, 0.0));
        var hidden = ViewportPick.At(
            [new PictureLayer("conductors", [mesh], [], 0.0, WritesDepth: true)], matrix, 1.5, 0.0, 0.0, (0.0, 0.0, 0.0));

        Assert.True(shown.OnSurface);
        Assert.Equal(2.0, shown.PointMm.Z, 9);
        Assert.False(hidden.OnSurface);

        // The same surface a kilometer nearer the viewer than the frame reaches.
        var beyond = mesh with { VerticesMm = [-5.0, -5.0, 1e6, 5.0, -5.0, 1e6, 5.0, 5.0, 1e6, -5.0, 5.0, 1e6] };

        Assert.False(ViewportPick.At(
            [new PictureLayer("conductors", [beyond], [], 1.0, WritesDepth: true)], matrix, 1.5, 0.0, 0.0, (0.0, 0.0, 0.0)).OnSurface);
    }

    /// <summary>Unprojecting undoes the camera's matrix.</summary>
    [Fact]
    public void UnprojectingIsTheInverseOfDrawing()
    {
        var matrix = new Framing((3.0, -2.0, 11.0), 40.0, 7.0, 25.0, 37.0, 19.0).Matrix(1.3);
        var random = new Random(11);
        var worst = 0.0;

        for (var trial = 0; trial < 200; trial++)
        {
            var point = (
                X: (random.NextDouble() * 200.0) - 100.0,
                Y: (random.NextDouble() * 200.0) - 100.0,
                Z: (random.NextDouble() * 200.0) - 100.0);

            var clipZ = (matrix[2] * point.X) + (matrix[6] * point.Y) + (matrix[10] * point.Z) + matrix[14];
            var (clipX, clipY) = Clip(matrix, point);
            var back = ViewportPick.Unproject(matrix, clipX, clipY, clipZ);

            worst = Math.Max(worst, Math.Max(
                Math.Abs(back.X - point.X), Math.Max(Math.Abs(back.Y - point.Y), Math.Abs(back.Z - point.Z))));
        }

        output.WriteLine($"worst over 200 points: {worst:E2} mm");

        Assert.True(worst < 1e-9, $"{worst:E3}");
    }

    private static (double X, double Y) Clip(double[] m, (double X, double Y, double Z) p) =>
        ((m[0] * p.X) + (m[4] * p.Y) + (m[8] * p.Z) + m[12],
         (m[1] * p.X) + (m[5] * p.Y) + (m[9] * p.Z) + m[13]);

    /// <summary>A flat plate at one z, facing along z.</summary>
    private static ConductorSurface Plate(
        string name, double volts, double z, double lowX, double highX, double lowY, double highY) =>
        new(
            Name: name,
            PotentialVolts: volts,
            DriveAmplitudeVolts: 0.0,
            VerticesMm: [lowX, lowY, z, highX, lowY, z, highX, highY, z, lowX, highY, z],
            Normals: [0.0, 0.0, 1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 1.0],
            Triangles: [0, 1, 2, 0, 2, 3]);

    private static ViewportOutcome Scene(params ConductorSurface[] conductors) =>
        new(
            ModelPath: "probe.json",
            Trajectories: [],
            ProducesTrajectories: true,
            LowestEnergyEv: null,
            HighestEnergyEv: null,
            Conductors: conductors,
            Equipotentials: [],
            LowestPotentialVolts: null,
            HighestPotentialVolts: null,
            Density: [],
            PeakDensityPerCubicMeter: null,
            DensityAtUs: null,
            Ends: null,
            Warnings: Array.Empty<ValidityWarning>());
}
