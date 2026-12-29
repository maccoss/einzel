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
