using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Render;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A cross-section's conductors are drawn with the outline of each open end, so a picture
/// taken straight along z has the electrodes in it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The defect.</b> A cross-section's conductor is a prism extruded along z with no caps,
/// because the model has no ends. Seen exactly along z a wall with no cap has no projected
/// area, so <c>einzel render still --view side</c> of the rectilinear trap drew two thousand
/// flights, the field, and no metal at all.
/// </para>
/// <para>
/// <b>What is asserted</b> is geometry against the template's own declared numbers and the
/// electrode's own signed distance: each plate's rim is its rectangle, at both ends of the
/// depth it is drawn over, closed, and made of the very points its walls end on. Then pixels:
/// a still along z has the outline where the declared rectangle projects, and the same
/// picture rasterized without the rims has bare ground there.
/// </para>
/// <para>
/// A solid of revolution and a surface extracted from a volume are closed, and have none.
/// </para>
/// </remarks>
public sealed class ViewportRimTests(ITestOutputHelper output) : IDisposable
{
    // The rectilinear trap as shipped, in millimeters: an inscribed radius of 2, plates 1
    // thick, corner gaps of 0.4 and a slot 1 wide in the front plate.
    private static readonly (string Name, double MinX, double MaxX, double MinY, double MaxY)[] Plates =
    [
        ("sidePlateXPlus", 2.0, 3.0, -3.0, 3.0),
        ("sidePlateXMinus", -3.0, -2.0, -3.0, 3.0),
        ("backPlate", -1.6, 1.6, -3.0, -2.0),
        ("frontPlateLeft", -1.6, -0.5, 2.0, 3.0),
        ("frontPlateRight", 0.5, 1.6, 2.0, 3.0),
    ];

    // The planar mirror pair as shipped, in millimeters.
    private const double CapX = -90.0;
    private const double MidPlane = 383.5;
    private const double HalfGap = 15.0;

    // The viewport traces a conductor on this many columns across its solve's domain, with
    // rows in proportion, and marching squares puts a point within one such step of the
    // surface.
    private const int Columns = 240;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-viewport-rim", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Each plate of the trap has two rims, one at each end of the depth it is drawn over, and
    /// each is the plate's own rectangle, closed.
    /// </summary>
    [Fact]
    public void EachPlateHasItsOutlineAtBothEndsOfItsDrawnDepth()
    {
        var path = Trap();
        var scene = ViewportCommand.Execute(path);
        var solve = Compile(path).Fields.Select(f => f.Solve).Single(s => s is not null)!;
        var step = StepMm(solve);

        foreach (var (name, minX, maxX, minY, maxY) in Plates)
        {
            var plate = Assert.Single(scene.Conductors, c => c.Name == name);
            var electrode = Assert.Single(solve.Electrodes, e => e.Name == name);
            var vertices = Vertices(plate.VerticesMm).ToList();
            var (nearZ, farZ) = (vertices.Min(v => v.Z), vertices.Max(v => v.Z));

            Assert.True(farZ > nearZ, $"{name} is drawn over no depth");

            // One closed rectangle, so one run, so two rims: the near end's and the far end's.
            Assert.Equal(2, plate.RimsMm.Count);

            var near = Vertices(plate.RimsMm[0]).ToList();
            var far = Vertices(plate.RimsMm[1]).ToList();

            Assert.All(near, p => Assert.Equal(nearZ, p.Z));
            Assert.All(far, p => Assert.Equal(farZ, p.Z));

            // The same outline at both ends.
            Assert.Equal(near.Select(p => (p.X, p.Y)), far.Select(p => (p.X, p.Y)));

            // Closed: the last point is the first again, with a rectangle's worth between.
            Assert.True(near.Count >= 5, $"{name}'s rim has {near.Count} points");
            Assert.Equal(near[0], near[^1]);

            // On the electrode's own surface, to the step the outline was traced at.
            var furthest = near.Max(p => Math.Abs(electrode.SignedDistance(p.X * 1e-3, p.Y * 1e-3)) * 1e3);

            Assert.True(furthest <= step, $"{name}'s rim strays {furthest:F4} mm from its surface, with a step of {step:F4} mm");

            // All of it: the rim reaches each declared face, and its length is the rectangle's
            // perimeter less what marching squares cuts from four corners.
            Assert.Equal(minX, near.Min(p => p.X), 9);
            Assert.Equal(maxX, near.Max(p => p.X), 9);
            Assert.Equal(minY, near.Min(p => p.Y), 9);
            Assert.Equal(maxY, near.Max(p => p.Y), 9);

            var perimeter = 2.0 * ((maxX - minX) + (maxY - minY));
            var length = Length(near);

            Assert.InRange(length, perimeter - (4.0 * step), perimeter + 1e-9);

            // And the rim is the edge of the wall it ends: its points are exactly the
            // prism's vertices at that depth, no more and no fewer.
            foreach (var (rim, z) in new[] { (near, nearZ), (far, farZ) })
            {
                var wall = vertices.Where(v => v.Z == z).Select(v => (v.X, v.Y)).ToHashSet();

                Assert.True(wall.SetEquals(rim.Select(p => (p.X, p.Y))), $"{name}'s rim at z = {z:F3} mm is not its wall's edge");
            }

            output.WriteLine(
                $"{name,-16} rims at z = {nearZ:F3} and {farZ:F3} mm, {near.Count} points, "
                + $"length {length:F4} of a {perimeter:F1} mm perimeter, within {furthest:E1} mm of the surface");
        }

        Assert.Equal(2 * Plates.Length, ViewportPicture.Rims(scene).Count);
    }

