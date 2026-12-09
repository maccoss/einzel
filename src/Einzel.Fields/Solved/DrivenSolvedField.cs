using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Analytic;

namespace Einzel.Fields.Solved;

/// <summary>
/// A solved geometry whose electrodes are driven, presented as a field in time.
/// </summary>
/// <remarks>
/// <para>
/// RF on real geometry costs almost nothing beyond the static case, because
/// <em>basis superposition already was the mechanism</em>. The field is linear in
/// the applied potentials, so solving once per independent channel at unit
/// potential and then making the weights functions of time is RF, with nothing
/// re-solved and no time-stepping of the Poisson equation at all.
/// </para>
/// <para>
/// Channels rather than electrodes. SYM-1 makes the point in passing - "a 200-ring
/// funnel driven in two RF phases needs two RF basis fields plus a DC gradient, not
/// 200 basis solutions" - and it is the target this decomposition reaches, for any
/// number of rings.
/// </para>
/// <para>
/// Grouping is by <em>spatial pattern</em>, not by time dependence, and that is
/// what makes it minimal. Every electrode's potential is first split into the
/// supplies feeding it - one constant, one per distinct drive phase - so a resistor
/// chain down a funnel is a single supply however many distinct voltages it holds,
/// because what makes a supply one supply is that its electrodes move
/// <em>together</em>. Then supplies whose applied potentials are exactly
/// proportional share a solve and carry a weight each: a quadrupole run with DC has
/// a steady supply and an oscillating one, both putting the x pair up and the y
/// pair down by the same relative amounts, so the whole filter is still one solve.
/// </para>
/// </remarks>
public sealed class DrivenSolvedField : ITimeVaryingField, IConductorBounded, IHeldConductors
{
    private readonly IElectrostaticField[] _channels;
    private readonly double[] _direct;
    private readonly WeightTerm[][] _harmonics;
    private readonly double[] _frequencies;
    private readonly RfWaveform[] _waveforms;

    // One entry per stage, holding that stage's weights and when it ends. Empty
    // for a geometry held in one state for the whole run.
    private readonly double[] _boundaries;
    private readonly double[][] _stageDirect;
    private readonly WeightTerm[][][] _stageHarmonics;

    // A stage that ramps carries its end weights too, and its weights at any instant are
    // the linear interpolation between start and end over its own duration. Null per
    // stage where the stage holds.
    private readonly double[]?[] _stageEndDirect;
    private readonly WeightTerm[][]?[] _stageEndHarmonics;

    // Where the sequence has got to, held. Null means "read it from the sample time",
    // which is what an integrator wants; a value means "this is the operating point",
    // which is what a cycle average wants. See <see cref="AtOperatingPoint"/>.
    private readonly double? _operatingPoint;

    /// <summary>The same field with its operating point held at an instant.</summary>
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    private DrivenSolvedField(DrivenSolvedField source, double operatingPoint)
    {
        // FINITE, not merely non-negative. `Math.Clamp(NaN, 0, 1)` is NaN, so a non-finite
        // operating point makes the ramp fraction NaN, every channel weight NaN, and every
        // potential and field this returns NaN - with nothing thrown and nothing warned.
        // This project has four times watched a non-finite double reach a result silently,
        // and once taken a whole --json document down at the serialiser after the run had
        // succeeded, which is why the public constructors here validate their arguments.
        if (!double.IsFinite(operatingPoint))
        {
            throw new ArgumentOutOfRangeException(
                nameof(operatingPoint),
                operatingPoint,
                "an operating point is an instant on the instrument's timeline and must be "
                + "finite. A non-finite one would carry NaN into every channel weight");
        }

        // The arrays are never mutated after construction, so they are shared rather
        // than copied: this is built once per assembly of a ramped diffusive step and
        // copying a solved channel set per step would cost more than the saving.
        _channels = source._channels;
        _direct = source._direct;
        _harmonics = source._harmonics;
        _frequencies = source._frequencies;
        _waveforms = source._waveforms;
        _boundaries = source._boundaries;
        _stageDirect = source._stageDirect;
        _stageHarmonics = source._stageHarmonics;
        _stageEndDirect = source._stageEndDirect;
        _stageEndHarmonics = source._stageEndHarmonics;
        _operatingPoint = operatingPoint;
        ConductorCoefficients = source.ConductorCoefficients;
    }

