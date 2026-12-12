using Einzel.Core.Geometry;

namespace Einzel.Transport.Integration;

/// <summary>One ion crossing one recording plane.</summary>
/// <param name="Plane">Which plane, by its place in the list the recorder was made with.</param>
/// <param name="TimeSeconds">When, in seconds from launch.</param>
/// <param name="State">Where the ion was and how it was moving, on the plane.</param>
/// <param name="Direction">
/// Plus one for a crossing along the plane's normal, minus one for a crossing against it.
/// </param>
public readonly record struct PlaneCrossing(int Plane, double TimeSeconds, PhaseState State, int Direction);

/// <summary>
/// Planes a flight is recorded at as it passes through them, without being stopped.
/// </summary>
/// <remarks>
/// <para>
/// A detector ends a flight and so can say what an ion was doing in one place only. The
/// question asked of a beamline is as often about the middle of it: how wide the packet is
/// at an aperture, what energy it has between two stages, when it passes a gate. A recording
/// plane answers that for every ion that crosses it, in either direction and as often as it
/// crosses, and the flight goes on.
/// </para>
/// <para>
/// <b>A crossing is found on real steps, not interpolated.</b> Where a step crosses a plane,
/// the step length that ends on the plane is found by the bisection on real Runge-Kutta steps
/// a detector is landed on with, and the state recorded is that step's: the integrator's own
/// accuracy and no interpolant's. In a field-free run the crossing of a straight line is
/// arithmetic. It costs about fifty steps a crossing, which is nothing for a beam through a
/// few planes and is worth knowing for an ion that oscillates through one thousands of times.
/// </para>
/// <para>
/// <b>Recording does not change the flight.</b> The step that crossed the plane is taken
/// whole, as it would have been, so a recorded flight is the unrecorded one to the last bit:
/// every figure read off a flight is the same whether or not the model declares a plane.
/// </para>
/// <para>
/// One instance is one flight's: it remembers which side of each plane the ion is on.
/// </para>
/// </remarks>
public sealed class PlaneCrossings
{
    private readonly Vec3[] _points;
    private readonly Vec3[] _normals;

    // Plus or minus one for the side the ion was last known to be on, zero while that is not
    // known: an ion launched exactly on a plane is on neither side until it has moved.
    private readonly int[] _side;

    private readonly List<PlaneCrossing> _crossings = [];
    private readonly int _capacity;

    // Crossings found over the step in hand, kept if the step taken reaches them.
    private readonly (double At, int Plane, PhaseState State)[] _pending;
    private int _pendingCount;

    // The planes recorded over the step or run in hand, so that its end is not taken for a
    // second crossing of one of them where it ends within a rounding of the plane.
    private readonly bool[] _recorded;

