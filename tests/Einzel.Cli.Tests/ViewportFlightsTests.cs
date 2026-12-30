using System.Text.Json.Nodes;

using Einzel.Commands;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>Clicking the path of an ion.</summary>
public sealed class ViewportFlightsTests(ITestOutputHelper output) : IDisposable
{
    private const double Wide = 900.0;
    private const double High = 600.0;

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-flights").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Model(string template)
    {
        var path = Path.Combine(_root, template + ".json");
        ProjectCommands.New(path, "template", template);
        return path;
    }

    private static PickedFlight? At(
        ViewportOutcome scene, IReadOnlyList<double> near, double across = 0.0, double down = 0.0, bool through = true, (double, double)? view = null)
    {
        var matrix = new ViewportCamera(scene, view ?? (0.0, 0.0)).Matrix(Wide / High);
        var (x, y) = ViewportPicture.OnScreen(matrix, near[0], near[1], near[2], Wide, High);

        return ViewportFlights.At(scene, ViewportPicture.Compose(scene, 1.0, null, null, throughMetal: through), matrix, matrix, Wide, High, x + across, y + down);
    }

    /// <summary>The ion of a lens: where it was clicked, when it was there, and that it arrived. Inside a tube it is there only where it is drawn over it.</summary>
    [Fact]
    public void TheIonOfALens()
    {
        var scene = ViewportCommand.Execute(Model("einzel-lens"));
        var path = scene.Trajectories.Single();
        var k = path.PointsMm.Count / 2;
        double[] half = [.. Enumerable.Range(0, 3).Select(a => 0.5 * (path.PointsMm[k][a] + path.PointsMm[k + 1][a]))];
        var ion = At(scene, half, down: 3.0)!;

        output.WriteLine(ion.Title + " | " + string.Join(" | ", ion.Lines()));

        Assert.Equal("The ion", ion.Title);
        Assert.Equal(half[0], ion.Here.X, 0.05);
        Assert.Equal(half[1], ion.Here.Y, 0.05);
        Assert.Equal(0.5 * (path.TimesUs[k] + path.TimesUs[k + 1]), ion.AtUs, 0.01);
        Assert.StartsWith("m/z ", ion.Lines()[0], StringComparison.Ordinal);
        Assert.StartsWith("Here at ", ion.Lines()[1], StringComparison.Ordinal);
        Assert.StartsWith("It reached the detector at ", ion.Lines()[2], StringComparison.Ordinal);

        Assert.Null(At(scene, half, down: 6.0));
        Assert.Null(At(scene, half, through: false));

        // In the gap between two tubes nothing hides it.
        var tubes = ElectrodeCommand.List(scene.ModelPath).Electrodes.OrderBy(e => e.LowMm![0]).ToList();
        var gap = path.PointsMm.First(p => p[0] > tubes[0].HighMm![0] + 1.0);
        Assert.True(gap[0] < tubes[1].LowMm![0]);
        Assert.NotNull(At(scene, gap, through: false));
    }

    /// <summary>Of several ions it is the one clicked, by the number the run gives it, and it is found again in another picture of the instrument.</summary>
    [Fact]
    public void OneOfAPacketIsFoundAgain()
    {
        var file = Model("einzel-lens");
        File.WriteAllText(file, IonCommand.Add(file, 800.0, name: "heavy").Text);
        var scene = ViewportCommand.Execute(file);
        output.WriteLine(string.Join(", ", scene.Trajectories.Select(t => $"{t.Species} {t.Member} {t.End} {t.MassToChargeDa}")));

        foreach (var (path, p) in scene.Trajectories.Select((t, p) => (t, p)))
        {
            var ion = ViewportFlights.On(scene, p, -1.0);

            Assert.Equal(path.TimesUs[0], ion.AtUs);
            Assert.Equal(path.Species, ion.Title);
            Assert.Equal(path.PointsMm[^1][0], ViewportFlights.On(scene, p, 1e9).Here.X);
            Assert.Equal(p, ViewportFlights.Same(ViewportCommand.Execute(file), ion)!.Path);
        }

        var two = scene with { Trajectories = [.. scene.Trajectories, scene.Trajectories[1] with { Member = 2 }] };
        Assert.Equal("heavy, 2 of 2", ViewportFlights.On(two, 2, 0.0).Title);
        Assert.Equal("ion 1", ViewportFlights.On(two, 0, 0.0).Title);

        Assert.Null(ViewportFlights.Same(ViewportCommand.Execute(Model("quadrupole-rf")), ViewportFlights.On(scene, 1, 0.0)));
    }