    /// <summary>
    /// Each conductor's coefficient in each channel's pattern, by name: what the conductor is
    /// held at in a channel's solve, so that at any instant it holds the sum over channels of
    /// that coefficient times the channel's weight. An edge-profiled board has no single
    /// coefficient and no entry. Required: a driven solve made without saying what its
    /// conductors hold would hold nothing, and the probe would draw the interpolant in the metal.
    /// </summary>
    public required IReadOnlyDictionary<string, double[]> ConductorCoefficients { get; init; }

    /// <inheritdoc/>
    /// <remarks>
    /// The sum over channels of the conductor's coefficient times the channel's weight - the
    /// same weights <see cref="PotentialAt(in Vec3, double)"/> sums the channel fields with,
    /// so a stage, a ramp and every generator a conductor taps are all in it, and held at an
    /// operating point exactly as the potential is.
    /// </remarks>
    public double? HeldPotentialOf(string conductor, double timeSeconds)
    {
        if (!ConductorCoefficients.TryGetValue(conductor, out var coefficients))
        {
            return null;
        }

        var total = 0.0;

        for (var k = 0; k < coefficients.Length && k < _channels.Length; k++)
        {
            if (coefficients[k] != 0.0)
            {
                total += coefficients[k] * Weight(k, timeSeconds);
            }
        }

        return total;
    }

    /// <inheritdoc/>
    public double? HeldCycleMeanOf(string conductor, double fromSeconds, double periodSeconds, int samples)
    {
        if (!ConductorCoefficients.TryGetValue(conductor, out var coefficients))
        {
            return null;
        }

        // THE SAME DECISION AS THE POTENTIAL'S CYCLE MEAN, over every channel. This asked only the
        // channels the conductor taps, so where one it does not tap had no closed form the plateau
        // was averaged in closed form and the field around it by sampling - two different means
        // on either side of the conductor's face.
        //
        // One pass, each channel's mean asked once, as CycleMeanPotentialAt does it: the first
        // channel with no closed form sends the whole mean to sampling, and the sum is in channel
        // order skipping zeros, so it is the same arithmetic as before in the same sequence.
        var total = 0.0;

        for (var k = 0; k < _channels.Length; k++)
        {
            if (CycleMeanWeight(k, fromSeconds, periodSeconds) is not { } mean)
            {
                return HeldConductors.SampledMean(this, conductor, fromSeconds, periodSeconds, samples);
            }

            if (k < coefficients.Length && coefficients[k] != 0.0)
            {
                total += coefficients[k] * mean;
            }
        }

        return total;
    }

    // Where the metal is and how fine the mesh: every channel is the same geometry at
    // different potentials, so the first is as good as any. The builders always make one
    // channel - a geometry with nothing on any electrode gets one of zero weight - but this
    // type can be made with none, and then it is a field of nothing: no metal, no mesh, no
    // edge, asked without an index out of range.
    private IElectrostaticField? Metal => _channels.Length > 0 ? _channels[0] : null;

