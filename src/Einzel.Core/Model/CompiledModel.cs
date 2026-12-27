using Einzel.Core.Geometry;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

/// <summary>
/// A validated model, with every quantity converted to SI exactly once.
/// </summary>
/// <remarks>
/// <para>
/// The boundary spec section 9 describes: units are explicit in the document and
/// resolved here, so nothing downstream re-derives them. Everything on this
/// record is SI, and every value has already been checked for dimension, range,
/// and internal consistency.
/// </para>
/// <para>
/// It holds primitives rather than engine objects because Einzel.Core is the
/// innermost assembly and cannot reference the field or transport types built
/// from it. Assembling those is the job of the layer that owns them.
/// </para>
/// </remarks>
public sealed record CompiledModel
{
    /// <summary>The directory the model document was read from, or null.</summary>
    /// <remarks>
    /// <para>
    /// A model may reference files - an imported gas velocity or pressure field - and
    /// PRJ-2 says it references them rather than embedding them, resolved against the
    /// model document's own directory so that a model means the same thing wherever
    /// the command is run from. Carrying that directory on the compiled model is what
    /// lets any consumer resolve one.
    /// </para>
    /// <para>
    /// <b>Null is the safe value, not the convenient one.</b> A model compiled from a
    /// string in memory has no directory, and a consumer handed one is refused rather
    /// than run in a gas the document does not describe. So a loader that forgets to
    /// set this degrades to the refusal rather than to a silent wrong answer, which is
    /// the direction a mistake here should fail in.
    /// </para>
    /// </remarks>
    public string? SourceDirectory { get; init; }

    /// <summary>The document this was compiled from, for hashing and round-trip.</summary>
    public required ModelDocument Source { get; init; }

    /// <summary>Ion mass, in kilograms.</summary>
    public required double MassSi { get; init; }

    /// <summary>Ion charge, in coulombs. Signed.</summary>
    public required double ChargeSi { get; init; }

    /// <summary>Starting position, in meters.</summary>
    public required Vec3 SourcePosition { get; init; }

    /// <summary>Direction of travel, normalized.</summary>
    public required Vec3 SourceDirection { get; init; }

    /// <summary>Accelerating potential, in volts.</summary>
    public required double AccelerationPotentialSi { get; init; }

    /// <summary>Fractional offset from nominal energy.</summary>
    public required double EnergyFraction { get; init; }

    /// <summary>The field elements, superposed.</summary>
    public required IReadOnlyList<CompiledField> Fields { get; init; }

    /// <summary>A point on the detector plane, in meters.</summary>
    public required Vec3 DetectorPoint { get; init; }

    /// <summary>The detector plane normal, pointing back into the flight volume.</summary>
    public required Vec3 DetectorNormal { get; init; }

    /// <summary>
    /// The detector's radius about <see cref="DetectorPoint"/>, in meters, or null where
    /// the document declares none and the whole plane collects.
    /// </summary>
    public double? DetectorRadiusSi { get; init; }

    /// <summary>The name the detector's own plane goes by wherever arrivals are itemized.</summary>
    public const string DetectorPlaneName = "the detector plane";

    /// <summary>
    /// Further detector planes, beside the one <see cref="DetectorPoint"/> and
    /// <see cref="DetectorNormal"/> declare. Empty where the document declares none.
    /// </summary>
    public IReadOnlyList<CompiledDetectorPlane> FurtherDetectorPlanes { get; init; } = [];

    /// <summary>
    /// Planes ions are recorded at as they cross, without being stopped. Empty where the
    /// document declares none.
    /// </summary>
    public IReadOnlyList<CompiledRecordingPlane> RecordingPlanes { get; init; } = [];

    /// <summary>
    /// The surface that ends a flight, as one number: positive while the ion is on the
    /// flight side of every detector plane, and zero or below once it has crossed one.
    /// </summary>
    /// <param name="position">A position, in meters.</param>
    /// <returns>
    /// The least of the signed distances to the detector planes, each measured along its
    /// own normal. With no further plane this is exactly the signed distance to the one
    /// plane, the expression every flight used before there could be more.
    /// </returns>
    /// <remarks>
    /// The least of several is still one continuous function whose sign changes where the
    /// ion first crosses any plane, which is all an integrator that bisects on the sign
    /// needs. Along a straight line each distance is linear, so the set where the least is
    /// not positive is one interval: there is one first crossing and a bisection finds it.
    /// </remarks>
    public double DetectorSignedDistance(Vec3 position)
    {
        var least = Vec3.Dot(position - DetectorPoint, DetectorNormal);

        foreach (var plane in FurtherDetectorPlanes)
        {
            least = Math.Min(least, Vec3.Dot(position - plane.Point, plane.Normal));
        }

        return least;
    }

    /// <summary>
    /// Which detector plane a flight that stopped at a position stopped on.
    /// </summary>
    /// <param name="position">Where the flight ended on <see cref="DetectorSignedDistance"/>.</param>
    /// <returns>
    /// The further plane the position lies on, or null for the plane the detector always
    /// has. Where the position lies on two at once the one declared first is given, the
    /// detector's own plane before any further one.
    /// </returns>
    /// <remarks>
    /// A flight ends where the least signed distance reaches zero, so the plane it ended
    /// on is the one whose distance is least there: every other plane is still ahead.
    /// </remarks>
    public CompiledDetectorPlane? DetectorPlaneAt(Vec3 position)
    {
        var least = Vec3.Dot(position - DetectorPoint, DetectorNormal);
        CompiledDetectorPlane? at = null;

        foreach (var plane in FurtherDetectorPlanes)
        {
            var distance = Vec3.Dot(position - plane.Point, plane.Normal);

            if (distance < least)
            {
                least = distance;
                at = plane;
            }
        }

        return at;
    }

