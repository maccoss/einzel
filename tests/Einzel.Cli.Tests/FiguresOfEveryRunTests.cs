using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// What a run produced is in Results whatever kind of model it is: where a lens focuses, whether a
/// trap holds and how fast it oscillates, what a density did - each with an uncertainty (GRD-1).
/// </summary>
public sealed class FiguresOfEveryRunTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-every-run", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Example(string name)
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", $"{name}.json");
        ProjectCommands.New(path, "example", name, dryRun: false);

        return path;
    }

    private static CompiledModel Compile(string path) =>
        ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path)).Model!;

    private Dictionary<string, FigureEnvelope> Shown(string path, out ResultsOutcome outcome)
    {
        outcome = ResultsCommand.Execute(path);

        var shown = outcome.Classes.SelectMany(c => c.Figures)
            .Where(f => f.Measured is not null)
            .ToDictionary(f => f.Name, f => f.Measured!, StringComparer.Ordinal);

        foreach (var (name, figure) in shown)
        {
            output.WriteLine($"{name} {figure.Value:G8} [{figure.Lower:G8}, {figure.Upper:G8}] {figure.Unit}");
        }

        return shown;
    }

    /// <summary>
    /// A lens's focus is reported, holds the answer a mesh twice as fine gives, and says its
    /// interval holds the mesh.
    /// </summary>
    [Fact]
    public void ALensSaysWhereItFocuses()
    {
        var path = Example("einzel-lens");
        var focus = Shown(path, out _)["axisCrossing"];

        Assert.Equal(FiguresOfMerit.Evaluator("axisCrossing")(Compile(path))!.Value * 1e3, focus.Value, 9);
        Assert.DoesNotContain(focus.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        var text = File.ReadAllText(path);
        var cell = System.Text.RegularExpressions.Regex.Matches(text, @"""cellSize"": \{\s*""value"": 0\.5,");
        Assert.Single(cell);
        File.WriteAllText(path, text.Replace(cell[0].Value, "\"cellSize\": { \"value\": 0.25,", StringComparison.Ordinal));

        var finer = FiguresOfMerit.Evaluator("axisCrossing")(Compile(path))!.Value * 1e3;
        output.WriteLine($"on a mesh twice as fine {finer:G8} mm");

        Assert.NotEqual(focus.Value, finer);
        Assert.InRange(finer, focus.Lower, focus.Upper);
    }

    /// <summary>What the coarser mesh found of itself is said beside the focus, once, and as its own.</summary>
    [Fact]
    public void WhatTheCoarserMeshFoundOfItselfIsSaid()
    {
        // The middle tube carried out to the grounded edge of the box, which both meshes sample.
        var path = Example("einzel-lens");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var middle = document["fields"]![0]!["solve"]!["electrodes"]![1]!;
        Assert.Equal("center", middle["name"]!.GetValue<string>());
        middle["maxY"]!["value"] = 20;
        File.WriteAllText(path, document.ToJsonString());

        var shown = Shown(path, out _);
        var said = shown["axisCrossing"].Warnings.Where(OfTheCompanion).Select(w => w.Message).ToList();

        Assert.NotEmpty(said);
        Assert.Equal(shown["flightTime"].Warnings.Where(OfTheCompanion).Select(w => w.Message), said);

        static bool OfTheCompanion(ValidityWarning warning) =>
            warning.Message.StartsWith("in the companion solve", StringComparison.Ordinal);
    }

    /// <summary>
    /// A run that steps a density is reported by what the density did, and by nothing an ion it
    /// never flew would have done (TRN-2).
    /// </summary>
    [Fact]
    public void ADriftTubeSaysWhenItsIonsCrossedAndNothingOfIonsItNeverFlew()
    {
        var path = Example("drift-tube-diffusion");
        var shown = Shown(path, out var outcome);

        Assert.Equal(["radialSpread", "transitTime", "transmission"], shown.Keys.Order(StringComparer.Ordinal));

        // Read off the run, so what is shown is what a test of the project measures.
        foreach (var (name, figure) in shown)
        {
            var scale = name switch { "transitTime" => 1e6, "radialSpread" => 1e3, _ => 1.0 };
            Assert.Equal(FiguresOfMerit.Evaluator(name)(Compile(path))!.Value * scale, figure.Value, 9);
            Assert.True(figure.Lower < figure.Value && figure.Value < figure.Upper, name);
        }

        Assert.True(shown["transmission"].Upper <= 1.0);
        Assert.Contains("stepped a density", outcome.Warnings.Single(w => w.Code == "results.no-envelope").Message, StringComparison.Ordinal);
        Assert.DoesNotContain(outcome.Warnings, w => w.Code == "results.no-cloud");
    }

    /// <summary>A figure of flown ions is refused where the run flies none, and says what there is.</summary>
    /// <param name="figure">The figure.</param>
    [Theory]
    [InlineData("focusingC1")]
    [InlineData("turnAroundTime")]
    [InlineData("resolvingPower")]
    [InlineData("confined")]
    public void AFigureOfFlownIonsIsRefusedForADensity(string figure)
    {
        var model = Compile(Example("drift-tube-diffusion"));
        var refused = Assert.Throws<EinzelException>(() => FiguresOfMerit.Evaluator(figure)(model));

        Assert.Equal("/transport/mode", refused.Error.Path);
        Assert.Contains("'transitTime'", refused.Error.Suggestion, StringComparison.Ordinal);
        Assert.Null(FiguresOfMerit.Measure(figure, model));
    }

    /// <summary>A density's transmission is what its run collected of what it launched.</summary>
    [Fact]
    public void ADensitysTransmissionIsWhatTheDetectorCollected()
    {
        var path = Example("rf-quadrupole-confined");
        var run = RunCommand.Execute(path, new Project.ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!.Diffusion!;

        Assert.Equal(
            run.Collected / run.Launched, FiguresOfMerit.Evaluator("transmission")(Compile(path))!.Value, 12);
    }

    /// <summary>A density of several kinds of ion has a transit for each, so none is shown as though it were the run's.</summary>
    [Fact]
    public void ADensityOfTwoKindsOfIonHasNoFigureOfItsOwn()
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", "two.json");
        File.WriteAllText(path, RunMemoryCases.Document("tube-mixture", 32));

        Assert.True(Compile(path).IsMixture);
        Assert.Empty(Shown(path, out _));
    }

    /// <summary>
    /// A trap says that it holds and how fast its ions oscillate, twice as fast along the axis as
    /// across it, which a quadrupole field's two curvatures make it.
    /// </summary>
    [Fact]
    public void ATrapSaysThatItHoldsAndHowFastItsIonsOscillate()
    {
        var shown = Shown(Example("paul-trap-held"), out _);
        var held = shown["confined"];

        // One ion held shows only that one ion was held.
        Assert.Equal((1.0, 0.0, 1.0), (held.Value, held.Lower, held.Upper));

        var (along, across) = (shown["secularFrequencyX"], shown["secularFrequencyY"]);
        Assert.InRange(along.Value, 2.0 * across.Lower, 2.0 * across.Upper);
        Assert.DoesNotContain("oscillationFrequencyX", shown.Keys);

        // A single ion has no mean to resample.
        Assert.DoesNotContain("meanKineticEnergy", shown.Keys);
    }

    /// <summary>An ion that never left the axis has no motion across it to have a frequency, which is no fault.</summary>
    [Fact]
    public void AnIonThatNeverMovedAcrossHasNoFrequencyThere()
    {
        var model = Compile(Example("single-stage-reflectron"));

        Assert.Null(FiguresOfMerit.Evaluator("oscillationFrequencyY")(model));
        Assert.Null(FiguresOfMerit.Measure("oscillationFrequencyY", model));

        // Nor is a drift from one end to the other an oscillation, though it has a strongest line.
        Assert.Null(FiguresOfMerit.Measure("oscillationFrequencyX", Compile(Example("free-flight"))));
    }

    /// <summary>A packet's emittance is reported, about the area its temperature and its width give it.</summary>
    [Fact]
    public void APacketSaysWhatItOccupies()
    {
        var path = Example("thermal-emittance");
        var shown = Shown(path, out _);

        // sigma sqrt(kT/m)/v, which is what the example is a test of; three of the interval's own
        // half widths, since it is quoted at 68 percent.
        var wide = shown["emittance"];
        var half = (wide.Upper - wide.Lower) / 2.0;
        Assert.InRange(1.798, wide.Value - (3.0 * half), wide.Value + (3.0 * half));
        Assert.Contains("normalizedEmittance", shown.Keys);

        // All of them arrived, so none is still inside to have an energy.
        Assert.Equal(0.0, shown["confined"].Value);
        Assert.DoesNotContain("meanKineticEnergy", shown.Keys);
    }

    /// <summary>Every figure asked of one list reads one flight of the cloud, and hears what it earned.</summary>
    [Fact]
    public void OneFlightOfTheCloudServesEveryFigure()
    {
        var model = Compile(Example("thermal-emittance"));
        string[] asked = ["resolvingPower", "transmission", "emittance", "confined"];

        var apart = asked.ToDictionary(name => name, name => FiguresOfMerit.Measure(name, model)!);
        var flown = 0;

        FiguresOfMerit.BeforeFlightForTest.Value = _ => Interlocked.Increment(ref flown);

        try
        {
            using var sharing = FiguresOfMerit.ShareFlightsWithin();

            foreach (var name in asked)
            {
                var together = FiguresOfMerit.Measure(name, model)!;

                Assert.Equal(apart[name].ToString(), together.ToString());
                Assert.Equal(apart[name].Warnings.Select(w => w.Message), together.Warnings.Select(w => w.Message));
            }

            Assert.Equal(model.Cloud.Ions, flown);

            // Another model's cloud is another flight.
            FiguresOfMerit.Measure("transmission", model with { RelativeTolerance = model.RelativeTolerance * 2.0 });
            Assert.Equal(2 * model.Cloud.Ions, flown);
        }
        finally
        {
            FiguresOfMerit.BeforeFlightForTest.Value = null;
        }
    }
}
