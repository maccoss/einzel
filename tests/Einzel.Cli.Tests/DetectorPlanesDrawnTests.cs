using Einzel.Commands;

namespace Einzel.Cli.Tests;

/// <summary>
/// Where a flight begins and where it is caught are in the picture: the source, and every
/// plane of the detector at the size it was declared.
/// </summary>
/// <remarks>
/// <para>
/// The marks are lines made in the command layer, so the window and a still draw the same
/// ones, and what is asserted here is their geometry against the model's own numbers: a
/// declared radius is a circle of that radius, in the plane, about the plane's point.
/// </para>
/// <para>
/// A plane with no radius has no edge, so what is drawn for it is a convention; the tests
/// hold it to being told apart from a radius, and to the size the outcome states.
/// </para>
/// </remarks>
public sealed partial class DetectorPlanesTests
{
    private const double DiscMm = 6.0;
    private const double SideDiscMm = 2.0;

    /// <summary>A declared radius is drawn as the circle of that radius, in its plane.</summary>
    [Fact]
    public void APlaneWithARadiusIsDrawnAsThatCircle()
    {
        var scene = ViewportCommand.Execute(Write(WithDisc(Beam(planes: Side(radius: SideDiscMm)), DiscMm)));
        var circles = Circles(ViewportPicture.EndMarks(scene));

        Assert.Equal(2, circles.Count);

        // The detector's own plane: at x = 40 mm, facing back along x, about the axis.
        AssertCircle(circles[0], centre: (LengthMm, 0.0, 0.0), normal: (-1.0, 0.0, 0.0), DiscMm);

        // The further plane: at y = 3 mm, facing down, about its own point.
        AssertCircle(circles[1], centre: (10.0, HeightMm, 0.0), normal: (0.0, -1.0, 0.0), SideDiscMm);
    }

    /// <summary>A plane that faces along no axis has its circle in its own plane all the same.</summary>
    [Fact]
    public void ATiltedPlanesCircleLiesInItsPlane()
    {
        const string straight = "\"normal\": { \"value\": [0, -1, 0] }";
        var json = Beam(planes: Side(radius: SideDiscMm));

        Assert.Contains(straight, json, StringComparison.Ordinal);

        var tilted = json.Replace(straight, "\"normal\": { \"value\": [-0.48, -0.6, -0.64] }", StringComparison.Ordinal);
        var circle = Assert.Single(Circles(ViewportPicture.EndMarks(ViewportCommand.Execute(Write(tilted)))));

        AssertCircle(circle, centre: (10.0, HeightMm, 0.0), normal: (-0.48, -0.6, -0.64), SideDiscMm);
    }

    /// <summary>A plane with no radius is a square tile with a cross, never a circle.</summary>
    [Fact]
    public void APlaneWithNoRadiusIsDrawnAsATile()
    {
        var scene = ViewportCommand.Execute(Write(Beam(planes: null)));
        var marks = ViewportPicture.EndMarks(scene);
        var half = ViewportPicture.TileSpans * scene.Ends!.SpanMm;

        Assert.Empty(Circles(marks));

        var tile = Assert.Single(Tiles(marks));

        // Closed, in the plane, and each corner a half-side from the point along both of the
        // plane's own directions.
        Assert.Equal(Point(tile, 0), Point(tile, 4));

        for (var corner = 0; corner < 4; corner++)
        {
            var (x, y, z) = Point(tile, corner);

            Assert.Equal(LengthMm, x, 12);
            Assert.Equal(half, Math.Abs(y), 12);
            Assert.Equal(half, Math.Abs(z), 12);
        }

        // And a cross through the plane's point: two lines whose middles are that point.
        var crosses = marks.Where(m => m.PointsMm.Count == 6 && Math.Abs(Point(m, 0).X - LengthMm) < 1e-12
            && Math.Abs(Point(m, 1).X - LengthMm) < 1e-12).ToList();

        Assert.Equal(2, crosses.Count);

        Assert.All(crosses, cross =>
        {
            var (a, b) = (Point(cross, 0), Point(cross, 1));

            Assert.Equal(0.0, 0.5 * (a.Y + b.Y), 12);
            Assert.Equal(0.0, 0.5 * (a.Z + b.Z), 12);
        });
    }

