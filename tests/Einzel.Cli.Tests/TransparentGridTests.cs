using System.Text.Json;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// An ideal grid: an electrode that holds its potential and stops nothing
/// (<c>"transparent": true</c>, schema 0.20).
/// </summary>
/// <remarks>
/// The instrument is the first stage of every time-of-flight source, made one-dimensional so
/// that it has a closed form: a plate at 1000 V, a grounded grid 10 mm from it, and a grounded
/// plate 20 mm beyond, with mirror edges above and below so nothing fringes. Between plate and
/// grid the field is uniform, 100 kV/m; past the grid there is none. An ion released at rest
/// 2 mm from the plate is accelerated for 8 mm and drifts the remaining 15 mm to the detector:
/// <c>sqrt(2 d m / (q E)) + L / sqrt(2 q V / m)</c>, with V the 800 V it fell through.
/// </remarks>
public sealed class TransparentGridTests(ITestOutputHelper output) : IDisposable
{
    private const double Mass = 500.0 * 1.66053906660e-27;
    private const double Charge = 1.602176634e-19;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-grid-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void AnIonFliesThroughATransparentGridAndIsStoppedByASolidOne()
    {
        const double field = 1000.0 / 10e-3;
        var accelerating = Math.Sqrt(2.0 * 8e-3 * Mass / (Charge * field));
        var drifting = 15e-3 / Math.Sqrt(2.0 * Charge * 800.0 / Mass);
        var expected = (accelerating + drifting) * 1e6;

        var through = Run(Model(transparent: true));
        var stopped = Run(Model(transparent: false));

        Assert.Equal("StopConditionMet", through.GetProperty("outcome").GetString());

        var measured = through.GetProperty("flightTime").GetProperty("value").GetDouble();

        output.WriteLine($"through the grid in {measured:F6} us against a closed form of {expected:F6} ({(measured / expected) - 1.0:E2})");

        // The field is right on both sides; what is left is the interpolant across the grid's
        // faces, where the field steps from 100 kV/m to nothing inside one cell.
        Assert.Equal(expected, measured, expected * 5e-3);

        // The same grid as a solid electrode is where the ion ends.
        Assert.Equal("StruckElectrode", stopped.GetProperty("outcome").GetString());
        Assert.Contains("grid", stopped.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An ion through a grid arrives when the closed form says, wherever the grid's faces lie
    /// in the mesh.
    /// </summary>
    /// <remarks>
    /// The mesh's lines of nodes are a quarter of a millimeter apart. The first grid has its
    /// faces on them; the rest do not. There the inside of the grid, read from the nodes as
    /// solved, stood up to 0.19 of the field times a cell from the potential just outside it,
    /// and the ion crossed that step with no force behind it: with its near face half way
    /// between two lines it arrived 1.4e-3 early, where it now arrives within a few parts in
    /// a billion. With the faces on the lines there was no step and the flight was 5.2e-6
    /// early all the same: the cell inside the face was read as a cubic through the kink, at
    /// first because the nodes were all that was read there, and then - with the grid's own
    /// potential read inside - because the node the face was written on is a rounding below
    /// it, and was asked exactly whether it was the grid's.
    /// </remarks>
    [Theory]
    [InlineData(10.0)]
    [InlineData(10.1)]
    [InlineData(10.125)]
    [InlineData(10.2)]
    public void AnIonThroughAGridArrivesOnTimeWhereverItsFacesLie(double gridMm)
    {
        var field = 1000.0 / (gridMm * 1e-3);
        var accelerating = Math.Sqrt(2.0 * ((gridMm * 1e-3) - 2e-3) * Mass / (Charge * field));
        var drifting = (25e-3 - (gridMm * 1e-3)) / Math.Sqrt(2.0 * Charge * field * ((gridMm * 1e-3) - 2e-3) / Mass);
        var expected = (accelerating + drifting) * 1e6;

        var through = Run(Model(transparent: true, gridMm: gridMm));

        Assert.Equal("StopConditionMet", through.GetProperty("outcome").GetString());

        var measured = through.GetProperty("flightTime").GetProperty("value").GetDouble();

        output.WriteLine($"a grid from {gridMm} mm: through it in {measured:F6} us against a closed form of {expected:F6} ({(measured / expected) - 1.0:E2})");

        Assert.Equal(expected, measured, expected * 1e-7);
    }

    /// <summary>
    /// A source may start inside a transparent electrode: nothing is in its way there.
    /// </summary>
    [Fact]
    public void ASourceInsideATransparentElectrodeIsNotRefused()
    {
        var inside = Model(transparent: true, sourceMm: 10.25);

        Assert.Equal(0, Invoke("validate", inside).Exit);

        var solid = Model(transparent: false, sourceMm: 10.25);
        var (exit, stdout, stderr) = Invoke("validate", solid);

        Assert.Equal(1, exit);
        Assert.Contains("/source/position", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// A transparent electrode cannot be named as a collector: nothing ends on it.
    /// </summary>
    [Fact]
    public void ATransparentElectrodeCannotCollect()
    {
        var path = Model(transparent: true);
        var collecting = path.Replace(".json", "-collect.json", StringComparison.Ordinal);
        var text = File.ReadAllText(path);
        var edited = text.Replace("\"normal\": { \"value\": [-1, 0, 0] }", "\"normal\": { \"value\": [-1, 0, 0] }, \"collectors\": [\"grid\"]", StringComparison.Ordinal);

        Assert.NotEqual(text, edited);
        File.WriteAllText(collecting, edited);

        var (exit, stdout, stderr) = Invoke("validate", collecting);

        Assert.Equal(1, exit);
        Assert.Contains("/detector/collectors/0", stdout + stderr, StringComparison.Ordinal);
        Assert.Contains("transparent", stdout + stderr, StringComparison.Ordinal);

        // The solid plate behind it may collect.
        File.WriteAllText(collecting, edited.Replace("[\"grid\"]", "[\"back\"]", StringComparison.Ordinal));
        Assert.Equal(0, Invoke("validate", collecting).Exit);
    }

    /// <summary>
    /// A density is not absorbed by a transparent electrode either. A drift tube with a grid
    /// across it at the potential the field has there anyway: solid, the grid takes the whole
    /// packet; transparent, the packet reaches the far end.
    /// </summary>
    [Fact]
    public void ADensityPassesATransparentGridAndIsTakenByASolidOne()
    {
        var through = Run(DriftTube(transparent: true)).GetProperty("diffusion");
        var stopped = Run(DriftTube(transparent: false)).GetProperty("diffusion");

        var launched = through.GetProperty("launched").GetDouble();
        var passed = through.GetProperty("collected").GetDouble();
        var blocked = stopped.GetProperty("collected").GetDouble();

        output.WriteLine($"of {launched:F0} ions: {passed:F1} collected through the grid, {blocked:E2} with it solid");
        output.WriteLine(stopped.GetProperty("losses").ToString());

        Assert.True(passed > 0.9 * launched, $"only {passed} of {launched} passed the grid");
        Assert.True(blocked < 1e-3 * launched, $"{blocked} passed a solid plate");
        Assert.Contains("grid", stopped.GetProperty("losses").ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A grid is still metal to the ions' own charge. A dense packet sitting on a grounded
    /// transparent grid has its own potential held at zero through its middle; the same packet
    /// with the grid five millimeters away does not.
    /// </summary>
    [Fact]
    public void ATransparentGridStillScreensThePacketsOwnCharge()
    {
        var onTheGrid = Run(DriftTube(transparent: true, volts: 0.0, sourceMm: 10.25, gridMm: 10.0, charged: true));
        var clearOfIt = Run(DriftTube(transparent: true, volts: 0.0, sourceMm: 10.25, gridMm: 15.0, charged: true));

        Assert.True(onTheGrid.TryGetProperty("diffusion", out var probe) && probe.TryGetProperty("peakSelfPotentialVolts", out _), onTheGrid.ToString()[..Math.Min(1500, onTheGrid.ToString().Length)]);
        var screened = onTheGrid.GetProperty("diffusion").GetProperty("peakSelfPotentialVolts").GetDouble();
        var free = clearOfIt.GetProperty("diffusion").GetProperty("peakSelfPotentialVolts").GetDouble();

        output.WriteLine($"the packet's own potential peaks at {screened:F3} V on the grid and {free:F3} V clear of it");

        Assert.True(free > 0.1, $"the packet's own potential is only {free} V");
        Assert.True(screened < 0.6 * free, $"{screened} V on the grid against {free} V clear of it");

        // And it takes none of the packet.
        Assert.DoesNotContain("\"grid\"", onTheGrid.GetProperty("diffusion").GetProperty("losses").ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A model that declares no grid is written as it was: the flag appears in a written
    /// document only where it is set.
    /// </summary>
    [Fact]
    public void TheFlagIsWrittenOnlyWhereItIsSet()
    {
        var solid = Einzel.Io.ModelJson.Write(Einzel.Io.ModelJson.Parse(File.ReadAllText(Model(transparent: false))));
        var grid = Einzel.Io.ModelJson.Write(Einzel.Io.ModelJson.Parse(File.ReadAllText(Model(transparent: true))));

        Assert.DoesNotContain("transparent", solid, StringComparison.Ordinal);
        Assert.Contains("\"transparent\": true", grid, StringComparison.Ordinal);
    }

    /// <summary>
    /// A collector's name may cover several electrodes. Where some are grids, the solid ones
    /// collect; where all are, the name collects nothing and is refused.
    /// </summary>
    [Fact]
    public void ACollectorNameCoveringAGridAndASolidElectrodeCollectsOnTheSolidOne()
    {
        var text = File.ReadAllText(Model(transparent: true))
            .Replace("\"name\": \"grid\"", "\"name\": \"back-grid\"", StringComparison.Ordinal)
            .Replace("\"name\": \"back\"", "\"name\": \"back-plate\"", StringComparison.Ordinal);

        string With(string collector)
        {
            var path = Path.Combine(_root, "models", $"stem-{collector}.json");
            var edited = text.Replace(
                "\"normal\": { \"value\": [-1, 0, 0] }",
                "\"normal\": { \"value\": [-1, 0, 0] }, \"collectors\": [\"" + collector + "\"]",
                StringComparison.Ordinal);

            Assert.NotEqual(text, edited);
            File.WriteAllText(path, edited);

            return path;
        }

        Assert.Equal(0, Invoke("validate", With("back")).Exit);
        Assert.Equal(0, Invoke("validate", With("back-plate")).Exit);
        Assert.Equal(1, Invoke("validate", With("back-grid")).Exit);
    }

    private string DriftTube(
        bool transparent, double volts = 40.0, double sourceMm = 3.0, double gridMm = 10.0, bool charged = false)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var path = Path.Combine(_root, "models", FormattableString.Invariant($"tube-{transparent}-{volts}-{sourceMm}-{gridMm}-{charged}.json"));

        File.WriteAllText(path, "{\n"
            + "\"schemaVersion\": \"0.20\", \"name\": \"tube\",\n"
            + "\"ion\": { \"massToCharge\": { \"value\": 500.0, \"unit\": \"Da\" }, \"chargeNumber\": 1 },\n"
            + FormattableString.Invariant($"\"source\": {{ \"position\": {{ \"value\": [{sourceMm}, 0, 0], \"unit\": \"mm\" }}, \"direction\": {{ \"value\": [1, 0, 0] }},\n")
            + "  \"accelerationPotential\": { \"value\": 0.001, \"unit\": \"V\" },\n"
            + "  \"cloud\": { \"ions\": 1, \"population\": " + (charged ? "100000000" : "10000") + ",\n"
            + "    \"transverseSpread\": { \"value\": 0.5, \"unit\": \"mm\" }, \"longitudinalSpread\": { \"value\": 0.5, \"unit\": \"mm\" } } },\n"
            + "\"fields\": [ { \"type\": \"solved2d\", \"solve\": {\n"
            + "  \"minX\": { \"value\": -1, \"unit\": \"mm\" }, \"maxX\": { \"value\": 21, \"unit\": \"mm\" },\n"
            + "  \"minY\": { \"value\": -4, \"unit\": \"mm\" }, \"maxY\": { \"value\": 4, \"unit\": \"mm\" },\n"
            + "  \"cellSize\": { \"value\": 0.25, \"unit\": \"mm\" }, \"bottomEdge\": \"neumann\", \"topEdge\": \"neumann\",\n"
            + "  \"electrodes\": [\n"
            + Plate("plate", -2, 0, volts, false) + ",\n"
            + Plate("grid", gridMm, gridMm + 0.5, volts * 19.5 / 40.0, transparent) + ",\n"
            + Plate("back", 20, 22, 0, false) + " ] } } ],\n"
            + "\"detector\": { \"planePoint\": { \"value\": [18, 0, 0], \"unit\": \"mm\" }, \"normal\": { \"value\": [-1, 0, 0] } },\n"
            + "\"transport\": { \"mode\": \"diffusion\", " + (charged ? "\"spaceCharge\": \"meanField\", " : string.Empty)
            + "\"maximumFlightTime\": { \"value\": " + (charged ? "2" : "400") + ", \"unit\": \"us\" },\n"
            + "  \"mobility\": { \"zeroField\": { \"value\": 0.09, \"unit\": \"m^2/(V s)\" } },\n"
            + "  \"densityGrid\": { \"minX\": { \"value\": 1, \"unit\": \"mm\" }, \"maxX\": { \"value\": 18, \"unit\": \"mm\" },\n"
            + "    \"minY\": { \"value\": -4, \"unit\": \"mm\" }, \"maxY\": { \"value\": 4, \"unit\": \"mm\" }, \"intervalsX\": 128, \"intervalsY\": 32 },\n"
            + "  \"gas\": { \"model\": \"hardSphere\", \"pressure\": { \"value\": 1, \"unit\": \"mbar\" },\n"
            + "    \"mass\": { \"value\": 28.0134, \"unit\": \"Da\" }, \"crossSection\": { \"value\": 2.5e-18, \"unit\": \"m^2\" } } }\n"
            + "}\n");

        return path;

        static string Plate(string name, double from, double to, double volts, bool transparent) =>
            FormattableString.Invariant($"{{ \"name\": \"{name}\", \"shape\": \"rectangle\", \"transparent\": {(transparent ? "true" : "false")}, ")
            + FormattableString.Invariant($"\"minX\": {{ \"value\": {from}, \"unit\": \"mm\" }}, \"maxX\": {{ \"value\": {to}, \"unit\": \"mm\" }}, ")
            + FormattableString.Invariant($"\"minY\": {{ \"value\": -5, \"unit\": \"mm\" }}, \"maxY\": {{ \"value\": 5, \"unit\": \"mm\" }}, ")
            + FormattableString.Invariant($"\"potential\": {{ \"value\": {volts}, \"unit\": \"V\" }} }}");
    }

    private string Model(bool transparent, double sourceMm = 2.0, double gridMm = 10.0)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Invoke("init", _root).Exit);
        }

        var grid = gridMm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var gridEnd = (gridMm + 0.5).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var path = Path.Combine(_root, "models", $"grid-{transparent}-{sourceMm.ToString(System.Globalization.CultureInfo.InvariantCulture)}-{grid}.json");

        File.WriteAllText(path, $$"""
            {
              "schemaVersion": "0.20",
              "name": "grid",
              "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
              "source": {
                "position": { "value": [{{sourceMm.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, 0, 0], "unit": "mm" },
                "direction": { "value": [1, 0, 0] },
                "accelerationPotential": { "value": 0.0, "unit": "V" }
              },
              "fields": [ { "type": "solved2d", "solve": {
                "minX": { "value": -1, "unit": "mm" }, "maxX": { "value": 31, "unit": "mm" },
                "minY": { "value": -4, "unit": "mm" }, "maxY": { "value": 4, "unit": "mm" },
                "cellSize": { "value": 0.25, "unit": "mm" },
                "bottomEdge": "neumann", "topEdge": "neumann",
                "electrodes": [
                  { "name": "plate", "shape": "rectangle",
                    "minX": { "value": -2, "unit": "mm" }, "maxX": { "value": 0, "unit": "mm" },
                    "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
                    "potential": { "value": 1000, "unit": "V" } },
                  { "name": "grid", "shape": "rectangle", "transparent": {{(transparent ? "true" : "false")}},
                    "minX": { "value": {{grid}}, "unit": "mm" }, "maxX": { "value": {{gridEnd}}, "unit": "mm" },
                    "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } },
                  { "name": "back", "shape": "rectangle",
                    "minX": { "value": 30, "unit": "mm" }, "maxX": { "value": 32, "unit": "mm" },
                    "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } }
                ] } } ],
              "detector": {
                "planePoint": { "value": [25, 0, 0], "unit": "mm" },
                "normal": { "value": [-1, 0, 0] }
              },
              "transport": {
                "mode": "trajectory",
                "relativeTolerance": 1e-9,
                "maximumFlightTime": { "value": 50, "unit": "us" }
              }
            }
            """);

        return path;
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static (int Exit, string Stdout, string Stderr) Invoke(params string[] args)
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
