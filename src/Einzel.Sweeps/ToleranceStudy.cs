using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields.Solved;

namespace Einzel.Sweeps;

/// <summary>One draw of a tolerance study, and what it produced.</summary>
/// <param name="Index">Which draw this was.</param>
/// <param name="Parameters">The perturbed values, by name.</param>
/// <param name="FigureOfMerit">What the model produced, or null when the draw failed.</param>
/// <param name="Failure">Why it failed, when it did.</param>
public sealed record SweepDraw(
    int Index,
    IReadOnlyDictionary<string, Quantity> Parameters,
    double? FigureOfMerit,
    string? Failure);

/// <summary>How much one channel alone moves the figure of merit.</summary>
/// <param name="Parameter">The channel's parameter.</param>
/// <param name="Low">Figure of merit at the low end of its range.</param>
/// <param name="High">Figure of merit at the high end.</param>
/// <param name="Nominal">Figure of merit at nominal.</param>
/// <param name="Swing">
/// The larger absolute departure from nominal. The ranking quantity, because what
/// is wanted is which parameter binds first rather than which has the steepest
/// slope in some averaged sense.
/// </param>
public sealed record ChannelSensitivity(
    string Parameter,
    double? Low,
    double? High,
    double Nominal,
    double Swing);

/// <summary>The outcome of a tolerance study.</summary>
/// <param name="Draws">Every draw, in order.</param>
/// <param name="Sensitivity">
/// One-at-a-time attribution, ordered by swing, largest first. Spec section 13
/// calls this "the actual deliverable, since what is wanted is not only whether
/// 100 to 300 microns suffices but which parameter binds first".
/// </param>
/// <param name="Distribution">
/// The figure of merit across the stochastic draws, as a GRD-1 envelope. Null when
/// too few draws succeeded to characterize it.
/// </param>
/// <param name="Nominal">The figure of merit at unperturbed parameters.</param>
public sealed record ToleranceStudyResult(
    IReadOnlyList<SweepDraw> Draws,
    IReadOnlyList<ChannelSensitivity> Sensitivity,
    Measured? Distribution,
    double Nominal)
{
    /// <summary>How many draws produced a figure of merit.</summary>
    public int Succeeded => Draws.Count(d => d.FigureOfMerit is not null);

    /// <summary>The channel that binds first, or null when nothing was varied.</summary>
    public ChannelSensitivity? BindingChannel => Sensitivity.Count > 0 ? Sensitivity[0] : null;
}

/// <summary>
/// Tolerance Monte Carlo over a model's declared parameters, with one-at-a-time
/// attribution alongside.
/// </summary>
/// <remarks>
/// <para>
/// Spec section 13 requires both modes: "stochastic, for the distribution of
/// achieved performance, and one-at-a-time, to attribute variance". They answer
/// different questions and neither substitutes for the other. The stochastic pass
/// says what fraction of built instruments would meet a target; the
/// one-at-a-time pass says which tolerance to tighten first, which is the
/// actionable half.
/// </para>
/// <para>
/// The study knows nothing about what it is evaluating. It takes a model, a set
/// of channels, and a function from an overridden model to a number — so the same
/// driver sweeps a mirror's resolving power, a lens's spot size, or a quadrupole's
/// transmission without alteration.
/// </para>
/// <para>
/// Draws are seeded and the sequence is reproducible. A tolerance study whose
/// result changes between runs cannot be compared against itself, and the whole
/// point of recording the seed in the manifest is that it can.
/// </para>
/// </remarks>
public static class ToleranceStudy
{
    /// <summary>How many of a sweep's evaluations <see cref="Run"/> has in flight at once, at most.</summary>
    /// <param name="draws">The draws the sweep declares.</param>
    /// <param name="channels">The channels it perturbs.</param>
    /// <param name="oneAtATime">Whether it attributes one channel at a time after the draws.</param>
    /// <param name="maxParallelism">What the study declares, or null for one per processor.</param>
    /// <returns>At least one.</returns>
    /// <remarks>
    /// The draws run in parallel, then the attribution - one iteration per channel, its two
    /// evaluations one after the other - so the sweep holds the wider of the two phases. The
    /// nominal evaluation before either runs alone. What <c>einzel estimate</c> multiplies one
    /// evaluation's memory by, asked of the driver rather than restated.
    /// </remarks>
    public static int InFlight(int draws, int channels, bool oneAtATime, int? maxParallelism) =>
        Math.Max(
            Parallelism.InFlight(draws, maxParallelism),
            oneAtATime ? Parallelism.InFlight(channels, maxParallelism) : 1);

