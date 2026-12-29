using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Transport;
using Einzel.Transport.Integration;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a picture draws every ion a model of several species flies, and can color them by
/// mass-to-charge or by how each flight ended.
/// </summary>
/// <remarks>
/// The flights of a species are held to those of the same model with that species as its one
/// <c>ion</c>, point for point, and the colors of the key, the played ions and the stop marks to those
/// of the lines, so none of them is checked against a color written here.
/// </remarks>
public sealed class FlightColoringTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-flight-coloring-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Each species of a mixture is drawn as the model of that ion alone is, gas and births included, from
    /// the model's one source or from a source of its own with births of its own.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EverySpeciesIsDrawnAsThatIonAloneIs(bool sources)
    {
        var drawn = ViewportCommand.Execute(Model(gas: true, sources: sources));

        Assert.Equal(12, drawn.Trajectories.Count);

        for (var s = 0; s < 3; s++)
        {
            var (name, ratio, charge) = Ions[s];
            var alone = ViewportCommand.Execute(Model(gas: true, sources: sources, only: s)).Trajectories;
            var mixed = drawn.Trajectories.Where(path => path.Species == name).ToList();

            Assert.Equal(4, alone.Count);
            Assert.Equal(4, mixed.Count);

            for (var k = 0; k < 4; k++)
            {
                Assert.Equal(ratio, mixed[k].MassToChargeDa);
                Assert.Equal(ratio, alone[k].MassToChargeDa);
                Assert.Null(alone[k].Species);
                Assert.Equal(alone[k].PointsMm.SelectMany(p => p), mixed[k].PointsMm.SelectMany(p => p));
                Assert.Equal(alone[k].TimesUs, mixed[k].TimesUs);
                Assert.Equal(alone[k].EnergyEv, mixed[k].EnergyEv);
                Assert.Equal(alone[k].End, mixed[k].End);
            }

            output.WriteLine($"{name}: m/z {ratio}, charge {charge}, {mixed.Count} flights as flown alone");
        }

        Assert.Contains(drawn.Warnings, w => w.Code == "mixture.flown-apart" && w.Message.Contains("light, heavy, doubly", StringComparison.Ordinal));
    }

    /// <summary>Species that push on each other are drawn from where the run's packet puts them, which is not on top of each other.</summary>
    [Fact]
    public void SpeciesThatPushOnEachOtherStartWhereTheRunsPacketDoes()
    {
        var drawn = ViewportCommand.Execute(Model(pushed: true));
        var apart = ViewportCommand.Execute(Model());

        double[] Starts(ViewportOutcome of, string name) =>
            [.. of.Trajectories.Where(path => path.Species == name).SelectMany(path => path.PointsMm[0])];

        // The first species keeps its seed and starts as it does alone; the others are redrawn.
        Assert.Equal(Starts(apart, "light"), Starts(drawn, "light"));
        Assert.Equal(Starts(apart, "light"), Starts(apart, "heavy"));
        Assert.NotEqual(Starts(drawn, "light"), Starts(drawn, "heavy"));
        Assert.NotEqual(Starts(drawn, "heavy"), Starts(drawn, "doubly"));

        Assert.Contains(drawn.Warnings, w => w.Code == "render.no-space-charge");
        Assert.DoesNotContain(drawn.Warnings, w => w.Code == "mixture.flown-apart");
    }

    /// <summary>In a driven field an ion meets the phase it is born at, which for a species with its own source is its own.</summary>
    [Fact]
    public void InADrivenFieldEachSpeciesIsBornAtItsOwnPhase()
    {
        string Driven(int? only)
        {
            Directory.CreateDirectory(_root);

            var path = Path.Combine(_root, Guid.NewGuid().ToString("N")[..8] + ".json");
            Assert.Equal(0, Cli("new", path, "--from-template", "quadrupole-rf").Code);

            var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            model["schemaVersion"] = "0.36";

            var ion = model["ion"]!.DeepClone();
            double[] windows = [1.0, 0.3];
            var sources = windows.Select(window =>
            {
                var source = model["source"]!.DeepClone();
                source["cloud"] = JsonNode.Parse(FormattableString.Invariant(
                    $$"""{ "ions": 2, "seed": 3, "temperature": { "value": 300, "unit": "K" }, "birthWindow": { "value": {{window}}, "unit": "us" } }"""));

                return source;
            }).ToArray();

            if (only is { } index)
            {
                model["source"] = sources[index];
            }
            else
            {
                model.Remove("ion");
                model.Remove("source");
                model["species"] = new JsonArray(
                [
                    .. sources.Select((source, k) =>
                    {
                        var member = ion.DeepClone();
                        member["name"] = k == 0 ? "first" : "second";
                        member["source"] = source;

                        return member;
                    }),
                ]);
            }

            File.WriteAllText(path, model.ToJsonString());

            return path;
        }

        double[] Places(ViewportOutcome of, string? name) =>
            [.. of.Trajectories.Where(path => path.Species == name).SelectMany(path => path.PointsMm).SelectMany(point => point)];

        var drawn = ViewportCommand.Execute(Driven(null));

        Assert.Equal(Places(ViewportCommand.Execute(Driven(0)), null), Places(drawn, "first"));
        Assert.Equal(Places(ViewportCommand.Execute(Driven(1)), null), Places(drawn, "second"));
        Assert.NotEqual(Places(drawn, "first"), Places(drawn, "second"));
    }

    /// <summary>In a packet the ions are numbered over all its species, and each meets the gas of its number, as in the run.</summary>
    [Fact]
    public void InAPacketEachIonMeetsTheGasOfItsNumberThere()
    {
        var path = Model(gas: true, pushed: true);
        var drawn = ViewportCommand.Execute(path);
        var one = FiguresOfMerit.InPacket(ModelFile.Compiled(path), 1);
        var ion = IonSpecies.FromModel(one);
        var nominal = DeclaredFlight.Launch(one);
        var launches = IonCloud.Draw(in nominal, ion, one.Cloud, one.SourceDirection);
        var field = Einzel.Fields.FieldAssembly.Build(one);
        var heavy = drawn.Trajectories.Where(flight => flight.Species == "heavy").ToList();

        double Lasts(int k, int stream) => 1e6 * DeclaredFlight.RecordOnce(
            one, DeclaredFlight.GasFor(one), ion, field, DeclaredFlight.Settings(one), DetectorSurface.Of(one),
            in launches[k], stream, 0.0, 256).Result.FlightTimeSeconds;

        for (var k = 0; k < 4; k++)
        {
            output.WriteLine($"ion {k}: {heavy[k].TimesUs[^1]:F6} us drawn, {Lasts(k, 4 + k):F6} on its own stream, {Lasts(k, k):F6} on the first species'");
            Assert.Equal(Lasts(k, 4 + k), heavy[k].TimesUs[^1], 1e-9);
        }

        // The control: some ion of the four meets the gas at all, or any stream would do.
        Assert.Contains(Enumerable.Range(0, 4), k => Math.Abs(Lasts(k, k) - Lasts(k, 4 + k)) > 1e-6);
    }

    /// <summary>A mark for each place ions start from, and none where a model with no source of its own has none.</summary>
    [Fact]
    public void EverySourceIsMarked()
    {
        var one = ViewportCommand.Execute(Model());
        var two = ViewportCommand.Execute(Model(sources: true));

        Assert.Empty(one.Ends!.FurtherSources);
        Assert.Equal([5.0, 0.0, 0.0], two.Ends!.SourceMm);
        Assert.Equal([[7.0, 1.0, 0.0], [9.0, 2.0, 0.0]], two.Ends.FurtherSources.Select(source => source.PointMm.Select(at => Math.Round(at, 9))));

        // A cross of three lines, a shaft and two barbs for each.
        Assert.Equal(ViewportPicture.EndMarks(one).Count + 12, ViewportPicture.EndMarks(two).Count);

        for (var s = 0; s < 3; s++)
        {
            var from = s == 0 ? two.Ends.SourceMm : two.Ends.FurtherSources[s - 1].PointMm;
            Assert.All(two.Trajectories.Where(path => path.Species == Ions[s].Name), path => Assert.Equal(from[0], path.PointsMm[0][0], 0.9));
        }
    }

    /// <summary>
    /// A color for each mass-to-charge, the lightest ion's darkest, the same for two species of one value,
    /// and as far apart for neighbors a dalton apart as for any others.
    /// </summary>
    [Fact]
    public void EachMassToChargeHasItsOwnColorAndTheKeyNamesIt()
    {
        var scene = Scene((524.3, "a", PathEnd.Arrived), (1200.0, "b", PathEnd.Lost), (525.3, "c", PathEnd.Arrived), (524.3, "d", PathEnd.Unfinished));
        var lines = Lines(scene, FlightColoring.MassToCharge);
        var key = FlightColors.Key(scene, FlightColoring.MassToCharge);

        Assert.Equal(["524.3 (a, d)", "525.3 (c)", "1200 (b)"], key.Select(entry => entry.Label));
        Assert.Equal([2, 1, 1], key.Select(entry => entry.Count));

        Assert.Equal(Color(key[0]), lines[0]);
        Assert.Equal(Color(key[2]), lines[1]);
        Assert.Equal(Color(key[1]), lines[2]);
        Assert.Equal(lines[0], lines[3]);

        Assert.Equal([ColorRamp.At(0.0), ColorRamp.At(0.5), ColorRamp.At(1.0)], key.Select(Color));

        // One value is one color in the middle of the ramp, as one energy is.
        Assert.Equal(ColorRamp.At(0.5), Color(Assert.Single(FlightColors.Key(Scene((500.0, null, PathEnd.Arrived)), FlightColoring.MassToCharge))));
        Assert.Equal("500", FlightColors.Key(Scene((500.0, null, PathEnd.Arrived)), FlightColoring.MassToCharge)[0].Label);

        Assert.Empty(FlightColors.Key(scene, FlightColoring.Energy));
        Assert.Empty(FlightColors.Key(scene, FlightColoring.Fate));
        Assert.Empty(FlightColors.Key(null, FlightColoring.MassToCharge));
    }

    /// <summary>Colored by its end, a flight is the color of the mark where it stopped, which has a key already.</summary>
    [Fact]
    public void ColoredByFateAFlightIsTheColorOfItsMark()
    {
        var scene = Scene((500.0, null, PathEnd.Arrived), (500.0, null, PathEnd.Lost), (500.0, null, PathEnd.Unfinished));
        double[] matrix = [0.1, 0, 0, 0, 0, 0.1, 0, 0, 0, 0, 0.1, 0, 0, 0, 0, 1];
        var marks = ViewportPicture.StopCrosses(scene, matrix, 400, 300);

        Assert.Equal(6, marks.Count);
        Assert.Equal(marks.Where((_, i) => i % 2 == 0).Select(m => (m.R, m.G, m.B)), Lines(scene, FlightColoring.Fate));
        Assert.Equal(ViewportPicture.StopKey(scene).Select(Color), Lines(scene, FlightColoring.Fate));
    }

    /// <summary>
    /// The three colors of a flight's end are apart for a reader who does not tell red from green: on the
    /// marks, on the lines, which are drawn darker, and on the paler lines behind metal.
    /// </summary>
    /// <remarks>
    /// The two kinds of red-green blindness as Machado, Oliveira and Fernandes (2009) simulate them, and
    /// distance in OKLab, times a hundred. Eight is comfortable and six the least for colors that have words
    /// beside them; the red this replaced was 3.8 from the green.
    /// </remarks>
    [Fact]
    public void ArrivedAndLostAreToldApartWithoutRedAndGreen()
    {
        PathEnd[] ends = [PathEnd.Arrived, PathEnd.Lost, PathEnd.Unfinished];
        var line = ViewportPicture.LineBrightness;

        (string Where, double Light, double Least, Func<PathEnd, (double R, double G, double B)> Of)[] drawn =
        [
            ("mark", 1.0, 8.0, FlightColors.OfEnd),
            ("line", line, 8.0, FlightColors.OfEnd),
            ("line behind metal", line, 6.0, end => FlightColors.BehindMetal(FlightColors.OfEnd(end), FlightColoring.Fate)),
        ];

        foreach (var (where, light, least, of) in drawn)
        {
            foreach (var (a, b) in new[] { (0, 1), (0, 2), (1, 2) })
            {
                var apart = Apart(of(ends[a]), of(ends[b]), light);

                output.WriteLine($"{where}: {ends[a]} and {ends[b]} are {apart:F1} apart");
                Assert.True(apart > least, $"{where}: {ends[a]} and {ends[b]} are {apart:F1} apart");
            }
        }
    }

    /// <summary>Behind metal a flight keeps its hue, so the picture says which ion it is there too; by energy it is the one pale line it was.</summary>
    [Fact]
    public void BehindMetalAFlightIsAPalerFormOfItsOwnColor()
    {
        var scene = Scene((200.0, "a", PathEnd.Arrived), (500.0, "b", PathEnd.Lost), (1200.0, "c", PathEnd.Unfinished));

        List<(double R, double G, double B)> Hidden(FlightColoring by) =>
            [.. ViewportPicture.Compose(scene, throughMetal: true, coloredBy: by).Single(l => l.Behind).Lines.Select(l => (l.R, l.G, l.B)).Where(color => color != ViewportPicture.MarkBehindMetal).Distinct()];

        Assert.Equal(ViewportPicture.ThroughMetal, Assert.Single(Hidden(FlightColoring.Energy)));

        foreach (var by in new[] { FlightColoring.MassToCharge, FlightColoring.Fate })
        {
            var own = FlightColors.Of(scene, by)!;
            var hidden = Hidden(by);

            Assert.Equal(3, hidden.Count);

            for (var k = 0; k < 3; k++)
            {
                double[] was = [own[k].R, own[k].G, own[k].B];
                double[] pale = [hidden[k].R, hidden[k].G, hidden[k].B];

                // Brighter, never dark, and its channels in the order they were.
                Assert.Equal(1.0, pale.Max(), 9);
                Assert.True(pale.Min() >= 0.3);
                Assert.Equal(Enumerable.Range(0, 3).OrderBy(c => was[c]), Enumerable.Range(0, 3).OrderBy(c => pale[c]));
            }
        }
    }

    /// <summary>An ion played along its path is the color of the path, whichever the coloring, and the choice can be changed while it plays.</summary>
    [Fact]
    public void APlayedIonIsTheColorOfItsPath()
    {
        var scene = Scene((200.0, "a", PathEnd.Arrived), (1200.0, "b", PathEnd.Lost));
        var played = FlightPlayback.Of(scene)!;
        double[] matrix = [0.1, 0, 0, 0, 0, 0.1, 0, 0, 0, 0, 0.1, 0, 0, 0, 0, 1];

        foreach (var by in new[] { FlightColoring.MassToCharge, FlightColoring.Fate, FlightColoring.Energy, FlightColoring.MassToCharge })
        {
            var dots = played.Dots(0.5, matrix, 400, 300, by).Select(dot => (dot.R, dot.G, dot.B));

            Assert.Equal(Lines(scene, by), dots);
        }
    }

    /// <summary>The energy scale is in the legend only while the flights are colored by energy, and the potentials' always.</summary>
    [Fact]
    public void OnlyTheColoringInUseHasAScale()
    {
        var drawn = ViewportCommand.Execute(Model());

        string[] Rows(FlightColoring by) => [.. ViewportPicture.Scales(drawn, coloredBy: by).Select(scale => scale.Quantity)];

        Assert.Contains("energy", Rows(FlightColoring.Energy));
        Assert.Equal(Rows(FlightColoring.Energy).Where(row => row != "energy"), Rows(FlightColoring.MassToCharge));
        Assert.Equal(Rows(FlightColoring.MassToCharge), Rows(FlightColoring.Fate));
        Assert.NotEmpty(Rows(FlightColoring.Fate));
    }

    /// <summary>The command line draws each coloring, says in the result and in the file what the colors mean, and refuses another word.</summary>
    [Fact]
    public void TheCommandLineColorsTheIonsAndSaysWhatTheColorsMean()
    {
        var model = Model();
        var files = new Dictionary<string, byte[]>();

        foreach (var by in FlightColors.Spellings)
        {
            var file = Path.Combine(_root, by + ".png");
            var (code, json, _) = Cli("render", "still", model, "--color-ions", by, "--width-px", "240", "--height-px", "160", "--out", file, "--json");

            Assert.Equal(0, code);

            var said = JsonDocument.Parse(json).RootElement;
            Assert.Equal(by, said.GetProperty("ionsColoredBy").GetString());

            var colors = said.GetProperty("ionColors").EnumerateArray().ToList();
            Assert.Equal(by == "mz" ? ["200 (light)", "600.5 (doubly)", "1200 (heavy)"] : [], colors.Select(c => c.GetProperty("label").GetString()));

            files[by] = File.ReadAllBytes(file);
            var text = System.Text.Encoding.Latin1.GetString(files[by]);

            Assert.Contains("Ion colors", text, StringComparison.Ordinal);
            Assert.All(colors, c => Assert.Contains(c.GetProperty("color").GetString()!, text, StringComparison.Ordinal));
        }

        // The dots of ions at an instant are the color of their flights, and the file says so.
        foreach (var by in new[] { "energy", "mz" })
        {
            var file = Path.Combine(_root, by + "-dots.png");
            Assert.Equal(0, Cli("render", "still", model, "--color-ions", by, "--ions-at-us", "1", "--width-px", "240", "--height-px", "160", "--out", file).Code);

            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));
            Assert.Equal(by == "energy", text.Contains("colored by their energy there", StringComparison.Ordinal));
            Assert.Equal(by == "mz", text.Contains("each the color of its flight", StringComparison.Ordinal));
        }

        // The pixels, and not only the words beside them.
        static string Pixels(byte[] png)
        {
            var text = System.Text.Encoding.Latin1.GetString(png);

            return text[text.IndexOf("IDAT", StringComparison.Ordinal)..text.IndexOf("IEND", StringComparison.Ordinal)];
        }

        Assert.Equal(3, files.Values.Select(Pixels).Distinct(StringComparer.Ordinal).Count());

        var (_, plain, _) = Cli("render", "still", model, "--color-ions", "mz", "--width-px", "240", "--height-px", "160", "--dry-run");
        Assert.Contains("ions colored by m/z, 200 (light) #", plain, StringComparison.Ordinal);

        var (refused, why, _) = Cli("render", "still", model, "--color-ions", "mass", "--dry-run", "--json");
        Assert.NotEqual(0, refused);
        Assert.Contains("/args/--color-ions", why, StringComparison.Ordinal);
    }

    private static readonly (string Name, double Ratio, int Charge)[] Ions = [("light", 200.0, 1), ("heavy", 1200.0, 1), ("doubly", 600.5, 2)];

    /// <summary>The shipped lens on a coarse mesh, with three species or one of them as its only ion.</summary>
    private string Model(bool gas = false, bool pushed = false, bool sources = false, int? only = null)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, Guid.NewGuid().ToString("N")[..8] + ".json");
        Assert.Equal(0, Cli("new", path, "--from-template", "einzel-lens").Code);

        var model = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        model["schemaVersion"] = "0.36";
        model["parameters"]!["cellsPerRadius"]!["value"] = 6.0;

        JsonNode Ion(int s) => JsonNode.Parse(FormattableString.Invariant(
            $$"""{ "massToCharge": { "value": {{Ions[s].Ratio}}, "unit": "Da" }, "chargeNumber": {{Ions[s].Charge}} }"""))!;

        var cloud = JsonNode.Parse(
            """{ "ions": 4, "seed": 3, "temperature": { "value": 300, "unit": "K" }, "transverseSpread": { "value": 0.6, "unit": "mm" }, "longitudinalSpread": { "value": 0.1, "unit": "mm" }, "birthWindow": { "value": 1, "unit": "us" } }""")!;

        if (pushed)
        {
            // One packet has to be all there from the start.
            cloud.AsObject().Remove("birthWindow");
            model["transport"]!["spaceCharge"] = "direct";
        }

        model["source"]!["cloud"] = cloud;

        if (gas)
        {
            model["transport"]!["gas"] = JsonNode.Parse(
                """{ "model": "hardSphere", "mass": { "value": 28, "unit": "u" }, "pressure": { "value": 2e-3, "unit": "mbar" }, "temperature": { "value": 300, "unit": "K" }, "crossSection": { "value": 2e-18, "unit": "m^2" } }""");
        }

        // Each source with a birth window of its own length.
        JsonNode Source(int s)
        {
            var source = JsonNode.Parse(FormattableString.Invariant(
                $$"""{ "position": { "value": [{{5 + (2 * s)}}, {{s}}, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] }, "accelerationPotential": { "value": 1000, "unit": "V" } }"""))!;
            var own = cloud.DeepClone();
            own["birthWindow"]!["value"] = 1.0 + s;
            source["cloud"] = own;

            return source;
        }

        if (only is { } index)
        {
            model["ion"] = Ion(index);

            if (sources)
            {
                model["source"] = Source(index);
            }
        }
        else
        {
            model.Remove("ion");
            var species = new JsonArray();

            for (var s = 0; s < Ions.Length; s++)
            {
                var member = Ion(s).AsObject();
                member["name"] = Ions[s].Name;

                if (sources)
                {
                    member["source"] = Source(s);
                }

                species.Add(member);
            }

            model["species"] = species;

            if (sources)
            {
                model.Remove("source");
            }
        }

        File.WriteAllText(path, model.ToJsonString());

        return path;
    }

    // The nearer of the two colors' distances under the two kinds of red-green blindness.
    private static double Apart((double R, double G, double B) one, (double R, double G, double B) other, double light)
    {
        double[][] deutan = [[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.011820, 0.042940, 0.968881]];
        double[][] protan = [[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]];

        double[] Lab((double R, double G, double B) color, double[][] eye)
        {
            double[] channels = [color.R * light, color.G * light, color.B * light];
            var linear = channels.Select(c => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)).ToArray();
            var s = eye.Select(row => Math.Clamp(row.Zip(linear, (a, b) => a * b).Sum(), 0.0, 1.0)).ToArray();
            var l = Math.Cbrt((0.4122214708 * s[0]) + (0.5363325363 * s[1]) + (0.0514459929 * s[2]));
            var m = Math.Cbrt((0.2119034982 * s[0]) + (0.6806995451 * s[1]) + (0.1073969566 * s[2]));
            var n = Math.Cbrt((0.0883024619 * s[0]) + (0.2817188376 * s[1]) + (0.6299787005 * s[2]));

            return
            [
                (0.2104542553 * l) + (0.7936177850 * m) - (0.0040720468 * n),
                (1.9779984951 * l) - (2.4285922050 * m) + (0.4505937099 * n),
                (0.0259040371 * l) + (0.7827717662 * m) - (0.8086757660 * n),
            ];
        }

        return new[] { deutan, protan }.Min(eye =>
            100.0 * Math.Sqrt(Lab(one, eye).Zip(Lab(other, eye), (p, q) => (p - q) * (p - q)).Sum()));
    }

    private static List<(double R, double G, double B)> Lines(ViewportOutcome scene, FlightColoring by) =>
        [.. ViewportPicture.Compose(scene, coloredBy: by).Single(layer => layer.Name == "paths").Lines.Select(line => (line.R, line.G, line.B))];

    private static (double R, double G, double B) Color(ViewportPicture.StopKeyEntry entry) => (entry.R, entry.G, entry.B);

    /// <summary>Straight flights beside each other, each with one energy of its own along it.</summary>
    private static ViewportOutcome Scene(params (double Ratio, string? Name, PathEnd End)[] flights) => new(
        "model.json",
        [
            .. flights.Select((flight, k) => new TrajectoryPath([[0.0, k, 0.0], [1.0, k, 0.0]], [10.0 * (k + 1), 10.0 * (k + 1)], "x")
            {
                End = flight.End,
                MassToChargeDa = flight.Ratio,
                Species = flight.Name,
                MeanEnergyEv = 10.0 * (k + 1),
                TimesUs = [0.0, 1.0],
            }),
        ],
        true, 10.0, 10.0 * flights.Length, [], [], null, null, [], null, null,
        new FlightEnds([0.0, 0.0, 0.0], [1.0, 0.0, 0.0], [1.0, 0.0, 0.0], [-1.0, 0.0, 0.0], 0.1), []);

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
