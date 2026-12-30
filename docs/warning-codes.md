# Warning and error codes

> Hand-compiled index of the codes `einzel` attaches to errors and warnings, compiled against commit `6ed90fd` from the source in `src/` rather than from the narrative docs. There is no generated registry for warning codes, so this page can drift: check an entry's **Source** line against the code before relying on a detail. Thresholds quoted here are the ones in the source at that commit.

Two families exist. **Upper-case** codes (`UNITS_INCOMPATIBLE`) are error codes, mostly from `Einzel.Core.Errors.ErrorCodes`, plus a few written as literals; two (`TILT_NOT_AVAILABLE`, `NOTHING_TO_EXPORT`) are errors, and nine (`PEAK_*`, `ENSEMBLE_*`, `DRAWS_*`, `TRAJECTORY_INCOMPLETE`, `CONVERGENCE_ORDER_BELOW_NOMINAL`, `ENERGY_DRIFT_EXCEEDS_BUDGET`) are warnings. **Dotted lower-case** codes (`mesh.node-on-shared-face`) are warnings written as string literals where the warning is built. Both families go through the same surface: a code, a message and a severity.

> **The list of codes is held to the source by a test.** `DocumentationWarningCodeTests` (in `tests/Einzel.Cli.Tests`) fails when a code in `src/` has no entry here, when an entry names a code no longer in `src/`, and when the index and the entries disagree. What an entry says about a code is not checked.

## Exit codes

Defined in `src/Einzel.Core/Errors/ExitCode.cs`; the mapping from an error code to an exit code is in `src/Einzel.Cli/Program.cs` (`ExitFor`).

| Exit | Name | Meaning | Error code that maps to it |
| --- | --- | --- | --- |
| 0 | `Success` | The operation completed. Warnings may still be attached. | none |
| 1 | `ValidationFailure` | Model or study failed validation: schema, units, bounds, solvability. Also the default for any error code without a special mapping, and for a missing file or directory. | every other code, including `GRID_TOO_LARGE`, `IO_REFUSED`, `COST_GATE_REFUSED`, `ENGINE_PIN_MISMATCH` |
| 2 | `RegimeViolation` | The transport mode is outside its validity (REG-2). A completed `run` also exits 2 when its flight-time warnings include a `regime.*` ValidityViolation. | `REGIME_INVALID` |
| 3 | `CostGateRefused` | `einzel estimate` found the cost above the threshold (GRD-8). The study itself is not blocked; `--threshold <seconds>` moves the gate. | none (returned by the estimate path directly) |
| 4 | `ConvergenceFailure` | A solve, ensemble or optimization failed to converge, or a `run` did not complete (the integrator gave up); and `solve`, `export` and `test` on a solve whose nodes leave the range of what was applied to it (`field.outside-applied-range`). | `CONVERGENCE_FAILED` |
| 5 | `EnginePinMismatch` | Declared in the enum for UPD-5. **No code path returns it** at this commit. | none |
| 6 | `InternalError` | A defect in the platform. Also returned for an unexpected `IOException` or `UnauthorizedAccessException`. | `INTERNAL_ERROR` |

A run that finishes what it was asked to do exits 0 even if its ions were lost or held: a held trap, a thermalization and a deliberate loss are successes. Only an integrator that gave up exits 4.

## How to read a warning

Every result carries a list of warnings (`ValidityWarning`: code, message, severity). Every failure carries an `EinzelError` (code, JSON-Pointer path, constraint, observed value, suggestion, severity `Info`, `Warning` or `Error`). The code is stable and meant for branching; the message is for reading.

Warning severity ladder (`WarningSeverity`, `src/Einzel.Core/Results/ValidityWarning.cs`):

| Severity | Meaning | Suppressible |
| --- | --- | --- |
| `Advisory` | Advice a caller may not want repeated. | **Yes**, the only one |
| `Qualified` | Usable, but qualified: an unconverged ensemble, a coarse mesh, an approximation near its limit. | No |
| `ValidityViolation` | Computed outside the validity of the model used (GRD-3, REG-2). | No, in any mode |
| `Provenance` | Records how a number was produced or measured (preview tier, third-party extension, engine below the floor, a definition). Travels with the artifact. | No |

Suppressibility is computed from severity, not set by a caller. A non-suppressible warning does not change the exit code by itself (taint, never block); it stays attached to the number it qualifies. One exception: `field.outside-applied-range` says a field is not a solution at all, so the verbs whose product is the field or a pass/fail on it - `solve`, `export` and `test` - exit 4 on it, while `run`, `preview`, figures and studies carry it.

Where warnings appear:

- **Terminal:** `[Severity] code: message`. Advisories go to stdout and everything else to stderr, so redirecting stdout still shows what qualified a number.
- **`--json`:** each warning with `code`, `message`, `severity` (the name on the ladder above) and `suppressible`, from every verb, inside the envelope of the number it qualifies or in a `warnings` list; results on stdout, diagnostics on stderr.
- **Results and manifests:** stored under `results/` with the run; `einzel verify` reads manifests and `einzel report` reads results back.
- **Files and figures:** `.vti` exports carry warnings with severity in the file header; vector figures stamp them on the page and a `ValidityViolation` hatches a band across it; PNG stills carry them in text chunks.
- **`einzel report`:** lists warnings by severity per run; only `ValidityViolation` gets the hatched mark.

Prose elsewhere sometimes abbreviates a code (for example `mobility.outside` for `mobility.outside-fit`); the entries below use the full spelling from the source.

- **The window and `einzel report`:** a sentence for a person first - what the warning means for the
  result and what to do about it - with the message and the code behind **Details** in the window and under it on
  the page. The sentences are in `src/Einzel.Commands/WarningWords.cs`, and `EveryWarningHasPlainWords`
  fails for a warning with none, so a new code needs its words as well as its entry here.

## Index

