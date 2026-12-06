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
/// How far the conductor's surface is from the node the arm ends on, as a fraction of the
/// finest spacing.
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
                + $"{OffsetCells:G3} of a cell from the node the arm ends on. The cut links do not resolve a surface "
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
    /// Reads the mask before it asks the geometry anything: only a free node with an arm
    /// floored at the minimum fraction can have a face that near it, and a mask with no such
    /// arm is answered from one number. For each such node, the arms that arrive at it along
    /// the face - from a free neighbor, uncut - are asked whether a conductor widened by the
    /// floor would have met them part way. One that would is an arm passing a face's edge.
    /// </remarks>
    public static FaceBesideNodePlane? Find(CompiledSolvedField solve, Grid2D grid, DirichletMask mask)
    {
        ArgumentNullException.ThrowIfNull(solve);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(mask);

        if (mask.Cuts is not { } cuts || cuts.SmallestFraction > CutLinks.MinimumFraction)
        {
            return null;
        }

        var slack = GeometryBuilder.FaceSlack(grid);
        var arms = new HashSet<long>();
        (string Electrode, double X, double Y, double Offset)? example = null;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                if (mask.IsFixed(i, j))
                {
                    continue;
                }

                for (var direction = 0; direction < 4; direction++)
                {
                    if (cuts.Fraction(i, j, (StencilDirection)direction) > CutLinks.MinimumFraction)
                    {
                        continue;
                    }

                    // The face is along x when the floored arm points along y, and the other
                    // way round; the arms that run beside it arrive along the face.
                    var alongX = direction >= 2;
                    var band = (CutLinks.MinimumFraction * (alongX ? grid.SpacingY : grid.SpacingX)) + slack;

                    for (var side = -1; side <= 1; side += 2)
                    {
                        var (pi, pj) = alongX ? (i + side, j) : (i, j + side);

                        if (pi < 0 || pj < 0 || pi >= grid.CountX || pj >= grid.CountY || mask.IsFixed(pi, pj))
                        {
                            continue;
                        }

                        // From the neighbor back to this node.
                        var back = alongX
                            ? (side < 0 ? StencilDirection.East : StencilDirection.West)
                            : (side < 0 ? StencilDirection.North : StencilDirection.South);

                        if (cuts.Fraction(pi, pj, back) < 1.0)
                        {
                            continue;
                        }

                        var (fromX, fromY, toX, toY) = (grid.X(pi), grid.Y(pj), grid.X(i), grid.Y(j));

                        for (var at = 0; at < solve.Electrodes.Count; at++)
                        {
                            var electrode = solve.Electrodes[at];

                            if (electrode.FirstEntry(fromX, fromY, toX, toY, band) is not { } entry
                                || entry <= 0.0
                                || entry >= 1.0 - SharedFaceNodes.ToleranceFraction)
                            {
                                continue;
                            }

                            if (arms.Add((((long)pj * grid.CountX) + pi) * 4 + (int)back))
                            {
                                example ??= (
                                    electrode.Name,
                                    fromX + (entry * (toX - fromX)),
                                    fromY + (entry * (toY - fromY)),
                                    electrode.SignedDistance(toX, toY) / grid.MinimumSpacing);
                            }

                            break;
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

        if (mask.Cuts is not { } cuts || cuts.SmallestFraction > CutLinks3D.MinimumFraction)
        {
            return null;
        }

        var slack = GeometryBuilder3D.FaceSlack(grid);
        var arms = new HashSet<long>();
        (string Electrode, double X, double Y, double Z, double Offset)? example = null;

        Span<double> spacing = [grid.SpacingX, grid.SpacingY, grid.SpacingZ];
        Span<int> step = stackalloc int[3];

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    if (mask.IsFixed(i, j, k) || cuts.CutArms(i, j, k) == 0)
                    {
                        continue;
                    }

                    for (var arm = 0; arm < 6; arm++)
                    {
                        if (cuts.Fraction(i, j, k, (Arm3D)arm, out _) > CutLinks3D.MinimumFraction)
                        {
                            continue;
                        }

                        // Arms come in pairs along x, y, z, in that order.
                        var normal = arm / 2;
                        var band = (CutLinks3D.MinimumFraction * spacing[normal]) + slack;

                        for (var axis = 0; axis < 3; axis++)
                        {
                            if (axis == normal)
                            {
                                continue;
                            }

                            for (var side = -1; side <= 1; side += 2)
                            {
                                step.Clear();
                                step[axis] = side;

                                var (pi, pj, pk) = (i + step[0], j + step[1], k + step[2]);

                                if (pi < 0 || pj < 0 || pk < 0
                                    || pi >= grid.CountX || pj >= grid.CountY || pk >= grid.CountZ
                                    || mask.IsFixed(pi, pj, pk))
                                {
                                    continue;
                                }

                                // From the neighbor back to this node: the positive arm of
                                // the axis when the neighbor is on its negative side.
                                var back = (Arm3D)((2 * axis) + (side < 0 ? 0 : 1));

                                if (cuts.Fraction(pi, pj, pk, back, out _) < 1.0)
                                {
                                    continue;
                                }

                                var (fromX, fromY, fromZ) = (grid.X(pi), grid.Y(pj), grid.Z(pk));
                                var (toX, toY, toZ) = (grid.X(i), grid.Y(j), grid.Z(k));

                                for (var at = 0; at < geometry.Electrodes.Count; at++)
                                {
                                    var electrode = geometry.Electrodes[at];

                                    if (electrode.FirstEntry(fromX, fromY, fromZ, toX, toY, toZ, band) is not { } entry
                                        || entry <= 0.0
                                        || entry >= 1.0 - SharedFaceNodes.ToleranceFraction)
                                    {
                                        continue;
                                    }

                                    if (arms.Add((grid.Index(pi, pj, pk) * 6L) + (int)back))
                                    {
                                        example ??= (
                                            electrode.Name,
                                            fromX + (entry * (toX - fromX)),
                                            fromY + (entry * (toY - fromY)),
                                            fromZ + (entry * (toZ - fromZ)),
                                            electrode.SignedDistance(toX, toY, toZ) / grid.MinimumSpacing);
                                    }

                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }

        return example is { } e ? new FaceBesideNodePlane(arms.Count, e.Electrode, e.X, e.Y, e.Z, e.Offset) : null;
    }
}
