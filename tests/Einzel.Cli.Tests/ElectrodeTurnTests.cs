using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel electrode turn</c>, and the row of the electrode's card that does it.</summary>
public sealed class ElectrodeTurnTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-turn").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    // An empty box with a block in it, 6 by 3 by 2 mm about (52, 6, -1), clear of the ions, typed or read from a file whose origin is far from it.
    private string With(bool part, Action<JsonObject>? edit = null)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        ProjectCommands.New(path, "template", "empty-3d-box");

        var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        var block = JsonNode.Parse(part
            ? """
              { "name": "block", "shape": "mesh", "file": "block.stl", "fileUnit": "mm", "offsetX": { "value": 41, "unit": "mm" },
                "offsetY": { "value": 6, "unit": "mm" }, "potential": { "value": 0, "unit": "V" } }
              """
            : """
              { "name": "block", "shape": "box", "potential": { "value": 0, "unit": "V" },
                "minX": { "value": 49, "unit": "mm" }, "maxX": { "value": 55, "unit": "mm" }, "minY": { "value": 4.5, "unit": "mm" },
                "maxY": { "value": 7.5, "unit": "mm" }, "minZ": { "value": -2, "unit": "mm" }, "maxZ": { "value": 0, "unit": "mm" } }
              """)!.AsObject();

        File.WriteAllText(Path.Combine(_root, "block.stl"), Block(8, -1.5, -2, 14, 1.5, 0));
        model["fields"]![0]!["solve3d"]!["electrodes"] = new JsonArray(block);
        edit?.Invoke(block);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private static string Block(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        double[][] p = [[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0], [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1]];
        int[][] faces = [[0, 2, 1], [0, 3, 2], [4, 5, 6], [4, 6, 7], [0, 1, 5], [0, 5, 4], [2, 3, 7], [2, 7, 6], [1, 2, 6], [1, 6, 5], [3, 0, 4], [3, 4, 7]];
        var text = new StringBuilder("solid block\n");

        foreach (var face in faces)
        {
            text.Append(" facet normal 0 0 0\n  outer loop\n");

            foreach (var corner in face)
            {
                text.Append(CultureInfo.InvariantCulture, $"   vertex {p[corner][0]:R} {p[corner][1]:R} {p[corner][2]:R}\n");
            }

            text.Append("  endloop\n endfacet\n");
        }

        return text.Append("endsolid block\n").ToString();
    }

    private static string Turn(string path, string about, double degrees)
    {
        var (text, outcome) = ElectrodeCommand.Turn(path, "block", about, degrees);

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, text);

        return text;
    }

    private static CompiledElectrode3D Metal(string path)
    {
        var read = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => $"{e.Path} {e.Constraint}")));
        return read.Model!.Fields[0].Solve3D!.Electrodes.Single();
    }

    // Whether a point in millimeters is in the 6 by 3 by 2 mm block once it has been turned about its middle: turned back, it is in the one that was not.
    private static bool Inside(double[] at, string about, double degrees)
    {
        double[] q = [at[0] - 52.0, at[1] - 6.0, at[2] + 1.0];
        var a = "xyz".IndexOf(about, StringComparison.Ordinal);
        var (b, c) = ((a + 1) % 3, (a + 2) % 3);
        var (cos, sin) = (Math.Cos(degrees * Math.PI / 180.0), Math.Sin(degrees * Math.PI / 180.0));
        var back = (double[])q.Clone();
        (back[b], back[c]) = ((cos * q[b]) + (sin * q[c]), (cos * q[c]) - (sin * q[b]));

        return Math.Abs(back[0]) < 3.0 && Math.Abs(back[1]) < 1.5 && Math.Abs(back[2]) < 1.0;
    }

    /// <summary>
    /// A block goes counterclockwise about its own middle by the angle asked for, whether it is typed or read from a file, and at once or in two goes:
    /// the metal is where arithmetic turns it to.
    /// </summary>
    [Theory]
    [InlineData("x", 90.0)]
    [InlineData("y", 37.0)]
    [InlineData("z", -20.0)]
    [InlineData("z", 65.0)]
    public void ItTurnsAboutItsMiddle(string about, double degrees)
    {
        foreach (var part in new[] { false, true })
        {
            foreach (var steps in new[] { 1, 2 })
            {
                var path = With(part);

                for (var i = 0; i < steps; i++)
                {
                    Turn(path, about, degrees / steps);
                }

                var metal = Metal(path);
                var random = new Random(4);
                var inside = 0;

                for (var i = 0; i < 4000; i++)
                {
                    double[] at = [48.0 + (8.0 * random.NextDouble()), 2.0 + (8.0 * random.NextDouble()), -5.0 + (8.0 * random.NextDouble())];
                    var within = Inside(at, about, degrees);

                    Assert.Equal(within, metal.SignedDistance(1e-3 * at[0], 1e-3 * at[1], 1e-3 * at[2]) < 0.0);
                    inside += within ? 1 : 0;
                }

                Assert.True(inside > 150, $"{inside} points in the metal");

                // One setting, however often it is turned.
                var settings = ModelJson.Parse(File.ReadAllText(path)).Parameters!.Where(p => p.Key.StartsWith("block", StringComparison.Ordinal)).ToList();
                var angle = Assert.Single(settings);
                Assert.Equal("blockTurnedAbout" + about.ToUpperInvariant(), angle.Key);
                Assert.Equal("deg", angle.Value.Unit);
                Assert.Equal(degrees, angle.Value.Value!.Value, 9);
            }
        }
    }

    /// <summary>A part can be turned about one axis and then another, and stays about its middle; a box says it is turned already.</summary>
    [Fact]
    public void OneAxisAndThenAnother()
    {
        var path = With(part: true);
        Turn(path, "x", 90.0);
        Turn(path, "z", 90.0);

        // 6 by 3 by 2 goes to 6 by 2 by 3 and then to 2 by 6 by 3.
        var box = Metal(path).Bounds;
        double[] mm = [1e3 * box.MinX, 1e3 * box.MaxX, 1e3 * box.MinY, 1e3 * box.MaxY, 1e3 * box.MinZ, 1e3 * box.MaxZ];
        Assert.Equal([51.0, 53.0, 3.0, 9.0, -2.5, 0.5], mm.Select(v => Math.Round(v, 6)));
        Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Turns);

        path = With(part: false);
        Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Turns);
        Turn(path, "x", 10.0);
        Assert.Equal("x", ElectrodeCommand.List(path).Electrodes.Single().Turns);
        Assert.Contains("about x already", Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(path, "block", "z", 5.0)).Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>What was written by hand is kept: a number is taken into the setting, and a formula has it added.</summary>
    [Fact]
    public void AnAngleWrittenByHandIsKept()
    {
        var path = With(part: false, block => (block["tiltAxis"], block["tiltHalfTurns"]) = ("y", new JsonObject { ["value"] = 0.1 }));
        Turn(path, "y", 12.0);
        Assert.Equal(30.0 / 180.0, Metal(path).TiltHalfTurns, 12);

        path = With(part: false, block => (block["tiltAxis"], block["tiltHalfTurns"]) = ("y", new JsonObject { ["expression"] = "0.05 + 0.05" }));
        Turn(path, "y", 12.0);
        Turn(path, "y", -3.0);
        Assert.Equal(27.0 / 180.0, Metal(path).TiltHalfTurns, 12);
        Assert.Contains("(0.05 + 0.05) + blockTurnedAboutY", (string?)JsonNode.Parse(File.ReadAllText(path))!["fields"]![0]!["solve3d"]!["electrodes"]![0]!["tiltHalfTurns"]!["expression"], StringComparison.Ordinal);

        // A part has no such likeness to itself: two thirds of the way round is a third the other way, and not a sixth.
        path = With(part: true);
        Turn(path, "x", 120.0);
        Turn(path, "x", 120.0);
        Assert.Equal(-120.0, ModelJson.Parse(File.ReadAllText(path)).Parameters!["blockTurnedAboutX"].Value!.Value, 9);

        // A box half way round is the box it was, and the format takes no more than a quarter turn either way.
        path = With(part: false);
        Turn(path, "z", 80.0);
        Turn(path, "z", 80.0);
        Assert.Equal(-20.0 / 180.0, Metal(path).TiltHalfTurns, 12);
    }

    /// <summary>
    /// Turned back to where it was first, a box is one that was never turned: the document is the one it was, and it can be cut and turned
    /// about another axis. It went on counting as turned, by 0 degrees.
    /// </summary>
    [Theory]
    [InlineData(30.0, -30.0)]
    [InlineData(90.0, 90.0)]
    public void OneTurnedBackWasNeverTurned(double there, double back)
    {
        var path = With(part: false);
        var before = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));

        Turn(path, "x", there);
        Turn(path, "x", back);

        Assert.Equal(before, ModelJson.Write(ModelJson.Parse(File.ReadAllText(path))));

        Turn(path, "y", 10.0);
        Turn(path, "y", -10.0);
        Assert.True(ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3 }).Outcome.Applied);
    }

    private const double Wide = 900.0;
    private const double High = 600.0;

    private static (ViewportOutcome Scene, ElectrodeHolding Selected, DeclaredElectrode Declared) Drawn(string path)
    {
        var scene = ViewportCommand.Execute(path);

        return (scene, ViewportElectrodes.Of(scene).Single(e => e.Name == "block"), ElectrodeCommand.Find(path, "block", 0)!);
    }

    private static ElectrodeHandle? Round(IReadOnlyList<ElectrodeHandle> handles) => handles.SingleOrDefault(h => h.Turning is not null);

    private static (double X, double Y) Px(double[] matrix, double x, double y, double z) => (
        0.5 * Wide * (1.0 + (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12]),
        0.5 * High * (1.0 - (matrix[1] * x) - (matrix[5] * y) - (matrix[9] * z) - matrix[13]));

    /// <summary>
    /// Pulled round the electrode's middle by an angle, the handle asks for that turn about the axis nearest the line of sight, from either side of
    /// it and from a corner, and goes where it was pulled.
    /// </summary>
    [Theory]
    [InlineData(0.0, 0.0, 'z')]
    [InlineData(180.0, 0.0, 'z')]
    [InlineData(0.0, -90.0, 'y')]
    [InlineData(0.0, 90.0, 'y')]
    [InlineData(90.0, 0.0, 'x')]
    [InlineData(-25.0, -20.0, 'z')]
    public void TheHandleTurnsItAsFarAsItIsPulled(double azimuth, double elevation, char about)
    {
        var path = With(part: false);
        var (scene, selected, declared) = Drawn(path);
        double[] matrix = [.. new ViewportCamera(scene, (azimuth, elevation)).Matrix(Wide / High)];
        IReadOnlyList<ElectrodeHandle> Handles(ElectrodeStep? step) => ElectrodeHandles.Of(scene, null, selected, declared, step, matrix, Wide, High);
        var handle = Round(Handles(null))!;

        Assert.Equal((about, 0.0, 180.0), (handle.Turning!.About, handle.Turning.FromDegrees, handle.Turning.AlikeDegrees));
        Assert.Same(handle, ElectrodeHandles.At([handle], handle.XPx + 3, handle.YPx - 3));

        // Where it is on the plane it goes round in, found on the picture from the two ways along that plane.
        var a = "xyz".IndexOf(about, StringComparison.Ordinal);
        var (b, c) = ((a + 1) % 3, (a + 2) % 3);
        double[] middle = [52.0, 6.0, -1.0];
        var o = Px(matrix, middle[0], middle[1], middle[2]);
        (double X, double Y) Way(int axis)
        {
            double[] to = [.. middle];
            to[axis] += 1.0;
            var p = Px(matrix, to[0], to[1], to[2]);
            return (p.X - o.X, p.Y - o.Y);
        }

        var (u, v) = (Way(b), Way(c));
        var (hx, hy) = (handle.XPx - o.X, handle.YPx - o.Y);
        var whole = (u.X * v.Y) - (u.Y * v.X);
        var (p1, p2) = (((hx * v.Y) - (hy * v.X)) / whole, ((u.X * hy) - (u.Y * hx)) / whole);

        foreach (var degrees in new[] { 4.0, 17.0, 45.0, 90.0, 130.0, -30.0, -142.0 })
        {
            var (sin, cos) = Math.SinCos(degrees * Math.PI / 180.0);
            var (q1, q2) = ((cos * p1) - (sin * p2), (sin * p1) + (cos * p2));
            var to = (X: o.X + (q1 * u.X) + (q2 * v.X), Y: o.Y + (q1 * u.Y) + (q2 * v.Y));
            var step = ElectrodeHandles.Drag(handle, to.X - handle.XPx, to.Y - handle.YPx)!;

            Assert.True(step.Turned);
            Assert.Equal((about, degrees), (step.Axis, step.Mm));
            Assert.All(step.ByMm, mm => Assert.Equal(0.0, mm));

            // It is the only one while the electrode is turned, and is under the mouse.
            var there = Assert.Single(Handles(step));
            Assert.Equal(to.X, there.XPx, 1e-6);
            Assert.Equal(to.Y, there.YPx, 1e-6);
        }

        // Farther out it is the same angle, and half way round a box is the box it was.
        Assert.Equal(0.0, ElectrodeHandles.Drag(handle, hx, hy)!.Mm);
        Assert.Equal(0.0, ElectrodeHandles.Drag(handle, -2.0 * hx, -2.0 * hy)!.Mm);
    }

    /// <summary>The outline of a turn is round the metal the turn makes, the mirror image's too, and no larger than the box needs.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheOutlineIsRoundTheMetalAsItWouldBe(bool part, bool mirrored)
    {
        var path = With(part);

        if (mirrored)
        {
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            model["fields"]![0]!["solve3d"]!["reflectAboutX"] = new JsonObject { ["value"] = 100, ["unit"] = "mm" };
            File.WriteAllText(path, model.ToJsonString());
        }

        var (scene, selected, declared) = Drawn(path);
        double[] matrix = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var scale = Px(matrix, 1, 0, 0).X - Px(matrix, 0, 0, 0).X;
        IReadOnlyList<IReadOnlyList<double>> Boxes(ElectrodeStep? step) => [.. ElectrodeDrag.Outline(scene, null, selected, declared, step, matrix, Wide, High).Where((_, i) => i % 4 == 0)];
        double Length(IReadOnlyList<double> l, int i) => Math.Sqrt(Math.Pow(l[(2 * i) + 2] - l[2 * i], 2) + Math.Pow(l[(2 * i) + 3] - l[(2 * i) + 1], 2));

        var stands = Boxes(null);
        var turned = Boxes(new ElectrodeStep('z', 25.0, [0, 0, 0]) { Turned = true });
        Assert.Equal(mirrored ? 2 : 1, turned.Count);

        Turn(path, "z", 25.0);
        var metal = ViewportCommand.Execute(path).Conductors.SelectMany(k => k.VerticesMm.Chunk(3)).Select(p => Px(matrix, p[0], p[1], p[2])).ToList();
        Assert.NotEmpty(metal);

        // Which side of each edge a place is on, all alike inside.
        bool Within(IReadOnlyList<double> l, (double X, double Y) p) => Enumerable.Range(0, 4)
            .Select(i => ((l[(2 * i) + 2] - l[2 * i]) * (p.Y - l[(2 * i) + 1])) - ((l[(2 * i) + 3] - l[(2 * i) + 1]) * (p.X - l[2 * i]))).ToList() is var s
            && (s.All(v => v >= 0) || s.All(v => v <= 0));

        Assert.All(metal, p => Assert.Contains(turned, box => Within(box, p)));

        for (var i = 0; i < turned.Count; i++)
        {
            Assert.Equal(Length(stands[i], 0), Length(turned[i], 0), 0.02 * scale);
            Assert.Equal(Length(stands[i], 1), Length(turned[i], 1), 0.02 * scale);
        }
    }

    /// <summary>One turned already goes on from where it stands, to whole degrees in all, and to square where it is nearly so.</summary>
    [Fact]
    public void ItGoesToWholeDegreesAndToSquare()
    {
        var path = With(part: false);
        Turn(path, "z", 17.3);

        var (scene, selected, declared) = Drawn(path);
        double[] side = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var handle = Round(ElectrodeHandles.Of(scene, null, selected, declared, null, side, Wide, High))!;
        Assert.Equal(17.3, handle.Turning!.FromDegrees, 1e-9);

        // Off the corner of the block as it stands: that far from the corner of the turned box, whichever way it is chosen.
        var o = Px(side, 52, 6, -1);
        var scale = Px(side, 1, 0, 0).X - Px(side, 0, 0, 0).X;
        var corners = new[] { (3.0, 1.5), (-3.0, 1.5), (-3.0, -1.5), (3.0, -1.5) }.Select(k =>
        {
            var (s, t) = Math.SinCos(17.3 * Math.PI / 180.0);
            return (X: o.X + (scale * ((t * k.Item1) - (s * k.Item2))), Y: o.Y - (scale * ((s * k.Item1) + (t * k.Item2))));
        });
        Assert.InRange(corners.Min(k => Math.Sqrt(Math.Pow(k.X - handle.XPx, 2) + Math.Pow(k.Y - handle.YPx, 2))), ElectrodeTurn.StandoffPixels - 0.01, ElectrodeTurn.ShortestArmPixels);

        double Pulled(double by)
        {
            var (sin, cos) = Math.SinCos(-by * Math.PI / 180.0);
            var (x, y) = (handle.XPx - o.X, handle.YPx - o.Y);
            return ElectrodeHandles.Drag(handle, (cos * x) - (sin * y) - x, (sin * x) + (cos * y) - y)!.Mm;
        }

        Assert.Equal(2.7, Pulled(3.1), 1e-9);
        Assert.Equal(-17.3, Pulled(-15.0), 1e-9);
        Assert.Equal(-13.3, Pulled(-13.4), 1e-9);
        Assert.Equal(72.7, Pulled(70.5), 1e-9);

        // Turned about z it cannot be turned about another axis, so looking along one there is nothing to take hold of.
        double[] end = [.. new ViewportCamera(scene, (90.0, 0.0)).Matrix(Wide / High)];
        Assert.Null(Round(ElectrodeHandles.Of(scene, null, selected, declared, null, end, Wide, High)));
    }

    /// <summary>There is none while a side is dragged or the electrode is shaped by its corners, nor on one that cannot be turned; and it goes along with a move.</summary>
    [Fact]
    public void WhereThereIsNoHandleToTurnItBy()
    {
        var path = With(part: false);
        var (scene, selected, declared) = Drawn(path);
        double[] side = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        ElectrodeHandle? Handle(DeclaredElectrode of, ElectrodeStep? step = null, char? outline = null) =>
            Round(ElectrodeHandles.Of(scene, null, selected, of, step, side, Wide, High, outline));
        var stands = Handle(declared)!;

        Assert.Null(Handle(declared, outline: 'z'));
        Assert.Null(Handle(declared, new ElectrodeStep('x', 1.0, [0, 0, 0]) { Face = "high-x" }));
        Assert.Null(Handle(declared with { Turns = string.Empty }));

        var moved = Handle(declared, new ElectrodeStep('x', 2.0, [2, 0, 0]))!;
        Assert.Equal(stands.XPx + (2.0 * (Px(side, 1, 0, 0).X - Px(side, 0, 0, 0).X)), moved.XPx, 1e-9);
        Assert.Equal(stands.YPx, moved.YPx, 1e-9);

        // Each has its line to the electrode, and one that cannot be turned has none.
        int Lines(DeclaredElectrode of) => ElectrodeDrag.Selected(scene, null, selected, of, null, side, Wide, High).Lines.Count;
        Assert.Equal(5, Lines(declared));
        Assert.Equal(4, Lines(declared with { Turns = string.Empty }));

        var step = new ElectrodeStep('z', 5.0, [0, 0, 0]) { Turned = true };
        Assert.True(step.Same(step with { }));
        Assert.False(step.Same(step with { Turned = false }));
        Assert.False(step.Same(step with { Axis = 'x' }));

        // The line ends at the handle, turned as it is.
        var (lines, handles) = ElectrodeDrag.Selected(scene, null, selected, declared, step, side, Wide, High);
        Assert.Equal([handles[0].XPx, handles[0].YPx], lines[^1].Skip(2));

        // And begins at the corner of the metal, 3 by 1.5 mm from its middle, by then five degrees round.
        var (sin, cos) = Math.SinCos(5.0 * Math.PI / 180.0);
        var corner = Px(side, 52.0 + (3.0 * cos) - (1.5 * sin), 6.0 + (3.0 * sin) + (1.5 * cos), -1.0);
        Assert.Equal(corner.X, lines[^1][0], 1e-6);
        Assert.Equal(corner.Y, lines[^1][1], 1e-6);
        Assert.InRange(Math.Sqrt(Math.Pow(lines[^1][0] - lines[^1][2], 2) + Math.Pow(lines[^1][1] - lines[^1][3], 2)), ElectrodeTurn.StandoffPixels - 0.01, ElectrodeTurn.ShortestArmPixels);
    }

    // Whether every drawn point of the metal is in one of the boxes, seen along z.
    private static void Holds(IReadOnlyList<IReadOnlyList<double>> lines, string path, double[] matrix)
    {
        var boxes = lines.Where((_, i) => i % 4 == 0).ToList();
        var metal = ViewportCommand.Execute(path).Conductors.SelectMany(k => k.VerticesMm.Chunk(3)).Select(p => Px(matrix, p[0], p[1], p[2])).ToList();
        Assert.NotEmpty(metal);
        Assert.All(metal, p => Assert.Contains(boxes, l =>
        {
            var s = Enumerable.Range(0, 4).Select(i => ((l[(2 * i) + 2] - l[2 * i]) * (p.Y - l[(2 * i) + 1])) - ((l[(2 * i) + 3] - l[(2 * i) + 1]) * (p.X - l[2 * i]))).ToList();
            return s.All(v => v >= 0) || s.All(v => v <= 0);
        }));

        // And each box has metal in it.
        Assert.All(boxes, l => Assert.Contains(metal, p => Math.Abs(p.X - (0.25 * (l[0] + l[2] + l[4] + l[6]))) + Math.Abs(p.Y - (0.25 * (l[1] + l[3] + l[5] + l[7]))) < 60.0));
    }

    /// <summary>A lopsided part that is turned already goes on about the middle its file gives it, which is not the middle of the box round it by then.</summary>
    [Fact]
    public void ALopsidedPartGoesOnAboutTheSamePlace()
    {
        var path = WithWedge();
        Turn(path, "z", 45.0);

        var (scene, selected, declared) = Drawn(path);
        double[] side = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var handle = Round(ElectrodeHandles.Of(scene, null, selected, declared, null, side, Wide, High))!;
        var o = Px(side, 52, 9, 3);
        var (hx, hy) = (handle.XPx - o.X, handle.YPx - o.Y);
        var (sin, cos) = Math.SinCos(-40.0 * Math.PI / 180.0);
        Assert.Equal(40.0, ElectrodeHandles.Drag(handle, (cos * hx) - (sin * hy) - hx, (sin * hx) + (cos * hy) - hy)!.Mm);

        // Half way round it is not the part it was, as a box is.
        Assert.Equal(180.0, Math.Abs(ElectrodeHandles.Drag(handle, -2.0 * hx, -2.0 * hy)!.Mm));

        var step = new ElectrodeStep('z', 45.0, [0, 0, 0]) { Turned = true };
        var lines = ElectrodeDrag.Outline(scene, null, selected, declared, step, side, Wide, High);
        Turn(path, "z", 45.0);
        Holds(lines, path, side);
    }

    /// <summary>Taken hold of and brought back, it is left at the angle it was at, whole or not and square or not.</summary>
    [Theory]
    [InlineData(1.5)]
    [InlineData(17.3)]
    public void BroughtBackItIsLeftAsItWas(double stands)
    {
        var path = With(part: false);
        Turn(path, "z", stands);
        var (scene, selected, declared) = Drawn(path);
        double[] side = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var handle = Round(ElectrodeHandles.Of(scene, null, selected, declared, null, side, Wide, High))!;

        Assert.Equal(0.0, ElectrodeHandles.Drag(handle, 0.0, 0.0)!.Mm);
        Assert.Equal(0.0, ElectrodeHandles.Drag(handle, 0.1, 0.1)!.Mm);
        Assert.NotEqual(0.0, ElectrodeHandles.Drag(handle, 20.0, 20.0)!.Mm);
    }

    /// <summary>One that touches the mirror is drawn as one with its image, and turned or moved the two go their own ways.</summary>
    [Fact]
    public void OneAtTheMirrorGoesTheOtherWayFromItsImage()
    {
        var path = With(part: false, block => (block["minX"], block["maxX"]) = (new JsonObject { ["value"] = 94, ["unit"] = "mm" }, new JsonObject { ["value"] = 100, ["unit"] = "mm" }));
        var model = JsonNode.Parse(File.ReadAllText(path))!;
        model["fields"]![0]!["solve3d"]!["reflectAboutX"] = new JsonObject { ["value"] = 100, ["unit"] = "mm" };
        File.WriteAllText(path, model.ToJsonString());

        var (scene, selected, declared) = Drawn(path);
        double[] side = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        IReadOnlyList<IReadOnlyList<double>> Outline(ElectrodeStep? step) => ElectrodeDrag.Outline(scene, null, selected, declared, step, side, Wide, High);
        Assert.Equal(4, Outline(null).Count);

        // Away from the mirror by 2 mm each end goes 2 mm outward.
        var scale = Px(side, 1, 0, 0).X - Px(side, 0, 0, 0).X;
        var (stands, moved) = (Outline(null)[0].Where((_, i) => i % 2 == 0).ToList(), Outline(new ElectrodeStep('x', -2.0, [-2, 0, 0]))[0].Where((_, i) => i % 2 == 0).ToList());
        Assert.InRange(stands.Min() - moved.Min(), 2.0 * scale, 2.3 * scale);
        Assert.InRange(moved.Max() - stands.Max(), 2.0 * scale, 2.3 * scale);

        var turned = Outline(new ElectrodeStep('z', 25.0, [0, 0, 0]) { Turned = true });
        Assert.Equal(8, turned.Count);
        Turn(path, "z", 25.0);
        Holds(turned, path, side);
    }

    /// <summary>In any view the handle is clear of the ones that change its size, whatever the electrode's shape, and stays off its corner as it is turned.</summary>
    [Fact]
    public void TheHandleIsClearOfTheOthers()
    {
        var path = With(part: false);
        var (scene, selected, _) = Drawn(path);
        var models = new List<DeclaredElectrode>();
        double[] sizes = [0.5, 2.0, 5.0, 14.0];

        foreach (var x in sizes)
        {
            foreach (var y in sizes)
            {
                foreach (var z in sizes)
                {
                    var model = JsonNode.Parse(File.ReadAllText(path))!;
                    var block = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!;

                    foreach (var (axis, middle, size) in new[] { ("X", 52.0, x), ("Y", 6.0, y), ("Z", -1.0, z) })
                    {
                        (block["min" + axis], block["max" + axis]) = (new JsonObject { ["value"] = middle - (0.5 * size), ["unit"] = "mm" }, new JsonObject { ["value"] = middle + (0.5 * size), ["unit"] = "mm" });
                    }

                    var file = Path.Combine(_root, "sized.json");
                    File.WriteAllText(file, model.ToJsonString());
                    models.Add(ElectrodeCommand.Find(file, "block", 0)!);
                }
            }
        }

        var moved = 0;

        foreach (var view in new[] { (-58.0, -24.0), (-32.0, -24.0), (0.0, 0.0), (0.0, -90.0), (90.0, 0.0), (-45.0, -35.0), (20.0, 40.0) })
        {
            double[] matrix = [.. new ViewportCamera(scene, view).Matrix(Wide / High)];

            foreach (var declared in models)
            {
                var handles = ElectrodeHandles.Of(scene, null, selected, declared, null, matrix, Wide, High);

                if (Round(handles) is not { } round)
                {
                    continue;
                }

                Assert.All(handles.Where(h => h.Turning is null), h =>
                    Assert.True(Math.Sqrt(Math.Pow(h.XPx - round.XPx, 2) + Math.Pow(h.YPx - round.YPx, 2)) >= ElectrodeTurn.ClearPixels, $"{view}: {h.Face}"));

                // As it begins to turn it is where it was.
                var held = Assert.Single(ElectrodeHandles.Of(scene, null, selected, declared, new ElectrodeStep(round.Turning!.About, 0.0, [0, 0, 0]) { Turned = true }, matrix, Wide, High));
                Assert.Equal(round.XPx, held.XPx, 1e-9);
                Assert.Equal(round.YPx, held.YPx, 1e-9);
                moved++;
            }
        }

        Assert.True(moved > 300, $"{moved}");
    }

    /// <summary>What a turned box can no longer have done to it is said as it is first turned, and once.</summary>
    [Fact]
    public void WhatATurnedBoxCannotHaveIsSaid()
    {
        var path = With(part: false);
        var (text, first) = ElectrodeCommand.Turn(path, "block", "z", 10.0);
        Assert.Contains(first.Notes, n => n.Contains("turn it back", StringComparison.Ordinal));
        File.WriteAllText(path, text);
        Assert.DoesNotContain(ElectrodeCommand.Turn(path, "block", "z", 10.0).Outcome.Notes, n => n.Contains("turn it back", StringComparison.Ordinal));
        Assert.DoesNotContain(ElectrodeCommand.Turn(With(part: true), "block", "z", 10.0).Outcome.Notes, n => n.Contains("turn it back", StringComparison.Ordinal));
    }

    // A right triangle 12 by 6 mm and 6 thick, whose own box's middle is (106, 3, 3): it has no symmetry to hide a drift.
    private static string Wedge()
    {
        double[][] p = [[100, 0, 0], [112, 0, 0], [100, 6, 0], [100, 0, 6], [112, 0, 6], [100, 6, 6]];
        int[][] faces = [[0, 2, 1], [3, 4, 5], [0, 1, 4], [0, 4, 3], [1, 2, 5], [1, 5, 4], [2, 0, 3], [2, 3, 5]];

        return "solid wedge\n" + string.Concat(faces.Select(f => " facet normal 0 0 0\n  outer loop\n"
            + string.Concat(f.Select(c => string.Create(CultureInfo.InvariantCulture, $"   vertex {p[c][0]:R} {p[c][1]:R} {p[c][2]:R}\n"))) + "  endloop\n endfacet\n")) + "endsolid wedge\n";
    }

    private string WithWedge()
    {
        var path = With(part: true, block => (block["file"], block["offsetX"]) = ("wedge.stl", new JsonObject { ["value"] = -54, ["unit"] = "mm" }));
        File.WriteAllText(Path.Combine(_root, "wedge.stl"), Wedge());
        return path;
    }

    private static double[] BoxOf(string path)
    {
        var box = Metal(path).Bounds;

        return [.. new[] { box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ }.Select(v => Math.Round(1e3 * v, 6))];
    }

    /// <summary>
    /// A part turned and turned back is where it was, however lopsided, and typing over its angle turns it where it stands. It was turned about the
    /// middle of the box it filled at the time, which moves in it as it turns, and by a move worked out once for one angle.
    /// </summary>
    [Fact]
    public void APartsAngleIsAboutOnePointOfIt()
    {
        var path = WithWedge();
        var before = BoxOf(path);

        Turn(path, "z", 45.0);
        var there = BoxOf(path);
        Assert.NotEqual(before, there);
        Turn(path, "z", -45.0);
        Assert.Equal(before, BoxOf(path));

        File.WriteAllText(path, OutlineCommand.WithParameter(path, "blockTurnedAboutZ", 45.0));
        Assert.Equal(there, BoxOf(path));

        // Half way round about its middle, the box is the same one.
        File.WriteAllText(path, OutlineCommand.WithParameter(path, "blockTurnedAboutZ", 180.0));
        Assert.Equal(before, BoxOf(path));
    }

    /// <summary>One written as turned about its file's origin stays where that put it, and the next turn is about its middle.</summary>
    [Fact]
    public void OneTurnedAboutItsFilesOriginStaysWhereThatPutIt()
    {
        var path = WithWedge();
        var model = JsonNode.Parse(File.ReadAllText(path))!;
        var block = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!;

        block["rotate"] = JsonNode.Parse("""[{ "about": "z", "halfTurns": { "value": 0.5, "unit": "1" } }]""");
        (block["offsetX"], block["offsetY"]) = (JsonNode.Parse("""{ "value": 55, "unit": "mm" }"""), JsonNode.Parse("""{ "value": -100, "unit": "mm" }"""));
        File.WriteAllText(path, model.ToJsonString());

        var before = BoxOf(path);
        Assert.Equal([49.0, 55.0, 0.0, 12.0], before[..4]);

        Turn(path, "x", 180.0);
        Assert.Equal(before, BoxOf(path));
        Assert.Equal("middle", (string?)JsonNode.Parse(File.ReadAllText(path))!["fields"]![0]!["solve3d"]!["electrodes"]![0]!["rotateAbout"]);
    }

    /// <summary>A part with a hole cut in it is not turned without the hole, and what it is turned about is one of two words.</summary>
    [Fact]
    public void APartWithAHoleIsNotTurned()
    {
        var path = With(part: true);
        var (text, cut) = ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3 });
        Assert.True(cut.Applied);
        File.WriteAllText(path, text);

        Assert.Contains("would not turn with it", Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(path, "block", "z", 90.0)).Error.Constraint, StringComparison.Ordinal);
        Assert.Equal(string.Empty, ElectrodeCommand.List(path).Electrodes.Single().Turns);

        foreach (var part in new[] { true, false })
        {
            path = With(part, block => block["rotateAbout"] = part ? "center" : "middle");
            Assert.Contains(
                ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root).Errors, e => e.Path.EndsWith("/rotateAbout", StringComparison.Ordinal));
        }
    }

    /// <summary>What the format cannot turn is refused with what to do about it, and so is a turn that is none.</summary>
    [Fact]
    public void WhatCannotBeTurnedSaysSo()
    {
        string Refused(Action<JsonObject>? edit, string about = "z", double degrees = 10.0) =>
            Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(With(part: false, edit), "block", about, degrees)).Error.Constraint;

        Assert.Contains("hole", Refused(block => block["subtract"] = new JsonArray(new JsonObject
        {
            ["shape"] = "sphere", ["radius"] = new JsonObject { ["value"] = 0.5, ["unit"] = "mm" },
            ["centerX"] = new JsonObject { ["value"] = 52, ["unit"] = "mm" }, ["centerY"] = new JsonObject { ["value"] = 6, ["unit"] = "mm" }, ["centerZ"] = new JsonObject { ["value"] = 0, ["unit"] = "mm" },
        })), StringComparison.Ordinal);
        Assert.Contains("x, y or z", Refused(null, about: "w"), StringComparison.Ordinal);
        Assert.Contains("other than zero", Refused(null, degrees: 0.0), StringComparison.Ordinal);
        Assert.Contains("other than zero", Refused(null, degrees: 400.0), StringComparison.Ordinal);

        var lens = Path.Combine(_root, "lens.json");
        ProjectCommands.New(lens, "template", "einzel-lens");
        Assert.Contains("cross-section", Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(lens, "center", "z", 5.0)).Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>Every electrode of every shipped device turns about the axes it is said to and is refused about the others, by name.</summary>
    /// <param name="template">The device.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void EachTurnsAboutWhatItIsSaidTo(string template)
    {
        var path = Path.Combine(_root, template + ".json");
        ProjectCommands.New(path, "template", template);

        foreach (var electrode in ElectrodeCommand.List(path).Electrodes)
        {
            foreach (var about in "xyz")
            {
                var error = Record.Exception(() => ElectrodeCommand.Turn(path, electrode.Name, about.ToString(), 0.01, electrode.Element));

                Assert.True(electrode.Turns.Contains(about) == error is null, $"{electrode.Name} about {about}: {error?.Message}");
                Assert.True(error is null or EinzelException { Error.Suggestion.Length: > 0 });
            }
        }
    }
}