    internal DrivenSolvedField(
        IReadOnlyList<IElectrostaticField> channels,
        IReadOnlyList<double> direct,
        IReadOnlyList<IReadOnlyList<WeightTerm>> harmonics,
        IReadOnlyList<double> frequenciesHz,
        IReadOnlyList<RfWaveform> waveforms,
        IReadOnlyList<double>? boundaries = null,
        IReadOnlyList<IReadOnlyList<double>>? stageDirect = null,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<WeightTerm>>>? stageHarmonics = null,
        IReadOnlyList<IReadOnlyList<double>?>? stageEndDirect = null,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<WeightTerm>>?>? stageEndHarmonics = null)
    {
        _channels = [.. channels];
        _direct = [.. direct];
        _harmonics = [.. harmonics.Select(h => h.ToArray())];
        _frequencies = [.. frequenciesHz];
        _waveforms = [.. waveforms];

        _boundaries = boundaries is null ? [] : [.. boundaries];
        _stageDirect = stageDirect is null ? [] : [.. stageDirect.Select(d => d.ToArray())];

        _stageHarmonics = stageHarmonics is null
            ? []
            : [.. stageHarmonics.Select(stage => stage.Select(h => h.ToArray()).ToArray())];

        _stageEndDirect = stageEndDirect is null
            ? new double[]?[_boundaries.Length]
            : [.. stageEndDirect.Select(d => d?.ToArray())];
        _stageEndHarmonics = stageEndHarmonics is null
            ? new WeightTerm[][]?[_boundaries.Length]
            : [.. stageEndHarmonics.Select(stage => stage?.Select(h => h.ToArray()).ToArray())];
    }

    /// <summary>Whether any stage ramps rather than holds.</summary>
    public bool HasRamp => _stageEndDirect.Any(d => d is not null);

    // The same weights used by Weight(), evaluated at the held operating point.
    //
    // MEMOISED, because the answer cannot change for the lifetime of this instance: the
    // operating point and every array it reads are immutable after construction. The
    // callers are the cache's own validity check and the spectrum, both of which run once
    // per channel per diffusive step - so projecting a fresh array each time put an
    // allocation per channel into the path that exists to remove work from that step
    // (CMP-1). Built on first use rather than in the constructor, since a field that is
    // never asked for its spectrum should not pay for one.
    //
    // Unsynchronised deliberately. This type is sampled concurrently by the diffusive
    // coefficient sweep, but through `Weight` and the field accessors rather than through
    // here; and if a future caller did race, both racers would compute the same array from
    // the same immutable inputs, so the loser's work is discarded rather than a wrong
    // value published - reference assignment cannot tear. A lock would make the hot path
    // pay for a hazard that has no wrong outcome.
    private WeightTerm[][]? _rfTerms;

    private WeightTerm[] RfTermsAt(int channel)
    {
        var memo = _rfTerms ??= new WeightTerm[_channels.Length][];

        if (memo[channel] is { } held)
        {
            return held;
        }

        return memo[channel] = RfTerms(channel);
    }

    private WeightTerm[] RfTerms(int channel)
    {
        var setting = _operatingPoint ?? 0.0;
        var stage = _boundaries.Length == 0 ? -1 : StageAt(setting);
        var terms = stage < 0 ? _harmonics[channel] : _stageHarmonics[stage][channel];
        if (stage < 0 || _stageEndHarmonics[stage] is not { } ends) return terms;
        var start = stage == 0 ? 0.0 : _boundaries[stage - 1];
        var fraction = Math.Clamp((setting - start) / (_boundaries[stage] - start), 0.0, 1.0);
        return [.. terms.Select((term, k) => term with
        {
            Amplitude = term.Amplitude + (ends[channel][k].Amplitude - term.Amplitude) * fraction,
        })];
    }

    /// <inheritdoc/>
    public double MonochromaticPeriodSeconds
    {
        get
        {
            if (_boundaries.Length > 0 && _operatingPoint is null) return double.NaN;
            var frequency = 0.0;
            for (var c = 0; c < _channels.Length; c++)
            {
                foreach (var term in RfTermsAt(c))
                {
                    if (term.Amplitude == 0 || term.Drive < 0 || term.Drive >= _frequencies.Length) continue;
                    var next = _frequencies[term.Drive] * _waveforms[term.Drive].SingleHarmonicOrder;
                    if (next == 0) continue;
                    if (double.IsNaN(next) || (frequency != 0 && frequency != next)) return double.NaN;
                    frequency = next;
                }
            }
            return frequency == 0 ? double.PositiveInfinity : 1.0 / frequency;
        }
    }

