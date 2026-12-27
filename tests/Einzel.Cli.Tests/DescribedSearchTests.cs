using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli.Tests;

/// <summary>A search for a parameter's best value, described on one command line.</summary>
public sealed class DescribedSearchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-described-search", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // The reflectron a new project comes with.
    private string Model()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        return Path.Combine(_root, "models", "reflectron.json");
    }

    /// <summary>A study file asking for fewer than no places to look at is refused at that key, dry run or not, and not as a fault of the program.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStudyThatLooksAtFewerThanNoPlacesIsRefused(bool dry)
    {
        Model();
        var study = Path.Combine(_root, "studies", "looks.json");

        string Asking(int look) => $$"""
            {
              "schemaVersion": "0.1",
              "model": "../models/reflectron.json",
              "figureOfMerit": "flightTime",
              "look": {{look}},
              "variables": [ { "parameter": "turningDepth", "minimum": 45, "maximum": 75, "unit": "mm" } ]
            }
            """;

        // The same study with none to look at is one that runs.
        File.WriteAllText(study, Asking(0));
        Assert.Equal(0, Program.Main(["optimize", study, "--dry-run"]));

        File.WriteAllText(study, Asking(-1));
        Assert.Equal(1, Program.Main(dry ? ["optimize", study, "--dry-run"] : ["optimize", study]));

        var refused = Assert.Throws<EinzelException>(() => StudyCommand.Optimize(study, new Einzel.Project.ProjectLayout(_root), dry)).Error;
        Assert.Equal((ErrorCodes.ValueOutOfBounds, "/look"), (refused.Code, refused.Path));
    }

    /// <summary>
    /// The depth that gives a flight time is found from the time alone, and what the search wrote is a study
    /// that finds it again.
    /// </summary>
    [Fact]
    public void AFlightTimeIsAimedAt()
    {
        var model = Model();
        const string parameter = "turningDepth";
        var (from, to) = (45.0, 75.0);

        var scan = StudyCommand.Scan(model, new ScanRequest(parameter, from, to, "flightTime", 5), new Einzel.Project.ProjectLayout(_root));
        var aim = scan.Points[3].FigureOfMerit!.Value;

        string[] line = ["optimize", model, "--parameter", parameter, "--from", $"{from:R}", "--to", $"{to:R}", "--figure", "flightTime", "--target", $"{aim:R}"];

        // A dry run says what it would do and leaves nothing.
        Assert.Equal(0, Program.Main([.. line, "--dry-run"]));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(_root, "studies")), f => f.Contains("best", StringComparison.Ordinal));

        Assert.Equal(0, Program.Main(line));

        var stored = Path.Combine(_root, "results", $"reflectron-best-{parameter}-flightTime.optimize.json");
        var found = JsonSerializer.Deserialize<OptimizeOutcome>(File.ReadAllText(stored), CommandJson.Options)!;

        Assert.Equal(scan.Points[3].Value, found.Best[parameter].Value, 1e-3 * (to - from));
        Assert.Equal(aim, found.Objective.Value, 1e-3 * aim);
        Assert.Equal((from, to), (found.Ranges[parameter].From, found.Ranges[parameter].To));
        Assert.Equal(found.Evaluations, found.Tried.Count);

        // Over the whole range first, from end to end.
        var looked = found.Tried.Skip(1).Take(OptimizeRequest.UsualLook).Select(t => t.At[parameter]).ToList();
        Assert.All(looked.Select((at, k) => (at, k)), p => Assert.Equal(from + ((to - from) * p.k / (OptimizeRequest.UsualLook - 1)), p.at, 1e-9));

        var study = Path.Combine(_root, "studies", $"reflectron-best-{parameter}-flightTime.json");
        File.Delete(stored);
        Assert.Equal(0, Program.Main(["optimize", study]));
        Assert.Equal(found.Best[parameter].Value, JsonSerializer.Deserialize<OptimizeOutcome>(File.ReadAllText(stored), CommandJson.Options)!.Best[parameter].Value);
        Assert.Equal(0, Program.Main(["verify", _root]));

        // Asked again for something else it is replaced; once somebody has made it theirs it is not.
        Assert.Equal(0, Program.Main([.. line[..^2], "--sense", "minimize"]));
        File.WriteAllText(study, File.ReadAllText(study).Replace("Written by", "Kept from", StringComparison.Ordinal));
        Assert.Equal(ErrorCodes.IoRefused, Assert.Throws<EinzelException>(() => StudyCommand.Optimize(
            model, new OptimizeRequest(parameter, from, to, "flightTime"), new Einzel.Project.ProjectLayout(_root), dryRun: true)).Error.Code);

        // And its curve is drawn like a scan's, with the best on it.
        var plot = PlotCommand.Read(stored);
        Assert.Equal(["flight time", "best"], plot.Series.Select(s => s.Name));
        Assert.Contains(PlotCommand.ScansOf(model, new Einzel.Project.ProjectLayout(_root)), p => p == stored);
    }

    /// <summary>A search goes as far as it can or comes near a value, and one asked for both is refused.</summary>
    [Fact]
    public void ASenseAndATargetAreTwoGoals()
    {
        var refused = Assert.Throws<EinzelException>(() => StudyCommand.Optimize(
            Model(),
            new OptimizeRequest("turningDepth", 45.0, 55.0, "flightTime", "maximize", 20.0),
            new Einzel.Project.ProjectLayout(_root),
            dryRun: true));

        Assert.Equal("/target", refused.Error.Path);
    }

    /// <summary>What does not describe a search is refused at the flag it was given with.</summary>
    [Theory]
    [InlineData("/args/--figure", "--figure", "noSuch")]
    [InlineData("/args/--parameter", "--parameter", "noSuch")]
    [InlineData("/args/--tries", "--tries", "12")]
    [InlineData("/args/--look", "--look", "2")]
    [InlineData("/args/--sense", "--sense", "best")]
    [InlineData("/args/--target", "--target", "soon")]
    public void WhatIsNotASearchIsRefused(string at, string flag, string value)
    {
        var model = Model();
                var line = new List<string> { "optimize", model, "--parameter", "turningDepth", "--from", "1", "--to", "2", "--figure", "flightTime", "--dry-run", "--json" };

        if (line.IndexOf(flag) is var given and >= 0)
        {
            line.RemoveRange(given, 2);
        }

        line.AddRange([flag, value]);

        var stdout = new StringWriter();
        var before = Console.Out;
        Console.SetOut(stdout);

        try
        {
            Assert.Equal(1, Program.Main([.. line]));
        }
        finally
        {
            Console.SetOut(before);
        }

        using var said = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(at, said.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
    }
}
