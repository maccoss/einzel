using System.Text.Json;
using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Geometry;
using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a detector may have further planes, and that a flight ends on whichever plane the
/// ion reaches first.
/// </summary>
/// <remarks>
/// <para>
/// A model had one detector plane, and an instrument may detect in more than one place with
/// no electrode standing where the detector is. Every expectation here is geometry in a field
/// that is exactly zero. A point source sends each ion along a straight line from the
/// origin, so the flight of the same cloud with no further plane says, ion by ion, where a
/// second plane must catch it and when: a line that ends at (L, y, z) on the end plane
/// reaches a side plane at height h first exactly when y is above h, at the fraction h / y
/// of the way. None is a number this engine produced and had enshrined.
/// </para>
/// </remarks>
public sealed partial class DetectorPlanesTests(ITestOutputHelper output) : IDisposable
{
    private const double LengthMm = 40.0;
    private const double HeightMm = 3.0;
    private const int Ions = 1500;

    private const string PushedCloud =
        """{ "ions": 120, "seed": 11, "population": 2000, "temperature": { "value": 300.0, "unit": "K" }, "transverseSpread": { "value": 0.2, "unit": "mm" }, "longitudinalSpread": { "value": 0.2, "unit": "mm" } }""";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-detector-planes-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Each ion ends on the plane its own straight line reaches first, where and when the
    /// line says, and an ion that never comes near the further plane flies exactly as it did.
    /// </summary>
    [Fact]
    public void AnIonEndsOnThePlaneItsLineReachesFirst()
    {
        var open = FiguresOfMerit.FlyCloud(Compile(Beam(planes: null)));
        var both = FiguresOfMerit.FlyCloud(Compile(Beam(planes: Side(radius: null))));

        Assert.Equal(Ions, open.Arrived.Count);
        Assert.Equal(Ions, both.Arrived.Count);
        Assert.Empty(both.Losses);

        var onSide = 0;
        var worstPlace = 0.0;
        var worstTime = 0.0;

        for (var i = 0; i < Ions; i++)
        {
            var end = open.Events[i].Position;
            var seen = both.Events[i];

            Assert.Equal("StopConditionMet", seen.Outcome);

            if (end.Y * 1e3 > HeightMm)
            {
                // Reaches the side plane first, at the fraction h / y of its line.
                var fraction = HeightMm * 1e-3 / end.Y;

                Assert.Equal("side", seen.Surface);
                worstPlace = Math.Max(worstPlace, (seen.Position - (end * fraction)).Length / (LengthMm * 1e-3));
                worstTime = Math.Max(
                    worstTime,
                    Math.Abs(seen.TimeSeconds - (open.Events[i].TimeSeconds * fraction)) / open.Events[i].TimeSeconds);
                onSide++;
            }
            else
            {
                // Never reaches it: the same flight, to the bit.
                Assert.Null(seen.Surface);
                Assert.Equal(end, seen.Position);
                Assert.Equal(open.Events[i].TimeSeconds, seen.TimeSeconds);
            }
        }

        output.WriteLine(
            $"{onSide} of {Ions} on the side plane; worst place {worstPlace:E2} of the length, worst time {worstTime:E2}");

        // Both planes took ions, or the test is about one of them.
        Assert.InRange(onSide, Ions / 10, Ions / 2);
        Assert.True(worstPlace < 1e-12, $"an ion ended {worstPlace:E2} of the length from its line");
        Assert.True(worstTime < 1e-12, $"an ion's time is {worstTime:E2} from its line's");

        // The run says where they arrived, by name, and the two add up to the cloud.
        Assert.Equal(onSide, both.ArrivedAt.Single(a => a.Surface == "side").Ions);
        Assert.Equal(Ions - onSide, both.ArrivedAt.Single(a => a.Surface == CompiledModel.DetectorPlaneName).Ions);

        // The packet whose emittance a run reports is the one crossing the detector's own plane.
        Assert.Equal(Ions - onSide, both.AtPlane.Count);
        Assert.All(both.AtPlane, state => Assert.Equal(LengthMm * 1e-3, state.Position.X, 12));
    }

