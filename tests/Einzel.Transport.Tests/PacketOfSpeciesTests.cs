using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Magnetic;
using Einzel.Transport.Integration;
using Einzel.Transport.Interaction;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A packet whose members have different masses, charges and weights: each pushed by the
/// others as its own mass answers, against closed forms, and a packet of one species flown
/// exactly as it was when the packet could hold no other.
/// </summary>
public sealed class PacketOfSpeciesTests(ITestOutputHelper output)
{
    private static double Never(in PhaseState state) => 1.0;

    private static Vec3[] Scatter(int count, int seed)
    {
        var random = new Random(seed);
        double Next() => (random.NextDouble() - 0.5) * 1e-4;
        return [.. Enumerable.Range(0, count).Select(_ => new Vec3(Next(), Next(), Next()))];
    }

    private static (IonSpecies[] Species, double[] Weights) Mixed(int count)
    {
        var kinds = new[]
        {
            IonSpecies.FromMassToCharge(100.0, 1), IonSpecies.FromMassToCharge(524.3, 1),
            IonSpecies.FromMassToCharge(300.0, 3), IonSpecies.FromMassToCharge(250.0, -1),
        };

        return (
            [.. Enumerable.Range(0, count).Select(k => kinds[k % kinds.Length])],
            [.. Enumerable.Range(0, count).Select(k => 1.0 + (7.5 * (k % 3)))]);
    }

    /// <summary>
    /// Two different macroparticles released from rest share the energy between them in
    /// inverse proportion to their masses, to the speeds the released potential gives.
    /// </summary>
    [Theory]
    [InlineData(100.0, 1, 1.0, 400.0, 1, 1.0)]
    [InlineData(100.0, 1, 1.0, 400.0, 1, 3.0)]
    [InlineData(225.0, 2, 5.0, 524.3, 1, 0.5)]
    public void TwoMassesFlyApartAsEnergyAndMomentumSay(
        double firstDa, int firstCharge, double firstWeight, double secondDa, int secondCharge, double secondWeight)
    {
        const double Separation = 1e-6;
        const double Softening = 1e-12;

        IonSpecies[] species =
            [IonSpecies.FromMassToCharge(firstDa, firstCharge), IonSpecies.FromMassToCharge(secondDa, secondCharge)];
        double[] weights = [firstWeight, secondWeight];

        var interaction = new CoulombInteraction(species, weights, Softening);

        var result = PacketIntegrator.Fly(
            [
                new PhaseState(new Vec3(-0.5 * Separation, 0.0, 0.0), Vec3.Zero),
                new PhaseState(new Vec3(0.5 * Separation, 0.0, 0.0), Vec3.Zero),
            ],
            species, FieldFreeSpace.Instance, interaction,
            new IntegrationSettings { MaximumFlightTime = 2e-6, RelativeTolerance = 1e-12 }, Never);

        var (a, b) = (result.Members[0].FinalState, result.Members[1].FinalState);
        var (massA, massB) = (species[0].MassSi * firstWeight, species[1].MassSi * secondWeight);
        var (chargeA, chargeB) = (species[0].ChargeSi * firstWeight, species[1].ChargeSi * secondWeight);

        var released = CoulombInteraction.CoulombConstantSi * chargeA * chargeB
            * ((1.0 / Separation) - (1.0 / (b.Position.X - a.Position.X)));
        var kinetic = 0.5 * ((massA * a.Velocity.LengthSquared) + (massB * b.Velocity.LengthSquared));

        output.WriteLine(
            $"speeds {a.Velocity.X:F3} and {b.Velocity.X:F3} m/s, ratio {-a.Velocity.X / b.Velocity.X:R} against {massB / massA:R}; "
            + $"energy {kinetic / released:R}; imbalance {result.MaximumInteractionImbalance:E1}");

        Assert.True(a.Velocity.X < 0.0 && b.Velocity.X > 0.0);
        Assert.Equal(massB / massA, -a.Velocity.X / b.Velocity.X, massB / massA * 1e-10);
        Assert.Equal(released, kinetic, released * 1e-6);
        Assert.True(result.MaximumInteractionImbalance < 1e-12);
    }

