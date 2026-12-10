using Einzel.Core.Numerics;

namespace Einzel.Fields.Solved;

/// <summary>
/// The solved potential continued smoothly into the conductors beside it, cell by cell, for
/// the interpolant to read in place of the nodes inside the metal.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it is for.</b> The solve places a conductor's surface between nodes (cut cells) and
/// gets the free nodes right to second order. An ion does not fly through nodes; it flies
/// through a cubic interpolant over a four-by-four stencil of them, and beside a conductor
/// that stencil reaches into the metal, where every node holds the conductor's potential.
/// The true potential has a finite slope outside the surface and none inside, so the cubic is
/// fitted through a kink. Measured on a round rod against the logarithmic closed form, the
/// field within one cell of the surface was wrong by 12 to 55 percent at every mesh: the
/// error is a property of the kink and does not shrink as the mesh is refined, only the band
/// it occupies does.
/// </para>
/// <para>
/// <b>What it does.</b> For each cell with a free corner and metal in its stencil, the
/// stencil's metal nodes are replaced by the smooth continuation of the potential on the
/// cell's own side of the surface: a polynomial through the free nodes along a grid line and
/// the surface point the cut link records (its distance and its potential), carried on into
/// the metal. A node reached along more than one line takes the mean. Free nodes on the far
/// side of a thin conductor are replaced the same way, since the field there is no part of
/// the field here.
/// </para>
/// <para>
/// <b>Per cell, not per node</b>, because a node inside a thin plate has a different
/// continuation for each face, and which one is wanted depends on where the question is
/// asked from. A cell away from every conductor has no entry and is read from the nodes
/// exactly as before, so a field with no conductor near the ion is unchanged to the bit.
/// </para>
/// <para>
/// <b>What it leaves alone</b>: a cell whose free corners are not joined to one another by
/// uncut edges (a conductor thinner than a cell passes through it, and no one side is the
/// cell's), and a cell all of whose corners are in metal.
/// </para>
/// </remarks>
public sealed class ConductorExtension
{
    private const int Stencil = 16;

    private readonly Grid2D _grid;

    // One bit a cell: whether it carries a stencil. And, for each word of those bits, how many
    // cells before it do, so that a cell's place among the stencils is a count of bits.
    private readonly ulong[] _has;
    private readonly int[] _before;
    private double[] _values = [];

    private ConductorExtension(Grid2D grid)
    {
        _grid = grid;

        var words = ((grid.CountX - 1) * (grid.CountY - 1) / 64) + 1;

        _has = GridArrays.New<ulong>(words);
        _before = GridArrays.New<int>(words);
    }

    /// <summary>How many cells carry a continued stencil.</summary>
    public int Cells { get; private set; }

    /// <summary>The bytes one continued stencil holds: sixteen values.</summary>
    public const int BytesPerCell = Stencil * sizeof(double);

    /// <summary>
    /// The continued stencil of a cell, sixteen values row by row from the node one below and
    /// one left of the cell's lower-left corner, or false where the cell has none.
    /// </summary>
    /// <param name="i">The cell's lower-left node along x.</param>
    /// <param name="j">The cell's lower-left node along y.</param>
    /// <param name="values">The sixteen values, where there are any.</param>
    /// <returns>Whether the cell is beside a conductor and has a continued stencil.</returns>
    public bool TryGet(int i, int j, out ReadOnlySpan<double> values)
    {
        var cell = (j * (_grid.CountX - 1)) + i;

        var word = _has[cell >> 6];
        var bit = 1UL << (cell & 63);

        if ((word & bit) == 0)
        {
            values = default;
            return false;
        }

        var slot = _before[cell >> 6] + System.Numerics.BitOperations.PopCount(word & (bit - 1));

        values = _values.AsSpan(slot * Stencil, Stencil);
        return true;
    }

    /// <summary>Whether a cell has a continued stencil.</summary>
    /// <param name="i">The cell's lower-left node along x.</param>
    /// <param name="j">The cell's lower-left node along y.</param>
    /// <returns>
    /// True where what the cell reads outside a conductor meets the conductor's own potential
    /// at its surface. False for a cell clear of metal, one wholly in it, and one whose free
    /// corners a conductor thinner than a cell passes between, which reads the nodes as solved.
    /// </returns>
    public bool Has(int i, int j)
    {
        var cell = (j * (_grid.CountX - 1)) + i;

        return (_has[cell >> 6] & (1UL << (cell & 63))) != 0;
    }

