using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>A ring in a volume, or a part of one, with its axis anywhere.</summary>
public sealed class RingTests : IDisposable
{
    private const double Wide = 1000.0;
    private const double High = 700.0;

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-rings").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Box()
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        ProjectCommands.New(path, "template", "empty-3d-box");

        // By itself, so that nothing is in its way.
        var model = JsonNode.Parse(File.ReadAllText(path))!;
        model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray().Clear();
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private static ElectrodeEditOutcome Kept(string path, (string Text, ElectrodeEditOutcome Outcome) edit)
    {
        Assert.True(edit.Outcome.Applied, string.Join("; ", edit.Outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, edit.Text);

        return edit.Outcome;
    }

    private static NewElectrode Ring(string axis = "z", double? from = null, double? to = null) => new(ElectrodeCommand.Ring, [52.0, 1.0, -0.5])
    {
        Name = "arc", InnerMm = 4.0, OuterMm = 6.5, LengthMm = 3.0, Axis = axis, FromDegrees = from, ToDegrees = to, Volts = 10.0,
    };

    private string With(NewElectrode ring)
    {
        var path = Box();
        Kept(path, ElectrodeCommand.Add(path, ring));

        return path;
    }

    private static CompiledElectrode3D Metal(string path)
    {
        var read = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));
        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => e.ToString())));

        return read.Model!.Fields[0].Solve3D!.Electrodes[0];
    }

    private static double Settled(string path, string setting) =>
        JsonNode.Parse(File.ReadAllText(path))!["parameters"]![setting]!["value"]!.GetValue<double>();

    /// <summary>A swept outline with its axis somewhere else is the same metal there, asked any way the solver asks.</summary>
    /// <param name="axis">What it is swept about.</param>
    /// <param name="to">How far round, in half turns.</param>
    [Theory]
    [InlineData(CylinderAxis.X, 2.0)]
    [InlineData(CylinderAxis.Y, 2.0)]
    [InlineData(CylinderAxis.Z, 2.0)]
    [InlineData(CylinderAxis.X, 0.7)]
    [InlineData(CylinderAxis.Y, 0.7)]
    [InlineData(CylinderAxis.Z, 0.7)]
    public void ItsCenterMovesItAndChangesNothingElse(CylinderAxis axis, double to)
    {
        var there = new CompiledElectrode3D
        {
            Name = "arc", Shape = Electrode3DShape.Revolve, Axis = axis, FromHalfTurns = 0.2, ToHalfTurns = 0.2 + to,
            Vertices = [(3.0, -1.0), (5.0, -1.5), (4.5, 2.0)],
        };
        var (x, y, z) = (7.25, -2.5, 11.0);
        var moved = there with { CenterX = x, CenterY = y, CenterZ = z };
        var random = new Random(20261229);
        double Any() => (random.NextDouble() - 0.5) * 14.0;
        var met = 0;

        for (var i = 0; i < 4000; i++)
        {
            var (ax, ay, az, bx, by, bz) = (Any(), Any(), Any(), Any(), Any(), Any());

            Assert.Equal(there.SignedDistance(ax, ay, az), moved.SignedDistance(ax + x, ay + y, az + z), 1e-12);

            var (one, other) = (there.FirstEntry(ax, ay, az, bx, by, bz, 1e-12), moved.FirstEntry(ax + x, ay + y, az + z, bx + x, by + y, bz + z, 1e-12));

            Assert.Equal(one is null, other is null);
            Assert.Equal(one ?? 0.0, other ?? 0.0, 1e-9);
            met += one is null ? 0 : 1;
        }

        Assert.True(met > 500, $"{met} lines met it");

        var (low, now) = (there.Bounds, moved.Bounds);
        Assert.Equal([low.MinX + x, low.MinY + y, low.MinZ + z, low.MaxX + x, low.MaxY + y, low.MaxZ + z], new[] { now.MinX, now.MinY, now.MinZ, now.MaxX, now.MaxY, now.MaxZ }, (a, b) => Math.Abs(a - b) < 1e-12);
        Assert.True(moved.SignedDistance(moved.Center.X, moved.Center.Y, moved.Center.Z) < 0.0);
        Assert.Equal(there.TurnsAbout.X + x, moved.TurnsAbout.X, 1e-12);

        // Turned, the box round it is found from its rings or its own box, and both are where it is.
        var turn = Core.Geometry.Rotation3.About(1, 0.15);
        CompiledElectrode3D Turned(CompiledElectrode3D e) => e with { TurnedWith = new Core.Geometry.TurnAbout(turn, e.TurnsAbout.X, e.TurnsAbout.Y, e.TurnsAbout.Z) };
        Assert.Equal(Turned(there).Bounds.MaxZ + z, Turned(moved).Bounds.MaxZ, 1e-12);
        Assert.Equal(Turned(there).Bounds.MinX + x, Turned(moved).Bounds.MinX, 1e-12);
    }

    /// <summary>A whole ring that is added is a cylinder with a bore through it, whichever way it runs.</summary>
    /// <param name="axis">Which way.</param>
    [Theory]
    [InlineData("x")]
    [InlineData("y")]
    [InlineData("z")]
    public void OneAddedIsACylinderWithABore(string axis)
    {
        var ring = Metal(With(Ring(axis)));
        var bored = Box();
        Kept(bored, ElectrodeCommand.Add(bored, new NewElectrode("cylinder", [52.0, 1.0, -0.5]) { Name = "arc", RadiusMm = 6.5, LengthMm = 3.0, Axis = axis, Volts = 10.0 }));
        Kept(bored, ElectrodeCommand.Cut(bored, "arc", new NewHole { RadiusMm = 4.0, Through = axis, AtMm = [52.0, 1.0, -0.5] }));
        var tube = Metal(bored);
        var random = new Random(7);
        var inside = 0;

        for (var i = 0; i < 5000; i++)
        {
            double Near(double middle) => 1e-3 * (middle + ((random.NextDouble() - 0.5) * 15.0));
            var (x, y, z) = (Near(52.0), Near(1.0), Near(-0.5));

            Assert.Equal(tube.SignedDistance(x, y, z) < 0.0, ring.SignedDistance(x, y, z) < 0.0);
            inside += ring.SignedDistance(x, y, z) < 0.0 ? 1 : 0;
        }

        Assert.InRange(inside, 100, 2500);
    }

    /// <summary>The field round a curved plate is that of the same plate about the origin, in a box moved with it.</summary>
    [Fact]
    public void ItsFieldGoesWithIt()
    {
        var there = With(Ring("z", 0.0, 90.0));
        var model = JsonNode.Parse(File.ReadAllText(there))!.AsObject();
        var solve = model["fields"]![0]!["solve3d"]!;
        var plate = solve["electrodes"]![0]!.AsObject();
        static JsonObject Mm(double v) => new() { ["value"] = v, ["unit"] = "mm" };

        plate.Remove("centerX");
        plate.Remove("centerY");
        plate["vertices"] = new JsonArray([.. new[] { (4.0, -1.5), (6.5, -1.5), (6.5, 1.5), (4.0, 1.5) }.Select(v => (JsonNode)new JsonObject { ["x"] = Mm(v.Item1), ["y"] = Mm(v.Item2) })]);
        (solve["minX"], solve["maxX"], solve["minY"], solve["maxY"], solve["minZ"], solve["maxZ"]) = (Mm(-52), Mm(48), Mm(-21), Mm(19), Mm(-19.5), Mm(20.5));

        // Clear of the metal, which is where they stood.
        model["source"]!["position"] = new JsonObject { ["value"] = new JsonArray(-40, 0, 0), ["unit"] = "mm" };

        var here = Path.Combine(_root, "origin.json");
        File.WriteAllText(here, model.ToJsonString());

        var (moved, first) = (FieldProbe.Open(there), FieldProbe.Open(here));
        var (off, most) = (0.0, 0.0);

        for (var i = 0; i < 1000; i++)
        {
            var (x, y, z) = ((i % 10 * 2.0) - 9.1, (i / 10 % 10 * 2.0) - 9.1, (i / 100) - 4.6);
            var (a, b) = (moved.At(0, new Core.Geometry.Vec3(x + 52.0, y + 1.0, z - 0.5), 0.0).PotentialV!.Value, first.At(0, new Core.Geometry.Vec3(x, y, z), 0.0).PotentialV!.Value);
            off = Math.Max(off, Math.Abs(a - b));
            most = Math.Max(most, Math.Abs(a));
        }

        Assert.True(most > 9.0, $"{most} V at the most");
        Assert.True(off < 1e-6, $"{off} V apart");
    }

    /// <summary>A part of one has metal between its two angles and none past them, counted from the first axis across it to the second.</summary>
    /// <param name="axis">Which way it runs.</param>
    [Theory]
    [InlineData("x")]
    [InlineData("y")]
    [InlineData("z")]
    public void APartOfOneGoesFromOneAngleToTheOther(string axis)
    {
        var arc = Metal(With(Ring(axis, 30.0, 120.0)));
        var (a, b) = axis switch { "x" => (1, 2), "y" => (0, 2), _ => (0, 1) };

        bool There(double degrees)
        {
            double[] at = [52.0, 1.0, -0.5];
            at[a] += 5.0 * Math.Cos(Math.PI * degrees / 180.0);
            at[b] += 5.0 * Math.Sin(Math.PI * degrees / 180.0);
            return arc.SignedDistance(1e-3 * at[0], 1e-3 * at[1], 1e-3 * at[2]) < 0.0;
        }

        Assert.Equal("29 no, 31 yes, 75 yes, 119 yes, 121 no, 300 no", string.Join(", ", Enumerable.ToList([29.0, 31.0, 75.0, 119.0, 121.0, 300.0]).Select(d => $"{d} {(There(d) ? "yes" : "no")}")));
    }

    /// <summary>It is moved by the setting for its middle along each axis, and one the model gave no center is given one.</summary>
    [Fact]
    public void ItGoesAnyWay()
    {
        var path = With(Ring("y", 0.0, 90.0));
        var was = Metal(path).Bounds;

        Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes[0].Axes);

        Kept(path, ElectrodeCommand.Move(path, "arc", [2.0, -0.5, 1.5]));

        var now = Metal(path).Bounds;
        Assert.Equal((54.0, 0.5, 1.0), (Settled(path, "arcCenterX"), Settled(path, "arcCenterY"), Settled(path, "arcCenterZ")));
        Assert.Equal([2.0, -0.5, 1.5], new[] { now.MinX - was.MinX, now.MinY - was.MinY, now.MaxZ - was.MaxZ }.Select(v => Math.Round(1e3 * v, 9)));
        Assert.DoesNotContain("Shift", File.ReadAllText(path), StringComparison.Ordinal);

        // Written as every one was before there were centers.
        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var arc = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject();
        arc.Remove("centerX");
        arc.Remove("centerZ");
        arc["vertices"]!.AsArray().ToList().ForEach(v => v!["y"] = new JsonObject { ["value"] = v == arc["vertices"]![0] || v == arc["vertices"]![1] ? 48.0 : 51.0, ["unit"] = "mm" });
        arc["axis"] = "x";
        File.WriteAllText(path, model.ToJsonString());

        was = Metal(path).Bounds;
        Kept(path, ElectrodeCommand.Move(path, "arc", [1.0, 2.0, -3.0]));
        now = Metal(path).Bounds;

        Assert.Equal([1.0, 2.0, -3.0], new[] { now.MinX - was.MinX, now.MinY - was.MinY, now.MaxZ - was.MaxZ }.Select(v => Math.Round(1e3 * v, 9)));
    }

    /// <summary>Each of its sides goes by itself, by the settings it was added with, turned or not.</summary>
    /// <param name="to">Where it ends, in degrees; 360 for a whole one.</param>
    /// <param name="turned">How far it is turned, in degrees.</param>
    [Theory]
    [InlineData(360.0, 0.0)]
    [InlineData(80.0, 0.0)]
    [InlineData(360.0, 25.0)]
    [InlineData(80.0, 25.0)]
    public void EachSideGoesByItself(double to, double turned)
    {
        var path = With(Ring("z", 0.0, to));

        if (turned != 0.0)
        {
            Kept(path, ElectrodeCommand.Turn(path, "arc", "x", turned));
            Kept(path, ElectrodeCommand.Turn(path, "arc", "z", 2.0 * turned));
        }

        var start = File.ReadAllText(path);
        var was = Metal(path);

        Assert.Equal("low-z high-z radius bore" + (to < 360.0 ? " begins ends" : string.Empty), string.Join(' ', ElectrodeCommand.List(path).Electrodes[0].Faces));

        // A place on each side, at 20 degrees round it, and the way out of the metal there.
        var (c, s) = (Math.Cos(Math.PI / 9.0), Math.Sin(Math.PI / 9.0));
        var sides = new Dictionary<string, (double[] At, double[] Out)>
        {
            ["radius"] = ([52.0 + (6.5 * c), 1.0 + (6.5 * s), -0.5], [c, s, 0.0]),
            ["bore"] = ([52.0 + (4.0 * c), 1.0 + (4.0 * s), -0.5], [-c, -s, 0.0]),
            ["low-z"] = ([52.0 + (5.0 * c), 1.0 + (5.0 * s), -2.0], [0.0, 0.0, -1.0]),
            ["high-z"] = ([52.0 + (5.0 * c), 1.0 + (5.0 * s), 1.0], [0.0, 0.0, 1.0]),
        };

        double Off(CompiledElectrode3D metal, string side, double further)
        {
            var (at, way) = sides[side];
            double[] p = [.. at.Zip(way, (v, d) => 1e-3 * (v + (further * d)))];

            // Where it was turned to before anything was made larger, which is where the sides that stay have to be.
            var (x, y, z) = was.TurnedWith is { } turn ? turn.Apply(p[0], p[1], p[2]) : (p[0], p[1], p[2]);
            return 1e3 * metal.SignedDistance(x, y, z);
        }

        foreach (var face in sides.Keys)
        {
            foreach (var grow in new[] { 0.6, -0.4 })
            {
                File.WriteAllText(path, start);
                var outcome = Kept(path, ElectrodeCommand.Resize(path, "arc", face, grow));
                var now = Metal(path);

                foreach (var side in sides.Keys)
                {
                    Assert.True(Math.Abs(Off(now, side, side == face ? grow : 0.0)) < 2e-6, $"{face} by {grow}: {side} is {Off(now, side, side == face ? grow : 0.0)} mm off");
                }

                Assert.DoesNotContain(outcome.Changed, line => line.Contains("new setting arcGrow", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>What there is no such ring for is refused, saying which number.</summary>
    [Fact]
    public void WhatIsNoRingIsRefused()
    {
        var path = Box();

        void Refused(string at, NewElectrode ring) => Assert.Equal("/args/--" + at, Assert.Throws<EinzelException>(() => ElectrodeCommand.Add(path, ring)).Error.Path);

        Refused("outer-mm", Ring() with { OuterMm = 4.0 });
        Refused("outer-mm", Ring() with { InnerMm = null });
        Refused("length-mm", Ring() with { LengthMm = 0.0 });
        Refused("axis", Ring() with { Axis = null });
        Refused("from-deg", Ring() with { ToDegrees = 90.0 });
        Refused("to-deg", Ring() with { FromDegrees = 90.0 });
        Refused("to-deg", Ring("z", 20.0, 20.0));
        Refused("to-deg", Ring("z", -10.0, 351.0));
        Refused("from-deg", Ring("z", 0.0, 90.0) with { Shape = "box", SizeMm = [1.0, 1.0, 1.0] });

        Kept(path, ElectrodeCommand.Add(path, Ring()));

        // The bore closes at the axis and goes no further, and then there is none to move.
        var error = Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(path, "arc", "bore", 4.5)).Error;
        Assert.Contains("4 mm in radius", error.Constraint, StringComparison.Ordinal);
        Kept(path, ElectrodeCommand.Resize(path, "arc", "bore", 4.0));
        Assert.Equal(["low-z", "high-z", "radius"], ElectrodeCommand.List(path).Electrodes[0].Faces);
        Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(path, "arc", "bore", -1.0));

        // All of it between its bore and its outside.
        Assert.False(ElectrodeCommand.Resize(path, "arc", "radius", -6.5).Outcome.Applied);
    }

    /// <summary>Each square handle stands off the ring's metal, goes with the mouse, and the outline is where the ring will be.</summary>
    /// <param name="to">Where the ring ends, in degrees.</param>
    /// <param name="turned">How far it is turned, in degrees.</param>
    /// <param name="view">The view.</param>
    /// <param name="faces">The faces with a handle in it.</param>
    [Theory]
    [InlineData(360.0, 0.0, "iso", "low-z high-z radius bore")]
    [InlineData(80.0, 0.0, "iso", "low-z high-z radius bore")]
    [InlineData(80.0, 0.0, "side", "radius bore")]
    [InlineData(80.0, 25.0, "iso", "low-z high-z radius bore")]
    public void AHandleIsOnTheMetal(double to, double turned, string view, string faces)
    {
        var path = With(Ring("z", 0.0, to));

        if (turned != 0.0)
        {
            Kept(path, ElectrodeCommand.Turn(path, "arc", "x", turned));
        }

        var scene = ViewportCommand.Execute(path);
        double[] matrix = [.. new ViewportCamera(scene, ViewportPicture.Views[view]).Matrix(Wide / High)];
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == "arc");
        var declared = ElectrodeCommand.Find(path, "arc", holding.Element)!;
        var handles = ElectrodeHandles.Of(scene, null, holding, declared, null, matrix, Wide, High).Where(h => h.Turning is null && h.Sweep is null).ToList();

        Assert.Equal(faces.Split(' '), handles.Select(h => h.Face));

        foreach (var handle in handles)
        {
            // Back by what it stands off, there is a surface of the ring under it.
            var length = Math.Sqrt((handle.AcrossPx * handle.AcrossPx) + (handle.DownPx * handle.DownPx));
            var off = Math.Min(ElectrodeHandles.StandoffPixels, handle.Face == "bore" ? 2.0 * length : double.MaxValue) / length;
            var (px, py) = (handle.XPx - (off * handle.AcrossPx), handle.YPx - (off * handle.DownPx));
            var nearest = scene.Conductors.Single(m => m.Name == "arc").VerticesMm.Chunk(3).Min(p =>
            {
                var x = 0.5 * Wide * (1.0 + (matrix[0] * p[0]) + (matrix[4] * p[1]) + (matrix[8] * p[2]) + matrix[12]);
                var y = 0.5 * High * (1.0 - (matrix[1] * p[0]) - (matrix[5] * p[1]) - (matrix[9] * p[2]) - matrix[13]);
                return Math.Sqrt(((x - px) * (x - px)) + ((y - py) * (y - py)));
            });

            Assert.True(nearest < 0.7 * length, $"{handle.Face} is {nearest:F1} px from the metal, at {length:F1} px a millimeter");

            var mm = -3.0 * ElectrodeDrag.StepMm(length);
            var step = ElectrodeHandles.Drag(handle, mm * handle.AcrossPx, mm * handle.DownPx);
            var resized = Path.Combine(_root, "resized.json");
            var (text, outcome) = ElectrodeCommand.Resize(path, "arc", handle.Face, step.Mm);
            Assert.True(outcome.Applied, string.Join("\n", outcome.Errors));
            File.WriteAllText(resized, text);

            var redrawn = ViewportCommand.Execute(resized);
            var after = ElectrodeCommand.Find(resized, "arc", holding.Element)!;
            var there = ElectrodeHandles.Of(redrawn, null, holding, after, null, matrix, Wide, High).Single(h => h.Face == handle.Face);
            var during = ElectrodeHandles.Of(scene, null, holding, declared, step, matrix, Wide, High).Single(h => h.Face == handle.Face);

            Assert.Equal(there.XPx, during.XPx, 0.02);
            Assert.Equal(there.YPx, during.YPx, 0.02);

            var ghost = Extent(ElectrodeDrag.Outline(scene, null, holding, declared, step, matrix, Wide, High));
            var box = Extent(ElectrodeDrag.Outline(redrawn, null, holding, after, null, matrix, Wide, High));
            Assert.All(ghost.Zip(box), p => Assert.Equal(p.First, p.Second, 0.05 * length));
        }

        static double[] Extent(IReadOnlyList<IReadOnlyList<double>> lines)
        {
            var xs = lines.SelectMany(l => l.Where((_, i) => i % 2 == 0)).ToList();
            var ys = lines.SelectMany(l => l.Where((_, i) => i % 2 == 1)).ToList();
            return [xs.Min(), xs.Max(), ys.Min(), ys.Max()];
        }
    }

    /// <summary>
    /// A part of a ring is made longer at either end by any number of degrees, written as numbers, as settings or as formulas, turned or not: the other end, its radii and its
    /// length stay where they are, and the metal is that of a ring declared so.
    /// </summary>
    /// <param name="axis">The axis it is round.</param>
    /// <param name="face">Which end.</param>
    /// <param name="degrees">How much longer.</param>
    /// <param name="turned">How far it is turned about another axis first.</param>
    /// <param name="written">How its angles are written.</param>
    [Theory]
    [InlineData("z", "ends", 25.0, 0.0, "settings")]
    [InlineData("z", "begins", 25.0, 0.0, "settings")]
    [InlineData("x", "ends", -30.0, 0.0, "settings")]
    [InlineData("y", "begins", 240.0, 0.0, "settings")]
    [InlineData("z", "ends", 25.0, 0.0, "numbers")]
    [InlineData("z", "begins", 25.0, 0.0, "numbers")]
    [InlineData("z", "ends", 25.0, 0.0, "backward")]
    [InlineData("z", "begins", 25.0, 0.0, "backward")]
    [InlineData("z", "ends", 25.0, 0.0, "one setting")]
    [InlineData("z", "begins", -25.0, 0.0, "one setting")]
    [InlineData("z", "ends", 25.0, 0.0, "middle and width")]
    [InlineData("z", "ends", 25.0, 35.0, "settings")]
    [InlineData("z", "begins", -25.0, 35.0, "settings")]
    [InlineData("z", "begins", -25.0, 35.0, "numbers")]
    public void APartOfARingIsMadeLongerAtOneEnd(string axis, string face, double degrees, double turned, string written)
    {
        var path = With(Ring(axis, 10.0, 90.0));

        if (written != "settings")
        {
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            var arc = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!;
            var settings = model["parameters"]!.AsObject();
            settings.Remove("arcBeginsAt");
            settings.Remove("arcEndsAt");
            static JsonNode By(string formula) => new JsonObject { ["expression"] = formula };
            static JsonNode Of(double value) => new JsonObject { ["value"] = value, ["unit"] = "1" };
            settings["at"] = JsonNode.Parse("""{ "value": 50, "unit": "deg" }""");
            settings["width"] = JsonNode.Parse("""{ "value": 80, "unit": "deg" }""");

            (arc["fromHalfTurns"], arc["toHalfTurns"]) = written switch
            {
                "numbers" => (Of(10.0 / 180.0), Of(0.5)),
                "backward" => (Of(0.5), Of(10.0 / 180.0)),
                "one setting" => (By("width / 3.141592653589793 / 8"), By("width / 3.141592653589793 * 9 / 8")),
                _ => (By("(at - width / 2) / 3.141592653589793"), By("(at + width / 2) / 3.141592653589793")),
            };
            File.WriteAllText(path, model.ToJsonString());
        }

        if (turned != 0.0)
        {
            Kept(path, ElectrodeCommand.Turn(path, "arc", "x", turned));
        }

        var before = Metal(path);
        var said = Kept(path, ElectrodeCommand.Resize(path, "arc", face, degrees));
        var after = Metal(path);
        var (from, to) = face == "ends" ? (10.0, 90.0 + degrees) : (10.0 - degrees, 90.0);

        Assert.Equal(from, 180.0 * after.FromHalfTurns, 1e-9);
        Assert.Equal(to, 180.0 * after.ToHalfTurns, 1e-9);
        Assert.Contains(said.Changed, c => c.Contains($"degrees {(degrees > 0.0 ? "longer" : "shorter")} where it {face}", StringComparison.Ordinal));
        Assert.Equal(written is "one setting", said.Changed.Any(c => c.StartsWith("new setting arcGrow" + (face == "ends" ? "Ends" : "Begins"), StringComparison.Ordinal)));

        // The other end is the same metal in the same place, turned as it was.
        var near = face == "ends" ? 12.0 : 88.0;
        var within = 0;

        for (var k = 0; k < 60; k++)
        {
            var (angle, r, h) = ((near + (k % 5) - 3.0) / 180.0, 3e-3 + (1e-3 * (k % 7) * 0.71), 1e-3 * (axis switch { "x" => 52.0, "y" => 1.0, _ => -0.5 } - 1.7 + (k % 4)));
            var (a, b) = axis switch { "x" => (1, 2), "y" => (0, 2), _ => (0, 1) };
            double[] p = [before.CenterX, before.CenterY, before.CenterZ];
            double[] own = [0.0, 0.0, 0.0];
            (own[a], own[b], own["xyz".IndexOf(axis, StringComparison.Ordinal)]) = (r * double.CosPi(angle), r * double.SinPi(angle), h);
            p = [.. p.Zip(own, (c, o) => c + o)];
            p = before.TurnedBy(aboutMiddle: true) is { } turn ? [.. Turned(turn, p)] : p;

            within += before.SignedDistance(p[0], p[1], p[2]) < 0.0 ? 1 : 0;
            Assert.True(
                before.SignedDistance(p[0], p[1], p[2]) < 0.0 == after.SignedDistance(p[0], p[1], p[2]) < 0.0,
                $"{180.0 * angle} degrees, {1e3 * r} mm out, {1e3 * h} along: {before.SignedDistance(p[0], p[1], p[2])} and {after.SignedDistance(p[0], p[1], p[2])}");
        }

        Assert.InRange(within, 10, 50);

        // Again, and it is the same setting that changes.
        var count = JsonNode.Parse(File.ReadAllText(path))!["parameters"]!.AsObject().Count;
        Kept(path, ElectrodeCommand.Resize(path, "arc", face, -degrees));
        Assert.Equal(count, JsonNode.Parse(File.ReadAllText(path))!["parameters"]!.AsObject().Count);
        Assert.Equal(before.FromHalfTurns, Metal(path).FromHalfTurns, 1e-12);
        Assert.Equal(before.ToHalfTurns, Metal(path).ToHalfTurns, 1e-12);
        Assert.Equal(before.CenterY, Metal(path).CenterY, 1e-9);
    }

    private static double[] Turned(Core.Geometry.TurnAbout turn, double[] p)
    {
        var (x, y, z) = turn.Turn.Apply(p[0] - turn.X, p[1] - turn.Y, p[2] - turn.Z);
        return [turn.X + x, turn.Y + y, turn.Z + z];
    }

    /// <summary>It is not closed and not taken away, a whole ring has no end, and the two units are not mixed up.</summary>
    [Fact]
    public void ARingIsNotClosedByItsEnds()
    {
        var path = With(Ring("z", 10.0, 90.0));
        Assert.Contains("less than 280 leaves it open", Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(path, "arc", "ends", 280.0)).Errors[0].Suggestion, StringComparison.Ordinal);
        Assert.Contains("less than 80 leaves some", Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(path, "arc", "begins", -80.0)).Errors[0].Suggestion, StringComparison.Ordinal);
        Assert.Equal("/args/--grow-deg", Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(path, "arc", "begins", 0.0)).Errors[0].Path);

        var whole = With(Ring());
        Assert.Equal(["low-z", "high-z", "radius", "bore"], ElectrodeCommand.Find(whole, "arc", 0)!.Faces);
        Assert.Contains("no face 'ends'", Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(whole, "arc", "ends", 5.0)).Errors[0].Constraint, StringComparison.Ordinal);

        Assert.Equal((int)ExitCode.ValidationFailure, Program.Main(["electrode", "resize", path, "--name", "arc", "--face", "ends", "--grow-mm", "5"]));
        Assert.Equal((int)ExitCode.ValidationFailure, Program.Main(["electrode", "resize", path, "--name", "arc", "--face", "radius", "--grow-deg", "5"]));
        Assert.Equal((int)ExitCode.ValidationFailure, Program.Main(["electrode", "resize", path, "--name", "arc", "--face", "ends", "--grow-deg", "5", "--grow-mm", "5"]));
        Assert.Equal(90.0, 180.0 * Metal(path).ToHalfTurns, 1e-9);
        Assert.Equal(0, Program.Main(["electrode", "resize", path, "--name", "arc", "--face", "ends", "--grow-deg", "5"]));
        Assert.Equal(95.0, 180.0 * Metal(path).ToHalfTurns, 1e-9);
    }

    /// <summary>
    /// Each end has a handle just off it, which is taken round the axis: the end goes where the mouse is, however far round, and while it is dragged everything drawn is where it will be.
    /// </summary>
    /// <param name="axis">The axis the ring is round.</param>
    /// <param name="view">A view that shows it.</param>
    /// <param name="turned">How far it is turned about x.</param>
    [Theory]
    [InlineData("z", "side", 0.0)]
    [InlineData("y", "top", 0.0)]
    [InlineData("z", "iso", 0.0)]
    [InlineData("z", "side", 25.0)]
    public void AnEndIsTakenRoundTheAxis(string axis, string view, double turned)
    {
        var path = With(Ring(axis, 10.0, 90.0));

        if (turned != 0.0)
        {
            Kept(path, ElectrodeCommand.Turn(path, "arc", "x", turned));
        }

        var scene = ViewportCommand.Execute(path);
        double[] matrix = [.. new ViewportCamera(scene, ViewportPicture.Views[view]).Matrix(Wide / High)];
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == "arc");
        var declared = ElectrodeCommand.Find(path, "arc", holding.Element)!;
        var handles = ElectrodeHandles.Of(scene, null, holding, declared, null, matrix, Wide, High);

        foreach (var (face, grows) in new[] { ("begins", new[] { 20.0, -50.0, 200.0, 0.0 }), ("ends", [20.0, -50.0, 200.0, -79.0, 279.0]) })
        {
            var handle = handles.Single(h => h.Face == face);

            // What it is held round is the ring's axis, which both ends share.
            var (ox, oy) = (handle.XPx - handle.AcrossPx, handle.YPx - handle.DownPx);
            var other = handles.Single(h => h.Sweep is not null && h.Face != face);
            Assert.Equal(other.XPx - other.AcrossPx, ox, 1e-6);
            Assert.Equal(other.YPx - other.DownPx, oy, 1e-6);

            foreach (var grow in grows)
            {
                // The mouse, taken round that far.
                var (cos, sin) = (double.CosPi((face == "ends" ? grow : -grow) / 180.0), double.SinPi((face == "ends" ? grow : -grow) / 180.0));
                var step = ElectrodeHandles.Drag(
                    handle, (cos * handle.AcrossPx) + (sin * handle.AcrossTooPx) - handle.AcrossPx, (cos * handle.DownPx) + (sin * handle.DownTooPx) - handle.DownPx);

                Assert.Equal((face, grow), (step.Face, step.Mm));

                if (grow == 0.0)
                {
                    continue;
                }

                var resized = Path.Combine(_root, "longer.json");
                var (text, outcome) = ElectrodeCommand.Resize(path, "arc", face, step.Mm);
                Assert.True(outcome.Applied, string.Join("\n", outcome.Errors));
                File.WriteAllText(resized, text);

                var redrawn = ViewportCommand.Execute(resized);
                var after = ElectrodeCommand.Find(resized, "arc", holding.Element)!;
                var there = ElectrodeHandles.Of(redrawn, null, holding, after, null, matrix, Wide, High).Where(h => h.Turning is null).ToList();
                var during = ElectrodeHandles.Of(scene, null, holding, declared, step, matrix, Wide, High).Where(h => h.Turning is null).ToList();

                Assert.Equal(there.Select(h => h.Face), during.Select(h => h.Face));
                Assert.All(there.Zip(during), p =>
                {
                    Assert.Equal(p.First.XPx, p.Second.XPx, 0.02);
                    Assert.Equal(p.First.YPx, p.Second.YPx, 0.02);
                });

                // Nearer the mouse than half a pixel: it is held where it was taken.
                var held = during.Single(h => h.Face == face);
                Assert.Equal(ox + (cos * handle.AcrossPx) + (sin * handle.AcrossTooPx), held.XPx, 0.5);
                Assert.Equal(oy + (cos * handle.DownPx) + (sin * handle.DownTooPx), held.YPx, 0.5);
            }
        }

        // They go with the electrode while all of it is dragged.
        var moved = Path.Combine(_root, "moved.json");
        double[] by = [3.0, -2.0, 1.0];
        File.WriteAllText(moved, ElectrodeCommand.Move(path, "arc", by).Text);
        var put = ElectrodeHandles.Of(ViewportCommand.Execute(moved), null, holding, ElectrodeCommand.Find(moved, "arc", holding.Element)!, null, matrix, Wide, High);
        var going = ElectrodeHandles.Of(scene, null, holding, declared, new ElectrodeStep('x', 0.0, by), matrix, Wide, High);

        foreach (var face in new[] { "begins", "ends" })
        {
            Assert.Equal(put.Single(h => h.Face == face).XPx, going.Single(h => h.Face == face).XPx, 0.02);
            Assert.Equal(put.Single(h => h.Face == face).YPx, going.Single(h => h.Face == face).YPx, 0.02);
        }

        // Seen from its edge a ring goes nowhere the mouse could follow.
        double[] edge = [.. new ViewportCamera(scene, ViewportPicture.Views[axis == "z" ? "top" : "side"]).Matrix(Wide / High)];
        Assert.Equal(turned != 0.0, ElectrodeHandles.Of(scene, null, holding, declared, null, edge, Wide, High).Any(h => h.Sweep is not null));
    }

    /// <summary>The end goes to a whole degree, to square within three, and never past the other end.</summary>
    [Fact]
    public void AnEndGoesToAWholeDegree()
    {
        ElectrodeHandle Held(string face, double at, double goes) => new(face, 100.0, 0.0, 100.0, 0.0) { DownTooPx = -100.0, Sweep = new RingSweep(at, goes) };
        double Taken(ElectrodeHandle handle, double by) =>
            ElectrodeHandles.Drag(handle, (100.0 * double.CosPi(by / 180.0)) - 100.0, -100.0 * double.SinPi(by / 180.0)).Mm;

        Assert.Equal(7.5, Taken(Held("ends", 62.5, 50.0), 7.3));
        Assert.Equal(27.5, Taken(Held("ends", 62.5, 50.0), 25.0));
        Assert.Equal(-7.0, Taken(Held("begins", 40.0, 50.0), 7.2));
        Assert.Equal(0.0, Taken(Held("begins", 40.0, 50.0), 0.3));
        Assert.Equal(-49.0, Taken(Held("ends", 62.0, 50.0), -49.6));
        Assert.Equal(309.0, Taken(Held("ends", 62.0, 50.0), -50.6));
    }

    /// <summary>A moved handle is where the ring has been taken, while it is being dragged.</summary>
    [Fact]
    public void ItsHandlesGoWithIt()
    {
        var path = With(Ring("z", 0.0, 80.0));
        var scene = ViewportCommand.Execute(path);
        double[] matrix = [.. new ViewportCamera(scene, ViewportPicture.Views["iso"]).Matrix(Wide / High)];
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == "arc");
        var declared = ElectrodeCommand.Find(path, "arc", holding.Element)!;
        var during = ElectrodeHandles.Of(scene, null, holding, declared, new ElectrodeStep('y', 1.5, [0.0, 1.5, 0.0]), matrix, Wide, High);

        Kept(path, ElectrodeCommand.Move(path, "arc", [0.0, 1.5, 0.0]));
        var after = ElectrodeHandles.Of(ViewportCommand.Execute(path), null, holding, ElectrodeCommand.Find(path, "arc", holding.Element)!, null, matrix, Wide, High);

        Assert.Contains("begins", declared.Faces);

        foreach (var face in declared.Faces)
        {
            Assert.Equal(after.Single(h => h.Face == face).XPx, during.Single(h => h.Face == face).XPx, 1e-6);
            Assert.Equal(after.Single(h => h.Face == face).YPx, during.Single(h => h.Face == face).YPx, 1e-6);
        }
    }

    /// <summary>Its length is measured between its flat ends as declared, with the pointer some pixels off either, whole or in part.</summary>
    /// <param name="to">How far round it goes, in degrees.</param>
    [Theory]
    [InlineData(360.0)]
    [InlineData(150.0)]
    public void ItsLengthIsMeasuredBetweenItsEnds(double to)
    {
        var scene = ViewportCommand.Execute(With(Ring("z", 0.0, to)));
        var camera = new ViewportCamera(scene, (0.0, -90.0));
        var matrix = camera.Matrix(Wide / High);

        MeasuredPoint At(double z, double off)
        {
            var (x, y) = ViewportMeasure.Pixel(matrix, Wide, High, (52.0, 7.5, z));
            return ViewportMeasure.At(scene, null, ViewportPicture.Compose(scene, 1.0, null, null, throughMetal: false), camera, matrix, Wide, High, x, y + off)!;
        }

        foreach (var off in new[] { -3.0, 0.0, 3.0 })
        {
            var (low, high) = (At(-2.0, off), At(1.0, off));

            Assert.Equal((-2.0, 1.0), (Math.Round(low.PointMm.Z, 9), Math.Round(high.PointMm.Z, 9)));
            Assert.All([low, high], end => Assert.Equal(("arc", true), (end.On, end.Exact.Contains('z', StringComparison.Ordinal))));
        }
    }

    /// <summary>The edge of a hole through a ring's flat ends is at one of them, as declared.</summary>
    [Fact]
    public void AHoleInItsEndIsMeasuredThere()
    {
        var path = With(Ring());
        Kept(path, ElectrodeCommand.Cut(path, "arc", new NewHole { RadiusMm = 0.75, Through = "z", AtMm = [57.25, 1.0, -0.5] }));

        var scene = ViewportCommand.Execute(path);
        var camera = new ViewportCamera(scene, (0.0, 0.0));
        var matrix = camera.Matrix(Wide / High);
        var near = matrix[10] < 0.0 ? 1.0 : -2.0;
        var (x, y) = ViewportMeasure.Pixel(matrix, Wide, High, (58.0, 1.0, near));
        var at = ViewportMeasure.At(scene, null, ViewportPicture.Compose(scene, 1.0, null, null, throughMetal: false), camera, matrix, Wide, High, x + 1.0, y)!;

        Assert.Equal((58.0, 1.0, near), (Math.Round(at.PointMm.X, 9), Math.Round(at.PointMm.Y, 9), at.PointMm.Z));
        Assert.Equal("xyz", at.Exact);
    }

    /// <summary>An outline that is no rectangle has no one side to move, and goes any way all the same.</summary>
    [Fact]
    public void AnOutlineThatIsNoRectangleHasNoFaces()
    {
        var path = With(Ring());
        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["fields"]![0]!["solve3d"]!["electrodes"]![0]!["vertices"]![2]!["x"] = new JsonObject { ["value"] = 6.0, ["unit"] = "mm" };
        File.WriteAllText(path, model.ToJsonString());

        Assert.Empty(ElectrodeCommand.List(path).Electrodes[0].Faces);
        Assert.Equal("xyz", ElectrodeCommand.List(path).Electrodes[0].Axes);
    }

    /// <summary>Nor has one with four corners of which two are in one place, or of which one stands for several.</summary>
    /// <param name="run">Whether the last corner is a run of them, the first of which is a rectangle's.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FourCornersAreNotAlwaysARectangle(bool run)
    {
        var path = With(Ring());
        Assert.Equal(["low-z", "high-z", "radius", "bore"], ElectrodeCommand.List(path).Electrodes[0].Faces);

        static JsonObject Mm(double value) => new() { ["value"] = value, ["unit"] = "mm" };
        static JsonObject Corner(double r, double z) => new() { ["x"] = Mm(r), ["y"] = Mm(z) };

        var last = Corner(4.0, 0.0);
        last["y"] = new JsonObject { ["expression"] = "-k * cellSize", ["unit"] = "mm" };
        last["count"] = new JsonObject { ["value"] = 2, ["unit"] = "1" };
        last["index"] = "k";

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["fields"]![0]!["solve3d"]!["electrodes"]![0]!["vertices"] = run
            ? new JsonArray(Corner(4.0, -2.0), Corner(6.0, -2.0), Corner(6.0, 0.0), last)
            : new JsonArray(Corner(4.0, -2.0), Corner(6.0, -2.0), Corner(6.0, -2.0), Corner(4.0, 0.0));
        File.WriteAllText(path, model.ToJsonString());

        Assert.NotNull(ElectrodeCommand.List(path).Electrodes[0].LowMm);
        Assert.Empty(ElectrodeCommand.List(path).Electrodes[0].Faces);
        Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(path, "arc", "bore", 0.5));
    }

    /// <summary>The mirror image of a part of a ring is resized as its image would be, whichever side of it goes.</summary>
    /// <param name="face">The face.</param>
    [Theory]
    [InlineData("bore")]
    [InlineData("radius")]
    public void AnImageIsResizedTheOtherWayRound(string face)
    {
        const double Mirror = 100.0;

        var path = With(Ring("z", 0.0, 80.0));
        var model = JsonNode.Parse(File.ReadAllText(path))!;
        model["fields"]![0]!["solve3d"]!["reflectAboutX"] = new JsonObject { ["value"] = Mirror, ["unit"] = "mm" };
        File.WriteAllText(path, model.ToJsonString());

        var declared = ElectrodeCommand.Find(path, "arc", 0)!;
        Assert.Equal(Mirror, declared.MirrorXMm!.Value, 1e-9);
        double[] low = [.. declared.LowMm!], high = [.. declared.HighMm!];
        double[] Image(double x, double[] of) => [(2.0 * Mirror) - x, of[1], of[2]];
        var step = new ElectrodeStep('r', 0.5, [0.0, 0.0, 0.0]) { Face = face };
        var went = 0;

        foreach (var x in new[] { low[0], high[0] })
        {
            var own = ElectrodeHandles.Grown(declared, "arc", step, low, high, [x, high[1], high[2]]);
            var image = ElectrodeHandles.Grown(declared, "arc", step, Image(high[0], low), Image(low[0], high), Image(x, high));

            Assert.Equal((2.0 * Mirror) - own[0], image[0], 1e-9);
            went += Math.Abs(own[0] - x) > 1e-6 ? 1 : 0;
        }

        // One end of it only, or the image could not be told from the electrode.
        Assert.Equal(1, went);
    }

    /// <summary>Made into a row across its own axis, each stands beside the one before: an axis nobody placed is at zero and not nowhere.</summary>
    [Fact]
    public void ARowOfThemGoesAcross()
    {
        var path = With(Ring());
        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var ring = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!.AsObject();
        Assert.True(ring.Remove("centerY"));
        File.WriteAllText(path, model.ToJsonString());

        var (text, outcome) = ElectrodeCommand.Repeat(path, "arc", new ElectrodeRow(2, [0.0, 16.0, 0.0]));
        File.WriteAllText(path, text);
        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        var parts = ModelValidator.Validate(ModelJson.Parse(text)).Model!.Fields.SelectMany(f => f.Solve3D?.Electrodes ?? []).Where(e => e.Name.StartsWith("arc-", StringComparison.Ordinal)).ToList();
        Assert.Equal([0.0, 0.016], parts.Select(e => Math.Round(e.CenterY, 12)));
    }

    /// <summary>A bore closed by a drag goes no further than the axis, and nor does its handle.</summary>
    [Fact]
    public void TheHandleOfABoreStopsAtTheAxis()
    {
        var path = With(Ring());
        var scene = ViewportCommand.Execute(path);
        double[] matrix = [.. new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High)];
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == "arc");
        var declared = ElectrodeCommand.Find(path, "arc", holding.Element)!;

        ElectrodeHandle Bore(double mm) => ElectrodeHandles.Of(scene, null, holding, declared, new ElectrodeStep(' ', mm, [0.0, 0.0, 0.0]) { Face = "bore" }, matrix, Wide, High).Single(h => h.Face == "bore");

        var (closed, past) = (Bore(4.0), Bore(6.0));
        Assert.Equal((closed.XPx, closed.YPx), (past.XPx, past.YPx));
        Assert.NotEqual((Bore(3.0).XPx, Bore(3.0).YPx), (closed.XPx, closed.YPx));
    }
}
