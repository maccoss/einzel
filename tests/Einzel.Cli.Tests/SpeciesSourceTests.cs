using System.Text.Json;

using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a species may declare a source of its own (schema 0.31), which stands in place of the
/// model's for that species, so that one model holds several starting populations.
/// </summary>
/// <remarks>
/// <para>
/// Two kinds of expectation, neither a number this engine produced. Arithmetic: through no
/// field, two ions of one mass and one energy starting at two places reach a plane in times
/// in the ratio of their distances to it - no physical constant enters. And identity: a
/// species with a source of its own must be, to the last bit and the last byte of its files,
/// what a model with that ion as its one <c>ion</c> and that source as its one <c>source</c>
/// gives; a species with none must be what the model's source gives.
/// </para>
/// <para>
/// The refusals are each beside the same document without the offending key, which
/// validates, so a refusal is of that key.
/// </para>
/// </remarks>
public sealed class SpeciesSourceTests(ITestOutputHelper output) : IDisposable
{
    private const string Ion = """ "massToCharge": { "value": 250.0, "unit": "Da" }, "chargeNumber": 1 """;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-species-source-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Two clouds of one ion at two places, through no field: flight times in the ratio of
    /// the distances to the plane, and each the run of a model with that one source.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoPopulationsOfOneIonStartAtTwoPlaces(bool everySpeciesHasItsOwn)
    {
        // The plane is 40 mm from the origin: one population starts there and one 10 mm on.
        var near = Source(10.0);
        var far = Source(0.0);

        var mixed = everySpeciesHasItsOwn
            ? Model($$"""[ { "name": "far", {{Ion}}, "source": {{far}} }, { "name": "near", {{Ion}}, "source": {{near}} } ]""", source: null)
            : Model($$"""[ { "name": "far", {{Ion}} }, { "name": "near", {{Ion}}, "source": {{near}} } ]""", source: far);

        var flown = Run(Write(mixed, "mixed")).GetProperty("flown").EnumerateArray().ToList();
        var times = flown.Select(f => f.GetProperty("flightTime").GetProperty("value").GetDouble()).ToList();

        output.WriteLine($"40 mm and 30 mm to the plane: {times[0]:R} and {times[1]:R} us, ratio {times[0] / times[1]:R}");

        Assert.Equal(40.0 / 30.0, times[0] / times[1], 12);

        // Each is the single-ion run of a model with that source, to the bit.
        var alone = new[] { far, near };

        for (var i = 0; i < alone.Length; i++)
        {
            var single = Run(Write(Model(null, source: alone[i], ion: $"\"ion\": {{ {Ion} }}"), "alone" + i));

            Assert.Equal(
                single.GetProperty("flightTime").GetProperty("value").GetDouble(),
                flown[i].GetProperty("flightTime").GetProperty("value").GetDouble());

            Assert.Equal(
                JsonSerializer.Serialize(single.GetProperty("flightTime")),
                JsonSerializer.Serialize(flown[i].GetProperty("flightTime")));
        }

        // The result says where a species with its own source started, and nothing of one
        // that started from the model's.
        Assert.Equal(
            [10.0, 0.0, 0.0],
            flown[1].GetProperty("sourcePositionMm").EnumerateArray().Select(v => v.GetDouble()));

        Assert.Equal(everySpeciesHasItsOwn, flown[0].TryGetProperty("sourcePositionMm", out _));
    }

