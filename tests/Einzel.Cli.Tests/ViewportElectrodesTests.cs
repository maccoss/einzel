using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Asking the picture what an electrode is, and leaving electrodes out of it.
/// </summary>
/// <remarks>
/// What an electrode holds is checked against the model document's own numbers, and which
/// electrode a click lands on against the electrode's declared shape - its signed distance at the
/// point picked - rather than against the list the pick itself indexes.
/// </remarks>
public sealed class ViewportElectrodesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-electrodes", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>A static electrode holds its potential, and a grid says ions pass through it.</summary>
    [Fact]
    public void AStaticElectrodeHoldsItsPotential()
    {
        var plain = Holdings(Rectangle("plate", "\"potential\": { \"value\": 500, \"unit\": \"V\" }"));
        var grid = Holdings(Rectangle("mesh", "\"potential\": { \"value\": -1.5, \"unit\": \"kV\" }, \"transparent\": true"));

        Assert.Equal(["500 V"], plain.Single().Lines());
        Assert.Equal(["-1500 V", "an ideal grid: ions pass through"], grid.Single().Lines());
    }

    /// <summary>An electrode on two supplies reports both, with each one's frequency and phase.</summary>
    /// <remarks>
    /// The single amplitude an electrode has beside its color is the first supply's. Reading that
    /// alone is the mistake this guards: the second supply would be missing from the answer. The
    /// phase is declared a cycle and three quarters back, as a ramp down a stack is, and read
    /// within one cycle.
    /// </remarks>
    [Fact]
    public void EverySupplyIsReportedAndNotTheFirst()
    {
        var holding = Holdings(
            Rectangle("ring", """
                "potential": { "value": 12, "unit": "V" },
                "taps": [
                  { "drive": "wave", "amplitude": { "value": 60, "unit": "V" }, "phase": { "value": -1.75, "unit": "1" } },
                  { "drive": "confine", "amplitude": { "value": -200, "unit": "V" } }
                ]
                """),
            """
            "drives": [
              { "name": "wave", "frequency": { "value": 500, "unit": "kHz" } },
              { "name": "confine", "frequency": { "value": 3, "unit": "MHz" } }
            ],
            """).Single();

        output.WriteLine(string.Join(" | ", holding.Lines()));

        Assert.Equal(
            ["12 V DC, 'wave' 60 V amplitude at 500 kHz, phase 0.25 cycle, 'confine' -200 V amplitude at 3 MHz"],
            holding.Lines());
    }

    /// <summary>A sequence gives a line a phase, a ramp both its ends, and an electrode nothing moves one line.</summary>
    [Fact]
    public void ASequenceIsReportedPhaseByPhase()
    {
        var text = Document(
            Rectangle("push", "\"potential\": { \"expression\": \"push\", \"unit\": \"V\" }")
                + "," + Rectangle("shield", "\"potential\": { \"value\": 7, \"unit\": \"V\" }", 12, 14),
            string.Empty)
            .Replace("\"fields\"", """
                "parameters": { "push": { "value": 0, "unit": "V" } },
                "sequence": [
                  { "name": "hold", "duration": { "value": 2, "unit": "us" }, "set": { "push": { "value": 0, "unit": "V" } } },
                  { "name": "extract", "duration": { "value": 1, "unit": "us" }, "set": { "push": { "value": 1000, "unit": "V" } } },
                  { "name": "fade", "duration": { "value": 5, "unit": "us" }, "set": { "push": { "value": 1000, "unit": "V" } }, "ramp": { "push": { "value": 250, "unit": "V" } } }
                ],
                "fields"
                """, StringComparison.Ordinal);

        var holdings = Holdings(Compile(text));

        foreach (var h in holdings)
        {
            output.WriteLine($"{h.Name}: {string.Join(" | ", h.Lines())}");
        }

        Assert.Equal(
            ["hold: 0 V", "extract: 1000 V", "fade: 1000 V, ramping to 250 V"],
            holdings.Single(h => h.Name == "push").Lines());
        Assert.Equal(["7 V"], holdings.Single(h => h.Name == "shield").Lines());
    }

    /// <summary>A printed board is one electrode with a range, whatever number of pieces it is drawn in.</summary>
    [Fact]
    public void ABoardIsOneElectrodeHoldingARange()
    {
        var scene = ViewportCommand.Execute(Template("planar-mirror-pair"));
        var boards = ViewportElectrodes.Of(scene);

        foreach (var board in boards)
        {
            output.WriteLine($"{board.Name}: {string.Join(" | ", board.Lines())}");
        }

        Assert.Equal(["topBoard", "bottomBoard", "cap"], boards.Select(b => b.Name));
        Assert.True(scene.Conductors.Count(c => c.Name == "topBoard") > 2);

        var model = Compile(File.ReadAllText(Template("planar-mirror-pair")));
        var top = model.Fields[0].Solve!.Electrodes.Single(e => e.Name == "topBoard");
        var held = boards[0].States.Single();

        Assert.Equal(top.Profile.Min(k => k.Potential), held.LowestVolts);
        Assert.Equal(top.Profile.Max(k => k.Potential), held.HighestVolts);
        Assert.True(held.HighestVolts > held.LowestVolts);
        Assert.Contains(" along the board", boards[0].Lines()[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// Wherever a click lands on metal, the electrode named is the one whose metal is there, with
    /// one hidden as with none.
    /// </summary>
    /// <remarks>
    /// With an electrode hidden every mesh after it moves up one, so a pick read against the
    /// whole list would name its neighbor. The hidden one must also never be named, and what it
    /// stood in front of must be.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("entrance")]
    [InlineData("center")]
    public void AClickNamesTheElectrodeWhoseMetalIsThere(string? hide)
    {
        var path = Template("einzel-lens");
        var scene = ViewportCommand.Execute(path);
        var solve = Compile(File.ReadAllText(path)).Fields[0].Solve!;
        var hidden = new HashSet<string>(hide is null ? [] : [hide], StringComparer.Ordinal);
        var picture = ViewportPicture.Compose(scene, 1.0, hidden);
        var camera = new ViewportCamera(scene, ViewportPicture.Views["iso"]);
        var named = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < 40; i++)
        {
            for (var j = 0; j < 24; j++)
            {
                var picked = camera.Pick(picture, 1.6, (2.0 * (i + 0.5) / 40) - 1.0, (2.0 * (j + 0.5) / 24) - 1.0);

                if (ViewportElectrodes.At(scene, hidden, picked) is not { } holding)
                {
                    Assert.False(picked is { OnSurface: true, Layer: "conductors" });
                    continue;
                }

                var (x, y, z) = picked.PointMm;
                var nearest = solve.Electrodes
                    .MinBy(e => Math.Abs(e.SignedDistance(1e-3 * x, 1e-3 * Math.Sqrt((y * y) + (z * z)))))!;

                Assert.Equal(nearest.Name, holding.Name);
                named[holding.Name] = named.GetValueOrDefault(holding.Name) + 1;
            }
        }

        output.WriteLine(string.Join(", ", named.Select(n => $"{n.Key} {n.Value}")));

        Assert.Equal(solve.Electrodes.Select(e => e.Name).Where(n => n != hide).Order(), named.Keys.Order());
    }

    /// <summary>Metal seen through a packet answers a click, as metal with nothing in front of it does.</summary>
    /// <remarks>
    /// A shell is put across the whole view between the camera and the lens, which is the packet of
    /// a density run at its most in the way. Without it and with it every place names the same.
    /// </remarks>
    [Fact]
    public void ADensityInFrontDoesNotSwallowAClick()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["side"]);
        var bare = ViewportPicture.Compose(scene);
        var named = 0;

        foreach (var z in new[] { -30.0, 30.0 })
        {
            var fogged = ViewportPicture.Compose(scene with
            {
                Density =
                [
                    new DensityShell(
                        1.0, 1,
                        [-200, -200, z, 300, -200, z, 300, 200, z, -200, 200, z],
                        [0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1],
                        [0, 1, 2, 0, 2, 3]),
                ],
            });

            for (var i = 0; i < 20; i++)
            {
                var x = (2.0 * (i + 0.5) / 20) - 1.0;
                var clear = ViewportElectrodes.Under(scene, null, bare, camera, 1.6, x, 0.2);

                Assert.Equal(clear?.Name, ViewportElectrodes.Under(scene, null, fogged, camera, 1.6, x, 0.2)?.Name);
                named += clear is null ? 0 : 1;
            }
        }

        Assert.True(named >= 20, $"{named} of 40 places are on metal, so this tests little");
    }

    /// <summary>Hiding an electrode takes it out of the picture and changes nothing else in it.</summary>
    [Fact]
    public void HidingChangesNothingButTheElectrodeHidden()
    {
        var scene = ViewportCommand.Execute(Template("einzel-lens"));
        var whole = ViewportPicture.Compose(scene);
        var without = ViewportPicture.Compose(scene, 1.0, new HashSet<string> { "center" });

        Assert.Equal(whole.Select(l => l.Name), without.Select(l => l.Name));

        for (var i = 0; i < whole.Count; i++)
        {
            if (whole[i].Name == "conductors")
            {
                Assert.Equal(3, whole[i].Meshes.Count);
                Assert.Equal(2, without[i].Meshes.Count);

                foreach (var (kept, was) in without[i].Meshes.Zip(new[] { whole[i].Meshes[0], whole[i].Meshes[2] }))
                {
                    Assert.Same(was.VerticesMm, kept.VerticesMm);
                    Assert.Equal((was.R, was.G, was.B), (kept.R, kept.G, kept.B));
                }

                continue;
            }

            Assert.Equal(whole[i].Lines.Count, without[i].Lines.Count);
            Assert.Equal(whole[i].Meshes.Count, without[i].Meshes.Count);
        }
    }

    /// <summary>Hiding the electrode at the highest potential does not repaint the ones left.</summary>
    /// <remarks>
    /// Colors run either way from ground to the widest potential drawn. Taken from what is left, the
    /// rest would be stretched over the whole ramp and the legend beside them would be wrong. Rods
    /// at 100, 50 and -25 V, so that each has a color of its own to lose.
    /// </remarks>
    [Fact]
    public void HidingTheHighestDoesNotRepaintTheRest()
    {
        static ConductorSurface Plate(string name, double volts) =>
            new(name, volts, 0.0, [0, 0, 0, 1, 0, 0, 0, 1, 0], [0, 0, 1, 0, 0, 1, 0, 0, 1], [0, 1, 2]);

        var scene = ViewportCommand.Execute(Template("einzel-lens")) with
        {
            Conductors = [Plate("high", 100.0), Plate("half", 50.0), Plate("low", -25.0)],
        };

        static (double, double, double)[] Colors(IReadOnlyList<PictureLayer> picture) =>
            [.. picture.Single(l => l.Name == "conductors").Meshes.Select(m => (m.R, m.G, m.B))];

        var whole = Colors(ViewportPicture.Compose(scene));
        var rest = Colors(ViewportPicture.Compose(scene, 1.0, new HashSet<string> { "high" }));

        Assert.Equal(whole[1..], rest);
        Assert.Equal(3, whole.Distinct().Count());
    }

    /// <summary>A cross-section's outlines go with its electrode, not only its faces.</summary>
    [Fact]
    public void AHiddenElectrodesOutlineIsHiddenToo()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole"));
        var name = scene.Conductors[0].Name;
        var hidden = new HashSet<string> { name };
        var mine = scene.Conductors.Where(c => c.Name == name).Sum(c => c.RimsMm.Count);

        Assert.True(mine > 0);

        var drawn = ViewportPicture.Compose(scene, 1.0, hidden).Single(l => l.Name == "rims");

        Assert.Equal(ViewportPicture.Rims(scene).Count - mine, drawn.Lines.Count);
    }

    /// <summary>A stem names every copy and no more.</summary>
    [Theory]
    [InlineData("ring", "ring-0", true)]
    [InlineData("ring", "ring-17", true)]
    [InlineData("ring", "ring", true)]
    [InlineData("ring", "ringmaster", false)]
    [InlineData("ring-1", "ring-17", false)]
    [InlineData("ring-1", "ring-1", true)]
    [InlineData("rin", "ring-1", false)]
    public void AStemCoversTheNamesThatCarryOnFromIt(string name, string electrode, bool covered) =>
        Assert.Equal(covered, ViewportElectrodes.Covers(name, electrode));

    /// <summary>One ring of a stack knows the rest, and an electrode alone has no set.</summary>
    [Fact]
    public void ARepeatedElectrodeKnowsItsSet()
    {
        var guide = ViewportCommand.Execute(Template("traveling-wave-guide"));
        var rings = ViewportElectrodes.Of(guide).Count;

        var group = ViewportElectrodes.Group(guide, "ring-3");

        Assert.NotNull(group);
        Assert.Equal("ring", group.Value.Stem);
        Assert.Equal(rings, group.Value.Names.Count);

        var lens = ViewportCommand.Execute(Template("einzel-lens"));

        Assert.Null(ViewportElectrodes.Group(lens, "center"));
    }

    /// <summary><c>--hide</c> leaves the metal out of the file, says so in it, and lists what every electrode holds.</summary>
    [Fact]
    public void AStillHidesWhatItIsToldToAndSaysSo()
    {
        var model = Template("einzel-lens");
        var whole = Path.Combine(_root, "whole.png");
        var without = Path.Combine(_root, "without.png");

        Assert.Equal(0, Cli("render", "still", model, "--out", whole, "--width-px", "400", "--height-px", "250").Code);

        var (code, stdout, stderr) = Cli(
            "render", "still", model, "--hide", "center", "--hide", "exit", "--out", without,
            "--width-px", "400", "--height-px", "250", "--json");

        output.WriteLine(stderr);

        Assert.Equal(0, code);

        var json = JsonDocument.Parse(stdout).RootElement;

        Assert.Equal(1, json.GetProperty("electrodes").GetInt32());
        Assert.Equal(["center", "exit"], json.GetProperty("hidden").EnumerateArray().Select(e => e.GetString()));

        var center = json.GetProperty("holdings").EnumerateArray().Single(h => h.GetProperty("name").GetString() == "center");

        Assert.Equal(500.0, center.GetProperty("states")[0].GetProperty("highestVolts").GetDouble());

        // The pixels, not the files: the text in a file says what was hidden whether or not it was.
        Assert.NotEqual(Pixels(whole), Pixels(without));
        Assert.Contains("left out of this picture: center, exit", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(without)), StringComparison.Ordinal);
        Assert.DoesNotContain("left out of this picture", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(whole)), StringComparison.Ordinal);
    }

    /// <summary>
    /// An electrode's own name hides that electrode and no other, and a name that is no electrode's
    /// still hides every one it is the stem of.
    /// </summary>
    /// <remarks>
    /// The window hides by exact name and journals each as <c>--hide</c>, so a still drawn from its
    /// line has to read a name the same way: hiding <c>lens</c> must leave <c>lens-ground</c> there.
    /// </remarks>
    [Theory]
    [InlineData("lens", "lens-ground", "lens", new[] { "lens" })]
    [InlineData("lens-a", "lens-ground", "lens", new[] { "lens-a", "lens-far", "lens-ground" })]
    public void AnElectrodesOwnNameHidesItAlone(string entrance, string center, string hide, string[] hidden)
    {
        var path = Path.Combine(_root, $"names-{entrance}.json");
        var text = File.ReadAllText(Template("einzel-lens"))
            .Replace("\"name\": \"entrance\"", $"\"name\": \"{entrance}\"", StringComparison.Ordinal)
            .Replace("\"name\": \"center\"", $"\"name\": \"{center}\"", StringComparison.Ordinal)
            .Replace("\"name\": \"exit\"", "\"name\": \"lens-far\"", StringComparison.Ordinal);

        File.WriteAllText(path, text);

        var (code, stdout, stderr) = Cli("render", "still", path, "--hide", hide, "--dry-run", "--json");

        output.WriteLine(stderr);

        Assert.Equal(0, code);
        Assert.Equal(hidden, JsonDocument.Parse(stdout).RootElement.GetProperty("hidden").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.Ordinal));
    }

    /// <summary>A name no electrode has is refused at the flag, naming the ones there are, before anything is solved.</summary>
    [Fact]
    public void HidingSomethingThatIsNotThereIsRefused()
    {
        var (code, stdout, _) = Cli("render", "still", Template("einzel-lens"), "--hide", "middle", "--dry-run", "--json");

        output.WriteLine(stdout);

        Assert.Equal(1, code);

        var error = JsonDocument.Parse(stdout).RootElement.GetProperty("errors")[0];

        Assert.Equal("/args/--hide", error.GetProperty("path").GetString());
        Assert.Contains("entrance, center, exit", error.GetProperty("suggestion").GetString(), StringComparison.Ordinal);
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

    private static IReadOnlyList<ElectrodeHolding> Holdings(string electrode, string drives = "") =>
        Holdings(Compile(Document(electrode, drives)));

    private static IReadOnlyList<ElectrodeHolding> Holdings(CompiledModel model) =>
        ViewportElectrodes.Of(model.Fields[0].Solve!, 0);

    private static string Rectangle(string name, string holds, double low = 4, double high = 6) => $$"""
        {
          "name": "{{name}}", "shape": "rectangle",
          "minX": { "value": {{low}}, "unit": "mm" }, "maxX": { "value": {{high}}, "unit": "mm" },
          "minY": { "value": 4, "unit": "mm" }, "maxY": { "value": 6, "unit": "mm" },
          {{holds}}
        }
        """;

    private static string Document(string electrodes, string drives) => $$"""
        {
          "schemaVersion": "0.33",
          "name": "holds",
          "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [1, 1, 0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 10, "unit": "V" }
          },
          "fields": [ {
            "type": "solved2d",
            "solve": {
              "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
              "minY": { "value": 0, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
              "cellSize": { "value": 1, "unit": "mm" },
              {{drives}}
              "electrodes": [ {{electrodes}} ]
            }
          } ],
          "detector": { "planePoint": { "value": [19, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "maximumFlightTime": { "value": 8, "unit": "us" } }
        }
        """;

    private static CompiledModel Compile(string text)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(text));

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return validation.Model!;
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

    /// <summary>
    /// A cross-section seen along the way it repeats has its metal drawn as outlines, and the inside of one is that electrode:
    /// clicked, it is what the pointer said was there.
    /// </summary>
    [Fact]
    public void MetalSeenEndOnIsClickedInside()
    {
        var scene = ViewportCommand.Execute(Template("quadrupole-rf"));
        var camera = new ViewportCamera(scene, ViewportPicture.Views["side"]);
        var picture = ViewportPicture.Compose(scene);
        var found = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < 40; i++)
        {
            for (var j = 0; j < 40; j++)
            {
                var (x, y) = (((2.0 * i) + 1.0) / 40.0 - 1.0, ((2.0 * j) + 1.0) / 40.0 - 1.0);
                var under = ViewportElectrodes.Under(scene, null, picture, camera, 1.0, x, y);

                Assert.Equal(ViewportReading.At(scene, null, picture, camera, 1.0, x, y)?.Electrode?.Name, under?.Name);

                if (under is not null && found.Add(under.Name))
                {
                    // One that is out of the picture is not there to click.
                    var hidden = new HashSet<string>(StringComparer.Ordinal) { under.Name };
                    Assert.Null(ViewportElectrodes.Under(scene, hidden, ViewportPicture.Compose(scene, hidden: hidden), camera, 1.0, x, y));
                }
            }
        }

        Assert.Equal(ViewportElectrodes.Of(scene).Select(h => h.Name).Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
    }
}
