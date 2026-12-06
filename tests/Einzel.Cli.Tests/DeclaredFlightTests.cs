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
/// the corpus thermalisation example cut to a few ions: field-free, 5 eV, m/z 500, 2 ms in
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

    /// <summary>The thermalisation example, with fewer ions and optionally no gas.</summary>
    private string Model(bool gas, bool cloud = true)
    {
        Directory.CreateDirectory(_root);

        var document = JsonNode.Parse(ExampleModels.Read("thermalisation"))!.AsObject();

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

        var path = Path.Combine(_root, $"{(gas ? "gas" : "vacuum")}-{(cloud ? "cloud" : "ion")}.json");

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
    /// The same gas and the same stream per member, so the same flight: not close, equal.
    /// A picture that seeded its members differently from the run would pass the test above
    /// and fail this one.
    /// </remarks>
    [Fact]
    public void EachDrawnIonEndsWhereTheRunsIonOfThatIndexEnds()
    {
        var path = Model(gas: true);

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
            Assert.InRange(drawn[index].PointsMm.Count, 2, 4 * samples);
        }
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
}
