namespace Einzel.Core.Geometry;

/// <summary>
/// A rotation about the origin, as the nine numbers of its matrix: how a part read from a
/// file is turned before it is put in place.
/// </summary>
/// <remarks>
/// <para>
/// <b>Built from half turns about the coordinate axes</b>, one after another, and never from
/// an angle in radians. <c>double.CosPi</c> is exact at every quarter turn, so a part turned a
/// quarter or a half turn has entries that are exactly 0 and 1 and its flat faces stay on the
/// planes they were written on. <c>Math.Cos(Math.PI / 2)</c> is 6.1e-17, which would tip
/// every such face by a rounding.
/// </para>
/// <para>
/// A value type compared entry by entry, so two electrodes turned alike are known to be, and
/// a stage that turns one differently is seen to.
/// </para>
/// </remarks>
/// <param name="Xx">Row x, column x.</param>
/// <param name="Xy">Row x, column y.</param>
/// <param name="Xz">Row x, column z.</param>
/// <param name="Yx">Row y, column x.</param>
/// <param name="Yy">Row y, column y.</param>
/// <param name="Yz">Row y, column z.</param>
/// <param name="Zx">Row z, column x.</param>
/// <param name="Zy">Row z, column y.</param>
/// <param name="Zz">Row z, column z.</param>
public readonly record struct Rotation3(
    double Xx, double Xy, double Xz,
    double Yx, double Yy, double Yz,
    double Zx, double Zy, double Zz)
{
    /// <summary>No rotation at all.</summary>
    public static Rotation3 Identity { get; } = new(1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0);

    /// <summary>Whether this is exactly no rotation.</summary>
    public bool IsIdentity => this == Identity;

    /// <summary>Whether this is no rotation but for rounding, as turns about two axes and back again leave it.</summary>
    public bool IsNone =>
        Math.Abs(Xx - 1.0) + Math.Abs(Yy - 1.0) + Math.Abs(Zz - 1.0)
            + Math.Abs(Xy) + Math.Abs(Xz) + Math.Abs(Yx) + Math.Abs(Yz) + Math.Abs(Zx) + Math.Abs(Zy) < 1e-12;

    /// <summary>
    /// A rotation about one coordinate axis, counterclockwise seen looking back along that
    /// axis toward the origin, by a number of half turns: 0.5 is a right angle.
    /// </summary>
    /// <param name="axis">0 for x, 1 for y, 2 for z.</param>
    /// <param name="halfTurns">The angle in half turns.</param>
    public static Rotation3 About(int axis, double halfTurns)
    {
        var cos = double.CosPi(halfTurns);
        var sin = double.SinPi(halfTurns);

        return axis switch
        {
            0 => new Rotation3(1.0, 0.0, 0.0, 0.0, cos, -sin, 0.0, sin, cos),
            1 => new Rotation3(cos, 0.0, sin, 0.0, 1.0, 0.0, -sin, 0.0, cos),
            2 => new Rotation3(cos, -sin, 0.0, sin, cos, 0.0, 0.0, 0.0, 1.0),
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "an axis is 0 for x, 1 for y or 2 for z"),
        };
    }

    /// <summary>This rotation followed by another: what a point is put through first is this one.</summary>
    /// <param name="next">The rotation applied after this one.</param>
    public Rotation3 Then(in Rotation3 next) => new(
        (next.Xx * Xx) + (next.Xy * Yx) + (next.Xz * Zx),
        (next.Xx * Xy) + (next.Xy * Yy) + (next.Xz * Zy),
        (next.Xx * Xz) + (next.Xy * Yz) + (next.Xz * Zz),
        (next.Yx * Xx) + (next.Yy * Yx) + (next.Yz * Zx),
        (next.Yx * Xy) + (next.Yy * Yy) + (next.Yz * Zy),
        (next.Yx * Xz) + (next.Yy * Yz) + (next.Yz * Zz),
        (next.Zx * Xx) + (next.Zy * Yx) + (next.Zz * Zx),
        (next.Zx * Xy) + (next.Zy * Yy) + (next.Zz * Zy),
        (next.Zx * Xz) + (next.Zy * Yz) + (next.Zz * Zz));

    /// <summary>The point turned.</summary>
    /// <param name="x">The point's x.</param>
    /// <param name="y">The point's y.</param>
    /// <param name="z">The point's z.</param>
    public (double X, double Y, double Z) Apply(double x, double y, double z) => (
        (Xx * x) + (Xy * y) + (Xz * z),
        (Yx * x) + (Yy * y) + (Yz * z),
        (Zx * x) + (Zy * y) + (Zz * z));

    /// <summary>The point turned back: the transpose applied, which for a rotation is its inverse.</summary>
    /// <param name="x">The point's x.</param>
    /// <param name="y">The point's y.</param>
    /// <param name="z">The point's z.</param>
    public (double X, double Y, double Z) Undo(double x, double y, double z) => (
        (Xx * x) + (Yx * y) + (Zx * z),
        (Xy * x) + (Yy * y) + (Zy * z),
        (Xz * x) + (Yz * y) + (Zz * z));
}
