using System.Numerics;
using Einzel.Core.Geometry;

namespace Einzel.Fields.Solved;

/// <summary>
/// The potential of the charge a set of point charges draws onto the conductors of a volume
/// geometry: their image charges, solved for directly.
/// </summary>
/// <remarks>
/// <para>
/// A packet's own potential in free space, <c>phi_free</c>, is the sum over its charges of
/// <c>q / (4 pi eps0 r)</c>. Beside conductors held at fixed potentials by their supplies the
/// packet also draws charge onto the metal, and the potential of that induced charge,
/// <c>phi_img</c>, is what the free-space sum leaves out. It has no charge of its own in the
/// free space, so it satisfies Laplace's equation there, and the conductors stay at the
/// potentials their supplies hold, so on every conductor surface and every grounded face of
/// the domain <c>phi_img = -phi_free</c>. On a mirror face its normal derivative is zero.
/// </para>
/// <para>
/// <b>So it is one Laplace solve on the element's own mesh</b>, with the conductor mask and cut
/// links the applied field was solved with and boundary values that vary from point to point:
/// each fixed node holds <c>-phi_free</c> at that node, and each cut arm holds it at the point
/// where the arm meets the surface. The mask is rasterized once, with every electrode at zero,
/// and only its values are written again for each solve.
/// </para>
/// <para>
/// <b>The packet's charge is never put on the mesh.</b> A cooled packet is far smaller than a
/// cell, and a deposit would smear it over a cell and get its own field wrong, which the
/// pairwise sum or the packet's own grid already has right. What is solved for here is smooth
/// where the ions are - its sources are in the metal - so it is resolved by the mesh however
/// small the packet is.
/// </para>
/// <para>
/// <b>A mirror face is given zero normal derivative</b>, as the specification of the solve
/// gives it. That is exact for a packet that is itself symmetric about the mirror plane,
/// whose free potential has no normal derivative there either, and an approximation for any
/// other: the image potential is small far from the packet, so the error falls as the mirror
/// face gets further from the packet than the conductors are. It is not the problem of the
/// packet and a mirror twin, which would need the twin's free potential on every conductor
/// too. The model validator refuses the case declared as a reflection (<c>reflectAboutX</c>).
/// </para>
/// <para>
/// The softening is the pairwise sum's own (Plummer), so the potential the conductors are
/// asked to cancel is the potential of the charges the sum pushes with.
/// </para>
/// </remarks>
public sealed class ImageChargeSolver3D
{
    /// <summary>Evaluations of the free potential above which the boundary is filled across cores.</summary>
    private const long ParallelWork = 2_000_000;

    private readonly Geometry3D _geometry;
    private readonly DirichletMask3D _mask;
    private readonly Func<Grid3D, DirichletMask3D> _coarsen;
    private readonly int _maximumCycles;