    /// <summary>
    /// How far a point is from the point of the detector plane it lies on, measured in that
    /// plane, in meters.
    /// </summary>
    /// <param name="position">A position, normally where an ion crossed a detector plane.</param>
    /// <returns>The length of the offset with its component along the normal removed.</returns>
    public double DetectorOffset(Vec3 position)
    {
        var plane = DetectorPlaneAt(position);
        var offset = position - (plane?.Point ?? DetectorPoint);
        var normal = plane?.Normal ?? DetectorNormal;
        var squared = normal.LengthSquared;

        if (squared > 0.0)
        {
            offset -= normal * (Vec3.Dot(offset, normal) / squared);
        }

        return offset.Length;
    }

    /// <summary>
    /// Whether an ion that crossed a detector plane at a position landed on that plane's
    /// detector. Always true where the plane declares no radius.
    /// </summary>
    /// <param name="position">Where the ion crossed the plane.</param>
    /// <returns>False only when the plane declares a radius and the crossing lies outside it.</returns>
    /// <remarks>
    /// The one place the question is answered, so that every consumer that counts
    /// arrivals - a run, a figure of merit, a sequenced leg, a comparison - counts the
    /// same ions.
    /// </remarks>
    public bool IsOnDetector(Vec3 position)
    {
        var radius = DetectorPlaneAt(position) is { } plane ? plane.RadiusSi : DetectorRadiusSi;
        return radius is not { } limit || DetectorOffset(position) <= limit;
    }

    /// <summary>
    /// The names of the electrodes that are detectors too: an ion that strikes one has arrived.
    /// Expanded, so a repeated electrode's copies are each listed. Empty where none is declared.
    /// </summary>
    public IReadOnlySet<string> Collectors { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether a strike on the named surface is an arrival.</summary>
    /// <param name="surface">The surface an ion struck, or null where it struck none.</param>
    /// <returns>True when the model declares that electrode a collector.</returns>
    public bool IsCollector(string? surface) => surface is not null && Collectors.Contains(surface);

    /// <summary>Transport mode.</summary>
    public required string TransportMode { get; init; }

    /// <summary>
    /// The instrument's timeline, with the mode each phase runs in. Empty when the
    /// model declares no sequence.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="TransportMode"/> is the model's own, and a phase that names none keeps
    /// it - the same rule a phase's parameter overrides follow. So a model with no
    /// sequence, and one whose every phase runs in the declared mode, are the same run.
    /// </para>
    /// <para>
    /// A phase boundary where the mode <em>changes</em> is SEQ-1's subject: the packet
    /// has to be converted from one description to the other, and the conversion is
    /// lossy in one direction and inventive in the other.
    /// </para>
    /// </remarks>
    public IReadOnlyList<CompiledPhase> Phases { get; init; } = [];

    /// <summary>
    /// Where the timeline is declared in the document - <c>/sequence</c>, or an element's
    /// <c>stages</c> - so that an error about one phase can name it by its index there.
    /// </summary>
    /// <remarks>
    /// A phase's name need not be unique, so the name alone is not an offending path (AGT-3).
    /// </remarks>
    public string TimelinePath { get; init; } = "/sequence";

    /// <summary>Whether the timeline changes transport mode at any boundary.</summary>
    /// <remarks>
    /// Distinct from having a sequence at all. A trap that holds and then extracts,
    /// both in the trajectory description, is sequenced and needs no conversion; only a
    /// boundary where the mode differs does.
    /// </remarks>
    public bool ChangesTransportMode =>
        Phases.Count > 1
        && Phases.Zip(Phases.Skip(1)).Any(
            pair => !string.Equals(pair.First.Mode, pair.Second.Mode, StringComparison.Ordinal));

    /// <summary>
    /// Every transport mode this run uses: the model's own and every phase's.
    /// </summary>
    /// <remarks>
    /// A phase that names no mode keeps the model's, which the compile has already
    /// resolved, so the model's mode is always in the set. What this adds is the modes a
    /// sequence introduces - the same set the validator gathers to make "the diffusive mode
    /// needs a gas" a statement about the run rather than about one declaration in it.
    /// </remarks>
    public IReadOnlySet<string> Modes =>
        new HashSet<string>(
            Phases.Select(p => p.Mode).Append(TransportMode), StringComparer.Ordinal);

    /// <summary>
    /// Whether the run has to be walked phase by phase rather than flown in one mode.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The question the run fork actually needs, which is not
    /// <see cref="ChangesTransportMode"/>.</b> That one asks whether two <em>adjacent</em>
    /// phases differ, and needs at least two phases to ask it - so a single diffusive phase
    /// on a model declaring `trajectory`, or a sequence every phase of which declares
    /// `diffusion` on such a model, is not a change by that reading. Routing on it sent
    /// those down the trajectory path and ignored the timeline outright: the model asked for
    /// a density and got a single-ion flight, exit 0, with nothing saying the sequence had
    /// been skipped.
    /// </para>
    /// <para>
    /// <b>Any diffusive phase forces it</b>, because the trajectory path cannot step a
    /// density - there is no ambiguity to trade off, only a description the other path does
    /// not implement. A sequence that is trajectory throughout deliberately does NOT force
    /// it: the integrator asks the field for the instant it is at, so a trap that holds and
    /// then extracts is already correct there, and sending it through the sequenced path
    /// would swap a working route for a new one to no purpose.
    /// </para>
    /// </remarks>
    public bool NeedsSequencedTransport =>
        Phases.Count > 0
        && (ChangesTransportMode
            || Modes.Contains("diffusion"));

    /// <summary>Relative tolerance for the integrator.</summary>
    public required double RelativeTolerance { get; init; }

    /// <summary>Flight-time ceiling, in seconds.</summary>
    public required double MaximumFlightTimeSi { get; init; }

    /// <summary>Trajectory sampling interval, in seconds.</summary>
    public required double SampleIntervalSi { get; init; }

    /// <summary>The background gas; vacuum when none is declared.</summary>
    public CompiledGas Gas { get; init; } = CompiledGas.Vacuum;

    /// <summary>Ion mobility, for the diffusive mode. Null when none applies.</summary>
    public CompiledMobility? Mobility { get; init; }

    /// <summary>
    /// The ion populations, where the model declared a mixture; empty where it declared one ion.
    /// </summary>
    /// <remarks>
    /// Empty rather than a list of one for the single-ion case, so that "is this a mixture" is a
    /// question with one answer. A caller wanting the ion regardless asks
    /// <see cref="MassSi"/>/<see cref="ChargeSi"/>, which a mixture leaves at the first
    /// population's values - enough for the diagnostics that need <em>an</em> ion, and never
    /// enough to be mistaken for all of them.
    /// </remarks>
    public IReadOnlyList<CompiledSpecies> Species { get; init; } = [];

    /// <summary>Whether the model describes several ion populations at once.</summary>
    public bool IsMixture => Species.Count > 1;

    /// <summary>
    /// Whether this is a mixture whose run steps no density, so each species is flown as
    /// trajectories through the one field.
    /// </summary>
    /// <remarks>
    /// <see cref="MassSi"/> and <see cref="ChargeSi"/> are then the first species' alone, and a
    /// consumer that flies "the" ion would fly that one and say nothing; see
    /// <see cref="ForSpecies"/>, which is how each is flown.
    /// </remarks>
    public bool IsFlownMixture => IsMixture && !Modes.Contains("diffusion");

    /// <summary>This model with one of its species as its only ion.</summary>
    /// <param name="index">Which species, by its place in <see cref="Species"/>.</param>
    /// <returns>A model that is not a mixture and flies that species.</returns>
    /// <exception cref="ArgumentOutOfRangeException">No such species.</exception>
    public CompiledModel ForSpecies(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Species.Count);

        var one = this with { MassSi = Species[index].MassSi, ChargeSi = Species[index].ChargeSi, Species = [] };

        // A species that declares a source of its own starts from it and takes nothing from
        // the model's. Swapped here, so that everything downstream reads the one set of
        // source fields it always read and learns nothing about there being several.
        if (Species[index].Source is { } own)
        {
            one = one with
            {
                SourcePosition = own.Position,
                SourceDirection = own.Direction,
                AccelerationPotentialSi = own.AccelerationPotentialSi,
                EnergyFraction = own.EnergyFraction,
                Cloud = own.Cloud,
            };
        }

        // How many ions a species is belongs to the species, so its cloud stands for that many. Left at the
        // source's it stood for one ion a trajectory, and a packet declared too dense to fly apart said nothing.
        if (Species[index].DeclaredPopulation is { } ions)
        {
            one = one with { Cloud = one.Cloud with { Population = (int)Math.Min(Math.Round(ions), int.MaxValue) } };
        }

        // A recording gives speeds, and the potential that stands for one depends on which
        // ion has it.
        return one.Cloud.Recorded is { } recorded
            ? one with { AccelerationPotentialSi = recorded.MeanPotential(one.MassSi, one.ChargeSi) }
            : one;
    }