    /// <summary>
    /// The composed picture, which the window and a still both draw, has the rims in it:
    /// drawn before the metal, opaque and into depth, each in its own conductor's color
    /// darkened.
    /// </summary>
    [Fact]
    public void ThePictureCarriesTheRimsBeforeTheMetalInTheMetalsOwnColor()
    {
        var scene = ViewportCommand.Execute(Trap());

        foreach (var opacity in new[] { 1.0, ViewportPicture.SeeThroughOpacity })
        {
            var picture = ViewportPicture.Compose(scene, opacity);
            var names = picture.Select(layer => layer.Name).ToList();
            var rims = Assert.Single(picture, layer => layer.Name == "rims");
            var metal = Assert.Single(picture, layer => layer.Name == "conductors");

            // Before the metal, so the strict depth test keeps the line where the wall it
            // ends is no nearer; opaque and unbiased whatever the metal's opacity.
            Assert.True(names.IndexOf("rims") < names.IndexOf("conductors"), string.Join(", ", names));
            Assert.Equal(1.0, rims.Alpha);
            Assert.True(rims.WritesDepth);
            Assert.Equal(0.0, rims.DepthBias);
            Assert.Empty(rims.Meshes);

            // Exactly the lines made for it.
            var made = ViewportPicture.Rims(scene);

            Assert.Equal(made.Count, rims.Lines.Count);

            for (var k = 0; k < made.Count; k++)
            {
                Assert.Same(made[k].PointsMm, rims.Lines[k].PointsMm);
                Assert.Equal((made[k].R, made[k].G, made[k].B), (rims.Lines[k].R, rims.Lines[k].G, rims.Lines[k].B));
            }

            // Two for each conductor, in the conductors' order, the conductor's own rims in
            // its own face's color darkened.
            Assert.Equal(scene.Conductors.Count, metal.Meshes.Count);
            Assert.Equal(2 * scene.Conductors.Count, rims.Lines.Count);

            for (var c = 0; c < scene.Conductors.Count; c++)
            {
                var face = metal.Meshes[c];

                for (var end = 0; end < 2; end++)
                {
                    var line = rims.Lines[(2 * c) + end];

                    Assert.Same(scene.Conductors[c].RimsMm[end], line.PointsMm);
                    Assert.Equal(
                        (ViewportPicture.RimShade * face.R, ViewportPicture.RimShade * face.G, ViewportPicture.RimShade * face.B),
                        (line.R, line.G, line.B));
                }
            }
        }

        // The back plate at a kilovolt and four grounded plates: two colors, neither the ink
        // the source and the detector are marked in.
        var colors = ViewportPicture.Rims(scene).Select(line => (line.R, line.G, line.B)).Distinct().ToList();

        Assert.Equal(2, colors.Count);
        Assert.DoesNotContain(ScaleIndicator.Ink, colors);

        // And the shade is under that of any face square to an axis, so the edge of an open
        // end shows against the walls either side of it, while staying well above black.
        var rim = ViewportPicture.RimShade * ViewportPicture.LineBrightness;
        var darkestFace = new[] { (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0) }
            .Min(n => ViewportPicture.Brightness(n.Item1, n.Item2, n.Item3));

        Assert.True(rim < 0.85 * darkestFace, $"a rim is drawn at {rim:F3} of its color and the darkest axis face at {darkestFace:F3}");
        Assert.True(rim > 0.3, $"a rim at {rim:F3} of its color is too near black to keep its hue");
    }

