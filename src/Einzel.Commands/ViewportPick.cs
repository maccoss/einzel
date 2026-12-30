using System.Buffers;

namespace Einzel.Commands;

/// <summary>The point of the instrument under a point of the picture.</summary>
/// <param name="PointMm">The point, in millimeters, in the model's frame.</param>
/// <param name="OnSurface">
/// Whether a drawn surface is under the point. Where none is, the point is on the line of
/// sight through it, at the depth of whatever is drawn nearest to it on screen.
/// </param>
/// <param name="Layer">The layer the surface belongs to, or null where none was hit.</param>
/// <param name="Mesh">Which of that layer's meshes was hit, or minus one.</param>
public sealed record PickedPoint((double X, double Y, double Z) PointMm, bool OnSurface, string? Layer, int Mesh);

/// <summary>
/// Finds what a person is pointing at in a composed picture, so the camera can turn about
/// it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Asked of the picture and the matrix it is drawn with, not of the model.</b> What is
/// under the cursor is whatever was drawn there, and the picture's layers and the camera's
/// matrix are exactly what the window and a still draw from, so a pick cannot disagree with
/// the picture about where a surface is. The test for which of two overlapping surfaces is
/// in front is the rasterizer's own answer for the same picture.
/// </para>
/// <para>
/// <b>The camera is orthographic, so the line of sight is a line of constant clip x and
/// y.</b> A triangle is hit where the point lies inside its projection, and the nearest hit
/// is the one with the smallest clip depth, as the depth test draws it. Depths outside the
/// frame are not drawn and are not hit.
/// </para>
/// <para>
/// <b>Pointing at nothing is still pointing somewhere.</b> Inside a trap looking along its
/// axis the cursor is over empty space, and a person turning the picture there means the
/// trap around the cursor, not the middle of the whole instrument. So a miss takes the depth
/// of whatever drawn point, of a surface or of a line, is nearest the cursor on screen, and
/// only a picture with nothing in view falls back to the depth it is handed.
/// </para>
/// </remarks>
public static class ViewportPick
{
    /// <summary>A picture with only the triangles that are at or beside a place on the screen, to be asked about many points there.</summary>
    /// <param name="picture">The composed picture, as drawn.</param>
    /// <param name="matrix">The matrix it is drawn with.</param>
    /// <param name="clipX">The place across, in clip coordinates.</param>
    /// <param name="clipY">The place up.</param>
    /// <param name="acrossX">How far to either side, in clip coordinates.</param>
    /// <param name="upY">How far up and down.</param>
    /// <returns>The same layers in the same order. A point outside what was asked for has nothing under it.</returns>
    internal static IReadOnlyList<PictureLayer> Beside(
        IReadOnlyList<PictureLayer> picture, double[] matrix, double clipX, double clipY, double acrossX, double upY)
    {
        PictureMesh Near(PictureMesh mesh)
        {
            var vertices = mesh.VerticesMm as double[] ?? [.. mesh.VerticesMm];
            var triangles = mesh.Triangles as int[] ?? [.. mesh.Triangles];
            var count = vertices.Length / 3;
            var side = new byte[count];

            // Which sides of the box each corner is past. A triangle with all three past one side cannot reach in.
            for (var v = 0; v < count; v++)
            {
                double x = vertices[3 * v], y = vertices[(3 * v) + 1], z = vertices[(3 * v) + 2];
                var across = (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12] - clipX;
                var up = (matrix[1] * x) + (matrix[5] * y) + (matrix[9] * z) + matrix[13] - clipY;

                side[v] = (byte)((across < -acrossX ? 1 : 0) | (across > acrossX ? 2 : 0) | (up < -upY ? 4 : 0) | (up > upY ? 8 : 0));
            }

            var (points, kept) = (new List<double>(), new List<int>());

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];

                if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count || (side[a] & side[b] & side[c]) != 0)
                {
                    continue;
                }

