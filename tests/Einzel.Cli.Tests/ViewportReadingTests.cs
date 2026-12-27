using System.Diagnostics;

using Einzel.Commands;
using Einzel.Core.Geometry;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>What the window says is under the pointer: where it is, and the potential there.</summary>
public sealed class ViewportReadingTests(ITestOutputHelper output) : IDisposable
{
    private const double Aspect = 1.5;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-reading", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>In a uniform field a place reads minus E times x, wherever the instrument is looked at from.</summary>
    /// <param name="azimuth">Degrees round the instrument.</param>
    /// <param name="elevation">Degrees above it.</param>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-32.0, -24.0)]
    public void APlaceReadsThePotentialThere(double azimuth, double elevation)
    {
        var scene = ViewportCommand.Execute(Uniform());
        var camera = new ViewportCamera(scene, (azimuth, elevation));
        var reading = Read(scene, camera, new Vec3(12.5, 3.0, 0.0))!;

        output.WriteLine(reading.Place + "   " + reading.What);

        Assert.Equal((12.5, 3.0, 0.0), (Math.Round(reading.PointMm.X, 9), Math.Round(reading.PointMm.Y, 9), Math.Round(reading.PointMm.Z, 9)));
        Assert.Equal((-25.0, 2000.0), (Math.Round(reading.PotentialVolts!.Value, 8), Math.Round(reading.StrengthVPerM!.Value, 8)));
        Assert.Equal("-25 V, 2 V/mm", reading.What);
        Assert.Matches(@"^x 12\.50*, y 3\.0+, z 0\.0+ mm$", reading.Place);

        // The same numbers einzel probe gives for that point.
        var probed = ProbeCommand.Execute(scene.ModelPath, new ProbeRequest(new Vec3(12.5, 3.0, 0.0))).Samples[0];
        Assert.Equal(probed.PotentialV!.Value, reading.PotentialVolts.Value, 9);
    }

    /// <summary>The plane read is not read where it is seen edge on, since the pointer is then over all of it at once.</summary>
    [Fact]
    public void ThePlaneSeenEdgeOnIsNotRead()
    {
        var scene = ViewportCommand.Execute(Uniform());

        Assert.Null(Read(scene, new ViewportCamera(scene, (0.0, -90.0)), new Vec3(12.5, 0.0, 0.0)));
        Assert.Null(Read(scene, new ViewportCamera(scene, (0.0, -87.0)), new Vec3(12.5, 0.0, 0.0)));
        Assert.NotNull(Read(scene, new ViewportCamera(scene, (0.0, -80.0)), new Vec3(12.5, 0.0, 0.0)));
    }

    /// <summary>A cutting plane is read where it is, and beside it there is nothing to read.</summary>
    [Fact]
    public void ACutIsReadOnItsOwnPlane()
    {
        var scene = ViewportCommand.Execute(Uniform());
        var cut = CuttingPlane.Make(scene, "xz", 1.0);
        var camera = new ViewportCamera(scene, (0.0, -90.0));

        var reading = Read(scene, camera, new Vec3(20.0, 1.0, 0.5), cut)!;
        Assert.Equal((20.0, 1.0, 0.5), (Math.Round(reading.PointMm.X, 9), Math.Round(reading.PointMm.Y, 9), Math.Round(reading.PointMm.Z, 9)));
        Assert.Equal("-40 V, 2 V/mm", reading.What);

        Assert.Null(Read(scene, camera, new Vec3(20.0, 1.0, 500.0), cut));

        // Seen at a slant, where the plane read with nothing cut is there to be met beside it.
        var slant = new ViewportCamera(scene, (-32.0, -24.0));
        Assert.NotNull(Read(scene, slant, new Vec3(500.0, 0.0, 0.0)));
        Assert.Null(Read(scene, slant, new Vec3(500.0, 0.0, 0.0), cut));
    }

    /// <summary>What is drawn over the instrument, as a packet of ions is, is looked through and not read.</summary>
    [Fact]
    public void WhatIsDrawnOverTheInstrumentIsLookedThrough()
    {
        var scene = ViewportCommand.Execute(Uniform());
        var rods = ViewportPicture.Compose(ViewportCommand.Execute(Template("quadrupole-rf")), 1.0, null, null).Single(l => l.Name == "conductors");
        var camera = new ViewportCamera(scene, (-32.0, -24.0));
        var m = camera.Matrix(Aspect);

        // Through the middle of a rod, eight and a half millimeters up, from the side: end on it is an outline.
        ViewportReading? With(string name) => ViewportReading.At(
            scene, null, [rods with { Name = name }], camera, Aspect, (m[4] * 8.5) + m[12], (m[5] * 8.5) + m[13]);

        Assert.Null(With("conductors"));
        Assert.Equal(0.0, With("packet")!.PointMm.Z, 9);
    }

