using System.Runtime.CompilerServices;

using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace Einzel.Compute;

/// <summary>The size and spacings of a level, and which of its faces are mirrors.</summary>
/// <param name="CountX">Nodes along x.</param>
/// <param name="CountY">Nodes along y.</param>
/// <param name="CountZ">Nodes along z.</param>
/// <param name="HalfH2">Half the square of the spacing along x.</param>
/// <param name="AspectY">The square of the x spacing over the y spacing.</param>
/// <param name="AspectZ">The square of the x spacing over the z spacing.</param>
/// <param name="Mirrors">
/// A bit for each face that is a mirror, in the order of the stencil's arms: toward +x, -x, +y,
/// -y, +z, -z.
/// </param>
public readonly record struct LevelShape(
    int CountX, int CountY, int CountZ, double HalfH2, double AspectY, double AspectZ, int Mirrors)
{
    /// <summary>How many nodes there are.</summary>
    public int Nodes => CountX * CountY * CountZ;
}

/// <summary>What each node of a level is, and where conductor surfaces cut its arms.</summary>
public readonly ref struct LevelNodes
{
    /// <summary>The bit of a node whose potential is given.</summary>
    public const byte Held = 1 << 6;

    /// <summary>The bit of a node on a face of the grid, some of whose arms leave it.</summary>
    public const byte Edge = 1 << 7;

    /// <summary>
    /// A byte a node: bits 0 to 5 for the arms that are cut, <see cref="Held"/> for a node a
    /// conductor or a face holds, and <see cref="Edge"/> for one on a face of the grid.
    /// </summary>
    public ReadOnlySpan<byte> Flags { get; init; }

    /// <summary>How many arms are cut in the nodes before each run of eight.</summary>
    public ReadOnlySpan<int> Before { get; init; }

    /// <summary>How far along each cut arm its surface is, in node and then arm order.</summary>
    public ReadOnlySpan<double> Fractions { get; init; }

    /// <summary>What each of those surfaces holds, in volts.</summary>
    public ReadOnlySpan<double> Surfaces { get; init; }
}

/// <summary>A card that stopped working part of the way through a solve.</summary>
/// <param name="message">What it was doing.</param>
/// <param name="cause">What its driver said.</param>
public sealed class GraphicsCardException(string message, Exception cause) : Exception(message, cause);

/// <summary>
/// The finest level of a volume solve, held on a graphics card: its sweeps, its residual, and
/// the transfers to and from the level below, which stays on the processor.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every value is the one the processor's loop writes, to the last bit</b>, because each kernel
/// does that loop's arithmetic in that loop's order and none of them depends on the order nodes are
/// visited in. The reference is <c>PoissonSolver3D</c>, and a change there is a change here;
/// <c>CardSolveTests</c> compares the two, and so does the first solve of every process that uses
/// a card.
/// </para>
/// <para>
/// <b>Why the coarse levels are not here.</b> Their sweep reads nodes of its own color, so its
/// order is part of the answer (<c>GalerkinHierarchy3D.Smooth</c>), and keeping it takes a launch
/// for each of some three planes' worth of steps. A launch costs 9 microseconds, which is more
/// than such a step takes the processor.
/// </para>
/// </remarks>
public sealed class FinestLevel : IDisposable
{
    private readonly GraphicsCard _card;
    private readonly Accelerator _accelerator;
    private readonly Kernels _kernels;
    private readonly LevelShape _shape;
    private readonly List<MemoryBuffer> _held = [];
    private readonly Level _level;
    private ArrayView<double> _coarse;

