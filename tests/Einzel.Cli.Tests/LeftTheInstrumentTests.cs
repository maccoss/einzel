using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>
/// An ion that flew out of the instrument is not one the instrument holds, though both are still flying when the time runs out.
/// </summary>
public sealed class LeftTheInstrumentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-left", Guid.NewGuid().ToString("N"));

    /// <summary>A project of its own for each test.</summary>
    public LeftTheInstrumentTests() => InitCommand.Execute(_root, withGit: false);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // The empty box, its electrode at nothing, with ions sent a way. 100 V on m/z 500 is 6.2 mm/us, so 100 us is 0.6 m.
    private string Box(double headingX, double headingY, Action<JsonNode>? change = null)
    {
        var path = Path.Combine(_root, "models", "box.json");

        ProjectCommands.New(path, "template", "empty-flat-box", dryRun: false);

        var model = JsonNode.Parse(File.ReadAllText(path))!;

        model["source"]!["direction"] = new JsonObject { ["value"] = new JsonArray(headingX, headingY, 0.0) };
        model["source"]!["cloud"] = JsonNode.Parse("""{ "ions": 12, "seed": 3, "transverseSpread": { "value": 0.2, "unit": "mm" }, "temperature": { "value": 300, "unit": "K" } }""");
        model["transport"]!["maximumFlightTime"] = JsonNode.Parse("""{ "value": 100, "unit": "us" }""");
        change?.Invoke(model);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private RunOutcome Run(string path)
    {
        var (run, validation) = RunCommand.Execute(path, new ProjectLayout(_root), exportVtu: false, DateTimeOffset.UnixEpoch);

        Assert.True(run is not null, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return run;
    }

    /// <summary>Ions sent out of the box away from the detector are lost to it, whether or not they push on each other.</summary>
    /// <param name="push">Whether they do.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIonThatFlewOutIsNotHeld(bool push)
    {
        var run = Run(Box(-1.0, 0.0, m =>
        {
            if (push)
            {
                m["transport"]!["spaceCharge"] = "direct";
            }
        }));

        var cloud = run.Ensemble!;

        Assert.Equal("LeftInstrument", run.Outcome);
        Assert.Equal(0.0, cloud.Confined!.Value);
        Assert.Equal([new LossChannel("left the instrument", 12)], cloud.Losses);
        Assert.All(cloud.Events, e => Assert.Equal("LeftInstrument", e.Outcome));
    }

    /// <summary>One whose way crosses the detector's plane is still on its way to it, unless the detector has an edge and it will pass outside.</summary>
    /// <param name="radius">The detector's radius in millimeters, or none for a plane without an edge.</param>
    /// <param name="ending">What becomes of the ions.</param>
    [Theory]
    [InlineData(null, "still in flight at the time limit")]
    [InlineData(5.0, "left the instrument")]
    public void OneOnItsWayToTheDetectorHasNotLeft(double? radius, string ending)
    {
        // Nearly straight up, so that it is a long way over the box and well short of the detector's plane.
        var path = Box(0.02, 1.0, m =>
        {
            m["transport"]!["maximumFlightTime"] = JsonNode.Parse("""{ "value": 20, "unit": "us" }""");
            m["source"]!["cloud"]!["temperature"] = JsonNode.Parse("""{ "value": 0, "unit": "K" }""");

            if (radius is { } edge)
            {
                m["detector"]!["radius"] = new JsonObject { ["value"] = edge, ["unit"] = "mm" };
            }
        });

        Assert.Equal([new LossChannel(ending, 12)], Run(path).Ensemble!.Losses);
    }

    /// <summary>A further plane is a detector to be on the way to as much as the first is.</summary>
    [Fact]
    public void AFurtherPlaneIsOnTheWayToo()
    {
        // Nearly straight up and a little to the left, where the second detector's plane is: over the box, and away from the first.
        var path = Box(-0.02, 1.0, m =>
        {
            m["transport"]!["maximumFlightTime"] = JsonNode.Parse("""{ "value": 20, "unit": "us" }""");
            m["source"]!["cloud"]!["temperature"] = JsonNode.Parse("""{ "value": 0, "unit": "K" }""");
            m["detector"]!["planes"] = JsonNode.Parse(
                """[{ "name": "far", "planePoint": { "value": [-1000, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } }]""");
        });

        Assert.Equal([new LossChannel("still in flight at the time limit", 12)], Run(path).Ensemble!.Losses);
    }

    /// <summary>Where a model solves nothing there is no box to be out of, and nothing is said to have left it.</summary>
    [Fact]
    public void EmptySpaceHasNoOutside()
    {
        // Wide of a small detector, which is what is said to have left a box.
        var path = Box(0.02, 1.0, m =>
        {
            m["fields"] = JsonNode.Parse("""[{ "type": "fieldFree" }]""");
            m["transport"]!["maximumFlightTime"] = JsonNode.Parse("""{ "value": 20, "unit": "us" }""");
            m["detector"]!["radius"] = JsonNode.Parse("""{ "value": 5, "unit": "mm" }""");
        });

        Assert.Equal("still in flight at the time limit", Assert.Single(Run(path).Ensemble!.Losses).Surface);
    }

    /// <summary>The picture ends such a path a little way outside, marks it as lost and says where it went, and so is a picture of the instrument.</summary>
    [Fact]
    public void ThePictureIsOfTheInstrument()
    {
        var path = Box(-1.0, 0.0);
        var model = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path))).Model!;
        var scene = ViewportCommand.Execute(path);
        var (min, max) = DetectorTally.InstrumentBox(model)!.Value;
        var beyond = 0.1 * Math.Max(max.X - min.X, max.Y - min.Y) * 1e3;

        Assert.NotEmpty(scene.Trajectories);
        Assert.All(scene.Trajectories, p =>
        {
            Assert.Equal(PathEnd.Lost, p.End);
            Assert.False(p.GaveUp);
            Assert.Equal("left the instrument", p.Fate);
            Assert.Equal((min.X * 1e3) - beyond, p.PointsMm[^1][0], 1e-6);
            Assert.Equal(p.PointsMm.Count, p.TimesUs!.Count);

            // At the speed it had, which is even to the end, there being no field.
            Assert.InRange(p.TimesUs[^1], 0.1, 5.0);
        });
    }

    /// <summary>The part that is drawn has as many points in it however long the ion flies on for afterwards.</summary>
    [Fact]
    public void HowLongItIsGoneForChangesNothingDrawn()
    {
        IReadOnlyList<TrajectoryPath> Drawn(double limitUs)
        {
            var path = Box(0.0, 1.0, m =>
            {
                m["parameters"]!["platePotential"]!["value"] = 400.0;
                m["transport"]!["maximumFlightTime"] = JsonNode.Parse($$"""{ "value": {{limitUs}}, "unit": "us" }""");
            });

            var drawn = ViewportCommand.Execute(path).Trajectories;
            File.Delete(path);

            return drawn;
        }

        // Both long enough for all of them to be gone.
        var (soon, late) = (Drawn(60.0), Drawn(6000.0));

        Assert.NotEmpty(soon);
        Assert.All(soon.Zip(late), pair =>
        {
            Assert.Equal("left the instrument", pair.First.Fate);
            Assert.Equal("left the instrument", pair.Second.Fate);
            Assert.True(pair.First.PointsMm.Count > 20, $"{pair.First.PointsMm.Count} points");
            Assert.InRange(pair.Second.PointsMm.Count, 0.8 * pair.First.PointsMm.Count, 1.25 * pair.First.PointsMm.Count);
        });
    }

    /// <summary>One ion alone that left is said to have left, by a run and by a preview, and not that its integration ended.</summary>
    [Fact]
    public void OneIonThatLeftIsSaidTo()
    {
        var path = Box(-1.0, 0.0, m => m["source"]!.AsObject().Remove("cloud"));
        var ran = Run(path).FlightTime!.Warnings;
        var seen = PreviewCommand.Execute(path).FlightTime.Warnings;

        Assert.All([ran, seen], all => Assert.StartsWith("the ion left the instrument", all.Single(w => w.Code == "TRAJECTORY_INCOMPLETE").Message, StringComparison.Ordinal));

        File.Delete(path);

        var held = Box(0.02, 1.0, m =>
        {
            m["source"]!.AsObject().Remove("cloud");
            m["transport"]!["maximumFlightTime"] = JsonNode.Parse("""{ "value": 20, "unit": "us" }""");
        });

        Assert.StartsWith("an integration ended as", Run(held).FlightTime!.Warnings.Single(w => w.Code == "TRAJECTORY_INCOMPLETE").Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// In a sequence, an ion that leaves during a phase in which ions are flown is lost in it, and what is beyond the grid when they become a density
    /// is lost there. Either way every ion launched is held, arrived or lost.
    /// </summary>
    /// <param name="heading">Which way along x they fly.</param>
    /// <param name="microseconds">For how long.</param>
    /// <param name="channel">What they are lost to.</param>
    [Theory]
    [InlineData(-1.0, 100.0, "left the instrument")]
    [InlineData(1.0, 4.0, "outside the density's grid")]
    public void InASequenceItIsLostInItsPhase(double heading, double microseconds, string channel)
    {
        var path = Box(heading, 0.0, m =>
        {
            m["transport"]!["gas"] = JsonNode.Parse("""{ "model": "hardSphere", "pressure": { "value": 0.003, "unit": "mbar" }, "temperature": { "value": 300, "unit": "K" }, "mass": { "value": 4.0026, "unit": "Da" }, "crossSection": { "value": 20, "unit": "angstrom^2" } }""");

            // The ions start at 5 mm and have come no nearer than some 30 by then.
            m["transport"]!["densityGrid"] = JsonNode.Parse("""{ "minX": { "value": 50, "unit": "mm" }, "maxX": { "value": 95, "unit": "mm" }, "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" }, "intervalsX": 16, "intervalsY": 16 }""");
            m["sequence"] = JsonNode.Parse($$"""[{ "name": "fly", "duration": { "value": {{microseconds}}, "unit": "us" }, "mode": "trajectory" }, { "name": "cool", "duration": { "value": 0.0001, "unit": "us" }, "mode": "diffusion" }]""");
        });

        var sequence = Run(path).Sequence!;
        var lost = Assert.Single(sequence.Losses);

        Assert.Equal(channel, lost.Surface);
        Assert.Equal(12.0, lost.Ions, 9);
        Assert.Equal(heading > 0.0 ? 12.0 : 0.0, sequence.Phases[0].Population, 9);
        Assert.Equal(0.0, sequence.Phases[1].Population, 9);
    }
}