    /// <summary>How long a sweep takes, counted in evaluations made one after another.</summary>
    /// <param name="draws">The draws the sweep declares.</param>
    /// <param name="channels">The channels it perturbs.</param>
    /// <param name="oneAtATime">Whether it attributes one channel at a time.</param>
    /// <param name="maxParallelism">What the study declares, or null for one per processor.</param>
    /// <returns>The nominal, which runs alone, then the draws, and two for each channel attributed.</returns>
    public static double Elapsed(int draws, int channels, bool oneAtATime, int? maxParallelism) =>
        1.0 + Parallelism.Elapsed(draws, maxParallelism) + (oneAtATime ? 2.0 * Parallelism.Elapsed(channels, maxParallelism) : 0.0);

    /// <summary>Runs a study.</summary>
    /// <param name="document">The model to perturb.</param>
    /// <param name="channels">The parameters to vary, and by how much.</param>
    /// <param name="evaluate">
    /// Produces the figure of merit from a validated model, or null when the
    /// geometry does not work. Exceptions are caught and recorded as failures
    /// rather than ending the study: one impossible draw in a thousand is a
    /// result, not a crash.
    /// </param>
    /// <param name="draws">How many stochastic draws to take.</param>
    /// <param name="seed">Seed for the draw sequence.</param>
    /// <param name="oneAtATime">Whether to run the attribution pass.</param>
    /// <param name="figureDimension">
    /// The dimension of the figure of merit, for the reported envelope. Dimensionless
    /// by default, which covers resolving power and transmission; a flight time has
    /// to say so, because GRD-1 reports a quantity and a quantity without its
    /// dimension is the bare number the rule exists to prevent.
    /// </param>
    /// <param name="maxParallelism">
    /// How many draws may be evaluated at once, or null for one per processor.
    /// <para>
    /// Lower it when a single solve is large: each draw in flight holds its own solved
    /// field, so peak memory is this times one solve. The draws themselves are always
    /// made in seed order, so this changes what the study costs and never what it says.
    /// </para>
    /// </param>
    /// <param name="telling">
    /// Told of each draw as it finishes, on whichever thread did it and one at a time, and of each flight of the
    /// attribution, whose index is -1; or null.
    /// </param>
    /// <param name="stopping">Watched for a request to give up, between draws.</param>
    /// <param name="startFromSolved">
    /// Whether each draw's solves start from the fields the study has already solved - the nominal's, moved by
    /// what the attribution learned of each channel (<see cref="SolveStarts"/>) - and not from nothing. Every
    /// one is carried to the same residual, in fewer cycles. The attribution then runs before the draws.
    /// </param>
    /// <returns>The draws, the attribution, and the distribution.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The draw count is negative.</exception>
    /// <exception cref="Core.Errors.EinzelException">
    /// The model does not validate, or a channel does not name a free parameter.
    /// </exception>
    /// <param name="sourceDirectory">
    /// The directory the model document was read from, which any file it references is
    /// resolved against. Null when the caller has none, and a model declaring an
    /// imported gas field is then refused rather than run in a gas it does not
    /// describe.
    /// </param>
    public static ToleranceStudyResult Run(
        ModelDocument document,
        IReadOnlyList<PerturbationChannel> channels,
        Func<CompiledModel, double?> evaluate,
        int draws = 1000,
        int seed = 1,
        bool oneAtATime = true,
        Dimension figureDimension = default,
        string? sourceDirectory = null,
        int? maxParallelism = null,
        Action<SweepDraw>? telling = null,
        bool startFromSolved = false,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(evaluate);
        ArgumentOutOfRangeException.ThrowIfNegative(draws);

        var baseline = StudyModel.Compile(document, sourceDirectory);
        var surface = baseline.Parameters;

        for (var i = 0; i < channels.Count; i++)
        {
            channels[i].Bind(surface, $"/channels/{i}");
        }

        stopping.ThrowIfCancellationRequested();

        var told = new Lock();

        // On whichever thread finished it, one at a time.
        SweepDraw Told(SweepDraw draw)
        {
            if (telling is not null)
            {
                lock (told)
                {
                    telling(draw);
                }
            }

            return draw;
        }

        var solved = startFromSolved ? new SolvedPotentials() : null;

        var why = string.Empty;

        double? Nominal()
        {
            using var keeping = solved is null ? null : SolveStarts.Keeping(solved);

            try
            {
                return evaluate(baseline);
            }
            catch (NoFigureException none)
            {
                why = ": " + none.Message;
                return null;
            }
        }

        var nominal = Nominal()
            ?? throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.ConvergenceFailed,
                Path = "/",
                Constraint = "the unperturbed model did not produce a figure of merit" + why,
                Suggestion = "a study cannot attribute variance about a nominal that does not exist",
            });

        // DRAWN IN ORDER, EVALUATED AT ONCE. The draw sequence *is* the study: `Random` is
        // consumed one call at a time and a seeded sweep has to reproduce from its manifest
        // (PRJ-3), so drawing inside a parallel loop would race the generator and, worse,
        // make the same seed give a different study on every run.
        //
        // Splitting the two costs nothing, because the draw is arithmetic and the
        // evaluation is a solve and a flight. The perturbations are identical to what the
        // sequential version produced, draw for draw.
        var random = new Random(seed);

        var perturbations = new Dictionary<string, Quantity>[draws];

        for (var d = 0; d < draws; d++)
        {
            var overrides = new Dictionary<string, Quantity>(StringComparer.Ordinal);

            foreach (var channel in channels)
            {
                overrides[channel.Parameter] = channel.Draw(surface[channel.Parameter], random);
            }

            perturbations[d] = overrides;
        }

        var parallelism = new ParallelOptions
        {
            // Memory is the constraint, not cores: every draw in flight holds its own
            // solved field. See ParameterScan.Run for the arithmetic.
            MaxDegreeOfParallelism = Parallelism.Degree(maxParallelism),
            CancellationToken = stopping,
        };

        var starts = solved is null ? null : new SolveStarts(solved);

        List<ChannelSensitivity> Attribution() => oneAtATime
            ? Attribute(document, channels, surface, evaluate, nominal, sourceDirectory, parallelism, Told, starts)
            : [];

        // First where the draws start from what it solves. All of it before any of them, so that
        // where a draw starts does not depend on what else happened to have finished.
        var early = starts is null ? null : Attribution();

        var drawn = new SweepDraw[draws];

        Parallel.For(
            0,
            draws,
            parallelism,
            d =>
            {
                using var starting = starts?.Use(perturbations[d].ToDictionary(
                    p => p.Key, p => p.Value.SiValue - surface[p.Key].SiValue, StringComparer.Ordinal));

                drawn[d] = Told(Evaluate(document, perturbations[d], evaluate, d, sourceDirectory));
            });

        var rows = new List<SweepDraw>(drawn);

        var sensitivity = early ?? Attribution();

        return new ToleranceStudyResult(rows, sensitivity, Distribution(rows, draws, figureDimension), nominal);
    }

    private static List<ChannelSensitivity> Attribute(
        ModelDocument document,
        IReadOnlyList<PerturbationChannel> channels,
        ParameterSurface surface,
        Func<CompiledModel, double?> evaluate,
        double nominal,
        string? sourceDirectory,
        ParallelOptions parallelism,
        Func<SweepDraw, SweepDraw> told,
        SolveStarts? starts)
    {
        // Two evaluations per channel, all independent, and each as expensive as a draw -
        // so attribution over a dozen channels is two dozen solves and runs at once like
        // the draws do. Written by index so the pre-sort order does not depend on which
        // channel finished first; the sort below is by swing and would hide a reordering
        // rather than surface it.
        var measured = new (double? Low, double? High)[channels.Count];

        Parallel.For(
            0,
            channels.Count,
            parallelism,
            index =>
            {
                var channel = channels[index];
                var (low, high) = channel.Extremes(surface[channel.Parameter]);

                double? At(Quantity value, SolvedPotentials? keep)
                {
                    // From the nominal's alone: what other channels have been learned by now is a matter of timing.
                    using var starting = starts?.Use(offsets: null, keep);

                    return told(Evaluate(
                        document,
                        new Dictionary<string, Quantity>(StringComparer.Ordinal) { [channel.Parameter] = value },
                        evaluate,
                        -1,
                        sourceDirectory)).FigureOfMerit;
                }

                var (below, above) = starts is null ? (null, null) : (new SolvedPotentials(), new SolvedPotentials());

                measured[index] = (At(low, below), At(high, above));

                starts?.Learn(channel.Parameter, below!, above!, high.SiValue - low.SiValue);
            });

        var results = new List<ChannelSensitivity>(channels.Count);

        for (var index = 0; index < channels.Count; index++)
        {
            var (atLow, atHigh) = measured[index];

            // A channel whose extreme fails outright is maximally sensitive, not
            // insensitive: it has found a geometry that does not work at all.
            var swing = atLow is null || atHigh is null
                ? double.PositiveInfinity
                : Math.Max(Math.Abs(atLow.Value - nominal), Math.Abs(atHigh.Value - nominal));

            results.Add(new ChannelSensitivity(
                channels[index].Parameter, atLow, atHigh, nominal, swing));
        }

        results.Sort((a, b) => b.Swing.CompareTo(a.Swing));
        return results;
    }

    private static SweepDraw Evaluate(
        ModelDocument document,
        Dictionary<string, Quantity> overrides,
        Func<CompiledModel, double?> evaluate,
        int index,
        string? sourceDirectory)
    {
        try
        {
            var validation = ModelValidator.Validate(document, overrides, sourceDirectory);

            if (!validation.IsValid)
            {
                // A draw outside a declared bound is a legitimate outcome to
                // record, not an error to raise: it says the tolerance range
                // reaches past what the template says is buildable.
                return new SweepDraw(index, overrides, null, validation.Errors[0].ToString());
            }

            return new SweepDraw(index, overrides, evaluate(validation.Model!), null);
        }
        catch (Core.Errors.EinzelException failure)
        {
            return new SweepDraw(index, overrides, null, failure.Error.ToString());
        }
        catch (InvalidOperationException failure)
        {
            return new SweepDraw(index, overrides, null, failure.Message);
        }
    }

    private static Measured? Distribution(List<SweepDraw> rows, int attempted, Dimension dimension)
    {
        var values = rows.Where(r => r.FigureOfMerit is not null).Select(r => r.FigureOfMerit!.Value).ToArray();

        if (values.Length < 2)
        {
            return null;
        }

        var mean = values.Average();
        var deviation = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1));

        // A 95 percent interval about the mean of the achieved distribution, which
        // is what "what fraction of built instruments meet the target" needs.
        var half = 1.96 * deviation;
        var quantity = Quantity.Si(mean, dimension);

        var warnings = new List<ValidityWarning>();

        if (values.Length < attempted)
        {
            warnings.Add(new ValidityWarning(
                "DRAWS_FAILED",
                $"{attempted - values.Length} of {attempted} draws produced no figure of merit; "
                + "this distribution describes the survivors, which biases it toward geometries that work",
                WarningSeverity.ValidityViolation));
        }

        if (values.Length < 100)
        {
            warnings.Add(new ValidityWarning(
                "DRAWS_FEW",
                $"{values.Length} draws is a thin basis for a distribution",
                WarningSeverity.Qualified));
        }

        return new Measured(
            quantity,
            UncertaintyInterval.Symmetric(quantity, Quantity.Si(half, dimension), confidenceLevel: 0.95),
            new Evidence.Ensemble(values.Length, Converged: values.Length >= 100),
            warnings);
    }
}