    /// <summary>
    /// A further plane's radius selects among the crossings of that plane, and the ions
    /// outside it are a loss named for the plane.
    /// </summary>
    [Fact]
    public void AFurtherPlanesRadiusSelectsAmongItsOwnCrossings()
    {
        const double RadiusMm = 6.0;

        var unbounded = FiguresOfMerit.FlyCloud(Compile(Beam(planes: Side(radius: null))));
        var bounded = FiguresOfMerit.FlyCloud(Compile(Beam(planes: Side(radius: RadiusMm))));

        // The side plane's point is (10, h, 0) mm, so the offset in its plane is (x - 10, z).
        var crossings = unbounded.Events.Where(e => e.Surface == "side").ToList();
        var inside = crossings.Count(e =>
            Math.Sqrt(Math.Pow(e.Position.X - 0.010, 2) + (e.Position.Z * e.Position.Z)) <= RadiusMm * 1e-3);

        output.WriteLine($"{crossings.Count} crossed the side plane, {inside} inside {RadiusMm} mm of its point");

        Assert.InRange(inside, 1, crossings.Count - 1);
        Assert.Equal(inside, bounded.ArrivedAt.Single(a => a.Surface == "side").Ions);

        var missed = Assert.Single(bounded.Losses);
        Assert.Equal("missed side", missed.Surface);
        Assert.Equal(crossings.Count - inside, missed.Ions);

        // The crossings themselves did not move: a miss still ends the flight on the plane.
        for (var i = 0; i < Ions; i++)
        {
            Assert.Equal(unbounded.Events[i].Position, bounded.Events[i].Position);
            Assert.Equal(unbounded.Events[i].TimeSeconds, bounded.Events[i].TimeSeconds);
        }

        Assert.Equal(
            crossings.Count - inside, bounded.Events.Count(e => e.Outcome == DetectorTally.MissedOutcome));
    }

    /// <summary>
    /// With the ions pushing on each other the packet is flown in lockstep, and a member
    /// still ends on a plane: every member's end lies on one of the two, and both take some.
    /// </summary>
    /// <remarks>
    /// The mutual force bends every line, so there is no line to compare with. What is exact
    /// is where a member may end: on x = L or on y = h, to a rounding, and nowhere between.
    /// A landing estimated along the step from the least of the two distances ends short of
    /// the plane crossed wherever the nearer plane changes inside the step.
    /// </remarks>
    [Fact]
    public void APushedPacketsMembersEndOnAPlane()
    {
        var flight = FiguresOfMerit.FlyCloud(Compile(Beam(
            planes: Side(radius: null),
            cloud: PushedCloud,
            spaceCharge: "direct")));

        var onEnd = 0;
        var onSide = 0;
        var worst = 0.0;

        foreach (var member in flight.Events.Where(e => e.Outcome == "StopConditionMet"))
        {
            var toEnd = Math.Abs((LengthMm * 1e-3) - member.Position.X);
            var toSide = Math.Abs((HeightMm * 1e-3) - member.Position.Y);

            worst = Math.Max(worst, Math.Min(toEnd, toSide) / (LengthMm * 1e-3));

            if (member.Surface == "side")
            {
                Assert.True(toSide <= toEnd);
                onSide++;
            }
            else
            {
                Assert.True(toEnd <= toSide);
                onEnd++;
            }
        }

        output.WriteLine($"{onEnd} on the end plane, {onSide} on the side plane; worst distance from a plane {worst:E2} of the length");

        Assert.Equal(120, onEnd + onSide);
        Assert.InRange(onSide, 5, 115);
        Assert.True(worst < 1e-12, $"a member ended {worst:E2} of the length from either plane");

        // The packet a run takes its emittance from is the one on the detector's own plane.
        Assert.Equal(onEnd, flight.AtPlane.Count);
        Assert.Equal(onSide, flight.ArrivedAt.Single(a => a.Surface == "side").Ions);

        // And a side detector too small to catch them names what it missed, as the
        // independent path does.
        var bounded = FiguresOfMerit.FlyCloud(Compile(Beam(
            planes: Side(radius: 0.01),
            cloud: PushedCloud,
            spaceCharge: "direct")));

        var missed = Assert.Single(bounded.Losses);
        Assert.Equal("missed side", missed.Surface);
        Assert.InRange(missed.Ions, onSide - 2, onSide);
    }