    /// <summary>Every plane of the detector is drawn, not only the first.</summary>
    [Fact]
    public void EveryPlaneIsDrawn()
    {
        var one = ViewportPicture.EndMarks(ViewportCommand.Execute(Write(Beam(planes: null), "one")));
        var two = ViewportPicture.EndMarks(ViewportCommand.Execute(Write(Beam(planes: Side(radius: null)), "two")));
        var mixed = ViewportPicture.EndMarks(ViewportCommand.Execute(Write(Beam(planes: Side(radius: SideDiscMm)), "mixed")));

        Assert.Single(Tiles(one));
        Assert.Equal(2, Tiles(two).Count);

        // The further plane's tile lies in its own plane, y = 3 mm.
        Assert.Contains(Tiles(two), tile => Enumerable.Range(0, 5).All(k => Math.Abs(Point(tile, k).Y - HeightMm) < 1e-12));

        // One of each where one plane has a radius and the other has none.
        Assert.Single(Tiles(mixed));
        Assert.Single(Circles(mixed));
    }

    /// <summary>The source is marked where it is, with an arrow the way the nominal ion leaves.</summary>
    [Fact]
    public void TheSourceIsMarkedWithTheWayItLaunches()
    {
        var scene = ViewportCommand.Execute(Write(Beam(planes: null, direction: "[0.6, 0.8, 0]")));
        var marks = ViewportPicture.EndMarks(scene);
        var span = scene.Ends!.SpanMm;
        var reach = ViewportPicture.ArrowSpans * span;

        // The shaft: from the source, four spans along the launch direction.
        Assert.Contains(marks, m => m.PointsMm.Count == 6
            && Near(Point(m, 0), (0.0, 0.0, 0.0))
            && Near(Point(m, 1), (0.6 * reach, 0.8 * reach, 0.0)));

        // The cross: one line along each axis, a span either side of the source.
        foreach (var axis in new[] { (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0) })
        {
            Assert.Contains(marks, m => m.PointsMm.Count == 6
                && Near(Point(m, 0), (-span * axis.Item1, -span * axis.Item2, -span * axis.Item3))
                && Near(Point(m, 1), (span * axis.Item1, span * axis.Item2, span * axis.Item3)));
        }

        // Two barbs, each a three-point line whose middle point is the arrow's tip.
        Assert.Equal(2, marks.Count(m => m.PointsMm.Count == 9 && Near(Point(m, 1), (0.6 * reach, 0.8 * reach, 0.0))));
    }

