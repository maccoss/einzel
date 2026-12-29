using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel electrode set</c>: what one electrode holds, and nothing else changed.</summary>
public sealed class ElectrodeVoltsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-volts").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    private string Model(string name)
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, "template", name);
        return path;
    }

    private string Write(string text)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        return path;
    }

    private static double Setting(string text, string name) => ModelJson.Parse(text).Parameters![name].Value!.Value;

    // What everything holds, as the model compiles: the potential, and each tap with its phase.
    private static Dictionary<string, (double Volts, string Taps)> Held(string text, string root)
    {
        var checkedModel = ModelValidator.Validate(ModelJson.Parse(text), null, root);
        Assert.True(checkedModel.IsValid, string.Join(" ", checkedModel.Errors));

        static string Taps(IEnumerable<CompiledTap> taps) => string.Join("; ", taps.OrderBy(t => t.Drive).ThenBy(t => t.Phase).Select(t => $"{t.Drive} {t.Amplitude + 0.0:G9} at {t.Phase + 0.0:G9}"));

        return checkedModel.Model!.Fields
            .SelectMany((f, i) => (f.Solve?.Electrodes ?? []).Select(e => ($"{i} {e.Name}", (e.Potential + 0.0, Taps(e.Taps))))
                .Concat((f.Solve3D?.Electrodes ?? []).Select(e => ($"{i} {e.Name}", (e.Potential + 0.0, Taps(e.Taps))))))
            .ToDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);
    }

    /// <summary>
    /// In every shipped device, each electrode's potential and each of its amplitudes can be set where it has one, comes
    /// out as exactly what was asked, and no other electrode's changes.
    /// </summary>
    [Theory]
    [MemberData(nameof(Templates))]
    public void OneElectrodeChangesAndNoOtherDoes(string name)
    {
        var path = Model(name);
        var before = Held(File.ReadAllText(path), _root);
        var set = 0;

        foreach (var e in ElectrodeCommand.List(path).Electrodes)
        {
            bool Mine(string key) => key == $"{e.Element} {e.Name}" || (e.Repeated && key.StartsWith($"{e.Element} {e.Name}-", StringComparison.Ordinal));

            void Check(double wanted, double? volts, double? rf, string? drive)
            {
                var (text, outcome) = ElectrodeCommand.SetVolts(path, e.Name, volts, rf, drive, e.Element);

                // A setting's own bounds, or metal it touches, may forbid it.
                if (!outcome.Applied)
                {
                    Assert.NotEmpty(outcome.Errors);
                    return;
                }

                var after = Held(text, _root);
                Assert.All(before.Keys.Where(k => !Mine(k)), k => Assert.Equal(before[k], after[k]));

                var file = Write(text);
                var now = ElectrodeCommand.List(file).Electrodes.Single(o => o.Name == e.Name && o.Element == e.Element);
                var index = drive is null ? -1 : e.Supplies.ToList().FindIndex(s => s.Drive == drive);
                Assert.Equal(wanted, (index < 0 ? now.Volts : now.Supplies[index].Volts)!.Value, 1e-9 * Math.Abs(wanted));
                Assert.Equal(index < 0 ? e.Supplies : e.Supplies.Where((_, i) => i != index), index < 0 ? now.Supplies : now.Supplies.Where((_, i) => i != index));

                if (index >= 0)
                {
                    Assert.Equal(e.Volts, now.Volts);
                }

                // Asked again, the setting the first made is found, and there is no second.
                var again = ElectrodeCommand.SetVolts(file, e.Name, volts * 2.0, rf * 2.0, drive, e.Element);
                Assert.Equal(ModelJson.Parse(text).Parameters?.Count, ModelJson.Parse(again.Text).Parameters?.Count);
                set++;
            }

            if (e.Volts is { } dc)
            {
                Check(dc + 1.25, dc + 1.25, null, null);
            }

            foreach (var supply in e.Supplies.Where(s => s.Volts is not null))
            {
                Check((0.95 * supply.Volts!.Value) + 0.5, null, (0.95 * supply.Volts!.Value) + 0.5, supply.Drive);
            }
        }

        output.WriteLine($"{name}: {set} set");
        Assert.Equal(ElectrodeCommand.List(path).Electrodes.Any(e => e.Volts is not null || e.Supplies.Any(s => s.Volts is not null)), set > 0);
    }

    /// <summary>A setting nothing else uses is changed, whatever the formula makes of it; one that is shared is left alone.</summary>
    [Fact]
    public void ASettingOfItsOwnIsChangedAndASharedOneIsNot()
    {
        var lens = Model("einzel-lens");
        var (text, outcome) = ElectrodeCommand.SetVolts(lens, "center", 700.0);
        Assert.Equal(700.0, Setting(text, "centerPotential"));
        Assert.Empty(outcome.Notes);

        var rods = Model("quadrupole-rf");
        (text, outcome) = ElectrodeCommand.SetVolts(rods, "rodYPlus", 3.0, -450.0);
        Assert.Equal(500.0, Setting(text, "rfAmplitude"));
        Assert.Equal(3.0, Setting(text, "rodYPlusPotentialOffset"));
        Assert.Equal(50.0, Setting(text, "rodYPlusAmplitudeOffset"));
        Assert.Contains(outcome.Notes, n => n.Contains("change rfAmplitude", StringComparison.Ordinal));

        // Half of a setting in kilovolts, and one that a limit stops.
        var made = File.ReadAllText(lens)
            .Replace("\"expression\": \"centerPotential\"", "\"expression\": \"-centerPotential / 2\"", StringComparison.Ordinal);
        Assert.NotEqual(File.ReadAllText(lens), made);
        (text, _) = ElectrodeCommand.SetVolts(Write(made), "center", 100.0);
        Assert.Equal(-200.0, Setting(text, "centerPotential"));

        // One the model gives in kilovolts is written in kilovolts.
        var kilo = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(lens))!;
        kilo["parameters"]!["centerPotential"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 0.5, "unit": "kV", "description": "the middle" }""");
        (text, _) = ElectrodeCommand.SetVolts(Write(kilo.ToJsonString()), "center", 700.0);
        Assert.Equal(0.7, Setting(text, "centerPotential"));

        var stopped = File.ReadAllText(lens)
            .Replace("\"expression\": \"centerPotential\"", "\"expression\": \"min(centerPotential, 1.2 * centerPotential - centerPotential / 10)\"", StringComparison.Ordinal);
        (text, _) = ElectrodeCommand.SetVolts(Write(stopped), "center", -110.0);
        Assert.Equal(500.0, Setting(text, "centerPotential"));
        Assert.Equal(-610.0, Setting(text, "centerPotentialOffset"));
    }

    /// <summary>An electrode on one generator can be put on a second, and keeps what it had, with its phase.</summary>
    [Fact]
    public void AnElectrodeIsConnectedToAGeneratorItWasNotOn()
    {
        var guide = Model("traveling-wave-guide");
        var names = ElectrodeCommand.List(guide).Electrodes[0].Supplies.Select(s => s.Drive).ToArray();
        Assert.Equal(["wave", "confine"], names);

        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(guide))!;
        var ring = document["fields"]![0]!["solve"]!["electrodes"]![0]!.AsObject();
        ring["taps"]!.AsArray().RemoveAt(1);

        var (text, outcome) = ElectrodeCommand.SetVolts(Write(document.ToJsonString()), "ring", null, 12.0, "confine");
        Assert.True(outcome.Applied, string.Join(" ", outcome.Errors));
        Assert.Equal("0 60 at 0; 1 12 at 0", Held(text, _root)["0 ring-0"].Taps);

        // The short form belongs to the first generator, so a second one makes it the long form.
        ring.Remove("taps");
        ring.Remove("potential");
        ring["potential"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 0, "unit": "V" }""");
        ring["driveAmplitude"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 60, "unit": "V" }""");
        ring["drivePhase"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 0.25, "unit": "1" }""");

        (text, outcome) = ElectrodeCommand.SetVolts(Write(document.ToJsonString()), "ring", null, -7.0, "confine");
        Assert.True(outcome.Applied, string.Join(" ", outcome.Errors));
        Assert.Equal("0 60 at 0.25; 1 -7 at 0", Held(text, _root)["0 ring-3"].Taps);
    }

    /// <summary>
    /// A setting that gives each copy of a repeated electrode another potential is not the way to give them all one, though
    /// they all hold the same as it stands.
    /// </summary>
    [Fact]
    public void ASettingThatMovesTheCopiesApartIsNotUsed()
    {
        var guide = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Model("traveling-wave-guide")))!;
        var ring = guide["fields"]![0]!["solve"]!["electrodes"]![0]!;
        var index = (string)ring["repeat"]!["index"]!;

        guide["parameters"]!["slope"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 0, "unit": "V", "description": "volts a ring" }""");
        ring["potential"] = System.Text.Json.Nodes.JsonNode.Parse($$"""{ "expression": "slope * ({{index}} + 1)" }""");

        var (text, outcome) = ElectrodeCommand.SetVolts(Write(guide.ToJsonString()), "ring", 5.0);
        Assert.True(outcome.Applied, string.Join(" ", outcome.Errors));
        Assert.Equal(0.0, Setting(text, "slope"));
        Assert.All(Held(text, _root).Where(h => h.Key.StartsWith("0 ring-", StringComparison.Ordinal)), h => Assert.Equal(5.0, h.Value.Volts, 9));
    }

    /// <summary>An electrode on one generator twice, at two phases, has no one amplitude to show or to set.</summary>
    [Fact]
    public void TwoPhasesOfOneGeneratorAreNotOneAmplitude()
    {
        var guide = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Model("traveling-wave-guide")))!;
        var taps = guide["fields"]![0]!["solve"]!["electrodes"]![0]!["taps"]!.AsArray();
        var again = taps[0]!.DeepClone();
        again["phase"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 0.25, "unit": "1" }""");
        taps.Add(again);

        var path = Write(guide.ToJsonString());
        var supplies = ElectrodeCommand.List(path).Electrodes[0].Supplies;

        Assert.Null(supplies.Single(s => s.Drive == "wave").Volts);
        Assert.NotNull(supplies.Single(s => s.Drive == "confine").Volts);
        Assert.Throws<EinzelException>(() => ElectrodeCommand.SetVolts(path, "ring", null, 5.0, "wave"));
    }

    /// <summary>
    /// In every shipped device whose field has no generator, any electrode but a printed board can be given RF: the field gets a
    /// sinusoid at the frequency asked for, that electrode its amplitude, and nothing else changes.
    /// </summary>
    [Fact]
    public void AFieldWithNoGeneratorIsGivenOne()
    {
        var made = 0;

        foreach (var name in DeviceTemplates.Names())
        {
            var path = Model(name);
            var before = Held(File.ReadAllText(path), _root);

            foreach (var e in ElectrodeCommand.List(path).Electrodes.Where(e => e.Supplies.Count == 0))
            {
                if (e.Shape == "edgeProfile")
                {
                    var board = Assert.Throws<EinzelException>(() => ElectrodeCommand.SetVolts(path, e.Name, null, 50.0, null, e.Element, 0.75)).Error;
                    Assert.Contains("printed board", board.Constraint, StringComparison.Ordinal);
                    continue;
                }

                var (text, outcome) = ElectrodeCommand.SetVolts(path, e.Name, null, -50.0, null, e.Element, 0.75);

                // One of several pieces that overlap to make one conductor cannot be driven by itself.
                if (!outcome.Applied)
                {
                    Assert.Contains("occupy the same space", outcome.Errors[0].Constraint, StringComparison.Ordinal);
                    continue;
                }

                bool Mine(string key) => key == $"{e.Element} {e.Name}" || (e.Repeated && key.StartsWith($"{e.Element} {e.Name}-", StringComparison.Ordinal));
                var after = Held(text, _root);
                Assert.All(before.Keys.Where(k => !Mine(k)), k => Assert.Equal(before[k], after[k]));
                Assert.All(before.Keys.Where(Mine), k => Assert.Equal((before[k].Volts, "0 -50 at 0"), after[k]));

                var model = ModelValidator.Validate(ModelJson.Parse(text), null, _root).Model!;
                var fields = model.Fields.Select(f => f.Solve?.Drives ?? f.Solve3D?.Drives ?? []).ToList();
                var drive = Assert.Single(fields[e.Element]);
                Assert.Equal((750e3, DriveWaveform.Sinusoid), (drive.FrequencyHz, drive.Waveform));

                // Its frequency is a setting, and the next electrode shares it.
                var file = Write(text);
                var setting = outcome.Changed.Single(c => c.StartsWith("new generator", StringComparison.Ordinal)).Split(' ')[^1];
                Assert.Equal(0.75, Setting(text, setting));
                Assert.Contains("generator already", Assert.Throws<EinzelException>(
                    () => ElectrodeCommand.SetVolts(file, e.Name, null, 5.0, null, e.Element, 1.0)).Error.Constraint, StringComparison.Ordinal);
                Assert.True(ElectrodeCommand.SetVolts(file, e.Name, null, 5.0, null, e.Element).Outcome.Applied);
                made++;
            }
        }

        output.WriteLine($"{made} electrodes");
        Assert.True(made > 10);
    }

    /// <summary>
    /// The RF is in the field: only the center tube of the lens holds anything, so its share of the potential at a point is
    /// known from the constant field, and half a cycle swings the point by twice that share of the amplitude.
    /// </summary>
    [Fact]
    public void AGeneratorMadeIsRead()
    {
        var lens = Model("einzel-lens");
        var (text, outcome) = ElectrodeCommand.SetVolts(lens, "center", null, 200.0, null, null, 1.0);

        Assert.Contains(outcome.Changed, c => c.Contains("new generator at 1 MHz", StringComparison.Ordinal));
        Assert.Contains(outcome.Notes, n => n.Contains("rfFrequency", StringComparison.Ordinal));

        var driven = Write(text);

        double At(string file, double? us)
        {
            var probe = ProbeCommand.Execute(file, new ProbeRequest(new Einzel.Core.Geometry.Vec3(48.0, 1.0, 0.0), Samples: 1, AtUs: us));
            Assert.Equal(us is not null, probe.TimeVarying);
            return probe.Samples[0].PotentialV!.Value;
        }

        var constant = At(lens, null);
        var swing = At(driven, 0.0) - At(driven, 0.5);
        output.WriteLine($"{constant} V constant, {swing} V over half a cycle");
        Assert.True(constant > 100.0);
        Assert.Equal(2.0 * 200.0 * constant / 500.0, swing, 1e-6 * swing);
    }

    /// <summary>
    /// In every shipped device that has RF, one electrode is given another generator beside what there is, at a frequency that is a setting, and
    /// what every electrode had it has still.
    /// </summary>
    /// <param name="name">The template.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void AnotherGeneratorIsPutBesideWhatThereIs(string name)
    {
        var path = Model(name);

        if (ElectrodeCommand.List(path).Electrodes.FirstOrDefault(e => e.Volts is not null && e.Supplies.Any(s => s.Volts is not (null or 0.0))) is not { } e)
        {
            return;
        }

        var had = e.Supplies.Count;
        var before = Held(File.ReadAllText(path), _root);
        var (text, outcome) = ElectrodeCommand.SetVolts(path, e.Name, null, 12.5, "second", e.Element, 0.17);
        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors));
        Assert.Contains("new generator 'second' at 0.17 MHz: new setting secondFrequency", outcome.Changed);

        bool Mine(string key) => key == $"{e.Element} {e.Name}" || (e.Repeated && key.StartsWith($"{e.Element} {e.Name}-", StringComparison.Ordinal));

        var after = Held(text, _root);
        Assert.Equal(before.Keys, after.Keys);
        Assert.All(before, b => Assert.Equal(
            (b.Value.Volts, Mine(b.Key) ? $"{b.Value.Taps}{(b.Value.Taps.Length > 0 ? "; " : string.Empty)}{had} 12.5 at 0" : b.Value.Taps), after[b.Key]));

        // Its frequency is a setting, and the ones there were keep theirs.
        var file = Write(OutlineCommand.With(Write(text), "secondFrequency", "0.2"));
        Assert.Equal([.. Frequencies(path, e.Element), 0.2e6], Frequencies(file, e.Element));

        // It is used by its name from then on, and a third goes after it.
        var other = ElectrodeCommand.List(file).Electrodes.FirstOrDefault(o => o.Element == e.Element && o.Name != e.Name && o.Supplies[^1].Volts is 0.0);

        if (other is not null)
        {
            var opposed = Write(ElectrodeCommand.SetVolts(file, other.Name, null, -12.5, "second", e.Element).Text);
            Assert.Equal(-12.5, ElectrodeCommand.List(opposed).Electrodes.First(o => o.Name == other.Name && o.Element == e.Element).Supplies[^1].Volts);
        }

        var third = Write(ElectrodeCommand.SetVolts(file, e.Name, null, 1.0, "tickle", e.Element, 0.05).Text);
        Assert.Equal(["second", "tickle"], ElectrodeCommand.List(third).Electrodes.First(o => o.Name == e.Name && o.Element == e.Element).Supplies.Skip(had).Select(s => s.Drive));
        output.WriteLine($"{name}: {e.Name}, {had} before");
    }

    private double[] Frequencies(string path, int element)
    {
        var field = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root).Model!.Fields[element];

        return [.. (field.Solve?.Drives ?? field.Solve3D!.Drives).Select(d => Math.Round(d.FrequencyHz, 3))];
    }

    /// <summary>A generator is made under a name of its own, and one that is there is used and not made again.</summary>
    [Fact]
    public void AnotherGeneratorNeedsANameOfItsOwn()
    {
        static EinzelError Refused(Action act) => Assert.Throws<EinzelException>(act).Error;

        var path = Model("quadrupole-rf");
        Assert.Contains("--drive excite", Refused(() => ElectrodeCommand.SetVolts(path, "rodXPlus", null, 5.0, null, null, 0.1)).Suggestion, StringComparison.Ordinal);
        Assert.Contains("--drive excite", Refused(() => ElectrodeCommand.SetVolts(path, "rodXPlus", null, 5.0, " ", null, 0.1)).Suggestion, StringComparison.Ordinal);
        Assert.Contains("no name for a generator", Refused(() => ElectrodeCommand.SetVolts(path, "rodXPlus", null, 5.0, "--", null, 0.1)).Constraint, StringComparison.Ordinal);

        // The first had no name, and is given one the new one does not have.
        File.WriteAllText(path, ElectrodeCommand.SetVolts(path, "rodXPlus", null, 5.0, "rf", null, 0.1).Text);
        Assert.Equal(["main", "rf"], ElectrodeCommand.List(path).Electrodes[0].Supplies.Select(s => s.Drive));
        Assert.Contains("already", Refused(() => ElectrodeCommand.SetVolts(path, "rodXPlus", null, 5.0, "rf", null, 0.2)).Constraint, StringComparison.Ordinal);

        // A first one may be named as it is made.
        var lens = Model("einzel-lens");
        File.WriteAllText(lens, ElectrodeCommand.SetVolts(lens, "center", null, 5.0, "guide", null, 0.7).Text);
        var made = Assert.Single(ElectrodeCommand.List(lens).Electrodes.First(e => e.Name == "center").Supplies);
        Assert.Equal(("guide", 5.0), (made.Drive, made.Volts));
        Assert.Contains("guideFrequency", File.ReadAllText(lens), StringComparison.Ordinal);
    }

    /// <summary>What has no one answer is refused, and says what to do.</summary>
    [Fact]
    public void WhatHasNoOneAnswerIsRefused()
    {
        static EinzelError Refused(Action act) => Assert.Throws<EinzelException>(act).Error;

        var funnel = Refused(() => ElectrodeCommand.SetVolts(Model("ion-funnel"), "ring-3", 5.0));
        Assert.Contains("do not all have the same potential", funnel.Constraint, StringComparison.Ordinal);
        Assert.Contains("dcGradient", funnel.Suggestion, StringComparison.Ordinal);

        var lens = Model("einzel-lens");
        var none = Refused(() => ElectrodeCommand.SetVolts(lens, "center", null, 5.0));
        Assert.Contains("no generator", none.Constraint, StringComparison.Ordinal);
        Assert.Contains("--rf-mhz", none.Suggestion, StringComparison.Ordinal);
        Assert.Contains("more than zero", Refused(() => ElectrodeCommand.SetVolts(lens, "center", null, 5.0, null, null, 0.0)).Constraint, StringComparison.Ordinal);
        Assert.Contains("more than zero", Refused(() => ElectrodeCommand.SetVolts(lens, "center", null, 5.0, null, null, double.NaN)).Constraint, StringComparison.Ordinal);
        Assert.Contains("no amplitude", Refused(() => ElectrodeCommand.SetVolts(lens, "center", 5.0, null, null, null, 1.0)).Constraint, StringComparison.Ordinal);
        Assert.Contains("gives nothing", Refused(() => ElectrodeCommand.SetVolts(lens, "center", null, 0.0, null, null, 1.0)).Constraint, StringComparison.Ordinal);
        Assert.Contains("nothing to set", Refused(() => ElectrodeCommand.SetVolts(lens, "center", null)).Constraint, StringComparison.Ordinal);
        Assert.Contains("no amplitude", Refused(() => ElectrodeCommand.SetVolts(lens, "center", 5.0, null, "rf")).Constraint, StringComparison.Ordinal);

        var guide = Refused(() => ElectrodeCommand.SetVolts(Model("traveling-wave-guide"), "ring", null, 5.0));
        Assert.Contains("wave, confine", guide.Suggestion, StringComparison.Ordinal);

        var mirror = Model("planar-mirror-pair");
        var board = ElectrodeCommand.List(mirror).Electrodes.First(e => e.Shape == "edgeProfile");
        Assert.Null(board.Volts);
        Assert.Contains("printed board", Refused(() => ElectrodeCommand.SetVolts(mirror, board.Name, 5.0, element: board.Element)).Constraint, StringComparison.Ordinal);

        // What it holds already is said and is not an error, so two can be given where one is right.
        var (text, same) = ElectrodeCommand.SetVolts(lens, "center", 500.0);
        Assert.Contains("500 V already", Assert.Single(same.Changed), StringComparison.Ordinal);
        Assert.Equal(500.0, Setting(text, "centerPotential"));
    }

    /// <summary>A potential a phase of the sequence sets is not taken for the electrode's own setting.</summary>
    [Fact]
    public void APotentialThatAPhaseSetsIsSaidToBe()
    {
        var found = 0;

        foreach (var name in DeviceTemplates.Names())
        {
            var path = Model(name);
            var text = File.ReadAllText(path);

            if (!text.Contains("\"set\"", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var e in ElectrodeCommand.List(path).Electrodes.Where(e => e.Volts is not null))
            {
                var (after, outcome) = ElectrodeCommand.SetVolts(path, e.Name, e.Volts + 1.0, element: e.Element);

                if (outcome.Notes.Any(n => n.StartsWith("a phase of the sequence sets", StringComparison.Ordinal)))
                {
                    found++;
                    Assert.Contains(ModelJson.Parse(after).Parameters!.Keys, k => k.EndsWith("PotentialOffset", StringComparison.Ordinal));
                }
            }
        }

        output.WriteLine($"{found} electrodes set by a phase");
        Assert.True(found > 0);
    }

    /// <summary>
    /// An electrode given a formula follows the settings in it: through the setting it had to itself, or written in the electrode where
    /// it shared one, and no other electrode changes.
    /// </summary>
    [Fact]
    public void AFormulaIsFollowed()
    {
        var path = Model("empty-flat-box");
        File.WriteAllText(path, ParameterCommand.Add(path, "rodRF", "V", 400.0).Text);

        var (text, outcome) = ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From("= rodRF / 8"), ElectrodeVolts.From("-rodRF"), rfMegahertz: 2.0);
        Assert.True(outcome.Applied, string.Join(" ", outcome.Errors.Select(e => e.Constraint)));
        Assert.Equal((50.0, "0 -400 at 0"), Held(text, _root)["0 plate"]);

        // Its potential had a setting of its own, which is kept and holds the formula; its amplitude had none and needs none.
        var made = ModelJson.Parse(text).Parameters!;
        Assert.Equal("rodRF / 8", made["platePotential"].Expression);
        Assert.Null(made["platePotential"].Value);
        Assert.DoesNotContain(made.Keys, k => k.Contains("mplitude", StringComparison.Ordinal));

        File.WriteAllText(path, text);
        File.WriteAllText(path, OutlineCommand.WithParameter(path, "rodRF", 800.0));
        Assert.Equal((100.0, "0 -800 at 0"), Held(File.ReadAllText(path), _root)["0 plate"]);

        var listed = ElectrodeCommand.List(path).Electrodes.Single();
        Assert.Equal(("rodRF / 8", "-rodRF"), (listed.Formula, listed.Supplies.Single().Formula));

        // A number over it is a trim, and what it still follows is named; a formula again leaves nothing of the trim.
        (text, outcome) = ElectrodeCommand.SetVolts(path, "plate", 90.0, -700.0);
        Assert.Equal((90.0, "0 -700 at 0"), Held(text, _root)["0 plate"]);
        Assert.Contains(outcome.Notes, n => n.EndsWith("change rodRF", StringComparison.Ordinal));
        Assert.DoesNotContain(outcome.Notes, n => n.Contains("platePotential", StringComparison.Ordinal));
        Assert.Contains("plateAmplitudeOffset", ModelJson.Parse(text).Parameters!.Keys);

        File.WriteAllText(path, text);
        (text, outcome) = ElectrodeCommand.SetVolts(path, "plate", null, ElectrodeVolts.From("rodRF"));
        Assert.Equal("0 800 at 0", Held(text, _root)["0 plate"].Taps);
        Assert.DoesNotContain("plateAmplitudeOffset", ModelJson.Parse(text).Parameters!.Keys);

        // One rod of a set that shares a setting is given its own formula, and the others keep theirs.
        var trap = Model("quadrupole");
        var before = Held(File.ReadAllText(trap), _root);
        var rod = ElectrodeCommand.List(trap).Electrodes[0];
        Assert.NotNull(rod.Formula);
        (text, outcome) = ElectrodeCommand.SetVolts(trap, rod.Name, ElectrodeVolts.From($"2 * ({rod.Formula})"), element: rod.Element);
        Assert.True(outcome.Applied);
        var after = Held(text, _root);
        Assert.Equal([$"0 {rod.Name}"], before.Keys.Where(k => after[k] != before[k]));
        Assert.Equal(2.0 * before[$"0 {rod.Name}"].Volts, after[$"0 {rod.Name}"].Volts, 9);
    }

    /// <summary>A setting a phase gives values to is not made a formula, which would switch the phase off.</summary>
    [Fact]
    public void ASettingAPhaseSetsIsNotTied()
    {
        var path = Model("empty-flat-box");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["sequence"] = System.Text.Json.Nodes.JsonNode.Parse(
            """[ { "name": "hold", "duration": { "value": 5, "unit": "us" }, "set": { "platePotential": { "value": 5, "unit": "V" } } } ]""");
        File.WriteAllText(path, root.ToJsonString());
        Assert.Empty(ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root).Errors);

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From("20 * platePotential")));
        Assert.Contains("a phase of the sequence sets platePotential", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// Nor is an electrode taken from under a phase that drives it through a longer formula: the phase went on setting what no longer
    /// reached it. One of several that a phase drives together may be, and is told.
    /// </summary>
    [Fact]
    public void AnElectrodeAPhaseDrivesIsNotTakenFromItUnsaid()
    {
        var path = Model("empty-flat-box");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["sequence"] = System.Text.Json.Nodes.JsonNode.Parse(
            """[ { "name": "hold", "duration": { "value": 5, "unit": "us" }, "set": { "platePotential": { "value": 5, "unit": "V" } } } ]""");
        root["parameters"]!["other"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 7, "unit": "V" }""");
        root["fields"]![0]!["solve"]!["electrodes"]![0]!["potential"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "expression": "(platePotential) + plateOffset" }""");
        root["parameters"]!["plateOffset"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 1, "unit": "V" }""");
        File.WriteAllText(path, root.ToJsonString());

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From("other")));
        Assert.Contains("a phase of the sequence sets platePotential", refused.Error.Constraint, StringComparison.Ordinal);

        // It still follows the phase.
        Assert.True(ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From("other + platePotential")).Outcome.Applied);

        var twin = root["fields"]![0]!["solve"]!["electrodes"]![0]!.DeepClone();
        (twin["name"], twin["minX"], twin["maxX"]) = ("twin", System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 10, "unit": "mm" }"""), System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 11, "unit": "mm" }"""));
        root["fields"]![0]!["solve"]!["electrodes"]!.AsArray().Add(twin);
        File.WriteAllText(path, root.ToJsonString());

        var outcome = ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From("other")).Outcome;
        Assert.True(outcome.Applied);
        Assert.Contains("a phase of the sequence sets platePotential, which 'plate' no longer follows", outcome.Notes);
    }

    /// <summary>A setting left with nothing to do is named.</summary>
    [Fact]
    public void ASettingLeftWithNothingToDoIsNamed()
    {
        var path = Model("empty-flat-box");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["parameters"]!["other"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 7, "unit": "V" }""");
        root["fields"]![0]!["solve"]!["electrodes"]![0]!["potential"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "expression": "2 * platePotential" }""");
        File.WriteAllText(path, root.ToJsonString());

        Assert.Equal(["nothing uses the setting platePotential any longer"], ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From("other")).Outcome.Notes);
    }

    /// <summary>A formula that cannot be worked out, or that is over a length, changes nothing and says why.</summary>
    [Theory]
    [InlineData("= noSuch * 2", "noSuch")]
    [InlineData("= boxLength", "potential")]
    [InlineData("= platePotential", "platePotential")]
    [InlineData("= ", "formula")]
    public void AFormulaThatGivesNoVoltsIsRefused(string formula, string said)
    {
        var path = Model("empty-flat-box");
        string why;

        try
        {
            var (_, outcome) = ElectrodeCommand.SetVolts(path, "plate", ElectrodeVolts.From(formula));
            Assert.False(outcome.Applied);
            why = string.Join(" ", outcome.Errors.Select(e => $"{e.Path} {e.Constraint} {e.Suggestion}"));
        }
        catch (EinzelException refused)
        {
            why = $"{refused.Error.Constraint} {refused.Error.Suggestion}";
        }

        output.WriteLine(why);
        Assert.Contains(said, why, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One added at a formula has it in a setting of its own, as one added at a number has the number, and follows it.</summary>
    [Fact]
    public void ANewElectrodeCanFollowASetting()
    {
        var path = Model("empty-round-box");
        File.WriteAllText(path, ParameterCommand.Add(path, "stepVolts", "V", 12.0).Text);

        Assert.Equal(0, Program.Main(
            ["electrode", "add", path, "--shape", "rectangle", "--name", "back", "--at-mm", "90", "--size-mm", "2", "--inner-mm", "0", "--outer-mm", "14", "--volts", "= 9 * stepVolts"]));

        var made = ModelJson.Parse(File.ReadAllText(path)).Parameters!["backPotential"];
        Assert.Equal(("9 * stepVolts", null), (made.Expression, made.Value));
        Assert.Equal(108.0, Held(File.ReadAllText(path), _root)["0 back"].Volts, 9);

        File.WriteAllText(path, OutlineCommand.WithParameter(path, "stepVolts", 10.0));
        Assert.Equal(90.0, Held(File.ReadAllText(path), _root)["0 back"].Volts, 9);

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Add(path, new NewElectrode("rectangle", [50.0, 10.0]) { SizeMm = [1.0, 1.0], Volts = ElectrodeVolts.From("= ") }));
        Assert.Equal(FlagPath.Of("volts"), refused.Error.Path);
    }

    /// <summary>An electrode connected to the only generator without saying which is still connected to it when there are two.</summary>
    [Fact]
    public void AConnectionThatNamedNoGeneratorKeepsTheOneItHad()
    {
        var path = Model("empty-flat-box");
        File.WriteAllText(path, ElectrodeCommand.SetVolts(path, "plate", null, 100.0, rfMegahertz: 1.0).Text);

        // The long form of what that wrote, with nothing in it saying which generator.
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        var plate = root["fields"]![0]!["solve"]!["electrodes"]![0]!.AsObject();
        plate["taps"] = new JsonArray(new JsonObject { ["amplitude"] = plate["driveAmplitude"]!.DeepClone() });
        plate.Remove("driveAmplitude");
        File.WriteAllText(path, root.ToJsonString());
        Assert.Equal(100.0, ElectrodeCommand.List(path).Electrodes.Single().Supplies.Single().Volts);

        var (text, outcome) = ElectrodeCommand.SetVolts(path, "plate", null, 4.0, "excite", rfMegahertz: 0.1);

        Assert.True(outcome.Applied, string.Join("; ", outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, text);
        Assert.Equal([("rf", 100.0), ("excite", 4.0)], ElectrodeCommand.List(path).Electrodes.Single().Supplies.Select(s => (s.Drive, s.Volts!.Value)));
    }
}
