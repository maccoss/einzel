using Einzel.Commands;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>A drag across the picture, as a move of an electrode.</summary>
public sealed class ElectrodeDragTests
{
    private const double Wide = 800.0;
    private const double High = 600.0;

    // A picture looking along -z with x to the right and y up, so many pixels to a millimeter.
    private static double[] Straight(double pixelsPerMm) =>
        [2.0 * pixelsPerMm / Wide, 0, 0, 0, 0, 2.0 * pixelsPerMm / High, 0, 0, 0, 0, 0.001, 0, 0, 0, 0, 1];

    private static DeclaredElectrode Electrode(string axes = "xyz", bool radial = false, double? mirror = null) =>
        new("plate", 0, "box", 1, axes, [10, 5, 0], [20, 8, 2]) { Radial = radial, MirrorXMm = mirror };

    private static ElectrodeStep? Drag(DeclaredElectrode e, double[] matrix, double across, double down, (double, double, double)? at = null) =>
        ElectrodeDrag.Along(e, at ?? (15, 6, 1), matrix, Wide, High, across, down);

    /// <summary>The electrode goes as far as the mouse did, along the axis it mostly followed, in round steps.</summary>
    [Theory]
    [InlineData(10.0, 25.0, 4.0, 'x', 2.5)]
    [InlineData(10.0, -26.0, 9.0, 'x', -2.5)]
    [InlineData(10.0, 3.0, -40.0, 'y', 4.0)]
    [InlineData(4.0, 10.0, 0.0, 'x', 2.0)]
    [InlineData(200.0, 13.0, 0.0, 'x', 0.06)]
    public void ItGoesAsFarAsTheMouseAlongTheAxisItFollowed(double scale, double across, double down, char axis, double mm)
    {
        var step = Drag(Electrode(), Straight(scale), across, down)!;

        Assert.Equal((axis, mm), (step.Axis, step.Mm));
        Assert.Equal(mm, step.ByMm["xyz".IndexOf(axis)]);
        Assert.Equal(Math.Abs(mm), step.ByMm.Sum(Math.Abs));
    }

    /// <summary>A step is one, two or five of a decade and never fewer than three pixels.</summary>
    [Fact]
    public void AStepIsRoundAndCanBeSeen()
    {
        for (var scale = 0.01; scale < 5000.0; scale *= 1.37)
        {
            var step = ElectrodeDrag.StepMm(scale);
            var digit = step / Math.Pow(10.0, Math.Floor(Math.Log10(step) + 1e-9));

            Assert.True(Math.Round(digit, 6) is 1.0 or 2.0 or 5.0, $"{step}");
            Assert.InRange(step * scale, ElectrodeDrag.StepPixels * (1 - 1e-6), 2.6 * ElectrodeDrag.StepPixels);
        }
    }

    /// <summary>
    /// What cannot be seen is not dragged along, and an electrode that cannot go a way is not taken
    /// there however the mouse goes.
    /// </summary>
    [Fact]
    public void OnlyTheWaysItCanGoAndBeSeenToGo()
    {
        // z is end on here: a drag never goes along it, and an electrode free along z alone goes nowhere.
        Assert.NotEqual('z', Drag(Electrode(), Straight(10), 30, 30)!.Axis);
        Assert.Null(Drag(Electrode("z"), Straight(10), 30, 30));
        Assert.Null(Drag(Electrode(""), Straight(10), 30, 30));
        Assert.Equal('y', Drag(Electrode("y"), Straight(10), 40, -6)!.Axis);

        // Nearly end on, a fifth of its length showing: the mouse going exactly its way is x or y still.
        var turned = Straight(10);
        (turned[8], turned[9]) = (0.2 * turned[0] * 0.8, 0.2 * turned[5] * 0.6);
        Assert.Equal('x', Drag(Electrode(), turned, 32, -24)!.Axis);
        (turned[8], turned[9]) = (0.4 * turned[0] * 0.8, 0.4 * turned[5] * 0.6);
        Assert.Equal('z', Drag(Electrode(), turned, 32, -24)!.Axis);

        // Seen from the shipped angle every axis can be followed.
        using var room = new TempModel("einzel-lens");
        var matrix = new ViewportCamera(ViewportCommand.Execute(room.Path), ViewportPicture.Views["iso"]).Matrix(Wide / High);

        for (var a = 0; a < 3; a++)
        {
            var (x, y) = (200 * matrix[4 * a] * Wide / 20.0, -200 * matrix[(4 * a) + 1] * High / 20.0);
            var step = Drag(Electrode(), matrix, x, y)!;

            Assert.Equal("xyz"[a], step.Axis);
            Assert.InRange(step.Mm, 18.0, 22.0);
        }
    }

