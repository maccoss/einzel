using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a model may declare planes its ions are recorded at as they pass, and that a run
/// reports and writes what was recorded.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is arithmetic. An ideal mirror is entered at <c>L / v</c>, left at the
/// flight time less that, and an ion half way into it has half its energy. A thermal point
/// source in no field sends each ion along a straight line from the origin, so the same
/// flight's own ledger of where each ion ended says where and when it crossed a plane half
/// way: at half the place and half the time.
/// </para>
/// <para>
/// And the record is not allowed to move the run. The same model with and without
/// <c>record</c> must report the same flight time, the same arrivals and the same per-ion
/// ledger to the last digit written, or <c>einzel run</c> and <c>einzel test</c> would
/// disagree about every model that declared a plane.
/// </para>
/// </remarks>
public sealed class RecordAtPlanesTests(ITestOutputHelper output) : IDisposable
{
    private const double LengthMm = 40.0;
    private const int Ions = 1500;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-record-planes-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// One ion through an ideal mirror: in at L / v, half its energy half way in, out at the
    /// flight time less the way in, and nothing at a plane deeper than it reaches.
    /// </summary>
    [Fact]
    public void ASingleIonIsRecordedWhereTheClosedFormSays()
    {
        var run = Run(Write(Mirror(Planes(
            Plane("mirrorEntrance", "[0, 0, 0]"),
            Plane("halfDepth", "[\"turningDepth / 2\", \"0\", \"0\"]", expression: true),
            Plane("beyond", "[80, 0, 0]")))));

        // m/z 500 at 4 kV: the speed, and the mirror's deceleration over a 50 mm depth.
        const double Charge = 1.602176634e-19;
        const double Dalton = 1.66053906660e-27;
        var mass = 500.0 * Dalton;
        var speed = Math.Sqrt(2.0 * Charge * 4000.0 / mass);
        var deceleration = Charge * (4000.0 / 0.05) / mass;

        var entered = 0.1 / speed;
        var toHalf = (speed - Math.Sqrt((speed * speed) - (2.0 * deceleration * 0.025))) / deceleration;
        var total = (0.2 / speed) + (2.0 * speed / deceleration);

        var recorded = run.GetProperty("recorded");

        Assert.Equal(3, recorded.GetArrayLength());

        void Is(JsonElement plane, string way, double seconds, double electronvolts, double xMm)
        {
            var one = plane.GetProperty(way);

            output.WriteLine(
                $"{plane.GetProperty("name").GetString()} {way}: {one.GetProperty("meanTimeUs").GetDouble():F9} us against "
                + $"{seconds * 1e6:F9}, {one.GetProperty("meanEnergyEv").GetDouble():F6} eV against {electronvolts:F6}");

            Assert.Equal(1, one.GetProperty("crossings").GetInt32());
            Assert.True(Math.Abs((one.GetProperty("meanTimeUs").GetDouble() * 1e-6) - seconds) <= 1e-9 * total);
            Assert.True(Math.Abs(one.GetProperty("meanEnergyEv").GetDouble() - electronvolts) <= 1e-6 * 4000.0);
            Assert.True(Math.Abs(one.GetProperty("meanPositionMm")[0].GetDouble() - xMm) <= 1e-9);

            // One crossing has no spread, and an absence is not written as zero.
            Assert.False(one.TryGetProperty("timeSpreadUs", out _));
            Assert.False(one.TryGetProperty("energySpreadEv", out _));
        }

        Assert.Equal("mirrorEntrance", recorded[0].GetProperty("name").GetString());
        Assert.Equal(2, recorded[0].GetProperty("crossings").GetInt32());
        Is(recorded[0], "alongNormal", entered, 4000.0, 0.0);
        Is(recorded[0], "againstNormal", total - entered, 4000.0, 0.0);

        Is(recorded[1], "alongNormal", entered + toHalf, 2000.0, 25.0);
        Is(recorded[1], "againstNormal", total - entered - toHalf, 2000.0, 25.0);

        // Deeper than a 4 kV ion gets into a 4 kV mirror: said, with nothing measured.
        Assert.Equal("beyond", recorded[2].GetProperty("name").GetString());
        Assert.Equal(0, recorded[2].GetProperty("crossings").GetInt32());
        Assert.False(recorded[2].TryGetProperty("alongNormal", out _));
        Assert.False(recorded[2].TryGetProperty("againstNormal", out _));

        // Every crossing is a row of the table, in the order it happened.
        var rows = File.ReadAllLines(Path.Combine(_root, "results", "model.crossings.csv"));

        Assert.Equal(
            "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s,kinetic_energy_eV,charge",
            rows[0]);
        Assert.Equal(5, rows.Length);
        Assert.StartsWith("mirrorEntrance,0,1,1,", rows[1], StringComparison.Ordinal);
        Assert.StartsWith("halfDepth,0,1,1,", rows[2], StringComparison.Ordinal);
        Assert.StartsWith("halfDepth,0,2,-1,", rows[3], StringComparison.Ordinal);
        Assert.StartsWith("mirrorEntrance,0,2,-1,", rows[4], StringComparison.Ordinal);

        Assert.Contains(
            run.GetProperty("artifacts").EnumerateArray().Select(a => a.GetString()!.Replace('\\', '/')),
            artifact => artifact == "results/model.crossings.csv");
    }

