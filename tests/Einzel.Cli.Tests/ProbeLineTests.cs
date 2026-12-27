using Einzel.Commands;
using Einzel.Core.Geometry;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The field along a line, as a graph: <c>einzel probe --out</c> and the window's Line tab.</summary>
public sealed class ProbeLineTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-probe-line", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>In a uniform field the potential is minus E times x, against x where the line runs along it and against distance where it does not.</summary>
    [Fact]
    public void AUniformFieldIsAStraightLine()
    {
        var scene = ViewportCommand.Execute(Uniform());

        var along = ProbeLine.Graph(ProbeLine.Along(scene, new ProbeRequest(new Vec3(30, 1, 0), new Vec3(10, 1, 0), 5))!);
        Assert.Equal(("x", "mm"), (along.X.Label, along.X.Unit));
        Assert.Equal([30.0, 25.0, 20.0, 15.0, 10.0], along.Series[0].X);
        Assert.All(along.Series[0].X.Zip(along.Series[0].Y), p => Assert.Equal(-2.0 * p.First, p.Second!.Value, 9));
        Assert.Equal("Potential along x at y 1, z 0 mm", along.Title);
        Assert.NotNull(along.ModelHash);

        var across = ProbeLine.Graph(ProbeLine.Along(scene, new ProbeRequest(new Vec3(1, 0, 0), new Vec3(4, 4, 0), 3))!, ProbeLine.Field);
        Assert.Equal("Distance along the line", across.X.Label);
        Assert.Equal([0.0, 2.5, 5.0], across.Series[0].X.Select(x => Math.Round(x, 9)));
        Assert.All(across.Series[0].Y, y => Assert.Equal(2.0, y!.Value, 9));
        Assert.Equal("V/mm", across.Y.Unit);
    }

    /// <summary>Between a quadrupole's rods the field grows as twice the voltage over the radius squared, and in a rod nothing is drawn.</summary>
    [Fact]
    public void InsideMetalIsAGap()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole-rf"));
        var (from, to) = ProbeLine.Across(scene, "y")!.Value;
        var read = ProbeLine.Along(scene, new ProbeRequest(from, to, 401))!;
        var plot = ProbeLine.Graph(read, ProbeLine.Field);
        var points = plot.Series[0].X.Zip(plot.Series[0].Y).ToList();

        output.WriteLine($"{plot.Title}: {string.Join("; ", plot.Notes)}");

        Assert.Contains(points, p => p.Second is null);
        Assert.All(read.Samples.Zip(points), p => Assert.Equal(p.First.Status == ProbeStatus.Ok, p.Second.Second is not null));
        Assert.Contains(plot.Notes, n => n.Contains("rodYPlus", StringComparison.Ordinal) && n.Contains("rodYMinus", StringComparison.Ordinal));
        Assert.Contains(plot.Notes, n => n.Contains("changes with time", StringComparison.Ordinal));
        Assert.DoesNotContain(plot.Warnings, w => w.Code == "probe.inside-conductor");
        Assert.Contains(plot.Warnings, w => w.Code == "probe.field-at-instant");

        // 500 V on rods 4 mm away: 2 x 500 / 16 volts a square millimeter, to what round rods in a housing give of it.
        var middle = points.Single(p => Math.Abs(p.First - points.MinBy(q => Math.Abs(q.First - 2.0)).First) < 1e-12);
        Assert.InRange(middle.Second!.Value / (62.5 * middle.First), 0.95, 1.05);
    }

    /// <summary>The line offered goes through where the ions start, right across every shipped instrument and no further than was asked.</summary>
    [Fact]
    public void ALineIsOfferedAcrossEveryInstrument()
    {
        foreach (var name in new[] { "einzel-lens", "quadrupole-rf", "ion-funnel", "paul-trap", "planar-mirror-pair", "kingdon-trap", "rectilinear-trap" })
        {
            var scene = ViewportCommand.Execute(Template(name));
            var start = ModelSource(scene);

            foreach (var axis in new[] { null, "x", "y", "z" })
            {
                var (from, to) = ProbeLine.Across(scene, axis)!.Value;
                var plot = ProbeLine.Graph(ProbeLine.Along(scene, new ProbeRequest(from, to, 201))!);
                output.WriteLine($"{name} {axis ?? "ions"}: {from} to {to}, {plot.Series[0].Y.Count(y => y is not null)} of 201");

                Assert.NotEqual(from, to);
                Assert.DoesNotContain(new[] { from.X, from.Y, from.Z, to.X, to.Y, to.Z }, v => v == 0.0 && double.IsNegative(v));
                Assert.Contains(plot.Series[0].Y, y => y is not null);

                // On the line: what is left of the start once the part along it is taken away is nothing.
                var way = to - from;
                var off = start - from - (way * (Vec3.Dot(start - from, way) / Vec3.Dot(way, way)));
                Assert.True(Math.Sqrt(Vec3.Dot(off, off)) < 1e-3, $"{name} {axis}: {off}");
                Assert.InRange(Vec3.Dot(start - from, way) / Vec3.Dot(way, way), -1e-9, 1.0 + 1e-9);
            }
        }
    }

    /// <summary>The lens's own line runs the length of its tubes, from one round number to another.</summary>
    [Fact]
    public void TheLineIsAsLongAsTheInstrument()
    {
        var (from, to) = ProbeLine.Across(ViewportCommand.Execute(Template("einzel-lens")))!.Value;

        output.WriteLine($"{from} to {to}");
        Assert.Equal((0.0, 1.0, 0.0), (from.X, from.Y, from.Z));
        Assert.Equal((166.0, 1.0, 0.0), (to.X, to.Y, to.Z));
    }

    /// <summary>A round number just past what was solved is not where the line ends: the one before it is.</summary>
    [Fact]
    public void ALineDoesNotEndOutsideWhatWasSolved()
    {
        var model = Template("einzel-lens");
        Assert.Equal(0, Program.Main(["outline", model, "--set", "driftLength=100.06"]));

        var scene = ViewportCommand.Execute(model);
        var (from, to) = ProbeLine.Across(scene)!.Value;

        Assert.Equal((0.0, 166.0), (from.X, to.X));
        Assert.Equal(ProbeStatus.Ok, ProbeLine.Along(scene, new ProbeRequest(from, to, 5))!.Samples[^1].Status);
    }

    /// <summary>Three conductors on a line are named, and more are named in part and counted.</summary>
    [Fact]
    public void AStackOfRingsIsCountedAndNotListed()
    {
        var scene = ViewportCommand.Execute(Template("ion-funnel"));
        var plot = ProbeLine.Graph(ProbeLine.Along(scene, new ProbeRequest(new Vec3(1.0, 13.0, 0.0), new Vec3(40.0, 13.0, 0.0), 400))!);

        output.WriteLine(string.Join("; ", plot.Notes));
        Assert.Contains(plot.Notes, n => n.Contains("the line goes through ring-", StringComparison.Ordinal) && n.Contains(" more, where nothing is drawn", StringComparison.Ordinal));
    }

    /// <summary>The command writes the graph beside its table, says where, and draws what the scene's own field gives.</summary>
    [Fact]
    public void TheCommandDrawsTheLine()
    {
        var model = Template("einzel-lens");
        var figure = Path.Combine(_root, "axis.svg");

        Assert.Equal(0, Program.Main(["probe", model, "--line-mm", "0,0,0", "--to-mm", "160,0,0", "--out", figure, "--dry-run"]));
        Assert.False(File.Exists(figure));
        Assert.Equal(0, Program.Main(["probe", model, "--line-mm", "0,0,0", "--to-mm", "160,0,0", "--out", figure]));

        var drawn = File.ReadAllText(figure);
        Assert.Contains("Potential along x at y 0, z 0 mm", drawn, StringComparison.Ordinal);

        Assert.Equal(0, Program.Main(["probe", model, "--line-mm", "0,0,0", "--to-mm", "160,0,0", "--out", figure, "--of", "field"]));
        Assert.Contains("Field strength along x", File.ReadAllText(figure), StringComparison.Ordinal);

        // A point has no graph, a choice with nothing to draw is a slip, and the model is not written over.
        Assert.Equal(1, Program.Main(["probe", model, "--at-mm", "0,0,0", "--out", figure]));
        Assert.Equal(1, Program.Main(["probe", model, "--line-mm", "0,0,0", "--to-mm", "160,0,0", "--of", "field"]));
        Assert.Equal(1, Program.Main(["probe", model, "--line-mm", "0,0,0", "--to-mm", "160,0,0", "--out", figure, "--of", "strength"]));

        var before = File.ReadAllText(model);
        Assert.NotEqual(0, Program.Main(["probe", model, "--line-mm", "0,0,0", "--to-mm", "160,0,0", "--out", model]));
        Assert.Equal(before, File.ReadAllText(model));

        var scene = ProbeLine.Along(ViewportCommand.Execute(model), new ProbeRequest(new Vec3(0, 0, 0), new Vec3(160, 0, 0), 21))!;
        var file = ProbeCommand.Execute(model, new ProbeRequest(new Vec3(0, 0, 0), new Vec3(160, 0, 0), 21));
        Assert.Equal(file.Samples.Select(s => s.PotentialV), scene.Samples.Select(s => s.PotentialV));
    }

    private static Vec3 ModelSource(ViewportOutcome scene) => ProbeCommandModel(scene.ModelPath).SourcePosition * 1e3;

    private static Core.Model.CompiledModel ProbeCommandModel(string path) => FieldProbe.Open(path).Model;

    private string Template(string name) => Write(name, Library.DeviceTemplates.Read(name));

    private string Uniform() => Write("uniform", """
        {
          "schemaVersion": "0.33",
          "name": "uniform",
          "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0, 0, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 10, "unit": "V" }
          },
          "fields": [ { "type": "uniform", "field": { "value": [2000, 0, 0], "unit": "V/m" } } ],
          "detector": { "planePoint": { "value": [50, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "maximumFlightTime": { "value": 100, "unit": "us" } }
        }
        """);

    private string Write(string name, string text)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, text);

        return path;
    }

    /// <summary>A place the field has no value is a gap said to be that, and not to be outside what was solved.</summary>
    [Fact]
    public void WhereTheFieldHasNoValueIsSaid()
    {
        // The quadro-logarithmic field has none on its own axis.
        var scene = ViewportCommand.Execute(Write("orbital", ExampleModels.Read("orbital-trap-frequency")));
        var plot = ProbeLine.Graph(ProbeLine.Along(scene, new ProbeRequest(new Vec3(0.0, -3.0, 0.0), new Vec3(0.0, 3.0, 0.0), 7))!);

        Assert.Null(plot.Series[0].Y[3]);
        Assert.Contains("nothing is drawn where the field has no value", plot.Notes);
        Assert.DoesNotContain(plot.Notes, n => n.Contains("outside what was solved", StringComparison.Ordinal));
        Assert.Contains(plot.Warnings, w => w.Code == "probe.refused");
    }
}