    /// <summary>Builds the continuation for a solved potential.</summary>
    /// <param name="potential">The solved node values.</param>
    /// <param name="mask">The mask it was solved with, which knows where the surfaces are.</param>
    /// <returns>The continuation, or null where no cell with a free corner reads a node inside metal.</returns>
    public static ConductorExtension? Build(ScalarField2D potential, DirichletMask mask)
    {
        ArgumentNullException.ThrowIfNull(potential);
        ArgumentNullException.ThrowIfNull(mask);

        // A mesh may cut no link at all and still have surfaces: every face on a line of
        // nodes, as a model written in round numbers on a round mesh has them. The lines are
        // then continued from the surface nodes themselves, and there is nothing in the cut
        // links to read.
        var cuts = mask.Cuts ?? new CutLinks(potential.Grid);

        var grid = potential.Grid;
        var extension = new ConductorExtension(grid);

        Span<double> value = stackalloc double[Window];
        Span<double> sum = stackalloc double[Window];
        Span<int> count = stackalloc int[Window];
        Span<byte> state = stackalloc byte[Window];
        Span<double> middle = stackalloc double[Stencil];

        // Twice over the cells: once to learn which carry a stencil, so that the values are one
        // array of exactly the size they need, and once to fill it.
        for (var pass = 0; pass < 2; pass++)
        {
            var filled = 0;

            for (var j0 = 1; j0 + 2 <= grid.CountY - 1; j0++)
            {
                // Only where the whole stencil is on the grid: a cell on the domain's edge
                // keeps the interpolant's own edge rule.
                for (var i0 = 1; i0 + 2 <= grid.CountX - 1; i0++)
                {
                    var cell = (j0 * (grid.CountX - 1)) + i0;

                    if (pass == 1 && (extension._has[cell >> 6] & (1UL << (cell & 63))) == 0)
                    {
                        continue;
                    }

                    // Nothing to continue where the stencil holds no metal and no cut: most
                    // of a mesh, passed over without the flood.
                    if (!NearMetal(mask, cuts, i0, j0)
                        || !Continue(potential, mask, cuts, i0, j0, value, sum, count, state))
                    {
                        continue;
                    }

                    if (pass == 0)
                    {
                        extension._has[cell >> 6] |= 1UL << (cell & 63);
                        extension.Cells++;
                        continue;
                    }

                    for (var b = -1; b <= 2; b++)
                    {
                        for (var a = -1; a <= 2; a++)
                        {
                            middle[((b + 1) * 4) + (a + 1)] = value[Slot(a, b)];
                        }
                    }

                    middle.CopyTo(extension._values.AsSpan(filled * Stencil, Stencil));
                    filled++;
                }
            }

            if (pass == 0)
            {
                if (extension.Cells == 0)
                {
                    return null;
                }

                var running = 0;

                for (var word = 0; word < extension._has.Length; word++)
                {
                    extension._before[word] = running;
                    running += System.Numerics.BitOperations.PopCount(extension._has[word]);
                }

                extension._values = GridArrays.New<double>(extension.Cells * Stencil);
            }
        }

        return extension.Cells > 0 ? extension : null;
    }

    private const byte Unknown = 0;
    /// <summary>
    /// How far apart two lines' continuations of one metal node may be, as a fraction of how
    /// far the further of them departs from the metal's own potential, before the node is
    /// taken to be at a corner and keeps the metal's potential.
    /// </summary>
    private const double CornerDisagreement = 0.5;

    /// <summary>
    /// How far past the cell's own four-by-four stencil the continuation is worked out. A
    /// metal node's continued value has to be the same whichever cell asks for it, or the
    /// interpolant steps where two cells meet; worked out in the stencil alone, a line that
    /// reaches a node from just outside it counts for one cell and not its neighbor. Four
    /// nodes of margin put every line and every carry that reaches the stencil inside the
    /// window of both.
    /// </summary>
    private const int Margin = 4;

    private const int Low = -1 - Margin;
    private const int High = 2 + Margin;
    private const int Side = High - Low + 1;
    private const int Window = Side * Side;

    private const byte Known = 1;
    private const byte Filled = 2;
    private const byte Outside = 3;

    // Window slot of the node a to the right and b above the cell's lower-left corner.
    private static int Slot(int a, int b) => ((b - Low) * Side) + (a - Low);

