using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Fields;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>The governing dimensionless numbers at one point on a path.</summary>
/// <param name="TimeUs">When, in microseconds from launch.</param>
/// <param name="PositionMm">Where, in millimeters.</param>
/// <param name="SpeedMs">How fast the ion is going there, in meters per second.</param>
/// <param name="PressureMbar">Local gas pressure, in millibar.</param>
/// <param name="MeanFreePathMm">How far the ion goes there between collisions, in millimeters.</param>
/// <param name="GasMeanFreePathMm">How far a molecule of the gas goes there before it meets another, in millimeters.</param>
/// <param name="Knudsen">The gas's own free path over the width of the space it is in.</param>
/// <param name="CollisionsPerRfCycle">
/// Expected collisions per drive cycle, or absent where the field is not driven.
/// </param>
/// <param name="ReducedFieldTd">
/// The local field over the local density, in townsend. What decides whether a low-field
/// mobility applies at all.
/// </param>
/// <param name="Violations">
/// The codes of every REG-2 warning this point earns, in descending severity.
/// </param>
public sealed record RegimeSample(
    double TimeUs,
    IReadOnlyList<double> PositionMm,
    double SpeedMs,
    double PressureMbar,
    double MeanFreePathMm,
    double GasMeanFreePathMm,
    double Knudsen,
    double? CollisionsPerRfCycle,
    double ReducedFieldTd,
    IReadOnlyList<string> Violations);

/// <summary>A stretch of path over which one thing is wrong.</summary>
/// <param name="Code">Which REG-2 warning.</param>
/// <param name="Message">What it says, from the first sample that earned it.</param>
/// <param name="Severity">How bad, as GRD-3 grades it.</param>
/// <param name="FromUs">When it starts, in microseconds.</param>
/// <param name="ToUs">When it stops.</param>
/// <param name="FromMm">Where it starts along the path, in millimeters from launch.</param>
/// <param name="ToMm">Where it stops.</param>
/// <param name="Samples">How many sampled points are inside it.</param>
/// <remarks>
/// <b>This is what the inspector is for.</b> A run's warnings say the description failed
/// somewhere; an excursion says between where and where, which is a thing to change. The
/// distinction matters most exactly where the gas is a field: a funnel whose entrance is
/// at 10 mbar and whose exit is at 0.1 mbar is in two different regimes, and a single
/// verdict for the run describes neither.
/// </remarks>
public sealed record RegimeExcursion(
    string Code,
    string Message,
    string Severity,
    double FromUs,
    double ToUs,
    double FromMm,
    double ToMm,
    int Samples);

/// <summary>The dimensionless numbers along a path, and where they go wrong.</summary>
/// <param name="ModelPath">The model, as an absolute path.</param>
/// <param name="Mode">The transport mode the model selected.</param>
/// <param name="ApertureMm">How wide the space the gas is in is, which the Knudsen number is taken against.</param>
/// <param name="Samples">The path, in flight order.</param>
/// <param name="Excursions">Where the selected description does not hold, the gravest first.</param>
/// <param name="Warnings">What applies to the run as a whole (GRD-2).</param>
public sealed record RegimeProfile(
    string ModelPath,
    string Mode,
    double ApertureMm,
    IReadOnlyList<RegimeSample> Samples,
    IReadOnlyList<RegimeExcursion> Excursions,
    IReadOnlyList<ValidityWarning> Warnings);

/// <summary>
/// REG-2's numbers along a selected path, with the violations located (§16).
/// </summary>
/// <remarks>
/// <para>
/// <b>What a run already reports, and what this adds.</b> Every run computes the governing
/// dimensionless numbers and reports them whether or not anything crosses a threshold -
/// but at the <em>worst</em> point anywhere in the gas, which is the right answer for a
/// warning and the wrong one for a person deciding what to change. §16 asks for the
/// numbers along a path so that "outside validity" becomes "outside validity between 12
/// and 31 millimeters".
/// </para>
/// <para>
/// <b>The thresholds are not restated here.</b> Each sample is handed to the same
/// <c>RegimeDiagnostics.ForTrajectoryMode</c> a run uses, so a boundary that moves moves once. A
/// second copy of "above 1e-2 mbar trajectory integration is the wrong description" would
/// be a second thing to keep in step with spec figure 4.
/// </para>
/// </remarks>
public static class RegimeCommand
{
    /// <summary>Walks a model's path and reports the regime at each step.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="samples">How many points along the path.</param>
    /// <param name="announce">
    /// Told what the walk is doing as it does it - that it is solving the field, that it is
    /// flying the path, that the path is flown - or null. A walk is the length of a run, and
    /// the solve is the longest silent stretch of one.
    /// </param>
    /// <param name="stopping">
    /// Watched for a request to give up. See the remarks for where it is heard.
    /// </param>
    /// <returns>The profile.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Fewer than two samples.</exception>
    /// <exception cref="EinzelException">The model does not validate.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="stopping"/> was canceled and heard before the profile was complete.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Stopping is cooperative, and heard in three places.</b> Before anything is read;
    /// once the field is solved, before the path is flown; and at every step of the flights
    /// that find the path. The field solve is not interruptible part way, so a stop
    /// asked for during it is heard when it ends. What follows the flights is arithmetic on
    /// a recorded path - a few hundred points, milliseconds - and is not interrupted: by then
    /// the profile is all but made, and it is returned.
    /// </para>
    /// <para>
    /// A walk writes nothing, so a stopped one leaves nothing behind.
    /// </para>
    /// </remarks>
    public static RegimeProfile Execute(
        string modelPath,
        int samples = 128,
        Action<string>? announce = null,
        CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 2);

