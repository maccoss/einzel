using Einzel.Commands;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>Measuring a distance on the picture.</summary>
public sealed class ViewportMeasureTests(ITestOutputHelper output) : IDisposable
{
    private const double Wide = 900.0;
    private const double High = 600.0;

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-measure").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ViewportOutcome Scene(string template)
    {
        var path = Path.Combine(_root, template + ".json");
        ProjectCommands.New(path, "template", template);
        return ViewportCommand.Execute(path);
    }

    private static MeasuredPoint? At(
        ViewportOutcome scene, (double, double) view, (double X, double Y, double Z) near, double across = 0.0, double down = 0.0, ViewportCut? cut = null, bool through = false,
        double size = 1.0)
    {
        var camera = new ViewportCamera(scene, view);
        var matrix = camera.Matrix(Wide / High);
        var (x, y) = ViewportMeasure.Pixel(matrix, size * Wide, size * High, near);

        return ViewportMeasure.At(
            scene, null, ViewportPicture.Compose(scene, 1.0, null, cut, throughMetal: through), camera, matrix, size * Wide, size * High, x + across, y + down, cut);
    }

    /// <summary>Between two facing rods it is twice the field radius, end on, and with the pointer some pixels off either.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(4.0)]
    [InlineData(-4.0)]
    public void AGapIsTheOneDeclared(double off)
    {
        var scene = Scene("quadrupole-rf");
        var (from, to) = (At(scene, (0.0, 0.0), (-4.0, 0.0, 0.0), off, off), At(scene, (0.0, 0.0), (4.0, 0.0, 0.0), off, off));
        var line = new MeasuredLine(from!, to!);

        output.WriteLine($"{from} {to} {line.Length} | {string.Join(" | ", line.Lines())}");

        Assert.Equal(8.0, line.LengthMm, 9);

        // On the rod, where it is nearest the axis, and not only level with that place.
        Assert.Equal(0.0, from!.PointMm.Y, 9);
        Assert.Equal(0.0, to!.PointMm.Y, 9);
        Assert.Equal("8 mm", line.Length);
        Assert.Equal(["From rodXMinus to rodXPlus", "x 8, y 0, z 0 mm"], line.Lines());
    }

    /// <summary>Along a lens: the gap between two tubes, and a tube's bore across the axis on a cut.</summary>
    [Fact]
    public void ALensIsMeasuredFromTheSideAndOnACut()
    {
        var scene = Scene("einzel-lens");
        var tubes = ElectrodeCommand.List(scene.ModelPath).Electrodes.OrderBy(e => e.LowMm![0]).ToList();
        var (end, start) = (tubes[0].HighMm![0], tubes[1].LowMm![0]);
        var outside = tubes[0].HighMm![1];

        output.WriteLine(string.Join(", ", tubes.Select(t => $"{t.Name} {string.Join(" ", t.LowMm!)} to {string.Join(" ", t.HighMm!)}")));

        var gap = new MeasuredLine(At(scene, (0.0, 0.0), (end - 0.05, 0.9 * outside, 0.0))!, At(scene, (0.0, 0.0), (start + 0.05, 0.9 * outside, 0.0))!);
        Assert.Equal(start - end, gap.ByMm[0], 9);
        Assert.Equal([$"From {tubes[0].Name} to {tubes[1].Name}"], gap.Lines().Take(1));

        var cut = CuttingPlane.Make(scene, "xy", 0.0);
        var bore = tubes[0].LowMm![1];
        var x = 0.5 * (tubes[0].LowMm![0] + end);
        var facing = cut.Facing(new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High));

