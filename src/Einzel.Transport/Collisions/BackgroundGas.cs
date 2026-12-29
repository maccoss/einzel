using Einzel.Core.Errors;
using Einzel.Core.Geometry;

namespace Einzel.Transport.Collisions;

/// <summary>Which collision description a run uses.</summary>
/// <remarks>
/// The regime map in spec figure 4 is explicit that these are not interchangeable
/// approximations of one another: above about 10^-2 mbar the collision frequency
/// vastly exceeds the RF frequency and integrating collision by collision is not
/// merely slow, it is the wrong description.
/// </remarks>
public enum CollisionModel
{
    /// <summary>No gas. The ion flies in vacuum.</summary>
    None,

    /// <summary>
    /// Hard-sphere elastic scattering off a Maxwellian gas, below about 10^-5 mbar.
    /// </summary>
    /// <remarks>
    /// Residual-gas scattering, and what puts the pedestal under an arrival-time
    /// peak. The cross section is a declared constant, which is what a measured
    /// collision cross section is.
    /// </remarks>
    HardSphere,

    /// <summary>
    /// Polarization-limited (Langevin) capture, between about 10^-5 and 10^-2 mbar.
    /// </summary>
    /// <remarks>
    /// Trap and guide damping, and thermalization. The ion polarizes the neutral
    /// and is drawn into it, and the resulting rate coefficient does not depend on
    /// how fast the ion is going - see <see cref="BackgroundGas.LangevinRateSi"/>.
    /// </remarks>
    Langevin,
}

/// <summary>
/// The neutral gas an ion flies through: what it is, how much of it there is, and
/// how fast it is moving.
/// </summary>
/// <remarks>
/// <para>
/// Two numbers describe the neutral for collision purposes - its mass and its
/// polarizability - plus a cross section where the hard-sphere description is
/// used. Nothing here knows what device the gas is in.
/// </para>
/// <para>
/// The gas is stationary by default, which spec figure 4 marks as adequate below
/// about 10^-2 mbar. A bulk velocity may be declared; a full neutral velocity
/// <em>field</em>, which the figure requires above that, is not modeled.
/// </para>
/// </remarks>
public sealed record BackgroundGas
{
    /// <summary>Boltzmann's constant, J/K.</summary>
    public const double BoltzmannSi = 1.380649e-23;

    /// <summary>Vacuum permittivity, F/m.</summary>
    public const double VacuumPermittivitySi = 8.8541878128e-12;

    /// <summary>No gas at all.</summary>
    public static BackgroundGas Vacuum { get; } = new() { Model = CollisionModel.None };

