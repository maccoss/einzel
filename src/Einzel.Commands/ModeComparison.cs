using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Io;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>What both transport modes said about one model.</summary>
public sealed record ComparisonOutcome
{
    /// <summary>The model, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Content hash of the model document.</summary>
    public required string ModelHash { get; init; }

    /// <summary>Gas pressure, in millibar.</summary>
    public required double PressureMbar { get; init; }

    /// <summary>Whether that pressure is inside the band where both modes apply.</summary>
    public required bool InOverlapBand { get; init; }

    /// <summary>Mean transit time by trajectory integration, in microseconds.</summary>
    public double? TrajectoryTransitUs { get; init; }

    /// <summary>Its standard error, in microseconds.</summary>
    public double? TrajectoryStandardErrorUs { get; init; }

    /// <summary>How many ions the trajectory side flew.</summary>
    public required int Ions { get; init; }

    /// <summary>Fraction of the trajectory ensemble that reached the detector.</summary>
    public required double TrajectoryTransmission { get; init; }

    /// <summary>Fraction of the density that reached the collecting boundary.</summary>
    public required double DiffusionTransmission { get; init; }

    /// <summary>Mean transit time by statistical diffusion, in microseconds.</summary>
    public double? DiffusionTransitUs { get; init; }

    /// <summary>The difference, in microseconds.</summary>
    public double? DifferenceUs { get; init; }

    /// <summary>The difference as a fraction of the mean of the two.</summary>
    public double? RelativeDifference { get; init; }

    /// <summary>
    /// The difference in units of the trajectory ensemble's own standard error.
    /// </summary>
    /// <remarks>
    /// The number that says whether the two descriptions disagree or merely differ.
    /// A relative difference with no error beside it cannot distinguish a real
    /// disagreement from an under-sampled ensemble, which is exactly the mistake
    /// this engine's own first mobility check made.
    /// </remarks>
    public double? StandardErrors { get; init; }

    /// <summary>Warnings both runs carry, per GRD-2.</summary>
    public required IReadOnlyList<WarningJson> Warnings { get; init; }

    /// <summary>The same warnings as the engine keeps them, for a view that puts them in words.</summary>
    /// <returns>One for each of <see cref="Warnings"/>.</returns>
    public IReadOnlyList<Core.Results.ValidityWarning> Said() => [.. Warnings.Select(ResultsCommand.Warning)];
}

