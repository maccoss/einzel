using System.Globalization;
using Einzel.Analysis;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Transport;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <content>
/// The envelopes of the figures that are not a statistic of an arrival-time peak: where a ray
/// crosses the axis, how fast a held ion oscillates, what a packet occupies, and what a density did.
/// </content>
public static partial class FiguresOfMerit
{
    private sealed class SharedFlights
    {
        public CompiledModel? Model;
        public CloudFlight? Cloud;
        public IReadOnlyList<ValidityWarning> CloudWarnings = [];
        public CompiledModel? RecordedModel;
        public TrajectoryRecorder? Record;
        public IReadOnlyList<ValidityWarning> RecordWarnings = [];

        // One ion's part of a packet of several, which flying that ion's model would not give.
        public CompiledModel? PartOf;
        public CloudFlight? Part;
        public IReadOnlyList<ValidityWarning> PartWarnings = [];

        // What was found out of why figures have no value, which several of a list ask of one flight.
        public CompiledModel? SaidOf;
        public Dictionary<string, string?> Said = new(StringComparer.Ordinal);
    }

    /// <summary>A reason several figures share, worked out once where the caller shares.</summary>
    private static string? Once(CompiledModel model, string about, Func<string?> find)
    {
        if (Flights.Value is not { } shared)
        {
            return find();
        }

        if (!ReferenceEquals(shared.SaidOf, model))
        {
            (shared.SaidOf, shared.Said) = (model, new(StringComparer.Ordinal));
        }

        return shared.Said.TryGetValue(about, out var said) ? said : shared.Said[about] = find();
    }

    private static readonly AsyncLocal<SharedFlights?> Flights = new();

    /// <summary>
    /// Flies a model's cloud once, and its recorded ion once, for every figure measured in the
    /// calling flow, until disposed.
    /// </summary>
    /// <returns>What ends the sharing and lets the flights go.</returns>
    /// <remarks>
    /// A list of figures asks seven questions of one cloud and three of one ion. Every flight is
    /// drawn from the declared seed, so a second would be the first again to the bit; what a
    /// flight earned is told to each figure that reads it, as though it had flown it.
    /// </remarks>
    internal static IDisposable ShareFlightsWithin()
    {
        var before = Flights.Value;
        Flights.Value = new SharedFlights();

        return new StopSharing(before);
    }

    /// <summary>Has every figure of one ion of a packet read the flight the packet made.</summary>
    /// <param name="model">The ion's model, from <see cref="InPacket"/>, which each figure is then asked of.</param>
    /// <param name="flight">What the ion's cloud did among the others.</param>
    /// <remarks>
    /// Held apart from the cloud flown for a figure: a turn-around time flies a cloud of its own, and the ion's
    /// cloud flown again after it would be flown alone, with nothing to say so.
    /// </remarks>
    internal static void ShareTheirPart(CompiledModel model, CloudFlight flight)
    {
        var shared = Flights.Value ?? throw new InvalidOperationException("nothing is shared here");
        var earned = new List<ValidityWarning>();

        _ = Setup(model, report: earned.Add);
        (shared.PartOf, shared.Part, shared.PartWarnings) = (model, flight, [.. earned, .. flight.DetectorWarnings, .. flight.Warnings]);
    }