    /// <summary>
    /// One ion aimed at a further plane arrives there, at the distance over its speed, and
    /// the run says which plane the time is to.
    /// </summary>
    [Fact]
    public void ASingleIonThatArrivesAtAFurtherPlaneSaysSo()
    {
        // Launched at 45 degrees: reaches y = 3 mm long before x = 40 mm.
        var path = Write(Beam(planes: Side(radius: null), cloud: null, direction: "[1, 1, 0]", volts: 100.0));
        var run = Run(path);

        var flightUs = run.GetProperty("flightTime").GetProperty("value").GetDouble();

        Assert.Contains(
            run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray(),
            w => w.GetProperty("code").GetString() == DetectorTally.FurtherPlaneCode
                && w.GetProperty("message").GetString()!.Contains("'side'", StringComparison.Ordinal));

        // The control: the same ion along the axis arrives at the detector's own plane and
        // earns no such note.
        var straight = Run(Write(Beam(planes: Side(radius: null), cloud: null, volts: 100.0), "straight"));

        Assert.DoesNotContain(
            straight.GetProperty("flightTime").GetProperty("warnings").EnumerateArray(),
            w => w.GetProperty("code").GetString() == DetectorTally.FurtherPlaneCode);

        // Both ions have the same speed, so the two times are in the ratio of the two paths:
        // h root 2 to the side plane at 45 degrees, L to the end plane along the axis. No
        // constant of nature is needed to say so.
        var straightUs = straight.GetProperty("flightTime").GetProperty("value").GetDouble();
        var ratio = flightUs / straightUs;
        var expected = HeightMm * Math.Sqrt(2.0) / LengthMm;

        output.WriteLine($"{flightUs:R} us to the side plane, {straightUs:R} us to the end plane: ratio {ratio:R} against {expected:R}");

        Assert.True(Math.Abs(ratio - expected) / expected < 1e-12, $"ratio {ratio:R} against {expected:R}");
    }

    /// <summary>
    /// One ion that crosses a further plane outside its radius did not arrive, and the note
    /// names the plane and its radius.
    /// </summary>
    [Fact]
    public void ASingleIonThatMissesAFurtherPlanesRadiusSaysSo()
    {
        // At 45 degrees it crosses y = 3 mm at x = 3 mm, 7 mm from the side plane's point.
        var run = Run(Write(Beam(planes: Side(radius: 2.0), cloud: null, direction: "[1, 1, 0]", volts: 100.0)));

        Assert.Equal(DetectorTally.MissedOutcome, run.GetProperty("outcome").GetString());

        var note = run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray()
            .Single(w => w.GetProperty("code").GetString() == DetectorTally.MissedCode)
            .GetProperty("message").GetString()!;

        Assert.Contains("'side'", note, StringComparison.Ordinal);
        Assert.Contains("7 mm", note, StringComparison.Ordinal);
        Assert.Contains("radius of 2 mm", note, StringComparison.Ordinal);
    }

    /// <summary>A cloud's run reports where its ions arrived, through the command line.</summary>
    [Fact]
    public void TheRunReportsEachPlanesArrivals()
    {
        var run = Run(Write(Beam(planes: Side(radius: null))));
        var ensemble = run.GetProperty("ensemble");

        var at = ensemble.GetProperty("arrivedAt").EnumerateArray()
            .ToDictionary(a => a.GetProperty("surface").GetString()!, a => a.GetProperty("ions").GetInt32());

        Assert.Equal(2, at.Count);
        Assert.Equal(Ions, at["side"] + at[CompiledModel.DetectorPlaneName]);
        Assert.Equal(Ions, ensemble.GetProperty("arrived").GetInt32());
        Assert.Equal(1.0, ensemble.GetProperty("transmission").GetProperty("value").GetDouble());

        // A model with no further plane and no collector lists nothing, as before.
        var plain = Run(Write(Beam(planes: null), "plain")).GetProperty("ensemble");
        Assert.False(plain.TryGetProperty("arrivedAt", out _));
    }

