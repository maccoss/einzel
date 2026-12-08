using Einzel.Core.Numerics;
using Einzel.Core.Results;

namespace Einzel.Fields.Solved;

/// <summary>
/// Solved potentials kept for a session, so that a solve whose geometry is one already solved
/// and whose applied potentials are a combination of ones already solved is answered by
/// adding those solutions up.
/// </summary>
/// <remarks>
/// <para>
/// <b>The discrete problem is linear in what is applied.</b> A mask says which nodes are
/// fixed and where each surface cuts an arm - the operator - and what potential each fixed
/// node and each cut holds - the boundary data. Two masks with the same operator differ only
/// in boundary data, and the solution of a sum of boundary data is the sum of the solutions.
/// So nothing here knows about electrodes: the operator is compared mask against mask, and
/// the boundary data is the vector of numbers the mask holds.
/// </para>
/// <para>
/// <b>What that buys an interactive session.</b> A voltage dragged in a window changes the
/// boundary data along a line, <c>b(p) = b0 + p b1</c>, so after two solves at two values
/// every further value is in the span of what is held, and is a sum rather than a solve.
/// Several voltages span a few more dimensions and cost that many solves, once each.
/// </para>
/// <para>
/// <b>What a reused field is, and is not.</b> Each held solution met its own tolerance, so a
/// combination is within the sum of the coefficients' magnitudes times that; a combination
/// whose coefficients are large against what they produce (a small difference of large
/// solutions) is refused and solved instead. It is not the bits a fresh solve would give,
/// which is why nothing uses this unless a caller opts in for its own flow (<see cref="Use"/>):
/// a run from the command line never does, and its numbers are a fresh solve's.
/// </para>
/// </remarks>
public sealed class SolveReuse
{
    /// <summary>How many solutions are held for one geometry before the oldest is let go.</summary>
    public const int SolutionsPerGeometry = 6;

    /// <summary>How many geometries are held before the least recently used is let go.</summary>
    public const int Geometries = 4;

    /// <summary>
    /// How many node values are kept in all, 512 MiB of them: the held solutions, and the mask
    /// each geometry is recognized by. Past it the least recently used geometry is let go, and
    /// a field too large to hold with its mask is never held.
    /// </summary>
    public const long NodesHeld = 64L * 1024 * 1024;

    /// <summary>
    /// What a kept plane mask weighs, in node values a node: a flag, a potential, and a
    /// fraction and a potential for each of four arms - 73 bytes.
    /// </summary>
    private const long PlaneMaskValues = 10;

    /// <summary>What a kept volume mask weighs, in node values a node: its cut arms are stored sparsely.</summary>
    private const long VolumeMaskValues = 2;

    /// <summary>
    /// The most the coefficients' weighted magnitudes may exceed what they add up to. A
    /// combination past it is a small difference of large solutions, whose error is the
    /// large solutions'.
    /// </summary>
    public const double LargestAmplification = 16.0;

    /// <summary>
    /// How far outside the span of the others a held solution's boundary data must lie to
    /// count as a direction of its own: a millionth of its own size, squared here.
    /// </summary>
    private const double IndependenceSquared = 1e-12;

    private static readonly AsyncLocal<SolveReuse?> Ambient = new();

    private readonly object _gate = new();
    private readonly List<Geometry> _geometries = [];

    /// <summary>The cache in use in this flow, or null where none was asked for.</summary>
    public static SolveReuse? Current => Ambient.Value;

    /// <summary>How many solves were answered by adding held solutions up.</summary>
    public int Reused { get; private set; }

    /// <summary>How many solves were done and remembered.</summary>
    public int Solved { get; private set; }

    /// <summary>Makes this the cache in use in the calling flow until the result is disposed.</summary>
    /// <returns>What restores the flow's previous cache.</returns>
    public IDisposable Use()
    {
        var previous = Ambient.Value;
        Ambient.Value = this;
        return new Restore(previous);
    }

    /// <summary>Takes any cache out of the calling flow until the result is disposed.</summary>
    /// <returns>What restores the flow's previous cache.</returns>
    public static IDisposable None()
    {
        var previous = Ambient.Value;
        Ambient.Value = null;
        return new Restore(previous);
    }

