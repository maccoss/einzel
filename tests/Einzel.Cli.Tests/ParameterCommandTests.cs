using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

namespace Einzel.Cli.Tests;

/// <summary>A model's own settings added, worked out from one another, set by hand again and taken out.</summary>
public sealed class ParameterCommandTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "einzel-parameters", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string Model(string template)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, template + ".json");

        if (!File.Exists(path))
        {
            Assert.Equal(0, Program.Main(["new", path, "--from-template", template]));
        }

        return path;
    }

    private static CompiledModel Compiled(string text) => ModelValidator.Validate(ModelJson.Parse(text), null, null).Model!;

    private static double Si(CompiledModel model, string name) => model.Parameters.Parameters[name].Value.SiValue;

    /// <summary>The shipped templates.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    /// <summary>
    /// In every shipped instrument, each setting worked out from others can be set to what it comes to with nothing moving,
    /// and tied again is the document it was but for where the formula stands.
    /// </summary>
    /// <param name="template">The template.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void FreeingASettingMovesNothing(string template)
    {
        var path = Model(template);
        var written = File.ReadAllText(path);
        var before = Compiled(written);
        var surface = ModelJson.Parse(written).Parameters!;

        foreach (var (name, declared) in surface.Where(p => p.Value.Expression is not null))
        {
            var (freed, outcome) = ParameterCommand.Free(path, name);
            Assert.True(outcome.Applied, name);
            var after = Compiled(freed);

            Assert.All(surface.Keys, k => Assert.Equal(Si(before, k), Si(after, k), 1e-10 * Math.Max(Math.Abs(Si(before, k)), 1e-6)));
            Assert.Null(ModelJson.Parse(freed).Parameters![name].Expression);

            File.WriteAllText(path, freed);
            var again = ModelJson.Parse(ParameterCommand.Tie(path, name, declared.Expression!).Text);
            Assert.Equal(ModelJson.Write(ModelJson.Parse(written)), ModelJson.Write(again));
            File.WriteAllText(path, written);
        }
    }

    /// <summary>In every shipped instrument, a setting said to be used by nothing goes and one said to be used stays.</summary>
    /// <param name="template">The template.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void OnlyWhatNothingUsesIsTakenOut(string template)
    {
        var path = Model(template);
        var outline = OutlineCommand.Execute(path);

        foreach (var parameter in outline.Parameters)
        {
            if (parameter.Used)
            {
                var refused = Assert.Throws<EinzelException>(() => ParameterCommand.Remove(path, parameter.Name)).Error;
                Assert.Contains("in use", refused.Constraint, StringComparison.Ordinal);
            }
            else
            {
                Assert.True(ParameterCommand.Remove(path, parameter.Name).Outcome.Applied, parameter.Name);
            }
        }
    }

    /// <summary>A setting only a phase holds is in use: taken out, the phase would name nothing.</summary>
    /// <param name="how">How the phase has it.</param>
    [Theory]
    [InlineData("set")]
    [InlineData("ramp")]
    public void ASettingAPhaseHoldsIsInUse(string how)
    {
        var path = Model("tims-front-end");
        File.WriteAllText(path, ParameterCommand.Add(path, "spare", "V", 2.0).Text);

        Assert.DoesNotContain("spare", ParameterCommand.InUse(ModelJson.Parse(File.ReadAllText(path))));

        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["sequence"]![0]![how] = System.Text.Json.Nodes.JsonNode.Parse("""{ "spare": { "value": 3, "unit": "V" } }""");
        File.WriteAllText(path, root.ToJsonString());

        Assert.Contains("spare", ParameterCommand.InUse(ModelJson.Parse(File.ReadAllText(path))));
        Assert.Contains("in use", Assert.Throws<EinzelException>(() => ParameterCommand.Remove(path, "spare")).Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>What a setting is said to mean is kept with it, and nothing is made up where nobody says.</summary>
    [Fact]
    public void WhatASettingMeansIsKept()
    {
        var path = Model("einzel-lens");

        Assert.Equal("a spare length", ModelJson.Parse(ParameterCommand.Add(path, "spare", "mm", 1.0, about: " a spare length ").Text).Parameters!["spare"].Description);
        Assert.Null(ModelJson.Parse(ParameterCommand.Add(path, "spare", "mm", 1.0, about: " ").Text).Parameters!["spare"].Description);
    }

    /// <summary>A setting tied to another follows it, keeping its unit, its bounds and what it means.</summary>
    [Fact]
    public void ATiedSettingFollows()
    {
        var path = Model("einzel-lens");
        var was = ModelJson.Parse(File.ReadAllText(path)).Parameters!["gap"];

        var (text, outcome) = ParameterCommand.Tie(path, "gap", " = boreRadius / 2 ");
        Assert.Equal(["gap is worked out as boreRadius / 2"], outcome.Changed);
        Assert.Equal(was with { Value = null, Expression = "boreRadius / 2" }, ModelJson.Parse(text).Parameters!["gap"]);

        File.WriteAllText(path, text);
        var moved = OutlineCommand.With(path, "boreRadius", "6");
        Assert.Equal(3e-3, Si(Compiled(moved), "gap"), 1e-12);

        // Its own value over the formula, or one that is given.
        File.WriteAllText(path, moved);
        Assert.Equal(3.0, ModelJson.Parse(ParameterCommand.Free(path, "gap").Text).Parameters!["gap"].Value);
        Assert.Equal(1.25, ModelJson.Parse(ParameterCommand.Free(path, "gap", 1.25).Text).Parameters!["gap"].Value);
    }

    /// <summary>What does not fit the model is refused with what to do, and one that would spoil it is not applied.</summary>
    [Fact]
    public void WhatDoesNotFitIsRefused()
    {
        var path = Model("einzel-lens");

        EinzelError Refused(Action change) => Assert.Throws<EinzelException>(change).Error;

        Assert.Equal("/args/--name", Refused(() => ParameterCommand.Add(path, "tube gap", "mm", 1.0)).Path);
        Assert.Equal("/args/--name", Refused(() => ParameterCommand.Add(path, "2gap", "mm", 1.0)).Path);
        Assert.Equal("/args/--name", Refused(() => ParameterCommand.Add(path, "gap", "mm", 1.0)).Path);
        Assert.Equal("/args/--unit", Refused(() => ParameterCommand.Add(path, "spare", "furlong", 1.0)).Path);
        Assert.Equal("/args/--value", Refused(() => ParameterCommand.Add(path, "spare", "mm", null)).Path);
        Assert.Equal("/args/--value", Refused(() => ParameterCommand.Add(path, "spare", "mm", 1.0, "gap")).Path);
        Assert.Equal("/args/--value", Refused(() => ParameterCommand.Add(path, "spare", "mm", double.NaN)).Path);
        Assert.Equal("/args/--formula", Refused(() => ParameterCommand.Tie(path, "gap", " = ")).Path);
        Assert.Contains("holds a number already", Refused(() => ParameterCommand.Free(path, "gap")).Constraint, StringComparison.Ordinal);
        Assert.Contains("every model has", Refused(() => ParameterCommand.Tie(path, "ion/massToCharge", "gap")).Constraint, StringComparison.Ordinal);
        Assert.Contains("boreRadius", Refused(() => ParameterCommand.Remove(path, "nothing")).Suggestion, StringComparison.Ordinal);

        foreach (var (formula, suggestion) in new[]
        {
            ("boreRadius + 3", "a setting that holds it"),
            ("centerPotential", ""),
            ("boreRadus", "launchRadius"),
            ("centerStart", "cycle"),
        })
        {
            var outcome = ParameterCommand.Tie(path, "gap", formula).Outcome;
            Assert.False(outcome.Applied);
            Assert.Empty(outcome.Changed);
            Assert.Contains(outcome.Errors, e => (e.Suggestion ?? string.Empty).Contains(suggestion, StringComparison.Ordinal));
        }

        // The file is as it was, and a line that is refused says so with its exit code.
        var written = File.ReadAllText(path);
        Assert.NotEqual(0, Program.Main(["parameter", "tie", path, "--name", "gap", "--formula", "centerStart"]));
        Assert.Equal(written, File.ReadAllText(path));
        Assert.Equal(0, Program.Main(["parameter", "tie", path, "--name", "gap", "--formula", "boreRadius / 2", "--dry-run"]));
        Assert.Equal(written, File.ReadAllText(path));
    }

    /// <summary>A setting a phase changes is in use though no formula names it, and an index is not a name to give one.</summary>
    [Fact]
    public void APhaseAndAnIndexCount()
    {
        var phased = DeviceTemplates.Names().Select(Model).First(p => File.ReadAllText(p).Contains("\"set\"", StringComparison.Ordinal));
        var document = ModelJson.Parse(File.ReadAllText(phased));
        Assert.Contains(ParameterCommand.InUse(document), document.Parameters!.ContainsKey);

        var repeated = Model("ion-funnel");
        var index = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(repeated), "\"index\": \"(\\w+)\"").Groups[1].Value;
        Assert.Contains("copies", Assert.Throws<EinzelException>(() => ParameterCommand.Add(repeated, index, "1", 1.0)).Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A few words become a name a formula can use.</summary>
    [Theory]
    [InlineData("tube gap", "tubeGap")]
    [InlineData("Tube-gap 2", "tubeGap2")]
    [InlineData("rfAmplitude", "rfAmplitude")]
    [InlineData("a_b", "a_b")]
    [InlineData(" - ", "")]
    public void WordsBecomeAName(string words, string name) => Assert.Equal(name, ParameterCommand.NameFrom(words));
}
