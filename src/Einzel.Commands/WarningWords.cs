using Einzel.Core.Results;

namespace Einzel.Commands;

/// <summary>A warning in the words of somebody looking at an instrument.</summary>
/// <param name="Says">What it means for the number or the picture it is on, as one sentence.</param>
/// <param name="Do">What to do about it, as one sentence; null where there is nothing to do.</param>
public sealed record PlainWarning(string Says, string? Do = null)
{
    /// <summary>Both sentences.</summary>
    public string Text => Do is null ? Says : Says + " " + Do;
}

/// <summary>What each warning code means and what to do about it.</summary>
/// <remarks>
/// <para>
/// A warning is a code, which is for a script to branch on, and a message, which has the numbers
/// and the reasoning of the place that raised it. Neither is what a person beside a picture asks:
/// is this result wrong, and what do I change. The code was what the window showed.
/// </para>
/// <para>
/// <b>These add to the message and do not replace it.</b> The numbers are only in the message, so
/// whoever shows the words shows it as well, and the code, which is what the documentation is
/// indexed by.
/// </para>
/// <para>
/// Beside the commands and not in the window, because <c>einzel report</c> writes a page for a
/// person too. A test holds the table to every warning code there is, in both directions, and what
/// is in quotation marks to the settings the window lists: a key of the file is no help there.
/// </para>
/// </remarks>
public static class WarningWords
{
    /// <summary>The words for a code.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The words, or null for a code with none, which is one this build does not raise.</returns>
    public static PlainWarning? Of(string code) => Table.GetValueOrDefault(code);

    /// <summary>The words for a code, by whether it is said of a result that is wrong or only for the record.</summary>
    /// <param name="code">The code.</param>
    /// <param name="wrong">Whether it is a violation of the model's validity.</param>
    /// <returns>The words, or null for a code with none.</returns>
    /// <remarks>
    /// Two codes are both: an ion that ended elsewhere and a calculation that gave up on it, and how the mesh
    /// for the packet's charge compares with what it should be, which is said whether or not it is wrong.
    /// </remarks>
    public static PlainWarning? Of(string code, bool wrong) => (code, wrong) switch
    {
        ("TRAJECTORY_INCOMPLETE", true) => new(
            "The calculation gave up before the ion's flight was finished, so where and when it ended mean nothing.",
            "Look for a very sharp field change where it stopped, or use a finer mesh."),
        ("spacecharge.grid-resolution", true) => new(
            "The mesh for the packet's own charge is too coarse or too fine, so the push between the ions is wrong.",
            "Use the number of nodes that the details give. Where that is not enough, they say what else to change."),
        _ => Of(code),
    };

    /// <summary>The words for a warning, its own message where there are none.</summary>
    /// <param name="warning">The warning.</param>
    /// <returns>The words.</returns>
    public static PlainWarning Of(ValidityWarning warning)
    {
        ArgumentNullException.ThrowIfNull(warning);

        return Of(warning.Code, warning.Severity == WarningSeverity.ValidityViolation) ?? new PlainWarning(warning.Message);
    }

    /// <summary>Every code that has words.</summary>
    public static IReadOnlyCollection<string> Codes => Table.Keys;

