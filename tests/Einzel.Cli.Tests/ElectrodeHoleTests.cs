using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel electrode cut</c> and <c>fill</c>: a hole right through an electrode, which goes where the electrode does.</summary>
public sealed class ElectrodeHoleTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-hole").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    private string New(string template)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");

        ProjectCommands.New(path, "template", template);
        return path;
    }

    private static void Do(string path, (string Text, ElectrodeEditOutcome Outcome) edit)
    {
        Assert.True(edit.Outcome.Applied, string.Join("; ", edit.Outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, edit.Text);
    }

    private static CompiledModel Read(string path)
    {
        var read = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => $"{e.Path} {e.Constraint}")));
        return read.Model!;
    }

    // Whether the metal is the box between two corners less a hole through it about a place, asked of points in it and round it.
    private static void HoldsTo(string path, double[] low, double[] high, int through, double[] at, Func<double, double, bool> hole)
    {
        var metal = Read(path).Fields[0].Solve3D!.Electrodes.Single();
        int[] across = [.. Enumerable.Range(0, 3).Where(a => a != through)];
        var random = new Random(11);
        var (open, solid) = (0, 0);

        for (var i = 0; i < 6000; i++)
        {
            double[] p = [.. Enumerable.Range(0, 3).Select(a => low[a] - 0.5 + ((high[a] - low[a] + 1.0) * random.NextDouble()))];
            var inBox = Enumerable.Range(0, 3).All(a => p[a] > low[a] && p[a] < high[a]);
            var inHole = hole(p[across[0]] - at[across[0]], p[across[1]] - at[across[1]]);

            Assert.Equal(inBox && !inHole, metal.SignedDistance(1e-3 * p[0], 1e-3 * p[1], 1e-3 * p[2]) < 0.0);
            open += inBox && inHole ? 1 : 0;
            solid += inBox && !inHole ? 1 : 0;
        }

        Assert.True(open > 50 && solid > 50, $"{open} points in the hole and {solid} in the metal");
    }

    /// <summary>A hole of either kind goes right through along the axis asked for, and stays there and open when the plate is moved and made thicker.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public void ItGoesRightThroughAndWithThePlate(int through, bool round)
    {
        // The plate is 35 to 65, 9 to 13 and -9 to 9 mm.
        var path = New("empty-3d-box");
        double[] low = [35, 9, -9], high = [65, 13, 9], at = [48, 11.5, 2];
        double[] size = [round ? 0.8 : 1.5, round ? 0.8 : 2.5];
        var axis = "xyz"[through].ToString();

        Func<double, double, bool> hole = round ? (a, b) => (a * a) + (b * b) < 0.64 : (a, b) => Math.Abs(a) < 0.75 && Math.Abs(b) < 1.25;

        // Off the middle, so that a hole written from the wrong place would be in another.
        Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = round ? 0.8 : null, SizeMm = round ? null : size, Through = axis, AtMm = at }));
        Enlarged();
        HoldsTo(path, low, high, through, at, hole);

        // Past both faces, and not only up to them.
        var open = Read(path).Fields[0].Solve3D!.Electrodes.Single().Holes.Single().Bounds;
        double[] from = [open.MinX, open.MinY, open.MinZ], to = [open.MaxX, open.MaxY, open.MaxZ];
        Assert.True(1e3 * from[through] < low[through] - 0.5 && 1e3 * to[through] > high[through] + 0.5, $"{from[through]} to {to[through]}");

        Do(path, ElectrodeCommand.Move(path, "plate", [3.0, -2.0, 1.0]));
        (low, high, at) = ([38, 7, -8], [68, 11, 10], [51, 9.5, 3]);
        HoldsTo(path, low, high, through, at, hole);

        // Thicker along the way it goes: the settings a person would change, and not only the command that looks for holes.
        Assert.Equal(0, Program.Main(["outline", path, "--set", $"plateSize{axis.ToUpperInvariant()}={high[through] - low[through] + 6.0}"]));
        (low[through], high[through]) = (low[through] - 3.0, high[through] + 3.0);
        HoldsTo(path, low, high, through, at, hole);

        void Enlarged()
        {
            // Made larger so that points fall in it, by its own settings.
            foreach (var setting in ModelJson.Parse(File.ReadAllText(path)).Parameters!.Where(p => p.Key.StartsWith("plateHole", StringComparison.Ordinal) && (p.Key.Contains("Radius", StringComparison.Ordinal) || p.Key.Contains("Size", StringComparison.Ordinal))))
            {
                Assert.Equal(0, Program.Main(["outline", path, "--set", $"{setting.Key}={setting.Value.Value * 2.0}"]));
            }

            hole = round ? (a, b) => (a * a) + (b * b) < 2.56 : (a, b) => Math.Abs(a) < 1.5 && Math.Abs(b) < 2.5;
        }
    }

    /// <summary>With nothing but a radius it goes the thin way and where the ions meet the plate, and they go through a plate that had stopped them.</summary>
    [Fact]
    public void LeftToItselfItIsWhereTheIonsGo()
    {
        var path = New("empty-3d-box");

        foreach (var set in new[] { "plateSizeX=2", "plateSizeY=24", "plateCenterY=5" })
        {
            Assert.Equal(0, Program.Main(["outline", path, "--set", set]));
        }

        Assert.False(Arrives(path));

        var place = ElectrodeCommand.SuggestHole(path, "plate", 0)!;
        Assert.Equal("x", place.Through);
        Assert.Equal([50.0, 0.0, 0.0], place.AtMm);
        Assert.Equal([24.0, 18.0], place.AcrossMm.Select(v => Math.Round(v, 9)));

        Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 4.0 }));
        Assert.True(Arrives(path));

        // Along a way the ions do not go it is through the middle, and so is one in a plate they miss.
        Assert.Equal([50.0, 5.0, 0.0], ElectrodeCommand.SuggestHole(path, "plate", 0, "y")!.AtMm);
        Assert.Equal([50.0, 11.0, 0.0], ElectrodeCommand.SuggestHole(New("empty-3d-box"), "plate", 0, "x")!.AtMm);

        // They set off from 5 mm, away from a plate behind them.
        Assert.Equal(0, Program.Main(["outline", path, "--set", "plateCenterX=2"]));
        Assert.Equal([2.0, 5.0, 0.0], ElectrodeCommand.SuggestHole(path, "plate", 0, "x")!.AtMm);
    }

    /// <summary>A second hole has settings of its own, and filling them in again leaves the document there was.</summary>
    [Fact]
    public void FilledInItIsAsItWas()
    {
        var path = New("empty-3d-box");
        Do(path, ElectrodeCommand.Move(path, "plate", [0.5, 0.0, 0.0]));
        var before = File.ReadAllText(path);

        Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 2.0 }));
        var one = File.ReadAllText(path);

        Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { SizeMm = [2.0, 3.0], AtMm = [60.0, 11.0, 0.0] }));
        Assert.Equal(2, ElectrodeCommand.List(path).Electrodes.Single().Holes);
        Assert.Equal(2, Read(path).Fields[0].Solve3D!.Electrodes.Single().Holes.Count);
        Assert.Contains("say which", Refused(() => ElectrodeCommand.Fill(path, "plate")).Suggestion, StringComparison.Ordinal);
        Assert.Contains("no hole 3", Refused(() => ElectrodeCommand.Fill(path, "plate", 3)).Constraint, StringComparison.Ordinal);

        Do(path, ElectrodeCommand.Fill(path, "plate", 2));
        Assert.Equal(one, File.ReadAllText(path));
        Do(path, ElectrodeCommand.Fill(path, "plate"));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Contains("no hole cut", Refused(() => ElectrodeCommand.Fill(path, "plate")).Constraint, StringComparison.Ordinal);
    }

    /// <summary>An electrode placed by numbers and not formulas has its hole placed by numbers and settings, and a move takes both.</summary>
    [Fact]
    public void OnePlacedByNumbersCarriesItToo()
    {
        var path = New("empty-3d-box");
        var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();

        model["fields"]![0]!["solve3d"]!["electrodes"] = JsonNode.Parse("""
            [{ "name": "block", "shape": "box", "potential": { "value": 0, "unit": "V" },
               "minX": { "value": 49, "unit": "mm" }, "maxX": { "value": 55, "unit": "mm" }, "minY": { "value": 4, "unit": "mm" },
               "maxY": { "value": 9, "unit": "mm" }, "minZ": { "value": -2, "unit": "mm" }, "maxZ": { "value": 1, "unit": "mm" } }]
            """);
        File.WriteAllText(path, model.ToJsonString());

        Do(path, ElectrodeCommand.Cut(path, "block", new NewHole { RadiusMm = 1.5, AtMm = [51.0, 6.0, 0.0] }));

        // It is carried past both faces: a hole that ends on one is closed there by a rounding.
        var hole = Read(path).Fields[0].Solve3D!.Electrodes.Single().Holes.Single().Bounds;
        Assert.True(hole.MinZ < -0.003 && hole.MaxZ > 0.002, $"{hole.MinZ} to {hole.MaxZ}");
        HoldsTo(path, [49, 4, -2], [55, 9, 1], 2, [51, 6, 0], (a, b) => (a * a) + (b * b) < 2.25);

        Do(path, ElectrodeCommand.Move(path, "block", [2.0, 1.0, 3.0]));
        HoldsTo(path, [51, 5, 1], [57, 10, 4], 2, [53, 7, 3], (a, b) => (a * a) + (b * b) < 2.25);

        Do(path, ElectrodeCommand.Resize(path, "block", "high-z", 4.0));
        HoldsTo(path, [51, 5, 1], [57, 10, 8], 2, [53, 7, 3], (a, b) => (a * a) + (b * b) < 2.25);
    }

    /// <summary>In a cross-section it is a hole seen end on, and a ring says that its hole is its bore.</summary>
    [Fact]
    public void InACrossSectionItGoesAlongZ()
    {
        var path = New("empty-flat-box");
        var plate = ElectrodeCommand.List(path).Electrodes.Single();
        double[] middle = [0.5 * (plate.LowMm![0] + plate.HighMm![0]), 0.5 * (plate.LowMm[1] + plate.HighMm[1])];

        Assert.Equal("z", plate.Cuts);
        Do(path, ElectrodeCommand.Cut(path, plate.Name, new NewHole { RadiusMm = 0.7, AtMm = [middle[0] + 1.0, middle[1]] }));

        var cut = Read(path).Fields[0].Solve!.Electrodes.Single();
        Assert.False(cut.Contains(1e-3 * (middle[0] + 1.6), 1e-3 * middle[1]));
        Assert.True(cut.Contains(1e-3 * (middle[0] + 1.8), 1e-3 * middle[1]));
        Assert.True(cut.Contains(1e-3 * (middle[0] + 0.2), 1e-3 * middle[1]));

        Assert.Contains("along z", Refused(() => ElectrodeCommand.Cut(path, plate.Name, new NewHole { RadiusMm = 0.7, Through = "x" })).Constraint, StringComparison.Ordinal);

        var rings = New("empty-round-box");
        var ring = ElectrodeCommand.List(rings).Electrodes.Single();
        Assert.Equal(string.Empty, ring.Cuts);
        Assert.Contains("its bore", Refused(() => ElectrodeCommand.Cut(rings, ring.Name, new NewHole { RadiusMm = 0.7 })).Constraint, StringComparison.Ordinal);
    }

    /// <summary>An electrode whose middle or end is a bare 0 is cut like any other: the format adds no bare number to a length.</summary>
    [Theory]
    [InlineData("0", "plateSizeZ")]
    [InlineData("-plateSizeZ", "0")]
    [InlineData("-plateSizeZ / 2", "plateSizeZ / 2")]
    public void OneAtABareZeroIsCutToo(string low, string high)
    {
        foreach (var through in new[] { "y", "z" })
        {
            var path = New("empty-3d-box");
            var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            var plate = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!;

            (plate["minZ"], plate["maxZ"]) = (new JsonObject { ["expression"] = low }, new JsonObject { ["expression"] = high });
            File.WriteAllText(path, model.ToJsonString());

            Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 1.0, Through = through }));

            var metal = Read(path).Fields[0].Solve3D!.Electrodes.Single();
            Assert.True(metal.SignedDistance(0.05, 0.011, 0.5 * (metal.Bounds.MinZ + metal.Bounds.MaxZ)) > 0.0);
        }
    }

    /// <summary>
    /// An electrode moved along by a term after its half size is cut in its own middle. The term was read as part of the size, and the hole
    /// went where the electrode would have been without it.
    /// </summary>
    [Theory]
    [InlineData("plateCenterX - plateSizeX / 2 + plateSizeY", "plateCenterX + plateSizeX / 2 + plateSizeY")]
    [InlineData("plateCenterX - plateSizeX / 2 - plateSizeY", "plateCenterX + plateSizeX / 2 - plateSizeY")]
    [InlineData("plateCenterX - (plateSizeX + plateSizeX) / 4", "plateCenterX + (plateSizeX + plateSizeX) / 4")]
    public void OneMovedAlongIsCutInItsOwnMiddle(string low, string high)
    {
        var path = New("empty-3d-box");
        var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        var plate = model["fields"]![0]!["solve3d"]!["electrodes"]![0]!;

        (plate["minX"], plate["maxX"]) = (new JsonObject { ["expression"] = low }, new JsonObject { ["expression"] = high });
        File.WriteAllText(path, model.ToJsonString());

        Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 0.4, Through = "z" }));

        var metal = Read(path).Fields[0].Solve3D!.Electrodes.Single();
        var (middle, y) = (0.5 * (metal.Bounds.MinX + metal.Bounds.MaxX), 0.5 * (metal.Bounds.MinY + metal.Bounds.MaxY));
        Assert.True(metal.SignedDistance(middle, y, 0.0) > 0.0);
        Assert.True(metal.SignedDistance(middle + 0.0005, y, 0.0) < 0.0);
    }

    /// <summary>A rod about the axis is cut across, where the bare 0 is its center.</summary>
    [Fact]
    public void ARodAboutTheAxisIsCutAcross()
    {
        var path = New("empty-3d-box");
        var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();

        model["fields"]![0]!["solve3d"]!["electrodes"] = JsonNode.Parse("""
            [{ "name": "rod", "shape": "cylinder", "axis": "x", "potential": { "value": 0, "unit": "V" }, "radius": { "expression": "plateSizeY" },
               "centerX": { "expression": "plateCenterX" }, "centerY": { "expression": "0" }, "centerZ": { "expression": "0" },
               "lower": { "expression": "plateCenterX - plateSizeX / 2" }, "upper": { "expression": "plateCenterX + plateSizeX / 2" } }]
            """);
        File.WriteAllText(path, model.ToJsonString());

        Do(path, ElectrodeCommand.Cut(path, "rod", new NewHole { RadiusMm = 1.0, Through = "y", AtMm = [52.0, 0.0, 0.5] }));
        Do(path, ElectrodeCommand.Cut(path, "rod", new NewHole { RadiusMm = 1.0, Through = "x" }));

        var metal = Read(path).Fields[0].Solve3D!.Electrodes.Single();
        Assert.All(Enumerable.Range(-3, 7), y => Assert.True(metal.SignedDistance(0.052, 1.3e-3 * y, 0.0005) > 0.0));
        Assert.All(Enumerable.Range(36, 29), x => Assert.True(metal.SignedDistance(1e-3 * x, 0.0, 0.0) > 0.0));
        Assert.True(metal.SignedDistance(0.05, 0.002, 0.0) < 0.0);
    }

    /// <summary>The copies of a shape that says no middle can be cut only where they are all in one place.</summary>
    [Fact]
    public void CopiesInDifferentPlacesAreNotCutInOne()
    {
        var path = New("empty-3d-box");
        var model = JsonNode.Parse(File.ReadAllText(path), null, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();

        model["fields"]![0]!["solve3d"]!["electrodes"] = JsonNode.Parse("""
            [{ "name": "wedge", "shape": "prism", "axis": "z", "potential": { "value": 0, "unit": "V" },
               "lower": { "value": -5, "unit": "mm" }, "upper": { "value": 5, "unit": "mm" },
               "vertices": [{ "x": { "value": 20, "unit": "mm" }, "y": { "value": 4, "unit": "mm" } }, { "x": { "value": 28, "unit": "mm" }, "y": { "value": 4, "unit": "mm" } },
                            { "x": { "value": 20, "unit": "mm" }, "y": { "value": 12, "unit": "mm" } }] }]
            """);
        File.WriteAllText(path, model.ToJsonString());
        Do(path, ElectrodeCommand.Repeat(path, "wedge", new ElectrodeRow(3, [12.0, 0.0, 0.0])));

        Assert.Contains("different places along x", Refused(() => ElectrodeCommand.Cut(path, "wedge", new NewHole { RadiusMm = 0.5, Through = "z", AtMm = [22.0, 6.0, 0.0] })).Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// A hole beside the metal is refused where the metal does not fill its box, and one left to itself is put where there is some. The swept
    /// rod of a C-trap was cut 5 mm from its metal, and the file said that it had a hole.
    /// </summary>
    [Fact]
    public void OneThatTouchesNoMetalIsRefused()
    {
        var path = New("c-trap");
        var error = Refused(() => ElectrodeCommand.Cut(path, "rodOuter", new NewHole { RadiusMm = 0.5, Through = "z", AtMm = [13.0, 13.0, 0.0] }));
        Assert.Contains("touch no metal", error.Constraint, StringComparison.Ordinal);

        var before = Read(path).Fields[0].Solve3D!.Electrodes.Single(e => e.Name == "rodOuter");
        var place = ElectrodeCommand.SuggestHole(path, "rodOuter", 0, "z")!;
        Assert.True(before.SignedDistance(1e-3 * place.AtMm[0], 1e-3 * place.AtMm[1], 1e-3 * place.AtMm[2]) < 0.0);

        Do(path, ElectrodeCommand.Cut(path, "rodOuter", new NewHole { RadiusMm = 0.5, Through = "z" }));
        var after = Read(path).Fields[0].Solve3D!.Electrodes.Single(e => e.Name == "rodOuter");
        Assert.True(after.SignedDistance(1e-3 * place.AtMm[0], 1e-3 * place.AtMm[1], 1e-3 * place.AtMm[2]) > 0.0);

        // In a hole already there, there is none to touch either, and round it there is.
        Assert.Contains("touch no metal", Refused(() => ElectrodeCommand.Cut(path, "rodOuter", new NewHole { RadiusMm = 0.3, Through = "z", AtMm = place.AtMm })).Constraint, StringComparison.Ordinal);
        Do(path, ElectrodeCommand.Cut(path, "rodOuter", new NewHole { RadiusMm = 0.6, Through = "z", AtMm = place.AtMm }));
    }

    /// <summary>A plate that is solid out to its outside has no bore to widen, and the way to give it one is said and works.</summary>
    [Fact]
    public void ASolidPlateAboutTheAxisSaysHowToGiveItABore()
    {
        var path = New("empty-round-box");
        Do(path, ElectrodeCommand.Add(path, new NewElectrode("rectangle", [80.0]) { Name = "cap", SizeMm = [2.0], InnerMm = 0.0, OuterMm = 8.0 }));

        var error = Refused(() => ElectrodeCommand.Cut(path, "cap", new NewHole { RadiusMm = 1.0 }));
        Assert.Contains("--inner-mm", error.Suggestion, StringComparison.Ordinal);

        var trap = New("paul-trap");
        Assert.Contains("outline", Refused(() => ElectrodeCommand.Cut(trap, "ring", new NewHole { RadiusMm = 1.0 })).Suggestion, StringComparison.Ordinal);
    }

    /// <summary>What is no hole is refused with what to do about it.</summary>
    [Fact]
    public void WhatCannotBeCutSaysSo()
    {
        var path = New("empty-3d-box");
        string Why(NewHole hole) => Refused(() => ElectrodeCommand.Cut(path, "plate", hole)).Constraint;

        Assert.Contains("round and has a radius", Why(new NewHole()), StringComparison.Ordinal);
        Assert.Contains("round and has a radius", Why(new NewHole { RadiusMm = 1.0, SizeMm = [1.0, 1.0] }), StringComparison.Ordinal);
        Assert.Contains("positive length", Why(new NewHole { RadiusMm = 0.0 }), StringComparison.Ordinal);
        Assert.Contains("two sizes", Why(new NewHole { SizeMm = [1.0, -1.0] }), StringComparison.Ordinal);
        Assert.Contains("two sizes", Why(new NewHole { SizeMm = [1.0, 1.0, 1.0] }), StringComparison.Ordinal);
        Assert.Contains("x, y or z", Why(new NewHole { RadiusMm = 1.0, Through = "w" }), StringComparison.Ordinal);
        Assert.Contains("3 numbers", Why(new NewHole { RadiusMm = 1.0, AtMm = [50.0, 0.0] }), StringComparison.Ordinal);
        // A slot whose middle is outside still opens the edge it reaches over, by its own size and no more.
        Assert.True(ElectrodeCommand.Cut(path, "plate", new NewHole { SizeMm = [4.0, 1.0], AtMm = [34.0, 11.0, 0.0], Through = "y" }).Outcome.Applied);
        Assert.Contains("would miss", Why(new NewHole { SizeMm = [1.0, 4.0], AtMm = [34.0, 11.0, 0.0], Through = "y" }), StringComparison.Ordinal);
        Assert.Contains("would miss", Why(new NewHole { RadiusMm = 1.0, AtMm = [33.9, 11.0, 0.0] }), StringComparison.Ordinal);

        Assert.Contains("would miss", Why(new NewHole { RadiusMm = 1.0, AtMm = [66.1, 11.0, 0.0] }), StringComparison.Ordinal);

        // One that takes the whole of it leaves nothing, and the file as it was.
        var (_, all) = ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 40.0 });
        Assert.False(all.Applied);
        Assert.Contains("nothing would be left", all.Errors[0].Constraint, StringComparison.Ordinal);
        Assert.Contains("smaller", all.Errors[0].Suggestion, StringComparison.Ordinal);

        Do(path, ElectrodeCommand.Turn(path, "plate", "z", 10.0));
        Assert.Contains("turned", Why(new NewHole { RadiusMm = 1.0 }), StringComparison.Ordinal);
    }

    private bool Arrives(string path) =>
        RunCommand.Execute(path, new Project.ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!.FinalPositionMm[0] > 90.0;

    private static EinzelError Refused(Action act) => Assert.Throws<EinzelException>(act).Error;

    /// <summary>
    /// Every electrode of every shipped device can be cut along the axes it is said to and is refused along the others, and cutting one changes no
    /// other: each copy of a set has a hole in the same place of it.
    /// </summary>
    /// <param name="template">The device.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void EachIsCutWhereItIsSaidTo(string template)
    {
        var path = New(template);
        var before = File.ReadAllText(path);
        var were = ElectrodeCommand.List(path).Electrodes;

        foreach (var electrode in were)
        {
            foreach (var through in "xyz")
            {
                File.WriteAllText(path, before);

                if (!electrode.Cuts.Contains(through, StringComparison.Ordinal))
                {
                    Assert.True(Refused(() => ElectrodeCommand.Cut(path, electrode.Name, new NewHole { RadiusMm = 0.1, Through = through.ToString() }, electrode.Element)).Suggestion!.Length > 0);
                    continue;
                }

                var place = ElectrodeCommand.SuggestHole(path, electrode.Name, electrode.Element, through.ToString())!;
                (string Text, ElectrodeEditOutcome Outcome) edit;

                try
                {
                    edit = ElectrodeCommand.Cut(path, electrode.Name, new NewHole { RadiusMm = 0.2 * place.AcrossMm.Min(), Through = through.ToString() }, electrode.Element);
                }
                catch (EinzelException copies) when (copies.Error.Constraint.Contains("different places", StringComparison.Ordinal))
                {
                    output.WriteLine($"{electrode.Name} along {through}: {copies.Error.Constraint}");
                    continue;
                }

                Do(path, edit);

                Assert.Equal(
                    were.Select(e => (e.Name, e.Element, e.Holes + (ReferenceEquals(e, electrode) ? 1 : 0))),
                    ElectrodeCommand.List(path).Electrodes.Select(e => (e.Name, e.Element, e.Holes)));

                // Every copy is open where the first one is, taken from its own middle.
                var solved = Read(path).Fields[electrode.Element]!;

                if (solved.Solve3D is { } volume)
                {
                    var metal = volume.Electrodes.Where(e => e.Name == electrode.Name || e.Name.StartsWith(electrode.Name + "-", StringComparison.Ordinal)).ToList();
                    Assert.Equal(electrode.Copies, metal.Count);
                    Assert.All(metal, m => Assert.True(m.SignedDistance(
                        0.5 * (m.Bounds.MinX + m.Bounds.MaxX) + Off(0), 0.5 * (m.Bounds.MinY + m.Bounds.MaxY) + Off(1), 0.5 * (m.Bounds.MinZ + m.Bounds.MaxZ) + Off(2)) > 0.0));

                    double Off(int a) => 1e-3 * (place.AtMm[a] - (0.5 * (electrode.LowMm![a] + electrode.HighMm![a])));
                }
            }
        }
    }
}
