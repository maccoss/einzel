using Einzel.Core.Geometry;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A cross section that falls with the speed of the meeting, against closed forms.
/// </summary>
/// <remarks>
/// What is declared has to stay the cross section an ion mobility measurement reports, at any
/// exponent, or a measured number entered into a model would mean something else there.
/// </remarks>
public sealed class CrossSectionSpeedTests(ITestOutputHelper output)
{
    private const double Dalton = 1.66053906892e-27;
    private const double ElementaryCharge = 1.602176634e-19;

    private static BackgroundGas Helium(double pressurePa, double exponent) => new()
    {
        Model = CollisionModel.HardSphere,
        PressureSi = pressurePa,
        TemperatureK = 300.0,
        MassSi = 4.002602 * Dalton,
        CrossSectionSi = 160e-20,
        CrossSectionSpeedExponent = exponent,
    };

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.24)]
    [InlineData(0.5)]
    [InlineData(0.95)]
    public void TheMobilityAverageIsTheDeclaredCrossSection(double exponent)
    {
        // Omega(1,1) by quadrature: the cross section weighted by x^5 exp(-x^2), x = g/sqrt(2kT/mu).
        var gas = Helium(1.0, exponent);
        var ion = 524.3 * Dalton;
        var scale = Math.Sqrt(2.0 * BackgroundGas.BoltzmannSi * gas.TemperatureK / gas.ReducedMassSi(ion));
        double weighted = 0.0, weight = 0.0;
        const int Steps = 20_000;

        for (var i = 0; i < Steps; i++)
        {
            var x = (i + 0.5) * 8.0 / Steps;
            var w = Math.Pow(x, 5) * Math.Exp(-x * x);
            weighted += w * gas.CrossSectionAtSi(ion, x * scale);
            weight += w;
        }

        Assert.Equal(1.0, weighted / weight / gas.CrossSectionSi, 1e-8);
    }

    [Fact]
    public void ItFallsAsTheDeclaredPowerOfTheSpeed()
    {
        var gas = Helium(1.0, 0.24);
        var ion = 524.3 * Dalton;

        Assert.Equal(
            Math.Pow(10.0, -0.24),
            gas.CrossSectionAtSi(ion, 10_000.0) / gas.CrossSectionAtSi(ion, 1_000.0),
            1e-12);

        // Without a power it is the declared number itself, not one that has been through a formula.
        Assert.Equal(160e-20, Helium(1.0, 0.0).CrossSectionAtSi(ion, 10_000.0));
    }

    [Fact]
    public void AFastIonCollidesAtTheFallenRate()
    {
        var gas = Helium(0.05, 0.5);
        var species = IonSpecies.FromMassToCharge(5000.0, 1);
        const double Speed = 12_000.0, Flight = 1e-5;
        const int Ions = 20_000;

        var total = 0;

        for (var i = 0; i < Ions; i++)
        {
            var sampler = new CollisionSampler(gas, species.MassSi, species.ChargeSi, 1000, member: i);

            TrajectoryIntegrator.Integrate(
                new PhaseState(Vec3.Zero, new Vec3(Speed, 0.0, 0.0)), species, FieldFreeSpace.Instance,
                new IntegrationSettings { MaximumFlightTime = Flight, RelativeTolerance = 1e-9 }, collisions: sampler);

            Assert.False(sampler.BoundExceeded);
            total += sampler.Collisions;
        }

        // <g^(1-p)> about a speed far above the gas's own: v^a (1 + a(a+1)/6 <u^2>/v^2), a = 1 - p, <u^2> = 1.5 vm^2.
        const double A = 0.5;
        var ratio = gas.ThermalSpeedSi / Speed;
        var expected = gas.NumberDensitySi * gas.CrossSectionAtSi(species.MassSi, Speed) * Speed
            * (1.0 + (A * (A + 1.0) / 4.0 * ratio * ratio)) * Flight * Ions;
        var rigid = gas.NumberDensitySi * gas.CrossSectionSi * Speed * Flight * Ions;

        output.WriteLine($"{total} collisions, {expected:F0} expected, {rigid:F0} for a rigid sphere");
        Assert.InRange(total, expected - (4.0 * Math.Sqrt(expected)), expected + (4.0 * Math.Sqrt(expected)));
        Assert.True(total < 0.5 * rigid);
    }

    /// <summary>
    /// The mean free path a run reports is of the cross section the ion meets, which at rest is
    /// set by the gas's motion and not by its own, and of how often it is met.
    /// </summary>
    [Theory]
    [InlineData(0.24, 1.0)]
    [InlineData(0.385, 1.0)]
    [InlineData(0.385, 1_000.0)]
    [InlineData(0.385, 12_000.0)]
    public void TheReportedMeanFreePathIsOfTheCrossSectionMet(double exponent, double speed)
    {
        var gas = Helium(0.4, exponent);
        var species = IonSpecies.FromMassToCharge(524.3, 1);

        // The average over collisions, sigma(g) g over the directions and speeds of the neutrals.
        var met = 0.0;
        const int Speeds = 400, Angles = 200;

        for (var i = 0; i < Speeds; i++)
        {
            var x = (i + 0.5) * 5.0 / Speeds;
            var u = x * gas.ThermalSpeedSi;

            for (var j = 0; j < Angles; j++)
            {
                var cosine = -1.0 + ((j + 0.5) * 2.0 / Angles);
                var g = Math.Sqrt((speed * speed) + (u * u) - (2.0 * speed * u * cosine));
                var w = x * x * Math.Exp(-x * x) * g;
                met += w * gas.CrossSectionAtSi(species.MassSi, g);
            }
        }

        // How often, over the gas, and how far the ion goes meanwhile: at its own speed, or at what the gas has it go where it is slower.
        var often = gas.NumberDensitySi * met * (4.0 / Math.Sqrt(Math.PI)) * (5.0 / Speeds) / Angles * 1e-3;
        var expected = Math.Sqrt((speed * speed) + (8.0 * BackgroundGas.BoltzmannSi * gas.TemperatureK / Math.PI / species.MassSi)) * 1e-3 / often;
        var numbers = RegimeDiagnostics.Measure(gas, species, speed, 1e-3, 7.07e-3, 760e3);
        output.WriteLine($"{speed:G3} m/s: {numbers.MeanFreePathM * 1e3:F4} mm against {expected * 1e3:F4}");

        Assert.Equal(1.0, numbers.MeanFreePathM / expected, 0.02);

        // How often is of the speed between the two, so an ion at rest is hit by a gas that is not.
        output.WriteLine($"  {numbers.CollisionsPerFlight:G5} collisions against {often:G5}");
        Assert.Equal(1.0, numbers.CollisionsPerFlight / often, 0.02);
    }

    [Fact]
    public void AnIonStillSettlesAtTheGasTemperature()
    {
        var gas = Helium(20.0, 0.5);
        var species = IonSpecies.FromMassToCharge(100.0, 1);
        const int Ions = 600;
        var energy = 0.0;

        for (var i = 0; i < Ions; i++)
        {
            var sampler = new CollisionSampler(gas, species.MassSi, species.ChargeSi, 7000, member: i);
            var end = TrajectoryIntegrator.Integrate(
                new PhaseState(Vec3.Zero, new Vec3(3000.0, 0.0, 0.0)), species, FieldFreeSpace.Instance,
                new IntegrationSettings { MaximumFlightTime = 3e-4, RelativeTolerance = 1e-8 }, collisions: sampler);
            energy += 0.5 * species.MassSi * end.FinalState.Velocity.LengthSquared;
        }

        var ratio = energy / Ions / (1.5 * BackgroundGas.BoltzmannSi * gas.TemperatureK);
        output.WriteLine($"settled at {ratio:F3} of (3/2)kT");

        // sqrt(2/3) of itself is one ion's spread: 3.3 percent on 600.
        Assert.InRange(ratio, 0.87, 1.13);
    }

    [Fact]
    public void AnIonDriftsAtTheDeclaredCrossSectionsMobility()
    {
        var gas = Helium(100.0, 0.5);
        var species = IonSpecies.FromMassToCharge(100.0, 1);
        var expected = gas.LowFieldMobilitySi(species.MassSi, species.ChargeSi);
        var strength = 3.0e-21 * gas.NumberDensitySi;
        const int Ions = 300;
        const double Flight = 2e-4;
        var drifts = new double[Ions];

        Parallel.For(0, Ions, i =>
        {
            var sampler = new CollisionSampler(gas, species.MassSi, species.ChargeSi, 31_000, member: i);
            drifts[i] = TrajectoryIntegrator.Integrate(
                new PhaseState(Vec3.Zero, Vec3.Zero), species, UniformField.Create(new Vec3(strength, 0.0, 0.0)),
                new IntegrationSettings { MaximumFlightTime = Flight, RelativeTolerance = 1e-6 },
                collisions: sampler).FinalState.Position.X / Flight / strength;
        });

        var mean = drifts.Average();
        var error = Math.Sqrt(drifts.Sum(k => (k - mean) * (k - mean)) / (Ions - 1.0) / Ions);
        output.WriteLine($"{mean / expected:F3} +/- {error / expected:F3} of Mason-Schamp");

        // Taking the cross section as the one met at the thermal speed instead would be 24 percent out.
        Assert.True(error < 0.05 * expected);
        Assert.InRange(mean, expected - (3.0 * error), expected + (3.0 * error));
    }

    /// <summary>
    /// How far an ion goes between collisions is how fast it goes over how often it is hit: 1/(n sigma) where it outruns the gas, and
    /// sqrt(m / M) of that where it goes no faster than the gas has it go.
    /// </summary>
    [Fact]
    public void HowFarIsHowFastOverHowOften()
    {
        var gas = Helium(0.4, 0.0);
        var species = IonSpecies.FromMassToCharge(524.3, 1);
        var straight = 1.0 / (gas.NumberDensitySi * gas.CrossSectionSi);

        Assert.Equal(1.0, gas.MeanFreePathSi(species.MassSi, species.ChargeSi, 100_000.0) / straight, 1e-3);
        Assert.Equal(Math.Sqrt(gas.MassSi / species.MassSi), gas.MeanFreePathSi(species.MassSi, species.ChargeSi, 0.0) / straight, 1e-9);

        // Counted: ions let go at rest and left to the gas, whose path is their speed summed up over their collisions.
        const double Flight = 2e-3;
        double gone = 0.0;
        var hits = 0;

        for (var i = 0; i < 60; i++)
        {
            var sampler = new CollisionSampler(gas, species.MassSi, species.ChargeSi, 5, member: i);
            var velocity = Vec3.Zero;
            sampler.Start(0.0, 0.0);
            var settled = 0;
            var now = 0.0;

            while (sampler.NextEventSeconds < Flight)
            {
                var (from, at) = (Math.Max(now, 0.5 * Flight), sampler.NextEventSeconds);
                gone += at > from ? velocity.Length * (at - from) : 0.0;
                settled = at < 0.5 * Flight ? sampler.Collisions : settled;
                now = at;
                sampler.Collide(at, Vec3.Zero, ref velocity);
            }

            gone += velocity.Length * (Flight - Math.Max(now, 0.5 * Flight));
            hits += sampler.Collisions - settled;
        }

        var said = gas.MeanFreePathSi(species.MassSi, species.ChargeSi, 0.0);
        output.WriteLine($"{gone / hits * 1e3:F4} mm counted over {hits}, {said * 1e3:F4} said, {straight * 1e3:F3} straight");
        Assert.InRange(gone / hits / said, 0.85, 1.15);
    }

    /// <summary>What the gas does to an ion is of their speeds apart: one carried by a jet is at rest in it.</summary>
    [Fact]
    public void AnIonCarriedByAJetIsAtRestInIt()
    {
        var jet = Helium(0.4, 0.0) with { DriftVelocitySi = new Vec3(1000.0, 0.0, 0.0) };

        Assert.Equal(0.0, jet.SpeedThroughSi(Vec3.Zero, new Vec3(1000.0, 0.0, 0.0)));
        Assert.Equal(1000.0, jet.SpeedThroughSi(Vec3.Zero, Vec3.Zero));
        Assert.Equal(2000.0, jet.SpeedThroughSi(Vec3.Zero, new Vec3(-1000.0, 0.0, 0.0)));
    }

    /// <summary>
    /// An ion standing in a jet faster than anything the gas's warmth makes is hit as often as the jet's speed says, and none of it is
    /// lost to a bound set for a gas at rest.
    /// </summary>
    [Fact]
    public void AnIonInAJetIsHitAsOftenAsTheJetIsFast()
    {
        const double Jet = 20_000.0, Flight = 2e-7;
        const int Ions = 20_000;

        var gas = Helium(4.0, 0.0) with { DriftVelocitySi = new Vec3(Jet, 0.0, 0.0) };
        var species = IonSpecies.FromMassToCharge(5000.0, 1);
        var total = 0;

        for (var i = 0; i < Ions; i++)
        {
            var sampler = new CollisionSampler(gas, species.MassSi, species.ChargeSi, 1000, member: i);

            TrajectoryIntegrator.Integrate(
                new PhaseState(Vec3.Zero, Vec3.Zero), species, FieldFreeSpace.Instance,
                new IntegrationSettings { MaximumFlightTime = Flight, RelativeTolerance = 1e-9 }, collisions: sampler);

            Assert.False(sampler.BoundExceeded);
            total += sampler.Collisions;
        }

        var expected = gas.CollisionRateSi(species.MassSi, species.ChargeSi, Jet) * Flight * Ions;
        output.WriteLine($"{total} collisions, {expected:F0} expected");
        Assert.InRange(total, expected - (4.0 * Math.Sqrt(expected)), expected + (4.0 * Math.Sqrt(expected)));
    }
}
