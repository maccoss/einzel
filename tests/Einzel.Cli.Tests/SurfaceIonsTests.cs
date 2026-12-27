using Einzel.Commands;
using Einzel.Core.Geometry;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The model's ions drawn running over its potential surface.</summary>
public sealed class SurfaceIonsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-surface-ions", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// A line starts and ends under the ion's own path, the right way round, on a plane drawn along
    /// either of its axes, and has the height of the field there.
    /// </summary>
    [Theory]
    [InlineData("einzel-lens")]
    [InlineData("rectilinear-trap-extraction")]
    public void ALineLiesOnTheSurfaceUnderTheIon(string example)
    {
        var model = Example(example);
        var request = new SurfaceRequest(Samples: 201);
        var picture = SurfacePicture.Of(model, request, ions: true);
        var surface = picture.Surface;
        var line = picture.Ions!.Layer.Lines[0].PointsMm;
        var flight = ViewportCommand.Execute(model).Trajectories[0].PointsMm;
        var (across, deep) = ("xyz".IndexOf(surface.AcrossAxis, StringComparison.Ordinal), "xyz".IndexOf(surface.DeepAxis, StringComparison.Ordinal));

        output.WriteLine($"{surface.AcrossAxis} across, {surface.DeepAxis} deep, sign {surface.DeepSign}; {line.Count / 3} points");

        Assert.Equal(flight[0][across], line[0], 9);
        Assert.Equal(surface.DeepSign * flight[0][deep], line[2], 9);
        Assert.NotEqual(0.0, flight[0][deep]);

        var probe = FieldProbe.Open(model);
        var worst = 0.0;

        for (var p = 0; p < line.Count; p += 3)
        {
            var at = new double[3];
            at[across] = line[p];
            at[deep] = line[p + 2] / surface.DeepSign;
            at[3 - across - deep] = surface.OffsetMm;

            var status = probe.SamplePotential(
                FieldProbe.MillimetersToMeters(new Vec3(at[0], at[1], at[2])), 0.0, false, out var volts, out var distance, out _, out _, out _);

            // A cell's width from metal the surface is a wall between two nodes.
            if (status == ProbeStatus.Ok && distance is null or > 1e-3)
            {
                worst = Math.Max(worst, Math.Abs((line[p + 1] / picture.MmPerUnit) - volts));
            }
        }

        output.WriteLine($"worst {worst:G4} V of {picture.High - picture.Low:G4}");
        Assert.InRange(worst, 0.0, 0.02 * (picture.High - picture.Low));
    }

    /// <summary>A surface taken with its ions and drawn without them is, to the byte, one taken without.</summary>
    [Fact]
    public void WithoutItsIonsASurfaceIsAsItWas()
    {
        var model = Example("einzel-lens");
        var request = new SurfaceRequest(Samples: 61);
        var camera = SurfaceCamera.Of("iso");
        var bare = SurfacePicture.Of(model, request);
        var with = SurfacePicture.Of(model, request, ions: true);

        Assert.Null(bare.Ions);
        Assert.Equal(bare.Draw(camera, 240, 150), with.Draw(camera, 240, 150));
        Assert.Equal(bare.Draw(camera, 240, 150), bare.Draw(camera, 240, 150, ions: true));
        Assert.NotEqual(bare.Draw(camera, 240, 150), with.Draw(camera, 240, 150, ions: true));
    }

    /// <summary>A surface held without ions is taken again when they are asked for, and one held with them serves both.</summary>
    [Fact]
    public void AHeldSurfaceIsTakenAgainOnlyForIonsItLacks()
    {
        var model = Example("einzel-lens");
        var request = new SurfaceRequest(Samples: 61);

        (SurfaceOutcome Drawn, SurfacePicture Picture) Take(SurfacePicture? held, bool ions) =>
            SurfaceCommand.Take(model, new ProjectLayout(_root), request, width: 240, height: 150, picture: held, ions: ions);

        var bare = Take(null, ions: false);
        var with = Take(bare.Picture, ions: true);
        var again = Take(with.Picture, ions: false);

        Assert.Null(bare.Drawn.IonsDrawn);
        Assert.NotSame(bare.Picture, with.Picture);
        Assert.Equal(1, with.Drawn.IonsDrawn);
        Assert.Same(with.Picture, again.Picture);
        Assert.Null(again.Drawn.IonsDrawn);
        Assert.Equal(bare.Drawn.Warnings, again.Drawn.Warnings);

        // Shown and hidden without another draw, what is said is what a draw would say.
        Assert.Equal(1, with.Picture.Shown(again.Drawn, ions: true).IonsDrawn);
        Assert.Null(with.Picture.Shown(with.Drawn, ions: false).IonsDrawn);
    }

    /// <summary>
    /// Ions that fly beside the plane drawn are said to, with how far and how much it matters, and ones
    /// in it are not.
    /// </summary>
    [Fact]
    public void IonsOffThePlaneAreSaidToBe()
    {
        var model = Example("einzel-lens");
        var (inPlane, _) = Dry(model, new SurfaceRequest(Samples: 121));
        var (beside, _) = Dry(model, new SurfaceRequest(OffsetMm: 4.0, Samples: 121));

        output.WriteLine($"in the plane {inPlane.IonsHeightGap:G4} V; 4 mm beside it {beside.IonsHeightGap:G4} V");

        Assert.Equal(0.0, inPlane.IonsOffPlaneMm);
        Assert.InRange(inPlane.IonsHeightGap!.Value, 0.0, 10.0);
        Assert.DoesNotContain("render.ions-off-plane", inPlane.WarningCodes);

        Assert.Equal(4.0, beside.IonsOffPlaneMm!.Value, 9);
        Assert.InRange(beside.IonsHeightGap!.Value, 25.0, 500.0);
        Assert.Contains("render.ions-off-plane", beside.WarningCodes);
    }

    /// <summary>
    /// A surface of few samples is wrong under an ion that never leaves the plane, and it is the surface
    /// that is said to be and not the ion; beside the plane on a fine one, the other way about.
    /// </summary>
    [Fact]
    public void ACoarseSurfaceIsNotTheIonsDoing()
    {
        var model = Example("einzel-lens");
        var (coarse, _) = Dry(model, new SurfaceRequest(Samples: 21));
        var (beside, _) = Dry(model, new SurfaceRequest(OffsetMm: 4.0, Samples: 241));

        output.WriteLine($"21 samples: {coarse.IonsHeightGap:G4} V at {coarse.IonsOffPlaneMm} mm; 241, 4 mm beside: {beside.IonsHeightGap:G4} V");

        Assert.Equal(0.0, coarse.IonsOffPlaneMm);
        Assert.InRange(coarse.IonsHeightGap!.Value, 25.0, 500.0);
        Assert.Contains("render.ions-over-coarse-surface", coarse.WarningCodes);
        Assert.DoesNotContain("render.ions-off-plane", coarse.WarningCodes);

        Assert.Contains("render.ions-off-plane", beside.WarningCodes);
        Assert.DoesNotContain("render.ions-over-coarse-surface", beside.WarningCodes);
    }

    /// <summary>A crowd is drawn as a hundred of it, and says so.</summary>
    [Fact]
    public void ACrowdIsSampled()
    {
        var (drawn, picture) = Dry(Example("rectilinear-trap-extraction"), new SurfaceRequest(Samples: 61));

        Assert.Equal(2000, drawn.IonsFlown);
        Assert.InRange(drawn.IonsDrawn!.Value, 1, SurfaceIons.MostDrawn);
        Assert.True(picture.Ions!.Layer.Lines.Count >= drawn.IonsDrawn);
        Assert.Contains("render.ions-sampled", drawn.WarningCodes);
    }

    /// <summary>Ions over one instant of a changing field are said to be.</summary>
    [Fact]
    public void IonsOverOneInstantAreSaidToBe()
    {
        var (driven, _) = Dry(Example("quadrupole-rf-stable"), new SurfaceRequest(BoxMm: [-3, -3, 3, 3], Samples: 61));
        var (still, _) = Dry(Example("einzel-lens"), new SurfaceRequest(Samples: 61));

        Assert.Contains("render.ions-over-one-instant", driven.WarningCodes);
        Assert.DoesNotContain("render.ions-over-one-instant", still.WarningCodes);
    }

    /// <summary>A model that computes a density has no ions to draw, and none are (RND-8).</summary>
    [Fact]
    public void ADensityHasNoIonsToDraw()
    {
        var (drawn, picture) = Dry(Example("drift-tube-diffusion"), new SurfaceRequest(BoxMm: [0, -5, 50, 5], Samples: 61));

        Assert.Equal(0, drawn.IonsDrawn);
        Assert.Empty(picture.Ions!.Layer.Lines);
        Assert.Contains("render.no-trajectories", drawn.WarningCodes);
    }

    /// <summary>An ion that never passes over what is drawn is not on the picture, and that is said.</summary>
    [Fact]
    public void IonsBesideWhatIsDrawnAreSaidToBe()
    {
        var (drawn, _) = Dry(Example("einzel-lens"), new SurfaceRequest(BoxMm: [0, 5, 160, 12], Samples: 61));

        Assert.Equal(1, drawn.IonsFlown);
        Assert.Equal(0, drawn.IonsDrawn);
        Assert.Null(drawn.IonsOffPlaneMm);
        Assert.Contains("render.ions-beside-surface", drawn.WarningCodes);
    }

    private (SurfaceOutcome Drawn, SurfacePicture Picture) Dry(string model, SurfaceRequest request) =>
        SurfaceCommand.Take(model, new ProjectLayout(_root), request, width: 240, height: 150, dryRun: true, ions: true);

    private string Example(string name)
    {
        var path = Path.Combine(_root, "models", name + ".json");

        if (!Directory.Exists(_root))
        {
            Assert.Equal(0, Program.Main(["init", _root]));
        }

        Assert.Equal(0, Program.Main(["new", path, "--from-example", name]));

        return path;
    }
}
