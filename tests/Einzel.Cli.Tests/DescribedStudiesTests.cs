using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>A search for an edge, a tolerance sweep and a search over several settings, each described on one command line.</summary>
public sealed class DescribedStudiesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-described-studies", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // The reflectron a new project comes with: 50 mm deep, 4 kV on the cap, and a field with a closed form.
    private string Model()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        return Path.Combine(_root, "models", "reflectron.json");
    }

    private static T Stored<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), CommandJson.Options)!;

    private string Result(string name) => Path.Combine(_root, "results", name);

    private string Study(string name) => Path.Combine(_root, "studies", name);

    /// <summary>
    /// The depth at which a flight takes a given time is found from the time in microseconds, the unit it is read in, and
    /// the study written finds it again.
    /// </summary>
    [Fact]
    public void AnEdgeIsFoundInTheFiguresOwnUnit()
    {
        var model = Model();
        var at = StudyCommand.Scan(model, new ScanRequest("turningDepth", 45.0, 75.0, "flightTime", 4), new ProjectLayout(_root)).Points[2];
        string[] line = ["boundary", model, "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", "--threshold", $"{at.FigureOfMerit:R}"];

        Assert.Equal(0, Program.Main([.. line, "--dry-run"]));
        Assert.False(File.Exists(Study("reflectron-edge-turningDepth-flightTime.json")));

        Assert.Equal(0, Program.Main(line));

        var stored = Result("reflectron-edge-turningDepth-flightTime.boundary.json");
        var edge = Stored<BoundaryOutcome>(stored);
        Assert.Equal(at.Value, edge.Boundary!.Value, 0.06);
        Assert.InRange(at.Value, edge.Boundary.Uncertainty.Lower - 1e-9, edge.Boundary.Uncertainty.Upper + 1e-9);
        Assert.Equal((45.0, 75.0, edge.Evaluations), (edge.From, edge.To, edge.Tried.Count));

        // The times tried are in the figure's unit too, as the value they are drawn against is.
        Assert.All(edge.Tried, t => Assert.InRange(t.FigureOfMerit!.Value, 9.0, 14.0));

        var before = File.ReadAllText(stored);
        File.Delete(stored);
        Assert.Equal(0, Program.Main(["boundary", Study("reflectron-edge-turningDepth-flightTime.json")]));
        Assert.Equal(before, File.ReadAllText(stored));
        Assert.Equal(0, Program.Main(["verify", _root]));

        var plot = PlotCommand.Read(stored);
        Assert.Equal((at.FigureOfMerit, edge.Boundary.Value), (plot.Reference!.Value, plot.Upright!.Value));
        Assert.Equal(plot.Series[0].X.Order(), plot.Series[0].X);
        Assert.Contains(PlotCommand.ScansOf(model, new ProjectLayout(_root)), p => p == stored);
    }

    /// <summary>A value the figure does not cross is refused with what each end gave, in its own unit.</summary>
    [Fact]
    public void AnEdgeThatIsNotThereSaysWhatIs()
    {
        var refused = Assert.Throws<EinzelException>(() => StudyCommand.Boundary(
            Model(), new BoundaryRequest("turningDepth", 45.0, 75.0, "flightTime", 100.0), new ProjectLayout(_root))).Error;

        Assert.Contains("does not cross 100 us", refused.Constraint, StringComparison.Ordinal);
        Assert.Contains("us at 45 mm", refused.Constraint, StringComparison.Ordinal);
        Assert.False(File.Exists(Study("reflectron-edge-turningDepth-flightTime.json")));
    }

    /// <summary>
    /// Instruments built within a tolerance spread as a closed form says, each inside it, and the study written builds the
    /// same ones.
    /// </summary>
    [Fact]
    public void TolerancesSpreadAFlightTime()
    {
        var model = Model();
        string[] line = ["sweep", model, "--tolerance", "turningDepth=0.5", "--tolerance", "capPotential=0.02", "--figure", "flightTime", "--draws", "30", "--seed", "4"];

        Assert.Equal(0, Program.Main([.. line, "--dry-run"]));
        Assert.False(File.Exists(Study("reflectron-tolerances-flightTime.json")));
        Assert.Equal(0, Program.Main(line));

        var stored = Result("reflectron-tolerances-flightTime.sweep.json");
        var sweep = Stored<SweepOutcome>(stored);

        Assert.Equal((30, 30, 30), (sweep.Draws, sweep.Succeeded, sweep.Drawn.Count));
        Assert.All(sweep.Drawn, d => Assert.InRange(d.At["turningDepth"], 49.5, 50.5));
        Assert.All(sweep.Drawn, d => Assert.InRange(d.At["capPotential"], 3.98, 4.02));
        Assert.True(sweep.Drawn.Select(d => d.At["turningDepth"]).Distinct().Count() == 30);

        // The first is the wider: a hundredth of the depth against a two hundredth of the voltage.
        Assert.Equal(["turningDepth", "capPotential"], sweep.Sensitivity.Select(s => s.Parameter));

        var before = File.ReadAllText(stored);
        Assert.Equal(0, Program.Main(["sweep", Study("reflectron-tolerances-flightTime.json")]));
        Assert.Equal(before, File.ReadAllText(stored));

        // Another seed is other instruments, and a bell curve goes past the tolerance.
        Assert.Equal(0, Program.Main([.. line[..^1], "5", "--normal"]));
        var bell = Stored<SweepOutcome>(stored);
        Assert.Contains(bell.Drawn, d => Math.Abs(d.At["turningDepth"] - 50.0) > 0.5);

        var plot = PlotCommand.Read(stored);
        Assert.Equal((PlotMark.Bars, 30.0), (plot.Series[0].Mark, plot.Series[0].Y.Sum()));
        Assert.Equal(plot.Series[0].Y.Count + 1, plot.Series[0].X.Count);
        Assert.InRange(plot.Upright!.Value, plot.Series[0].X[0], plot.Series[0].X[^1]);
        Assert.Contains("turning depth alone changes it by -", plot.Notes[1], StringComparison.Ordinal);
        Assert.Equal(PlotCommand.Spread, plot.Of);
    }

    /// <summary>A spread too narrow to be read in the figure's own digits is drawn as the change from the exact instrument.</summary>
    [Fact]
    public void ANarrowSpreadIsAChange()
    {
        var model = Model();
        var sweep = StudyCommand.Sweep(
            model, new SweepRequest([new ParameterTolerance("turningDepth", 0.005)], "flightTime", 20), new ProjectLayout(_root));

        var plot = PlotCommand.OfSpread("a sweep", sweep);

        Assert.Equal(("change in flight time", "ps", 0.0), (plot.X.Label, plot.X.Unit, plot.Upright!.Value));

        // The axis is made to include the instrument built exactly, which is no change at all.
        Assert.Equal([0.0], plot.X.Reaches);

        // A ten thousandth of the depth is a twenty thousandth of the time and a little over: half a nanosecond.
        Assert.InRange(plot.Series[0].X[^1], 300.0, 600.0);
        Assert.InRange(plot.Series[0].X[0], -600.0, -300.0);
        Assert.Equal((sweep.Drawn.Max(d => d.FigureOfMerit!.Value) - sweep.Nominal) * 1e6, plot.Series[0].X[^1], 1e-3);
    }

    /// <summary>Two settings varied together reach a value neither has to reach alone, and the study written does again.</summary>
    [Fact]
    public void SeveralSettingsAreSearchedTogether()
    {
        var model = Model();
        string[] line = ["optimize", model, "--parameter", "turningDepth", "--from", "45", "--to", "75", "--also", "capPotential=3.5:4.5", "--figure", "flightTime", "--target", "11"];

        Assert.Equal(0, Program.Main(line));

        var stored = Result("reflectron-best-turningDepth-capPotential-flightTime.optimize.json");
        var found = Stored<OptimizeOutcome>(stored);
        Assert.Equal(["capPotential", "turningDepth"], found.Best.Keys.Order());
        Assert.Equal((3.5, 4.5), (found.Ranges["capPotential"].From, found.Ranges["capPotential"].To));
        Assert.Equal(11.0, found.Objective.Value, 0.01);

        var before = File.ReadAllText(stored);
        Assert.Equal(0, Program.Main(["optimize", Study("reflectron-best-turningDepth-capPotential-flightTime.json")]));
        Assert.Equal(before, File.ReadAllText(stored));

        var plot = PlotCommand.Read(stored);
        Assert.Equal([("capPotential", "kV"), ("turningDepth", "mm")], plot.Best.Select(b => (b.Parameter, b.Unit)).Order());
        Assert.Equal(found.Tried.Count, plot.Series[0].X.Count);
    }

    /// <summary>What does not describe a study is refused at the flag it was given with, before anything is computed.</summary>
    [Theory]
    [InlineData("/args/--threshold", "boundary", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime")]
    [InlineData("/args/--parameter", "boundary", "--threshold", "11")]
    [InlineData("/args/--parameter", "boundary", "--parameter", "noSuch", "--from", "45", "--to", "75", "--figure", "flightTime", "--threshold", "11")]
    [InlineData("/args/--figure", "boundary", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "noSuch", "--threshold", "11")]
    [InlineData("/args/--inside", "boundary", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", "--threshold", "11", "--inside", "within")]
    [InlineData("/args/--tolerance", "sweep", "--figure", "flightTime")]
    [InlineData("/args/--from", "scan", "--parameter", "turningDepth", "--from", "-1e400", "--to", "75", "--figure", "flightTime")]
    [InlineData("/args/--also", "scan", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", "--also", "noSuch=1:2")]
    [InlineData("/args/--figure", "sweep", "--tolerance", "turningDepth=1")]
    [InlineData("/args/--tolerance", "sweep", "--figure", "flightTime", "--tolerance", "turningDepth")]
    [InlineData("/args/--tolerance", "sweep", "--figure", "flightTime", "--tolerance", "turningDepth=-1")]
    [InlineData("/args/--tolerance", "sweep", "--figure", "flightTime", "--tolerance", "noSuch=1")]
    [InlineData("/args/--tolerance", "sweep", "--figure", "flightTime", "--tolerance", "turningDepth=1", "--tolerance", "turningDepth=2")]
    [InlineData("/args/--draws", "sweep", "--figure", "flightTime", "--tolerance", "turningDepth=1", "--draws", "1")]
    [InlineData("/args/--also", "optimize", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", "--also", "capPotential=3")]
    [InlineData("/args/--also", "optimize", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", "--also", "noSuch=3:4")]
    [InlineData("/args/--also", "optimize", "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", "--also", "turningDepth=3:4")]
    public void WhatIsNotAStudyIsRefused(string at, string verb, params string[] flags)
    {
        var model = Model();
        var stdout = new StringWriter();
        var before = Console.Out;
        Console.SetOut(stdout);

        try
        {
            Assert.Equal(1, Program.Main([verb, model, .. flags, "--dry-run", "--json"]));
        }
        finally
        {
            Console.SetOut(before);
        }

        Assert.Contains($"\"path\": \"{at}\"", stdout.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A result from before the tries were kept is refused in words, and another's study of the name is left alone.</summary>
    [Fact]
    public void WhatCannotBeDrawnOrOverwrittenIsSaid()
    {
        var model = Model();
        var layout = new ProjectLayout(_root);
        var request = new SweepRequest([new ParameterTolerance("turningDepth", 0.5)], "flightTime", 3);
        StudyCommand.Sweep(model, request, layout);

        var stored = Result("reflectron-tolerances-flightTime.sweep.json");
        File.WriteAllText(stored, CommandJson.Write(Stored<SweepOutcome>(stored) with { Drawn = [] }));
        Assert.Contains("does not say what each draw gave", Assert.Throws<EinzelException>(() => PlotCommand.Read(stored)).Error.Constraint, StringComparison.Ordinal);

        var study = Study("reflectron-tolerances-flightTime.json");
        File.WriteAllText(study, File.ReadAllText(study).Replace("Written by", "Kept from", StringComparison.Ordinal));
        Assert.Equal(ErrorCodes.IoRefused, Assert.Throws<EinzelException>(() => StudyCommand.Sweep(model, request, layout, dryRun: true)).Error.Code);
    }

    /// <summary>Asked again to start from what it has solved, a sweep is the same question and the file says which way it went.</summary>
    [Fact]
    public void TheSameSweepCanBeAskedToStartFromWhatItHasSolved()
    {
        var model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Program.Main(["new", model, "--from-template", "einzel-lens"]));
        string[] asked = ["sweep", model, "--tolerance", "centerPotential=5", "--figure", "axisCrossing", "--draws", "4", "--project", _root, "--json"];
        var study = Study("lens-tolerances-axisCrossing.json");

        double[] Figures(string[] arguments)
        {
            Assert.Equal(0, Program.Main(arguments));
            var stored = Stored<SweepOutcome>(Result("lens-tolerances-axisCrossing.sweep.json"));
            var started = stored.Warnings.Any(w => w.Code == "field.started-from-solved");
            Assert.Equal(arguments.Contains("--start-from-solved"), started);
            Assert.Contains($"\"startFromSolved\": {(started ? "true" : "false")}", File.ReadAllText(study), StringComparison.Ordinal);

            return [.. stored.Drawn.Select(d => d.FigureOfMerit!.Value)];
        }

        var plain = Figures(asked);
        var quick = Figures([.. asked, "--start-from-solved"]);

        Assert.All(plain.Zip(quick), p => Assert.Equal(p.First, p.Second, Math.Abs(p.First) * 1e-6));
        Assert.Equal(plain, Figures(asked));

        // The file it wrote says it, so running that is running the same.
        Figures([.. asked, "--start-from-solved"]);
        Assert.True(StudyCommand.Sweep(study, new ProjectLayout(_root)).Drawn.Select(d => d.FigureOfMerit!.Value).SequenceEqual(quick));
    }

    /// <summary>What somebody set in a study this wrote is theirs, though the study is for the same question.</summary>
    [Fact]
    public void WhatWasSetByHandIsNotWrittenOver()
    {
        var model = Model();
        var layout = new ProjectLayout(_root);
        var edge = new BoundaryRequest("turningDepth", 45, 75, "flightTime", 11);
        StudyCommand.Boundary(model, edge, layout);

        var study = Study("reflectron-edge-turningDepth-flightTime.json");
        var written = File.ReadAllText(study);
        StudyCommand.Boundary(model, edge with { To = 74 }, layout, dryRun: true);

        File.WriteAllText(study, written.Replace("\"maximumEvaluations\": 60", "\"maximumEvaluations\": 90", StringComparison.Ordinal));
        Assert.NotEqual(written, File.ReadAllText(study));
        Assert.Equal(ErrorCodes.IoRefused, Assert.Throws<EinzelException>(() => StudyCommand.Boundary(model, edge, layout, dryRun: true)).Error.Code);

        var sweep = new SweepRequest([new ParameterTolerance("turningDepth", 0.5), new ParameterTolerance("capPotential", 0.01)], "flightTime", 3);
        StudyCommand.Sweep(model, sweep, layout);
        StudyCommand.Sweep(model, sweep with { Normal = true }, layout, dryRun: true);

        study = Study("reflectron-tolerances-flightTime.json");
        written = File.ReadAllText(study);
        var at = written.IndexOf("uniform", StringComparison.Ordinal);
        File.WriteAllText(study, written[..at] + "normal" + written[(at + 7)..]);
        Assert.Equal(ErrorCodes.IoRefused, Assert.Throws<EinzelException>(() => StudyCommand.Sweep(model, sweep, layout, dryRun: true)).Error.Code);
    }

    /// <summary>A study of many settings has a name a file can have, and two of them have two.</summary>
    [Fact]
    public void ALongNameIsCutAndStillItsOwn()
    {
        var model = Model();
        string[] settings = ["source/position/x", "source/position/y", "source/position/z", "source/direction/y", "source/direction/z", "detector/planePoint/y", "detector/planePoint/z", "fields/0/planePoint/y"];

        string Name(double last) => Path.GetFileName(StudyCommand.Optimize(
            model,
            new OptimizeRequest("ion/massToCharge", 400, 600, "flightTime") { Also = [.. settings.Select(s => new SearchedParameter(s, 1, 2)), new SearchedParameter(last > 0 ? "turningDepth" : "capPotential", 1, 2)] },
            new ProjectLayout(_root),
            dryRun: true).StudyPath);

        Assert.InRange(Name(1).Length, 100, 170);
        Assert.NotEqual(Name(1), Name(-1));
    }

    /// <summary>One parameter in a study twice is refused where it is, in a sweep and in a search.</summary>
    [Fact]
    public void AParameterIsInAStudyOnce()
    {
        Model();
        var study = Study("twice.json");

        File.WriteAllText(study, """
            { "schemaVersion": "0.1", "name": "twice", "model": "../models/reflectron.json", "figureOfMerit": "flightTime", "draws": 3,
              "channels": [ { "parameter": "turningDepth", "halfWidth": 1, "unit": "mm" }, { "parameter": "turningDepth", "halfWidth": 2, "unit": "mm" } ] }
            """);
        Assert.Equal("/channels/1/parameter", Assert.Throws<EinzelException>(() => StudyCommand.Sweep(study, new ProjectLayout(_root))).Error.Path);

        File.WriteAllText(study, """
            { "schemaVersion": "0.1", "name": "twice", "model": "../models/reflectron.json", "figureOfMerit": "flightTime",
              "variables": [ { "parameter": "turningDepth", "minimum": 45, "maximum": 55, "unit": "mm" }, { "parameter": "turningDepth", "minimum": 45, "maximum": 55, "unit": "mm" } ] }
            """);
        Assert.Equal("/variables/1/parameter", Assert.Throws<EinzelException>(() => StudyCommand.Optimize(study, new ProjectLayout(_root))).Error.Path);
    }

    /// <summary>A figure at its best is only made worse, and what is said of it does not promise better.</summary>
    [Fact]
    public void ALopsidedSpreadIsCountedAndNotModeled()
    {
        var model = Model();
        var sweep = StudyCommand.Sweep(model, new SweepRequest([new ParameterTolerance("turningDepth", 0.5)], "flightTime", 5), new ProjectLayout(_root));

        // 101 instruments, none below the one built exactly and most of them near it.
        var lopsided = sweep with
        {
            Nominal = 10.0, Draws = 101, Succeeded = 101,
            Drawn = [.. Enumerable.Range(0, 101).Select(i => sweep.Drawn[0] with { FigureOfMerit = 10.0 + Math.Pow(i / 100.0, 2.0) })],
        };

        // The third and the ninety-eighth of 101, half way on to the next: 2.5 and 97.5 in a hundred.
        Assert.Contains("come within +0.00065 and +0.951 us of that", PlotCommand.SaidSpread(lopsided), StringComparison.Ordinal);
    }

    /// <summary>A search asked only what it would do has not failed to converge, whichever way the answer is written.</summary>
    [Theory]
    [InlineData("boundary", "--threshold", "10")]
    [InlineData("optimize", "--tries", "60")]
    public void ADryRunHasNotFailedToConverge(string verb, string flag, string value)
    {
        string[] line = [verb, Model(), "--parameter", "turningDepth", "--from", "45", "--to", "75", "--figure", "flightTime", flag, value, "--dry-run"];
        var before = Console.Out;

        try
        {
            Console.SetOut(TextWriter.Null);
            Assert.Equal((0, 0), (Program.Main(line), Program.Main([.. line, "--json"])));
        }
        finally
        {
            Console.SetOut(before);
        }
    }

    /// <summary>A dry run of a study file refuses the parameter the run would refuse, at the same place and in the same words.</summary>
    [Theory]
    [InlineData("scan", "\"scan\": { \"parameter\": \"noSuch\", \"from\": 45, \"to\": 75, \"unit\": \"mm\", \"points\": 3 }")]
    [InlineData("sweep", "\"draws\": 3, \"channels\": [ { \"parameter\": \"noSuch\", \"halfWidth\": 1, \"unit\": \"mm\" } ]")]
    [InlineData("boundary", "\"boundary\": { \"parameter\": \"noSuch\", \"from\": 45, \"to\": 75, \"unit\": \"mm\", \"threshold\": 10 }")]
    [InlineData("optimize", "\"variables\": [ { \"parameter\": \"noSuch\", \"minimum\": 45, \"maximum\": 55, \"unit\": \"mm\" } ]")]
    public void ADryRunRefusesWhatTheRunRefuses(string verb, string block)
    {
        Model();

        var study = Study("noSuch.json");

        File.WriteAllText(study, $$"""
            { "schemaVersion": "0.1", "name": "noSuch", "model": "../models/reflectron.json", "figureOfMerit": "flightTime", {{block}} }
            """);

        EinzelError Refused(bool dry) => Assert.Throws<EinzelException>(() => _ = verb switch
        {
            "scan" => (object)StudyCommand.Scan(study, new ProjectLayout(_root), dry),
            "sweep" => StudyCommand.Sweep(study, new ProjectLayout(_root), dry),
            "boundary" => StudyCommand.Boundary(study, new ProjectLayout(_root), dry),
            _ => StudyCommand.Optimize(study, new ProjectLayout(_root), dry),
        }).Error;

        var (dry, real) = (Refused(true), Refused(false));

        Assert.Equal((real.Path, real.Constraint), (dry.Path, dry.Constraint));
        Assert.Contains("'noSuch'", dry.Constraint, StringComparison.Ordinal);
    }
}
