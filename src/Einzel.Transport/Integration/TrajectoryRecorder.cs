using Einzel.Core.Geometry;

namespace Einzel.Transport.Integration;

/// <summary>One sampled point on a trajectory.</summary>
/// <param name="TimeSeconds">Elapsed flight time.</param>
/// <param name="Position">Position, in meters.</param>
/// <param name="Velocity">Velocity, in meters per second.</param>
public readonly record struct TrajectorySample(double TimeSeconds, Vec3 Position, Vec3 Velocity);

/// <summary>
/// Records a trajectory for rendering and export, on its own cadence.
/// </summary>
/// <remarks>
/// <para>
/// TRJ-1: "Trajectory output for rendering is a separately sampled stream with
/// its own cadence, independent of integration steps. Integration steps cluster
/// where the physics is hard, which is not where a picture needs points; and a
/// full step record for 10^4 ions is unrenderable regardless."
/// </para>
/// <para>
/// Both halves of that show up here. Inside a mirror the integrator may take
/// hundreds of steps across a few millimeters, which a figure does not need; over
/// a meters-long field-free drift it takes one analytic advance, which a figure
/// does need both ends of. So the recorder samples on elapsed time, and
/// additionally forces a sample at each end of an analytic advance so a straight
/// segment keeps its endpoints.
/// </para>
/// <para>
/// Every sample carries the true time, position, and velocity at that point. The
/// cadence controls how often a sample is taken, never what it claims.
/// </para>
/// <para>
/// One limit worth stating plainly, because the requirement says "independent of
/// integration steps" and this is independent in only one direction. Samples are
/// offered at accepted steps and at the ends of analytic advances, so the stream
/// can be <em>coarser</em> than the steps but never <em>finer</em>: asking for a
/// 1 ns cadence across a region the integrator crosses in 50 ns steps yields
/// samples every 50 ns, not every 1 ns. Full independence needs dense output —
/// the interpolating polynomial Dormand-Prince can evaluate anywhere inside a
/// step — which is not implemented here. In practice the gap is narrow: where
/// steps are long the motion is either field-free, and advanced exactly as a
/// straight line that needs only its two endpoints, or smooth enough that the
/// controller had no reason to refine.
/// </para>
/// <para>
/// Supplying a recorder makes the integration allocate, in proportion to the
/// sample count. The allocation-free guarantee in
/// <see cref="TrajectoryIntegrator"/> applies when no recorder is supplied, which
/// is the case for ensembles and optimization, where nothing is being drawn.
/// </para>
/// </remarks>
public sealed class TrajectoryRecorder
{
    private readonly List<TrajectorySample> _samples = [];
    private double _nextSampleTime;

    // For a recorder that learns its cadence as it goes (ForPicture): whether each kept sample
    // was forced, how many were not, and how many of those it holds before spacing them out.
    private readonly List<bool>? _forced;
    private readonly int _regularBudget;
    private int _regular;
    private double _interval;

    /// <summary>Creates a recorder sampling at the given cadence.</summary>
    /// <param name="intervalSeconds">Nominal interval between samples, in seconds.</param>
    /// <param name="capacity">
    /// Ceiling on retained samples, as a guard against an unrenderable file.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The interval or capacity is not positive.</exception>
    public TrajectoryRecorder(double intervalSeconds, int capacity = 200_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(intervalSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _interval = intervalSeconds;
        Capacity = capacity;
    }

    private TrajectoryRecorder(int regularBudget)
    {
        _forced = [];
        _regularBudget = regularBudget;
        Capacity = int.MaxValue;
    }

    /// <summary>
    /// Creates a recorder for a path to be drawn in about a given number of points, of a
    /// flight whose length is not known until it has been flown.
    /// </summary>
    /// <param name="samples">How many points the flight's length is to be divided into.</param>
    /// <returns>The recorder; read the path with <see cref="Spaced"/> when the flight is over.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="samples"/> is not positive.</exception>
    /// <remarks>
    /// <para>
    /// A cadence chosen for a picture is the flight's length over the points wanted, and the
    /// length is what the flight is flown to find out. The way round that was to fly every
    /// drawn ion twice: once to learn the length and once to record at the cadence it gives.
    /// A recorder takes no part in a flight - it is offered accepted steps and keeps some -
    /// so the second flight computed nothing the first had not, and for a model drawn as one
    /// long path it was half of the wait for a picture.
    /// </para>
    /// <para>
    /// This keeps every step it is offered until it holds <see cref="SpacingsHeld"/> times
    /// the points wanted, then doubles its spacing and lets go of the samples nearer
    /// together than that, and goes on. So at any moment it holds the flight so far at a
    /// spacing between an eighth and a quarter of what a path of that length will be drawn
    /// at, in a bounded number of points; <see cref="Spaced"/> then spaces them at the
    /// flight's length over the points wanted. Samples the integrator forces - the ends of
    /// an analytic advance, a collision, where an ion stops - are always kept, as they are
    /// by a recorder with a fixed cadence.
    /// </para>
    /// <para>
    /// Every sample is still a state the flight passed through. What differs from recording
    /// at the final cadence from the start is which accepted steps are kept: a gap can be up
    /// to a quarter longer than the cadence, never a point that was not flown.
    /// </para>
    /// </remarks>
    public static TrajectoryRecorder ForPicture(int samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);

        return new TrajectoryRecorder(checked(SpacingsHeld * samples));
    }