    /// <summary>
    /// A further plane with no radius says when it counted ions outside the shadow of the
    /// instrument, with the shadow cast along that plane's own normal.
    /// </summary>
    /// <remarks>
    /// The detector's own plane is a side wall here, with a radius, and the further plane is
    /// the end of the flight half a meter on with none. The solved domain is 10 mm tall and
    /// the box grows to hold the side wall's point at 60 mm, so an ion that ends on the end
    /// plane below y = -5 mm landed where nothing the model solves is upstream along x. The
    /// count is taken from the ledger of the same flight.
    /// </remarks>
    [Fact]
    public void AnUnboundedFurtherPlaneCountsWhatLandedBeyondTheInstrument()
    {
        var flight = FiguresOfMerit.FlyCloud(Compile(Shadowed()));

        var beyond = flight.Events.Count(e => e.Surface == "end" && e.Position.Y < -0.005);
        var warning = Assert.Single(flight.DetectorWarnings);

        output.WriteLine(warning.Message);

        Assert.InRange(beyond, 20, 1000);
        Assert.Equal(DetectorTally.BeyondCode, warning.Code);
        Assert.StartsWith(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{beyond} of {flight.Arrived.Count} counted"),
            warning.Message,
            StringComparison.Ordinal);
    }

    /// <summary>What a further plane may not be, each refused at the key that is wrong.</summary>
    [Theory]
    [InlineData("""[ { "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] } } ]""", "/detector/planes/0/name")]
    [InlineData("""[ { "name": " ", "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] } } ]""", "/detector/planes/0/name")]
    [InlineData("""[ { "name": "the detector plane", "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] } } ]""", "/detector/planes/0/name")]
    [InlineData("""[ { "name": "a", "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] } }, { "name": "a", "planePoint": { "value": [10, -3, 0], "unit": "mm" }, "normal": { "value": [0, 1, 0] } } ]""", "/detector/planes/1/name")]
    [InlineData("""[ { "name": "side", "normal": { "value": [0, -1, 0] } } ]""", "/detector/planes/0/planePoint")]
    [InlineData("""[ { "name": "side", "planePoint": { "value": [10, 3, 0], "unit": "mm" } } ]""", "/detector/planes/0/normal")]
    [InlineData("""[ { "name": "side", "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] }, "radius": { "value": 0, "unit": "mm" } } ]""", "/detector/planes/0/radius")]
    [InlineData("""[ { "name": "side", "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] }, "radius": { "value": 2, "unit": "V" } } ]""", "/detector/planes/0/radius")]
    public void AFurtherPlaneThatCannotBeUsedIsRefused(string planes, string path)
    {
        var errors = Errors(Beam(planes));

        Assert.Contains(errors, e => e.Path == path);
    }

