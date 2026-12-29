namespace Einzel.Transport.Collisions;

/// <summary>How far a gas's own molecules go between meeting one another, from its measured viscosity.</summary>
/// <remarks>
/// <para>
/// <b>Not the ion's free path.</b> An ion of 150 square angstroms meets helium ten times as often as helium meets
/// helium, so a gas whose ions collide on every crossing of a trap may still be one whose molecules cross
/// from wall to wall. Whether a gas flows as a fluid is asked of the molecules.
/// </para>
/// <para>
/// The free path is (viscosity / pressure) sqrt(pi k T / 2 m), which needs no diameter to be assumed. The viscosities, at 25 C and
/// no density, and the powers of temperature they go by are Table 1 of Berg and Moldover, "Recommended Viscosities of
/// 11 Dilute Gases at 25 C", J. Phys. Chem. Ref. Data 41, 043104 (2012), doi 10.1063/1.4765368, whose uncertainty is below
/// 0.04 percent. That is far finer than a threshold of one is.
/// </para>
/// </remarks>
public static class GasViscosity
{
    private const double Dalton = 1.66053906892e-27;
    private const double ReferenceK = 298.15;

    // The molecule's mass in daltons, the viscosity in micropascal seconds, and the power of the temperature.
    private static readonly (double MassDa, double MicroPascalSeconds, double Power)[] Measured =
    [
        (2.0159, 8.8997, 0.69),     // hydrogen
        (4.0026, 19.8253, 0.69),    // helium
        (16.0425, 11.0631, 0.88),   // methane
        (20.1797, 31.7088, 0.68),   // neon
        (28.0134, 17.7494, 0.77),   // nitrogen
        (30.0690, 9.2305, 0.94),    // ethane
        (39.948, 22.5666, 0.85),    // argon
        (44.0956, 8.1399, 0.99),    // propane
        (83.798, 25.3062, 0.92),    // krypton
        (131.293, 23.0183, 0.98),   // xenon
        (146.055, 15.2234, 0.89),   // sulfur hexafluoride
    ];

    /// <summary>Whether the viscosity of a gas is known here.</summary>
    /// <param name="massSi">The mass of one molecule, in kilograms.</param>
    public static bool IsKnown(double massSi) => Find(massSi) >= 0;

    /// <summary>The mean free path of a gas's molecules among themselves, in meters.</summary>
    /// <param name="massSi">The mass of one molecule, in kilograms.</param>
    /// <param name="temperatureK">The temperature, in kelvin.</param>
    /// <param name="pressureSi">The pressure, in pascals.</param>
    /// <returns>The free path, or infinity where there is no gas.</returns>
    /// <remarks>
    /// For a gas not in the table it is the shortest of those that are, so that what is not known makes the check ask for
    /// more care and not for less.
    /// </remarks>
    public static double MeanFreePathSi(double massSi, double temperatureK, double pressureSi)
    {
        if (!(pressureSi > 0.0))
        {
            return double.PositiveInfinity;
        }

        var known = Find(massSi);

        return (known >= 0 ? At(Measured[known]) : Measured.Min(At)) / pressureSi;

        double At((double MassDa, double MicroPascalSeconds, double Power) gas) =>
            gas.MicroPascalSeconds * 1e-6 * Math.Pow(temperatureK / ReferenceK, gas.Power)
            * Math.Sqrt(Math.PI * BackgroundGas.BoltzmannSi * temperatureK / (2.0 * gas.MassDa * Dalton));
    }

    // To 0.02 Da: a mass is written to two places or to six, and carbon monoxide, 0.003 from nitrogen, is as viscous to one percent.
    private static int Find(double massSi) => Array.FindIndex(Measured, g => Math.Abs(g.MassDa - (massSi / Dalton)) < 0.02);
}
