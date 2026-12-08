using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Several ion populations through a timeline, with a beam on some of them, through
/// <c>einzel run</c> (schema 0.18).
/// </summary>
/// <remarks>
/// The model is the corpus drift tube: 38 mm in 2 kV/m, so a mobility of 0.09 m^2/(V s)
/// crosses it in 211.1 us and one of 0.045 in 422.2. Every expectation is that division or a
/// comparison with the single-ion run of the same tube.
/// </remarks>
public sealed class SequencedMixtureTests(ITestOutputHelper output) : IDisposable
{
    private const double Mobility = 0.09;
    private const double TransitSeconds = 211.1e-6;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-seqmix-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Two populations of the single ion's own mobility, with no self-field, are each the
    /// single-ion sequenced run scaled to its population: the same step, the same operator.
    /// </summary>
    [Fact]
    public void PopulationsOfOneMobilityAreEachTheSingleIonRun()
    {
        var single = Run(Tube(model => model["sequence"] = Phases(100, 150)));
        var mixed = Run(Tube(model =>
        {
            Species(model, ("a", Mobility, 10000, null), ("b", Mobility, 30000, null));
            model["sequence"] = Phases(100, 150);
        }));

        var one = single.GetProperty("sequence").GetProperty("phases").EnumerateArray().ToList();
        var many = mixed.GetProperty("sequence").GetProperty("phases").EnumerateArray().ToList();

        for (var i = 0; i < one.Count; i++)
        {
            var held = one[i].GetProperty("population").GetDouble();
            var centre = one[i].GetProperty("centroidMm")[0].GetDouble();
            var rows = many[i].GetProperty("species").EnumerateArray().ToList();

            Assert.Equal(held, rows[0].GetProperty("population").GetDouble(), held * 1e-12);
            Assert.Equal(3.0 * held, rows[1].GetProperty("population").GetDouble(), held * 1e-11);
            Assert.Equal(centre, rows[0].GetProperty("centroidMm")[0].GetDouble(), 1e-9);
            Assert.Equal(centre, rows[1].GetProperty("centroidMm")[0].GetDouble(), 1e-9);

            // The phase's own row is the sum of its populations, and its width the width of
            // their sum - which for two populations of one shape is that shape's.
            Assert.Equal(4.0 * held, many[i].GetProperty("population").GetDouble(), held * 1e-11);
            Assert.Equal(
                one[i].GetProperty("spreadMm")[0].GetDouble(),
                many[i].GetProperty("spreadMm")[0].GetDouble(),
                1e-9);
        }
    }

    /// <summary>
    /// Two mobilities fed as beams: each population the tube holds is its rate times its own
    /// transit, so the slower one holds twice as much at the same rate, and each is handed to
    /// the detector at its own rate.
    /// </summary>
    [Fact]
    public void EachBeamHoldsItsRateTimesItsOwnTransit()
    {
        const double rate = 1.0e8;

        var run = Run(Tube(model =>
        {
            Species(model, ("fast", Mobility, 0, rate), ("slow", Mobility / 2.0, 0, rate));
            model["sequence"] = Phases(1500, 1500);
        }));

        var sequence = run.GetProperty("sequence");
        var species = sequence.GetProperty("species").EnumerateArray().ToDictionary(
            member => member.GetProperty("name").GetString()!);

        var fast = species["fast"];
        var slow = species["slow"];

        output.WriteLine(
            $"fast holds {fast.GetProperty("remaining").GetDouble() / rate * 1e6:F1} us of beam, "
            + $"slow {slow.GetProperty("remaining").GetDouble() / rate * 1e6:F1} us");

        Assert.Equal(rate * 3000e-6, fast.GetProperty("injected").GetDouble(), 1e-3);
        Assert.Equal(rate * 3000e-6, slow.GetProperty("injected").GetDouble(), 1e-3);

        Assert.InRange(fast.GetProperty("remaining").GetDouble() / rate, TransitSeconds * 0.97, TransitSeconds * 1.03);
        Assert.InRange(slow.GetProperty("remaining").GetDouble() / rate, 2.0 * TransitSeconds * 0.97, 2.0 * TransitSeconds * 1.03);

        // Each ledger closes on what its beam added.
        foreach (var member in species.Values)
        {
            var lost = member.GetProperty("losses").EnumerateArray().Sum(l => l.GetProperty("ions").GetDouble());

            Assert.Equal(
                member.GetProperty("launched").GetDouble() + member.GetProperty("injected").GetDouble(),
                member.GetProperty("arrived").GetDouble() + member.GetProperty("remaining").GetDouble() + lost,
                1e-3);
        }

        // In the second phase, long after both transits, each is collected at its rate.
        var last = sequence.GetProperty("phases")[1].GetProperty("species").EnumerateArray().ToList();

        Assert.Equal(rate * 1500e-6, last[0].GetProperty("collected").GetDouble(), rate * 1500e-6 * 0.01);
        Assert.Equal(rate * 1500e-6, last[1].GetProperty("collected").GetDouble(), rate * 1500e-6 * 0.01);

        Assert.Contains("beam.continuous", Codes(run));
        Assert.Contains("mixture.populations", Codes(run));
    }

