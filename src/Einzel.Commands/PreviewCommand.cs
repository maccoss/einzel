using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Io;
using Einzel.Transport;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>What a preview showed.</summary>
public sealed record PreviewOutcome
{
    /// <summary>The model file, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Flight time, as the GRD-1 envelope, tainted as preview tier.</summary>
    public required MeasuredJson FlightTime { get; init; }

    /// <summary>Why the integration stopped.</summary>
    public required string Outcome { get; init; }

    /// <summary>Whether the engine computed what it was asked to.</summary>
    /// <remarks>
    /// The same distinction <c>RunOutcome.Completed</c> carries, and for the same reason:
    /// an ion striking an electrode or being held to the end of its flight time is a
    /// result, while an integrator that gave up is not. Preview had the narrower of the two
    /// lists - success meant <c>StopConditionMet</c> alone - so previewing a trap reported
    /// a failure.
    /// </remarks>
    public required bool Completed { get; init; }

    /// <summary>The integrator tolerance actually used.</summary>
    public required double RelativeTolerance { get; init; }

    /// <summary>The tolerance the model asked for.</summary>
    public required double RequestedTolerance { get; init; }

    /// <summary>Accepted integrator steps.</summary>
    public required int AcceptedSteps { get; init; }

    /// <summary>Wall-clock milliseconds.</summary>
    public required double ElapsedMs { get; init; }

    /// <summary>
    /// Each kind of ion's flight, in the order the model declares them; absent where it flies one. The flight time above is
    /// then not a number, as a run's is, and the steps are all of theirs.
    /// </summary>
    public IReadOnlyList<PreviewedIon>? Flown { get; init; }
}

/// <summary>One kind of ion's preview.</summary>
/// <param name="Name">What the model calls it.</param>
/// <param name="FlightTime">Its flight time, marked as a preview's.</param>
/// <param name="Outcome">Why its integration stopped.</param>
/// <param name="Completed">Whether the engine computed what it was asked to.</param>
public sealed record PreviewedIon(string Name, MeasuredJson FlightTime, string Outcome, bool Completed);

/// <summary>
/// A fast, deliberately inexact look at a model.
/// </summary>
/// <remarks>
/// <para>
/// GRD-5: a preview-tier result keeps working and carries a non-suppressible mark.
/// The point of the tier is the loop it enables - an agent or a person adjusting a
/// geometry wants to know within a second whether the ion still arrives, and does
/// not want six figures while doing it.
/// </para>
/// <para>
/// Two things make that safe rather than merely fast. The taint is attached to the
/// number itself, so it travels wherever the number goes and cannot be dropped by
/// a caller who did not think to look; and a preview writes <em>nothing</em>. A
/// tainted result sitting in results/ would be picked up by <c>verify</c> and
/// reported as current, which is exactly the sort of quietly-wrong artifact the
/// manifest discipline exists to prevent.
/// </para>
/// <para>
/// The single number that makes it a preview is the integrator tolerance, floored
/// well above the model's own. It is not a different physics or a different
/// solver - it is the same one told to stop trying so hard, which is why the
/// answer it gives is usually close and never quotable.
/// </para>
/// </remarks>
public static class PreviewCommand
{
    /// <summary>
    /// The tolerance a preview runs at.
    /// </summary>
    /// <remarks>
    /// Loose enough to be several times faster than a full run and tight enough
    /// that the answer is still in the right place - close enough to see that a
    /// change helped, nowhere near ACC-1's one part per million.
    /// </remarks>
    public const double PreviewTolerance = 1e-6;

