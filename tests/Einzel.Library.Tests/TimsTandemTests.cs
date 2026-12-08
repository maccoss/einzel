using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Io;
using Einzel.Library;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// The second-generation tunnel: two regions, so one population is stored while another is
/// analysed. The device's claim is spatial decoupling, and that is what is asked here.
/// </summary>
/// <remarks>
/// <para>
/// Silveira's 96 mm tunnel holds an accumulation trap upstream of the analysis region, each
/// a rising edge where ions park by mobility and a plateau they elute across, with the field
/// on the rising edge going as the square root of position. The parallel-accumulation mode
/// then accumulates and analyses at the same time in different places, which is what takes
/// the duty cycle to 100 per cent.
/// </para>
/// <para>
/// <b>The square-root edge is measurably a different device from the analyser's linear
/// one.</b> An ion parks where the field balances the gas, so on a field going as the square
/// root of position the parking point goes as the <em>square</em> of one over the mobility,
/// where the analyser template's linear field gives one over the mobility. That is a
/// discriminating check on the profile rather than a plausibility one: a model that had
/// merely got the magnitude right would show the wrong exponent.
/// </para>
/// <para>
/// The packet is released inside the storage region rather than up the funnel, because the
/// funnel's delivery is what `TimsFrontEndTests` measures; what is isolated here is what the
/// two regions do once ions are in them.
/// </para>
/// </remarks>
public sealed class TimsTandemTests(ITestOutputHelper output)
{
    /// <summary>
    /// The storage region's extents, read from the template rather than repeated here.
    /// </summary>
    /// <remarks>
    /// Repeating them would make the test pass or fail on whether two files agree about a
    /// number, which is not what it is for - and the extents moved once already, when the
    /// first version borrowed the first-generation tunnel's 23 mm rise and 18 mm plateau for
    /// a 96 mm tunnel that has neither.
    /// </remarks>
    private static (double Start, double Rise, double Plateau, double PeakField) Storage()
    {
        var parameters = ModelValidator
            .Validate(ModelJson.Parse(DeviceTemplates.Read("tims-tandem"))).Model!
            .Parameters.Parameters;

        return (parameters["storageStart"].Value.SiValue * 1e3,
                parameters["storageRise"].Value.SiValue * 1e3,
                parameters["storagePlateau"].Value.SiValue * 1e3,
                parameters["storagePeakField"].Value.SiValue);
    }

    /// <summary>What a run ended with, whichever path flew it.</summary>
    private sealed record Ended(
        DensityField Density,
        double Launched,
        double Collected,
        double Remaining,
        IReadOnlyDictionary<string, double> Lost);

