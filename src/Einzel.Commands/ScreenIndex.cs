using System.Runtime.CompilerServices;

namespace Einzel.Commands;

/// <summary>
/// A picture's triangles by where on the screen they are, for asking what is under many places
/// of one picture seen one way.
/// </summary>
/// <remarks>
/// <see cref="ViewportPick.At"/> projects every point of the picture for one answer, which on a
/// trap takes 2 ms. Finding the edge under the pointer asks up to twenty times at every move of
/// it, with neither the picture nor the camera changed since the last. The test of a triangle is
/// that function's own, so the two cannot answer differently.
/// </remarks>
internal sealed class ScreenIndex
{
    private const int Across = 96;

    /// <summary>How far out triangles are kept, in clip coordinates: a little past the picture's edge at one.</summary>
    private const double Reach = 1.1;

    private static readonly ConditionalWeakTable<IReadOnlyList<PictureLayer>, ScreenIndex> Last = [];

    private readonly double[] _matrix;
    private readonly List<(string Layer, int Mesh, double[] Vertices, int[] Triangles, double[] Projected)> _meshes = [];
    private readonly int[] _starts = new int[(Across * Across) + 1];
    private readonly (int Mesh, int Triangle)[] _held;

    private ScreenIndex(IReadOnlyList<PictureLayer> picture, double[] matrix)
    {
        _matrix = [.. matrix];

        foreach (var layer in picture)
        {
            if (layer.Name is not ("conductors" or "cut") || !(layer.Alpha > 0.0))
            {
                continue;
            }

            for (var index = 0; index < layer.Meshes.Count; index++)
            {
                var vertices = layer.Meshes[index].VerticesMm as double[] ?? [.. layer.Meshes[index].VerticesMm];
                var triangles = layer.Meshes[index].Triangles as int[] ?? [.. layer.Meshes[index].Triangles];
                var projected = new double[vertices.Length / 3 * 3];

                ViewportPick.Project(matrix, vertices, projected);
                _meshes.Add((layer.Name, index, vertices, triangles, projected));
            }
        }

        // Counted and then filled, so each bin holds its triangles in the order they are drawn in.
        Each((bin, _, _) => _starts[bin + 1]++);

        for (var bin = 0; bin < Across * Across; bin++)
        {
            _starts[bin + 1] += _starts[bin];
        }

        _held = new (int, int)[_starts[^1]];

        var next = _starts[..^1];

        Each((bin, mesh, triangle) => _held[next[bin]++] = (mesh, triangle));
    }

    /// <summary>The index of a picture seen one way: the one made last for that picture, where the camera has not moved.</summary>
    /// <param name="picture">The composed picture, as drawn.</param>
    /// <param name="matrix">The matrix it is drawn with.</param>
    /// <returns>The index.</returns>
    public static ScreenIndex Of(IReadOnlyList<PictureLayer> picture, double[] matrix)
    {
        if (Last.TryGetValue(picture, out var last) && last._matrix.AsSpan().SequenceEqual(matrix))
        {
            return last;
        }

        var made = new ScreenIndex(picture, matrix);

        Last.AddOrUpdate(picture, made);

        return made;
    }

    /// <summary>The metal, or the face of a cut, under a place on the screen.</summary>
    /// <param name="clipX">The place across, in clip coordinates.</param>
    /// <param name="clipY">The place up.</param>
    /// <param name="known">False where the place is too far off the picture for this to say.</param>
    /// <returns>What <see cref="ViewportPick.At"/> finds there, or null where no surface is.</returns>
    public PickedPoint? At(double clipX, double clipY, out bool known)
    {
        known = Math.Abs(clipX) <= Reach && Math.Abs(clipY) <= Reach;

        if (!known)
        {
            return null;
        }

        var bin = (Bin(clipY) * Across) + Bin(clipX);
        var nearest = double.PositiveInfinity;
        PickedPoint? found = null;

        for (var i = _starts[bin]; i < _starts[bin + 1]; i++)
        {
            var mesh = _meshes[_held[i].Mesh];

            if (ViewportPick.Under(mesh.Vertices, mesh.Triangles, mesh.Projected, _held[i].Triangle, clipX, clipY, ref nearest, out var hit))
            {
                found = new PickedPoint(hit, OnSurface: true, mesh.Layer, mesh.Mesh);
            }
        }

        return found;
    }

    private static int Bin(double clip) => Math.Clamp((int)((clip + Reach) / (2.0 * Reach) * Across), 0, Across - 1);

    /// <summary>Every bin each triangle may be in.</summary>
    private void Each(Action<int, int, int> held)
    {
        for (var m = 0; m < _meshes.Count; m++)
        {
            var (_, _, _, triangles, projected) = _meshes[m];
            var count = projected.Length / 3;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];

                if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count)
                {
                    continue;
                }

                var (left, right) = Ends(projected[3 * a], projected[3 * b], projected[3 * c]);
                var (low, high) = Ends(projected[(3 * a) + 1], projected[(3 * b) + 1], projected[(3 * c) + 1]);

                if (!(right >= -Reach && left <= Reach && high >= -Reach && low <= Reach))
                {
                    continue;
                }

                for (var row = Bin(low); row <= Bin(high); row++)
                {
                    for (var column = Bin(left); column <= Bin(right); column++)
                    {
                        held((row * Across) + column, m, t);
                    }
                }
            }
        }

        static (double Low, double High) Ends(double a, double b, double c) => (Math.Min(a, Math.Min(b, c)), Math.Max(a, Math.Max(b, c)));
    }
}