    /// <inheritdoc/>
    public bool HasSameOscillationAs(ITimeVaryingField other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is not DrivenSolvedField field || !ReferenceEquals(_channels, field._channels)
            || !ReferenceEquals(_frequencies, field._frequencies)
            || !ReferenceEquals(_waveforms, field._waveforms)
            || (_boundaries.Length > 0 && (_operatingPoint is null || field._operatingPoint is null))) return false;
        for (var c = 0; c < _channels.Length; c++)
        {
            if (!RfTermsAt(c).AsSpan().SequenceEqual(field.RfTermsAt(c))) return false;
        }
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// A geometry with no sequence has one operating point already and returns itself, so
    /// every unsequenced model is bit-identical to what it was.
    /// </para>
    /// <para>
    /// A sequenced one holds both the stage and the ramp fraction, and keeps the waveform
    /// phases on real time. Both halves matter: a window straddling a stage boundary would
    /// otherwise average two operating points, which is the reason
    /// <c>SequencedRun</c> probes a period inside a phase's end rather than at it.
    /// </para>
    /// </remarks>
    public ITimeVaryingField AtOperatingPoint(double timeSeconds)
    {
        // VALIDATED BEFORE THE FAST PATH, not in the constructor the fast path skips.
        // Raised by review: an instant is an instant whether or not this field has anything
        // to hold with it, and a guard that fires only on the path that allocates makes
        // whether a caller's NaN is caught depend on the shape of the model. A geometry with no sequence took the fast path and never reached it.
        if (!double.IsFinite(timeSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeSeconds),
                timeSeconds,
                "an operating point is an instant on the instrument's timeline and must be "
                + "finite");
        }

