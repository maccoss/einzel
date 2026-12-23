using System.Globalization;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;

namespace Einzel.Sweeps;

/// <summary>Which way an objective is better.</summary>
/// <remarks>
/// Stated rather than assumed, because the alternative is a caller remembering to
/// negate a resolving power and eventually not doing so. A sign error in an
/// objective does not throw; it quietly returns the worst design in the box and
/// looks like a result.
/// </remarks>
public enum ObjectiveSense
{
    /// <summary>Smaller is better. Aberration coefficients, spot sizes, envelopes.</summary>
    Minimize,

    /// <summary>Larger is better. Resolving power, transmission, acceptance.</summary>
    Maximize,
}

/// <summary>Which search to run.</summary>
public enum OptimizationAlgorithm
{
    /// <summary>
    /// Nelder-Mead simplex. Spec section 13's choice for small problems: cheap per
    /// iteration, no derivatives, and it copes with an objective that is only
    /// piecewise smooth. It stagnates on ridges, which is what the restarts are
    /// for.
    /// </summary>
    NelderMead,

    /// <summary>
    /// CMA-ES. Spec section 13's choice for larger and rougher problems. It learns
    /// the objective's local covariance, so it follows a curved valley that
    /// Nelder-Mead crawls along, and it is far less troubled by an objective with
    /// numerical noise on it - which every objective here has, since each
    /// evaluation ends in a solve at a finite tolerance.
    /// </summary>
    CmaEs,
}

/// <summary>How a search is run.</summary>
public sealed record OptimizationSettings
{
    /// <summary>Ceiling on objective evaluations.</summary>
    /// <remarks>
    /// A budget rather than an iteration count, because an evaluation is a solve
    /// and the solve is the whole cost. Exhausting it is not an error: the
    /// best-so-far is returned, carrying a non-suppressible warning that says the
    /// search stopped because it ran out rather than because it arrived.
    /// </remarks>
    public int MaximumEvaluations { get; init; } = 300;

    /// <summary>
    /// Convergence tolerance on the parameters, as a fraction of the box.
    /// </summary>
    public double ParameterTolerance { get; init; } = 1e-4;

    /// <summary>
    /// Convergence tolerance on the objective, relative to its spread over the
    /// search so far.
    /// </summary>
    public double ObjectiveTolerance { get; init; } = 1e-8;

    /// <summary>Seed for any stochastic part of the search.</summary>
    /// <remarks>
    /// PRJ-3: a run manifest fully determines its run. CMA-ES samples, so it needs
    /// a seed for the same run to be regenerable; Nelder-Mead is deterministic and
    /// ignores it.
    /// </remarks>
    public int Seed { get; init; } = 1;

    /// <summary>The dimension of the objective, for the reported envelope.</summary>
    /// <remarks>
    /// Dimensionless by default, which covers resolving power, transmission, and
    /// aberration coefficients. An objective in seconds or meters should say so,
    /// since GRD-1 reports it as a quantity and a quantity without its dimension
    /// is exactly the bare number the rule exists to prevent.
    /// </remarks>
    public Dimension ObjectiveDimension { get; init; } = Dimension.Dimensionless;

    /// <summary>How many extra restarts Nelder-Mead may take from its best point.</summary>
    /// <remarks>
    /// A simplex can collapse onto a ridge and report convergence while sitting
    /// nowhere in particular. Restarting from the best vertex with a fresh
    /// full-size simplex either confirms the point or walks away from it, and it
    /// is the cheapest insurance against a false optimum. Ignored by CMA-ES, which
    /// has its own restart story.
    /// </remarks>
    public int Restarts { get; init; } = 2;

    /// <summary>How many places spread over the box to look at before searching from the best of them; zero for none.</summary>
    /// <remarks>
    /// <para>
    /// Both searches are local: from the model's own value they go down whichever slope they start
    /// on, and a figure with two bumps gives the nearer. Looking first is what makes the answer
    /// about the range asked for and not about where the model happened to stand.
    /// </para>
    /// <para>
    /// The places do not depend on one another, so they are looked at together, as a scan's are.
    /// They count toward <see cref="MaximumEvaluations"/>.
    /// </para>
    /// </remarks>
    public int Look { get; init; }

