using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>A cylinder, a prism, a revolved outline and a box, turned about one axis after another by <c>rotate</c>.</summary>
public sealed class ShapeTurnTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-shapes").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Each with its middle, in millimeters: that of the box it is in, and so of a ring its center.
    private static readonly Dictionary<string, (string Json, double[] Middle)> Shapes = new()
    {
        ["box"] = ("""
            { "shape": "box", "minX": { "value": 49, "unit": "mm" }, "maxX": { "value": 55, "unit": "mm" }, "minY": { "value": 4.5, "unit": "mm" },
              "maxY": { "value": 7.5, "unit": "mm" }, "minZ": { "value": -2, "unit": "mm" }, "maxZ": { "value": 0, "unit": "mm" } }
            """, [52, 6, -1]),
        ["cylinder"] = ("""
            { "shape": "cylinder", "axis": "y", "centerX": { "value": 52, "unit": "mm" }, "centerY": { "value": 6, "unit": "mm" }, "centerZ": { "value": -1, "unit": "mm" },
              "radius": { "value": 1.5, "unit": "mm" }, "lower": { "value": 3, "unit": "mm" }, "upper": { "value": 9, "unit": "mm" } }
            """, [52, 6, -1]),
        ["prism"] = ("""
            { "shape": "prism", "axis": "z", "lower": { "value": -3, "unit": "mm" }, "upper": { "value": 1, "unit": "mm" }, "vertices": [
              { "x": { "value": 49, "unit": "mm" }, "y": { "value": 4, "unit": "mm" } }, { "x": { "value": 55, "unit": "mm" }, "y": { "value": 4, "unit": "mm" } },
              { "x": { "value": 50, "unit": "mm" }, "y": { "value": 8, "unit": "mm" } } ] }
            """, [52, 6, -1]),
        ["ring"] = ("""
            { "shape": "revolve", "axis": "x", "vertices": [
              { "x": { "value": 4, "unit": "mm" }, "y": { "value": 50, "unit": "mm" } }, { "x": { "value": 7, "unit": "mm" }, "y": { "value": 51, "unit": "mm" } },
              { "x": { "value": 4, "unit": "mm" }, "y": { "value": 54, "unit": "mm" } } ] }
            """, [52, 0, 0]),
        ["quarter"] = ("""
            { "shape": "revolve", "axis": "x", "fromHalfTurns": { "value": 0, "unit": "1" }, "toHalfTurns": { "value": 0.5, "unit": "1" }, "vertices": [
              { "x": { "value": 4, "unit": "mm" }, "y": { "value": 50, "unit": "mm" } }, { "x": { "value": 7, "unit": "mm" }, "y": { "value": 51, "unit": "mm" } },
              { "x": { "value": 4, "unit": "mm" }, "y": { "value": 54, "unit": "mm" } } ] }
            """, [52, 3.5, 3.5]),
    };

    /// <summary>The box the picture draws round a turned electrode is turned with it: all the metal is in it, and it is no larger than the shape is before the turn.</summary>
    /// <param name="kind">Which shape.</param>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void ThePicturesBoxIsTurnedWithIt(string kind)
    {
        // The full ring is as wide as the box it is solved in lets it be.
        var path = With(kind);
        double[][] Corners(ViewportOutcome scene) =>
            [.. ViewportPicture.Marked(scene, null, scene.Conductors[0].Holding).SelectMany(l => l.PointsMm.Chunk(3)).DistinctBy(p => string.Join(' ', p.Select(v => Math.Round(v, 6))))];

        var square = Corners(ViewportCommand.Execute(path));

        Turn(path, "z", 35);
        Turn(path, "y", 20);

        var scene = ViewportCommand.Execute(path);
        var corners = Corners(scene);

        Assert.Equal(8, square.Length);
        Assert.Equal(8, corners.Length);

        double Apart(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (p, q) => (p - q) * (p - q)).Sum());

        // A box however it is turned: from any corner the nearest three are its sides.
        double[] Sides(double[][] of) => [.. of.Skip(1).Select(c => Apart(of[0], c)).Order()];

        // The square one goes round the drawing, which falls short of a sharp edge by up to a third of a millimeter.
        foreach (var (was, now) in Sides(square).Zip(Sides(corners)))
        {
            Assert.InRange(now, was - 1e-6, was + 0.6);
        }

        // Inside the box is between each pair of its faces, which the sides from one corner are square to.
        var from = corners[0];
        var sides = corners.Skip(1).Where(c => corners.Skip(1).Count(d => d != c && Math.Abs(from.Zip(c, d).Sum(t => (t.Second - t.First) * (t.Third - t.First))) < 1e-6) >= 2)
            .OrderBy(c => Apart(from, c)).Take(3).ToList();

        foreach (var p in scene.Conductors[0].VerticesMm.Chunk(3))
        {
            foreach (var side in sides)
            {
                var along = from.Zip(side, p).Sum(t => (t.Second - t.First) * (t.Third - t.First)) / Math.Pow(Apart(from, side), 2.0);

                Assert.InRange(along, 0.0, 1.0);
            }
        }
    }

    /// <summary>The names of the shapes.</summary>
    public static TheoryData<string> Kinds() => [.. Shapes.Keys];

    private string With(string kind, Action<JsonObject>? edit = null)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        ProjectCommands.New(path, "template", "empty-3d-box");

        var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        var shape = JsonNode.Parse(Shapes[kind].Json)!.AsObject();
        (shape["name"], shape["potential"]) = ("block", new JsonObject { ["value"] = 0, ["unit"] = "V" });
        edit?.Invoke(shape);
        model["fields"]![0]!["solve3d"]!["electrodes"] = new JsonArray(shape);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private static JsonObject Written(string path) => JsonNode.Parse(File.ReadAllText(path))!["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject();

    private static ElectrodeEditOutcome Turn(string path, string about, double degrees) => Kept(path, ElectrodeCommand.Turn(path, "block", about, degrees));

    private static ElectrodeEditOutcome Kept(string path, (string Text, ElectrodeEditOutcome Outcome) edit)
    {
        Assert.True(edit.Outcome.Applied, string.Join("; ", edit.Outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, edit.Text);

        return edit.Outcome;
    }

    private static CompiledElectrode3D Metal(string path)
    {
        var read = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => $"{e.Path} {e.Constraint}")));
        return read.Model!.Fields[0].Solve3D!.Electrodes.Single();
    }

    // A place turned about another, counterclockwise with the axis pointing at the viewer: nothing of the engine's.
    private static double[] Turned(double[] at, double[] middle, string about, double degrees)
    {
        var a = "xyz".IndexOf(about, StringComparison.Ordinal);
        var (b, c) = ((a + 1) % 3, (a + 2) % 3);
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180.0);
        var (p, q) = (at[b] - middle[b], at[c] - middle[c]);
        double[] goes = [.. at];
        (goes[b], goes[c]) = (middle[b] + (cos * p) - (sin * q), middle[c] + (sin * p) + (cos * q));

        return goes;
    }

    // That one electrode is another turned about a place by one turn after another: its metal, the box round it, and where lines through it meet it.
    private static void IsTurned(CompiledElectrode3D metal, CompiledElectrode3D square, double[] middle, params (string About, double Degrees)[] turns)
    {
        double[] Back(double[] at) => turns.Reverse().Aggregate(at, (p, t) => Turned(p, middle, t.About, -t.Degrees));
        static double Distance(CompiledElectrode3D e, double[] mm) => 1e3 * e.SignedDistance(1e-3 * mm[0], 1e-3 * mm[1], 1e-3 * mm[2]);
        static double? Entry(CompiledElectrode3D e, double[] p, double[] q) =>
            e.FirstEntry(1e-3 * p[0], 1e-3 * p[1], 1e-3 * p[2], 1e-3 * q[0], 1e-3 * q[1], 1e-3 * q[2]);

        var random = new Random(7);
        double[] Any() => [.. middle.Select(m => m + (22.0 * (random.NextDouble() - 0.5)))];
        var b = metal.Bounds;
        double[] low = [1e3 * b.MinX, 1e3 * b.MinY, 1e3 * b.MinZ], high = [1e3 * b.MaxX, 1e3 * b.MaxY, 1e3 * b.MaxZ];
        var (inside, met) = (0, 0);

        for (var i = 0; i < 6000; i++)
        {
            double[] at = Any(), to = Any();
            var distance = Distance(metal, at);

            Assert.Equal(Distance(square, Back(at)), distance, 1e-9);

            if (distance < 0.0)
            {
                inside++;
                Assert.All(Enumerable.Range(0, 3), a => Assert.InRange(at[a], low[a] - 1e-9, high[a] + 1e-9));
            }

            var (entry, expected) = (Entry(metal, at, to), Entry(square, Back(at), Back(to)));

            Assert.Equal(expected is null, entry is null);
            Assert.Equal(expected ?? 0.0, entry ?? 0.0, 1e-9);
            met += entry > 0.0 ? 1 : 0;
        }

        Assert.True(inside > 20 && met > 200, $"{inside} in the metal, {met} lines met it");
    }

    /// <summary>Any shape goes about its own middle, a ring about its center, by one turn and then another about another axis.</summary>
    /// <param name="kind">The shape.</param>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void ItIsTurnedAboutItsMiddle(string kind)
    {
        var path = With(kind);
        var square = Metal(path);
        var middle = Shapes[kind].Middle;

        Assert.Equal(middle, new[] { square.TurnsAbout.X, square.TurnsAbout.Y, square.TurnsAbout.Z }.Select(v => Math.Round(1e3 * v, 9)));
        Turn(path, "z", 33.0);
        IsTurned(Metal(path), square, middle, ("z", 33.0));
        Turn(path, "x", 48.0);
        Turn(path, "x", -100.0);
        IsTurned(Metal(path), square, middle, ("z", 33.0), ("x", -52.0));

        Assert.Equal(["z", "x"], Written(path)["rotate"]!.AsArray().Select(t => (string?)t!["about"]));
        Assert.Null(Written(path)["tiltHalfTurns"]);

        // What the picture's outline and handles are drawn from.
        var own = ElectrodeCommand.List(path).Electrodes.Single();
        Assert.Equal("xyz", own.Turns);
        Assert.Equal(middle, own.Blocks.Single().About.Select(v => Math.Round(v, 9)));
        double[] corner = [own.Own.Single().Low[0], own.Own.Single().High[1], own.Own.Single().High[2]];
        Assert.All(
            Turned(Turned(corner, middle, "z", 33.0), middle, "x", -52.0).Zip(own.OwnOf("block")!.Value.Place(corner)), p => Assert.Equal(p.First, p.Second, 1e-9));
    }

    /// <summary>The box round a turned one touches it on all six sides, where it is not just round the corners of a quarter's.</summary>
    /// <param name="kind">The shape.</param>
    [Theory]
    [InlineData("box")]
    [InlineData("cylinder")]
    [InlineData("prism")]
    [InlineData("ring")]
    public void TheBoxRoundItIsNoLargerThanItIs(string kind)
    {
        var path = With(kind);
        Turn(path, "z", 33.0);
        Turn(path, "x", 48.0);

        var metal = Metal(path);
        var b = metal.Bounds;
        double[] low = [b.MinX, b.MinY, b.MinZ], high = [b.MaxX, b.MaxY, b.MaxZ];
        const int Across = 300;

        foreach (var side in Enumerable.Range(0, 6))
        {
            var (a, u, v) = (side / 2, ((side / 2) + 1) % 3, ((side / 2) + 2) % 3);
            var nearest = double.MaxValue;

            for (var i = 0; i <= Across * Across; i++)
            {
                double[] p = new double[3];
                p[a] = side % 2 == 0 ? low[a] : high[a];
                p[u] = low[u] + ((high[u] - low[u]) * (i % Across) / (Across - 1.0));
                p[v] = low[v] + ((high[v] - low[v]) * (i / Across) / (Across - 1.0));
                nearest = Math.Min(nearest, metal.SignedDistance(p[0], p[1], p[2]));
            }

            // As near as the places asked are to each other, and nowhere through it.
            Assert.InRange(1e3 * nearest, -1e-9, 0.06);
        }
    }

    /// <summary>Turned back, by one axis and then the other, the document is the one it was.</summary>
    /// <param name="kind">The shape.</param>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void TurnedBackItWasNeverTurned(string kind)
    {
        var path = With(kind);
        var before = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));

        Turn(path, "z", 33.0);
        Turn(path, "y", 20.0);
        Turn(path, "y", -20.0);
        Turn(path, "z", -33.0);

        Assert.Equal(before, ModelJson.Write(ModelJson.Parse(File.ReadAllText(path))));

        // With a hole in it, what says that the hole turns too goes with the turn.
        Kept(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.4, Through = "x", AtMm = kind == "quarter" ? [52, 3.5, 3.5] : kind == "ring" ? [52, 5, 0] : [52, 6, -1] }));
        Turn(path, "z", 33.0);
        Assert.True(Written(path)["holesTurn"]!.GetValue<bool>());
        Turn(path, "z", -33.0);
        Assert.Null(Written(path)["holesTurn"]);
    }

    /// <summary>Part of a turned ring is held by its own box turned, and not by one for the whole ring.</summary>
    [Fact]
    public void ThePartOfARingIsNotTakenForAllOfIt()
    {
        var path = With("quarter");
        Turn(path, "z", 33.0);

        // The quarter is from 50 to 54 along x and from 0 to 7 each way across, and turns about the middle of that.
        var b = Metal(path).Bounds;
        var (c, s) = (Math.Cos(33.0 * Math.PI / 180.0), Math.Sin(33.0 * Math.PI / 180.0));
        Assert.Equal((2.0 * ((2.0 * c) + (3.5 * s)), 2.0 * ((2.0 * s) + (3.5 * c)), 7.0), (1e3 * (b.MaxX - b.MinX), 1e3 * (b.MaxY - b.MinY), 1e3 * (b.MaxZ - b.MinZ)),
            EqualityComparer<(double X, double Y, double Z)>.Create((p, q) => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) + Math.Abs(p.Z - q.Z) < 1e-9));
    }

    /// <summary>A box tilted about one axis, by hand or by a setting, takes a turn about another, and keeps the first.</summary>
    [Fact]
    public void ABoxGoesOnAboutASecondAxis()
    {
        var path = With("box", b => (b["tiltAxis"], b["tiltHalfTurns"]) = ("y", new JsonObject { ["value"] = 0.1, ["unit"] = "1" }));
        var square = Metal(With("box"));

        Turn(path, "x", 25.0);
        IsTurned(Metal(path), square, [52, 6, -1], ("y", 18.0), ("x", 25.0));
        Assert.Null(Written(path)["tiltAxis"]);

        // Past half way round, where a tilt would be the short way: this box is about a second axis first.
        Turn(path, "x", 100.0);
        IsTurned(Metal(path), square, [52, 6, -1], ("y", 18.0), ("x", 125.0));
        Assert.Equal(125.0, ModelJson.Parse(File.ReadAllText(path)).Parameters!["blockTurnedAboutX"].Value!.Value, 9);
    }

    /// <summary>A side of a turned one goes out by what is asked, and the side across from it stays where it is.</summary>
    [Fact]
    public void ASideGoesByItself()
    {
        foreach (var (kind, face, a) in new[] { ("box", "high-x", 0), ("cylinder", "high-y", 1), ("prism", "low-z", 2) })
        {
            var path = With(kind);
            Turn(path, "z", 33.0);
            Turn(path, "x", 48.0);

            var before = ElectrodeCommand.List(path).Electrodes.Single();
            Assert.Contains(face, before.Faces);
            Kept(path, ElectrodeCommand.Resize(path, "block", face, 2.0));
            var after = ElectrodeCommand.List(path).Electrodes.Single();

            double[] Side(DeclaredElectrode e, bool high)
            {
                var own = e.OwnOf("block")!.Value;
                double[] at = [.. own.Low.Zip(own.High, (l, h) => 0.5 * (l + h))];
                at[a] = high ? own.High[a] : own.Low[a];
                return own.Place(at);
            }

            var up = face.StartsWith("high", StringComparison.Ordinal);
            var gone = Side(after, up).Zip(Side(before, up), (n, o) => n - o).ToArray();
            Assert.Equal(2.0, Math.Sqrt(gone.Sum(d => d * d)), 1e-5);
            Assert.All(Side(after, !up).Zip(Side(before, !up)), p => Assert.Equal(p.First, p.Second, 1e-5));
        }

        var round = With("cylinder");
        Turn(round, "x", 48.0);
        var square = Metal(With("cylinder", c => c["radius"]!["value"] = 2.0));
        Kept(round, ElectrodeCommand.Resize(round, "block", "radius", 0.5));
        IsTurned(Metal(round), square, [52, 6, -1], ("x", 48.0));
    }

    /// <summary>A hole cut in a turned prism goes through it along its own axis and turns on with it.</summary>
    [Fact]
    public void AHoleIsCutAlongItsOwnAxes()
    {
        var path = With("prism");
        Kept(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.4, Through = "z", AtMm = [51, 5.5, -1] }));
        var square = Metal(path);

        path = With("prism");
        Turn(path, "x", 30.0);
        Turn(path, "y", 20.0);
        Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes.Single().Cuts);
        Kept(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 0.4, Through = "z", AtMm = [51, 5.5, -1] }));
        Assert.True((bool)Written(path)["holesTurn"]!);
        IsTurned(Metal(path), square, [52, 6, -1], ("x", 30.0), ("y", 20.0));

        Turn(path, "z", 70.0);
        IsTurned(Metal(path), square, [52, 6, -1], ("x", 30.0), ("y", 20.0), ("z", 70.0));

        Kept(path, ElectrodeCommand.Fill(path, "block"));
        IsTurned(Metal(path), Metal(With("prism")), [52, 6, -1], ("x", 30.0), ("y", 20.0), ("z", 70.0));
    }

    /// <summary>The field of a turned one is that of the same metal written where the turn takes it: a rod along y turned to lie along x, and a wedge's box tilted.</summary>
    [Fact]
    public void ItsFieldIsThatOfTheMetalWhereItIsTurnedTo()
    {
        static void Charged(JsonObject shape) => shape["potential"] = new JsonObject { ["value"] = 100, ["unit"] = "V" };
        static JsonObject Mm(double v) => new() { ["value"] = v, ["unit"] = "mm" };

        // Not 1.5 mm in radius: that one touches a plane of mesh nodes along a line, and which side of it that falls is a rounding.
        static void Rod(JsonObject shape)
        {
            Charged(shape);
            shape["radius"] = Mm(1.6);
        }

        var rod = With("cylinder", Rod);
        Turn(rod, "z", 90.0);
        var lying = With("cylinder", c =>
        {
            Rod(c);
            (c["axis"], c["lower"], c["upper"]) = ("x", Mm(49), Mm(55));
        });

        var block = With("prism", p =>
        {
            Charged(p);
            p["vertices"] = new JsonArray([.. new[] { (49.0, 4.5), (55.0, 4.5), (55.0, 7.5), (49.0, 7.5) }.Select(v => (JsonNode)new JsonObject { ["x"] = Mm(v.Item1), ["y"] = Mm(v.Item2) })]);
            (p["lower"], p["upper"]) = (Mm(-2), Mm(0));
        });
        Turn(block, "z", 25.0);
        var tilted = With("box", Charged);
        Turn(tilted, "z", 25.0);
        Assert.NotNull(Written(block)["rotate"]);
        Assert.NotNull(Written(tilted)["tiltHalfTurns"]);

        foreach (var (one, other) in new[] { (rod, lying), (block, tilted) })
        {
            var (turned, written) = (FieldProbe.Open(one), FieldProbe.Open(other));
            var (off, most) = (0.0, 0.0);

            foreach (var x in new[] { 45.0, 48.0, 52.0, 56.0 })
            {
                foreach (var y in new[] { 0.0, 3.0, 6.0, 9.0 })
                {
                    foreach (var z in new[] { -4.0, -1.0, 2.0 })
                    {
                        var at = new Core.Geometry.Vec3(x, y, z);
                        var volts = written.At(0, at, 0.0).PotentialV!.Value;
                        off = Math.Max(off, Math.Abs(turned.At(0, at, 0.0).PotentialV!.Value - volts));
                        most = Math.Max(most, volts);
                    }
                }
            }

            Assert.True(off < 1e-6 && most > 99.0, $"{off} V, of up to {most}");
        }
    }

    /// <summary>One that is moved while turned stands as it did, somewhere else.</summary>
    [Fact]
    public void AMoveLeavesItsAngle()
    {
        var path = With("prism");
        Turn(path, "x", 30.0);
        Turn(path, "y", 20.0);
        Kept(path, ElectrodeCommand.Move(path, "block", [3, -2, 1]));

        var square = Metal(With("prism", p =>
        {
            foreach (var v in p["vertices"]!.AsArray())
            {
                (v!["x"]!["value"], v["y"]!["value"]) = ((double)v["x"]!["value"]! + 3.0, (double)v["y"]!["value"]! - 2.0);
            }

            (p["lower"]!["value"], p["upper"]!["value"]) = (-2.0, 2.0);
        }));
        IsTurned(Metal(path), square, [55, 4, 0], ("x", 30.0), ("y", 20.0));
    }

    /// <summary>What is the same after a turn is not turned, and what shapes one by its corners waits until it is back.</summary>
    [Fact]
    public void WhatATurnedOneCannotHaveIsSaid()
    {
        var rod = With("cylinder");
        Assert.Equal("xz", ElectrodeCommand.List(rod).Electrodes.Single().Turns);
        Assert.Contains("round about y", Assert.Throws<EinzelException>(() => ElectrodeCommand.Turn(rod, "block", "y", 5.0)).Error.Constraint, StringComparison.Ordinal);
        Turn(rod, "x", 5.0);
        Assert.Equal("xyz", ElectrodeCommand.List(rod).Electrodes.Single().Turns);

        // Nor is one with a hole through its side the same all the way round.
        var holed = With("cylinder");
        Kept(holed, ElectrodeCommand.Cut(holed, "block", new NewHole { RadiusMm = 0.4, Through = "x", AtMm = [52, 6, -1] }));
        Assert.Equal("xyz", ElectrodeCommand.List(holed).Electrodes.Single().Turns);

        Assert.Equal("yz", ElectrodeCommand.List(With("ring")).Electrodes.Single().Turns);
        Assert.Equal("xyz", ElectrodeCommand.List(With("quarter")).Electrodes.Single().Turns);

        var wedge = With("prism");
        Assert.Contains(Turn(wedge, "x", 5.0).Notes, n => n.Contains("no corners to shape", StringComparison.Ordinal));
        Assert.DoesNotContain(Turn(wedge, "x", 5.0).Notes, n => n.Contains("no corners to shape", StringComparison.Ordinal));
        Assert.Empty(ElectrodeCommand.List(wedge).Electrodes.Single().Outlines);
    }

    /// <summary>Half a turn is as good as none for a box, and not for a wedge: a drag goes on to where the mouse is.</summary>
    /// <param name="kind">The shape.</param>
    /// <param name="alike">After how many degrees it is the same again.</param>
    [Theory]
    [InlineData("box", 180.0)]
    [InlineData("prism", 360.0)]
    [InlineData("quarter", 360.0)]
    public void HalfATurnIsNoTurnOnlyForABox(string kind, double alike)
    {
        var path = With(kind);
        var scene = ViewportCommand.Execute(path);
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == "block");
        var handles = ElectrodeHandles.Of(
            scene, null, holding, ElectrodeCommand.List(path).Electrodes.Single(), null, new ViewportCamera(scene, ViewportPicture.Views["side"]).Matrix(1.4), 1000.0, 700.0);

        Assert.Equal(alike, handles.Single(h => h.Turning is not null).Turning!.AlikeDegrees);
    }

    /// <summary>What a document may not say of a turn is refused at the place that says it.</summary>
    [Fact]
    public void WhatADocumentMayNotSay()
    {
        static JsonArray Turns() => [new JsonObject { ["about"] = "z", ["halfTurns"] = new JsonObject { ["value"] = 0.1, ["unit"] = "1" } }];

        EinzelError Refused(string kind, Action<JsonObject> edit)
        {
            var path = With(kind, edit);
            return ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root).Errors[0];
        }

        Assert.EndsWith("/rotate", Refused("box", b => (b["rotate"], b["tiltAxis"], b["tiltHalfTurns"]) = (Turns(), "y", new JsonObject { ["value"] = 0.1, ["unit"] = "1" })).Path, StringComparison.Ordinal);
        Assert.Contains("rotateAbout", Refused("cylinder", b => (b["rotate"], b["rotateAbout"]) = (Turns(), "middle")).Constraint, StringComparison.Ordinal);
        Assert.EndsWith("/rotate", Refused("box", b =>
        {
            foreach (var key in b.Select(p => p.Key).Where(k => k.StartsWith("min", StringComparison.Ordinal) || k.StartsWith("max", StringComparison.Ordinal)).ToList())
            {
                b.Remove(key);
            }

            b["shape"] = "sphere";
            b["rotate"] = Turns();

            foreach (var (key, value) in new[] { ("centerX", 52.0), ("centerY", 6.0), ("centerZ", -1.0), ("radius", 2.0) })
            {
                b[key] = new JsonObject { ["value"] = value, ["unit"] = "mm" };
            }
        }).Path, StringComparison.Ordinal);
    }
}
