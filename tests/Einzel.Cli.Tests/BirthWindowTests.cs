using System.Text.Json;

using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Fields.Analytic;
using Einzel.Transport;
using Einzel.Transport.Integration;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a source may launch its ions over a window of time, and that an ion born later
/// meets the instrument later.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is arithmetic. In no field an ion arrives its flight after it is born,
/// so its arrival less <c>L / v</c> is its birth. Where a uniform field is switched on after a
/// hold, an ion at rest born during the hold waits for the switch and arrives at the hold
/// plus <c>sqrt(2 d m / (q E))</c> whenever it was born, and one born after the switch arrives
/// that long after its own birth. And an ion born a time t into a sinusoidal drive flies as
/// an ion born at zero into the same drive advanced by t, which is a drive written with a
/// phase and involves no clock being shifted.
/// </para>
/// <para>
/// The control throughout is the same model with no window: every ion launched from the same
/// place at the same velocity, and a flight that differs by its birth and nothing else.
/// </para>
/// </remarks>
public sealed class BirthWindowTests(ITestOutputHelper output) : IDisposable
{
    private const double Charge = 1.602176634e-19;
    private const double Dalton = 1.66053906660e-27;
    private const double LengthMm = 40.0;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-birth-window-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// A thermal beam in no field: each ion arrives its own flight after its own birth, the
    /// births are spread evenly over the window, and the window moves no ion's launch.
    /// </summary>
    [Fact]
    public void InNoFieldAnIonArrivesItsFlightAfterItIsBorn()
    {
        const int Ions = 1200;
        const double WindowUs = 3.0;
        const string Thermal = """ "ions": 1200, "seed": 20240101, "temperature": { "value": 300.0, "unit": "K" } """;

        var plain = Events(Run(Write(Beam($"{{ {Thermal} }}"), "plain")));
        var windowed = Events(Run(Write(
            Beam($$"""{ {{Thermal}}, "birthWindow": { "value": {{WindowUs}}, "unit": "us" } }"""), "windowed")));

        var births = Births(Ions, 20240101, WindowUs * 1e-6);

        Assert.Equal(Ions, plain.Count);
        Assert.Equal(Ions, windowed.Count);

        var worst = 0.0;

        for (var k = 0; k < Ions; k++)
        {
            // The launch is not moved: the ion ends where it ended with no window, to the bit.
            Assert.Equal(plain[k].GetProperty("yMm").GetDouble(), windowed[k].GetProperty("yMm").GetDouble());
            Assert.Equal(plain[k].GetProperty("zMm").GetDouble(), windowed[k].GetProperty("zMm").GetDouble());

            var late = windowed[k].GetProperty("timeUs").GetDouble() - plain[k].GetProperty("timeUs").GetDouble();

            Assert.InRange(late, 0.0, WindowUs);
            worst = Math.Max(worst, Math.Abs(late - (births[k] * 1e6)));
        }

        // Evenly over the window: a mean of half of it and a spread of it over root twelve,
        // each within four of its own standard errors.
        var mean = births.Average() * 1e6;
        var spread = Math.Sqrt(births.Sum(b => ((b * 1e6) - mean) * ((b * 1e6) - mean)) / (Ions - 1));
        var uniform = WindowUs / Math.Sqrt(12.0);

        output.WriteLine(
            $"{Ions} ions over {WindowUs} us: each late by its own birth to {worst:E2} us; births mean {mean:F4} us "
            + $"against {WindowUs / 2.0:F4}, spread {spread:F4} against {uniform:F4}");

        Assert.True(worst <= 1e-9, $"{worst:E2} us");
        Assert.True(Math.Abs(mean - (WindowUs / 2.0)) <= 4.0 * uniform / Math.Sqrt(Ions));
        Assert.True(Math.Abs(spread - uniform) <= 4.0 * uniform * Math.Sqrt(0.4 / Ions));

        // And raising the ion count leaves the birth of every ion already there alone.
        var more = Births(2 * Ions, 20240101, WindowUs * 1e-6);

        Assert.Equal(births, more.Take(Ions));
    }