    /// <summary>How many places to look at at once, or null for one a processor. The search after it is one at a time.</summary>
    public int? MaxParallelism { get; init; }

    /// <summary>A value to come as near to as possible, in SI, or null to make the objective as small or as large as it goes.</summary>
    public double? Target { get; init; }
}

/// <summary>One place a search tried.</summary>
/// <param name="Parameters">The parameter values, in SI.</param>
/// <param name="FigureOfMerit">What was found there, or null where there was nothing to find.</param>
/// <param name="Failure">Why there was nothing, or null.</param>
public sealed record OptimizationTry(
    IReadOnlyDictionary<string, double> Parameters, double? FigureOfMerit, string? Failure);

/// <summary>One improvement in the search, recorded as it happened.</summary>
/// <param name="Evaluation">Which evaluation produced it.</param>
/// <param name="Objective">The objective there, in the caller's sense.</param>
/// <param name="Parameters">The parameter values, in SI.</param>
public sealed record OptimizationStep(
    int Evaluation,
    double Objective,
    IReadOnlyDictionary<string, double> Parameters);

/// <summary>What a search found.</summary>
/// <param name="Algorithm">Which search ran.</param>
/// <param name="Best">
/// The optimum, one envelope per variable. The interval on each is the spread of
/// the final simplex or population in that direction: how far apart the candidates
/// still under consideration were, which says how sharply the optimum is defined.
/// </param>
/// <param name="Objective">The objective at the optimum, in the caller's sense.</param>
/// <param name="Evaluations">Objective evaluations spent.</param>
/// <param name="Iterations">Iterations of the search.</param>
/// <param name="Failures">Evaluations that produced no figure of merit.</param>
/// <param name="Converged">Whether the search met its tolerance rather than its budget.</param>
/// <param name="History">Every improvement on the best-so-far, in order.</param>
public sealed record OptimizationResult(
    OptimizationAlgorithm Algorithm,
    IReadOnlyDictionary<string, Measured> Best,
    Measured Objective,
    int Evaluations,
    int Iterations,
    int Failures,
    bool Converged,
    IReadOnlyList<OptimizationStep> History)
{
    /// <summary>Every place tried, the model's own first and the rest in the order the search came to them.</summary>
    public IReadOnlyList<OptimizationTry> Tried { get; init; } = [];

    /// <summary>Every warning on the result, deduplicated by code.</summary>
    /// <remarks>
    /// GRD-2: warnings propagate. They are attached to each envelope so they
    /// survive being pulled apart; this gathers them for a caller reporting the
    /// search as a whole.
    /// </remarks>
    public IReadOnlyList<ValidityWarning> Warnings =>
        [.. Objective.Warnings
            .Concat(Best.Values.SelectMany(m => m.Warnings))
            .GroupBy(w => w.Code, StringComparer.Ordinal)
            .Select(g => g.First())];
}

