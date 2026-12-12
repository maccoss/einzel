using System.Runtime.CompilerServices;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;

namespace Einzel.Fields.Magnetic;

/// <summary>
/// A magnetic flux density interpolated between samples on a regular grid: a field map read
/// from a file.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each component through the tricubic interpolant a solved potential is read with</b>
/// (ACC-3: nothing trilinear on a trajectory path). B is then continuous with continuous
/// first derivatives across every cell face, so an ion crossing the map takes no kick a cell.
/// The interpolant is Catmull-Rom: it reproduces a field that is at most quadratic along
/// each axis exactly in a cell with a whole stencil, and its error for a smooth field falls
/// as the cube of the spacing there. In the outermost cell of the map its stencil reaches a
/// node the file does not have, which is continued in a straight line from the last two: a
/// linear field is still exact there, and the error falls as the square of the spacing.
/// </para>
/// <para>
/// <b>This is the smooth field of the samples, and has no edge of its own.</b> Asked outside
/// the grid it continues the outermost cell. The hard edge at the file's box - zero outside -
/// is <see cref="BoundedMagneticField"/> around this, which is what declares the box's
/// faces to the integrator as a jump to land on. <see cref="Bounded"/> builds the pair.
/// </para>
/// <para>
/// Interpolating the three components separately does not keep the divergence of the
/// interpolated field at zero between nodes, even where the samples are of a field whose
/// divergence is zero. Nothing here needs it to be: the force is <c>q v x B</c> at a point.
/// </para>
/// </remarks>
public sealed class SampledMagneticField : IMagneticField
{
    // Built once a map: a study compiles its model once an evaluation and every evaluation
    // holds the same samples, and copying three arrays of a million nodes into grids each
    // time would be most of a cheap evaluation.
    private static readonly ConditionalWeakTable<ImportedFluxDensity, SampledMagneticField> Built = new();

    private readonly TricubicInterpolant _bx;
    private readonly TricubicInterpolant _by;
    private readonly TricubicInterpolant _bz;
    private readonly Vec3 _offset;

    private SampledMagneticField(
        TricubicInterpolant bx, TricubicInterpolant by, TricubicInterpolant bz, Vec3 offset, double bound)
    {
        _bx = bx;
        _by = by;
        _bz = bz;
        _offset = offset;
        MaximumFluxDensity = bound;
    }

    /// <summary>Builds the field of a map in the file's own frame.</summary>
    /// <param name="samples">The samples, in tesla.</param>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is null.</exception>
    public SampledMagneticField(ImportedFluxDensity samples)
        : this(Component(samples, s => s.Bx), Component(samples, s => s.By), Component(samples, s => s.Bz),
            Vec3.Zero, Bound(samples))
    {
    }

    /// <summary>The field of a map with the file's origin put at an offset, zero outside the map's box.</summary>
    /// <param name="samples">The samples, in tesla.</param>
    /// <param name="offset">Where the file's origin is put, in meters.</param>
    /// <returns>The hard-edged field.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is null.</exception>
    public static BoundedMagneticField Bounded(ImportedFluxDensity samples, Vec3 offset)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var atOrigin = Built.GetValue(samples, static s => new SampledMagneticField(s));

        var placed = offset == Vec3.Zero
            ? atOrigin
            : new SampledMagneticField(atOrigin._bx, atOrigin._by, atOrigin._bz, offset, atOrigin.MaximumFluxDensity);

        return new BoundedMagneticField(placed, samples.Box(offset));
    }

    /// <inheritdoc />
    public Vec3 MagneticFieldAt(in Vec3 position)
    {
        var x = position.X - _offset.X;
        var y = position.Y - _offset.Y;
        var z = position.Z - _offset.Z;

        return new Vec3(_bx.Value(x, y, z), _by.Value(x, y, z), _bz.Value(x, y, z));
    }

    /// <inheritdoc />
    /// <remarks>
    /// A bound and not the peak: the largest sample, times the most the interpolant can stand
    /// above its nodes (a quarter along each axis, and a continued node outside the grid up to
    /// three times the largest inside it). Zero exactly when every sample is zero, which is
    /// what a field that acts nowhere is asked by.
    /// </remarks>
    public double MaximumFluxDensity { get; }

    /// <inheritdoc />
    /// <remarks>None: the interpolated field is smooth. The box around it is the jump.</remarks>
    public int MagneticDiscontinuityMembers => 0;

    /// <inheritdoc />
    /// <remarks>Zero unless every sample is zero: a map acts everywhere inside its box.</remarks>
    public double MagnetFreeRunLength(in Vec3 position, in Vec3 direction) =>
        MaximumFluxDensity > 0.0 ? 0.0 : double.PositiveInfinity;

    private static double Bound(ImportedFluxDensity samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        const double PerAxis = 3.0 * 1.25;
        return samples.PeakTesla * PerAxis * PerAxis * PerAxis;
    }

    private static TricubicInterpolant Component(ImportedFluxDensity samples, Func<ImportedFluxDensity, double[]> pick)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var grid = new Grid3D(
            samples.Origin.X, samples.Origin.Y, samples.Origin.Z,
            samples.Spacing.X, samples.Spacing.Y, samples.Spacing.Z,
            samples.CountX, samples.CountY, samples.CountZ);

        // Every face is the end of the data, so the node beyond it continues the last two in
        // a straight line (the Dirichlet rule of a solved field's edge): a mirror there would
        // flatten a field that is still changing at the edge of the map.
        var field = new ScalarField3D(grid);
        pick(samples).CopyTo(field.Values);

        return new TricubicInterpolant(field);
    }
}
