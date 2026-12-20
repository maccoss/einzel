using System.Numerics;
using Einzel.Core.Geometry;

namespace Einzel.Transport.Interaction;

/// <summary>
/// The mutual Coulomb force in a packet, summed over every pair.
/// </summary>
/// <remarks>
/// <para>
/// SC-1 asks for an approximate space-charge method validated against direct
/// summation on a reference population. This is that direct summation, and it is
/// built first for the reason the requirement implies: an approximation cannot be
/// validated against something that does not exist.
/// </para>
/// <para>
/// It is also useful in its own right. A pulsed extraction packet is thousands of
/// ions, not billions, and at that size the exact sum is affordable — the packet
/// this engine warns about at 1 ppm holds about 5,600 ions. Particle-in-cell
/// exists because a plasma has 10^20 of them; a TOF bunch does not.
/// </para>
/// <para>
/// <b>Macroparticles.</b> Each computed trajectory carries a weight: a packet of
/// 10,000 ions modeled with 500 trajectories gives each of them 20 ions' worth of
/// charge and 20 ions' worth of mass. Charge-to-mass is therefore unchanged, so
/// motion in the applied field is bit-identical to the unweighted case and the
/// only thing the weight touches is the mutual force — which is the property that
/// makes the substitution honest.
/// </para>
/// </remarks>
public sealed class CoulombInteraction : ISelfField
{
    /// <summary>Coulomb's constant, 1/(4 pi eps0), in N m^2 / C^2.</summary>
    public const double CoulombConstantSi = 1.0 / (4.0 * Math.PI * SpaceCharge.PermittivitySi);

    private readonly double _chargePerMacroparticleSi;
    private readonly double _massPerMacroparticleSi;
    private readonly double _softeningSquaredSi;

    // Structure-of-arrays scratch, pooled across calls (CMP-1: the inner loop
    // allocates nothing). Grown on demand and never shrunk, because a packet only
    // ever loses members. Not thread-safe, and does not need to be: Accumulate is
    // called once per integrator stage over the whole packet, not once per member.
    private double[] _x = [];
    private double[] _y = [];
    private double[] _z = [];
    private double[] _ax = [];
    private double[] _ay = [];
    private double[] _az = [];
    private int[] _map = [];

    // A packet of several species: the charge each macroparticle carries, and the charge to
    // mass ratio it answers a field with. Null for a packet of one, whose sum is untouched.
    private readonly double[]? _charges;
    private readonly double[]? _chargeToMass;
    private readonly double[]? _relativeMass;
    private double[] _q = [];

    /// <summary>Builds the interaction for a weighted packet.</summary>
    /// <param name="population">Ions in the physical packet.</param>
    /// <param name="macroparticles">Trajectories actually computed.</param>
    /// <param name="chargeSi">Charge of one real ion, in coulombs.</param>
    /// <param name="massSi">Mass of one real ion, in kilograms.</param>
    /// <param name="softeningLengthSi">
    /// Plummer softening. Two macroparticles at the same point would otherwise
    /// exert an infinite force on each other, which is an artifact of replacing a
    /// smooth cloud by points and not physics.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A non-positive population, macroparticle count, mass, or softening length.
    /// </exception>
    public CoulombInteraction(
        double population, int macroparticles, double chargeSi, double massSi, double softeningLengthSi)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(population);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(macroparticles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(massSi);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(softeningLengthSi);

        Weight = population / macroparticles;

        _chargePerMacroparticleSi = chargeSi * Weight;
        _massPerMacroparticleSi = massSi * Weight;
        _softeningSquaredSi = softeningLengthSi * softeningLengthSi;

        SofteningLengthSi = softeningLengthSi;
    }

