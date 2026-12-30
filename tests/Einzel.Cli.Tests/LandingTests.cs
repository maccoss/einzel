using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;

namespace Einzel.Cli.Tests;

/// <summary>Where on the detector the ions land, which is what a deflector, a sector and a velocity filter are set by.</summary>
/// <remarks>
/// An ion through a potential V that crosses a length L in a field E across its way falls E L^2 / 4 V, whatever its mass and its charge.
/// </remarks>
public sealed class LandingTests
{
    // 100 V, 20 mm, and 1000 V/m down: 1 mm, from a start 0.5 mm above the axis.
    private const double Fallen = 0.5 - 1.0;

    private static JsonNode Model(double fieldDown = 1000.0) => JsonNode.Parse($$"""
        {
          "schemaVersion": "0.4", "name": "fall", "description": "An ion falling across its way.",
          "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [2, 0.5, 0.25], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 100, "unit": "V" }
          },
          "fields": [ { "type": "uniform", "field": { "value": [0, {{-fieldDown}}, 0], "unit": "V/m" } } ],
          "detector": { "planePoint": { "value": [22, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "maximumFlightTime": { "value": 100, "unit": "us" } }
        }
        """)!;

    private static CompiledModel Compile(JsonNode json)
    {
        var (model, errors) = ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(json.ToJsonString(), Io.ModelJson.Options)!);

        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return model!;
    }

    private static JsonNode Cloud(JsonNode model, int ions)
    {
        model["source"]!["cloud"] = JsonNode.Parse($$"""{ "ions": {{ions}}, "seed": 3, "transverseSpread": { "value": 0.2, "unit": "mm" } }""");

        return model;
    }

    private static double? At(string figure, CompiledModel model) => FiguresOfMerit.Evaluator(figure)(model) * 1e3;

    /// <summary>One ion lands where it has fallen to, along each axis of the detector's plane, and its interval holds that.</summary>
    [Fact]
    public void OneIonLandsWhereItHasFallenTo()
    {
        var model = Compile(Model());

        Assert.Equal(Fallen, At("landingY", model)!.Value, 9);
        Assert.Equal(0.25, At("landingZ", model)!.Value, 9);

        var measured = FiguresOfMerit.Measure("landingY", model)!;
        var (value, interval, _, _) = measured;
        Assert.Equal(Fallen, value.In("mm"), 9);
        Assert.InRange(interval.WidthSi * 1e3, 0.0, 1e-6);
        Assert.IsType<Evidence.Convergence>(measured.Evidence);
    }

    /// <summary>A cloud lands with its middle there, within what so many ions say of a middle.</summary>
    [Fact]
    public void ACloudsMiddleIsWhereItLands()
    {
        var model = Compile(Cloud(Model(), 400));
        var (value, interval, _, _) = FiguresOfMerit.Measure("landingY", model)!;
        var half = (interval.WidthSi * 1e3) / 2.0;

        Assert.Equal(At("landingY", model)!.Value, value.In("mm"), 12);
        Assert.InRange(Fallen, value.In("mm") - (2.0 * half), value.In("mm") + (2.0 * half));

        // 0.2 mm over the root of 400, two of them each way.
        Assert.InRange(half, 0.01, 0.03);
        Assert.InRange(At("landingZ", model)!.Value, 0.25 - 0.04, 0.25 + 0.04);
    }

    /// <summary>Along the way the detector faces every ion lands at the detector, which is no finding; one that faces between two axes has a place along both.</summary>
    /// <param name="ions">How many ions, or none for the one.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void ThereIsNoneAlongTheWayTheDetectorFaces(int ions)
    {
        var json = ions == 0 ? Model() : Cloud(Model(), ions);
        var model = Compile(json);

        Assert.Null(At("landingX", model));
        Assert.Null(FiguresOfMerit.Measure("landingX", model));
        Assert.Equal("the detector faces along x and so every ion lands where it is", FiguresOfMerit.WhyNone("landingX", model));

        json["detector"]!["normal"] = JsonNode.Parse("""{ "value": [-1, -1, 0] }""");
        var slanted = Compile(json);

        Assert.Equal(22.0, At("landingX", slanted)!.Value + At("landingY", slanted)!.Value, 6);
        Assert.NotNull(FiguresOfMerit.Measure("landingX", slanted));
    }

    /// <summary>Ions that do not reach the detector land nowhere on it, and it says where they went.</summary>
    [Fact]
    public void AnIonThatDoesNotArriveLandsNowhere()
    {
        var json = Model();
        json["detector"]!["radius"] = JsonNode.Parse("""{ "value": 0.01, "unit": "mm" }""");

        Assert.Null(At("landingY", Compile(json)));
        Assert.StartsWith("the ion did not reach the detector: it missed", FiguresOfMerit.WhyNone("landingY", Compile(json)), StringComparison.Ordinal);

        // Two that arrive are too few for a middle, as they are for a spot.
        Assert.Null(At("landingY", Compile(Cloud(Model(), 2))));
        Assert.Equal("every ion of the cloud reached the detector, and it takes three", FiguresOfMerit.WhyNone("landingY", Compile(Cloud(Model(), 2))));

        Cloud(json, 4);
        Assert.Null(At("landingY", Compile(json)));
        Assert.StartsWith("none of the 4 ions reached the detector: 4 missed", FiguresOfMerit.WhyNone("landingY", Compile(json)), StringComparison.Ordinal);
    }

    /// <summary>Ions a dynode collects are counted and cross no plane, so where they land, their spot and their emittance are not given, and it says why.</summary>
    /// <param name="ions">How many ions, or none for the one.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void IonsAnElectrodeCollectsCrossNoPlane(int ions)
    {
        const string Collected = "it is of ions that cross the detector's plane, and those that arrived were collected by electrodes";
        var root = Path.Combine(Path.GetTempPath(), "einzel-landing", Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(root, "box.json");
            ProjectCommands.New(path, "template", "empty-flat-box");
            var json = JsonNode.Parse(File.ReadAllText(path))!;

            // The plate in the ions' way, held at nothing and collecting what hits it.
            json["parameters"]!["plateCenterY"]!["value"] = 0.0;
            json["parameters"]!["platePotential"]!["value"] = 0.0;
            json["detector"]!["collectors"] = new JsonArray("plate");
            var model = Compile(ions == 0 ? json : Cloud(json, ions));

            foreach (var figure in ions == 0 ? ["landingY"] : new[] { "landingY", "spotSize", "emittance", "normalizedEmittance" })
            {
                Assert.Null(At(figure, model));
                Assert.Null(FiguresOfMerit.Measure(figure, model));
                Assert.Equal(Collected, FiguresOfMerit.WhyNone(figure, model));
            }

            if (ions > 0)
            {
                Assert.Equal(1.0, FiguresOfMerit.Evaluator("transmission")(model));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>One ion's place counts what the mesh may move it by, and the finer mesh is within that.</summary>
    [Fact]
    public void OneIonsPlaceCountsTheMesh()
    {
        var root = Path.Combine(Path.GetTempPath(), "einzel-landing", Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(root, "box.json");
            ProjectCommands.New(path, "template", "empty-flat-box");
            var (value, interval, _, _) = FiguresOfMerit.Measure("landingY", Compile(JsonNode.Parse(File.ReadAllText(path))!))!;
            var half = (interval.WidthSi * 1e3) / 2.0;

            var finer = JsonNode.Parse(File.ReadAllText(path))!;
            finer["parameters"]!["cellSize"]!["value"] = 0.25;

            Assert.InRange(half, 1e-7, 0.5);
            Assert.InRange(At("landingY", Compile(finer))!.Value, value.In("mm") - half, value.In("mm") + half);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>In a gas one ion's place is one history's and says so, and is not judged against a finer mesh; a cloud's is neither.</summary>
    /// <param name="ions">How many ions, or none for the one.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void OneIonInAGasIsOneHistory(int ions)
    {
        var root = Path.Combine(Path.GetTempPath(), "einzel-landing", Guid.NewGuid().ToString("N"));

        try
        {
            var path = Path.Combine(root, "box.json");
            ProjectCommands.New(path, "template", "empty-flat-box");
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            json["transport"]!["gas"] = JsonNode.Parse("""
                { "model": "hardSphere", "pressure": { "value": 0.0001, "unit": "mbar" }, "mass": { "value": 28.0134, "unit": "Da" }, "crossSection": { "value": 250, "unit": "Å^2" } }
                """);
            File.WriteAllText(path, (ions == 0 ? json : Cloud(json, ions)).ToJsonString());

            var (_, _, _, warnings) = FiguresOfMerit.Measure("landingY", Compile(json))!;
            Assert.Equal(ions == 0, warnings.Any(w => w.Code == RunCommand.OneHistory.Code));

            var landing = MeshCommand.Execute(path).Figures.Single(f => f.Name == "landingY");
            Assert.Equal(ions == 0, landing.OneHistory);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>It is billed one flight, or the cloud's, and is looked for as a value and not as the most or the least there is.</summary>
    [Fact]
    public void ItIsBilledWhatItFlies()
    {
        Assert.Equal((1, 30), (FiguresOfMerit.FlightsPerEvaluation("landingY", 21, null), FiguresOfMerit.FlightsPerEvaluation("landingY", 21, 30)));
        Assert.True(FiguresOfMerit.FliesTheCloud("landingZ"));
        Assert.All(["landingX", "landingY", "landingZ"], (string name) => Assert.True(FiguresOfMerit.Describe(name).ForAValue));
    }
}
