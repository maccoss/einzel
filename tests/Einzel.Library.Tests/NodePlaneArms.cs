using System.Globalization;

using Einzel.Core.Model;
using Einzel.Fields.Solved;

namespace Einzel.Library.Tests;

/// <summary>
/// The stencil arms of a finished mask that lie in the plane of a conductor's face and end at
/// that face's edge, and the faces they lie in.
/// </summary>
/// <param name="Arms">Arms in the plane of a free face: metal on one side of it at most.</param>
/// <param name="SeamArms">
/// Arms in the plane of a face with metal on both sides - a rod written as two halves - which
/// is a seam inside a conductor rather than a surface.
/// </param>
/// <param name="EdgeArms">Arms in a face lying in a face of the solve domain.</param>
/// <param name="Faces">Each free face, as the electrode, the plane and how many arms end at its edge.</param>
/// <remarks>
/// <para>
/// <b>Counted from the mask, by asking each electrode two things it already answers</b> - its
/// signed distance and where a segment first enters it - so nothing here switches on a shape
/// and a primitive added to the format is surveyed the day it compiles. An arm is one of
/// these when it runs from a free node to a fixed one, the fixed one is on a conductor's
/// surface, the arm first meets that conductor part way along, and from there to the node it
/// runs in the surface. That is an arm along a line of nodes a face lies on, arriving from
/// beside the conductor: the arm the mesh decided by the last bit of a comparison before the
/// face slack, and the one that still steps when the face clears the line of nodes.
/// </para>
/// <para>
/// A face whose two ends both land on nodes has no such arm - the arm from outside ends on
/// the corner node itself, cut or not - and neither has a face that spans its domain.
/// </para>
/// </remarks>
internal sealed record NodePlaneArms(int Arms, int SeamArms, int EdgeArms, IReadOnlyDictionary<string, int> Faces)
{
    private static readonly (int Di, int Dj)[] PlaneSteps = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private static readonly (int Di, int Dj, int Dk)[] VolumeSteps =
        [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

    /// <summary>Surveys a cross-section's finest mask.</summary>
    public static NodePlaneArms Of(CompiledSolvedField solve, Grid2D grid, DirichletMask mask)
    {
        var slack = GeometryBuilder.FaceSlack(grid);
        var probe = 1e-6 * grid.MinimumSpacing;
        var faces = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var (arms, seams, edges) = (0, 0, 0);

        bool InMetal(double x, double y) => solve.Electrodes.Any(e => e.SignedDistance(x, y) < -0.5 * probe);

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                if (mask.IsFixed(i, j))
                {
                    continue;
                }

                var (x, y) = (grid.X(i), grid.Y(j));

                foreach (var (di, dj) in PlaneSteps)
                {
                    var (ni, nj) = (i + di, j + dj);

                    if (ni < 0 || nj < 0 || ni >= grid.CountX || nj >= grid.CountY || !mask.IsFixed(ni, nj))
                    {
                        continue;
                    }

                    var (nx, ny) = (grid.X(ni), grid.Y(nj));

                    foreach (var electrode in solve.Electrodes)
                    {
                        if (Math.Abs(electrode.SignedDistance(nx, ny)) > slack
                            || electrode.FirstEntry(x, y, nx, ny, slack) is not { } entry
                            || entry <= 0.0
                            || entry >= 1.0 - SharedFaceNodes.ToleranceFraction)
                        {
                            continue;
                        }

                        var middle = 0.5 * (entry + 1.0);
                        var (mx, my) = (x + (middle * (nx - x)), y + (middle * (ny - y)));

                        if (Math.Abs(electrode.SignedDistance(mx, my)) > slack)
                        {
                            continue;
                        }

                        // The face is along the arm, so its normal is the other axis.
                        var alongX = di != 0;
                        var (px, py) = alongX ? (0.0, probe) : (probe, 0.0);

                        if (alongX ? (j == 0 || j == grid.CountY - 1) : (i == 0 || i == grid.CountX - 1))
                        {
                            edges++;
                        }
                        else if (InMetal(mx + px, my + py) && InMetal(mx - px, my - py))
                        {
                            seams++;
                        }
                        else
                        {
                            arms++;

                            var key = string.Create(
                                CultureInfo.InvariantCulture,
                                $"{electrode.Name} {(alongX ? "y" : "x")} = {(alongX ? y : x) * 1e3:0.######} mm");

                            faces[key] = faces.GetValueOrDefault(key) + 1;
                        }

                        break;
                    }
                }
            }
        }

