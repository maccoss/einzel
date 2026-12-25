using Einzel.Fields.Solved;

namespace Einzel.Fields.Tests;

/// <summary>
/// The gradient works out the rows its three components have in common once, and gives the
/// bits that working each out apart gives.
/// </summary>
public sealed class TricubicRowsTests
{
    /// <summary>
    /// Value and gradient against the contraction written out one component at a time, inside
    /// the grid and in the cells against its faces, where the stencil has ghosts.
    /// </summary>
    /// <param name="edge">What every face is.</param>
    [Theory]
    [InlineData(EdgeCondition.Dirichlet)]
    [InlineData(EdgeCondition.Neumann)]
    public void ValueAndGradientAreTheComponentsWorkedOutApart(EdgeCondition edge)
    {
        var random = new Random(7);
        var grid = new Grid3D(-1.0e-3, 2.0e-3, 0.5e-3, 1.0e-4, 2.0e-4, 3.0e-4, 7, 8, 9);
        var field = new ScalarField3D(grid)
        {
            LowerX = edge, UpperX = edge, LowerY = edge, UpperY = edge, LowerZ = edge, UpperZ = edge,
        };

        for (var k = 0; k < 9; k++)
        {
            for (var j = 0; j < 8; j++)
            {
                for (var i = 0; i < 7; i++)
                {
                    field[i, j, k] = (random.NextDouble() - 0.5) * 1000.0;
                }
            }
        }

        var interpolant = new TricubicInterpolant(field);

        for (var n = 0; n < 4000; n++)
        {
            var (u, v, w) = (random.NextDouble() * 6.0, random.NextDouble() * 7.0, random.NextDouble() * 8.0);
            var (x, y, z) = (-1.0e-3 + (u * 1.0e-4), 2.0e-3 + (v * 2.0e-4), 0.5e-3 + (w * 3.0e-4));

            // The cell as the grid locates it, so that the position within it is the same bits.
            var (fx, fy, fz) = ((x + 1.0e-3) / 1.0e-4, (y - 2.0e-3) / 2.0e-4, (z - 0.5e-3) / 3.0e-4);
            var (i, j, k) = (Math.Clamp((int)Math.Floor(fx), 0, 5), Math.Clamp((int)Math.Floor(fy), 0, 6), Math.Clamp((int)Math.Floor(fz), 0, 7));

            double Apart(int axis) => Contract(field, edge, (i, j, k), (fx - i, fy - j, fz - k), axis);

            interpolant.Gradient(x, y, z, out var gx, out var gy, out var gz);

            Assert.Equal(Apart(-1), interpolant.Value(x, y, z));
            Assert.Equal(Apart(0) / grid.SpacingX, gx);
            Assert.Equal(Apart(1) / grid.SpacingY, gy);
            Assert.Equal(Apart(2) / grid.SpacingZ, gz);
        }
    }

    private static double Contract(
        ScalarField3D field, EdgeCondition edge, (int I, int J, int K) cell, (double X, double Y, double Z) t, int axis)
    {
        var columns = new double[4];

        for (var dk = 0; dk < 4; dk++)
        {
            var rows = new double[4];

            for (var dj = 0; dj < 4; dj++)
            {
                var p = new double[4];

                for (var di = 0; di < 4; di++)
                {
                    p[di] = Node(field, edge, cell.I + di - 1, cell.J + dj - 1, cell.K + dk - 1);
                }

                rows[dj] = Along(p, t.X, axis == 0);
            }

            columns[dk] = Along(rows, t.Y, axis == 1);
        }

        return Along(columns, t.Z, axis == 2);
    }

    private static double Along(double[] p, double t, bool slope) => slope
        ? 0.5 * ((p[2] - p[0])
            + (2.0 * ((((2.0 * p[0]) - (5.0 * p[1])) + (4.0 * p[2])) - p[3]) * t)
            + (3.0 * ((((3.0 * p[1]) - p[0]) - (3.0 * p[2])) + p[3]) * t * t))
        : 0.5 * ((2.0 * p[1])
            + ((p[2] - p[0]) * t)
            + ((((2.0 * p[0]) - (5.0 * p[1])) + (4.0 * p[2])) - p[3]) * t * t
            + ((((3.0 * p[1]) - p[0]) - (3.0 * p[2])) + p[3]) * t * t * t);

    // The same order of axes as the interpolant's own ghosts: z, then y, then x.
    private static double Node(ScalarField3D field, EdgeCondition edge, int i, int j, int k)
    {
        double Ghost(int at, int last, Func<int, double> read) =>
            at < 0 ? (edge == EdgeCondition.Neumann ? read(1) : (2.0 * read(0)) - read(1))
            : at > last ? (edge == EdgeCondition.Neumann ? read(last - 1) : (2.0 * read(last)) - read(last - 1))
            : read(at);

        return Ghost(k, 8, kk => Ghost(j, 7, jj => Ghost(i, 6, ii => field[ii, jj, kk])));
    }
}
