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
    private readonly ConductorExtension? _continuation;

    // What each ideal grid holds in this field, or not a number where no node is inside it.
    private readonly double[] _held;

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
    /// <param name="continuation">
    /// The continuation the interpolant reads beside conductors, where it has one: which says
    /// in which cells the inside of a transparent electrode is read as the electrode's own
    /// potential.
    /// </param>
    public SolvedField2D(
        ScalarField2D potential,
        IFieldInterpolant interpolant,
        double outsidePotential = 0.0,
        bool allowDiscontinuousDerivatives = false,
        bool boundaryIsDiscontinuous = true,
        IReadOnlyList<Core.Model.CompiledElectrode>? conductors = null,
        ConductorExtension? continuation = null)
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

        // The inside of an ideal grid is flown through, and is the metal it is: at the
        // potential the grid holds, with no field. See GridAround and Within.
        _continuation = continuation;
        _grids = conductors is null
            ? []
            : [.. conductors.Where(e => e.Shape != Core.Model.ElectrodeShape.EdgeProfile && e.Transparent)];
        _held = [.. _grids.Select(grid => HeldBy(grid, potential))];
    }

    /// <summary>
    /// How far inside an ideal grid's face its potential is still joined to what is read
    /// outside, in cells of the finer spacing.
    /// </summary>
    private const double LayerCells = 0.25;

    /// <summary>
    /// The ideal grid a point is inside and read as the metal of, or a negative number where
    /// it is inside none or is read as any other point is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outside a grid the interpolant reads the potential continued into the metal, which
    /// meets the grid's potential at its surface. Inside, the continuation is the outside
    /// potential carried on - a ramp where an ion inside a grid should find none (0.26 V on
    /// a grid two cells thick in 2 kV/m, ten times the thermal energy of an ion in gas) - and
    /// the nodes as solved are a cubic through the kink at the face: 0.19 of the field
    /// outside times a cell away from the grid's potential at a face half way between two
    /// lines of nodes, which an ion crossing the face gained or lost as a step in potential
    /// with no force behind it. A conductor's inside is at the conductor's potential, so that
    /// is what is read (<see cref="Within"/>).
    /// </para>
    /// <para>
    /// Only in a cell that keeps to one side of the metal in it
    /// (<see cref="ConductorExtension.KeepsToOneSide"/>). A cell a grid thinner than a cell
    /// passes through, or one with a free corner and no continuation, reads the nodes as
    /// solved outside the grid, and so it does inside: wrong beside the grid on both counts,
    /// and continuous across its faces.
    /// </para>
    /// </remarks>
    private int GridAround(in Vec3 position, out double depth)
    {
        for (var index = 0; index < _grids.Length; index++)
        {
            var grid = _grids[index];

            depth = -grid.SignedDistance(position.X, position.Y);

            if (depth < 0.0)
            {
                continue;
            }

            if (double.IsNaN(_held[index]))
            {
                return -1;
            }

            var i = Math.Clamp((int)Math.Floor((position.X - _grid.OriginX) / _grid.SpacingX), 0, _grid.CountX - 2);
            var j = Math.Clamp((int)Math.Floor((position.Y - _grid.OriginY) / _grid.SpacingY), 0, _grid.CountY - 2);

            // The continuation knows which cells keep to one side of the metal in them: one
            // wholly in metal, or one continued with no thin conductor between its corners.
            if (_continuation is not null)
            {
                return _continuation.KeepsToOneSide(i, j) ? index : -1;
            }

            // With no continuation at all, wholly inside: all four corners the grid's, by the
            // comparison the mask fixed them with. A face written on a line of nodes is a
            // rounding from the node.
            var slack = GeometryBuilder.FaceSlack(_grid);

            return grid.Contains(_grid.X(i), _grid.Y(j), slack) && grid.Contains(_grid.X(i + 1), _grid.Y(j), slack)
                && grid.Contains(_grid.X(i), _grid.Y(j + 1), slack) && grid.Contains(_grid.X(i + 1), _grid.Y(j + 1), slack)
                ? index
                : -1;
        }

        depth = 0.0;
        return -1;
    }

    /// <summary>
    /// The potential at a point inside an ideal grid: what the grid holds, joined over the
    /// first quarter of a cell to what is read just outside its face.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What the interpolant reads on the face is the grid's potential only to the
    /// interpolant's own error there - nothing in a uniform field, and a fraction of a
    /// percent of the field times a cell beside a corner of the grid. Read as the grid's
    /// potential from the face inward, that error would be a step at the face: small, and
    /// still energy an ion gains or loses with no force behind it. So within a quarter of a
    /// cell of the face the potential is the grid's plus the error at the nearest point of
    /// the face, faded smoothly to nothing with depth. At the face that is what is read
    /// outside, exactly; a quarter of a cell in and deeper it is the grid's potential and no
    /// field.
    /// </para>
    /// <para>
    /// Only the error is faded, never the potential outside carried on, so nothing of the
    /// field outside reaches into the grid. The function is defined a little outside the face
    /// too, where the field's central differences read it.
    /// </para>
    /// </remarks>
    private double Within(Core.Model.CompiledElectrode grid, double held, double x, double y)
    {
        var layer = LayerCells * _grid.MinimumSpacing;
        var depth = -grid.SignedDistance(x, y);

        if (depth >= layer)
        {
            return held;
        }

        // The way out of the metal, from the signed distance's own differences.
        var reach = 1e-3 * layer;

        var nx = grid.SignedDistance(x + reach, y) - grid.SignedDistance(x - reach, y);
        var ny = grid.SignedDistance(x, y + reach) - grid.SignedDistance(x, y - reach);

        var length = Math.Sqrt((nx * nx) + (ny * ny));

        if (length == 0.0)
        {
            return held;
        }

        var along = depth / length;
        var onTheFace = _interpolant.Value(x + (nx * along), y + (ny * along));

        var deep = depth / layer;

        return held + ((1.0 - (deep * deep * (3.0 - (2.0 * deep)))) * (onTheFace - held));
    }

    /// <summary>
    /// What a grid holds in this field: the potential of the node deepest inside it, which
    /// the solve fixed there. Not a number where the grid holds no node.
    /// </summary>
    private static double HeldBy(Core.Model.CompiledElectrode grid, ScalarField2D potential)
    {
        var mesh = potential.Grid;

        // A node on the grid's face is the grid's too, to a rounding of where the face is.
        var deepest = GeometryBuilder.FaceSlack(mesh);
        var held = double.NaN;

        for (var j = 0; j < mesh.CountY; j++)
        {
            for (var i = 0; i < mesh.CountX; i++)
            {
                var distance = grid.SignedDistance(mesh.X(i), mesh.Y(j));

                if (distance < deepest || (double.IsNaN(held) && distance <= deepest))
                {
                    deepest = distance;
                    held = potential[i, j];
                }
            }
        }

        return held;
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

        var around = GridAround(in position, out var depth);

        if (around >= 0)
        {
            var layer = LayerCells * _grid.MinimumSpacing;

            if (depth >= layer)
            {
                return Vec3.Zero;
            }

            // The gradient of what the potential reads there, by central differences: the
            // force an ion feels in the layer is that of the potential it is charged for.
            var grid = _grids[around];
            var held = _held[around];
            var step = 1e-2 * layer;

            return new Vec3(
                -(Within(grid, held, position.X + step, position.Y) - Within(grid, held, position.X - step, position.Y)) / (2.0 * step),
                -(Within(grid, held, position.X, position.Y + step) - Within(grid, held, position.X, position.Y - step)) / (2.0 * step),
                0.0);
        }

        _interpolant.Gradient(position.X, position.Y, out var dx, out var dy);

        // E = -grad(phi). No z component: the potential does not vary along z.
        return new Vec3(-dx, -dy, 0.0);
    }

    /// <inheritdoc/>
    public double PotentialAt(in Vec3 position)
    {
        if (!_grid.Contains(position.X, position.Y))
        {
            return _outsidePotential;
        }

        var around = GridAround(in position, out _);

        return around >= 0
            ? Within(_grids[around], _held[around], position.X, position.Y)
            : _interpolant.Value(position.X, position.Y);
    }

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