    /// <summary>Builds the interaction for a packet of several species.</summary>
    /// <param name="species">The ion each macroparticle stands for, in the packet's order.</param>
    /// <param name="weights">How many real ions of it each macroparticle stands for.</param>
    /// <param name="softeningLengthSi">Plummer softening, as for a packet of one species.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">The lists are empty or not the same length.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A weight is negative, or a mass or the softening is not positive.</exception>
    /// <remarks>
    /// Two macroparticles may stand for different numbers of ions as well as for different
    /// ions: a rare species is followed by as many trajectories as a common one if the model
    /// says so. The force between two of them is the product of the charges they carry, and
    /// each answers it with its own mass, so their accelerations are opposite and unequal. A
    /// weight of zero is a member that the others push and that pushes none of them.
    /// </remarks>
    public CoulombInteraction(IReadOnlyList<IonSpecies> species, IReadOnlyList<double> weights, double softeningLengthSi)
    {
        ArgumentNullException.ThrowIfNull(species);
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(softeningLengthSi);

        if (species.Count == 0 || species.Count != weights.Count)
        {
            throw new ArgumentException(
                $"a packet needs a species and a weight for each macroparticle, and was given {species.Count} and {weights.Count}");
        }

        _charges = new double[species.Count];
        _chargeToMass = new double[species.Count];
        _relativeMass = new double[species.Count];

        var total = 0.0;
        var heaviest = 0.0;

        for (var k = 0; k < species.Count; k++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(weights[k], nameof(weights));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(species[k].MassSi, nameof(species));

            _charges[k] = species[k].ChargeSi * weights[k];
            _chargeToMass[k] = species[k].ChargeSi / species[k].MassSi;
            _relativeMass[k] = species[k].MassSi * weights[k];
            total += weights[k];
            heaviest = Math.Max(heaviest, _relativeMass[k]);
        }

        // Where nothing has a weight there is no force to compare, and nothing to divide by.
        for (var k = 0; k < _relativeMass.Length && heaviest > 0.0; k++)
        {
            _relativeMass[k] /= heaviest;
        }

        // Ions to a trajectory over the packet, as a packet of one species states it.
        Weight = total / species.Count;
        _softeningSquaredSi = softeningLengthSi * softeningLengthSi;
        SofteningLengthSi = softeningLengthSi;
    }

    /// <inheritdoc/>
    public double ForcePerAcceleration(int member) => _relativeMass is null ? 1.0 : _relativeMass[member];

    /// <summary>Which implementation of the pair sum to run.</summary>
    /// <remarks>
    /// CMP-1 requires that the scalar reference implementation is never deleted or
    /// allowed to rot, and a reference nothing can select is one that rots quietly.
    /// This is how a test reaches it: the two paths are compared on the same
    /// configuration rather than the scalar one being kept and never run.
    /// </remarks>
    public enum PairKernel
    {
        /// <summary>Vectorized where the hardware has vectors, scalar where it does not.</summary>
        Automatic,

        /// <summary>The scalar reference implementation, always.</summary>
        Scalar,

        /// <summary>The vectorized implementation, always. Falls back to scalar on hardware without vectors.</summary>
        Vector,
    }

    /// <summary>
    /// Which pair-sum implementation to run. <see cref="PairKernel.Automatic"/> by
    /// default, which is the vectorized one on any machine this is likely to run on.
    /// </summary>
    public PairKernel Kernel { get; init; } = PairKernel.Automatic;

    /// <inheritdoc/>
    public double Weight { get; }

    /// <inheritdoc/>
    /// <remarks>
    /// The reference SC-1 asks an approximate method to be validated against, so it
    /// says so rather than naming an implementation.
    /// </remarks>
    public string Method => "direct";

    /// <summary>The Plummer softening length, in meters.</summary>
    /// <remarks>
    /// Reported rather than hidden, because it is a modeling choice that changes
    /// the answer: the force between two macroparticles closer together than this
    /// is deliberately not the Coulomb force. Below it, a cloud of points is not a
    /// description of a smooth packet at all.
    /// </remarks>
    public double SofteningLengthSi { get; }

    /// <summary>
    /// A softening length from the packet's own size: the mean spacing between
    /// macroparticles.
    /// </summary>
    /// <param name="radiusSi">The packet's effective radius.</param>
    /// <param name="macroparticles">How many trajectories share it.</param>
    /// <returns>A softening length, in meters.</returns>
    /// <remarks>
    /// The scale below which the macroparticle description has nothing to say. A
    /// smaller softening resolves structure that is sampling noise; a larger one
    /// smooths away structure the packet really has.
    /// </remarks>
    public static double SpacingSoftening(double radiusSi, int macroparticles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(macroparticles);

        return radiusSi <= 0.0
            ? double.Epsilon
            : radiusSi / Math.Cbrt(macroparticles);
    }

