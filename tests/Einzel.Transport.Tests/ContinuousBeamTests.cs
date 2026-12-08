using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Solved;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A continuous beam: ions added to a density at a steady rate while it is stepped.
/// </summary>
/// <remarks>
/// Three things are asked, each with an answer the solver had no part in. What a beam adds is
/// the rate times the time. A drift tube fed at one end and collecting at the other settles to
/// the rate times the transit time, which is a division, and from then on delivers ions as
/// fast as they arrive. And a run with no beam is the run it always was.
/// </remarks>
public sealed class ContinuousBeamTests(ITestOutputHelper output)
{
    private const double Dalton = 1.66053906892e-27;

    private static BackgroundGas Nitrogen(double pressurePa) => new()
    {
        Model = CollisionModel.Langevin,
        PressureSi = pressurePa,
        TemperatureK = 300.0,
        MassSi = 28.0134 * Dalton,
        PolarizabilitySi = 1.74e-30,
        CrossSectionSi = 250e-20,
    };

    /// <summary>Where one ion appears: a single node, holding a population of one.</summary>
    private static DensityField OneIonAt(Grid2D grid, int i, int j)
    {
        var shape = new DensityField(grid);

        shape[i, j] = 1.0 / (grid.SpacingX * grid.SpacingY);

        return shape;
    }

    private static readonly DriftDiffusion.DomainEdges Closed = new(
        Escape.Reflecting, Escape.Reflecting, Escape.Reflecting, Escape.Reflecting);

    [Fact]
    public void ABeamAddsItsRateTimesTheTime()
    {
        // A closed box with nothing in it to begin with: whatever is there at the end is what
        // the beam put there, and that is arithmetic.
        var grid = Grid2D.OverBox(-0.02, -0.01, 0.02, 0.01, 64, 32);
        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);

        var rate = 3.0e9;
        var seconds = 2.0e-4;

        var beam = new DensitySource(OneIonAt(grid, grid.CountX / 2, grid.CountY / 2), rate);

        var result = DriftDiffusion.Run(
            new DensityField(grid), FieldFreeSpace.Instance, gas, mobility, species, seconds, Closed, source: beam);

        output.WriteLine($"injected {result.Injected:R}, held {result.Remaining:R}, expected {rate * seconds:R}");

        Assert.Equal(rate * seconds, result.Injected, rate * seconds * 1e-12);
        Assert.Equal(rate * seconds, result.Remaining, rate * seconds * 1e-9);
        Assert.Equal(0.0, result.Collected);
    }

    [Fact]
    public void AFedDriftTubeSettlesToTheRateTimesTheTransit()
    {
        // Fed at one place and collected at the far end, in a uniform field: an ion takes
        // L / (mu E) to cross, so in the steady state the tube holds the rate times that, and
        // hands ions to the detector as fast as they arrive.
        var grid = Grid2D.OverBox(0.0, -0.01, 0.04, 0.01, 256, 32);
        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);

        var strength = 2000.0;
        var field = UniformField.Create(new Vec3(strength, 0.0, 0.0));
        var drift = mobility.ZeroFieldSi * strength;

        var at = grid.CountX / 8;
        var length = grid.MaxX - grid.X(at);
        var transit = length / drift;

        var rate = 1.0e9;
        var edges = new DriftDiffusion.DomainEdges(
            Escape.Reflecting, Escape.Collecting, Escape.Reflecting, Escape.Reflecting);

        DiffusionResult Fed(double seconds) => DriftDiffusion.Run(
            new DensityField(grid), field, gas, mobility, species, seconds, edges,
            source: new DensitySource(OneIonAt(grid, at, grid.CountY / 2), rate));

        var early = Fed(6.0 * transit);
        var late = Fed(8.0 * transit);

        var delivered = (late.Collected - early.Collected) / (2.0 * transit);

        output.WriteLine($"transit {transit * 1e6:F2} us; held {late.Remaining:G6} against rate x transit {rate * transit:G6}");
        output.WriteLine($"delivered {delivered:G6} ions/s against {rate:G6} arriving");
        output.WriteLine($"ledger: {late.Remaining + late.Collected + late.Lost.Values.Sum():R} of {late.Injected:R} injected");

        // The held population is the transit time's worth, less the half-cell the collecting
        // face sits beyond the last node and the tail diffusion carries back toward the source.
        Assert.InRange(late.Remaining / (rate * transit), 0.97, 1.03);
        Assert.InRange(delivered / rate, 0.999, 1.001);

        // Every ion the beam added is held, collected or lost by name.
        Assert.Equal(late.Injected, late.Remaining + late.Collected + late.Lost.Values.Sum(), late.Injected * 1e-9);
    }

    [Fact]
    public void ARunWithNoBeamIsTheRunItWas()
    {
        // The control: a beam of no ions a second, and no beam at all, against each other
        // node for node. A beam that perturbed the step it was added after would show here.
        var grid = Grid2D.OverBox(-0.02, -0.01, 0.02, 0.01, 64, 32);
        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);
        var field = UniformField.Create(new Vec3(300.0, 0.0, 0.0));

        var start = OneIonAt(grid, grid.CountX / 3, grid.CountY / 2);

        var plain = DriftDiffusion.Run(start, field, gas, mobility, species, 1e-4, Closed);
        var silent = DriftDiffusion.Run(
            start, field, gas, mobility, species, 1e-4, Closed,
            source: new DensitySource(OneIonAt(grid, grid.CountX / 2, grid.CountY / 2), 0.0));

        Assert.Equal(plain.Steps, silent.Steps);
        Assert.Equal(0.0, silent.Injected);

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                Assert.Equal(plain.Density[i, j], silent.Density[i, j]);
            }
        }
    }

    [Fact]
    public void ABeamOnTopOfAPacketIsTheTwoTogether()
    {
        // Linear in the density, so a packet and a beam stepped together are the packet alone
        // plus the beam alone.
        var grid = Grid2D.OverBox(-0.02, -0.01, 0.02, 0.01, 64, 32);
        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);
        var field = UniformField.Create(new Vec3(300.0, 0.0, 0.0));

        var packet = OneIonAt(grid, grid.CountX / 4, grid.CountY / 2);
        DensitySource Beam() => new(OneIonAt(grid, grid.CountX / 2, grid.CountY / 3), 5.0e4);

        var alone = DriftDiffusion.Run(packet, field, gas, mobility, species, 1e-4, Closed);
        var beam = DriftDiffusion.Run(new DensityField(grid), field, gas, mobility, species, 1e-4, Closed, source: Beam());
        var both = DriftDiffusion.Run(packet, field, gas, mobility, species, 1e-4, Closed, source: Beam());

        var worst = 0.0;
        var scale = 0.0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                worst = Math.Max(worst, Math.Abs(both.Density[i, j] - alone.Density[i, j] - beam.Density[i, j]));
                scale = Math.Max(scale, both.Density[i, j]);
            }
        }

        output.WriteLine($"worst difference {worst / scale:E2} of the peak");

        Assert.True(worst <= scale * 1e-12);
    }
}
