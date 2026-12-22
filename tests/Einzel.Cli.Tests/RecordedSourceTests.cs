using System.Globalization;
using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a run may start from the ions another run recorded, each in the state and at the time
/// it was recorded, moved and turned to where the second model has them.
/// </summary>
/// <remarks>
/// The sharp statement is that a flight cut in two at a plane is the flight. It is made in a
/// driven field, where an ion started at the wrong instant meets the drive at another phase and
/// ends elsewhere, and made again with the second half written along another axis, where a wrong
/// turn or a turn about the wrong point does. The rest is arithmetic on a recording written out
/// by hand.
/// </remarks>
public sealed class RecordedSourceTests(ITestOutputHelper output) : IDisposable
{
    private const string Header =
        "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s,kinetic_energy_eV,charge";

    private const double Dalton = 1.66053906660e-27;
    private const double Charge = 1.602176634e-19;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-recorded-source-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Forty ions born over a period of a quadrupole's drive, recorded 8 mm down it and flown on
    /// from there by a second model, end where and when the one flight ends them.
    /// </summary>
    [Fact]
    public void AFlightCutInTwoAtAPlaneIsTheFlight()
    {
        var whole = Events(Run(Write(Guide(), "whole")));
        var second = Events(Run(Write(Onward("whole", "\"timeZero\": { \"value\": 0, \"unit\": \"us\" }"), "second")));

        // The control: the recording's first crossing taken as zero, so that every ion meets
        // the drive at another phase.
        var shifted = Events(Run(Write(Onward("whole", null), "shifted")));

        Assert.Equal(40, whole.Count);
        Assert.Equal(40, second.Count);

        var (time, place) = Apart(whole, second, (x, y, z) => (x, y, z));
        var (_, elsewhere) = Apart(whole, shifted, (x, y, z) => (x, y, z));

        output.WriteLine($"cut in two: times to {time:E2} us, places to {place:E2} mm; at another phase {elsewhere:E2} mm");

        Assert.True(time <= 1e-9, $"{time:E2} us");
        Assert.True(place <= 1e-6, $"{place:E2} mm");
        Assert.True(elsewhere >= 1e-2, $"{elsewhere:E2} mm");
    }

    /// <summary>
    /// The second half written along x and 3 mm from its origin: the recording's x, y and z are
    /// that model's y, z and x, which is a quarter turn about z and then one about y.
    /// </summary>
    [Fact]
    public void TheSecondModelMayHaveAnAxisOfItsOwn()
    {
        const string Placed = """
            "timeZero": { "value": 0, "unit": "us" },
            "pivot": { "value": [0, 0, 8], "unit": "mm" },
            "position": { "value": [3, 0, 0], "unit": "mm" },
            "rotate": [ { "about": "z", "halfTurns": { "value": 0.5, "unit": "1" } },
                        { "about": "y", "halfTurns": { "value": 0.5, "unit": "1" } } ]
            """;

        var whole = Events(Run(Write(Guide(), "whole")));
        var turned = Events(Run(Write(Onward("whole", Placed, axis: "x"), "turned")));

        var (time, place) = Apart(whole, turned, (x, y, z) => (z - 8.0 + 3.0, x, y));

        output.WriteLine($"along another axis: times to {time:E2} us, places to {place:E2} mm");

        Assert.True(time <= 1e-9, $"{time:E2} us");
        Assert.True(place <= 1e-6, $"{place:E2} mm");
    }

    /// <summary>
    /// In no field, from a table written by hand: each ion arrives its own distance over its own
    /// speed after its own time, and the one ion a flight time is given for has the mean state.
    /// </summary>
    [Fact]
    public void EachIonArrivesItsOwnFlightAfterItsOwnTime()
    {
        Record("hand", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.5, 1.0, 25000.0, y: 0.2), Row(4, 12.0, 1.0, 30000.0, y: -0.4));

        var run = Run(Write(Free("hand")));
        var events = Events(run);
        double[] speed = [20000.0, 25000.0, 30000.0];
        double[] born = [0.0, 0.5, 2.0];
        double[] y = [0.0, 0.2, -0.4];

