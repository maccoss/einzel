using System.Text.Json;

using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a model may declare several species in a run that flies trajectories, and that each
/// is then flown as the single-ion run of that ion.
/// </summary>
/// <remarks>
/// <para>
/// Two kinds of expectation, neither a number this engine produced. Arithmetic: ions of one
/// energy per charge cross a field-free length, or fall from rest through a uniform field, in
/// times that go as the square root of mass over charge, so the ratio of two species' flight
/// times is a square root of a ratio of the numbers written in the model - no physical
/// constant enters. And identity: a species of a mixture must be, to the last bit and the
/// last byte of its files, what the same model gives with that species declared as its one
/// <c>ion</c>.
/// </para>
/// <para>
/// The refusals are each beside the same document without the offending key, which
/// validates, so a refusal is of that key.
/// </para>
/// </remarks>
public sealed class TrajectoryMixtureTests(ITestOutputHelper output) : IDisposable
{
    private const string Light = """{ "name": "light", "massToCharge": { "value": 100.0, "unit": "Da" }, "chargeNumber": 1 }""";
    private const string Heavy = """{ "name": "heavy", "massToCharge": { "value": 400.0, "unit": "Da" }, "chargeNumber": 1, "population": 5000 }""";
    private const string Doubly = """{ "name": "M+2H", "massToCharge": { "value": 225.0, "unit": "Da" }, "chargeNumber": 2 }""";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-trajectory-mixture-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Through no field, at one energy per charge, flight times go as the square root of
    /// mass over charge - whatever the charge number.
    /// </summary>
    [Fact]
    public void InNoFieldFlightTimesGoAsTheRootOfMassOverCharge()
    {
        var run = Run(Write(Beam($"[ {Light}, {Heavy}, {Doubly} ]")));
        var flown = run.GetProperty("flown").EnumerateArray().ToList();

        Assert.Equal(3, flown.Count);
        Assert.Equal(["light", "heavy", "M+2H"], flown.Select(f => f.GetProperty("name").GetString()));

        var times = flown.Select(f => f.GetProperty("flightTime").GetProperty("value").GetDouble()).ToList();

        output.WriteLine($"m/z 100, 400 and 225 (doubly charged): {times[0]:R}, {times[1]:R}, {times[2]:R} us");

        Assert.Equal(2.0, times[1] / times[0], 12);
        Assert.Equal(1.5, times[2] / times[0], 12);

        // What the result says of each, as declared.
        Assert.Equal(100.0, flown[0].GetProperty("massToChargeDa").GetDouble(), 9);
        Assert.Equal(225.0, flown[2].GetProperty("massToChargeDa").GetDouble(), 9);
        Assert.Equal(2, flown[2].GetProperty("chargeNumber").GetInt32());
        Assert.Equal(5000.0, flown[1].GetProperty("population").GetDouble());
        Assert.False(flown[0].TryGetProperty("population", out _));

        // The run as a whole has no flight time, and says the species were flown apart.
        Assert.False(run.GetProperty("hasFlightTime").GetBoolean());
        Assert.True(run.GetProperty("completed").GetBoolean());
        Assert.Contains(
            run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray(),
            w => w.GetProperty("code").GetString() == "mixture.flown-apart");
    }

    /// <summary>
    /// From rest through a uniform field to a plane: <c>sqrt(2 d m / (q E))</c>, so again the
    /// root of mass over charge, and here the field is what moves the ion.
    /// </summary>
    [Fact]
    public void FromRestThroughAFieldFlightTimesGoAsTheRootOfMassOverCharge()
    {
        var run = Run(Write(Pushed($"[ {Light}, {Heavy}, {Doubly} ]")));
        var times = run.GetProperty("flown").EnumerateArray()
            .Select(f => f.GetProperty("flightTime").GetProperty("value").GetDouble())
            .ToList();

        output.WriteLine($"from rest across 20 mm of 20 kV/m: {times[0]:R}, {times[1]:R}, {times[2]:R} us");

        Assert.Equal(2.0, times[1] / times[0], 9);
        Assert.Equal(1.5, times[2] / times[0], 9);
    }