    /// <summary>
    /// A still taken straight along z has each plate's outline where the declared rectangle
    /// projects, in that plate's rim color - and the same picture without the rims has bare
    /// ground there.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The points are the middles of the plates' outward faces, from the template's own
    /// numbers, carried through the framing the still uses. They are where nothing else is
    /// drawn: the ions and the contours are inside the trap and above its slot.
    /// </para>
    /// <para>
    /// <b>The control is the same composition rasterized with the rims left out</b>, which is
    /// what the picture was before: every pixel around every point is the ground's white. The
    /// rasterizing done here is first held to the file's own bytes, so the control is the
    /// still less one layer and not some other picture.
    /// </para>
    /// </remarks>
    [Fact]
    public void AStillAlongTheAxisShowsThePlatesAsTheirOutlines()
    {
        var model = Trap();
        var png = Path.Combine(_root, "figures", "trap-along-z.png");

        var (code, stdout, stderr) = Cli(
            "render", "still", model, "--view", "side", "--no-scale", "--out", png,
            "--width-px", "900", "--height-px", "600", "--project", _root);

        Assert.True(code == 0, stdout + stderr);

        var (width, height, still) = RenderStillTests.Decode(File.ReadAllBytes(png));
        var scene = ViewportCommand.Execute(model);
        var (azimuth, elevation) = ViewportPicture.Views["side"];
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix((double)width / height);
        var layers = ViewportPicture.Compose(scene);

        byte[] Draw(IEnumerable<PictureLayer> drawn) => Rasterizer.Draw(
            [.. drawn.Select(StillCommand.Raster)],
            matrix,
            new RasterLighting(ViewportPicture.Brightness, ViewportPicture.LineBrightness),
            ColorRamp.Ground,
            width,
            height,
            overlay: new RasterOverlay(
                [.. ViewportPicture.StopCrosses(scene, matrix, width, height)
                    .Select(c => new OverlayStroke(c.PointsPx, c.R, c.G, c.B, ViewportPicture.StopLineWidthPx))],
                [],
                ScaleIndicator.LineWidthPx));

        // The stop marks are drawn over the finished picture, as the still draws them.
        Assert.Equal(still, Draw(layers));

        var bare = Draw(layers.Where(layer => layer.Name != "rims"));
        var metal = layers.Single(layer => layer.Name == "conductors").Meshes;

        // The middle of each plate's outward faces: (plate, x, y).
        (string Plate, double X, double Y)[] points =
        [
            ("sidePlateXPlus", 3.0, 0.0), ("sidePlateXPlus", 2.5, 3.0), ("sidePlateXPlus", 2.5, -3.0),
            ("sidePlateXMinus", -3.0, 0.0), ("sidePlateXMinus", -2.5, 3.0), ("sidePlateXMinus", -2.5, -3.0),
            ("backPlate", 0.0, -3.0),
            ("frontPlateLeft", -1.05, 3.0),
            ("frontPlateRight", 1.05, 3.0),
        ];

        foreach (var (plate, x, y) in points)
        {
            var index = scene.Conductors.ToList().FindIndex(c => c.Name == plate);
            var face = metal[index];
            var shade = ViewportPicture.RimShade * ViewportPicture.LineBrightness;
            var expected = (R: Byte(shade * face.R), G: Byte(shade * face.G), B: Byte(shade * face.B));

            var (px, py) = RenderStillTests.Pixel(matrix, x, y, 0.0, width, height);
            var nearest = int.MaxValue;

            for (var dy = -2; dy <= 2; dy++)
            {
                for (var dx = -2; dx <= 2; dx++)
                {
                    var (r, g, b) = RenderStillTests.At(still, width, px + dx, py + dy);

                    nearest = Math.Min(nearest, Math.Max(Math.Abs(r - expected.R), Math.Max(Math.Abs(g - expected.G), Math.Abs(b - expected.B))));

                    // What the picture was: nothing drawn here at all.
                    Assert.Equal((255, 255, 255), RenderStillTests.At(bare, width, px + dx, py + dy));
                }
            }

            output.WriteLine(
                $"{plate,-16} ({x,5:F2}, {y,5:F2}) mm lands at pixel ({px}, {py}); the nearest pixel to "
                + $"({expected.R}, {expected.G}, {expected.B}) is {nearest} levels from it");

            Assert.True(nearest <= 12, $"{plate}'s outline is not drawn at ({px}, {py}): the nearest color is {nearest} levels from its rim's");
        }

        static int Byte(double value) => (int)Math.Round(value * 255.0);
    }