        // Checked here and not left to whoever started the thread: a token handed only to
        // Task.Run decides whether the work begins and is never looked at again once it has.
        // Before the model is read, so a walk already stopped does nothing at all.
        stopping.ThrowIfCancellationRequested();

        var absolute = Path.GetFullPath(modelPath);
        var model = ModelFile.Compiled(absolute);
        var warnings = new List<ValidityWarning>();

        // Which is no verdict on the gas, and is not to be told as one: a run's exit code for a regime that does not hold says that.
        if (model.IsFlownMixture)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = $"the gas is checked along the path of one ion, and the model has {model.Species.Count} kinds",
                Suggestion = "check a copy of the model with one of them as its \"ion\"; 'einzel run' judges the gas for every one of them",
            });
        }

        // THE SOLVE IS THE LONGEST SILENT STRETCH, as it is of a run, so it is announced
        // before it starts and its end is announced with how long it took.
        announce?.Invoke(
            "  solving the field, which for a large geometry is the longest single step of a walk");

        var solving = System.Diagnostics.Stopwatch.StartNew();
        var (field, built) = FieldAssembly.BuildReported(model);

        announce?.Invoke(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"  the field is solved in {solving.Elapsed.TotalSeconds:F1} s"));

        warnings.AddRange(built);

        // Resolved, not built fresh: an imported velocity or pressure field needs the
        // model's own directory, and a gas rebuilt without it reports a jet as standing
        // still - the silent drop the resolution exists to prevent.
        var gas = DeclaredFlight.GasFor(model);

        if (!gas.IsPresent)
        {
            // Every number here is a statement about a gas. In vacuum they are all
            // infinite or zero, which is true and says nothing - so the profile is empty
            // and the reason is on the record rather than left to be inferred from a
            // table of infinities.
            warnings.Add(new ValidityWarning(
                "regime.no-gas",
                "this model declares no gas, so there are no regime numbers to report: a "
                + "mean free path is unbounded and a Knudsen number infinite everywhere. "
                + "Trajectory integration is unconditionally the right description in "
                + "vacuum, which is what REG-2 exists to check and what makes the check "
                + "vacuous here",
                WarningSeverity.Provenance));

            return new RegimeProfile(absolute, model.TransportMode, 0.0, [], [], warnings);
        }

        // Asked of every mode the run uses: a trajectory model whose sequence enters a diffusive
        // phase has no path through it either.
        if (TransportModes.All.FirstOrDefault(
            m => !m.ProducesTrajectories && model.Modes.Contains(m.Name)) is { } mode)
        {
            // RND-8, asked of the mode rather than of the pressure. A density has no path,
            // so flying an ion to report the regime along would be reporting it along a
            // trajectory this model says does not exist - and the numbers would look
            // exactly as authoritative as real ones.
            warnings.Add(new ValidityWarning(
                "regime.no-trajectory",
                $"the '{mode.Name}' transport mode computes a density rather than "
                + "trajectories, so there is no path to report the regime along. The "
                + "numbers still vary in space; what is missing is the route through them",
                WarningSeverity.Provenance));

            // Whether the gas is thick enough for one needs no path.
            if (DiffusionRun.TooThin(gas) is { } thin)
            {
                warnings.Add(thin);
            }

            return new RegimeProfile(absolute, model.TransportMode, 0.0, [], [], warnings);
        }

        // Between the solve and the flight: the first place a stop asked for while the field
        // was being solved can be heard. Asked before the flight is announced, so nobody is
        // told of a flight that was never begun.
        stopping.ThrowIfCancellationRequested();

        announce?.Invoke("  flying the path through the gas");

        // The flights ask at every step, through the detector's own stop function - see
        // Stoppable - and their first act is to evaluate it, so a stop asked for from here
        // on is heard before the first step is taken.
        var path = Flown(model, field, gas, samples, warnings, stopping);

        announce?.Invoke(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"  the path is flown: {path.Count} points to read the regime at"));

        if (path.Count == 0)
        {
            warnings.Add(new ValidityWarning(
                "regime.no-path",
                "no trajectory was produced, so there is no path to report the regime "
                + "along. A diffusive model computes a density and has no path by "
                + "construction (RND-8)",
                WarningSeverity.Provenance));

            return new RegimeProfile(absolute, model.TransportMode, 0.0, [], [], warnings);
        }

        var species = IonSpecies.FromModel(model);
        var aperture = RunCommand.GasSpace(model, field);
        var drive = field is ITimeVaryingField driven && driven.ShortestPeriodSeconds > 0.0
            ? 1.0 / driven.ShortestPeriodSeconds
            : 0.0;

        var flight = path[^1].TimeSeconds - path[0].TimeSeconds;

        var reported = new List<RegimeSample>(path.Count);
        var traveled = 0.0;
        var distances = new List<double>(path.Count);

        for (var i = 0; i < path.Count; i++)
        {
            var sample = path[i];

            if (i > 0)
            {
                traveled += (sample.Position - path[i - 1].Position).Length;
            }

            distances.Add(traveled);

            var speed = sample.Velocity.Length;
            var here = sample.Position;

            var numbers = RegimeDiagnostics.MeasureAt(
                gas, species, gas.SpeedThroughSi(here, sample.Velocity), flight, aperture, drive, in here);

            reported.Add(new RegimeSample(
                TimeUs: sample.TimeSeconds * 1e6,
                PositionMm: [here.X * 1e3, here.Y * 1e3, here.Z * 1e3],
                SpeedMs: speed,
                PressureMbar: numbers.PressureMbar,
                MeanFreePathMm: numbers.MeanFreePathM * 1e3,
                GasMeanFreePathMm: numbers.GasMeanFreePathM * 1e3,
                Knudsen: numbers.Knudsen,
                CollisionsPerRfCycle: double.IsFinite(numbers.CollisionsPerRfCycle)
                    ? numbers.CollisionsPerRfCycle
                    : null,
                ReducedFieldTd: RegimeDiagnostics.ReducedFieldTd(
                    gas, Magnitude(field, in here, sample.TimeSeconds), in here),
                Violations: [.. RegimeDiagnostics.ForTrajectoryMode(gas, numbers).Select(w => w.Code)]));
        }

        return new RegimeProfile(
            absolute,
            model.TransportMode,
            aperture * 1e3,
            reported,
            Excursions(gas, species, path, distances, reported, flight, aperture, drive),
            warnings);
    }

    /// <summary>The stretches over which one warning holds, from the per-sample codes.</summary>
    /// <remarks>
    /// Contiguous runs rather than a count, because a warning earned at two separate
    /// places in an instrument is two problems and reporting "17 samples" would merge
    /// them. A gap of one sample ends a run - the sampling is fine enough that a genuine
    /// excursion spans several, and merging across a gap would report a stretch as bad
    /// where it is not.
    /// </remarks>
    private static IReadOnlyList<RegimeExcursion> Excursions(
        BackgroundGas gas,
        IonSpecies species,
        IReadOnlyList<TrajectorySample> path,
        List<double> distances,
        List<RegimeSample> reported,
        double flight,
        double aperture,
        double drive)
    {
        var excursions = new List<RegimeExcursion>();

        foreach (var code in reported.SelectMany(s => s.Violations).Distinct(StringComparer.Ordinal))
        {
            var start = -1;

            for (var i = 0; i <= reported.Count; i++)
            {
                var inside = i < reported.Count
                    && reported[i].Violations.Contains(code, StringComparer.Ordinal);

                if (inside && start < 0)
                {
                    start = i;
                }
                else if (!inside && start >= 0)
                {
                    var first = path[start].Position;

                    var said = RegimeDiagnostics
                        .ForTrajectoryMode(
                            gas,
                            RegimeDiagnostics.MeasureAt(
                                gas, species, gas.SpeedThroughSi(first, path[start].Velocity), flight, aperture, drive, in first))
                        .First(w => w.Code == code);

                    excursions.Add(new RegimeExcursion(
                        code,
                        said.Message,
                        said.Severity.ToString(),
                        reported[start].TimeUs,
                        reported[i - 1].TimeUs,
                        distances[start] * 1e3,
                        distances[i - 1] * 1e3,
                        i - start));

                    start = -1;
                }
            }
        }

        // The gravest first: a list is read from the top, and what makes the result no answer at all was under two remarks.
        return [.. excursions
            .OrderByDescending(e => Enum.Parse<WarningSeverity>(e.Severity))
            .ThenBy(e => e.FromUs)
            .ThenBy(e => e.Code, StringComparer.Ordinal)];
    }

    /// <summary>The field magnitude at a point, at an instant.</summary>
    /// <remarks>
    /// Asked at the ion's own instant rather than at zero. A driven field answers the
    /// time-free interface at t = 0 without failing, which is how a section, a solve
    /// report, a summed field and a diffusive run have each ended up describing an
    /// arbitrary moment of an RF cycle - and a reduced field read at the top of the cycle
    /// would overstate E/N by the crest factor everywhere.
    /// </remarks>
    private static double Magnitude(IElectrostaticField field, in Vec3 point, double atSeconds) =>
        field is ITimeVaryingField driven
            ? driven.ElectricFieldAt(in point, atSeconds).Length
            : field.ElectricFieldAt(in point).Length;

    /// <summary>Flies the nominal ion through its own gas and samples the path.</summary>
    /// <remarks>
    /// <para>
    /// <b>Through the gas, not through a vacuum.</b> The first version of this attached no
    /// collision sampler, so a model declaring a pressure was flown as though it declared
    /// none - and then the gas numbers were reported along that vacuum path. Where the gas
    /// changes the route, which is the only place this view is worth opening, the route
    /// would have been wrong. The same silent substitution a run's own comment warns
    /// against, and the second time a declared gas has taken no part in something.
    /// </para>
    /// <para>
    /// A sampler per integration, because it carries the random state: sharing one between
    /// the scout and the resample would make the second flight continue the first one's
    /// draw sequence rather than repeat it.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<TrajectorySample> Flown(
        CompiledModel model,
        IElectrostaticField field,
        BackgroundGas gas,
        int samples,
        List<ValidityWarning> warnings,
        CancellationToken stopping)
    {
        var species = IonSpecies.FromModel(model);

        var detector = Stoppable(DetectorSurface.Of(model), stopping);

        var settings = DeclaredFlight.Settings(model);

        var launch = DeclaredFlight.Launch(model);

        // Scouted at the model's own cadence to learn how long the flight is, then flown
        // again at a cadence chosen from it - the pair of flights the section renderer and
        // the viewport use, and now literally the same one (RecordedFlight). This copy
        // sized its recorder at four points per sample, which a collisional flight fills
        // part way along: the path through the corpus's gas-flow example ended 243 mm
        // into a meter, and the regime was reported along that quarter as though it were
        // the flight.
        var ceiling = 4 * samples;

        var flown = DeclaredFlight.Record(
            model, gas, species, field, settings, detector, in launch, 0, 0.0, samples, ceiling);

        // What the collision stream said about its own quality, as a run would say it: the
        // profile is reported along this flight, so the flight's caveats are the profile's.
        warnings.AddRange(flown.CollisionWarnings);

        if (flown.Scout.Count < 2)
        {
            return [];
        }

        // Thinned evenly to the points a profile carries, first and last kept, so the
        // profile covers the whole flight however many collisions it has - and said so,
        // because a regime number is measured at the kept points only, and the dropped
        // ones may hold where it was worst (GRD-12, as the viewport says it).
        var recorded = flown.Fine ?? flown.Scout;

        if (recorded.Count > ceiling)
        {
            warnings.Add(new ValidityWarning(
                "regime.path-thinned",
                $"the flight recorded {recorded.Count} points and the profile carries {ceiling}, "
                + "so it was thinned evenly by index, first and last kept. The regime numbers "
                + "are measured at the kept points only; a point between them, at a collision "
                + "the profile did not keep, may be where a number was worst. Ask for more "
                + "samples to keep more of them",
                WarningSeverity.Provenance));
        }

        return RecordedFlight.Thin(recorded, ceiling);
    }

    /// <summary>
    /// The detector's stop function, asking first whether anybody still wants the flight.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The one question the integrator asks its caller at every step.</b> A flight takes no
    /// token and reports to nobody, but it evaluates its stop function as each step ends to
    /// see whether the ion has reached the detector - so that is where a walk in flight can
    /// be told to give up, for the reason a watched run is told where its transport asks
    /// whether a frame is wanted. The flight is where a walk spends its time once the field
    /// is solved: in a gas the integrator stops at every collision.
    /// </para>
    /// <para>
    /// Thrown rather than answered. Answering "arrived" would end the flight with a path that
    /// stops short and a profile reported along it as though it were the flight - the defect
    /// this command has already had once, from an undersized recorder. The exception abandons
    /// the flight whole; the integrator keeps no state outside the call, so there is nothing
    /// to put back.
    /// </para>
    /// <para>
    /// The detector itself where there is no token to hear, so a walk nobody can stop is the
    /// walk it was, to the bit.
    /// </para>
    /// </remarks>
    private static TrajectoryStopFunction Stoppable(
        TrajectoryStopFunction detector, CancellationToken stopping) =>
        stopping.CanBeCanceled
            ? (in PhaseState state) =>
            {
                stopping.ThrowIfCancellationRequested();

                return detector(in state);
            }
            : detector;
}