    /// <summary>
    /// A softening length from the packet's shape: the mean spacing between
    /// macroparticles in a packet whose standard deviations along the three axes are
    /// given, which for an isotropic packet is exactly <see cref="SpacingSoftening(double, int)"/>
    /// of its effective radius and for a long thin one is far smaller.
    /// </summary>
    /// <param name="sigmaX">Standard deviation of position along x, in meters.</param>
    /// <param name="sigmaY">Along y.</param>
    /// <param name="sigmaZ">Along z.</param>
    /// <param name="macroparticles">How many trajectories share the packet.</param>
    /// <returns>A softening length, in meters.</returns>
    /// <remarks>
    /// <para>
    /// The radius rule divides the packet's RMS radius by the cube root of the count, and
    /// the RMS radius of a line is its length: forty macroparticles along ten millimeters
    /// of a linear trap's axis and fifty microns across it were softened at 1.7 mm,
    /// thirty-four times the transverse size, and the force across the packet was switched
    /// off. The spacing of points filling a box is the cube root of its volume over the
    /// count, and the volume goes as the product of the three extents, not the cube of the
    /// largest. Written so that an isotropic packet gives the radius rule's number exactly:
    /// the effective radius of a Gaussian packet is root five times its sigma, so this is
    /// root five times the geometric mean sigma, over the cube root of the count.
    /// </para>
    /// <para>
    /// A vanishing extent is floored at a thousandth of the largest, because a packet
    /// declared with no spread along an axis still has to be softened at something. A
    /// negative one is refused: a standard deviation cannot be negative, and the floor would
    /// otherwise turn a sign error into a small positive spread and an under-softened force
    /// with nothing said.
    /// </para>
    /// </remarks>
    public static double SpacingSoftening(double sigmaX, double sigmaY, double sigmaZ, int macroparticles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(macroparticles);
        ArgumentOutOfRangeException.ThrowIfNegative(sigmaX);
        ArgumentOutOfRangeException.ThrowIfNegative(sigmaY);
        ArgumentOutOfRangeException.ThrowIfNegative(sigmaZ);

        var largest = Math.Max(sigmaX, Math.Max(sigmaY, sigmaZ));
        if (!(largest > 0.0))
        {
            return double.Epsilon;
        }

        var floor = 1e-3 * largest;
        var geometricMean = Math.Cbrt(
            Math.Max(sigmaX, floor) * Math.Max(sigmaY, floor) * Math.Max(sigmaZ, floor));

        return Math.Sqrt(5.0) * geometricMean / Math.Cbrt(macroparticles);
    }