    /// <summary>Of a packet, the nearest line wins, and an ion's number is its place in the run whichever ions are drawn beside it.</summary>
    [Fact]
    public void TheNearestOfAPacket()
    {
        var file = Model("einzel-lens");
        var document = JsonNode.Parse(File.ReadAllText(file))!;
        document["source"]!["cloud"] = JsonNode.Parse("""{ "ions": 12, "seed": 4, "transverseSpread": { "value": 0.8, "unit": "mm" } }""");
        File.WriteAllText(file, document.ToJsonString());
        var scene = ViewportCommand.Execute(file);
        var many = scene.Trajectories;

        output.WriteLine($"{many.Count} {string.Join(", ", many.GroupBy(t => t.End).Select(g => $"{g.Key} {g.Count()}"))}");
        Assert.True(many.Count > 3);
        Assert.Equal(Enumerable.Range(1, many.Count), many.Select(t => t.Member));

        // From the side each is clicked half way along, where only the path itself is that near.
        for (var p = 0; p < many.Count; p++)
        {
            var ion = At(scene, many[p].PointsMm[many[p].PointsMm.Count / 2])!;
            var matrix = new ViewportCamera(scene, (0.0, 0.0)).Matrix(Wide / High);
            var wanted = ViewportPicture.OnScreen(matrix, many[p].PointsMm[many[p].PointsMm.Count / 2][0], many[p].PointsMm[many[p].PointsMm.Count / 2][1], 0.0, Wide, High);
            var got = ViewportPicture.OnScreen(matrix, ion.Here.X, ion.Here.Y, ion.Here.Z, Wide, High);

            Assert.Equal(wanted.X, got.X, 0.01);
            Assert.Equal(wanted.Y, got.Y, 0.01);
            Assert.Equal($"Ion {ion.Path + 1} of {many.Count}", ion.Title);
        }

        var fewer = scene with { Trajectories = [.. many.Skip(2)] };
        Assert.Equal(0, ViewportFlights.Same(fewer, ViewportFlights.On(scene, 2, 1.0))!.Path);
        Assert.Null(ViewportFlights.Same(fewer, ViewportFlights.On(scene, 1, 1.0)));
        Assert.Equal($"Ion 3 of {many.Count}", ViewportFlights.On(fewer, 0, 1.0).Title);
    }

    /// <summary>What it ended on is carried from the run: the electrode of a loss, and nothing for a detector that is one plane.</summary>
    [Fact]
    public void WhatItEndedOnIsCarried()
    {
        var file = Model("einzel-lens");
        Assert.Null(ViewportCommand.Execute(file).Trajectories[0].Surface);

        var document = JsonNode.Parse(File.ReadAllText(file))!;
        document["source"]!["cloud"] = JsonNode.Parse("""{ "ions": 40, "seed": 4, "transverseSpread": { "value": 2.2, "unit": "mm" } }""");
        File.WriteAllText(file, document.ToJsonString());

        var lost = ViewportCommand.Execute(file).Trajectories.Where(t => t.End == PathEnd.Lost).ToList();
        Assert.NotEmpty(lost);
        Assert.All(lost, t => Assert.Equal(t.Fate, t.Surface));

        // Of two planes, the one it crossed.
        var marks = Path.Combine(_root, "marks.json");
        File.WriteAllText(marks, PlaceCommandTests.WithMarks());
        var arrived = ViewportCommand.Execute(marks).Trajectories.Where(t => t.End == PathEnd.Arrived).ToList();
        output.WriteLine(string.Join(", ", arrived.Select(t => t.Surface ?? "-")));
        Assert.NotEmpty(arrived);
        Assert.All(arrived, t => Assert.Equal(t.PointsMm[^1][0] < 0.0 ? "back" : null, t.Surface));
    }

