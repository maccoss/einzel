using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// What a run produced is in Results whatever kind of model it is: where a lens focuses, whether a
/// trap holds and how fast it oscillates, what a density did - each with an uncertainty (GRD-1).
/// </summary>
public sealed class FiguresOfEveryRunTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-every-run", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Example(string name)
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", $"{name}.json");
        ProjectCommands.New(path, "example", name, dryRun: false);

        return path;
    }

    private static CompiledModel Compile(string path) =>
        ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path)).Model!;

    private Dictionary<string, FigureEnvelope> Shown(string path, out ResultsOutcome outcome)
    {
        outcome = ResultsCommand.Execute(path);

        var shown = outcome.Classes.SelectMany(c => c.Figures)
            .Where(f => f.Measured is not null)
            .ToDictionary(f => f.Name, f => f.Measured!, StringComparer.Ordinal);

        foreach (var (name, figure) in shown)
        {
            output.WriteLine($"{name} {figure.Value:G8} [{figure.Lower:G8}, {figure.Upper:G8}] {figure.Unit}");
        }

        return shown;
    }

    /// <summary>
    /// A lens's focus is reported, holds the answer a mesh twice as fine gives, and says its
    /// interval holds the mesh.
    /// </summary>
    [Fact]
    public void ALensSaysWhereItFocuses()
    {
        var path = Example("einzel-lens");
        var focus = Shown(path, out _)["axisCrossing"];

        Assert.Equal(FiguresOfMerit.Evaluator("axisCrossing")(Compile(path))!.Value * 1e3, focus.Value, 9);
        Assert.DoesNotContain(focus.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        var text = File.ReadAllText(path);
        var cell = System.Text.RegularExpressions.Regex.Matches(text, @"""cellSize"": \{\s*""value"": 0\.5,");
        Assert.Single(cell);
        File.WriteAllText(path, text.Replace(cell[0].Value, "\"cellSize\": { \"value\": 0.25,", StringComparison.Ordinal));

        var finer = FiguresOfMerit.Evaluator("axisCrossing")(Compile(path))!.Value * 1e3;
        output.WriteLine($"on a mesh twice as fine {finer:G8} mm");

        Assert.NotEqual(focus.Value, finer);
        Assert.InRange(finer, focus.Lower, focus.Upper);
    }

    /// <summary>What the coarser mesh found of itself is said beside the focus, once, and as its own.</summary>
    [Fact]
    public void WhatTheCoarserMeshFoundOfItselfIsSaid()
    {
        // The middle tube carried out to the grounded edge of the box, which both meshes sample.
        var path = Example("einzel-lens");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var middle = document["fields"]![0]!["solve"]!["electrodes"]![1]!;
        Assert.Equal("center", middle["name"]!.GetValue<string>());
        middle["maxY"]!["value"] = 20;
        File.WriteAllText(path, document.ToJsonString());

        var shown = Shown(path, out _);
        var said = shown["axisCrossing"].Warnings.Where(OfTheCompanion).Select(w => w.Message).ToList();

        Assert.NotEmpty(said);
        Assert.Equal(shown["flightTime"].Warnings.Where(OfTheCompanion).Select(w => w.Message), said);

        static bool OfTheCompanion(ValidityWarning warning) =>
            warning.Message.StartsWith("in the companion solve", StringComparison.Ordinal);
    }

    /// <summary>
    /// A run that steps a density is reported by what the density did, and by nothing an ion it
    /// never flew would have done (TRN-2).
    /// </summary>
    [Fact]
    public void ADriftTubeSaysWhenItsIonsCrossedAndNothingOfIonsItNeverFlew()
    {
        var path = Example("drift-tube-diffusion");
        var shown = Shown(path, out var outcome);

        // Everything has crossed, so there is no packet left in it to have a width.
        Assert.Equal(["transitTime", "transmission"], shown.Keys.Order(StringComparer.Ordinal));

        // Read off the run, so what is shown is what a test of the project measures.
        foreach (var (name, figure) in shown)
        {
            var scale = name == "transitTime" ? 1e6 : 1.0;
            Assert.Equal(FiguresOfMerit.Evaluator(name)(Compile(path))!.Value * scale, figure.Value, 9);
            Assert.True(figure.Lower < figure.Value && figure.Value < figure.Upper, name);
        }

        Assert.True(shown["transmission"].Upper <= 1.0);
        Assert.Contains("stepped a density", outcome.Warnings.Single(w => w.Code == "results.no-envelope").Message, StringComparison.Ordinal);
        Assert.DoesNotContain(outcome.Warnings, w => w.Code == "results.no-cloud");
    }

    /// <summary>
    /// A density's interval is how far the figure moves on half as many cells each way, and goes no
    /// further than a fraction can.
    /// </summary>
    [Fact]
    public void ADensitysIntervalIsHowFarHalfTheCellsMoveIt()
    {
        var path = Example("drift-tube-diffusion");
        var text = File.ReadAllText(path);

        FigureEnvelope At(double microseconds, string figure)
        {
            var document = System.Text.Json.Nodes.JsonNode.Parse(text)!;
            document["transport"]!["maximumFlightTime"]!["value"] = microseconds;
            File.WriteAllText(path, document.ToJsonString());

            return Shown(path, out _)[figure];
        }

        var transit = At(1500, "transitTime");
        var model = Compile(path);
        var grid = model.DensityGrid!;
        Assert.Equal((128, 32), (grid.IntervalsX, grid.IntervalsY));
        var half = model with { DensityGrid = grid with { IntervalsX = 64, IntervalsY = 16 } };
        var moved = Math.Abs((FiguresOfMerit.Evaluator("transitTime")(half)!.Value * 1e6) - transit.Value);
        Assert.Equal(moved, transit.Upper - transit.Value, 9);

        // Stopped while the first ions arrive, and while the last do: the two grids then differ by
        // more than what has arrived, and by more than what has not.
        var early = At(165, "transmission");
        Assert.True(early.Value > 0.0 && early.Upper > 2.0 * early.Value);
        Assert.Equal(0.0, early.Lower);

        var late = At(240, "transmission");
        Assert.True(late.Value < 1.0 && late.Lower < (2.0 * late.Value) - 1.0);
        Assert.Equal(1.0, late.Upper);
    }

    /// <summary>A figure of flown ions is refused where the run flies none, and says what there is.</summary>
    /// <param name="figure">The figure.</param>
    [Theory]
    [InlineData("focusingC1")]
    [InlineData("turnAroundTime")]
    [InlineData("resolvingPower")]
    [InlineData("confined")]
    public void AFigureOfFlownIonsIsRefusedForADensity(string figure)
    {
        var model = Compile(Example("drift-tube-diffusion"));
        var refused = Assert.Throws<EinzelException>(() => FiguresOfMerit.Evaluator(figure)(model));

        Assert.Equal("/transport/mode", refused.Error.Path);
        Assert.Contains("'transitTime'", refused.Error.Suggestion, StringComparison.Ordinal);
        Assert.Null(FiguresOfMerit.Measure(figure, model));
    }

    /// <summary>A density's transmission is what its run collected of what it launched.</summary>
    [Fact]
    public void ADensitysTransmissionIsWhatTheDetectorCollected()
    {
        var path = Example("rf-quadrupole-confined");
        var run = RunCommand.Execute(path, new Project.ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!.Diffusion!;

        Assert.Equal(
            run.Collected / run.Launched, FiguresOfMerit.Evaluator("transmission")(Compile(path))!.Value, 12);
    }

    /// <summary>A density of several kinds of ion has a transit for each, so none is shown as though it were the run's.</summary>
    [Fact]
    public void ADensityOfTwoKindsOfIonHasNoFigureOfItsOwn()
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", "two.json");
        File.WriteAllText(path, RunMemoryCases.Document("tube-mixture", 32));

        Assert.True(Compile(path).IsMixture);
        Assert.Empty(Shown(path, out var outcome));
        Assert.Equal(Compile(path).Species.Select(ion => ion.Name), outcome.Ions.Select(ion => ion.Name));
    }

    /// <summary>
    /// A trap says that it holds and how fast its ions oscillate, twice as fast along the axis as
    /// across it, which a quadrupole field's two curvatures make it.
    /// </summary>
    [Fact]
    public void ATrapSaysThatItHoldsAndHowFastItsIonsOscillate()
    {
        var shown = Shown(Example("paul-trap-held"), out _);
        var held = shown["confined"];

        // One ion held shows only that one ion was held.
        Assert.Equal((1.0, 0.0, 1.0), (held.Value, held.Lower, held.Upper));

        var (along, across) = (shown["secularFrequencyX"], shown["secularFrequencyY"]);
        Assert.InRange(along.Value, 2.0 * across.Lower, 2.0 * across.Upper);
        Assert.DoesNotContain("oscillationFrequencyX", shown.Keys);

        // A single ion has no mean to resample.
        Assert.DoesNotContain("meanKineticEnergy", shown.Keys);
    }

    /// <summary>Each interval says where it comes from, in words that are of that figure.</summary>
    [Fact]
    public void AnIntervalSaysWhereItComesFrom()
    {
        var lens = Shown(Example("einzel-lens"), out _);
        const string Meshed = "how far it moves when flown more carefully and on a mesh twice as coarse";
        Assert.Equal((Meshed, Meshed), (lens["axisCrossing"].Basis, lens["flightTime"].Basis));
        Assert.Equal("from 21 ions", lens["focusingC1"].Basis);

        // A mesh is not spoken of where there is none.
        var mirror = Example("single-stage-reflectron");
        Assert.Equal("how far it moves when flown more carefully", Shown(mirror, out _)["flightTime"].Basis);
        Assert.Equal(
            "nothing has been compared to find how far off it is",
            ResultsCommand.Execute(mirror, preview: true).Classes.SelectMany(c => c.Figures).Single(f => f.Name == "flightTime").Measured!.Basis);

        var trap = Shown(Example("paul-trap-held"), out _);
        Assert.Equal("from 1 ion", trap["confined"].Basis);
        Assert.Equal("as closely as the time the ion was followed allows", trap["secularFrequencyX"].Basis);

        Assert.All(
            Shown(Example("drift-tube-diffusion"), out _).Values,
            figure => Assert.Equal("how far it moves on a density grid half as fine", figure.Basis));
    }

    /// <summary>An ion that never left the axis has no motion across it to have a frequency, which is no fault.</summary>
    [Fact]
    public void AnIonThatNeverMovedAcrossHasNoFrequencyThere()
    {
        var model = Compile(Example("single-stage-reflectron"));

        Assert.Null(FiguresOfMerit.Evaluator("oscillationFrequencyY")(model));
        Assert.Null(FiguresOfMerit.Measure("oscillationFrequencyY", model));

        // Nor is a drift from one end to the other an oscillation, though it has a strongest line.
        Assert.Null(FiguresOfMerit.Measure("oscillationFrequencyX", Compile(Example("free-flight"))));

        var carried = Compile(Example("traveling-wave-capture"));
        Assert.NotNull(FiguresOfMerit.Evaluator("secularFrequencyX")(carried));
        Assert.Null(FiguresOfMerit.Measure("secularFrequencyX", carried));
    }

    /// <summary>A packet's emittance is reported, about the area its temperature and its width give it.</summary>
    [Fact]
    public void APacketSaysWhatItOccupies()
    {
        var path = Example("thermal-emittance");
        var shown = Shown(path, out _);

        // sigma sqrt(kT/m)/v, which is what the example is a test of; three of the interval's own
        // half widths, since it is quoted at 68 percent.
        var wide = shown["emittance"];
        var half = (wide.Upper - wide.Lower) / 2.0;
        Assert.InRange(1.798, wide.Value - (3.0 * half), wide.Value + (3.0 * half));
        Assert.Contains("normalizedEmittance", shown.Keys);

        // All of them arrived, so none is still inside to have an energy.
        Assert.Equal((0.0, 0.0), (shown["confined"].Value, shown["confined"].Lower));
        Assert.DoesNotContain("meanKineticEnergy", shown.Keys);
    }

    /// <summary>A run's list begins with when the ions arrive, and gives where they land before what only a mirror is tuned by.</summary>
    [Fact]
    public void AListIsInTheOrderItIsReadIn()
    {
        var listed = ResultsCommand.Execute(Example("einzel-lens")).Classes.SelectMany(c => c.Figures).Select(f => f.Name).ToList();

        Assert.Equal("flightTime", listed[0]);
        Assert.True(listed.IndexOf("landingY") < listed.IndexOf("focusingC1"), string.Join(", ", listed));
        Assert.Equal(FiguresOfMerit.All.Select(f => f.Name).Order(StringComparer.Ordinal), FiguresOfMerit.AsRead.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal(listed.Count, FiguresOfMerit.AsRead.Count);
    }

    /// <summary>The spot a drifting packet makes is its width and its temperature's, which free flight adds in squares; and a focus makes it smaller.</summary>
    [Fact]
    public void ASpotIsAsWideAsThePacketHasBecome()
    {
        var spot = Shown(Example("thermal-emittance"), out _)["spotSize"];

        // 1 mm each way, and kT L^2 / 2 E of drift over 200 mm at 4 keV and 300 K.
        const double Kt = 8.617333262e-5 * 300.0;
        var exact = Math.Sqrt(2.0 * (1.0 + (Kt * 200.0 * 200.0 / (2.0 * 4000.0))));
        var half = (spot.Upper - spot.Lower) / 2.0;

        Assert.Equal("mm", spot.Unit);
        Assert.InRange(exact, spot.Value - (3.0 * half), spot.Value + (3.0 * half));
        Assert.InRange(half, 0.001, 0.03);

        // A lens with no beam makes no spot.
        var ideal = FiguresOfMerit.Evaluator("spotSize");
        Assert.Null(ideal(Compile(Example("einzel-lens"))));

        ProjectCommands.New(Path.Combine(_root, "models", "lens.json"), "template", "einzel-lens");

        double At(double volts)
        {
            var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(_root, "models", "lens.json")))!;
            var source = document["source"]!.AsObject();
            source["position"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": [15, 0, 0], "unit": "mm" }""");
            source["cloud"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "ions": 60, "seed": 3, "transverseSpread": { "value": 0.4, "unit": "mm" } }""");
            document["parameters"]!["centerPotential"]!["value"] = volts;
            var path = Path.Combine(_root, "models", $"spot{volts:0}.json");
            File.WriteAllText(path, document.ToJsonString());

            var size = ideal(Compile(path))!.Value * 1e3;
            output.WriteLine($"{volts} V: {size:G5} mm");
            return size;
        }

        // Off, it goes straight through and lands as wide as it set out; brought to a focus there, it lands small.
        var off = At(0.0);
        Assert.InRange(off, 0.9 * 0.4 * Math.Sqrt(2.0), 1.1 * 0.4 * Math.Sqrt(2.0));
        Assert.True(Enumerable.Range(6, 5).Select(k => At(50.0 * k)).Min() < 0.5 * off);
    }

    /// <summary>All of them is not more than all of them.</summary>
    [Fact]
    public void AFractionsIntervalIsNoWiderThanAFractionCanBe()
    {
        var all = Shown(Example("thermal-emittance"), out _)["transmission"];
        Assert.Equal((1.0, 1.0), (all.Value, all.Upper));
        Assert.InRange(all.Lower, 0.9998, 0.99999);
    }

    /// <summary>
    /// A focus is of a flight made at the tolerance declared, against one ten times tighter; and a
    /// residual gas leaves it as it was, where a gas the ion meets leaves none.
    /// </summary>
    [Fact]
    public void AFocusIsComparedWithATighterFlightAndSurvivesAResidualGas()
    {
        var path = Example("einzel-lens");
        var loose = Compile(path) with { RelativeTolerance = 1e-8 };
        var at = FiguresOfMerit.Evaluator("axisCrossing");
        var moved = Math.Abs(at(loose with { RelativeTolerance = loose.RelativeTolerance / 10.0 })!.Value - at(loose)!.Value);
        output.WriteLine($"the flight moves the focus {moved:G4} m");

        Assert.True(moved > 1e-12);
        Assert.Equal(moved, Assert.IsType<Evidence.Convergence>(FiguresOfMerit.Measure("axisCrossing", loose)!.Evidence).ResidualSi, 15);

        var vacuum = FiguresOfMerit.Measure("axisCrossing", Compile(path))!.ToString();
        Assert.Equal(vacuum, FiguresOfMerit.Measure("axisCrossing", InAGas(path, null, 1e-9))!.ToString());
        Assert.Null(FiguresOfMerit.Measure("axisCrossing", InAGas(path, null, 1e-2)));
    }

    /// <summary>
    /// What a shared flight earned is said to every figure that reads it, and a second model's
    /// recorded ion is a second flight.
    /// </summary>
    [Fact]
    public void WhatASharedFlightEarnedIsSaidToEveryFigure()
    {
        // The flow's file covers a corner the ions never visit, so every flight extrapolates it.
        var path = Example("quadrupole-rf-stable");
        File.WriteAllText(Path.Combine(_root, "models", "corner.vti"), """
            <?xml version="1.0"?>
            <VTKFile type="ImageData" version="1.0" byte_order="LittleEndian">
              <ImageData WholeExtent="0 1 0 1 0 1" Origin="0.003 0.003 0" Spacing="0.0001 0.0001 0.0001">
                <Piece Extent="0 1 0 1 0 1">
                  <PointData Vectors="velocity">
                    <DataArray type="Float64" Name="velocity" NumberOfComponents="3" format="ascii">
                      0 0 1 0 0 1 0 0 1 0 0 1 0 0 1 0 0 1 0 0 1 0 0 1
                    </DataArray>
                  </PointData>
                  <CellData/>
                </Piece>
              </ImageData>
            </VTKFile>
            """);
        var model = InAGas(path, "corner.vti", 1e-3);
        var other = model with { RelativeTolerance = model.RelativeTolerance * 100.0 };

        (string, CompiledModel)[] asked =
        [
            ("transmission", model), ("confined", model),
            ("secularFrequencyX", model), ("secularFrequencyY", model), ("secularFrequencyX", other),
        ];
        var apart = asked.Select(a => FiguresOfMerit.Measure(a.Item1, a.Item2)!).ToList();
        Assert.All(apart, figure => Assert.Contains(figure.Warnings, w => w.Code == "gas.flow-extrapolated"));
        Assert.NotEqual(apart[2].ToString(), apart[4].ToString());

        using var sharing = FiguresOfMerit.ShareFlightsWithin();

        foreach (var ((name, of), alone) in asked.Zip(apart))
        {
            var together = FiguresOfMerit.Measure(name, of)!;
            Assert.Equal(alone.ToString(), together.ToString());
            Assert.Equal(alone.Warnings.Select(w => w.Message), together.Warnings.Select(w => w.Message));
        }
    }

    /// <summary>A density with no cloud declared starts from one of its own, and no figure of it is of an ensemble that is missing.</summary>
    [Fact]
    public void ADensityWithoutACloudIsNotAskedForOne()
    {
        var path = Example("drift-tube-diffusion");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(document["source"]!.AsObject().Remove("cloud"));
        File.WriteAllText(path, document.ToJsonString());

        Assert.Contains("transitTime", Shown(path, out var outcome).Keys);
        Assert.DoesNotContain(outcome.Warnings, w => w.Code == "results.no-cloud");
    }

    /// <summary>
    /// A packet with nothing to move it does not arrive. The leading edge of what diffuses is a vanishing part of an ion at the detector, and
    /// the mean of when that came is not a transit time.
    /// </summary>
    [Fact]
    public void APacketThatStaysHasNoTransitTime()
    {
        var path = Example("drift-tube-diffusion");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        document["fields"]![0]!["field"]!["value"] = System.Text.Json.Nodes.JsonNode.Parse("[0, 0, 0]");
        File.WriteAllText(path, document.ToJsonString());

        var shown = Shown(path, out _);
        output.WriteLine($"{shown["transmission"].Value:G3}");
        Assert.InRange(shown["transmission"].Value, double.Epsilon, 1e-6);
        Assert.DoesNotContain("transitTime", shown.Keys);
    }

    private static CompiledModel InAGas(string path, string? flow, double mbar)
    {
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        document["schemaVersion"] = "0.36";
        document["transport"]!["gas"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {
              "model": "langevin",
              "pressure": { "value": 0.001, "unit": "mbar" },
              "mass": { "value": 28.0134, "unit": "Da" },
              "polarizability": { "value": 1.7403e-30, "unit": "m^3" }
            }
            """);
        document["transport"]!["gas"]!["pressure"]!["value"] = mbar;

        if (flow is not null)
        {
            document["transport"]!["gas"]!["velocityField"] =
                new System.Text.Json.Nodes.JsonObject { ["path"] = flow, ["array"] = "velocity" };
            document["source"]!["cloud"] = System.Text.Json.Nodes.JsonNode.Parse(
                """{ "ions": 12, "seed": 5, "transverseSpread": { "value": 0.05, "unit": "mm" } }""");
        }

        File.WriteAllText(path, document.ToJsonString());

        return Compile(path);
    }

    /// <summary>Every figure asked of one list reads one flight of the cloud, and hears what it earned.</summary>
    [Fact]
    public void OneFlightOfTheCloudServesEveryFigure()
    {
        var model = Compile(Example("thermal-emittance"));
        string[] asked = ["resolvingPower", "transmission", "emittance", "confined"];

        var apart = asked.ToDictionary(name => name, name => FiguresOfMerit.Measure(name, model)!);
        var flown = 0;

        FiguresOfMerit.BeforeFlightForTest.Value = _ => Interlocked.Increment(ref flown);

        try
        {
            using var sharing = FiguresOfMerit.ShareFlightsWithin();

            foreach (var name in asked)
            {
                var together = FiguresOfMerit.Measure(name, model)!;

                Assert.Equal(apart[name].ToString(), together.ToString());
                Assert.Equal(apart[name].Warnings.Select(w => w.Message), together.Warnings.Select(w => w.Message));
            }

            Assert.Equal(model.Cloud.Ions, flown);

            // Another model's cloud is another flight.
            FiguresOfMerit.Measure("transmission", model with { RelativeTolerance = model.RelativeTolerance * 2.0 });
            Assert.Equal(2 * model.Cloud.Ions, flown);
        }
        finally
        {
            FiguresOfMerit.BeforeFlightForTest.Value = null;
        }
    }

    private string Edited(string example, Action<System.Text.Json.Nodes.JsonNode> edit)
    {
        var path = Example(example);
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        edit(document);
        File.WriteAllText(path, document.ToJsonString());

        return path;
    }

    /// <summary>A packet stopped on its way has the width it had, as a study reads it, and nothing has arrived to be timed.</summary>
    [Fact]
    public void APacketStillOnItsWayHasAWidth()
    {
        var path = Edited("drift-tube-diffusion", model => model["transport"]!["maximumFlightTime"]!["value"] = 100);
        var shown = Shown(path, out _);

        Assert.DoesNotContain("transitTime", shown.Keys);
        Assert.Equal(FiguresOfMerit.Evaluator("radialSpread")(Compile(path))!.Value * 1e3, shown["radialSpread"].Value, 9);
        Assert.True(shown["radialSpread"].Lower < shown["radialSpread"].Value);
    }

    /// <summary>
    /// A grid that cannot be made coarser along each axis gives its figures no interval, so there are none,
    /// and why is said: at four by four the second grid was the first, and every figure came back exact.
    /// </summary>
    /// <param name="x">Intervals along the tube.</param>
    /// <param name="y">Intervals across it.</param>
    /// <param name="compared">Whether a grid half as fine has fewer along each.</param>
    [Theory]
    [InlineData(4, 4, false)]
    [InlineData(64, 4, false)]
    [InlineData(4, 8, false)]
    [InlineData(64, 8, true)]
    public void AGridThatCannotBeHalvedGivesNoFigures(int x, int y, bool compared)
    {
        var path = Edited("drift-tube-diffusion", model =>
        {
            model["transport"]!["densityGrid"]!["intervalsX"] = x;
            model["transport"]!["densityGrid"]!["intervalsY"] = y;
        });
        var shown = Shown(path, out var outcome);
        var said = outcome.Warnings.Where(w => w.Code == "density.not-compared").ToList();

        Assert.Equal(compared, shown.ContainsKey("transitTime"));
        Assert.Equal(compared ? 0 : 1, said.Count);
        Assert.All(said, w => Assert.Contains("transitTime, transmission", w.Message, StringComparison.Ordinal));

        // All the ions of it arrived, and the list says so of none of the figures it leaves out.
        Assert.Equal(
            compared ? null : "it could not be compared with the same on a coarser grid, which is what says how far off it is",
            outcome.Classes.SelectMany(c => c.Figures).Single(f => f.Name == "transitTime").Absent);
        Assert.All(shown.Values, figure => Assert.True(figure.Lower < figure.Upper));
    }

    /// <summary>
    /// An ion that crossed a gap, or went half way round a magnet, or moved along an axis by the last digit of its
    /// position, did not oscillate, though each record has a strongest line inside the band.
    /// </summary>
    /// <param name="example">The model.</param>
    /// <param name="figure">The frequency.</param>
    [Theory]
    [InlineData("parallel-plate-gap-3d", "oscillationFrequencyY")]
    [InlineData("parallel-plate-gap-3d", "oscillationFrequencyZ")]
    [InlineData("magnetic-sector-180", "oscillationFrequencyX")]
    public void AnIonThatDidNotGoToAndFroHasNoFrequency(string example, string figure)
    {
        var model = Compile(Example(example));

        Assert.NotNull(FiguresOfMerit.Evaluator(figure)(model));
        Assert.Null(FiguresOfMerit.Measure(figure, model));
    }

    /// <summary>Two cycles are an oscillation and fewer are not, whatever ripple is on them; and none is one that is a rounding of a longer path.</summary>
    [Fact]
    public void AnOscillationIsTwoCyclesOrMore()
    {
        static bool Seen(double cycles, double amplitude, double ripple = 0.0, double drift = 0.0) => FiguresOfMerit.Oscillated(
            [.. Enumerable.Range(0, 2001).Select(k => k / 2000.0).Select(t => new Transport.Integration.TrajectorySample(
                t, new(t, (amplitude * (Math.Cos(2.0 * Math.PI * cycles * t) + (ripple * Math.Cos(2.0 * Math.PI * 97.0 * t)))) + (drift * t), 0.0), default))], 1);

        Assert.True(Seen(2.1, 1e-3));
        Assert.True(Seen(50.0, 1e-3));
        Assert.True(Seen(6.0, 1e-3, drift: 2e-3));
        Assert.False(Seen(1.4, 1e-3));
        Assert.False(Seen(0.5, 1e-3, ripple: 0.02));
        Assert.True(Seen(50.0, 1e-9));
        Assert.False(Seen(50.0, 1e-15));
        Assert.False(FiguresOfMerit.Oscillated([new(0.0, default, default), new(1.0, default, default)], 1));
    }

    /// <summary>A frequency read from a record that filled before the flight ended says how much of the flight it is of.</summary>
    [Fact]
    public void AFrequencyOfPartOfAFlightSaysSo()
    {
        var model = Compile(Example("orbital-trap-frequency"));
        var whole = FiguresOfMerit.Measure("oscillationFrequencyX", model)!;
        Assert.DoesNotContain(whole.Warnings, w => w.Code == "spectrum.record-cut");

        var longer = model with { MaximumFlightTimeSi = 6.0 * model.MaximumFlightTimeSi, SampleIntervalSi = 1e-12, RelativeTolerance = 1e-12 };
        var cut = FiguresOfMerit.Measure("oscillationFrequencyX", longer)!;
        var said = Assert.Single(cut.Warnings, w => w.Code == "spectrum.record-cut");
        output.WriteLine(said.Message);
        Assert.Equal(WarningSeverity.Qualified, said.Severity);
    }

    /// <summary>
    /// A small packet nearly at rest has an emittance over the draws of it that have one: a draw of one ion several times
    /// over, or of ions going across the packet's way, has none, and ended the request.
    /// </summary>
    [Fact]
    public void ADrawWithNoAreaIsLeftOut()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "slow.json");
        File.WriteAllText(path, """
            { "schemaVersion": "0.3", "name": "slow",
              "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
              "source": { "position": { "value": [-5, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] },
                          "accelerationPotential": { "value": 0.01, "unit": "V" },
                          "cloud": { "ions": 4, "seed": 20, "temperature": { "value": 300, "unit": "K" }, "transverseSpread": { "value": 1, "unit": "mm" } } },
              "fields": [ { "type": "fieldFree" } ],
              "detector": { "planePoint": { "value": [0, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
              "transport": { "mode": "trajectory", "relativeTolerance": 1e-10, "maximumFlightTime": { "value": 1000, "unit": "us" } } }
            """);
        var shown = Shown(path, out _);

        Assert.Contains("transmission", shown.Keys);
        Assert.Contains("emittance", shown.Keys);
        Assert.Contains("normalizedEmittance", shown.Keys);
    }

    /// <summary>A turn-around that is nought because the source is cold says that, and not that nothing was compared.</summary>
    [Fact]
    public void AnExactFigureSaysWhyItIsExact()
    {
        var shown = Shown(Example("single-stage-reflectron"), out _);
        Assert.Equal(0.0, shown["turnAroundTime"].Value);
        Assert.Equal("no source temperature, so no thermal turn-around", shown["turnAroundTime"].Basis);
    }

    /// <summary>A preview of an ion still flying when its time ran out says so, as a run does: the time is the limit and not an arrival.</summary>
    [Fact]
    public void APreviewOfAnIonThatNeverArrivedSaysSo()
    {
        var held = PreviewCommand.Execute(Example("paul-trap-held"));
        Assert.Equal("MaximumFlightTimeReached", held.Outcome);
        Assert.Equal("Qualified", Assert.Single(held.FlightTime.Warnings, w => w.Code == "TRAJECTORY_INCOMPLETE").Severity);

        Assert.DoesNotContain(PreviewCommand.Execute(Example("free-flight")).FlightTime.Warnings, w => w.Code == "TRAJECTORY_INCOMPLETE");
    }
}
