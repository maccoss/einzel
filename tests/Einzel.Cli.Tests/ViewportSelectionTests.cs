using Einzel.Commands;
using Einzel.Core.Results;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// How the picture marks the electrode clicked, and the key to the marks where flights stopped.
/// </summary>
public sealed class ViewportSelectionTests(ITestOutputHelper output)
{
    /// <summary>
    /// The electrode clicked keeps the color its potential gives it; every other is drawn two thirds
    /// of the way to the background; and with nothing selected nothing is faded.
    /// </summary>
    /// <remarks>
    /// A tint on the selected one would draw a voltage it does not hold, beside a legend saying what
    /// the colors mean, so the colors that are kept are the ones checked exactly.
    /// </remarks>
    [Fact]
    public void TheOthersFadeAndTheSelectedKeepsItsColor()
    {
        var scene = StillCameraTests.Scene(
            Holding(StillCameraTests.Box("high", 0, 0, 0, 0, 1, 1, 1), 500.0),
            Holding(StillCameraTests.Box("low", 0, 3, 0, 0, 4, 1, 1), -200.0),
            Holding(StillCameraTests.Box("ground", 0, 6, 0, 0, 7, 1, 1), 0.0));

        var plain = Colors(ViewportPicture.Compose(scene));
        var selected = scene.Conductors[1].Holding!;
        var marked = Colors(ViewportPicture.Compose(scene, selected: selected));
        var (gr, gg, gb) = ColorRamp.Ground;

        for (var i = 0; i < plain.Count; i++)
        {
            var (r, g, b) = plain[i];
            var expected = i == 1
                ? (r, g, b)
                : (r + (ViewportPicture.Faded * (gr - r)), g + (ViewportPicture.Faded * (gg - g)), b + (ViewportPicture.Faded * (gb - b)));

            output.WriteLine($"{scene.Conductors[i].Name}: {plain[i]} -> {marked[i]}");

            Assert.Equal(expected, marked[i]);
        }

        Assert.NotEqual(plain[0], marked[0]);
    }

    /// <summary>
    /// The outlines fade with the faces: a cross-section seen along its length is drawn as its
    /// outlines alone, and there they are all the fading has to work on.
    /// </summary>
    [Fact]
    public void TheOthersOutlinesFadeToo()
    {
        static ConductorSurface Rimmed(ConductorSurface conductor) =>
            conductor with { RimsMm = [[conductor.VerticesMm[0], conductor.VerticesMm[1], 0.0, conductor.VerticesMm[0] + 1.0, conductor.VerticesMm[1], 0.0]] };

        var scene = StillCameraTests.Scene(
            Rimmed(Holding(StillCameraTests.Box("high", 0, 0, 0, 0, 1, 1, 1), 500.0)),
            Rimmed(Holding(StillCameraTests.Box("low", 0, 3, 0, 0, 4, 1, 1), -200.0)));

        var plain = Layer(ViewportPicture.Compose(scene), "rims").Lines.Select(l => (l.R, l.G, l.B)).ToList();
        var marked = Layer(ViewportPicture.Compose(scene, selected: scene.Conductors[1].Holding!), "rims").Lines.Select(l => (l.R, l.G, l.B)).ToList();
        var (gr, gg, gb) = ColorRamp.Ground;
        var shade = ViewportPicture.RimShade;

        Assert.Equal(2, plain.Count);

        // The rim's own color before its shade is the face's: plain / shade, faded, then shaded again.
        var (r, g, b) = (plain[0].R / shade, plain[0].G / shade, plain[0].B / shade);
        var faded = (shade * (r + (ViewportPicture.Faded * (gr - r))), shade * (g + (ViewportPicture.Faded * (gg - g))), shade * (b + (ViewportPicture.Faded * (gb - b))));

        Assert.Equal(faded.Item1, marked[0].R, 12);
        Assert.Equal(faded.Item2, marked[0].G, 12);
        Assert.Equal(faded.Item3, marked[0].B, 12);
        Assert.Equal(plain[1], marked[1]);
    }

