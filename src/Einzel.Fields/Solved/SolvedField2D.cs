using Einzel.Core.Geometry;

namespace Einzel.Fields.Solved;

/// <summary>
/// A solved potential presented as a three-dimensional electrostatic field,
/// invariant along z.
/// </summary>
/// <remarks>
/// <para>
/// SYM-1 in its simplest form: the solver reduced the problem by a dimension and
/// the interpolant reconstructs the full field transparently, so nothing above
/// this needs to know the solve was two-dimensional. For the memo's printed
/// circuit mirror that reduction is exact — stripe electrodes running along the
/// drift direction make the potential genuinely independent of z away from the
/// ends.
/// </para>
/// <para>
/// Outside the grid the field is zero and the potential takes a stated constant.
/// That is a real modelling claim, not a convenience: it says the solve domain
/// was drawn wide enough that the field has decayed at its edge. The box boundary
/// is declared as a discontinuity so the integrator lands on it exactly instead
/// of stepping across it, which is the same treatment the analytic half-space
/// gets and for the same reason.
/// </para>
/// </remarks>
public sealed class SolvedField2D : IElectrostaticField, IConductorBounded
{
    private readonly IFieldInterpolant _interpolant;
    private readonly Grid2D _grid;
    private readonly double _outsidePotential;
    private readonly bool _boundaryIsDiscontinuous;
    private readonly Core.Model.CompiledElectrode[] _conductors;
    private readonly Core.Model.CompiledElectrode[] _grids;
    private readonly IFieldInterpolant? _withinGrids;

    /// <summary>Creates a field from a solved potential.</summary>
    /// <param name="potential">The solved potential, in volts.</param>
    /// <param name="interpolant">
    /// The interpolant. Must be permitted on trajectories unless
    /// <paramref name="allowDiscontinuousDerivatives"/> is set.
    /// </param>
    /// <param name="outsidePotential">Potential outside the grid box, in volts.</param>
    /// <param name="allowDiscontinuousDerivatives">
    /// Escape hatch for the tests that measure what a forbidden interpolant costs.
    /// Never set this in a model run.
    /// </param>
    /// <param name="boundaryIsDiscontinuous">
    /// Whether the field actually jumps at the edge of the solved box. True where
    /// the solve is cut off while the field is still finite — the entrance plane
    /// of a mirror, say. False where the domain was drawn wide enough that the
    /// field has already decayed, so there is nothing to land on.
    /// </param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// The interpolant does not have continuous first derivatives and the escape
    /// hatch was not set (ACC-3).
    /// </exception>
    /// <param name="conductors">
    /// The electrodes, as solid bodies an ion can strike. Omit for a field whose
    /// geometry is not meant to block anything, and every ion passes through.
    /// </param>
    /// <param name="withinGrids">
    /// The interpolant read at a point inside a transparent electrode, or null to read the same one everywhere.
    /// </param>
    public SolvedField2D(
        ScalarField2D potential,
        IFieldInterpolant interpolant,
        double outsidePotential = 0.0,
        bool allowDiscontinuousDerivatives = false,
        bool boundaryIsDiscontinuous = true,
        IReadOnlyList<Core.Model.CompiledElectrode>? conductors = null,
        IFieldInterpolant? withinGrids = null)
    {
        ArgumentNullException.ThrowIfNull(potential);
        ArgumentNullException.ThrowIfNull(interpolant);

        if (!interpolant.PermittedOnTrajectories && !allowDiscontinuousDerivatives)
        {
            throw new ArgumentException(
                "ACC-3: an interpolant without continuous first derivatives may not be used on a "
                + "trajectory path, because the resulting field discontinuity at every cell boundary "
                + "accumulates systematically rather than cancelling",
                nameof(interpolant));
        }

        _interpolant = interpolant;
        _grid = potential.Grid;
        _outsidePotential = outsidePotential;
        _boundaryIsDiscontinuous = boundaryIsDiscontinuous;

        // Edge profiles are excluded: they lie along a domain edge rather than
        // enclosing a body, so there is no interior for an ion to be inside of. And a
        // transparent electrode - an ideal grid - holds its potential and stops nothing.
        _conductors = conductors is null
            ? []
            : [.. conductors.Where(e => e.Shape != Core.Model.ElectrodeShape.EdgeProfile && !e.Transparent)];

        // The inside of an ideal grid is flown through, and is read as the metal it is: from
        // the nodes as solved, which hold the grid's potential there. The interpolant's
        // continuation is the free side's potential carried on into the metal - right for
        // a point outside, and a ramp where an ion inside a grid should find none (0.26 V
        // on a grid two cells thick in 2 kV/m, ten times the thermal energy of an ion in gas).
        _withinGrids = withinGrids;
        _grids = conductors is null || withinGrids is null
            ? []
            : [.. conductors.Where(e => e.Shape != Core.Model.ElectrodeShape.EdgeProfile && e.Transparent)];
    }