    /// <summary>
    /// A plane placed by an expression follows the parameter: with the mirror made deeper, the
    /// plane at half its depth is where half the depth now is, and the energy there is still half.
    /// </summary>
    [Fact]
    public void APlaneFollowsTheParameterItIsWrittenOver()
    {
        var deeper = Mirror(Planes(Plane("halfDepth", "[\"turningDepth / 2\", \"0\", \"0\"]", expression: true)))
            .Replace("\"value\": 50, \"unit\": \"mm\"", "\"value\": 80, \"unit\": \"mm\"", StringComparison.Ordinal);

        Assert.Contains("\"value\": 80, \"unit\": \"mm\"", deeper, StringComparison.Ordinal);

        var into = Run(Write(deeper)).GetProperty("recorded")[0].GetProperty("alongNormal");

        Assert.True(Math.Abs(into.GetProperty("meanPositionMm")[0].GetDouble() - 40.0) <= 1e-9);
        Assert.True(Math.Abs(into.GetProperty("meanEnergyEv").GetDouble() - 2000.0) <= 1e-6 * 4000.0);
    }

    /// <summary>
    /// Every ion of a cloud is recorded on its own straight line: half way to where it ended,
    /// at half the time. And a plane to one side is crossed by the ions whose lines rise above it.
    /// </summary>
    [Fact]
    public void EveryIonOfACloudIsRecordedOnItsOwnLine()
    {
        const double SideMm = 0.6;

        var run = Run(Write(Beam(Planes(
            Plane("halfWay", $"[{LengthMm / 2.0}, 0, 0]"),
            Plane("above", $"[0, {SideMm}, 0]", normal: "[0, 1, 0]")))));

        var events = run.GetProperty("ensemble").GetProperty("events").EnumerateArray().ToList();
        var rows = File.ReadAllLines(Path.Combine(_root, "results", "model.crossings.csv"))
            .Skip(1)
            .Select(row => row.Split(','))
            .ToList();

        Assert.Equal(Ions, events.Count);

        var halfWay = rows.Where(row => row[0] == "halfWay").ToList();

        Assert.Equal(Ions, halfWay.Count);

        var worstPlace = 0.0;
        var worstTime = 0.0;

        foreach (var row in halfWay)
        {
            var ended = events[int.Parse(row[1], CultureInfo.InvariantCulture)];

            Assert.Equal("1", row[2]);
            Assert.Equal("1", row[3]);

            worstTime = Math.Max(worstTime, Math.Abs(Number(row[4]) - (0.5 * ended.GetProperty("timeUs").GetDouble())));
            worstPlace = Math.Max(worstPlace, Math.Abs(Number(row[5]) - (LengthMm / 2.0)));
            worstPlace = Math.Max(worstPlace, Math.Abs(Number(row[6]) - (0.5 * ended.GetProperty("yMm").GetDouble())));
            worstPlace = Math.Max(worstPlace, Math.Abs(Number(row[7]) - (0.5 * ended.GetProperty("zMm").GetDouble())));
        }

        output.WriteLine($"{halfWay.Count} ions half way: worst {worstPlace:E2} mm and {worstTime:E2} us from half of where and when each ended");

        Assert.True(worstPlace <= 1e-11, $"{worstPlace:E2} mm");
        Assert.True(worstTime <= 1e-11, $"{worstTime:E2} us");

        // The side plane, by counting the same flight's own ledger: a line that ends above
        // the plane's height crossed it on the way.
        var above = events.Count(e => e.GetProperty("yMm").GetDouble() > SideMm);
        var summary = run.GetProperty("recorded");

        output.WriteLine($"{above} of {Ions} lines end above {SideMm} mm");

        Assert.InRange(above, 50, Ions - 50);
        Assert.Equal(above, rows.Count(row => row[0] == "above"));
        Assert.Equal(Ions, summary[0].GetProperty("crossings").GetInt32());
        Assert.Equal(Ions, summary[0].GetProperty("ions").GetInt32());
        Assert.Equal(above, summary[1].GetProperty("crossings").GetInt32());
        Assert.Equal(above, summary[1].GetProperty("alongNormal").GetProperty("crossings").GetInt32());
        Assert.False(summary[1].TryGetProperty("againstNormal", out _));

        // Half way, the packet is half the size it ends at: the same lines, half as long.
        var ends = events.Select(e => (Y: e.GetProperty("yMm").GetDouble(), Z: e.GetProperty("zMm").GetDouble())).ToList();
        var meanY = ends.Average(e => e.Y);
        var meanZ = ends.Average(e => e.Z);
        var endSpread = Math.Sqrt(ends.Sum(e => ((e.Y - meanY) * (e.Y - meanY)) + ((e.Z - meanZ) * (e.Z - meanZ))) / ends.Count);
        var halfSpread = summary[0].GetProperty("alongNormal").GetProperty("positionSpreadMm").GetDouble();

        Assert.True(Math.Abs(halfSpread - (0.5 * endSpread)) <= 1e-9 * endSpread, $"{halfSpread} against half of {endSpread}");
    }