    /// <summary>
    /// Adds the mutual acceleration of every active pair into an accumulator.
    /// </summary>
    /// <param name="positions">Position of each macroparticle.</param>
    /// <param name="active">Which macroparticles are still in the packet.</param>
    /// <param name="accelerations">Accumulator, added to rather than overwritten.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">The arrays are not the same length.</exception>
    /// <remarks>
    /// <para>
    /// Each pair is visited once and the equal and opposite accelerations applied
    /// together, so Newton's third law holds by construction rather than by
    /// cancellation of two separately computed sums. Total momentum is then
    /// conserved to round-off, which is the cheapest exact check there is that the
    /// sum has not been written with a sign or an index wrong.
    /// </para>
    /// <para>
    /// An absorbed macroparticle stops contributing. That is physics, not
    /// bookkeeping: an ion that has struck an electrode has been neutralized and is
    /// no longer part of the packet's charge.
    /// </para>
    /// </remarks>
    public void Accumulate(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
    {
        if (positions.Length != active.Length || positions.Length != accelerations.Length)
        {
            throw new ArgumentException(
                $"positions ({positions.Length}), active ({active.Length}) and accelerations "
                + $"({accelerations.Length}) must be the same length");
        }

        if (_charges is not null && _charges.Length != positions.Length)
        {
            throw new ArgumentException(
                $"this interaction was built for {_charges.Length} macroparticles and was given {positions.Length}");
        }

        // Force between two macroparticles is k q^2 / r^2; dividing by the mass of
        // the one being accelerated gives k q^2 / m per unit inverse-square, and
        // both are the same here because a packet is one species. A packet of several
        // has its own sums below, so that this one stays the sum it was.
        var strength = CoulombConstantSi
            * _chargePerMacroparticleSi * _chargePerMacroparticleSi
            / _massPerMacroparticleSi;

        var vectorized = Kernel switch
        {
            PairKernel.Scalar => false,
            PairKernel.Vector => Vector.IsHardwareAccelerated,
            _ => Vector.IsHardwareAccelerated && positions.Length >= 2 * Vector<double>.Count,
        };

        if (_charges is not null)
        {
            if (vectorized)
            {
                AccumulateSpeciesVector(positions, active, accelerations);
            }
            else
            {
                AccumulateSpeciesScalar(positions, active, accelerations);
            }

            return;
        }

        if (vectorized)
        {
            AccumulateVector(positions, active, accelerations, strength);
            return;
        }

        AccumulateScalar(positions, active, accelerations, strength);
    }

    /// <summary>The scalar reference implementation of the pair sum (CMP-1).</summary>
    /// <remarks>
    /// Kept as written, and kept reachable through <see cref="Kernel"/>: it is what
    /// the vectorized path is checked against, and a reference implementation that
    /// nothing runs is a reference nobody can trust.
    /// </remarks>
    private void AccumulateScalar(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations, double strength)
    {
        for (var i = 0; i < positions.Length; i++)
        {
            if (!active[i])
            {
                continue;
            }

            for (var j = i + 1; j < positions.Length; j++)
            {
                if (!active[j])
                {
                    continue;
                }

                var separation = positions[i] - positions[j];

                var distanceSquared =
                    (separation.X * separation.X)
                    + (separation.Y * separation.Y)
                    + (separation.Z * separation.Z)
                    + _softeningSquaredSi;

                // Plummer: the magnitude is k q^2 / (r^2 + eps^2), and the unit
                // vector costs another power of the softened distance.
                var distance = Math.Sqrt(distanceSquared);
                var scale = strength / (distanceSquared * distance);

                var push = separation * scale;

                accelerations[i] += push;
                accelerations[j] -= push;
            }
        }
    }

    /// <summary>The same sum, over vector lanes of j.</summary>
    /// <remarks>
    /// <para>
    /// Three things make this worth the second implementation. The active members are
    /// <b>compacted first</b>, so the inner loop has no branch in it and the lanes are
    /// always full. The layout is <b>structure-of-arrays</b> in pooled buffers, which
    /// is what CMP-1 asks for and what lets a lane load be a contiguous read. And the
    /// symmetric half of the sum falls out for free: with j across the lanes, the
    /// reaction on each j is a lane of a vector accumulator while the action on i is
    /// one horizontal sum at the end of the row.
    /// </para>
    /// <para>
    /// It does <b>not</b> agree with the scalar path to the last bit and cannot: the
    /// additions happen in a different order, so the two differ by rounding. What is
    /// asserted is agreement to a relative tolerance a few multiples of the machine
    /// epsilon wide, over a packet dense enough for the sum to matter.
    /// </para>
    /// </remarks>
    private void AccumulateVector(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations, double strength)
    {
        var n = positions.Length;

        if (_x.Length < n)
        {
            _x = new double[n];
            _y = new double[n];
            _z = new double[n];
            _ax = new double[n];
            _ay = new double[n];
            _az = new double[n];
            _map = new int[n];
        }

        // Compact the active members. The branch leaves the inner loop entirely, and
        // an inactive member contributes nothing to anybody by definition.
        var m = 0;
        for (var k = 0; k < n; k++)
        {
            if (!active[k])
            {
                continue;
            }

            _map[m] = k;
            _x[m] = positions[k].X;
            _y[m] = positions[k].Y;
            _z[m] = positions[k].Z;
            _ax[m] = 0.0;
            _ay[m] = 0.0;
            _az[m] = 0.0;
            m++;
        }

        var width = Vector<double>.Count;
        var softening = new Vector<double>(_softeningSquaredSi);
        var pull = new Vector<double>(strength);

        for (var i = 0; i < m - 1; i++)
        {
            var xi = new Vector<double>(_x[i]);
            var yi = new Vector<double>(_y[i]);
            var zi = new Vector<double>(_z[i]);

            var sumX = Vector<double>.Zero;
            var sumY = Vector<double>.Zero;
            var sumZ = Vector<double>.Zero;

            var j = i + 1;

            for (; j + width <= m; j += width)
            {
                var dx = xi - new Vector<double>(_x.AsSpan(j, width));
                var dy = yi - new Vector<double>(_y.AsSpan(j, width));
                var dz = zi - new Vector<double>(_z.AsSpan(j, width));

                var squared = (dx * dx) + (dy * dy) + (dz * dz) + softening;
                var scale = pull / (squared * Vector.SquareRoot(squared));

                var pushX = dx * scale;
                var pushY = dy * scale;
                var pushZ = dz * scale;

                sumX += pushX;
                sumY += pushY;
                sumZ += pushZ;

                // The reaction, lane by lane: each j in this block is a distinct
                // member, so this is a plain subtract rather than a scatter.
                (new Vector<double>(_ax.AsSpan(j, width)) - pushX).CopyTo(_ax.AsSpan(j, width));
                (new Vector<double>(_ay.AsSpan(j, width)) - pushY).CopyTo(_ay.AsSpan(j, width));
                (new Vector<double>(_az.AsSpan(j, width)) - pushZ).CopyTo(_az.AsSpan(j, width));
            }

            var rowX = Vector.Sum(sumX);
            var rowY = Vector.Sum(sumY);
            var rowZ = Vector.Sum(sumZ);

            // The tail of the row, where fewer than a full lane's worth remain.
            for (; j < m; j++)
            {
                var dx = _x[i] - _x[j];
                var dy = _y[i] - _y[j];
                var dz = _z[i] - _z[j];

                var squared = (dx * dx) + (dy * dy) + (dz * dz) + _softeningSquaredSi;
                var scale = strength / (squared * Math.Sqrt(squared));

                var pushX = dx * scale;
                var pushY = dy * scale;
                var pushZ = dz * scale;

                rowX += pushX;
                rowY += pushY;
                rowZ += pushZ;

                _ax[j] -= pushX;
                _ay[j] -= pushY;
                _az[j] -= pushZ;
            }

            _ax[i] += rowX;
            _ay[i] += rowY;
            _az[i] += rowZ;
        }

        // Scatter back, adding rather than assigning: the caller's accumulator may
        // already hold a contribution, exactly as the scalar path leaves it.
        for (var k = 0; k < m; k++)
        {
            accelerations[_map[k]] += new Vec3(_ax[k], _ay[k], _az[k]);
        }
    }

    /// <summary>The pair sum for several species, one pair at a time: the reference (CMP-1).</summary>
    /// <remarks>
    /// The field each macroparticle makes goes as the charge it carries; what a member does in
    /// the field of the others goes as its own charge to mass. Each pair is still visited once
    /// and the two halves are the same geometry, so the forces balance by construction.
    /// </remarks>
    private void AccumulateSpeciesScalar(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
    {
        for (var i = 0; i < positions.Length; i++)
        {
            if (!active[i])
            {
                continue;
            }

            for (var j = i + 1; j < positions.Length; j++)
            {
                if (!active[j])
                {
                    continue;
                }

                var separation = positions[i] - positions[j];

                var distanceSquared =
                    (separation.X * separation.X)
                    + (separation.Y * separation.Y)
                    + (separation.Z * separation.Z)
                    + _softeningSquaredSi;

                var scale = CoulombConstantSi / (distanceSquared * Math.Sqrt(distanceSquared));

                accelerations[i] += separation * (scale * _charges![j] * _chargeToMass![i]);
                accelerations[j] -= separation * (scale * _charges[i] * _chargeToMass[j]);
            }
        }
    }

    /// <summary>The same sum, over vector lanes of j.</summary>
    /// <remarks>
    /// Laid out as the sum for one species is. The lanes gather the field at each member, from
    /// the charges of the others; the member's own charge to mass is applied once, at the end.
    /// </remarks>
    private void AccumulateSpeciesVector(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
    {
        var n = positions.Length;

        if (_x.Length < n)
        {
            _x = new double[n];
            _y = new double[n];
            _z = new double[n];
            _ax = new double[n];
            _ay = new double[n];
            _az = new double[n];
            _map = new int[n];
        }

        if (_q.Length < n)
        {
            _q = new double[n];
        }

        var m = 0;
        for (var k = 0; k < n; k++)
        {
            if (!active[k])
            {
                continue;
            }

            _map[m] = k;
            _x[m] = positions[k].X;
            _y[m] = positions[k].Y;
            _z[m] = positions[k].Z;
            _q[m] = _charges![k];
            _ax[m] = 0.0;
            _ay[m] = 0.0;
            _az[m] = 0.0;
            m++;
        }

        var width = Vector<double>.Count;
        var softening = new Vector<double>(_softeningSquaredSi);
        var one = Vector<double>.One;

        for (var i = 0; i < m - 1; i++)
        {
            var xi = new Vector<double>(_x[i]);
            var yi = new Vector<double>(_y[i]);
            var zi = new Vector<double>(_z[i]);
            var qi = new Vector<double>(_q[i]);

            var sumX = Vector<double>.Zero;
            var sumY = Vector<double>.Zero;
            var sumZ = Vector<double>.Zero;

            var j = i + 1;

            for (; j + width <= m; j += width)
            {
                var dx = xi - new Vector<double>(_x.AsSpan(j, width));
                var dy = yi - new Vector<double>(_y.AsSpan(j, width));
                var dz = zi - new Vector<double>(_z.AsSpan(j, width));

                var squared = (dx * dx) + (dy * dy) + (dz * dz) + softening;
                var scale = one / (squared * Vector.SquareRoot(squared));
                var fromJ = scale * new Vector<double>(_q.AsSpan(j, width));
                var fromI = scale * qi;

                sumX += dx * fromJ;
                sumY += dy * fromJ;
                sumZ += dz * fromJ;

                (new Vector<double>(_ax.AsSpan(j, width)) - (dx * fromI)).CopyTo(_ax.AsSpan(j, width));
                (new Vector<double>(_ay.AsSpan(j, width)) - (dy * fromI)).CopyTo(_ay.AsSpan(j, width));
                (new Vector<double>(_az.AsSpan(j, width)) - (dz * fromI)).CopyTo(_az.AsSpan(j, width));
            }

            var rowX = Vector.Sum(sumX);
            var rowY = Vector.Sum(sumY);
            var rowZ = Vector.Sum(sumZ);

            for (; j < m; j++)
            {
                var dx = _x[i] - _x[j];
                var dy = _y[i] - _y[j];
                var dz = _z[i] - _z[j];

                var squared = (dx * dx) + (dy * dy) + (dz * dz) + _softeningSquaredSi;
                var scale = 1.0 / (squared * Math.Sqrt(squared));
                var fromJ = scale * _q[j];
                var fromI = scale * _q[i];

                rowX += dx * fromJ;
                rowY += dy * fromJ;
                rowZ += dz * fromJ;

                _ax[j] -= dx * fromI;
                _ay[j] -= dy * fromI;
                _az[j] -= dz * fromI;
            }

            _ax[i] += rowX;
            _ay[i] += rowY;
            _az[i] += rowZ;
        }

        for (var k = 0; k < m; k++)
        {
            accelerations[_map[k]] += new Vec3(_ax[k], _ay[k], _az[k]) * (CoulombConstantSi * _chargeToMass![_map[k]]);
        }
    }

    /// <summary>
    /// The electrostatic potential at a point, from every active macroparticle.
    /// </summary>
    /// <param name="point">Where to evaluate.</param>
    /// <param name="positions">Position of each macroparticle.</param>
    /// <param name="active">Which macroparticles are still in the packet.</param>
    /// <returns>The potential, in volts.</returns>
    /// <exception cref="ArgumentException">The arrays are not the same length.</exception>
    /// <remarks>
    /// Not needed to advance anything. It exists so the sum can be checked against
    /// the closed form the screening estimate uses — a uniformly charged sphere is
    /// 3Q/(8 pi eps0 R) from center to surface — which is two independent routes to
    /// one number and the kind of check this engine trusts most.
    /// </remarks>
    public double PotentialAt(in Vec3 point, ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active)
    {
        if (positions.Length != active.Length)
        {
            throw new ArgumentException(
                $"positions ({positions.Length}) and active ({active.Length}) must be the same length");
        }

        var total = 0.0;

        for (var k = 0; k < positions.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var separation = point - positions[k];

            var distanceSquared =
                (separation.X * separation.X)
                + (separation.Y * separation.Y)
                + (separation.Z * separation.Z)
                + _softeningSquaredSi;

            total += (_charges is null ? 1.0 : _charges[k]) / Math.Sqrt(distanceSquared);
        }

        return (_charges is null ? CoulombConstantSi * _chargePerMacroparticleSi : CoulombConstantSi) * total;
    }
}