[`animation.past-arrival`](#animationpast-arrival), [`animation.stops-short`](#animationstops-short), [`beam.continuous`](#beamcontinuous), [`beam.source-in-conductor`](#beamsource-in-conductor), [`boundary.below-acc6`](#boundarybelow-acc6), [`boundary.budget-exhausted`](#boundarybudget-exhausted), [`boundary.multiple-crossings`](#boundarymultiple-crossings), [`boundary.single-crossing-checked`](#boundarysingle-crossing-checked), [`collisions.rate-underestimated`](#collisionsrate-underestimated), [`collisions.sequence-leg`](#collisionssequence-leg), [`collisions.single-ion-interval`](#collisionssingle-ion-interval), [`convergence.at-resolution`](#convergenceat-resolution), [`CONVERGENCE_FAILED`](#convergence_failed), [`CONVERGENCE_ORDER_BELOW_NOMINAL`](#convergence_order_below_nominal), [`COST_GATE_REFUSED`](#cost_gate_refused), [`density.not-compared`](#densitynot-compared), [`detector.arrivals-beyond-instrument`](#detectorarrivals-beyond-instrument), [`detector.arrived-at-further-plane`](#detectorarrived-at-further-plane), [`detector.missed`](#detectormissed), [`detector.radius-as-strip`](#detectorradius-as-strip), [`diffusion.implicit-not-paying`](#diffusionimplicit-not-paying), [`diffusion.implicit-step`](#diffusionimplicit-step), [`diffusion.implicit-unconverged`](#diffusionimplicit-unconverged), [`diffusion.packet-resolution`](#diffusionpacket-resolution), [`diffusion.packet-under-resolved`](#diffusionpacket-under-resolved), [`DRAWS_FAILED`](#draws_failed), [`DRAWS_FEW`](#draws_few), [`ENERGY_DRIFT_EXCEEDS_BUDGET`](#energy_drift_exceeds_budget), [`ENGINE_PIN_MISMATCH`](#engine_pin_mismatch), [`ensemble.degenerate`](#ensembledegenerate), [`ensemble.integration-incomplete`](#ensembleintegration-incomplete), [`ensemble.resampling-failed`](#ensembleresampling-failed), [`ensemble.small-sample`](#ensemblesmall-sample), [`ensemble.too-small-to-resample`](#ensembletoo-small-to-resample), [`ENSEMBLE_INCOMPLETE`](#ensemble_incomplete), [`ENSEMBLE_SMALL`](#ensemble_small), [`extension.attributed`](#extensionattributed), [`extension.isolation-incomplete`](#extensionisolation-incomplete), [`field.beyond-declared-depth`](#fieldbeyond-declared-depth), [`field.imported-magnet-edge`](#fieldimported-magnet-edge), [`field.magnet-hard-edge`](#fieldmagnet-hard-edge), [`field.not-converged`](#fieldnot-converged), [`field.outside-applied-range`](#fieldoutside-applied-range), [`field.region-fringe`](#fieldregion-fringe), [`field.region-potential-step`](#fieldregion-potential-step), [`field.reused`](#fieldreused), [`field.started-from-solved`](#fieldstarted-from-solved), [`focusing.fit-residual`](#focusingfit-residual), [`focusing.indeterminate`](#focusingindeterminate), [`gas.flow-extrapolated`](#gasflow-extrapolated), [`gas.flow-imported`](#gasflow-imported), [`gas.flow`](#gasflow), [`gas.pressure-extrapolated`](#gaspressure-extrapolated), [`gas.pressure-imported`](#gaspressure-imported), [`gas.stationary-above-flow-threshold`](#gasstationary-above-flow-threshold), [`GRID_TOO_LARGE`](#grid_too_large), [`INTERNAL_ERROR`](#internal_error), [`IO_REFUSED`](#io_refused), [`mesh.collisions-differ`](#meshcollisions-differ), [`mesh.face-beside-node-plane`](#meshface-beside-node-plane), [`mesh.node-on-shared-face`](#meshnode-on-shared-face), [`mesh.not-in-interval`](#meshnot-in-interval), [`mixture.flown-apart`](#mixtureflown-apart), [`mixture.flown-together`](#mixtureflown-together), [`mixture.populations`](#mixturepopulations), [`mixture.seed-overlaps-metal`](#mixtureseed-overlaps-metal), [`mobility.derived`](#mobilityderived), [`mobility.outside-fit`](#mobilityoutside-fit), [`mobility.peak-outside-ramp`](#mobilitypeak-outside-ramp), [`mobility.peak-unresolved`](#mobilitypeak-unresolved), [`mobility.resolving-power-definition`](#mobilityresolving-power-definition), [`NOTHING_TO_EXPORT`](#nothing_to_export), [`optimizer.budget-exhausted`](#optimizerbudget-exhausted), [`optimizer.failed-evaluations`](#optimizerfailed-evaluations), [`optimizer.flat`](#optimizerflat), [`optimizer.no-difference`](#optimizerno-difference), [`optimizer.optimum-at-bound`](#optimizeroptimum-at-bound), [`optimizer.target-not-reached`](#optimizertarget-not-reached), [`parameters.fitted`](#parametersfitted), [`parameters.guessed`](#parametersguessed), [`PEAK_UNRESOLVED`](#peak_unresolved), [`plot.model-changed`](#plotmodel-changed), [`probe.field-at-instant`](#probefield-at-instant), [`probe.inside-conductor`](#probeinside-conductor), [`probe.outside-domain`](#probeoutside-domain), [`probe.refused`](#proberefused), [`project.nothing-run`](#projectnothing-run), [`project.orphaned-results`](#projectorphaned-results), [`regime.collisions-outrun-rf`](#regimecollisions-outrun-rf), [`regime.comparison-incomplete`](#regimecomparison-incomplete), [`regime.comparison-mismatched-mechanism`](#regimecomparison-mismatched-mechanism), [`regime.comparison-outside-band`](#regimecomparison-outside-band), [`regime.comparison-unmatched-boundaries`](#regimecomparison-unmatched-boundaries), [`regime.diffusion-below-validity`](#regimediffusion-below-validity), [`regime.knudsen-continuum`](#regimeknudsen-continuum), [`regime.model-above-validity`](#regimemodel-above-validity), [`regime.model-below-validity`](#regimemodel-below-validity), [`regime.no-gas`](#regimeno-gas), [`regime.no-path`](#regimeno-path), [`regime.no-trajectory`](#regimeno-trajectory), [`regime.overlap-band`](#regimeoverlap-band), [`regime.path-thinned`](#regimepath-thinned), [`regime.trajectory-above-validity`](#regimetrajectory-above-validity), [`REGIME_INVALID`](#regime_invalid), [`render.cycle-mean`](#rendercycle-mean), [`render.cycle-mean-window-moved`](#rendercycle-mean-window-moved), [`render.density-at-instant`](#renderdensity-at-instant), [`render.density-empty`](#renderdensity-empty), [`render.extruded-depth`](#renderextruded-depth), [`render.field-at-instant`](#renderfield-at-instant), [`render.first-species`](#renderfirst-species), [`render.instant-ignored`](#renderinstant-ignored), [`render.interpolant-overshoot`](#renderinterpolant-overshoot), [`render.ion-colors-overlap`](#renderion-colors-overlap), [`render.ions-beside-surface`](#renderions-beside-surface), [`render.ions-off-plane`](#renderions-off-plane), [`render.ions-over-coarse-surface`](#renderions-over-coarse-surface), [`render.ions-over-one-instant`](#renderions-over-one-instant), [`render.ions-sampled`](#renderions-sampled), [`render.mixed-sequence`](#rendermixed-sequence), [`render.no-density`](#renderno-density), [`render.no-path`](#renderno-path), [`render.no-space-charge`](#renderno-space-charge), [`render.no-trajectories`](#renderno-trajectories), [`render.path-thinned`](#renderpath-thinned), [`render.phase`](#renderphase), [`render.plane-misses-conductors`](#renderplane-misses-conductors), [`render.plateau-disagrees`](#renderplateau-disagrees), [`render.sequence-truncated`](#rendersequence-truncated), [`render.species-summed`](#renderspecies-summed), [`render.surface-flat`](#rendersurface-flat), [`report.manifest-without-result`](#reportmanifest-without-result), [`report.nothing-run`](#reportnothing-run), [`report.result-unreadable`](#reportresult-unreadable), [`report.run-interrupted`](#reportrun-interrupted), [`result.preview-tier`](#resultpreview-tier), [`results.no-cloud`](#resultsno-cloud), [`results.no-envelope`](#resultsno-envelope), [`rf.effective-potential`](#rfeffective-potential), [`rf.quiver-exceeds-mesh`](#rfquiver-exceeds-mesh), [`scan.no-figure-anywhere`](#scanno-figure-anywhere), [`scan.outside-declared-bounds`](#scanoutside-declared-bounds), [`SCHEMA_INVALID`](#schema_invalid), [`secular.no-drive`](#secularno-drive), [`sequence.last-phase-holds`](#sequencelast-phase-holds), [`sequence.mode-changes`](#sequencemode-changes), [`sequence.none`](#sequencenone), [`sequence.nothing-eluted`](#sequencenothing-eluted), [`sequence.switches-collapsed`](#sequenceswitches-collapsed), [`source.recorded`](#sourcerecorded), [`source.recorded-in-conductor`](#sourcerecorded-in-conductor), [`source.recorded-mean-in-conductor`](#sourcerecorded-mean-in-conductor), [`spacecharge.approaching`](#spacechargeapproaching), [`spacecharge.charge-outside-grid`](#spacechargecharge-outside-grid), [`spacecharge.clumps`](#spacechargeclumps), [`spacecharge.clumps-unjudged`](#spacechargeclumps-unjudged), [`spacecharge.grid-resolution`](#spacechargegrid-resolution), [`spacecharge.grid-thin`](#spacechargegrid-thin), [`spacecharge.image-charges`](#spacechargeimage-charges), [`spacecharge.ignored`](#spacechargeignored), [`spacecharge.macroparticle-collisions`](#spacechargemacroparticle-collisions), [`spacecharge.mean-field`](#spacechargemean-field), [`spacecharge.modeled`](#spacechargemodeled), [`spacecharge.point-packet`](#spacechargepoint-packet), [`spacecharge.self-field-unconverged`](#spacechargeself-field-unconverged), [`spacecharge.sequenced-packet`](#spacechargesequenced-packet), [`spacecharge.softening`](#spacechargesoftening), [`spacecharge.solve-unconverged`](#spacechargesolve-unconverged), [`spectrum.peak-at-band-edge`](#spectrumpeak-at-band-edge), [`spectrum.record-cut`](#spectrumrecord-cut), [`spectrum.short-record`](#spectrumshort-record), [`study.dry-run`](#studydry-run), [`TILT_NOT_AVAILABLE`](#tilt_not_available), [`TRAJECTORY_INCOMPLETE`](#trajectory_incomplete), [`transport.azimuth-invented`](#transportazimuth-invented), [`transport.deposited-outside-grid`](#transportdeposited-outside-grid), [`transport.mode-changed-in-sequence`](#transportmode-changed-in-sequence), [`transport.mode-changed`](#transportmode-changed), [`transport.no-flight-time`](#transportno-flight-time), [`transport.sampled-density`](#transportsampled-density), [`transport.sequenced-no-flight-time`](#transportsequenced-no-flight-time), [`transport.velocity-assumed`](#transportvelocity-assumed), [`UNITS_INCOMPATIBLE`](#units_incompatible), [`UNITS_REQUIRED`](#units_required), [`UNITS_UNKNOWN`](#units_unknown), [`VALUE_OUT_OF_BOUNDS`](#value_out_of_bounds)

## Model validation and errors

### GRID_TOO_LARGE

A solve's mesh - volume or plane - or a particle-in-cell or density grid has more nodes than a solve may hold.

- **Severity:** Error; exits 1
- **Raised by:** `validate` and every verb that reads the model
- **When:** Each axis rounds its interval count up to a power of two from the requested cell size (at least four intervals on a plane axis) and the product exceeds `VolumeMesh.MaximumNodes`. Also raised for `transport.spaceChargeGrid.nodes` and for `transport.densityGrid`'s interval counts.
- **What to do:** Use the cell size the suggestion names (it is checked after a round trip through its own text), or shrink the domain.
- **Source:** `Einzel.Core/Numerics/VolumeMesh.cs:288; Einzel.Core/Model/ModelValidator.Electrodes3D.cs; Einzel.Core/Model/ModelValidator.Transport.cs`

### IO_REFUSED

A file on disk could not be written as asked: the destination exists and the command will not overwrite it, or it cannot be written at all.

- **Severity:** Error; exits 1
- **Raised by:** `new`, `ext register`, and every verb that writes an artifact (`run`, `export`, `render`, studies, `report`)
- **When:** `new` onto a model that exists; `ext register` over an extension that is there; a destination that is a folder, read-only, below a file, or reached through a link that leads nowhere.
- **What to do:** Choose another path, remove what is in the way, or make the folder writable. Nothing about the model is wrong.
- **Source:** `Einzel.Core/Errors/ErrorCodes.cs:69`

### NOTHING_TO_EXPORT

`einzel export --mesh` found no conductor surface to mesh.

- **Severity:** Error
- **Raised by:** `export`
- **When:** The model's solved elements declare no electrodes.
- **What to do:** Only solved elements have geometry; an analytic field is a formula. Add a `solve`, `solve3d` or axisymmetric element.
- **Source:** `Einzel.Commands/ExportCommand.cs:101`

### SCHEMA_INVALID

The document does not satisfy the model schema, or states something inconsistent.

- **Severity:** Error
- **Raised by:** Every verb that loads a model, study or render spec
- **When:** Unparseable or non-object JSON; unrecognized property; wrong type; inconsistent declarations (both `drive` and `drives`, a repeated electrode name in one solve); an unknown transport mode name; a property that belongs to another element kind (`fluxDensity` on a `uniform` element, `capPotential` on anything but a `halfSpaceUniform`, and so on - refused at that property rather than accepted and ignored); a `fringe` on a magnetic element's region; a sequence phase that changes a flux density (B is static in this build).
- **What to do:** Check spelling against `einzel schema` (generated from the document types). By far the commonest code (over 120 sites).
- **Source:** `Einzel.Io/ModelJson.cs:74,90; Einzel.Core/Model/ModelValidator.cs and the files beside it`

### TILT_NOT_AVAILABLE

An axisymmetric solve declares a non-zero `tiltHalfTurns`.

- **Severity:** Error
- **Raised by:** `validate`
- **When:** `tiltHalfTurns` is non-zero on a solve with cylindrical symmetry.
- **What to do:** Use a translational cross-section, or tilt the electrodes.
- **Source:** `src/Einzel.Core/Model/ModelValidator.Electrodes.cs`

### UNITS_INCOMPATIBLE

A value has the wrong physical dimension for its field, or dimensions were combined illegally.

- **Severity:** Error
- **Raised by:** `validate`; parameter and expression evaluation
- **When:** The unit's dimension differs from the field's, or an expression mixes dimensions.
- **What to do:** Supply a unit of the dimension the message states. A mismatch raised inside arithmetic is located by the catching frame, so the path names the parameter or electrode face.
- **Source:** `Einzel.Core/Units/Quantity.cs:88; Einzel.Core/Model/QuantityValue.cs`

### UNITS_REQUIRED

A quantity has no unit.

- **Severity:** Error
- **Raised by:** `validate`, and every verb that loads a model
- **When:** A quantity is given without a unit symbol (empty or whitespace). Also raised for an animation rate with no unit.
- **What to do:** Add a unit such as `mm`, `keV` or `mbar`; the suggestion names examples.
- **Source:** `Einzel.Core/Units/UnitRegistry.cs:206; Einzel.Render/AnimationDocument.cs:108`

### UNITS_UNKNOWN

A unit symbol is not in the unit registry.

- **Severity:** Error
- **Raised by:** `validate` and any verb that loads a model
- **When:** The symbol is not registered.
- **What to do:** The suggestion lists close spellings; check against `einzel schema`.
- **Source:** `Einzel.Core/Units/UnitRegistry.cs:222; Einzel.Core/Model/ModelValidator.cs (TryQuantity)`

### VALUE_OUT_OF_BOUNDS

A value falls outside its declared or physical bounds.

- **Severity:** Error
- **Raised by:** `validate`; scans, studies and outline edits also use it
- **When:** A value is outside the bounds declared on a parameter, or outside a range the validator requires (for example `spaceChargeGrid.padding` not above 1).
- **What to do:** Move the value inside the bound in the constraint, or widen the declared bound.
- **Source:** `Einzel.Core/Model/ModelValidator.cs and the files beside it (about 90 sites across validator, scan, study and outline code)`

## Field solve and mesh

### CONVERGENCE_FAILED

A solve, ensemble, study or optimization did not converge.

- **Severity:** Error; exits 4
- **Raised by:** `export`, field assembly, studies, optimizer, sequenced runs
- **When:** An unconverged solve is exported or built bare; the unperturbed or starting design of a study produces no figure of merit.
- **What to do:** Run `einzel solve` for the residual and convergence factor per element and channel; for a study, check the objective at nominal parameters first.
- **Source:** `Einzel.Fields/FieldAssembly.cs:248; Einzel.Commands/ExportCommand.cs:376; Einzel.Sweeps/ToleranceStudy.cs:169; Einzel.Sweeps/Optimization.cs:304; Einzel.Commands/SequencedRun.cs:795`

### field.beyond-declared-depth

A half-space's ion turns round beyond its declared depth.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** A beam ion (at three sigma of a declared energy spread, else the nominal ion) turns behind the plate because the cap potential is below the beam energy.
- **What to do:** Raise the cap or lengthen the declared depth.
- **Source:** `Einzel.Commands/RunCommand.cs:1050`

### field.imported-magnet-edge

A magnetic field read from a file is exactly zero outside the box its samples cover.

- **Severity:** Qualified
- **Raised by:** `run` and other field-building verbs
- **When:** A model declares an `importedMagnetic` element; raised on every such element. The message gives the map's size, its peak |B|, and the largest |B| among the samples on the box's faces, in tesla and as a share of the peak.
- **What to do:** If the samples on the faces are not zero, an ion crossing a face meets a jump in B the instrument does not have: export the map over a box large enough for the field to have decayed at its faces, or keep the ion's path away from the faces it matters at. If they are zero the message says the edge is not a jump.
- **Source:** `Einzel.Fields/FieldAssembly.cs:416`

### field.magnet-hard-edge

A magnetic element is bounded by a region, which for a magnet is always a hard edge.

- **Severity:** Provenance
- **Raised by:** `run` and other field-building verbs
- **When:** A `uniformMagnetic` element declares a `region`. B is the declared value inside the box and exactly zero outside, with no fringe field.
- **What to do:** Informational. Place the box at the magnet's effective field boundary so the field integral is right; the extra focusing a real fringe gives at an inclined edge is not modeled.
- **Source:** `Einzel.Fields/FieldAssembly.cs:294`

### field.not-converged

A field element's solve stopped short of its tolerance.

- **Severity:** ValidityViolation
- **Raised by:** `run`, `preview`, figures (via `FieldAssembly.BuildReported`)
- **When:** Any solve in the element reports not converged. The bare `FieldAssembly.Build` throws `CONVERGENCE_FAILED` instead.
- **What to do:** Run `einzel solve` for residual and convergence factor per channel; refine or fix the geometry.
- **Source:** `Einzel.Fields/FieldAssembly.cs:606`

### field.outside-applied-range

Mesh nodes of a solved potential lie outside the range of everything applied to the solve.

- **Severity:** ValidityViolation
- **Raised by:** `run`, `preview`, `solve`, `export`, `test`, figures, studies (on `SolveReport.Warnings`, via `FieldAssembly.BuildReported`); and `run`, `test` and studies with `imageCharges: true`, counting the image-charge solves that left a node outside the range of their boundary values
- **When:** After every solve with no source (Laplace), in two and three dimensions and per basis channel of a driven or sequenced geometry: a node more than 1e-9 of the applied scale (or a hundred times the relative residual the solve stopped at, when its document asked for a looser solve, never more than a tenth) outside the range of the fixed nodes, the cut-arm potentials and the zero an unpinned Dirichlet face falls back to, or a node that is not finite, or an applied value that is not finite. About nodes only - the interpolant overshoots near a conductor by construction. A solve with a source (space charge) is exempt. The bare `FieldAssembly.Build` throws `CONVERGENCE_FAILED` with this code leading its constraint instead, which is how `einzel test` meets it; `einzel export` refuses the same way and writes no file; `einzel solve` exits 4 (its `--json` says `withinAppliedRange: false`); `run`, `preview`, figures and studies carry it and exit as they would have. `einzel estimate` times a coarse solve and produces no field, so it does not report it.
- **What to do:** Do not use the result: a potential with no charge in it takes its extremes on its boundaries, exactly so for this discretization, so the solve diverged, stopped far short, or converged on a different problem. Change the cell size so the smallest electrode spans several cells, run `einzel solve` for the per-channel residuals, and report the model.
- **Source:** `src/Einzel.Fields/Solved/MaximumPrinciple.cs`, `Einzel.Transport/Interaction/ImageChargeField.cs:231`

### field.region-fringe

A bounded analytic element has a fringe.

- **Severity:** Provenance
- **Raised by:** `run` and other field-building verbs
- **When:** The region declares `fringe`; the potential is continuous and the field is the gradient of the ramp.
- **What to do:** Informational: a fringe is a declared shape, not a solved one.
- **Source:** `Einzel.Fields/FieldAssembly.cs:289`

### field.region-potential-step

A bounded analytic element's potential steps at the region face.

- **Severity:** Qualified
- **Raised by:** `run` and other field-building verbs
- **When:** A region without a fringe whose potential reaches a non-zero value on its boundary. A single straight crossing is unaffected, but the field is not conservative across the face.
- **What to do:** Place the boundary where the field has decayed, or add a fringe. Treat the energy-drift diagnostic with care.
- **Source:** `Einzel.Fields/FieldAssembly.cs:513`

### field.reused

A field was added up from solutions held earlier in a session, not solved afresh.

- **Severity:** Provenance
- **Raised by:** the shell's viewport redraw; never a command-line verb
- **When:** The session has solved the same geometry before and the applied potentials are a combination of the ones it solved. The field is within the solve's tolerance of a fresh solve and is not the same bits.
- **What to do:** Informational. A number of record comes from a run, which always solves.
- **Source:** `src/Einzel.Fields/Solved/SolveReuse.cs`

### field.started-from-solved

A field of a tolerance sweep was solved starting from the fields the sweep had already solved.

- **Severity:** Provenance
- **Raised by:** `sweep`, where the study says `startFromSolved` or the command `--start-from-solved`
- **When:** An earlier solve of the sweep was on the same mesh. The field is carried to the residual a solve from nothing would have to reach, and is not the same bits.
- **What to do:** Informational. Leave the flag off where every draw must give the bits a run of that instrument gives.
- **Source:** `src/Einzel.Fields/Solved/SolveStarts.cs`

### mesh.collisions-differ

`einzel mesh` compared two flights through a gas, and the gas's collisions are not the same ones in both.

- **Severity:** Qualified
- **Raised by:** `mesh`
- **When:** The model has a gas its ions collide with. The same ions leave the source and the same random stream is drawn from, but a path that differs at all is hit at other moments, so what differs between the two is the mesh and the draw together. A figure of one ion, such as the flight time, is not judged there at all: its interval counts none of the collisions.
- **What to do:** Read a figure that moved by less than its own uncertainty as one that has not been shown to depend on the mesh. Fly more ions to narrow it.
- **Source:** `src/Einzel.Commands/MeshCommand.cs`

### mesh.face-beside-node-plane

A conductor's planar face lies within a thousandth of a cell of a plane of mesh nodes, on the side away from the conductor, without lying on it.

- **Severity:** Qualified
- **Raised by:** `run`, `preview`, `solve`, `export`, figures
- **When:** An uncut arm between two free nodes would be met part way by a conductor widened by `CutLinks.MinimumFraction` (1e-3 of a cell): it passes the edge of a face lying that near its line, or a whole conductor thinner than a cell lying beside it. The face is solved as that far from the plane, and the arm passing its edge runs on to a node a cell beyond, so the mesh sees the edge up to a cell from where it is. A face on the plane (within 1e-9 of a cell), or on the conductor's side of it, has the arm end at the edge, and the field differs by a first-order amount: a step, not a slope.
- **What to do:** Move the face onto the plane of nodes or past it, so the plane lies inside the conductor, or move the solve domain so the plane moves the other way. Moving the face further out on the open side silences the warning and keeps the error: every position out to the next plane of nodes is solved with the arm running past the edge, and nothing warns beyond 1e-3 of a cell. Do not read a sensitivity off a face moved across a plane of nodes.
- **Source:** `Einzel.Fields/Solved/FaceBesideNodePlane.cs:55`

### mesh.node-on-shared-face

A mesh node or stencil arm lies on a face shared by conductors that disagree, or on a grounded domain face a conductor touches.

- **Severity:** Qualified
- **Raised by:** `run`, `preview`, `solve`, `export`, figures
- **When:** Nodes, arms or boundary nodes within 1e-9 of the finest spacing of such a face; which conductor holds them is settled by a rule (a node to the conductor declared last, or on a grounded face to the conductor; an arm to the conductor declared first where the two entries are equal, and to the nearer where they agree only to a rounding) rather than by the geometry, and a face moved off the node by more than that tolerance is solved the other way - a step of up to a cell, not discretization error.
- **What to do:** Move the solve domain by about a tenth of a cell, or leave a gap; at the grounded face, carry the conductor past it or use an edge profile.
- **Source:** `Einzel.Fields/Solved/SharedFaceNodes.cs:84`

### mesh.not-in-interval

The interval on a number computed through a solved field leaves out the mesh; the mesh's share was not estimated.

- **Severity:** Qualified
- **Raised by:** `run`, `preview`, `sweep`, `scan`, `optimize`, `boundary`, and the shell's results view
- **When:** A run normally solves each meshed element again at twice the cell size, flies the same ion through it and adds the movement to the flight time's interval. This is carried on the flight time instead where that difference would not measure the mesh: a flight in gas, a flight that did not end at the detector (on either mesh), an axis already at the two-interval minimum, an electrode thinner than the coarser mesh can hold (its smallest half-extent below that mesh's largest node spacing, so the difference would measure the lost electrode), a companion solve that failed, was refused or did not converge, a companion flight that reached the detector over the ACC-4 energy-drift budget, and every preview, which skips the companion solve. It is also carried on the figures of a cloud flown through a solved field (transmission, resolving power, a trap's confinement), on every figure `FiguresOfMerit.Measure` returns for such a model, and on every evaluation of a study, scan, optimization or boundary search through one, counted per evaluation in the study's warning ledger: none of these solves a second mesh.
- **What to do:** Do not read the interval as the uncertainty of the number. `einzel mesh`, the window's Check mesh, works every figure out again at half the cell size and says how far each moves; the message names the cell size the field was solved at.
- **Source:** `Einzel.Commands/MeshUncertainty.cs:539,568,630`

## Trajectory integration and convergence

### convergence.at-resolution

The two finest refinements agree to within one unit in the last place.

- **Severity:** Provenance
- **Raised by:** `run`, studies
- **When:** `ConvergenceResidual` reports at resolution; the interval is a double-precision floor.
- **What to do:** Informational; the value is at least as good as the interval says.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:183`

### CONVERGENCE_ORDER_BELOW_NOMINAL

The tolerance ladder's observed order is under half the nominal order.

- **Severity:** Qualified
- **Raised by:** `run`, `test`, studies
- **When:** Not at resolution, finite, and `observedOrder < 0.5 * NominalOrder`.
- **What to do:** The message carries advice from the field: a gridded field says refine the mesh; an analytic field has no grid, so the floor is arithmetic or a discontinuity the ladder straddles.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:208`

### ENERGY_DRIFT_EXCEEDS_BUDGET

Relative energy drift exceeds the ACC-4 budget (1e-6).

- **Severity:** ValidityViolation
- **Raised by:** `run`, `test`, studies
- **When:** `energyDrift > EnergyDriftBudget`. In a gas the drift is measured between collisions, against the energy after the last one, so a collision's own change is not counted. The value is absent (not zero) for driven fields and for at-rest launches with no conserved scale, until a first collision gives one.
- **What to do:** Tighten tolerance or refine the mesh; a 4 mm Astral cell sits just above budget.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:220`

### TRAJECTORY_INCOMPLETE

An integration ended other than at the stopping surface.

- **Severity:** Qualified if the run completed (struck an electrode, or still held at the time limit); ValidityViolation if the integrator gave up (step underflow, step budget)
- **Raised by:** `run`, `preview`, `test`, studies
- **When:** `run.Outcome != StopConditionMet`; severity from `TrajectoryOutcome.Completed()`.
- **What to do:** Qualified: read transmission, itemized losses and `confined`; that is the result. ValidityViolation: refine tolerances or investigate the step collapse; the numbers stop part way.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:263`

### detector.arrivals-beyond-instrument

Counted arrivals crossed the detector plane outside the shadow of every solved domain.

- **Severity:** Qualified
- **Raised by:** `run`, `test` (on the assertion whose figure earned it), `preview`, `compare` (its trajectory side), the viewport and `render still` (over the bundle drawn), studies, sequenced runs (once per trajectory phase that earned it, the message prefixed `trajectory phase N:`)
- **When:** The detector declares no `radius`, the model has at least one solved domain, and an ion counted as arrived crossed the plane where the line through it along the detector normal misses the bounding box of all solved domains (grown to hold the source and the detector point; a cross-section is unbounded along z, and along x too where its extrusion is tilted; a cylindrical solve is revolved; a mirrored half is included; a bounded analytic element's region is included; and the box is unbounded along every axis an unbounded analytic field can push an ion - a uniform field along its own components, a half-space along its normal, a magnetic field across itself, an ideal quadrupole across its axis, a quadro-logarithmic field along all three). The message gives how many of the arrivals and the farthest distance from the detector point.
- **What to do:** Those ions left the solved geometry through its side, or spread wider than it after its exit, and a plane with no edge counted them. Declare `/detector/radius`; they are then itemized as the loss `missed the detector`.
- **Source:** `Einzel.Commands/DetectorTally.cs:151`

### detector.arrived-at-further-plane

The single flown ion ended on a further detector plane, not on the detector's own.

- **Severity:** Qualified
- **Raised by:** `run`, `preview`
- **When:** `/detector/planes` declares further planes and the nominal ion crossed one of them before the detector's own plane, inside that plane's radius where it declares one. The message names the plane.
- **What to do:** Nothing if that is where the ion is meant to go. The flight time printed is the time to that plane, and is not comparable with a time to the detector's own plane.
- **Source:** `Einzel.Commands/DetectorTally.cs:313`

### detector.missed

The single flown ion crossed the detector plane outside the declared radius.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** `/detector/radius` is declared and the nominal ion's crossing is farther than that from `planePoint`. The outcome reads `MissedDetector`. The same of a further plane (`/detector/planes/N/radius`), which the message then names.
- **What to do:** The flight time printed is the time to the plane, not an arrival. As a figure of merit the same ion has no flight time. Move the source or the detector, or widen the radius.
- **Source:** `Einzel.Commands/DetectorTally.cs:199`

### detector.radius-as-strip

A diffusive run on a cross-section applied the detector's radius as a strip, not a disk.

- **Severity:** Qualified
- **Raised by:** `run` (diffusive and sequenced)
- **When:** `/detector/radius` is declared, the density grid is a cross-section (not cylindrical), whatever the radius's width against the collecting face. Where the face is wider than the radius, density crossing it farther than the radius from the detector point, measured along the face, is the loss `missed the detector`; where the radius reaches past both ends of the face the strip covers it and the density loses nothing to it, and the note is still said, because a trajectory run of the same model rejects a crossing whose z puts it outside the disk. On a mirrored half - a grid whose lower y edge is at or above zero, and so reflecting - a radius whose center is off that edge is refused, since every collected cell stands for its image too. On a cylindrical grid the face coordinate is the radius, the window is the disk, and nothing is said.
- **What to do:** Nothing if a slit is what is meant. A cross-section's density is uniform along z, so a disk cannot be measured in it; a trajectory run of the same model measures the disk, and the two modes do not count the same detector.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1162`, `Einzel.Commands/DiffusionRun.cs:1177`

## Analysis and figures of merit

### ensemble.degenerate

An ensemble of N ions is really one ion.

- **Severity:** Provenance
- **Raised by:** figures of merit in studies
- **When:** The source starts at rest or the energy spread is zero, so every member is identical.
- **What to do:** Declare a cloud with a temperature or spatial spread; an energy spread cannot move an ion with no energy.
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:2695`

### ensemble.integration-incomplete

The integrator gave up on some members of an ion cloud part way through their flight.

- **Severity:** ValidityViolation
- **Raised by:** `run`, `results`, figures of merit in studies
- **When:** Any cloud member ends as a step-size underflow or an exhausted step budget. A space-charge packet advances on one shared step, so every member still in flight stops at that instant together. The run is marked not completed.
- **What to do:** The transmission, peak, emittance and confined fraction are of the ions that were left, and the members counted as "step size underflow" in the loss table were not lost to anything the instrument did. Look for a field jump the step cannot resolve, a tolerance tighter than double precision can meet, a drive faster than twenty smallest steps a period, or a step budget too small for the flight.
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:1384`

### ensemble.resampling-failed

Resampling produced fewer than two usable replicates.

- **Severity:** ValidityViolation
- **Raised by:** `results`
- **When:** `replicated.Count < 2`.
- **What to do:** Increase the sample; check the figure is computable on resampled clouds.
- **Source:** `Einzel.Analysis/Bootstrap.cs:154`

### ensemble.small-sample

The bootstrap interval comes from a very small sample.

- **Severity:** Qualified
- **Raised by:** `results`
- **When:** Sample count is at least two but small; read the interval as an order of magnitude.
- **What to do:** Launch more ions.
- **Source:** `Einzel.Analysis/Bootstrap.cs:179`

### ensemble.too-small-to-resample

A bootstrap interval was requested on fewer than two observations.

- **Severity:** ValidityViolation
- **Raised by:** `results`, figures with an envelope
- **When:** `sample.Count < 2`. The zero interval is absence of information, not certainty.
- **What to do:** Launch more ions (declare a cloud).
- **Source:** `Einzel.Analysis/Bootstrap.cs:120`

### ENSEMBLE_INCOMPLETE

Some launched ions did not reach the detector.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** `Arrived < Launched`; the resolving power describes survivors only.
- **What to do:** Read the itemized losses; do not compare across runs with different survivors.
- **Source:** `Einzel.Analysis/ArrivalTimePeak.cs:190`

### ENSEMBLE_SMALL

Fewer than 100 ions arrived.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** `Arrived < 100`.
- **What to do:** Raise `ions`; the interval reflects the small sample but the shape may be unresolved.
- **Source:** `Einzel.Analysis/ArrivalTimePeak.cs:199`

### focusing.fit-residual

The energy-scan fit for a focusing coefficient is poor.

- **Severity:** Qualified
- **Raised by:** focusing-coefficient figures
- **When:** The coefficient's own standard error exceeds a tenth of its magnitude (so a canceled coefficient, such as c1 at a first-order focus, is flagged too).
- **What to do:** Do not trust the binding order; narrow the energy range.
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:1008`

### focusing.indeterminate

A focusing coefficient cannot be given an uncertainty, so none is reported.

- **Severity:** ValidityViolation
- **Raised by:** focusing-coefficient figures
- **When:** The scan's powers of the offset are linearly dependent, or the fit has no residual degrees of freedom left.
- **What to do:** Scan more distinct energies (raise `ions` for a no-cloud sweep).
- **Source:** `src/Einzel.Commands/FiguresOfMerit.cs`

### mobility.peak-outside-ramp

The arrival peak lies outside the declared ramp.

- **Severity:** Qualified
- **Raised by:** `mobilityResolvingPower`
- **When:** Peak before the ramp start or after its end; no resolving power is reported.
- **What to do:** Lengthen the ramp or the simulated window.
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:2255`

### mobility.peak-unresolved

All arrivals fall within one solver step.

- **Severity:** Qualified
- **Raised by:** `mobilityResolvingPower`
- **When:** FWHM is not positive.
- **What to do:** Refine the density step (smaller implicit gain).
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:2274`

### mobility.resolving-power-definition

States how mobility resolving power was computed.

- **Severity:** Provenance
- **Raised by:** `mobilityResolvingPower`
- **When:** Attached whenever the figure is computed against a ramp.
- **What to do:** Read the definition before comparing with a published R.
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:2240`

### PEAK_UNRESOLVED

Every arrival lies within floating-point resolution, so the peak width is zero.

- **Severity:** Qualified
- **Raised by:** `run` (Class T figures)
- **When:** The arrival-time peak has no resolvable spread; resolving power is reported absent.
- **What to do:** Expected for a field-free slit. If something should spread arrivals, check the cloud and energy spread; `ensemble.degenerate` flags the one-ion case.
- **Source:** `Einzel.Analysis/ArrivalTimePeak.cs:303`

### results.no-cloud

The model declares no ion cloud.

- **Severity:** Provenance
- **Raised by:** `results`
- **When:** No cloud; acceptance is swept deterministically with no sampling interval.
- **What to do:** Declare a cloud for ensemble figures.
- **Source:** `Einzel.Commands/ResultsCommand.cs:345`

### results.no-envelope

Some figures are not reported by `results`.

- **Severity:** Provenance
- **Raised by:** `results`
- **When:** This run did not produce them with an uncertainty: a trap's figures of a beam, a cloud's of a single ion, any figure of flown ions where the run stepped a density. The energy drift is always among them.
- **What to do:** Nothing, unless one you expected is named. Then check that the source has a cloud and that `transport.mode` is the one you meant.
- **Source:** `Einzel.Commands/ResultsCommand.cs:332`

### spacecharge.charge-outside-grid

Part of the packet lay outside the particle-in-cell box.

- **Severity:** Qualified up to 1 % of the charge outside at a solve, else ValidityViolation
- **Raised by:** `run`, `test` and studies with `spaceCharge: pic`, and a sequenced phase that flies a packet
- **When:** Any charge deposited outside the box at a solve, or any member gathered outside it; such members feel the rest of the packet as a point charge at its center.
- **What to do:** Raise `spaceChargeGrid.padding`, or find why the packet has stragglers; `spaceCharge: direct` has no box.
- **Source:** `Einzel.Transport/Interaction/ParticleInCell.cs:262`

### spacecharge.grid-thin

The packet is thinner along some direction than a grid cell.

- **Severity:** ValidityViolation
- **Raised by:** `run`, `test` and studies with `spaceCharge: pic`, and a sequenced phase that flies a packet
- **When:** On any gather while half the packet is in flight, its smallest principal spread is under half that of a ball of its RMS radius and the cell is wider than it.
- **What to do:** Raise `spaceChargeGrid.nodes`, or use `spaceCharge: direct`, which has no grid.
- **Source:** `Einzel.Transport/Interaction/ParticleInCell.cs:282`

### spacecharge.image-charges

The charge the packet draws onto the electrodes is in its self-field, and this is what was solved to put it there.

- **Severity:** Qualified
- **Raised by:** `run`, `test` and studies with `imageCharges: true`, and a sequenced phase that flies a packet
- **When:** Always with `imageCharges: true`. It gives the number of image-potential solves, their multigrid cycles and wall-clock seconds, the mesh, the criterion the potential was held by, and the largest image field met at a member against the field at the surface of a uniform ball of the packet's charge and RMS size. It also says where a mirror face was given zero normal derivative and how often the packet's centroid was outside the solved box, where no image force is applied.
- **What to do:** Read the ratio: where it is a percent or less the images are a small correction and the free-space self-field was nearly the whole of it. The image field is good to about 9, 2 and 0.5 percent with the packet 2, 4 and 8 cells from a flat conductor, so near a surface refine the element's `cellSize`.
- **Source:** `Einzel.Transport/Interaction/ImageChargeField.cs:212`

### spacecharge.solve-unconverged

A particle-in-cell Poisson solve, or an image-charge solve, stopped short of its tolerance.

- **Severity:** ValidityViolation
- **Raised by:** `run`, `test` and studies with `spaceCharge: pic` or `imageCharges: true`, and a sequenced phase that flies a packet
- **When:** Any solve ending at its cycle limit without converging.
- **What to do:** Report it: the shipped limits (60 cycles for the packet's own grid, 200 for an image solve) should not be reached.
- **Source:** `Einzel.Transport/Interaction/ParticleInCell.cs:272`, `Einzel.Transport/Interaction/ImageChargeField.cs:221`

### spectrum.peak-at-band-edge

The strongest secular line is within one resolution width of the searched band's edge.

- **Severity:** ValidityViolation
- **Raised by:** `secularFrequencyX|Y|Z`
- **When:** Line within `ResolutionHz` of either end of the band.
- **What to do:** Widen the band and see whether the peak moves.
- **Source:** `Einzel.Analysis/SecularSpectrum.cs:214`

### spectrum.record-cut

The record a frequency is read from was full before the flight ended.

- **Severity:** Qualified
- **Raised by:** `secularFrequencyX|Y|Z`, `oscillationFrequencyX|Y|Z`
- **When:** The recorder reached its capacity: 200,000 points for a secular frequency, 16,384 for an oscillation. The message says how much of the flight the record holds.
- **What to do:** Read it as the frequency over that part of the flight, or shorten the flight.
- **Source:** `Einzel.Commands/FiguresOfMerit.Envelopes.cs:318`

### spectrum.short-record

The record is too short to locate the line to 5%.

- **Severity:** Qualified
- **Raised by:** `secularFrequencyX|Y|Z`
- **When:** `ResolutionHz > 0.05 * line`; fewer than about twenty cycles observed.
- **What to do:** Lengthen the flight or hold.
- **Source:** `Einzel.Analysis/SecularSpectrum.cs:226`

## Regime, gas and collisions

### collisions.rate-underestimated

A sampled relative speed exceeded the null-collision bound.

- **Severity:** ValidityViolation
- **Raised by:** `run` in a gas; also `preview`, the viewport and `render still`, and `einzel regime`, which fly the same streams
- **When:** `boundExceeded`: the collision rate was too low for at least one event, biasing every dependent result.
- **What to do:** Treat results as biased; an ion far faster than thermal outruns the bound.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:410`

### collisions.single-ion-interval

When or where a single ion arrives in a gas is one collisional history.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** A gas is present and one ion is flown; the interval is integrator convergence, not arrival spread.
- **What to do:** Declare an ion cloud for a distribution.
- **Source:** `Einzel.Commands/RunCommand.cs:2350`

### gas.flow-extrapolated

A collision was drawn outside the imported velocity field.

- **Severity:** Qualified
- **Raised by:** `run`; also `preview`, the viewport and `render still`, and `einzel regime`
- **When:** `sampledOutsideFlow`; the edge value is continued.
- **What to do:** Widen the imported field past the tracked region.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:433`

### gas.pressure-extrapolated

A collision was drawn outside the imported pressure field.

- **Severity:** Qualified
- **Raised by:** `run`; also `preview`, the viewport and `render still`, and `einzel regime`
- **When:** `sampledOutsideDensity`.
- **What to do:** Widen the imported field past the tracked region.
- **Source:** `Einzel.Transport/Integration/FlightTimeStudy.cs:421`

### regime.collisions-outrun-rf

More than one collision per RF cycle.

- **Severity:** ValidityViolation (a completed `run` exits 2)
- **Raised by:** `run`
- **When:** `CollisionsPerRfCycle > 1`, counted against the fastest generator that feeds an electrode in some phase; the pseudopotential picture does not apply to trajectories.
- **What to do:** Use the diffusive mode with the effective potential, or lower the pressure.
- **Source:** `Einzel.Transport/Collisions/RegimeDiagnostics.cs:264`

### regime.comparison-incomplete

Less than half the ions or density arrived inside the flight-time ceiling.

- **Severity:** ValidityViolation
- **Raised by:** `compare`
- **When:** Either transmission is below 0.5; a mean transit over a subset is not a transit time.
- **What to do:** Raise the flight-time ceiling or the field.
- **Source:** `Einzel.Commands/ModeComparison.cs:207`

### regime.comparison-mismatched-mechanism

Event-driven Langevin is compared with a mobility derived from a rigid-sphere cross section.

- **Severity:** ValidityViolation
- **Raised by:** `compare`
- **When:** Derived mobility with `gas.model == langevin`.
- **What to do:** Declare a mobility explicitly, or use the hard-sphere model on both sides.
- **Source:** `Einzel.Commands/ModeComparison.cs:159`

### regime.comparison-outside-band

The comparison pressure is outside the overlap band.

- **Severity:** ValidityViolation
- **Raised by:** `compare`
- **When:** Pressure outside `[OverlapMbar, DiffusiveMbar]` (1e-3 to 1e-2 mbar).
- **What to do:** Move into the band, or read the disagreement as saying which mode is wrong.
- **Source:** `Einzel.Commands/ModeComparison.cs:220`

### regime.comparison-unmatched-boundaries

The diffusive run has walls and the trajectory run does not.

- **Severity:** ValidityViolation
- **Raised by:** `compare`
- **When:** No declared geometry and more than 5% of the density absorbed at the grid edge.
- **What to do:** Declare electrodes or a detector so both modes see the same instrument.
- **Source:** `Einzel.Commands/ModeComparison.cs:195`

### regime.diffusion-below-validity

The diffusive mode is run below its validity pressure.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`
- **When:** Pressure below `OverlapMbar`; ions may cross without colliding.
- **What to do:** Use trajectory integration.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1185`

### regime.knudsen-continuum

Knudsen number below 1: a gas molecule meets another before it crosses the space between the metal, so the gas flows as a fluid.

- **Severity:** Qualified
- **Raised by:** `run`, `preview`, pictures, `regime`, `mesh`, every study and `test` of flown ions
- **When:** `Knudsen < 1` and finite: the gas's own free path over the width of the space it is in, not the ion's. The message says whether the run treats the gas as still and uniform.
- **What to do:** Import a gas velocity/pressure field, or use the diffusive mode.
- **Source:** `Einzel.Transport/Collisions/RegimeDiagnostics.cs:250`

### regime.model-above-validity

Langevin capture is declared below the crossover.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** `gas.model == Langevin` and pressure below `LangevinMbar`; will over-damp and miss the arrival-time pedestal.
- **What to do:** Declare the hard-sphere model.
- **Source:** `Einzel.Transport/Collisions/RegimeDiagnostics.cs:285`

### regime.model-below-validity

Hard-sphere scattering is declared above the Langevin crossover.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** `gas.model == HardSphere` and pressure above `LangevinMbar`; will under-damp.
- **What to do:** Declare the Langevin model.
- **Source:** `Einzel.Transport/Collisions/RegimeDiagnostics.cs:274`

### regime.no-gas

The model declares no gas.

- **Severity:** Provenance
- **Raised by:** `regime`
- **When:** `!gas.IsPresent`; there are no regime numbers to report.
- **What to do:** Informational: vacuum is always trajectory territory.
- **Source:** `Einzel.Commands/RegimeCommand.cs:142`

### regime.no-path

No trajectory was produced to report along.

- **Severity:** Provenance
- **Raised by:** `regime`
- **When:** The path is empty.
- **What to do:** Informational (RND-8: a diffusive model has no path).
- **Source:** `Einzel.Commands/RegimeCommand.cs:177`

### regime.no-trajectory

The transport mode computes a density, so there is no path to report along.

- **Severity:** Provenance
- **Raised by:** `regime`
- **When:** The mode does not produce trajectories.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/RegimeCommand.cs:163`

### regime.overlap-band

The pressure is inside the band where both transport descriptions apply.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** Pressure above `OverlapMbar` and not above `DiffusiveMbar`.
- **What to do:** Run `einzel compare` (REG-3) to report the disagreement. (The message text still says the comparison cannot be made.)
- **Source:** `Einzel.Transport/Collisions/RegimeDiagnostics.cs:236`

### regime.path-thinned

The regime profile's path was thinned to the points a profile carries.

- **Severity:** Provenance
- **Raised by:** `einzel regime`
- **When:** The flight recorded more than four points per sample asked for, which happens in a gas: every collision is a recorded kink. Thinned evenly by index; the first and last points are kept, and the regime numbers are measured at the kept points only.
- **What to do:** Ask for more samples to keep more of the collisions.
- **Source:** `src/Einzel.Commands/RegimeCommand.cs` (`Flown`)

### regime.trajectory-above-validity

Trajectory integration is run above 1e-2 mbar.

- **Severity:** ValidityViolation (a completed `run` exits 2)
- **Raised by:** `run`; also `render section`, `render animation`, `preview`, the viewport, `render still`, and every study and `test` of flown ions
- **When:** Pressure above `DiffusiveMbar`.
- **What to do:** Use `"mode": "diffusion"` at this pressure.
- **Source:** `Einzel.Transport/Collisions/RegimeDiagnostics.cs:227`

### REGIME_INVALID

The requested transport mode, or operation, is outside its validity for the model.

- **Severity:** Error; exits 2
- **Raised by:** `compare`, viewport watch, `render animation`, diffusive RF, transport mode lookup
- **When:** (a) a comparison is asked of a model with no gas; (b) a viewport watch is asked of a trajectory model; (c) an animation is asked of a diffusive model; (d) a diffusive RF well is asked of a non-monochromatic drive; (e) a transport mode is named that is declared but not built; (f) a model declaring a magnetic field is asked of a path that cannot apply v x B - the diffusive mode (as the transport mode or in any sequence phase, so also a mode-changing sequence), space charge (`direct` or `pic`), or `einzel compare` - refused at the magnet's own `/fields/N` by the validator, and by `MagneticRefusal` in the engine for a caller that bypasses it.
- **What to do:** The constraint names which applies and the verb to use instead. The CLI maps this code to exit 2 wherever it surfaces.
- **Source:** `Einzel.Commands/ModeComparison.cs:119; Einzel.Commands/ViewportCommand.cs:443; Einzel.Render/AnimationRenderer.cs:327; Einzel.Transport/Diffusion/PonderomotiveField.cs:125; Einzel.Transport/ITransportMode.cs:151; Einzel.Core/Model/ModelValidator.Fields.cs (ValidateMagneticTransport); Einzel.Fields/Magnetic/IMagneticField.cs (MagneticRefusal)`

## Diffusive mode

### density.not-compared

A density's figures were read and are left out, because no coarser grid could be stepped to say how far they move.

- **Severity:** Qualified
- **Raised by:** the window's results pane
- **When:** `densityGrid` has four intervals along an axis, the fewest a density is stepped on, so that a grid half as fine is the same along it; or the coarser run was refused.
- **What to do:** Give `densityGrid` eight intervals or more along each axis. `einzel test` and studies still read the figures, which there carry no interval.
- **Source:** `Einzel.Commands/FiguresOfMerit.Envelopes.cs:569`

### diffusion.implicit-not-paying

The implicit step cost more than it saved.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`
- **When:** `perStep >= result.StepGain`.
- **What to do:** Use the explicit scheme.
- **Source:** `Einzel.Commands/DiffusionRun.cs:433`

### diffusion.implicit-step

The density was stepped implicitly.

- **Severity:** Provenance
- **Raised by:** diffusive `run` with `densityStep.scheme: implicit`
- **When:** The implicit scheme was selected; reports gain, steps and sweeps per step.
- **What to do:** Informational; the error is first order in the step.
- **Source:** `Einzel.Commands/DiffusionRun.cs:416`

### diffusion.implicit-unconverged

An implicit step's inner solve stopped while still moving the density.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`
- **When:** `WorstSweepChange > 1e-8`.
- **What to do:** Lower the gain; the ion ledger closes only to that level.
- **Source:** `Einzel.Commands/DiffusionRun.cs:445`

### diffusion.packet-resolution

Reports how many cells wide the packet is.

- **Severity:** Provenance
- **Raised by:** diffusive `run`
- **When:** Always, whether or not it is a problem.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1298`

### diffusion.packet-under-resolved

Fewer than 4 cells across the packet.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`
- **When:** `cells < 4`; the width is the mesh's rather than the model's.
- **What to do:** Raise `densityGrid.intervalsX`.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1315`

### gas.flow

Reports whether the gas or the field carries the ions.

- **Severity:** Provenance
- **Raised by:** diffusive `run`
- **When:** The gas is flowing; gives the ratio of bulk gas speed to maximum field drift.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1096`

### gas.flow-imported

The neutral velocity is read from an imported field.

- **Severity:** Qualified
- **Raised by:** diffusive `run`
- **When:** `gas.Flow` is a sampled field; reports the fraction of the tracked region that was extrapolated.
- **What to do:** Check the overhang fraction; widen the imported box if non-zero.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1035`

### gas.pressure-imported

The gas density is read from an imported pressure field.

- **Severity:** Qualified
- **Raised by:** diffusive `run`, studies
- **When:** A pressure field is declared; the declared pressure is the mobility reference and mobility goes as 1/n.
- **What to do:** Check the field's unit and extent.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1064`

### gas.stationary-above-flow-threshold

A stationary gas is used above 1e-2 mbar.

- **Severity:** Qualified
- **Raised by:** diffusive `run`
- **When:** Pressure above `DiffusiveMbar` and no flow declared.
- **What to do:** Declare `driftVelocity` or import a velocity field.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1113`

### beam.continuous

A continuous beam added ions during the run.

- **Severity:** Provenance
- **Raised by:** `run` (diffusive and sequenced)
- **When:** `source.cloud.rate` is declared; states the rate and how many ions it added.
- **What to do:** Informational. Every count the run reports is of the starting packet and the beam together, and no transit time is reported.
- **Source:** `Einzel.Commands/DiffusionRun.cs:653`

### beam.source-in-conductor

Part of a continuous beam lands inside a conductor at the source and is not added.

- **Severity:** Qualified
- **Raised by:** `run` (diffusive and sequenced)
- **When:** More than a thousandth of the beam's shape, set by the source position and the cloud's spreads, overlaps an electrode.
- **What to do:** Move the source clear of the metal or narrow the cloud's spreads; the rate reaching the gas is below the declared one by the stated fraction.
- **Source:** `Einzel.Commands/DiffusionRun.cs:664`

### mixture.flown-apart

Several species were each flown alone through the same field.

- **Severity:** Provenance
- **Raised by:** `run`, the viewport, `render still` and `render film`, of a model with `species` and no diffusive phase
- **When:** Always, for such a run or picture, unless the species push on each other: the species do not act on one another, and each is reported under its own name.
- **What to do:** Informational. For species that push on each other set `"spaceCharge": "direct"`, or step them as densities with `"meanField"`.
- **Source:** `Einzel.Commands/RunCommand.cs:2565`

### mixture.flown-together

Several species were flown as one packet whose ions push on each other.

- **Severity:** Provenance
- **Raised by:** `run` of a model with `species` and `"spaceCharge": "direct"`
- **When:** Always, for such a run; it says how many ions each species' trajectories stand for.
- **What to do:** Informational. Read each species' cloud, not its flight time: that is of one ion flown alone.
- **Source:** `Einzel.Commands/RunCommand.cs:1299`

### mixture.populations

Several populations were stepped together.

- **Severity:** Provenance
- **Raised by:** multi-species `run`
- **When:** `species` declared; states the shared step and the coupling.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/DiffusionRun.cs:362`

### mixture.seed-overlaps-metal

Every species lost part of its seed to a conductor before the run began.

- **Severity:** ValidityViolation
- **Raised by:** multi-species diffusive `run`
- **When:** `seedLoss.Count > 0`.
- **What to do:** Move the source out of the metal.
- **Source:** `Einzel.Commands/DiffusionRun.cs:354`

### mobility.derived

The mobility was derived from a cross section (Mason-Schamp), not declared.

- **Severity:** Qualified
- **Raised by:** diffusive `run`
- **When:** `declared.Derived`; it is field-independent and may overstate drift where the ion is heated.
- **What to do:** Declare a mobility with its field dependence if known.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1171`

### mobility.outside-fit

The field reaches a reduced field past the range the mobility was fitted to.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`, `compare`
- **When:** `!mobility.IsWithinFit(worst, thinnest)`.
- **What to do:** Use a mobility fitted over the range, or reduce the field; at 166 Td a low-field value overstated drift 1.4 times.
- **Source:** `Einzel.Commands/DiffusionRun.cs:1222`

### sequence.nothing-eluted

Only a Boltzmann tail reached the detector.

- **Severity:** ValidityViolation
- **Raised by:** sequenced `run`
- **When:** Arrivals exist but are not a transmitted packet.
- **What to do:** Check the release program; there is no arrival time to report.
- **Source:** `Einzel.Commands/RunCommand.cs:1415`

### transport.no-flight-time

A density run has no flight time.

- **Severity:** Provenance
- **Raised by:** diffusive and mixture `run`
- **When:** The run computed densities, not trajectories. Raised at two sites (diffusion, mixture).
- **What to do:** Read the transit-time distribution under `diffusion` or `mixture`.
- **Source:** `Einzel.Commands/RunCommand.cs:1732,1931`

## Space charge

### spacecharge.approaching

The screen is within a tenth of the 1 ppm budget.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** `TimingFraction > 0.1 * AccuracyBudget`.
- **What to do:** Note the population limit the message names.
- **Source:** `Einzel.Commands/RunCommand.cs:1213`

### spacecharge.clumps

The trajectories stand for so many ions each that they scatter off one another.

- **Severity:** Qualified
- **Raised by:** `run` with `spaceCharge: direct`
- **When:** Two trajectories a softening length apart have more than their thermal energy between them: `W e^2 / (4 pi eps0 s kT) > 1`, for W ions a trajectory and a softening s. The temperature is the gas's, or the cloud's where there is no gas. Every species is asked, each at its own temperature, and the worst is said. A run that changes transport mode says it once, from the first phase it is true of.
- **What to do:** Use the trajectory count the message names, or a smaller `population`. A trapped cloud is spread and its peaks move until then.
- **Source:** `Einzel.Commands/RunCommand.cs:1400`

### spacecharge.clumps-unjudged

Whether the trajectories scatter off one another as their ions would not could not be judged.

- **Severity:** Provenance
- **Raised by:** `run` with `spaceCharge: direct`
- **When:** A trajectory stands for more than one ion, the cloud declares no `temperature`, and there is no gas: the measure is against thermal motion, and there is none. Not said where another species of the packet does raise `spacecharge.clumps`.
- **What to do:** Declare the cloud's `temperature`, or run it again with more trajectories and see that the answer stays.
- **Source:** `Einzel.Commands/RunCommand.cs:1389`

### spacecharge.grid-resolution

PIC cell against mean macroparticle spacing.

- **Severity:** Provenance within 0.7 to 2.0, else ValidityViolation
- **Raised by:** `run` with `spaceCharge: pic`
- **When:** Reported every run; accuracy has an optimum near 1 and does not improve with refinement.
- **What to do:** Set `spaceChargeGrid.nodes` to the count the message names.
- **Source:** `Einzel.Commands/RunCommand.cs:870`

### spacecharge.ignored

Space charge is not modeled and the screen exceeds 1 ppm.

- **Severity:** ValidityViolation
- **Raised by:** `run` without space-charge modeling
- **When:** `TimingFraction > AccuracyBudget`.
- **What to do:** Set `spaceCharge` to `direct` or `pic`, or reduce `population`.
- **Source:** `Einzel.Commands/RunCommand.cs:1196`

### spacecharge.macroparticle-collisions

Macroparticles scatter as single ions in a gas.

- **Severity:** Provenance
- **Raised by:** `run` with space charge and a gas
- **When:** `model.Gas.IsPresent`; fluctuations are those of the macroparticle count.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/RunCommand.cs:1073`

### spacecharge.mean-field

Diffusive mean-field space charge was solved.

- **Severity:** Provenance
- **Raised by:** diffusive `run`
- **When:** `spaceCharge: meanField`.
- **What to do:** Informational (reports peak self-potential against kT/q).
- **Source:** `Einzel.Commands/DiffusionRun.cs:856`

### spacecharge.modeled

Packet self-interaction is modeled.

- **Severity:** Provenance
- **Raised by:** `run` with `direct` or `pic`
- **When:** Always for modeled space charge; the screening estimate is reported as a cross-check.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/RunCommand.cs:1159`

### spacecharge.point-packet

A multi-ion packet is declared at a single point.

- **Severity:** ValidityViolation
- **Raised by:** `run`
- **When:** `charge.IsPointLike`; the self-field is unbounded and no estimate is possible.
- **What to do:** Give the cloud a spatial spread or set population 1.
- **Source:** `Einzel.Commands/RunCommand.cs:1178`

### spacecharge.self-field-unconverged

The density's own Poisson solve did not converge.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`
- **When:** `selfField.Report.Converged == false`.
- **What to do:** Refine the grid or relax the geometry.
- **Source:** `Einzel.Commands/DiffusionRun.cs:846`

### spacecharge.sequenced-packet

Sequenced packet space-charge caveats.

- **Severity:** Qualified
- **Raised by:** sequenced `run`
- **When:** A trajectory phase advances a packet together; the self-field is rebuilt per phase. Emitted once.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/SequencedRun.cs:757`

### spacecharge.softening

Reports the direct-sum softening against the packet's thinnest extent.

- **Severity:** ValidityViolation if the softening exceeds the thin dimension, else Provenance
- **Raised by:** `run` with `spaceCharge: direct`
- **When:** Always; a ratio above 1 means the force across the packet is suppressed.
- **What to do:** Use at least the macroparticle count the message names, or `spaceCharge: pic`.
- **Source:** `Einzel.Commands/RunCommand.cs:1110`

## RF and pseudopotential

### rf.effective-potential

A drive is modeled as a collisional pseudopotential.

- **Severity:** Provenance
- **Raised by:** diffusive `run`
- **When:** A driven field in the diffusive mode; reports the suppression against the collisionless well.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/DiffusionRun.cs:965`

### rf.quiver-exceeds-mesh

The RF quiver exceeds the cell the oscillating field is resolved on.

- **Severity:** ValidityViolation
- **Raised by:** diffusive `run`
- **When:** `worst > cell`; averaging has nothing left to average.
- **What to do:** Refine the oscillating field's mesh or lower the drive amplitude.
- **Source:** `Einzel.Commands/DiffusionRun.cs:977`

### secular.no-drive

A secular frequency was requested of a model with no time-varying field.

- **Severity:** ValidityViolation
- **Raised by:** `secularFrequency*` figures
- **When:** The field is not time-varying, or its shortest period is not finite.
- **What to do:** Declare a drive; a static field has no effective well.
- **Source:** `Einzel.Commands/FiguresOfMerit.cs:2588`

## Sequences and mode conversion

### collisions.sequence-leg

Collision count for a trajectory phase of a sequenced run.

- **Severity:** Provenance
- **Raised by:** sequenced `run`
- **When:** A trajectory phase with collision samplers.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/SequencedRun.cs:784`

### sequence.last-phase-holds

The last phase holds after the sequence ends.

- **Severity:** Provenance
- **Raised by:** `sequence`
- **When:** Always for a sequenced model.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/SequenceCommand.cs:160`

### sequence.mode-changes

The sequence crosses between transport descriptions.

- **Severity:** Provenance
- **Raised by:** `sequence`
- **When:** Any phase changes the transport mode.
- **What to do:** See the SEQ-1 conversion warnings.
- **Source:** `Einzel.Commands/SequenceCommand.cs:169`

### sequence.none

The model declares no sequence.

- **Severity:** Provenance
- **Raised by:** `sequence`
- **When:** `Phases.Count == 0`.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/SequenceCommand.cs:113`

### sequence.switches-collapsed

Two of the instrument's switches fell within one tick of a trajectory leg's clock of each other.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** a leg's switches, reported on its own clock, coincide for two instrument boundaries.
- **What to do:** The leg holds the state before the first and after the last at that instant; the phase between them, shorter than the leg can resolve, is not flown. Lengthen that phase if it matters.
- **Source:** `Einzel.Commands/SequencedRun.cs:811`

### transport.azimuth-invented

Azimuth is drawn uniformly for an axisymmetric density.

- **Severity:** Advisory
- **Raised by:** sequenced `run`
- **When:** `density.Cylindrical`.
- **What to do:** A packet that was not axisymmetric does not come back.
- **Source:** `Einzel.Transport/PacketConversion.cs:263`

### transport.deposited-outside-grid

Part of a packet was outside the density grid at conversion.

- **Severity:** ValidityViolation
- **Raised by:** sequenced `run`
- **When:** `outside > 0`; counted, not clamped.
- **What to do:** Enlarge the grid.
- **Source:** `Einzel.Transport/PacketConversion.cs:133`

### transport.mode-changed

A packet crossed between trajectory and density descriptions.

- **Severity:** ValidityViolation
- **Raised by:** sequenced `run`
- **When:** Raised at two sites: trajectories to a density (velocities lost) and a density to trajectories (sampling error added).
- **What to do:** Read the conversion notes; neither direction is lossless.
- **Source:** `Einzel.Transport/PacketConversion.cs:109,252`

### transport.mode-changed-in-sequence

Summary that a run crossed a mode boundary.

- **Severity:** ValidityViolation
- **Raised by:** sequenced `run`
- **When:** `conversions > 0`.
- **What to do:** Read the conversion warnings above it.
- **Source:** `Einzel.Commands/SequencedRun.cs:545`

### transport.sampled-density

A converted density is a deposit of finitely many samples.

- **Severity:** Advisory
- **Raised by:** sequenced `run`
- **When:** Trajectory-to-density conversion.
- **What to do:** Refining the grid does not reduce the sampling error.
- **Source:** `Einzel.Transport/PacketConversion.cs:123`

### transport.sequenced-no-flight-time

A sequenced run has no single flight time.

- **Severity:** Provenance
- **Raised by:** sequenced `run`
- **When:** Always.
- **What to do:** Read the per-phase table under `sequence`.
- **Source:** `Einzel.Commands/RunCommand.cs:1456`

### transport.velocity-assumed

Velocities were invented for a density-to-trajectory conversion.

- **Severity:** ValidityViolation
- **Raised by:** sequenced `run`
- **When:** Always on that conversion; Maxwellian at the gas temperature plus the local drift.
- **What to do:** Valid only while the ions are in the gas that thermalized them.
- **Source:** `Einzel.Transport/PacketConversion.cs:243`

## Studies: sweep, scan, boundary, optimizer

### boundary.below-acc6

The boundary is resolved more coarsely than ACC-6's 1 in 500.

- **Severity:** Qualified
- **Raised by:** `boundary`
- **When:** `resolved > AccuracyTarget`.
- **What to do:** Tighten the resolution setting or accept the coarser boundary.
- **Source:** `Einzel.Sweeps/BoundarySearch.cs:251`

### boundary.budget-exhausted

The search stopped short of the requested resolution.

- **Severity:** ValidityViolation
- **Raised by:** `boundary`
- **When:** Resolution not met within the evaluation budget; usually a non-monotone predicate.
- **What to do:** Scan the range to see the shape.
- **Source:** `Einzel.Sweeps/BoundarySearch.cs:238`

### boundary.multiple-crossings

The figure crosses the threshold again outside the converged bracket.

- **Severity:** ValidityViolation
- **Raised by:** `boundary`
- **When:** The confirmation walk found a second crossing.
- **What to do:** Run `einzel scan` over the parameter and bracket one edge at a time.
- **Source:** `Einzel.Sweeps/BoundarySearch.cs:214`

### boundary.single-crossing-checked

The single-crossing premise was probed.

- **Severity:** Provenance
- **Raised by:** `boundary`
- **When:** Probes outside the bracket all agreed (reported with the probe count).
- **What to do:** Informational; consistent with, not proof of, one crossing.
- **Source:** `Einzel.Sweeps/BoundarySearch.cs:227`

### DRAWS_FAILED

Some tolerance-study draws produced no figure of merit.

- **Severity:** ValidityViolation
- **Raised by:** `sweep`
- **When:** `values.Length < attempted`; the distribution describes survivors and is biased toward geometries that work.
- **What to do:** Find which draws fail (usually a perturbation outside buildable geometry) and narrow tolerances or bounds.
- **Source:** `Einzel.Sweeps/ToleranceStudy.cs:346`

### DRAWS_FEW

Fewer than 100 draws.

- **Severity:** Qualified
- **Raised by:** `sweep`
- **When:** `values.Length < 100`.
- **What to do:** Raise the draw count.
- **Source:** `Einzel.Sweeps/ToleranceStudy.cs:355`

### optimizer.budget-exhausted

The optimizer stopped without meeting both convergence tests.

- **Severity:** Qualified
- **Raised by:** `optimize`
- **When:** `!converged`; the message says which test was met.
- **What to do:** Raise the budget or loosen the open tolerance.
- **Source:** `Einzel.Sweeps/Optimization.cs:446`

### optimizer.failed-evaluations

Some evaluations produced no figure of merit.

- **Severity:** Qualified above 25% failures, else Advisory
- **Raised by:** `optimize`
- **When:** `Failures > 0`; the search treated them as very poor designs.
- **What to do:** Check which designs fail and tighten the box.
- **Source:** `Einzel.Sweeps/Optimization.cs:462`

### optimizer.flat

The objective is the same over a stretch of the parameter searched, and the middle of it is reported.

- **Severity:** Qualified
- **Raised by:** `optimize`
- **When:** The search looks over the range first (`look` in the study, or a search described on the command line), over one parameter, and neighboring places were equally good, the middle of them too.
- **What to do:** Nothing if any value there will do: the middle is the farthest from where it gets worse. A transmission of 100 percent is the usual case; ask for another figure, such as a resolving power, to choose within the stretch.
- **Source:** `src/Einzel.Sweeps/Optimization.cs`

### optimizer.no-difference

Every place the search tried gave the same figure, so there is no best value to report.

- **Severity:** Qualified
- **Raised by:** `optimize`
- **When:** The search looks over the range first, and every place looked at gave what the model's own values give: a transmission of nothing everywhere, or of everything.
- **What to do:** The model's own value is reported, or the end of the range nearest it where it is outside, with the whole range as the interval, and nothing is learned from it. Look at more places (`--look`) if what is wanted is narrow, narrow the range round where the model works, or read another figure.
- **Source:** `src/Einzel.Sweeps/Optimization.cs`

### optimizer.optimum-at-bound

The optimum sits on a bound.

- **Severity:** Qualified
- **Raised by:** `optimize`
- **When:** One or more variables ended at the box edge.
- **What to do:** Widen the bound to find where the objective turns.
- **Source:** `Einzel.Sweeps/Optimization.cs:482`

### optimizer.target-not-reached

No place the search tried gave the value asked for.

- **Severity:** Qualified
- **Raised by:** `optimize`
- **When:** The study has a `target`, and the nearest the figure came is farther from it than a thousandth of how much the figure moved over the search.
- **What to do:** Widen the range or allow more tries, or see from the values tried how far the figure can be moved by this parameter. The message has the least and the greatest found.
- **Source:** `src/Einzel.Sweeps/Optimization.cs`

### parameters.fitted

Some declared parameters were fitted.

- **Severity:** Provenance
- **Raised by:** `run`
- **When:** Parameters with provenance `fitted`; agreement with what they were fitted against is not evidence.
- **What to do:** Do not cite agreement with the fit target as validation.
- **Source:** `Einzel.Commands/RunCommand.cs:945`

### parameters.guessed

Some declared parameters are guesses.

- **Severity:** Provenance
- **Raised by:** `run`
- **When:** Parameters with provenance `guess`; the result is about an assumed geometry.
- **What to do:** Replace with published values when found.
- **Source:** `Einzel.Commands/RunCommand.cs:942`

### scan.no-figure-anywhere

No scan point produced a figure of merit.

- **Severity:** ValidityViolation
- **Raised by:** `scan`
- **When:** All rows empty.
- **What to do:** Check the model at one point with `einzel run`.
- **Source:** `Einzel.Sweeps/ParameterScan.cs:428`

### scan.outside-declared-bounds

A scan end lies outside the parameter's declared bounds.

- **Severity:** Qualified
- **Raised by:** `scan`
- **When:** `!parameter.IsWithinBounds(end)`; those rows will have no figure.
- **What to do:** Keep the range inside the declared bounds, or widen them.
- **Source:** `Einzel.Sweeps/ParameterScan.cs:355`

### source.recorded-in-conductor

Some of the recorded ions a run starts from begin inside an electrode.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** At least one ion of a `recorded` source starts in metal and at least one does not. Every one of them in metal is refused.
- **What to do:** If the beam is wider than the opening it is put in front of, nothing: those ions are counted as lost on that electrode. Otherwise the recording is in the wrong place; check its `pivot`, `position` and `rotate`.
- **Source:** `Einzel.Commands/RunCommand.cs:1143`

### source.recorded-mean-in-conductor

The mean position of the recorded ions is inside an electrode, though the ions need not be.

- **Severity:** Qualified
- **Raised by:** `run`
- **When:** The ions of a `recorded` source surround an electrode, or come through two openings, so their mean lies in the metal between them.
- **What to do:** Read the ensemble and not the flight time: the single ion a flight time is reported for starts at the mean, and does not fly.
- **Source:** `Einzel.Commands/RunCommand.cs:1153`

### source.recorded

The ions start as another run recorded them, or as a table gives them.

- **Severity:** Provenance
- **Raised by:** `run`
- **When:** The source declares `recorded`.
- **What to do:** Nothing to fix. What lies between the plane they were recorded at and where they start here is not in the model, and the single ion's flight time is of an ion with the packet's mean position and velocity.
- **Source:** `Einzel.Commands/RunCommand.cs:1161`

### study.dry-run

Nothing was computed; this is what the study would do.

- **Severity:** Qualified
- **Raised by:** study verbs with `--dry-run`
- **When:** `--dry-run`.
- **What to do:** Re-run without `--dry-run`.
- **Source:** `Einzel.Commands/StudyCommand.cs:883`

## Rendering and animation

### animation.past-arrival

The declared mapping outlives the flight.

- **Severity:** Provenance
- **Raised by:** `render animation`
- **When:** The declared span exceeds the flight by more than 0.1%.
- **What to do:** Shorten the mapping.
- **Source:** `Einzel.Render/AnimationRenderer.cs:156`

### animation.stops-short

The declared mapping ends mid-flight.

- **Severity:** Provenance
- **Raised by:** `render animation`
- **When:** The declared span is below 99.9% of the flight.
- **What to do:** Extend the mapping if unintended.
- **Source:** `Einzel.Render/AnimationRenderer.cs:168`

### plot.model-changed

A plot is of a run or a scan made before the model was last edited.

- **Severity:** Qualified
- **Raised by:** `render plot`, and the window's plots
- **When:** The stored result's model is still there and is no longer the document it was made from. A model only written out differently is the same document.
- **What to do:** Run the model, or the scan, again. The plot is right for the model as it was.
- **Source:** `Einzel.Commands/PlotCommand.cs:197`

### render.density-at-instant

States the instant a density is drawn at.

- **Severity:** Provenance
- **Raised by:** viewport
- **When:** Always for a density picture.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/ViewportCommand.cs:927`

### render.density-empty

The density had nothing left to draw.

- **Severity:** Provenance
- **Raised by:** `render section`
- **When:** No density levels at the end of the run.
- **What to do:** Draw an earlier instant with `--at-us`.
- **Source:** `Einzel.Render/SectionRenderer.cs:435`

### render.extruded-depth

A cross-section's electrodes are drawn to an invented depth.

- **Severity:** Provenance
- **Raised by:** viewport, `render still`
- **When:** A translational solve with electrodes. The depth is as far as the ions reach and to a detector that faces along the axis, and at least a quarter of the section's height.
- **What to do:** Informational: the depth is a drawing convention (GRD-12).
- **Source:** `Einzel.Commands/ViewportCommand.cs:1663`

### render.cycle-mean

A potential surface shows the potential averaged over one drive cycle, not an instant.

- **Severity:** Provenance; Qualified when the field carries more than one frequency
- **Raised by:** `render surface --cycle-mean` on a driven model. A field with no drive at the chosen instant - a static one, or a sequence whose state there is static - has no cycle, and `--cycle-mean` is refused for it (`SCHEMA_INVALID` at `/surface/cycle-mean`) rather than warned about. Whether there is one frequency is asked of the field held at the operating point, so a sequenced model driven at one frequency is Provenance.
- **When:** Always, with the averaging window in microseconds. For a sinusoidal drive the mean is exactly the DC; a rectangular wave's mean (`2*duty - 1` of its amplitude) is included. With several frequencies the window is one period of the fastest, so a slower drive's contribution is not its cycle mean unless its amplitude is zero.
- **What to do:** Informational. Give `--at-us` for an instant instead.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.cycle-mean-window-moved

A cycle mean's window was opened at zero because the instant asked for could not be placed in the drive's cycle.

- **Severity:** Provenance
- **Raised by:** `render surface --cycle-mean --at-us <t>` with an instant so late that neighboring doubles there are further apart than a thousandth of the fastest drive period.
- **When:** The instant still picks the operating point - the field is held there - and the mean is taken over a window of the stated length opened at t = 0. For one frequency the mean of a whole period does not depend on where the window opens; for several, the opening is a choice, and this names it.
- **What to do:** Informational. Give an earlier `--at-us` inside the same phase to open the window at the instant itself.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.field-at-instant

A driven field is drawn at one instant.

- **Severity:** Provenance
- **Raised by:** `render section`, animation, `render surface` (with no `--at-us`, and without `--cycle-mean` unless the model is sequenced or ramped)
- **When:** The field is time-varying.
- **What to do:** Informational; set `atSeconds` in the spec.
- **Source:** `Einzel.Render/SectionRenderer.cs:324`

### render.instant-ignored

An instant was given for a field that is the same at every instant.

- **Severity:** Advisory
- **Raised by:** `render surface --at-us` on a static model
- **When:** Nothing in the model is driven or sequenced and `--at-us` was given.
- **What to do:** Nothing; the picture is right. Drop `--at-us`, or keep it if the same command line is used across static and driven models.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.interpolant-overshoot

Samples of a potential surface read outside the range its conductors hold.

- **Severity:** Qualified
- **Raised by:** `render surface`
- **When:** Every field element is a solved geometry, so the potential is bounded by what its conductors hold (ground included), and a sample is outside that range by more than rounding. A field with no charge in it obeys the maximum principle, so the excess is the cubic interpolant overshooting beside a step on the boundary - typically where a conductor's edge meets the grounded edge of its solve - by a few percent of the step, and by an amount that depends on where the samples fall.
- **What to do:** Nothing: `lowest`, `highest`, the height scale, the scale bar and the drawing itself are held to the conductors' range, and `sampledLowest`, `sampledHighest` and the CSV carry what was read. A finer `cellSize` narrows where it happens and not how far.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.plateau-disagrees

Inside a conductor the summed field reads something other than what the conductor holds.

- **Severity:** Qualified
- **Raised by:** `render surface`
- **When:** The median of the summed field over the deeper half of the samples inside a conductor differs from the conductor's held potential by more than 2 % of the potentials the model deals in. An analytic element has no conductors and fills all space, so it is summed inside metal; two solves whose domains overlap each add their own potential inside the other's conductors. The message names the conductor, the range the sum reads there and what the conductor holds.
- **What to do:** Nothing for the plateau, which is drawn at what the conductor holds. The surface beside it is the sum and steps at the conductor's edge: bound the analytic element with a region, or the overlapping solves' domains, if the step is not what the model means.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.species-summed

The density drawn is of every ion population together.

- **Severity:** Provenance
- **Raised by:** viewport and every frame of a watched run, `render still`, `render animation`, and `render section --at-us` through a sequence
- **When:** The model declares several species and the picture has room for one density.
- **What to do:** Informational. `render section` contours each population apart.
- **Source:** `src/Einzel.Commands/DiffusionRun.cs` (`DrawnSummed`)

### render.surface-flat

A potential surface's range is rounding noise, so it is drawn flat.

- **Severity:** Provenance
- **Raised by:** `render surface` with the automatic height scale
- **When:** The values on the plane span less than 1e-9 of the potentials the model deals in (the largest any electrode reaches over every state and every generator it taps, the potential an analytic element declares in every phase, the ion's acceleration potential, and the largest value on the plane) - a plane through a field-free drift, say.
- **What to do:** Nothing if a flat picture is the answer. Move the plane or the box to where the field is, or give `--height-mm-per-v` to draw the range at a scale of your own.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.first-species

A surface of potential energy is drawn for the first of several populations.

- **Severity:** Provenance
- **Raised by:** `render surface --height energy`
- **When:** The model declares several species, whose charges may differ.
- **What to do:** Informational.
- **Source:** `src/Einzel.Commands/SurfaceCommand.cs`

### render.ion-colors-overlap

A color in the key to the ions over a potential surface is hardly on the picture.

- **Severity:** Qualified
- **Raised by:** `render surface --ions --color-ions`, and the window's Surface tab
- **When:** Less than a tenth of the course of the ions of one color is clear of the ions drawn over them. Ions of any mass follow one path through a static field, so species from one source do this. Lines in one place have the color of the rarest ions among them, and the message names the colors under them.
- **What to do:** Read the counts in the key. To see the paths apart, start the species in different places, or color by the other choice.
- **Source:** `src/Einzel.Commands/SurfaceIons.cs`

### render.ions-beside-surface

Some of the ions to be drawn on a potential surface never pass over it.

- **Severity:** Provenance
- **Raised by:** `render surface --ions`, and the window's Surface tab
- **When:** A drawn flight has no point over the rectangle of the plane that was sampled.
- **What to do:** Give `--box-mm` a larger rectangle, or draw another `--plane`.
- **Source:** `src/Einzel.Commands/SurfaceIons.cs`

### render.ions-off-plane

Ions drawn on a potential surface fly far enough from its plane that they feel something else.

- **Severity:** Qualified
- **Raised by:** `render surface --ions`, and the window's Surface tab
- **When:** Read from the field at the instant drawn, the potential along the ions' lines is more than a twentieth of the drawn range from the potential of the plane under them. The message has the difference and how far from the plane they fly.
- **What to do:** Draw the plane they fly in, or read the surface as the landscape beside them and not the one they cross.
- **Source:** `src/Einzel.Commands/SurfaceIons.cs`

### render.ions-over-coarse-surface

The surface is drawn from too few samples for the hills the ions cross.

- **Severity:** Qualified
- **Raised by:** `render surface --ions`, and the window's Surface tab
- **When:** Under a drawn ion, away from metal, the surface is more than a twentieth of the drawn range from what the field holds at that point of the plane. The message has the difference and the spacing of the samples.
- **What to do:** Give more `--samples`, or a smaller `--box-mm`.
- **Source:** `src/Einzel.Commands/SurfaceIons.cs`

### render.ions-over-one-instant

The ions flew through a field that changes, and are drawn on one instant of it, or on its cycle mean.

- **Severity:** Qualified
- **Raised by:** `render surface --ions`, and the window's Surface tab
- **When:** The field is driven or sequenced and at least one ion is drawn.
- **What to do:** Nothing if the shape of the path is what matters. Give `--at-us` for the instant to look at.
- **Source:** `src/Einzel.Commands/SurfaceIons.cs`

### render.ions-sampled

Not every ion flown is drawn on a potential surface.

- **Severity:** Provenance
- **Raised by:** `render surface --ions`, and the window's Surface tab
- **When:** The model flies more than 100 ions. A hundred taken evenly are drawn, with some of every species unless there are more than a hundred, and `ionsFlown` and `ionsDrawn` have both counts.
- **What to do:** Nothing: more would hide the surface. `render still` draws every flight.
- **Source:** `src/Einzel.Commands/SurfaceIons.cs`

### render.mixed-sequence

Only the diffusive phases of a mixed sequence are drawn.

- **Severity:** Provenance
- **Raised by:** viewport
- **When:** The model has trajectory mode and phases.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/ViewportCommand.cs:274`

### render.no-density

There is no density to draw.

- **Severity:** Provenance
- **Raised by:** viewport
- **When:** Raised at three sites: the sequence ends in trajectories; the transport refused; the run's density is below the drawing floor.
- **What to do:** Name an instant inside a diffusive phase, or check the refusal.
- **Source:** `Einzel.Commands/ViewportCommand.cs:792,837,913`

### render.no-path

No ion produced a drawable path.

- **Severity:** Provenance
- **Raised by:** viewport
- **When:** `paths.Count == 0`.
- **What to do:** Check where the ions fail.
- **Source:** `Einzel.Commands/ViewportCommand.cs:326`

### render.no-space-charge

The drawn paths of a space-charge model are flown without the mutual force.

- **Severity:** Qualified
- **Raised by:** viewport, `render still`
- **When:** The model declares space charge and its cloud has more than one member. `einzel run` flies the packet together; the picture flies each member alone, so a drawn ion does not end where the run's ion of that index ends.
- **What to do:** Read the run's numbers for the pushed packet; read the picture as each ion's flight alone.
- **Source:** `src/Einzel.Commands/ViewportCommand.cs` (the bundle loop in `Execute`)

### render.no-trajectories

Trajectories are not drawn for a diffusive model (RND-8).

- **Severity:** Provenance
- **Raised by:** `render section`, viewport
- **When:** The mode computes a density. Raised at three sites.
- **What to do:** Read the density contours or shells instead.
- **Source:** `Einzel.Commands/ViewportCommand.cs:256,459; Einzel.Render/SectionRenderer.cs:456`

### render.path-thinned

Some drawn paths were thinned to the number of points a path carries.

- **Severity:** Provenance
- **Raised by:** viewport, `render still`
- **When:** A path recorded more than six points per sample asked for. That happens in a gas, where every collision is a kink that is recorded, and for a flight of very many straight advances through field-free regions, each end of which is recorded. Thinned evenly by index; the first and last points are kept.
- **What to do:** Informational. Ask for more samples per path to keep more of the points.
- **Source:** `src/Einzel.Commands/ViewportCommand.cs` (the bundle loop in `Execute`)

### render.phase

The frame's phase.

- **Severity:** Provenance
- **Raised by:** viewport watch
- **When:** The phase count is known.
- **What to do:** Informational.
- **Source:** `Einzel.Commands/ViewportCommand.cs:575`

### render.plane-misses-conductors

The section plane intersects none of the conductors.

- **Severity:** Provenance
- **Raised by:** `render section`
- **When:** No declared conductor intersects the plane.
- **What to do:** Use a spec `plane` block to move onto the metal.
- **Source:** `Einzel.Render/SectionRenderer.cs:368`

### render.sequence-truncated

The viewport drew only part of a sequence.

- **Severity:** Provenance
- **Raised by:** viewport
- **When:** Fewer phases walked than declared.
- **What to do:** Name a later instant or use `render section --at-us`.
- **Source:** `Einzel.Commands/ViewportCommand.cs:811`

## Extensions

### COST_GATE_REFUSED

An operation exceeded a cost or time limit.

- **Severity:** Error (exits 1 as an error; see Inconsistencies in the report)
- **Raised by:** Extension runner
- **When:** Only raised when an extension call exceeds `resources.timeoutMs`. The `estimate` cost gate (exit 3) does not use this code.
- **What to do:** Raise `resources.timeoutMs` if the extension genuinely needs it; an extension gets one call per run (EXT-4).
- **Source:** `Einzel.Extensions/SubprocessRunner.cs:254`

### ENGINE_PIN_MISMATCH

An extension's declared engine range excludes the running engine.

- **Severity:** Error (exits 1)
- **Raised by:** Extension objectives (`ext:` figures in studies)
- **When:** `ExtensionCatalog.Incompatibility` reports the installed extension incompatible with this engine version.
- **What to do:** Widen the extension's engine range after checking it still works, or pin the engine it was written against.
- **Source:** `Einzel.Commands/ExtensionObjective.cs:125`

### extension.attributed

The value was computed by an extension, not the engine.

- **Severity:** Provenance
- **Raised by:** extension results
- **When:** Always.
- **What to do:** Informational.
- **Source:** `Einzel.Extensions/SubprocessRunner.cs:311`

### extension.isolation-incomplete

The sandbox does not confine network, filesystem or memory.

- **Severity:** ValidityViolation
- **Raised by:** every sandboxed extension result
- **When:** Always for a sandboxed extension.
- **What to do:** Treat the extension as code you have read.
- **Source:** `Einzel.Extensions/Sandbox.cs:83`

## Project, verify and report

### project.nothing-run

No model has a stored result.

- **Severity:** Provenance
- **Raised by:** `project`
- **When:** Models exist but none was ever run.
- **What to do:** Run `einzel run`.
- **Source:** `Einzel.Commands/ProjectCommand.cs:179`

### project.orphaned-results

Stored results name a model that is no longer present.

- **Severity:** Qualified
- **Raised by:** `project`
- **When:** Orphans exist; discarding `results/` would lose them.
- **What to do:** Keep or restore the model.
- **Source:** `Einzel.Commands/ProjectCommand.cs:189`

### report.manifest-without-result

Runs stored a manifest but no result document.

- **Severity:** Qualified
- **Raised by:** `report`
- **When:** `withoutResult > 0`.
- **What to do:** Re-run the model.
- **Source:** `Einzel.Commands/ReportCommand.cs:366`

### report.nothing-run

No stored runs to report.

- **Severity:** Provenance
- **Raised by:** `report`
- **When:** No runs.
- **What to do:** Run `einzel run`.
- **Source:** `Einzel.Commands/ReportCommand.cs:351`

### report.result-unreadable

A stored result does not read back.

- **Severity:** ValidityViolation
- **Raised by:** `report`
- **When:** `unreadable > 0`; a defect in the reading surface.
- **What to do:** Report it.
- **Source:** `Einzel.Commands/ReportCommand.cs:398`

### report.run-interrupted

A run did not finish: it left a checkpoint and no result, or an answer and no manifest.

- **Severity:** Qualified
- **Raised by:** `report`
- **When:** A `.progress.json` without a result, or a result or study outcome without the manifest that is written last.
- **What to do:** Give the run longer, a coarser mesh, or a machine nobody will reboot; for an answer with no manifest, run it again.
- **Source:** `Einzel.Commands/ReportCommand.cs:382`

### result.preview-tier

A preview-tier result.

- **Severity:** Provenance
- **Raised by:** `preview`
- **When:** Always; no convergence study behind it.
- **What to do:** Run `einzel run` for a quotable result.
- **Source:** `Einzel.Commands/PreviewCommand.cs:232`

## Field probe

### probe.field-at-instant

A driven or sequenced field was probed with no instant given.

- **Severity:** Provenance
- **Raised by:** `probe`, `export --composite`
- **When:** The field varies with time and no `--at-us` was given, so every value is the field at t = 0 us.
- **What to do:** Give `--at-us` to choose the instant.
- **Source:** `Einzel.Commands/ProbeCommand.cs:442` (used by `Einzel.Commands/ExportCommand.cs:199`)

### probe.inside-conductor

Some probed points lie inside a conductor.

- **Severity:** Qualified
- **Raised by:** `probe`
- **When:** At least one sample has status `inside-conductor`; the message gives the count. The potential and the field there are the interpolant's, which within a cell or two of a surface is the field outside carried on into the metal: not what the electrode holds, and not a physical field inside metal.
- **What to do:** Take what the electrode holds from the model, not from those rows; move the point or line into the vacuum if a field is wanted.
- **Source:** `Einzel.Commands/ProbeCommand.cs:704`

### probe.outside-domain

Some probed points lie outside every element's domain.

- **Severity:** Qualified
- **Raised by:** `probe`, `export --composite`, `render surface`
- **When:** At least one sample has status `outside-domain`: outside every solve (a reflected solve's mirror image and a tilted cross-section's rotated extent included) and every bounded analytic element's region, or inside a conductor's declared shape where it runs on past the edge of its own solve, whatever other element covers the point. The value reported there is what the field returns outside what was solved or declared - not a solved value, not a measurement of vacuum, and not necessarily zero. It wins over `inside-conductor`, since a declared electrode can run on past its solve, and such a point is never `ok`.
- **What to do:** Probe inside a solve domain or an analytic element's region, or enlarge the domain.
- **Source:** `Einzel.Commands/ProbeCommand.cs:714`

### probe.refused

The field refused some probed points.

- **Severity:** Qualified
- **Raised by:** `probe`, `render surface`
- **When:** At least one sample has status `refused` (the field declined to answer, for example on a singular axis); the row's note says why.
- **What to do:** Read the row's note; move the point off the singular place.
- **Source:** `Einzel.Commands/ProbeCommand.cs:724`


## Internal

### INTERNAL_ERROR

A defect in the platform.

- **Severity:** Error; exits 6
- **Raised by:** Any verb; the process boundary
- **When:** An unexpected exception reaches the top (type and stack are printed); or an extension cannot be started, exits non-zero, or no Python 3 is found.
- **What to do:** Report it with the command and trace. For extension cases run `einzel doctor` to see which interpreter was found.
- **Source:** `Einzel.Cli/Program.cs:86; Einzel.Extensions/SubprocessRunner.cs:233,274; Einzel.Commands/ExtensionObjective.cs:136; Einzel.Commands/FiguresOfMerit.cs:521; Einzel.Commands/ExtensionCommand.cs:157`