        // Three pixels into the metal at either end, and three short of it.
        foreach (var off in new[] { 3.0, -3.0 })
        {
            var across = new MeasuredLine(
                At(scene, (0.0, 0.0), (x, -bore, 0.0), 0.0, off, cut: facing)!, At(scene, (0.0, 0.0), (x, bore, 0.0), 0.0, -off, cut: facing)!);

            output.WriteLine($"{gap.Length} {across.Length} {across.From} {across.To}");
            Assert.Equal(2.0 * bore, across.LengthMm, 9);
            Assert.Equal(x, across.From.PointMm.X, 9);
            Assert.Equal(x, across.To.PointMm.X, 9);
            Assert.Equal($"Both ends on {tubes[0].Name}", across.Lines()[0]);
        }
    }

    /// <summary>In a volume, the far end of one segment to the near end of the next, and across a mirror image, whose faces are the image's.</summary>
    [Fact]
    public void AVolumeAndAMirrorImageAreMeasuredAtTheirOwnFaces()
    {
        var rods = Scene("segmented-quadrupole");
        var row = ElectrodeCommand.List(rods.ModelPath).Electrodes.SelectMany(e => e.Parts)
            .Where(p => p.High[0] < 0.0 && Math.Abs(p.Low[1] + p.High[1]) < 1e-9).OrderBy(p => p.Low[2]).ToList();
        var (first, second) = (row[0], row[1]);
        var side = (90.0, 0.0);
        var x = first.Low[0];

        output.WriteLine($"{first.Name} {string.Join(" ", first.Low)} to {string.Join(" ", first.High)}; {second.Name} from {string.Join(" ", second.Low)}");
        side = At(rods, side, (x, 0.0, 0.5 * (first.Low[2] + first.High[2])))?.PointMm.X < 0.0 ? side : (-90.0, 0.0);

        var gap = new MeasuredLine(At(rods, side, (x, 0.0, first.High[2] - 0.05))!, At(rods, side, (x, 0.0, second.Low[2] + 0.05))!);
        output.WriteLine($"{gap.From} {gap.To}");
        Assert.Equal(second.Low[2] - first.High[2], gap.LengthMm, 9);
        Assert.Equal(x, gap.From.PointMm.X, 9);
        Assert.NotEqual(gap.From.On, gap.To.On);

        // In the gap, within reach of both on a smaller picture, it is the nearer one's edge.
        Assert.Equal(gap.From.On, At(rods, side, (x, 0.0, first.High[2] + (0.3 * gap.LengthMm)), size: 0.4)!.On);
        Assert.Equal(gap.To.On, At(rods, side, (x, 0.0, first.High[2] + (0.7 * gap.LengthMm)), size: 0.4)!.On);

        var reflected = Path.Combine(_root, "reflected.json");
        File.WriteAllText(reflected, File.ReadAllText(Scene("einzel-lens").ModelPath).Replace(
            "\"boundaryIsDiscontinuous\": false,", "\"boundaryIsDiscontinuous\": false, \"reflectAboutX\": { \"value\": 200, \"unit\": \"mm\" },", StringComparison.Ordinal));
        var mirrors = ViewportCommand.Execute(reflected);
        var imaged = mirrors.Conductors.Where(c => c.CornersMm is not null).GroupBy(c => c.Name).First(g => g.Count() == 2).ToList();

        foreach (var surface in imaged)
        {
            var along = surface.VerticesMm.Where((_, i) => i % 3 == 0).ToList();
            Assert.Equal(along.Min(), surface.CornersMm!.Value.Low[0], 1e-4);
            Assert.Equal(along.Max(), surface.CornersMm.Value.High[0], 1e-4);
            Assert.True(surface.OffMm!(along.Min() - 1.0, surface.VerticesMm[1], 0.0) > 0.0);
            Assert.Equal(0.0, surface.OffMm(surface.VerticesMm[0], surface.VerticesMm[1], 0.0), 3);
        }
    }

    /// <summary>The place an ion starts is taken at its middle; open space is the plane drawn on, and that plane edge on is no place.</summary>
    [Fact]
    public void AMarkAndOpenSpace()
    {
        var lens = Scene("einzel-lens");
        var source = ViewportMarks.Of(lens).First(m => m.Kind == PlaceKind.Source).PointMm;
        var start = At(lens, (0.0, 0.0), (source[0], source[1], source[2]), 2.0, 1.0, through: true)!;
        var scene = Scene("quadrupole-rf");

        Assert.Equal((source[0], source[1], source[2]), start.PointMm);
        Assert.Equal("the ion source", start.On);

        // Inside its tube and not drawn over it, it is the tube that is clicked.
        Assert.NotEqual("the ion source", At(lens, (0.0, 0.0), (source[0], source[1], source[2]), 2.0, 1.0)!.On);

        var open = At(scene, (0.0, 0.0), (2.5, 2.5, 0.0))!;
        Assert.Null(open.On);
        Assert.Equal((2.5, 2.5, 0.0), (Math.Round(open.PointMm.X, 9), Math.Round(open.PointMm.Y, 9), Math.Round(open.PointMm.Z, 9)));
        Assert.Equal("From the ion source to open space", new MeasuredLine(start, open).Lines()[0]);
        Assert.Single(new MeasuredLine(open, open with { PointMm = (2.5, 2.4999999, 0.0) }).Lines(), "x 0, y 0, z 0 mm");

        // Inside a rod, away from its outline, and on the outline away from its sides.
        Assert.Equal("rodXPlus", At(scene, (0.0, 0.0), (8.5, 1.0, 0.0))!.On);
        var rod = scene.Conductors.First(c => c.Name == "rodXPlus").CornersMm!.Value;
        var (middle, radius) = (0.5 * (rod.Low[0] + rod.High[0]), 0.5 * (rod.High[0] - rod.Low[0]));

        for (var turn = 110.0; turn < 150.0; turn += 3.7)
        {
            var (cos, sin) = (Math.Cos(turn * Math.PI / 180.0), Math.Sin(turn * Math.PI / 180.0));
            var slant = At(scene, (0.0, 0.0), (middle + (radius * cos), radius * sin, 0.0), 4.0 * cos, -4.0 * sin)!;
            var (dx, dy) = (slant.PointMm.X - middle, slant.PointMm.Y);

            Assert.Equal("rodXPlus", slant.On);
            Assert.Equal(radius, Math.Sqrt((dx * dx) + (dy * dy)), 2);
            Assert.Equal(turn, Math.Atan2(dy, dx) * 180.0 / Math.PI, 0.1);
        }

        Assert.Null(At(lens, (0.0, -90.0), (33.0, 30.0, 0.0)));
    }

    /// <summary>On the face of a plate seen square on it stays on that face, and does not go through to the other, which is at the same place on the picture.</summary>
    [Fact]
    public void TheFarFaceIsNotTaken()
    {
        var scene = Scene("segmented-quadrupole");
        var end = ElectrodeCommand.List(scene.ModelPath).Electrodes.SelectMany(e => e.Parts)
            .Where(p => p.High[0] < 0.0 && Math.Abs(p.Low[1] + p.High[1]) < 1e-9).MaxBy(p => p.High[2])!;
        var middle = (X: 0.5 * (end.Low[0] + end.High[0]), Y: 0.0, Z: end.High[2]);

        // From the end, in the middle of a rod's round face.
        var on = At(scene, (0.0, 0.0), middle)!;
        output.WriteLine($"{on} from {string.Join(" ", end.Low)} to {string.Join(" ", end.High)}");
        Assert.Equal(end.High[2], on.PointMm.Z, 9);

        // From the side, a little off the line where it is nearest the viewer: that line is no edge, and the place clicked is kept.
        var beside = At(scene, (0.0, 90.0), (middle.X + 0.15, -20.0, 0.5 * (end.Low[2] + end.High[2])))!;
        output.WriteLine($"{beside}");
        Assert.Equal(middle.X + 0.15, beside.PointMm.X, 6);

        // And on a cut through it, square on, at its edge or not, it is on the cut.
        var cut = CuttingPlane.Make(scene, "xy", 0.7);
        var facing = cut.Facing(new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High));

        foreach (var view in new[] { (0.0, 0.0), (20.0, 15.0) })
        {
            foreach (var x in new[] { end.High[0] - 0.05, middle.X, end.High[0] + 0.05 })
            {
                Assert.Equal(0.7, At(scene, view, (x, 0.0, 0.7), cut: facing)!.PointMm.Z, 6);
            }
        }
    }

    /// <summary>The side of a round rod is taken where along the rod it was clicked, all the way along. The outer one: from above, the rod in front covers the inner.</summary>
    [Fact]
    public void TheSideOfARodIsTakenAllTheWayAlong()
    {
        var scene = Scene("segmented-quadrupole");
        var rod = ElectrodeCommand.List(scene.ModelPath).Electrodes.SelectMany(e => e.Parts)
            .Where(p => p.High[0] < 0.0 && Math.Abs(p.Low[1] + p.High[1]) < 1e-9).MaxBy(p => p.High[2] - p.Low[2])!;

        for (var part = 0.2; part < 0.9; part += 0.15)
        {
            var z = rod.Low[2] + (part * (rod.High[2] - rod.Low[2]));
            var camera = new ViewportCamera(scene, (0.0, 90.0));
            var side = camera.Matrix(Wide / High);

            // Some pixels off it both ways, from above.
            var perMm = 0.5 * High * Math.Sqrt((side[1] * side[1]) + (side[5] * side[5]) + (side[9] * side[9]));

            foreach (var px in new[] { -2.0, 2.0 })
            {
                var at = At(scene, (0.0, 90.0), (rod.Low[0] + (px / perMm), 0.0, z))!;

                output.WriteLine($"{part} {px}: {at}");
                Assert.Equal(rod.Low[0], at.PointMm.X, 9);
                Assert.Equal(0.0, at.PointMm.Y, 6);
                Assert.Equal(z, at.PointMm.Z, 1e-6);
                Assert.Contains("x", at.Exact, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>A ring whose bore is a hyperbola is measured on the hyperbola, and not on the box round it.</summary>
    [Fact]
    public void ACurvedBoreIsMeasuredWhereTheMetalIs()
    {
        var scene = Scene("paul-trap");
        var ring = scene.Conductors.Where(c => c.Ring).MaxBy(c => c.CornersMm!.Value.High[1])!;
        var least = ring.CornersMm!.Value.Low[1];
        var cut = CuttingPlane.Make(scene, "xy", 0.0);
        var facing = cut.Facing(new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High));
        var curved = 0;

        foreach (var x in Enumerable.Range(0, 5).Select(i => 0.1 * i * ring.CornersMm.Value.High[0]))
        {
            // Out from the axis to the metal.
            var r = Enumerable.Range(0, 4000).Select(i => least + (0.005 * i)).First(r => ring.OffMm!(x, r, 0.0) <= 0.0);

            foreach (var px in new[] { -2.0, 2.0 })
            {
                var at = At(scene, (0.0, 0.0), (x, r, 0.0), 0.0, px, cut: facing)!;

                output.WriteLine($"x {x:0.###}, r {r:0.###}: {at}");
                Assert.Equal(ring.Name, at.On);
                Assert.Equal(0.0, ring.OffMm!(at.PointMm.X, at.PointMm.Y, 0.0), 6);
            }

            curved += r > least + 0.02 ? 1 : 0;
        }

        Assert.True(curved > 1);
    }

    /// <summary>The middle of a detector drawn as a circle is taken, where no line of it runs.</summary>
    [Fact]
    public void TheMiddleOfARoundDetectorIsTaken()
    {
        var path = Path.Combine(_root, "marks.json");
        File.WriteAllText(path, PlaceCommandTests.WithMarks());
        var scene = ViewportCommand.Execute(path);
        var detector = ViewportMarks.Of(scene).Single(m => m.RadiusMm is not null);
        var middle = (detector.PointMm[0], detector.PointMm[1], detector.PointMm[2]);
        var at = At(scene, ViewportPicture.Views["iso"], middle, 2.0, 2.0)!;

        Assert.Equal(middle, at.PointMm);
        Assert.Equal("the detector back", at.On);
        Assert.Null(At(scene, ViewportPicture.Views["iso"], middle, 9.0, 9.0)?.On);
    }

    /// <summary>Between two declared places the declared length is shown, however many pixels it is; between others what a pixel is worth.</summary>
    [Fact]
    public void ADeclaredLengthIsShownWhole()
    {
        static MeasuredPoint Put(double x, double y, string exact, int decimals = 1) => new((x, y, 0.0), null, decimals) { Exact = exact };

        Assert.Equal("0.25 mm", new MeasuredLine(Put(1.0, 0.51, "x"), Put(1.25, 0.55, "x")).Length);
        Assert.Equal("x 0.25, y 0, z 0 mm", new MeasuredLine(Put(1.0, 0.51, "x"), Put(1.25, 0.55, "x")).Lines()[^1]);
        Assert.Equal("0.3 mm", new MeasuredLine(Put(1.0, 0.0, "x"), Put(1.25, 0.0, "")).Length);
        Assert.Equal("5.3 mm", new MeasuredLine(Put(0.0, 0.0, "x"), Put(5.25, 0.5, "x")).Length);
        Assert.Equal("5.25 mm", new MeasuredLine(Put(0.0, 0.0, "xyz"), Put(5.25, 0.0, "xyz")).Length);
        Assert.Equal("5.3 mm", new MeasuredLine(Put(0.0, 0.0, ""), Put(5.25, 0.0, "", 3)).Length);
    }

    // Two plates across the ions' way, the nearer with a hole along x, in a volume box: thin along x and 24 by 20 mm.
    private string Plates(NewHole hole, double degrees = 0.0, string about = "z", bool behind = false)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        File.WriteAllText(path, ElectrodeCommand.Add(path, new NewElectrode("box", [30.0, 0.5, -0.25]) { Name = "wall", SizeMm = [3.0, 24.0, 20.0] }).Text);

        if (behind)
        {
            File.WriteAllText(path, ElectrodeCommand.Add(path, new NewElectrode("box", [80.0, 0.0, 0.0]) { Name = "back", SizeMm = [3.0, 38.0, 38.0] }).Text);
        }

        if (degrees != 0.0)
        {
            File.WriteAllText(path, ElectrodeCommand.Turn(path, "wall", about, degrees).Text);
        }

        File.WriteAllText(path, ElectrodeCommand.Cut(path, "wall", hole).Text);
        return path;
    }

    // The view along x from the side the ions come from.
    private static double Upstream(ViewportOutcome scene) => new ViewportCamera(scene, (90.0, 0.0)).Matrix(Wide / High)[2] > 0.0 ? 90.0 : -90.0;

    /// <summary>
    /// A hole's width is the one declared, along both ways across it, from any side it is seen from and clicked some pixels off its edge, in the metal or in the hole;
    /// round or with corners, with nothing behind it or another plate.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AHoleIsAsWideAsItIsCut(bool round, bool behind)
    {
        var scene = ViewportCommand.Execute(Plates(
            round ? new NewHole { RadiusMm = 4.0, Through = "x", AtMm = [30.0, 1.5, -0.75] } : new NewHole { SizeMm = [9.0, 7.0], Through = "x", AtMm = [30.0, 1.5, -0.75] }, behind: behind));
        var half = round ? new[] { 4.0, 4.0 } : [4.5, 3.5];
        var tried = 0;

        // From the side the ions come from, straight on and at a slant.
        foreach (var view in new[] { (Upstream(scene), 0.0), (0.75 * Upstream(scene), -20.0), (1.2 * Upstream(scene), 25.0) })
        {
            foreach (var px in new[] { -3.0, 0.0, 3.0 })
            {
                for (var a = 0; a < 2; a++)
                {
                    MeasuredPoint End(double way)
                    {
                        // A little off the line across the middle as well, as a hand is.
                        double[] middle = [1.5, -0.75], at = [1.5, -0.75];
                        at[a] += way * half[a];
                        at[1 - a] += 0.15;

                        var camera = new ViewportCamera(scene, view);
                        var matrix = camera.Matrix(Wide / High);
                        var (x, y) = ViewportMeasure.Pixel(matrix, Wide, High, (28.5, at[0], at[1]));
                        var (cx, cy) = ViewportMeasure.Pixel(matrix, Wide, High, (28.5, middle[0], middle[1]));
                        var far = Math.Sqrt(((x - cx) * (x - cx)) + ((y - cy) * (y - cy)));

                        return At(scene, view, (28.5, at[0], at[1]), px * (x - cx) / far, px * (y - cy) / far)!;
                    }

                    var line = new MeasuredLine(End(-1.0), End(1.0));

                    output.WriteLine($"{view} {px} {"yz"[a]}: {line.From} {line.To}");
                    Assert.Equal("wall", line.From.On);
                    Assert.Equal("wall", line.To.On);
                    Assert.Equal(28.5, line.From.PointMm.X, 9);
                    Assert.Equal(2.0 * half[a], Math.Abs(line.ByMm[a + 1]), 9);
                    Assert.True(line.From.Exact.Contains("yz"[a], StringComparison.Ordinal), line.From.Exact);
                    Assert.True(px != 0.0 || line.Length == $"{(int)(2.0 * half[a])} mm", line.Length);
                    tried++;
                }
            }
        }

        Assert.Equal(18, tried);
    }

    /// <summary>On a round hole away from the ends of its width it is on the edge there, and beyond its reach it is where the pointer is.</summary>
    [Fact]
    public void OnARoundHoleItIsOnTheEdgeWhereItWasClicked()
    {
        var scene = ViewportCommand.Execute(Plates(new NewHole { RadiusMm = 6.0, Through = "x", AtMm = [30.0, 0.0, 0.0] }));

        foreach (var turn in new[] { 35.0, 130.0, 215.0, 320.0 })
        {
            var (cos, sin) = (Math.Cos(turn * Math.PI / 180.0), Math.Sin(turn * Math.PI / 180.0));
            var at = At(scene, (Upstream(scene), 0.0), (28.5, 6.1 * cos, 6.1 * sin))!.PointMm;

            Assert.Equal(28.5, at.X, 9);
            Assert.Equal(6.0, Math.Sqrt((at.Y * at.Y) + (at.Z * at.Z)), 9);
            Assert.Equal(turn, (Math.Atan2(at.Z, at.Y) * 180.0 / Math.PI + 360.0) % 360.0, 0.01);
        }

        var off = At(scene, (Upstream(scene), 0.0), (28.5, 8.5, 1.0))!;
        Assert.Equal((8.5, 1.0), (Math.Round(off.PointMm.Y, 6), Math.Round(off.PointMm.Z, 6)));
    }

    // How many pixels a millimeter across the picture is, looking along x.
    private static double PxPerMm(ViewportOutcome scene)
    {
        var matrix = new ViewportCamera(scene, (Upstream(scene), 0.0)).Matrix(Wide / High);
        return Math.Abs(ViewportMeasure.Pixel(matrix, Wide, High, (28.5, 1.0, 0.0)).Y - ViewportMeasure.Pixel(matrix, Wide, High, (28.5, 0.0, 0.0)).Y);
    }

    /// <summary>With the pointer on a plate the edge of another behind it is not taken, though that one shows through the hole and its edge is under the pointer.</summary>
    [Fact]
    public void AnEdgeBehindThePlateIsNotTaken()
    {
        var path = Plates(new NewHole { SizeMm = [8.0, 8.0], Through = "x", AtMm = [30.0, 0.0, 0.0] });
        var px = PxPerMm(ViewportCommand.Execute(path));

        // It ends three pixels past the edge of the hole, and the pointer is a pixel past that.
        var ends = 4.0 + (3.0 / px);
        File.WriteAllText(path, ElectrodeCommand.Add(path, new NewElectrode("box", [80.0, 0.5 * (ends - 15.0), 0.0]) { Name = "back", SizeMm = [3.0, ends + 15.0, 30.0] }).Text);

        var scene = ViewportCommand.Execute(path);
        var at = At(scene, (Upstream(scene), 0.0), (28.5, 4.0 + (4.0 / px), 0.0))!;

        output.WriteLine($"{px} px a mm: {at}");
        Assert.Equal("wall", at.On);
        Assert.Equal(4.0, at.PointMm.Y, 9);
    }

    /// <summary>Of a hole's two ends the one that can be seen is taken: the far one inside the plate is not, however near the pointer, and seen through the hole it is.</summary>
    [Fact]
    public void TheEndOfAHoleThatIsHiddenIsNotTaken()
    {
        foreach (var radius in new[] { 4.0, 5.3, 6.1 })
        {
            var scene = ViewportCommand.Execute(Plates(new NewHole { RadiusMm = radius, Through = "x", AtMm = [30.0, 0.0, 0.0] }));
            var px = PxPerMm(scene);

            foreach (var (apart, seen) in new[] { (5.0, "near"), (20.0, "none"), (20.0, "far") })
            {
                // Seen so much from the side that the two ends are that many pixels apart.
                var slant = Math.Asin(apart / px / 3.0) * 180.0 / Math.PI;
                var view = (Upstream(scene) - slant, 0.0);
                var matrix = new ViewportCamera(scene, view).Matrix(Wide / High);
                double Across(double x, double z) => ViewportMeasure.Pixel(matrix, Wide, High, (x, 0.0, z)).X;

                // The side of the hole where the far end is covered by the plate, or the other.
                var hidden = new[] { -1.0, 1.0 }.Single(way => (Across(31.5, way * radius) - Across(28.5, way * radius)) * (Across(28.5, way * radius) - Across(28.5, 0.0)) > 0.0);
                var way = seen == "far" ? -hidden : hidden;
                var at = At(scene, view, (31.5, 0.0, way * radius))!;

                output.WriteLine($"{radius} {apart} {seen}: {at}");
                Assert.Equal("wall", at.On);
                Assert.Equal(seen == "far" ? 31.5 : 28.5, at.PointMm.X, 6);
                Assert.Equal(seen != "none", Math.Abs(Math.Abs(at.PointMm.Z) - radius) < 1e-6);
            }
        }
    }

    /// <summary>What is under a place is the same looked up as searched for, at any turn and closeness, and it is made again when the camera moves.</summary>
    [Theory]
    [InlineData("linear-ion-trap-3d", 1.0)]
    [InlineData("linear-ion-trap-3d", 9.0)]
    [InlineData("einzel-lens", 1.0)]
    public void WhatIsUnderAPlaceIsTheSameLookedUp(string template, double closer)
    {
        var scene = Scene(template);
        var picture = ViewportPicture.Compose(scene, 1.0, null, null);
        var solid = picture.Where(l => l.Name is "conductors" or "cut").ToList();
        var (hits, misses, off) = (0, 0, 0);

        foreach (var view in new[] { (-32.0, -24.0), (0.0, 0.0), (71.0, 13.0) })
        {
            var camera = new ViewportCamera(scene, view);
            camera.ZoomAbout(closer, 0.1, 0.05);
            var matrix = camera.Matrix(Wide / High);
            var index = ScreenIndex.Of(picture, matrix);

            Assert.Same(index, ScreenIndex.Of(picture, camera.Matrix(Wide / High)));

            for (var n = 0; n < 120; n++)
            {
                var (x, y) = (-1.15 + (2.3 * (n % 12) / 11.0), -1.15 + (2.3 * (n / 12) / 9.0));
                var searched = camera.Pick(solid, Wide / High, x, y);
                var looked = index.At(x, y, out var known);

                Assert.Equal(Math.Max(Math.Abs(x), Math.Abs(y)) <= 1.1, known);

                if (!known)
                {
                    off++;
                    continue;
                }

                Assert.Equal(searched.OnSurface ? searched : null, looked);
                (hits, misses) = looked is null ? (hits, misses + 1) : (hits + 1, misses);
            }
        }

        Assert.True(hits > 20 && misses > 20 && off > 0, $"{hits} on metal, {misses} on none, {off} off the picture");
    }

    /// <summary>Across a notch in a plate's side there is no side, and what is taken is the bottom of the notch.</summary>
    [Fact]
    public void AcrossANotchThereIsNoSide()
    {
        var path = Plates(new NewHole { SizeMm = [0.6, 8.0], Through = "z", AtMm = [28.5, 0.0, -0.25] });
        var scene = ViewportCommand.Execute(path);
        var matrix = new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High);
        var deep = Math.Abs(ViewportMeasure.Pixel(matrix, Wide, High, (28.8, 0.0, 0.0)).X - ViewportMeasure.Pixel(matrix, Wide, High, (28.5, 0.0, 0.0)).X);
        Assert.InRange(deep, 2.0, 6.0);

        // On the line the side would be on and in the notch, square on or not. Past that line the drawing, a cell short here, is out of reach.
        foreach (var view in new[] { (0.0, 0.0), (12.0, -9.0) })
        {
            foreach (var x in new[] { 28.5, 28.6, 28.7 })
            {
                var at = At(scene, view, (x, 1.0, 9.75))!;
                output.WriteLine($"{deep} px deep, {view} {x}: {at}");
                Assert.Equal(("wall", 28.8), (at.On, Math.Round(at.PointMm.X, 9)));
            }
        }

        // Past the end of the notch it is the side.
        Assert.Equal(28.5, At(scene, (0.0, 0.0), (28.5, 7.0, 9.75))!.PointMm.X, 9);
    }

    /// <summary>At a slant it is the place on the edge that looks nearest to the pointer, and not one that is near it some other way.</summary>
    [Fact]
    public void AtASlantItIsThePlaceThatLooksNearest()
    {
        var scene = ViewportCommand.Execute(Plates(new NewHole { RadiusMm = 6.0, Through = "x", AtMm = [30.0, 0.0, 0.0] }));
        var view = (0.4 * Upstream(scene), -35.0);
        var matrix = new ViewportCamera(scene, view).Matrix(Wide / High);

        (double X, double Y) Rim(double turn) => ViewportMeasure.Pixel(matrix, Wide, High, (28.5, 6.0 * Math.Cos(turn), 6.0 * Math.Sin(turn)));

        for (var k = 0; k < 12; k++)
        {
            // Outside the hole, on the plate, by some pixels.
            var turn = (k + 0.4) * Math.PI / 6.0;
            (double Y, double Z) place = (6.35 * Math.Cos(turn), 6.35 * Math.Sin(turn));
            var (x, y) = ViewportMeasure.Pixel(matrix, Wide, High, (28.5, place.Y, place.Z));
            double Off((double X, double Y) p) => Math.Sqrt(((p.X - x) * (p.X - x)) + ((p.Y - y) * (p.Y - y)));

            var at = At(scene, view, (28.5, place.Y, place.Z))!;
            var least = Enumerable.Range(0, 36000).Min(i => Off(Rim(i * Math.PI / 18000.0)));

            output.WriteLine($"{at}: {Off(ViewportMeasure.Pixel(matrix, Wide, High, at.PointMm))} px, and {least} at least");
            Assert.Equal(6.0, Math.Sqrt((at.PointMm.Y * at.PointMm.Y) + (at.PointMm.Z * at.PointMm.Z)), 6);
            Assert.InRange(Off(ViewportMeasure.Pixel(matrix, Wide, High, at.PointMm)), least - 1e-3, least + 0.02);
        }
    }

    /// <summary>Where one hole runs into another the edge of the first is gone, and the second's is taken.</summary>
    [Fact]
    public void AnEdgeAnotherHoleHasTakenIsNone()
    {
        var path = Plates(new NewHole { RadiusMm = 4.0, Through = "x", AtMm = [30.0, 0.0, 0.0] });
        var px = PxPerMm(ViewportCommand.Execute(path));
        var small = Math.Round(5.0 / px, 3);
        File.WriteAllText(path, ElectrodeCommand.Cut(path, "wall", new NewHole { RadiusMm = small, Through = "x", AtMm = [30.0, 4.0, 0.0] }).Text);

        var scene = ViewportCommand.Execute(path);
        var at = At(scene, (Upstream(scene), 0.0), (28.5, 4.0 + (1.0 / px), 0.0))!;

        output.WriteLine($"{px} px a mm, {small} mm: {at}");
        Assert.Equal((4.0 + small, 0.0), (Math.Round(at.PointMm.Y, 9), Math.Round(at.PointMm.Z, 9)));
    }

    /// <summary>The hole in the mirror image of a plate is measured where the image is.</summary>
    [Fact]
    public void AHoleInTheImageIsWhereTheImageIs()
    {
        var path = Plates(new NewHole { RadiusMm = 4.0, Through = "x", AtMm = [30.0, 0.0, 0.0] });
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"solve3d\": {", "\"solve3d\": { \"reflectAboutX\": { \"value\": 100, \"unit\": \"mm\" },", StringComparison.Ordinal));
        var scene = ViewportCommand.Execute(path);

        // From the far side, where the image is the one in front.
        var (one, other) = (At(scene, (-Upstream(scene), 0.0), (171.5, 4.0, 0.1), 0.0, 2.0)!, At(scene, (-Upstream(scene), 0.0), (171.5, -4.0, 0.1), 0.0, 2.0)!);

        output.WriteLine($"{one} {other}");
        Assert.All([one, other], p => Assert.Equal(("wall", 171.5), (p.On, Math.Round(p.PointMm.X, 9))));
        Assert.Equal(8.0, Math.Abs(one.PointMm.Y - other.PointMm.Y), 9);
    }

    /// <summary>A plate that is turned is as thick and as long as it is declared, and its hole as wide, on its own axes; and so is its mirror image.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATurnedPlateIsMeasuredAlongItself(bool image)
    {
        var path = Plates(new NewHole { RadiusMm = 4.0, Through = "x", AtMm = [30.0, 0.5, -0.25] }, 33.0);

        if (image)
        {
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"solve3d\": {", "\"solve3d\": { \"reflectAboutX\": { \"value\": 100, \"unit\": \"mm\" },", StringComparison.Ordinal));
        }

        var scene = ViewportCommand.Execute(path);
        var plate = scene.Conductors.Where(c => c.Name == "wall").ToList();
        Assert.Equal(image ? 2 : 1, plate.Count);

        var turn = plate[0].Solid!.TurnedBy(aboutMiddle: true)!.Value;

        // A place on the plate's own axes from its middle, where it is in the instrument.
        (double X, double Y, double Z) Of(double x, double y, double z)
        {
            var (dx, dy, dz) = turn.Turn.Apply(x, y, z);
            return ((image ? 200.0 - 30.0 : 30.0) + (image ? -dx : dx), 0.5 + dy, -0.25 + dz);
        }

        // Its thickness and its length, on its side towards the viewer.
        var front = At(scene, (0.0, 0.0), Of(-1.5, 3.0, 10.0), 2.0, 1.0)!;
        var back = At(scene, (0.0, 0.0), Of(1.5, 3.0, 10.0), 2.0, 1.0)!;
        var top = At(scene, (0.0, 0.0), Of(0.0, 12.0, 10.0), 2.0, 1.0)!;
        var foot = At(scene, (0.0, 0.0), Of(0.0, -12.0, 10.0), 2.0, 1.0)!;

        output.WriteLine($"{front} {back} {top} {foot}");
        Assert.All([front, back, top, foot], p => Assert.Equal("wall", p.On));
        Assert.Equal(3.0, new MeasuredLine(front, back).LengthMm, 9);
        Assert.Equal(24.0, new MeasuredLine(top, foot).LengthMm, 9);

        // Its hole, between the two ends of its width along the axis the plate is turned about.
        var view = ((image ? -0.7 : 0.7) * Upstream(scene), 0.0);
        var (one, other) = (At(scene, view, Of(-1.5, 0.0, 4.0), 1.0, 1.0)!, At(scene, view, Of(-1.5, 0.0, -4.0), 1.0, 1.0)!);

        output.WriteLine($"{one} {other}");
        Assert.Equal("wall", one.On);
        Assert.Equal(8.0, new MeasuredLine(one, other).LengthMm, 9);
        Assert.Equal(8.0, Math.Abs(one.PointMm.Z - other.PointMm.Z), 9);
    }

    /// <summary>A bore through the round side of a rod has an edge too, and on a cut the edge of a hole is where the cut has it.</summary>
    [Fact]
    public void ABoreInARodAndAHoleOnACut()
    {
        var path = Path.Combine(_root, "rod.json");
        ProjectCommands.New(path, "template", "empty-3d-box");
        File.WriteAllText(path, ElectrodeCommand.Add(path, new NewElectrode("cylinder", [30.0, 0.0, 0.0]) { Name = "rod", RadiusMm = 6.0, LengthMm = 24.0, Axis = "z" }).Text);
        File.WriteAllText(path, ElectrodeCommand.Cut(path, "rod", new NewHole { RadiusMm = 3.0, Through = "y", AtMm = [30.0, 0.0, 0.0] }).Text);

        var scene = ViewportCommand.Execute(path);

        foreach (var way in new[] { -1.0, 1.0 })
        {
            var along = At(scene, (0.0, -90.0), (30.0, 6.0, 3.0 * way), 1.0, 2.0)!;
            var across = At(scene, (0.0, -90.0), (30.0 + (3.0 * way), Math.Sqrt(27.0), 0.0), 2.0, 1.0)!;

            output.WriteLine($"{along} {across}");
            Assert.Equal((30.0, 3.0 * way), (Math.Round(along.PointMm.X, 9), Math.Round(along.PointMm.Z, 9)));
            Assert.Equal(6.0, along.PointMm.Y, 9);
            Assert.Equal((30.0 + (3.0 * way), 0.0), (Math.Round(across.PointMm.X, 9), Math.Round(across.PointMm.Z, 9)));
            Assert.Equal(Math.Sqrt(27.0), across.PointMm.Y, 9);
        }

        var cut = CuttingPlane.Make(scene, "xy", 0.0).Facing(new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High));
        var ends = new[] { -1.0, 1.0 }.Select(way => At(scene, (0.0, 0.0), (30.0 + (3.0 * way), 1.0, 0.0), 2.0, 0.0, cut)!).ToList();

        output.WriteLine($"{ends[0]} {ends[1]}");
        Assert.Equal(6.0, Math.Abs(ends[1].PointMm.X - ends[0].PointMm.X), 9);
        Assert.All(ends, e => Assert.Equal((1.0, 0.0), (Math.Round(e.PointMm.Y, 6), Math.Round(e.PointMm.Z, 9))));
    }
}
