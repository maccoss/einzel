using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Testing;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The ions of a picture, played: where each is at an instant, how the time goes by, and the still and the film made of it.</summary>
public sealed class FlightPlaybackTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-playback", Guid.NewGuid().ToString("N"));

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
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Program.Main(["init", _root]));
        }

        var path = Path.Combine(_root, "models", $"{name}{Directory.GetFiles(Path.Combine(_root, "models")).Length}.json");
        Assert.Equal(0, Program.Main(["new", path, from, name]));

        if (edit is not null)
        {
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            edit(model);
            File.WriteAllText(path, model.ToJsonString());
        }

        return path;
    }

    private static JsonArray Stages(JsonNode model) => model["fields"]![0]!["solve"]!["stages"]!.AsArray();

    private static JsonObject Of(double value, string unit) => new JsonObject { ["value"] = value, ["unit"] = unit };

    /// <summary>
    /// An ion pushed from rest by a uniform field has gone the square of the fraction of its time, and has that
    /// much of its energy, at every instant and not only at the points its path is drawn through.
    /// </summary>
    [Fact]
    public void AnIonIsWhereItWasAtThatInstant()
    {
        var playback = FlightPlayback.Of(ViewportCommand.Execute(Model("--from-example", "accelerating-gap")))!;
        var (start, total) = (playback.StartUs, playback.EndUs - playback.StartUs);
        var energy = playback.Ions(playback.EndUs - (1e-9 * total)).Single().EnergyEv;

        Assert.Equal(0.0, start);

        for (var k = 1; k < 100; k++)
        {
            var f = k / 100.0;
            var ion = Assert.Single(playback.Ions(f * total));

            Assert.Equal(100.0 * f * f, ion.X, 0.25);
            Assert.Equal(energy * f * f, ion.EnergyEv, 0.005 * energy);
        }

        // Set out, and caught: not in flight before the first or after the second.
        Assert.Empty(playback.Ions(-0.001));
        Assert.Empty(playback.Ions(playback.EndUs));
    }

    /// <summary>
    /// Points are put in between two of a path's own only where a steady push took the ion from one to the other: a
    /// parabola is filled in on itself, and two points with a collision at the second stay two.
    /// </summary>
    [Fact]
    public void PointsArePutInOnlyWhereTheFlightSaysWhatIsBetween()
    {
        static Einzel.Transport.Integration.TrajectorySample At(double t, double x, double y, double vx, double vy) => new(t, new(x, y, 0.0), new(vx, vy, 0.0));

        // Two of a throw's points: x = t, y = t - t squared.
        var filled = ViewportCommand.Between([At(0.0, 0.0, 0.0, 1.0, 1.0), At(1.0, 1.0, 0.0, 1.0, -1.0)], 100);

        Assert.InRange(filled.Count, 10, 33);
        Assert.All(filled, s => Assert.Equal(s.TimeSeconds - (s.TimeSeconds * s.TimeSeconds), s.Position.Y, 12));
        Assert.All(filled, s => Assert.Equal(1.0 - (2.0 * s.TimeSeconds), s.Velocity.Y, 12));
        Assert.All(filled, s => Assert.Equal(s.TimeSeconds, s.Position.X, 12));

        // Straight on at an even speed, and turned by a collision where it ends.
        Einzel.Transport.Integration.TrajectorySample[] struck = [At(0.0, 0.0, 0.0, 1.0, 0.0), At(1.0, 1.0, 0.0, 0.0, 1.0), At(2.0, 1.0, 1.0, 0.0, 1.0)];
        Assert.Equal(struck, ViewportCommand.Between(struck, 100));

        // No more than there is room for, and the path's own are never left out.
        var few = ViewportCommand.Between([.. filled.Where((_, k) => k == 0 || k == filled.Count - 1)], 6);
        Assert.InRange(few.Count, 3, 6);
        Assert.Equal((0.0, 1.0), (few[0].TimeSeconds, few[^1].TimeSeconds));
    }

    /// <summary>
    /// A pulse of under a microsecond after a hold of half a millisecond is played as it happened: the
    /// ion waits, and then moves as the square of the time since.
    /// </summary>
    /// <remarks>
    /// The path is a straight line, so every point between its ends is on it, and what was kept of the
    /// flight when only the line's shape was asked for put the ion half a gap from where it was.
    /// </remarks>
    [Fact]
    public void AShortPulseAfterALongHoldIsPlayedInFull()
    {
        var path = Model("--from-example", "sequenced-extraction", m =>
        {
            Stages(m)[0]!["duration"] = Of(500.0, "us");
            m["transport"]!["maximumFlightTime"] = Of(600.0, "us");
        });

        var playback = FlightPlayback.Of(ViewportCommand.Execute(path))!;

        Assert.Equal(2, playback.Stretches.Count);
        Assert.Equal((0.0, 500.0), (playback.Stretches[0].FromUs, playback.Stretches[0].ToUs));

        // As long on the screen for the pulse as for the hold, and each at its own rate.
        Assert.Equal(playback.Stretches[0].PlaySeconds, playback.Stretches[1].PlaySeconds);
        Assert.True(playback.Stretches[0].UsPerSecond > 100.0 * playback.Stretches[1].UsPerSecond);

        var from = playback.Ions(1.0).Single().Y;
        var to = playback.Ions(playback.EndUs - 1e-7).Single().Y;
        var pulse = playback.EndUs - 500.0;

        output.WriteLine($"{from} to {to} mm in {pulse} us after the hold");
        Assert.True(Math.Abs(to - from) > 5.0);
        Assert.Equal(from, playback.Ions(499.9).Single().Y, 1e-6);

        for (var k = 1; k < 20; k++)
        {
            var f = k / 20.0;
            Assert.Equal(from + ((to - from) * f * f), playback.Ions(500.0 + (f * pulse)).Single().Y, 0.005 * Math.Abs(to - from));
        }

        // The clock says what the instrument is doing, and the rate changes with it.
        var names = Stages(JsonNode.Parse(File.ReadAllText(path))!).Select(p => p!["name"]!.GetValue<string>()).ToList();
        Assert.EndsWith(", " + names[0], playback.Clock(250.0), StringComparison.Ordinal);
        Assert.EndsWith(", " + names[1], playback.Clock(500.0), StringComparison.Ordinal);
        Assert.NotEqual(playback.Rate(250.0, 1.0), playback.Rate(500.1, 1.0));
    }

    /// <summary>The instant after so many seconds, and the seconds an instant is shown at, are one thing both ways round.</summary>
    [Fact]
    public void TheTimeRunsThroughEveryStretch()
    {
        var playback = FlightPlayback.Of(ViewportCommand.Execute(Model("--from-example", "sequenced-extraction")))!;
        var before = double.NegativeInfinity;

        for (var k = 0; k <= 200; k++)
        {
            var seconds = playback.Seconds * k / 200.0;
            var us = playback.AtUs(seconds);

            Assert.True(us > before, $"{seconds} s: {us} us after {before}");
            Assert.Equal(seconds, playback.SecondsAt(us), 9);
            before = us;
        }

        Assert.Equal(playback.StartUs, playback.AtUs(-3.0));
        Assert.Equal(playback.EndUs, playback.AtUs(playback.Seconds + 3.0));
        Assert.Equal(playback.Seconds, playback.SecondsAt(playback.EndUs));
        Assert.Equal(0.0, playback.SecondsAt(playback.StartUs - 1.0));
    }

    /// <summary>A second of playing is said for what it shows: arithmetic on the flight's own length.</summary>
    [Fact]
    public void TheRateIsTheFlightsLengthOverTheTimeItTakes()
    {
        var playback = FlightPlayback.Of(ViewportCommand.Execute(Model("--from-example", "free-flight")))!;
        var perSecond = playback.EndUs / FlightPlayback.WholeSeconds;

        Assert.InRange(perSecond, 1.0, 1000.0);
        Assert.Equal(
            FormattableString.Invariant($"1 second shows {perSecond:G3} \u00b5s, slowed {1e6 / perSecond:N0} times"), playback.Rate(1.0, 1.0));
        Assert.Contains(" ns, slowed ", playback.Rate(1.0, 0.1 / perSecond), StringComparison.Ordinal);
        Assert.Contains(" million times", playback.Rate(1.0, 0.1 / perSecond), StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => playback.Rate(1.0, 0.0));
    }

    /// <summary>Ions born over a window set out one after another, and each is where its own birth puts it.</summary>
    [Fact]
    public void IonsBornLaterSetOutLater()
    {
        var path = Model("--from-example", "free-flight", m =>
        {
            m["source"]!["cloud"] = new JsonObject { ["ions"] = 40, ["seed"] = 3, ["birthWindow"] = Of(20.0, "us") };
        });

        var scene = ViewportCommand.Execute(path);
        var playback = FlightPlayback.Of(scene)!;
        var flight = scene.Trajectories[0].TimesUs[^1] - scene.Trajectories[0].TimesUs[0];
        var speed = 1000.0 / flight;

        foreach (var us in new[] { 2.0, 9.0, 20.0, playback.EndUs - 1.0 })
        {
            var flying = scene.Trajectories.Select((p, k) => (Path: k, Born: p.TimesUs[0])).Where(p => p.Born <= us && us < p.Born + flight).ToList();
            var ions = playback.Ions(us);

            Assert.Equal(flying.Select(p => p.Path), ions.Select(i => i.Path));
            Assert.All(ions, i => Assert.Equal(-1000.0 + (speed * (us - scene.Trajectories[i.Path].TimesUs[0])), i.X, 1e-6));
        }

        Assert.InRange(playback.Ions(9.0).Count, 5, 35);
        Assert.Equal(40, playback.Ions(20.0).Count);
    }

    /// <summary>An ion still in a trap when the time runs out is in it at the end, and has no mark for having stopped.</summary>
    [Fact]
    public void AHeldIonIsInFlightToTheEnd()
    {
        var scene = ViewportCommand.Execute(Model("--from-example", "paul-trap-held"));
        var playback = FlightPlayback.Of(scene)!;
        var matrix = Framing.Measure(scene, 30.0, 20.0).Matrix(1.5);

        Assert.Single(playback.Ions(playback.EndUs));
        Assert.Empty(ViewportPicture.StopCrosses(scene, matrix, 900, 600, playback.EndUs));
        Assert.NotEmpty(ViewportPicture.StopCrosses(scene, matrix, 900, 600));
    }

    /// <summary>The marks where flights stopped appear as the ions stop, and the dots are where the picture draws those places.</summary>
    [Fact]
    public void TheMarksAppearAsTheIonsStop()
    {
        var scene = ViewportCommand.Execute(Model("--from-template", "rectilinear-trap", m => m["source"]!["cloud"]!["ions"] = 60));
        var playback = FlightPlayback.Of(scene)!;
        var matrix = Framing.Measure(scene, 30.0, 20.0).Matrix(1.5);

        foreach (var f in new[] { 0.0, 0.2, 0.4, 0.8, 1.0 })
        {
            var us = playback.EndUs * f;
            var stopped = scene.Trajectories.Count(p => p.TimesUs[^1] <= us);
            var dots = playback.Dots(us, matrix, 900, 600);

            Assert.Equal(2 * stopped, ViewportPicture.StopCrosses(scene, matrix, 900, 600, us).Count);
            Assert.Equal(60 - stopped, dots.Count);

            foreach (var (dot, ion) in dots.Zip(playback.Ions(us)))
            {
                Assert.Equal(450.0 * (1.0 + (matrix[0] * ion.X) + (matrix[4] * ion.Y) + (matrix[8] * ion.Z) + matrix[12]), dot.X, 1e-9);
                Assert.Equal(300.0 * (1.0 - (matrix[1] * ion.X) - (matrix[5] * ion.Y) - (matrix[9] * ion.Z) - matrix[13]), dot.Y, 1e-9);
            }
        }

        // Some stop on the way and some at the detector, or this tests one of the two.
        Assert.Contains(scene.Trajectories, p => p.End == PathEnd.Lost && p.TimesUs[^1] < 0.5 * playback.EndUs);
        Assert.Contains(scene.Trajectories, p => p.End == PathEnd.Arrived);
    }

    /// <summary>A density has no ions with places, so there is nothing to play and a still says so.</summary>
    [Fact]
    public void ADensityIsNotPlayed()
    {
        var model = Model("--from-example", "drift-tube-diffusion", m =>
        {
            m["transport"]!["maximumFlightTime"] = Of(5.0, "us");
            m["transport"]!["densityGrid"]!["intervalsX"] = 32;
            m["transport"]!["densityGrid"]!["intervalsY"] = 8;
        });

        Assert.Null(FlightPlayback.Of(ViewportCommand.Execute(model)));

        var refused = Assert.Throws<EinzelException>(() => StillCommand.Execute(
            model, new Einzel.Project.ProjectLayout(_root), width: 100, height: 80, dryRun: true, film: new FilmRequest()));
        Assert.Contains("density", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// A film's frames are the stills at its instants, to what a GIF's colors allow, evenly spaced in time from
    /// the first instant to the last; and the instants a still refuses are the ones not in the flight.
    /// </summary>
    [Fact]
    public void AFilmIsItsStillsOneAfterAnother()
    {
        var model = Model("--from-template", "einzel-lens");
        var file = Path.Combine(_root, "lens.gif");

        Assert.Equal(0, Program.Main([
            "render", "film", model, "--view", "side", "--cut", "xy", "--speed", "4", "--fps", "10", "--width-px", "400", "--height-px", "240", "--out", file]));

        var gif = GifReader.Read(File.ReadAllBytes(file));

        // Eight seconds of playing at four times the speed, ten frames a second, and the end.
        Assert.Equal((400, 240, 21), (gif.Width, gif.Height, gif.Frames.Count));
        Assert.Equal(200, gif.Frames.SkipLast(1).Sum(f => f.Hundredths));
        Assert.True(gif.Frames[^1].Hundredths >= 100);
        Assert.Contains("sha256:", gif.Comment, StringComparison.Ordinal);

        var end = FlightPlayback.Of(ViewportCommand.Execute(model))!.EndUs;
        var project = new Einzel.Project.ProjectLayout(_root);

        foreach (var k in new[] { 0, 7, 20 })
        {
            var png = Path.Combine(_root, $"frame{k}.png");
            var still = StillCommand.Execute(model, project, "side", 400, 240, outputPath: png, cut: "xy", ionsAtUs: end * k / 20.0);
            var (_, _, rgb) = Decode(File.ReadAllBytes(png));

            Assert.Equal(k == 20 ? 0 : 1, still.IonsInFlight);

            // Under the words, where the film has a line the still has not.
            var from = 3 * 400 * StillCommand.StripFor(400, 240);
            var off = rgb.Skip(from).Zip(gif.Frames[k].Rgb.Skip(from), (a, b) => Math.Abs(a - b)).ToList();

            output.WriteLine($"frame {k}: {off.Average():F3} levels off on average, {off.Max()} at most");
            Assert.InRange(off.Average(), 0.0, 1.0);
            Assert.True(off.Count(d => d > 24) < 0.001 * off.Count, $"{off.Count(d => d > 24)} of {off.Count} far off");
        }

        // The ion is not in the same place in two of them, or a film of one still would pass.
        Assert.NotEqual(gif.Frames[0].Rgb.Skip(3 * 400 * 60), gif.Frames[7].Rgb.Skip(3 * 400 * 60));
    }

    /// <summary>
    /// The ion is a disk of its energy's color where the picture's own matrix puts it, and the words are in a strip of
    /// their own above the picture, which nothing drawn reaches.
    /// </summary>
    [Fact]
    public void TheIonIsDrawnWhereItIsAndTheWordsAboveIt()
    {
        var model = Model("--from-template", "einzel-lens");
        var playback = FlightPlayback.Of(ViewportCommand.Execute(model))!;
        var png = Path.Combine(_root, "at.png");
        const int width = 500, height = 300;
        var strip = StillCommand.StripFor(width, height);

        StillCommand.Execute(model, new Einzel.Project.ProjectLayout(_root), "side", width, height, outputPath: png, ionsAtUs: 6.0);

        var (_, _, rgb) = Decode(File.ReadAllBytes(png));
        (int R, int G, int B) At(int x, int y) => (rgb[3 * ((y * width) + x)], rgb[(3 * ((y * width) + x)) + 1], rgb[(3 * ((y * width) + x)) + 2]);

        var scene = ViewportCommand.Execute(model);
        var (azimuth, elevation) = ViewportPicture.Views["side"];
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix((double)width / (height - strip));
        var dot = Assert.Single(playback.Dots(6.0, matrix, width, height - strip));
        var (r, g, b) = At((int)dot.X, strip + (int)dot.Y);

        Assert.InRange(Math.Abs(r - (255.0 * dot.R)) + Math.Abs(g - (255.0 * dot.G)) + Math.Abs(b - (255.0 * dot.B)), 0.0, 12.0);

        // The clock is written small and at the left, and the rest of the strip is bare.
        Assert.InRange(strip, 20, height / 3);
        Assert.Contains(Enumerable.Range(0, strip * width), p => p % width < width / 2 && At(p % width, p / width).R < 80);
        Assert.All(Enumerable.Range(0, strip * width).Where(p => p % width >= width / 2), p => Assert.Equal((255, 255, 255), At(p % width, p / width)));
    }

    /// <summary>
    /// Cut open and seen at a slant, a picture draws its flights in front of the plane; the ions and the marks where they
    /// stopped are on those lines, and not where the flights would be without the cut.
    /// </summary>
    [Fact]
    public void OnACutTheIonsAreOnTheirLines()
    {
        var path = Model("--from-template", "einzel-lens", m =>
            m["source"]!["cloud"] = new JsonObject { ["ions"] = 12, ["seed"] = 4, ["transverseSpread"] = Of(0.8, "mm") });
        var scene = ViewportCommand.Execute(path);
        var playback = FlightPlayback.Of(scene)!;
        var (azimuth, elevation) = ViewportPicture.Views["iso"];
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix(1.5);
        var cut = CuttingPlane.Make(scene, "xz").Facing(matrix);

        var lines = ViewportPicture.Compose(scene, cut: cut).Single(l => l.Name == "paths").Lines;
        var shift = ViewportPicture.FlightShift(scene, cut);
        var on = ViewportPicture.OnFlights(matrix, shift);

        double Away(PlayedDot dot, int path)
        {
            var points = lines[path].PointsMm;
            var best = double.PositiveInfinity;

            for (var k = 3; k < points.Count; k += 3)
            {
                var (ax, ay) = ViewportPicture.OnScreen(matrix, points[k - 3], points[k - 2], points[k - 1], 900, 600);
                var (bx, by) = ViewportPicture.OnScreen(matrix, points[k], points[k + 1], points[k + 2], 900, 600);
                var length = ((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay));
                var f = length > 0.0 ? Math.Clamp((((dot.X - ax) * (bx - ax)) + ((dot.Y - ay) * (by - ay))) / length, 0.0, 1.0) : 0.0;

                best = Math.Min(best, Math.Sqrt(Math.Pow(dot.X - ax - (f * (bx - ax)), 2.0) + Math.Pow(dot.Y - ay - (f * (by - ay)), 2.0)));
            }

            return best;
        }

        var ions = playback.Ions(3.0);
        Assert.Equal(12, ions.Count);
        Assert.All(ions.Zip(playback.Dots(3.0, on, 900, 600)), p => Assert.InRange(Away(p.Second, p.First.Path), 0.0, 1e-6));

        // The control: without it they stand beside their lines, by more than a pixel.
        Assert.Contains(ions.Zip(playback.Dots(3.0, matrix, 900, 600)), p => Away(p.Second, p.First.Path) > 1.0);
        Assert.Equal(matrix, ViewportPicture.OnFlights(matrix, ViewportPicture.FlightShift(scene, null)));
    }

    /// <summary>The end of the flights as it is printed, or as a field solved another way gives it, is an instant of them.</summary>
    [Fact]
    public void TheEndIsAnInstantOfTheFlights()
    {
        var model = Model("--from-example", "free-flight");
        var end = FlightPlayback.Of(ViewportCommand.Execute(model))!.EndUs;
        var project = new Einzel.Project.ProjectLayout(_root);

        Assert.Equal(0, StillCommand.Execute(model, project, width: 100, height: 80, dryRun: true, ionsAtUs: end * (1.0 + 4e-6)).IonsInFlight);
        Assert.Throws<EinzelException>(() => StillCommand.Execute(model, project, width: 100, height: 80, dryRun: true, ionsAtUs: end * 1.001));
    }

    /// <summary>
    /// An ion the calculation gave up on is not in flight after that, and its mark is where it was lost
    /// track of; one still flying when the time ran out is in flight to the end.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIonGivenUpOnIsNotInFlight(bool gaveUp)
    {
        var scene = ViewportCommand.Execute(Model("--from-example", "free-flight", m =>
        {
            m["source"]!["cloud"] = new JsonObject { ["ions"] = 3, ["seed"] = 3, ["birthWindow"] = Of(2.0, "us") };
        }));

        var whole = scene.Trajectories[1];

        // To half way of a straight flight, which is two points.
        var stopped = whole with
        {
            PointsMm = [whole.PointsMm[0], [.. whole.PointsMm[0].Zip(whole.PointsMm[^1], (a, b) => 0.5 * (a + b))]],
            EnergyEv = [whole.EnergyEv[0], whole.EnergyEv[0]],
            TimesUs = [whole.TimesUs[0], 0.5 * (whole.TimesUs[0] + whole.TimesUs[^1])],
            End = PathEnd.Unfinished,
            GaveUp = gaveUp,
        };

        scene = scene with { Trajectories = [scene.Trajectories[0], stopped, scene.Trajectories[2]] };

        var playback = FlightPlayback.Of(scene)!;
        var (last, after) = (stopped.TimesUs[^1], stopped.TimesUs[^1] + 1.0);
        var matrix = Framing.Measure(scene, 0.0, 0.0).Matrix(1.0);

        Assert.Contains(playback.Ions(last - 1e-6), i => i.Path == 1);
        Assert.Equal(!gaveUp, playback.Ions(after).Any(i => i.Path == 1));

        // The other two are still on their way, so any mark there is, is this one's.
        Assert.Equal(gaveUp, ViewportPicture.StopCrosses(scene, matrix, 400, 400, after).Count > 0);
    }

    /// <summary>A film too large to hold is refused before it is drawn, with a size that is not.</summary>
    [Fact]
    public void AFilmTooLargeIsRefused()
    {
        var model = Model("--from-example", "free-flight");
        var project = new Einzel.Project.ProjectLayout(_root);

        StillOutcome Film(int width, int height, double speed = 1.0) =>
            StillCommand.Execute(model, project, width: width, height: height, dryRun: true, film: new FilmRequest(speed));

        var refused = Assert.Throws<EinzelException>(() => Film(8192, 8192)).Error;

        output.WriteLine(refused.Constraint + "; " + refused.Suggestion);
        Assert.Equal("/args/--width-px", refused.Path);

        var fits = refused.Suggestion!.Split(' ');
        var side = int.Parse(fits[2], System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(161, Film(side, side).Film!.Frames);
        Assert.Throws<EinzelException>(() => Film(side + 20, side + 20));

        // The largest the window saves, at its slowest.
        Assert.Equal(FilmRequest.MostFrames, Film(960, 960, 0.05).Film!.Frames);
    }

    /// <summary>Every speed the window offers can be filmed: a slow film has fewer frames a second, down to one.</summary>
    [Fact]
    public void ASlowFilmHasFewerFramesASecond()
    {
        var model = Model("--from-example", "free-flight");
        var project = new Einzel.Project.ProjectLayout(_root);

        FilmOutcome Film(double speed) => StillCommand.Execute(model, project, width: 100, height: 80, dryRun: true, film: new FilmRequest(speed)).Film!;

        Assert.Equal((161, 9.5), (Film(1.0).Frames, Film(1.0).Seconds));
        Assert.Equal((1200, 161.5), (Film(0.05).Frames, Math.Round(Film(0.05).Seconds, 9)));
        Assert.Equal(1200, Film(0.1).Frames);
    }

    /// <summary>What cannot be drawn or filmed is refused at the flag it was asked with.</summary>
    [Theory]
    [InlineData("/args/--ions-at-us", "still", "--ions-at-us", "400")]
    [InlineData("/args/--ions-at-us", "still", "--ions-at-us", "-1")]
    [InlineData("/args/--ions-at-us", "still", "--ions-at-us", "soon")]
    [InlineData("/args/--speed", "film", "--speed", "0")]
    [InlineData("/args/--speed", "film", "--speed", "0.001")]
    [InlineData("/args/--fps", "film", "--fps", "0")]
    [InlineData("/args/--fps", "film", "--fps", "51")]
    [InlineData("/args/--ions-at-us", "film", "--ions-at-us", "1")]
    public void WhatCannotBePlayedIsRefused(string at, string kind, string flag, string value)
    {
        var stdout = new StringWriter();
        var before = Console.Out;
        Console.SetOut(stdout);

        try
        {
            Assert.Equal(1, Program.Main(["render", kind, Model("--from-example", "free-flight"), flag, value, "--dry-run", "--json"]));
        }
        finally
        {
            Console.SetOut(before);
        }

        var said = stdout.ToString();
        using var document = JsonDocument.Parse(said[said.IndexOf("{\n", StringComparison.Ordinal)..]);
        Assert.Equal(at, document.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    internal static (int Width, int Height, byte[] Rgb) Decode(byte[] png)
    {
        int Number(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));

        var (width, height) = (Number(16), Number(20));
        using var packed = new MemoryStream();

        for (var at = 8; at + 8 <= png.Length; at += 12 + Number(at))
        {
            if (png.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
            {
                packed.Write(png, at + 8, Number(at));
            }
        }

        packed.Position = 0;
        using var plain = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionMode.Decompress))
        {
            zlib.CopyTo(plain);
        }

        // The writer uses no filter, so a row is a zero and its bytes.
        var raw = plain.ToArray();

        return (width, height, [.. Enumerable.Range(0, height).SelectMany(y => raw[((y * ((3 * width) + 1)) + 1)..((y + 1) * ((3 * width) + 1))])]);
    }
}