    /// <summary>Creates a recorder for one flight.</summary>
    /// <param name="planes">Each plane as a point on it and its normal, which need not be a unit vector.</param>
    /// <param name="capacity">
    /// The most crossings kept. Past it the flight is no longer landed on any plane and
    /// <see cref="Truncated"/> is set, so a trapped ion cannot spend its whole flight landing.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="planes"/> is null.</exception>
    /// <exception cref="ArgumentException">A normal has no length, or is not finite.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public PlaneCrossings(IReadOnlyList<(Vec3 Point, Vec3 Normal)> planes, int capacity = 100_000)
    {
        ArgumentNullException.ThrowIfNull(planes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _points = new Vec3[planes.Count];
        _normals = new Vec3[planes.Count];
        _side = new int[planes.Count];
        _pending = new (double, int, PhaseState)[planes.Count];
        _recorded = new bool[planes.Count];
        _capacity = capacity;

        for (var i = 0; i < planes.Count; i++)
        {
            var length = planes[i].Normal.Length;

            if (!(length > 0.0) || !double.IsFinite(length))
            {
                throw new ArgumentException($"recording plane {i} has a normal with no direction", nameof(planes));
            }

            _points[i] = planes[i].Point;
            _normals[i] = planes[i].Normal / length;
        }
    }

    /// <summary>How many planes are recorded at.</summary>
    public int Count => _points.Length;

    /// <summary>Every crossing so far, in the order they happened.</summary>
    public IReadOnlyList<PlaneCrossing> Crossings => _crossings;

    /// <summary>
    /// True when the capacity was reached: the crossings after it happened and were not
    /// landed on or kept.
    /// </summary>
    public bool Truncated { get; private set; }

    /// <summary>Whether the flight is still to be landed on these planes.</summary>
    internal bool Recording => !Truncated && _points.Length > 0;

    /// <summary>The signed distance of a point from a plane, positive on the side its normal points to.</summary>
    internal double Distance(int plane, in Vec3 position) =>
        Vec3.Dot(_normals[plane], position - _points[plane]);

    /// <summary>
    /// The distance from a plane counted positive on the side the ion was last known to be
    /// on, so that it goes negative when the ion crosses; zero while the side is not known.
    /// </summary>
    internal double Measure(int plane, in PhaseState state)
    {
        var position = state.Position;

        return _side[plane] * Distance(plane, in position);
    }

    /// <summary>Takes the side of every plane the ion is clearly on, where that is not yet known.</summary>
    internal void Settle(in PhaseState state)
    {
        var position = state.Position;

        for (var i = 0; i < _side.Length; i++)
        {
            if (_side[i] == 0)
            {
                _side[i] = Math.Sign(Distance(i, in position));
            }
        }
    }

    /// <summary>Records the ion on a plane it has been landed on, and puts it on the other side.</summary>
    internal void Land(int plane, double timeSeconds, in PhaseState state)
    {
        // From the side it was on to the other: off the positive side is against the normal.
        _crossings.Add(new PlaneCrossing(plane, timeSeconds, state, -_side[plane]));
        _side[plane] = -_side[plane];
        _recorded[plane] = true;

        if (_crossings.Count >= _capacity)
        {
            Truncated = true;
        }
    }

    /// <summary>Starts the search over a new step or run: nothing is pending and no plane has been recorded in it.</summary>
    internal void Begin()
    {
        _pendingCount = 0;
        Array.Clear(_recorded);
    }

    /// <summary>Offers a crossing found over the step in hand: a plane, and the step length that reaches it.</summary>
    internal void Offer(int plane, double at, in PhaseState state)
    {
        if (_pendingCount < _pending.Length)
        {
            _pending[_pendingCount++] = (at, plane, state);
        }
    }

    /// <summary>
    /// Keeps the crossings offered that the step actually taken reached, in the order they
    /// happened, and then any plane the ion has ended on.
    /// </summary>
    /// <param name="startSeconds">When the step started.</param>
    /// <param name="taken">How long the step taken was; a landing may have cut it short of a crossing.</param>
    /// <param name="endSeconds">When it ended.</param>
    /// <param name="end">Where it ended.</param>
    internal void Commit(double startSeconds, double taken, double endSeconds, in PhaseState end)
    {
        Keep(startSeconds, taken);

        // A plane lying in a surface the flight was landed on - a detector's, an electrode's,
        // a field's own boundary - is reached by that landing and by no crossing of the
        // step's: the two are found by separate bisections on two descriptions of one plane,
        // which need not agree to the last bit. A landing ends on its surface or a rounding
        // past it, so the ion is on such a plane or past it here, and has crossed it. Measured
        // and not proved: 40,000 ions onto a tilted detector written two ways, stepped and on
        // a straight run, each recorded with no allowance for rounding. Not a plane already
        // recorded over this step, which the end may be a rounding short of.
        for (var i = 0; i < _side.Length && !Truncated; i++)
        {
            if (_side[i] != 0 && !_recorded[i] && Measure(i, in end) <= 0.0)
            {
                Land(i, endSeconds, in end);
            }
        }

        Settle(in end);
    }

    // Keeps the crossings offered that a step of the given length reached, in order.
    private void Keep(double startSeconds, double taken)
    {
        // In order: a handful at most, so an insertion sort.
        for (var i = 1; i < _pendingCount; i++)
        {
            var moved = _pending[i];
            var j = i - 1;

            while (j >= 0 && _pending[j].At > moved.At)
            {
                _pending[j + 1] = _pending[j];
                j--;
            }

            _pending[j + 1] = moved;
        }

        for (var i = 0; i < _pendingCount && !Truncated; i++)
        {
            if (_pending[i].At <= taken)
            {
                Land(_pending[i].Plane, startSeconds + _pending[i].At, in _pending[i].State);
            }
        }

        _pendingCount = 0;
    }

    /// <summary>
    /// Records every plane a straight run from <paramref name="state"/> along
    /// <paramref name="direction"/> reaches, where it is met.
    /// </summary>
    /// <param name="state">Where the run starts.</param>
    /// <param name="direction">The unit direction of travel.</param>
    /// <param name="run">The length of the run.</param>
    /// <param name="speed">The ion's speed along it.</param>
    /// <param name="startSeconds">When the run starts.</param>
    internal void RecordAlong(in PhaseState state, in Vec3 direction, double run, double speed, double startSeconds)
    {
        Begin();

        if (!Recording)
        {
            return;
        }

        var position = state.Position;

        for (var i = 0; i < _side.Length; i++)
        {
            if (_side[i] == 0)
            {
                continue;
            }

            var from = _side[i] * Distance(i, in position);
            var rate = _side[i] * Vec3.Dot(_normals[i], direction);

            if (!(from > 0.0) || !(rate < 0.0))
            {
                continue;
            }

            var at = from / -rate;

            if (at <= run)
            {
                Offer(i, at / speed, new PhaseState(position + (direction * at), state.Velocity));
            }
        }

        // Kept in the order met, at their own times. The end of the run is looked at by the
        // caller once the ion is there.
        Keep(startSeconds, double.PositiveInfinity);
    }
}