    /// <summary>
    /// The source starts on the flight side of every plane, and not on a further one: a
    /// flight would otherwise be over before it began.
    /// </summary>
    [Theory]
    [InlineData("[10, -3, 0]", "[0, -1, 0]")]
    [InlineData("[10, 0, 0]", "[0, -1, 0]")]
    public void ASourceBehindOrOnAFurtherPlaneIsRefused(string point, string normal)
    {
        var planes = $$"""[ { "name": "side", "planePoint": { "value": {{point}}, "unit": "mm" }, "normal": { "value": {{normal}} } } ]""";
        var errors = Errors(Beam(planes));

        var error = Assert.Single(errors);
        Assert.Equal("/source/position", error.Path);
        Assert.Contains("'side'", error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>A further plane may not share a name with an electrode.</summary>
    [Fact]
    public void AFurtherPlaneNamedAsAnElectrodeIsRefused()
    {
        var errors = Errors(Shadowed(endName: "stub"));

        Assert.Contains(errors, e => e.Path == "/detector/planes/0/name"
            && e.Constraint.Contains("electrode", StringComparison.Ordinal));
    }

    /// <summary>A run that steps a density collects on one face, so further planes are refused there.</summary>
    [Fact]
    public void ADensityRunRefusesFurtherPlanes()
    {
        var errors = Errors(Beam(Side(radius: null), mode: "diffusion"));

        Assert.Contains(errors, e => e.Path == "/detector/planes");
    }

    /// <summary>A stage may not resize a further plane's detector, as it may not the detector's own.</summary>
    [Fact]
    public void AStageThatResizesAFurtherPlanesRadiusIsRefused()
    {
        var planes = """[ { "name": "side", "planePoint": { "value": [10, 3, 0], "unit": "mm" }, "normal": { "value": [0, -1, 0] }, "radius": { "expression": "aperture", "unit": "mm" } } ]""";
        const string Parameters = """
            "parameters": { "aperture": { "value": 2.0, "unit": "mm", "minimum": 0.1, "maximum": 10.0 } },
            """;

        string Sequenced(double apertureMm) => Beam(
            planes,
            parameters: Parameters,
            sequence: $$"""
                "sequence": [
                  { "name": "hold", "duration": { "value": 1.0, "unit": "us" } },
                  { "name": "open", "duration": { "value": 1.0, "unit": "us" }, "set": { "aperture": { "value": {{apertureMm}}, "unit": "mm" } } }
                ],
                """);

        var errors = Errors(Sequenced(0.5));

        Assert.Contains(errors, e => e.Path == "/sequence/1"
            && e.Constraint.Contains("/detector/planes/0/radius", StringComparison.Ordinal));

        // The control: a stage that sets the same value changes nothing and validates.
        Assert.Empty(Errors(Sequenced(2.0)));
    }

    /// <summary>The mode comparison counts arrivals at one plane on both sides, or not at all.</summary>
    [Fact]
    public void AComparisonOfModesRefusesFurtherPlanes()
    {
        var (exit, stdout, stderr) = Cli("compare", Write(Beam(planes: Side(radius: null))), "--json");

        Assert.NotEqual(0, exit);
        Assert.Contains("/detector/planes", stdout + stderr, StringComparison.Ordinal);
    }

    /// <summary>A drawn path that ends on a further plane is drawn as arrived.</summary>
    [Fact]
    public void TheViewportLabelsAFurtherPlanesArrivalAsArrived()
    {
        var both = ViewportCommand.Execute(Write(Beam(planes: Side(radius: null))));
        var bounded = ViewportCommand.Execute(Write(Beam(planes: Side(radius: 0.05)), "bounded"));

        Assert.All(both.Trajectories, t => Assert.Equal("arrived", t.Fate));

        // With a side detector a twentieth of a millimeter across, the paths that reach that
        // plane miss it, and the fate names the plane.
        Assert.Contains(bounded.Trajectories, t => t.Fate == "missed side");
    }

    /// <summary>The schema carries the planes, by reflection.</summary>
    [Fact]
    public void TheSchemaCarriesTheFurtherPlanes()
    {
        var (exit, stdout, _) = Cli("schema");

        Assert.Equal(0, exit);
        Assert.Contains("\"planes\"", stdout, StringComparison.Ordinal);
        Assert.Contains("further detector planes", stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every flight asks one function for its stop surface: no source file builds the
    /// distance to the detector plane for itself.
    /// </summary>
    /// <remarks>
    /// Ten sites each wrote the signed distance to the one plane out by hand. A site that
    /// kept its own copy would now fly straight through a further plane and say nothing, so
    /// the normal is read only where it has to be: where it is compiled and validated,
    /// where the surface is made, where arrivals are told apart, where the density's
    /// collecting face is found, where a density is given a region that ends at that face,
    /// where the plane is handed to a drawing and drawn, where a new recording plane is
    /// set parallel to it, where the detector itself is turned, and where a figure of the
    /// place an ion lands is left out along the way the detector faces.
    /// </remarks>
    [Fact]
    public void NoFlightBuildsItsOwnDetectorSurface()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "CompiledModel.cs", "ModelValidator.cs", "DetectorSurface.cs", "DetectorTally.cs",
            "DiffusionRun.cs", "ModelSettings.cs", "ViewportCommand.cs", "ViewportPicture.cs",
            "PlaneCommand.cs", "PlaceCommand.cs", "FiguresOfMerit.cs",
        };

        var root = RepositoryRoot();
        var readers = Directory
            .EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => DetectorNormalRead().IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName)
            .ToList();

        // The scan found the files it is about, or it found nothing and proves nothing.
        Assert.Contains("DetectorSurface.cs", readers);
        Assert.All(readers, file => Assert.Contains(file!, allowed));
    }

    [GeneratedRegex(@"\bDetectorNormal\b")]
    private static partial Regex DetectorNormalRead();

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SPEC.md")))
            {
                return directory.FullName;
            }
        }