    /// <summary>
    /// Packets of two mobilities released together arrive apart, each at its own transit, and
    /// each one's spectrum is its own file.
    /// </summary>
    [Fact]
    public void TwoPacketsArriveAtTheirOwnTransits()
    {
        var path = Tube(model =>
        {
            Species(model, ("fast", Mobility, 10000, null), ("slow", Mobility / 2.0, 10000, null));
            // The boundary falls between the two arrivals, so the slower one's are timed in the
            // second phase and have to be put on the instrument's clock.
            model["sequence"] = Phases(300, 1200);
        });

        var run = Run(path);
        var species = run.GetProperty("sequence").GetProperty("species").EnumerateArray().ToList();

        var fast = species[0].GetProperty("meanArrivalUs").GetDouble();
        var slow = species[1].GetProperty("meanArrivalUs").GetDouble();

        output.WriteLine($"fast arrives at {fast:F1} us, slow at {slow:F1} us");

        Assert.InRange(fast, 211.1 * 0.98, 211.1 * 1.02);
        Assert.InRange(slow, 422.2 * 0.98, 422.2 * 1.02);

        var stem = Path.GetFileNameWithoutExtension(path);

        Assert.True(File.Exists(Path.Combine(_root, "results", stem + ".fast.arrivals.csv")));
        Assert.True(File.Exists(Path.Combine(_root, "results", stem + ".slow.arrivals.csv")));
    }

    [Fact]
    public void WhatAMixtureCannotDoIsRefusedByName()
    {
        // A phase that flies trajectories: there is no conversion of several populations.
        var flown = Run(
            Tube(model =>
            {
                Species(model, ("a", Mobility, 10000, null), ("b", Mobility / 2.0, 10000, null));
                model["sequence"] = new JsonArray(
                    new JsonObject { ["name"] = "fly", ["mode"] = "trajectory", ["duration"] = Microseconds(100) });
            }),
            expectRun: false);

        Assert.Contains(Errors(flown), e => e.Path == "/species");

        // One rate on the source does not say which population is arriving.
        var shared = Run(
            Tube(model =>
            {
                Species(model, ("a", Mobility, 10000, null), ("b", Mobility / 2.0, 10000, null));
                model["source"]!["cloud"]!["rate"] = new JsonObject { ["value"] = 1e8, ["unit"] = "1/s" };
            }),
            expectRun: false);

        Assert.Contains(Errors(shared), e => e.Path == "/source/cloud/rate");

        // A population with neither a packet nor a beam is not there.
        var empty = Run(
            Tube(model => Species(model, ("a", Mobility, 10000, null), ("b", Mobility / 2.0, 0, null))),
            expectRun: false);

        Assert.Contains(Errors(empty), e => e.Path == "/species/1/population");

        var negative = Run(
            Tube(model => Species(model, ("a", Mobility, 10000, null), ("b", Mobility / 2.0, 10000, -1.0))),
            expectRun: false);

        Assert.Contains(Errors(negative), e => e.Path == "/species/1/rate");
    }

    /// <summary>
    /// A timeline declared as a solve's stages is the same timeline: a stage that flies
    /// trajectories is refused for a mixture there too.
    /// </summary>
    [Fact]
    public void AStagedTimelineWithATrajectoryStageIsRefused()
    {
        var staged = Run(
            Tube(model =>
            {
                Species(model, ("a", Mobility, 10000, null), ("b", Mobility / 2.0, 10000, null));
                model["fields"]!.AsArray().Add(Plate(
                    minYmm: 4.0,
                    stages: "[ { \"name\": \"hold\", \"mode\": \"diffusion\", \"duration\": { \"value\": 50, \"unit\": \"us\" } }, "
                        + "{ \"name\": \"fly\", \"mode\": \"trajectory\", \"duration\": { \"value\": 50, \"unit\": \"us\" } } ]"));
            }),
            expectRun: false);

        Assert.Contains(Errors(staged), e => e.Path == "/species");
    }

