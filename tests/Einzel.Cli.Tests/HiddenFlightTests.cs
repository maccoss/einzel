using Einzel.Commands;
using Einzel.Render;

namespace Einzel.Cli.Tests;

/// <summary>A flight that metal hides, drawn through the metal as a pale line.</summary>
public sealed class HiddenFlightTests : IDisposable
{
    private const int Width = 640;
    private const int Height = 400;

    private readonly string _directory = Directory.CreateTempSubdirectory("einzel-hidden-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>
    /// Under the roof the flight is pale, clear of it the flight is its own color, and without the
    /// option the roof is all there is to see.
    /// </summary>
    [Fact]
    public void OnlyTheStretchUnderTheRoofIsPale()
    {
        var scene = ViewportCommand.Execute(NamedViewTests.TwoPlates(_directory, alongZ: false));
        var with = Draw(scene, throughMetal: true);
        var without = Draw(scene, throughMetal: false);

        // The roof is from x = 10.3 to 50.3 mm, seen from straight above it.
        foreach (var x in new[] { 14.0, 30.0, 46.0 })
        {
            Assert.True(IsPale(Darkest(with, scene, x, brightest: true)), $"at {x} mm");
            Assert.False(IsPale(Darkest(without, scene, x, brightest: true)), $"at {x} mm");
        }

        foreach (var x in new[] { 6.0, 56.0 })
        {
            Assert.False(IsPale(Darkest(with, scene, x, brightest: false)), $"at {x} mm");
            Assert.Equal(Darkest(without, scene, x, brightest: false), Darkest(with, scene, x, brightest: false));
        }
    }

    /// <summary>A flight behind another flight is not behind metal.</summary>
    [Fact]
    public void OneFlightDoesNotHideAnother()
    {
        var scene = ViewportCommand.Execute(NamedViewTests.TwoPlates(_directory, alongZ: false));
        var path = scene.Trajectories[0];

        // A sheaf of flights under one another, and no metal over them.
        var bare = scene with
        {
            Conductors = [],
            Trajectories = [.. Enumerable.Range(0, 5).Select(i => path with
            {
                PointsMm = [[2.0, -i, 0.05 * i], [62.0, -i, -0.05 * i]],
                EnergyEv = [100.0, 100.0],
            })],
        };

        Assert.Equal(Draw(bare, throughMetal: false), Draw(bare, throughMetal: true));
    }

    /// <summary>Metal that is seen through hides nothing, so nothing is drawn as hidden.</summary>
    [Fact]
    public void TranslucentMetalHidesNothing()
    {
        var scene = ViewportCommand.Execute(NamedViewTests.TwoPlates(_directory, alongZ: false));
        var rgb = Draw(scene, throughMetal: true, opacity: ViewportPicture.SeeThroughOpacity);

        Assert.DoesNotContain(Enumerable.Range(0, rgb.Length / 3), i => IsPale((rgb[3 * i], rgb[(3 * i) + 1], rgb[(3 * i) + 2])));
    }

    /// <summary>The composition is what it was where hidden flights are not asked for.</summary>
    [Fact]
    public void NothingIsAddedWhereItIsNotAskedFor()
    {
        var scene = ViewportCommand.Execute(NamedViewTests.TwoPlates(_directory, alongZ: false));
        var plain = ViewportPicture.Compose(scene);
        var through = ViewportPicture.Compose(scene, throughMetal: true);

        Assert.DoesNotContain(plain, l => l.Behind);
        Assert.Equal(["field", "paths", "ends", "selection", "rims", "cut", "conductors", "density"], plain.Select(l => l.Name));
        Assert.Equal("through", Assert.Single(through, l => l.Behind).Name);
        Assert.Equal(plain.Select(l => l.Name).Append("through").Order(), through.Select(l => l.Name).Order());
    }

    /// <summary>The still says so on the file, and not where the metal is translucent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheStillSaysWhatAPaleLineIs(bool seeThrough)
    {
        var model = NamedViewTests.TwoPlates(_directory, alongZ: false);
        var png = Path.Combine(_directory, "still.png");
        var still = StillCommand.Execute(
            model, PlotCommand.ProjectOf(model), width: 200, height: 120, seeThrough: seeThrough, outputPath: png, throughMetal: true);

        Assert.Equal(!seeThrough, still.FlightsThroughMetal);
        Assert.Equal(!seeThrough, System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(png)).Contains("behind the metal", StringComparison.Ordinal));
    }

    /// <summary>With nothing in front of it, a layer drawn only behind others is not drawn.</summary>
    [Fact]
    public void WithNothingInFrontNothingIsDrawn()
    {
        var scene = ViewportCommand.Execute(NamedViewTests.TwoPlates(_directory, alongZ: false));
        var through = StillCommand.Raster(ViewportPicture.Compose(scene, throughMetal: true).Single(l => l.Behind));
        var rgb = Rasterizer.Draw(
            [through], Matrix(scene), new RasterLighting(ViewportPicture.Brightness, 1.0), (1, 1, 1), 64, 40);

        Assert.NotEmpty(through.Lines);
        Assert.All(rgb, v => Assert.Equal(255, v));
    }

    /// <summary>A layer drawn behind others that would hide or veil them is refused by name.</summary>
    [Fact]
    public void ALayerBehindOthersHidesNothing()
    {
        var layer = new RasterLayer([], [], 1.0, WritesDepth: true, Name: "through", Behind: true);

        var refused = Assert.Throws<ArgumentException>(() => Rasterizer.Draw(
            [layer], Framing.Measure(ViewportCommand.Execute(NamedViewTests.TwoPlates(_directory, false)), 0, 0).Matrix(1.0),
            new RasterLighting(ViewportPicture.Brightness, 1.0), (1, 1, 1), 8, 8));

        Assert.Contains("through", refused.Message, StringComparison.Ordinal);
    }

    private static byte[] Draw(ViewportOutcome scene, bool throughMetal, double opacity = 1.0) => Rasterizer.Draw(
        [.. ViewportPicture.Compose(scene, opacity, throughMetal: throughMetal).Select(StillCommand.Raster)],
        Matrix(scene),
        new RasterLighting(ViewportPicture.Brightness, ViewportPicture.LineBrightness),
        ColorRamp.Ground,
        Width,
        Height);

    private static double[] Matrix(ViewportOutcome scene)
    {
        var (azimuth, elevation) = ViewportPicture.Views["top"];

        return Framing.Measure(scene, azimuth, elevation).Matrix((double)Width / Height);
    }

    // The brightest or darkest of the few pixels across the axis at one place along it: the line is
    // about a pixel and a half wide, so which one it lands on is a rounding.
    private static (byte R, byte G, byte B) Darkest(byte[] rgb, ViewportOutcome scene, double x, bool brightest)
    {
        var m = Matrix(scene);
        var px = (int)(((m[0] * x) + m[12] + 1) / 2 * Width);
        var py = (int)((1 - ((m[1] * x) + m[13])) / 2 * Height);

        var across = Enumerable.Range(-2, 5)
            .Select(d => 3 * (((py + d) * Width) + px))
            .Select(i => (R: rgb[i], G: rgb[i + 1], B: rgb[i + 2]))
            .OrderBy(c => c.R + c.G)
            .ToList();

        return brightest ? across[^1] : across[0];
    }

    // Yellow: strong in red and green and clearly short of blue, which neither gray metal nor the
    // energy ramp's dark end is.
    private static bool IsPale((byte R, byte G, byte B) c) => c.R > 150 && c.G > 140 && c.B < c.R - 40 && Math.Abs(c.R - c.G) < 40;
}
