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
/// <b>A crossing is landed on, not interpolated.</b> The integrator cuts the step to end on
/// the plane, by the bisection on real Runge-Kutta steps it lands on a detector with, so a
/// recorded state carries the integrator's own accuracy and no interpolant's. In a
/// field-free run the crossing of a straight line is arithmetic. It costs about fifty steps a
/// crossing, which is nothing for a beam through a few planes and is worth knowing for an ion
/// that oscillates through one thousands of times.
/// </para>
/// <para>
/// <b>Landing on a plane changes the steps a flight takes</b>, so a flight recorded at a
/// plane agrees with the same flight unrecorded to its tolerance and not to the bit. A
/// flight that crosses no plane is the unrecorded flight exactly.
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

        if (_crossings.Count >= _capacity)
        {
            Truncated = true;
        }
    }

    /// <summary>
    /// The first plane a straight run from <paramref name="state"/> along
    /// <paramref name="direction"/> crosses within <paramref name="run"/>, and how far along.
    /// </summary>
    /// <param name="state">Where the run starts.</param>
    /// <param name="direction">The unit direction of travel.</param>
    /// <param name="run">The length of the run.</param>
    /// <param name="inclusive">Whether a crossing exactly at the end of the run counts.</param>
    /// <param name="plane">The plane crossed, or minus one.</param>
    /// <returns>The distance to the crossing, or positive infinity.</returns>
    internal double FirstAlong(in PhaseState state, in Vec3 direction, double run, bool inclusive, out int plane)
    {
        plane = -1;

        if (!Recording)
        {
            return double.PositiveInfinity;
        }

        var best = double.PositiveInfinity;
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

            if (at < best && (at < run || (inclusive && at == run)))
            {
                best = at;
                plane = i;
            }
        }

        return best;
    }
}