    /// <summary>The electrode a point is inside, by name, or null where it is in the open.</summary>
    /// <param name="point">The point, in meters.</param>
    /// <returns>The first solid electrode, in the order declared, that holds the point.</returns>
    /// <remarks>
    /// Of the shapes as they are declared: arithmetic on the document, with nothing solved. In
    /// an axisymmetric solve an electrode is a ring, so it is asked at the point's radius. An
    /// ideal grid stops nothing and is passed over.
    /// </remarks>
    public string? ConductorAt(Vec3 point)
    {
        foreach (var element in Fields)
        {
            if (element.Solve is { } plane)
            {
                var y = plane.Symmetry == SolveSymmetry.Cylindrical
                    ? Math.Sqrt((point.Y * point.Y) + (point.Z * point.Z))
                    : point.Y;

                foreach (var electrode in plane.Electrodes)
                {
                    if (!electrode.Transparent && electrode.Contains(point.X, y))
                    {
                        return electrode.Name;
                    }
                }
            }

            foreach (var electrode in element.Solve3D?.Electrodes ?? [])
            {
                if (!electrode.Transparent && electrode.Contains(point.X, point.Y, point.Z))
                {
                    return electrode.Name;
                }
            }
        }

        return null;
    }

    /// <summary>How many of the ions this model starts from a recording begin inside an electrode.</summary>
    /// <returns>The count, and the electrode the first of them is in; zero and null with no recording.</returns>
    public (int Count, string? First) RecordedInMetal()
    {
        var count = 0;
        string? first = null;

        for (var ion = 0; ion < (Cloud.Recorded?.Count ?? 0); ion++)
        {
            if (ConductorAt(Cloud.Recorded!.PositionOf(ion)) is { } name)
            {
                count++;
                first ??= name;
            }
        }

        return (count, first);
    }

    /// <summary>The density grid, for the diffusive mode. Null when none applies.</summary>
    public CompiledDensityGrid? DensityGrid { get; init; }

    /// <summary>
    /// The resolved parameter surface this model was compiled from. What a sweep
    /// perturbs and an optimizer searches.
    /// </summary>
    public required ParameterSurface Parameters { get; init; }

