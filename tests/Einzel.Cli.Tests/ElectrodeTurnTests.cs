using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Geometry;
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

    /// <summary>A part can be turned about one axis and then another, and stays about its middle, and so can a box.</summary>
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
        Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Turns);
        Turn(path, "x", 80.0);
        Turn(path, "z", 90.0);
        box = Metal(path).Bounds;
        mm = [1e3 * box.MinX, 1e3 * box.MaxX, 1e3 * box.MinY, 1e3 * box.MaxY, 1e3 * box.MinZ, 1e3 * box.MaxZ];
        Assert.Equal([51.0, 53.0, 3.0, 9.0, -2.5, 0.5], mm.Select(v => Math.Round(v, 6)));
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

    /// <summary>The outline of one that is turned follows its sides while nothing is done to it, while it is moved and while a side is pulled: it is the box the metal then has.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheOutlineFollowsTheSidesOfOneThatIsTurned(bool part, bool mirrored)
    {
        var path = With(part);

        if (mirrored)
        {
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            model["fields"]![0]!["solve3d"]!["reflectAboutX"] = new JsonObject { ["value"] = 100, ["unit"] = "mm" };
            File.WriteAllText(path, model.ToJsonString());
        }

        Turn(path, "z", 25.0);
        var (scene, selected, declared) = Drawn(path);
        double[] matrix = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var scale = Px(matrix, 1, 0, 0).X - Px(matrix, 0, 0, 0).X;

        // The corners of the block as arithmetic has them: its own, with the high x side out by so much, turned about where it was and moved.
        void Check(ElectrodeStep? step, double wider, double[] by)
        {
            var boxes = ElectrodeDrag.Outline(scene, null, selected, declared, step, matrix, Wide, High).Where((_, i) => i % 4 == 0).ToList();
            Assert.Equal(mirrored ? 2 : 1, boxes.Count);

            for (var i = 0; i < boxes.Count; i++)
            {
                foreach (var (u, v) in new[] { (-3.0, -1.5), (3.0 + wider, -1.5), (-3.0, 1.5), (3.0 + wider, 1.5) })
                {
                    var (sin, cos) = Math.SinCos(25.0 * Math.PI / 180.0);
                    var x = 52.0 + (cos * u) - (sin * v) + by[0];
                    var at = Px(matrix, i == 0 ? x : 200.0 - x, 6.0 + (sin * u) + (cos * v) + by[1], -1.0 + by[2]);

                    // It stands off the metal by a little.
                    Assert.True(
                        Enumerable.Range(0, boxes[i].Count / 2).Min(k => Math.Sqrt(Math.Pow(boxes[i][2 * k] - at.X, 2) + Math.Pow(boxes[i][(2 * k) + 1] - at.Y, 2))) < 0.45 * scale,
                        $"box {i}, corner {u}, {v}");
                }
            }
        }

        Check(null, 0.0, [0, 0, 0]);

        // The box in the picture itself is the same one: corner by corner, the electrode's and its image's.
        var over = ElectrodeDrag.Outline(scene, null, selected, declared, null, matrix, Wide, High);
        var within = ViewportPicture.Marked(scene, null, selected);
        Assert.Equal(over.Count, within.Count);

        var apart = over.SelectMany(l => l.Chunk(2)).Select(p => within.SelectMany(l => l.PointsMm.Chunk(3)).Min(q =>
            Px(matrix, q[0], q[1], q[2]) is var (x, y) ? Math.Sqrt(((x - p[0]) * (x - p[0])) + ((y - p[1]) * (y - p[1]))) : 0.0)).Max();
        Assert.True(apart < 0.1 * scale, $"{apart / scale} mm apart");

        Check(new ElectrodeStep('x', 2.0, [2.0, 0, 0]), 0.0, [2.0, 0, 0]);
        Check(new ElectrodeStep('y', -1.5, [0, -1.5, 0]), 0.0, [0, -1.5, 0]);

        if (!part)
        {
            Check(new ElectrodeStep('x', 2.0, [0, 0, 0]) { Face = "high-x" }, 2.0, [0, 0, 0]);
        }
    }

    /// <summary>
    /// A side of a turned box goes out along the box and the others stay where they are, with the hole in it: a point is in the metal after it exactly where arithmetic
    /// on the box's own sides says. The box turns about its middle, which the side takes half way along.
    /// </summary>
    [Theory]
    [InlineData("z", 25.0, "high-x", 2.0)]
    [InlineData("z", 25.0, "low-x", 1.5)]
    [InlineData("z", -70.0, "high-y", -0.5)]
    [InlineData("y", 40.0, "low-z", 1.0)]
    [InlineData("x", 33.0, "high-z", 0.7)]
    [InlineData("x", 33.0, "high-x", 1.0)]
    public void ASideOfATurnedOneGoesByItself(string about, double degrees, string face, double grow)
    {
        foreach (var hole in new[] { false, true })
        {
            var path = With(part: false);

            if (hole)
            {
                var (cut, done) = ElectrodeCommand.Cut(path, "block", new NewHole { Through = "z", RadiusMm = 0.8, AtMm = [51.0, 6.2, -1.0] });
                Assert.True(done.Applied, string.Join("; ", done.Errors.Select(e => e.Constraint)));
                File.WriteAllText(path, cut);
            }

            Turn(path, about, degrees);
            Assert.Equal(6, ElectrodeCommand.Find(path, "block", 0)!.Faces.Count);
            var (text, outcome) = ElectrodeCommand.Resize(path, "block", face, grow);
            Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
            File.WriteAllText(path, text);

            double[] low = [-3.0, -1.5, -1.0], high = [3.0, 1.5, 1.0];
            var axis = "xyz".IndexOf(face[^1], StringComparison.Ordinal);
            (face[0] == 'h' ? high : low)[axis] += face[0] == 'h' ? grow : -grow;

            var metal = Metal(path);
            var random = new Random(7);
            var a = "xyz".IndexOf(about, StringComparison.Ordinal);
            var (b, c) = ((a + 1) % 3, (a + 2) % 3);
            var (sin, cos) = Math.SinCos(degrees * Math.PI / 180.0);
            var (inside, inHole) = (0, 0);

            for (var i = 0; i < 6000; i++)
            {
                double[] own = [-6.0 + (12.0 * random.NextDouble()), -3.0 + (6.0 * random.NextDouble()), -3.0 + (6.0 * random.NextDouble())];
                double[] at = [.. own];
                (at[b], at[c]) = ((cos * own[b]) - (sin * own[c]), (sin * own[b]) + (cos * own[c]));
                var box = Enumerable.Range(0, 3).All(k => own[k] > low[k] && own[k] < high[k]);
                var gone = hole && Math.Pow(own[0] + 1.0, 2) + Math.Pow(own[1] - 0.2, 2) < 0.64;

                Assert.Equal(box && !gone, metal.SignedDistance(1e-3 * (52.0 + at[0]), 1e-3 * (6.0 + at[1]), 1e-3 * (at[2] - 1.0)) < 0.0);
                inside += box ? 1 : 0;
                inHole += box && gone ? 1 : 0;
            }

            Assert.True(inside > 300 && (!hole || inHole > 15), $"{inside} in the box and {inHole} in its hole");
        }
    }

    /// <summary>
    /// What is said of a hole as its box is resized is of the box's own sides: a side moved past where the hole ends has nothing to do with a hole that goes another way, and
    /// one that leaves only what the hole has taken is refused.
    /// </summary>
    [Fact]
    public void TheHoleOfATurnedOneIsJudgedByItsOwnSides()
    {
        string Cut(string through, IReadOnlyList<double>? size, double degrees)
        {
            var path = With(part: false);
            File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { Through = through, RadiusMm = size is null ? 0.8 : null, SizeMm = size }).Text);
            Turn(path, "z", degrees);
            return path;
        }

        // Along its own x, and it is made higher: the box round it goes past the end of the one round the hole.
        var (_, higher) = ElectrodeCommand.Resize(Cut("x", null, 45.0), "block", "high-y", 6.0);
        Assert.True(higher.Applied);
        Assert.Contains(higher.Changed, c => c.Contains("the side across from high-y stays where it is", StringComparison.Ordinal));
        Assert.DoesNotContain(higher.Notes, n => n.Contains("no longer does", StringComparison.Ordinal));

        // A hole 5 by 4 in a plate 6 by 3 leaves a strip at each end, and then at neither.
        var strips = Cut("z", [5.0, 4.0], 25.0);
        var (text, one) = ElectrodeCommand.Resize(strips, "block", "high-x", -0.6);
        Assert.True(one.Applied, string.Join("; ", one.Errors.Select(e => e.Constraint)));
        File.WriteAllText(strips, text);
        var (_, both) = ElectrodeCommand.Resize(strips, "block", "low-x", -0.6);
        Assert.False(both.Applied);
        Assert.Contains("nothing would be left", Assert.Single(both.Errors).Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// Copies turned alike are resized together, and each is drawn where it is; turned each by its own angle no one change does it, and where the angle is not known, since the model does not
    /// validate, the command says so.
    /// </summary>
    [Fact]
    public void CopiesAreResizedOnlyWhereTheyAreTurnedAlike()
    {
        string Row(string angle) => With(part: false, block =>
        {
            block["repeat"] = JsonNode.Parse("""{ "count": { "expression": "2", "unit": "1" }, "index": "k" }""");
            block["minX"] = new JsonObject { ["expression"] = "boxLength * (0.49 + 0.15 * k)" };
            block["maxX"] = new JsonObject { ["expression"] = "boxLength * (0.55 + 0.15 * k)" };
            (block["tiltAxis"], block["tiltHalfTurns"]) = ("z", new JsonObject { ["expression"] = angle });
        });

        var alike = Row("0.1");
        var scene = ViewportCommand.Execute(alike);
        var declared = ElectrodeCommand.Find(alike, "block", 0)!;
        double[] matrix = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];

        foreach (var k in new[] { 0, 1 })
        {
            var selected = ViewportElectrodes.Of(scene).Single(e => e.Name == $"block-{k}");
            var line = ElectrodeDrag.Outline(scene, null, selected, declared, null, matrix, Wide, High)[0];
            Assert.Equal(Px(matrix, 52.0 + (15.0 * k), 0.0, 0.0).X, 0.5 * (line.Where((_, i) => i % 2 == 0).Min() + line.Where((_, i) => i % 2 == 0).Max()), 0.1);
        }

        Assert.True(ElectrodeCommand.Resize(alike, "block-1", "high-x", 1.0).Outcome.Applied);

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(Row("0.1 + 0.1 * k"), "block", "high-x", 1.0));
        Assert.Contains("each turned by a different angle", refused.Error.Constraint, StringComparison.Ordinal);

        refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(Row("0.1 + nothingOfTheName"), "block", "high-x", 1.0));
        Assert.Contains("does not validate", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>The round handle of a part that is turned stands where a box's does that is turned as far: off the corner it has now and not off the box round it.</summary>
    [Theory]
    [InlineData(25.0)]
    [InlineData(-40.0)]
    public void TheRoundHandleOfATurnedPartIsOffItsOwnCorner(double degrees)
    {
        var at = Enumerable.Range(0, 2).Select(i => i == 1).Select(part =>
        {
            var path = With(part);
            Turn(path, "z", degrees);
            var (scene, selected, declared) = Drawn(path);
            double[] matrix = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
            var middle = Px(matrix, 52.0, 6.0, -1.0);

            // With no square handle to keep clear of, as a part has none.
            var handle = ElectrodeTurn.Handle(declared, selected.Name, null, matrix, Wide, High, [])!;
            return (X: handle.XPx - middle.X, Y: handle.YPx - middle.Y);
        }).ToList();

        Assert.Equal(at[0].X, at[1].X, 1e-3);
        Assert.Equal(at[0].Y, at[1].Y, 1e-3);
    }

    /// <summary>The handle of a turned box's side is on that side, is pulled the way the side faces, and asks for what it is pulled.</summary>
    [Fact]
    public void TheSidesOfATurnedOneHaveHandles()
    {
        var path = With(part: false);
        Turn(path, "z", 25.0);
        var (scene, selected, declared) = Drawn(path);
        double[] matrix = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var handles = ElectrodeHandles.Of(scene, null, selected, declared, null, matrix, Wide, High);
        var (sin, cos) = Math.SinCos(25.0 * Math.PI / 180.0);

        foreach (var (face, x, y, out0, out1) in new[]
        {
            ("high-x", 3.0 * cos, 3.0 * sin, cos, sin), ("low-x", -3.0 * cos, -3.0 * sin, -cos, -sin),
            ("high-y", -1.5 * sin, 1.5 * cos, -sin, cos), ("low-y", 1.5 * sin, -1.5 * cos, sin, -cos),
        })
        {
            var handle = handles.Single(h => h.Face == face);
            var from = Px(matrix, 52.0 + x, 6.0 + y, -1.0);
            var to = Px(matrix, 52.0 + x + out0, 6.0 + y + out1, -1.0);
            var (dx, dy) = (to.X - from.X, to.Y - from.Y);

            // Off the middle of that side, straight out from it.
            Assert.Equal(0.0, ((handle.XPx - from.X) * dy) - ((handle.YPx - from.Y) * dx), 1e-6);
            Assert.True(((handle.XPx - from.X) * dx) + ((handle.YPx - from.Y) * dy) > 0.0, face);
            Assert.Equal(dx, handle.AcrossPx, 1e-6);
            Assert.Equal(dy, handle.DownPx, 1e-6);
            Assert.Equal((face, 2.0), ElectrodeHandles.Drag(handle, 2.0 * dx, 2.0 * dy) is var step ? (step.Face, step.Mm) : default);
        }

        // Moved, they go along with it.
        var moved = ElectrodeHandles.Of(scene, null, selected, declared, new ElectrodeStep('x', 2.0, [2.0, 0.0, 0.0]), matrix, Wide, High);
        var across = Px(matrix, 2.0, 0.0, 0.0).X - Px(matrix, 0.0, 0.0, 0.0).X;
        Assert.Equal(handles.Single(h => h.Face == "high-x").XPx + across, moved.Single(h => h.Face == "high-x").XPx, 1e-6);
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

        // Half way round it is the box it was; with a hole in it, it is not.
        var (ax, ay) = (o.X - handle.XPx, o.Y - handle.YPx);
        Assert.Equal(0.0, ElectrodeHandles.Drag(handle with { Turning = handle.Turning with { FromDegrees = 0.0 } }, 2.0 * ax, 2.0 * ay)!.Mm, 1e-9);

        var holed = WithHoles(part: false);
        var (other, chosen, itself) = Drawn(holed);
        double[] same = [.. new ViewportCamera(other, (0.0, 0.0)).Matrix(Wide / High)];
        var round = Round(ElectrodeHandles.Of(other, null, chosen, itself, null, same, Wide, High))!;
        var m = Px(same, 52, 6, -1);
        Assert.Equal(180.0, Math.Abs(ElectrodeHandles.Drag(round, 2.0 * (m.X - round.XPx), 2.0 * (m.Y - round.YPx))!.Mm), 1e-9);

        // Turned about z it can be turned about another axis as well, which starts from nothing.
        double[] end = [.. new ViewportCamera(scene, (90.0, 0.0)).Matrix(Wide / High)];
        var next = Round(ElectrodeHandles.Of(scene, null, selected, declared, null, end, Wide, High))!.Turning!;
        Assert.Equal(new ElectrodeTurning('x', 0.0, 360.0), next);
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

    // The block with a hole of each kind in it, none in the middle and one of them a box at an angle of its own.
    private string WithHoles(bool part, Action<JsonObject>? edit = null) => With(part, block =>
    {
        block["subtract"] = JsonNode.Parse("""
            [ { "shape": "cylinder", "axis": "z", "centerX": { "value": 50.5, "unit": "mm" }, "centerY": { "value": 6.6, "unit": "mm" }, "radius": { "value": 0.5, "unit": "mm" },
                "lower": { "value": -3, "unit": "mm" }, "upper": { "value": 1, "unit": "mm" } },
              { "shape": "sphere", "centerX": { "value": 52, "unit": "mm" }, "centerY": { "value": 4.8, "unit": "mm" }, "centerZ": { "value": -0.2, "unit": "mm" }, "radius": { "value": 0.8, "unit": "mm" } },
              { "shape": "box", "minX": { "value": 53, "unit": "mm" }, "maxX": { "value": 54.5, "unit": "mm" }, "minY": { "value": 5.5, "unit": "mm" }, "maxY": { "value": 6, "unit": "mm" },
                "minZ": { "value": -4, "unit": "mm" }, "maxZ": { "value": 2, "unit": "mm" }, "tiltAxis": "y", "tiltHalfTurns": { "value": 0.1, "unit": "1" } } ]
            """);
        edit?.Invoke(block);
    });

    private static JsonObject BlockIn(string path) => JsonNode.Parse(File.ReadAllText(path))!["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject();

    // That one electrode is another turned as a whole about (52, 6, -1) mm: at every place and along every line it is asked what the other says of it turned back.
    private static void IsTurned(CompiledElectrode3D turned, CompiledElectrode3D square, string about, double degrees)
    {
        var turn = new TurnAbout(Rotation3.About("xyz".IndexOf(about, StringComparison.Ordinal), degrees / 180.0), 0.052, 0.006, -0.001);
        var random = new Random(11);
        var (inside, open, met) = (0, 0, 0);
        var box = turned.Bounds;

        double[] Any() => [0.047 + (0.010 * random.NextDouble()), 0.001 + (0.010 * random.NextDouble()), -0.006 + (0.010 * random.NextDouble())];

        for (var i = 0; i < 6000; i++)
        {
            var (from, to) = (Any(), Any());
            var (a, b) = (turn.Undo(from[0], from[1], from[2]), turn.Undo(to[0], to[1], to[2]));
            var (is3, was) = (turned.SignedDistance(from[0], from[1], from[2]), square.SignedDistance(a.X, a.Y, a.Z));

            Assert.Equal(was, is3, 1e-12);
            Assert.Equal(square.Contains(a.X, a.Y, a.Z), turned.Contains(from[0], from[1], from[2]));
            Assert.True(is3 > 0.0 || (from[0] >= box.MinX && from[0] <= box.MaxX && from[1] >= box.MinY && from[1] <= box.MaxY && from[2] >= box.MinZ && from[2] <= box.MaxZ));
            inside += is3 < 0.0 ? 1 : 0;

            // In a hole, and in the electrode but for that; and the hole says so too, of where it is now.
            var holed = square.Holes.Select(h => h.SignedDistance(a.X, a.Y, a.Z)).ToList();
            Assert.Equal(holed.Count, turned.Holes.Count);
            Assert.All(turned.Holes.Zip(holed), h => Assert.Equal(h.Second, h.First.SignedDistance(from[0], from[1], from[2]), 1e-12));
            Assert.All(turned.Holes.Zip(holed), h => Assert.True(h.Second > 0.0 || Within(h.First.Bounds, from)));
            open += holed.Any(d => d < 0.0) && (square with { Holes = [] }).Contains(a.X, a.Y, a.Z) ? 1 : 0;

            var (entry, before) = (turned.FirstEntry(from[0], from[1], from[2], to[0], to[1], to[2]), square.FirstEntry(a.X, a.Y, a.Z, b.X, b.Y, b.Z));
            Assert.Equal(before is null, entry is null);
            Assert.Equal(before ?? 0.0, entry ?? 0.0, 1e-9);
            met += entry > 0.0 ? 1 : 0;
        }

        Assert.True(inside > 100 && open > 10 && met > 300, $"{inside} in the metal, {open} in a hole, {met} lines met it");

        static bool Within((double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) b, double[] at) =>
            at[0] >= b.MinX && at[0] <= b.MaxX && at[1] >= b.MinY && at[1] <= b.MaxY && at[2] >= b.MinZ && at[2] <= b.MaxZ;
    }

    /// <summary>
    /// An electrode with holes is turned with its holes, all of a piece: past half way to upside down, where a box alone would be the box it was, and typed or
    /// read from a file.
    /// </summary>
    [Theory]
    [InlineData("x", 90.0)]
    [InlineData("y", 37.0)]
    [InlineData("z", -20.0)]
    [InlineData("z", 160.0)]
    [InlineData("y", 180.0)]
    public void ItsHolesTurnWithIt(string about, double degrees)
    {
        foreach (var part in new[] { false, true })
        {
            var path = WithHoles(part);
            var square = Metal(path);
            Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Turns);

            Turn(path, about, 0.5 * degrees);
            Turn(path, about, 0.5 * degrees);
            IsTurned(Metal(path), square, about, degrees);
            Assert.True((bool)BlockIn(path)["holesTurn"]!);
        }

        // And turned back it is the one that was never turned, to the letter.
        var there = WithHoles(part: false);
        var before = ModelJson.Write(ModelJson.Parse(File.ReadAllText(there)));
        Turn(there, about, degrees);
        Turn(there, about, -degrees);
        Assert.Equal(before, ModelJson.Write(ModelJson.Parse(File.ReadAllText(there))));
    }

    /// <summary>
    /// A part already turned about its file's origin, its holes with it, goes on about its middle from where it stands; and one turned about two axes is turned as a whole.
    /// </summary>
    [Fact]
    public void ItsHolesGoOnWithAPartTurnedAboutItsFilesOrigin()
    {
        var path = WithHoles(part: true, block =>
        {
            block["rotate"] = JsonNode.Parse("""[{ "about": "z", "halfTurns": { "value": 0.25, "unit": "1" } }]""");
            block["holesTurn"] = true;
        });
        var square = Metal(WithHoles(part: true));
        var stood = Metal(path);
        var origin = new TurnAbout(Rotation3.About(2, 0.25), 0.041, 0.006, 0.0);
        var on = origin.Apply(0.0505, 0.0066, -0.001);

        // The bore goes round the file's origin with the metal.
        Assert.Equal(square.SignedDistance(0.0505, 0.0066, -0.001), stood.SignedDistance(on.X, on.Y, on.Z), 1e-12);
        Assert.True(stood.SignedDistance(on.X, on.Y, on.Z) > 0.0004);

        Turn(path, "z", 360.0 - 45.0);
        Turn(path, "x", 30.0);
        var now = Metal(path);
        var middle = stood.Middle;
        var tipped = new TurnAbout(Rotation3.About(0, 30.0 / 180.0), middle.X, middle.Y, middle.Z);
        var random = new Random(5);

        for (var i = 0; i < 3000; i++)
        {
            double[] at = [middle.X + (0.008 * (random.NextDouble() - 0.5)), middle.Y + (0.008 * (random.NextDouble() - 0.5)), middle.Z + (0.006 * (random.NextDouble() - 0.5))];
            var q = tipped.Undo(at[0], at[1], at[2]);

            // Square to the axes again but for the tip, about where its middle was.
            Assert.Equal(square.SignedDistance(q.X - middle.X + 0.052, q.Y - middle.Y + 0.006, q.Z), now.SignedDistance(at[0], at[1], at[2]), 1e-12);
        }
    }

    /// <summary>
    /// Holes a document says nothing of stay where they are written when the electrode is turned in the document, as they did, and the command will not take them for
    /// ones that turn: it says to cut the hole square.
    /// </summary>
    [Fact]
    public void HolesThatAreNotSaidToTurnStayWhereTheyAre()
    {
        foreach (var part in new[] { false, true })
        {
            var path = WithHoles(part, block =>
            {
                if (part)
                {
                    block["rotateAbout"] = "middle";
                    block["rotate"] = JsonNode.Parse("""[{ "about": "z", "halfTurns": { "value": 0.1, "unit": "1" } }]""");
                }
                else
                {
                    block["tiltHalfTurns"] = JsonNode.Parse("""{ "value": 0.1, "unit": "1" }""");
                }
            });
            var metal = Metal(path);

            Assert.All(metal.Holes, h => Assert.Null(h.TurnedWith));
            Assert.Equal(-0.0005, metal.Holes[0].SignedDistance(0.0505, 0.0066, -0.001), 1e-12);
            Assert.Equal(string.Empty, ElectrodeCommand.List(path).Electrodes.Single().Turns);

            var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(path, "block", "z", 90.0)).Error;
            Assert.Contains("would not turn with it", refused.Constraint, StringComparison.Ordinal);
            Assert.Contains("cut it again", refused.Suggestion, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A hole cut in an electrode that is turned is the one cut before the turn, at the same place and turned with it: in a box, in a part turned about its middle, its
    /// file's origin or two axes, round or not, whichever way it goes. The next hole and the next turn go on from there.
    /// </summary>
    [Theory]
    [InlineData("box")]
    [InlineData("middle")]
    [InlineData("origin")]
    [InlineData("two axes")]
    public void AHoleCutInATurnedOneTurnsWithIt(string how)
    {
        static void Tip(JsonObject block, string how)
        {
            static JsonNode By(double halfTurns) => new JsonObject { ["value"] = halfTurns, ["unit"] = "1" };

            if (how == "box")
            {
                (block["tiltAxis"], block["tiltHalfTurns"]) = ("y", By(0.17));
                return;
            }

            block["rotate"] = new JsonArray(new JsonObject { ["about"] = "z", ["halfTurns"] = By(0.17) });

            if (how == "two axes")
            {
                block["rotate"]!.AsArray().Add(new JsonObject { ["about"] = "x", ["halfTurns"] = By(-0.4) });
            }

            if (how != "origin")
            {
                block["rotateAbout"] = "middle";
            }
        }

        static void Same(CompiledElectrode3D one, CompiledElectrode3D other)
        {
            var random = new Random(3);
            var b = one.Bounds;
            Assert.Equal(b.MinY, other.Bounds.MinY, 1e-12);

            for (var i = 0; i < 1500; i++)
            {
                double[] at = [b.MinX + ((b.MaxX - b.MinX) * random.NextDouble()), b.MinY + ((b.MaxY - b.MinY) * random.NextDouble()), b.MinZ + ((b.MaxZ - b.MinZ) * random.NextDouble())];
                Assert.Equal(one.SignedDistance(at[0], at[1], at[2]), other.SignedDistance(at[0], at[1], at[2]), 1e-12);
            }
        }

        var part = how != "box";

        foreach (var hole in new[]
        {
            new NewHole { RadiusMm = 0.6, Through = "x", AtMm = [51, 5.4, -0.8] },
            new NewHole { RadiusMm = 0.6, Through = "y", AtMm = [51, 5.4, -0.8] },
            new NewHole { SizeMm = [2.0, 0.7], Through = "z", AtMm = [51, 5.4, -0.8] },
        })
        {
            var turned = With(part, b => Tip(b, how));
            var solid = Metal(turned);
            var (text, cut) = ElectrodeCommand.Cut(turned, "block", hole);
            Assert.True(cut.Applied);
            Assert.Contains(cut.Changed, c => c.Contains($"along its own {hole.Through}", StringComparison.Ordinal) && c.Contains("before it is turned", StringComparison.Ordinal));
            File.WriteAllText(turned, text);

            var first = With(part);
            File.WriteAllText(first, ElectrodeCommand.Cut(first, "block", hole).Text);
            var model = JsonNode.Parse(File.ReadAllText(first))!;
            var block = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject();
            Tip(block, how);
            block["holesTurn"] = true;
            File.WriteAllText(first, model.ToJsonString());

            Same(Metal(first), Metal(turned));
            Assert.Equal(solid.Bounds, Metal(turned).Bounds);

            // Another, and round again.
            var next = new NewHole { RadiusMm = 0.4, Through = "z", AtMm = [53.6, 6.6, -1] };

            foreach (var path in new[] { first, turned })
            {
                Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Cuts);
                File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", next).Text);
                Turn(path, part ? "x" : "y", 20.0);
                Assert.Equal(2, Metal(path).Holes.Count);
            }

            Same(Metal(first), Metal(turned));
        }
    }

    /// <summary>
    /// Left to itself, a hole in a tilted plate goes through it the thin way where the ions meet it, wherever along the plate that is, and they fly through.
    /// </summary>
    [Theory]
    [InlineData(20.0)]
    [InlineData(-35.0)]
    public void TheIonsGoThroughAHoleCutInATiltedPlate(double degrees)
    {
        static JsonObject Mm(double v) => new() { ["value"] = v, ["unit"] = "mm" };

        var path = With(part: false);
        var model = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root).Model!;
        var (from, way) = (model.SourcePosition, model.SourceDirection);
        Assert.Equal(1.0, way.X, 1e-12);

        // 2 mm thick, its middle 3 mm to one side of the ions' line and 2 to the other.
        double[] middle = [(1e3 * from.X) + 30.0, (1e3 * from.Y) + 3.0, (1e3 * from.Z) - 2.0], half = [1.0, 7.0, 6.0];
        path = With(part: false, block =>
        {
            for (var a = 0; a < 3; a++)
            {
                (block["min" + "XYZ"[a]], block["max" + "XYZ"[a]]) = (Mm(middle[a] - half[a]), Mm(middle[a] + half[a]));
            }
        });
        Turn(path, "z", degrees);

        bool Stopped() => Metal(path).FirstEntry(from.X, from.Y, from.Z, from.X + 0.06, from.Y, from.Z) is not null;
        Assert.True(Stopped());

        var place = ElectrodeCommand.SuggestHole(path, "block", 0)!;
        Assert.Equal(("x", true), (place.Through, place.Turned));

        // The line meets the plate's middle plane 3 mm below its middle, which is 3 over the cosine along the plate.
        Assert.Equal(middle[1] - (3.0 / Math.Cos(degrees * Math.PI / 180.0)), place.AtMm[1], 5.001e-4);
        Assert.Equal(Math.Round(place.AtMm[1], 3), place.AtMm[1]);
        Assert.Equal(1e3 * from.Z, place.AtMm[2], 1e-6);

        File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 1.5 }).Text);
        Assert.False(Stopped());
    }

    /// <summary>
    /// Turned after it is cut an electrode goes about its own middle, which may be in the hole. A part with a hole that was written not to turn takes others that do not, and
    /// a box, whose formulas say nothing of where its faces then are, takes none; filled, both are cut where they stand.
    /// </summary>
    [Fact]
    public void AHoleIsCutSquareAndThenTurned()
    {
        foreach (var part in new[] { false, true })
        {
            var path = With(part);
            File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3 }).Text);
            Assert.Null(BlockIn(path)["holesTurn"]);
            var square = Metal(path);
            Turn(path, "y", 25.0);

            var stands = ElectrodeCommand.List(path).Electrodes.Single();
            Assert.Equal([52.0, 6.0, -1.0], stands.Blocks.Single().About.Select(v => Math.Round(v, 9)));
            Assert.True(Metal(path).SignedDistance(0.052, 0.006, -0.001) > 0.0);
            Assert.Equal(square.SignedDistance(0.052, 0.006, -0.001), Metal(path).SignedDistance(0.052, 0.006, -0.001), 1e-12);

            // Filled, a part is as one that never had one, and either can be cut where it stands.
            File.WriteAllText(path, ElectrodeCommand.Fill(path, "block").Text);
            Assert.Equal(part, BlockIn(path)["holesTurn"] is null);
            Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Cuts);
            File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3 }).Text);
            Assert.True((bool)BlockIn(path)["holesTurn"]!);

            // Said by hand not to turn.
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            model["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject().Remove("holesTurn");
            File.WriteAllText(path, model.ToJsonString());

            if (part)
            {
                var (text, cut) = ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3, Through = "z", AtMm = [50.5, 6.5, -1] });
                Assert.Contains(cut.Notes, n => n.Contains("this one does not either", StringComparison.Ordinal));
                Assert.DoesNotContain("holesTurn", text, StringComparison.Ordinal);
                File.WriteAllText(path, text);
                Assert.True(Metal(path).SignedDistance(0.0505, 0.0065, -0.001) > 0.0);
                File.WriteAllText(path, ElectrodeCommand.Fill(path, "block", 2).Text);
            }
            else
            {
                Assert.Equal(string.Empty, ElectrodeCommand.List(path).Electrodes.Single().Cuts);
                Assert.Null(ElectrodeCommand.SuggestHole(path, "block", 0));
                Assert.Contains("fill that one first", Assert.Throws<EinzelException>(() => ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3 })).Error.Suggestion, StringComparison.Ordinal);
            }

            Assert.Equal(string.Empty, ElectrodeCommand.List(path).Electrodes.Single().Turns);
            File.WriteAllText(path, ElectrodeCommand.Fill(path, "block").Text);
            File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.3 }).Text);
            Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Turns);
        }
    }

    /// <summary>
    /// A part turned and turned back keeps the setting it was turned by. A hole cut in it then goes round with it when that setting is typed over, which a scan does too, and
    /// so does one cut after the only one there was has been filled.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHoleCutInAPartTurnedBackFollowsItsSetting(bool again)
    {
        var path = With(part: true);
        Turn(path, "y", 25.0);
        Turn(path, "y", -25.0);
        File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.8 }).Text);

        if (again)
        {
            File.WriteAllText(path, ElectrodeCommand.Fill(path, "block").Text);
            Assert.Null(BlockIn(path)["holesTurn"]);
            File.WriteAllText(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.8 }).Text);
        }

        var square = Metal(path);
        Put(path, "blockTurnedAboutY", 25.0);
        IsTurned(Metal(path), square, "y", 25.0);
    }

    /// <summary>
    /// Turned about two axes and back about both, a part stands as it did, though the turns multiply to one only to rounding: it can be cut, and turned with its hole.
    /// </summary>
    [Fact]
    public void TurnedBackAboutTwoAxesItIsSquareAgain()
    {
        foreach (var degrees in new[] { 3.0, 7.0, 10.0, 12.0 })
        {
            var path = With(part: true);
            Turn(path, "x", degrees);
            Turn(path, "y", 20.0);
            Turn(path, "y", -20.0);
            Turn(path, "x", -degrees);

            var (text, cut) = ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.8 });
            Assert.DoesNotContain(cut.Changed, c => c.Contains("before it is turned", StringComparison.Ordinal));
            File.WriteAllText(path, text);

            var square = Metal(path);
            Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Turns);
            Turn(path, "z", 30.0);
            IsTurned(Metal(path), square, "z", 30.0);
        }

        // A turn too small to see is still one.
        Assert.False(Rotation3.About(1, 1e-9).IsNone);
        Assert.True(Rotation3.Identity.IsNone);
    }

    /// <summary>
    /// Holes a document turns by formulas of the setting that turns their electrode are not turned a second time: the command names that setting. Holes that do not follow it
    /// turn from then on, and that is said.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void HolesThatFollowByFormulasAreNotTurnedTwice(bool part, bool through)
    {
        string Written(bool follow)
        {
            var path = WithHoles(part, block =>
            {
                static JsonNode Tilt() => JsonNode.Parse("""{ "expression": "blockTilt / 3.141592653589793" }""")!;

                if (part)
                {
                    block["rotateAbout"] = "middle";
                    block["rotate"] = new JsonArray(new JsonObject { ["about"] = "y", ["halfTurns"] = Tilt() });
                }
                else
                {
                    (block["tiltAxis"], block["tiltHalfTurns"]) = ("y", Tilt());
                }

                if (follow)
                {
                    block["subtract"]![2]!["tiltHalfTurns"] = through ? JsonNode.Parse("""{ "expression": "slotTilt / 3.141592653589793" }""") : Tilt();
                }
            });
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            model["parameters"]!["blockTilt"] = JsonNode.Parse("""{ "value": 0, "unit": "deg" }""");
            model["parameters"]!["slotTilt"] = JsonNode.Parse("""{ "expression": "blockTilt", "unit": "deg" }""");
            File.WriteAllText(path, model.ToJsonString());
            return path;
        }

        var followed = Written(follow: true);
        Assert.Equal(string.Empty, ElectrodeCommand.List(followed).Electrodes.Single().Turns);
        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(followed, "block", "y", 10.0)).Error;
        Assert.Contains("turned twice", refused.Constraint, StringComparison.Ordinal);
        Assert.Contains("'blockTilt'", refused.Suggestion, StringComparison.Ordinal);

        // Standing at an angle too, where what else is wrong is not what helps.
        var tilted = Written(follow: true);
        Put(tilted, "blockTilt", 5.0);
        Assert.Contains("'blockTilt'", Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(tilted, "block", "y", 10.0)).Error.Suggestion, StringComparison.Ordinal);

        if (part)
        {
            var (text, cut) = ElectrodeCommand.Cut(followed, "block", new NewHole { RadiusMm = 0.3 });
            Assert.Contains(cut.Notes, n => n.Contains("this one is not", StringComparison.Ordinal));
            File.WriteAllText(followed, text);
            Assert.Null(BlockIn(followed)["holesTurn"]);
        }

        var path = Written(follow: false);
        var square = Metal(path);
        var outcome = ElectrodeCommand.Turn(path, "block", "y", 10.0).Outcome;
        Assert.Contains(outcome.Notes, n => n.Contains("from now on", StringComparison.Ordinal));
        Turn(path, "y", 10.0);
        Assert.DoesNotContain(ElectrodeCommand.Turn(path, "block", "y", 10.0).Outcome.Notes, n => n.Contains("from now on", StringComparison.Ordinal));
        Put(path, "blockTilt", 5.0);
        IsTurned(Metal(path), square, "y", 15.0);
    }

    /// <summary>A box that says its holes turn, and stands square, is still shaped by its corners; it is then no box, and says nothing of turning.</summary>
    [Fact]
    public void OneThatSaysItsHolesTurnCanBeShaped()
    {
        var path = WithHoles(part: false, block => block["holesTurn"] = true);
        var (text, outcome) = ElectrodeCommand.Corner(path, "block", new CornerChange(1, [-1, 0]) { Along = "z" });

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, text);
        Assert.Equal("prism", (string?)BlockIn(path)["shape"]);
        Assert.Null(BlockIn(path)["holesTurn"]);
    }

    private static void Put(string path, string setting, double degrees)
    {
        var model = JsonNode.Parse(File.ReadAllText(path))!;
        var value = model["parameters"]![setting]!;
        Assert.Equal("deg", (string?)value["unit"]);
        value["value"] = degrees;
        File.WriteAllText(path, model.ToJsonString());
    }

    /// <summary>
    /// The field of a plate with a hole turned by a right angle is the field of the same plate written the other way round, hole and all: the solver has the hole where the
    /// geometry has. It is not the field of the plate with the hole left behind.
    /// </summary>
    [Fact]
    public void TheFieldIsThatOfTheHoleWhereItIsTurnedTo()
    {
        static JsonObject Mm(double v) => new() { ["value"] = v, ["unit"] = "mm" };

        string Plate(double[] low, double[] high, double[] hole) => With(part: false, block =>
        {
            block["potential"] = new JsonObject { ["value"] = 100, ["unit"] = "V" };
            block["subtract"] = new JsonArray(new JsonObject { ["shape"] = "box" });

            for (var a = 0; a < 3; a++)
            {
                (block["min" + "XYZ"[a]], block["max" + "XYZ"[a]]) = (Mm(low[a]), Mm(high[a]));
                (block["subtract"]![0]!["min" + "XYZ"[a]], block["subtract"]![0]!["max" + "XYZ"[a]]) = (Mm(hole[a] - (a == 2 ? 6.0 : 2.0)), Mm(hole[a] + (a == 2 ? 6.0 : 2.0)));
            }
        });

        // 12 by 6 about (50, 0), its hole 3 mm along it; a quarter turn takes along x to along y.
        var turned = Plate([44, -3, -2], [56, 3, 2], [53, 0, 0]);
        var behind = Plate([47, -6, -2], [53, 6, 2], [53, 0, 0]);
        var written = Plate([47, -6, -2], [53, 6, 2], [50, 3, 0]);
        Turn(turned, "z", 90.0);

        var (is1, should, not) = (FieldProbe.Open(turned), FieldProbe.Open(written), FieldProbe.Open(behind));
        var (off, apart) = (0.0, 0.0);

        foreach (var x in new[] { 45.0, 48.0, 50.0, 52.0, 55.0 })
        {
            foreach (var y in new[] { -8.0, -3.0, 1.5, 3.0, 4.5, 8.0 })
            {
                foreach (var z in new[] { 0.0, 3.0 })
                {
                    var at = new Vec3(x, y, z);
                    var v = should.At(0, at, 0.0).PotentialV!.Value;
                    off = Math.Max(off, Math.Abs(is1.At(0, at, 0.0).PotentialV!.Value - v));
                    apart = Math.Max(apart, Math.Abs(not.At(0, at, 0.0).PotentialV!.Value - v));
                }
            }
        }

        Assert.True(off < 1e-6, $"{off} V");
        Assert.True(apart > 1.0, $"{apart} V");
    }

    /// <summary>One with holes that is moved after it is turned goes as a whole.</summary>
    [Fact]
    public void AMoveTakesTheHolesOfATurnedOneAlong()
    {
        foreach (var part in new[] { false, true })
        {
            var path = WithHoles(part);
            Turn(path, "z", 33.0);
            var before = Metal(path);
            var (text, moved) = ElectrodeCommand.Move(path, "block", [-3.0, 1.0, 2.0]);
            Assert.True(moved.Applied);
            File.WriteAllText(path, text);
            var after = Metal(path);
            var random = new Random(6);

            for (var i = 0; i < 2000; i++)
            {
                double[] at = [0.048 + (0.008 * random.NextDouble()), 0.002 + (0.008 * random.NextDouble()), -0.005 + (0.008 * random.NextDouble())];
                Assert.Equal(before.SignedDistance(at[0], at[1], at[2]), after.SignedDistance(at[0] - 0.003, at[1] + 0.001, at[2] + 0.002), 1e-12);
            }
        }
    }

    /// <summary>
    /// A document may say its holes turn only where there is an angle for them to turn by. Whether a hole reaches its electrode is asked of the two before the turn, so no angle
    /// makes a good model a bad one; and an electrode is one another is only where its holes are turned alike.
    /// </summary>
    [Fact]
    public void WhatADocumentMaySayOfHolesThatTurn()
    {
        IReadOnlyList<EinzelError> Errors(string path) => ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root).Errors;

        var ball = With(part: false, block =>
        {
            block["shape"] = "sphere";
            (block["centerX"], block["centerY"], block["centerZ"], block["radius"]) = (block["minX"]!.DeepClone(), block["minY"]!.DeepClone(), block["minZ"]!.DeepClone(), block["maxY"]!.DeepClone());
            "minX maxX minY maxY minZ maxZ".Split(' ').ToList().ForEach(k => block.Remove(k));
            block["holesTurn"] = true;
        });
        Assert.Contains(Errors(ball), e => e.Path.EndsWith("/holesTurn", StringComparison.Ordinal) && e.Constraint.Contains("sphere", StringComparison.Ordinal));

        // A hole just past the end of the block, which the box round the turned block would have reached.
        foreach (var part in new[] { false, true })
        {
            foreach (var turns in new[] { 0.0, 0.25 })
            {
                var past = WithHoles(part, block =>
                {
                    block["holesTurn"] = true;
                    block["subtract"]!.AsArray().RemoveAt(2);
                    block["subtract"]!.AsArray().RemoveAt(1);
                    block["subtract"]![0]!["centerY"] = new JsonObject { ["value"] = 8.1, ["unit"] = "mm" };
                    var angle = new JsonObject { ["value"] = turns, ["unit"] = "1" };

                    if (part)
                    {
                        block["rotateAbout"] = "middle";
                        block["rotate"] = new JsonArray(new JsonObject { ["about"] = "z", ["halfTurns"] = angle });
                    }
                    else
                    {
                        block["tiltHalfTurns"] = angle;
                    }
                });
                Assert.Contains(Errors(past), e => e.Constraint.Contains("does not reach it", StringComparison.Ordinal));
            }
        }

        // The format's own limits: a box with no hole that turns has no need of more than a quarter turn.
        string At(double turns, bool holes) => WithHoles(part: false, block =>
        {
            block["tiltHalfTurns"] = new JsonObject { ["value"] = turns, ["unit"] = "1" };
            block["holesTurn"] = holes;
        });
        Assert.Contains(Errors(At(0.8, holes: false)), e => e.Path.EndsWith("/tiltHalfTurns", StringComparison.Ordinal));
        Assert.Empty(Errors(At(0.8, holes: true)));
        Assert.Contains(Errors(At(1.1, holes: true)), e => e.Path.EndsWith("/tiltHalfTurns", StringComparison.Ordinal));

        Assert.False(ElectrodePlacement.Same(Metal(At(0.2, holes: true)), Metal(At(0.2, holes: false))));
        Assert.True(ElectrodePlacement.Same(Metal(At(0.2, holes: true)), Metal(At(0.2, holes: true))));
        Assert.True(ElectrodePlacement.Same(Metal(At(0.0, holes: true)), Metal(At(0.0, holes: false))));
    }

    /// <summary>What a part is turned about is one of two words, and only a part is turned about either.</summary>
    [Fact]
    public void WhatAPartIsTurnedAboutIsOneOfTwoWords()
    {
        string path;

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
