using Einzel.Core.Geometry;
using Einzel.Transport.Collisions;

namespace Einzel.Transport.Tests;

/// <summary>
/// The regime warnings describe this engine as it is: statistical diffusion is built, the two
/// modes can be compared, and the gas is what the model declared.
/// </summary>
/// <remarks>
/// Written when the diffusive mode did not exist and the gas could not move or vary, and never
/// revised: a run above 1e-2 mbar was told the right mode "is not built", and a run through a
/// declared jet was told its gas was "stationary and uniform".
/// </remarks>
public sealed class RegimeWordingTests
{
    private const double Dalton = 1.66053906892e-27;

    private static BackgroundGas Nitrogen(double pressurePa, IGasFlow? flow = null) => new()
    {
        Model = CollisionModel.Langevin,
        PressureSi = pressurePa,
        TemperatureK = 300.0,
        MassSi = 28.0134 * Dalton,
        PolarizabilitySi = 1.74e-30,
        CrossSectionSi = 250e-20,
        Flow = flow,
    };

    private static IReadOnlyList<Core.Results.ValidityWarning> Warn(BackgroundGas gas) =>
        RegimeDiagnostics.ForTrajectoryMode(
            gas,
            RegimeDiagnostics.Measure(gas, IonSpecies.FromMassToCharge(500.0, 1), 1e3, 1e-4, 1e-3));

    [Theory]
    [InlineData(1000.0, "regime.trajectory-above-validity")]
    [InlineData(0.5, "regime.overlap-band")]
    public void TheDiffusiveModeIsNamedAsBuilt(double pressurePa, string code)
    {
        var warning = Assert.Single(Warn(Nitrogen(pressurePa)), w => w.Code == code);

        Assert.DoesNotContain("not built", warning.Message, StringComparison.Ordinal);
        Assert.Contains("einzel compare", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMovingGasIsNotCalledStationary()
    {
        var still = Assert.Single(Warn(Nitrogen(1000.0)), w => w.Code == "regime.knudsen-continuum");
        var moving = Assert.Single(
            Warn(Nitrogen(1000.0, new UniformGasFlow(new Vec3(100.0, 0.0, 0.0)))),
            w => w.Code == "regime.knudsen-continuum");

        Assert.Contains("still and uniform", still.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("still", moving.Message, StringComparison.Ordinal);
        Assert.Contains("moving", moving.Message, StringComparison.Ordinal);
    }
}