    /// <summary>
    /// A species of a mixture is the run of that ion alone: its flight time and its whole
    /// cloud to the bit, and its file of plane crossings to the byte.
    /// </summary>
    [Fact]
    public void ASpeciesIsTheSingleIonRunOfThatIon()
    {
        const string Cloud = """
            "cloud": { "ions": 60, "seed": 5, "temperature": { "value": 300.0, "unit": "K" },
                       "birthWindow": { "value": 1.5, "unit": "us" } }
            """;
        const string Record = """
            "record": { "planes": [ { "name": "halfWay", "planePoint": { "value": [20, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] },
            """;

        var mixed = Run(Write(Beam($"[ {Light}, {Heavy}, {Doubly} ]", Cloud, Record), "mixed"));
        var flown = mixed.GetProperty("flown").EnumerateArray().ToList();

        var alone = new[]
        {
            ("light", """ "ion": { "massToCharge": { "value": 100.0, "unit": "Da" }, "chargeNumber": 1 } """),
            ("heavy", """ "ion": { "massToCharge": { "value": 400.0, "unit": "Da" }, "chargeNumber": 1 } """),
            ("M+2H", """ "ion": { "massToCharge": { "value": 225.0, "unit": "Da" }, "chargeNumber": 2 } """),
        };

        for (var i = 0; i < alone.Length; i++)
        {
            var (name, ion) = alone[i];
            // As many of it as the mixture declares, which its transmission's warnings are of.
            var packet = name == "heavy" ? Cloud.Replace("\"ions\": 60,", "\"ions\": 60, \"population\": 5000,", StringComparison.Ordinal) : Cloud;
            var single = Run(Write(Beam(null, packet, Record, ion), "alone" + i));

            Assert.Equal(
                single.GetProperty("flightTime").GetProperty("value").GetDouble(),
                flown[i].GetProperty("flightTime").GetProperty("value").GetDouble());

            // Compared as documents, since one is nested a level deeper than the other.
            Assert.Equal(
                JsonSerializer.Serialize(single.GetProperty("ensemble")),
                JsonSerializer.Serialize(flown[i].GetProperty("ensemble")));

            Assert.Equal(
                JsonSerializer.Serialize(single.GetProperty("recorded")),
                JsonSerializer.Serialize(flown[i].GetProperty("recorded")));

            var ours = File.ReadAllBytes(Path.Combine(_root, "results", $"mixed.{name}.crossings.csv"));
            var theirs = File.ReadAllBytes(Path.Combine(_root, "results", $"alone{i}.crossings.csv"));

            Assert.Equal(60 + 1, File.ReadAllLines(Path.Combine(_root, "results", $"mixed.{name}.crossings.csv")).Length);
            Assert.Equal(theirs, ours);
        }

        // And the species differ from one another, or the three comparisons are one.
        var arrivals = flown
            .Select(f => f.GetProperty("ensemble").GetProperty("events")[0].GetProperty("timeUs").GetDouble())
            .ToList();

        Assert.Equal(3, arrivals.Distinct().Count());

        // The run's manifest vouches for each species' file.
        var artifacts = mixed.GetProperty("artifacts").EnumerateArray().Select(a => a.GetString()!).ToList();

        Assert.Equal(3, artifacts.Count(a => a.EndsWith(".crossings.csv", StringComparison.Ordinal)));
    }

    /// <summary>A name that cannot be a file name is filed by its place, and reported as written.</summary>
    [Fact]
    public void ASpeciesWhoseNameIsNoFileNameIsFiledByItsPlace()
    {
        const string Odd = """{ "name": "M+H/2", "massToCharge": { "value": 300.0, "unit": "Da" }, "chargeNumber": 1 }""";
        const string Record = """
            "record": { "planes": [ { "name": "halfWay", "planePoint": { "value": [20, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] },
            """;

        var run = Run(Write(Beam($"[ {Light}, {Odd} ]", record: Record)));

        Assert.Equal("M+H/2", run.GetProperty("flown")[1].GetProperty("name").GetString());
        Assert.True(File.Exists(Path.Combine(_root, "results", "model.light.crossings.csv")));
        Assert.True(File.Exists(Path.Combine(_root, "results", "model.species1.crossings.csv")));
    }

    /// <summary>What several species flown as trajectories cannot be combined with, each at its key.</summary>
    [Fact]
    public void WhatAFlownMixtureCannotUseIsRefused()
    {
        void Refused(string json, string path, string says) =>
            Assert.Contains(
                Errors(json),
                e => e.Path == path && e.Constraint.Contains(says, StringComparison.Ordinal));

        // A beam of a species is a density's.
        Refused(
            Beam($$"""[ {{Light}}, { "name": "fed", "massToCharge": { "value": 300.0, "unit": "Da" }, "chargeNumber": 1, "rate": { "value": 1e6, "unit": "1/s" } } ]"""),
            "/species/1/rate",
            "flies trajectories");

        // A population cannot be negative.
        Refused(
            Beam($$"""[ {{Light}}, { "name": "less", "massToCharge": { "value": 300.0, "unit": "Da" }, "chargeNumber": 1, "population": -1 } ]"""),
            "/species/1/population",
            "negative");

        // The packet solved on a grid has one mass; the pairwise sum takes several (PushedSpeciesTests).
        Refused(
            Beam($"[ {Light}, {Heavy} ]", """ "cloud": { "ions": 20, "transverseSpread": { "value": 0.1, "unit": "mm" } } """, spaceCharge: "pic"),
            "/transport/spaceCharge",
            "one mass");

        // One species is an ion, and an ion beside species says it twice.
        Refused(Beam($"[ {Light} ]"), "/species", "two or more");
        Refused(
            Beam($"[ {Light}, {Heavy} ]", ion: """ "ion": { "massToCharge": { "value": 100.0, "unit": "Da" }, "chargeNumber": 1 } """),
            "/species",
            "never both");

        // The controls.
        Assert.Empty(Errors(Beam($"[ {Light}, {Heavy} ]")));
        Assert.Empty(Errors(Beam($"[ {Light}, {Heavy} ]", """ "cloud": { "ions": 20, "transverseSpread": { "value": 0.1, "unit": "mm" } } """)));
    }

