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