    /// <summary>
    /// In the angled view the open end facing the camera has its whole rim: the line is not
    /// lost to the wall it lies on the edge of.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A rim coincides with the end edge of its own prism, which is where two things drawn at
    /// one depth lose pixels to each other. It is drawn before the metal with a strict depth
    /// test and no bias, and this is the check that that is enough.
    /// </para>
    /// <para>
    /// <b>Every point of the end facing the camera is in view, by geometry</b>: all the metal
    /// and every flight lie within the depth the prisms are drawn over, so a ray from such a
    /// point toward the camera leaves that slab at once and nothing in it can stand in front.
    /// So the middle of every fourth segment of every plate's rim there is asked for a pixel
    /// of the rim's color. A few are allowed to be covered, since a mark may reach out of the
    /// slab. The control is the same composition without the rims, where the walls are drawn
    /// and almost no such pixel is that color.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOpenEndFacingTheCameraKeepsItsWholeRim()
    {
        const int Width = 1200;
        const int Height = 800;

        var scene = ViewportCommand.Execute(Trap());
        var (azimuth, elevation) = ViewportPicture.Views["iso"];
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix((double)Width / Height);
        var layers = ViewportPicture.Compose(scene);

        byte[] Draw(IEnumerable<PictureLayer> drawn) => Rasterizer.Draw(
            [.. drawn.Select(StillCommand.Raster)],
            matrix,
            new RasterLighting(ViewportPicture.Brightness, ViewportPicture.LineBrightness),
            ColorRamp.Ground,
            Width,
            Height);

        var with = Draw(layers);
        var bare = Draw(layers.Where(layer => layer.Name != "rims"));
        var lines = layers.Single(layer => layer.Name == "rims").Lines;

        // Smaller depth is nearer, as the rasterizer has it.
        double Depth((double X, double Y, double Z) p) => (matrix[2] * p.X) + (matrix[6] * p.Y) + (matrix[10] * p.Z) + matrix[14];

        var (asked, shown, shownBare) = (0, 0, 0);

        for (var c = 0; c < scene.Conductors.Count; c++)
        {
            var near = Vertices(scene.Conductors[c].RimsMm[0]).ToList();
            var far = Vertices(scene.Conductors[c].RimsMm[1]).ToList();
            var facing = Depth(near[0]) < Depth(far[0]) ? 0 : 1;
            var rim = facing == 0 ? near : far;
            var line = lines[(2 * c) + facing];
            var shade = ViewportPicture.LineBrightness;
            var expected = (R: Byte(shade * line.R), G: Byte(shade * line.G), B: Byte(shade * line.B));

            for (var p = 0; p + 1 < rim.Count; p += 4)
            {
                var (px, py) = RenderStillTests.Pixel(
                    matrix, 0.5 * (rim[p].X + rim[p + 1].X), 0.5 * (rim[p].Y + rim[p + 1].Y), rim[p].Z, Width, Height);

                asked++;
                shown += Near(with, px, py, expected) ? 1 : 0;
                shownBare += Near(bare, px, py, expected) ? 1 : 0;
            }
        }

        output.WriteLine($"{asked} points on the rims facing the camera: {shown} drawn in the rim's color, {shownBare} that color with the rims left out");

        Assert.True(asked > 100);
        Assert.True(shown >= 0.97 * asked, $"{shown} of {asked} points of the facing rims are drawn");
        Assert.True(shownBare <= 0.10 * asked, $"{shownBare} of {asked} points are the rim's color with no rim drawn");

        // Whether some pixel within one of a point is within a few levels of a color.
        static bool Near(byte[] rgb, int px, int py, (int R, int G, int B) color)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var (r, g, b) = RenderStillTests.At(rgb, Width, px + dx, py + dy);

                    if (Math.Abs(r - color.R) <= 6 && Math.Abs(g - color.G) <= 6 && Math.Abs(b - color.B) <= 6)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        static int Byte(double value) => (int)Math.Round(value * 255.0);
    }