    /// <summary>
    /// How wide a cloud the source launches. A single ion on the axis by default.
    /// </summary>
    public IonCloudSettings Cloud { get; init; } = new();

    /// <summary>
    /// Whether the packet's ions push on each other: <c>none</c> or <c>direct</c>.
    /// </summary>
    public string SpaceChargeMode { get; init; } = "none";

    /// <summary>Whether the mutual Coulomb force is being modeled.</summary>
    public bool ModelsSpaceCharge =>
        string.Equals(SpaceChargeMode, "direct", StringComparison.Ordinal)
        || string.Equals(SpaceChargeMode, "pic", StringComparison.Ordinal);

    /// <summary>
    /// Whether the density's own charge enters its field: the diffusive mode's method.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="ModelsSpaceCharge"/> deliberately, and neither is the
    /// general question. That property is the predicate the <em>trajectory</em> path uses to
    /// reach for a packet integrator, and a mean field has no packet to integrate: widening
    /// it to mean "space charge of any kind" would send a diffusive model down a path with no
    /// method for it. A reader wanting "does this run model charge at all" wants both.
    /// </remarks>
    public bool ModelsMeanField =>
        string.Equals(SpaceChargeMode, "meanField", StringComparison.Ordinal);

    /// <summary>
    /// The grid a particle-in-cell solve uses, or null where the method is not it.
    /// </summary>
    public CompiledSpaceChargeGrid? SpaceChargeGrid { get; init; }

    /// <summary>
    /// Whether a packet's self-field includes the charge it draws onto the electrodes of the
    /// model's volume solve.
    /// </summary>
    public bool ImageCharges { get; init; }

    /// <summary>How a diffusive run advances its density in time.</summary>
    public CompiledDensityStep DensityStep { get; init; } = new("explicit", 1.0);

    /// <summary>The ion's launch speed, in meters per second.</summary>
    /// <returns>The speed after acceleration, including the energy offset.</returns>
    /// <remarks>
    /// Derived rather than stored, so the document cannot state an energy and a
    /// velocity that disagree.
    /// </remarks>
    public double LaunchSpeedSi()
    {
        var energy = Math.Abs(ChargeSi) * Math.Abs(AccelerationPotentialSi) * (1.0 + EnergyFraction);
        return Math.Sqrt(2.0 * energy / MassSi);
    }
}

/// <summary>The kinds of field element schema v0.1 can express.</summary>
public enum CompiledFieldKind
{
    /// <summary>Empty space.</summary>
    FieldFree,

    /// <summary>A uniform field filling all space.</summary>
    Uniform,

    /// <summary>Field-free on one side of a plane, uniform and retarding on the other.</summary>
    HalfSpaceUniform,

    /// <summary>
    /// The ideal quadrupole field, driven: exactly quadrupolar by construction.
    /// </summary>
    /// <remarks>
    /// The only <em>analytic</em> driven field the format offers, and it exists for the
    /// reason the analytic tier exists at all - a closed form to check a solved geometry
    /// against. Every other driven field here is solved, so an expectation written from
    /// the ideal formula would have been asserting a modeling difference of a few
    /// percent as though it were arithmetic.
    /// </remarks>
    IdealQuadrupoleRf,

    /// <summary>
    /// A harmonic axial well superposed on a logarithmic radial one, satisfying
    /// Laplace exactly.
    /// </summary>
    /// <remarks>
    /// The field an orbital trap is built from. Named for its mathematics rather than
    /// the instrument, because architecture invariant 2 keeps device names above
    /// <c>Einzel.Library</c>.
    /// </remarks>
    QuadroLogarithmic,

    /// <summary>
    /// A field solved from a Dirichlet geometry given in the document. The element
    /// that lets a device be a template rather than a class (LIB-1).
    /// </summary>
    Solved2D,

    /// <summary>
    /// A uniform magnetic flux density, optionally bounded to a hard-edge box: the
    /// velocity-dependent half of the Lorentz force.
    /// </summary>
    /// <remarks>
    /// Named for the field rather than for any device - a sector, a Wien filter and a
    /// Penning cell are all this element beside others, which is invariant 2. It adds no
    /// electric field and no potential, and only single-ion trajectory integration honors
    /// it; every other transport path refuses a model that declares one.
    /// </remarks>
    UniformMagnetic,

    /// <summary>
    /// A magnetic flux density read from a file of samples on a regular grid, zero outside
    /// the file's box.
    /// </summary>
    /// <remarks>
    /// What a magnet's own field solver or a Hall-probe map produces. Like
    /// <see cref="UniformMagnetic"/> it adds no electric field and no potential, only
    /// single-ion trajectory integration applies it, and every other transport path refuses
    /// a model that declares one. Ask <see cref="CompiledField.IsMagnetic"/> where the
    /// question is "is this a magnet", so that a third magnetic kind is covered the day it is
    /// added.
    /// </remarks>
    ImportedMagnetic,

    /// <summary>
    /// The same as <see cref="Solved2D"/>, in three dimensions, for a device with no symmetry to exploit.
    /// </summary>
    Solved3D,
}