    /// <summary>
    /// The record moves nothing: the same model with and without planes reports the same
    /// flight time, the same arrivals and the same per-ion ledger, digit for digit.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordingChangesNoFigureOfTheRun(bool cloud)
    {
        string Model(string? record) => cloud ? Beam(record) : Mirror(record);

        var planes = cloud
            ? Planes(Plane("a", "[7, 0, 0]"), Plane("b", "[0, 0.3, 0]", normal: "[0, 1, 0]"), Plane("c", $"[{LengthMm}, 0, 0]"))
            : Planes(Plane("a", "[-30, 0, 0]"), Plane("b", "[0, 0, 0]"), Plane("c", "[12, 0, 0]"));

        var plain = JsonNode.Parse(Run(Write(Model(null), "plain")).GetRawText())!.AsObject();
        var recorded = JsonNode.Parse(Run(Write(Model(planes), "recorded")).GetRawText())!.AsObject();

        Assert.True(recorded.ContainsKey("recorded"));
        Assert.False(plain.ContainsKey("recorded"));

        // What differs by construction: which document it was, and what it wrote.
        foreach (var run in new[] { plain, recorded })
        {
            run.Remove("recorded");
            run.Remove("manifest");
            run.Remove("artifacts");
        }

        Assert.Equal(plain.ToJsonString(), recorded.ToJsonString());
    }

    /// <summary>The manifest vouches for the table: a row changed afterwards is drift.</summary>
    [Fact]
    public void TheManifestVouchesForTheCrossings()
    {
        Run(Write(Mirror(Planes(Plane("mirrorEntrance", "[0, 0, 0]")))));

        Assert.Equal(0, Cli("verify", _root).ExitCode);

        File.AppendAllText(Path.Combine(_root, "results", "model.crossings.csv"), "mirrorEntrance,0,3,1,9,0,0,0,1,0,0,1\n");

        var (exit, _, stderr) = Cli("verify", _root);

        Assert.Equal(1, exit);
        Assert.Contains("vouches for", stderr, StringComparison.Ordinal);
    }

