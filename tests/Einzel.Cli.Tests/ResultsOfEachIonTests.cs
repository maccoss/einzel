using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That Results has figures for a model of several kinds of ion, under each ion's name: those of its own density,
/// or of its own part of a packet whose ions push on each other. Ions flown apart are held to the runs of each
/// alone in <c>TrajectoryMixtureTests</c>.
/// </summary>
public sealed class ResultsOfEachIonTests(ITestOutputHelper output) : IDisposable
{
    private const double Mobility = 0.09;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-each-ion", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// The faster of two densities is the single-ion run of the same tube, figure for figure and interval for interval;
    /// the slower, of half the mobility, takes twice as long. A sequence of one phase gives them the same.
    /// </summary>
    /// <param name="phased">Whether the run is walked through a timeline.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachDensityHasTheFiguresOfItsOwnRun(bool phased)
    {
        void Walked(JsonObject model)
        {
            if (phased)
            {
                model["sequence"] = new JsonArray(new JsonObject { ["name"] = "drift", ["duration"] = Of(600, "us") });
            }
        }

        var alone = Figures(ResultsCommand.Execute(Tube("alone", Walked)).Classes);
        var both = ResultsCommand.Execute(Tube("both", model =>
        {
            Walked(model);
            Species(model, ("fast", Mobility, 10000, null), ("slow", Mobility / 2.0, 10000, null));
        }));

        Assert.Empty(both.Classes);
        Assert.Equal(["fast", "slow"], both.Ions.Select(ion => ion.Name));

        var (fast, slow) = (Figures(both.Ions[0].Classes), Figures(both.Ions[1].Classes));
        Assert.Equal(alone.Keys.Order(StringComparer.Ordinal), fast.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("transmission", fast.Keys);

        foreach (var (name, figure) in alone)
        {
            output.WriteLine($"{name}: alone {figure.Value:G9} [{figure.Lower:G9}, {figure.Upper:G9}], fast {fast[name].Value:G9}, slow {slow[name].Value:G9}");
            Assert.Equal(figure.Value, fast[name].Value, Math.Abs(figure.Value) * 1e-9);
            Assert.Equal(figure.Lower, fast[name].Lower, Math.Abs(figure.Value) * 1e-9);
            Assert.Equal(figure.Upper, fast[name].Upper, Math.Abs(figure.Value) * 1e-9);
        }

        Assert.Equal(2.0, slow["transitTime"].Value / fast["transitTime"].Value, 0.01);

        // Its interval is how far its own figure moved on the coarser grid, not how far the other's did.
        var halved = Figures(ResultsCommand.Execute(Tube("slow", model =>
        {
            Walked(model);
            model["transport"]!["mobility"]!["zeroField"] = Of(Mobility / 2.0, "m^2/(V s)");
        })).Classes);

        foreach (var (name, figure) in halved)
        {
            // Nearly, since the faster ion sets the step both are advanced by.
            var wide = figure.Upper - figure.Lower;
            output.WriteLine($"{name}: slow {slow[name].Lower:G6} to {slow[name].Upper:G6}, alone {figure.Lower:G6} to {figure.Upper:G6}");
            Assert.Equal(figure.Lower, slow[name].Lower, Math.Max(0.5 * wide, 0.05 * figure.Value));
            Assert.Equal(figure.Upper, slow[name].Upper, Math.Max(0.5 * wide, 0.05 * figure.Value));
        }
    }

    /// <summary>A transit is of a packet, so an ion that arrives as a beam has none, whatever the other does.</summary>
    [Fact]
    public void AnIonFedAsABeamHasNoTransit()
    {
        var shown = ResultsCommand.Execute(Tube("fed", model => Species(model, ("packet", Mobility, 10000, null), ("beam", Mobility, 0, 1e8))));

        Assert.Contains("transitTime", Figures(shown.Ions[0].Classes).Keys);
        Assert.DoesNotContain("transitTime", Figures(shown.Ions[1].Classes).Keys);
        Assert.Contains("transmission", Figures(shown.Ions[1].Classes).Keys);
    }

    /// <summary>
    /// The figures of ions that push on each other are of the packet they made together: what the run itself reports,
    /// and not what either ion does alone.
    /// </summary>
    [Fact]
    public void AnIonOfAPacketHasTheFiguresOfThePacket()
    {
        const string Cloud = """ "cloud": { "ions": 40, "seed": 5, "temperature": { "value": 300, "unit": "K" }, "transverseSpread": { "value": 0.1, "unit": "mm" }, "longitudinalSpread": { "value": 0.1, "unit": "mm" } }""";
        const string Light = """{ "name": "light", "massToCharge": { "value": 100, "unit": "Da" }, "population": 4000 }""";
        const string Heavy = """{ "name": "heavy", "massToCharge": { "value": 101, "unit": "Da" }, "population": 4000 }""";

        var path = Write("packet", Packet(Cloud, $"\"species\": [ {Light}, {Heavy} ]"));
        var run = RunCommand.Execute(path, new Project.ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!.Flown!;
        var shown = ResultsCommand.Execute(path);

        for (var i = 0; i < 2; i++)
        {
            var figures = Figures(shown.Ions[i].Classes);
            var ensemble = run[i].Ensemble!;

            Assert.Equal(run[i].FlightTime.Value, figures["flightTime"].Value);
            Assert.Equal(ensemble.Transmission.Value, figures["transmission"].Value);
            Assert.Equal(ensemble.ResolvingPower!.Value, figures["resolvingPower"].Value, ensemble.ResolvingPower.Value * 1e-9);
            Assert.Equal(ensemble.EmittanceMmMrad!.Value, figures["emittance"].Value, ensemble.EmittanceMmMrad.Value * 1e-9);

            // Flown for itself, and after it the packet's own is still what is read.
            Assert.Equal(ensemble.TurnAroundFwhmNs!.Value, figures["turnAroundTime"].Value, ensemble.TurnAroundFwhmNs.Value * 1e-9);
        }

        var alone = Figures(ResultsCommand.Execute(Write("light", Packet(
            Cloud.Replace("\"ions\": 40", "\"ions\": 40, \"population\": 4000", StringComparison.Ordinal),
            "\"ion\": { \"massToCharge\": { \"value\": 100, \"unit\": \"Da\" } }"))).Classes);
        var among = Figures(shown.Ions[0].Classes);
        output.WriteLine($"resolving power {among["resolvingPower"].Value:G6} among the others, {alone["resolvingPower"].Value:G6} alone");
        Assert.True(among["resolvingPower"].Value < 0.95 * alone["resolvingPower"].Value);
    }

    /// <summary>
    /// What a run says of a cloud whose ions push on each other is in Results, of one kind of ion as of several: how close two
    /// may be before the push is weakened. It was said on the ensemble, which Results did not read (GRD-2).
    /// </summary>
    [Fact]
    public void WhatTheCloudEarnedIsSaid()
    {
        const string Cloud = """ "cloud": { "ions": 40, "population": 4000, "seed": 5, "temperature": { "value": 300, "unit": "K" }, "transverseSpread": { "value": 0.1, "unit": "mm" }, "longitudinalSpread": { "value": 0.1, "unit": "mm" } }""";
        var path = Write("cloud", Packet(Cloud, "\"ion\": { \"massToCharge\": { \"value\": 100, \"unit\": \"Da\" } }"));
        var ensemble = RunCommand.Execute(path, new Project.ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!.Ensemble!;
        var said = ResultsCommand.Execute(path).Warnings.Select(w => w.Code).ToList();

        Assert.Contains("spacecharge.softening", ensemble.Transmission.Warnings.Select(w => w.Code));
        Assert.All(ensemble.Transmission.Warnings, w => Assert.Single(said, code => code == w.Code));
    }

    /// <summary>Two fields that each earn a warning of the same kind are both named, as they are on the run (GRD-2).</summary>
    [Fact]
    public void TwoWarningsOfOneKindAreBothSaid()
    {
        const string Code = "field.beyond-declared-depth";
        var model = JsonNode.Parse(CatalogCommand.Read("example", "single-stage-reflectron"))!;
        model["parameters"]!["capPotential"]!["value"] = 3.0;

        // A second mirror behind the source, of another depth, so what is said of it differs.
        var behind = model["fields"]![0]!.DeepClone();
        behind["planePoint"]!["value"] = new JsonArray(-200, 0, 0);
        behind["inwardNormal"]!["value"] = new JsonArray(-1, 0, 0);
        behind["turningDepth"] = Of(20, "mm");
        model["fields"]!.AsArray().Add(behind);

        var path = Write("mirrors", model.ToJsonString());
        var run = RunCommand.Execute(path, new Project.ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!;
        string[] Said(IEnumerable<ValidityWarning> warnings) => [.. warnings.Where(w => w.Code == Code).Select(w => w.Message)];

        var results = Said(ResultsCommand.Execute(path).Warnings);
        Assert.Equal(2, results.Distinct().Count());
        Assert.Equal(run.FlightTime.Warnings.Where(w => w.Code == Code).Select(w => w.Message), results);
    }

    /// <summary>What one ion's part of a packet earned is on each figure read off that part.</summary>
    [Fact]
    public void WhatAPartOfAPacketEarnedIsOnItsFigures()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(Write("part", Packet(
            """ "cloud": { "ions": 20, "transverseSpread": { "value": 0.1, "unit": "mm" }, "longitudinalSpread": { "value": 0.1, "unit": "mm" } }""",
            "\"ion\": { \"massToCharge\": { \"value\": 100, \"unit\": \"Da\" } }"))))).Model!;
        ValidityWarning Of(string code) => new(code, "said", WarningSeverity.Qualified);

        using var shared = FiguresOfMerit.ShareFlightsWithin();
        FiguresOfMerit.ShareTheirPart(model, new CloudFlight(null, [], [new LossChannel("wall", 20)]) { Warnings = [Of("flown.said")], DetectorWarnings = [Of("landed.said")] });

        var codes = FiguresOfMerit.Measure("confined", model)!.Warnings.Select(w => w.Code).ToList();
        Assert.Contains("flown.said", codes);
        Assert.Contains("landed.said", codes);
    }

    /// <summary>One ion of each, pushing on the other, has a flight time and nothing of a cloud.</summary>
    [Fact]
    public void ASingleIonOfEachKindHasAFlightTime()
    {
        var shown = ResultsCommand.Execute(Write("pair", Packet(string.Empty, """
            "species": [ { "name": "a", "massToCharge": { "value": 100, "unit": "Da" } },
                         { "name": "b", "massToCharge": { "value": 400, "unit": "Da" },
                           "source": { "position": { "value": [0, 1, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] }, "accelerationPotential": { "value": 10, "unit": "V" } } } ]
            """)));

        Assert.All(shown.Ions, ion => Assert.Contains("flightTime", Figures(ion.Classes).Keys));
        Assert.All(shown.Ions, ion => Assert.DoesNotContain("transmission", Figures(ion.Classes).Keys));
        Assert.StartsWith("'a', 'b': ", Assert.Single(shown.Warnings, w => w.Code == "results.no-cloud").Message, StringComparison.Ordinal);
    }

    /// <summary>A preview prints each ion's flight time under its name, and has none of the model's.</summary>
    [Fact]
    public void APreviewHasAFlightTimeForEachIon()
    {
        var path = Write("two", Packet(string.Empty, """
            "species": [ { "name": "a", "massToCharge": { "value": 100, "unit": "Da" } }, { "name": "b", "massToCharge": { "value": 400, "unit": "Da" } } ]
            """).Replace("\"direct\"", "\"none\"", StringComparison.Ordinal));

        var preview = PreviewCommand.Execute(path);

        Assert.True(preview.Completed);
        Assert.True(double.IsNaN(preview.FlightTime.Value));
        Assert.Contains(preview.FlightTime.Warnings, w => w.Code == "result.preview-tier");
        Assert.Equal(["a", "b"], preview.Flown!.Select(ion => ion.Name));
        Assert.Equal(2.0, preview.Flown![1].FlightTime.Value / preview.Flown[0].FlightTime.Value, 6);
        Assert.All(preview.Flown, ion => Assert.Contains(ion.FlightTime.Warnings, w => w.Code == "result.preview-tier"));
        Assert.Single(preview.FlightTime.Warnings, w => w.Code == "result.preview-tier");

        var said = new StringWriter();
        var (before, errors) = (Console.Out, Console.Error);

        try
        {
            Console.SetOut(said);
            Console.SetError(TextWriter.Null);
            Assert.Equal(0, Program.Main(["preview", path]));
        }
        finally
        {
            Console.SetOut(before);
            Console.SetError(errors);
        }

        Assert.Contains(" us of a (preview)", said.ToString(), StringComparison.Ordinal);
        Assert.Contains(" us of b (preview)", said.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("NaN", said.ToString(), StringComparison.Ordinal);
    }

    private static Dictionary<string, FigureEnvelope> Figures(IEnumerable<FigureClass> classes) => classes
        .SelectMany(c => c.Figures)
        .Where(f => f.Measured is not null)
        .ToDictionary(f => f.Name, f => f.Measured!, StringComparer.Ordinal);

    private static JsonObject Of(double value, string unit) => new() { ["value"] = value, ["unit"] = unit };

    private static void Species(JsonObject model, params (string Name, double Mobility, double Population, double? Rate)[] ions)
    {
        var massToCharge = model["ion"]!["massToCharge"]!;
        model.Remove("ion");
        model["transport"]!.AsObject().Remove("mobility");
        model["source"]!["cloud"]!.AsObject().Remove("population");
        model["species"] = new JsonArray([.. ions.Select(ion =>
        {
            var one = new JsonObject
            {
                ["name"] = ion.Name,
                ["massToCharge"] = massToCharge.DeepClone(),
                ["mobility"] = new JsonObject { ["zeroField"] = Of(ion.Mobility, "m^2/(V s)") },
                ["population"] = ion.Population,
            };

            if (ion.Rate is { } rate)
            {
                one["rate"] = Of(rate, "1/s");
            }

            return one;
        })]);
    }

    private string Tube(string name, Action<JsonObject> edit)
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", name + ".json");
        ProjectCommands.New(path, "example", "drift-tube-diffusion", dryRun: false);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["schemaVersion"] = ModelSchema.CurrentVersion;
        model["transport"]!["maximumFlightTime"] = Of(600, "us");
        edit(model);
        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    private static string Packet(string cloud, string ions) => $$"""
        {
          "schemaVersion": "{{ModelSchema.CurrentVersion}}", "name": "packet", {{ions}},
          "source": { "position": { "value": [0, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                      "accelerationPotential": { "value": 10, "unit": "V" }{{(cloud.Length > 0 ? ", " + cloud : string.Empty)}} },
          "fields": [ { "type": "fieldFree" } ],
          "detector": { "planePoint": { "value": [40, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "mode": "trajectory", "relativeTolerance": 1e-10, "maximumFlightTime": { "value": 500, "unit": "us" }, "spaceCharge": "direct" }
        }
        """;

    private string Write(string name, string json)
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", name + ".json");
        File.WriteAllText(path, json);

        return path;
    }

    /// <summary>
    /// Ions flown apart that are too many to be are said to be, each by its own number: the cloud's warning was on no ion's
    /// figures, and was worked out for one ion a trajectory (GRD-2).
    /// </summary>
    [Fact]
    public void WhatEachCloudEarnedIsSaidOfItsIon()
    {
        const string Cloud = """ "cloud": { "ions": 20, "seed": 5, "transverseSpread": { "value": 0.1, "unit": "mm" }, "longitudinalSpread": { "value": 0.1, "unit": "mm" } }""";
        var path = Write("apart", Packet(Cloud, """
            "species": [ { "name": "many", "massToCharge": { "value": 100, "unit": "Da" }, "population": 50000 },
                         { "name": "one", "massToCharge": { "value": 400, "unit": "Da" }, "population": 1 } ]
            """).Replace("\"direct\"", "\"none\"", StringComparison.Ordinal));

        var said = Assert.Single(ResultsCommand.Execute(path).Warnings, w => w.Code == "spacecharge.ignored").Message;
        output.WriteLine(said);
        Assert.StartsWith("species 'many': a packet of 50000 ions", said, StringComparison.Ordinal);

        // As that ion's own model says it, and once each where both earn it.
        var both = Write("both", File.ReadAllText(path).Replace("\"population\": 1 ", "\"population\": 40000 ", StringComparison.Ordinal));
        Assert.Equal(
            ["species 'many': a packet of 50000 ", "species 'one': a packet of 40000 "],
            ResultsCommand.Execute(both).Warnings.Where(w => w.Code == "spacecharge.ignored").Select(w => w.Message[..(w.Message.IndexOf("000 ", StringComparison.Ordinal) + 4)]));
    }

    /// <summary>
    /// A preview says of each ion what is of that ion, by name, on the command line too: one that ran out of time was
    /// covered by one that did not.
    /// </summary>
    [Fact]
    public void APreviewSaysWhichIonItWarnsOf()
    {
        var path = Write("late", Packet(string.Empty, """
            "species": [ { "name": "light", "massToCharge": { "value": 100, "unit": "Da" } },
                         { "name": "slow", "massToCharge": { "value": 100000, "unit": "Da" } } ]
            """).Replace("\"direct\"", "\"none\"", StringComparison.Ordinal).Replace("\"value\": 500,", "\"value\": 100,", StringComparison.Ordinal));

        var late = Assert.Single(PreviewCommand.Execute(path).FlightTime.Warnings, w => w.Code == "TRAJECTORY_INCOMPLETE").Message;
        Assert.StartsWith("species 'slow': ", late, StringComparison.Ordinal);
        Assert.Contains(ResultsCommand.Execute(path, preview: true).Warnings, w => w.Message == late);

        var errors = Console.Error;
        var said = new StringWriter();

        try
        {
            Console.SetError(said);
            Assert.Equal(0, Program.Main(["preview", path]));
        }
        finally
        {
            Console.SetError(errors);
        }

        Assert.Contains(late, said.ToString(), StringComparison.Ordinal);
    }
}