    /// <summary>
    /// A rim follows the conductor as its solve holds it: ended with a face on a grounded edge
    /// of the domain, and left open against a mirror.
    /// </summary>
    /// <remarks>
    /// The einzel lens declared as a cross-section with its left edge a mirror, so one model
    /// has a bar against each kind of edge: the entrance bar runs from the mirror at x = 0,
    /// the exit bar to the grounded edge at x = 166 mm, and all three out to the grounded edge
    /// at y = 12 mm. An outline traced from the electrode as declared, and not as held, would
    /// have no segment on either grounded edge and would be open at all three.
    /// </remarks>
    [Fact]
    public void ARimEndsWhereTheSolveEndsTheConductorAndIsOpenAtAMirror()
    {
        const double Outer = 12.0;
        const double Right = 166.0;
        const double Bore = 5.0;
        const string Cylindrical = "\"symmetry\": \"cylindrical\",";

        var path = Template("einzel-lens");
        var model = File.ReadAllText(path);

        Assert.Contains(Cylindrical, model, StringComparison.Ordinal);

        File.WriteAllText(path, model.Replace(Cylindrical, "\"leftEdge\": \"neumann\",", StringComparison.Ordinal));

        var scene = ViewportCommand.Execute(path);
        var step = StepMm(Compile(path).Fields.Select(f => f.Solve).Single(s => s is not null)!);

        foreach (var (name, start, end) in new[] { ("entrance", 0.0, 30.0), ("center", 36.0, 60.0), ("exit", 66.0, 166.0) })
        {
            var bar = Assert.Single(scene.Conductors, c => c.Name == name);
            var vertices = Vertices(bar.VerticesMm).ToList();

            Assert.Equal(2, bar.RimsMm.Count);

            foreach (var flat in bar.RimsMm)
            {
                var rim = Vertices(flat).ToList();
                var z = rim[0].Z;

                // The edge of the wall it ends, whatever kind of edge the bar is against.
                Assert.True(
                    vertices.Where(v => v.Z == z).Select(v => (v.X, v.Y)).ToHashSet().SetEquals(rim.Select(p => (p.X, p.Y))),
                    $"{name}'s rim at z = {z:F3} mm is not its wall's edge");

                // How much of the rim lies along each edge of the domain.
                var onOuter = Along(rim, p => Math.Abs(p.Y - Outer) < 1e-3);
                var onRight = Along(rim, p => Math.Abs(p.X - Right) < 1e-3);
                var onMirror = Along(rim, p => Math.Abs(p.X) < 1e-3);
                var closed = rim[0] == rim[^1];

                output.WriteLine(
                    $"{name,-9} z = {z,6:F2} mm: {(closed ? "closed" : "open  ")}, {onOuter:F2} mm on y = 12, "
                    + $"{onRight:F2} mm on x = 166, {onMirror:F2} mm on the mirror");

                Assert.Equal(0.0, onMirror);

                if (name == "entrance")
                {
                    // Open, and both loose ends are on the mirror: the bar goes on across it.
                    Assert.False(closed, "the entrance bar's rim is closed across the mirror");
                    Assert.Equal(0.0, rim[0].X, 6);
                    Assert.Equal(0.0, rim[^1].X, 6);
                }
                else
                {
                    Assert.True(closed, $"{name}'s rim is open");
                }

                // Marching squares cuts each corner on the edge by a cell or so.
                Assert.InRange(onOuter, end - start - (2.0 * step), end - start);

                if (name == "exit")
                {
                    Assert.InRange(onRight, Outer - Bore - (2.0 * step), Outer - Bore);
                }
                else
                {
                    Assert.Equal(0.0, onRight);
                }
            }
        }
    }

