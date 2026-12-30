using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>What a model gives outside its parameters - its ion, its gas, its flight - listed and set by name.</summary>
/// <remarks>
/// Twenty of the twenty-five shipped instruments write the ion's m/z where it is used, so no parameter changes it, and
/// somebody with the window alone could not ask what another ion does.
/// </remarks>
public sealed class ModelSettingsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-model-settings", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string New(string from, string name)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, name + ".json");
        Assert.Equal(0, Program.Main(["new", path, from, name]));
        return path;
    }

    private string Lens() => New("--from-example", "einzel-lens");

    private static SettingOutline Setting(string path, string name, string? text = null) =>
        OutlineCommand.Execute(path, text).Settings.Single(s => s.Path == name);

    private static string Sets(string text, params (string Path, string Value)[] sets) =>
        sets.Aggregate(text, (now, s) => ModelSettings.With(now, s.Path, s.Value));

    /// <summary>Every shipped instrument says which ion flies in it.</summary>
    [Fact]
    public void EveryTemplateListsItsIon()
    {
        foreach (var template in DeviceTemplates())
        {
            var path = New("--from-template", template);
            var settings = OutlineCommand.Execute(path).Settings;

            Assert.Contains(settings, s => s.Label.StartsWith("m/z", StringComparison.Ordinal));
            Assert.Contains(settings, s => s.Path == "transport/gas/model");
            Assert.Contains(settings, s => s.Path == "transport/maximumFlightTime");
        }
    }

    /// <summary>
    /// Whatever a shipped instrument lists as settable can be set, reads back as set, and is journaled as a command that
    /// makes the very same document.
    /// </summary>
    [Fact]
    public void WhatIsListedCanBeSetAndSpelledAsACommand()
    {
        var tried = 0;

        foreach (var template in DeviceTemplates())
        {
            var path = New("--from-template", template);
            var text = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));

            foreach (var setting in OutlineCommand.Execute(path).Settings.Where(s => s.Editable))
            {
                foreach (var value in setting.Choices ?? [Other(setting)])
                {
                    var edited = ModelSettings.With(text, setting.Path, value);
                    var now = Setting(path, setting.Path, edited);

                    // A place written as formulas has the number in a parameter, which the row then names.
                    var reads = now.Choice
                        ?? now.Value?.ToString("R", CultureInfo.InvariantCulture)
                        ?? ModelJson.Parse(edited).Parameters![now.Expression!].Value!.Value.ToString("R", CultureInfo.InvariantCulture);

                    Assert.Equal(value, reads);

                    var sets = OutlineCommand.SetsBetween(text, edited);
                    Assert.True(sets is not null, $"{template}: no command sets {setting.Path} to {value}");

                    var again = sets.Aggregate(text, (t, s) => OutlineCommand.With(path, s.Name, s.Value, t));
                    Assert.Equal(edited, again);

                    // And back, which is what an undo is journaled as.
                    if (now.Expression is null)
                    {
                        var back = OutlineCommand.SetsBetween(edited, text);
                        Assert.True(back is not null, $"{template}: no command puts {setting.Path} back from {value}");
                    }

                    tried++;
                }
            }
        }

        output.WriteLine($"{tried} settings");
        Assert.True(tried > 300);
    }

    private static string Other(SettingOutline s) =>
        s.Whole ? ((s.Value ?? 1.0) + 2.0).ToString("R", CultureInfo.InvariantCulture)
            : ((s.Value ?? 1.0) == 0.0 ? 0.25 : (s.Value ?? 1.0) * 1.5).ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A gas chosen, with what is offered to go with it, is a gas a run takes.</summary>
    [Theory]
    [InlineData("transport/gas/model", "hardSphere", 3)]
    [InlineData("transport/gas/model", "langevin", 3)]
    [InlineData("transport/spaceCharge", "direct", 3)]
    [InlineData("transport/spaceCharge", "pic", 3)]
    [InlineData("transport/gas/model", "none", 0)]
    public void AChoiceIsMadeWithWhatItNeeds(string setting, string word, int more)
    {
        var path = Lens();
        var text = File.ReadAllText(path);
        var with = ModelSettings.ToGoWith(text, setting, word);

        Assert.Equal(more, with.Count);

        // The choice alone is refused where it needs anything, so none of these is there for nothing.
        Assert.Equal(more == 0, OutlineCommand.Execute(path, ModelSettings.With(text, setting, word)).Valid);

        var edited = Sets(text, [(setting, word), .. with]);
        var outcome = OutlineCommand.Execute(path, edited);

        Assert.True(outcome.Valid, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        Assert.Empty(ModelSettings.ToGoWith(edited, setting, word));
    }

    /// <summary>
    /// A density is chosen with the gas it needs and a region that ends at the detector, and ions that pushed on each other still
    /// do. Chosen back, the ions fly again.
    /// </summary>
    [Theory]
    [InlineData("empty-round-box", "maxX", 95.0)]
    [InlineData("empty-flat-box", "maxX", 95.0)]
    [InlineData("einzel-lens", "maxX", null)]
    public void ADensityIsChosenWithWhatItNeeds(string template, string side, double? at)
    {
        var path = New("--from-template", template);
        var text = File.ReadAllText(path);
        text = Sets(text, [("transport/spaceCharge", "direct"), .. ModelSettings.ToGoWith(text, "transport/spaceCharge", "direct")]);

        var with = ModelSettings.ToGoWith(text, "transport/mode", "diffusion");
        var edited = Sets(text, [("transport/mode", "diffusion"), .. with]);
        var outcome = OutlineCommand.Execute(path, edited);

        Assert.True(outcome.Valid, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        Assert.Empty(ModelSettings.ToGoWith(edited, "transport/mode", "diffusion"));
        Assert.Contains(with, w => w == ("transport/spaceCharge", "meanField"));

        if (at is { } edge)
        {
            Assert.Equal(edge, outcome.Settings.Single(s => s.Path == "transport/densityGrid/" + side).Value);
        }

        // The choices that mean nothing to a density are not offered for one.
        Assert.Equal(["none", "meanField"], outcome.Settings.Single(s => s.Path == "transport/spaceCharge").Choices!);

        var back = Sets(edited, [("transport/mode", "trajectory"), .. ModelSettings.ToGoWith(edited, "transport/mode", "trajectory")]);
        Assert.True(OutlineCommand.Execute(path, back).Valid);
    }

    /// <summary>A phase that says how it follows the ions goes on in that way, so the push between them that it can use is left as it is.</summary>
    [Theory]
    [InlineData("diffusion", "meanField", "trajectory")]
    [InlineData("trajectory", "direct", "diffusion")]
    public void ThePushAPhaseCanUseIsLeft(string was, string push, string becomes)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(CatalogCommand.Read("template", "tims-tandem"))!;
        root["transport"]!["mode"] = was;
        root["transport"]!["spaceCharge"] = push;

        bool Changes() => ModelSettings.ToGoWith(root.ToJsonString(), "transport/mode", becomes).Any(w => w.Path == "transport/spaceCharge");

        Assert.True(Changes());
        root["sequence"]![0]!["mode"] = was;
        Assert.False(Changes());
    }

    /// <summary>
    /// A detector above or below the beam ends the region on that side, at the number that was typed. The region is not among
    /// the settings until something is followed in it.
    /// </summary>
    [Theory]
    [InlineData("-1", 13.1, "maxY")]
    [InlineData("1", -13.1, "minY")]
    public void TheRegionEndsAtADetectorAcrossTheBeam(string faces, double at, string side)
    {
        var path = New("--from-template", "empty-flat-box");
        var y = at.ToString("R", CultureInfo.InvariantCulture);
        var text = Sets(
            ParameterCommand.Free(path, "detectorX", 50).Text,
            ("detector/normal/y", faces), ("detector/normal/x", "0"), ("detector/planePoint/y", y));

        Assert.DoesNotContain(OutlineCommand.Execute(path, text).Settings, s => s.Path.StartsWith("transport/densityGrid", StringComparison.Ordinal));

        var with = ModelSettings.ToGoWith(text, "transport/mode", "diffusion");
        Assert.Contains(("transport/densityGrid/" + side, y), with);
        Assert.Contains(("transport/densityGrid/maxX", "100"), with);
        Assert.True(OutlineCommand.Execute(path, Sets(text, [("transport/mode", "diffusion"), .. with])).Valid);
    }

    /// <summary>
    /// The length of the long steps goes with choosing them, since the short ones are refused with it. A gas chosen again for a
    /// density is one it can be followed in.
    /// </summary>
    [Fact]
    public void WhatADensityNeedsFollowsItsOtherChoices()
    {
        var path = New("--from-template", "empty-round-box");
        var text = File.ReadAllText(path);
        text = Sets(text, [("transport/mode", "diffusion"), .. ModelSettings.ToGoWith(text, "transport/mode", "diffusion")]);

        foreach (var (word, gain) in new[] { ("explicit", "none"), ("implicit", "64") })
        {
            var with = ModelSettings.ToGoWith(text, "transport/densityStep/scheme", word);
            Assert.Equal([("transport/densityStep/gain", gain)], with);

            text = Sets(text, [("transport/densityStep/scheme", word), .. with]);
            Assert.True(OutlineCommand.Execute(path, text).Valid);
        }

        // Taken out, the region has no values to list, and is still there to be given some.
        var without = ModelSettings.With(text, "transport/densityGrid", "none");
        Assert.DoesNotContain(OutlineCommand.Execute(path, without).Settings, s => s.Path.StartsWith("transport/densityGrid", StringComparison.Ordinal));
        Assert.Contains("\"maxX\"", ModelSettings.With(without, "transport/densityGrid/maxX", "95"), StringComparison.Ordinal);

        text = ModelSettings.With(text, "transport/gas", "none");
        Assert.Contains(("transport/gas/pressure", "1"), ModelSettings.ToGoWith(text, "transport/gas/model", "hardSphere"));
    }

    /// <summary>
    /// The density chosen is one a run follows in seconds, with a packet wide enough for its mesh. Nothing arrives: in a still gas at a millibar an ion does not coast over the electrode's hill.
    /// </summary>
    [Theory]
    [InlineData("empty-round-box")]
    [InlineData("empty-flat-box")]
    public void TheDensityChosenIsOneARunFollows(string template)
    {
        var path = New("--from-template", template);
        var text = File.ReadAllText(path);

        File.WriteAllText(path, Sets(text, [("transport/mode", "diffusion"), .. ModelSettings.ToGoWith(text, "transport/mode", "diffusion")]));

        var run = RunCommand.Execute(path, PlotCommand.ProjectOf(path), exportVtu: false, DateTimeOffset.UnixEpoch).Run!;

        output.WriteLine($"{template}: {string.Join(", ", run.FlightTime.Warnings.Select(w => w.Code))}");
        Assert.Equal("DensityEvolved", run.Outcome);
        Assert.Equal(0.0, run.Diffusion!.Transmission, 1e-3);
        Assert.DoesNotContain(run.FlightTime.Warnings, w => w.Code == "diffusion.implicit-unconverged");

        // More than the four cells below which a run says its width is the mesh's. What the field then squeezes it to is the instrument's.
        var settings = OutlineCommand.Execute(path).Settings.ToDictionary(s => s.Path, s => s.Value);
        Assert.True(settings["source/cloud/longitudinalSpread"] > 4.0 * settings["transport/densityGrid/maxX"] / settings["transport/densityGrid/intervalsX"]);
    }

    /// <summary>A model that has a pressure keeps it when the kind of gas is changed.</summary>
    [Fact]
    public void WhatTheModelAlreadyGivesIsNotReplaced()
    {
        var text = Sets(
            File.ReadAllText(Lens()),
            ("transport/gas/model", "hardSphere"), ("transport/gas/pressure", "2E-05"),
            ("transport/gas/mass", "4.0026"), ("transport/gas/crossSection", "90"));

        Assert.Equal(["transport/gas/polarizability"], ModelSettings.ToGoWith(text, "transport/gas/model", "langevin").Select(s => s.Path));
    }

    /// <summary>
    /// What is drawn at random, when the ions start, their offset in energy and how a mobility changes are settings where they do something,
    /// and are not listed where they would do nothing.
    /// </summary>
    [Fact]
    public void WhatIsDrawnAndWhenAreSettingsWhereTheyCount()
    {
        var one = File.ReadAllText(Lens());
        List<string> Listed(string text) => [.. ModelSettings.Of(ModelJson.Parse(text), null).Select(s => s.Path)];

        // One ion is flown from the middle at zero, in vacuum, and is one ion whether or not a cloud says so.
        Assert.Contains("source/energyFraction", Listed(one));
        Assert.DoesNotContain(Listed(one), p => p.EndsWith("/seed", StringComparison.Ordinal) || p.EndsWith("/birthWindow", StringComparison.Ordinal));
        one = Sets(one, ("source/cloud/ions", "1"));
        Assert.NotNull(ModelJson.Parse(one).Source!.Cloud);
        Assert.DoesNotContain(Listed(one), p => p.EndsWith("/seed", StringComparison.Ordinal) || p.EndsWith("/birthWindow", StringComparison.Ordinal));

        var many = Sets(one, ("source/cloud/ions", "20"), ("source/cloud/seed", "7"), ("source/cloud/birthWindow", "0.5"), ("source/energyFraction", "-0.03"));
        var cloud = Model(many);
        Assert.Equal((7, 0.5e-6), (cloud.Cloud.Seed, Math.Round(cloud.Cloud.BirthWindowSeconds, 12)));
        Assert.Equal(-0.03, cloud.EnergyFraction);

        var gas = Sets(many, [("transport/gas/model", "hardSphere"), .. ModelSettings.ToGoWith(many, "transport/gas/model", "hardSphere")]);
        Assert.Contains("transport/gas/seed", Listed(gas));

        // What is not written shows what the run would use.
        double? Shown(string text, string path) => ModelSettings.Of(ModelJson.Parse(text), null).Single(s => s.Path == path).Value;
        Assert.Equal(Model(gas).Gas!.Seed, Shown(gas, "transport/gas/seed"));
        var fresh = Sets(one, ("source/cloud/ions", "20"));
        Assert.Equal(Model(fresh).Cloud.Seed, Shown(fresh, "source/cloud/seed"));
        Assert.Equal(3, Model(Sets(gas, ("transport/gas/seed", "3"))).Gas!.Seed);

        // A mobility worked out from the gas has nowhere to say how it changes, and one given has.
        Assert.DoesNotContain(Listed(gas), p => p.Contains("mobility", StringComparison.Ordinal));
        var tube = File.ReadAllText(New("--from-example", "drift-tube-diffusion"));
        Assert.Equal(-1e-4, Model(Sets(tube, ("transport/mobility/alpha", "-0.0001"))).Mobility!.Alpha);
        Assert.Equal(20.0, Model(Sets(tube, ("transport/mobility/validToTownsend", "20"))).Mobility!.ValidToTownsend);
        Assert.DoesNotContain("transport/gas/seed", Listed(tube));
        var derived = (JsonObject)JsonNode.Parse(tube)!;
        Assert.True(((JsonObject)derived["transport"]!).Remove("mobility"));
        Assert.Contains("transport/mobility/zeroField", Listed(derived.ToJsonString()));
        Assert.DoesNotContain("transport/mobility/alpha", Listed(derived.ToJsonString()));
    }

    private static Einzel.Core.Model.CompiledModel Model(string text)
    {
        var read = Einzel.Core.Model.ModelValidator.Validate(ModelJson.Parse(text));
        Assert.True(read.IsValid, string.Join("\n", read.Errors));

        return read.Model!;
    }

    /// <summary>
    /// A number with no unit says what it is a number of, but for a count and a part of a direction, whose names do, and a mobility's
    /// coefficient, which has its own formula.
    /// </summary>
    [Fact]
    public void ANumberWithNoUnitSaysWhatItIsOf()
    {
        var said = new HashSet<string>(StringComparer.Ordinal);

        foreach (var template in DeviceTemplates())
        {
            foreach (var s in OutlineCommand.Execute(New("--from-template", template)).Settings.Where(s => s.Unit == "1" && s.Choices is null && !s.Whole
                // What a phase sets is one of the model's own, and its author's to describe.
                && !s.Path.StartsWith("sequence/", StringComparison.Ordinal)))
            {
                var named = s.Path.Contains("/direction/", StringComparison.Ordinal) || s.Path.Contains("ormal/", StringComparison.Ordinal)
                    || s.Path.EndsWith("/alpha", StringComparison.Ordinal) || s.Label.StartsWith("number of ", StringComparison.Ordinal);

                Assert.True(named != s.Reads is not null, $"{template}: {s.Path}, '{s.Label}', reads '{s.Reads}'");

                if (s.Reads is { } reads)
                {
                    said.Add(reads);
                }
            }
        }

        output.WriteLine(string.Join("\n", said));
        Assert.Contains("part of the energy: 0.01 is 1 %", said);
    }

    /// <summary>5 for an energy spread is 5 eV or 5 percent to whoever types it, and was taken as five times the energy.</summary>
    [Theory]
    [InlineData("0.01", true)]
    [InlineData("0.99", true)]
    [InlineData("1", false)]
    [InlineData("5", false)]
    public void ASpreadOfTheWholeEnergyIsRefused(string spread, bool taken)
    {
        var read = Einzel.Core.Model.ModelValidator.Validate(ModelJson.Parse(Sets(
            File.ReadAllText(Lens()), ("source/cloud/ions", "10"), ("source/cloud/energyFractionSpread", spread))));

        Assert.Equal(taken, read.IsValid);
        Assert.All(read.Errors, e => Assert.Equal("/source/cloud/energyFractionSpread", e.Path));
        Assert.All(read.Errors, e => Assert.Contains("divide it by the energy in eV", e.Suggestion, StringComparison.Ordinal));
    }

    /// <summary>A value a formula gives is the formula's, and the refusal names what to set instead.</summary>
    [Fact]
    public void AFormulaIsNotOverwritten()
    {
        var path = New("--from-template", "einzel-lens");
        var row = Setting(path, "detector/planePoint/x");

        Assert.False(row.Editable);
        Assert.NotNull(row.ResolvedSi);

        var refused = Assert.Throws<EinzelException>(() => ModelSettings.With(File.ReadAllText(path), row.Path, "900"));

        Assert.Contains(ExpressionEvaluator.References(row.Expression!)[0], refused.Error.Suggestion, StringComparison.Ordinal);
        Assert.Equal("/detector/planePoint/x", refused.Error.Path);
    }

    /// <summary>One that is exactly one free parameter, which gives nothing else, is set by setting that, in the parameter's unit.</summary>
    [Fact]
    public void WhatOneParameterGivesIsSetThroughIt()
    {
        var some = 0;

        foreach (var name in DeviceTemplates())
        {
            var path = New("--from-template", name);
            var text = File.ReadAllText(path);
            var outline = OutlineCommand.Execute(path);

            foreach (var row in outline.Settings.Where(s => s.SetBy is not null))
            {
                var by = outline.Parameters.Single(p => p.Name == row.SetBy);
                var to = (by.Value!.Value * 1.01) + 0.001;

                Assert.True(by.Editable, $"{name}: {by.Name}");
                Assert.Single(Formulas(JsonNode.Parse(text)!), f => System.Text.RegularExpressions.Regex.IsMatch(f, $"\\b{by.Name}\\b"));
                Assert.Equal(OutlineCommand.WithParameter(path, by.Name, to), ModelSettings.With(text, row.Path, to.ToString("R", CultureInfo.InvariantCulture)));
                some++;
            }

            // Whatever else is worked out from the parameter would change too, and nothing in the row would say so.
            foreach (var row in outline.Settings.Where(s => s.Expression is not null && s.SetBy is null))
            {
                var to = outline.Parameters.FirstOrDefault(p => p.Name == row.Expression)?.Value ?? 1.0;
                Assert.Throws<EinzelException>(() => ModelSettings.With(text, row.Path, to.ToString("R", CultureInfo.InvariantCulture)));
            }
        }

        Assert.True(some > 10, $"{some}");

        static IEnumerable<string> Formulas(JsonNode? node) => node switch
        {
            JsonObject block => block.SelectMany(p => p.Key == "expression" ? p.Value is JsonArray three ? three.Select(e => (string)e!) : [(string)p.Value!] : Formulas(p.Value)),
            JsonArray list => list.SelectMany(Formulas),
            _ => [],
        };
    }

    /// <summary>One a phase sets is the phase's, and a number typed for it would be used by no run.</summary>
    [Fact]
    public void WhatAPhaseSetsIsNotSetThrough()
    {
        var path = New("--from-template", "empty-flat-box");
        var row = OutlineCommand.Execute(path).Settings.First(s => s.SetBy is not null);
        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["sequence"] = new JsonArray(new JsonObject
        {
            ["name"] = "one",
            ["duration"] = new JsonObject { ["value"] = 1.0, ["unit"] = "us" },
            ["set"] = new JsonObject { [row.SetBy!] = new JsonObject { ["value"] = 1.0, ["unit"] = (string)model["parameters"]![row.SetBy!]!["unit"]! } },
        });
        File.WriteAllText(path, model.ToJsonString());

        Assert.Null(OutlineCommand.Execute(path).Settings.Single(s => s.Path == row.Path).SetBy);
    }

    /// <summary>
    /// Ions are turned to fly along another axis, and the detector turned to meet them, without the file: x to y in two
    /// steps each, and a heading of nothing at all is refused by name.
    /// </summary>
    [Fact]
    public void TheIonsAndTheDetectorCanBeTurned()
    {
        var path = New("--from-template", "empty-flat-box");
        var text = File.ReadAllText(path);

        foreach (var (name, value) in new[]
        {
            ("source/direction/y", "1"), ("source/direction/x", "0"), ("source/position/x", "20"), ("source/position/y", "-15"),
            ("detector/normal/y", "-1"), ("detector/normal/x", "0"), ("detector/planePoint/y", "15"),
        })
        {
            text = ModelSettings.With(text, name, value);
        }

        var turned = OutlineCommand.Execute(path, text);
        Assert.True(turned.Valid, string.Join("; ", turned.Errors.Select(e => e.Constraint)));

        File.WriteAllText(path, text);
        var run = RunCommand.Execute(path, PlotCommand.ProjectOf(path), exportVtu: false, DateTimeOffset.UnixEpoch).Run!;
        Assert.Equal("StopConditionMet", run.Outcome);
        Assert.Equal(15.0, run.FinalPositionMm[1], 1e-6);

        var nowhere = OutlineCommand.Execute(path, ModelSettings.With(text, "source/direction/y", "0"));
        Assert.Contains(nowhere.Errors, e => e.Path.StartsWith("/source/direction", StringComparison.Ordinal));
        Assert.Equal("heading x", ModelSettings.LabelOf("source/direction/x"));

        // Varied over a range too, where the three numbers become three formulas and have no unit to be given.
        Assert.Equal(0, Program.Main(["scan", path, "--parameter", "source/direction/x", "--from", "0", "--to", "0.1", "--points", "3",
            "--figure", "flightTime", "--project", _root]));
    }

    /// <summary>A model that follows a density lists the mobility it moves by; one whose gas gives it can be given its own, and back.</summary>
    [Fact]
    public void ADensitysMobilityIsASetting()
    {
        const string Name = "transport/mobility/zeroField";

        var path = New("--from-template", "tims-analyzer");
        var text = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));

        Assert.Equal((0.042802, "m^2/(V s)"), (Setting(path, Name).Value!.Value, Setting(path, Name).Unit));
        Assert.Equal(0.05, ModelJson.Parse(ModelSettings.With(text, Name, "0.05")).Transport!.Mobility!.ZeroField!.Value);
        Assert.Equal(("mobility", "mobility of ion 2"), (ModelSettings.LabelOf(Name), ModelSettings.LabelOf("species/1/mobility/zeroField")));

        var derived = ModelSettings.With(text, "transport/mobility", "none");
        Assert.Null(ModelJson.Parse(derived).Transport!.Mobility);

        var set = OutlineCommand.SetsBetween(derived, ModelSettings.With(derived, Name, "0.05"));
        Assert.Equal([(Name, "0.05")], set!.Select(s => (s.Name, s.Value)));

        // Nothing moves a density in a model that flies ions.
        Assert.DoesNotContain(OutlineCommand.Execute(New("--from-template", "einzel-lens")).Settings, s => s.Path == Name);
    }

    /// <summary>Moving a place along an axis its formulas leave at zero keeps the other axes' formulas.</summary>
    [Fact]
    public void APlaceOfFormulasKeepsTheOthers()
    {
        var path = New("--from-template", "einzel-lens");
        var text = File.ReadAllText(path);
        var before = ModelJson.Parse(text).Source!.Position!.Expression!;

        Assert.Equal(0.0, Setting(path, "source/position/z").Value);

        var edited = ModelJson.Parse(ModelSettings.With(text, "source/position/z", "0.3"));
        var after = edited.Source!.Position!.Expression!;

        Assert.Equal(before.Take(2), after.Take(2));
        Assert.Equal(((double?)0.3, "mm"), (edited.Parameters![after[2]].Value, edited.Parameters[after[2]].Unit));
        Assert.True(OutlineCommand.Execute(path, ModelJson.Write(edited)).Valid);
    }

    /// <summary>A model that says no place, or not all of one, can be given one.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("{ \"value\": [], \"unit\": \"mm\" }")]
    [InlineData("{ \"value\": [1.0], \"unit\": \"mm\" }")]
    public void APlaceThatIsNotThereIsMade(string? place)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Lens()))!.AsObject();
        var source = root["source"]!.AsObject();

        source.Remove("position");

        if (place is not null)
        {
            source["position"] = System.Text.Json.Nodes.JsonNode.Parse(place);
        }

        var set = ModelJson.Parse(ModelSettings.With(root.ToJsonString(), "source/position/z", "0.3")).Source!.Position!;

        Assert.Equal([place?.Contains('1', StringComparison.Ordinal) == true ? 1.0 : 0.0, 0.0, 0.3], set.Value);
    }

    /// <summary>What is offered for space charge is what the ways the model is run can use, and each can be chosen.</summary>
    [Theory]
    [InlineData("einzel-lens", "none direct pic")]
    [InlineData("tims-tandem", "none meanField")]
    public void SpaceChargeIsOfferedAsTheModelIsRun(string template, string offered)
    {
        var path = New("--from-template", template);
        var row = Setting(path, "transport/spaceCharge");

        Assert.Equal(offered.Split(' '), row.Choices!);

        var text = File.ReadAllText(path);

        foreach (var word in row.Choices!)
        {
            var edited = Sets(text, [(row.Path, word), .. ModelSettings.ToGoWith(text, row.Path, word)]);
            var outcome = OutlineCommand.Execute(path, edited);

            Assert.True(outcome.Valid, word + ": " + string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        }
    }

    /// <summary>What cannot be held is refused by what is wrong with it.</summary>
    [Theory]
    [InlineData("ion/mass", "800", "no setting of this name")]
    [InlineData("ion/massToCharge", "heavy", "is not a number")]
    [InlineData("ion/massToCharge", "none", "cannot do without")]
    [InlineData("ion/massToCharge", "NaN", "is not a number")]
    [InlineData("source/cloud/ions", "2.5", "not a whole number")]
    [InlineData("transport/gas/model", "argon", "not one of the values")]
    public void WhatCannotBeHeldIsRefused(string setting, string value, string says)
    {
        var refused = Assert.Throws<EinzelException>(() => ModelSettings.With(File.ReadAllText(Lens()), setting, value));

        Assert.Contains(says, refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A unit the document is written in is the one a value is set in.</summary>
    [Fact]
    public void AValueIsInTheUnitItIsListedWith()
    {
        var path = Lens();
        var text = File.ReadAllText(path);

        Assert.Equal((1.0, "kV"), (Setting(path, "source/accelerationPotential").Value, Setting(path, "source/accelerationPotential").Unit));

        var edited = ModelJson.Parse(ModelSettings.With(text, "source/accelerationPotential", "1.2"));

        Assert.Equal(new QuantityValue(1.2, "kV"), edited.Source!.AccelerationPotential);
    }

    /// <summary>From the command line, with the slash of a JSON Pointer or without, and put back as the output says.</summary>
    [Fact]
    public void TheCommandLineSetsAndPutsBack()
    {
        var path = Lens();
        var before = File.ReadAllText(path);

        Assert.Equal(0, Program.Main(["outline", path, "--set", "ion/massToCharge=800", "--set", "/source/cloud/temperature=300"]));
        Assert.Equal((800.0, 300.0), (Setting(path, "ion/massToCharge").Value!.Value, Setting(path, "source/cloud/temperature").Value!.Value));

        // Out of the model again, which is how it was: the cloud with nothing in it goes too.
        Assert.Equal(0, Program.Main(["outline", path, "--set", "ion/massToCharge=500", "--set", "source/cloud=none"]));
        Assert.Equal(ModelJson.Write(ModelJson.Parse(before)), File.ReadAllText(path));
    }

    /// <summary>A setting that leaves the model invalid is written, and the line that puts it back does.</summary>
    [Fact]
    public void TheLineThatPutsItBackPutsItBack()
    {
        var path = Lens();
        var before = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));
        var says = new StringWriter();
        var error = Console.Error;

        try
        {
            Console.SetError(says);
            Assert.Equal(1, Program.Main(["outline", path, "--set", "transport/gas/model=langevin", "--set", "source/cloud/ions=5"]));
        }
        finally
        {
            Console.SetError(error);
        }

        var line = says.ToString().Split("To put it back: ")[1].Split('\n')[0].Trim();
        output.WriteLine(line);

        var sets = line.Split("--set ")[1..].Select(s => s.Trim().Trim('"', '\'')).SelectMany(s => new[] { "--set", s });

        Assert.Equal(0, Program.Main(["outline", path, .. sets]));
        Assert.Equal(before, File.ReadAllText(path));
    }

    private static IEnumerable<string> DeviceTemplates() => Einzel.Library.DeviceTemplates.Names();

    /// <summary>
    /// A density is offered where a run can follow one: to a face of the cross-section the detector is on, and not where an
    /// electrode does the collecting. Where it is offered it can be chosen, and chosen back, in the window's own words.
    /// </summary>
    [Fact]
    public void ADensityIsOfferedWhereOneCanBeFollowed()
    {
        const string mode = "transport/mode";
        var offered = new List<string>();

        foreach (var name in DeviceTemplates())
        {
            var path = New("--from-template", name);
            var text = File.ReadAllText(path);

            if (OutlineCommand.Execute(path, text).Settings.FirstOrDefault(s => s.Path == mode) is not { } setting)
            {
                continue;
            }

            offered.Add(name);

            foreach (var word in new[] { setting.Choice == "diffusion" ? "trajectory" : "diffusion", setting.Choice ?? "trajectory" })
            {
                var became = Sets(text, [(mode, word), .. ModelSettings.ToGoWith(text, mode, word)]);
                var outcome = OutlineCommand.Execute(path, became);

                Assert.True(outcome.Valid, $"{name} to {word}: {string.Join("; ", outcome.Errors)}");
                Assert.Contains(outcome.Settings, s => s.Path == mode);

                // What the journal writes for it does it.
                Assert.Equal(became, ModelSettings.Between(text, became).Aggregate(text, (t, s) => ModelSettings.With(t, s.Name, s.Value)));

                if (word == "diffusion")
                {
                    var model = ModelValidator.Validate(ModelJson.Parse(became), null, Path.GetDirectoryName(path)).Model!;
                    var grid = DiffusionRun.GridFor(model);
                    DiffusionRun.EdgesFor(model, grid);
                }

                text = became;
            }
        }

        output.WriteLine(string.Join(" ", offered));
        Assert.Contains("paul-trap", offered);
        Assert.DoesNotContain("multipole-guide", offered);
        Assert.DoesNotContain("quadrupole-rf", offered);
        Assert.DoesNotContain("linear-ion-trap", offered);

        // A detector across the axis the cross-section does not have collects none of it, and one along a round one's wall is no end of it.
        var faced = Path.Combine(_root, "quadrupole.json");
        bool With(double x, double y, double z)
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(faced))!;
            root["detector"]!["normal"] = new System.Text.Json.Nodes.JsonObject { ["value"] = new System.Text.Json.Nodes.JsonArray(x, y, z) };
            return OutlineCommand.Execute(faced, root.ToJsonString()).Settings.Any(s => s.Path == mode);
        }

        Assert.Equal((true, true, false, false), (With(-1, 0, 0), With(0, 1, 0), With(1, 0, 1), With(0, 0, 1)));
        faced = Path.Combine(_root, "einzel-lens.json");
        Assert.Equal((true, false), (With(-1, 0, 0), With(0, 1, 0)));
    }

    /// <summary>A model that gives a region and no solved field keeps the choice it was made with.</summary>
    [Fact]
    public void TheChoiceIsStillThereWhenItIsMade()
    {
        var path = New("--from-example", "drift-tube-diffusion");
        var text = File.ReadAllText(path);

        foreach (var word in new[] { "trajectory", "diffusion" })
        {
            text = Sets(text, [("transport/mode", word), .. ModelSettings.ToGoWith(text, "transport/mode", word)]);
            Assert.Contains(OutlineCommand.Execute(path, text).Settings, s => s.Path == "transport/mode" && s.Choice == word);
        }
    }

    /// <summary>What one way of following ions has and the other has no meaning for goes with the choice.</summary>
    [Fact]
    public void WhatTheOtherWayCannotUseGoesWithTheChoice()
    {
        var path = New("--from-template", "empty-round-box");

        // Two kinds of ion, which a density has to have so many of.
        var several = IonCommand.Add(path, 900.0).Text;
        var density = Sets(several, [("transport/mode", "diffusion"), .. ModelSettings.ToGoWith(several, "transport/mode", "diffusion")]);
        Assert.True(OutlineCommand.Execute(path, density).Valid);

        // The mesh of a method the density does not use, and the method given up for another.
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["transport"]!["spaceCharge"] = "pic";
        root["transport"]!["spaceChargeGrid"] = System.Text.Json.Nodes.JsonNode.Parse(
            """{ "nodes": 33 }""");
        var meshed = ModelJson.Write(ModelJson.Parse(root.ToJsonString()));
        Assert.Contains(("transport/spaceChargeGrid", "none"), ModelSettings.ToGoWith(meshed, "transport/mode", "diffusion"));
        Assert.Contains(("transport/spaceChargeGrid", "none"), ModelSettings.ToGoWith(meshed, "transport/spaceCharge", "none"));
        Assert.DoesNotContain("spaceChargeGrid", ModelSettings.With(meshed, "transport/spaceChargeGrid", "none"), StringComparison.Ordinal);

        // Ions that go on arriving, of one kind and of each of several.
        var beam = System.Text.Json.Nodes.JsonNode.Parse(density)!;
        beam["species"]![1]!["rate"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 1e7, "unit": "1/s" }""");
        var fed = ModelJson.Write(ModelJson.Parse(beam.ToJsonString()));
        Assert.True(OutlineCommand.Execute(path, fed).Valid);

        var flown = Sets(fed, [("transport/mode", "trajectory"), .. ModelSettings.ToGoWith(fed, "transport/mode", "trajectory")]);
        Assert.True(OutlineCommand.Execute(path, flown).Valid, string.Join("; ", OutlineCommand.Execute(path, flown).Errors));
        Assert.Equal(flown, ModelSettings.Between(fed, flown).Aggregate(fed, (t, s) => ModelSettings.With(t, s.Name, s.Value)));
    }

    /// <summary>A setting a choice took the meaning from is part of the line that makes the choice, and of the one that undoes it.</summary>
    [Fact]
    public void WhatAChoiceTakesAwayIsInItsLine()
    {
        var path = New("--from-template", "empty-round-box");
        var text = File.ReadAllText(path);
        var density = Sets(text, [("transport/mode", "diffusion"), .. ModelSettings.ToGoWith(text, "transport/mode", "diffusion")]);
        var shortSteps = Sets(density, [("transport/densityStep/scheme", "explicit"), ("transport/densityStep/gain", "none")]);
        Assert.Contains(("transport/densityStep/gain", "none"), ModelSettings.Between(density, shortSteps));

        var lens = File.ReadAllText(Lens());
        var hard = Sets(lens, [("transport/gas/model", "hardSphere"), .. ModelSettings.ToGoWith(lens, "transport/gas/model", "hardSphere")]);
        var soft = Sets(hard, [("transport/gas/model", "langevin"), .. ModelSettings.ToGoWith(hard, "transport/gas/model", "langevin")]);

        foreach (var (from, to) in new[] { (density, shortSteps), (shortSteps, density), (hard, soft), (soft, hard) })
        {
            Assert.Equal(to, ModelSettings.Between(from, to).Aggregate(from, (t, s) => ModelSettings.With(t, s.Name, s.Value)));
        }
    }

    /// <summary>The detector of an empty box goes with its far end, where it was left behind in a longer one.</summary>
    [Theory]
    [InlineData("empty-round-box")]
    [InlineData("empty-flat-box")]
    [InlineData("empty-3d-box")]
    public void TheDetectorOfAnEmptyBoxFollowsItsLength(string template)
    {
        var path = New("--from-template", template);

        foreach (var (length, at) in new[] { (100.0, 95.0), (200.0, 190.0) })
        {
            var root = JsonNode.Parse(File.ReadAllText(path))!;
            root["parameters"]!["boxLength"]!["value"] = length;
            File.WriteAllText(path, root.ToJsonString());

            Assert.Equal(at, ModelFile.Compiled(path).DetectorPoint.X * 1000.0, 1e-9);
        }
    }

    /// <summary>A gas is set by its name or its formula, with how easily it is drawn to an ion where the model says that, in the units it says them in.</summary>
    /// <param name="typed">What is given for the molecule's mass.</param>
    /// <param name="massDa">The mass it is.</param>
    /// <param name="polarizabilityA3">Its polarizability.</param>
    [Theory]
    [InlineData("helium", 4.0026, 0.205)]
    [InlineData(" HE ", 4.0026, 0.205)]
    [InlineData("XENON", 131.293, 4.04)]
    public void AGasIsSetByItsName(string typed, double massDa, double polarizabilityA3)
    {
        var text = InGas("\"polarizability\": { \"value\": 1.74e-30, \"unit\": \"m^3\" }", "4.65174e-26, \"unit\": \"kg\"");
        var gas = Io.ModelJson.Parse(ModelSettings.With(text, "transport/gas/mass", typed)).Transport!.Gas!;

        Assert.Equal(("kg", massDa), (gas.Mass!.Unit, Math.Round(Core.Units.Quantity.From(gas.Mass.Value, "kg").In("Da"), 9)));
        Assert.Equal(("m^3", polarizabilityA3), (gas.Polarizability!.Unit, Math.Round(gas.Polarizability.Value * 1e30, 9)));
    }

    /// <summary>A model that says no polarizability is not given one, and one worked out by a formula is left to it.</summary>
    [Fact]
    public void OnlyWhatTheModelSaysOfTheGasIsChanged()
    {
        var without = ModelSettings.With(InGas("\"crossSection\": { \"value\": 250, \"unit\": \"Å^2\" }"), "transport/gas/mass", "argon");
        Assert.Null(Io.ModelJson.Parse(without).Transport!.Gas!.Polarizability);
        Assert.Equal(250.0, Io.ModelJson.Parse(without).Transport!.Gas!.CrossSection!.Value);

        var worked = ModelSettings.With(InGas("\"polarizability\": { \"expression\": \"drawn\" }"), "transport/gas/mass", "argon");
        Assert.Equal("drawn", Io.ModelJson.Parse(worked).Transport!.Gas!.Polarizability!.Expression);
    }

    /// <summary>What is given beside a gas's name is kept whichever is written first, and what the name changed or left is said.</summary>
    /// <param name="first">What comes first.</param>
    /// <param name="second">And after it.</param>
    [Theory]
    [InlineData("transport/gas/polarizability=0.21", "transport/gas/mass=helium")]
    [InlineData("transport/gas/mass=helium", "transport/gas/polarizability=0.21")]
    public void WhatIsGivenBesideAGasIsKept(string first, string second)
    {
        var path = Path.Combine(_root, "gas.json");
        var text = InGas("\"polarizability\": { \"value\": 1.74, \"unit\": \"Å^3\" }, \"crossSection\": { \"value\": 250, \"unit\": \"Å^2\" }");

        Directory.CreateDirectory(_root);
        File.WriteAllText(path, text);

        var error = new StringWriter();
        var (was, wasOut) = (Console.Error, Console.Out);

        try
        {
            Console.SetError(error);
            Console.SetOut(TextWriter.Null);
            Program.Main(["outline", path, "--set", first, "--set", second]);
        }
        finally
        {
            Console.SetError(was);
            Console.SetOut(wasOut);
        }

        var gas = Io.ModelJson.Parse(File.ReadAllText(path)).Transport!.Gas!;
        Assert.Equal((4.0026, 0.21, 250.0), (gas.Mass!.Value, gas.Polarizability!.Value, gas.CrossSection!.Value));

        var said = Assert.Single(error.ToString().Split('\n'), l => l.StartsWith("note: ", StringComparison.Ordinal));
        Assert.Contains("transport/gas/crossSection is left at 250", said, StringComparison.Ordinal);
        Assert.Contains("give this ion's in helium", said, StringComparison.Ordinal);

        Assert.Contains("polarizability is 0.205", ModelSettings.WithTheGas(ModelSettings.With(text, "transport/gas/mass", "helium"), NamedGas.Called("helium")!, [])[0], StringComparison.Ordinal);
        var worked = ModelSettings.With(InGas("\"polarizability\": { \"expression\": \"drawn\" }"), "transport/gas/mass", "argon");
        Assert.Contains("worked out as 'drawn' and is left so", ModelSettings.WithTheGas(worked, NamedGas.Called("argon")!, []).Single(), StringComparison.Ordinal);
    }

    /// <summary>A gas chosen to be drawn to its ions is given its own polarizability, and nitrogen's only where it is nitrogen or nothing says.</summary>
    /// <param name="mass">The molecule's mass, or null where the model has none.</param>
    /// <param name="polarizability">What goes with it.</param>
    [Theory]
    [InlineData("4.0026, \"unit\": \"Da\"", "0.205")]
    [InlineData("6.64647e-27, \"unit\": \"kg\"", "0.205")]
    [InlineData("28.0134, \"unit\": \"Da\"", "1.74")]
    [InlineData(null, "1.74")]
    public void AGasIsGivenItsOwnPolarizability(string? mass, string polarizability)
    {
        var model = System.Text.Json.Nodes.JsonNode.Parse(InGas("\"crossSection\": { \"value\": 250, \"unit\": \"Å^2\" }", mass ?? "1, \"unit\": \"Da\""))!;
        model["transport"]!["gas"]!["model"] = "hardSphere";

        if (mass is null)
        {
            model["transport"]!["gas"]!.AsObject().Remove("mass");
        }

        Assert.Contains(("transport/gas/polarizability", polarizability), ModelSettings.ToGoWith(model.ToJsonString(), "transport/gas/model", "langevin"));
    }

    /// <summary>The list says which gas a mass is, and does not take carbon monoxide's for nitrogen's.</summary>
    /// <param name="mass">The mass, with its unit.</param>
    /// <param name="said">How what is said begins.</param>
    [Theory]
    [InlineData("28.0134, \"unit\": \"Da\"", "nitrogen;")]
    [InlineData("6.64647e-27, \"unit\": \"kg\"", "helium;")]
    [InlineData("28.0101, \"unit\": \"Da\"", "or type a gas")]
    public void TheListSaysWhichGasItIs(string mass, string said)
    {
        var setting = ModelSettings.Of(Io.ModelJson.Parse(InGas("\"crossSection\": { \"value\": 250, \"unit\": \"Å^2\" }", mass)), null)
            .Single(s => s.Path == "transport/gas/mass");

        Assert.StartsWith(said, setting.Reads, StringComparison.Ordinal);
    }

    /// <summary>A gas there is no name for is refused with the ones there are.</summary>
    [Fact]
    public void AGasWithNoNameHereIsRefusedWithThoseThatHaveOne()
    {
        var refusal = Assert.Throws<EinzelException>(() => ModelSettings.With(InGas("\"crossSection\": { \"value\": 250, \"unit\": \"Å^2\" }"), "transport/gas/mass", "radon"));

        Assert.All(NamedGas.All, g => Assert.Contains(g.Name, refusal.Error.Suggestion, StringComparison.Ordinal));
        Assert.Equal(NamedGas.All.Count, NamedGas.All.Select(g => NamedGas.Of(g.MassDa)).Distinct().Count());
    }

    private static string InGas(string more, string mass = "28.0134, \"unit\": \"Da\"")
    {
        var model = System.Text.Json.Nodes.JsonNode.Parse(Library.DeviceTemplates.Read("empty-flat-box"))!;

        model["transport"]!["gas"] = System.Text.Json.Nodes.JsonNode.Parse(
            $$"""{ "model": "langevin", "pressure": { "value": 0.001, "unit": "mbar" }, "mass": { "value": {{mass}} }, {{more}} }""");

        return model.ToJsonString();
    }
}
