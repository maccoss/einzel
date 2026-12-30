using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel electrode resize</c>, and the handles the window does it by.</summary>
public sealed class ElectrodeResizeTests(ITestOutputHelper output) : IDisposable
{
    private const double Wide = 800.0;
    private const double High = 600.0;

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-resize").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    private string Model(string name)
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, "template", name);
        return path;
    }

    private string Write(string text)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        return path;
    }

    private static Dictionary<string, ParameterDocument> Settings(string text) =>
        ModelJson.Parse(text).Parameters!.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    // A cross-section with one electrode, its settings and whatever else is to use them.
    private static string Section(string settings, string electrode, string other = "") => $$"""
        { "schemaVersion": "0.35", "name": "made",
          "parameters": { "volts": { "value": 5, "unit": "V" }, {{settings}} },
          "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
          "source": { "position": { "value": [-18, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 100, "unit": "V" } },
          "fields": [ { "type": "solved2d", "solve": {
            "minX": { "value": -20, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
            "minY": { "value": -20, "unit": "mm" }, "maxY": { "value": 20, "unit": "mm" },
            "cellSize": { "value": 1, "unit": "mm" },
            "electrodes": [ { "name": "rod", "potential": { "expression": "volts" }, {{electrode}} }{{(other.Length > 0 ? ", " + other : "")}} ] } } ],
          "detector": { "planePoint": { "value": [19, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 100, "unit": "us" } } }
        """;

    private const string MiddleAndSize =
        "\"shape\": \"rectangle\", \"minX\": { \"expression\": \"place - size / 2\" }, \"maxX\": { \"expression\": \"place + size / 2\" }, "
        + "\"minY\": { \"value\": 5, \"unit\": \"mm\" }, \"maxY\": { \"value\": 8000, \"unit\": \"um\" }";

    private const string PlaceAndSize = "\"place\": { \"value\": 2, \"unit\": \"mm\" }, \"size\": { \"value\": 4, \"unit\": \"mm\" }";

    /// <summary>
    /// Every face of an electrode of each shape of each shipped device: that face goes by exactly what was
    /// asked, every other face of every electrode stays where it is.
    /// </summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void OneFaceGoesAndNothingElseDoes(string name)
    {
        var path = Model(name);
        var before = ElectrodeCommand.List(path).Electrodes;
        var (made, refused) = (0, 0);

        foreach (var electrode in before.GroupBy(e => (e.Element, e.Shape)).Select(g => g.Last()))
        {
            foreach (var face in electrode.Faces)
            {
                foreach (var grow in new[] { -0.0123, 0.0123 })
                {
                    var (text, outcome) = ElectrodeCommand.Resize(path, electrode.Name, face, grow, electrode.Element);

                    if (!outcome.Applied)
                    {
                        // Shipped electrodes touch, and some are thinner than this.
                        Assert.Matches("occupy the same space|nothing would be left", outcome.Errors[0].Constraint);
                        refused++;
                        continue;
                    }

                    made++;
                    var after = ElectrodeCommand.List(Write(text)).Electrodes;

                    foreach (var (was, now) in before.Zip(after))
                    {
                        Assert.Equal(was.Name, now.Name);
                        Assert.Equal(was.Parts.Count, now.Parts.Count);
                        var mine = was.Name == electrode.Name && was.Element == electrode.Element;

                        foreach (var (a, b) in was.Parts.Zip(now.Parts))
                        {
                            for (var axis = 0; axis < a.Low.Length; axis++)
                            {
                                var letter = "xyz"[axis];
                                var round = mine && face == ElectrodeCommand.Radius && !electrode.Faces.Contains("low-" + letter);

                                Assert.Equal(a.Low[axis] - (round || (mine && face == "low-" + letter) ? grow : 0.0), b.Low[axis], 1e-9);
                                Assert.Equal(a.High[axis] + (round || (mine && face == "high-" + letter) ? grow : 0.0), b.High[axis], 1e-9);
                            }
                        }
                    }
                }
            }
        }

        output.WriteLine($"{name}: {made} made, {refused} refused");
        Assert.True(made > 0 || before.All(e => e.Faces.Count == 0), "nothing was resized");
    }

    /// <summary>
    /// A size written as a middle and a length is changed through both, which are what a person knows it by,
    /// and the other end stays.
    /// </summary>
    [Theory]
    [InlineData("high-x", 1.0, 5.0, 2.5)]
    [InlineData("low-x", 1.0, 5.0, 1.5)]
    [InlineData("low-x", -2.0, 2.0, 3.0)]
    public void AMiddleAndALengthGoTogether(string face, double grow, double size, double place)
    {
        var (text, outcome) = ElectrodeCommand.Resize(Write(Section(PlaceAndSize, MiddleAndSize)), "rod", face, grow);
        var settings = Settings(text);

        Assert.True(outcome.Applied);
        Assert.Equal(["place", "size", "volts"], settings.Keys.Order());
        Assert.Equal((size, place), (settings["size"].Value, settings["place"].Value));
        Assert.Contains("size 4 to", outcome.Changed[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// The setting that alone gives the size is the one changed, by twice as much where it is a diameter;
    /// one that anything else uses is left alone, and the face is given a setting of its own, once.
    /// </summary>
    [Fact]
    public void ASettingSomethingElseUsesIsLeftAlone()
    {
        const string Disk = "\"shape\": \"disk\", \"centerX\": { \"value\": 0, \"unit\": \"mm\" }, \"centerY\": { \"value\": 8, \"unit\": \"mm\" }, \"radius\": { \"expression\": \"across / 2\" }";
        const string Across = "\"across\": { \"value\": 0.4, \"unit\": \"cm\" }";

        var alone = Settings(ElectrodeCommand.Resize(Write(Section(Across, Disk)), "rod", "radius", 0.5).Text);
        Assert.Equal(0.5, alone["across"].Value);
        Assert.Equal(2, alone.Count);

        var other = "{ \"name\": \"other\", \"potential\": { \"expression\": \"volts\" }, " + Disk.Replace("\"value\": 8", "\"value\": -8", StringComparison.Ordinal) + " }";
        var path = Write(Section(Across, Disk, other));

        foreach (var (grow, total) in new[] { (0.5, 0.5), (-0.7, -0.2) })
        {
            File.WriteAllText(path, ElectrodeCommand.Resize(path, "rod", "radius", grow).Text);
            var settings = Settings(File.ReadAllText(path));

            Assert.Equal((0.4, total), (settings["across"].Value, settings["rodGrowRadius"].Value));
            Assert.Equal(3, settings.Count);
        }

        // A size used by both, and a middle of its own: neither end can go by the middle alone.
        var pair = Write(Section(PlaceAndSize, MiddleAndSize, "{ \"name\": \"other\", \"potential\": { \"expression\": \"volts\" }, \"shape\": \"disk\", \"centerX\": { \"value\": 0, \"unit\": \"mm\" }, \"centerY\": { \"value\": -8, \"unit\": \"mm\" }, \"radius\": { \"expression\": \"size / 2\" } }"));
        File.WriteAllText(pair, ElectrodeCommand.Resize(pair, "rod", "low-x", 1.0).Text);
        File.WriteAllText(pair, ElectrodeCommand.Resize(pair, "rod", "low-x", 1.0).Text);
        var kept = Settings(File.ReadAllText(pair));
        Assert.Equal((2.0, 4.0, 2.0), (kept["place"].Value, kept["size"].Value, kept["rodGrowLowX"].Value));
        Assert.Equal((-2.0, 4.0), (ElectrodeCommand.Find(pair, "rod", 0)!.LowMm![0], ElectrodeCommand.Find(pair, "rod", 0)!.HighMm![0]));

        // The middle and what the first face was grown by would give the other face its change between them, and neither is for that.
        var both = Settings(ElectrodeCommand.Resize(pair, "rod", "high-x", 1.0).Text);
        Assert.Equal((2.0, 2.0, 1.0), (both["place"].Value, both["rodGrowLowX"].Value, both["rodGrowHighX"].Value));
    }

    /// <summary>A setting that stops having an effect part of the way is not the one that sets the size.</summary>
    [Fact]
    public void ASettingWithAStopIsNotChanged()
    {
        const string Stopped = "\"shape\": \"rectangle\", \"minX\": { \"value\": 0, \"unit\": \"mm\" }, \"maxX\": { \"expression\": \"min(size, stop)\" }, "
            + "\"minY\": { \"value\": 5, \"unit\": \"mm\" }, \"maxY\": { \"value\": 8, \"unit\": \"mm\" }";
        var path = Write(Section("\"size\": { \"value\": 4, \"unit\": \"mm\" }, \"stop\": { \"value\": 6, \"unit\": \"mm\" }", Stopped));
        var (text, _) = ElectrodeCommand.Resize(path, "rod", "high-x", 5.0);

        Assert.Equal((4.0, 5.0), (Settings(text)["size"].Value, Settings(text)["rodGrowHighX"].Value));
        Assert.Equal(9.0, ElectrodeCommand.Find(Write(text), "rod", 0)!.HighMm![0], 1e-9);
    }

    /// <summary>
    /// A setting that gives one copy of a set the change wanted and another copy more is not the one; and one
    /// a phase of the sequence sets would be set back.
    /// </summary>
    [Fact]
    public void EveryCopyIsAskedAndAPhasesSettingIsNot()
    {
        const string Set = "\"shape\": \"rectangle\", \"repeat\": { \"count\": { \"value\": 3, \"unit\": \"1\" } }, \"minX\": { \"expression\": \"pitch * index\" }, "
            + "\"maxX\": { \"expression\": \"pitch * index + wide * (index + 1)\" }, \"minY\": { \"value\": 5, \"unit\": \"mm\" }, \"maxY\": { \"value\": 8, \"unit\": \"mm\" }";
        var path = Write(Section("\"pitch\": { \"value\": 6, \"unit\": \"mm\" }, \"wide\": { \"value\": 1, \"unit\": \"mm\" }", Set));
        var (text, outcome) = ElectrodeCommand.Resize(path, "rod-1", "high-x", 0.5);

        Assert.Equal((1.0, 0.5, 3), (Settings(text)["wide"].Value, Settings(text)["rodGrowHighX"].Value, outcome.Copies));
        Assert.Equal([1.5, 8.5, 15.5], ElectrodeCommand.Find(Write(text), "rod", 0)!.Parts.Select(p => Math.Round(p.High[0], 9)));

        var plain = Section(PlaceAndSize, MiddleAndSize);
        var phased = plain.Replace(
            "\"transport\":", "\"sequence\": [ { \"name\": \"a\", \"duration\": { \"value\": 50, \"unit\": \"us\" }, \"set\": { \"size\": { \"value\": 5, \"unit\": \"mm\" } } } ], \"transport\":", StringComparison.Ordinal);
        Assert.Equal(4.0, Settings(ElectrodeCommand.Resize(Write(phased), "rod", "high-x", 1.0).Text)["size"].Value);
    }

    private const string Plate = "\"shape\": \"rectangle\", \"minX\": { \"value\": -2, \"unit\": \"mm\" }, \"maxX\": { \"value\": 2, \"unit\": \"mm\" }, "
        + "\"minY\": { \"value\": 2, \"unit\": \"mm\" }, \"maxY\": { \"value\": 9, \"unit\": \"mm\" }";

    private static string Slot(string minX, string maxX) => ", \"subtract\": [ { \"shape\": \"rectangle\", \"minX\": { " + minX + " }, \"maxX\": { " + maxX + " }, "
        + "\"minY\": { \"value\": 4, \"unit\": \"mm\" }, \"maxY\": { \"value\": 6, \"unit\": \"mm\" } } ]";

    private static CompiledElectrode Compiled(string text) =>
        ModelValidator.Validate(ModelJson.Parse(text)).Model!.Fields[0].Solve!.Electrodes.Single(e => e.Name == "rod");

    /// <summary>
    /// A hole that comes out at the face goes with it, however each is written, and one that does not is left: a plate made
    /// thicker had its aperture stopped up, and nothing said so.
    /// </summary>
    [Theory]
    [InlineData("\"value\": -2.5, \"unit\": \"mm\"", "\"value\": 2.5, \"unit\": \"mm\"", 2.0, 4.5, 0)]
    [InlineData("\"value\": -2.5, \"unit\": \"mm\"", "\"expression\": \"size\"", 2.0, 4.5, 1)]
    [InlineData("\"value\": -2.5, \"unit\": \"mm\"", "\"value\": 2.5, \"unit\": \"mm\"", -1.0, 1.5, 0)]
    [InlineData("\"value\": -2.5, \"unit\": \"mm\"", "\"value\": 1, \"unit\": \"mm\"", 2.0, 1.0, 0)]
    public void AHoleThatComesOutGoesWithTheFace(string low, string high, double grow, double end, int settings)
    {
        var path = Write(Section(settings == 0 ? "\"spare\": { \"value\": 1, \"unit\": \"mm\" }" : "\"size\": { \"value\": 2.5, \"unit\": \"mm\" }", Plate + Slot(low, high)));
        var (text, outcome) = ElectrodeCommand.Resize(path, "rod", "high-x", grow);
        var made = Compiled(text);

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
        Assert.Equal((-2.0, 2.0 + grow, -2.5, end), (Mm(made.MinX), Mm(made.MaxX), Mm(made.Holes[0].MinX), Mm(made.Holes[0].MaxX)));
        Assert.Equal(end > 1.0, outcome.Changed.Any(c => c.Contains("to stay open", StringComparison.Ordinal)));
        Assert.DoesNotContain(outcome.Notes, n => n.Contains("no longer does", StringComparison.Ordinal));
        Assert.Equal(2, Settings(text).Count);
        Assert.Equal(settings == 1 ? 4.5 : 1.0, Settings(text)[settings == 1 ? "size" : "spare"].Value);
    }

    private static double Mm(double meters) => Math.Round(1e3 * meters, 9);

    /// <summary>
    /// Written by the settings the metal is, the hole goes by them and no new one is made; where there has to be a new one it is in
    /// both formulas, and the next resize finds it.
    /// </summary>
    [Fact]
    public void AHoleAndItsMetalGoByOneSetting()
    {
        const string Margin = ", \"margin\": { \"value\": 0.5, \"unit\": \"mm\" }";
        var slot = Slot("\"expression\": \"place - size / 2 - margin\"", "\"expression\": \"place + size / 2 + margin\"").Replace("\"value\": 4", "\"value\": 6", StringComparison.Ordinal)
            .Replace("\"maxY\": { \"value\": 6", "\"maxY\": { \"value\": 7", StringComparison.Ordinal);
        var alone = ElectrodeCommand.Resize(Write(Section(PlaceAndSize + Margin, MiddleAndSize + slot)), "rod", "high-x", 1.0).Text;

        Assert.Equal((2.5, 5.0, 0.5, 4), (Settings(alone)["place"].Value, Settings(alone)["size"].Value, Settings(alone)["margin"].Value, Settings(alone).Count));
        Assert.Equal((0.0, 5.0, -0.5, 5.5), (Mm(Compiled(alone).MinX), Mm(Compiled(alone).MaxX), Mm(Compiled(alone).Holes[0].MinX), Mm(Compiled(alone).Holes[0].MaxX)));

        var other = "{ \"name\": \"other\", \"potential\": { \"expression\": \"volts\" }, \"shape\": \"disk\", \"centerX\": { \"value\": 0, \"unit\": \"mm\" }, \"centerY\": { \"value\": -8, \"unit\": \"mm\" }, \"radius\": { \"expression\": \"size / 2\" } }";
        var path = Write(Section(PlaceAndSize + Margin, MiddleAndSize + slot, other));

        foreach (var total in new[] { 1.0, 2.0 })
        {
            File.WriteAllText(path, ElectrodeCommand.Resize(path, "rod", "high-x", 1.0).Text);
            var made = Compiled(File.ReadAllText(path));

            Assert.Equal((total, 5), (Settings(File.ReadAllText(path))["rodGrowHighX"].Value, Settings(File.ReadAllText(path)).Count));
            Assert.Equal((4.0 + total, -0.5, 4.5 + total), (Mm(made.MaxX), Mm(made.Holes[0].MinX), Mm(made.Holes[0].MaxX)));
        }
    }

    /// <summary>The apertures of the shipped plates that have them stay open, in a volume, where each plate is made thicker.</summary>
    [Fact]
    public void AShippedApertureStaysOpen()
    {
        var path = Model("ion-processor-3d");
        var tried = 0;

        foreach (var name in new[] { "entrance", "diaphragm" })
        {
            foreach (var face in new[] { "low-z", "high-z" })
            {
                var (text, outcome) = ElectrodeCommand.Resize(path, name, face, 0.7);

                if (outcome.Applied)
                {
                    var plate = ModelValidator.Validate(ModelJson.Parse(text)).Model!.Fields[ElectrodeCommand.Find(path, name, 0)!.Element].Solve3D!.Electrodes.Single(e => e.Name == name);

                    Assert.Equal(plate.Bounds.MinZ - 0.5e-3, plate.Holes[0].Bounds.MinZ, 1e-12);
                    Assert.Equal(plate.Bounds.MaxZ + 0.5e-3, plate.Holes[0].Bounds.MaxZ, 1e-12);
                    tried++;
                }
            }
        }

        Assert.InRange(tried, 2, 4);
    }

    /// <summary>A hole in the side of something round has no end that goes with a radius, so one stopped up is said.</summary>
    [Fact]
    public void AHoleStoppedUpIsSaid()
    {
        const string Round = "\"shape\": \"disk\", \"centerX\": { \"value\": 0, \"unit\": \"mm\" }, \"centerY\": { \"value\": 6, \"unit\": \"mm\" }, \"radius\": { \"value\": 4, \"unit\": \"mm\" }";
        var path = Write(Section(PlaceAndSize, Round + Slot("\"value\": 1, \"unit\": \"mm\"", "\"value\": 5, \"unit\": \"mm\"")));

        bool Said(double grow) => ElectrodeCommand.Resize(path, "rod", "radius", grow).Outcome.Notes.Any(n => n.Contains("no longer does", StringComparison.Ordinal));

        Assert.True(Said(1.5));
        Assert.False(Said(0.5));
        Assert.False(Said(-1.0));
    }

    /// <summary>
    /// What leaves no metal is refused, a hole having taken the last of it included; a wall however thin is something left, and
    /// a sheet, which has no thickness to begin with, may be made wider.
    /// </summary>
    [Fact]
    public void NothingLeftIsRefusedAndASheetIsNot()
    {
        const string Ring = "\"shape\": \"disk\", \"centerX\": { \"value\": 0, \"unit\": \"mm\" }, \"centerY\": { \"value\": 6, \"unit\": \"mm\" }, \"radius\": { \"value\": 5, \"unit\": \"mm\" }, "
            + "\"subtract\": [ { \"shape\": \"disk\", \"centerX\": { \"value\": 0, \"unit\": \"mm\" }, \"centerY\": { \"value\": 6, \"unit\": \"mm\" }, \"radius\": { \"value\": 3, \"unit\": \"mm\" } } ]";
        var ring = Write(Section(PlaceAndSize, Ring));

        Assert.True(ElectrodeCommand.Resize(ring, "rod", "radius", -1.999).Outcome.Applied);
        Empty(ElectrodeCommand.Resize(ring, "rod", "radius", -2.0).Outcome);
        Empty(ElectrodeCommand.Resize(ring, "rod", "radius", -2.5).Outcome);

        var sheet = Write(Section(PlaceAndSize, Plate.Replace("\"value\": -2", "\"value\": 2", StringComparison.Ordinal)));
        var wider = ElectrodeCommand.Resize(sheet, "rod", "high-y", 1.0).Outcome;
        Assert.True(wider.Applied, string.Join("; ", wider.Errors));
        Empty(ElectrodeCommand.Resize(sheet, "rod", "high-y", -7.0).Outcome);

        // And in a volume: a rod bored out from end to end.
        var path = Model("segmented-quadrupole");
        var rod = ElectrodeCommand.Find(path, "mainXPlus", 0)!;
        var part = rod.Parts[0];
        var radius = 0.5 * (part.High[0] - part.Low[0]);
        var tree = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        System.Text.Json.Nodes.JsonObject At(double mm) => new() { ["value"] = mm, ["unit"] = "mm" };

        tree["fields"]![rod.Element]!["solve3d"]!["electrodes"]!.AsArray().First(e => (string?)e!["name"] == "mainXPlus")!["subtract"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
        {
            ["shape"] = "cylinder", ["axis"] = "z", ["radius"] = At(0.5 * radius),
            ["centerX"] = At(0.5 * (part.High[0] + part.Low[0])), ["centerY"] = At(0.5 * (part.High[1] + part.Low[1])), ["centerZ"] = At(0.0),
            ["lower"] = At(part.Low[2] - 0.5), ["upper"] = At(part.High[2] + 0.5),
        });
        var bored = Write(tree.ToJsonString());

        Assert.True(ElectrodeCommand.Resize(bored, "mainXPlus", "radius", -0.49 * radius).Outcome.Applied);
        Empty(ElectrodeCommand.Resize(bored, "mainXPlus", "radius", -0.6 * radius).Outcome);

        static void Empty(ElectrodeEditOutcome outcome)
        {
            Assert.False(outcome.Applied);
            Assert.Contains("nothing would be left", outcome.Errors[0].Constraint, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// What was wrong with a model before does not let a resize that leaves nothing through, whether taking the electrode away
    /// is what mends the model or something else is still wrong with it; a sheet in one may be made wider as anywhere.
    /// </summary>
    [Fact]
    public void NothingLeftIsRefusedInAModelThatIsWrongAlreadyToo()
    {
        static string Other(double volts, double minX, double maxX) => "{ \"name\": \"other" + volts + "\", \"potential\": { \"value\": " + volts + ", \"unit\": \"V\" }, "
            + Plate.Replace("\"value\": -2", "\"value\": " + minX, StringComparison.Ordinal).Replace("\"value\": 2, \"unit\": \"mm\" }, \"minY\"", "\"value\": " + maxX + ", \"unit\": \"mm\" }, \"minY\"", StringComparison.Ordinal) + " }";

        // The other plate runs through the middle of this one, and with no thickness left they would only touch.
        var overlapping = Write(Section(PlaceAndSize, Plate, Other(9, 1, 6)));
        var still = Write(Section(PlaceAndSize, Plate, Other(9, 8, 12) + ", " + Other(7, 10, 14)));

        foreach (var path in new[] { overlapping, still })
        {
            Assert.False(ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path))).IsValid);

            foreach (var grow in new[] { -4.0, -4.5 })
            {
                var gone = ElectrodeCommand.Resize(path, "rod", "high-x", grow).Outcome;
                Assert.False(gone.Applied);
                Assert.Contains("nothing would be left", Assert.Single(gone.Errors).Constraint, StringComparison.Ordinal);
            }

            // Part of the way is what mending it takes.
            Assert.True(ElectrodeCommand.Resize(path, "rod", "high-x", -3.0).Outcome.Applied);
        }

        // One written inside out is mended a step at a time too.
        var inverted = Write(Section(PlaceAndSize, Plate.Replace("\"value\": -2", "\"value\": 3", StringComparison.Ordinal)));
        Assert.True(ElectrodeCommand.Resize(inverted, "rod", "high-x", 0.5).Outcome.Applied);

        // Shrunk into its own bore, which takes it out of the way of the other.
        var ring = Write(Section(PlaceAndSize, Plate + Slot("\"value\": -9, \"unit\": \"mm\"", "\"value\": 0, \"unit\": \"mm\"")
            .Replace("\"value\": 4", "\"value\": 1", StringComparison.Ordinal).Replace("\"value\": 6", "\"value\": 10", StringComparison.Ordinal), Other(9, 1, 6)));
        var hollow = ElectrodeCommand.Resize(ring, "rod", "high-x", -2.5).Outcome;
        Assert.False(hollow.Applied);
        Assert.Contains("nothing would be left", hollow.Errors[0].Constraint, StringComparison.Ordinal);

        var sheet = Write(Section(PlaceAndSize, Plate.Replace("\"value\": -2", "\"value\": 2", StringComparison.Ordinal), Other(9, 8, 12) + ", " + Other(7, 10, 14)));
        var wider = ElectrodeCommand.Resize(sheet, "rod", "high-y", 1.0).Outcome;
        Assert.True(wider.Applied);
        Assert.DoesNotContain(wider.Errors, e => e.Constraint.Contains("nothing would be left", StringComparison.Ordinal));
    }

    /// <summary>
    /// A bore can be closed and no more: past the axis there is no metal to add, and it was written as made. What reaches the
    /// axis has no bore to resize.
    /// </summary>
    [Fact]
    public void ABoreIsNotMadeSmallerThanNothing()
    {
        string Ring(string minY, string repeat = "") => Write(Section("\"bore\": { \"value\": 4, \"unit\": \"mm\" }", Plate.Replace("\"minY\": { \"value\": 2, \"unit\": \"mm\" }", "\"minY\": { " + minY + " }", StringComparison.Ordinal) + repeat)
            .Replace("\"minX\": { \"value\": -20", "\"symmetry\": \"cylindrical\", \"minX\": { \"value\": -20", StringComparison.Ordinal)
            .Replace("\"minY\": { \"value\": -20", "\"minY\": { \"value\": 0", StringComparison.Ordinal));

        foreach (var written in new[] { "\"value\": 4, \"unit\": \"mm\"", "\"expression\": \"bore\"" })
        {
            var ring = Ring(written);
            var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(ring, "rod", "low-y", 6.0));

            Assert.Equal("/args/--grow-mm", refused.Error.Path);
            Assert.Contains("4 mm in radius", refused.Error.Constraint, StringComparison.Ordinal);
            Assert.Contains("low-y", ElectrodeCommand.Find(ring, "rod", 0)!.Faces);
            Assert.True(ElectrodeCommand.Resize(ring, "rod", "low-y", -1.0).Outcome.Applied);

            var (closed, outcome) = ElectrodeCommand.Resize(ring, "rod", "low-y", 4.0);
            Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
            Assert.Equal(0.0, ElectrodeCommand.Find(Write(closed), "rod", 0)!.LowMm![1], 1e-9);
        }

        foreach (var written in new[] { "\"value\": 0, \"unit\": \"mm\"", "\"expression\": \"0\"", "\"value\": -1, \"unit\": \"mm\"" })
        {
            var solid = Ring(written);
            Assert.Equal(["low-x", "high-x", "high-y"], ElectrodeCommand.Find(solid, "rod", 0)!.Faces);
            var none = Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(solid, "rod", "low-y", -1.0));
            Assert.Equal("/args/--face", none.Error.Path);
            Assert.DoesNotContain("low-y", none.Error.Suggestion, StringComparison.Ordinal);
            Assert.True(ElectrodeCommand.Resize(solid, "rod", "high-y", 1.0).Outcome.Applied);
        }

        // The narrowest of a set is the one that says how far.
        var set = Ring("\"expression\": \"bore * (index + 1) / 2\"", ", \"repeat\": { \"count\": { \"value\": 2, \"unit\": \"1\" } }");
        Assert.Contains("2 mm closes it", Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(set, "rod", "low-y", 3.0)).Error.Suggestion, StringComparison.Ordinal);

        // A cross-section that is not turned into rings has metal below zero.
        var plane = Write(Section(PlaceAndSize, Plate));
        File.WriteAllText(plane, ElectrodeCommand.Resize(plane, "rod", "low-y", 6.0).Text);
        Assert.Contains("low-y", ElectrodeCommand.Find(plane, "rod", 0)!.Faces);
        Assert.True(ElectrodeCommand.Resize(plane, "rod", "low-y", 1.0).Outcome.Applied);
    }

    /// <summary>
    /// A face written as a bare zero, which stands for a length only by itself, goes both ways and is found again; so does the
    /// end of a hole, and an electrode placed by one is moved.
    /// </summary>
    [Fact]
    public void AFaceWrittenAsZeroGoes()
    {
        var path = Model("ion-processor-3d");

        foreach (var name in new[] { "hpTop", "hpBottom", "hpRight", "hpLeft" })
        {
            var before = ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == name);

            foreach (var grow in new[] { -0.3, 0.1 })
            {
                var (text, outcome) = ElectrodeCommand.Resize(path, name, "low-z", grow);
                Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
                Assert.Equal(before.LowMm![2] - grow, ElectrodeCommand.Find(Write(text), name, before.Element)!.LowMm![2], 1e-9);
            }
        }

        var zero = Write(Section(PlaceAndSize, Plate.Replace("\"value\": -2, \"unit\": \"mm\"", "\"expression\": \"0\"", StringComparison.Ordinal).Replace("\"value\": 2, \"unit\": \"mm\" }, \"minY\"", "\"value\": 5, \"unit\": \"mm\" }, \"minY\"", StringComparison.Ordinal)
            + Slot("\"expression\": \"0.0\"", "\"value\": 6, \"unit\": \"mm\"")));

        foreach (var total in new[] { 1.0, 2.0 })
        {
            File.WriteAllText(zero, ElectrodeCommand.Resize(zero, "rod", "low-x", 1.0).Text);
            var made = Compiled(File.ReadAllText(zero));

            Assert.Equal((-total, -total, 4), (Mm(made.MinX), Mm(made.Holes[0].MinX), Settings(File.ReadAllText(zero)).Count));
        }

        var placed = Write(Section(PlaceAndSize, "\"shape\": \"disk\", \"centerX\": { \"expression\": \"0\" }, \"centerY\": { \"value\": 8, \"unit\": \"mm\" }, \"radius\": { \"value\": 2, \"unit\": \"mm\" }"));
        var moved = ElectrodeCommand.Move(placed, "rod", [1.5, 0.0]);
        Assert.True(moved.Outcome.Applied, string.Join("; ", moved.Outcome.Errors));
        Assert.Equal(1.5, Mm(Compiled(moved.Text).CenterX));
    }

    /// <summary>
    /// A setting an earlier move or resize was written as goes on saying what that did: two of them give a face its change
    /// between them, and one then says the electrode was moved back, which nobody did.
    /// </summary>
    [Fact]
    public void WhatAnEarlierEditWroteIsLeftAsItIs()
    {
        var path = Model("einzel-lens");

        File.WriteAllText(path, ElectrodeCommand.Move(path, "center", [1.0, 0.0]).Text);
        File.WriteAllText(path, ElectrodeCommand.Resize(path, "center", "high-x", 0.5).Text);
        var before = ElectrodeCommand.Find(path, "center", 0)!;
        var (text, outcome) = ElectrodeCommand.Resize(path, "center", "low-x", 2.0);
        var settings = Settings(text);
        var after = ElectrodeCommand.Find(Write(text), "center", 0)!;

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
        Assert.Equal((1.0, 0.5, 2.0), (settings["centerShiftX"].Value, settings["centerGrowHighX"].Value, settings["centerGrowLowX"].Value));
        Assert.Equal(before.LowMm![0] - 2.0, after.LowMm![0], 1e-9);
        Assert.Equal(before.HighMm![0], after.HighMm![0], 1e-9);
    }

    /// <summary>A turned box has its six sides; with a hole that does not turn with it it has none, and says why.</summary>
    [Fact]
    public void ATiltedBoxWithAHoleThatStaysHasNoFaces()
    {
        var found = DeviceTemplates.Names().Select(Model).SelectMany(p => ElectrodeCommand.List(p).Electrodes
            .Where(e => e.Shape == "box").Select(e => (Path: p, Electrode: e))).ToList();
        var (path, box) = found.First(f => f.Electrode.Faces.Count == 6);
        var tree = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var electrode = tree["fields"]![box.Element]!["solve3d"]!["electrodes"]!.AsArray().First(e => (string?)e!["name"] == box.Name)!;

        electrode["tiltAxis"] = "z";
        electrode["tiltHalfTurns"] = new System.Text.Json.Nodes.JsonObject { ["value"] = 0.1, ["unit"] = "1" };
        var tilted = Write(tree.ToJsonString());

        Assert.Equal(6, ElectrodeCommand.Find(tilted, box.Name, box.Element)!.Faces.Count);

        // The hole need not make sense for the box: the sides are refused before anything is worked out.
        electrode["subtract"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["shape"] = "sphere" });
        var cut = Write(tree.ToJsonString());

        Assert.Empty(ElectrodeCommand.Find(cut, box.Name, box.Element)!.Faces);
        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Resize(cut, box.Name, "high-x", 1.0, box.Element));
        Assert.Contains("does not turn with it", refused.Error.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>A handle is taken hold of from near it and not from far, the nearer of two that are close.</summary>
    [Fact]
    public void TheNearestHandleIsTakenHoldOf()
    {
        ElectrodeHandle[] two = [new("low-x", 100, 100, -10, 0), new("high-x", 110, 100, 10, 0)];

        Assert.Equal("low-x", ElectrodeHandles.At(two, 104, 100)!.Face);
        Assert.Equal("high-x", ElectrodeHandles.At(two, 106, 100)!.Face);
        Assert.Equal("low-x", ElectrodeHandles.At(two, 93, 100)!.Face);
        Assert.Null(ElectrodeHandles.At(two, 91, 100));
        Assert.Null(ElectrodeHandles.At(two, 105, 110));
    }

    /// <summary>
    /// A handle stands clear of the metal of the thinnest plate, so that there is metal left to move it by;
    /// a bore's never goes past the axis.
    /// </summary>
    [Fact]
    public void AHandleIsOffTheMetal()
    {
        var path = Model("ion-funnel");
        var scene = ViewportCommand.Execute(path);
        var matrix = new ViewportCamera(scene, ViewportPicture.Views["side"]).Matrix(Wide / High);
        var ring = ViewportElectrodes.Of(scene).Single(e => e.Name == "ring-3");
        var declared = ElectrodeCommand.Find(path, "ring-3", ring.Element)!;
        var part = declared.Parts.Single(p => p.Name == "ring-3");
        var handles = ElectrodeHandles.Of(scene, null, ring, declared, null, matrix, Wide, High).ToDictionary(h => h.Face);

        double Px(double x) => 0.5 * Wide * (1.0 + (matrix[0] * x) + matrix[12]);
        double Up(double y) => 0.5 * High * (1.0 - (matrix[5] * y) - matrix[13]);

        Assert.Equal(Px(part.Low[0]) - ElectrodeHandles.StandoffPixels, handles["low-x"].XPx, 1e-6);
        Assert.Equal(Px(part.High[0]) + ElectrodeHandles.StandoffPixels, handles["high-x"].XPx, 1e-6);
        Assert.Equal(Up(part.High[1]) - ElectrodeHandles.StandoffPixels, handles["high-y"].YPx, 1e-6);
        Assert.Equal(Up(part.Low[1]) + ElectrodeHandles.StandoffPixels, handles["low-y"].YPx, 1e-6);

        // Far enough out that the bore is a few pixels across.
        double[] small = [.. matrix.Select((v, i) => i < 12 ? 0.05 * v : v)];
        var bore = ElectrodeHandles.Of(scene, null, ring, declared, null, small, Wide, High).Single(h => h.Face == "low-y");
        Assert.InRange(bore.YPx, 0.5 * High * (1.0 - (small[5] * part.Low[1]) - small[13]), 0.5 * High * (1.0 - small[13]));
    }

    /// <summary>A face written as a number is changed as one, in its own unit.</summary>
    [Fact]
    public void ANumberIsChangedInItsOwnUnit()
    {
        var (text, _) = ElectrodeCommand.Resize(Write(Section(PlaceAndSize, MiddleAndSize)), "rod", "high-y", 0.25);

        Assert.Equal((8250.0, "um"), (ModelJson.Parse(text).Fields![0].Solve!.Electrodes![0].MaxY!.Value, ModelJson.Parse(text).Fields![0].Solve!.Electrodes![0].MaxY!.Unit));
        Assert.Equal(3, Settings(text).Count);
    }

    /// <summary>What cannot be done is refused by name, and what would leave nothing of the electrode is not applied.</summary>
    [Fact]
    public void WhatCannotBeDoneSaysWhy()
    {
        var path = Write(Section(PlaceAndSize, MiddleAndSize));

        Refused("/args/--face", "low-x, high-x, low-y, high-y", () => ElectrodeCommand.Resize(path, "rod", "radius", 1.0));
        Refused("/args/--face", "low-x, high-x, low-y, high-y", () => ElectrodeCommand.Resize(path, "rod", "high-z", 1.0));
        Refused("/args/--grow-mm", "less than zero", () => ElectrodeCommand.Resize(path, "rod", "low-x", 0.0));
        Refused("/args/--grow-mm", "less than zero", () => ElectrodeCommand.Resize(path, "rod", "low-x", double.NaN));
        Refused("/args/--name", "it declares rod", () => ElectrodeCommand.Resize(path, "rood", "low-x", 1.0));
        Assert.Contains("nothing would be left", ElectrodeCommand.Resize(path, "rod", "low-x", -4.0).Outcome.Errors[0].Constraint, StringComparison.Ordinal);
        Assert.False(ElectrodeCommand.Resize(path, "rod", "low-x", -5.0).Outcome.Applied);
        Assert.False(ElectrodeCommand.Resize(path, "rod", "low-y", -9.0).Outcome.Applied);

        static void Refused(string at, string how, Action act)
        {
            var refused = Assert.Throws<EinzelException>(act);
            Assert.Equal(at, refused.Error.Path);
            Assert.Contains(how, refused.Error.Suggestion, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Each handle stands just off its own face, the side away from the metal, and a drag of it takes that
    /// face where the mouse went: checked against the picture redrawn with the electrode resized.
    /// </summary>
    [Theory]
    [InlineData("einzel-lens", "center", "side", "low-x high-x low-y high-y")]
    [InlineData("einzel-lens", "center", "iso", "low-x high-x low-y high-y")]
    [InlineData("einzel-lens", "center", "front", "low-y high-y")]
    [InlineData("segmented-quadrupole", "mainXPlus", "iso", "low-z high-z radius")]
    [InlineData("ion-funnel", "ring-3", "close", "low-x high-x low-y high-y")]
    public void AHandleTakesItsFaceWithTheMouse(string name, string electrode, string view, string faces)
    {
        var path = Model(name);
        var scene = ViewportCommand.Execute(path);
        double[] matrix = view == "close"
            ? [2.0 * 60.0 / Wide, 0, 0, 0, 0, 2.0 * 60.0 / High, 0, 0, 0, 0, 0.001, 0, 0, 0, 0, 1]
            : [.. new ViewportCamera(scene, ViewportPicture.Views[view]).Matrix(Wide / High)];
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == electrode);
        var declared = ElectrodeCommand.Find(path, holding.Name, holding.Element)!;
        var handles = ElectrodeHandles.Of(scene, null, holding, declared, null, matrix, Wide, High).Where(h => h.Turning is null).ToList();

        output.WriteLine($"{holding.Name} ({declared.Shape}): {string.Join(", ", handles.Select(h => $"{h.Face} {h.XPx:F0},{h.YPx:F0}"))}");
        Assert.Equal(faces.Split(' '), handles.Select(h => h.Face));

        foreach (var handle in handles)
        {
            Assert.Same(handle, ElectrodeHandles.At(handles, handle.XPx, handle.YPx));

            // Three steps smaller, which no neighbor is in the way of.
            var size = Math.Sqrt((handle.AcrossPx * handle.AcrossPx) + (handle.DownPx * handle.DownPx));
            var mm = -3.0 * ElectrodeDrag.StepMm(size);
            var step = ElectrodeHandles.Drag(handle, mm * handle.AcrossPx, mm * handle.DownPx);

            Assert.Equal((handle.Face, Math.Round(mm, 9)), (step.Face, step.Mm));

            var (text, outcome) = ElectrodeCommand.Resize(path, declared.Name, handle.Face, step.Mm, declared.Element);
            Assert.True(outcome.Applied, string.Join("\n", outcome.Errors));

            var resized = Write(text);
            var redrawn = ViewportCommand.Execute(resized);
            var there = ElectrodeHandles.Of(
                redrawn, null, holding, ElectrodeCommand.Find(resized, holding.Name, holding.Element)!, null, matrix, Wide, High).Single(h => h.Face == handle.Face);
            var during = ElectrodeHandles.Of(scene, null, holding, declared, step, matrix, Wide, High).Single(h => h.Face == handle.Face);

            // The mouse has gone this far, and so has the handle.
            Assert.Equal(handle.XPx + (step.Mm * handle.AcrossPx), there.XPx, 1e-3);
            Assert.Equal(handle.YPx + (step.Mm * handle.DownPx), there.YPx, 1e-3);
            Assert.Equal(there.XPx, during.XPx, 1e-3);
            Assert.Equal(there.YPx, during.YPx, 1e-3);

            // The outline during the drag is the box of the metal redrawn, round metal being drawn in flats.
            var ghost = Box(ElectrodeDrag.Outline(scene, null, holding, declared, step, matrix, Wide, High));
            var box = Box(ElectrodeDrag.Outline(redrawn, null, holding, declared, null, matrix, Wide, High));
            output.WriteLine($"{handle.Face} {step.Mm} mm at {size:F1} px/mm: outline {string.Join(", ", ghost.Select(v => v.ToString("F1")))}, redrawn {string.Join(", ", box.Select(v => v.ToString("F1")))}, before {string.Join(", ", Box(ElectrodeDrag.Outline(scene, null, holding, declared, null, matrix, Wide, High)).Select(v => v.ToString("F1")))}");
            Assert.All(ghost.Zip(box), p => Assert.Equal(p.First, p.Second, 0.5));
        }

        static double[] Box(IReadOnlyList<IReadOnlyList<double>> lines)
        {
            var xs = lines.SelectMany(l => l.Where((_, i) => i % 2 == 0)).ToList();
            var ys = lines.SelectMany(l => l.Where((_, i) => i % 2 == 1)).ToList();
            return [xs.Min(), xs.Max(), ys.Min(), ys.Max()];
        }
    }

    /// <summary>
    /// The box round a mirror image is resized at its other end, and a box reaching across the mirror at both,
    /// or at neither where the face is the one on the mirror.
    /// </summary>
    [Theory]
    [InlineData("low-x", 5, 8, 4, 8)]
    [InlineData("high-x", 5, 8, 5, 9)]
    [InlineData("low-x", 12, 15, 12, 16)]
    [InlineData("high-x", 12, 15, 11, 15)]
    [InlineData("low-x", 5, 15, 4, 16)]
    [InlineData("high-x", 5, 15, 5, 15)]
    public void AnImageIsResizedAtItsOtherEnd(string face, double low, double high, double toLow, double toHigh)
    {
        // The electrode itself is at 5 to 8 mm, or to 10 where its box reaches the mirror at 10.
        var end = high - low > 5.0 ? 10.0 : 8.0;
        var electrode = new DeclaredElectrode("rod", 0, "rectangle", 1, "xy", [5, 0], [end, 1])
        {
            MirrorXMm = 10.0, Faces = ["low-x", "high-x"], Parts = [("rod", [5, 0], [end, 1])],
        };
        var step = new ElectrodeStep('x', 1.0, [0, 0, 0]) { Face = face };

        double Goes(double x) => ElectrodeHandles.Grown(electrode, "rod", step, [low, 0, 0], [high, 1, 1], [x, 0, 0])[0];

        Assert.Equal((toLow, toHigh), (Goes(low), Goes(high)));
    }
}