    private sealed class StopSharing(SharedFlights? before) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => Flights.Value = before;
    }

    /// <summary>The cloud's flight, shared where the caller shares (<see cref="ShareFlightsWithin"/>).</summary>
    private static CloudFlight SharedCloud(CompiledModel model, Action<ValidityWarning>? report)
    {
        if (Flights.Value is not { } shared || report is null)
        {
            return FlyCloud(model, report, record: null);
        }

        if (ReferenceEquals(shared.PartOf, model) && shared.Part is { } part)
        {
            Forward(shared.PartWarnings, report);

            return part;
        }

        if (!ReferenceEquals(shared.Model, model) || shared.Cloud is null)
        {
            var earned = new List<ValidityWarning>();

            (shared.Model, shared.Cloud) = (null, null);
            shared.Cloud = FlyCloud(model, earned.Add, record: null);
            (shared.Model, shared.CloudWarnings) = (model, earned);
        }

        Forward(shared.CloudWarnings, report);

        return shared.Cloud;
    }

    /// <summary>The nominal ion's recorded flight, shared where the caller shares.</summary>
    private static TrajectoryRecorder Recorded(
        CompiledModel model,
        TrajectoryRecorder recorder,
        PhaseState launch,
        IonSpecies species,
        IElectrostaticField field,
        IntegrationSettings settings,
        TrajectoryStopFunction detector,
        Func<int, Transport.Collisions.CollisionSampler>? collisions,
        Action<ValidityWarning>? report)
    {
        if (Flights.Value is not { } shared || report is null)
        {
            FlyReported(launch, species, field, settings, detector, recorder, collisions, 0, report);

            return recorder;
        }

        // One record a model: a driven one is read below its drive and a static one is not, so
        // the two cadences are never asked of the same model.
        if (!ReferenceEquals(shared.RecordedModel, model) || shared.Record is null)
        {
            var earned = new List<ValidityWarning>();

            (shared.RecordedModel, shared.Record) = (null, null);
            FlyReported(launch, species, field, settings, detector, recorder, collisions, 0, earned.Add);
            (shared.RecordedModel, shared.Record, shared.RecordWarnings) = (model, recorder, earned);
        }

        Forward(shared.RecordWarnings, report);

        return shared.Record;
    }

    /// <summary>
    /// Whether everything the model's run does is step a density, so that there is no ion for a
    /// figure of a flight to be of.
    /// </summary>
    internal static bool StepsOnlyADensity(CompiledModel model) =>
        model.Modes.All(m => string.Equals(m, "diffusion", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether any part of the model's run steps a density.</summary>
    internal static bool StepsADensity(CompiledModel model) =>
        model.Modes.Any(m => string.Equals(m, "diffusion", StringComparison.OrdinalIgnoreCase));

    /// <summary>The figures that are read off a density.</summary>
    private static readonly string[] OfADensity =
        ["transitTime", "transmission", "radialSpread", "mobilityResolvingPower"];

    /// <summary>
    /// Refuses a figure of flown ions asked of a model whose run flies none.
    /// </summary>
    /// <remarks>
    /// It used to be answered: the figure flew the model's ion through the field as though the
    /// gas it drifts in were thin, and returned the focusing coefficient, or the resolving power,
    /// of a flight that never happens in the run beside it (TRN-2).
    /// </remarks>
    private static void FliesAnIon(string figure, CompiledModel model)
    {
        if (!StepsOnlyADensity(model) || OfADensity.Contains(figure, StringComparer.Ordinal))
        {
            return;
        }

        throw new EinzelException(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = "/transport/mode",
            Constraint = $"'{figure}' is a figure of flown ions, and this model's run steps a density, "
                + "which has none",
            Suggestion = "a density has " + string.Join(", ", OfADensity.Select(f => $"'{f}'"))
                + "; or set \"transport\": { \"mode\": \"trajectory\" } where the gas is thin enough for it",
        });
    }

    /// <summary>What stands behind an interval found by asking again more finely, in words.</summary>
    private const string ToleranceMeasure = "the same ion at a tenth of the tolerance";

    /// <summary>The same for a density.</summary>
    private const string DensityMeasure = "the density's grid, against one half as fine - an estimate, not a bound";

    /// <summary>Where a figure's interval comes from, as a reader of the figure would say it.</summary>
    /// <param name="figure">Which figure.</param>
    /// <param name="evidence">What stands behind it.</param>
    /// <returns>A phrase, to stand beside the interval.</returns>
    internal static string Behind(string figure, Io.EvidenceJson evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return evidence switch
        {
            // A frequency's interval is one over the record it was read from, however many points that has.
            { Kind: "ensemble" } when figure.Contains("Frequency", StringComparison.Ordinal) =>
                "as closely as the time the ion was followed allows",
            { Kind: "ensemble", EnsembleSize: { } ions } =>
                string.Create(CultureInfo.InvariantCulture, $"from {ions:N0} ion{(ions == 1 ? string.Empty : "s")}"),

            { Kind: "convergence", Measure: DensityMeasure } => "how far it moves on a density grid half as fine",
            { Kind: "convergence", MeshResidual: not null } =>
                "how far it moves when flown more carefully and on a mesh twice as coarse",
            { Kind: "convergence", Residual: not null } => "how far it moves when flown more carefully",

            // An exact answer is compared with nothing because there is nothing to compare: it follows from what is declared.
            { Kind: "analytic", Reference: { Length: > 0 } reference } => reference,

            _ => "nothing has been compared to find how far off it is",
        };
    }

    /// <summary>
    /// Where the ray crosses the axis, with how far that moves when the flight is made ten times
    /// more careful and when the field is solved on a mesh twice as coarse.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The value is the evaluator's own, so a study, a project test and this agree to the bit.
    /// The two differences are added, as a flight time's are (<see cref="MeshUncertainty.Combine"/>):
    /// both are distances from a limit and nothing says they point different ways.
    /// </para>
    /// <para>
    /// An ion that met the gas has left the plane it was launched in and crosses no axis, so a
    /// crossing reported in a gas is that of an ion that met nothing on the way.
    /// </para>
    /// </remarks>
    private static Measured? AxisCrossingMeasured(CompiledModel model, Action<ValidityWarning> report) =>

        // A gas rules the comparison out for a flight time, whose collisions the coarser field moves.
        // An ion that has crossed the axis has met nothing, here and in the companion alike.
        PlaceMeasured(model, AxisCrossing, MeshUncertainty.Attempted(model with { Gas = CompiledGas.Vacuum }), report);

    /// <summary>Where the ions land along one axis: a cloud's middle resampled over its ions, or the one ion's place as the crossing of the axis is measured.</summary>
    private static Measured? LandingMeasured(CompiledModel model, int axis, Action<ValidityWarning> report) =>
        !model.Cloud.IsCloud ? PlaceMeasured(model, (of, told) => Landing(of, axis, told), MeshUncertainty.Attempted(model), report)
            : FacesAlong(model, axis) ? null
            : OverPacket(model, report, flight => flight.AtPlane, ions => Middle(ions, axis), "m");

    private static Measured? PlaceMeasured(
        CompiledModel model, Func<CompiledModel, Action<ValidityWarning>?, double?> place, bool onACoarserMesh, Action<ValidityWarning> report)
    {
        if (place(model, report) is not { } crossing)
        {
            return null;
        }

        if (place(model with { RelativeTolerance = model.RelativeTolerance / 10.0 }, Unheard) is not { } finer)
        {
            return null;
        }

        var value = Quantity.Si(crossing, Dimension.LengthDimension);
        var flight = Math.Max(Math.Abs(finer - crossing), Math.BitIncrement(Math.Abs(crossing)) - Math.Abs(crossing));
        var found = new List<ValidityWarning>();
        var mesh = onACoarserMesh ? Coarser(model, place, found) : null;

        return new Measured(
            value,
            UncertaintyInterval.Symmetric(
                value,
                Quantity.Si(flight + (mesh is { } other ? Math.Abs(other - crossing) : 0.0), Dimension.LengthDimension),
                mesh is null ? 1.0 : MeshUncertainty.EstimateConfidence),
            new Evidence.Convergence(ToleranceMeasure, double.NaN, FlightTimeStudy.NominalOrder, flight)
            {
                MeshResidualSi = mesh is { } coarse ? Math.Abs(coarse - crossing) : null,
                MeshMeasure = mesh is null ? null : MeshUncertainty.TwoLevelMeasure,
            },
            mesh is null ? [] : MeshUncertainty.OfTheCompanion(found).DistinctBy(w => (w.Code, w.Message)));

        // A geometry the coarser mesh cannot hold costs the figure its mesh component and never
        // the figure, as it does a flight time.
        static double? Coarser(CompiledModel declared, Func<CompiledModel, Action<ValidityWarning>?, double?> place, List<ValidityWarning> found)
        {
            try
            {
                // Beside the declared mesh's field, which is still held for the figure after this, as
                // this one is: the places along three axes are asked of the same coarser mesh.
                using var apart = FieldAssembly.ShareApart();
                var crossed = place(MeshUncertainty.Coarsened(declared), found.Add);

                return found.Exists(w => w.Severity == WarningSeverity.ValidityViolation) ? null : crossed;
            }
            catch (Exception refusal) when (refusal is EinzelException or ArgumentException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    // What a companion flight earns is about the companion. It is asked only how far the number
    // moved, and the figure's own flight has already said what is wrong with the model.
    private static void Unheard(ValidityWarning warning)
    {
    }

    /// <summary>
    /// A frequency of the motion with the width the record can locate it to, or null where the
    /// strongest line is not of an ion going to and fro.
    /// </summary>
    /// <remarks>
    /// Every record has a strongest "line". An ion flying from one end of an instrument to the other
    /// is best fitted by the slowest wave offered, and one speeding up across a gap, or going half
    /// way round a magnet, by a wave inside the band that it never completes. That
    /// is reported to a study with its warning; a list of what a run produced leaves it out,
    /// because the ion did not oscillate (<see cref="Oscillated"/>).
    /// </remarks>
    private static Measured? Frequency(SpectralPeak? line, int axis) =>
        line is not { } found
            || found.Peak.Warnings.Any(w => w.Code == "spectrum.peak-at-band-edge")
            || !Oscillated(found.Samples, axis)
            ? null
            : found.Peak;

    /// <summary>The strongest line of a motion, and the record it was read from.</summary>
    /// <param name="Peak">The line.</param>
    /// <param name="Samples">Where the ion was.</param>
    private readonly record struct SpectralPeak(Measured Peak, IReadOnlyList<TrajectorySample> Samples);

    /// <summary>A line with the record behind it, which says so where the record was cut short.</summary>
    private static SpectralPeak? Of(Measured? line, TrajectoryRecorder recorder) => line is null
        ? null
        : new SpectralPeak(
            recorder.Truncated
                ? line.WithWarning(new ValidityWarning(
                    "spectrum.record-cut",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the frequency is of the first {(recorder.Samples[^1].TimeSeconds - recorder.Samples[0].TimeSeconds) * 1e6:G4} us "
                        + $"of the flight. The record holds {recorder.Capacity:N0} points and was full before the flight ended, so what the ion "
                        + $"did after that is not in it"),
                    WarningSeverity.Qualified))
                : line,
            recorder.Samples);

    /// <summary>The least of its path an ion moves along an axis for that to be motion and not the last digit of its position.</summary>
    private const double LeastMotion = 1e-10;

    /// <summary>How far back an ion goes, of the whole distance it covers along an axis, for that to be a turn.</summary>
    private const double LeastReturn = 0.05;

    /// <summary>How many times an ion turns round in two whole cycles, begun where one turn is.</summary>
    private const int LeastTurns = 3;

    /// <summary>Whether an ion went to and fro along an axis, for two cycles or more.</summary>
    /// <param name="samples">Where it was.</param>
    /// <param name="axis">Along which axis: 0, 1 or 2.</param>
    /// <returns>True where it did.</returns>
    /// <remarks>
    /// Two cycles is what the band searched begins at, since a record holding one cannot tell an oscillation from
    /// a drift. A turn is counted once the ion has come back by a twentieth of all the ground it covers on that axis,
    /// so that the ripple a drive puts on a drift is none.
    /// </remarks>
    internal static bool Oscillated(IReadOnlyList<TrajectorySample> samples, int axis)
    {
        double At(int k) => axis switch { 0 => samples[k].Position.X, 1 => samples[k].Position.Y, _ => samples[k].Position.Z };

        var (low, high, path) = (double.PositiveInfinity, double.NegativeInfinity, 0.0);

        for (var k = 0; k < samples.Count; k++)
        {
            (low, high) = (Math.Min(low, At(k)), Math.Max(high, At(k)));
            path += k == 0 ? 0.0 : (samples[k].Position - samples[k - 1].Position).Length;
        }

        if (!(high - low > LeastMotion * path))
        {
            return false;
        }

        var back = LeastReturn * (high - low);
        var (turns, going, furthest) = (0, 0, At(0));

        for (var k = 1; k < samples.Count && turns < LeastTurns; k++)
        {
            var here = At(k);

            if (going == 0)
            {
                going = here - furthest > back ? 1 : furthest - here > back ? -1 : 0;
                furthest = going == 0 ? furthest : here;
            }
            else if ((here - furthest) * going > 0.0)
            {
                furthest = here;
            }
            else if ((furthest - here) * going > back)
            {
                (turns, going, furthest) = (turns + 1, -going, here);
            }
        }

        return turns >= LeastTurns;
    }

    /// <summary>Whether the model's field is driven, so that its motion has a secular line.</summary>
    private static bool IsDriven(CompiledModel model, Action<ValidityWarning> report) =>
        Setup(model, report: report).Field is ITimeVaryingField driven && double.IsFinite(driven.ShortestPeriodSeconds);

    /// <summary>A statistic of the packet that arrived, or of what is still flying, resampled over its ions.</summary>
    private static Measured? OverPacket(
        CompiledModel model,
        Action<ValidityWarning> report,
        Func<CloudFlight, IReadOnlyList<PhaseState>> ions,
        Func<IReadOnlyList<PhaseState>, double?> statistic,
        string siUnit) =>
        model.Cloud.IsCloud && ions(SharedCloud(model, report)) is { Count: >= 2 } several
            ? Bootstrap.Measure(several, statistic, siUnit)
            : null;

    // Null for ions that have no area of their own: fewer than three, or fewer than two of them moving along the
    // packet's way. A draw of a small packet can be of one ion over and over, and it is left out of the
    // interval, where it used to end the request.
    private static double? Occupied(IReadOnlyList<PhaseState> ions, Func<Emittance, double> area)
    {
        if (ions.Count < 3)
        {
            return null;
        }

        try
        {
            return area(Emittance.FromPacket(ions).Wider);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The fraction of a declared cloud still inside at the end, with its binomial error.</summary>
    private static Measured? ConfinedMeasured(CompiledModel model, Action<ValidityWarning> report)
    {
        if (!model.Cloud.IsCloud || model.Cloud.Ions <= 0)
        {
            return null;
        }

        var launched = model.Cloud.Ions;
        var held = (double)SharedCloud(model, report).Remaining.Count / launched;
        var value = Quantity.Number(held);

        // Floored at one ion, as a transmission's is: a trap that held all of thirty has not
        // been shown to hold all of a million. And no wider than a fraction can be.
        var error = Math.Max(Math.Sqrt(held * (1.0 - held) / launched), 1.0 / launched);

        return new Measured(
            value,
            UncertaintyInterval.Between(
                Quantity.Number(Math.Max(0.0, held - error)),
                Quantity.Number(Math.Min(1.0, held + error)),
                0.68),
            new Evidence.Ensemble(launched, Converged: launched >= 100));
    }

    private static readonly AsyncLocal<(CompiledModel Model, DiffusiveArrivals Run)?> Given = new();

    /// <summary>
    /// The figures of a density, read off a run that has been made, each with how far it moves
    /// on a grid half as fine.
    /// </summary>
    /// <param name="model">The model, whose run steps a density throughout.</param>
    /// <param name="runs">What the run gave, for each kind of ion in the order declared.</param>
    /// <param name="progress">Told before the second run is made and as it steps, or null.</param>
    /// <returns>
    /// The figures each kind has, by name, what was found of those that are left out, since a figure carries
    /// its own warnings and one with no value has nothing to carry them on (GRD-2), and why each kind has not the others.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The step a density takes follows its cells, so running again on half as many each way
    /// changes both and costs an eighth of the run or less. The difference is an estimate of the
    /// grid's error and not a bound on it, quoted at the level a flight time's mesh component is.
    /// </para>
    /// <para>
    /// Each value is the evaluator's, handed the run in place of making one of its own, so what
    /// is reported is what a project test measures.
    /// </para>
    /// </remarks>
    internal static (IReadOnlyList<IReadOnlyDictionary<string, Measured>> Figures, IReadOnlyList<ValidityWarning> Unplaced,
        IReadOnlyList<IReadOnlyDictionary<string, string>> Absent) MeasureDensity(
        CompiledModel model, IReadOnlyList<DiffusiveArrivals> runs, RunProgress? progress = null)
    {
        var unplaced = new List<ValidityWarning>();
        List<Dictionary<string, Measured>> figures = [.. runs.Select(_ => new Dictionary<string, Measured>(StringComparer.Ordinal))];

        List<Dictionary<string, string>> absent = [.. runs.Select(_ => new Dictionary<string, string>(StringComparer.Ordinal))];

        var read = Enumerable.Range(0, runs.Count)
            .SelectMany(ion => OfADensity.Select(name => (Ion: ion, Name: name, Read: ReadOff(name, OfOneIon(model, ion), runs[ion]))))
            .ToList();

        foreach (var (ion, name, (_, earned)) in read.Where(figure => figure.Read.Value is null))
        {
            LeftOut(ion, earned);

            if (WhyNone(name, OfOneIon(model, ion), earned: earned.Select(w => w.Code)) is { } why)
            {
                absent[ion][name] = why;
            }
        }

        var found = read.Where(figure => figure.Read.Value is not null).ToList();

        if (found.Count == 0)
        {
            return (figures, unplaced, absent);
        }

        var coarse = OnHalfTheGrid(model);

        if (coarse is null)
        {
            Uncompared("the density's grid has only four intervals along an axis, which is the fewest a density is stepped on");
        }
        else
        {
            progress?.Announce?.Invoke("  stepping the density again on half as many cells each way, to see how far the figures move");
        }

        var coarseRuns = coarse is null ? null : SteppedAgain(coarse, progress);

        if (coarse is null || coarseRuns is null)
        {
            if (coarse is not null)
            {
                Uncompared("the density could not be stepped on a grid half as fine");
            }

            foreach (var (ion, name, (_, earned)) in found)
            {
                LeftOut(ion, earned);
                absent[ion][name] = Alone;
            }

            return (figures, unplaced, absent);
        }

        foreach (var (ion, name, (value, earned)) in found)
        {
            if (value is not { } si || ReadOff(name, OfOneIon(coarse, ion), coarseRuns[ion]).Value is not { } other)
            {
                LeftOut(ion, earned);
                absent[ion][name] = Alone;
                continue;
            }

            var quantity = Quantity.Si(si, Describe(name).Dimension);
            var moved = Math.Max(Math.Abs(other - si), si == 0.0 ? 0.0 : Math.BitIncrement(Math.Abs(si)) - Math.Abs(si));

            figures[ion][name] = new Measured(
                quantity,
                UncertaintyInterval.Between(
                    // None of them can be below nothing, nor a fraction above all of it.
                    Quantity.Si(Math.Max(0.0, si - moved), quantity.Dimension),
                    Quantity.Si(name == "transmission" ? Math.Min(1.0, si + moved) : si + moved, quantity.Dimension),
                    MeshUncertainty.EstimateConfidence),
                new Evidence.Convergence(
                    DensityMeasure, double.NaN, 1.0, moved),
                [.. earned, .. MeshUncertainty.DensityNote(model) is { } left ? new[] { left } : []]);
        }

        return (figures, unplaced, absent);

        void LeftOut(int ion, IReadOnlyList<ValidityWarning> earned)
        {
            foreach (var warning in earned)
            {
                var said = model.IsMixture ? warning with { Message = $"'{model.Species[ion].Name}': {warning.Message}" } : warning;

                if (!unplaced.Contains(said))
                {
                    unplaced.Add(said);
                }
            }
        }

        void Uncompared(string because) => unplaced.Add(new ValidityWarning(
            DensityUncomparedCode,
            $"{because}, so there is nothing to say how far off the figures read from it are, and they are left out: "
            + string.Join(", ", found.Select(figure => figure.Name).Distinct(StringComparer.Ordinal))
            + ". Give \"densityGrid\" eight intervals or more along each axis",
            WarningSeverity.Qualified));
    }

    /// <summary>Why a density's figure is left out where it was read and nothing could be put beside it.</summary>
    private const string Alone = "it could not be compared with the same on a coarser grid, which is what says how far off it is";

    /// <summary>A density's figures have no interval, because no second grid could be compared with the first.</summary>
    internal const string DensityUncomparedCode = "density.not-compared";

    // The model a figure of one kind of ion is asked of. A beam is said on the ion where there are several, and a
    // figure looks for it on the cloud.
    private static CompiledModel OfOneIon(CompiledModel model, int ion)
    {
        if (!model.IsMixture)
        {
            return model;
        }

        var one = model.ForSpecies(ion);

        return one with { Cloud = one.Cloud with { RateIonsPerSecond = model.Species[ion].RateIonsPerSecond } };
    }

    /// <summary>One figure read off a run that has been made, and what reading it earned.</summary>
    private static (double? Value, IReadOnlyList<ValidityWarning> Earned) ReadOff(
        string name, CompiledModel model, DiffusiveArrivals run)
    {
        var earned = new List<ValidityWarning>();
        Given.Value = (model, run);

        try
        {
            var value = Evaluator(name, report: earned.Add)(model);

            return (value is { } number && double.IsFinite(number) ? number : null, earned);
        }
        catch (EinzelException)
        {
            // The model is not one this figure is of: a beam has no transit, and a sequence
            // that ramps nothing no resolving power.
            return (null, []);
        }
        finally
        {
            Given.Value = null;
        }
    }

    // Null where an axis is already at the fewest intervals a density has. Its count is rounded up to
    // that many, so the second grid would share the axis with the first and the difference between them
    // would leave it out: at four by four they are one grid, and every figure came back exact.
    private static CompiledModel? OnHalfTheGrid(CompiledModel model)
    {
        var grid = DiffusionRun.GridFor(model);
        var coarse = model with
        {
            DensityGrid = new CompiledDensityGrid(
                grid.OriginX,
                grid.OriginY,
                grid.OriginX + ((grid.CountX - 1) * grid.SpacingX),
                grid.OriginY + ((grid.CountY - 1) * grid.SpacingY),
                Math.Max(2, (grid.CountX - 1) / 2),
                Math.Max(2, (grid.CountY - 1) / 2)),
        };

        var half = DiffusionRun.GridFor(coarse);

        return half.CountX == grid.CountX || half.CountY == grid.CountY ? null : coarse;
    }

    // Watched as the first run is, which is also how a request to stop reaches it: that is thrown out of
    // the listener as a cancellation, which is none of the refusals caught here.
    private static IReadOnlyList<DiffusiveArrivals>? SteppedAgain(CompiledModel coarse, RunProgress? progress)
    {
        try
        {
            return DiffusiveRuns(coarse, Unheard, progress is { IntervalSeconds: > 0.0 } ? RunCheckpointWriter.Announcing(progress) : null);
        }
        catch (Exception refusal) when (refusal is EinzelException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The fraction of a density's ions the detector collected.</summary>
    private static double? Collected(CompiledModel model, Action<ValidityWarning>? report)
    {
        var run = DiffusiveRun(model, report);

        return run.Launched > 0.0 ? run.Collected / run.Launched : null;
    }
}
