using Einzel.Transport.Collisions;

using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>Whether the gas flows is asked of its own molecules, and the ion's collisions are counted apart.</summary>
public sealed class GasViscosityTests(ITestOutputHelper output)
{
    private const double Dalton = 1.66053906892e-27;

    private static BackgroundGas Gas(double massDa, double pressurePa) => new()
    {
        Model = CollisionModel.HardSphere,
        PressureSi = pressurePa,
        TemperatureK = 300.0,
        MassSi = massDa * Dalton,
        CrossSectionSi = 150e-20,
    };

    private static RegimeNumbers Numbers(BackgroundGas gas, double speed = 500.0, double wide = 8e-3) =>
        RegimeDiagnostics.Measure(gas, IonSpecies.FromMassToCharge(500.0, 1), speed, 1e-3, wide);

    /// <summary>The free path is the one of rigid spheres of the diameter the viscosity gives.</summary>
    /// <remarks>
    /// The diameters are of another source than the viscosities (arXiv physics/0104062, which quotes 2.18, 3.66 and 4.92 angstroms at room
    /// temperature), and the relation is kT / (sqrt(2) pi d^2 p), which the code has no part in. A diameter two percent off is a path four percent off.
    /// </remarks>
    [Theory]
    [InlineData(4.0026, 2.18)]
    [InlineData(39.948, 3.66)]
    [InlineData(131.293, 4.92)]
    public void TheFreePathIsThatOfSpheresOfThePublishedDiameter(double massDa, double angstrom)
    {
        var d = angstrom * 1e-10;
        var expected = BackgroundGas.BoltzmannSi * 298.15 / (Math.Sqrt(2.0) * Math.PI * d * d * 0.4);
        var path = GasViscosity.MeanFreePathSi(massDa * Dalton, 298.15, 0.4);

        output.WriteLine($"{massDa} Da at 0.004 mbar: {path * 1e3:F2} mm against {expected * 1e3:F2}");
        Assert.Equal(1.0, path / expected, 0.05);
    }

    /// <summary>A hot gas's molecules go further, as its viscosity at 20 and at 100 C says.</summary>
    /// <remarks>
    /// The viscosities, in units of 1e-5 Pa s, are of a table the powers of temperature are not from: engineeringtoolbox.com, "Gases - Dynamic Viscosity".
    /// </remarks>
    [Theory]
    [InlineData(4.0026, 1.96, 2.32)]
    [InlineData(28.0134, 1.76, 2.12)]
    [InlineData(131.293, 2.28, 2.88)]
    public void AHotGasGoesFurther(double massDa, double at20, double at100)
    {
        var expected = at100 / at20 * Math.Sqrt(373.15 / 293.15);
        var ratio = GasViscosity.MeanFreePathSi(massDa * Dalton, 373.15, 1.0) / GasViscosity.MeanFreePathSi(massDa * Dalton, 293.15, 1.0);

        output.WriteLine($"{massDa} Da: {ratio:F4} against {expected:F4}");
        Assert.Equal(1.0, ratio / expected, 0.01);
    }

    [Fact]
    public void AGasThatIsNotKnownIsGivenTheShortestPathOfThoseThatAre()
    {
        var odd = 44.01 * Dalton;
        Assert.False(GasViscosity.IsKnown(odd));

        var path = GasViscosity.MeanFreePathSi(odd, 300.0, 1.0);
        foreach (var known in new[] { 2.0159, 4.0026, 16.0425, 20.1797, 28.0134, 30.069, 39.948, 44.0956, 83.798, 131.293, 146.055 })
        {
            Assert.True(GasViscosity.IsKnown(known * Dalton));
            Assert.True(path <= GasViscosity.MeanFreePathSi(known * Dalton, 300.0, 1.0));
        }

        string Said(double massDa)
        {
            var gas = Gas(massDa, 1000.0);
            return RegimeDiagnostics.ForTrajectoryMode(gas, Numbers(gas)).Single(w => w.Code == "regime.knudsen-continuum").Message;
        }

        Assert.Contains("not known here", Said(44.01), StringComparison.Ordinal);
        Assert.DoesNotContain("not known here", Said(28.0134), StringComparison.Ordinal);
    }

    [Fact]
    public void HeliumInATrapIsNotAFluidThoughItsIonsCollideOftenAcrossIt()
    {
        var gas = Gas(4.0026, 0.4);
        var numbers = Numbers(gas);

        output.WriteLine($"ion {numbers.MeanFreePathM * 1e3:F2} mm, helium {numbers.GasMeanFreePathM * 1e3:F2} mm, Kn {numbers.Knudsen:F2}");
        Assert.True(numbers.MeanFreePathM < 8e-3);
        Assert.InRange(numbers.Knudsen, 5.0, 7.5);
        Assert.DoesNotContain(RegimeDiagnostics.ForTrajectoryMode(gas, numbers), w => w.Code == "regime.knudsen-continuum");

        // Ten times the pressure is a tenth of the path, and does flow.
        var thick = Gas(4.0026, 4.0);
        Assert.Contains(RegimeDiagnostics.ForTrajectoryMode(thick, Numbers(thick)), w => w.Code == "regime.knudsen-continuum");
    }

    [Fact]
    public void TheGasIsTheSameHoweverFastTheIonGoesAndAnIonAtRestIsHit()
    {
        var gas = Gas(4.0026, 0.4);
        var rest = Numbers(gas, 0.0);
        var fast = Numbers(gas, 5000.0);

        Assert.Equal(rest.Knudsen, fast.Knudsen);

        // n sigma times helium's mean speed at 300 K, 1259.7 m/s, for a millisecond.
        var expected = 0.4 / (BackgroundGas.BoltzmannSi * 300.0) * 150e-20 * 1259.7 * 1e-3;
        Assert.Equal(1.0, rest.CollisionsPerFlight / expected, 0.001);
    }
}
