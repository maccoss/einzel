using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The instrument cut open on a plane, and the potential colored on it.</summary>
/// <remarks>
/// The colors are held to a field whose potential is a formula, the metal on the plane to the
/// electrodes' declared shapes, and the metal taken away to an identity: what one side keeps and
/// what the other side keeps is the whole.
/// </remarks>
public sealed class ViewportCutTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-cut", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>In a uniform field the color at every point of the plane is that of minus E times x.</summary>
    /// <remarks>
    /// The field is 2 kV/m along x, so the potential is -2 V a millimeter, and the ramp it is
    /// painted on runs to the widest potential in the scene. Nothing is solved, so the plane is as
    /// large as the flight with room round it, which is the other half of what this checks.
    /// </remarks>
    [Theory]
    [InlineData("xy")]
    [InlineData("xz")]
    public void ThePlaneIsColoredByThePotentialOnIt(string plane)
    {
        var scene = ViewportCommand.Execute(Write("uniform", Uniform));
        var cut = CuttingPlane.Make(scene, plane);
        var field = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "cut").Meshes[0];
        var span = Math.Max(Math.Abs(scene.LowestPotentialVolts!.Value), Math.Abs(scene.HighestPotentialVolts!.Value));

        // A flight of 50 mm along a line, drawn with a cross a span either way at its start and a
        // square three spans either way at its end, and a tenth of the length round all of it.
        var mark = scene.Ends!.SpanMm;
        var room = 0.1 * (50.0 + mark);

        Assert.Equal(-mark - room, cut.Surface.Across[0], 9);
        Assert.Equal(50.0 + room, cut.Surface.Across[^1], 9);
        Assert.Equal((3.0 * mark) + room, cut.HighestOffsetMm, 9);
        Assert.Equal(-cut.HighestOffsetMm, cut.LowestOffsetMm, 9);
        Assert.True(field.VerticesMm.Count > 30_000);
        Assert.True(field.Triangles.Count > 0);

        for (var v = 0; v < field.VerticesMm.Count; v += 3 * 97)
        {
            var (r, g, b) = ColorRamp.Diverging(0.5 + (0.5 * Math.Clamp(-2.0 * field.VerticesMm[v] / span, -1.0, 1.0)));

            Assert.Equal(r, field.Colors![v], 9);
            Assert.Equal(g, field.Colors[v + 1], 9);
            Assert.Equal(b, field.Colors[v + 2], 9);
            Assert.Equal(cut.OffsetMm, field.VerticesMm[v + cut.Normal]);

            // Lit at full brightness, or the color on the screen is not the one in the legend.
            Assert.Equal(1.0, ViewportPicture.Brightness(field.Normals[v], field.Normals[v + 1], field.Normals[v + 2]), 12);
        }
    }

    /// <summary>The metal one side keeps and the metal the other side keeps is all of it.</summary>
    /// <remarks>
    /// By area, electrode by electrode, at a plane through no vertex and one through the axis. A
    /// triangle dropped, kept twice, or cut in the wrong place breaks the sum.
    /// </remarks>
    [Theory]
    [InlineData("xy", 0.0)]
    [InlineData("xy", 3.37)]
    [InlineData("xz", -1.23)]
    [InlineData("yz", 41.7)]
    public void WhatTheTwoSidesKeepIsTheWhole(string plane, double offset)
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, plane, offset);
        var whole = Metal(scene, null);
        var near = Metal(scene, cut);
        var far = Metal(scene, cut with { KeepsPositive = true });

        Assert.Equal(whole.Count, near.Count);

        for (var m = 0; m < whole.Count; m++)
        {
            var (a, b, all) = (Area(near[m]), Area(far[m]), Area(whole[m]));

            output.WriteLine($"{scene.Conductors[m].Name}: {a:F6} + {b:F6} = {all:F6} mm2");

            Assert.Equal(1.0, (a + b) / all, 12);

            foreach (var (mesh, sign) in new[] { (near[m], -1.0), (far[m], 1.0) })
            {
                foreach (var corner in mesh.Triangles)
                {
                    Assert.True(sign * (mesh.VerticesMm[(3 * corner) + cut.Normal] - offset) >= 0.0);
                }
            }
        }

        Assert.Contains(near, m => Area(m) > 0.0 && m.Triangles.Count > 0);
        Assert.Contains(far, m => Area(m) > 0.0);
    }

    /// <summary>A tilted plane is where its two turns put it, and colored by the potential there.</summary>
    /// <remarks>
    /// The uniform field again: the color at a point is that of -2 V times its x, wherever the plane has
    /// carried that point. Where the plane is comes from the turns written out here, about the
    /// middle of the box, and not from the command layer.
    /// </remarks>
    [Theory]
    [InlineData("xy", 30.0, 0.0)]
    [InlineData("xy", 0.0, -40.0)]
    [InlineData("xz", 25.0, 45.0)]
    [InlineData("yz", -35.0, 60.0)]
    public void ATiltedPlaneIsWhereItsTurnsPutIt(string plane, double first, double second)
    {
        var scene = ViewportCommand.Execute(Write("uniform", Uniform));
        var flat = CuttingPlane.Make(scene, plane);
        var cut = CuttingPlane.Make(scene, plane, tilt: new CutTilt(first, second));
        var field = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "cut").Meshes[0];
        var span = Math.Max(Math.Abs(scene.LowestPotentialVolts!.Value), Math.Abs(scene.HighestPotentialVolts!.Value));

        double[] facing = [plane == "yz" ? 1.0 : 0.0, plane == "xz" ? 1.0 : 0.0, plane == "xy" ? 1.0 : 0.0];
        facing = About(plane[1], second, About(plane[0], first, facing));

        // Zero along y and z, where the flight is drawn either side of it; the middle along x, which
        // runs from a mark's length before the start to the detector.
        var box = CuttingPlane.Range(scene, "yz");
        double[] pivot = [0.5 * (box.LowMm + box.HighMm), 0.0, 0.0];

        Assert.Equal(flat.OffsetMm, cut.OffsetMm);

        var (y, z) = (CuttingPlane.Range(scene, "xz"), CuttingPlane.Range(scene, "xy"));
        double[] low = [box.LowMm, y.LowMm, z.LowMm], high = [box.HighMm, y.HighMm, z.HighMm];
        var reached = 0;

        foreach (var corner in field.Triangles.Where((_, t) => t % 97 == 0))
        {
            double[] p = [field.VerticesMm[3 * corner], field.VerticesMm[(3 * corner) + 1], field.VerticesMm[(3 * corner) + 2]];

            Assert.Equal(0.0, Enumerable.Range(0, 3).Sum(c => facing[c] * (p[c] - pivot[c])), 9);
            Assert.All(Enumerable.Range(0, 3), c => Assert.InRange(p[c], low[c] - 1e-6, high[c] + 1e-6));

            var (r, g, b) = ColorRamp.Diverging(0.5 + (0.5 * Math.Clamp(-2.0 * p[0] / span, -1.0, 1.0)));

            Assert.Equal(r, field.Colors![3 * corner], 1e-5);
            Assert.Equal(g, field.Colors[(3 * corner) + 1], 1e-5);
            Assert.Equal(b, field.Colors[(3 * corner) + 2], 1e-5);
            reached++;
        }

        Assert.True(reached > 1000, $"{reached} corners");

        // All of the box the plane crosses is covered: its area is the box's section, from the
        // corners of the drawn part, and no line of samples is wasted outside it.
        var step = cut.Surface.Across[1] - cut.Surface.Across[0];
        var drawn = Enumerable.Range(0, field.VerticesMm.Count / 3).Where(v => cut.Surface.Outside![v] == false).ToList();

        for (var c = 0; c < 3; c++)
        {
            var least = Section(low, high, pivot, facing).Min(p => p[c]);

            Assert.Equal(least, drawn.Min(v => field.VerticesMm[(3 * v) + c]), 1.5 * step);
        }
    }

    /// <summary>A quadrupole's diagonal is midway between its rods, so there is no field on it.</summary>
    /// <remarks>
    /// The rods are at equal and opposite potentials, so by symmetry the plane between them is at
    /// ground all the way along; the untilted plane has rods in it.
    /// </remarks>
    [Fact]
    public void TheDiagonalOfAQuadrupoleIsAtGround()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole"));
        var straight = CuttingPlane.Make(scene, "xz");
        var diagonal = CuttingPlane.Make(scene, "xz", tilt: new CutTilt(0.0, 45.0));

        Assert.NotEmpty(straight.Surface.Plateaus);
        Assert.Empty(diagonal.Surface.Plateaus);

        var worst = Enumerable.Range(0, diagonal.Surface.Values.Count)
            .Where(k => !diagonal.Surface.Outside![k])
            .Max(k => Math.Abs(diagonal.Surface.Values[k]));

        output.WriteLine($"the diagonal is within {worst:G3} V of ground, of 100 applied");
        Assert.True(worst < 0.05, $"{worst} V");
    }

    /// <summary>A round tube cut askew is an ellipse, and the metal on the plane is its section.</summary>
    /// <remarks>
    /// Cut square across, the middle tube shows a ring of pi (12^2 - 5^2) mm2. Turned by an angle the
    /// same ring is longer one way by one over its cosine, and so is its area.
    /// </remarks>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.0, 30.0)]
    [InlineData(-25.0, 0.0)]
    public void ATubeCutAskewIsAnEllipse(double first, double second)
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "yz", 48.0, tilt: new CutTilt(first, second));
        var ring = CuttingPlane.Meshes(cut, null, 500.0, null).Skip(1).Single();
        var expected = Math.PI * ((12.0 * 12.0) - (5.0 * 5.0)) / Math.Cos((first + second) * Math.PI / 180.0);

        output.WriteLine($"{Area(ring):F2} mm2 against {expected:F2}");

        // A cell is metal where all of it is, so the ring is short by about half a cell all round.
        var step = cut.Surface.Across[1] - cut.Surface.Across[0];
        Assert.InRange(expected - Area(ring), 0.0, 2.0 * Math.PI * 17.0 * step / Math.Cos((first + second) * Math.PI / 180.0));
    }

    /// <summary>What a tilted plane's two sides keep is the whole, and each is on its own side.</summary>
    [Theory]
    [InlineData("yz", 48.0, 0.0, 30.0)]
    [InlineData("xy", 0.0, 20.0, -10.0)]
    [InlineData("xz", 1.3, 0.0, 85.0)]
    public void WhatATiltedPlanesSidesKeepIsTheWhole(string plane, double offset, double first, double second)
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, plane, offset, tilt: new CutTilt(first, second));
        var whole = Metal(scene, null);
        var near = Metal(scene, cut);
        var far = Metal(scene, cut with { KeepsPositive = true });

        for (var m = 0; m < whole.Count; m++)
        {
            Assert.Equal(1.0, (Area(near[m]) + Area(far[m])) / Area(whole[m]), 9);

            foreach (var (mesh, sign) in new[] { (near[m], -1.0), (far[m], 1.0) })
            {
                Assert.All(mesh.Triangles, c => Assert.True(
                    sign * (cut.On(mesh.VerticesMm[3 * c], mesh.VerticesMm[(3 * c) + 1], mesh.VerticesMm[(3 * c) + 2]) - cut.Level) >= -1e-9));
            }
        }

        Assert.Contains(near, m => Area(m) > 0.0);
        Assert.Contains(far, m => Area(m) > 0.0);
    }

    /// <summary>The plane square to a view is one the viewer looks straight at.</summary>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-32.0, -24.0)]
    [InlineData(50.0, -10.0)]
    [InlineData(135.0, 35.0)]
    [InlineData(-90.0, 0.0)]
    [InlineData(200.0, -70.0)]
    public void ThePlaneSquareToAViewFacesIt(double azimuth, double elevation)
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var matrix = Framing.Measure(scene, azimuth, elevation).Matrix(1.5);
        var (plane, tilt) = CuttingPlane.SquareTo(matrix);
        var cut = CuttingPlane.Make(scene, plane, tilt: tilt).Facing(matrix);

        output.WriteLine($"{azimuth}, {elevation}: {plane} tilted {tilt.Spelling}");

        // The line of sight, from the picture's own matrix, against the way the plane faces.
        var length = Math.Sqrt((matrix[2] * matrix[2]) + (matrix[6] * matrix[6]) + (matrix[10] * matrix[10]));
        var along = cut.On(matrix[2], matrix[6], matrix[10]) / length;

        // A tenth of a degree is 1.5e-6 off one.
        Assert.InRange(Math.Abs(along), 1.0 - 4e-6, 1.0 + 1e-12);
        Assert.InRange(Math.Abs(tilt.First), 0.0, 46.0);
        Assert.InRange(Math.Abs(tilt.Second), 0.0, 46.0);

        // And the metal kept is behind it: depth grows away from the viewer.
        Assert.Equal(along > 0.0, cut.KeepsPositive);
    }

    /// <summary>The strength on a tilted plane is the field's where the plane is, and not where it was before it was tilted.</summary>
    /// <remarks>Against the field read afresh at the places the plane is drawn at, in the lens's gap, where it is far from uniform.</remarks>
    [Fact]
    public void TheStrengthOnATiltedPlaneIsReadOnIt()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "yz", 33.0, strength: true, tilt: new CutTilt(0.0, 30.0));
        var vertices = CuttingPlane.Meshes(cut, null, 500.0, null)[0].VerticesMm;
        var (checkedNodes, strongest) = (0, 0.0);

        for (var k = 0; k < cut.StrengthVPerM!.Count; k += 53)
        {
            var (x, y, z) = (vertices[3 * k], vertices[(3 * k) + 1], vertices[(3 * k) + 2]);

            // Down the bore, clear of the metal's edges.
            if (cut.Surface.Outside![k] || cut.Surface.Inside[k] is not null || Math.Sqrt((y * y) + (z * z)) > 4.0)
            {
                continue;
            }

            var point = FieldProbe.MillimetersToMeters(new Einzel.Core.Geometry.Vec3(x, y, z));
            scene.Probe!.Sample(in point, 0.0, out _, out var field);
            var there = Math.Sqrt((field.X * field.X) + (field.Y * field.Y) + (field.Z * field.Z));

            Assert.Equal(there, cut.StrengthVPerM[k], (1e-3 * there) + 1.0);
            strongest = Math.Max(strongest, there);
            checkedNodes++;
        }

        output.WriteLine($"{checkedNodes} nodes, up to {strongest:G3} V/m");
        Assert.True(checkedNodes > 50 && strongest > 1e4);
    }

    /// <summary>Flights along a tilted plane are moved out along the way it faces, all by the same amount.</summary>
    [Fact]
    public void ABeamAlongATiltedPlaneIsDrawnInFrontOfIt()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy", tilt: new CutTilt(40.0, 0.0));

        // The plane is through the axis and leans about it: these are either side of it.
        static PictureLine Beam(double from, double to) => new([10, 1, from, 50, 1, 0.5 * (from + to), 90, 1, to], 0, 0, 0);
        PictureLine[] beam = [Beam(0.4, -0.4), Beam(-0.9, -0.2), Beam(0.1, 0.3)];
        var over = CuttingPlane.Lifted(cut, beam, CuttingPlane.Lift(cut, beam));
        var (s, c) = (Math.Sin(40.0 * Math.PI / 180.0), Math.Cos(40.0 * Math.PI / 180.0));
        var moved = new HashSet<double>();

        foreach (var (before, after) in beam.Zip(over))
        {
            for (var p = 0; p < before.PointsMm.Count; p += 3)
            {
                var (dy, dz) = (after.PointsMm[p + 1] - before.PointsMm[p + 1], after.PointsMm[p + 2] - before.PointsMm[p + 2]);

                Assert.Equal(before.PointsMm[p], after.PointsMm[p], 9);

                // z turned by 40 degrees about x is (0, -sin, cos): along that and no other way.
                Assert.Equal(0.0, (dy * c) + (dz * s), 9);
                Assert.True((-s * after.PointsMm[p + 1]) + (c * after.PointsMm[p + 2]) > 0.0);
                moved.Add(Math.Round((-s * dy) + (c * dz), 9));
            }
        }

        Assert.Single(moved);
        Assert.True(moved.Single() > 0.0);
    }

    /// <summary>A beam the plane passes through is drawn where it flew, to within its own width.</summary>
    /// <remarks>
    /// The lens's flights are within their half-width of the axis, so that and the hair every line is kept
    /// clear by is as far as any of them may be moved, however the plane leans. Moved by how far behind
    /// the plane they come, they were 5 mm out at 5 degrees, on the wall of the bore.
    /// </remarks>
    [Theory]
    [InlineData("xy", 0.0, 1.0)]
    [InlineData("xy", 0.0, 5.0)]
    [InlineData("xy", 0.0, -20.0)]
    [InlineData("xy", 3.0, 45.0)]
    [InlineData("xz", 0.0, 5.0)]
    [InlineData("yz", 10.0, 60.0)]
    public void ABeamATiltedPlaneCrossesStaysWhereItFlew(string plane, double first, double second)
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var straight = ViewportPicture.Compose(scene, 1.0, null, null).Single(l => l.Name == "paths").Lines;
        var width = straight.Max(l => Enumerable.Range(0, l.PointsMm.Count / 3)
            .Max(p => Math.Sqrt((l.PointsMm[(3 * p) + 1] * l.PointsMm[(3 * p) + 1]) + (l.PointsMm[(3 * p) + 2] * l.PointsMm[(3 * p) + 2]))));

        foreach (var positive in new[] { true, false })
        {
            var cut = CuttingPlane.Make(scene, plane, tilt: new CutTilt(first, second)) with { LinesOnPositive = positive };
            var drawn = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "paths").Lines;
            var moved = Math.Sqrt(Enumerable.Range(0, 3).Sum(c => Math.Pow(drawn[0].PointsMm[c] - straight[0].PointsMm[c], 2)));
            var hair = 1e-3 * Math.Max(cut.Surface.Across[^1] - cut.Surface.Across[0], cut.Surface.Deep[^1] - cut.Surface.Deep[0]);

            output.WriteLine($"{plane} {first}, {second}: moved {moved:F3} mm, the beam's half-width {width:F3}");
            Assert.InRange(moved, 0.0, width + hair);
        }
    }

    /// <summary>An ion that flew off sideways is no part of the beam, and turns nothing.</summary>
    [Fact]
    public void AnIonThatEscapedDoesNotMoveTheBeam()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy", tilt: new CutTilt(0.0, 10.0));
        PictureLine[] beam = [new([5, 0, 0.1, 50, 0, 0.0, 90, 0, -0.1], 0, 0, 0), new([5, 0, -0.1, 50, 0, 0.05, 90, 0, 0.1], 0, 0, 0)];
        PictureLine escaped = new([60, 300, 2000, 70, 500, 4000], 0, 0, 0);

        var alone = CuttingPlane.Lift(cut, beam);

        Assert.InRange(Math.Abs(alone), 0.0, 0.2);
        Assert.Equal(alone, CuttingPlane.Lift(cut, [.. beam, escaped]));
        Assert.True(Math.Abs(CuttingPlane.Lift(cut, [])) < 0.1);
    }

    /// <summary>An edit leaves a frame fitted to a tilted plane fitted to it; one that moves the instrument fits both again.</summary>
    [Fact]
    public void AnEditKeepsTheTiltedPlaneInThePicture()
    {
        var text = File.ReadAllText(Template("segmented-quadrupole"));
        var scene = ViewportCommand.Execute(Write("before", text));
        var cut = CuttingPlane.Make(scene, "xz", tilt: new CutTilt(0.0, 45.0));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);

        ViewportCamera After(ViewportOutcome edited, ViewportCut? now)
        {
            var next = new ViewportCamera(edited, ViewportPicture.Views["iso"]);
            next.Holding(now);
            next.KeepZoomFrom(camera);

            return next;
        }

        // Before a fit the frame is the instrument's own, and stays so.
        camera.Holding(cut);
        Assert.Equal(camera.Matrix(1.4), After(scene, cut).Matrix(1.4));

        camera.Fit();
        camera.ZoomAbout(3.0, 0.2, -0.1);

        // The same reach: not moved, whatever has become of the plane since, and the next edit likewise.
        Assert.Equal(camera.Matrix(1.4), After(scene, cut).Matrix(1.4));
        Assert.Equal(camera.Matrix(1.4), After(scene, null).Matrix(1.4));
        camera = After(scene, cut);
        Assert.Equal(camera.Matrix(1.4), After(scene, cut).Matrix(1.4));

        // Another reach: the new scene and its plane, as a fit there shows them.
        var larger = ViewportCommand.Execute(Template("einzel-lens"));
        var leaning = CuttingPlane.Make(larger, "xy", tilt: new CutTilt(30.0, 0.0));
        camera.Fit();
        var fitted = new ViewportCamera(larger, ViewportPicture.Views["iso"]);
        fitted.Holding(leaning);
        fitted.Fit();
        Assert.Equal(fitted.Matrix(1.4), After(larger, leaning).Matrix(1.4));

        // And turned by hand since, looking at all of it: at the angles it was turned to.
        camera.Orbit(10.0, 5.0);
        fitted.Fit(camera.View);
        Assert.Equal(fitted.Matrix(1.4), After(larger, leaning).Matrix(1.4));

        // And so after an edit that moved nothing, which had only to be remembered.
        camera = After(scene, cut);
        Assert.Equal(fitted.Matrix(1.4), After(larger, leaning).Matrix(1.4));
    }

    /// <summary>A still of a named view is framed to a tilted plane that reaches past the instrument.</summary>
    /// <remarks>It is the picture the window's fitted camera draws, which <see cref="AFitShowsAllOfATiltedPlane"/> holds to the plane.</remarks>
    [Fact]
    public void AStillIsFramedToATiltedPlane()
    {
        var model = Template("segmented-quadrupole");
        var project = new Einzel.Project.ProjectLayout(_root);
        var scene = ViewportCommand.Execute(model);
        var cut = CuttingPlane.Make(scene, "xz", tilt: new CutTilt(0.0, 45.0));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);
        camera.Holding(cut);
        camera.Fit();

        var named = Path.Combine(_root, "named.png");
        var framed = Path.Combine(_root, "framed.png");

        StillCommand.Execute(model, project, "iso", 300, 200, outputPath: named, scale: false, cut: "xz", cutTilt: cut.Tilt);
        StillCommand.Execute(model, project, width: 300, height: 200, outputPath: framed, scale: false, cut: "xz", cutTilt: cut.Tilt, camera: camera.Still(1.5));

        Assert.Equal(Pixels(framed), Pixels(named));
    }

    /// <summary>Fitted, the picture shows all of a tilted plane; tilting it moves nothing.</summary>
    [Fact]
    public void AFitShowsAllOfATiltedPlane()
    {
        var scene = ViewportCommand.Execute(Template("segmented-quadrupole"));
        var cut = CuttingPlane.Make(scene, "xz", tilt: new CutTilt(0.0, 45.0));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);
        var before = camera.Matrix(1.4);

        double Furthest() => Reached(cut, camera.Matrix(1.4));

        Assert.True(Furthest() > 1.05, "the plane has to reach past the instrument here, or this tests nothing");

        camera.Holding(cut);
        Assert.Equal(before, camera.Matrix(1.4));

        camera.Fit();
        Assert.InRange(Furthest(), 0.5, 1.0);

        // Untilted again, the fit is the instrument's own.
        camera.Holding(CuttingPlane.Make(scene, "xz"));
        camera.Fit();
        Assert.Equal(before, camera.Matrix(1.4));
    }

    /// <summary>How far toward the edge of the picture the drawn part of a plane reaches: past one is past the edge.</summary>
    private static double Reached(ViewportCut cut, double[] m)
    {
        var plane = CuttingPlane.Meshes(cut, null, 500.0, null)[0];

        return plane.Triangles.Max(c =>
        {
            var (x, y, z) = (plane.VerticesMm[3 * c], plane.VerticesMm[(3 * c) + 1], plane.VerticesMm[(3 * c) + 2]);

            return Math.Max(
                Math.Abs((m[0] * x) + (m[4] * y) + (m[8] * z) + m[12]), Math.Abs((m[1] * x) + (m[5] * y) + (m[9] * z) + m[13]));
        });
    }

    /// <summary>A still takes the tilt, says it, and refuses one it cannot make.</summary>
    [Fact]
    public void AStillTakesATilt()
    {
        var model = Template("einzel-lens");
        var file = Path.Combine(_root, "tilted.png");
        var lens = StillCommand.Execute(
            model, new Einzel.Project.ProjectLayout(_root), "iso", 300, 200, outputPath: file,
            cut: "yz", cutOffsetMm: 48.0, cutTilt: new CutTilt(-10.0, 30.0));

        Assert.Equal([-10.0, 30.0], lens.CutTilt!);
        Assert.Equal("yz", lens.Cut);

        var straight = StillCommand.Execute(
            model, new Einzel.Project.ProjectLayout(_root), "iso", 300, 200, dryRun: true, cut: "yz", cutOffsetMm: 48.0);

        Assert.Null(straight.CutTilt);

        Assert.Equal(0, Program.Main(["render", "still", model, "--cut", "yz", "--offset-mm", "48", "--cut-tilt", "-10,30", "--width-px", "300", "--height-px", "200", "--out", file + "2.png"]));
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(file + "2.png"));

        Refused("/args/--cut-tilt", "render", "still", model, "--cut-tilt", "0,30", "--json");
        Refused("/args/--cut-tilt", "render", "still", model, "--cut", "xy", "--cut-tilt", "30", "--json");
        Refused("/args/--cut-tilt", "render", "still", model, "--cut", "xy", "--cut-tilt", "30,nan", "--json");
        Refused("/args/--cut-tilt", "render", "still", model, "--cut", "xy", "--cut-tilt", "0,86", "--json");
    }

    /// <summary>A PNG's image data: what its IDAT chunks hold, joined.</summary>
    private static byte[] Pixels(string path)
    {
        var png = File.ReadAllBytes(path);
        var data = new List<byte>();

        for (var at = 8; at + 8 <= png.Length;)
        {
            var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));

            if (png.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
            {
                data.AddRange(png.AsSpan(at + 8, length));
            }

            at += 12 + length;
        }

        Assert.NotEmpty(data);

        return [.. data];
    }

    /// <summary>A vector turned about an axis, counterclockwise looking back along it.</summary>
    private static double[] About(char axis, double degrees, double[] v)
    {
        var (c, s) = (Math.Cos(degrees * Math.PI / 180.0), Math.Sin(degrees * Math.PI / 180.0));

        return axis switch
        {
            'x' => [v[0], (c * v[1]) - (s * v[2]), (s * v[1]) + (c * v[2])],
            'y' => [(c * v[0]) + (s * v[2]), v[1], (c * v[2]) - (s * v[0])],
            _ => [(c * v[0]) - (s * v[1]), (s * v[0]) + (c * v[1]), v[2]],
        };
    }

    /// <summary>The corners of what a plane through a point cuts out of a box, by walking its edges.</summary>
    private static List<double[]> Section(double[] low, double[] high, double[] through, double[] facing)
    {
        var corners = new List<double[]>();

        for (var edge = 0; edge < 12; edge++)
        {
            var axis = edge / 4;
            double[] p = [0.0, 0.0, 0.0];
            (p[(axis + 1) % 3], p[(axis + 2) % 3]) = (
                (edge & 1) == 0 ? low[(axis + 1) % 3] : high[(axis + 1) % 3], (edge & 2) == 0 ? low[(axis + 2) % 3] : high[(axis + 2) % 3]);

            if (Math.Abs(facing[axis]) < 1e-12)
            {
                continue;
            }

            p[axis] = through[axis] - (Enumerable.Range(0, 3).Where(c => c != axis).Sum(c => facing[c] * (p[c] - through[c])) / facing[axis]);

            if (p[axis] >= low[axis] - 1e-9 && p[axis] <= high[axis] + 1e-9)
            {
                corners.Add(p);
            }
        }

        return corners;
    }

    /// <summary>A cross-section's outlines are cut at the plane too, by the same identity on length.</summary>
    [Fact]
    public void TheOutlinesAreCutAtThePlane()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole"));
        var cut = CuttingPlane.Make(scene, "yz", 0.71);
        var all = ViewportPicture.Rims(scene);
        var near = CuttingPlane.Clip(cut, all);
        var far = CuttingPlane.Clip(cut with { KeepsPositive = true }, all);

        Assert.Equal(1.0, (Length(near) + Length(far)) / Length(all), 12);
        Assert.True(Length(near) > 0.0 && Length(far) > 0.0);
        Assert.All(near, line => Assert.All(Along(line, 0), x => Assert.True(x <= 0.71 + 1e-12)));

        // And that is what the picture draws.
        var drawn = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "rims").Lines;

        Assert.Equal(Length(near), Length(drawn), 9);
    }

    /// <summary>The metal on the plane is each electrode's own section, at its size.</summary>
    /// <remarks>
    /// The lens is a tube of 24 mm between radii of 5 and 12 mm, so the plane through its axis cuts
    /// two rectangles of 24 by 7. Sampled, the edge is within a cell of that all the way round.
    /// </remarks>
    [Fact]
    public void TheMetalOnThePlaneIsTheElectrodesSection()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy");
        var layer = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "cut");
        var center = Enumerable.Range(1, layer.Meshes.Count - 1)
            .Single(m => CuttingPlane.At(scene, null, cut, m)!.Name == "center");
        var cell = cut.Surface.Across[1] - cut.Surface.Across[0];
        var across = cut.Surface.Deep[1] - cut.Surface.Deep[0];
        var area = Area(layer.Meshes[center]);

        output.WriteLine($"{area:F3} mm2 against {2 * 24 * 7}, cells of {cell:F3} by {across:F3} mm");

        Assert.Equal(4, layer.Meshes.Count);
        Assert.InRange(area, 2 * (24 - (2 * cell)) * (7 - (2 * across)), 2 * 24 * 7 * (1 + 1e-9));
    }

    /// <summary>A click on the plane names the electrode whose metal is there, and nothing in the field.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("entrance")]
    public void AClickOnThePlaneNamesTheMetalThere(string? hide)
    {
        var path = Template("einzel-lens");
        var scene = ViewportCommand.Execute(path);
        var solve = Compile(path).Fields[0].Solve!;
        var camera = new ViewportCamera(scene, ViewportPicture.Views["side"]);
        var cut = CuttingPlane.Make(scene, "xy").Facing(camera.Matrix(1.6));
        var hidden = new HashSet<string>(hide is null ? [] : [hide], StringComparer.Ordinal);
        var picture = ViewportPicture.Compose(scene, 1.0, hidden, cut);
        var cell = cut.Surface.Across[1] - cut.Surface.Across[0];
        var named = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < 60; i++)
        {
            for (var j = 0; j < 40; j++)
            {
                var (across, up) = ((2.0 * (i + 0.5) / 60) - 1.0, (2.0 * (j + 0.5) / 40) - 1.0);
                var picked = camera.Pick(picture, 1.6, across, up);

                if (picked.Layer != "cut")
                {
                    continue;
                }

                var (x, y, _) = picked.PointMm;
                var here = solve.Electrodes.MinBy(e => e.SignedDistance(1e-3 * x, 1e-3 * Math.Abs(y)))!;
                var depth = 1e3 * here.SignedDistance(1e-3 * x, 1e-3 * Math.Abs(y));
                var holding = ViewportElectrodes.Under(scene, hidden, picture, camera, 1.6, across, up, cut);

                if (holding is null)
                {
                    Assert.True(depth > -2.0 * cell || here.Name == hide, $"({x:F2}, {y:F2}) is {-depth:F2} mm inside {here.Name}");
                }
                else
                {
                    Assert.Equal(here.Name, holding.Name);
                    Assert.True(depth <= 0.0);
                    named[holding.Name] = named.GetValueOrDefault(holding.Name) + 1;
                }
            }
        }

        output.WriteLine(string.Join(", ", named.Select(n => $"{n.Key} {n.Value}")));

        Assert.Equal(solve.Electrodes.Select(e => e.Name).Where(n => n != hide).Order(), named.Keys.Order());
    }

    /// <summary>Whatever it is looked at from, the side kept is behind the plane and the lines are in front of it.</summary>
    [Fact]
    public void TheCutOpensTowardTheViewer()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));

        foreach (var view in new[] { (-32.0, 24.0), (32.0, -24.0), (150.0, 24.0), (70.0, -50.0), (-110.0, 10.0) })
        {
            var matrix = Framing.Measure(scene, view.Item1, view.Item2).Matrix(1.6);

            foreach (var plane in new[] { "xy", "xz", "yz" })
            {
                // The gap, for the plane across the axis: the middle of the lens is a tube's inside
                // and has no equipotential in it.
                var cut = CuttingPlane.Make(scene, plane, plane == "yz" ? 33.0 : null).Facing(matrix);
                var deeper = matrix[2 + (4 * cut.Normal)] * (cut.KeepsPositive ? 1.0 : -1.0);

                Assert.True(deeper > 0.0, $"{plane} from {view}");
                Assert.Equal(!cut.KeepsPositive, cut.LinesOnPositive);

                var lines = CuttingPlane.Equipotentials(cut, 500.0, 500.0, null);

                Assert.NotEmpty(lines);
                Assert.All(lines, line => Assert.All(
                    Along(line, cut.Normal), at => Assert.True((at > cut.OffsetMm) == cut.LinesOnPositive)));
            }
        }
    }

    /// <summary>A beam lying along the plane is drawn over it, and a flight through the plane stays through it.</summary>
    [Fact]
    public void ABeamAlongThePlaneIsDrawnInFrontOfIt()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy");
        var length = cut.Surface.Across[^1] - cut.Surface.Across[0];

        // The normal is z and the lines are on its positive face.
        PictureLine[] beam = [Line(0.4, -0.4), Line(-0.9, -0.2), Line(0.1, 0.3)];
        var over = CuttingPlane.Lifted(cut, beam, CuttingPlane.Lift(cut, beam));

        Assert.All(over, line => Assert.All(Along(line, 2), z => Assert.True(z > 0.0)));
        Assert.All(over.Zip(beam), pair => Assert.Equal(Along(pair.Second, 0), Along(pair.First, 0)));

        PictureLine[] through = [Line(-60.0, 60.0)];
        var shifted = CuttingPlane.Lifted(cut, through, CuttingPlane.Lift(cut, through));

        Assert.Contains(Along(shifted[0], 2), z => z < 0.0);
        Assert.InRange(Along(shifted[0], 2).First() + 60.0, 0.0, (CuttingPlane.FlightReach + 0.001) * length);
    }

    /// <summary>A plane along the seam of an electrode written as two halves shows it whole.</summary>
    /// <remarks>
    /// A slotted rod is two halves that meet on a plane, and that plane is the instrument's own
    /// middle, where a cut goes when nobody says. A point exactly on the seam is in one half, the
    /// other or neither by the last bit, which drew the three-section trap's rods as squiggles.
    /// The halves here meet at y = 0.1 + 0.2, which is not the 0.3 the plane is asked for at.
    /// </remarks>
    [Fact]
    public void APlaneAlongASeamShowsTheMetalWhole()
    {
        var scene = ViewportCommand.Execute(Write("halves", Halves));
        var cut = CuttingPlane.Make(scene, "xz", 0.3);
        var layer = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "cut");
        var area = layer.Meshes.Skip(1).Sum(Area);

        output.WriteLine($"{area:F2} mm2 of metal against {12 * 8}");

        Assert.InRange(area, 0.95 * 12 * 8, 1.0001 * 12 * 8);
        Assert.Equal(0.3, cut.OffsetMm);

        // And the kept half's own face on the seam is not drawn in the plane's place: 96 mm2 of
        // it, which came through the plane in stripes.
        foreach (var side in new[] { true, false })
        {
            var kept = Metal(scene, cut with { KeepsPositive = side });

            Assert.True(Seam(Metal(scene, null)) > 90.0);
            Assert.Equal(0.0, Seam(kept));
            Assert.True(kept.Sum(Area) > 90.0);
        }

        static double Seam(IEnumerable<PictureMesh> meshes) => meshes.Sum(mesh => Area(mesh with
        {
            Triangles =
            [
                .. Enumerable.Range(0, mesh.Triangles.Count / 3)
                    .Select(t => mesh.Triangles.Skip(3 * t).Take(3).ToArray())
                    .Where(t => t.All(v => Math.Abs(mesh.VerticesMm[(3 * v) + 1] - 0.3) < 1e-3))
                    .SelectMany(t => t),
            ],
        }));
    }

    /// <summary>The reach is of the plane's longer side, whichever axis that is along.</summary>
    [Fact]
    public void TheReachIsOfTheLongerSide()
    {
        var made = CuttingPlane.Make(ViewportCommand.Execute(Template("einzel-lens")), "xy");
        var across = new ViewportCut
        {
            Plane = "xy", OffsetMm = 0.0, LowestOffsetMm = -1.0, HighestOffsetMm = 1.0,
            Surface = made.Surface with { Across = [0.0, 10.0], Deep = [0.0, 100.0] },
        };
        var along = across with { Surface = made.Surface with { Across = [0.0, 100.0], Deep = [0.0, 10.0] } };

        // 2 mm behind a plane 100 mm long is within its 3; of 10 mm it would be past 0.3.
        PictureLine[] beam = [Line(-2.0, -2.0)];

        Assert.Equal(2.05, CuttingPlane.Lift(across, beam), 9);
        Assert.Equal(CuttingPlane.Lift(along, beam), CuttingPlane.Lift(across, beam));
    }

    /// <summary>An ion that flew far along z does not stretch a cross-section's plane after it.</summary>
    [Fact]
    public void AnIonAlongTheDepthDoesNotStretchThePlane()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole"));
        var strayed = scene with
        {
            Trajectories = [.. scene.Trajectories, scene.Trajectories[0] with { PointsMm = [[0.0, 0.0, 0.0], [0.0, 0.0, 2000.0]] }],
        };

        foreach (var plane in new[] { "xy", "xz", "yz" })
        {
            var (was, now) = (CuttingPlane.Make(scene, plane), CuttingPlane.Make(strayed, plane));

            Assert.Equal((was.OffsetMm, was.LowestOffsetMm, was.HighestOffsetMm), (now.OffsetMm, now.LowestOffsetMm, now.HighestOffsetMm));
            Assert.Equal((was.Surface.Across[^1], was.Surface.Deep[^1]), (now.Surface.Across[^1], now.Surface.Deep[^1]));
            Assert.Equal(was.Surface.Plateaus.Count, now.Surface.Plateaus.Count);
        }
    }

    /// <summary>Where the first phase takes the metal past what was declared, the colors run to what it holds then.</summary>
    /// <remarks>
    /// The lens is declared at 500 V and its first phase puts it at 5000: the plane is the field in
    /// that phase, and a scale ending at 500 would paint all of it one red. With the phase at
    /// 300 the declared 500 is the wider, and the electrodes are still painted by it.
    /// </remarks>
    [Theory]
    [InlineData(5000.0, 5000.0)]
    [InlineData(300.0, 500.0)]
    public void ThePlanesScaleHoldsWhatTheFirstPhaseHolds(double first, double ends)
    {
        var path = Template("einzel-lens");
        var model = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;

        model["sequence"] = System.Text.Json.Nodes.JsonNode.Parse($$"""
            [
              { "name": "first", "duration": { "value": 1, "unit": "us" }, "set": { "centerPotential": { "value": {{first}}, "unit": "V" } } },
              { "name": "then", "duration": { "value": 1, "unit": "us" } }
            ]
            """);

        var scene = ViewportCommand.Execute(Write($"phased-{first}", model.ToJsonString()));
        var cut = CuttingPlane.Make(scene, "xy");
        var scale = ViewportPicture.Scales(scene, cut).Single(r => r.Quantity is "field" or "potential");

        Assert.Equal(ends, scale.High, 6);
        Assert.Equal(first, cut.Surface.Plateaus.Max(p => p.PotentialV), 6);

        // So the metal at the top of the field is not past the end of the ramp.
        var highest = Enumerable.Range(0, cut.Surface.Across.Count).Max(i => cut.Surface.Drawn(i, cut.Surface.Deep.Count / 4));

        Assert.True(highest <= scale.High * (1.0 + 1e-9));
    }

    /// <summary>The legend of a cut picture has one potential scale, the electrodes', where the field is only theirs.</summary>
    /// <remarks>
    /// The C-trap's rods hold 500 V, and read beside metal the interpolant is past it. Colors run
    /// to that would leave the plane pale beside rods at full color.
    /// </remarks>
    [Fact]
    public void ThePlaneIsOnTheElectrodesScale()
    {
        var scene = ViewportCommand.Execute(Template("c-trap"));
        var cut = CuttingPlane.Make(scene, "xy");

        var rows = ViewportPicture.Scales(scene, cut);

        Assert.Equal(["energy", "potential"], rows.Select(r => r.Quantity));
        Assert.Equal((-500.0, 500.0), (rows[1].Low, rows[1].High));
        Assert.Equal(rows, ViewportPicture.Scales(scene));
    }

    /// <summary>With no offset given, the plane is through the axis the instrument is built round, or its middle.</summary>
    /// <remarks>
    /// The C-trap is drawn from x = 0 outward and either way of z = 0; the lens runs from x = 0 along
    /// its beam and is round its axis.
    /// </remarks>
    [Theory]
    [InlineData("einzel-lens", "xy", true)]
    [InlineData("einzel-lens", "xz", true)]
    [InlineData("einzel-lens", "yz", false)]
    [InlineData("c-trap", "xy", true)]
    [InlineData("c-trap", "yz", false)]
    public void APlaneNobodyPlacedIsWhereTheInstrumentIsBuiltRound(string model, string plane, bool zero)
    {
        var cut = CuttingPlane.Make(ViewportCommand.Execute(Template(model)), plane);

        output.WriteLine($"{cut.LowestOffsetMm:F2} to {cut.HighestOffsetMm:F2}: {cut.OffsetMm:F2}");

        Assert.Equal(zero ? 0.0 : 0.5 * (cut.LowestOffsetMm + cut.HighestOffsetMm), cut.OffsetMm);
    }

    /// <summary>Drawing a scene and cutting it solves once, and moving the plane not again.</summary>
    [Fact]
    public void CuttingSolvesNothing()
    {
        var path = Template("einzel-lens");

        using var counting = FieldAssembly.CountBuildsForTest(out var builds);

        var scene = ViewportCommand.Execute(path);
        CuttingPlane.Make(scene, "xy");
        CuttingPlane.Make(scene, "yz", 40.0);

        Assert.Equal(1, builds.Builds);
    }

    /// <summary><c>--cut</c> draws it, says so in the file and the JSON, and refuses what it cannot cut.</summary>
    [Fact]
    public void AStillIsCutOpen()
    {
        var model = Template("einzel-lens");
        var png = Path.Combine(_root, "cut.png");

        var (code, stdout, _) = Cli(
            "render", "still", model, "--cut", "yz", "--offset-mm", "48", "--out", png,
            "--width-px", "300", "--height-px", "200", "--json");

        Assert.Equal(0, code);

        var json = JsonDocument.Parse(stdout).RootElement;

        Assert.Equal("yz", json.GetProperty("cut").GetString());
        Assert.Equal(48.0, json.GetProperty("cutOffsetMm").GetDouble());
        Assert.Contains("opened on the yz plane at x = 48 mm", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(png)), StringComparison.Ordinal);

        Refused("/args/--offset-mm", "render", "still", model, "--offset-mm", "3", "--dry-run", "--json");
        Refused("/args/--offset-mm", "render", "still", model, "--cut", "yz", "--offset-mm", "900", "--dry-run", "--json");
        Refused("/args/--cut", "render", "still", model, "--cut", "zx", "--dry-run", "--json");
    }

    private void Refused(string at, params string[] args)
    {
        var (code, stdout, _) = Cli(args);

        output.WriteLine(stdout);

        Assert.Equal(1, code);
        Assert.Equal(at, JsonDocument.Parse(stdout).RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    private static PictureLine Line(double from, double to) =>
        new([10, 1, from, 80, 1, 0.5 * (from + to), 150, 1, to], 0, 0, 0);

    private static IReadOnlyList<PictureMesh> Metal(ViewportOutcome scene, ViewportCut? cut) =>
        ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "conductors").Meshes;

    private static double[] Along(PictureLine line, int axis) =>
        [.. line.PointsMm.Where((_, p) => p % 3 == axis)];

    private static double Length(IEnumerable<PictureLine> lines) => lines.Sum(line =>
    {
        var total = 0.0;

        for (var p = 3; p + 2 < line.PointsMm.Count; p += 3)
        {
            var (x, y, z) = (line.PointsMm[p] - line.PointsMm[p - 3], line.PointsMm[p + 1] - line.PointsMm[p - 2], line.PointsMm[p + 2] - line.PointsMm[p - 1]);
            total += Math.Sqrt((x * x) + (y * y) + (z * z));
        }

        return total;
    });

    private static double Area(PictureMesh mesh)
    {
        var total = 0.0;

        for (var t = 0; t + 2 < mesh.Triangles.Count; t += 3)
        {
            double P(int corner, int axis) => mesh.VerticesMm[(3 * mesh.Triangles[t + corner]) + axis];

            var (ux, uy, uz) = (P(1, 0) - P(0, 0), P(1, 1) - P(0, 1), P(1, 2) - P(0, 2));
            var (vx, vy, vz) = (P(2, 0) - P(0, 0), P(2, 1) - P(0, 1), P(2, 2) - P(0, 2));
            var (cx, cy, cz) = ((uy * vz) - (uz * vy), (uz * vx) - (ux * vz), (ux * vy) - (uy * vx));

            total += 0.5 * Math.Sqrt((cx * cx) + (cy * cy) + (cz * cz));
        }

        return total;
    }

    /// <summary>In a uniform field of 2 kV/m the strength is 2000 V/m at every point of the plane.</summary>
    /// <remarks>
    /// A closed form the cut has no part in, on two planes, one of which the field lies in and one
    /// across it. The scale's top is then that strength and its foot three decades below.
    /// </remarks>
    [Theory]
    [InlineData("xy")]
    [InlineData("yz")]
    public void InAUniformFieldTheStrengthIsTheFieldEverywhere(string plane)
    {
        var scene = ViewportCommand.Execute(Write("uniform", Uniform));
        var cut = CuttingPlane.Make(scene, plane, strength: true);
        var strengths = cut.StrengthVPerM!.Where(double.IsFinite).ToList();

        Assert.True(cut.ByStrength);
        Assert.True(strengths.Count > 30_000);
        Assert.All(strengths, e => Assert.Equal(2000.0, e, 9));
        Assert.Equal((2.0, 2000.0), (Math.Round(cut.StrengthScale!.Value.Low, 9), Math.Round(cut.StrengthScale!.Value.High, 9)));
        Assert.Equal(1.0, cut.StrengthFraction(2000.0), 12);
        Assert.Equal(0.0, cut.StrengthFraction(2.0), 12);
        Assert.Equal(0.5, cut.StrengthFraction(Math.Sqrt(2.0 * 2000.0)), 12);

        // Colored at the strong end of its own ramp, and not by the potential.
        var mesh = ViewportPicture.Compose(scene, 1.0, null, cut).Single(l => l.Name == "cut").Meshes[0];
        var (r, g, b) = ColorRamp.Strength(1.0);

        Assert.Equal(r, mesh.Colors![0], 12);
        Assert.Equal(g, mesh.Colors[1], 12);
        Assert.Equal(b, mesh.Colors[2], 12);
    }

    /// <summary>
    /// Across the lens on its own axis, where the field has no part along the plane's normal, the
    /// strength read at a node is the gradient of the potential sampled round it - two readings of
    /// the field that share only the solve - and inside metal it is nothing.
    /// </summary>
    [Fact]
    public void OnTheLensAxisPlaneTheStrengthIsTheGradientOfThePotential()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy", 0.0, strength: true);
        var surface = cut.Surface;
        int nu = surface.Across.Count, nv = surface.Deep.Count;
        var strengths = cut.StrengthVPerM!;
        var compared = 0;
        var worst = 0.0;

        for (var i = 2; i + 2 < nu; i += 3)
        {
            for (var j = 2; j + 2 < nv; j += 3)
            {
                var k = (i * nv) + j;

                if (surface.Inside[k] is not null)
                {
                    Assert.Equal(0.0, strengths[k]);
                    continue;
                }

                // Clear of metal two nodes each way, so the difference is all field.
                var clear = true;

                for (var di = -2; di <= 2 && clear; di++)
                {
                    for (var dj = -2; dj <= 2 && clear; dj++)
                    {
                        clear = surface.Inside[((i + di) * nv) + j + dj] is null && double.IsFinite(surface.Values[((i + di) * nv) + j + dj]);
                    }
                }

                if (!clear || !(strengths[k] > 1e-3 * cut.StrengthScale!.Value.High))
                {
                    continue;
                }

                var du = (surface.Values[((i + 1) * nv) + j] - surface.Values[((i - 1) * nv) + j]) / ((surface.Across[i + 1] - surface.Across[i - 1]) * 1e-3);
                var dv = (surface.Values[(i * nv) + j + 1] - surface.Values[(i * nv) + j - 1]) / ((surface.Deep[j + 1] - surface.Deep[j - 1]) * 1e-3);
                var gradient = Math.Sqrt((du * du) + (dv * dv));

                worst = Math.Max(worst, Math.Abs(gradient - strengths[k]) / strengths[k]);
                compared++;
            }
        }

        output.WriteLine($"{compared} nodes compared; worst difference {worst:P3}");

        Assert.True(compared > 200, $"{compared} nodes compared");
        Assert.True(worst < 0.02, $"worst {worst:P3}");
    }

    /// <summary>
    /// The cells along a conductor's edge are not painted pale. A metal corner of a field cell takes
    /// the field beside it, so the edge of every electrode on the plane is colored by the strong field
    /// there and not by the zero inside the metal.
    /// </summary>
    [Fact]
    public void AnElectrodesEdgeIsPaintedAsTheFieldBesideIt()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy", 0.0, strength: true);
        var surface = cut.Surface;
        int nu = surface.Across.Count, nv = surface.Deep.Count;
        var strengths = cut.StrengthVPerM!;
        var field = CuttingPlane.Meshes(cut, null, 1.0, null)[0];
        var edge = new List<double>();
        var free = new List<double>();

        for (var i = 1; i + 1 < nu; i++)
        {
            for (var j = 1; j + 1 < nv; j++)
            {
                var k = (i * nv) + j;

                if (surface.Inside[k] is null)
                {
                    if (double.IsFinite(strengths[k]))
                    {
                        free.Add(cut.StrengthFraction(strengths[k]));
                    }

                    continue;
                }

                var beside = new List<double>();

                for (var di = -1; di <= 1; di++)
                {
                    for (var dj = -1; dj <= 1; dj++)
                    {
                        var n = ((i + di) * nv) + j + dj;

                        if (n != k && surface.Inside[n] is null && double.IsFinite(strengths[n]))
                        {
                            beside.Add(strengths[n]);
                        }
                    }
                }

                if (beside.Count == 0)
                {
                    continue;
                }

                // Stored as the field in the metal, painted as the field beside it.
                Assert.Equal(0.0, strengths[k]);
                Assert.Equal(beside.Average(), CuttingPlane.StrengthDrawn(cut, strengths, i, j), 9);

                var (r, g, b) = ColorRamp.Strength(cut.StrengthFraction(beside.Average()));
                Assert.Equal((r, g, b), (field.Colors![3 * k], field.Colors[(3 * k) + 1], field.Colors[(3 * k) + 2]));

                edge.Add(cut.StrengthFraction(beside.Average()));
            }
        }

        var dark = edge.Count(f => f > 0.5);

        output.WriteLine($"{edge.Count} edge nodes, {dark} painted past half the scale; the edges average {edge.Average():F3} of the scale and the free plane {free.Average():F3}");

        // Most of a lens's plane is the field-free inside of its tubes, and so are most of its edges;
        // but where the tubes face across a gap the field is strongest at the metal, and those edges
        // are painted dark - where, painted at the zero inside the metal, every one was the palest.
        Assert.True(edge.Count > 100, $"{edge.Count} edge nodes");
        Assert.True(dark > 20, $"{dark} edge nodes past half the scale");
    }

    /// <summary>
    /// A plane colored by strength is stated in the legend as such: the electrodes keep their
    /// potential row, and the plane has a field-strength row with the scale's two ends.
    /// </summary>
    [Fact]
    public void TheLegendStatesTheStrengthScale()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var cut = CuttingPlane.Make(scene, "xy", 0.0, strength: true);
        var scales = ViewportPicture.Scales(scene, cut);

        // The flight's energy first, as on any picture with a flight in it.
        Assert.Equal(["energy", "electrodes", "field strength"], scales.Select(s => s.Quantity));
        Assert.True(scales[2].Strength);
        Assert.Equal("V/m", scales[2].Unit);
        Assert.Equal(cut.StrengthScale!.Value, (scales[2].Low, scales[2].High));

        Assert.DoesNotContain(ViewportPicture.Scales(scene, CuttingPlane.Make(scene, "xy", 0.0)), s => s.Strength);

        // Topped at the 99th percentile of the field where there is field, not at the largest value,
        // which on a lens is at a tube's sharp end and is many times the rest.
        var free = cut.StrengthVPerM!.Where(e => double.IsFinite(e) && e > 0.0).Order().ToArray();

        output.WriteLine($"99th percentile {free[(int)Math.Floor(0.99 * (free.Length - 1))]:G4} V/m, largest {free[^1]:G4} V/m");

        Assert.Equal(free[(int)Math.Floor(0.99 * (free.Length - 1))], cut.StrengthScale!.Value.High);
        Assert.True(free[^1] > 1.2 * cut.StrengthScale.Value.High);
    }

    /// <summary>
    /// <c>render still --cut-color field</c> draws another picture from <c>--cut-color potential</c>,
    /// says so, and is refused with no plane to color.
    /// </summary>
    [Fact]
    public void AStillCanColorTheCutByStrength()
    {
        var lens = Template("einzel-lens");
        var pictures = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        foreach (var color in new[] { "potential", "field" })
        {
            var file = Path.Combine(_root, $"lens-{color}.png");
            var (code, json, _) = Cli("render", "still", lens, "--cut", "xy", "--cut-color", color, "--view", "side", "--width-px", "200", "--height-px", "120", "--out", file, "--json");

            Assert.Equal(0, code);
            Assert.Equal(color, JsonDocument.Parse(json).RootElement.GetProperty("cutColor").GetString());
            pictures[color] = File.ReadAllBytes(file);
        }

        Assert.NotEqual(pictures["potential"], pictures["field"]);

        var (refused, said, _) = Cli("render", "still", lens, "--cut-color", "field", "--dry-run", "--json");

        Assert.Equal(1, refused);
        Assert.Contains("/args/--cut-color", said, StringComparison.Ordinal);
    }

    private const string Halves = """
        {
          "schemaVersion": "0.33",
          "name": "halves",
          "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [-9, 5, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 10, "unit": "V" }
          },
          "fields": [ { "type": "solved3d", "solve3d": {
            "minX": { "value": -10, "unit": "mm" }, "maxX": { "value": 10, "unit": "mm" },
            "minY": { "value": -10, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
            "minZ": { "value": -10, "unit": "mm" }, "maxZ": { "value": 10, "unit": "mm" },
            "cellSize": { "value": 1.3, "unit": "mm" },
            "electrodes": [
              { "name": "upper", "shape": "box", "potential": { "value": 100, "unit": "V" },
                "minX": { "value": -6, "unit": "mm" }, "maxX": { "value": 6, "unit": "mm" },
                "minY": { "value": 0.30000000000000004, "unit": "mm" }, "maxY": { "value": 3, "unit": "mm" },
                "minZ": { "value": -4, "unit": "mm" }, "maxZ": { "value": 4, "unit": "mm" } },
              { "name": "lower", "shape": "box", "potential": { "value": 100, "unit": "V" },
                "minX": { "value": -6, "unit": "mm" }, "maxX": { "value": 6, "unit": "mm" },
                "minY": { "value": -3, "unit": "mm" }, "maxY": { "value": 0.3, "unit": "mm" },
                "minZ": { "value": -4, "unit": "mm" }, "maxZ": { "value": 4, "unit": "mm" } }
            ] } } ],
          "detector": { "planePoint": { "value": [9, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "maximumFlightTime": { "value": 100, "unit": "us" } }
        }
        """;

    private const string Uniform = """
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
        """;

    private static CompiledModel Compile(string path)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)));

        Assert.True(validation.IsValid);

        return validation.Model!;
    }

    private string Write(string name, string text)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, text);

        return path;
    }

    private string Template(string name)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, name + ".json");

        if (!File.Exists(path))
        {
            Assert.Equal(0, Cli("new", path, "--from-template", name).Code);
        }

        return path;
    }

    private static (int Code, string Out, string Error) Cli(params string[] args)
    {
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        var (previousOut, previousError) = (Console.Out, Console.Error);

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
