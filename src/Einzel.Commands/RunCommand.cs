using System.Text.Json.Serialization;
using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Project;
using Einzel.Transport;
using Einzel.Fields;
using Einzel.Analysis;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>The outcome of validating a model.</summary>
public sealed record ValidateOutcome
{
    /// <summary>Whether the document validated.</summary>
    public required bool Valid { get; init; }

    /// <summary>The model file, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Content hash of the model document.</summary>
    public required string ModelHash { get; init; }

    /// <summary>The declared schema version.</summary>
    public string? SchemaVersion { get; init; }

    /// <summary>Every error found, in document order.</summary>
    public required IReadOnlyList<EinzelError> Errors { get; init; }

    /// <summary>The line of the file each of <see cref="Errors"/> is on, in their order; null where the file has no such place.</summary>
    /// <remarks>A field that is missing is on the line of the block it is missing from.</remarks>
    public IReadOnlyList<int?> Lines { get; init; } = [];

    /// <summary>The exit code this outcome maps to (CLI-3).</summary>
    [JsonIgnore]
    public ExitCode ExitCode => Valid
        ? ExitCode.Success
        : Errors.Any(e => e.Code == ErrorCodes.RegimeInvalid)
            ? ExitCode.RegimeViolation
            : ExitCode.ValidationFailure;
}


/// <summary>One ion's outcome and end time, as written to the result document.</summary>
/// <param name="Ion">The ion's index in the cloud, from zero.</param>
/// <param name="Outcome">The integrator's outcome name.</param>
/// <param name="Surface">The electrode struck, by name, or null.</param>
/// <param name="TimeUs">When the flight ended, in microseconds from launch.</param>
/// <param name="XMm">Where the flight ended, x in millimeters: the impact point for a strike, the crossing for an arrival.</param>
/// <param name="YMm">Where the flight ended, y in millimeters.</param>
/// <param name="ZMm">Where the flight ended, z in millimeters.</param>
public sealed record IonEventJson(int Ion, string Outcome, string? Surface, double TimeUs, double XMm, double YMm, double ZMm);

/// <summary>What a cloud of ions did, when a model launches one.</summary>
/// <remarks>
/// The Class S half of a result: transmission, acceptance, efficiency, each with a
/// stated interval. Absent when the model launches a single ion, because a
/// transmission of "one out of one" is not a statistic and reporting it as one
/// would be worse than saying nothing.
/// </remarks>
public sealed record EnsembleOutcome
{
    /// <summary>Collisions the whole ensemble made. Zero in vacuum.</summary>
    public int Collisions { get; init; }

    /// <summary>
    /// How many ions collided at least once and still reached the detector or a
    /// surface.
    /// </summary>
    /// <remarks>
    /// COL-1 keeps a scattered ion that stays within acceptance rather than
    /// discarding it as a loss, so this count is the difference between a peak with
    /// a pedestal and one without - and neither is visible from a transmission
    /// figure, which counts both as arrivals.
    /// </remarks>
    public int ScatteredIons { get; init; }

    /// <summary>How many ions were launched.</summary>
    public required int Launched { get; init; }

    /// <summary>How many reached the detector.</summary>
    public required int Arrived { get; init; }

    /// <summary>Fraction arriving, with its binomial interval.</summary>
    public required MeasuredJson Transmission { get; init; }

    /// <summary>
    /// Fraction still inside at the end of the run - neither struck nor arrived.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>What a trap is measured by</b>, since a trapped ion by definition never arrives
    /// anywhere. Without it a working trap and one that lost every ion both report a
    /// transmission of zero, and the terminal shows the alarming number without the
    /// descriptive one - which is how `paul-trap-held`, an example that behaves exactly as
    /// designed, reads as a total failure.
    /// </para>
    /// <para>
    /// Counted from the flight the run already did rather than by calling the `confined`
    /// figure of merit, which re-flies the whole ensemble. Two implementations of one
    /// quantity is the defect that made `run` and `test` disagree twice here.
    /// </para>
    /// </remarks>
    public required MeasuredJson Confined { get; init; }

    /// <summary>
    /// Where the ions that did not arrive went, by surface, largest first.
    /// </summary>
    /// <remarks>
    /// ACC-5 refuses a bare transmission figure and asks for it itemized by loss
    /// surface and mechanism. Empty when everything arrived, which is a statement
    /// rather than an omission.
    /// </remarks>
    public required IReadOnlyList<LossChannel> Losses { get; init; }

    /// <summary>
    /// Where the arrivals arrived, where the model declares electrodes that collect
    /// (<c>detector.collectors</c>): the detector plane and each collector, largest first.
    /// Absent where the plane is the only detector.
    /// </summary>
    public IReadOnlyList<LossChannel>? ArrivedAt { get; init; }

    /// <summary>
    /// For each surface in <see cref="ArrivedAt"/> that is a piece of a collector, the name the
    /// model declares the collector by: <c>dynodeLeft</c> for <c>dynodeLeft-1a</c>. Absent where
    /// no collector that took an ion is written as pieces.
    /// </summary>
    /// <remarks>
    /// A dynode drawn as eleven electrodes is one detector, and its peak is the ions on all of
    /// them. The counts stay by piece, which is where each ion landed; this is what adds them up.
    /// </remarks>
    public IReadOnlyDictionary<string, string>? CollectorOf { get; init; }

    /// <summary>
    /// Every launched ion's outcome and end time, in launch order - the raw ledger
    /// the counts above are computed from. A mass scan is read off this list: each
    /// ion's ejection instant is its position on the scan's mass axis.
    /// </summary>
    public IReadOnlyList<IonEventJson> Events { get; init; } = [];

    /// <summary>
    /// The width enclosing the central half of the arrivals, in nanoseconds.
    /// </summary>
    /// <remarks>
    /// The model-free one, and the width the resolving power is computed from.
    /// Reported alongside <see cref="GaussianFwhmNs"/> rather than instead of it
    /// because the two disagree whenever the peak is not Gaussian, and a reader
    /// given only one of them beside a resolving power will try to reconcile the
    /// wrong pair.
    /// </remarks>
    public double? CentralWidthNs { get; init; }

    /// <summary>
    /// The Gaussian-equivalent full width at half maximum, in nanoseconds.
    /// </summary>
    /// <remarks>
    /// What the literature quotes, and what the turn-around closed form gives, so
    /// it is the one to compare against a published number. It exceeds the central
    /// width whenever the peak has a tail, which a second-order energy aberration
    /// always does.
    /// </remarks>
    public double? GaussianFwhmNs { get; init; }

    /// <summary>
    /// Asymmetry of the peak, which is why the two widths differ.
    /// </summary>
    /// <remarks>
    /// Zero for a symmetric peak. A mirror away from its focus produces a
    /// one-sided second-order tail, and the sign says which side.
    /// </remarks>
    public double? Skewness { get; init; }

    /// <summary>
    /// The part of the Gaussian width imposed before the ion left, by the source
    /// temperature. Zero for a cold cloud.
    /// </summary>
    /// <remarks>
    /// In the same convention as <see cref="GaussianFwhmNs"/> so the two are
    /// directly comparable: this is how much of that width the extraction is
    /// responsible for, and how much room there is to improve anything else. Absent for ions
    /// another run recorded: they were turned round there, and the part of their spread that did
    /// it is not separable here.
    /// </remarks>
    public required double? TurnAroundFwhmNs { get; init; }

    /// <summary>Arrival-time resolving power, model-free at half maximum.</summary>
    public MeasuredJson? ResolvingPower { get; init; }

    /// <summary>Ions in the physical packet, which is what pushes on itself.</summary>
    public required int Population { get; init; }

    /// <summary>
    /// The flight-time error the packet's own charge implies, as a fraction.
    /// </summary>
    /// <remarks>
    /// Reported whether or not it crosses a threshold, because a number that only
    /// appears when it is bad teaches nobody where the edge is. Zero for a single
    /// ion or a packet with no declared extent.
    /// </remarks>
    /// <remarks>
    /// Null when the packet has no beam energy for it to be a fraction of, which a
    /// packet still sitting in its trap does not; and for one species of a packet of several,
    /// where an estimate from its own charge alone would leave out the ions that push it.
    /// </remarks>
    public required double? SpaceChargeTimingFraction { get; init; }

    /// <summary>
    /// How many ions this packet could hold before space charge reaches the 1 ppm
    /// flight-time budget. Null for one species of a packet of several, whose others count too.
    /// </summary>
    public required double? SpaceChargePopulationLimit { get; init; }

    /// <summary>
    /// Geometric emittance of the arriving packet in its wider transverse plane,
    /// in millimeter-milliradians.
    /// </summary>
    /// <remarks>
    /// The phase-space area the packet occupies, and what decides whether it fits
    /// through whatever comes next. Optics trade size against divergence and cannot
    /// reduce the product, so this is the number that says what no downstream lens
    /// can fix.
    /// </remarks>
    /// <remarks>
    /// Null when there was no packet to measure it on - fewer than three ions
    /// arrived. Null rather than zero, because a zero emittance is a real and
    /// meaningful answer (a perfectly parallel beam has one) and a reader cannot
    /// tell a measured zero from an absent measurement if both print as zero.
    /// </remarks>
    public required double? EmittanceMmMrad { get; init; }

    /// <summary>
    /// The same area in the narrower plane, in millimeter-milliradians.
    /// </summary>
    /// <remarks>
    /// Both planes, because a packet is rarely round and a single figure would
    /// average away the axis that is about to clip.
    /// </remarks>
    public required double? EmittanceMinorMmMrad { get; init; }

    /// <summary>
    /// Normalized emittance in the wider plane, in millimeter-milliradians.
    /// </summary>
    /// <remarks>
    /// Measured against transverse momentum rather than angle, so acceleration
    /// leaves it alone. A geometric emittance can be improved by nothing more than
    /// raising the beam energy; this one cannot, which makes it the fair way to
    /// compare two sources.
    /// </remarks>
    public required double? NormalizedEmittanceMmMrad { get; init; }

    /// <summary>
    /// Root-mean-square radius of the arriving packet in its wider plane, in
    /// millimeters.
    /// </summary>
    public required double? PacketRadiusMm { get; init; }

    /// <summary>
    /// The Twiss alpha of the arriving packet: positive while still converging,
    /// zero at a waist, negative once past it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Says which side of the focus the detector sits on, which a width alone
    /// cannot. A packet measured at twice its waist size reads the same either way
    /// and needs the opposite correction.
    /// </para>
    /// <para>
    /// Null when the packet has no phase-space area to form an ellipse from - every
    /// ion exactly parallel, which a cloud with spatial spread and no temperature
    /// is. There is no orientation to report, and reporting one anyway is how a
    /// not-a-number reaches a serializer that has no way to write it.
    /// </para>
    /// </remarks>
    public required double? PacketTwissAlpha { get; init; }
}

/// <summary>
/// The governing dimensionless numbers of a run, on the wire.
/// </summary>
/// <remarks>
/// REG-2 requires these computed rather than assumed. Reported whether or not any
/// of them crosses a threshold, because a reader who can see a Knudsen number of
/// 40 knows something a reader who sees no warning does not: that the run was
/// checked and found comfortable, rather than not checked at all.
/// </remarks>
public sealed record RegimeJson
{
    /// <summary>Gas pressure, in millibar.</summary>
    public required double PressureMbar { get; init; }

    /// <summary>Which collision description was used.</summary>
    public required string CollisionModel { get; init; }

    /// <summary>How far the ion goes between collisions, in millimeters.</summary>
    public required double MeanFreePathMm { get; init; }

    /// <summary>How far a molecule of the gas goes before it meets another, in millimeters.</summary>
    public required double GasMeanFreePathMm { get; init; }

    /// <summary>How wide the space the gas is in is, in millimeters.</summary>
    public required double ApertureMm { get; init; }

    /// <summary>The gas's own free path over that width. Below 1 it flows as a fluid.</summary>
    public required double Knudsen { get; init; }

    /// <summary>Expected collisions over the flight.</summary>
    public required double CollisionsPerFlight { get; init; }

    /// <summary>Expected collisions per drive cycle, absent when undriven.</summary>
    public double? CollisionsPerRfCycle { get; init; }
}


/// <summary>What became of one ion population in a mixture run.</summary>
/// <param name="Name">The name the document gave it.</param>
/// <param name="MobilitySi">The mobility it actually ran with, in m^2/(V s).</param>
/// <param name="MobilityDerived">
/// Whether that was derived from the gas cross section rather than declared - which the reader
/// needs, because a derived mobility is Mason-Schamp for this species' mass and carries that
/// model's assumptions rather than a measurement.
/// </param>
/// <param name="Launched">Real ions of it that were seeded.</param>
/// <param name="Collected">Real ions of it that reached the detector.</param>
/// <param name="Remaining">Real ions of it still in the tracked region.</param>
/// <param name="Losses">Every other way it left, by named surface.</param>
/// <param name="Transmission">Collected over what left the region at all.</param>
/// <param name="MeanTransitUs">Its mean transit, or absent where none of it arrived.</param>
/// <param name="CentroidMm">Where it ended up along the axis.</param>
/// <param name="StableStepUs">
/// The step this population alone would have taken. A mixture runs at the shortest, so this is
/// how a reader sees what sharing one cost.
/// </param>
public sealed record MixtureSpeciesJson(
    string Name,
    double MobilitySi,
    bool MobilityDerived,
    double Launched,
    double Collected,
    double Remaining,
    IReadOnlyList<LossChannel> Losses,
    double Transmission,
    double? MeanTransitUs,
    double CentroidMm,
    double StableStepUs);

/// <summary>What a run of several ion populations produced.</summary>
/// <param name="Species">Each population, in the order declared.</param>
/// <param name="Steps">Shared steps taken.</param>
/// <param name="StepUs">The shared step, which is the shortest any population needed.</param>
/// <param name="StepSetBy">Which population needed it.</param>
/// <param name="SelfFieldSolves">
/// How many times the potential of their total charge was solved, or absent where the document
/// did not ask for one - in which case the populations did not interact at all, and the run is
/// what several separate ones would give.
/// </param>
/// <param name="PeakSelfPotentialVolts">The largest such potential over the run.</param>
/// <param name="NetChargeSi">
/// The net charge that potential was raised by, signed - so a mixture of opposite polarities
/// holding a great deal of charge and raising almost no field says so.
/// </param>
public sealed record MixtureJson(
    IReadOnlyList<MixtureSpeciesJson> Species,
    int Steps,
    double StepUs,
    string StepSetBy,
    int? SelfFieldSolves,
    double? PeakSelfPotentialVolts,
    double? NetChargeSi);

/// <summary>One phase of a sequenced run, as it is reported.</summary>
/// <param name="Name">What the phase is for.</param>
/// <param name="Mode">The transport mode it ran in.</param>
/// <param name="EndsAtUs">When it ended, on the instrument's timeline.</param>
/// <param name="Population">How many real ions the packet held when it ended.</param>
/// <param name="Trajectories">
/// How many trajectories carried them, or zero in a diffusive phase where there are none.
/// </param>
/// <param name="CentroidMm">Where the packet was when the phase ended.</param>
/// <param name="SpreadMm">
/// How wide it was, as one standard deviation of position along each axis in millimeters.
/// Absent where there is nothing to take a width over - a single trajectory, or a phase that
/// lost everything - because zero is a real width.
/// </param>
/// <param name="Converted">Whether the packet was converted into this description.</param>
/// <param name="Assemblies">
/// In a diffusive phase, how many times the density solver assembled its operator: once for
/// a field that held, once per step for one that changed. Zero for a trajectory phase.
/// </param>
/// <param name="WellRebuilds">
/// How many of those assemblies computed the ponderomotive well over the whole grid rather
/// than reusing the one before: one where the ramp moved only DC, one per assembly where it
/// moved an RF amplitude, zero where nothing is driven. The expensive half of a cycle
/// average, so this is what a ramp through a driven geometry actually costs.
/// </param>
/// <param name="SelfFieldSolves">
/// In a diffusive phase asked for a mean field, how many times the density's own charge was
/// solved as a potential; absent where none was asked for. Absent rather than zero, because
/// zero is a real answer - a field that never needed refreshing - and the two must not print
/// the same.
/// </param>
/// <param name="PeakSelfPotentialVolts">
/// The largest self-potential anywhere on the grid during the phase, absent on the same terms.
/// Per phase, because a hold and the pulse after it carry the same ions at very different
/// densities.
/// </param>
/// <param name="Injected">
/// Ions a continuous beam added during a diffusive phase; absent where the model declares no
/// beam.
/// </param>
public sealed record SequencePhaseJson(
    string Name,
    string Mode,
    double EndsAtUs,
    double Population,
    int Trajectories,
    IReadOnlyList<double> CentroidMm,
    IReadOnlyList<double>? SpreadMm,
    bool Converted,
    int Assemblies,
    int WellRebuilds,
    int? SelfFieldSolves = null,
    double? PeakSelfPotentialVolts = null,
    double? Injected = null)
{
    /// <summary>
    /// Each population at the end of the phase, where the run carries several; absent where it
    /// carries one ion.
    /// </summary>
    public IReadOnlyList<SpeciesPhase>? Species { get; init; }
}

