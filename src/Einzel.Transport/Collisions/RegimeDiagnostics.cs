using Einzel.Core.Geometry;
using Einzel.Core.Results;

namespace Einzel.Transport.Collisions;

/// <summary>
/// The dimensionless numbers that say whether the chosen description applies.
/// </summary>
/// <param name="PressureMbar">Gas pressure, in millibar.</param>
/// <param name="MeanFreePathM">How far the ion goes between collisions, in meters.</param>
/// <param name="GasMeanFreePathM">How far a molecule of the gas goes before it meets another, in meters.</param>
/// <param name="ApertureM">How wide the space the gas is in is, in meters.</param>
/// <param name="Knudsen">The gas's own free path over that width: below 1 it flows as a fluid.</param>
/// <param name="CollisionsPerFlight">Expected collisions over the whole flight.</param>
/// <param name="CollisionsPerRfCycle">Expected collisions per drive cycle, or NaN when undriven.</param>
public readonly record struct RegimeNumbers(
    double PressureMbar,
    double MeanFreePathM,
    double GasMeanFreePathM,
    double ApertureM,
    double Knudsen,
    double CollisionsPerFlight,
    double CollisionsPerRfCycle)
{
    /// <summary>Whether the flight counted over is the longest the model allows, because how long the ion's was is not known.</summary>
    public bool FlightIsTheLongest { get; init; }
}

/// <summary>
/// Computes regime validity, and refuses to let a run look valid outside it.
/// </summary>
/// <remarks>
/// <para>
/// REG-2: the engine computes the governing dimensionless numbers along every path
/// and raises a <em>non-suppressible</em> warning when the selected mode is outside
/// validity. The point is that this is engine behavior rather than documentation -
/// an agent producing fifty transmission numbers in an afternoon, three of them
/// computed outside the validity of the model used, is the defining risk of the
/// whole thesis.
/// </para>
/// <para>
/// The boundaries come from spec figure 4, whose caption is the argument: above
/// about 10^-2 mbar the collision frequency vastly exceeds the RF frequency and
/// residence times are of order a millisecond, so integrating collision by
/// collision is not merely slow, it is the wrong description. Below about 10^-5
/// mbar an ion may not collide at all and every nanosecond matters. Between them
/// is the band the figure marks dangerous: both descriptions run, neither is
/// obviously right, and the engine must run both and report the disagreement
/// rather than silently choosing.
/// </para>
/// </remarks>
public static class RegimeDiagnostics
{
    /// <summary>Above this, trajectory integration is the wrong description entirely.</summary>
    public const double DiffusiveMbar = 1e-2;

    /// <summary>Above this, both descriptions run and neither is obviously right.</summary>
    public const double OverlapMbar = 1e-3;

    /// <summary>Above this, polarization capture dominates hard-sphere scattering.</summary>
    public const double LangevinMbar = 1e-5;

    /// <summary>Computes the numbers for one flight.</summary>
    /// <param name="gas">The gas.</param>
    /// <param name="species">The ion.</param>
    /// <param name="speedSi">A representative ion speed through the gas, in meters per second; see <see cref="BackgroundGas.SpeedThroughSi"/>.</param>
    /// <param name="flightSeconds">The flight duration, in seconds.</param>
    /// <param name="apertureM">
    /// How wide the space the gas is in is, in meters: what its own free path is compared with. Not the
    /// tightest opening. A gas is a fluid in a wide space at a pressure where it is not one in a slot, so
    /// the slot would pass what the space does not.
    /// </param>
    /// <param name="driveHz">The drive frequency, or zero when undriven.</param>
    /// <returns>The numbers.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gas"/> is null.</exception>
    public static RegimeNumbers Measure(
        BackgroundGas gas,
        IonSpecies species,
        double speedSi,
        double flightSeconds,
        double apertureM,
        double driveHz = 0.0)
    {
        ArgumentNullException.ThrowIfNull(gas);

        // Where the gas is thickest, when it varies. Every number below is a
        // statement about whether the description holds, and a description that
        // fails anywhere in the instrument has failed - so the honest reading is the
        // shortest mean free path, the smallest Knudsen number and the most
        // collisions, not the ones at a declared pressure the ion may never see. A
        // funnel whose entrance is at 10 mbar and whose exit is at 0.1 mbar is in two
        // different regimes, and reporting the declared value would report a regime
        // it is in nowhere.
        return At(gas, gas.HighestNumberDensitySi, species, speedSi, flightSeconds, apertureM, driveHz);
    }

