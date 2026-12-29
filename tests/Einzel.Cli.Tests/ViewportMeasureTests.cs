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

        Assert.Null(At(lens, (0.0, -90.0), (31.0, 30.0, 0.0)));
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
}
