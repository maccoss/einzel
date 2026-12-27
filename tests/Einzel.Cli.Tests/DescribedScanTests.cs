using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A scan described on the command line or in the window is the scan a study file makes.
/// </summary>
public sealed class DescribedScanTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-described-scan", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ProjectLayout Layout => new(_root);

    private string Lens()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Program.Main(["new", path, "--from-template", "einzel-lens"]));

        return path;
    }

    private static readonly ScanRequest Focus = new("centerPotential", 400, 600, "axisCrossing", Points: 3);

    private string Study => Path.Combine(_root, "studies", "lens-centerPotential-axisCrossing.json");

    /// <summary>
    /// The published crossings at 500 and 600 V come back, the study it wrote gives the same
    /// points when it is run by name, and the project can vouch for both.
    /// </summary>
    [Fact]
    public void ItIsWrittenDownAsAStudyThatGivesTheSameScan()
    {
        var model = Lens();
        var scan = StudyCommand.Scan(model, Focus, Layout);

        // docs/tutorial-first-lens.md, where the crossing was found another way.
        Assert.Equal(129.115873, scan.Points[1].FigureOfMerit!.Value, 2e-5);
        Assert.Equal(96.844457, scan.Points[2].FigureOfMerit!.Value, 2e-5);
        Assert.Equal("V", scan.Unit);
        Assert.Equal((400.0, 600.0), (scan.From, scan.To));

        var again = StudyCommand.Scan(Study, Layout);
        Assert.Equal(scan.Points, again.Points);

        Assert.True(Assert.Single(VerifyCommand.Execute(_root).Results).Current);
        Assert.Equal([Path.Combine(_root, "results", "lens-centerPotential-axisCrossing.scan.json")], PlotCommand.ScansOf(model, Layout));

        var plot = PlotCommand.Read(PlotCommand.ScansOf(model, Layout)[0]);
        Assert.Equal(scan.Points.Select(p => p.FigureOfMerit), plot.Series[0].Y);
        Assert.Equal(scan.Nominal, plot.Reference!.Value);

        // The manifest vouches for the study it wrote, as for one that was there to be read.
        StudyCommand.Scan(model, Focus, Layout);
        Assert.True(Assert.Single(VerifyCommand.Execute(_root).Results).Current);
        File.AppendAllText(Study, " ");
        Assert.Contains(
            Assert.Single(VerifyCommand.Execute(_root).Results).Drift,
            d => d.Contains("lens-centerPotential-axisCrossing.json", StringComparison.Ordinal));
    }

    /// <summary>A second range replaces the first; a study somebody wrote is left alone.</summary>
    [Fact]
    public void ATryReplacesTheLastTryAndNothingElse()
    {
        var model = Lens();

        StudyCommand.Scan(model, Focus, Layout);
        var spaced = StudyCommand.Scan(model, Focus with { To = 625, Logarithmic = true }, Layout);

        // By ratio: 500 is to 400 as 625 is to 500.
        Assert.Equal([400.0, 500.0, 625.0], spaced.Points.Select(p => Math.Round(p.Value, 9)));
        Assert.Contains("\"to\": 625", File.ReadAllText(Study), StringComparison.Ordinal);

        // Somebody has made it their own: the figure's ensemble is theirs, or what it says is.
        foreach (var edit in new[] { ("\"figureOfMerit\"", "\"energySpread\": 0.01, \"figureOfMerit\""), ("Written by einzel scan", "The focus we quoted") })
        {
            StudyCommand.Scan(model, Focus, Layout);

            var mine = File.ReadAllText(Study).Replace(edit.Item1, edit.Item2, StringComparison.Ordinal);
            Assert.NotEqual(File.ReadAllText(Study), mine);
            File.WriteAllText(Study, mine);

            // A dry run gives the verdict the run would.
            Assert.Equal(
                ErrorCodes.IoRefused,
                Assert.Throws<EinzelException>(() => StudyCommand.Scan(model, Focus, Layout, dryRun: true)).Error.Code);

            var refused = Assert.Throws<EinzelException>(() => StudyCommand.Scan(model, Focus, Layout));
            Assert.Equal(ErrorCodes.IoRefused, refused.Error.Code);
            Assert.Equal(mine, File.ReadAllText(Study));
            File.Delete(Study);
        }

        File.WriteAllText(Study, "not a study");
        Assert.Throws<EinzelException>(() => StudyCommand.Scan(model, Focus, Layout));
        Assert.Equal("not a study", File.ReadAllText(Study));
    }

    /// <summary>What does not describe a scan of this model is refused before anything is written.</summary>
    [Theory]
    [InlineData("nothing", 400, 600, "axisCrossing", "/scan/parameter")]
    [InlineData("totalLength", 400, 600, "axisCrossing", "/scan")]
    [InlineData("centerPotential", 400, 600, "noSuchFigure", "/figureOfMerit")]
    [InlineData("centerPotential", 400, 400, "axisCrossing", "/scan")]
    public void WhatIsNotAScanOfThisModelWritesNothing(string parameter, double from, double to, string figure, string path)
    {
        var model = Lens();

        var refused = Assert.Throws<EinzelException>(
            () => StudyCommand.Scan(model, new ScanRequest(parameter, from, to, figure, 3), Layout));

        output.WriteLine(refused.Error.ToString());
        Assert.StartsWith(path, refused.Error.Path, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "studies"), "*.json"));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "results"), "*.scan.*"));
    }

    /// <summary>
    /// Each point is told as it finishes, in the order of the scan; and a stop ends it with
    /// nothing stored, and no point started after.
    /// </summary>
    [Fact]
    public void PointsAreToldAsTheyFinishAndAStopStoresNothing()
    {
        var model = Lens();
        var told = new List<ScanProgress>();

        var scan = StudyCommand.Scan(model, Focus with { Points = 6 }, Layout, progress: told.Add);

        Assert.Equal((1, 6), (told[0].Done, told[^1].Done));
        Assert.Equal(told.Select(t => t.Done).Distinct().Order(), told.Select(t => t.Done));
        Assert.All(told, t => Assert.Equal(t.Done, t.SoFar.Points.Count));
        Assert.All(told, t => Assert.Equal(t.SoFar.Points.OrderBy(p => p.Value), t.SoFar.Points));
        Assert.Equal(scan.Points, told[^1].SoFar.Points);

        foreach (var file in Directory.EnumerateFiles(Path.Combine(_root, "results")))
        {
            File.Delete(file);
        }

        using var stopping = new CancellationTokenSource();
        var points = 0;

        Assert.ThrowsAny<OperationCanceledException>(() => StudyCommand.Scan(
            model,
            Focus with { Points = 400 },
            Layout,
            progress: _ =>
            {
                points++;
                stopping.Cancel();
            },
            stopping: stopping.Token));

        output.WriteLine($"{points} of 400 points before it stopped");

        // Those under way when it was asked, and no more.
        Assert.InRange(points, 1, Environment.ProcessorCount + 1);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "results")));
    }

    /// <summary>
    /// A stopped scan leaves the last one as it was, study and all, and the first of its kind
    /// leaves no study either.
    /// </summary>
    [Fact]
    public void AStoppedScanLeavesTheLastOneStanding()
    {
        var model = Lens();

        void Stop(ScanRequest request)
        {
            using var stopping = new CancellationTokenSource();

            Assert.ThrowsAny<OperationCanceledException>(() => StudyCommand.Scan(
                model, request, Layout, progress: _ => stopping.Cancel(), stopping: stopping.Token));
        }

        Stop(Focus with { Points = 400 });
        Assert.False(File.Exists(Study));

        StudyCommand.Scan(model, Focus, Layout);
        var study = File.ReadAllText(Study);

        Stop(Focus with { From = 0, To = 2000, Points = 400 });

        Assert.Equal(study, File.ReadAllText(Study));
        Assert.True(Assert.Single(VerifyCommand.Execute(_root).Results).Current);
    }

    /// <summary>A study made somebody's own while the scan ran is theirs, and nothing is stored over it.</summary>
    [Fact]
    public void AStudyEditedDuringTheScanIsNotWrittenOver()
    {
        var model = Lens();
        StudyCommand.Scan(model, Focus, Layout);

        var mine = File.ReadAllText(Study).Replace("Written by einzel scan", "The focus we quoted", StringComparison.Ordinal);

        Assert.Throws<EinzelException>(() => StudyCommand.Scan(
            model, Focus with { To = 700 }, Layout, progress: _ => File.WriteAllText(Study, mine)));

        Assert.Equal(mine, File.ReadAllText(Study));
    }

    /// <summary>A scan of many quick points is not told of one by one.</summary>
    /// <remarks>
    /// Each report carries every point so far. Told of each, the window drew thousands of curves
    /// of thousands of points and stopped answering; seen in a live window, on nine thousand.
    /// </remarks>
    [Fact]
    public void ManyQuickPointsAreNotToldOneByOne()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        var told = new List<int>();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var scan = StudyCommand.Scan(
            Path.Combine(_root, "models", "reflectron.json"),
            new ScanRequest("turningDepth", 40, 60, "flightTime", 2000),
            Layout,
            progress: p => told.Add(p.Done));

        output.WriteLine($"{told.Count} reports of {scan.Points.Count} points in {clock.Elapsed.TotalSeconds:F1} s");

        Assert.Equal(2000, told[^1]);
        Assert.InRange(told.Count, 2, 2 + (clock.ElapsedMilliseconds / 50));
        Assert.True(told.Count < 1000);
    }

    /// <summary>The flags say the same thing, a missing one is named, and a dry run writes nothing.</summary>
    [Fact]
    public void TheFlagsDescribeTheScan()
    {
        var model = Lens();
        string[] line = ["scan", model, "--parameter", "centerPotential", "--from", "400", "--to", "600", "--figure", "axisCrossing", "--points", "3"];

        Assert.Equal(0, Program.Main([.. line, "--dry-run"]));
        Assert.False(File.Exists(Study));

        Assert.Equal(0, Program.Main(line));
        var written = File.ReadAllText(Study);
        StudyCommand.Scan(model, Focus, Layout);
        Assert.Equal(File.ReadAllText(Study), written);

        for (var left = 2; left < 10; left += 2)
        {
            Assert.Equal(1, Program.Main([.. line[..left], .. line[(left + 2)..]]));
        }

        // Refused at the flag, since nobody wrote the study it would be a place in.
        Assert.Contains("/args/--figure", Said([.. line, "--figure=noSuchFigure"], line.Length - 4), StringComparison.Ordinal);
        Assert.Contains("/args/--parameter", Said([.. line, "--parameter=nothing"], 2), StringComparison.Ordinal);

        // A model with no scan described is neither, and is not taken for a study.
        Assert.Equal(1, Program.Main(["scan", model]));
        Assert.Equal(1, Program.Main([.. line, "--points", "1"]));
    }

    /// <summary>The range offered stops at a bound nearer than half the value, and zero takes its bounds.</summary>
    [Fact]
    public void ANearBoundEndsTheRangeOffered()
    {
        var model = Lens();
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;
        var bore = document["parameters"]!["boreRadius"]!;
        (bore["minimum"], bore["maximum"]) = (4.0, 6.0);
        document["parameters"]!["launchRadius"]!["value"] = 0.0;
        File.WriteAllText(model, document.ToJsonString());

        var offered = StudyCommand.Choices(model).Parameters.ToDictionary(p => p.Name, p => (p.From, p.To));

        Assert.Equal((4.0, 6.0), offered["boreRadius"]);
        Assert.Equal((0.0, 40.0), offered["launchRadius"]);
        Assert.Equal((250.0, 750.0), offered["centerPotential"]);
    }

    // What is refused, with the flag at a place and its value left out.
    private static string Said(string[] line, int without)
    {
        var said = new StringWriter();
        var console = Console.Error;
        Console.SetError(said);

        try
        {
            Assert.Equal(1, Program.Main([.. line[..without], .. line[(without + 2)..]]));
        }
        finally
        {
            Console.SetError(console);
        }

        return said.ToString();
    }

    /// <summary>What the window offers first is a range the model allows, about the value it has.</summary>
    [Theory]
    [InlineData("einzel-lens", "flightTime")]
    [InlineData("rectilinear-trap", "transmission")]
    [InlineData("tims-analyzer", "transitTime")]
    public void EveryRangeOfferedIsOneTheModelAllows(string template, string figure)
    {
        Assert.Equal(0, Program.Main(["init", _root]));
        var model = Path.Combine(_root, "models", "m.json");
        Assert.Equal(0, Program.Main(["new", model, "--from-template", template]));

        var choices = StudyCommand.Choices(model);
        var outline = OutlineCommand.Execute(model);

        Assert.Equal(figure, choices.Figure);
        Assert.Equal(
            outline.Parameters.Where(p => p.Editable).Select(p => p.Name).Concat(outline.Settings.Where(s => s.Variable).Select(s => s.Path)),
            choices.Parameters.Select(p => p.Name));
        Assert.Contains(choices.Parameters, p => p.Name == "ion/massToCharge");

        foreach (var offered in choices.Parameters)
        {
            var declared = outline.Parameters.SingleOrDefault(p => p.Name == offered.Name);
            var least = declared is null ? outline.Settings.Single(s => s.Path == offered.Name).Minimum : declared.Minimum;

            Assert.True(offered.From < offered.To, offered.Name);
            Assert.InRange(offered.Value, offered.From, offered.To);
            Assert.True(offered.From >= (least ?? double.NegativeInfinity), offered.Name);
            Assert.True(offered.To <= (declared?.Maximum ?? double.PositiveInfinity), offered.Name);
        }
    }
}
