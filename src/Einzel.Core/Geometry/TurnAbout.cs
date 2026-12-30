namespace Einzel.Core.Geometry;

/// <summary>A turn about a point: where something is once what it belongs to has been turned.</summary>
/// <param name="Turn">How it is turned.</param>
/// <param name="X">The x of the point that stays where it is, in meters.</param>
/// <param name="Y">Its y.</param>
/// <param name="Z">Its z.</param>
public readonly record struct TurnAbout(Rotation3 Turn, double X, double Y, double Z)
{
    /// <summary>Where a point goes.</summary>
    /// <param name="x">Its x, in meters.</param>
    /// <param name="y">Its y.</param>
    /// <param name="z">Its z.</param>
    /// <returns>The place it is turned to.</returns>
    public (double X, double Y, double Z) Apply(double x, double y, double z)
    {
        var (dx, dy, dz) = Turn.Apply(x - X, y - Y, z - Z);

        return (X + dx, Y + dy, Z + dz);
    }

    /// <summary>Where a point was before the turn.</summary>
    /// <param name="x">Its x, in meters.</param>
    /// <param name="y">Its y.</param>
    /// <param name="z">Its z.</param>
    /// <returns>The place that is turned to it.</returns>
    public (double X, double Y, double Z) Undo(double x, double y, double z)
    {
        var (dx, dy, dz) = Turn.Undo(x - X, y - Y, z - Z);

        return (X + dx, Y + dy, Z + dz);
    }

    /// <summary>The smallest box along the axes that holds a box once it is turned.</summary>
    /// <param name="box">The box, in meters.</param>
    /// <returns>The box round it.</returns>
    public (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Round(
        (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) box)
    {
        var (x, y, z) = Apply(0.5 * (box.MinX + box.MaxX), 0.5 * (box.MinY + box.MaxY), 0.5 * (box.MinZ + box.MaxZ));
        var (hx, hy, hz) = (0.5 * (box.MaxX - box.MinX), 0.5 * (box.MaxY - box.MinY), 0.5 * (box.MaxZ - box.MinZ));
        var wide = (Math.Abs(Turn.Xx) * hx) + (Math.Abs(Turn.Xy) * hy) + (Math.Abs(Turn.Xz) * hz);
        var high = (Math.Abs(Turn.Yx) * hx) + (Math.Abs(Turn.Yy) * hy) + (Math.Abs(Turn.Yz) * hz);
        var deep = (Math.Abs(Turn.Zx) * hx) + (Math.Abs(Turn.Zy) * hy) + (Math.Abs(Turn.Zz) * hz);

        return (x - wide, y - high, z - deep, x + wide, y + high, z + deep);
    }
}
