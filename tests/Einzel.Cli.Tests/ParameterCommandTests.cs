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

    /// <summary>
    /// A setting a phase holds or ramps cannot be worked out from others: the formula wins, so every phase would hold the one value.
    /// </summary>
    /// <param name="how">How the phase has it.</param>
    [Theory]
    [InlineData("set")]
    [InlineData("ramp")]
    public void ASettingAPhaseChangesIsNotTied(string how)
    {
        var path = Model("tims-front-end");
        var name = ModelJson.Parse(File.ReadAllText(path)).Sequence!.SelectMany(p => (how == "set" ? p.Set : p.Ramp)?.Keys ?? []).First();

        var refused = Assert.Throws<EinzelException>(() => ParameterCommand.Tie(path, name, "1 * " + name)).Error;
        Assert.Contains($"gives '{name}' a value of its own", refused.Constraint, StringComparison.Ordinal);
        Assert.Contains("the phase '", refused.Constraint, StringComparison.Ordinal);

        // Written by hand it is refused too, at the phase.
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var parameter = root["parameters"]![name]!.AsObject();
        parameter.Remove("value");
        parameter["expression"] = "rfAmplitude * 1";
        Assert.Contains(
            ModelValidator.Validate(ModelJson.Parse(root.ToJsonString()), null, null).Errors,
            e => e.Path!.EndsWith($"/{how}/{name}", StringComparison.Ordinal) && e.Constraint!.Contains("would never be used", StringComparison.Ordinal));
    }

    /// <summary>A name is weighed against the names of indexes, and against a setting called "index" too.</summary>
    [Fact]
    public void ASettingMayBeCalledIndex()
    {
        var path = Model("ion-funnel");
        File.WriteAllText(path, ParameterCommand.Add(path, "index", "1", 2.0).Text);

        Assert.True(ParameterCommand.Add(path, "another", "1", 2.0).Outcome.Applied);
        var counts = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["fields"]![0]!["solve"]!["electrodes"]!.AsArray()
            .Select(e => (string?)e!["repeat"]?["index"]).First(i => i is not null)!;
        Assert.Contains("counts the copies", Assert.Throws<EinzelException>(() => ParameterCommand.Add(path, counts, "1", 2.0)).Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>Each of these edits, and the taking back of each, is one of them; a change to more than a setting's value is none.</summary>
    [Fact]
    public void TheEditBetweenTwoDocumentsIsFound()
    {
        var path = Model("einzel-lens");
        var written = File.ReadAllText(path);

        string Then(Func<string, (string Text, NamedEditOutcome Outcome)> edit)
        {
            var text = edit(path).Text;
            File.WriteAllText(path, text);
            return text;
        }

        var added = Then(p => ParameterCommand.Add(p, "gap2", "mm", 0.1, about: "Another gap"));
        var tied = Then(p => ParameterCommand.Tie(p, "gap2", "boreRadius / 2"));

        Assert.Equal(("add", "--name gap2 --unit mm --value 0.1 --about Another gap"), Said(written, added));
        Assert.Equal(("remove", "--name gap2"), Said(added, written));
        Assert.Equal(("tie", "--name gap2 --formula boreRadius / 2"), Said(added, tied));
        Assert.Equal(("free", "--name gap2 --value 0.1"), Said(tied, added));

        // A number over a number is outline's, and a bound is nobody's.
        Assert.Null(ParameterCommand.Between(added, added.Replace("0.1", "0.2", StringComparison.Ordinal)));
        Assert.Null(ParameterCommand.Between(added, added));

        var root = System.Text.Json.Nodes.JsonNode.Parse(tied)!;
        root["parameters"]!["gap2"]!["maximum"] = 9.0;
        Assert.Null(ParameterCommand.Between(added, root.ToJsonString()));
        root = System.Text.Json.Nodes.JsonNode.Parse(tied)!;
        root["name"] = "another";
        Assert.Null(ParameterCommand.Between(added, root.ToJsonString()));

        static (string, string)? Said(string before, string after) =>
            ParameterCommand.Between(before, after) is var (action, arguments) ? (action, string.Join(' ', arguments)) : null;
    }

    /// <summary>
    /// A number over a formula is taken as a number over a number is, though the model does not validate with it yet: a detector is moved to the
    /// other side of the source and turned round in whichever order they are thought of.
    /// </summary>
    [Fact]
    public void ANumberOverAFormulaIsTakenAndWhatIsThenWrongIsSaid()
    {
        var path = Model("empty-round-box");

        // What changed is said though what is then wrong is said too.
        Assert.Equal(["detectorX is 2, and no longer worked out"], ParameterCommand.Free(path, "detectorX", 2).Outcome.Changed);

        Assert.Equal((int)Einzel.Core.Errors.ExitCode.ValidationFailure, Program.Main(["parameter", "free", path, "--name", "detectorX", "--value", "2"]));
        Assert.Equal(2.0, ModelJson.Parse(File.ReadAllText(path)).Parameters!["detectorX"].Value);

        File.WriteAllText(path, OutlineCommand.With(path, "detector/normal/x", "1"));
        Assert.Equal(0, Program.Main(["validate", path]));

        // A formula that leaves it invalid is still not taken, and nor is anything else that was not typed as a value.
        Assert.False(ParameterCommand.Tie(path, "detectorX", "0.5 * boxLength").Outcome.Applied);
    }
}
