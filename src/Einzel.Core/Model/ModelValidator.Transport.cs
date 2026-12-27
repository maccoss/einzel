using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Numerics;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

public static partial class ModelValidator
{
    private sealed record TransportValues(
        string Mode,
        double RelativeTolerance,
        double MaximumFlightTime,
        double SampleInterval,
        CompiledGas Gas,
        CompiledMobility? Mobility,
        CompiledDensityGrid? DensityGrid,
        string SpaceCharge,
        CompiledSpaceChargeGrid? SpaceChargeGrid,
        CompiledDensityStep DensityStep);

    /// <summary>Every transport mode this run uses, the model's and every phase's.</summary>
    /// <remarks>
    /// A phase that names no mode keeps the model's, so the model's is always in the set.
    /// What this adds is the modes a sequence introduces - which is what makes a
    /// requirement like "the diffusive mode needs a gas" attach to the run rather than to
    /// one declaration in it.
    /// </remarks>
    private static HashSet<string> Modes(
        ModelDocument document, IReadOnlyList<PhaseSurface> timeline)
    {
        var modes = new HashSet<string>(StringComparer.Ordinal);

        if (document.Transport?.Mode is { } declared)
        {
            modes.Add(declared);
        }

        foreach (var phase in timeline)
        {
            modes.Add(phase.Mode ?? document.Transport?.Mode ?? "trajectory");
        }

        return modes;
    }

    private static TransportValues? ValidateTransport(TransportDocument? transport, IReadOnlyDictionary<string, Quantity> p, HashSet<string> modes, bool several, List<EinzelError> errors)
    {
        if (transport is null)
        {
            errors.Add(Missing("/transport", "a model must declare its transport mode and limits",
                "add a \"transport\" object with \"mode\" and \"maximumFlightTime\""));
            return null;
        }

        if (transport.Mode is not ("trajectory" or "diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/mode",
                Constraint = "a transport mode is one of 'trajectory' or 'diffusion'",
                Observed = new ObservedValue(0.0, transport.Mode),
                Suggestion = transport.Mode == "statisticalDiffusion"
                    ? "statistical diffusion is spelled \"diffusion\""
                    : "'trajectory' below about 1e-2 mbar, 'diffusion' above about 1e-3",
            });
            return null;
        }