    /// <summary>
    /// A box goes round the selected electrode, stood off it on every side, and none goes round
    /// anything when nothing is selected or the selected one is hidden.
    /// </summary>
    [Fact]
    public void ABoxGoesRoundTheSelectedElectrode()
    {
        var scene = StillCameraTests.Scene(
            StillCameraTests.Box("a", 0, 0, 0, 0, 1, 2, 3),
            StillCameraTests.Box("b", 0, 5, -1, 2, 6, 1, 4));

        Assert.Empty(Layer(ViewportPicture.Compose(scene), "selection").Lines);

        var selected = scene.Conductors[1].Holding!;
        var lines = Layer(ViewportPicture.Compose(scene, selected: selected), "selection").Lines;

        Assert.Equal(4, lines.Count);

        var points = lines.SelectMany(Points).ToList();

        // Stood off the metal by three percent of its longest side, which is 2 mm here.
        var off = ViewportPicture.BoxStandoff * 2.0;

        Assert.Equal((5.0 - off, -1.0 - off, 2.0 - off), (points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)));
        Assert.Equal((6.0 + off, 1.0 + off, 4.0 + off), (points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z)));

        // All twelve edges, and no others: each corner pair along one axis.
        var edges = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in lines)
        {
            var p = Points(line).ToList();

            for (var i = 0; i + 1 < p.Count; i++)
            {
                var (a, b) = string.CompareOrdinal(p[i].ToString(), p[i + 1].ToString()) < 0 ? (p[i], p[i + 1]) : (p[i + 1], p[i]);
                var differing = (a.X != b.X ? 1 : 0) + (a.Y != b.Y ? 1 : 0) + (a.Z != b.Z ? 1 : 0);

                Assert.Equal(1, differing);
                edges.Add($"{a}-{b}");
            }
        }

        Assert.Equal(12, edges.Count);

        Assert.Empty(Layer(ViewportPicture.Compose(scene, hidden: new HashSet<string> { "b" }, selected: selected), "selection").Lines);
    }

    /// <summary>
    /// The box of a plate of a cross-section is as close to it whatever the depth of the picture, which is how far the ions drifted and
    /// nothing of the plate.
    /// </summary>
    /// <param name="deep">Half the depth.</param>
    [Theory]
    [InlineData(20.0)]
    [InlineData(500.0)]
    public void TheBoxOfALongElectrodeIsCloseToIt(double deep)
    {
        var scene = StillCameraTests.Scene(StillCameraTests.Box("plate", 0, 14, 0.5, -deep, 15, 5, deep));
        var lines = Layer(ViewportPicture.Compose(scene, selected: scene.Conductors[0].Holding), "selection").Lines;

        Assert.Equal(15.0 + (ViewportPicture.BoxStandoffAcross * 4.5), lines.SelectMany(Points).Max(p => p.X), 1e-12);
    }

    /// <summary>
    /// Parts of one electrode that meet are one box, as a printed board's pieces are, and parts that
    /// do not are a box each, as a mirror image across the instrument is. A part of another electrode
    /// with the same name in another element is not selected.
    /// </summary>
    [Fact]
    public void PartsThatMeetAreOneBoxAndPartsApartAreTwo()
    {
        var scene = StillCameraTests.Scene(
            StillCameraTests.Box("board", 0, 0, 0, 0, 1, 1, 0),
            StillCameraTests.Box("board", 0, 1, 0, 0, 2, 1, 0),
            StillCameraTests.Box("board", 0, -9, 0, 0, -8, 1, 0),
            StillCameraTests.Box("board", 1, 20, 0, 0, 21, 1, 0));

        var lines = Layer(ViewportPicture.Compose(scene, selected: scene.Conductors[0].Holding), "selection").Lines;

        Assert.Equal(8, lines.Count);

        var reach = lines.SelectMany(Points).Max(p => p.X);

        Assert.Equal(2.0 + (ViewportPicture.BoxStandoff * 2.0), reach);
        Assert.True(ViewportPicture.IsSelected(scene.Conductors[2], scene.Conductors[0].Holding));
        Assert.False(ViewportPicture.IsSelected(scene.Conductors[3], scene.Conductors[0].Holding));
    }

    /// <summary>
    /// The key says what each color of the stop marks means and how many drawn flights ended so, in
    /// one order, leaving out a way no flight ended; and the marks are the colors the key gives.
    /// </summary>
    [Fact]
    public void TheKeyCountsTheMarks()
    {
        var scene = StillCameraTests.Scene() with
        {
            Trajectories =
            [
                Path(PathEnd.Lost), Path(PathEnd.Arrived), Path(PathEnd.Arrived),
                Path(PathEnd.Unfinished), Path(PathEnd.Arrived), Path(PathEnd.Lost),
                Path(PathEnd.Unfinished) with { GaveUp = true },
                new TrajectoryPath([], [], "nothing drawn") { End = PathEnd.Lost },
            ],
            Ends = new FlightEnds([0.0, 0.0, 0.0], [1.0, 0.0, 0.0], [10.0, 0.0, 0.0], [-1.0, 0.0, 0.0], 1.0),
        };

        var key = ViewportPicture.StopKey(scene);

        Assert.Equal(["arrived", "lost", "still flying", "given up on"], key.Select(k => k.Label));
        Assert.Equal([3, 2, 1, 1], key.Select(k => k.Count));

        var marks = ViewportPicture.StopCrosses(scene, new ViewportCamera(scene, ViewportPicture.Views["iso"]).Matrix(1.0), 600.0, 600.0);

        foreach (var entry in key.GroupBy(k => (k.R, k.G, k.B)).Select(g => g.First() with { Count = g.Sum(k => k.Count) }))
        {
            Assert.Equal(2 * entry.Count, marks.Count(m => (m.R, m.G, m.B) == (entry.R, entry.G, entry.B)));
        }

        var arrivedOnly = scene with { Trajectories = [Path(PathEnd.Arrived)] };

        Assert.Equal(["arrived"], ViewportPicture.StopKey(arrivedOnly).Select(k => k.Label));
        Assert.Empty(ViewportPicture.StopKey(scene with { Ends = null }));
        Assert.Empty(ViewportPicture.StopKey(null));
    }

    private static TrajectoryPath Path(PathEnd end) =>
        new([[0.0, 0.0, 0.0], [1.0, 2.0, 3.0]], [1.0, 1.0], end.ToString()) { End = end };

    private static ConductorSurface Holding(ConductorSurface conductor, double volts) =>
        conductor with
        {
            PotentialVolts = volts,
            Holding = new ElectrodeHolding(conductor.Name, 0, Transparent: false, [new ElectrodeState(null, volts, volts, [])]),
        };

    private static PictureLayer Layer(IReadOnlyList<PictureLayer> picture, string name) =>
        picture.Single(layer => layer.Name == name);

    private static List<(double R, double G, double B)> Colors(IReadOnlyList<PictureLayer> picture) =>
        [.. Layer(picture, "conductors").Meshes.Select(m => (m.R, m.G, m.B))];

    private static IEnumerable<(double X, double Y, double Z)> Points(PictureLine line)
    {
        for (var i = 0; i + 2 < line.PointsMm.Count; i += 3)
        {
            yield return (line.PointsMm[i], line.PointsMm[i + 1], line.PointsMm[i + 2]);
        }
    }
}
