using System.Text.Json;
using System.Text.Json.Nodes;

namespace Einzel.Cli.Tests;

/// <summary>
/// <c>"imageCharges": true</c> through the command line: that it changes the flight, that the
/// run says what it solved, and that it is refused by name where it cannot act.
/// </summary>
/// <remarks>
/// <para>
/// The closed forms are in <c>Einzel.Transport.Tests.ImageChargeTests</c>. What is asked here
/// is what a document meets: a switch that runs different code and produces the same number
/// is not a feature, so the control is the same model with the switch off, and the packet
/// must end nearer the plate with it on; and a model that asks for the electrodes' share of
/// its self-field and cannot have it must be told so, at the key it wrote.
/// </para>
/// </remarks>
public sealed class SpaceChargeImageChargeTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-image-charges", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// A packet flown a millimeter above a grounded plate ends nearer the plate with its
    /// images than without, and the run says how many times the image potential was solved.
    /// </summary>
    /// <remarks>
    /// 400 charges a millimeter from a plane are pulled toward it by their image at
    /// Q / (16 pi eps0 d^2), 0.14 V/m, which over the 16 microseconds of this flight is about
    /// three and a half micrometers; the pairwise sum alone has no direction to prefer. So the
    /// mean height of the packet at the detector is lower with the images on, by micrometers
    /// and not by millimeters.
    /// </remarks>
    [Fact]
    public void WithItsImagesAPacketBesideAPlateEndsNearerThePlate()
    {
        var project = Project();
        var on = Write(project, "on", Model());
        var off = Write(project, "off", Model(node => node["transport"]!["imageCharges"] = false));
        var absent = Write(project, "absent", Model(node => node["transport"]!.AsObject().Remove("imageCharges")));

        var (onExit, onOut, onErr) = Run("run", on, "--json");
        var (offExit, offOut, offErr) = Run("run", off, "--json");
        var (absentExit, absentOut, _) = Run("run", absent, "--json");

        Assert.True(onExit == 0, onErr);
        Assert.True(offExit == 0, offErr);
        Assert.Equal(0, absentExit);

        var withImages = MeanHeightMm(onOut);
        var without = MeanHeightMm(offOut);

        // The plate is below the packet, so nearer is lower.
        Assert.InRange(without - withImages, 1e-3, 1e-2);

        // Said on the run, with the count of solves and the mesh.
        Assert.Contains("spacecharge.image-charges", onOut, StringComparison.Ordinal);
        Assert.Matches(@"the image potential was solved [1-9][0-9]* time\(s\)", onOut);
        Assert.Contains("17 x 17 x 17 mesh", onOut, StringComparison.Ordinal);
        Assert.DoesNotContain("spacecharge.solve-unconverged", onOut, StringComparison.Ordinal);

        // And not where it was not asked for: false is absent, to every digit of every ion.
        Assert.DoesNotContain("spacecharge.image-charges", offOut, StringComparison.Ordinal);
        Assert.Equal(Events(absentOut), Events(offOut));
    }

    /// <summary>
    /// An image solve that leaves a node outside the range of its boundary values is carried
    /// to the run as a validity violation, counted against the image solves.
    /// </summary>
    /// <remarks>
    /// A correct solve cannot be made to do that from a document, so the solver's own test hook
    /// moves one corner node of each image solve after its last cycle. What is asserted is the
    /// image-charge count, which only <c>ImageChargeField</c> writes; the clean run is the control.
    /// </remarks>
    [Fact]
    public void AnImageSolveOutsideItsBoundaryRangeIsAViolationOnTheRun()
    {
        var project = Project();
        var path = Write(project, "disturbed", Model());

        var (cleanExit, clean, cleanErr) = Run("run", path, "--json");

        Assert.True(cleanExit == 0, cleanErr);
        Assert.DoesNotContain("image-charge solve(s) left a node", clean, StringComparison.Ordinal);

        string disturbed;

        // Only a solve with something nonzero in it: the applied field here is every conductor
        // at ground and solves to exactly zero everywhere, and a disturbed applied field is
        // refused outright, before any packet is flown. The image potential is never zero.
        Einzel.Fields.Solved.MaximumPrinciple.DisturbForTest.Value = values =>
        {
            foreach (var value in values)
            {
                if (value != 0.0)
                {
                    values[^2] = 10.0;
                    return;
                }
            }
        };

        try
        {
            disturbed = Run("run", path, "--json").Stdout;
        }
        finally
        {
            Einzel.Fields.Solved.MaximumPrinciple.DisturbForTest.Value = null;
        }

        Assert.Matches(@"[1-9][0-9]* of [1-9][0-9]* image-charge solve\(s\) left a node outside", disturbed);
    }

    /// <summary>
    /// Refused by name, at the key, wherever it cannot act.
    /// </summary>
    [Theory]
    [InlineData("none", "whose ions push on one another")]
    [InlineData("cross-section", "is a solved2d element")]
    [InlineData("no-volume", "this model has none")]
    [InlineData("two-volumes", "this model has 2")]
    [InlineData("reflected", "one half of a reflection")]
    public void WhereItCannotActItIsRefusedAtItsKey(string what, string says)
    {
        var project = Project();

        var path = Write(project, what, Model(node =>
        {
            var fields = node["fields"]!.AsArray();

            switch (what)
            {
                case "none":
                    node["transport"]!["spaceCharge"] = "none";
                    break;

                case "cross-section":
                    fields.Add(JsonNode.Parse(CrossSection));
                    break;

                case "no-volume":
                    fields.Clear();
                    fields.Add(JsonNode.Parse("""{ "type": "fieldFree" }"""));
                    break;

                case "two-volumes":
                    fields.Add(fields[0]!.DeepClone());
                    fields[1]!["solve3d"]!["electrodes"]![0]!["name"] = "second";
                    break;

                default:
                    fields[0]!["solve3d"]!["reflectAboutX"] = JsonNode.Parse("""{ "value": 16.0, "unit": "mm" }""");
                    break;
            }
        }));

        var (exit, stdout, _) = Run("validate", path, "--json");

        Assert.Equal(1, exit);

        using var document = JsonDocument.Parse(stdout);

        var error = Assert.Single(
            document.RootElement.GetProperty("errors").EnumerateArray(),
            e => e.GetProperty("path").GetString() == "/transport/imageCharges");

        Assert.Contains(says, error.GetProperty("constraint").GetString(), StringComparison.Ordinal);

        // And the run refuses as the validation does, before anything is solved.
        Assert.Equal(1, Run("run", path).ExitCode);
    }

    /// <summary>The same model validates with the switch on, with either particle method.</summary>
    [Theory]
    [InlineData("direct")]
    [InlineData("pic")]
    public void WithAParticleMethodAndOneVolumeItValidates(string method)
    {
        var project = Project();
        var path = Write(project, method, Model(node => node["transport"]!["spaceCharge"] = method));

        var (exit, stdout, stderr) = Run("validate", path, "--json");

        Assert.True(exit == 0, stdout + stderr);
    }

    /// <summary>
    /// The estimate names the image solves, bills them, and says the count is an estimate.
    /// </summary>
    [Fact]
    public void TheEstimateBillsTheImageSolvesAndSaysTheCountIsAnEstimate()
    {
        var project = Project();
        var on = Write(project, "on", Model());
        var off = Write(project, "off", Model(node => node["transport"]!["imageCharges"] = false));

        var (_, onOut, _) = Run("estimate", on, "--json", "--no-calibrate");
        var (_, offOut, _) = Run("estimate", off, "--json", "--no-calibrate");

        using var with = JsonDocument.Parse(onOut);
        using var without = JsonDocument.Parse(offOut);

        var basis = with.RootElement.GetProperty("basis").GetString()!;

        Assert.Contains("IMAGE CHARGES", basis, StringComparison.Ordinal);
        Assert.Contains("AN ESTIMATE OF HOW OFTEN, NOT A COUNT", basis, StringComparison.Ordinal);
        Assert.Contains("4,913 nodes", basis, StringComparison.Ordinal);

        // The source is a millimeter from the plate and 10.0 mm from the detector's point along
        // x and 4.6 mm below it: a tenth of a millimeter a solve over that line.
        var line = Math.Sqrt((10.0 * 10.0) + (4.6 * 4.6));

        Assert.Contains(
            FormattableString.Invariant($"{Math.Ceiling(line / 0.1):N0} solve(s)"), basis, StringComparison.Ordinal);

        Assert.DoesNotContain(
            "IMAGE CHARGES", without.RootElement.GetProperty("basis").GetString()!, StringComparison.Ordinal);

        var billed = with.RootElement.GetProperty("selfFieldSeconds").GetDouble()
            - without.RootElement.GetProperty("selfFieldSeconds").GetDouble();

        Assert.True(billed > 0.0, "the image solves were billed nothing");

        Assert.Equal(
            billed,
            with.RootElement.GetProperty("seconds").GetDouble() - without.RootElement.GetProperty("seconds").GetDouble(),
            9);
    }

    private const string CrossSection = """
        {
          "type": "solved2d",
          "solve": {
            "minX": { "value": 20, "unit": "mm" }, "maxX": { "value": 28, "unit": "mm" },
            "minY": { "value": -4, "unit": "mm" }, "maxY": { "value": 4, "unit": "mm" },
            "cellSize": { "value": 1.0, "unit": "mm" },
            "electrodes": [
              { "name": "bar", "shape": "rectangle",
                "minX": { "value": 23, "unit": "mm" }, "maxX": { "value": 25, "unit": "mm" },
                "minY": { "value": 2, "unit": "mm" }, "maxY": { "value": 3, "unit": "mm" },
                "potential": { "value": 0, "unit": "V" } }
            ]
          }
        }
        """;

    /// <summary>
    /// Eight macroparticles for 400 ions, flown 10 mm along a grounded plate a millimeter below
    /// them, in a 16 mm grounded box at a 1 mm cell.
    /// </summary>
    private static string Model(Action<JsonNode>? change = null)
    {
        var node = JsonNode.Parse("""
        {
          "schemaVersion": "0.32",
          "name": "beside-a-plate",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [2.0, 0.0, -4.6], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 1.0, "unit": "V" },
            "cloud": {
              "ions": 8,
              "population": 400,
              "seed": 7,
              "transverseSpread": { "value": 0.1, "unit": "mm" },
              "longitudinalSpread": { "value": 0.1, "unit": "mm" }
            }
          },
          "fields": [
            {
              "type": "solved3d",
              "solve3d": {
                "minX": { "value": 0.0, "unit": "mm" }, "maxX": { "value": 16.0, "unit": "mm" },
                "minY": { "value": -8.0, "unit": "mm" }, "maxY": { "value": 8.0, "unit": "mm" },
                "minZ": { "value": -8.0, "unit": "mm" }, "maxZ": { "value": 8.0, "unit": "mm" },
                "cellSize": { "value": 1.0, "unit": "mm" },
                "electrodes": [
                  {
                    "name": "plate", "shape": "box",
                    "minX": { "value": -1.0, "unit": "mm" }, "maxX": { "value": 17.0, "unit": "mm" },
                    "minY": { "value": -9.0, "unit": "mm" }, "maxY": { "value": 9.0, "unit": "mm" },
                    "minZ": { "value": -9.0, "unit": "mm" }, "maxZ": { "value": -5.6, "unit": "mm" },
                    "potential": { "value": 0.0, "unit": "V" }
                  }
                ]
              }
            }
          ],
          "detector": {
            "planePoint": { "value": [12.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-8,
            "maximumFlightTime": { "value": 500.0, "unit": "us" },
            "spaceCharge": "direct",
            "imageCharges": true
          }
        }
        """)!;

        change?.Invoke(node);

        return node.ToJsonString();
    }

    private static double MeanHeightMm(string stdout)
    {
        using var document = JsonDocument.Parse(stdout);

        var events = document.RootElement.GetProperty("ensemble").GetProperty("events");

        Assert.Equal(8, events.GetArrayLength());
        Assert.All(events.EnumerateArray(), e => Assert.Equal("StopConditionMet", e.GetProperty("outcome").GetString()));

        return events.EnumerateArray().Average(e => e.GetProperty("zMm").GetDouble());
    }

    private static string Events(string stdout)
    {
        using var document = JsonDocument.Parse(stdout);

        return document.RootElement.GetProperty("ensemble").GetProperty("events").GetRawText();
    }

    private static string Write(string project, string name, string model)
    {
        var path = Path.Combine(project, "models", name + ".json");

        File.WriteAllText(path, model);

        return path;
    }

    private string Project()
    {
        var root = Path.Combine(_root, Guid.NewGuid().ToString("N"));

        Assert.Equal(0, Run("init", root).ExitCode);

        return root;
    }

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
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
