using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Io;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel electrode corner</c>: shaping an electrode by the corners of its outline.</summary>
public sealed class ElectrodeCornerTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-corner").FullName;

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

    private static ElectrodeEditOutcome Do(string path, string name, CornerChange change)
    {
        var (text, outcome) = ElectrodeCommand.Corner(path, name, change);

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
        File.WriteAllText(path, text);
        return outcome;
    }

    private static double[][] Corners(string path, string name) =>
        [.. ElectrodeCommand.Find(path, name, 0)!.Corners.Select(c => c.AtMm!.Select(v => Math.Round(v, 9)).ToArray())];

    private static string[] Own(string path) =>
        [.. ModelJson.Parse(File.ReadAllText(path)).Parameters!.Keys.Where(k => k.Contains("Corner", StringComparison.Ordinal) && k.Contains("Shift", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Every corner of every electrode of every shipped device that has corners: that one goes by exactly what was asked, in every
    /// copy, and every other corner of every electrode stays where it is.
    /// </summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void OneCornerGoesAndNothingElseDoes(string name)
    {
        var path = Model(name);
        var before = ElectrodeCommand.List(path).Electrodes;
        var (made, refused) = (0, 0);

        var corners = before.SelectMany(e => e.Outlines.SelectMany(a => e.Drawn[a][0].Where(p => p.Corner).Select(p => (Electrode: e, Along: a, p.Entry))));

        Parallel.ForEach(corners, corner =>
                {
                    var (electrode, along, entry) = corner;
                    var after = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
                    double[] by = [0.03, 0.02];
                    var (text, outcome) = ElectrodeCommand.Corner(
                        path, electrode.Name, new CornerChange(entry + 1, by) { Along = along.ToString() }, electrode.Element);

                    if (!outcome.Applied)
                    {
                        Interlocked.Increment(ref refused);
                        Assert.NotEmpty(outcome.Errors);
                        return;
                    }

                    Interlocked.Increment(ref made);
                    File.WriteAllText(after, text);
                    var now = ElectrodeCommand.List(after).Electrodes;

                    Assert.Equal(before.Count, now.Count);

                    foreach (var (was, now1) in before.Zip(now))
                    {
                        if (was.Name != electrode.Name || was.Element != electrode.Element)
                        {
                            Assert.Equal(was.LowMm!, now1.LowMm!, (a, b) => Math.Abs(a - b) < 1e-9);
                            Assert.Equal(was.HighMm!, now1.HighMm!, (a, b) => Math.Abs(a - b) < 1e-9);
                            continue;
                        }

                        foreach (var (from, to) in was.Drawn[along].Zip(now1.Drawn[along]))
                        {
                            Assert.Equal(from.Count, to.Count);

                            foreach (var (p, q) in from.Zip(to))
                            {
                                Assert.Equal(p.Entry, q.Entry);
                                Assert.Equal(p.A + (p.Entry == entry ? by[0] : 0.0), q.A, 1e-9);
                                Assert.Equal(p.B + (p.Entry == entry ? by[1] : 0.0), q.B, 1e-9);
                            }
                        }
                    }
                });

        output.WriteLine($"{name}: {made} corners moved, {refused} refused");
        Assert.True(made > 0 || refused == 0, name);
    }

    /// <summary>A plate that is given corners and not yet moved by them is the plate it was: the field is the same.</summary>
    [Theory]
    [InlineData("empty-round-box", "ring", null)]
    [InlineData("empty-flat-box", "plate", null)]
    [InlineData("empty-3d-box", "plate", "x")]
    [InlineData("empty-3d-box", "plate", "y")]
    [InlineData("empty-3d-box", "plate", "z")]
    public void AnOutlineOfTheSameShapeIsTheSameElectrode(string name, string electrode, string? along)
    {
        var path = Model(name);
        var was = ElectrodeCommand.Find(path, electrode, 0)!;
        double[][] places = [[25, 3, 0], [33, 7, 1], [50, 6, 0], [68, 11, 2]];
        double[] Read() => [.. places.Select(p => ProbeCommand.Execute(path, new ProbeRequest(new Vec3(p[0], p[1], p[2]))).Samples[0].PotentialV!.Value)];
        var before = Read();

        Do(path, electrode, new CornerChange(2, [0, 0]) { Adds = true, Along = along });

        var now = ElectrodeCommand.Find(path, electrode, 0)!;
        Assert.Equal(along is null ? "polygon" : "prism", now.Shape);
        Assert.Equal(5, now.Corners.Count);
        Assert.Equal(was.LowMm!, now.LowMm!, (a, b) => Math.Abs(a - b) < 1e-9);
        Assert.Equal(was.HighMm!, now.HighMm!, (a, b) => Math.Abs(a - b) < 1e-9);

        foreach (var (a, b) in before.Zip(Read()))
        {
            Assert.Equal(a, b, 1e-6);
        }
    }

    /// <summary>What moved a rectangle and made it longer still does once it is an outline.</summary>
    [Fact]
    public void TheSettingsOfARectangleStillPlaceIt()
    {
        var path = Model("empty-round-box");
        Do(path, "ring", new CornerChange(4, [3, 0]));
        Assert.Equal([[45, 6], [55, 6], [55, 14], [48, 14]], Corners(path, "ring"));

        Assert.Equal(0, Program.Main(["outline", path, "--set", "ringCenterX=60", "--set", "ringSizeX=20", "--set", "ringInnerRadius=5"]));
        Assert.Equal([[50, 5], [70, 5], [70, 14], [53, 14]], Corners(path, "ring"));

        // The whole of it is moved by the one setting it was moved by before.
        var (_, moved) = ElectrodeCommand.Move(path, "ring", [2, 0]);
        Assert.Equal("ring 2 mm along x: ringCenterX 60 to 62 mm", Assert.Single(moved.Changed));
    }

    /// <summary>
    /// A corner added is half way between two and belongs to neither: dragging either leaves it. The settings that move
    /// single corners are called by the number each corner has now, and a study that names one is spoken of.
    /// </summary>
    [Fact]
    public void ACornerAddedStandsByItself()
    {
        var path = Model("empty-round-box");
        Do(path, "ring", new CornerChange(1, [2, 1]));
        Assert.Equal(["ringCorner1ShiftX", "ringCorner1ShiftY"], Own(path));

        Assert.Empty(Do(path, "ring", new CornerChange(1, [0, -0.5]) { Adds = true }).Notes);
        Assert.Equal([[47, 7], [51, 6], [55, 6], [55, 14], [45, 14]], Corners(path, "ring"));

        // It goes by its own settings, and the one it was made from by its own.
        Do(path, "ring", new CornerChange(1, [-1, 0]));
        Do(path, "ring", new CornerChange(3, [0, 1]));
        Assert.Equal([[46, 7], [51, 6], [55, 7], [55, 14], [45, 14]], Corners(path, "ring"));

        var again = Do(path, "ring", new CornerChange(1, [0, 0]) { Adds = true });
        Assert.Contains("a study that varies one", Assert.Single(again.Notes), StringComparison.Ordinal);
        Assert.Equal([[46, 7], [48.5, 6.5], [51, 6], [55, 7], [55, 14], [45, 14]], Corners(path, "ring"));
        Assert.Equal(
            ["ringCorner1ShiftX", "ringCorner1ShiftY", "ringCorner2ShiftX", "ringCorner2ShiftY", "ringCorner3ShiftX", "ringCorner3ShiftY", "ringCorner4ShiftY"],
            Own(path));

        foreach (var (setting, declared) in ModelJson.Parse(File.ReadAllText(path)).Parameters!.Where(p => p.Key.StartsWith("ringCorner", StringComparison.Ordinal)))
        {
            Assert.Contains($"corner {setting["ringCorner".Length]} of 'ring' is along {char.ToLowerInvariant(setting[^1])}", declared.Description, StringComparison.Ordinal);
        }

        // The last corner's next is the first.
        Do(path, "ring", new CornerChange(6, [0, 0]) { Adds = true });
        Assert.Equal([45.5, 10.5], Corners(path, "ring")[^1]);
    }

    /// <summary>A corner taken out takes its own settings with it and no others.</summary>
    [Fact]
    public void ACornerTakenOutTakesItsSettings()
    {
        var path = Model("empty-round-box");
        Do(path, "ring", new CornerChange(1, [2, 1]));
        Do(path, "ring", new CornerChange(3, [1, 1]));
        Do(path, "ring", new CornerChange(1, [0, 0]) { Removes = true });

        Assert.Equal([[55, 6], [56, 15], [45, 14]], Corners(path, "ring"));
        Assert.Equal(["ringCorner2ShiftX", "ringCorner2ShiftY"], Own(path));

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Corner(path, "ring", new CornerChange(1, [0, 0]) { Removes = true }));
        Assert.Contains("three corners", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A setting made for a corner of another electrode keeps its name, whichever outline it is used in.</summary>
    [Fact]
    public void ASettingOfAnotherElectrodeIsNotRenumbered()
    {
        var path = Model("empty-round-box");
        Do(path, "ring", new CornerChange(2, [2, 0]));
        File.WriteAllText(path, File.ReadAllText(path).Replace("ringCorner2ShiftX", "coneCorner2ShiftX", StringComparison.Ordinal));

        Do(path, "ring", new CornerChange(1, [0, 0]) { Adds = true });
        Assert.Equal([[45, 6], [51, 6], [57, 6], [55, 14], [45, 14]], Corners(path, "ring"));
        Assert.Contains("coneCorner2ShiftX", Own(path));
    }

    /// <summary>A corner whose setting is a formula can have one added after it: the new one stands half way, and moves by itself.</summary>
    [Fact]
    public void ACornerIsAddedAfterOneTiedToAFormula()
    {
        var path = Model("empty-round-box");
        Do(path, "ring", new CornerChange(1, [2, 0]));
        File.WriteAllText(path, ParameterCommand.Tie(path, "ringCorner1ShiftX", "ringSizeX / 5").Text);
        Assert.Equal([47, 6], Corners(path, "ring")[0]);

        Do(path, "ring", new CornerChange(1, [0, 0]) { Adds = true });
        Assert.Equal([[47, 6], [51, 6], [55, 6], [55, 14], [45, 14]], Corners(path, "ring"));
        Do(path, "ring", new CornerChange(2, [1, 1]));
        Assert.Equal([[47, 6], [52, 7], [55, 6], [55, 14], [45, 14]], Corners(path, "ring"));
        Assert.Equal("ringSizeX / 5", ModelJson.Parse(File.ReadAllText(path)).Parameters!["ringCorner1ShiftX"].Expression);
    }

    /// <summary>A corner added to a set whose copies differ in shape is half way in every one, which is where the picture shows it.</summary>
    [Fact]
    public void ACornerAddedIsHalfWayInEveryCopy()
    {
        var path = Model("ion-funnel");
        var rings = ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == "ring");
        double[][] Of(DeclaredElectrode e, int copy) => [.. e.CornersAlong('z', $"ring-{copy}").Select(c => c.AtMm!.ToArray())];
        var before = Enumerable.Range(0, rings.Copies).Select(i => Of(rings, i)).ToList();

        Assert.True(Math.Abs(before[0][1][1] - before[^1][1][1]) > 1.0);
        Do(path, "ring", new CornerChange(2, [0.1, 0.25]) { Adds = true });
        var after = ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == "ring");

        for (var i = 0; i < before.Count; i++)
        {
            var now = Of(after, i);

            Assert.Equal(5, now.Length);
            Assert.Equal((0.5 * (before[i][1][0] + before[i][2][0])) + 0.1, now[2][0], 1e-9);
            Assert.Equal((0.5 * (before[i][1][1] + before[i][2][1])) + 0.25, now[2][1], 1e-9);
            Assert.Equal(before[i][1], now[1]);
            Assert.Equal(before[i][2], now[3]);
        }

        // Dragged again it goes by what was asked, and so do its neighbors without it.
        Do(path, "ring", new CornerChange(3, [0, 0.5]));
        Do(path, "ring", new CornerChange(2, [0, 0.125]));
        var last = Of(ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == "ring"), 7);

        Assert.Equal((0.5 * (before[7][1][1] + before[7][2][1])) + 0.75, last[2][1], 1e-9);
        Assert.Equal(before[7][1][1] + 0.125, last[1][1], 1e-9);

        // One added after a corner that was moved has a setting of its own for that, and is not carried when that one moves again.
        path = Path.Combine(_root, "moved.json");
        ProjectCommands.New(path, "template", "ion-funnel");
        Do(path, "ring", new CornerChange(2, [0, 0.5]));
        Do(path, "ring", new CornerChange(2, [0, 0]) { Adds = true });
        Assert.Equal(["ringCorner2ShiftY", "ringCorner3ShiftY"], Own(path));
        var stood = Of(ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == "ring"), 7)[2];
        Do(path, "ring", new CornerChange(2, [0, 0.25]));
        Assert.Equal(["ringCorner2ShiftY", "ringCorner3ShiftY"], Own(path));
        Assert.Equal(stood, Of(ElectrodeCommand.List(path).Electrodes.Single(e => e.Name == "ring"), 7)[2]);
    }

    /// <summary>Where a name that a study may use comes to mean another corner it is said, also where the one that had it is gone; and not otherwise.</summary>
    [Fact]
    public void AnotherCornerUnderAnOldNameIsWarnedOf()
    {
        var path = Model("empty-round-box");
        Do(path, "ring", new CornerChange(2, [2, 0]));
        Do(path, "ring", new CornerChange(3, [1, 0]));

        Assert.Contains(Do(path, "ring", new CornerChange(2, [0, 0]) { Removes = true }).Notes, n => n.Contains("may vary another corner", StringComparison.Ordinal));
        Assert.Equal(["ringCorner2ShiftX"], Own(path));

        // The one made has a shift of its own, under the name of the one after it.
        Assert.Contains(Do(path, "ring", new CornerChange(1, [0, 0]) { Adds = true }).Notes, n => n.Contains("may vary another corner", StringComparison.Ordinal));
        Assert.Equal(["ringCorner2ShiftX", "ringCorner2ShiftY", "ringCorner3ShiftX"], Own(path));

        // Corner 3 is called 4, and nothing was called 4 or 2.
        File.Delete(path);
        Model("empty-round-box");
        Do(path, "ring", new CornerChange(3, [1, 0]));
        Assert.DoesNotContain(Do(path, "ring", new CornerChange(1, [0, 0]) { Adds = true }).Notes, n => n.Contains("may vary another corner", StringComparison.Ordinal));
        Assert.Equal(["ringCorner2ShiftX", "ringCorner4ShiftX"], Own(path));
    }

    /// <summary>Corners drawn out past a hole's end say that it is closed, and those that leave it open say nothing.</summary>
    [Fact]
    public void AHoleTheCornersCoverIsSaid()
    {
        static bool Closed(ElectrodeEditOutcome outcome) => outcome.Notes.Any(n => n.Contains("no longer does", StringComparison.Ordinal));

        var path = Model("empty-3d-box");
        File.WriteAllText(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 2.0, Through = "x" }).Text);

        // A little farther out is still within the hole, which reaches past the metal by its own width.
        Assert.False(Closed(Do(path, "plate", new CornerChange(1, [-1, 0]) { Along = "z" })));
        var second = Do(path, "plate", new CornerChange(2, [5, 0]));
        var third = Do(path, "plate", new CornerChange(3, [5, 0]));
        Assert.True(Closed(second) ^ Closed(third), "said once, by the move that closes it");

        // A cross-section has the same said of it.
        path = Model("empty-flat-box");
        File.WriteAllText(path, ElectrodeCommand.Cut(path, "plate", new NewHole { SizeMm = [2.0, 8.0], AtMm = [50, 11] }).Text);
        Assert.False(Closed(Do(path, "plate", new CornerChange(1, [1, 0]))));
        Assert.True(Closed(Do(path, "plate", new CornerChange(3, [0, 8]))) ^ Closed(Do(path, "plate", new CornerChange(4, [0, 8]))));
    }

    /// <summary>Corners that leave all of an electrode inside its own hole are refused.</summary>
    [Fact]
    public void CornersThatLeaveNothingAreRefused()
    {
        var path = Model("empty-flat-box");
        File.WriteAllText(path, ElectrodeCommand.Cut(path, "plate", new NewHole { SizeMm = [40.0, 3.0], AtMm = [50, 11] }).Text);
        Do(path, "plate", new CornerChange(1, [0, 3]));
        Do(path, "plate", new CornerChange(2, [0, 3]));
        Do(path, "plate", new CornerChange(3, [0, -0.6]));
        var (_, outcome) = ElectrodeCommand.Corner(path, "plate", new CornerChange(4, [0, -0.6]));

        Assert.False(outcome.Applied);
        Assert.Contains("nothing would be left", Assert.Single(outcome.Errors).Constraint, StringComparison.Ordinal);
    }

    /// <summary>A model with a coordinate missing is refused by naming it, and not as a defect.</summary>
    [Theory]
    [InlineData("empty-3d-box", "plate", "minX", "z", false)]
    [InlineData("empty-round-box", "ring", "y", null, false)]
    [InlineData("empty-round-box", "ring", "y", null, true)]
    public void AMissingCoordinateIsNamed(string template, string name, string missing, string? along, bool adds)
    {
        var path = Model(template);

        if (along is null)
        {
            Do(path, name, new CornerChange(3, [0, 1]));
        }

        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var electrode = root["fields"]!.AsArray().SelectMany(f => (f!["solve"] ?? f["solve3d"])!["electrodes"]!.AsArray()).Single(e => (string?)e!["name"] == name)!;
        (along is null ? electrode["vertices"]![2]! : electrode).AsObject().Remove(missing);
        File.WriteAllText(path, root.ToJsonString());

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Corner(path, name, new CornerChange(3, [adds ? 0 : 1, adds ? 0 : 1]) { Along = along, Adds = adds }));
        Assert.Contains($"no '{missing}'", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A corner written as a number is changed in its own unit, and none is added.</summary>
    [Fact]
    public void ANumberIsChangedInItsOwnUnit()
    {
        var path = Model("empty-flat-box");
        var text = File.ReadAllText(path);
        var plate = text.IndexOf("\"name\": \"plate\"", StringComparison.Ordinal);
        var end = text.IndexOf("\"potential\"", plate, StringComparison.Ordinal);
        File.WriteAllText(path, text[..plate] + """
            "name": "plate", "shape": "polygon", "vertices": [
              { "x": { "value": 35, "unit": "mm" }, "y": { "value": 9000, "unit": "um" } },
              { "x": { "value": 65, "unit": "mm" }, "y": { "value": 9, "unit": "mm" } },
              { "x": { "value": 50, "unit": "mm" }, "y": { "value": 13, "unit": "mm" } } ],
            """ + text[end..]);

        Do(path, "plate", new CornerChange(1, [0, 0.25]));
        Do(path, "plate", new CornerChange(1, [0, 0]) { Adds = true });

        Assert.Equal([[35, 9.25], [50, 9.125], [65, 9], [50, 13]], Corners(path, "plate"));
        Assert.Contains("9250", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Empty(Own(path));
    }

    /// <summary>What cannot be done says why, and what to give instead.</summary>
    [Fact]
    public void WhatCannotBeDoneSaysWhy()
    {
        var (round, box, trap) = (Model("empty-round-box"), Model("empty-3d-box"), Model("linear-ion-trap"));
        var curve = ElectrodeCommand.Find(trap, "rodXPlusUpper", 0)!.Corners.First(c => c.Points > 1).Number;

        Refused(() => ElectrodeCommand.Corner(round, "ring", new CornerChange(5, [1, 0])), "/args/--corner", "has 4, counted from 1");
        Refused(() => ElectrodeCommand.Corner(round, "ring", new CornerChange(1, [0, 0])), "/args/--by-mm", "other than zero");
        Refused(() => ElectrodeCommand.Corner(round, "ring", new CornerChange(1, [0, -6.5])), "/args/--by-mm", "on the axis");
        Refused(() => ElectrodeCommand.Corner(round, "ring", new CornerChange(1, [1, 0]) { Removes = true }), "/args/--remove", "one at a time");
        Refused(() => ElectrodeCommand.Corner(round, "ring", new CornerChange(1, [1, 0]) { Along = "x" }), "/args/--along", "give z");
        Refused(() => ElectrodeCommand.Corner(box, "plate", new CornerChange(1, [1, 0])), "/args/--along", "--along x, y or z");
        Refused(() => ElectrodeCommand.Corner(trap, "rodXPlusUpper", new CornerChange(curve, [1, 0])), "/args/--corner", "settings its formula uses");
        Refused(() => ElectrodeCommand.Corner(Model("quadrupole-rf"), "rodXPlus", new CornerChange(1, [1, 0])), "/args/--name", "a prism are the ones");

        // An outline that crosses itself is the validator's to refuse, and leaves the file as it was.
        var (_, crossed) = ElectrodeCommand.Corner(round, "ring", new CornerChange(1, [5, 12]));
        Assert.False(crossed.Applied);
        Assert.NotEmpty(crossed.Errors);

        // On the axis is as near as it goes, and that is allowed.
        Assert.True(ElectrodeCommand.Corner(round, "ring", new CornerChange(1, [0, -6])).Outcome.Applied);

        static void Refused(Action act, string at, string how)
        {
            var refused = Assert.Throws<EinzelException>(act);
            Assert.Equal(at, refused.Error.Path);
            Assert.Contains(how, refused.Error.Suggestion, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A corner dragged goes where the mouse did, to the round step the picture goes in; the outline drawn on the way is the one the
    /// model has once it is dropped; and a handle is off the metal, so that there is metal left to move the electrode by.
    /// </summary>
    [Theory]
    [InlineData("empty-round-box", "ring", "side", 'z', 8)]
    [InlineData("empty-round-box", "ring", "iso", 'z', 8)]
    [InlineData("empty-round-box", "ring", "front", 'z', 0)]
    [InlineData("empty-flat-box", "plate", "iso", 'z', 0)]
    [InlineData("empty-3d-box", "plate", "side", 'z', 0)]
    [InlineData("empty-3d-box", "plate", "iso", 'x', 0)]
    [InlineData("empty-3d-box", "plate", "iso", 'y', 0)]
    [InlineData("ion-processor-3d", "hpRight", "iso", 'z', 0)]
    public void AHandleTakesItsCornerWithTheMouse(string name, string electrode, string view, char along, int handlesWanted)
    {
        const double Wide = 1600.0;
        const double High = 1200.0;

        var path = Model(name);
        var scene = ViewportCommand.Execute(path);
        double[] matrix = [.. new ViewportCamera(scene, ViewportPicture.Views[view]).Matrix(Wide / High)];
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == electrode);
        var declared = ElectrodeCommand.Find(path, electrode, holding.Element)!;
        var handles = ElectrodeHandles.Of(scene, null, holding, declared, null, matrix, Wide, High, along).Where(h => h.Corner is not null).ToList();

        output.WriteLine(string.Join(", ", handles.Select(h => $"{h.Corner!.Number}{(h.Corner.Adds ? "+" : "")} {h.XPx:F0},{h.YPx:F0}")));

        if (view == "front" && declared.Radial)
        {
            // Along its axis a ring's outline is seen from its edge.
            Assert.Empty(handles);
            return;
        }

        Assert.Equal([1, 2, 3, 4], handles.Where(h => !h.Corner!.Adds).Select(h => h.Corner!.Number));
        Assert.True(handlesWanted == 0 || handles.Count == handlesWanted, $"{handles.Count}");

        foreach (var handle in handles)
        {
            Assert.Same(handle, ElectrodeHandles.At(handles, handle.XPx, handle.YPx));

            var one = ElectrodeDrag.StepMm(Math.Sqrt((handle.AcrossPx * handle.AcrossPx) + (handle.DownPx * handle.DownPx)));
            var two = ElectrodeDrag.StepMm(Math.Sqrt((handle.AcrossTooPx * handle.AcrossTooPx) + (handle.DownTooPx * handle.DownTooPx)));
            double[] by = [2.0 * one, -1.0 * two];

            // Not quite on a step either way, as a hand is not.
            var (a, b) = (by[0] + (0.2 * one), by[1] - (0.2 * two));
            var step = ElectrodeHandles.Drag(handle, (a * handle.AcrossPx) + (b * handle.AcrossTooPx), (a * handle.DownPx) + (b * handle.DownTooPx));

            Assert.Equal(by, step.Corner!.ByMm, (p, q) => Math.Abs(p - q) < 1e-9);
            Assert.Equal((handle.Corner!.Number, handle.Corner.Adds), (step.Corner.Number, step.Corner.Adds));
            Assert.Equal(declared.Outlines.Length > 1 ? along.ToString() : null, step.Corner.Along);
            Assert.True(step.Same(ElectrodeHandles.Drag(handle, (a * handle.AcrossPx) + (b * handle.AcrossTooPx), (a * handle.DownPx) + (b * handle.DownTooPx))));
            Assert.False(step.Same(null) || step.Same(step with { Corner = step.Corner with { ByMm = [by[0], 0.0] } }) || step.Same(step with { Corner = null }));

            var going = ElectrodeDrag.Outline(scene, null, holding, declared, step, matrix, Wide, High);
            var (text, outcome) = ElectrodeCommand.Corner(path, electrode, step.Corner, declared.Element);
            Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));

            var after = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(after, text);
            var there = ElectrodeCommand.Find(after, electrode, declared.Element)!;

            // Asked for as a change of nothing, which draws the outline as it stands.
            var still = new ElectrodeStep('c', 0.0, [0.0, 0.0, 0.0]) { Corner = new CornerChange(1, [0.0, 0.0]) };
            var stands = ElectrodeDrag.Outline(scene, null, holding, there, still, matrix, Wide, High);

            Assert.Equal(stands.Count, going.Count);

            foreach (var (p, q) in stands.Zip(going))
            {
                Assert.Equal(p, q, (u, v) => Math.Abs(u - v) < 1e-6);
            }

            // Off the outline by as much as it stands off, and on the open side of it.
            var line = ElectrodeDrag.Outline(scene, null, holding, declared, still with { Corner = still.Corner with { Along = step.Corner.Along } }, matrix, Wide, High);
            Assert.False(line.Take(1).Any(l => Inside(l, handle.XPx, handle.YPx)) && line.Skip(1).Take(1).Any(l => Inside(l, handle.XPx, handle.YPx)));
        }

        static bool Inside(IReadOnlyList<double> line, double x, double y)
        {
            var inside = false;

            for (var i = 2; i + 1 < line.Count; i += 2)
            {
                if ((line[i + 1] > y) != (line[i - 1] > y) && x < line[i] + ((y - line[i + 1]) / (line[i - 1] - line[i + 1]) * (line[i - 2] - line[i])))
                {
                    inside = !inside;
                }
            }

            return inside;
        }
    }

    /// <summary>A box may say what it would be turned about without being turned, and a prism may not.</summary>
    [Fact]
    public void ABoxThatNamesAnAxisItIsNotTurnedAboutIsShaped()
    {
        var path = Model("empty-3d-box");
        var text = File.ReadAllText(path);
        var named = text.Replace("\"shape\": \"box\",", "\"shape\": \"box\", \"tiltAxis\": \"y\",", StringComparison.Ordinal);
        Assert.NotEqual(text, named);
        File.WriteAllText(path, named);

        Do(path, "plate", new CornerChange(1, [1, 0]) { Along = "z" });
        Assert.DoesNotContain("tiltAxis", File.ReadAllText(path), StringComparison.Ordinal);
    }

    /// <summary>The outline a view is taken to mean is the one it shows best, and moving the whole electrode takes its corners along.</summary>
    [Fact]
    public void TheOutlineIsTheOneTheViewShows()
    {
        var path = Model("empty-3d-box");
        var scene = ViewportCommand.Execute(path);
        var holding = ViewportElectrodes.Of(scene).Single(e => e.Name == "plate");
        var declared = ElectrodeCommand.Find(path, "plate", 0)!;
        double[] Matrix(string view) => [.. new ViewportCamera(scene, ViewportPicture.Views[view]).Matrix(1.5)];

        Assert.Equal('z', ElectrodeHandles.OutlineSeen(declared, Matrix("side"), 900, 600));
        Assert.Equal('x', ElectrodeHandles.OutlineSeen(declared, Matrix("front"), 900, 600));
        Assert.Equal('y', ElectrodeHandles.OutlineSeen(declared, Matrix("top"), 900, 600));

        var matrix = Matrix("side");
        ElectrodeHandle First(ElectrodeStep? step) => ElectrodeHandles.Of(scene, null, holding, declared, step, matrix, 900, 600, 'z')[0];
        var (from, to) = (First(null), First(new ElectrodeStep('x', 5, [5.0, 0.0, 0.0])));
        Assert.Equal(5.0 * from.AcrossPx, to.XPx - from.XPx, 1e-6);

        // A corner can be made on the two long sides. The plate's ends are too short here for a handle between theirs, and none is offered while one is in hand.
        var held = ElectrodeHandles.Of(scene, null, holding, declared, new ElectrodeStep('c', 1.0, [0.0, 0.0, 0.0]) { Corner = new CornerChange(1, [1.0, 0.0]) { Along = "z" } }, matrix, 900, 600, 'z');
        Assert.Equal([1, 3], ElectrodeHandles.Of(scene, null, holding, declared, null, matrix, 900, 600, 'z').Where(h => h.Corner is { Adds: true }).Select(h => h.Corner!.Number));
        Assert.Equal([1, 2, 3, 4], held.Where(h => h.Corner is not null).Select(h => h.Corner!.Number));
        Assert.DoesNotContain(held, h => h.Corner is { Adds: true });

        // Shaped by its sides it has the handles of its sides; once an outline, those of its corners and its two ends.
        Assert.All(ElectrodeHandles.Of(scene, null, holding, declared, null, matrix, 900, 600), h => Assert.Null(h.Corner));
        Do(path, "plate", new CornerChange(1, [1, 0]) { Along = "z" });
        var iso = Matrix("iso");
        var shaped = ElectrodeHandles.Of(scene, null, holding, ElectrodeCommand.Find(path, "plate", 0)!, null, iso, 900, 600, 'z');
        Assert.Equal(["low-z", "high-z"], shaped.Where(h => h.Corner is null).Select(h => h.Face));
        Assert.Equal(4, shaped.Count(h => h.Corner is { Adds: false }));

        // They stand by the end nearer the eye, where the metal does not hide the corner: the plate runs from -9 to 9 mm along z, and this view is from in front.
        var third = shaped.Single(h => h.Corner is { Adds: false, Number: 3 });

        double Off(double z) => Math.Sqrt(
            Math.Pow(third.XPx - (450 * (1 + (iso[0] * 65) + (iso[4] * 13) + (iso[8] * z) + iso[12])), 2)
            + Math.Pow(third.YPx - (300 * (1 - (iso[1] * 65) - (iso[5] * 13) - (iso[9] * z) - iso[13])), 2));

        Assert.Equal(10.0, Off(9.0), 1e-6);
        Assert.True(Off(-9.0) > 20.0);
    }

    /// <summary>The handles of a repeated electrode are on the copy that was chosen, and a ring's outline is drawn on both sides of the axis.</summary>
    [Fact]
    public void ACopyHasItsOwnHandlesAndARingBothItsSides()
    {
        var path = Model("ion-funnel");
        var scene = ViewportCommand.Execute(path);
        double[] matrix = [.. new ViewportCamera(scene, ViewportPicture.Views["side"]).Matrix(1.5)];
        ElectrodeHolding Copy(string name) => ViewportElectrodes.Of(scene).Single(e => e.Name == name);
        var rings = ElectrodeCommand.Find(path, "ring-3", Copy("ring-3").Element)!;

        ElectrodeHandle First(string copy) => ElectrodeHandles.Of(scene, null, Copy(copy), rings, null, matrix, 4000, 2667, 'z').First(h => h.Corner is not null);
        double Along(string copy) => rings.CornersAlong('z', copy)[0].AtMm![0];

        Assert.True(Along("ring-3") > Along("ring-0"));
        Assert.Equal((Along("ring-3") - Along("ring-0")) * First("ring-0").AcrossPx, First("ring-3").XPx - First("ring-0").XPx, 1e-6);

        var still = new ElectrodeStep('c', 0.0, [0.0, 0.0, 0.0]) { Corner = new CornerChange(1, [0.0, 0.0]) };
        var lines = ElectrodeDrag.Outline(scene, null, Copy("ring-3"), rings, still, matrix, 4000, 2667);
        var axis = 0.5 * 2667 * (1.0 - matrix[13]);

        Assert.Equal(2, lines.Count);
        Assert.Equal(lines[0].Where((_, i) => i % 2 == 0), lines[1].Where((_, i) => i % 2 == 0));
        Assert.All(lines[0].Zip(lines[1]).Where((_, i) => i % 2 == 1), p => Assert.True(Math.Abs(p.First + p.Second - (2 * axis)) < 1e-6 && p.First != p.Second));
    }

    /// <summary>The verb writes what the command gives, and a dry run writes nothing.</summary>
    [Fact]
    public void TheVerbWritesWhatTheCommandGives()
    {
        var path = Model("empty-3d-box");
        var before = File.ReadAllText(path);
        string[] line = ["electrode", "corner", path, "--name", "plate", "--corner", "2", "--add", "--by-mm", "1,2", "--along", "z"];
        var (text, outcome) = ElectrodeCommand.Corner(path, "plate", new CornerChange(2, [1, 2]) { Adds = true, Along = "z" });

        Assert.Contains("cannot be turned any more", Assert.Single(outcome.Notes), StringComparison.Ordinal);
        Assert.Equal(0, Program.Main([.. line, "--dry-run"]));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(0, Program.Main(line));
        Assert.Equal(text, File.ReadAllText(path));
        Assert.NotEqual(0, Program.Main(["electrode", "corner", path, "--name", "plate", "--corner", "2"]));
        Assert.NotEqual(0, Program.Main(["electrode", "corner", path, "--name", "plate", "--remove"]));
    }
}