/// <summary>One population over a whole sequenced run, as it is reported.</summary>
/// <param name="Name">Which population.</param>
/// <param name="MobilitySi">The mobility it was stepped with, in m2/(V s).</param>
/// <param name="MobilityDerived">Whether that mobility was derived from the gas cross section.</param>
/// <param name="Launched">Real ions of it the run began with.</param>
/// <param name="Injected">Real ions of it a beam added.</param>
/// <param name="Arrived">Real ions of it that reached the detector.</param>
/// <param name="Remaining">Real ions of it still in the tracked region at the end.</param>
/// <param name="Losses">Every other way it left, by named surface.</param>
/// <param name="MeanArrivalUs">
/// When it arrived, on the instrument's clock, weighted by ions; absent where none of it eluted.
/// </param>
/// <param name="ArrivalSpreadUs">The standard deviation of that; absent with it.</param>
public sealed record SequenceSpeciesJson(
    string Name,
    double MobilitySi,
    bool MobilityDerived,
    double Launched,
    double Injected,
    double Arrived,
    double Remaining,
    IReadOnlyList<WeightedLoss> Losses,
    double? MeanArrivalUs,
    double? ArrivalSpreadUs);

/// <summary>What a run across a changing transport mode did (SEQ-1).</summary>
/// <param name="Phases">Each phase, in order.</param>
/// <param name="Conversions">How many boundaries the packet was converted across.</param>
/// <param name="ArrivedIons">Real ions that reached the detector, over every phase.</param>
/// <param name="Losses">Every other way ions left, by named surface, in real ions.</param>
/// <remarks>
/// In real ions rather than trajectory counts, because a conversion re-samples: on the
/// far side of one the trajectory count is a numerical choice while the population is
/// what carries across.
/// </remarks>
public sealed record SequenceJson(
    IReadOnlyList<SequencePhaseJson> Phases,
    int Conversions,
    double ArrivedIons,
    IReadOnlyList<WeightedLoss> Losses)
{
    /// <summary>
    /// When ions reached the detector, averaged over every diffusive leg's arrivals and
    /// placed on the instrument's clock, in microseconds. Absent when nothing arrived.
    /// </summary>
    /// <remarks>
    /// For a mobility analyzer this is the elution time, and the number a spectrum is
    /// calibrated on. It is the diffusive legs' arrivals only: a trajectory leg counts its
    /// arrivals but records no instants for them here.
    /// </remarks>
    public double? MeanArrivalUs { get; init; }

    /// <summary>One standard deviation of the arrival instants, in microseconds.</summary>
    public double? ArrivalSpreadUs { get; init; }

    /// <summary>
    /// Each population over the whole run, where the model declares several; absent where it
    /// declares one ion. Each one's arrivals are also written as
    /// <c>&lt;name&gt;.&lt;species&gt;.arrivals.csv</c>.
    /// </summary>
    public IReadOnlyList<SequenceSpeciesJson>? Species { get; init; }
}

/// <summary>What a diffusive run produced, on the wire.</summary>
/// <remarks>
/// TRN-2: this mode emits a time-resolved density rather than trajectories, so a
/// result has no flight time and no final position. What it has instead is where
/// the ions went and when they got there, which is what a Class S figure is made
/// of - and reporting an invented flight time here would be reporting a quantity
/// the model never computed.
/// </remarks>
public sealed record DiffusionJson
{
    /// <summary>Ions in the initial density.</summary>
    public required double Launched { get; init; }

    /// <summary>Ions that reached the collecting boundary.</summary>
    public required double Collected { get; init; }

    /// <summary>Ions still in the domain when the run ended.</summary>
    public required double Remaining { get; init; }

    /// <summary>
    /// Ions a continuous beam added during the run, already counted in <c>launched</c>, or
    /// absent where the model declares no beam.
    /// </summary>
    public double? Injected { get; init; }

    /// <summary>Where the rest went, by boundary, largest first (ACC-5).</summary>
    public required IReadOnlyList<LossChannel> Losses { get; init; }

    /// <summary>Fraction collected, of those that left.</summary>
    public required double Transmission { get; init; }

    /// <summary>Mean time to reach the collector, in microseconds.</summary>
    public double? MeanTransitUs { get; init; }

    /// <summary>Spread of transit times, in microseconds.</summary>
    public double? TransitSpreadUs { get; init; }

    /// <summary>Mobility used, in square meters per volt-second.</summary>
    public required double MobilitySi { get; init; }

    /// <summary>Whether that mobility was derived rather than declared (TRN-1).</summary>
    public required bool MobilityDerived { get; init; }

    /// <summary>
    /// Bulk speed of the neutral gas, in meters per second, or null where it is
    /// standing still.
    /// </summary>
    /// <remarks>
    /// GAS-1. Reported as a number as well as in a warning because a study over
    /// pressure or flow needs to read it back, and absent rather than zero because
    /// zero is a real answer - a stationary gas - and a reader cannot tell that from
    /// a field that was never consulted.
    /// </remarks>
    public double? GasSpeedSi { get; init; }

    /// <summary>
    /// How many times the density's own self-potential was solved, or null where space charge
    /// was not modeled.
    /// </summary>
    /// <remarks>
    /// Absent rather than zero, which is the rule the rest of this surface follows: zero is a
    /// real answer - a run whose density never moved enough to need a second solve - and a
    /// reader cannot tell that from a run that never modeled charge at all.
    /// </remarks>
    public int? SelfFieldSolves { get; init; }

    /// <summary>
    /// The largest self-potential anywhere in the tracked region, in volts, or null where
    /// space charge was not modeled.
    /// </summary>
    public double? PeakSelfPotentialVolts { get; init; }

    /// <summary>Grid the density was tracked on, columns then rows.</summary>
    public required IReadOnlyList<int> Nodes { get; init; }

    /// <summary>Time steps taken.</summary>
    public required int Steps { get; init; }

    /// <summary>Simulated time, in microseconds.</summary>
    public required double ElapsedUs { get; init; }

    /// <summary>Final density spread, x then y, in millimeters.</summary>
    /// <remarks>
    /// What replaces a packet size when there are no particles to take a variance
    /// over. For a funnel the y figure is the radial compression the device exists
    /// to produce.
    /// </remarks>
    public required IReadOnlyList<double> SpreadMm { get; init; }
}

/// <summary>The outcome of a run.</summary>
public sealed record RunOutcome
{
    /// <summary>The manifest that determines this run (PRJ-3).</summary>
    public required RunManifest Manifest { get; init; }

    /// <summary>Flight time, as the GRD-1 envelope.</summary>
    public required MeasuredJson FlightTime { get; init; }

    /// <summary>Why the integration stopped.</summary>
    public required string Outcome { get; init; }

    /// <summary>Whether the engine computed what it was asked to.</summary>
    /// <remarks>
    /// <para>
    /// <b>Not whether the instrument performed.</b> An ion that struck an electrode, or
    /// that was still held when the declared flight time elapsed, is a result; the
    /// transmission, the itemized losses and <c>confined</c> say what became of it. Only an
    /// integrator that gave up - a step-size underflow, an exhausted step budget - leaves
    /// numbers that stop part way with no bound on how wrong they are.
    /// </para>
    /// <para>
    /// Carried here rather than derived from <see cref="Outcome"/> at the surface, because
    /// deriving it there is what produced a list of the outcome names known when the line
    /// was written. That list had to be widened twice, and still called six of the
    /// thirty-seven shipped examples failures.
    /// </para>
    /// </remarks>
    public required bool Completed { get; init; }

    /// <summary>Where the ion ended, in millimeters.</summary>
    public required IReadOnlyList<double> FinalPositionMm { get; init; }

    /// <summary>Largest relative departure of total energy over the flight (ACC-4).</summary>
    public required double MaximumRelativeEnergyDrift { get; init; }

    /// <summary>
    /// The dimensionless numbers that say whether this mode applies, or null in
    /// vacuum where the question does not arise.
    /// </summary>
    public RegimeJson? Regime { get; init; }

    /// <summary>What a diffusive run produced, or null for a trajectory run.</summary>
    public DiffusionJson? Diffusion { get; init; }

    /// <summary>
    /// What a run of several ion populations produced, or null where the model declared one ion.
    /// </summary>
    /// <remarks>
    /// Mutually exclusive with <see cref="Diffusion"/>, which reports a single density: a
    /// mixture has no single mobility, no single transit and no single density, so filling that
    /// block from the first population would report one species under the name of the run.
    /// </remarks>
    public MixtureJson? Mixture { get; init; }

    /// <summary>
    /// The per-phase result, when the run crossed a transport-mode boundary (SEQ-1).
    /// </summary>
    public SequenceJson? Sequence { get; init; }

    /// <summary>Accepted integrator steps, finest tolerance.</summary>
    public required int AcceptedSteps { get; init; }

    /// <summary>Distance advanced analytically through field-free regions, in meters.</summary>
    public required double AnalyticDriftDistanceM { get; init; }

    /// <summary>Files written by this run, relative to the project root.</summary>
    public required IReadOnlyList<string> Artifacts { get; init; }

    /// <summary>
    /// Whether this run produced a single arrival time for an ion, which is what
    /// <see cref="FlightTime"/> reports and what a reader may quote.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Required, and it is a question rather than a mode.</b> False for a density, which has
    /// no ions and so no arrival; false for a sequenced run, which ends when its sequence ends
    /// rather than when anything arrives; false for a mixture, for both reasons at once. True
    /// only where one ion was flown to a detector.
    /// </para>
    /// <para>
    /// This exists because the printer kept asking the wrong question. It was written as
    /// "is this diffusive", then "is this diffusive or sequenced", each time by adding the mode
    /// that had just been caught printing <c>flight time NaN +/- NaN</c> - and a mixture would
    /// have been the fourth. A list of the modes known when it was written is not the question
    /// being asked, and it stops being equivalent the moment a mode is added. Required rather
    /// than defaulted so that a fifth kind of run fails to compile until somebody decides which
    /// it is, which is the same reason <c>TrajectoryOutcome.Completed</c> throws on an
    /// unrecognized outcome.
    /// </para>
    /// </remarks>
    public required bool HasFlightTime { get; init; }

    /// <summary>What the cloud did, when the model launches one.</summary>
    public EnsembleOutcome? Ensemble { get; init; }

    /// <summary>
    /// The arrivals and the final density of each kind of ion in a run that stepped them, for the figures
    /// read off them; null for any other run. Not in the document, which carries what they come to.
    /// </summary>
    internal IReadOnlyList<FiguresOfMerit.DiffusiveArrivals>? Densities { get; init; }

    /// <summary>
    /// What each kind of ion did in a packet whose ions push on each other, for the same; null for any other run.
    /// </summary>
    internal IReadOnlyList<CloudFlight>? Packet { get; init; }

    /// <summary>
    /// What was recorded at each plane the model declares under <c>record</c>, in the order
    /// it declares them; absent where it declares none. Every crossing is a row of
    /// <c>results/&lt;model&gt;.crossings.csv</c>.
    /// </summary>
    public IReadOnlyList<PlaneRecordJson>? Recorded { get; init; }

    /// <summary>
    /// What each species of a mixture flown as trajectories did, in the order declared; absent
    /// for every other run.
    /// </summary>
    /// <remarks>
    /// Beside <see cref="Mixture"/>, which is several densities stepped together. Here each
    /// species was flown alone, so each carries what a single-ion run carries and the run as a
    /// whole has no flight time of its own.
    /// </remarks>
    public IReadOnlyList<FlownSpeciesJson>? Flown { get; init; }
}

/// <summary>One species of a mixture flown as trajectories: what a single-ion run reports, by name.</summary>
public sealed record FlownSpeciesJson
{
    /// <summary>The species' name, as the model declares it.</summary>
    public required string Name { get; init; }

    /// <summary>Its mass-to-charge ratio, in daltons per elementary charge.</summary>
    public required double MassToChargeDa { get; init; }

    /// <summary>Its charge number, signed.</summary>
    public required int ChargeNumber { get; init; }

    /// <summary>
    /// How many real ions of it the model declares, or absent where it declares none. Used by
    /// the flight only where the species push on each other: its trajectories then carry the
    /// charge of this many ions between them.
    /// </summary>
    public double? Population { get; init; }

    /// <summary>
    /// Where this species starts, in millimeters, where it declares a source of its own;
    /// absent where it starts from the model's.
    /// </summary>
    public IReadOnlyList<double>? SourcePositionMm { get; init; }

    /// <summary>The flight time of its one nominal ion, with its convergence evidence.</summary>
    public required MeasuredJson FlightTime { get; init; }

    /// <summary>How that flight ended.</summary>
    public required string Outcome { get; init; }

    /// <summary>Whether the engine finished this species' flights.</summary>
    public required bool Completed { get; init; }

    /// <summary>Where the nominal ion ended, in millimeters.</summary>
    public required IReadOnlyList<double> FinalPositionMm { get; init; }

    /// <summary>The nominal flight's largest relative energy drift, or not a number where none is measured.</summary>
    public required double MaximumRelativeEnergyDrift { get; init; }

    /// <summary>The gas regime for this species, where the model declares a gas.</summary>
    public RegimeJson? Regime { get; init; }

    /// <summary>Steps the nominal flight accepted.</summary>
    public required int AcceptedSteps { get; init; }

    /// <summary>Distance the nominal flight advanced analytically, in meters.</summary>
    public required double AnalyticDriftDistanceM { get; init; }

    /// <summary>What this species' cloud did, where the model launches one.</summary>
    public EnsembleOutcome? Ensemble { get; init; }

    /// <summary>What was recorded of this species at the model's planes, where it declares any.</summary>
    public IReadOnlyList<PlaneRecordJson>? Recorded { get; init; }
}

/// <summary>
/// Validates a model, and runs one.
/// </summary>
/// <remarks>
/// <para>
/// AGT-2: "Every capability reachable from the window is reachable from the CLI
/// and from MCP, through the same command objects." These are those objects. The
/// CLI is a thin argument parser over them; the MCP server and the shell will be
/// too. Nothing here reads the console or writes to it.
/// </para>
/// <para>
/// The result of a run is a <see cref="MeasuredJson"/>, never a bare flight time.
/// The integrator's own <c>TrajectoryResult</c> stops at the Einzel.Transport
/// boundary, and what crosses into a reportable result comes from
/// <see cref="FlightTimeStudy"/> with its convergence evidence attached.
/// </para>
/// </remarks>
public static class RunCommand
{
    /// <summary>Flies the declared cloud and reports what it did.</summary>
    private static (EnsembleOutcome Outcome, bool Finished) Ensemble(
        CompiledModel model,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        PlaneRecord? record,
        CloudFlight? inPacket = null)
    {
        // One species of a packet of several has already been flown, with the others.
        var flight = inPacket ?? FiguresOfMerit.FlyCloud(model, record: record);

        // Null when fewer than two ions arrived: an arrival peak needs two points to
        // have a width. The flight is still a result, and this used to return null
        // outright - so a packet that lost everything reported no ensemble at all,
        // and its itemized losses went with it. That is backwards. ACC-5's whole
        // subject is transmission by named surface, and the reading most worth
        // having is the one where the transmission is zero.
        var peak = flight.Peak;

        var launched = model.Cloud.Ions;
        var arrived = flight.Arrived.Count;

        var transmission = ArrivalTimePeak.Fraction(arrived, launched);

        // Three ions to place two second moments and their covariance. Below that
        // the area is not underdetermined so much as meaningless, and reporting a
        // zero would read as a perfectly collimated beam.
        var packet = flight.AtPlane.Count >= 3
            ? Emittance.FromPacket(flight.AtPlane)
            : ((Emittance Wider, Emittance Narrower)?)null;

        double? turnAround = model.Cloud.Recorded is null
            ? FiguresOfMerit.Evaluator("turnAroundTime")(model) ?? 0.0
            : null;

        var (charge, limit) = PacketCharge(model, flight);

        IReadOnlyList<ValidityWarning> warnings = [.. fieldWarnings, .. PacketWarnings(model, flight, amongOthers: inPacket is not null)];

        var held = flight.Remaining.Count;

        var confined = ArrivalTimePeak.Fraction(held, launched);

        return (new EnsembleOutcome
        {
            Launched = launched,
            Arrived = arrived,
            // The same warnings as the transmission beside it (GRD-2): a trap's confinement is
            // the cloud figure most likely to be read alone, so it must say what its interval
            // leaves out as the others do, and a member the integrator gave up on is not held,
            // so an unfinished cloud lowers this fraction for a numerical reason.
            Confined = MeasuredJson.From(Carry(confined, warnings), "1"),
            Collisions = flight.Collisions,
            ScatteredIons = flight.ScatteredIons,

            // Counted, not read off the peak, so a transmission of zero is a
            // measurement rather than a missing peak.
            Transmission = MeasuredJson.From(
                Carry(transmission, warnings), "1"),

            Losses = flight.Losses,
            ArrivedAt = flight.ArrivedAt.Count > 0 ? flight.ArrivedAt : null,
            CollectorOf = CollectorOf(model, flight.ArrivedAt),
            Events = [.. flight.Events.Select(e => new IonEventJson(e.Ion, e.Outcome, e.Surface, e.TimeSeconds * 1e6, e.Position.X * 1e3, e.Position.Y * 1e3, e.Position.Z * 1e3))],

            // Absent rather than zero where there is no peak to measure. Zero is a
            // real width and a reader cannot tell the two apart if both print as
            // zero, which is the policy the rest of this surface already follows.
            CentralWidthNs = peak is null ? null : peak.CentralWidthSeconds(0.5) * 1e9,
            GaussianFwhmNs = peak is null ? null : peak.GaussianEquivalentFwhmSeconds * 1e9,
            Skewness = peak?.Skewness,
            TurnAroundFwhmNs = turnAround * 1e9,
            ResolvingPower = peak is null
                ? null
                : MeasuredJson.From(Carry(peak.ResolvingPower(), warnings), "1"),
            // The estimate is of a packet's own charge, and one species is not the packet.
            Population = inPacket is null ? charge.Population : model.Cloud.Population ?? launched,
            SpaceChargeTimingFraction = inPacket is null ? charge.TimingFraction : null,
            SpaceChargePopulationLimit = inPacket is null ? limit : null,

            // A micrometer is a millimeter-milliradian, since a radian is
            // dimensionless. The engine carries meters and the report carries the
            // unit the field is quoted in.
            EmittanceMmMrad = packet?.Wider.MillimeterMilliradian,
            EmittanceMinorMmMrad = packet?.Narrower.MillimeterMilliradian,
            NormalizedEmittanceMmMrad = packet?.Wider.NormalizedM * 1e6,
            PacketRadiusMm = packet?.Wider.RmsSizeM * 1e3,

            // A packet with no area has no ellipse and so no orientation. Left
            // null rather than passed through, because the alternative is a
            // not-a-number in a document format that cannot represent one.
            PacketTwissAlpha = packet is { Wider.GeometricM: > 0.0 } p ? p.Wider.TwissAlpha : null,
        }, flight.Finished);
    }