/// <summary>
/// Runs both transport modes on one model and reports the disagreement.
/// </summary>
/// <remarks>
/// <para>
/// REG-3: in the overlap band both modes run on the same model and the comparison
/// is a supported operation with its own report. Spec figure 4 calls that band the
/// dangerous one - both descriptions run there, neither is obviously right, and the
/// engine must run both and report the disagreement rather than silently choosing.
/// </para>
/// <para>
/// The comparison is only meaningful because both modes describe the same gas: the
/// event-driven side scatters off the declared cross section and the diffusive side
/// takes its mobility from that same cross section. A model that declares a mobility
/// independently is compared as declared, and any disagreement then includes
/// whatever the two inputs disagree about.
/// </para>
/// </remarks>
public static class ModeComparison
{
    /// <summary>Runs both modes and differences them.</summary>
    /// <param name="modelPath">Path to the model.</param>
    /// <param name="ions">How many ions the trajectory side flies.</param>
    /// <param name="announce">Told what is being done as it is done, or null.</param>
    /// <param name="stopping">Heard between flights and at every step of the density.</param>
    /// <returns>The comparison.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was heard. Nothing is written, so nothing is left behind.</exception>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The model does not validate, or declares no gas.</exception>
    public static ComparisonOutcome Execute(
        string modelPath, int ions = 60, Action<string>? announce = null, CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        stopping.ThrowIfCancellationRequested();

        var absolute = Path.GetFullPath(modelPath);
        var text = File.ReadAllText(absolute);
        var model = ModelFile.Compiled(absolute, text);

        // REG-3 compares the trajectory mode with the diffusive one, and the diffusive one
        // cannot apply v x B. A comparison with one side blind to the magnet would report the
        // magnet's effect as the two modes disagreeing, so it is refused before either runs,
        // naming the element.
        var magnet = model.Fields.ToList().FindIndex(f => f.IsMagnetic);

        if (magnet >= 0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.RegimeInvalid,
                Path = $"/fields/{magnet}",
                Constraint = "einzel compare runs the model in the diffusive mode as well as the "
                    + "trajectory mode, and the diffusive mode cannot apply a magnetic field",
                Suggestion = "compare a copy of the model without the magnetic element, or use "
                    + "'einzel run' for the trajectory answer alone",
            });
        }

        // A time of birth is an ion's own clock, which the trajectory side would apply and a
        // density has no ion to apply to: the two would be timing different things.
        if (model.Cloud.BirthWindowSeconds > 0.0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.RegimeInvalid,
                Path = "/source/cloud/birthWindow",
                Constraint = "einzel compare runs the model in the diffusive mode as well as the "
                    + "trajectory mode, and a density run has no ion to be born late",
                Suggestion = "compare a copy of the model without \"birthWindow\", so both modes "
                    + "start the packet at once",
            });
        }

        // Ions another run recorded each have a state and a time of their own, and a density is
        // seeded from a cloud's widths.
        if (model.Cloud.Recorded is not null)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.RegimeInvalid,
                Path = "/source/recorded",
                Constraint = "einzel compare runs the model in the diffusive mode as well as the "
                    + "trajectory mode, and a density does not start from recorded ions",
                Suggestion = "compare a copy of the model whose source is a cloud, or use "
                    + "'einzel run' for the trajectory answer alone",
            });
        }

        // An electrode that collects is an arrival to the trajectory side and a named loss to
        // the diffusive side, which does not know of collectors. The two would be counting
        // different ions, and the difference would read as the modes disagreeing.
        if (model.Collectors.Count > 0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.RegimeInvalid,
                Path = "/detector/collectors",
                Constraint = "einzel compare runs the model in the diffusive mode as well as the "
                    + "trajectory mode, and a density run does not count strikes on a collecting "
                    + "electrode as arrivals",
                Suggestion = "compare a copy of the model without \"collectors\", so both modes "
                    + "count arrivals at the detector plane",
            });
        }

        // The same of a further detector plane: the trajectory side ends a flight on it and the
        // diffusive side collects on one face of its grid, so the two would count different ions.
        if (model.FurtherDetectorPlanes.Count > 0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.RegimeInvalid,
                Path = "/detector/planes",
                Constraint = "einzel compare runs the model in the diffusive mode as well as the "
                    + "trajectory mode, and a density run collects on one detector plane only",
                Suggestion = "compare a copy of the model without \"planes\", so both modes "
                    + "count arrivals at the detector plane",
            });
        }

        // Both sides are asked about one ion, and a mixture read as one is the first population's mass
        // with nobody's mobility.
        if (model.IsMixture)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "einzel compare sets one ion's transit in the two modes side by side, and this "
                    + $"model declares {model.Species.Count} ion populations",
                Suggestion = "compare a copy of the model that declares one of them as its \"ion\"",
            });
        }

        // The comparison is of two transit times, and a beam has none.
        DiffusionRun.RefuseTransitOfABeam(model, "einzel compare");

        // Resolved rather than taken from the document alone: REG-3 only means
        // something if the two modes are asked about the same gas, and a compare that
        // dropped an imported field would be comparing them in a gas neither model
        // declares.
        var gas = DeclaredFlight.GasFor(model);

        if (!gas.IsPresent)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.RegimeInvalid,
                Path = "/transport/gas",
                Constraint = "there is nothing to compare in vacuum: statistical diffusion "
                    + "describes ions moving through a gas, and this model declares none",
                Suggestion = "add a gas block. The comparison is worth making between about 1e-3 "
                    + "and 1e-2 mbar, where both descriptions run and neither is obviously right",
            });
        }

        announce?.Invoke("solving the field");

        var (field, fieldWarnings) = FieldAssembly.BuildReported(model);

        var pressureMbar = gas.PressureSi / 1e2;

        var inBand = pressureMbar >= RegimeDiagnostics.OverlapMbar
            && pressureMbar <= RegimeDiagnostics.DiffusiveMbar;

        var (byTrajectory, standardError, arrived, beyond) = ByTrajectory(model, field, gas, ions, announce, stopping);

        // Diffusion, on the same model, through the same wiring `run` uses.
        var diffusive = DiffusionRun.Execute(model, field, fieldWarnings, progress: new Following(announce, stopping));
        var result = diffusive.Result;

        double? byDiffusion = result.Arrivals.Count > 0 && result.Collected > 0.0
            ? result.Arrivals.Sum(a => a.TimeSeconds * a.Ions) / result.Collected * 1e6
            : null;

        double? difference = byTrajectory is { } t && byDiffusion is { } d ? Math.Abs(t - d) : null;

        var warnings = new List<Core.Results.ValidityWarning>(diffusive.Warnings);

        // The trajectory side counts arrivals at the same detector a run does, so it says
        // the same thing when an unbounded plane counted ions that had left the instrument.
        if (beyond is not null)
        {
            warnings.Add(beyond);
        }

        // The comparison is only meaningful if both sides describe the same
        // scattering. Mason-Schamp with a collision cross section is the rigid-sphere
        // mobility; Langevin capture is a different mechanism with a different
        // mobility. A model that declares polarization capture for the event-driven
        // side and lets the diffusive side derive its mobility from a cross section
        // is comparing two instruments, and any disagreement is theirs rather than
        // the numerics'.
        if (diffusive.Mobility.Derived && model.Gas.Model == "langevin")
        {
            warnings.Add(new Core.Results.ValidityWarning(
                "regime.comparison-mismatched-mechanism",
                "the gas declares Langevin capture for the event-driven mode, and the diffusive "
                + "mode derived its mobility from the collision cross section, which is the "
                + "rigid-sphere value. The two sides are describing different scattering, so a "
                + "disagreement here is between the two inputs rather than between the two "
                + "descriptions. Declare a mobility measured in this gas, or set the collision "
                + "model to 'hardSphere' so both sides use the cross section",
                Core.Results.WarningSeverity.ValidityViolation));
        }

        // A transit time is only a transit time when nearly everything arrives.
        // Below that both numbers are conditional means over whichever subset got
        // there, and the two subsets are not the same ions - so a disagreement says
        // the run was too short rather than that the descriptions differ. That
        // mistake produced a 139% disagreement here before this guard existed.
        var trajectoryTransmission = ions > 0 ? arrived / (double)ions : 0.0;

        var diffusionTransmission = diffusive.Launched > 0.0
            ? result.Collected / diffusive.Launched
            : 0.0;

        // The density grid has edges and a bare trajectory model does not. Where a
        // model declares no geometry, an ion flies to the detector however far off
        // axis it wanders, while the density is absorbed the moment it reaches the
        // edge of the box it is tracked in. That is not a numerical difference - the
        // two modes are being asked about different instruments, one with walls and
        // one without.
        var wallLosses = result.Lost
            .Where(p => p.Key is "maxY" or "minY")
            .Sum(p => p.Value);

        var hasGeometry = model.Fields.Any(f => f.Solve is { Electrodes.Count: > 0 });

        if (!hasGeometry && diffusive.Launched > 0.0 && wallLosses > 0.05 * diffusive.Launched)
        {
            warnings.Add(new Core.Results.ValidityWarning(
                "regime.comparison-unmatched-boundaries",
                $"{wallLosses / diffusive.Launched:P0} of the density was absorbed at the edge of "
                + "the region it is tracked over, and this model declares no electrodes for a "
                + "trajectory to hit. So the diffusive run has walls and the event-driven run does "
                + "not, and the two are being asked about different instruments. Declare the "
                + "geometry, or widen the density grid until the edges stop taking ions",
                Core.Results.WarningSeverity.ValidityViolation));
        }

        if (trajectoryTransmission < 0.5 || diffusionTransmission < 0.5)
        {
            warnings.Add(new Core.Results.ValidityWarning(
                "regime.comparison-incomplete",
                $"only {trajectoryTransmission:P0} of the flown ions and {diffusionTransmission:P0} "
                + "of the density reached the collector inside the flight-time ceiling. A mean "
                + "transit over the subset that arrived is not a transit time, and the two subsets "
                + "are not the same ions, so the difference below is mostly the ceiling. Raise "
                + "maximumFlightTime, or raise the field so the ions are driven rather than "
                + "diffusing there",
                Core.Results.WarningSeverity.ValidityViolation));
        }

        if (!inBand)
        {
            warnings.Add(new Core.Results.ValidityWarning(
                "regime.comparison-outside-band",
                $"{pressureMbar:G3} mbar is outside the {RegimeDiagnostics.OverlapMbar:G1} to "
                + $"{RegimeDiagnostics.DiffusiveMbar:G1} mbar band where both descriptions apply. "
                + "One of these two numbers is being computed by a mode outside its own validity, "
                + "so a disagreement here says which mode is wrong rather than that they disagree",
                Core.Results.WarningSeverity.ValidityViolation));
        }

        return new ComparisonOutcome
        {
            ModelPath = absolute,
            ModelHash = ModelHash.Of(text),
            PressureMbar = pressureMbar,
            InOverlapBand = inBand,
            TrajectoryTransitUs = byTrajectory,
            TrajectoryStandardErrorUs = standardError,
            Ions = ions,
            TrajectoryTransmission = trajectoryTransmission,
            DiffusionTransmission = diffusionTransmission,
            DiffusionTransitUs = byDiffusion,
            DifferenceUs = difference,
            RelativeDifference = byTrajectory is { } a && byDiffusion is { } b && a + b > 0.0
                ? difference / (0.5 * (a + b))
                : null,
            StandardErrors = difference is { } gap && standardError is { } error && error > 0.0
                ? gap / error
                : null,
            Warnings =
            [
                .. warnings.Select(w => new WarningJson
                {
                    Code = w.Code,
                    Message = w.Message,
                    Severity = w.Severity.ToString(),
                    Suppressible = w.IsSuppressible,
                }),
            ],
        };
    }

    /// <summary>A number to so many figures, written out: 1570 and not 1.57E+03.</summary>
    /// <param name="value">The number.</param>
    /// <param name="figures">How many figures, 1 to 15.</param>
    /// <returns>The number as somebody would write it.</returns>
    public static string Rounded(double value, int figures)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        return double.Parse(value.ToString("E" + (figures - 1).ToString(invariant), invariant), invariant).ToString("0.###############", invariant);
    }

    /// <summary>What a comparison found, in a sentence for somebody who has not met either description.</summary>
    /// <param name="outcome">The comparison.</param>
    /// <returns>The sentence.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outcome"/> is null.</exception>
    /// <remarks>
    /// Two standard errors is where a difference is put down to the number of ions flown, and which of the
    /// two would be right is never said: that is what the warnings beside it are about.
    /// </remarks>
    public static string Say(ComparisonOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (outcome.DifferenceUs is not { } apart)
        {
            return "The two cannot be compared: too few ions arrived one way or the other to have a time.";
        }

        var by = $"{Rounded(apart, 3)} us apart" + (outcome.RelativeDifference is { } share ? $" ({Rounded(share * 100.0, 2)}%)" : string.Empty);

        return outcome.StandardErrors switch
        {
            null => $"The two are {by}.",
            <= 2.0 => $"The two are {by}, which is no more than {outcome.Ions} ions can tell apart.",
            _ => $"The two are {by}, which is more than the scatter of {outcome.Ions} ions explains.",
        };
    }

    /// <summary>Says where the density has reached, and hears a stop at each of its steps.</summary>
    private sealed class Following(Action<string>? announce, CancellationToken stopping) : Transport.Diffusion.IDensityProgress
    {
        private readonly System.Diagnostics.Stopwatch _since = System.Diagnostics.Stopwatch.StartNew();

        public bool Wants(int steps, double timeSeconds)
        {
            stopping.ThrowIfCancellationRequested();

            if (announce is not null && _since.ElapsedMilliseconds > 250)
            {
                _since.Restart();
                announce(string.Create(
                    System.Globalization.CultureInfo.InvariantCulture, $"following the density, {timeSeconds * 1e6:F0} us in"));
            }

            return false;
        }

        public void Reached(Transport.Diffusion.DensityProgressReport report)
        {
        }
    }

    /// <summary>Mean transit time by flying ions and colliding them.</summary>
    private static (double? Mean, double? StandardError, int Arrived, Core.Results.ValidityWarning? Beyond) ByTrajectory(
        CompiledModel model, IElectrostaticField field, BackgroundGas gas, int ions,
        Action<string>? announce, CancellationToken stopping)
    {
        var species = IonSpecies.FromModel(model);

        var detector = DetectorSurface.Of(model);

        var settings = new IntegrationSettings
        {
            RelativeTolerance = Math.Max(model.RelativeTolerance, 1e-8),
            MaximumFlightTime = model.MaximumFlightTimeSi,
        };

        var cloud = IonCloud.Draw(
            DeclaredFlight.Launch(model),
            species,
            model.Cloud with { Ions = ions },
            model.SourceDirection);

        var arrivals = new List<double>(ions);
        var tally = new DetectorTally(model);

        for (var i = 0; i < cloud.Length; i++)
        {
            stopping.ThrowIfCancellationRequested();
            announce?.Invoke($"flying ion {i + 1} of {cloud.Length}");

            // Born at zero: a model with a birth window is refused before it gets here.
            var result = DeclaredFlight.Fly(
                model, gas, species, field, settings, detector, in cloud[i], i, 0.0, null, out _);

            if (tally.Counts(result.Outcome, result.FinalState.Position, result.StruckSurface))
            {
                arrivals.Add(result.FlightTimeSeconds * 1e6);
            }
        }

        if (arrivals.Count < 2)
        {
            return (null, null, arrivals.Count, tally.Warning());
        }

        var mean = arrivals.Average();
        var variance = arrivals.Sum(a => (a - mean) * (a - mean)) / (arrivals.Count - 1.0);

        return (mean, Math.Sqrt(variance / arrivals.Count), arrivals.Count, tally.Warning());
    }
}
