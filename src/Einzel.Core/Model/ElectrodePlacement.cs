namespace Einzel.Core.Model;

/// <summary>
/// Whether two compiled electrodes put the same metal in the same place, whatever each holds.
/// </summary>
/// <remarks>
/// <para>
/// Asked in two places for one reason. A sequence may change what an electrode holds and not
/// where it is, so the validator refuses a stage that moves one; and a session that has
/// already meshed a geometry may mesh it again only if it has moved, so a redraw after a
/// voltage edit asks the same question of the geometry it holds. One definition, so the two
/// cannot come to disagree about what "moved" means.
/// </para>
/// <para>
/// Exact, number for number, and conservative by construction: everything that places metal
/// is compared and nothing is compared to a tolerance, so two electrodes this calls the same
/// rasterize to the same nodes and cut the same arms, and any doubt is a difference. A part
/// read from a file is the same part only while it is the same surface object, which the
/// reader hands out again for a file whose bytes have not changed.
/// </para>
/// <para>
/// <b>An edge profile is not covered.</b> A printed board is the edge of its solve and what
/// it holds along that edge is its profile; neither is compared here, and a caller for whom
/// that matters must exclude profiles itself.
/// </para>
/// </remarks>
public static class ElectrodePlacement
{
    /// <summary>Whether two compiled cross-section shapes are the same shape in the same place, holes included.</summary>
    /// <param name="a">One electrode.</param>
    /// <param name="b">The other.</param>
    /// <returns>Whether every number that places their metal is equal.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool Same(CompiledElectrode a, CompiledElectrode b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (a.Shape != b.Shape
            || a.MinX != b.MinX || a.MaxX != b.MaxX
            || a.MinY != b.MinY || a.MaxY != b.MaxY
            || a.CenterX != b.CenterX || a.CenterY != b.CenterY || a.Radius != b.Radius
            || !a.Vertices.SequenceEqual(b.Vertices)
            || a.Holes.Count != b.Holes.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Holes.Count; i++)
        {
            if (!Same(a.Holes[i], b.Holes[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether two compiled volume electrodes are the same shape in the same place, holes included.</summary>
    /// <param name="a">One electrode.</param>
    /// <param name="b">The other.</param>
    /// <returns>Whether every number that places their metal is equal.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// Every number that places metal: the shape's own, how a box is turned, how far an
    /// outline is swept, where and how large and which way round a part read from a file
    /// sits, and each hole by the same test.
    /// </remarks>
    public static bool Same(CompiledElectrode3D a, CompiledElectrode3D b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (a.Shape != b.Shape || a.Axis != b.Axis
            || a.MinX != b.MinX || a.MaxX != b.MaxX
            || a.MinY != b.MinY || a.MaxY != b.MaxY
            || a.MinZ != b.MinZ || a.MaxZ != b.MaxZ
            || a.CenterX != b.CenterX || a.CenterY != b.CenterY || a.CenterZ != b.CenterZ
            || a.Radius != b.Radius || a.Lower != b.Lower || a.Upper != b.Upper
            || a.TiltAxis != b.TiltAxis || a.TiltHalfTurns != b.TiltHalfTurns
            || a.FromHalfTurns != b.FromHalfTurns || a.ToHalfTurns != b.ToHalfTurns
            || !ReferenceEquals(a.Mesh, b.Mesh)
            || a.OffsetX != b.OffsetX || a.OffsetY != b.OffsetY || a.OffsetZ != b.OffsetZ
            || a.Scale != b.Scale || a.Turn != b.Turn || a.TurnedWith != b.TurnedWith
            || !a.Vertices.SequenceEqual(b.Vertices)
            || a.Holes.Count != b.Holes.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Holes.Count; i++)
        {
            if (!Same(a.Holes[i], b.Holes[i]))
            {
                return false;
            }
        }

        return true;
    }
}
