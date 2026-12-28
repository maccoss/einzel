using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// A picture of a model in gas shows the flight <c>einzel run</c> computes, not a vacuum one.
/// </summary>
/// <remarks>
/// <para>
/// The viewport and <c>einzel render still</c> flew a gas model's bundle with no collision
/// sampler, so their rays were vacuum rays beside a run that collided. The model here is
/// the corpus thermalization example cut to a few ions: field-free, 5 eV, m/z 500, 2 ms in
/// 0.01 mbar of nitrogen.
/// </para>
/// <para>
/// Nothing asserted is a number this engine produced. In vacuum the flight is a straight
/// line at constant energy, so every drawn energy is the declared 5 eV and the ion ends
/// <c>v t</c> downstream. In gas the picture must be the run's own flight, member for
/// member - an equality - and equipartition says the ions cannot still be at 5 eV.
/// </para>
/// </remarks>
public sealed class DeclaredFlightTests(ITestOutputHelper output) : IDisposable
{
    private const int Ions = 6;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-declared-flight", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The thermalization example, with fewer ions and optionally no gas.</summary>
    private string Model(
        bool gas, bool cloud = true, double uniformVm = 0.0, double pressureMbar = 0.0, bool spaceCharge = false)
    {
        Directory.CreateDirectory(_root);

        var document = JsonNode.Parse(ExampleModels.Read("thermalization"))!.AsObject();

        if (uniformVm != 0.0)
        {
            // A field, so the flight between collisions is a curve the integrator steps
            // through rather than a straight line the analytic drift jumps across: every
            // collision and the end of the flight are then no longer forced samples.
            document["fields"] = JsonNode.Parse(
                $$"""[{ "type": "uniform", "field": { "value": [{{uniformVm}}, {{0.5 * uniformVm}}, 0], "unit": "V/m" } }]""");
        }

        if (cloud)
        {
            document["source"]!["cloud"]!["ions"] = Ions;
        }
        else
        {
            Assert.True(document["source"]!.AsObject().Remove("cloud"));

            // A meter away rather than ten, so the vacuum ion arrives inside the 2 ms.
            document["detector"]!["planePoint"]!["value"]![0] = 1000.0;
        }

        if (!gas)
        {
            Assert.True(document["transport"]!.AsObject().Remove("gas"));
        }
        else if (pressureMbar > 0.0)
        {
            document["transport"]!["gas"]!["pressure"]!["value"] = pressureMbar;
        }

        if (spaceCharge)
        {
            document["transport"]!["spaceCharge"] = "direct";
        }

        var path = Path.Combine(
            _root,
            $"{(gas ? "gas" : "vacuum")}-{(cloud ? "cloud" : "ion")}-{uniformVm}-{pressureMbar}-{spaceCharge}.json");

        File.WriteAllText(path, document.ToJsonString());

        return path;
    }

    private static CompiledModel Compile(string path)
    {
        var validation = ModelValidator.Validate(
            ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));

        Assert.True(validation.IsValid);