    /// <summary>
    /// A field switched on after a hold: an ion at rest born during the hold arrives when
    /// one born at the start does, and one born after the switch arrives its own traverse
    /// after its own birth.
    /// </summary>
    [Fact]
    public void AnIonBornDuringAHoldWaitsForThePush()
    {
        const int Ions = 300;
        const double HoldUs = 2.0;
        const double WindowUs = 5.0;

        var run = Run(Write(Pulsed($$"""{ "ions": {{Ions}}, "seed": 7, "birthWindow": { "value": {{WindowUs}}, "unit": "us" } }""")));
        var events = Events(run);
        var births = Births(Ions, 7, WindowUs * 1e-6);

        // From rest across 20 mm of 20 kV/m.
        var traverseUs = Math.Sqrt(2.0 * 0.02 * (500.0 * Dalton) / (Charge * 2.0e4)) * 1e6;

        var during = 0;
        var after = 0;
        var worst = 0.0;

        for (var k = 0; k < Ions; k++)
        {
            var bornUs = births[k] * 1e6;
            var expected = Math.Max(bornUs, HoldUs) + traverseUs;

            Assert.Equal("StopConditionMet", events[k].GetProperty("outcome").GetString());
            worst = Math.Max(worst, Math.Abs(events[k].GetProperty("timeUs").GetDouble() - expected));

            if (bornUs < HoldUs)
            {
                during++;
            }
            else
            {
                after++;
            }
        }

        output.WriteLine(
            $"{during} ions born during the hold arrive at {HoldUs + traverseUs:F9} us and {after} born after it "
            + $"at their birth plus {traverseUs:F9}: worst {worst:E2} us");

        // Both kinds are in the cloud, or the test is of one of them.
        Assert.InRange(during, 50, Ions - 50);
        Assert.True(worst <= 1e-8, $"{worst:E2} us");

        // The one ion the flight time is reported for is born at zero.
        Assert.True(Math.Abs(run.GetProperty("flightTime").GetProperty("value").GetDouble() - (HoldUs + traverseUs)) <= 1e-8);
    }

    /// <summary>
    /// An ion born a time into a sinusoidal drive flies as an ion born at zero into the drive
    /// written that much further on, by its phase.
    /// </summary>
    [Fact]
    public void AnIonBornLaterMeetsADriveAtALaterPhase()
    {
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var frequency = Quantity.From(1.0, "MHz");
        var launch = new PhaseState(new Vec3(4e-4, -2.5e-4, 0.0), new Vec3(30.0, 0.0, 2000.0));
        var settings = new IntegrationSettings { RelativeTolerance = 1e-11, MaximumFlightTime = 12e-6 };

        IdealQuadrupoleRf Drive(RfWaveform? waveform = null) => IdealQuadrupoleRf.Create(
            Quantity.From(4.0, "V"), Quantity.From(150.0, "V"), frequency, Quantity.From(4.0, "mm"), waveform);

        var atZero = TrajectoryIntegrator.Integrate(launch, species, Drive(), settings);
        var worst = 0.0;
        var moved = 0.0;

        foreach (var bornUs in new[] { 0.137, 0.25, 0.61, 1.9, 7.3 })
        {
            var born = bornUs * 1e-6;
            var (met, limits) = Commands.DeclaredFlight.Born(Drive(), settings, born);

            Assert.Equal(settings.MaximumFlightTime - born, limits.MaximumFlightTime);

            var late = TrajectoryIntegrator.Integrate(launch, species, met, limits);

            // The drive advanced by the birth: its phase in turns is the frequency times it.
            var advanced = Drive(new RfWaveform.Harmonic([new HarmonicTerm(1, 1.0, 1.0e6 * born)]));
            var same = TrajectoryIntegrator.Integrate(launch, species, advanced, limits);

            var apart = (late.FinalState.Position - same.FinalState.Position).Length;
            var fromZero = (late.FinalState.Position - atZero.FinalState.Position).Length;

            output.WriteLine(
                $"born at {bornUs} us: {apart:E2} m from the drive written {bornUs} cycles on, {fromZero:E2} m from the ion born at zero");

            worst = Math.Max(worst, apart);
            moved = Math.Max(moved, fromZero);
        }

        // The same flight by two routes, and a different one from the ion born at zero: a
        // birth that did not reach the field would pass the first and fail the second.
        Assert.True(worst <= 1e-9, $"{worst:E2} m");
        Assert.True(moved >= 1e-5, $"{moved:E2} m");

        // Born at zero, the field and the settings are the ones handed in.
        var (field, unchanged) = Commands.DeclaredFlight.Born(Drive(), settings, 0.0);

        Assert.IsType<IdealQuadrupoleRf>(field);
        Assert.Same(settings, unchanged);
    }