/// <summary>
/// One phase of the instrument's timeline, as the run sees it.
/// </summary>
/// <param name="Name">What the phase is for.</param>
/// <param name="DurationSeconds">How long it lasts.</param>
/// <param name="Mode">The transport mode it runs in.</param>
/// <param name="EndsAtSeconds">When it ends, cumulative from zero.</param>
/// <param name="Ramps">
/// The parameters this phase ramps, with where each starts and ends; empty for a phase
/// that holds.
/// </param>
/// <remarks>
/// <para>
/// The elements each carry their own per-phase states, which is what the field
/// assembly needs. This is what the <em>run</em> needs: the schedule, and the mode each
/// phase is described in.
/// </para>
/// <para>
/// A mode belongs here rather than on an element because it is a property of the run.
/// Two elements naming different modes for one instant is not something a superposition
/// can resolve, the way it resolves two fields.
/// </para>
/// <para>
/// The ramps are here for the same reason: a figure of merit read against a scan - a
/// mobility resolving power against an elution ramp - needs to know what the instrument
/// was doing at the instant an ion arrived, and the elements only know their own
/// weights. A reader that wants the ramped parameter's value at an instant interpolates
/// linearly between <see cref="CompiledRamp.Start"/> and <see cref="CompiledRamp.End"/>
/// across the phase, which is exactly what the field does.
/// </para>
/// </remarks>
public sealed record CompiledPhase(
    string Name,
    double DurationSeconds,
    string Mode,
    double EndsAtSeconds,
    IReadOnlyList<CompiledRamp> Ramps)
{
    /// <summary>When the phase at an index of a timeline begins: where the one before it ended.</summary>
    /// <param name="timeline">The phases, in order.</param>
    /// <param name="index">The phase's index in them.</param>
    /// <returns>The previous phase's end, or zero for the first.</returns>
    /// <remarks>
    /// Not the phase's end less its duration, which is that subtraction rounded and can land an
    /// ulp inside the phase before - reading the instrument there reads the wrong phase. The run
    /// starts each phase at the previous one's end, and so does everything that asks.
    /// </remarks>
    public static double StartOf(IReadOnlyList<CompiledPhase> timeline, int index)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, timeline.Count);

        return index == 0 ? 0.0 : timeline[index - 1].EndsAtSeconds;
    }

    /// <summary>When a phase of a timeline begins, found by reference, not by value.</summary>
    /// <param name="timeline">The phases, in order.</param>
    /// <param name="phase">One of them, as the timeline holds it.</param>
    /// <returns>The previous phase's end, or zero for the first.</returns>
    /// <exception cref="ArgumentException"><paramref name="phase"/> is not in the timeline.</exception>
    public static double StartOf(IReadOnlyList<CompiledPhase> timeline, CompiledPhase phase)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        for (var i = 0; i < timeline.Count; i++)
        {
            if (ReferenceEquals(timeline[i], phase))
            {
                return StartOf(timeline, i);
            }
        }

        throw new ArgumentException($"phase '{phase?.Name}' is not in the timeline", nameof(phase));
    }
}

/// <summary>One parameter a phase ramps linearly from where it stands to a declared end.</summary>
/// <param name="Parameter">The parameter's name, as the document declares it.</param>
/// <param name="Start">Its value when the phase begins, in SI.</param>
/// <param name="End">Its value when the phase ends, in SI.</param>
/// <remarks>
/// The start is whatever was in force - the phase's own <c>set</c>, or the value
/// inherited from the phase before - so a document ramping "from wherever it was" and
/// one setting the start explicitly compile to the same record.
/// </remarks>
public sealed record CompiledRamp(string Parameter, Quantity Start, Quantity End);