    /// <summary>
    /// A mixture with beams and no sequence says what its beams added, and reports no transit
    /// for a population a beam feeds - its arrivals are timed from the start of the run.
    /// </summary>
    [Fact]
    public void AnUnsequencedMixtureWithABeamSaysSoAndTimesNoTransit()
    {
        var run = Run(Tube(model => Species(model, ("fed", Mobility, 0, 1.0e8), ("packet", Mobility, 10000, null))));

        var species = run.GetProperty("mixture").GetProperty("species").EnumerateArray()
            .ToDictionary(member => member.GetProperty("name").GetString()!);

        Assert.False(species["fed"].TryGetProperty("meanTransitUs", out _));
        Assert.True(species["packet"].TryGetProperty("meanTransitUs", out _));
        Assert.Contains("beam.continuous", Codes(run));

        // What the beam added is counted as launched.
        Assert.Equal(1.0e8 * 3000e-6, species["fed"].GetProperty("launched").GetDouble(), 1.0);
    }

    /// <summary>
    /// A source that overlaps metal says so in a sequenced mixture as in an unsequenced one, each
    /// population's share is a named loss, and a beam landing partly in metal says that too.
    /// </summary>
    [Fact]
    public void ASourceInMetalIsNamedPerPopulationAndWarnedOf()
    {
        var run = Run(Tube(model =>
        {
            Species(model, ("a", Mobility, 10000, 1.0e7), ("b", Mobility / 2.0, 30000, null));
            model["fields"]!.AsArray().Add(Plate(minYmm: 0.5, stages: null));
            model["sequence"] = Phases(50);
        }));

        Assert.Contains("mixture.seed-overlaps-metal", Codes(run));
        Assert.Contains("beam.source-in-conductor", Codes(run));

        var species = run.GetProperty("sequence").GetProperty("species").EnumerateArray().ToList();

        double On(JsonElement member) => member.GetProperty("losses").EnumerateArray()
            .Where(l => l.GetProperty("surface").GetString() == "plate")
            .Sum(l => l.GetProperty("ions").GetDouble());

        // The packets were seeded with one shape, so the plate took the same share of each at
        // the start; 'a' also loses what its beam and its drift put there, so only 'b' is clean.
        Assert.True(On(species[1]) > 0.2 * 30000, "the plate took a named share of the second population");

        foreach (var member in species)
        {
            var lost = member.GetProperty("losses").EnumerateArray().Sum(l => l.GetProperty("ions").GetDouble());

            Assert.Equal(
                member.GetProperty("launched").GetDouble() + member.GetProperty("injected").GetDouble(),
                member.GetProperty("arrived").GetDouble() + member.GetProperty("remaining").GetDouble() + lost,
                1e-3);
        }
    }

    /// <summary>
    /// A species may be named anything distinct; its file is named so that it can be written.
    /// </summary>
    [Fact]
    public void ASpeciesNameThatIsNoFileNameStillGetsItsFile()
    {
        var path = Tube(model =>
        {
            Species(model, ("M+H", Mobility, 10000, null), ("M+H/2", Mobility / 2.0, 10000, null));
            model["sequence"] = Phases(600, 900);
        });

        var run = Run(path);
        var stem = Path.GetFileNameWithoutExtension(path);

        Assert.True(File.Exists(Path.Combine(_root, "results", stem + ".M+H.arrivals.csv")));
        Assert.True(File.Exists(Path.Combine(_root, "results", stem + ".species1.arrivals.csv")));
        Assert.Equal("M+H/2", run.GetProperty("sequence").GetProperty("species")[1].GetProperty("name").GetString());
    }