    /// <summary>The same numbers, at one point on the path rather than at the worst.</summary>
    /// <param name="gas">The gas.</param>
    /// <param name="species">The ion.</param>
    /// <param name="speedSi">Its speed there through the gas, in meters per second; see <see cref="BackgroundGas.SpeedThroughSi"/>.</param>
    /// <param name="flightSeconds">The flight duration, in seconds.</param>
    /// <param name="apertureM">The length the Knudsen number is taken against, in meters.</param>
    /// <param name="driveHz">The drive frequency, or zero when undriven.</param>
    /// <param name="point">Where on the path, in meters.</param>
    /// <returns>The numbers there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gas"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>What <see cref="Measure"/> deliberately collapses, this deliberately does not.</b>
    /// Reporting the worst point anywhere is the right answer for a warning - a description
    /// that fails somewhere has failed - and it is the wrong answer for a person asking
    /// where to change the instrument. §16's regime inspector wants the numbers <em>along a
    /// path</em>, so that "outside validity" becomes "outside validity between 12 and 31
    /// millimeters, at the funnel entrance", which is a thing to fix rather than a verdict.
    /// </para>
    /// <para>
    /// A uniform gas gives the same numbers at every point, and the same ones
    /// <see cref="Measure"/> gives - asserted rather than assumed, because the two would
    /// otherwise be free to drift apart.
    /// </para>
    /// </remarks>
    public static RegimeNumbers MeasureAt(
        BackgroundGas gas,
        IonSpecies species,
        double speedSi,
        double flightSeconds,
        double apertureM,
        double driveHz,
        in Vec3 point)
    {
        ArgumentNullException.ThrowIfNull(gas);

        return At(
            gas, gas.NumberDensityAt(in point), species, speedSi, flightSeconds, apertureM, driveHz);
    }

    /// <summary>The reduced field, in townsend, at a point.</summary>
    /// <param name="gas">The gas.</param>
    /// <param name="fieldSi">Field magnitude there, in volts per meter.</param>
    /// <param name="point">Where, in meters.</param>
    /// <returns>E/N in townsend, or infinity where there is no gas.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gas"/> is null.</exception>
    /// <remarks>
    /// <b>The number that decides whether a low-field mobility applies at all</b>, and the
    /// one this project has already been caught by: 40 V/m at 1e-2 mbar is 166 townsend,
    /// deep into field heating, where the low-field value overstates the drift by 1.4
    /// times. It is local by nature - it is a field over a density and both vary - so a
    /// single figure for a run says less than it appears to.
    /// </remarks>
    public static double ReducedFieldTd(BackgroundGas gas, double fieldSi, in Vec3 point)
    {
        ArgumentNullException.ThrowIfNull(gas);

        var density = gas.NumberDensityAt(in point);

        return density > 0.0
            ? fieldSi / density / Diffusion.Mobility.Townsend
            : double.PositiveInfinity;
    }

    /// <summary>The numbers, at a stated number density.</summary>
    /// <remarks>
    /// The density is substituted only when a field exists, so a uniform gas is the same
    /// object and every existing number is bit-identical. Reconstructing a pressure from a
    /// density and back would not round-trip exactly.
    /// </remarks>
    private static RegimeNumbers At(
        BackgroundGas gas,
        double numberDensitySi,
        IonSpecies species,
        double speedSi,
        double flightSeconds,
        double apertureM,
        double driveHz)
    {
        var here = gas.Density is null
            ? gas
            : gas with
            {
                PressureSi = numberDensitySi * BackgroundGas.BoltzmannSi * gas.TemperatureK,
                Density = null,
            };

        var rate = here.CollisionRateSi(species.MassSi, species.ChargeSi, speedSi);
        var path = here.MeanFreePathSi(species.MassSi, species.ChargeSi, speedSi);

        // The molecules' and not the ion's: it is the gas that is asked whether it is a fluid.
        var own = here.IsPresent ? GasViscosity.MeanFreePathSi(here.MassSi, here.TemperatureK, here.PressureSi) : double.PositiveInfinity;

        return new RegimeNumbers(
            PressureMbar: here.PressureSi / 1e2,
            MeanFreePathM: path,
            GasMeanFreePathM: own,
            ApertureM: apertureM,
            Knudsen: apertureM > 0.0 ? own / apertureM : double.PositiveInfinity,
            CollisionsPerFlight: rate * flightSeconds,
            CollisionsPerRfCycle: driveHz > 0.0 ? rate / driveHz : double.NaN);
    }

