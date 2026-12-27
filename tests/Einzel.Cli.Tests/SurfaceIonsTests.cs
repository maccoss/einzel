using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Geometry;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The model's ions drawn running over its potential surface.</summary>
public sealed class SurfaceIonsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-surface-ions", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// A line starts and ends under the ion's own path, the right way round, on a plane drawn along
    /// either of its axes, and has the height of the field there.
    /// </summary>
    [Theory]
    [InlineData("einzel-lens")]
    [InlineData("rectilinear-trap-extraction")]
    public void ALineLiesOnTheSurfaceUnderTheIon(string example)
    {
        var model = Example(example);
        var request = new SurfaceRequest(Samples: 201);
        var picture = SurfacePicture.Of(model, request, ions: true);
        var surface = picture.Surface;
        var line = picture.Ions!.Layer.Lines[0].PointsMm;
        var flight = ViewportCommand.Execute(model).Trajectories[0].PointsMm;
        var (across, deep) = ("xyz".IndexOf(surface.AcrossAxis, StringComparison.Ordinal), "xyz".IndexOf(surface.DeepAxis, StringComparison.Ordinal));

        output.WriteLine($"{surface.AcrossAxis} across, {surface.DeepAxis} deep, sign {surface.DeepSign}; {line.Count / 3} points");

        Assert.Equal(flight[0][across], line[0], 9);
        Assert.Equal(surface.DeepSign * flight[0][deep], line[2], 9);
        Assert.NotEqual(0.0, flight[0][deep]);

        var probe = FieldProbe.Open(model);
        var worst = 0.0;

        for (var p = 0; p < line.Count; p += 3)
        {
            var at = new double[3];
            at[across] = line[p];
            at[deep] = line[p + 2] / surface.DeepSign;
            at[3 - across - deep] = surface.OffsetMm;

            var status = probe.SamplePotential(
                FieldProbe.MillimetersToMeters(new Vec3(at[0], at[1], at[2])), 0.0, false, out var volts, out var distance, out _, out _, out _);

            // A cell's width from metal the surface is a wall between two nodes.
            if (status == ProbeStatus.Ok && distance is null or > 1e-3)
            {
                worst = Math.Max(worst, Math.Abs((line[p + 1] / picture.MmPerUnit) - volts));
            }
        }

        output.WriteLine($"worst {worst:G4} V of {picture.High - picture.Low:G4}");
        Assert.InRange(worst, 0.0, 0.02 * (picture.High - picture.Low));
    }

    /// <summary>A surface taken with its ions and drawn without them is, to the byte, one taken without.</summary>
    [Fact]
    public void WithoutItsIonsASurfaceIsAsItWas()
    {
        var model = Example("einzel-lens");
        var request = new SurfaceRequest(Samples: 61);
        var camera = SurfaceCamera.Of("iso");
        var bare = SurfacePicture.Of(model, request);
        var with = SurfacePicture.Of(model, request, ions: true);

        Assert.Null(bare.Ions);
        Assert.Equal(bare.Draw(camera, 240, 150), with.Draw(camera, 240, 150));
        Assert.Equal(bare.Draw(camera, 240, 150), bare.Draw(camera, 240, 150, ions: true));
        Assert.NotEqual(bare.Draw(camera, 240, 150), with.Draw(camera, 240, 150, ions: true));
    }

    /// <summary>A surface held without ions is taken again when they are asked for, and one held with them serves both.</summary>
    [Fact]
    public void AHeldSurfaceIsTakenAgainOnlyForIonsItLacks()
    {
        var model = Example("einzel-lens");
        var request = new SurfaceRequest(Samples: 61);

        (SurfaceOutcome Drawn, SurfacePicture Picture) Take(SurfacePicture? held, bool ions) =>
            SurfaceCommand.Take(model, new ProjectLayout(_root), request, width: 240, height: 150, picture: held, ions: ions);

        var bare = Take(null, ions: false);
        var with = Take(bare.Picture, ions: true);
        var again = Take(with.Picture, ions: false);

        Assert.Null(bare.Drawn.IonsDrawn);
        Assert.NotSame(bare.Picture, with.Picture);
        Assert.Equal(1, with.Drawn.IonsDrawn);
        Assert.Same(with.Picture, again.Picture);
        Assert.Null(again.Drawn.IonsDrawn);
        Assert.Equal(bare.Drawn.Warnings, again.Drawn.Warnings);

        // Shown and hidden without another draw, what is said is what a draw would say.
        Assert.Equal(1, with.Picture.Shown(again.Drawn, ions: true).IonsDrawn);
        Assert.Null(with.Picture.Shown(with.Drawn, ions: false).IonsDrawn);
    }

    /// <summary>
    /// Ions that fly beside the plane drawn are said to, with how far and how much it matters, and ones
    /// in it are not.
    /// </summary>
    [Fact]
    public void IonsOffThePlaneAreSaidToBe()
    {
        var model = Example("einzel-lens");
        var (inPlane, _) = Dry(model, new SurfaceRequest(Samples: 121));
        var (beside, _) = Dry(model, new SurfaceRequest(OffsetMm: 4.0, Samples: 121));

        output.WriteLine($"in the plane {inPlane.IonsHeightGap:G4} V; 4 mm beside it {beside.IonsHeightGap:G4} V");

        Assert.Equal(0.0, inPlane.IonsOffPlaneMm);
        Assert.InRange(inPlane.IonsHeightGap!.Value, 0.0, 10.0);
        Assert.DoesNotContain("render.ions-off-plane", inPlane.WarningCodes);

        Assert.Equal(4.0, beside.IonsOffPlaneMm!.Value, 9);
        Assert.InRange(beside.IonsHeightGap!.Value, 25.0, 500.0);
        Assert.Contains("render.ions-off-plane", beside.WarningCodes);
    }

    /// <summary>
    /// A surface of few samples is wrong under an ion that never leaves the plane, and it is the surface
    /// that is said to be and not the ion; beside the plane on a fine one, the other way about.
    /// </summary>
    [Fact]
    public void ACoarseSurfaceIsNotTheIonsDoing()
    {
        var model = Example("einzel-lens");
        var (coarse, _) = Dry(model, new SurfaceRequest(Samples: 21));
        var (beside, _) = Dry(model, new SurfaceRequest(OffsetMm: 4.0, Samples: 241));

        output.WriteLine($"21 samples: {coarse.IonsHeightGap:G4} V at {coarse.IonsOffPlaneMm} mm; 241, 4 mm beside: {beside.IonsHeightGap:G4} V");

        Assert.Equal(0.0, coarse.IonsOffPlaneMm);
        Assert.InRange(coarse.IonsHeightGap!.Value, 25.0, 500.0);
        Assert.Contains("render.ions-over-coarse-surface", coarse.WarningCodes);
        Assert.DoesNotContain("render.ions-off-plane", coarse.WarningCodes);

        Assert.Contains("render.ions-off-plane", beside.WarningCodes);
        Assert.DoesNotContain("render.ions-over-coarse-surface", beside.WarningCodes);
    }

    /// <summary>A crowd is drawn as a hundred of it, and says so.</summary>
    [Fact]
    public void ACrowdIsSampled()
    {
        var (drawn, picture) = Dry(Example("rectilinear-trap-extraction"), new SurfaceRequest(Samples: 61));

        Assert.Equal(2000, drawn.IonsFlown);
        Assert.InRange(drawn.IonsDrawn!.Value, 1, SurfaceIons.MostDrawn);
        Assert.True(picture.Ions!.Layer.Lines.Count >= drawn.IonsDrawn);
        Assert.Contains("render.ions-sampled", drawn.WarningCodes);

        // The key counts all of them, and not the hundred drawn.
        Assert.Equal(2000, picture.Ions.Key(FlightColoring.Fate).Sum(entry => entry.Count));
    }

    /// <summary>
    /// A species of a few ions among thousands is among those drawn, whatever its place in the list, and
    /// each species has its share.
    /// </summary>
    [Theory]
    [InlineData(5000, 10)]
    [InlineData(10, 5000)]
    [InlineData(1, 100, 1)]
    [InlineData(700, 200, 100)]
    [InlineData(3000, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1)]
    public void EverySpeciesIsAmongThoseDrawn(params int[] ions)
    {
        var chosen = SurfaceIons.Chosen(Flown(ions));
        var each = ions.Select((_, s) => chosen.Count(f => f.Species == $"s{s}")).ToList();

        output.WriteLine($"{string.Join(", ", ions)} flown, {string.Join(", ", each)} drawn");

        Assert.Equal(SurfaceIons.MostDrawn, chosen.Count);
        Assert.Equal(chosen.Count, chosen.Distinct().Count());

        for (var s = 0; s < ions.Length; s++)
        {
            var share = (double)ions[s] * SurfaceIons.MostDrawn / ions.Sum();

            // Its share to the ion, but for the one each rare species took from the common ones.
            Assert.InRange(each[s], Math.Max(1.0, Math.Floor(share) - ions.Length), Math.Max(1.0, Math.Ceiling(share)));
        }
    }

    /// <summary>All of a hundred are drawn, and of more species than that one ion of a hundred of them.</summary>
    [Fact]
    public void AHundredIonsAreAllDrawnAndMoreSpeciesThanThatAreNot()
    {
        Assert.Equal(100, SurfaceIons.Chosen(Flown([60, 40])).Count);
        Assert.Equal(100, SurfaceIons.Chosen(Flown([.. Enumerable.Repeat(2, 150)])).Select(f => f.Species).Distinct().Count());
    }

    /// <summary>
    /// The few that were lost of thousands that arrived are among those drawn, and where there are more species, each
    /// ending in more than one way, than ions to draw, every species still is.
    /// </summary>
    [Fact]
    public void EveryWayTheIonsEndedIsAmongThoseDrawn()
    {
        static TrajectoryPath Ending(TrajectoryPath path, int k, int every) => path with { End = k % every == 7 ? PathEnd.Lost : PathEnd.Arrived };

        var few = SurfaceIons.Chosen([.. Flown([5000]).Select((p, k) => Ending(p, k, 2500))]);

        Assert.Equal(SurfaceIons.MostDrawn, few.Count);
        Assert.Equal(1, few.Count(p => p.End == PathEnd.Lost));

        var many = SurfaceIons.Chosen([.. Flown([.. Enumerable.Repeat(20, 80)]).Select((p, k) => Ending(p, k, 10))]);

        Assert.Equal(SurfaceIons.MostDrawn, many.Count);
        Assert.Equal(80, many.Select(p => p.Species).Distinct().Count());

        // One of each species was lost, where taking them evenly does not come: some are drawn, for one of their own species.
        foreach (var (species, ions, drawn) in new[] { (60, 100, 60), (150, 8, 100) })
        {
            var rare = SurfaceIons.Chosen([.. Flown([.. Enumerable.Repeat(ions, species)]).Select((p, k) => Ending(p, k, ions))]);

            Assert.Equal(SurfaceIons.MostDrawn, rare.Count);
            Assert.Equal(drawn, rare.Select(p => p.Species).Distinct().Count());
            Assert.Equal(1, rare.Count(p => p.End == PathEnd.Lost));
        }
    }

    /// <summary>
    /// Ions that run along one path are drawn in one color from end to end, that of the rarest, and the picture says
    /// which colors of its key are under it.
    /// </summary>
    [Fact]
    public void ColorsAlongOnePathAreNotMixedAndAreSaid()
    {
        var model = Example("einzel-lens");

        // In a static field ions of any mass and one energy follow one path.
        Mix(model, ("light", 200.0, 1.0, 1.0, 2), ("mid", 500.0, 1.0, 1.0, 1), ("heavy", 1200.0, 1.0, 1.0, 3));

        var (drawn, picture) = Dry(model, coloredBy: FlightColoring.MassToCharge);
        var said = Assert.Single(drawn.Warnings, w => w.Code == "render.ion-colors-overlap");

        output.WriteLine(said.Message);
        Assert.Contains("hardly shows 1200 (heavy), 200 (light):", said.Message, StringComparison.Ordinal);

        var rgb = picture.Draw(SurfaceCamera.Of("iso"), 480, 300, ions: true, coloredBy: FlightColoring.MassToCharge);
        var pixels = rgb.Chunk(3).Select(p => (p[0], p[1], p[2])).CountBy(p => p).ToDictionary();
        var seen = picture.Ions!.Key(FlightColoring.MassToCharge)
            .Select(e => pixels.GetValueOrDefault(((byte)Math.Round(255 * e.R), (byte)Math.Round(255 * e.G), (byte)Math.Round(255 * e.B)))).ToList();

        output.WriteLine($"pixels of light, mid, heavy: {string.Join(", ", seen)}");
        Assert.Equal((0, 0), (seen[0], seen[2]));
        Assert.True(seen[1] > 50, $"{seen[1]} pixels");

        // Neither in black, nor in colors that do not hide each other.
        Assert.DoesNotContain("render.ion-colors-overlap", Dry(model).Drawn.WarningCodes);
        Assert.DoesNotContain("render.ion-colors-overlap", Dry(model, coloredBy: FlightColoring.Fate).Drawn.WarningCodes);
        File.Delete(model);
        Assert.DoesNotContain("render.ion-colors-overlap", Dry(Mixture(), coloredBy: FlightColoring.MassToCharge).Drawn.WarningCodes);
    }

    /// <summary>
    /// An ion over the surface has the color it has in the viewport, by mass-to-charge and by how it ended, and
    /// the key is the viewport's, but for the ions that are not on the picture.
    /// </summary>
    [Fact]
    public void AnIonHasTheColorItHasInTheViewport()
    {
        var model = Mixture();
        var scene = ViewportCommand.Execute(model);
        var ions = SurfacePicture.Of(model, new SurfaceRequest(Samples: 61), ions: true).Ions!;

        Assert.Equal([PathEnd.Arrived, PathEnd.Lost, PathEnd.Arrived], scene.Trajectories.Select(p => p.End));

        foreach (var by in new[] { FlightColoring.MassToCharge, FlightColoring.Fate })
        {
            var layers = ions.Layers(by);
            var colors = FlightColors.Of(scene, by)!;

            // One flight to a line here, none of them leaving the rectangle, and the edges in the order they were flown.
            var lines = layers.Skip(1).SelectMany(l => l.Lines).ToDictionary(l => l.PointsMm);

            Assert.Equal(colors, layers[0].Lines.Select(l => (lines[l.PointsMm].R, lines[l.PointsMm].G, lines[l.PointsMm].B)));
            Assert.Equal(by == FlightColoring.Fate ? ViewportPicture.StopKey(scene) : FlightColors.Key(scene, by), ions.Key(by));

            // White under each, wider, and never over a color.
            Assert.All(layers[0].Lines, l => Assert.Equal((1.0, 1.0, 1.0), (l.R, l.G, l.B)));
            Assert.All(layers.Skip(1), l => Assert.True(layers[0].LineWidthPx > l.LineWidthPx));

            // Each color over the edges, and over every commoner one.
            Assert.Equal(Enumerable.Range(1, layers.Count), layers.Select(l => l.Rank));
            Assert.Equal(ions.Key(by).Count, layers.Count - 1);
            Assert.Equal(layers.Skip(1).Select(l => l.Lines.Count).OrderDescending(), layers.Skip(1).Select(l => l.Lines.Count));
        }

        Assert.Same(ions.Layer, Assert.Single(ions.Layers(null)));
        Assert.Empty(ions.Key(null));
        Assert.Throws<ArgumentException>(() => ions.Layers(FlightColoring.Energy));

        // The part of the plane one species alone passes over: the key has it, in the color it had, and no other.
        var beside = SurfacePicture.Of(model, new SurfaceRequest(BoxMm: [-60, 3, -50, 5], Samples: 61), ions: true).Ions!;

        Assert.Equal(ions.Key(FlightColoring.MassToCharge)[^1], Assert.Single(beside.Key(FlightColoring.MassToCharge)));
    }

    /// <summary>
    /// The line draws each coloring and says in the result, on the screen and in the file what the colors mean;
    /// it refuses energy, and a color for ions that are not drawn.
    /// </summary>
    [Fact]
    public void TheLineColorsTheIonsAndSaysWhatTheColorsMean()
    {
        var model = Mixture();
        var pixels = new List<string>();

        foreach (var by in new[] { null, "mz", "fate" })
        {
            var file = Path.Combine(_root, (by ?? "black") + ".png");
            string[] line = ["render", "surface", model, "--samples", "61", "--width-px", "240", "--height-px", "150", "--out", file, "--ions", .. by is null ? Array.Empty<string>() : ["--color-ions", by]];
            var (code, json) = Cli([.. line, "--json"]);
            var said = JsonNode.Parse(json)!;
            var colors = said["ionColors"]!.AsArray().Select(c => (Label: (string)c!["label"]!, Color: (string)c["color"]!, Flights: (int)c["flights"]!)).ToList();

            output.WriteLine($"{by}: {string.Join(", ", colors)}");

            Assert.Equal(0, code);
            Assert.Equal(by, (string?)said["ionsColoredBy"]);
            Assert.Equal(by switch { "mz" => ["200 (light)", "501 (slow)", "1200 (heavy)"], "fate" => ["arrived", "lost"], _ => [] }, colors.Select(c => c.Label));
            Assert.Equal(by is null ? 0 : (int)said["ionsFlown"]!, colors.Sum(c => c.Flights));

            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));

            Assert.Equal(by is not null, text.Contains("Ion colors", StringComparison.Ordinal));
            Assert.All(colors, c => Assert.Contains($"{c.Label} {c.Color} ({c.Flights} flown)", text, StringComparison.Ordinal));

            var (_, plain) = Cli([.. line, "--dry-run"]);

            Assert.Equal(by is not null, plain.Contains("ions colored by", StringComparison.Ordinal));
            Assert.All(colors, c => Assert.Contains($"{c.Label} {c.Color} ({c.Flights} flown)", plain, StringComparison.Ordinal));

            pixels.Add(text[text.IndexOf("IDAT", StringComparison.Ordinal)..text.IndexOf("IEND", StringComparison.Ordinal)]);
        }

        Assert.Equal(3, pixels.Distinct(StringComparer.Ordinal).Count());

        foreach (var wrong in new string[][] { ["--color-ions", "mz"], ["--ions", "--color-ions", "energy"] })
        {
            var (code, why) = Cli(["render", "surface", model, .. wrong, "--dry-run", "--json"]);

            Assert.Equal(1, code);
            Assert.Contains("/args/--color-ions", why, StringComparison.Ordinal);
        }
    }

    /// <summary>A color asked for changes nothing where the ions are not drawn.</summary>
    [Fact]
    public void AColorIsNothingWithoutTheIons()
    {
        var picture = SurfacePicture.Of(Example("einzel-lens"), new SurfaceRequest(Samples: 61), ions: true);
        var camera = SurfaceCamera.Of("iso");

        Assert.Equal(picture.Draw(camera, 240, 150), picture.Draw(camera, 240, 150, coloredBy: FlightColoring.Fate));
        Assert.NotEqual(picture.Draw(camera, 240, 150, ions: true), picture.Draw(camera, 240, 150, ions: true, coloredBy: FlightColoring.Fate));
    }

    /// <summary>A trace species that starts in a place of its own is on the picture, and the message counts it.</summary>
    [Fact]
    public void ATraceSpeciesIsOnThePicture()
    {
        var model = Example("einzel-lens");

        // Six hundred ions a millimeter off the axis, and three of another species three millimeters off it.
        Mix(model, ("major", 500.0, 1.0, 1.0, 600), ("trace", 500.0, 3.0, 1.0, 3));

        var (drawn, picture) = Dry(model, new SurfaceRequest(Samples: 61));
        var starts = picture.Ions!.Layer.Lines.Select(l => Math.Round(Math.Abs(l.PointsMm[2]), 6)).ToList();

        Assert.Equal(603, drawn.IonsFlown);
        Assert.Contains(3.0, starts);
        Assert.Contains(1.0, starts);
        Assert.Contains("render.ions-sampled", drawn.WarningCodes);
        Assert.Contains(picture.Ions.Warnings, w => w.Message.Contains("some of each of the 2 species", StringComparison.Ordinal));
    }

    /// <summary>
    /// Ions over a rectangle narrower than the steps their flight was recorded at are drawn over it and measured
    /// there, as they are over a wide one.
    /// </summary>
    [Theory]
    [InlineData(-5.0, -4.8)]
    [InlineData(0.0, 0.1)]
    [InlineData(0.0, 0.001)]
    [InlineData(-52.0, -51.9)]
    public void WhatIsDrawnIsMeasuredHoweverSmallTheRectangle(double from, double to)
    {
        var (drawn, picture) = Dry(Example("einzel-lens"), new SurfaceRequest(BoxMm: [from, -3, to, 3], OffsetMm: 4.0, Samples: 61));
        var line = Assert.Single(picture.Ions!.Layer.Lines).PointsMm;

        // The longer side of a rectangle is drawn across, so x runs into this one.
        Assert.Equal("x", picture.Surface.DeepAxis);

        var (first, last) = (picture.Surface.DeepSign * line[2], picture.Surface.DeepSign * line[^1]);

        output.WriteLine($"{from} to {to}: line {first} to {last}, {drawn.IonsOffPlaneMm} mm, {drawn.IonsHeightGap:G4} V");

        Assert.Equal(1, drawn.IonsDrawn);
        Assert.Equal(from, first, 9);
        Assert.Equal(to, last, 9);
        Assert.Equal(4.0, drawn.IonsOffPlaneMm!.Value, 9);
        Assert.NotNull(drawn.IonsHeightGap);
        Assert.Equal(from == -5.0, drawn.WarningCodes.Contains("render.ions-off-plane"));
    }

    /// <summary>An ion that flies along a line of the wire mesh is one unbroken line, as one between two of them is.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.3)]
    public void AnIonAlongAMeshLineIsUnbroken(double startMm)
    {
        const int Width = 480, Height = 300;

        var model = Example("einzel-lens");
        var document = JsonNode.Parse(File.ReadAllText(model))!;

        document["source"]!["position"]!["value"]![1] = startMm;
        File.WriteAllText(model, document.ToJsonString());

        var picture = SurfacePicture.Of(model, new SurfaceRequest(BoxMm: [-30, -12, 30, 12], Samples: 121), ions: true);

        // From above and from high enough that no hill stands before the line.
        foreach (var camera in new[] { SurfaceCamera.Of("top"), new SurfaceCamera(SurfaceCamera.Of("iso").Azimuth, 0.75 * SurfaceCamera.Of("top").Elevation) })
        {
            var laid = picture.Arrange((camera.Azimuth, camera.Elevation), Width, Height, scale: true).Matrix;
            var line = Assert.Single(picture.Ions!.Layer.Lines).PointsMm;
            var rgb = picture.Draw(camera, Width, Height, ions: true);
            var (seen, dark) = (0, 0);

            // The darkest pixel within one of each place along the line. The mesh's darkest is far lighter.
            for (var p = 0; p < line.Count; p += 3)
            {
                double Clip(int row) => (laid[row] * line[p]) + (laid[4 + row] * line[p + 1]) + (laid[8 + row] * line[p + 2]) + laid[12 + row];

                var (x, y) = ((int)((Clip(0) + 1.0) * 0.5 * Width), (int)((1.0 - Clip(1)) * 0.5 * Height));
                var least = Enumerable.Range(-1, 3).SelectMany(dx => Enumerable.Range(-1, 3).Select(dy => 3 * (((y + dy) * Width) + x + dx)))
                    .Min(i => rgb[i] + rgb[i + 1] + rgb[i + 2]);

                seen++;
                dark += least < 200 ? 1 : 0;
            }

            output.WriteLine($"{camera}, y = {startMm}: {dark} of {seen} places dark");
            Assert.Equal(seen, dark);
        }
    }

    /// <summary>Ions over one instant of a changing field are said to be.</summary>
    [Fact]
    public void IonsOverOneInstantAreSaidToBe()
    {
        var (driven, _) = Dry(Example("quadrupole-rf-stable"), new SurfaceRequest(BoxMm: [-3, -3, 3, 3], Samples: 61));
        var (still, _) = Dry(Example("einzel-lens"), new SurfaceRequest(Samples: 61));

        Assert.Contains("render.ions-over-one-instant", driven.WarningCodes);
        Assert.DoesNotContain("render.ions-over-one-instant", still.WarningCodes);
    }

    /// <summary>A model that computes a density has no ions to draw, and none are (RND-8).</summary>
    [Fact]
    public void ADensityHasNoIonsToDraw()
    {
        var (drawn, picture) = Dry(Example("drift-tube-diffusion"), new SurfaceRequest(BoxMm: [0, -5, 50, 5], Samples: 61));

        Assert.Equal(0, drawn.IonsDrawn);
        Assert.Empty(picture.Ions!.Layer.Lines);
        Assert.Contains("render.no-trajectories", drawn.WarningCodes);
    }

    /// <summary>An ion that never passes over what is drawn is not on the picture, and that is said.</summary>
    [Fact]
    public void IonsBesideWhatIsDrawnAreSaidToBe()
    {
        var (drawn, _) = Dry(Example("einzel-lens"), new SurfaceRequest(BoxMm: [0, 5, 160, 12], Samples: 61));

        Assert.Equal(1, drawn.IonsFlown);
        Assert.Equal(0, drawn.IonsDrawn);
        Assert.Null(drawn.IonsOffPlaneMm);
        Assert.Contains("render.ions-beside-surface", drawn.WarningCodes);
    }

    private static List<TrajectoryPath> Flown(IReadOnlyList<int> ions) =>
        [.. ions.SelectMany((n, s) => Enumerable.Range(0, n).Select(k => new TrajectoryPath([[k, s, 0.0]], [1.0], "arrived") { Species = $"s{s}" }))];

    /// <summary>The lens with a light and a heavy ion that cross it, and one too slow for its hill, which comes back and is lost.</summary>
    private string Mixture()
    {
        var model = Example("einzel-lens");

        Mix(model, ("light", 200.0, -1.5, 1.0, 1), ("slow", 501.0, 2.5, 0.42, 1), ("heavy", 1200.0, 3.5, 1.0, 1));

        return model;
    }

    /// <summary>Gives a model of one ion several species in its place.</summary>
    private static void Mix(string model, params (string Name, double MassDa, double YMm, double Kilovolts, int Ions)[] of)
    {
        var document = JsonNode.Parse(File.ReadAllText(model))!.AsObject();
        var (ion, source) = (document["ion"]!.AsObject(), document["source"]!.AsObject());

        document["species"] = new JsonArray([.. of.Select(kind =>
        {
            var species = ion.DeepClone().AsObject();
            var from = source.DeepClone().AsObject();

            species["name"] = kind.Name;
            species["massToCharge"]!["value"] = kind.MassDa;
            from["position"]!["value"]![1] = kind.YMm;
            from["accelerationPotential"]!["value"] = kind.Kilovolts;
            from["cloud"] = new JsonObject { ["ions"] = kind.Ions, ["seed"] = 1 };
            species["source"] = from;

            return (JsonNode)species;
        })]);
        document["schemaVersion"] = "0.33";
        document.Remove("ion");
        document.Remove("source");
        File.WriteAllText(model, document.ToJsonString());
    }

    private static (int Code, string Out) Cli(params string[] line)
    {
        var (was, wrong) = (Console.Out, Console.Error);
        using var said = new StringWriter();
        using var error = new StringWriter();

        try
        {
            Console.SetOut(said);
            Console.SetError(error);

            var code = Program.Main(line);

            return (code, said.ToString() is { Length: > 0 } text ? text : error.ToString());
        }
        finally
        {
            Console.SetOut(was);
            Console.SetError(wrong);
        }
    }

    private (SurfaceOutcome Drawn, SurfacePicture Picture) Dry(string model, SurfaceRequest? request = null, FlightColoring? coloredBy = null) =>
        SurfaceCommand.Take(model, new ProjectLayout(_root), request ?? new SurfaceRequest(Samples: 61), width: 240, height: 150, dryRun: true, ions: true, coloredBy: coloredBy);

    private string Example(string name)
    {
        var path = Path.Combine(_root, "models", name + ".json");

        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Program.Main(["init", _root]));
        }

        Assert.Equal(0, Program.Main(["new", path, "--from-example", name]));

        return path;
    }
}