    /// <summary>
    /// A reflected solve has the rims of both halves, and a printed board's rim is the two
    /// ends of each of its pieces, on the edge the board lies on.
    /// </summary>
    /// <remarks>
    /// The planar mirror pair: a cap on the left edge and a board along the top and the bottom,
    /// reflected about x = 383.5 mm. A board is a sheet, and a sheet seen along z is a line, so
    /// its two end edges are all there is of it from there.
    /// </remarks>
    [Fact]
    public void AReflectedSolveHasTheRimsOfBothHalvesAndABoardsRimIsItsEnds()
    {
        var scene = ViewportCommand.Execute(Template("planar-mirror-pair"));
        var half = scene.Conductors.Count / 2;

        Assert.True(half > 0 && scene.Conductors.Count == 2 * half);

        // Every piece: two rims of two points, at the two depths, and they are the piece's own
        // two ends.
        foreach (var piece in scene.Conductors)
        {
            var vertices = Vertices(piece.VerticesMm).ToList();
            var (nearZ, farZ) = (vertices.Min(v => v.Z), vertices.Max(v => v.Z));

            Assert.Equal(2, piece.RimsMm.Count);

            foreach (var (flat, z) in new[] { (piece.RimsMm[0], nearZ), (piece.RimsMm[1], farZ) })
            {
                var rim = Vertices(flat).ToList();

                Assert.Equal(2, rim.Count);
                Assert.All(rim, p => Assert.Equal(z, p.Z));
                Assert.True(vertices.Where(v => v.Z == z).Select(v => (v.X, v.Y)).ToHashSet().SetEquals(rim.Select(p => (p.X, p.Y))));
            }
        }

        // The image is the declared half's, by x -> 2p - x, piece for piece.
        for (var k = 0; k < half; k++)
        {
            var (declared, image) = (scene.Conductors[k], scene.Conductors[half + k]);

            Assert.Equal(declared.Name, image.Name);

            for (var end = 0; end < 2; end++)
            {
                var (a, b) = (Vertices(declared.RimsMm[end]).ToList(), Vertices(image.RimsMm[end]).ToList());

                Assert.Equal(a.Count, b.Count);

                for (var p = 0; p < a.Count; p++)
                {
                    Assert.Equal((2.0 * MidPlane) - a[p].X, b[p].X, 9);
                    Assert.Equal(a[p].Y, b[p].Y);
                    Assert.Equal(a[p].Z, b[p].Z);
                }
            }
        }

        // Where each board is: the top and the bottom along their whole edge in both halves,
        // the cap down the left edge and its image down the right.
        foreach (var (name, y) in new[] { ("topBoard", HalfGap), ("bottomBoard", -HalfGap) })
        {
            var ends = scene.Conductors.Where(c => c.Name == name).Select(c => Vertices(c.RimsMm[0]).ToList()).ToList();

            Assert.All(ends, rim => Assert.All(rim, p => Assert.Equal(y, p.Y, 9)));
            Assert.Equal(2.0 * (MidPlane - CapX), ends.Sum(Length), 6);
            Assert.Equal(CapX, ends.Min(rim => rim.Min(p => p.X)), 9);
            Assert.Equal((2.0 * MidPlane) - CapX, ends.Max(rim => rim.Max(p => p.X)), 9);
        }

        var caps = scene.Conductors.Where(c => c.Name == "cap").Select(c => Vertices(c.RimsMm[0]).ToList()).ToList();

        Assert.Equal(2, caps.Count);
        Assert.All(caps[0], p => Assert.Equal(CapX, p.X, 9));
        Assert.All(caps[1], p => Assert.Equal((2.0 * MidPlane) - CapX, p.X, 9));
        Assert.All(caps, rim => Assert.Equal(2.0 * HalfGap, Length(rim), 9));

        // And each piece's rims are drawn in that piece's own color, so a board's ramp is a
        // ramp along its edge too.
        var picture = ViewportPicture.Compose(scene);
        var lines = picture.Single(layer => layer.Name == "rims").Lines;
        var metal = picture.Single(layer => layer.Name == "conductors").Meshes;

        Assert.Equal(2 * scene.Conductors.Count, lines.Count);

        for (var c = 0; c < scene.Conductors.Count; c++)
        {
            Assert.Equal(
                (ViewportPicture.RimShade * metal[c].R, ViewportPicture.RimShade * metal[c].G, ViewportPicture.RimShade * metal[c].B),
                (lines[2 * c].R, lines[2 * c].G, lines[2 * c].B));
        }

        Assert.True(lines.Select(line => (line.R, line.G, line.B)).Distinct().Count() > 10, "a mirror's ramp is drawn in one color");

        output.WriteLine($"{scene.Conductors.Count} pieces, {lines.Count} rims, {half} of the pieces mirror images");
    }