        return validation.Model!;
    }

    /// <summary>How far a 5 eV, m/z 500 ion goes in the 2 ms the model allows, in millimeters.</summary>
    private static double VacuumReachMm()
    {
        const double charge = 1.602176634e-19;
        const double dalton = 1.66053906660e-27;

        return Math.Sqrt(2.0 * 5.0 * charge / (500.0 * dalton)) * 2.0e-3 * 1.0e3;
    }

    /// <summary>The vacuum bundle is straight lines at the declared energy - the control.</summary>
    [Fact]
    public void AVacuumBundleIsStraightLinesAtTheDeclaredEnergy()
    {
        var outcome = ViewportCommand.Execute(Model(gas: false));

        Assert.Equal(Ions, outcome.Trajectories.Count);

        foreach (var path in outcome.Trajectories)
        {
            Assert.All(path.EnergyEv, energy => Assert.Equal(5.0, energy, 9));
            Assert.InRange(path.PointsMm[^1][0] / VacuumReachMm(), 1.0 - 1e-6, 1.0 + 1e-6);
        }
    }

    /// <summary>The bundle of a model in gas is not its vacuum bundle.</summary>
    /// <remarks>
    /// Some 290 collisions in the flight (the Langevin rate times 2 ms), so an ion that
    /// still holds 5 eV at every drawn point, or that reached the vacuum distance, was not
    /// flown through the gas. Half the vacuum reach is far outside what a thermalizing ion
    /// covers and far inside what a vacuum one does.
    /// </remarks>
    [Fact]
    public void AGasModelsBundleIsNotItsVacuumBundle()
    {
        var outcome = ViewportCommand.Execute(Model(gas: true));

        Assert.Equal(Ions, outcome.Trajectories.Count);

        foreach (var path in outcome.Trajectories)
        {
            output.WriteLine(
                $"ends at x = {path.PointsMm[^1][0]:F1} mm with {path.EnergyEv[^1]:F4} eV, "
                + $"{path.PointsMm.Count} points");

            Assert.True(path.PointsMm[^1][0] < 0.5 * VacuumReachMm());
            Assert.True(path.EnergyEv[^1] < 1.0);
        }

        // One stream per member. The cloud differs only across the beam, and a uniform gas
        // does not know where an ion is, so members sharing a stream would have the same
        // collisions at the same instants and end at the same x to the last bit.
        Assert.Equal(Ions, outcome.Trajectories.Select(path => path.PointsMm[^1][0]).Distinct().Count());
    }

    /// <summary>Each drawn ion ends exactly where <c>einzel run</c>'s ion of that index ends.</summary>
    /// <remarks>
    /// <para>
    /// The same gas and the same stream per member, so the same flight: not close, equal.
    /// A picture that seeded its members differently from the run would pass the test above
    /// and fail this one.
    /// </para>
    /// <para>
    /// Run twice: field-free, where the analytic drift forces a sample at every collision
    /// and at the end, and in a weak uniform field, where neither is forced and an ion that
    /// runs out of time ends between two regular samples. A funnel, a trap or a guide in
    /// gas is the second kind.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(0.0)]
    [InlineData(10.0)]
    public void EachDrawnIonEndsWhereTheRunsIonOfThatIndexEnds(double uniformVm)
    {
        var path = Model(gas: true, uniformVm: uniformVm);

        var drawn = ViewportCommand.Execute(path).Trajectories;
        var flown = FiguresOfMerit.FlyCloud(Compile(path)).Events;

        Assert.Equal(Ions, flown.Count);
        Assert.Equal(Ions, drawn.Count);

        for (var index = 0; index < Ions; index++)
        {
            var end = flown[index].Position;
            var last = drawn[index].PointsMm[^1];

            Assert.Equal(end.X * 1e3, last[0]);
            Assert.Equal(end.Y * 1e3, last[1]);
            Assert.Equal(end.Z * 1e3, last[2]);
        }
    }

    /// <summary>
    /// The section and the animation draw the run's ion: its end is the end <c>einzel run</c>
    /// reports, and not the vacuum one.
    /// </summary>
    /// <remarks>
    /// Both renderers fly their single ion as member zero of the declared packet, which is
    /// the ion <c>einzel run</c> flies for a model with no cloud. The page holds the path
    /// only as decimated page coordinates, so the flights are asked for directly. Without
    /// the gas each would fly the vacuum line the control flies; nothing else in the
    /// suite would notice, because a figure of a vacuum ray is a perfectly good figure.
    /// </remarks>
    [Theory]
    [InlineData(0.0)]
    [InlineData(10.0)]
    public void ASectionAndAnAnimationDrawTheRunsIon(double uniformVm)
    {
        var model = Compile(Model(gas: true, cloud: false, uniformVm: uniformVm));
        var vacuum = Compile(Model(gas: false, cloud: false, uniformVm: uniformVm));

        var end = Assert.Single(FiguresOfMerit.FlyCloud(model).Events).Position;

        var field = Einzel.Fields.FieldAssembly.Build(model);
        var gas = DeclaredFlight.GasFor(model);

        var section = Einzel.Render.SectionRenderer.FlyForDrawing(model, new Einzel.Render.RenderSpec(), field, gas)!.Samples;
        var animation = Einzel.Render.AnimationRenderer.Fly(model, field, 24, gas).Samples;

        Assert.Equal(end, section[^1].Position);
        Assert.Equal(end, animation[^1].Position);

        var straight = Einzel.Render.SectionRenderer.FlyForDrawing(
            vacuum, new Einzel.Render.RenderSpec(), Einzel.Fields.FieldAssembly.Build(vacuum), DeclaredFlight.GasFor(vacuum))!.Samples;

        output.WriteLine($"gas ends at x = {end.X * 1e3:F3} mm, vacuum at {straight[^1].Position.X * 1e3:F3} mm");

        Assert.NotEqual(end.X, straight[^1].Position.X);
    }

    /// <summary>A drawn path in gas keeps its end however many collisions it records.</summary>
    /// <remarks>
    /// Every collision forces a sample, so a recorder sized for a smooth path fills up part
    /// way through a collisional one and drops the tail - a path that stops short of where
    /// the ion went. Asked for far fewer samples than there are collisions, the path must
    /// still end where the run's ion ends, and must not carry more points than a path is
    /// allowed.
    /// </remarks>
    [Fact]
    public void ADrawnPathInGasKeepsItsEndWhenAskedForFewSamples()
    {
        var path = Model(gas: true);

        const int samples = 16;

        var drawn = ViewportCommand.Execute(path, samplesPerPath: samples).Trajectories;
        var flown = FiguresOfMerit.FlyCloud(Compile(path)).Events;

        for (var index = 0; index < Ions; index++)
        {
            Assert.Equal(flown[index].Position.X * 1e3, drawn[index].PointsMm[^1][0]);
            Assert.InRange(drawn[index].PointsMm.Count, 2, ViewportCommand.PointsPerSample * samples);
        }

        // Some 290 collisions a path against 96 points it may carry, so every path was
        // thinned, and the picture says so (GRD-12).
        var thinned = Assert.Single(
            ViewportCommand.Execute(path, samplesPerPath: samples).Warnings,
            w => w.Code == "render.path-thinned");

        Assert.StartsWith($"{Ions} of {Ions} drawn paths", thinned.Message, StringComparison.Ordinal);
    }

    /// <summary>A picture and a preview carry REG-2's verdict on the flight they show.</summary>
    /// <remarks>
    /// At 0.1 mbar trajectory integration is above its validity, which is a threshold
    /// (1e-2 mbar) and not a number this engine computed, and <c>einzel run</c> says so on
    /// every flight time. The bundle and the preview are the same flight. At the corpus's
    /// own 0.01 mbar, not above the threshold, neither may say it - the control.
    /// </remarks>
    [Fact]
    public void APictureAndAPreviewCarryTheRegimeVerdictTheRunCarries()
    {
        const string code = "regime.trajectory-above-validity";

        var above = Model(gas: true, cloud: false, pressureMbar: 0.1);
        var at = Model(gas: true, cloud: false);

        Assert.Contains(ViewportCommand.Execute(above).Warnings, w => w.Code == code);
        Assert.Contains(PreviewCommand.Execute(above).FlightTime.Warnings, w => w.Code == code);

        Assert.DoesNotContain(ViewportCommand.Execute(at).Warnings, w => w.Code == code);
        Assert.DoesNotContain(PreviewCommand.Execute(at).FlightTime.Warnings, w => w.Code == code);
    }

    /// <summary>A picture of a pushed packet says its members were flown alone.</summary>
    /// <remarks>
    /// <c>einzel run</c> flies a space-charge model's members together; the viewport flies
    /// each one alone, so here - and only here - a drawn ion does not end where the run's
    /// ion of that index ends, and the picture must say so. The same model without space
    /// charge is the control.
    /// </remarks>
    [Fact]
    public void APictureOfAPushedPacketSaysItsMembersWereFlownAlone()
    {
        const string code = "render.no-space-charge";

        Assert.Contains(
            ViewportCommand.Execute(Model(gas: false, spaceCharge: true)).Warnings, w => w.Code == code);
        Assert.DoesNotContain(
            ViewportCommand.Execute(Model(gas: false)).Warnings, w => w.Code == code);
    }

    /// <summary>A preview of a model in gas flies the gas.</summary>
    /// <remarks>
    /// With the detector a meter off, the vacuum ion arrives after <c>L / v</c>, which is
    /// arithmetic. The same ion in gas has some 290 collisions in its 2 ms (the Langevin
    /// rate for m/z 500 in nitrogen at 0.01 mbar and 300 K is 1.45e5 per second) and
    /// thermalizes a fifth of the way there, so a preview that reports an arrival flew a
    /// vacuum.
    /// </remarks>
    [Fact]
    public void APreviewOfAModelInGasFliesTheGas()
    {
        var vacuum = PreviewCommand.Execute(Model(gas: false, cloud: false));
        var gas = PreviewCommand.Execute(Model(gas: true, cloud: false));

        output.WriteLine($"vacuum {vacuum.Outcome} at {vacuum.FlightTime.Value} us, gas {gas.Outcome}");

        var expectedUs = 1000.0 / (VacuumReachMm() / 2.0e-3) * 1e6;

        Assert.Equal("StopConditionMet", vacuum.Outcome);
        Assert.InRange(vacuum.FlightTime.Value / expectedUs, 1.0 - 1e-6, 1.0 + 1e-6);

        Assert.Equal("MaximumFlightTimeReached", gas.Outcome);
    }

    /// <summary>
    /// The regime is judged at the fastest generator whichever is declared first: the slow one
    /// first made collisions a cycle too many, and the fast one's were never counted.
    /// </summary>
    [Fact]
    public void EveryGeneratorIsAskedForItsFrequency()
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, "two-generators.json");

        Assert.Equal(0, Program.Main(["new", path, "--from-template", "linear-ion-trap"]));

        double Highest(bool reversed)
        {
            var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            var solve = document["fields"]![0]!["solve"]!;
            var drives = solve["drives"]!.AsArray().Select(d => d!.DeepClone());

            solve["drives"] = new System.Text.Json.Nodes.JsonArray([.. reversed ? drives.Reverse() : drives]);

            var compiled = Einzel.Core.Model.ModelValidator.Validate(Einzel.Io.ModelJson.Parse(document.ToJsonString()));

            Assert.True(compiled.IsValid, string.Join("; ", compiled.Errors.Select(e => e.Constraint)));

            return RunCommand.DriveFrequency(compiled.Model!);
        }

        Assert.True(Highest(reversed: false) > 0.0);
        Assert.Equal(Highest(reversed: false), Highest(reversed: true));
    }

    /// <summary>
    /// A generator that is declared and switched off sets no cycle to count collisions against. The
    /// guide's fast one is at 0 V until it is asked for, and the wave's own is six times slower.
    /// Switched on in one phase only, or at the end of a ramp only, it counts.
    /// </summary>
    [Fact]
    public void AnIdleGeneratorIsNotAskedForItsFrequency()
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, "idle-generator.json");

        Assert.Equal(0, Program.Main(["new", path, "--from-template", "traveling-wave-guide"]));

        double Highest(double confineVolts, string? stages = null)
        {
            var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;

            document["parameters"]!["confineAmplitude"]!["value"] = confineVolts;

            if (stages is not null)
            {
                document["fields"]![0]!["solve"]!["stages"] = System.Text.Json.Nodes.JsonNode.Parse(stages);
            }

            var compiled = Einzel.Core.Model.ModelValidator.Validate(Einzel.Io.ModelJson.Parse(document.ToJsonString()));

            Assert.True(compiled.IsValid, string.Join("; ", compiled.Errors.Select(e => e.Constraint)));

            return RunCommand.DriveFrequency(compiled.Model!);
        }

        const string On = "{ \"confineAmplitude\": { \"value\": 40.0, \"unit\": \"V\" } }";
        const string Hold = "{ \"name\": \"hold\", \"duration\": { \"value\": 5, \"unit\": \"us\" } }";

        string Then(string how) =>
            $"[ {Hold}, {{ \"name\": \"confine\", \"duration\": {{ \"value\": 5, \"unit\": \"us\" }}, \"{how}\": {On} }} ]";

        Assert.Equal(0.5e6, Highest(0.0), 1.0);
        Assert.Equal(3.0e6, Highest(40.0), 1.0);
        Assert.Equal(0.5e6, Highest(0.0, $"[ {Hold} ]"), 1.0);
        Assert.Equal(3.0e6, Highest(0.0, Then("set")), 1.0);
        Assert.Equal(3.0e6, Highest(0.0, Then("ramp")), 1.0);
    }
}