    /// <summary>Answers a solve from what is held, where it can be.</summary>
    /// <param name="mask">The problem.</param>
    /// <param name="tolerance">The tolerance asked for.</param>
    /// <param name="potential">The combined potential.</param>
    /// <param name="report">A report saying the field was reused, carrying the held solves' warnings.</param>
    /// <returns>Whether the solve was answered.</returns>
    internal bool TryCombine(DirichletMask mask, double tolerance, out ScalarField2D? potential, out SolveReport? report) =>
        TryCombine(
            mask,
            tolerance,
            static parts =>
            {
                // A plane field's copy carries its values and not its edges, and the interpolant
                // reads the edges to know a mirror from a wall: without them the axis of an
                // axisymmetric solve is extrapolated across, where it should be reflected.
                var first = parts[0].Field;
                var sum = first.Clone();

                sum.LeftEdge = first.LeftEdge;
                sum.RightEdge = first.RightEdge;
                sum.BottomEdge = first.BottomEdge;
                sum.TopEdge = first.TopEdge;
                sum.Values.Clear();

                foreach (var (field, weight) in parts)
                {
                    sum.AddScaled(field, weight);
                }

                return sum;
            },
            out potential,
            out report);

    /// <summary>Answers a volume solve from what is held, where it can be.</summary>
    /// <param name="mask">The problem.</param>
    /// <param name="tolerance">The tolerance asked for.</param>
    /// <param name="potential">The combined potential.</param>
    /// <param name="report">A report saying the field was reused, carrying the held solves' warnings.</param>
    /// <returns>Whether the solve was answered.</returns>
    internal bool TryCombine(DirichletMask3D mask, double tolerance, out ScalarField3D? potential, out SolveReport? report) =>
        TryCombine(
            mask,
            tolerance,
            static parts =>
            {
                var sum = parts[0].Field.Clone();
                var into = sum.Values;

                into.Clear();

                foreach (var (field, weight) in parts)
                {
                    var from = field.Values;

                    for (var n = 0; n < into.Length; n++)
                    {
                        into[n] += weight * from[n];
                    }
                }

                return sum;
            },
            out potential,
            out report);

    private bool TryCombine<TField>(
        IReusableMask mask,
        double tolerance,
        Func<List<(TField Field, double Weight)>, TField> add,
        out TField? potential,
        out SolveReport? report)
        where TField : class
    {
        potential = null;
        report = null;

        lock (_gate)
        {
            var geometry = Find(mask);

            if (geometry is null)
            {
                return false;
            }

            var held = geometry.Solutions.Where(s => s.Tolerance <= tolerance).ToList();

            if (held.Count == 0)
            {
                return false;
            }

            var wanted = BoundaryOf(mask);
            var coefficients = Combination(held, wanted);

            if (coefficients is null)
            {
                return false;
            }

            var parts = new List<(TField Field, double Weight)>();

            for (var k = 0; k < held.Count; k++)
            {
                if (coefficients[k] != 0.0)
                {
                    parts.Add(((TField)held[k].Potential, coefficients[k]));
                }
            }

            // Nothing applied: any held solution at zero weight is the zero field.
            if (parts.Count == 0)
            {
                parts.Add(((TField)held[0].Potential, 0.0));
            }

            var combined = add(parts);

            var used = held.Where((_, k) => coefficients[k] != 0.0).ToList();

            potential = combined;
            report = new SolveReport(
                Converged: used.All(s => s.Report.Converged),
                Cycles: 0,
                InitialResidual: 0.0,
                FinalResidual: 0.0,
                ConvergenceFactor: 0.0)
            {
                Levels = held[0].Report.Levels,
                Reused = true,
                Warnings =
                [
                    .. used.SelectMany(s => s.Report.Warnings).DistinctBy(w => w.Code),
                    new ValidityWarning(
                        "field.reused",
                        $"this field was added up from {used.Count} solution(s) of the same geometry held "
                        + "from earlier in this session, not solved afresh. It is within the solve's "
                        + "tolerance of a fresh solve and is not the same bits; a run from the command "
                        + "line always solves",
                        WarningSeverity.Provenance),
                ],
            };

            Reused++;
            return true;
        }
    }

    /// <summary>Keeps a solve for later.</summary>
    /// <param name="mask">The problem that was solved.</param>
    /// <param name="tolerance">The tolerance it was solved to.</param>
    /// <param name="potential">Its solution.</param>
    /// <param name="report">How the solve went.</param>
    internal void Remember(DirichletMask mask, double tolerance, ScalarField2D potential, SolveReport report) =>
        Remember(mask, tolerance, potential, potential.Values.Length, PlaneMaskValues, report);

