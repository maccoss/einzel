using System.Globalization;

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

    /// <summary>A value a formula gives is the formula's, and the refusal names what to set instead.</summary>
    [Fact]
    public void AFormulaIsNotOverwritten()
    {
        var path = New("--from-template", "einzel-lens");
        var row = Setting(path, "source/accelerationPotential");

        Assert.False(row.Editable);
        Assert.NotNull(row.ResolvedSi);

        var refused = Assert.Throws<EinzelException>(() => ModelSettings.With(File.ReadAllText(path), row.Path, "900"));

        Assert.Contains(ExpressionEvaluator.References(row.Expression!)[0], refused.Error.Suggestion, StringComparison.Ordinal);
        Assert.Equal("/source/accelerationPotential", refused.Error.Path);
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
}