    /// <summary>
    /// Each species' cloud is its own: its ion count, seed, spreads and birth window, and its
    /// record at the model's planes, are what the model with that one source gives - and a
    /// species with no source beside it is what the model's source gives.
    /// </summary>
    [Fact]
    public void EachSpeciesCloudIsItsOwn()
    {
        const string Record = """
            "record": { "planes": [ { "name": "halfWay", "planePoint": { "value": [25, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] },
            """;

        var models = Source(0.0, """ "cloud": { "ions": 40, "seed": 3, "temperature": { "value": 300.0, "unit": "K" } } """);

        var wide = Source(
            5.0,
            """
            "energyFraction": 0.02,
            "cloud": { "ions": 70, "seed": 11, "temperature": { "value": 600.0, "unit": "K" },
                       "transverseSpread": { "value": 0.4, "unit": "mm" },
                       "birthWindow": { "value": 2.0, "unit": "us" } }
            """);

        var off = Source(
            12.0,
            """ "cloud": { "ions": 25, "seed": 11, "transverseSpread": { "value": 0.1, "unit": "mm" }, "energyFractionSpread": 0.01 } """,
            y: 1.5,
            potential: 25.0);

        var species = $$"""
            [ { "name": "plain", {{Ion}} },
              { "name": "wide", {{Ion}}, "source": {{wide}} },
              { "name": "off", "massToCharge": { "value": 90.0, "unit": "Da" }, "chargeNumber": 2, "source": {{off}} } ]
            """;

        var flown = Run(Write(Model(species, source: models, record: Record), "mixed"))
            .GetProperty("flown").EnumerateArray().ToList();

        var alone = new[]
        {
            ("plain", models, $"\"ion\": {{ {Ion} }}", 40),
            ("wide", wide, $"\"ion\": {{ {Ion} }}", 70),
            ("off", off, """ "ion": { "massToCharge": { "value": 90.0, "unit": "Da" }, "chargeNumber": 2 } """, 25),
        };

        for (var i = 0; i < alone.Length; i++)
        {
            var (name, source, ion, ions) = alone[i];
            var single = Run(Write(Model(null, source: source, record: Record, ion: ion), "alone" + i));

            Assert.Equal(
                JsonSerializer.Serialize(single.GetProperty("flightTime")),
                JsonSerializer.Serialize(flown[i].GetProperty("flightTime")));

            // Compared as documents, since one is nested a level deeper than the other.
            Assert.Equal(
                JsonSerializer.Serialize(single.GetProperty("ensemble")),
                JsonSerializer.Serialize(flown[i].GetProperty("ensemble")));

            Assert.Equal(
                JsonSerializer.Serialize(single.GetProperty("recorded")),
                JsonSerializer.Serialize(flown[i].GetProperty("recorded")));

            Assert.Equal(ions, flown[i].GetProperty("ensemble").GetProperty("launched").GetInt32());

            var ours = File.ReadAllBytes(Path.Combine(_root, "results", $"mixed.{name}.crossings.csv"));
            var theirs = File.ReadAllBytes(Path.Combine(_root, "results", $"alone{i}.crossings.csv"));

            Assert.Equal(ions + 1, File.ReadAllLines(Path.Combine(_root, "results", $"mixed.{name}.crossings.csv")).Length);
            Assert.Equal(theirs, ours);
        }

        // And the three clouds differ from one another, or the three comparisons are one.
        var ensembles = flown.Select(f => JsonSerializer.Serialize(f.GetProperty("ensemble"))).ToList();

        Assert.Equal(3, ensembles.Distinct().Count());
    }

    /// <summary>
    /// The same seed and widths at two sources give the same cloud moved: every ion of the one
    /// ends where the matching ion of the other does, shifted across the beam by what separates
    /// the sources, and no nearer than that.
    /// </summary>
    [Fact]
    public void OneCloudAtTwoSourcesIsTheSameCloudMoved()
    {
        const string Cloud = """ "cloud": { "ions": 30, "seed": 9, "transverseSpread": { "value": 0.2, "unit": "mm" } } """;

        var species = $$"""
            [ { "name": "onAxis", {{Ion}}, "source": {{Source(0.0, Cloud)}} },
              { "name": "above", {{Ion}}, "source": {{Source(0.0, Cloud, y: 3.0)}} } ]
            """;

        var flown = Run(Write(Model(species, source: null))).GetProperty("flown").EnumerateArray().ToList();

        static List<double[]> Ends(JsonElement member) =>
            [.. member.GetProperty("ensemble").GetProperty("events").EnumerateArray()
                .Select(e => new[] { e.GetProperty("xMm").GetDouble(), e.GetProperty("yMm").GetDouble(), e.GetProperty("zMm").GetDouble() })];

        var onAxis = Ends(flown[0]);
        var above = Ends(flown[1]);

        Assert.Equal(30, onAxis.Count);
        Assert.Equal(30, above.Count);

        for (var i = 0; i < onAxis.Count; i++)
        {
            Assert.Equal(onAxis[i][0], above[i][0], 9);
            Assert.Equal(onAxis[i][1] + 3.0, above[i][1], 9);
            Assert.Equal(onAxis[i][2], above[i][2], 9);
        }
    }