    /// <summary>The vectorized sum is the scalar one, and neither changes with who is listed first.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(16)]
    [InlineData(61)]
    public void BothSumsAreTheSameSum(int count)
    {
        var positions = Scatter(count, 11);
        var (species, weights) = Mixed(count);
        var active = Enumerable.Range(0, count).Select(k => k % 5 != 3).ToArray();

        Vec3[] Sum(CoulombInteraction.PairKernel kernel)
        {
            var into = Enumerable.Repeat(new Vec3(1.0, -2.0, 3.0), count).ToArray();
            new CoulombInteraction(species, weights, 1e-6) { Kernel = kernel }.Accumulate(positions, active, into);
            return into;
        }

        var scalar = Sum(CoulombInteraction.PairKernel.Scalar);
        var vector = Sum(CoulombInteraction.PairKernel.Vector);
        var scale = scalar.Max(s => s.Length);

        // Written out from the definition: the field of every other active member, times this
        // one's charge to mass.
        for (var i = 0; i < count; i++)
        {
            var expected = new Vec3(1.0, -2.0, 3.0);

            for (var j = 0; j < count && active[i]; j++)
            {
                if (j != i && active[j])
                {
                    var d = positions[i] - positions[j];
                    var r2 = d.LengthSquared + 1e-12;
                    expected += d * (CoulombInteraction.CoulombConstantSi * species[j].ChargeSi * weights[j]
                        * species[i].ChargeSi / species[i].MassSi / (r2 * Math.Sqrt(r2)));
                }
            }

            Assert.True((scalar[i] - expected).Length <= 1e-13 * scale, $"member {i}, scalar");
            Assert.True((vector[i] - expected).Length <= 1e-13 * scale, $"member {i}, vectorized");
        }
    }

    /// <summary>
    /// A packet of one species handed in member by member is the packet it always was, to the
    /// bit; and the sum for several species, given one, is the sum for one to a rounding.
    /// </summary>
    [Fact]
    public void APacketOfOneSpeciesIsUnchanged()
    {
        var one = IonSpecies.FromMassToCharge(500.0, 1);
        var launch = Scatter(40, 3).Select(p => new PhaseState(p, new Vec3(2000.0, 10.0, -5.0))).ToArray();
        var settings = new IntegrationSettings { MaximumFlightTime = 5e-6, RelativeTolerance = 1e-9 };
        var field = UniformField.Create(new Vec3(1000.0, 200.0, 0.0));

        CoulombInteraction Old() => new(4000.0, launch.Length, one.ChargeSi, one.MassSi, 2e-6);

        var was = PacketIntegrator.Fly(launch, one, field, Old(), settings, Never);
        var listed = PacketIntegrator.Fly(launch, Enumerable.Repeat(one, 40).ToArray(), field, Old(), settings, Never);
        var several = PacketIntegrator.Fly(
            launch, Enumerable.Repeat(one, 40).ToArray(), field,
            new CoulombInteraction(Enumerable.Repeat(one, 40).ToArray(), Enumerable.Repeat(100.0, 40).ToArray(), 2e-6),
            settings, Never);

        Assert.Equal(was.Members, listed.Members);
        Assert.Equal((was.Steps, was.RejectedSteps), (listed.Steps, listed.RejectedSteps));

        var moved = was.Members.Zip(launch, (m, l) => (m.FinalState.Position - l.Position).Length).Max();
        var apart = was.Members.Zip(several.Members, (a, b) => (a.FinalState.Position - b.FinalState.Position).Length).Max();

        output.WriteLine($"moved {moved:E2} m; the two sums end {apart:E2} m apart");
        Assert.True(apart < 1e-11 * moved);
    }