        for (var k = 0; k < 3; k++)
        {
            Assert.Equal("StopConditionMet", events[k].GetProperty("outcome").GetString());
            Assert.Equal(born[k] + (0.039 / speed[k] * 1e6), events[k].GetProperty("timeUs").GetDouble(), 11);
            Assert.Equal(y[k], events[k].GetProperty("yMm").GetDouble(), 11);
        }

        Assert.Equal(0.039 / 25000.0 * 1e6, run.GetProperty("flightTime").GetProperty("value").GetDouble(), 11);

        var said = run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray()
            .Single(w => w.GetProperty("code").GetString() == "source.recorded").GetProperty("message").GetString()!;

        Assert.Contains("3 ions", said, StringComparison.Ordinal);
        Assert.Contains("hand.crossings.csv", said, StringComparison.Ordinal);
        Assert.Contains("10 us", said, StringComparison.Ordinal);

        // Their thermal spread is in their velocities already and is not this run's to name.
        Assert.False(run.GetProperty("ensemble").TryGetProperty("turnAroundFwhmNs", out _));
    }

    /// <summary>
    /// The size the diagnostics are told is the packet's at one instant. Two ions crossing a
    /// plane 1 us apart at 20 km/s are 20 mm apart, which the plane they were both read on hides.
    /// </summary>
    [Fact]
    public void ThePacketsSizeIsReadAtOneInstant()
    {
        Record("pair", Row(0, 0.0, 1.0, 20000.0, y: 0.3), Row(1, 1.0, 1.0, 20000.0, y: -0.3));

        var cloud = Compile(Write(Free("pair"))).Cloud;

        Assert.Equal(0.010, cloud.LongitudinalSpreadM, 12);
        Assert.Equal(3e-4 / Math.Sqrt(2.0), cloud.TransverseSpreadM, 12);
        Assert.Equal(0.0, cloud.EnergyFractionSpread, 12);
        Assert.Equal(1e-6, cloud.LastBirthSeconds, 15);
    }

    /// <summary>An ion that crosses twice is started from the crossing asked for, and not guessed at.</summary>
    [Fact]
    public void AnIonThatCrossesTwiceIsStartedFromTheCrossingAskedFor()
    {
        Record(
            "twice",
            Row(0, 1.0, 1.0, -20000.0, crossing: 1), Row(0, 2.0, 1.0, 20000.0, crossing: 2),
            Row(1, 1.5, 1.0, -20000.0, crossing: 1), Row(1, 2.5, 1.0, 20000.0, crossing: 2));

        var either = Errors(Free("twice"));

        Assert.Equal("/source/recorded/crossing", Assert.Single(either).Path);
        Assert.Contains("ion 0", either[0].Constraint, StringComparison.Ordinal);

        foreach (var which in new[] { "\"crossing\": 2", "\"direction\": \"alongNormal\"" })
        {
            var ions = Compile(Write(Free("twice", which))).Cloud.Recorded!;

            Assert.Equal(2, ions.Count);
            Assert.Equal(2e-6, ions.ZeroSeconds, 15);
            Assert.Equal(5e-7, ions.BirthOf(1), 15);
            Assert.True(ions.VelocityOf(0).X > 0.0);
        }
    }

    /// <summary>What is drawn is what is flown: a picture's ions start and end where the run's do.</summary>
    [Fact]
    public void APictureDrawsTheRecordedIons()
    {
        Run(Write(Guide(), "whole"));

        var path = Write(Onward("whole", "\"timeZero\": { \"value\": 0, \"unit\": \"us\" }"), "second");
        var flown = Events(Run(path));
        var drawn = ViewportCommand.Execute(path).Trajectories;

        Assert.Equal(flown.Count, drawn.Count);

        for (var k = 0; k < drawn.Count; k++)
        {
            Assert.Equal(8.0, drawn[k].PointsMm[0][2], 9);
            Assert.Equal(flown[k].GetProperty("xMm").GetDouble(), drawn[k].PointsMm[^1][0], 9);
            Assert.Equal(flown[k].GetProperty("yMm").GetDouble(), drawn[k].PointsMm[^1][1], 9);
        }
    }

    /// <summary>
    /// Two species, each started from its own recording: each is the run of that ion alone.
    /// </summary>
    [Fact]
    public void EachSpeciesMayStartFromARecordingOfItsOwn()
    {
        Record("light", Row(0, 1.0, 1.0, 20000.0, mass: 200.0), Row(1, 1.4, 1.0, 21000.0, mass: 200.0));
        Record("heavy", Row(0, 3.0, 1.0, 10000.0), Row(1, 3.1, 1.0, 11000.0));

        var alone = new[] { Run(Write(Free("light", mass: 200.0), "a")), Run(Write(Free("heavy"), "b")) };

        var both = Free("light").Replace(Ion(500.0), "", StringComparison.Ordinal).Replace(
            Source("light", null),
            $$"""
            "species": [
              { "name": "light", "massToCharge": { "value": 200, "unit": "Da" }, {{Source("light", null).TrimEnd().TrimEnd(',')}} },
              { "name": "heavy", "massToCharge": { "value": 500, "unit": "Da" }, {{Source("heavy", null).TrimEnd().TrimEnd(',')}} }
            ],
            """,
            StringComparison.Ordinal);

        var flown = Run(Write(both, "both")).GetProperty("flown").EnumerateArray().ToList();

        for (var s = 0; s < 2; s++)
        {
            Assert.Equal(
                Events(alone[s]).Select(e => JsonSerializer.Serialize(e)),
                Events(flown[s]).Select(e => JsonSerializer.Serialize(e)));

            // The one ion too, whose speed comes of its own species' mass.
            Assert.Equal(
                At(alone[s].GetProperty("flightTime"), "value"), At(flown[s].GetProperty("flightTime"), "value"), 11);
        }

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "results", "both.manifest.json")));
        var inputs = manifest.RootElement.GetProperty("inputHashes");

        Assert.True(inputs.TryGetProperty("results/light.crossings.csv", out _));
        Assert.True(inputs.TryGetProperty("results/heavy.crossings.csv", out _));
    }

    /// <summary>
    /// The recording is an input: its hash is in the manifest, a changed one makes the result
    /// out of date, and a run that would write over its own is refused before it flies.
    /// </summary>
    [Fact]
    public void TheRecordingIsAnInputOfTheRun()
    {
        Record("hand", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.5, 1.0, 25000.0));
        Run(Write(Free("hand"), "next"));

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "results", "next.manifest.json")));

        Assert.True(manifest.RootElement.GetProperty("inputHashes").TryGetProperty("results/hand.crossings.csv", out _));
        Assert.Equal(0, Cli("verify", "--project", _root).ExitCode);

        Record("hand", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.6, 1.0, 25000.0));

        Assert.NotEqual(0, Cli("verify", "--project", _root).ExitCode);

        var again = Free("hand").Replace(
            "\"transport\"",
            """
            "record": { "planes": [ { "name": "end", "planePoint": { "value": [30, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] },
            "transport"
            """,
            StringComparison.Ordinal);
        var before = File.ReadAllText(Path.Combine(_root, "results", "hand.crossings.csv"));
        var (exit, stdout, stderr) = Cli("run", Write(again, "hand"), "--json", "--project", _root);

        Assert.NotEqual(0, exit);
        Assert.Contains("/source/recorded/file", stdout + stderr, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_root, "results", "hand.crossings.csv")));
    }

    /// <summary>Everything a recorded source refuses, each at the place in the document to change.</summary>
    [Theory]
    [InlineData("position", "/source/position")]
    [InlineData("cloud", "/source/cloud")]
    [InlineData("noFile", "/source/recorded/file")]
    [InlineData("missingFile", "/source/recorded/file")]
    [InlineData("noPlane", "/source/recorded/plane")]
    [InlineData("otherPlane", "/source/recorded/plane")]
    [InlineData("direction", "/source/recorded/direction")]
    [InlineData("noneThatWay", "/source/recorded/direction")]
    [InlineData("noSuchCrossing", "/source/recorded/crossing")]
    [InlineData("crossingZero", "/source/recorded/crossing")]
    [InlineData("population", "/source/recorded/population")]
    [InlineData("lateZero", "/source/recorded/timeZero")]
    [InlineData("axis", "/source/recorded/rotate/0/about")]
    [InlineData("otherMass", "/source/recorded/file")]
    [InlineData("otherCharge", "/source/recorded/file")]
    [InlineData("notATable", "/source/recorded/file")]
    [InlineData("cutShort", "/source/recorded/file")]
    [InlineData("notANumber", "/source/recorded/file")]
    [InlineData("spaceCharge", "/source/recorded")]
    [InlineData("magnet", "/source/recorded")]
    [InlineData("spaceChargeAtOnce", "/source/recorded")]
    [InlineData("magnetAtOnce", "/source/recorded")]
    [InlineData("allInMetal", "/source/recorded")]
    [InlineData("tooLate", "/source/recorded")]
    [InlineData("diffusion", "/source/recorded")]
    public void WhatItCannotDoIsRefusedAtItsKey(string what, string path)
    {
        Record("hand", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.5, 1.0, 25000.0));

        // Every ion at one instant, which a birth window would not refuse.
        Record("once", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.0, 1.0, 25000.0));

        var results = Path.Combine(_root, "results");
        File.WriteAllText(Path.Combine(results, "notATable.crossings.csv"), "time,ions\n1,2\n");
        File.WriteAllText(Path.Combine(results, "cutShort.crossings.csv"), $"{Header}\n{Row(0, 10.0, 1.0, 20000.0)}\nexit,1,1,1,10");
        File.WriteAllText(
            Path.Combine(results, "notANumber.crossings.csv"),
            $"{Header}\n{Row(0, 10.0, 1.0, 20000.0).Replace("20000", "NaN", StringComparison.Ordinal)}\n");

        var model = what switch
        {
            "position" => Free("hand").Replace("\"source\": {", "\"source\": { \"position\": { \"value\": [0, 0, 0], \"unit\": \"mm\" },", StringComparison.Ordinal),
            "cloud" => Free("hand").Replace("\"source\": {", "\"source\": { \"cloud\": { \"ions\": 5 },", StringComparison.Ordinal),
            "noFile" => Free("hand").Replace("\"file\": \"../results/hand.crossings.csv\",", "", StringComparison.Ordinal),
            "missingFile" => Free("nowhere"),
            "noPlane" => Free("hand").Replace("\"plane\": \"exit\"", "\"crossing\": 1", StringComparison.Ordinal),
            "otherPlane" => Free("hand").Replace("\"plane\": \"exit\"", "\"plane\": \"entrance\"", StringComparison.Ordinal),
            "direction" => Free("hand", "\"direction\": \"up\""),
            "noneThatWay" => Free("hand", "\"direction\": \"againstNormal\""),
            "noSuchCrossing" => Free("hand", "\"crossing\": 3"),
            "crossingZero" => Free("hand", "\"crossing\": 0"),
            "population" => Free("hand", "\"population\": 0"),
            "lateZero" => Free("hand", "\"timeZero\": { \"value\": 10.2, \"unit\": \"us\" }"),
            "axis" => Free("hand", "\"rotate\": [ { \"about\": \"w\", \"halfTurns\": { \"value\": 1, \"unit\": \"1\" } } ]"),
            "otherMass" => Free("hand", mass: 501.0),
            "otherCharge" => Free("hand", mass: 250.0).Replace("\"chargeNumber\": 1", "\"chargeNumber\": 2", StringComparison.Ordinal),
            "notATable" or "cutShort" or "notANumber" => Free(what),
            "spaceCharge" => Free("hand").Replace("\"mode\": \"trajectory\"", "\"mode\": \"trajectory\", \"spaceCharge\": \"direct\"", StringComparison.Ordinal),
            "magnet" => Free("hand").Replace(
                "{ \"type\": \"fieldFree\" }", "{ \"type\": \"uniformMagnetic\", \"fluxDensity\": { \"value\": [0, 0, 1], \"unit\": \"mT\" } }", StringComparison.Ordinal),
            "spaceChargeAtOnce" => Free("once").Replace("\"mode\": \"trajectory\"", "\"mode\": \"trajectory\", \"spaceCharge\": \"direct\"", StringComparison.Ordinal),
            "magnetAtOnce" => Free("once").Replace(
                "{ \"type\": \"fieldFree\" }", "{ \"type\": \"uniformMagnetic\", \"fluxDensity\": { \"value\": [0, 0, 1], \"unit\": \"mT\" } }", StringComparison.Ordinal),
            "allInMetal" => Round("hand", radius: 2.0),
            "tooLate" => Free("hand", "\"timeZero\": { \"value\": -600, \"unit\": \"us\" }"),
            _ => Free("once").Replace(
                "\"mode\": \"trajectory\"",
                """
                "mode": "diffusion",
                "gas": { "model": "langevin", "polarizability": { "value": 1.74, "unit": "Å^3" }, "pressure": { "value": 1, "unit": "mbar" }, "temperature": { "value": 300, "unit": "K" }, "mass": { "value": 28, "unit": "Da" } },
                "mobility": { "zeroField": { "value": 0.1, "unit": "m^2/(V s)" } },
                "densityGrid": { "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" }, "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" }, "intervalsX": 32, "intervalsY": 8 }
                """,
                StringComparison.Ordinal),
        };

        var errors = Errors(model);

        output.WriteLine(string.Join("\n", errors.Select(e => $"{e.Path}: {e.Constraint}")));

        Assert.Contains(errors, error => error.Path == path);

        // The same model with nothing wrong with it is accepted.
        Assert.Empty(Errors(Free("hand")));
    }

    /// <summary>
    /// How many ions a species stands for is the species' to say. A recording that says it too, the
    /// model's or the species' own, is refused where it does.
    /// </summary>
    [Fact]
    public void APopulationIsSaidOnceForASpecies()
    {
        Record("light", Row(0, 1.0, 1.0, 20000.0, mass: 200.0), Row(1, 1.4, 1.0, 21000.0, mass: 200.0));
        Record("heavy", Row(0, 3.0, 1.0, 10000.0), Row(1, 3.1, 1.0, 11000.0));

        Assert.Empty(Errors(Both(null)));
        Assert.Equal("/species/0/source/recorded/population", Assert.Single(Errors(Both("\"population\": 100000"))).Path);

        var shared = Both(null).Replace("\"species\": [", Source("heavy", "\"population\": 100000") + "\"species\": [", StringComparison.Ordinal)
            .Replace(", " + Bare("heavy", null), "", StringComparison.Ordinal);

        Assert.Equal("/source/recorded/population", Assert.Single(Errors(shared)).Path);
        Assert.Empty(Errors(shared.Replace(", \"population\": 100000", "", StringComparison.Ordinal)));

        string Both(string? more) => Free("light").Replace(Ion(500.0), "", StringComparison.Ordinal).Replace(
            Source("light", null),
            $$"""
            "species": [
              { "name": "light", "population": 1000, "massToCharge": { "value": 200, "unit": "Da" }, {{Bare("light", more)}} },
              { "name": "heavy", "massToCharge": { "value": 500, "unit": "Da" }, {{Bare("heavy", null)}} }
            ],
            """,
            StringComparison.Ordinal);

        static string Bare(string from, string? more) => Source(from, more).TrimEnd().TrimEnd(',');
    }

    /// <summary>
    /// Ions recorded round a central electrode start round one: their mean is inside it and none
    /// of them is, so they fly, every one, and the run says what became of the ion at the mean.
    /// With one of them in the metal the run counts it.
    /// </summary>
    [Fact]
    public void IonsRoundAnElectrodeAreNotInIt()
    {
        // A ring of eight at 3 mm, about a rod of 2 mm on the axis.
        Record("ring", [.. Enumerable.Range(0, 8).Select(k => Row(
            k, 0.0, 1.0, 20000.0, y: 3.0 * Math.Cos(Math.PI * k / 4), z: 3.0 * Math.Sin(Math.PI * k / 4)))]);

        var run = Run(Write(Round("ring", radius: 2.0)));
        var codes = Codes(run);

        Assert.Equal(8, run.GetProperty("ensemble").GetProperty("arrived").GetInt32());
        Assert.Contains("source.recorded-mean-in-conductor", codes);
        Assert.DoesNotContain("source.recorded-in-conductor", codes);

        Record("one", Row(0, 0.0, 1.0, 20000.0, y: 1.0), Row(1, 0.0, 1.0, 20000.0, y: 3.0), Row(2, 0.0, 1.0, 20000.0, y: 4.0));

        var partly = Run(Write(Round("one", radius: 2.0)));

        Assert.Equal(2, partly.GetProperty("ensemble").GetProperty("arrived").GetInt32());
        Assert.StartsWith("1 of the 3 recorded ions", Said(partly, "source.recorded-in-conductor"), StringComparison.Ordinal);
        Assert.DoesNotContain("source.recorded-mean-in-conductor", Codes(partly));
    }

    /// <summary>
    /// A run in gas gives the ions of a recording collisions of their own: not those an ion of the
    /// same number meets from an ordinary source under the same seed, and not those it meets from
    /// another recording. The same recording gives the same ones again.
    /// </summary>
    /// <remarks>
    /// Every run here starts the same two ions in the same state in the same gas, so with the
    /// streams made from the seed and the ion's number alone all of them would end alike. The
    /// recordings differ in when the ions crossed, which this run's own zero takes out again.
    /// </remarks>
    [Fact]
    public void TheIonsOfARecordingHaveCollisionsOfTheirOwn()
    {
        const string Gas = """
            "gas": { "model": "langevin", "polarizability": { "value": 1.74, "unit": "Å^3" }, "pressure": { "value": 0.01, "unit": "mbar" }, "temperature": { "value": 300, "unit": "K" }, "mass": { "value": 28, "unit": "Da" } },
            """;

        Record("early", Row(0, 1.0, 0.0, 2000.0), Row(1, 1.0, 0.0, 2000.0));
        Record("late", Row(0, 7.0, 0.0, 2000.0), Row(1, 7.0, 0.0, 2000.0));

        var volts = (0.5 * 500.0 * Dalton * 2000.0 * 2000.0 / Charge).ToString("R", CultureInfo.InvariantCulture);
        var drawn = InGas(Free("early")).Replace(
            Source("early", null),
            $$"""
            "source": { "position": { "value": [0, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                        "accelerationPotential": { "value": {{volts}}, "unit": "V" }, "cloud": { "ions": 2 } },
            """,
            StringComparison.Ordinal);

        var ends = new[] { drawn, InGas(Free("early")), InGas(Free("late")), InGas(Free("early")) }
            .Select((model, k) => Events(Run(Write(model, "gas" + k))).Select(ion => (At(ion, "xMm"), At(ion, "yMm"))).ToList())
            .ToList();

        output.WriteLine(string.Join("\n", ends.Select(two => string.Join("  ", two))));

        for (var ion = 0; ion < 2; ion++)
        {
            Assert.NotEqual(ends[0][ion], ends[1][ion]);
            Assert.NotEqual(ends[1][ion], ends[2][ion]);
            Assert.Equal(ends[1][ion], ends[3][ion]);
        }

        static string InGas(string model) => model
            .Replace("\"mode\": \"trajectory\",", "\"mode\": \"trajectory\"," + Gas, StringComparison.Ordinal);
    }

    /// <summary>
    /// A recording checked out with other line endings is the same recording. One number changed in
    /// it is another, and a manifest that holds the hash of the bytes as they are still stands.
    /// </summary>
    [Fact]
    public void ARecordingWithOtherLineEndingsIsTheSameInput()
    {
        Record("hand", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.5, 1.0, 25000.0));

        var table = Path.Combine(_root, "results", "hand.crossings.csv");
        var unix = File.ReadAllText(table).ReplaceLineEndings("\n");

        File.WriteAllText(table, unix);
        Run(Write(Free("hand"), "next"));

        File.WriteAllText(table, unix.ReplaceLineEndings("\r\n"));
        Assert.Equal(0, Cli("verify", "--project", _root).ExitCode);

        // As manifests were written before: the hash of the bytes as they are.
        var manifest = Path.Combine(_root, "results", "next.manifest.json");
        var written = File.ReadAllText(manifest);

        File.WriteAllText(manifest, written.Replace(
            Einzel.Project.ContentHash.OfInputFile(table), Einzel.Project.ContentHash.OfFile(table), StringComparison.Ordinal));
        Assert.NotEqual(written, File.ReadAllText(manifest));
        Assert.Equal(0, Cli("verify", "--project", _root).ExitCode);

        File.WriteAllText(table, unix.Replace("20000", "20001", StringComparison.Ordinal));
        Assert.NotEqual(0, Cli("verify", "--project", _root).ExitCode);
    }

    /// <summary>In a file that is not text a carriage return is data, and its hash keeps it.</summary>
    [Fact]
    public void ABinaryInputIsHashedAsItIs()
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, "part.stl");

        File.WriteAllBytes(path, [0, 1, 13, 10, 2]);
        var one = Einzel.Project.ContentHash.OfInputFile(path);

        File.WriteAllBytes(path, [0, 1, 10, 2]);
        Assert.NotEqual(one, Einzel.Project.ContentHash.OfInputFile(path));
        Assert.False(Einzel.Project.ContentHash.MatchesInput(path, one));
    }

    /// <summary>A comparison of the two modes refuses recorded ions, which a density cannot start from.</summary>
    [Fact]
    public void AComparisonOfModesRefusesRecordedIons()
    {
        Record("hand", Row(0, 10.0, 1.0, 20000.0), Row(1, 10.5, 1.0, 25000.0));

        var (exit, stdout, stderr) = Cli("compare", Write(Free("hand")), "--json");

        Assert.NotEqual(0, exit);
        Assert.Contains("/source/recorded", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>A plane whose name a spreadsheet would run is written guarded, and read back by its name.</summary>
    [Fact]
    public void APlaneIsFoundByTheNameItWasGiven()
    {
        Run(Write(Guide().Replace("\"name\": \"exit\"", "\"name\": \"-exit, left\"", StringComparison.Ordinal), "whole"));

        var path = Write(Onward("whole", null).Replace("\"plane\": \"exit\"", "\"plane\": \"-exit, left\"", StringComparison.Ordinal), "second");

        Assert.Equal(40, Compile(path).Cloud.Ions);
    }

    /// <summary>The furthest any ion's time and place are from another run's, its places mapped first.</summary>
    private static (double TimeUs, double PlaceMm) Apart(
        List<JsonElement> one, List<JsonElement> other, Func<double, double, double, (double X, double Y, double Z)> map)
    {
        var time = 0.0;
        var place = 0.0;

        for (var k = 0; k < one.Count; k++)
        {
            var (x, y, z) = map(At(one[k], "xMm"), At(one[k], "yMm"), At(one[k], "zMm"));

            time = Math.Max(time, Math.Abs(At(one[k], "timeUs") - At(other[k], "timeUs")));
            place = new[] { place, Math.Abs(x - At(other[k], "xMm")), Math.Abs(y - At(other[k], "yMm")), Math.Abs(z - At(other[k], "zMm")) }.Max();
        }

        return (time, place);
    }

    private static double At(JsonElement ion, string key) => ion.GetProperty(key).GetDouble();

    private static List<JsonElement> Events(JsonElement run) =>
        [.. run.GetProperty("ensemble").GetProperty("events").EnumerateArray()];

    /// <summary>A row of a recording: an ion crossing the plane 'exit' at x, along x.</summary>
    private static string Row(
        int ion, double timeUs, double x, double speed, double y = 0.0, int crossing = 1, double mass = 500.0, double z = 0.0) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"exit,{ion},{crossing},{Math.Sign(speed)},{timeUs:R},{x:R},{y:R},{z:R},{speed:R},0,0,{0.5 * mass * Dalton * speed * speed / Charge:R},1");

    private void Record(string name, params string[] rows)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Cli("init", _root).ExitCode);
        }

        Directory.CreateDirectory(Path.Combine(_root, "results"));
        File.WriteAllLines(Path.Combine(_root, "results", name + ".crossings.csv"), rows.Prepend(Header));
    }

    private static string Ion(double mass) => string.Create(
        CultureInfo.InvariantCulture,
        $"\"ion\": {{ \"massToCharge\": {{ \"value\": {mass:R}, \"unit\": \"Da\" }}, \"chargeNumber\": 1 }},");

    private static string Source(string from, string? more) => $$"""
        "source": { "recorded": { "file": "../results/{{from}}.crossings.csv", "plane": "exit"{{(more is null ? "" : ", " + more)}} } },
        """;

    /// <summary>Empty space to a plane 40 mm along x, started from a recording.</summary>
    private static string Free(string from, string? more = null, double mass = 500.0) => $$"""
        {
          "schemaVersion": "0.35",
          "name": "from-recorded",
          {{Ion(mass)}}
          {{Source(from, more)}}
          "fields": [ { "type": "fieldFree" } ],
          "detector": { "planePoint": { "value": [40, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "mode": "trajectory", "relativeTolerance": 1e-10, "maximumFlightTime": { "value": 500, "unit": "us" } }
        }
        """;

    /// <summary>
    /// A grounded rod along the axis of a grounded can, from 0 to 10 mm, so no field at all: what
    /// is left is where the metal is.
    /// </summary>
    private static string Round(string from, double radius) => Free(from).Replace(
        "{ \"type\": \"fieldFree\" }",
        string.Create(CultureInfo.InvariantCulture, $$"""
        { "type": "solved2d", "solve": { "symmetry": "cylindrical",
          "minX": { "value": -5, "unit": "mm" }, "maxX": { "value": 15, "unit": "mm" }, "minY": { "value": 0, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
          "cellSize": { "value": 0.5, "unit": "mm" }, "bottomEdge": "neumann",
          "electrodes": [ { "name": "rod", "shape": "rectangle", "potential": { "value": 0, "unit": "V" },
            "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 10, "unit": "mm" }, "minY": { "value": 0, "unit": "mm" }, "maxY": { "value": {{radius:R}}, "unit": "mm" } } ] } }
        """),
        StringComparison.Ordinal);

    private static List<string> Codes(JsonElement run) =>
        [.. run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!)];

    private static string Said(JsonElement run, string code) => run.GetProperty("flightTime").GetProperty("warnings")
        .EnumerateArray().Single(w => w.GetProperty("code").GetString() == code).GetProperty("message").GetString()!;

    /// <summary>Ions born over a period of an ideal RF quadrupole's drive, recorded 8 mm along it.</summary>
    private static string Guide() => $$"""
        {
          "schemaVersion": "0.35",
          "name": "guide",
          {{Ion(500.0)}}
          "source": {
            "position": { "value": [0.4, -0.25, 0.0], "unit": "mm" },
            "direction": { "value": [0, 0, 1] },
            "accelerationPotential": { "value": 5.0, "unit": "V" },
            "cloud": { "ions": 40, "seed": 5, "temperature": { "value": 300, "unit": "K" }, "birthWindow": { "value": 1.0, "unit": "us" } }
          },
          "fields": [ {{Quadrupole("z")}} ],
          "detector": { "planePoint": { "value": [0, 0, 20], "unit": "mm" }, "normal": { "value": [0, 0, -1] } },
          "record": { "planes": [ { "name": "exit", "planePoint": { "value": [0, 0, 8], "unit": "mm" }, "normal": { "value": [0, 0, 1] } } ] },
          "transport": { "mode": "trajectory", "relativeTolerance": 1e-12, "maximumFlightTime": { "value": 100, "unit": "us" } }
        }
        """;

    /// <summary>The same quadrupole from 8 mm on, along z where it was or along x from 3 mm.</summary>
    private static string Onward(string from, string? more, string axis = "z") => $$"""
        {
          "schemaVersion": "0.35",
          "name": "onward",
          {{Ion(500.0)}}
          {{Source(from, more)}}
          "fields": [ {{Quadrupole(axis)}} ],
          "detector": { "planePoint": { "value": {{(axis == "z" ? "[0, 0, 20]" : "[15, 0, 0]")}}, "unit": "mm" }, "normal": { "value": {{(axis == "z" ? "[0, 0, -1]" : "[-1, 0, 0]")}} } },
          "transport": { "mode": "trajectory", "relativeTolerance": 1e-12, "maximumFlightTime": { "value": 100, "unit": "us" } }
        }
        """;

    private static string Quadrupole(string axis) => $$"""
        { "type": "idealQuadrupoleRf", "axis": "{{axis}}",
          "directPotential": { "value": 4.0, "unit": "V" }, "driveAmplitude": { "value": 150.0, "unit": "V" },
          "driveFrequency": { "value": 1.0, "unit": "MHz" }, "inscribedRadius": { "value": 4.0, "unit": "mm" } }
        """;

    private static CompiledModel Compile(string path)
    {
        var validation = ModelValidator.Validate(
            Io.ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(validation.IsValid, string.Join("\n", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return validation.Model!;
    }

    private IReadOnlyList<Core.Errors.EinzelError> Errors(string json) =>
        ModelValidator.Validate(Io.ModelJson.Parse(json), null, Path.Combine(_root, "models")).Errors;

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
