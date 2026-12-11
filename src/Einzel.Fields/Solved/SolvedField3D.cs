using Einzel.Core.Geometry;
using Einzel.Core.Model;

namespace Einzel.Fields.Solved;

/// <summary>A three-dimensional solved field, sampled by tricubic interpolation.</summary>
/// <remarks>
/// The first field in this engine with no symmetry behind it. A cross-section
/// assumes the geometry is the same all along the third axis and an axisymmetric
/// solve assumes it is the same all the way round; this assumes nothing, which is
/// what a segmented quadrupole, an auxiliary DC wedge or a bent flight tube needs
/// and what neither of the others can express.
/// </remarks>
public sealed class SolvedField3D : IElectrostaticField, IConductorBounded
{
    private readonly TricubicInterpolant _interpolant;
    private readonly Grid3D _grid;
    private readonly CompiledElectrode3D[] _conductors;
    private readonly CompiledElectrode3D[] _grids;

    // What each ideal grid holds in this field, or not a number where no node is inside it.
    private readonly double[] _held;

    /// <summary>Wraps a solved potential.</summary>
    /// <param name="potential">The nodal potentials.</param>
    /// <param name="conductors">
    /// The electrodes, as solid bodies an ion can strike. Omit for a geometry not
    /// meant to block anything.
    /// </param>
    /// <param name="continuation">
    /// The potential continued into the conductors beside each cell
    /// (<see cref="ConductorExtension3D"/>), or null to read the nodes alone.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="potential"/> is null.</exception>
    public SolvedField3D(
        ScalarField3D potential,
        IReadOnlyList<CompiledElectrode3D>? conductors = null,
        ConductorExtension3D? continuation = null)
    {
        ArgumentNullException.ThrowIfNull(potential);

        _grid = potential.Grid;
        _interpolant = new TricubicInterpolant(potential, continuation);
        // A transparent electrode - an ideal grid - holds its potential and stops nothing.
        _conductors = conductors is null ? [] : [.. conductors.Where(e => !e.Transparent)];

        // The inside of an ideal grid is flown through, and is the metal it is: at the
        // potential the grid holds, with no field. See GridAround and Within.
        _grids = conductors is null || continuation is null ? [] : [.. conductors.Where(e => e.Transparent)];
        _held = [.. _grids.Select(grid => HeldBy(grid, potential))];
        Continuation = continuation;
    }

    /// <summary>The continuation this field reads beside its conductors, where it has one.</summary>
    public ConductorExtension3D? Continuation { get; private init; }

    /// <summary>
    /// How far inside an ideal grid's face its potential is still joined to what is read
    /// outside, in cells of the finest spacing.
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
    /// potential carried on - a ramp where an ion inside a grid should find none - and the
    /// nodes as solved are a cubic through the kink at the face: 0.19 of the field outside
    /// times a cell away from the grid's potential at a face half way between two planes of
    /// nodes, which an ion crossing the face gained or lost as a step in potential with no
    /// force behind it. A conductor's inside is at the conductor's potential, so that is
    /// what is read (<see cref="Within"/>).
    /// </para>
    /// <para>
    /// Only in a cell that keeps to one side of the metal in it
    /// (<see cref="ConductorExtension3D.KeepsToOneSide"/>). A cell a grid thinner than a cell
    /// passes through, or one with a free corner and no continuation, reads the nodes as
    /// solved outside the grid, and so it does inside: wrong beside the grid on both counts,
    /// and continuous across its faces.
    /// </para>
    /// </remarks>
    private int GridAround(in Vec3 position, out double depth)
    {
        for (var index = 0; index < _grids.Length; index++)
        {
            depth = -_grids[index].SignedDistance(position.X, position.Y, position.Z);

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
            var k = Math.Clamp((int)Math.Floor((position.Z - _grid.OriginZ) / _grid.SpacingZ), 0, _grid.CountZ - 2);

            return Continuation!.KeepsToOneSide(i, j, k) ? index : -1;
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
    /// interpolant's own error there - nothing in a uniform field, and half a percent of the
    /// field times a cell three cells from a corner of the grid. Read as the grid's potential
    /// from the face inward, that error would be a step at the face: small, and still energy
    /// an ion gains or loses with no force behind it. So within a quarter of a cell of the
    /// face the potential is the grid's plus the error at the nearest point of the face,
    /// faded smoothly to nothing with depth. At the face that is what is read outside,
    /// exactly; a quarter of a cell in and deeper it is the grid's potential and no field.
    /// </para>
    /// <para>
    /// Only the error is faded, never the potential outside carried on, so nothing of the
    /// field outside reaches into the grid. The function is defined a little outside the face
    /// too, where the field's central differences read it.
    /// </para>
    /// </remarks>
    private double Within(CompiledElectrode3D grid, double held, double x, double y, double z)
    {
        var layer = LayerCells * _grid.MinimumSpacing;
        var depth = -grid.SignedDistance(x, y, z);

        if (depth >= layer)
        {
            return held;
        }

        // The way out of the metal, from the signed distance's own differences.
        var reach = 1e-3 * layer;

        var nx = grid.SignedDistance(x + reach, y, z) - grid.SignedDistance(x - reach, y, z);
        var ny = grid.SignedDistance(x, y + reach, z) - grid.SignedDistance(x, y - reach, z);
        var nz = grid.SignedDistance(x, y, z + reach) - grid.SignedDistance(x, y, z - reach);

        var length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));

        if (length == 0.0)
        {
            return held;
        }

        var along = depth / length;
        var onTheFace = _interpolant.Value(x + (nx * along), y + (ny * along), z + (nz * along));

        var deep = depth / layer;

        return held + ((1.0 - (deep * deep * (3.0 - (2.0 * deep)))) * (onTheFace - held));
    }

