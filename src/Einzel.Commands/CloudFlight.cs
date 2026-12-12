using Einzel.Analysis;
using Einzel.Transport;

namespace Einzel.Commands;

/// <summary>
/// Where one ion ended up, when it did not reach the detector.
/// </summary>
/// <param name="Surface">
/// The electrode it struck, or a description of how else it was lost.
/// </param>
/// <param name="Ions">How many ions were lost that way.</param>
/// <remarks>
/// ACC-5: "Transmission itemized by loss surface and mechanism, with intervals.
/// Never 92 percent." A bare percentage says an instrument loses ions; a named
/// surface says which one to move.
/// </remarks>
public sealed record LossChannel(string Surface, int Ions);

/// <summary>
/// What became of one ion of a cloud, and when: the raw ledger the arrival counts,
/// the losses by surface and the arrival-time peak are all computed from.
/// </summary>
/// <param name="Ion">The ion's index in the cloud, from zero.</param>
/// <param name="Outcome">The integrator's outcome name: <c>StopConditionMet</c> for an arrival, <c>MissedDetector</c> for a crossing of the plane outside the detector's declared radius, <c>StruckElectrode</c>, <c>MaximumFlightTimeReached</c>, and so on.</param>
/// <param name="Surface">The electrode struck, or the further detector plane crossed, by the name the model author wrote; null for an arrival at the detector's own plane and for an ion that ended on no surface.</param>
/// <param name="TimeSeconds">When the flight ended, in seconds from launch.</param>
/// <remarks>
/// Kept per ion rather than summarised because a mass scan is read off exactly this: an
/// ion's ejection instant is its mass on the scan's axis, so a spectrum is a histogram
/// of these times and cannot be recovered from a peak width and a transmission. The end
/// position says where on a surface an ion struck, which is how an ejection slot's
/// efficiency is attributed - to the slot's width, or to the ions' spread.
/// </remarks>
public sealed record IonEvent(int Ion, string Outcome, string? Surface, double TimeSeconds)
{
    /// <summary>Where the flight ended, in metres: the impact point for a strike, the crossing for an arrival.</summary>
    public Core.Geometry.Vec3 Position { get; init; }
}

/// <summary>
/// What one flight of a source cloud produced.
/// </summary>
/// <param name="Peak">The arrival-time peak the cloud formed at the detector.</param>
/// <param name="Arrived">
/// The ions that reached it, in the state they reached it in. Shorter than the
/// launched cloud whenever the geometry lost some, which is the point.
/// </param>
/// <param name="Losses">
/// Where the rest went, by surface, largest first and then alphabetical so the
/// ordering is deterministic (CLI-5).
/// </param>
/// <remarks>
/// Three views of one run. Arrival times give peak shape, resolving power and
/// transmission; the final states give emittance and everything else about where
/// the packet is and which way it is going; the losses say which surface to blame.
/// Keeping all three means an ensemble run answers "how sharp", "will it fit" and
/// "where did the rest go" without flying three times.
/// </remarks>
/// <param name="Collisions">
/// How many collisions the whole ensemble made. Zero in vacuum.
/// </param>
/// <remarks>
/// <see cref="Peak"/> is null when fewer than two ions arrived, because an arrival
/// peak needs two points to have a width. <strong>The flight is still a result.</strong>
/// A packet that loses everything is exactly the case ACC-5 exists for - the losses
/// are itemised by the surface the model author named, and they are most worth
/// reading when the transmission is zero. Treating no-peak as no-flight threw that
/// away at the one point it mattered.
/// </remarks>
/// <param name="ScatteredIons">
/// How many ions collided at least once. Reported beside the arrival times because
/// COL-1 keeps scattered ions that stay within acceptance rather than discarding
/// them, so a count of zero and a count equal to the ensemble mean very different
/// peaks and neither is visible from a transmission figure.
/// </param>
public sealed record CloudFlight(
    ArrivalTimePeak? Peak,
    IReadOnlyList<PhaseState> Arrived,
    IReadOnlyList<LossChannel> Losses,
    int Collisions = 0,
    int ScatteredIons = 0)
{
    /// <summary>
    /// How many threads flew this cloud's ions: one where it was flown on the caller's, as a
    /// small cloud and a space-charge packet are. Not part of the result - a cloud is the
    /// same cloud however many flew it - and kept so a test can see that several did.
    /// </summary>
    internal int FlightThreads { get; init; } = 1;

    /// <summary>
    /// The arrivals that crossed the detector plane, where the model also collects on
    /// electrodes; null where every arrival is at the plane.
    /// </summary>
    /// <remarks>
    /// An emittance, a Twiss orientation and the packet's arrival energy are statements about
    /// one packet crossing one plane. Ions that ended on a dynode behind another slit, facing
    /// another way, are arrivals for a count and a time and are not part of that packet.
    /// </remarks>
    public IReadOnlyList<PhaseState>? PlaneArrivals { get; init; }

    /// <summary>The arrivals at the detector plane: all of them unless electrodes collect too.</summary>
    public IReadOnlyList<PhaseState> AtPlane => PlaneArrivals ?? Arrived;

    /// <summary>
    /// Members still in flight at the time limit, having struck nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The states a packet that never arrives still has. A thermalised cloud in a gas
    /// has no preferred direction and reaches no detector, so everything measurable
    /// about it is here rather than in <see cref="Arrived"/> - and a figure that read
    /// the arrivals would be selecting the fast members and reporting a temperature too
    /// high.
    /// </para>
    /// <para>
    /// Distinct from the loss channel of the same name, which counts them. This carries
    /// what they were doing.
    /// </para>
    /// </remarks>
    public IReadOnlyList<PhaseState> Remaining { get; init; } = [];

    /// <summary>
    /// Where the arrivals arrived, where the model declares electrodes that collect: the
    /// detector plane and each collector that took any, largest first. Empty where the plane
    /// is the only detector, since the count is then <see cref="Arrived"/>'s.
    /// </summary>
    public IReadOnlyList<LossChannel> ArrivedAt { get; init; } = [];

    /// <summary>Every launched ion's outcome and end time, in launch order.</summary>
    public IReadOnlyList<IonEvent> Events { get; init; } = [];

    /// <summary>
    /// What the detector has to say about the arrivals: empty, or the one warning that an
    /// unbounded detector plane counted ions that had left the instrument.
    /// </summary>
    /// <remarks>
    /// Carried on the flight as well as sent to the caller's sink, because a caller with no
    /// sink - <c>einzel run</c> assembles its own warning list - would otherwise drop it at
    /// this seam, which is where evidence about a computation has been dropped before.
    /// </remarks>
    public IReadOnlyList<Core.Results.ValidityWarning> DetectorWarnings { get; init; } = [];

    /// <summary>
    /// What the flight itself earned about its own quality, to be carried onto every number
    /// read off it.
    /// </summary>
    /// <remarks>
    /// Empty for a flight in which every ion's integration finished. A member the integrator
    /// gave up on - a step-size underflow, an exhausted step budget - is counted among the
    /// losses under its own name, and a count in a loss table reads as something the
    /// instrument did. This is where the flight says it was the integration instead.
    /// </remarks>
    public IReadOnlyList<Core.Results.ValidityWarning> Warnings { get; init; } = [];

    /// <summary>
    /// False when the integrator gave up on any member, so the flight stops part way for a
    /// numerical reason and the figures read off it are of a packet that was not flown to
    /// its end.
    /// </summary>
    public bool Finished { get; init; } = true;
}