    /// <summary>
    /// A ring dragged away from the axis grows whichever side of it was taken hold of, and a mirror
    /// image dragged toward the mirror sends the electrode itself toward it.
    /// </summary>
    [Fact]
    public void ARingGrowsOutwardAndAnImageGoesTheOtherWay()
    {
        var ring = Electrode("xy", radial: true);

        Assert.Equal(2.0, Drag(ring, Straight(10), 0, -20, (15, 6, 0))!.Mm);
        Assert.Equal(2.0, Drag(ring, Straight(10), 0, 20, (15, -6, 0))!.Mm);

        var mirrored = Electrode("xy", mirror: 30.0);

        Assert.Equal(2.0, Drag(mirrored, Straight(10), 20, 0, (15, 6, 0))!.Mm);
        Assert.Equal(-2.0, Drag(mirrored, Straight(10), 20, 0, (45, 6, 0))!.Mm);
    }

    /// <summary>
    /// A tube taken hold of anywhere on the side seen is made wider by dragging away from its axis, the
    /// middle of it included, and in every named view; looking along it, by dragging away from its center.
    /// </summary>
    [Theory]
    [InlineData("side")]
    [InlineData("top")]
    [InlineData("iso")]
    [InlineData("front")]
    public void ATubeIsWidenedFromAnywhereOnIt(string view)
    {
        using var room = new TempModel("einzel-lens");
        var matrix = new ViewportCamera(ViewportCommand.Execute(room.Path), ViewportPicture.Views[view]).Matrix(Wide / High);
        var tube = Electrode("xy", radial: true);

        (double X, double Y) Px(double x, double y, double z) => (
            0.5 * Wide * ((matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z)),
            -0.5 * High * ((matrix[1] * x) + (matrix[5] * y) + (matrix[9] * z)));

        var axis = Px(1, 0, 0);
        var length = Math.Sqrt((axis.X * axis.X) + (axis.Y * axis.Y));
        var perMm = Math.Max(length, Math.Max(Math.Abs(Px(0, 1, 0).Y), Math.Abs(Px(0, 0, 1).X)));
        var endOn = length < 0.25 * perMm;

        for (var turn = 0; turn < 24; turn++)
        {
            var (sin, cos) = Math.SinCos(((turn * 15.0) + 0.01) * Math.PI / 180.0);
            var at = (X: 15.0, Y: 12.0 * cos, Z: 12.0 * sin);
            var seen = Px(0, at.Y, at.Z);

            // Straight across the axis on the screen, toward the side it was taken hold of.
            var (ax, ay) = endOn ? seen : (-axis.Y, axis.X);
            var size = Math.Sqrt((ax * ax) + (ay * ay));
            var side = endOn || ((ax * seen.X) + (ay * seen.Y)) >= 0.0 ? 1.0 : -1.0;
            var (dx, dy) = (side * 60.0 * ax / size, side * 60.0 * ay / size);

            var wider = Drag(tube, matrix, dx, dy, at)!;
            var narrower = Drag(tube, matrix, -dx, -dy, at)!;

            Assert.Equal('y', wider.Axis);
            Assert.True(wider.Mm > 0.0, $"{view}, {turn * 15} degrees round: {wider.Mm}");
            Assert.Equal(-wider.Mm, narrower.Mm, 1e-9);
        }
    }