        return new NodePlaneArms(arms, seams, edges, faces);
    }

    /// <summary>Surveys a volume's finest mask.</summary>
    public static NodePlaneArms Of(Geometry3D geometry, Grid3D grid, DirichletMask3D mask)
    {
        var slack = GeometryBuilder3D.FaceSlack(grid);
        var probe = 1e-6 * grid.MinimumSpacing;
        var faces = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var (arms, seams, edges) = (0, 0, 0);

        var electrodes = geometry.Electrodes;
        var bounds = electrodes.Select(e => e.Bounds).ToArray();

        bool InMetal(double x, double y, double z)
        {
            for (var at = 0; at < electrodes.Count; at++)
            {
                var b = bounds[at];

                if (x >= b.MinX && x <= b.MaxX && y >= b.MinY && y <= b.MaxY && z >= b.MinZ && z <= b.MaxZ
                    && electrodes[at].SignedDistance(x, y, z) < -0.5 * probe)
                {
                    return true;
                }
            }

            return false;
        }

        Span<int> counts = [grid.CountX, grid.CountY, grid.CountZ];
        Span<int> at3 = stackalloc int[3];
        Span<double> point = stackalloc double[3];
        string[] axisName = ["x", "y", "z"];

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    if (mask.IsFixed(i, j, k))
                    {
                        continue;
                    }

                    var (x, y, z) = (grid.X(i), grid.Y(j), grid.Z(k));

                    for (var step = 0; step < 6; step++)
                    {
                        var (di, dj, dk) = VolumeSteps[step];
                        var (ni, nj, nk) = (i + di, j + dj, k + dk);

                        if (ni < 0 || nj < 0 || nk < 0
                            || ni >= grid.CountX || nj >= grid.CountY || nk >= grid.CountZ
                            || !mask.IsFixed(ni, nj, nk))
                        {
                            continue;
                        }

                        var (nx, ny, nz) = (grid.X(ni), grid.Y(nj), grid.Z(nk));

                        for (var e = 0; e < electrodes.Count; e++)
                        {
                            var b = bounds[e];

                            if (nx < b.MinX - slack || nx > b.MaxX + slack
                                || ny < b.MinY - slack || ny > b.MaxY + slack
                                || nz < b.MinZ - slack || nz > b.MaxZ + slack)
                            {
                                continue;
                            }

                            var electrode = electrodes[e];

                            if (Math.Abs(electrode.SignedDistance(nx, ny, nz)) > slack
                                || electrode.FirstEntry(x, y, z, nx, ny, nz, slack) is not { } entry
                                || entry <= 0.0
                                || entry >= 1.0 - SharedFaceNodes.ToleranceFraction)
                            {
                                continue;
                            }

                            var middle = 0.5 * (entry + 1.0);
                            var (mx, my, mz) = (x + (middle * (nx - x)), y + (middle * (ny - y)), z + (middle * (nz - z)));

                            if (Math.Abs(electrode.SignedDistance(mx, my, mz)) > slack)
                            {
                                continue;
                            }

                            // The face's normal is whichever axis across the arm leaves this
                            // conductor's surface a probe away; along the other one the point
                            // stays in the face.
                            var along = step / 2;
                            var normal = -1;

                            for (var axis = 0; axis < 3 && normal < 0; axis++)
                            {
                                if (axis == along)
                                {
                                    continue;
                                }

                                for (var side = -1; side <= 1 && normal < 0; side += 2)
                                {
                                    point[0] = mx;
                                    point[1] = my;
                                    point[2] = mz;
                                    point[axis] += side * probe;

                                    if (Math.Abs(electrode.SignedDistance(point[0], point[1], point[2])) > 0.5 * probe)
                                    {
                                        normal = axis;
                                    }
                                }
                            }

                            if (normal < 0)
                            {
                                continue;
                            }

                            at3[0] = i;
                            at3[1] = j;
                            at3[2] = k;

                            point[0] = mx;
                            point[1] = my;
                            point[2] = mz;

                            var plane = point[normal];

                            point[normal] = plane + probe;
                            var above = InMetal(point[0], point[1], point[2]);
                            point[normal] = plane - probe;
                            var below = InMetal(point[0], point[1], point[2]);

                            if (at3[normal] == 0 || at3[normal] == counts[normal] - 1)
                            {
                                edges++;
                            }
                            else if (above && below)
                            {
                                seams++;
                            }
                            else
                            {
                                arms++;

                                var key = string.Create(
                                    CultureInfo.InvariantCulture,
                                    $"{electrode.Name} {axisName[normal]} = {plane * 1e3:0.######} mm");

                                faces[key] = faces.GetValueOrDefault(key) + 1;
                            }

                            break;
                        }
                    }
                }
            }
        }

        return new NodePlaneArms(arms, seams, edges, faces);
    }
}