    /// <summary>Builds the engine gas from a validated model document.</summary>
    /// <param name="gas">The compiled gas.</param>
    /// <returns>The gas, or <see cref="Vacuum"/> when none is declared.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gas"/> is null.</exception>
    /// <exception cref="EinzelException">
    /// The model declares an imported velocity or pressure field, which this overload
    /// cannot read.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Refuses rather than quietly dropping an imported field, and that is the
    /// whole point of the signature.</b> Resolving a declared field needs the model
    /// document's own directory, which this function is not given - so the two
    /// possible behaviors are to refuse, or to hand back a gas that is uniform and
    /// standing still while the document says otherwise. The second is precisely the
    /// defect where <c>driftVelocity</c> was honored by one transport mode and
    /// dropped by the other, and it does not announce itself: the run succeeds and
    /// answers about a different instrument.
    /// </para>
    /// <para>
    /// The alternative design was a guard at every caller. There were four, and each
    /// new importable quantity would have to be added to all of them - which is how
    /// the guard that named only <c>velocityField</c> came to be silent about a
    /// pressure field. Putting it here makes the shortest spelling the safe one, and
    /// leaves <see cref="WithoutImportedFields"/> as the deliberate exception whose
    /// name says what it gives up.
    /// </para>
    /// </remarks>
    public static BackgroundGas FromModel(Core.Model.CompiledGas gas)
    {
        ArgumentNullException.ThrowIfNull(gas);

        if (gas.IsPresent && (gas.HasVelocityField || gas.HasPressureField))
        {
            var which = gas.HasVelocityField && gas.HasPressureField
                ? "a neutral velocity field and a pressure field"
                : gas.HasVelocityField ? "a neutral velocity field" : "a pressure field";

            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = gas.HasVelocityField
                    ? "/transport/gas/velocityField"
                    : "/transport/gas/pressureField",
                Constraint = $"this model declares {which}, and the caller has no model directory "
                    + "to read it from",
                Suggestion = "run it with 'einzel run' or 'einzel compare', which know where the "
                    + "model file is. A study or a figure of merit reaches the transport without a "
                    + "path, and running in a uniform stationary gas instead would silently answer "
                    + "about a different instrument",
            });
        }

        return WithoutImportedFields(gas);
    }

    /// <summary>The declared gas alone, with any imported field left out.</summary>
    /// <param name="gas">The compiled gas.</param>
    /// <returns>The uniform, stationary gas the scalar fields describe.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gas"/> is null.</exception>
    /// <remarks>
    /// For the importer, which fills the fields in immediately afterwards, and for a
    /// caller that has established by other means that there are none. Named for what
    /// it omits rather than for what it does, because the omission is the thing worth
    /// noticing at a call site.
    /// </remarks>
    public static BackgroundGas WithoutImportedFields(Core.Model.CompiledGas gas)
    {
        ArgumentNullException.ThrowIfNull(gas);

        if (!gas.IsPresent)
        {
            return Vacuum;
        }

        return new BackgroundGas
        {
            Model = gas.Model switch
            {
                "hardSphere" => CollisionModel.HardSphere,
                "langevin" => CollisionModel.Langevin,
                _ => CollisionModel.None,
            },
            PressureSi = gas.PressureSi,
            TemperatureK = gas.TemperatureK,
            MassSi = gas.MassSi,
            CrossSectionSi = gas.CrossSectionSi,
            CrossSectionSpeedExponent = gas.CrossSectionSpeedExponent,
            PolarizabilitySi = gas.PolarizabilitySi,
            DriftVelocitySi = gas.DriftVelocitySi,
        };
    }

    /// <summary>Which description to use.</summary>
    public CollisionModel Model { get; init; } = CollisionModel.None;

    /// <summary>Pressure, in pascals.</summary>
    public double PressureSi { get; init; }

    /// <summary>Temperature, in kelvin.</summary>
    public double TemperatureK { get; init; } = 300.0;

    /// <summary>Mass of one neutral, in kilograms.</summary>
    public double MassSi { get; init; }

    /// <summary>Collision cross section, in square meters. Hard sphere only.</summary>
    public double CrossSectionSi { get; init; }

    /// <summary>The power of the relative speed the cross section falls with; zero for a rigid sphere.</summary>
    public double CrossSectionSpeedExponent { get; init; }

    /// <summary>The cross section met at a relative speed, in square meters.</summary>
    /// <param name="ionMassSi">Ion mass, in kilograms.</param>
    /// <param name="relativeSpeedSi">Speed of the ion relative to the neutral, in meters per second.</param>
    /// <returns>The cross section; the declared one at every speed for a rigid sphere.</returns>
    /// <remarks>
    /// The variable hard sphere, sigma(g) = C sigma (g0/g)^p with g0 = sqrt(2kT/mu) and p the exponent.
    /// C = Gamma(3)/Gamma(3 - p/2) makes the average that low-field mobility takes, over
    /// g^5 exp(-g^2/g0^2), come to the declared cross section exactly. So <see cref="LowFieldMobilitySi"/>
    /// needs no change, and what a document declares is what an ion mobility measurement reports.
    /// Scattering stays isotropic and elastic, which is what keeps equipartition exact.
    /// </remarks>
    public double CrossSectionAtSi(double ionMassSi, double relativeSpeedSi)
    {
        if (CrossSectionSpeedExponent == 0.0 || !(relativeSpeedSi > 0.0))
        {
            return CrossSectionSi;
        }

        var scale = Math.Sqrt(2.0 * BoltzmannSi * TemperatureK / ReducedMassSi(ionMassSi));

        return CrossSectionSi * MobilityNormalization(CrossSectionSpeedExponent)
            * Math.Pow(scale / relativeSpeedSi, CrossSectionSpeedExponent);
    }

    /// <summary>Gamma(3)/Gamma(3 - p/2) for p from 0 to 1.</summary>
    /// <remarks>
    /// By Stirling's series at 9 - p/2 and the recurrence back down, whose first omitted term is below 1e-11
    /// there. A closed form rather than a table because the exponent is any number the document gives.
    /// </remarks>
    private static double MobilityNormalization(double exponent)
    {
        var z = 3.0 - (0.5 * exponent);
        var product = 1.0;

        for (; z < 9.0; z += 1.0)
        {
            product *= z;
        }

        var inverse = 1.0 / z;
        var square = inverse * inverse;
        var logGamma = ((z - 0.5) * Math.Log(z)) - z + (0.5 * Math.Log(2.0 * Math.PI))
            + (inverse * ((1.0 / 12.0) - (square * ((1.0 / 360.0) - (square * ((1.0 / 1260.0) - (square / 1680.0)))))));

        return 2.0 * product / Math.Exp(logGamma);
    }

    /// <summary>Polarizability volume, in cubic meters. Langevin only.</summary>
    public double PolarizabilitySi { get; init; }

    /// <summary>Bulk velocity of the neutral gas, in meters per second.</summary>
    /// <remarks>
    /// The uniform case, and what a model document declares. Prefer
    /// <see cref="VelocityAt"/> over reading this directly: a caller that reads the
    /// vector is a caller that will not see a flow field when one exists.
    /// </remarks>
    public Vec3 DriftVelocitySi { get; init; }

    /// <summary>
    /// How the gas is moving, when it is more than one vector (GAS-1).
    /// </summary>
    /// <remarks>
    /// Null means the uniform <see cref="DriftVelocitySi"/> stands, which is what a
    /// declared <c>driftVelocity</c> gives. The property exists so that both
    /// transport modes ask the same object the same question - REG-3 only means
    /// something if the two descriptions are of the same gas.
    /// </remarks>
    public IGasFlow? Flow { get; init; }

    /// <summary>Bulk velocity of the neutral gas at a point, in meters per second.</summary>
    /// <param name="point">Where, in meters.</param>
    /// <returns>The velocity.</returns>
    public Vec3 VelocityAt(in Vec3 point) =>
        Flow is null ? DriftVelocitySi : Flow.VelocityAt(in point);

    /// <summary>Whether the neutral gas is moving anywhere.</summary>
    public bool IsFlowing =>
        Flow is null ? DriftVelocitySi.LengthSquared > 0.0 : Flow.IsMoving;

    /// <summary>The fastest bulk gas speed anywhere, in meters per second.</summary>
    public double FastestBulkSpeedSi =>
        Flow is null ? DriftVelocitySi.Length : Flow.FastestSpeedSi;

    /// <summary>
    /// How much gas there is, when it is more than one number (GAS-1).
    /// </summary>
    /// <remarks>
    /// Null means the uniform <see cref="NumberDensitySi"/> stands, which is what a
    /// declared <c>pressure</c> gives. The last quantity about a gas here that was a
    /// single number for a whole instrument: a differentially pumped stack is not
    /// one pumped volume, and an imported velocity field on its own gave the
    /// neutrals a velocity everywhere and the same number of them everywhere.
    /// </remarks>
    public IGasDensity? Density { get; init; }

    /// <summary>Neutral number density at a point, in reciprocal cubic meters.</summary>
    /// <param name="point">Where, in meters.</param>
    /// <returns>The density.</returns>
    /// <remarks>
    /// Prefer this over <see cref="NumberDensitySi"/> wherever a position is in
    /// hand. A caller that reads the scalar is a caller that will not see a pressure
    /// field when one exists - which is the shape of defect that let
    /// <c>driftVelocity</c> be honored by one transport mode and dropped by the
    /// other.
    /// </remarks>
    public double NumberDensityAt(in Vec3 point) =>
        Density is null ? NumberDensitySi : Density.NumberDensityAt(in point);

    /// <summary>The most gas anywhere, in reciprocal cubic meters.</summary>
    /// <remarks>
    /// What a null-collision bound is taken against, and what a worst-case regime
    /// check reads. A rate bounding the densest region bounds every region.
    /// </remarks>
    public double HighestNumberDensitySi =>
        Density is null ? NumberDensitySi : Density.HighestNumberDensitySi;

    /// <summary>The least gas anywhere, in reciprocal cubic meters.</summary>
    public double LowestNumberDensitySi =>
        Density is null ? NumberDensitySi : Density.LowestNumberDensitySi;

    /// <summary>Whether the density varies from place to place.</summary>
    public bool IsGraded => Density is not null && !Density.IsUniform;

    /// <summary>Whether this gas does anything at all.</summary>
    public bool IsPresent => Model != CollisionModel.None && PressureSi > 0.0;

    /// <summary>Neutral number density, in reciprocal cubic meters.</summary>
    /// <remarks>The ideal gas law: n = P / kT. Nothing here runs near a critical point.</remarks>
    public double NumberDensitySi => PressureSi / (BoltzmannSi * TemperatureK);

    /// <summary>
    /// The most probable speed of a neutral, in meters per second.
    /// </summary>
    /// <remarks>
    /// sqrt(2kT/m), the peak of the Maxwell-Boltzmann speed distribution, and the
    /// scale that says how much of the relative velocity between ion and neutral is
    /// the neutral's own motion rather than the ion's.
    /// </remarks>
    public double ThermalSpeedSi => MassSi > 0.0
        ? Math.Sqrt(2.0 * BoltzmannSi * TemperatureK / MassSi)
        : 0.0;

    /// <summary>The reduced mass of an ion and a neutral, in kilograms.</summary>
    /// <param name="ionMassSi">Ion mass, in kilograms.</param>
    /// <returns>The reduced mass.</returns>
    public double ReducedMassSi(double ionMassSi) =>
        MassSi > 0.0 ? ionMassSi * MassSi / (ionMassSi + MassSi) : ionMassSi;

    /// <summary>
    /// The Langevin rate coefficient for an ion, in cubic meters per second.
    /// </summary>
    /// <param name="ionMassSi">Ion mass, in kilograms.</param>
    /// <param name="chargeSi">Ion charge, in coulombs.</param>
    /// <returns>The rate coefficient.</returns>
    /// <remarks>
    /// <para>
    /// k = q sqrt(pi a / (eps0 mu)), with the polarizability as a volume. The
    /// property that matters computationally is that <em>it does not contain the
    /// speed</em>: the capture cross section goes as 1/v and the rate is the
    /// product, so a Langevin collision is a Poisson process with a constant rate
    /// and the time to the next one is a plain exponential draw. The hard-sphere
    /// rate is not, and needs the null-collision machinery.
    /// </para>
    /// <para>
    /// That is physics rather than convenience: it is why mobility in the
    /// polarization limit is independent of temperature, and it is the reason the
    /// Langevin limit is a useful reference at all.
    /// </para>
    /// </remarks>
    public double LangevinRateSi(double ionMassSi, double chargeSi)
    {
        var reduced = ReducedMassSi(ionMassSi);

        if (reduced <= 0.0 || PolarizabilitySi <= 0.0)
        {
            return 0.0;
        }

        return Math.Abs(chargeSi)
            * Math.Sqrt(Math.PI * PolarizabilitySi / (VacuumPermittivitySi * reduced));
    }

    /// <summary>The cross section an ion at this speed typically meets, in square meters.</summary>
    /// <remarks>
    /// The speed that counts is the one relative to the neutral, which for a slow ion is the
    /// neutral's own: at the root mean square, sqrt(v^2 + 3kT/m). Taken at the ion's speed alone, a
    /// cross section that falls with speed grows without bound as the ion comes to rest, and the
    /// mean free path of an ion launched from rest came out 18 times too short.
    /// </remarks>
    private double TypicalCrossSectionSi(double ionMassSi, double speedSi) => CrossSectionAtSi(
        ionMassSi, Math.Sqrt((speedSi * speedSi) + (1.5 * ThermalSpeedSi * ThermalSpeedSi)));

    /// <summary>How far an ion goes through the gas between one collision and the next, in meters.</summary>
    /// <param name="ionMassSi">Ion mass, in kilograms.</param>
    /// <param name="chargeSi">Ion charge, in coulombs.</param>
    /// <param name="speedSi">Ion speed relative to the bulk gas, in meters per second; see <see cref="SpeedThroughSi"/>.</param>
    /// <returns>The mean free path.</returns>
    /// <remarks>
    /// How fast it goes over <see cref="CollisionRateSi"/>, so the two always agree. For a fast ion in hard spheres that is 1/(n sigma). One
    /// slower than the gas goes much less far, because the gas comes to it: in helium an ion of 500 Da that has cooled goes a tenth of
    /// that. It is never taken slower than the gas would have it, sqrt(v^2 + 8kT/(pi M)), so an ion let go at rest has a path too.
    /// </remarks>
    public double MeanFreePathSi(double ionMassSi, double chargeSi, double speedSi)
    {
        var rate = CollisionRateSi(ionMassSi, chargeSi, speedSi);

        return rate > 0.0
            ? Math.Sqrt((speedSi * speedSi) + (8.0 * BoltzmannSi * TemperatureK / (Math.PI * ionMassSi))) / rate
            : double.PositiveInfinity;
    }

    /// <summary>How fast something goes through the gas where it is: its speed as the gas there sees it.</summary>
    /// <param name="position">Where, in meters.</param>
    /// <param name="velocity">Its velocity, in meters per second.</param>
    /// <returns>The speed, in meters per second.</returns>
    /// <remarks>An ion carried along by a jet meets it at no speed, and one standing in the jet at the jet's.</remarks>
    public double SpeedThroughSi(in Vec3 position, in Vec3 velocity) => (velocity - VelocityAt(in position)).Length;

    /// <summary>
    /// The collision rate for an ion at a given speed, in reciprocal seconds.
    /// </summary>
    /// <param name="ionMassSi">Ion mass, in kilograms.</param>
    /// <param name="chargeSi">Ion charge, in coulombs.</param>
    /// <param name="speedSi">Ion speed relative to the bulk gas, in meters per second.</param>
    /// <returns>The rate.</returns>
    /// <remarks>
    /// The speed is the one between the two of them, sqrt(v^2 + 8kT/(pi m)), which is within 3 percent of its average over the gas. At the
    /// ion's speed alone an ion at rest was never hit, and one cooled to 150 m/s in helium at a tenth of the rate it is.
    /// </remarks>
    public double CollisionRateSi(double ionMassSi, double chargeSi, double speedSi) => Model switch
    {
        CollisionModel.HardSphere => NumberDensitySi * TypicalCrossSectionSi(ionMassSi, speedSi)
            * Math.Sqrt((speedSi * speedSi) + (4.0 / Math.PI * ThermalSpeedSi * ThermalSpeedSi)),
        CollisionModel.Langevin => NumberDensitySi * LangevinRateSi(ionMassSi, chargeSi),
        _ => 0.0,
    };

    /// <summary>
    /// Low-field mobility from Mason-Schamp, in square meters per volt-second.
    /// </summary>
    /// <param name="ionMassSi">Ion mass, in kilograms.</param>
    /// <param name="chargeSi">Ion charge, in coulombs.</param>
    /// <returns>The mobility, or zero when the gas has no cross section.</returns>
    /// <remarks>
    /// <para>
    /// K = (3q / 16N) sqrt(2 pi / (mu k T)) / Omega, the first-order Chapman-Enskog
    /// result. This is <em>not</em> used to move an ion - the event-driven models
    /// derive their own drift by colliding - which is exactly what makes it useful:
    /// it is an independent closed form to check the collision kinematics against,
    /// and a measured drift velocity that disagrees with it means the scattering is
    /// wrong rather than that the estimate is.
    /// </para>
    /// <para>
    /// TRN-1 makes mobility an explicit input with stated field dependence for the
    /// diffusive transport mode. Here it is an output.
    /// </para>
    /// </remarks>
    public double LowFieldMobilitySi(double ionMassSi, double chargeSi)
    {
        var omega = CrossSectionSi;
        var reduced = ReducedMassSi(ionMassSi);

        if (omega <= 0.0 || reduced <= 0.0 || NumberDensitySi <= 0.0)
        {
            return 0.0;
        }

        return 3.0 * Math.Abs(chargeSi) / (16.0 * NumberDensitySi * omega)
            * Math.Sqrt(2.0 * Math.PI / (reduced * BoltzmannSi * TemperatureK));
    }
}