/// <summary>An axis-aligned box in meters, outside which a field element is silent.</summary>
/// <param name="MinX">Lower bound along x.</param>
/// <param name="MaxX">Upper bound along x.</param>
/// <param name="MinY">Lower bound along y.</param>
/// <param name="MaxY">Upper bound along y.</param>
/// <param name="MinZ">Lower bound along z.</param>
/// <param name="MaxZ">Upper bound along z.</param>
/// <param name="FringeSi">
/// Depth inside every face over which the element rises from nothing to full strength, in
/// meters; zero for a hard edge.
/// </param>
public sealed record FieldRegion(
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    double MinZ,
    double MaxZ,
    double FringeSi = 0.0)
{
    /// <summary>
    /// How much of the element applies at a point: one deep inside, nothing outside, and
    /// rising linearly through a band <see cref="FringeSi"/> deep inside every face.
    /// </summary>
    /// <param name="position">Where to evaluate, in meters.</param>
    /// <returns>A factor between zero and one.</returns>
    /// <remarks>
    /// A region with no fringe is a step, and a step in the potential at the face is what a
    /// bounded element has always cost (the <c>field.region-potential-step</c> warning). A
    /// fringe makes the potential continuous - zero at the face, the element's own a fringe
    /// inside - and gives the field there a gradient it can act through, which for a
    /// confining RF is the difference between a wall and an entrance: an ion approaching
    /// the hard edge of a pseudopotential well at any radius meets the whole well at once
    /// and is held there, while one approaching a ramp is squeezed toward the axis as the
    /// well grows under it. It stands in for the decay of a real electrode's field over
    /// about a bore radius, and is a modeling choice rather than anything solved.
    /// </remarks>
    public double Scale(in Vec3 position)
    {
        var depth = -SignedDistance(in position);

        if (depth < 0.0)
        {
            return 0.0;
        }

        return FringeSi <= 0.0 ? 1.0 : Math.Min(1.0, depth / FringeSi);
    }

    /// <summary>
    /// The gradient of <see cref="Scale"/>: zero outside and deep inside, and one over the
    /// fringe along the inward normal of the nearest face across the fringe band.
    /// </summary>
    /// <param name="position">Where to evaluate, in meters.</param>
    /// <returns>The gradient, in inverse meters.</returns>
    public Vec3 ScaleGradient(in Vec3 position)
    {
        if (FringeSi <= 0.0)
        {
            return Vec3.Zero;
        }

        var depth = -SignedDistance(in position);

        if (depth < 0.0 || depth >= FringeSi)
        {
            return Vec3.Zero;
        }

        // The depth is the distance to the nearest face, so its gradient is that face's
        // inward normal. Ties at an edge take the first axis, which is a measure-zero set.
        var toMinX = position.X - MinX;
        var toMaxX = MaxX - position.X;
        var toMinY = position.Y - MinY;
        var toMaxY = MaxY - position.Y;
        var toMinZ = position.Z - MinZ;
        var toMaxZ = MaxZ - position.Z;
        var nearest = Math.Min(Math.Min(Math.Min(toMinX, toMaxX), Math.Min(toMinY, toMaxY)), Math.Min(toMinZ, toMaxZ));
        var inward =
            nearest == toMinX ? new Vec3(1.0, 0.0, 0.0)
            : nearest == toMaxX ? new Vec3(-1.0, 0.0, 0.0)
            : nearest == toMinY ? new Vec3(0.0, 1.0, 0.0)
            : nearest == toMaxY ? new Vec3(0.0, -1.0, 0.0)
            : nearest == toMinZ ? new Vec3(0.0, 0.0, 1.0)
            : new Vec3(0.0, 0.0, -1.0);

        return inward * (1.0 / FringeSi);
    }

    /// <summary>Signed distance to the boundary: negative inside, positive outside.</summary>
    /// <param name="position">Where to evaluate, in meters.</param>
    /// <returns>The signed distance in meters.</returns>
    /// <remarks>
    /// The exact box distance rather than a cheaper approximation, because the
    /// integrator finds the boundary by bracketing this function's zero and lands on it:
    /// a distance that is only right near the faces would put the landing in the wrong
    /// place near an edge.
    /// </remarks>
    public double SignedDistance(in Vec3 position)
    {
        var dx = Math.Max(MinX - position.X, position.X - MaxX);
        var dy = Math.Max(MinY - position.Y, position.Y - MaxY);
        var dz = Math.Max(MinZ - position.Z, position.Z - MaxZ);

        // Outside along at least one axis: the distance is the length of the positive
        // part, which is exact at faces, edges and corners alike.
        if (dx > 0.0 || dy > 0.0 || dz > 0.0)
        {
            var ox = Math.Max(dx, 0.0);
            var oy = Math.Max(dy, 0.0);
            var oz = Math.Max(dz, 0.0);

            return Math.Sqrt((ox * ox) + (oy * oy) + (oz * oz));
        }

        // Inside: the least distance to any face, negative.
        return Math.Max(dx, Math.Max(dy, dz));
    }

    /// <summary>Whether a point is inside, boundary included.</summary>
    /// <param name="position">Where to test, in meters.</param>
    /// <returns>True when the point is within the box.</returns>
    public bool Contains(in Vec3 position) => SignedDistance(in position) <= 0.0;
}


/// <summary>A validated field element, in SI.</summary>
public sealed record CompiledField
{
    /// <summary>Which kind of element this is.</summary>
    public required CompiledFieldKind Kind { get; init; }

    /// <summary>Steady potential on the x pair, in volts. The y pair takes its negative.</summary>
    public double DirectPotentialSi { get; init; }

    /// <summary>Zero-to-peak drive amplitude on the x pair, in volts.</summary>
    public double DriveAmplitudeSi { get; init; }

    /// <summary>Drive frequency, in hertz.</summary>
    public double DriveFrequencySi { get; init; }

    /// <summary>Axis to nearest electrode surface, in meters.</summary>
    public double InscribedRadiusSi { get; init; }

    /// <summary>
    /// Ideal quadrupole only: the axis the field is invariant along. Z unless declared,
    /// which keeps every document written before the attribute existed bit-identical.
    /// </summary>
    public CylinderAxis Axis { get; init; } = CylinderAxis.Z;

    /// <summary>Axial potential curvature, in volts per meter squared.</summary>
    /// <remarks>
    /// The one number an orbital analyzer's frequency comes from: the axial motion is
    /// <c>m z'' = -q k z</c>, so <c>omega = sqrt(q k / m)</c> and nothing else enters.
    /// </remarks>
    public double CurvatureSi { get; init; }

    /// <summary>The radius at which the radial field vanishes, in meters.</summary>
    public double CharacteristicRadiusSi { get; init; }

    /// <summary>Where the axial well is centered, on the axis of symmetry.</summary>
    public Vec3 Center { get; init; }

    /// <summary>
    /// A box outside which this element contributes nothing, in meters. Null when the
    /// element is unbounded, which is what an analytic field is by default.
    /// </summary>
    public FieldRegion? Region { get; init; }

    /// <summary>
    /// This element as it stands during each phase of the instrument's timeline, when
    /// the timeline changes it. Empty otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>For the analytic kinds, which have nowhere else to put a phase.</b> A solved
    /// geometry carries its phases in <see cref="CompiledSolvedField.Stages"/>, because
    /// there a phase re-weights channels that are already solved. An analytic element has
    /// no channels: a phase simply gives it different numbers, so it needs a whole
    /// compiled copy per phase.
    /// </para>
    /// <para>
    /// <b>Empty when the timeline does not reach this element</b>, which is a real
    /// distinction rather than an optimization. An element whose expressions do not
    /// depend on any parameter a phase sets is genuinely static, and wrapping it in a
    /// switch would give the assembly extra switch instants to land on and make a
    /// static element answer a time-varying interface for no reason.
    /// </para>
    /// </remarks>
    public IReadOnlyList<CompiledField> Phases { get; init; } = [];

    /// <summary>
    /// The instant each phase ends, cumulative from zero. Empty when there is no
    /// timeline, and otherwise one entry per phase.
    /// </summary>
    public IReadOnlyList<double> PhaseBoundariesSeconds { get; init; } = [];

