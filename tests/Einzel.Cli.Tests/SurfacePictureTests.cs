using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>A potential surface sampled once and drawn from any angle.</summary>
public sealed class SurfacePictureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-surface-picture", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// The picture a held surface gives from an angle is, to the byte, the one the command writes
    /// from there with the field solved again: turned, seen from above, and marked as tainted or not.
    /// </summary>
    [Theory]
    [InlineData(140.0, -55.0)]
    [InlineData(-12.5, -90.0)]
    [InlineData(0.1, 25.0)]
    public void AHeldSurfaceDrawsWhatTheCommandWrites(double azimuth, double elevation)
    {
        var model = Lens();
        var request = new SurfaceRequest(Samples: 81);
        var camera = new SurfaceCamera(azimuth, elevation);
        var held = SurfacePicture.Of(model, request);

        // Drawn from somewhere else first, so a frame that left something behind would show.
        held.Draw(SurfaceCamera.Of("side"), 200, 124);

        var (width, height, rgb) = PotentialSurfaceTests.Decode(File.ReadAllBytes(Write(model, request, camera, null).Artifact));

        Assert.Equal((240, 150), (width, height));
        Assert.Equal(rgb, held.Draw(camera, 240, 150));

        // And the file written from what is held is the file written afresh, its text included.
        var fresh = File.ReadAllBytes(Write(model, request, camera, null).Artifact);
        var reused = Write(model, request, camera, held);

        Assert.Equal(fresh, File.ReadAllBytes(reused.Artifact));
        Assert.Equal(camera.Spelling, reused.Camera);
        Assert.Equal("camera", reused.View);
    }

    /// <summary>The angles of a named view draw the named view, and other angles do not.</summary>
    [Fact]
    public void ANamedViewIsItsAngles()
    {
        var model = Lens();
        var request = new SurfaceRequest(Samples: 61);
        var held = SurfacePicture.Of(model, request);

        foreach (var view in SurfaceCommand.Views.Keys)
        {
            var named = SurfaceCommand.Execute(model, new ProjectLayout(_root), request, view, 240, 150);

            Assert.Null(named.Camera);
            Assert.Equal(PotentialSurfaceTests.Decode(File.ReadAllBytes(named.Artifact)).Rgb, held.Draw(SurfaceCamera.Of(view), 240, 150));
        }

        Assert.NotEqual(held.Draw(SurfaceCamera.Of("iso"), 240, 150), held.Draw(SurfaceCamera.Of("iso").Turned(10, 0), 240, 150));
    }

    /// <summary>
    /// A surface held is not drawn for a model or a request it was not taken from: the command
    /// samples again, and what it reports is the edited model's.
    /// </summary>
    [Fact]
    public void AHeldSurfaceIsNotDrawnForAnotherModelOrRequest()
    {
        var model = Lens();
        var request = new SurfaceRequest(Samples: 61);
        var held = SurfacePicture.Of(model, request);
        var before = File.ReadAllText(model);

        Assert.True(held.IsOf(before, request));
        Assert.False(held.IsOf(before, request with { OffsetMm = 1.0 }));

        var document = JsonNode.Parse(before)!;
        document["parameters"]!["centerPotential"]!["value"] = 123.0;
        File.WriteAllText(model, document.ToJsonString());

        Assert.False(held.IsOf(File.ReadAllText(model), request));

        var drawn = Write(model, request, SurfaceCamera.Of("iso"), held);

        Assert.Equal(123.0, drawn.Highest, 6);
        Assert.Equal(ModelHash.Of(File.ReadAllText(model)), drawn.ModelHash);
    }

    /// <summary>
    /// A surface whose field cannot be trusted wears the hatched band from every angle, along the
    /// bottom of the picture, where a good one is blank.
    /// </summary>
    [Fact]
    public void ATaintedSurfaceIsHatchedFromEveryAngle()
    {
        var model = Lens();
        var request = new SurfaceRequest(Samples: 61);
        var good = SurfacePicture.Of(model, request);
        var document = JsonNode.Parse(File.ReadAllText(model))!;

        // No solve reaches this, so it stops short and says so.
        document["fields"]![0]!["solve"]!["tolerance"] = 1e-30;
        File.WriteAllText(model, document.ToJsonString());

        var tainted = SurfacePicture.Of(model, request);

        Assert.False(good.Tainted);
        Assert.True(tainted.Tainted);

        static int Inked(byte[] rgb) => rgb.AsSpan(3 * 240 * 148).ToArray().Count(b => b != 255);

        foreach (var camera in new[] { SurfaceCamera.Of("iso"), SurfaceCamera.Of("top"), new SurfaceCamera(120, -40) })
        {
            Assert.Equal(0, Inked(good.Draw(camera, 240, 150)));
            Assert.True(Inked(tainted.Draw(camera, 240, 150)) > 100);
        }
    }

    /// <summary>A camera turned stops at straight down and straight up, and goes round.</summary>
    [Fact]
    public void ATurnStopsAtStraightDownAndGoesRound()
    {
        var from = SurfaceCamera.Of("iso");

        Assert.Equal(-90.0, from.Turned(0, -500).Elevation);
        Assert.Equal(90.0, from.Turned(0, 500).Elevation);
        Assert.Equal(new SurfaceCamera(-175.0, -30.0), new SurfaceCamera(175, -30).Turned(10, 0));
    }

    /// <summary>A camera is two finite numbers with a tilt from straight down to straight up, and says which it is not.</summary>
    [Fact]
    public void ACameraIsTwoAngles()
    {
        Assert.True(SurfaceCamera.TryFrom([400.0, -90.0], out var camera, out _));
        Assert.Equal("400,-90", camera.Spelling);
        Assert.Equal("0.30000000000000004,-1.5", new SurfaceCamera(0.1 + 0.2, -1.5).Spelling);

        foreach (var wrong in new double[][] { [], [1], [1, 2, 3], [double.NaN, 0], [0, double.PositiveInfinity] })
        {
            Assert.False(SurfaceCamera.TryFrom(wrong, out _, out var problem));
            Assert.Contains("two numbers", problem, StringComparison.Ordinal);
        }

        Assert.False(SurfaceCamera.TryFrom([0, -90.5], out _, out var tilt));
        Assert.Contains("-90.5 degrees", tilt, StringComparison.Ordinal);
    }

    private SurfaceOutcome Write(string model, SurfaceRequest request, SurfaceCamera camera, SurfacePicture? held) =>
        SurfaceCommand.Execute(model, new ProjectLayout(_root), request, width: 240, height: 150, camera: camera, picture: held);

    private string Lens()
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, "lens.json");

        Assert.Equal(0, Program.Main(["new", path, "--from-template", "einzel-lens"]));

        return path;
    }
}