    /// <summary>
    /// What a grid holds in this field: the potential of the node deepest inside it, which
    /// the solve fixed there. Not a number where the grid holds no node.
    /// </summary>
    private static double HeldBy(CompiledElectrode3D grid, ScalarField3D potential)
    {
        var mesh = potential.Grid;
        var (minX, minY, minZ, maxX, maxY, maxZ) = grid.Bounds;

        static (int From, int To) Range(double low, double high, double origin, double spacing, int count) => (
            Math.Clamp((int)Math.Ceiling((low - origin) / spacing) - 1, 0, count - 1),
            Math.Clamp((int)Math.Floor((high - origin) / spacing) + 1, 0, count - 1));

        var (fromX, toX) = Range(minX, maxX, mesh.OriginX, mesh.SpacingX, mesh.CountX);
        var (fromY, toY) = Range(minY, maxY, mesh.OriginY, mesh.SpacingY, mesh.CountY);
        var (fromZ, toZ) = Range(minZ, maxZ, mesh.OriginZ, mesh.SpacingZ, mesh.CountZ);

        // A node on the grid's face is the grid's too, to a rounding of where the face is.
        var deepest = 1e-9 * mesh.MinimumSpacing;
        var held = double.NaN;

        for (var k = fromZ; k <= toZ; k++)
        {
            for (var j = fromY; j <= toY; j++)
            {
                for (var i = fromX; i <= toX; i++)
                {
                    var distance = grid.SignedDistance(mesh.X(i), mesh.Y(j), mesh.Z(k));

                    if (distance < deepest || (double.IsNaN(held) && distance <= deepest))
                    {
                        deepest = distance;
                        held = potential.Values[mesh.Index(i, j, k)];
                    }
                }
            }
        }

        return held;
    }

    /// <summary>The grid the potential was solved on.</summary>
    public Grid3D Grid => _grid;

    /// <inheritdoc/>
    public double ResolutionLength => _grid.MinimumSpacing;

    /// <inheritdoc/>
    public Vec3 ElectricFieldAt(in Vec3 position)
    {
        // OUTSIDE THE BOX THERE IS NO FIELD, RATHER THAN AN EXTRAPOLATED ONE.
        //
        // A tricubic asked for a point it was never fitted over does not decline - it
        // continues the cubic, and a cubic continued explodes. Measured on a 20 mm box
        // holding one plate at 100 V: half a millimetre out it reported -1.6 V, fourteen
        // millimetres out -283 V, and 180 mm out -486,643 V at 8.1 MV/m. That is four
        // orders past the applied potential and violates the maximum principle, which is
        // the cheapest exact check there is that a solve has not gone wrong.
        //
        // The consequence is not academic: an ion that leaves a volume domain was being
        // accelerated by a field nobody declared. An Astral skeleton whose ion escaped its
        // 635 mm analyser was found 4,643 mm away, which reads as coasting and was not.
        //
        // The plane path has always done this - `SolvedField2D` carries an outside
        // potential and returns zero field beyond its grid - and it is what makes
        // superposing a solved half with its mirror image a union rather than a sum.
        if (!_grid.Contains(position.X, position.Y, position.Z))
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
                -(Within(grid, held, position.X + step, position.Y, position.Z) - Within(grid, held, position.X - step, position.Y, position.Z)) / (2.0 * step),
                -(Within(grid, held, position.X, position.Y + step, position.Z) - Within(grid, held, position.X, position.Y - step, position.Z)) / (2.0 * step),
                -(Within(grid, held, position.X, position.Y, position.Z + step) - Within(grid, held, position.X, position.Y, position.Z - step)) / (2.0 * step));
        }

        _interpolant.Gradient(position.X, position.Y, position.Z, out var gx, out var gy, out var gz);

        return new Vec3(-gx, -gy, -gz);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Zero outside the solved box, for the reason <see cref="ElectricFieldAt"/> gives.
    /// Zero rather than the nearest boundary value, because a volume solve's domain is
    /// declared to enclose the geometry: what is outside it is vacuum the document did not
    /// describe, and a constant offset there would add an energy no electrode supplied.
    /// </remarks>
    public double PotentialAt(in Vec3 position)
    {
        if (!_grid.Contains(position.X, position.Y, position.Z))
        {
            return 0.0;
        }

        var around = GridAround(in position, out _);

        return around >= 0
            ? Within(_grids[around], _held[around], position.X, position.Y, position.Z)
            : _interpolant.Value(position.X, position.Y, position.Z);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Zero, always. A solved field is nowhere exactly field-free, and claiming
    /// otherwise is a guarantee this cannot honour - the guarantee is that the field
    /// is identically zero over the whole run, not merely small.
    /// </remarks>
    public double FieldFreeRunLength(in Vec3 position, in Vec3 direction) => 0.0;

    /// <inheritdoc/>
    /// <remarks>
    /// Positive infinity: the domain edge is not declared a discontinuity. A solve
    /// whose field has decayed at its boundary has no jump there, and two phantom
    /// surfaces a few microns apart defeat the sign-product tracking that
    /// superposition uses - which cost an ion 2.6e-4 of its energy in two dimensions
    /// and presented as an intermittent transmission loss.
    /// </remarks>
    public double SignedDistanceToDiscontinuity(in Vec3 position) => double.PositiveInfinity;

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
            var distance = conductor.SignedDistance(position.X, position.Y, position.Z);

            if (distance < nearest)
            {
                nearest = distance;
                name = conductor.Name;
            }
        }

        return nearest;
    }
}