    /// <summary>In a magnetic field each member turns at the rate of its own charge to mass.</summary>
    [Theory]
    [InlineData(PacketParallelism.Serial)]
    [InlineData(PacketParallelism.Parallel)]
    public void EachMassKeepsItsOwnOrbit(PacketParallelism members)
    {
        const double B = 0.5;
        IonSpecies[] species =
        [
            IonSpecies.FromMassToCharge(100.0, 1), IonSpecies.FromMassToCharge(524.3, 1), IonSpecies.FromMassToCharge(40.0, 2),
        ];
        PhaseState[] launch =
        [
            new(new Vec3(0.0, 0.0, 0.0), new Vec3(4000.0, 0.0, 0.0)),
            new(new Vec3(0.2, 0.0, 0.0), new Vec3(0.0, 3000.0, 0.0)),
            new(new Vec3(0.0, 0.3, 0.0), new Vec3(-2000.0, 1000.0, 0.0)),
        ];

        // Three whole turns of the slowest, and no whole number of the others.
        var omegas = species.Select(s => s.ChargeSi * B / s.MassSi).ToArray();
        var seconds = 3.0 * 2.0 * Math.PI / omegas[1];

        PacketResult Fly(double tolerance) => PacketIntegrator.Fly(
            launch, species, MagnetizedField.Around(FieldFreeSpace.Instance, new UniformMagneticField(new Vec3(0.0, 0.0, B))),
            new CoulombInteraction(species, [1e-3, 1e-3, 1e-3], 1e-6),
            new IntegrationSettings { MaximumFlightTime = seconds, RelativeTolerance = tolerance, Members = members }, Never);

        var result = Fly(1e-12);

        // However loose the tolerance, the one that turns fastest is stepped twenty times a turn,
        // and it is not the first of them.
        var loose = Fly(1e-2);
        output.WriteLine($"{loose.Steps} steps for {omegas[2] * seconds / (2 * Math.PI):F2} turns of the fastest");
        Assert.True(loose.Steps >= 20.0 * omegas[2] * seconds / (2.0 * Math.PI));

        for (var k = 0; k < 3; k++)
        {
            var v = launch[k].Velocity;
            var (sin, cos) = Math.SinCos(omegas[k] * seconds);
            var expected = launch[k].Position + new Vec3(
                ((v.X * sin) + (v.Y * (1.0 - cos))) / omegas[k], ((v.X * (cos - 1.0)) + (v.Y * sin)) / omegas[k], 0.0);
            var radius = v.Length / omegas[k];
            var error = (result.Members[k].FinalState.Position - expected).Length / radius;

            output.WriteLine($"member {k}: {omegas[k] * seconds / (2 * Math.PI):F2} turns, off by {error:E1} of its radius");
            Assert.True(error < 1e-8);
        }
    }

    /// <summary>
    /// A packet of one mass driven by a uniform force has a center that moves as if its members
    /// did not push on each other. With two masses it has not: the species' centers are pushed
    /// apart, and only the center of mass of all of it is left alone.
    /// </summary>
    [Fact]
    public void TheMutualForceMovesOneSpeciesAgainstAnotherAndNotTheWhole()
    {
        var light = IonSpecies.FromMassToCharge(500.0, 1);
        var heavy = IonSpecies.FromMassToCharge(550.0, 1);
        var launch = Scatter(60, 5).Select(p => new PhaseState(p, Vec3.Zero)).ToArray();
        var field = UniformField.Create(new Vec3(5000.0, 0.0, 0.0));
        var settings = new IntegrationSettings { MaximumFlightTime = 2e-6, RelativeTolerance = 1e-10 };

        (double Species, double Whole) Shift(IonSpecies second)
        {
            var species = Enumerable.Range(0, 60).Select(k => k % 2 == 0 ? light : second).ToArray();
            var weights = Enumerable.Repeat(1000.0, 60).ToArray();

            var free = PacketIntegrator.Fly(launch, species, field, null, settings, Never).Members;
            var pushed = PacketIntegrator.Fly(
                launch, species, field, new CoulombInteraction(species, weights, 5e-6), settings, Never).Members;

            double Center(IReadOnlyList<PacketMember> members, Func<int, double> weight)
            {
                double sum = 0.0, total = 0.0;
                for (var k = 0; k < 60; k++)
                {
                    sum += weight(k) * members[k].FinalState.Position.X;
                    total += weight(k);
                }

                return sum / total;
            }

            return (
                Center(pushed, k => k % 2 == 0 ? 1 : 0) - Center(free, k => k % 2 == 0 ? 1 : 0)
                    - (Center(pushed, k => k % 2) - Center(free, k => k % 2)),
                Center(pushed, k => species[k].MassSi) - Center(free, k => species[k].MassSi));
        }

        var alike = Shift(light);
        var mixed = Shift(heavy);

        output.WriteLine($"one mass: halves {alike.Species * 1e6:E2} um apart, whole {alike.Whole * 1e6:E2}; "
            + $"two: {mixed.Species * 1e6:E2} um, whole {mixed.Whole * 1e6:E2}");

        // The light ones pull ahead in the field and are pushed on by the heavy ones behind.
        Assert.True(mixed.Species - alike.Species > 1e-7);
        Assert.True(Math.Abs(mixed.Whole) < 1e-13 && Math.Abs(alike.Whole) < 1e-13);
    }

