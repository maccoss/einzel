using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Results;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A still drawn from the window's own camera: the spelling, the picture it gives, and the command
/// line that takes it.
/// </summary>
/// <remarks>
/// A still took a named view only, so a view turned and zoomed by hand in the window had no command
/// spelling - the gap Amendment 25 names. The claim under test is that the spelling is the picture:
/// a still of the window's shape drawn from it is the window's matrix, and of another shape it holds
/// all of what the window showed.
/// </remarks>
public sealed class StillCameraTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-still-camera", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Lens()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Program.Main(["new", path, "--from-template", "einzel-lens"]));

        return path;
    }

    /// <summary>
    /// A camera turned about a point, zoomed and moved, spelled and read back, draws the window's own
    /// matrix across and up the screen, to a rounding.
    /// </summary>
    /// <remarks>
    /// Rows one and two of the matrix are where on the screen a point goes; the third is its depth,
    /// which the still measures for itself from the scene and need not match.
    /// </remarks>
    [Theory]
    [InlineData(1.6)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    public void TheSpellingDrawsTheWindowsPicture(double aspect)
    {
        var scene = Scene(Box("rod", 0, -50.0, -1.0, -1.0, 50.0, 1.0, 1.0));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);

        camera.Orbit(37.0, -12.0, (45.0, 0.5, -0.25));
        camera.ZoomAbout(3.7, 0.4, -0.3);
        camera.PanBy(-0.12, 0.05);

        var window = camera.Matrix(aspect);

        Assert.True(StillCamera.TryParse(camera.Still(aspect).Spelling, out var spelled, out var problem), problem);

        var still = Framing.Showing(spelled!, scene).Matrix(aspect);

        output.WriteLine($"spelling {spelled!.Spelling}");

        foreach (var row in new[] { 0, 1 })
        {
            for (var column = 0; column < 4; column++)
            {
                var a = window[(column * 4) + row];
                var b = still[(column * 4) + row];

                Assert.True(Math.Abs(a - b) <= 1e-12 * Math.Max(1.0, Math.Abs(a)), $"row {row}, column {column}: {a:R} against {b:R}");
            }
        }
    }

    /// <summary>
    /// A still of another shape shows the whole region the window did, filling one of its two
    /// directions, so nothing that was on the screen is cut off.
    /// </summary>
    [Theory]
    [InlineData(1.6, 0.6)]
    [InlineData(0.6, 1.6)]
    public void AStillOfAnotherShapeHoldsAllTheWindowShowed(double windowAspect, double stillAspect)
    {
        var scene = Scene(Box("rod", 0, -50.0, -1.0, -1.0, 50.0, 1.0, 1.0));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["side"]);

        camera.ZoomAbout(2.0, 0.3, 0.2);

        var window = camera.Matrix(windowAspect);
        var still = Framing.Showing(camera.Still(windowAspect), scene).Matrix(stillAspect);

        // The window's corners, taken back into the model at its own center depth, drawn by the still.
        var inverse = Inverse2D(window);
        var widest = 0.0;

        foreach (var (x, y) in new[] { (-1.0, -1.0), (1.0, -1.0), (1.0, 1.0), (-1.0, 1.0) })
        {
            var point = inverse(x, y);
            var (sx, sy) = Clip(still, point);

            output.WriteLine($"window corner ({x}, {y}) is at ({sx:F6}, {sy:F6}) in the still");

            Assert.InRange(sx, -1.0 - 1e-9, 1.0 + 1e-9);
            Assert.InRange(sy, -1.0 - 1e-9, 1.0 + 1e-9);
            widest = Math.Max(widest, Math.Max(Math.Abs(sx), Math.Abs(sy)));
        }

        Assert.Equal(1.0, widest, 9);
    }

    /// <summary>
    /// Turned a quarter round one end of a long rod, so the rod runs away from the viewer, and zoomed
    /// in on that end, the still's frame is deep enough for every corner of it - though the region
    /// shown is a tenth of the rod's length across and its center is half a length off the rod.
    /// </summary>
    /// <remarks>
    /// Zoomed, because a frame takes its depth from the region it shows at the least: a whole rod in
    /// view is deep enough by that alone, and the test would hold with no depth measured at all.
    /// </remarks>
    [Fact]
    public void TheStillIsDeepEnoughForTheWholeScene()
    {
        var scene = Scene(Box("rod", 0, -50.0, -1.0, -1.0, 50.0, 1.0, 1.0));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["side"]);

        camera.Orbit(90.0, 0.0, (50.0, 0.0, 0.0));
        camera.ZoomAbout(10.0, 0.0, 0.0);

        var still = Framing.Showing(camera.Still(1.5), scene).Matrix(1.5);

        foreach (var x in new[] { -50.0, 50.0 })
        {
            foreach (var y in new[] { -1.0, 1.0 })
            {
                foreach (var z in new[] { -1.0, 1.0 })
                {
                    var depth = (still[2] * x) + (still[6] * y) + (still[10] * z) + still[14];

                    Assert.InRange(depth, -1.0, 1.0);
                }
            }
        }
    }

    /// <summary>Every number of a spelling survives the trip through text, so the picture is the same to the last bit of its matrix.</summary>
    [Fact]
    public void ASpellingReadsBackToTheSameCamera()
    {
        var camera = new StillCamera(-32.1234567890123, 24.0000000001, (0.1, -1e-7, 3.0 / 7.0), 40.123456789, 0.1 + 0.2);

        Assert.True(StillCamera.TryParse(camera.Spelling, out var read, out _));
        Assert.Equal(camera, read);
    }

    /// <summary>What does not describe a camera is refused, saying what is wrong with it.</summary>
    [Theory]
    [InlineData("1,2,3,4,5,6", "7 numbers")]
    [InlineData("1,2,3,4,5,6,7,8", "7 numbers")]
    [InlineData("-32,24,0,0,0,NaN,25", "half-width")]
    [InlineData("-32,24,0,0,x,40,25", "center z")]
    [InlineData("-32,91,0,0,0,40,25", "elevation")]
    [InlineData("-32,24,0,0,0,40,0", "more than nothing")]
    [InlineData("-32,24,0,0,0,-40,25", "more than nothing")]
    [InlineData("-32,24,0,0,1e999,40,25", "center z")]
    public void WhatIsNotACameraIsRefused(string text, string said)
    {
        Assert.False(StillCamera.TryParse(text, out var camera, out var problem));
        Assert.Null(camera);
        Assert.Contains(said, problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>einzel render still --camera</c> draws from the camera given, says so, and carries the
    /// spelling in its result; a camera with a named view is refused, as is a side of a cut with no
    /// cut.
    /// </summary>
    [Fact]
    public void TheCommandLineTakesACamera()
    {
        var model = Lens();

        var (exit, json) = Run(["render", "still", model, "--camera=-32,24,48,0,0,30,20", "--width-px", "200", "--height-px", "120", "--dry-run", "--json"]);

        Assert.Equal(0, exit);
        Assert.Equal("camera", json.GetProperty("view").GetString());
        Assert.Equal("-32,24,48,0,0,30,20", json.GetProperty("camera").GetString());

        var (both, refusal) = Run(["render", "still", model, "--view", "side", "--camera=-32,24,48,0,0,30,20", "--dry-run", "--json"]);

        Assert.Equal(1, both);
        Assert.Equal("/args/--camera", refusal.GetProperty("errors")[0].GetProperty("path").GetString());

        var (bad, wrong) = Run(["render", "still", model, "--camera", "1,2,3", "--dry-run", "--json"]);

        Assert.Equal(1, bad);
        Assert.Contains("7 numbers", wrong.GetProperty("errors")[0].GetProperty("constraint").GetString(), StringComparison.Ordinal);

        var (sideless, alone) = Run(["render", "still", model, "--cut-keeps", "positive", "--dry-run", "--json"]);

        Assert.Equal(1, sideless);
        Assert.Equal("/args/--cut-keeps", alone.GetProperty("errors")[0].GetProperty("path").GetString());

        var (faceless, lone) = Run(["render", "still", model, "--cut-lines", "positive", "--dry-run", "--json"]);

        Assert.Equal(1, faceless);
        Assert.Equal("/args/--cut-lines", lone.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    /// <summary>
    /// <c>--cut-lines</c> puts the equipotentials on the face named whichever side the camera is on,
    /// which is what the window does once a cut is open: it keeps the face it first opened toward.
    /// </summary>
    /// <remarks>
    /// Drawn from both sides of the plane with the same face named: the face is the one named each
    /// time, and on one of the two it is the face away from the camera, which the still left to
    /// itself would not choose.
    /// </remarks>
    [Fact]
    public void TheFaceACutsLinesAreDrawnOnCanBeNamed()
    {
        var model = Lens();
        var defaults = new List<string>();

        foreach (var azimuth in new[] { -32.0, 148.0 })
        {
            var camera = new StillCamera(azimuth, 24.0, (48.0, 0.0, 0.0), 40.0, 25.0);
            var (left, chose) = Run(["render", "still", model, "--camera=" + camera.Spelling, "--cut", "xy", "--dry-run", "--json"]);
            var (named, json) = Run(["render", "still", model, "--camera=" + camera.Spelling, "--cut", "xy", "--cut-lines", "positive", "--dry-run", "--json"]);

            Assert.Equal(0, left);
            Assert.Equal(0, named);
            Assert.Equal("positive", json.GetProperty("cutLines").GetString());

            defaults.Add(chose.GetProperty("cutLines").GetString()!);
            output.WriteLine($"azimuth {azimuth}: left to itself, lines on the {defaults[^1]} face");
        }

        // From opposite sides the still chooses opposite faces, so naming one overrode it once.
        Assert.NotEqual(defaults[0], defaults[1]);
    }

    /// <summary>
    /// A still drawn from a camera is drawn from it: the camera of the window opened at iso is the iso
    /// still to every pixel but a rounding's worth, and the same camera zoomed in is another picture.
    /// </summary>
    [Fact]
    public void AStillIsDrawnFromTheCameraGiven()
    {
        var model = Lens();
        var scene = ViewportCommand.Execute(model);
        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);
        var named = Draw(model, "named.png", ["--view", "iso"]);
        var opened = Draw(model, "opened.png", ["--camera=" + camera.Still(1.6).Spelling]);

        camera.ZoomAbout(3.0, 0.2, 0.1);

        var zoomed = Draw(model, "zoomed.png", ["--camera=" + camera.Still(1.6).Spelling]);

        var differing = named.Zip(opened).Count(p => p.First != p.Second);
        output.WriteLine($"iso against the opened camera: {differing} of {named.Length} bytes differ");

        Assert.True(differing <= named.Length / 1000, $"{differing} bytes differ");
        Assert.True(named.Zip(zoomed).Count(p => p.First != p.Second) > named.Length / 10);
    }

    private byte[] Draw(string model, string name, string[] how)
    {
        var file = Path.Combine(_root, name);

        Assert.Equal(0, Run(["render", "still", model, .. how, "--width-px", "320", "--height-px", "200", "--no-scale", "--out", file, "--json"]).Exit);

        return RenderStillTests.Decode(File.ReadAllBytes(file)).Rgb;
    }

    /// <summary>
    /// <c>--cut-keeps</c> keeps the side named, and the two sides are two pictures: the side away from
    /// the viewer, which is the default, and the other one, which a window turned round shows.
    /// </summary>
    [Fact]
    public void TheSideOfACutCanBeNamed()
    {
        var model = Lens();
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        foreach (var keeps in new[] { "default", "positive", "negative" })
        {
            var file = Path.Combine(_root, $"cut-{keeps}.png");
            string[] args = keeps == "default"
                ? ["render", "still", model, "--cut", "xy", "--width-px", "160", "--height-px", "100", "--out", file, "--json"]
                : ["render", "still", model, "--cut", "xy", "--cut-keeps", keeps, "--width-px", "160", "--height-px", "100", "--out", file, "--json"];

            var (exit, json) = Run(args);

            Assert.Equal(0, exit);

            if (keeps != "default")
            {
                Assert.Equal(keeps, json.GetProperty("cutKeeps").GetString());
            }

            output.WriteLine($"{keeps}: keeps {json.GetProperty("cutKeeps").GetString()}");
            bytes[keeps] = File.ReadAllBytes(file);
        }

        Assert.NotEqual(bytes["positive"], bytes["negative"]);
        Assert.True(bytes["default"].SequenceEqual(bytes["positive"]) || bytes["default"].SequenceEqual(bytes["negative"]));
    }

    private static (int Exit, JsonElement Json) Run(string[] args)
    {
        using var captured = new StringWriter();
        var original = Console.Out;

        Console.SetOut(captured);

        int exit;

        try
        {
            exit = Program.Main(args);
        }
        finally
        {
            Console.SetOut(original);
        }

        var text = captured.ToString();

        return (exit, JsonDocument.Parse(text[text.IndexOf('{', StringComparison.Ordinal)..]).RootElement.Clone());
    }

    /// <summary>The model point a place on the screen came from, at the depth of the frame's middle.</summary>
    private static Func<double, double, (double X, double Y, double Z)> Inverse2D(double[] m)
    {
        // Solve the 3x3 of the first three columns for clip (x, y, 0).
        double[,] a =
        {
            { m[0], m[4], m[8] },
            { m[1], m[5], m[9] },
            { m[2], m[6], m[10] },
        };

        var det = (a[0, 0] * ((a[1, 1] * a[2, 2]) - (a[1, 2] * a[2, 1])))
            - (a[0, 1] * ((a[1, 0] * a[2, 2]) - (a[1, 2] * a[2, 0])))
            + (a[0, 2] * ((a[1, 0] * a[2, 1]) - (a[1, 1] * a[2, 0])));

        return (x, y) =>
        {
            double[] b = [x - m[12], y - m[13], 0.0 - m[14]];
            var solved = new double[3];

            for (var c = 0; c < 3; c++)
            {
                var t = (double[,])a.Clone();

                for (var r = 0; r < 3; r++)
                {
                    t[r, c] = b[r];
                }

                solved[c] = ((t[0, 0] * ((t[1, 1] * t[2, 2]) - (t[1, 2] * t[2, 1])))
                    - (t[0, 1] * ((t[1, 0] * t[2, 2]) - (t[1, 2] * t[2, 0])))
                    + (t[0, 2] * ((t[1, 0] * t[2, 1]) - (t[1, 1] * t[2, 0])))) / det;
            }

            return (solved[0], solved[1], solved[2]);
        };
    }

    private static (double X, double Y) Clip(double[] m, (double X, double Y, double Z) p) =>
        ((m[0] * p.X) + (m[4] * p.Y) + (m[8] * p.Z) + m[12],
         (m[1] * p.X) + (m[5] * p.Y) + (m[9] * p.Z) + m[13]);

    internal static ConductorSurface Box(string name, int element, double x0, double y0, double z0, double x1, double y1, double z1) =>
        new(
            Name: name,
            PotentialVolts: 0.0,
            DriveAmplitudeVolts: 0.0,
            VerticesMm:
            [
                x0, y0, z0, x1, y0, z0, x1, y1, z0, x0, y1, z0,
                x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1,
            ],
            Normals: [.. Enumerable.Repeat(0.0, 24)],
            Triangles: [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7])
        {
            Holding = new ElectrodeHolding(name, element, Transparent: false, [new ElectrodeState(null, 0.0, 0.0, [])]),
        };

    internal static ViewportOutcome Scene(params ConductorSurface[] conductors) =>
        new(
            ModelPath: "probe.json",
            Trajectories: [],
            ProducesTrajectories: true,
            LowestEnergyEv: null,
            HighestEnergyEv: null,
            Conductors: conductors,
            Equipotentials: [],
            LowestPotentialVolts: null,
            HighestPotentialVolts: null,
            Density: [],
            PeakDensityPerCubicMeter: null,
            DensityAtUs: null,
            Ends: null,
            Warnings: Array.Empty<ValidityWarning>());
}