    private static readonly Dictionary<string, PlainWarning> Table = new(StringComparer.Ordinal)
    {
        // The field and its mesh.
        ["field.beyond-declared-depth"] = new(
            "Some ions turn round deeper in the mirror than it is declared to be.",
            "Raise the mirror's voltage or lower the beam's energy. Making it deeper does not help: the ions go deeper with it."),
        ["field.imported-magnet-edge"] = new(
            "The magnetic field read from the file stops dead at the edge of the region it covers.",
            "Export it over a larger region, so that it has died away at the edges, or keep the ions inside."),
        ["field.magnet-hard-edge"] = new(
            "The magnet's field starts and stops at a sharp edge, with none of the spill a real magnet has.",
            "Put the edge at the magnet's effective field boundary."),
        ["field.not-converged"] = new(
            "The electric field was not solved to the accuracy asked for, so nothing computed from it can be relied on.",
            "Use a finer mesh, or look for electrodes that are very thin or nearly touching."),
        ["field.outside-applied-range"] = new(
            "The solved field has voltages higher or lower than anything applied, so it is wrong. Do not use this result.",
            "Change the mesh, and look for electrodes much thinner than a mesh cell."),
        ["field.region-fringe"] = new("At the edge of its region this field fades out by a rule and not by a solved field."),
        ["field.region-potential-step"] = new(
            "One of the fields stops sharply at the edge of its region, so an ion that crosses the edge more than once can gain or lose energy it should not.",
            "Move the edge to where the field is weak, or give the region a fringe."),
        ["field.reused"] = new("To draw this quickly, the field was added up from ones already solved. A full run always solves it afresh."),
        ["field.started-from-solved"] = new("Each field was solved starting from the others in the study, which is faster. It is as accurate as any other, and its last digits differ."),
        ["mesh.face-beside-node-plane"] = new(
            "An electrode's face just misses a line of the mesh, and which side it falls on changes the field near its corners.",
            "Move the face onto that line or slightly past it."),
        ["mesh.node-on-shared-face"] = new(
            "Two electrodes at different voltages, or an electrode and the grounded wall, meet exactly on a line of the mesh, so one had to be chosen there.",
            "Leave a small gap, carry the electrode past the wall, or shift the mesh by a tenth of a cell."),
        ["mesh.not-in-interval"] = new(
            "The error from the mesh is not counted in any uncertainty here.",
            "Check mesh, on the Results tab, works it out again at half the cell size and says how far each figure moves."),
        ["mesh.collisions-differ"] = new(
            "On the finer mesh the ions met other molecules of the gas, which moves figures too: those of one ion by any amount, and those of a cloud by about their uncertainty."),

        // The flight.
        ["convergence.at-resolution"] = new("The answer no longer changes as the steps are made smaller. That is good."),
        ["CONVERGENCE_ORDER_BELOW_NOMINAL"] = new(
            "Taking smaller steps did not improve the answer as quickly as it should.",
            "If the field is solved, try a finer mesh. If the uncertainty is already small enough, leave it."),
        ["ENERGY_DRIFT_EXCEEDS_BUDGET"] = new(
            "The ion's total energy changed along the flight when it should not have, so the time and the end point may be less accurate than usual.",
            "If the field is solved, use a finer mesh. A field that stops at the edge of its region can cause this by itself, and does no harm."),
        ["TRAJECTORY_INCOMPLETE"] = new(
            "The ion did not reach the detector.",
            "That is the answer if it was meant to be held or lost. If not, see where it ended."),
        ["detector.arrivals-beyond-instrument"] = new(
            "Some ions counted as detected crossed the detector's plane outside the instrument: they left through its side, or spread wider than it after its end.",
            "Give a \"detector radius\"."),
        ["detector.arrived-at-further-plane"] = new("The ion ended on one of the further detectors, so the time shown is the time to that one."),
        ["detector.missed"] = new(
            "The ion passed the detector outside its edge.",
            "Move the source or the detector, or make the detector larger."),
        ["detector.radius-as-strip"] = new("This model is a cross-section, so the detector's radius was used as the half-width of a long strip and not as a disk."),
        ["ensemble.degenerate"] = new(
            "Every ion of the cloud is the same, so this is one ion counted many times.",
            "Give an \"ion temperature\", a \"beam width\" or an \"energy spread\"."),
        ["ensemble.integration-incomplete"] = new(
            "The calculation gave up on some of the ions part way, so they are counted as lost when they were not.",
            "Look for very sharp field changes where they stopped, or use a finer mesh."),
        ["ensemble.resampling-failed"] = new("There were too few usable ions to work out an uncertainty.", "Raise \"ions flown\"."),
        ["ensemble.small-sample"] = new("The uncertainty comes from very few ions.", "Raise \"ions flown\"."),
        ["ensemble.too-small-to-resample"] = new("There were too few ions to work out an uncertainty.", "Raise \"ions flown\"."),
        ["ENSEMBLE_INCOMPLETE"] = new("Some ions did not reach the detector, so the peak is only of those that did.", "See where the others were lost."),
        ["ENSEMBLE_SMALL"] = new("Fewer than 100 ions arrived, so the peak's shape is uncertain.", "Raise \"ions flown\"."),
        ["focusing.fit-residual"] = new(
            "This focusing number is not well determined: its error is a large share of its value.",
            "Use a narrower range of energies."),
        ["focusing.indeterminate"] = new("There were too few different energies to work out this focusing number.", "Raise \"ions flown\", so that more energies are."),
        ["mobility.peak-outside-ramp"] = new("The ions came out before or after the ramp and not during it.", "Lengthen the ramp or the time simulated."),
        ["mobility.peak-unresolved"] = new("All the ions came out within one time step, so the peak has no width that can be measured.", "Use a smaller time step."),
        ["mobility.resolving-power-definition"] = new("Resolving power here is the voltage at the peak divided by the peak's width in volts, as if the peak were bell-shaped. Check that a published value is defined the same way."),
        ["PEAK_UNRESOLVED"] = new("All the ions arrived at the same instant, so the peak has no width.", "If they should not have, give an \"ion temperature\", a \"packet length\" or an \"energy spread\"."),
        ["results.no-cloud"] = new("The source launches one ion, so there is no peak and no transmission.", "Raise \"ions flown\" to 300 or so, and give an \"ion temperature\" or an \"energy spread\"."),
        ["results.no-envelope"] = new("Some numbers are left out because they do not apply to this model or its ions."),
        ["spectrum.peak-at-band-edge"] = new("The strongest frequency is at the edge of the range searched, so the true one may be outside it.", "Search a wider range."),
        ["spectrum.record-cut"] = new("The frequency is of the first part of the flight only, because the record of where the ion was filled up.", "Shorten the flight, or read the frequency as that of its beginning."),
        ["spectrum.short-record"] = new("The ion was followed too briefly to pin down its frequency.", "Raise \"longest flight\"."),

        // The gas.
        ["collisions.rate-underestimated"] = new(
            "Some ions moved faster than the collision model allows for, so they had too few collisions and the result is off by an unknown amount.",
            "Lower the voltages if the ions need not be so fast."),
        ["collisions.single-ion-interval"] = new("This is of one ion with one set of random collisions. Another would arrive at a different time and place.", "To see the spread, raise \"ions flown\" and look at when they arrive."),
        ["collisions.sequence-leg"] = new("How many collisions the ions had in this phase."),
        ["gas.flow-extrapolated"] = new("Some ions went outside the region the gas flow file covers, where the flow at its edge was used.", "Use a file that covers the whole path."),
        ["gas.pressure-extrapolated"] = new("Some ions went outside the region the gas pressure file covers, where the pressure at its edge was used.", "Use a file that covers the whole path."),
        ["gas.flow"] = new("Whether it is the gas or the electric field that carries the ions."),
        ["gas.flow-imported"] = new("The gas flow was read from a file.", "Check that the file covers the whole region the ions are in."),
        ["gas.pressure-imported"] = new("The gas pressure was read from a file.", "Check its unit, and that it covers the whole region the ions are in."),
        ["gas.stationary-above-flow-threshold"] = new("At this pressure the gas usually flows and carries ions with it, and here it is standing still.", "Give the gas a velocity, or read its flow from a file."),

        // Which description of the ions suits the pressure.
        ["regime.collisions-outrun-rf"] = new(
            "The ions hit gas more than once in every cycle of the RF, so following them one by one is not a good description here.",
            "Set \"what is followed\" to diffusion, or lower the pressure."),
        ["regime.comparison-incomplete"] = new("Fewer than half the ions arrived in time, so the two ways of calculating cannot be compared.", "Raise \"longest flight\", or raise the field."),
        ["regime.comparison-mismatched-mechanism"] = new("The two calculations use different models of an ion hitting gas, so they would differ even if both were right.", "Use the hard-sphere gas model for both, or give the mobility yourself."),
        ["regime.comparison-outside-band"] = new("At this pressure only one of the two ways of calculating is right, so a difference between them says which is wrong and not how good either is."),
        ["regime.comparison-unmatched-boundaries"] = new("One calculation has walls and the other does not, so they are of different instruments.", "Add the electrodes or walls to the model."),
        ["regime.diffusion-below-validity"] = new("The gas is too thin to follow the ions as a density.", "Set \"what is followed\" to trajectory."),
        ["regime.knudsen-continuum"] = new("The gas is dense enough that how it flows matters.", "Read its flow and pressure from a file, or check that a still, even gas is what you mean."),
        ["regime.model-above-validity"] = new("The gas is thinner than this collision model is meant for.", "Set \"gas\" to hardSphere."),
        ["regime.model-below-validity"] = new("The gas is denser than this collision model is meant for.", "Set \"gas\" to langevin."),
        ["regime.no-gas"] = new("There is no gas in this model, so there is nothing to check."),
        ["regime.no-path"] = new("No ion flew, so there is no path to report the gas along."),
        ["regime.no-trajectory"] = new("This model follows a density, so there is no single path to report the gas along."),
        ["regime.overlap-band"] = new("At this pressure the ions can be followed one by one or as a density, and the two should agree.", "Compare them, on the Gas check tab."),
        ["regime.path-thinned"] = new("Not every collision is listed along this path."),
        ["regime.trajectory-above-validity"] = new(
            "The gas is too dense to follow the ions one by one.",
            "Set \"what is followed\" to diffusion, or lower the pressure."),

        // A density.
        ["density.not-compared"] = new("There is no telling how far off the figures read from the density are, so they are left out.", "Use at least eight intervals along each axis of the density grid."),
        ["diffusion.implicit-not-paying"] = new("The faster way of stepping the density turned out slower for this model.", "Set \"density steps\" back to explicit."),
        ["diffusion.implicit-step"] = new("The density was stepped in long steps, which trades a little accuracy for speed."),
        ["diffusion.implicit-unconverged"] = new("Some of the density's long steps were not worked out fully, so ions may be gained or lost.", "Lower \"density step length\"."),
        ["diffusion.packet-resolution"] = new("How many mesh cells wide the starting packet is."),
        ["diffusion.packet-under-resolved"] = new("The starting packet is only a few mesh cells wide, so it spreads more than it should.", "Use more intervals in the density grid."),
        ["mobility.derived"] = new("The ion's mobility was worked out from its size and not measured.", "Give a measured mobility if you have one."),
        ["mobility.outside-fit"] = new("The field is stronger, for this pressure, than the mobility is known for, so the drift speed is likely wrong.", "Use a mobility measured at these fields, or lower the field."),
        ["transport.no-flight-time"] = new("A density has no single flight time. Its arrival times are listed instead."),
        ["rf.effective-potential"] = new("The RF is treated as the average push it gives over a cycle, allowing for the gas."),
        ["rf.quiver-exceeds-mesh"] = new("The RF shakes the ions further than one mesh cell, so its average push is not a good description here.", "Lower the RF voltage, or raise its frequency."),
        ["secular.no-drive"] = new("There is no RF in this model, so an ion has no secular frequency.", "Add an RF drive, or choose another figure."),

        // Ions fed in, and several kinds of ion.
        ["beam.continuous"] = new("Ions kept being added during the run, so the counts include them and there is no transit time."),
        ["beam.source-in-conductor"] = new("Part of the beam starts inside an electrode and is not added.", "Move the source, or lower \"beam width\"."),
        ["mixture.flown-apart"] = new("Each kind of ion was flown on its own, so they do not push on each other.", "To include that, set \"ions push on each other\" to direct."),
        ["mixture.flown-together"] = new("All the kinds of ion were flown together and push on each other."),
        ["mixture.populations"] = new("Several kinds of ion were followed at once."),
        ["mixture.seed-overlaps-metal"] = new("Some of every kind of ion started inside an electrode and was lost at once.", "Move the source away from the metal, or make it smaller."),

        // The ions' own charge.
        ["spacecharge.approaching"] = new("The packet is nearly dense enough for the ions' own charge to matter."),
        ["spacecharge.charge-outside-grid"] = new("Some ions were outside the box the packet's own charge is worked out in, so their push is only roughly right.", "Make the box larger, or set \"ions push on each other\" to direct."),
        ["spacecharge.clumps"] = new("Each ion flown stands for so many that they knock each other about, as the real ones would not. A trapped cloud spreads and its peaks move.", "Raise \"ions flown\", or lower \"ions in the packet\"."),
        ["spacecharge.clumps-unjudged"] = new("Each ion flown stands for several, and whether they knock each other about as the real ones would not could not be judged, because the packet starts with no thermal motion.", "Give the \"ion temperature\", or raise \"ions flown\" and see that the answer stays."),
        ["spacecharge.grid-resolution"] = new("How the mesh for the packet's own charge compares with the distance between ions."),
        ["spacecharge.grid-thin"] = new("The packet is thinner than one cell of the mesh its own charge is worked out on, so its push is too weak.", "Use more nodes, or set \"ions push on each other\" to direct."),
        ["spacecharge.ignored"] = new(
            "The ions' own charge could change when they arrive by more than a part in a million, and it is left out.",
            "Set \"ions push on each other\" to direct, or lower \"ions in the packet\"."),
        ["spacecharge.image-charges"] = new("The charge the packet draws onto the electrodes is included, and this is how large it was."),
        ["spacecharge.macroparticle-collisions"] = new("Each ion flown stands for many, and they all hit the gas together."),
        ["spacecharge.mean-field"] = new("The ions' own charge is included, as an average over the cloud."),
        ["spacecharge.modeled"] = new("The ions push on each other in this run."),
        ["spacecharge.point-packet"] = new("Many ions start at exactly the same point, so there is no telling how much their charge would change. It is left out.", "Give a \"beam width\" or a \"packet length\". If there is one ion at a time, set \"ions in the packet\" to 1."),
        ["spacecharge.self-field-unconverged"] = new("The field of the ions' own charge was not worked out to the accuracy asked for.", "Use a finer density grid."),
        ["spacecharge.sequenced-packet"] = new("The ions' own charge is included and is worked out again at the start of each phase."),
        ["spacecharge.softening"] = new("How close two of the ions flown have to be before their push on each other is weakened. If that is wider than the packet, their charge is hardly felt.", "Raise \"ions flown\"."),
        ["spacecharge.solve-unconverged"] = new("The field of the packet's own charge was not worked out to the accuracy asked for. This should not happen.", "Please report it."),

        // Phases.
        ["sequence.last-phase-holds"] = new("After the last phase the voltages stay as they are."),
        ["sequence.mode-changes"] = new("In some phases the ions are followed one by one and in others as a density."),
        ["sequence.none"] = new("Nothing in this model changes with time in phases."),
        ["sequence.nothing-eluted"] = new("Almost nothing reached the detector, so there is no arrival time.", "Check that the voltages let the ions out."),
        ["sequence.switches-collapsed"] = new("One phase is too short to be told from an instant, and was skipped.", "Make it longer if it matters."),
        ["transport.azimuth-invented"] = new("Going from a density to single ions, their angles round the axis were chosen at random."),
        ["transport.deposited-outside-grid"] = new("Some ions were outside the density's grid when it took over, and are left out.", "Make the density grid larger."),
        ["transport.mode-changed"] = new("The ions went from being followed one by one to being a density, or back, and some of what was known about them is lost there."),
        ["transport.mode-changed-in-sequence"] = new("During this run the ions went between being followed one by one and being a density, and some of what was known about them is lost there."),
        ["transport.sampled-density"] = new("This density was made from a limited number of ions, so it is a little uneven."),
        ["transport.sequenced-no-flight-time"] = new("A run in phases has no single flight time. See the table of phases."),
        ["transport.velocity-assumed"] = new("Going from a density to single ions, their speeds were taken from the gas temperature. That is right only if they had settled in the gas."),

        // Studies.
        ["boundary.below-acc6"] = new("The edge was found less finely than one part in 500 of the range.", "Ask for a finer resolution."),
        ["boundary.budget-exhausted"] = new("The search for the edge ran out of tries before it was found finely enough.", "Allow more tries, or scan the range to see its shape."),
        ["boundary.multiple-crossings"] = new("There is more than one edge in this range, and only one of them was found.", "Scan the range, then search round one edge at a time."),
        ["boundary.single-crossing-checked"] = new("A few places outside the edge were tried and no other edge was found."),
        ["DRAWS_FAILED"] = new("Some of the varied designs gave no answer, so the spread is only of those that did.", "Look for tolerances so wide that electrodes touch."),
        ["DRAWS_FEW"] = new("Fewer than 100 varied designs were tried, so the spread is rough.", "Try more."),
        ["optimizer.budget-exhausted"] = new("The search stopped before it had settled, so there may be a better value.", "Allow more tries."),
        ["optimizer.failed-evaluations"] = new("Some of the values tried gave no answer.", "Narrow the range to values that work."),
        ["optimizer.flat"] = new("Every value over part of the range is equally good. The middle of that part is given, as the safest."),
        ["optimizer.no-difference"] = new("Every value tried gives the same result, so there is no best one to choose here.", "Look at more places or a narrower range, or choose another figure."),
        ["optimizer.target-not-reached"] = new("Nothing that was tried gives what was asked for. This is the nearest.", "Look at the curve, and try a wider range or more tries."),
        ["optimizer.optimum-at-bound"] = new("The best value is at the end of the range, so a better one may lie beyond it.", "Widen the range."),
        ["parameters.fitted"] = new("Some settings were chosen to make the model match something, so its matching that is not a test of it."),
        ["parameters.guessed"] = new("Some settings are guesses.", "Replace them with real values when you have them."),
        ["scan.no-figure-anywhere"] = new("No value in this range gave an answer.", "Run the model once, to see what the ions do."),
        ["scan.outside-declared-bounds"] = new("Part of the range is outside what the model allows for this setting.", "Keep the range inside its limits."),
        ["study.dry-run"] = new("Nothing was calculated. This is what would be done."),

        // Ions from another run.
        ["source.recorded"] = new("The ions start as another run left them."),
        ["source.recorded-in-conductor"] = new("Some of the ions brought from another run start inside an electrode and are lost at once.", "If the beam is not wider than the opening, check where they are placed and how they are turned."),
        ["source.recorded-mean-in-conductor"] = new("The middle of the ions brought from another run is inside an electrode, so there is no single flight time. The ions themselves are flown."),

        // Pictures.
        ["animation.past-arrival"] = new("The film goes on after the ions have arrived.", "Shorten it."),
        ["animation.stops-short"] = new("The film ends before the ions arrive.", "Lengthen it, if that is not what you want."),
        ["plot.model-changed"] = new("This plot was made before the model was last changed.", "Run it again."),
        ["render.cycle-mean"] = new("The voltages shown are averaged over one cycle of the RF."),
        ["render.cycle-mean-window-moved"] = new("The voltages shown are averaged over a cycle of the RF taken near the start and not at the time asked for."),
        ["render.density-at-instant"] = new("The density is drawn at one instant."),
        ["render.density-empty"] = new("All the ions had gone by this time, so there is no density to draw.", "Choose an earlier time."),
        ["render.extruded-depth"] = new("This model is a cross-section, so how deep the electrodes are drawn is only for looks."),
        ["render.field-at-instant"] = new("The field changes with time, and is drawn at one instant."),
        ["render.first-species"] = new("Only the first kind of ion is shown."),
        ["render.instant-ignored"] = new("The field does not change with time, so the time asked for makes no difference."),
        ["render.interpolant-overshoot"] = new("Right beside an electrode the field reads slightly past the electrode's own voltage. The picture is held to what is applied."),
        ["render.mixed-sequence"] = new("Only the phases with a density are drawn."),
        ["render.no-density"] = new("There is no density to draw at this time.", "Choose a time in a phase that follows one."),
        ["render.ion-colors-overlap"] = new("Ions of different colors ran along the same path, so some colors in the key hardly show."),
        ["render.ions-beside-surface"] = new("Some ions never pass over the part of the plane drawn.", "Move the plane or draw more of it."),
        ["render.ions-off-plane"] = new("The ions fly off this plane, so what they feel is not quite the height they are drawn at.", "Draw the plane they fly in."),
        ["render.ions-over-one-instant"] = new("The ions flew through a changing field, and the surface shows one moment of it or its average."),
        ["render.ions-over-coarse-surface"] = new("The surface is sampled too coarsely for the hills the ions cross."),
        ["render.ions-sampled"] = new("Only some of the ions are drawn, so the surface shows between them."),
        ["render.no-path"] = new("No ion flew far enough to be drawn.", "Check where the source is."),
        ["render.no-space-charge"] = new("These paths are drawn without the ions pushing on each other, which the run includes."),
        ["render.no-trajectories"] = new("This model follows a density, so there are no paths to draw."),
        ["render.path-thinned"] = new("Some paths are drawn with fewer points than were calculated."),
        ["render.phase"] = new("Which phase is drawn."),
        ["render.plane-misses-conductors"] = new("The plane drawn does not cut any electrode.", "Move it to where the metal is."),
        ["render.plateau-disagrees"] = new("Inside an electrode the fields add up to something other than its voltage, because two of them overlap there."),
        ["render.sequence-truncated"] = new("Only the first part of the run is drawn.", "Press Watch run to see all of it."),
        ["render.species-summed"] = new("All the kinds of ion are drawn together, as one density."),
        ["render.surface-flat"] = new("The voltage hardly changes over this plane, so it is drawn flat.", "Move the plane to where the field is."),

        // Probing.
        ["probe.field-at-instant"] = new("The field changes with time, and was read at the start.", "Say at what time to read it."),
        ["probe.inside-conductor"] = new("Some of the points are inside an electrode, where the reading is not the electrode's voltage.", "Move them into the open."),
        ["probe.outside-domain"] = new("Some of the points are outside the region the field was solved in.", "Move them, or make the region larger."),
        ["probe.refused"] = new("The field has no value at some of the points.", "Move them slightly."),

        // Projects, reports and extensions.
        ["extension.attributed"] = new("This number was worked out by an extension and not by Einzel."),
        ["extension.isolation-incomplete"] = new("An extension can read your files and use the network.", "Use only one whose code you have read or whose author you trust."),
        ["project.nothing-run"] = new("Nothing in this project has been run yet.", "Run a model."),
        ["project.orphaned-results"] = new("Some stored results are of models that are no longer here.", "Put the models back if you still need them."),
        ["report.manifest-without-result"] = new("Some runs did not store an answer.", "Run them again."),
        ["report.nothing-run"] = new("There are no stored runs to report.", "Run a model."),
        ["report.result-unreadable"] = new("A stored result cannot be read.", "Run it again, and please report it."),
        ["report.run-interrupted"] = new("A run stopped before it finished.", "Run it again, with a coarser mesh if it takes too long."),
        ["result.preview-tier"] = new("This is a quick, rough answer.", "Do a full run before you use the number."),
    };
}
