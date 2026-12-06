using System.Globalization;
using Einzel.Core.Model;
using Einzel.Core.Results;

namespace Einzel.Fields.Solved;

/// <summary>
/// Stencil arms that run beside a conductor face lying within the cut links' minimum
/// fraction of their plane of nodes without lying on it, found on a finished mask.
/// </summary>
/// <param name="Arms">Distinct arms, from a free node to a free node, that pass such a face's edge unmet.</param>
/// <param name="Electrode">The conductor at the example.</param>
/// <param name="X">The example's x, in meters: where the arm passes the face's edge.</param>
/// <param name="Y">The example's y, in meters.</param>
/// <param name="Z">The example's z, in meters, or null for a cross-section.</param>
/// <param name="OffsetCells">
/// How far the conductor's surface is from the arm's line where the arm passes it, as a
/// fraction of the finest spacing.
/// </param>
/// <remarks>
/// <para>
/// <b>What a face on a plane of nodes leaves behind once the rounding is out of it.</b> A
/// face lying on a row of nodes - within <see cref="SharedFaceNodes.ToleranceFraction"/> of a
/// cell - is solved as on it: the row's nodes are in the conductor, and an arm along the row
/// from outside ends at the conductor's corner, where the corner is. That much is decided by
/// a tolerance and no longer by the last bit of the face's arithmetic.
/// </para>
/// <para>
/// A face that clears the row by more than that, on the side away from the conductor, is a
/// different mesh, and the difference does not go to zero with the clearance. The row's
/// nodes under the face are free, each held at the conductor's potential by a cut arm of the
/// minimum length (<see cref="CutLinks.MinimumFraction"/> of a cell, whatever the clearance
/// below that). The arm from the last node beyond the corner is not cut - nothing crosses it -
/// so it runs a whole cell to one of those nodes, and the mesh sees the corner up to a cell
/// further out than it is. Measured on a 100 V plate in a grounded box against a mesh sixteen
/// times finer: the node beside the corner is 2.8 V from the fine answer with the face on the
/// row and 7.9 V with it a millionth of a cell clear, and the two differ by 10.7 V. The solved
/// field steps by that as the face leaves the row.
/// </para>
/// <para>
/// <b>Reported for the band in which the mesh does not resolve where the face is.</b> Within
/// a thousandth of a cell of the row the cut links floor the arm, so every clearance in that
/// band is solved as the same mesh, and it is the one on the far side of the step from the
/// face on the row. A face typed as 0.5000005 mm on a mesh whose row is at 0.5 mm is that
/// case, and nothing else says so. Beyond the band the same arms still pass the corner
/// unmet - that is the ordinary first-order error of a corner between grid lines, which
/// every geometry carries and a refinement ladder measures - and the step itself is still
/// there for a study that moves a face across a row; see <c>docs/numerics.md</c>.
/// </para>
/// </remarks>
public sealed record FaceBesideNodePlane(
    int Arms, string Electrode, double X, double Y, double? Z, double OffsetCells)
{
    /// <summary>The warning code this finding is reported under.</summary>
    public const string Code = "mesh.face-beside-node-plane";

    /// <summary>The finding as a warning, to travel with every result computed through it.</summary>
    /// <returns>A qualified warning naming the count, one example, and the fix.</returns>
    public ValidityWarning ToWarning()
    {
        var invariant = CultureInfo.InvariantCulture;

        var at = Z is { } z
            ? string.Create(invariant, $"({X * 1e3:G9}, {Y * 1e3:G9}, {z * 1e3:G9}) mm")
            : string.Create(invariant, $"({X * 1e3:G9}, {Y * 1e3:G9}) mm");

        var arms = Arms == 1
            ? "1 stencil arm runs"
            : string.Create(invariant, $"{Arms} stencil arms run");

        return new ValidityWarning(
            Code,
            string.Create(
                invariant,
                $"{arms} beside a conductor face that lies within {CutLinks.MinimumFraction:G3} of a cell of a plane of mesh nodes "
                + $"without lying on it - for example past the edge of '{Electrode}' at {at}, whose surface is "
                + $"{OffsetCells:G3} of a cell from the arm's line where the arm passes it. The cut links do not resolve a surface "
                + $"nearer a node than {CutLinks.MinimumFraction:G3} of a cell, so the face is solved as though it were that far "
                + $"from the plane, and an arm in the plane passes the face's edge without meeting it and runs on to a node "
                + $"a cell beyond: the mesh sees that edge up to a cell from where it is. With the face on the plane of "
                + $"nodes, or anywhere on the conductor's side of it, the arm ends at the edge, and the solved field differs "
                + $"from this one by a first-order amount - a step, not a slope. Move the face onto the plane of nodes (within "
                + $"{SharedFaceNodes.ToleranceFraction:G3} of a cell, where it is solved as on it) or past it, so that the plane "
                + $"lies inside the conductor - or move the solve domain so that the plane of nodes moves the other way. "
                + $"Moving the face further from the plane on this side silences this warning and keeps the error: every "
                + $"position on this side of the plane, out to the next plane of nodes, is solved with the arm running past "
                + $"the edge, and nothing warns of it beyond {CutLinks.MinimumFraction:G3} of a cell. Do not read a "
                + $"sensitivity off a face moved across a plane of nodes."),
            WarningSeverity.Qualified);
    }

    /// <summary>Every mesh warning of one solve: the shared-face finding and this one.</summary>
    /// <param name="shared">Nodes and arms on a face two conductors share, or null.</param>
    /// <param name="beside">Arms beside a face just off a plane of nodes, or null.</param>
    /// <returns>A list to put on a <see cref="SolveReport"/>.</returns>
    internal static IReadOnlyList<ValidityWarning> Warnings(SharedFaceNodes? shared, FaceBesideNodePlane? beside) =>
        (shared, beside) switch
        {
            (null, null) => [],
            (not null, null) => [shared.ToWarning()],
            (null, not null) => [beside.ToWarning()],
            _ => [shared.ToWarning(), beside.ToWarning()],
        };

    /// <summary>Finds such arms on a cross-section's finest mask.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The finest grid.</param>
    /// <param name="mask">Any finest-level mask of this geometry on this grid.</param>
    /// <returns>What was found, or null when there is none.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// <para>
    /// Every arm from a free node to a free node that the mask left uncut is asked whether a
    /// conductor widened by the floor would have met it part way. One that would is an arm
    /// passing a face that lies within the floor of its line - the face's edge, or a whole
    /// conductor thinner than a cell lying beside the arm with no node anywhere near it.
    /// </para>
    /// <para>
    /// <b>Not only beside a floored link.</b> An earlier version read the mask first and asked
    /// only at nodes with an arm floored at the minimum fraction, which finds a face whose
    /// plane runs under a row of nodes. A strip a third of a cell wide lying a millionth of a
    /// cell beside a column has no node under it and floors nothing, and the arm along the
    /// column still passes it unmet - moved onto the column, the same strip cuts that arm from
    /// both ends. So each electrode's own neighborhood is searched instead, culled by its
    /// bounding box and by the signed distance of the arm's start, which cannot be further
    /// from the surface than an arm's length plus the band if the arm comes within the band.
    /// </para>
    /// <para>
    /// An arm whose widened entry is within twice the band of its far end is the floor itself
    /// - a node within the band of a face, held by a floored link - and is not reported.
    /// </para>
    /// </remarks>
    public static FaceBesideNodePlane? Find(CompiledSolvedField solve, Grid2D grid, DirichletMask mask)
    {
        ArgumentNullException.ThrowIfNull(solve);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(mask);

        var slack = GeometryBuilder.FaceSlack(grid);
        var cuts = mask.Cuts;
        var reach = Math.Max(grid.SpacingX, grid.SpacingY);
        var arms = new HashSet<long>();
        (string Electrode, double X, double Y, double Offset)? example = null;

        foreach (var electrode in solve.Electrodes)
        {
            if (GeometryBuilder.BoundsOf(electrode) is not { } box)
            {
                continue;
            }

            var widest = (CutLinks.MinimumFraction * reach) + slack + reach;
            var (iLo, iHi) = SharedFaceNodes.Range(
                grid.OriginX, grid.SpacingX, grid.CountX, box.MinX - widest, box.MaxX + widest);
            var (jLo, jHi) = SharedFaceNodes.Range(
                grid.OriginY, grid.SpacingY, grid.CountY, box.MinY - widest, box.MaxY + widest);

            for (var j = jLo; j <= jHi; j++)
            {
                for (var i = iLo; i <= iHi; i++)
                {
                    if (mask.IsFixed(i, j)
                        || electrode.SignedDistance(grid.X(i), grid.Y(j)) > widest)
                    {
                        continue;
                    }

                    for (var direction = 0; direction < 4; direction++)
                    {
                        var (pi, pj, length) = direction switch
                        {
                            0 => (i + 1, j, grid.SpacingX),
                            1 => (i - 1, j, grid.SpacingX),
                            2 => (i, j + 1, grid.SpacingY),
                            _ => (i, j - 1, grid.SpacingY),
                        };

                        if (pi < 0 || pj < 0 || pi >= grid.CountX || pj >= grid.CountY || mask.IsFixed(pi, pj)
                            || (cuts is not null && cuts.Fraction(i, j, (StencilDirection)direction) < 1.0))
                        {
                            continue;
                        }

                        // The band across the arm: the floor is a fraction of the spacing
                        // normal to the face, and the arm runs along it.
                        var normal = direction < 2 ? grid.SpacingY : grid.SpacingX;
                        var band = (CutLinks.MinimumFraction * normal) + slack;
                        var (fromX, fromY, toX, toY) = (grid.X(i), grid.Y(j), grid.X(pi), grid.Y(pj));

                        if (electrode.FirstEntry(fromX, fromY, toX, toY, band) is not { } entry
                            || entry <= 0.0
                            || entry >= 1.0 - (2.0 * band / length))
                        {
                            continue;
                        }

                        if (arms.Add((((long)j * grid.CountX) + i) * 4 + direction))
                        {
                            example ??= (
                                electrode.Name,
                                fromX + (entry * (toX - fromX)),
                                fromY + (entry * (toY - fromY)),
                                PassingDistance(electrode, fromX, fromY, toX, toY, entry, band) / grid.MinimumSpacing);
                        }
                    }
                }
            }
        }

        return example is { } e ? new FaceBesideNodePlane(arms.Count, e.Electrode, e.X, e.Y, null, e.Offset) : null;
    }

    /// <summary>Finds such arms on a volume's finest mask.</summary>
    /// <param name="geometry">The geometry.</param>
    /// <param name="grid">The finest grid.</param>
    /// <param name="mask">Any finest-level mask of this geometry on this grid.</param>
    /// <returns>What was found, or null when there is none.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>The volume half of the cross-section's search, with the same rules.</remarks>
    public static FaceBesideNodePlane? Find(Geometry3D geometry, Grid3D grid, DirichletMask3D mask)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(mask);

        var slack = GeometryBuilder3D.FaceSlack(grid);
        var cuts = mask.Cuts;
        var reach = Math.Max(grid.SpacingX, Math.Max(grid.SpacingY, grid.SpacingZ));
        var widest = (CutLinks3D.MinimumFraction * reach) + slack + reach;
        var arms = new HashSet<long>();
        (string Electrode, double X, double Y, double Z, double Offset)? example = null;

        Span<double> spacing = [grid.SpacingX, grid.SpacingY, grid.SpacingZ];
        Span<int> step = stackalloc int[3];

        foreach (var electrode in geometry.Electrodes)
        {
            var (minX, minY, minZ, maxX, maxY, maxZ) = electrode.Bounds;
            var (iLo, iHi) = SharedFaceNodes.Range(grid.OriginX, grid.SpacingX, grid.CountX, minX - widest, maxX + widest);
            var (jLo, jHi) = SharedFaceNodes.Range(grid.OriginY, grid.SpacingY, grid.CountY, minY - widest, maxY + widest);
            var (kLo, kHi) = SharedFaceNodes.Range(grid.OriginZ, grid.SpacingZ, grid.CountZ, minZ - widest, maxZ + widest);

            for (var k = kLo; k <= kHi; k++)
            {
                for (var j = jLo; j <= jHi; j++)
                {
                    for (var i = iLo; i <= iHi; i++)
                    {
                        if (mask.IsFixed(i, j, k)
                            || electrode.SignedDistance(grid.X(i), grid.Y(j), grid.Z(k)) > widest)
                        {
                            continue;
                        }

                        for (var arm = 0; arm < 6; arm++)
                        {
                            // Arms come in pairs along x, y, z, in that order.
                            var axis = arm / 2;
                            step.Clear();
                            step[axis] = arm % 2 == 0 ? 1 : -1;

                            var (pi, pj, pk) = (i + step[0], j + step[1], k + step[2]);

                            if (pi < 0 || pj < 0 || pk < 0
                                || pi >= grid.CountX || pj >= grid.CountY || pk >= grid.CountZ
                                || mask.IsFixed(pi, pj, pk)
                                || (cuts is not null && cuts.Fraction(i, j, k, (Arm3D)arm, out _) < 1.0))
                            {
                                continue;
                            }

                            // The face may lie across either of the two other axes; the
                            // band is the wider of their floors.
                            var normal = Math.Max(spacing[(axis + 1) % 3], spacing[(axis + 2) % 3]);
                            var band = (CutLinks3D.MinimumFraction * normal) + slack;
                            var (fromX, fromY, fromZ) = (grid.X(i), grid.Y(j), grid.Z(k));
                            var (toX, toY, toZ) = (grid.X(pi), grid.Y(pj), grid.Z(pk));

                            if (electrode.FirstEntry(fromX, fromY, fromZ, toX, toY, toZ, band) is not { } entry
                                || entry <= 0.0
                                || entry >= 1.0 - (2.0 * band / spacing[axis]))
                            {
                                continue;
                            }

                            if (arms.Add((grid.Index(i, j, k) * 6L) + arm))
                            {
                                var (x, y, z) = (
                                    fromX + (entry * (toX - fromX)),
                                    fromY + (entry * (toY - fromY)),
                                    fromZ + (entry * (toZ - fromZ)));

                                example ??= (
                                    electrode.Name,
                                    x,
                                    y,
                                    z,
                                    PassingDistance(electrode, fromX, fromY, fromZ, toX, toY, toZ, entry, band)
                                        / grid.MinimumSpacing);
                            }
                        }
                    }
                }
            }
        }

        return example is { } e ? new FaceBesideNodePlane(arms.Count, e.Electrode, e.X, e.Y, e.Z, e.Offset) : null;
    }

    /// <summary>
    /// Where along an arm to measure how far the surface is from its line: the middle of the
    /// stretch the widened conductor occupies, between the entry from each end. For a face
    /// lying beside the arm that is the face's clearance from the plane of nodes.
    /// </summary>
    private static double PassingDistance(
        CompiledElectrode electrode, double fromX, double fromY, double toX, double toY, double entry, double band)
    {
        var at = Passing(entry, electrode.FirstEntry(toX, toY, fromX, fromY, band));

        return electrode.SignedDistance(fromX + (at * (toX - fromX)), fromY + (at * (toY - fromY)));
    }

    /// <summary>The volume half of the same measurement.</summary>
    private static double PassingDistance(
        CompiledElectrode3D electrode,
        double fromX,
        double fromY,
        double fromZ,
        double toX,
        double toY,
        double toZ,
        double entry,
        double band)
    {
        var at = Passing(entry, electrode.FirstEntry(toX, toY, toZ, fromX, fromY, fromZ, band));

        return electrode.SignedDistance(
            fromX + (at * (toX - fromX)), fromY + (at * (toY - fromY)), fromZ + (at * (toZ - fromZ)));
    }

    /// <summary>The middle of the stretch between the entries from the two ends.</summary>
    private static double Passing(double entry, double? fromTheOtherEnd) =>
        0.5 * (entry + (1.0 - Math.Clamp(fromTheOtherEnd ?? 0.0, 0.0, 1.0)));
}
