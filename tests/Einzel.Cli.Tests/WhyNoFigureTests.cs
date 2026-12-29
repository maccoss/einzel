using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Project;
using Einzel.Sweeps;

namespace Einzel.Cli.Tests;

/// <summary>A point of a study with no figure says why, which on a scan for where an instrument stops working is the finding.</summary>
public sealed class WhyNoFigureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-why-none", Guid.NewGuid().ToString("N"));

    /// <summary>A project of its own for each test.</summary>
    public WhyNoFigureTests() => InitCommand.Execute(_root, withGit: false);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Model(string kind, string name, Action<JsonNode>? change = null)
    {
        var path = Path.Combine(_root, "models", name + ".json");
        ProjectCommands.New(path, kind, name, dryRun: false);

        if (change is not null)
        {
            var document = JsonNode.Parse(File.ReadAllText(path))!;
            change(document);
            File.WriteAllText(path, document.ToJsonString());
        }

        return path;
    }

    private string[] Reasons(string model, string setting, double from, double to, string figure) =>
        [.. StudyCommand.Scan(model, new ScanRequest(setting, from, to, figure, 2), new ProjectLayout(_root)).Points
            .Select(p => p.FigureOfMerit is null ? p.Failure! : string.Empty)];

    private static CompiledModel Compiled(string path) => ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path))).Model!;

    private static void Cloud(JsonNode model, int ions) =>
        model["source"]!["cloud"] = JsonNode.Parse($$"""{ "ions": {{ions}}, "seed": 3, "transverseSpread": { "value": 0.2, "unit": "mm" }, "temperature": { "value": 300, "unit": "K" } }""");

    /// <summary>One ion is said to have hit the electrode a run says it hit.</summary>
    [Fact]
    public void OneIonIsSaidToHaveHitWhatItHit()
    {
        var path = Model("template", "quadrupole-rf");
        var reasons = Reasons(path, "ion/massToCharge", 50, 800, "flightTime");

        Assert.Matches("^the ion did not reach the detector: it hit 'rod[XY](Plus|Minus)'$", reasons[0]);
        Assert.Empty(reasons[1]);

        File.WriteAllText(path, OutlineCommand.With(path, "ion/massToCharge", "50"));
        var run = CommandJson.Write(RunCommand.Execute(path, new ProjectLayout(_root), exportVtu: false, DateTimeOffset.UnixEpoch).Run);
        Assert.Contains("StruckElectrode on " + reasons[0].Split(' ')[^1].Replace("'", "\\u0027", StringComparison.Ordinal), run, StringComparison.Ordinal);
    }

    /// <summary>A cloud says how many went where, and the counts are of all of it.</summary>
    /// <param name="figure">A figure of the ions that arrive.</param>
    [Theory]
    [InlineData("resolvingPower")]
    [InlineData("arrivalSpread")]
    [InlineData("spotSize")]
    [InlineData("emittance")]
    public void ACloudSaysWhereItsIonsWent(string figure)
    {
        var path = Model("template", "quadrupole-rf", m => Cloud(m, 12));
        var reason = Reasons(path, "ion/massToCharge", 50, 60, figure)[0];

        Assert.StartsWith("none of the 12 ions reached the detector: ", reason, StringComparison.Ordinal);
        Assert.Equal(12, System.Text.RegularExpressions.Regex.Matches(reason, @"(\d+) hit 'rod").Sum(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>The energy of what is left is of nothing where every ion hit something, and says what they hit.</summary>
    [Fact]
    public void NothingLeftFlyingSaysWhereItWent()
    {
        var reason = Reasons(Model("template", "quadrupole-rf", m => Cloud(m, 12)), "ion/massToCharge", 50, 60, "meanKineticEnergy")[0];

        Assert.Matches("^no ion is still flying at the end: [0-9]+ hit 'rod", reason);
    }

    /// <summary>What was still flying, and what the model gives the figure nothing to be of, are each said to be that.</summary>
    /// <param name="figure">The figure.</param>
    /// <param name="says">What is said of it.</param>
    [Theory]
    [InlineData("flightTime", "the ion did not reach the detector: it was still in flight at the time limit")]
    [InlineData("resolvingPower", "the ion did not reach the detector: it was still in flight at the time limit")]
    [InlineData("focusingC1", "the ion did not reach the detector: it was still in flight at the time limit")]
    [InlineData("spotSize", "it is of a cloud of ions, and the model flies one")]
    [InlineData("secularFrequencyY", "nothing in the model is driven with RF, so its ions have no slow motion under a fast one; ask for an oscillation frequency")]
    [InlineData("oscillationFrequencyY", "the ion does not swing to and fro along y twice, which it takes to have a frequency")]
    [InlineData("axisCrossing", "the ion starts on the axis, and so has nowhere to cross it")]
    public void WhatTheModelHasNoneOfIsSaid(string figure, string says) =>
        Assert.Equal(says, Reasons(Model("example", "free-flight"), "transport/maximumFlightTime", 0.01, 0.02, figure)[0]);

    /// <summary>Where too few arrive for the figure, it says how many did, and with what became of the others that is all of them.</summary>
    [Fact]
    public void AFewThatArriveAreCounted()
    {
        var path = Model("example", "free-flight", m => m["source"]!["cloud"] =
            JsonNode.Parse("""{ "ions": 12, "seed": 3, "energyFractionSpread": 0.01 }"""));
        var time = FiguresOfMerit.Evaluator("flightTime", 0.01, 3)(Compiled(path))!.Value;

        var few = Enumerable.Range(0, 40)
            .Select(i => FiguresOfMerit.WhyNone("arrivalSpread", Compiled(path) with { MaximumFlightTimeSi = time * (0.98 + (i * 0.0005)) }))
            .First(r => r is not null && r.StartsWith("only ", StringComparison.Ordinal))!;

        var counts = System.Text.RegularExpressions.Regex.Match(few, "^only ([12]) of the 12 ions reached the detector, too few for it: ([0-9]+) were still in flight at the time limit$");
        Assert.True(counts.Success, few);
        Assert.Equal(12, int.Parse(counts.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + int.Parse(counts.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Three places are named, and that there are more is said.</summary>
    [Fact]
    public void MorePlacesThanThreeAreSaidToBeMore()
    {
        var reason = Reasons(Model("template", "quadrupole-rf", m => Cloud(m, 80)), "ion/massToCharge", 50, 60, "arrivalSpread")[0];

        Assert.Equal(3, reason.Split(" hit 'rod").Length - 1);
        Assert.EndsWith(" and others elsewhere", reason, StringComparison.Ordinal);
    }

    /// <summary>An ion off the axis either way is not said to start on it.</summary>
    /// <param name="y">Where it starts, along y.</param>
    /// <param name="z">And along z.</param>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void AnIonOffTheAxisDoesNotStartOnIt(double y, double z)
    {
        var path = Model("example", "free-flight", m => m["source"]!["position"]!["value"] = new JsonArray(-1000.0, y, z));

        Assert.Equal("the ion does not cross the axis", FiguresOfMerit.WhyNone("axisCrossing", Compiled(path)));
    }

    /// <summary>A density that has not got there yet says so.</summary>
    [Fact]
    public void ADensityStoppedShortSaysNothingHadArrived() =>
        Assert.Equal(
            "none of the ions had reached the detector when the run ended",
            Reasons(Model("example", "drift-tube-diffusion"), "transport/maximumFlightTime", 0.01, 0.02, "transitTime")[0]);

    /// <summary>What a density's figure needs and the model has not is what is said, and not that nothing arrived.</summary>
    [Fact]
    public void ADensitysFigureSaysWhatItNeeds()
    {
        var held = Compiled(Model("example", "drift-tube-diffusion"));
        var stepped = Compiled(Model("template", "tims-tandem"));
        var ramp = stepped.Phases.First(p => p.Ramps.Count > 0);
        string? Why(string name, CompiledModel model, params string[] earned) => FiguresOfMerit.WhyNone(name, model, earned: earned);

        Assert.True(FiguresOfMerit.StepsADensity(held) && FiguresOfMerit.StepsADensity(stepped));

        Assert.Equal("ions are let in all the while, and an arrival does not say when that ion was",
            Why("transitTime", held with { Cloud = held.Cloud with { RateIonsPerSecond = 1e6 } }));

        Assert.Equal("it is read against a setting that a phase ramps, and no phase ramps one", Why("mobilityResolvingPower", held));
        Assert.Equal("it is read against one ramp, and the phases have several", Why("mobilityResolvingPower", stepped with { Phases = [ramp, ramp] }));
        Assert.Equal("it is read against a ramp, and the one there is ends where it starts",
            Why("mobilityResolvingPower", stepped with { Phases = [ramp with { Ramps = [ramp.Ramps[0] with { End = ramp.Ramps[0].Start }] }] }));

        var one = stepped with { Phases = [ramp with { Ramps = [ramp.Ramps[0]] }] };
        Assert.Equal("none of the ions had reached the detector when the run ended", Why("mobilityResolvingPower", one));
        Assert.Equal("all the ions came out within one step of the calculation, which gives their peak no width",
            Why("mobilityResolvingPower", one, "mobility.resolving-power-definition", "mobility.peak-unresolved"));

        Assert.Equal("how the ions lie at the end is not kept for a run with phases", Why("radialSpread", stepped));
        Assert.Equal("no ions were left in the instrument when the run ended", Why("radialSpread", held));
    }

    /// <summary>An ion that swings more slowly than was looked for is not said not to swing.</summary>
    [Fact]
    public void AnIonThatSwingsTooSlowlyIsSaidToSwing()
    {
        // At 30 V where the template has 400, the well turns the ion in hundreds of cycles of the RF.
        var path = Model("template", "paul-trap", m =>
        {
            m["parameters"]!["rfAmplitude"]!["value"] = 30;
            m["parameters"]!["cycles"]!["value"] = 1000;
        });

        Assert.Equal("the ion swings along y more slowly or faster than was looked for, which is from 0.02 to 0.9 of the RF's frequency",
            FiguresOfMerit.WhyNone("secularFrequencyY", Compiled(path)));

        var still = Compiled(path) with { MaximumFlightTimeSi = 1e-6 };
        Assert.Equal("the ion does not swing to and fro along y twice, which it takes to have a frequency", FiguresOfMerit.WhyNone("secularFrequencyY", still));
    }

    /// <summary>Where only some of an energy scan arrive, it says how many.</summary>
    [Fact]
    public void AnAcceptanceHalfLostSaysHowMuchOfItArrived()
    {
        var path = Model("example", "free-flight");
        var time = StudyCommand.Scan(path, new ScanRequest("source/energyFraction", 0, 0.01, "flightTime", 2), new ProjectLayout(_root)).Points[0].FigureOfMerit!.Value;

        // Time for the ion itself and not for one 1 % slower.
        var reason = Reasons(path, "transport/maximumFlightTime", time * 1.001, time * 1.002, "energyPlateau")[0];

        Assert.Equal("only 11 of the 21 ions sent with energies from -3 % to +3 % reached the detector", reason);
    }

    /// <summary>A search that never found the figure, and a tolerance check of a model without it, say why.</summary>
    [Fact]
    public void TheOtherStudiesSayItToo()
    {
        var path = Model("example", "free-flight");
        var project = new ProjectLayout(_root);

        var refused = Assert.Throws<EinzelException>(() => StudyCommand.Sweep(
            path, new SweepRequest([new ParameterTolerance("source/energyFraction", 0.01)], "spotSize"), project)).Error;
        Assert.Contains(": it is of a cloud of ions, and the model flies one", refused.Constraint, StringComparison.Ordinal);
    }
}
