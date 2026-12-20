using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;
using Einzel.Project;
using Einzel.Render;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The equipotentials are spread over the potentials the field has, and not over what the
/// interpolant reads inside metal or what an electrode reaches off the plane they are drawn on.
/// </summary>
/// <remarks>
/// A field with no charge in it is nowhere outside what its conductors hold, so every expected
/// range here is the volts a template declares.
/// </remarks>
public sealed class EquipotentialRangeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-lines", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The range is the electrodes' to the last digit, and all twelve lines are drawn.</summary>
    /// <remarks>
    /// Before: 778 V at the top of the C-trap's 500, with seven lines of twelve, two of those inside
    /// the rods; 588 on the quadrupole's 500, 346 on the multipole's 300, 425 on the Paul trap's
    /// 400 and 280 on the linear ion trap's 257. The C-trap's other rods, at -500 V, are above and
    /// below the plane, so levels spread down to them were levels the plane does not have either.
    /// </remarks>
    [Theory]
    [InlineData("c-trap", 500.0)]
    [InlineData("quadrupole-rf", 500.0)]
    [InlineData("multipole-guide", 300.0)]
    [InlineData("paul-trap", 400.0)]
    [InlineData("linear-ion-trap", 257.0)]
    public void TheLinesAreSpreadOverWhatTheElectrodesHold(string template, double volts)
    {
        var scene = ViewportCommand.Execute(Template(template), samplesPerPath: 16);
        var levels = scene.Equipotentials.Select(e => e.PotentialVolts).ToList();

        output.WriteLine($"{scene.LowestPotentialVolts} to {scene.HighestPotentialVolts} V: "
            + string.Join(", ", levels.Select(v => v.ToString("F1"))));

        Assert.Equal(-volts, scene.LowestPotentialVolts!.Value, 9);
        Assert.Equal(volts, scene.HighestPotentialVolts!.Value, 9);
        Assert.Equal(12, levels.Count);

        // Evenly, and near enough to the electrodes that none of the range is left without a line.
        var step = levels[1] - levels[0];

        Assert.All(levels.Zip(levels.Skip(1)), pair => Assert.Equal(step, pair.Second - pair.First, 6));
        Assert.Equal(volts, levels[^1] + step, 6);

        // One scale for the lines and the metal, so one potential row in the legend.
        Assert.Single(ViewportPicture.Scales(scene), row => row.Unit == "V");
    }

    /// <summary>A plane at ground midway between opposite plates has no lines, not the solve's rounding.</summary>
    [Fact]
    public void APlaneAtGroundHasNoLines()
    {
        var scene = ViewportCommand.Execute(New("parallel-plate-gap-3d", "--from-example"), samplesPerPath: 16);

        Assert.Equal((-500.0, 500.0), (scene.LowestPotentialVolts!.Value, scene.HighestPotentialVolts!.Value));
        Assert.Empty(scene.Equipotentials);
        Assert.Empty(Lines(scene, CuttingPlane.Make(scene, "xy", 0.0)));

        // Rounding has both signs, and with it a zero level that means nothing.
        var across = CuttingPlane.Make(scene, "xz", 0.0);
        var rounding = across with
        {
            Surface = across.Surface with { Values = [.. across.Surface.Values.Select((_, k) => k % 2 == 0 ? 1e-12 : -1e-12)] },
        };

        Assert.Empty(CuttingPlane.Equipotentials(rounding, 500.0, 500.0, null));

        // The plane across the gap has the whole field on it.
        Assert.Equal(12, Lines(scene, CuttingPlane.Make(scene, "xz", 0.0)).Count);
    }

    /// <summary>A cutting plane's lines are spread over what that plane has.</summary>
    /// <remarks>The C-trap cut on its middle has 0 to 500 V; cut across, it has both signs.</remarks>
    [Theory]
    [InlineData("xy")]
    [InlineData("xz")]
    public void ACutHasAllItsLines(string plane)
    {
        var scene = ViewportCommand.Execute(Template("c-trap"), samplesPerPath: 16);

        Assert.Equal(12, Lines(scene, CuttingPlane.Make(scene, plane)).Count);
    }

    /// <summary>A plane where the field barely varies is not filled with lines.</summary>
    /// <remarks>
    /// Across the middle of the lens the plane is inside the 500 V tube, where the bore varies by under
    /// a step of the 500; in the gap it has the fall from the tube to ground and every line of it.
    /// </remarks>
    [Fact]
    public void ANearlyUniformPlaneIsNotFilledWithLines()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"), samplesPerPath: 16);
        var middle = CuttingPlane.Make(scene, "yz", 48.0);
        // Outside the round of the solve nothing was solved and the reading is zero.
        var drawn = middle.Surface.Values.Where(v => double.IsFinite(v) && v != 0.0).ToList();

        output.WriteLine($"the middle has {drawn.Min()} to {drawn.Max()} V");

        Assert.True(drawn.Max() - drawn.Min() > 1e-3, "the plane is uniform, so this tests nothing");
        Assert.Empty(Lines(scene, middle));

        var gap = Lines(scene, CuttingPlane.Make(scene, "yz", 33.0)).Count;

        output.WriteLine($"{gap} lines in the gap");
        Assert.InRange(gap, 4, 12);
    }

    /// <summary>An instrument floated to a kilovolt, with no ground in the picture, has all its lines.</summary>
    /// <remarks>
    /// Plates at 1000 and 950 V between mirror edges. Spaced by the potential farthest from ground the
    /// lines were 77 V apart and none fell in the 50 V there are.
    /// </remarks>
    [Fact]
    public void AFloatedInstrumentHasAllItsLines()
    {
        static string Plate(string name, int minX, int maxX, int volts) =>
            $$"""
            { "name": "{{name}}", "shape": "rectangle", "potential": { "value": {{volts}}, "unit": "V" },
              "minX": { "value": {{minX}}, "unit": "mm" }, "maxX": { "value": {{maxX}}, "unit": "mm" },
              "minY": { "value": -11, "unit": "mm" }, "maxY": { "value": 11, "unit": "mm" } }
            """;

        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "floated.json");

        File.WriteAllText(path, $$"""
            { "schemaVersion": "0.33", "name": "floated",
              "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
              "source": { "position": { "value": [5, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                "accelerationPotential": { "value": 10, "unit": "V" } },
              "fields": [{ "type": "solved2d", "solve": {
                "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" },
                "minY": { "value": -10, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
                "cellSize": { "value": 0.5, "unit": "mm" },
                "leftEdge": "neumann", "rightEdge": "neumann", "topEdge": "neumann", "bottomEdge": "neumann",
                "electrodes": [{{Plate("high", -1, 3, 1000)}}, {{Plate("low", 37, 41, 950)}}] } }],
              "detector": { "planePoint": { "value": [30, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
              "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 100, "unit": "us" } } }
            """);

        var scene = ViewportCommand.Execute(path, samplesPerPath: 16);
        var levels = scene.Equipotentials.Select(e => e.PotentialVolts).ToList();

        output.WriteLine($"{scene.LowestPotentialVolts} to {scene.HighestPotentialVolts} V: {string.Join(", ", levels)}");

        Assert.Equal(12, levels.Count);
        Assert.All(levels, v => Assert.InRange(v, 950.0, 1000.0));
        // The scene is a hundredth of a volt wider, read inside a plate, so here they are whole steps.
        Assert.InRange(Lines(scene, CuttingPlane.Make(scene, "xy")).Count, 12, 13);

        // Half way along, the plane is at one potential and has none.
        Assert.Empty(Lines(scene, CuttingPlane.Make(scene, "yz", 20.0)));
    }

    /// <summary>Where the levels go: evenly over the plane's range, and no closer than a thirteenth of the reach.</summary>
    [Fact]
    public void LevelsAreEvenAndNeverFinerThanThePicture()
    {
        double[] Over(double low, double high) => [.. ViewportCommand.LevelValues(low, high, 130.0, null)];

        Assert.Equal(Enumerable.Range(1, 12).Select(n => -130.0 + (20.0 * n)), Over(-130.0, 130.0));
        Assert.Equal(Enumerable.Range(1, 12).Select(n => 10.0 * n), Over(0.0, 130.0));

        // A quarter of it: the whole steps from ground that fall inside, wherever it is.
        Assert.Equal([10.0, 20.0, 30.0], Over(2.0, 34.0));
        Assert.Equal([-10.0, 0.0, 10.0], Over(-15.0, 17.0));
        Assert.Empty(Over(101.0, 109.0));
        Assert.Equal([980.0, 990.0, 1000.0], Over(975.0, 1005.0));

        // A lower group's own lines are drawn on a plane that has nothing else.
        Assert.Equal([-7.5, -5.0, -2.5, 2.5, 5.0, 7.5],
            ViewportCommand.LevelValues(-9.0, 9.0, 1300.0, 1.0).Where(v => v != 0.0));
    }

    /// <summary>What a reading may count for: the bound where there is one, the metal's volts where there is not.</summary>
    /// <remarks>
    /// The TIMS tunnel's RF is an analytic element, so nothing bounds its field, and read in a ring
    /// the sum carries hundreds of volts of it where the ring holds a fraction of one.
    /// </remarks>
    [Fact]
    public void AReadingInMetalCountsForWhatTheMetalHolds()
    {
        var solved = FieldProbe.Open(Template("c-trap"));

        Assert.Equal(500.0, solved.HeldToApplied(new Vec3(0.0, 0.0, 0.0), 0.0, 778.0), 9);
        Assert.Equal(-500.0, solved.HeldToApplied(new Vec3(0.0, 0.0, 0.0), 0.0, -778.0), 9);
        Assert.Equal(123.0, solved.HeldToApplied(new Vec3(0.0, 0.0, 0.0), 0.0, 123.0));

        var tunnel = FieldProbe.Open(Template("tims-analyzer"));
        var box = tunnel.DomainMm()!.Value;
        var (metal, free, most) = (0, 0, 0.0);

        for (var i = 0; i < 60; i++)
        {
            var point = FieldProbe.MillimetersToMeters(
                new Vec3(box.Min.X + ((i + 0.5) * (box.Max.X - box.Min.X) / 60.0), 0.75 * box.Max.Y, 0.0));
            var status = tunnel.SamplePotential(
                in point, 0.0, false, out var reading, out _, out _, out _, out var holds);
            var counts = tunnel.HeldToApplied(in point, 0.0, reading);

            if (status == ProbeStatus.InsideConductor)
            {
                metal++;
                most = Math.Max(most, reading);
                Assert.Equal(holds!.Value, counts);
                Assert.InRange(counts, 0.0, 60.0);
            }
            else if (status == ProbeStatus.Ok)
            {
                free++;
                Assert.Equal(reading, counts);
            }
        }

        output.WriteLine($"{metal} points in a ring, read at up to {most} V, {free} between rings");
        Assert.True(metal > 5 && free > 5 && most > 100.0, "nothing in metal is read far from what it holds, so this tests nothing");
    }

    /// <summary>The vector section's lines, drawn through the command, are over the same range.</summary>
    [Fact]
    public void ASectionsLinesAreSpreadOverWhatTheElectrodesHold()
    {
        var path = Template("quadrupole");
        var spec = new RenderSpec { Equipotentials = 5, Trajectory = false };
        var svg = Path.Combine(_root, "section.svg");

        RenderCommand.Section(path, new ProjectLayout(_root), spec, svg);

        // The rods hold 100 V either way, so the levels are at the sixths between.
        var model = Compiled(path);
        var held = Shapes(SvgWriter.Write(SectionRenderer.Render(model, spec, plan: Clamped(100.0)).Scene));
        var raw = Shapes(SvgWriter.Write(SectionRenderer.Render(model, spec).Scene));

        Assert.NotEqual(raw, held);
        Assert.Equal(held, Shapes(File.ReadAllText(svg)));
    }

    /// <summary>And an animation's, which fixes one range for every frame.</summary>
    [Fact]
    public void AnAnimationsLinesAreSpreadOverWhatTheElectrodesHold()
    {
        var path = Template("quadrupole-rf");
        var model = Compiled(path);

        // Over one cycle of the drive, so the range is its peak either way.
        var period = 1.0 / model.Fields.Select(f => f.Solve).First(s => s is not null)!.Drives[0].FrequencyHz;
        var spec = new RenderSpec
        {
            Equipotentials = 5,
            Animation = new AnimationDocument
            {
                FramesPerSecond = 8,
                Phases = [new AnimationPhaseDocument
                {
                    Label = "cycle",
                    Until = new QuantityValue(period * 1e6, "us"),
                    Rate = new QuantityValue(period * 1e6, "us/s"),
                }],
            },
        };

        var folder = Path.Combine(_root, "film");

        RenderCommand.Animation(path, new ProjectLayout(_root), spec, folder);

        var animation = spec.Animation.Compile();
        var held = AnimationRenderer.Render(model, spec, animation, built: () => Clamped(500.0));
        var raw = AnimationRenderer.Render(model, spec, animation);

        Assert.NotEqual(Shapes(SvgWriter.Write(raw[0].Figure.Scene)), Shapes(SvgWriter.Write(held[0].Figure.Scene)));
        Assert.Equal(
            Shapes(SvgWriter.Write(held[0].Figure.Scene)),
            Shapes(File.ReadAllText(Path.Combine(folder, "frame-00000.svg"))));
    }

    private static SectionRenderer.FramePlan Clamped(double volts) => new()
    {
        Reading = (in Vec3 _, double _, double reading) => Math.Clamp(reading, -volts, volts),
    };

    /// <summary>The geometry of every path in a figure, without the text that says where it came from.</summary>
    private static string Shapes(string svg) =>
        string.Join("\n", Regex.Matches(svg, " d=\"[^\"]*\"").Select(m => m.Value));

    /// <summary>The distinct colors of a cut's lines: one a level.</summary>
    private static HashSet<(double, double, double)> Lines(ViewportOutcome scene, ViewportCut cut) =>
        [.. ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "field").Lines.Select(l => (l.R, l.G, l.B))];

    private static CompiledModel Compiled(string path) =>
        ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path)).Model!;

    private string Template(string name)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, DeviceTemplates.Read(name));
        return path;
    }

    private string New(string name, string from)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, name + ".json");
        Assert.Equal(0, Program.Main(["new", path, from, name]));
        return path;
    }
}