    /// <summary>The terminal says what was recorded, one direction at a time, and when nothing was.</summary>
    [Fact]
    public void TheTerminalSaysWhatWasRecorded()
    {
        var path = Write(Mirror(Planes(Plane("mirrorEntrance", "[0, 0, 0]"), Plane("beyond", "[80, 0, 0]"))));
        var (exit, stdout, stderr) = Cli("run", path, "--progress", "0", "--project", _root);

        Assert.True(exit == 0, stdout + stderr);
        Assert.Contains("recorded      mirrorEntrance, along its normal: 1 crossing", stdout, StringComparison.Ordinal);
        Assert.Contains("recorded      mirrorEntrance, against its normal: 1 crossing", stdout, StringComparison.Ordinal);
        Assert.Contains("4000 eV", stdout, StringComparison.Ordinal);
        Assert.Contains("recorded      beyond: no ion crossed it", stdout, StringComparison.Ordinal);
        Assert.Contains("crossings.csv", stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// Refused where no ion is flown along its own path: a run that steps a density, and a
    /// packet advanced on one shared step.
    /// </summary>
    [Fact]
    public void ARecordIsRefusedWhereNoIonIsFlownAlone()
    {
        var planes = Planes(Plane("a", "[7, 0, 0]"));

        var density = Errors(Beam(planes, mode: "diffusion"));

        Assert.Contains(density, e => e.Path == "/record/planes" && e.Constraint.Contains("density", StringComparison.Ordinal));

        foreach (var method in new[] { "direct", "pic" })
        {
            var pushed = Errors(Beam(
                planes,
                cloud: """{ "ions": 60, "seed": 3, "population": 2000, "temperature": { "value": 300.0, "unit": "K" }, "transverseSpread": { "value": 0.2, "unit": "mm" }, "longitudinalSpread": { "value": 0.2, "unit": "mm" } }""",
                spaceCharge: method));

            var refused = Assert.Single(pushed, e => e.Path == "/record/planes");

            Assert.Contains(method, refused.Constraint, StringComparison.Ordinal);
            Assert.Contains("shared", refused.Constraint, StringComparison.Ordinal);
        }

        // And the same packet with no push between its ions is recorded.
        Assert.Empty(Errors(Beam(
            planes,
            cloud: """{ "ions": 60, "seed": 3, "population": 2000, "temperature": { "value": 300.0, "unit": "K" }, "transverseSpread": { "value": 0.2, "unit": "mm" }, "longitudinalSpread": { "value": 0.2, "unit": "mm" } }""")));
    }

    /// <summary>A plane needs a name of its own, a point and a direction.</summary>
    [Fact]
    public void APlaneNeedsANameAPointAndADirection()
    {
        Assert.Contains(
            Errors(Beam("""{ "planes": [ { "planePoint": { "value": [7, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] } } ] }""")),
            e => e.Path == "/record/planes/0/name");

        Assert.Contains(
            Errors(Beam(Planes(Plane("same", "[7, 0, 0]"), Plane("same", "[9, 0, 0]")))),
            e => e.Path == "/record/planes/1/name" && e.Constraint.Contains("earlier recording plane", StringComparison.Ordinal));

        Assert.Contains(
            Errors(Beam("""{ "planes": [ { "name": "a", "normal": { "value": [1, 0, 0] } } ] }""")),
            e => e.Path.StartsWith("/record/planes/0/planePoint", StringComparison.Ordinal));

        Assert.Contains(
            Errors(Beam(Planes(Plane("a", "[7, 0, 0]", normal: "[0, 0, 0]")))),
            e => e.Path.StartsWith("/record/planes/0/normal", StringComparison.Ordinal));

        // A length where a length is wanted: a bare number is refused, as everywhere.
        Assert.Contains(
            Errors(Beam("""{ "planes": [ { "name": "a", "planePoint": { "value": [7, 0, 0] }, "normal": { "value": [1, 0, 0] } } ] }""")),
            e => e.Path.StartsWith("/record/planes/0/planePoint", StringComparison.Ordinal));

        // And a key that is not one of a plane's is refused, not ignored.
        var (exit, stdout, stderr) = Cli(
            "validate",
            Write(Beam("""{ "planes": [ { "name": "a", "planePoint": { "value": [7, 0, 0], "unit": "mm" }, "normal": { "value": [1, 0, 0] }, "radius": { "value": 1, "unit": "mm" } } ] }""")));

        Assert.Equal(1, exit);
        Assert.Contains("radius", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>The schema an agent reads lists the record and its planes.</summary>
    [Fact]
    public void TheSchemaListsTheRecord()
    {
        var (exit, stdout, _) = Cli("schema");

        Assert.Equal(0, exit);

        var schema = JsonDocument.Parse(stdout).RootElement;
        var definitions = schema.GetProperty("$defs");

        Assert.Equal("#/$defs/RecordDocument", schema.GetProperty("properties").GetProperty("record").GetProperty("$ref").GetString());
        Assert.True(definitions.GetProperty("RecordDocument").GetProperty("properties").TryGetProperty("planes", out _));

        var plane = definitions.GetProperty("RecordPlaneDocument").GetProperty("properties");

        Assert.True(plane.TryGetProperty("name", out _));
        Assert.True(plane.TryGetProperty("planePoint", out _));
        Assert.True(plane.TryGetProperty("normal", out _));
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static string Planes(params string[] planes) => $$"""{ "planes": [ {{string.Join(", ", planes)}} ] }""";

    private static string Plane(string name, string point, string normal = "[1, 0, 0]", bool expression = false) =>
        $$"""{ "name": "{{name}}", "planePoint": { "{{(expression ? "expression" : "value")}}": {{point}}, "unit": "mm" }, "normal": { "value": {{normal}} } }""";

    /// <summary>An ideal single-stage mirror at its first-order focus, one ion.</summary>
    private static string Mirror(string? record) => $$"""
        {
          "schemaVersion": "0.26",
          "name": "record-mirror",
          "parameters": {
            "turningDepth": { "value": 50, "unit": "mm" }
          },
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [-100, 0, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 4, "unit": "kV" }
          },
          "fields": [{
            "type": "halfSpaceUniform",
            "planePoint": { "value": [0, 0, 0], "unit": "mm" },
            "inwardNormal": { "value": [1, 0, 0] },
            "capPotential": { "value": 4, "unit": "kV" },
            "turningDepth": { "expression": "turningDepth", "unit": "mm" }
          }],
          "detector": {
            "planePoint": { "value": [-100, 0, 0], "unit": "mm" },
            "normal": { "value": [1, 0, 0] }
          },
          {{(record is null ? string.Empty : $"\"record\": {record},")}}
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-11,
            "maximumFlightTime": { "value": 1, "unit": "ms" }
          }
        }
        """;

    /// <summary>A thermal point source at the origin in empty space, flying along x to an end plane.</summary>
    private static string Beam(
        string? record,
        string cloud = """{ "ions": 1500, "seed": 20240101, "temperature": { "value": 300.0, "unit": "K" } }""",
        string mode = "trajectory",
        string? spaceCharge = null) => $$"""
        {
          "schemaVersion": "0.26",
          "name": "record-beam",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 1.0, "unit": "V" },
            "cloud": {{cloud}}
          },
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [{{LengthMm}}, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          {{(record is null ? string.Empty : $"\"record\": {record},")}}
          "transport": {
            "mode": "{{mode}}",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }{{(spaceCharge is null ? string.Empty : $", \"spaceCharge\": \"{spaceCharge}\"")}}
          }
        }
        """;

    private string Write(string json, string name = "model")
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Cli("init", _root).ExitCode);
        }

        var path = Path.Combine(_root, "models", name + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Cli("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(exit == 0 && stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");
        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static IReadOnlyList<Core.Errors.EinzelError> Errors(string json)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!;
        return ModelValidator.Validate(document).Errors;
    }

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