    private IFieldInterpolant InterpolantAt(in Vec3 position)
    {
        foreach (var grid in _grids)
        {
            if (grid.Contains(position.X, position.Y))
            {
                return _withinGrids!;
            }
        }

        return _interpolant;
    }

    /// <inheritdoc/>
    public double SignedDistanceToConductor(in Vec3 position) => NearestConductor(in position, out _);

    /// <inheritdoc/>
    public string? ConductorAt(in Vec3 position)
    {
        NearestConductor(in position, out var name);
        return name;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The one walk of the conductors: <see cref="SignedDistanceToConductor"/> is its distance and
    /// <see cref="ConductorAt"/> its name, so the three cannot disagree about which is nearest.
    /// </remarks>
    public double NearestConductor(in Vec3 position, out string? name)
    {
        name = null;
        var nearest = double.PositiveInfinity;

        foreach (var conductor in _conductors)
        {
            var distance = conductor.SignedDistance(position.X, position.Y);

            if (distance < nearest)
            {
                nearest = distance;
                name = conductor.Name;
            }
        }

        return nearest;
    }

    /// <summary>The grid the potential was solved on.</summary>
    public Grid2D Grid => _grid;

    /// <inheritdoc/>
    /// <remarks>
    /// The finer of the two node spacings: nothing below it was solved for, and a
    /// step limit has to believe the smaller number.
    /// </remarks>
    public double ResolutionLength => _grid.MinimumSpacing;

    /// <inheritdoc/>
    public Vec3 ElectricFieldAt(in Vec3 position)
    {
        if (!_grid.Contains(position.X, position.Y))
        {
            return Vec3.Zero;
        }

        InterpolantAt(in position).Gradient(position.X, position.Y, out var dx, out var dy);

        // E = -grad(phi). No z component: the potential does not vary along z.
        return new Vec3(-dx, -dy, 0.0);
    }

    /// <inheritdoc/>
    public double PotentialAt(in Vec3 position) =>
        _grid.Contains(position.X, position.Y)
            ? InterpolantAt(in position).Value(position.X, position.Y)
            : _outsidePotential;

    /// <inheritdoc/>
    public double FieldFreeRunLength(in Vec3 position, in Vec3 direction)
    {
        if (_grid.Contains(position.X, position.Y))
        {
            return 0.0;
        }

        // Outside the box the field is zero, so the ion may drift exactly until it
        // reaches the box, or forever if it never will.
        var entry = DistanceToBox(position, direction);
        return entry ?? double.PositiveInfinity;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// Declaring a boundary that is not really discontinuous is not merely
    /// wasteful, it is actively harmful. Two such phantom surfaces a few microns
    /// apart — which is what two abutting solve domains produce — cannot be
    /// resolved by a superposition that tracks the product of their signs, so a
    /// step crossing both is treated as crossing neither, and it straddles them
    /// with the full field discontinuity error. That cost an ion 2.6e-4 of its
    /// energy in a mirror pair whose domains met at the mid-plane, four orders
    /// above the ACC-4 budget, and it presented as an intermittent transmission
    /// loss rather than as anything resembling a numerical fault.
    /// </para>
    /// <para>
    /// So a field that has decayed at its own edge should say so.
    /// </para>
    /// </remarks>
    public double SignedDistanceToDiscontinuity(in Vec3 position)
    {
        if (!_boundaryIsDiscontinuous)
        {
            return double.PositiveInfinity;
        }

        // Positive inside the box, negative outside, zero on it. Only x and y
        // matter: the field is invariant along z, so the box is a slab.
        var dx = Math.Min(position.X - _grid.OriginX, _grid.MaxX - position.X);
        var dy = Math.Min(position.Y - _grid.OriginY, _grid.MaxY - position.Y);

        if (dx >= 0.0 && dy >= 0.0)
        {
            return Math.Min(dx, dy);
        }

        // Outside: the Euclidean distance to the box, negated.
        var outX = Math.Max(0.0, -dx);
        var outY = Math.Max(0.0, -dy);
        return -Math.Sqrt((outX * outX) + (outY * outY));
    }

    private double? DistanceToBox(in Vec3 position, in Vec3 direction)
    {
        // Slab method, in x and y only.
        var near = 0.0;
        var far = double.PositiveInfinity;

        if (!Slab(position.X, direction.X, _grid.OriginX, _grid.MaxX, ref near, ref far))
        {
            return null;
        }

        if (!Slab(position.Y, direction.Y, _grid.OriginY, _grid.MaxY, ref near, ref far))
        {
            return null;
        }

        return near > 0.0 && near < far ? near : null;

        static bool Slab(double origin, double direction, double low, double high, ref double near, ref double far)
        {
            if (Math.Abs(direction) < 1e-300)
            {
                return origin >= low && origin <= high;
            }

            var t0 = (low - origin) / direction;
            var t1 = (high - origin) / direction;

            if (t0 > t1)
            {
                (t0, t1) = (t1, t0);
            }

            near = Math.Max(near, t0);
            far = Math.Min(far, t1);

            return near <= far;
        }
    }
}
