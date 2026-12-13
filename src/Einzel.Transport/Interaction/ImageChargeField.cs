using System.Diagnostics;
using System.Globalization;
using Einzel.Core.Geometry;
using Einzel.Core.Results;
using Einzel.Fields.Solved;

namespace Einzel.Transport.Interaction;

/// <summary>
/// A packet's self-field with the charge it draws onto the electrodes beside it: an inner
/// self-field, which treats the packet as alone in space, plus the field of its image charges.
/// </summary>
/// <remarks>
/// <para>
/// The pairwise sum is a packet in free space and particle-in-cell an earthed box that travels
/// with it, so neither has the metal of the instrument in it. This adds what both leave out, as
/// the force <c>-q grad(phi_img)</c> on each macroparticle, where <c>phi_img</c> is the
/// potential of the induced charge, solved for by <see cref="ImageChargeSolver3D"/> on the
/// element's own mesh and read through the tricubic interpolant the applied field is read
/// through.
/// </para>
/// <para>
/// <b>Each macroparticle feels the images of the whole packet, its own included.</b> One ion
/// beside a plane is pulled toward it by its own image, and that is in here.
/// </para>
/// <para>
/// <b>Newton's third law holds for the inner part only.</b> The image force on the packet is
/// balanced by a force on the electrodes, which are not in the sum, so the packet's momentum
/// is not conserved by it and is not meant to be.
/// </para>
/// <para>
/// <b>The image potential is held between solves.</b> It is solved again, between steps, when
/// the packet's centroid has moved more than <see cref="MoveFraction"/> of its clearance from
/// the nearest conductor at the last solve, when its RMS radius has changed by more than
/// <see cref="RefreshTolerance"/>, or when that fraction of its members has been lost. Held, it
/// is the image of the packet where it was, read where the packet is: beside a plane a packet
/// that has closed a tenth of its clearance is pulled by a force about a tenth too weak until
/// the next solve, and one that has receded by as much, about a tenth too strong.
/// </para>
/// <para>
/// A macroparticle outside the solved box feels no image force, as it feels no applied field
/// from that element there, and a packet whose centroid is outside it prompts no solve.
/// </para>
/// </remarks>
public sealed class ImageChargeField : ISelfField
{
    private readonly ISelfField _inner;
    private readonly ImageChargeSolver3D _solver;
    private readonly double _strength;
    private readonly double _chargeToMassSi;
    private readonly double _softeningSi;
    private readonly Stopwatch _clock = new();

    // The charges handed to a solve, structure-of-arrays, pooled across solves and grown on
    // demand: a packet only ever loses members.
    private double[] _x = [];
    private double[] _y = [];
    private double[] _z = [];

    private SolvedField3D? _field;
    private Vec3 _solvedCentroid;
    private double _solvedRadius;
    private double _solvedClearance;
    private int _solvedLive;
    private int _unconverged;
    private int _outsideRange;
    private long _centroidOutside;

    /// <summary>Wraps a self-field with the image charges of a volume geometry.</summary>
    /// <param name="inner">The packet's field as though it were alone in space.</param>
    /// <param name="solver">The image solver for the geometry the packet flies in.</param>
    /// <param name="chargeSi">Charge of one real ion, in coulombs.</param>
    /// <param name="massSi">Mass of one real ion, in kilograms.</param>
    /// <param name="softeningSi">
    /// Plummer softening of the free potential the conductors are asked to cancel, in meters:
    /// the inner sum's own, where it has one.
    /// </param>
    /// <param name="moveFraction">
    /// The fraction of its clearance the centroid may move before the image potential is solved again.
    /// </param>
    /// <param name="refreshTolerance">
    /// The fractional change of RMS radius, or of members in flight, that prompts a solve.
    /// </param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A mass, move fraction or refresh tolerance that is not positive, or a negative softening.
    /// </exception>
    public ImageChargeField(
        ISelfField inner,
        ImageChargeSolver3D solver,
        double chargeSi,
        double massSi,
        double softeningSi,
        double moveFraction = DefaultMoveFraction,
        double refreshTolerance = 0.05)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(solver);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(massSi);
        ArgumentOutOfRangeException.ThrowIfNegative(softeningSi);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(moveFraction);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(refreshTolerance);

        _inner = inner;
        _solver = solver;

        // The permittivity is the pairwise sum's, so one packet's two fields share a constant.
        _strength = CoulombInteraction.CoulombConstantSi * chargeSi * inner.Weight;
        _chargeToMassSi = chargeSi / massSi;
        _softeningSi = softeningSi;

