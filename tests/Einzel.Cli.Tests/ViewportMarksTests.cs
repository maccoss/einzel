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

        // The first drawn is found, and with either selected the other is.
        var scene = ViewportCommand.Execute(path);
        var matrix = Matrix(scene);
        var upright = ViewportPicture.Marks(scene)[0].Lines[0].PointsMm;
        var (x, y) = Pixel(matrix, upright[0], upright[1], upright[2]);
        PlacedMark? At(PlacedMark? after, double off = 0.0) => ViewportMarks.At(scene, [], matrix, matrix, Wide, High, x + off, y, after);

        Assert.True(marks[0].Same(At(null)));
        Assert.True(marks[1].Same(At(marks[0])));
        Assert.True(marks[0].Same(At(marks[1])));
        Assert.True(marks[0].Same(At(marks[0] with { Name = "another" })));
        Assert.Null(At(marks[0], -400.0));
    }

    /// <summary>What a cut covers is not found through it, though what the metal hides is drawn over the metal.</summary>
    [Fact]
    public void WhatACutCoversIsNotFound()
    {
        var scene = Lens();
        var matrix = Matrix(scene);
        var cut = CuttingPlane.Make(scene, "xy", 0.0).Facing(matrix);
        var (covered, clear) = (0, 0);

        foreach (var line in ViewportPicture.EndMarks(scene))
        {
            for (var i = 0; i + 2 < line.PointsMm.Count; i += 3)
            {
                var (px, py, pz) = (line.PointsMm[i], line.PointsMm[i + 1], line.PointsMm[i + 2]);
                var (x, y) = Pixel(matrix, px, py, pz);
                var picture = ViewportPicture.Compose(scene, cut: cut, throughMetal: true);
                var face = ViewportPick.At([picture.Single(l => l.Name == "cut")], matrix, Wide / High, (2.0 * x / Wide) - 1.0, 1.0 - (2.0 * y / High), (0, 0, 0));

                // Well behind the face, and at a place where nothing nearer the viewer is within reach.
                double Depth(double x, double y, double z) => (matrix[2] * x) + (matrix[6] * y) + (matrix[10] * z);
                var behind = face.OnSurface && Depth(px, py, pz) - Depth(face.PointMm.X, face.PointMm.Y, face.PointMm.Z) > 0.01;

                if (behind && ViewportMarks.At(scene, picture, matrix, matrix, Wide, High, x, y) is null)
                {
                    covered++;
                }
                else if (!behind && ViewportMarks.At(scene, picture, matrix, matrix, Wide, High, x, y) is not null)
                {
                    clear++;
                }
            }
        }

        Assert.True(covered > 0 && clear > 0, $"{covered} covered and {clear} clear");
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

    /// <summary>
    /// A mark is turned by a handle at its arrow: whichever way each is turned, dragging the handle to where the new way would have it gives that way,
    /// and its outline turns about its place with it.
    /// </summary>
    [Fact]
    public void AMarkIsTurnedByItsHandle()
    {
        var scene = Marked();
        var ways = new List<double[]> { new[] { 0.0, 1, 0 }, new[] { 0.0, -1, 0 }, new[] { 0.0, 0, 1 }, new[] { 0.0, 0, -1 } };
        var tried = 0;

        foreach (var view in new[] { "iso", "side", "top" })
        {
            var matrix = Matrix(scene, view);

            foreach (var mark in ViewportMarks.Of(scene))
            {
                var handle = ViewportMarks.TurnHandle(scene, mark, null, matrix, Wide, High);

                Assert.NotNull(handle);

                var (lines, handles) = ViewportMarks.Selected(scene, mark, null, matrix, Wide, High);
                var at = Pixel(matrix, mark.PointMm[0], mark.PointMm[1], mark.PointMm[2]);
                Assert.Equal(handle, handles[0]);
                Assert.Equal(mark.RadiusMm is null ? 1 : 2, handles.Count);
                Assert.Equal(new[] { at.X, at.Y, handle.XPx, handle.YPx }.Select(v => Math.Round(v, 6)), lines[^1].Select(v => Math.Round(v, 6)));

                foreach (var way in ways)
                {
                    var there = ViewportMarks.TurnHandle(scene, mark, new ElectrodeStep('z', 90, [0, 0, 0]) { Facing = way }, matrix, Wide, High)!;
                    var (x, y) = Pixel(matrix, mark.PointMm[0], mark.PointMm[1], mark.PointMm[2]);

                    // Straight at the viewer there is nowhere to drag it to.
                    if (Math.Sqrt(Math.Pow(there.XPx - x, 2) + Math.Pow(there.YPx - y, 2)) < 15.0)
                    {
                        continue;
                    }

                    var step = ViewportMarks.Turn(scene, mark, matrix, Wide, High, there.XPx - handle.XPx, there.YPx - handle.YPx)!;
                    Assert.Equal(way, step.Facing!.Select(d => d + 0.0));
                    Assert.Equal(90.0, step.Mm, 6);
                    tried++;

                    var outline = ViewportMarks.Outline(scene, mark, step, matrix, Wide, High);
                    var before = ViewportMarks.Outline(scene, mark, null, matrix, Wide, High);
                    Assert.Equal(before.Select(l => l.Count), outline.Select(l => l.Count));
                }
            }
        }

        Assert.True(tried >= 40, $"{tried} turns tried");
    }

    /// <summary>Whole degrees about one axis, onto an axis where it is within three of one, and the way the mouse is in once it is farther off than the handle reaches.</summary>
    [Fact]
    public void ATurnIsInWholeDegrees()
    {
        var scene = Lens();
        var source = ViewportMarks.Of(scene)[0];
        var matrix = Matrix(scene, "side");
        var handle = ViewportMarks.TurnHandle(scene, source, null, matrix, Wide, High)!;
        var (x, y) = Pixel(matrix, source.PointMm[0], source.PointMm[1], source.PointMm[2]);
        var arm = handle.XPx - x;

        Assert.Equal(y, handle.YPx, 6);

        foreach (var (degrees, reach, got) in new[] { (30.0, 1.0, 30.0), (30.4, 1.0, 30.0), (30.0, 5.0, 30.0), (2.0, 1.0, 0.0), (88.0, 1.0, 90.0), (-45.0, 1.0, 45.0) })
        {
            var (across, up) = (arm * reach * Math.Cos(degrees * Math.PI / 180.0), arm * reach * Math.Sin(degrees * Math.PI / 180.0));
            var step = ViewportMarks.Turn(scene, source, matrix, Wide, High, across - arm, -up)!;

            Assert.Equal('z', got == 0.0 ? 'z' : step.Axis);
            Assert.Equal(got, step.Mm, 6);
            Assert.Equal(Math.Cos(got * Math.PI / 180.0), step.Facing![0], 6);
            Assert.Equal(Math.Sign(degrees) * Math.Sin(got * Math.PI / 180.0), step.Facing[1], 6);
        }

        // About y as well, seen from above, where the way it had has a part along the second of the two axes that turn.
        matrix = Matrix(scene, "top");
        handle = ViewportMarks.TurnHandle(scene, source, null, matrix, Wide, High)!;
        (x, y) = Pixel(matrix, source.PointMm[0], source.PointMm[1], source.PointMm[2]);
        arm = handle.XPx - x;

        foreach (var degrees in new[] { 30.0, -50.0 })
        {
            var (across, down) = (arm * Math.Cos(degrees * Math.PI / 180.0), arm * Math.Sin(degrees * Math.PI / 180.0));
            var step = ViewportMarks.Turn(scene, source, matrix, Wide, High, across - arm, down)!;

            Assert.Equal(('y', Math.Abs(degrees)), (step.Axis, Math.Round(step.Mm, 6)));
            Assert.Equal([Math.Cos(degrees * Math.PI / 180.0), 0.0, Math.Sin(degrees * Math.PI / 180.0)], step.Facing!.Select(d => d + 0.0), (a, b) => Math.Abs(a - b) < 1e-6);
        }

        // End on, a pixel would be many degrees.
        Assert.Null(ViewportMarks.TurnHandle(scene, source, null, Matrix(scene, "front"), Wide, High));
    }

    /// <summary>The outline of one turned is the mark a model turned so has.</summary>
    [Fact]
    public void TheOutlineOfATurnIsTheMarkItMakes()
    {
        var scene = Lens();
        var path = Path.Combine(_root, "lens.json");
        var matrix = Matrix(scene);
        var source = ViewportMarks.Of(scene)[0];

        foreach (var way in new[] { new[] { 0.0, 1.0, 0.0 }, new[] { 0.8, 0.0, 0.6 } })
        {
            File.WriteAllText(path, PlaceCommand.Turn(path, PlaceKind.Source, null, way).Text);

            var arrow = ViewportMarks.Outline(ViewportCommand.Execute(path), source, null, matrix, Wide, High)[3];
            var ghost = ViewportMarks.Outline(scene, source, new ElectrodeStep('z', 1, [0, 0, 0]) { Facing = way }, matrix, Wide, High)[3];

            Assert.All(arrow.Zip(ghost), p => Assert.Equal(p.First, p.Second, 0.5));
        }

        // Right round.
        var about = ViewportMarks.Outline(scene, source, new ElectrodeStep('z', 180, [0, 0, 0]) { Facing = [-1, 0, 0] }, matrix, Wide, High)[3];
        var was = ViewportMarks.Outline(scene, source, null, matrix, Wide, High)[3];
        Assert.Equal((2.0 * was[0]) - was[2], about[2], 6);
        Assert.Equal((2.0 * was[1]) - was[3], about[3], 6);
    }

    /// <summary>A detector with an edge has a square handle off it: pulled out it reaches farther by what the mouse went, and its outline is the edge it will have.</summary>
    [Fact]
    public void ADetectorIsMadeLargerByItsEdge()
    {
        var scene = Marked();
        var marks = ViewportMarks.Of(scene);
        var mark = marks[3];
        var path = Path.Combine(_root, "sized.json");

        Assert.Equal(5.0, mark.RadiusMm);
        Assert.All(marks.Where(m => m.RadiusMm is null), m => Assert.Null(ViewportMarks.SizeHandle(m, null, Matrix(scene), Wide, High)));

        foreach (var view in new[] { "iso", "side", "top", "front" })
        {
            var matrix = Matrix(scene, view);
            var handle = ViewportMarks.SizeHandle(mark, null, matrix, Wide, High)!;
            var (x, y) = Pixel(matrix, mark.PointMm[0], mark.PointMm[1], mark.PointMm[2]);
            var scale = Math.Sqrt((handle.AcrossPx * handle.AcrossPx) + (handle.DownPx * handle.DownPx));

            // Off the edge by the standoff, along the way the ring is widest on the picture.
            Assert.Equal((5.0 * scale) + ElectrodeHandles.StandoffPixels, Math.Sqrt(Math.Pow(handle.XPx - x, 2) + Math.Pow(handle.YPx - y, 2)), 6);

            var ring = ViewportMarks.Outline(scene, mark, null, matrix, Wide, High)[0];
            var widest = Enumerable.Range(0, ring.Count / 2).Max(i => Math.Sqrt(Math.Pow(ring[2 * i] - x, 2) + Math.Pow(ring[(2 * i) + 1] - y, 2)));
            Assert.InRange(5.0 * scale, widest - 1e-6, widest * 1.01);

            var handles = ViewportMarks.Selected(scene, mark, null, matrix, Wide, High).Handles;
            Assert.Contains(handle, handles);

            // Up the picture, but where the round one is in the way.
            Assert.True(handle.YPx <= y + 1e-6 || view == "top", $"{view} {handle.YPx} {y}");
            Assert.True(handles.Count == 1 || Math.Sqrt(Math.Pow(handles[0].XPx - handles[1].XPx, 2) + Math.Pow(handles[0].YPx - handles[1].YPx, 2)) >= ElectrodeTurn.ClearPixels);

            // Moved, it goes along; turned, the edge is not where it was and there is none until that is done.
            var moved = ViewportMarks.SizeHandle(mark, new ElectrodeStep('x', 3.0, [3.0, 1.0, 0.0]), matrix, Wide, High)!;
            var to = Pixel(matrix, mark.PointMm[0] + 3.0, mark.PointMm[1] + 1.0, mark.PointMm[2]);
            Assert.Equal((Math.Round(handle.XPx + to.X - x, 6), Math.Round(handle.YPx + to.Y - y, 6)), (Math.Round(moved.XPx, 6), Math.Round(moved.YPx, 6)));
            Assert.Null(ViewportMarks.SizeHandle(mark, new ElectrodeStep('z', 90, [0, 0, 0]) { Facing = [0.0, 1.0, 0.0] }, matrix, Wide, High));

            // Kept clear of the one it is turned by, wherever that is.
            var clear = ViewportMarks.SizeHandle(mark, null, matrix, Wide, High, handle with { XPx = handle.XPx + 5.0 })!;
            Assert.Equal((Math.Round((2.0 * x) - handle.XPx, 6), Math.Round((2.0 * y) - handle.YPx, 6)), (Math.Round(clear.XPx, 6), Math.Round(clear.YPx, 6)));
            Assert.Equal((-handle.AcrossPx, -handle.DownPx), (clear.AcrossPx, clear.DownPx));

            var step = ViewportMarks.Resize(mark, handle, 2.0 * handle.AcrossPx, 2.0 * handle.DownPx);
            Assert.Equal(2.0, step.Mm, 6);
            Assert.Equal(7.0, ViewportMarks.Radius(mark, step)!.Value, 9);

            // Drawn as the model it makes is.
            File.WriteAllText(path, PlaceCommand.Size(Path.Combine(_root, "marks.json"), "back", ViewportMarks.Radius(mark, step)).Text);
            var made = ViewportCommand.Execute(path);
            Assert.Equal(
                ViewportMarks.Outline(made, ViewportMarks.Of(made)[3], null, matrix, Wide, High)[0].Select(v => Math.Round(v, 4)),
                ViewportMarks.Outline(scene, mark, step, matrix, Wide, High)[0].Select(v => Math.Round(v, 4)));

            // Pulled in through its middle it is still a detector.
            Assert.True(ViewportMarks.Radius(mark, ViewportMarks.Resize(mark, handle, -9.0 * handle.AcrossPx, -9.0 * handle.DownPx)) > 0.0);
        }
    }
}
