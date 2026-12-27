using System.Text.Json.Nodes;

using Einzel.Cli;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel phase</c>: the phases an instrument is operated through, listed, added, changed and removed.</summary>
public sealed class PhaseCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-phases").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Model(string template)
    {
        var path = Path.Combine(_root, template + ".json");
        File.WriteAllText(path, DeviceTemplates.Read(template));

        return path;
    }

    private static DeclaredPhase Phase(string model, string name) => PhaseCommand.List(model).Phases.Single(p => p.Name == name);

    private static (double? Holds, double? To) Of(DeclaredPhase phase, string setting) =>
        phase.Settings.SingleOrDefault(s => s.Name == setting) is { } s ? (s.Holds, s.RampsTo) : (null, null);

    /// <summary>What is listed is what the document says, with each setting's unit and what it starts from.</summary>
    [Fact]
    public void ThePhasesAreListedAsWritten()
    {
        var listed = PhaseCommand.List(Model("tims-front-end"));

        Assert.Equal(["fill", "trap", "ramp"], listed.Phases.Select(p => p.Name));
        Assert.Equal([10000.0, 300.0, 8000.0], listed.Phases.Select(p => p.DurationUs!.Value));
        Assert.Equal((60.0, 0.0), Of(listed.Phases[2], "exitPotential"));
        Assert.Equal((0.0, null), Of(listed.Phases[0], "gatePotential"));
        Assert.All(listed.Phases.SelectMany(p => p.Settings), s => Assert.Equal(("V", s.Holds), (s.Unit, s.Starts)));
    }

    /// <summary>
    /// What a phase is offered to change is what a phase can change: each setting named, in every template, is taken by
    /// one, and none of them places metal, or is the gas's or the ions'.
    /// </summary>
    [Fact]
    public void EverySettingOfferedCanBeChanged()
    {
        var offered = 0;

        foreach (var template in DeviceTemplates.Names())
        {
            var model = Model(template);
            var before = File.ReadAllText(model);

            foreach (var setting in PhaseCommand.List(model).Settable)
            {
                Assert.NotNull(setting.Starts);
                Assert.True(
                    !setting.Name.Contains("Radius", StringComparison.Ordinal) && !setting.Name.Contains("Pressure", StringComparison.OrdinalIgnoreCase)
                    && !setting.Name.Contains("Pitch", StringComparison.Ordinal) && !setting.Name.Contains("massTo", StringComparison.OrdinalIgnoreCase),
                    $"{template}: {setting.Name}");

                var (_, outcome) = PhaseCommand.Add(model, new PhaseChange { DurationUs = 5.0, Holds = [(setting.Name, setting.Starts)] });
                Assert.True(outcome.Applied, $"{template}: {setting.Name}: {string.Join("; ", outcome.Errors.Select(e => e.Constraint))}");
                offered++;
            }

            Assert.Equal(before, File.ReadAllText(model));
        }

        Assert.True(offered > 40, $"{offered} settings offered");
    }

    /// <summary>A phase added after a ramp starts where the ramp ends, wherever in the sequence that is.</summary>
    [Fact]
    public void APhaseAddedStartsAsTheOneBeforeItEnds()
    {
        var model = Model("tims-front-end");

        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "20", "--name", "flush"]));
        Assert.Equal((0.0, null), Of(Phase(model, "flush"), "exitPotential"));
        Assert.Equal(4, Phase(model, "flush").Place);

        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "20", "--after", "fill", "--ramp", "gatePotential=30"]));
        var middle = PhaseCommand.List(model).Phases[1];
        Assert.Equal(("phase 5", 20.0), (middle.Name, middle.DurationUs));
        Assert.Equal((0.0, 30.0), Of(middle, "gatePotential"));

        // First, there is nothing before it to start as.
        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "1", "--name", "wait", "--before", "1"]));
        Assert.Empty(PhaseCommand.List(model).Phases[0].Settings);
        Assert.Equal(["wait", "fill", "phase 5", "trap", "ramp", "flush"], PhaseCommand.List(model).Phases.Select(p => p.Name));
        Assert.Equal(0, Program.Main(["validate", model]));
    }

    /// <summary>A phase follows its ions as the one before it does, until it is told otherwise.</summary>
    [Fact]
    public void TheWayIonsAreFollowedIsAddedAndTakenOut()
    {
        var model = Model("tims-front-end");
        var way = Phase(model, "ramp").Mode;

        var (text, set) = PhaseCommand.Set(model, "ramp", new PhaseChange { Mode = "diffusion" });
        Assert.True(set.Applied, string.Join("; ", set.Errors.Select(e => e.Constraint)));
        File.WriteAllText(model, text);
        Assert.Equal("diffusion", Phase(model, "ramp").Mode);

        File.WriteAllText(model, PhaseCommand.Add(model, new PhaseChange { DurationUs = 5.0, Name = "next" }).Text);
        Assert.Equal("diffusion", Phase(model, "next").Mode);

        File.WriteAllText(model, PhaseCommand.Set(model, "ramp", new PhaseChange { Mode = PhaseCommand.ModelsOwn }).Text);
        Assert.Null(Phase(model, "ramp").Mode);
        Assert.Null(way);
    }

    /// <summary>One phase is changed and the others are left; a setting taken out is the model's again; a dry run writes nothing.</summary>
    [Fact]
    public void AChangeIsToOnePhase()
    {
        var model = Model("tims-front-end");
        var before = PhaseCommand.List(model).Phases;
        var written = File.ReadAllText(model);

        Assert.Equal(0, Program.Main(["phase", "set", model, "--phase", "trap", "--duration-us", "450", "--dry-run"]));
        Assert.Equal(written, File.ReadAllText(model));

        Assert.Equal(0, Program.Main(
            ["phase", "set", model, "--phase", "2", "--duration-us", "450", "--rename", "settle", "--hold", "gatePotential=25", "--hold", "exitPotential=none", "--ramp", "gatePotential=28"]));

        var after = PhaseCommand.List(model).Phases;
        Assert.Equal(("settle", 450.0), (after[1].Name, after[1].DurationUs));
        Assert.Equal((25.0, 28.0), Of(after[1], "gatePotential"));
        Assert.Equal((null, null), Of(after[1], "exitPotential"));
        Assert.Equal(CommandJson.Write(before[0]), CommandJson.Write(after[0]));
        Assert.Equal(CommandJson.Write(before[2]), CommandJson.Write(after[2]));
    }

    /// <summary>
    /// A setting that is the ion's too is not a phase's to change, though a voltage follows it, and nor is a constant with a range of
    /// one value.
    /// </summary>
    [Fact]
    public void WhatIsTheIonsOrAConstantIsNotOffered()
    {
        var model = Model("tims-front-end");
        var offered = PhaseCommand.List(model).Settable.Select(s => s.Name).ToList();
        var root = JsonNode.Parse(File.ReadAllText(model))!;

        static JsonObject Mass(double low, double high) => new() { ["value"] = 622, ["unit"] = "Da", ["minimum"] = low, ["maximum"] = high };

        root["parameters"]!["ionMass"] = Mass(100, 2000);
        root["parameters"]!["tunedMass"] = Mass(622, 622);
        root["ion"]!["massToCharge"] = new JsonObject { ["expression"] = "ionMass", ["unit"] = "Da" };

        foreach (var gate in root["fields"]!.AsArray().SelectMany(f => f!["solve"]?["electrodes"]?.AsArray() ?? []).Where(e => (string?)e!["name"] == "gate"))
        {
            gate!["potential"]!["expression"] = "gatePotential * ionMass / tunedMass";
        }

        File.WriteAllText(model, root.ToJsonString());

        Assert.Equal(0, Program.Main(["validate", model]));
        Assert.Contains("gatePotential", offered);
        Assert.Equal(offered, PhaseCommand.List(model).Settable.Select(s => s.Name));

        // Declared a constant only by its range: opened up, it is one a phase could change.
        root["parameters"]!["tunedMass"] = Mass(600, 640);
        File.WriteAllText(model, root.ToJsonString());
        Assert.Equal([.. offered, "tunedMass"], PhaseCommand.List(model).Settable.Select(s => s.Name));
    }

    /// <summary>A name comes before a place, so a phase called by a number is the one meant; and a time keeps the unit it was written in.</summary>
    [Fact]
    public void APhaseCalledByANumberIsFoundByItsName()
    {
        var model = Model("tims-front-end");
        Assert.Equal(0, Program.Main(["phase", "set", model, "--phase", "ramp", "--rename", "1"]));

        var root = JsonNode.Parse(File.ReadAllText(model))!;
        root["sequence"]![2]!["duration"] = new JsonObject { ["value"] = 8, ["unit"] = "ms" };
        File.WriteAllText(model, root.ToJsonString());

        Assert.Equal(0, Program.Main(["phase", "set", model, "--phase", "1", "--duration-us", "2500"]));

        var after = JsonNode.Parse(File.ReadAllText(model))!["sequence"]!;
        Assert.Equal((2.5, "ms"), ((double)after[2]!["duration"]!["value"]!, (string?)after[2]!["duration"]!["unit"]));
        Assert.Equal([10000.0, 300.0, 2500.0], PhaseCommand.List(model).Phases.Select(p => p.DurationUs!.Value));
    }

    /// <summary>The last phase to go takes the sequence with it, and the instrument holds one state again.</summary>
    [Fact]
    public void AModelWithNoPhasesLeftHasNoSequence()
    {
        var model = Model("tims-front-end");

        foreach (var phase in new[] { "trap", "1", "ramp" })
        {
            Assert.Equal(0, Program.Main(["phase", "remove", model, "--phase", phase]));
        }

        Assert.Null(JsonNode.Parse(File.ReadAllText(model))!["sequence"]);
        Assert.False(SequenceCommand.Execute(model).Sequenced);

        // And one with none is given its first.
        Assert.Equal(0, Program.Main(["phase", "add", model, "--duration-us", "7"]));
        Assert.Equal(("phase 1", 7.0), (PhaseCommand.List(model).Phases[0].Name, PhaseCommand.List(model).Phases[0].DurationUs));
    }

    /// <summary>What does not fit is refused by name, with what would, and the file is as it was.</summary>
    /// <param name="phase">The phase asked for.</param>
    /// <param name="setting">The setting asked for, or null.</param>
    /// <param name="why">What the refusal says.</param>
    /// <param name="instead">What it offers.</param>
    [Theory]
    [InlineData("filll", null, "has no phase called 'filll'", "fill, trap, ramp")]
    [InlineData("0", null, "has no phase called '0'", "fill, trap, ramp")]
    [InlineData("trap", "gate", "has no parameter 'gate'", "gatePotential")]
    [InlineData("trap", "rfFrequency", "'rfFrequency' says something that stays as it is", "gatePotential")]
    [InlineData("#4", null, "has no phase called '#4'", "fill, trap, ramp")]
    [InlineData("trap", "tunnelLength", "is worked out as 'ringCount * ringPitch'", "gatePotential")]
    public void WhatDoesNotFitIsRefused(string phase, string? setting, string why, string instead)
    {
        var model = Model("tims-front-end");
        var refused = Assert.Throws<EinzelException>(
            () => PhaseCommand.Set(model, phase, new PhaseChange { DurationUs = 5.0, Holds = setting is null ? [] : [(setting, 1.0)] }));

        Assert.Contains(why, refused.Error.Constraint, StringComparison.Ordinal);
        Assert.Contains(instead, refused.Error.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>A phase does not move metal, a name is one phase's, and a time is more than none.</summary>
    [Fact]
    public void AModelIsNotLeftBroken()
    {
        var model = Model("tims-front-end");
        var before = File.ReadAllText(model);

        Assert.NotEqual(0, Program.Main(["phase", "set", model, "--phase", "trap", "--hold", "ringPitch=2"]));
        Assert.NotEqual(0, Program.Main(["phase", "set", model, "--phase", "trap", "--rename", "fill"]));
        Assert.NotEqual(0, Program.Main(["phase", "add", model, "--duration-us", "5", "--name", "fill"]));
        Assert.NotEqual(0, Program.Main(["phase", "add", model, "--duration-us", "0"]));
        Assert.NotEqual(0, Program.Main(["phase", "add", model, "--duration-us", "5", "--after", "fill", "--before", "ramp"]));
        Assert.NotEqual(0, Program.Main(["phase", "set", model, "--phase", "trap", "--ramp", "gatePotential=none"]));
        Assert.Equal(before, File.ReadAllText(model));
    }

    /// <summary>A timeline written on the one element that has it is edited where it is.</summary>
    [Fact]
    public void AnElementsOwnStagesAreEditedWhereTheyAre()
    {
        var model = Path.Combine(_root, "extraction.json");
        Assert.Equal(0, Program.Main(["new", model, "--from-example", "sequenced-extraction"]));

        var root = JsonNode.Parse(File.ReadAllText(model))!.AsObject();
        var inside = root["sequence"] is null;

        if (!inside)
        {
            var stages = root["sequence"]!;
            root.Remove("sequence");
            var field = root["fields"]!.AsArray().First(f => f!["solve"] is not null || f["solve3d"] is not null)!;
            (field["solve"] ?? field["solve3d"])!["stages"] = stages.DeepClone();
            File.WriteAllText(model, root.ToJsonString());
        }

        var first = PhaseCommand.List(model).Phases[0];
        Assert.Equal(0, Program.Main(["phase", "set", model, "--phase", "1", "--duration-us", "3.5"]));
        Assert.Equal(3.5, PhaseCommand.List(model).Phases[0].DurationUs);
        Assert.Equal(first.Name, PhaseCommand.List(model).Phases[0].Name);
        Assert.Null(JsonNode.Parse(File.ReadAllText(model))!["sequence"]);
    }

    /// <summary>
    /// The number with its mark says which whatever the phases are called, which a plain number does not where one is called
    /// by it. A setting the run would not use can still be taken out, and a phase timed in something that is no time put right.
    /// </summary>
    [Fact]
    public void WhatIsWrongInAPhaseCanBePutRight()
    {
        var model = Model("tims-front-end");
        var root = JsonNode.Parse(File.ReadAllText(model))!;
        root["sequence"]![0]!["name"] = "trap";
        root["sequence"]![2]!["name"] = "1";
        root["sequence"]![1]!["duration"] = new JsonObject { ["value"] = 8, ["unit"] = "mm" };
        root["sequence"]![1]!["set"]!["rfFrequency"] = new JsonObject { ["value"] = 1, ["unit"] = "MHz" };
        File.WriteAllText(model, root.ToJsonString());

        string Set(string phase, PhaseChange change)
        {
            var (text, outcome) = PhaseCommand.Set(model, phase, change);
            File.WriteAllText(model, text);
            return Assert.Single(outcome.Changed);
        }

        Assert.StartsWith("1 lasts 7 us", Set("1", new PhaseChange { DurationUs = 7.0 }), StringComparison.Ordinal);
        Assert.StartsWith("trap lasts 9 us", Set("#1", new PhaseChange { DurationUs = 9.0 }), StringComparison.Ordinal);
        Assert.Equal("trap lasts 300 us", Set("#2", new PhaseChange { DurationUs = 300.0 }));
        Assert.Equal("trap no longer sets rfFrequency", Set("#2", new PhaseChange { Holds = [("rfFrequency", null)] }));

        Assert.Equal([9.0, 300.0, 7.0], PhaseCommand.List(model).Phases.Select(p => p.DurationUs!.Value));
        Assert.True(ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(model))).IsValid);

        var nameless = Assert.Throws<EinzelException>(() => PhaseCommand.Add(model, new PhaseChange { DurationUs = 5.0, Name = " " }));
        Assert.Contains("something in it", nameless.Error.Constraint, StringComparison.Ordinal);
        Assert.Contains("#1 or #2", Assert.Throws<EinzelException>(() => PhaseCommand.Remove(model, "trap")).Error.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>What a phase is refused is nothing a shipped instrument has a phase do.</summary>
    [Fact]
    public void EveryShippedPhaseChangesWhatOneCan()
    {
        var sequenced = 0;

        foreach (var template in Einzel.Library.DeviceTemplates.Names())
        {
            var listed = PhaseCommand.List(Model(template));
            sequenced += listed.Phases.Count > 0 ? 1 : 0;

            Assert.Empty(listed.Phases.SelectMany(p => p.Settings).Select(s => s.Name).Except(listed.Settable.Select(s => s.Name)));
        }

        Assert.True(sequenced >= 2);
    }
}