        throw new FileNotFoundException("SPEC.md is not above the test binary");
    }

    private static string Side(double? radius) =>
        "[ { \"name\": \"side\", \"planePoint\": { \"value\": [10, " + HeightMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
        + ", 0], \"unit\": \"mm\" }, \"normal\": { \"value\": [0, -1, 0] }"
        + (radius is { } r
            ? ", \"radius\": { \"value\": " + r.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", \"unit\": \"mm\" }"
            : string.Empty)
        + " } ]";

    /// <summary>
    /// A thermal point source at the origin in empty space, flying along x to an end plane,
    /// with whatever further planes are asked for.
    /// </summary>
    private static string Beam(
        string? planes,
        string? cloud = """{ "ions": 1500, "seed": 20240101, "temperature": { "value": 300.0, "unit": "K" } }""",
        string direction = "[1, 0, 0]",
        double volts = 1.0,
        string mode = "trajectory",
        string? spaceCharge = null,
        string parameters = "",
        string sequence = "") => $$"""
        {
          "schemaVersion": "0.24",
          "name": "detector-planes",
          {{parameters}}
          {{sequence}}
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": {{direction}} },
            "accelerationPotential": { "value": {{volts}}, "unit": "V" }{{(cloud is null ? string.Empty : $", \"cloud\": {cloud}")}}
          },
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [{{LengthMm}}, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }{{(planes is null ? string.Empty : $", \"planes\": {planes}")}}
          },
          "transport": {
            "mode": "{{mode}}",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }{{(spaceCharge is null ? string.Empty : $", \"spaceCharge\": \"{spaceCharge}\"")}}
          }
        }
        """;

    /// <summary>
    /// A thermal source inside a grounded cross-section, with the detector's own plane a
    /// bounded side wall and the end of the flight a further plane with no radius.
    /// </summary>
    private static string Shadowed(string endName = "end") => $$"""
        {
          "schemaVersion": "0.24",
          "name": "detector-planes-shadow",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [-15.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 100.0, "unit": "V" },
            "cloud": { "ions": 2000, "seed": 20240101, "temperature": { "value": 300.0, "unit": "K" } }
          },
          "fields": [{
            "type": "solved2d",
            "solve": {
              "minX": { "value": -20, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
              "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
              "cellSize": { "value": 0.5, "unit": "mm" },
              "boundaryIsDiscontinuous": false,
              "electrodes": [
                { "name": "stub", "shape": "rectangle",
                  "minX": { "value": -19.5, "unit": "mm" }, "maxX": { "value": -18.5, "unit": "mm" },
                  "minY": { "value": 3.25, "unit": "mm" }, "maxY": { "value": 4.25, "unit": "mm" },
                  "potential": { "value": 0, "unit": "V" } }
              ]
            }
          }],
          "detector": {
            "planePoint": { "value": [0.0, 60.0, 0.0], "unit": "mm" },
            "normal": { "value": [0, -1, 0] },
            "radius": { "value": 1000.0, "unit": "mm" },
            "planes": [ { "name": "{{endName}}", "planePoint": { "value": [500.0, 0.0, 0.0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } } ]
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }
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

    private static CompiledModel Compile(string json)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!;
        var (model, errors) = ModelValidator.Validate(document);

        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => $"{e.Path}: {e.Constraint}")));
        return model!;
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