    /// <summary>Uniform only: the field vector, in volts per meter.</summary>
    public Vec3 Field { get; init; }

    /// <summary>Uniform magnetic only: the flux density B, in tesla.</summary>
    public Vec3 FluxDensity { get; init; }

    /// <summary>Imported magnetic only: the sampled flux density, in the file's own frame.</summary>
    public ImportedFluxDensity? ImportedFlux { get; init; }

    /// <summary>Imported magnetic only: where the file's origin is put, in meters.</summary>
    public Vec3 ImportedOffset { get; init; }

    /// <summary>
    /// Whether this element is a magnetic field: one that adds a <c>q v x B</c> force and no
    /// electric field.
    /// </summary>
    /// <remarks>
    /// The one question every refusal and every special case for a magnet asks. While there
    /// was one magnetic kind each asked for it by name, and a second kind would have been
    /// flown as though absent by every site that was not found and widened.
    /// </remarks>
    public bool IsMagnetic => Kind is CompiledFieldKind.UniformMagnetic or CompiledFieldKind.ImportedMagnetic;

    /// <summary>
    /// Whether this element can turn an ion: a magnet whose flux density is not zero
    /// everywhere.
    /// </summary>
    public bool TurnsAnIon => Kind switch
    {
        CompiledFieldKind.UniformMagnetic => FluxDensity.LengthSquared > 0.0,
        CompiledFieldKind.ImportedMagnetic => ImportedFlux is { PeakTesla: > 0.0 },
        _ => false,
    };

    /// <summary>Half-space only: a point on the boundary plane, in meters.</summary>
    public Vec3 PlanePoint { get; init; }

    /// <summary>Half-space only: unit normal pointing into the field region.</summary>
    public Vec3 InwardNormal { get; init; }

    /// <summary>Half-space only: potential gradient inside the region, in volts per meter.</summary>
    public double PotentialGradientSi { get; init; }

    /// <summary>Half-space only: the turning depth the gradient was derived from, in meters.</summary>
    public double TurningDepthSi { get; init; }

    /// <summary>Solved-3D only: the geometry to solve.</summary>
    public CompiledSolvedField3D? Solve3D { get; init; }

    /// <summary>Solved only: the geometry to solve.</summary>
    public CompiledSolvedField? Solve { get; init; }
}

/// <summary>
/// The background gas, compiled to SI.
/// </summary>
/// <remarks>
/// Lives in Einzel.Core because the model format declares it and validation has to
/// check it; the collision machinery that consumes it lives in Einzel.Transport,
/// which is where an <c>ITransportMode</c> implementation belongs.
/// </remarks>
public sealed record CompiledGas
{
    /// <summary>No gas at all.</summary>
    public static CompiledGas Vacuum { get; } = new();

    /// <summary><c>none</c>, <c>hardSphere</c>, or <c>langevin</c>.</summary>
    public string Model { get; init; } = "none";

    /// <summary>Pressure, in pascals.</summary>
    public double PressureSi { get; init; }

    /// <summary>Temperature, in kelvin.</summary>
    public double TemperatureK { get; init; } = 300.0;

    /// <summary>Mass of one neutral, in kilograms.</summary>
    public double MassSi { get; init; }

    /// <summary>Collision cross section, in square meters.</summary>
    public double CrossSectionSi { get; init; }

    /// <summary>The power of the relative speed the cross section falls with; zero for a rigid sphere.</summary>
    public double CrossSectionSpeedExponent { get; init; }

    /// <summary>Polarizability volume, in cubic meters.</summary>
    public double PolarizabilitySi { get; init; }

    /// <summary>Bulk gas velocity, in meters per second.</summary>
    public Vec3 DriftVelocitySi { get; init; }

    /// <summary>
    /// Path to an imported velocity field, as declared, or null.
    /// </summary>
    /// <remarks>
    /// Carried as written rather than resolved, because resolving it needs the
    /// model file's own directory and validation does not read files. Whoever loads
    /// the model resolves it; a caller that cannot is refused rather than quietly
    /// given a gas that stands still - see <c>DiffusionRun.Execute</c>.
    /// </remarks>
    public string? VelocityFieldPath { get; init; }

    /// <summary>Which array in that file holds the velocity, or null for the first.</summary>
    public string? VelocityFieldArray { get; init; }

    /// <summary>Whether a velocity field was declared.</summary>
    public bool HasVelocityField => !string.IsNullOrWhiteSpace(VelocityFieldPath);

    /// <summary>Path to an imported pressure field, as declared, or null.</summary>
    /// <remarks>
    /// Carried as written, for the reason the velocity field's path is: resolving it
    /// needs the model file's own directory and validation does not read files.
    /// </remarks>
    public string? PressureFieldPath { get; init; }

    /// <summary>Which array in that file holds the pressure, or null for the first.</summary>
    public string? PressureFieldArray { get; init; }

    /// <summary>
    /// What one of the file's numbers is in pascals - 1 for Pa, 100 for mbar.
    /// </summary>
    /// <remarks>
    /// Resolved at validation, where the unit registry is, so that a bad unit is an
    /// AGT-3 error against the document rather than a surprise at load time. The
    /// array itself stays in whatever the file wrote.
    /// </remarks>
    public double PressureFieldScale { get; init; } = 1.0;

    /// <summary>Whether a pressure field was declared.</summary>
    public bool HasPressureField => !string.IsNullOrWhiteSpace(PressureFieldPath);

    /// <summary>Seed for the collision random stream.</summary>
    public int Seed { get; init; } = 20_240_101;

    /// <summary>Whether this gas does anything.</summary>
    public bool IsPresent => Model != "none" && PressureSi > 0.0;
}