        return _boundaries.Length == 0 ? this : new DrivenSolvedField(this, timeSeconds);
    }

    /// <summary>How many stages the sequence has. Zero for a geometry held in one state.</summary>
    public int StageCount => _boundaries.Length;

    /// <summary>When the sequence finishes, in seconds. Infinity when there is none.</summary>
    public double SequenceEndsAt => _boundaries.Length == 0 ? double.PositiveInfinity : _boundaries[^1];

    /// <summary>
    /// Which stage is running at an instant.
    /// </summary>
    /// <remarks>
    /// After the last one ends the last one continues to hold, rather than the
    /// field switching off. A sequence describes what the instrument does, and an
    /// instrument left alone stays where it was put - and a field that vanished at
    /// the end of the declared sequence would make every ion still in flight
    /// suddenly coast, which is a physics change disguised as a bookkeeping one.
    /// </remarks>
    /// <param name="timeSeconds">The instant.</param>
    /// <param name="before">
    /// Whether a time on a boundary is given the stage ending there rather than the one starting.
    /// Asked with the switch itself - the value <see cref="NextSwitchAfter"/> returned - so on a
    /// boundary the equality is identity, not arithmetic landing on it.
    /// </param>
    /// <returns>The stage index.</returns>
    private int StageAt(double timeSeconds, bool before = false)
    {
        var index = before
            ? SortedInstants.FirstAtOrAfter(_boundaries, timeSeconds)
            : SortedInstants.FirstAfter(_boundaries, timeSeconds);

        return index < _boundaries.Length ? index : _boundaries.Length - 1;
    }

    /// <inheritdoc/>
    public double NextSwitchAfter(double timeSeconds)
    {
        // Held at an operating point it is one stage at every instant, and has no switch.
        if (_operatingPoint is not null)
        {
            return double.PositiveInfinity;
        }

        // The boundaries are in order, so the first past the instant is found by halving: a leg
        // of a long staircase reads its switches a window at a time, and a scan from the start for
        // each made reading a window cost the whole timeline.
        var boundary = SortedInstants.NextAfter(_boundaries, timeSeconds);
        var next = boundary;

        // And every edge of a rectangular drive, which is a jump in the weights as a stage
        // boundary is. An edge that falls on the boundary to within the edge tolerance is the
        // boundary: two switches a rounding apart would be two landings where there is one.
        foreach (var (drive, phase) in Edges)
        {
            var edge = _waveforms[drive].NextEdgeTimeAfter(timeSeconds, _frequencies[drive], phase);

            if (edge < next && !(Math.Abs(edge - boundary) <= RfWaveform.EdgeTolerance / _frequencies[drive]))
            {
                next = edge;
            }
        }

        return next;
    }

    /// <summary>
    /// The clocks whose rectangular edges this field jumps at: a generator and the phase a
    /// term reads it at, once for each distinct pair, over every stage.
    /// </summary>
    private (int Drive, double Phase)[] Edges => _edges ??= FindEdges();

    private (int Drive, double Phase)[]? _edges;

    private (int Drive, double Phase)[] FindEdges()
    {
        var found = new HashSet<(int, double)>();

        void Gather(WeightTerm[][]? channels)
        {
            if (channels is null)
            {
                return;
            }

            foreach (var channel in channels)
            {
                foreach (var term in channel)
                {
                    if (term.Amplitude != 0.0 && term.Drive >= 0 && term.Drive < _waveforms.Length
                        && _waveforms[term.Drive] is RfWaveform.Rectangular)
                    {
                        found.Add((term.Drive, term.Phase));
                    }
                }
            }
        }

        Gather(_harmonics);

        foreach (var stage in _stageHarmonics)
        {
            Gather(stage);
        }

        foreach (var stage in _stageEndHarmonics)
        {
            Gather(stage);
        }

        return [.. found.OrderBy(edge => edge.Item1).ThenBy(edge => edge.Item2)];
    }

    /// <summary>
    /// The primary drive frequency, in hertz - the fastest of them.
    /// </summary>
    /// <remarks>
    /// A geometry may carry several generators at once: a trap's main RF alongside
    /// a supplementary excitation, or a guide's confining RF alongside a travelling
    /// wave. Where a single number is wanted - a collisions-per-cycle figure, a step
    /// cap - it is the fastest, because that is the timescale the field carries
    /// information on.
    /// </remarks>
    public double FrequencyHz => _frequencies.Length == 0 ? 1.0 : _frequencies.Max();

    /// <summary>Every drive frequency, in hertz, in declaration order.</summary>
    public IReadOnlyList<double> FrequenciesHz => _frequencies;

    /// <summary>How many basis solves the geometry reduced to.</summary>
    /// <remarks>
    /// Reported because it is the number that decides what a driven geometry costs,
    /// and because a template author who expected two and got two hundred has
    /// written a document whose electrodes do not share their time dependence.
    /// </remarks>
    public int ChannelCount => _channels.Length;

    /// <inheritdoc/>
    /// <remarks>
    /// The shortest period any drive carries, and for a harmonic waveform the period
    /// of its highest term rather than of its fundamental - a comb reaching order 120
    /// carries information a hundred and twenty times faster than its own repeat
    /// rate, and a controller told only the fundamental would step over every one of
    /// those oscillations while its error estimator agreed the step was accurate.
    /// </remarks>
    public double ShortestPeriodSeconds
    {
        get
        {
            var shortest = double.PositiveInfinity;

            for (var k = 0; k < _frequencies.Length; k++)
            {
                var highest = 1;

                if (k < _waveforms.Length && _waveforms[k] is RfWaveform.Harmonic harmonic)
                {
                    foreach (var term in harmonic.Terms)
                    {
                        highest = Math.Max(highest, term.Order);
                    }
                }

                shortest = Math.Min(shortest, 1.0 / (_frequencies[k] * highest));
            }

            // Infinite when nothing oscillates. This returned a placeholder of one second
            // for a geometry with stages and no drive, and every reader took it at its
            // word: the regime report called it a 1 Hz drive, and the diffusive path's
            // pseudopotential wrapper - which gates on a finite period, because a ramp
            // is not an oscillation - saw a finite period and cycle-averaged a DC ramp
            // over a one-second cycle, sweeping 97 per cent of a trapped density out of a
            // TIMS tunnel that was holding it. The integrator's step cap and the regime
            // report both already treat infinity as "no drive", which is what it is.
            return shortest;
        }
    }

    /// <inheritdoc/>
    public double ResolutionLength => Metal?.ResolutionLength ?? double.PositiveInfinity;

    /// <summary>The potential a channel holds at an instant, in volts.</summary>
    /// <param name="channel">Channel index.</param>
    /// <param name="timeSeconds">The instant.</param>
    /// <returns>The potential.</returns>
    /// <exception cref="ArgumentOutOfRangeException">No such channel.</exception>
    public double WeightAt(int channel, double timeSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, _channels.Length);

        return Weight(channel, timeSeconds);
    }

    private double Weight(int channel, double timeSeconds) => Weight(channel, timeSeconds, before: false);

    /// <summary>A channel's weight at an instant, or as the instant is approached from before.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="timeSeconds">The instant.</param>
    /// <param name="before">Whether a time on a stage boundary is given the stage ending there.</param>
    /// <returns>The weight.</returns>
    private double Weight(int channel, double timeSeconds, bool before)
    {
        // WHICH state the geometry is in, as against WHERE IN THE CYCLE the drive is.
        // Those are the same instant for an integrator and must not be for a cycle
        // average: see the remarks on `AtOperatingPoint`. The waveform phases below stay
        // on `timeSeconds`.
        var setting = _operatingPoint ?? timeSeconds;

        // A HELD FIELD IS ONE STATE AT EVERY INSTANT, so there is no switch for it to be before:
        // the stage is the one the operating point selects whichever side it is asked from. Only
        // the drive's own phase, which is not held, still takes its left limit.
        var stage = _boundaries.Length == 0 ? -1 : StageAt(setting, before && _operatingPoint is null);

        var direct = stage < 0 ? _direct[channel] : _stageDirect[stage][channel];
        var harmonics = stage < 0 ? _harmonics[channel] : _stageHarmonics[stage][channel];

        if (stage >= 0 && _stageEndDirect[stage] is { } endDirect)
        {
            // A ramp: interpolate every weight linearly over the stage's own duration.
            // Past the last boundary the fraction is clamped to one, so the last stage
            // holds the value its ramp reached, as a held last stage holds its value.
            var start = stage == 0 ? 0.0 : _boundaries[stage - 1];
            var fraction = Math.Clamp((setting - start) / (_boundaries[stage] - start), 0.0, 1.0);
            var endHarmonics = _stageEndHarmonics[stage]![channel];

            var ramped = direct + ((endDirect[channel] - direct) * fraction);
            for (var k = 0; k < harmonics.Length; k++)
            {
                var term = harmonics[k];
                var drive = term.Drive;
                if (drive < 0 || drive >= _frequencies.Length)
                {
                    continue;
                }

                var amplitude = term.Amplitude + ((endHarmonics[k].Amplitude - term.Amplitude) * fraction);
                ramped += amplitude * Level(_waveforms[drive], (_frequencies[drive] * timeSeconds) + term.Phase, before);
            }

            return ramped;
        }

        var total = direct;

        // More than one term because two supplies can share a spatial pattern: a
        // quadrupole's DC and RF put the same electrodes up and down by the same
        // relative amounts, so they are one solved field carrying two weights. Each
        // term names the clock its phase is measured on, which is what lets one
        // solved pattern be driven by two generators at different frequencies.
        foreach (var term in harmonics)
        {
            var drive = term.Drive;

            if (drive < 0 || drive >= _frequencies.Length)
            {
                continue;
            }

            total += term.Amplitude * Level(_waveforms[drive], (_frequencies[drive] * timeSeconds) + term.Phase, before);
        }

        return total;
    }

    /// <summary>A drive's level at a phase, or its left limit there.</summary>
    /// <remarks>
    /// The left limit matters only for a rectangular wave whose edge lies on the switch a step
    /// ends on: that step belongs to the level ending there, as it belongs to the stage ending
    /// there. Everywhere else the two are the same number.
    /// </remarks>
    private static double Level(RfWaveform waveform, double phase, bool before) =>
        before ? waveform.Before(phase) : waveform.At(phase);

    /// <inheritdoc/>
    public Vec3 ElectricFieldAt(in Vec3 position, double timeSeconds) => Field(in position, timeSeconds, before: false);

    /// <inheritdoc/>
    /// <remarks>On a stage boundary, the stage that is ending: a ramp at its end, a hold as held.</remarks>
    public Vec3 ElectricFieldBefore(in Vec3 position, double switchSeconds) => Field(in position, switchSeconds, before: true);

    /// <summary>The field at an instant, or at a switch from before it.</summary>
    /// <param name="position">The point.</param>
    /// <param name="timeSeconds">The instant.</param>
    /// <param name="before">Whether a switch is approached from before.</param>
    /// <returns>The field.</returns>
    private Vec3 Field(in Vec3 position, double timeSeconds, bool before)
    {
        var total = Vec3.Zero;

        for (var k = 0; k < _channels.Length; k++)
        {
            var weight = Weight(k, timeSeconds, before);

            if (weight != 0.0)
            {
                total += _channels[k].ElectricFieldAt(in position) * weight;
            }
        }

        return total;
    }

    /// <inheritdoc/>
    public double CycleMeanPotentialAt(
        in Vec3 position, double fromSeconds, double periodSeconds, int samples)
    {
        // ONE PASS AND NO ARRAY. A first version held the channel means in a
        // `new double[_channels.Length]` so it could bail out before evaluating any channel
        // potential - and this is called seven times per density node per step (once for the
        // potential, six for the central differences of the field), which on the shipped
        // front end is billions of allocations over a run, against CMP-1's "the inner loop
        // allocates nothing". Bailing out mid-accumulation costs at most a few wasted
        // channel evaluations on a path that re-evaluates everything anyway, and in practice
        // nothing: the condition is a property of the frequencies and the window, so it is
        // the same answer for every channel.
        var total = 0.0;

        for (var k = 0; k < _channels.Length; k++)
        {
            if (CycleMeanWeight(k, fromSeconds, periodSeconds) is not { } mean)
            {
                return ITimeVaryingField.SampledCycleMean(
                    this, in position, fromSeconds, periodSeconds, samples);
            }

            // Skipped at zero, in channel order, so the sum is the same arithmetic in the
            // same sequence as `PotentialAt` does it - which is what keeps an unsequenced
            // model bit-identical.
            if (mean != 0.0)
            {
                total += _channels[k].PotentialAt(in position) * mean;
            }
        }

        return total;
    }

    /// <summary>
    /// The mean of a channel's weight over a window, in closed form, or null where it has
    /// none: the window is not a whole number of cycles for every drive the channel taps, or
    /// the field is sequenced and not held at an operating point.
    /// </summary>
    /// <remarks>
    /// The one decision between the closed form and sampling, for the potential's cycle mean
    /// and for a conductor's held mean alike.
    /// </remarks>
    private double? CycleMeanWeight(int channel, double fromSeconds, double periodSeconds)
    {
        // The stage and the ramp fraction have to be constant across the window, or the mean
        // of the weights is not a function of one setting. They are when the operating point
        // is held - which is what the diffusive path does - and trivially when there are no
        // stages at all. Otherwise there is no closed form, and the caller samples.
        if (_operatingPoint is null && _boundaries.Length > 0)
        {
            return null;
        }

        var setting = _operatingPoint ?? fromSeconds;

        var stage = _boundaries.Length == 0 ? -1 : StageAt(setting);

        var direct = stage < 0 ? _direct[channel] : _stageDirect[stage][channel];
        var harmonics = stage < 0 ? _harmonics[channel] : _stageHarmonics[stage][channel];

        var fraction = 0.0;
        WeightTerm[]? endHarmonics = null;

        if (stage >= 0 && _stageEndDirect[stage] is { } endDirect)
        {
            var start = stage == 0 ? 0.0 : _boundaries[stage - 1];
            fraction = Math.Clamp((setting - start) / (_boundaries[stage] - start), 0.0, 1.0);
            endHarmonics = _stageEndHarmonics[stage]![channel];
            direct += (endDirect[channel] - direct) * fraction;
        }

        var total = direct;

        for (var k = 0; k < harmonics.Length; k++)
        {
            var term = harmonics[k];
            var drive = term.Drive;

            if (drive < 0 || drive >= _frequencies.Length)
            {
                continue;
            }

            // A whole number of cycles, or the waveform's own mean is not this window's mean.
            var cycles = _frequencies[drive] * periodSeconds;
            var whole = Math.Round(cycles);

            if (whole < 1.0 || Math.Abs(cycles - whole) > 1e-9 * Math.Max(1.0, whole))
            {
                return null;
            }

            var amplitude = endHarmonics is null
                ? term.Amplitude
                : term.Amplitude + ((endHarmonics[k].Amplitude - term.Amplitude) * fraction);

            total += amplitude * _waveforms[drive].Mean;
        }

        return total;
    }

    /// <inheritdoc/>
    public double PotentialAt(in Vec3 position, double timeSeconds) => Potential(in position, timeSeconds, before: false);

    /// <inheritdoc/>
    public double PotentialBefore(in Vec3 position, double switchSeconds) => Potential(in position, switchSeconds, before: true);

    /// <summary>The potential at an instant, or at a switch from before it.</summary>
    /// <param name="position">The point.</param>
    /// <param name="timeSeconds">The instant.</param>
    /// <param name="before">Whether a switch is approached from before.</param>
    /// <returns>The potential.</returns>
    private double Potential(in Vec3 position, double timeSeconds, bool before)
    {
        var total = 0.0;

        for (var k = 0; k < _channels.Length; k++)
        {
            var weight = Weight(k, timeSeconds, before);

            if (weight != 0.0)
            {
                total += _channels[k].PotentialAt(in position) * weight;
            }
        }

        return total;
    }

    /// <inheritdoc/>
    /// <remarks>The field at the start of the cycle.</remarks>
    public Vec3 ElectricFieldAt(in Vec3 position) => ElectricFieldAt(in position, 0.0);

    /// <inheritdoc/>
    /// <remarks>The potential at the start of the cycle.</remarks>
    public double PotentialAt(in Vec3 position) => PotentialAt(in position, 0.0);

    /// <inheritdoc/>
    /// <remarks>
    /// Zero, always. Every channel shares one grid, so a region that is field-free
    /// in one is field-free in all - but only at this instant, and the guarantee
    /// this returns is about a whole run. A driven field has no field-free regions
    /// that stay that way.
    /// </remarks>
    public double FieldFreeRunLength(in Vec3 position, in Vec3 direction) => 0.0;

    /// <inheritdoc/>
    public double SignedDistanceToDiscontinuity(in Vec3 position) =>
        Metal?.SignedDistanceToDiscontinuity(in position) ?? double.PositiveInfinity;

    /// <inheritdoc/>
    /// <remarks>
    /// The first channel's, as for the metal: every channel is the same geometry, so a reflected
    /// channel sum's members - each half's own, the plane - are the same in all of them.
    /// </remarks>
    public int DiscontinuityMembers => Metal?.DiscontinuityMembers ?? 1;

    /// <inheritdoc/>
    public double MemberDistanceToDiscontinuity(int member, in Vec3 position) =>
        Metal?.MemberDistanceToDiscontinuity(member, in position) ?? double.PositiveInfinity;

    /// <inheritdoc/>
    public void MemberDistancesToDiscontinuity(in Vec3 position, Span<double> distances)
    {
        if (Metal is { } metal)
        {
            metal.MemberDistancesToDiscontinuity(in position, distances);
        }
        else
        {
            distances.Fill(double.PositiveInfinity);
        }
    }

    /// <inheritdoc/>
    public void DiscontinuityMemberGates(Span<int> gates)
    {
        if (Metal is { } metal)
        {
            metal.DiscontinuityMemberGates(gates);
        }
        else
        {
            gates.Fill(-1);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Every channel is the same geometry at different potentials, so the metal is
    /// in the same place in all of them and the first is as good as any.
    /// </remarks>
    public double SignedDistanceToConductor(in Vec3 position) =>
        Metal is IConductorBounded bounded
            ? bounded.SignedDistanceToConductor(in position)
            : double.PositiveInfinity;

    /// <inheritdoc/>
    public string? ConductorAt(in Vec3 position) =>
        Metal is IConductorBounded bounded ? bounded.ConductorAt(in position) : null;
}
