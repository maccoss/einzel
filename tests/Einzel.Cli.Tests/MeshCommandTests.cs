using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Project;
using Einzel.Core.Errors;
using Einzel.Core.Results;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// How far each figure moves at half the cell size: both columns are what a run of that model gives, and the model is left as it was.
/// </summary>
public sealed class MeshCommandTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-mesh", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string New(string kind, string name, Action<JsonNode>? edit = null)
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", $"{name}.json");
        File.Delete(path);
        ProjectCommands.New(path, kind, name, dryRun: false);

        if (edit is not null)
        {
            var document = JsonNode.Parse(File.ReadAllText(path), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!;
            edit(document);
            File.WriteAllText(path, document.ToJsonString());
        }

        return path;
    }

    // A thermal packet, so the lens has figures of a cloud as well as of its one ion.
    private static void Warm(JsonNode model) =>
        model["source"]!["cloud"] = JsonNode.Parse("""{ "ions": 40, "seed": 7, "transverseSpread": { "value": 0.2, "unit": "mm" }, "temperature": { "value": 300, "unit": "K" } }""");

    private string Halved(string path)
    {
        var text = File.ReadAllText(path);
        var cell = Regex.Matches(text, @"""cellSize"":\s*\{\s*""value"":\s*0\.5,");
        Assert.Single(cell);

        var finer = Path.Combine(_root, "models", "finer.json");
        File.WriteAllText(finer, text.Replace(cell[0].Value, "\"cellSize\": { \"value\": 0.25,", StringComparison.Ordinal));

        return finer;
    }

    private static RunOutcome Ran(string path) => RunCommand.Execute(path, ProjectLayout.Of(path)!, false, DateTimeOffset.UnixEpoch).Run!;

    private static long NodesOf(string path) => SolveCommand.Execute(path).Elements[0].Nodes.Aggregate(1L, (all, along) => all * along);

    private static Dictionary<(string?, string), FigureEnvelope> Run(string path)
    {
        var outcome = ResultsCommand.Execute(path);

        return outcome.Classes.Select(c => (Ion: (string?)null, Class: c)).Concat(outcome.Ions.SelectMany(i => i.Classes.Select(c => (Ion: (string?)i.Name, Class: c))))
            .SelectMany(c => c.Class.Figures.Where(f => f.Measured is not null).Select(f => ((c.Ion, f.Name), f.Measured!)))
            .ToDictionary(f => f.Item1, f => f.Item2);
    }

    /// <summary>Every figure is what a run gives, on the model's mesh with the interval the run gives it, and on the finer one.</summary>
    [Fact]
    public void BothColumnsAreWhatARunGives()
    {
        var path = New("example", "einzel-lens", Warm);
        var before = File.ReadAllText(path);
        var files = Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Count();
        var doing = new List<string>();

        var found = MeshCommand.Execute(path, doing.Add);

        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(files, Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Count());

        var (own, finer) = (Run(path), Run(Halved(path)));

        foreach (var figure in found.Figures)
        {
            output.WriteLine($"{figure.Name} {figure.AsGiven?.Value:G8} {figure.Finer?.Value:G8} {MeshCommand.Move(figure)} {figure.Beyond}");
        }

        Assert.Equal(own.Keys.Union(finer.Keys).Order(), found.Figures.Select(f => (f.Ion, f.Name)).Order());
        Assert.Contains(found.Figures, f => f.Name == "flightTime");
        Assert.Contains(found.Figures, f => f.Name == "arrivalSpread");

        foreach (var figure in found.Figures)
        {
            var was = own[(null, figure.Name)];

            Assert.Equal((was.Value, was.Lower, was.Upper), (figure.AsGiven!.Value, figure.AsGiven.Lower, figure.AsGiven.Upper));
            Assert.Equal(finer[(null, figure.Name)].Value, figure.Finer!.Value);
            Assert.Equal(figure.Finer.Value - was.Value, figure.Moved);
            Assert.DoesNotContain(figure.AsGiven.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
        }

        var mesh = Assert.Single(found.Meshes);
        Assert.Equal(0.5, mesh.CellMm, 12);
        Assert.Equal((mesh.Nodes, mesh.FinerNodes), (NodesOf(path), NodesOf(Path.Combine(_root, "models", "finer.json"))));
        Assert.Contains(doing, line => line.Contains(mesh.FinerNodes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.DoesNotContain(found.Warnings, w => w.Code == MeshCommand.CollisionsDifferCode);
        Assert.DoesNotContain(found.Warnings.Concat(found.FinerWarnings), w => w.Code == MeshUncertainty.NotInIntervalCode);
        Assert.Empty(found.FinerWarnings.Select(w => (w.Code, w.Severity)).Intersect(found.Warnings.Select(w => (w.Code, w.Severity))));
    }

    /// <summary>Two kinds of ion each have their own, pushing on each other or not, and it is what a run gives them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachKindOfIonHasItsOwn(bool pushing)
    {
        var path = New("example", "einzel-lens", Warm);
        File.WriteAllText(path, IonCommand.Add(path, 600, name: "heavy").Text);

        if (pushing)
        {
            File.WriteAllText(path, OutlineCommand.With(path, "transport/spaceCharge", "direct"));
        }

        var found = MeshCommand.Execute(path);
        var own = Run(path);

        Assert.Equal(2, found.Figures.Select(f => f.Ion).Distinct().Count());
        Assert.All(found.Figures.Where(f => f.AsGiven is not null), f => Assert.Equal(own[(f.Ion, f.Name)].Value, f.AsGiven!.Value));
        Assert.Contains("of heavy", MeshCommand.Say(found), StringComparison.Ordinal);
    }

    /// <summary>A field that is a formula has no mesh, and a density has a grid of its own: each is refused with what to do.</summary>
    [Theory]
    [InlineData("example", "uniform-field-turnaround", "no mesh to check")]
    [InlineData("template", "tims-analyzer", "a density has a grid of its own")]
    public void WhatHasNoMeshToCheckIsRefused(string kind, string name, string says)
    {
        var refused = Assert.Throws<EinzelException>(() => MeshCommand.Execute(New(kind, name)));

        Assert.Contains(says, refused.Errors[0].Constraint, StringComparison.Ordinal);
        Assert.NotEmpty(refused.Errors[0].Suggestion!);
    }

    /// <summary>A stop is heard before the second mesh is solved.</summary>
    [Fact]
    public void AStopIsHeardBeforeTheFinerMeshIsSolved()
    {
        using var stop = new CancellationTokenSource();
        var doing = new List<string>();

        Assert.Throws<OperationCanceledException>(() => MeshCommand.Execute(
            New("example", "einzel-lens"),
            line =>
            {
                doing.Add(line);

                if (line.Contains("working", StringComparison.Ordinal))
                {
                    stop.Cancel();
                }
            },
            stop.Token));

        Assert.Equal(2, doing.Count);
    }

    private static FigureEnvelope At(double value, double give) => new(value, "us", value - give, value + give, 0.68, "ensemble", []);

    /// <summary>A figure is said to move where it leaves its interval, and by a share or by how many times.</summary>
    [Theory]
    [InlineData(100.0, 1.0, 100.5, false, "0.5 % more")]
    [InlineData(100.0, 1.0, 98.0, true, "2 % less")]
    [InlineData(100.0, 1.0, 102.0, true, "2 % more")]
    [InlineData(-100.0, 1.0, -102.0, true, "2 % less")]
    [InlineData(1.0, 0.1, 64.0, true, "64 times what it was")]
    [InlineData(1.0, 0.1, 1.0, false, "does not move")]
    [InlineData(1.0, 1e-14, 1.0 + 1e-10, false, "does not move")]
    [InlineData(1.0, 1e-14, 1.0 + 1e-6, true, "0.0001 % more")]
    [InlineData(0.0, 0.0, 0.0, false, "does not move")]
    [InlineData(0.0, 0.1, 1.0, true, "was nothing on the model's own mesh")]
    public void AMoveIsSaidInWords(double was, double give, double now, bool beyond, string says)
    {
        var figure = new MeshFigure("flightTime", null, At(was, give), At(now, give));

        Assert.Equal(beyond, figure.Beyond);
        Assert.Equal(says, MeshCommand.Move(figure));

        var said = MeshCommand.Say(new MeshOutcome("m", [new CheckedMesh(0, 1.0, 1000, 4000)], [figure], []));

        Assert.StartsWith("At half the cell size (4,000 nodes, not 1,000), ", said, StringComparison.Ordinal);
        Assert.Contains(beyond ? $"1 of 1 figures moves by more than the uncertainty given with it: flight time ({says})" : "no figure moves by more", said, StringComparison.Ordinal);
    }

    /// <summary>Those that moved are named, and those that did not are not.</summary>
    [Fact]
    public void ThoseThatMovedAreNamed()
    {
        var said = MeshCommand.Say(new MeshOutcome("m", [], [
            new MeshFigure("flightTime", null, At(1.0, 0.1), At(2.0, 0.1)),
            new MeshFigure("spotSize", null, At(1.0, 0.1), At(1.0, 0.1)),
            new MeshFigure("arrivalSpread", "heavy", At(1.0, 0.1), At(0.5, 0.1)),
        ], []));

        Assert.Contains("2 of 3 figures move by more than the uncertainty given with them: flight time (2 times what it was), arrival spread of heavy (50 % less). Make", said, StringComparison.Ordinal);
        Assert.Contains("gives no figure", MeshCommand.Say(new MeshOutcome("m", [], [], [])), StringComparison.Ordinal);
    }

    /// <summary>A figure one of the two meshes has no value of is said to be so, and counts as having moved.</summary>
    [Fact]
    public void AFigureOnOneMeshAloneIsSaidToBe()
    {
        var gone = new MeshFigure("flightTime", null, At(1.0, 0.1), null);
        var come = new MeshFigure("flightTime", null, null, At(1.0, 0.1));

        Assert.True(gone.Beyond && come.Beyond);
        Assert.Null(gone.Moved);
        Assert.Equal("no value on the finer mesh", MeshCommand.Move(gone));
        Assert.Equal("a value only on the finer mesh", MeshCommand.Move(come));
    }

    /// <summary>What a mesh found of itself is said of that mesh: the tube's face just misses a line that only the finer one has.</summary>
    [Fact]
    public void WhatOnlyTheFinerMeshFoundIsSaidOfIt()
    {
        // 20 mm across in 128 intervals, of which the 51st is on no line of the 64 the model's own has.
        var path = New("example", "einzel-lens", model => model["fields"]![0]!["solve"]!["electrodes"]![1]!["maxY"]!["value"] = (51 * 20.0 / 128) - 5e-5);
        var found = MeshCommand.Execute(path);

        Assert.DoesNotContain(found.Warnings, w => w.Code == "mesh.face-beside-node-plane");
        Assert.Single(found.FinerWarnings, w => w.Code == "mesh.face-beside-node-plane");

        // And one both have is said once, of the model's own.
        var both = MeshCommand.Execute(New("example", "einzel-lens", model => model["fields"]![0]!["solve"]!["electrodes"]![1]!["maxY"]!["value"] = 20));
        Assert.Contains(both.Warnings, w => w.Code == "mesh.node-on-shared-face");
        Assert.DoesNotContain(both.FinerWarnings, w => w.Code == "mesh.node-on-shared-face");
    }

    /// <summary>A finding the finer mesh has of a second electrode is said, though the model's own has one like it of the first.</summary>
    [Fact]
    public void AFindingOfAnotherElectrodeIsNotTheSameOne()
    {
        // The first tube's face misses a line by little of the cell there is and by more than that of half of it; the second's misses one that only the finer mesh has.
        var path = New("example", "einzel-lens", model =>
        {
            var tubes = model["fields"]![0]!["solve"]!["electrodes"]!;
            tubes[0]!["maxY"]!["value"] = (26 * 20.0 / 64) - 2e-4;
            tubes[1]!["maxY"]!["value"] = (51 * 20.0 / 128) - 5e-5;
        });
        var found = MeshCommand.Execute(path);
        string Name(int i) => JsonNode.Parse(File.ReadAllText(path))!["fields"]![0]!["solve"]!["electrodes"]![i]!["name"]!.GetValue<string>();

        output.WriteLine(string.Join("\n", found.Warnings.Concat(found.FinerWarnings).Where(w => w.Code == "mesh.face-beside-node-plane").Select(w => w.Message[..160])));
        Assert.Contains(found.Warnings, w => w.Code == "mesh.face-beside-node-plane" && w.Message.Contains($"'{Name(0)}'", StringComparison.Ordinal));
        Assert.Contains(found.FinerWarnings, w => w.Code == "mesh.face-beside-node-plane" && w.Message.Contains($"'{Name(1)}'", StringComparison.Ordinal));
    }

    /// <summary>In a gas the two flights meet other molecules, and that is said.</summary>
    [Fact]
    public void InAGasTheCollisionsAreSaidToDiffer()
    {
        var path = New("example", "einzel-lens", model =>
        {
            Warm(model);
            model["transport"]!["gas"] = JsonNode.Parse("""{ "model": "hardSphere", "pressure": { "value": 1e-4, "unit": "mbar" }, "mass": { "value": 28, "unit": "Da" }, "crossSection": { "value": 200, "unit": "Å^2" } }""");
        });

        Assert.Single(MeshCommand.Execute(path).Warnings, w => w.Code == MeshCommand.CollisionsDifferCode && w.Severity == WarningSeverity.Qualified);
    }

    /// <summary>In a gas a figure of one ion is not judged: its interval counts none of the collisions, and those are others on the finer mesh.</summary>
    [Fact]
    public void InAGasAFigureOfOneIonIsNotJudged()
    {
        var path = New("example", "einzel-lens", model =>
        {
            Warm(model);
            model["transport"]!["gas"] = JsonNode.Parse("""{ "model": "hardSphere", "pressure": { "value": 1e-3, "unit": "mbar" }, "mass": { "value": 28, "unit": "Da" }, "crossSection": { "value": 200, "unit": "Å^2" } }""");
        });

        var found = MeshCommand.Execute(path);
        var time = found.Figures.Single(f => f.Name == "flightTime");
        var through = found.Figures.Single(f => f.Name == "transmission");

        output.WriteLine(MeshCommand.Say(found));
        Assert.Equal((true, false), (time.OneHistory, through.OneHistory));
        Assert.False(time.Beyond);

        // What a run says of the ion, of its packet and of the gas, which no one figure carries (GRD-2).
        var run = Ran(path);
        var said = found.Warnings.Select(w => w.Code).ToHashSet();
        Assert.Contains("collisions.single-ion-interval", said);
        Assert.Empty(run.FlightTime!.Warnings.Select(w => w.Code).Where(c => c.StartsWith("regime.", StringComparison.Ordinal)).Except(said));

        var moved = new MeshFigure("flightTime", null, At(1.0, 1e-6), At(2.0, 1e-6)) { OneHistory = true };
        Assert.False(moved.Beyond);
        Assert.Equal("2 times what it was, the mesh and the collisions together", MeshCommand.Move(moved));
        Assert.Contains(
            "Flight time is of one ion, which meets other molecules on the finer mesh",
            MeshCommand.Say(new MeshOutcome("m", [], [moved], [])), StringComparison.Ordinal);
    }

    /// <summary>What the packet's own charge would do is said, and what a resolving power of a few ions is worth, as a run says them.</summary>
    [Fact]
    public void WhatARunSaysOfThePacketIsSaid()
    {
        var path = New("example", "einzel-lens", model =>
        {
            Warm(model);
            model["source"]!["cloud"]!["population"] = 1_000_000;
        });

        var found = MeshCommand.Execute(path).Warnings.Select(w => w.Code).ToHashSet();
        var ran = Ran(path).Ensemble!;
        var run = ran.Transmission.Warnings.Concat(ran.ResolvingPower?.Warnings ?? []).Select(w => w.Code).Where(c => c != MeshUncertainty.NotInIntervalCode).ToHashSet();

        output.WriteLine(string.Join(", ", run));
        Assert.Contains("spacecharge.ignored", run);
        Assert.Contains("ENSEMBLE_SMALL", run);
        Assert.Empty(run.Except(found));
    }

    /// <summary>A place along the flight that is nothing but rounding has not moved, and a frequency is as near as its record is long.</summary>
    [Fact]
    public void RoundingIsNoMove()
    {
        var crossing = new MeshFigure("axisCrossing", null, At(1e-14, 1e-16), At(3e-14, 1e-16));

        Assert.True(crossing.Beyond);
        Assert.False((crossing with { Scale = 100.0 }).Beyond);
        Assert.Equal("does not move", MeshCommand.Move(crossing with { Scale = 100.0 }));
        Assert.Equal("moves by less than it can be read to", MeshCommand.Move(new MeshFigure("secularFrequencyX", null, At(5.0, 1.0), At(5.0, 1.0))));

        // From the model: the lens is some way from source to detector, and a plateau is a share.
        var found = MeshCommand.Execute(New("example", "einzel-lens")).Figures;
        Assert.InRange(found.Single(f => f.Name == "axisCrossing").Scale, 10.0, 1000.0);
        Assert.Equal((1.0, 0.0), (found.Single(f => f.Name == "energyPlateau").Scale, found.Single(f => f.Name == "flightTime").Scale));
    }

    /// <summary>The two emittances of a packet are one thing in two units, near enough, so they move alike and one is not said to stay while the other moves.</summary>
    [Fact]
    public void ANormalizedEmittanceMovesAsTheOtherDoes()
    {
        var path = New("example", "einzel-lens");
        File.WriteAllText(path, ModelSettings.With(ModelSettings.With(File.ReadAllText(path), "source/cloud/ions", "60"), "source/cloud/transverseSpread", "0.3"));

        var figures = MeshCommand.Execute(path).Figures;
        var (plain, normal) = (figures.Single(f => f.Name == "emittance"), figures.Single(f => f.Name == "normalizedEmittance"));
        output.WriteLine($"{plain.RelativeMove:G4} and {normal.RelativeMove:G4}");

        Assert.False(plain.Stays);
        Assert.False(normal.Stays);
        Assert.Equal(1.0, normal.RelativeMove!.Value / plain.RelativeMove!.Value, 0.01);
    }

    /// <summary>A mesh whose finer one is too large is refused before anything is solved, at the cell size, with one that can be checked.</summary>
    [Fact]
    public void AMeshWithNoFinerOneIsRefusedFirst()
    {
        var doing = new List<string>();
        string Cell(double mm) => New("example", "einzel-lens", model => model["fields"]![0]!["solve"]!["cellSize"]!["value"] = mm);

        var refused = Assert.Throws<EinzelException>(() => MeshCommand.Execute(Cell(0.015), doing.Add)).Error;

        output.WriteLine(refused.Constraint);
        output.WriteLine(refused.Suggestion);
        Assert.Empty(doing);
        Assert.StartsWith("this checks a mesh against one of half its cell size", refused.Constraint, StringComparison.Ordinal);
        Assert.Equal(("/fields/0/solve/cellSize", ErrorCodes.GridTooLarge), (refused.Path, refused.Code));

        // The size it names has a finer mesh that fits, and one rather smaller has not.
        var least = double.Parse(Regex.Match(refused.Suggestion!, "cell size of ([0-9.E+-]+) mm").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(least, 0.0151, 0.03);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => MeshCommand.Execute(Cell(least), null, stop.Token));
        Assert.Throws<EinzelException>(() => MeshCommand.Execute(Cell(least * 0.95), null, stop.Token));
    }

    /// <summary>What only a figure knows of itself comes with it, and so does what only the field knows where no figure carries it.</summary>
    [Fact]
    public void WhatAFigureAndTheFieldKnowOfThemselvesIsSaid()
    {
        Assert.Contains(MeshCommand.Execute(New("template", "linear-ion-trap")).Warnings, w => w.Code == "spectrum.short-record");

        // Two kinds flown together are read off their packets, and the field's own findings are on none of their figures.
        var path = New("example", "einzel-lens", model =>
        {
            Warm(model);
            model["fields"]![0]!["solve"]!["electrodes"]![1]!["maxY"]!["value"] = 20;
        });
        File.WriteAllText(path, IonCommand.Add(path, 600, name: "heavy").Text);
        File.WriteAllText(path, OutlineCommand.With(path, "transport/spaceCharge", "direct"));

        Assert.Contains(MeshCommand.Execute(path).Warnings, w => w.Code == "mesh.node-on-shared-face");
    }
}
