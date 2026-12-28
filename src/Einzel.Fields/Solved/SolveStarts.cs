using System.Collections.Concurrent;
using Einzel.Core.Numerics;
using Einzel.Core.Results;

namespace Einzel.Fields.Solved;

/// <summary>The potentials one evaluation solved, in the order it solved them.</summary>
/// <remarks>A solve that did not converge is counted and not kept: nothing should start from it.</remarks>
public sealed class SolvedPotentials
{
    private readonly ConcurrentDictionary<int, (object Grid, double[] Values)> _solved = new();

    /// <summary>How many are held.</summary>
    public int Count => _solved.Count;

    internal void Keep(int order, object grid, ReadOnlySpan<double> values, bool converged)
    {
        if (converged)
        {
            var kept = GridArrays.New<double>(values.Length);
            values.CopyTo(kept);
            _solved[order] = (grid, kept);
        }
    }

    internal double[]? On(object grid, int order) =>
        _solved.TryGetValue(order, out var held) && SameMesh(held.Grid, grid) ? held.Values : null;

    internal IEnumerable<(int Order, object Grid, double[] Values)> All() =>
        _solved.OrderBy(one => one.Key).Select(one => (one.Key, one.Value.Grid, one.Value.Values));

    private static bool SameMesh(object one, object other) => (one, other) switch
    {
        (Grid2D a, Grid2D b) => a.CountX == b.CountX && a.CountY == b.CountY
            && a.OriginX == b.OriginX && a.OriginY == b.OriginY
            && a.SpacingX == b.SpacingX && a.SpacingY == b.SpacingY,
        (Grid3D a, Grid3D b) => a.CountX == b.CountX && a.CountY == b.CountY && a.CountZ == b.CountZ
            && a.OriginX == b.OriginX && a.OriginY == b.OriginY && a.OriginZ == b.OriginZ
            && a.SpacingX == b.SpacingX && a.SpacingY == b.SpacingY && a.SpacingZ == b.SpacingZ,
        _ => false,
    };
}

/// <summary>
/// Where the solves of a study start: from the model as declared, moved by how the potential was
/// seen to answer to each parameter.
/// </summary>
/// <remarks>
/// <para>
/// <b>A start and never an answer.</b> FLD-1's weighted sum - the nominal potential plus each
/// parameter's offset times its derivative - is first-order wrong at a node a surface sweeps past, by
/// 2e-5 to 0.2 of the applied potential on the shipped instruments for tolerances of 10 to 100
/// microns, where FLD-2 allows one part in a million. So every solve that starts from it is carried to
/// the residual a solve from nothing would have to reach. What the start decides is how many cycles
/// that takes; a bad one costs time and cannot cost accuracy.
/// </para>
/// <para>
/// <b>Matched by order.</b> The n-th solve of an evaluation starts from the n-th of the nominal's,
/// where the two are on one mesh. A parameter that moves the mesh leaves nothing to start from, and
/// that solve is the one it always was.
/// </para>
/// <para>
/// Not the bits a solve from nothing gives, so nothing starts this way unless the calling flow asks.
/// </para>
/// </remarks>
public sealed class SolveStarts
{
    /// <summary>The code a field solved this way carries.</summary>
    public const string Code = "field.started-from-solved";

    private static readonly AsyncLocal<Flow?> Ambient = new();

    private readonly SolvedPotentials _nominal;
    private readonly ConcurrentDictionary<string, SolvedPotentials> _slopes = new(StringComparer.Ordinal);

    /// <summary>Starts from the potentials of the model as declared.</summary>
    /// <param name="nominal">What its evaluation solved.</param>
    /// <exception cref="ArgumentNullException"><paramref name="nominal"/> is null.</exception>
    public SolveStarts(SolvedPotentials nominal)
    {
        ArgumentNullException.ThrowIfNull(nominal);

        _nominal = nominal;
    }

