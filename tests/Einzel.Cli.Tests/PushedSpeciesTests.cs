using System.Text.Json;

using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That several species declared with the pairwise sum are one packet, whose ions push on
/// each other whatever their masses, from the document to the stored result.
/// </summary>
public sealed class PushedSpeciesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-pushed-species-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Two ions flying side by side at one speed, ten microns apart: they leave each other as
    /// two bodies repelling from rest do, the light one twelve times as far as the heavy one
    /// that stands for three ions, and reach the plane together.
    /// </summary>
    [Fact]
    public void TwoSpeciesSideBySidePushApartAsTwoBodiesDo()
    {
        const double Gap = 10e-6;

        // Energies in proportion to mass, so one speed.
        var species = $"[ {Own("light", 100, 1, 10.0, -5.0)}, {Own("heavy", 400, 3, 40.0, 5.0)} ]";
        var run = Run(Write(Model(species, "direct")));
        var flown = run.GetProperty("flown").EnumerateArray().ToList();

        var ends = flown.Select(f => f.GetProperty("ensemble").GetProperty("events")[0]).ToList();
        var y = ends.Select(e => e.GetProperty("yMm").GetDouble() * 1e-3).ToList();
        var t = ends.Select(e => e.GetProperty("timeUs").GetDouble() * 1e-6).ToList();

        var moved = (Light: -5e-6 - y[0], Heavy: y[1] - 5e-6);

        // From rest at d, a pair at separation u d has taken sqrt(d^3 mu / (2 k Q q)) times
        // sqrt(u (u - 1)) + ln(sqrt u + sqrt(u - 1)).
        const double E = 1.602176634e-19, Da = 1.66053906892e-27, K = 8.9875517923e9;
        var reduced = 100.0 * 1200.0 / 1300.0 * Da;
        var u = (y[1] - y[0]) / Gap;
        var seconds = Math.Sqrt(Gap * Gap * Gap * reduced / (2.0 * K * E * 3.0 * E))
            * (Math.Sqrt(u * (u - 1.0)) + Math.Log(Math.Sqrt(u) + Math.Sqrt(u - 1.0)));

        output.WriteLine($"moved {moved.Light * 1e6:F4} and {moved.Heavy * 1e6:F4} um, ratio {moved.Light / moved.Heavy:R}; "
            + $"{u:F3} gaps apart after {t[0] * 1e6:F6} us, closed form {seconds * 1e6:F6}");

        Assert.Equal(12.0, moved.Light / moved.Heavy, 6);
        Assert.Equal(seconds, t[0], seconds * 1e-3); // softened at 0.9 percent of the gap
        Assert.Equal(t[0], t[1], 1e-12);

        var codes = Codes(run);
        Assert.Contains("mixture.flown-together", codes);
        Assert.DoesNotContain("mixture.flown-apart", codes);
    }

    /// <summary>The same two, not pushing: side by side at the plane as at the source. The control.</summary>
    [Fact]
    public void WithNoSpaceChargeTheyStaySideBySide()
    {
        var run = Run(Write(Model($"[ {Own("light", 100, 1, 10.0, -5.0)}, {Own("heavy", 400, 3, 40.0, 5.0)} ]", "none")));
        var ends = run.GetProperty("flown").EnumerateArray().Select(f => f.GetProperty("finalPositionMm")[1].GetDouble()).ToList();

        Assert.Equal(-0.005, ends[0], 12);
        Assert.Equal(0.005, ends[1], 12);
        Assert.Contains("mixture.flown-apart", Codes(run));
    }

    /// <summary>
    /// Species that share the model's source share its seed, and would start ion upon ion. In a
    /// packet each has a draw of its own, the first keeping the declared one.
    /// </summary>
    [Fact]
    public void SpeciesOfOnePacketDoNotStartOnTopOfEachOther()
    {
        var compiled = ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(
            Model("""[ { "name": "a", "massToCharge": { "value": 500, "unit": "Da" } }, { "name": "b", "massToCharge": { "value": 501, "unit": "Da" } }, { "name": "c", "massToCharge": { "value": 502, "unit": "Da" } } ]""",
                "direct", """ "cloud": { "ions": 50, "seed": 7, "transverseSpread": { "value": 0.1, "unit": "mm" } } """),
            Io.ModelJson.Options)!).Model!;

        var seeds = Enumerable.Range(0, 3).Select(i => Commands.FiguresOfMerit.InPacket(compiled, i).Cloud.Seed).ToList();

        Assert.Equal(7, seeds[0]);
        Assert.Equal(3, seeds.Distinct().Count());
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(7, compiled.ForSpecies(i).Cloud.Seed));
    }

    /// <summary>
    /// Whether the trajectories stand for too many ions each is asked of the species that stands
    /// for the most, and at the least count the packet flies, whichever is declared first.
    /// </summary>
    [Theory]
    [InlineData(200_000, 60, true)]
    [InlineData(60, 200_000, true)]
    [InlineData(60, 60, false)]
    public void TheSpeciesThatStandsForTheMostSaysWhetherTheyClump(int first, int second, bool clumped)
    {
        var codes = Codes(Run(Write(Model(
            $$"""
            [ { "name": "a", "massToCharge": { "value": 500, "unit": "Da" }, "population": {{first}} },
              { "name": "b", "massToCharge": { "value": 520, "unit": "Da" }, "population": {{second}} } ]
            """,
            "direct",
            """ "cloud": { "ions": 20, "seed": 3, "temperature": { "value": 300, "unit": "K" }, "transverseSpread": { "value": 0.05, "unit": "mm" }, "longitudinalSpread": { "value": 0.05, "unit": "mm" } } """))));

        Assert.Equal(clumped, codes.Contains("spacecharge.clumps"));
    }

    /// <summary>
    /// A trajectory that stands for one ion of twenty charges scatters as that ion does, and does
    /// not answer for the species whose trajectories stand for two hundred each.
    /// </summary>
    [Fact]
    public void AHighlyChargedIonDoesNotHideAnotherSpeciesThatClumps()
    {
        var run = Run(Write(Model(
            """
            [ { "name": "many-charges", "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 20, "population": 20 },
              { "name": "many-ions", "massToCharge": { "value": 520, "unit": "Da" }, "chargeNumber": 1, "population": 4000 } ]
            """,
            "direct",
            """ "cloud": { "ions": 20, "seed": 3, "temperature": { "value": 300, "unit": "K" }, "transverseSpread": { "value": 0.01, "unit": "mm" }, "longitudinalSpread": { "value": 0.01, "unit": "mm" } } """)));

        Assert.Contains("the charge of 200 ions", Said(run, "spacecharge.clumps"), StringComparison.Ordinal);
    }

    /// <summary>Each species is compared with its own temperature, whichever is declared first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpeciesIsJudgedAtItsOwnTemperature(bool hotFirst)
    {
        static string One(string name, int mass, int population, int kelvin) => $$"""
            { "name": "{{name}}", "massToCharge": { "value": {{mass}}, "unit": "Da" }, "population": {{population}},
              "source": { "position": { "value": [0, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] }, "accelerationPotential": { "value": 10, "unit": "V" },
                          "cloud": { "ions": 20, "seed": {{mass}}, "temperature": { "value": {{kelvin}}, "unit": "K" }, "transverseSpread": { "value": 0.05, "unit": "mm" }, "longitudinalSpread": { "value": 0.05, "unit": "mm" } } } }
            """;

        var hot = One("hot", 500, 20, 30_000);
        var clumped = One("clumped", 520, 20_000, 300);
        var run = Run(Write(Model(hotFirst ? $"[ {hot}, {clumped} ]" : $"[ {clumped}, {hot} ]", "direct")));

        Assert.Contains("at 300 K", Said(run, "spacecharge.clumps"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A species that stands for next to nothing is pushed and does not push: the other one
    /// flies as a packet of it alone, and this one is spread by it.
    /// </summary>
    [Fact]
    public void ASpeciesOfAlmostNoIonsIsPushedAndDoesNotPush()
    {
        const string Cloud = """ "cloud": { "ions": 60, "seed": 3, "transverseSpread": { "value": 0.05, "unit": "mm" }, "longitudinalSpread": { "value": 0.05, "unit": "mm" } } """;

        string Two(double many, double few) => $$"""
            [ { "name": "many", "massToCharge": { "value": 500, "unit": "Da" }, "population": {{many:R}} },
              { "name": "few", "massToCharge": { "value": 520, "unit": "Da" }, "population": {{few:R}} } ]
            """;

        static double Width(JsonElement flown)
        {
            var y = flown.GetProperty("ensemble").GetProperty("events").EnumerateArray().Select(e => e.GetProperty("yMm").GetDouble()).ToList();
            Assert.Equal(60, y.Count);
            var mean = y.Average();
            return Math.Sqrt(y.Average(v => (v - mean) * (v - mean)));
        }

        static List<double> Widths(JsonElement run) => [.. run.GetProperty("flown").EnumerateArray().Select(Width)];

        var pushed = Widths(Run(Write(Model(Two(60000, 1e-6), "direct", Cloud))));
        var quiet = Widths(Run(Write(Model(Two(1e-6, 1e-6), "direct", Cloud))));

        output.WriteLine($"many {quiet[0]:F4} to {pushed[0]:F4} mm, few {quiet[1]:F4} to {pushed[1]:F4} mm");

        // The many ones alone, as the packet of one ion a model has always been able to fly.
        var model = Model(Two(1.0, 1.0), "direct", Cloud.Replace("\"ions\": 60", "\"ions\": 60, \"population\": 60000", StringComparison.Ordinal));
        var alone = Run(Write(System.Text.RegularExpressions.Regex.Replace(
            model, "\"species\": \\[.*?\\],", """ "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },""",
            System.Text.RegularExpressions.RegexOptions.Singleline)));
        var width = Width(alone);
        output.WriteLine($"many, as a packet of one ion: {width:F4} mm");

        // Not exactly: twice the trajectories are closer together, so the force is softened
        // at a shorter distance.
        Assert.Equal(width, pushed[0], 0.05 * width);

        Assert.InRange(quiet[0], 0.03, 0.07);
        Assert.True(pushed[0] > 1.5 * quiet[0]);
        Assert.True(pushed[1] > 1.5 * quiet[1]);
    }

    /// <summary>
    /// In a gas no two ions of the packet share a stream: two species of one mass, one ion each,
    /// launched alike from two places, are scattered differently. Flown alone each is member
    /// zero of its own run and they are scattered alike, which is the control.
    /// </summary>
    [Fact]
    public void NoTwoIonsOfThePacketShareACollisionStream()
    {
        const string Gas = """
            , "gas": { "model": "hardSphere", "pressure": { "value": 0.01, "unit": "mbar" }, "temperature": { "value": 300, "unit": "K" },
                       "mass": { "value": 28.0, "unit": "Da" }, "crossSection": { "value": 150.0, "unit": "angstrom^2" }, "seed": 5 }
            """;
        var species = $"[ {Own("a", 500, 1e-9, 10.0, -500.0)}, {Own("b", 500, 1e-9, 10.0, 500.0)} ]";

        double Apart(string method)
        {
            var z = Run(Write(Model(species, method, extra: Gas))).GetProperty("flown").EnumerateArray()
                .Select(f => method == "none"
                    ? f.GetProperty("finalPositionMm")[2].GetDouble()
                    : f.GetProperty("ensemble").GetProperty("events")[0].GetProperty("zMm").GetDouble()).ToList();

            output.WriteLine($"{method}: z {z[0]:F4} and {z[1]:F4} mm");
            return Math.Abs(z[0] - z[1]);
        }

        Assert.True(Apart("none") < 1e-6);
        Assert.True(Apart("direct") > 1e-2);
    }

    /// <summary>
    /// A species of population zero, starting a centimeter away, changes nothing about the other:
    /// it carries no charge, and the distance between the two clouds does not soften the push
    /// inside either. The other flies as the packet of one ion it would be alone.
    /// </summary>
    [Fact]
    public void ADistantSpeciesOfNoIonsLeavesTheOtherAsItWas()
    {
        var both = Run(Write(Model($"[ {Cloud("many", 60000, 0.0, 3)}, {Cloud("tracer", 0, 10.0, 4)} ]", "direct")));
        var alone = Run(Write(Alone(Cloud("many", 60000, 0.0, 3), 60000)));

        var together = both.GetProperty("flown")[0].GetProperty("ensemble");
        var (widthBoth, widthAlone) = (Width(together), Width(alone.GetProperty("ensemble")));
        var tracer = Width(both.GetProperty("flown")[1].GetProperty("ensemble"));

        output.WriteLine($"width {widthBoth:R} mm beside a distant cloud, {widthAlone:R} alone; the tracer's {tracer:F4}");

        Assert.True(widthAlone > 1.0); // pushed, from 0.05 mm

        // Not to the bit: the packet's one step is held to the error of every member, the
        // tracer's included. 2e-6 as measured; the softening of the whole packet gives percents.
        Assert.Equal(widthAlone, widthBoth, 1e-4 * widthAlone);
        Assert.Equal(0.0, both.GetProperty("flown")[1].GetProperty("population").GetDouble());
        Assert.DoesNotContain(
            together.GetProperty("transmission").GetProperty("warnings").EnumerateArray(),
            w => w.GetProperty("code").GetString() == "spacecharge.softening" && w.GetProperty("severity").GetString() == "ValidityViolation");
    }

    /// <summary>
    /// A species with a source of its own starts where it starts with no space charge. Only one
    /// whose seed an earlier species has used is drawn again, and the run names it.
    /// </summary>
    [Fact]
    public void ASpeciesKeepsTheSeedItDeclares()
    {
        CompiledModel Compiled(int second) => ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(
            Model($"[ {Cloud("a", 10, 0.0, 11)}, {Cloud("b", 10, 1.0, second)}, {Cloud("c", 10, 2.0, 13)} ]", "direct"),
            Io.ModelJson.Options)!).Model!;

        int Seed(CompiledModel model, int index) => Commands.FiguresOfMerit.InPacket(model, index).Cloud.Seed;

        var apart = Compiled(12);
        Assert.Equal([11, 12, 13], Enumerable.Range(0, 3).Select(i => Seed(apart, i)));

        var shared = Compiled(11);
        Assert.Equal((11, 13), (Seed(shared, 0), Seed(shared, 2)));
        Assert.NotEqual(11, Seed(shared, 1));

        string Together(int second) => Run(Write(Model($"[ {Cloud("a", 10, 0.0, 11)}, {Cloud("b", 10, 1.0, second)} ]", "direct")))
            .GetProperty("flightTime").GetProperty("warnings").EnumerateArray()
            .Single(w => w.GetProperty("code").GetString() == "mixture.flown-together").GetProperty("message").GetString()!;

        Assert.Contains("'b' would have started on top of an earlier species", Together(11), StringComparison.Ordinal);
        Assert.DoesNotContain("started on top", Together(12), StringComparison.Ordinal);
    }

    /// <summary>
    /// Ions still flying at the end are confined, pushed or not, one species or several; and a
    /// species of a packet reports no space-charge figure made from its own ions alone.
    /// </summary>
    [Fact]
    public void AHeldPacketSaysItIsHeld()
    {
        static string Short(string model) => model.Replace("\"value\": 500.0, \"unit\": \"us\"", "\"value\": 2.0, \"unit\": \"us\"", StringComparison.Ordinal);

        var run = Run(Write(Short(Model($"[ {Cloud("a", 1000, 0.0, 1)}, {Cloud("b", 1000, 1.0, 2)} ]", "direct"))));
        var alone = Run(Write(Short(Alone(Cloud("a", 1000, 0.0, 1), 1000)))).GetProperty("ensemble");

        foreach (var ensemble in run.GetProperty("flown").EnumerateArray().Select(f => f.GetProperty("ensemble")))
        {
            Assert.Equal(1.0, ensemble.GetProperty("confined").GetProperty("value").GetDouble());
            Assert.Equal(1000, ensemble.GetProperty("population").GetInt32());
            Assert.False(ensemble.TryGetProperty("spaceChargeTimingFraction", out _));
            Assert.False(ensemble.TryGetProperty("spaceChargePopulationLimit", out _));
        }

        Assert.Equal(1.0, alone.GetProperty("confined").GetProperty("value").GetDouble());
        Assert.True(alone.TryGetProperty("spaceChargePopulationLimit", out _));
    }

    private static double Width(JsonElement ensemble)
    {
        var y = ensemble.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("yMm").GetDouble()).ToList();
        var mean = y.Average();
        return Math.Sqrt(y.Average(v => (v - mean) * (v - mean)));
    }

    /// <summary>m/z 500, a ball of 60 trajectories with a source of its own.</summary>
    private static string Cloud(string name, double population, double yMm, int seed) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""
        { "name": "{{name}}", "massToCharge": { "value": 500, "unit": "Da" }, "population": {{population}},
          "source": { "position": { "value": [0.0, {{yMm}}, 0.0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                      "accelerationPotential": { "value": 10.0, "unit": "V" },
                      "cloud": { "ions": 60, "seed": {{seed}}, "transverseSpread": { "value": 0.05, "unit": "mm" }, "longitudinalSpread": { "value": 0.05, "unit": "mm" } } } }
        """);

    /// <summary>The same cloud as a model of one ion.</summary>
    private static string Alone(string species, int population)
    {
        var source = JsonDocument.Parse(species).RootElement.GetProperty("source").GetRawText()
            .Replace("\"ions\": 60", $"\"ions\": 60, \"population\": {population}", StringComparison.Ordinal);

        return Model($"[ {species} ]", "direct").Replace(
            $"\"species\": [ {species} ],",
            $$"""
            "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 }, "source": {{source}},
            """,
            StringComparison.Ordinal);
    }

    /// <summary>What the packet of several species does not do is refused where it is asked for.</summary>
    [Theory]
    [InlineData("pic", "", "/transport/spaceCharge")]
    [InlineData("direct", ", \"imageCharges\": true", "/transport/imageCharges")]
    public void WhatIsNotModeledForSeveralMassesIsRefused(string method, string extra, string path)
    {
        var species = $"[ {Own("light", 100, 1, 10.0, -5.0)}, {Own("heavy", 400, 3, 40.0, 5.0)} ]";

        Assert.Contains(Errors(Model(species, method, extra: extra)), e => e.Path == path && e.Constraint.Contains("one mass", StringComparison.Ordinal));
        Assert.Empty(Errors(Model(species, "direct")));
    }

    /// <summary>Two species at one point with no spread have nothing to hold them apart.</summary>
    [Fact]
    public void TwoSpeciesAtOnePointAreRefused()
    {
        const string Bare = """[ { "name": "a", "massToCharge": { "value": 100, "unit": "Da" } }, { "name": "b", "massToCharge": { "value": 200, "unit": "Da" } } ]""";

        Assert.Contains(Errors(Model(Bare, "direct")), e => e.Path == "/species/1");
        Assert.Empty(Errors(Model(Bare, "none")));
        Assert.Empty(Errors(Model(Bare, "direct", """ "cloud": { "ions": 4, "transverseSpread": { "value": 0.1, "unit": "mm" } } """)));
    }

    /// <summary>The estimate bills the pairs of the whole packet, not each species' own.</summary>
    [Fact]
    public void TheEstimateSumsOverThePairsOfTheWholePacket()
    {
        const string Three = """[ { "name": "a", "massToCharge": { "value": 500, "unit": "Da" } }, { "name": "b", "massToCharge": { "value": 501, "unit": "Da" } }, { "name": "c", "massToCharge": { "value": 502, "unit": "Da" } } ]""";
        var path = Write(Model(Three, "direct", """ "cloud": { "ions": 100, "transverseSpread": { "value": 0.1, "unit": "mm" } } """));

        var (_, stdout, stderr) = Cli("estimate", path, "--json");
        var estimate = JsonDocument.Parse(stdout).RootElement;
        var basis = estimate.GetProperty("basis").GetString()!;

        output.WriteLine(basis + stderr);
        Assert.Contains("300 trajectories give 44,850 pairs", basis, StringComparison.Ordinal);
        Assert.True(estimate.GetProperty("selfFieldSeconds").GetDouble() > 0.0);
        Assert.True(estimate.GetProperty("seconds").GetDouble() > estimate.GetProperty("selfFieldSeconds").GetDouble());
    }

    private static string Own(string name, double massToCharge, double population, double volts, double microns) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""
        { "name": "{{name}}", "massToCharge": { "value": {{massToCharge}}, "unit": "Da" }, "population": {{population}},
          "source": { "position": { "value": [0.0, {{microns * 1e-3}}, 0.0], "unit": "mm" },
                      "direction": { "value": [1, 0, 0] }, "accelerationPotential": { "value": {{volts}}, "unit": "V" } } }
        """);

    private static string Model(string species, string spaceCharge, string? cloud = null, string extra = "") => $$"""
        {
          "schemaVersion": "{{ModelSchema.CurrentVersion}}",
          "name": "pushed-species",
          "species": {{species}},
          {{(species.Contains("\"source\"", StringComparison.Ordinal) ? string.Empty : $$"""
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 10.0, "unit": "V" }{{(cloud is null ? string.Empty : "," + cloud)}}
          },
          """)}}
          "fields": [ { "type": "fieldFree" } ],
          "detector": { "planePoint": { "value": [40.0, 0.0, 0.0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": {
            "mode": "trajectory", "relativeTolerance": 1e-10,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }, "spaceCharge": "{{spaceCharge}}"{{extra}}
          }
        }
        """;

    private static string Said(JsonElement run, string code) =>
        Assert.Single(run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray(), w => w.GetProperty("code").GetString() == code)
            .GetProperty("message").GetString()!;

    private static List<string?> Codes(JsonElement run) =>
        [.. run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString())];

    private string Write(string json)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Cli("init", _root).ExitCode);
        }

        var path = Path.Combine(_root, "models", "pushed.json");
        File.WriteAllText(path, json);
        return path;
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Cli("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(exit == 0 && stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");
        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static IReadOnlyList<Core.Errors.EinzelError> Errors(string json) =>
        ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!).Errors;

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