    /// <summary>The outline is the drawn electrode's box, moved as the metal would be.</summary>
    [Fact]
    public void TheOutlineIsWhereTheMetalWouldBe()
    {
        using var room = new TempModel("einzel-lens");
        var scene = ViewportCommand.Execute(room.Path);
        var center = ViewportElectrodes.Of(scene).Single(e => e.Name == "center");
        var declared = ElectrodeCommand.Find(room.Path, "center", center.Element)!;
        var matrix = Straight(4.0);

        (double Left, double Right, double Top, double Bottom) Box(double[] by)
        {
            var lines = ElectrodeDrag.Outline(scene, null, center, declared, new ElectrodeStep('x', by[0], by), matrix, Wide, High);
            var xs = lines.SelectMany(l => l.Where((_, i) => i % 2 == 0)).ToList();
            var ys = lines.SelectMany(l => l.Where((_, i) => i % 2 == 1)).ToList();
            return (xs.Min(), xs.Max(), ys.Min(), ys.Max());
        }

        var stands = Box([0, 0, 0]);

        // 36 to 60 mm at four pixels to one, from the middle of the picture, and three percent to spare.
        Assert.Equal(400 + (4 * (36 - 0.72)), stands.Left, 1.0);
        Assert.Equal(400 + (4 * (60 + 0.72)), stands.Right, 1.0);

        var along = Box([2, 0, 0]);
        Assert.Equal(stands.Left + 8, along.Left, 1e-9);
        Assert.Equal(stands.Right + 8, along.Right, 1e-9);
        Assert.Equal(stands.Top, along.Top, 1e-9);
        Assert.Equal(stands.Bottom, along.Bottom, 1e-9);

        // A ring moved out is larger on every side, by the 2 mm and by three percent of the 4 mm it is wider.
        var outward = Box([0, 2, 0]);
        Assert.Equal(stands.Top - 8 - 0.48, outward.Top, 0.05);
        Assert.Equal(stands.Bottom + 8 + 0.48, outward.Bottom, 0.05);

        // Moved in, as redrawn. Out would be cut off by the wall of the box, which the ring goes 0.208 mm into: that much more of it shows.
        var inward = Box([0, -2, 0]);
        var moved = ViewportCommand.ExecuteText(room.Path, ElectrodeCommand.Move(room.Path, "center", [0, -2]).Text);
        var narrower = ElectrodeDrag.Outline(
            moved, null, ViewportElectrodes.Of(moved).Single(e => e.Name == "center"), declared, null, matrix, Wide, High);
        Assert.Equal(inward.Top, narrower.SelectMany(l => l.Where((_, i) => i % 2 == 1)).Min() + (4 * 0.208), 0.1);
        Assert.Equal(inward.Bottom, narrower.SelectMany(l => l.Where((_, i) => i % 2 == 1)).Max() - (4 * 0.208), 0.1);

        // As the redrawn model has it.
        File.WriteAllText(room.Path, ElectrodeCommand.Move(room.Path, "center", [2, 0]).Text);
        var redrawn = ViewportCommand.Execute(room.Path);
        var there = ElectrodeDrag.Outline(
            redrawn, null, ViewportElectrodes.Of(redrawn).Single(e => e.Name == "center"), declared, null, matrix, Wide, High);
        Assert.Equal(along.Left, there.SelectMany(l => l.Where((_, i) => i % 2 == 0)).Min(), 0.1);
    }

    /// <summary>A small electrode is taken hold of by its outline, and a large one only by its metal.</summary>
    [Fact]
    public void ASmallOneIsHeldByItsOutline()
    {
        IReadOnlyList<IReadOnlyList<double>> Square(double x, double y, double side) =>
            [[x, y, x + side, y, x + side, y + side, x, y + side], [x, y, x, y], [x, y, x, y], [x, y, x, y]];

        Assert.True(ElectrodeDrag.Holds(Square(100, 100, 40), Wide, High, 120, 130));
        Assert.True(ElectrodeDrag.Holds(Square(100, 100, 40), Wide, High, 97, 130));
        Assert.False(ElectrodeDrag.Holds(Square(100, 100, 40), Wide, High, 160, 130));
        Assert.False(ElectrodeDrag.Holds(Square(100, 100, 300), Wide, High, 120, 130));
        Assert.False(ElectrodeDrag.Holds([], Wide, High, 120, 130));
    }

    private sealed class TempModel : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("einzel-drag").FullName;

        public TempModel(string template)
        {
            Path = System.IO.Path.Combine(_folder, "model.json");
            ProjectCommands.New(Path, "template", template);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(_folder, recursive: true);
    }
}