    /// <summary>
    /// A member of no weight is pushed and pushes nothing: the other is left at rest, and it
    /// leaves with the energy of one ion in the other's field. With no weight anywhere nothing
    /// moves, and nothing is not a number.
    /// </summary>
    [Fact]
    public void AMemberOfNoWeightIsPushedAndDoesNotPush()
    {
        var one = IonSpecies.FromMassToCharge(500.0, 1);
        PhaseState[] launch = [new(Vec3.Zero, Vec3.Zero), new(new Vec3(1e-6, 0.0, 0.0), Vec3.Zero)];
        var settings = new IntegrationSettings { MaximumFlightTime = 2e-6, RelativeTolerance = 1e-12 };

        PacketResult Fly(double heavy) => PacketIntegrator.Fly(
            launch, [one, one], FieldFreeSpace.Instance, new CoulombInteraction([one, one], [heavy, 0.0], 1e-12), settings, Never);

        var (pusher, pushed) = (Fly(5.0).Members[0].FinalState, Fly(5.0).Members[1].FinalState);
        var released = CoulombInteraction.CoulombConstantSi * 5.0 * one.ChargeSi * one.ChargeSi
            * ((1.0 / 1e-6) - (1.0 / pushed.Position.X));

        Assert.Equal(Vec3.Zero, pusher.Position);
        Assert.Equal(released, 0.5 * one.MassSi * pushed.Velocity.LengthSquared, released * 1e-6);

        var nothing = Fly(0.0);
        Assert.Equal(launch[1].Position, nothing.Members[1].FinalState.Position);
        Assert.Equal(0.0, nothing.MaximumInteractionImbalance);
        Assert.Equal(0.0, new CoulombInteraction([one, one], [0.0, 0.0], 1e-12).ForcePerAcceleration(1));
    }

    /// <summary>A list that does not say what every member is, is refused.</summary>
    [Fact]
    public void AMemberWithNoSpeciesIsRefused()
    {
        var one = IonSpecies.FromMassToCharge(500.0, 1);
        PhaseState[] launch = [new(Vec3.Zero, Vec3.Zero), new(new Vec3(1e-3, 0.0, 0.0), Vec3.Zero)];

        Assert.Throws<ArgumentException>(() => PacketIntegrator.Fly(
            launch, [one], FieldFreeSpace.Instance, null, new IntegrationSettings { MaximumFlightTime = 1e-6 }, Never));
        Assert.Throws<ArgumentException>(() => new CoulombInteraction([one, one], [1.0], 1e-6));
        Assert.Throws<ArgumentException>(() => new CoulombInteraction([one, one], [1.0, 1.0], 1e-6)
            .Accumulate([Vec3.Zero], [true], new Vec3[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CoulombInteraction([one, one], [1.0, -1.0], 1e-6));
    }
}
