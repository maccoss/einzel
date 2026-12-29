using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Transport;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>
/// Decides, for every ion that crossed the detector plane, whether it arrived - and keeps
/// count of the ones an unbounded plane counted although they had left the instrument.
/// </summary>
/// <remarks>
/// <para>
/// The integrator stops an ion at the detector <em>plane</em>, which has no edge. Whether
/// that crossing is an arrival is a question about the detector, and it is asked here so
/// that every consumer that counts arrivals asks it the same way: a run, a figure of merit,
/// a sequenced leg and a mode comparison used to each compare the outcome with
/// <see cref="TrajectoryOutcome.StopConditionMet"/> on their own.
/// </para>
/// <para>
/// <b>With a radius declared</b> (<c>/detector/radius</c>), a crossing outside it is not an
/// arrival. It is itemized under <see cref="MissedChannel"/>, as ACC-5 asks of every loss.
/// </para>
/// <para>
/// <b>With none declared nothing about the count changes</b>, so every earlier number is
/// what it was. What changes is that the silent case speaks: a counted arrival that landed
/// outside the <em>shadow</em> of the instrument is tallied, and <see cref="Warning"/>
/// says how many and how far.
/// </para>
/// <para>
/// <b>The shadow, and why it is the criterion.</b> It is the bounding box of every solved
/// domain (a mirrored half included, a cylindrical half-plane revolved, a cross-section
/// unbounded along its invariant axis, and along x as well where its extrusion is tilted), grown to hold the source and the detector point,
/// and projected onto the detector plane along its normal. An unbounded analytic field is
/// instrument everywhere along the axes it can push an ion, so the box is open along those
/// (see <see cref="Pushes"/>). A crossing is outside when the
/// line through it along the normal misses that box. The alternative considered was "farther
/// from the detector point than some multiple of the instrument's size", which needs a
/// multiple, and any multiple is wrong for some instrument: a detector well off the axis of
/// a long analyzer, or a wide one behind a narrow lens. The shadow needs no constant and
/// says something exact - nothing the document solves lies upstream of that landing
/// point, so the ion reached it by leaving the solved geometry through its side or by
/// spreading wider than the geometry after its exit. Either way the count holds only for a
/// detector larger than the instrument in front of it. It is a
/// box and not the geometry, so it errs toward silence: an ion that leaves through a gap
/// and lands back inside the box's shadow is not noticed. A model with no solved domain
/// declares no walls at all and is never warned about.
/// </para>
/// </remarks>
internal sealed class DetectorTally
{
    /// <summary>The loss channel a crossing outside a declared radius is itemized under.</summary>
    public const string MissedChannel = "missed the detector";

    /// <summary>The outcome name such a crossing carries in a per-ion ledger.</summary>
    public const string MissedOutcome = "MissedDetector";

    /// <summary>The loss channel an ion that flew out of the instrument is itemized under.</summary>
    public const string LeftChannel = "left the instrument";

    /// <summary>The outcome name such an ion carries in a per-ion ledger.</summary>
    public const string LeftOutcome = "LeftInstrument";

    /// <summary>The code of the warning an unbounded plane earns.</summary>
    public const string BeyondCode = "detector.arrivals-beyond-instrument";

    /// <summary>The code of the note that a single flown ion missed a declared detector.</summary>
    public const string MissedCode = "detector.missed";

    /// <summary>The code of the note that a single flown ion arrived at a further detector plane.</summary>
    public const string FurtherPlaneCode = "detector.arrived-at-further-plane";

    private readonly CompiledModel _model;
    private readonly (Vec3 Min, Vec3 Max)? _box;
    private readonly Lazy<(Vec3 Min, Vec3 Max)?> _instrument;
    private readonly Dictionary<string, int> _atCollectors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _atFurtherPlanes = new(StringComparer.Ordinal);

    /// <summary>Starts a tally for one model.</summary>
    /// <param name="model">The validated model.</param>
    public DetectorTally(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;

        _instrument = new Lazy<(Vec3 Min, Vec3 Max)?>(() => InstrumentBox(model));

        // Only an unbounded plane needs the shadow: a declared radius is the extent.
        _box = model.DetectorRadiusSi is null || model.FurtherDetectorPlanes.Any(plane => plane.RadiusSi is null)
            ? _instrument.Value
            : null;
    }