    /// <summary>
    /// How many times the points wanted a recorder made by <see cref="ForPicture"/> holds
    /// before it doubles its spacing: after a doubling it holds between half this and this.
    /// </summary>
    public const int SpacingsHeld = 8;

    /// <summary>The nominal sampling interval, in seconds: for a recorder made by <see cref="ForPicture"/>, the spacing it has reached.</summary>
    public double IntervalSeconds => _interval;

    /// <summary>Ceiling on retained samples.</summary>
    public int Capacity { get; }

    /// <summary>The samples, in flight order.</summary>
    public IReadOnlyList<TrajectorySample> Samples => _samples;

    /// <summary>
    /// Whether the capacity was reached and later samples were dropped. Reported
    /// rather than silent: spec section 22 warns against caps that read as
    /// complete coverage when they are not.
    /// </summary>
    public bool Truncated { get; private set; }

    internal void Offer(double time, in PhaseState state, bool force)
    {
        // Never two samples at the same instant. The launch point and the start of
        // the first analytic advance are the same state, and a duplicated vertex
        // makes a zero-length segment in the exported polyline.
        if (_samples.Count > 0 && time <= _samples[^1].TimeSeconds)
        {
            return;
        }

        if (!force && _samples.Count > 0 && time < _nextSampleTime)
        {
            return;
        }

        if (_samples.Count >= Capacity)
        {
            Truncated = true;
            return;
        }

        _samples.Add(new TrajectorySample(time, state.Position, state.Velocity));
        _nextSampleTime = time + _interval;

        if (_forced is null)
        {
            return;
        }

        // The launch is a forced sample, so every regular one has a sample before it.
        _forced.Add(force);

        if (!force && ++_regular > _regularBudget)
        {
            // Twice the spacing reached, or where none has been yet, the spacing that would
            // have kept half of what is held.
            var flown = time - _samples[0].TimeSeconds;

            _interval = _interval > 0.0 ? 2.0 * _interval : flown / (_regularBudget / 2);

            Respace(_interval);
            _nextSampleTime = _samples[^1].TimeSeconds + _interval;
        }
    }

    /// <summary>
    /// The path of a recorder made by <see cref="ForPicture"/>, spaced at the flight's
    /// length over the points wanted.
    /// </summary>
    /// <param name="samples">How many points the flight's length is divided into.</param>
    /// <returns>
    /// The kept samples at least that far apart in time, with every forced sample among them,
    /// the last sample kept whatever its spacing, and between them the samples the path's
    /// shape needs (<see cref="ShapeFraction"/>), up to <see cref="ShapePoints"/> times the
    /// points wanted.
    /// </returns>
    /// <remarks>
    /// <b>Even spacing alone cuts corners.</b> 256 points over a flight that turns round fifty
    /// times are five a turn, and an Astral's ions were drawn turning anywhere from half way
    /// down a mirror to its full depth, each ion differently, where every one of them turns at
    /// one depth. So a held sample that stands off the line drawn between its neighbors is
    /// kept as well. A path the even points already draw gains none.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="samples"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">The recorder has a fixed cadence.</exception>
    public IReadOnlyList<TrajectorySample> Spaced(int samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);

        if (_forced is null)
        {
            throw new InvalidOperationException("only a recorder made by ForPicture is spaced after its flight");
        }

        if (_samples.Count < 2)
        {
            return _samples;
        }

        var spacing = (_samples[^1].TimeSeconds - _samples[0].TimeSeconds) / samples;

