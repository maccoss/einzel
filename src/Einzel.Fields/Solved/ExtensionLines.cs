namespace Einzel.Fields.Solved;

/// <summary>
/// The parts of continuing a potential into a conductor that do not depend on how many axes there are:
/// one line's polynomial, and a mark spread along one axis.
/// </summary>
internal static class ExtensionLines
{
    /// <summary>
    /// How much further a straight line counts as carried than a parabola over the same
    /// nodes, when lines are weighed against each other.
    /// </summary>
    private const double StraightLine = 4.0;

    /// <summary>How far a line with nothing but its surface point counts as carried.</summary>
    private const double SurfaceAlone = 100.0;

    /// <summary>
    /// The polynomial through the surface point and the free nodes behind it, at a whole
    /// number of cells past the last free node.
    /// </summary>
    /// <param name="theta">The fraction of a cell from the last free node to the surface.</param>
    /// <param name="surface">The potential on the surface.</param>
    /// <param name="here">The potential at the last free node.</param>
    /// <param name="has1">Whether there is a free node one behind it.</param>
    /// <param name="back1">That node's potential.</param>
    /// <param name="has2">Whether there is a free node two behind it.</param>
    /// <param name="back2">That node's potential.</param>
    /// <param name="reach">How many cells past the last free node to evaluate at.</param>
    /// <param name="nearSurface">
    /// The least fraction at which the last free node is still one of the points: the plane and the volume
    /// each measured its own.
    /// </param>
    /// <param name="carried">
    /// How far the polynomial is carried, for weighing one line against another: the product
    /// of the distances from where it is evaluated to the points it is put through, which is
    /// what its error grows with.
    /// </param>
    public static double Continued(
        double theta,
        double surface,
        double here,
        bool has1,
        double back1,
        bool has2,
        double back2,
        int reach,
        double nearSurface,
        out double carried)
    {
        double x = reach;

        if (theta >= nearSurface)
        {
            if (has1)
            {
                carried = (x + 1.0) * x * (x - theta);
                return Quadratic(-1.0, back1, 0.0, here, theta, surface, x);
            }

            carried = StraightLine * x * (x - theta);
            return Linear(0.0, here, theta, surface, x);
        }

        if (has1 && has2)
        {
            carried = (x + 2.0) * (x + 1.0) * (x - theta);
            return Quadratic(-2.0, back2, -1.0, back1, theta, surface, x);
        }

        if (has1)
        {
            carried = StraightLine * (x + 1.0) * (x - theta);
            return Linear(-1.0, back1, theta, surface, x);
        }

        // One free node, almost on the surface, and nothing behind it: the slope is not
        // known from this line, so it offers the surface's own potential.
        carried = SurfaceAlone;
        return surface;
    }

    private static double Linear(double x0, double y0, double x1, double y1, double x) =>
        y0 + ((y1 - y0) * (x - x0) / (x1 - x0));

    private static double Quadratic(double x0, double y0, double x1, double y1, double x2, double y2, double x) =>
        (y0 * (x - x1) * (x - x2) / ((x0 - x1) * (x0 - x2)))
        + (y1 * (x - x0) * (x - x2) / ((x1 - x0) * (x1 - x2)))
        + (y2 * (x - x0) * (x - x1) / ((x2 - x0) * (x2 - x1)));

    /// <summary>
    /// Along one axis, sets at each node what is set at the nodes up to a number below it,
    /// itself and up to a number above it.
    /// </summary>
    /// <remarks>
    /// One below and two above are the nodes a cell's stencil holds on that axis, at the
    /// cell's lowest node.
    /// </remarks>
    public static void Spread(byte[] from, byte[] into, int stride, int count, int below, int above)
    {
        var nodes = from.Length;

        for (var node = 0; node < nodes; node++)
        {
            var along = node / stride % count;
            var any = from[node];

            for (var back = 1; back <= below && back <= along; back++)
            {
                any |= from[node - (back * stride)];
            }

            for (var on = 1; on <= above && along + on < count; on++)
            {
                any |= from[node + (on * stride)];
            }

            into[node] = any;
        }
    }
}
