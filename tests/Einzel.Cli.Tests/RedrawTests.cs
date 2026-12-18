using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A window's redraw, as the shell makes it - <see cref="ViewportCommand"/> inside a session's
/// <see cref="HeldSolves"/> - draws the picture a fresh draw of the same document draws, and
/// asks the geometry again only when the geometry has changed.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is a control: the picture drawn with nothing held, by the same command,
/// of the same file. Whether a geometry was meshed and whether a surface was extracted are
/// counts (<see cref="PhaseClock"/>), which do not depend on the machine.
/// </para>
/// </remarks>
public sealed class RedrawTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-redraw", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    public static TheoryData<string, string, string, string, string, string> Models() => new()
    {
        { "einzel-lens", "template", "centerPotential", "350;410;-120;275", "gap", "0.001" },
        { "rectilinear-trap", "template", "pushPotential", "900;640;1210;333", "plateThickness", "0.001" },
        { "parallel-plate-gap-3d", "example", "appliedVolts", "640;-75;1300;420", "gap", "0.001" },
        { "quadrupole-rf", "template", "rfAmplitude", "350;410;120;275", "inscribedRadius", "0.001" },
    };

    /// <summary>
    /// The first draw in a session, and a redraw with nothing edited, are the fresh picture to
    /// the last character; and the redraw asks the geometry nothing.
    /// </summary>
    /// <remarks>
    /// To the last character, because a problem that is exactly one already solved is answered
    /// with that solution and not with a sum that comes to it. The one difference allowed is
    /// the line saying the field was held.
    /// </remarks>
    [Theory]
    [MemberData(nameof(Models))]
    public void ARedrawWithNothingEditedIsTheFreshPicture(
        string name, string kind, string voltage, string voltages, string length, string by)
    {
        _ = (voltage, voltages, length, by);

        var path = New(name, kind);
        var fresh = Picture(ViewportCommand.Execute(path));
        var held = new HeldSolves();

        var (first, firstPhases) = Draw(path, held);

        Assert.Equal(fresh, Picture(first));
        Assert.True(firstPhases.Count("mask-build") >= 1);

        var (again, phases) = Draw(path, held);

        Assert.Contains(again.Warnings, w => w.Code == "field.reused");
        Assert.Equal(fresh, Picture(again, withoutReuse: true));

        Assert.Equal(0, phases.Count("mask-build"));
        Assert.Equal(0, phases.Count("surface-extracted"));
        Assert.Equal(0, phases.Count("continuation-built"));
        Assert.Equal(0, phases.Count("beside-node-plane"));
        Assert.Equal(0, held.Solved - firstPhases.Count("solve"));
    }

    /// <summary>
    /// Redraws after voltage edits ask the geometry nothing - it is meshed once in the session
    /// however many there are - and each is the fresh picture of the edited model: the same
    /// surfaces, and every path ending where a fresh draw's ends.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public void AVoltageRedrawAsksTheGeometryNothingAndIsTheFreshPicture(
        string name, string kind, string voltage, string voltages, string length, string by)
    {
        _ = (length, by);

        var path = New(name, kind);
        var held = new HeldSolves();

        var (_, firstPhases) = Draw(path, held);
        var meshed = firstPhases.Count("mask-build");

        Assert.True(meshed >= 1);

        foreach (var value in voltages.Split(';'))
        {
            Set(path, voltage, value);

            var (redrawn, phases) = Draw(path, held);

            Assert.Equal(0, phases.Count("mask-build"));
            Assert.Equal(0, phases.Count("surface-extracted"));

            // With nothing held the same file is meshed, every time.
            ViewportOutcome fresh;

            using (PhaseClock.Read(out var alone))
            {
                fresh = ViewportCommand.Execute(path);

                Assert.Equal(firstPhases.Count("mask"), alone.Count("mask-build"));
            }

            Assert.DoesNotContain(fresh.Warnings, w => w.Code == "field.reused");

            // What does not come from the field is the same: the surfaces and what they
            // hold, how many paths and how each ended.
            SameSurfaces(fresh.Conductors, redrawn.Conductors);
            Assert.Equal(fresh.Trajectories.Count, redrawn.Trajectories.Count);
            Assert.NotEmpty(fresh.Trajectories);

            var worst = 0.0;
            var otherwise = 0;

            for (var k = 0; k < fresh.Trajectories.Count; k++)
            {
                var a = fresh.Trajectories[k];
                var b = redrawn.Trajectories[k];

                // An ion that passes an edge by less than the two fields differ ends on the
                // other side of it: counted, and held to a thousandth of the bundle below.
                if (a.Fate != b.Fate)
                {
                    otherwise++;
                    continue;
                }

                Assert.Equal(a.End, b.End);

                for (var axis = 0; axis < 3; axis++)
                {
                    worst = Math.Max(worst, Math.Abs(a.PointsMm[^1][axis] - b.PointsMm[^1][axis]));
                }
            }

            output.WriteLine(
                $"{name}, {voltage} = {value}: {fresh.Trajectories.Count} paths end within {worst:E2} mm of a fresh draw's, "
                + $"{otherwise} ending otherwise");

            Assert.True(
                otherwise * 1000 <= fresh.Trajectories.Count,
                $"{otherwise} of {fresh.Trajectories.Count} paths end otherwise than in a fresh draw");

            // A field added up from held ones is within the solve's tolerance of a fresh one,
            // not its bits; a micrometer on instruments tens of millimeters long.
            Assert.True(worst <= 1e-3, $"a path ends {worst} mm from where a fresh draw's does");
        }
    }

    /// <summary>
    /// A redraw after an electrode has moved a micrometer is not answered from what is held:
    /// the geometry is meshed again, and the picture is the fresh one to the last character.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public void AGeometryRedrawIsMeshedAgainAndIsTheFreshPicture(
        string name, string kind, string voltage, string voltages, string length, string by)
    {
        _ = (voltage, voltages);

        var path = New(name, kind);
        var held = new HeldSolves();

        var (_, firstPhases) = Draw(path, held);

        var declared = Parameter(path, length);

        Set(path, length, (declared + double.Parse(by, CultureInfo.InvariantCulture)).ToString("R", CultureInfo.InvariantCulture));

        var (redrawn, phases) = Draw(path, held);

        Assert.Equal(firstPhases.Count("mask-build"), phases.Count("mask-build"));
        Assert.DoesNotContain(redrawn.Warnings, w => w.Code == "field.reused");
        Assert.Equal(Picture(ViewportCommand.Execute(path)), Picture(redrawn));

        // And back: the first geometry is still held.
        Set(path, length, declared.ToString("R", CultureInfo.InvariantCulture));

        var (back, backPhases) = Draw(path, held);

        Assert.Equal(0, backPhases.Count("mask-build"));
        Assert.Equal(Picture(ViewportCommand.Execute(path)), Picture(back, withoutReuse: true));
    }

    /// <summary>Each drawn ion ends exactly where the run's ion of that index ends.</summary>
    /// <remarks>
    /// The drawn path is recorded on the one flight the run's ion is, so its end is that
    /// flight's final state: in a field where the ion's time runs out between two samples, in
    /// a gas, in a driven field with each ion born at its own time, and through a solved lens.
    /// </remarks>
    [Theory]
    [InlineData("vacuum-field")]
    [InlineData("gas")]
    [InlineData("gas-field")]
    [InlineData("driven-births")]
    [InlineData("lens")]
    public void EachDrawnIonEndsWhereTheRunsIonEnds(string which)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, which + ".json");

        File.WriteAllText(path, Flown(which));

        var validation = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, _root);

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        var flown = FiguresOfMerit.FlyCloud(validation.Model!).Events;

        foreach (var samples in new[] { 256, 7 })
        {
            var drawn = ViewportCommand.Execute(path, samplesPerPath: samples).Trajectories;

            Assert.Equal(flown.Count, drawn.Count);
            Assert.True(flown.Count >= 6);

            for (var index = 0; index < flown.Count; index++)
            {
                var end = flown[index].Position;
                var last = drawn[index].PointsMm[^1];

                Assert.Equal(end.X * 1e3, last[0]);
                Assert.Equal(end.Y * 1e3, last[1]);
                Assert.Equal(end.Z * 1e3, last[2]);
            }
        }

        // The ions are not one ion: a picture that drew member zero every time would end
        // every path in one place.
        Assert.True(flown.Select(e => e.Position).Distinct().Count() > flown.Count / 2);
    }

    /// <summary>
    /// A path is drawn in about the points asked for, in time order, each a state of the
    /// flight: a field-free flight's every point lies on the straight line it flew.
    /// </summary>
    [Fact]
    public void ADrawnPathHasAboutThePointsAskedForInFlightOrder()
    {
        var path = New("einzel-lens", "template");

        foreach (var samples in new[] { 16, 64, 256 })
        {
            var drawn = ViewportCommand.Execute(path, samplesPerPath: samples).Trajectories.Single();

            output.WriteLine($"{samples} samples asked for, {drawn.PointsMm.Count} points drawn");

            // The flight's length over the samples is the least spacing, and a gap is at most
            // a quarter longer, so between four fifths of the samples and a few forced points
            // more than them.
            Assert.InRange(drawn.PointsMm.Count, (4 * samples / 5) - 1, samples + 8);

            for (var k = 1; k < drawn.PointsMm.Count; k++)
            {
                // The beam flies along +x and does not turn round in a lens.
                Assert.True(drawn.PointsMm[k][0] > drawn.PointsMm[k - 1][0]);
            }
        }
    }

    /// <summary>
    /// The same electrodes holding the same potentials, drawn as the same triangles. A
    /// cross-section's electrodes are drawn as far along z as the ions reach, so their
    /// vertices follow the paths to the paths' tolerance; a volume's are the same numbers.
    /// </summary>
    private static void SameSurfaces(IReadOnlyList<ConductorSurface> fresh, IReadOnlyList<ConductorSurface> redrawn)
    {
        Assert.Equal(fresh.Count, redrawn.Count);
        Assert.NotEmpty(fresh);

        for (var k = 0; k < fresh.Count; k++)
        {
            Assert.Equal(fresh[k].Name, redrawn[k].Name);
            Assert.Equal(fresh[k].PotentialVolts, redrawn[k].PotentialVolts);
            Assert.Equal(fresh[k].DriveAmplitudeVolts, redrawn[k].DriveAmplitudeVolts);
            Assert.Equal(fresh[k].Triangles, redrawn[k].Triangles);
            Assert.Equal(fresh[k].VerticesMm.Count, redrawn[k].VerticesMm.Count);

            for (var v = 0; v < fresh[k].VerticesMm.Count; v++)
            {
                Assert.Equal(fresh[k].VerticesMm[v], redrawn[k].VerticesMm[v], 3);
            }
        }
    }

    private string New(string name, string kind)
    {
        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Program.Main(["init", _root]));
        }

        var path = Path.Combine(_root, "models", $"{name}-{Guid.NewGuid().ToString("N")[..6]}.json");

        Assert.Equal(0, Program.Main(["new", path, kind == "template" ? "--from-template" : "--from-example", name]));

        return path;
    }

    private static void Set(string path, string parameter, string value) =>
        Assert.Equal(0, Program.Main(["outline", path, "--set", $"{parameter}={value}"]));

    private static double Parameter(string path, string name) =>
        JsonNode.Parse(File.ReadAllText(path))!["parameters"]![name]!["value"]!.GetValue<double>();

    private static (ViewportOutcome Outcome, PhaseClock.Reading Phases) Draw(string path, HeldSolves held)
    {
        using var reading = PhaseClock.Read(out var phases);
        using var session = held.Begin();

        return (ViewportCommand.Execute(path), phases);
    }

    /// <summary>The whole outcome as a document, optionally less the line saying the field was held.</summary>
    private static string Picture(ViewportOutcome outcome, bool withoutReuse = false) =>
        CommandJson.Write(
            withoutReuse
                ? outcome with { Warnings = [.. outcome.Warnings.Where(w => w.Code != "field.reused")] }
                : outcome);

    private static string Flown(string which)
    {
        const string gas = """
            , "gas": { "model": "langevin", "pressure": { "value": 0.01, "unit": "mbar" }, "temperature": { "value": 300.0, "unit": "K" }, "mass": { "value": 28.0134, "unit": "Da" }, "polarizability": { "value": 1.7403e-30, "unit": "m^3" } }
            """;

        const string uniform = """{ "type": "uniform", "field": { "value": [10.0, 5.0, 0.0], "unit": "V/m" } }""";

        return which switch
        {
            // A weak field and a far detector: the ions are still flying when their time is up.
            "vacuum-field" => Beam(uniform, string.Empty),
            "gas" => Beam("""{ "type": "fieldFree" }""", gas),
            "gas-field" => Beam(uniform, gas),
            "driven-births" => """
                {
                  "schemaVersion": "0.28",
                  "name": "redraw-guide",
                  "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
                  "source": {
                    "position": { "value": [0.4, -0.25, 0.0], "unit": "mm" },
                    "direction": { "value": [0, 0, 1] },
                    "accelerationPotential": { "value": 5.0, "unit": "V" },
                    "cloud": { "ions": 24, "seed": 11, "temperature": { "value": 300.0, "unit": "K" }, "birthWindow": { "value": 1.0, "unit": "us" } }
                  },
                  "fields": [
                    {
                      "type": "idealQuadrupoleRf",
                      "directPotential": { "value": 4.0, "unit": "V" },
                      "driveAmplitude": { "value": 150.0, "unit": "V" },
                      "driveFrequency": { "value": 1.0, "unit": "MHz" },
                      "inscribedRadius": { "value": 4.0, "unit": "mm" }
                    }
                  ],
                  "detector": {
                    "planePoint": { "value": [0.0, 0.0, 20.0], "unit": "mm" },
                    "normal": { "value": [0, 0, -1] }
                  },
                  "transport": {
                    "mode": "trajectory",
                    "relativeTolerance": 1e-10,
                    "maximumFlightTime": { "value": 100.0, "unit": "us" }
                  }
                }
                """,
            "lens" => Lens(),
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };
    }

    private static string Lens()
    {
        var document = JsonNode.Parse(Library.DeviceTemplates.Read("einzel-lens"))!;

        document["source"]!["cloud"] = JsonSerializer.SerializeToNode(new
        {
            ions = 12,
            seed = 3,
            temperature = new { value = 300.0, unit = "K" },
            transverseSpread = new { value = 1.5, unit = "mm" },
        });

        return document.ToJsonString();
    }

    private static string Beam(string field, string transport) => $$"""
        {
          "schemaVersion": "0.28",
          "name": "redraw-beam",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 1.0, "unit": "V" },
            "cloud": { "ions": 12, "seed": 9, "temperature": { "value": 300.0, "unit": "K" } }
          },
          "fields": [ {{field}} ],
          "detector": {
            "planePoint": { "value": [4000.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 300.0, "unit": "us" }{{transport}}
          }
        }
        """;
}