/// <summary>Ion mobility, compiled to SI.</summary>
/// <param name="ZeroFieldSi">Zero-field mobility, in square meters per volt-second.</param>
/// <param name="Alpha">Quadratic coefficient of the reduced-field expansion.</param>
/// <param name="ValidToTownsend">The reduced field the expansion was fitted to.</param>
/// <param name="Derived">
/// Whether this was derived from a cross section rather than declared. A derived
/// value carries the cross section's uncertainty plus a first-order Chapman-Enskog
/// approximation, and TRN-1 wants the number declared, so a result computed from a
/// derived one says which it was.
/// </param>
public sealed record CompiledMobility(
    double ZeroFieldSi,
    double Alpha,
    double ValidToTownsend,
    bool Derived);

/// <summary>One ion population of a mixture, validated and in SI.</summary>
/// <param name="Name">What it is called, and what its results are reported under.</param>
/// <param name="MassSi">Mass, in kilograms.</param>
/// <param name="ChargeSi">Charge, in coulombs, signed.</param>
/// <param name="Mobility">
/// Its mobility, or a derived marker: Mason-Schamp needs the ion assembled and validation does
/// not have it, so the derivation happens where the run does. Null only for a species flown
/// as trajectories that declares none and whose gas gives none: a flight needs no mobility.
/// </param>
/// <param name="Population">How many real ions of it there are at the start.</param>
/// <param name="RateIonsPerSecond">Ions of it arriving each second as a beam, or zero.</param>
public sealed record CompiledSpecies(
    string Name,
    double MassSi,
    double ChargeSi,
    CompiledMobility? Mobility,
    double Population,
    double RateIonsPerSecond = 0.0)
{
    /// <summary>
    /// Where and how this species starts, where it declares a source of its own; null where
    /// it starts from the model's.
    /// </summary>
    public CompiledSource? Source { get; init; }

    /// <summary>
    /// The population as the document declares it, or null where it declares none. Zero is a
    /// declaration: a species that the others push and that does not push them.
    /// </summary>
    public double? DeclaredPopulation { get; init; }

    /// <summary>How many real ions a number of this species' trajectories stand for between them.</summary>
    /// <param name="trajectories">How many of it are flown.</param>
    /// <returns>The declared population, or one ion a trajectory where none is declared.</returns>
    public double IonsFor(int trajectories) => DeclaredPopulation ?? trajectories;

    /// <summary>The mobility of a species whose run steps a density, which validation requires.</summary>
    /// <exception cref="InvalidOperationException">
    /// The species has none: it belongs to a model flown as trajectories, which no density
    /// run should have been handed.
    /// </exception>
    public CompiledMobility SteppedMobility => Mobility
        ?? throw new InvalidOperationException(
            $"species '{Name}' has no mobility; one is required wherever a density is stepped");
}


/// <summary>A source, validated and in SI: what a species that declares its own starts from.</summary>
/// <param name="Position">Starting position, in meters.</param>
/// <param name="Direction">Direction of travel, normalized.</param>
/// <param name="AccelerationPotentialSi">Accelerating potential, in volts.</param>
/// <param name="EnergyFraction">Fractional offset from nominal energy.</param>
/// <param name="Cloud">The cloud it launches.</param>
public sealed record CompiledSource(
    Vec3 Position, Vec3 Direction, double AccelerationPotentialSi, double EnergyFraction, IonCloudSettings Cloud);

/// <summary>The region a density is tracked over, compiled to SI.</summary>
/// <param name="MinX">Lower x, in meters.</param>
/// <param name="MinY">Lower y, in meters.</param>
/// <param name="MaxX">Upper x, in meters.</param>
/// <param name="MaxY">Upper y, in meters.</param>
/// <param name="IntervalsX">Cells across x.</param>
/// <param name="IntervalsY">Cells across y.</param>
public sealed record CompiledDensityGrid(
    double MinX, double MinY, double MaxX, double MaxY, int IntervalsX, int IntervalsY);

/// <summary>A particle-in-cell space-charge grid, validated and in SI.</summary>
/// <param name="Nodes">Nodes across the box.</param>
/// <param name="Padding">Box half-width as a multiple of the packet's RMS radius.</param>
/// <param name="RefreshTolerance">Fractional change in RMS radius that forces a solve.</param>
public sealed record CompiledSpaceChargeGrid(int Nodes, double Padding, double RefreshTolerance);

/// <summary>A density time-stepping choice, validated.</summary>
/// <param name="Scheme"><c>explicit</c> or <c>implicit</c>.</param>
/// <param name="Gain">How many times the explicit stability limit to step.</param>
public sealed record CompiledDensityStep(string Scheme, double Gain)
{
    /// <summary>Whether the implicit scheme was asked for.</summary>
    public bool IsImplicit => string.Equals(Scheme, "implicit", StringComparison.Ordinal);
}

/// <summary>A further detector plane, validated and in SI.</summary>
/// <param name="Name">The name its arrivals and misses are reported under.</param>
/// <param name="Point">A point on the plane, in meters.</param>
/// <param name="Normal">The plane normal, pointing back into the flight volume.</param>
/// <param name="RadiusSi">The detector's radius about the point, in meters, or null where the whole plane collects.</param>
public sealed record CompiledDetectorPlane(string Name, Vec3 Point, Vec3 Normal, double? RadiusSi);

/// <summary>A plane ions are recorded at as they cross it.</summary>
/// <param name="Name">What its crossings are reported under.</param>
/// <param name="Point">A point on the plane, in meters.</param>
/// <param name="Normal">Its unit normal: a crossing along it has direction +1.</param>
public sealed record CompiledRecordingPlane(string Name, Vec3 Point, Vec3 Normal);