    private static (Ended Outcome, CompiledModel Model) Run(
        double mobilityRatio,
        double sourceMm,
        double flightUs,
        double storageField = 5000.0,
        double analysisField = 5000.0,
        double? analysisRampTo = null)
    {
        var document = JsonNode.Parse(DeviceTemplates.Read("tims-tandem"))!;

        document["parameters"]!["sourceX"]!["value"] = sourceMm;
        document["parameters"]!["storagePeakField"]!["value"] = storageField;
        document["parameters"]!["analysisPeakField"]!["value"] = analysisField;

        var mobility = 0.042802 * mobilityRatio;
        document["parameters"]!["mobilityZeroField"]!["value"] = mobility;
        document["transport"]!["mobility"]!["zeroField"]!["value"] = mobility;

        document["transport"]!["maximumFlightTime"] = JsonNode.Parse($$$"""{ "value": {{{flightUs}}}, "unit": "us" }""");
        document["transport"]!["densityGrid"]!["intervalsX"] = 256;
        document["transport"]!["densityGrid"]!["intervalsY"] = 16;

        // One phase, or two where the analysis field is ramped: the shipped sequence's fill
        // is the funnel's business and is tested there.
        document["sequence"] = analysisRampTo is { } to
            ? new JsonArray(
                JsonNode.Parse($$$"""
                    { "name": "hold", "duration": { "value": {{{flightUs / 4.0}}}, "unit": "us" },
                      "set": { "storagePeakField": { "value": {{{storageField}}}, "unit": "V/m" },
                               "analysisPeakField": { "value": {{{analysisField}}}, "unit": "V/m" } } }
                    """),
                JsonNode.Parse($$$"""
                    { "name": "scan", "duration": { "value": {{{flightUs * 0.75}}}, "unit": "us" },
                      "set": { "storagePeakField": { "value": {{{storageField}}}, "unit": "V/m" },
                               "analysisPeakField": { "value": {{{analysisField}}}, "unit": "V/m" } },
                      "ramp": { "analysisPeakField": { "value": {{{to}}}, "unit": "V/m" } } }
                    """))
            : new JsonArray(
                JsonNode.Parse($$$"""
                    { "name": "hold", "duration": { "value": {{{flightUs}}}, "unit": "us" },
                      "set": { "storagePeakField": { "value": {{{storageField}}}, "unit": "V/m" },
                               "analysisPeakField": { "value": {{{analysisField}}}, "unit": "V/m" } } }
                    """));

        var validation = ModelValidator.Validate(ModelJson.Parse(document.ToJsonString()));

        Assert.True(
            validation.IsValid,
            validation.IsValid ? string.Empty : string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        var built = FieldAssembly.BuildReported(validation.Model!);

        // A RAMP IS WALKED ONLY BY THE SEQUENCED RUN. The wholly diffusive solver reads the
        // field once and never looks at the sequence, so a "scan" flown through it is a hold:
        // this helper did exactly that until a test asked the scanned population to reach the
        // detector and found it parked where it began, with the field it was supposedly
        // ramped away from still at full strength.
        if (analysisRampTo is not null)
        {
            var sequenced = SequencedRun.Execute(validation.Model!, built.Field, BackgroundGas.FromModel(validation.Model!.Gas!));
            var density = sequenced.FinalDensity!;
            var launched = (double)(validation.Model!.Cloud.Population ?? 1);

            return (new Ended(
                density,
                launched,
                sequenced.Arrived,
                density.Population(),
                sequenced.Losses.ToDictionary(loss => loss.Surface, loss => loss.Ions)), validation.Model!);
        }

        var outcome = DiffusionRun.Execute(validation.Model!, built.Field, built.Warnings, scheme: StepScheme.Implicit, stepGain: 64.0);
        return (new Ended(
            outcome.Result.Density,
            outcome.Launched,
            outcome.Result.Collected,
            outcome.Result.Remaining,
            outcome.Result.Lost), validation.Model!);
    }

    /// <summary>How much of the density lies between two axial positions, of what was launched.</summary>
    private static double Between(Ended outcome, double fromMm, double toMm)
    {
        var density = outcome.Density;
        var ions = 0.0;

        for (var j = 0; j < density.Grid.CountY; j++)
        {
            var volume = density.CellVolume(j);

            for (var i = 0; i < density.Grid.CountX; i++)
            {
                var x = density.Grid.X(i) * 1e3;

                if (x >= fromMm && x < toMm)
                {
                    ions += density[i, j] * volume;
                }
            }
        }

        // Of what SURVIVES, not of what was launched. This stage carries no radial confinement
        // over the funnel-wide tracked region, so about a fifth of any packet reaches the bore
        // during a millisecond hold - equally in every arm of every comparison here. Dividing
        // by the launched population would make "where is the density" unanswerable above
        // four fifths and would have the tests failing on a loss they are not about.
        return ions / outcome.Remaining;
    }

    /// <summary>What fraction of the launched population is still in flight at all.</summary>
    private static double Surviving(Ended outcome) =>
        outcome.Remaining / outcome.Launched;

    /// <summary>
    /// On a rising edge whose field goes as the square root of position, the parking point
    /// goes as the square of one over the mobility.
    /// </summary>
    [Fact]
    public void ParkingPositionGoesAsTheSquareOfOneOverMobility()
    {
        var measured = new Dictionary<double, double>();
        var (start, rise, _, peak) = Storage();

        foreach (var ratio in new[] { 1.5, 1.0, 0.75 })
        {
            var (outcome, _) = Run(ratio, sourceMm: 10.0, flightUs: 2500.0);
            var (x, _) = outcome.Density.Centroid();
            measured[ratio] = x * 1e3;

            // Where the declared profile balances the gas: the field is peak sqrt(z / rise)
            // and the ion is held where mu E = v_g, so z = rise (v_g / (K peak))^2.
            var balance = start + (rise * Math.Pow(150.0 / (0.042802 * ratio * peak), 2.0));

            output.WriteLine($"K x {ratio:F2}: parked at {measured[ratio]:F2} mm, closed form {balance:F2} mm");

            Assert.Equal(balance, measured[ratio], 2.5);
            Assert.True(measured[ratio] < start + rise, "the ion parked past the rising edge, where the balance is not stable");
        }

        // The exponent, which is what separates this profile from the analyser's linear one:
        // halving the mobility should move the parking point out by four, not by two.
        var ratioOfPositions = measured[0.75] / measured[1.5];
        var square = Math.Pow(1.5 / 0.75, 2.0);

        output.WriteLine($"position ratio across a factor of two in mobility: {ratioOfPositions:F2} against {square:F2} for an inverse square, {1.5 / 0.75:F2} for an inverse");

        Assert.Equal(square, ratioOfPositions, 0.8);
    }

    /// <summary>
    /// Scanning the analysis region does not release what the storage region holds, which is
    /// the whole claim of the two-region design.
    /// </summary>
    [Fact]
    public void ScanningTheAnalysisRegionLeavesTheStoredPopulationAlone()
    {
        // Held while the analysis field is walked all the way to zero.
        var (scanned, _) = Run(1.0, sourceMm: 10.0, flightUs: 3000.0, analysisRampTo: 0.0);

        var (start, rise, plateau, _) = Storage();
        var end = start + rise + plateau;
        var stayed = Between(scanned, 0.0, end);
        var leaked = Between(scanned, end, 200.0);
        var (x, _) = scanned.Density.Centroid();

        output.WriteLine($"analysis field ramped 5000 -> 0 V/m: {stayed:P2} of the surviving density still in the "
            + $"storage region (centre {x * 1e3:F2} mm), {leaked:P3} past it, "
            + $"{scanned.Collected / scanned.Launched:P3} collected; {Surviving(scanned):P1} of the launched "
            + "population survived the hold at all");

        // The claim is decoupling, so what must be true is that nothing crossed out of the
        // storage region and nothing reached the detector - not that no ion was lost to the
        // wall, which happens equally whatever the analysis region is doing.
        Assert.True(stayed > 0.99, $"only {stayed:P1} of the surviving density stayed in the storage region while the analysis region was scanned");
        Assert.True(leaked < 0.005, $"{leaked:P2} of the density crossed out of the storage region during the scan");
        Assert.True(scanned.Collected / scanned.Launched < 0.001, "the scan eluted the stored population, so the regions are not decoupled");
    }

    /// <summary>
    /// And pulsing the storage field down does release it: the gas carries it over what was
    /// the barrier and into the analysis region.
    /// </summary>
    [Fact]
    public void ThePulseTransfersTheStoredPopulationIntoTheAnalysisRegion()
    {
        var (held, _) = Run(1.0, sourceMm: 10.0, flightUs: 2500.0);
        var (pulsed, _) = Run(1.0, sourceMm: 10.0, flightUs: 2500.0, storageField: 0.0);

        var (start, rise, plateau, _) = Storage();
        var end = start + rise + plateau;
        var heldInStorage = Between(held, 0.0, end);
        var pulsedInStorage = Between(pulsed, 0.0, end);
        var pulsedDownstream = Between(pulsed, end, 200.0);
        var (hx, _) = held.Density.Centroid();
        var (px, _) = pulsed.Density.Centroid();

        // Where the analysis region's own rising edge balances the gas for this ion, which is
        // where a transferred population should come to rest: the same closed form as the
        // storage region's, on the analysis region's start, length and field.
        var parameters = ModelValidator
            .Validate(ModelJson.Parse(DeviceTemplates.Read("tims-tandem"))).Model!
            .Parameters.Parameters;
        var analysisBalance =
            (parameters["analysisStart"].Value.SiValue * 1e3)
            + (parameters["analysisRise"].Value.SiValue * 1e3
               * Math.Pow(150.0 / (0.042802 * parameters["analysisPeakField"].Value.SiValue), 2.0));

        output.WriteLine($"storage held:   {heldInStorage:P2} in the storage region, centre {hx * 1e3:F2} mm");
        output.WriteLine($"storage pulsed: {pulsedInStorage:P2} in the storage region, {pulsedDownstream:P2} downstream, "
            + $"centre {px * 1e3:F2} mm against the analysis region's own balance point at {analysisBalance:F2} mm");

        Assert.True(heldInStorage > 0.99, "the held control did not hold, so the pulse has nothing to be compared against");
        Assert.True(pulsedDownstream > 0.9, $"the pulse moved only {pulsedDownstream:P1} of the density downstream");

        // And it does not merely leave - it parks where the analysis region holds it, which is
        // what makes this a transfer between two traps rather than a loss out of one.
        Assert.Equal(analysisBalance, px * 1e3, 2.5);
    }

    /// <summary>
    /// A population parked in the analysis region elutes to the detector when the analysis
    /// field is scanned down: across the plateau, out of the tunnel and into the exit funnel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The other tests here stop at where ions park. This one asks for the device's output,
    /// and it is what found that the template could not produce one: the exit funnel's
    /// potential was written as two and a half rise-voltages a region, which is the tunnel's
    /// end potential only when a plateau is as long as its rising edge. The storage plateau
    /// is 5 mm on a 55 mm edge, so the funnel stood some 250 V above the last ring - 30 kV/m
    /// against a gas that balances 3.5 - and every eluting ion ended on the last three rings.
    /// </para>
    /// <para>
    /// Asserted two ways because each alone is weaker: most of the population reaches the
    /// detector, and what is lost is not lost on the rings beside the tunnel's exit.
    /// </para>
    /// </remarks>
    [Fact]
    public void AScannedPopulationElutesThroughTheExitFunnelToTheDetector()
    {
        var (scanned, model) = Run(1.0, sourceMm: 70.0, flightUs: 3000.0, analysisRampTo: 0.0);

        var collected = scanned.Collected / scanned.Launched;
        var rings = (int)Math.Round(model.Parameters.Parameters["ringCount"].Value.SiValue);
        var onTheLastRings = scanned.Lost
            .Where(loss => Enumerable.Range(rings - 6, 6).Any(ring => loss.Key == $"ring-{ring}"))
            .Sum(loss => loss.Value) / scanned.Launched;

        output.WriteLine($"analysis field ramped 5000 -> 0 V/m from a packet at 70 mm: {collected:P2} collected, "
            + $"{onTheLastRings:P3} lost on the last six rings, {Surviving(scanned):P2} still in flight");

        foreach (var loss in scanned.Lost.Where(loss => loss.Value / scanned.Launched > 1e-3))
        {
            output.WriteLine($"  {loss.Key}: {loss.Value / scanned.Launched:P2}");
        }

        Assert.True(collected > 0.5, $"only {collected:P1} of the scanned population reached the detector");
        Assert.True(onTheLastRings < 0.05, $"{onTheLastRings:P1} of the population ended on the rings beside the tunnel's exit");
    }

    /// <summary>
    /// Two mobilities scanned out of the analysis region in one run arrive apart, the less
    /// mobile first, and both arrive.
    /// </summary>
    /// <remarks>
    /// What a mobility analyzer is for, and what one population a run cannot show. A parked ion
    /// is released when the falling field can no longer hold it against the gas, which is
    /// sooner for the ion the gas pushes harder: trapped mobility elutes in the order opposite
    /// to a drift tube's. The ramp is walked per species - each steps through its own
    /// cycle-averaged well at each instant - and a run that held the field instead would
    /// collect nothing.
    /// </remarks>
    [Fact]
    public void TwoMobilitiesScannedTogetherEluteLeastMobileFirst()
    {
        var document = JsonNode.Parse(DeviceTemplates.Read("tims-tandem"))!.AsObject();

        document["schemaVersion"] = "0.18";
        document["parameters"]!["sourceX"]!["value"] = 70.0;
        document["transport"]!["maximumFlightTime"] = JsonNode.Parse("""{ "value": 3000, "unit": "us" }""");
        document["transport"]!["densityGrid"]!["intervalsX"] = 256;
        document["transport"]!["densityGrid"]!["intervalsY"] = 16;
        document["transport"]!.AsObject().Remove("mobility");
        document["source"]!["cloud"]!.AsObject().Remove("population");

        var massToCharge = document["ion"]!["massToCharge"]!.DeepClone();
        document.Remove("ion");

        JsonNode Member(string name, double ratio) => new JsonObject
        {
            ["name"] = name,
            ["massToCharge"] = massToCharge.DeepClone(),
            ["chargeNumber"] = 1,
            ["mobility"] = new JsonObject
            {
                ["zeroField"] = new JsonObject { ["value"] = 0.042802 * ratio, ["unit"] = "m^2/(V s)" },
            },
            ["population"] = 50000,
        };

        document["species"] = new JsonArray(Member("slow", 0.9), Member("quick", 1.1));

        document["sequence"] = new JsonArray(
            JsonNode.Parse("""
                { "name": "hold", "duration": { "value": 750, "unit": "us" },
                  "set": { "storagePeakField": { "value": 5000, "unit": "V/m" },
                           "analysisPeakField": { "value": 5000, "unit": "V/m" } } }
                """),
            JsonNode.Parse("""
                { "name": "scan", "duration": { "value": 2250, "unit": "us" },
                  "set": { "storagePeakField": { "value": 5000, "unit": "V/m" },
                           "analysisPeakField": { "value": 5000, "unit": "V/m" } },
                  "ramp": { "analysisPeakField": { "value": 0, "unit": "V/m" } } }
                """));

        var validation = ModelValidator.Validate(ModelJson.Parse(document.ToJsonString()));

        Assert.True(
            validation.IsValid,
            validation.IsValid ? string.Empty : string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        var model = validation.Model!;
        var built = FieldAssembly.BuildReported(model);
        var run = SequencedRun.Execute(model, built.Field, BackgroundGas.FromModel(model.Gas!));

        Assert.Equal(2, run.Species.Count);

        double Mean(SequencedSpecies member) =>
            member.Arrivals.Sum(a => a.TimeSeconds * a.Ions) / member.Arrivals.Sum(a => a.Ions) * 1e6;

        var slow = run.Species[0];
        var quick = run.Species[1];

        output.WriteLine(
            $"slow (0.9 K): {slow.Arrived / slow.Launched:P1} arrived at {Mean(slow):F0} us; "
            + $"quick (1.1 K): {quick.Arrived / quick.Launched:P1} at {Mean(quick):F0} us");

        Assert.True(slow.Arrived / slow.Launched > 0.5, $"only {slow.Arrived / slow.Launched:P1} of the less mobile population eluted");
        Assert.True(quick.Arrived / quick.Launched > 0.5, $"only {quick.Arrived / quick.Launched:P1} of the more mobile population eluted");
        Assert.True(Mean(slow) + 100.0 < Mean(quick), "the less mobile population elutes first, by more than a peak width");

        // The totals are the populations' sums.
        Assert.Equal(slow.Arrived + quick.Arrived, run.Arrived, run.Arrived * 1e-12);
    }

    /// <summary>
    /// Past the tunnel's last ring nothing stands in an eluted ion's way: the exit funnel
    /// starts at the potential the tunnel ends at and falls from there.
    /// </summary>
    /// <remarks>
    /// The cheap half of the elution test, on the solved potential alone. Two mistakes each
    /// fail it: an exit funnel set from a formula that is not the tunnel's own profile, and a funnel gradient with its sign the wrong way round (25 V above). What is left is about 2 V, the plateau's own slope
    /// continuing over the last millimetre between the last ring and the funnel.
    /// </remarks>
    [Fact]
    public void TheExitFunnelIsNoBarrierPastTheTunnel()
    {
        var document = JsonNode.Parse(DeviceTemplates.Read("tims-tandem"))!.AsObject();
        document.Remove("sequence");

        var validation = ModelValidator.Validate(ModelJson.Parse(document.ToJsonString()));

        Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);

        var model = validation.Model!;
        // The cycle mean, not the field's own answer: asked plainly, a driven field gives the
        // instant t = 0, with every funnel plate at the top of its RF swing.
        var driven = Assert.IsAssignableFrom<ITimeVaryingField>(FieldAssembly.BuildReported(model).Field);
        var period = driven.ShortestPeriodSeconds;

        double Mean(double x) =>
            driven.CycleMeanPotentialAt(new Einzel.Core.Geometry.Vec3(x, 0.0, 0.0), 0.0, period, 64);
        var parameters = model.Parameters.Parameters;
        var tunnelEnd = parameters["tunnelLength"].Value.SiValue;
        var funnelEnd = tunnelEnd + parameters["gateGap"].Value.SiValue + parameters["exitFunnelLength"].Value.SiValue;

        var atTunnelEnd = Mean(tunnelEnd);
        var highest = double.NegativeInfinity;

        for (var x = tunnelEnd; x <= funnelEnd; x += 0.25e-3)
        {
            highest = Math.Max(highest, Mean(x));
        }

        var atFunnelEnd = Mean(funnelEnd - 3e-3);

        output.WriteLine($"on the axis: {atTunnelEnd:F2} V at the tunnel's end, at most {highest:F2} V past it, "
            + $"{atFunnelEnd:F2} V three millimetres short of the funnel's end");

        Assert.True(highest - atTunnelEnd < 5.0, $"the potential rises {highest - atTunnelEnd:F1} V past the tunnel's end");
        Assert.True(atFunnelEnd < atTunnelEnd, "the exit funnel does not pull an eluted ion onward");
    }
}
