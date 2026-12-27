using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>Planes ions are recorded at, added and named and taken out by a command.</summary>
[Collection("console")]
public sealed class PlaneCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-planes").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Lens(string kind = "template", string name = "einzel-lens")
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, kind, name);
        File.WriteAllText(path, ModelJson.Write(ModelJson.Parse(File.ReadAllText(path))));

        return path;
    }

    /// <summary>
    /// A plane put nowhere in particular is one the ions cross on their way: half way to the detector, facing it. An ion through
    /// free space is there at half its flight time, and Results says so.
    /// </summary>
    [Fact]
    public void OnePutNowhereInParticularIsHalfWay()
    {
        var path = Lens("example", "free-flight");
        var before = File.ReadAllText(path);

        Assert.Equal(0, Program.Main(["plane", "add", path]));

        var plane = Assert.Single(ModelJson.Parse(File.ReadAllText(path)).Record!.Planes!);
        Assert.Equal("plane 1", plane.Name);
        Assert.Equal([1.0, 0.0, 0.0], plane.Normal!.Value);

        var results = ResultsCommand.Execute(path);
        var there = Assert.Single(results.Recorded).AlongNormal!;
        var arrives = results.Classes.SelectMany(c => c.Figures).Single(f => f.Name == "flightTime").Measured!;
        Assert.Equal(0.5 * arrives.Value, there.MeanTimeUs, 1e-9 * arrives.Value);
        Assert.Equal(plane.PlanePoint!.Value[0], there.MeanPositionMm[0], 1e-9);
        Assert.Empty(ResultsCommand.Execute(path, preview: true).Recorded);

        // Taken out again, nothing is left of it.
        Assert.Equal(0, Program.Main(["plane", "remove", path, "--plane", "plane 1"]));
        Assert.Equal(before, File.ReadAllText(path));
    }

    /// <summary>One given a place and a way has them, and is listed with a setting for each of its numbers that moves it.</summary>
    [Fact]
    public void WhereItIsAndTheWayThroughAreSettings()
    {
        var path = Lens();

        Assert.Equal(0, Program.Main(["plane", "add", path, "--at-mm", "40,1,0", "--facing", "0,1,0", "--name", "exit"]));
        Assert.Equal(0, Program.Main(["plane", "add", path]));
        Assert.Equal(["exit", "plane 2"], PlaneCommand.Names(path));

        var settings = OutlineCommand.Execute(path).Settings.Where(s => s.Path.StartsWith("record/", StringComparison.Ordinal)).ToList();
        Assert.Equal(12, settings.Count);
        Assert.All(settings, s => Assert.Equal(ModelSettings.Flight, s.Group));
        Assert.Equal(("position x of exit", 40.0, "mm"), (settings[0].Label, settings[0].Value!.Value, settings[0].Unit));
        Assert.Equal(("position y of exit", 1.0), (settings[1].Label, settings[1].Value!.Value));
        Assert.Equal(("way through exit, y", 1.0), (settings[4].Label, settings[4].Value!.Value));
        Assert.Equal("position z of plane 2", ModelSettings.LabelOf("record/planes/1/planePoint/z"));

        Assert.Equal(0, Program.Main(["outline", path, "--set", "record/planes/0/planePoint/x=55"]));
        Assert.Equal(55.0, ModelJson.Parse(File.ReadAllText(path)).Record!.Planes![0].PlanePoint!.Value[0]);
    }

    /// <summary>
    /// It lies as the detector does where the source is off the axis, and a second is past the first. A detector the straight
    /// way runs along says nothing of how a plane across that way lies.
    /// </summary>
    [Fact]
    public void ItIsParallelToTheDetectorAndPastTheLast()
    {
        var path = Lens();
        var model = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path))).Model!;
        Assert.NotEqual(model.DetectorPoint.Y, model.SourcePosition.Y);

        File.WriteAllText(path, PlaneCommand.Add(path).Text);
        File.WriteAllText(path, PlaneCommand.Add(path).Text);

        var planes = ModelJson.Parse(File.ReadAllText(path)).Record!.Planes!;
        Assert.All(planes, plane => Assert.Equal([1.0, 0.0, 0.0], plane.Normal!.Value));

        var (from, to) = (model.SourcePosition.X * 1e3, model.DetectorPoint.X * 1e3);
        Assert.Equal(from + (0.5 * (to - from)), planes[0].PlanePoint!.Value[0], 1e-6);
        Assert.Equal(from + (0.75 * (to - from)), planes[1].PlanePoint!.Value[0], 1e-6);

        var along = Lens("example", "free-flight");
        var root = JsonNode.Parse(File.ReadAllText(along))!;
        root["detector"]!["normal"]!["value"] = new JsonArray(-0.1, 1.0, 0.0);
        File.WriteAllText(along, root.ToJsonString());
        File.WriteAllText(along, PlaneCommand.Add(along).Text);
        Assert.Equal([1.0, 0.0, 0.0], ModelJson.Parse(File.ReadAllText(along)).Record!.Planes![0].Normal!.Value);
    }

    /// <summary>Each kind of ion has its own crossings, the heavier one later by the square root of the masses.</summary>
    [Fact]
    public void EachKindOfIonIsRecordedApart()
    {
        var path = Lens("example", "free-flight");
        File.WriteAllText(path, IonCommand.Add(path, 2000.0).Text);
        File.WriteAllText(path, PlaneCommand.Add(path).Text);

        var results = ResultsCommand.Execute(path);
        Assert.Empty(results.Recorded);

        var times = results.Ions.Select(ion => ion.Recorded.Single().AlongNormal!.MeanTimeUs).ToList();
        Assert.Equal(Math.Sqrt(2000.0 / results.Ions[0].MassToChargeDa), times[1] / times[0], 1e-9);
    }

    /// <summary>A name twice, a plane there is not, a way that is none, and a model that flies no ion one at a time are each refused by name.</summary>
    [Fact]
    public void WhatCannotBeDoneIsRefused()
    {
        var path = Lens();
        File.WriteAllText(path, PlaneCommand.Add(path, name: "exit").Text);
        var before = File.ReadAllText(path);

        Assert.Contains("already", Assert.Throws<EinzelException>(() => PlaneCommand.Add(path, name: "exit")).Error.Constraint, StringComparison.Ordinal);
        Assert.Contains("1 exit", Assert.Throws<EinzelException>(() => PlaneCommand.Remove(path, "slit")).Error.Suggestion, StringComparison.Ordinal);
        Assert.NotEqual(0, Program.Main(["plane", "add", path, "--facing", "0,0,0"]));
        Assert.NotEqual(0, Program.Main(["plane", "add", path, "--facing", "1,0"]));
        Assert.NotEqual(0, Program.Main(["plane", "rename", path, "--plane", "exit"]));
        Assert.Equal(before, File.ReadAllText(path));

        var density = Lens("example", "drift-tube-diffusion");
        var refused = PlaneCommand.Add(density).Outcome;
        Assert.False(refused.Applied);
        Assert.Empty(refused.Changed);
        Assert.Contains("density", refused.Errors[0].Constraint, StringComparison.Ordinal);
    }

    /// <summary>A reflectron's detector is where its source is, near enough, so the way through a plane is still the way its ions set off.</summary>
    [Fact]
    public void ASourceAtItsDetectorGetsAPlaneAhead()
    {
        var path = Lens("example", "free-flight");
        var model = ModelJson.Parse(File.ReadAllText(path));
        File.WriteAllText(path, ModelJson.Write(model with { Detector = model.Detector! with { PlanePoint = model.Source!.Position } }));

        var plane = ModelJson.Parse(PlaneCommand.Add(path).Text).Record!.Planes![0];
        Assert.Equal(10.0, plane.PlanePoint!.Value[0] - model.Source.Position!.Value[0], 1e-9);
        Assert.Equal([1.0, 0.0, 0.0], plane.Normal!.Value);
    }

    /// <summary>
    /// The picture has it: an open square where the detector has one with a cross, and an arrow the way through it.
    /// </summary>
    [Fact]
    public void ThePictureShowsWhereItIs()
    {
        var path = Lens();
        var before = ViewportPicture.EndMarks(ViewportCommand.Execute(path));
        File.WriteAllText(path, PlaneCommand.Add(path, [40.0, 0.0, 0.0], [1.0, 0.0, 0.0]).Text);
        var outcome = ViewportCommand.Execute(path);
        var added = ViewportPicture.EndMarks(outcome).Skip(before.Count).ToList();

        Assert.Equal("plane 1", Assert.Single(outcome.Ends!.RecordingPlanes).Name);
        Assert.Equal(3, added.Count);

        // The square lies in the plane, and the arrow leaves its middle along the way through.
        Assert.Equal(15, added[0].PointsMm.Count);
        Assert.All(Enumerable.Range(0, 5), i => Assert.Equal(40.0, added[0].PointsMm[3 * i], 1e-9));
        Assert.Equal([40.0, 0.0, 0.0], added[1].PointsMm.Take(3));
        Assert.Equal(40.0 + (2.0 * outcome.Ends.SpanMm), added[1].PointsMm[3], 1e-9);
        Assert.Equal(added[1].PointsMm.Skip(3).Take(3), added[2].PointsMm.Skip(3).Take(3));
    }

    /// <summary>Of planes called alike, or by each other's numbers, the number with its mark says which.</summary>
    [Fact]
    public void ANumberWithItsMarkIsNeverAName()
    {
        var path = Lens();

        foreach (var name in new[] { "2", "1" })
        {
            File.WriteAllText(path, PlaneCommand.Add(path, name: name).Text);
        }

        Assert.Equal("removed 1", Assert.Single(PlaneCommand.Remove(path, "1").Outcome.Changed));
        Assert.Equal("removed 2", Assert.Single(PlaneCommand.Remove(path, "#1").Outcome.Changed));
        Assert.Equal("removed 1", Assert.Single(PlaneCommand.Remove(path, "#2").Outcome.Changed));
        Assert.DoesNotContain("-0", System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["record"]!.ToJsonString(), StringComparison.Ordinal);
    }
}