    /// <summary>Whether a flight whose time ran out had flown out of the instrument, with nothing ahead of it to bring it back or to land on.</summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="struck">The surface it struck, where it struck one.</param>
    /// <param name="end">Where the ion was at the end, and how fast it was going.</param>
    /// <returns>
    /// True where it was outside the box every solved domain, the source and the detector lie in, on a straight line that does not go back
    /// into it and does not come to a detector. Never where the model solves nothing, or along an axis its fields have no end on.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Out of flight time and still held are two things.</b> An ion that leaves a trap by the slot with no detector behind it flies on for
    /// as long as the run is asked to last, and was counted with those the trap was holding: <c>confined</c> read 0.23 for a trap that held
    /// nothing, all of it ions some meters off.
    /// </para>
    /// <para>
    /// In a gas it is out all the same. A chance collision could send it back, from beyond everything the model describes, and the run says
    /// nothing of what is there.
    /// </para>
    /// </remarks>
    public bool HasLeft(TrajectoryOutcome outcome, string? struck, in PhaseState end) =>
        outcome == TrajectoryOutcome.MaximumFlightTimeReached && struck is null
        && _instrument.Value is { } box
        && !Reaches(end.Position, end.Velocity, box.Min, box.Max)
        && !ComesTo(end, _model.DetectorPoint, _model.DetectorNormal)
        && _model.FurtherDetectorPlanes.All(ComesNot(end));

    /// <summary>Whether one flight ended out of the instrument, as <see cref="HasLeft(TrajectoryOutcome, string?, in PhaseState)"/>.</summary>
    /// <param name="flight">The flight.</param>
    public bool HasLeft(TrajectoryResult flight) => HasLeft(flight.Outcome, flight.StruckSurface, flight.FinalState);

    /// <summary>What one flight's ending is called in a result: the integrator's word for it, or what the detector or the instrument makes of it.</summary>
    /// <param name="model">The model it was of.</param>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="struck">The surface it struck, where it struck one.</param>
    /// <param name="end">Where the ion was at the end, and how fast it was going.</param>
    public static string NameOf(CompiledModel model, TrajectoryOutcome outcome, string? struck, in PhaseState end)
    {
        var tally = new DetectorTally(model);

        return tally.IsMiss(outcome, end.Position) ? MissedOutcome : tally.HasLeft(outcome, struck, end) ? LeftOutcome : outcome.ToString();
    }

    private Func<CompiledDetectorPlane, bool> ComesNot(PhaseState end) => plane => !ComesTo(end, plane.Point, plane.Normal);

    // Whether a straight flight crosses a detector's plane where the detector is.
    private bool ComesTo(in PhaseState end, Vec3 point, Vec3 normal)
    {
        var closing = Vec3.Dot(end.Velocity, normal);
        var time = closing == 0.0 ? double.NaN : Vec3.Dot(point - end.Position, normal) / closing;

        return time >= 0.0 && _model.IsOnDetector(end.Position + (end.Velocity * time));
    }

    // Whether a point is in a box, or a straight line on from it comes to it.
    private static bool Reaches(Vec3 point, Vec3 velocity, Vec3 min, Vec3 max)
    {
        var near = double.NegativeInfinity;
        var far = double.PositiveInfinity;
        var speed = velocity.Length;
        var direction = speed > 0.0 ? velocity * (1.0 / speed) : Vec3.Zero;

        return !Misses(point.X, direction.X, min.X, max.X, ref near, ref far)
            && !Misses(point.Y, direction.Y, min.Y, max.Y, ref near, ref far)
            && !Misses(point.Z, direction.Z, min.Z, max.Z, ref near, ref far)
            && far >= 0.0;
    }

