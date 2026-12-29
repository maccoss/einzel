using Einzel.Commands;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>What the picture marks beside the electrodes: finding one under the pointer, and dragging it.</summary>
public sealed class ViewportMarksTests : IDisposable
{
    private const double Wide = 800.0;
    private const double High = 600.0;

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-marks").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ViewportOutcome Marked()
    {
        var path = Path.Combine(_root, "marks.json");
        File.WriteAllText(path, PlaceCommandTests.WithMarks());
        return ViewportCommand.Execute(path);
    }

    private ViewportOutcome Lens()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        return ViewportCommand.Execute(path);
    }

    private static double[] Matrix(ViewportOutcome scene, string view = "iso") =>
        new ViewportCamera(scene, ViewportPicture.Views[view]).Matrix(Wide / High);

    private static (double X, double Y) Pixel(double[] m, double x, double y, double z) => (
        0.5 * Wide * (1.0 + (m[0] * x) + (m[4] * y) + (m[8] * z) + m[12]),
        0.5 * High * (1.0 - (m[1] * x) - (m[5] * y) - (m[9] * z) - m[13]));

    /// <summary>Each thing the model declares is one mark, with whose it is, and the picture draws what it always drew.</summary>
    [Fact]
    public void EachThingIsOneMark()
    {
        var scene = Marked();
        var marks = ViewportMarks.Of(scene);

        Assert.Equal(
            ["Ion source", "Source of heavy", "Detector", "Detector back", "Recording plane gate", "Recording plane 1"],
            marks.Select(m => m.Title));
        Assert.Equal([0.0, 5.0, 40.0, -20.0, 20.0, 25.0], marks.Select(m => Math.Round(m.PointMm[0], 9)));
        Assert.Equal(["xyz", "xyz", "x", "xyz", "x", "x"], marks.Select(m => m.Axes));

        Assert.Equal(ViewportPicture.Marks(scene).Sum(m => m.Lines.Count), ViewportPicture.EndMarks(scene).Count);
        Assert.All(ViewportPicture.Marks(scene), m => Assert.NotEmpty(m.Lines));
    }

    /// <summary>Two sources at one place are two marks, since each is moved by itself.</summary>
    [Fact]
    public void TwoSourcesAtOnePlaceAreTwo()
    {
        var path = Path.Combine(_root, "same.json");
        File.WriteAllText(path, PlaceCommandTests.WithMarks().Replace("\"start\", \"0\", \"0\"", "\"start - start\", \"0\", \"0\"", StringComparison.Ordinal));
        var marks = ViewportMarks.Of(ViewportCommand.Execute(path)).Where(m => m.Kind == PlaceKind.Source).ToList();

        Assert.Equal([null, "heavy"], marks.Select(m => m.Name));
        Assert.Equal(marks[0].PointMm, marks[1].PointMm);
    }

    /// <summary>Where every ion has a source of its own, each is named, the first too, and the one they do not use is not marked.</summary>
    [Fact]
    public void EveryIonWithItsOwnSourceIsNamed()
    {
        var path = Path.Combine(_root, "own.json");
        var text = PlaceCommandTests.WithMarks();
        var shared = text.IndexOf("\"source\"", StringComparison.Ordinal);

        // Nothing starts from the model's own then, and a model may not have one.
        text = text.Remove(shared, text.IndexOf("\"species\"", StringComparison.Ordinal) - shared);
        File.WriteAllText(path, text.Replace(
            "\"chargeNumber\": 1 },",
            "\"chargeNumber\": 1, \"source\": { \"position\": { \"value\": [2, 0, 0], \"unit\": \"mm\" }, \"direction\": { \"value\": [1, 0, 0] }, \"accelerationPotential\": { \"value\": 4000, \"unit\": \"V\" } } },",
            StringComparison.Ordinal));

        Assert.Equal(["light", "heavy"], ViewportMarks.Of(ViewportCommand.Execute(path)).Where(m => m.Kind == PlaceKind.Source).Select(m => m.Name));
    }

    /// <summary>Of two within reach it is the nearer.</summary>
    [Fact]
    public void OfTwoWithinReachItIsTheNearer()
    {
        var path = Path.Combine(_root, "near.json");
        File.WriteAllText(path, PlaceCommandTests.WithMarks().Replace("\"value\": 5, \"unit\": \"mm\", \"minimum\"", "\"value\": 0.25, \"unit\": \"mm\", \"minimum\"", StringComparison.Ordinal));
        var scene = ViewportCommand.Execute(path);

        // Looking along -z, the two sources 8 pixels apart, at the top of their uprights and clear of everything along x.
        const double Scale = 32;
        double[] matrix = [2 * Scale / Wide, 0, 0, 0, 0, 2 * Scale / High, 0, 0, 0, 0, 0.001, 0, 0, 0, 0, 1];
        var upright = ViewportPicture.Marks(scene)[0].Lines.Max(line => line.PointsMm[1]);
        PlacedMark? At(double mm) => ViewportMarks.At(scene, [], matrix, matrix, Wide, High, (0.5 * Wide) + (Scale * mm), (0.5 * High) - (Scale * upright));

        Assert.Null(At(0.075)!.Name);
        Assert.Equal("heavy", At(0.175)!.Name);
    }

    /// <summary>A mark is found on any of its lines, within reach of them and no farther.</summary>
    [Fact]
    public void AMarkIsFoundOnItsLines()
    {
        var scene = Marked();
        var matrix = Matrix(scene);
        PlacedMark? At(double x, double y) => ViewportMarks.At(scene, [], matrix, matrix, Wide, High, x, y);

        foreach (var (mark, lines) in ViewportPicture.Marks(scene))
        {
            var found = 0;

            foreach (var line in lines)
            {
                for (var i = 3; i + 2 < line.PointsMm.Count; i += 3)
                {
                    var (x, y) = Pixel(
                        matrix, 0.5 * (line.PointsMm[i] + line.PointsMm[i - 3]), 0.5 * (line.PointsMm[i + 1] + line.PointsMm[i - 2]),
                        0.5 * (line.PointsMm[i + 2] + line.PointsMm[i - 1]));

                    // Where two marks cross on the screen either may be the nearer.
                    Assert.NotNull(At(x, y));
                    found += mark.Same(At(x, y)) ? 1 : 0;
                }
            }

            Assert.True(found > 0, mark.Title);
        }

        // Straight above the topmost point of anything marked, just inside the reach and just outside it.
        var top = ViewportPicture.EndMarks(scene)
            .SelectMany(line => Enumerable.Range(0, line.PointsMm.Count / 3).Select(i => Pixel(matrix, line.PointsMm[3 * i], line.PointsMm[(3 * i) + 1], line.PointsMm[(3 * i) + 2])))
            .MinBy(p => p.Y);

        Assert.NotNull(At(top.X, top.Y - ViewportMarks.ReachPx + 0.5));
        Assert.Null(At(top.X, top.Y - ViewportMarks.ReachPx - 0.5));
    }

    /// <summary>One behind solid metal is not found through it, and is once the metal can be seen through or what it hides is drawn over it.</summary>
    [Fact]
    public void OneBehindMetalIsNotFound()
    {
        var scene = Lens();
        var (hidden, seen) = (0, 0);

        foreach (var view in new[] { "iso", "front" })
        {
            var matrix = Matrix(scene, view);

            foreach (var line in ViewportPicture.EndMarks(scene))
            {
                var (x, y) = Pixel(matrix, line.PointsMm[0], line.PointsMm[1], line.PointsMm[2]);
                PlacedMark? Through(IReadOnlyList<PictureLayer> metal) => ViewportMarks.At(scene, metal, matrix, matrix, Wide, High, x, y);

                Assert.NotNull(Through([]));
                Assert.NotNull(Through(ViewportPicture.Compose(scene, conductorOpacity: 0.3)));
                Assert.NotNull(Through(ViewportPicture.Compose(scene, throughMetal: true)));

                if (Through(ViewportPicture.Compose(scene)) is null)
                {
                    hidden++;
                }
                else
                {
                    seen++;
                }
            }
        }

        Assert.True(hidden > 0 && seen > 0, $"{hidden} hidden and {seen} seen");

        // And drawn over it, in a color no flight has.
        var over = ViewportPicture.Compose(scene, throughMetal: true).Single(l => l.Behind).Lines;

        Assert.Equal(ViewportPicture.EndMarks(scene).Count, over.Count(l => (l.R, l.G, l.B) == ViewportPicture.MarkBehindMetal));
    }

    /// <summary>The outline is the mark where it is, and moved it is each point moved by the drag.</summary>
    [Fact]
    public void TheOutlineFollowsTheDrag()
    {
        var scene = Marked();
        var matrix = Matrix(scene);
        var detector = ViewportMarks.Of(scene).Single(m => m.Kind == PlaceKind.Detector && m.Name is null);
        var stands = ViewportMarks.Outline(scene, detector, null, matrix, Wide, High);
        var moved = ViewportMarks.Outline(scene, detector, new ElectrodeStep('x', 3, [3, 0, 0]), matrix, Wide, High);
        var (dx, dy) = (0.5 * Wide * 3 * matrix[0], -0.5 * High * 3 * matrix[1]);

        Assert.Equal(ViewportPicture.Marks(scene).Single(m => m.Mark.Same(detector)).Lines.Count, stands.Count);
        Assert.Equal(stands.Count, moved.Count);

        foreach (var (a, b) in stands.Zip(moved))
        {
            for (var i = 0; i < a.Count; i += 2)
            {
                Assert.Equal(a[i] + dx, b[i], 6);
                Assert.Equal(a[i + 1] + dy, b[i + 1], 6);
            }
        }

        Assert.True(ViewportMarks.Holds(stands, stands[0][0], stands[0][1]));
        Assert.False(ViewportMarks.Holds(stands, -500, -500));
        Assert.False(ViewportMarks.Holds([], 0, 0));
    }

    /// <summary>A plane with no edge goes only the way that makes a difference; a source goes any way that shows.</summary>
    [Fact]
    public void ADragGoesOnlyWhereItMakesADifference()
    {
        var scene = Marked();
        var matrix = Matrix(scene);
        var marks = ViewportMarks.Of(scene);
        var detector = marks.Single(m => m.Kind == PlaceKind.Detector && m.Name is null);

        for (var turn = 0; turn < 12; turn++)
        {
            var (across, down) = (80 * Math.Cos(turn * Math.PI / 6), 80 * Math.Sin(turn * Math.PI / 6));

            Assert.True(ViewportMarks.Drag(detector, matrix, Wide, High, across, down) is null or { Axis: 'x' });
            Assert.NotNull(ViewportMarks.Drag(marks[0], matrix, Wide, High, across, down));
        }

        // As far along x as the mouse went the way x runs on the screen.
        var (px, py) = (0.5 * Wide * matrix[0] * 10, -0.5 * High * matrix[1] * 10);
        var step = ViewportMarks.Drag(detector, matrix, Wide, High, px, py)!;

        Assert.Equal('x', step.Axis);
        Assert.Equal(10.0, step.Mm, 0.5);

        // Seen along x a plane across it cannot be dragged at all.
        Assert.Null(ViewportMarks.Drag(detector, [0, 0, 1, 0, 0.02, 0, 0, 0, 0, 0.02, 0, 0, 0, 0, 0, 1], Wide, High, 50, 50));
    }

    /// <summary>The card's lines say where, which way, and what it does.</summary>
    [Fact]
    public void ACardSaysWhatItIs()
    {
        var marks = ViewportMarks.Of(Marked());

        Assert.Equal(["Ions start at x 5, y 0, z 0 mm, heading along x."], marks[1].Lines());
        Assert.Equal(["At x 40, y 0, z 0 mm, facing along -x. A flight ends here.", "It has no edge, so an ion that reaches it anywhere has arrived."], marks[2].Lines());
        Assert.Contains("It reaches 5 mm from there", marks[3].Lines()[1], StringComparison.Ordinal);
        Assert.Contains("flies on", marks[4].Lines()[0], StringComparison.Ordinal);
    }
}
