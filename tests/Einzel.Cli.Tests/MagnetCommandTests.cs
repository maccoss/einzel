using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>A magnet put into a model, moved and taken out by a command.</summary>
[Collection("console")]
public sealed class MagnetCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-magnet").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Model(string kind = "example", string name = "free-flight")
    {
        var path = Path.Combine(_root, name + ".json");
        ProjectCommands.New(path, kind, name);
        File.WriteAllText(path, ModelJson.Write(ModelJson.Parse(File.ReadAllText(path))));

        return path;
    }

    private static CompiledModel Compiled(string path) =>
        ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path)).Model!;

    /// <summary>
    /// One put nowhere in particular is on the ions' way and turns them by about 30 degrees. By how much exactly is a circle's arithmetic:
    /// the sine of the angle is the way through over the radius, m v / (q B).
    /// </summary>
    [Fact]
    public void OnePutNowhereInParticularTurnsTheIon()
    {
        var path = Model();
        var before = File.ReadAllText(path);
        Assert.Equal(0, Program.Main(["magnet", "add", path]));
        Assert.Equal(["magnet 1"], MagnetCommand.Names(path));

        var model = Compiled(path);
        var magnet = Assert.Single(model.Fields, f => f.IsMagnetic);
        var box = magnet.Region!;
        Assert.Equal((0.0, 0.0), (magnet.FluxDensity.X, magnet.FluxDensity.Y));
        Assert.True(magnet.FluxDensity.Z > 0.0);

        var radius = model.MassSi * model.LaunchSpeedSi() / (model.ChargeSi * magnet.FluxDensity.Z);
        var sine = (box.MaxX - box.MinX) / radius;
        Assert.InRange(Math.Asin(sine) * 180.0 / Math.PI, 27.0, 33.0);

        var scene = ViewportCommand.Execute(path);
        var last = Assert.Single(scene.Trajectories).PointsMm;
        var (a, b) = (last[^2], last[^1]);
        // B along z pushes a positive ion that goes along x toward -y.
        var slope = (b[1] - a[1]) / Math.Sqrt(Math.Pow(b[0] - a[0], 2) + Math.Pow(b[1] - a[1], 2));
        Assert.Equal(-sine, slope, 1e-6);

        var mark = Assert.Single(ViewportMarks.Of(scene), m => m.Kind == PlaceKind.Magnet);
        Assert.Equal("Magnet 1", mark.Title);
        Assert.Equal(1e3 * radius, mark.Magnet!.TurnRadiusMm!.Value, 1e-9 * radius);
        Assert.Contains("along z", mark.Lines()[0], StringComparison.Ordinal);
        Assert.Contains("mm radius", mark.Lines()[1], StringComparison.Ordinal);

        // Taken out again, nothing is left of it.
        Assert.Equal(0, Program.Main(["magnet", "remove", path, "--magnet", "1"]));
        Assert.Equal(before, File.ReadAllText(path));
    }

    /// <summary>Every template and example takes one or says why not, and gives it back: what is left is the document there was.</summary>
    [Fact]
    public void EveryInstrumentTakesOne()
    {
        var taken = 0;

        foreach (var name in DeviceTemplates.Names())
        {
            var path = Model("template", name);
            var before = File.ReadAllText(path);
            var (text, outcome) = MagnetCommand.Add(path);

            if (!outcome.Applied)
            {
                // A density has no magnet, and an ion in a phase that follows one has none either.
                Assert.Contains(outcome.Errors, e => e.Code == ErrorCodes.RegimeInvalid);
                continue;
            }

            taken++;
            File.WriteAllText(path, text);
            var (again, removed) = MagnetCommand.Remove(path, "magnet 1");
            Assert.True(removed.Applied, name);
            Assert.Equal(before, again);
        }

        Assert.True(taken > 15, $"{taken} of them took one");
    }

    /// <summary>Its strength and corners are what was said, and each is a setting; ions that go along z are turned by a field across them.</summary>
    [Fact]
    public void WhatWasSaidIsWhatItIs()
    {
        var path = Model();
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--tesla", "0,-0.2,0", "--from-mm", "10,-4,-5", "--to-mm", "20,4,6"]));

        var settings = OutlineCommand.Execute(path).Settings.Where(s => s.Path.StartsWith("fields/1/", StringComparison.Ordinal)).ToDictionary(s => s.Path[9..], s => s.Value);
        Assert.Equal(-0.2, settings["fluxDensity/y"]);
        Assert.Equal((10.0, 20.0), (settings["region/minX"], settings["region/maxX"]));
        Assert.Equal((-4.0, 4.0), (settings["region/minY"], settings["region/maxY"]));
        Assert.Equal((-5.0, 6.0), (settings["region/minZ"], settings["region/maxZ"]));

        Assert.Equal(0, Program.Main(["outline", path, "--set", "source/direction/z=1", "--set", "source/direction/x=0"]));
        var along = ModelJson.Parse(MagnetCommand.Add(path).Text).Fields![^1].FluxDensity!.Value;
        Assert.Equal((0.0, 0.0), (along[0], along[2]));
        Assert.True(along[1] > 0.0);
    }

    /// <summary>
    /// Given its corners and not its strength, it is the way through along the flight that the bend is worked out over, however tall and deep the box is.
    /// </summary>
    [Fact]
    public void ItBendsByTheWidthTheIonsCross()
    {
        var path = Model();
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--from-mm", "-600,-400,-7", "--to-mm", "-550,300,9"]));

        var model = Compiled(path);
        var radius = model.MassSi * model.LaunchSpeedSi() / (model.ChargeSi * model.Fields[^1].FluxDensity.Z);
        Assert.InRange(0.050 / radius, 0.47, 0.53);
    }

    /// <summary>For an ion that starts at rest there is no bend to work out and no circle to give, and one of no strength says that it has none.</summary>
    [Fact]
    public void OneForAnIonAtRestIsOfAnOrdinaryStrength()
    {
        var path = Model("example", "accelerating-gap");
        Assert.Equal(0.0, Compiled(path).LaunchSpeedSi());
        Assert.Equal(0, Program.Main(["magnet", "add", path]));
        Assert.Equal(0.1, Compiled(path).Fields[^1].FluxDensity.Z);
        Assert.Null(MagnetCommand.Marks(Compiled(path)).Single().TurnRadiusMm);

        Assert.Equal(0, Program.Main(["outline", path, "--set", "fields/1/fluxDensity/z=0"]));
        var mark = ViewportMarks.Of(ViewportCommand.Execute(path)).Single(m => m.Kind == PlaceKind.Magnet);
        Assert.StartsWith("It has no strength yet.", Assert.Single(mark.Lines()), StringComparison.Ordinal);
    }

    /// <summary>A side keeps the unit it is written in.</summary>
    [Fact]
    public void ASideInAnotherUnitGoesAsFar()
    {
        var path = Model();
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--from-mm", "10,-4,-5", "--to-mm", "20,4,6"]));
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        root["fields"]![1]!["region"]!["maxX"] = new System.Text.Json.Nodes.JsonObject { ["value"] = 2.0, ["unit"] = "cm" };
        File.WriteAllText(path, root.ToJsonString());

        Assert.Equal(0, Program.Main(["magnet", "move", path, "--magnet", "1", "--by-mm", "3,0"]));
        var region = ModelJson.Parse(File.ReadAllText(path)).Fields![1].Region!;
        Assert.Equal((13.0, 2.3, "cm"), (region.MinX!.Value, region.MaxX!.Value, region.MaxX.Unit));
    }

    /// <summary>Every corner of the box is on the picture, from whichever side it is looked at.</summary>
    [Theory]
    [InlineData(-32.0, -24.0)]
    [InlineData(32.0, -24.0)]
    [InlineData(-32.0, 24.0)]
    public void AllOfItIsOnThePicture(double yaw, double pitch)
    {
        var path = Model();
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--from-mm", "-700,-400,-400", "--to-mm", "-300,400,400"]));
        var scene = ViewportCommand.Execute(path);
        var magnet = scene.Ends!.Magnets.Single();
        double[] matrix = [.. Framing.Measure(scene, yaw, pitch).Matrix(1.5)];

        for (var corner = 0; corner < 8; corner++)
        {
            double[] at = [.. Enumerable.Range(0, 3).Select(a => ((corner >> a) % 2 == 0 ? magnet.LowMm : magnet.HighMm)[a])];
            Assert.All(Enumerable.Range(0, 2), row => Assert.InRange((matrix[row] * at[0]) + (matrix[4 + row] * at[1]) + (matrix[8 + row] * at[2]) + matrix[12 + row], -1.0, 1.0));
        }
    }

    /// <summary>Moved, both its sides along that axis go and nothing else does, whether numbers or formulas place them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothSidesGo(bool formulas)
    {
        var path = Model("template", "einzel-lens");
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--from-mm", "10,-4,-5", "--to-mm", "20,4,6"]));

        if (formulas)
        {
            var text = File.ReadAllText(path);
            var root = System.Text.Json.Nodes.JsonNode.Parse(text)!;
            var region = root["fields"]![1]!["region"]!;
            region["minX"] = new System.Text.Json.Nodes.JsonObject { ["expression"] = "entranceLength" };
            region["maxX"] = new System.Text.Json.Nodes.JsonObject { ["expression"] = "centerStart" };
            File.WriteAllText(path, root.ToJsonString());
        }

        var was = Compiled(path);
        Assert.Equal(0, Program.Main(["magnet", "move", path, "--magnet", "magnet 1", "--by-mm", "2.5,-1"]));
        var now = Compiled(path);
        var (a, b) = (was.Fields[^1].Region!, now.Fields[^1].Region!);

        Assert.Equal([2.5, 2.5, -1.0, -1.0, 0.0, 0.0], new[] { b.MinX - a.MinX, b.MaxX - a.MaxX, b.MinY - a.MinY, b.MaxY - a.MaxY, b.MinZ - a.MinZ, b.MaxZ - a.MaxZ }.Select(d => Math.Round(1e3 * d, 9)));
        Assert.Equal((was.DetectorPoint, was.SourcePosition), (now.DetectorPoint, now.SourcePosition));
        Assert.Equal(was.Fields[^1].FluxDensity, now.Fields[^1].FluxDensity);
    }

    /// <summary>Each side goes by itself, outward for larger, and nothing else does: a formula two things use is left to the other.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachSideGoesByItself(bool formulas)
    {
        var path = Model("template", "einzel-lens");
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--from-mm", "10,-4,-5", "--to-mm", "20,4,6"]));

        if (formulas)
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            var region = root["fields"]![1]!["region"]!.AsObject();

            foreach (var (side, formula) in new[] { ("minX", "entranceLength"), ("maxX", "centerStart"), ("minY", "-boreRadius"), ("maxY", "boreRadius"), ("minZ", "-boreRadius"), ("maxZ", "boreRadius") })
            {
                region[side] = new System.Text.Json.Nodes.JsonObject { ["expression"] = formula };
            }

            File.WriteAllText(path, root.ToJsonString());
        }

        static double[] Bounds(CompiledModel m) => m.Fields[^1].Region! is var r ? [r.MinX, r.MaxX, r.MinY, r.MaxY, r.MinZ, r.MaxZ] : [];

        foreach (var (face, at) in PlaceCommand.Sides.Select((f, i) => (f, i)))
        {
            foreach (var grow in new[] { 1.5, -0.5 })
            {
                var was = Compiled(path);
                Assert.Equal(0, Program.Main(["magnet", "resize", path, "--magnet", "1", "--face", face, "--grow-mm", grow.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
                var now = Compiled(path);

                Assert.Equal(
                    Enumerable.Range(0, 6).Select(i => i != at ? 0.0 : i % 2 == 0 ? -grow : grow),
                    Bounds(now).Zip(Bounds(was), (b, a) => Math.Round(1e3 * (b - a), 9) + 0.0));
                Assert.Equal((was.DetectorPoint, was.SourcePosition, was.ToString()), (now.DetectorPoint, now.SourcePosition, now.ToString()));
            }
        }

        // The second change of a side is of the setting the first one made.
        Assert.Equal(formulas ? 6 : 0, ModelJson.Parse(File.ReadAllText(path)).Parameters!.Keys.Count(k => k.StartsWith("magnet1", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Each side seen from the side has a handle off it. Dragged, the box is drawn where the command then puts it, and pushed past the side across from it, it stops short.
    /// </summary>
    [Fact]
    public void ASideIsDraggedByItsHandle()
    {
        var path = Model("template", "einzel-lens");
        Assert.Equal(0, Program.Main(["magnet", "add", path, "--from-mm", "10,-4,-5", "--to-mm", "20,4,6"]));
        var scene = ViewportCommand.Execute(path);
        var mark = ViewportMarks.Of(scene).Single(m => m.Kind == PlaceKind.Magnet);
        double[] matrix = [.. Framing.Measure(scene, 0.0, 0.0).Matrix(800.0 / 600.0)];

        // Looking along z the two sides across it are seen square on.
        var handles = ViewportMarks.Selected(scene, mark, null, matrix, 800, 600).Handles;
        Assert.Equal(["low-x", "high-x", "low-y", "high-y"], handles.Select(h => h.Face));

        double[] tilted = [.. Framing.Measure(scene, -32.0, -24.0).Matrix(800.0 / 600.0)];
        var all = ViewportMarks.Selected(scene, mark, null, tilted, 800, 600).Handles;
        Assert.Equal(PlaceCommand.Sides, all.Select(h => h.Face));

        foreach (var handle in all)
        {
            // Outward by 2 mm on the screen, give or take the round step.
            var step = ViewportMarks.Resize(mark, handle, 2.0 * handle.AcrossPx, 2.0 * handle.DownPx);
            Assert.Equal((handle.Face, 2.0), (step.Face, step.Mm));

            var during = ViewportMarks.Selected(scene, mark, step, tilted, 800, 600);
            File.WriteAllText(path + ".after.json", PlaceCommand.Resize(path, mark.Name!, step.Face!, step.Mm).Text);
            var after = ViewportCommand.Execute(path + ".after.json");
            var then = ViewportMarks.Selected(after, ViewportMarks.Of(after).Single(m => m.Kind == PlaceKind.Magnet), null, tilted, 800, 600);

            // The box: the arrow's length follows it only once it is drawn again.
            Assert.Equal(then.Lines.Take(6).SelectMany(l => l).Select(v => Math.Round(v, 6) + 0.0), during.Lines.Take(6).SelectMany(l => l).Select(v => Math.Round(v, 6) + 0.0));
            // And the arrow is in the middle of it, where it begins.
            var ((ax, ay), (bx, by)) = ((during.Lines[6][0], during.Lines[6][1]), (then.Lines[6][0], then.Lines[6][1]));
            Assert.Equal((0.0, 0.0), (Math.Round(ax - bx, 6) + 0.0, Math.Round(ay - by, 6) + 0.0));
            Assert.Equal(then.Handles.SelectMany(h => new[] { Math.Round(h.XPx, 6), Math.Round(h.YPx, 6) }), during.Handles.SelectMany(h => new[] { Math.Round(h.XPx, 6), Math.Round(h.YPx, 6) }));

            var pushed = ViewportMarks.Resize(mark, handle, -99.0 * handle.AcrossPx, -99.0 * handle.DownPx);
            Assert.InRange(pushed.Mm, -11.0, -5.0);
            Assert.True(PlaceCommand.Resize(path, mark.Name!, pushed.Face!, pushed.Mm).Outcome.Applied);
        }

        // Moved, its handles go with it.
        var moved = ViewportMarks.SideHandles(mark, new ElectrodeStep('y', 3.0, [0.0, 3.0, 0.0]), matrix, 800, 600);
        Assert.Equal(3.0 * handles[3].DownPx, moved[0].YPx - handles[0].YPx, 1e-9);
    }

    /// <summary>One read from a file is as large as the file says, and a side or a distance that is none is refused.</summary>
    [Fact]
    public void WhatHasNoSideOfItsOwnIsNotResized()
    {
        static string Path(Action change) => Assert.Throws<EinzelException>(change).Errors[0].Path;

        var read = Model("example", "magnetic-sector-imported");
        Assert.Equal("/args/--magnet", Path(() => PlaceCommand.Resize(read, "1", "high-x", 1.0)));
        Assert.Contains("as large as the file says", Assert.Throws<EinzelException>(() => PlaceCommand.Resize(read, "1", "high-x", 1.0)).Errors[0].Constraint, StringComparison.Ordinal);
        var mark = ViewportMarks.Of(ViewportCommand.Execute(read)).Single(m => m.Kind == PlaceKind.Magnet);
        Assert.Empty(ViewportMarks.SideHandles(mark, null, [0.02, 0, 0, 0, 0, 0.02, 0, 0, 0, 0, 0.001, 0, -1.0, 0, 0, 1], 800, 600));

        var path = Model();
        Assert.Equal(0, Program.Main(["magnet", "add", path]));
        Assert.Equal("/args/--face", Path(() => PlaceCommand.Resize(path, "1", "radius", 1.0)));
        Assert.Equal("/args/--grow-mm", Path(() => PlaceCommand.Resize(path, "1", "high-x", 0.0)));
        Assert.Equal("/args/--grow-mm", Path(() => PlaceCommand.Resize(path, "1", "high-x", double.NaN)));

        // Smaller than nothing is the model's to refuse.
        Assert.False(PlaceCommand.Resize(path, "1", "high-x", -1e4).Outcome.Applied);
    }

    /// <summary>One read from a file has the file's box, and goes by its offset.</summary>
    [Fact]
    public void OneFromAFileGoesByItsOffset()
    {
        var path = Model("example", "magnetic-sector-imported");
        var was = Assert.Single(ViewportMarks.Of(ViewportCommand.Execute(path)), m => m.Kind == PlaceKind.Magnet);
        Assert.StartsWith("Read from a file, up to ", was.Lines()[0], StringComparison.Ordinal);

        // Along the way its samples do not change, so the flight is what it was.
        Assert.Equal(0, Program.Main(["magnet", "move", path, "--magnet", "1", "--by-mm", "0,0,3"]));
        var now = Assert.Single(ViewportMarks.Of(ViewportCommand.Execute(path)), m => m.Kind == PlaceKind.Magnet);
        Assert.Equal([0.0, 0.0, 3.0], now.PointMm.Zip(was.PointMm, (b, a) => Math.Round(b - a, 9)));
        Assert.Equal(was.Magnet!.HighMm[0] - was.Magnet.LowMm[0], now.Magnet!.HighMm[0] - now.Magnet.LowMm[0], 1e-9);
    }

    /// <summary>What does not fit is refused by the flag it came by.</summary>
    [Fact]
    public void WhatIsNoMagnetIsRefused()
    {
        var path = Model();

        string Path(Action act) => Assert.Throws<EinzelException>(act).Errors[0].Path;

        Assert.Equal("/args/--to-mm", Path(() => MagnetCommand.Add(path, null, [0, 0, 0])));
        Assert.Equal("/args/--from-mm", Path(() => MagnetCommand.Add(path, null, null, [0, 0, 0])));
        Assert.Equal("/args/--to-mm", Path(() => MagnetCommand.Add(path, null, [0, 0, 0], [1, 0, 1])));
        Assert.Equal("/args/--tesla", Path(() => MagnetCommand.Add(path, [0, 0, 0])));
        Assert.Equal("/args/--magnet", Path(() => MagnetCommand.Remove(path, "1")));

        File.WriteAllText(path, MagnetCommand.Add(path).Text);
        Assert.Equal("/args/--magnet", Path(() => MagnetCommand.Remove(path, "2")));
        Assert.Equal("/args/--facing", Path(() => PlaceCommand.Turn(path, PlaceKind.Magnet, "magnet 1", [1, 0, 0])));
    }

    /// <summary>
    /// One everywhere has no sides to draw or to move, and is still one of the magnets by number; and a model whose only field it was is
    /// left with a space that has nothing in it.
    /// </summary>
    [Fact]
    public void OneWithoutSidesIsCountedAndNotDrawn()
    {
        var path = Model();
        var model = ModelJson.Parse(MagnetCommand.Add(path).Text);
        File.WriteAllText(path, ModelJson.Write(model with { Fields = [model.Fields![^1] with { Region = null }] }));
        File.WriteAllText(path, MagnetCommand.Add(path).Text);

        Assert.Equal(["magnet 1", "magnet 2"], MagnetCommand.Names(path));
        Assert.Equal("magnet 2", Assert.Single(ViewportMarks.Of(ViewportCommand.Execute(path)), m => m.Kind == PlaceKind.Magnet).Name);
        Assert.Contains("no sides", Assert.Throws<EinzelException>(() => PlaceCommand.Move(path, PlaceKind.Magnet, "1", [1, 0, 0])).Errors[0].Constraint, StringComparison.Ordinal);

        File.WriteAllText(path, MagnetCommand.Remove(path, "2").Text);
        var (text, outcome) = MagnetCommand.Remove(path, "1");
        Assert.True(outcome.Applied);
        Assert.Equal("fieldFree", Assert.Single(ModelJson.Parse(text).Fields!).Type);
    }

    /// <summary>A magnet far wider than the ions need does not leave them a corner of the picture; one about their size is shown whole.</summary>
    [Fact]
    public void AWideOneDoesNotShrinkTheRest()
    {
        var path = Model();
        var alone = Framing.Around(Framing.Points(ViewportCommand.Execute(path)), 0.0, 0.0);
        var text = File.ReadAllText(path);

        File.WriteAllText(path, MagnetCommand.Add(path, [0, 0, 1e-6], [-9000, -9000, -9000], [9000, 9000, 9000]).Text);
        var wide = Framing.Points(ViewportCommand.Execute(path)).ToList();
        File.WriteAllText(path, text);
        File.WriteAllText(path, MagnetCommand.Add(path, [0, 0, 1e-6]).Text);
        var scene = ViewportCommand.Execute(path);
        var magnet = Assert.Single(scene.Ends!.Magnets);
        var small = Framing.Points(scene).ToList();

        Assert.InRange(wide.Max(p => p.X) - wide.Min(p => p.X), 1.0, 2.2 * 2.0 * alone.HalfWidthMm);
        Assert.True(small.Max(p => p.Y) >= magnet.HighMm[1] - 1e-9 && small.Min(p => p.Z) <= magnet.LowMm[2] + 1e-9);
    }

    /// <summary>A magnet changes no ion's energy, so what the ions are colored by is one value and not the rounding spread over a scale.</summary>
    [Fact]
    public void ItChangesNoEnergy()
    {
        var path = Model();
        File.WriteAllText(path, MagnetCommand.Add(path).Text);
        var scene = ViewportCommand.Execute(path);
        var scale = ViewportPicture.Scales(scene).Single(s => s.Quantity == "energy");
        var energy = scene.LowestEnergyEv!.Value;

        Assert.True(scale.IsSingleValue);
        Assert.Equal(energy, scale.Low, 1e-6 * energy);

        // One part in a hundred thousand is a difference, and is shown as one.
        var apart = ViewportPicture.Scales(scene with { HighestEnergyEv = energy * 1.00001 }).Single(s => s.Quantity == "energy");
        Assert.Equal((energy, energy * 1.00001), (apart.Low, apart.High));
        Assert.True(ViewportPicture.Scales(scene with { HighestEnergyEv = energy * 1.0000001 }).Single(s => s.Quantity == "energy").IsSingleValue);
    }
}