    /// <summary>
    /// A density asked for at an instant of a sequenced mixture is the populations' sum then,
    /// not the end of the run.
    /// </summary>
    [Fact]
    public void ARecordedInstantIsThePopulationsSumAtThatInstant()
    {
        var path = Tube(model =>
        {
            Species(model, ("a", Mobility, 10000, null), ("b", Mobility / 2.0, 30000, null));
            model["sequence"] = Phases(100, 400);
        });

        var validation = Einzel.Core.Model.ModelValidator.Validate(Einzel.Io.ModelJson.Parse(File.ReadAllText(path)));
        Assert.True(validation.IsValid);

        var model = validation.Model!;
        var field = Einzel.Fields.FieldAssembly.BuildReported(model).Field;
        var gas = Einzel.Transport.Collisions.BackgroundGas.FromModel(model.Gas);

        // One instant in each phase, and one on the boundary between them.
        var run = Einzel.Commands.SequencedRun.Execute(
            model, field, gas, snapshotSeconds: [50e-6, 100e-6, 300e-6]);

        Assert.Equal(3, run.Snapshots.Count);

        var centers = run.Snapshots.Select(shot => shot.Density.Centroid().X * 1e3).ToList();

        output.WriteLine("summed center at 50, 100, 300 us: " + string.Join(", ", centers.Select(c => c.ToString("F2"))));

        // Nothing has arrived by 100 us (the quicker transit is 211), so the sum holds all
        // forty thousand; by 300 us the quicker population has gone.
        Assert.Equal(40000.0, run.Snapshots[0].Density.Population(), 1.0);
        Assert.Equal(40000.0, run.Snapshots[1].Density.Population(), 1.0);
        Assert.InRange(run.Snapshots[2].Density.Population(), 29000.0, 31000.0);

        // And the packets are where their mobilities put them: the sum's center moves at the
        // population-weighted speed, 2 mm + (0.25 * 180 + 0.75 * 90) m/s * t.
        Assert.Equal(2.0 + (112.5e3 * 50e-6), centers[0], 0.15);
        Assert.Equal(2.0 + (112.5e3 * 100e-6), centers[1], 0.15);
    }

    private static JsonNode Plate(double minYmm, string? stages) =>
        JsonNode.Parse($$"""
            { "type": "solved2d", "solve": {
                "minX": { "value": -2, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" },
                "minY": { "value": -6, "unit": "mm" }, "maxY": { "value": 6, "unit": "mm" },
                "cellSize": { "value": 0.25, "unit": "mm" }, "boundaryIsDiscontinuous": false,
                {{(stages is null ? string.Empty : "\"stages\": " + stages + ",")}}
                "electrodes": [ { "name": "plate", "shape": "rectangle",
                    "minX": { "value": -1, "unit": "mm" }, "maxX": { "value": 5, "unit": "mm" },
                    "minY": { "value": {{minYmm.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } } ] } }
            """)!;

    private static JsonArray Phases(params double[] microseconds) =>
        [.. microseconds.Select((us, i) => (JsonNode)new JsonObject
        {
            ["name"] = "phase" + (i + 1),
            ["duration"] = Microseconds(us),
        })];

    private static JsonObject Microseconds(double us) => new() { ["value"] = us, ["unit"] = "us" };

    private static void Species(JsonObject model, params (string Name, double Mobility, double Population, double? Rate)[] members)
    {
        var massToCharge = model["ion"]!["massToCharge"]!.DeepClone();

        model.Remove("ion");
        model["transport"]!.AsObject().Remove("mobility");
        model["source"]!["cloud"]!.AsObject().Remove("population");

        var list = new JsonArray();

        foreach (var (name, mobility, population, rate) in members)
        {
            var member = new JsonObject
            {
                ["name"] = name,
                ["massToCharge"] = massToCharge.DeepClone(),
                ["chargeNumber"] = 1,
                ["mobility"] = new JsonObject
                {
                    ["zeroField"] = new JsonObject { ["value"] = mobility, ["unit"] = "m^2/(V s)" },
                },
                ["population"] = population,
            };

            if (rate is { } ions)
            {
                member["rate"] = new JsonObject { ["value"] = ions, ["unit"] = "1/s" };
            }

            list.Add(member);
        }

        model["species"] = list;
    }

    private string Tube(Action<JsonObject> edit)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var name = "tube-" + Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(_root, "models", name + ".json");

        Assert.Equal(0, Invoke("new", path, "--from-example", "drift-tube-diffusion").Exit);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["schemaVersion"] = "0.18";
        model["transport"]!["maximumFlightTime"] = Microseconds(3000);

        edit(model);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private JsonElement Run(string path, bool expectRun = true)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        var root = JsonDocument.Parse(stdout).RootElement.Clone();

        if (expectRun)
        {
            Assert.True(exit == 0, stdout + stderr);
        }
        else
        {
            Assert.Equal(1, exit);
        }

        return root;
    }

    private static List<string> Codes(JsonElement run) =>
        run.TryGetProperty("flightTime", out var flight) && flight.TryGetProperty("warnings", out var warnings)
            ? [.. warnings.EnumerateArray().Select(w => w.GetProperty("code").GetString()!)]
            : [];

    private static List<(string Path, string Code)> Errors(JsonElement run) =>
        run.TryGetProperty("errors", out var errors)
            ? [.. errors.EnumerateArray().Select(e => (e.GetProperty("path").GetString()!, e.GetProperty("code").GetString()!))]
            : [];

    private static (int Exit, string Stdout, string Stderr) Invoke(params string[] args)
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