    /// <summary>
    /// Warnings a trajectory-integrated run in this gas must carry.
    /// </summary>
    /// <param name="gas">The gas.</param>
    /// <param name="numbers">The measured regime numbers.</param>
    /// <returns>The warnings, in descending severity.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gas"/> is null.</exception>
    /// <remarks>
    /// Every one of these is a validity violation or a qualification, never an
    /// advisory, because GRD-3 makes only advisories suppressible and none of these
    /// is advice.
    /// </remarks>
    public static IReadOnlyList<ValidityWarning> ForTrajectoryMode(
        BackgroundGas gas, RegimeNumbers numbers)
    {
        ArgumentNullException.ThrowIfNull(gas);

        var warnings = new List<ValidityWarning>();

        if (!gas.IsPresent)
        {
            return warnings;
        }

        if (numbers.PressureMbar > DiffusiveMbar)
        {
            warnings.Add(new ValidityWarning(
                "regime.trajectory-above-validity",
                $"at {numbers.PressureMbar:G3} mbar an ion makes about "
                + $"{numbers.CollisionsPerFlight:G3} collisions over {(numbers.FlightIsTheLongest ? "the longest flight allowed" : "this flight")}, and above "
                + $"{DiffusiveMbar:G1} mbar trajectory integration is not the description of this "
                + "physics - a diffusive region has no trajectories, it has a density field. "
                + "Statistical diffusion (\"mode\": \"diffusion\") is the mode for this pressure, "
                + "so this result is outside the validity of the mode that computed it; run the "
                + "model diffusively, or compare the two with 'einzel compare'",
                WarningSeverity.ValidityViolation));
        }
        else if (numbers.PressureMbar > OverlapMbar)
        {
            warnings.Add(new ValidityWarning(
                "regime.overlap-band",
                $"{numbers.PressureMbar:G3} mbar is inside the band where both transport "
                + "descriptions run and neither is obviously right. REG-3 makes running both and "
                + "reporting the disagreement a supported operation, and 'einzel compare' does it",
                WarningSeverity.Qualified));
        }

        if (numbers.Knudsen < 1.0 && double.IsFinite(numbers.Knudsen))
        {
            warnings.Add(new ValidityWarning(
                "regime.knudsen-continuum",
                $"a molecule of the gas goes {numbers.GasMeanFreePathM * 1e3:G3} mm before it meets another"
                + (GasViscosity.IsKnown(gas.MassSi) ? string.Empty
                    : " (at the least: the viscosity of this gas is not known here, so the shortest free path of those that are was taken)")
                + $", in a space {numbers.ApertureM * 1e3:G3} mm wide, a Knudsen number of "
                + $"{numbers.Knudsen:G3}. Below 1 the gas flows as a fluid and how it moves matters; "
                + (gas.IsFlowing || gas.IsGraded
                    ? "this run's gas is "
                        + (gas.IsFlowing ? "moving" : "still")
                        + (gas.IsGraded ? " and graded in pressure" : " and uniform in pressure")
                        + ", as declared, and only as good as that declaration"
                    : "this run treats the gas as still and uniform, which is what the model declares"),
                WarningSeverity.Qualified));
        }

        if (double.IsFinite(numbers.CollisionsPerRfCycle) && numbers.CollisionsPerRfCycle > 1.0)
        {
            warnings.Add(new ValidityWarning(
                "regime.collisions-outrun-rf",
                $"about {numbers.CollisionsPerRfCycle:G3} collisions happen per drive cycle, so "
                + "the ion does not complete an oscillation between them and the pseudopotential "
                + "picture the drive is designed around does not apply",
                WarningSeverity.ValidityViolation));
        }

        if (gas.Model == CollisionModel.HardSphere && numbers.PressureMbar > LangevinMbar)
        {
            warnings.Add(new ValidityWarning(
                "regime.model-below-validity",
                $"hard-sphere scattering is declared at {numbers.PressureMbar:G3} mbar, above the "
                + $"{LangevinMbar:G1} mbar where polarization capture takes over. Hard spheres "
                + "will under-damp: a Langevin collision is a capture rather than a glance, and "
                + "at this pressure most of them are",
                WarningSeverity.Qualified));
        }

        if (gas.Model == CollisionModel.Langevin && numbers.PressureMbar < LangevinMbar)
        {
            warnings.Add(new ValidityWarning(
                "regime.model-above-validity",
                $"polarization capture is declared at {numbers.PressureMbar:G3} mbar, below the "
                + $"{LangevinMbar:G1} mbar where residual-gas scattering is the mechanism. "
                + "Langevin capture will over-damp and will not produce the arrival-time pedestal "
                + "that hard-sphere scattering does",
                WarningSeverity.Qualified));
        }

        return warnings;
    }
}