    /// <summary>The metal beside a place answers for every point there as the whole of it does, and a packet behind metal takes no longer than the pointer can wait.</summary>
    [Fact]
    public void TheMetalBesideAPlaceAnswersAsTheWholeDoes()
    {
        var scene = ViewportCommand.Execute(Model("einzel-lens"));
        var matrix = new ViewportCamera(scene, ViewportPicture.Views["iso"]).Matrix(Wide / High);
        var picture = ViewportPicture.Compose(scene);
        var (hits, misses) = (0, 0);

        for (var i = 0; i < 40; i++)
        {
            var (x, y) = (-0.9 + (0.045 * i), 0.6 * Math.Sin(i));
            var beside = ViewportPick.Beside(picture, matrix, x, y, 0.02, 0.03);

            foreach (var (dx, dy) in new[] { (0.0, 0.0), (0.019, 0.029), (-0.019, 0.01) })
            {
                var (whole, part) = (ViewportPick.At(picture, matrix, 1.5, x + dx, y + dy, (0, 0, 0)), ViewportPick.At(beside, matrix, 1.5, x + dx, y + dy, (0, 0, 0)));

                Assert.Equal(whole.OnSurface, part.OnSurface);
                Assert.Equal(whole.OnSurface ? whole.PointMm : default, part.OnSurface ? part.PointMm : default);
                (hits, misses) = whole.OnSurface ? (hits + 1, misses) : (hits, misses + 1);
            }
        }

        Assert.True(hits > 5 && misses > 5, $"{hits} hits, {misses} misses");

        var crowd = scene with { Trajectories = [.. Enumerable.Repeat(scene.Trajectories[0], 2400)] };
        var middle = scene.Trajectories[0].PointsMm[scene.Trajectories[0].PointsMm.Count / 2];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(At(crowd, middle, through: false));
        output.WriteLine($"{clock.Elapsed.TotalMilliseconds:0} ms with the picture composed");
    }

    /// <summary>Each way a flight ends has a sentence of its own.</summary>
    [Fact]
    public void WhatBecameOfItIsSaid()
    {
        var scene = ViewportCommand.Execute(Model("einzel-lens"));

        string Said(PathEnd end, string fate, bool gaveUp = false) => ViewportFlights.On(
            scene with { Trajectories = [scene.Trajectories[0] with { End = end, Fate = fate, GaveUp = gaveUp }] }, 0, 0.0).Lines()[^1];

        Assert.Contains("it ended on center.", Said(PathEnd.Lost, "center"), StringComparison.Ordinal);
        Assert.Contains("it missed the detector.", Said(PathEnd.Lost, "missed the detector"), StringComparison.Ordinal);
        Assert.Contains("it left the instrument.", Said(PathEnd.Lost, "left the instrument"), StringComparison.Ordinal);
        var on = scene with { Trajectories = [scene.Trajectories[0] with { Surface = "dynodeLeft" }] };
        Assert.StartsWith("It was detected on dynodeLeft at ", ViewportFlights.On(on, 0, 0.0).Lines()[^1], StringComparison.Ordinal);
        Assert.StartsWith("It was still in flight when the run ended, at ", Said(PathEnd.Unfinished, "x"), StringComparison.Ordinal);
        Assert.StartsWith("The calculation stopped at ", Said(PathEnd.Unfinished, "x", gaveUp: true), StringComparison.Ordinal);
    }
}
