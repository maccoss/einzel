using System.Globalization;

using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

public static partial class FiguresOfMerit
{
    // What the integrator giving up is called among the losses.
    private const string StepLimit = "step limit reached";
    private const string StepUnderflow = "step size underflow";

    // An electrode with no name.
    private const string Metal = "an electrode";

    /// <summary>What an ion that did not arrive is counted under, by the surface where one is known and by the mechanism where not (ACC-5).</summary>
    private static string Channel(TrajectoryOutcome outcome, string? struck, Vec3 position, DetectorTally tally) => outcome switch
    {
        // Reached the plane and missed a detector that declares its radius: past
        // the detector, so it is neither an arrival nor still in flight.
        TrajectoryOutcome.StopConditionMet => tally.MissedChannelAt(position),
        TrajectoryOutcome.StruckElectrode => struck ?? Metal,
        TrajectoryOutcome.MaximumFlightTimeReached => StillInFlight,
        TrajectoryOutcome.MaximumStepsExceeded => StepLimit,
        TrajectoryOutcome.StepSizeUnderflow => StepUnderflow,
        _ => "unknown",
    };

    /// <summary>Why a figure does not exist for a model, or null where there is no more to say than that.</summary>
    /// <param name="name">The figure, for which <see cref="Evaluator"/> gave nothing.</param>
    /// <param name="model">The model it was asked of.</param>
    /// <param name="energySpread">The energy spread the figures of an acceptance were asked over.</param>
    /// <param name="ions">How many ions those launched.</param>
    /// <param name="earned">The codes of what was found in looking for it, some of which are why there is none.</param>
    /// <returns>A clause a sentence can end with, such as "none of the 300 ions reached the detector: 212 hit 'ring3'".</returns>
    /// <remarks>
    /// Read off the flight the figure was asked of, where the caller shares it (<see cref="ShareFlightsWithin"/>), and off one more of
    /// the same ions where not. What the flight earned was told when the figure was asked for and is not told again.
    /// </remarks>
    internal static string? WhyNone(string name, CompiledModel model, double energySpread = DefaultEnergySpread, int ions = DefaultIons, IEnumerable<string>? earned = null)
    {
        // Nothing here is flown again for a density: its figures are read off its run, and what reading one found is handed over.
        if (StepsADensity(model))
        {
            return OfTheDensity(name, model, [.. earned ?? []]);
        }

        return name switch
        {
            "flightTime" or "energyDrift" => OneIonsEnd(model),
            "resolvingPower" or "arrivalSpread" when !model.Cloud.IsCloud => OneIonsEnd(model),
            "turnAroundTime" when model.Cloud.Recorded is not null =>
                "the ions start as another run recorded them, and what of their spread is from turning around is not told apart in that",
            "resolvingPower" or "arrivalSpread" or "emittance" or "normalizedEmittance" or "spotSize" or "turnAroundTime" => TooFew(model),
            "meanKineticEnergy" => "no ion is still flying at the end" + Where(SharedCloud(model, Untold).Losses),
            "focusingC1" or "focusingC2" or "focusingC3" or "energyPlateau" => Acceptance(model, energySpread, ions),
            "axisCrossing" when model.SourcePosition is { Y: 0.0, Z: 0.0 } => "the ion starts on the axis, and so has nowhere to cross it",
            "axisCrossing" => "the ion does not cross the axis" + (OneIonsEnd(model) is { } end ? ", and" + end["the ion".Length..] : string.Empty),
            "secularFrequencyX" or "secularFrequencyY" or "secularFrequencyZ" when !IsDriven(model, Untold) =>
                "nothing in the model is driven with RF, so its ions have no slow motion under a fast one; ask for an oscillation frequency",
            "secularFrequencyX" or "secularFrequencyY" or "secularFrequencyZ" when SwingsUnderADrive(model, name[^1] - 'X') =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the ion swings along {char.ToLowerInvariant(name[^1])} more slowly or faster than was looked for, which is from {SlowestSecular:0.##} to {FastestSecular:0.##} of the RF's frequency"),
            "secularFrequencyX" or "secularFrequencyY" or "secularFrequencyZ" or "oscillationFrequencyX" or "oscillationFrequencyY" or "oscillationFrequencyZ" =>
                $"the ion does not swing to and fro along {char.ToLowerInvariant(name[^1])} twice, which it takes to have a frequency",
            _ => null,
        };
    }

    private static string? OfTheDensity(string name, CompiledModel model, IReadOnlyCollection<string> earned)
    {
        const string NoneArrived = "none of the ions had reached the detector when the run ended";
        var ramped = model.Phases.SelectMany(p => p.Ramps).ToList();

        return name switch
        {
            "transitTime" when model.Cloud.RateIonsPerSecond > 0.0 || model.Species.Any(s => s.RateIonsPerSecond > 0.0) =>
                "ions are let in all the while, and an arrival does not say when that ion was",
            "transitTime" => NoneArrived,
            "mobilityResolvingPower" when ramped.Count == 0 => "it is read against a setting that a phase ramps, and no phase ramps one",
            "mobilityResolvingPower" when ramped.Count > 1 => "it is read against one ramp, and the phases have several",
            "mobilityResolvingPower" when ramped[0].Start.SiValue == ramped[0].End.SiValue => "it is read against a ramp, and the one there is ends where it starts",
            "mobilityResolvingPower" when earned.Contains(PeakOutsideRamp) => "the ions came out before the ramp began or after it ended",
            "mobilityResolvingPower" when earned.Contains(PeakUnresolved) => "all the ions came out within one step of the calculation, which gives their peak no width",
            "mobilityResolvingPower" => NoneArrived,
            "radialSpread" when model.Phases.Count > 0 => "how the ions lie at the end is not kept for a run with phases",
            "radialSpread" => "no ions were left in the instrument when the run ended",
            _ => null,
        };
    }

    // Whether the ion goes to and fro, where no line of it was found among those looked for.
    private static bool SwingsUnderADrive(CompiledModel model, int axis)
    {
        var (launch, species, field, settings, detector, collisions) = Setup(model, report: Untold);

        return field is Fields.ITimeVaryingField driven
            && Oscillated(
                Recorded(model, new TrajectoryRecorder(driven.ShortestPeriodSeconds / 16.0), launch, species, field, settings, detector, collisions, Untold).Samples,
                axis);
    }

    private static void Untold(ValidityWarning warning)
    {
    }

    // A figure of several ions that arrive.
    private static string? TooFew(CompiledModel model)
    {
        if (!model.Cloud.IsCloud)
        {
            return "it is of a cloud of ions, and the model flies one";
        }

        var flight = SharedCloud(model, Untold);
        var launched = model.Cloud.Ions;

        return flight.Arrived.Count switch
        {
            0 => string.Create(CultureInfo.InvariantCulture, $"none of the {launched:N0} ions reached the detector{Where(flight.Losses)}"),
            < 3 and var few => string.Create(CultureInfo.InvariantCulture, $"only {few} of the {launched:N0} ions reached the detector, too few for it{Where(flight.Losses)}"),
            _ => null,
        };
    }

    // The commonest three, which is what somebody would act on.
    private static string Where(IReadOnlyList<LossChannel> losses) => losses.Count == 0 ? string.Empty
        : ": " + string.Join(", ", losses.Take(3).Select(l => l.Ions.ToString("N0", CultureInfo.InvariantCulture) + " " + Fate(l.Surface, l.Ions == 1)))
            + (losses.Count > 3 ? " and others elsewhere" : string.Empty);

    private static string Fate(string channel, bool one) => channel switch
    {
        StillInFlight => (one ? "was " : "were ") + StillInFlight,
        StepLimit or StepUnderflow => (one ? "was" : "were") + " given up on by the calculation (" + channel + ")",
        _ when channel.StartsWith("missed ", StringComparison.Ordinal) => channel,
        _ => channel == Metal ? "hit " + channel : $"hit '{channel}'",
    };

    // How the model's own ion ended, or null where it arrived.
    private static string? OneIonsEnd(CompiledModel model)
    {
        var (launch, species, field, settings, detector, collisions) = Setup(model, report: Untold);
        var tally = new DetectorTally(model);
        var end = FlyReported(launch, species, field, settings, detector, recorder: null, collisions, 0, Untold);

        return tally.Counts(end.Outcome, end.FinalState.Position, end.StruckSurface) ? null
            : "the ion did not reach the detector: it " + Fate(Channel(end.Outcome, end.StruckSurface, end.FinalState.Position, tally), one: true);
    }

    // A figure of ions of a range of energies, which are flown one at a time whatever cloud the model has.
    private static string? Acceptance(CompiledModel model, double spread, int ions)
    {
        if (OneIonsEnd(model) is { } end)
        {
            return end;
        }

        var arrived = EnergyScan(model, spread, ions, Untold).Count;
        var launched = Math.Max(3, ions);

        return arrived >= launched ? null
            : string.Create(CultureInfo.InvariantCulture, $"only {arrived} of the {launched} ions sent with energies from {-100.0 * spread:0.##} % to +{100.0 * spread:0.##} % reached the detector");
    }
}