    /// <summary>
    /// A command that flies one ion refuses a model with several, by name, where it used to
    /// have no such model to meet: flying the first species would be a result of the wrong thing.
    /// </summary>
    [Theory]
    [InlineData("render", "section")]
    public void ACommandThatFliesOneIonRefusesSeveral(params string[] verb)
    {
        var path = Write(Beam($"[ {Light}, {Heavy} ]"));
        var (exit, stdout, stderr) = Cli([.. verb, path, "--json"]);

        Assert.NotEqual(0, exit);
        Assert.NotEqual(6, exit);
        Assert.Contains("/species", stdout + stderr, StringComparison.Ordinal);
        Assert.Contains("einzel run", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>So does an animation, which is asked for by its spec and not by the model.</summary>
    [Fact]
    public void AnAnimationOfSeveralSpeciesIsRefused()
    {
        var spec = Path.ChangeExtension(Write(Beam($"[ {Light}, {Heavy} ]")), "render.json");

        File.WriteAllText(
            spec,
            """{ "renderSpecVersion": "0.1", "model": "model.json", "animation": { "framesPerSecond": 2, "phases": [ { "until": { "value": 2, "unit": "us" }, "rate": { "value": 1, "unit": "us/s" } } ] } }""");

        var (exit, stdout, stderr) = Cli("render", "animation", spec, "--json");

        Assert.NotEqual(0, exit);
        Assert.NotEqual(6, exit);
        Assert.Contains("/species", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>A figure of merit is of one ion, so a study of a model with several is refused.</summary>
    [Fact]
    public void AFigureOfMeritOfSeveralSpeciesIsRefused()
    {
        var validation = ModelValidator.Validate(
            JsonSerializer.Deserialize<ModelDocument>(Beam($"[ {Light}, {Heavy} ]"), Io.ModelJson.Options)!);

        Assert.True(validation.IsValid);
        Assert.True(validation.Model!.IsFlownMixture);

        var refused = Assert.Throws<Core.Errors.EinzelException>(
            () => Commands.FiguresOfMerit.Measure("transmission", validation.Model!));

        Assert.Contains(refused.Errors, e => e.Path == "/species");

        // One species of it is a model with one ion, and has a flight time.
        Assert.False(validation.Model!.ForSpecies(1).IsFlownMixture);
        Assert.NotNull(Commands.FiguresOfMerit.Evaluator("flightTime")(validation.Model!.ForSpecies(1)));

        // And the bare number a study ranks by is refused the same way.
        Assert.Throws<Core.Errors.EinzelException>(
            () => Commands.FiguresOfMerit.Evaluator("flightTime")(validation.Model!));
    }

    /// <summary>
    /// The results view gives each species the figures of that ion's own model, to the last bit, and says of the
    /// run as a whole only what is true of it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResultsAreThoseOfEachIonAlone(bool preview)
    {
        const string Cloud = """
            "cloud": { "ions": 60, "seed": 5, "temperature": { "value": 300.0, "unit": "K" },
                       "transverseSpread": { "value": 0.2, "unit": "mm" }, "birthWindow": { "value": 1.5, "unit": "us" } }
            """;

        var shown = Commands.ResultsCommand.Execute(Write(Beam($"[ {Light}, {Heavy}, {Doubly} ]", Cloud), "mixed"), preview);

        Assert.Empty(shown.Classes);
        Assert.Equal(["light", "heavy", "M+2H"], shown.Ions.Select(ion => ion.Name));
        Assert.Equal([100.0, 400.0, 225.0], shown.Ions.Select(ion => Math.Round(ion.MassToChargeDa, 9)));

        foreach (var (i, massToCharge, charge) in new[] { (0, "100.0", 1), (1, "400.0", 1), (2, "225.0", 2) })
        {
            var ion = $$""" "ion": { "massToCharge": { "value": {{massToCharge}}, "unit": "Da" }, "chargeNumber": {{charge}} } """;
            var alone = Commands.ResultsCommand.Execute(Write(Beam(null, Cloud, ion: ion), "alone" + i), preview);

            Assert.Empty(alone.Ions);
            Assert.Equal(JsonSerializer.Serialize(alone.Classes), JsonSerializer.Serialize(shown.Ions[i].Classes));
        }

        // Alike they would make the three comparisons one.
        var reported = shown.Ions[0].Classes.SelectMany(c => c.Figures).Where(f => f.Measured is not null).Select(f => f.Name).ToList();
        output.WriteLine(string.Join(", ", reported));
        Assert.Equal(!preview, reported.Contains("resolvingPower"));
        Assert.Equal(3, shown.Ions.Select(ion => ion.Classes.SelectMany(c => c.Figures).Single(f => f.Name == "flightTime").Measured!.Value).Distinct().Count());

        // Said once of all three, and not three times.
        Assert.Single(shown.Warnings, w => w.Code == "results.no-envelope");
        Assert.StartsWith("'light', 'heavy', 'M+2H': ", shown.Warnings.Single(w => w.Code == "results.no-envelope").Message, StringComparison.Ordinal);
    }

    /// <summary>The estimate bills every species' flights, and the report lists each one's numbers.</summary>
    [Fact]
    public void TheEstimateAndTheReportKnowOfEachSpecies()
    {
        var path = Write(Beam($"[ {Light}, {Heavy}, {Doubly} ]"));

        var (exit, stdout, stderr) = Cli("estimate", path, "--json");

        Assert.True(exit == 0, stdout + stderr);

        var estimate = JsonDocument.Parse(stdout).RootElement;

        Assert.True(estimate.GetProperty("trajectoryMeasured").GetBoolean());
        Assert.Contains("declares 3", estimate.GetProperty("basis").GetString(), StringComparison.Ordinal);

        // Each is a run of its own, so each flies its own ladder.
        using (Commands.EstimateCommand.PilotsForTestBy(_ => new Commands.EstimateCommand.Pilot(1.0, "a second, for a test", true, 1e-6) { Ladder = 7.0 }))
        {
            Assert.Equal(21.0, Commands.EstimateCommand.Execute(path, threshold: 1e12).Seconds, 6);
        }

        Run(path);

        var (reported, page, _) = Cli("report", "--project", _root, "--json");

        Assert.Equal(0, reported);

        var numbers = JsonDocument.Parse(page).RootElement.GetProperty("runs")[0].GetProperty("numbers")
            .EnumerateArray()
            .Select(n => n.GetProperty("name").GetString())
            .ToList();

        Assert.Contains("light: flight time", numbers);
        Assert.Contains("heavy: flight time", numbers);
        Assert.Contains("M+2H: flight time", numbers);
    }

    /// <summary>The terminal prints each species as a run of its own, under its name.</summary>
    [Fact]
    public void TheTerminalPrintsEachSpecies()
    {
        var path = Write(Beam($"[ {Light}, {Heavy} ]"));
        var (exit, stdout, _) = Cli("run", path, "--progress", "0", "--project", _root);

        Assert.Equal(0, exit);
        Assert.Contains("species       light: m/z 100, charge +1", stdout, StringComparison.Ordinal);
        Assert.Contains("species       heavy: m/z 400, charge +1, 5000 ions", stdout, StringComparison.Ordinal);
        Assert.Equal(2, stdout.Split("flight time   ").Length - 1);
        Assert.DoesNotContain("NaN", stdout, StringComparison.Ordinal);
    }

    /// <summary>A source in empty space flying along x to an end plane 40 mm on.</summary>
    private static string Beam(
        string? species, string? cloud = null, string? record = null, string? ion = null, string? spaceCharge = null) => $$"""
        {
          "schemaVersion": "0.28",
          "name": "mixed-beam",
          {{(ion is null ? string.Empty : ion + ",")}}
          {{(species is null ? string.Empty : $"\"species\": {species},")}}
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 10.0, "unit": "V" }{{(cloud is null ? string.Empty : ", " + cloud)}}
          },
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [40.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          {{record ?? string.Empty}}
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-11,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }{{(spaceCharge is null ? string.Empty : $", \"spaceCharge\": \"{spaceCharge}\"")}}
          }
        }
        """;

    /// <summary>Ions at rest in a uniform 20 kV/m, 20 mm from the plane they fall to.</summary>
    private static string Pushed(string species) => $$"""
        {
          "schemaVersion": "0.28",
          "name": "mixed-push",
          "species": {{species}},
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 0.0, "unit": "V" }
          },
          "fields": [ { "type": "uniform", "field": { "value": [20000.0, 0.0, 0.0], "unit": "V/m" } } ],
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