    /// <summary>What is checked of the model's source is checked of each species', at the species.</summary>
    [Fact]
    public void ASpeciesSourceIsHeldToWhatTheModelsIs()
    {
        void Refused(string json, string path, string says)
        {
            var errors = Errors(json);

            Assert.True(
                errors.Any(e => e.Path == path && e.Constraint.Contains(says, StringComparison.Ordinal)),
                $"wanted '{says}' at {path}; got: {string.Join(" | ", errors.Select(e => e.Path + ": " + e.Constraint))}");
        }

        string Second(string source) => Model(
            $$"""[ { "name": "first", {{Ion}} }, { "name": "second", {{Ion}}, "source": {{source}} } ]""", source: Source(0.0));

        // Behind the detector plane, which is at 40 mm facing back along x.
        Refused(Second(Source(45.0)), "/species/1/source/position", "species 'second': the source must start on the positive side");

        // Launched away from the detector with nothing to turn it round.
        Refused(
            Second(Source(0.0, direction: "[-1, 0, 0]")),
            "/species/1/source/direction",
            "species 'second': the ion is launched away");

        // At rest where nothing can move it.
        Refused(
            Second(Source(0.0, potential: 0.0)),
            "/species/1/source/accelerationPotential",
            "species 'second': the accelerating potential may only be zero");

        // A key it needs and has not got: nothing is taken from the model's source.
        Refused(
            Second("""{ "direction": { "value": [1, 0, 0] }, "accelerationPotential": { "value": 10.0, "unit": "V" } }"""),
            "/species/1/source/position",
            "species 'second'");

        // A cloud that launches nothing, a beam in a run that flies, a birth window past the limit.
        Refused(Second(Source(0.0, """ "cloud": { "ions": 0 } """)), "/species/1/source/cloud/ions", "at least one ion");

        Refused(
            Second(Source(0.0, """ "cloud": { "ions": 5, "rate": { "value": 1e6, "unit": "1/s" } } """)),
            "/species/1/source/cloud/rate",
            "species 'second': a continuous beam");

        Refused(
            Second(Source(0.0, """ "cloud": { "ions": 5, "birthWindow": { "value": 600.0, "unit": "us" } } """)),
            "/species/1/source/cloud/birthWindow",
            "species 'second': the birth window must end before");

        // How many ions there are is the species' population, on its own cloud as on the model's.
        Refused(
            Second(Source(0.0, """ "cloud": { "ions": 5, "population": 100 } """)),
            "/species/1/source/cloud/population",
            "species 'second'");

        // Every species has its own, so the model's would be read by nothing.
        Refused(
            Model($$"""[ { "name": "a", {{Ion}}, "source": {{Source(0.0)}} }, { "name": "b", {{Ion}}, "source": {{Source(5.0)}} } ]""", source: Source(0.0)),
            "/source",
            "nothing starts from the model's");

        // Neither the model nor this species says where it starts, and the error says which.
        Refused(
            Model($$"""[ { "name": "a", {{Ion}}, "source": {{Source(0.0)}} }, { "name": "b", {{Ion}} } ]""", source: null),
            "/source",
            "'b'");

        // With no model source the first species' errors are its own, not the model's.
        Refused(
            Model($$"""[ { "name": "a", {{Ion}}, "source": {{Source(45.0)}} }, { "name": "b", {{Ion}}, "source": {{Source(5.0)}} } ]""", source: null),
            "/species/0/source/position",
            "species 'a': the source must start on the positive side");

        // What is not about a species' source is said once, of the model, and not again of
        // each species that has one: here the packet that pushes on itself has one mass.
        var pushed = Errors(Second(Source(10.0)).Replace(
            "\"mode\": \"trajectory\",", "\"mode\": \"trajectory\", \"spaceCharge\": \"direct\",", StringComparison.Ordinal));

        Assert.Contains(pushed, e => e.Path == "/transport/spaceCharge" && e.Constraint.Contains("one mass", StringComparison.Ordinal));
        Assert.DoesNotContain(pushed, e => e.Path.StartsWith("/species/1/transport", StringComparison.Ordinal));
        Assert.Single(pushed, e => e.Path.EndsWith("/transport/spaceCharge", StringComparison.Ordinal) && e.Constraint.Contains("one mass", StringComparison.Ordinal));

        // The controls: each of these validates without the offending key.
        Assert.Empty(Errors(Second(Source(10.0))));
        Assert.Empty(Errors(Second(Source(0.0, """ "cloud": { "ions": 5, "birthWindow": { "value": 6.0, "unit": "us" } } """))));
        Assert.Empty(Errors(Model(
            $$"""[ { "name": "a", {{Ion}}, "source": {{Source(0.0)}} }, { "name": "b", {{Ion}}, "source": {{Source(5.0)}} } ]""", source: null)));
    }