        if (spacing > _interval)
        {
            _interval = spacing;
            Respace(spacing, samples);
        }

        return _samples;
    }

    /// <summary>
    /// How far a held sample may stand off the drawn line, as a fraction of the longest side
    /// of the box round the path: a fifth of a percent, two pixels of a thousand.
    /// </summary>
    public const double ShapeFraction = 0.002;

    /// <summary>How many times the points wanted a path's shape may add to it, at most.</summary>
    public const int ShapePoints = 2;

    /// <summary>
    /// How many times the points wanted a drawn path may hold in all: its even points and its
    /// collisions, and what its shape adds. The shape takes only the room the others leave, because
    /// a path over this is thinned evenly, and that would drop collisions to make room for turns.
    /// </summary>
    public const int PicturePoints = 4 + ShapePoints;

    /// <summary>Lets go of every unforced sample nearer in time than a spacing to the sample kept before it.</summary>
    private void Respace(double spacing, int? samples = null)
    {
        var last = _samples.Count - 1;
        var keep = new bool[_samples.Count];
        var next = _samples[0].TimeSeconds + spacing;

        keep[0] = true;

        for (var k = 1; k <= last; k++)
        {
            if (_forced![k] || _samples[k].TimeSeconds >= next || (samples is not null && k == last))
            {
                keep[k] = true;
                next = _samples[k].TimeSeconds + spacing;
            }
        }

        // Only a finished path has a shape to keep: while the flight goes on, the budget rules.
        if (samples is { } wanted)
        {
            KeepShape(keep, Math.Min(ShapePoints * wanted, (PicturePoints * wanted) - keep.Count(k => k)));
        }

        var kept = 0;

        _regular = 0;

        for (var k = 0; k <= last; k++)
        {
            if (!keep[k])
            {
                continue;
            }

            _samples[kept] = _samples[k];
            _forced![kept] = _forced[k];

            if (k > 0 && !_forced[kept])
            {
                _regular++;
            }

            kept++;
        }

        _samples.RemoveRange(kept, _samples.Count - kept);
        _forced!.RemoveRange(kept, _forced.Count - kept);
    }

    /// <summary>Marks the samples that stand off the line between the marked ones on either side, up to a limit.</summary>
    private void KeepShape(bool[] keep, int limit)
    {
        double Side(Func<Vec3, double> axis) => _samples.Max(s => axis(s.Position)) - _samples.Min(s => axis(s.Position));

        var tolerance = ShapeFraction * Math.Max(Side(p => p.X), Math.Max(Side(p => p.Y), Side(p => p.Z)));

        if (!(tolerance > 0.0))
        {
            return;
        }

        // The sample standing farthest off its span's line first, so where there are more than
        // the limit - a driven ion's every wiggle - what is kept is the largest of it.
        var spans = new PriorityQueue<(int From, int Farthest, int To), double>();

        void Consider(int from, int to)
        {
            var farthest = -1;
            var distance = tolerance;

            for (var k = from + 1; k < to; k++)
            {
                var off = Off(_samples[k], _samples[from], _samples[to]);

                if (off > distance)
                {
                    distance = off;
                    farthest = k;
                }
            }

            if (farthest > 0)
            {
                spans.Enqueue((from, farthest, to), -distance);
            }
        }

        var start = 0;

        for (var k = 1; k < keep.Length; k++)
        {
            if (keep[k])
            {
                Consider(start, k);
                start = k;
            }
        }

        for (var added = 0; added < limit && spans.TryDequeue(out var span, out _); added++)
        {
            keep[span.Farthest] = true;
            Consider(span.From, span.Farthest);
            Consider(span.Farthest, span.To);
        }
    }

    /// <summary>
    /// How far a sample is from where a drawn line has the ion at its time: from the point as far
    /// along the line as the sample is through its time.
    /// </summary>
    /// <remarks>
    /// Never less than its distance from the line, so the line's shape is kept as it was when that was
    /// what was asked. The time as well, because the ions are played along their drawn paths: the
    /// last microsecond of a millisecond's flight, straight and in one span, put an accelerating
    /// ion a good way from where it was.
    /// </remarks>
    private static double Off(in TrajectorySample point, in TrajectorySample a, in TrajectorySample b)
    {
        var span = b.TimeSeconds - a.TimeSeconds;
        var fraction = span > 0.0 ? (point.TimeSeconds - a.TimeSeconds) / span : 0.0;

        return (point.Position - (a.Position + ((b.Position - a.Position) * fraction))).Length;
    }
}