    /// <summary>Learns how the potentials answer to one parameter, from both ends of its range.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="low">What was solved at the low end.</param>
    /// <param name="high">What was solved at the high end.</param>
    /// <param name="width">From one end to the other, in SI units.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>Solves missing at either end, or on another mesh there, are left without a slope.</remarks>
    public void Learn(string parameter, SolvedPotentials low, SolvedPotentials high, double width)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        ArgumentNullException.ThrowIfNull(low);
        ArgumentNullException.ThrowIfNull(high);

        if (!(width > 0.0))
        {
            return;
        }

        var slope = new SolvedPotentials();

        foreach (var (order, grid, _) in _nominal.All())
        {
            if (low.On(grid, order) is not { } from || high.On(grid, order) is not { } to)
            {
                continue;
            }

            var by = GridArrays.New<double>(from.Length);

            for (var node = 0; node < by.Length; node++)
            {
                by[node] = (to[node] - from[node]) / width;
            }

            slope.Keep(order, grid, by, converged: true);
        }

        _slopes[parameter] = slope;
    }

    /// <summary>Keeps what the calling flow solves, until disposed.</summary>
    /// <param name="into">Where to keep it.</param>
    /// <returns>What ends it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
    public static IDisposable Keeping(SolvedPotentials into)
    {
        ArgumentNullException.ThrowIfNull(into);

        return Enter(new Flow(null, null, into));
    }

    /// <summary>Starts the calling flow's solves from here, until disposed.</summary>
    /// <param name="offsets">How far each parameter is from its declared value, in SI units, or null for the declared model's own potentials.</param>
    /// <param name="keep">Where to keep what is solved, or null.</param>
    /// <returns>What ends it.</returns>
    public IDisposable Use(IReadOnlyDictionary<string, double>? offsets = null, SolvedPotentials? keep = null) =>
        Enter(new Flow(this, offsets, keep));

    /// <summary>The place of the solve about to be done in the calling flow, or null where nothing is kept or started.</summary>
    internal static Place? Next(object grid) => Ambient.Value is { } flow ? new Place(flow, flow.Take(), grid) : null;

    private static Undo Enter(Flow flow)
    {
        var before = Ambient.Value;
        Ambient.Value = flow;

        return new Undo(before);
    }

    private double[]? For(object grid, int order, IReadOnlyDictionary<string, double>? offsets)
    {
        if (_nominal.On(grid, order) is not { } nominal)
        {
            return null;
        }

        var start = GridArrays.New<double>(nominal.Length);
        nominal.CopyTo(start, 0);

        foreach (var (parameter, by) in offsets ?? new Dictionary<string, double>())
        {
            if (by == 0.0 || !_slopes.TryGetValue(parameter, out var known) || known.On(grid, order) is not { } slope)
            {
                continue;
            }

            for (var node = 0; node < start.Length; node++)
            {
                start[node] += by * slope[node];
            }
        }

        return start;
    }

    /// <summary>One solve's place in its evaluation.</summary>
    internal sealed class Place(Flow flow, int order, object grid)
    {
        /// <summary>The potential to start from, or null for nothing.</summary>
        public double[]? Start() => flow.From?.For(grid, order, flow.Offsets);

        /// <summary>Keeps what was solved, where the flow keeps it, and says where it started.</summary>
        public SolveReport Done(ReadOnlySpan<double> values, SolveReport report, bool started)
        {
            flow.Keep?.Keep(order, grid, values, report.Converged);

            return started
                ? report with
                {
                    Warnings =
                    [
                        .. report.Warnings,
                        new ValidityWarning(
                            Code,
                            "this field was solved starting from the study's other fields and not from nothing. "
                            + "It meets the same residual, and is not the same bits",
                            WarningSeverity.Provenance),
                    ],
                }
                : report;
        }
    }

    /// <summary>What one evaluation starts from and keeps.</summary>
    internal sealed class Flow(SolveStarts? from, IReadOnlyDictionary<string, double>? offsets, SolvedPotentials? keep)
    {
        private int _next = -1;

        public SolveStarts? From => from;

        public IReadOnlyDictionary<string, double>? Offsets => offsets;

        public SolvedPotentials? Keep => keep;

        public int Take() => Interlocked.Increment(ref _next);
    }

    private sealed class Undo(Flow? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}
