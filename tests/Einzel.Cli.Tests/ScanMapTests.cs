using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Io;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>A scan of two parameters: how it is asked for, what it stores, and the map drawn from it.</summary>
public sealed class ScanMapTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-scan-map", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ProjectLayout Layout => new(_root);

    private string Study => Path.Combine(_root, "studies", "flight-ion-massToCharge-by-source-accelerationPotential-flightTime.json");

    private static readonly ScanRequest Flight = new("ion/massToCharge", 100, 400, "flightTime", 3)
    {
        Also = new SearchedParameter("source/accelerationPotential", 1000, 4000),
    };

    private string FreeFlight()
    {
        Assert.Equal(0, Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", "flight.json");
        Assert.Equal(0, Program.Main(["new", path, "--from-example", "free-flight"]));

        return path;
    }

    /// <summary>
    /// A flight time goes as the root of the mass over the voltage, at every pair; the study written gives the same map
    /// run by name, and a scan of one parameter is stored as it always was.
    /// </summary>
    [Fact]
    public void EveryPairIsRead()
    {
        var model = FreeFlight();
        var map = StudyCommand.Scan(model, Flight, Layout);

        Assert.Equal(9, map.Points.Count);
        Assert.Equal((9, null), (map.Succeeded, map.Steepest));
        Assert.Equal([100.0, 250.0, 400.0], map.Against!.Across.Select(v => Math.Round(v, 9)));
        Assert.Equal([1000.0, 2500.0, 4000.0], map.Against.Values);

        var constant = map.Points[0].FigureOfMerit!.Value / Math.Sqrt(100.0 / 1000.0);
        Assert.All(map.Points, p => Assert.Equal(constant * Math.Sqrt(p.Value / p.Against!.Value), p.FigureOfMerit!.Value, 1e-6));
        Assert.Equal([1000.0, 1000.0, 1000.0, 2500.0, 2500.0, 2500.0, 4000.0, 4000.0, 4000.0], map.Points.Select(p => p.Against!.Value));

        Assert.Equal(map.Points, StudyCommand.Scan(Study, Layout).Points);
        Assert.True(Assert.Single(VerifyCommand.Execute(_root).Results).Current);

        // Beside the scan of the first alone, which is another study.
        var one = StudyCommand.Scan(model, Flight with { Also = null }, Layout);
        Assert.Equal(2, PlotCommand.ScansOf(model, Layout).Count);
        Assert.DoesNotContain("\"against\":", CommandJson.Write(one), StringComparison.Ordinal);
        Assert.DoesNotContain("\"against\": {", File.ReadAllText(Path.Combine(_root, "studies", "flight-ion-massToCharge-flightTime.json")), StringComparison.Ordinal);
    }

    /// <summary>What does not describe a map of this model is refused, and nothing is written.</summary>
    [Theory]
    [InlineData("ion/massToCharge", 1, 4, 3, "/scan/against/parameter")]
    [InlineData("nothing", 1, 4, 3, "/scan/against/parameter")]
    [InlineData("source/accelerationPotential", 4, 4, 3, "/scan/against")]
    [InlineData("source/accelerationPotential", 1, 4, 317, "/scan/points")]
    public void WhatIsNotAMapIsRefused(string second, double from, double to, int points, string path)
    {
        var model = FreeFlight();
        var asked = Flight with { Points = points, Also = new SearchedParameter(second, from, to) };

        foreach (var dryRun in new[] { true, false })
        {
            var refused = Assert.Throws<EinzelException>(() => StudyCommand.Scan(model, asked, Layout, dryRun)).Error;
            Assert.StartsWith(path, refused.Path, StringComparison.Ordinal);
        }

        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "studies"), "*.json"));
    }

    /// <summary>A study file gives each parameter points of its own, and one that is not finished says what is missing.</summary>
    [Fact]
    public void AStudyGivesEachItsOwnPoints()
    {
        FreeFlight();

        void Write(string against) => File.WriteAllText(
            Study,
            $$"""
            { "schemaVersion": "0.1", "name": "map", "model": "../models/flight.json", "figureOfMerit": "flightTime",
              "scan": { "parameter": "ion/massToCharge", "from": 100, "to": 400, "unit": "Da", "points": 4, "against": { {{against}} } } }
            """);

        Write("""  "parameter": "source/accelerationPotential", "from": 100, "to": 10000, "unit": "V", "points": 3, "spacing": "logarithmic" """);
        var map = StudyCommand.Scan(Study, Layout);

        Assert.Equal([100.0, 1000.0, 10000.0], map.Against!.Values.Select(v => Math.Round(v, 6)));
        Assert.Equal((12, "V", "logarithmic"), (map.Points.Count, map.Against.Unit, map.Against.Spacing));

        // In the study's own unit, down each row as in the list of values.
        Write("""  "parameter": "source/accelerationPotential", "from": 1, "to": 4, "unit": "kV", "points": 2 """);
        Assert.Equal([1.0, 1.0, 1.0, 1.0, 4.0, 4.0, 4.0, 4.0], StudyCommand.Scan(Study, Layout).Points.Select(p => Math.Round(p.Against!.Value, 9)));
        Assert.Equal(8, EstimateCommand.ForStudy(Study, calibrate: false).Study!.Evaluations);
        Write("""  "parameter": "source/accelerationPotential", "from": 100, "to": 10000, "unit": "V", "points": 3, "spacing": "logarithmic" """);

        // Counted before it is run: every pair, and at each corner of the two ranges.
        var estimate = EstimateCommand.ForStudy(Study, calibrate: false);
        Assert.Contains("a scan of 4 by 3 points", CommandJson.Write(estimate).Replace("\\u0027", "'", StringComparison.Ordinal), StringComparison.Ordinal);

        foreach (var (written, path) in new[]
        {
            (""" "from": 1, "to": 4, "unit": "kV" """, "/scan/against/parameter"),
            (""" "parameter": "source/accelerationPotential", "from": 1, "to": 4 """, "/scan/against/unit"),
            (""" "parameter": "source/accelerationPotential", "from": 1, "to": 4, "unit": "kV", "spacing": "even" """, "/scan/against/spacing"),
            (""" "parameter": "ion/massToCharge", "from": 1, "to": 4, "unit": "Da" """, "/scan/against/parameter"),
        })
        {
            Write(written);
            Assert.Equal(path, Assert.Throws<EinzelException>(() => StudyCommand.Scan(Study, Layout, dryRun: true)).Error.Path);
        }
    }

    /// <summary>
    /// Each pair is a cell where its two values are, darker for a larger figure; one that gave nothing is crossed out and
    /// says why, and one not come to yet is neither.
    /// </summary>
    [Fact]
    public void EachPairIsACellOfItsOwn()
    {
        var scan = Made() with
        {
            Points =
            [
                At(1, 10, 5.0), At(2, 10, 7.0), At(3, 10, 9.0),
                At(1, 20, 6.0), At(2, 20, null), At(3, 20, 5.5),
                At(1, 40, 8.0), At(2, 40, 6.5),
            ],
        };

        var plot = PlotCommand.OfScan("made.scan.json", scan);
        Assert.Empty(plot.Series);
        Assert.Equal([5.0, 7.0, 9.0, 6.0, null, 5.5, 8.0, 6.5, null], plot.Map!.Values);
        Assert.StartsWith("flight time against ", plot.Title, StringComparison.Ordinal);
        Assert.Equal((2.0, 20.0, "lost on rod"), (plot.Gaps[0].X, plot.Gaps[0].Y, plot.Gaps[0].Why));
        Assert.Contains("least 5 us at width 1 mm, depth 10 V", plot.Notes);
        Assert.Contains("most 9 us at width 3 mm, depth 10 V", plot.Notes);

        var drawn = PlotDrawing.For(plot, 500, 300, 10);
        var cells = drawn.Shapes.Where(s => s.Layer == "data").ToList();
        Assert.Equal(7, cells.Count);

        // Half way to its neighbors, and by ratio up the axis that is spaced so.
        var (left, low) = drawn.At(1.5, Math.Sqrt(200.0));
        var (right, high) = drawn.At(2.5, Math.Sqrt(800.0));
        var above = drawn.At(1.0, 20.0);
        Assert.Contains(cells, c => Math.Abs(c.Points.Max(p => p.X) - left) < 1e-6 && Math.Abs(c.Points.Max(p => p.Y) - low) < 1e-6 && Math.Abs(c.Points.Min(p => p.Y) - high) < 1e-6);
        Assert.DoesNotContain(cells, c => c.Points.Min(p => p.X) >= left - 1e-6 && c.Points.Max(p => p.X) <= right + 1e-6 && Math.Abs(c.Points.Max(p => p.Y) - low) < 1e-6);

        static double Light(string hex) => Enumerable.Range(0, 3).Sum(i => int.Parse(hex.AsSpan(1 + (2 * i), 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        var byValue = cells.Zip([5.0, 7.0, 9.0, 6.0, 5.5, 8.0, 6.5]).OrderBy(c => c.Second).Select(c => Light(c.First.Fill!)).ToList();
        Assert.Equal(byValue.OrderDescending(), byValue);
        Assert.Equal(7, byValue.Distinct().Count());

        // Read from anywhere in the cell, in the cell's own words.
        Assert.Equal("1 mm, 20 V: 6 us", drawn.Nearest(above.X + 3.0, above.Y + 3.0)!.Text);
        var gap = drawn.At(2.0, 20.0);
        Assert.Equal("2 mm, 20 V: lost on rod", drawn.Nearest(gap.X, gap.Y)!.Text);
        var unread = drawn.At(3.0, 40.0);
        Assert.Null(drawn.Nearest(unread.X, unread.Y));

        // As far beyond the last value as half way to the one before it, by ratio up the axis spaced so.
        var (_, top) = drawn.At(1.0, 1600.0 / Math.Sqrt(800.0));
        Assert.Equal(top, cells.Min(c => c.Points.Min(p => p.Y)), 1e-6);
        var (outer, _) = drawn.At(3.5, 10.0);
        Assert.Equal(outer, cells.Max(c => c.Points.Max(p => p.X)), 1e-6);

        // The largest is the darkest where it is, at the end of the first row and not of the first column.
        var darkest = cells.MinBy(c => Light(c.Fill!))!;
        var most = drawn.At(3.0, 10.0);
        Assert.InRange(most.X, darkest.Points.Min(p => p.X), darkest.Points.Max(p => p.X));
        Assert.InRange(most.Y, darkest.Points.Min(p => p.Y), darkest.Points.Max(p => p.Y));

        // A cross for the pair that gave nothing and one in the legend, two strokes each.
        Assert.Equal(4, drawn.Shapes.Count(s => s.Layer == "gaps"));
        Assert.Equal(2, drawn.Shapes.Count(s => s.Layer == "gaps" && Math.Abs(s.Points.Average(p => p.X) - gap.X) < 1e-6 && Math.Abs(s.Points.Average(p => p.Y) - gap.Y) < 1e-6));

        // The key says what the color is of, beside the map and inside the drawing.
        Assert.Contains(drawn.Labels, l => l.Text == "flight time (us)" && l.Anchor == PlotAnchor.End);
        var key = drawn.Shapes.Where(s => s.Layer == "key").SelectMany(s => s.Points).ToList();
        Assert.True(key.Min(p => p.X) > drawn.Right && key.Max(p => p.X) < drawn.Width);
        Assert.All(cells, c => Assert.All(c.Points, p => Assert.InRange(p.X, drawn.Left - 1e-6, drawn.Right + 1e-6)));

        var table = PlotCommand.Table(plot);
        Assert.Contains("x,y,value\n1,10,5\n2,10,7\n3,10,9\n1,20,6\n2,20,\n", table, StringComparison.Ordinal);
    }

    /// <summary>Each pair that gave nothing says why for itself, where two in one column have different reasons.</summary>
    [Fact]
    public void EachGapSaysItsOwnReason()
    {
        var scan = Made() with { Points = [At(1, 10, 5.0), At(2, 10, null) with { Failure = "hit the lens" }, At(1, 20, 6.0), At(2, 20, null)] };
        var drawn = PlotDrawing.For(PlotCommand.OfScan("made.scan.json", scan), 500, 300, 10);
        var (low, high) = (drawn.At(2.0, 10.0), drawn.At(2.0, 20.0));

        Assert.EndsWith("hit the lens", drawn.Nearest(low.X, low.Y)!.Text, StringComparison.Ordinal);
        Assert.EndsWith("lost on rod", drawn.Nearest(high.X, high.Y)!.Text, StringComparison.Ordinal);
    }

    /// <summary>A study changed by hand to vary something else is not written over by asking for the one it was.</summary>
    [Fact]
    public void AStudyOfAnotherPairIsLeftAlone()
    {
        var model = FreeFlight();
        StudyCommand.Scan(model, Flight, Layout);

        var written = File.ReadAllText(Study);
        var changed = written.Replace("\"parameter\": \"source/accelerationPotential\"", "\"parameter\": \"source/position/y\"", StringComparison.Ordinal);
        Assert.NotEqual(written, changed);
        File.WriteAllText(Study, changed);

        Assert.Equal(ErrorCodes.IoRefused, Assert.Throws<EinzelException>(() => StudyCommand.Scan(model, Flight, Layout)).Error.Code);
        Assert.Equal(changed, File.ReadAllText(Study));
    }

    /// <summary>A map with nothing in it, and one whose every value is the same, are still drawn.</summary>
    [Fact]
    public void AMapOfNothingIsStillDrawn()
    {
        var nothing = PlotCommand.OfScan("made.scan.json", Made() with { Points = [At(1, 10, null), At(2, 10, null)] });
        var drawn = PlotDrawing.For(nothing, 500, 300, 10);

        Assert.DoesNotContain(drawn.Shapes, s => s.Layer is "data" or "key");
        Assert.All(drawn.Shapes.SelectMany(s => s.Points), p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
        Assert.DoesNotContain(nothing.Notes, n => n.StartsWith("least", StringComparison.Ordinal));

        var alike = PlotCommand.OfScan("made.scan.json", Made() with { Points = [At(1, 10, 3.0), At(2, 10, 3.0)] });
        Assert.DoesNotContain(alike.Notes, n => n.StartsWith("least", StringComparison.Ordinal));
        Assert.Equal(2, PlotDrawing.For(alike, 500, 300, 10).Shapes.Count(s => s.Layer == "data"));
    }

    /// <summary>The flags ask for the map the request does, and only one more parameter is taken.</summary>
    [Fact]
    public void TheFlagsDescribeTheMap()
    {
        var model = FreeFlight();
        string[] line = ["scan", model, "--parameter", "ion/massToCharge", "--from", "100", "--to", "400", "--figure", "flightTime", "--points", "3"];

        Assert.Equal(0, Program.Main([.. line, "--also", "source/accelerationPotential=1000:4000"]));

        var stored = Path.Combine(_root, "results", Path.GetFileNameWithoutExtension(Study) + ".scan.json");
        var plot = PlotCommand.Read(stored);
        Assert.Equal((3, 3, 9), (plot.Map!.X.Count, plot.Map.Y.Count, plot.Map.Values.Count(v => v is not null)));
        Assert.Equal(("m/z", "accelerating voltage"), (plot.X.Label, plot.Y.Label));

        Assert.NotEqual(0, Program.Main([.. line, "--also", "source/accelerationPotential=1000:4000", "--also", "source/position/y=0:1"]));
        Assert.NotEqual(0, Program.Main([.. line, "--also", "source/accelerationPotential=1"]));

        // A study says all of this for itself.
        Assert.NotEqual(0, Program.Main(["scan", Study, "--also", "source/accelerationPotential=1000:4000"]));

        var svg = Path.Combine(_root, "figures", "map.svg");
        Assert.Equal(0, Program.Main(["render", "plot", stored, "--out", svg]));
        Assert.Contains("accelerating voltage (", File.ReadAllText(svg), StringComparison.Ordinal);
    }

    private static ScanRow At(double x, double y, double? value) => new(x, value, value is null ? "lost on rod" : null) { Against = y };

    private static ScanOutcome Made() => new()
    {
        StudyPath = "made.json",
        ModelPath = "made.json",
        FigureOfMerit = new FigureOfMeritInfo("flightTime", "us", "a flight time", false),
        Parameter = "width",
        Unit = "mm",
        From = 1,
        To = 3,
        Spacing = "linear",
        Against = new ScanAgainst("depth", "V", 10, 40, "logarithmic", [10, 20, 40], [1, 2, 3]),
        Succeeded = 0,
        Points = [],
        Warnings = [],
        Artifacts = [],
    };

    /// <summary>A dry run refuses the study the run would, and a spacing written as nothing is the usual one.</summary>
    [Theory]
    [InlineData(""" "from": 1, "to": 4, "unit": "mm" """, "/scan/against/from")]
    [InlineData(""" "from": 1, "to": 4, "unit": "kV", "points": -1 """, "/scan/against")]
    [InlineData(""" "from": 1, "to": 4, "unit": "kV", "points": 2, "spacing": null """, null)]
    public void ADryRunRefusesWhatTheRunDoes(string against, string? path)
    {
        FreeFlight();
        File.WriteAllText(
            Study,
            $$"""
            { "schemaVersion": "0.1", "name": "map", "model": "../models/flight.json", "figureOfMerit": "flightTime",
              "scan": { "parameter": "ion/massToCharge", "from": 100, "to": 400, "unit": "Da", "points": 2,
                        "against": { "parameter": "source/accelerationPotential", {{against}} } } }
            """);

        foreach (var dryRun in new[] { true, false })
        {
            if (path is null)
            {
                Assert.Equal("linear", StudyCommand.Scan(Study, Layout, dryRun).Against!.Spacing);
                continue;
            }

            Assert.StartsWith(path, Assert.Throws<EinzelException>(() => StudyCommand.Scan(Study, Layout, dryRun)).Error.Path, StringComparison.Ordinal);
        }
    }

    /// <summary>A map on a narrow page keeps its height, and its key has numbers to read it by.</summary>
    [Fact]
    public void ANarrowMapIsStillAMap()
    {
        var plot = PlotCommand.OfScan("made.scan.json", Made() with { Points = [At(1, 10, 9.1), At(2, 10, 11.2), At(3, 10, 13.9), At(1, 20, 10.0), At(2, 20, 12.0), At(3, 20, 13.0)] });

        double Tall(double width)
        {
            var svg = Path.Combine(_root, "map.svg");
            Directory.CreateDirectory(_root);
            PlotCommand.Write(plot, Layout, svg, widthMm: width);
            var size = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(svg), "height=\"([0-9.]+)mm\"");
            Assert.True(size.Success);

            return double.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        // A page of the usual shape where that leaves room, and a taller one where the words take it.
        Assert.Equal(300 * 0.62, Tall(300), 0.1);
        Assert.True(Tall(50) > 50 * 0.62 + 5.0);

        var drawn = PlotDrawing.For(plot, 500, 300, 10);
        Assert.True(drawn.Labels.Count(l => l.X > drawn.Right && double.TryParse(l.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) >= 2);
    }
}
