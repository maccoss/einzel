using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>Moving where ions start, end and are recorded: what a drag of one of the picture's marks does to the document.</summary>
public sealed class PlaceCommandTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-places").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    /// <summary>
    /// A flight through nothing with everything the picture marks: two ions with a source each, a second plane
    /// flights can end at, and two planes they are recorded at.
    /// </summary>
    internal static string WithMarks(string further = "back") => $$"""
        {
          "schemaVersion": "{{ModelSchema.CurrentVersion}}",
          "name": "marks",
          "parameters": {
            "start": { "value": 5, "unit": "mm", "minimum": -50, "maximum": 50, "description": "Where the heavy ion starts." },
            "far": { "value": 40, "unit": "mm", "minimum": 1, "maximum": 400, "description": "Where flights end." }
          },
          "fields": [{ "type": "fieldFree" }],
          "source": {
            "position": { "value": [0, 0, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 4000, "unit": "V" }
          },
          "species": [
            { "name": "light", "massToCharge": { "value": 200, "unit": "Da" }, "chargeNumber": 1 },
            { "name": "heavy", "massToCharge": { "value": 800, "unit": "Da" }, "chargeNumber": 1,
              "source": {
                "position": { "expression": ["start", "0", "0"], "unit": "mm" },
                "direction": { "value": [1, 0, 0] },
                "accelerationPotential": { "value": 4000, "unit": "V" } } }
          ],
          "detector": {
            "planePoint": { "expression": ["far", "0", "0"], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] },
            "planes": [
              { "name": "{{further}}", "planePoint": { "value": [-20, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] }, "radius": { "value": 5, "unit": "mm" } } ]
          },
          "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 100, "unit": "us" } },
          "record": { "planes": [
            { "name": "gate", "planePoint": { "value": [0.02, 0, 0], "unit": "m" }, "normal": { "value": [1, 0, 0] } },
            { "planePoint": { "expression": ["far * 5 / 8", "0", "0"], "unit": "mm" }, "normal": { "value": [1, 0, 0] }, "name": "1" } ] }
        }
        """;

    private string Write(string text)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        return path;
    }

    private string Model(string name)
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, DeviceTemplates.Names().Contains(name) ? "template" : "example", name);
        return path;
    }

    // As from the folder of the models here, where the files they name are.
    private CompiledModel Compiled(string text) => ModelFile.Compiled(Path.Combine(_root, "model.json"), text);

    // Everything that can be moved here, and where it is.
    private static List<(PlaceKind Kind, string? Name, Vec3 At)> Places(CompiledModel model) =>
    [
        (PlaceKind.Source, null, model.SourcePosition),
        .. model.Species.Where(s => s.Source is not null).Select(s => (PlaceKind.Source, (string?)s.Name, s.Source!.Position)),
        (PlaceKind.Detector, null, model.DetectorPoint),
        .. model.FurtherDetectorPlanes.Select(p => (PlaceKind.Detector, (string?)p.Name, p.Point)),
        .. model.RecordingPlanes.Select(p => (PlaceKind.Plane, (string?)p.Name, p.Point)),
    ];

    // Where all the metal is, as distances to it from a spread of places.
    private static List<double> Metal(CompiledModel model) =>
    [
        .. from f in model.Fields
           from e in f.Solve?.Electrodes ?? []
           where e.Shape != ElectrodeShape.EdgeProfile
           from i in Enumerable.Range(0, 12)
           select e.SignedDistance(3e-3 * i, 1e-3 * (i % 5)),
        .. from f in model.Fields
           from e in f.Solve3D?.Electrodes ?? []
           from i in Enumerable.Range(0, 12)
           select e.SignedDistance(3e-3 * i, 1e-3 * (i % 5), 1e-3 * (i % 3)),
    ];

    private void EachGoesWhereItIsSentAndNothingElseMoves(string path)
    {
        var before = File.ReadAllText(path);
        var model = Compiled(before);
        var places = Places(model);
        var metal = Metal(model);
        var moved = 0;

        for (var which = 0; which < places.Count; which++)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                var by = new double[3];
                by[axis] = 0.125;

                var (text, outcome) = PlaceCommand.Move(path, places[which].Kind, places[which].Name, by);

                if (!outcome.Applied)
                {
                    // Where it would not be allowed to stand, the model's own reason is given and nothing is changed.
                    Assert.NotEmpty(outcome.Errors);
                    output.WriteLine($"{Path.GetFileName(path)} {outcome.Name} {"xyz"[axis]}: {outcome.Errors[0].Constraint}");
                    continue;
                }

                moved++;

                var now = Compiled(text);
                var stands = Places(now);

                for (var i = 0; i < places.Count; i++)
                {
                    var to = places[i].At + (i == which ? new Vec3(1e-3 * by[0], 1e-3 * by[1], 1e-3 * by[2]) : default);

                    Assert.True((stands[i].At - to).Length < 1e-12, $"{Path.GetFileName(path)}: moving {outcome.Name} along {"xyz"[axis]} put {places[i].Kind} {places[i].Name} {1e3 * (stands[i].At - to).Length} mm out");
                }

                Assert.Equal(metal, Metal(now));

                // The next move finds the setting the first one made or changed, and going back leaves it where it was.
                var again = Write(text);
                var (back, returned) = PlaceCommand.Move(again, places[which].Kind, places[which].Name, [.. by.Select(d => -d)]);

                Assert.True(returned.Applied);
                Assert.DoesNotContain(returned.Changed, line => line.StartsWith("new setting", StringComparison.Ordinal));
                Assert.True((Places(Compiled(back))[which].At - places[which].At).Length < 1e-12);
            }
        }

        Assert.True(moved > 0, $"nothing in {Path.GetFileName(path)} could be moved");
        Assert.Equal(before, File.ReadAllText(path));
    }

    /// <summary>Everything a shipped device marks, along each axis: it is where it was plus the move, and nothing else is anywhere else.</summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void InEveryTemplate(string name) => EachGoesWhereItIsSentAndNothingElseMoves(Model(name));

    /// <summary>The same in every example, most of which write their places as numbers.</summary>
    [Fact]
    public void InEveryExample()
    {
        Assert.NotEmpty(ExampleModels.Names);

        foreach (var name in ExampleModels.Names)
        {
            EachGoesWhereItIsSentAndNothingElseMoves(Model(name));
        }
    }

    /// <summary>The same where there is more than one of each.</summary>
    [Fact]
    public void WhereThereAreSeveral() => EachGoesWhereItIsSentAndNothingElseMoves(Write(WithMarks()));

    /// <summary>
    /// A setting only one place uses is changed; one that something else uses is left, and the place gets a shift of its own;
    /// a number is changed as a number, in the unit it was written in.
    /// </summary>
    [Fact]
    public void AFormulaIsKeptAndANumberIsChanged()
    {
        var path = Write(WithMarks());

        var heavy = JsonNode.Parse(PlaceCommand.Move(path, PlaceKind.Source, "heavy", [2, 0, 0]).Text)!;
        Assert.Equal(7.0, (double)heavy["parameters"]!["start"]!["value"]!);
        Assert.Equal("start", (string)heavy["species"]![1]!["source"]!["position"]!["expression"]![0]!);

        // The detector's setting is in a recording plane's formula too.
        var detector = JsonNode.Parse(PlaceCommand.Move(path, PlaceKind.Detector, null, [2, 0, 0]).Text)!;
        Assert.Equal(40.0, (double)detector["parameters"]!["far"]!["value"]!);
        Assert.Equal(2.0, (double)detector["parameters"]!["detectorShiftX"]!["value"]!);
        Assert.Contains("detectorShiftX", (string)detector["detector"]!["planePoint"]!["expression"]![0]!, StringComparison.Ordinal);

        var gate = JsonNode.Parse(PlaceCommand.Move(path, PlaceKind.Plane, "gate", [2, 0, 0]).Text)!;
        Assert.Equal(0.022, (double)gate["record"]!["planes"]![0]!["planePoint"]!["value"]![0]!);
    }

    /// <summary>A plane is found by its name first, then by its number; and by #2 only by its number.</summary>
    [Fact]
    public void WhichIsSaidByNameOrByNumber()
    {
        var path = Write(WithMarks());
        string Moved(PlaceKind kind, string name) => PlaceCommand.Move(path, kind, name, [1, 0, 0]).Outcome.Name;

        // The second plane is called 1.
        Assert.Equal("1", Moved(PlaceKind.Plane, "1"));
        Assert.Equal("1", Moved(PlaceKind.Plane, "2"));
        Assert.Equal("gate", Moved(PlaceKind.Plane, "#1"));
        Assert.Equal("back", Moved(PlaceKind.Detector, "1"));
        Assert.Equal("the source of heavy", Moved(PlaceKind.Source, "2"));
    }

    /// <summary>What there is none of is refused, naming what there is.</summary>
    [Theory]
    [InlineData(PlaceKind.Source, "middling", "light, heavy")]
    [InlineData(PlaceKind.Source, "light", "leave --ion out")]
    [InlineData(PlaceKind.Detector, "front", "back")]
    [InlineData(PlaceKind.Plane, "exit", "gate, 1")]
    public void WhatIsNotThereIsRefused(PlaceKind kind, string name, string says)
    {
        var path = Write(WithMarks());
        var refused = Assert.Throws<EinzelException>(() => PlaceCommand.Move(path, kind, name, [1, 0, 0]));

        Assert.Contains(says, refused.Error.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>No distance, or one that is no number, is refused before the model is read.</summary>
    [Fact]
    public void ADistanceIsAsked()
    {
        var path = Write(WithMarks());

        foreach (var by in new double[][] { [0, 0, 0], [double.NaN, 0, 0], [1], [1, 2, 3, 4] })
        {
            Assert.Throws<EinzelException>(() => PlaceCommand.Move(path, PlaceKind.Source, null, by));
        }
    }

    /// <summary>A source taken behind the detector is not a model: nothing is changed, and it says why.</summary>
    [Fact]
    public void WhereItCannotStandItIsNotPut()
    {
        var path = Write(WithMarks());
        var (_, outcome) = PlaceCommand.Move(path, PlaceKind.Source, null, [100, 0, 0]);

        Assert.False(outcome.Applied);
        Assert.NotEmpty(outcome.Errors);
    }

    /// <summary>Ions recorded elsewhere are moved by where they are put, and one that said nowhere stood where they were recorded.</summary>
    [Fact]
    public void RecordedIonsAreMovedByWhereTheyArePut()
    {
        var path = Model("einzel-lens");
        var file = Path.Combine(_root, "other.crossings.csv");
        File.WriteAllText(file, "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s\nxy,0,1,1,2,10,0,0,20000,0,0\n");
        File.WriteAllText(path, SourceCommand.From(path, file, null, null, false).Text);

        var before = Compiled(File.ReadAllText(path)).SourcePosition;
        var (text, outcome) = PlaceCommand.Move(path, PlaceKind.Source, null, [0.5, 0, 0]);

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        Assert.True((Compiled(text).SourcePosition - before - new Vec3(5e-4, 0, 0)).Length < 1e-12);

        // They have the headings they were recorded with, and no one way to be pointed.
        Assert.Contains("set off the way they were recorded", Assert.Throws<EinzelException>(() => PlaceCommand.Turn(path, PlaceKind.Source, null, [0, 1, 0])).Error.Constraint, StringComparison.Ordinal);

        // With no place given they are where they were recorded.
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        root["source"]!["recorded"]!.AsObject().Remove("position");
        File.WriteAllText(path, root.ToJsonString());
        before = Compiled(File.ReadAllText(path)).SourcePosition;
        (text, outcome) = PlaceCommand.Move(path, PlaceKind.Source, null, [0.5, 0, 0]);

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        Assert.True((Compiled(text).SourcePosition - before - new Vec3(5e-4, 0, 0)).Length < 1e-12);
    }

    // The way everything that can be turned here points.
    private static List<Vec3> Pointing(CompiledModel model) =>
    [
        model.SourceDirection,
        .. model.Species.Where(s => s.Source is not null).Select(s => s.Source!.Direction),
        model.DetectorNormal,
        .. model.FurtherDetectorPlanes.Select(p => p.Normal),
        .. model.RecordingPlanes.Select(p => p.Normal),
    ];

    /// <summary>Each is pointed along each axis in one go, stays where it is, and nothing else turns.</summary>
    [Fact]
    public void EachIsTurnedAndNothingElse()
    {
        var path = Write(WithMarks());
        var model = Compiled(File.ReadAllText(path));
        var (places, was) = (Places(model), Pointing(model));

        for (var which = 0; which < places.Count; which++)
        {
            // Not across: with no field to turn them, ions that set off beside the detector are refused.
            var sign = Pointing(model)[which].X;

            foreach (var facing in new double[][] { [sign, 1, 0], [3 * sign, 0, 4], [5 * sign, 0, 0] })
            {
                var (text, outcome) = PlaceCommand.Turn(path, places[which].Kind, places[which].Name, facing);

                Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
                Assert.Equal("turn", outcome.Action);

                var now = Compiled(text);
                var to = new Vec3(facing[0], facing[1], facing[2]);
                var turned = Pointing(now);

                Assert.Equal(places, Places(now));

                for (var i = 0; i < places.Count; i++)
                {
                    Assert.True((turned[i] - (i == which ? to * (1.0 / to.Length) : was[i])).Length < 1e-12, $"turning {outcome.Name} left {places[i].Name} at {turned[i]}");
                }
            }
        }
    }

    /// <summary>
    /// One turned a quarter and back is where it was. The quarter leaves the ion source in the plane the second turn asks about, and rounding had it
    /// there on the right side of it: the detector was left on the source, and the run was over as it began.
    /// </summary>
    [Theory]
    [InlineData("empty-3d-box")]
    [InlineData("empty-flat-box")]
    [InlineData("empty-round-box")]
    [InlineData("einzel-lens")]
    public void ADetectorTurnedAwayAndBackIsWhereItWas(string template)
    {
        var path = Model(template);
        var model = Compiled(File.ReadAllText(path));
        var ahead = (model.SourcePosition - model.DetectorPoint).Length;

        foreach (var facing in new double[][] { [0, 1, 0], [0.6, -0.8, 0], [-1, 0, 0] })
        {
            var (text, outcome) = PlaceCommand.Turn(path, PlaceKind.Detector, null, facing);
            Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
            File.WriteAllText(path, text);

            var now = Compiled(text);
            Assert.Equal(ahead, (now.SourcePosition - now.DetectorPoint).Length, 1e-9);
            Assert.True(Vec3.Dot(now.SourcePosition - now.DetectorPoint, now.DetectorNormal) > 0.0, $"{template} facing {string.Join(',', facing)}");
        }

        var back = Compiled(File.ReadAllText(path));
        Assert.True(Vec3.Dot(back.SourcePosition - back.DetectorPoint, back.DetectorNormal) > 0.99 * ahead);
    }

    /// <summary>A detector the ions would start behind, or level with, is swung round them to be as far ahead as it was; one they would not stays put.</summary>
    [Fact]
    public void ADetectorIsSwungRoundTheSource()
    {
        var path = Model("einzel-lens");
        var model = Compiled(File.ReadAllText(path));
        var ahead = (model.SourcePosition - model.DetectorPoint).Length;

        foreach (var (facing, swung) in new (double[], bool)[] { ([0, 0, -1], true), ([1, 0, 0], true), ([0, -2, 0], true), ([-1, 0, 0.1], false) })
        {
            var (text, outcome) = PlaceCommand.Turn(path, PlaceKind.Detector, null, facing);

            Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));

            var now = Compiled(text);
            var at = swung ? model.SourcePosition - (new Vec3(facing[0], facing[1], facing[2]).Normalized() * ahead) : model.DetectorPoint;

            Assert.True((now.DetectorPoint - at).Length < 1e-12, $"facing {string.Join(',', facing)} it is at {now.DetectorPoint} and not {at}");
            Assert.Equal(model.SourcePosition, now.SourcePosition);
            Assert.Equal(swung, outcome.Changed.Any(c => c.Contains("swung round", StringComparison.Ordinal)));
        }
    }

    /// <summary>A way that is none is refused, and so is turning ions that set off as they were recorded.</summary>
    [Theory]
    [InlineData(new[] { 0.0, 0.0, 0.0 })]
    [InlineData(new[] { 1.0, 0.0 })]
    [InlineData(new[] { double.NaN, 0.0, 1.0 })]
    public void AWayThatIsNoneIsRefused(double[] facing) =>
        Assert.Equal("/args/--facing", Assert.Throws<EinzelException>(() => PlaceCommand.Turn(Model("einzel-lens"), PlaceKind.Source, null, facing)).Error.Path);

    /// <summary>A formula that pointed it is said to be gone, since what changes it no longer turns it.</summary>
    [Fact]
    public void AFormulaTurnedOverIsSaid()
    {
        const string Plain = "\"direction\": { \"value\": [1, 0, 0] }";
        var text = WithMarks();
        var first = text.IndexOf(Plain, StringComparison.Ordinal);
        var path = Write(text[..first] + "\"direction\": { \"expression\": [\"start / start\", \"0\", \"0\"] }" + text[(first + Plain.Length)..]);

        Assert.Contains(PlaceCommand.Turn(path, PlaceKind.Source, null, [0, 0, 1]).Outcome.Changed, c => c.Contains("(start / start, 0, 0)", StringComparison.Ordinal));
        Assert.DoesNotContain(PlaceCommand.Turn(path, PlaceKind.Source, "heavy", [0, 0, 1]).Outcome.Changed, c => c.Contains("formula", StringComparison.Ordinal));
    }

    /// <summary>In every template each detector plane is given a size, made larger and smaller, and left with no edge, and nothing else changes.</summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void ADetectorIsTheSizeItIsMade(string name)
    {
        var path = Model(name);
        var was = Compiled(File.ReadAllText(path));
        double? had = was.DetectorRadiusSi;

        foreach (var radius in new double?[] { had is { } r ? (1e3 * r) + 0.5 : 7.5, 3.25, null, 4.0 })
        {
            var (text, outcome) = PlaceCommand.Size(path, null, radius);

            Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));

            var now = Compiled(text);

            Assert.Equal(radius * 1e-3, now.DetectorRadiusSi, (a, b) => a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 1e-12);
            Assert.Equal(Places(was), Places(now));
            Assert.Equal(Metal(was), Metal(now));
            File.WriteAllText(path, text);
        }
    }

    /// <summary>A radius that is worked out stays worked out: by the setting that gives it, or by one of its own where that gives something else too.</summary>
    [Fact]
    public void ARadiusWorkedOutStaysOne()
    {
        string With(string radius) => WithMarks().Replace(
            "\"normal\": { \"value\": [-1, 0, 0] },", $"\"normal\": {{ \"value\": [-1, 0, 0] }}, \"radius\": {radius},", StringComparison.Ordinal)
            .Replace("\"parameters\": {", "\"parameters\": { \"reach\": { \"value\": 6, \"unit\": \"mm\", \"description\": \"How far the detector reaches.\" },", StringComparison.Ordinal);

        // Its own setting.
        var (text, outcome) = PlaceCommand.Size(Write(With("""{ "expression": "reach", "unit": "mm" }""")), null, 8.0);
        Assert.True(outcome.Applied);
        Assert.Contains(outcome.Changed, c => c.Contains("reach 6 to 8 mm", StringComparison.Ordinal));
        Assert.Equal("reach", (string?)JsonNode.Parse(text)!["detector"]!["radius"]!["expression"]);
        Assert.Equal(8e-3, Compiled(text).DetectorRadiusSi!.Value, 12);

        // One that says where it stands as well: the detector stays there.
        var shared = Write(With("""{ "expression": "far / 4", "unit": "mm" }"""));
        (text, outcome) = PlaceCommand.Size(shared, null, 12.0);
        Assert.True(outcome.Applied);
        Assert.Contains(outcome.Changed, c => c.Contains("new setting detectorGrowRadius", StringComparison.Ordinal));
        Assert.Equal(12e-3, Compiled(text).DetectorRadiusSi!.Value, 12);
        Assert.Equal(40e-3, Compiled(text).DetectorPoint.X, 12);

        // And the same setting is used the next time.
        File.WriteAllText(shared, text);
        (text, outcome) = PlaceCommand.Size(shared, null, 9.0);
        Assert.DoesNotContain(outcome.Changed, c => c.Contains("new setting", StringComparison.Ordinal));
        Assert.Equal(9e-3, Compiled(text).DetectorRadiusSi!.Value, 12);

        // Taken out, the formula is said to be gone.
        (text, outcome) = PlaceCommand.Size(shared, null, null);
        Assert.Contains(outcome.Changed, c => c.Contains("far / 4", StringComparison.Ordinal));
        Assert.Null(JsonNode.Parse(text)!["detector"]!["radius"]);

        // A number keeps the unit it is written in.
        (text, _) = PlaceCommand.Size(Write(With("""{ "value": 0.006, "unit": "m" }""")), null, 8.0);
        Assert.Equal(0.008, (double)JsonNode.Parse(text)!["detector"]!["radius"]!["value"]!);
    }

    /// <summary>A further plane is sized by its name and the detector's own plane is as it was.</summary>
    [Fact]
    public void AFurtherPlaneIsSizedByItself()
    {
        var (text, outcome) = PlaceCommand.Size(Write(WithMarks()), "back", 9.0);

        Assert.True(outcome.Applied);
        Assert.Equal("back", outcome.Name);
        Assert.Equal(9.0, (double)JsonNode.Parse(text)!["detector"]!["planes"]![0]!["radius"]!["value"]!);
        Assert.Null(JsonNode.Parse(text)!["detector"]!["radius"]);
    }

    /// <summary>What is no size is refused.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void WhatIsNoSizeIsRefused(double radius) =>
        Assert.Contains("radius-mm", Assert.Throws<EinzelException>(() => PlaceCommand.Size(Write(WithMarks()), null, radius)).Error.Path, StringComparison.Ordinal);
}