    /// <summary>
    /// The potential the arriving packet flew at, in volts, from its kinetic energy.
    /// </summary>
    /// <remarks>
    /// Zero when nothing arrived, which leaves the space-charge fractions
    /// unreported rather than divided by zero.
    /// </remarks>
    private static double MeanArrivalPotential(IReadOnlyList<PhaseState> arrived, IonSpecies species)
    {
        if (arrived.Count == 0)
        {
            return 0.0;
        }

        var sum = 0.0;

        foreach (var state in arrived)
        {
            sum += state.Velocity.LengthSquared;
        }

        // Mean kinetic energy over charge, which is the potential an equivalent
        // beam source would have declared.
        return 0.5 * species.MassSi * (sum / arrived.Count) / Math.Abs(species.ChargeSi);
    }

    /// <summary>The flight-time budget ACC-1 sets, as a fraction.</summary>
    private const double AccuracyBudget = 1e-6;

    /// <summary>
    /// Says so when the packet is dense enough that ignoring its own charge
    /// changes the answer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The engine flies every ion through a field that does not know about the
    /// others. For a sparse beam that is exactly right; for a dense packet it is
    /// wrong, and wrong invisibly - the answer looks the same. Spec section 7 asks
    /// for the governing dimensionless number to be computed and a
    /// non-suppressible warning raised when the model is outside its validity,
    /// and this is that.
    /// </para>
    /// <para>
    /// Two tiers, because they mean different things. Past the accuracy budget the
    /// flight time is wrong by more than it claims to be right by, which is a
    /// validity violation. Past a tenth of it the number still stands but the
    /// headroom is nearly gone, and someone about to raise the ion count should
    /// hear that before they do rather than after.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Reports the grid's cell against the mean spacing between macroparticles, and
    /// warns where that ratio puts the answer outside the band it was measured in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// REG-2's rule, applied to a different quantity: reported whether or not it
    /// crosses a threshold, because a reader who sees the ratio knows the run was
    /// checked and one who sees nothing cannot tell that from its not having been.
    /// </para>
    /// <para>
    /// <b>The accuracy here has an optimum rather than a floor</b>, which is the part
    /// that needs saying out loud. Against the direct sum taken to its own point
    /// limit: 3.68 cells per spacing gives -15.1%, 1.84 gives -4.2%, 0.92 gives
    /// +0.08%, 0.46 gives +4.4%. So the intuitive move - raise the node count for a
    /// better answer - makes it worse past the match, and does so silently. Confirmed
    /// as a sampling artifact rather than a resolution one by holding the cell fixed
    /// and raising the macroparticle count: at 128 nodes the error falls 4.42% to
    /// 1.55% to 0.93% as macroparticles per cell go 0.012 to 0.049 to 0.195.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<ValidityWarning> GridResolutionWarnings(
        CompiledSpaceChargeGrid? grid, int macroparticles)
    {
        if (grid is null || macroparticles < 2)
        {
            return [];
        }

        var matched = 2.0 * grid.Padding * Math.Cbrt(macroparticles);
        var ratio = matched / grid.Nodes;

        var matchedNodes = (int)Math.Pow(2.0, Math.Max(3.0, Math.Ceiling(Math.Log2(matched))));

        // NEVER PAST WHAT A SOLVE CAN HOLD. The matched count can be past it - padding 4 and
        // 40,000 trajectories match at 512 - and validation refuses a grid over 256 across, so
        // advice naming the matched count walked straight into a refusal. What cannot come
        // from nodes has to come from the other two numbers in the ratio.
        var advice = Math.Min(matchedNodes, Core.Numerics.VolumeMesh.MostNodesAcrossACube);
        var unreachable = advice < matchedNodes
            ? $" - the most a volume solve can hold, where matching the packet would need "
                + $"{matchedNodes}, so the rest has to come from fewer trajectories or a smaller padding"
            : string.Empty;

        var band = ratio is >= 0.7 and <= 2.0
            ? "which is the band this method was measured in"
            : ratio < 0.7
                ? $"which is finer than the packet has structure. Below about 0.7 the cells hold "
                    + "less than one macroparticle each, so the deposit resolves lumps rather than "
                    + $"a density and the mutual force comes out too strong. Try {advice} nodes, or "
                    + "raise \"ions\""
                : $"which over-smooths the packet: the gathered force is too weak and the packet "
                    + $"comes out narrow. Try {advice} nodes{unreachable}";

        return
        [
            new ValidityWarning(
                "spacecharge.grid-resolution",
                $"the grid's cell is {ratio:F2} of the mean spacing between macroparticles, {band}. "
                + "Accuracy here has an optimum at about one rather than improving with refinement, "
                + "so this number is reported whether or not it is a problem",
                ratio is >= 0.7 and <= 2.0
                    ? WarningSeverity.Provenance
                    : WarningSeverity.ValidityViolation),
        ];
    }

    /// <summary>
    /// The direct sum softens the force between two macroparticles closer than the mean
    /// spacing, and the mean spacing is set by the packet's RMS radius - so a packet that is
    /// long in one direction and thin in the others is softened at a scale larger than its
    /// thin dimension, and the mutual force across that dimension is nearly switched off.
    /// </summary>
    /// <remarks>
    /// Found on a linear ion trap's cloud: 40 macroparticles standing for 4,000 ions along
    /// 10 mm of axis and 0.05 mm across it. The RMS radius is 5.8 mm, the softening 1.7 mm,
    /// thirty-four times the transverse size, and the space-charge scan came back identical
    /// to the one without space charge, to the last digit. Nothing reported it. REG-2's rule
    /// - a resolution limit is reported whether or not it is crossed - applied to the third
    /// such limit in this engine, after the coarsening guard and the particle-in-cell cell.
    /// </remarks>
    /// <summary>
    /// A pushed packet in a gas: each macroparticle collides as one ion and carries
    /// the momentum of many, so the packet relaxes to the ion's velocity distribution
    /// sampled at the macroparticle count. Reported whether or not it matters (REG-2),
    /// because a cooled, space-charge-limited cloud is exactly what such a run is for
    /// and its fluctuations are those of the smaller sample.
    /// </summary>
    /// <summary>
    /// A half-space's ramp does not stop at the depth the document declares it to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `halfSpaceUniform` takes a cap potential and a turning depth, uses them to compute a
    /// gradient, and then extends that gradient for ever - so an ion with more axial energy
    /// than the cap turns round *behind* the plate the document describes, in a region the
    /// model does not claim to represent. The arithmetic is right for a ramp that never
    /// ends, the flight time matches its own closed form, and nothing looks wrong.
    /// </para>
    /// <para>
    /// An agent tuning the shipped reflectron was told to search 3600-3900 V against a
    /// 4000 V beam. Every point in that window turns past the back plate - 5.6 mm past it at
    /// 3600 V - and it took the agent a deliberate investigation to notice, because the
    /// numbers are self-consistent. This is the one thing the model could have said.
    /// </para>
    /// </remarks>
    /// <summary>What this run's numbers rest on, where that is not the author's own choice.</summary>
    /// <param name="model">The compiled model, for its parameter surface.</param>
    /// <returns>One warning naming the guessed parameters, one naming the fitted, or none.</returns>
    /// <remarks>
    /// <para>
    /// REG-2's rule applied to provenance: reported whether or not anything is wrong with it,
    /// because a reader who sees which numbers are guesses knows the run was checked, and one
    /// who sees nothing cannot tell that from its not having been checked.
    /// </para>
    /// <para>
    /// <see cref="WarningSeverity.Provenance"/> rather than a validity violation, and the
    /// severity's name is the argument: a guessed dimension does not make a result invalid,
    /// it makes it a result about a geometry somebody assumed. Published and drawn parameters
    /// are deliberately silent - a run resting on cited values is the ordinary case, and a
    /// line on every model is noise rather than information.
    /// </para>
    /// </remarks>
    private static List<ValidityWarning> ProvenanceWarnings(CompiledModel model)
    {
        var warnings = new List<ValidityWarning>();

        foreach (var (provenance, code, what) in new[]
        {
            (ParameterProvenance.Guess, "parameters.guessed",
                "are guesses: the result is about a geometry somebody assumed, and moves if a "
                + "better value turns up"),
            (ParameterProvenance.Fitted, "parameters.fitted",
                "were fitted rather than declared, so the model agrees with whatever they were "
                + "fitted against by construction and that agreement is not evidence"),
        })
        {
            var named = model.Parameters.Parameters.Values
                .Where(p => p.Provenance == provenance)
                .Select(p => p.Name)
                .Order(StringComparer.Ordinal)
                .ToList();

            if (named.Count == 0)
            {
                continue;
            }

            warnings.Add(new ValidityWarning(
                code,
                $"{named.Count} of {model.Parameters.Parameters.Count} declared parameters "
                + $"{what}: {string.Join(", ", named)}",
                WarningSeverity.Provenance));
        }

        if (model.Cloud.Recorded is { } recorded)
        {
            var (inMetal, first) = model.RecordedInMetal();

            if (inMetal > 0)
            {
                warnings.Add(new ValidityWarning(
                    "source.recorded-in-conductor",
                    $"{inMetal} of the {recorded.Count} recorded ions start inside an electrode, the first in "
                    + $"'{first}', and are lost there before they move. That is a beam wider than its opening, or "
                    + "a recording put in the wrong place",
                    WarningSeverity.Qualified));
            }

            if (model.ConductorAt(model.SourcePosition) is { } around)
            {
                warnings.Add(new ValidityWarning(
                    "source.recorded-mean-in-conductor",
                    $"the recorded ions' mean position is inside '{around}', where none of them need be, so the "
                    + "single ion started there does not fly and its flight time is not the packet's; the "
                    + "ensemble is",
                    WarningSeverity.Qualified));
            }

            warnings.Add(new ValidityWarning(
                "source.recorded",
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"the {recorded.Count} ions start as they were recorded at '{recorded.Plane}' in "
                    + $"{Path.GetFileName(recorded.File)}, whose {recorded.ZeroSeconds * 1e6:G9} us is this run's zero. "
                    + $"Whatever lies between that plane and where they start here is not modeled. The single ion's "
                    + $"flight time is of an ion with the packet's mean position and velocity, started at zero"),
                WarningSeverity.Provenance));
        }

        return warnings;
    }

    /// <summary>
    /// Whether any ion this run launches turns round behind the plate a half-space declares.
    /// </summary>
    /// <param name="model">The compiled model, for its fields and its launch energy.</param>
    /// <returns>One warning per half-space the beam overshoots, and none otherwise.</returns>
    /// <remarks>
    /// <para>
    /// A <c>halfSpaceUniform</c> field is a ramp with no far side: the cap potential is what
    /// the model says the plate holds at the declared turning depth, and the arithmetic
    /// continues past it. An ion carrying more energy along the normal than the cap therefore
    /// turns round <em>behind</em> the plate, self-consistently, in a region the document does
    /// not describe - and the run reports a flight time to full precision either way.
    /// </para>
    /// <para>
    /// Found by an agent that lowered a cap below the beam energy while exploring a
    /// reflectron's focus. Every number stayed plausible; the ion was turning 5.6 mm inside
    /// the metal. This is the ACC-4 counterpart of the region-boundary warning, and
    /// <see cref="WarningSeverity.Qualified"/> rather than a violation because the model is
    /// arithmetically what its author wrote - what is wrong is the reading of it.
    /// </para>
    /// <para>
    /// A cloud is measured at three sigma of its declared energy spread rather than at
    /// nominal, because the tail is the population that overshoots first and a warning that
    /// waits for the center of the distribution to cross would stay silent through the whole
    /// range where the effect is a selective loss rather than a total one.
    /// </para>
    /// </remarks>
    private static List<ValidityWarning> HalfSpaceDepthWarnings(CompiledModel model)
    {
        var warnings = new List<ValidityWarning>();

        // Three sigma of the declared supply ripple, since the tail is what crosses first.
        // Zero for everything that declares no energy spread, which is most models.
        var tail = 3.0 * model.Cloud.EnergyFractionSpread;
        var fastest = (1.0 + model.EnergyFraction) * (1.0 + tail);

        foreach (var element in model.Fields)
        {
            if (element.Kind != CompiledFieldKind.HalfSpaceUniform
                || !(element.TurningDepthSi > 0.0)
                || !(element.PotentialGradientSi > 0.0))
            {
                continue;
            }

            // The energy the ion carries into the region, along the normal. A launch at an
            // angle carries less - v_n = v cos(theta), so the energy goes as cos squared -
            // and that is what decides how deep it goes rather than the beam energy itself.
            var along = Math.Abs(Core.Geometry.Vec3.Dot(
                model.SourceDirection.Normalized(), element.InwardNormal));
            var axialVolts = Math.Abs(model.AccelerationPotentialSi) * fastest * along * along;
            var capVolts = element.PotentialGradientSi * element.TurningDepthSi;
            var reached = axialVolts / element.PotentialGradientSi;

            // A MODEL PLACED DELIBERATELY AT THE BOUNDARY MUST NOT TRIP ON ROUND-OFF. The
            // scaffolded reflectron sets the cap equal to the acceleration potential and
            // says so in its own description - the ion turns exactly at the declared depth -
            // and the gradient is a division the model format performs, so cap over depth
            // times depth is the same number only to within an ulp or two. Requiring the
            // overshoot to clear a millionth of the depth (50 nm on a 50 mm mirror) makes
            // the test independent of which way that rounding fell, and nothing physical is
            // lost: an ion turning 50 nm past a plate is not the finding this exists to
            // report.
            if (reached - element.TurningDepthSi <= 1.0e-6 * element.TurningDepthSi)
            {
                continue;
            }

            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            var which = tail > 0.0 ? "the fastest ion this run launches turns" : "this ion turns";
            var past = string.Create(invariant, $"{(reached - element.TurningDepthSi) * 1e3:F2}");
            var declared = string.Create(invariant, $"{element.TurningDepthSi * 1e3:F2}");
            var carried = string.Create(invariant, $"{axialVolts:F1}");
            var cap = string.Create(invariant, $"{capVolts:F1}");
            var basis = tail > 0.0
                ? string.Create(invariant, $" at three sigma of the declared energy spread")
                : string.Empty;

            warnings.Add(new ValidityWarning(
                "field.beyond-declared-depth",
                $"{which} {past} mm beyond the {declared} mm turning depth the half-space "
                + $"declares, because it carries {carried} V along the normal{basis} against a "
                + $"cap of {cap} V. The ramp is extrapolated past the plate rather than stopped "
                + "at it, so the arithmetic is self-consistent and describes a region the model "
                + "does not claim. Raise the cap potential, lower the beam energy, or bound the "
                + "element with a region",
                WarningSeverity.Qualified));
        }

        return warnings;
    }

    private static IReadOnlyList<ValidityWarning> MacroparticleCollisionWarnings(CompiledModel model, double weight)
    {
        if (!model.Gas.IsPresent)
        {
            return [];
        }

        return
        [
            new ValidityWarning(
                "spacecharge.macroparticle-collisions",
                $"the packet collides with the gas: each of {model.Cloud.Ions} macroparticles scatters as one "
                + $"ion and carries the charge and mass of {weight:F1}, so the drag and diffusion are the ion's "
                + $"and the collisional fluctuations are those of {model.Cloud.Ions} samples rather than "
                + $"{model.Cloud.Population ?? model.Cloud.Ions}. The step is cut to land on every collision in the "
                + "packet, so a dense gas costs steps in proportion to the packet's total collision rate",
                WarningSeverity.Provenance),
        ];
    }

    private static IReadOnlyList<ValidityWarning> SofteningWarnings(CompiledSpaceChargeGrid? grid, CompiledModel model)
    {
        if (grid is not null || model.Cloud.Ions < 2)
        {
            return [];
        }

        var transverse = model.Cloud.TransverseSpreadM;
        var longitudinal = model.Cloud.LongitudinalSpreadM;
        var extents = new[] { transverse, longitudinal }.Where(v => v > 0.0).ToArray();
        if (extents.Length == 0)
        {
            return [];
        }

        // The same rule the flight uses, from the declared spreads rather than the drawn
        // packet, so the warning and the run cannot disagree about which softening applied.
        var softening = Transport.Interaction.CoulombInteraction.SpacingSoftening(
            transverse, transverse, longitudinal, model.Cloud.Ions);
        var rms = Math.Sqrt((2.0 * transverse * transverse) + (longitudinal * longitudinal));
        var smallest = extents.Min();
        var ratio = softening / smallest;
        var needed = (int)Math.Ceiling(model.Cloud.Ions * Math.Pow(ratio, 3));

        return
        [
            .. ClumpWarnings(
                model.Cloud.Ions,
                [(((double)(model.Cloud.Population ?? model.Cloud.Ions)) / model.Cloud.Ions, model.ChargeSi, ThermalTemperatureK(model))],
                softening),
            new ValidityWarning(
                "spacecharge.softening",
                $"the mutual force is softened below {softening * 1e3:F3} mm, the mean spacing of "
                + $"{model.Cloud.Ions} macroparticles in a packet of RMS radius {rms * 1e3:F2} mm and extents "
                + $"{transverse * 1e3:F3} by {transverse * 1e3:F3} by {longitudinal * 1e3:F3} mm, against a "
                + $"smallest declared extent of {smallest * 1e3:F3} mm"
                + (ratio > 1.0
                    ? $". The softening exceeds the packet's thin dimension {ratio:F1}-fold, so the force across it is "
                      + $"suppressed and the packet's own charge is largely not being felt; about {needed} macroparticles "
                      + "would bring the spacing below that dimension, or a grid method resolves it at the cell"
                    : ", inside it, so the force between neighbors is Coulombic at the scale the packet has"),
                ratio > 1.0 ? WarningSeverity.ValidityViolation : WarningSeverity.Provenance),
        ];
    }

    /// <summary>The temperature the packet's own motion is compared with: the gas's, or as launched.</summary>
    internal static double ThermalTemperatureK(CompiledModel model) =>
        model.Gas.IsPresent ? model.Gas.TemperatureK : model.Cloud.TemperatureK;

    /// <summary>
    /// Whether the trajectories stand for so many ions each that two of them scatter off one
    /// another harder than anything in the packet they stand for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A trajectory carries the charge and the mass of the ions it stands for, W of them. It is
    /// given one ion's thermal speed, so its kinetic energy is W times kT, and two of them the
    /// softening length apart have W squared times the energy of two ions there: W times the
    /// ratio the ions themselves have. Below one the push is the smooth field of the cloud;
    /// above it a few heavy charges are knocking each other about, which spreads a trapped cloud
    /// and moves its peaks however carefully the run is otherwise done.
    /// </para>
    /// <para>
    /// The softening is the cube root of a volume over the count, so the ratio falls as the
    /// two-thirds power of the number of trajectories.
    /// </para>
    /// <para>
    /// Asked of every kind of ion in the packet, each at its own temperature, and said of the
    /// worst: one that stands for a single ion scatters as that ion does whatever its charge, and
    /// must not answer for one that stands for thousands. A packet launched with no thermal motion
    /// in no gas has nothing to compare the pair's energy with, and says that instead.
    /// </para>
    /// </remarks>
    /// <param name="trajectories">How many trajectories the packet has.</param>
    /// <param name="kinds">Each kind of ion: how many a trajectory stands for, the charge of one in coulombs, and the temperature in kelvin.</param>
    /// <param name="softening">The softening length, in meters.</param>
    internal static IEnumerable<ValidityWarning> ClumpWarnings(
        int trajectories, IEnumerable<(double IonsEach, double ChargeSi, double TemperatureK)> kinds, double softening)
    {
        var several = kinds.Where(kind => kind.IonsEach > 1.0).ToList();

        if (!(softening > 0.0) || several.Count == 0)
        {
            yield break;
        }

        var (ratio, ionsEach, temperatureK) = several
            .Where(kind => kind.TemperatureK > 0.0)
            .Select(kind => (
                Ratio: kind.IonsEach * kind.ChargeSi * kind.ChargeSi * Transport.Interaction.CoulombInteraction.CoulombConstantSi
                    / (softening * Transport.IonCloud.BoltzmannSi * kind.TemperatureK),
                kind.IonsEach,
                kind.TemperatureK))
            .DefaultIfEmpty()
            .MaxBy(kind => kind.Ratio);

        if (!(ratio > 1.0) || !double.IsFinite(ratio))
        {
            var cold = several.Where(kind => !(kind.TemperatureK > 0.0)).Select(kind => kind.IonsEach).DefaultIfEmpty().Max();

            if (cold > 1.0)
            {
                yield return new ValidityWarning(
                    "spacecharge.clumps-unjudged",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"each trajectory carries the charge of {cold:G4} ions, and whether they scatter off one another as those ions would not was not judged: that is measured against their thermal motion, and this packet was launched with none, in no gas. Give the cloud its temperature, or run it again with more trajectories and see that the answer stays"),
                    WarningSeverity.Provenance);
            }

            yield break;
        }

        yield return new ValidityWarning(
            "spacecharge.clumps",
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"each trajectory carries the charge of {ionsEach:G4} ions, and two of them {softening * 1e3:G3} mm apart, as near as the push is not softened, have {ratio:G3} times their thermal energy at {temperatureK:F0} K between them. They knock each other about as the ions they stand for do not, which spreads a trapped cloud and moves its peaks; about {Math.Ceiling(trajectories * Math.Pow(ratio, 1.5)):G3} trajectories in place of {trajectories} would bring that to one"),
            WarningSeverity.Qualified);
    }

    /// <summary>A potential in millivolts, with figures left in it however small it is.</summary>
    internal static string Millivolts(double volts) =>
        (1e3 * volts).ToString(Math.Abs(1e3 * volts) >= 1.0 ? "F1" : "G2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What a run of several species that push on each other says about how it was done.</summary>
    /// <remarks>
    /// The packet is one, so this is said of it once: the sum, what each species' trajectories
    /// stand for, and the softening against the thinnest direction any of their clouds has.
    /// </remarks>
    private static List<ValidityWarning> PacketOfSpeciesWarnings(CompiledModel model, double softening)
    {
        var parts = Enumerable.Range(0, model.Species.Count).Select(i => FiguresOfMerit.InPacket(model, i)).ToList();
        var trajectories = parts.Sum(part => part.Cloud.Ions);

        var standing = string.Join(", ", parts.Select((part, i) => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{part.Cloud.Ions} of '{model.Species[i].Name}' for {model.Species[i].IonsFor(part.Cloud.Ions):G6} ions")));

        var redrawn = Enumerable.Range(0, model.Species.Count)
            .Where(i => FiguresOfMerit.IsRedrawn(model, i))
            .Select(i => $"'{model.Species[i].Name}'")
            .ToList();

        var extents = parts
            .SelectMany(part => new[] { part.Cloud.TransverseSpreadM, part.Cloud.LongitudinalSpreadM })
            .Where(extent => extent > 0.0)
            .ToArray();

        var smallest = extents.Length > 0 ? extents.Min() : 0.0;
        var ratio = smallest > 0.0 ? softening / smallest : 0.0;

        var warnings = new List<ValidityWarning>
        {
            new(
                "mixture.flown-together",
                $"the {model.Species.Count} species were flown as one packet whose ions push on each other, by "
                + $"direct summation over every pair: {standing}. Each trajectory carries the charge and the mass "
                + "of the ions it stands for, and the force between two of them closer than the mean spacing is "
                + "softened rather than Coulombic. Each species' flight time is of one ion flown alone, with no "
                + "push on it; its ensemble is its part of the packet"
                + (redrawn.Count > 0
                    ? $". {string.Join(", ", redrawn)} would have started on top of an earlier species, from the same "
                      + "seed, and was launched from another: its starting places are not those of a run with no space charge"
                    : string.Empty),
                WarningSeverity.Provenance),
            new(
                "spacecharge.softening",
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"the mutual force is softened below {softening * 1e3:F3} mm, the mean spacing of the {trajectories} macroparticles as they were launched, inside whichever of their clouds is closest packed")
                + (smallest > 0.0
                    ? string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $", against a smallest declared extent of {smallest * 1e3:F3} mm")
                    : string.Empty)
                + (ratio > 1.0
                    ? string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $". The softening exceeds the packet's thin dimension {ratio:F1}-fold, so the force across it is suppressed and the packet's own charge is largely not being felt; about {Math.Pow(ratio, 3):F1} times as many would bring the spacing below that dimension")
                    : string.Empty),
                ratio > 1.0 ? WarningSeverity.ValidityViolation : WarningSeverity.Provenance),
        };

        warnings.AddRange(ClumpWarnings(
            trajectories,
            parts.Select((part, i) => (model.Species[i].IonsFor(part.Cloud.Ions) / part.Cloud.Ions, part.ChargeSi, ThermalTemperatureK(part))),
            softening));

        if (model.Gas.IsPresent)
        {
            warnings.Add(new ValidityWarning(
                "spacecharge.macroparticle-collisions",
                $"the packet collides with the gas: each of its {trajectories} macroparticles scatters as one ion of its "
                + "species, so the drag and diffusion are the ion's and the collisional fluctuations are those of "
                + $"{trajectories} samples rather than of every ion they stand for",
                WarningSeverity.Provenance));
        }

        return warnings;
    }

    /// <summary>What a flown packet's own charge does to it by the screening estimate, and the population that would be within budget.</summary>
    private static (SpaceChargeEstimate Charge, double Limit) PacketCharge(CompiledModel model, CloudFlight flight)
    {
        var species = IonSpecies.FromModel(model);

        // The acceleration potential is a declaration of the flight energy, and for
        // a beam it is the right scale. A pulsed extraction trap declares none -
        // its packet starts at rest and the instrument does the accelerating - so
        // the scale has to be measured instead, from the energy the ions actually
        // arrived with. Measured only when nothing was declared, so no existing
        // result moves and the estimate stays independent of transmission losses
        // wherever a source states its own energy.
        var flightPotential = model.AccelerationPotentialSi != 0.0
            ? model.AccelerationPotentialSi
            : MeanArrivalPotential(flight.AtPlane, species);

        // The flight time matters to the estimate, because the dominant mechanism
        // is the packet expanding under its own charge and that goes on for as long
        // as the flight does. The peak's own position is the packet's flight time;
        // a packet that never arrived has none, and the estimate falls back to its
        // asymptotic bound and says so.
        var flightTime = flight.Peak is { Arrived: > 0 } peak ? peak.MeanSeconds : 0.0;

        var charge = SpaceCharge.Estimate(model.Cloud, species, flightPotential, flightTime);

        var limit = charge.EffectiveRadiusM > 0.0 && flightPotential != 0.0
            ? SpaceCharge.PopulationLimit(
                Quantity.Si(charge.EffectiveRadiusM, Quantity.From(1.0, "m").Dimension),
                species,
                flightPotential,
                AccuracyBudget,
                flightTime)
            : 0.0;

        return (charge, limit);
    }

    /// <summary>What qualifies every figure read off a packet: what its detector and its integrator say, and what its own charge would do.</summary>
    /// <param name="model">The validated model, of one species.</param>
    /// <param name="flight">Its packet, flown.</param>
    /// <param name="amongOthers">Whether it was flown among other species, which say how they were modeled once for all of them.</param>
    /// <returns>The warnings.</returns>
    internal static IReadOnlyList<ValidityWarning> PacketWarnings(CompiledModel model, CloudFlight flight, bool amongOthers)
    {
        var (charge, limit) = PacketCharge(model, flight);

        return
        [
            // Said on the figures the arrivals feed, since those are what the ions that
            // left the instrument were counted into.
            .. flight.DetectorWarnings,
            // The flight's own account of itself: an integrator that gave up on members
            // of the cloud says so on every number read off what was left.
            .. flight.Warnings,
            // A packet of several species says how it was modeled for all of them at once.
            .. amongOthers
                ? []
                : SpaceChargeWarnings(charge, limit, model, (double)charge.Population / Math.Max(1, model.Cloud.Ions)),
        ];
    }

    /// <summary>What the arrival of one ion through a gas is not.</summary>
    internal static ValidityWarning OneHistory { get; } = new(
        "collisions.single-ion-interval",
        "this is one ion's flight, and so one collisional history. The interval on when "
        + "or where it arrives is the integrator's own convergence and not the spread a "
        + "packet would have: refining the tolerance does not average over the collisions, it "
        + "reruns the same draws against a slightly different trajectory. Declare an "
        + "ion cloud for a number whose interval means what it looks like",
        WarningSeverity.Qualified);

    private static IReadOnlyList<ValidityWarning> SpaceChargeWarnings(
        SpaceChargeEstimate charge, double limit, CompiledModel model, double weight)
    {
        if (model.ModelsSpaceCharge)
        {
            // The estimate exists to say "this matters and the engine is not doing
            // it". Here the engine is doing it, so repeating the warning would be
            // false - and staying silent would leave a reader unable to tell a run
            // that modeled the mutual force from one that found it negligible.
            //
            // What replaces it is provenance: the method used, and the fact that
            // the trajectories are macroparticles rather than ions wherever the
            // population exceeds them. A reader who does not know that is reading a
            // sampled packet as a real one.
            //
            // The two methods approximate different things and each says which,
            // because "space charge was modeled" is not enough to read a number by:
            // the direct sum softens at short range, and the grid method smooths at
            // the cell and stands the packet in a grounded box.
            var grid = model.SpaceChargeGrid;

            var method = grid is null
                ? "by direct summation over every pair"
                : $"on a grid of {grid.Nodes} nodes across a box {grid.Padding:F1} RMS radii wide, "
                    + $"re-solved when the packet's RMS radius moves {grid.RefreshTolerance:P0}";

            var approximation = grid is null
                ? "the force between two of them closer together than the mean macroparticle "
                    + "spacing is softened rather than Coulombic"
                : "the mutual force is smoothed at the scale of one cell, and the packet is solved "
                    + "in a grounded box centered on itself rather than in free space";

            return
            [
                new ValidityWarning(
                    "spacecharge.modeled",
                    $"the ions in this packet push on each other, {method}. "
                    + $"The screening estimate for the same packet is "
                    + $"{charge.TimingFraction / 1e-6:F2} ppm and is reported alongside as a cross-check, "
                    + $"not as the answer. Each trajectory carries the charge and the mass of "
                    + $"{weight:F1} real ions, and {approximation}",
                    WarningSeverity.Provenance),

                .. GridResolutionWarnings(grid, model.Cloud.Ions),
                .. SofteningWarnings(grid, model),
                .. MacroparticleCollisionWarnings(model, weight),
            ];
        }

        if (charge.IsPointLike)
        {
            return
            [
                new ValidityWarning(
                    "spacecharge.point-packet",
                    $"{charge.Population} ions are declared at a single point: the cloud has no spatial "
                    + "extent, so its self-field is unbounded and no estimate of space charge is possible. "
                    + "Give the cloud a transverse or longitudinal spread, or set a population of 1",
                    WarningSeverity.ValidityViolation),
            ];
        }

        if (charge.TimingFraction is not > 0.0)
        {
            return [];
        }

        if (charge.TimingFraction > AccuracyBudget)
        {
            return
            [
                new ValidityWarning(
                    "spacecharge.ignored",
                    $"a packet of {charge.Population} ions in {charge.EffectiveRadiusM * 1e3:F3} mm carries "
                    + $"{Millivolts(charge.PotentialVolts)} mV across itself, which is a flight-time error of "
                    + $"{charge.TimingFraction / 1e-6:F1} ppm against the 1 ppm budget. The ions here do not "
                    + $"push on each other: this run does not model space charge. This packet holds about "
                    + $"{Population(limit)} within budget, and the estimate is an upper bound - a mirror at a "
                    + "first-order energy focus measurably suppresses it, because the push correlates position "
                    + "with energy in the sign the mirror corrects",
                    WarningSeverity.ValidityViolation),
            ];
        }

        if (charge.TimingFraction > 0.1 * AccuracyBudget)
        {
            return
            [
                new ValidityWarning(
                    "spacecharge.approaching",
                    $"a packet of {charge.Population} ions implies a flight-time error of "
                    + $"{charge.TimingFraction / 1e-6:F2} ppm from its own charge, which this run does not "
                    + $"model. Still inside the 1 ppm budget, but this packet reaches it at about "
                    + $"{Population(limit)}",
                    WarningSeverity.Qualified),
            ];
        }

        return [];
    }

    /// <summary>A population limit, rendered so a limit below one ion does not print as none.</summary>
    /// <remarks>
    /// The corrected estimate puts a dense half-millimeter packet's 1 ppm capacity
    /// in the single figures, and "holds about 0 ions" reads as a defect in the
    /// message rather than as the finding it is.
    /// </remarks>
    private static string Population(double limit) => limit switch
    {
        < 1.0 => $"{limit:F2} ions",
        < 10.0 => $"{limit:F1} ions",
        _ => $"{limit:N0} ions",
    };

    /// <summary>Runs a model in the diffusive mode and writes its result.</summary>
    /// <summary>A run whose phases are not all in one transport description (SEQ-1).</summary>
    /// <remarks>
    /// <para>
    /// A third case beside the two modes rather than a variation of either, for the same
    /// reason the diffusive fork exists: what comes out is not the same result with
    /// fields left empty. A sequenced run ends when its <em>sequence</em> ends, not when
    /// an ion arrives, so there is no single flight time to report - what it has instead
    /// is a per-phase account and, across the whole run, how many ions reached the
    /// detector.
    /// </para>
    /// <para>
    /// The conversions' warnings ride out on the result, which is GRD-2 doing its work at
    /// the seam that matters most here: a reader who takes a number from after a boundary
    /// without knowing the velocities were invented there has been misled by the
    /// platform.
    /// </para>
    /// </remarks>
    /// <summary>Whether a collected population is a transmitted packet or a numerical tail.</summary>
    /// <param name="collected">Real ions that reached the detector.</param>
    /// <param name="launched">Real ions the packet started with.</param>
    /// <returns>Whether there is an arrival time worth reporting.</returns>
    /// <remarks>
    /// <para>
    /// <b>A named function because the number it returns decides whether two numbers get
    /// published.</b> The guard was <c>collected &gt; 0.0</c>, and the shipped TIMS
    /// front-end sequence passed it with 7.74e-245 ions - reporting a mean arrival of
    /// 11,366 us and a spread of 4,024 us for a run whose whole packet was still in the
    /// tunnel. Two plausible numbers in microseconds, and nothing to tell a reader they
    /// describe nothing.
    /// </para>
    /// <para>
    /// <b>Scharfetter-Gummel's flux across a collecting face behind a barrier IS the
    /// Boltzmann factor of that barrier</b>, so a held packet emits values from its first
    /// step: 60 V against a thermal <c>kT/q</c> of 0.026 V is exp(-2300). This project has
    /// been caught by the same tail once already, when an elution onset read as the first
    /// non-empty bin came out during the hold; the answer there was a quantile and the
    /// answer here is a floor.
    /// </para>
    /// <para>
    /// <b>A fraction of the launched population rather than an absolute count</b>, because a
    /// model may launch few ions deliberately and a density is continuous - "less than one
    /// ion" is a real answer for a low transmission, while 1e-250 of one is not an answer at
    /// all. The bar sits enormously above the tail and enormously below anything a reader
    /// would call a transmission.
    /// </para>
    /// </remarks>
    public static bool Eluted(double collected, double launched)
        => collected >= 1e-6 * Math.Max(1.0, launched);

    /// <summary>One phase of a sequenced run, on the wire.</summary>
    /// <param name="phase">What the phase measured.</param>
    /// <returns>The same, in the shape a document carries.</returns>
    /// <remarks>
    /// One conversion, because a checkpoint written mid-run and the result written at the
    /// end have to describe a phase the same way - a reader comparing a killed run's
    /// checkpoint against a finished run's result is the whole point of the checkpoint,
    /// and two spellings of one record is how this project made `run` and `test` disagree
    /// about a flight time twice.
    /// </remarks>
    internal static SequencePhaseJson Phase(PhaseOutcome phase)
    {
        ArgumentNullException.ThrowIfNull(phase);

        return new SequencePhaseJson(
            phase.Name,
            phase.Mode,
            phase.EndsAtSeconds * 1e6,
            phase.Population,
            phase.Trajectories,
            phase.CentroidMm,
            phase.SpreadMm,
            phase.Converted,
            phase.Assemblies,
            phase.WellRebuilds,
            phase.SelfFieldSolves,
            phase.PeakSelfPotentialVolts,
            phase.Injected)
        {
            Species = phase.Species,
        };
    }

    /// <summary>What produced a run: the model, its inputs, the engine and the machine (GRD-7).</summary>
    /// <param name="validation">What the run was made from.</param>
    /// <param name="project">Where the result belongs, which paths are written relative to.</param>
    /// <param name="inputHashes">The files it read, as they were when it read them.</param>
    /// <param name="schemaVersion">
    /// From the read the run was made from, not a fresh one: see <c>Execute</c>. A valid outcome
    /// parsed the document, so it carries the version.
    /// </param>
    /// <param name="transportMode">How the ions were followed.</param>
    /// <param name="timestampUtc">When.</param>
    /// <returns>The manifest, with no artifact in it yet.</returns>
    private static RunManifest ManifestOf(
        ValidateOutcome validation,
        ProjectLayout project,
        IReadOnlyDictionary<string, string> inputHashes,
        string schemaVersion,
        string transportMode,
        DateTimeOffset timestampUtc) => new()
    {
        ModelHash = validation.ModelHash,
        InputHashes = RunInputs.Checked(inputHashes, project.Root),

        // Which model, as distinct from which content. Without it verify has to find
        // the model by searching for one that still hashes to the recorded value, and
        // editing the model that was actually run then makes its drift disappear -
        // the result re-attaches to whatever else still matches.
        ModelPath = RunManifest.Portable(
            Path.GetRelativePath(project.Root, validation.ModelPath)),
        SchemaVersion = schemaVersion,
        EngineVersion = EngineBuild.Version,
        SolverBehaviorVersion = EngineBuild.SolverBehaviorVersion,
        TransportMode = transportMode,
        ComputePath = ComputeLedger.Path,
        Machine = Environment.MachineName,
        CreatedUtc = timestampUtc.ToUniversalTime().ToString("O"),
    };

    private static RunOutcome Sequenced(
        CompiledModel model,
        Fields.IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        ValidateOutcome validation,
        ProjectLayout project,
        DateTimeOffset timestampUtc,
        IReadOnlyDictionary<string, string> inputHashes,
        bool exportVtu,
        RunProgress? progress)
    {
        // The one place that knows where the model file is, so the one place that can
        // resolve a declared gas field.
        var resolved = DeclaredFlight.GasFor(model);

        // THE CHECKPOINT, IF ANYBODY IS WATCHING. Created before the run rather than after
        // it, which is the whole point: this is the path a TIMS study takes, and it is the
        // one that has failed to finish three times with nothing on disk to say how far it
        // got. Removed on success, so its presence means the run did not finish.
        var watcher = Watch(progress, project, validation);

        var outcome = SequencedRun.Execute(model, field, resolved, watcher);

        watcher?.Discard();

        // Every mode the run used, in the order the phases used them. One mode
        // recorded here would make a manifest claim to determine a run it does not
        // describe, which is PRJ-3's whole subject.
        var manifest = ManifestOf(validation, project, inputHashes, validation.SchemaVersion!, string.Join(" -> ", outcome.Phases.Select(p => p.Mode).Distinct(StringComparer.Ordinal)), timestampUtc);

        Directory.CreateDirectory(project.Results);

        var stem = Path.GetFileNameWithoutExtension(validation.ModelPath);
        var manifestPath = Path.Combine(project.Results, $"{stem}.manifest.json");


        var last = outcome.Phases[^1];

        // The arrival instants from the diffusive legs, which for a mobility analyzer are
        // the spectrum. Written whole as an artifact - one line per step that collected
        // anything - because a spectrum reduced to a mean and a width has lost its shape,
        // and the shape is what a resolving power is read off.
        //
        // RELATIVE TO THE PROJECT ROOT, like the other three paths. This one stored
        // absolute paths, so its manifest named files by where they sat on the machine
        // that wrote them - which a result document PRJ-3 says should determine its run
        // cannot do, and which a report reading a project from anywhere else cannot
        // resolve.
        var artifacts = new List<string> { Path.GetRelativePath(project.Root, manifestPath) };
        var sequenceWarnings = new List<ValidityWarning>();
        double? meanArrivalUs = null;
        double? arrivalSpreadUs = null;

        var collected = outcome.Arrivals.Sum(a => a.Ions);

        // WHAT COUNTS AS HAVING ARRIVED. The guard was `collected > 0.0`, and the shipped
        // front-end sequence passed it with 7.74e-245 ions - reporting a mean arrival of
        // 11366 us and a spread of 4024 us for a run whose whole packet was still in the
        // tunnel at the end. A reader sees two numbers in microseconds and believes them.
        //
        // Scharfetter-Gummel's flux across a collecting face behind a barrier IS the
        // Boltzmann factor of that barrier, so a held packet emits a stream of values
        // hundreds of orders below one ion from its first step. The bar is a fraction of
        // the launched population rather than an absolute count, because a model may launch
        // few ions on purpose and 1e-6 of anything is still enormously above a tail that
        // runs at 1e-245.
        // The first phase's population is what it held at its end, which already has that
        // phase's share of a beam in it; the later phases' shares are added to it.
        var launched = (outcome.Phases.Count > 0 ? outcome.Phases[0].Population : 0.0)
            + outcome.Phases.Skip(1).Sum(phase => phase.Injected ?? 0.0);
        if (outcome.Species.Count > 0)
        {
            launched = outcome.Species.Sum(member => member.Launched + member.Injected);
        }

        var meaningful = Eluted(collected, launched);

        if (outcome.Arrivals.Count > 0 && !meaningful)
        {
            // Said rather than left as an absence, because "no mean arrival" and "this
            // model does not elute" are the same fact and only one of them is actionable.
            sequenceWarnings.Add(new ValidityWarning(
                "sequence.nothing-eluted",
                $"{collected:G6} ions reached the detector of {launched:G6} launched, which "
                + "is the collecting face's Boltzmann tail rather than a transmitted packet "
                + "- so there is no arrival time to report and none is. The sequence "
                + "completed; the packet is where the phase table's last row says it is",
                WarningSeverity.ValidityViolation));
        }

        if (outcome.Arrivals.Count > 0 && meaningful)
        {
            var weighted = outcome.Arrivals.Sum(a => a.TimeSeconds * a.Ions) / collected;
            var variance = outcome.Arrivals.Sum(
                a => a.Ions * (a.TimeSeconds - weighted) * (a.TimeSeconds - weighted)) / collected;

            meanArrivalUs = weighted * 1e6;
            arrivalSpreadUs = Math.Sqrt(Math.Max(0.0, variance)) * 1e6;

            artifacts.Add(WriteArrivals(project, stem, outcome.Arrivals.Select(a => (a.TimeSeconds, a.Ions))));
        }

        // EVERY CAVEAT THIS RUN EARNED, in one list, built before anything reads it.
        //
        // THE DENSITY FILE AND THE RESULT DOCUMENT MUST NOT BE ABLE TO DISAGREE about
        // what was wrong with a run, and the first version of the export below let them:
        // it gathered `outcome.Warnings` and `sequenceWarnings` by hand and so carried
        // the FIELD's warnings not at all, while the note saying a sequenced run has no
        // flight time was constructed inline in the result's own envelope a hundred lines
        // further down - below the export, and therefore invisible to it. So the volume
        // came out with an empty caveat block on a run that had earned one, which is
        // precisely GRD-2's subject and precisely the artifact it is most about: a `.vti`
        // is the thing most likely to be opened by somebody who never saw the envelope it
        // came from.
        //
        // One list, two readers. A caveat added in future reaches both by being added
        // here, rather than by somebody remembering there are two places.
        // Per population, where there are several: each one's spectrum is its own file, since
        // the summed one above cannot say which peak is whose.
        List<SequenceSpeciesJson>? perSpecies = null;

        if (outcome.Species.Count > 0)
        {
            perSpecies = new List<SequenceSpeciesJson>(outcome.Species.Count);

            foreach (var member in outcome.Species)
            {
                double? mean = null;
                double? spread = null;
                var got = member.Arrivals.Sum(a => a.Ions);

                if (member.Arrivals.Count > 0 && Eluted(got, member.Launched + member.Injected))
                {
                    var weighted = member.Arrivals.Sum(a => a.TimeSeconds * a.Ions) / got;
                    var variance = member.Arrivals.Sum(
                        a => a.Ions * (a.TimeSeconds - weighted) * (a.TimeSeconds - weighted)) / got;

                    mean = weighted * 1e6;
                    spread = Math.Sqrt(Math.Max(0.0, variance)) * 1e6;

                    artifacts.Add(WriteArrivals(
                        project,
                        $"{stem}.{SpeciesFileName(member.Name, perSpecies.Count)}",
                        member.Arrivals.Select(a => (a.TimeSeconds, a.Ions))));
                }

                perSpecies.Add(new SequenceSpeciesJson(
                    member.Name,
                    member.Mobility.ZeroFieldSi,
                    member.Mobility.Derived,
                    member.Launched,
                    member.Injected,
                    member.Arrived,
                    member.FinalDensity.Population(),
                    member.Losses,
                    mean,
                    spread));
            }
        }

        var sequencedNote = new ValidityWarning(
            "transport.sequenced-no-flight-time",
            "this run ends when its sequence ends, not when an ion arrives, so there is "
            + "no single flight time. What each phase did is reported under 'sequence', "
            + "and the ions that reached the detector are counted there",
            WarningSeverity.Provenance);

        List<ValidityWarning> runWarnings =
            [.. fieldWarnings, .. outcome.Warnings, .. sequenceWarnings];

        // WHAT --vtu MEANS FOR A SEQUENCED RUN, which until now was nothing at all: it
        // wrote a manifest, an arrivals file and a result, and no density - so a sequenced
        // packet could be summarized into a centroid and a width and looked at in no other
        // form. That is the state the wholly diffusive path was in before RND-8's argument
        // was answered for it, and this is the same answer: the file it writes is the thing
        // it actually computed.
        //
        // Only where the run ended as a density. A sequence finishing in the trajectory
        // description has none, which is a different statement from having an empty one.
        if (exportVtu && outcome.FinalDensity is { } finalDensity)
        {
            Directory.CreateDirectory(project.Scratch);

            var densityPath = Path.Combine(project.Scratch, $"{stem}.density.vti");

            // GRD-2: the warnings travel with the file, because a volume is the artifact
            // most likely to be opened by somebody who never saw the result envelope.
            var provenance = new List<string>
            {
                $"engine: {EngineBuild.Version}",
                $"model: {validation.ModelHash}",
                $"transport: {manifest.TransportMode}, {outcome.Phases.Count} phase(s) over "
                    + $"{last.EndsAtSeconds * 1e6:G6} us",
                $"ions: {outcome.Arrived:G6} collected, {last.Population:G6} still tracked",
                $"the density at the end of '{last.Name}', where the sequence left it",
                "units: ions per cubic meter, at grid nodes",
            };

            // The severity is on the line, not only the code. A reader deciding whether
            // to trust a volume needs to know which of these is a note about how the run
            // was framed and which is the engine saying the numbers may not describe the
            // document - and above advisory they cannot be suppressed anywhere (GRD-3).
            provenance.AddRange(
                runWarnings.Append(sequencedNote)
                    .Select(w => $"{w.Severity}: {w.Code}: {w.Message}"));

            File.WriteAllText(
                densityPath,
                Io.VtuWriter.WriteDensityField(finalDensity, "density_per_m3", provenance));

            artifacts.Add(Path.GetRelativePath(project.Root, densityPath));
        }

        var run = new RunOutcome
        {
            Manifest = manifest,

            FlightTime = MeasuredJson.From(
                Carry(
                    new Measured(
                        Quantity.Si(double.NaN, Dimension.TimeDimension),
                        UncertaintyInterval.Symmetric(
                            Quantity.Si(double.NaN, Dimension.TimeDimension),
                            Quantity.Si(0.0, Dimension.TimeDimension),
                            1.0),
                        new Evidence.Convergence("sequenced transport", double.NaN, 0.0, double.NaN),
                        [sequencedNote]),
                    runWarnings),
                "us"),

            Outcome = "SequenceCompleted",
            Completed = true,

            // The packet's center where the sequence left it. Not a single ion's final
            // position - there is no single ion - which is why this is a centroid and is
            // labeled as one in the sequence block.
            FinalPositionMm = last.CentroidMm,

            // A driven or switched field does work deliberately, so energy drift stops
            // being a diagnostic; a sequenced run is switched by construction.
            MaximumRelativeEnergyDrift = double.NaN,
            AcceptedSteps = 0,
            AnalyticDriftDistanceM = 0.0,
            Artifacts = artifacts,
            HasFlightTime = false, // a sequence ends on its own clock rather than on an arrival
            Densities = FiguresOfMerit.Of(outcome),

            Sequence = new SequenceJson(
                [.. outcome.Phases.Select(Phase)],
                outcome.Conversions,
                outcome.Arrived,
                outcome.Losses)
            {
                MeanArrivalUs = meanArrivalUs,
                ArrivalSpreadUs = arrivalSpreadUs,
                Species = perSpecies,
            },
        };

        // WRITTEN LIKE EVERY OTHER RUN'S. Three of the four run paths wrote a result
        // document beside their manifest; this one wrote the manifest and no result, so a
        // sequenced run left behind provenance and no answer - and a sequenced run is what
        // every TIMS study is. PRJ-3's claim is that a manifest determines its run, which
        // stands either way; what was missing is the stored answer that determination is
        // *for*, so nothing could be regenerated and compared, and no reader downstream had
        // numbers to read for exactly the runs most worth reading.
        //
        // `einzel verify` was not the thing broken, and the first version of this comment
        // said it was. Verify enumerates manifests and checks the model hash and the
        // solver-behavior version without reading a result at all, so it reported a
        // sequenced run as current all along - correctly, about drift, over an answer that
        // was not there. Found while building the report Amendment 43 asks for, which does
        // read these files, on a project holding four manifests and no results.
        var resultPath = Path.Combine(project.Results, $"{stem}.result.json");
        WriteRunPair(project, manifestPath, manifest, resultPath, run);

        return run with
        {
            Artifacts = [.. run.Artifacts, Path.GetRelativePath(project.Root, resultPath)],
        };
    }


    /// <summary>
    /// A species' name as part of a file name: the name itself where it is only letters, digits,
    /// and <c>. _ + -</c>, and otherwise <c>species</c> and its index.
    /// </summary>
    /// <remarks>
    /// A name is the model author's and may be anything distinct - "M+H/2" - while a file name
    /// may not hold a separator. The result document keeps the name as written.
    /// </remarks>
    internal static string SpeciesFileName(string name, int index) =>
        name.Length > 0
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '+' or '-')
        && !name.Contains("..", StringComparison.Ordinal)
        && name[0] != '.'
            ? name
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"species{index}");

    /// <summary>Runs a model that declares several ion populations.</summary>
    /// <remarks>
    /// Beside <see cref="Diffusive"/> rather than folded into it. The shared reporting - the
    /// manifest, the regime, the warnings - is the same because it is about the run rather than
    /// about any one population; what differs is that there is no single density, no single
    /// mobility and no single transit, so the block that carries those has to be per species.
    /// A single `diffusion` block filled from the first population would be a report of one
    /// species wearing the name of the run.
    /// </remarks>
    private static RunOutcome Mixture(
        CompiledModel model,
        Fields.IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        ValidateOutcome validation,
        ProjectLayout project,
        DateTimeOffset timestampUtc,
        IReadOnlyDictionary<string, string> inputHashes,
        bool exportVtu,
        RunProgress? progress)
    {
        var resolved = DeclaredFlight.GasFor(model);

        var watcher = Watch(progress, project, validation);

        var outcome = DiffusionRun.ExecuteMixture(
            model, field, fieldWarnings, resolved, progress: watcher);

        watcher?.Discard();
        var result = outcome.Result;

        var manifest = ManifestOf(validation, project, inputHashes, validation.SchemaVersion!, model.TransportMode, timestampUtc);

        Directory.CreateDirectory(project.Results);

        var stem = Path.GetFileNameWithoutExtension(validation.ModelPath);

        var manifestPath = Path.Combine(project.Results, $"{stem}.manifest.json");


        var species = new List<MixtureSpeciesJson>(result.Species.Count);

        for (var s = 0; s < result.Species.Count; s++)
        {
            var member = result.Species[s];
            var left = member.Collected + member.Losses.Values.Sum();

            double? transit = null;

            // Not for a population a beam feeds: its arrivals are timed from the start of the
            // run, so their mean says how long the run was.
            if (member.Arrivals.Count > 0 && member.Collected > 0.0 && !(member.Injected > 0.0))
            {
                transit = member.Arrivals.Sum(a => a.AtSeconds * a.Ions) / member.Collected * 1e6;
            }

            var (centroidX, _) = member.Density.Centroid();

            species.Add(new MixtureSpeciesJson(
                member.Name,
                outcome.Mobilities[s].ZeroFieldSi,
                outcome.Mobilities[s].Derived,
                // The packet and what a beam of this species added: the ledger closes on the two.
                outcome.Launched[s] + member.Injected,
                member.Collected,
                member.Population,
                [
                    .. member.Losses
                        .OrderByDescending(pair => pair.Value)
                        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => new LossChannel(pair.Key, (int)Math.Round(pair.Value))),
                ],
                left > 0.0 ? member.Collected / left : 0.0,
                transit,
                centroidX * 1e3,
                member.StableStepSeconds * 1e6));
        }

        var gas = resolved;

        var regime = Transport.Collisions.RegimeDiagnostics.Measure(
            gas, IonSpecies.FromModel(model), 0.0, result.ElapsedSeconds, GasSpace(model, field));

        var artifacts = new List<string> { Path.GetRelativePath(project.Root, manifestPath) };

        for (var s = 0; s < result.Species.Count; s++)
        {
            var member = result.Species[s];

            if (member.Arrivals.Count > 0 && Eluted(member.Collected, outcome.Launched[s] + member.Injected))
            {
                artifacts.Add(WriteArrivals(
                    project, $"{stem}.{SpeciesFileName(member.Name, s)}", member.Arrivals.Select(a => (a.AtSeconds, a.Ions))));
            }
        }

        // One volume per population, named by it. A mixture has no single density, so a single
        // file called the density would be a picture of whichever species happened to be first
        // - and writing nothing at all, which is what this did before the flag was threaded
        // through, is the worst of the three: `--vtu` asked for a file and got silence.
        if (exportVtu)
        {
            Directory.CreateDirectory(project.Scratch);

            foreach (var member in result.Species)
            {
                var densityPath = Path.Combine(
                    project.Scratch,
                    $"{stem}.{SpeciesFileName(member.Name, result.Species.ToList().IndexOf(member))}.density.vti");

                // GRD-2: the warnings travel with the file, because a volume is the artifact
                // most likely to be looked at by someone who never saw the result envelope.
                var provenance = new List<string>
                {
                    $"engine: {EngineBuild.Version}",
                    $"model: {validation.ModelHash}",
                    $"species: {member.Name}",
                    $"transport: diffusion, {result.Steps} shared steps over "
                        + $"{result.ElapsedSeconds:G6} s, step set by '{result.StepSetBy}'",
                    $"ions: {member.Collected:G6} collected, {member.Population:G6} still in the domain",
                    "units: ions per cubic meter, at grid nodes",
                };

                // Named, because a mixture's whole point is that the populations differ and a
                // reader opening one file needs to know which of them raised the field.
                provenance.Add(
                    result.SelfFieldSolves > 0
                        ? $"space charge: the potential of ALL populations, {result.SelfFieldSolves} "
                          + $"solve(s), peak {result.PeakSelfPotentialVolts:G4} V"
                        : "space charge: not modeled; the populations did not feel one another");

                provenance.AddRange(outcome.Warnings.Select(w => $"{w.Severity}: {w.Code}: {w.Message}"));

                File.WriteAllText(
                    densityPath,
                    VtuWriter.WriteDensityField(member.Density, "density_per_m3", provenance));

                artifacts.Add(Path.GetRelativePath(project.Root, densityPath));
            }
        }

        var run = new RunOutcome
        {
            Manifest = manifest,

            FlightTime = MeasuredJson.From(
                Carry(
                    new Measured(
                        Quantity.Si(double.NaN, Dimension.TimeDimension),
                        UncertaintyInterval.Symmetric(
                            Quantity.Si(double.NaN, Dimension.TimeDimension),
                            Quantity.Si(0.0, Dimension.TimeDimension),
                            1.0),
                        new Evidence.Convergence("diffusive transport", double.NaN, 0.0, double.NaN),
                        [
                            new ValidityWarning(
                                "transport.no-flight-time",
                                "this run computed densities, not trajectories, so there is no flight "
                                + "time. What each population did is reported under 'mixture'",
                                WarningSeverity.Provenance),
                        ]),
                    outcome.Warnings),
                "us"),

            Outcome = "DensityEvolved",
            Completed = true,
            FinalPositionMm = [],
            MaximumRelativeEnergyDrift = double.NaN,
            AcceptedSteps = result.Steps,
            AnalyticDriftDistanceM = 0.0,
            Artifacts = artifacts,
            HasFlightTime = false, // several densities: no ions to arrive, and no single one of them if there were
            Densities = FiguresOfMerit.Of(outcome),

            Regime = gas.IsPresent
                ? new RegimeJson
                {
                    PressureMbar = regime.PressureMbar,
                    CollisionModel = model.Gas.Model,
                    MeanFreePathMm = regime.MeanFreePathM * 1e3,
                    GasMeanFreePathMm = regime.GasMeanFreePathM * 1e3,
                    ApertureMm = regime.ApertureM * 1e3,
                    Knudsen = regime.Knudsen,
                    CollisionsPerFlight = regime.CollisionsPerFlight,
                    CollisionsPerRfCycle = regime.CollisionsPerRfCycle,
                }
                : null,

            Mixture = new MixtureJson(
                species,
                result.Steps,
                result.StepSeconds * 1e6,
                result.StepSetBy,
                model.ModelsMeanField ? result.SelfFieldSolves : null,
                model.ModelsMeanField ? result.PeakSelfPotentialVolts : null,
                model.ModelsMeanField ? result.NetChargeSi : null),
        };

        // Written like every other run's, so `einzel verify` has something to check this
        // against. A path that produced no result document would be regenerable and
        // unverifiable, which is half of PRJ-3.
        var resultPath = Path.Combine(project.Results, $"{stem}.result.json");

        WriteRunPair(project, manifestPath, manifest, resultPath, run);

        return run with
        {
            Artifacts = [.. run.Artifacts, Path.GetRelativePath(project.Root, resultPath)],
        };
    }

    /// <summary>The checkpoint for this run, or null where nobody asked to watch.</summary>
    /// <remarks>
    /// <b>Beside the manifest, under the manifest's own stem</b>, which is the rule the
    /// report reached for finding a stored answer - a checkpoint somewhere else would be a
    /// fourth convention in one directory.
    /// </remarks>
    private static RunCheckpointWriter? Watch(
        RunProgress? progress, ProjectLayout project, ValidateOutcome validation)
    {
        if (progress is null || progress.IntervalSeconds <= 0.0)
        {
            return null;
        }

        Directory.CreateDirectory(project.Results);

        var stem = Path.GetFileNameWithoutExtension(validation.ModelPath);

        return new RunCheckpointWriter(
            Path.Combine(project.Results, $"{stem}.progress.json"),
            progress,

            // WHAT A MANIFEST WOULD SAY, written before the first step. The manifest itself
            // is written after the run returns - it records the modes the run actually used
            // - so an interrupted run has none, and every consumer here enumerates
            // manifests. None of this is derived from the outcome, which is what makes it
            // available this early.
            new RunCheckpointProvenance(
                RunManifest.Portable(
                    Path.GetRelativePath(project.Root, validation.ModelPath)),
                validation.ModelHash,
                EngineBuild.Version,
                EngineBuild.SolverBehaviorVersion,
                Environment.MachineName,
                DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>The declared collector each struck piece belongs to, or null where none is a piece.</summary>
    private static SortedDictionary<string, string>? CollectorOf(CompiledModel model, IReadOnlyList<LossChannel> arrivedAt)
    {
        var declared = model.Source?.Detector?.Collectors ?? [];
        var pieces = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var surface in arrivedAt.Select(a => a.Surface).Where(model.IsCollector))
        {
            // As the validator matches them: the name itself, or the name and a hyphen. Where two
            // declared names cover a piece, the nearer one.
            var whole = declared
                .Where(name => name is not null && surface.StartsWith(name + "-", StringComparison.Ordinal))
                .MaxBy(name => name!.Length);

            if (whole is not null && !declared.Contains(surface, StringComparer.Ordinal))
            {
                pieces[surface] = whole;
            }
        }

        return pieces.Count > 0 ? pieces : null;
    }

    /// <summary>Writes when a density's ions arrived: one row a step, the time and how many.</summary>
    /// <param name="project">The project.</param>
    /// <param name="name">What the file is named for: the model, and the population where there are several.</param>
    /// <param name="arrivals">Each step's end and what it handed over.</param>
    /// <returns>The file, relative to the project.</returns>
    /// <remarks>
    /// What <c>einzel render plot</c> draws a spectrum from. The result document carries the mean
    /// and the spread, and neither says whether the peak has a shoulder.
    /// </remarks>
    private static string WriteArrivals(
        ProjectLayout project, string name, IEnumerable<(double TimeSeconds, double Ions)> arrivals)
    {
        Directory.CreateDirectory(project.Results);

        var path = Path.Combine(project.Results, name + ".arrivals.csv");

        File.WriteAllLines(path, arrivals
            .Select(a => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{a.TimeSeconds * 1e6:R},{a.Ions:R}"))
            .Prepend("time_us,ions"));

        return Path.GetRelativePath(project.Root, path);
    }

    private static RunOutcome Diffusive(
        CompiledModel model,
        Fields.IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        ValidateOutcome validation,
        ProjectLayout project,
        DateTimeOffset timestampUtc,
        IReadOnlyDictionary<string, string> inputHashes,
        bool exportVtu,
        RunProgress? progress)
    {
        // Asked of the model rather than of the caller: a mixture is a property of the document,
        // and a fork the caller had to remember is one a caller will forget.
        if (model.IsMixture)
        {
            return Mixture(
                model, field, fieldWarnings, validation, project, timestampUtc, inputHashes,
                exportVtu, progress);
        }

        // The one place that knows where the model file is, so the one place that can
        // resolve a declared velocity field.
        var resolved = DeclaredFlight.GasFor(model);

        var watcher = Watch(progress, project, validation);

        var outcome = DiffusionRun.Execute(
            model, field, fieldWarnings, resolved, progress: watcher);

        watcher?.Discard();

        var result = outcome.Result;

        var left = result.Collected + result.Lost.Values.Sum();

        // Transit time from the arrivals series, which is what a density has instead
        // of a list of arrival times. Weighted by how many ions arrived in each bin.
        double? mean = null;
        double? spread = null;

        if (result.Arrivals.Count > 0 && result.Collected > 0.0)
        {
            var weighted = result.Arrivals.Sum(a => a.TimeSeconds * a.Ions) / result.Collected;

            var variance = result.Arrivals.Sum(
                a => a.Ions * (a.TimeSeconds - weighted) * (a.TimeSeconds - weighted)) / result.Collected;

            mean = weighted * 1e6;
            spread = Math.Sqrt(Math.Max(0.0, variance)) * 1e6;
        }

        var (spreadX, spreadY) = result.Density.Spread();

        var manifest = ManifestOf(validation, project, inputHashes, validation.SchemaVersion!, model.TransportMode, timestampUtc);

        Directory.CreateDirectory(project.Results);

        var stem = Path.GetFileNameWithoutExtension(validation.ModelPath);
        var manifestPath = Path.Combine(project.Results, $"{stem}.manifest.json");


        // The resolved gas, not a fresh one built from the document. Rebuilding here
        // would report a model with an imported velocity field as standing still,
        // which is the same silent drop the resolution exists to prevent - one line
        // further down the pipe.
        var gas = resolved;

        var regime = Transport.Collisions.RegimeDiagnostics.Measure(
            gas, IonSpecies.FromModel(model), 0.0, result.ElapsedSeconds, GasSpace(model, field));

        var run = new RunOutcome
        {
            Manifest = manifest,

            // No flight time: a density does not have one. The transit time is in the
            // diffusion block, where it is a distribution rather than a number.
            FlightTime = MeasuredJson.From(
                Carry(
                    new Measured(
                        Quantity.Si(double.NaN, Dimension.TimeDimension),
                        UncertaintyInterval.Symmetric(
                            Quantity.Si(double.NaN, Dimension.TimeDimension),
                            Quantity.Si(0.0, Dimension.TimeDimension),
                            1.0),
                        new Evidence.Convergence("diffusive transport", double.NaN, 0.0, double.NaN),
                        [
                            new ValidityWarning(
                                "transport.no-flight-time",
                                "this run computed a density, not trajectories, so there is no "
                                + "flight time. The transit-time distribution is reported under "
                                + "'diffusion' instead",
                                WarningSeverity.Provenance),
                        ]),
                    outcome.Warnings),
                "us"),

            Outcome = "DensityEvolved",
            Completed = true,
            FinalPositionMm = [],
            MaximumRelativeEnergyDrift = double.NaN,
            AcceptedSteps = result.Steps,
            AnalyticDriftDistanceM = 0.0,

            Regime = gas.IsPresent
                ? new RegimeJson
                {
                    PressureMbar = regime.PressureMbar,
                    CollisionModel = model.Gas.Model,
                    MeanFreePathMm = regime.MeanFreePathM * 1e3,
                    GasMeanFreePathMm = regime.GasMeanFreePathM * 1e3,
                    ApertureMm = regime.ApertureM * 1e3,
                    Knudsen = regime.Knudsen,
                    CollisionsPerFlight = regime.CollisionsPerFlight,
                    CollisionsPerRfCycle = regime.CollisionsPerRfCycle,
                }
                : null,

            Diffusion = new DiffusionJson
            {
                Launched = outcome.Launched,
                Collected = result.Collected,
                Remaining = result.Remaining,
                Losses =
                [
                    .. result.Lost
                        .OrderByDescending(p => p.Value)
                        .ThenBy(p => p.Key, StringComparer.Ordinal)
                        .Select(p => new LossChannel(p.Key, (int)Math.Round(p.Value))),
                ],
                Transmission = left > 0.0 ? result.Collected / left : 0.0,

                // With a beam on, an arrival is timed from the start of the run and not from
                // when that ion arrived at the source, so its mean is not a transit time and
                // is left out rather than printed as one.
                Injected = result.Injected > 0.0 ? result.Injected : null,
                MeanTransitUs = result.Injected > 0.0 ? null : mean,
                TransitSpreadUs = result.Injected > 0.0 ? null : spread,
                MobilitySi = outcome.Mobility.ZeroFieldSi,
                MobilityDerived = outcome.Mobility.Derived,
                GasSpeedSi = gas.IsFlowing ? gas.FastestBulkSpeedSi : null,
                SelfFieldSolves = model.ModelsMeanField ? result.SelfFieldSolves : null,
                PeakSelfPotentialVolts = model.ModelsMeanField ? result.PeakSelfPotentialVolts : null,
                Nodes = [outcome.Grid.CountX, outcome.Grid.CountY],
                Steps = result.Steps,
                ElapsedUs = result.ElapsedSeconds * 1e6,
                SpreadMm = [spreadX * 1e3, spreadY * 1e3],
            },

            Artifacts = [Path.GetRelativePath(project.Root, manifestPath)],
            HasFlightTime = false, // a density has no arrival time; the transit distribution is under `diffusion`
            Densities = FiguresOfMerit.Of(outcome),
        };

        var artifacts = new List<string> { Path.GetRelativePath(project.Root, manifestPath) };

        // Not for a beam, whose arrivals are timed from the start of the run and so say how long
        // it was, nor for a tail: a density hands its collecting face something from its first
        // step, and a peak drawn from a trillionth of an ion is of nothing.
        if (result.Arrivals.Count > 0 && Eluted(result.Collected, result.Collected + result.Lost.Values.Sum() + result.Density.Population()))
        {
            artifacts.Add(WriteArrivals(project, stem, result.Arrivals.Select(a => (a.TimeSeconds, a.Ions))));
        }

        // What --vtu means for this mode. A diffusive run has no trajectory to write
        // and RND-8 forbids inventing one, so the file it writes is the thing it
        // actually computed: the density at the end of the run, on the grid it was
        // tracked on. Before this the flag was accepted and silently did nothing,
        // which is the worst of the three options - the result of the mode could not
        // be looked at in any form, and nothing said so.
        if (exportVtu)
        {
            Directory.CreateDirectory(project.Scratch);

            var densityPath = Path.Combine(project.Scratch, $"{stem}.density.vti");

            // GRD-2: the warnings travel with the file. A figure or a volume is the
            // artifact most likely to be looked at by someone who never saw the
            // result envelope it came from.
            var provenance = new List<string>
            {
                $"engine: {EngineBuild.Version}",
                $"model: {validation.ModelHash}",
                $"transport: diffusion, {result.Steps} steps over {result.ElapsedSeconds:G6} s",
                $"ions: {outcome.Launched:G6} launched, {result.Collected:G6} collected, "
                    + $"{result.Remaining:G6} still in the domain",
                "units: ions per cubic meter, at grid nodes",
            };

            provenance.AddRange(outcome.Warnings.Select(w => $"{w.Severity}: {w.Code}: {w.Message}"));

            File.WriteAllText(
                densityPath,
                VtuWriter.WriteDensityField(result.Density, "density_per_m3", provenance));

            artifacts.Add(Path.GetRelativePath(project.Root, densityPath));
        }

        run = run with { Artifacts = artifacts };

        var resultPath = Path.Combine(project.Results, $"{stem}.result.json");
        WriteRunPair(project, manifestPath, manifest, resultPath, run);

        return run with
        {
            Artifacts = [.. run.Artifacts, Path.GetRelativePath(project.Root, resultPath)],
        };
    }

    /// <summary>
    /// How wide the space the gas is in is, in meters: what its free path is compared with.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="field">Its assembled field, which knows where the metal is.</param>
    /// <returns>The width, in meters.</returns>
    /// <remarks>
    /// <para>
    /// Twice the distance to the nearest metal, at the widest place on the straight way from where the ions start to the detector:
    /// the space between the rods of a trap, the bore of a tube. The widest, because a gas is a fluid there first; by a slot's
    /// width a gas that flows would be called one that does not.
    /// </para>
    /// <para>
    /// Never more than the shortest side of the box the field is solved in, taken whole where a half of it is solved, the widest of them where there are several, which is
    /// the answer where the way is clear of metal, and the way itself where no field is solved. Internal because the regime inspector
    /// takes the same width: two of them would let a run and an inspection of it disagree.
    /// </para>
    /// </remarks>
    internal static double GasSpace(CompiledModel model, IElectrostaticField field)
    {
        var box = 0.0;

        foreach (var element in model.Fields)
        {
            if (element.Solve is { } flat)
            {
                // A round box is a radius high and twice that wide.
                var height = flat.Symmetry == SolveSymmetry.Cylindrical ? 2.0 * Math.Max(Math.Abs(flat.MinY), Math.Abs(flat.MaxY)) : flat.MaxY - flat.MinY;

                box = Math.Max(box, Math.Min(Long(flat.MinX, flat.MaxX, flat.ReflectAboutX), height));
            }

            if (element.Solve3D is { } volume)
            {
                box = Math.Max(box, Math.Min(Long(volume.MinX, volume.MaxX, volume.ReflectAboutX), Math.Min(volume.MaxY - volume.MinY, volume.MaxZ - volume.MinZ)));
            }
        }

        var way = model.DetectorPoint - model.SourcePosition;
        var most = box > 0.0 ? box : way.Length;

        if (field is IConductorBounded metal)
        {
            var widest = 0.0;

            for (var i = 0; i <= PlacesLookedAt; i++)
            {
                var at = model.SourcePosition + (i / (double)PlacesLookedAt * way);

                widest = Math.Max(widest, 2.0 * metal.SignedDistanceToConductor(in at));
            }

            most = widest > 0.0 ? Math.Min(most, widest) : most;
        }

        return most > 0.0 ? most : 1.0;

        // With its reflection, where half of it is solved.
        static double Long(double min, double max, double? mirror) =>
            mirror is { } at ? Math.Max(max, (2.0 * at) - min) - Math.Min(min, (2.0 * at) - max) : max - min;
    }

    private const int PlacesLookedAt = 32;

    /// <summary>The highest frequency of any generator that feeds an electrode, or zero when the model is not driven.</summary>
    /// <remarks>
    /// The fastest, because that is the one that confines and the collisions are counted against its
    /// cycle. One that no electrode takes anything from, in any phase, is a line in the document and
    /// not a drive: counted, an idle fast one made the cycle short and hid the violation. Read from
    /// the compiled taps, which a tap of zero volts never becomes.
    /// </remarks>
    internal static double DriveFrequency(CompiledModel model)
    {
        var highest = 0.0;

        foreach (var element in model.Fields)
        {
            if (element.Solve is { } flat)
            {
                Feeding(flat.Drives, flat.Electrodes
                    .Concat(flat.Stages.SelectMany(stage => stage.Electrodes.Concat(stage.EndElectrodes ?? [])))
                    .SelectMany(electrode => electrode.Taps));
            }

            if (element.Solve3D is { } volume)
            {
                Feeding(volume.Drives, volume.Electrodes
                    .Concat(volume.Stages.SelectMany(stage => stage.Electrodes.Concat(stage.EndElectrodes ?? [])))
                    .SelectMany(electrode => electrode.Taps));
            }
        }

        return highest;

        void Feeding(IReadOnlyList<CompiledDrive> drives, IEnumerable<CompiledTap> taps)
        {
            foreach (var tap in taps)
            {
                highest = Math.Max(highest, drives[tap.Drive].FrequencyHz);
            }
        }
    }

    /// <summary>Attaches warnings to a result, since GRD-2 makes them travel with it.</summary>
    private static Measured Carry(Measured measured, IReadOnlyList<ValidityWarning> warnings)
    {
        foreach (var warning in warnings)
        {
            measured = measured.WithWarning(warning);
        }

        return measured;
    }

    /// <summary>Validates a model document on disk.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <returns>The validation outcome.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is null or blank.</exception>
    /// <exception cref="FileNotFoundException">The model file does not exist.</exception>
    public static ValidateOutcome Validate(string modelPath)
    {
        var (full, text) = Read(modelPath);

        return Validate(full, text);
    }

    /// <summary>Reads a model document once, as everything about one run must be of one text.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <returns>The full path, and the text as read.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is null or blank.</exception>
    /// <exception cref="FileNotFoundException">The model file does not exist.</exception>
    private static (string Full, string Text) Read(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var full = Path.GetFullPath(modelPath);

        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"model file not found: {full}", full);
        }

        return (full, File.ReadAllText(full));
    }

    /// <summary>Validates a model document already read.</summary>
    private static ValidateOutcome Validate(string full, string text)
    {
        var hash = ModelHash.Of(text);

        ModelDocument document;

        try
        {
            document = ModelJson.Parse(text);
        }
        catch (EinzelException failure)
        {
            return new ValidateOutcome
            {
                Valid = false,
                ModelPath = full,
                ModelHash = hash,
                Errors = [failure.Error],
                Lines = ModelText.Lines(text, [failure.Error], failure),
            };
        }

        var validation = ModelValidator.Validate(
            document, null, Path.GetDirectoryName(full));

        return new ValidateOutcome
        {
            Valid = validation.IsValid,
            ModelPath = full,
            ModelHash = hash,
            SchemaVersion = document.SchemaVersion,
            Errors = validation.Errors,
            Lines = ModelText.Lines(text, validation.Errors),
        };
    }

    /// <summary>Runs a model, writing a manifest, a result, and optionally a VTU trajectory.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <param name="project">The project the outputs belong to.</param>
    /// <param name="exportVtu">Whether to write the trajectory for ParaView.</param>
    /// <param name="timestampUtc">The run timestamp, supplied so the caller owns the clock.</param>
    /// <param name="progress">
    /// How often the run should say where it has got to, and who to tell, or null to run
    /// silently until it finishes. A run measured in hours has to be able to say something
    /// before it ends - and one that stores nothing until then loses everything to a
    /// reboot, which is how three attempts at the TIMS front-end sequence were lost.
    /// </param>
    /// <returns>The run outcome, or the validation failure that prevented it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public static (RunOutcome? Run, ValidateOutcome Validation) Execute(
        string modelPath,
        ProjectLayout project,
        bool exportVtu,
        DateTimeOffset timestampUtc,
        RunProgress? progress = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        using var computed = ComputeLedger.Open();

        // ONE READ FOR THE WHOLE RUN. The file was read to validate and hash it, read again to
        // compile what was run, and read a third time when the manifest was written, for its
        // schema version - so an edit landing during a run gave a manifest whose hash was of
        // one document beside a run of another, which is PRJ-3 broken at its root, and an
        // edit that left the model invalid failed a run that had finished.
        var (full, text) = Read(modelPath);
        var validation = Validate(full, text);

        if (!validation.Valid)
        {
            return (null, validation);
        }

        var document = ModelJson.Parse(text);
        var inputHashes = RunInputs.Capture(document, validation.ModelPath, project.Root);
        // Compiled again from the same text, and a part's file may have been rewritten since
        // the validation a few lines up: that is an error in the model as it now stands.
        var compiled = ModelValidator.Validate(
            document, null, Path.GetDirectoryName(validation.ModelPath));

        if (compiled.Model is not { } model)
        {
            throw new EinzelException(compiled.Errors);
        }

        RefuseItsOwnRecording(model, project, Path.GetFileNameWithoutExtension(validation.ModelPath));

        // THE SOLVE IS THE LONGEST SILENT STRETCH OF A LONG RUN, so it is announced
        // before it starts rather than after. On the TIMS front end - a sixteen-plate
        // funnel and a twenty-seven-ring analyzer - it is minutes on its own, and until
        // this line existed a watched run said nothing at all until its first step, which
        // reads exactly like a run that has hung. The wall clock is reported with it,
        // because the cycles and the convergence factor already on the result say how
        // well the solve went and not how long a person waited for it.
        var announce = progress?.Announce;
        var solving = System.Diagnostics.Stopwatch.StartNew();

        announce?.Invoke("  solving the field, which for a large geometry is the "
            + "longest single step of a run");

        // Reported, not bare. A solve that missed its tolerance produces a field
        // indistinguishable from one that met it, so the evidence has to travel
        // alongside and land on every number computed through it (GRD-2).
        //
        // Once for the run: its cloud and its turn-around time each fly through the field of a model
        // that differs in its ions alone, and each used to solve it again.
        using var once = FieldAssembly.ShareWithin();

        var (field, built) = FieldAssembly.BuildReported(model);
        var fieldWarnings = built;

        announce?.Invoke(string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "  the field is solved in {0:F1} s; stepping now",
            solving.Elapsed.TotalSeconds));

        // A run whose phases are not all in one description is a third case, and it
        // comes first: a model may declare "diffusion" as its own mode and still have a
        // sequence that leaves it, and the sequence is the more specific statement.
        //
        // And a diffusive model with a sequence that STAYS diffusive goes the same way,
        // because the plain diffusive path reads the field through the time-free
        // interface and steps a snapshot of it - so a TIMS elution ramp declared on such
        // a model ran with the ramp silently ignored, the sixth time here a time-varying
        // quantity reached through a time-free interface has answered at an arbitrary
        // instant rather than failing. A trajectory model needs no such routing: its
        // integrator asks the field for the instant it is at.
        if (model.NeedsSequencedTransport)
        {
            return (
                Sequenced(
                    model, field, fieldWarnings, validation, project, timestampUtc, inputHashes,
                    exportVtu, progress),
                validation);
        }

        // REG-1's two modes are peers, so this is a fork rather than a special case
        // inside one path. A diffusive run has no flight time and no final position -
        // there are no trajectories in it - so it produces a different result rather
        // than the same result with fields left empty.
        if (model.TransportMode == "diffusion")
        {
            return (
                Diffusive(
                    model, field, fieldWarnings, validation, project, timestampUtc, inputHashes,
                    exportVtu, progress),
                validation);
        }

        var stem = Path.GetFileNameWithoutExtension(validation.ModelPath);
        var artifacts = new List<string>();

        Directory.CreateDirectory(project.Results);
        var manifestPath = Path.Combine(project.Results, $"{stem}.manifest.json");
        artifacts.Add(Path.GetRelativePath(project.Root, manifestPath));

        // Several species flown as trajectories are the single-ion run made once a species,
        // through the one field solved above: nothing in a field depends on the ion.
        var run = model.IsFlownMixture
            ? FlownMixture(
                model, field, fieldWarnings, validation, project, inputHashes, document.SchemaVersion,
                timestampUtc, stem, artifacts, exportVtu, announce)
            : Flown(
                model, field, fieldWarnings, validation, project, inputHashes, document.SchemaVersion,
                timestampUtc, stem, artifacts, exportVtu, announce);

        var resultPath = Path.Combine(project.Results, $"{stem}.result.json");
        WriteRunPair(project, manifestPath, run.Manifest, resultPath, run);

        return (run with { Artifacts = [.. artifacts, Path.GetRelativePath(project.Root, resultPath)] }, validation);
    }

    /// <summary>Flies each species of a mixture whose run steps no density.</summary>
    /// <remarks>
    /// <para>
    /// <b>Each species is the single-ion run</b>: its own convergence study, its own cloud
    /// where the model launches one (from its own source, where the species declares one),
    /// its own record at the model's planes - made by
    /// <see cref="Flown"/> on <see cref="CompiledModel.ForSpecies"/>, so a species of a
    /// mixture is flown exactly as that ion would be in a model of its own, to the bit.
    /// The field is solved once, since nothing in it depends on the ion.
    /// </para>
    /// <para>
    /// <b>Whether they act on one another is the model's choice, and the run says which.</b>
    /// With no space charge each species is flown alone and is what several separate runs
    /// would give. With the pairwise sum their clouds are one packet, flown once before the
    /// species are reported, and each species' cloud figures are its part of that packet; its
    /// one nominal ion, whose flight time carries the convergence evidence, is still flown
    /// alone.
    /// </para>
    /// <para>
    /// The run as a whole has no flight time, as a run of several densities has none: each
    /// species' is under <see cref="RunOutcome.Flown"/>.
    /// </para>
    /// </remarks>
    private static RunOutcome FlownMixture(
        CompiledModel model,
        Fields.IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        ValidateOutcome validation,
        ProjectLayout project,
        IReadOnlyDictionary<string, string> inputHashes,
        string schemaVersion,
        DateTimeOffset timestampUtc,
        string stem,
        List<string> artifacts,
        bool exportVtu,
        Action<string>? announce)
    {
        var flown = new List<FlownSpeciesJson>(model.Species.Count);
        IReadOnlyList<CloudFlight>? packet = null;
        var softening = 0.0;

        if (model.ModelsSpaceCharge)
        {
            announce?.Invoke(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"  flying {model.Species.Count} species as one packet, pushing on each other"));

            (packet, softening) = FiguresOfMerit.FlySpeciesTogether(model, field);
        }

        var modeled = packet is null ? [] : PacketOfSpeciesWarnings(model, softening);

        var carried = packet is not null ? [.. modeled] : new List<ValidityWarning>
        {
            new(
                "mixture.flown-apart",
                $"the {model.Species.Count} species were each flown alone through the same field, so "
                + "they do not act on one another: each is what a run of that ion by itself gives. "
                + "Each species' flight time and figures are reported under its own name",
                WarningSeverity.Provenance),
        };

        RunOutcome? last = null;

        for (var i = 0; i < model.Species.Count; i++)
        {
            var member = model.Species[i];

            announce?.Invoke(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"  flying species '{member.Name}', {i + 1} of {model.Species.Count}"));

            var one = Flown(
                packet is null ? model.ForSpecies(i) : FiguresOfMerit.InPacket(model, i),
                field, [.. fieldWarnings, .. modeled], validation, project, inputHashes, schemaVersion,
                timestampUtc, $"{stem}.{SpeciesFileName(member.Name, i)}", artifacts, exportVtu, announce,
                packet?[i]);

            last = one;

            var charges = (int)Math.Round(member.ChargeSi / Quantity.From(1, "e").SiValue);

            flown.Add(new FlownSpeciesJson
            {
                Name = member.Name,
                MassToChargeDa = Quantity.Si(member.MassSi, Dimension.MassDimension).In("u") / Math.Abs(charges),
                ChargeNumber = charges,
                Population = member.DeclaredPopulation,
                SourcePositionMm = member.Source is { } own
                    ? [own.Position.X * 1e3, own.Position.Y * 1e3, own.Position.Z * 1e3]
                    : null,
                FlightTime = one.FlightTime,
                Outcome = one.Outcome,
                Completed = one.Completed,
                FinalPositionMm = one.FinalPositionMm,
                MaximumRelativeEnergyDrift = one.MaximumRelativeEnergyDrift,
                Regime = one.Regime,
                AcceptedSteps = one.AcceptedSteps,
                AnalyticDriftDistanceM = one.AnalyticDriftDistanceM,
                Ensemble = one.Ensemble,
                Recorded = one.Recorded,
            });

            // The run's own list holds each code once, from the first species that earned it
            // and saying which: every species' whole list is on its own flight time.
            foreach (var warning in one.FlightTime.Warnings)
            {
                if (carried.All(held => held.Code != warning.Code)
                    && Enum.TryParse<WarningSeverity>(warning.Severity, out var severity))
                {
                    carried.Add(new ValidityWarning(
                        warning.Code, $"species '{member.Name}': {warning.Message}", severity));
                }
            }
        }

        return new RunOutcome
        {
            Manifest = last!.Manifest,
            FlightTime = MeasuredJson.From(
                new Measured(
                    Quantity.Si(double.NaN, Dimension.TimeDimension),
                    UncertaintyInterval.Symmetric(
                        Quantity.Si(double.NaN, Dimension.TimeDimension),
                        Quantity.Si(0.0, Dimension.TimeDimension),
                        1.0),
                    new Evidence.Convergence(
                        packet is null ? "several species, each flown alone" : "several species, flown as one packet",
                        double.NaN, 0.0, double.NaN),
                    carried),
                "us"),
            Outcome = "SpeciesFlown",
            Completed = flown.All(member => member.Completed),
            FinalPositionMm = [],
            MaximumRelativeEnergyDrift = double.NaN,
            AcceptedSteps = flown.Sum(member => member.AcceptedSteps),
            AnalyticDriftDistanceM = 0.0,
            Artifacts = artifacts,
            HasFlightTime = false, // several ions, each with its own under `flown`
            Flown = flown,
            Packet = packet,
        };
    }

    /// <summary>Flies one ion's run: its flight time, and its cloud and record where declared.</summary>
    /// <remarks>
    /// What <see cref="Execute"/> does for a trajectory model once the field is solved, up to
    /// but not including the write of the result. Files it writes are named from
    /// <paramref name="stem"/> and added to <paramref name="artifacts"/>.
    /// </remarks>
    private static RunOutcome Flown(
        CompiledModel model,
        Fields.IElectrostaticField field,
        IReadOnlyList<ValidityWarning> fieldWarnings,
        ValidateOutcome validation,
        ProjectLayout project,
        IReadOnlyDictionary<string, string> inputHashes,
        string schemaVersion,
        DateTimeOffset timestampUtc,
        string stem,
        List<string> artifacts,
        bool exportVtu,
        Action<string>? announce,
        CloudFlight? inPacket = null)
    {
        var species = IonSpecies.FromModel(model);

        var launch = DeclaredFlight.Launch(model);

        var detector = DetectorSurface.Of(model);

        var settings = DeclaredFlight.Settings(model);

        // REG-1's seam, on the execution path rather than beside it. The validator
        // refuses an unbuilt mode earlier with the same message; this is what stops
        // a model built in code - by a sweep, a study, or a test - from falling
        // through to whichever mode happened to be implemented first.
        _ = TransportModes.Resolve(model.TransportMode);

        // Resolved rather than merely built from the model, so a declared velocity
        // field reaches the event-driven models too. FromModel alone would produce a
        // gas with no flow in it and no complaint - which is the failure the sampler
        // used to refuse a flow outright to prevent, and removing that refusal
        // without this would have reintroduced it exactly.
        var gas = DeclaredFlight.GasFor(model);

        // The reportable number comes from the convergence study, not from a
        // single integration: one run has no honest uncertainty to quote.
        //
        // In a gas the study still flies the gas - reporting a vacuum flight time
        // for a model that declares a pressure would be the same silent substitution
        // the validator refuses elsewhere - but the interval it produces measures
        // the integrator and not the stochastic spread, which is said below.
        var study = FlightTimeStudy.Run(
            launch, species, field, settings, detector,
            collisions: gas.IsPresent
                ? () => DeclaredFlight.Collisions(model, gas, species)!
                : null,
            left: new DetectorTally(model).HasLeft);

        var finest = study.Runs[^1];

        // THE MESH, which the ladder above cannot see: it refines the integrator through
        // one solved field, so its residual says nothing about the field's own
        // discretization. Estimated from a companion solve at twice the cell size, flown
        // once at the finest rung's settings; null for a model with nothing solved, which
        // is then untouched to the bit. Where no estimate can be made the flight time
        // carries a note saying the interval leaves the mesh out, never silence.
        //
        // Announced BEFORE it starts (Amendment 44): on a volume template the companion is
        // seconds to minutes of solving, and a run that goes quiet after "stepping" for that
        // long reads as one that has hung.
        if (finest.Outcome == TrajectoryOutcome.StopConditionMet && MeshUncertainty.Attempted(model))
        {
            announce?.Invoke(
                "  solving the field again at twice the cell size, to estimate the mesh's share of the interval");
        }

        var mesh = MeshUncertainty.Estimate(
            model,
            launch,
            species,
            FlightTimeStudy.Refined(settings, FlightTimeStudy.DefaultRefinements - 1),
            detector,
            finest);

        if (mesh is not null)
        {
            announce?.Invoke(mesh.ResidualSi is { } moved
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"  the field was solved again at twice the cell size; the flight time moved {moved * 1e6:G3} us")
                : "  the mesh's share of the interval was not estimated; see the warning");
        }

        // REG-2: the governing dimensionless numbers, computed rather than assumed,
        // and a non-suppressible warning where the selected mode is outside its
        // validity. Measured at the launch speed and the flight this model actually
        // produced, so the numbers describe the run rather than a nominal case.

        var regime = Transport.Collisions.RegimeDiagnostics.Measure(
            gas,
            species,
            gas.SpeedThroughSi(launch.Position, launch.Velocity),
            finest.FlightTimeSeconds,
            GasSpace(model, field),
            DriveFrequency(model));

        var regimeWarnings = Transport.Collisions.RegimeDiagnostics.ForTrajectoryMode(gas, regime);

        // On the flight time and not in the list a cloud inherits: what a cloud counts is many
        // histories, and a histogram of thirty ions was captioned as the time of one.
        ValidityWarning[] oneHistory = gas.IsPresent ? [OneHistory] : [];

        // A half-space's ramp does not stop where the document says the plate is, and an
        // ion with more energy than the cap turns round behind it - self-consistently, and
        // in a region the model does not describe.
        fieldWarnings =
        [
            .. fieldWarnings, .. regimeWarnings, .. HalfSpaceDepthWarnings(model),
            .. ProvenanceWarnings(model),
        ];

        var manifest = ManifestOf(validation, project, inputHashes, schemaVersion, model.TransportMode, timestampUtc);


        // Assembled here rather than at the result, because the exported file must carry
        // the same set (GRD-2) and two expressions for "the warnings on this run" is how
        // they come to differ. This is the seventh place in this engine where evidence
        // about a computation was dropped at a seam, and the sixth was the same writer.
        //
        // The detector's own word on the one ion flown goes on the flight time and not into
        // the list the ensemble inherits: a cloud counts its own arrivals and says its own.
        var (_, detectorWarnings) =
            DetectorTally.OfOneIon(model, finest.Outcome, finest.FinalState.Position);

        var flightTime = Carry(
            MeshUncertainty.Combine(study.FlightTime, mesh), [.. fieldWarnings, .. oneHistory, .. detectorWarnings]);

        if (exportVtu)
        {
            var recorder = new TrajectoryRecorder(model.SampleIntervalSi);

            // The drawn flight has to be the flown flight. This integration once omitted the
            // collision sampler, so a --vtu of any collisional run was a vacuum flight - an
            // ion crossing a 2.5 mbar funnel in 10 us on the axis, beside a result that said
            // 589 us and a strike on the exit plate. Same gas, same seed: the same scheduled
            // collision instants and the same velocity draws as the reported flight.
            TrajectoryIntegrator.Integrate(
                launch, species, field,
                settings with { RelativeTolerance = model.RelativeTolerance },
                detector, recorder,
                collisions: DeclaredFlight.Collisions(model, gas, species));

            if (recorder.Samples.Count >= 2)
            {
                Directory.CreateDirectory(project.Scratch);
                var vtuPath = Path.Combine(project.Scratch, $"{stem}.trajectory.vtu");

                // GRD-2: the warnings travel with the file. A .vtu is the artifact that
                // travels furthest - opened in ParaView, months later, by someone who never
                // saw the result envelope it came from - so it is the layer where a dropped
                // warning does the most damage. The density path beside this one has always
                // carried them; the trajectory path did not, through the same writer and the
                // same optional parameter.
                var provenance = new List<string>
                {
                    $"engine: {EngineBuild.Version}",
                    $"model: {validation.ModelHash}",
                    $"samples: {recorder.Samples.Count} at {model.SampleIntervalSi:G6} s nominal interval",
                    recorder.Truncated
                        ? "TRUNCATED: sample capacity reached; the tail of this trajectory is missing"
                        : "complete",
                };

                provenance.AddRange(
                    flightTime.Warnings.Select(w => $"{w.Severity}: {w.Code}: {w.Message}"));

                File.WriteAllText(
                    vtuPath, VtuWriter.WriteTrajectory(recorder.Samples, provenance));

                artifacts.Add(Path.GetRelativePath(project.Root, vtuPath));
            }
        }

        var run = new RunOutcome
        {
            Manifest = manifest,
            FlightTime = MeasuredJson.From(flightTime, "us"),
            Outcome = DetectorTally.NameOf(model, finest.Outcome, finest.StruckSurface, finest.FinalState),
            Completed = finest.Outcome.Completed(),
            FinalPositionMm =
            [
                finest.FinalState.Position.X * 1e3,
                finest.FinalState.Position.Y * 1e3,
                finest.FinalState.Position.Z * 1e3,
            ],
            MaximumRelativeEnergyDrift = finest.MaximumRelativeEnergyDrift,
            Regime = gas.IsPresent
                ? new RegimeJson
                {
                    PressureMbar = regime.PressureMbar,
                    CollisionModel = model.Gas.Model,
                    MeanFreePathMm = regime.MeanFreePathM * 1e3,
                    GasMeanFreePathMm = regime.GasMeanFreePathM * 1e3,
                    ApertureMm = regime.ApertureM * 1e3,
                    Knudsen = regime.Knudsen,
                    CollisionsPerFlight = regime.CollisionsPerFlight,
                    CollisionsPerRfCycle = regime.CollisionsPerRfCycle,
                }
                : null,
            AcceptedSteps = finest.AcceptedSteps,
            AnalyticDriftDistanceM = finest.AnalyticDriftDistance,
            Artifacts = artifacts,
            HasFlightTime = true, // one ion, flown to a detector
        };

        // A model that launches a cloud gets the Class S half of a result too. The
        // single-ion flight time stays: it is the center of the peak and it is the
        // number with a convergence study behind it, so removing it would trade a
        // measured uncertainty for a sampled one.
        // What the model asks to have recorded at planes: of every ion of the cloud where it
        // launches one, and of the one ion otherwise.
        var record = model.RecordingPlanes.Count > 0 ? new PlaneRecord() : null;

        if (model.Cloud.IsCloud || inPacket is not null)
        {
            // The cloud flies the declared mesh alone, so its figures say that their
            // intervals leave the mesh out - beside a flight time whose interval now
            // carries it, silence would read as the same coverage.
            var (ensemble, finished) = Ensemble(
                model,
                MeshUncertainty.CloudNote(model) is { } unmeshed
                    ? [.. fieldWarnings, unmeshed]
                    : fieldWarnings,
                record,
                inPacket);

            // The nominal ion finishing is not the cloud finishing. Completion asks whether
            // the engine computed what the document describes, and a cloud the integrator gave
            // up on part way is one it did not - whichever path flew it. The two differ for a
            // space-charge packet in particular: its shared step cannot land on a declared
            // field jump and the single-ion flight this was read off can.
            run = run with { Ensemble = ensemble, Completed = run.Completed && finished };
        }
        else if (record is not null)
        {
            // The reported flight again, at the settings it was reported from and through the
            // same gas, with the planes recorded. Recording moves nothing, so this is that
            // flight to the last bit.
            var crossed = PlaneRecord.For(model);

            TrajectoryIntegrator.Integrate(
                launch, species, field,
                FlightTimeStudy.Refined(settings, FlightTimeStudy.DefaultRefinements - 1),
                detector, null,
                collisions: DeclaredFlight.Collisions(model, gas, species),
                crossings: crossed);

            record.Take(model, 0, crossed);
        }

        if (record is not null)
        {
            var crossingsPath = Path.Combine(project.Results, $"{stem}.crossings.csv");

            File.WriteAllLines(crossingsPath, record.CsvRows(species));
            artifacts.Add(Path.GetRelativePath(project.Root, crossingsPath));

            run = run with { Recorded = record.Summarize(model, species) };
        }

        return run;
    }

    /// <summary>Refuses a run that would write its crossings over the recording its ions start from.</summary>
    /// <remarks>
    /// Its input would be gone by the time it finished, and the manifest would name the contents
    /// of a file nobody has. Asked before anything is solved.
    /// </remarks>
    private static void RefuseItsOwnRecording(CompiledModel model, ProjectLayout project, string stem)
    {
        if (model.RecordingPlanes.Count == 0)
        {
            return;
        }

        var parts = model.IsFlownMixture
            ? Enumerable.Range(0, model.Species.Count)
                .Select(i => (Of: model.ForSpecies(i), Stem: $"{stem}.{SpeciesFileName(model.Species[i].Name, i)}"))
                .ToList()
            : [(Of: model, Stem: stem)];

        foreach (var written in parts.Select(part => Path.GetFullPath(Path.Combine(project.Results, $"{part.Stem}.crossings.csv"))))
        {
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].Of.Cloud.Recorded is { } recorded
                    && string.Equals(
                        recorded.File, written,
                        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                            ? StringComparison.OrdinalIgnoreCase
                            : StringComparison.Ordinal))
                {
                    throw new EinzelException(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = model.IsFlownMixture && model.Species[i].Source is not null
                            ? $"/species/{i}/source/recorded/file"
                            : "/source/recorded/file",
                        Constraint = $"this run records at planes of its own, and would write {written} over the "
                            + "recording its ions start from",
                        Suggestion = "rename the model, or copy the recording to another name and start from the copy",
                    });
                }
            }
        }
    }

    /// <summary>Writes a run's manifest and result as one set: both or neither.</summary>
    /// <remarks>
    /// They were written apart - the manifest before any work on the artifacts, the result last,
    /// each straight into place - so a failure between them, or a process killed mid-write, left a
    /// new manifest beside the previous run's result, or a manifest cut short. PRJ-3 says a manifest
    /// determines its run, and one that describes a different run from the result beside it, or
    /// that does not parse, says nothing true. <see cref="ArtifactFiles.WriteAll(IReadOnlyList{ValueTuple{string, string, byte[]}}, string[])"/>
    /// stages both and puts them in place together, so what stands after a failure is the previous
    /// pair, and an interrupted run is found by the checkpoint it leaves.
    /// <para>
    /// <b>And the manifest goes in last, as the run's commit marker.</b> Putting the set in place
    /// is still two renames, so a process killed between them leaves one file new and one old.
    /// The result is placed first and the manifest second, and the manifest records the hash of
    /// the result and of every file the run wrote beside it (<see cref="RunManifest.ArtifactHashes"/>):
    /// a kill between the renames leaves the previous manifest beside a result it does not vouch
    /// for, which <c>einzel verify</c> reports rather than reading as current.
    /// </para>
    /// </remarks>
    private static void WriteRunPair(ProjectLayout project, string manifestPath, RunManifest manifest, string resultPath, RunOutcome run)
    {
        var result = ArtifactFiles.Utf8(CommandJson.Write(run));
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [RunManifest.Portable(Path.GetRelativePath(project.Root, resultPath))] = ContentHash.OfArtifact(result),
        };

        var manifestFull = Path.GetFullPath(manifestPath);

        foreach (var relative in run.Artifacts)
        {
            var full = Path.GetFullPath(relative, project.Root);

            if (!string.Equals(full, manifestFull, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
            {
                hashes[RunManifest.Portable(Path.GetRelativePath(project.Root, full))] = ContentHash.OfArtifactFile(full);
            }
        }

        ArtifactFiles.WriteAll(
        [
            (null, resultPath, result),
            (null, manifestPath, ArtifactFiles.Utf8((manifest with { ArtifactHashes = hashes }).ToJson())),
        ]);
    }
}