    /// <summary>A record of a flight that left, up to a little way outside the instrument.</summary>
    /// <param name="recorded">Where the ion was, and when.</param>
    /// <returns>The same, ending a tenth of the instrument's largest side beyond it.</returns>
    /// <remarks>What it did after is a straight line meters long, and a picture that held all of it showed the instrument as a dot.</remarks>
    public IReadOnlyList<TrajectorySample> UntilGone(IReadOnlyList<TrajectorySample> recorded)
    {
        if (_instrument.Value is not { } box)
        {
            return recorded;
        }

        var sides = new[] { box.Max.X - box.Min.X, box.Max.Y - box.Min.Y, box.Max.Z - box.Min.Z };
        var beyond = 0.1 * sides.Where(double.IsFinite).DefaultIfEmpty(0.0).Max();
        var grown = new Vec3(beyond, beyond, beyond);
        var (min, max) = (box.Min - grown, box.Max + grown);
        var last = recorded.Count - 1;

        while (last >= 0 && !Reaches(recorded[last].Position, Vec3.Zero, min, max))
        {
            last--;
        }

        if (last < 0 || last == recorded.Count - 1)
        {
            return recorded;
        }

        var (a, b) = (recorded[last], recorded[last + 1]);
        var step = b.Position - a.Position;
        var share = 1.0;

        foreach (var (at, by, low, high) in new[] { (a.Position.X, step.X, min.X, max.X), (a.Position.Y, step.Y, min.Y, max.Y), (a.Position.Z, step.Z, min.Z, max.Z) })
        {
            var wall = by > 0.0 ? high : low;

            if (by != 0.0 && double.IsFinite(wall))
            {
                share = Math.Min(share, (wall - at) / by);
            }
        }

        return
        [
            .. recorded.Take(last + 1),
            b with
            {
                Position = a.Position + (step * share),
                Velocity = a.Velocity + ((b.Velocity - a.Velocity) * share),
                TimeSeconds = a.TimeSeconds + ((b.TimeSeconds - a.TimeSeconds) * share),
            },
        ];
    }

    /// <summary>Crossings of the plane that counted as arrivals.</summary>
    public int Arrived { get; private set; }

    /// <summary>
    /// The arrivals that crossed the detector's own plane, as against striking a collector or
    /// crossing a further plane.
    /// </summary>
    public int AtPlane { get; private set; }

    /// <summary>Crossings outside a declared radius, which did not.</summary>
    public int Missed { get; private set; }

    /// <summary>Counted arrivals that landed outside the instrument's shadow.</summary>
    public int Beyond { get; private set; }

    /// <summary>
    /// The largest distance from the detector point among <see cref="Beyond"/> and
    /// <see cref="Missed"/> crossings, measured in the plane, in meters.
    /// </summary>
    public double FarthestM { get; private set; }

    /// <summary>
    /// Whether a flight that ended with this outcome at this position is an arrival.
    /// </summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="position">Where it ended.</param>
    /// <returns>
    /// True for a crossing of the plane on the detector. False for every other outcome, and
    /// for a crossing outside a declared radius - see <see cref="IsMiss"/> to tell the two
    /// apart.
    /// </returns>
    public bool Counts(TrajectoryOutcome outcome, Vec3 position) => Counts(outcome, position, null);

    /// <summary>
    /// Whether a flight is an arrival: a crossing of the plane on the detector, or a strike on
    /// an electrode the model declares a collector.
    /// </summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="position">Where it ended.</param>
    /// <param name="struck">The surface it struck, where it struck one.</param>
    /// <returns>True for an arrival at the plane or at a collector.</returns>
    public bool Counts(TrajectoryOutcome outcome, Vec3 position, string? struck)
    {
        if (outcome == TrajectoryOutcome.StruckElectrode && _model.IsCollector(struck))
        {
            Arrived++;
            _atCollectors[struck!] = _atCollectors.GetValueOrDefault(struck!) + 1;
            return true;
        }

        if (outcome != TrajectoryOutcome.StopConditionMet)
        {
            return false;
        }

        if (!_model.IsOnDetector(position))
        {
            Missed++;
            FarthestM = Math.Max(FarthestM, _model.DetectorOffset(position));
            return false;
        }

        Arrived++;

        // Which plane: the detector's own, or a further one. Each is unbounded or not on its
        // own account, and the shadow is cast along the normal of the plane crossed.
        var further = _model.DetectorPlaneAt(position);

        if (further is null)
        {
            AtPlane++;
        }
        else
        {
            _atFurtherPlanes[further.Name] = _atFurtherPlanes.GetValueOrDefault(further.Name) + 1;
        }

        var unbounded = further is null ? _model.DetectorRadiusSi is null : further.RadiusSi is null;

        if (unbounded
            && _box is { } box
            && OutsideShadow(position, further?.Normal ?? _model.DetectorNormal, box.Min, box.Max))
        {
            Beyond++;
            FarthestM = Math.Max(FarthestM, _model.DetectorOffset(position));
        }

        return true;
    }

