using Einzel.Core.Model;
using Einzel.Io;
using Xunit;
using Xunit.Abstractions;

namespace Einzel.Render.Tests;

/// <summary>
/// A conductor with a hole through it is drawn with the hole: one filled shape whose inner
/// outline is unpainted, and not a second filled shape on top of the first.
/// </summary>
/// <remarks>
/// A section fills each outline it traces. A bored block has two, and filled one after the
/// other the bore is painted solid: metal in the figure where the model has none, under the
/// field lines and the paths that run through the bore.
/// </remarks>
public sealed class SectionHoleTests(ITestOutputHelper output)
{
    /// <summary>A grounded block with a 5 mm bore and a 1.5 mm rod at 100 V along its middle.</summary>
    private const string BoredBlock = """
    {
      "schemaVersion": "0.25",
      "name": "bored-block",
      "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
      "source": {
        "position": { "value": [-3.5, 0, 0], "unit": "mm" },
        "direction": { "value": [0, 1, 0] },
        "accelerationPotential": { "value": 30, "unit": "V" }
      },
      "fields": [
        {
          "type": "solved2d",
          "solve": {
            "minX": { "value": -10, "unit": "mm" }, "maxX": { "value": 10, "unit": "mm" },
            "minY": { "value": -10, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
            "cellSize": { "value": 0.25, "unit": "mm" },
            "boundaryIsDiscontinuous": false,
            "electrodes": [
              {
                "name": "block", "shape": "rectangle",
                "minX": { "value": -8, "unit": "mm" }, "maxX": { "value": 8, "unit": "mm" },
                "minY": { "value": -8, "unit": "mm" }, "maxY": { "value": 8, "unit": "mm" },
                "potential": { "value": 0, "unit": "V" },
                "subtract": [
                  { "shape": "disc", "centreX": { "value": 0, "unit": "mm" }, "centreY": { "value": 0, "unit": "mm" }, "radius": { "value": 5, "unit": "mm" } }
                ]
              },
              {
                "name": "rod", "shape": "disc",
                "centreX": { "value": 0, "unit": "mm" }, "centreY": { "value": 0, "unit": "mm" },
                "radius": { "value": 1.5, "unit": "mm" },
                "potential": { "value": 100, "unit": "V" }
              }
            ]
          }
        }
      ],
      "detector": {
        "planePoint": { "value": [0, 9.5, 0], "unit": "mm" },
        "normal": { "value": [0, -1, 0] }
      },
      "transport": {
        "mode": "trajectory",
        "relativeTolerance": 1e-9,
        "maximumFlightTime": { "value": 40, "unit": "us" }
      }
    }
    """;

    private static CompiledModel Compile(string json)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(json), null);

        Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);

        return validation.Model!;
    }

    /// <summary>
    /// The block is one path with the bore as a ring in it, and the rod inside the bore is
    /// a path of its own.
    /// </summary>
    [Fact]
    public void ABoreIsARingInItsBlock()
    {
        var figure = SectionRenderer.Render(Compile(BoredBlock), new RenderSpec());
        var conductors = figure.Scene.Paths.Where(p => p.Layer == "conductors").ToList();

        Assert.Equal(2, conductors.Count);

        var block = Assert.Single(conductors, p => p.Rings.Count > 0);
        var rod = Assert.Single(conductors, p => p.Rings.Count == 0);
        var bore = Assert.Single(block.Rings);

        static (double X, double Y, double HalfWidth) Box(IReadOnlyList<PagePoint> points) =>
            (0.5 * (points.Min(p => p.X) + points.Max(p => p.X)),
             0.5 * (points.Min(p => p.Y) + points.Max(p => p.Y)),
             0.5 * (points.Max(p => p.X) - points.Min(p => p.X)));

        var (blockX, blockY, blockHalf) = Box(block.Points);
        var (boreX, boreY, boreHalf) = Box(bore);
        var (rodX, rodY, rodHalf) = Box(rod.Points);

        output.WriteLine(
            $"on the page: block half-width {blockHalf:F2} mm, bore {boreHalf:F2} mm, rod {rodHalf:F2} mm; "
            + $"{bore.Count} points round the bore");

        // All three about one middle, and in the model's proportions: 8, 5 and 1.5 mm.
        Assert.Equal(blockX, boreX, 1);
        Assert.Equal(blockY, boreY, 1);
        Assert.Equal(blockX, rodX, 1);
        Assert.Equal(blockY, rodY, 1);
        Assert.Equal(5.0 / 8.0, boreHalf / blockHalf, 2);
        Assert.Equal(1.5 / 8.0, rodHalf / blockHalf, 2);
        Assert.True(block.Closed && rod.Closed);
        Assert.True(bore.Count >= 12, $"the bore is drawn with {bore.Count} points");

        // Both outlines of the block are counted as cut, so the figure does not say the
        // plane misses its conductors.
        Assert.DoesNotContain(figure.Warnings, w => w.Code == "render.plane-misses-conductors");
    }

    /// <summary>Both formats paint the ring by the even-odd rule, and a plain path as it was.</summary>
    [Fact]
    public void BothFormatsLeaveTheBoreUnpainted()
    {
        var figure = SectionRenderer.Render(Compile(BoredBlock), new RenderSpec());

        var svg = SvgWriter.Write(figure.Scene);
        var pdf = System.Text.Encoding.Latin1.GetString(PdfWriter.Write(figure.Scene));

        // One path in each has a second outline and the even-odd rule: the block.
        Assert.Equal(1, Count(svg, "fill-rule=\"evenodd\""));
        Assert.Equal(1, Count(pdf, "\nB*\n"));

        var path = svg[svg.LastIndexOf("<path", svg.IndexOf("evenodd", StringComparison.Ordinal), StringComparison.Ordinal)..];
        var d = path[..path.IndexOf("fill=", StringComparison.Ordinal)];

        Assert.Equal(2, Count(d, "M"));
        Assert.Equal(2, Count(d, "Z"));

        // The rod, with no ring, is painted by the ordinary operator.
        Assert.Contains("\nB\n", pdf, StringComparison.Ordinal);

        static int Count(string text, string what)
        {
            var (count, at) = (0, 0);

            while ((at = text.IndexOf(what, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += what.Length;
            }

            return count;
        }
    }

    /// <summary>A scene with no ring is written exactly as it was before rings existed.</summary>
    [Fact]
    public void APathWithNoRingIsWrittenAsItWas()
    {
        var path = new ScenePath(
            [new PagePoint(1, 1), new PagePoint(5, 1), new PagePoint(5, 4)],
            Closed: true,
            new PathStyle("#000000", 0.2, "#cccccc"));

        var scene = new Scene(10, 10, [path], [], []);
        var svg = SvgWriter.Write(scene);
        var pdf = System.Text.Encoding.Latin1.GetString(PdfWriter.Write(scene));

        Assert.Contains("d=\"M1 1 L5 1 L5 4Z\" fill=\"#cccccc\" stroke", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("evenodd", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("B*", pdf, StringComparison.Ordinal);
    }
}