    /// <summary>A crossing of a recording plane is timed on the instrument's clock, birth included.</summary>
    [Fact]
    public void ARecordedCrossingIsTimedFromTheInstrumentsClock()
    {
        const string Cold = """{ "ions": 40, "seed": 3, "birthWindow": { "value": 2.0, "unit": "us" } }""";

        var run = Run(Write(Beam(Cold, record: """{ "planes": [ { "name": "halfWay", "planePoint": { "value": [20, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] }""")));
        var events = Events(run);
        var births = Births(40, 3, 2e-6);

        var rows = File.ReadAllLines(Path.Combine(_root, "results", "model.crossings.csv"))
            .Skip(1)
            .Select(row => row.Split(','))
            .ToList();

        Assert.Equal(40, rows.Count);

        foreach (var row in rows)
        {
            var ion = int.Parse(row[1], System.Globalization.CultureInfo.InvariantCulture);
            var crossedUs = double.Parse(row[4], System.Globalization.CultureInfo.InvariantCulture);
            var bornUs = births[ion] * 1e6;
            var arrivedUs = events[ion].GetProperty("timeUs").GetDouble();

            // Half way in space is half way in time between the birth and the arrival.
            Assert.True(Math.Abs(crossedUs - (0.5 * (bornUs + arrivedUs))) <= 1e-9, $"ion {ion}: {crossedUs} us");
        }
    }

    /// <summary>Refused where an ion is not flown alone on its own clock, each at the key.</summary>
    [Fact]
    public void AWindowIsRefusedWhereItCannotAct()
    {
        const string Window = """ "birthWindow": { "value": 2.0, "unit": "us" } """;

        void Refused(string json, string says)
        {
            var errors = Errors(json);

            Assert.Contains(errors, e => e.Path == "/source/cloud/birthWindow" && e.Constraint.Contains(says, StringComparison.Ordinal));
        }

        // Space charge flies the packet on one clock.
        Refused(
            Beam($$"""{ "ions": 20, "transverseSpread": { "value": 0.1, "unit": "mm" }, {{Window}} }""", spaceCharge: "direct"),
            "one clock");

        // An ion born at the flight-time limit is never flown.
        Refused(Beam("""{ "ions": 20, "birthWindow": { "value": 500.0, "unit": "us" } }"""), "before the flight-time limit");

        // A magnetic field is not carried by the wrapper that shifts an ion's clock.
        Refused(
            Beam($"{{ \"ions\": 20, {Window} }}", extraField: """, { "type": "uniformMagnetic", "fluxDensity": { "value": [0, 0, 0.01], "unit": "T" } }"""),
            "magnetic");

        // Negative, and not a time.
        Assert.Contains(
            Errors(Beam("""{ "ions": 20, "birthWindow": { "value": -1.0, "unit": "us" } }""")),
            e => e.Path == "/source/cloud/birthWindow");
        Assert.Contains(
            Errors(Beam("""{ "ions": 20, "birthWindow": { "value": 1.0, "unit": "mm" } }""")),
            e => e.Path == "/source/cloud/birthWindow");

        // The controls: the same models with no window validate, so each refusal is the window's.
        Assert.Empty(Errors(Beam("""{ "ions": 20, "transverseSpread": { "value": 0.1, "unit": "mm" } }""", spaceCharge: "direct")));
        Assert.Empty(Errors(Beam($"{{ \"ions\": 20, {Window} }}")));
    }