    /// <summary>The name the detector plane goes by in an itemization of arrivals.</summary>
    public const string PlaneChannel = CompiledModel.DetectorPlaneName;

    /// <summary>
    /// Whether an arrival crossed the detector's own plane, as against a further plane or a
    /// collector: the packet whose emittance and arrival energy a run reports.
    /// </summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="position">Where it ended.</param>
    /// <returns>True for a crossing of the plane the detector always has.</returns>
    public bool IsAtOwnPlane(TrajectoryOutcome outcome, Vec3 position) =>
        outcome == TrajectoryOutcome.StopConditionMet && _model.DetectorPlaneAt(position) is null;

    /// <summary>
    /// The surface a flight ended on, for a per-ion ledger: the electrode it struck, or the
    /// further detector plane it crossed, or nothing for the detector's own plane.
    /// </summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="position">Where it ended.</param>
    /// <param name="struck">The surface the integrator reports it struck, where it struck one.</param>
    /// <returns>A name, or null.</returns>
    public string? SurfaceOf(TrajectoryOutcome outcome, Vec3 position, string? struck) =>
        struck ?? (outcome == TrajectoryOutcome.StopConditionMet ? _model.DetectorPlaneAt(position)?.Name : null);

    /// <summary>
    /// The loss channel a crossing outside a plane's declared radius is itemized under:
    /// <see cref="MissedChannel"/> for the detector's own plane, and <c>missed</c> followed by
    /// the plane's name for a further one.
    /// </summary>
    /// <param name="position">Where the ion crossed a detector plane.</param>
    /// <returns>The channel's name.</returns>
    public string MissedChannelAt(Vec3 position) =>
        _model.DetectorPlaneAt(position) is { } further ? "missed " + further.Name : MissedChannel;