    /// <summary>
    /// Fills one cell's stencil with the potential continued from the cell's side. False where
    /// there is nothing to continue: no metal behind a cut in the stencil, or no one side.
    /// </summary>
    private static bool Continue(
        ScalarField2D potential,
        DirichletMask mask,
        CutLinks cuts,
        int i0,
        int j0,
        Span<double> value,
        Span<double> sum,
        Span<int> count,
        Span<byte> state)
    {
        state.Clear();
        sum.Clear();
        count.Clear();

        // The least and greatest of what the lines offered each node, to see where they disagree.
        Span<double> low = stackalloc double[Window];
        Span<double> high = stackalloc double[Window];

        var grid = potential.Grid;

        for (var b = Low; b <= High; b++)
        {
            for (var a = Low; a <= High; a++)
            {
                if (i0 + a < 0 || j0 + b < 0 || i0 + a > grid.CountX - 1 || j0 + b > grid.CountY - 1)
                {
                    state[Slot(a, b)] = Outside;
                }
            }
        }

        // The cell's free corners, which have to be one region: joined by uncut edges.
        var free = 0;

        for (var b = 0; b <= 1; b++)
        {
            for (var a = 0; a <= 1; a++)
            {
                if (!mask.IsFixed(i0 + a, j0 + b))
                {
                    free++;
                }
            }
        }

        if (free == 0)
        {
            return false;
        }

        // Flood from one free corner through uncut arms, inside the stencil. A fixed node
        // reached by an uncut arm is on a surface (or the domain's edge): its value is the
        // potential there, known as it stands, and nothing is reached through it.
        var seeded = false;

        for (var b = 0; b <= 1 && !seeded; b++)
        {
            for (var a = 0; a <= 1 && !seeded; a++)
            {
                if (!mask.IsFixed(i0 + a, j0 + b))
                {
                    state[Slot(a, b)] = Known;
                    seeded = true;
                }
            }
        }

        var grew = true;

        while (grew)
        {
            grew = false;

            for (var b = Low; b <= High; b++)
            {
                for (var a = Low; a <= High; a++)
                {
                    if (state[Slot(a, b)] != Known || mask.IsFixed(i0 + a, j0 + b))
                    {
                        continue;
                    }

                    grew |= Reach(cuts, state, i0, j0, a, b, 1, 0, StencilDirection.East);
                    grew |= Reach(cuts, state, i0, j0, a, b, -1, 0, StencilDirection.West);
                    grew |= Reach(cuts, state, i0, j0, a, b, 0, 1, StencilDirection.North);
                    grew |= Reach(cuts, state, i0, j0, a, b, 0, -1, StencilDirection.South);
                }
            }
        }

        // Every free corner has to have been reached, or the cell has two sides.
        var anyUnknown = false;

        for (var b = Low; b <= High; b++)
        {
            for (var a = Low; a <= High; a++)
            {
                var slot = Slot(a, b);

                if (state[slot] == Known)
                {
                    value[slot] = potential[i0 + a, j0 + b];
                }
                else if (state[slot] == Unknown)
                {
                    // What decides whether the cell has anything to continue is its own stencil.
                    anyUnknown |= a >= -1 && a <= 2 && b >= -1 && b <= 2;

                    if (a is 0 or 1 && b is 0 or 1 && !mask.IsFixed(i0 + a, j0 + b))
                    {
                        return false;
                    }
                }
            }
        }

        if (!anyUnknown)
        {
            return false;
        }

        // Along every row and column, both ways: where a known free node has a cut link
        // toward an unknown one, carry the polynomial through the free nodes and the surface
        // point on into the metal.
        for (var line = Low; line <= High; line++)
        {
            Sweep(potential, mask, cuts, state, sum, count, low, high, i0, j0, line, horizontal: true, forward: true);
            Sweep(potential, mask, cuts, state, sum, count, low, high, i0, j0, line, horizontal: true, forward: false);
            Sweep(potential, mask, cuts, state, sum, count, low, high, i0, j0, line, horizontal: false, forward: true);
            Sweep(potential, mask, cuts, state, sum, count, low, high, i0, j0, line, horizontal: false, forward: false);
        }

        for (var b = Low; b <= High; b++)
        {
            for (var a = Low; a <= High; a++)
            {
                var slot = Slot(a, b);

                if (state[slot] != Unknown || count[slot] == 0)
                {
                    continue;
                }

                var mean = sum[slot] / count[slot];
                var own = potential[i0 + a, j0 + b];

                // Beside a smooth surface the row's continuation and the column's agree to
                // the surface's curvature. At a corner of the metal there is no smooth
                // continuation, the two disagree by as much as either departs from the
                // metal's own potential, and their mean belongs to neither face: it made the
                // interpolant read 7 V past a 500 V range on the face beside a tube's end.
                // Such a node keeps the metal's potential, as every metal node did before.
                var departs = Math.Max(Math.Abs(low[slot] - own), Math.Abs(high[slot] - own));

                value[slot] = high[slot] - low[slot] > CornerDisagreement * departs ? own : mean;
                state[slot] = Filled;
            }
        }

        // What no line reached - a node whose row and column in the stencil are all metal -
        // is carried on from its neighbors, linearly, until nothing is left.
        for (var pass = 0; pass < 4; pass++)
        {
            var left = false;

            sum.Clear();
            count.Clear();

            for (var b = Low; b <= High; b++)
            {
                for (var a = Low; a <= High; a++)
                {
                    if (state[Slot(a, b)] != Unknown)
                    {
                        continue;
                    }

                    left = true;

                    Carry(state, value, sum, count, a, b, 1, 0);
                    Carry(state, value, sum, count, a, b, -1, 0);
                    Carry(state, value, sum, count, a, b, 0, 1);
                    Carry(state, value, sum, count, a, b, 0, -1);
                }
            }

            if (!left)
            {
                break;
            }

            for (var slot = 0; slot < Window; slot++)
            {
                if (state[slot] == Unknown && count[slot] > 0)
                {
                    value[slot] = sum[slot] / count[slot];
                    state[slot] = Filled;
                }
            }
        }

        // Anything still unknown keeps the node's own value, as it had before.
        for (var b = Low; b <= High; b++)
        {
            for (var a = Low; a <= High; a++)
            {
                if (state[Slot(a, b)] == Unknown)
                {
                    value[Slot(a, b)] = potential[i0 + a, j0 + b];
                }
            }
        }

        return true;
    }

