using System.Globalization;
using System.Text.Json;

using Einzel.Cli;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;
using Einzel.Library;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>A study varies what a model gives outside its parameters: the ion, the gas, where it starts, how long it flies.</summary>
public sealed class SettingStudiesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-setting-studies", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Model()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        return Path.Combine(_root, "models", "reflectron.json");
    }

    private T Stored<T>(string name) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(_root, "results", name)), CommandJson.Options)!;

    /// <summary>The shipped templates.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    /// <summary>
    /// Every setting of every template, varied as a study does, is the model with that setting edited; and with none of
    /// them moved it is the model as it was.
    /// </summary>
    /// <param name="template">The template.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void VaryingASettingIsEditingIt(string template)
    {
        var text = DeviceTemplates.Read(template);
        var document = ModelJson.Parse(text);
        var settings = ModelSettings.Of(document, null).Where(s => s.Variable).ToList();

        Assert.NotEmpty(settings);

        var all = ModelSettings.Varying(document, settings.Select(s => s.Path));
        Assert.Equal(Of(document, null), Of(all, null));

        foreach (var setting in settings)
        {
            // Half as much again, and a step where it is nothing. A heading is turned round, since one along an axis is
            // the same heading however long it is written.
            var turns = setting.Path.Contains("/direction/", StringComparison.Ordinal) || setting.Path.Contains("ormal/", StringComparison.Ordinal);
            var value = setting.Value!.Value is 0.0 ? 0.25 : (turns ? -1.0 : 1.5) * setting.Value.Value;

            // Past the most it may be, both are refused, and what is wanted is that both do something.
            if (value > setting.Maximum)
            {
                value = 0.5 * setting.Value.Value;
            }

            var edited = ModelJson.Parse(ModelSettings.With(text, setting.Path, value.ToString("R", CultureInfo.InvariantCulture)));

            // As one parameter among all of them, and as the only one.
            foreach (var varied in new[] { all, ModelSettings.Varying(document, [setting.Path]) })
            {
                var got = Of(varied, new Dictionary<string, Quantity> { [setting.Path] = Quantity.From(value, setting.Unit) });

                Assert.True(Of(edited, null) == got, $"{setting.Path} = {value}\nedited {Of(edited, null)}\nvaried {got}");
                Assert.NotEqual(Of(document, null), got);
            }
        }
    }

    private static readonly JsonSerializerOptions Whole = new()
    {
        IncludeFields = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static string Of(ModelDocument document, IReadOnlyDictionary<string, Quantity>? overrides)
    {
        var read = ModelValidator.Validate(document, overrides, null);

        // A model the edit makes impossible is refused both ways, in the same words.
        return read.Model is not { } m
            ? string.Join("; ", read.Errors.Select(e => e.Path + " " + e.Constraint))
            : string.Create(CultureInfo.InvariantCulture, $"{m.MassSi:R} {m.ChargeSi:R} {m.SourcePosition} {m.SourceDirection} {m.AccelerationPotentialSi:R} {m.EnergyFraction:R} {m.DetectorPoint} {m.DetectorNormal} {m.DetectorRadiusSi:R} {m.MaximumFlightTimeSi:R} {m.Gas} {m.Mobility} {m.DensityGrid} {m.Cloud} {string.Join(", ", m.Species)} {string.Join(", ", m.Fields.Select(f => JsonSerializer.Serialize<object>(f, Whole)))}");
    }

    /// <summary>
    /// A flight takes as long as the root of the mass, which is arithmetic; the model is not touched, and the study
    /// written makes the same scan again.
    /// </summary>
    [Fact]
    public void AScanOverTheMassGoesAsItsRoot()
    {
        var model = Model();
        var before = File.ReadAllText(model);
        string[] line = ["scan", model, "--parameter", "ion/massToCharge", "--from", "125", "--to", "2000", "--points", "4", "--figure", "flightTime"];

        Assert.Equal(0, Program.Main(line));

        var scan = Stored<ScanOutcome>("reflectron-ion-massToCharge-flightTime.scan.json");
        Assert.Equal(("ion/massToCharge", "Da"), (scan.Parameter, scan.Unit));
        Assert.All(scan.Points, p => Assert.Equal(scan.Nominal!.Value * Math.Sqrt(p.Value / 500.0), p.FigureOfMerit!.Value, 1e-8));
        Assert.Equal(before, File.ReadAllText(model));
        Assert.Equal(0, Program.Main(["verify", _root]));

        var stored = Path.Combine(_root, "results", "reflectron-ion-massToCharge-flightTime.scan.json");
        var first = File.ReadAllText(stored);
        File.Delete(stored);

        var study = Path.Combine(_root, "studies", "reflectron-ion-massToCharge-flightTime.json");
        Assert.Equal(0, Program.Main(["scan", study]));
        Assert.Equal(first, File.ReadAllText(stored));

        // The cost is asked of the same model the scan flies.
        Assert.Equal(4, EstimateCommand.ForStudy(study, calibrate: false).Study!.Evaluations);

        var plot = PlotCommand.Read(stored);
        Assert.Equal(("m/z", "Da", "flight time against m/z"), (plot.X.Label, plot.X.Unit, plot.Title));

        // With the slash an error's path starts with, it is the same setting and the same study.
        Assert.Equal(0, Program.Main([.. line.Select(a => a == "ion/massToCharge" ? "/ion/massToCharge" : a)]));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "studies"), "*mass*"));
    }

    /// <summary>The other three studies take one too, by itself and with a parameter.</summary>
    [Fact]
    public void EveryStudyTakesASetting()
    {
        var model = Model();

        // Twice the time is four times the mass.
        Assert.Equal(0, Program.Main(["boundary", model, "--parameter", "ion/massToCharge", "--from", "600", "--to", "4000", "--figure", "flightTime", "--threshold", "20.361011436"]));
        var edge = Stored<BoundaryOutcome>("reflectron-edge-ion-massToCharge-flightTime.boundary.json");
        Assert.InRange(2000.0, edge.Boundary!.Uncertainty.Lower - 0.01, edge.Boundary.Uncertainty.Upper + 0.01);

        Assert.Equal(0, Program.Main(["optimize", model, "--parameter", "ion/massToCharge", "--from", "300", "--to", "4000", "--figure", "flightTime", "--target", "20.361011436"]));
        var best = Stored<OptimizeOutcome>("reflectron-best-ion-massToCharge-flightTime.optimize.json");
        Assert.Equal(2000.0, best.Best["ion/massToCharge"].Value, 1.0);
        Assert.Equal("Da", best.Best["ion/massToCharge"].Unit);

        var both = StudyCommand.Optimize(
            model,
            new OptimizeRequest("turningDepth", 45.0, 75.0, "flightTime") { Target = 20.0, Also = [new SearchedParameter("ion/massToCharge", 300.0, 4000.0)] },
            new ProjectLayout(_root));
        Assert.Equal(["ion/massToCharge", "turningDepth"], both.Best.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(20.0, both.Objective.Value, 0.01);

        // A half-percent of the mass either way is a quarter percent of the time.
        var sweep = StudyCommand.Sweep(
            model, new SweepRequest([new ParameterTolerance("ion/massToCharge", 2.5)], "flightTime", 20), new ProjectLayout(_root));
        Assert.Equal(20, sweep.Succeeded);
        Assert.Equal(sweep.Nominal * 0.0025, Assert.Single(sweep.Sensitivity).Swing, 1e-3);
    }

    /// <summary>
    /// An ion at rest in no field is let go when the pulse comes, so it arrives as much later as the phase before is longer. That is
    /// arithmetic. The setting every phase gives a value of its own is not one to vary: a scan of it was a flat line, with no word of why.
    /// </summary>
    [Fact]
    public void APulseIsDelayedByAScan()
    {
        var model = Path.Combine(_root, "models", "pulse.json");
        Assert.Equal(0, Program.Main(["new", model, "--from-template", "empty-flat-box"]));
        Assert.Equal(0, Program.Main(["outline", model, "--set", "plateCenterX=2", "--set", "plateSizeX=2", "--set", "plateCenterY=0", "--set", "plateSizeY=30",
            "--set", "source/position/x=10", "--set", "source/accelerationPotential=0"]));
        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "1", "--name", "wait", "--hold", "platePotential=0"]));
        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "1", "--name", "push", "--hold", "platePotential=500"]));

        var layout = new ProjectLayout(_root);
        var delayed = StudyCommand.Scan(model, new ScanRequest("sequence/0/duration", 1.0, 5.0, "flightTime", 3), layout);

        Assert.Equal("us", delayed.Unit);
        Assert.All(delayed.Points, p => Assert.Equal(delayed.Points[0].FigureOfMerit!.Value + p.Value - 1.0, p.FigureOfMerit!.Value, 1e-6));

        var pushed = StudyCommand.Scan(model, new ScanRequest("sequence/1/set/platePotential", 500.0, 1000.0, "flightTime", 2), layout);
        Assert.True(pushed.Points[1].FigureOfMerit < pushed.Points[0].FigureOfMerit - 1.0);

        var refused = Assert.Throws<EinzelException>(
            () => StudyCommand.Scan(model, new ScanRequest("platePotential", 100.0, 200.0, "flightTime", 2), layout)).Error;
        Assert.Contains("every phase gives 'platePotential' a value of its own", refused.Constraint, StringComparison.Ordinal);
        Assert.Contains("sequence/0/duration, sequence/0/set/platePotential, sequence/1/duration", refused.Suggestion, StringComparison.Ordinal);
        Assert.DoesNotContain(" platePotential", refused.Suggestion, StringComparison.Ordinal);

        // In a phase's own name where it has one; from the place alone there is only its number.
        Assert.Equal(
            ["length of wait", "plate potential in wait", "length of push", "plate potential in push"],
            OutlineCommand.Execute(model).Settings.Where(s => s.Group == ModelSettings.Phases).Select(s => s.Label));

        // Left to the model in one phase, it is used there.
        Assert.Equal(["platePotential"], OutlineCommand.Execute(model).Parameters.Where(p => p.HeldByPhases).Select(p => p.Name));
        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "1", "--name", "after"]));
        Assert.Equal(0, Program.Main(["phase", "set", model, "--phase", "after", "--hold", "platePotential=none"]));
        Assert.DoesNotContain(OutlineCommand.Execute(model).Parameters, p => p.HeldByPhases);
    }

    /// <summary>
    /// A study file of a parameter the phases give every value of is refused like a described one, whichever of the four it is, in a dry run too, and wherever
    /// the timeline is written. It ran, and answered with the same figure at every point.
    /// </summary>
    [Theory]
    [InlineData("scan", "\"scan\": { \"parameter\": \"appliedVolts\", \"from\": 100, \"to\": 200, \"unit\": \"V\", \"points\": 2 }")]
    [InlineData("boundary", "\"boundary\": { \"parameter\": \"appliedVolts\", \"from\": 100, \"to\": 200, \"unit\": \"V\", \"threshold\": 1 }")]
    [InlineData("sweep", "\"channels\": [{ \"parameter\": \"appliedVolts\", \"halfWidth\": 1, \"unit\": \"V\" }], \"draws\": 2")]
    [InlineData("optimize", "\"variables\": [{ \"parameter\": \"appliedVolts\", \"minimum\": 100, \"maximum\": 200, \"unit\": \"V\" }]")]
    public void AStudyFileOfWhatThePhasesHoldIsRefused(string verb, string what)
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        var model = Path.Combine(_root, "models", "staged.json");
        Assert.Equal(0, Program.Main(["new", model, "--from-example", "sequenced-extraction"]));
        Assert.Equal(["appliedVolts"], OutlineCommand.Execute(model).Parameters.Where(p => p.HeldByPhases).Select(p => p.Name));

        var study = Path.Combine(_root, "studies", "staged.json");
        File.WriteAllText(study, $$"""{ "model": "../models/staged.json", "figureOfMerit": "flightTime", {{what}} }""");

        foreach (var dry in new[] { true, false })
        {
            var error = new StringWriter();
            var was = Console.Error;

            try
            {
                Console.SetError(error);
                Assert.NotEqual(0, Program.Main(dry ? [verb, study, "--dry-run"] : [verb, study]));
            }
            finally
            {
                Console.SetError(was);
            }

            Assert.Contains("every phase gives 'appliedVolts' a value of its own", error.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>What a phase sets has the limits of the setting it sets, in the unit the phase says it in.</summary>
    [Fact]
    public void AValueInAPhaseHasTheSettingsLimits()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(DeviceTemplates.Read("empty-flat-box"))!;
        (root["parameters"]!["platePotential"]!["minimum"], root["parameters"]!["platePotential"]!["maximum"]) = (-2000, 3000);
        root["sequence"] = System.Text.Json.Nodes.JsonNode.Parse(
            """[{"duration": {"value": 1, "unit": "us"}, "set": {"platePotential": {"value": 1, "unit": "kV"} }, "ramp": {"platePotential": {"value": 5, "unit": "V"} } }]""");

        var document = ModelJson.Parse(root.ToJsonString());
        var settings = ModelSettings.Of(document, null).Where(s => s.Path.EndsWith("platePotential", StringComparison.Ordinal)).ToList();

        Assert.Equal([(-2.0, 3.0), (-2000.0, 3000.0)], settings.Select(s => (s.Minimum!.Value, s.Maximum!.Value)));

        var varied = ModelSettings.Varying(document, ["sequence/0/set/platePotential"]).Parameters!["sequence/0/set/platePotential"];
        Assert.Equal((-2.0, 3.0), (varied.Minimum!.Value, varied.Maximum!.Value));
    }

    /// <summary>A ramp goes from where a setting stood, so the model's own value is used however many phases ramp it.</summary>
    [Fact]
    public void WhatEveryPhaseRampsIsStillTheModelsToSet()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(DeviceTemplates.Read("empty-flat-box"))!;
        root["sequence"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"duration": {"value": 1, "unit": "us"}, "ramp": {"platePotential": {"value": 5, "unit": "V"} } }]""");

        Assert.Empty(ModelSettings.HeldByEveryPhase(ModelJson.Parse(root.ToJsonString())));
    }

    /// <summary>
    /// A setting every phase gives a value of its own and the ions come from as well is one to vary: the ions set off with the model's own
    /// value. A scan of it was refused as one that would change nothing.
    /// </summary>
    [Fact]
    public void WhatTheIonsComeFromIsTheModelsToSetWhateverThePhasesDo()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(DeviceTemplates.Read("empty-flat-box"))!;
        root["sequence"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"duration": {"value": 1, "unit": "us"}, "set": {"platePotential": {"value": 5, "unit": "V"} } }]""");

        Assert.Equal(["platePotential"], ModelSettings.HeldByEveryPhase(ModelJson.Parse(root.ToJsonString())));

        root["parameters"]!["twice"] = System.Text.Json.Nodes.JsonNode.Parse("""{"expression": "platePotential * 2", "unit": "V"}""");
        root["source"]!["accelerationPotential"] = System.Text.Json.Nodes.JsonNode.Parse("""{"expression": "twice"}""");

        Assert.Empty(ModelSettings.HeldByEveryPhase(ModelJson.Parse(root.ToJsonString())));
    }

    /// <summary>A formula in a phase is refused as it was: only a study's own name for the number is read there.</summary>
    [Theory]
    [InlineData("duration", "holdTime")]
    [InlineData("set", "plateSizeX")]
    [InlineData("ramp", "plateSizeX")]
    public void AFormulaInAPhaseIsStillRefused(string where, string formula)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(DeviceTemplates.Read("empty-flat-box"))!;
        var written = $$"""{"expression": "{{formula}}" }""";

        root["parameters"]!["holdTime"] = System.Text.Json.Nodes.JsonNode.Parse("""{"value": 1, "unit": "us"}""");
        root["sequence"] = System.Text.Json.Nodes.JsonNode.Parse(where == "duration"
            ? $$"""[{"duration": {{written}} }]"""
            : $$"""[{"duration": {"value": 1, "unit": "us"}, "{{where}}": {"platePotential": {{written}} } }]""");

        var errors = ModelValidator.Validate(ModelJson.Parse(root.ToJsonString()), null, null).Errors;
        Assert.Contains(errors, e => e.Path.StartsWith("/sequence/0/" + where, StringComparison.Ordinal));
    }

    /// <summary>What is not a value along a range is refused before anything is written, with what can be varied.</summary>
    /// <param name="setting">What was asked for.</param>
    /// <param name="why">What the refusal says.</param>
    [Theory]
    [InlineData("ion/chargeNumber", "is not a value along a range")]
    [InlineData("source/cloud/temperature", "or the model does not give it")]
    [InlineData("source/accelerationPotential", "worked out as 'acceleration'")]
    [InlineData("ion/weight", "has no parameter or setting 'ion/weight'")]
    [InlineData("weight", "has no parameter or setting 'weight'")]
    public void WhatCannotBeVariedIsRefused(string setting, string why)
    {
        var model = Model();
        var refused = Assert.Throws<EinzelException>(
            () => StudyCommand.Scan(model, new ScanRequest(setting, 1.0, 2.0, "flightTime", 3), new ProjectLayout(_root)));

        Assert.Contains(why, refused.Error.Constraint, StringComparison.Ordinal);
        Assert.Contains("turningDepth, capPotential, acceleration, ion/massToCharge, source/position/x", refused.Error.Suggestion, StringComparison.Ordinal);
        Assert.DoesNotContain("chargeNumber", refused.Error.Suggestion, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "studies"), "*.json"));

        // In a study somebody wrote, too.
        var study = Path.Combine(_root, "studies", "by-hand.json");
        File.WriteAllText(study, $$"""
            { "schemaVersion": "0.1", "model": "../models/reflectron.json", "figureOfMerit": "flightTime",
              "scan": { "parameter": "{{setting}}", "from": 1, "to": 2, "points": 3, "unit": "Da" } }
            """);
        Assert.NotEqual(0, Program.Main(["scan", study]));

        // Refused for what it is, and not for what went wrong further in.
        var said = Assert.Throws<EinzelException>(() => StudyCommand.Scan(study, new ProjectLayout(_root))).Error;
        output.WriteLine($"{said.Constraint} - {said.Suggestion}");
        Assert.True(
            said.Constraint.Contains("not a value along a range", StringComparison.Ordinal)
            || said.Constraint.Contains("works this out as", StringComparison.Ordinal)
            || said.Constraint.Contains("has no setting of this name", StringComparison.Ordinal)
            || !setting.Contains('/', StringComparison.Ordinal),
            said.Constraint);
    }

    /// <summary>An energy offset is varied too, and a free flight takes one over the root of the energy, which is arithmetic.</summary>
    [Fact]
    public void AScanOverTheEnergyGoesAsOneOverItsRoot()
    {
        var path = Path.Combine(_root, "models", "free.json");
        ProjectCommands.New(path, "example", "free-flight", dryRun: false);

        var scan = StudyCommand.Scan(path, new ScanRequest("source/energyFraction", -0.19, 0.44, "flightTime", 4), new ProjectLayout(_root)).Points;

        Assert.All(scan, p => Assert.Equal(scan[0].FigureOfMerit!.Value * Math.Sqrt(0.81 / (1.0 + p.Value)), p.FigureOfMerit!.Value, scan[0].FigureOfMerit!.Value * 1e-9));
    }

    /// <summary>A share is a number or a formula, reads back as it was written, and anything else is refused with what it may be.</summary>
    [Fact]
    public void AShareIsANumberOrAFormula()
    {
        var text = ExampleModels.Read("free-flight");
        CompiledModel? With(string written, out IReadOnlyList<Core.Errors.EinzelError> errors)
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(text)!.AsObject();
            root["parameters"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "off": { "value": 0.02, "unit": "1" }, "long": { "value": 2, "unit": "mm" }, "none": { "value": 0, "unit": "1" } }""");
            root["source"]!["energyFraction"] = System.Text.Json.Nodes.JsonNode.Parse(written);

            var document = ModelJson.Parse(root.ToJsonString());
            Assert.Equal(document.Source!.EnergyFraction, ModelJson.Parse(ModelJson.Write(document)).Source!.EnergyFraction);

            var read = ModelValidator.Validate(document);
            errors = read.Errors;

            return read.Model;
        }

        Assert.Equal(0.03, With("0.03", out _)!.EnergyFraction);
        Assert.Equal(0.05, With("""{ "expression": "off * 2 + 0.01" }""", out _)!.EnergyFraction, 1e-15);

        foreach (var wrong in new[] { "long", "nothing", "off / none", "-1 - off" })
        {
            Assert.Null(With($$"""{ "expression": "{{wrong}}" }""", out var errors));
            Assert.Equal("/source/energyFraction", Assert.Single(errors).Path);
        }

        foreach (var wrong in new[] { "\"3 %\"", "{}", """{ "value": 0.03, "unit": "1" }""", """{ "expression": 3 }""", """{ "formula": "off" }""" })
        {
            var refused = Assert.Throws<EinzelException>(() => With(wrong, out _)).Error;

            Assert.Equal("/source/energyFraction", refused.Path);
            Assert.Contains(RatioValueConverter.Forms, refused.Constraint, StringComparison.Ordinal);
            Assert.Contains("0.01", refused.Suggestion, StringComparison.Ordinal);
        }
    }

    /// <summary>A setting has the least value the window's own box holds it to, so a scan past it is warned of before it is run.</summary>
    [Fact]
    public void ASettingKeepsItsLeastValueInAStudy()
    {
        var model = Model();
        File.WriteAllText(model, File.ReadAllText(model).Replace(
            "\"source\": {", "\"source\": { \"cloud\": { \"ions\": 8, \"temperature\": { \"value\": 300, \"unit\": \"K\" } },", StringComparison.Ordinal));

        ScanOutcome Over(double from) => StudyCommand.Scan(model, new ScanRequest("source/cloud/temperature", from, 400.0, "transmission", 3), new ProjectLayout(_root));

        var past = Over(-200.0);
        foreach (var w in past.Warnings)
        {
            output.WriteLine($"{w.Code}: {w.Message}");
        }

        Assert.Contains(past.Warnings, w => w.Code == "scan.outside-declared-bounds");
        Assert.DoesNotContain(Over(100.0).Warnings, w => w.Code == "scan.outside-declared-bounds");
    }

    /// <summary>A setting has a name a person would use, from its place alone; a parameter's is its own.</summary>
    [Fact]
    public void ASettingIsLabeledFromItsName()
    {
        Assert.Equal("m/z", ModelSettings.LabelOf("ion/massToCharge"));
        Assert.Equal("m/z of ion 2", ModelSettings.LabelOf("species/1/massToCharge"));
        Assert.Equal("gas pressure", ModelSettings.LabelOf("transport/gas/pressure"));
        Assert.Equal("collision cross section", ModelSettings.LabelOf("transport/gas/crossSection"));
        Assert.Equal("random draw", ModelSettings.LabelOf("source/cloud/seed"));
        Assert.Equal("random collisions", ModelSettings.LabelOf("transport/gas/seed"));
        Assert.Equal("mobility holds up to", ModelSettings.LabelOf("transport/mobility/validToTownsend"));
        Assert.Equal("clock starts at", ModelSettings.LabelOf("source/recorded/timeZero"));
        Assert.Equal("start y", ModelSettings.LabelOf("source/recorded/position/y"));
        Assert.Equal("turn of the ions", ModelSettings.LabelOf("source/recorded/rotate/1/halfTurns"));
        Assert.Equal("length of phase 2", ModelSettings.LabelOf("sequence/1/duration"));
        Assert.Equal("gate potential in phase 1", ModelSettings.LabelOf("sequence/0/set/gatePotential"));
        Assert.Equal("gate potential at the end of phase 1", ModelSettings.LabelOf("sequence/0/ramp/gatePotential"));
        Assert.Equal("boreRadius", ModelSettings.LabelOf("boreRadius"));
        Assert.Equal("ext/other", ModelSettings.LabelOf("ext/other"));

        // Every one of every template has one.
        foreach (var name in DeviceTemplates.Names())
        {
            Assert.All(
                ModelSettings.Of(ModelJson.Parse(DeviceTemplates.Read(name)), null),
                s => Assert.True(s.Path != ModelSettings.LabelOf(s.Path), s.Path));
        }
    }

    /// <summary>
    /// A setting nothing reads may be past the least it is listed with, and a study of something else is not refused for it
    /// - nor is it for being varied itself, which is where the least is held to.
    /// </summary>
    [Fact]
    public void ASettingNothingReadsStopsNoStudy()
    {
        var model = Model();
        File.WriteAllText(model, File.ReadAllText(model).Replace(
            "\"transport\": {",
            """
            "transport": { "gas": { "model": "langevin", "mass": { "value": 28, "unit": "Da" }, "temperature": { "value": 300, "unit": "K" },
              "pressure": { "value": 1e-6, "unit": "mbar" }, "polarizability": { "value": 1.74, "unit": "angstrom^3" }, "crossSection": { "value": -250, "unit": "angstrom^2" } },
            """,
            StringComparison.Ordinal));

        Assert.Equal(0, Program.Main(["validate", model]));

        var layout = new ProjectLayout(_root);
        Assert.Empty(StudyCommand.Scan(model, new ScanRequest("ion/massToCharge", 400, 600, "flightTime", 3), layout, dryRun: true).Points);
        Assert.Empty(StudyCommand.Sweep(model, new SweepRequest([new ParameterTolerance("transport/gas/temperature", 1)], "flightTime", 5), layout, dryRun: true).Drawn);

        var refused = Assert.Throws<EinzelException>(
            () => StudyCommand.Scan(model, new ScanRequest("transport/gas/crossSection", 100, 200, "flightTime", 3), layout, dryRun: true)).Error;
        Assert.Contains("crossSection", refused.Path, StringComparison.Ordinal);
    }

    /// <summary>A setting has one name, whichever of its two spellings it is asked for by, in a command and in a study file.</summary>
    [Fact]
    public void ASlashBeforeASettingIsNotAnotherSetting()
    {
        var model = Model();
        Assert.Equal(0, Program.Main(["sweep", model, "--tolerance", "/ion/massToCharge=0.1", "--figure", "flightTime", "--draws", "4", "--dry-run"]));
        Assert.Equal(1, Program.Main(["sweep", model, "--tolerance", "/ion/massToCharge=0.1", "--tolerance", "ion/massToCharge=0.2", "--figure", "flightTime", "--draws", "4", "--dry-run"]));

        var study = Path.Combine(_root, "studies", "twice.json");
        File.WriteAllText(
            study,
            """
            { "schemaVersion": "0.1", "name": "one setting twice", "model": "../models/reflectron.json", "figureOfMerit": "flightTime",
              "scan": { "parameter": "/ion/massToCharge", "from": 400, "to": 600, "unit": "Da", "points": 3,
                        "against": { "parameter": "ion/massToCharge", "from": 400, "to": 600, "unit": "Da", "points": 3 } } }
            """);
        Assert.Equal("/scan/against/parameter", Assert.Throws<EinzelException>(() => StudyCommand.Scan(study, new ProjectLayout(_root), dryRun: true)).Error.Path);
    }
}