    /// <summary>
    /// Where the arrivals arrived - each plane and each collector that took any, largest
    /// first - or empty where the model declares no collector and no further plane.
    /// </summary>
    public IReadOnlyList<LossChannel> ArrivedAt()
    {
        if (_model.Collectors.Count == 0 && _model.FurtherDetectorPlanes.Count == 0)
        {
            return [];
        }

        var channels = _atCollectors.Select(pair => new LossChannel(pair.Key, pair.Value)).ToList();
        channels.AddRange(_atFurtherPlanes.Select(pair => new LossChannel(pair.Key, pair.Value)));

        if (AtPlane > 0)
        {
            channels.Add(new LossChannel(PlaneChannel, AtPlane));
        }

        return [.. channels.OrderByDescending(c => c.Ions).ThenBy(c => c.Surface, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether a flight crossed the plane outside a declared radius, without counting it.
    /// </summary>
    /// <param name="outcome">How the integration ended.</param>
    /// <param name="position">Where it ended.</param>
    /// <returns>True when the ion reached the plane and missed the detector.</returns>
    public bool IsMiss(TrajectoryOutcome outcome, Vec3 position) =>
        outcome == TrajectoryOutcome.StopConditionMet && !_model.IsOnDetector(position);

    /// <summary>
    /// The warning an unbounded detector plane earns when it counted ions that had left the
    /// instrument, or null when it counted none.
    /// </summary>
    /// <returns>A warning that cannot be suppressed, naming how many and how far.</returns>
    /// <remarks>
    /// Qualified, not a validity violation: the count is exactly what the document asked
    /// for - a plane with no edge - and holds on the stated condition that the real detector
    /// is at least that large. The reader is told which condition, and what to declare.
    /// </remarks>
    public ValidityWarning? Warning() =>
        Beyond == 0
            ? null
            : new ValidityWarning(
                BeyondCode,
                $"{Beyond} of {Arrived} counted arrival(s) crossed "
                + (_model.FurtherDetectorPlanes.Count == 0 ? "the detector plane" : "a detector plane")
                + " outside the shadow of every solved domain, up to "
                + $"{(FarthestM * 1e3).ToString("G4", System.Globalization.CultureInfo.InvariantCulture)} mm "
                + (_model.FurtherDetectorPlanes.Count == 0 ? "from the detector point" : "from that plane's point")
                + ". Nothing the model solves lies upstream of where they "
                + "landed: they left the solved geometry through its side, or spread wider than it "
                + "after its exit. They count as arrived, and every figure taken from the arrivals "
                + "includes them, because the detector declares no extent and a plane has no edge. "
                + (_model.FurtherDetectorPlanes.Count == 0
                    ? "Declare /detector/radius to itemize them as a loss instead"
                    : "Declare a radius for each detector plane to itemize them as a loss instead"),
                WarningSeverity.Qualified);

    /// <summary>
    /// What the detector has to say about one flown ion: whether it missed a declared
    /// radius, and the warning that goes on its flight time either way.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <param name="outcome">How the one integration ended.</param>
    /// <param name="position">Where it ended.</param>
    /// <returns>
    /// Whether the ion crossed the plane outside the declared radius, and the warnings that
    /// earns: <see cref="MissedCode"/> for a miss, <see cref="BeyondCode"/> for an arrival
    /// an unbounded plane counted outside the instrument's shadow, otherwise none.
    /// </returns>
    /// <remarks>
    /// One function for <c>einzel run</c> and <c>einzel preview</c>, so the two cannot come
    /// to describe the same ion differently - which is how run and test came to disagree
    /// twice, each time by one of them gaining something the other did not.
    /// </remarks>
    public static (bool Missed, IReadOnlyList<ValidityWarning> Warnings) OfOneIon(
        CompiledModel model, TrajectoryOutcome outcome, Vec3 position)
    {
        var tally = new DetectorTally(model);

        var further = outcome == TrajectoryOutcome.StopConditionMet ? model.DetectorPlaneAt(position) : null;

        if (tally.Counts(outcome, position))
        {
            var earned = new List<ValidityWarning>(2);

            if (tally.Warning() is { } beyond)
            {
                earned.Add(beyond);
            }

            // One ion, and the time printed for it is the time to wherever it ended. Said,
            // because a reader of a flight time takes it to be to the detector's own plane.
            if (further is not null)
            {
                earned.Add(new ValidityWarning(
                    FurtherPlaneCode,
                    $"the ion arrived at detector plane '{further.Name}', not at the detector's own "
                    + "plane: the flight time reported is the time to that plane",
                    WarningSeverity.Qualified));
            }

            return (false, earned);
        }

        if (tally.Missed == 0)
        {
            return (false, []);
        }

        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        return (true,
        [
            new ValidityWarning(
                MissedCode,
                (further is null ? "the ion crossed the detector plane " : $"the ion crossed detector plane '{further.Name}' ")
                + $"{(tally.FarthestM * 1e3).ToString("G4", invariant)} mm "
                + (further is null ? "from the detector point" : "from its point")
                + ", outside the declared radius of "
                + $"{((further?.RadiusSi ?? model.DetectorRadiusSi)!.Value * 1e3).ToString("G4", invariant)} mm. "
                + "It did not arrive: the flight time reported is the time to the plane, and "
                + "the outcome is " + MissedOutcome,
                WarningSeverity.Qualified),
        ]);
    }

    /// <summary>Sends <see cref="Warning"/> to a sink, when there is one of each.</summary>
    /// <param name="report">Where warnings go, or null.</param>
    public void Report(Action<ValidityWarning>? report)
    {
        if (report is not null && Warning() is { } warning)
        {
            report(warning);
        }
    }

    /// <summary>
    /// The box every solved domain lies in, grown to hold the source and the detector
    /// point, or null where the model solves nothing.
    /// </summary>
    internal static (Vec3 Min, Vec3 Max)? InstrumentBox(CompiledModel model)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
        var any = false;

        void Cover(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            minX = Math.Min(minX, Math.Min(x0, x1));
            maxX = Math.Max(maxX, Math.Max(x0, x1));
            minY = Math.Min(minY, Math.Min(y0, y1));
            maxY = Math.Max(maxY, Math.Max(y0, y1));
            minZ = Math.Min(minZ, Math.Min(z0, z1));
            maxZ = Math.Max(maxZ, Math.Max(z0, z1));
        }

        foreach (var element in model.Fields)
        {
            if (element.Solve is { } plane)
            {
                any = true;

                // A cylindrical half-plane is a solid of revolution and reaches its outer
                // radius in every transverse direction. A cross-section repeats along z
                // without end, so it bounds nothing there.
                var cylindrical = plane.Symmetry == SolveSymmetry.Cylindrical;
                var radius = Math.Max(Math.Abs(plane.MinY), Math.Abs(plane.MaxY));
                var (y0, y1) = cylindrical ? (-radius, radius) : (plane.MinY, plane.MaxY);
                var (z0, z1) = cylindrical
                    ? (-radius, radius)
                    : (double.NegativeInfinity, double.PositiveInfinity);

                // A tilted cross-section is extruded along an axis turned about y, so its
                // geometry moves in x as z changes and [MinX, MaxX] no longer bounds it.
                // Unbounded in x as well is the answer that can only make the check quieter;
                // a box too small would warn about ions inside the real geometry's shadow.
                if (!cylindrical && plane.TiltHalfTurns != 0.0)
                {
                    Cover(double.NegativeInfinity, double.PositiveInfinity, y0, y1, z0, z1);
                }
                else
                {
                    Cover(plane.MinX, plane.MaxX, y0, y1, z0, z1);
                }

                if (plane.ReflectAboutX is { } mirror)
                {
                    Cover((2.0 * mirror) - plane.MaxX, (2.0 * mirror) - plane.MinX, y0, y1, z0, z1);
                }
            }

            if (element.Solve3D is { } volume)
            {
                any = true;
                Cover(volume.MinX, volume.MaxX, volume.MinY, volume.MaxY, volume.MinZ, volume.MaxZ);

                if (volume.ReflectAboutX is { } mirror)
                {
                    Cover(
                        (2.0 * mirror) - volume.MaxX, (2.0 * mirror) - volume.MinX,
                        volume.MinY, volume.MaxY, volume.MinZ, volume.MaxZ);
                }
            }
        }

        if (!any)
        {
            return null;
        }

        // A bounded analytic element is declared instrument too, and so are the two points
        // every model has. Growing the box can only make the check quieter.
        //
        // AN UNBOUNDED ANALYTIC FIELD IS INSTRUMENT EVERYWHERE along the directions it can push
        // an ion. A deflector filling all space carries the beam wherever it likes, so an ion
        // it put beyond the solved domains did not leave the instrument - and a box that ended
        // at the solved domains, or at the detector point, would call it an escapee. Each such
        // axis is left unbounded, which can only make the check quieter.
        var (openX, openY, openZ) = (false, false, false);

        foreach (var element in model.Fields)
        {
            if (element.Region is { } region)
            {
                Cover(region.MinX, region.MaxX, region.MinY, region.MaxY, region.MinZ, region.MaxZ);
                continue;
            }

            foreach (var state in element.Phases.Prepend(element))
            {
                var (x, y, z) = Pushes(state);
                openX |= x;
                openY |= y;
                openZ |= z;
            }
        }

        var source = model.SourcePosition;
        var detector = model.DetectorPoint;
        Cover(source.X, detector.X, source.Y, detector.Y, source.Z, detector.Z);

        foreach (var further in model.FurtherDetectorPlanes)
        {
            Cover(source.X, further.Point.X, source.Y, further.Point.Y, source.Z, further.Point.Z);
        }

        if (openX)
        {
            (minX, maxX) = (double.NegativeInfinity, double.PositiveInfinity);
        }

        if (openY)
        {
            (minY, maxY) = (double.NegativeInfinity, double.PositiveInfinity);
        }

        if (openZ)
        {
            (minZ, maxZ) = (double.NegativeInfinity, double.PositiveInfinity);
        }

        return (new Vec3(minX, minY, minZ), new Vec3(maxX, maxY, maxZ));
    }

    /// <summary>
    /// The axes along which an unbounded analytic element can push an ion; none for a solved
    /// element, which is bounded by its domain, or for empty space.
    /// </summary>
    internal static (bool X, bool Y, bool Z) Pushes(CompiledField field)
    {
        static bool Off(double component) => component != 0.0;

        return field.Kind switch
        {
            CompiledFieldKind.Uniform => (Off(field.Field.X), Off(field.Field.Y), Off(field.Field.Z)),
            CompiledFieldKind.HalfSpaceUniform =>
                (Off(field.InwardNormal.X), Off(field.InwardNormal.Y), Off(field.InwardNormal.Z)),

            // The force is perpendicular to B, so it has a component along an axis unless B
            // points along that axis alone.
            CompiledFieldKind.UniformMagnetic => (
                Off(field.FluxDensity.Y) || Off(field.FluxDensity.Z),
                Off(field.FluxDensity.X) || Off(field.FluxDensity.Z),
                Off(field.FluxDensity.X) || Off(field.FluxDensity.Y)),

            // A map's box is its region, which is covered as a box before this is asked; a map
            // with none, which the validator never makes, could push along any axis.
            CompiledFieldKind.ImportedMagnetic => (true, true, true),

            // Transverse to its own axis.
            CompiledFieldKind.IdealQuadrupoleRf => (
                field.Axis != CylinderAxis.X, field.Axis != CylinderAxis.Y, field.Axis != CylinderAxis.Z),

            CompiledFieldKind.QuadroLogarithmic => (true, true, true),
            CompiledFieldKind.FieldFree or CompiledFieldKind.Solved2D or CompiledFieldKind.Solved3D =>
                (false, false, false),

            // A kind added later is assumed to push everywhere, the direction that can only
            // make the check quieter.
            _ => (true, true, true),
        };
    }

    /// <summary>
    /// Whether the line through a point along a direction misses an axis-aligned box.
    /// </summary>
    /// <remarks>
    /// The slab test, over the whole line and not a ray: the box may lie on either side of
    /// the plane. The box is grown by a billionth of its own size first, so a crossing on a
    /// face of the domain - an ion that grazed a wall it was allowed to graze - is inside
    /// whichever way the last bit fell.
    /// </remarks>
    internal static bool OutsideShadow(Vec3 point, Vec3 direction, Vec3 min, Vec3 max)
    {
        var near = double.NegativeInfinity;
        var far = double.PositiveInfinity;

        return Misses(point.X, direction.X, min.X, max.X, ref near, ref far)
            || Misses(point.Y, direction.Y, min.Y, max.Y, ref near, ref far)
            || Misses(point.Z, direction.Z, min.Z, max.Z, ref near, ref far);
    }

    private static bool Misses(
        double point, double direction, double min, double max, ref double near, ref double far)
    {
        if (double.IsNegativeInfinity(min) && double.IsPositiveInfinity(max))
        {
            return false;
        }

        var slack = 1e-9 * Math.Max(max - min, Math.Max(Math.Abs(min), Math.Abs(max)));
        min -= slack;
        max += slack;

        if (Math.Abs(direction) < 1e-12)
        {
            return point < min || point > max;
        }

        var first = (min - point) / direction;
        var second = (max - point) / direction;

        near = Math.Max(near, Math.Min(first, second));
        far = Math.Min(far, Math.Max(first, second));

        return near > far;
    }
}