    /// <summary>Runs a preview.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is null or blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">The model does not validate.</exception>
    public static PreviewOutcome Execute(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var absolute = Path.GetFullPath(modelPath);
        var model = ModelFile.Compiled(absolute);

        // A preview is the run told to stop trying so hard, not another description of the ions. A
        // density has no flight time, and one ion flown instead would be given one that looks like a run's.
        if (model.Modes.Contains("diffusion"))
        {
            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.RegimeInvalid,
                Path = "/transport/mode",
                Constraint = "a preview flies one ion and reports its flight time, and this model computes a "
                    + "density, which has none",
                Suggestion = "look at the density with 'einzel render still', or run the model for its "
                    + "transit times. 'einzel compare' flies ions through the same gas beside the density",
            });
        }

        if (!model.IsMixture)
        {
            return OfOneIon(absolute, model);
        }

        // One field for all of them.
        using var once = FieldAssembly.ShareWithin();
        List<PreviewOutcome> each = [.. Enumerable.Range(0, model.Species.Count).Select(i => OfOneIon(absolute, model.ForSpecies(i)))];
        var none = Quantity.Si(double.NaN, Dimension.TimeDimension);

        return new PreviewOutcome
        {
            ModelPath = absolute,
            FlightTime = MeasuredJson.From(
                new Measured(
                    none,
                    UncertaintyInterval.Symmetric(none, Quantity.Si(0.0, Dimension.TimeDimension), 1.0),
                    new Evidence.Convergence("several species, each flown alone", double.NaN, 0.0, double.NaN),

                    // Once where every ion has it in the same words, and otherwise under the names of those it is
                    // said of. Two ions can earn one code for different reasons, and the first's is not the second's.
                    [
                        .. each.SelectMany((one, i) => one.FlightTime.Warnings.Select(w => (Ion: model.Species[i].Name, Said: ResultsCommand.Warning(w))))
                            .GroupBy(said => said.Said, said => said.Ion)
                            .Select(said => (Warning: said.Key, Ions: said.Distinct(StringComparer.Ordinal).ToList()))
                            .Select(said => said.Ions.Count == model.Species.Count
                                ? said.Warning
                                : said.Warning with { Message = $"species {string.Join(", ", said.Ions.Select(ion => $"'{ion}'"))}: {said.Warning.Message}" }),
                    ]),
                "us"),
            Outcome = "SpeciesFlown",
            Completed = each.All(one => one.Completed),
            RelativeTolerance = each[0].RelativeTolerance,
            RequestedTolerance = model.RelativeTolerance,
            AcceptedSteps = each.Sum(one => one.AcceptedSteps),
            ElapsedMs = each.Sum(one => one.ElapsedMs),
            Flown = [.. each.Select((one, i) => new PreviewedIon(model.Species[i].Name, one.FlightTime, one.Outcome, one.Completed))],
        };
    }

    private static PreviewOutcome OfOneIon(string absolute, CompiledModel model)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        var (field, fieldWarnings) = FieldAssembly.BuildReported(model);
        var species = IonSpecies.FromModel(model);
        var launch = DeclaredFlight.Launch(model);

        var detector = DetectorSurface.Of(model);

        // Never tighter than the model asked for: a model that wanted something
        // looser than the preview floor should get what it wanted, and a preview
        // that quietly ran more accurately than the real thing would be a strange
        // kind of lie.
        var tolerance = Math.Max(model.RelativeTolerance, PreviewTolerance);

        // Through the declared gas, on the stream a run gives its ion. A preview is
        // looser than a run; it is not a different instrument, and before this it was
        // one: the gas took no part, so a model that thermalizes previewed as a
        // straight flight to the detector.
        var gas = DeclaredFlight.GasFor(model);

        var result = DeclaredFlight.Fly(
            model,
            gas,
            species,
            field,
            new IntegrationSettings
            {
                RelativeTolerance = tolerance,
                MaximumFlightTime = model.MaximumFlightTimeSi,
            },
            detector,
            in launch,
            member: 0,
            bornSeconds: 0.0,
            recorder: null,
            out var sampler);

        // And what a run says about that flight travels with the number: REG-2's verdict
        // on the trajectory mode in this gas, and the stream's own quality flags (GRD-2).
        IReadOnlyList<ValidityWarning> flightWarnings =
        [
            .. DeclaredFlight.RegimeWarnings(model, gas, () => field, result.FlightTimeSeconds),
            .. sampler is null
                ? []
                : FlightTimeStudy.CollisionWarnings(
                    sampler.BoundExceeded, sampler.SampledOutsideDensity, sampler.SampledOutsideFlow),
        ];

        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var seconds = Quantity.Si(result.FlightTimeSeconds, Quantity.From(1.0, "s").Dimension);

        // The same word 'einzel run' has on this ion and its detector, from the same
        // function: a preview that called a miss an arrival would disagree with the run
        // it is a preview of.
        var (_, detectorWarnings) =
            DetectorTally.OfOneIon(model, result.Outcome, result.FinalState.Position);

        // No convergence study, so there is no honest interval to quote - and
        // rather than invent one, the envelope says the width is unknown by
        // carrying the taint that explains why.
        var flightTime = new Measured(
            seconds,
            UncertaintyInterval.Symmetric(seconds, Quantity.Si(0.0, seconds.Dimension), 1.0),
            new Evidence.Convergence("integrator tolerance", double.NaN, 5.0, double.NaN),
            [
                new ValidityWarning(
                    "result.preview-tier",
                    $"preview tier: integrated at a relative tolerance of {tolerance:G3} against the model's "
                    + $"{model.RelativeTolerance:G3}, with no convergence study behind it. This number is for "
                    + "looking at, not for quoting; run 'einzel run' for a result with an interval",
                    WarningSeverity.Provenance),

                // A run estimates the mesh's share of its interval from a second, coarser
                // solve. A preview skips that - it is the cheap tier - and so has to say
                // that nothing about its number covers the mesh.
                .. MeshUncertainty.PreviewNote(model) is { } excluded
                    ? new[] { excluded }
                    : [],
                // The time is then when the flight was stopped and not when anything arrived.
                .. FlightTimeStudy.EndedElsewhere(result.Outcome, result.StruckSurface, new DetectorTally(model).HasLeft(result)) is { } elsewhere ? new[] { elsewhere } : [],
                .. fieldWarnings,
                .. detectorWarnings,
                .. flightWarnings,
            ]);

        return new PreviewOutcome
        {
            ModelPath = absolute,
            FlightTime = MeasuredJson.From(flightTime, "us"),
            Outcome = DetectorTally.NameOf(model, result.Outcome, result.StruckSurface, result.FinalState),
            Completed = result.Outcome.Completed(),
            RelativeTolerance = tolerance,
            RequestedTolerance = model.RelativeTolerance,
            AcceptedSteps = result.AcceptedSteps,
            ElapsedMs = elapsed,
        };
    }
}
