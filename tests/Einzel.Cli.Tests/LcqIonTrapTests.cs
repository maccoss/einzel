using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The LCQ's stretched three-dimensional trap (<c>lcq-ion-trap</c>): its published sizes and voltages,
/// and what its stretch is for.
/// </summary>
/// <remarks>
/// <para>
/// The sizes and settings are from theses done on LCQs (Quarmby 1997, McClellan 2000; both University of
/// Florida). The behavior is from J. P. Murphy's (2002), on a trap of the same r0: with the endcaps where
/// the ideal field would have them an ion at the edge of stability swings between the endcaps for over a
/// millisecond before it leaves, and with them moved out it leaves at once.
/// </para>
/// </remarks>
public sealed class LcqIonTrapTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-lcq-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the project.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>8500 V on the ring is m/z 1850 in a normal scan and 2000 at the lower q, as published.</summary>
    /// <remarks>
    /// The voltage limit and the two mass ranges are three published numbers, and the frequency and both radii
    /// have to be right for one formula to join them.
    /// </remarks>
    [Theory]
    [InlineData(0.90, 1850.0)]
    [InlineData(0.83, 2000.0)]
    public void ThePublishedMassRangeIsThePublishedVoltage(double q, double mass)
    {
        var volts = Compiled(("ejectionQ", q), ("ionMass", mass)).Parameters["voltsAtQ"].SiValue;

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"m/z {mass} at q {q}: {volts:F0} V"));

        Assert.InRange(volts, 8500 * 0.996, 8500 * 1.004);
    }

    /// <summary>Whatever the mass in its range, the ring's voltage stays above nothing through the scan and the resonance goes as the mass.</summary>
    [Theory]
    [InlineData(50.0)]
    [InlineData(524.3)]
    [InlineData(2000.0)]
    public void TheVoltagesFollowTheMass(double mass)
    {
        var start = Compiled(("ionMass", mass)).Parameters;
        var end = Compiled(("ionMass", mass), ("scanPosition", 1)).Parameters;
        var aDalton = start["voltsAtQ"].SiValue / mass;

        Assert.True(start["rfAmplitude"].SiValue > 0.5 * start["voltsAtQ"].SiValue, "the ion is held where the scan starts");
        Assert.Equal(24.0, (end["rfAmplitude"].SiValue - start["rfAmplitude"].SiValue) / aDalton, 1e-6);
        Assert.Equal(6.0 * mass / 524.3, start["exciteAmplitude"].SiValue, 1e-9);
        Assert.False(ModelValidator.Validate(ModelJson.Parse(Template(("ionMass", 12)).ToJsonString())).IsValid);
    }

    /// <summary>A size anywhere in its range gives electrodes that do not cross themselves or each other.</summary>
    [Fact]
    public void EveryCornerOfTheSmallSizesValidates()
    {
        (string Name, double Low, double High)[] sizes =
        [
            ("holeRadius", 0.05, 2.0), ("endcapThickness", 0.5, 10.0), ("endcapBackRadius", 2.5, 18.0),
            ("faceOuterRadius", 10.0, 22.0), ("insulatorRadius", 22.05, 45.0), ("endcapHalfSpacing", 7.07, 15.0),
        ];

        for (var corner = 0; corner < 1 << sizes.Length; corner++)
        {
            var at = corner;

            Compiled([.. sizes.Select((s, k) => (s.Name, (at >> k & 1) == 0 ? s.Low : s.High))]);
        }
    }

    /// <summary>The stretch turns the sign of the field's fourth-order term, which the holes would have negative.</summary>
    [Fact]
    public void TheStretchGivesAPositiveOctupoleAndItsAbsenceANegativeOne()
    {
        var stretched = Octupole(7.85);
        var ideal = Octupole(7.07);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"fourth-order term over the quadrupole at r0: stretched {stretched:P2}, unstretched {ideal:P2}"));

        Assert.InRange(stretched, 0.003, 0.012);
        Assert.InRange(ideal, -0.006, -0.001);
    }

    /// <summary>
    /// Sixteen m/z 134 ions taken over the edge of stability with no gas and no resonance, as Murphy did it: how
    /// long each stays after it first swings half way to an endcap.
    /// </summary>
    /// <remarks>
    /// The third case is the control. With the holes all but closed the unstretched trap lets its ions go at
    /// once, so it is the holes that keep them and the stretch that answers the holes.
    /// </remarks>
    [Fact]
    public void AnIonLingersInTheUnstretchedTrapBecauseOfTheHoles()
    {
        Assert.Equal(0, Run("init", _root).Exit);

        var stretched = Lingers("stretched", 7.83, 0.762);
        var ideal = Lingers("ideal", 7.07, 0.762);
        var closed = Lingers("closed", 7.07, 0.05);

        foreach (var (name, times) in new[] { ("stretched", stretched), ("unstretched", ideal), ("unstretched, holes closed", closed) })
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"{name}: {times[0]:F0} to {times[^1]:F0} us, middle {times[times.Length / 2]:F0}"));
        }

        Assert.True(ideal[0] > 100.0, "every ion lingers in the unstretched trap");
        Assert.True(stretched[^1] < 100.0, "and none in the stretched one");
        Assert.True(closed[^1] < 25.0, "nor in the unstretched one with no holes");
    }

    /// <summary>Set to the top of the published mass range and nothing else, every ion leaves before the scan is over; with the scan centered on the formula none does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeavyIonsLeaveWithinTheScan(bool uncalibrated)
    {
        Assert.Equal(0, Run("init", _root).Exit);

        var model = Template(("ionMass", 1850), ("cellSize", 0.1));

        if (uncalibrated)
        {
            model["parameters"]!["massCalibration"]!["value"] = 1;
            model["parameters"]!["exciteAt524"]!["value"] = 6 * 524.3 / 1850;
        }

        model["source"]!["cloud"]!["ions"] = 8;

        var path = Path.Combine(_root, "models", "heavy.json");
        File.WriteAllText(path, model.ToJsonString());

        var run = Run("run", path, "--project", _root, "--json", "--progress", "0");
        using var result = JsonDocument.Parse(run.Stdout);
        var held = result.RootElement.GetProperty("ensemble").GetProperty("events").EnumerateArray()
            .Count(e => e.GetProperty("outcome").GetString() == "MaximumFlightTimeReached");

        Assert.Equal(uncalibrated ? 8 : 0, held);
    }

    private double[] Lingers(string name, double halfSpacing, double hole)
    {
        const double HalfWidth = 8.0;
        const double Held = 20.0;
        const double Scan = 2 * HalfWidth * 180.0;

        var model = Template(
            ("driveFrequency", 1030), ("ionMass", 134), ("ejectionQ", 0.908), ("exciteAt524", 0), ("scanHalfWidth", HalfWidth), ("massCalibration", 1),
            ("launchSpread", 0.05), ("endcapHalfSpacing", halfSpacing), ("holeRadius", hole),
            ("cellSize", 0.1)); // Half the template's mesh, and four times quicker to solve.

        model["sequence"]![0]!["duration"]!["value"] = Held;
        model["sequence"]![1]!["duration"]!["value"] = Scan;
        model["transport"]!["maximumFlightTime"]!["value"] = Held + Scan;
        model["transport"]!.AsObject().Remove("gas");
        model["source"]!["cloud"]!["ions"] = 16;
        model["record"] = JsonNode.Parse(
            """{ "planes": [ { "name": "half", "planePoint": { "value": [3.9, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] }""");

        File.WriteAllText(Path.Combine(_root, "models", name + ".json"), model.ToJsonString());

        var run = Run("run", Path.Combine(_root, "models", name + ".json"), "--project", _root, "--json", "--progress", "0");

        Assert.True(run.Exit == 0, run.Stderr);

        using var result = JsonDocument.Parse(run.Stdout);
        var first = File.ReadLines(Path.Combine(_root, "results", name + ".crossings.csv"))
            .Where(l => l.StartsWith("half,", StringComparison.Ordinal))
            .Select(l => l.Split(','))
            .GroupBy(f => int.Parse(f[1], CultureInfo.InvariantCulture))
            .ToDictionary(g => g.Key, g => g.Min(f => double.Parse(f[4], CultureInfo.InvariantCulture)));

        // Every ion swings out and every ion leaves, so none is missing from the times compared.
        var events = result.RootElement.GetProperty("ensemble").GetProperty("events").EnumerateArray().ToList();

        Assert.Equal(16, events.Count);
        Assert.All(events, e => Assert.NotEqual("MaximumFlightTimeReached", e.GetProperty("outcome").GetString()));

        return [.. events.Select(e => e.GetProperty("timeUs").GetDouble() - first[e.GetProperty("ion").GetInt32()]).Order()];
    }

    /// <summary>The on-axis fourth-order term over the second, both at r0.</summary>
    private double Octupole(double halfSpacing)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, "field.json");
        var values = Path.Combine(_root, "field.csv");

        File.WriteAllText(path, Template(("endcapHalfSpacing", halfSpacing), ("exciteAt524", 0)).ToJsonString());

        Assert.Equal(0, Run("probe", path, "--line-mm", "0,0,0", "--to-mm", "3,0,0", "--samples", "4", "--at-us", "0", "--csv", values).Exit);

        var lines = File.ReadLines(values).Where(l => !l.StartsWith('#')).Select(l => l.Split(',')).ToList();
        var column = Array.FindIndex(lines[0], h => h.StartsWith("potential", StringComparison.Ordinal));
        var potential = lines.Skip(1).Select(l => double.Parse(l[column], CultureInfo.InvariantCulture)).ToArray();

        // V(x) - V(0) = a x^2 + b x^4, from the readings at 2 and 3 mm.
        var (two, three) = ((potential[2] - potential[0]) / 4.0, (potential[3] - potential[0]) / 9.0);
        var b = (three - two) / 5.0;

        return b * 7.07 * 7.07 / (two - (4.0 * b));
    }

    private static CompiledModel Compiled(params (string Name, double Value)[] set)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(Template(set).ToJsonString()));

        Assert.True(
            validation.IsValid,
            validation.IsValid ? string.Empty : string.Join(", ", set.Select(s => $"{s.Name} {s.Value}")) + ": " + validation.Errors[0]);

        return validation.Model!;
    }

    private static JsonNode Template(params (string Name, double Value)[] set)
    {
        var model = JsonNode.Parse(DeviceTemplates.Read("lcq-ion-trap"))!;

        foreach (var (name, value) in set)
        {
            model["parameters"]![name]!["value"] = value;
        }

        return model;
    }

    private static (int Exit, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