    /// <summary>A species' source inside a conductor is refused at the species, naming it and the electrode.</summary>
    [Fact]
    public void ASpeciesSourceInsideAConductorIsRefused()
    {
        // Two grounded jaws at 0 to 1 mm along x, open between y = -1 and 1 mm.
        string Slit(string second) => $$"""
            {
              "schemaVersion": "0.31",
              "species": [ { "name": "through", {{Ion}} }, { "name": "second", {{Ion}}, "source": {{second}} } ],
              "source": {{Source(-10.0)}},
              "fields": [ { "type": "solved2d", "solve": {
                "minX": { "value": -20, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
                "minY": { "value": -10, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
                "cellSize": { "value": 0.5, "unit": "mm" }, "boundaryIsDiscontinuous": false,
                "electrodes": [
                  { "name": "slitUpper", "shape": "rectangle",
                    "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 1, "unit": "mm" },
                    "minY": { "value": 1, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } },
                  { "name": "slitLower", "shape": "rectangle",
                    "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 1, "unit": "mm" },
                    "minY": { "value": -10, "unit": "mm" }, "maxY": { "value": -1, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } } ] } } ],
              "detector": { "planePoint": { "value": [20.0, 0.0, 0.0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
              "transport": { "mode": "trajectory", "relativeTolerance": 1e-9, "maximumFlightTime": { "value": 500.0, "unit": "us" } }
            }
            """;

        var errors = Errors(Slit(Source(0.5, y: 4.0)));

        var refusal = Assert.Single(errors);

        Assert.Equal("/species/1/source/position", refusal.Path);
        Assert.Contains("species 'second'", refusal.Constraint, StringComparison.Ordinal);
        Assert.Contains("inside electrode 'slitUpper'", refusal.Constraint, StringComparison.Ordinal);

        // In the opening between the jaws, the same species validates.
        Assert.Empty(Errors(Slit(Source(0.5, y: 0.0))));
    }

    /// <summary>
    /// Where a density is stepped every population is seeded from the model's one source, so
    /// a source on a species is refused at the species and not ignored.
    /// </summary>
    [Fact]
    public void ASpeciesSourceWhereADensityIsSteppedIsRefused()
    {
        string Stepped(string second, string? source) => $$"""
            {
              "schemaVersion": "0.31",
              "species": [
                { "name": "fast", {{Ion}}, "population": 1000, "mobility": { "zeroField": { "value": 0.09, "unit": "m^2/(V s)" } } },
                { "name": "slow", {{Ion}}, "population": 1000, "mobility": { "zeroField": { "value": 0.045, "unit": "m^2/(V s)" } }{{second}} } ],
              {{(source is null ? string.Empty : $"\"source\": {source},")}}
              "fields": [ { "type": "uniform", "field": { "value": [2000.0, 0.0, 0.0], "unit": "V/m" } } ],
              "detector": { "planePoint": { "value": [40.0, 0.0, 0.0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
              "transport": {
                "mode": "diffusion",
                "maximumFlightTime": { "value": 500.0, "unit": "us" },
                "gas": { "model": "hardSphere", "pressure": { "value": 1.0, "unit": "mbar" }, "mass": { "value": 28.0, "unit": "Da" },
                         "crossSection": { "value": 250.0, "unit": "Å^2" } },
                "densityGrid": { "minX": { "value": -2, "unit": "mm" }, "maxX": { "value": 40, "unit": "mm" },
                                 "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
                                 "intervalsX": 64, "intervalsY": 16 }
              }
            }
            """;

        var own = $", \"source\": {Source(5.0)}";

        Assert.Contains(
            Errors(Stepped(own, Source(2.0))),
            e => e.Path == "/species/1/source" && e.Constraint.Contains("'slow'", StringComparison.Ordinal)
                && e.Constraint.Contains("densities", StringComparison.Ordinal));

        // The control: the same mixture with no source on the species validates.
        Assert.Empty(Errors(Stepped(string.Empty, Source(2.0))));
    }