/// <summary>
/// Derivative-free optimization over a model's declared parameters.
/// </summary>
/// <remarks>
/// <para>
/// Spec section 13: "Optimization composes objectives from section 12, which may
/// be Python extensions. Nelder-Mead for small problems, CMA-ES for larger and
/// rougher ones." Both are here, behind one entry point, because which one suits
/// is a property of the problem rather than of the caller.
/// </para>
/// <para>
/// The optimizer knows nothing about what it is optimizing. It takes a model, a
/// set of design variables, and a function from a validated model to a number, so
/// the same driver tunes a mirror's second-order coefficient, a quadrupole's rod
/// ratio, or a lens's spot size without alteration - the same seam
/// <see cref="ToleranceStudy"/> uses, and for the same reason.
/// </para>
/// <para>
/// Everything happens in a normalized box. Each variable is mapped affinely onto
/// the unit interval, so the search takes steps of comparable size in a length, a
/// voltage, and a dimensionless ratio without anyone tuning per-variable scales.
/// A candidate outside the box is repaired to its face and charged a penalty
/// proportional to the square of how far it was moved, which is the standard
/// handling and keeps the objective defined everywhere without a hard wall for the
/// simplex to slide along.
/// </para>
/// </remarks>
public static class Optimizer
{
    /// <summary>Runs a search.</summary>
    /// <param name="document">The model to vary.</param>
    /// <param name="variables">The parameters to vary, and over what interval.</param>
    /// <param name="objective">
    /// Produces the figure of merit from a validated model, or null when the
    /// design does not work. Exceptions are caught and counted as failures rather
    /// than ending the search: an impossible geometry partway through a search is
    /// a result about that geometry, not a crash.
    /// </param>
    /// <param name="sense">Whether the objective is to be minimized or maximized.</param>
    /// <param name="algorithm">Which search to run.</param>
    /// <param name="settings">How to run it.</param>
    /// <returns>The optimum, with its envelope and its warnings.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model does not validate, a variable does not name a free bounded
    /// parameter, or the starting point produces no figure of merit.
    /// </exception>
    /// <param name="sourceDirectory">
    /// The directory the model document was read from, which any file it references is
    /// resolved against. Null when the caller has none, and a model declaring an
    /// imported gas field is then refused rather than run in a gas it does not
    /// describe.
    /// </param>
    /// <param name="tried">Told of each place as it is finished with, one at a time and on whichever thread that was, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between places.</param>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    public static OptimizationResult Run(
        ModelDocument document,
        IReadOnlyList<DesignVariable> variables,
        Func<CompiledModel, double?> objective,
        ObjectiveSense sense = ObjectiveSense.Minimize,
        OptimizationAlgorithm algorithm = OptimizationAlgorithm.NelderMead,
        OptimizationSettings? settings = null,
        string? sourceDirectory = null,
        Action<OptimizationTry>? tried = null,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(objective);

        if (variables.Count == 0)
        {
            throw new ArgumentException("a search needs at least one design variable", nameof(variables));
        }

        var resolved = settings ?? new OptimizationSettings();

        // At least enough to evaluate the starting point. Below that the search
        // would return an optimum it had never looked at, which is worse than
        // refusing.
        ArgumentOutOfRangeException.ThrowIfLessThan(resolved.MaximumEvaluations, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(resolved.ParameterTolerance);
        ArgumentOutOfRangeException.ThrowIfNegative(resolved.ObjectiveTolerance);
        ArgumentOutOfRangeException.ThrowIfNegative(resolved.Restarts);
        ArgumentOutOfRangeException.ThrowIfNegative(resolved.Look);

        var problem = new SearchProblem(document, variables, objective, sense, resolved, sourceDirectory, tried, stopping);

        var (bestPoint, spread, iterations, converged) = problem.Alike
            ? (problem.BestPoint, [.. Enumerable.Repeat(1.0, problem.Dimension)], 0, true)
            : problem.Flat is { } flat
            // Nothing between the places looked at to go down: as good all along, and how far
            // along is what is known of the answer.
            ? (problem.BestPoint, [flat.High - flat.Low], 0, true)
            : problem.Between is not null
            ? problem.CloseIn()
            : algorithm switch
        {
            OptimizationAlgorithm.NelderMead => NelderMead.Search(problem),
            OptimizationAlgorithm.CmaEs => CmaEs.Search(problem),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "unknown algorithm"),
        };

        return problem.Report(algorithm, bestPoint, spread, iterations, converged);
    }
}

/// <summary>
/// The box, the bookkeeping, and the objective, shared by both searches.
/// </summary>
internal sealed class SearchProblem
{
    private readonly ModelDocument _document;
    private readonly string? _sourceDirectory;
    private readonly Func<CompiledModel, double?> _objective;
    private readonly ObjectiveSense _sense;
    private readonly ResolvedParameter[] _parameters;
    private readonly double[] _low;
    private readonly double[] _high;
    private readonly List<OptimizationStep> _history = [];

    private readonly List<OptimizationTry> _tried = [];
    private readonly Action<OptimizationTry>? _telling;
    private readonly CancellationToken _stopping;

    private double _bestValue = double.PositiveInfinity;
    private double _bestFigure = double.NaN;
    private double[] _bestPoint = [];
    private (double Low, double High)? _flat;
    private bool _alike;

    // The parameters whose own value in the model is outside the range searched, so that the start is not the model's own.
    private readonly List<string> _outside = [];