    /// <summary>Each flight is marked where it stopped, in the color of how it ended.</summary>
    /// <remarks>
    /// Three endings in one test, since the point is that they are told apart: ions counted
    /// by a plane, ions that crossed a plane outside its radius, and an ion too slow to reach
    /// the plane, which the time limit stops.
    /// </remarks>
    [Fact]
    public void EachFlightIsMarkedWhereItStoppedByHowItEnded()
    {
        var caught = ViewportCommand.Execute(Write(Beam(planes: Side(radius: 0.05)), "caught"));
        // One ion at a millivolt covers a quarter of the way in the time the model allows.
        var away = ViewportCommand.Execute(Write(Beam(planes: null, cloud: null, volts: 0.001), "slow"));

        Assert.Contains(caught.Trajectories, t => t.Fate == "arrived");
        Assert.Contains(caught.Trajectories, t => t.Fate == "missed side");
        Assert.NotEmpty(away.Trajectories);
        Assert.All(away.Trajectories, t => Assert.Equal("MaximumFlightTimeReached", t.Fate));

        foreach (var (scene, colorOf) in new (ViewportOutcome, Func<TrajectoryPath, (double, double, double)>)[]
        {
            (caught, t => t.Fate == "arrived" ? ViewportPicture.Arrived : ViewportPicture.Lost),
            (away, _ => ViewportPicture.Unfinished),
        })
        {
            var marks = ViewportPicture.StopMarks(scene);
            var arm = ViewportPicture.StopSpans * scene.Ends!.SpanMm;

            Assert.Equal(3 * scene.Trajectories.Count, marks.Count);

            for (var k = 0; k < scene.Trajectories.Count; k++)
            {
                var path = scene.Trajectories[k];
                var last = (path.PointsMm[^1][0], path.PointsMm[^1][1], path.PointsMm[^1][2]);
                var expected = colorOf(path);

                // Three arms through the last point, one along each axis, all one color.
                for (var axis = 0; axis < 3; axis++)
                {
                    var mark = marks[(3 * k) + axis];
                    var (a, b) = (Point(mark, 0), Point(mark, 1));

                    Assert.Equal(expected, (mark.R, mark.G, mark.B));
                    Assert.True(Near(((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0, (a.Z + b.Z) / 2.0), last));
                    Assert.Equal(2.0 * arm, Math.Abs(axis == 0 ? b.X - a.X : axis == 1 ? b.Y - a.Y : b.Z - a.Z), 12);
                }
            }
        }

        // The three colors are three colors.
        Assert.NotEqual(ViewportPicture.Arrived, ViewportPicture.Lost);
        Assert.NotEqual(ViewportPicture.Arrived, ViewportPicture.Unfinished);
        Assert.NotEqual(ViewportPicture.Lost, ViewportPicture.Unfinished);
    }

    /// <summary>
    /// The composed picture, which the window and a still both draw, has the marks in it:
    /// one layer for the source and the planes and one for the stops, each exactly the lines
    /// made for it.
    /// </summary>
    [Fact]
    public void ThePictureCarriesBothLayersOfMarks()
    {
        var scene = ViewportCommand.Execute(Write(Beam(planes: Side(radius: SideDiscMm))));
        var picture = ViewportPicture.Compose(scene);

        var ends = Assert.Single(picture, layer => layer.Name == "ends");
        var stops = Assert.Single(picture, layer => layer.Name == "stops");

        Assert.Equal(ViewportPicture.EndMarks(scene).Select(Flat), ends.Lines.Select(Flat));
        Assert.Equal(ViewportPicture.StopMarks(scene).Select(Flat), stops.Lines.Select(Flat));
        Assert.NotEmpty(ends.Lines);
        Assert.NotEmpty(stops.Lines);

        static string Flat(PictureLine line) =>
            string.Join(' ', line.PointsMm.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))
            + FormattableString.Invariant($" | {line.R} {line.G} {line.B}");
    }

    /// <summary>The camera's frame holds a detector's disc, which can be the widest thing drawn.</summary>
    [Fact]
    public void TheCameraFramesTheDisc()
    {
        var narrow = ViewportCommand.Execute(Write(Beam(planes: null), "narrow"));
        var wide = ViewportCommand.Execute(Write(WithDisc(Beam(planes: null), 200.0), "wide"));

        // Seen from the side, the frame's half-height is what the picture reaches in y.
        var before = Framing.Measure(narrow, 0.0, 0.0);
        var after = Framing.Measure(wide, 0.0, 0.0);

        output.WriteLine($"half-height with no radius {before.HalfHeightMm:F2} mm, with a 200 mm disc {after.HalfHeightMm:F2} mm");

        // A 300 K beam at one volt spreads some fifteen millimeters over this flight, far
        // inside the disc.
        Assert.True(before.HalfHeightMm < 50.0, $"a thermal beam over 40 mm was framed {before.HalfHeightMm:F1} mm high");
        Assert.True(after.HalfHeightMm >= 200.0, $"a 200 mm disc was framed {after.HalfHeightMm:F1} mm high");
    }

