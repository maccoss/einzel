using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Moving, copying, adding and removing electrodes: what a drag in the window does to the document.
/// </summary>
public sealed class ElectrodeCommandTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-electrodes").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device with electrodes.</summary>
    public static TheoryData<string> Templates()
    {
        var data = new TheoryData<string>();

        foreach (var name in DeviceTemplates.Names())
        {
            data.Add(name);
        }

        return data;
    }

    private string Model(string name)
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, DeviceTemplates.Names().Contains(name) ? "template" : "example", name);
        return path;
    }

    private string Write(string text)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        return path;
    }

    private static CompiledModel Compiled(string text)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(text));
        Assert.True(validation.IsValid, string.Join("\n", validation.Errors));
        return validation.Model!;
    }

    // Every electrode of a model, as the function that says how far a point in millimeters is from it.
    private static List<(int Element, string Name, Func<double, double, double, double> Distance)> Metal(CompiledModel model) =>
    [
        .. model.Fields.SelectMany((f, i) =>
            (f.Solve?.Electrodes ?? []).Where(e => e.Shape != ElectrodeShape.EdgeProfile)
                .Select(e => (i, e.Name, (Func<double, double, double, double>)((x, y, _) => 1e3 * e.SignedDistance(1e-3 * x, 1e-3 * y))))
            .Concat((f.Solve3D?.Electrodes ?? [])
                .Select(e => (i, e.Name, (Func<double, double, double, double>)((x, y, z) => 1e3 * e.SignedDistance(1e-3 * x, 1e-3 * y, 1e-3 * z)))))),
    ];

    /// <summary>
    /// An electrode of each shape of each shipped device, along each axis it says it can move: the metal
    /// is where it was, moved by exactly that, and no other electrode has moved at all.
    /// </summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void WhatIsMovedIsWhereItWasPlusTheMoveAndNothingElseMoves(string name)
    {
        var path = Model(name);
        var before = Metal(Compiled(File.ReadAllText(path)));
        var declared = ElectrodeCommand.List(path).Electrodes;
        var random = new Random(4);
        var (moved, refused) = (0, 0);

        foreach (var electrode in declared.GroupBy(e => (e.Element, e.Shape)).Select(g => g.Last()))
        {
            foreach (var axis in electrode.Axes)
            {
                double[] by = [0.0, 0.0, 0.0];
                by["xyz".IndexOf(axis)] = 0.0123;

                var (text, outcome) = ElectrodeCommand.Move(
                    path, electrode.Name, electrode.Axes.Contains('z') || before.Count == 0 || by[2] != 0.0 ? by : by[..2], electrode.Element);

                if (!outcome.Applied)
                {
                    // Shipped electrodes touch, so some moves are into a neighbor.
                    Assert.Contains("occupy the same space", string.Join("\n", outcome.Errors), StringComparison.Ordinal);
                    refused++;
                    continue;
                }

                moved++;
                var after = Metal(Compiled(text));
                Assert.Equal(before.Count, after.Count);

                for (var i = 0; i < before.Count; i++)
                {
                    var mine = before[i].Element == electrode.Element
                        && (before[i].Name == electrode.Name || (electrode.Copies > 1 && before[i].Name.StartsWith(electrode.Name + "-", StringComparison.Ordinal)));
                    var d = mine ? by : [0.0, 0.0, 0.0];

                    for (var n = 0; n < 8; n++)
                    {
                        var (x, y, z) = (60.0 * random.NextDouble() - 20.0, 40.0 * random.NextDouble() - 20.0, 60.0 * random.NextDouble() - 30.0);

                        Assert.Equal(before[i].Distance(x, y, z), after[i].Distance(x + d[0], y + d[1], z + d[2]), 1e-9);
                    }
                }
            }
        }

        output.WriteLine($"{name}: {declared.Count} declarations, {moved} moves, {refused} into a neighbor");
        Assert.True(moved > 0 || declared.All(e => e.Axes.Length == 0), "nothing was moved");
    }

    /// <summary>A formula keeps its settings, and the shift it is given is the one the next move changes.</summary>
    [Fact]
    public void AMoveKeepsTheFormulaAndIsGivenOneShift()
    {
        var path = Model("einzel-lens");
        var settings = ModelJson.Parse(File.ReadAllText(path)).Parameters!.Count;

        foreach (var by in new[] { 1.0, 0.5, -0.2 })
        {
            var (text, outcome) = ElectrodeCommand.Move(path, "center", [by, 0.0]);
            Assert.True(outcome.Applied);
            File.WriteAllText(path, text);
        }

        var document = ModelJson.Parse(File.ReadAllText(path));

        Assert.Equal(settings + 1, document.Parameters!.Count);
        Assert.Equal(1.3, document.Parameters["centerShiftX"].Value);
        Assert.Equal("(centerStart) + centerShiftX", document.Fields![0].Solve!.Electrodes![1].MinX!.Expression);

        // Still the settings' lens: a longer entrance tube carries the shifted one along.
        File.WriteAllText(path, OutlineCommand.WithParameter(path, "entranceLength", 40.0));
        Assert.Equal(10.0 + 36.0 + 1.3, 1e3 * Compiled(File.ReadAllText(path)).Fields[0].Solve!.Electrodes[1].MinX, 1e-9);
    }

    // One disk in a cross-section and one box in a volume, placed as asked.
    private static string Section(string parameters, string electrode, string more = "") => $$"""
        { "schemaVersion": "0.35", "name": "made",
          "parameters": { {{parameters}} },
          "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
          "source": { "position": { "value": [1, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 100, "unit": "V" } },
          "fields": [ { "type": "solved2d", "solve": {
            "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" },
            "minY": { "value": -10, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" }, "cellSize": { "value": 1, "unit": "mm" },
            "electrodes": [ {{electrode}} ] } } ],
          "detector": { "planePoint": { "value": [39, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 100, "unit": "us" } }{{more}} }
        """;

    private const string Rod = """
        { "name": "rod", "shape": "disk", "centerX": { "expression": "place" }, "centerY": { "value": 0.6, "unit": "cm" },
          "radius": { "value": 2, "unit": "mm" }, "potential": { "expression": "volts" } }
        """;

    private const string Settings = """
        "place": { "value": 2, "unit": "cm" }, "volts": { "value": 50, "unit": "V" }
        """;

    /// <summary>A setting only this electrode uses is the one changed, in its own unit; a number is changed as a number.</summary>
    [Fact]
    public void ASettingOfItsOwnIsChangedAndANumberIsANumber()
    {
        var (text, outcome) = ElectrodeCommand.Move(Write(Section(Settings, Rod)), "rod", [3.0, -1.0]);
        var document = ModelJson.Parse(text);

        Assert.True(outcome.Applied);
        Assert.Equal(["place", "volts"], document.Parameters!.Keys.Order());
        Assert.Equal(2.3, document.Parameters["place"].Value);
        Assert.Equal((0.5, "cm"), (document.Fields![0].Solve!.Electrodes![0].CenterY!.Value, document.Fields[0].Solve!.Electrodes![0].CenterY!.Unit));
    }

    /// <summary>
    /// A setting that places the electrode and does something else besides is left alone: another
    /// electrode, the source, a derived setting, a formula it does not simply add to, or a phase.
    /// </summary>
    [Theory]
    [InlineData("a derived setting", """, "twice": { "expression": "2 * place", "unit": "mm" }""", null, null)]
    [InlineData("twice itself", "", "2 * place - 20 * unit", null)]
    [InlineData("a phase", "", null, """, "sequence": [ { "name": "a", "duration": { "value": 1, "unit": "us" }, "set": { "place": { "value": 2, "unit": "cm" } } } ]""")]
    public void ASettingWithAnotherUseIsLeftAlone(string why, string extra, string? centerX, string? more)
    {
        var rod = centerX is null ? Rod : Rod.Replace("\"place\"", $"\"{centerX}\"", StringComparison.Ordinal);
        var settings = Settings + """, "unit": { "value": 1, "unit": "mm" }""" + extra;
        var (text, outcome) = ElectrodeCommand.Move(Write(Section(settings, rod, more ?? "")), "rod", [3.0, 0.0]);
        var parameters = ModelJson.Parse(text).Parameters!;

        Assert.True(outcome.Applied, why + ": " + string.Join("\n", outcome.Errors));
        Assert.Equal(2.0, parameters["place"].Value);
        Assert.Equal(3.0, parameters["rodShiftX"].Value);
        Assert.Equal(23.0, 1e3 * Compiled(text).Fields[0].Solve!.Electrodes[0].CenterX, 1e-9);
    }

    /// <summary>
    /// A formula that follows its setting only part of the way, or only for the first copies, is given a
    /// shift, so the electrode goes as far as it was sent.
    /// </summary>
    [Theory]
    [InlineData("max(place, 15 * unit)", 1, -8.0)]
    [InlineData("min(place, 25 * unit)", 1, 9.0)]
    [InlineData("abs(place - 15 * unit) + 15 * unit", 1, -9.0)]
    [InlineData("place + floor(n / 2) * (place - 12 * unit)", 3, 2.0)]
    public void AFormulaThatStopsFollowingIsShifted(string centerX, int count, double by)
    {
        var rod = Rod.Replace("\"place\"", $"\"{centerX}\"", StringComparison.Ordinal)
            .Replace("\"shape\"", $"\"repeat\": {{ \"count\": {{ \"value\": {count}, \"unit\": \"1\" }}, \"index\": \"n\" }}, \"shape\"", StringComparison.Ordinal);
        var path = Write(Section(Settings + """, "unit": { "value": 1, "unit": "mm" }""", rod));
        var before = Compiled(File.ReadAllText(path)).Fields[0].Solve!.Electrodes;

        var (text, outcome) = ElectrodeCommand.Move(path, "rod", [by, 0.0]);
        var after = Compiled(text).Fields[0].Solve!.Electrodes;

        Assert.True(outcome.Applied);
        Assert.Equal(count, after.Count);
        Assert.All(before.Zip(after), p => Assert.Equal(by, 1e3 * (p.Second.CenterX - p.First.CenterX), 1e-9));
        Assert.Equal(by, ModelJson.Parse(text).Parameters!["rodShiftX"].Value!.Value, 1e-9);

        // A short way, where the formula does follow, changes the setting as ever.
        if (count == 1)
        {
            Assert.DoesNotContain("rodShiftX", ModelJson.Parse(ElectrodeCommand.Move(path, "rod", [by / 4.0, 0.0]).Text).Parameters!.Keys);
        }
    }

    /// <summary>A model with two conductors in one place is mended with one shift, however many moves it takes.</summary>
    [Fact]
    public void ABrokenModelIsStillGivenOneShift()
    {
        var twin = Rod.Replace("\"rod\"", "\"other\"", StringComparison.Ordinal).Replace("\"volts\"", "\"2 * volts\"", StringComparison.Ordinal);
        var path = Write(Section(Settings, Rod + "," + twin));

        foreach (var _ in Enumerable.Range(0, 3))
        {
            File.WriteAllText(path, ElectrodeCommand.Move(path, "other", [2.0, 0.0]).Text);
        }

        Assert.Equal(["otherShiftX", "place", "volts"], ModelJson.Parse(File.ReadAllText(path)).Parameters!.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(26.0, 1e3 * Compiled(File.ReadAllText(path)).Fields[0].Solve!.Electrodes[1].CenterX, 1e-9);
    }

    /// <summary>
    /// One copy's name finds its set where the set has a single copy, and where the model does not
    /// validate so that nobody knows how many it has.
    /// </summary>
    [Fact]
    public void ACopyIsFoundHoweverManyThereAre()
    {
        const string repeat = "\"repeat\": { \"count\": { \"value\": 1, \"unit\": \"1\" } }, \"shape\"";
        var alone = Write(Section(Settings, Rod.Replace("\"shape\"", repeat, StringComparison.Ordinal)));
        Assert.Equal("rod-0", Assert.Single(Compiled(File.ReadAllText(alone)).Fields[0].Solve!.Electrodes).Name);
        Assert.Equal(("rod", true), (ElectrodeCommand.Find(alone, "rod-0", 0)?.Name, ElectrodeCommand.Find(alone, "rod-0", 0)?.Repeated));

        var funnel = Model("ion-funnel");
        File.WriteAllText(funnel, OutlineCommand.WithParameter(funnel, "ringPitch", -5.0));
        Assert.False(ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(funnel))).IsValid);
        Assert.Equal("ring", ElectrodeCommand.Find(funnel, "ring-3", 0)?.Name);
        Assert.Null(ElectrodeCommand.Find(funnel, "ringmaster", 0));
    }

    /// <summary>
    /// Removing an electrode leaves every other one called what it was, so a detector's collector is
    /// still the same piece of metal.
    /// </summary>
    [Fact]
    public void RemovingOneRenamesNoOther()
    {
        string Unnamed(double x) => $$"""
            { "shape": "disk", "centerX": { "value": {{x}}, "unit": "mm" }, "centerY": { "value": 6, "unit": "mm" },
              "radius": { "value": 1, "unit": "mm" }, "potential": { "value": {{x}}, "unit": "V" } }
            """;

        var text = Section(Settings, string.Join(",", Unnamed(5), Unnamed(10), Unnamed(20), Unnamed(30)))
            .Replace("\"detector\": {", "\"detector\": { \"collectors\": [\"electrode-2\"],", StringComparison.Ordinal);
        var path = Write(text);

        Dictionary<string, double> Held(string document) =>
            Compiled(document).Fields[0].Solve!.Electrodes.ToDictionary(e => e.Name, e => e.Potential);

        var before = Held(text);
        var (removed, outcome) = ElectrodeCommand.Remove(path, "electrode-0");

        Assert.True(outcome.Applied);
        Assert.True(before.Remove("electrode-0"));
        Assert.Equal(before.OrderBy(p => p.Key), Held(removed).OrderBy(p => p.Key));

        // And taking out the collector itself is refused rather than handed to its neighbor.
        Assert.False(ElectrodeCommand.Remove(path, "electrode-2").Outcome.Applied);
    }

    /// <summary>A hole goes with the electrode it is in, and a repeated electrode's copies go together.</summary>
    [Fact]
    public void AHoleAndEveryCopyGoWithIt()
    {
        const string plates = """
            { "name": "plate", "shape": "rectangle", "repeat": { "count": { "value": 3, "unit": "1" }, "index": "n" },
              "minX": { "expression": "place / 2 + n * place / 4" }, "maxX": { "expression": "place / 2 + n * place / 4 + place / 10" },
              "minY": { "value": 2, "unit": "mm" }, "maxY": { "value": 8, "unit": "mm" }, "potential": { "expression": "volts" },
              "subtract": [ { "shape": "rectangle", "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" },
                "minY": { "value": 4, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" } } ] }
            """;

        var path = Write(Section(Settings, plates));
        var (text, outcome) = ElectrodeCommand.Move(path, "plate-1", [1.0, 0.5]);
        var (before, after) = (Metal(Compiled(File.ReadAllText(path))), Metal(Compiled(text)));

        Assert.Equal(("plate", 3), (outcome.Name, outcome.Copies));
        Assert.Contains(outcome.Notes, n => n.Contains("a set of 3", StringComparison.Ordinal));

        for (var i = 0; i < 3; i++)
        {
            foreach (var (x, y) in new[] { (11.0, 4.5), (16.0, 3.0), (21.0, 5.2), (13.0, 7.9) })
            {
                Assert.Equal(before[i].Distance(x, y, 0), after[i].Distance(x + 1.0, y + 0.5, 0), 1e-9);
            }
        }
    }

    /// <summary>
    /// A move that would leave the model invalid is not applied and says why; one out of the solved box is
    /// refused too, where validation alone would have let it vanish from the field.
    /// </summary>
    [Fact]
    public void AMoveThatBreaksTheModelIsNotApplied()
    {
        var lens = Model("einzel-lens");
        var (_, into) = ElectrodeCommand.Move(lens, "center", [20.0, 0.0]);

        Assert.False(into.Applied);
        Assert.Contains("'center' and 'exit' occupy the same space", into.Errors[0].Constraint, StringComparison.Ordinal);

        var rod = Write(Section(Settings, Rod));
        Assert.Contains("outside the box", ElectrodeCommand.Move(rod, "rod", [30.0, 0.0]).Outcome.Errors[0].Constraint, StringComparison.Ordinal);

        // Half out of it is allowed, and said.
        var (_, partly) = ElectrodeCommand.Move(rod, "rod", [0.0, 5.0]);
        Assert.True(partly.Applied);
        Assert.Contains(partly.Notes, n => n.Contains("3 mm outside the box", StringComparison.Ordinal));

        // A model that is broken already can be edited, or it could not be mended this way.
        var broken = Write(Section(Settings, Rod + "," + Rod.Replace("\"rod\"", "\"other\"", StringComparison.Ordinal).Replace("\"volts\"", "\"2 * volts\"", StringComparison.Ordinal)));
        var (mended, outcome) = ElectrodeCommand.Move(broken, "other", [6.0, 0.0]);
        Assert.True(outcome.Applied);
        Assert.Empty(outcome.Errors);
        Compiled(mended);

        // Where it stood is not known, so out of the box is said and is no error: it was called one, and written all the same.
        var (_, away) = ElectrodeCommand.Move(broken, "other", [30.0, 0.0]);
        Assert.True(away.Applied);
        Assert.Empty(away.Errors);
        Assert.Contains(away.Notes, n => n.Contains("outside the box", StringComparison.Ordinal));

        // One step of the way there is allowed too, and says what is still wrong.
        var (_, still) = ElectrodeCommand.Move(broken, "other", [1.0, 0.0]);
        Assert.True(still.Applied);
        Assert.Contains("occupy the same space", still.Errors[0].Constraint, StringComparison.Ordinal);
    }

    /// <summary>What goes with an electrode is what nothing else uses: not a setting another electrode, a derived setting or a phase has.</summary>
    [Fact]
    public void WhatElseIsUsedStays()
    {
        const string phase = """, "sequence": [ { "name": "a", "duration": { "value": 1, "unit": "us" }, "set": { "volts": { "value": 5, "unit": "V" } } } ]""";
        var other = Rod.Replace("\"rod\"", "\"other\"", StringComparison.Ordinal).Replace("\"place\"", "\"place / 2\"", StringComparison.Ordinal);
        var alone = Rod.Replace("\"rod\"", "\"alone\"", StringComparison.Ordinal).Replace("\"place\"", "\"far\"", StringComparison.Ordinal);
        var path = Write(Section(Settings + """, "half": { "value": 1.5, "unit": "cm" }, "far": { "expression": "2 * half", "unit": "mm" }""", $"{Rod},{other},{alone}", phase));

        // 'place' has the other rod and 'volts' has all three and the phase.
        Assert.Equal(["far", "half", "place", "volts"], ModelJson.Parse(ElectrodeCommand.Remove(path, "rod").Text).Parameters!.Keys.Order(StringComparer.Ordinal));

        // 'far' goes with the last rod, and 'half' with 'far'.
        Assert.Equal(["place", "volts"], ModelJson.Parse(ElectrodeCommand.Remove(path, "alone").Text).Parameters!.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>Each shape is where and as large as it was asked to be, holds what it was given, and is made of settings.</summary>
    [Theory]
    [InlineData("rectangle", false, 5)]
    [InlineData("disk", false, 4)]
    [InlineData("box", true, 7)]
    [InlineData("sphere", true, 5)]
    [InlineData("cylinder", true, 6)]
    public void WhatIsAddedIsWhereItWasAsked(string shape, bool volume, int settings)
    {
        var path = Model(volume ? "parallel-plate-gap-3d" : "einzel-lens");
        var listed = ElectrodeCommand.List(path).Electrodes;
        var had = ModelJson.Parse(File.ReadAllText(path)).Parameters!.Count;
        var box = Compiled(File.ReadAllText(path)).Fields[0];
        double[] at = volume
            ? [1e3 * box.Solve3D!.MinX + 2.0, 1e3 * box.Solve3D.MinY + 2.0, 1e3 * box.Solve3D.MinZ + 2.0]
            : [20.0, 3.0];

        var (text, outcome) = ElectrodeCommand.Add(path, new NewElectrode(shape, at)
        {
            Name = "my part", SizeMm = volume ? [1.0, 0.8, 0.6] : [1.0, 0.8], RadiusMm = 0.5, LengthMm = 1.5, Axis = "y", Volts = -25.0,
        });

        Assert.True(outcome.Applied, string.Join("\n", outcome.Errors));
        File.WriteAllText(path, text);

        var added = ElectrodeCommand.List(path).Electrodes[^1];
        double[] half = shape switch { "rectangle" => [0.5, 0.4], "box" => [0.5, 0.4, 0.3], "cylinder" => [0.5, 0.75, 0.5], "disk" => [0.5, 0.5], _ => [0.5, 0.5, 0.5] };

        Assert.Equal((listed.Count, "my part", shape), (ElectrodeCommand.List(path).Electrodes.Count - 1, added.Name, added.Shape));

        for (var a = 0; a < at.Length; a++)
        {
            Assert.Equal(at[a] - half[a], added.LowMm![a], 1e-9);
            Assert.Equal(at[a] + half[a], added.HighMm![a], 1e-9);
        }

        var solve = Compiled(text).Fields[0];
        Assert.Equal(-25.0, volume ? solve.Solve3D!.Electrodes[^1].Potential : solve.Solve!.Electrodes[^1].Potential);

        var parameters = ModelJson.Parse(text).Parameters!;
        Assert.Equal(settings, parameters.Count - had);
        Assert.All(parameters.Keys.Skip(had), k => Assert.StartsWith("myPart", k, StringComparison.Ordinal));

        // Moving it changes its own middle and adds nothing.
        var shifted = ElectrodeCommand.Move(path, "my part", [0.1, 0.0]).Text;
        Assert.Equal(parameters.Count, ModelJson.Parse(shifted).Parameters!.Count);
        Assert.Equal(at[0] + 0.1, ModelJson.Parse(shifted).Parameters!["myPartCenterX"].Value!.Value, 1e-9);

        // And removing it leaves the document it was added to.
        var (without, _) = ElectrodeCommand.Remove(path, "my part");
        Assert.Equal(ModelJson.Write(ModelJson.Parse(File.ReadAllText(Model2(volume)))), without);

        string Model2(bool v)
        {
            var fresh = Path.Combine(_root, "fresh.json");
            ProjectCommands.New(fresh, v ? "example" : "template", v ? "parallel-plate-gap-3d" : "einzel-lens");
            return fresh;
        }
    }

    /// <summary>A copy has settings of its own where the original did, and shares what the model shares.</summary>
    [Fact]
    public void ACopyIsItsOwnElectrode()
    {
        var both = Rod.Replace("\"radius\": { \"value\": 2, \"unit\": \"mm\" }", "\"radius\": { \"expression\": \"size\" }", StringComparison.Ordinal);
        var other = both.Replace("\"rod\"", "\"rod2\"", StringComparison.Ordinal).Replace("\"place\"", "\"3 * size\"", StringComparison.Ordinal).Replace("\"volts\"", "\"0 * volts2\"", StringComparison.Ordinal);
        var path = Write(Section(Settings + """, "size": { "value": 2, "unit": "mm" }, "volts2": { "value": 1, "unit": "V" }""", both + "," + other));

        var (text, outcome) = ElectrodeCommand.Copy(path, "rod", [6.0, 0.0]);
        File.WriteAllText(path, text);
        var parameters = ModelJson.Parse(text).Parameters!;

        // 'rod2' is taken, so it is rod3; its place and voltage are its own and the shared size is not.
        Assert.Equal(("rod3", true), (outcome.Name, outcome.Applied));
        Assert.Equal(["place", "rod3Place", "rod3Volts", "size", "volts", "volts2"], parameters.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(2.6, parameters["rod3Place"].Value);
        Assert.Equal(2.0, parameters["place"].Value);

        var electrodes = Compiled(OutlineCommand.WithParameter(path, "rod3Volts", 80.0)).Fields[0].Solve!.Electrodes;
        Assert.Equal([50.0, 0.0, 80.0], electrodes.Select(e => e.Potential));
    }

    /// <summary>What cannot be done is refused by name, located at the flag that asked for it.</summary>
    [Fact]
    public void WhatCannotBeDoneIsRefusedByName()
    {
        var lens = Model("einzel-lens");
        var trap = Model("c-trap");
        var mirror = Model("planar-mirror-pair");
        var formula = Path.Combine(_root, "formula.json");
        ProjectCommands.New(formula, "example", "free-flight");

        void Refused(string path, string says, Func<object> what)
        {
            var refusal = Assert.Throws<EinzelException>(what).Error;
            Assert.Equal(path, refusal.Path);
            Assert.Contains(says, refusal.Constraint + " " + refusal.Suggestion, StringComparison.Ordinal);
        }

        Refused("/args/--name", "it declares entrance, center, exit", () => ElectrodeCommand.Move(lens, "middle", [1.0, 0.0]));
        Refused("/args/--name", "the only electrode", () => ElectrodeCommand.Remove(Model("empty-3d-box"), "plate"));
        Refused("/args/--name", "no electrode called ' '", () => ElectrodeCommand.Remove(lens, " "));
        Refused("/args/--as", "already an electrode", () => ElectrodeCommand.Copy(lens, "center", [1.0, 0.0], "exit"));
        Refused("/args/--by-mm", "the same all along z", () => ElectrodeCommand.Move(lens, "center", [0.0, 0.0, 1.0]));
        Refused("/args/--by-mm", "nothing along every axis", () => ElectrodeCommand.Move(lens, "center", [0.0, 0.0]));
        Assert.Equal("xyz", ElectrodeCommand.List(trap).Electrodes.Single(e => e.Name == "rodTop").Axes);
        Refused("/args/--by-mm", "printed board", () => ElectrodeCommand.Move(mirror, ElectrodeCommand.List(mirror).Electrodes[0].Name, [1.0, 0.0]));
        Refused("/args/--element", "no solved field", () => ElectrodeCommand.Add(formula, new NewElectrode("box", [0, 0, 0])));
        Refused("/args/--shape", "takes no 'box'", () => ElectrodeCommand.Add(lens, new NewElectrode("box", [0, 0])));
        Refused("/args/--at-mm", "2 numbers", () => ElectrodeCommand.Add(lens, new NewElectrode("disk", [0, 0, 0])));
        Refused("/args/--size-mm", "positive length", () => ElectrodeCommand.Add(lens, new NewElectrode("rectangle", [20, 3]) { SizeMm = [1.0, 0.0] }));
        Refused("/args/--name", "already an electrode", () => ElectrodeCommand.Add(lens, new NewElectrode("disk", [20, 3]) { RadiusMm = 1, Name = "exit" }));
    }

    /// <summary>The command line writes what the command layer made, and a dry run or a refusal writes nothing.</summary>
    [Fact]
    public void TheCommandLineWritesOnlyWhatStands()
    {
        var path = Model("einzel-lens");
        var original = File.ReadAllText(path);

        Assert.Equal(0, Program.Main(["electrode", "move", path, "--name", "center", "--by-mm", "1,0", "--dry-run"]));
        Assert.Equal(original, File.ReadAllText(path));

        Assert.Equal(1, Program.Main(["electrode", "move", path, "--name", "center", "--by-mm", "20,0"]));
        Assert.Equal(original, File.ReadAllText(path));

        var expected = ElectrodeCommand.Move(path, "center", [-1.5, 0.0]).Text;
        Assert.Equal(0, Program.Main(["electrode", "move", path, "--name", "center", "--by-mm", "-1.5,0"]));
        Assert.Equal(expected, File.ReadAllText(path));

        // Every listed model can be listed as JSON with the same electrodes.
        Assert.Equal(3, JsonNode.Parse(CommandJson.Write(ElectrodeCommand.List(path)))!["electrodes"]!.AsArray().Count);
    }

    /// <summary>What the window offers to start from is an electrode that can be added.</summary>
    [Theory]
    [InlineData("einzel-lens", "rectangle")]
    [InlineData("parallel-plate-gap-3d", "box")]
    [InlineData("parallel-plate-gap-3d", "cylinder")]
    public void WhatIsSuggestedIsInFreeSpace(string model, string shape)
    {
        var path = Model(model);
        var element = Assert.Single(ElectrodeCommand.Elements(path)).Element;
        var suggested = ElectrodeCommand.Suggest(path, element, shape)!;

        var (text, outcome) = ElectrodeCommand.Add(path, suggested with { Volts = 1234.0 });
        output.WriteLine($"{shape} at {string.Join(", ", suggested.AtMm)}");
        Assert.Empty(outcome.Errors);

        // Clear of all the metal there is, by at least its own half-size.
        var metal = Metal(Compiled(text));
        Assert.All(metal.SkipLast(1), m => Assert.True(
            m.Distance(suggested.AtMm[0], suggested.AtMm[1], suggested.AtMm.Count > 2 ? suggested.AtMm[2] : 0.0) >= 0.9 * suggested.SizeMm![0], m.Name));
    }

    /// <summary>
    /// A ring is added by the radius of its bore and of its outside, each a setting; moved outward it takes both, and
    /// made wider at one face it changes that one.
    /// </summary>
    [Fact]
    public void ARingIsMadeOfItsTwoRadii()
    {
        var path = Model("einzel-lens");
        var ring = new NewElectrode("rectangle", [20.0]) { Name = "guard", SizeMm = [2.0], InnerMm = 7.0, OuterMm = 9.0 };

        (double?, double?) Radii(string text)
        {
            var settings = ModelJson.Parse(text).Parameters!;
            return (settings["guardInnerRadius"].Value, settings["guardOuterRadius"].Value);
        }

        void Changes(double inner, double outer, (string Text, ElectrodeEditOutcome Outcome) edit)
        {
            Assert.True(edit.Outcome.Applied, string.Join("; ", edit.Outcome.Errors.Select(e => e.Constraint)));
            Assert.Equal((inner, outer), Radii(edit.Text));
            Assert.DoesNotContain(ModelJson.Parse(edit.Text).Parameters!.Keys, k => k.Contains("Shift", StringComparison.Ordinal) || k.Contains("Grow", StringComparison.Ordinal));
            File.WriteAllText(path, edit.Text);
        }

        var plain = File.ReadAllText(path);
        var added = ElectrodeCommand.Add(path, ring);

        // The same ring given by its middle and its size is the same document.
        Assert.Equal(added.Text, ElectrodeCommand.Add(path, new NewElectrode("rectangle", [20.0, 8.0]) { Name = "guard", SizeMm = [2.0, 2.0] }).Text);

        Changes(7.0, 9.0, added);
        Changes(7.5, 9.5, ElectrodeCommand.Move(path, "guard", [0.0, 0.5]));
        Changes(6.5, 9.5, ElectrodeCommand.Resize(path, "guard", "low-y", 1.0));
        Changes(6.5, 9.0, ElectrodeCommand.Resize(path, "guard", "high-y", -0.5));
        Assert.Equal((19.0, 6.5, 21.0, 9.0), ElectrodeCommand.List(path).Electrodes.Where(e => e.Name == "guard")
            .Select(e => (Math.Round(e.LowMm![0], 9), Math.Round(e.LowMm[1], 9), Math.Round(e.HighMm![0], 9), Math.Round(e.HighMm[1], 9))).Single());

        File.WriteAllText(path, plain);

        void Refused(string at, string why, NewElectrode wanted, string? model = null)
        {
            var refusal = Assert.Throws<EinzelException>(() => ElectrodeCommand.Add(model ?? path, wanted));
            Assert.Equal(at, refusal.Error.Path);
            Assert.Contains(why, refusal.Error.Constraint, StringComparison.Ordinal);
        }

        Refused("/args/--outer-mm", "a larger outer one", ring with { OuterMm = 7.0 });
        Refused("/args/--outer-mm", "a larger outer one", ring with { OuterMm = null });
        Refused("/args/--outer-mm", "a larger outer one", ring with { InnerMm = -1.0 });
        Refused("/args/--at-mm", "one place and one length", ring with { AtMm = [20.0, 8.0] });
        Refused("/args/--at-mm", "one place and one length", ring with { SizeMm = null });
        Refused("/args/--inner-mm", "only a ring", ring with { Shape = "disk", RadiusMm = 1.0 });
        Refused("/args/--inner-mm", "only a ring", ring with { Shape = "rectangle" }, Model("empty-flat-box"));

        // What takes the place of the ring in the empty box is set the same way.
        Assert.Equal((6.0, 14.0), ElectrodeCommand.List(Model("empty-round-box")).Electrodes.Select(e => (e.LowMm![1], e.HighMm![1])).Single());
    }

    /// <summary>
    /// Electrodes of each shipped device called something else: the same metal at the same volts, with one name changed, no
    /// formula left asking for a setting that is not there, and the first name given back the document there was.
    /// </summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void ARenamedElectrodeIsTheSameElectrode(string name)
    {
        var path = Model(name);
        var before = Compiled(File.ReadAllText(path));
        var plain = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));
        var listed = ElectrodeCommand.List(path).Electrodes;

        static IEnumerable<(double?, double?)> Held(string text, string root)
        {
            var at = Path.Combine(root, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(at, text);
            return ElectrodeCommand.List(at).Electrodes.Select(e => (e.Volts, e.Supplies.Select(s => s.Volts).FirstOrDefault())).ToList();
        }

        foreach (var e in new[] { 0, listed.Count / 2, listed.Count - 1 }.Where(i => i >= 0 && i < listed.Count).Distinct().Select(i => listed[i]))
        {
            var (text, outcome) = ElectrodeCommand.Rename(path, e.Name, "zz top", e.Element);

            Assert.True(outcome.Applied, $"{e.Name}: {string.Join("; ", outcome.Errors.Select(r => r.Constraint))}");

            var after = Compiled(text);
            var (was, now) = (Metal(before), Metal(after));

            // In order of size: formulas are listed in the order they are worked out, which goes by their names.
            Assert.Equal(before.Parameters.Values().Select(p => p.Value.SiValue).Order(), after.Parameters.Values().Select(p => p.Value.SiValue).Order());
            Assert.Equal(was.Count, now.Count);
            Assert.All(was.Zip(now), pair =>
            {
                var its = pair.First.Element == e.Element && (pair.First.Name == e.Name || (e.Copies > 1 && pair.Second.Name.StartsWith("zz top-", StringComparison.Ordinal)));

                Assert.Equal(its, pair.First.Name != pair.Second.Name);
                Assert.True(!its || pair.Second.Name.StartsWith("zz top", StringComparison.Ordinal));
                Assert.Equal(pair.First.Distance(3.1, 4.7, 1.3), pair.Second.Distance(3.1, 4.7, 1.3));
            });
            Assert.Equal(Held(plain, _root), Held(text, _root));

            var renamed = Write(text);
            var again = ElectrodeCommand.Rename(renamed, "zz top", e.Name, e.Element);

            Assert.True(again.Outcome.Applied);

            // One the model gives no name goes by its place, and is written with it from then on.
            if (plain.Contains($"\"name\": \"{e.Name}\"", StringComparison.Ordinal))
            {
                Assert.Equal(plain, again.Text);
            }
        }
    }

    /// <summary>
    /// Its settings go with it, and a formula of another electrode's that uses one asks for it by its new name; what the detector
    /// collects by name it still collects, and nothing it did not.
    /// </summary>
    [Fact]
    public void WhatNamesARenamedElectrodeFollowsIt()
    {
        var path = Model("empty-flat-box");

        void Keep((string Text, ElectrodeEditOutcome Outcome) made)
        {
            Assert.True(made.Outcome.Applied, string.Join("; ", made.Outcome.Errors.Select(e => e.Constraint)));
            File.WriteAllText(path, made.Text);
        }

        Keep(ElectrodeCommand.Add(path, new NewElectrode("disk", [20.0, 0.0]) { Name = "rod", RadiusMm = 2.0, Volts = 7.0 }));
        Keep(ElectrodeCommand.Copy(path, "rod", [10.0, 0.0]));
        File.WriteAllText(path, ParameterCommand.Tie(path, "rod2Potential", "-rodPotential").Text);
        Keep(ElectrodeCommand.Rename(path, "rod", "left rod"));

        var root = JsonNode.Parse(File.ReadAllText(path))!;
        var settings = root["parameters"]!.AsObject().Select(p => p.Key).ToList();

        Assert.Equal("-leftRodPotential", (string?)root["parameters"]!["rod2Potential"]!["expression"]);
        Assert.Contains("leftRodRadius", settings);
        Assert.DoesNotContain(settings, s => s.StartsWith("rod", StringComparison.Ordinal) && !s.StartsWith("rod2", StringComparison.Ordinal));
        Assert.Equal([7.0, -7.0], ElectrodeCommand.List(path).Electrodes.Where(e => e.Name.Contains("rod", StringComparison.Ordinal)).Select(e => e.Volts!.Value));

        // Nor is one lost that shares the start of its name.
        Assert.Contains(settings, s => s == "platePotential");

        foreach (var to in new[] { "", " ", "rod2" })
        {
            Assert.Equal("/args/--as", Assert.Throws<EinzelException>(() => ElectrodeCommand.Rename(path, "left rod", to)).Error.Path);
        }

        var trap = Model("linear-ion-trap");
        var collectors = JsonNode.Parse(File.ReadAllText(trap))!["detector"]!["collectors"]!.AsArray().Select(c => (string)c!).ToList();
        var all = ElectrodeCommand.List(trap).Electrodes.Select(e => e.Name).Distinct().ToList();
        var one = all.First(n => ViewportElectrodes.Covers(collectors[0], n));
        var other = all.First(n => !collectors.Exists(c => ViewportElectrodes.Covers(c, n)));
        int Collected(string text) => Compiled(text).Collectors.Count;

        var (kept, outcome) = ElectrodeCommand.Rename(trap, one, "catcher");
        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        Assert.Equal(Collected(File.ReadAllText(trap)), Collected(kept));
        Assert.Contains("catcher", Compiled(kept).Collectors);
        Assert.Contains("detector collects", Assert.Throws<EinzelException>(() => ElectrodeCommand.Rename(trap, other, collectors[0] + "-9")).Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// A name the detector collects may be several electrodes' at once, and renaming one of them leaves the others collected: the
    /// new name went over the old one, and the ions that landed on the rest were counted as lost.
    /// </summary>
    [Fact]
    public void RenamingOneOfSeveralCollectedLeavesTheOthersCollected()
    {
        var path = Model("empty-flat-box");
        File.WriteAllText(path, ElectrodeCommand.Add(path, new NewElectrode("disk", [20.0, 0.0]) { Name = "plate-left", RadiusMm = 2.0 }).Text);

        var root = JsonNode.Parse(File.ReadAllText(path))!;
        root["detector"]!["collectors"] = new JsonArray("plate");
        File.WriteAllText(path, root.ToJsonString());

        bool Taken(string text, string name) => Compiled(text).Collectors.Any(c => ViewportElectrodes.Covers(c, name));

        Assert.True(Taken(File.ReadAllText(path), "plate-left"));

        var (text, outcome) = ElectrodeCommand.Rename(path, "plate", "catcher");

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        Assert.True(Taken(text, "catcher"));
        Assert.True(Taken(text, "plate-left"));
    }

    /// <summary>A name that would have the detector collect other electrodes with this one is refused, since nothing said they were to be.</summary>
    [Fact]
    public void ANameThatWouldHaveOthersCollectedIsRefused()
    {
        var path = Model("empty-flat-box");
        File.WriteAllText(path, ElectrodeCommand.Add(path, new NewElectrode("disk", [20.0, 0.0]) { Name = "rod-left", RadiusMm = 2.0 }).Text);

        // Not collected, so any name will do.
        Assert.True(ElectrodeCommand.Rename(path, "plate", "rod").Outcome.Applied);

        var root = JsonNode.Parse(File.ReadAllText(path))!;
        root["detector"]!["collectors"] = new JsonArray("plate");
        File.WriteAllText(path, root.ToJsonString());

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Rename(path, "plate", "rod")).Error;
        Assert.Contains("starts with 'rod-'", refused.Constraint, StringComparison.Ordinal);
        Assert.True(ElectrodeCommand.Rename(path, "plate", "catcher").Outcome.Applied);
    }
}