    /// <summary>Keeps a volume solve for later.</summary>
    /// <param name="mask">The problem that was solved.</param>
    /// <param name="tolerance">The tolerance it was solved to.</param>
    /// <param name="potential">Its solution.</param>
    /// <param name="report">How the solve went.</param>
    internal void Remember(DirichletMask3D mask, double tolerance, ScalarField3D potential, SolveReport report) =>
        Remember(mask, tolerance, potential, potential.Values.Length, VolumeMaskValues, report);

    private void Remember(
        IReusableMask mask, double tolerance, object potential, long nodes, long maskValuesPerNode, SolveReport report)
    {
        // A field too large to hold beside the rest is not held: the session then solves
        // that geometry every time, as it would with no cache.
        if (nodes * (1 + maskValuesPerNode) > NodesHeld)
        {
            lock (_gate)
            {
                Solved++;
            }

            return;
        }

        lock (_gate)
        {
            Solved++;

            var geometry = Find(mask);

            if (geometry is null)
            {
                geometry = new Geometry(mask, nodes * maskValuesPerNode);
                _geometries.Add(geometry);

                if (_geometries.Count > Geometries)
                {
                    _geometries.RemoveAt(0);
                }
            }

            geometry.Solutions.Add(new Solution(BoundaryOf(mask), potential, nodes, tolerance, report));

            if (geometry.Solutions.Count > SolutionsPerGeometry)
            {
                geometry.Solutions.RemoveAt(0);
            }

            // The least recently used geometry gives up its oldest solutions first, and
            // never the one just added.
            while (_geometries.Sum(g => g.MaskValues + g.Solutions.Sum(h => h.Nodes)) > NodesHeld)
            {
                // A geometry other than the one just solved goes whole, its mask with it; the
                // one just solved gives up its older solutions.
                var oldest = _geometries[0];

                if (!ReferenceEquals(oldest, geometry))
                {
                    _geometries.RemoveAt(0);
                }
                else if (geometry.Solutions.Count > 1)
                {
                    geometry.Solutions.RemoveAt(0);
                }
                else
                {
                    break;
                }
            }
        }
    }

    private Geometry? Find(IReusableMask mask)
    {
        for (var k = _geometries.Count - 1; k >= 0; k--)
        {
            if (_geometries[k].Operator.SameOperatorAs(mask))
            {
                var found = _geometries[k];

                // Most recently used last, so the first is the one to let go.
                _geometries.RemoveAt(k);
                _geometries.Add(found);
                return found;
            }
        }

        return null;
    }

    private static double[] BoundaryOf(IReusableMask mask)
    {
        var boundary = GridArrays.New<double>(mask.BoundaryLength);
        mask.ReadBoundary(boundary);
        return boundary;
    }

    /// <summary>
    /// The coefficients that make the wanted boundary data out of the held ones, or null
    /// where none do to rounding, or where they do only by cancellation.
    /// </summary>
    private static double[]? Combination(List<Solution> held, double[] wanted)
    {
        var count = held.Count;
        var scale = Largest(wanted);

        if (scale == 0.0)
        {
            // Nothing applied: the solution is zero, and any held geometry says so.
            return new double[count];
        }

        // Least squares by the normal equations, over an independent subset of what is held.
        // Two held solutions of the same applied pattern (one voltage solved at two values,
        // or at two tolerances) are multiples of each other, and a singular system answers
        // with noise; so each is taken only if it is not already in the span of those taken,
        // the tightest solves first.
        var order = Enumerable.Range(0, count).OrderBy(k => held[k].Tolerance).ToList();
        var taken = new List<int>();

        foreach (var candidate in order)
        {
            var self = Dot(held[candidate].Boundary, held[candidate].Boundary);

            if (!(self > 0.0))
            {
                continue;
            }

            if (taken.Count > 0)
            {
                var projection = Solve(held, taken, held[candidate].Boundary);

                if (projection is null)
                {
                    continue;
                }

                var explained = 0.0;

                for (var t = 0; t < taken.Count; t++)
                {
                    explained += projection[t] * Dot(held[taken[t]].Boundary, held[candidate].Boundary);
                }

                // What is left of it outside the span, squared, against itself.
                if (!(self - explained > IndependenceSquared * self))
                {
                    continue;
                }
            }

            taken.Add(candidate);
        }

        var fitted = taken.Count == 0 ? null : Solve(held, taken, wanted);

        if (fitted is null)
        {
            return null;
        }

        var coefficients = new double[count];

        for (var t = 0; t < taken.Count; t++)
        {
            coefficients[taken[t]] = fitted[t];
        }

        var amplification = 0.0;

        for (var k = 0; k < count; k++)
        {
            amplification += Math.Abs(coefficients[k]) * held[k].Scale;
        }

        if (!(amplification <= LargestAmplification * scale))
        {
            return null;
        }

        // Exact to rounding, element by element: a least-squares fit that is merely close
        // is a different instrument.
        var allowed = 1e-11 * Math.Max(scale, amplification);

        for (var m = 0; m < wanted.Length; m++)
        {
            var sum = 0.0;

            for (var k = 0; k < count; k++)
            {
                sum += coefficients[k] * held[k].Boundary[m];
            }

            if (!(Math.Abs(sum - wanted[m]) <= allowed))
            {
                return null;
            }
        }

        return coefficients;
    }

