using Einzel.Commands;
using Einzel.Transport.Integration;

namespace Einzel.Cli.Tests;

/// <summary>What each named view of an instrument looks at.</summary>
/// <remarks>
/// Every earlier test of a view asked it for a matrix and compared pictures made with that
/// matrix, so all of them passed while "top" looked at an instrument from underneath.
/// </remarks>
public sealed class NamedViewTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("einzel-views-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>A higher point is nearer the eye than a lower one, from above and to the side.</summary>
    [Theory]
    [InlineData("top")]
    [InlineData("iso")]
    public void TheseViewsLookDownOnTheInstrument(string view)
    {
        var (azimuth, elevation) = ViewportPicture.Views[view];

        Assert.True(Depth(azimuth, elevation, (0, 10, 0)) < Depth(azimuth, elevation, (0, -10, 0)));
    }

    /// <summary>The picture itself: of a roof over a floor, looking down shows the roof.</summary>
    [Fact]
    public void FromTheTopARoofHidesTheFloorUnderIt()
    {
        var scene = ViewportCommand.Execute(TwoPlates(alongZ: false));
        var (azimuth, elevation) = ViewportPicture.Views["top"];
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix(1.5);

        double Nearest(string name) => scene.Conductors.Where(c => c.Name == name)
            .SelectMany(c => Enumerable.Range(0, c.VerticesMm.Count / 3)
                .Select(i => ClipDepth(matrix, c.VerticesMm[3 * i], c.VerticesMm[(3 * i) + 1], c.VerticesMm[(3 * i) + 2])))
            .Min();

        Assert.True(Nearest("roof") < Nearest("floor"));
    }

    /// <summary>
    /// Side shows an instrument's length left to right and End shows none of it, whichever axis
    /// it is built along; Top and Iso look down on it either way.
    /// </summary>
    [Theory]
    [InlineData(false, 'x')]
    [InlineData(true, 'z')]
    public void SideShowsTheLengthOfTheInstrument(bool alongZ, char along)
    {
        var scene = ViewportCommand.Execute(TwoPlates(alongZ));
        var views = ViewportPicture.ViewsFor(scene);

        Assert.Equal(along, views.Along);

        (double, double, double) length = alongZ ? (0, 0, 1) : (1, 0, 0);

        Assert.Equal(1.0, Across(views.Side, length), 1e-12);
        Assert.Equal(1.0, Across(views.Top, length), 1e-12);
        Assert.True(Across(views.Iso, length) > 0.8);
        Assert.Equal(0.0, Across(views.End, length), 1e-12);
        Assert.Equal(1.0, Up(views.Side, (0, 1, 0)), 1e-12);
        Assert.Equal(1.0, Up(views.End, (0, 1, 0)), 1e-12);

        foreach (var (azimuth, elevation) in new[] { views.Top, views.Iso })
        {
            Assert.True(Depth(azimuth, elevation, (0, 10, 0)) < Depth(azimuth, elevation, (0, -10, 0)));
        }
    }

    /// <summary>One thin electrode the ions fly through is wider than it is long, and is seen from the side all the same.</summary>
    [Theory]
    [InlineData("empty-round-box", "ringSizeX=1")]
    [InlineData("empty-3d-box", "plateSizeX=1")]
    public void AThinElectrodeDoesNotSayWhichWayTheInstrumentRuns(string template, string thin)
    {
        var path = Path.Combine(_directory, template + ".json");
        ProjectCommands.New(path, "template", template);
        Assert.Equal(0, Program.Main(["outline", path, "--set", thin]));

        Assert.Equal('x', ViewportPicture.ViewsFor(ViewportCommand.Execute(path)).Along);
    }

    /// <summary>One whose ions stay in the middle is as wide as it is high, and that is not a length either.</summary>
    [Fact]
    public void ATrapTurnedAboutXIsSeenFromTheSideOfIt()
    {
        var path = Path.Combine(_directory, "held.json");
        ProjectCommands.New(path, "example", "paul-trap-held");

        Assert.Equal('x', ViewportPicture.ViewsFor(ViewportCommand.Execute(path)).Along);
    }

    /// <summary>A cross-section's drawn depth is not its length.</summary>
    [Fact]
    public void ACrossSectionRunsAlongXHoweverDeepItIsDrawn()
    {
        var path = Path.Combine(_directory, "trap.json");
        ProjectCommands.New(path, "template", "rectilinear-trap");

        var scene = ViewportCommand.Execute(path);

        // Drawn ten times as deep, which says nothing about the instrument.
        var deep = scene with
        {
            Conductors = [.. scene.Conductors.Select(c => c with
            {
                VerticesMm = [.. c.VerticesMm.Select((v, i) => i % 3 == 2 ? 10 * v : v)],
            })],
        };

        Assert.All(deep.Conductors, c => Assert.NotEmpty(c.RimsMm));
        Assert.Equal('x', ViewportPicture.ViewsFor(deep).Along);
    }

    /// <summary>
    /// A flight the integrator gave up on is told from one whose time ran out, though both are
    /// drawn as unfinished.
    /// </summary>
    [Theory]
    [InlineData(TrajectoryOutcome.StopConditionMet, true, PathEnd.Arrived, false)]
    [InlineData(TrajectoryOutcome.StopConditionMet, false, PathEnd.Lost, false)]
    [InlineData(TrajectoryOutcome.StruckElectrode, true, PathEnd.Arrived, false)]
    [InlineData(TrajectoryOutcome.StruckElectrode, false, PathEnd.Lost, false)]
    [InlineData(TrajectoryOutcome.MaximumFlightTimeReached, false, PathEnd.Unfinished, false)]
    [InlineData(TrajectoryOutcome.MaximumStepsExceeded, false, PathEnd.Unfinished, true)]
    [InlineData(TrajectoryOutcome.StepSizeUnderflow, false, PathEnd.Unfinished, true)]
    public void AFlightGivenUpOnIsToldFromOneOutOfTime(TrajectoryOutcome outcome, bool arrived, PathEnd end, bool gaveUp) =>
        Assert.Equal((end, gaveUp), ViewportCommand.EndOf(outcome, arrived));

    /// <summary>Every ending there is has a row above.</summary>
    [Fact]
    public void EveryEndingIsCovered() => Assert.Equal(5, Enum.GetValues<TrajectoryOutcome>().Length);

    private static double Across((double Azimuth, double Elevation) view, (double X, double Y, double Z) of) =>
        On(view, of, 0);

    private static double Up((double Azimuth, double Elevation) view, (double X, double Y, double Z) of) =>
        On(view, of, 1);

    // How far a unit step moves on the screen, in millimeters, from the frame's own matrix.
    private static double On((double Azimuth, double Elevation) view, (double X, double Y, double Z) of, int row)
    {
        var frame = new Framing((0, 0, 0), 100, 100, 200, view.Azimuth, view.Elevation);
        var m = frame.Matrix(1.0);

        var a = Clip(m, 0, 0, 0)[row];
        var b = Clip(m, of.X, of.Y, of.Z)[row];
        var scale = 1.0 / Clip(new Framing((0, 0, 0), 100, 100, 200, 0, 0).Matrix(1.0), 1, 0, 0)[0];

        return (b - a) * scale;
    }

    private static double Depth(double azimuth, double elevation, (double X, double Y, double Z) p) =>
        ClipDepth(new Framing((0, 0, 0), 100, 100, 200, azimuth, elevation).Matrix(1.0), p.X, p.Y, p.Z);

    private static double ClipDepth(IReadOnlyList<double> m, double x, double y, double z) => Clip(m, x, y, z)[2];

    private static double[] Clip(IReadOnlyList<double> m, double x, double y, double z) =>
        [.. Enumerable.Range(0, 3).Select(r => (m[r] * x) + (m[r + 4] * y) + (m[r + 8] * z) + m[r + 12])];

    private string TwoPlates(bool alongZ) => TwoPlates(_directory, alongZ);

    /// <summary>A roof and a floor either side of a straight flight, all grounded.</summary>
    internal static string TwoPlates(string directory, bool alongZ)
    {
        var (x, z) = alongZ ? ((-8.3, 8.3), (10.3, 50.3)) : ((10.3, 50.3), (-8.3, 8.3));
        var (bx, bz) = alongZ ? ((-16, 16), (0, 64)) : ((0, 64), (-16, 16));
        var direction = alongZ ? "[0, 0, 1]" : "[1, 0, 0]";
        var detector = alongZ ? "[0, 0, 62]" : "[62, 0, 0]";
        var back = alongZ ? "[0, 0, -1]" : "[-1, 0, 0]";

        string Mm(FormattableString value) =>
            "{ \"value\": " + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", \"unit\": \"mm\" }";

        string Plate(string name, double low) => $$"""
            { "name": "{{name}}", "shape": "box",
              "minX": {{Mm($"{x.Item1}")}}, "maxX": {{Mm($"{x.Item2}")}},
              "minY": {{Mm($"{low}")}}, "maxY": {{Mm($"{low + 2}")}},
              "minZ": {{Mm($"{z.Item1}")}}, "maxZ": {{Mm($"{z.Item2}")}},
              "potential": { "value": 0, "unit": "V" } }
            """;

        var path = Path.Combine(directory, "plates.json");

        File.WriteAllText(path, $$"""
            { "schemaVersion": "0.35", "name": "plates",
              "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
              "source": { "position": { "value": [{{(alongZ ? "0, 0, 2" : "2, 0, 0")}}], "unit": "mm" },
                "direction": { "value": {{direction}} }, "accelerationPotential": { "value": 100, "unit": "V" } },
              "detector": { "planePoint": { "value": {{detector}}, "unit": "mm" }, "normal": { "value": {{back}} } },
              "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 50, "unit": "us" } },
              "fields": [ { "type": "solved3d", "solve3d": {
                "minX": {{Mm($"{bx.Item1}")}}, "maxX": {{Mm($"{bx.Item2}")}}, "minY": {{Mm($"{-16}")}}, "maxY": {{Mm($"{16}")}},
                "minZ": {{Mm($"{bz.Item1}")}}, "maxZ": {{Mm($"{bz.Item2}")}}, "cellSize": {{Mm($"{2}")}},
                "electrodes": [ {{Plate("roof", 8.3)}}, {{Plate("floor", -10.3)}} ] } } ] }
            """);

        return path;
    }
}
