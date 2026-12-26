using System.Text.Json.Nodes;

using Einzel.Commands;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The trail behind each played ion: a piece of the line it has just flown, and no more than says which way it goes.</summary>
public sealed class FlightTrailTests(ITestOutputHelper output) : IDisposable
{
    private const double Width = 900.0, Height = 600.0;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-trails", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Model(string from, string name, Action<JsonNode>? edit = null)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, name + ".json");
        Assert.Equal(0, Program.Main(["new", path, from, name]));

        if (edit is not null)
        {
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            edit(model);
            File.WriteAllText(path, model.ToJsonString());
        }

        return path;
    }

    private string Lens(int ions) => Model("--from-template", "einzel-lens", m => m["source"]!["cloud"] = new JsonObject
    {
        ["ions"] = ions,
        ["seed"] = 4,
        ["transverseSpread"] = new JsonObject { ["value"] = 0.8, ["unit"] = "mm" },
    });

    // The pieces of each ion's trail: a new one begins where a piece does not go on from the one before it.
    private static List<List<PlayedTrail>> Each(IReadOnlyList<PlayedTrail> pieces)
    {
        var trails = new List<List<PlayedTrail>>();

        foreach (var piece in pieces)
        {
            if (trails.Count == 0 || trails[^1][^1].ToX != piece.FromX || trails[^1][^1].ToY != piece.FromY)
            {
                trails.Add([]);
            }

            trails[^1].Add(piece);
        }

        return trails;
    }

    private static double Long(IEnumerable<PlayedTrail> trail) =>
        trail.Sum(t => Math.Sqrt(Math.Pow(t.ToX - t.FromX, 2.0) + Math.Pow(t.ToY - t.FromY, 2.0)));

    /// <summary>
    /// Each trail ends at its ion's dot, lies along its path, begins where the ion was a little while of playing before, and
    /// narrows from the dot's width to nothing.
    /// </summary>
    [Fact]
    public void ATrailIsWhereItsIonHasJustBeen()
    {
        var scene = ViewportCommand.Execute(Lens(5));
        var playback = FlightPlayback.Of(scene)!;

        // From far enough off that the whole of the time fits in the length there may be.
        var matrix = Framing.Measure(scene, 30.0, 20.0).Matrix(1.5).ToArray();
        foreach (var k in new[] { 0, 1, 4, 5, 8, 9 })
        {
            matrix[k] *= 0.25;
        }

        const double us = 6.0;
        var dots = playback.Dots(us, matrix, Width, Height);
        var before = playback.Dots(playback.AtUs(playback.SecondsAt(us) - FlightPlayback.TrailSeconds), matrix, Width, Height);
        var trails = Each(playback.Trails(us, matrix, Width, Height));
        var radius = FlightPlayback.DotRadiusPxFor(Width, Height, playback.Flown);

        Assert.Equal(5, trails.Count);

        for (var i = 0; i < trails.Count; i++)
        {
            var (first, last) = (trails[i][0], trails[i][^1]);

            Assert.Equal((dots[i].X, dots[i].Y), (last.ToX, last.ToY));
            Assert.InRange(Math.Abs(first.FromX - before[i].X) + Math.Abs(first.FromY - before[i].Y), 0.0, 1e-6);
            Assert.InRange(Long(trails[i]), 5.0, (FlightPlayback.TrailRadii * radius) - 1.0);

            Assert.All(trails[i].Zip(trails[i].Skip(1)), p => Assert.True(p.First.WidthPx < p.Second.WidthPx));
            Assert.InRange(last.WidthPx, 1.7 * FlightPlayback.DotColored * radius, 2.0 * FlightPlayback.DotColored * radius);
            Assert.InRange(first.WidthPx, 0.0, 0.3 * radius);

            // As the dot is, where it joins it.
            Assert.InRange(Math.Abs(last.R - dots[i].R) + Math.Abs(last.G - dots[i].G) + Math.Abs(last.B - dots[i].B), 0.0, 0.05);
        }
    }

    /// <summary>
    /// An ion going to and fro in a trap has a trail along its bends, of no more than the length there may be, however
    /// often it has been round in the time.
    /// </summary>
    [Fact]
    public void ATrailFollowsTheBendsAndIsNoScribble()
    {
        var scene = ViewportCommand.Execute(Model("--from-example", "paul-trap-held"));
        var playback = FlightPlayback.Of(scene)!;
        var framed = Framing.Measure(scene, 30.0, 20.0).Matrix(1.5);
        var path = scene.Trajectories[0].PointsMm.Select(p => ViewportPicture.OnScreen(framed, p[0], p[1], p[2], Width, Height)).ToList();
        var most = FlightPlayback.TrailRadii * FlightPlayback.DotRadiusPxFor(Width, Height, 1);
        var bent = 0;

        for (var k = 1; k <= 20; k++)
        {
            var trail = Assert.Single(Each(playback.Trails(playback.EndUs * k / 20.0, framed, Width, Height)));

            // As long as there may be, since it goes much farther than that in the time.
            Assert.Equal(most, Long(trail), 1e-6);

            // On the line drawn, but for bends under a pixel.
            foreach (var piece in trail)
            {
                var off = path.Zip(path.Skip(1)).Min(s => Away((piece.FromX, piece.FromY), s.First, s.Second));
                Assert.InRange(off, 0.0, 1.0);
            }

            var straight = Math.Sqrt(Math.Pow(trail[^1].ToX - trail[0].FromX, 2.0) + Math.Pow(trail[^1].ToY - trail[0].FromY, 2.0));
            bent += straight < 0.9 * most ? 1 : 0;
        }

        // Or this tried a straight line twenty times.
        output.WriteLine($"{bent} of 20 bent");
        Assert.InRange(bent, 3, 20);
    }

    private static double Away((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var length = Math.Pow(b.X - a.X, 2.0) + Math.Pow(b.Y - a.Y, 2.0);
        var f = length > 0.0 ? Math.Clamp((((p.X - a.X) * (b.X - a.X)) + ((p.Y - a.Y) * (b.Y - a.Y))) / length, 0.0, 1.0) : 0.0;

        return Math.Sqrt(Math.Pow(p.X - a.X - (f * (b.X - a.X)), 2.0) + Math.Pow(p.Y - a.Y - (f * (b.Y - a.Y)), 2.0));
    }

    /// <summary>One just setting out has no trail, one that has stopped has none, and a crowd has none at all.</summary>
    [Fact]
    public void WhatHasNoTrail()
    {
        var scene = ViewportCommand.Execute(Lens(5));
        var playback = FlightPlayback.Of(scene)!;
        var matrix = Framing.Measure(scene, 30.0, 20.0).Matrix(1.5);

        Assert.Empty(playback.Trails(playback.StartUs, matrix, Width, Height));
        Assert.NotEmpty(playback.Trails(playback.EndUs * 0.5, matrix, Width, Height));
        Assert.Empty(playback.Trails(playback.EndUs, matrix, Width, Height));

        FlightPlayback Many(int ions) => FlightPlayback.Of(scene with
        {
            Trajectories = [.. Enumerable.Range(0, ions).Select(i => scene.Trajectories[i % 5])],
        })!;

        Assert.NotEmpty(Many(FlightPlayback.MostTrailed).Trails(6.0, matrix, Width, Height));
        Assert.Empty(Many(FlightPlayback.MostTrailed + 1).Trails(6.0, matrix, Width, Height));
    }

    /// <summary>
    /// The time is that of the playing and not of the flight: just after a phase begins, a trail reaches back into the one before
    /// it for as long as was watched of it.
    /// </summary>
    [Fact]
    public void ATrailGoesBackAcrossAPhase()
    {
        var drawn = ViewportCommand.Execute(Model("--from-example", "sequenced-extraction"));
        var flown = drawn.Trajectories[0];

        // Going evenly through both: the model's own ion waits in the first, and is in one place whenever it is asked for.
        var scene = drawn with
        {
            Trajectories = [flown with
            {
                PointsMm = [[0.0, 0.0, 0.0], [100.0, 40.0, 0.0]],
                TimesUs = [flown.TimesUs[0], flown.TimesUs[^1]],
                EnergyEv = [1.0, 1.0],
            }],
        };
        var playback = FlightPlayback.Of(scene)!;
        Assert.True(playback.Stretches.Count > 1);

        var (before, after) = (playback.Stretches[0], playback.Stretches[1]);
        Assert.NotEqual(before.UsPerSecond, after.UsPerSecond, 1e-3);

        // A tenth of a second in, so most of the trail is of the phase before.
        var us = after.FromUs + (0.1 * after.UsPerSecond);
        var from = before.ToUs - ((FlightPlayback.TrailSeconds - 0.1) * before.UsPerSecond);

        // Small enough to be under the longest there may be.
        double[] matrix = [1e-4, 0, 0, 0, 0, 1e-4, 0, 0, 0, 0, 1e-4, 0, 0, 0, 0, 1];
        var trail = playback.Trails(us, matrix, Width, Height);
        var was = Assert.Single(playback.Ions(from));
        var (x, y) = ViewportPicture.OnScreen(matrix, was.X, was.Y, was.Z, Width, Height);

        Assert.Equal(x, trail[0].FromX, 1e-9);
        Assert.Equal(y, trail[0].FromY, 1e-9);
    }

    /// <summary>Colored by what each ion is, its trail is that one color from end to end.</summary>
    [Fact]
    public void ATrailIsColoredAsItsFlightIs()
    {
        var scene = ViewportCommand.Execute(Lens(5));
        var playback = FlightPlayback.Of(scene)!;
        var matrix = Framing.Measure(scene, 30.0, 20.0).Matrix(1.5);
        var dots = playback.Dots(6.0, matrix, Width, Height, FlightColoring.Fate);
        var trails = Each(playback.Trails(6.0, matrix, Width, Height, FlightColoring.Fate));

        Assert.Equal(dots.Count, trails.Count);
        Assert.All(dots.Zip(trails), p => Assert.All(p.Second, t => Assert.Equal((p.First.R, p.First.G, p.First.B), (t.R, t.G, t.B))));

        // By energy it is not: in the gap the ion was slowed on the way.
        Assert.Contains(Each(playback.Trails(2.5, matrix, Width, Height)), t => t.Select(p => (p.R, p.G, p.B)).Distinct().Count() > 3);
    }

    /// <summary>A still at an instant has the trail in it, under the dot.</summary>
    [Fact]
    public void AStillDrawsTheTrail()
    {
        var model = Model("--from-template", "einzel-lens");
        var png = Path.Combine(_root, "at.png");
        const int width = 500, height = 300;
        var strip = StillCommand.StripFor(width, height);

        StillCommand.Execute(model, new Einzel.Project.ProjectLayout(_root), "side", width, height, outputPath: png, ionsAtUs: 6.0, coloredBy: FlightColoring.Fate);

        var scene = ViewportCommand.Execute(model);
        var (azimuth, elevation) = ViewportPicture.Views["side"];
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix((double)width / (height - strip));
        var trail = FlightPlayback.Of(scene)!.Trails(6.0, matrix, width, height - strip, FlightColoring.Fate);
        var radius = FlightPlayback.DotRadiusPxFor(width, height - strip, 1);
        var (_, _, rgb) = FlightPlaybackTests.Decode(File.ReadAllBytes(png));

        // Clear of the dot, where the trail is wide enough to fill a pixel.
        var seen = trail.Where(t => t.WidthPx > 3.0 && trail[^1].ToX - t.ToX > radius + 2.0).ToList();
        Assert.NotEmpty(seen);

        foreach (var piece in seen)
        {
            var at = 3 * (((strip + (int)piece.ToY) * width) + (int)piece.ToX);
            var off = Math.Abs(rgb[at] - (255.0 * piece.R)) + Math.Abs(rgb[at + 1] - (255.0 * piece.G)) + Math.Abs(rgb[at + 2] - (255.0 * piece.B));

            Assert.InRange(off, 0.0, 12.0);
        }
    }
}
