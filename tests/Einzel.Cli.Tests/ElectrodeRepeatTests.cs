using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary><c>einzel electrode repeat</c>: one electrode made the first of a row of them, which stays one thing to edit.</summary>
public sealed class ElectrodeRepeatTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-row").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped device.</summary>
    public static TheoryData<string> Templates() => [.. DeviceTemplates.Names()];

    private string New(string template)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");

        ProjectCommands.New(path, "template", template);
        return path;
    }

    private static void Do(string path, (string Text, ElectrodeEditOutcome Outcome) edit)
    {
        Assert.True(edit.Outcome.Applied, string.Join("; ", edit.Outcome.Errors.Select(e => e.Constraint)));
        File.WriteAllText(path, edit.Text);
    }

    // Where each electrode of a field is, in millimeters, and what it holds.
    private static List<(string Name, double[] Low, double[] High, double Volts, double Rf)> Parts(string path, int element = 0)
    {
        var read = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));
        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => $"{e.Path} {e.Constraint}")));
        var field = read.Model!.Fields[element];

        return field.Solve3D is { } volume
            ? [.. volume.Electrodes.Select(e => (e.Name, new[] { 1e3 * e.Bounds.MinX, 1e3 * e.Bounds.MinY, 1e3 * e.Bounds.MinZ }, new[] { 1e3 * e.Bounds.MaxX, 1e3 * e.Bounds.MaxY, 1e3 * e.Bounds.MaxZ }, e.Potential, e.Taps.Sum(t => t.Amplitude)))]
            : [.. field.Solve!.Electrodes.Select(e => (e, Box: ElectrodeCommand.PlaneBounds(e))).Where(e => e.Box is not null).Select(e => (e.e.Name, e.Box!.Value.Low, e.Box.Value.High, e.e.Potential, e.e.Taps.Sum(t => t.Amplitude)))];
    }

    /// <summary>A plate with a hole in it becomes evenly spaced plates each with its hole, a step apart in potential, and they move and grow as one.</summary>
    [Fact]
    public void EachStandsAStepFromTheOneBeforeWithItsHole()
    {
        // The plate is 35 to 65, 9 to 13 and -9 to 9 mm; thinner, there is room along x.
        var path = New("empty-3d-box");
        Assert.Equal(0, Program.Main(["outline", path, "--set", "plateSizeX=2"]));
        Assert.Equal(0, Program.Main(["outline", path, "--set", "plateCenterX=20"]));
        Do(path, ElectrodeCommand.Cut(path, "plate", new NewHole { RadiusMm = 1.0, Through = "x", AtMm = [20.0, 11.5, 2.0] }));
        var volts = Parts(path).Single().Volts;

        Do(path, ElectrodeCommand.Repeat(path, "plate", new ElectrodeRow(4, [6.0, 0.0, 0.5]) { StepVolts = -7.0 }));
        Check(0.0, 2.0);

        Do(path, ElectrodeCommand.Move(path, "plate", [1.5, 0.0, 0.0]));
        Check(1.5, 2.0);

        // How many, how far and how much are settings.
        Assert.Equal(0, Program.Main(["outline", path, "--set", "plateSizeX=3"]));
        Check(1.5, 3.0);
        Assert.Equal(0, Program.Main(["outline", path, "--set", "plateCount=6"]));
        Assert.Equal(6, Parts(path).Count);
        Assert.False(ElectrodeCommand.List(path).Electrodes.Single().Repeats);
        Assert.Contains("'plateCount'", Refused(() => ElectrodeCommand.Repeat(path, "plate", new ElectrodeRow(2, [6.0, 0.0, 0.0]))).Suggestion, StringComparison.Ordinal);

        void Check(double by, double thick)
        {
            var parts = Parts(path);
            Assert.Equal(["plate-0", "plate-1", "plate-2", "plate-3"], parts.Select(p => p.Name));
            var metal = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, null).Model!.Fields[0].Solve3D!.Electrodes;

            for (var i = 0; i < 4; i++)
            {
                var middle = 20.0 + by + (6.0 * i);
                Close([middle - (0.5 * thick), 9.0, -9.0 + (0.5 * i)], parts[i].Low);
                Close([middle + (0.5 * thick), 13.0, 9.0 + (0.5 * i)], parts[i].High);
                Assert.Equal(volts - (7.0 * i), parts[i].Volts, 9);
                Assert.True(metal[i].SignedDistance(1e-3 * middle, 0.0115, 1e-3 * (2.0 + (0.5 * i))) > 0.0);
                Assert.True(metal[i].SignedDistance(1e-3 * middle, 0.0115, 1e-3 * (3.2 + (0.5 * i))) < 0.0);
            }
        }
    }

    /// <summary>Every other one has its RF in the opposite phase, and none does where that is not asked for.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheRfAlternates(bool alternate)
    {
        var path = New("empty-round-box");
        Assert.Equal(0, Program.Main(["outline", path, "--set", "ringSizeX=2"]));
        var row = new ElectrodeRow(5, [4.0, 0.0]) { Alternate = true };

        Assert.Contains("no RF", Refused(() => ElectrodeCommand.Repeat(path, "ring", row)).Constraint, StringComparison.Ordinal);
        Do(path, ElectrodeCommand.SetVolts(path, "ring", null, 80.0, rfMegahertz: 1.0));
        Do(path, ElectrodeCommand.Repeat(path, "ring", row with { Alternate = alternate }));

        Assert.Equal(Enumerable.Range(0, 5).Select(i => alternate && i % 2 == 1 ? -80.0 : 80.0), Parts(path).Select(p => p.Rf));
    }

    /// <summary>Placed by numbers it is given settings to be placed by, and a shape with no place of its own to add to in the format is given one.</summary>
    [Fact]
    public void OnePlacedByNumbersIsRepeatedToo()
    {
        var path = New("empty-flat-box");
        var root = System.Text.Json.Nodes.JsonNode.Parse(ModelJson.Write(ModelJson.Parse(File.ReadAllText(path))))!;
        root["fields"]![0]!["solve"]!["electrodes"] = System.Text.Json.Nodes.JsonNode.Parse("""
            [{ "name": "rod", "shape": "disk", "potential": { "value": 3, "unit": "V" }, "radius": { "value": 1, "unit": "mm" },
               "centerX": { "value": 0, "unit": "mm" }, "centerY": { "value": 0.4, "unit": "cm" } }]
            """);
        File.WriteAllText(path, root.ToJsonString());

        Do(path, ElectrodeCommand.Repeat(path, "rod", new ElectrodeRow(3, [2.5, -3.0]) { StepVolts = 2.0 }));

        var parts = Parts(path);
        Assert.Equal(3, parts.Count);

        for (var i = 0; i < 3; i++)
        {
            Close([(2.5 * i) - 1.0, 3.0 - (3.0 * i)], parts[i].Low);
            Assert.Equal(3.0 + (2.0 * i), parts[i].Volts, 9);
        }
    }

    /// <summary>As many are suggested as there is room for up to the end of the box, from two to five, with gaps as wide as the ring.</summary>
    [Theory]
    [InlineData(20, 5)]
    [InlineData(74, 4)]
    [InlineData(82, 3)]
    [InlineData(97, 2)]
    public void AsManyAsThereIsRoomFor(double middle, int count)
    {
        // Rings of 4 mm in a box 100 mm long, 8 mm apart.
        var path = New("empty-round-box");
        Assert.Equal(0, Program.Main(["outline", path, "--set", "ringSizeX=4"]));
        Assert.Equal(0, Program.Main(["outline", path, "--set", FormattableString.Invariant($"ringCenterX={middle}")]));

        var row = ElectrodeCommand.SuggestRow(path, "ring", 0)!;
        Assert.Equal((count, 8.0, 0.0), (row.Count, row.ByMm[0], row.ByMm[1]));
    }

    /// <summary>What is no row is refused with what to do about it.</summary>
    [Fact]
    public void WhatIsNoRowSaysSo()
    {
        var path = New("empty-3d-box");
        string Why(int count, params double[] by) => Refused(() => ElectrodeCommand.Repeat(path, "plate", new ElectrodeRow(count, by))).Constraint;

        Assert.Contains("2 to 1000", Why(1, 40, 0, 0), StringComparison.Ordinal);
        Assert.Contains("2 to 1000", Why(1001, 40, 0, 0), StringComparison.Ordinal);
        Assert.Contains("3 numbers", Why(3, 40, 0), StringComparison.Ordinal);
        Assert.Contains("not all of them zero", Why(3, 0, 0, 0), StringComparison.Ordinal);

        // Its names have to be its own.
        Do(path, ElectrodeCommand.Copy(path, "plate", [0.0, 6.0, 0.0], "plate-1"));
        Assert.Contains("called 'plate-'", Why(2, 0, -6, 0), StringComparison.Ordinal);
        Do(path, ElectrodeCommand.Remove(path, "plate-1"));

        // 30 by 4 by 18 mm: apart along one axis is enough.
        Assert.Contains("partly inside the one before", Why(3, 29.0, 3.0, 17.0), StringComparison.Ordinal);
        Assert.True(ElectrodeCommand.Repeat(path, "plate", new ElectrodeRow(2, [0.0, 4.0, 0.0])).Outcome.Applied);
        Assert.True(ElectrodeCommand.Repeat(path, "plate", new ElectrodeRow(2, [0.0, -5.0, 0.0])).Outcome.Applied);
    }

    /// <summary>
    /// Every electrode of every shipped device that says it can be repeated is, as suggested: each stands where it should and no other electrode changes,
    /// or the model would not validate with it and is left alone.
    /// </summary>
    /// <param name="template">The device.</param>
    [Theory]
    [MemberData(nameof(Templates))]
    public void EachIsRepeatedAsSuggested(string template)
    {
        var path = New(template);
        var before = File.ReadAllText(path);
        var (made, refused) = (0, 0);

        foreach (var electrode in ElectrodeCommand.List(path).Electrodes)
        {
            var row = ElectrodeCommand.SuggestRow(path, electrode.Name, electrode.Element);
            Assert.Equal(electrode.Repeats, row is not null);

            if (row is null)
            {
                Assert.True(Refused(() => ElectrodeCommand.Repeat(path, electrode.Name, new ElectrodeRow(2, [.. new double[electrode.LowMm?.Count ?? 2].Select(_ => 1.0)]), electrode.Element)).Suggestion!.Length > 0);
                continue;
            }

            var were = Parts(path, electrode.Element);
            var first = were.Single(p => p.Name == electrode.Name);
            var (text, outcome) = ElectrodeCommand.Repeat(path, electrode.Name, row, electrode.Element);

            if (!outcome.Applied)
            {
                refused++;
                output.WriteLine($"{electrode.Name}: {outcome.Errors[0].Constraint[..Math.Min(140, outcome.Errors[0].Constraint.Length)]}");
                continue;
            }

            made++;
            File.WriteAllText(path, text);
            var now = Parts(path, electrode.Element);
            File.WriteAllText(path, before);

            for (var i = 0; i < row.Count; i++)
            {
                var one = now.Single(p => p.Name == $"{electrode.Name}-{i}");
                Close([.. first.Low.Select((l, a) => l + (i * row.ByMm[a]))], one.Low);
                Close([.. first.High.Select((h, a) => h + (i * row.ByMm[a]))], one.High);
                Assert.Equal((first.Volts, first.Rf), (one.Volts, one.Rf));
            }

            var others = now.Where(p => !p.Name.StartsWith(electrode.Name + "-", StringComparison.Ordinal)).ToList();
            Assert.Equal(were.Where(p => p.Name != electrode.Name && !p.Name.StartsWith(electrode.Name + "-", StringComparison.Ordinal)).Select(p => p.Name), others.Select(p => p.Name));
            Assert.All(others, o => Close(were.Single(p => p.Name == o.Name).Low, o.Low));
        }

        output.WriteLine($"{template}: {made} repeated, {refused} refused by the model");
        Assert.True(!template.StartsWith("empty-", StringComparison.Ordinal) || made == 1);
    }

    private static void Close(double[] expected, double[] got) =>
        Assert.All(expected.Zip(got), p => Assert.True(Math.Abs(p.First - p.Second) < 1e-6, $"({string.Join(", ", expected)}) and got ({string.Join(", ", got)})"));

    private static EinzelError Refused(Action act) => Assert.Throws<EinzelException>(act).Error;
}
