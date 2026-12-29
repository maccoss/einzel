using System.Globalization;
using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A plot is of what was stored: counted again here from the stored document, by other means.
/// </summary>
public sealed class PlotTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-plots", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ProjectLayout Layout => new(_root);

    private string Model(string example, params (string From, string To)[] edits)
    {
        if (!Directory.Exists(Path.Combine(_root, "models")))
        {
            Assert.Equal(0, Program.Main(["init", _root]));
        }

        var path = Path.Combine(_root, "models", example + ".json");
        Assert.Equal(0, Program.Main(["new", path, "--from-example", example]));

        var text = File.ReadAllText(path);

        foreach (var (from, to) in edits)
        {
            Assert.Contains(from, text, StringComparison.Ordinal);
            text = text.Replace(from, to, StringComparison.Ordinal);
        }

        File.WriteAllText(path, text);

        return path;
    }

    private string Run(string model)
    {
        Assert.Equal(0, Program.Main(["run", model, "--project", _root]));

        return PlotCommand.ResultOf(model, Layout);
    }

    /// <summary>Every ion the slit let through is in one bin, and it is the bin its time is in.</summary>
    [Fact]
    public void AHistogramCountsTheArrivalsTheRunCounted()
    {
        // As shipped every ion of this beam arrives at one instant, which any binning gets right.
        var model = Model("slit-transmission");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;
        document["source"]!["cloud"]!["longitudinalSpread"] = new System.Text.Json.Nodes.JsonObject { ["value"] = 1.0, ["unit"] = "mm" };
        File.WriteAllText(model, document.ToJsonString());

        var stored = Run(model);
        var ensemble = JsonDocument.Parse(File.ReadAllText(stored)).RootElement.GetProperty("ensemble");

        var times = ensemble.GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("outcome").GetString() == "StopConditionMet")
            .Select(e => e.GetProperty("timeUs").GetDouble())
            .ToList();

        var arrived = ensemble.GetProperty("arrived").GetInt32();
        Assert.Equal(arrived, times.Count);

        // A prime number of bins, so no edge falls on a round time.
        var plot = PlotCommand.Read(stored, PlotCommand.Arrivals, bins: 37);
        var bars = Assert.Single(plot.Series);

        Assert.Equal(PlotMark.Bars, bars.Mark);
        Assert.Equal(38, bars.X.Count);
        Assert.Equal(arrived, bars.Y.Sum());
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{arrived} of 2000 ions"), plot.Notes[0], StringComparison.Ordinal);

        // The axis' own times, put back into microseconds through what its label says.
        var edges = bars.X.Select(x => InMicroseconds(plot.X, x)).ToList();

        Assert.Equal(times.Min(), edges[0], 1e-9 * times.Min());
        Assert.Equal(times.Max(), edges[^1], 1e-9 * times.Max());

        // The control: there is a peak here, and not one full bin.
        Assert.True(bars.Y.Count(y => y > 0) > 20);

        for (var b = 0; b < 37; b++)
        {
            var slack = 1e-9 * edges[b];
            var surely = times.Count(t => t > edges[b] + slack && t < edges[b + 1] - slack);
            var perhaps = times.Count(t => t >= edges[b] - slack && t <= edges[b + 1] + slack);

            Assert.InRange(bars.Y[b]!.Value, surely, perhaps);
        }

        output.WriteLine($"{plot.X.Text}: {bars.X[0]} to {bars.X[^1]}, {arrived} ions");
    }

    private static double InMicroseconds(PlotAxis axis, double value)
    {
        var after = axis.Label.IndexOf("after ", StringComparison.Ordinal);

        var from = after < 0
            ? 0.0
            : double.Parse(axis.Label[(after + 6)..].Split(' ')[0], CultureInfo.InvariantCulture);

        return from + (value * axis.Unit switch { "ms" => 1e3, "us" => 1.0, "ns" => 1e-3, "ps" => 1e-6, _ => double.NaN });
    }

    /// <summary>An axis of a narrow packet counts from a time close before it, and says which.</summary>
    /// <remarks>
    /// Two percent of the flight time or less on an axis of microseconds is a row of ticks that
    /// all begin with the same figures.
    /// </remarks>
    [Fact]
    public void ANarrowPacketsAxisCountsFromATimeJustBeforeIt()
    {
        var stored = Run(Model("slit-transmission"));
        var text = File.ReadAllText(stored);
        var parsed = System.Text.Json.Nodes.JsonNode.Parse(text)!;

        // The same arrivals a nanosecond apart at eight microseconds.
        var place = 0;

        foreach (var ion in parsed["ensemble"]!["events"]!.AsArray())
        {
            ion!["timeUs"] = 8.394 + (1e-3 * place++ / 2000.0);
        }

        File.WriteAllText(stored, parsed.ToJsonString());

        var plot = PlotCommand.Read(stored);
        output.WriteLine(plot.X.Text);

        Assert.StartsWith("arrival time after 8.39", plot.X.Label, StringComparison.Ordinal);
        Assert.True(plot.X.Unit is "ns" or "ps", plot.X.Text);
        Assert.InRange(InMicroseconds(plot.X, plot.Series[0].X[0]), 8.394 - 1e-6, 8.394 + 2e-5);
        Assert.InRange(plot.Series[0].X[0], 0.0, 1001.0);
    }

    /// <summary>Ions counted on an electrode are a series of their own, and one that is not counted is in none.</summary>
    [Fact]
    public void EachCountedSurfaceIsItsOwnSeries()
    {
        var model = Model("slit-transmission");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;

        document["schemaVersion"] = "0.34";
        document["detector"]!["collectors"] = new System.Text.Json.Nodes.JsonArray("slitUpper");
        File.WriteAllText(model, document.ToJsonString());

        var stored = Run(model);
        var ensemble = JsonDocument.Parse(File.ReadAllText(stored)).RootElement.GetProperty("ensemble");
        var plot = PlotCommand.Read(stored, PlotCommand.Arrivals);

        foreach (var series in plot.Series)
        {
            output.WriteLine($"{series.Name}: {series.Y.Sum()}");
        }

        Assert.Equal(["slitUpper", "the detector plane"], plot.Series.Select(s => s.Name).Order());

        foreach (var at in ensemble.GetProperty("arrivedAt").EnumerateArray())
        {
            Assert.Equal(
                at.GetProperty("ions").GetInt32(),
                plot.Series.Single(s => s.Name == at.GetProperty("surface").GetString()).Y.Sum());
        }

        Assert.Equal(ensemble.GetProperty("arrived").GetInt32(), plot.Series.Sum(s => s.Y.Sum()));
    }

    /// <summary>A detector written as several electrodes has one peak and one landing pattern.</summary>
    /// <remarks>The slit's two jaws named as two pieces of one dynode, as the ion trap's eleven are.</remarks>
    [Fact]
    public void ACollectorWrittenAsPiecesIsOneSeries()
    {
        var model = Model("slit-transmission", ("\"slitUpper\"", "\"dynode-1a\""), ("\"slitLower\"", "\"dynode-1b\""));
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;

        document["schemaVersion"] = "0.34";
        document["detector"]!["collectors"] = new System.Text.Json.Nodes.JsonArray("dynode");
        File.WriteAllText(model, document.ToJsonString());

        var stored = Run(model);
        var at = JsonDocument.Parse(File.ReadAllText(stored)).RootElement
            .GetProperty("ensemble").GetProperty("arrivedAt").EnumerateArray()
            .ToDictionary(a => a.GetProperty("surface").GetString()!, a => a.GetProperty("ions").GetInt32());

        // Counted by piece, where each ion landed, and drawn by detector.
        Assert.Equal(["dynode-1a", "dynode-1b", "the detector plane"], at.Keys.Order());

        foreach (var of in new[] { PlotCommand.Arrivals, PlotCommand.Landing })
        {
            var plot = PlotCommand.Read(stored, of);
            Assert.Equal(["dynode", "the detector plane"], plot.Series.Select(s => s.Name).Order());

            var dynode = plot.Series.Single(s => s.Name == "dynode");
            Assert.Equal(at["dynode-1a"] + at["dynode-1b"], of == PlotCommand.Arrivals ? dynode.Y.Sum() : dynode.Y.Count);
        }
    }

    /// <summary>A round spot is drawn round, whatever the shape of the figure and however far one ion lands from the rest.</summary>
    [Theory]
    [InlineData(480, 312)]
    [InlineData(200, 600)]
    [InlineData(1200, 260)]
    public void ALandingPatternIsDrawnToOneScale(double width, double height)
    {
        double[] across = [-0.8, .. Enumerable.Range(0, 24).Select(i => 0.15 * Math.Cos(i * Math.PI / 12.0))];
        double?[] up = [-0.57, .. Enumerable.Range(0, 24).Select(i => (double?)(0.15 * Math.Sin(i * Math.PI / 12.0)))];
        var plot = new PlotOutcome
        {
            Of = PlotCommand.Landing, Available = [PlotCommand.Landing], Title = "where the ions landed", SourcePath = "a",
            X = new PlotAxis("y", "mm"), Y = new PlotAxis("z", "mm"), Series = [new PlotSeries("ions", PlotMark.Points, across, up)],
        };

        var drawn = PlotDrawing.For(plot, width, height, 11);
        var ((x0, y0), (x1, y1)) = (drawn.At(0.0, 0.0), drawn.At(0.1, 0.1));
        Assert.Equal(1.0, (x1 - x0) / (y0 - y1), 2);

        // And every ion is on it.
        Assert.All(across.Zip(up), ion =>
        {
            var (x, y) = drawn.At(ion.First, ion.Second!.Value);
            Assert.InRange(x, drawn.Left, drawn.Right);
            Assert.InRange(y, drawn.Top, drawn.Bottom);
        });
    }

    /// <summary>A landing pattern is every counted ion's own place, seen along the flight.</summary>
    [Fact]
    public void ALandingPatternIsWhereEachIonEnded()
    {
        var stored = Run(Model("slit-transmission"));
        var plot = PlotCommand.Read(stored, PlotCommand.Landing);

        var ended = JsonDocument.Parse(File.ReadAllText(stored)).RootElement
            .GetProperty("ensemble").GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("outcome").GetString() == "StopConditionMet")
            .Select(e => (e.GetProperty("yMm").GetDouble(), e.GetProperty("zMm").GetDouble()));

        // The beam runs along x onto a plane across it, so x is the direction looked along.
        Assert.Equal(("y", "z"), (plot.X.Label, plot.Y.Label));
        Assert.Contains("seen along x", plot.Notes);
        Assert.Equal(ended, plot.Series[0].X.Zip(plot.Series[0].Y, (y, z) => (y, z!.Value)));
    }

    /// <summary>A density's spectrum holds the ions it collected, about the mean the run reports.</summary>
    [Fact]
    public void ADensitysSpectrumIntegratesToWhatItCollected()
    {
        var stored = Run(Model("drift-tube-diffusion"));
        var run = JsonDocument.Parse(File.ReadAllText(stored)).RootElement.GetProperty("diffusion");
        var plot = PlotCommand.Read(stored);
        var curve = Assert.Single(plot.Series);

        Assert.Equal([PlotCommand.Arrivals], plot.Available);
        Assert.Equal("per us", plot.Y.Unit);

        // Stored with the other system's separator, as a project run on one and read on another is.
        var text = File.ReadAllText(stored);

        foreach (var separator in new[] { "/", "\\\\" })
        {
            File.WriteAllText(stored, System.Text.RegularExpressions.Regex.Replace(
                text, @"results(/|\\\\)(?=drift)", _ => "results" + separator));
            Assert.Contains("results" + separator + "drift-tube-diffusion.arrivals.csv", File.ReadAllText(stored), StringComparison.Ordinal);
            Assert.Equal(plot.Series[0].Y, PlotCommand.Read(stored).Series[0].Y);
        }

        File.WriteAllText(stored, text);

        var step = curve.X[1] - curve.X[0];
        var ions = curve.Y.Sum(y => y!.Value) * step;
        var mean = curve.X.Zip(curve.Y, (x, y) => x * y!.Value).Sum() / curve.Y.Sum(y => y!.Value);

        output.WriteLine($"{ions} ions about {mean} us; the run says {run.GetProperty("collected").GetDouble()} about {run.GetProperty("meanTransitUs").GetDouble()}");

        // The range leaves out a ten-thousandth at each end before its margin.
        Assert.Equal(run.GetProperty("collected").GetDouble(), ions, 3e-4 * ions);

        // The run times ions at the end of the time step they arrived in and the curve spreads
        // them over it, so the curve's mean is half a time step early and no more.
        var first = File.ReadLines(Path.Combine(_root, "results", "drift-tube-diffusion.arrivals.csv")).First(l => char.IsDigit(l[0]));
        var timeStep = double.Parse(first.Split(',')[0], CultureInfo.InvariantCulture);
        Assert.Equal(run.GetProperty("meanTransitUs").GetDouble() - (0.5 * timeStep), mean, 5e-3);

        // The spectrum is one of the run's own files, so the manifest vouches for it.
        Assert.True(VerifyCommand.Execute(_root).Results.Single(r => r.Manifest.Contains("drift-tube-diffusion", StringComparison.Ordinal)).Current);
        File.AppendAllText(Path.Combine(_root, "results", "drift-tube-diffusion.arrivals.csv"), "1,1\n");
        Assert.False(VerifyCommand.Execute(_root).Results.Single(r => r.Manifest.Contains("drift-tube-diffusion", StringComparison.Ordinal)).Current);
    }

    /// <summary>A single ion has no distribution, and asking for one says what would have.</summary>
    [Fact]
    public void OneIonIsRefusedAndAModelNeverRunIsSentToBeRun()
    {
        var model = Model("free-flight");

        var never = Assert.Throws<EinzelException>(() => PlotCommand.Stored(model, Layout));
        Assert.Equal(ErrorCodes.IoRefused, never.Error.Code);
        Assert.Contains("einzel run", never.Error.Suggestion, StringComparison.Ordinal);

        var stored = Run(model);
        Assert.Equal(stored, PlotCommand.Stored(model, Layout));

        var one = Assert.Throws<EinzelException>(() => PlotCommand.Read(stored));
        Assert.Contains("fewer than two ions", one.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A plot of a model edited since says so, and one only written differently does not.</summary>
    [Fact]
    public void APlotOfAnEditedModelSaysTheModelHasChanged()
    {
        var model = Model("slit-transmission");
        var stored = Run(model);

        bool Changed() => PlotCommand.Read(stored).Warnings.Any(w => w.Code == PlotCommand.ModelChangedCode);

        Assert.False(Changed());

        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;
        File.WriteAllText(model, document.ToJsonString());
        Assert.False(Changed());

        document["name"] = "another";
        File.WriteAllText(model, document.ToJsonString());
        Assert.True(Changed());

        // And it is in sight on the drawing, in words and not as a code, which nobody looking at a figure can read.
        var said = string.Join(" ", PlotDrawing.For(PlotCommand.Read(stored), 400, 250, 10).Labels.Select(l => l.Text));
        Assert.Contains(WarningWords.Of(PlotCommand.ModelChangedCode)!.Says, said, StringComparison.Ordinal);
        Assert.DoesNotContain(PlotCommand.ModelChangedCode, said, StringComparison.Ordinal);
    }

    /// <summary>A histogram of many ions in a gas is not captioned as the time of one; the flight time, which is that, still is.</summary>
    [Fact]
    public void WhatIsSaidOfOneIonsTimeIsNotSaidOfTheCloud()
    {
        const string Code = "collisions.single-ion-interval";
        var model = Model("slit-transmission");
        Assert.Equal(0, Program.Main(["outline", model, "--set", "transport/gas/model=hardSphere", "--set", "transport/gas/pressure=0.00001",
            "--set", "transport/gas/mass=28", "--set", "transport/gas/crossSection=100"]));

        var stored = Run(model);
        var root = JsonDocument.Parse(File.ReadAllText(stored)).RootElement;

        string[] Said(JsonElement figure) => [.. figure.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!)];

        Assert.Contains(Code, Said(root.GetProperty("flightTime")));
        Assert.DoesNotContain(Code, Said(root.GetProperty("ensemble").GetProperty("transmission")));
        Assert.DoesNotContain(PlotCommand.Read(stored).Warnings, w => w.Code == Code);
    }

    /// <summary>What a scan found, drawn where its values say, with a gap where it found nothing.</summary>
    [Fact]
    public void AScansCurveIsDrawnAtItsValuesAndBrokenWhereThereAreNone()
    {
        var plot = new PlotOutcome
        {
            Of = PlotCommand.Scan,
            Available = [PlotCommand.Scan],
            Title = "a against b",
            X = new PlotAxis("b", "V"),
            Y = new PlotAxis("a", "mm"),
            Series = [new PlotSeries("a", PlotMark.Line, [0, 100, 200, 300, 400], [10, 20, null, 40, 50])],
            Gaps = [new PlotGap(200, "it hit the wall")],
            Reference = new PlotReference("now", 30),
            SourcePath = "x.scan.json",
        };

        var drawing = PlotDrawing.For(plot, 500, 300, 10);
        var lines = drawing.Shapes.Where(s => s.Layer == "data" && !s.Closed).ToList();

        Assert.Equal([2, 2], lines.Select(l => l.Points.Count));
        Assert.Equal(drawing.At(0, 10), lines[0].Points[0]);
        Assert.Equal(drawing.At(400, 50), lines[1].Points[1]);

        // Right is more and up is more, and in proportion.
        var (x0, y0) = drawing.At(0, 10);
        var (x1, y1) = drawing.At(400, 50);
        var (xm, ym) = drawing.At(200, 30);
        Assert.True(x1 > x0 && y1 < y0);
        Assert.Equal((x0 + x1) / 2, xm, 1e-9);
        Assert.Equal((y0 + y1) / 2, ym, 1e-9);

        Assert.Equal("100 V: 20 mm", drawing.Nearest(drawing.At(100, 20).X + 3, drawing.At(100, 20).Y - 3)!.Text);
        Assert.Equal("200 V: it hit the wall", drawing.Nearest(xm, drawing.Bottom)!.Text);
        Assert.Null(drawing.Nearest(1, 1));

        var ticks = drawing.Labels.Where(l => l.Anchor == PlotAnchor.Middle).Select(l => l.Text).ToList();
        Assert.Equal(["0", "100", "200", "300", "400", "b (V)"], ticks);
    }

    /// <summary>A long curve has no marks, and a value alone between two gaps is still on it.</summary>
    [Fact]
    public void AValueAloneBetweenGapsIsDrawn()
    {
        double?[] values = [.. Enumerable.Range(0, 100).Select(i => i is 49 or 51 ? null : (double?)i)];

        var drawing = PlotDrawing.For(
            new PlotOutcome
            {
                Of = PlotCommand.Scan,
                Available = [PlotCommand.Scan],
                Title = "t",
                X = new PlotAxis("x", "V"),
                Y = new PlotAxis("y", "1"),
                Series = [new PlotSeries("y", PlotMark.Line, [.. Enumerable.Range(0, 100).Select(i => (double)i)], values)],
                SourcePath = "x.scan.json",
            },
            500, 300, 10);

        var data = drawing.Shapes.Where(s => s.Layer == "data").ToList();
        var alone = Assert.Single(data, s => s.Closed);
        var (x, y) = drawing.At(50, 50);

        Assert.Equal(2, data.Count(s => !s.Closed));
        Assert.Equal(x, alone.Points.Average(p => p.X), 1e-6);
        Assert.Equal(y, alone.Points.Average(p => p.Y), 1e-6);
    }

    /// <summary>The axes cover what is on them at every size and range, in round steps.</summary>
    [Theory]
    [InlineData(0.0, 1.0, false)]
    [InlineData(129.115873, 129.115874, false)]
    [InlineData(-3.2e-7, 4.1e-7, false)]
    [InlineData(1.0e7, 9.3e8, false)]
    [InlineData(5.0, 5.0, false)]
    [InlineData(0.0, 0.0, false)]
    [InlineData(1e-4, 10.0, true)]
    [InlineData(3.0, 7.0, true)]
    public void EveryValueIsInsideTheAxesAndTheTicksTellThemApart(double low, double high, bool logarithmic)
    {
        foreach (var (width, height) in new[] { (380.0, 250.0), (1200.0, 700.0), (90.0, 60.0) })
        {
            var plot = new PlotOutcome
            {
                Of = PlotCommand.Scan,
                Available = [PlotCommand.Scan],
                Title = "t",
                X = new PlotAxis("x", "V", logarithmic),
                Y = new PlotAxis("y", "1"),
                Series = [new PlotSeries("y", PlotMark.Line, [low, high], [low, high])],
                SourcePath = "x.scan.json",
            };

            var drawing = PlotDrawing.For(plot, width, height, 10);

            foreach (var value in new[] { low, high })
            {
                var (x, y) = drawing.At(value, value);
                Assert.InRange(x, drawing.Left, drawing.Right);
                Assert.InRange(y, drawing.Top, drawing.Bottom);
            }

            var ticks = drawing.Labels.Where(l => l.Anchor == PlotAnchor.Middle).Select(l => l.Text).SkipLast(1).ToList();
            output.WriteLine($"{width}: " + string.Join(" | ", ticks));

            Assert.Equal(ticks.Count, ticks.Distinct().Count());
            Assert.All(drawing.Shapes.SelectMany(s => s.Points), p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
        }
    }

    /// <summary>A range below zero can be spaced by ratio, and is drawn on the page in its own order.</summary>
    [Fact]
    public void ANegativeRangeSpacedByRatioIsOnThePage()
    {
        double[] at = [-10000, -1000, -100];

        var plot = new PlotOutcome
        {
            Of = PlotCommand.Scan,
            Available = [PlotCommand.Scan],
            Title = "t",
            X = new PlotAxis("x", "V", Logarithmic: true),
            Y = new PlotAxis("y", "1"),
            Series = [new PlotSeries("y", PlotMark.Line, at, [1, 2, 3])],
            SourcePath = "x.scan.json",
        };

        var drawing = PlotDrawing.For(plot, 500, 300, 10);
        var places = at.Select(x => drawing.At(x, 1).X).ToList();

        Assert.All(places, p => Assert.InRange(p, drawing.Left, drawing.Right));

        // Each a factor of ten on, so evenly spaced, and rising to the right as any axis does.
        Assert.True(places[0] < places[1]);
        Assert.Equal(places[1] - places[0], places[2] - places[1], 1e-9);

        var ticks = drawing.Labels.Where(l => l.Anchor == PlotAnchor.Middle).Select(l => l.Text).SkipLast(1).ToList();
        output.WriteLine(string.Join(" | ", ticks));
        Assert.Equal(["-1E+04", "-1000", "-100"], ticks);
    }

    /// <summary>Asking what is under the pointer costs no allocation for each place on the plot.</summary>
    /// <remarks>It is asked at every move, and a landing pattern has as many places as ions.</remarks>
    [Fact]
    public void PointingAtALargePlotDoesNotSpellOutEveryPlace()
    {
        const int places = 100_000;
        double[] x = [.. Enumerable.Range(0, places).Select(i => (double)(i % 997))];

        var drawing = PlotDrawing.For(
            new PlotOutcome
            {
                Of = PlotCommand.Landing,
                Available = [PlotCommand.Landing],
                Title = "t",
                X = new PlotAxis("x", "mm"),
                Y = new PlotAxis("y", "mm"),
                Series = [new PlotSeries("y", PlotMark.Points, x, [.. Enumerable.Range(0, places).Select(i => (double?)(i % 991))])],
                SourcePath = "x.result.json",
            },
            500, 300, 10);

        var (px, py) = drawing.At(500, 500);
        Assert.NotNull(drawing.Nearest(px, py));

        // The least of several, since the runtime's own one-off work lands in whichever it likes.
        var least = long.MaxValue;

        for (var i = 0; i < 5; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            drawing.Nearest(px, py);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        output.WriteLine($"{least} bytes to find one of {places}");
        Assert.True(least < 10_000, $"{least} bytes");
    }

    /// <summary>The figure and the table are written together, and hold what is plotted.</summary>
    [Fact]
    public void TheVerbWritesAFigureAndItsValues()
    {
        var stored = Run(Model("slit-transmission"));
        var figure = Path.Combine(_root, "figures", "slit-transmission.arrivals.svg");
        var table = Path.Combine(_root, "out.csv");

        Assert.Equal(0, Program.Main(["render", "plot", stored, "--bins", "12", "--csv", table, "--dry-run"]));
        Assert.False(File.Exists(figure) || File.Exists(table));

        Assert.Equal(0, Program.Main(["render", "plot", stored, "--bins", "12", "--csv", table]));

        var drawn = File.ReadAllText(figure);
        Assert.Contains("slit-transmission: arrival times</text>", drawn, StringComparison.Ordinal);

        var plot = PlotCommand.Read(stored, bins: 12);
        var rows = File.ReadAllLines(table).Where(l => !l.StartsWith('#')).Skip(1).Select(l => l.Split(',')).ToList();

        Assert.Equal(12, rows.Count);
        Assert.Equal(plot.Series[0].Y, rows.Select(r => (double?)double.Parse(r[3], CultureInfo.InvariantCulture)));
        Assert.Equal(plot.Series[0].X.Skip(1), rows.Select(r => double.Parse(r[2], CultureInfo.InvariantCulture)));

        // Named for a file that ends in .pdf, it is one.
        var pdf = Path.Combine(_root, "peak.pdf");
        Assert.Equal(0, Program.Main(["render", "plot", stored, "--out", pdf]));
        Assert.StartsWith("%PDF", File.ReadAllText(pdf), StringComparison.Ordinal);

        // Named for neither, or for the other one, it is not written at all.
        foreach (var (name, format) in new (string, string?)[] { ("peak.png", null), ("peak", null), ("peak.svg", "pdf"), ("other.pdf", "svg") })
        {
            var wrong = Path.Combine(_root, name);
            Assert.NotEqual(0, Program.Main(["render", "plot", stored, "--out", wrong, .. format is null ? Array.Empty<string>() : ["--format", format]]));
            Assert.False(File.Exists(wrong));
        }

        Assert.Equal(1, Program.Main(["render", "plot", stored, "--of", "scan"]));
        Assert.Equal(1, Program.Main(["render", "plot", stored, "--out", stored]));
    }

    /// <summary>A transmission that is the same at every point is drawn from none to all, and one that is not by how it moves.</summary>
    [Fact]
    public void AFlatTransmissionIsDrawnFromNoneToAll()
    {
        var model = Model("free-flight");
        StudyCommand.Scan(model, new ScanRequest("ion/massToCharge", 100, 400, "flightTime", 3), Layout);
        var scan = Assert.Single(PlotCommand.ScansOf(model, Layout));

        PlotOutcome Drawn(string figure, params double[] values)
        {
            var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".scan.json");
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(scan))!;
            root["figureOfMerit"]!["name"] = figure;

            foreach (var (point, value) in root["points"]!.AsArray().Zip(values))
            {
                point!["figureOfMerit"] = value;
            }

            File.WriteAllText(path, root.ToJsonString());
            return PlotCommand.Read(path);
        }

        Assert.Equal([0.0, 1.0], Drawn("transmission", 0.0, 0.0, 0.0).Y.Reaches);
        Assert.Equal([0.0, 1.0], Drawn("transmission", 1.0, 1.0, 1.0).Y.Reaches);
        Assert.Empty(Drawn("transmission", 0.98, 1.0, 0.99).Y.Reaches);
        Assert.Empty(Drawn("axisCrossing", 5.0, 5.0, 5.0).Y.Reaches);

        // The line at none is near the foot of the frame, where it was half way up.
        var drawing = PlotDrawing.For(Drawn("transmission", 0.0, 0.0, 0.0), 480, 312, 11);
        Assert.True(drawing.At(0.0, 0.0).Y > drawing.Bottom - (0.1 * (drawing.Bottom - drawing.Top)));
    }
}