    /// <summary>A still has the disc in it, where the camera puts it.</summary>
    /// <remarks>
    /// Points of the circle are carried through the framing the still uses and those pixels
    /// read out of the file. The ground is white and the marks are dark, so a pixel that is
    /// still white there means the circle was not drawn. The disc is four times as wide as
    /// the beam that lands on it, so nothing else is drawn where its edge is.
    /// </remarks>
    [Fact]
    public void AStillHasTheDiscInIt()
    {
        const double wideMm = 60.0;

        var model = Write(WithDisc(Beam(planes: null), wideMm));
        var png = Path.Combine(_root, "figures", "disc.png");

        var (code, stdout, stderr) = Cli("render", "still", model, "--out", png, "--width-px", "1200", "--height-px", "800", "--project", _root);

        Assert.True(code == 0, stdout + stderr);

        var (width, height, rgb) = RenderStillTests.Decode(File.ReadAllBytes(png));
        var scene = ViewportCommand.Execute(model);
        var matrix = Framing.Measure(scene, -32.0, 24.0).Matrix((double)width / height);

        // Sixteenths of a turn, off the facets' corners and off the axes the cross lies on.
        for (var k = 0; k < 16; k++)
        {
            var turn = (2.0 * k / 16.0) + 0.03;
            var (y, z) = (wideMm * double.CosPi(turn), wideMm * double.SinPi(turn));
            var (px, py) = RenderStillTests.Pixel(matrix, LengthMm, y, z, width, height);

            var darkest = 255;

            for (var dy = -2; dy <= 2; dy++)
            {
                for (var dx = -2; dx <= 2; dx++)
                {
                    var (r, g, b) = RenderStillTests.At(rgb, width, px + dx, py + dy);

                    darkest = Math.Min(darkest, Math.Max(r, Math.Max(g, b)));
                }
            }

            Assert.True(darkest < 170, $"the disc is not drawn at turn {turn:F3}: pixel ({px}, {py}) is no darker than {darkest}");
        }
    }

    private static string WithDisc(string json, double radiusMm)
    {
        const string normal = "\"normal\": { \"value\": [-1, 0, 0] }";

        Assert.Contains(normal, json, StringComparison.Ordinal);

        return json.Replace(
            normal,
            normal + ", \"radius\": { \"value\": " + radiusMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", \"unit\": \"mm\" }",
            StringComparison.Ordinal);
    }

    private static List<PictureLine> Circles(IReadOnlyList<PictureLine> marks) =>
        [.. marks.Where(m => m.PointsMm.Count == 3 * (ViewportPicture.RadiusSides + 1))];

    private static List<PictureLine> Tiles(IReadOnlyList<PictureLine> marks) =>
        [.. marks.Where(m => m.PointsMm.Count == 15 && Point(m, 0) == Point(m, 4))];

    private static (double X, double Y, double Z) Point(PictureLine line, int index) =>
        (line.PointsMm[3 * index], line.PointsMm[(3 * index) + 1], line.PointsMm[(3 * index) + 2]);

    private static bool Near((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9 && Math.Abs(a.Z - b.Z) < 1e-9;

    private static void AssertCircle(
        PictureLine circle, (double X, double Y, double Z) centre, (double X, double Y, double Z) normal, double radiusMm)
    {
        // Closed exactly: the last point is the first, not a rounding from it.
        Assert.Equal(Point(circle, 0), Point(circle, ViewportPicture.RadiusSides));

        var (low, high) = (double.MaxValue, double.MinValue);
        var turned = 0.0;

        for (var k = 0; k < ViewportPicture.RadiusSides; k++)
        {
            var p = Point(circle, k);
            var q = Point(circle, k + 1);
            var d = (X: p.X - centre.X, Y: p.Y - centre.Y, Z: p.Z - centre.Z);
            var e = (X: q.X - centre.X, Y: q.Y - centre.Y, Z: q.Z - centre.Z);

            // On the circle, and in the plane.
            Assert.Equal(radiusMm, Math.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z)), 12);
            Assert.Equal(0.0, (d.X * normal.X) + (d.Y * normal.Y) + (d.Z * normal.Z), 12);

            var chord = Math.Sqrt(((e.X - d.X) * (e.X - d.X)) + ((e.Y - d.Y) * (e.Y - d.Y)) + ((e.Z - d.Z) * (e.Z - d.Z)));

            low = Math.Min(low, chord);
            high = Math.Max(high, chord);
            turned += 2.0 * Math.Asin(chord / (2.0 * radiusMm));
        }

        // All the way round, once, in equal steps: a chord of 2 r sin(pi / sides) each.
        Assert.Equal(2.0 * Math.PI, turned, 9);
        Assert.Equal(2.0 * radiusMm * Math.Sin(Math.PI / ViewportPicture.RadiusSides), low, 12);
        Assert.Equal(low, high, 12);
    }
}