    /// <summary>The least-squares coefficients of a vector over some of the held ones.</summary>
    private static double[]? Solve(List<Solution> held, List<int> taken, double[] target)
    {
        var size = taken.Count;
        var normal = new double[size, size + 1];

        for (var a = 0; a < size; a++)
        {
            for (var b = a; b < size; b++)
            {
                normal[a, b] = normal[b, a] = Dot(held[taken[a]].Boundary, held[taken[b]].Boundary);
            }

            normal[a, size] = Dot(held[taken[a]].Boundary, target);
        }

        return Eliminate(normal, size);
    }

    private static double[]? Eliminate(double[,] system, int count)
    {
        for (var column = 0; column < count; column++)
        {
            var pivot = column;

            for (var row = column + 1; row < count; row++)
            {
                if (Math.Abs(system[row, column]) > Math.Abs(system[pivot, column]))
                {
                    pivot = row;
                }
            }

            if (!(Math.Abs(system[pivot, column]) > 0.0))
            {
                return null;
            }

            for (var k = 0; k <= count; k++)
            {
                (system[column, k], system[pivot, k]) = (system[pivot, k], system[column, k]);
            }

            for (var row = column + 1; row < count; row++)
            {
                var factor = system[row, column] / system[column, column];

                for (var k = column; k <= count; k++)
                {
                    system[row, k] -= factor * system[column, k];
                }
            }
        }

        var solution = new double[count];

        for (var row = count - 1; row >= 0; row--)
        {
            var sum = system[row, count];

            for (var k = row + 1; k < count; k++)
            {
                sum -= system[row, k] * solution[k];
            }

            solution[row] = sum / system[row, row];

            if (!double.IsFinite(solution[row]))
            {
                return null;
            }
        }

        return solution;
    }

    private static double Dot(double[] a, double[] b)
    {
        var sum = 0.0;

        for (var m = 0; m < a.Length; m++)
        {
            sum += a[m] * b[m];
        }

        return sum;
    }

    private static double Largest(double[] values)
    {
        var largest = 0.0;

        foreach (var value in values)
        {
            largest = Math.Max(largest, Math.Abs(value));
        }

        return largest;
    }

    private sealed class Geometry(IReusableMask @operator, long maskValues)
    {
        public long MaskValues { get; } = maskValues;

        public IReusableMask Operator { get; } = @operator;

        public List<Solution> Solutions { get; } = [];
    }

    private sealed class Solution(double[] boundary, object potential, long nodes, double tolerance, SolveReport report)
    {
        public long Nodes { get; } = nodes;

        public double[] Boundary { get; } = boundary;

        public double Scale { get; } = Largest(boundary);

        public object Potential { get; } = potential;

        public double Tolerance { get; } = tolerance;

        public SolveReport Report { get; } = report;
    }

    private sealed class Restore(SolveReuse? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}

/// <summary>What a mask offers a <see cref="SolveReuse"/>: its operator to compare, its boundary data to read.</summary>
internal interface IReusableMask
{
    /// <summary>How many numbers the mask applies.</summary>
    int BoundaryLength { get; }

    /// <summary>Whether another mask poses the same discrete operator.</summary>
    /// <param name="other">The other mask.</param>
    bool SameOperatorAs(IReusableMask other);

    /// <summary>Reads what the mask applies, in an order the operator alone decides.</summary>
    /// <param name="into">Where to write.</param>
    void ReadBoundary(Span<double> into);
}