    /// <summary>
    /// A solid of revolution and a surface extracted from a volume are closed: neither has a
    /// rim, and the picture's rim layer is empty.
    /// </summary>
    [Theory]
    [InlineData("--from-template", "einzel-lens")]
    [InlineData("--from-example", "parallel-plate-gap-3d")]
    public void AClosedSurfaceHasNoRim(string flag, string name)
    {
        var scene = ViewportCommand.Execute(New(name, flag));

        Assert.NotEmpty(scene.Conductors);
        Assert.All(scene.Conductors, c => Assert.NotEmpty(c.Triangles));
        Assert.All(scene.Conductors, c => Assert.Empty(c.RimsMm));
        Assert.Empty(ViewportPicture.Rims(scene));

        var rims = Assert.Single(ViewportPicture.Compose(scene), layer => layer.Name == "rims");

        Assert.Empty(rims.Lines);
        Assert.Empty(rims.Meshes);

        output.WriteLine($"{name}: {scene.Conductors.Count} conductors, no rim");
    }

    /// <summary>The rectilinear trap with a cloud small enough to fly in a test.</summary>
    /// <remarks>
    /// The shipped cloud is two thousand ions, which is half a minute of flights that these
    /// tests ask nothing of. The ions still set the depth the plates are drawn over.
    /// </remarks>
    private string Trap()
    {
        const string Shipped = "\"ions\": 2000,";

        var path = Template("rectilinear-trap");
        var model = File.ReadAllText(path);

        if (model.Contains(Shipped, StringComparison.Ordinal))
        {
            File.WriteAllText(path, model.Replace(Shipped, "\"ions\": 24,", StringComparison.Ordinal));
        }

        Assert.Contains("\"ions\": 24,", File.ReadAllText(path), StringComparison.Ordinal);

        return path;
    }

    /// <summary>The larger step the viewport traces a solve's conductors at, in millimeters.</summary>
    private static double StepMm(CompiledSolvedField solve)
    {
        var (spanX, spanY) = (solve.MaxX - solve.MinX, solve.MaxY - solve.MinY);
        var rows = Math.Max(16, (int)Math.Round(Columns * spanY / spanX));

        return 1e3 * Math.Max(spanX / (Columns - 1), spanY / (rows - 1));
    }

    /// <summary>Consecutive x, y, z triples as points.</summary>
    private static IEnumerable<(double X, double Y, double Z)> Vertices(IReadOnlyList<double> flat)
    {
        for (var i = 0; i + 2 < flat.Count; i += 3)
        {
            yield return (flat[i], flat[i + 1], flat[i + 2]);
        }
    }

    /// <summary>The length of a polyline.</summary>
    private static double Length(List<(double X, double Y, double Z)> line) =>
        Along(line, _ => true);

    /// <summary>The length of a polyline's segments whose two ends both satisfy a condition.</summary>
    private static double Along(List<(double X, double Y, double Z)> line, Func<(double X, double Y, double Z), bool> on)
    {
        var length = 0.0;

        for (var p = 0; p + 1 < line.Count; p++)
        {
            if (on(line[p]) && on(line[p + 1]))
            {
                var (dx, dy, dz) = (line[p + 1].X - line[p].X, line[p + 1].Y - line[p].Y, line[p + 1].Z - line[p].Z);

                length += Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
            }
        }

        return length;
    }

    private static CompiledModel Compile(string path)
    {
        var validation = ModelValidator.Validate(
            ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(validation.IsValid);

        return validation.Model!;
    }

    private string Template(string name) => New(name, "--from-template");

    private string New(string name, string flag)
    {
        if (!Directory.Exists(Path.Combine(_root, "models")))
        {
            Assert.Equal(0, Cli("init", _root).ExitCode);
        }

        var path = Path.Combine(_root, "models", $"{name}.json");

        if (!File.Exists(path))
        {
            Assert.Equal(0, Cli("new", path, flag, name).ExitCode);
        }

        return path;
    }

    private static (int ExitCode, string Stdout, string Stderr) Cli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
