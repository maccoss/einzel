using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

namespace Einzel.Cli.Tests;

/// <summary>The kinds of ion a model flies, added, named and removed from the command line and the window alike.</summary>
public sealed class IonCommandTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "einzel-ions", Guid.NewGuid().ToString("N"));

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
        Assert.Equal(0, Program.Main(["new", path, "--from-template", template]));

        return path;
    }

    private static JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    /// <summary>The shipped templates.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    /// <summary>
    /// Every shipped instrument takes a second ion or says why not, and with it removed again is the document it was: what
    /// the model said of its one ion comes back to where it was said.
    /// </summary>
    /// <param name="template">The template.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void AnIonAddedAndRemovedLeavesTheModelAsItWas(string template)
    {
        var path = Model(template);
        var before = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));
        var (text, outcome) = IonCommand.Add(path, 1234.0);

        if (!outcome.Applied)
        {
            Assert.NotEmpty(outcome.Errors);
            Assert.Empty(outcome.Changed);
            return;
        }

        var model = ModelValidator.Validate(ModelJson.Parse(text), null, _folder).Model!;
        Assert.Equal(["ion 1", "ion 2"], model.Species.Select(s => s.Name));
        Assert.Equal(ModelValidator.Validate(ModelJson.Parse(before), null, _folder).Model!.MassSi, model.Species[0].MassSi, 1e-35);

        File.WriteAllText(path, text);
        Assert.Equal(before, IonCommand.Remove(path, "ion 2").Text);
    }

    /// <summary>A second ion flies beside the first, which does what it did alone.</summary>
    [Fact]
    public void TheFirstIonDoesWhatItDidAlone()
    {
        var path = Model("einzel-lens");
        RunOutcome Fly() => RunCommand.Execute(path, PlotCommand.ProjectOf(path), exportVtu: false, DateTimeOffset.UnixEpoch).Run!;

        var alone = Fly().FlightTime.Value;

        Assert.Equal(0, Program.Main(["ion", "add", path, "--mz", "2000", "--charge", "2", "--name", "heavy"]));
        Assert.Equal(0, Program.Main(["ion", "rename", path, "--ion", "1", "--name", "light"]));

        var species = Fly().Flown!;
        Assert.Equal(["light", "heavy"], species.Select(s => s.Name));
        Assert.Equal(alone, species[0].FlightTime.Value, 1e-9 * alone);
        Assert.Equal(alone * Math.Sqrt(4.0), species[1].FlightTime.Value, 1e-6 * alone);
    }

    /// <summary>What a model of one ion says of it elsewhere goes with it, and comes back with whichever is left.</summary>
    [Fact]
    public void WhatIsSaidOfTheOneIonGoesWithIt()
    {
        var path = Model("tims-analyzer");
        var was = Read(path);
        var mobility = was["transport"]!["mobility"]!["zeroField"]!.ToJsonString();

        Assert.Equal(0, Program.Main(["ion", "add", path, "--mz", "900"]));
        var two = Read(path);

        Assert.Null(two["ion"]);
        Assert.Null(two["transport"]!["mobility"]);
        Assert.Null(two["source"]!["cloud"]?["population"]);
        Assert.Equal(mobility, two["species"]![0]!["mobility"]!["zeroField"]!.ToJsonString());

        // The gas gives the new one its own, and a density has to be told how many there are.
        Assert.Null(two["species"]![1]!["mobility"]);
        Assert.True((double)two["species"]![1]!["population"]! > 0.0);

        Assert.Equal(0, Program.Main(["ion", "remove", path, "--ion", "1"]));
        var left = Read(path);

        Assert.Null(left["species"]);
        Assert.Equal(900.0, (double)left["ion"]!["massToCharge"]!["value"]!);
        Assert.Null(left["transport"]!["mobility"]);
        Assert.Equal(0, Program.Main(["validate", path]));
    }

    /// <summary>What cannot be done is refused, and the file is as it was.</summary>
    [Fact]
    public void WhatCannotBeDoneIsRefused()
    {
        var path = Model("einzel-lens");
        var alone = File.ReadAllText(path);

        Assert.NotEqual(0, Program.Main(["ion", "remove", path, "--ion", "1"]));
        Assert.NotEqual(0, Program.Main(["ion", "add", path, "--mz", "-5"]));
        Assert.NotEqual(0, Program.Main(["ion", "add", path, "--mz", "600", "--charge", "0"]));
        Assert.NotEqual(0, Program.Main(["ion", "add", path, "--mz", "600", "--charge", "1.5"]));
        Assert.NotEqual(0, Program.Main(["ion", "add", path, "--mz", "600", "--name", "ion 1"]));
        Assert.Equal(0, Program.Main(["ion", "add", path, "--mz", "600", "--dry-run"]));
        Assert.Equal(alone, File.ReadAllText(path));

        Assert.Equal(0, Program.Main(["ion", "add", path, "--mz", "600"]));
        var both = File.ReadAllText(path);

        Assert.NotEqual(0, Program.Main(["ion", "rename", path, "--ion", "2", "--name", "ion 1"]));
        Assert.NotEqual(0, Program.Main(["ion", "rename", path, "--ion", "2", "--name", " "]));
        Assert.NotEqual(0, Program.Main(["ion", "remove", path, "--ion", "3"]));
        Assert.Equal(both, File.ReadAllText(path));
        Assert.Contains("1 ion 1, 2 ion 2", Assert.Throws<EinzelException>(() => IonCommand.Remove(path, "peptide")).Error.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>
    /// What else a model may say of its one ion, how fast it arrives and how many of a recorded packet there are, goes onto
    /// it and comes back. A density with no count gets the one it had, which several have to say.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="at">Where the source is edited, as a path.</param>
    /// <param name="value">What is put there.</param>
    /// <param name="key">What it is on the ion.</param>
    /// <param name="says">What it is there.</param>
    [Theory]
    [InlineData("tims-analyzer", "source/cloud/rate", """{ "value": 1e7, "unit": "1/s" }""", "rate", """{"value":10000000,"unit":"1/s"}""")]
    [InlineData("einzel-lens", "source/recorded", """{ "file": "a.csv", "plane": "exit", "population": 70 }""", "population", "70")]
    [InlineData("tims-analyzer", "source/cloud", """{ "ions": 40, "transverseSpread": { "value": 0.5, "unit": "mm" } }""", "population", "40")]
    [InlineData("tims-analyzer", "source/cloud", null, "population", "1")]
    [InlineData("tims-front-end", "transport/mode", "\"diffusion\"", "population", "100000")]
    public void EachThingSaidOfOneIonIsMoved(string template, string at, string? value, string key, string says)
    {
        var path = Model(template);
        var root = Read(path);
        var steps = at.Split('/');
        var holder = steps[..^1].Aggregate(root, (node, step) => node[step]!).AsObject();

        if (value is null)
        {
            holder.Remove(steps[^1]);
        }
        else
        {
            holder[steps[^1]] = JsonNode.Parse(value);
        }

        var before = ModelJson.Write(ModelJson.Parse(root.ToJsonString()));
        File.WriteAllText(path, before);

        var text = IonCommand.Add(path, 900.0).Text;
        var species = JsonNode.Parse(text)!["species"]!;
        Assert.Equal(says, species[0]![key]!.ToJsonString());
        Assert.Equal(says, species[1]![key]!.ToJsonString());

        File.WriteAllText(path, text);
        var back = JsonNode.Parse(IonCommand.Remove(path, "2").Text)!;

        // A count that was only implied is written out, which is what several had to say.
        if (value?.Contains("40", StringComparison.Ordinal) == true)
        {
            Assert.Equal(40, (int)back["source"]!["cloud"]!["population"]!);
            back["source"]!["cloud"]!.AsObject().Remove("population");
        }

        Assert.Equal(before, ModelJson.Write(ModelJson.Parse(back.ToJsonString())));
    }

    /// <summary>
    /// A density in one phase alone needs a count as much as a density throughout, and ions followed one at a time are given none.
    /// </summary>
    /// <param name="mode">How the phase follows them.</param>
    /// <param name="counted">Whether each kind has to say how many.</param>
    [Theory]
    [InlineData("diffusion", true)]
    [InlineData("trajectory", false)]
    public void ACountIsGivenWhereADensityNeedsOne(string mode, bool counted)
    {
        var path = Model("einzel-lens");
        var root = Read(path);
        root["sequence"] = JsonNode.Parse($$"""[{ "name": "only", "duration": { "value": 10, "unit": "us" }, "mode": "{{mode}}" }]""");
        File.WriteAllText(path, root.ToJsonString());

        Assert.Equal(counted, JsonNode.Parse(IonCommand.Add(path, 900.0).Text)!["species"]![0]!["population"] is not null);
    }

    /// <summary>The ion left keeps its own source, and a part of an ion becomes a whole number of them.</summary>
    [Fact]
    public void TheIonLeftKeepsWhatWasItsOwn()
    {
        var path = Model("tims-analyzer");
        File.WriteAllText(path, IonCommand.Add(path, 900.0).Text);
        var root = Read(path);
        var own = root["source"]!.DeepClone();
        own["position"] = JsonNode.Parse("""{ "value": [3, 0, 0], "unit": "mm" }""");
        root["species"]![1]!["source"] = own;
        root["species"]![1]!["population"] = 12.4;
        File.WriteAllText(path, root.ToJsonString());

        var left = JsonNode.Parse(IonCommand.Remove(path, "1").Text)!;

        Assert.Equal(3.0, (double)left["source"]!["position"]!["value"]![0]!);
        Assert.Equal(12, (int)left["source"]!["cloud"]!["population"]!);
    }

    /// <summary>A mobility is worked out from the gas's cross section, and is a copy, said to be one, where there is none.</summary>
    [Fact]
    public void AMobilityIsCopiedOnlyWhereTheGasGivesNone()
    {
        var path = Model("tims-analyzer");
        Assert.DoesNotContain(IonCommand.Add(path, 900.0).Outcome.Changed, c => c.Contains("mobility", StringComparison.Ordinal));

        var root = Read(path);
        root["transport"]!["gas"]!.AsObject().Remove("crossSection");
        File.WriteAllText(path, root.ToJsonString());

        var (text, outcome) = IonCommand.Add(path, 900.0);
        Assert.Contains("its mobility is ion 1's until it is given its own", outcome.Changed);
        Assert.NotNull(JsonNode.Parse(text)!["species"]![1]!["mobility"]);
        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
    }

    /// <summary>A model that does not validate can still be edited, which may be how it is put right, and is told what is wrong.</summary>
    [Fact]
    public void AModelThatDoesNotStandCanBeEdited()
    {
        var path = Model("einzel-lens");
        var root = Read(path);
        root["ion"]!["massToCharge"]!["value"] = -1;
        File.WriteAllText(path, root.ToJsonString());

        var (_, outcome) = IonCommand.Add(path, 900.0);
        Assert.True(outcome.Applied);
        Assert.NotEmpty(outcome.Errors);
    }

    /// <summary>A name taken is not given again, and one that two ions have does not say which is meant.</summary>
    [Fact]
    public void ANameSaysWhichIon()
    {
        var path = Model("einzel-lens");
        File.WriteAllText(path, IonCommand.Add(path, 900.0, name: "ion 3").Text);
        Assert.Equal("ion 4", IonCommand.Add(path, 1000.0).Outcome.Name);

        var root = Read(path);
        root["species"]![0]!["name"] = "ion 3";
        File.WriteAllText(path, root.ToJsonString());
        Assert.Contains("2 ions are called 'ion 3'", Assert.Throws<EinzelException>(() => IonCommand.Remove(path, "ion 3")).Error.Constraint, StringComparison.Ordinal);
        Assert.Equal(500.0, (double)JsonNode.Parse(IonCommand.Remove(path, "2").Text)!["ion"]!["massToCharge"]!["value"]!);
    }

    /// <summary>An ion whose name is blank goes by its number, wherever it is listed, and can be given that as its name.</summary>
    [Theory]
    [InlineData("ion 2", "dimer")]
    [InlineData("#2", "ion 2")]
    public void ABlankNameIsPutRight(string which, string name)
    {
        var path = Model("einzel-lens");
        File.WriteAllText(path, IonCommand.Add(path, 900.0).Text);
        var root = Read(path);
        root["species"]![1]!["name"] = " ";
        File.WriteAllText(path, root.ToJsonString());
        Assert.Equal(["ion 1", "ion 2"], IonCommand.Kinds(path).Select(k => k.Name));

        var (text, outcome) = IonCommand.Rename(path, which, name);
        Assert.Single(outcome.Changed);
        Assert.Empty(outcome.Errors);
        Assert.Equal(name, (string?)JsonNode.Parse(text)!["species"]![1]!["name"]);

        // Its own name again changes nothing, and another's is still another's.
        File.WriteAllText(path, text);
        Assert.Empty(IonCommand.Rename(path, which == "#2" ? which : name, name).Outcome.Changed);
        Assert.Throws<EinzelException>(() => IonCommand.Rename(path, "#2", "ion 1"));
    }

    /// <summary>A beam and the packet it adds to are two things, and the first ion keeps both.</summary>
    [Fact]
    public void ABeamKeepsThePacketItStartsWith()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "beam.json");
        Assert.Equal(0, Program.Main(["new", path, "--from-example", "drift-tube-diffusion"]));

        var root = Read(path);
        var cloud = root["source"]!["cloud"]!;
        cloud["ions"] = 100000;
        cloud.AsObject().Remove("population");
        cloud["rate"] = JsonNode.Parse("""{ "value": 1e7, "unit": "1/s" }""");
        File.WriteAllText(path, root.ToJsonString());

        var (text, outcome) = IonCommand.Add(path, 600.0);
        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
        Assert.Equal(100000.0, (double)JsonNode.Parse(text)!["species"]![0]!["population"]!);
    }

    /// <summary>An m/z a formula gives, and one in kilograms, is read in daltons.</summary>
    [Fact]
    public void AMassIsReadInDaltonsHoweverItIsWritten()
    {
        var path = Model("einzel-lens");
        var was = Assert.Single(IonCommand.Kinds(path)).MassToChargeDa!.Value;
        var root = Read(path);

        root["parameters"]!["mass"] = JsonNode.Parse("""{ "value": 700, "unit": "Da" }""");
        root["ion"]!["massToCharge"] = JsonNode.Parse("""{ "expression": "2 * mass", "unit": "Da" }""");
        File.WriteAllText(path, root.ToJsonString());
        Assert.Equal(1400.0, Assert.Single(IonCommand.Kinds(path)).MassToChargeDa!.Value, 1e-9);

        root["ion"]!["massToCharge"] = JsonNode.Parse("""{ "value": 9.9634e-25, "unit": "kg" }""");
        File.WriteAllText(path, root.ToJsonString());
        Assert.InRange(Assert.Single(IonCommand.Kinds(path)).MassToChargeDa!.Value, 599.9, 600.1);
        Assert.InRange(was, 1.0, 5000.0);
    }

    /// <summary>A packet of one ion is a whole number that a file can hold, and one of more is refused by its name.</summary>
    [Fact]
    public void MoreIonsThanAPacketHoldsAreNotMadeOne()
    {
        var path = Model("tims-analyzer");
        File.WriteAllText(path, IonCommand.Add(path, 900.0).Text);

        var root = Read(path);
        root["species"]![0]!["population"] = 3e9;
        File.WriteAllText(path, root.ToJsonString());

        var refused = Assert.Throws<EinzelException>(() => IonCommand.Remove(path, "ion 2")).Error;
        Assert.Contains("ion 1 would be the model's one ion", refused.Constraint, StringComparison.Ordinal);
    }
}