                foreach (var v in (ReadOnlySpan<int>)[a, b, c])
                {
                    kept.Add(points.Count / 3);
                    points.AddRange([vertices[3 * v], vertices[(3 * v) + 1], vertices[(3 * v) + 2]]);
                }
            }

            return new PictureMesh(points.ToArray(), [], kept.ToArray(), mesh.R, mesh.G, mesh.B);
        }

        return [.. picture.Select(layer => layer.Meshes.Count == 0 ? layer : layer with { Meshes = [.. layer.Meshes.Select(Near)] })];
    }

    /// <summary>Finds the point under a place on the screen.</summary>
    /// <param name="picture">The composed picture, as drawn.</param>
    /// <param name="matrix">The matrix it is drawn with: column-major 4x4, millimeters to clip space.</param>
    /// <param name="aspect">Viewport width over height, so that nearness on screen is measured in pixels.</param>
    /// <param name="clipX">The place across, in clip coordinates from minus one to one.</param>
    /// <param name="clipY">The place up, in clip coordinates.</param>
    /// <param name="otherwiseMm">A point whose depth is used when nothing drawn is in view.</param>
    /// <returns>The point pointed at.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The matrix is not sixteen numbers, or has no inverse.</exception>
    public static PickedPoint At(
        IReadOnlyList<PictureLayer> picture,
        double[] matrix,
        double aspect,
        double clipX,
        double clipY,
        (double X, double Y, double Z) otherwiseMm)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(matrix);

        if (matrix.Length != 16)
        {
            throw new ArgumentException("A camera matrix is sixteen numbers.", nameof(matrix));
        }

        var nearestDepth = double.PositiveInfinity;
        (double X, double Y, double Z) hit = default;
        string? hitLayer = null;
        var hitMesh = -1;

        // The fallback for a miss: the depth of the drawn point nearest the cursor on screen.
        var closest = double.PositiveInfinity;
        var closestDepth = double.NaN;

        void Consider(double x, double y, double z)
        {
            if (Math.Abs(x) > 1.0 || Math.Abs(y) > 1.0 || Math.Abs(z) > 1.0)
            {
                return;
            }

            var across = (x - clipX) * aspect;
            var up = y - clipY;
            var distance = (across * across) + (up * up);

            if (distance < closest)
            {
                closest = distance;
                closestDepth = z;
            }
        }

        foreach (var layer in picture)
        {
            if (!(layer.Alpha > 0.0))
            {
                continue;
            }

            for (var index = 0; index < layer.Meshes.Count; index++)
            {
                var mesh = layer.Meshes[index];
                var vertices = mesh.VerticesMm as double[] ?? [.. mesh.VerticesMm];
                var triangles = mesh.Triangles as int[] ?? [.. mesh.Triangles];
                var count = vertices.Length / 3;
                var projected = ArrayPool<double>.Shared.Rent(Math.Max(1, 3 * count));

                try
                {
                    Project(matrix, vertices, projected);

                    for (var v = 0; v < count; v++)
                    {
                        Consider(projected[3 * v], projected[(3 * v) + 1], projected[(3 * v) + 2]);
                    }

                    for (var t = 0; t + 2 < triangles.Length; t += 3)
                    {
                        if ((uint)triangles[t] >= (uint)count || (uint)triangles[t + 1] >= (uint)count || (uint)triangles[t + 2] >= (uint)count)
                        {
                            continue;
                        }

                        if (Under(vertices, triangles, projected, t, clipX, clipY, ref nearestDepth, out var at))
                        {
                            hit = at;
                            hitLayer = layer.Name;
                            hitMesh = index;
                        }
                    }
                }
                finally
                {
                    ArrayPool<double>.Shared.Return(projected);
                }
            }

            // Only a miss reads these, and a hit on an earlier layer is not known to be the
            // nearest until every layer has been asked, so they are always taken.
            foreach (var line in layer.Lines)
            {
                var points = line.PointsMm;

                for (var p = 0; p + 2 < points.Count; p += 3)
                {
                    double x = points[p], y = points[p + 1], z = points[p + 2];

                    Consider(
                        (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12],
                        (matrix[1] * x) + (matrix[5] * y) + (matrix[9] * z) + matrix[13],
                        (matrix[2] * x) + (matrix[6] * y) + (matrix[10] * z) + matrix[14]);
                }
            }
        }

        if (hitLayer is not null)
        {
            return new PickedPoint(hit, OnSurface: true, hitLayer, hitMesh);
        }

        if (double.IsNaN(closestDepth))
        {
            closestDepth =
                (matrix[2] * otherwiseMm.X) + (matrix[6] * otherwiseMm.Y) + (matrix[10] * otherwiseMm.Z) + matrix[14];
        }

        return new PickedPoint(Unproject(matrix, clipX, clipY, closestDepth), OnSurface: false, Layer: null, Mesh: -1);
    }

    /// <summary>Where each point of a mesh is drawn, in clip coordinates.</summary>
    /// <param name="matrix">The matrix it is drawn with.</param>
    /// <param name="vertices">The points, three numbers each, in millimeters.</param>
    /// <param name="projected">Filled in: three numbers for each point. May be longer.</param>
    internal static void Project(double[] matrix, double[] vertices, double[] projected)
    {
        for (var v = 0; v + 2 < vertices.Length; v += 3)
        {
            double x = vertices[v], y = vertices[v + 1], z = vertices[v + 2];

            projected[v] = (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12];
            projected[v + 1] = (matrix[1] * x) + (matrix[5] * y) + (matrix[9] * z) + matrix[13];
            projected[v + 2] = (matrix[2] * x) + (matrix[6] * y) + (matrix[10] * z) + matrix[14];
        }
    }

    /// <summary>Whether a triangle is under a place on the screen, and nearer than the nearest so far.</summary>
    /// <param name="vertices">The mesh's points, in millimeters.</param>
    /// <param name="triangles">Its triangles, whose corners are all among the points.</param>
    /// <param name="projected">Where its points are drawn.</param>
    /// <param name="t">Where in <paramref name="triangles"/> this one starts.</param>
    /// <param name="clipX">The place across, in clip coordinates.</param>
    /// <param name="clipY">The place up.</param>
    /// <param name="nearest">The depth of the nearest so far, which this one's takes the place of.</param>
    /// <param name="hit">The point of the triangle there, in millimeters.</param>
    /// <returns>True where it is.</returns>
    internal static bool Under(
        double[] vertices, int[] triangles, double[] projected, int t, double clipX, double clipY, ref double nearest, out (double X, double Y, double Z) hit)
    {
        hit = default;

        int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];

        double ax = projected[3 * a] - clipX, ay = projected[(3 * a) + 1] - clipY;
        double bx = projected[3 * b] - clipX, by = projected[(3 * b) + 1] - clipY;
        double cx = projected[3 * c] - clipX, cy = projected[(3 * c) + 1] - clipY;

        // Twice the signed areas of the three triangles the point makes with
        // each edge; all of one sign means the point is inside.
        var wa = (bx * cy) - (cx * by);
        var wb = (cx * ay) - (ax * cy);
        var wc = (ax * by) - (bx * ay);
        var area = wa + wb + wc;

        // Seen edge-on a triangle covers no part of the screen.
        if (area == 0.0)
        {
            return false;
        }

        wa /= area;
        wb /= area;
        wc /= area;

        if (wa < 0.0 || wb < 0.0 || wc < 0.0)
        {
            return false;
        }

        var depth = (wa * projected[(3 * a) + 2]) + (wb * projected[(3 * b) + 2]) + (wc * projected[(3 * c) + 2]);

        if (depth < -1.0 || depth > 1.0 || !(depth < nearest))
        {
            return false;
        }

        nearest = depth;
        hit = (
            (wa * vertices[3 * a]) + (wb * vertices[3 * b]) + (wc * vertices[3 * c]),
            (wa * vertices[(3 * a) + 1]) + (wb * vertices[(3 * b) + 1]) + (wc * vertices[(3 * c) + 1]),
            (wa * vertices[(3 * a) + 2]) + (wb * vertices[(3 * b) + 2]) + (wc * vertices[(3 * c) + 2]));

        return true;
    }

    /// <summary>The point of the model that the camera draws at a place and depth.</summary>
    /// <param name="matrix">Column-major 4x4, millimeters to clip space, with no perspective.</param>
    /// <param name="clipX">Across, in clip coordinates.</param>
    /// <param name="clipY">Up, in clip coordinates.</param>
    /// <param name="clipZ">Depth, in clip coordinates.</param>
    /// <returns>The point, in millimeters.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is null.</exception>
    /// <exception cref="ArgumentException">The matrix has no inverse.</exception>
    public static (double X, double Y, double Z) Unproject(double[] matrix, double clipX, double clipY, double clipZ)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        // The matrix is a linear part and a shift, so its inverse is three equations in three
        // unknowns, solved by cofactors: no second account of the camera's scales and angles.
        double a = matrix[0], b = matrix[4], c = matrix[8];
        double d = matrix[1], e = matrix[5], f = matrix[9];
        double g = matrix[2], h = matrix[6], i = matrix[10];

        var determinant = (a * ((e * i) - (f * h))) - (b * ((d * i) - (f * g))) + (c * ((d * h) - (e * g)));

        if (determinant == 0.0 || !double.IsFinite(determinant))
        {
            throw new ArgumentException("The camera matrix has no inverse.", nameof(matrix));
        }

        double x = clipX - matrix[12], y = clipY - matrix[13], z = clipZ - matrix[14];

        return (
            ((x * ((e * i) - (f * h))) - (b * ((y * i) - (f * z))) + (c * ((y * h) - (e * z)))) / determinant,
            ((a * ((y * i) - (f * z))) - (x * ((d * i) - (f * g))) + (c * ((d * z) - (y * g)))) / determinant,
            ((a * ((e * z) - (y * h))) - (b * ((d * z) - (y * g))) + (x * ((d * h) - (e * g)))) / determinant);
    }
}