    /// <summary>A source on a species where the model declares one ion is refused: it would be read by nothing.</summary>
    [Fact]
    public void ASourceOnASpeciesBesideAnIonIsRefused()
    {
        var both = Model(
            $$"""[ { "name": "a", {{Ion}}, "source": {{Source(5.0)}} }, { "name": "b", {{Ion}} } ]""",
            source: Source(0.0),
            ion: $"\"ion\": {{ {Ion} }}");

        Assert.Contains(Errors(both), e => e.Path == "/species" && e.Constraint.Contains("never both", StringComparison.Ordinal));

        var one = Model($$"""[ { "name": "a", {{Ion}}, "source": {{Source(5.0)}} } ]""", source: null);

        Assert.Contains(Errors(one), e => e.Path == "/species" && e.Constraint.Contains("two or more", StringComparison.Ordinal));

        // And a key a source does not have is refused inside a species' source as inside the model's.
        var misspelled = Model(
            $$"""[ { "name": "a", {{Ion}} }, { "name": "b", {{Ion}}, "source": { "positon": { "value": [0, 0, 0], "unit": "mm" } } } ]""",
            source: Source(0.0));

        Assert.ThrowsAny<Exception>(() => Errors(misspelled));
    }

    /// <summary>A command that flies one ion still refuses such a model by name.</summary>
    [Theory]
    [InlineData("preview")]
    [InlineData("render", "still")]
    [InlineData("render", "section")]
    public void ACommandThatFliesOneIonStillRefuses(params string[] verb)
    {
        var path = Write(Model(
            $$"""[ { "name": "a", {{Ion}}, "source": {{Source(0.0)}} }, { "name": "b", {{Ion}}, "source": {{Source(5.0)}} } ]""", source: null));

        var (exit, stdout, stderr) = Cli([.. verb, path, "--json"]);

        Assert.NotEqual(0, exit);
        Assert.NotEqual(6, exit);
        Assert.Contains("/species", stdout + stderr, StringComparison.Ordinal);
        Assert.Contains("einzel run", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>A figure of merit is refused of the model and given of one species, from that species' source.</summary>
    [Fact]
    public void AFigureOfMeritIsOfOneSpeciesFromItsOwnSource()
    {
        var validation = ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(
            Model($$"""[ { "name": "far", {{Ion}} }, { "name": "near", {{Ion}}, "source": {{Source(10.0)}} } ]""", source: Source(0.0)),
            Io.ModelJson.Options)!);

        Assert.True(validation.IsValid);

        var refused = Assert.Throws<Core.Errors.EinzelException>(
            () => Commands.FiguresOfMerit.Measure("transmission", validation.Model!));

        Assert.Contains(refused.Errors, e => e.Path == "/species");

        var far = Commands.FiguresOfMerit.Evaluator("flightTime")(validation.Model!.ForSpecies(0))!.Value;
        var near = Commands.FiguresOfMerit.Evaluator("flightTime")(validation.Model!.ForSpecies(1))!.Value;

        Assert.Equal(40.0 / 30.0, far / near, 12);

        // The model a species is flown as holds that species' source and is no mixture.
        Assert.Equal(0.010, validation.Model!.ForSpecies(1).SourcePosition.X, 15);
        Assert.Equal(0.0, validation.Model!.ForSpecies(0).SourcePosition.X, 15);
        Assert.False(validation.Model!.ForSpecies(1).IsMixture);
    }

    /// <summary>The estimate bills each species, the report lists each, and the terminal says where each started.</summary>
    [Fact]
    public void TheEstimateTheReportAndTheTerminalKnowOfEachSpecies()
    {
        var path = Write(Model(
            $$"""[ { "name": "far", {{Ion}} }, { "name": "near", {{Ion}}, "source": {{Source(10.0, y: 0.5)}} } ]""", source: Source(0.0)));

        var (exit, stdout, stderr) = Cli("estimate", path, "--json");

        Assert.True(exit == 0, stdout + stderr);
        Assert.Contains(
            "declares 2", JsonDocument.Parse(stdout).RootElement.GetProperty("basis").GetString(), StringComparison.Ordinal);

        var (ran, text, _) = Cli("run", path, "--progress", "0", "--project", _root);

        Assert.Equal(0, ran);
        Assert.Contains("species       far: m/z 250, charge +1" + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.Contains(
            "species       near: m/z 250, charge +1, from its own source at (10, 0.5, 0) mm", text, StringComparison.Ordinal);

        var (reported, page, _) = Cli("report", "--project", _root, "--json");

        Assert.Equal(0, reported);

        var numbers = JsonDocument.Parse(page).RootElement.GetProperty("runs")[0].GetProperty("numbers")
            .EnumerateArray().Select(n => n.GetProperty("name").GetString()).ToList();

        Assert.Contains("far: flight time", numbers);
        Assert.Contains("near: flight time", numbers);
    }

    /// <summary>The generated schema describes a species' source as it describes the model's.</summary>
    [Fact]
    public void TheSchemaShowsASpeciesSource()
    {
        var (exit, stdout, _) = Cli("schema");

        Assert.Equal(0, exit);

        using var schema = JsonDocument.Parse(stdout);
        var root = schema.RootElement;

        Assert.Equal("0.31", root.GetProperty("x-schemaVersion").GetString());

        // A species' source is the model's own source object, by reference to the one definition.
        var species = root.GetProperty("$defs").GetProperty("SpeciesDocument").GetProperty("properties");

        Assert.Equal("#/$defs/SourceDocument", species.GetProperty("source").GetProperty("$ref").GetString());
        Assert.Contains("0.31", species.GetProperty("source").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Equal(
            "#/$defs/SourceDocument",
            root.GetProperty("properties").GetProperty("source").GetProperty("$ref").GetString());
    }

    /// <summary>Every version up to this one reads, and a 0.28 mixture means what it meant.</summary>
    [Fact]
    public void EarlierDocumentsRead()
    {
        Assert.Equal("0.31", ModelSchema.CurrentVersion);
        Assert.Contains("0.28", ModelSchema.SupportedVersions);
        Assert.Contains("0.31", ModelSchema.SupportedVersions);

        foreach (var version in ModelSchema.SupportedVersions)
        {
            var old = Model($$"""[ { "name": "a", {{Ion}} }, { "name": "b", {{Ion}} } ]""", source: Source(0.0), version: version);

            Assert.Empty(Errors(old));
        }

        var validation = ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(
            Model($$"""[ { "name": "a", {{Ion}} }, { "name": "b", {{Ion}} } ]""", source: Source(3.0), version: "0.28"),
            Io.ModelJson.Options)!);

        // No species declares a source, so each is flown from the model's: the same fields.
        Assert.All(validation.Model!.Species, member => Assert.Null(member.Source));
        Assert.Equal(validation.Model!.SourcePosition, validation.Model!.ForSpecies(1).SourcePosition);
        Assert.Same(validation.Model!.Cloud, validation.Model!.ForSpecies(1).Cloud);
    }

    /// <summary>A source at a place along x, flying along x unless told otherwise.</summary>
    private static string Source(
        double xMm, string? cloud = null, double y = 0.0, double potential = 10.0, string direction = "[1, 0, 0]") =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $$"""
            {
              "position": { "value": [{{xMm:R}}, {{y:R}}, 0.0], "unit": "mm" },
              "direction": { "value": {{direction}} },
              "accelerationPotential": { "value": {{potential:R}}, "unit": "V" }{{(cloud is null ? string.Empty : ", " + cloud)}}
            }
            """);

    /// <summary>Empty space, and an end plane 40 mm from the origin facing back along x.</summary>
    private static string Model(
        string? species, string? source, string? record = null, string? ion = null, string version = "0.31") => $$"""
        {
          "schemaVersion": "{{version}}",
          "name": "species-sources",
          {{(ion is null ? string.Empty : ion + ",")}}
          {{(species is null ? string.Empty : $"\"species\": {species},")}}
          {{(source is null ? string.Empty : $"\"source\": {source},")}}
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [40.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          {{record ?? string.Empty}}
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-11,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }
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