    internal SearchProblem(
        ModelDocument document,
        IReadOnlyList<DesignVariable> variables,
        Func<CompiledModel, double?> objective,
        ObjectiveSense sense,
        OptimizationSettings settings,
        string? sourceDirectory = null,
        Action<OptimizationTry>? telling = null,
        CancellationToken stopping = default)
    {
        _telling = telling;
        _stopping = stopping;
        _document = document;
        _sourceDirectory = sourceDirectory;
        _objective = objective;
        _sense = sense;
        Settings = settings;

        var baseline = ModelValidator.Validate(document, null, sourceDirectory);

        if (!baseline.IsValid)
        {
            throw new EinzelException(baseline.Errors[0]);
        }

        var surface = baseline.Model!.Parameters;
        var count = variables.Count;

        _parameters = new ResolvedParameter[count];
        _low = new double[count];
        _high = new double[count];
        Start = new double[count];

        for (var k = 0; k < count; k++)
        {
            var (parameter, low, high) = variables[k].Bind(surface, $"/variables/{k}");
            _parameters[k] = parameter;
            _low[k] = low;
            _high[k] = high;

            // The nominal value is the starting point, clamped into the box. A
            // nominal outside its own declared bounds is the model's problem and
            // the validator's to report; here it only has to not start outside.
            var own = (parameter.Value.SiValue - low) / (high - low);
            Start[k] = Math.Clamp(own, 0.0, 1.0);

            // Past the end by more than the rounding of a range written in another unit.
            if (Math.Abs(own - Start[k]) > 1e-9)
            {
                _outside.Add(parameter.Name);
            }
        }

        Evaluate(Start);

        if (settings.Look > 0)
        {
            Look(settings.Look);
        }

        // Asking whether the value came back finite would not do it: a failed
        // evaluation is deliberately a large finite number rather than an
        // infinity, so the only honest test is whether it was counted as a
        // failure.
        if (_bestPoint.Length == 0)
        {
            var why = _tried[0].Failure is { } said ? $": {said}" : string.Empty;

            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.ConvergenceFailed,
                Path = "/",
                Constraint = settings.Look > 0
                    ? $"none of the {Evaluations} places looked at gave a figure of merit" + why
                    : "the starting design produced no figure of merit",
                Suggestion = "a search cannot improve on a point it cannot evaluate; check the objective at "
                    + "nominal parameters before optimizing",
            });
        }
    }

    internal OptimizationSettings Settings { get; }

    internal int Dimension => _parameters.Length;

    internal double[] Start { get; private set; }

    /// <summary>How far from the start the search first steps, as a fraction of the box: the space between the places looked at, where any were.</summary>
    internal double Edge { get; private set; } = 0.25;

    /// <summary>Looks at places spread over the whole box, and starts from the best.</summary>
    /// <remarks>
    /// <para>
    /// Evenly along one parameter, both ends included, so the places are also the curve of the
    /// figure against it. Over several, a Halton sequence, which fills a box of any number of
    /// sides with any number of places and lines none of them up.
    /// </para>
    /// <para>
    /// <b>The middle of a flat top.</b> A transmission is the same hundred percent over a range of
    /// voltages, and the first of several equal places is the edge of it: the one place in the
    /// range where a small error loses the beam. So where neighbors along one parameter are
    /// equally good, the middle of the longest run of them is taken, if it is as good.
    /// </para>
    /// </remarks>
    private void Look(int places)
    {
        var count = Math.Min(places, Settings.MaximumEvaluations - Evaluations);

        if (count < 1)
        {
            return;
        }

        double[] At(int k) => Dimension == 1
            ? [count == 1 ? 0.5 : (double)k / (count - 1)]
            : [.. Enumerable.Range(0, Dimension).Select(d => Halton(k + 1, d))];

        var points = Enumerable.Range(0, count).Select(At).ToArray();
        var found = new OptimizationTry[count];
        var telling = new Lock();

        Parallel.For(
            0,
            count,
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism.Degree(Settings.MaxParallelism), CancellationToken = _stopping },
            k =>
            {
                found[k] = Try(points[k]);

                lock (telling)
                {
                    _telling?.Invoke(found[k]);
                }
            });

        // Taken in their own order, so the answer does not depend on which finished first.
        var values = points.Select((p, k) => Take(p, found[k], 0.0)).ToArray();

        Edge = Dimension == 1 ? 1.0 / Math.Max(count - 1, 1) : Math.Pow(count, -1.0 / Dimension);

        if (Dimension == 1 && Settings.Target is { } target)
        {
            // The two neighbors the value lies between; of several such pairs, the one it is nearest in.
            var nearest = double.PositiveInfinity;

            for (var k = 1; k < count; k++)
            {
                if (found[k - 1].FigureOfMerit - target is { } before && found[k].FigureOfMerit - target is { } after
                    && before * after <= 0.0 && Math.Min(Math.Abs(before), Math.Abs(after)) < nearest)
                {
                    nearest = Math.Min(Math.Abs(before), Math.Abs(after));
                    Between = ((points[k - 1][0], before), (points[k][0], after));
                }
            }
        }

        var figures = _tried.Select(t => t.FigureOfMerit).ToList();

        // Every place alike, the model's own too: nothing here to choose by, and nowhere to go.
        if (count > 1 && figures[0] is not null && figures.All(f => f == figures[0]))
        {
            _alike = true;
            _flat = Dimension == 1 ? (0.0, 1.0) : null;
        }

        // A stretch as good as anything seen, and not only as good as the look's own best: where
        // the model stands may be better than every place looked at. Nor a stretch that is only nearest to a
        // value, where the value itself is known to lie between two places: just under a flat top, the slope beside it has it.
        else if (Dimension == 1 && !Failed(values.Min()) && values.Min() <= _bestValue && (Between is null || values.Min() <= Near([])))
        {
            var best = values.Min();
            var (from, to) = (0, -1);

            for (var k = 0; k < count; k++)
            {
                var last = k;

                while (last < count && values[last] == best)
                {
                    last++;
                }

                if (last - k > to - from + 1)
                {
                    (from, to) = (k, last - 1);
                }

                k = Math.Max(k, last);
            }

            if (to > from)
            {
                double[] middle = [0.5 * (points[from][0] + points[to][0])];

                // Better than both sides of it is a peak between two places, for the search to climb.
                if (Evaluate(middle) == best)
                {
                    _bestPoint = middle;
                    _flat = (points[from][0], points[to][0]);
                }
            }
        }

        if (_bestPoint.Length > 0)
        {
            Start = _bestPoint;
        }
    }

    /// <summary>Two neighboring places the target lies between, with how far each figure is past it; null where no two do.</summary>
    internal ((double At, double Past) A, (double At, double Past) B)? Between { get; private set; }

    /// <summary>Closes in on a target known to lie between two places.</summary>
    /// <remarks>
    /// Going downhill on the distance from a value stops where two places are equally far off on either side of it,
    /// which is not at it. Between two places the figure goes through the value, so the place is
    /// where the line between them does, tried and the pair narrowed; and halfway instead whenever
    /// that has not halved the pair, so a figure with a jump in it is closed in on as well.
    /// </remarks>
    internal (double[] Best, double[] Spread, int Iterations, bool Converged) CloseIn()
    {
        var (a, b) = Between!.Value;
        var target = Settings.Target!.Value;
        var halve = false;

        for (var iterations = 0; ; iterations++)
        {
            var width = Math.Abs(b.At - a.At);
            var near = Near([]);

            if (Math.Min(Math.Abs(a.Past), Math.Abs(b.Past)) <= near)
            {
                // As far either way as the figure may still be off, by how fast it goes here.
                var slope = Math.Abs(b.Past - a.Past) / width;

                return (_bestPoint, [Math.Min(width, slope > 0.0 ? 2.0 * near / slope : width)], iterations, true);
            }

            if (width <= Settings.ParameterTolerance || BudgetSpent)
            {
                return (_bestPoint, [width], iterations, width <= Settings.ParameterTolerance);
            }

            var line = a.At - (a.Past * (b.At - a.At) / (b.Past - a.Past));
            var at = halve || !double.IsFinite(line) ? 0.5 * (a.At + b.At) : line;

            Evaluate([at]);

            if (_tried[^1].FigureOfMerit - target is not { } past)
            {
                // Nothing there to go by: the best so far, and not converged.
                return (_bestPoint, [width], iterations, false);
            }

            (a, b) = a.Past * past <= 0.0 ? (a, (at, past)) : ((at, past), b);
            halve = !halve && Math.Abs(b.At - a.At) > 0.5 * width;
        }
    }

    /// <summary>The k-th place of a sequence that fills the unit interval evenly however many are taken, one sequence a side.</summary>
    private static double Halton(int k, int side)
    {
        var radix = Prime(side);
        var (place, share) = (0.0, 1.0);

        for (; k > 0; k /= radix)
        {
            share /= radix;
            place += share * (k % radix);
        }

        return place;
    }

    private static int Prime(int n)
    {
        var candidate = 2;

        while (true)
        {
            if (Enumerable.Range(2, candidate - 2).All(d => candidate % d != 0) && n-- == 0)
            {
                return candidate;
            }

            candidate++;
        }
    }

    internal int Evaluations { get; private set; }

    internal int Failures { get; private set; }

    internal bool BudgetSpent => Evaluations >= Settings.MaximumEvaluations;

    internal double[] BestPoint => _bestPoint;

    /// <summary>The stretch of the one parameter over which every place looked at was as good as the best, or null.</summary>
    internal (double Low, double High)? Flat => _flat;

    /// <summary>Whether every place looked at, and the model's own, gave the same figure.</summary>
    internal bool Alike => _alike;

    /// <summary>How near two values of what is minimized have to be to count as one.</summary>
    /// <param name="values">The values still under consideration.</param>
    /// <remarks>
    /// For an objective on its own, a share of its size and no less than the same number outright,
    /// which is a floor for one that goes to zero. A distance from a target goes to zero always, and is in
    /// SI: a flight time of microseconds is under any such floor at once. How far the figure has moved over the search is its scale.
    /// </remarks>
    internal double Near(IReadOnlyCollection<double> values)
    {
        if (Settings.Target is not null)
        {
            var figures = _tried.Select(t => t.FigureOfMerit).OfType<double>().ToList();

            return figures.Count > 0 ? Settings.ObjectiveTolerance * (figures.Max() - figures.Min()) : 0.0;
        }

        return Settings.ObjectiveTolerance * Math.Max(1.0, values.Max(Math.Abs));
    }

    /// <summary>
    /// Evaluates a normalized point, always as something to minimize.
    /// </summary>
    /// <remarks>
    /// Three things fold together here so neither search has to know about any of
    /// them. The sense is applied, so both algorithms only ever descend. The box
    /// is enforced by repair and penalty rather than by refusal, so the objective
    /// is defined everywhere and a simplex reflecting past a face is pushed back
    /// rather than stopped dead. And a failed evaluation becomes a large finite
    /// number rather than an infinity, because an infinity gives a search no
    /// gradient to escape along and it will sit in the failed region.
    /// </remarks>
    internal double Evaluate(double[] point)
    {
        if (BudgetSpent)
        {
            return double.PositiveInfinity;
        }

        _stopping.ThrowIfCancellationRequested();

        var tried = Try(point);

        _telling?.Invoke(tried);

        // Repaired to the face of the box and charged for how far it was moved.
        return Take(point, tried, point.Sum(u => (u - Math.Clamp(u, 0.0, 1.0)) * (u - Math.Clamp(u, 0.0, 1.0))));
    }

    /// <summary>Works out the objective at a place, touching nothing the search keeps, so that several can be at once.</summary>
    private OptimizationTry Try(double[] point)
    {
        var physical = Physical([.. point.Select(u => Math.Clamp(u, 0.0, 1.0))]);
        var overrides = new Dictionary<string, Quantity>(StringComparer.Ordinal);

        foreach (var parameter in _parameters)
        {
            overrides[parameter.Name] = Quantity.Si(physical[parameter.Name], parameter.Value.Dimension);
        }

        double? raw;
        string? failure = null;

        try
        {
            var validation = ModelValidator.Validate(_document, overrides, _sourceDirectory);

            raw = validation.IsValid ? _objective(validation.Model!) : null;
            failure = validation.IsValid ? null : validation.Errors[0].Constraint;
        }
        catch (Exception refused) when (refused is EinzelException or ArithmeticException or InvalidOperationException)
        {
            raw = null;
            failure = refused is EinzelException { Error: var error } ? error.Constraint : refused.Message;
        }

        return raw is { } value && double.IsFinite(value)
            ? new OptimizationTry(physical, value, null)
            : new OptimizationTry(physical, null, failure ?? "it ran, and this figure does not exist for it");
    }

    /// <summary>Enters what was found at a place in the search's own record.</summary>
    /// <returns>What the search minimizes.</returns>
    private double Take(double[] point, OptimizationTry tried, double penalty)
    {
        Evaluations++;
        _tried.Add(tried);

        if (tried.FigureOfMerit is not { } value)
        {
            Failures++;
            return FailedObjective;
        }

        var minimized = (Settings.Target is { } target ? Math.Abs(value - target)
            : _sense == ObjectiveSense.Maximize ? -value : value) + (BoundaryPenalty * penalty);

        if (minimized < _bestValue)
        {
            _bestValue = minimized;
            _bestFigure = value;
            _bestPoint = [.. point.Select(u => Math.Clamp(u, 0.0, 1.0))];
            _history.Add(new OptimizationStep(Evaluations, value, Physical(_bestPoint)));
        }

        return minimized;
    }

    private static bool Failed(double minimized) => minimized >= FailedObjective;

    /// <summary>What a failed evaluation is worth.</summary>
    /// <remarks>
    /// Large but finite, and deliberately not infinity. A simplex whose reflection
    /// lands on infinity learns nothing about which way to go and can spend its
    /// whole budget contracting against a wall of equal values; a large finite
    /// number leaves the penalty term visible underneath, so the search is still
    /// pushed back toward where the model works.
    /// </remarks>
    private const double FailedObjective = 1e30;

    private const double BoundaryPenalty = 1e6;

    private Dictionary<string, double> Physical(double[] point)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);

        for (var k = 0; k < point.Length; k++)
        {
            values[_parameters[k].Name] = _low[k] + (point[k] * (_high[k] - _low[k]));
        }

        return values;
    }

    /// <summary>Assembles the GRD-1 envelopes and the warnings that go with them.</summary>
    /// <param name="algorithm">Which search ran.</param>
    /// <param name="best">The optimum, normalized.</param>
    /// <param name="spread">Per-variable spread of the final simplex or population, normalized.</param>
    /// <param name="iterations">Iterations taken.</param>
    /// <param name="converged">Whether the tolerance was met.</param>
    /// <returns>The result.</returns>
    internal OptimizationResult Report(
        OptimizationAlgorithm algorithm, double[] best, double[] spread, int iterations, bool converged)
    {
        var warnings = new List<ValidityWarning>();

        if (!converged)
        {
            // Which tolerance, not "its tolerance". Convergence is two tests and
            // both must hold, so a reader who tightens the one that was already met
            // changes nothing and concludes the setting does not work - which is
            // what happened to the first agent to hit this.
            var widest = spread.Length > 0 ? spread.Max() : 0.0;
            var parameterMet = widest <= Settings.ParameterTolerance;

            warnings.Add(new ValidityWarning(
                "optimizer.budget-exhausted",
                $"the search stopped after {Evaluations} evaluations without meeting both convergence "
                + "tests, so this is the best design found rather than an optimum. The final spread was "
                + $"{widest:G3} of the box against parameterTolerance {Settings.ParameterTolerance:G3}, "
                + $"which it {(parameterMet ? "met" : "did not meet")}; the other test asks the objective "
                + $"to settle to within objectiveTolerance {Settings.ObjectiveTolerance:G3} of its own "
                + $"spread, and {(parameterMet ? "that is the one still open" : "both are still open")}. "
                + "Loosen whichever is not met, or raise maximumEvaluations",
                WarningSeverity.Qualified));
        }

        if (Failures > 0)
        {
            var fraction = (double)Failures / Evaluations;

            warnings.Add(new ValidityWarning(
                "optimizer.failed-evaluations",
                $"{Failures} of {Evaluations} evaluations produced no figure of merit ({fraction:P1}). The "
                + "search treated them as very poor designs and continued",
                fraction > 0.25 ? WarningSeverity.Qualified : WarningSeverity.Advisory));
        }

        var atBound = new List<string>();

        for (var k = 0; k < best.Length; k++)
        {
            if (best[k] < 1e-6 || best[k] > 1.0 - 1e-6)
            {
                atBound.Add(_parameters[k].Name);
            }
        }

        // Not where every place was alike: nothing led to the bound, so there is nothing past it to widen toward.
        if (atBound.Count > 0 && !_alike)
        {
            // The most useful thing an optimizer can say, and the easiest to miss.
            warnings.Add(new ValidityWarning(
                "optimizer.optimum-at-bound",
                $"the optimum sits on a bound in {string.Join(", ", atBound)}. What is reported is where the "
                + "search was stopped by the box, not a stationary point of the objective; widen the bound to "
                + "find out where the objective actually turns",
                WarningSeverity.Qualified));
        }

        if (_alike)
        {
            // Outside the range the model's own value was never tried, so it can be neither among the places nor the answer.
            var (among, reported) = _outside.Count == 0
                ? ("the model's own among them, so", "the model's own is reported")
                : ("so", $"the end of the range nearest the model's own is reported in {string.Join(", ", _outside)}, whose own value is outside it");

            warnings.Add(new ValidityWarning(
                "optimizer.no-difference",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the objective is {_bestFigure:G6} SI at all {_tried.Count} places tried, {among} none is better than "
                    + $"another and {reported}. Whatever would tell them apart is narrower than the places are far apart, or is not in this range or not in this figure"),
                WarningSeverity.Qualified));
        }
        else if (_flat is { } flat)
        {
            var scale = _high[0] - _low[0];

            warnings.Add(new ValidityWarning(
                "optimizer.flat",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the objective is {_bestFigure:G6} SI at every place looked at from {_low[0] + (flat.Low * scale):G6} to "
                    + $"{_low[0] + (flat.High * scale):G6} SI in {_parameters[0].Name}, so there is no one optimum. What is reported is the middle of that "
                    + $"stretch, which is the farthest from where the objective gets worse"),
                WarningSeverity.Qualified));
        }

        if (Settings.Target is { } target)
        {
            var figures = _tried.Select(t => t.FigureOfMerit).OfType<double>().ToList();

            // Against how much the figure moved over the search, which is the only scale there is
            // for how near is near.
            if (Math.Abs(_bestFigure - target) > 1e-3 * (figures.Max() - figures.Min()))
            {
                warnings.Add(new ValidityWarning(
                    "optimizer.target-not-reached",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the nearest the figure came to the {target:G6} SI asked for is {_bestFigure:G6} SI, after {Evaluations} tries of at most {Settings.MaximumEvaluations}; it was between "
                        + $"{figures.Min():G6} and {figures.Max():G6} SI over the {figures.Count} places that gave one"),
                    WarningSeverity.Qualified));
            }
        }

        var envelopes = new Dictionary<string, Measured>(StringComparer.Ordinal);

        for (var k = 0; k < best.Length; k++)
        {
            var scale = _high[k] - _low[k];
            var center = _low[k] + (best[k] * scale);
            var half = 0.5 * spread[k] * scale;
            var dimension = _parameters[k].Value.Dimension;

            envelopes[_parameters[k].Name] = new Measured(
                Quantity.Si(center, dimension),
                _flat is { } stretch
                    ? UncertaintyInterval.Between(
                        Quantity.Si(_low[k] + (stretch.Low * scale), dimension), Quantity.Si(_low[k] + (stretch.High * scale), dimension), 1.0)
                    : UncertaintyInterval.Symmetric(
                        Quantity.Si(center, dimension), Quantity.Si(half, dimension), 1.0),
                new Evidence.Search(Evaluations, converged, spread[k] * scale),
                warnings);
        }

        var objectiveValue = _bestFigure;

        var objective = new Measured(
            Quantity.Si(objectiveValue, Settings.ObjectiveDimension),
            UncertaintyInterval.Symmetric(
                Quantity.Si(objectiveValue, Settings.ObjectiveDimension),
                Quantity.Si(0.0, Settings.ObjectiveDimension),
                1.0),
            new Evidence.Search(Evaluations, converged, spread.Length == 0 ? 0.0 : spread.Max()),
            warnings);

        return new OptimizationResult(
            algorithm, envelopes, objective, Evaluations, iterations, Failures, converged, _history) { Tried = _tried };
    }
}
