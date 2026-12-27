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
    private static Measured? AxisCrossingMeasured(CompiledModel model, Action<ValidityWarning> report)
    {
        if (AxisCrossing(model, report) is not { } crossing)
        {
            return null;
        }

        if (AxisCrossing(model with { RelativeTolerance = model.RelativeTolerance / 10.0 }, Unheard) is not { } finer)
        {
            return null;
        }

        var value = Quantity.Si(crossing, Dimension.LengthDimension);
        var flight = Math.Max(Math.Abs(finer - crossing), Math.BitIncrement(Math.Abs(crossing)) - Math.Abs(crossing));
        var found = new List<ValidityWarning>();
        
        // A gas rules the comparison out for a flight time, whose collisions the coarser field moves.
        // An ion that has crossed the axis has met nothing, here and in the companion alike.
        var mesh = MeshUncertainty.Attempted(model with { Gas = CompiledGas.Vacuum }) ? Coarser(model, found) : null;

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
        static double? Coarser(CompiledModel declared, List<ValidityWarning> found)
        {
            try
            {
                // A sharing of its own, so that the declared mesh's field is still the one held
                // for the figure after this.
                using var apart = FieldAssembly.ShareWithin();
                var crossed = AxisCrossing(MeshUncertainty.Coarsened(declared), found.Add);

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
    /// strongest line sits at the end of the band.
    /// </summary>
    /// <remarks>
    /// An ion flying from one end of an instrument to the other has a strongest "line" too: the
    /// lowest frequency looked at, since a drift is best fitted by the slowest wave offered. That
    /// is reported to a study with its warning; a list of what a run produced leaves it out,
    /// because the ion did not oscillate.
    /// </remarks>
    private static Measured? Frequency(Measured? line) =>
        line is null || line.Warnings.Any(w => w.Code == "spectrum.peak-at-band-edge") ? null : line;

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
    /// <param name="announce">Told before the second run is made, or null.</param>
    /// <returns>The figures each kind has, by name.</returns>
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
    internal static IReadOnlyList<IReadOnlyDictionary<string, Measured>> MeasureDensity(
        CompiledModel model, IReadOnlyList<DiffusiveArrivals> runs, Action<string>? announce = null)
    {
        List<Dictionary<string, Measured>> figures = [.. runs.Select(_ => new Dictionary<string, Measured>(StringComparer.Ordinal))];

        var found = Enumerable.Range(0, runs.Count)
            .SelectMany(ion => OfADensity.Select(name => (Ion: ion, Name: name, Read: ReadOff(name, OfOneIon(model, ion), runs[ion]))))
            .Where(figure => figure.Read.Value is not null)
            .ToList();

        if (found.Count == 0)
        {
            return figures;
        }

        announce?.Invoke("  stepping the density again on half as many cells each way, to see how far the figures move");

        var (coarse, coarseRuns) = OnHalfTheGrid(model);

        foreach (var (ion, name, (value, earned)) in found)
        {
            if (value is not { } si || coarseRuns is null || ReadOff(name, OfOneIon(coarse, ion), coarseRuns[ion]).Value is not { } other)
            {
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

        return figures;
    }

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
        // A held packet leaks a stream of values hundreds of orders below one ion, and a mean
        // of when they came is no arrival (RunCommand.Eluted).
        if (name is "transitTime" or "mobilityResolvingPower" && !RunCommand.Eluted(run.Collected, run.Launched))
        {
            return (null, []);
        }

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

    private static (CompiledModel Model, IReadOnlyList<DiffusiveArrivals>? Runs) OnHalfTheGrid(CompiledModel model)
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

        try
        {
            return (coarse, DiffusiveRuns(coarse, Unheard));
        }
        catch (Exception refusal) when (refusal is EinzelException or ArgumentException or InvalidOperationException)
        {
            return (coarse, null);
        }
    }

    /// <summary>The fraction of a density's ions the detector collected.</summary>
    private static double? Collected(CompiledModel model, Action<ValidityWarning>? report)
    {
        var run = DiffusiveRun(model, report);

        return run.Launched > 0.0 ? run.Collected / run.Launched : null;
    }
}