    /// <summary>Metal says its name and what it holds, seen from the side, on a cut, and end on where it is only outlines.</summary>
    [Fact]
    public void MetalSaysWhatItHolds()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole-rf"));
        var rod = ViewportElectrodes.Of(scene)[0];
        var vertices = scene.Conductors.First(c => c.Name == rod.Name).VerticesMm;
        var count = vertices.Count / 3;
        var middle = new Vec3(
            Enumerable.Range(0, count).Average(i => vertices[3 * i]), Enumerable.Range(0, count).Average(i => vertices[(3 * i) + 1]), 0.0);

        var on = Read(scene, new ViewportCamera(scene, (0.0, 0.0)), middle)!;
        output.WriteLine(on.What);
        Assert.Equal(rod, on.Electrode);
        Assert.Equal(rod.Name + ": " + rod.Lines()[0], on.What);
        Assert.Null(on.PotentialVolts);

        var side = Read(scene, new ViewportCamera(scene, (-32.0, -24.0)), middle)!;
        Assert.NotNull(side.Electrode);

        // A volt that is minus nothing is nothing.
        Assert.DoesNotContain(ViewportElectrodes.Of(scene).SelectMany(h => h.Lines()), l => l.StartsWith("-0 ", StringComparison.Ordinal));

        var cut = CuttingPlane.Make(scene, "xy");
        Assert.Equal(rod.Name, Read(scene, new ViewportCamera(scene, (0.0, 0.0)), middle, cut)!.Electrode!.Name);

        // Between the rods is field, which here varies in time and is read as it starts.
        var between = Read(scene, new ViewportCamera(scene, (0.0, 0.0)), new Vec3(1.0, 0.0, 0.0))!;
        output.WriteLine(between.What);
        Assert.Null(between.Electrode);
        Assert.EndsWith(" at the start", between.What, StringComparison.Ordinal);

        // Beside the box that is solved there is nothing to say.
        Assert.Null(Read(scene, new ViewportCamera(scene, (0.0, 0.0)), new Vec3(9000.0, 0.0, 0.0)));
    }

    /// <summary>A place is written to the digits the picture can show, more of them the closer it is looked at.</summary>
    [Fact]
    public void ACloserLookIsWrittenMoreFinely()
    {
        var scene = ViewportCommand.Execute(Uniform());
        var camera = new ViewportCamera(scene, (0.0, 0.0));
        var far = Read(scene, camera, new Vec3(-0.0, 0.0, 0.0))!;

        camera.CenterOn(0.0, 0.0, 1000.0);
        var near = Read(scene, camera, new Vec3(25.0, 0.0, 0.0))!;

        output.WriteLine(far.Place + " | " + near.Place);
        Assert.Equal(3, near.Decimals - far.Decimals);
        Assert.DoesNotContain("-0", far.Place, StringComparison.Ordinal);
    }

    /// <summary>Reading is quick enough to follow a pointer about the busiest instruments shipped.</summary>
    /// <param name="template">The device.</param>
    [Theory]
    [InlineData("ion-funnel")]
    [InlineData("planar-mirror-pair")]
    public void ReadingKeepsUpWithThePointer(string template)
    {
        var scene = ViewportCommand.Execute(Template(template));
        var camera = new ViewportCamera(scene, (-32.0, -24.0));
        var picture = ViewportPicture.Compose(scene, 1.0, null, null);
        var best = double.PositiveInfinity;

        for (var i = 0; i < 8; i++)
        {
            var clock = Stopwatch.StartNew();
            ViewportReading.At(scene, null, picture, camera, Aspect, 0.1 * i, 0.05);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"{template}: {best:F2} ms");
        Assert.True(best < 100.0, $"{best:F1} ms");
    }

    private static ViewportReading? Read(ViewportOutcome scene, ViewportCamera camera, Vec3 mm, ViewportCut? cut = null)
    {
        var m = camera.Matrix(Aspect);
        var facing = cut?.Facing(m);

        return ViewportReading.At(
            scene,
            null,
            ViewportPicture.Compose(scene, 1.0, null, facing),
            camera,
            Aspect,
            (m[0] * mm.X) + (m[4] * mm.Y) + (m[8] * mm.Z) + m[12],
            (m[1] * mm.X) + (m[5] * mm.Y) + (m[9] * mm.Z) + m[13],
            facing);
    }

    private string Uniform() => Write("uniform", """
        {
          "schemaVersion": "0.33",
          "name": "uniform",
          "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0, 0, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 10, "unit": "V" }
          },
          "fields": [ { "type": "uniform", "field": { "value": [2000, 0, 0], "unit": "V/m" } } ],
          "detector": { "planePoint": { "value": [50, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "maximumFlightTime": { "value": 100, "unit": "us" } }
        }
        """);

    private string Template(string name) => Write(name, Library.DeviceTemplates.Read(name));

    private string Write(string name, string text)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, text);

        return path;
    }
}