        if (transport.RelativeTolerance is <= 0.0 or > 1e-3 || !double.IsFinite(transport.RelativeTolerance))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/relativeTolerance",
                Constraint = "the relative tolerance must lie in (0, 1e-3]",
                Observed = new ObservedValue(transport.RelativeTolerance, "1"),
                Suggestion = "1e-11 is the default and meets ACC-1 with margin on an analytic mirror",
            });
            return null;
        }

        if (transport.MaximumFlightTime is null)
        {
            errors.Add(Missing("/transport/maximumFlightTime",
                "a flight-time ceiling is required, so a mis-specified model cannot run forever",
                "add {\"value\": 1, \"unit\": \"ms\"}"));
            return null;
        }

        var ceiling = TryQuantity(
            transport.MaximumFlightTime, "/transport/maximumFlightTime", Dimension.TimeDimension, p, errors);

        if (ceiling is null)
        {
            return null;
        }

        if (ceiling.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/maximumFlightTime",
                Constraint = "the flight-time ceiling must be positive",
                Observed = new ObservedValue(transport.MaximumFlightTime.Value, transport.MaximumFlightTime.Unit),
                Suggestion = "supply a positive ceiling, for example {\"value\": 1, \"unit\": \"ms\"}",
            });
            return null;
        }

        var sample = ceiling.Value.SiValue / 2000.0;

        if (transport.SampleInterval is not null)
        {
            var declared = TryQuantity(
                transport.SampleInterval, "/transport/sampleInterval", Dimension.TimeDimension, p, errors);

            if (declared is null)
            {
                return null;
            }

            if (declared.Value.SiValue <= 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = "/transport/sampleInterval",
                    Constraint = "the trajectory sampling interval must be positive",
                    Observed = new ObservedValue(transport.SampleInterval.Value, transport.SampleInterval.Unit),
                    Suggestion = "omit it to sample the flight at about two thousand points",
                });
                return null;
            }

            sample = declared.Value.SiValue;
        }

        var gas = ValidateGas(transport.Gas, p, errors);

        if (gas is null)
        {
            return null;
        }

        var mobility = ValidateMobility(transport.Mobility, "/transport/mobility", gas, p, errors);
        var densityGrid = ValidateDensityGrid(transport.DensityGrid, p, errors);

        if (modes.Contains("diffusion"))
        {
            if (!gas.IsPresent)
            {
                errors.Add(Missing("/transport/gas",
                    "the diffusive mode describes ions moving through a gas, so there has to be one",
                    "add a gas block, or use \"mode\": \"trajectory\" for vacuum"));
                return null;
            }

            // Several kinds of ion have one each, and each is asked for it.
            if (mobility is null && !several)
            {
                errors.Add(Missing("/transport/mobility",
                    "the diffusive mode needs a mobility, and the gas declares no cross section "
                    + "to derive one from",
                    "add {\"zeroField\": {\"value\": 2.0, \"unit\": \"cm^2/(V s)\"}}, or give the "
                    + "gas a crossSection"));
                return null;
            }
        }

        if (transport.SpaceCharge is not ("none" or "direct" or "pic" or "meanField"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceCharge",
                Constraint = "space charge is modeled by one of the methods this build has",
                Observed = new ObservedValue(0.0, transport.SpaceCharge),
                Suggestion = "\"none\" flies each ion through a field that does not know the others "
                    + "exist; \"direct\" sums every pair, which is the reference method and costs "
                    + "the square of the trajectory count; \"pic\" deposits the packet onto its own "
                    + "grid and solves once, which is cheaper above about 850 trajectories and "
                    + "dearer below; \"meanField\" solves the density's own charge as a potential on "
                    + "the grid it is already tracked on, which is the diffusive mode's method",
            });

            return null;
        }

        // A method that cannot act is refused rather than ignored. "direct" and "pic" fly
        // particles and there are none in a density; "meanField" is a continuum and there is
        // no continuum in a set of trajectories. A sequenced model may legitimately use both
        // modes, so the test is against the modes the run actually reaches rather than
        // against the declared one - the same question the diffusive requirements ask.
        var particleMethod = transport.SpaceCharge is "direct" or "pic";
        var meanFieldMethod = transport.SpaceCharge is "meanField";
        var anyTrajectory = modes.Contains("trajectory");
        var anyDiffusion = modes.Contains("diffusion");

        if ((particleMethod && !anyTrajectory) || (meanFieldMethod && !anyDiffusion))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceCharge",
                Constraint = particleMethod
                    ? $"'{transport.SpaceCharge}' pushes trajectories on one another and this run has "
                        + "none: every phase is diffusive, which computes a density"
                    : "'meanField' solves the charge of a density and this run has none: every phase "
                        + "is a trajectory",
                Observed = new ObservedValue(0.0, transport.SpaceCharge),
                Suggestion = particleMethod
                    ? "use \"meanField\" for a diffusive run, or give the model a trajectory phase"
                    : "use \"direct\" or \"pic\" for a trajectory run, or set "
                        + "\"transport\": { \"mode\": \"diffusion\" }",
            });

            return null;
        }

        var chargeGrid = SpaceChargeGrid(transport, errors);
        var densityStep = DensityStep(transport, modes, errors);

        return new TransportValues(
            transport.Mode, transport.RelativeTolerance, ceiling.Value.SiValue, sample,
            gas, mobility, densityGrid, transport.SpaceCharge, chargeGrid, densityStep);
    }

    /// <summary>
    /// Refuses a space-charge model that has nothing to compute or cannot be run.
    /// </summary>
    /// <remarks>
    /// Two ways to ask for the mutual force and not get it, both of which would
    /// otherwise run and report a number: a single trajectory has nobody to push
    /// on, and a packet with no spatial extent has an unbounded self-field rather
    /// than a large one. Refusing is better than either, because each would produce
    /// a result that looks like the one asked for. A declared gas used to be a third
    /// refusal, because the packet integrator had no collision hook; it has one now,
    /// and the run reports what a macroparticle's collision stands for.
    /// </remarks>
    /// <summary>
    /// Validates the density time-stepping choice, and refuses one that does nothing.
    /// </summary>
    /// <remarks>
    /// Only the diffusive mode has a density to step, so a block against a trajectory
    /// model is refused rather than ignored - the same rule an unrecognized property
    /// follows. A gain above one against the explicit scheme is refused for a sharper
    /// reason: the explicit scheme is bounded by its own stability limit and cannot
    /// take a longer step, so honoring the block would mean silently ignoring half of
    /// it, and the author would conclude the scheme is slow rather than that the
    /// request went nowhere.
    /// </remarks>
    private static CompiledDensityStep DensityStep(
        TransportDocument transport, HashSet<string> modes, List<EinzelError> errors)
    {
        var fallback = new CompiledDensityStep("explicit", 1.0);

        if (transport.DensityStep is not { } step)
        {
            return fallback;
        }

        if (!modes.Contains("diffusion"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/densityStep",
                Constraint =
                    "only the diffusive mode has a density to step, and no phase of this "
                    + $"run is diffusive - the model asks for '{transport.Mode}'",
                Observed = new ObservedValue(0.0, transport.Mode),
                Suggestion = "set \"mode\": \"diffusion\" to use this block, or remove it",
            });

            return fallback;
        }

        if (step.Scheme is not ("explicit" or "implicit"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/densityStep/scheme",
                Constraint = "a density is stepped by one of the schemes this build has",
                Observed = new ObservedValue(0.0, step.Scheme),
                Suggestion = "\"explicit\" is forward Euler, bounded by the faster of the "
                    + "diffusion and Courant limits; \"implicit\" is backward Euler, which has "
                    + "no stability limit and charges Gauss-Seidel sweeps instead",
            });

            return fallback;
        }

        var gain = step.Gain ?? 1.0;

        if (gain < 1.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/densityStep/gain",
                Constraint = "a gain below one asks for a shorter step than stability needs, "
                    + "which costs accuracy nothing and time everything",
                Observed = new ObservedValue(gain, "1"),
                Suggestion = "1 steps at the stability limit; the shipped funnel runs 10.8x "
                    + "faster at 64 for 0.108% error",
            });

            return fallback;
        }

        if (gain > 1.0 && !string.Equals(step.Scheme, "implicit", StringComparison.Ordinal))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/densityStep/gain",
                Constraint =
                    "the explicit scheme is bounded by its own stability limit and cannot take "
                    + "a longer step",
                Observed = new ObservedValue(gain, "1"),
                Suggestion = "set \"scheme\": \"implicit\" to use a gain, or remove it",
            });

            return fallback;
        }

        return errors.Count > 0 ? fallback : new CompiledDensityStep(step.Scheme, gain);
    }

    /// <summary>Validates the particle-in-cell grid, and refuses one that does nothing.</summary>
    /// <remarks>
    /// A block declared against a method that cannot use it is refused rather than
    /// ignored, which is the same rule an unrecognized property already follows: a
    /// document that configures a solve it is not running has been misunderstood by
    /// its author, and silence is the expensive answer.
    /// </remarks>
    private static CompiledSpaceChargeGrid? SpaceChargeGrid(
        TransportDocument transport, List<EinzelError> errors)
    {
        if (transport.SpaceChargeGrid is not { } grid)
        {
            return string.Equals(transport.SpaceCharge, "pic", StringComparison.Ordinal)
                ? new CompiledSpaceChargeGrid(32, 4.0, 0.05)
                : null;
        }

        if (!string.Equals(transport.SpaceCharge, "pic", StringComparison.Ordinal))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/spaceChargeGrid",
                Constraint =
                    "only the particle-in-cell method uses a grid, and this model asks for "
                    + $"'{transport.SpaceCharge}'",
                Observed = new ObservedValue(0.0, transport.SpaceCharge),
                Suggestion = "set \"spaceCharge\": \"pic\" to use this block, or remove it",
            });

            return null;
        }

        var nodes = grid.Nodes ?? 32;
        var padding = grid.Padding ?? 4.0;
        var refresh = grid.RefreshTolerance ?? 0.05;

        if (nodes < 8)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceChargeGrid/nodes",
                Constraint = "a packet needs at least eight nodes across its box to be resolved at all",
                Observed = new ObservedValue(nodes, "1"),
                Suggestion = "32 is the default and resolves a packet's radius with a few cells",
            });
        }
        else if (PicNodes(nodes) > VolumeMesh.MaximumNodes)
        {
            // The same limit a solve3d meets, and for the same reason it is refused here: the
            // packet's grid is a volume solve, allocated by the same field type, so past the
            // limit it would have reached the same argument exception mid-run - after its mask.
            var intervals = VolumeMesh.Intervals(2.0, 2.0 / nodes);
            var most = VolumeMesh.MostNodesAcrossACube;

            errors.Add(new EinzelError
            {
                Code = ErrorCodes.GridTooLarge,
                Path = "/transport/spaceChargeGrid/nodes",
                Constraint = string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"a volume solve may hold at most {VolumeMesh.MaximumNodes:N0} nodes, and "
                    + $"{nodes} nodes across rounds up to {intervals} intervals a side, which is "
                    + $"{PicNodes(nodes):N0}"),
                Observed = new ObservedValue(PicNodes(nodes), "nodes"),
                Suggestion = string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{most} is the most that fits, {PicNodes(most):N0} nodes; above it the count "
                    + $"rounds to the next power of two"),
            });
        }

        if (padding <= 1.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceChargeGrid/padding",
                Constraint =
                    "the box must be wider than the packet, or its grounded walls are inside the charge",
                Observed = new ObservedValue(padding, "1"),
                Suggestion = "4 is the default: a box four RMS radii across, which stands in for "
                    + "free space well because the packet sits at its center",
            });
        }

        if (refresh <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceChargeGrid/refreshTolerance",
                Constraint = "a tolerance of zero re-solves at every stage, which is what the grid "
                    + "method exists to avoid",
                Observed = new ObservedValue(refresh, "1"),
                Suggestion = "0.05 is the default: re-solve when the packet's RMS radius has moved "
                    + "five percent",
            });
        }

        return errors.Count > 0 ? null : new CompiledSpaceChargeGrid(nodes, padding, refresh);
    }

    /// <summary>Nodes in a particle-in-cell grid declared with this many nodes across.</summary>
    /// <remarks>
    /// The packet's grid is a cube meshed at its width over the declared count, by the same
    /// rounding every volume grid uses - so this asks that rule, rather than cubing the count,
    /// which would be the declared number and not the one allocated.
    /// </remarks>
    private static long PicNodes(int nodes) => VolumeMesh.Nodes(2.0, 2.0, 2.0, 2.0 / nodes);

    private static void ValidateSpaceChargeIsComputable(CompiledModel model, List<EinzelError> errors)
    {
        if (!model.ModelsSpaceCharge)
        {
            return;
        }

        // A model of several species has at least two ions between them however few each has.
        if (model.Cloud.Ions < 2 && !model.IsFlownMixture)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/spaceCharge",
                Constraint = "the mutual force needs at least two trajectories to act between",
                Observed = new ObservedValue(model.Cloud.Ions, "1"),
                Suggestion = "declare a source cloud with \"ions\" of 2 or more, or set "
                    + "\"spaceCharge\": \"none\"",
            });
        }

        var extent = (model.Cloud.TransverseSpreadM * model.Cloud.TransverseSpreadM * 2.0)
            + (model.Cloud.LongitudinalSpreadM * model.Cloud.LongitudinalSpreadM);

        if (extent <= 0.0 && model.Cloud.Ions >= 2)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/source/cloud",
                Constraint = "a packet at a single point has an unbounded self-field, not a large one",
                Observed = new ObservedValue(0.0, "m"),
                Suggestion = "give the cloud a transverseSpread or a longitudinalSpread",
            });
        }

    }


    /// <summary>Validates a declared mixture, and the ways of declaring one twice.</summary>
    /// <remarks>
    /// <para>
    /// A mixture is not a convenience over running a model several times: the populations are
    /// coupled through the potential their total charge raises, which is a thing no sequence of
    /// separate runs computes. So what has to be true of the document is that each population is
    /// completely described - what it is, how it moves, how much of it there is - and that
    /// nothing anywhere else claims to describe the same thing.
    /// </para>
    /// <para>
    /// <b>Every refusal here is a document saying two things.</b> <c>ion</c> beside
    /// <c>species</c> says two different things about what is being transported;
    /// <c>transport.mobility</c> beside <c>species</c> says how "the" ion moves when there
    /// is no "the" ion; a cloud population beside species populations says how many ions
    /// there are twice. None has a reading under which one is a default for the other, so
    /// none is merged.
    /// </para>
    /// </remarks>
    private static List<CompiledSpecies> ValidateSpecies(
        ModelDocument document,
        CompiledGas gas,
        IReadOnlyCollection<string> modes,
        IReadOnlyList<PhaseSurface> timeline,
        SourceValues?[] sources,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        var declared = document.Species;

        if (declared is null || declared.Count == 0)
        {
            return [];
        }

        if (document.Ion is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "a model declares either one ion or several species, never both",
                Suggestion = "remove \"ion\", or remove \"species\" and describe the single ion with "
                    + "\"ion\" and \"transport\": { \"mobility\": ... }",
            });
            return [];
        }

        if (document.Transport?.Mobility is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/mobility",
                Constraint = "a mixture carries a mobility per species, so there is no single one "
                    + "for this to be",
                Suggestion = "move it onto the species it belongs to, or omit it and let each "
                    + "species derive its own from the gas cross section",
            });
            return [];
        }

        // A run that steps no density flies each species as trajectories through the one
        // field (schema 0.28): the masses do not act on one another there, so it is the
        // single-ion run made once a species. What such a run cannot use is refused below.
        var flown = !modes.Contains("diffusion");

        // The cloud's spatial spread still shapes every species' seed - that is geometry, and one
        // source really does emit them all from one place. Its POPULATION is the singular form of
        // exactly what each species now declares, so a document carrying both says how many ions
        // there are twice.
        if (document.Source?.Cloud?.Population is not null)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/cloud/population",
                Constraint = "a mixture's populations are declared per species, so the source cannot "
                    + "also declare one",
                Observed = new ObservedValue(document.Source.Cloud.Population.Value, "1"),
                Suggestion = "remove it; the cloud's spreads still set the shape every species is "
                    + "seeded with",
            });
            return [];
        }

        // The same said on a recording every species starts from.
        if (document.Source?.Recorded?.Population is { } held)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/source/recorded/population",
                Constraint = "a mixture's populations are declared per species, so the recording cannot "
                    + "also declare one",
                Observed = new ObservedValue(held, "1"),
                Suggestion = "remove it, and say how many ions there are with each species' \"population\"",
            });
            return [];
        }

        // A mixture in a timeline is stepped as densities through every phase: there is no
        // conversion of several populations to trajectories and back, so a phase that flies
        // trajectories is refused by name rather than run as the first population.
        //
        // Asked of the resolved timeline, which is the model's `sequence` or a solve's `stages`,
        // whichever declares it: a staged timeline with a trajectory stage is the same run.
        var phaseModes = timeline
            .Select(phase => phase.Mode ?? document.Transport?.Mode ?? "trajectory");

        if (!flown && phaseModes.Any(mode => !string.Equals(mode, "diffusion", StringComparison.Ordinal)))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "several ion populations are stepped as densities in every phase or flown "
                    + "as trajectories in every phase; this timeline has phases of both kinds",
                Suggestion = "set every phase's mode to \"diffusion\", or every phase's to "
                    + "\"trajectory\", or run that sequence with a single \"ion\"",
            });
            return [];
        }

        if (declared.Count < 2)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/species",
                Constraint = "a mixture is two or more populations; one is an ion",
                Observed = new ObservedValue(declared.Count, "1"),
                Suggestion = "add the other populations, or describe this one with \"ion\" and "
                    + "\"transport\": { \"mobility\": ... }",
            });
            return [];
        }

        var compiled = new List<CompiledSpecies>(declared.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < declared.Count; i++)
        {
            var member = declared[i];
            var at = $"/species/{i}";

            if (string.IsNullOrWhiteSpace(member.Name))
            {
                errors.Add(Missing($"{at}/name",
                    "every species needs a name, because a mixture's results are reported by it",
                    "add {\"name\": \"peptide-2+\"}"));
                continue;
            }

            // A source of its own is where a species flown as trajectories starts. Stepped as
            // densities, every population is seeded from the one shape the model's source
            // gives, so a source here would be read by nothing: refused, not ignored.
            if (member.Source is not null && !flown)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/source",
                    Constraint = $"species '{member.Name}' declares a source of its own, and this run steps "
                        + "its species as densities, which are all seeded from the model's one source",
                    Suggestion = "remove it and declare the model's \"source\"; a source for each species "
                        + "is for a run that flies trajectories in every phase",
                });
                continue;
            }

            // The same statement as a population on the model's cloud beside species, made on
            // this species' own cloud or recording: how many ions there are is the species'
            // \"population\".
            if ((member.Source?.Cloud?.Population ?? member.Source?.Recorded?.Population) is { } packet)
            {
                var where = member.Source?.Cloud?.Population is not null ? "cloud" : "recorded";

                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/source/{where}/population",
                    Constraint = $"species '{member.Name}': a mixture's populations are declared per species, "
                        + "so the species' " + (where == "cloud" ? "cloud" : "recording") + " cannot also declare one",
                    Observed = new ObservedValue(packet, "1"),
                    Suggestion = $"remove it, and say how many ions there are with {at}/population",
                });
                continue;
            }

            if (!seen.Add(member.Name))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = $"{at}/name",
                    Constraint = "species names have to be distinct, because results are reported "
                        + "under them",
                    Observed = new ObservedValue(0.0, member.Name),
                    Suggestion = "give this one a different name",
                });
                continue;
            }

            if (member.ChargeNumber == 0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/chargeNumber",
                    Constraint = "an ion cannot have zero charge",
                    Observed = new ObservedValue(0, "1"),
                    Suggestion = "use 1 for a singly charged cation",
                });
                continue;
            }

            if (member.MassToCharge is null)
            {
                errors.Add(Missing($"{at}/massToCharge",
                    "the species' mass-to-charge ratio is required",
                    "add {\"value\": 500, \"unit\": \"Da\"}"));
                continue;
            }

            var massToCharge = TryQuantity(
                member.MassToCharge, $"{at}/massToCharge", Dimension.MassDimension, p, errors);

            if (massToCharge is null)
            {
                continue;
            }

            if (massToCharge.Value.SiValue <= 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/massToCharge",
                    Constraint = "mass-to-charge must be positive",
                    Observed = new ObservedValue(member.MassToCharge.Value, member.MassToCharge.Unit),
                    Suggestion = "supply a positive mass-to-charge ratio",
                });
                continue;
            }

            // Required, not defaulted. What a mixture is for is that the populations push on one
            // another, and a population defaulted to zero would be present in the separation and
            // absent from the space charge - the two halves of the same run disagreeing about
            // whether it is there.
            var rate = Optional(
                member.Rate, $"{at}/rate", Dimension.Dimensionless / Dimension.TimeDimension, p, errors);

            if (rate is null)
            {
                continue;
            }

            if (rate.Value < 0.0)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/rate",
                    Constraint = "a beam's rate cannot be negative",
                    Observed = new ObservedValue(rate.Value, "1/s"),
                    Suggestion = "omit it for a packet alone",
                });
                continue;
            }

            // Flown as trajectories, a species is the cloud's ion count of them: a beam is a
            // density's, and a population is only how many real ions each trajectory stands
            // for, which may be left unsaid.
            if (flown)
            {
                if (rate.Value > 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.SchemaInvalid,
                        Path = $"{at}/rate",
                        Constraint = "a beam of a species is ions added to a density as it is stepped, "
                            + "and this run flies trajectories in every phase",
                        Observed = new ObservedValue(rate.Value, "1/s"),
                        Suggestion = "remove the rate; a source that launches over a time is "
                            + "\"birthWindow\" on the cloud",
                    });
                    continue;
                }

                if (member.Population is < 0.0)
                {
                    errors.Add(new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"{at}/population",
                        Constraint = "a population cannot be negative",
                        Observed = new ObservedValue(member.Population.Value, "1"),
                        Suggestion = "omit it, or say how many ions of this species there are",
                    });
                    continue;
                }

                // A mobility is not needed to fly an ion; one that is declared is still checked.
                compiled.Add(new CompiledSpecies(
                    member.Name,
                    massToCharge.Value.SiValue * Math.Abs(member.ChargeNumber),
                    Quantity.From(member.ChargeNumber, "e").SiValue,
                    ValidateMobility(member.Mobility, $"{at}/mobility", gas, p, errors),
                    member.Population ?? 0.0,
                    0.0)
                {
                    DeclaredPopulation = member.Population,
                    Source = sources[i] is { } own
                        ? new CompiledSource(own.Position, own.Direction, own.Potential, own.EnergyFraction, own.Cloud)
                        : null,
                });
                continue;
            }

            // A species fed by a beam may begin empty; one with neither a packet nor a beam is
            // not there at all.
            var population = member.Population ?? 0.0;

            if (population < 0.0 || (population == 0.0 && !(rate.Value > 0.0)))
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = $"{at}/population",
                    Constraint = "every species in a mixture needs a population, because the "
                        + "populations are what act on one another",
                    Observed = new ObservedValue(population, "1"),
                    Suggestion = "add {\"population\": 1e6}",
                });
                continue;
            }

            var mobility = ValidateMobility(member.Mobility, $"{at}/mobility", gas, p, errors);

            if (mobility is null)
            {
                errors.Add(Missing($"{at}/mobility",
                    $"'{member.Name}' has no mobility and none can be derived: the gas declares no "
                    + "cross section",
                    "declare a mobility on the species, or give the gas a cross section"));
                continue;
            }

            compiled.Add(new CompiledSpecies(
                member.Name,
                massToCharge.Value.SiValue * Math.Abs(member.ChargeNumber),
                Quantity.From(member.ChargeNumber, "e").SiValue,
                mobility,
                population,
                rate.Value) { DeclaredPopulation = member.Population });
        }

        return compiled;
    }

    /// <summary>Validates the declared mobility, or derives one from the gas.</summary>
    /// <remarks>
    /// TRN-1 wants it declared. Deriving it from a cross section is offered because a
    /// model that already declares one for the event-driven mode should not have to
    /// declare a second independent number to run the diffusive one - and because the
    /// two modes then describe the same gas, which is what REG-3's comparison needs
    /// to mean anything. The derivation is marked, so a result computed from it can
    /// say so.
    /// </remarks>
    private static CompiledMobility? ValidateMobility(
        MobilityDocument? declaredMobility,
        string path,
        CompiledGas gas,
        IReadOnlyDictionary<string, Quantity> p,
        List<EinzelError> errors)
    {
        if (declaredMobility?.ZeroField is null)
        {
            // Mason-Schamp, from the cross section, when there is one.
            if (!gas.IsPresent || gas.CrossSectionSi <= 0.0)
            {
                return null;
            }

            return new CompiledMobility(0.0, 0.0, 50.0, Derived: true);
        }

        var declared = declaredMobility;

        var zeroField = TryQuantity(
            declared.ZeroField, path + "/zeroField", Dimension.Mobility, p, errors);

        if (zeroField is null)
        {
            return null;
        }

        if (zeroField.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = path + "/zeroField",
                Constraint = "a mobility must be positive",
                Suggestion = "an ion drifts along the field, not against it; the charge sign is "
                    + "carried by the ion rather than by the mobility",
            });
            return null;
        }

        return new CompiledMobility(
            zeroField.Value.SiValue, declared.Alpha, declared.ValidToTownsend, Derived: false);
    }

    /// <summary>Validates the declared density grid, if there is one.</summary>
    private static CompiledDensityGrid? ValidateDensityGrid(
        DensityGridDocument? grid, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (grid is null)
        {
            return null;
        }

        var minX = TryQuantity(grid.MinX, "/transport/densityGrid/minX", Dimension.LengthDimension, p, errors);
        var minY = TryQuantity(grid.MinY, "/transport/densityGrid/minY", Dimension.LengthDimension, p, errors);
        var maxX = TryQuantity(grid.MaxX, "/transport/densityGrid/maxX", Dimension.LengthDimension, p, errors);
        var maxY = TryQuantity(grid.MaxY, "/transport/densityGrid/maxY", Dimension.LengthDimension, p, errors);

        if (minX is null || minY is null || maxX is null || maxY is null)
        {
            return null;
        }

        if (maxX.Value.SiValue <= minX.Value.SiValue || maxY.Value.SiValue <= minY.Value.SiValue)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/densityGrid",
                Constraint = "a density grid needs a positive extent in both directions",
                Suggestion = "check that maxX exceeds minX and maxY exceeds minY",
            });
            return null;
        }

        if (PlaneMesh.Product(PlaneMesh.RoundUp(grid.IntervalsX) + 1, PlaneMesh.RoundUp(grid.IntervalsY) + 1)
            > VolumeMesh.MaximumNodes)
        {
            errors.Add(PlaneMesh.GridRefusal("/transport/densityGrid", grid.IntervalsX, grid.IntervalsY));
            return null;
        }

        return new CompiledDensityGrid(
            minX.Value.SiValue, minY.Value.SiValue, maxX.Value.SiValue, maxY.Value.SiValue,
            Math.Max(4, grid.IntervalsX), Math.Max(4, grid.IntervalsY));
    }

    /// <summary>Validates the background gas, if one is declared.</summary>
    /// <remarks>
    /// Every field a model may omit has a defensible default except the ones that
    /// decide the physics. A gas with a model and no pressure, or a hard-sphere
    /// model and no cross section, is refused rather than silently treated as
    /// vacuum - a run that quietly ignores a declared gas is the failure that
    /// looks most like success.
    /// </remarks>
    private static CompiledGas? ValidateGas(
        GasDocument? gas, IReadOnlyDictionary<string, Quantity> p, List<EinzelError> errors)
    {
        if (gas is null || gas.Model == "none")
        {
            return CompiledGas.Vacuum;
        }

        if (gas.Model is not ("hardSphere" or "langevin"))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/transport/gas/model",
                Constraint = "a collision model is one of 'none', 'hardSphere', or 'langevin'",
                Observed = new ObservedValue(0.0, gas.Model),
                Suggestion = "'hardSphere' below about 1e-5 mbar, 'langevin' from there to about "
                    + "1e-2 mbar; the mobility description above that is not built",
            });
            return null;
        }

        var pressure = Required(
            gas.Pressure, "/transport/gas/pressure", Dimension.Pressure, p, errors,
            "a gas must declare its pressure", "add {\"value\": 1e-6, \"unit\": \"mbar\"}");

        var mass = Required(
            gas.Mass, "/transport/gas/mass", Dimension.MassDimension, p, errors,
            "a gas must declare the mass of one neutral",
            "add {\"value\": 28.0134, \"unit\": \"Da\"} for nitrogen");

        var temperature = gas.Temperature is null
            ? Quantity.Si(300.0, Dimension.TemperatureDimension)
            : TryQuantity(gas.Temperature, "/transport/gas/temperature",
                Dimension.TemperatureDimension, p, errors);

        var crossSection = gas.CrossSection is null
            ? Quantity.Si(0.0, Dimension.Area)
            : TryQuantity(gas.CrossSection, "/transport/gas/crossSection", Dimension.Area, p, errors);

        var falloff = gas.CrossSectionSpeedExponent is null
            ? Quantity.Si(0.0, Dimension.Dimensionless)
            : TryQuantity(gas.CrossSectionSpeedExponent, "/transport/gas/crossSectionSpeedExponent",
                Dimension.Dimensionless, p, errors);

        var polarizability = gas.Polarizability is null
            ? Quantity.Si(0.0, Dimension.Volume)
            : TryQuantity(gas.Polarizability, "/transport/gas/polarizability", Dimension.Volume, p, errors);

        if (pressure is null || mass is null || temperature is null
            || crossSection is null || falloff is null || polarizability is null)
        {
            return null;
        }

        // At one the collision rate stops depending on speed, which is polarization capture and has
        // a model of its own; past it the rate falls with speed and the scheduler's bound is no bound.
        if (falloff.Value.SiValue is not (>= 0.0 and < 1.0))
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/gas/crossSectionSpeedExponent",
                Constraint = "the power a cross section falls with is at least 0 and less than 1",
                Observed = new ObservedValue(falloff.Value.SiValue, "1"),
                Suggestion = "0 is a rigid sphere and about 0.25 a peptide in helium; for a collision rate that does "
                    + "not depend on speed set \"model\": \"langevin\"",
            });
            return null;
        }

        if (gas.Model != "hardSphere" && falloff.Value.SiValue > 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/gas/crossSectionSpeedExponent",
                Constraint = "only the hard-sphere model has a cross section to fall with speed",
                Observed = new ObservedValue(falloff.Value.SiValue, "1"),
                Suggestion = "leave it out, or set \"model\": \"hardSphere\"",
            });
            return null;
        }

        if (pressure.Value.SiValue <= 0.0 || temperature.Value.SiValue <= 0.0 || mass.Value.SiValue <= 0.0)
        {
            errors.Add(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = "/transport/gas",
                Constraint = "a gas needs a positive pressure, temperature, and neutral mass",
                Suggestion = "set \"model\": \"none\" for vacuum rather than a pressure of zero",
            });
            return null;
        }

        if (gas.Model == "hardSphere" && crossSection.Value.SiValue <= 0.0)
        {
            errors.Add(Missing("/transport/gas/crossSection",
                "the hard-sphere model needs a collision cross section",
                "add {\"value\": 250, \"unit\": \"Å^2\"}, which is a mid-size peptide in nitrogen"));
            return null;
        }

        if (gas.Model == "langevin" && polarizability.Value.SiValue <= 0.0)
        {
            errors.Add(Missing("/transport/gas/polarizability",
                "the Langevin model needs the neutral's polarizability volume",
                "add {\"value\": 1.74, \"unit\": \"Å^3\"} for nitrogen"));
            return null;
        }

        var drift = gas.DriftVelocity is null
            ? Vec3.Zero
            : TryVector(gas.DriftVelocity, "/transport/gas/driftVelocity", Dimension.Velocity, p, errors)
                ?? Vec3.Zero;

        if (gas.VelocityField is { } flow && string.IsNullOrWhiteSpace(flow.Path))
        {
            errors.Add(Missing(
                "/transport/gas/velocityField/path",
                "a velocity field names the file it is read from",
                "add {\"path\": \"flow.vti\"}, relative to this model. VTK ImageData with ASCII "
                + "data, which is what 'einzel export' writes and what ParaView saves with the "
                + "Ascii box ticked"));

            return null;
        }

        var pressureScale = 1.0;

        if (gas.PressureField is { } graded)
        {
            if (string.IsNullOrWhiteSpace(graded.Path))
            {
                errors.Add(Missing(
                    "/transport/gas/pressureField/path",
                    "a pressure field names the file it is read from",
                    "add {\"path\": \"pressure.vti\", \"unit\": \"Pa\"}, relative to this "
                    + "model. VTK ImageData with ASCII data, which is what 'einzel export' writes "
                    + "and what ParaView saves with the Ascii box ticked"));

                return null;
            }

            // Required rather than defaulted to pascals, and this is section 9's own
            // argument rather than a new one: a file read as pascals when it holds
            // mbar is a gas a hundred times too thin, which is entirely plausible and
            // never announces itself. Vacuum work is quoted in mbar and torr at least
            // as often as in pascals.
            if (string.IsNullOrWhiteSpace(graded.Unit))
            {
                errors.Add(Missing(
                    "/transport/gas/pressureField/unit",
                    "a pressure field states what its numbers are in",
                    "add \"unit\": \"Pa\", or \"mbar\", or \"Torr\". A whole array is no less "
                    + "ambiguous than a single number, and this is the same rule that makes "
                    + "{\"energy\": 4000} a validation error"));

                return null;
            }

            if (!UnitRegistry.TryResolve(graded.Unit!, out var unit) || unit is null)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.UnitsUnknown,
                    Path = "/transport/gas/pressureField/unit",
                    Constraint = $"'{graded.Unit}' is not a unit this engine knows",
                    Suggestion = "use 'Pa', 'mbar' or 'Torr'",
                });

                return null;
            }

            if (unit.Dimension != Dimension.Pressure)
            {
                errors.Add(new EinzelError
                {
                    Code = ErrorCodes.UnitsIncompatible,
                    Path = "/transport/gas/pressureField/unit",
                    Constraint = $"'{graded.Unit}' is not a pressure",
                    Suggestion = "use 'Pa', 'mbar' or 'Torr'. The field holds pressures, which "
                        + "become number densities through n = p/kT at the declared temperature",
                });

                return null;
            }

            pressureScale = unit.SiFactor;
        }

        return new CompiledGas
        {
            Model = gas.Model,
            PressureSi = pressure.Value.SiValue,
            TemperatureK = temperature.Value.SiValue,
            MassSi = mass.Value.SiValue,
            CrossSectionSi = crossSection.Value.SiValue,
            CrossSectionSpeedExponent = falloff.Value.SiValue,
            PolarizabilitySi = polarizability.Value.SiValue,
            DriftVelocitySi = drift,
            VelocityFieldPath = gas.VelocityField?.Path,
            VelocityFieldArray = gas.VelocityField?.Array,
            PressureFieldPath = gas.PressureField?.Path,
            PressureFieldArray = gas.PressureField?.Array,
            PressureFieldScale = pressureScale,
            Seed = gas.Seed,
        };
    }
}