    /// <summary>Puts a level on a card.</summary>
    /// <param name="card">The card, taken by the caller.</param>
    /// <param name="shape">The level's size and spacings.</param>
    /// <param name="nodes">What each node is.</param>
    /// <param name="potential">The potential to start from.</param>
    /// <param name="source">The right-hand side, or empty where it is zero everywhere.</param>
    /// <exception cref="ArgumentNullException"><paramref name="card"/> is null.</exception>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public FinestLevel(
        GraphicsCard card,
        LevelShape shape,
        LevelNodes nodes,
        ReadOnlySpan<double> potential,
        ReadOnlySpan<double> source)
    {
        ArgumentNullException.ThrowIfNull(card);

        _card = card;
        _accelerator = card.Accelerator;
        _shape = shape;

        try
        {
            _kernels = card.Kernels;
            _level = new Level
            {
                U = Send(potential),
                F = source.IsEmpty ? default : Send(source),
                R = Room<double>(shape.Nodes),
                Flags = Send(nodes.Flags),
                Before = Send(nodes.Before),
                Fractions = Send(nodes.Fractions),
                Surfaces = Send(nodes.Surfaces),
                CountX = shape.CountX,
                CountY = shape.CountY,
                CountZ = shape.CountZ,
                Mirrors = shape.Mirrors,
                HasSource = source.IsEmpty ? 0 : 1,
                Fused = card.DisturbForTest ? 1 : 0,
                HalfH2 = shape.HalfH2,
                AspectY = shape.AspectY,
                AspectZ = shape.AspectZ,
            };
        }
#pragma warning disable CA1031 // Whatever the driver throws, the caller has a processor to fall back on.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            Dispose();
            throw new GraphicsCardException("putting the mesh on the card", problem);
        }
    }

    /// <summary>What a level takes on the card, in bytes.</summary>
    /// <param name="nodes">Its nodes.</param>
    /// <param name="cutArms">Its cut arms.</param>
    /// <param name="source">Whether it has a right-hand side.</param>
    /// <returns>The bytes.</returns>
    /// <remarks>
    /// The potential and the residual, a source where there is one, a byte of flags and half a
    /// byte of counts a node, sixteen bytes a cut arm, and a coarse field of a little over an
    /// eighth of the nodes.
    /// </remarks>
    public static long BytesFor(long nodes, long cutArms, bool source) =>
        (nodes * ((source ? 24 : 16) + 1)) + (nodes / 2) + (nodes * 8 / 6) + (16 * cutArms) + (1L << 20);

    /// <summary>Relaxes the level once, both colors.</summary>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public void Smooth() => Try("relaxing", () =>
    {
        var half = (_shape.CountX + 1) / 2;

        for (var color = 0; color < 2; color++)
        {
            _kernels.Relax(half * _shape.CountY * _shape.CountZ, _level, color);
        }
    });

    /// <summary>Works out the residual, which stays on the card.</summary>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public void Residual() => Try("working out the residual", () => _kernels.Residual(_shape.Nodes, _level));

    /// <summary>Works out the residual and brings it back.</summary>
    /// <param name="into">Where to write it.</param>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public void Residual(Span<double> into)
    {
        Residual();
        Bring(_level.R, into);
    }

    /// <summary>Carries the residual last worked out to the level below.</summary>
    /// <param name="into">The coarse right-hand side, written whole.</param>
    /// <param name="countX">Coarse nodes along x.</param>
    /// <param name="countY">Coarse nodes along y.</param>
    /// <param name="countZ">Coarse nodes along z.</param>
    /// <param name="averaged">
    /// Whether to take a mean of the fine nodes about a coarse one, as the rediscretized hierarchy
    /// does, or their weighted sum, as the Galerkin one does.
    /// </param>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public void Restrict(Span<double> into, int countX, int countY, int countZ, bool averaged)
    {
        var length = into.Length;

        Try("carrying the residual down", () =>
            _kernels.Gather(
                length, _level, new Coarse(CoarseRoom(length), countX, countY, countZ, averaged ? 1 : 0)));

        Bring(_coarse, into);
    }

    /// <summary>Adds a correction from the level below, trilinearly.</summary>
    /// <param name="correction">The correction on the coarse level.</param>
    /// <param name="countX">Coarse nodes along x.</param>
    /// <param name="countY">Coarse nodes along y.</param>
    /// <param name="countZ">Coarse nodes along z.</param>
    /// <param name="averaged">
    /// Whether to add a mean of the coarse nodes about a fine one, as the rediscretized hierarchy
    /// does, or their weighted sum, as the Galerkin one does: the same number, rounded in another
    /// order.
    /// </param>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public void Correct(ReadOnlySpan<double> correction, int countX, int countY, int countZ, bool averaged)
    {
        var length = correction.Length;

        Try("making room for a correction", () => CoarseRoom(length));

        try
        {
            _coarse.CopyFromCPU(correction);
        }
#pragma warning disable CA1031 // As in Try, which a span cannot be carried into.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            throw new GraphicsCardException("sending a correction", problem);
        }

        Try("adding a correction", () =>
        {
            var add = averaged ? _kernels.AddMean : _kernels.AddWeighted;

            add(_shape.Nodes, _level, new Coarse(_coarse, countX, countY, countZ, 0));
        });
    }

    /// <summary>Brings the potential back.</summary>
    /// <param name="into">Where to write it.</param>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public void Read(Span<double> into) => Bring(_level.U, into);

    /// <summary>Lets go of everything held on the card.</summary>
    public void Dispose()
    {
        foreach (var buffer in _held)
        {
            try
            {
                buffer.Dispose();
            }
#pragma warning disable CA1031 // A card that has failed has nothing left to give back.
            catch (Exception)
#pragma warning restore CA1031
            {
                break;
            }
        }

        _held.Clear();
    }

    private void Try(string doing, Action work)
    {
        try
        {
            if (_card.FailAfterForTest is { } left && (_card.FailAfterForTest = left - 1) <= 0)
            {
                throw new InvalidOperationException("told to fail");
            }

            work();
        }
#pragma warning disable CA1031 // Whatever the driver throws, the caller has a processor to fall back on.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            throw new GraphicsCardException(doing, problem);
        }
    }

    private static void Bring(ArrayView<double> from, Span<double> into)
    {
        try
        {
            // Waits for the kernels before it, which is where a failure in one of them shows.
            from.SubView(0, into.Length).CopyToCPU(into);
        }
#pragma warning disable CA1031 // As in Try, which a span cannot be carried into.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            throw new GraphicsCardException("reading the card", problem);
        }
    }

    private ArrayView<double> CoarseRoom(int nodes)
    {
        if (_coarse.Length != nodes)
        {
            _coarse = Room<double>(nodes);
        }

        return _coarse;
    }

    private ArrayView<T> Room<T>(long length)
        where T : unmanaged
    {
        // A view of nothing is not a view a kernel can be handed.
        var buffer = _accelerator.Allocate1D<T>(Math.Max(1, length));

        _held.Add(buffer);

        return buffer.View;
    }

    private ArrayView<T> Send<T>(ReadOnlySpan<T> values)
        where T : unmanaged
    {
        var room = Room<T>(values.Length);

        if (!values.IsEmpty)
        {
            room.CopyFromCPU(values);
        }

        return room;
    }

    // ---- The kernels. Static, over value types, and each the body of one of PoissonSolver3D's loops. ----

    /// <summary>A product that is rounded before anything is added to it, as the processor's is.</summary>
    /// <remarks>
    /// <b>Every product in a kernel that a sum follows goes through here.</b> A plain one reaches
    /// NVIDIA's compiler without a rounding mode, which leaves it free to merge the product and the
    /// sum into one instruction that rounds once (PTX ISA, "mul"): measured on an RTX 4060 Ti, the
    /// last bit then differs in 23 percent of cases. A stated rounding mode forbids it. Nothing
    /// shows where a coefficient is a power of two, since that product is exact - which is why a
    /// mesh of cubes with no cut surface could not have caught it, and <c>CardCheck</c>'s did.
    /// There is no such instruction to ask for through OpenCL; a card there that merges the two is
    /// refused by the same check.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Times(double a, double b)
    {
        if (CudaAsm.IsSupported)
        {
            CudaAsm.Emit("mul.rn.f64 %0, %1, %2;", out double product, a, b);

            return product;
        }

        return a * b;
    }

    /// <summary>One color of a sweep: PoissonSolver3D.SmoothRow.</summary>
    private static void Relax(Index1D index, Level level, int color)
    {
        var half = (level.CountX + 1) / 2;
        var row = index / half;
        var k = row / level.CountY;
        var j = row - (k * level.CountY);
        var i = (2 * (index - (row * half))) + ((j + k + color) & 1);

        if (i >= level.CountX)
        {
            return;
        }

        var node = i + (level.CountX * (j + (level.CountY * k)));
        var flags = level.Flags[node];

        if ((flags & LevelNodes.Held) != 0)
        {
            return;
        }

        Stencil(level, node, flags, i, j, k, out var sum, out var weight);

        var given = level.HasSource != 0 ? level.F[node] : 0.0;

        level.U[node] = (sum - Times(level.HalfH2, given)) / weight;
    }

    /// <summary>The residual at a node: PoissonSolver3D.ResidualRow.</summary>
    private static void WriteResidual(Index1D node, Level level)
    {
        var flags = level.Flags[node];

        if ((flags & LevelNodes.Held) != 0)
        {
            level.R[node] = 0.0;
            return;
        }

        var row = node / level.CountX;
        var k = row / level.CountY;

        Stencil(
            level, node, flags, node - (row * level.CountX), row - (k * level.CountY), k, out var sum, out var weight);

        var given = level.HasSource != 0 ? level.F[node] : 0.0;

        level.R[node] = given - ((sum - Times(weight, level.U[node])) / level.HalfH2);

        if (level.Fused != 0)
        {
            // What one rounding instead of two leaves, near enough: half a unit in the last place.
            level.R[node] *= 1.0 + (1.0 / (1L << 52));
        }
    }

    /// <summary>The six arms and their weights: PoissonSolver3D.Stencil.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Stencil(
        in Level level, int node, byte flags, int i, int j, int k, out double sum, out double weight)
    {
        var plane = level.CountX * level.CountY;

        double east, west, north, south, up, down;
        double alongX, alongY, alongZ;

        if (flags == 0)
        {
            // Nothing cut and no face: every fraction is one, dividing by one is exact, and the
            // weights are the same for every such node.
            east = level.U[node + 1];
            west = level.U[node - 1];
            north = level.U[node + level.CountX];
            south = level.U[node - level.CountX];
            up = level.U[node + plane];
            down = level.U[node - plane];

            alongX = 0.5;
            alongY = level.AspectY / 2.0;
            alongZ = level.AspectZ / 2.0;

            sum = Times(alongX, west + east) + Times(alongY, south + north) + Times(alongZ, down + up);
            weight = Times(alongX, 2.0) + Times(alongY, 2.0) + Times(alongZ, 2.0);

            return;
        }

        Arm(level, node, flags, 0, 1, i < level.CountX - 1, out east, out var fEast);
        Arm(level, node, flags, 1, -1, i > 0, out west, out var fWest);
        Arm(level, node, flags, 2, level.CountX, j < level.CountY - 1, out north, out var fNorth);
        Arm(level, node, flags, 3, -level.CountX, j > 0, out south, out var fSouth);
        Arm(level, node, flags, 4, plane, k < level.CountZ - 1, out up, out var fUp);
        Arm(level, node, flags, 5, -plane, k > 0, out down, out var fDown);

        alongX = 1.0 / (fWest + fEast);
        alongY = level.AspectY / (fSouth + fNorth);
        alongZ = level.AspectZ / (fDown + fUp);

        sum = Times(alongX, (west / fWest) + (east / fEast))
            + Times(alongY, (south / fSouth) + (north / fNorth))
            + Times(alongZ, (down / fDown) + (up / fUp));

        weight = Times(alongX, (1.0 / fWest) + (1.0 / fEast))
            + Times(alongY, (1.0 / fSouth) + (1.0 / fNorth))
            + Times(alongZ, (1.0 / fDown) + (1.0 / fUp));
    }

    /// <summary>One arm: a surface, a neighbor, or beyond a face: PoissonSolver3D.Arm.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Arm(
        in Level level, int node, byte flags, int arm, int step, bool inside, out double value, out double fraction)
    {
        fraction = 1.0;

        if ((flags & (1 << arm)) != 0)
        {
            // The cut arms before this one: the count for the run of eight, and those of the
            // nodes and arms before it in the run (CutLinks3D.Slot).
            var first = node & ~7;
            var slot = level.Before[node >> 3];

            for (var earlier = first; earlier < node; earlier++)
            {
                slot += Bits(level.Flags[earlier] & 0x3F);
            }

            slot += Bits(flags & ((1 << arm) - 1));

            fraction = level.Fractions[slot];
            value = level.Surfaces[slot];

            return;
        }

        value = inside ? level.U[node + step]
            : (level.Mirrors & (1 << arm)) != 0 ? level.U[node - step]
            : 0.0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Bits(int six)
    {
        six -= (six >> 1) & 0x55;
        six = (six & 0x33) + ((six >> 2) & 0x33);

        return (six + (six >> 4)) & 0x0F;
    }

    /// <summary>
    /// A coarse node's share of the residual: GalerkinHierarchy3D.RestrictRow, or, averaged,
    /// PoissonSolver3D.RestrictRow.
    /// </summary>
    private static void Gather(Index1D index, Level level, Coarse coarse)
    {
        var row = index / coarse.CountX;
        var ck = row / coarse.CountY;
        var cj = row - (ck * coarse.CountY);
        var ci = index - (row * coarse.CountX);

        var total = 0.0;
        var weights = 0.0;

        for (var dk = -1; dk <= 1; dk++)
        {
            for (var dj = -1; dj <= 1; dj++)
            {
                for (var di = -1; di <= 1; di++)
                {
                    var i = (2 * ci) + di;
                    var j = (2 * cj) + dj;
                    var k = (2 * ck) + dk;

                    if (i < 0 || j < 0 || k < 0 || i >= level.CountX || j >= level.CountY || k >= level.CountZ)
                    {
                        continue;
                    }

                    // Powers of two, so either loop's product of three is this one exactly. A held
                    // node's residual is zero, which adds nothing where the other loop skips it.
                    var weight = (di == 0 ? 2.0 : 1.0) * (dj == 0 ? 2.0 : 1.0) * (dk == 0 ? 2.0 : 1.0);

                    weight = coarse.Averaged != 0 ? weight : weight / 64.0;

                    total += Times(weight, level.R[i + (level.CountX * (j + (level.CountY * k)))]);
                    weights += weight;
                }
            }
        }

        coarse.Values[index] = coarse.Averaged != 0 ? total / weights : total;
    }

    /// <summary>The correction as a weighted sum: GalerkinHierarchy3D.ApplyRow.</summary>
    private static void AddWeighted(Index1D node, Level level, Coarse coarse)
    {
        if ((level.Flags[node] & LevelNodes.Held) != 0)
        {
            return;
        }

        Place(node, level, out var i, out var j, out var k);

        var total = 0.0;

        for (var dk = -(k & 1); dk <= (k & 1); dk += 2)
        {
            for (var dj = -(j & 1); dj <= (j & 1); dj += 2)
            {
                for (var di = -(i & 1); di <= (i & 1); di += 2)
                {
                    var ci = (i - di) / 2;
                    var cj = (j - dj) / 2;
                    var ck = (k - dk) / 2;

                    if (ci >= coarse.CountX || cj >= coarse.CountY || ck >= coarse.CountZ)
                    {
                        continue;
                    }

                    var weight = (di == 0 ? 1.0 : 0.5) * (dj == 0 ? 1.0 : 0.5) * (dk == 0 ? 1.0 : 0.5);

                    total += Times(weight, coarse.Values[ci + (coarse.CountX * (cj + (coarse.CountY * ck)))]);
                }
            }
        }

        level.U[node] += total;
    }

    /// <summary>The correction as a mean: PoissonSolver3D.ProlongRow.</summary>
    private static void AddMean(Index1D node, Level level, Coarse coarse)
    {
        if ((level.Flags[node] & LevelNodes.Held) != 0)
        {
            return;
        }

        Place(node, level, out var i, out var j, out var k);

        var total = 0.0;

        for (var dk = 0; dk <= (k & 1); dk++)
        {
            for (var dj = 0; dj <= (j & 1); dj++)
            {
                for (var di = 0; di <= (i & 1); di++)
                {
                    var ci = IntrinsicMath.Min((i / 2) + di, coarse.CountX - 1);
                    var cj = IntrinsicMath.Min((j / 2) + dj, coarse.CountY - 1);
                    var ck = IntrinsicMath.Min((k / 2) + dk, coarse.CountZ - 1);

                    total += coarse.Values[ci + (coarse.CountX * (cj + (coarse.CountY * ck)))];
                }
            }
        }

        level.U[node] += total / ((1 + (i & 1)) * (1 + (j & 1)) * (1 + (k & 1)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Place(int node, in Level level, out int i, out int j, out int k)
    {
        var row = node / level.CountX;

        k = row / level.CountY;
        j = row - (k * level.CountY);
        i = node - (row * level.CountX);
    }

    /// <summary>The kernels compiled for a card, once: asking the library again takes it 10 ms or more.</summary>
    internal sealed class Kernels(Accelerator accelerator)
    {
        public Action<Index1D, Level, int> Relax { get; } =
            accelerator.LoadAutoGroupedStreamKernel<Index1D, Level, int>(FinestLevel.Relax);

        public Action<Index1D, Level> Residual { get; } =
            accelerator.LoadAutoGroupedStreamKernel<Index1D, Level>(WriteResidual);

        public Action<Index1D, Level, Coarse> Gather { get; } =
            accelerator.LoadAutoGroupedStreamKernel<Index1D, Level, Coarse>(FinestLevel.Gather);

        public Action<Index1D, Level, Coarse> AddMean { get; } =
            accelerator.LoadAutoGroupedStreamKernel<Index1D, Level, Coarse>(FinestLevel.AddMean);

        public Action<Index1D, Level, Coarse> AddWeighted { get; } =
            accelerator.LoadAutoGroupedStreamKernel<Index1D, Level, Coarse>(FinestLevel.AddWeighted);
    }

    /// <summary>The level as a kernel sees it.</summary>
    internal struct Level
    {
        public ArrayView<double> U;
        public ArrayView<double> F;
        public ArrayView<double> R;
        public ArrayView<byte> Flags;
        public ArrayView<int> Before;
        public ArrayView<double> Fractions;
        public ArrayView<double> Surfaces;
        public int CountX;
        public int CountY;
        public int CountZ;
        public int Mirrors;
        public int HasSource;
        public int Fused;
        public double HalfH2;
        public double AspectY;
        public double AspectZ;
    }

    /// <summary>The level below as a kernel sees it.</summary>
    internal readonly struct Coarse(ArrayView<double> values, int countX, int countY, int countZ, int averaged)
    {
        public readonly ArrayView<double> Values = values;
        public readonly int CountX = countX;
        public readonly int CountY = countY;
        public readonly int CountZ = countZ;
        public readonly int Averaged = averaged;
    }
}