    /// <summary>Whether a cell's stencil holds a fixed node or a cut arm.</summary>
    private static bool NearMetal(DirichletMask mask, CutLinks cuts, int i0, int j0)
    {
        for (var b = -1; b <= 2; b++)
        {
            for (var a = -1; a <= 2; a++)
            {
                var i = i0 + a;
                var j = j0 + b;

                if (mask.IsFixed(i, j)
                    || cuts.Fraction(i, j, StencilDirection.East) < 1.0
                    || cuts.Fraction(i, j, StencilDirection.West) < 1.0
                    || cuts.Fraction(i, j, StencilDirection.North) < 1.0
                    || cuts.Fraction(i, j, StencilDirection.South) < 1.0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Reach(
        CutLinks cuts, Span<byte> state, int i0, int j0, int a, int b, int da, int db, StencilDirection direction)
    {
        var na = a + da;
        var nb = b + db;

        if (na < Low || na > High || nb < Low || nb > High || state[Slot(na, nb)] is Known or Outside)
        {
            return false;
        }

        if (cuts.Fraction(i0 + a, j0 + b, direction) < 1.0)
        {
            return false;
        }

        state[Slot(na, nb)] = Known;
        return true;
    }

    /// <summary>
    /// One line of the stencil, one way: at each known free node with a cut link ahead, the
    /// polynomial through it, the free nodes behind it and the surface point is evaluated at
    /// the unknown nodes ahead.
    /// </summary>
    private static void Sweep(
        ScalarField2D potential,
        DirichletMask mask,
        CutLinks cuts,
        Span<byte> state,
        Span<double> sum,
        Span<int> count,
        Span<double> low,
        Span<double> high,
        int i0,
        int j0,
        int line,
        bool horizontal,
        bool forward)
    {
        var step = forward ? 1 : -1;
        var ahead = horizontal
            ? (forward ? StencilDirection.East : StencilDirection.West)
            : (forward ? StencilDirection.North : StencilDirection.South);

        for (var at = Low; at <= High; at++)
        {
            var a = horizontal ? at : line;
            var b = horizontal ? line : at;
            var next = at + step;

            if (next < Low || next > High || state[Slot(a, b)] != Known || mask.IsFixed(i0 + a, j0 + b))
            {
                continue;
            }

            var na = horizontal ? next : line;
            var nb = horizontal ? line : next;

            if (state[Slot(na, nb)] is Known or Outside)
            {
                continue;
            }

            var theta = cuts.Fraction(i0 + a, j0 + b, ahead);

            if (theta >= 1.0)
            {
                continue;
            }

            var surface = cuts.Potential(i0 + a, j0 + b, ahead);
            var here = potential[i0 + a, j0 + b];

            // The free nodes behind this one along the line, as far as they are free and
            // joined to it by uncut arms. They may lie outside the stencil; they are on the grid.
            var behind = horizontal
                ? (forward ? StencilDirection.West : StencilDirection.East)
                : (forward ? StencilDirection.South : StencilDirection.North);

            var has1 = Behind(potential, mask, cuts, i0 + a, j0 + b, horizontal, -step, 1, behind, out var back1);
            var has2 = has1 && Behind(potential, mask, cuts, i0 + a, j0 + b, horizontal, -step, 2, behind, out _);
            var back2 = 0.0;

            if (has2)
            {
                Behind(potential, mask, cuts, i0 + a, j0 + b, horizontal, -step, 2, behind, out back2);
            }

            // Up to two nodes ahead are inside the stencil.
            for (var reach = 1; reach <= 2; reach++)
            {
                var target = at + (step * reach);

                if (target < Low || target > High)
                {
                    break;
                }

                var ta = horizontal ? target : line;
                var tb = horizontal ? line : target;
                var slot = Slot(ta, tb);

                if (state[slot] is Known or Outside)
                {
                    break;
                }

                var offered = Continued(theta, surface, here, has1, back1, has2, back2, reach);

                low[slot] = count[slot] == 0 ? offered : Math.Min(low[slot], offered);
                high[slot] = count[slot] == 0 ? offered : Math.Max(high[slot], offered);
                sum[slot] += offered;
                count[slot]++;
            }
        }
    }

    private static bool Behind(
        ScalarField2D potential,
        DirichletMask mask,
        CutLinks cuts,
        int i,
        int j,
        bool horizontal,
        int step,
        int steps,
        StencilDirection toward,
        out double value)
    {
        value = 0.0;

        var grid = potential.Grid;
        var ci = i;
        var cj = j;

        for (var n = 0; n < steps; n++)
        {
            // The arm from the current node toward the one behind it has to be uncut.
            if (cuts.Fraction(ci, cj, toward) < 1.0)
            {
                return false;
            }

            ci += horizontal ? step : 0;
            cj += horizontal ? 0 : step;

            if (ci < 0 || cj < 0 || ci > grid.CountX - 1 || cj > grid.CountY - 1 || mask.IsFixed(ci, cj))
            {
                return false;
            }
        }

        value = potential[ci, cj];
        return true;
    }

    /// <summary>
    /// The polynomial through the surface point and the free nodes behind it, at a whole
    /// number of cells past the last free node.
    /// </summary>
    /// <remarks>
    /// In cells from the last free node: that node is at 0, the surface at theta, the nodes
    /// behind at -1 and -2. A surface close to the node (theta below a half) makes the node
    /// and the surface point nearly one point, and a polynomial through both amplifies the
    /// solve's own error by one over theta; the node is then left out and the next one back
    /// used in its place.
    /// </remarks>
    private static double Continued(
        double theta, double surface, double here, bool has1, double back1, bool has2, double back2, int reach)
    {
        double x = reach;

        if (theta >= 0.5)
        {
            return has1
                ? Quadratic(-1.0, back1, 0.0, here, theta, surface, x)
                : Linear(0.0, here, theta, surface, x);
        }

        if (has1 && has2)
        {
            return Quadratic(-2.0, back2, -1.0, back1, theta, surface, x);
        }

        if (has1)
        {
            return Linear(-1.0, back1, theta, surface, x);
        }

        // One free node, almost on the surface, and nothing behind it: the slope is not
        // known from this line, so it offers the surface's own potential.
        return surface;
    }

    private static double Linear(double x0, double y0, double x1, double y1, double x) =>
        y0 + ((y1 - y0) * (x - x0) / (x1 - x0));

    private static double Quadratic(double x0, double y0, double x1, double y1, double x2, double y2, double x) =>
        (y0 * (x - x1) * (x - x2) / ((x0 - x1) * (x0 - x2)))
        + (y1 * (x - x0) * (x - x2) / ((x1 - x0) * (x1 - x2)))
        + (y2 * (x - x0) * (x - x1) / ((x2 - x0) * (x2 - x1)));

    private static void Carry(
        Span<byte> state, Span<double> value, Span<double> sum, Span<int> count, int a, int b, int da, int db)
    {
        var a1 = a - da;
        var b1 = b - db;
        var a2 = a - (2 * da);
        var b2 = b - (2 * db);

        if (a1 < Low || a1 > High || b1 < Low || b1 > High || a2 < Low || a2 > High || b2 < Low || b2 > High)
        {
            return;
        }

        if (state[Slot(a1, b1)] is Unknown or Outside || state[Slot(a2, b2)] is Unknown or Outside)
        {
            return;
        }

        sum[Slot(a, b)] += (2.0 * value[Slot(a1, b1)]) - value[Slot(a2, b2)];
        count[Slot(a, b)]++;
    }
}
