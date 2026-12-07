using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Model;

namespace Einzel.Cli.Tests;

/// <summary>
/// <c>axisCrossing</c>: where the nominal ion first crosses the x axis, as a figure of merit, so a
/// lens's focal point can be scanned and optimised without a second model whose detector is the
/// axis.
/// </summary>
/// <remarks>
/// Checked against a closed form the figure has no part in: an ion launched along x at height
/// <c>y0</c> into a uniform field pulling it toward the axis falls as <c>y0 - (qE/2m) t^2</c>,
/// so it crosses at <c>t = sqrt(2 y0 m / qE)</c>, and its x speed never changes.
/// </remarks>
public sealed class AxisCrossingTests
{
    private const double ElementaryCharge = 1.602176634e-19;
    private const double Dalton = 1.66053906892e-27;

    [Fact]
    public void ARayInAUniformFieldCrossesWhereTheClosedFormSays()
    {
        var model = Compile(Model(heightMm: 1.0, pullVoltsPerMetre: 2000.0));

        var crossing = FiguresOfMerit.Evaluator("axisCrossing")(model);

        var mass = 500.0 * Dalton;
        var time = Math.Sqrt(2.0 * 1e-3 * mass / (ElementaryCharge * 2000.0));
        var expected = 0.002 + (model.LaunchSpeedSi() * time);

        Assert.NotNull(crossing);
        Assert.True(
            Math.Abs((crossing.Value / expected) - 1.0) < 1e-9,
            $"crossed at {crossing.Value * 1e3:F9} mm against {expected * 1e3:F9} mm");
    }

    [Fact]
    public void ARayLaunchedBelowTheAxisCrossesTheSameWay()
    {
        // The crossing is measured along the direction the ion started off axis, so a launch at
        // -y into a field pushing +y is the mirror image and crosses at the same x.
        var above = FiguresOfMerit.Evaluator("axisCrossing")(Compile(Model(1.0, 2000.0)));
        var below = FiguresOfMerit.Evaluator("axisCrossing")(Compile(Model(-1.0, -2000.0)));

        Assert.NotNull(above);
        Assert.Equal(above, below);
    }

    [Fact]
    public void ARayOnTheAxisHasNoCrossing()
    {
        Assert.Null(FiguresOfMerit.Evaluator("axisCrossing")(Compile(Model(0.0, 2000.0))));
    }

    [Fact]
    public void ARayPushedAwayFromTheAxisNeverCrosses()
    {
        Assert.Null(FiguresOfMerit.Evaluator("axisCrossing")(Compile(Model(1.0, -2000.0))));
    }

    /// <summary>A skew ray meets the crossing plane off the axis, and has not crossed it.</summary>
    [Fact]
    public void ASkewRayPassesTheAxisRatherThanCrossingIt()
    {
        Assert.Null(FiguresOfMerit.Evaluator("axisCrossing")(Compile(Model(1.0, 2000.0, direction: "[1, 0, 1]"))));
    }

    /// <summary>A run that steps a density has no ray, so the figure is refused.</summary>
    [Fact]
    public void ADiffusiveRunIsRefused()
    {
        var model = Compile(Model(1.0, 2000.0, transport: Diffusive));

        var refused = Assert.Throws<Core.Errors.EinzelException>(() => FiguresOfMerit.Evaluator("axisCrossing")(model));

        Assert.Equal("/transport/mode", refused.Error.Path);
    }

    private const string Diffusive = """
        ,
        "mode": "diffusion",
        "densityGrid": {
          "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
          "minY": { "value": -4, "unit": "mm" }, "maxY": { "value": 4, "unit": "mm" },
          "intervalsX": 16, "intervalsY": 8
        },
        "gas": {
          "model": "hardSphere",
          "pressure": { "value": 1, "unit": "mbar" },
          "mass": { "value": 28.0134, "unit": "Da" },
          "crossSection": { "value": 250, "unit": "Å^2" }
        }
""";

    [Fact]
    public void TheFigureIsCatalogued()
    {
        var info = FiguresOfMerit.All.Single(f => f.Name == "axisCrossing");

        Assert.Equal("mm", info.Unit);
    }

    // An ion of m/z 500 at x = 2 mm, launched along x through 100 V, in a uniform field whose
    // y component pulls it toward the axis when positive (a positive ion above the axis feels
    // a negative E_y).
    private static string Model(double heightMm, double pullVoltsPerMetre, string direction = "[1, 0, 0]", string transport = "") => $$"""
    {
      "schemaVersion": "0.4",
      "name": "fall",
      "description": "A ray falling onto the axis in a uniform field.",
      "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
      "source": {
        "position": { "value": [2, {{heightMm}}, 0], "unit": "mm" },
        "direction": { "value": {{direction}} },
        "accelerationPotential": { "value": 100, "unit": "V" }
      },
      "fields": [
        { "type": "uniform", "field": { "value": [0, {{-pullVoltsPerMetre}}, 0], "unit": "V/m" } }
      ],
      "detector": {
        "planePoint": { "value": [1000, 0, 0], "unit": "mm" },
        "normal": { "value": [-1, 0, 0] }
      },
      "transport": {
        "maximumFlightTime": { "value": 100, "unit": "us" }{{transport}}
      }
    }
    """;

    private static CompiledModel Compile(string json)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!;
        var (model, errors) = ModelValidator.Validate(document);

        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return model!;
    }
}