        MoveFraction = moveFraction;
        RefreshTolerance = refreshTolerance;
    }

    /// <summary>The default for <see cref="MoveFraction"/>.</summary>
    public const double DefaultMoveFraction = 0.1;

    /// <summary>The self-field this adds the images to.</summary>
    public ISelfField Inner => _inner;

    /// <summary>The solver, for the mesh the image potential is on.</summary>
    public ImageChargeSolver3D Solver => _solver;

    /// <inheritdoc/>
    public double Weight => _inner.Weight;

    /// <inheritdoc/>
    public string Method => _inner.Method + " with image charges";

    /// <summary>
    /// The fraction of its clearance from the nearest conductor the centroid may move before
    /// the image potential is solved again.
    /// </summary>
    public double MoveFraction { get; }

    /// <summary>The fractional change of RMS radius, or of members in flight, that prompts a solve.</summary>
    public double RefreshTolerance { get; }

    /// <summary>
    /// How many times the move criterion a step may outrun before the image potential is
    /// solved again in the middle of it.
    /// </summary>
    public const double OvershootFactor = 2.0;

    /// <inheritdoc/>
    /// <remarks>
    /// Half the distance the move criterion allows, and no more than the inner method's own, so
    /// that a step ends near where the criterion is met and not well past it.
    /// </remarks>
    public double TravelLimit =>
        _field is null
            ? _inner.TravelLimit
            : Math.Min(_inner.TravelLimit, 0.5 * MoveFraction * _solvedClearance);

    /// <summary>How many times the image potential was solved.</summary>
    public int Solves { get; private set; }

    /// <summary>How many of those were made in the middle of a step that outran the criterion.</summary>
    public int MidStepSolves { get; private set; }

    /// <summary>Multigrid cycles over all of them.</summary>
    public int Cycles { get; private set; }

    /// <summary>Wall-clock seconds spent solving, the boundary values included.</summary>
    public double SolveSeconds => _clock.Elapsed.TotalSeconds;

    /// <summary>The largest image field met at a member at a solve, in volts per meter.</summary>
    public double LargestImageField { get; private set; }

    /// <summary>
    /// The largest ratio, at a solve, of the image field at a member to the field at the
    /// surface of a uniform ball of the packet's charge and RMS size; zero where the packet
    /// has no size.
    /// </summary>
    public double LargestRatio { get; private set; }

    /// <summary>The image field at a point, from the potential held, in volts per meter.</summary>
    /// <param name="position">Where, in meters.</param>
    /// <returns>The field; zero before the first solve and outside the solved box.</returns>
    public Vec3 ImageFieldAt(in Vec3 position) => _field?.ElectricFieldAt(in position) ?? Vec3.Zero;

    /// <summary>Passes the magnet's notice on to the method the images are added to.</summary>
    /// <remarks>
    /// The images are solved from where the packet is, so they need no notice of their own; a
    /// grid inside them that holds its answer between refreshes does. Without this a
    /// particle-in-cell packet with images in a magnet would keep pushing along where the bunch
    /// used to lie.
    /// </remarks>
    public void FollowOrientation() => _inner.FollowOrientation();

    /// <summary>The image potential at a point, from the potential held, in volts.</summary>
    /// <param name="position">Where, in meters.</param>
    /// <returns>The potential; zero before the first solve and outside the solved box.</returns>
    public double ImagePotentialAt(in Vec3 position) => _field?.PotentialAt(in position) ?? 0.0;

    /// <inheritdoc/>
    public IReadOnlyList<ValidityWarning> Warnings()
    {
        var warnings = new List<ValidityWarning>(_inner.Warnings());
        var invariant = CultureInfo.InvariantCulture;
        var grid = _solver.Grid;

        var relative = LargestRatio > 0.0
            ? string.Create(
                invariant,
                $", {LargestRatio:G3} times the field at the surface of a uniform ball of the packet's charge and RMS size")
            : string.Empty;

        var outside = _centroidOutside > 0
            ? string.Create(
                invariant,
                $" On {_centroidOutside} evaluation(s) the packet's centroid was outside the solved box, where no image force is applied.")
            : string.Empty;

        var mirrors = _solver.HasMirrorFaces
            ? " A mirror face of the domain is given zero normal derivative, which is exact only for a packet symmetric about that face."
            : string.Empty;

        warnings.Add(new ValidityWarning(
            "spacecharge.image-charges",
            string.Create(
                invariant,
                $"the charge the packet draws onto the electrodes is in its self-field: the image potential was solved {Solves} time(s) ({Cycles} multigrid cycles, {SolveSeconds:G3} s) on a {grid.CountX} x {grid.CountY} x {grid.CountZ} mesh, {_solver.Coarsening:G3} times the applied field's cell size, and held between solves until the centroid had moved {MoveFraction:G3} of its clearance from the nearest conductor or the RMS radius had changed by {RefreshTolerance:P0}. The largest image field met at a member at a solve was {LargestImageField:G4} V/m{relative}. Every conductor is taken to be held at its potential by a supply, and a grounded face of the solve's domain is a conductor.{mirrors}{outside}"),
            WarningSeverity.Qualified));

        if (_unconverged > 0)
        {
            warnings.Add(new ValidityWarning(
                "spacecharge.solve-unconverged",
                string.Create(
                    invariant,
                    $"{_unconverged} of {Solves} image-charge solve(s) stopped short of a relative residual of {_solver.Tolerance:G3}, so the image field is not the converged field of the charge the packet induces"),
                WarningSeverity.ValidityViolation));
        }

        if (_outsideRange > 0)
        {
            warnings.Add(new ValidityWarning(
                "field.outside-applied-range",
                string.Create(
                    invariant,
                    $"{_outsideRange} of {Solves} image-charge solve(s) left a node outside the range of the values on its boundary, which a potential with no charge in it cannot be: the image field of those solves is not to be trusted"),
                WarningSeverity.ValidityViolation));
        }

        return warnings;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The image potential held is read, and solved for here only on the first call or where
    /// the packet has gone more than <see cref="OvershootFactor"/> times the move criterion
    /// from where it was solved - a step that outran the criterion. Every other solve is made
    /// by <see cref="StepTaken"/>, between steps.
    /// </remarks>
    public void Accumulate(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
    {
        _inner.Accumulate(positions, active, accelerations);

        if (!Measure(positions, active, out var centroid, out var radius, out var live))
        {
            return;
        }

        if (_field is null
            || (centroid - _solvedCentroid).Length > OvershootFactor * MoveFraction * _solvedClearance)
        {
            if (_field is not null)
            {
                MidStepSolves++;
            }

            Solve(positions, active, in centroid, radius, live);
        }

        var field = _field!;

        // An absorbed member has been neutralized: it draws no image and feels none.
        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                accelerations[k] += field.ElectricFieldAt(in positions[k]) * _chargeToMassSi;
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Where the image potential is solved again: between steps, so that every stage of one
    /// step reads one potential. Solved in the middle of a step it changes under the error
    /// estimate, which reads the change as error and refuses the step: measured on one ion
    /// falling to a plane, 114 refused steps for 68 taken at a criterion of a tenth, and 38
    /// solves where the criterion asks for 14 at a twentieth.
    /// </remarks>
    public void StepTaken(ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active)
    {
        _inner.StepTaken(positions, active);

        if (_field is null || !Measure(positions, active, out var centroid, out var radius, out var live))
        {
            return;
        }

        var moved = (centroid - _solvedCentroid).Length;

        if (moved > MoveFraction * _solvedClearance
            || Math.Abs(radius - _solvedRadius) > RefreshTolerance * _solvedRadius
            || Math.Abs(live - _solvedLive) > RefreshTolerance * _solvedLive)
        {
            Solve(positions, active, in centroid, radius, live);
        }
    }

    /// <summary>
    /// The packet's centroid, RMS radius and members in flight; false where there is no image
    /// force to apply - nobody in flight, or a centroid outside the solved box.
    /// </summary>
    private bool Measure(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, out Vec3 centroid, out double radius, out int live)
    {
        live = 0;
        centroid = Vec3.Zero;
        radius = 0.0;

        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                centroid += positions[k];
                live++;
            }
        }

        if (live == 0)
        {
            return false;
        }

        centroid *= 1.0 / live;

        if (!_solver.Contains(in centroid))
        {
            _centroidOutside++;
            return false;
        }

        var meanSquare = 0.0;

        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                meanSquare += (positions[k] - centroid).LengthSquared;
            }
        }

        radius = Math.Sqrt(meanSquare / live);

        return true;
    }

    private void Solve(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, in Vec3 centroid, double radius, int live)
    {
        _clock.Start();

        if (_x.Length < positions.Length)
        {
            _x = new double[positions.Length];
            _y = new double[positions.Length];
            _z = new double[positions.Length];
        }

        var count = 0;

        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                _x[count] = positions[k].X;
                _y[count] = positions[k].Y;
                _z[count] = positions[k].Z;
                count++;
            }
        }

        var (field, report) = _solver.Solve(_x, _y, _z, count, _strength, _softeningSi);

        _field = field;
        _solvedCentroid = centroid;
        _solvedRadius = radius;
        _solvedLive = live;

        // Never less than a cell of the image mesh: nearer a surface than that the image field
        // is not resolved, and a clearance of nothing would ask for a solve at every stage.
        _solvedClearance = Math.Max(_solver.ClearanceAt(in centroid), _solver.Grid.MinimumSpacing);

        Solves++;
        Cycles += report.Cycles;

        if (!report.Converged)
        {
            _unconverged++;
        }

        if (report.Warnings.Count > 0)
        {
            _outsideRange++;
        }

        var largest = 0.0;

        for (var k = 0; k < count; k++)
        {
            largest = Math.Max(largest, field.ElectricFieldAt(new Vec3(_x[k], _y[k], _z[k])).Length);
        }

        LargestImageField = Math.Max(LargestImageField, largest);

        if (radius > 0.0)
        {
            // The field at the surface of a uniform ball of the packet's charge, whose radius
            // is root five-thirds of its RMS radius.
            var ball = _strength * count / ((5.0 / 3.0) * radius * radius);

            LargestRatio = Math.Max(LargestRatio, largest / ball);
        }

        _clock.Stop();
    }
}