    /// <summary>A density has no ion to be born late.</summary>
    [Fact]
    public void AWindowIsRefusedInADensityRun()
    {
        var example = Path.Combine(_root, "models", "tube.json");

        Assert.Equal(0, Cli("init", _root).ExitCode);
        Assert.Equal(0, Cli("new", example, "--from-example", "drift-tube-diffusion").ExitCode);

        var text = File.ReadAllText(example);
        const string Anchor = "\"cloud\": {";

        Assert.Contains(Anchor, text, StringComparison.Ordinal);
        File.WriteAllText(
            example,
            text.Replace(Anchor, Anchor + " \"birthWindow\": { \"value\": 2.0, \"unit\": \"us\" },", StringComparison.Ordinal));

        var (exit, stdout, _) = Cli("validate", example, "--json");

        Assert.Equal(1, exit);
        Assert.Contains("/source/cloud/birthWindow", stdout, StringComparison.Ordinal);
        Assert.Contains("rate", stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// A picture's ion is born when the run's ion of that index is: through a driven
    /// quadrupole each drawn path ends where the run says that ion ended.
    /// </summary>
    [Fact]
    public void ADrawnIonIsBornWhenTheRunsIonIs()
    {
        const int Ions = 12;

        var windowed = Write(Guide($$"""{ "ions": {{Ions}}, "seed": 11, "birthWindow": { "value": 1.0, "unit": "us" } }"""), "guide");
        var plain = Write(Guide($$"""{ "ions": {{Ions}}, "seed": 11 }"""), "guide-plain");

        var drawn = Commands.ViewportCommand.Execute(windowed).Trajectories;
        var flown = Commands.FiguresOfMerit.FlyCloud(Compile(windowed)).Events;
        var together = Commands.FiguresOfMerit.FlyCloud(Compile(plain)).Events;

        Assert.Equal(Ions, drawn.Count);
        Assert.Equal(Ions, flown.Count);

        var apart = 0.0;

        for (var index = 0; index < Ions; index++)
        {
            var end = flown[index].Position;
            var last = drawn[index].PointsMm[^1];

            Assert.Equal(end.X * 1e3, last[0]);
            Assert.Equal(end.Y * 1e3, last[1]);
            Assert.Equal(end.Z * 1e3, last[2]);

            apart = Math.Max(apart, (end - together[index].Position).Length);
        }

        // The control: born all at once the ions are one ion and end at one place, and the
        // window moves where they end by far more than any rounding. A picture that flew
        // every ion from zero would draw that one place twelve times.
        Assert.Single(together.Select(e => e.Position).Distinct());
        Assert.True(flown.Select(e => e.Position).Distinct().Count() == Ions);

        output.WriteLine($"{Ions} ions through a driven quadrupole over one period of births: ends up to {apart * 1e3:F4} mm from the ion born at zero, each drawn where it was flown");

        Assert.True(apart >= 1e-5, $"{apart:E2} m");
    }

    /// <summary>A comparison of the two modes refuses a window, which only one of them could apply.</summary>
    [Fact]
    public void AComparisonOfModesRefusesAWindow()
    {
        var path = Write(Beam("""{ "ions": 20, "birthWindow": { "value": 2.0, "unit": "us" } }"""));
        var (exit, stdout, stderr) = Cli("compare", path, "--json");

        Assert.NotEqual(0, exit);
        Assert.Contains("/source/cloud/birthWindow", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>The schema an agent reads lists the window.</summary>
    [Fact]
    public void TheSchemaListsTheWindow()
    {
        var (exit, stdout, _) = Cli("schema", "--json");

        Assert.Equal(0, exit);

        var cloud = JsonDocument.Parse(stdout).RootElement.GetProperty("$defs").GetProperty("CloudDocument");

        Assert.True(cloud.GetProperty("properties").TryGetProperty("birthWindow", out _));
    }

    /// <summary>The birth of each of a cloud's ions, as the engine draws it for that ion.</summary>
    private static double[] Births(int ions, int seed, double windowSeconds)
    {
        var settings = new IonCloudSettings { Ions = ions, Seed = seed, BirthWindowSeconds = windowSeconds };

        return [.. Enumerable.Range(0, ions).Select(ion => IonCloud.BirthTime(settings, ion))];
    }

    private static List<JsonElement> Events(JsonElement run) =>
        [.. run.GetProperty("ensemble").GetProperty("events").EnumerateArray()];

    /// <summary>A source at the origin in empty space, flying along x to an end plane.</summary>
    private static string Beam(string cloud, string? record = null, string? spaceCharge = null, string extraField = "") => $$"""
        {
          "schemaVersion": "0.27",
          "name": "birth-beam",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 1.0, "unit": "V" },
            "cloud": {{cloud}}
          },
          "fields": [ { "type": "fieldFree" }{{extraField}} ],
          "detector": {
            "planePoint": { "value": [{{LengthMm}}, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          {{(record is null ? string.Empty : $"\"record\": {record},")}}
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }{{(spaceCharge is null ? string.Empty : $", \"spaceCharge\": \"{spaceCharge}\"")}}
          }
        }
        """;

    /// <summary>An ion launched off the axis of an ideal RF quadrupole, flying along it to an end plane.</summary>
    private static string Guide(string cloud) => $$"""
        {
          "schemaVersion": "0.27",
          "name": "birth-guide",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.4, -0.25, 0.0], "unit": "mm" },
            "direction": { "value": [0, 0, 1] },
            "accelerationPotential": { "value": 5.0, "unit": "V" },
            "cloud": {{cloud}}
          },
          "fields": [
            {
              "type": "idealQuadrupoleRf",
              "directPotential": { "value": 4.0, "unit": "V" },
              "driveAmplitude": { "value": 150.0, "unit": "V" },
              "driveFrequency": { "value": 1.0, "unit": "MHz" },
              "inscribedRadius": { "value": 4.0, "unit": "mm" }
            }
          ],
          "detector": {
            "planePoint": { "value": [0.0, 0.0, 20.0], "unit": "mm" },
            "normal": { "value": [0, 0, -1] }
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-10,
            "maximumFlightTime": { "value": 100.0, "unit": "us" }
          }
        }
        """;

    private static CompiledModel Compile(string path)
    {
        var validation = ModelValidator.Validate(
            Io.ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(validation.IsValid);

        return validation.Model!;
    }

    /// <summary>An ion at rest, held for two microseconds and then pushed across 20 mm by 20 kV/m.</summary>
    private static string Pulsed(string cloud) => $$"""
        {
          "schemaVersion": "0.27",
          "name": "birth-pulsed",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "parameters": { "pushField": { "value": 0.0, "unit": "V/m" } },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 0.0, "unit": "V" },
            "cloud": {{cloud}}
          },
          "sequence": [
            { "name": "hold", "duration": { "value": 2.0, "unit": "us" } },
            { "name": "push", "duration": { "value": 50.0, "unit": "us" }, "set": { "pushField": { "value": 20000.0, "unit": "V/m" } } }
          ],
          "fields": [ { "type": "uniform", "field": { "expression": ["pushField", "0", "0"] } }, { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [20.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-11,
            "maximumFlightTime": { "value": 100.0, "unit": "us" }
          }
        }
        """;

    private string Write(string json, string name = "model")
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Cli("init", _root).ExitCode);
        }

        var path = Path.Combine(_root, "models", name + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Cli("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(exit == 0 && stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");
        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static IReadOnlyList<Core.Errors.EinzelError> Errors(string json)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!;
        return ModelValidator.Validate(document).Errors;
    }

    private static (int ExitCode, string Stdout, string Stderr) Cli(params string[] args)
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
