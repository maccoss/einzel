using Einzel.Commands;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The cost of a mesh is a step function of the cell size, and nothing said so.
/// </summary>
/// <remarks>
/// <para>
/// Each axis rounds its own interval count up to a power of two, so a request landing just
/// over a power of two pays double on that axis — and the node count is the product of
/// three such roundings. On a 635 x 48 x 350 mm analyzer at a requested 1 mm that is
/// 1025 x 65 x 513 nodes at 0.62 x 0.75 x 0.68 mm: <b>34.2 M where the request implies
/// 10.7 M</b>, and asking for 1.5 mm instead costs <b>7.9x less</b>.
/// </para>
/// <para>
/// <b>Nothing there is wrong</b> — the mesh is finer than asked for on every axis and never
/// coarser, which is the documented behavior. What was missing is that somebody planning a
/// multi-day run had no way to know, from the estimate, that a 50 percent coarser request
/// costs an eighth. GRD-8 gates on cost; GRD-12 says a number states its provenance.
/// </para>
/// </remarks>
public sealed class MeshCliffTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-mesh-cliff", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>A long thin box at a cell size that lands just over a power of two.</summary>
    /// <remarks>
    /// Extents chosen so every axis rounds up: 635 / 1 mm is 635 intervals and rounds to
    /// 1024, 48 rounds to 64, 350 rounds to 512. That is the Astral analyzer's own aspect
    /// ratio, which is what made the effect worth reporting.
    /// </remarks>
    private string Model(double cellMm, double depthMm = 350.0)
    {
        Directory.CreateDirectory(_root);

        // The cell size is made filename-safe BEFORE the extension is appended - applying
        // the replace afterwards eats the dot in ".json" too and writes files that are not
        // recognizably models.
        var path = Path.Combine(_root, $"box-{cellMm:F2}-{depthMm:F2}".Replace('.', 'p') + ".json");
        var middle = Math.Min(10.0, depthMm / 2.0);

        var text = """
            {
              "schemaVersion": "0.7",
              "name": "long-thin-box",
              "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
              "source": {
                "position": { "value": [10, 0, MIDDLE], "unit": "mm" },
                "direction": { "value": [1, 0, 0] },
                "accelerationPotential": { "value": 4000, "unit": "V" }
              },
              "fields": [
                {
                  "type": "solved3d",
                  "solve3d": {
                    "minX": { "value": 0, "unit": "mm" },
                    "maxX": { "value": 635, "unit": "mm" },
                    "minY": { "value": -24, "unit": "mm" },
                    "maxY": { "value": 24, "unit": "mm" },
                    "minZ": { "value": 0, "unit": "mm" },
                    "maxZ": { "value": DEPTH, "unit": "mm" },
                    "cellSize": { "value": CELL, "unit": "mm" },
                    "electrodes": [
                      {
                        "name": "plate",
                        "shape": "box",
                        "minX": { "value": 0, "unit": "mm" },
                        "maxX": { "value": 20, "unit": "mm" },
                        "minY": { "value": -24, "unit": "mm" },
                        "maxY": { "value": -20, "unit": "mm" },
                        "minZ": { "value": 0, "unit": "mm" },
                        "maxZ": { "value": DEPTH, "unit": "mm" },
                        "potential": { "value": 1000, "unit": "V" }
                      }
                    ]
                  }
                }
              ],
              "detector": {
                "planePoint": { "value": [600, 0, MIDDLE], "unit": "mm" },
                "normal": { "value": [-1, 0, 0] }
              },
              "transport": {
                "maximumFlightTime": { "value": 100, "unit": "us" },
                "relativeTolerance": 1e-10
              }
            }
            """
            .Replace("CELL", cellMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("DEPTH", depthMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("MIDDLE", middle.ToString("R", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

        File.WriteAllText(path, text);

        return path;
    }

    /// <summary>The estimate reports the mesh it will build, not the one that was asked for.</summary>
    /// <remarks>
    /// The two differ by 1.6x on the longest axis here, and a reader planning against the
    /// requested figure would be planning against a mesh that is never built.
    /// </remarks>
    [Fact]
    public void TheAchievedSpacingIsReportedAndIsFinerThanRequested()
    {
        var estimate = EstimateCommand.Execute(Model(1.0), calibrate: false);
        var element = estimate.Elements[0];

        output.WriteLine($"requested   {element.RequestedCell * 1e3:F3} mm");
        output.WriteLine($"achieved    {string.Join(" x ", element.Spacing.Select(m => $"{m * 1e3:F3}"))} mm");
        output.WriteLine($"nodes       {string.Join(" x ", element.Nodes)} = {element.NodeCount / 1e6:F1} M");

        Assert.Equal(3, element.Spacing.Count);

        // Never coarser than asked, on any axis — that is the guarantee the rounding buys.
        Assert.All(element.Spacing, s => Assert.True(s <= element.RequestedCell * (1.0 + 1e-9)));

        // And here, materially finer, which is the thing worth saying out loud.
        Assert.True(
            element.Spacing.Min() < 0.7 * element.RequestedCell,
            "this geometry was chosen so every axis rounds up; if it no longer does, the "
            + "test has stopped exercising the case it was written for");

        Assert.Contains("rounds its interval count up to a power of two", estimate.Basis, StringComparison.Ordinal);
    }

    /// <summary>The suggested coarser request is real, not a rule of thumb.</summary>
    /// <remarks>
    /// <para>
    /// <b>This is the assertion that has teeth.</b> A first version suggested twice the
    /// finest spacing — 1.24 mm against a 1 mm request — which lands exactly on the power-of-two
    /// boundary and rounds the wrong side of it, producing the <i>identical</i> mesh. The
    /// suggestion was a no-op and looked authoritative.
    /// </para>
    /// <para>
    /// So what is asserted is the claim itself: take the estimate's own suggested cell size,
    /// ask for it, and check the node count really falls by about the factor it promised.
    /// </para>
    /// <para>
    /// <b>The thin box is the case the estimate's own copy of the rounding rule got wrong.</b>
    /// One millimeter deep at a 0.9 mm cell, the depth is two intervals, and at the suggested
    /// size it wants less than one - which that copy counted as one interval, two nodes, where
    /// the grid never builds fewer than two intervals, three nodes. It promised 5.9x and the
    /// grid delivered 3.9x.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(1.0, 350.0)]
    [InlineData(0.9, 1.0)]
    public void TheSuggestedCellSizeActuallyCostsWhatItSays(double cellMm, double depthMm)
    {
        var estimate = EstimateCommand.Execute(Model(cellMm, depthMm), calibrate: false);

        var basis = estimate.Basis;
        var marker = "asking for ";

        Assert.Contains(marker, basis, StringComparison.Ordinal);

        var after = basis[(basis.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
        var suggested = double.Parse(
            after.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);

        var promised = after[(after.IndexOf("which is ", StringComparison.Ordinal) + 9)..];
        var factor = double.Parse(
            promised.Split('x')[0], System.Globalization.CultureInfo.InvariantCulture);

        var coarser = EstimateCommand.Execute(Model(suggested, depthMm), calibrate: false);

        var actual = (double)estimate.Elements[0].NodeCount / coarser.Elements[0].NodeCount;

        output.WriteLine($"suggested   {suggested:F3} mm");
        output.WriteLine($"promised    {factor:F1}x less");
        output.WriteLine($"delivered   {actual:F1}x less  "
            + $"({estimate.Elements[0].NodeCount / 1e6:F1} M -> {coarser.Elements[0].NodeCount / 1e6:F1} M)");

        Assert.True(
            actual > 1.5,
            $"the estimate suggested {suggested:F3} mm as a cheaper request and it delivered "
            + $"{actual:F2}x. A candidate sitting exactly on the power-of-two boundary rounds "
            + "the wrong side of it and produces the identical mesh");

        // And the promise matches what it delivers, to the digit it was printed with.
        Assert.Equal(factor, actual, 1);
    }

    /// <summary>The same promise for a cross-section, whose mesh has a rule of its own.</summary>
    /// <remarks>
    /// <para>
    /// <b>An axis at its minimum.</b> A plane axis never takes fewer than four intervals. On a
    /// 100 by 1 mm box at 0.26 mm the mesh is 513 by 5, its short axis at four because it must
    /// be. The estimate worked out "what if" with its own copy of the rounding rule, which
    /// allowed one interval, so it counted the short axis as halving too: it promised 3.3x for a
    /// request that delivers 2.0x.
    /// </para>
    /// <para>
    /// <b>A boundary that three figures round below.</b> On a 100.1 mm box the long axis halves
    /// at 0.391016 mm, which prints as 0.391 - and 0.391 is below the boundary, so asking for
    /// the size suggested gave the identical mesh under a promise of 2.0x. A volume has the same
    /// case, checked beside it.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(0.26, 100.0, 1.0)]
    [InlineData(0.26, 100.1, 1.0)]
    [InlineData(0.26, 100.1, 40.0)]
    public void ACrossSectionsSuggestionCostsWhatItSays(double cellMm, double lengthMm, double heightMm)
    {
        var estimate = EstimateCommand.Execute(PlaneModel(cellMm, lengthMm, heightMm), calibrate: false);

        Delivered(estimate, suggested => PlaneModel(suggested, lengthMm, heightMm));

        // Two axes, so two roundings; the note said three of a plane too.
        Assert.Contains("the product of two such roundings", estimate.Basis, StringComparison.Ordinal);
    }

    /// <summary>Four hundred boxes, flat and deep, sized in round and in awkward millimeters.</summary>
    [Fact]
    public void EverySuggestionOverManyBoxesCostsWhatItSays()
    {
        var random = new Random(20261220);
        var suggestions = 0;

        for (var box = 0; box < 400; box++)
        {
            // Half the sizes are whole millimeters, whose boundaries often print exactly.
            double Size(double least, double most) =>
                Math.Round(least + ((most - least) * random.NextDouble()), box % 2 == 0 ? 0 : 3);

            var length = Size(95, 400);
            var height = Size(1, 90);
            var flat = box % 4 < 2;

            // A volume is 635 mm long, so at under a millimeter it can be past what may be solved.
            var cell = Math.Round((flat ? 0.3 : 1.0) + (2.0 * random.NextDouble()), 2);
            Func<double, string> at = flat
                ? size => PlaneModel(size, length, height)
                : size => Model(size, height + 1.0);

            var estimate = EstimateCommand.Execute(at(cell), calibrate: false);

            if (!estimate.Basis.Contains("asking for ", StringComparison.Ordinal))
            {
                continue;
            }

            suggestions++;
            Delivered(estimate, at, say: false);
        }

        output.WriteLine($"{suggestions} suggestions of 400 boxes");

        Assert.True(suggestions > 200, $"only {suggestions} boxes were offered a coarser mesh");
    }

    /// <summary>A volume whose halving point three figures round below.</summary>
    /// <remarks>
    /// 384.3 mm halves at 1.501172 mm, which prints as 1.5 and is below it: the estimate promised
    /// 7.9x and the size it named delivered 3.9x, the depth having stayed where it was.
    /// </remarks>
    [Fact]
    public void AVolumesSuggestionIsNotRoundedBelowItsBoundary()
    {
        var estimate = EstimateCommand.Execute(Model(1.0, 384.3), calibrate: false);

        Assert.Contains("the product of three such roundings", estimate.Basis, StringComparison.Ordinal);

        Delivered(estimate, suggested => Model(suggested, 384.3));
    }

    /// <summary>A halving point that is a round number, on a box that does not start at zero.</summary>
    /// <remarks>
    /// <para>
    /// <b>One rounding decides whether the axis halves there.</b> 139 mm less 91 is a rounding
    /// more than 48, so 1.5 mm does not halve it and 1.51 does: the estimate offered 1.5 mm for
    /// 1.98x, where 1.51 gives 3.91x.
    /// </para>
    /// <para>
    /// <b>And the size asked about has to be the one typed.</b> 2.25 mm is 2.25 times a
    /// thousandth in a document, and the estimate asked about 2.25 divided by a thousand, a
    /// rounding away: it promised 1.97x for a size that gives 3.88x.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(1.3, 91.0, 48.0, -4.0, 88.0, 1.51)]
    [InlineData(1.3, 97.0, 72.0, -10.0, 48.0, 2.25)]
    public void ARoundHalvingPointIsOfferedAndKept(
        double cellMm, double leftMm, double lengthMm, double bottomMm, double heightMm, double offeredMm)
    {
        string At(double size) => PlaneModel(size, lengthMm, heightMm, leftMm, bottomMm);

        var estimate = EstimateCommand.Execute(At(cellMm), calibrate: false);

        Delivered(estimate, At);
        NothingCheaperIsMissed(estimate, At);

        // The finest size that does it: 2.26 mm would keep its promise too, and is coarser than
        // it need be, which is what asking about a size a rounding from the typed one offers.
        Assert.Equal(offeredMm, Suggested(estimate.Basis));
    }

    /// <summary>Four hundred cross-sections of whole millimeters, anywhere along both axes.</summary>
    [Fact]
    public void NoSavingIsMissedWhereverTheBoxStands()
    {
        var random = new Random(48);
        double[] cells = [0.3, 0.5, 0.6, 0.7, 1.0, 1.1, 1.3];
        var suggestions = 0;

        for (var box = 0; box < 400; box++)
        {
            double left = random.Next(-100, 200), length = 8 * random.Next(5, 40);
            double bottom = random.Next(-60, 60), height = 4 * random.Next(1, 30);
            string At(double size) => PlaneModel(size, length, height, left, bottom);

            var estimate = EstimateCommand.Execute(At(cells[box % cells.Length]), calibrate: false);

            if (!estimate.Basis.Contains("The mesh is ", StringComparison.Ordinal))
            {
                continue;
            }

            NothingCheaperIsMissed(estimate, At);

            if (estimate.Basis.Contains("asking for ", StringComparison.Ordinal))
            {
                suggestions++;
                Delivered(estimate, At, say: false);
            }
        }

        output.WriteLine($"{suggestions} suggestions of 400 boxes");

        Assert.True(suggestions > 200, $"only {suggestions} boxes were offered a coarser mesh");
    }

    /// <summary>
    /// Compares the saving offered with asking for a hair more than each axis's halving point.
    /// </summary>
    private static void NothingCheaperIsMissed(EstimateOutcome estimate, Func<double, string> at)
    {
        var element = estimate.Elements[0];
        var fewest = element.Spacing.Min(spacing =>
            EstimateCommand.Execute(at(2e3 * spacing * (1.0 + 1e-6)), calibrate: false).Elements[0].NodeCount);

        if (fewest >= element.NodeCount)
        {
            return;
        }

        Assert.Contains("asking for ", estimate.Basis, StringComparison.Ordinal);

        var offered = EstimateCommand.Execute(at(Suggested(estimate.Basis)), calibrate: false).Elements[0].NodeCount;

        Assert.True(
            offered <= fewest,
            $"{string.Join(" x ", element.Nodes)} was offered {Suggested(estimate.Basis)} mm for {offered} nodes, "
            + $"where a hair past a halving point gives {fewest}");
    }

    /// <summary>The cell size an estimate suggests, in millimeters, as it is printed.</summary>
    private static double Suggested(string basis)
    {
        const string marker = "asking for ";

        return double.Parse(
            basis[(basis.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..].Split(' ')[0],
            System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Asks for the size an estimate suggests and checks the saving it promised.</summary>
    private void Delivered(EstimateOutcome estimate, Func<double, string> at, bool say = true)
    {
        var basis = estimate.Basis;
        var marker = "asking for ";

        Assert.Contains(marker, basis, StringComparison.Ordinal);

        var after = basis[(basis.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
        var suggested = Suggested(basis);
        var promised = double.Parse(
            after[(after.IndexOf("which is ", StringComparison.Ordinal) + 9)..].Split('x')[0],
            System.Globalization.CultureInfo.InvariantCulture);

        var coarser = EstimateCommand.Execute(at(suggested), calibrate: false).Elements[0];
        var actual = (double)estimate.Elements[0].NodeCount / coarser.NodeCount;

        var said =
            $"{string.Join(" x ", estimate.Elements[0].Nodes)} -> {string.Join(" x ", coarser.Nodes)} "
            + $"at {suggested} mm: promised {promised:F1}x, delivered {actual:F2}x";

        if (say)
        {
            output.WriteLine(said);
        }

        // Printed to one decimal, so within half of one.
        Assert.True(Math.Abs(promised - actual) < 0.051, said);
    }

    /// <summary>A cross-section of a given length and height, with one thin plate in it.</summary>
    private string PlaneModel(
        double cellMm, double lengthMm, double heightMm, double leftMm = 0.0, double bottomMm = 0.0)
    {
        Directory.CreateDirectory(_root);

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var path = Path.Combine(
            _root,
            string.Create(invariant, $"plane-{cellMm:R}-{lengthMm:R}-{heightMm:R}-{leftMm:R}-{bottomMm:R}").Replace('.', 'p') + ".json");

        var text = """
            {
              "schemaVersion": "0.33",
              "name": "long-thin-plane",
              "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
              "source": {
                "position": { "value": [SOURCE, MIDDLE, 0], "unit": "mm" },
                "direction": { "value": [1, 0, 0] },
                "accelerationPotential": { "value": 4000, "unit": "V" }
              },
              "fields": [
                {
                  "type": "solved2d",
                  "solve": {
                    "minX": { "value": LEFT, "unit": "mm" },
                    "maxX": { "value": RIGHT, "unit": "mm" },
                    "minY": { "value": BOTTOM, "unit": "mm" },
                    "maxY": { "value": TOP, "unit": "mm" },
                    "cellSize": { "value": CELL, "unit": "mm" },
                    "electrodes": [
                      {
                        "name": "plate",
                        "shape": "rectangle",
                        "minX": { "value": LEFT, "unit": "mm" },
                        "maxX": { "value": PLATEEND, "unit": "mm" },
                        "minY": { "value": BOTTOM, "unit": "mm" },
                        "maxY": { "value": PLATETOP, "unit": "mm" },
                        "potential": { "value": 100, "unit": "V" }
                      }
                    ]
                  }
                }
              ],
              "detector": {
                "planePoint": { "value": [DETECTOR, MIDDLE, 0], "unit": "mm" },
                "normal": { "value": [-1, 0, 0] }
              },
              "transport": {
                "maximumFlightTime": { "value": 100, "unit": "us" },
                "relativeTolerance": 1e-10
              }
            }
            """
            .Replace("CELL", cellMm.ToString("R", invariant), StringComparison.Ordinal)
            .Replace("LEFT", leftMm.ToString("R", invariant), StringComparison.Ordinal)
            .Replace("RIGHT", (leftMm + lengthMm).ToString("R", invariant), StringComparison.Ordinal)
            .Replace("BOTTOM", bottomMm.ToString("R", invariant), StringComparison.Ordinal)
            .Replace("PLATETOP", (bottomMm + 0.1).ToString("R", invariant), StringComparison.Ordinal)
            .Replace("TOP", (bottomMm + heightMm).ToString("R", invariant), StringComparison.Ordinal)
            .Replace("PLATEEND", (leftMm + 10.0).ToString("R", invariant), StringComparison.Ordinal)
            .Replace("SOURCE", (leftMm + 20.0).ToString("R", invariant), StringComparison.Ordinal)
            .Replace("MIDDLE", (bottomMm + 0.5).ToString("R", invariant), StringComparison.Ordinal)
            .Replace("DETECTOR", (leftMm + lengthMm - 10.0).ToString("R", invariant), StringComparison.Ordinal);

        File.WriteAllText(path, text);

        return path;
    }
}