    /// <summary>Rasterizes a geometry for image solves.</summary>
    /// <param name="geometry">The volume geometry the applied field is solved on.</param>
    /// <param name="coarsening">
    /// How many times the applied field's cell size the image mesh's is: 1 for the same mesh.
    /// </param>
    /// <param name="tolerance">Relative residual each solve is taken to.</param>
    /// <param name="maximumCycles">Cycle ceiling for each solve.</param>
    /// <exception cref="ArgumentNullException"><paramref name="geometry"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A coarsening below one, or a tolerance or cycle ceiling that is not positive.
    /// </exception>
    public ImageChargeSolver3D(
        Geometry3D geometry, double coarsening = 1.0, double tolerance = 1e-8, int maximumCycles = 200)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentOutOfRangeException.ThrowIfLessThan(coarsening, 1.0);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tolerance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCycles);

        // No drive, no stage and no reflection: what a conductor holds does not enter, only
        // where it is, and a stage may not move one.
        _geometry = geometry with
        {
            CellSize = geometry.CellSize * coarsening,
            Tolerance = tolerance,
            Drives = [],
            Stages = [],
            ReflectAboutX = null,
        };

        _maximumCycles = maximumCycles;

        Grid = GeometryBuilder3D.BuildGrid(_geometry);
        _mask = GeometryBuilder3D.BuildMask(_geometry, Grid, static _ => 0.0);
        _coarsen = GeometryBuilder3D.Coarsener(_geometry, static _ => 0.0);

        Coarsening = coarsening;
        Tolerance = tolerance;
    }

    /// <summary>The mesh the image potential is solved on.</summary>
    public Grid3D Grid { get; }

    /// <summary>The image mesh's cell size over the applied field's.</summary>
    public double Coarsening { get; }

    /// <summary>Relative residual each solve is taken to.</summary>
    public double Tolerance { get; }

    /// <summary>Whether any face of the domain is a mirror, where the image potential's normal derivative is set to zero.</summary>
    public bool HasMirrorFaces =>
        _mask.LowerX == EdgeCondition.Neumann || _mask.UpperX == EdgeCondition.Neumann
        || _mask.LowerY == EdgeCondition.Neumann || _mask.UpperY == EdgeCondition.Neumann
        || _mask.LowerZ == EdgeCondition.Neumann || _mask.UpperZ == EdgeCondition.Neumann;

    /// <summary>How many boundary points a solve evaluates the free potential at.</summary>
    public int BoundaryPoints => _mask.BoundaryLength;

    /// <summary>Whether a point is inside the solved box.</summary>
    /// <param name="point">The point, in meters.</param>
    public bool Contains(in Vec3 point) => Grid.Contains(point.X, point.Y, point.Z);

    /// <summary>
    /// How far a point is from the nearest surface that holds a potential: an electrode or a
    /// grounded face of the domain.
    /// </summary>
    /// <param name="point">The point, in meters.</param>
    /// <returns>
    /// The distance, in meters; negative inside an electrode or outside a grounded face. A
    /// lower bound near a hole cut from an electrode, as
    /// <see cref="Core.Model.CompiledElectrode3D.SignedDistance"/> is.
    /// </returns>
    public double ClearanceAt(in Vec3 point) => Clearance(_geometry, in point);

    /// <summary>
    /// How far a point is from the nearest surface of a geometry that holds a potential, with
    /// nothing rasterized: what <see cref="ClearanceAt"/> answers, for a geometry not yet built.
    /// </summary>
    /// <param name="geometry">The geometry.</param>
    /// <param name="point">The point, in meters.</param>
    /// <returns>The distance, in meters; negative inside an electrode or outside a grounded face.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="geometry"/> is null.</exception>
    public static double Clearance(Geometry3D geometry, in Vec3 point)
    {
        ArgumentNullException.ThrowIfNull(geometry);

        var clearance = double.PositiveInfinity;

        foreach (var electrode in geometry.Electrodes)
        {
            clearance = Math.Min(clearance, electrode.SignedDistance(point.X, point.Y, point.Z));
        }

        // Every face is grounded unless all six are declared, as the mask reads them.
        var declared = geometry.Faces.Count == 6;

        if (!declared || geometry.Faces[0] == EdgeCondition.Dirichlet)
        {
            clearance = Math.Min(clearance, point.X - geometry.MinX);
        }

        if (!declared || geometry.Faces[1] == EdgeCondition.Dirichlet)
        {
            clearance = Math.Min(clearance, geometry.MaxX - point.X);
        }

        if (!declared || geometry.Faces[2] == EdgeCondition.Dirichlet)
        {
            clearance = Math.Min(clearance, point.Y - geometry.MinY);
        }

        if (!declared || geometry.Faces[3] == EdgeCondition.Dirichlet)
        {
            clearance = Math.Min(clearance, geometry.MaxY - point.Y);
        }

        if (!declared || geometry.Faces[4] == EdgeCondition.Dirichlet)
        {
            clearance = Math.Min(clearance, point.Z - geometry.MinZ);
        }

        if (!declared || geometry.Faces[5] == EdgeCondition.Dirichlet)
        {
            clearance = Math.Min(clearance, geometry.MaxZ - point.Z);
        }

        return clearance;
    }

    /// <summary>
    /// The free-space potential of a set of equal point charges at a point, softened as the
    /// pairwise sum softens it.
    /// </summary>
    /// <param name="x">Where, along x, in meters.</param>
    /// <param name="y">Along y.</param>
    /// <param name="z">Along z.</param>
    /// <param name="chargeX">Each charge's x, in meters.</param>
    /// <param name="chargeY">Each charge's y.</param>
    /// <param name="chargeZ">Each charge's z.</param>
    /// <param name="strength">
    /// The charge of each over <c>4 pi eps0</c>, in volt meters: the potential one charge raises
    /// a meter away. Taken as one number so the caller's permittivity is the one used - the
    /// pairwise sum's, where the engine also has a value seven parts in a billion away.
    /// </param>
    /// <param name="softeningSi">Plummer softening length, in meters.</param>
    /// <returns>The potential, in volts.</returns>
    public static double FreePotential(
        double x,
        double y,
        double z,
        ReadOnlySpan<double> chargeX,
        ReadOnlySpan<double> chargeY,
        ReadOnlySpan<double> chargeZ,
        double strength,
        double softeningSi)
    {
        var softeningSquared = softeningSi * softeningSi;
        var count = chargeX.Length;
        var total = 0.0;
        var at = 0;

        if (Vector.IsHardwareAccelerated && count >= Vector<double>.Count)
        {
            var width = Vector<double>.Count;
            var px = new Vector<double>(x);
            var py = new Vector<double>(y);
            var pz = new Vector<double>(z);
            var soft = new Vector<double>(softeningSquared);
            var sum = Vector<double>.Zero;

            for (; at + width <= count; at += width)
            {
                var dx = px - new Vector<double>(chargeX.Slice(at, width));
                var dy = py - new Vector<double>(chargeY.Slice(at, width));
                var dz = pz - new Vector<double>(chargeZ.Slice(at, width));

                sum += Vector<double>.One / Vector.SquareRoot((dx * dx) + (dy * dy) + (dz * dz) + soft);
            }

            total = Vector.Sum(sum);
        }

        for (; at < count; at++)
        {
            var dx = x - chargeX[at];
            var dy = y - chargeY[at];
            var dz = z - chargeZ[at];

            total += 1.0 / Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz) + softeningSquared);
        }

        return strength * total;
    }

    /// <summary>Solves for the image potential of a set of equal point charges.</summary>
    /// <param name="chargeX">Each charge's x, in meters; the first <paramref name="count"/> are read.</param>
    /// <param name="chargeY">Each charge's y.</param>
    /// <param name="chargeZ">Each charge's z.</param>
    /// <param name="count">How many charges.</param>
    /// <param name="strength">The charge of each over <c>4 pi eps0</c>, in volt meters.</param>
    /// <param name="softeningSi">Plummer softening length of the free potential, in meters.</param>
    /// <returns>
    /// The image potential as a field, whose electric field is the image field in volts per
    /// meter, and how the solve went. The field returned by an earlier call must not be read
    /// after this one: the two share the mask whose values this call rewrites.
    /// </returns>
    /// <exception cref="ArgumentNullException">A coordinate array is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> is negative or more than the arrays hold, or the softening is negative.
    /// </exception>
    public (SolvedField3D Field, SolveReport Report) Solve(
        double[] chargeX, double[] chargeY, double[] chargeZ, int count, double strength, double softeningSi)
    {
        ArgumentNullException.ThrowIfNull(chargeX);
        ArgumentNullException.ThrowIfNull(chargeY);
        ArgumentNullException.ThrowIfNull(chargeZ);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Math.Min(chargeX.Length, Math.Min(chargeY.Length, chargeZ.Length)));
        ArgumentOutOfRangeException.ThrowIfNegative(softeningSi);

        var layers = Grid.CountZ;

        if ((long)_mask.BoundaryLength * count >= ParallelWork)
        {
            // Each layer writes its own nodes' values and its own nodes' cut arms, so the
            // layers share nothing and the values are the same however many threads fill them.
            Parallel.For(0, layers, layer => Fill(layer, chargeX, chargeY, chargeZ, count, strength, softeningSi));
        }
        else
        {
            for (var layer = 0; layer < layers; layer++)
            {
                Fill(layer, chargeX, chargeY, chargeZ, count, strength, softeningSi);
            }
        }

        // From zero every time, not from the last image potential: the solver's tolerance is
        // relative to the residual it starts from, and a start already close makes that a
        // demand for digits the arithmetic does not have.
        var (potential, report) = PoissonSolver3D.Solve(
            _mask, Tolerance, _maximumCycles, _coarsen);

        return (new SolvedField3D(potential, null, ConductorExtension3D.Build(potential, _mask)), report);
    }

    /// <summary>Writes minus the free potential onto one layer's fixed nodes and cut arms.</summary>
    private void Fill(
        int layer, double[] chargeX, double[] chargeY, double[] chargeZ, int count, double strength, double softeningSi)
    {
        var xs = chargeX.AsSpan(0, count);
        var ys = chargeY.AsSpan(0, count);
        var zs = chargeZ.AsSpan(0, count);

        var values = _mask.ValuesForRevaluing;
        var cuts = _mask.Cuts;
        Span<double> held = cuts is null ? default : cuts.PotentialsForRevaluing;
        var z = Grid.Z(layer);

        for (var j = 0; j < Grid.CountY; j++)
        {
            var y = Grid.Y(j);

            for (var i = 0; i < Grid.CountX; i++)
            {
                var node = Grid.Index(i, j, layer);
                var x = Grid.X(i);

                if (_mask.IsFixedAt(node))
                {
                    values[node] = -FreePotential(x, y, z, xs, ys, zs, strength, softeningSi);
                    continue;
                }

                var arms = cuts?.CutArmsAt(node) ?? 0;

                if (arms == 0)
                {
                    continue;
                }

                for (var arm = 0; arm < 6; arm++)
                {
                    if ((arms & (1 << arm)) == 0)
                    {
                        continue;
                    }

                    // Where the arm meets the surface: the node plus the fraction of a cell
                    // the cut records, along the arm.
                    var reach = cuts!.FractionAt(node, arm, out _);

                    var sx = x;
                    var sy = y;
                    var sz = z;

                    switch ((Arm3D)arm)
                    {
                        case Arm3D.East: sx += reach * Grid.SpacingX; break;
                        case Arm3D.West: sx -= reach * Grid.SpacingX; break;
                        case Arm3D.North: sy += reach * Grid.SpacingY; break;
                        case Arm3D.South: sy -= reach * Grid.SpacingY; break;
                        case Arm3D.Up: sz += reach * Grid.SpacingZ; break;
                        default: sz -= reach * Grid.SpacingZ; break;
                    }

                    held[cuts.SlotOf(node, arm)] = -FreePotential(sx, sy, sz, xs, ys, zs, strength, softeningSi);
                }
            }
        }
    }
}
