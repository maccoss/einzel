# Changelog

What has been built, measured and fixed, stage by stage, with the numbers and the mistakes
that produced them. `CLAUDE.md` imports this file, so every Claude Code session loads it at
startup exactly as though it were written there. **Add new entries here, not to
`CLAUDE.md`.**

**Where the work is:** Stages 0 through 4 are complete.

- **Stage 0** — solution, CI, and the three foundational types in `Einzel.Core` that cannot be retrofitted: `Quantity`/`Dimension` (units), `Measured` (the GRD-1 envelope), `EinzelError` (AGT-3).
- **Stage 1** — `Einzel.Transport`: Dormand–Prince 5(4) with per-step error control, Neumaier-compensated time accumulation, analytic field-free drift, exact landing on stop surfaces and declared field discontinuities, and analytic fields (field-free, uniform, retarding half-space). **ACC-1 is demonstrated at ~1e-10 relative against the closed-form single-stage reflectron, four orders inside the 1 ppm budget**, and first-order energy focusing (total field-free path = 4 × penetration depth) is reproduced.
- **Stage 2** — the vertical slice, end to end: model schema v0.1 (`Einzel.Core/Model`), JSON and VTU (`Einzel.Io`), project layout and run manifests (`Einzel.Project`), command objects (`Einzel.Commands`), and the `einzel` CLI. `einzel init` → edit text → `einzel run --vtu` reproduces the analytic 10.1805 µs, writes a manifest, and emits a ParaView trajectory. Cold start ~80 ms against PERF-8's 500 ms.
- **Stage 3** — `Einzel.Fields`: geometric multigrid on a 2D Cartesian grid (red-black Gauss-Seidel, full-weighting restriction, bilinear prolongation, V-cycles), bicubic C¹ interpolation, basis superposition, and `SolvedField2D`. Observed convergence order **1.996–2.000** against the nominal 2 for a five-point stencil; multigrid cycle count is **grid-independent** (8→7→7→7 from 32 to 256 intervals). The solved mirror reproduces the analytic reflectron to **1.3e-13** — the same 10.180505718 µs by two independent routes.
- **Stage 4** — `Einzel.Analysis` (Class T figures of merit: arrival-time peak, resolving power both model-free and Gaussian, transmission, TOF focusing-order coefficients) and `Einzel.Library` (`MirrorProfile`, `PlanarMirror`, `MirrorPair`). The memo's mirror pair is modeled from a solved printed-circuit geometry, and **memo §6 item 1 is answered**.

  | | separation | c1 | c2 | R at ±3% |
  | --- | --- | --- | --- | --- |
  | Single-stage | 290.4 mm | 4.6e-8 | 0.130 | 8,347 |
  | Two-stage, 35% first stage | 767.0 mm | 4.8e-7 | −0.0028 | 316,681 |

  Three things matter more than the numbers. **The four-penetration-depth rule is wrong by 10 mm** — first-order focus is at 290.4 mm, not 300.0 — because the fringe field shifts it; that gap is what solving the geometry buys over assuming it. **R here is energy-aberration only**: no spatial or angular spread, no turn-around time, no detector response, no space charge. So the two-stage result says energy spread stops being the limiting aberration, *not* that the instrument reaches 320k. And **second-order focus costs envelope**: 767 mm cap-to-cap with 1378 mm of drift against the memo's ~420 × 280 × 160 mm shoebox. Buying the aberration back at this mirror depth makes the analyzer too big, which is exactly the trade an optimizer should be pointed at.

- **Stage 5** — `Einzel.Sweeps`: tolerance Monte Carlo, one-at-a-time attribution, sensitivity ranking, FLD-1 sensitivity fields, and both optimizers §13 asks for.

**The FLD-1 spike §23 asked for was run, failed, and now passes.** It failed for a reason §10 does not anticipate: the *physics* is linear where §10 says, but a rasterized boundary made the *discretization* a staircase function of electrode position — invisible below one cell (derivative identically zero, a study would report the parameter as having **no influence**) and percent-level above one cell, with no step size in between.

**Fixed by a cut-cell (Shortley–Weller) discretization.** `CutLinks` stores, per node and per direction, how far a conductor surface is as a fraction of a cell and what potential it holds; `CompiledElectrode.FirstEntry` finds the crossing in closed form. The stencil reduces exactly to the five-point formula where nothing is cut. What it bought:

- A planar boundary swept across a whole cell solves to **3.1e-10** of applied at every offset, against up to 1.6e-2 rasterized.
- Curved boundaries converge at **second order** (coaxial log potential, order 2.00/1.95), which makes §19's coaxial closed-form check possible for the first time.
- The shape derivative matches its closed form to **6.5e-6** at a 0.11-cell step, and the FLD-1 residual is now an ordinary Taylor remainder — quadratic in the perturbation to three figures. The limit is (δ/L)², so 1 ppm holds to δ/L ≈ 10⁻³ and the memo's 100–300 µm channels linearize to ≈1e-5. FLD-2 will correctly refuse them at 1 ppm; that is now a legible trade rather than an artifact.
- **Interior-electrode multigrid works.** The coarse mask is rebuilt from geometry rather than projected down, so an electrode too small to hold a coarse node still cuts the links around it: 7–8 cycles at a factor of 0.019–0.023, flat under refinement, against 43–47 at 0.55 before. `Einzel.Sweeps` tests went from 2 m 15 s to 4 s.

Two defects surfaced underneath it, both now fixed and recorded in `docs/lessons.md`. A **Dirichlet domain edge** was a ghost node one cell outside the grid, so the boundary moved outward at every coarsening and a cap plate in a grounded box diverged to 1e50 V once deep coarsening was allowed; `GeometryBuilder` now grounds the edge node itself. And **`Grid2D.OverBox` solved a domain up to 50% taller than declared** — a 60×20 mm box at a 1 mm cell became 60×30 mm, silently — because the y interval count rounded up to a power of two while the x spacing was kept.

**Grids now carry independent spacings per axis** (`SpacingX`/`SpacingY`). Each axis rounds its own interval count up to a power of two from the same requested cell size, so the domain is meshed exactly, neither direction is ever coarser than asked, and the worst cell aspect ratio is 2:1. The stencil scales its y half by (hx/hy)² — exactly 1.0 on a square grid, so isotropic solves are bit-identical. Verified at **observed order 2.00, 2.00, 2.00** on a deliberately 2:1 grid, which is the test that matters: a wrong aspect factor is a wrong Laplacian and it converges contentedly to the wrong answer.

**The optimizer is built** — Nelder–Mead and CMA-ES over the declared parameter surface, behind one `Optimizer.Run`. Everything happens in a normalized box, so a length, a voltage, and a dimensionless ratio all take steps of comparable size; out-of-box candidates are repaired and penalized rather than refused; a failed design is a large *finite* number rather than an infinity, because a simplex reflecting onto infinity learns nothing about which way to go. GRD-1 applies: the optimum is one `Measured` per variable whose interval is the spread of the final simplex or population — a convergence measure saying how *sharply* the optimum is defined, not a confidence interval. New `Evidence.Search(Evaluations, Converged, SpreadSi)` carries it. Three non-suppressible warnings, of which `optimizer.optimum-at-bound` is the one that matters most: an optimum stopped by the box looks identical to a real one.

**The first literature regression that passes.** `Optimizer` recovers the classical round-rod quadrupole ratio — **r/r₀ = 1.14148 ± 3.05e-6** in 45 evaluations against Denison's published 1.1468 — by minimizing the 12-pole fraction A₆/A₂, canceling it 880-fold from nominal. Stable to 0.0016 across sampling radii, so it is a property of the field rather than of the measurement. **It is only measurable because the rod surfaces are cut cells**: a rasterized circle is a staircase and a staircase radiates into exactly the multipoles being measured. The remaining 0.46% is **discretization**, established by refinement rather than assumed — 1.14148 / 1.14426 / 1.14487 at 16 / 32 / 64 cells per r₀, second order, extrapolating to ≈1.1451, with the grounded housing worth the other ≈0.002. The first guess (that the housing was the whole story) was wrong. Details in `docs/optimization.md` and `docs/literature-targets.md`.

**Still to point the optimizer at:** the mirror-pair second-order focus. c₂ changes sign across the scan, so the root is bracketed, but each evaluation is ~23 s and a search would run minutes — worth doing as a study rather than a test.

- **A code review found the 3D CLI verbs were blind, and GRD-2 had a hole at the field seam.** Three things worth keeping:

  **`einzel solve` answered `converged: true`, exit 0, for models it never touched.** It read only `Solve` (2D) and `continue`d past every `Solve3D` element, and `Elements.All(e => e.Converged)` is vacuously true over an empty list. So the verb whose entire job is to report a residual gave a clean bill of health to a field it had skipped — the shape of answer that stops an investigation, which makes it worse than a failure. `solve` now reports **one entry per basis channel** (a driven structure is one solve per spatial pattern, not one per element), names `dimensions` and `channel`, and refuses a model with nothing to solve. `export` writes a **3D `.vti` volume**, one file per channel, because a single file called "the field" would be picking an RF phase without saying which.

  **`FieldAssembly.Build` discarded the `SolveReport` at the one seam every run, study and test passes through** — `elements.Add(BuildField(geometry).Field)`, one character shorter than handling it. A field that stopped short of its tolerance is indistinguishable from one that met it, which is precisely how the q = 0.611 result survived a revision. `BuildReported` now returns the field **and** its warnings; `run` and `preview` carry them onto every number; the bare `Build` **throws** rather than concealing, because a plain field has no envelope to taint and no third option between refusing and hiding. The rule that generalizes: **when a computation produces evidence about its own quality, discarding that evidence must not be the shortest spelling.**

  **The coarsening guard asked the wrong spacing.** `Representable` tested `MinimumSpacing` — the *finest* of three axes — against the smallest electrode. Since each axis rounds its own interval count up to a power of two, a 2:1 aspect is ordinary, and the shipped segmented quadrupole descended to a level whose **z cell was 4.875 mm against a 4.587 mm rod radius**: the exact condition the guard exists to refuse, passed because another axis was still fine. Now `MaximumSpacing`. The test written for it first asserted the maximum principle and **passed with the bug restored** — no teeth. What actually discriminates is the convergence factor, 0.213 against 0.303, and only trying it both ways revealed that.

  Also fixed: coarse masks are now **memoized by grid** (the twelve-rod quadrupole was rebuilding an identical mask over a million `Contains` calls per cycle); the coarse-level flag became `GeometryBuilder3D.Coarsener(...)`, a whole function rather than a `bool coarse = false` default whose obvious spelling was the harmful one; a coarse pin can no longer overwrite a grounded face or collide with another electrode's; and `Electrode3D`'s shape switches were **disagreeing about their default arms** — size fell through to a box, center to a sphere — so a fourth shape would have been sized as one thing and centered as another with no diagnostic. All three named cases now, and a throw for the rest.

- **Statistical diffusion — the second transport mode, and REG-3 measured.** A drift-diffusion solve on a grid, with **mobility as a declared input** (TRN-1) and a **density field as the output** (TRN-2). RND-8's rule that a diffusive region must never be drawn as trajectories now has something to ask: `ITransportMode.ProducesTrajectories`.

  **Scharfetter–Gummel fluxes, for the same reason cut cells mattered in the field solver.** Centered differencing here is not merely less accurate — it oscillates and produces negative densities as soon as drift outruns diffusion, which in a funnel is everywhere, and a negative density is a quantity that has stopped meaning anything.

  | | |
  | --- | --- |
  | Free diffusion vs √(2Dt), three times | **1.0000** each |
  | Drift vs μE | **1.00000** |
  | Boltzmann equilibrium, seeded and evolved | **1.00000** over three decades |
  | Ion conservation, every loss named | 100.0000% |
  | Lowest density at cell Péclet 483 | non-negative |

  **The Boltzmann check is sharp because the scheme is *built* to be exact there**: zero flux gives n₂/n₁ = B(−P)/B(P) = exp(P), and P is precisely qΔφ/kT. The discrete equilibrium *is* the continuous one, so anything worse than a percent is a bug — and it found one. A first version sampled the drift at the **cell center** and used it for both faces; where the field varies, two cells sharing a face then disagree about how much crossed it and the scheme stops conserving. A seeded equilibrium drained from the middle at 4.7× per millisecond. **The conservation test passed throughout, because its field was uniform** — a test that passed for a reason that did not generalize.

  **REG-3, measured.** For the comparison to mean anything both modes must describe the *same gas*, so the event-driven side scatters off a declared cross section and the diffusive side takes its mobility from that same cross section via Mason–Schamp. At 1e-2 mbar and 6.2 Td: trajectory **13.2555 ± 1.3584 m/s**, diffusion **13.8418 m/s** — **0.43 standard errors**, between machineries that share nothing but a cross section.

  **And where they legitimately disagree.** The field has to be chosen against E/N, not picked: at 1e-2 mbar the mobility is 9.2 m²/Vs, so 40 V/m is **166 townsend**, deep into field heating. There the trajectory mode gives 265.2 ± 4.1 m/s against a low-field μE of 369.4 — **overstated 1.393×**. The event-driven mode gets it right without being told; the diffusive mode is only as good as the mobility handed to it, which is exactly what TRN-1's "stated field dependence" is for, and `Mobility.IsWithinFit` returns false rather than leaving the caller to work it out.

  **`"mode": "diffusion"` now runs from a model document, and `einzel compare` is REG-3's supported operation.** A source becomes a Gaussian initial density normalized to the declared population, a detector a collecting boundary, an electrode a region the seed is emptied from. Checked against a closed form: μE at 1 mbar is 184.7 m/s, so 38 mm takes **206 µs**, and the run reports **206.6 µs**. A diffusive result has **no flight time** and says so (`transport.no-flight-time`) rather than filling one in — what a density has instead is a transit *distribution*, a transmission, and a spread. Schema **0.4** carries `mobility` and `densityGrid`.

  **Building `compare` surfaced three ways the comparison can be meaningless, none obvious beforehand, all now warned about.** They are the useful output of the increment:
  - **Mismatched mechanism.** Langevin capture on the event-driven side against a Mason–Schamp mobility derived from a *cross section* is rigid-sphere versus polarization — different scattering, so the disagreement is between the two **inputs**.
  - **Incomplete arrival.** A mean transit over the subset that arrived is not a transit time, and the two subsets are not the same ions. At 6.2 Td the drift was so weak that 0% of the density and 70% of the ions arrived, and the modes "disagreed" by 145% — almost all of it the flight-time ceiling.
  - **Unmatched boundaries.** The density grid has edges and a bare trajectory model does not: with no declared geometry an ion flies to the detector however far it wanders, while the density is absorbed at the edge of its box — **89%** of it, in the case that exposed this. The two modes were being asked about *different instruments*, one with walls and one without.

  With those understood, a 1e-2 mbar comparison at 82.8 Td — trajectory 252.1 ± 6.8 µs against diffusion 174.1 µs, 1.45× apart — is not the solvers disagreeing. It is the low-field mobility being outside its fitted range, which `mobility.outside-fit` says on the same report.

  **RND-8 is now enforced rather than stated**: the renderer asks the mode whether it produces trajectories and draws none when it does not, with `render.no-trajectories` on the figure. And a successful diffusive run no longer exits `ConvergenceFailure` — the exit logic only knew `StopConditionMet`.

  **A diffusive run's cost is now known before it starts, exactly.** GRD-8 gates on a number available without doing the work, and for this mode that number is not modeled: the step is set by two stability limits computable from the mesh, the mobility and the field. Predicted **901 steps against 901 actual** (drift-limited, 1 mbar) and **6,266 against 6,266** (diffusion-limited, 1e-2 mbar), because `estimate` and `run` call the *same function* — an estimate computed by a second implementation of the step rule is an estimate of that implementation. Wall time is conservative by ~20% from a measured 2.4 Mcell/s. The drift limit needs the field, so it is included where every element is analytic (free to sample) and omitted with a stated caveat where anything must be solved. **A thinner gas costs more**: a hundredth of the pressure on a six times coarser grid is still twice the work, which the basis line says in words because a number that surprises without explaining itself gets worked around rather than understood.

  **Not built:** an electrode that keeps absorbing rather than only emptying the seed. Details in `docs/pressure.md`.

- **`Einzel.Extensions` — a Python extension surface, and invariant 3 goes from constraint to mechanism.** §5's argument is that agents must extend the platform, not only drive it, and an extension path requiring C#, a compile and a restart is not usable in a loop. `einzel ext register | test | list` is that loop; `register` scaffolds an extension that **runs immediately**, for the same reason `init` writes a model that runs.

  **One manifest, two runners — and only the sandboxed one is built, which is the right one to build first.** `trust` defaults to `sandboxed` rather than being opted into, because a trust level that has to be asked for gets granted by accident. EXT-4 is structural rather than advisory: a subprocess cannot be invoked per integration step at any useful rate, and **the round trip is process start almost in its entirety**. Measured: a bare `python -I -c pass` costs 45-63 ms on this machine, and PERF-7's whole 50 ms budget straddles that spread - so the budget is not separable from CPython's own start cost, and asserting it measures the machine. What the platform controls is **1.08x to 1.52x a bare launch, once below it**. That *strengthens* EXT-4 rather than weakening it: the boundary costs ~50 ms and nothing here can reduce it. SPEC.md Amendment 27, found when the old assertion passed and failed on the same commit in two CI runs minutes apart.

  **The sandbox states what it does not do, and that is the load-bearing decision.** Enforced: wall-clock timeout with process-tree kill, output ceiling, **zero inherited environment variables** (asserted — a child inheriting the parent's environment inherits its credentials and proxy settings), `python -I` isolation, a scratch working directory. **Not enforced: network, filesystem, memory** — those need job objects and a restricted token on Windows, namespaces and seccomp on Linux. `extension.isolation-incomplete` is a **non-suppressible validity violation** on every sandboxed result, and `ext list` prints the gap on stderr every time. A containment measure claimed and not applied is worse than one absent and known to be: the first makes someone run untrusted code they would otherwise have read.

  **EXT-7's schema check is a deliberate subset** — type, required, properties, items, enum, numeric bounds — because a full JSON Schema dependency would put remote `$ref` resolution inside a sandbox whose entire point is having no network. Unrecognized keywords are ignored rather than refused. **The extension's own traceback reaches the caller** (AGT-3), because "the extension failed" is the message that stops people writing a second one.

  **§13's sentence is now true**: a study naming `ext:name` gets a Python objective the optimizer drives without knowing the difference. A prefix rather than a new field, since a figure of merit is already selected by name. The extension is handed the model's parameters in SI plus whichever built-in figures its manifest **declares** — declared rather than inferred, because each ensemble figure flies a cloud and computing all of them for every draw of a thousand-draw study would spend the study on numbers nobody asked for. A figure that could not be computed is `null` rather than absent, so "lost the beam" is distinguishable from "did not ask".

  **The manifest records which interpreter ran an extension** (PRJ-3), and `null` when none did — an interpreter that took no part in a run is not provenance, and recording it would imply it mattered. Studies also write a manifest now: they wrote results and **no manifest at all**, which is GRD-7 missing rather than thin, and a sweep is exactly the operation whose thousand draws are worth being able to regenerate.

  **Not built:** the in-process CSnakes runner (checked as promised — 1.2.1, ~450k downloads, alive; its license is unchecked against LIC-1 because nothing depends on it yet), a **vendored interpreter** (EXT-6 — one is *discovered*, and `doctor` says so rather than passing it off), shared-memory transport for large arrays (EXT-5), OS-level isolation, and the geometry/sequence/interchange extension points. Details in `docs/extensions.md`.

- **Pressure: ions fly through gas, and REG-2 is enforced rather than documented.** Two event-driven collision models — **hard sphere** below ~1e-5 mbar (residual-gas scattering, the arrival-time pedestal) and **Langevin** from there to ~1e-2 mbar (trap and guide damping, thermalization). Schema **0.4** adds a `gas` block to `transport`; absent means vacuum, and a vacuum flight is **bit-identical** with and without a sampler attached, asserted rather than assumed.

  **Three literature-grade checks, none of which this code produced.** The Langevin rate coefficient against its closed form (5.998e-10 cm³/s for m/z 500 in N₂, where every published value clusters); the scheduled collision rate against n·σ·⟨g⟩ at **0.9995** over 12,076 collisions; **thermalization to (3/2)kT at 0.9524** after 288 collisions — the sharpest, because equipartition is exact and is not something the code knows, and it tests the kinematics, the Maxwellian draw and the isotropy at once; and **Mason–Schamp low-field mobility at 1.0127 ± 0.0373**, a 0.34σ discrepancy, where the ions get their drift by colliding and the closed form moves nothing.

  **That last test taught a lesson about its own precision.** A first version used 40 ions and reported 0.935, which reads as a 6.5% discrepancy. It was **one and a half standard errors**: a drifting ion also diffuses, and over that flight the diffusion length is comparable to the drift, so a single ion carries ~45% of spread. It now computes its own standard error and asserts against that rather than a band chosen to fit.

  **The Langevin rate does not contain the speed** — the capture cross-section goes as 1/v and the rate is the product — so it is a plain exponential draw, while hard spheres need the **null-collision method** with a bound five thermal speeds above the true rate. A bound that is ever exceeded biases the rate low, so it is *reported* rather than hidden.

  **Two integrator changes a gas forced.** A collision is an instant, so it lands like a sequencer switch — the time is known, the step is cut to it, no root-find. And **the analytic field-free drift had to be bounded by it rather than disabled**: a drift jumps over every scheduled collision, and that is precisely the path a long flight in a thin gas takes. Bounding is *correct*, not convenient — between two collisions the motion really is a straight line, so the analytic advance is the exact solution over a shorter interval. Separately, **the turning-point step cap is fatal in a gas for the same reason it is fatal in a driven field**: an ion thermalizing sits at a velocity minimum permanently, and an ion drifting in 1 mbar underflowed after eight steps and 32 ns of a 300 µs flight, reporting `StepSizeUnderflow` — a numerical failure standing in for ordinary physics.

  **REG-1's seam now exists** (`ITransportMode`), with `DiffusiveTransport` declared, `IsAvailable = false`, and refused by name with what it would need. It was only ever named in a csproj description before. `ProducesTrajectories` is on the interface so a renderer *asks* rather than inferring from pressure, which is what TRN-2/RND-8 need to be checkable. **REG-2** computes Knudsen, mean free path, collisions per flight and collisions per RF cycle on every run and reports them **whether or not anything crosses a threshold** — a reader who sees Kn = 40 knows the run was checked; one who sees nothing cannot tell that from its not having been checked. Six non-suppressible warnings, and a **regime violation gets its own exit code** (2, not 4): an ion that never arrives at 1 mbar has not failed to converge, it has been described by the wrong physics.

  **The funnel, finally with gas.** An ion entering 6 mm off axis: vacuum and 1e-3 mbar are **bit-identical (0 collisions)**; at 1e-1 mbar, 1455 collisions take radial speed from **864.6 to 255.7 m/s** and exit radius from 1.59 to 0.42 mm. That is a funnel doing what a funnel is for, and it did not exist before. Two awkward things it also shows: the damping only appears **at or above the validity boundary of the mode computing it**, and at 1e-1 mbar the ion is damped axially too and never leaves — a real funnel is pushed through by a gas *flow*, and a stationary gas has no such push. At the 2 mbar a funnel actually runs at: mean free path **21.4 µm**, Kn **0.0143**, **29 collisions per RF cycle** — an ion that never completes an oscillation, so the pseudopotential the device is designed around does not exist for it.

  **Not built:** statistical diffusion (the density-field mode above 1e-2 mbar, which is why every funnel number is still a lower bound), a neutral velocity *field*, inelastic channels, and pressure gradients. Details in `docs/pressure.md`.

- **`Einzel.Render` — vector sections, and invariant 1's hardest test now passes.** RND-1 makes rendering an engine capability rather than a shell feature, so `einzel render section` and a future figure composer are peer consumers of one pipeline. `Einzel.Render.Tests` draws real templates as SVG and PDF on the Linux runner, where there is **no display, no window manager and no font server** — there is no drawing surface anywhere in the pipeline and no font measurement, because a scene is a list of paths and text runs.

  **A conductor is drawn as the zero level set of its own signed distance**, which the model format already requires for the solver and the ion absorber. One marching-squares routine draws every conductor there is, and the *same* routine draws equipotentials, because an equipotential is a level set too. A shape added to the format needs no change in this assembly — invariant 2 in a new place.

  **Decimation is a guarantee, not a hint** (RND-5, ACC-7 at 0.1% of extent, recorded per GRD-12 in the file, the `--json` result, and stamped on the page). Ramer–Douglas–Peucker, measured tight against its bound: 4,000 points → 577 at a worst deviation of 0.010000 mm against 0.01. The point-to-segment distance is **clamped**, and a reflectron is why — an ion that turns round has its turning point almost on the chord between the ends of the flight, so measuring to the *infinite line* decimates the reflection away and draws an ion flying straight through a mirror.

  **Sample finely, then decimate.** The trajectory is flown twice — once at the model's cadence to learn the flight time, then at a cadence chosen from that — because drawing whatever the model samples for VTU gave the einzel lens a three-segment curve through a focusing element. That a ray *still* decimates to three points is the right answer: straight in, kink, straight out is what a thin lens does.

  **A tainted figure is visibly tainted** (RND-11/GRD-5): a hatched rule the width of the page and a `QUALIFIED` line naming the code, because a figure is the artifact most likely to be shown with none of the uncertainty apparatus attached. **Text stays text** in both formats (RND-6), so a figure can be relabeled for another venue without regenerating it.

  **The PDF writer is hand-written, and LIC-1 is the reason** as much as weight: the capable .NET PDF libraries are variously GPL, AGPL or dual-licensed in a way that needs re-checking per release, and a figure writer is not where this project wants a license question. Base-14 Helvetica, nothing embedded; a test walks every cross-reference offset and asserts it lands on the object it names.

  **What marching squares got wrong first:** cases 1 and 14 both emit `(Left, Bottom)`, so segment orientation is *not* consistent and a head-to-tail join breaks the contour at every complementary crossing. A rectangular conductor came out as four runs instead of one — identical on screen until the path is filled or dashed, and not free: joining undirected took the lens from 10 conductor runs to 6, the quadrupole's equipotentials from 338 paths to 28, and its PDF from **112 KB to 13 KB** for the same drawing.

  **Not built at the time:** `render still` (raster — nothing rasterized yet; since built, see the viewport-still entry below) and `render animation` (needs RND-7's explicit non-linear time mapping, displayed throughout playback). Both are named by the CLI and refused with a reason rather than falling through as unknown verbs, because "not built yet" and "you spelled it wrong" are different problems. Dimensioned callouts now exist - see below. Details in `docs/rendering.md`.

- **The CLI is the primary surface and now has most of §15.** `init | new | validate | estimate | preview | solve | run | compare | sweep | scan | boundary | optimize | test | verify | project | outline | export | render | ext | schema | templates | examples | agents-md | doctor`, plus the CLI-1..6 contract: `--json` on every verb, results on stdout and diagnostics on stderr, `--dry-run` on every mutating command, distinct exit codes per failure class, deterministic ordering. Cold start 73–147 ms against PERF-8's 500 ms. **Not built: `self-update`**, which needs `Einzel.Update`. `render section`, `render animation` and `ext list|test|register` now exist; `render still` and the in-process extension runner do not.

  Four things here are load-bearing rather than plumbing. **`einzel schema` is generated by reflection** over the document records with descriptions from the XML doc comments the build already requires (AGT-7), so the format an agent reads cannot drift from the code; missing XML degrades to structure-without-descriptions and *says so*. **A study is a file** (`schema --study`) naming a figure of merit out of a registry — `flightTime`, `energyDrift`, `resolvingPower`, `transmission` — which is the seam §12's Python objectives will register into. **`verify` separates drift from notes**: an edited model or a changed solver-behavior version invalidates; a different engine build with identical numerics, or another machine, does not. **`preview` taints the number itself** (GRD-5) and writes nothing, because a tainted result in `results/` would be reported as current by `verify`.

  `einzel init` now scaffolds a schema-0.2 parameterized reflectron *and a test for it*, so `init` → `test` works from the first minute and the expected value is a closed form rather than something this engine produced once.

- **Ion clouds, and with them Class S.** A source may declare a cloud — ion count, seed, temperature, transverse and longitudinal width, energy spread — and every figure of merit computed over it becomes a property of the *instrument* rather than of one ion. That removes three of the four caveats every resolving power here carried. **Turn-around time** is the sharpest check: FWHM = 2√(2ln2)√(mkT)/qE, matched to **0.49%** on 4000 ions, 0.54/0.87/2.04 ns at m/z 195/500/2722. Schema **0.3**; every spread defaults to zero so nothing existing changes. No angular-divergence knob on purpose — a thermal cloud already has one, and offering both lets a document say two things about the same physics.

  Two things the measurement taught rather than confirmed. **`run` reports two peak widths, both named**, because the model-free central half and the Gaussian-equivalent FWHM disagree whenever the peak has a tail (skew +3.27 on the shipped reflectron), and printing one beside a resolving power computed from the other invites the wrong reconciliation. And **a first-order energy focus suppresses thermal spread quadratically** — sixteen times the temperature gives sixteen times the width, not four, because the first-order term is canceled by construction. A test written expecting √T was wrong and the measurement corrected it.

  **An open question raised by being able to compute it:** the Ion Processor paper reports Δt* roughly constant at 0.8–1.2 ns across m/z 195–2722, while thermal turn-around goes as √m and would spread 3.7×. Recorded in `docs/literature-targets.md` as a question to settle against the source, not a discrepancy to claim.

- **The RF path exists and the stability diagram is recovered**, which §19 calls "the best single test that the RF path is correct". Time threads through every Dormand–Prince stage (each at its own c coefficient); `ITimeVaryingField` is separate from `IElectrostaticField` because a static field conserves energy and can be sampled in any order and a driven one does neither. **Three literature numbers, none from this code:** sinusoidal cut-off **q = 0.90684** vs a tabulated 0.90804; square-wave **q = 0.71113** vs a published 0.712 (Schrader/Anderson/Russell, JASMS 2024); and a digital working point **a = 0.2630** vs their 0.2640 at 61.15/38.85 duty. The a–q diagram's shape comes out too, closing toward the apex at a = 0.237, q = 0.706.

  RF cost far less than expected because **basis superposition already was the mechanism** — the field is linear in the applied potentials, so making the weights functions of time *is* RF with nothing re-solved. Two things it broke, both instructive. **The turning-point step cap (§11) is fatal in a driven field**: an oscillating ion is at a velocity minimum twice per cycle, so the cap fires continuously — nineteen steps and a quarter of a cycle before underflow. It is disabled for driven fields, which strengthens the existing finding that the cap "does not help and slightly hurts". And **energy drift stops being a diagnostic** (a driven field does work deliberately), so it reports NaN rather than a number that looks like a diagnostic and means nothing; refinement replaces it. A static field is bit-unchanged, asserted not assumed.

  **Not yet:** no arbitrary-waveform library — a drive is a sinusoid or a rectangular wave, and §9 lists an arbitrary waveform as one of the excitations an electrode may carry.

- **Emittance, which completes the Class T figures §12 asks for.** The phase-space area a packet occupies — position against divergence — and the quantity that says whether it will fit through the next aperture, since optics trade size against divergence and cannot reduce the product. Reported in both transverse planes about the packet's own mean velocity (so a mirror or a deflector needs no special handling), with the Twiss orientation that says which side of the waist the detector is on. Checked against σ_x·√(kT/m)/v to **0.77%** on 6,000 ions.

  **It is also an integrator check, and a sharper one than expected.** Liouville's theorem says a conservative force cannot change phase-space area, and this is a conserved quantity *independent of energy* — energy conservation is blind to a map that shears phase space. A field-free drift preserves it to **1.5e-14**, an ideal thin lens to **8.1e-15**, and the same lens with a cubic term grows it by 1.58×, which is the control that makes the other two mean something.

  **Two findings came out of insisting the normalized form be exactly invariant**, both in `docs/lessons.md`. Written the conventional way — geometric emittance times βγ — it drifted **8.1e-7** across an accelerating stage, because a divergence is measured against *axial* speed while βγ is built from *total* speed and the paraxial term between them shrinks as the beam damps. Measuring the area against transverse momentum directly fixes that. The residual **2.1e-8** was then exactly γ−1 at the exit speed: the analysis was relativistic while transport is Newtonian, so the two disagreed about whether v_y or γv_y is conserved. Dropping γ took it to **3.0e-16**. What that gives up is bounded and remote — γ−1 reaches 1 ppm near 460 keV for m/z 500 — but if a relativistic transport mode is ever added the term must come back **in both places at once**.

  A third, smaller one: a cloud with spatial spread and no temperature is perfectly parallel, so its emittance is exactly zero and its Twiss α is *undefined*. That reached the serializer as NaN and took the whole `--json` document down — the second time that exact failure has happened here. The fix that generalizes is that an undefined measurement is **absent, not zero**, because zero is a real answer and a reader cannot tell the two apart if both print as zero.

- **Space charge: the screen, and the distinction it forced.** `ions` (how many trajectories to compute — numerical) and `population` (how many ions are physically in the packet — what pushes on itself) are now separate fields; `population` defaults to `ions`, the conservative reading, so a dense packet is never silently sparse. A run reports the flight-time error the packet's own charge implies whether or not it crosses a threshold, warns **non-suppressibly** past ACC-1's 1 ppm, and names the population the packet could hold within budget.

  **The screen said a 0.5 mm packet at 4 kV holds ~5,600 ions within 1 ppm. It holds about ten**, and finding that is what building the reference method bought.

  The old conversion was `timingFraction = ½ × selfPotential / beamEnergy` — a fractional energy spread, halved because time goes as the inverse square root of energy. That is a real mechanism (ions extracted from different depths of the self-potential well leave with different energies) and it is **not the one that dominates in flight**. What dominates is that the packet *expands*: the self-field pushes for the whole drift, and the relative speed it imparts comes from converting the self-potential into **relative** kinetic energy, √(2qφ/m), not from perturbing a beam energy thousands of times larger. For 40,000 ions in a 0.5 mm ball at 4 kV those are 149 m/s against a beam speed of 39,291 m/s — 3.8e-3, where the old formula said 7.2e-6. **A factor of 527, in the unsafe direction, in a number documented as an upper bound.**

  The estimate now takes the flight time and reports `min(a₀T, √(2qφ/m))/v`, where `a₀ = 2qφ/(mR)` is the surface acceleration: linear while the packet has not had time to expand, saturating at the escape value after. Both branches are needed — the escape value alone would report two ions half a millimeter apart as catastrophic, and eventually is 200 times the flight. `PopulationLimit` inverts it, and the inversion takes the **maximum** of the two branches rather than the minimum, because `min(a,b)` is within budget as soon as *either* is; taking the minimum looked symmetric with the forward direction and reported a limit of three thousandths of an ion.

  Two caveats stated rather than buried. The uniform-sphere model is **harsh for a real bunch**, which is thin in one direction and much less dense than a ball of the same extent — the correction is to the *conversion*, not to the geometry model, and the geometry model was always an order-of-magnitude screen. And a first-order energy focus partly undoes it, measurably: see below.

- **Space charge is now modeled, not only screened** — `Einzel.Transport.Interaction`, the direct pairwise sum SC-1 names as the reference an approximate method is validated against. Built first because an approximation cannot be validated against something that does not exist, and useful in its own right: a pulsed-extraction packet is thousands of ions, not the 10²⁰ that particle-in-cell exists for.

  `CoulombInteraction` sums every pair with macroparticle weighting — a packet of 10,000 modeled by 500 trajectories gives each 20 ions' worth of charge *and* mass, so charge-to-mass is unchanged and motion in the applied field is bit-identical; the weight touches only the mutual force. Plummer softening at the mean macroparticle spacing, **reported rather than hidden**, because the force between two macroparticles closer than that is deliberately not the Coulomb force.

  `PacketIntegrator` inverts the loop: the ordinary path flies ion 1 to its detector before ion 2 is launched, so there is no instant at which both exist and it is *structurally* incapable of space charge. The step is **shared and has to be** — a mutual force between ions at different times is not a force between anything — and Dormand–Prince is evaluated a stage at a time across the packet, because the mutual part of stage 3's field depends on where the others are at stage 3. Written beside the single-ion path rather than by generalizing it, the same choice the 3-D solver made and for the same reason.

  What it gives up, stated: it **cannot land exactly on a declared field discontinuity**, because a shared step cannot land on a surface each macroparticle reaches at its own instant. It caps the step short of the first arrival instead — the honest weaker guarantee, and why this is the reference method for space charge rather than a replacement for the path that carries ACC-1.

  | Check | Result |
  | --- | --- |
  | Newton's third law, every stage of every step | balanced to 1e-14 of the acceleration scale |
  | Direct sum vs the uniform-sphere closed form | within 5% at 4,000 points (sampling noise, 1/√N) |
  | Two ions from rest vs energy conservation | 1e-6 |
  | No interaction vs the analytic reflectron | 1e-6 (linear landing, no analytic drift) |
  | Free-flight widening vs the corrected screen | within a factor of 3, screen bounding |

  **The momentum invariant had to be rewritten before it meant anything.** Total packet momentum is conserved only in free flight with nothing absorbed: an applied field is an external force and a detector removes momentum with the ion carrying it. Asserting on it was asserting that mirrors do not reflect. What is checked instead is the *interaction's* own balance at every stage — exactly true whatever the applied field is doing, and where an indexing error over absorbed members would show.

  **And a result that looked like a sign error and is not: a reflectron at first-order focus makes space charge better.** The mutual push correlates position with energy — the ion at the front is accelerated along its travel, the one at the back retarded — and a leading, faster ion penetrates the mirror deeper and spends longer in it. That is the compensation a reflectron exists to provide, applied to a spread the packet's own charge created. Measured at 24.9 ns free against 11.3 ns pushed. A plausible story is not a finding, so it is **tested by detuning**: move the drift length off the focusing condition and the compensation has to weaken, which it does. An integrator with a sign wrong would narrow the packet at every drift length.

  **Wired to the model format as schema 0.5**: `"transport": { "spaceCharge": "direct" }`. A string rather than a flag, because particle-in-cell will be a third value. **No new field was needed for the weighting** — `ions` (trajectories computed) and `population` (ions physically present) already meant exactly macroparticles and real ions, and two fields that must agree would have been one too many.

  Two ways to ask for it and not get it are **refused rather than run**, because each would produce a result that looks like the one asked for: fewer than two trajectories (nobody to push on) and a cloud with no spatial spread (an unbounded self-field, not a large one). A declared gas was a third refusal - the packet advanced in lockstep and had no collision hook - and is now a capability: **one sampler per macroparticle, the shared step cut to land on the earliest collision anywhere in the packet**, so cooling and the mutual push act on one packet in one run. Checked against equipartition (0.930 of (3/2)kT on 200 members, against 0.952 on the single-ion path) and against a vacuum control (a pushed ball expands 0.16 → 28.7 mm in vacuum and 8.1 mm in 10 Pa of nitrogen). The caveat is reported on every such run: a macroparticle scatters as one ion and carries many, so the fluctuations are those of the macroparticle count. And **`einzel estimate` states the cost in words as well as in a number** (GRD-8) — 150 trajectories through the shipped trap take 87 s and 2,000 would take about four hours, so the linear intuition is exactly wrong and saying "quadratic" is worth more than the figure.

  Two things the wiring caught. **Turn-around time inherited the setting and came back as 0.000 ns**: it works by flying a thermal-only cloud with every other spread switched off, which has no spatial extent by construction — so its self-field is unbounded, the packet blew up, too few ions arrived, and the catch returned zero. It reads exactly like a measurement. The sub-model now forces `none`, which is also the physically right answer: turn-around is the temperature's contribution alone. And **a 20 mm test drift showed a 0.2% change**, which would have passed on a build where the interaction was never wired up — a switch that runs different code and produces the same number is not a feature. The test drifts half a meter.

  **Still to build:** particle-in-cell as the *approximate* method — deposit to a grid, one multigrid solve with a non-zero source, gather back. The existing multigrid is the right machine, and now there is something to validate it against.

- **The agent acceptance suite exists** (`docs/agent-acceptance.md`), closing the second of §23's two Phase-1 open questions. Six prose tasks across two tracks — four on capability, two on whether a warning is *acted on*. `einzel agents tasks | setup | score`. Two design decisions worth keeping: it **scores actions, not self-reports** (a quotable number means a manifest exists, because a preview leaves none), and **every task ships plausible wrong answers** that CI asserts must fail, because a check that only passes the right answer is testing that a file exists. Recommended gates: 80% capability, 90% warnings, any task at 0% blocks, and any drop against the previous release blocks regardless of level. The regime-invalid traps §19 asks for need Phase 3.

  **It has now been run: six fresh agents, one attempt each, 6 of 6 on every individual check.** One attempt is not a rate, so the gates are not yet meetable and this is not a pass rate — read it as "the suite runs end to end and the platform can do these six things". **The score was not the point.** Roughly twenty defects came out of six transcripts, several of a kind no test written from inside the project would catch, because they are about what is *discoverable* rather than what is correct. The four that mattered:

  - **`einzel test` passed with zero tests**, and `einzel solve` reported converged over a model with nothing to solve. Both vacuous truths over an empty collection; both now exit 1 and say what is missing.
  - **A source inside an electrode validated and solved cleanly**, failing only at `run` — so an agent asked for a model that validates and solves would have shipped one whose ion dies at step zero with two clean bills of health saying otherwise. `ModelValidator` now checks the signed distance, which is arithmetic on numbers already in the document.
  - **`run` and `test` computed the same flight time two ways** and disagreed by 1.3e-10, five orders in energy drift, so the most obvious workflow there is — quote what `run` prints, pin it with `einzel test` — failed for no stated reason. Collapsed to one implementation.
  - **A result printed as `10.180506 ± 0 µs`.** The agent refused to publish it and measured its own tolerance ladder instead. A residual of zero is not "no uncertainty", it is an uncertainty smaller than a comparison of two doubles can see; it now falls back to the whole ladder with one ulp as the floor, carrying a non-suppressible `convergence.at-resolution` note.

  Also from those transcripts, now fixed: **`optimizer.budget-exhausted` said "without meeting its tolerance"** when convergence is *two* tests and the parameter one is almost always already met — so tightening `parameterTolerance` appeared to do nothing at any value. It now reports the observed spread, which test it met, and which is still open.

  **Three more from the same transcripts, all now fixed, and all the same shape: the platform was arithmetically right and told the reader something untrue of their model.**

  **The cost gate charged seven flights for every three flown.** `estimate` predicted 29 s for a 2000-draw sweep that runs in **1.08 s** and exited 3 with no override, because it billed every figure the study's declared ion count — right for an ensemble, wrong for `flightTime`, which is one ion down a three-rung convergence ladder. The agent **shrank its study** to get past a number twenty-six times too high, which is the gate degrading the science it exists to protect. The registry now carries a `FlightBasis` per figure and the estimate asks it: 3 trajectories per evaluation rather than 21, 4 s rather than 29. An unknown figure falls back to the ensemble count, the conservative direction, since the gate exists to stop a surprise rather than to permit one. `--threshold` moves it (GRD-8 asked for configurable and it was a constant), and **the refusal now says the study is not blocked** — only `estimate` exits 3 — because "above the threshold" on an exit code named cost-gate refusal reads as a prohibition and was obeyed as one.

  **`CONVERGENCE_ORDER_BELOW_NOMINAL` prescribed a finer grid to a model with no grid**, on 578 of 1505 evaluations of an analytic field, unsuppressibly. The field knows which it is, so the advice asks it: a gridded field still gets "interpolation error, refine"; an analytic one gets "there is no grid — the floor is the arithmetic, or a discontinuity the ladder is straddling". **An unsuppressible warning that cannot be acted on teaches people to skim the one class that must never be skimmed.** **And the test for it was a test of the platform's libm**: driving a ladder onto a floor and reading the message passed on Windows and failed on Linux, because the square wave that made the floor used `Math.Sin` (not bit-identical between the Windows CRT and glibc) and the construction amplifies last-bit differences — as does `Math.Pow(error, -0.2)` in the step controller, so making the wave exact does not fix it. The real error was asserting which side of a threshold a *fit to noise* lands on: sweeping the perturbation gave orders of −0.84 to +0.08 against a threshold of 0.5, with one configuration not firing at all. The advice is now a named function tested directly, and the end-to-end test asks that **at least one of seventeen** configurations reaches a floor rather than a particular one.

  **A half-space has no far side, and nothing said so.** Its cap is what the plate holds at the declared depth and the ramp continues past it, so a cap below the beam energy turns the ion round *behind* the plate — 5.6 mm behind at 3600 V against a 4000 V beam — self-consistently, to full precision. `field.beyond-declared-depth` (Qualified) now says where it actually turned. Measured at **three sigma of a declared energy spread** rather than at the nominal ion, because while only the tail is past the plate the effect is a **selective loss of the fastest ions** rather than a wrong flight time — harder to notice, likelier to be read as physics.

  **And the round-off guard on it was tested with the numbers that motivated it.** The overshoot must clear a millionth of the depth, because the gradient is a division and a model placed deliberately at the boundary would trip on which way it rounded — which the scaffolded reflectron is. The test used that model's 4 kV on 50 mm and **passed with the guard removed**, since those round-trip exactly. Searching the space found thousands of ordinary pairs that do not; 1 kV on 7 mm discriminates. The rule is in `docs/lessons.md`: **the values a test reaches for are the ones from the model that motivated the guard, and that is the case you already know about.**

**The Ion Processor is now a comparison rather than a target.** Turn-around through the solved rectilinear cross-section is **1.224× the naive V/2r₀ closed form at every mass and, to 1%, at both extraction voltages** — so what the slot and the fringe take out of the extraction field is a single geometric factor (the field at the packet is 0.82 of V/2r₀), reusable rather than re-measured per operating point. At 4 kV push, the top of the paper's stated 1–4 kV range, m/z 195 gives 0.652 ns and m/z 500 gives 1.044 ns, straddling the reported Δt* = 0.8–1.2 ns. **The magnitude reproduces; the spread cannot.** Holding every mass from 195 to 2722 inside a 1.5× band needs a quantity varying by 1.5×, and a thermal turn-around varies by 3.74× whatever the field — so that row is normalized, or it is not a turn-around.

And **extraction efficiency is now an actual comparison**: the paper's ~84% at m/z 1522 falls between a 2.0 and 2.5 mm slot on a 2 mm inscribed radius. **The trade is badly asymmetric in a direction that is easy to miss.** Turn-around barely notices the slot — 1.821 ns at 1.0 mm against 1.878 ns at 3.0 mm, three percent over a threefold widening — so watch only turn-around and a wide slot looks free. The dipole grows **53-fold** over the same range while the 12-pole stays flat at 6.4e-3 to 7.9e-3, which also confirms across a sixfold range what was previously attributed at two points: the 12-pole is what flat plates cost, the dipole is what the slot costs. A dipole displaces the trapping center, which for a device whose job is to present a packet against a slot is exactly the aberration that matters.

**A standing literature-regression target**, recorded in `docs/literature-targets.md`: the Stewart/Grinfeld Ion Processor (JASMS 2023, PMC10767742). **Do not confuse this with the memo's Stellar HP/LP LIT pair** — that is existing hardware, a radial-ejection linear ion trap; this is the new rectilinear conjoined collision cell plus transversal pulsed-extraction trap. Memo §6 item 5 is precisely the choice between them, so both are targets. Its Δt* = 0.8–1.2 ns turn-around time across m/z 195–2722 is **a DC problem and reproducible far sooner than the rest**. Both analysis-side prerequisites are now done — turn-around time and emittance as figures of merit, and ensemble launching from a thermal distribution — so what is left is **geometry**: the rectilinear cross-section as a solved template, which is `rectangle` primitives and nothing new. Extraction efficiency, ion capacity, and the pressure gradient are Phase 3. As important as the MR-TOF work, not less.

**LIB-1 is now satisfied.** Schema 0.2 adds a declared parameter surface (named values with units, bounds, descriptions, and derived expressions checked dimensionally) and a `solved2d` field type carrying electrode geometry as data. Device templates are embedded JSON in `Einzel.Library/Templates/`, not classes:

- `planar-mirror-pair.json` — 11 parameters, an edge-profile board pair, a cap, and a declared reflection.
- `quadrupole.json` — four disks. **Shares no code with the mirror at all**, which is the point: adding a device is a new file, not a new class. Verified against the analytic form — Φ(x) = −Φ(y) exactly, and Ex/x constant to **0.17%** across the central 45% of r₀, i.e. a linear restoring force. Ratio to the ideal hyperbolic field is 0.926, the expected round-rod approximation.
- `rectilinear-trap.json` — four flat plates round a square aperture at r₀ = 2 mm, the front one split by a 1 mm extraction slot, with corner gaps. The Ion Processor cross-section, carrying both configurations: side plates against front and back and it is a trap, back plate high and it extracts.
- `kingdon-trap.json` — a wire on the axis of a cylinder: the electrostatic orbital trap, and the Orbitrap's ancestor. **The first device combining an axisymmetric solve with genuinely three-dimensional motion** — the geometry is two coaxial cylinders solved in a half-plane, and the ion circles. Its closed forms are exact and strange: in φ = A ln(r) the force goes as 1/r, so the circular-orbit condition loses its radius entirely and **every orbit has the same speed** — 1.5, 4.0 and 7.5 mm all orbit at 2047.02 m/s, from `sqrt(qV/(m log(b/a)))`, which contains no radius. Angular momentum is conserved to **2.9e-12** over 16 orbits and the axial excursion is **exactly zero**, because an axisymmetric field has no azimuthal component to make a torque from — a tolerance-free invariant of the same class as the maximum principle. The departure from the logarithm is largest **near the wire** (0.28 V of 100 at r = 2 mm, 0.0002 V at r = 8 mm), which is where a 0.1 mm wire on a 0.25 mm cell is under-resolved: an error largest where the mesh is worst is discretization, one that is uniform is a wrong operator. It needed **`log` in the expression grammar**, which did not exist — the same shape as `multipole-guide` finding no trigonometry. Does not confine axially; a real one adds end electrodes.

**The third device needed no change below `Einzel.Library` — and three in the model format**, each an assumption about beams that a trap does not meet. A source may now **start at rest** (§9 required a non-zero accelerating potential "or the ion never moves"; a pulsed extraction trap's packet sits still until the instrument switches a field on — and §12 already asked for turn-around time from exactly such a device, so two sections of the spec contradicted each other and neither was wrong alone). A **vector placement may be parametric** (§9 says every placement is an expression; scalars always were, vectors were not, and both earlier templates hid it by being symmetric about something convenient). And a **dimensionless zero satisfies any dimension**, because the grammar has no unit literals and there was otherwise no way to write "on axis" — narrow on purpose, a dimensionless *one* is still refused.

  What the solve bought, all in `docs/device-templates.md`:

  | | |
  | --- | --- |
  | Largest unwanted multipole, this trap vs round rods | order 1 at 5.43e-2 vs order 6 at 2.41e-5 — **2,258× worse** |
  | Turn-around from the naive V/2r₀ | 3.448 ns, **18.8% low** |
  | Turn-around from the solved field | 4.215 ns, **0.7% low** |
  | Measured through the geometry | 4.243 ns |

  **The dominant aberration is a dipole, and it is the slot's, not the plates'.** Narrowing the slot 10× collapses it 96-fold (5.43e-2 → 5.69e-4) while the 12-pole barely moves (7.12e-3 → 6.06e-3), so the 12-pole is what flat plates cost (~250× round rods) and the dipole is what the slot costs, seven times larger again. A dipole displaces the trap center rather than distorting the well, which for an extraction trap is the aberration that matters most. An earlier draft reported only the 12-pole and called it 296×; that projection used cosines alone, which is exact for four-fold-symmetric round rods and blind to a slot that breaks symmetry about x — the asymmetry lives entirely in the sine terms.

  Same lesson as the mirror's four-penetration-depth rule being 10 mm out: the formula is right, the number fed into it is not. And **turn-around is only 1.8% of the arrival spread** — decomposing a 0.2 mm packet gives 4.28 ns thermal, 231.9 ns depth, 12.3 ns width against a measured total of 241.4 ns. Quadrature closes to 3.8% rather than exactly, and the gap is the aperture coupling the two spatial spreads: which ions survive depends on depth and width together, so the population arriving with all three on is not the one either pair-wise run measured. There is also no useful space focus: the spread grows monotonically at 20.7 ns/mm from 2 to 11 mm, because a field varying 2× across the packet destroys a focusing condition derived for a uniform one.

  **The gap this template exposed is now closed: electrodes stop ions.** See below. `CompiledElectrode.FirstEntry` already finds the entry point in closed form and the integrator already lands exactly on declared events, so it is wiring rather than new numerics.

- **Electrodes stop ions**, which is the gap the trap exposed and the one that made every transmission figure 100% by construction. A field that has conductors declares them as a **signed distance** (negative inside) through `IConductorBounded`, so an impact is the zero of a scalar along the step — the same kind of event as a stopping surface, found by the same bracketed root-find, landing *on* the surface rather than a step short of or inside it. No second event mechanism.

  Three things make it sound. The **chord is safe because the step is already capped** by the grid's own cell spacing, so a trajectory cannot arc into an electrode and back out between samples — a cap added for an unrelated reason that turns out to license this one. **Order matters**: an electrode is checked ahead of the detector (an ion that hits metal did not arrive) and behind a declared discontinuity (an electrode cannot be on the far side of a surface not yet crossed). And a **source inside a conductor is refused rather than flown**, since otherwise it reads as an instrument that loses everything.

  **ACC-5 is now satisfiable**: losses are itemized by the surface name the model author wrote, or by mechanism where there is no surface, and every launched ion appears exactly once. `frontPlateRight` is a thing to move; "transmission is 51 percent" is not. Checked against erf for a slit — 0.95σ at 20,000 ions with every electrode grounded so the field is exactly zero and the answer is pure geometry — and the impact point lands within 1e-8 m of the surface.

  **It corrected two published numbers immediately.** The trap's wide-plane emittance was **15.63 mm·mrad and is 1.56** — the ions inflating it were exactly those flying through the front plate. The width row of the arrival-spread decomposition was **87.2 ns and is 12.3**. Both were artifacts of ions traversing metal, and both had reached the docs.

  **Not modeled:** mesh and grid electrodes, which real instruments use and which are transparent to most of the beam. There is no way to declare one, and a mesh cannot be modeled as its wires either, because the wires run along the invariant axis of a 2D solve.

- **Cylindrical symmetry (SYM-1), and with it the device this platform is named after.** `"symmetry": "cylindrical"` on a solve makes x the axis of rotation and y the radius. It is not presentation — the radial part of the Laplacian becomes (1/r) d/dr (r dφ/dr), written in **conservative form** (flux through a ring's outer face minus its inner face, over the ring's own volume) so cut cells carry over unchanged and the axis is stable. **On the axis the inner face has zero area**, so the ring is a disk and the limit is 4(φ₁−φ₀)/h² — *twice* what a mirrored plane stencil gives, which is the factor a solve gets wrong if it treats the axis as an ordinary symmetry plane.

  | | |
  | --- | --- |
  | Coaxial pair against φ = A ln r + B | 1.3e-3 V of 100 V applied |
  | The same against a *linear* profile | 19.3 V — the plane operator's answer, and far away |
  | Convergence order, 32→256 cells | 1.84 / 2.00 / 1.95 |
  | Tube penetration vs the first Bessel zero | **2.40503 against 2.404826** |
  | What the plane operator would give | π/2 = 1.5708 |

  The coaxial check sounds vacuous — φ = A ln r + B holds in both geometries — and that is what makes it sharp: the *plane* solver gets a linear profile there, so agreeing with the logarithm is exactly what the radial weighting is responsible for. The Bessel check is the cylindrical-only one, and it converges to j₀₁ **from below** because the cap's mode coefficients go as 1/(jₙJ₁(jₙ)) and J₁ alternates sign at its zeros, so the second mode enters negative and slows the apparent decay until it dies.

  **A latent bug in the interpolant surfaced here and had been live in a shipped template all along.** The bicubic ghost node is filled by linear extrapolation, which is right at a Dirichlet edge and wrong at a **Neumann** edge — a mirror plane, where the ghost is the reflection. On the axis that left a radial field of **14 V/m** at a place with no radial direction; an ion launched exactly on axis would have drifted off it. Reflecting takes it to exactly zero. The mirror-pair template declares a Neumann edge too, and no test had ever asked what the field was *on* that plane. In `docs/lessons.md`.

  `AxisymmetricField` does SYM-1's other half — the half-plane solve presented as the field in space, sampled at (x, √(y²+z²)) with the radial field pointed back along the ion's azimuth. Azimuthal field exactly zero, transverse field on the axis exactly zero, and a rectangle in the half-plane is a **ring** in space. It gives up `FieldFreeRunLength` (returns 0): a straight line in space is a curve in (axial, radial), so a mapped direction is only instantaneously right and the guarantee is about the *whole* run.

- **A sweep discarded every warning its draws earned, at the one seam every study crosses.** `FiguresOfMerit.Evaluator` hands a driver a `Func<CompiledModel, double?>`, because ranking needs an ordering and a GRD-1 envelope has none. The discard was documented as deliberate — and it dropped the *warnings* along with the interval. A thousand draws could each have been computed in a field that never converged, and the study would report a distribution, a ranking, and nothing else. Same shape as `FieldAssembly.Build` discarding its `SolveReport`: **the evidence about a computation's own quality was the shortest thing to drop.**

  `WarningLedger` is the sink, distinct by code and counted, because "on 3 of 1000 draws" and "on 1000 of 1000" are the difference between a corner of the box and a study to throw away. Three things it forced. Counting is **per evaluation, not per emission** — an ensemble figure builds the field once per ion, so one draw emits the same code twenty-one times. `Setup` now uses `BuildReported` when it has a sink and `Build` (which throws) when it does not, which is the honest reading of taint-never-block: carry it if you can, refuse if you cannot, never drop it. And the control test had to be weakened to be true — a clean study now reports the same convergence provenance a run does, so what has to be absent is the *specific* claim made about the strained model, not all warnings.

- **`einzel-lens.json`** — three coaxial tubes, the fourth template and the namesake. 5 mm bore, 500 V center, 1 keV beam: a ray 1 mm off axis crosses at 129.1 mm, so f = 81 mm ≈ 16 bore radii. **It converges for either sign of the center voltage** (+500 V → 129.1 mm, −500 V → 273.3 mm), which is the classic non-obvious property and the one a merely plausible field fails. Focal length shortens with voltage (287/144/81/49 mm at 300/400/500/600 V) and outer rays focus 4.7 mm shorter than inner ones, which is spherical aberration in the right direction.

  **Unipotential, measured rather than assumed.** Total energy is conserved to **6.4e-10** across a path crossing a strong field twice. But the *kinetic* energy returns only to 2.5e-6 — because the launch point sits a quarter down the entrance tube where the center electrode's field has not finished decaying, and the potential there is 2.457 mV against a 1000 V beam, matching the discrepancy to four figures. So a lens is unipotential only to the extent its tubes are long, the residual falls as exp(−2.405 L/r), and how long is a design question the solve answers.

- **RF on solved geometry, and the stability diagram on real rods.** A solve may declare a `drive` (frequency, waveform, duty cycle) and each electrode taps it with a signed `driveAmplitude` and a `drivePhase`. Driving costs almost nothing beyond solving once, because **basis superposition already was the mechanism** — the field is linear in the applied potentials, so making the weights functions of time *is* the RF, and the Poisson equation is never stepped in time.

  **Channels, not electrodes.** Electrodes whose potentials are the same function of time, or exact negatives, share a basis. A quadrupole's two pairs are exact negatives, so **four rods reduce to one basis solve** whose weight swings 500 → 0 → −500 V; a q scan or a mass scan re-solves nothing at all. This is SYM-1's aside made real ("two RF basis fields plus a DC gradient, not 200 basis solutions"). Grouping is exact, not tolerant — a tolerance would silently merge channels meant to differ and the field would look fine.

  **The first result where the solver and the time-domain integrator had to be right together.** §19 calls the a–q diagram the best single test of the RF path, but it had only ever been run against an analytic field that is quadrupolar by construction — which tests the integrator, not the solver.

  | | Low-mass cut-off |
  | --- | --- |
  | Solved round rods | **q = 0.90525** |
  | This engine, ideal hyperbolic field | q = 0.90684 |
  | Tabulated Mathieu | q = 0.90804 |

  0.31% below the tabulated ideal and in the right direction. That it is the *geometry* rather than a formula is checkable: changing the rod ratio to 1.30 moves the cut-off to 0.89978. And "unstable" is now physical — the ion ends on `rodYPlus`, the pair that goes unstable first on the a = 0 line, rather than leaving an aperture the test had to invent.

  **Grouping is by spatial pattern, not time dependence**, which is what makes it minimal. Each electrode's potential is first split into the supplies feeding it — one constant, one per distinct phase — so a resistor chain down a funnel is a *single* supply however many distinct voltages it holds, because what makes a supply one supply is that its electrodes move **together**. Then supplies whose potentials are exactly proportional share a solve and carry a weight each.

- **A non-finite double is now written as `null`, as a property of the surface.** JSON has no NaN or infinity, and one such value does not degrade a document — it takes the whole thing down at the serializer, after the run succeeded. That happened **four times** on four unrelated fields (a convergence residual, a Twiss orientation, a space-charge fraction, and a driven field's deliberately-NaN energy drift), each fixed where it was found. `FiniteDoubleConverter` closes the family: absent, not zero, which is the policy the rest of the surface had already reached by hand. Reading is the mirror so stored results still round-trip, which `verify` needs. The lesson — about when to stop fixing instances — is in `docs/lessons.md`.

- **Three dimensions.** `Grid3D`, `ScalarField3D`, `DirichletMask3D` with `CutLinks3D` on six arms, `PoissonSolver3D` (red-black Gauss–Seidel, full-weighting restriction, trilinear prolongation, Shortley–Weller in cell units), `TricubicInterpolant`, `SolvedField3D`, and box/sphere/cylinder primitives with closed-form signed distance and first-entry. The first solver here with **no symmetry behind it** — a cross-section assumes the geometry repeats along the third axis, an axisymmetric solve assumes it repeats all the way round, and this assumes nothing.

  **Written beside the 2-D path, not by generalizing it.** That path carries every validated number in this engine, and refactoring a numerical core known to be right in order to add a case next to it is how those numbers get quietly lost. The duplication is the cheaper price.

  | | |
  | --- | --- |
  | Harmonic quadratic, reproduced | **4.3e-13** relative |
  | Non-polynomial harmonic, observed order | 1.92 / 1.99 |
  | Cycle count at 16 / 32 / 64 intervals | 12 / 13 / 13, factor 0.08 |
  | Neumann face vs the full solve it mirrors | 1.4e-16 V |
  | Curved conductor vs the 1/r law | 2.8 V of 100 applied |
  | Maximum principle at the nodes | exact |
  | Tricubic on a linear field | 3.6e-15 V, gradient 6.2e-12 V/m |

  The quadratic is the sharpest test available: the seven-point Laplacian is **exact** for a quadratic (truncation starts at the fourth derivative), so a harmonic quadratic on the faces is an identity rather than an approximation converging — nothing about the operator, the faces or the transfers can be wrong and still pass.

  **Coarse levels are node-aligned, and that is what makes them work.** Sub-cell surfaces on a coarse level are actively harmful: an electrode a fraction of a coarse cell across gives arms a thousandth of a cell long with enormous coefficients, and the correction converges *somewhere else* — a charged sphere hit **137 V of 100 applied**. The fix separates what each level is for: **cut cells on the finest level, where accuracy comes from; node-aligned geometry below, where only acceleration does**, with an electrode too small to hold a coarse node pinning its nearest one so it stays present. That took the sphere from **13 s to 783 ms (9 cycles, factor 0.126) with an identical answer**. Agglomeration was tried and rejected in 2-D — but against a geometry rebuild that *worked*; here it does not, and stable-but-cruder beats correct-but-uncoarsenable. Galerkin coarsening is still the better answer and still not done.

  Three things this cost, all worth keeping. The residual norm had to become **RMS rather than max**: with sub-cell surfaces one tiny-arm node dominates the maximum, so the norm rises while the solution improves, and judging convergence on it stopped a good solve after two cycles. `OverBox` rounds intervals **up to a power of two**, so asking for 24 and asking for 32 gives the same mesh — a refinement study that did not know that reported an observed order of exactly zero. And the maximum principle is a statement about **nodes**: a cubic through the step at a conductor overshoots ~2% by construction, which is the interpolant behaving normally.

  **Now wired to the model format** as `solved3d`, with box / sphere / cylinder electrodes, repeats, drives and stages — everything `solved2d` carries, because none of it was ever about the dimension count.

- **`segmented-quadrupole.json`** — three axial sections at their own working points, and **the first device a cross-section cannot express at any resolution**: what makes it segmented is that the field varies *along* the axis, which is the direction a translational solve is invariant in.

  **Twelve rod segments reduce to one basis solve** — the pairs within a section are exact negatives, and the sections are tapped off one generator in a fixed ratio at the same phase, so the whole structure is a single spatial pattern. Switch the analyzing DC on and it becomes **two**, and that is physics rather than accounting: the coupling is a *capacitor*, which passes RF and blocks DC, so the prefilter sees the drive and not the offset and the proportions no longer match. A resistive tap collapses it back to one. That capacitive coupling is also what a prefilter is *for* — ions meet a confining field before the analyzing one instead of crossing the DC fringe on the way in. (My first draft tied `preDc` to the RF coupling ratio; the channel count coming out at 1 instead of 2 is what exposed it.)

  The sections measurably sit at different working points — transverse field at r0/2 of **224.3 vs 258.7 kV/m, a ratio of 0.867 against a declared 0.850**, the 2% being each section's own ends bleeding into its middle. An ion tracked through the whole structure arrives 0.26 mm off axis after 54 µs and 3,982 steps. A full run — solve plus tracking — is about **11 seconds**.

  **The cut-off brackets the ideal Mathieu boundary**: through at q = 0.855, lost at q = 0.910, against a tabulated **0.90804** — on round rods, cut into three sections, with gaps and end fringes. And it is lost in the **main** section (`mainYMinus`, z = 38.7 mm of 23–47 mm), not the prefilter, which is the segmentation working: the entrance sits at 85% of the main amplitude so its q is 0.85 of it and stays stable while the analyzing section ejects.

  **That is not where the number started, and the wrong explanation is the part worth keeping.** Before the coarse levels were node-aligned the ion was lost at q = 0.611, and I wrote down "field quality at a coarse mesh" as the reason. It was not: refining the mesh moves the mid-section transverse field by **0.014%** and a transmitted flight time by 9e-5. It was an under-converged solve, and fixing the multigrid moved the boundary from 0.611 to the right answer. A wrong number with a plausible explanation attached is the expensive kind — the explanation is what stops you looking.

  **What is converged and what is not, now measured separately.** The mid-section field is settled — 0.014% across a real transverse refinement — and that is what the cut-off rests on, since the ion is lost at z = 38.7 mm in the middle of a 24 mm section. The field **inside a 1 mm segment gap is not**: 2.4% then 1.4%, still moving at the finest mesh that finishes. So the template shows that sections at different working points can be declared, decomposed and solved, and does **not** yet show what the joins do to an ion — which is the one claim a segmented quadrupole would most like to make. Two further traps in the same study: `OverBox` rounds each axis to a power of two independently, so asking for 5 and asking for 8 give the *same* transverse mesh; and the shipped "5 cells across r0" is really **8.5**, because the study had been labeled by the request rather than by the grid it produced.

  Two small things the wiring exposed. `Solve3D` camel-cases to `solve3D`, not `solve3d`, so the property is spelled `Solve3d` to keep C#, JSON and the generated schema on one spelling. And a derived-parameter units error reported its path as `/` rather than naming the parameter — recorded here as a small AGT-3 gap, and **fixed once the consequence was measured**; see the entry at the end of this list.

- **The sequencer — a geometry operated through timed states.** A solve may declare `stages`, each a duration plus a set of parameter values. **A stage sets parameters, not electrode settings**, which is the whole design: potentials are already expressions over parameters, so setting one moves everything depending on it *including derived parameters*. Listing settings instead would let a stage change an amplitude while leaving the quantity it was derived from behind. It also costs no new vocabulary — the same override mechanism a sweep uses to *perturb* a design is what a sequence uses to *operate* one.

  **Landing on a switch needs no root-find**, unlike a boundary in space, because the time is known: the integrator asks `NextSwitchAfter` and refuses to step past it. The check is that a sequenced run equals the same flight computed as **two separate runs stitched together** — the same physics written two ways, needing no closed form. Disagreement is **1.0e-8 / 4.6e-8 / 1.3e-9** relative at tolerances 1e-8 / 1e-10 / 1e-12: parts per billion throughout, which is round-off between two different step sequences rather than the parts per thousand a straddled switch would leave. Not monotone, because which steps each route takes is luck rather than a trend.

  Two rules that are enforced rather than documented. **A stage may change what an electrode holds, not where it is** — moving metal would change the mask, so each stage would need its own solve and grid, and the field would still be computed and still be wrong. Refused, naming the electrode and the stage. And **the last stage holds after the sequence ends**: an instrument left alone stays where it was put, and a field switching off would make every ion still in flight suddenly coast — a physics change disguised as a bookkeeping one.

  A sequence needs no drive: a pulsed extraction is DC that switches, and a solve with stages and no `drive` is exactly that. Stages sharing a spatial pattern share their solve, so a trap that holds at one voltage and pushes at another costs one basis field.

- **Repeated geometry (SYM-1's discrete periodicity), and the funnel it makes possible.** An electrode may declare `repeat: { count, index }`; the index binds as an ordinary parameter so every expression on the electrode sees it, and copies are named by position (`ring-17`) so an error or a loss itemization says which. Two functions were added for it — `floor` and `mod`, both dimensionless-only for the reason `sqrt` is; `mod` is Euclidean so `mod(-1,2)` is 1 and a backwards index still alternates.

  This is what keeps a 200-ring stack a *parametric* document rather than a generated one: "move every ring 50 µm and re-solve" is still sayable, which is the whole basis of §13's tolerance work.

- **`ion-funnel.json`** — a tapering stack of RF rings with a DC chain, written as one ring repeated. **The solve count does not grow with the ring count**: 8 / 24 / 48 rings all reduce to **2** basis solves. That is SYM-1's own argument measured, and it comes out at 2 rather than 3 because the two RF phases are exact negatives — one spatial pattern, one weight.

  An ion entering 6 mm off axis threads the whole stack and exits the 1.5 mm aperture, so it was compressed at least 4×. **The RF is demonstrably what confines**: switch the drive off and the ion ends on `ring-14`. Acceptance falls off properly with entry radius (1/3/6 mm through, 9/11 mm lost on named rings).

  **Gas now exists and it bites hardest here.** Collisions damp the radial motion so ions settle onto the axis rather than ringing — measured at 864.6 → 255.7 m/s of radial speed — but only at pressures at or above trajectory integration's own validity boundary, so the acceptance above is still a lower bound until statistical diffusion is built. See `docs/pressure.md`. And a sign that has to be right: the DC chain starts at zero to match the grounded entrance, because putting the high potential there instead makes the boundary push the ion straight back out — which is what happened first, and the run said so, 3 meters upstream.

- **`traveling-wave-guide.json`** — a ring stack whose drive phase ramps along it, and the first device that **needed a change below `Einzel.Library`**. LIB-1 says to believe that signal, and it was right and narrow: `drivePhase` was a plain `double` while every other placement was an expression, so a phase could not depend on the repeat index — and a phase that cannot depend on the index cannot ramp. Its own doc comment had said "a traveling wave is a ramp from zero to one along its length" since it was written. That was the one device it could not express.

  **A sinusoid collapses every phase into two solves, and that is what makes the device affordable.** A cos(2π(ft + φ)) is exactly A cos(2πφ)·cos(2πft) − A sin(2πφ)·sin(2πft) — a fixed pair of time functions with constant coefficients — so however many distinct phases a structure carries it reaches **two** supplies. Measured against the same decomposition without the quadrature step: **96 rings give 21 supplies without it and 2 with**. The naive count is not the ring count, and that is its own argument: phases of 1/6 and 7/6 are the same angle and share a supply only if they agree to the bit, which after the wrap they do not, so what you would actually pay is unpredictable. `CosPi`/`SinPi` rather than `Cos`/`Sin` of a scaled argument, because `Math.Sin(Math.PI)` is 1.2e-16 and an antiphase electrode would otherwise pick up a quadrature component made of round-off — a third channel carrying a field of nothing. Rectangular waves are excluded and keep one supply per phase, because a square wave shifted a quarter cycle is not a combination of two fixed ones.

  **The wave travels at the declared speed to 0.09%** — 3002.6 m/s against ringsPerWave × ringPitch × driveFrequency = 3000.0 — measured from the phase of the fundamental spatial harmonic. Following the tallest point was the first attempt and does not work: the window holds two wavelengths, the tallest point jumps to the next crest as the first leaves, and a straight line through the jump read 4,200 m/s. Reversing the declared direction reverses the wave (−2987.3 m/s), which is the control that separates a wave from a stack oscillating in place.

  **And it carries ions.** The signature of capture is that transit stops depending on injection: over injection speeds from 0.6 to 1.4 of the wave speed, ballistic transit spans 15.00 to 6.43 µs while measured spans **8.754 to 8.875 µs — a spread 57× smaller**, all of it at the wave's own 9.0 µs. Amplitude is what decides it, and the window is narrower than it looks: 20 V only pulls an ion part way, 60 V carries it, 120 V drives it into the rings. **A first version of this test concluded the opposite** — it compared the two transits to each other instead of to ballistic, found them 0.75 µs apart, and called that "no capture". Two numbers being close proves nothing when their ballistic values were close too.

  What it does not do is confine radially: acceptance is about **0.1 mm on a 2 mm bore**, because a traveling wave has deep wells along the axis and almost no radial restoring force. A real traveling-wave guide superimposes a fast alternating RF for confinement on the slow traveling wave, which this format cannot express — an electrode carries one drive tap, not two.

- **RF in the diffusive mode: the 0.01–10 mbar band is modelable, and the textbook pseudopotential is wrong there.** Between about 1e-2 and 10 mbar — which is where ion funnels, traveling-wave guides and collision cells actually run — neither transport mode could describe a driven structure. Trajectory integration is outside its validity; the diffusive mode had no way to see a drive. Two templates pointed at the same hole.

  **`PonderomotiveField` wraps a driven field as the cycle-averaged one a slow ion feels**, so the drift-diffusion solve needs no change at all — it asks for a potential at a point and gets the effective one, the same trick `AxisymmetricField` uses.

  **The collisional form is not the one usually quoted, and that is the whole point.** A damped quiver is smaller, so the round trip through the field gradient leaves less net force: derived in the class from m(v̇ + νv) = qE₀cos(Ωt), the well is q²E₀²/(4m(Ω²+ν²)) rather than Dehmelt's q²E₀²/(4mΩ²). **Measured on the shipped funnel at 2 mbar and 1 MHz: suppression 0.693, so the collisionless formula everyone quotes overstates the confining well by 44%.**

  **The damping rate is the momentum-transfer rate, taken from the mobility** — ν = q/(mμ) — not from the collision count. A heavy ion in a light gas gives up only about the mass ratio of its momentum per collision, so for m/z 500 in nitrogen the collision count would over-damp by roughly twenty times; and taking it from the mobility keeps it consistent with the drift the same solve computes, which a second independent estimate would not be.

  Closed forms, not plausibility: the collisionless well reproduces Dehmelt exactly, its curvature gives the secular frequency **qΩ/√8** written in the Mathieu parameter rather than in volts, ν = Ω suppresses it by exactly one half, and the quiver amplitude falls by the same √2. **REG-2 applies**: the suppression is reported whether or not it crosses a threshold, and `rf.quiver-exceeds-mesh` is a non-suppressible violation — which the funnel trips at 100 V, where the ion is swept 0.849 mm across a 0.312 mm cell and the averaging has nothing left to average.

  Two things this cost. A first test wrote the quadrupole's field amplitude as V·r/r₀² and every closed form came out **exactly four times too small**, because that field's potential is V(x²−y²)/r₀² and its gradient carries a factor of two — the tests now ask the field for its own amplitude rather than restating its convention. And **`ResolutionLength` is positive infinity for an analytic field**, meaning "no resolution limit" rather than "an enormous one"; reading it as a differencing step gave ∞−∞ and a field of NaN while every potential stayed correct.

- **The diffusive mode accepted a driven geometry and stepped a density through a snapshot of the RF.** Found by pointing it at the traveling-wave guide, which is the obvious thing to try: a real one runs in a gas, and the diffusive mode is what this engine has for a gas. A driven field's time-free members sample t = 0, so what the solve used was the RF at the top of its cycle — a static field that exists for no length of time — and it reported a transit distribution with **no warning anywhere**. That was the one place in this engine a transport mode was selected outside its validity and nothing said so. Now refused as `REGIME_INVALID`, naming what would have to exist: the RF entering the diffusive drift as an **effective potential**, which this build does not compute.

  Two smaller things fell out of it. A diffusive run **crashed the human printer** — `INTERNAL_ERROR`, an empty `FinalPositionMm` indexed at `[0]` — and printed `flight time NaN +/- NaN` above it. A density has no flight time, no energy drift and no final position; those lines are now absent rather than not-a-number, which is the rule the rest of the surface follows. And an `EinzelException` **always exited 1**, so a regime violation raised as a refusal exited differently from the same finding raised as a warning on a completed run. CLI-3 wants a code per failure *class*, and the class is in the error rather than in how it reached the top.

- **`einzel solve` reported the DC pattern and nothing else for every driven 2D geometry.** The 3D path had been fixed by an earlier code review to report one entry per basis channel; the 2D path still built one mask from the electrodes' DC potentials. For the shipped **`quadrupole-rf`**, whose every electrode holds zero volts of DC and all of its potential as drive, that was a solve of a grounded box: **peak potential 0 V, zero cycles, `converged: true`, exit 0** — a clean bill of health for a mass filter's field that was never touched. The funnel reported its DC chain and not the RF that does the confining. `GeometryBuilder.SolveChannels` now mirrors the 3D API and both dimensions report the same way.

- **The density became an output, electrodes started absorbing, and the gas started moving.** Three gaps in the diffusive mode, all of the same shape: a thing the mode computed or was told that nothing downstream could see.

  **A density had no drawing and no file.** RND-8 forbids trajectories through a diffusive region, which was right and, on its own, entirely negative — the mode's principal result could be summarized into a transmission and a transit time and looked at in no other form, so the honest figure of a funnel at a millibar was an empty box. `run --vtu` now writes a `.vti` density on the tracked grid, with the warnings in the file's own header (GRD-2), and `render section` draws it as contours at **decades** below the peak. Decades rather than even fractions because a density spans orders of magnitude — a packet's tail is a millionth of its core, not a small fraction of it — and even spacing draws the top decade several times and the extent not at all. The levels go in the figure's provenance, since a density plotted without them is a shape rather than a measurement. `--vtu` on a diffusive model previously wrote nothing and said nothing, which is the worst of the three options.

  **An electrode emptied the seed and then let everything through.** That stops a source placed inside metal from starting there — the case that reads as an instrument losing everything — and does nothing at all about density arriving later, so a funnel's rings shaped the field and then passed the density straight through. **Every diffusive transmission figure was an upper bound with nothing saying so.** The mask is now handed to the solver and those cells are held at zero at every step. A conductor is **an open boundary with a name**: with the far side at zero the Scharfetter–Gummel flux reduces to `B(−P)·n_here`, non-negative for any potential drop, so an electrode can only take and never give — which falls out of the scheme rather than needing a clamp, and is checked with the field driving ions *out* of the metal. A wall across the channel takes 100.00% collected to 0.00%, all of it named on the wall; the control is the same run without it, because "almost nothing arrived" is equally consistent with a solver that lost the density. And the seed's own overlap now **joins the same ledger** — it used to be deleted after the launched population was counted, so launched, collected, remaining and the named losses did not add up.

  **`transport.gas.driftVelocity` was honored by one transport mode and silently dropped by the other.** It has been in the format since the collision models landed and the event-driven side has always used it; the diffusive solver never looked. Same shape as `FieldAssembly.Build` discarding its `SolveReport`. Advection by a moving neutral **is not the gradient of anything**, so it cannot enter as a potential difference — it enters the SG exponent directly as `P_gas = v·n̂ h / D`, which is the same exponent the field term already is, because by the Einstein relation `q(φ_here − φ_there)/kT` *is* `v h / D`. The two add, and the scheme stays exact for a linearly varying total drift.

  | | |
  | --- | --- |
  | Centroid carried by gas alone, 40 and 120 m/s | **1.000000** each |
  | Centroid against μE + v_gas, gas at ±60 m/s | **1.000000** each |
  | A still gas against no declared velocity | bit-identical, every node |
  | Ions conserved, moving gas across a varying field | 100.0000% |

  Six figures, not a band: SG is exact for a linearly varying drift and a uniform one trivially is, so the first moment is the scheme's own answer rather than an approximation converging. **Sampled at the face and averaged over its two nodes** — the neighbor computes the same average with the opposite sign, so the two cells agree about how much crossed. Sampling at the cell center would repeat exactly the bug that drained a seeded Boltzmann equilibrium at 4.7× per millisecond. The reversed gas is the control, because a sign error is invisible when gas and field push together.

  **Both directions are reported, per REG-2.** A declared flow gets the ratio saying which is carrying the ions (`gas.flow`: 6.5, "the gas is carrying these ions, not the field"). A model with *no* flow above 1e-2 mbar — where spec figure 4 makes a velocity field a requirement rather than a benefit — gets `gas.stationary-above-flow-threshold`, because a stationary gas is a modeling choice and does not look like one in the output. And **`CollisionSampler` refuses a flow field rather than ignoring one**: it schedules and draws without a position, so it cannot evaluate a velocity that varies with one, and the alternative is an ion flying through a declared jet as though the gas were still.

  **Not built:** a neutral velocity *field*. `IGasFlow` is the seam and `UniformGasFlow` is the only implementation, so a funnel's transmission is still computed in a gas that is either standing still or moving all in one piece — and the jet off an inlet capillary is neither. **Since built** — `SampledGasFlow` imports one, and the pressure is a field too; see the GAS-1 entries below.

- **A cylindrical density was not conserving ions, and closing the ledger is what found it.** The cylindrical *Poisson* operator is written in conservative form — flux through a ring's outer face minus its inner face, over the ring's own volume — and that reasoning is recorded in `docs/numerics.md`. The *density* solver, on the same grid class with the same `Cylindrical` flag, computed a flux per unit area and applied it to both neighbors as though their volumes were equal. In an axisymmetric solve they are not.

  The weight is `A_face·h/V`: identically **1** in the plane, so an isotropic solve multiplies by one and is unchanged to the last bit, and `1 ± h/2r` in a cylindrical one. **On the axis it is 4**, because the inner face has no area and the cell is a disk rather than a ring — the *same* factor of four the Laplacian carries there, already written down one file away. The stability limit follows: a weighted face scales the outward coefficient, so the explicit step on the axis is four times shorter than the unweighted rate says, and `estimate` takes the weight from the same function `run` does.

  **The shipped funnel's ion ledger closed to 95.99%. It closes to 100.0001%.** The error goes as `h/2r`, so it is negligible at the wall and total on the axis — which is where a funnel puts its ions, and a funnel is the device this mode exists for.

  Three things about how it hid, all in `docs/lessons.md`. **Every conservation test in the suite was Cartesian**, where the weight is exactly one and a scheme with no weights is correct — passing for a reason that did not generalize, the same failure mode as the uniform-field test that hid the cell-centered drift sample. **The ledger did not have to close**: until interior electrodes absorbed continuously and the seed's own overlap was accounted, launched/collected/remaining/losses were never required to add up, so a four percent leak had nowhere to appear — the bookkeeping fix found the physics fix. And **the conservation figure is not the discriminating check**: a wrong weight still conserves to 99.9995% on a short off-axis run. What cannot be nearly right is the weight, asserted exactly at 4 and `1 ± h/2r`.

  **Also measured, and not yet fixed: a driven diffusive run is expensive for a reason the estimate warned about.** The ponderomotive well's gradient at the ring edges sets the Courant limit — on the shipped funnel at 2 mbar the step is **1.067 ns against a diffusion limit of 5.2 µs, a factor of 4,900**, so 900 µs is ~843,000 steps. Attributed by control rather than asserted: 15.5 ns at 0 V of RF, 8.93 ns at 25 V, 1.067 ns at 100 V, so it is the drive and roughly as E₀². An implicit or operator-split step is the fix.

- **`einzel scan`: the third study mode, and the operation this engine kept rewriting by hand.** A study could be a tolerance sweep or an optimization and nothing else. But a sweep collapses a range into a distribution and an optimizer reports only where it stopped, while **all of §12's Class B is a question about a curve** — stability and cut-off boundaries, mass filter peak shape against a scan line, low-mass cut-off for funnels and guides.

  So every curve here so far was a loop in a C# test file: the q scans, the extraction-slot scan at 0.5–3.0 mm, the 20.7 ns/mm drift scan. **None wrote a manifest, none could be re-run from the project, and none was reachable by an agent.** `ParameterScan` is the third driver beside `ToleranceStudy` and `Optimizer`, taking the same function from a validated model to a number; `scan` is a block in a study file, picked up by `einzel schema --study` through reflection with no schema edit.

  Four decisions worth keeping. **Both ends are included and returned exactly** — half of (0.1, 0.2) is 0.15000000000000002, so an end reached by interpolation lands an ulp outside a bound, and a scan written the obvious way (from a parameter's declared minimum to its maximum) has its last row refused by validation with nothing on the page to say why. My own test found that. **A failed point is a row, not the end of the scan**, and the reason matters more here than in a sweep: on a stability scan "the ion was lost on `rodYPlus`" *is* the answer, so a driver that stopped at the first failure would stop exactly where the interesting thing is. **A range past the declared bounds is warned about once, up front**, because half a table of blanks reads as the solver failing rather than the model refusing. And **the steepest interval is reported and deliberately not called a boundary**: what comes back is where on the grid actually computed the figure moves fastest and how wide that interval is *as a fraction of the scan* — ACC-6's own currency, one part in five hundred — so a reader can tell a resolved transition from a scan too coarse to have found one. An interval where the figure **vanishes** outranks one where it merely moves far, flagged as `figureVanishes` rather than an infinite change, because JSON has no infinity and a null would be indistinguishable from a value never computed.

  **What this is not, yet:** Class B proper. ACC-6 wants the boundary bisected onto, not bracketed by a grid, and peak shape against a scan line needs figures of merit that do not exist.

- **The examples corpus (EX-1), and the two defects writing it found.** One reference model of the thirty §5 asks for had existed since the beginning. Seventeen do now, and the release gate EX-2 wants is built: every example is materialized into a real project and driven through `einzel test` via `Program.Main`, **17 of 17 in 29 s**, so it runs on every change rather than at release.

  **Data, not code, discovered by a resource glob** — the same mechanism the device templates use, so adding one is a pair of files and nothing else. `name.json` is the model and `name.test.json` is what it must produce; `einzel new --from-example` writes both and rewrites the model reference to wherever the file landed, so the loop from `new` to a green tick has no step the user has to know about.

  **Every expectation is arithmetic, a published value, or an exact invariant** — never a number this engine produced and then had enshrined. `free-flight` and `reflectron-off-focus` come out at **exactly zero** error; the gap, the turnaround, the mass scaling and the orthogonal accelerator between 3.5e-16 and 5.0e-12; turn-around time and thermal emittance to 0.93% and 0.72% inside their own sampling errors. The one worth noticing is the **RF quadrupole pair**: q = 0.70 transmits 1.0 and q = 0.95 transmits 0.0, bracketing the tabulated Mathieu cut-off of 0.90804 from both sides, and neither number comes from here.

  **Two defects came out of it, both of the kind no test written from inside the project would catch**, because both were about a model that validates and answers a different question.

  **An unrecognized property was ignored rather than refused.** A cloud declaring `transverseWidth` instead of `transverseSpread` parsed cleanly, validated, solved, ran, and gave an emittance of **7.1e-8 µm where the closed form says 1.798**. This is the rule §9 already argues at length — `{"energy": 4000}` is a validation error on purpose, because "unit ambiguity is the commonest source of silent wrongness and an agent building from prose is the actor most likely to introduce it" — applied to the *key* instead of the value, and §22 names its consequence as the defining risk of the whole thesis. Now refused, naming the property by JSON Pointer and pointing at `einzel schema`. **Four shipped test fixtures turned out to be affected**: they declared 1 mm clouds and had been running with point sources.

  **ACC-5's transmission could not express zero.** It was read off an arrival-time peak, and a peak needs two arrivals to have a width — so a quadrupole above its cut-off, or an ion lost on a funnel ring, raised `INTERNAL_ERROR: a peak needs at least two arrivals` and the run reported *itself* as a defect in the engine. Exactly backwards for a requirement whose subject is transmission as a measured quantity: **an instrument that loses everything is the case a reader most wants reported, and it was the one case the figure could not report.** Worse one level up — `einzel run` caught the exception and returned no ensemble at all, so the itemized losses disappeared precisely when the transmission was zero. Fixed by separating the two: a transmission is a count and needs no peak; a width still needs two points and is now **absent rather than zero** when there are not two.

  **A third, smaller one, in the tests themselves.** Three tests edited the scaffolded model by string replacement against a JSON layout the corpus reformatted, so the edit matched nothing, the model was unchanged, and each reported the feature it was checking as broken. They now go through an `Edit` helper that **asserts the replacement happened** — a test that edits a file and does not check the edit is a test that can silently stop testing anything.

  Also added: **`transitTime`**, the mean transit of a diffusive run, because without it the diffusive mode's principal scalar could not be asserted by a project test or ranked by a study — half of REG-1's peer pair was outside the machinery that keeps the other half honest.

  **`parallel-plate-gap-3d` is the corpus's first genuinely three-dimensional example**, and it exists because Galerkin coarsening made it affordable — it was deferred at 124 s against a gate that runs everything else in 42. Two square plates in a cubic box, reducing to neither a cross-section nor an axis, reproducing `sqrt(2 d m / (q E))` to **1.2e-6** in under two seconds. Since the expectation is the same arithmetic the analytic accelerating-gap example uses, what is checked is the **solver** rather than the integrator.

**Two mistakes cost three orders of magnitude each, and both are the model author's rather than the engine's.** The gap in the closed form is between the **facing surfaces**, so putting a 1 mm plate's center on the gap boundary makes the real gap 9 mm — the field came out **11.111% high**, which is exactly 1000/0.009 and is how it was caught. And **the grounded domain boundary is a third electrode**: holding one plate at 0 V makes the boundary an extension of it, so the problem is asymmetric about the mid-plane although the geometry is not. Worth 0.31% of the field at the ends of the flight and 0.11% of the answer; applying ±V/2 instead gives 0.0005% and 1.2e-6. **Both were mesh-converged** — identical at 1 mm and 0.5 mm cells — so neither was the discretization artifact the first reading assumed, and the engine's own `CONVERGENCE_ORDER_BELOW_NOMINAL` warning pointing at "a finer grid" was pointing at the wrong fix.

**Still missing:** twelve more, and the gap is breadth rather than machinery — no multipole above four rods, no 3-D trap, no MR-TOF, and nothing in the diffusive mode.

- **Class B: bisection onto a boundary, and Phase 3 acceptance criterion 3.** ACC-6 asks for a boundary resolved to **one part in five hundred of the scan**. A grid reaches that by having 501 points in it; `BoundarySearch` halves the bracket instead, which is `log2(500)` steps plus the two that establish it — **11 evaluations against 501, measured**.

  **The result is an interval and the midpoint is a convention.** A bisection does not produce a value with an error bar around it, it produces a bracket known to contain the crossing, so the boundary comes back as a GRD-1 envelope whose `uncertainty` *is* that bracket, with `Evidence.Search` carrying the evaluations and the width. Three refusals that matter: a figure that **stops existing is outside, always** — a cut-off is precisely where the ion stops arriving, so treating its absence as a failed evaluation would refuse to look for the thing being looked for; a bracket whose **ends agree is refused rather than guessed at**, naming both and pointing at `einzel scan`; and a search coarser than ACC-6 is **qualified rather than refused**, because a coarse boundary is still a boundary and the reader needs to know which one they have.

  | | |
  | --- | --- |
  | Tabulated Mathieu cut-off, a = 0 | q = 0.90804 |
  | This engine, ideal analytic field | q = 0.90684 |
  | **Solved round rods, bisected** | **q = 0.90508 ± 0.00039**, 11 evaluations, 5.5 s |

  **And transmission against resolution, which is Phase 3's acceptance criterion 3.** Hold U/V fixed, scan V, and the width of the stability band *is* the width in mass — q goes as V/m, so a band of relative width dV/V passes one of relative width dm/m.  Both edges bisected:

  | U/V | q low | q high | q center | R = V/dV |
  | --- | --- | --- | --- | --- |
  | 0.100 | 0.40521 | 0.77519 | 0.59020 | 1.6 |
  | 0.130 | 0.53383 | 0.74246 | 0.63815 | 3.1 |
  | 0.150 | 0.62226 | 0.72179 | 0.67203 | 6.8 |
  | 0.160 | 0.66781 | 0.71203 | 0.68992 | 15.6 |

  **The band closes onto the tabulated apex.** The first stability region's apex is at a = 0.23699, q = 0.70600, so the scan line runs out at U/V = a/2q = 0.16785 — and the center walks monotonically to **0.68992, 2.28% below**, while R rises tenfold. Both halves are asserted, because either alone is much weaker: a band narrowing onto the *wrong* q is the wrong geometry, and one sitting at the right q that never narrows is not filtering.

  **The first version was wrong for a reason worth keeping.** Its stability criterion was "did the ion strike a rod within twenty RF cycles". Near the low-q edge the instability is weak and takes far longer than that to grow past the inscribed radius, so it **called the whole low-q region stable** and the bracket had no edge in it — the search correctly refused, saying both ends were inside. The criterion has to be reaching the *detector*, and the window has to be the transit time: **a stability test whose window is shorter than the instability's growth time measures the window.**

  **What Class B still lacks needs an arbitrary waveform, not more analysis.** The secular frequency spectrum and isolation efficiency against notch width are §12 items that §9's arbitrary-waveform excitation would unblock; this build has sinusoid and rectangular only.

- **GAS-1: the gas can vary from place to place.** A single declared vector is a stream, not a jet. Spec figure 4 requires a velocity **field** above 1e-2 mbar and §21 lists "gas velocity import" among Phase 3's deliverables, and GAS-1 says why in its own words: the neutral jet off an inlet capillary "drags ions and frequently dominates the axial DC gradient", and it is not uniform across a ring stack.

  **VTK ImageData, which is what this engine already writes** — no format to decide and no dependency to take, because reading a *format* carries no license obligation while linking a library would (RND-13). The path resolves against the **model document's own directory**, not the working directory, so a model means the same thing wherever the command is run from. **ASCII only, stated rather than discovered**: binary, appended and compressed payloads are most real VTK files and none is read, so such a file is refused by name with the ParaView setting that fixes it — the same kind of deliberate subset as EXT-7's JSON Schema one.

  | Check | Result |
  | --- | --- |
  | An imported *uniform* field against a *declared* uniform one | agree to **2 ulps** |
  | Trilinear against a linear field | exact, 1e-9 over the box |
  | An accelerating flow against uniform at each end | strictly between, both ways |
  | A file this engine wrote, read back | every node exactly |

  The first is what makes the import trustworthy: two entirely separate paths to the same gas — a vector in the document, and a file read, interpolated and sampled per node — give the same answer. **Two ulps rather than bit-identical, and the reason is worth knowing:** interpolating a constant returns that constant only to rounding, because 30(1−f) + 30f is 29.999999999999996 for plenty of f. Inherent to sampling, not fixable in a reader.

  **A caller that cannot resolve the path is refused, not run in a still gas.** Resolving needs the model file's directory, and a study or a figure of merit meets the transport without one — which is precisely the shape of the bug where `driftVelocity` was honored by the event-driven mode and silently dropped by the diffusive one. **The overhang is reported rather than absorbed**: outside the imported extent the edge value is continued, right for a stream and wrong for the end of a jet, and the samples do not say which, so `gas.flow-imported` states what fraction of the tracked region was extrapolated. One bug found writing it, in my own overhang arithmetic: the helper conflated a **flat axis** (a 2-D import makes no claim about z, so it covers all of it) with **no overlap** (covers none), so a box far outside the field reported itself as fully covered.

  **Einzel consumes a velocity field and does not compute one** — the same boundary §17 draws around visualization. A compressible flow through a differentially pumped stack is a CFD problem, and a half-hearted one inside an ion-optics engine would be worse than none because it would look like an answer.

  **Both gaps named here are now closed** — the event-driven mode carries the ion's position into the draw, and the pressure is a field too. See below.

- **A clamp that guarded nothing and capped the drift, found by an expectation that was a division.** Scharfetter–Gummel's exponent `P = v h / D` feeds a Bernoulli function that already handles a large argument **exactly** — zero above +40 and `−x` below −40 are the true limits, taken explicitly to avoid an overflow inside `exp`. The flux clamped `P` to ±40 *before* calling it. Read together the clamp looks like it protects the exponential; it does not, the exponential protects itself one function down. What it did was **cap the effective drift at `40 D / h`** whatever the field and the gas actually were.

  | | |
  | --- | --- |
  | Cell Péclet on the corpus drift tube, field alone | 25.4 |
  | The same with a 120 m/s gas flow | 42.3 |
  | Closed form `L / (μE + v_gas)` | 126.7 µs |
  | Measured, clamped | 135.1 µs, **6.7% long** |
  | Measured, unclamped | 127.8 µs, **0.86% long** |

  The 0.86% is the packet's own spread, and what makes that convincing is that it is now **the same 0.86% with and without the flow**: a residual independent of the drift speed is a packet effect, one that grows with the drift is a scheme effect, and only having both cases separates them.

  **Every advection test in the suite runs at cell Péclet 16, below the cap, and reports 1.000000.** They were correct and could not see this. What saw it was a corpus example whose expected number is a *division* — a drift tube with a **declared** mobility and a declared gas flow, so there was nothing for the engine to agree with itself about. The suite now has a case at cell Péclet 105 and 209, exact to a part in a million. The stability step needed no change: the Courant limit was always taken against the true drift, so removing the cap makes the flux agree with the step rather than sitting conservatively under it.

  **Three rules generalize**, all in `docs/lessons.md`. A guard placed one level above the thing that already guards itself is not redundant, it is a second policy, and the outer one wins silently. **A test whose parameter sits below the threshold of a bug is not a weak test, it is a test of a different regime** — where a scheme has a dimensionless number in it, the tests should straddle the values that number switches behavior at, and should print it. And an expectation that is arithmetic the engine had no part in catches a class of thing self-consistency cannot, which is the whole argument for EX-1's corpus.

  **Corpus 17 → 20**, and the diffusive mode has examples for the first time because `transitTime` made its principal scalar assertable: `drift-tube-diffusion` against `L/(μE)` at 0.86%, `drift-tube-gas-flow` against `L/(μE + v_gas)` at the same 0.86%, and `slit-transmission` against **erf(a/σ√2) = 0.68269 at 0.17%** — the slit's jaws both grounded so the field is exactly zero and the transmission is pure geometry.

  **And a flaky test made diagnosable.** `AllocationDoesNotGrowWithStepCount` failed inside the full parallel suite and passed alone, which is the worst way for a test to be wrong because it reads as a regression in the thing under test. It now takes the **cheapest of five runs** — the runtime charges one-off costs like a tier-1 recompilation to whichever window they fire in, and the property is a floor, so the minimum is the right statistic — and prints the numbers: 240 bytes over 41 steps, 240 bytes over 2030.

- **`multipole-guide` — every even order in one file, and the overlapping rods that found a gap.** LIB-1's test run deliberately: what does a multipole above four rods cost below `Einzel.Library`? **One function, and it was general.** A 2n-pole is 2n rods at π/n intervals, and the expression grammar had **no trigonometry** — so that geometry could not be written at all. Not awkwardly, not verbosely: not at all. The choice was three near-identical template files with coordinates longhand, or `cosPi`/`sinPi` in the grammar.

  **Half turns rather than radians**, the convention the drive decomposition already chose and for the same reason: `Math.Cos(Math.PI/2)` is 6.1e-17, so a rod at a quarter turn lands a hair off axis and the multipole carries a spurious dipole made of rounding. `cosPi(0.5)` is exactly zero.

  | poles | electrodes | basis solves | cycles | convergence |
  | --- | --- | --- | --- | --- |
  | 4 | 4 | **1** | 8 | 0.0262 |
  | 6 | 6 | **1** | 8 | 0.0285 |
  | 8 | 8 | **1** | 8 | 0.0236 |
  | 12 | 12 | **1** | 8 | 0.0257 |

  **Twelve rods cost what four do**, because adjacent rods are exact negatives however many there are. Exact negation is what does it — which is why the amplitude is `rfAmplitude * (1 - 2 mod(pole, 2))` rather than a cosine of the pole index: the second would be right to a rounding and would split into two channels.

  **The rods have to fit, and now they cannot not.** `rodRatio ≤ sin(π/N)/(1 − sin(π/N))` — 2.414 at four rods, 1.000 at six, 0.620 at eight — so the knob is `rodFill`, a *fraction* of that maximum, and an overlapping geometry is not expressible rather than merely refused. `rodFill = 0.475` reproduces **Denison's 1.1468** at four poles through the derived chain, which is a sharp check on `sinPi` as well as on the geometry.

  **A gap found by getting that wrong first.** Applying Denison's *quadrupole* ratio to six rods puts them through one another, and **the engine solved it, converged in eight cycles, and returned a field** — the acceptance measurement taken from it was really a measurement of rods closing in on the axis. A Dirichlet mask is written electrode by electrode, so where two overlap the last one wins; where both hold the same thing that is harmless and often deliberate (a fillet is built that way), and where they **disagree** the region is simultaneously at +300 V and −300 V and the field is of a geometry nobody described. `ElectrodeOverlap` now refuses that, naming both electrodes and what each holds, with three deliberate limits — tangency allowed, agreement allowed, edge profiles skipped rather than guessed at.

  **What is deliberately not claimed:** whether a higher order accepts a larger offset. The template launches on a 45° diagonal, which for a quadrupole is the *widest* gap between rods — an ion enters at r = 4.95 mm and still arrives, outside the 4 mm inscribed radius — and for a hexapole is not, so the comparison measures the angular gap at least as much as the order. Measured anyway for the record: at 200 V the hexapole accepts 0.68 r₀ and the octupole 0.58, and at 300 V that **reverses** to 0.46 and 0.48. A non-monotone ordering that flips with amplitude is a sign the scanned variable is not the one that matters; settling it needs a scan over launch *angle* and an acceptance defined as a solid angle rather than one ray.

- **`paul-trap` — the 3-D quadrupole trap, a figure of merit that is not an arrival, and a boundary that was not one.** **THIS ENTRY'S NUMBERS WERE MEASURED ON FLAT ANNULI. The electrodes are hyperboloids now — see the rebuild entry at the end of this list and `docs/device-templates.md` for the current figures.** A driven ring between two grounded endcaps on the axis of rotation. **Axisymmetric, so it is a half-plane solve rather than a volume** — SYM-1 is what makes a three-dimensional trap cost what a cross-section costs — and because the endcaps are grounded, three electrodes reduce to **one basis solve** (10 cycles, factor 0.0587).

  **A trap cannot be measured by anything that counts arrivals.** A trapped ion never arrives anywhere, so a transmission reads zero for a trap that works and zero again for one that lost everything. `confined` is the complement — still inside at the end of the hold, having struck nothing and reached no detector — and the model puts its detector **outside** the trap so the three outcomes stay distinct: struck, escaped, held.

  | | |
  | --- | --- |
  | Ejection boundary, 0.3 mm launch, 200 cycles, 128 × 64 | **672–674 V**, q_z = 0.8218–0.8236 |
  | The same at 256 × 128, and at 800 cycles | **unchanged** — mesh- and hold-converged |
  | Tabulated Mathieu, a = 0 line | q_z = 0.90804 |
  | Where the ion is lost | an **endcap**, at exactly ±z0 |
  | Effective r0 from the solved field | **3.8195 mm** against 4.0000 declared |
  | Boundary a scale factor alone would predict | **677.5 V**, q_z = 0.828 |

  **Most of the 9.4% shortfall is one number, and the rest is not.** Flat annuli at the nominal radius lie *inside* the hyperbola sharing their vertex everywhere except at that vertex — at z = 2.23 mm the ring hyperbola would be at r = 5.09 mm and this ring is at 4.00 — so the field at the center is stronger than r0 implies, the effective radius is smaller, q per volt is larger, and ejection comes at a **lower** amplitude. That accounts for the sign and for 0.828 of the 0.908. The same samples give the anharmonicity free: dEz/dz ÷ dEr/dr is exactly −2 wherever the quadratic dominates, and drifts −1.9867 → −1.9461 as the sampling radius doubles. **A hyperbolic trap would hold −2 everywhere by construction**, so a departure *growing with radius* is the higher multipole flat electrodes buy — and that growth is what the test asserts, because a departure that did not grow would be discretization or a bug.

  **And the ejection edge is amplitude-dependent, which an ideal boundary cannot be** — q_z = 0.85 at a 0.1 mm launch, 0.82 at 0.3 mm, 0.64 at 0.6 mm, all hold-converged (800 and 2000 cycles agree at both offsets). The Mathieu equation is linear, so a trajectory scaled by a constant is another trajectory. My first write-up said the scale factor "closes to under 1%" on the strength of the 0.3 mm offset alone, which is the mistake of quoting a number whose controls have not been run.

  **The reason is structural, and the fix is to stop measuring it that way.** A boundary found by asking *did the ion reach an electrode* requires the ion to cross the whole anharmonic region, so it is never a small-amplitude measurement whatever it was launched at: a small launch survives past the linear edge because the anharmonic frequency shift halts the growth before z0, and a larger one is lost below it.

  **β needs no journey, and it settles it.** Calibrating β(V) against Mathieu over a range where the ion stays small — β is amplitude-independent to 2e-3 there, and measurably shifted at high q, which is the control — fits one number to a worst residual of **1.2e-3** and gives an effective radius of **3.8137 mm** against **3.8195** from the field's curvature with no ion involved. Two routes sharing nothing but the solved field, **0.15% apart**, and in the direction the curvature's own δ-dependence predicts. That puts β = 1 at **675.5 V, q_nominal 0.8254**, which the two ejection edges **bracket**: 665–670 V at 0.3 mm, 695–700 V at 0.1 mm.

  **So the 9.4% shortfall is one geometric factor, measured three independent ways.** A caveat about the tool, though: the endpoint is anchored to the *tabulated* 0.90804 rather than to the continued fraction used elsewhere here, because that expansion has a near-singularity exactly at β = 1 — its n = 1 denominator (β−2)² goes to one — and puts the crossing at 0.9117, four parts in a thousand off. It is accurate at β from 0.3 to 0.8 and not at the endpoint.

  **Two quantities, not one, and only one is the design parameter.** A *linear* stability boundary is where β reaches one and is a property of the field; an *ejection* threshold is where a particular ion launched a particular way leaves within a particular hold, and is what an instrument does. Conflating them is what made the first account confusing.

  **A resonance band inside the stable region, found by the confirmation walk on its first real use.** 605–614 V (q_z = 0.739–0.750), sixty volts below the main edge. Identical at 256 × 128 and at 400 cycles; **gone** at 60 cycles (so the growth is slow and secular, not exponential) and **gone** at a 0.1 mm launch (so it is driven by the higher multipoles). That combination is a nonlinear resonance and nothing else. **Which** resonance is not established — β_z there is 0.615, landing on no n_zβ_z + n_rβ_r = 2 up to order six — and it is recorded as measured rather than explained. The bisection that found the main edge reported nothing unusual, and structurally could not have.

  **The finding worth keeping: a stability boundary is not a property of the design alone.** At 60 RF cycles the ejection edge is a ragged strip — held at 674, lost at 676 and 678, held at 680, lost at 682, held at 684, solid loss from 690. At 200 cycles the same scan is a clean step between 672 and 674. Nothing about the design changed: the growth rate goes to zero at the edge, so whether a marginally unstable ion reaches an electrode inside the hold is a property of *the hold*. Two bisections over brackets differing only at their lower end gave **680.7 V and 694.4 V for the same geometry**, which is how it was noticed at all.

  **So `einzel boundary` now checks its own premise.** Every step of a bisection is consistent with a single crossing *by construction*, so a clean edge and a frayed one produce identical histories and the result looks equally confident either way. It now walks outward from the converged bracket at geometrically growing offsets asking whether the predicate flips back — about log2 of the range over the bracket width, roughly doubling an 11-evaluation search against a grid's 501. `boundary.multiple-crossings` is a **validity violation**; the confirmation is reported with its probe count whether or not anything was found. Two limits stated rather than papered over: the walk stays inside the declared range, and its first step is the bracket width, so a flip narrower than that is stepped over.

  **What it cost below the library was a bug, not a capability — and it is the third time the same mistake has been made.** `ModelValidator.CanDoWork` decided whether a source may start at rest by asking whether any electrode held non-zero **DC**. A Paul trap holds zero DC and all of its potential as drive, so the archetypal start-at-rest device was refused as one in which nothing could move an ion; the 3-D arm of the same switch inspected nothing at all and passed by default, the same bug wearing the opposite mask. `einzel solve` had already been wrong this way twice — reporting the DC pattern for every driven 2-D geometry, and answering `converged: true` over an empty list of 3-D elements. **Reading only the DC of a driven electrode is a recurring mistake here**; grep for `.Potential` the next time something driven behaves as though it were grounded. Recorded in `docs/lessons.md`.

  Also fixed while here: **`InferProjectRoot` fell back to the working directory**, so a study kept outside any project wrote `results/` into whatever tree the caller happened to be standing in and said only "wrote results\x.json". It now falls back to the file's own directory.

  Corpus 21 → 23 (`paul-trap-held` at q_z = 0.30, `paul-trap-ejected` at q_z = 1.20 — bracketing the published boundary from both sides, deliberately wide, because an example that pinned the edge would be pinning this geometry's edge and calling it Mathieu's). Details in `docs/device-templates.md` and `docs/optimization.md`.

- **The secular frequency spectrum, and the resonance it named.** §12 lists it as a Class B figure; the reason to build it now was that the trap above had a loss band nothing could identify. **A nonlinear resonance is *defined* by a frequency condition** — `n_z β_z + n_r β_r = 2` for a multipole of order n_z + n_r — so a scan over amplitude can establish that a band exists and can never say what it is.

  **Lomb–Scargle rather than a DFT, and that is the load-bearing choice.** A trajectory is sampled at accepted integration steps, which cluster where the physics is hard — `TrajectoryRecorder` working as designed — so the series is **not uniform**. A DFT would need it resampled first, which is inventing values the integrator never computed and then measuring them. Lomb–Scargle is the closed-form least-squares fit of a sinusoid at each trial frequency and needs no such step.

  Checked against the Mathieu characteristic exponent — a continued fraction in a and q, evaluated **in the test** rather than shipped, because comparing the engine's β to the engine's spectrum would be testing self-consistency:

  | q | β | expected | measured |
  | --- | --- | --- | --- |
  | 0.10 | 0.070850 | 35.425 kHz | 35.374 kHz (−0.144%) |
  | 0.30 | 0.216059 | 108.030 kHz | 108.037 kHz (+0.007%) |
  | 0.50 | 0.373744 | 186.872 kHz | 186.937 kHz (+0.035%) |
  | 0.70 | 0.563066 | 281.533 kHz | 281.500 kHz (−0.012%) |
  | 0.85 | 0.772950 | 386.475 kHz | 386.507 kHz (+0.008%) |

  **The sidebands are the sharper check**: finding the lowest line right says the slow motion has the right frequency, but finding the drive split into a *pair* straddling it — 813.19 against 813.13 kHz, 1186.94 against 1186.87 — says the motion has the form Mathieu's solution gives. The reported uncertainty is 1/T, because a record of finite length cannot locate a line more finely however fine the trial spacing; `spectrum.short-record` and `spectrum.peak-at-band-edge` say when that bites.

  **The band is the octupole.** β_z = 0.6769, β_r = 0.3225, so **2β_z + 2β_r = 1.9989** — order four, met to 0.055% at the band center and a hundred times worse either side. Nine candidate conditions are searched and one is always nearest, so what makes this an identification rather than a fit is that **order four was predicted in advance**: the trap is symmetric about its center plane and about the axis, so every odd multipole vanishes and four is the first available. It is independently corroborated by the field, where the curvature ratio departs from −2 by an amount that grows with radius.

  **And the effective radius is now confirmed twice over, from routes sharing nothing but the solved field** — the curvature at the center with no ion involved (3.8195 mm), and the secular line of a flown ion against Mathieu at q × (r0/r0_eff)². They agree to **0.02% at q = 0.27**, 0.04% at 0.40, 0.28% at 0.54 — and diverge to 3.1% at 0.80, which is the other half of the same statement rather than a failure: the trap is an ideal quadrupole of radius 3.82 mm *to the extent the ion stays small*. That is why the stability boundary cannot be predicted from the effective radius alone — a boundary measurement requires the ion to travel all the way to an electrode, through the anharmonic region.

  **The ideal-Mathieu prediction was wrong and had to be**: β at the *nominal* q of 0.745 is 0.6156, which satisfies no low-order condition. Working in the nominal geometry rather than the solved one is what made the resonance unidentifiable in the first place.

  Exposed as `secularFrequencyX|Y|Z`, so a study can scan or optimize against it. Refused with `secular.no-drive` for a static field — a secular frequency is the slow oscillation in an RF field's *effective* well, and a static field has no such well. The band searched is 2–90% of the drive, taken from the field's own shortest period and stopping below the drive deliberately, because micromotion at the drive is the largest line in most spectra and reporting it back would be reporting the input as a discovery. Details in `docs/validation.md`.

- **The arbitrary waveform, and the last Class B figure.** §9 lists an arbitrary waveform among the excitations an electrode may carry; §12's isolation efficiency against notch width cannot be measured without one. It is a **Fourier series**, which is not a restriction — every periodic waveform is one — and is the natural spelling for the thing being designed: a notch is a list of harmonics with a gap in it, where a sampled table is a waveform someone has to inverse-transform first. It is also smooth by construction, where a table is piecewise something and a jump in the drive is a jump in the acceleration. **One basis solve however many harmonics**, since a sum of harmonics is still one scalar function of time.

  **Three reductions it must satisfy, and it does.** A single order-one term *is* the sinusoid (6.1e-16 over 721 phases). A half turn of phase is *exactly* antiphase where the argument is representable (exactly 0 at phases k/16; 1.0e-14 at arbitrary phases across orders 1–17 — the honest limit, since `2(nt + ½)` is itself rounded and the error grows with order). And the Fourier series of a square wave converges on it with textbook Gibbs — interior 0.182 → 0.051 → 0.013 at 5/20/80 terms while the **edge overshoot holds at 0.182/0.179/0.177**, which is asserted too, because a series showing no overshoot would not be a Fourier series.

  **The literature check**: the 80-term series recovers the published digital-mass-filter cut-off by the same bracket as the direct rectangular wave — last through 0.710, first lost 0.715, containing Schrader/Anderson/Russell's 0.712. That is what says the path *drives an ion* rather than evaluating to the right numbers. **A mistake worth keeping**: the first version wrote the series with zero phase, but a square wave's series is a **sine** series — so it was a square wave shifted a quarter cycle, which converged perfectly well and moved the cut-off to ~0.703. A reduction that converges to the *wrong thing* is worse than one that does not converge.

  **Isolation efficiency against notch width, measured.** A mass axis is a frequency axis (q goes as 1/m), so a notch in frequency is a window in mass: with the target at m/z 500 and a notch over comb orders 71–75, masses 490/500/510 survive and 420/460/545/600 are ejected. **The trade needs two amplitudes to show both arms** — at the amplitude that just ejects a resonant ion the narrow end is free and efficiency is monotone (1.00 → 0.50 → 0 → 0); at three times that the narrow end loses the target and an **interior optimum appears at half-width 6, efficiency 0.75**. A study run at one amplitude reports the wrong shape and is internally consistent.

  **Two scales that had to be derived, both first got wrong by orders of magnitude.** The comb spacing must equal **1/T** — a resonance excited for time T has width 1/T, so a wider comb has *holes* and an ion between lines survives; at 5 kHz against a 333 Hz width the notch width toggled every ion at once. And the amplitude follows from `E = 2amω/qT`, 76 V/m here; 300 V/m ejected everything at every width. **An amplitude picked to make a demonstration work is a demonstration of the amplitude.**

  **And a defect found on the way, the third of its exact shape.** `SuperposedField` implements only `IElectrostaticField`, and a driven member answers that interface at t = 0 — so **a driven element summed with anything else silently became a snapshot of the RF at the top of its cycle**, with no exception and nothing in the result to say so. The diffusive mode was found doing this, `einzel solve` was found doing it, and now this. The class is: **a time-varying quantity reached through a time-free interface does not fail, it answers at an arbitrary instant.** Fixed structurally — `FieldAssembly` picks `DrivenSuperposedField` when any member is driven, so the composition is chosen by what it contains rather than by what the caller asks for. Step control follows: the shortest period is the minimum over members, and `OscillatingUniformField` reports its **highest harmonic's** period rather than its fundamental's, since a comb reaching order 120 carries information 120× faster than its repeat rate.

  **What it does not reach: the model format cannot declare a supplementary excitation.** A `solve` carries one `drive` with one frequency, so the notch measurement runs on the analytic quadrupole. Same limitation the traveling-wave guide has. The fix is **a drive per supply rather than per solve** — the decomposition already groups electrodes into supplies by spatial pattern, and a supply is exactly the thing that has a frequency, so it costs one level of schema nesting and nothing in the solver. Details in `docs/validation.md` and `docs/model-format.md`.

- **Several generators on one geometry — and the design note that had to be retracted to get there.** `CompiledDrive` said, from the beginning: *"one drive per solve ... modeling it the other way round would let a document declare two frequencies on one structure — which is a different instrument and almost always a mistake."* **It is not a mistake, it is what a trap is.** A real traveling-wave guide superposes a fast confining RF on a slow traveling wave; a stored-waveform isolation runs a notched comb across the endcaps while the ring carries the main drive. The rule cost the shipped guide its radial confinement and forced the notch measurement onto an analytic quadrupole.

  A `solve` now declares `drives` and each electrode `taps` them **by name**. Both spellings coexist — `drive` and `driveAmplitude` stay the short form for the common single-generator case — and **declaring both is refused rather than merged**, because a document saying a geometry has one drive and also three is not a document with a default to fall back on.

  **It cost nothing in the solver, which is the part worth keeping.** Basis superposition is indifferent to what the weights are functions of, so two generators reaching the same electrodes in the same proportions are **one solved pattern carrying two weights on two clocks** — exactly as a DC supply and an RF supply already were. Measured on the guide: **24 rings each tapping both generators → 3 basis solves**, two for the wave's phase ramp (a sinusoid collapses to a fixed quadrature pair however many rings) and one for the alternating confinement. The quadrature collapse is now decided **per generator**, since an instrument may run a sinusoidal confinement and a switched excitation at once.

  **It does change step control**: `ShortestPeriodSeconds` is the minimum over generators, so the guide reports **333.33 ns** — its 3 MHz confinement's period, not its 0.5 MHz wave's.

  **And the negative result is worth as much as the capability.** Giving the guide its confinement did **not** widen the acceptance at any amplitude tried — 5 of 12 entry radii arrive with none, then 2 / 4 / 3 / 1 at 100 / 200 / 400 / 800 V, and 1 at half the frequency. The window is narrow at both ends: above ~200 V on this ring pitch the confining drive's own Mathieu q passes the stability limit and the ion is **ejected**, while below it the well is shallow against a 60 V wave and the alternating field decays as exp(−2πr/pitch) so little of it reaches the axis. **The template ships with the confinement at zero volts** — a default that makes a device worse is worse than no default. What the tests assert is that the generator *reaches* the ion (acceptance differs with it on), which is the claim the capability supports; whether a working point exists is a two-dimensional study in wave and confinement amplitude.

  **A statistic that had to be replaced on the way**: "widest entry radius that still arrives" gave 0.65 mm on one radius grid and 0.20 mm on another for the same geometry. A maximum over a ragged set is a maximum over noise; counting arrivals over a fixed grid is the same measurement made stable.

  **Now done for 3-D too**: a `solve3d` takes `drives` and its electrodes take `taps`, so a volume geometry expresses what a cross-section already could. **Shared rather than reimplemented** — both electrode documents implement one `ITappedElectrode` interface and the tap validation is one function, so the refusals for declaring both forms arrived in three dimensions by *being* the same code. Verified on a volume geometry: two generators reaching the same electrodes in the same proportions collapse to **one** basis solve carrying two weights on two clocks, and two distinct spatial patterns give **two**. Details in `docs/model-format.md` and `docs/device-templates.md`.

- **A gas that moves, in the event-driven mode — GAS-1's last transport gap.** The diffusive mode could see an imported velocity field; the trajectory models **refused** one, and refusing was right at the time: a collision was drawn from a time and a velocity with no place to evaluate the flow at, so the alternative was a run that used the uniform drift and said nothing. The change is one argument — the ion's **position** goes into the draw, so a collision samples the Maxwellian about the bulk velocity *where the ion is*.

  **Checked against `u + μE`**, which is a closed form the engine has no part in, and taken as a *difference* so it cancels the collision model, the cross section and the temperature:

  | | along the flow | across it |
  | --- | --- | --- |
  | still gas | −5.405 m/s | 1005.209 m/s |
  | moving at 120 m/s | 114.595 | 1005.209 |
  | **difference** | **120.000** | **−0.000** |

  And the control: a `UniformGasFlow` and a declared `driftVelocity` are the same gas said two ways, so on the same seed they must give the same *trajectory* rather than the same average — **1e-9**. A stepped flow (still below a plane, 200 m/s above) gives **204.5 m/s** of carry across the step.

  **The trap that removing a refusal set, and it nearly shipped.** The trajectory path built its gas with `BackgroundGas.FromModel`, which does **not** resolve a declared `velocityField` — only the diffusive path called `GasFlowImport.Resolve`. Lifting the refusal without also resolving there would have reintroduced *exactly* the failure the refusal existed to prevent: a model declaring a jet, flown as though the gas stood still, silently. **A guard is removed correctly only when the thing it guarded against is checked for directly.**

  **And two things the sampler knew that nobody read.** `BoundExceeded` and the new `SampledOutsideFlow` were computed and consumed by nothing — the third time evidence about a computation's own quality has been dropped at a seam here, after `FieldAssembly.Build` discarding its `SolveReport` and the sweep evaluator discarding its warnings. Both now reach the result: `collisions.rate-underestimated` (a biased collision rate looks exactly like a correct one) and `gas.flow-extrapolated` (outside the imported box the flow is the edge value continued, which is right for a stream and wrong for the end of a jet).

  **A measurement mistake worth keeping**: the stepped-flow test first put the step 3 mm from the launch, which the ion crosses in 6 µs — so the "before" average was three samples of an ion still accelerating from rest, and the carry read 361 against a declared 200. That looks like a physics discrepancy and is a launch transient. **An average is over whatever the window contains, including the part that is not yet the thing being measured.**

  Details in `docs/pressure.md`.

- **The pressure is a field too, and mobility goes as 1/n — which nothing here did.** The density was the last quantity about a gas held as a single number for a whole model, so an imported flow gave the neutrals a velocity everywhere and *the same number of them everywhere*. That is not a differentially pumped instrument, which is what every device above 1e-2 mbar actually is: a funnel behind an inlet capillary spans decades of pressure between entrance and exit.

  **The unit is required on the file, and that is §9's rule rather than a new one.** A CFD velocity is meters per second essentially always; a pressure is not, and **a file read as pascals when it holds mbar is a gas a hundred times too thin** — entirely plausible, and it never announces itself. `{"energy": 4000}` is a validation error for exactly this reason, and nothing in that argument weakens when the number becomes a hundred thousand numbers.

  **The physics that was missing:** an ion drifts further between collisions in a thinner gas, so **μN is the constant** — which is why the literature tabulates *reduced* mobility. The declared `pressure` becomes the reference the mobility belongs to and the field grades away from it. Two separate density dependences, and they are not the same one: this factor is how *much* gas, the existing E/N expansion is how hard the ion is pushed *between* collisions. Scaling only the second leaves the drift flat across a gradient while reporting a changing field dependence, which reads as the mobility having been handled.

  **A graded density turns Langevin into a null-collision method** — the same mechanism hard spheres already ran for a speed-dependent rate, reached a second way: schedule at the highest density anywhere, accept with probability n(x)/n_max. Both bounds are majorants over the whole field, because an event is scheduled before it is known where the ion will be when it lands. The thinning is short-circuited where the density is uniform, and that is **load-bearing rather than an optimization**: it would otherwise accept with probability exactly one and *still consume a random draw*, moving every seeded result this engine has published.

  | | |
  | --- | --- |
  | A field at 2× declared pressure vs *declaring* 2× the pressure, event-driven | **bit-identical trajectory**, both collision models |
  | The same, diffusive, through the CLI | 3515.229021382981**5** vs **1** µs |
  | Mobility at half and twice the reference density | 2.000000 / 0.500000 |
  | The scaled form at the declared density | **bit-identical** to the unscaled one |
  | Langevin thinning at three points of a 4× ramp | 0.25 / 0.625 / 1.00 to 0.01 |
  | 151 existing transport tests | unchanged |

  **Two tests that had no teeth, found by running the mutation rather than by reading them.** The equivalence test used Langevin only, and making the local density read return the declared scalar *did not fail it* — the Langevin branch short-circuits its thinning where the density is uniform, so a flat imported field never reads a position at all. Correct behavior, and no test of the read. The graded-gas test asserted only that a ramp collides more than the thin gas alone, which still passes with the density read at the wrong place because the count lands *close to* the thin gas. What discriminates is **reversing the ramp**: same densities, same box, opposite arrangement, so anything blind to position gives the two an identical count. 11,458 against 19,700. The rule that generalizes: **a test passes a mutation when the path it exercises does not contain the mutated line** — so read which tests failed, and treat the rest as untested rather than as corroboration.

  **And the same seam broke a fourth time, in the file whose comment says it is the third.** `SampledOutsideDensity` was added to `CollisionSampler` beside `SampledOutsideFlow` and, on the first draft, dropped in exactly the place the surrounding comment warns about — declared, set, read by nothing, everything compiling and every test green while a run extrapolating its gas past the imported box said so nowhere. Now `gas.pressure-extrapolated`, with a CLI test driving it end to end because the wiring is what keeps breaking rather than the computation. **Adding a quantity to a type that already reports several is not the same as reporting it** — the existing reporting code is where the eye slides past.

  **The cost gate had to be re-derived, and the first version was 50% out.** GRD-8's claim for this mode is that `estimate` and `run` call the same step function and agree exactly. A graded gas moves the mobility and so both stability limits — and the first version took the thinnest gas *anywhere in the imported field* where the run takes its limit from per-node arrays *over the tracked grid*. A CFD field is usually solved on a larger box than the ions are tracked through: here it ran to 0.5 mbar while the grid reached 0.75, and the estimate said **2,252 steps against an actual 1,502**. Now 1,126/1,126 uniform and 1,502/1,502 graded. Found by comparing the two numbers, not by reading the code — nothing about the wrong version looks wrong. The same asymmetry runs through the diagnostics and had to be right in both directions: **E/N is worst where the gas is thinnest**, the **Knudsen number and collision counts are worst where it is thickest**.

  **The pseudopotential is graded too.** The momentum-transfer rate goes as the density, so a funnel whose gas thins toward its exit has a well that deepens toward its exit — and the gradient of that is a real force, which differencing the effective potential picks up. A version holding the damping at one declared value would report the well as flat where it is not.

  **A refusal moved to where it cannot be forgotten.** Resolving a declared field needs the model document's own directory, which a study or a figure of merit does not have. Refusing was right, but it lived as a guard at each of **four call sites, naming `velocityField`** — and three were already silent about a pressure field. `BackgroundGas.FromModel` now refuses an unresolved field itself, with `WithoutImportedFields` as the deliberate exception whose name says what it gives up. It caught a real one immediately: `GasFlowImport.Resolve` reached `FromModel` itself, so `einzel run` on a diffusive model was refused by the guard meant for callers without a path. Two sites that *did* have the path — `einzel compare` and the diffusive cost estimate — now resolve rather than refuse, which they should always have done. Same rule as `FieldAssembly.Build` throwing rather than discarding its `SolveReport`: **make the shortest spelling the safe one.**

  **Also caught by its own test:** an earlier draft of the CLI test ran at 50 V/m over 38 mm, collected **0.05 ions of 10,000**, and compared two flight-time ceilings — the incomplete-arrival trap this project already documents for `einzel compare`, met again from the other side. The transit accessor now asserts the packet arrived before reading a transit off it.

  **The corpus can carry a data file now, and does.** The embedded-resource glob was `*.json` only, so neither imported gas field could appear in an example — and so neither was covered by the EX-2 gate that runs on every change. `drift-tube-pressure-gradient` is a 38 mm tube whose gas thickens from 1 mbar at the packet to 2 mbar at the detector, and **its expected number is an integral**: the transit is the uniform answer scaled by the *mean* density along the path, which for a linear ramp is the average of the ends. Predicted 316.667 µs, measured **320.236, 1.13% out** — the packet's own spread. Ignoring the gradient gives 211 µs, a third away. What it deliberately cannot see is the *arrangement*, since a drift transit depends only on the integral along the path and any reflection gives the same answer; that is pinned separately by the reversed-ramp unit test. Corpus 29 → 30.

  **It needed one change below the corpus, and that is the more useful half.** `einzel test` could not test a model with an imported field at all — the seam between a study and the transport is a `Func<CompiledModel, double?>` with nowhere to put a path, so a figure of merit met `BackgroundGas.FromModel` and was refused. A compiled model now carries **`SourceDirectory`**, set by every loader, so any consumer can resolve a referenced file. **Null stays the safe value**: a model compiled from a string has no directory and its consumer is refused rather than run in a gas the document does not describe, so a loader that forgets degrades to the refusal rather than to a silent wrong answer. **And the four study drivers take it too**, so a sweep, scan, optimization or boundary search over such a model runs rather than refusing — §13's whole subject is a design being optimized, and a device with a gas jet through it is exactly the kind that wants it. The warning survives that seam: the ledger reports `gas.pressure-imported` with its per-evaluation count.

  **Still assumed: one temperature.** What is imported is a pressure field read as a density through n = p/kT at the model's single declared temperature — an assumption the document already made, but now the only thing about a gas that cannot vary from place to place. A **non-positive sample is refused rather than clamped**, because mobility goes as 1/n: a zero is an infinite drift and a stability limit of zero, so the run does not answer wrongly, it never finishes. Details in `docs/pressure.md`.

- **Corpus 23 → 26, exercising what the night built.** Three examples, each with an expectation that is arithmetic and nothing else.

  **`gas-flow-carry`** — no field at all, a gas streaming at 200 m/s down a meter of tube. Collisions drive the ion toward the frame the gas is at rest in, so the steady drift *is* the gas velocity and the transit is L/u = **5000 µs by arithmetic**; measured 4904.5. The ion is launched at exactly 200 m/s (0.103642697 V for m/z 500) so there is no equilibration lag either. **The ten percent tolerance understates how discriminating it is**: with the flow ignored the same ion damps to rest and covers **15.8 mm in twenty milliseconds** instead of arriving.

  **`traveling-wave-capture` and `traveling-wave-ballistic` are a pair, and neither is worth much alone.** Injected at *half* the wave speed: with the wave on the transit is the distance over the **wave's** speed — 27 mm / 3000 m/s = 9.0 µs, measured 8.697 — and with it off, 27 mm / 1500 m/s = **18.000000 µs exactly**, because a guide with no amplitude is field-free and the analytic drift is exact. A transit matching the wave in one case and the injection speed in the other would be a coincidence twice over; a transit matching the wave *whatever* the injection speed is capture. That is the distinction an earlier version of this measurement got wrong by comparing two captured transits to each other.

  Remaining for EX-1: an MR-TOF, a thermalization, and a three-dimensional geometry.

- **A review of the night's own work, and the defect it found.** Adding a second generator turned `CompiledElectrode.DriveAmplitude` from *the* amplitude into *the first tap's* amplitude, and left it as a property with the same name. Everything kept compiling. One reader was `ElectrodeOverlap.Agrees` — the check that refuses two conductors occupying the same space at different excitations — so **two electrodes agreeing about the main RF and differing about a supplementary one were judged identical**, and the Dirichlet mask kept whichever was written last. The one check that exists to prevent a field of a geometry nobody described had become a route to one.

  Now compared over **every** tap, with order significant (the conservative reading: two electrodes whose taps are the same set in a different order really do hold the same thing, so refusing them costs a spurious complaint rather than a silent wrong field). **Three tests, and all three were run with the fix reverted** — two fail with the bug restored, which is what makes them tests of the bug rather than tests that a file exists.

  Also swept: `CanDoWork` now asks `IsDriven` rather than the first tap's amplitude, and `einzel schema` was checked to carry `drives`, `taps` and `TapTermDocument` — AGT-7 says the format an agent reads cannot drift from the code, and a reflection-generated schema is only as good as the records it reflects over.

  The general lesson, in `docs/lessons.md`: **a convenience accessor that quietly becomes a summary keeps every caller compiling and changes what some of them mean.** After widening a scalar into a list, ask which readers of the scalar were asking a question it no longer answers.

- **The corpus has no 3-D example, and finding out why was worth more than the example.** One was written — a parallel-plate gap checked against `sqrt(2d²m/(qV))`, the same closed form the analytic accelerating-gap example uses. It was not shipped:

  | | cycles | factor |
  | --- | --- | --- |
  | **parallel plates, 2 slabs in a grounded box** | **49** | **0.652** |
  | the shipped segmented quadrupole, 12 rods | 12–13 | 0.08 |
  | a charged sphere, node-aligned coarse levels | 9 | 0.126 |

  **124 seconds** for the plates, against 11 for a whole segmented-quadrupole *run*, and against a gate that does the other twenty-six examples in forty-two. A factor of 0.65 means the V-cycle is barely doing anything.

  **The simplest 3-D geometry anybody would write is the worst case for the documented interior-electrode limitation**, and that is the wrong way round. A rod is thin, so coarsening loses it fast and the pinning fix restores its presence; **a slab is a large solid Dirichlet region**, so a coarse level that half-represents it is solving a different problem over most of the domain rather than a corner of it.

  It was also **3.2% off**, which is the geometry rather than the solver — a finite plate in a grounded box 2 mm behind it is not an infinite capacitor, and asserting V/d to 1% would be asserting that it is. Fixing that needs a *larger* domain, so more solve, not less.

  So the volume solver, its tricubic interpolant and its cut cells are exercised by `Einzel.Fields.Tests` and the segmented-quadrupole study, and **not by the release gate** — a stated gap rather than an oversight. Galerkin coarsening closes it, and would make the plates converge like everything else. In `docs/numerics.md`.

- **Poisson, not only Laplace - the field half of SC-1's approximate method.** Every solve here has been Laplace: a potential with no charge in it, fixed on conductors. Particle-in-cell needs grad2 phi = -rho/eps0. **The cycle already carried a right-hand side and had only ever been handed zeros** - the smoother subtracts it, the residual is defined against it, and the coarse levels get the restricted *residual*, which is what they need whatever the fine source is. One argument, no numerics.

  Checked by **manufactured solution**, the sharpest thing available: pick a potential, differentiate it analytically for the source that produces it, compare. Nothing on the exact side is discretized. With phi = sin(pi x) sin(pi y), Laplacian -2 pi^2 phi:

  | intervals | worst error | order | cycles | factor |
  | --- | --- | --- | --- | --- |
  | 32 | 8.0358e-4 | | 11 | 0.0632 |
  | 64 | 2.0082e-4 | **2.000** | 11 | 0.0659 |
  | 128 | 5.0201e-5 | **2.000** | 11 | 0.0702 |

  **The order is the load-bearing check**: a source entering the smoother and the residual inconsistently would still converge - to the wrong answer - and would show it as an order that is not two rather than as a failure. And a null source gives **exactly** the old Laplace answer in the same cycle count; not nearly, or every number published from a solved field has moved.

  Left for SC-1: cloud-in-cell deposit, the same weights on the gather (or momentum is not conserved), and the comparison against the direct pairwise sum - which exists, and is why it was built first.

- **Cloud-in-cell: the particle half of SC-1's approximate method.** The direct sum costs O(N^2); particle-in-cell costs one solve plus O(N), which is what makes 10^4 macroparticles affordable when 10^3 already takes hours. Charge is conserved **by construction** - the eight weights sum to exactly one whatever the position, so 8.010883e-14 C in is 8.010883e-14 C on the grid, and normalizing afterwards would pass the same test while hiding a weighting error rather than preventing one. Charge that leaves the grid is **counted**, not clamped or dropped: a packet off its own grid gives a field quietly too weak, which looks exactly like a packet more dilute than it is.

  **The same weights on the way out, and it is not a convenience.** A particle writes charge to a node with a weight and reads the field back with the same weight, so its own contribution cancels. Measured as a fraction of the field a neighbor one cell away feels, against a nearest-node gather sharing no weights:

  | offset in the cell | matched | mismatched |
  | --- | --- | --- |
  | 0.00 | 8.05e-5 | 0.521 |
  | 0.50 | 1.15e-4 | 0.495 |
  | 0.89 | 1.68e-4 | 0.485 |

  **Three and a half orders of magnitude**, and the mismatched column is what makes the matched one a property of the *symmetry* rather than of the grid being fine. Half the neighbor field felt by a particle from itself is a packet that expands for a reason nobody put in — and a tricubic gather, which is *more accurate* for a smooth field, would do exactly that. **ACC-3 is not violated**: it forbids trilinear interpolation on a *trajectory path*, and this is the interpolation of a self-consistent field whose accuracy the deposit already bounds. The applied field an ion flies through is still tricubic.

  It is **not exactly zero** and the test says so: the cancellation is exact on a uniform periodic grid with centered differences, and a grounded box breaks it slightly through its images. So the assertion is a ratio to the scale that would matter, not a claim of zero.

  A uniform ball of 20,000 macroparticles reproduces Qr/(4πε₀R³) and Q/(4πε₀r²) to 1–8% in 11 cycles at factor 0.110 — the residual being the grounded cube rather than the method, since the closed form is for a sphere alone in space.

  **Left for SC-1:** the integration — which grid a drifting packet deposits onto, when to re-solve, and the comparison against the direct sum on the same configuration. Every piece exists; nothing wires them to `PacketIntegrator` yet. In `docs/numerics.md`.

- **Particle-in-cell, wired to the packet integrator — and an argument of mine that was right about accuracy and wrong about cost.** Both methods are now `ISelfField` peers (positions in, accelerations accumulated out), which is what lets them be handed the same configuration and differenced. SC-1's "validated against" means nothing without that.

  **Three design questions, answered in the code.** The grid is *the packet's own, in the packet's frame* — a packet crossing a meter cannot have a grid over the instrument at any useful resolution — so every deposit and gather is relative to the centroid and **uniform translation is exact** (1e-11 across 250 mm) and free. Because translation is exact, the only thing that ages is *shape*, so the refresh criterion is a fractional change in RMS radius rather than a step count. And the boundary is a grounded box, which a packet in flight is not in; centering it is what keeps that cheap, since a centered distribution induces almost no field at its own center.

  **The finding.** The cloud-in-cell commit argued that ACC-3's ban on trilinear interpolation does not reach a self-consistent field whose accuracy the deposit already bounds, and that the deposit/gather symmetry buys more than the extra order would. **Right about accuracy, wrong about cost** — a trilinear force kinks at every cell face and an embedded Runge–Kutta estimator reads a kink as error:

  | nodes | steps, linear | steps, quadratic |
  | --- | --- | --- |
  | 16 | 274 | **45** |
  | 32 | 383 | **65** |
  | 64 | 656 | **95** |

  against the direct sum's 25. **The step count tracking the node count is what identifies the mechanism** — more nodes, more faces per unit path; a fixed overhead would not scale. A quadratic B-spline (27 nodes, not 8) is continuously differentiable, is used for deposit *and* gather so the self-force still cancels, and its weights still sum to exactly one for *any* offset — which is what lets the index be clamped at a face without losing charge.

  **Where it starts paying: about 850 macroparticles** — 0.16× at 250, 1.21× at 1000, 3.21× at 2000. Worth stating as a crossing rather than as asymptotics: below it the reference method is simply faster and reaching for the approximation buys nothing.

  **Against the reference**: 0.5% on a flown packet's widening over 2 µs (0.384 → 1.907 mm direct, 1.916 mm grid), about a percent through the body of a static ball. The outermost radial bin is the worst and has to be — it straddles the surface, where a smoothed deposit and a point-softened sum disagree about a discontinuity by construction.

  **A trade that showed itself**: keeping the box across refreshes needs headroom above the requested padding, and at 1.6× that cut rebuilds from 32 to 4 and cost the surface bin 0.94 → 0.83, because a bigger box at fixed nodes resolves the packet with fewer cells. 1.15× keeps the accuracy at 11 rebuilds.

  **A defect a code review found in exactly this, and the argument of mine that let it through.** The quadratic deposit clamps its three-node stencil onto the grid at a boundary, and leaving the *offset* unclamped with it makes the middle weight `0.75 − u²` **negative** — at the edge the weights are 1.125, −0.25, 0.125. They sum to one, so charge stayed exact and **every test passed at 673 green**; what was wrong is that a positive macroparticle deposited a negative density, and the gather shares those weights. The licensing argument is written down two paragraphs up — "the weights still sum to exactly one for *any* offset, which is what lets the index be clamped at a face without losing charge" — which is true and settles a different question. **Conservation is not positivity.** Clamping the offset too degrades the quadratic shape into the linear one exactly where the third node would leave the grid, which is the right thing for it to do. `NoDepositWeightIsEverNegative` sweeps the whole axis, because the middle is where this cannot happen.

  **Now declarable, and closing that gap broke the agreement claim above.** `"spaceCharge": "pic"` takes an optional `spaceChargeGrid` block (`nodes`, `padding`, `refreshTolerance`), refused against any other method rather than ignored. Two measurements came out of making the knobs sayable, and both matter more than the wiring.

  **A reference method has approximations in it too.** The direct sum softens at the mean macroparticle spacing; the grid smooths at the cell. So "they agree to a few percent" was comparing two different smoothing lengths that happened to be comparable — agreement there is a coincidence of magnitudes and disagreement would not have been evidence of a defect. The sum has a limit it can be taken to (softening/100, worth **3.5%**) and the grid has a scale it can be set to, so the comparison can be made properly: at a cell of **0.92 mean spacings the two agree to 0.08%**.

  **And accuracy has an optimum rather than a floor** — the opposite of every other resolution knob in this engine:

  | cells per mean spacing | vs the sum's point limit |
  | --- | --- |
  | 3.68 | **−15.1%** |
  | 1.84 | −4.2% |
  | 0.92 | **+0.08%** |
  | 0.46 | **+4.4%** |

  Refining past the match makes it *worse*, and refining is exactly what someone does when they want a better answer. **Confirmed as a sampling artifact rather than a resolution one** by holding the cell fixed at 128 nodes and raising the macroparticle count: 4.42% → 1.55% → 0.93% as macroparticles per cell go 0.012 → 0.049 → 0.195. Below about one macroparticle per cell the deposit stops representing a density and starts representing lumps. `spacecharge.grid-resolution` reports the ratio on **every** run whether or not it crosses a threshold (REG-2's rule on a new quantity), as a validity violation outside 0.7–2.0, and names the node count that would match — computable with no run at all, since the cell and the spacing both scale with the packet radius and it cancels to `2·padding·∛N/nodes`.

  **The estimate was blind to a term that now varies 500-fold.** 200 macroparticles take **0.99 s at 16 nodes and 124 s at 128**; the cost model had one linear-in-trajectories term because nodes were not declarable when it was written. Two terms now — linear in the cloud for the gather, cubic in the node count for the solve — pinned by the measured crossing and a measured 43/57 split, tracking the measured 54× ratio to within 10%.

  **The refresh criterion is a controlled approximation, measured**: +12.68 / +6.16 / +1.01 / −0.54 % as the tolerance tightens 0.30 → 0.15 → 0.05 → 0.02. The sign at the coarse end was *predicted* — a field held across a refresh is the field of a denser packet, so it always pushes too hard — and the crossing to negative at 0.02 is staleness falling below the smoothing difference above, not the prediction failing.

  **A trap that caught me again**: `Grid3D.OverBox` rounds each axis up to a power of two, so 24 and 32 are the same mesh. A first node-count table ran 16/24/32/48/64 and produced two pairs of identical numbers, which reads as insensitivity to resolution over a fourfold range. Already written down for the 3-D solver. Details in `docs/numerics.md`.

- **A driven diffusive run is affordable, and the trade has to be stated both ways.** `"densityStep": { "scheme": "implicit", "gain": 64 }` — backward Euler on the same Scharfetter-Gummel coefficients, solved by red-black Gauss-Seidel. On the shipped funnel at 2 mbar, where the ponderomotive well's gradient at a ring edge sets a 195 ps Courant limit against a 747 ns diffusion limit:

  | gain | steps | sweeps/step | speedup | error |
  | --- | --- | --- | --- | --- |
  | 4 | 6,404 | 3.0 | 1.4x | 0.008% |
  | 16 | 1,601 | 3.0 | 4.7x | 0.028% |
  | 64 | 401 | 3.0 | **10.8x** | **0.108%** |
  | 256 | 101 | 4.0 | 17.7x | 0.427% |
  | 1024 | 26 | 4.9 | 21.4x | 1.673% |

  So 843,000 steps over 900 µs become about 13,000, and a run that took hours takes minutes. **The error is exactly linear in the step**, which is textbook first-order backward Euler and is itself a check that the path is right rather than merely stable.

  **And it does not accumulate over a longer flight — it falls, while the speedup grows.** The same comparison over 50 µs rather than 5 gives **21.1× at gain 64 for 0.057%** (against 10.8% for 0.108%), and **120× at gain 1024 for 0.894%** (against 21.4× for 1.673%). The error is concentrated in the initial transient where the density changes fastest; the explicit cost is linear in the window while the implicit sweeps-per-step stays at three. So the short-window figures are the pessimistic ones.

  **The explicit step was set by a region where nothing is happening** — the well is steepest at an electrode edge, which is exactly where the density is almost zero.

  **The load-bearing property is not the stability, it is that positivity survives a partial solve.** The update is `n' = (n + dt Σ b n'_neighbor) / (1 + dt Σ a)` and every term in it is non-negative, so each sweep is a non-negative combination of non-negative numbers and the iterate is a valid density however far from converged. A scheme that went negative on the way would be unusable however stable it was.

  **And it is not a general speed-up**, which is the half easiest to leave out. The Gauss-Seidel iteration's difficulty is set by the *diffusive* part of the operator, so a step long by Courant's standard and still short by diffusion's costs three sweeps — while a plain drift tube already near its diffusion limit climbs from 11 sweeps a step at gain 1 to **88.7 at gain 16** and comes out slower than stepping explicitly. `diffusion.implicit-not-paying` says so on the run.

  **What says it is correct rather than merely stable is the Boltzmann equilibrium.** Scharfetter-Gummel is built so its zero-flux state is exactly `B(−P)/B(P) = exp(P)`; that is a property of the *space* discretization, so backward Euler must hold it at any step. It holds to **8.9e-16 in log density over three decades at a gain of 1000, in two steps and two sweeps** — one sweep per step, because the previous density *is* the answer and Gauss-Seidel recognizes it immediately. **Verified by breaking the solve** the way a real mistake would (gathering a neighbor with this cell's outward coefficient): every stability and non-negativity test still passed, and the equilibrium moved by factors of 6 to 18. **A stability test cannot see a wrong operator and neither can a positivity test.**

  **The flux is assembled once now**, which the explicit path wanted anyway — it was recomputing two exponentials per face per step, about a million times over on a driven funnel. **Bit-identical**, asserted rather than assumed over four configurations spanning Cartesian and cylindrical meshes, still and moving gas, interior absorbers and every edge kind: density, collected count and every named loss to the last bit. That needed keeping the *factored* form — `scale`, `B(−P)` and `B(P)` stored separately rather than the two products — because `(w·s·b)·n` and `w·(s·(b·n))` differ in the last bit. The ledger reads the same expression for the same reason; a first version used `Out × density` and came back 1–3 ulps out.

  **Two measurement mistakes worth keeping.** A convergence study whose window let the packet be collected compares two nearly empty fields — the relative difference came out at 39–71% and scaled with nothing, which reads as a broken scheme. And the reference in such a study **carries its own error**: at gain g the two runs are (g−1) base steps apart, not g, so what must be constant is error/(g−1), and dividing by g makes a correct first-order scheme look wrong.

  **Not done:** nothing chooses the gain. Both limits are computable before the run, but what gain is acceptable is an accuracy question and nothing here measures the accuracy of a step it has not taken. Richardson extrapolation over a doubled step would, at three solves a step instead of one. Details in `docs/pressure.md`.

- **The live session, and MCP-1 met — but the work was not the protocol.** `journal`, `undo` and `attribution` existed only in the `Einzel.Commands` assembly **description string**, the same "named in a csproj and nowhere else" state `ITransportMode` was in before its seam was built. §15 says why that is the whole job: the server's "distinct value is shared live state ... everything else it could do, the CLI does at least as well and with less machinery." A journal only one party can write to is a file, and a file needs no server.

  **Attribution comes from the `initialize` handshake, not from a tool parameter.** An `author` argument would make the attribution something the *mutating party fills in*, which is a signature rather than an attribution — an agent could sign a change as the person it is working with, by mistake or because a model decided that read better. The client declares itself once, before any tool exists to call. **The test is in two halves and the second is what makes the first a property rather than a default**: the name that comes back is `agent:surveyor/3.1`, *and* `model_edit`'s schema has exactly `description` and `content`, so there is no argument through which another could have been offered. A tool that took an author and ignored it would pass the first half alone.

  **Shared and linear are two claims.** Shared means one stack rather than one per party, which is the point rather than a hazard: two private stacks over one document would let each party reverse changes the other had already built on, and the document would reach a state neither of them authored. Linear falls out of the walk back being over ordinary edits only. And **undo appends rather than pops**, because a popping stack loses the fact that somebody undid something, and who — which is exactly what MCP-1 asks to be recorded. Walking back twice appends twice.

  **The whole document before and after, not a patch**, so undo needs no inverse operation per command — a command that knew how to reverse itself would be a second implementation of what it does, and the two would part company at the first command somebody forgot to teach. **In memory**, because PRJ-4's argument says the durable record of a design is the document and its git history, not a sidecar.

  All three claims checked by **mutation** rather than by assertion count: private per-author stacks fail three of six journal tests, a popping undo fails a *different* two, and moving attribution into a tool parameter fails three of five protocol tests.

  **The tool surface is deliberately not a second CLI**, and the server says so in its own instructions — the failure to guard against is an agent looking for `run` and `sweep`, not finding them, and concluding the platform cannot do those things. `model_read | model_edit | model_undo | session_journal | model_validate | model_preview`. Preview is here because AGT-5 built it for exactly this; a full run is not, because it belongs where there is a progress surface and a viewport, and `einzel run` is one process launch away meanwhile.

  **Every result is `CommandJson.Write` of the same outcome record the CLI serializes for `--json`, asserted byte for byte.** That makes AGT-2 literal instead of claimed, and carries GRD-2 for free: a warning reaches an MCP client by being on the record rather than by anyone remembering to copy it across — which is the seam this project has already dropped evidence at three times. A refusal comes back as a tool *result* carrying AGT-3's code, path, constraint and suggestion, not as a transport fault, because a refusal is an answer about the model rather than a failure of the call.

  **`einzel-mcp` is its own executable, not a verb on `einzel`.** Figure 3 puts the three surfaces side by side as peers and figure 6 is emphatic that the project-folder loop has "no protocol, no session, no network"; a `serve` verb inside `einzel` would put a server in the binary whose distinguishing property is that it is not one. Nothing but protocol reaches stdout, which turns CLI-2's convention into a hard requirement.

  **The first non-test dependency the project has taken**, and §20's table asks for the license to be verified rather than assumed: `ModelContextProtocol.Core` 2.2.0 declares Apache-2.0 as an SPDX expression in its own nuspec, and its whole transitive closure is ten `Microsoft.Extensions.*` packages, all MIT. `.Core` rather than the full package, which leaves behind a hosting integration this does not use.

  **A harness that lied in the worst direction.** Driving the server by hand — a file of JSON-RPC piped in — produced *nothing at all* on stdout, which reads unambiguously as a server that does not work. With a logger attached the SDK showed both requests handled and both responses sent: a file on stdin hits EOF immediately, the transport tears down, and the outbound writes are dropped. A real client holds stdin open and never sees it. **When a harness and the thing under test disagree, establish which one is the artifact before changing either** — the trap being that the simpler thing looks like the trustworthy one, when simpler here meant missing the one property the server depends on.

  **And GRD-9 was not delivered by building MCP-1, which is the same requirement stated twice.** The journal knew only about mutations made *through it*, so a person editing the model in their own editor had their change overwritten by the agent's next whole-document edit with nothing saying so — the requirement's own words, failed, in code that was an hour old. **The sharper consequence is what an unrecorded change does to undo**: it breaks the chain, so walking back lands on a document predating the person's edit and discards it *as a side effect of reversing something else*. `Reconcile` records an outside change as an entry attributed to `outside` — not to the person, because another tool, another session and a git checkout look identical from inside — refuses an edit written against the document as it was, and makes the refusal recoverable by having `model_read` take the change up. A no-op `Reconcile` fails three of nine journal tests.

  **Not built:** streamable HTTP hosted in process by the shell, which §15 makes the primary transport and which needs the shell. The tools sit above the transport, so that is a wrapper rather than a rewrite. Details in `docs/live-session.md`.

- **A packet can cross between the two transport descriptions (SEQ-1's conversion).** §9 says an instrument is a timed state machine of "ordered phases with durations, excitation overrides, **transport mode**, and transition conditions", and SEQ-1 adds that a phase boundary may change it. That is ordinary instrument behavior rather than an exotic case — ions are collected and thermalized in a gas-filled trap, where the description is a density, then extracted into vacuum and flown, where it is trajectories. The two modes have been peers since REG-1's seam was built and could not hand anything to each other.

  **The third clause of SEQ-1 is the substance: "named as a source of uncertainty".** These are not two encodings of one state. **Trajectories to a density loses the velocities entirely** — a density field is a scalar per cell and there is nowhere for a distribution to live, which is not an implementation limit but what the diffusive description *is*: drift-diffusion holds precisely because the velocities have relaxed to the local equilibrium. **A density to trajectories has to invent them**, drawn Maxwellian at the gas temperature plus the local drift — the assumption the diffusive description already made, exactly right while the ions are in the gas that thermalized them and wrong the moment anything happens faster than the momentum-transfer time. `transport.velocity-assumed` is a **non-suppressible violation** for that reason: a caller who reads a flight time computed from invented velocities and does not know they were invented has been misled by the platform.

  | | |
  | --- | --- |
  | Deposited population against declared | **exact** (1e-12) |
  | Equipartition of drawn velocities, 300 K and 1200 K | **1.0021** each |
  | Drift added, against μE | 18.472423 against **18.472423** m/s |
  | A Gaussian cloud's centroid, 20,000 ions | 10.0197 mm against 10.0000 |
  | A 4000 m/s beam after a round trip | 0.2 m/s |

  Two temperatures because one alone is consistent with a thermal draw *and* with a constant that happens to match; the drift is a difference between two runs at one seed, so the thermal part cancels.

  **The discriminating check is cylindrical, and it is the one a plausible implementation fails.** A cell is a ring whose volume grows with radius, so a uniform density holds far more ions at the wall than on the axis — drawing cells by their density *value* over-samples the axis and produces a packet that looks entirely reasonable. The closed form separates them: p(r) ∝ r gives mean radius **2R/3 = 13.3333 mm, measured 13.5177**, against **R/2 = 10.0** for the wrong weighting. Run the wrong way it gives 10.0245, and **only that one test of the ten fails**.

  Population is conserved **by construction** — the four bilinear weights sum to one whatever the position — rather than by a normalizing pass, which would pass the same test while hiding a weighting error rather than preventing one. An ion outside the grid is **counted, not clamped**, because clamping piles the escaped population onto the boundary and makes a leaky instrument look confining. And the azimuth of a cylindrical sample is drawn uniformly, which is information the conversion *creates*: a round trip is not the identity even in distribution for a packet that was never axisymmetric.

  **Not built: a stage cannot yet name a transport mode — and scoping that found the reason, which is a defect.** A stage is declared on a *solve element* while the transport mode is a property of the *run*, so a per-element stage cannot carry one: two elements would name different modes for the same instant, and there is no superposition of transport modes the way there is of fields. Worse, the existing arrangement is already wrong. `CompileStages` re-resolves the **whole model parameter surface** with the stage's overrides and then re-expands **only its own element** — so two electrodes in different elements, written as the *same expression* over the same parameter, came out at **900 V and 300 V** during a stage, on a model that validated cleanly with no diagnostic anywhere. The stage design's own rationale is the claim that fails: setting a parameter "moves everything that depends on it at once". It moves everything in one element.

  **Refused first, then fixed.** The refusal — a sequenced model may have one field element — was the honest state while the two readings were open; the right one is the documented one. **The timeline is the instrument's**, so `Timeline` resolves the phases *once for the model*, before any element is compiled, and hands the same parameter surfaces to all of them. **Every element follows it, and how depends on what it is** — a solved geometry re-weights channels it has already solved; an analytic one is compiled once per phase and switched by `SequencedField`. An element no phase moves stays static, which is a distinction rather than an optimization: wrapping it would hand the integrator switch instants to land on for a field identical on both sides of them.

  **A code review found the first version of this fix reached only half the elements**, which is the more useful half of the story. The analytic branches compile from the base surface and a `CompiledField` for those kinds had nowhere to put a phase — so a sequence setting a parameter used by a `halfSpaceUniform` cap potential had the solved elements follow and the analytic one frozen, validating cleanly; a model whose *only* elements are analytic compiled a timeline nothing consumed, making the sequence a silent no-op. **The comment that hid it is the part to keep**: `Restage` was a closure "because only the solve branch needs it, and threading the declared parameters through every field kind would put the sequencer in the signature of things that have nothing to do with it" — an argument that reads as sound and is exactly backwards. A rationale written for one version of the code kept the next from noticing what it had missed. Schema **0.6** adds a model-level `sequence`, which is the spelling that says what it means; `stages` on a solve stays the older one for the single-element case. Verified by mutation: restoring the per-element behavior fails that test and nothing else.

  It also fixed something the per-element version got wrong quietly — a malformed stage was reported **once per field element**, turning one typo into a wall of identical complaints. Two refusals remain, both about a document saying two things at once: two elements each declaring stages is two timelines over one instrument, and declaring both `sequence` and `stages` is refused rather than merged, the same argument that refuses a geometry declaring both `drive` and `drives`. **A phase now names a transport mode, and a run crosses the boundary (SEQ-1).** Schema 0.6 puts `mode` on a phase, absent meaning the model's — the same rule its parameter overrides follow, so a model with no sequence and one whose every phase runs in the declared mode are the same run. `SequencedRun` walks the phases, each an ordinary run of its own mode over its own duration, converting where the mode changes. On the test instrument — launch, thermalize, extract — the packet advances **1.37 mm in a microsecond while flying and does not move at all over twenty times longer as a density**, because the diffusive drift is μE and E is zero there. That is the conversion made visible rather than a defect: drift-diffusion holds precisely because the velocity distribution has relaxed, so the momentum genuinely is discarded. Position, the one thing both descriptions carry, survives to the fourth decimal.

  A trajectory leg starting part-way along the timeline is flown against a new **`TimeShiftedField`**, because the integrator always starts at t = 0 and a leg beginning at 21 µs has to be handed an instrument shifted by 21 µs rather than a start time it has nowhere to put. Wrapped rather than adding one to `IntegrationSettings` — the precedent `AxisymmetricField` and `PonderomotiveField` set, and for the reason this file already gives: that core carries every validated number here, and refactoring it to add a case beside it is how those get quietly lost.

  **A sixth occurrence of the check that keeps learning new configurations.** The diffusive requirements — a gas, a mobility, a density grid — were gated on the model's own `transport.mode`, so a trajectory model with a diffusive phase skipped all of them, validated cleanly, and would have failed at run time asking for the gas it never declared. Fixed by asking the right question rather than adding a case: `Modes` returns every mode the run uses, and the requirements attach to that.

  **The first phase may be the trap** — the ordering the requirement was written about, since ions are collected and thermalized in a gas and only then extracted. Seeded through `DiffusionRun.Seed`, the same function a wholly diffusive `einzel run` uses, rather than a second implementation.

  **Reusing that path corrected two numbers a duplicate had got wrong.** A first version built its grid with `new Grid2D(...)` where `GridFor` uses `Grid2D.OverBox`, which rounds intervals up to a power of two — so one model got **two different grids** depending on which path ran it. And its mobility helper ignored `Derived`, so a mobility the document derived from a cross section came back as the stored value rather than the re-derived one. A third gap closed with them: the diffusive leg passed **no absorbers**, so electrodes did not absorb during a diffusive phase — the defect that once made every diffusive transmission an upper bound with nothing saying so, reintroduced locally. The rule: **four helpers already existed, and writing them again got two of them wrong.**

  **And `einzel run` reaches it.** The fork tests `ChangesTransportMode` before the model's own mode, since a model may declare `diffusion` and still have a sequence that leaves it. The terminal gets a per-phase table — with a **dash** where a diffusive phase has no trajectories, which is a different statement from having none left, and `packet center` rather than `final x`, because there is no single ion. `--json` carries a `sequence` block, and the manifest records **`diffusion -> trajectory`**, because one mode would make a manifest claim to determine a run it does not describe.

  **Two defects this project had already fixed once were met again, and they are the same mistake.** A successful sequenced run exited `ConvergenceFailure`, because the exit logic reads `Outcome is "StopConditionMet" or "DensityEvolved"` — a list that had to learn `DensityEvolved` after a working diffusive run reported itself as a failure. And the printer showed `flight time NaN +/- NaN`, because the fix that made those lines *absent* for a density was gated on `run.Diffusion is null`. **Both were written as a list of the modes known at the time rather than as the question being asked**: "did this run finish what it was asked to do" and "is there a flight time to print" are properties of the result, while "which mode was it" is a proxy that stops being equivalent the moment a third mode exists. Also mine: the test asserted the warnings on stdout and passed my manual check only because I had run with `2>&1` — merging the streams destroys the distinction CLI-2 is about. All in `docs/lessons.md`.

  **And a driven geometry inside a diffusive phase gets the cycle average.** A driven structure has no static field to step a density through, and the time-free interface answers with the RF at the phase's first instant — a field that exists for no length of time. The sequenced path now uses the same `Effective` wrapper the wholly diffusive path does, shared rather than written twice. **The fifth occurrence of that defect, and the first I introduced**: before it, `einzel solve` reporting the DC of a driven geometry, the diffusive mode stepping through a snapshot, `SuperposedField` becoming one when a driven member was summed in, and the renderer drawing one instant on every frame.

  Measured on a four-rod quadrupole at 2 mbar, packet released 1.5 mm off axis: **0.2341 mm after 60 µs at 400 V, against 1.5000 mm with the drive off.** **The geometry had to be four rods, and the first version of the test taught that** — two plates give a nearly *uniform* field, the ponderomotive force goes as ∇E², so there was no well, the packet moved 0.1% either way, and the test passed on a threshold of "less than where it began". **A confinement test on a geometry that cannot confine measures nothing.** Nothing outstanding for SEQ-1.

  **Corpus 31 → 32, and the new one is the sharpest sequenced check there is.** `sequenced-uniform` holds an ion at rest in nothing and then pushes it with a uniform field a phase switches on: predicted `hold + sqrt(2 d m / (q E))` = 5.219358580 µs, measured **5.2193585800816775, 1.6e-11 relative** — five orders inside tolerance, because an analytic field has no geometry error to absorb where the plate version carries 1.0e-7 of fringe. The corpus's only model in the **model-level `sequence`** spelling and the only one whose timeline moves an **analytic** element. **Its teeth were measured rather than predicted**: with the analytic-phase fix reverted it is refused at validation before the ion is launched, and that one refusal guards both defects at once.

  Also added, and overdue by five schema bumps: a test that **every version `SupportedVersions` claims to read actually reads**. §14 has asked for one since 0.2 and none existed, so "every earlier document still reads" has been an assertion in a list rather than a measurement. It ships with a control — an unknown version is refused — because a reader that accepted anything would pass the first half without reading a single version right. It also caught a slip in itself on the first run: the guard asserting the edit had happened fired on the identity case, where replacing 0.3 with 0.3 changes nothing. Details in `docs/model-format.md`, `docs/pressure.md` and `docs/lessons.md`.

- **The shell opens on a model, with three of §16's eleven views.** `einzel-shell models/reflectron.json` gives a parameter tree with live validation and units on every field, the shared `SessionJournal` with agent and human attribution, and a **3-D viewport drawing the instrument, the field and the ions** on Helix Toolkit / DirectX 11. Every action is recorded as the `einzel` command that would reproduce it (Amendment 25).

  **Every conductor is the zero level set of its own signed distance**, which is `Contours`' argument one dimension up: one routine draws every conductor there is, and a shape added to the model format needs no change here (invariant 2). Drawing from the declared primitives would be shorter today and would need a new case for the fourth shape. **What differs between symmetries is not the shape but what the solve claims about the third dimension** — a cross-section says the geometry repeats along z so the conductor is an **uncapped prism** (capping it would draw an end the model does not have, and the drawn depth is named as a drawing convention per GRD-12); an axisymmetric half-plane says it repeats all the way round, so a rectangle there is a **tube in space**; a volume claims nothing and needs a genuine extraction.

  **Surface nets rather than marching cubes**, checked against closed forms the code had no part in: a sphere's volume **0.99038 / 0.99760 / 0.99940** at 24/48/96 cells (improving under refinement, which is the half that says it is discretization), every one of 11,970 edges shared by exactly two triangles, the worst normal against the true outward radius **1.000000**, and a revolved tube against Pappus at **0.99990**. **Orientation comes from the field, not the winding**: each normal is the gradient of the same signed distance that defined the surface, and triangles are flipped to agree — which is needed because `Contours` emits deliberately undirected segments, and a sign error there gives a shape lit from inside that looks like a hole.

  **Two color scales, and the potential one is centered on ground.** Energy is sequential and gets viridis; a potential is signed and gets a diverging ramp **symmetric about zero**, because stretching a ramp across the observed range puts the neutral color at the arithmetic middle — 250 V for a lens holding 0 and 500 — and a grounded tube would be painted the same blue as a genuinely negative one. Ground is the value a reader looks for first. **An electrode is colored by the peak its drive reaches**, not the DC it sits at: the sixth appearance of that mistake, guarded by a test this time.

  **RND-8 withholds the paths and not the instrument.** A funnel drawn with no rings and no field is a picture of nothing at all, and the requirement was never about that.

  **The geometry found a defect in the core.** Sampled over the whole solve domain at 48 cells a **1 mm plate is thinner than a cell**, so the three-dimensional example produced no conductors at all, silently. Fixed by extracting over the electrode's own bounding box — which needed `CompiledElectrode3D.Bounds` beside `Center` and `CharacteristicSize`, because a caller switching on the shape is exactly what invariant 2 forbids and would need a new case in every caller when a fourth shape arrives.

  **The view is adjustable and now says so**: Side / Top / Front / Iso / Fit, the view cube, and layer toggles for electrodes, field, paths and transparency. Rotate, pan and zoom always worked and nothing said so. **Named views matter more than the gestures for an instrument** — ion optics is read as an axial section and two transverse ones, and getting to one by dragging is approximate where a button is exact.

  **Twice a view could not be built until a command existed, and both times the command layer gained the capability rather than the window keeping it.** The model tree needed `einzel outline` — a window that parsed the document to build a tree would grow its own idea of what a model is, and the two would come to disagree. The viewport needed `ViewportCommand` — one that integrated its own trajectories would be a second transport implementation. That is Amendment 25 running in the direction it was not designed for, and it is the strongest evidence yet that AGT-2 is real: **an agent is better off because a window was built.**

  **The color scale is the viewport's own finding.** §16 asks for bundles colored by energy, and a scale taken per path gives every ion the same colors whatever its energy — two ions a kilovolt apart look identical and the picture says they were the same. `ViewportOutcome` reports the range over the whole bundle, once. Same failure as the animation's contour levels in the other axis, where anchoring per frame made a film of a spreading packet show a packet doing nothing. **The discriminating test is not "wider than the widest single path"** — that margin is 1.5e-5 on a packet launched from rest — but that **no single path owns both ends of the scale**, which any per-path anchoring fails whatever the magnitudes are. A degenerate range gives a half, not a division: a monoenergetic beam in a field-free drift is the simplest model anyone writes, and dividing by a zero width paints the bundle NaN.

  **Viridis, and the reason is not taste.** A rainbow ramp has non-monotone lightness, so it invents boundaries where the data is smooth and collapses under the commonest color vision deficiencies. The test asserts monotone Rec. 709 luminance over 65 samples, which is what stops it being "improved" into a rainbow later.

  **RND-8 is on the face of the window**, asked of `ITransportMode.ProducesTrajectories` rather than of the pressure — a viewport deciding from the pressure would re-derive a decision the mode owns. A diffusive model draws nothing and *says what it has instead*, because an empty viewport and one whose ions were all lost look identical and only one is a statement about the physics. The warnings say it first when they say it at all; a second paraphrase above the engine's own words reads as two separate problems.

  **Two open bets settled by measurement.** The whole solution **builds on Linux, XAML markup compilation included** — `EnableWindowsTargeting` is enough — and `Einzel.Wpf.Tests`, the one Windows-only test project, is walked past by a solution-wide `dotnet test` there. **848 tests on Windows, 843 on Linux, both green.**

  **Two things the window cost.** **WPF cannot run in globalization-invariant mode** — its font cache constructs `new CultureInfo("en")` while measuring the first line of text — so the shell reverses the solution-wide setting. What that setting protected is unaffected: locale-independence here comes from passing `CultureInfo.InvariantCulture` explicitly at every formatting and parsing site, and the flag was the belt to those braces. And **Helix Toolkit's DirectX backend is SharpDX, archived since December 2020** — taken knowingly, because §17 confines this path to screen tuning and the publication figure comes from `Einzel.Render`, which is vector, headless and owes it nothing. 3.1.2 rather than the 2.x line contemporaneous with r06, which is .NET Framework-only and restores on net10 only through the NU1701 shim. MIT throughout the transitive closure. Recorded as SPEC.md Amendment 26.

  **Five things that were wrong first, four of them the camera and one the light.** Helix defaults to a **perspective** camera, and an ion-optics drawing is read for where things are along the axis — the one thing perspective distorts. `ZoomExtents` **fired before layout**, so a reflectron's 1.3 m flight ran off the edge: the control had a model but had not been measured. The **opening view was silently discarded**, because it was set in the constructor and framing a scene with nothing in it leaves the camera wherever that left it — every model opened in the side view whatever was asked for; it is now set once, after the first draw that has something in it, **and never again**, because a redraw follows a parameter edit and yanking the camera back would take the view away from the person watching the thing they just changed. And **the first named view after startup came out as the top view whichever button was pressed**, because `SetView` wrote look, position and up into the live camera one property at a time and each raises its own change notification, so the control saw a momentarily inconsistent basis and re-derived one of them; a whole camera assigned at once fixes it. Found by clicking the buttons through UI Automation and reading the axis indicator in the screenshot, which is the only way that class of defect shows up at all.

  **And the scene had no light**, so every Phong surface rendered at its ambient term alone — the electrodes were extracted correctly, drawn correctly, and could not be seen. Worth keeping because it is the failure mode where the data is right and the picture is empty, and the instinct is to go looking at the data.

  **Three more views, and each needed the command layer to gain something first.**

  **Results by §12's accuracy class**, whose taxonomy was recorded nowhere in the code - `FigureOfMeritInfo` carried a name, a unit, a description and which way is better, and not which of Class T, S or B a figure belongs to. Six T, four S, three B, and **two deliberately in none**: `flightTime` is the raw arrival quantity the Class T figures are computed *from*, and `energyDrift` says in its own description that it is a diagnostic. §12 lists neither, and assigning them a class to tidy the grouping would weaken what it says about the twelve that do belong.

  **And that view found a hole in GRD-1 — 1 of 14 figures carried an envelope.** GRD-1 says the API offers no way to obtain a scalar alone; `FiguresOfMerit.Evaluator` is a deliberate, argued exception for ranking; and the consequence nobody had written down is that most figures existed *only* in the excepted form. There was no way to ask this build for a turn-around time with an uncertainty on it. **`Bootstrap` closes it to 5 of 14** by resampling the ion cloud - one mechanism for a width, a mean and a ratio alike, assuming nothing about the distribution, which matters because an arrival-time peak is measurably skew. Validated against **two** closed forms the code had no part in: the mean's sigma/sqrt(N) at 0.987/1.022/0.996 and the median's sqrt(pi/2)sigma/sqrt(N) at 0.975/1.041/0.940. SPEC.md Amendment 28.

  **Two limitations came with it, both recorded.** The bootstrap is **inconsistent for extreme-order statistics** - the error on a range went 0.181/0.313/0.225 across a sixteenfold sample increase - which matters because "the widest entry radius that still arrives" is one, and this project already replaced such a measurement after it gave 0.65 mm on one radius grid and 0.20 mm on another. And it **must not be applied to the deterministic energy sweep**: without a declared cloud the acceptance is scanned evenly and seed-free, a designed scan rather than a draw, and resampling it would report the scan's own spacing as an uncertainty - the confusion `DefaultEnergySpread`'s remarks were written to prevent.

  **The regime inspector**, and the word that matters is *along*. REG-2's numbers are already computed on every run - at the **worst** point anywhere in the gas, which is right for a warning and useless for deciding what to change. `MeasureAt` reports one point, so "outside validity" becomes "outside validity between 12 and 31 millimeters". The two share a private core and are **bit-identical wherever the gas is uniform**, because a uniform gas makes them the same question; on a hundredfold density ramp they must differ, and do - **Kn 4.17 at the thin end against 0.042 at the thick**, free-molecular at one end and a continuum at the other in the same instrument, with E/N from 40000 down to 400 Td.

  **Three defects in my own first version of it, two of them repeats.** The path was flown in a **vacuum** - no collision sampler - and the gas numbers reported along it, the same silent substitution `RunCommand`'s own comment warns against; caught because `gas-flow-carry` came back with 2 samples instead of 128, since with no field the analytic drift crosses the whole meter in one step. A **diffusive** model was flown too, until RND-8 was asked of the mode rather than the pressure. And the excursion test used the funnel, which declares no gas, so it returned early and asserted nothing.

  **The sequence editor**: the declared timeline, with what each phase *moves* rather than what it holds - a sequenced instrument repeats most of its state, so a table repeating every setting buries the rows that change. Bars proportional to duration, because a 2 us hold beside a 100 us flight is the shape of a pulsed extraction. Two things a reader would otherwise assume wrongly are stated: the last phase **holds** after the sequence ends, and a phase changing the transport mode is SEQ-1's conversion boundary.

  **`Einzel.Analysis` had no test project** - the only source assembly without one, its tests living wherever the device that exercised them happened to be. It has one now.

  Details in `docs/shell.md`.

  **Invariant 1 is checked from the Linux-running test project**, which is the whole point — an invariant only ever checked on a developer's Windows box is one that has already been broken by the time anyone notices. The scan is over the assemblies actually present beside the tests rather than a hardcoded list, with a `MustBePresent` guard so a scan that found nothing cannot pass: that vacuous truth has caught this project four times already.

  **UI-1 needed two different checks, and the difference cost a mutation.** `GetReferencedAssemblies` reports what the **compiler emitted** — what the code *uses* — so declaring a `ProjectReference` to the whole transport engine left no trace in the metadata and the test passed. UI-1 is about what the shell may reach **for**, not what it has reached for so far, so the project file is checked too. Only the declared-reference check catches that mutation, and the emitted one still earns its place: a transitive reference through a third assembly appears in no csproj.

  **A trap in verifying it**: nothing references the shell, so `dotnet test` never rebuilds it and a local mutation check runs against a stale binary. The first mutation "passed" for exactly that reason and was nearly believed. On CI the full build precedes the tests, so it is sound there.

  **`EnableWindowsTargeting` is an unsettled bet.** It lets the shell restore and compile on Linux so CI can keep building the whole solution on both runners; whether WPF *XAML* compilation works there is unverifiable on a Windows machine. If it fails on first push the answer is a solution filter excluding the shell on Linux — invariant 1's real content is unaffected either way, since the boundary test does not need the shell to exist.

- **The model tree and the journal view, and the guard they reversed.** §16's first two views, and the first thing they needed was a command that did not exist. **UI-1 forbids the shell from having file format knowledge**, so the window cannot parse a model to build a tree — a window that did would grow its own idea of what a model is, and the two would come to disagree. `einzel outline` answers instead: value, unit, bounds, description, what each parameter resolves to in SI, and whether it is editable. All of it was already declared, which is the pleasing part — **LIB-1 gave parameters units and bounds so a *study* could perturb them**, and those turn out to be exactly what a person editing one needs to see. A verb rather than a shell method, because AGT-2 forbids anything existing only in the shell and an agent wanting a model's knobs without parsing the document needs the same service.

  **Then §16 contradicted a guard I had committed.** `SessionJournal` refused any edit that did not validate — my own choice, argued as "an unrunnable model is not one party's problem when another party is working from the same file". **Live validation makes that untenable**: a person typing 500 into a parameter bounded at 50 must see the tree standing with the complaint against it, not be prevented from typing. And refusing every invalid document forbids any edit *sequence* that passes through one — widening a bound and then setting a value beyond the old bound works in one order and is refused in the other, for no reason a person could infer.

  The platform's own rule settles it, already written down four times over: **taint, never block**. `Check` now refuses only what does not *parse* — there is nothing there to be wrong, and no edit through the journal could have produced it — and validity is reported through `SessionJournal.Validate()` rather than enforced. **The shape that generalizes**: a guard invented while building one feature, justified by a real argument, that is stricter than any requirement. It costs nothing until a later requirement needs the state it forbade. Guards written from first principles rather than from a requirement are worth re-reading when a new requirement arrives — the argument is usually still true and still outweighed.

  Also caught: an outline test of mine passed for the wrong reason. It set `inscribedRadius` to 5.0, the template's existing value, so "the document changed" held only because the JSON round-trip reformats. Now 7.0, with an added assertion that everything **derived** from it moved too — which is the actual reason a parameter surface exists rather than a list of electrode settings.

- **`idealQuadrupoleRf` — the only analytic driven field, and the format gap that blocked a corpus example.** Every driven field the format offered was *solved*, so a closed form written from the ideal quadrupole had nothing exact to be checked against: a solved rod geometry departs from the ideal by a few percent, and asserting the ideal formula against it would state a modeling difference as arithmetic. The class had existed in `Einzel.Fields` since the Mathieu work and had simply never been reachable from a document. A zero *frequency* is refused (a static field wearing a drive's clothes, which would run quietly and give a quadrupole with no RF); a zero *amplitude* is allowed and is how a document says the generator is off.

  It unblocked the driven diffusive pair. `rf-quadrupole-confined` and `rf-quadrupole-unconfined` differ in one number and each matches a **different** closed form: 200 V gives 0.13745984 mm against `sqrt(kT/(m omega_sec^2))` = **0.13746 (1.2e-6)**, and 0 V gives 1.301045 mm against `sqrt(seed^2 + 2Dt)` = 1.303075 (1.6e-3). Neither is worth much alone — a width matching one formula says nothing about whether the drive does anything.

  **The well is collisional, which is what makes it sharp.** From m(v̇ + νv) = qE₀cos(Ωt) the depth is q E₀²/(4m(Ω²+ν²)) rather than Dehmelt's q E₀²/(4mΩ²), with ν = q/(mμ) from the declared mobility. At 1 mbar and 1 MHz that is ν/Ω = 0.34 and a suppression of 0.896, so **the collisionless formula is ten percent away** — the check is on the collisional treatment, not merely on a pseudopotential existing. And `E0(r) = 2 V r / r0²`, not `V r / r0²`: the potential is V(x²−y²)/r0² and its gradient carries the factor of two, whose omission makes the answer exactly four times too small.

  Two mistakes worth keeping. The grid must hold an **eleven-fold range of width** — sized for the confined packet alone it clipped the unconfined one and reported it 9% narrow. And the fix over-corrected: 512 intervals where 256 was already enough, **four minutes against seventeen seconds** for the same answers to the same precision. Refining past what is needed is the reflex and here it bought nothing.

- **`c-trap` — a curved axis, and the first geometry invariant under nothing.** **THIS ENTRY'S NUMBERS WERE MEASURED ON BEADED ROUND RODS. The rods are swept hyperbolic profiles now — see the rebuild entry at the end of this list and `docs/device-templates.md` for the current figures.** Four rods bent around a quarter circle. A translational solve assumes the geometry repeats along an axis and an axisymmetric one assumes it repeats all the way round; a curved axis does neither, so this is the first template needing a genuine volume solve. **The rods are chains of overlapping spheres**, because a `cylinder` here is axis-aligned and a bent rod is not — and that needed **no new primitive**, since `repeat` binds an index and `cosPi`/`sinPi` place a bead anywhere. **49 electrode declarations reduce to 1 basis channel** (19 cycles, factor 0.3316, 9.1 s on 65×65×33): the in-plane and out-of-plane pairs are exact negatives, and bending changes nothing about that.

  **The drive is what carries the ion round**, against the same model with the amplitude at zero: it arrives having come back to **2.5 µm** of the axis late in flight, against an unguided ion that strikes a rod at 25.9 µs and never gets nearer than **782 µm**. Bounded against unbounded — three earlier versions of that assertion compared the wrong pair of quantities and are in `docs/lessons.md`.

  **The slot's gap is not its opening.** Ejection needs a hole in the inner electrode, declared as two segments with an angular gap — and the bounding bead at each end reaches into it by `rodRadius / innerArcRadius`, 14.5° a side, so a 27° gap is *closed*. Found by ejecting into it: before the slot existed the ion struck metal after exactly the inscribed radius of travel. **And it has to be a cooled ion**: at 439 m/s the packet drifts 12° along the arc while being pushed out and clips the far edge; at 62 m/s it leaves cleanly and reaches a plane 14 mm inside the arc in 4.29 µs.

  **A launch direction had to become parametric** (schema 0.7). `VectorValue` has carried `Expression` since the parameter surface existed, citing §9's "every placement is a parametric expression, never a baked number"; `DirectionValue` never got it. A curved axis is the device that needs it — launching tangentially means a direction that depends on where round the arc you start, so with a literal, changing `arcHalfTurns` moves the geometry and leaves the launch pointing where it used to. It bit twice in one template, since the detector's *normal* has the same dependence. Same shape as `drivePhase` being a plain `double` until a traveling wave needed a ramp.

  **The curvature focuses the ejected packet — what the device is *for*, claimed in the template's prose from the day it was written and measured only now.** Every ion is pushed out along its own radius, so their velocities all point inward and the packet converges as it flies; a straight trap pushes every ion the same way and whatever length of trap they occupied they still occupy at the analyzer. **The straight-trap comparison needs no run**: a parallel ejection is a rigid translation, and a translation preserves every distance, so it is exactly 1.0×.

  | bend radius | launch extent | waist | convergence | focus at |
  | --- | --- | --- | --- | --- |
  | 15 mm | 1.331 mm | 0.0547 mm | **24.3×** | 25.94 mm = **1.73 R** |
  | 20 mm | 1.774 mm | 0.0852 mm | **20.8×** | 38.38 mm = **1.92 R** |

  **The focus is not at the arc center**, which is the part a design has to know: velocities aimed along radii meet there, one bend radius away, and the packet instead crosses the center *still converging*. The slot is a lens as well as a hole — accelerated up to it, field-free after it, which is an aperture lens by construction. **A strength for it is deliberately not claimed**: a thin-lens fit to the shorter bend implies f_slot = −35.5 mm and predicts **46.0 mm** for the longer against a measured **38.4**, so the two are not one fixed lens and one variable one — the slot is declared as an *angle*, so its own opening scales with the bend too. The failed prediction is recorded because carrying it as a formula would be carrying a 17% error dressed as a model.

  **Leaving the drive on refocuses the ejection, and does it through the cycle average.** 20.8× at 38.37 mm quiet, against 6.1–8.8× at 11.07–12.21 mm driven — three times sooner and two and a half times worse, so an analyzer placed at the quiet focus would be in the wrong place. **The phase sweep refuted the guess that prompted it**: an ejection into a field reversing at 3 MHz looks like it should depend on where in the cycle the push arrived, and over a whole cycle the focus moves **1.10×** against the drive's own **3.14×**. So what acts is the pseudopotential, not the instantaneous field — the ion crosses ~17 RF periods reaching the waist, and the tenth that remains is the one partial cycle at the start.

  **Three defects found getting there, none by a failing test.** The RF at 500 V against a 60 V push meant ions left at 11–23° off radial and four of five struck the slot — *a device driven outside the regime an effect lives in reports the effect's absence*. `ejectVolts` put the inner rod at −V, so an ion fell V through the slot and climbed the same V back out into the grounded interior, arriving with nothing left; it now pushes against **ground**, which leaves that space field-free, and field-free is where a converging packet converges. And **`slotHalfTurns` meant the gap between bead *centers*** rather than the opening between *surfaces* — 14.7° eaten a side, so 27° declared opened −2°. It now means the opening, which needed **`asinPi`** in the grammar: placing something by angle from a length ratio needs an inverse sine, in half turns so it composes with `cosPi`/`sinPi` and no `pi` appears in a document. Fourth device to find a gap one level down, and the fourth time it was a *function* rather than an abstraction.

  **C-trap to orbital analyzer, as far as it can go: the handover is one number.** The two cannot share a document, so what is measured instead is what one delivers against what the other needs — and **the currency is time, not space**, because in a quadro-logarithmic field the axial frequency depends on nothing but m/q (pinned directly in `QuadroLogarithmicFieldTests`). The analyzer is indifferent to orbit radius, axial amplitude and energy; two ions at one frequency still cancel if they start at different *phases*, and phase is set by when an ion arrived. So the injection specification is the packet's arrival spread over the axial period — both numbers taken from the shipped templates rather than written down here.

  | | arrival spread | of a period | coherence |
  | --- | --- | --- | --- |
  | analyzer axial period | 3.1983 µs | — | — |
  | ejected, drive off | **60.02 ns** | 1.88% | **0.9990** |
  | ejected, drive on | 170.93 ns | 5.34% | 0.9893 |

  **What it deliberately does not show is that the curvature delivers that coherence.** Every ion sits the same distance from the rods bent or straight, so they fall through the same potential either way and a straight trap would arrive just as together — the 60 ns is the *slot's* fringe, not the bend. The curvature buys the other thing: a packet 20.8× narrower in space, which is about passing an entrance aperture. And in this field a spatially broad packet is **not** a dephased one, since the frequency is exactly amplitude-independent; a real analyzer's imperfections give compactness a second job that this model does not have and should not be read as having.

  **What cannot be done yet: the two instruments in one document.** Analytic fields fill all space, and the quadro-logarithmic potential grows as z², so an orbital trap declared beside its C-trap puts an enormous field across it. Two *solved* elements compose correctly, each bounded by its own domain — so the gap is specifically that an exact analytic field cannot be one element of a beamline, and the exactness is why anyone would want it there. SPEC.md Amendment 32.

- **Ion processor to a multi-reflection analyzer: the second handover, and the crossing where the binding limit changes hands.** Same shape as the C-trap's — a trap accumulates and cools, then pulses into an analyzer — with the shipped `rectilinear-trap` and the shipped mirror pair, both solved. **Not** a model of a particular instrument: an asymmetric-track analyzer gets its reflection count from a slow drift along the mirror axis, and nothing here models that drift.

  **Turn-around is the part of the arrival spread no analyzer can undo.** Mirrors refocus energy spread; ions that left at different *instants* stay apart for the whole flight. So R = t/(2Δt) grows linearly with flight time while the mirror's own aberration limit does not grow at all.

  | | | | |
  | --- | --- | --- | --- |
  | trap turn-around | **4.220 ± 0.067 ns** (2,000 ions) | analyzer period | 55.9366 µs/oscillation |
  | analyzer energy limit, ±3% | R = 321,018 | cap to cap | 767.0 mm |

  8 oscillations (12.3 m) gives R = 53,015; 16 (24.5 m) gives 106,029. **The two limits cross at 48 oscillations** — 2.7 ms, 74 m — so every practical instrument sits below it and **the turn-around is the thing to improve**, not the mirror.

  **One number there is arithmetic wearing a measurement's clothes.** The aberration limit is 321,018 at 3, 6 *and* 12 oscillations, identical to the digit, because `MirrorPair.Fly` computes one period and multiplies rather than stitching legs. So the flatness confirms the arithmetic, not the physics; the physical claim underneath is that every oscillation is identical, which is **exactly what an asymmetric track gives up**. Unmeasured here, and labeled as such. And **the trap's own 241 ns arrival spread is the wrong number** — that is extraction-depth spread, which is an energy spread and is what mirrors are *for*; using it would understate the reachable R by two orders of magnitude.

- **An analytic element can be bounded, so two instruments share a document (SPEC.md Amendment 32).** An analytic field has no extent, *because a formula does not* — so a quadro-logarithmic potential, which grows as z², puts an enormous field across the trap that injects it. Superposition was never the problem and the sequencer could always express the handover. **And the obvious escape does not exist**: declaring the analyzer as *solved* geometry fails because its electrodes are equipotentials of the field they produce, so the profile is transcendental in r (Lambert W) and the 2-D shape vocabulary has no curve a document can name.

  `region` on an analytic element is a box outside which it contributes nothing. Measured on a two-element document — an orbital analyzer and an ordinary 1 kV/m accelerating section 75 mm downstream:

  | in the second device | field along x |
  | --- | --- |
  | analyzer unbounded | **−1,499,000 V/m** |
  | analyzer bounded | **1,000.0 V/m**, exactly its own |

  **On the axis it is worse than swamping**: unbounded, the second device has a line through it at which the model cannot be asked a question at all, because that line is the analyzer's singular axis and a quadro-logarithmic field refuses a point there rather than returning a large one. Inside the region nothing changes, to the bit — the control that makes the rest mean anything. A **solved** element may not declare a region (already bounded by its own domain, and a document that says a thing twice can say it two ways); all six bounds are required, since "the axes I left out" is not how anyone reads a partly-filled box; a region with no extent is refused. `einzel schema` carries the whole thing **by reflection with no schema edit**, which is AGT-7 working rather than being claimed. `DrivenBoundedField` exists so the choice is made by what the field *is* — a plain wrapper round a driven field would have been the **sixth** appearance of "a time-varying quantity reached through a time-free interface answers at an arbitrary instant".

  **The potential steps at the boundary, and measuring it corrected my own account of it.** A box is not an equipotential, so the potential does not match across it — from which I first concluded that a crossing ion gains or loses that energy. **It does not.** An ion is moved by the *field*, which is exactly the declared one on each side, so a bounded uniform field is an accelerating gap followed by a field-free drift:

  | | |
  | --- | --- |
  | `sqrt(2mL/qE) + (D−L)/v` | **13.658582 µs** |
  | measured, bounded | **13.658582 µs** |
  | same model, no region | 10.180506 µs, accelerating the whole way |

  What the step *does* cost is narrower and now says so: the **energy-drift diagnostic** jumps at the boundary, and the piecewise field is **not conservative across it** — an ion crossing more than once, in by one face and out by another, can gain energy no electrode supplied. A single straight crossing has no such path. Reported at severity `Qualified` on every bounded element, in volts and as a fraction of the beam potential. The step is still large for the fields one most wants to bound (a uniform potential never decays, a quadro-logarithmic one *grows*), so "place the boundary where the field has decayed" has nowhere to point — tolerable for a beam passing through, and not what a real device does.

  **The failure points straight at the fix.** A real device's field is bounded by a **conductor**, and a conductor is an equipotential of the very field it produces — so bounding an analytic element by one of its own level sets, offset to zero outside, would make the potential continuous *by construction*, with the field discontinuous exactly as `halfSpaceUniform` already is and the geometry exactly a real electrode. That is the next refinement and it was not built.

  Three things the tests found, none of them the feature. **`FieldAssembly.Build` threw on any warning**, which collided with REG-2's "report whether or not it crosses a threshold" and would have made `Build` unusable for every composed beamline; its contract now refuses a `ValidityViolation` only — an unconverged solve means the numbers may not be the ones the document describes and a bare field has no envelope to carry that on, while a region's step is a consequence of geometry the author asked for. **The boundary sampler landed on the field's own singular axis**, so refused points are skipped *and counted*, with the count in the message, because a survey with holes in it should say how many. And **the region check sat behind the element compile**, so a solved element that was also invalid for another reason never reported that it may not declare a region — hiding one mistake behind another makes a document take two rounds to fix and gives no reason for the second.

- **Every at-rest launch reported `energy drift 0.00E+000 relative (ACC-4 budget 1e-6)`, and it meant "not measured".** Found by checking the new region feature through `einzel run`, not by a failing test — and no test failed when it was fixed, which is how it survived. Drift is *relative*, so it needs a scale, and the scale is the ion's total energy at launch; an ion released from rest where the potential is zero has exactly zero, so the tracker returns without doing anything and the value stayed at the `0.0` it was initialized to. **The accelerating gap, the sequenced extraction, the Paul trap and the rectilinear trap were all affected**, and all are examples someone reads.

  Now NaN, which the JSON surface already writes as absent and the printer now says in words — "no conserved scale, because the field does work or the ion started at rest at zero potential". The driven-field branch had used NaN for the same reason since RF landed, one `if` below the line that was wrong. **The sharp control is that being at rest is not what removes the scale**: an ion at rest 50 mm into a uniform field sits at −500 V, has 500 eV to be relative to, and reports 9.2e-16.

  What makes this worse than an ordinary missing value: **zero is the best possible answer for this quantity**, so "not computed" and "perfect" printed identically. A reader who sees a blank asks; one who sees the ideal result stops looking. Where a diagnostic's not-computed value coincides with its ideal value, the two must be separated at the point the computation is skipped.

- **`einzel run` now reports what is still inside, so a working trap stops reading as a total failure.** A trapped ion never arrives anywhere, so `paul-trap-held` — behaving exactly as designed — printed `0 of 1 ions arrived, transmission 0.0 %` and nothing else, which is what a trap that lost every ion prints too. `confined` is the complement, **counted from the flight the run already did** rather than by calling the figure of merit of the same name, which re-flies the whole ensemble: two implementations of one quantity is what made `run` and `test` disagree twice here. Held reports 100.0%, ejected 0.0%, and an ordinary beamline gets **no line at all**, since a line of zeros on every model is noise.

  **And a run's exit code now asks whether the ENGINE finished, not whether the ion arrived.** A trap that works exited 4, because `MaximumFlightTimeReached` was not in the success set — the third occurrence of one pattern, after diffusive and sequenced runs, each fixed by widening a list of the outcome names known when it was written.

  **Enumerating the corpus is what settled it, and it refuted my own first answer.** I had recorded that the fix could not be a third widening because "ended at the time limit, everything still inside" describes a held trap *and* a beamline that ran out of flight time, so the distinction was intent and therefore a schema question. **Six of the thirty-seven shipped examples exited 4 while behaving exactly as designed**, and they split two ways, not one: three end at a declared hold (`paul-trap-held`, `thermalization`, `orbital-trap-frequency`) and three are deliberate losses that are the control halves of pairs (`paul-trap-ejected`, `quadrupole-rf-unstable`, `ion-funnel-no-rf`). The second kind ends `StruckElectrode`, which no amount of trap-versus-beamline intent would have fixed.

  So the shared property is not what the model is for: it is that **the engine finished in all six**, and the transmission, the itemized losses and `confined` say what became of the ion. What remains a failure is an integrator that gave up — a step-size underflow or an exhausted step budget — which leaves a trajectory stopping part way with no bound on how wrong it is. `TrajectoryOutcome.Completed()` is a switch with every case named and **a throw for the rest**, so a sixth outcome fails to compile until somebody decides which kind it is. Tested exhaustively over the enum, with a count guard, because a change that makes runs stop failing is exactly how an exit code becomes vacuous.

  **And two warnings stopped claiming a validity violation on models behaving as designed.** `TRAJECTORY_INCOMPLETE` now grades by the same classification and says the run is complete and this is its result; `PEAK_UNRESOLVED` is `Qualified`, since a field-free slit's peak is degenerate *by construction* and the case where that means something went wrong has its own warning, `ensemble.degenerate`. Both still reported, both still non-suppressible. A false alarm on the class GRD-3 makes unsuppressible teaches readers to ignore the one class that must never be ignored.

  **And the obvious next step was measured and rejected.** Making the exit code also fail on a non-suppressible validity violation looks like the completion of this — an unconverged field is exactly "the engine did not compute what the document describes", and `Build` already refuses one. **Eleven of the thirty-seven examples carry a violation** (`mobility.outside` ×5, `spacecharge.ignored` ×4, `spacecharge.point` ×2, `rf.quiver`, `diffusion.implicit`), every one behaving as designed and asserting a closed form knowing the caveat applies. That would have failed 30% of the corpus against the 16% this fixed. **It also contradicts the doctrine**: taint, never block — a violation is how a caveat travels unsuppressibly, an exit code is how a command fails, and they are orthogonal on purpose. What stays open is one warning code, not a class: an unconverged field, where `Build` refuses and `run` does not.

- **An orbital analyzer's capture ramp is already expressible, which was the last thing assumed missing.** A real orbital trap does not switch on around an ion already in the right orbit — it takes a packet injected at a large radius and **ramps its voltage**, squeezing the orbit inward. Working out what a single document flying an ion from a C-trap into an analyzer still needs, that looked like the gap. It is not: `curvature` is an expression over the parameter surface and a phase sets parameters, so the ramp costs nothing new.

  Measured against the control that matters — the same document with the ramp flattened, differing in two numbers: **4.711 mm apart after 6 µs**, 1001 steps against 644. A stiffer well is a faster orbit, so the step count moves in the direction that says which way the ramp went. Without the flat control a ramped run proves only that a model with a sequence in it runs.

  **What remains untested is whether capture can be TUNED** — matching injection radius, energy and timing to the ramp is a study rather than a feature, and so is how many phases approximate a smooth ramp closely enough.

- **Extensions declare a license, which is LIC-2's engine half.** An extension is third-party code run against this engine and LIC-1 is absolute about what may enter the default build, so somebody deciding whether to install one needs to know what it is offered under *before* they install it. The manifest carried trust level, versions and a compatible range, and nothing about the license.

  `license` on the manifest, scaffolded by `ext register` (the same argument as `init` writing a model that runs — a field that has to be added later is one that gets left out), and surfaced by `einzel ext list` in both forms. **The load-bearing half is the undeclared case**: it prints `NOT DECLARED` rather than being omitted, because the one extension worth asking about must not be the one whose line is shortest, and it is `null` in `--json` rather than a placeholder so a caller cannot mistake "did not say" for a license it recognizes. Absent, not zero — and it matters more here than usual, because the reader cannot recompute the answer for themselves.

  **An SPDX identifier by convention rather than by validation.** A checker that recognized some spellings and not others would report an unrecognized license as no license, which is exactly the failure the field exists to prevent.

  What is left of LIC-2 is the extension manager *pane* — presentation over something that now works.
- **`einzel estimate` costs a study, and the loop invariant that made every study dearer than it needed to be.** GRD-8 gates an operation above a cost threshold, and the operation anyone plans a multi-day job around is a **study** — a scan, a sweep, an optimization, a boundary search. `estimate` took a model, so the number it gave was short by the evaluation count, silently, which is the worst direction for a number whose whole job is deciding whether to start.

  **The multiplier costs nothing, which is what makes this a defect rather than a limitation** — every driver states its own extent, so it is arithmetic over numbers already in the file. A ceiling is reported *as* a ceiling: a scan computes every point it declares, a search stops when it converges. **And the arithmetic is not the obvious one**: an evaluation solves once and flies every member through that one field, so a study is `evaluations x (solve + members x flight)`. Multiplying the model's own total by the evaluation count charges a whole solve per member — **4.8x over** at nine members.

  **The energy sweep was doing exactly that, and had been from the beginning.** `Setup` — and so `FieldAssembly` — was called *inside* the member loop, and an energy offset changes the launch speed and nothing whatever about the field. **249 ms per ion, flat, against a whole solve of 270.** The flatness is the tell: a per-ion cost that does not fall as ions are added is a per-ion fixed cost. Hoisting it gave **bit-identical values to the last digit** (90176.37243580694, 136915.00595510416, 123107.75087866254, 27.315480249008885) and took 21 ions from 5.23 s to 1.53 s.

  **Nothing was wrong, which is why it survived.** Every number was right and a figure of merit is *supposed* to build a field. The behavior was even written down — "an ensemble figure builds the field once per ion, so one draw emits the same code twenty-one times" — as a fact about warning counting rather than as a cost. **A cost is invisible to a suite that only checks answers.** And `FlyCloud`, ten lines down the same file, had always shared one field across a whole cloud: two loops over an ensemble in one class disagreeing about whether the field belongs inside the loop, with the correct one there to be copied.

  **The saving is the solve, so it grows with it** — 3.4x on a 2-D mirror, approaching the member count on a volume geometry whose solve is seconds and whose flight is milliseconds. The 240-evaluation Astral search was paying **2,160 solves for 240 distinct fields**.

  **The guard is self-calibrating, which is what makes it a test rather than a threshold.** A wall-clock bound is a statement about a machine (Amendment 27); what is asserted is a ratio between two things measured on the same machine in the same run — the marginal cost of one more member, against one whole solve of the same model. Solving per member costs a whole solve per member by construction. Measured at **0.18 solves hoisted and 1.16 with the solve put back**, bound at 0.5, between the two rather than hard against either.

  **The rate is now measured on this machine, on this geometry.** It was one hardcoded constant — 13 s per million nodes, from the 2-D templates on one developer's box — applied to volume solves too, where the stencil is 27-point and the coarse levels are Galerkin: on the C-trap that put a 5.9 s solve at **1.81 s**. The trajectory term is measured too, by a short pilot flight, and says which of two things happened — the whole flight where it finishes inside the window, otherwise scaled with the bias **named rather than corrected for**, because which limit binds (resolution or tolerance) depends on the model. End to end: **6.25 s estimated against 7.06 s actual**, where the same model was 1.81 s before.

  **Pilots repeat while repeating is cheap.** A single timing of a short pilot is mostly jitting: the plane rate swung between **14.9 and 29.0** s per million nodes run to run, a factor of two straight into the estimate. Cheapest of up to five, stopping once the pilot has cost about a second — self-limiting in the right direction, since the short pilot is the noisy one and is cheap to repeat. Spread went to **2 percent**.

  **A study that varies geometry varies its own cost, so the flight is sampled across the study's own declared range.** A mirror separation scan runs **2.2x** dearer at one end than the other because it crosses a focus, and costing at the declared values alone missed it by **0.57x**. Gated on the study declaring twenty evaluations, from the arithmetic rather than by taste: three samples cost about one and a half evaluations, 7 percent of twenty and under one percent of the hundreds an optimization declares.

  **Sampling a *fraction* of a flight is what makes it wrong, and I did that first.** A part-flight has to be scaled up, and the only length available to scale against is the declared **maximum** flight time — a ceiling, not an expectation. The nominal ion arrived inside the fraction and the extremes did not, so they were scaled by the whole ceiling: **3.4x over**. A sample now flies the whole flight at the real cell size, and nothing is extrapolated.

  **And the mesh a solve gets is not the one the document asked for.** Each axis rounds its interval count up to a power of two, so **cost is a step function of the cell size** and the node count is the product of three such roundings. On a 635 x 48 x 350 mm analyzer — the Astral's own aspect ratio — a requested 1 mm gives **0.62 x 0.75 x 0.68 mm and 34.2 M nodes where the request implies 10.7 M**, and asking for **1.5 mm costs 7.9x less**. Nothing about that is wrong: the mesh is finer than asked and never coarser. What was missing is that somebody planning a multi-day run could not see it. **The suggested size is evaluated with the grid's own arithmetic**, because the rule of thumb — twice the finest spacing — lands *exactly* on the power-of-two boundary and rounds the wrong side: 1.24 mm gave the identical mesh, a no-op that looked authoritative. The test asks for the suggested size and checks the node count falls by the promised factor: promised 7.9x, delivered 7.9x.

  **Measured honestly on that adversarial scan: 23.1 s estimated against 30.3 s of wall clock (0.76x)**, of which about 5 s is process start the estimate excludes by design — so **0.89x of the computation itself**, at a 1 percent run-to-run spread. Process start and JIT stay excluded and stated: a fixed cost, negligible for a multi-day study and not for a thirty-second one. SPEC.md Amendment 33.

  **A measurement mistake worth keeping:** an end-to-end check timed a scan at 50.6 s against 31.0 s minutes earlier, which reads as the estimate being badly wrong. The full test suite was running in parallel. **A wall-clock comparison on a loaded machine measures the load**, and the estimate is the one number in this project most likely to be validated that way.

- **The estimate's memory figure was a fifth of the truth, and measuring it found a driven solve holding every channel's geometry.** `einzel estimate` billed 48 bytes a node for every solve, from a comment listing three fields and some restriction buffers. Sampling the live set through real builds - a forced full collection from a second thread every few milliseconds - gives **240 bytes a node on the Galerkin hierarchy, 141.7 on the rediscretized one, 143.25 on a plane** (first stated as 153; see the review entry below), and the fields are 24 of the 240: the conductor mask and six cut-link arms of two doubles each are 105 before a field exists, and the Galerkin build stores the fine operator (64) and forms its first coarse level with scratch over the fine grid. **The Astral at a 1 mm cell was billed 3.1 GiB and needs 15.3.**

  | | predicted | measured, bytes a node |
  | --- | --- | --- |
  | Astral, 1.12 M and 8.68 M nodes (Galerkin) | 240.0 | 241.3, 240.9 |
  | segmented quadrupole, 1.09 M and 4.28 M (rediscretized) | 141.7 | 141.9, 141.8 |
  | linear ion trap, two channels | 248.9 | **353.7** before, **248.7** after |
  | diffusive run, per density node | - | 263, where 16 was billed |

  **The live set is what has to fit**, checked two ways: under a hard heap limit the Astral at 4 mm completed at 279 MiB and failed at 275 against a live 259, while unconstrained its heap reached 1.6x that, because the collector frees large arrays lazily. The statement lives beside the arrays (`SolveMemoryModel`), the hierarchy is asked of the solver (`PoissonSolver3D.UsesGalerkin`) rather than decided twice, and `SolveMemoryTests` pins it as a slope between two meshes - band 0.90 to 1.02, which one extra field fails.

  **Two channels held 353.7 where 248 was right, for two reasons in turn.** The channel loop kept each finished channel's mask in the record it returned, to report two integers. Removing that took it to 344.7, and the remaining 96 was the previous channel's cut links held by **a temporary with no name**: `mask.Cuts?.CutCount` puts `mask.Cuts` in a stack slot, and a method run once executes as first-tier JIT code, which keeps every such slot reachable until it is reused. **When a loop body allocates something large that must not outlive the iteration, give the body a frame of its own.** Both in `docs/lessons.md`.

  **The 64 M-node limit is the wrong kind of rule for memory**: at 240 bytes a node it is 14.3 GiB, ten times what `ScalarField3D`'s message says, and memory is a property of the machine while validation is a property of the document. What the code cannot index is about 358 M nodes (`node * 6` in an `int`). Recorded in `docs/cli.md` and not changed here, because the limit lived on the then-unmerged `fix/grid-too-large-is-a-refusal` branch; that has since landed as `VolumeMesh.MaximumNodes` (#48) and the restating is still to do.


- **The cut links are stored over the cut arms alone, and the smoother got faster for it.** Measuring what a volume solve holds found the cut links its largest single term: a fraction and a potential for each of six arms of every node, 96 of the 240 bytes a node, for **3.6 percent of arms cut** on the Astral at 4 mm and 1.0 on the C-trap. A node now carries one byte naming which of its arms are cut, every eight nodes share an `int` counting the cut arms before them, and the fractions and potentials are packed in node order: **1.5 bytes a node and 16 a cut arm**, 5.0 a node on the Astral and 2.4 to 3.2 on the other shipped volume templates.

  | | dense | sparse |
  | --- | --- | --- |
  | Galerkin peak, Astral at 4 mm, stated; measured | 241.8; 241.3 | **151.3; 150.8** |
  | the same at 2 mm, 8.68 M nodes | 240.9; 240.9 | **150.4; 148.2** |
  | rediscretized peak, stated; three measurements | 141.7; 141.8 to 141.9 | **51.3; 47.8 to 48.7** |
  | linear ion trap, two channels, stated; measured | 248.9; 248.7 | 158.4; 156.1 |
  | the Astral at a 1 mm cell | 15.3 GiB | **9.5 GiB** |
  | smoother, Astral at 4 mm, M node-sweeps/s | 34 to 36 | **43 to 44** |
  | smoother, C-trap | 30 to 32 | **42 to 43** |
  | smoother, four-rod quadrupole, 1.09 M nodes, ms a sweep | 37 to 38 | **29** |
  | smoother, linear ion trap, 1.09 M nodes, ms a sweep | 36 to 37 | **24 to 25** |

  **The design question was the read, not the saving**, because the smoother asks about every arm of every free node on every sweep and almost none are cut. A node's six arms are now one byte read, asked once per node; a cut arm costs a rank (the block's count plus a population count over its eight bytes) and two reads. It came out faster rather than merely as cheap, because a sweep no longer streams 96 bytes a node it has no use for. Release, old and new binaries alternated so machine load fell on both. **Bit-identical, measured rather than argued**: the same SHA-256 over every node's potential, the same cycles, sweeps and residual bits, on all seven channels of the six shipped volume models, and the same potentials after 130 timed sweeps.

  **And for a while it was slower, which an outside measurement found.** A whole solve of a four-rod quadrupole at 1.09 M nodes ran 10 to 12 percent longer than on `main`, three alternated pairs in a row. The reason was not memory: the packed read made the per-arm helper `Arm` bigger, and under dynamic PGO the JIT stopped inlining it, leaving **six calls with thirteen arguments each** in the smoother's loop for every free node. Main's smoother had everything inlined. With full optimization from the first call the branch was the faster one; warmed up, as a solve runs, it was **51 ms a sweep against main's 37**. `Arm` is now inlined by instruction and the cut arm's lookup is a call that never is, which gives the rows above, bit-identical to `main` on both channels of both geometries. In `docs/lessons.md`.

  **The memory test that failed on Linux CI was measuring garbage.** Its sampler forced a full collection and then read `GC.GetTotalMemory`, which counts everything allocated since - and the build does not pause while it reads. A sampler descheduled between the two calls came back to find the next V-cycle's residual allocated, eight bytes a node of garbage, and reported it held: the Galerkin build read **154.4 against 147.0** on PR #57's Linux run, two readings of three, which the middle of three could not discard. Reproduced in WSL by loading the four cores the test was pinned to (153.4 and 153.7 in two runs of five, never unloaded, never with the JIT kept in its first tier, so not the JIT). It now reads what the collection itself left live, from `GC.GetGCMemoryInfo`: **147.0 in eight loaded runs of eight**, at the same peaks. The same seven bytes a node had failed CI before and been put down to an instant where a new array exists beside the one it replaces; it was this.

  **And the live-session tests that timed out on Windows CI were starved, not stuck.** "Initialization timed out" failed this PR's Windows run twice and an unrelated branch's once, in code neither touched. In the run that failed, the MCP tests that passed took 8 to 17 s each and one took a full minute, against 5 on an idle workstation - a spread, which a hang is not. Oversubscribing a workstation's cores two and six times over took the server's handshake from 0.3 s to 3.1-3.5 s and to 14-15 s: a cold process start on four runner cores shared with a dozen test hosts can reach the client library's sixty-second limit. The helper now allows three minutes. **And half of every test's time was a fixed wait in the client library**: ModelContextProtocol 2.2.0 waits for the server to exit *before* closing its input, while the server exits on that close in 0.02 to 0.06 s, so every disposal ran the whole five-second shutdown timeout and then killed it. One second now; the class takes 16 s where it took 70, and `TheServerLeavesWhenItsInputCloses` checks the server's half of the shutdown, which that path never reached.

  **What it gives up is a per-node figure that does not depend on the geometry.** The memory statement is worked out from the declaration without rasterizing, so it cannot know how many arms are cut; it bills **a quarter of a cut arm a node** against the densest shipped templates' 0.217 (the Astral and the compact Astral, which is the same mesh scaled; linear ion trap 0.106, segmented quadrupole 0.077, C-trap 0.058), and `CutArmAllowanceTests` measures every shipped volume template inside it, enumerated so a new one is covered the day it ships. A denser geometry is under-billed by 16 bytes for each cut arm past a quarter a node - now the one way the statement can run under. Cut arms lie on surfaces, so their density falls as the mesh refines and the risk is at coarse meshes, where a solve is smallest.

  **Replaying it onto `main` put the trim in one of two mask builders, cleanly.** `main` records cut links in two places - the reference that asks every electrode about every arm, and the bounding-box-culled builder a solve actually takes - and the cherry-pick's automatic merge put the call releasing the packed arrays' doubling slack in the reference alone. Nothing would have failed: on the Astral the slack is 7 percent of its packed arms, inside the allowance. `CutArmAllowanceTests` now asserts each shipped template's store is exactly 1.5 bytes a node and 16 a cut arm, and with the trim taken out of the culled builder all five fail. **A merge that applies cleanly to one of two near-identical functions is the silent kind** - after replaying a change, find every place the thing it touched is constructed, not only the one the diff shows.

  **One test lost its teeth to the change, which is the part worth keeping.** The second-channel check allowed 30 bytes a node, because a kept mask cost 105; with the cut links sparse a kept mask costs about 11, under that bound, and the test would have passed a regression it was written to catch. Tightening the bound to 14 was not enough on its own: at the 36 thousand nodes it ran at, the run-to-run swing was 8 bytes a node - as large as the leak it now had to see - and three correct runs read 8.0, 5.3 and **-0.1**, three leaking ones 19.3, 11.5 and 19.3. At 275 thousand nodes, after a warm-up build of each kind, it reads **7.9 correct and 18.9 with every channel's mask kept**, the same to the decimal on repeat; it costs a minute where it cost five seconds. A kept set of cut links alone is now 2 bytes a node, inside that noise, so the first-tier-JIT temporary that once held one is **defused by the store shrinking rather than caught**. **A bound written against an old size stops discriminating, silently, when a change makes the size smaller** - and a measurement sized to see the old signal may be too small to see the new one.

- **A box may be tilted, and the Astral's convergence is the reason.** Every three-dimensional primitive is axis-aligned, which builds the devices §1's table asks for and cannot express one thing: a plate deliberately **not** parallel to another. An asymmetric-track analyzer's two mirrors converge by a couple of hundred microns over a third of a meter, and that convergence is the **mechanism** rather than a tolerance — it is what makes the drift decelerate and reverse. Without it the model validates, solves, converges, and produces a drift that never reverses.

  **An attribute, not an abstraction — the fifth time.** After `log` for the Kingdon trap, trigonometry for the multipole guide, `asinPi` for the C-trap and a parametric `drivePhase` for the traveling wave. LIB-1 says to believe the signal when a device forces a change below `Einzel.Library`; each time it has been narrow and the abstraction has held. **A tilted box is a box**, so signed distance and first entry rotate the query into the box's own frame and run unchanged — a rotation is rigid, so a distance measured there is the distance in the world, and affine, so a segment fraction is preserved exactly. The only query that genuinely changes is the bounding box, which the shell extracts conductors over.

  **Half turns, so 1.0 is 180° and a right angle is 0.5** — and a test caught me getting my own convention wrong, writing 0.25 and expecting a right angle. The same confusion had reached the validator's error message, where it would have taught it to whoever tripped the bound.

  | convergence | of a cell, each end | asymmetry | step |
  | --- | --- | --- | --- |
  | 1 µm | 0.0010 | 1.6577e-3 V | — |
  | 2 µm | 0.0020 | 3.3154e-3 V | **2.0000** |
  | 5 µm | 0.0050 | 8.2886e-3 V | **2.5000** |
  | 200 µm | 0.2000 | 3.3254e-1 V | 2.0045 |

  **Proportional to a thousandth of a cell**, against a parallel control reporting **7.1e-15 V** — the cut cell doing what FLD-1 built it for, met in a new place.

  **A ladder rather than two points, and that is what found something.** Two tilts an octave apart gave **1.85** against 2 expected — a number one is tempted to explain as a second-order term. The ladder said otherwise: the ratio *rose* toward 2 as the tilt grew, which is the signature of an additive offset rather than a higher-order term, and the slope was dead constant at 0.0018 V/µm. The response was `0.031 + 0.0018 δ`, and the intercept survived down to a thousandth of a cell.

  **It was the geometry, not the tilt: the plate faces sat exactly on grid nodes.** Moving every face a quarter cell off the lattice removed the intercept completely. The mechanism is recorded as a hypothesis — a node lying exactly on a Dirichlet surface is classified inside, so an arbitrarily small tilt moves the surface off that node on one side and not the other, a whole node's change in classification rather than a small change in a cut length. **The modeling rule that generalizes: do not place a conductor face exactly on a cell boundary when the quantity of interest is a small geometric perturbation.**

  **And the control proved less than it appeared to.** The parallel pair reports 7e-15 V, which reads as "the mesh is clean" — but the untilted problem is *exactly* symmetric, so it would report zero however badly discretized or converged it was. A control that cannot fail for the reason you are worried about is not a control for that reason. SPEC.md Amendment 34.


- **A volume solve may declare a face a mirror, and an ion drifting backwards is what found it.** `DirichletMask3D` has carried all six faces as settable conditions since the 3-D solver was written, and `OperatorStencil3D` honors them — **and no document could ask for one**. The plane path has had `rightEdge` throughout. Same shape as `ITransportMode` named only in a csproj, and `drivePhase` a plain double until a traveling wave needed a ramp.

  **A grounded domain boundary is a third electrode**, which this project already documented for the parallel-plate example. A stripe electrode running the length of an analyzer's drift makes the field independent of the drift direction, so grounding those faces imposes an axial field the real instrument does not have. Measured on two rails spanning their domain in z: **−62,577 V/m of axial field with the faces grounded, −0.0000 with them mirrored.** The control matters — a mirrored solve reporting zero proves nothing unless the grounded one is large.

  **Found by an ion going the wrong way.** An Astral skeleton at a 3.5% injection angle should drift at +1375 m/s; it measured **−480**. With the faces mirrored it drifts at **1374 m/s against a predicted 1374**, and z-invariance is exact — the off-axis transverse field is **−31,804.2225 V/m at both 5 mm and 20 mm from the face**, to the digit.

  **The invariance check was vacuous first**, sampled on the axis where two symmetric rails give zero transverse field by symmetry: 0 compared with 0, which passes against a solve with no z-invariance at all. Off-axis it discriminates.

- **The 3-D Astral skeleton flies, and the second bug was the mirrors being inside-out.** Depth must be measured from each mirror's **mouth** inward, so U4 (+6012 V, the reflector) sits furthest from the beam and U1 (−7360 V, accelerating) nearest it. Measuring from x = 0 put the reflector at the mouth, so the ion met +6012 V on arrival instead of being accelerated in; with the grounded faces as well it escaped to **x = 4643 mm in a 635 mm analyzer** and coasted, which is where 20,000,000 steps went.

  | | |
  | --- | --- |
  | flight time | **120.058 µs** against a predicted 165 mm / 1374 m/s = 120.1 µs |
  | drift rate | 1374 m/s against `v·sinθ` = **1374 m/s** |
  | steps | 16,012, against 20,000,000 |
  | transverse | y = −0.00 mm throughout |
  | energy drift | 2.16e-6, just over ACC-4's 1e-6 at a 4 mm cell |

  **And the cost picture is the opposite of what the broken run suggested.** That run spent 94% of its time flying, because the escaped ion coasted for 20,000,000 steps. Working, at a 4 mm cell in Release: **solve 5.298 s (94.3%), flight 0.321 s** — and the gap widens with refinement, since node count goes as 1/cell³ while step count goes as 1/cell. The solve is healthy rather than pathological (3 levels, limited by the thin 17-node axis; 13 cycles; factor 0.20; ~52 M node-updates/s on one core). **A number measured on a broken model describes the bug, not the instrument** — and it had already reached a planning document and inverted a priority there.

  **What it did not yet show** was 24 oscillations: at 3.5% the ion crossed the drift in **3.77**, because getting 24 needs the drift to **reverse** and the mirror convergence was not modeled at that point. ~~So the oscillation count is the first real test of the tilt.~~ **It was, and it passed** — see the reversal bullet below, and `docs/device-templates.md` for where the model now stands.

  **And a trap of my own, in the reader rather than the engine.** A probe read `flightTimeSeconds` from `--json` and printed **0.000 µs** for a 120 µs flight: there is no such key, because `flightTime` is a GRD-1 envelope, and `dict.get(k) or 0` turned the miss into a plausible zero. GRD-1 prevents the engine emitting a bare number; nothing stops a consumer reintroducing one.

- **Two measurements about running this engine, both of which change planning.** A **Release build is 3.27x faster than Debug** (2.16 s against 7.06 on the shipped C-trap), and every timing published from a development session is a Debug timing unless it says otherwise. The estimate needs no telling: because its rate is a pilot measured at runtime, it followed the speed-up on its own — 6.25 s in Debug to 0.98 s in Release for the same model. What does not scale is process start, which the estimate excludes by design, so its wall-clock ratio looks worse on a short Release run (0.60x) while its share of the *computation* is the same 0.85-0.9x as in Debug.


- **Studies use the machine, and the speedup is a fifth of what I predicted.** Evaluation-level parallelism in the two drivers whose evaluations are independent — `ParameterScan` and `ToleranceStudy` — with `maxParallelism` declared in the study file.

  | DOP | solve-bound scan | CPU-bound control |
  | --- | --- | --- |
  | 1 | 1.00x | 1.00x |
  | 4 | 2.53x | 3.93x |
  | 8 | **5.25x** | 3.92x |
  | 16 | 4.75x — *worse* | **6.74x** |

  **The machinery is fine; the solve is memory-bandwidth bound.** The control — same driver, arithmetic instead of a solve — reaches 6.74x and *gains* from hyperthreading, while the solve peaks at the eight physical cores and loses ground beyond them. So plan on about 5x, and expect a threaded smoother to disappoint for the same reason: it competes for the same saturated bus. A GPU brings its own bandwidth, which is the one thing that would lift the ceiling.

  **A number I had to retract**: the first measurement was **12.8x**, from comparing a Debug sequential baseline against a Release parallel run. Release is 3.27x faster on its own, so almost all of it was the build. Same binary, same input, one variable moving.

  **Three pieces of shared state were wrong, and all three produce plausible numbers rather than crashes.** The `WarningLedger` deduped per *study* rather than per evaluation, so concurrently one evaluation's warning silently suppresses another's identical code — a study wrong throughout reporting itself wrong on half its draws (mutation: 1997 of 2000 where the truth is 1000). The draw sequence *is* the study, so draws are made in seed order before anything is evaluated. And the exemplar message kept whoever finished first — `CONVERGENCE_ORDER_BELOW_NOMINAL` quotes its own draw's observed order — so two runs of one seeded sweep gave identical counts, identical figures, and a different example, failing `ASweepIsReproducibleFromItsSeed` on a string nobody had thought of as a result.

- **A volume solve invented a field outside its own box, and the mirror found it.** Adding `reflectAboutX` to `solve3d` looked like a one-line change and came back **double**: superposition adding two contributions where it should take a union. The union works only if each half contributes nothing outside its domain — which `SolvedField2D` has always done and `SolvedField3D` never did. It called the tricubic unconditionally, and a tricubic asked for a point it was never fitted over continues the cubic. On a 20 mm box holding one plate at **100 V**: **−486,643 V at 8.1 MV/m** 180 mm outside, four orders past the applied potential.

  **It had already been observed and misread**: the Astral skeleton's escaped ion, found 4,643 mm from a 635 mm analyzer, was written down as "coasting". It was being accelerated by a field nobody declared.

  Bounded, the mirrored half reproduces the full solve to **0.00000 V of 100 applied**, and on the Astral gives the same flight — **120.0580 µs both ways** — for **1.90x** less solve, at the same 13 cycles and the same 0.1997 convergence factor.

- **The Astral's drift decelerates and reverses.** The convergence is the mechanism, and it is now measured with a clean control. Per 40 mm segment, parallel boards give **1374.34 m/s in every segment, to the last digit** — a translationally invariant analyzer has no axial force — while 800 µm of convergence decelerates monotonically to 1174 m/s, decrements growing 11, 30, 38, 48, 73.

  Pushed further it turns around: at 1° injection and 800 µm the ion goes out to z = 321 mm, stops, and comes back, and the flat −843 m/s at the end is it coasting *outside* the box, which is only true because of the fix above.

  **The reversal threshold is a fourth-power law in the injection angle**: 11.447 mm at 2°, 0.4638 mm at 1°, under 0.05 mm at 0.5° — 24.7x per halving, bisected by `einzel boundary`. Halving the angle doubles the reflections *and* quarters the axial energy, which predicts a cube; the measurement says more, and two points cannot say what else.

  ~~**Not reconciled with the published instrument**~~ — **it reconciles.** That line was written when the gap was 200 µm at 2° with 24 oscillations against 11.4 mm at 2° with 4, and the remainder was in the guesses: `d1..d4` free, the board gap assumed. Reading the electrode positions off the published figure instead of guessing depths puts the reversal at **336.06 mm with 24 outbound**, against a published **310 to 360 mm, mean 335, and 24 to 26**, and the flight time at **784.90 µs** on the shipped foil mesh, about 775 mesh-converged, against 783.2 by arithmetic. (It read 336.15 mm and 786.44 µs until the compact analyzer showed the second was a rounding coin toss - see the `compact-astral-3d` entry at the end of this list.) The tilt on its own reverses at 404 mm and the published stripe shape brings it to 336, which is the design paper's own account of the mechanism rather than a discrepancy.

  **And the convergence it fitted was published all along**, in a paper already sitting unread in `papers/`: its table states the angle, which is 196 µm over the 250 mm mirror body — the spacer — and 503 µm across the 641 mm effective separation, against the 0.56 mm the model fitted knowing none of it. What does not yet agree is the injection angle: published 1.78°, fitted 2.29°, and the reversal distance goes as its fourth power.

  **Writing this paragraph twice is itself the finding.** Its first version said "334.76 mm after 25 reflections, by the mirror tilt alone, with no ion foil in the model" — taken from the handoff's own summary, which was current to section 23 of 78 while section 72 had already measured the tilt alone at 404 mm. A superseded number in **this** file steers every session that loads it, which is why the Astral state now lives in `docs/device-templates.md`, the published register in `docs/literature-targets.md`, and the chronology in `docs/astral-log.md` under a name that says it is one.

  **Known wrong and stated on the template**: the drift faces are Neumann, which says the structure repeats along z — true while the boards are parallel, false the moment they converge.

- **The linear ion trap, and the polygon it forced.** The radial-ejection trap of Schwartz,
  Senko and Syka (JASMS 2002) - the ancestor of the Velos dual-pressure design and the Stellar
  front end - has hyperbolic rods with 0.25 mm ejection slits and the x pair moved out
  0.75 mm. **The released instrument ejects radially both ways, a slit in each x rod with a
  detector behind each**; the paper's device is the prototype, cuts one, measures 44 percent
  scan-out on it and predicts 88 for the pair. Not awkward to write in rectangle and disk: **not expressible at all**. LIB-1's
  signal fired for the sixth time, and for the first time asked for a shape: `polygon`, any
  closed outline at one potential, with a closed-form signed distance and first crossing so
  its faces are cut cells like a disk's. A square as four vertices solves to the rectangle's
  field to 1e-13; a rod as two halves meeting on a line solves to the whole rod to the bit,
  which is how a slotted rod is written so that a slot of zero height is a rod. Schema 0.9.

  **The first template was 116 KB and correct, and that was the wrong spelling.** Twenty-five
  vertices a face, two expressions a vertex, eight half-rods: parametric in the letter and
  unreadable in fact. A vertex entry may now carry `count` and `index` and stand for a **run**
  - `repeat`'s mechanism inside one outline - and the hyperbola is written once: 24 KB. When a
  generator script is needed to write a document, the format is missing what the script
  supplies.

  **Flown at a nominal q of 0.92 the ion stayed confined, and the engine was right.** The same
  document with round rods loses it in 3 µs. The 0.75 mm stretch weakens the quadrupole term
  to **0.822 of the ideal formula's** (multipoles: A2 20.55 against 24.98 V per 100 V applied),
  so "0.92" was 0.757. The paper's own q scale is the effective one - it quotes 368 kHz at
  q = 0.83, the ideal beta to a tenth of a percent - as every trap's is, since q is inferred
  from frequency and not from metal. **A single slit's fault is a dipole** (1.26e-3 of A2)
  and a hexapole (1.84e-4) the symmetric stretch cannot touch - **and the second slit cancels
  both** (2.8e-15, 8.6e-16), because a slit in each x rod is symmetric about x. So that fault
  belongs to the prototype rather than to the instrument. What the stretch answers is the
  **octupole** (1.62e-3), the 3-D "stretch" term, as the paper says, and the quadrupole term
  moves 0.8219 to 0.8214 between one slit and two - so the working point is unaffected.

  **Resonance ejection, then the scan.** With the paper's dipole excitation (3 V + 20 mV per
  m/z at 421.3 kHz) the ion leaves from effective q 0.870 up, along x onto the x rods; with it
  off, only past the edge between 0.890 and 0.900. A twelve-ion cloud ramped at the paper's
  5,555 u/s gives **FWHM 0.75 / 0.62 / 0.64 / 0.54 u at m/z 195 / 524 / 1422 / 1522** -
  "unit resolution up to m/z 2000", which is the paper's claim, with nothing tuned. Ions leave
  at effective q 0.862 to 0.869 rather than 0.88, captured from below as a positive octupole
  allows; a mass calibration absorbs that as every instrument's does. `einzel run` now writes
  a **per-ion event ledger** (outcome, surface, time, end position), because a spectrum is a
  histogram of ejection instants and cannot be recovered from a peak width.

  **What it does not reproduce: passage through the slot.** With a 0.25 mm channel straight
  through the rod, 1 of 45 ions ejected toward it reached the detector; the rest struck the
  channel walls one to four millimeters in, at |y| = 0.125 exactly. The slot mouth is a
  diverging aperture lens for an ion leaving a 5e5 V/m field into a field-free channel, and
  the channel tolerates 0.02 rad against a beam of 0.05 to 0.15. The paper does not give the
  slot's profile; the template carries a channel depth and a relief as named guesses (0.5 mm,
  then eightfold), which passes 9 of 20 against 0. **A sensitivity, not a prediction.**

  **And the dual-pressure question, asked of the pressure alone, goes the other way.** The
  Velos analyzer cell runs near 5.3e-4 mbar and its paper credits the lower pressure with
  higher resolution at a given rate. Changing only the helium at the 2002 settings broadens
  m/z 524 from **0.62 to 1.44 u** and 1522 from 0.54 to 0.90; doubling the rate at 3 mTorr
  costs less (0.62 to 0.90). The gas damps each ion's own phase before the excitation grows
  it, so at 5.3e-4 mbar, where the momentum-transfer time is ~20 ms, every ion carries its
  own phase into a hundred-microsecond ejection. The Velos compared two retuned instruments;
  this compares one number, and whether a retuned working point at the lower pressure wins
  in this model is a two-parameter study not yet run. Recorded as open, not as a refutation.

  **Retuned, the low-pressure result reconciles.** At 5.3e-4 mbar, half the paper's
  excitation (6.7 V) gives **0.62 u**, the 3 mTorr width exactly; the paper's 13.5 V gives
  1.44 and twice it 1.46. A strong excitation at low pressure captures ions early from a
  spread of phases; a gentle one lets each approach resonance. The Velos's gain was a
  retuning, and this is the part of it that matters for the width.

  **A phase may now ramp.** `ramp` on a sequence phase names where a parameter ends, and it
  gets there linearly from wherever it stood; the solved geometry's channel weights are
  interpolated in time, which is exact where potentials and amplitudes are linear in the
  parameter - checked at the phase's midpoint and refused otherwise, naming the electrode and
  the two numbers (70.7 V against 50 V for a square root). Refused for an analytic element
  (it would freeze while the solved ones ramp), ~~a diffusive phase~~ (since allowed - the density solver re-samples a changing field every step, which is what a TIMS elution scan needed), and a volume solve. A ramped
  RF flies an ion to **2 µm** of where a forty-step staircase puts it, against 240 µm from the
  held control; a ramp from zero amplitude works because the end electrodes count as solved
  states. The scan is one phase now, where it was thousands; at 200 kDa/s a 4 µs step would
  have been most of a peak.

  **The Stellar's own trap, from its paper** (Remes et al. 2024, now in `papers/`): the Velos
  Pro structure, a four-fold 0.76 mm stretch and slots in all four rods at 0.5 mTorr, as
  `stellar-ion-trap` from the same generator. Four-fold symmetry is a change of scale, not an
  aberration: the slot dipole and the stretch octupole vanish to 1e-15, the quadrupole term is
  **0.6966 of ideal** against 0.7062 for r0 = 4.76 mm, the edge is at effective q 0.900-0.905.
  Its scan at the paper's 33 / 67 / 125 / 200 kDa/s at m/z 622 gives **0.19 / 0.14 / 0.15 /
  0.15 u** (48 ions, kernel-density FWHM) against the paper's ~0.35 / 0.5 / 0.7 / 1.0 Th: a
  floor, since an ideal trap with a cold cloud ejects within a few RF cycles and none of the
  instrument's broadenings (a millimeter cloud, amplitude noise, real machining) is in the
  template. Two things a fast scan needs: the ramp must run through the stability edge, and
  ions leaving through a slot with no detector behind it must strike something - both
  templates now carry grounded housing walls, because the domain edge is a boundary condition
  and an ion that crosses it coasts out of the box.

  **The three sections, in a volume - and the prism it needed.** A `prism` is the 2-D polygon
  given a length along an axis, with the same vertex runs, an exact signed distance and first
  crossing; a square prism is a box to 3e-18 m and to the bit in a solve. `linear-ion-trap-3d`
  extrudes the same half-rods into the paper's 12 / 37 / 12 mm sections with a 2 mm-aperture
  lens at each end. The end sections 3 V above the center make a **2.9 V well** that holds a
  300 K ion within **8.7 mm** of the center (17.1 mm with 20 V lenses alone), where the
  excitation is uniform to below 0.001 % and carries 0.17 % of axial component - the paper's
  figure 2 as numbers. **The end offset is common, not quadrupolar**: x up and y down is a
  change of Mathieu a, zero on the axis, and makes no well; the first draft had that.

  **Space charge in the scan found a limit of the method, and the rule behind it was wrong.**
  Forty macroparticles for 4,000 ions along 10 mm of axis and 0.05 mm across it were
  softened at **1.7 mm, thirty-four times the transverse size**, so the force across the
  packet was switched off and the scan came back identical to one with no space charge, to
  the last digit, with nothing said. `spacecharge.softening` now reports the softening
  against the packet's thinnest extent on every direct-sum run. And the softening is now
  set from the packet's **three standard deviations** rather than its RMS radius - the
  spacing of points filling a box goes as the cube root of its volume, and a line's volume
  is not the cube of its length: the radius rule's number to the bit for a ball, an order of
  magnitude smaller for the line, inside the transverse size at about 2,200 macroparticles
  rather than 1.6 million. **With the force on the peak does not move**: 400 macroparticles
  for up to 400,000 ions in a half-millimeter line, scanned at 16,700 u/s in vacuum, shift
  each ion's ejection by a tenth of a unit with no common direction and the median by under
  0.1 u. The cloud size is an input to a run with no gas, and the shift goes as the
  density; a cooled cloud of that population would sit inside about 60 µm, seventy times
  denser. So the 2002 paper's capacity claim needed gas and space charge in one run, which
  was the packet integrator's missing collision hook. Also fixed: the direct-sum path called
  for an arrival peak unguarded, so a space-charge run in which every ion left through the
  rods ended in `INTERNAL_ERROR` - Amendment 15's defect, reintroduced on the other loop.

  **The volume trap scans.** A ramp on a `solve3d` weighs the channels at the phase's two
  ends as a cross-section does, its end state joining the states gathered for the channel
  decomposition so a ramp from zero has its pattern solved. Twelve ions at 16,700 u/s eject
  at effective q **0.8703 against the cross-section's 0.8685** in the same run, and the
  0.2 % is the field: the center section's quadrupole term is **0.8207 of ideal at the
  0.5 mm cell** (0.8109 at 1 mm, converging upward) against the cross-section's 0.8223, and
  the same at the section's middle and a quarter of the way to its end.

  Two corpus examples at the paper's working point (held with the excitation off, ejected
  **Gas and space charge in one run, and a null result with a theorem behind it.** The
  packet integrator takes one collision sampler per macroparticle and lands its shared step
  on the earliest collision anywhere in the packet. A 1 mm slice of the trap's cloud - 240
  macroparticles, 50 µm across - cooled 1.5 ms in 4 mTorr of helium (560 collisions each)
  and scanned at 16,700 u/s with the packet pushing on itself shifts by **-0.001 / +0.001 /
  +0.011 u at 480 / 2,400 / 9,600 ions per millimeter** against the unpushed control, and
  does not broaden; an LTQ's cloud runs at 300-3,000 per millimeter. **The reason is the
  generalized Kohn theorem**: a dipole excitation drives the center of mass, and in a field
  linear in position the center of mass does not feel the mutual force - pair forces cancel
  by the third law. Checked directly: a packet in an ideal RF quadrupole pushed hard enough
  to scatter its members by 18 mm moves its center of mass by **1.8e-14 m**. So a
  space-charge shift of a resonance-ejection peak lives in the anharmonic part of the field
  and in the ejecting ion's view of the cloud it leaves, and in this trap both are under a
  hundredth of a unit. What a cross-section cannot hold is the cloud's axial extent - a
  slice's ends spread along the axis under their own charge where the real trap's end well
  stops them - so the capacity question's remainder is the volume trap's, at days per run.

  Two corpus examples at the paper's working point (held with the excitation off, ejected
  with it on: same RF, same ion, same gas), 39 in all. Details in `docs/device-templates.md`,
  `docs/literature-targets.md` section 2, `docs/validation.md`, `docs/numerics.md`, SPEC.md
  Amendment 37 and item 14.

- **`tims-analyzer` — an ion held still against a moving gas, and the scan that lets it go.**
  The separating tunnel of the Bruker timsTOF, from the published dimensions (Hernandez 2014,
  Ridgeway 2018): 27 segmented ring boards on a 1.725 mm pitch through an 8 mm bore, the ring
  potentials going as the square of position so the axial field is linear in it, and
  nitrogen flowing entrance to exit at 50 m/s. An ion parks where the field's push back
  equals the gas drag, so each mobility has its own place along the tunnel — the elution
  relation `E_e = v_g / K` written as a distance. The register is `docs/literature-targets.md`
  section 6; the write-up is `docs/device-templates.md`.

  **The two questions are asked separately.** Whether the ring stack makes the field its
  potentials imply is geometry: the solved balance point is **21.1036 mm against a closed-form
  21.1169**, 0.06 percent. Whether the density settles where the *solved* field balances the
  gas is physics, asked against that solved point so a discretization error cannot hide in
  it: **21.1041 mm, one micrometer**. Three mobilities park in inverse proportion to 0.17
  percent. The field peaks at **41.2 mm of 46.6**, because the exit element flattens the gradient
  as it is approached, so 88 percent of the metal is analyzer and the widest mobility it
  holds is set by that peak. Two things the geometry taught: the solve's own grounded edge
  reversed the gradient over the last 8 mm until entrance and exit elements at the end
  potentials stood in for the funnels — and their **length** is load-bearing, a tube shorter
  than its bore letting the grounded plane reach down the axis; and the operating point is
  deliberately Hernandez's low-field one (18.6 Td) rather than the commercial 45-150 Td,
  because at the commercial point a low-field mobility is not valid.

  **The elution ramp runs, and it needed the density solver to see time.** A `sequence`
  phase may `ramp` a parameter in a **diffusive** phase now: `DriftDiffusion.Run` takes a
  field *function* and re-samples the coefficients, the stability step and the face operator
  every step (bit-identical to the fixed path when the function returns the same field; a
  reversing field brings the packet back; a *rising* field keeps the step stable, which a
  step chosen at the start would not). Hold 300 µs at 60 V, walk the exit potential to zero
  over 8 ms: the least mobile ion elutes first — TIMS order, opposite to a drift tube — and
  both eluting ions let go about **10 V below the quasi-static `v_g / (K E_peak)`**, because
  the settling time `L²/2KV` is 0.4-0.8 ms against an 8 ms ramp and the packet lags the
  sliding balance. That time constant is confirmed independently: three packets released
  from one point and read after a millisecond sit where `7 mm · exp(−1 ms/τ)` puts them, to
  a twentieth of a millimeter. `run --json` reports `meanArrivalUs`/`arrivalSpreadUs` and
  writes the whole spectrum as `<name>.arrivals.csv`.

  **But 45 of 97,770 ions arrived, and the most mobile ion none.** This stage carries no RF,
  so radial diffusion puts ~3 mm on the density in the five milliseconds before release and
  the bore takes it — 93,000 on rings 11-13, where the packet parks. The machinery, the order
  and the lag are measured; the transmission and the widths are not the instrument's, and
  **RF confinement is the next stage** (SPEC.md item 15): a quadrupolar RF alternating
  between the four segments of each ring, which is not axisymmetric but whose pseudopotential
  is, so it enters the r-z density solve as the collisional well the funnel already measured.

  **Two defects, both producing clean output.** A staged geometry with no drive was given a **placeholder 1 Hz clock** with a
  comment saying nothing read it; the pseudopotential wrapper read it, saw a finite period,
  and cycle-averaged the whole ramp over a one-second cycle — a trap that measurably holds
  let its density drift out at gas speed during the hold, and the leg discarded the wrapper's
  own warnings. And a model declaring `diffusion` whose sequence never left it was routed to
  the plain diffusive path, which reads the field once through the time-free interface — so
  with the refusal lifted the ramp ran **silently ignored**, exit 0 - the sixth sighting of a
  time-varying quantity reached through a time-free interface answering at an arbitrary
  instant; and the leg, once reached, discarded the wrapper's own warnings, the seventh time
  evidence about a computation's quality was dropped at a seam. A third, smaller one: an
  onset read as the first non-empty bin came out at 22 µs, during the hold, because
  Scharfetter-Gummel moves 1e-100 of an ion across the collecting face from the first step;
  an onset is a quantile. All three in `docs/lessons.md`.

- **The TIMS tunnel confines, and four flat segments are 1.27 of a quadrupole.** The real
  tunnel holds ions off the bore with a quadrupolar RF alternating between the four segments
  of each ring (850 kHz, 200 Vpp in Ridgeway's example), the same on every ring. A quadrupole
  is not axisymmetric and cannot be electrodes in the half-plane solve; **its pseudopotential
  is** — the field magnitude depends on radius alone — so the template carries it as the
  analytic `idealQuadrupoleRf` lying *across* the tunnel axis, superposed on the solved DC
  gradient, and the collisional pseudopotential the funnel already measured carries it into
  the density solve. That needed one attribute below the library, `axis` on the analytic RF
  element (schema 0.11): the sixth time a device has asked for a change there and the sixth
  time it was attribute-sized. Default z, so every earlier document computes what it did to
  the bit; a permutation rather than a rotation, so a point on the axis is at zero field to
  the bit.

  **How much of a quadrupole the segments are is solved, not assumed** — the RF is the same
  on every ring, so a cross-section is the right solve for it. Four sectors round the 8 mm
  bore at ±V give a quadrupole term of **1.2577 / 1.2696 / 1.2727** of the hyperbolic ideal
  at 1.0 / 0.5 / 0.25 mm gaps, closing on the square wave's **4/π = 1.2732** with none — a
  square wave's fundamental is larger than the square wave, so flat segments are *more* of a
  quadrupole than hyperbolae at the same voltage. The 12-pole is `(r/r0)^4/3` of it, as the
  series says, and the field magnitude varies round the circle by 0.012 % at the 0.3 mm the
  cloud occupies, which is what licenses the axisymmetric treatment. The template carries
  the 0.5 mm-gap fraction as a `fitted` parameter with a test tying it to the solve.

  **With it on, measured over a 600 µs hold**: the bore takes **0.0000 %** of the density
  against 26.0 % without; the packet center moves 0.4 µm, since the RF has no axial
  component; and the rms radius is **0.3406 mm against 0.3423** for Boltzmann in the
  collisional well — and **0.2805** for the collisionless one. The well is exactly harmonic
  and Scharfetter-Gummel's equilibrium is exactly Boltzmann, so the width is a closed form
  with the engine's suppression factor (0.685 at 2.6 mbar, the damping rate two thirds of
  the drive) in it, and the textbook formula is 21 % wrong — measurably, which is the control.

  **A validity check fired on its proxy.** `rf.quiver-exceeds-mesh` compared the largest
  quiver to the *density* grid's cell, and at the bore the RF sweeps an ion 0.29 mm against
  a 0.125 mm radial cell — a non-suppressible violation on a field that is exact whatever the
  quiver. The check is about the representation of the *oscillating* field, so it now asks
  `OscillatingResolutionLength`: infinite for an analytic drive, the solve cell for a solved
  one, and never the DC gradient's. The funnel warns as before. Two conventions are stated
  as choices: "200 Vpp" read as ±100 V per segment with neighbors in antiphase, and a 0.5 mm
  segment gap the papers do not give.

  **Confined, the scan delivers every ion, and the wall was never moving the peak.** The
  same hold-and-ramp with the RF on: **100,000 of 100,000** arrive for each of three
  mobilities, in TIMS order, at medians within 25 µs of the unconfined survivors' — the bore
  had been selecting ions, not shifting them. First resolving power **R = 11 / 8 / 5** for
  K × 0.75 / 1.0 / 1.5 at 50 m/s of gas and 7.5 V/ms, against the register's law's
  24 / 19 / 14 with a guessed plateau length, the `K^(-3/4)` trend present; Hernandez's
  100-250 is at 1.5-2.6× the gas speed and R goes as v_g. Elution voltage is linear in 1/K
  to 2 percent with a −8.5 V intercept that is the release lag turned into volts, and the
  lag is 0.75-0.9 of the plateau-transit formula. **And a review comment on the elution PR
  was right, and these runs show it in numbers**: the hold phase assembled its operator
  130-253 times for a field that never changed, because the phase-change probe sampled the
  boundary (already the next phase for a staged field) and the instantaneous RF (which
  differs from itself at any two instants). Fixed - inside the phase, on the cycle-averaged
  field, to a tolerance - and now counted per phase in the JSON, so a hold reports one.

  **The scan-rate law is recovered where it should hold and broken where it should not.**
  Six ramps from 4 to 128 ms on the reference ion at 50 m/s: **R = 3.3 / 8.3 / 13.5 / 18.2 /
  22.3 / 25.7**, every ion collected. The law says halving β raises R by 2^(1/4) = 1.19; the
  measured ratio falls 2.52 → 1.63 → 1.35 → 1.23 → 1.15 and closes on it from above. The
  fast-ramp shortfall is the release lag — the exit potential at the peak is 13.1 V at 4 ms
  against the quasi-static 32 V, 30.6 V at 128 ms — so `V/(β Δt)` collapses as `V(t_peak)`
  while the width in time barely moves. **At Ridgeway's gas profile R doubles** (21.6 at
  8 ms, 37.2 at 32 ms - **both 256-interval numbers; the 8 ms one is 24 percent below its
  mesh-converged value and the 32 ms one had no ladder under it until the 32 ms entry near the end of this list**), the profile
  authored as imported velocity and pressure fields from
  the register's own numbers, the parking point moving to 24.92 mm against 25.2 predicted
  by hand from the local gas speed and the `1/n` mobility. The gap to Hernandez's 100-250
  is arithmetic now - his 100-300 ms ramps, his 140 m/s optimum, an accumulation plateau -
  with about 1.5 left in the width's own composition. `mobilityResolvingPower` (V/ΔV off
  the arrivals against the ramped parameter) is a Class B figure of merit, and every
  diffusive figure takes the sequenced path for a sequenced model. **And the mesh bias is
  not uniform along the sweep, which is what makes the sweep's own slope untrustworthy.**
  Doubling the mesh moves R by **16.9 percent at 8 ms and 0.8 percent at 128 ms** on this
  profile: a coarse mesh adds roughly the same numerical width to both, and the long-ramp
  packet is ten times wider, so the inflation is 69 percent of the variance at one end and
  2.7 at the other. The exponent over 8 to 128 ms therefore reads **0.306 at 256 intervals,
  0.252 at 512 and 0.215 extrapolated**, against the law's 0.250 - so the agreement at 512
  is two unequal errors canceling. A 1024 rung at 128 ms was costed and not run: 14.29
  hours at 512, about fourfold that at 1024, for a further 0.31 percent. **The
  simulated window is separate from the declared ramp and may be stopped past the peak**,
  which halves the 8 ms rung's step count and reproduces its spectrum to every printed
  digit. Details in `docs/device-templates.md`.

- **`tims-front-end` — the funnel and the gate, and the fringe a bounded field needed.**
  Hernandez's 50 mm entrance funnel (26 to 8 mm, sixteen plates on a 3.1 mm pitch, the RF
  alternating plate to plate, a 25 V DC drop) and an entrance gate in front of the analyzer,
  with his fill / trap / ramp as phases. A 2 mm-wide packet released 40 mm up the funnel:
  **99.993 percent survives with the funnel RF on against 65.28 with it off** — the rest on
  the last three plates and the gate, every loss named — and it parks at **21.09 mm at a mean
  radius of 0.29 mm**, which are the analyzer template's own balance point and its own
  confined radius. That coincidence is what makes the delivery figure mean something.

  **The first version stopped 42 percent of it two millimeters short of the tunnel, and a
  steeper funnel gradient made that worse** (54 percent at 50 V of drop, 71 at 100 V) — the
  signature of a barrier rather than of a push too weak. Not the instrument: the tunnel's RF
  is an analytic element bounded to the tunnel, and a region's edge was a step, so an ion
  arriving at radius r met the whole pseudopotential well at once with nothing to squeeze it
  inward first. A real ring's field decays over about a bore radius, and across that fringe
  the radial gradient acts before the axial one bites. Schema **0.12** adds `fringe` to a
  region: a linear rise from nothing at the face to full strength that far inside, the
  potential continuous, the field the gradient of the fringed potential (checked by central
  differences), and **no fringe bit-identical** to what a bounded element was. The
  region-step warning gives way to a note that a fringe is a declared shape, not a solved
  one. **A boundary the model has and the instrument does not is a force the instrument does
  not have** — `docs/lessons.md`.

  **The gate gates, and what it holds back it loses**: at 30 V nothing enters the tunnel and
  the whole packet, pressed against the gate by the gas and the funnel's gradient, ends on
  the last plate — which is why the instrument also diverts the beam with a deflector plate
  during the trap. A gate alone is a beam dump.

  **Left open, and it points at an optimization.** The whole sequence end to end did not
  finish — 4.75 CPU-hours at 512 x 64 over 18 ms, then 40 minutes at 256 x 32 over 12 ms. A
  ramped diffusive phase re-assembles its operator every step, and here every assembly samples
  the **solved** funnel RF at sixteen instants per node for its cycle mean and mean square,
  which is sixteen bicubic interpolations per node per step; the analyzer's own ramps are cheap
  because their RF is analytic. **But the ramp moves only DC** - `exitPotential` moves and the
  RF amplitudes do not - so the mean-square field, the expensive half, is the same at every
  step. **That cache is now built, and the measurement both corrected the arithmetic and
  refused to pay here.** "About a sixteenth" was half right: the direct term *is* the cycle
  mean of the potential, so what the cache removes is every field evaluation and no potential
  evaluation - **2.72x** on total evaluations and 3.7x of wall clock on an analytic drive. On
  a synthetic DC ramp it works exactly as intended: 9,609,600 field evaluations become
  490,208, **0 of 2,145 density nodes differ**, the collected count is equal to the last
  digit, and the well rebuilds once in sixteen steps.

  **On the shipped analyzer it rebuilds 30 of 30 and saves nothing.** The well genuinely
  moves **1.8e-5** between successive instants of the ramped field - deterministically, over
  exactly one drive period - so the sixteen-probe guard correctly throws the cache away every
  step. The obvious explanation is refuted by its own control: the ramp advancing inside the
  averaging window predicts that a slower ramp gives less, and a hundredfold slower ramp gave
  **3.6e-5, larger**. It scales as 1/amplitude instead - 7.0e-5 / 1.8e-5 / 1.2e-6 at 25 / 100
  / 400 V - the signature of an additive contamination cross-multiplied with the drive.

  **And the jitter was the ramp too.** The covariance carries the RF phase the averaging
  window opens at - `2cov = (A r T/N)[-cos(phi0) + cot(pi/N) sin(phi0)]`, because
  `sum s cos(2 pi s/N) = -N/2` while `sum s sin(2 pi s/N) = -(N/2) cot(pi/N)`, five times
  larger at N = 16 - and a diffusive step is set by a stability limit, so every assembly opens
  somewhere else in the cycle. The closed form for the swing predicts the measured 1.8e-5 as
  **1.94e-5**.

  **Fixed by holding the operating point, which is what a pseudopotential is defined at.**
  `AtOperatingPoint(t)` holds non-oscillatory time dependence and leaves the drive
  oscillating, defaulting to `this` so an unsequenced model is untouched by construction. On
  the shipped analyzer the well's movement across a cycle falls from **3.15e-6 to 6.53e-14**,
  with the unfrozen path in the same run as the control. Both halves of the operating point
  are held - stage and ramp fraction - so a window straddling a phase boundary no longer
  averages two operating points either, which changes a *held* sequenced run as well as a
  ramped one. 1,346 tests pass.

  Three things worth keeping. **Two obvious alternatives are rejected by arithmetic** rather
  than by building them: sampling the cycle more finely does not converge it away, since
  `cot(pi/N) -> N/pi` and the swing tends to `4rT/(pi A)` independent of N, and detrending the
  window instead of de-meaning it removes `6/(N^2-1)` of the well - 2.4 percent at N = 16.
  **The guarding test passed and never exercised it**, because its harness builds a fresh
  field per instant and so was holding the operating point by hand: it asserted the intended
  design rather than the implementation, which is why it said "rebuilds once" while the
  shipped analyzer said thirty of thirty. And **both recorded controls measured a quantity the
  hypothesis predicted no change in** - one a step-to-step difference, the other my own
  sampling at whole drive periods, which pins the phase and is stroboscopic.

  **And the cost is now decomposed, so the study is affordable.** Measured on a probe that is
  the shipped model with every phase scaled to a thousandth - the step is set by the field and
  the mesh, not by the window, so step count scales with duration and the solve is a one-off:
  **199 s as found, 26 s with the cycle mean in closed form, 15 s with the coefficient sweep
  across cores**, which is 55 hours down to about **4**. Cross-checked at 1 %: 1,842 s measured
  against 1,990 predicted, and ten times the assemblies. The answer moved 1.2e-15 across the
  whole of it.

  **The cycle mean needed no samples.** `DirectPotentialAt` evaluated the composite potential at
  sixteen instants per density node every step; a solved field's potential is linear in its
  channel weights, so the window mean is `sum_k mean(w_k) phi_k(x)` - one evaluation per channel
  and no time sampling, with `RfWaveform.Mean` in closed form. **7.7x**, guarded on every drive
  completing a whole number of cycles in the window and falling back to sampling where it
  cannot. It corrects a claim recorded above: the direct term needing "its sixteen samples
  whatever the ramp moves" is true of the composite and false of the parts.

  **The coefficient sweep threads 5x and the Gauss-Seidel sweep 1.09x**, on the same nodes,
  three runs each - so the second was rejected rather than kept. **The memory-bandwidth ceiling
  is a property of a loop, not of a subsystem**: bicubic superpositions are compute-bound and
  cache-resident, a Gauss-Seidel cell is a few flops against several array touches plus an
  integer division per face. Bit-identical either way, since nothing is summed across nodes, and
  verified by forcing the threshold to 1 so every diffusive test takes the parallel path.

  **What is left is the step count.** 56 ns a step where the diffusion limit allows 1.26e-4 s -
  a factor of 2,236, the drift limit binding - so the window is ~142,000 steps whatever the
  per-step cost. The implicit scheme gains against the diffusion limit and buys nothing here.
  **And `einzel estimate` says 8 s against 197,000**, four orders low, with its basis line
  stating why in prose: the drift limit needs a field the estimate has not solved. A runtime
  pilot of a few microseconds would return the real step; the estimate already measures its
  solve and flight rates that way. Not built.

  The study's own question stays open:
  whether the arrival width is the analyzer's own or whether the delivery leaves an axial
  spread the ramp then reads as mobility. Not carried: a deflector plate, a continuous fill,
  the funnel's own higher-pressure gas, an exit funnel. Details in
  `docs/device-templates.md`.

- **Several ion populations at once, and the one thing that couples them.** A model may
  declare `species` in place of `ion` (schema **0.13**), each entry carrying its own
  mass-to-charge, charge number, mobility and population, and a diffusive run steps them all
  through one field. **Every coefficient a species needs is its own** — mobility sets its
  drift, charge and gas temperature set its diffusion through the Einstein relation, charge
  sets its Scharfetter–Gummel thermal voltage, and in a driven structure mass and
  momentum-transfer rate set the well it feels. If the field were its own too, N species would
  be N independent runs. They are coupled by **exactly one quantity, the potential their total
  charge raises**, which no sequence of separate runs computes.

  | | |
  | --- | --- |
  | one species through the mixture path vs `DriftDiffusion.Run` | **0 of 8385 nodes differ**, same steps, population equal to 17 digits |
  | two mobilities parking vs `v_gas / (K·slope)` | 3.19 vs 3.19 mm, 6.38 vs 6.38; **position ratio 2.000 against a mobility ratio of 2.000** |
  | a second population, mean field **off** | **0 of 4257 nodes** of the first differ |
  | the same, **on** | first displaced **−91.6 µm**, away from its neighbor |
  | equal and opposite polarities | **exactly 0 V and 0 C** against 0.652 V alone |
  | the shared step | set by the quicker species, **10.0×** shorter than the sluggish one needed |

  **Three of those are controls and they carry the weight.** Bit-equality against the
  single-species path is what keeps the two from drifting; the numerics are literally the same
  functions and only the loop is new. A second population being *unfelt* with the mean field
  off says the field is the **only** coupling — a run that merely differs proves something
  changed. Exact cancellation says the source is a **signed** sum: an implementation that
  solved each species and added the potentials would land *near* zero with solver round-off
  rather than *on* it.

  **`"spaceCharge": "meanField"` is the diffusive mode's method**, wired to both diffusive
  paths through one shared helper — `q·n` on the tracked grid, one Poisson solve, added per
  node so drift, the SG exponent and the stability limit all come from one field. Conductors
  screen it exactly. Reported per phase in a sequence, **absent rather than zero** where none
  was asked for. A method that cannot act is refused rather than ignored, both ways round.

  **The step is shared and has to be** — a mutual field between densities at different times is
  not a field between anything, the same argument `PacketIntegrator` makes in the discrete
  case. **What goes wrong without it is not what the textbook says**: an overlong explicit
  Scharfetter–Gummel step here does not go negative, it **creates ions** — 1.0376% more than
  were launched, with the lowest density anywhere still exactly zero. My positivity test passed
  with the bug restored; the conservation test kills it.

  **A driven mixture needs one well per species.** The pseudopotential is built from charge,
  mass and momentum-transfer rate, so one RF structure is worth **30.55 V to m/z 200 and
  3.055 V to m/z 2000** at the same point — a factor of 10.0, exactly 1/m, and the mechanism by
  which a driven guide is mass-selective at all. A shared one is refused by name.

  **Every way of saying it twice is refused**: `ion` beside `species`, `transport.mobility`
  beside `species`, a cloud population beside species populations, a list of one, and a
  trajectory-only run. `einzel schema` carries the lot **by reflection with no schema edit**.

  **And the well cache stopped being gated on the ramped path.** It was built only when the
  field was a function of time — true when written, false the moment the density's own charge
  started forcing re-samples. A self-field re-sample leaves the *applied* field untouched, so
  the well is unchanged by construction, and rebuilding it at sixteen samples a node over the
  whole grid per species per refresh was the dominant cost of a driven mean-field run.
  Verified to change no answer against 259 transport and 27 corpus tests.

  **Also fixed, and it is the fourth time**: the terminal decided whether to print a flight
  time by listing the modes that have none (`Diffusion is null`, then `&& Sequence is null`).
  It asks `run.HasFlightTime` now, a **required** member set at each of four construction sites
  with its reason, so a fifth kind of run fails to compile until somebody decides which it is.
  SPEC.md Amendment 41; details in `docs/model-format.md`, `docs/pressure.md`, `docs/lessons.md`.

- **The tandem TIMS tunnel holds about 10^7 ions, which is the published figure by another
  route.** Two populations of m/z 622 differing only in mobility, held together in the storage
  region for 2.5 ms with and without their own charge:

  | launched | held, charge off | held, charge on | width | gap |
  | --- | --- | --- | --- | --- |
  | 10^5 | 8.07e4 | 8.07e4 | 0.65 → 0.91 mm | 6.30 → 6.36 mm |
  | 10^7 | 8.07e6 | 7.51e6 | 0.65 → 2.31 mm | 6.30 → 8.43 mm |
  | 10^8 | 8.07e7 | **1.39e7** | 0.65 → 2.56 mm | 6.30 → 9.04 mm |

  **Launching ten times more than 10^7 holds only 1.8 times more** — the tunnel stops
  accepting between **8e6 and 1.4e7**, the top of Silveira's stated 10^6 to 10^7, which they
  reached by bounding a free-space line charge that neglects the electrodes entirely. The
  uncharged column is the control: with no charge the tunnel holds the same 81 percent at
  every population, so what saturates is the charge and not the geometry. Where that 19
  percent goes is **not established** and is recorded as not established.

  **The degradation has a shape a designer could misread**: the charge pushes the populations
  *further apart* (6.3 → 9.0 mm) and the separation still gets worse, because the peaks widen
  faster than their centers move. And broadening starts far below the capacity — 1.4× at 10^5
  ions — which does not contradict the published estimate because the two are about different
  quantities: theirs is the packet's field against the analyzing field, of order a percent,
  while what sets a *held* packet's width is its own potential against kT/q. Measured: **0.105
  V = 4.1x thermal** at 10^5, 1.783 V = 69x at 10^7, 2.519 V = 97x at 10^8. Already four times
  the energy that would otherwise set the width, at the lowest population tried.

  **Two things it is not, both recorded with the measurement.** Its ratio is spatial — gap
  over width in millimeters, at equilibrium, with no elution ramp — so it is one to two orders
  below a published resolving power by construction and must never be set beside one. And its
  ion counts are not comparable with theirs without converting to charge per unit length:
  their reference spreads 10^6 over 23 mm, these packets sit in under a millimeter, so the
  10^5 row is **0.29x** their line density rather than a hundredth of it.

  **Cost**: 14 minutes for six configurations; an uncharged one is 30 s against a mean-field
  one at 220-330. The geometry is solved **once** for the study — re-solving 55 rings and two
  funnels per configuration ran over an hour without reaching its first line of output.

- **The published TIMS space-charge estimate reproduces, and my prediction about it was
  wrong.** Silveira's Eq. 4 for a million charges on a 23 mm line gives 61.68 V/m at 2 mm,
  matching their quoted "roughly 0.6 V/cm"; the solver gives **62.28 V/m in the real 4 mm
  bore, 1.010 of theirs**. I predicted the bore would screen that and make their free-space
  estimate conservative by a computable factor. **It does not screen it at all** — moving the
  wall from 4 to 32 mm moves the field at 2 mm by **1.4%**, monotonically, while moving the
  potential at that very same node by **3.07× against 3.12× predicted** from the closed form.

  **Gauss's law is why, and it means their neglect of the electrodes is not an approximation
  for this quantity.** Induced charge on an axisymmetric bore sits at larger radius than the
  point being read, and a cylindrical shell contributes exactly nothing inside itself. Which
  boundary condition applies is not a free choice: made no-flux instead of grounded — a mirror
  rather than a wall — the same bore takes **31%** out of the field, because a mirror images
  the line charge and an image is not a shell. My first wall study also reported a
  *non-monotone* approach that read as physics and was my own grid: at a fixed interval count
  the cells coarsen as the domain grows.

- **`einzel report`, and the two defects reading a result document found.** An account of a
  project's runs that a person can read: one self-contained HTML page - per run, the model and
  its hash, the engine and solver-behavior versions, the numbers with their units and
  intervals, the warnings by severity, what it wrote - with `--json` carrying the same account
  so AGT-2 holds. **Every input existed and nothing rendered them**, so following a stretch of
  engine work meant reading terminal scrollback or a git log.

  **A view, not a recorder, and that is now a property rather than a claim.** PRJ-4 puts the
  durable record in the model document and its history, with `results/` regenerable; the report
  reads what is already there and holds no state. Two tests hold it: nothing is added to
  `results/`, and two reports over the same runs are the same page but for the instant each was
  rendered at - **a recorder passes the first and fails the second**. Drift comes from `einzel
  verify` rather than a second implementation of a distinction that took thought to get right.

  **It is the first thing here that ever read a result document back** - `verify` walks
  manifests and never opens one, `test` re-flies the model - so a producer with no consumer had
  been unchecked however many tests it had. Both defects it found had been true of every run
  this project has stored:

  - **The sequenced run path wrote a manifest and no result.** Three of the four run paths
    stored one; that path stored provenance and no answer, and it is the path every TIMS study
    takes, so the runs whose answers were missing were the ones most worth reading. Found on a
    real project holding four manifests and no results. The recurring "capability wired into
    N-1 of N paths" shape - found by *writing the consumer* rather than by a failing test.
    It was also the one path storing **absolute** artifact paths, so its manifest named files
    by where they sat on the machine that wrote them.
  - **A result document did not read back into the record that wrote it.** The emittance fields
    are `required double?` - this surface's way of saying the construction site must decide and
    the answer may be nothing - and `WhenWritingNull` omits a null on the way out while C#'s
    `required` demands it on the way in. So a document was unreadable exactly when a value was
    *absent*, which is a trap or a run where nothing arrived: PRJ-3's "regenerate and compare"
    was impossible for every such run, and nothing said so because **writing succeeded**.

    **And my first fix was the wrong one of the two, caught by a test written months earlier.**
    Writing every required property including its nulls round-trips just as well - and changed
    the published document for every ensemble run, against this surface's own recorded policy
    that an undefined measurement is *absent*, with a test spelling out that "a consumer
    distinguishes 'no orientation' from 'zero' by the key not being there". Both fixes satisfy
    the rule as I had written it, and one breaks something else, so **the rule as written was
    underdetermined**. The precise version is which requirement is which: absence of
    `required int Launched` is a malformed document, absence of `required double?
    EmittanceMmMrad` is the encoding of *no value* - so it is fixed on the **reading** side and
    the document does not change at all. Type level rather than per property, because the next
    `required` nullable would be declared without an attribute and go unnoticed until something
    read it back.

  **The test for the second had to straddle the switch.** A packet that arrives writes every
  field and round-trips fine, so the four-path test cannot see it at all; the discriminating
  case is a run whose ensemble measured *nothing*. Same rule this project has recorded three
  times for dimensionless numbers, met here on an absence.

  **And I made the same defect I had just written the command to expose.** `results/` holds
  *two* kinds of answer - a run writes `X.result.json` beside its manifest and a **study**
  writes `X.json` - and the first version looked for the first only, so every sweep, scan,
  optimization and boundary search in a project was reported as a run that had stored
  nothing, loudest on the projects with the most work in them. What would have caught it is
  enumerating the *writers* into `results/`; I enumerated the run paths I was already
  reading. Fixed by a rule rather than a list of kinds - **the answer sits beside the
  manifest under the manifest's own stem** - and the three empty states are now separate
  fields, because "nothing was stored", "a study's answer is there and this page does not
  draw it" and "a document is there and this build cannot load it" each call for something
  different from the reader.

  **And two presentation defects of my own, both "plausible wrong value".** A fraction was
  scaled to a percentage and its interval was not - one quantity in two units side by side,
  which is the ambiguity §9 refuses a model document for - reporting a transmission a hundred
  times small and reading as exactly what a trap reports. And the hatched band that marks a
  tainted result was keyed on `IsSuppressible`, false for everything above advisory, so the
  mark that exists for the one class GRD-3 says must never be skimmed landed on a note about a
  convergence floor and on almost every warning there is. **A mark on everything marks
  nothing** - the same teaching GRD-3 warns about, from the other direction. Four severities,
  four levels, the hatch for `ValidityViolation` alone. Also: `F2` turns a 99.9976 %
  transmission into `100.00 %`, which claims every ion arrived when 0.24 of ten thousand did
  not, so the format widens only where rounding would land on nothing or everything without
  being there. Details in `docs/cli.md`, `docs/lessons.md`, SPEC.md Amendment 43.

- **The TIMS analyzer's resolution floor is a closed form, and the mobility cancels out of
  it.** The front-end study's open question was whether the arrival width is the analyzer's
  own or whether the delivery leaves an axial spread the ramp reads as mobility. Answered -
  and the closed form came first, on paper, before any run.

  Near the balance point the net axial drift is linear in displacement, so the stationary
  state of drift against diffusion is a Gaussian with `sigma_z^2 = D/(K|dE/dx|)`, and the
  **Einstein relation cancels the mobility**: `sigma_z^2 = (kT/q)/|dE/dx|`. So the floor
  depends on the gas temperature and the axial field gradient and on **nothing else** - not
  the ion, not the gas speed, not the pressure. Those set *where* a mobility parks, which is
  what separates species; they do not set how wide either one is. The knobs that narrow a
  packet are a steeper gradient and a colder gas, which this project had not identified.

  | | \|dE/dx\| at the parking point | sigma_z |
  | --- | --- | --- |
  | nominal `2V/L^2` | 55,319 V/m^2 | 0.6836 mm |
  | **solved field, differenced off the exported potential** | **50,667**, 0.916 of nominal | **0.7143 mm** |
  | **measured, parked** | - | **0.7119 mm** |

  **0.34 % once the gradient comes from the solved field**, and the 8 % shortfall is the exit
  element flattening the gradient - already recorded as the field peaking at 41.2 mm of 46.6.
  The mirror's four-penetration-depth rule again: the formula is right and the number fed into
  it is not. Two free checks: the solved axial field at the parking point is **-1170.03 V/m**
  against `v_gas/K` = 1168.2 (**0.16 %**, the elution relation confirmed with no ion
  involved), and the width is **mesh-independent** - 0.7119 mm at both a 0.47 mm and a 0.23 mm
  cell, identical to four decimals, because Scharfetter-Gummel's zero-flux state *is* the
  Boltzmann factor. The **radial** width does move with the mesh (0.2043 to 0.1643 mm), which
  is the control that makes the axial claim mean something.

  **And the answer to the question is the trap duration rather than the delivery.** A matched
  pair differing in one parameter - where the packet is released - both stopped at the end of
  the trap, because the width the ramp reads is the width the packet has when the ramp starts:

  | at the end of the trap | axial sigma | radial |
  | --- | --- | --- |
  | delivered, 40 mm up the funnel | **1.7057 mm** | 0.6541 mm |
  | parked at the balance point | **0.7118 mm** | 0.1643 mm |

  2.4x wider - but the parked packet is **settled** (0.7119 then 0.7118, so it has forgotten
  its 2 mm launch) and the delivered one is **still narrowing** (1.9318 then 1.7057). So
  delivery does not imprint a width; the delivered packet arrives wide and has not finished
  relaxing in the 300 us the shipped sequence gives it. Prediction on record for the run that
  was killed before it landed: the variance relaxes with `1/(2K|E'|)` = 231 us and the
  delivered packet implies 1019 us, **4.4x slower**, which is either a tail dominating a
  second moment (sharp with a shoulder, not broad) or the linearization failing over a
  +-2 mm packet.

  **`MobilityBalanceWidthTests` pins the closed form**, exact to every printed digit on an
  analytic linear field, mesh-independent to 0.00 um across a fourfold refinement, with the
  mobility canceling measured as a width ratio of **1.00000**. **And running the mutations
  refuted the test's own comment**: I wrote that a broken drift-to-diffusion ratio would move
  the width with the mobility. It does not - `D` x 1.44 moves the *parking point* by 1/1.44
  and leaves the width alone, while `kT` in the flux x 1.44 moves the width by sqrt(1.44).
  The equilibrium is `exp(-q phi/kT)`, which contains `kT` and not `D`, so **the parking
  point is the Einstein check and the width is the Boltzmann check** and I had them
  backwards. The mesh-independence test passes under both mutations, reporting a consistent
  and absolutely wrong 1.2000 mm at every mesh.

  **The per-phase packet width now reaches the report**, which is what made any of this
  askable - `DensityField.Spread()` has existed since the diffusive mode was built and the
  sequenced phase record carried only the centroid, the recurring "a thing the mode computed
  that nothing downstream could see" shape. One field on **both** sides of a conversion, since
  SEQ-1's own subject is that position is the one thing both descriptions carry.

  **And the full sequence has now failed to finish three times** - 4.75 CPU-hours, then 40
  minutes, then 7.6 wall-hours against a 4.17 h estimate before a Windows update rebooted the
  machine - **with no output on any attempt**, so whether the estimate is low or the run does
  not terminate has never been observed. Two rules in `docs/lessons.md`: a run measured in
  hours must emit something before it ends, and **ask which phase the number lives in before
  paying for the whole pipeline** - the matched pair cost 39 and 122 minutes and removed a
  second claim (that the ramp is modeled right) from the answer. Details in
  `docs/device-templates.md`, `docs/literature-targets.md` section 6, `docs/lessons.md`.

- **A run measured in hours now says where it is, and the width's relaxation time is measured
  to one percent.** Two things, and the first is what made the second cheap.

  **A sequenced run reaches the report as a timeline rather than as five scalars.** The
  per-phase packet width had been added to the result document the day before - because a
  TIMS study's open question is *how wide is the packet when the ramp starts* - and
  `einzel report`'s sequenced arm yielded phases, conversions, ions arrived, mean arrival and
  arrival spread: every property of the whole run, and not the one quantity the study was
  about. Computed by the solver, carried through the document, absent from the surface a
  person reads. **The same shape the report command exists to expose, in code a day old.**

  A table rather than more rows, because a flat name and value has nowhere to put the instant
  a number belongs to. That makes it a measuring instrument with no new capability at all:
  **split a hold into phases of identical settings and the table is a relaxation curve**, one
  row per boundary. A diffusive phase's trajectory count is **absent** rather than zero, since
  a density is not a count of anything and a zero beside a population of ten thousand reads as
  an instrument that lost everything - RND-8's argument met on a number instead of a drawing.
  One rendering, shared with a checkpoint's, so a killed run's phase cannot be described
  differently from a finished one's.

  **Measured that way: `tau = 1/(2K|E'|)` = 231 us, against 230.2 / 231.6 / 233.1 / 234.5 us**
  over intervals of 100, 200, 400 and 800 us. A packet released 2 mm wide comes down through
  1.6662, 1.4059, 1.0613, 0.7861, 0.7143, 0.7117 to 0.7117 mm and stays - so the equilibrium
  the closed form predicts is reached from four times that width, and the excess over it decays
  as a plain exponential at the predicted rate across four octaves. Every hold assembled its
  operator **once**, which is the held-phase fix doing what it was for.

  **And it refutes one of the two explanations on record for the delivered packet's 4.4x
  slower relaxation.** The candidates were a tail dominating a second moment or the
  linearization failing over a packet several millimeters wide. **It is not the width**: the
  parked packet's first interval is measured at sigma = 1.67 mm - plus or minus five
  millimeters at three sigma, more than twice the span the objection was about - and relaxes at
  230 us there, the predicted rate, from the widest point on the curve. What is left is the
  delivered packet's own shape, and the reading for a spectrum is *sharp with a shoulder*
  rather than broad.

  **The second thing is the engineering gap the night exposed. A run measured in hours emitted
  nothing before it ended.** The TIMS front-end sequence failed to complete three times -
  4.75 CPU-hours, then 40 minutes, then 7.6 wall-hours against a 4.17 hour estimate before a
  Windows update rebooted the machine - and **nothing was observed on any attempt**, so whether
  the estimate was low or the run does not terminate was never asked. GRD-8 gates on cost
  *before* the work, so the platform will say a run is going to take four hours and then go
  silent for four hours. SPEC.md Amendment 44.

  `einzel run --progress <seconds>`, **thirty seconds by default**, writes
  `results/<name>.progress.json` and one line per interval on stderr (CLI-2 - progress is a
  diagnostic, so `--json` still gets a clean stdout). The default is the decision rather than
  the plumbing: **a flag somebody has to remember is a flag that is not set on the run that
  gets killed.** The file is **removed when the run writes its answer**, so finding one means
  the run did not finish - which needs no timestamp comparison to read - and it is written
  through a temporary file and moved into place, so a process killed mid-write leaves the
  previous checkpoint rather than a broken one. A failed write is announced once and
  swallowed: a full disk must not end an eight-hour run at hour seven.

  **A finished phase is written whether or not the interval has come round**, because that is
  the state a killed run should be found in - a study that splits a hold into phases has most
  of its answer in the phases that completed, and before this they went with the process.

  **Watching does not change the answer, and that is the claim that could have failed
  quietly.** The observer is handed the solver's own live density buffer rather than a copy,
  which is what makes reporting cheap enough to do at all, and *which* steps report is set by
  the wall clock - so if the answer depended on being watched it would not even be
  reproducible. Two runs of one seeded model, one silent and one reporting every step, are
  asserted equal to the last digit; the mutation that adds `1e-9` to one cell from inside the
  observer fails that test and nothing else. The hot-path cost is one call per step asking
  whether a report is wanted; the centroid and the width are full grid passes and are computed
  only when it is.

  **A projection from total elapsed time is a projection of the solve.** The first version
  divided wall clock by the fraction of the phase simulated, which charges the one-off solve to
  every remaining microsecond: **82 minutes against an actual 23** on the shipped analyzer, and
  17,576 minutes on the very first report, where one step had been taken. Measured between
  reports instead, it held at 23 minutes across three consecutive reports. The same correction
  `einzel estimate` made when it started excluding process start: **a rate measured over a
  window containing a fixed cost is not a rate.** And with that fixed, **the solve became the
  longest silent stretch** - minutes on a sixteen-plate funnel and a twenty-seven-ring analyzer
  - so it is announced before it starts rather than after.

  **The checkpoint was very nearly written with nothing reading it**, which would have been
  the third instance in three days of the defect this report command exists to expose. A run
  that did not finish leaves a `.progress.json` and no result, and the report would have said
  only that "its answer is nowhere" - true, and it discards the phases that did finish. It now
  reads the checkpoint, says how far the run got, and gives an interrupted run **its own state
  on the page**, because it calls for something different from every other: not "nothing to
  do", not "re-run it", not "run it again to store an answer", but give it longer, or a coarser
  mesh, or a machine nobody is going to reboot. The rule, in `docs/lessons.md`: both report
  defects were found by enumerating the *writers* into `results/` rather than its readers, so
  **after adding a producer, ask what reads it, and answer by enumerating consumers rather than
  by recalling one.**

- **The front-end sequence runs end to end, and what stopped it was a cache checking its own
  premise.** Four attempts had produced no output at all - 4.75 CPU-hours, then 40 minutes, then
  7.6 wall-hours ended by a reboot, then 928 s at the 619th step of an 8 ms ramp projecting to
  nine hours. The whole 18.3 ms of fill, trap and ramp now takes **905 seconds** at 256 x 32.

  **The cost was one line.** The ponderomotive well is the cycle mean square of the
  *oscillating* field, so a DC ramp cannot change it - and `PonderomotiveWellCache` decided
  every fourth step that it had, rebuilt a six-second well, and would have done so about
  **17,000 times** across the ramp. Twenty-eight hours of establishing that nothing had moved.

  **What moves is round-off, and the tolerance sat below it.** The well is a mean square taken
  after removing the mean, and the mean here is a DC field the ramp walks from 60 V to zero, so
  the noise floor of that subtraction is proportional to a quantity that changes by everything
  while the well changes by nothing: about **2.5e-13 of the deepest well per step**, which
  crosses 1e-12 in four steps and then does so forever. The bar is 1e-9 now - on a 30 V well
  that admits 3e-8 V against a thermal `kT/q` of 0.026 V - and the probe visits **one lattice
  node per call** rather than all sixteen, so the other half of a ramped step is spread across
  sixteen of them. `docs/device-templates.md` had recorded a deliberate decision *not* to loosen
  the bar while the variation was unexplained, which was right; what changed is that it is
  explained. Bit-identical: 16 rebuilds became 1 and sigma_z is the same to all six printed
  digits, pinned from both sides by a test requiring 1e-11 to be held and 1e-5 to be caught.

  **And the finding is that it elutes, with a resolving power - my two earlier accounts of
  this were both wrong.** Re-measured on one build, every configuration elutes. The delivered
  packet collects **99,666.7 of 99,954** ions, mean 15,480.750 us, sigma 156.344, peak
  elution potential **21.1843 V**, **R = 7.674** - against the analyzer alone at 8, so the
  funnel and gate cost about four percent and the delivery costs nothing measurable. Those
  are the figures after PR #37, which moved the template's density grid onto the detector
  plane it had been collecting three millimeters short of; before it they were 20.9878 V and
  7.481. **The parked packet's equilibrium width is 0.7118 mm on both sides of that move**,
  which is the control the closed form predicts, since it carries only the gas temperature
  and the axial gradient.

  **Which answers the template's standing question.** A delivered packet and one seeded at the
  balance point enter the ramp **1.88x** apart in width (sigma_z 1.3404 against 0.7118 mm) and
  elute at **identical profiles** - same peak bin, same half-maximum width, same R to every
  printed digit - their weighted means agreeing to eight significant figures. The arrival width is
  the **analyzer's own**: the packet re-equilibrates to `sigma_z^2 = (kT/q)/|dE/dx|` before
  release, and that formula contains nothing about where the packet came from. Two ramps
  beginning 9.7 ms apart land on the same potential to five figures; a *stepped* release is
  **12 percent wider** (sigma 178.0 / 179.9 against 159.16), so the release program reaches
  the width where the history does not.

  **The frozen result is unexplained and unreproducible, and the leading hypothesis was
  refuted by its own control.** An earlier run collected 7.74e-245 ions. Excluded: the ramp
  spelling, the delivery, the late start, a stale operator - and the **ponderomotive well
  cache**, which was the obvious suspect since that commit is the only one between the two
  engines touching a physics file. Reverting `PonderomotiveWellCache.cs` on the current build
  gives **10,794 well rebuilds against 1 and the same answer to 13 significant figures**. So
  the cache is excluded and its bit-identical claim is now measured on the front end rather
  than on the analyzer alone. **And its provenance is gone by my own hand**: `results/` is
  keyed by stem, so each re-run overwrote the manifest carrying the model hash that would have
  said whether the document itself had changed.

  **A sequence whose phases all name a mode the model does not was flown in the model's, and the
  timeline ignored outright.** `ChangesTransportMode` asks whether two *adjacent* phases differ
  and needs at least two phases to ask it, so a single diffusive phase on a model declaring
  `trajectory` - or a sequence every phase of which says `diffusion` on such a model - is not a
  change by that reading, and the fork sent it down the trajectory path: the model asked for a
  density and got a single-ion flight, **exit 0**, with nothing saying the sequence had been
  skipped. The eighth sighting of one shape here and the second on this fork - a question
  answered by a proxy that stops being equivalent when the set of cases grows. The validator
  already asked the right question, and its own note says why; `CompiledModel.Modes` gathers
  every mode the run uses and `NeedsSequencedTransport` routes on it.

  **`--vtu` on a sequenced run wrote no density**, so a packet that crossed into the diffusive
  description could be summarized into a centroid and a width and looked at in no other form -
  the state the wholly diffusive path was in before RND-8's argument was answered for it, and
  the same "wired into N-1 of N paths" shape as this path lacking a result document and storing
  absolute artifact paths. The control is what makes it a statement: a sequence ending as
  trajectories has *no* density, which is a different fact from an empty one, so the same flag
  must write nothing there.

  **And my own export dropped the evidence at the seam, which is what the file exists to
  carry.** It gathered the run's warnings by hand from two of the three lists that hold them, so
  the field's caveats traveled nowhere - and the note saying a sequenced run has no flight time
  is constructed inside the result's own envelope a hundred lines *below* the export, so the
  volume came out with an **empty caveat block on a run that had earned one**. GRD-2's whole
  subject, on the artifact it is most about: a `.vti` is the thing most likely to be opened by
  somebody who never saw the envelope it came from. One list built above both readers now, with
  the severity on each line, and the mutation back to the hand-gathered version fails that test
  and nothing else.

- **The viewport is filled by a run that is still going, which is the capability a long run
  was missing.** `IDensityProgress` has carried the solver's live density buffers since the
  checkpoint writer was built, and the only consumer turned them into a centroid, a width and a
  line of prose. So a person watching a TIMS elution could read that the packet had reached
  21.1 mm and could not see it - on the one class of model where the whole difficulty is
  understanding what the instrument does to a packet over twenty minutes.

  **A redraw and a watch answer different questions.** A redraw truncates to the first phase
  *because* somebody is staring at the window; `ViewportCommand.Watch` walks the whole timeline
  and hands out a drawable bundle every couple of seconds. What a picture shows that a centroid
  and a width cannot is the shape: a packet still narrowing toward its equilibrium, one pressed
  against a wall and losing population to it, one that never left where it was seeded - all
  three report a centroid and a width, and only one is the instrument working.

  **A frame is a whole `ViewportOutcome`, not a density**, because UI-1 puts the contouring on
  the command layer's side of the line - so a frame of a run in flight and the same instant
  drawn afterwards are the same record built by the same function. **The geometry is extracted
  once and every frame shares it** (asserted by reference, not by comparison, because two equal
  lists would also pass while the work was being done again); it is sound because the sequencer
  already refuses a stage that moves an electrode, so the meshes are identical at every instant
  by construction. The shipped C-trap is 795,564 triangles, which is what that saves.

  **Three things the wiring got wrong, all found before it shipped, and each is a general
  shape.**
  - **The transport reports its own leg's clock, and it is right to.** A leg does not know it is
    one of eight; the checkpoint writer prints "phase 2/3, 12.0 of 40.0 us", which is what a
    reader wants when the phase is named on the same line. A *picture* has no such line, so a
    frame carrying it sends the instant back to zero at every phase boundary and stamps the
    packet with a time it passed through long before. **A quantity is right or wrong for what is
    around it**, and a second consumer of an existing seam may not supply the context the first
    one did. The offset is taken from what the phase **did** (`PhaseOutcome.EndsAtSeconds`)
    rather than what it declared, because a phase can end early - and the declared duration is
    the one in scope earlier, which is why it is the one that gets used.
  - **The end of a run is empty whenever the ions arrived.** Applying the final bundle
    unconditionally spends minutes drawing a packet and then replaces it with an empty box - the
    exact picture the density work exists to stop a diffusive model producing. Every frame was
    correct and the last one was correct too. The watch keeps the last frame that held a packet
    and says so; the finished viewport picks the middle of the usable instants for the same
    reason, and a watch has no list to pick from.
  - **`RefreshAsync` returns `HasBundle`, which is whether there are trajectories.** A watch only
    ever runs on a model that has none by construction, so it answered false on every successful
    watch there is - the proxy shape again, copied along with a signature from the neighboring
    method.

  **Frames are coalesced rather than queued, and applied on the thread that started the watch.**
  A viewport wants the newest packet, not every packet: a queue shows one from four frames ago
  with three behind it, falling further behind the longer it is watched. The queued flag is
  cleared *before* the frame is read, so the race can post twice and can never drop the last
  one. A trajectory model is refused with what to do instead - a flight finishes faster than a
  window could draw it part way through. Amendment 25 holds: the action is journaled as
  `einzel run <model> --progress 5`, the same transport writing a checkpoint instead of a
  picture.

- **Two templates were drawn as approximations, and the approximations had reached the findings.** `c-trap` modeled each bent rod as a chain of thirteen overlapping spheres and `paul-trap` modeled a quadrupole trap's hyperboloids as three flat annuli. Both were deliberate — a `cylinder` here is axis-aligned and a bent rod is not; the cross-section vocabulary had no curve — and both were documented as approximations. They survived because **an approximation adopted because the format could not express the real thing does not announce itself when the format gains the ability.** SPEC.md Amendment 50.

  **One primitive was added below the library**: `revolve`, a closed outline turned about an axis through an arc. `prism` : line :: `revolve` : arc, and its vertices are (distance from the axis, position along it) — the half-plane an axisymmetric solve already works in, so the linear ion trap's hyperbolic rod profile transfers to a bent quadrupole unchanged. Schema **0.14**. Inside the sweep the signed distance reduces *exactly* to the profile's own; every revolved profile edge is a quadric, so a link's crossings are quadratic roots and nothing is bisected. Checked against the closed-form torus at **14.446 / 3.614 / 0.904 µm** for 32 / 64 / 128 profile vertices — the inscribed-polygon bound to the digit, falling exactly 4.00× — and against a `prism` at a kilometer of radius to under 100 nm. The Paul trap needed nothing new: `polygon` had landed for the linear ion trap.

  | | approximation | real geometry |
  | --- | --- | --- |
  | Paul trap, effective r0 against 4.0000 mm declared | 3.8195 | **3.9983** |
  | Paul trap, boundary against a tabulated q = 0.90804 | 9% low | **0.07%** |
  | Paul trap, curvature ratio against −2 at 0.4 mm | −1.9867 | **−2.0006** |
  | Paul trap, secular line against Mathieu, worst | 1.2e-3 | **7.8e-5** |
  | C-trap, electrode declarations / basis channels | 49 / 1 | **5 / 1** |
  | C-trap, ejected waist | 1.73 and 1.92 bend radii | **1.011 and 1.011** |
  | C-trap, convergence at a 20 mm bend | 20.8× | **45.9×** |
  | C-trap, arrival spread into the analyzer | 60.02 ns | **38.90 ns** |

  **The Paul trap's 9.4% was not an unknown.** It was measured three independent ways, explained correctly, and carried as a stated correction on every number the template published — which is the right thing to do with a known approximation and is exactly what let it sit there. **A correction that is carried faithfully stops being a problem to fix.**

  **Two published findings were artifacts, and both had plausible mechanisms attached.** The C-trap's waist at 1.73 and 1.92 bend radii was explained as an **aperture lens at the slot**; the thin-lens fit it implied mispredicted the longer bend by 17%, and that failure was recorded at the time rather than buried. On swept rods the waist is at the center of curvature, where velocities aimed along radii meet, and **a fourfold change of slot opening moves it 1.048×** — so the slot is a hole. And the Paul trap's **octupole resonance band** at 605–614 V, identified from the measured secular frequencies as an order-four condition met to 0.055% with order four predicted in advance from the trap's symmetry, is **gone**: forty amplitudes below the edge lose nothing, and the condition now misses 2 by 0.22 where it was met to 0.0011. That identification was right, and an octupole is what a flat annulus buys — so removing the cause is the identification's own prediction.

  **And the C-trap's drive-phase conclusion is withdrawn with the geometry that produced it.** On beaded rods the drive moved the focal distance 3.14× while a whole cycle of phase moved it 1.10×, and the reading was that the pseudopotential steers the packet. On swept rods the two are the same size — 1.26× against 1.25× — so the instantaneous field does as much as its average and **no single number describes a driven ejection**. What leaving the drive on costs is the focus itself: 45.9× quiet against 2.6–4.1× at four phases.

  **One defect in the primitive is a class.** Deciding whether a profile edge is an annular disk or a cone by asking `dh == 0.0` is an exact test on a computed quantity. An outline is written as expressions, so a face meant to be flat is flat only to rounding — the C-trap's inner rod has an edge sloping by 8.7e-19 m over three millimeters of radius, which against zero is a cone of slope 2e15 whose quadratic root is lost. The same rod's other face **was** exactly flat, so one side of a mirror-symmetric electrode got its cut cells and the other did not, **the conductor mask was symmetric either way**, and the field came out **11% asymmetric** across a plane the geometry is symmetric about. Fixed with a relative tolerance; cut-fraction asymmetry 1.0 → 1.9e-13. **A symmetric Dirichlet mask is not a symmetric discretization**, so nothing that checks a geometry by asking which nodes are inside can see this.

  **Three tests were carrying the old geometry in their source, each failing differently**: a hardcoded constant (`EffectiveMm = 3.8195`, over-predicting every secular line by 10%), a quoted sentence printed as output beside an assertion on a range around it, and a **vacuous truth** — `TheBeadsOverlapAlongEachRod` grouped electrodes by name stem and compared consecutive members; with the rods swept each group has one member, the loop never runs, and the worst spacing stays at the zero it was initialized to. It passed. And a **control** that stopped discriminating rather than failing: β's amplitude-independence was checked against a deliberate imperfection, so when the imperfection went the control asserted nothing, and had to move from a 0.20 mm launch out to 1.6 mm where the truncation of the hyperboloids bites. **A control fails when the thing it measures is fixed.** `docs/lessons.md`.

  **What is open in the C-trap is provenance, not capability.** Makarov 2006 gives the face shape ("rods with hyperbolic surfaces"), the gas, the RF range, the quench and the extraction voltages, and puts the slot in the **pull-out** electrode; it gives no cross-section dimension and no radius of curvature, and neither does US 6,872,938 B2, whose preferred curved trap is a different device again — a stack of curved plates. `inscribedRadius`, `rodHalfWidth`, `rodDepth`, `slotHalfWidth` and `bendRadius` are all guesses, marked as such parameter by parameter. `docs/literature-targets.md` §7.

- **Two conductors in one place at two potentials, refused in a volume — and it refused a shipped template on its first run.** `ElectrodeOverlap` has caught that in a cross-section since a hexapole was built with a quadrupole's rod ratio, put its rods through one another, and **solved contentedly in eight cycles**. It takes a `CompiledElectrode` and is called from the `solve2d` path alone, so `box`, `sphere`, `cylinder`, `prism` and `revolve` were all unchecked from the day the volume solver landed. `docs/extending.md` recorded the gap, named both candidate designs, and said "neither is built" — **a known gap, written down, is still a gap**, and it survived *because* it was recorded honestly: the note reads as a considered limitation rather than a defect waiting.

  **`ElectrodeOverlap3D` switches on nothing.** Each primitive is asked only for its bounding box and its signed distance, both of which the format already requires for the solver and the ion absorber, so a sixth primitive is checked the day it compiles. The fifteen exact pair tests five shapes would otherwise need include a tilted box against a revolved hyperbola, which has no closed form worth writing.

  **It searches for a witness rather than proving disjointness, and reframing it that way is the whole finding.** The obvious check is `min max(dA, dB) < 0` by branch and bound — both distances are 1-Lipschitz, so the bound is easy and the first prototype was twenty lines. It is the wrong question: two conductors **sharing a face**, which is how every segmented electrode chain in this library is written, have `max(dA, dB)` equal to zero over a whole *surface*, so proving the minimum non-negative means subdividing that surface to the tolerance. The prototype burned a 200,000-box budget on each of sixty such pairs in the Astral and came back **inconclusive on the commonest legitimate configuration there is**. But the plane check's own doctrine is that a guard must *miss rather than falsely refuse* — so the absence never has to be proved. **A point strictly inside both conductors is a proof; nothing proves the absence.** Budget-exhausted then means "no violation found", tangency passes by construction, and the Astral's real overlap is found by the very first probe, the buried stripe's own center. **Before building a decision procedure, ask which of the two answers you are allowed to be wrong about.**

  | | electrodes | disagreeing pairs | validated in |
  | --- | --- | --- | --- |
  | `c-trap` | 5 | 6 | 14 ms |
  | `segmented-quadrupole` | 12 | 52 | 7 ms |
  | `linear-ion-trap-3d` | 32 | 400 | 43 ms |
  | `astral-3d` | 86 | 3,328 | 4 ms |

  **A bounding-box screen alone would refuse the C-trap**, whose five rods are nested arcs about one axis: `rodInnerUpper`'s box lies wholly *inside* `rodOuter`'s while the metal is nowhere near it — and the corner where `rodOuter` and `rodTop` bound each other, which I first read off the vertex expressions as a deliberate tangency, is on neither surface: both signed distances there are **+1.033 mm**. The deepest the search ever gets on that pair is 1.033 mm *outside* both, so the surfaces are at least **2.07 mm** apart. The screen still earns its place in front of the search, settling 3,204 of the Astral's 3,328 pairs at no cost, because it settles them the safe way. **The tangency tolerance is load-bearing** at 1e-9 of the pair's extent, for the reason the flat-face defect taught: faces meant to coincide are written as two different expressions and agree to a few ulps, not exactly.

  **What it caught:** every drift stripe in `astral-3d` was extruded outward by its own declared 2 mm thickness, through the inner face of the grounded board it is printed on and **1.285 mm into the metal behind it**. The stripe now runs from `foilGap` out to `halfGap`, the board's own face, so the two are tangent, and `foilThickness` is derived rather than a second knob.

  **No number moved, and that is measured rather than argued.** The two declarations give **identical Dirichlet masks — every node, every cut link — at cell sizes of 4, 2, 1, 0.5 and 0.25 mm**. Two mechanisms combine, neither about the overlap: a cut link records the **nearest** surface along its arm, so the stripe's front face wins over everything behind it, and a node inside both goes to the board because the boards are written last. **So the interpenetration was latent rather than active** — the natural worry is that refining eventually resolves the buried metal and the geometry changes under a convergence study, and it does not. Only the ladder says so: at the shipped 4 mm cell the 0.715 mm stripe holds **no node at all**, sitting between nodes at 19.20 and 23.04 mm, so a single-mesh comparison shows only that a sub-cell feature is sub-cell. Teeth checked by mutation — an 8 mm extrusion, far enough to leave the back of the board, fails all five rungs.

  **What it does not do**, stated rather than discovered: it cannot prove two conductors disjoint, so a sliver thinner than the search reaches is missed — and how thin is measured two ways. Two boxes sharing a face overlap over their whole area, so the search only has to find a **slab**: 1 um of shared metal on a 10 mm box. Two *curved* surfaces just interpenetrating share a **lens** and are harder — built as two tori, where the circles' overlap is a closed form, the deepest lens found on a 3 mm tube is **5.8 um**. **The limit is a budget rather than a wall**: 30,000 probes reach 4.8 um and 300,000 buy nothing more, so a halving costs over tenfold, as subdividing in three dimensions should. Identical at 64 and 256 profile vertices, which is what says it measures the search rather than the polygon. `docs/extending.md`, `docs/device-templates.md`, `docs/lessons.md`, SPEC.md Amendment 51.

  **And it asks over every state the instrument has, which the proxy shape forced.** A stage changes what an electrode *holds* and may not change where it is, which `SameGeometry3D` already enforces — so *"do these two agree"* has as many answers as the instrument has states, and asking it of the declared state alone is the proxy that stops being equivalent the moment a document declares a sequence. Two conductors sharing metal at one potential while held and at two while pushing would give a field of a geometry nobody described **for exactly the duration of the push**, on a document that validated cleanly. The geometry is fixed across states, so the witness search is still run once per pair, the refusal names the stage, and a ramping phase contributes both its ends since the disagreement may live only at the end it is walking toward. No shipped volume template declares stages, so this is a guard written before the case exists rather than a fix — which is the only time it is cheap.

- **An error that cannot say where it is, and the 64 copies that made the case.** `EinzelError` carries a JSON Pointer because AGT-3 makes an error a recovery instruction rather than a notification. A dimension mismatch is raised inside `Quantity`, which has two operands and no document, so it names the root as a placeholder — and the frames that catch it, which were resolving a *named parameter* or a *numbered electrode's face*, added it **verbatim**. The path was known at the catch site and discarded.

  **Recorded as "a small AGT-3 gap, not yet fixed" for as long as it was only seen once.** What changed is the consequence being measured: a foil thickness written without a unit on the Astral gives **64 identical `UNITS_INCOMPATIBLE` errors, every one located at `/`** — naming neither which electrode nor which face, and indistinguishable from what a single mistake would print. Located, each one reads `/fields/2/solve3d/electrodes/0/repeat/7/maxY`, down to the repeat index.

  **The fix is `EinzelError.At(path)` at four call sites**, and it only fills in the placeholder — locating an error must never make it *less* located, since an expression evaluator is handed the path it is working on and raises its own failures with it. One of the four had already been written the right way and **the branch ten lines below it had not**: `ParameterSurface` located a *literal* parameter's failure and dropped a *derived* one's, which is exactly the gap the changelog had recorded without connecting it to the general shape.

  Found by driving my own new refusal through the CLI rather than by a failing test — the project's own rule that after adding a producer you ask what reads it. The first attempt at a deliberately broken model used a bare `2.0` where the grammar has no unit literals, so it produced the wrong error, and the wrong error was the finding. **Teeth measured both ways**: making `At` the identity fails three tests, and removing its placeholder guard fails a different one.

- **The slot's exit optics, and the electrode that was not in the solve.** SPEC item 7's one
  open sub-item was the ejection slot: a real LTQ's detector sits behind a strong extraction
  field and the cross-section ends 1.5 mm behind the rod in a grounded wall, so the efficiency
  was recorded as *a sensitivity, not a prediction*. **Closing that gap does not make it a
  prediction.** A plate behind the rods, 300 ions a point, takes the shipped relieved slot from
  **38.0 to 49.7 percent** between ground and a kilovolt and the straight channel from **6.6 to
  9.5**, against a **31-point gap between the two profiles at ground**: the profile dominates
  the field at every voltage tried.

  **A slot is a waveguide below cutoff for an electrostatic field**, and the plate's own basis
  measures it: at the slot mouth, which is where the aperture lens acts, **a kilovolt is worth
  six tenths of a millivolt** - one part in a million, for both profiles. The decay length is
  `h/pi`, the lowest mode of a channel of full height h, checked on the 2 mm relief cavity at
  **0.6392 mm against 0.6366, a ratio of 1.0040** over 32 samples. The 0.25 mm channel falls by
  a dead-constant 0.2704 per cell over eight cells - 0.0941 mm against 0.0796, **18 percent
  high on two cells, in the direction under-resolution predicts** - and either number is fatal:
  eighty e-foldings over 7.25 mm of rod.

  So what an extraction field reaches is the **relief cavity and the gap**, never the mouth,
  which the loss columns say independently: the relief's walls take **51 ions at ground and 32
  at a kilovolt** while the slot's own walls do not move (23 against 23). **A relief is not
  only mechanical clearance - it is what lets an extraction field inside the rod at all**, and
  its reach is set by the relief's height rather than by its length or the voltage. The control
  is a positive plate, which must make things worse and does: +200 V costs the relieved slot
  nearly half its transmission and puts **12 ions on the rod's back face against 1 at ground**.

  **An engine defect found by needing the plate, and it is the recurring shape.** An
  `edgeProfile` electrode keeps its volts in its `profile` and every shipped one leaves the
  scalar `potential` null. The channel decomposition builds a supply from that scalar and the
  taps, so an edge profile joined none, was weighted at zero, and the rasterizer multiplied it
  through: **in any driven solve the board was not there at all**, silently, on a converged
  solve reporting its other channels. Caught against a closed form - a 1 eV ion crossed 4 mm in
  **6.419 us against 6.44 us of field-free flight**, so the -500 V plate was exactly absent.
  It never showed because **both templates that use edge profiles declare no drive**, and the
  undriven arm applies the profile as written. The same null scalar had also made `CanDoWork`
  refuse such a model as one in which nothing could move an ion - the **sixth** configuration
  that check has learned, and its own remarks already carried the rule that predicts it: a new
  way to hold a potential is a new configuration. Fixed with a unit coefficient, and the
  narrower wrong case the fix creates - a stage that *changes* a profile, which would be two
  patterns wearing one coefficient - is now refused by name rather than left. Both fixes
  mutation-checked; the two controls pass either way, which is what makes them controls.

  **And the table this replaces was twenty ions**, of which about thirteen go toward the slot,
  so its rows differ by less than their counting error. The ordering survives at 300 and the
  magnitudes move: the shipped profile reads 9 of 20 there and 38.0 percent here. Details in
  `docs/device-templates.md` and `docs/lessons.md`.

- **The linear ion trap modeled a prototype, and the paper says so on its own page.** The
  template cut one ejection slit, in the +x rod, because that is the device Schwartz 2002
  describes. **The released LTQ ejects radially both ways** - a slit in each x rod with a
  detector behind each - and the paper predicts exactly that while measuring the prototype:
  *"a scan out efficiency of 44% ... It is assumed that half of the ions are neutralized on
  the rod opposite the ejection slot. The use of a second slot on the opposite rod in
  combination with a second detector should produce a scan out efficiency of 88%."* The
  Stellar paper confirms it from the other side, describing the LTQ's two-fold stretch as
  answering "the field distortions of the ejection **slots**", plural. Corrected in
  `linear-ion-trap`, `linear-ion-trap-3d` - the one that carries the axial DC trapping - and
  the Stellar; `slotXMinus` at zero gives the prototype back.

  **The Velos family cuts four and only two pass ions**, which is a distinction I nearly got
  wrong in the other direction. Second's dual-pressure paper is explicit - *"a fully symmetric
  geometry with ejection slots in all four rods. This design provides fully symmetrical RF
  fields"* - so the Stellar keeps all four, and ejection stays the dipole across x. **The model
  reproduces the paper's stated reason independently**: cutting the x pair only leaves the
  stretch four-fold and the slots two-fold, which breaks the antisymmetry between the rod pairs
  and admits an octupole of **1.25e-4 against 1.4e-16 with all four**.

  **The odd-order fault was the prototype's.** At r0/2: one slit gives a dipole of **1.26e-3**
  and a hexapole of **1.84e-4** of the quadrupole; two give **2.8e-15 and 8.6e-16**, because a
  slit in each x rod is symmetric about x. The octupole is the stretch's and survives at
  1.62e-3. **The quadrupole term moves 0.8219 to 0.8214**, so the ejection working point and
  every corpus example pinned to it are unaffected. Three tests carried the old geometry in
  their assertions and now encode the new claim; all seven in the class pass.

  **Scan-out roughly doubles, as the paper says it must, and still lands at half its figure**:
  **21.7 percent one slit, 45.3 two**, against 88. The remaining factor of two is the slot
  profile - the relief ratio is the knob (8.6 / 17.3 / 22.7 / 35.1 / 52.2 percent at 1 / 2 /
  4 / 8 / 16 times), the channel depth barely matters below 1 mm, and **the rod's thickness is
  refuted**: 45.3 / 43.0 / 36.7 / 47.7 percent through 3.5 / 4.5 / 6.0 / 8.0 mm of metal, non-
  monotone, thickest highest.

  **And the 124-to-12 split between the two detectors is the launch, not the trap.** The solved
  field is symmetric about x to **1.5e-6 of applied inside the trapping region** - the 15
  percent the whole domain showed was the housing, which had a wall on one side and the bare
  domain edge on the other, now a named detector on both. What is asymmetric is the ensemble:
  every ion starts at one point at one instant, so their secular oscillations are in phase and
  they eject together. Spreading the cloud walks the split 17.6/82.4 to **46.1/53.9** at 1 mm.
  The honest reading is that **a physically sized cloud is still coherent** - 300 K in this well
  is 0.1 mm, still 19/81 - and what decoheres a real trap is milliseconds of cooling before the
  ramp. So the sum over both detectors is reportable and the split between them is not.

  **A format gap, named rather than built**: the model format carries **one** detector plane and
  both instruments have two, so the -x slit gets a named absorber and a scan-out is the arrivals
  plus the ions itemized against `detectorLeft`. A LIB-1 signal with a second real device behind
  it. Details in `docs/device-templates.md` and `docs/literature-targets.md` §2.

- **`compact-astral-3d` — the compact analyzer as an instrument, and the coin toss it found in
  the published one.** The compact analyzer this project is designing had only
  `planar-mirror-pair` to stand for it: one plane of a mirror pair, no drift, no tilt, no
  reversal. It is now `astral-3d` whole at a chosen scale, one fifth as shipped, **generated**
  by `generators/compact-astral-3d.py` so every published length keeps its value and
  provenance as `<name>FullSize` beside one `scale` that multiplies it. The meshes are lengths
  too, so the compact solve is the full-size discrete problem node for node and costs the same;
  a cell held fixed would have been a five times coarser model that looked like a worse
  instrument. `planar-mirror-pair` and `astral-mirror` are relabeled as the cross-section
  studies they are.

  **Similarity is exact, so it was tested exactly - and it failed.** Scales of 0.5, 0.25 and
  0.2000001 reproduced the full-size flight to the bit; 0.2 moved it **0.27 percent** and
  0.1999999 a different 0.03. The foil's sixteen slices hold sixteen potentials and share a
  face every 28.125 mm, and three of those faces sat exactly on node planes of the 4 mm foil
  mesh, so which slice the 180 stencil arms lying in those planes were cut against was the
  last bit of arithmetic that 0.2 rounds differently. (The masks also differ in 454 nodes and
  1,406 more links, all on the domain's upper face where grounded boards end - a harmless flip
  measured separately; see the next entry.) **No refinement ladder finds this**: every rung
  can sit on the same faces. `meshShiftZ` moves the foil mesh 0.3 mm, a tenth of a cell off every shared face,
  and similarity then holds to **1.6e-8**, the integrator's tolerance.

  **Removing the coin toss exposed an ordinary error four times larger.** The stripe is thinner
  than a cell and holds no node, so it exists only where its surfaces cut links, and moving the
  mesh in fifths of a cell moves the flight time over **0.83 percent at 4 mm and 0.22 at 2 mm**
  - second order, and the means fall 6.4 µs with it, extrapolating to **about 775 µs**, a percent
  below the arithmetic's 783.2. The "0.4 percent" agreement recorded for months was one draw from
  that spread. Still inside the register test's 2 percent and clear of K = 25, but an agreement
  quoted finer than where the mesh sits is not an agreement (SPEC.md Amendment 55).

  `CompactAstralTests` checks it at the mesh, where it is exact and affordable rather than at the
  flight, which takes a minute: every resolved quantity scales as its dimension says (length one,
  potential none, field minus one - current carries minus one, because charge is fixed), a scale
  of one is `astral-3d` to the bit, the three meshes match node for node, and no shared face sits
  within a twentieth of a cell of a node. **What does not scale is the design question**:
  turn-around time and detector response are absolute, so their resolving-power limit falls by
  five; a machining error is five times larger against the geometry; and the packet's own field
  grows as 1/s² against the applied field's 1/s, so the same space charge comes at a fifth of the
  population. Two engine follow-ups were proposed: a warning when a solve's mesh samples a face two
  disagreeing conductors share (**built** - next entry), and a bounding-box cull in the 3-D mask
  builder, which tested every link against all 86 electrodes and spent about a minute per mask in a
  Debug test run (**built** in PR #49: 10.3 s to 0.15 s per mask in Release, bit-identical to the
  unculled build). Details in `docs/device-templates.md`.

- **`mesh.node-on-shared-face` - and the check as specified reported its own motivating case
  clean.** Built first exactly as proposed above - nodes within a rounding of two disagreeing
  conductors' surfaces - it swept every template and example clean, and then, run against
  `astral-3d` with its mesh shift removed, **reported that clean too**. The foil stripe is 0.715 mm
  on a 2.9-3.8 mm mesh and holds no node: the coin was tossed on the **stencil arms** lying in the
  plane of each shared face. So the rule is stated in terms of both places a mesh samples a
  geometry - no node, and no point where an arm from a free node first meets metal, on a face shared
  by conductors that disagree in any state - and the Astral with its shift removed reports **180
  arms, 0 nodes**. SPEC.md Amendment 56; `docs/numerics.md`, "A face two conductors share".

  `GeometryBuilder`/`GeometryBuilder3D.NodesOnSharedFaces` run before every solve and put it on the
  `SolveReport` (a new `Warnings` list), so `FieldAssembly.BuildReported` carries it to `run`,
  `preview` and every figure; **`einzel solve` carried no warnings at all** and now reports it once
  per element. Tolerance 1e-9 of the finest spacing; "disagree" is `ElectrodeOverlap.StatesOf` /
  `Agrees`, made public so the two questions asked of a pair cannot drift apart. **The arm test asks
  a distance, not a pair of entry fractions**: nudge the face one ulp and the arm grazes one stripe
  instead of entering it while its cut has already flipped - an entry fraction is discontinuous in
  exactly the case the test is for.

  **Survey: 44 solved elements across every template and example, all clean**, kept so by
  `SharedFaceCorpusTests` with the shift-removed Astral as the control. **What it was worth**, by
  moving the foil mesh across the node: 786.4372 us at -1e-7 of the extent, 784.3191 at +1e-7 - a
  **2.118 us step (0.27%)** on a slope of 5.4 us per cell, five orders above each run's own stated
  uncertainty. And it corrected the record: of the 454 nodes and 1,586 links differing between the
  full and compact masks, **only 180 links are the foil**; the rest are grounded boards' ends on the
  domain's upper face, where the last node plane rounds either side of the declared maximum -
  checked to be a flip the flight does not see.

  **Two limits, stated.** The tolerance flags coincidence, not proximity: a face 2.6e-5 of a cell
  off a node is on a determinate side of the same 0.27% step with no warning, which a geometric
  sweep would cross silently - the fix the warning names is a tenth of a cell. And a conductor flush
  with a **Dirichlet** domain face is the same coin toss against the grounded boundary, unchecked
  (**now checked** - see "The grounded boundary is a conductor" below).
  Mutation-checked five ways: detector disabled (11 of 14 unit tests fail; the three that pass are
  the should-not-warn controls), tolerance zero (the four near-miss tests fail), **arms disabled (the
  three arm tests and the Astral control fail - the nodes-only check, measured)**, base state only
  (the stage test fails), and the warning dropped at `FieldAssembly.Note` or in `SolveCommand` (the
  end-to-end tests fail).

- **`einzel render still`: the viewport's picture as a PNG, and what drawing it found.** An agent could run every analysis the window runs and could not see what the window shows. A still earns that only if it IS the window's picture, so every decision that makes the picture - the camera, the color ramps, how an electrode is colored, the layers and their order, translucency and depth-writing, the lighting - moved out of the shell's GL control into `ViewportPicture` and `Framing` in `Einzel.Commands`. The window uploads that composition and builds its shader from the same lighting constants; the still hands it to a managed rasterizer in `Einzel.Render` that decides nothing. UI-1's boundary test forbids the shell from even *using* `Einzel.Render` types, which is what put the decisions in the command layer. PNG hand-written over the base library's zlib; provenance and every warning in its text chunks; a validity violation hatches the bottom of the picture. **Orthographic, not RND-4's "perspective"** - SPEC.md Amendment 54.

  **Four defects in the viewport, all found by looking.** A printed board has no interior, so the planar mirror pair - the memo's own analyzer - was drawn as its end cap alone; boards are now sheets on the domain edge, colored by the profile, broken at every knot. A `reflectAboutX` solve was drawn as its declared half, so a mirror pair had one mirror; both halves now, the image wound to match. A zero-width cap had every normal zero - its central difference on the sheet is exactly zero - which neither window shades as the "flat-shaded facet" `Surfaces.Orient` promised; it gets its facets' normal now. And the camera framed a bounding sphere, which put a 767 mm by 30 mm analyzer across the middle third of the picture; it fits the box each named view sees, field lines included, as the WPF viewport always did. **Fitting per view then broke turning between views**, found in review: the window unioned the new view's box with the previous view's, which are boxes in different view coordinates, so the frame grew on every click of a named view - a cube filled half the side view after one switch from iso. That bookkeeping is now `ViewportCamera` in `Einzel.Commands`, testable without a GL context: a watch's growth is kept as a model-space box and re-fitted at each view, so turning away and back returns the opening frame. All mutation-checked: each fix reverted fails its own test and nothing else.

  **Two more from the review, both about asking for a still the verb says it accepts.** The largest size, 8192 px a side, needed 8.6 GB of supersampled canvas at once and ran out of memory as an internal error; the rasterizer now draws in horizontal bands through one reused 134 MB buffer, byte-identical to a single pass because sample positions stay in the whole picture's coordinates, and that still takes 11 s at a 381 MB peak. And `--width-px 1600px` went through `int.Parse` and exited 6, "a defect in einzel"; it is now a validation failure naming the flag and what was typed.

  **And a shipped literature template had stopped running.** When diffusive collection was restricted to an aligned grid face, `pnnl-ion-funnel`'s detector at 101.5 mm sat inside a grid ending at a literal 102 mm, so every run was refused - while `docs/literature-targets.md` went on quoting its threshold. None of its three tests runs it. The grid now ends at `detectorX` by expression; re-measured at the five published amplitudes the threshold moved by at most 0.013 (0.165 / 0.583 / 0.911 / 0.973 / 0.990), with `mobility.outside-fit` and `rf.quiver-exceeds-mesh` riding on every amplitude and now recorded beside the result.

- **A mesh too large to solve is a refusal about the model, and validation makes it.** The Astral
  at a 1 mm cell is 1025 x 65 x 1025 = 68.3 M nodes against a 64 M limit: `validate` said OK,
  `estimate` priced it at 35 minutes, and `run` spent more than five minutes building a conductor
  mask before the field constructor threw an argument exception, printed as `INTERNAL_ERROR` -
  "a defect in einzel, not in your model" - on exit 6. Now `GRID_TOO_LARGE` at
  `/fields/2/solve3d/cellSize`, exit 1, in about two seconds, from every verb that reads the
  model. **One limit and one rounding rule** (`src/Einzel.Core/Numerics/VolumeMesh.cs`), read by the
  validator, by `Grid3D.OverBox`, and by a backstop that now sits on the **mask**, the first
  per-node allocation, rather than on the field, which came after several gigabytes. The
  suggestion names the finest cell size that fits and is **checked after the round trip through
  its own text and unit**: three fixed figures printed 1.47 mm for 1.46484, crossing a second
  axis's boundary and naming half the mesh, and an exact decimal can sit a rounding below a
  boundary (2.75 mm over 22 mm is 8.000000000000002 intervals). The particle-in-cell grid meets
  the same limit at `/transport/spaceChargeGrid/nodes`. **The 2-D path has the same hole and no
  limit at all** - an absurd cell size validates and then exits 6 on an `int` overflow - and is
  left for its own change. And the test written for this broke another class's: `--threshold`
  moved a process-wide static and never put it back, so a later estimate in the same process
  inherited a gate of 1e12 s; it is now a parameter of the estimate.

  **A review of the fix found the fix's own crash.** A derived cell size or bound can be NaN
  (a division by a parameter set to zero, the square root of a negative ratio), and every
  comparison with NaN is false, so `cell <= 0` let it through and the new mesh count threw from
  inside `validate` - `INTERNAL_ERROR` from the command whose job is to say what is wrong.
  Infinity passed everything and solved on two intervals an axis. Both are now refused at the
  field. Also from that review: the space-charge advice named grids the new limit refuses (now
  capped at 256), twelve call sites validated and threw the first error alone (now all of
  them, so a refused mesh cannot hide behind an earlier mistake), `Grid3D.NodeCount` wrapped
  negative past 2^63 and slipped the guard (now saturates), and the estimate's mesh note used
  its own copy of the rounding rule. `docs/lessons.md`, `docs/cli.md`.

- **Mask assembly, timed: a fifth of a build on curved geometry, and the garbage was only some
  of that.** Measuring a volume solve's memory recorded a mask allocating **61 kB a node** on
  the C-trap's revolved rods, 4.2 kB on the linear ion trap's prisms and 289 bytes on the
  Astral, against the 105 it keeps, and builds of 95 s and 200 s that made the mask look
  dominant. **All of that was the branch it was measured on**: it predates the bounding-box
  cull, and the 200 s was under a live-set sampler forcing full collections every few
  milliseconds. On `main` the masks allocate 5,470, 260 and 105 bytes a node, and the builds
  take 16 s and 13 to 15 s.

  | | mask | build | mask's share | B/node | gen0 |
  | --- | --- | --- | --- | --- | --- |
  | `c-trap` 0.5 mm, before | 2.7-3.5 s | 16.1-16.3 s | 19-22% | 5,470 | 694 |
  | after | **1.6-2.3 s** | **14.1-14.3 s** | **12-16%** | **105.1** | 1-4 |
  | `linear-ion-trap-3d` 0.5 mm, before | 1.0-1.5 s, two channels | 13.2-14.6 s | 14-22% | 259.5 | 41-43 |
  | after | 1.0-1.5 s | 12.6-15.2 s | 16-18% | **105.2** | 1-3 |
  | `astral-3d` 4 mm | 0.15-0.30 s | 7.3-8.1 s | 2-4% | 105.3 | 1-2 |
  | `segmented-quadrupole` 0.5 mm | 0.07-0.23 s | 4.6-5.0 s | 2-5% | 105.2 | 1-2 |

  The garbage was two entry tests: the prism and revolve `FirstEntry` each built a
  `List<double>` per call, and the revolve took each profile edge's roots from an iterator and
  its cap angles from a new array. They now gather crossings into 1 KiB on the stack, or an
  array borrowed from the shared pool for an outline too long for it, and take roots through
  out parameters - **bit-identical masks** on all four templates, every fixed flag, value, cut
  fraction and cut potential at every level, each electrode at its own potential so a swapped
  winner would show. **It bought time on the revolve and none on the prism**: thirty objects
  and many interface calls a call against one list over a 29-edge polygon, so the prism's
  polygon was always its cost and its gen0 count fell from 42 to 2 without the clock noticing.
  What remains is **84-97% cut links**, not rasterization, so the next lever is how many exact
  entry tests that pass asks for. `MaskAllocationTests` holds every primitive's entry and
  distance tests to zero bytes and a mask to what it keeps; restoring the old entry tests fails
  both (12,588 bytes a node, 192 MB a sweep), and so does making only the borrowed-array path
  allocate. Merging `main` into the memory branch to measure this also carried a conflict
  worth knowing: the shared-face check read each channel's mask, which the memory work had
  stopped keeping, so it is now asked of the first channel inside its own frame.
  `docs/numerics.md`, "What building the mask costs".

- **The memory tests passed on a workstation and failed on CI, and the sampler was the reason
  — which hid a plane statement 7 percent high.** `SolveMemoryTests` sampled the live set by
  forcing a full collection every 2 ms, which on Windows is a timer tick of about 15, and
  differenced the peaks of two builds, so a missed peak read either way. On the four-core CI
  runners in Release, where a build is eight times faster than in Debug, three tests failed:
  0.776 and 1.143 of the statement, and a second channel costing 90.5 bytes a node against a
  limit of 30. Sampling as densely as the collections allow - waiting only as long as the last
  collection took - and measuring each build three times made every reading stable, and then
  the plane failed *consistently*: **153.3 stated, 132.7 measured**. The plane's peak is the
  instant the first coarse level copies its cut links, and the statement had added every deeper
  level and that level's residual, which do not exist yet at that instant. Derived from what is
  alive then, **143.25**; measured on four shipped plane templates, 143.3 to 143.9. The
  workstation had passed the wrong number because the slope's error happened to cancel it.
  Keeping the *largest* of the three readings then failed once on the Linux runner, 7 bytes a
  node over in the Galerkin build - about one grid-sized array, seen once more in WSL and never
  on demand, consistent with catching an instant when a new array exists beside the one it
  replaces. The test keeps the middle reading: that discards a lone outlier either way, and an
  array a build really keeps is in all three.
  **That explanation was wrong, and the middle of three did not hold.** The excess was garbage the
  sampler read after its own collection - see the cut-links entry, where it failed two readings of
  three on PR #57's Linux run.

  **Three more from the review of the same pull request, all real.** The driven plane build kept
  its first channel's mask for the shared-face check after the loop - 73 bytes a node through
  every later solve; each channel now solves in a frame of its own, and a test that restores the
  old loop reads exactly 73.0. The first coarse level was charged as an eighth of the fine grid,
  and a grid keeps one node more than half on each axis: the Astral's real first level makes it
  241.8 against 241.3 measured where an eighth said 240.0, and 32769 by 5 by 5 is 251.9. And a
  diffusive mixture was charged its working set once: each species holds its own - measured,
  the second and third added 247.6 and 248.3 to one species' 248.5 - so a three-species run was
  billed a third of it. The estimate's comparison with this machine also lived inside the
  solved-field explanation, so a diffusive run through analytic fields was never compared at all.

- **The grounded boundary is a conductor, and seventeen shipped models were not clean after all.**
  A Dirichlet face pins its nodes to zero unless an electrode claimed them first, and an electrode
  claims a node by containing it - so a node on the face lying on an electrode's surface holds the
  electrode's potential or zero on the last bit. **Measured before building**: a 100 V plate flush
  with a grounded edge, nudged a trillionth of a cell each way, flips the edge node 0 ↔ 100 V and
  leaves **every free node identical to the bit** - no free node reaches a flipped one through an
  uncut arm - while the interpolated potential half a cell off the contact moves **21.9 V**, because
  the bicubic stencil reads the node. Against a conductor lying *outside* the domain the coin
  decides whether it is in the solve at all (9.61 V at the center against 0). A Neumann face is not
  a coin between two values - left free, the node solves to 100.0000 V - and takes no part. SPEC.md
  Amendment 57; `docs/numerics.md`, "A grounded face of the domain is a third conductor".

  `NodesOnSharedFaces` counts these as `BoundaryNodes` under the same code, with their own sentence
  and fix. **Nodes only** (a face node is fixed either way and the boundary is never a cut target);
  the face is the mesh's node plane, not the declared bound; "holds something" is `Agrees` against
  the electrode stripped of its excitation, in every state; an edge carrying an edge profile is not
  grounded; and a face lying in a mirror plane - the axis of an axisymmetric solve included - is
  **not a surface**, since the conductor continues across it; without that, a rod carried past the
  end wall, as the warning advises, still tripped at the corner.

  **Survey: 17 of 44 solved elements trip, all cross-sections** - ring stacks run out to the outer
  wall, the Paul trap's ring, the einzel lens's center tube, the Kingdon wire's ends, and two
  mirrors. Moving **only the face on the wall** by 1e-7 of the extent each way, on the same mesh:
  **fifteen are harmless**, every potential more than three cells from the wall and every figure
  identical to the bit. **The two mirrors are not**: `planar-mirror-pair`'s and `astral-mirror`'s end
  cap is a rectangle with no thickness lying in the grounded edge, written as the same expression as
  the edge, so it exists only because the two agree exactly - 1e-7 of the extent outside, the cap
  is gone and transmission goes 1 → 0. An edge-profile cap is **verified bit-identical** (masks, cut
  links, potentials, flight) and clean, and waits on its own change. `SharedFaceCorpusTests` pins the
  seventeen and still requires zero electrode-pair trips; the einzel-lens figure test now expects
  exactly this warning.

  **Two traps in measuring it, both in `docs/lessons.md`.** Moving the domain itself doubled the
  funnel's rows (its radius is exactly 64 cells) and reported interior volts that were a different
  mesh. And translating whole conductors instead found **a second coin, unrelated to the wall**: a
  single conductor's face on a node plane - the funnel's first and last rings' inner faces sit on
  rows 48 and 6 - makes the arms lying in that plane cut at the side face or graze past to a node a
  cell away on the last bit, worth **4.5e-4** of the funnel's flight time for a 6.4e-6-cell move.
  Cut cells are continuous in one conductor's position only while its faces are off the node planes.
  Recorded as open (SPEC.md item 11), not fixed.

  Mutation-checked seven ways. Boundary pass disabled fails the 12 positive tests and none of the
  controls; profiled edges grounded fails the edge-profile test; grounded conductors counted fails
  the grounded-plate and stage tests; stages ignored fails the stage test; the mirror lift removed
  fails the three mirror tests; tolerance zero fails the six that nudge a face or lean on the lift,
  which is ten tolerances. **Neumann faces treated as grounded first failed nothing** - the mirror
  rule hides a face flush with a mirror, so both Neumann tests were passing for the wrong reason -
  and fails both once each also has a face *crossing* the mirror on a line of nodes, which only the
  Neumann exclusion keeps quiet.

- **`einzel export` was the last reader of a driven cross-section's DC, and it dropped the new
  warning too.** Its 2-D path built one mask from each electrode's DC potential in its own twenty
  lines - the defect `solve` had and lost. Measured over every template against the base build:
  **six driven cross-sections exported every node at zero**, exit 0 (`quadrupole-rf`,
  `linear-ion-trap`, `stellar-ion-trap`, `multipole-guide`, `paul-trap`, `traveling-wave-guide`), and **four exported their DC
  chain and dropped their RF** (both funnels, both TIMS front ends). Both dimensions now go through
  `SolveChannels`, one file per basis channel (`.channelN.vti` when there is more than one); the
  seven static cross-sections export **bit-identically** and the three driven volumes identically
  in value. `mesh.node-on-shared-face` reached
  `run`, `preview` and `solve` and was dropped by `export`; it is now in each file's provenance
  header with its severity, as `run --vtu` writes a density's, and on `ExportOutcome.Warnings`.

  **Moving export onto `SolveChannels` found that function's static arm wrong.** The edge-profile
  fix gave a profiled board a unit coefficient in the *driven* decomposition; the static branch ten
  lines above still read `electrode.Potential`, zero for every shipped profile, and the rasterizer
  multiplies the profile by it. So `einzel solve` on the planar mirror pair solved a mirror **with no
  boards** and printed a peak of 4800 V - the cap's, which looks right. Runs were never affected
  (`Build` takes the other arm). Now `DirectOf`, pinned by a node-by-node comparison with `Build`.

  **And a basis was written as a potential.** A driven channel is a pattern with its leading
  electrode at 1 V; the 3-D export named a lone one `potential_V`, so a quadrupole driven at 500 V
  opened in ParaView with its rods at 1. It is `channelN_V_per_V` now, with the carrying electrodes
  in the header. Mutation-checked five ways: the old DC-only 2-D solve (four tests fail, the
  static and quarter-cell controls pass), warnings dropped from the header (two), from the outcome
  (three), from the terminal (one), and a basis named as a potential (one). The lesson, in
  `docs/lessons.md`: **a fix is a statement about a spelling, and the bug was a question** - after
  fixing one caller, enumerate every place that performs the same construction, not the callers of
  the function that was fixed.

  **Review found that a name is not an identity.** An electrode's name was optional, defaulted to
  `electrode` and need not have been unique, and the static channel was a dictionary keyed by it - so two
  unnamed plates at +100 V and -100 V both exported at -100 V, where every run builds its mask
  electrode by electrode and gets them right. The static channel now builds that same mask
  (`Patterns` returns null for "as declared"), and `ChannelSolve.Holding` reports what each
  declared electrode held **by position**, from the same function the mask is built with. Also
  from review: channel files were named by replacing `.vti` in the whole path, so a project under
  a directory called `session.vti` wrote outside itself or failed; names are now built from the
  stem. Each fix mutation-checked against its own regression. The driven decomposition was
  name-keyed too, so two same-named electrodes in a driven geometry shared one supply in every
  run; that was older than this change and was fixed in its own (#62, below), which made
  names unique within a solve. The export tests now use the names it assigns.

- **A scale in every 3D picture, and why it is a ruler rather than a bar.** Stills
  (`einzel render still`) and the Avalonia viewport now carry a scale indicator in a corner;
  the vector sections have always had a scale bar. **In the angled view a flat bar would
  be wrong**: the camera is orthographic, so a flat bar is exact straight down an axis, but in
  iso each model axis is foreshortened by its own amount - x by 0.87, y by 0.91, z by 0.63 at
  the shipped angles - and one bar would state one scale for three. So the indicator is **one
  arm along each model axis, all the same round length, projected with the picture's own
  matrix**: each shortens exactly as the instrument does, and in a straight-on view the same
  construction is an L-shaped scale bar with the arm that points at the viewer left out. It
  sits in a corner because an orthographic projection gives an axis segment the same screen
  length wherever it is, so it does not widen the frame. **The first version said it "never
  overlaps an electrode", and a review found that false**: the camera fits the instrument with
  a few percent to spare, so a fixed lower-left ruler landed on a plate seen face-on. It now
  takes the corner the drawn instrument covers least - scored triangle by triangle and segment by
  segment on screen, the equipotentials left out because they cover every corner - and is drawn
  over the instrument only where all four are covered. The same review found it **drawn off the
  edge of small stills**: at 32 pixels the minimum text and margin put its origin above the
  picture while `--json` still reported a ruler. A ruler whose whole outline, label included,
  does not fit is now left out and reported absent.

  **Decided once, in `ScaleIndicator` in the command layer, from the matrix the picture is
  drawn with** - a ruler computed from anything else would be a second account of the camera.
  The still draws it through the rasterizer in `StrokeFont`, a line font of digits, units and
  axis letters with no font file (LIC-1, and nothing for a headless runner to lack); an
  unknown character is drawn as an empty box, not dropped, so a gap cannot read as a shorter
  length, and a test walks every label the ruler can write. The length is in the still's
  `--json` (`scaleMm`, `scaleAxes`) and its PNG text chunks; `--no-scale` omits it. Tests pin
  the side view's arms to the framing's own pixels-per-millimeter rule and the iso arms to the
  closed-form foreshortening in the two view angles, not to the matrix the ruler reads;
  mutation-checked both ways (equal on-screen arms fail the iso test, a still without the
  overlay fails the pixel test). **Two things the first draft got wrong**: `G3` would have
  printed a kilometer ruler as `1E+03 m` in a font with no E, caught by the font test before it
  shipped; and the pixel test first demanded a near-black pixel where an antialiased 1.5-pixel
  line centered between rows leaves gray. **Not built**: the WPF viewport's ruler (its camera
  is Helix's own). **Looked at in a live window after it merged**: on five models and every
  named view the ruler measured true, stayed clear of the instrument and matched a still of the
  window's own size in length, corner and arm pixels - and its **text was two thirds the size of
  the still's**, because the layout's text height is a digit's height and the window set its
  text in Avalonia's font with that number as the size, which is an em. Scaling the font to its
  measured digit height fixed the height, and a review of that fix found the label then ran
  about 3 percent wider than the box the layout reserves from the still's glyphs: **two fonts
  for one layout disagree, and the fit check can only measure one.** So the window sets no text:
  `ScaleIndicator.Strokes` hands out the arms, label and letters as one list of polylines in
  `StrokeFont` with their widths, and the window and the still both draw it. Live, every glyph's
  ink box matches the still's to a pixel; stills through the list are pixel-identical to the old
  ones on all twenty model-and-view pairs tried. Measuring the real glyphs also found the box
  short of the micro sign's descender, a pixel and a half into the margin at the default size;
  it now holds every glyph it lays out. Mutation-checked: dropping the descender from the box
  fails the micrometer test and nothing else, and ignoring a stroke's own width fails the
  rasterizer's. While the window was open it also showed the einzel lens's 7 mm tube walls drawn
  as thin tubes with flanges - the faces lying on the solve domain's edge are not drawn, a
  viewport defect older than the ruler and its own change.

- **Two unnamed electrodes in a driven or sequenced solve were solved at the same potential, and a name is now an identity.** An electrode's name was optional, every unnamed one was called `electrode`, and nothing required two in one solve to differ. `DriveChannels` keys each supply's coefficients by name and wrote them with `=`, so the later of two same-named electrodes set both. Confirmed end to end on a deflector of two plates at +2 V and -2 V beside a small driven disk: named, the ion is bent **0.595 mm**; unnamed, or both called `plate`, it flies **1.6e-8 mm** off axis - the deflector switched off, on a run that validated, converged and exited 0. The same in a volume (0.178 mm against 2e-6) and in a sequenced cross-section with no drive. The static control is right (0.5952 mm unnamed), because a static mask is built electrode by electrode; PR #56 found the same dictionary in the static channel's *export* and left this path for its own change.

  **Fixed in the validator rather than by keying the decomposition by position**, because four readers key on the name - the decomposition, ACC-5's loss tally, the diffusive seed-loss ledger and the viewport's electrode count - and a positional key would have fixed the field while an ion lost on either plate was still reported as striking `electrode`. An unnamed electrode is now `electrode-N` after its place in the list (matching the path an error gives, and stable when another electrode gains a name), a repeat's copies `name-0`, `name-1` as before, and **two electrodes in one solve sharing a name are refused** at the second's `name`, once per pair of declarations however many repeat copies collide. `DriveChannels.Decompose` refuses a repeated name too, so a caller that bypasses the validator is stopped rather than given a quieter field. **Within one solve, not across the model**: `astral-3d` and `compact-astral-3d` declare all twenty-two boards in both mirror solves under the same names, which is right - it is one metal - and a model-wide rule would have refused them. The price, stated rather than fixed: unnamed electrodes in two elements share default names as well, each element having an `electrode-0`, and a loss on either is tallied as one surface. None of the 62 shipped templates and examples has an unnamed electrode or a repeated name in one solve, so nothing shipped moves.

  **The same line had a second victim.** One electrode tapping one generator twice - at one phase, or at two phases of a sinusoid, which resolve into the same in-phase and quadrature supplies - wrote one entry twice, and 100 V and 50 V flew *exactly* as 50 V alone. Contributions now add, which is bit-identical wherever an electrode reaches a supply once. Eighteen tests in three files (`ElectrodeNameTests`, `ElectrodeNameValidationTests`, `DriveChannelIdentityTests`); fifteen fail on the unfixed code, the other three are controls, and each of six mutations of the fix fails its own tests. `docs/lessons.md`, "A default every instance shares cannot be a key".

- **An empty environment is not a sandbox, and on Windows it was not one Python could start
  in.** The sandbox gave its child no environment at all (`Environment.Clear()`), so no
  credential, proxy setting or `PYTHONPATH` could reach it - and on an ordinary Windows desktop
  every extension died before its first line: "Fatal Python error: _Py_HashRandomization_Init:
  failed to get random numbers to initialize Python". CPython seeds its hash randomization from
  the operating system's random source at start-up, and up to 3.10 it reaches that source through
  CryptoAPI (`CryptAcquireContext`), which does not work in a process with no `SYSTEMROOT`. On a
  machine where `py.exe` resolves to 3.9.13 that is **ten tests red on `main`**: all six of
  `SubprocessRunnerTests` and four in `Einzel.Cli.Tests` (`ExtensionSurfaceTests` x3,
  `AStudyDrivenByAnExtensionRecordsWhichPythonRanIt`), and `einzel ext register` followed by
  `einzel ext test` fails on every project.

  **Measured before changing anything**, with the sandbox's own `-I -B`: 3.9.13 dies with an
  empty environment and starts with `SYSTEMROOT` alone; with `WINDIR` alone, `TEMP` and `TMP`
  alone, or `PATHEXT` alone it still dies, so none of the three is kept; 3.11.5 starts with
  nothing at all, because 3.11 moved `os.urandom` to `BCryptGenRandom`
  (`Python/bootstrap_hash.c` on the 3.10 and 3.11 branches). **That is also why CI was green**:
  the `windows-2025` runner's default Python is 3.12.10, and all six extension tests passed there
  on every run. A test that needs the machine's Python is a test of the machine's Python, and the
  suite had been checking the one version that does not care.

  The child now keeps `SYSTEMROOT` on Windows - the path of the Windows directory, not a
  credential, a proxy setting or an import path - and nothing anywhere else; Linux and macOS are
  unchanged. `SubprocessRunner.ChildEnvironment` builds the list and is tested directly, both
  branches on both runners, against a parent carrying the variable as Windows spells it
  (`SystemRoot`), the three rejected candidates, `PATH`, `PYTHONPATH`, a proxy with a password
  and a cloud secret; on Windows `TheChildInheritsNoEnvironment` now asserts the whole list the
  child saw rather than only the absence of one planted secret (elsewhere CPython may add
  `LC_CTYPE` at start-up, so the secret is what is asserted there). Mutation-checked: dropping `SYSTEMROOT` from the
  list fails the unit test and the same ten end-to-end tests; adding `WINDIR` fails the unit test
  and the end-to-end list. `docs/extensions.md` carries the per-platform list; SPEC.md EXT-3's
  evidence no longer says "zero inherited environment". After: 1,644 tests, 0 failures, on a
  Windows desktop with Python 3.9.

  **Re-checked on 2026-11-08 on a second Windows machine, where it does not reproduce.** That
  machine's only Python is 3.12.10, which starts with an empty environment through `python.exe`
  and `py.exe` both, and `main` passes all ten tests there, as it does on CI. That confirms the
  measurement above rather than contradicting it: the defect needs a discovered interpreter of
  3.10 or older, and neither that machine nor either CI runner has one - so only a desktop like
  the one it was found on will show it, which is why the fix stays. A defect that needs a
  particular install is not disproved by a machine that lacks it.

Adding a traveling-wave guide or a multipole should need only one more file — axisymmetry, repeats and RF all exist now. If it needs a change below `Einzel.Library`, LIB-1 says the abstraction is wrong — believe it.

Two findings from Stage 1 that bear on the spec:

1. **The turning-point step cap (§11) does not help and slightly hurts.** In a smooth field the flight time is at machine precision with 6 steps and marginally worse with 105. §11's rationale is that "position-error controllers under-refine" at the velocity minimum — but `ErrorNorm` weights velocity error with its own absolute floor, so it is not a position-error controller and does not under-refine. The cap is implemented and on by default (`TurningPointStepFactor = 0.01`) to honor the spec as written; the evidence says it should default to 0.
2. **A field discontinuity is a real error source and must be landed on exactly.** Dormand–Prince stage 4 carries the coefficient −56/15, so intermediate stage samples fall outside the step interval and can land on the wrong side of a field jump even when both endpoints are inside. Handling the boundary as an event took the reflectron from 5.5e-10 to 1.7e-16. A residual around 1e-10 remains and behaves as noise rather than as a controlled error — it is an artifact of idealized *discontinuous* analytic fields and should not appear in solved, interpolated fields, but it is what sets the achievable tolerance on finite-difference tests.

- **A declared gas took no part in any figure of merit, and an example in the release gate could not fail.** Two defects found while adding a thermalization example, both larger than the example.

  **`einzel run` and `einzel test` disagreed on every model with a gas.** The figure-of-merit path built the launch, the field and the detector but never a collision sampler, so it flew in vacuum however much gas the document declared: **4904.4862 µs against 5000** on `gas-flow-carry`. Verified by deleting the gas block and getting an identical answer to the last digit. **This is the second time run and test have drifted** — the first was found and fixed by collapsing them to one implementation, and the gas then arrived on only one side of the seam. A shared entry point is not a shared computation.

  **That example could never have caught it.** It launches its ion at exactly the gas velocity so the transit is `L/u` by arithmetic — and in vacuum an ion launched at that speed covers the same meter in the same 5000 µs. The vacuum answer *was* the expectation, and closer to it than the physical answer.

  **And its tolerance was vacuous.** Expectations compare a *relative* error; that one read `500.0`, written as ±500 µs on 5000, which as a fraction admits any positive answer. Its description said "discriminating far past its ten percent tolerance" — the same misreading, written down. An audit of all 29 corpus expectations found one other at 50%; both are now 10%.

  New: **`meanKineticEnergy`**, because equipartition is the sharpest check the collision models have — an ion left in a gas must reach (3/2)kT whatever it started with — and it was measured only in a unit test, outside the machinery that keeps every other figure honest. Over the ions still in flight rather than the arrivals, since a thermalized packet has no preferred direction and selecting on arrival selects the fast ones. **`CloudFlight.Remaining`** carries them, so a packet that never arrives still has measurable state. The `thermalization` corpus example gives **0.039339 eV against 0.038778** on 240 ions, 1.45% high against a 5.3% standard error.

- **`render animation`, and RND-7 enforced by the interface rather than checked.** The
  requirement is emphatic: an animation "declares an explicit non-linear time mapping —
  playback rate per sequence phase — and the current rate is displayed on screen
  throughout playback. **Neither part is optional.** This is the animation equivalent of
  GRD-1: the artifact may compress, but it may not hide that it compressed."

  **So an animation is asked for through a render spec and there is no `--rate` flag.** A
  model document has nowhere to declare a mapping, so there is no command line that
  produces an animation without one. `--fps` *is* offered, because a frame rate is a
  property of the playback device and changes no claim the animation makes.

  On the shipped reflectron, three phases — 4 µs/s inbound, **0.5 µs/s through the
  turn-around**, 4 µs/s out — give 1.000 s, 4.400 s and 0.995 s of playback. The
  turn-around is **a fifth of the flight and 69% of the film**, which is exactly what one
  rate cannot show. Sixty-five frames; the frame at playback 1.000 s shows 4.0000 µs.

  **The rate has a unit, and two readings.** `us/s`, `ns/s`, `ms/s` — dimensionless,
  since it is a time over a time, and what makes it a *rate* is that the denominator is a
  second of playback rather than of flight, which no dimension can carry. The stamp reads
  `t = 5.000 µs · turn-around · 500 ns of flight per second of playback — 2,000,000x
  slower than real time`: the first converts anything on screen back into flight time and
  carries a unit (GRD-1); the second is the intuition and alone says nothing about how
  long the flight is.

  **Frame times are computed, never accumulated** — one lookup and one multiply from each
  frame's own playback time, so a phase that is not a whole number of frames long cannot
  push error into the phases after it. The final frame is forced onto the end, because
  for a flight the last instant is the one a reader wants. And a frame landing exactly on
  a boundary announces the **incoming** rate, since it is followed by a frame's worth of
  playback at the new speed.

  **A design bug I introduced and the test that did not catch it.** The first version
  handed each frame the part of the flight drawn so far. An analytic model takes its
  extent from the flight, so every frame chose its page from its own prefix — the scale
  changed frame to frame and the ion sat pinned to the edge of a box that grew to meet
  it, which reads as a camera following the ion. Nothing about a single frame reveals it.
  Fixed by handing over the whole flight with an instant to truncate at. **The test
  written for it passed with the bug restored**, because it used the einzel lens — a
  *solved* geometry whose extent comes from its declared domain and never touches the
  flight. Moved onto an analytic reflectron it fails at once. Third time in one night
  that a test exercised a path not containing the line under test.

  Refused: a spec with `trajectory: false` on a trajectory model (the geometry and the
  field are identical on every frame, so the sequence would be one drawing repeated), a
  spec with no phases, a phase that does not advance, a non-positive rate, and a
  mapping a diffusive run cannot reach. Warned about rather than refused: `animation.past-arrival` and
  `animation.stops-short`, because both are legitimate to ask for and neither looks like
  a choice.

  **No video, and that is LIC-1** — ffmpeg is exactly what would be reached for. What
  comes out is numbered vector frames plus a `frames.json` schedule; assembling them is
  an out-of-process step with a tool the user supplies.

  **The field moves too, and finding that it did not was the fourth sighting of one
  defect.** A driven field implements the time-free `IElectrostaticField` as well as
  `ITimeVaryingField` and **answers the time-free one at t = 0 without failing**, so the
  renderer drew the same instant on every frame — after `einzel solve` reporting the DC
  pattern of a driven geometry, the diffusive mode stepping a density through a snapshot
  of the RF, and `SuperposedField` becoming a snapshot when a driven member was summed
  into it. The instant is now declarable (`atSeconds` on a render spec) and every frame
  supplies its own; a section of a driven model carries `render.field-at-instant` either
  way, because a figure of a driven structure is a frame of a film whether or not it is
  drawn as one.

  Checked exactly, over one period of a 1 MHz quadrupole: **20, 0, 20, 0, 20**
  equipotential paths at 0, T/4, T/2, 3T/4, T. The drive is through zero at the quarter
  points so there is nothing to contour; at T it is the *same drawing as at 0, to the last
  bit*; at T/2 the rod pairs have swapped sign. **The contour levels had to be fixed once
  across the animation** — a driven field's range changes through the cycle, and levels
  taken per frame would be spread over rounding noise at a zero crossing and fill the
  frame with contours of nothing. Same defect as a page chosen per frame, in the other
  axis.


  **And a diffusive model is animated as a moving density.** It was refused outright, and
  rightly while a run reported only the density it *ended* with — the frames would all
  have been the same box. Now the command layer runs the transport once with the frames'
  own instants as its snapshot list and hands the renderer the results, as the section
  path already does. On the corpus drift tube over 200 µs the packet **drifts (22 → 100
  mm), spreads (24 → 59 mm), and narrows again at the end** as its leading edge is
  collected — three things a trajectory cannot show.

  **The contour levels are anchored once, and that matters more than the page did.**
  Density contours sit at decades below the peak, and a diffusing packet's peak falls as
  it spreads: anchored per frame the levels would fall with it, the contours would stay
  the same size, and *a film of a packet spreading would show a packet doing nothing*.
  Not flicker — a lie. Anchored across the animation, later frames show **fewer**
  contours, because the density really is lower.

  **Not built: geometry that moves.** A stage may change what an electrode holds and not
  where it is, which the sequencer already enforces, so the conductors are identical on
  every frame by construction. A mechanism with a moving part is not expressible at all.

- **The scaffolded reflectron drew its turning point 105 meters off a 160 mm page**, and
  had done since sections were built. A model with no declared solve domain takes its
  extent from the instrument's own points, and those were the source and the detector
  alone — which in a reflectron are **the same point**, because the ion is caught where it
  launched. The pad was then a tenth of a millimeter around a flight of 1.3 m.

  Found by animating it. **No test caught it because every render test uses a device
  template, and every device template declares a solve domain** — so the analytic branch
  of the extent had no coverage at all. The flight is now included, and the pad comes
  from the extent actually gathered rather than from a separation that is zero. It costs
  nothing: the trajectory had to be flown to be drawn, and it is now flown before the
  page is chosen rather than after.

- **A density can be drawn while it is still moving.** A diffusive run reports the
  density it *ended* with, so a model whose ions have all arrived left an empty box —
  correctly, and uselessly, because the picture worth having is the packet in flight.
  The only way to get one was to shorten `maximumFlightTime`, which gets a packet by
  throwing away everything after the moment being looked at.

  `DriftDiffusion.Run` takes a list of instants and returns the density at each;
  `einzel render section --at-us <t>` draws one. On the corpus drift tube: **0 contours
  at the end, 10 at 50 µs with the packet centered at 49.5 mm, 11 at 150 µs at 102.9 mm**
  — it drifts and it spreads, both visible.

  **The instant recorded is not quite the one asked for, and the figure says both.** A
  diffusive step is set by a stability limit and cutting it to land exactly would change
  the step sequence and so the answer — a high price for an offset of one step. The
  provenance carries `density at t = 50.1302 us, asked for 50 us`.

  **Recording does not perturb what it records**, asserted rather than assumed: the same
  run with and without snapshots is bit-identical in step count, collected ions and every
  node of the final density. An instant past the end is **absent** rather than filled in
  with the final state, because a density never computed is not the density at that
  instant and substituting the last one would make a figure of a finished run look like
  one of a running run.

  The unit is in the flag's name, as `--width-mm` already does it: a bare `--at` would be
  ambiguous between microseconds and seconds by a factor of a million.

- **A dimension is measured, never written down.** The memo's own figures are line
  drawings *with* dimensions, and a section without them says what the instrument looks
  like and not how big any of it is. What a `dimensions` entry declares is **the two
  points it spans**; the length is the distance between them, computed when the figure is
  drawn. `label` names the span — "drift", "bore" — and does not carry the value, because
  a typed number is a second statement of something the model already says and the two
  part company at the first parameter change.

  **The points may be expressions over the model's own parameters**, so a dimension
  describes the geometry rather than where the geometry used to be. Changing
  `turningDepth` from 50 to 80 mm and re-rendering the *same figure spec* gives
  `penetration 50 mm` then `penetration 80 mm`, with no edit in between — which is what
  the test asserts: one spec, two models, two measurements. §9's rule for a model, "every
  placement is a parametric expression, never a baked number", is not weaker for a
  drawing of it.

  Ordinary drafting convention: extension lines clear of the feature and past the
  dimension line, an offset dimension line, arrowheads, and the measurement above it on
  the side away from what it measures. The offset is signed so two dimensions over one
  feature can go opposite ways, and the unit is chosen from the magnitude because one
  figure may carry a 300 mm drift and a 50 µm channel.

- **Two defects and one unresolved one, from trying to write a pulsed-extraction
  example.** The corpus has no sequenced example — the one Phase 4 capability it does not
  exercise — and it still does not, because the run does not complete. But the trip found
  two real defects that are fixed.

  **`CanDoWork` read the base potentials and not the stages**, so a pulsed-extraction trap
  — which holds everything at zero until it switches — was refused as an instrument in
  which nothing could move an ion. That is the **fourth** appearance of one pattern and
  the *third* in this one function: `einzel solve` reporting the DC of a driven geometry;
  `CanDoWork` asking only about DC and refusing the Paul trap; its 3-D arm inspecting
  nothing at all; and now the stages. The advice already written down — "grep for
  `.Potential` the next time something driven behaves as though it were grounded" — does
  not catch the fourth, because it is not about the drive. The wider statement: **a check
  that asks what an instrument is doing must ask over every configuration it has**, and a
  sequenced one has as many as it has stages. The control is asserted too: a sequence
  that never energizes anything is still refused.

  **A stage set to an expression was read as zero.** `CompileStages` built its overrides
  with `Quantity.From(value.Value, value.Unit)` and never looked at `value.Expression`,
  and `Value` defaults to zero — so a stage meant to apply a kilovolt applied nothing.
  The model validated, the field solved, and the run reported an ion that never moved,
  with no diagnostic anywhere, because zero volts is exactly what the *first* stage of an
  extraction legitimately applies. Now refused rather than supported: what an expression
  should mean there is a design question, since the surface it would evaluate against is
  the one the stage is changing.

  **Fixed, and the fix is one line.** `FlightTimeStudy`
  refines by scaling the relative tolerance *and both absolute floors*, and at its deepest
  rung `AbsoluteVelocityTolerance` reaches **1e-11 m/s** — ten picometers per second,
  against thermal speeds of hundreds of meters. For an ion starting from rest the
  normalized velocity error is then unsatisfiable at any step size, so the step halves 63
  times. Isolated by tightening each of the three alone: only the velocity floor
  reproduces it, and that floor is what stops `ErrorNorm` being a position-error
  controller. `einzel preview`, one run, gives **2.9106 µs against a closed form of
  2 + 0.910572113** — the model was always right.

  Holding the floor leaves the reflectron **bit-identical** and makes its interval **17×
  narrower** — a measured residual instead of a saturated floor. It also broke the test
  documenting `convergence.at-resolution`, and the reason is the part worth keeping:
  **that model's bit-exact rung agreement depended on the ladder over-tightening the very
  floor at issue** — the test had been asserting a coincidence. Nothing reachable through
  the study's API reproduces the collapse, so the rule was given a name,
  `FlightTimeStudy.ConvergenceResidual`, and is tested directly on runs that agree to the
  bit. **A rule that can only be exercised by a coincidence is a rule with no test.**

  **`sequenced-extraction` ships** — the corpus's first sequenced model, and Phase 4's
  sequencer in the release gate for the first time. Predicted 2 µs + 0.910572113 µs,
  measured **2.9105718, 1.0e-7 out**: the finite plates and the grounded boundary, not
  the sequencer. Corpus 30 → 31. Full diagnosis in `docs/lessons.md`.

- **A pushed packet got faster, and the measurement redirected the work.** The pair sum is
  O(N²) and the field evaluation O(N), so the sum is the obvious target. Measured first:
  on a solved **volume** at 240 macroparticles the sum is **27% of a stage** and the
  tricubic gather is 73%; on a **cross-section** it is 71%. So vectorizing the sum is worth
  1.04x on the volume and 1.93x on the cross-section, and spreading the field loop across
  cores is worth 1.64x on the volume and nothing on the cross-section. Both built; the
  choice between them is **timed at the first stage** rather than guessed from the member
  count, and the automatic choice matches or beats the better forced one in both cases
  (226 → 113 ms and 525 → 319 ms end to end).

  **The vectorized pair sum** compacts the active members first (no branch in the inner
  loop), keeps structure-of-arrays in pooled buffers, and puts j across the lanes so the
  symmetric half falls out — the reaction on each j is a lane, the action on i is one
  horizontal sum. **434 Mpair/s against 140 scalar** at 240 members, 3.33x at a thousand,
  against a 4-wide vector. The scalar rate is flat at 140 across a thirtyfold range, which
  is what says the measurement is of the arithmetic rather than the cache.

  **CMP-1's reference is now selectable, not merely retained.** A scalar implementation
  nothing can run is one nobody can check; `CoulombInteraction.Kernel` is how a test reaches
  it, and the two agree to 3e-15 of the acceleration scale over nine sizes, with members
  inactive, with a pre-loaded accumulator, and on Newton's third law. A deliberate mutation
  fails 10 of 16.

  **The parallel field loop is bit-identical however many cores run it**, because nothing is
  summed across members — asserted on 96 members over 48 steps on 16 cores, every final
  position, velocity and flight time equal to the last bit. The mutual force is deliberately
  *not* parallelized: splitting a symmetric sum across threads would make the accumulation
  order depend on the thread count.

  **And the inner loop now allocates nothing**, from 504 bytes a step. Twenty-two arrays a
  step were pooled — including the Runge–Kutta stage weight lists, which are *constant*
  rather than merely poolable. That left exactly 504 bytes still there, **invariant with the
  member count**, which is what identified it: seven stages × 72 bytes is the closure of a
  lambda in the `if (parallel)` branch the serial path never takes. **A lambda's captures
  are hoisted when the method is entered, not when its branch is taken.** In
  `docs/lessons.md`, with two others: a benchmark run a handful of times measures the
  warm-up, and measure which half is slow before optimizing the half you assumed.

- **The trap's capacity question, asked of the volume and answered no.** Thirteen runs: a
  cooled 3 mm slice held by the axial well, ramped at 16,700 u/s through the stability edge
  in the paper's helium, against matched cross-section runs. **Every pushed width lies inside
  the no-push realization spread of its own configuration** — cross-section 0.403/0.434 with
  no push against 0.434 at 400×; volume 1.320/1.531/1.597 against 1.421, 1.539 and 1.575 —
  and the median moves 0.005 u in the cross-section. The 240-macroparticle volume runs carry
  a `spacecharge.softening` violation, so they were re-run at the 660 the warning names: 1.401 u,
  inside the spread and *lower* than before. A null that survives removing its own caveat is
  worth more than one that has not been tested against it.

  **Three findings came with it, all methodological.** A **bootstrap over one realization is
  not an error bar** in a chaotic ensemble — it called two no-push runs differing only in
  cloud seed significantly different, which is how the first "19% broadening" was retracted;
  independent seeds are the error bar. The perturbation is **chaotic rather than mean-field**:
  per-ion ejection moves 1.63 u rms at 24,000 ions and 1.74 at 96,000, a ratio of 1.07 for
  4×, correlation 0.53 — decorrelation, saturating, so differencing two runs cannot measure
  the force. And **the peak width here is the mesh, not the third dimension**: the volume runs
  at 1 mm because 0.5 mm takes minutes, and the cross-section at 1 mm gives 1.391/1.562 —
  the volume's range, from a geometry with no axial motion at all.

  **What the axial well demonstrably does is hold the cloud against diffusion.** None lost in
  a 500 µs hold with it; **88 of 240 lost without it and no space charge at all**, 121 at
  96,000 ions. Mean free path 6.9 mm, so diffusion spreads ~17 mm in that time. That is the
  thing a cross-section cannot show, and it is why the axial sections exist.

- **A face on the edge of its domain was never drawn, and no closed 2-D outline ever had its
  closing segment.** Found from the einzel lens template in the viewport and `render still`:
  each tube is a rectangle from the 5 mm bore to the domain's 12 mm outer radius, and the
  entrance and exit also reach the domain's two ends - and all three drew as thin sleeves with
  an annular flange at each gap, a 7 mm wall reading as a thin-walled tube.

  **The cause was the sampling, not the shape.** A 2-D conductor is the zero level set of its
  signed distance, traced over its solve's domain, and marching squares counts a sample equal
  to the level as inside. A face on the domain's last row of samples has nothing sampled past
  it, so no crossing to find, and the outline stays open there. **The vector section had it
  worse**: its page is the domain, so those faces lay on the frame, and an outline is drawn
  filled - an open path filled is closed by a chord, so `render section` drew each tube as a
  wedge.

  **Traced as the solve holds it.** `HeldConductor`, used by both renderers, clips each
  electrode to the domain at every edge that is not a mirror - the larger of its signed
  distance and the distance outside the domain - inset a millionth of a sample step so the row
  on the edge counts as outside. **A mirror ends nothing**, since a conductor continues across
  it by symmetry, and which edges are mirrors is asked of `GeometryBuilder.IsMirror`, the
  function the mask is built from. **A conductor clear of every clipped edge traces exactly as
  before**, to the bit: 0 of 361,501 samples differ. And **a sheet has no interior to close**:
  the planar mirror pair's end cap is a rectangle of no thickness lying in the grounded edge,
  which clipped and inset would vanish, so a conductor with no sample inside it is traced from
  its declared distance as it always was. Padding the sample grid past the domain was the
  obvious fix and is wrong twice over - it draws a conductor carried past a grounded edge, as
  `mesh.node-on-shared-face` advises, out to a declared extent the solve never held, and it
  wraps that cap, zero on the edge and positive either side, in a second copy of itself.

  **The second defect was underneath, and only an expectation with a ceiling saw it.** A test
  asked each lens tube for the volume its mesh encloses, against Pappus inscribed in the
  viewport's 48 facets - and the entrance came out at **1.0008** of it, which an inscribed
  solid cannot do. `Contours` drops a closed run's repeated first point and sets `Run.Closed`;
  `Surfaces.Revolve` and `Extrude` decided closure by looking for the repeat, on the strength
  of a comment saying `Contours` provides one. It never has, so **every closed outline the
  viewport revolved or extruded, since it first drew conductors, lost its closing segment** -
  a slit one sample wide down a prism, a band missing from a ring, and the density shells the
  same. Their tests built profiles by hand, with the repeat, and so tested the comment. A
  traced tube had 96 open edges and has none; overloads taking the `Contours.Run` read its own
  flag, so the right spelling is the short one.

  | | before | after |
  | --- | --- | --- |
  | lens tubes, outer wall along the middle third | absent (radius 5.0 only) | 5.0 to 12.0 mm |
  | entrance and exit, end face on the domain's ends | the bore's rim | an annulus, to within the one-cell corner cut |
  | enclosed volume against inscribed Pappus | not a volume (open surface) | **0.99755 / 0.99847 / 0.99882** |
  | lens section, conductor outlines closed | 0 of 6 | 6 of 6, out to the frame |
  | a traced outline revolved, open edges | 96 | 0, Pappus to 1e-12 |

  Under one by the cell marching squares cuts from every corner, wherever the corner is. A
  cross-section's prism stays uncapped, and a conductor against a mirror stays open, both
  asserted.

  **Surveyed against the build before it**, by `einzel export --mesh` on every template and
  example with a 2-D solve - 35 models, the four diffusive ones (the PNNL funnel and three TIMS
  templates) left out because the viewport's density run outlasts a ten-minute cap in either
  build. **962 conductors are identical; 167 keep every vertex and gain only the closing
  segment; and the 161 whose outlines changed all reach a grounded domain edge** - the lens
  tubes, funnel and traveling-wave rings out to the wall, the Kingdon outer cylinder, the Paul
  trap's ring, the slit's jaws, and the linear traps' housing and detector walls, which were
  drawn as single sheets and are now the slabs declared. Both mirror pairs' caps and boards are
  identical, and so are the Paul trap's endcaps, which touch only the axis. Volume solves were unaffected - each conductor is extracted over its own padded
  box, and no shipped volume template declares one past its domain. `einzel export --mesh`
  goes through the viewport and is fixed with it. Mutation-checked: tracing by the declared
  distance again fails the four viewport tests, the section test and the helper's
  grounded-edge test, and leaves passing the four that pin what the fix must not change
  (clear of the edge, against a mirror, a sheet, which edges are mirrors); handing the
  viewport bare points again fails the volume test and nothing else.
  `docs/shell.md`, `docs/rendering.md`, `docs/lessons.md`.

- **A parallel study was billed one evaluation's memory, and mean-field space charge was billed
  none.** Two gaps in `einzel estimate`'s memory figure that #55's measurement left, both
  measured rather than argued.

  **A study holds one evaluation for every evaluation in flight.** A scan runs its points and a
  tolerance sweep its draws - then its attribution - up to `maxParallelism` at once, one per
  processor when the study does not say, and each compiles and solves its own model. `ForStudy`
  multiplied the time by the evaluation count and left the memory at one evaluation's, so a
  sixteen-way scan was billed a sixteenth. It now reports `inFlight` and
  `memoryMiBPerEvaluation` beside the product, capped by the work (a five-point scan holds five)
  and, for a sweep, the wider of its two phases; an optimization and a boundary search hold one.
  **The count is asked of the drivers, not restated**: `ParameterScan.InFlight` and
  `ToleranceStudy.InFlight` sit beside the loops they describe and read the one
  `Parallelism.Degree` those loops run at. `StudyInFlightTests` also runs both drivers on the
  study's own document with an evaluator that counts the calls inside it at once - 2, 3 and one per
  processor for three scans, 2 and 3 for two sweeps, the estimate's numbers. Its first version ran
  at a `maxParallelism` of 4, where a driver ignoring the setting runs one per processor and looks
  identical on a four-core runner; that mutation was caught only on a sixteen-thread machine. And
  at one per processor the last evaluation waited half a second for the pool to inject a thread
  and read 15 of 16, so the test raises the pool's minimum for the run: it measures the driver,
  not the pool.

  **And an evaluation is billed at the dearest end of the study's range**, as its flight already
  was sampled there. Found in review, and it bites on ordinary studies: the shipped mirror pair's
  solve runs to half the separation, so a 700 to 800 mm scan crosses a power of two in the mesh
  and its far end holds 4.6 MiB against 2.3 at the declared 767. The memory statement and the
  element timeline are now one function `Execute` and the range ends both call. The comment beside the parallel loop said a 34 M-node volume was
  1.6 GiB an evaluation: **34 M nodes at the old 48 bytes a node**, a figure restated from a
  constant that stayed when the constant was found five times low. It points at the estimate now.

  **A self-field is 62 bytes a density node, charged once.** Mean-field keeps its potential, the
  density it was solved for and a mask - 25 bytes a node - and refreshes a plane Poisson solve as
  the density moves. Measured live over a five-microsecond flight it adds **61.3 to 61.4, flat
  from 66 k to 1.05 M nodes**; two species add 69.3 to 69.4, the same solve plus the summed
  charge's array; a cylindrical bore whose grounded wall lies inside the density grid reads 59.3,
  so the figure holds where the self-field's mask fixes every absorbing node. The diffusive
  constant's own remarks said "a mean-field solve adds its own grids", and nothing was charged.

  **The first measurement read 25, and nothing about 25 looked wrong.** One step is the right
  measurement for a plain diffusive run, whose every array exists by its first step - and the
  harness's one-step shortcut read the self-field at exactly the arrays it keeps, flat across a
  sixteenfold range. But the first Poisson solve is done before the stepping loop, and every later
  one solves on top of the step's arrays; one step never reached one. `SelfFieldMemoryTests` now
  asserts a refresh inside the loop as well as the value.

  **Debug holds one array more**: 68.7 to 70.1 against Release's 61.4, a local kept to the end of
  its method. CI tests Release, so the band is main's 0.90 to 1.02 there and Debug is allowed the
  eight bytes. **And the first reading in a process is an outlier** - about 300 KiB above the
  next four, one-time allocation on the first self-field solve - which is why this test keeps the
  middle of five where `SolveMemoryTests` keeps the middle of three: it reads a difference of two
  peaks, and the middle of three would rest on one further outlier. One failure in about thirty
  runs, inside a mutation run, was not reproduced idle or with every core loaded; every reading is
  now printed.

  **`tools/memory-harness` measures both quantities, one fresh process each**, because sampling the
  live set forces the collections that keep the working set down. On main it agrees with the
  estimate's live figures to within six percent, and puts a number on the remark beside them:
  **an unconstrained solve's working set is 2.1 to 2.2x its live set on a plane and 2.3 to 4.5x on
  the shipped volumes**, growing with size; a diffusive step 1.03 to 1.12x.

  **Eleven mutations, each caught by the test written for it**, including one in the engine - the
  self-field keeping one array more - caught by the live measurement alone. Found on the way and
  recorded rather than fixed: a trajectory model whose sequence enters a `diffusion` phase is billed
  nothing for its density, because the estimate asks the model's own mode. SPEC.md GRD-8 and item
  10; `docs/cli.md`, `docs/lessons.md`, `tools/memory-harness/README.md`.

- **The cross-platform shell edits a model, through the journal, and the Windows one is being
  retired.** Decided 2026-11-09: the Avalonia shell survives and `Einzel.Wpf` is deleted once
  nothing is left that only it has (SPEC.md Amendment 53, item 5). The first two of four steps:

  **The session and six view models moved to plain `net10.0`**, into
  `src/Einzel.Shell/Presentation/`. They held no WPF type - `Einzel.Commands` and
  `System.ComponentModel` were their only references - so the move was a namespace. The WPF
  project compiles them from there rather than keeping a copy, so the two windows run one
  source until WPF goes, and an Avalonia type creeping into one of them would fail the WPF
  build. Two WPF test classes moved with the code they test and now run on Linux.

  **The Avalonia window had been going around the session.** It called `ViewportCommand` and
  `OutlineCommand` itself: the right picture, and nothing behind it - no journal, so nothing a
  person did could be undone or seen by an agent on the same model, and no record of the
  commands, so the one window meant to run everywhere was the one surface whose actions could
  not be read back as something to type (Amendment 25). Now every action goes through
  `ShellSession`, a watch included (`WatchAsync` takes the window's own progress listener).

  **The model tree edits.** The rules a person meets at the keyboard are in
  `ModelTreeViewModel.Commit`, where they are tested without a window: a box left as it was
  records nothing (commit is on lost focus, so tabbing through the tree would otherwise write
  an entry per row); numbers parse invariantly, so `4,5` is refused rather than read as 45; a
  derived parameter is refused by name; out of bounds applies and the tree stands with the
  complaint against it. Each rule was broken on purpose and fails its own test. In the window,
  an edit re-reads the tree, which replaces every row - and the box committed with Enter then
  loses focus on its way out, carrying the value just applied against a row still showing the
  old one; committing that would journal the same edit twice, so a row the tree no longer
  holds is ignored. **Checked in a live window through UI Automation**: one edit, one journal
  entry under `human:<user>`, the derived gradient moving with it, the viewport redrawn; 500 mm
  against a 200 mm bound applied with the red line naming the bound and the last picture kept;
  undo back to the value before. The WPF shell's view model could always undo and nothing in
  its window called it; the Avalonia one has the button.

  **The viewport takes a new scene.** `SceneView.Scene` was init-only, recorded as "the next
  piece of work"; `Replace` hands a scene to the render thread, which releases every buffer
  and uploads the new layers, drops a watched frame of the old instrument, keeps the named
  view and refits the frame. Redraws are numbered so the slower of two quick edits cannot land
  last.

  **The shell process formatted numbers in the desktop's locale.** It turns globalization back
  on because a window needs it, and that turned the locale on too: `OutlineCommand.BoundsText`
  printed `0,1 to 20 kV` under a German desktop, beside a box that refuses `0,1`. Fixed there,
  and then at the level it belongs: about 265 interpolated strings below the shell format a
  number without naming a culture, because in the CLI - globalization-invariant by build
  setting - none is needed. `Program.UseInvariantNumbers` makes the current culture invariant
  on every thread at startup and keeps the culture data, which is what the CLI's setting was
  doing for it. **The analyzer for this never fired, for two reasons**: CA1305 is silent
  wherever globalization-invariant mode is on, which is every assembly here, and it does not
  look inside interpolated strings. Building the libraries with the mode off found two sites,
  both in the scan's out-of-bounds warning, fixed too. The shell's tests now run with
  globalization on, as the shell does, so a decimal comma can be tested at all - and turning
  it on immediately flagged a culture-sensitive `ToString` in an existing shell test.

  **A review found the redraw racing itself.** Each edit started its own solve, and the stale
  ones stood down only after they had paid for themselves; a watch could start while an edit's
  redraw was still computing and draw its packet over the old geometry. `Coalescing` now runs
  the redraw one at a time and folds requests made meanwhile into one more run - live, three
  quick edits gave two redraws with the window answering in under a millisecond throughout -
  and Watch run is enabled only while the viewport shows the document as it stands. The value
  boxes are named for their parameters, with unit and bounds as help text, for a screen reader.

  Left for the next two steps, in SPEC.md item 5: results, regime, sequence, project and
  extension panels as tabs; orbit, pan and zoom, which Helix gave the WPF viewport for nothing;
  then deleting `Einzel.Wpf`. Details in `docs/shell.md`, "The session moved, and the window
  stopped going around it".

- **The cross-platform shell has every panel the Windows one has, and the viewport turns,
  moves and zooms.** Step 3 of retiring WPF (SPEC.md item 5). Results, regime, sequence,
  project and extensions are tabs beside the journal, over the view models they had in WPF.

  **Results and regime run the model, so they run in the background.** The WPF shell ran both
  on its UI thread behind a wait cursor - minutes of a frozen window on a volume model.
  `ShellSession.ResultsAsync` and `RegimeAsync` record the command and reconcile the journal on
  the caller's thread, as `ViewportAsync` does, and the view models' `RefreshAsync` fill their
  lists back on it. A refusal comes back as a status line; an edit made while one runs is noted
  rather than prevented. The cheap three read when their tab first opens, because each read is
  journaled and a journal that opens with five unasked reads buries the asked ones.

  **Orbit, pan and zoom live in `ViewportCamera`, where they are tested.** Zoom and pan are a
  scale and shift in clip space after the fitted frame, so an untouched camera is bit-identical
  to a still and the ruler stays true when zoomed. An orbit keeps the scale and center rather
  than refitting, because a refit makes a 100 mm rod turned end-on fill the screen; named views
  and Fit refit exactly; an edit keeps the zoom. Five of six mutations each fail their own
  test. **The sixth survived because the code was redundant**: widening the depth to the scene's
  reach can never matter, since the frame's depth is twice its largest half-extent and a box
  fits in a sphere of the square root of three times that - so it was deleted, not kept
  untested. **The live window caught what no test could**: dragging right turned the
  instrument the wrong way, measured as a plate's near corner moving 53 pixels left; it now
  follows the cursor, and Iso restores it to the pixel. Checked by posting mouse messages to
  the window, which reach the same input path a mouse does, since this session has no input
  desktop.

  **A review found a run could mix two revisions of its model, below the window.** The results
  command read the file three times, and a run three more - to validate and hash it, to
  compile it, and at the end for the manifest's schema version - so an edit landing mid-run
  gave a manifest whose hash was of one document beside a run of another (PRJ-3), and an edit
  that left the model invalid failed a run that had finished. Each reads once now, and results
  refuse a run whose manifest hash is not of the text they read. Tested by editing from inside
  the run's "solving" announcement, which lands after its read at a known moment; the
  diffusive example discriminates, since the end-of-run read was in the diffusive, sequenced
  and multi-species paths and not the ordinary one. In the window the tree closes while results
  or the regime run, a full run re-reads the project view, and an edit afterwards marks what
  they show as of the earlier model.

  Left: step 4, deleting `Einzel.Wpf`. Details in `docs/shell.md`, "The five panels, and the two
  that run the model" and "Orbit, pan and zoom".

- **One shell, and the question to ask before deleting a project.** Step 4 of retiring WPF
  (SPEC.md Amendment 53, item 5): `Einzel.Wpf` and `Einzel.Wpf.Tests` are gone, 3,575 lines,
  2,819 of them the window. What it leaves is **no `net10.0-windows` target anywhere in the
  solution, no skipped test project, and `HelixToolkit.Wpf.SharpDX` out of
  `Directory.Packages.props`** - the bet Amendment 26 took knowingly on a library archived
  since December 2020, called in by a question it was not taken on. The suite is **1,795 tests,
  0 failures, 0 skipped**, every one of them run on both CI runners; `einzel-shell` now
  publishes for `linux-x64` as well as `win-x64`.

  **The question before deleting a project is not whether its code is still wanted but
  whether anything it asserted is asserted nowhere else.** Most of `Einzel.Wpf.Tests` was
  covered - the view models had moved to `Presentation/` with their tests, and the watch is
  `WatchedRunTests` on both runners. **Three were not, and they were about a type that is
  still live**: they were written against `Einzel.Wpf.ColorRamp`, a *copy*, and what they
  were really about is `Einzel.Commands.ColorRamp`, which the port had left with no tests at
  all. `ColorRampTests` in `Einzel.Cli.Tests` now points them at the live type - WCAG
  contrast above 3.0 for both ramps against the viewport ground, Rec. 709 luminance monotone
  over 65 samples (which is what stops viridis being "improved" into a rainbow later), and a
  degenerate energy range giving the middle of the ramp rather than a division by zero, with
  a spread range as the control. Two mutations fail them. **A test that only ever ran against
  a copy was testing the copy**, and deleting the copy is when that becomes visible.

  **The boundary test keeps the deleted names.** `ShellBoundaryTests` had become a `[Theory]`
  over two shells with a `windowsOnly` arm; it is one case again, and `ShellNames` still
  carries `Einzel.Wpf` and `einzel-shell-wpf`, because **a rule forbidding a reference to a
  shell should keep forbidding one that was deliberately removed** - the cheapest way for a
  deletion to be undone is for somebody to add the reference back, and removing the names
  would make the test quietly narrower than the rule it enforces.

  **And the claim that nothing was left that only the WPF shell had was wrong twice over**,
  which a review of the deletion found. The WPF toolbar also carried a **Stop** button for a
  watched run, and a **color legend** under the viewport saying what energy and potential
  the colors stood for. **Neither is a §16 view and neither had a test**, which is exactly
  how they were missed: the comparison was drawn up by walking the eleven required views and
  the deleted project's tests. **A list drawn up from a requirements document does not cover
  what a window grew that no requirement asked for.**

  **Stop is cooperative and keeps what it drew.** A density step is not interruptible part
  way, so stopping declines to take the next one and the run ends where it stands; the packet
  on screen is where the run had got to and is the reason somebody pressed it, so the status
  says the run is partial rather than the drawing being taken away to say so. **The token has
  to reach the listener, not only `Task.Run`** - `Task.Run`'s token decides whether the work
  ever starts and is never consulted again once it has, so a watch canceled a second in would
  run to completion with a Stop button doing nothing visible for twenty minutes. The run
  offers to be interrupted at one place, when it asks the listener whether it wants a frame,
  so `ShellSession.WatchAsync` wraps whatever listener it is given rather than asking each
  caller to remember. The regression test asserts the **step count** against the same run
  unstopped, because a token reaching only `Task.Run` passes any assertion about the exception
  alone, and it fails with the wrapper removed.

  **The legend is GRD-1 applied to a drawing**: a color standing for a number is the one
  place a reader cannot recompute it. `ViewportPicture.Scales` decides the rows in the command
  layer, because **the ends are not the observed range** - the potential ramp is symmetric
  about ground, so a lens holding 0 and 500 V is drawn on a ramp running -500 to +500, and the
  WPF window kept that rule in a comment in its own code-behind. Five mutations fail the five
  tests. It also exposed a wrinkle rather than creating one: the equipotentials anchor on the
  solved field's extremes and the metal on the peak each electrode reaches, and contour levels
  chosen inside the domain generally do not reach the electrodes - so there is **one row per
  span actually drawn**, collapsing to one `potential` row where the two agree to a rounding.
  Whether the two layers should share a span is a separate question about the picture, and
  changing it would move every still, so it is recorded rather than done under a legend fix.

  Eleven documentation sites were corrected with it, and the shape of what was wrong is worth
  keeping: nearly all of it was **present tense about a thing that had become history**.
  `docs/shell.md` opened "WPF on Windows", `docs/architecture.md` said invariant 1 forbids
  referencing `Einzel.Wpf`, the §16 register row credited the 3-D viewport to Helix Toolkit
  3.1.2, and a doc comment in `Einzel.Render` said a zero normal behaves one way "in either
  window". History is kept where it explains a decision - the Helix section, the globalization
  reversal, the camera defects - and marked as history rather than read as the current state.

- **The Paul trap gets what a real one has - endcap holes and a stretched spacing - and a
  published three-program comparison; and a review of the first write-up found four of its
  claims had not been measured.** `paul-trap` takes `endcapEntranceHoleFraction`,
  `endcapExitHoleFraction` (a bore on each endcap's axis, as a fraction of the endcap's radius so
  it cannot reach the edge) and `endcapStretchFraction` (both endcaps moved outward, every surface
  keeping its shape). All default to zero, and at zero the solved field is the earlier
  template's to the bit.

  | holes 0.175 of the endcap radius (0.595 mm), stretch 0.107 | octupole A4/A2 | r0_eff | ejection edge, q_eff |
  | --- | --- | --- | --- |
  | ideal | +0.90 % | 3.9983 mm | 0.9056-0.9058 |
  | one hole | -0.59 %, hexapole -0.89 % | 4.0086 | 0.910 |
  | two holes | **-2.10 %** | 4.0189 | **0.917-0.920**, +1.3 % |
  | two holes and the stretch | -0.50 % | 4.2516 | 0.914-0.916 |

  Those edges are one ion's, bisected; on a cloud of 200 they are 0.9058, 0.9102, 0.9176 and
  0.9146 (below).

  **One hole opens a hexapole band** at q_eff 0.785-0.790, where an ion held just below has
  3 beta_z = 1.980 - the order predicted from the broken symmetry - at 20 and 40 cells per r0.
  **Two holes open the octupole's band at q_eff 0.810, given 800 cycles** (2 beta_z + 2 beta_r =
  1.979 just below it); 200 cycles show nothing, the ideal trap loses nothing at 2000, and holes
  plus stretch, with a quarter of the octupole, need 2000. The first draft said the band "does not
  come back with two holes": a statement about the hold.

  **Forbes et al. 1999 as a test** (`PaulTrapForbesComparison`): one ion in the ideal trap at
  q_z = 0.400, flown in SIMION, ITSIM and ISIS and tabulated. The secular lines reproduce - 161.02
  and 78.43 kHz against 161.0-161.1 and 78.4-78.7, asserted inside the published spread. **The
  tabulated excursions do not, and neither does the ideal field**: about 1.0 mm and 1.5 eV in all
  three programs, 0.52 mm and 0.54 eV integrating the ideal quadrupole directly from the paper's
  stated start, which Einzel matches to under 0.4 um. Recorded as a disagreement with the table, not
  tuned away. Against published numbers, not a licensed SIMION run (SPEC.md Amendment 6, note).

  **The re-measurement story, which is most of what is worth keeping.** The holed edge first
  came out at 759 V on one platform and 762.5 V on another, and the first suspect was the loss
  criterion - counting an ion held by where it was at the last instant, which in a holed trap
  could count one that swung into a bore and back. **It was not that**: the two criteria agree
  on every flight compared. Scanned in 0.25 V steps instead of bisected, **the holed edge at 200
  cycles is a ragged strip** - held amplitudes above the first lost one, 759.25 to 762.50 V on
  that geometry - and the bisection's fifth midpoint, 762.5 V, sat on the last held island, so
  **one marginal flight was the whole Windows/Linux difference**. Held 800 cycles the strip is
  under a volt.

  **Then a second review found the write-up of that still claimed too much, in four places.**
  - **"A tolerance of 1e-8 or 1e-10 moves no edge" compared each run with itself**: the flight
    helper took `relativeTolerance` and passed the integrator a constant. Wired through, the
    ideal trap's bracket is identical at all three, and **two holes give 759.38, 758.59 and
    758.01 V** - q_eff 0.9194, 0.9184, 0.9177. So "held 800 cycles the edge is one place" was
    wrong too: for two holes it is a strip at 800 and at 2000 cycles (757.50 first lost, 758.25
    last held, with finer islands above), and what is published is 0.917-0.920, not a 0.2 V
    bracket. A test now checks the tolerance reaches the integrator, by step count; reverting
    the wiring fails it.
  - **The bore was kept off the mesh's node rows by a sixteenth-of-a-cell offset, and the test
    of it never crossed a row** - its probe declared 0.5 mm and the offset moved the face to
    0.5125. The offset is gone: it protected only some fractions, **made the geometry depend on
    the mesh** (the 20- against 40-cell comparison compared bores 6.25 um apart) and jumped the
    bore from 0 to 12.5 um as the fraction left zero. The bore is exactly the declared hole, and
    the shipped 0.175 sits 0.24 and 0.48 of a spacing clear of a row at the two meshes. **Crossing
    a row for real measures a step, not a rounding**: 0.215 V of 400 applied for a nanometer of
    bore at the 0.5 mm row, 1.48 V at 1.0 mm, and no warning. That is the open single-conductor
    coincidence (SPEC.md item 11), now with a worked case and a test that fails when it is fixed.
    With the geometry fixed across meshes the mesh moves the two-hole octupole 9.4e-4, not the
    6.1e-4 first reported.
  - **`entranceStop` existed only while the entrance hole was open**, so an ion behind a closed
    endcap, or leaving through the outer radius, could coast out and read as confined. Flown:
    released beside the ring at r = 7.5 mm it ends a meter away with a held ion's outcome. Both
    `entranceStop` and a new `outerStop`, a cell outside the mesh, are always present now and fix
    no node - the zero-hole field is still the old one to the bit - so every exit is itemized.
    Whether an ion from inside ever takes the gap is not shown; released in the gap it strikes
    an endcap.
  - **"Bit for bit against the pre-change template" was asserted against a document that still
    carried the new expressions.** The test now rebuilds the old geometry from the old
    expressions, written out, with the new parameters removed so a leftover reference cannot
    compile. What it cannot assert is that the transcription is the old file; that was checked
    once by solving the old file itself.

  **Whether the stretch brings the holed edge back was "not resolved", and the reason was the
  method.** In effective q the linear boundary is the same for every geometry by construction,
  so the difference is nonlinear and one ion's fate near the edge is a coin: the two bisected
  strips are each as wide as the 0.003 between them. Measured instead on a seeded cloud - 200
  ions from rest in a 0.13 mm ball (the size of a 300 K cloud), each at its own RF phase, the
  same ions in every geometry; the edge is where the loss fraction crosses 50 percent, with a
  bootstrap interval:

  | 200 ions, 800 cycles | edge, q_eff [95 %] |
  | --- | --- |
  | ideal | 0.9058 [0.9054, 0.9062] |
  | one hole | 0.9102 [0.9099, 0.9105] |
  | two holes and the stretch | **0.9146** [0.9144, 0.9148] |
  | two holes | **0.9176** [0.9174, 0.9179] |

  **The stretch brings the two-holed edge back by 0.0030 of q_eff, a quarter of the 0.0120 the
  holes moved it**: 0.00299 with a standard error of 0.00006 over eight paired clouds, and 0.0027
  to 0.0037 under every control - tolerances of 1e-8 and 1e-10, eight clouds, a 2000-cycle hold,
  40 cells per r0. The ideal trap loses the same ions at every tolerance; with holes 73 of 1024
  flights change sides and the edge moves under 0.0002. **Two controls found something.** The
  hold moves both holed edges down by 0.0006 between 800 and 2000 cycles - more than their
  intervals, and together, so the step is unchanged - and the standard deviation between clouds,
  0.00015, is half again what the bootstrap implies, so the between-cloud spread is the error
  bar. **A stretch series at fixed holes** (0, 0.0535, 0.107, 0.160, 0.214) gives 0.9176, 0.9161,
  0.9146, 0.9132, 0.9123: five separated intervals in order. **And it does not follow the
  octupole alone**: A4 goes -2.10, -1.10, -0.50, -0.18, -0.23 percent - the test written
  expecting it to rise at every step failed at the last - while the edge goes on falling with
  the 12-pole. Twice the shipped stretch recovers under half of what the holes did. `q_eff`
  takes out the stretch's 11 percent change of scale; the cloud is the same in millimeters and
  the hold in cycles. Asserted on 64 ions in `PaulTrapEndcapHoleEdge`, with the order as
  separated intervals.

  **Every number that moved, moved because the bore did** (0.6075 to 0.595 mm): octupole -2.20
  to -2.10 %, two-hole edge bracket q_eff 0.9180-0.9182 to 0.9183-0.9185, the 200-cycle strip's
  top 762.50 to 761.50 V, the stretched holed trap's lines in the Forbes run 141.32 and 69.28 to
  141.34 and 69.30 kHz. Not built: the resonance-ejection scan through the exit hole. Not
  sourced: the hole size and the stretch, so nothing here predicts a named instrument. Details
  in `docs/device-templates.md`, `docs/literature-targets.md` section 9, `docs/lessons.md`.

- **`einzel render surface`: the potential drawn as height, and a gallery page that found a
  defect by drawing it.** SIMION's potential-energy view: one coordinate plane through the model,
  the potential on it as a wire mesh over a shaded surface, each conductor the plane cuts a flat
  plateau at its own potential, written as a PNG with the scale on the picture (SPEC.md R4, RND-4).
  **Every height is `FieldProbe.At`**, so the surface is the composite field a run flies through
  and the assembly's warnings come with it; points the field refuses are holes counted by
  `probe.refused`. Composed in `SurfaceCommand` in the command layer and rasterized by
  `Einzel.Render`, the split `render still` makes; the rasterizer gained a color per vertex and a
  per-layer depth bias, both general, and the stroke font the letters the scale needs.

  **A height with no scale is a shape**, so the scale is stated three ways: `heightMmPerUnit`,
  `unitsPerMm`, `lowest` and `highest` in `--json`, a text chunk in the PNG, and a labeled bar on
  the picture. Ground is drawn at the plane itself. `--height energy` draws q·phi for the model's
  ion in electronvolts; `--csv` writes the sampled grid with the conductor named on each row.

  **`--cycle-mean` draws the part of a driven field that does not oscillate**, taken in closed
  form where the field is linear in its channel weights (`ITimeVaryingField.CycleMeanPotentialAt`,
  which the diffusive pseudopotential already used). On `linear-ion-trap-3d` that is the picture
  an instant cannot give - the RF is 257 V and the axial DC three - and the well reads off the
  data at about **3.85 V deep** at the end sections' middles where the end rods hold 3 V, because
  the 20 V end lenses reach in through their apertures. `render.cycle-mean` says what was
  averaged on every such picture: a rectangular wave's mean is not zero and is included, and with
  two frequencies the window is the faster one's period.

  **Three things drawing it found.** The plateau was first drawn at the single deepest sample
  inside a conductor, which put an end rod written as two halves at 2.89 V; it is the median of
  the deeper half of the samples now. A plane lying exactly on the seam of such a rod shows
  stripes, not plateaus, so where the plane goes is a modeling decision (`docs/rendering.md`).
  And the shared `Framing` with a positive elevation looks from *below* the plane, invisible for
  closed conductors and fatal for a height field; the surface has its own views, and whether the
  viewport's iso is meant to look from below is not settled.

  Tests are closed forms the surface has no part in (`PotentialSurfaceTests`, nine): a uniform
  field is a plane of the right tilt, an ideal quadrupole a saddle with its symmetries, a
  conductor a plateau at its declared volts, a negative ion's energy surface the mirror image,
  the cycle mean of a driven geometry its DC, and pixels read out of the file where the test
  projects them for itself. **The tests were first written over `RenderSurfaceTests.cs`, which
  already held seven tests of `render section`** - "surface" there meaning the CLI's surface -
  and replaced them; they are in their own file here and the seven are kept.

  **The gallery** (`docs/gallery-einzel-lens.md`) reproduces the behavior of a public teaching
  page's einzel lens: a center-voltage series at 0 to +42 V on a 50 eV beam with a 20 degree
  cone, and the +42 V case in nitrogen at 5e-4 to 2e-3 Torr. Qualitative: the source gives no
  dimensions, mass or gas, every one is a stated choice, and none of its images is used. The
  voltage series reproduces the published sequence (diverging, collimated near +30 V, a crossing
  that moves in from 14.1 to 7.0 mm). **The pressure figures show vacuum rays**: the viewport and
  `render still` hand the integrator no collision sampler, so a model in gas is drawn in vacuum
  while `einzel run` collides - the figure-of-merit path's old defect in a third consumer. Not
  fixed here; the page says so beside the figures and its tables are from `einzel run`. The same
  page found that the detector plane has no aperture (ions scattered out through a gap count as
  arrived at tens of millimeters) and reproduced `ENERGY_DRIFT_EXCEEDS_BUDGET` firing in gas. All
  three are in SPEC.md's review list, and the gas statistics carry the correlated-streams caveat
  already recorded there.

  **A review found ten things, and seven were the picture or the outcome saying something untrue.**
  `--cycle-mean` on a sequence whose states are all static (`sequenced-extraction`,
  `sequenced-uniform`) dereferenced an absent drive period and exited 6, after the probe had
  sampled the instantaneous field under the mean's name; on a static model the flag was accepted and
  ignored. **A field with no drive has no cycle mean**, so both are refused at
  `/surface/cycle-mean`, and `FieldProbe.At` throws rather than hand back an instant; `--at-us` on
  a static model, which is harmless, is drawn with `render.instant-ignored`. `Execute` hashed its
  own read of the model and the probe read again (PRJ-3): one read now, the hash the probe's. In
  `--view top` the vertical bar projected to a point with its labels overprinted and `scaleDrawn`
  true; it is left out and reported absent, the still's rule for an arm pointing at the viewer - a
  flat color key would be the better answer from above and is not built. Label room was reserved
  once in millimeters at a scale the refit then shrank; it is fitted to a fixed point in pixels,
  and a picture where the labels would take over half the surface's size or still not fit is
  drawn without the scale and says so. **Plateaus were keyed by conductor name alone**, and a name
  is unique only within one solve, so two elements' `plate`s were one plateau at one median; keyed
  by element and name now, labeled `name (element N)` where a name repeats
  (`ConductorElementAt` on the two composites and the probe). A 2-D model's default offset was 0
  for every plane where the request's own doc said the domain's middle: it is the middle, and z = 0
  only on the model's own `xy`. The CSV wrote names and multi-line warnings unescaped (RFC 4180
  now). The probe recomputed the shortest drive period at every sample point (once, at open). And
  the verb had its own number, box and size parsers beside `still`'s and `probe`'s and a third
  private elementary charge; one of each now. Nine regression tests, each failing under the
  mutation that restores its defect and no other.

  **A second review found the picture was the model's mirror image.** The frame mapped (across,
  height, deep) onto the camera's (x, y, z), left-handed for `xy`: from the top y ran down the
  screen, and every view showed an asymmetric instrument with the opposite chirality. Depth now
  runs along or against the deep axis, whichever makes the frame right-handed with the plane's
  normal up (`PotentialSurface.DeepSign`); the test finds three conductors by their plateaus'
  colors and asks which way round they go, sharing no arithmetic with the camera. **Nothing had
  caught it because every earlier pixel test used a model with a mirror symmetry** - a quadrupole,
  a lens - which is its own mirror image. The einzel lens and quadrupole gallery figures were
  redrawn; the linear ion trap's plane was already the right way round.

  Nine more from the same review. A conductor's name was a PNG keyword, so `électrode` or a long
  name was an internal error with no picture (numbered keywords now, the name in the text).
  **A plateau's element was counted from the members of the assembled sum**, and a field-free
  element is an element and not a member, so `[fieldFree, A, B]` labeled A and B as 0 and 1; the
  assembly now reports each member's element (`FieldAssembly.BuildMapped`) and nothing recounts.
  The cycle-mean window and "one frequency" were read from the unheld field while the mean was
  taken on the held one, so every sequenced model driven at one frequency was told it carried
  several. A value-taking flag given no value was read as absent - `--at-us --cycle-mean` exited
  0 having ignored `--at-us` - in the shared readers, so `still`, `probe` and `export` had it too;
  refused by name everywhere. The CSV was written and reported nowhere. The mesh's depth bias was
  a fixed fraction of the scene's depth, six pixels in iso and hundreds along a long box; it is
  two pixels' worth. Several strings were formatted in the current culture beside invariant ones
  (tested under de-DE in `Einzel.Shell.Tests`, the one project with globalization on). The
  surface's sampler allocated a row per node and resolved each conductor twice
  (`FieldProbe.SamplePotential`, held to `At` by a test). And **a plane whose range is rounding
  was stretched to the relief** - 7.9e-15 V at 1.3e15 mm per volt on the mirror pair's drift -
  where it is now drawn flat below 1e-9 of the model's own potentials, with
  `render.surface-flat`.

  **A third review found the plateaus were readings, not potentials.** A plateau was the median
  of the summed field over the samples inside a conductor, and inside metal the sum carries every
  element: on `tims-analyzer` the analytic RF quadrupole put `ring-0`, which holds 0.018 V, at
  657 V in the picture, the outcome, the PNG and the CSV, and an interpolant put
  `linear-ion-trap-3d`'s 20 V lenses at 20.13 V. **A plateau is now what the conductor holds**,
  from the solve's own coefficients (`IHeldConductors` on the solved fields and every wrapper,
  `DrivenSolvedField.ConductorCoefficients`, `FieldProbe.HeldPotentialAt`): a static solve's
  declared potential, a driven or staged one's sum of channel weights times its pattern
  coefficients at the instant, over every tap, stage and ramp, and its cycle mean under
  `--cycle-mean`. Where the sum strays from it, `render.plateau-disagrees` says so. An
  edge-profiled board has no one potential and is not a plateau. **The sweep of every shipped
  template and example is the control**: the TIMS templates warn on every ring, as expected; the
  two Astral templates warn on their end walls, which hold 0 V while the summed field there reads
  about 5930 V because the two mirror solves' domains overlap - a property of those templates
  this surfaced; everywhere else the held value differs from the old median by the interpolant's
  overshoot alone and nothing warns.

  Nine more. The noise floor's reference read each electrode's DC alone, so an RF-only model at
  rest had none: it is the peak any electrode reaches over every state and tap. A long thin box
  got square cells, nine rows across the mirror pair's 30 mm at the default: the shorter side now
  gets at least 61 samples, `--samples NxM` sets both, and `stepsMm` reports both spacings.
  **Every switch swallowed the next argument** - `render surface --cycle-mean model.json` printed
  the usage, `--no-scale out.png` dropped the name, and `einzel run --json model.json` failed the
  same way: `CommandLine.Switches` names every switch, a test holds the list to the verbs'
  source, and `render surface` and `render still` refuse a second argument. `--out a.png --csv
  a.png` wrote the table over the picture; refused before work. A negative `--at-us` drew a
  sequence's first stage at "t = -1 us", and 1e300 us drew a rounding-chosen phase under a
  300-digit caption: refused below zero (now in `render section` too, whose `--at-us`,
  `--width-mm` and `--equipotentials` also stop throwing exit 6 on a typo), refused where the
  drive's phase cannot be placed (`FieldProbe.CheckInstantResolution`, in `probe` too), and the
  caption is compact. The probe's held-field cache was a nullable tuple written from any thread;
  it is one immutable object swapped by reference. The wire mesh is one polyline per mesh line
  with a color per segment, pixel-identical to a line per segment and tested so. And the
  surface's sampler, the row sampler and the grid sampler share one core that counts the
  domains a point is outside.

  **A fourth review, smaller.** A plateau was drawn where a declared shape ran past its solve:
  the held value is now asked of the conductor's element by name, after the probe's own domain
  test has said the point is where that element was solved. The static and driven sums credited
  overlapping conductors by different rules; they share one (a fifth review undid that - see
  below). `render section` checked only its
  flag's instant; it checks the one it draws at, from the flag or the spec, against both the
  clock's start and the drive's resolution (`FieldInstants.CheckResolution`, now shared by all
  three verbs). A bad `--height-mm-per-ev` was reported at `-per-v`. The noise floor's reference
  counts analytic elements' declared potentials, so an ideal RF quadrupole at its zero is drawn
  flat. And the surface's sampler walks the conductor list once a sample, not three times - the
  pictures and `--json` of three templates are identical before and after.

  **A fifth review found the fourth's refactor had lost every reflected solve's mirror half.** The
  probe took every sum apart and mapped the pieces by position against the assembly's
  one-entry-per-element list, and a reflected solve is one element whose field is two pieces - so
  points in the mirror image read as free space and drew no plateau, where `einzel probe` on main
  called them inside. Reproduced on a reflected slit before fixing: `ok` at the mirrored jaw, and
  26 plateau samples where there are 52. The sum is now taken apart in one function that records
  each piece's element, checked on a reflected cross-section and a reflected volume. With it: the
  nearest-conductor search only lets solved elements compete, so a shape declared past its solve
  cannot hide another solve's conductor; **the sums' `ConductorAt` is back to exactly what it is on
  main**, since it names the surface an ion strikes and the fourth review's unification would have
  changed driven models' loss tallies under a drawing; sampling runs a row per processor, byte
  for byte what a serial pass gives; `HasOperatingPoints` no longer copies a sequenced field on
  every read; the wrappers share one forwarding helper; and `TimeShiftedField` forwards what its
  conductors hold, on the instrument's clock, with a reflection test holding every
  conductor-bounded field in the assembly to the same.

  **A sixth review.** `ConductorElementAt` answered for a point near a conductor, not only in
  one. A field sum answered "what does `plate` hold" with its first member's `plate`, though two
  elements may each have one: it now answers only where its members agree, which is what a
  reflected solve's two halves do and two elements' plates do not. A probe row could report `ok`
  beside a negative distance to a conductor it was "in", where the point was inside a shape
  declared past its solve: the row's conductor and distance are now among the elements solved at
  the point, with a note naming the shape it is in. Above 256 elements the domain rule silently
  stopped applying (the flags lived on the stack); they are borrowed from a pool past that. And
  three per-sample costs went: each element's domain is tested once, the held field's pieces are
  found once per operating point rather than per sample, and a static solve answers a cycle mean
  without sampling 64 instants.

  **A seventh review.** The sixth's probe-row rule asked "is the point outside every element",
  which a model summing an unbounded analytic field never lets it be - so outside the solve the row
  lost the nearest conductor and its distance that main reports. It now asks whether an element
  with conductors was solved at the point, and otherwise names the nearest declared one, as main
  does (checked against main's build: `slitUpper` at 29 mm, both). A sweep of every shipped
  model, as shipped and with an unbounded analytic field added, on a line running half the box
  past each end, against main's build: status and distance identical on every row, and the only
  difference is a conductor name where main gave none - in a driven sum, whose own `ConductorAt`
  names a conductor only for a point inside one, while main's static sums named the nearest. The
  row now names the nearest whatever the sum, as main does for a static model. The held field at an operating
  point is built piece by piece from the pieces as built, not trusted to keep the composite's
  order. **The refusals of a valueless flag and of a stray argument moved into one check for every
  verb**; they had been per-verb, so `render section m.json --out --json` still dropped `--out`.
  A dry run no longer rasterizes a picture it will not write, and reports exactly what a run does.
  Points in metal no longer look up a conductor name for callers that never read it.
  `ConductorElementAt` is gone; the element comes from the sampler. The mesh-line counts reported
  are the drawn ones. The instant check looks through a magnet's wrapper for a drive. And a value
  that is not finite has no label rather than the label 0.

  **An eighth review found the seventh's central check refusing `--help`** - "takes a value",
  exit 1, after every verb - and calling any typo "takes a value" and an unknown verb's flag the
  same. A check that knows only which flags are switches cannot tell a value flag from a typo.
  So each verb's flags are now one registry (`VerbFlags.ByVerb`), held to the handlers by a test
  that reads each handler's source through the helpers it calls; a flag a verb does not read is
  refused by name, `--help` and an unknown verb are left to the verb exactly as on main (checked
  verb by verb against main's build), and under `--json` the refusal is the error as JSON on
  stdout. Also: each plateau is drawn over its own vertices, not the whole grid's; a render
  spec's own `atSeconds` is refused at `/atSeconds` and named as the spec's, not as `--at-us`; a
  sum answers for a name only if no member has it without a single value (an edge-profiled
  `plate`); a node beside a hole keeps the slope on its finite side; segment colors that do not
  fit a line are refused where the layer is made; and the probe's leftover field and its copies
  of the instant check are gone.

  **A ninth review found the same gap at two more flags, and the answer was to stop finding them
  one at a time.** `render animation --fps 30fps` and `compare --ions many` were still
  `int.Parse`, exit 6, three rounds after `--width-px 1600px` stopped being; a bare `--progress`,
  which had always meant the default interval, was refused by the round that began refusing bare
  flags; and the shared whole-number reader had quietly widened the still's rule, so ` 1600` and
  `+241` were accepted. Every flag value now goes through one of four readers and one refusal
  (exit 1, `/args/--flag`, the typed text quoted, JSON under `--json`); a whole number is digits
  alone within the flag's range; a flag naming one of a few words refuses any other (`--format
  pfd` drew an SVG, `--kind objectiv` registered an objective, `--vcs hg` made no repository, and
  none said so); the registry has a third kind, a value that may be left off, with `--progress`
  its one member; the parser's switches are derived from the registry; `--height` takes its two
  documented words through `SurfaceHeight.Parse`; and the segment-color rule is one function
  asked once, by the rasterizer, of every line it is handed - a constructor check is skipped by a
  `with` copy. **`CommandLineMatrixTests` runs the whole surface as a table**: every verb in the
  registry through its help, each flag valid, bare and with garbage, an unknown flag and an extra
  positional, with and without `--json` - 632 command lines, none of which may exit 6. Run against
  main's build as well, every documented form gives main's exit code and output shape. It found
  two things beyond the review: `render animation` read its flags after opening its file, so a
  typo was reported as the file's fault, and `ext test --input` with a file that is not JSON was
  exit 6. A source scan fails if a throwing `Parse` returns to the CLI or a `TryParse` appears
  outside the two readers.

  **A tenth review found the probe still taking the assembled field apart after the fact, and the
  third defect of that kind.** A reflected solve is one element with two halves, and the probe
  gated a conductor on whether its *element* was solved at a point - so the declared half's shape
  counted as metal throughout the image's half: a conductor declared from 18 to 40 mm against a
  mirror at 20 is metal from 18 to 22, and was a plateau out to 40. The fix is at the depth the
  two before it should have been: **the assembly hands out the leaves as it builds the field**
  (`FieldAssembly.BuildMapped` returns a `FieldLeaf` per conductor-bearing piece - its shape, the
  solve that holds it, its element, which half it is), made by the builders, which are the only
  place that knows a reflected solve is a half and its image. The probe's unwrapping of sums and
  its special case for a magnet are deleted, and so are the forwarders: seven wrapper and sum
  types each carried three members passing "what does this conductor hold" inward, and a sum
  answered for a name by asking whether its members agreed. Only the three solves implement
  `IHeldConductors` now. `BuildMapped` refuses an element that adds conductors and no leaf, and a
  test lists every field type that wraps another with how the leaves follow it, so a new wrapper
  fails until somebody says. Also: the caption on a driven field is written to a thousandth of
  the drive period, so two instants a quarter cycle apart are not both `t=100 µs`; the scale is
  set out along the base axis that shows on screen and its corner is chosen with a tolerance,
  where from the front it stood on the surface's edge at a corner decided by cos 90 = 6e-17; the
  label fit measures the drawn vertices once and extends that, not twelve walks over a million
  vertices; the parser asks the verb named which flags are switches, which removes the rule that
  a name mean the same in every verb instead of policing it; a driven solve's cycle mean and a
  conductor's held mean share one per-channel mean weight and one decision about when it has no
  closed form; and a driven field made with no channel answers without an index out of range (the
  builders always make one, which a test now states).

  **An eleventh review measured the surface's stated range moving with `--samples`.** The
  shipped einzel lens holds 0 and 500 V and reported -25 to 500 V at 61 samples, -32 to 500 at
  241 and -14.8 to 537 at 1001: the range, the relief and the scale bar were the raw extremes of
  a cubic interpolant, which overshoots beside a step. A solve has no charge in it, so the
  maximum principle bounds it by what its conductors hold, and that is now what is stated
  (`FieldProbe.AppliedRange`): `lowest`, `highest`, the scale and the bar are the sampled range
  held to the conductors', the raw extremes are kept beside them, and
  `render.interpolant-overshoot` says how far past and where. **Nothing is clamped in the
  drawing**, which would be the silent version of the same fix. A sample on the face of a
  conductor carried to its solve's edge is the conductor's - at distance zero it was "not
  inside", which was the 537 V. Where an element is analytic there is no bound to state. Also:
  ground is always labeled on the bar; `--out` and `--csv` naming a directory were exit 6 and
  the picture was written before the table was tried - one helper checks destinations before any
  work, writes all or none, and refuses at the flag; `--relief 1e308` drew a picture from
  heights that were not numbers and called it written; `--relief` with an explicit scale was
  silently ignored; the stray-argument suggestion named `--out` and `--no-scale` to verbs that
  have neither; a repeated conductor name built its label per sample; and the leaf check inside
  `BuildMapped` could have failed every run for metadata only the probe reads, so it moved to
  the probe. **And an error's suggestion named a flag that did not exist**: "see the unit list
  from 'einzel schema --units'" has been in `UnitRegistry` from the start, `schema` never read
  it, and refusing unknown flags turned it into a second error. `schema --units` now lists the
  registry, and a test reads every `einzel ...` command line in the source and the docs against
  the verbs' registry - 529 of them.

  **A twelfth review found a reflected solve doubled on its own mirror plane**, which is a
  defect in the field and older than the surface: a point on the plane is its own image, the
  declared half's domain includes its edge, and `SuperposedField([half, ReflectedField(half)])`
  summed both - 999.5 V on the plane of a 500 V half lens, in `probe`, on the surface, and for any
  ion whose step landed there. The plane belongs to the declared half: on it the image is nothing,
  so the sum is continuous across it, in the plane and in a volume. The same review reversed a
  decision of the round before: the surface's range, ramp and bar were held to the conductors'
  range and its vertices were not, so the mesh stood past its own scale - **the drawing is
  clamped too**, and the raw samples stay in the CSV. Also: a failed write deleted a file that
  was there before the call, where undoing means putting it back; a refusal thrown from the
  command layer left stdout empty under `--json`, so the top-level handler writes the same
  `{"ran": false, "errors": [...]}` the command line does, once; `--out` naming the model
  overwrote it; `ext` and `agents` shared one flag set across their sub-verbs, so `ext list
  --kind y` was read by nothing; a failure inside the parallel sampling loop came out as an
  aggregate and exit 6; a conductor's name was looked up by a second walk of the conductors per
  sample; the surface's limits were stated in the CLI and again in `SurfaceCommand.Check`, with
  different paths - `Check` owns them and the CLI maps `/surface/x` to `/args/--x`.

  **A thirteenth review found the twelfth's mirror fix judged on the wrong coordinate.** It gave
  the image nothing where `x == planeX`, on the argument that a point one rounding off the plane
  has its image outside the declared half. One ulp below a power-of-two plane, `2p - x` is half an
  ulp above it and rounds back onto it, so both halves answered and the sum doubled there - 9 of 24
  ulp-neighbor cases at planes of 0.125, 0.25 and 0.5 m, every one with the declared half below, and
  six nodes of the shipped planar mirror pair's composite export, whose grid lands an ulp off its plane.
  **The side of the plane a point is on is exact; its reflection is a rounded sum**, so the image
  now answers strictly on its own side, judged on the point, and the declared half on its side and
  the plane. Also: **a point in a conductor's declared shape past its solve was `ok` wherever
  another element covered it** - it is `outside-domain` now, with its note in every resolve mode,
  not only on a probe row; `ArtifactFiles` moved a file aside and then moved the new one in, so a
  kill between the two left no file, a symbolic link became an ordinary file, and a read-only file
  was replaced - it renames once, writes through a link and refuses a read-only file, and a file no
  flag named is refused at its own path, not at `--project`; `render section` checked only the
  model against `--out`, so a spec given as the positional was written over by its own figure, and
  every destination is now checked before the work, `--dry-run` included; a flag before a sub-verb
  (`ext --json list`) made the bare parent's registry entry refuse the sub-verb as a stray argument;
  `--cycle-mean` refused an instant too late to place in the cycle, though it draws none; the
  surface evaluated the field vector at every node to drop it, and asked each solve's domain twice;
  and `SolvedField2D`/`3D` walked their conductors three times over in three copies of one loop.

  **A fourteenth review.** A bare `--progress` before a positional took the positional as its
  value (`einzel run --progress models/r.json` refused "models/r.json" as an interval): the word
  after a flag whose value may be left off is its value only if it begins as a number does, or if
  the verb has no room for it otherwise. A destination was compared with the inputs by name while
  the write went through a link to its target, so a link to the model passed the check and the
  model was replaced; both now compare where the bytes go. **The mirror pair's own sum is now
  chosen by how its halves meet**: a union with the plane given to the declared half where the
  solved mirror ends before the plane, and a genuine overlap of two tails, image included on the
  plane, where it runs past it - the single-stage pair at focus ends at 150 mm against a plane at
  145.2 mm, and the old rule (the image everywhere but on the plane) dropped a 1.1e-4 V tail at the
  plane, where the ion is launched every period. That moves the single-stage study's printout:
  c1 1.382e-7 to 3.843e-7 (the focus is bisected to 1e-6 in separation, so c1 is zero to the
  search), c3 -0.1330 to -0.1331, energy drift 5.23e-8 to 6.88e-8, R at ±3% 8,347 to 8,346; the
  two-stage pair, whose mirror ends well before its plane, is unchanged. What a static solve's
  conductors hold is a source the leaf is built with (`StaticHeldConductors`, a name-to-potential
  map) rather than a role the solved field played behind an init flag a builder had to remember,
  and a driven solve's coefficients are `required`. The surface's plane point allocates nothing,
  and `--mesh-lines` takes its minimum from `SurfaceCommand.MinimumMeshLines`, so it no longer
  advertises 0. The review's first finding - an edge-profiled board held at 0 V on a static
  solve - did not reproduce: the static solved field leaves edge profiles out of its conductors,
  so the arm removed in the thirteenth round was unreachable; the held source now leaves them out
  itself, tested.

  **A fifteenth review found the reflected-solve side applied to every solve**, including one
  whose plane lies strictly inside its own box - legal, since the plane is bounded only to the
  box - so below the plane one half answered and above it both. `ReflectedField.ImageSide` is
  now the one rule for every reflected sum, the solve builders and `MirrorPair` alike: a union
  where the half meets the plane at its edge, a sum of two overlapping halves where the plane is
  inside. Refusing a plane inside the box was considered and not done: it is the same overlap the
  shipped single-stage mirror pair has (its fringe run past its mid-plane), the sum is the
  superposition each half's own boundary implies, and refusing it would break documents that
  are valid today. `AppliedRange` states twice the element's range for such a sum. The image's
  conductors now answer only where its field does, so an image of metal carried past the plane
  cannot stop an ion on the declared side. An animation's frames and manifest are one
  all-or-none write; a mesh with the wrong number of vertex colors is refused by name; plateaus
  are grouped by element and name and labeled uniquely after, so a conductor literally named
  `plate (element 1)` is no longer merged with element 1's `plate`, in one bucketing pass; and
  `NoCommentHasTwoSummaries` reads every source file for a doubled `<summary>`, which found 21
  older ones, listed in the test and left for their own change.

  **A sixteenth review.** `Main` swapped the console's writer for a counting one and put the
  captured writer back on the way out, so two in-process calls overlapping (parallel tests, the
  corpus gate) restored out of order and one call's output could suppress another's JSON
  refusal; `StdoutTally` now keeps the flag per call (`AsyncLocal`) and shares one installed
  counter, taken down by the last call to leave. A reflection is now one value, `Reflection`
  (plane and side, decided once by `ReflectedField.ImageSide`), made by the builder and carried
  to the field's sum, the image's conductor leaf - which had been built with no side and named
  image metal where the field's image answered nothing - and through `FieldLeaf` to the probe,
  which reads the plane and the overlap off its leaves instead of out of the model per sample.
  A driven conductor's held cycle mean takes the closed form or samples by the same test over
  every channel as the potential's mean, so the plateau and the field beside it are averaged
  alike. `--box-mm` with finite corners and an infinite extent is refused. A reflected solve's
  two leaves share one held source, now held once per instant.

  **A seventeenth review.** Under `--json` a missing file, an I/O failure and an internal error
  wrote stderr and nothing on stdout; every failure now ends in the JSON document, and the check
  asks the parsed command line, so `--json=true` is `--json` there too. A word held after a bare
  `--progress` was given back to the flag whenever there was one positional too many, so `run
  --progress m.json extra.json` ran extra.json; it is given back only where it falls past the
  verb's positionals, and every held word is kept rather than the last. A cycle mean whose window
  had to open at zero says so (`render.cycle-mean-window-moved`). `ArtifactFiles.WriteAll` rolled
  back only on file-system exceptions and then deleted the backups: it restores on any failure
  and rethrows. The image of a reflected solve neither caps a field-free run nor declares a
  surface where it answers nothing - only the plane, where the inner field has a face there. A
  tilted cross-section's leaves and the probe use the element's own rotation, one built and
  shared. `AppliedRange` sums only elements whose domains meet, so two stages side by side state
  the wider range, not the sum. And the stdout counter writes the wrapped writer's line ending and
  format, byte for byte.

  **An eighteenth review, two findings of which pulled against earlier ones.** The declared half's
  conductors are now gated at the plane as the image's are (`DeclaredHalf`), so an electrode
  declared past the mirror no longer stops ions, or names itself on a probe row, in the image's
  vacuum. Where the image answers nothing its discontinuity measure is now its own value at the
  plane, held constant, unless the inner field has a face on the plane: infinity there made a
  change of sign at a plane where nothing jumps when the declared box stops short of it. The
  surface's bound is per node (`FieldProbe.AppliedRangeAt`): an overlapping reflected solve is
  twice its range only where both halves answer - a global doubling, which the sixteenth round's
  fix applied everywhere, hid real overshoot beside a face - and `AppliedRange` stays the bound
  for anywhere. A word held after a bare `--progress` is the flag's whenever the verb has more
  positionals than it takes, in either order, and so is refused by name: the seventeenth round
  kept one inside the count, so `run --progress soon m.json` made 'soon' the model. An implicit
  `render` section is parsed with its family's switches; a value flag is checked at every
  occurrence. An animation streams each frame to a short-named staging file beside it and commits
  by rename, holding one frame in memory; a failed set removes the folders it made.

  **A nineteenth review.** A leading point counted as a number, so `run --progress ./models/r.json`
  took the path as the interval; a point now counts only before a digit. An export's channel files
  are one all-or-none set rather than a write each. `run --dry-run` was accepted and ignored on
  main - the model ran - and is now refused naming `einzel preview` and `einzel estimate`, the
  missing dry run recorded as an open item in `docs/cli.md`. A nested `StdoutTally` scope's writes
  mark every enclosing call. A held word settled onto its flag no longer overwrites a later
  explicit value. The mirror's face test and the point past the plane where its sign is read scale
  with the inner field's resolution, as the shared-face check does. And a doubled `<inheritdoc/>`
  is now caught by `NoCommentHasTwoSummaries`.

  **A twentieth review.** A reflected solve's image gave a run of zero to a ray standing on the
  mirror plane and heading across, so the sum's run was zero and the analytic drift stopped at
  every mid-plane crossing - one integrated step through a field-free gap per pass; the image now
  answers with the distance to the plane plus its own run from the crossing. The export's
  all-or-none set had been held as closures until the last element was solved, so every element's
  solves stayed alive together; files are now staged on disk as each element is solved
  (`ArtifactFiles.Begin`/`Staged`) and renamed into place at the end - measured on two
  half-millimeter plate solves, 16.54 MiB held at the files before and 8.29 after, against 9.59 for
  one element alone. Flag errors are located at `/args/--flag` by every verb (`FlagPath`), where the
  command layer had `/probe/at-us` and `/render/at-us` and only the surface's was translated. The
  probe's CSV quotes conductor names as the surface's does (`Csv.Field`). A negative instant stays
  refused on a static model, by section, spec and surface alike - the reviewer's premise that the
  surface made it advisory was not so. Main parses the command line once, inside its catch-all. And
  a bare optional flag followed by more words than the verb takes is refused naming every candidate
  word, instead of guessing which was meant.

  **A twenty-first review**, and the last item above did not last a round. The guess it recovered
  from was the first-character rule, which read `2026-lens.json` and `3d-trap.json` as intervals;
  a word is now `--progress`'s value only if the whole word is a finite number, so no word is ever
  both and the held words, the settlement and the ambiguity refusal are gone. A `File.Replace` that
  fails after moving the original to its backup name now puts it back. `WriteAll` checks and
  resolves each destination once. `ReflectedField` holds its `Reflection` and asks it where the
  image answers. A conductor's held cycle mean asks each channel's mean once. Every refusal
  document is written by one helper that asks the call's tally, where the flag readers' copy did
  not. And `FieldInstants` tests the spacing its refusal quotes.

  **A twenty-second review.** An empty value after `=` (`--out=`) passed the check for a value
  and exited 6 from `Path.GetFullPath("")`; it is refused at the flag, and the matrix tries `--flag=`
  for every flag that takes a value. An implicit `render` section read no flag table, so a typo or a
  second model went unchecked; it reads the section's, and an unknown `ext`, `agents` or `render`
  sub-verb is refused naming the known ones. The declared half of a reflected union is gated on the
  image's side for its potential and field, as it already was for its metal, so a solve with a
  non-zero outside potential sums symmetrically about its mirror. A biased raster layer that writes
  depth stores its true depth and biases only the test. And `run`'s missing `--dry-run` is now
  marked Partial against CLI-4 in `SPEC.md`, where the register still said Met.

  **A twenty-third review.** The whole-word rule asked for a finite number, so `--progress 1e400`
  opened a model called 1e400; one function now decides what parses as a number (`CommandNumber`),
  overflow and NaN included, for the parser, the sub-verb search and the reader, and the reader
  alone asks for finite. A word that did not parse and was read as an argument after a bare
  `--progress` is named when the line then fails - `run --progress 5s m.json` and `run --progress
  5s` both say '5s' followed a bare --progress and how to write the value. A replace is registered
  with its backup the moment it returns, and an original that cannot be put back is named in the
  refusal with where it now is. `ReflectedField` has no public constructor taking a side; main's
  two-argument one stays, obsolete. The declared metal is gated through a typed overload, with no
  cast. The duplicate-destination check runs once per path, and why links are followed when a set
  is checked rather than when each file is staged is written down.

  **A twenty-fourth review.** A surface label was held to six decimals, so a nonzero value under a
  thousandth of a unit read "0", and a whole scale of labels on a span that small did too; a value
  read at its own size is now written with an exponent (3e-8), the caption likewise, and only what
  is under a shared scale's own resolution reads 0. A negative `--progress` interval meant off
  without saying so; zero is the one spelling of off and a negative interval is refused. And the
  sub-verb search skips a flag as a switch only where no sub-verb of the family reads its value,
  with a registry test that fails if a flag is ever a switch in one sub-verb and takes a value in
  another - no such flag exists today.

  **And a test that failed on Windows CI for the wrong reason.** `ExportMemoryTests` compared an
  export of two elements with a separate export of one, each above a baseline taken before its own
  run; on CI the one-element reference read 4.2 MiB against 8.2 MiB at the pair's *first* file,
  where no second element had been solved and nothing could be held twice. The reference read low:
  a baseline taken before a run includes what an earlier test in the process left and the run then
  releases. It now measures one export against itself - a large element then a small one, so the
  second file holds a fraction of what the first did (9.59 and 1.48 MiB) where a queued export held
  both at both (9.73 and 9.73). Two readings of one run share a baseline, so it cancels.

  **A twenty-fifth review.** A biased layer that writes depth stored its depth even where it was
  behind what was there, so a later hidden surface drew over a nearer one; it stores the nearer of
  the two. A narrow shared scale offset from zero sent every label to exponent form ("1.23e+3"); only
  a small value is written that way now. The note about a word after a bare `--progress` fired for a
  mistyped model path and for the word that was the model; it is conditional, and only where it can
  be right. An empty value is refused for both spellings, a value of spaces is a value except as a
  path, and an unknown template or example is located at its flag. A failed replace that leaves the
  target and a backup both deletes a backup that copies the intact target and names one that does
  not. The conductor gate is `DeclaredMetal`, so a solved field is not an ambiguous argument.

  **A twenty-sixth review.** A failed replace leaving a differing backup now puts it back over the
  target, naming both where it cannot. Labels on one scale share one notation and one precision,
  chosen from the span and the largest value; fixed decimals stop at what a double holds there, and
  a span below that resolution is a flat scale written once. An empty or blank argument is refused
  at its place instead of exiting 6. Path flags are declared once (`VerbFlags.Paths`) and read
  through `PathValue`, which refuses an unmarked one. `new` takes the location of an unknown name
  from its caller, so the shell is not told about a flag it has none of. The backup comparison
  reads in chunks and cannot throw out of a rollback. A model name that begins with a digit is not
  taken for a mistyped interval. And of two biased layers the nearer one's color lands, whatever
  their order - which moves pixels of a `render surface` picture where its mesh lines, the one
  biased layer, overlap on screen: 611 to 12,960 of 312,260 bytes on four templates compared
  against the previous build, where the later line had won.

  **A twenty-seventh review.** The biased-layer bookkeeping is gone: opaque layers are drawn first,
  biased layers are resolved together against the opaque depth (the nearest passing fragment of a
  sample composited) and translucent layers come last, so every order of a layer list gives one
  picture - the four surface pictures are identical to the previous build's, and translucent layers
  listed before opaque ones now blend over them. A rollback that cannot read a backup to compare it
  keeps both files and says it could not tell, instead of restoring over a file that may be the
  untouched original. Bar labels take their precision from the span the bar draws, from ground, and
  a repeated label is merged with every requested tick kept. Only named file extensions make a
  word a path for the note after `--progress`. The declared half declares no surface on the
  image's side, through the same rule as the image (`Reflection.WhereAbsent`). Path flags are read
  by a typed key (`PathOption`), so an unmarked one cannot be read as a path at all.

  **A twenty-eighth review, and a paired surface this PR had made.** Where a reflected union's
  field jumps at its plane - the declared half's box ending on it with the field not zero there -
  both halves declared a change of sign at the plane, and the sum multiplies its members' signs,
  so the two canceled and the composite reported no surface: Stage 4's rule 1, at the one plane
  every reflected solve has. Measured on a uniform field reflected at its box's edge, at a
  relative tolerance of 1e-13: 1.79e-10 against the closed form where the same field written whole
  gives 8.88e-11, energy drift 1.9e-9 against 9.7e-10. The declared half owns the plane now
  (`PlaneFace`), and the union flies the whole field's flight to the last digit; the four reference
  flights do not move. A depth-biased raster layer must be opaque, refused by name otherwise. A
  rollback that cannot tell whether one file was replaced puts back none of the set and says each
  file's state, with advice per state. And an extension of two letters or more makes a word a file
  name, so `3cases.txt` and `2026-mesh.msh` are not taken for mistyped intervals.

  **A twenty-ninth review.** The plane is a surface only where the union's field jumps there - the
  half's normal field at the plane not zero - so a Neumann mirror declared discontinuous gets none
  from the declared half alone, where round 28 had given it a phantom. The sign beyond the face is
  read at each point's own place, with no state a query writes, so a packet's members sharing the
  field cannot see one another's answers. A field-free run toward a plane the half declares a
  surface ends there. None of this reaches a shipped model: the two reflected templates declare
  `boundaryIsDiscontinuous: false` with a Neumann mirror, and the volume solves declare no
  surfaces, so the four reference flights and every sweep are unchanged. Also: a unit after a
  point (`2.ms`, `1.kV`) still reads as a possible mistyped number; a rollback that cannot tell
  whether a file was replaced keeps the new versions of it and of every file not yet placed, as
  `<name>.new`, so the set can be completed by hand; a raster layer's bias and opacity are checked;
  and a word with leading or trailing white space is not a typed number.

  **A thirtieth review, and the plane decided by its edge.** Whether the plane is a surface is now
  read from the boundary condition once, when the solve is built (`Reflection.EdgeIsContinuous`,
  from `GeometryBuilder.ReflectionOf`): a Neumann edge, or a solve declaring no edge surfaces, is no
  surface; any other edge is one wherever the half has a face on the plane. Deciding it from the
  normal field at each point read a driven solve's first channel rather than its sum, flipped where
  that field crossed zero along the plane, and was left to round-off. A surface where the field
  happens to be continuous costs a landing; a missed jump costs accuracy. It is not a speed-up: on a
  reflected solve, Neumann and Dirichlet, a query near the plane costs 186-221 ns before and 189-224
  after, idle, within run-to-run noise, with the same answers summed over 4,096 points - a first
  reading under a loaded machine said 0.6 to 0.9 and was the load. The four reference flights and
  the sweep do not move. A surface-sampling allocation test that read 7,568 bytes once on Linux CI
  now takes the cheapest of five windows after a warm-up, the floor being the property: 0 in each,
  and 480,000 in each with a per-point array put back. A new version that cannot be kept aside, for any
  reason, is said in the refusal with where its bytes are, rather than escaping and taking the
  report of every file with it. A unit after a point marks a mistyped number only after a number,
  in any case (`2.MS`, `5.MM`), and never for a word naming something on disk, so `trap.ps` and a
  `1.ps` standing beside the command are files.

  **A thirty-first review, and the plane needed no face of its own.** The plane was declared only
  where the half's own measure had a face there, so a volume solve - which declares no surfaces -
  and a cross-section with `boundaryIsDiscontinuous: false` never declared it, whatever their edge.
  The reflection now declares it itself wherever the edge on the plane is not a mirror: added to the
  half's own surfaces on its side, and on the image's side the distance from the plane signed to
  change exactly there; a box stopping short of the plane is continuous, since nothing is on either
  side. A half declaring no surfaces of its own flies its union exactly as the same field written
  whole with the plane landed on. Both shipped reflected templates have a Neumann edge, so the four
  reference flights and the sweep do not move. Also: a cross-section both tilted and reflected ran
  into an invalid cast turning its declared half's metal, which has no field, and now runs; a name
  taken between the look and the move is passed over when a new version is kept aside, and one left
  at its staging name is said to be there; a CSV text cell beginning like a formula is written as
  text; and an overlapping reflection builds no plane face.

  **A thirty-second review, and the plane bounded by the box.** Declared at every y and z, the plane
  gave an ion crossing it far outside the solve's box a landing and a cut drift on every crossing,
  where neither half has field. It is a surface now only over the part of the plane the box covers
  (`PlaneRegion`, a disk for an axisymmetric solve), still decided from geometry and the boundary
  condition and from no field value: a crossing outside is one analytic advance, the same to the
  bit as through the union with no plane surface. A cross-section declaring
  `boundaryIsDiscontinuous: false` gets no plane surface again, whatever its edge - that flag is
  the author's statement that the field has decayed at the edges - while a volume solve keeps the
  face rule. An edge short of the plane by no more than a billionth of the cell counts as on it.
  Also: the pass order of a picture's layers is one rule (`Rasterizer.PassOf`) that the composition
  the window draws in list order is put in, so a still and the window agree; a leading `+` or `-` in
  a CSV text cell is guarded only where the cell reads as an expression, so `-xRod` is written
  exactly; a probe CSV's multi-line warning stays all comments; and a rotated field's conductor
  queries are its rotated conductors'.

  **A thirty-third review, and a rim no two members change sign on.** The plane is decided by the
  plane edge's own condition: `boundaryIsDiscontinuous` speaks for a solve's far edges and cannot
  vouch for the edge on the mirror, which is interior to the union, and is no longer read for it.
  Working out what the region-bounded plane did at its rim found more than the review did: the
  member answering nothing on a side held its own measure at the plane, which changes sign along
  the rim exactly where the answering half's box edge does, so the two canceled and a reflected
  cross-section declaring its edges lost both top edges - on a mirror edge as on a grounded one.
  That member's sign is now read just inside the box's part of the plane, constant across the rim.
  Where the half has a face of its own on a grounded plane the declared box, the image's box and
  the outside meet at the rim, a sign cannot change across all three boundaries there, and the one
  unavoidable change is put on the plane beyond the box, made by one member, with the drift cut
  there; a volume solve, which declares no surfaces of its own, has its plane patch closed by the
  image box's faces, where the field does drop to nothing, so nothing is left without a surface.
  Also: every CSV text cell beginning with `= + - @`, a tab or a carriage return is guarded again,
  as OWASP has it; one `Csv.Comment` spelling for a warning; a destination reached through a
  linked folder is resolved like one that is a link; a radial plane region is built from the solve's
  real radial extent; and the window's composition is pinned to carry no depth bias, which it does
  not read.

  **A thirty-fourth review, and the rule the plane was missing.** Apart from the plane, a union now
  declares exactly the mirror image of what its declared side declares - stated in `Reflection`'s
  remarks and tested along random segments for cross-sections declaring their edges or not, on
  mirror and grounded edges, and for a volume. The image box's faces, which had closed the plane
  for a half declaring no surfaces of its own, are gone: they made a union declare what its mirror
  did not, and on an axisymmetric solve the axis read as an inner edge, a zero distance under every
  on-axis beam. Each half now carries one sign over the whole side it answers nothing on, read once
  at the middle of the box's face on the plane, so it changes nowhere there: a grounded plane is
  then a change of sign at every point of it, real over the box and the one a sign function cannot
  avoid beyond it, with the drift cut there and nowhere else; a mirror is none. Also: a destination
  reached through a loop of links, or below a folder that cannot be read, is refused at its flag; one
  call's destinations and inputs share their resolved folders, so a film of 300 frames six folders
  deep asks 315 link questions rather than one walk per frame; a plane region of negative radius
  cannot be made by a `with` either; and a surface's mesh stride is a whole number of samples from one
  to as many as there are, where an axis with one sample or no extent gave the largest int there is.

  **A thirty-fifth review, and the representation rather than another patch.** Five rounds had
  traded one phantom or cancellation for another at the mirror plane, and the cause was not the
  reflection: a composite's discontinuity was one sign, the product of its members', so two members
  changing sign at one place canceled (Stage 4's rule 1), and one sign function cannot bound a
  patch of a plane. A field now reports its discontinuity members (`DiscontinuityMembers`,
  `MemberDistanceToDiscontinuity`), sums and wrappers pass them through, and the integrator lands
  on the earliest member to change sign. Measured before anything else moved: the four reference
  flights and every shipped model's run are bit-identical, since a bisection reads only the sign of
  the surface it is given and a member changes sign exactly where the product does for one crossing
  a step. Then the reflection could be simple: each half's own measure on both sides (the image's
  the declared half's mirrored), and on a grounded edge the plane as a member of the declared half,
  everywhere on it - beyond the box it costs a landing and, tracked apart, can never cancel a
  neighboring element's surface there. `PlaneFace` and `PlaneRegion` are gone, and with them the
  representative sign that missed the plane wherever the half's own sign differed from it. Also: a
  destination named like an input that cannot be followed is refused; the path comparison answers
  for any string; a staged set resolves its paths per call and again at commit, so a link pointed
  elsewhere mid-film places nothing; and the link-query probe is passed to the resolver rather than
  held in a global. The link tests' first run on Linux failed in their own cleanup: `Directory.Delete`
  follows a link to check it is a folder, so the second link of a loop, dangling once the first was
  gone, threw. Links are now unlinked as files there, and every link test was run on Linux before
  this change was committed - with the old cleanup the same exception, with the new one 28 of 28. A
  link leading to no folder on the way to a destination is said to be one, not "a file".

  **A thirty-sixth review, and members through every wrapper.** Three wrappers still combined
  their inner field's members into one sign: a driven solve's field over its reflected channel
  sums, a bounded analytic element, and the ponderomotive well. All pass them through now, with a
  guard that scans every einzel assembly for a field holding a field and fails if one leaves the
  member count at the interface's default - the first version of the scan loaded assemblies by
  naming a type in each, which loads nothing in Release, and so reached four assemblies of eleven
  and never saw the ponderomotive well. A bounded element is two members, its box and its inner
  field (infinite outside the box): combined by the nearer surface's sign, a half-space plane inside
  the region went undeclared wherever a face was nearer than it. The integrator lands with one
  bisection whose test is whether any member that changed sign over the step has done so yet - the
  earliest crossing directly - where one bisection per member, then the earliest, cost three times
  the landing work at a grounded plane (302 evaluations more on the reference test, against 2).
  Every member is read in one pass, each part filling its own slice, and each pass counts as one
  evaluation. The staged set resolves its inputs once and each frame's destination afresh, and
  names every input of a name that could not be followed.

  **A thirty-seventh review, and the integrator's own cases.** A member infinite outside a bounded
  element's box left the step's test wherever the step ended outside, so a step crossing the
  element's own plane and leaving its box together (9.9 to 10.6 mm, the plane at 10, the face at
  10.5) landed on the face and crossed the plane with no landing; and a bisection probe bowing
  outside read the infinity as a crossing. The inner member is now the inner field's own value
  everywhere - a landing more where its surface continues outside the box, never one less - and the
  integrator reads an infinity by its sign rather than leaving the member out. A probe exactly on a
  later member's surface no longer counts as on it when an earlier member is already past, which
  landed on the later surface and straddled the earlier. A step's start is read from the last
  step's end where nothing moved it: 467 evaluations fewer on the grounded-plane reference flight,
  the same flight to the last digit. Each tested with a flight, and each test checked by putting the
  fault back. Also: a staged frame resolves the files the command reads in the same call as its
  destination, sharing their folders, so a frame that has become an input is refused at its stage;
  one predicate for what following a path may fail with; and a comment ends with its text.

  **A thirty-eighth review, and the magnetic side.** A bounded element's inner members are plus
  infinity outside its box again - the continuation of an inner plane outside the box is no surface
  and is not landed on - and the 9.9-to-10.6 mm step still lands on the plane, because the integrator
  reads an infinity by its sign. That rule now holds in the test made before the second pass too: a
  step starting with every member infinite and ending with one finite and negative was taken to
  cross nothing. **Magnets were folded through the sign product** - the shared face of two abutting
  hard-edge magnets canceled, and a magnet's box hid an inner surface wherever its own face was
  nearer - and are tracked by member now, as electric fields are: `IMagneticField` carries the same
  three member methods, the bounded magnet and the magnetic sum pass them through, and a magnetized
  field's members are the electric ones then the magnetic ones. Two abutting magnets, 1 mT and 3 mT,
  now land on their shared face. A step's end is reused as the next start only when nothing but the
  step happened between them; a landed sequencer switch, a collision and an analytic drift each read
  the start afresh, and the interface states that a member's measure is a function of position
  within a step. Each tested, and each test checked by putting the fault back. Also: a CSV comment
  trims every line break `ReplaceLineEndings` recognizes, a layer's name in a refusal is built only
  when one is raised, and a duplicated comment is gone.

  **A thirty-ninth review, and the crossing behind a box face.** An ion starting on an inner
  surface's positive side, crossing it and leaving the box in one step read positive at both ends -
  negative between, plus infinity outside - so only the box face was landed on and the inner jump was
  straddled, for an electric region and a magnet alike. Fixed in the integrator and for any member:
  after the bisection lands, the members read at the inner side of its bracket are asked again, and
  any that is finite there and of the other sign from the start joins the marked set and the
  bisection is repeated as far as that landing. No member is read for it but the bisection's own
  probes. A step that starts exactly on a box face no longer bisects onto a second landing 10^-24 of
  a step past it: a member that is finite at one end and infinite at the other, and already what it
  is at the end a hair along the step, changed at the face the step starts on. The inner members of a
  bounded element or magnet are gated by the box member's own sign, so a face is closed for them as
  for the box. A test walks every shipped cross-section and analytic field - 59, 27 of them
  time-varying - and checks that asking it anything at any instant leaves every member at a fixed
  point unchanged, the invariant the start-of-step reuse rests on; a volume solve is left out for
  its cost. A uniform magnet declares no surface, so an unbounded one costs no member pass a step;
  the magnetic sum uses the electric sum's numbering, one generic copy. A bare `--snapshots` on a
  study is told to leave it out again, where the command line's reader had told it to give a value;
  and a CSV field holding NEL, LS, PS or FF is quoted.

  **A fortieth review, and a member's domain made a property of the field.** A field now says which
  member's surface bounds where each of its members is finite (`DiscontinuityMemberGates`, on the
  electric and the magnetic side, passed through every wrapper and sum, held so by the wrapper guard):
  a bounded element's box gates its inner members. The integrator reads it once per flight and drops
  a gated member's change between finite and infinite when the step starts on its gate - the face it
  just landed on - instead of probing 10^-9 along the step; a step grazing along a face makes no
  landing. Where the bisection's first probe falls exactly on a surface there is no start-side probe
  to re-check, so the members are read just short of the landing: an inner surface before such a
  face is landed on first. The start-side readings are kept by swapping buffers, not copying. **A
  reflected solve's halves now declare surfaces only where they answer**: the image read the declared
  field through the mirror on both sides of the plane, and the declared half read its own on both
  sides, so an ion in either half landed on the mirror of a surface that half does not have. Where a
  half answers nothing each member is an infinity with the sign its measure has on the plane
  straight across - plus infinity alone changed sign at a mirror edge wherever the declared measure
  is negative there, a landing on a plane where nothing jumps - and the plane stays the declared
  half's member. The mirror-plane tests now count what the integrator lands on rather than the sign of
  the combined measure, which is a step cap's distance. **A stage may change what an analytic element
  holds, not where it is**: a phase moving a region's bounds or a half-space's plane is refused,
  naming the element and the phase, since a region is compiled once and the members are read off
  the first state. No shipped model does it. A bounded field's combined measure gates on the box
  member's sign as its members do. And the flag reader asks whether a file is a study only of an
  argument that can name one, total over what a path can spell: `estimate "" --snapshots` is refused
  as the empty argument, exit 1, where it was an internal error.

  Not built: the surface in the interactive window, arbitrary planes, free camera angles, a color
  key for the top view.

- **The solve memory tests read the live set from inside the build, and stopped racing it.**
  `ARediscretizedSolveOnAThinGridHoldsWhatItsStatementSays` read 1.028 of its statement once on
  the Linux CI runner: a slope of 45.11 bytes a node from builds printed at 42.64 and 43.88
  against 43.87. The larger build read its statement; the smaller read low by 1.24, one double
  for each node of the first coarse level - the sampling thread missed the millisecond in which
  the restricted residual is alive beside the fine one, and a slope between two builds one of
  which is twice the other takes the smaller one's miss whole. Reproduced on an idle
  workstation by delaying the sampler 4 ms a sample: readings fell on 42.64, 43.63 and 43.88,
  each the statement's arithmetic at an earlier instant, and the failing pair came up in eight
  runs of thirty-two.

  **A first fix asserted each build alone, where a miss "can only pass", and a review found
  five ways it still lost**: no canceling of a build's fixed cost, a lower edge a sampler
  descheduled across a whole solve fell under, every other memory test still on the sampler,
  six cycles assumed and never checked, and a tenth-of-a-byte assertion narrower than a known
  100 to 300 kB outlier. All five are one problem - a second thread sampling a
  millisecond-wide window - and it is removed rather than hedged.

  **A build's live set can only rise at an allocation, so its peak is held just after one.** The
  solver allocates each per-node array through one internal helper (`GridArrays`: a static read
  and a branch an array when nobody watches; it began as a probe each site reported to, see
  the third review below), and
  `LiveSet` forces a full collection at each report on the build's own thread and reads what
  survived. No window, no second thread, no dependence on load or on how many cycles ran - and
  no reliance on the statement to say where the peak is, which a probe placed at the stated
  peaks would have had.

  | | stated, real cut arms | held, to at most |
  | --- | --- | --- |
  | Galerkin slabs, 36 k to 275 k nodes, slope | 146.97 | 146.94 to 146.97 |
  | rediscretized sphere, 36 k to 275 k, slope | 44.98 | 44.95 to 45.01 |
  | no coarse level, 4.9 k to 36 k, slope | 42.50 | 42.41 to 42.56 |
  | one coarse level, 36 k to 275 k, slope | 44.71 | 44.69 to 44.72 |
  | thin grid, 332 k to 664 k, slope | 43.87 | 43.85 to 43.89 |
  | plane, four rods, 66 k to 263 k, slope | 135.25 | 135.32 to 135.37 |
  | a second volume channel | 8.0 | 7.71 to 8.03 |
  | a second plane channel | 8.0 | 7.13 to 8.10 |
  | first-tier plane, 66 k | 135.25 | 135.58 to 135.58 |
  | first-tier sphere, 36 k | 45.19 | 45.11 to 45.26 |

  The same to the hundredth in a Debug build.

  The interval's upper end adds whatever the thread allocated between two readings without
  reporting it, and the upper edge is asserted there, so a per-node array added with no report
  fails as slack. **That bound found a real allocation on its first run**: the plane cut-link
  builder enumerated its electrode list through an interface, an enumerator for every arm of
  every free node - **101 bytes a node of garbage, 26.8 MB on a 263 k-node plane**, which no
  sampler of the live set could see. It is an index loop now; masks are unchanged.

  **And it identified the outlier as far as it can be.** A reading is of the process; counting
  what other threads allocated showed the xUnit host's threads allocating **10 to 550 kB during
  one build**, so the builds are measured in a child process (fully optimized from the first
  call, one unmeasured build of each kind first). There it is 336 bytes a forced collection,
  the same in every run and of no established source. Each reading is reduced by what other
  threads had allocated *by then* - a reading follows a full collection, so no more of theirs
  can be in it - and the largest result is the interval's lower end; a measurement in which
  over 16 kB arrives between two readings is retaken, for a cause measured, not by a vote, and
  after four the least disturbed is kept and reported, never thrown away as a failure. That the host's allocations *were* the "100 to 300 kB high, once a
  process" reading is inferred, not shown.

  Checks: the readings equal the sampler's best ones (43.88, 135.4, 147.0, and 135.56 and
  45.25 with nothing promoted), so the probe changes nothing about what is alive; an observed
  solve is the unobserved one **to the last bit of every node**, on a rediscretized volume, a
  Galerkin volume and a plane; 100 million unobserved reports allocate nothing, at 0.36 ns
  each (0.7 ns since a report carries the arrays); and with all twenty-four hardware threads
  held by busy loops, five runs read the same figures to the hundredth with no measurement
  retaken. Mutations: an
  extra reported array held through the restriction reads 1.18 and fails the three
  rediscretized tests and the first-tier one; a raw unreported array dropped at once reads 1.20 to 1.36
  and fails the same four; the fine residual put back in the recursing frame fails the
  first-tier test at 1.06. A forced solve now fails if it ran fewer cycles than asked. The two
  memory classes took 60 s and take 14 s in Release. No stated figure changed; three in the thin-grid
  test's remarks were wrong and are corrected in the test and in `docs/cli.md` (the second
  coarse level is 0.028 of the fine grid, its mask 0.25 bytes a node, the statement without it
  43.62). **Not done**: `SelfFieldMemoryTests`, `StudyMemoryEstimateTests` and
  `tools/memory-harness` still sample, and the Linux half of the account - that the runner
  descheduled the sampler - was never reproduced, WSL here having no SDK.
  `docs/lessons.md`, "The most a build holds is held just after an allocation".

  **A second review ran it in Debug, which is what a plain `dotnet test` runs, and three tests
  failed.** The bound read 153.5 bytes a node on the plane against 135.25: 18 a node of
  garbage that only unoptimized code allocates. An allocation-tick listener in the child named
  it - `System.RuntimeFieldInfoStub`, 813 ticks of about 100 kB. `DirichletMask.ZeroCutPotentials`
  walked its four directions through a span written as a collection expression, which is made
  from a field handle, and unoptimized code allocates a stub for that handle on every pass:
  once a node, for every coarse mask of every cycle. It walks a static array now, and Debug
  reads what Release reads. The same review found the interface enumeration removed from
  `CutTowards` still in both `Shadowed` checks and in the unculled volume reference; all
  three are index loops. `PlaneMaskTests` holds the plane mask to both things nothing held it
  to: every cut link against the definition written out in the test, bit for bit (1,136 cut
  arms at 257 by 257, 272 at 65 by 65, none differing; skipping an electrode fails both), and
  73.00 bytes a node allocated against 73 kept, where the enumerator read 174.

  **Four more were defects in the measurement, and one of them was the defect it measures.**
  - *A report could hide an allocation.* A site stated a byte count, and what was unreported
    was `max(0, allocated - reported)`: a count 800 kB too large beside 800 kB allocated
    silently came to nothing. A site hands over the arrays now and the observer works out
    what they hold, so there is no size to get wrong; an array reported again within 64
    reports, or arrays holding more than the thread allocated since the last report, are
    refused by name. Reporting an array twice in `ScalarField3D` fails every solve test with
    "reported to AllocationProbe twice" (superseded: see the third review). What is left is stated: an array reported long after
    it was allocated, beside an equal unreported allocation.
  - *The harness held an array itself.* Remembering reported arrays put one in a local of the
    frame that then collects, and unoptimized code keeps a local to the end of its method, so
    in Debug the larger sphere read 52.95 bytes a node against 45.01 - one grid-sized array the
    solver had let go, kept alive by the test, and reported as the solver's. The bookkeeping
    has a frame of its own. **The first-tier hold of #72, reproduced in the instrument built
    to detect it**, and found only because the suite was run in the configuration the
    instrument's own code is unoptimized in.
  - *Other threads could fail a measurement.* Eight attempts and a throw, calibrated on one
    machine, with every foreign byte of the whole build taken off the lower end. Now per
    reading and never thrown, as above; what remains by design is a named failure when other
    threads allocated more than a quarter of what a build held, which is what a solver that
    moved its arrays onto workers would look like, since the probe is per thread and would
    neither read at those allocations nor bound them.
  - *The first-tier child trusted a variable.* It checked `DOTNET_TC_CallCounting=0` and
    inherited everything else, so a shell exporting `DOTNET_TieredCompilation=0` made it an
    optimized child that passed for the wrong reason. Each child now has every tiering
    variable set or cleared under both prefixes, and **checks its tier by what the code
    does**: it drops the last use of an object and sees whether a collection takes it. Run
    with the wrong environment each child refuses by name.

  Full suite, 1,978 tests, passes in Debug and in Release. `SPEC.md`'s GRD-8 row described the
  sampler and still carried 143.25 and 51.2 from before #72; it states the method and 135.25
  and 48.8 now.

  **A third review found no fault in the solver and ten weaknesses in the instrument, and the
  answer to most of them was one function.** Twelve hand-placed reports were a convention
  nothing enforced: forget one and an array is invisible, make one on a worker thread and it
  is silently unmeasured, and `Array.Resize` had been written out by hand in the cut store so
  that a report could sit in the middle of it. **`GridArrays.New` and `GridArrays.Resize`
  allocate and tell the watcher in one call**, and every field, mask, cut-link store and
  operator gets its arrays there - 26 allocations in the solver's directory. So a report
  cannot be forgotten, doubled or mis-sized, because there is no report; the 64-array memory
  for catching a double one is gone with the need for it. Two things then hold the rule:
  - `GridArraySourceTests` reads the directory's source and fails on a numeric array
    allocated with `new` at a length that is not a literal, on `Array.Resize`, on the
    collector's allocators, and on `.ToArray()` or `.Clone()`. Eight lines it catches are not
    grid-sized and are listed with the reason; a listed line that no longer exists fails too.
    A `new double[n]` added to the V-cycle fails it, and fails the memory tests at 1.18 to
    1.31 as slack besides.
  - A watch belongs to one thread and is known to the process, so **an array allocated
    through `GridArrays` on any other thread while a build is measured is refused by name**.
    Moving the fine residual's allocation onto a pool thread fails every solve test with "a
    grid array of 287,496 bytes was allocated on thread 4 while thread 2 is measuring".
    The quarter-of-peak count of other threads' bytes stays as the backstop for an array
    allocated on a worker some other way, and its remarks now say what it cannot see.

  **Two of the ten were holes in the lower bound, and the test written for the first found the
  second.** Other threads' bytes were counted *before* the forced collection, so bytes
  arriving between the count and the collection were in the reading and not taken off it;
  they are counted after it now. `AnotherThreadsMemoryWidensTheIntervalDownwardOnly` holds
  that with a thread allocating and keeping 32 kB blocks through a measurement of a known
  size - and failed about one run in eight with the fix in, the least 37 kB **above** the
  truth: the count started after the baseline was read, so a block allocated between the two
  was in every reading and in no count. It starts before the baseline now; twenty-five runs of
  twenty-five pass, and with the count moved back before the collection, and a millisecond put
  between them to widen the window, five of five fail.

  The rest: one child process for the whole class instead of one a test (the four rods were
  being built in three of them), every case built once unmeasured at its own size before it
  is measured, and the first-tier child given the same warm-up and the same check on other
  threads - it tests its tier before the first build and after the last, since a warm-up is
  what would promote code. The plane test asserts a slope like the volume tests, 135.32 to
  135.37 against 135.25, with its lower edge **tightened from 0.85 to 0.98**; a second plane
  channel must cost at least nothing, where -10 was allowed. The entry point has a file of
  its own and an unknown command exits 64 with a usage line. Readings moved only in the
  width of their intervals, since the smaller build of each pair is no longer the first thing
  a process measures. The memory classes take 18 s in Release. Full suite, 1,997 tests, passes in both
  configurations.

  **A fourth review found the interval still widened by other threads, and the answer was to
  read the build twice over rather than the process once.** Every byte another thread
  allocated came off the lower end, and a loaded runner's few hundred kilobytes on the smaller
  build of a slope would have pushed the thin grid's upper edge over 1.02 - the class of failure
  this whole change exists to remove - so measurements were retaken four times and the least
  disturbed kept. Now each end has a second reading that uses nothing but the build's own
  thread: **every grid array is followed by a weak handle**, and after a full blocking collection
  a handle is cleared exactly when its array is unreachable, so the arrays still alive are an
  exact part of what the build held, whatever any other thread is doing; and the most it can
  have held is those arrays plus everything its thread allocated outside `GridArrays`. Each
  end is the better of the two readings. A thread allocating and keeping 32 kB blocks beside a
  17.3 MB build moved the process's reading 430 kB and the interval not at all: **17,313,480 to
  17,318,448 bytes against a truth of 17,313,480**. With the process-only interval restored
  that test fails. Nothing is retaken any more, and an edge the interval straddles fails as
  **"INCONCLUSIVE, the measurement was disturbed"**, with the numbers, when other threads
  allocated enough to account for the excess - never as "not billed".

  The rest, each verified first:
  - **The count of other threads' bytes starts just before the baseline's last collection.**
    Started before the first, as the last round left it, it charged the build with what
    finalizers allocate while the baseline settles: a finalizer allocating 256 kB was charged
    in full, and is not now. Started after the last, as before that, it missed a block
    allocated between the collection and the count.
  - **`GridArraySourceTests` parses `src/Einzel.Fields` with the compiler's own parser**
    (Microsoft.CodeAnalysis.CSharp 5.9.0, MIT, test-only, the version the pinned SDK compiles
    with) instead of matching single lines of `Solved/`. It reads every file in every
    subdirectory, requires each to parse, and catches array creation of any element type with
    a size not written as a literal, collection expressions with a spread, `ToArray`/`ToList`/
    `Clone`/`Resize`/`Rent`/`AllocateArray` and the like by name, and collections constructed
    with a capacity, including target-typed `new(n)`. It caught 94 sites the regex had not; 88
    distinct expressions are listed with the reason, nearly all "one entry an electrode, a
    stage, a drive or a basis channel". One is real and stays listed with its size: the volume
    cull's candidate lists, one a block of 512 nodes, under 0.2 bytes a node and dropped before
    the solve. Its remarks state what it does not catch - a list grown by `Add` with no capacity.
  - **A grid array allocated on another thread during a watch is recorded, not refused.** The
    previous round made a production constructor throw on any thread but the measuring one;
    now the allocation proceeds, the watch records it, and the measurement fails by name with
    the count and bytes. The memory measurements run only in the child process.
  - **The child reports each case separately**, failures included, and a child that fails as a
    whole - does not start, refuses its tier, runs a different runtime - says so once, as such.
    A `Lazy` that cached an exception had made one bad case fail every test identically.
  - **The child's host is the running runtime's own `dotnet`**, found from the runtime's
    directory rather than from the path, and the child reports the runtime version it ran on,
    which must equal the test process's.
  - `GridArrays.New` sizes by `Unsafe.SizeOf<T>()`, which a struct element needs, and
    `GridArrays.Resize` does what `Array.Resize` does on a null array and an unchanged length.

  Readings, Release and Debug alike, stated against held to at most: Galerkin slope 146.97
  against 146.95 to 146.97, rediscretized 44.98 against 44.98 to 45.00, no coarse level 42.50
  against 42.47 to 42.53, one level 44.71 against 44.70 to 44.72, thin grid 43.87 against 43.87
  to 43.88, plane slope 135.25 against 135.34 to 135.36, first-tier plane 135.25 against 135.58
  and sphere 45.19 against 45.19 to 45.26. Mutations: the process-only interval, the count
  started early, sizing by `Buffer.ByteLength`, a resize that always allocates, a scan blind to
  spreads or to non-primitive element types, a throw on another thread, and every earlier one
  (an extra held array, an unreported array, the residual back in its frame, the plane
  enumerator, a skipped electrode, a direct `new double[n]`, an allocation on a pool thread, the
  Debug-only span) each fail. Full suite, 2,024 tests, passes in Debug and in Release; the
  memory, probe and source tests take about 40 s in Release and 3.5 minutes in Debug.

  **A fifth review found the child's own checks were not enforced**, which is the real bug of
  the round. A case's measurement was handed to its test before anything looked at whether the
  child as a whole had succeeded, so a child that refused its tier after its last build - the
  check that exists because a warm-up is what promotes first-tier code - still had every number
  it printed used, and so did one that ran on another runtime or died part way. A case now
  counts only if the whole child succeeded: it writes `BEGIN` and `CASE` for each case and `END`
  after its last check, and a non-zero exit, anything on its error stream, a missing `END`, a
  different runtime or a timeout fails every test that asked it for anything, with what it
  wrote and the case it was building. A child that runs out of time is stopped and its output
  kept. Forcing the late tier check to fail now fails every dependent test.

  The rest, each verified first:
  - **A target-typed `new` is typed by the compiler.** The source scan built a compilation of
    every `Einzel.Fields` file against the running framework and Einzel.Core and asks the
    semantic model what each `new(...)` creates, so an assignment to a field, a return or an
    argument is read like a declaration; one whose type cannot be resolved is caught if it has a
    non-literal argument.
  - **An excuse names the member it is in and how many times.** `(file, type.member, expression,
    count, reason)`, so the same expression written a second time in a listed member, or moved
    to another, is caught; adding a second `new List<double>(drives.Count)` to the member that
    has one fails the test.
  - **A watcher that throws cannot make an allocation throw.** The exception is recorded, the
    watcher is not called again, and the measurement fails by name - the 16,384-array cap of the
    last round was such an exception. There is no cap now: the storage for following arrays
    grows, outside what is charged to the build.
  - **A full collection only where it could matter.** A reading at an array is skipped when an
    upper bound on the live set there - the last reading plus everything allocated since, or the
    build's grid arrays plus everything outside them - is already no more than the least read
    so far: such a reading cannot raise the least, and the upper bound goes into the bound.
    Proved rather than tuned, and measured: the least is the same to the byte, from 32 readings
    of 385 arrays on the plane and 63 of 129 on the sphere.
  - `SPEC.md`'s GRD-8 row states current figures only; the history is here.

  Full suite, 2,045 tests, passes in Debug and in Release; the memory, probe, protocol and source
  tests take about 70 s in Release, 20 of them the test that waits for a child to run out of time.

  **A seventh review found the measurement reading low after a build outgrew its room**, which
  is the bug of the round. Growing the storage that follows a build's arrays replaced the arrays
  made before the baseline and dropped them, and they had been counted in the baseline: every
  reading after the first growth was 256 kB low - the default room of 16,384 arrays - which
  lowers the least and the process's half of the bound, so an unbilled array of that size could
  pass. The previous test could not see it, because it grew from a room of one. Now nothing the
  storage replaces is dropped until the measurement ends, and what growing allocated is measured
  by the thread's own counter and taken off each reading. **A build that holds 16.8 MB, outgrows
  the default room and is read afterwards reads 16,800,208 bytes against a truth of 16,800,048**;
  dropping the replaced storage again fails that test. The warm-up storage made before the
  baseline is kept to the end for the same reason: an object of the baseline that dies during the
  build makes every later reading low by its size.

  The rest, each verified first:
  - **A case line that does not read is the child failing, not the parent throwing.** A line cut
    off when a child is stopped, or `CASE null`, used to throw out of the method the fixture
    caches, and every test then failed with the exception instead of what the child said.
  - **The child runs in a controlled environment and says which collector it ran with.** It keeps
    only what starting a process needs and the tier, and pins the collector to workstation,
    non-concurrent - so the only full collections are the ones a measurement forces. It prints
    `GC workstation Batch`, and anything else fails every case by name. A parent run with
    `COREHOST_TRACE`, `DOTNET_gcServer` and `DOTNET_gcConcurrent` set no longer reaches it;
    inheriting the environment again fails that test. What other threads allocate in a quiet child
    is still a few hundred bytes some collections and nothing at others; where it comes from is
    not established.
  - **A grid array is charged what it occupies**, header and padding included, measured from the
    runtime at startup and checked against arrays of several lengths, so a build that allocates
    nothing outside `GridArrays` reports nothing there - it reported 24 bytes an array.
  - **The guard on other threads' allocation asks of the most between two readings**, not the
    total, which grew with the number of collections a build needs.
  - The first-tier child's claim is narrowed to JIT-compiled code, which the solver is: the
    framework is precompiled and runs optimized in every tier, and the child refuses if
    `Einzel.Fields` ever carries a ReadyToRun header. The off-thread message formats its numbers
    invariantly. The test project checks documentation references, which found the one stale
    `cref` the review named and no other. The live-set reader is one file linked into the three
    projects that measure memory, where it had three copies.

  Full suite, 2,051 tests, passes in Debug and in Release.

  **Then the last memory tests that sampled were read from inside too, and a bound found what
  the sampler had been reading.** `SelfFieldMemoryTests` still measured a diffusive run with a
  thread forcing collections beside it - two warm-up runs, five readings, the largest held to
  the middle one - and so did `tools/memory-harness`. `GridArrays` moved to `Einzel.Core`, the
  one assembly `Einzel.Fields` and `Einzel.Transport` both already reference, and stays
  internal, named to those two, the two test assemblies that measure and the harness; the
  densities, the step's six coefficients, the face operator, the conductors' map, the
  self-field, the well cache, an imported gas density and a density's cumulative table for
  sampling all come from it now. The measurement and the child process moved to `tests/Shared`
  and are linked as source into `Einzel.Fields.Tests` and `Einzel.Cli.Tests`, which is an
  executable as well; the harness links the measurement.

  | | stated | read from inside, least to most |
  | --- | --- | --- |
  | diffusive run, drift tube, slope 129 by 129 to 257 by 257 | 248 | 247.89 to 248.11 |
  | the same in a bore, with the conductors' map | 252 | 251.88 to 252.12 |
  | self-field, tube, 16,641 and 66,049 nodes | 62 | 61.00 to 61.46, 61.21 to 61.35 |
  | self-field, bore, 16,641 and 66,049 nodes | 62 | 60.97 to 61.47, 61.20 to 61.32 |

  **The first reading had an upper end nine times its lower.** A measurement's upper end is what
  the run's thread allocated between two of its arrays, and a 129 by 129 run holding 4.1 MB had
  allocated 33 MB there in nine steps; at 257 by 257, 501 MB in thirty-four against 16 held.
  `FaceCoefficients.Offsets` was a property returning a collection expression, so each read made
  a new four-entry array, and `Neighbor` read it once a face: **224 bytes of garbage a node a
  step**, in the loop CMP-1 says allocates nothing. The offsets are a static array read in
  place, the step's ledger of what each surface took is the run's own and reused where it was
  a dictionary and a list a step, and the stepping loop allocates nothing; the run's whole
  interval is now under 6 kB wide. Every diffusive number is unchanged - same sums in the same
  order.

  **So the diffusive figure moves from 263 to 248.** 263 was a slope between two sampled
  readings, 248 and 259, of which 216 were attributed to arrays. The rest of the 248 is the
  face names, 32; the 15 over was the sampler reading that garbage as held. The statement is
  the arrays now - three densities, six coefficients, a face operator of 176 - and the map of
  which conductor owns each node is 4 more, once, where a solved element has electrodes. A
  diffusive estimate is 5.7 percent lower without conductors and 4.2 with.

  **The source guard follows sizes and no longer lists them.** It refused every allocation
  sized at run time and excused 88 by their exact text, so an unrelated edit to a list of
  drives tripped it. `GridSizeScan` compiles the engine's sources and follows each size back:
  through arithmetic, locals, parameters to their arguments at every call, fields and
  properties to what is assigned to them, calls to what they return, a collection filled by
  `Add` to the loops its `Add`s are in. Storage for bare numbers is refused unless its size
  ends in constants and counts of things; storage for things only if it reaches a grid's
  dimensions. In `Einzel.Fields` and `Einzel.Transport`, which is now what is covered, **171
  allocations are judged, 168 pass by rule and three are listed** - the volume cull's per-block
  candidate lists, which are the size of a grid over 512. Fifty-odd snippets pin each way a size
  can reach a grid, each way it can fail to be shown small, and each shape of per-drive list
  that must pass.

  **A child's failure belongs to whatever caused it.** One child measured seventeen cases under
  one twenty-minute limit, and a slow case or a line on the error stream failed all of them
  with nothing naming the culprit. Each case has its own time now, counted by the parent from
  the line saying the case began; a case past it, or one that takes the process down, fails by
  name with what was written, and the cases after it are measured by a fresh child. The child
  marks on its error stream where each case begins and ends, so a line written inside a case
  fails that case alone. What still fails every case is what is about every case: no start,
  another runtime or collector, the wrong JIT tier - checked after each case now, before it is
  reported. The test that gave a cold child twenty seconds to start, build a real case twice
  and hang gives the stuck case two seconds from its own beginning instead, after a case that
  sleeps for longer than that.

  **Only the tests that watch in this process run alone.** The whole memory collection ran with
  parallelization off, though most of it only reads what a child reported. The child-reading
  classes run in parallel with the rest of the suite; `GridArraysTests`, which starts watches
  and reads this process's live set, keeps the serialized collection. Every solve a child
  measured read the same to the byte with the whole suite running beside it as with nothing
  else running; the one case that is forty small fields, whose least comes from the process's
  reading, moved by under 6 kB.

  **An interval wholly past an edge is a finding whatever other threads did.** An array added
  to the self-field failed its test as inconclusive: a refresh re-samples the step's
  coefficients across cores, those threads allocated a megabyte or two over the run, and the
  verdict asked only whether that could cover the excess. But the interval's lower end is the
  build's own arrays still alive, which no other thread can add to, so a lower end over the
  upper edge is not billed, by name: 68.95 to 69.21 against an edge of 63.24. Only an edge the
  interval straddles can be the measurement's doing.

  Mutations, each run alone: one more density held fails the two diffusive tests at 256.11 and
  260.14 against 252.96 and 257.04; one more self-field array fails its four; the density's
  values allocated without `GridArrays` fail the scan and three self-field tests; the offsets
  property read in the loop again fails all six, at up to 34,123 bytes a node; a grid-sized
  `bool[]` and a grid-long list copied to an array in the density run are refused by the scan,
  and one number a species beside them is passed; a case's time counted from the child's start,
  one limit for the whole child, an error-stream line failing every case, no fresh child, and a
  case's death failing every case each fail the protocol tests written for them. The thirty
  from earlier rounds still fail.

  The room kept for replaced storage said sixty-four doublings and held thirty-two; it holds
  what thirty-one need, which is more than an array can be doubled, and refuses by name past
  that. `docs/lessons.md`, "A bound nobody could meet was pointing at garbage" and "List what a
  rule cannot decide, not what it should".

  Full suite, 2,104 tests, passes in Debug and in Release, with the same readings in both. The
  solver's memory, protocol and source tests take 47 s in Release and the diffusive ones 75 s.

  **A ninth review found a crash this work had introduced, and a zero-margin constant standing
  for runs nobody had measured.**

  **The crash.** Sizing a density's cumulative table through `GridArrays` took two passes, and
  they asked different questions: the count kept a cell whose population was `> 0` and the fill
  skipped one that was `<= 0`. A cell that is not a number answers false to both, so it was
  passed over by the count and written by the fill, one past the end - `INTERNAL_ERROR` where a
  sequence hands a density to a trajectory phase. Both passes ask one predicate now. **And a
  density that is not a number is refused there, by its cell** (`CONVERGENCE_FAILED` at
  `/sequence`): the list-based code this replaced did not throw, and that was worse - it carried
  the cell into the table, every total after it was not a number, and every ion was drawn from
  wherever a search for not-a-number stopped, with nothing said. A cell below zero is skipped,
  as it always was.

  **The constant.** 248 bytes a node had been read on an explicit, undriven run on a drift tube
  and billed to every diffusive run. Each configuration the estimate bills differently is now a
  run in a child process, read as a slope between 129 by 129 and 257 by 257 and, for a term, as
  what it adds to the run without it:

  | configuration | stated | read, least to most |
  | --- | --- | --- |
  | plain, drift tube | 248 | 247.89 to 248.11 |
  | plain, in a bore (the conductors' map) | 252 | 251.87 to 252.13 |
  | implicit scheme | 248 | 247.84 to 248.16 |
  | a sequence whose phase ramps (1,189 assemblies), in a bore | 252 | 250.93 to 252.14 |
  | driven: the cycle-averaged well's cache | 304; the cache 56 | 303.86 to 304.14; 55.92 to 56.11 |
  | four recorded instants | 280; the four 32 | 279.88 to 280.12; 31.92 to 32.09 |
  | two species | 496; the second 248 | 495.91 to 496.09; 247.92 to 248.08 |
  | two species and their self-field | 566; the field 70 | 565.20 to 565.35; 69.22 to 69.35 |
  | self-field, one species, tube and bore, two grids | 62 | 60.96 to 61.47 |

  Every stated term held. One was missing: **a recorded instant is a copy of the density kept to
  the end**, 8 bytes a node each, and the estimate had no way to be told of one - `einzel
  estimate --snapshots <n>` now. And the ramped run could not be bounded at first: it
  re-assembles its operator every step, a few kilobytes of allocation and no grid array, so
  there was nowhere to read for a thousand steps and the most it could have held came out at 318
  against 252. A run's progress listener is asked at every step, on the thread that steps, and
  the measured runs pass one that offers the measurement a reading there
  (`LiveSet.Checkpoint`), which can only tighten the upper end.

  **In a Debug build two of them held one density more, and the code was changed rather than
  the statement.** A mixture read 503.89 to 504.11 against 496, and the ramped sequence 258.89
  to 260.13 against 252 - one array of the grid each, and only where the engine is compiled
  without optimization, which keeps every local and some of the JIT's own temporaries alive to
  the end of their method. A mixture seeded each species from a copy of one shape and kept the
  shape; the last species is now seeded in the shape itself. A sequence made the first phase's
  density in its own frame, which ran to the end of the whole timeline, so the seed outlived
  the phase it seeded - shown by a weak handle to it, alive after the second phase and gone
  once the sequence returned, and reachable from none of the run's objects, so held by the
  frame; it is now made inside the leg that steps it, as a density converted from trajectories
  is. Read again in Debug: 495.87 to 496.11 and 250.89 to 252.13, against 496 and 252. A release build never held
  either, which is why the table above did not show them.

  **Five repetitions that had to agree are back, exactly.** The sampled self-field test this
  replaced ran a run five times and held the readings together, which is what catches something
  kept from one run into the next. One measurement cannot see that, since each takes its own
  baseline. A case may now be measured several times in one child, and two things are asserted
  of four repetitions of a charged run and of a solve: the build's own grid arrays still alive
  after it has returned and its result has been let go are none, and the arrays alive at its
  peak are the same number of bytes each time - 5,148,024 four times over.

  **The allocator is public and the watch is not.** Reaching `GridArrays` from `Einzel.Fields` and
  `Einzel.Transport` had been done by showing them all of `Einzel.Core`'s internals, and
  `Einzel.Commands` still could not reach it, which forced a special public method on
  `AbsorbingCells`. `GridArrays.New` and `Resize` are public; starting and stopping a watch are
  internal, visible to the two test assemblies that measure and to the harness. No shipping
  assembly sees into another: the two grants are gone, nothing had come to rely on them, and
  `Einzel.Fields`' grant to its own tests went too - they use no internal of it. A field sampled
  for export and an imported gas field come from the allocator now, and the scan refuses by the
  whole rule in `Einzel.Io` and, in `Einzel.Commands`, wherever a size is shown to be a grid's:
  438 allocations judged, four listed.

  **A test run alone starts only the children it reads.** The fixture measured every case of
  its class, each built twice, whichever test asked. A case is measured in a child of its own
  when a test first asks for it; one solve test alone took its class's whole fixture, about 14 s, and takes
  under a second; the class takes 14 s as it did, and the memory, protocol and source tests
  together 47 s as they did.

  The harness's live figure had none of this - no warm-up, no verdict, concurrent collection
  left on. It reports the whole interval with the tests' verdict, warms up once, and starts
  itself again under the collector the children run under; **a collector written into its
  project file could not be turned off from the environment**: measured on .NET 10,
  `System.GC.Concurrent: true` in the runtime configuration survives `DOTNET_gcConcurrent=0`
  (though `System.GC.Server` yields to `DOTNET_gcServer`), so the project states none. The host for a child is looked for on the
  path again, last, the runtime check being what makes that safe. Fourteen environment entries
  that unset variables in an environment already emptied are gone.

  Mutations, each run alone. The density's finite check removed fails the two not-a-number
  tests, and with the two predicates put back as well it is the index out of range; a cell below
  zero drawn from fails its test. A static list keeping one array a run fails the repetition
  tests by what was left alive (133,152 bytes after the first of four), and the same in a solve.
  One array too many in the implicit run, the ramped phase, beside each recorded instant, in the
  well cache, in one species of two, and beside a mixture's summed charge each fail the test of
  that configuration, as not billed. `Einzel.Fields` reading whether `GridArrays` is watched
  does not compile. The forty from earlier rounds still fail, and one number a species is still
  passed by the scan.

  **An eleventh review, and CI failing the repetition tests on both runners.** Two failures of
  one premise - that the same build read twice reads the same - and neither was the engine.
  On Linux the first of four solves read 152 bytes more than the rest, and locally 32, every
  time: run once on nothing first, the measurement read all four the same (1,626,344 four times
  over), so the excess was the measurement's own first use, kept, in the first reading and in
  no baseline before it. Every child now measures nothing once before it measures. On Windows
  a charged bore run's fourth repetition held 33,824 bytes of grid arrays fewer - a 65 by 65
  coarse level, by its size - because the most of a build's arrays alive at once was taken over
  the readings actually made, and a reading is skipped wherever the bound says it cannot raise
  the least, which other threads move. A repeated case is now read at every array: 5,149
  readings a run, the same 5,214,616 bytes each of four, twice. The same skipping made a ramped
  run's count of other threads' bytes "between two readings" swing from 25 to 70 kB - a few
  kilobytes a step of its parallel coefficient sweep, over however many steps went unread - so
  that count is now taken at every occasion to read, taken or skipped: about 6 kB.

  The estimate asks every mode the run uses, so a trajectory model entering a diffusive phase
  is billed its density (`tube-entered`, 247.84 to 248.18 against 248) over that phase, and
  `--snapshots` where no density is stepped is refused. A mixture's summed charge is refilled
  in place (160 bytes asked again, where a grid is 33,800). Entering the density description
  is done in a frame of its own that clears the caller's reference to the trajectories and
  says it converted, so the conversion is counted where it happens; its warnings come first,
  as before. The conversion to trajectories refuses a non-finite density unlocated, and the
  sequence locates it and names the phase. The face operator's name is a pointer's size, not
  eight. The source scan now takes a local that its own member hands to `GridArrays` as a
  size for a grid's (round twelve; round eleven had shaped the export around the scan with a
  record it could recognize, which is gone), so an array of an export's node count made any
  other way is refused there as in the conductor map and the sequenced leg - each shown by
  adding one. And the harness's comment was half wrong in the other
  direction: `DOTNET_gcConcurrent=0` does not override `System.GC.Concurrent: true` on .NET 10,
  measured, though `DOTNET_gcServer` does override `System.GC.Server`.

  **A twelfth review: the routing change of the eleventh paid some phases twice and dropped a
  basis line.** Sending a trajectory model with a diffusive phase down the diffusive branch put
  that branch's basis in place of the solve and trajectory lines, stepped the density over the
  diffusive phases while the trajectory pilot was still scaled over the whole flight, and said
  in its text that the steps ran over the whole flight; a diffusive model whose sequence leaves
  the density was stepped through its trajectory phases; and a study decided whether an
  evaluation is one whole run from the model's own mode. **Now one decomposition, `Spans`**: a
  run not walked phase by phase spends its whole flight in its own mode, and one that is spends
  each phase in that phase's mode for its duration. The pilot is scaled to the trajectory span,
  the density stepped over the diffusive span and said to be, the two basis lines kept side by
  side with a sentence giving both spans, and a study's whole-run decision asks the same split.
  Measured with nothing solved: half a flight in each mode costs **0.5000** of the wholly
  diffusive tube, a diffusive model leaving its density halfway **0.5000**, where both were
  billed the whole. A refusal of a non-finite density names the phase that produced it by its
  index (`/sequence/2`), since names need not be unique; `einzel estimate` decides that a study
  takes no `--snapshots` before parsing the number; a step's report no longer carries the run's
  reused ledger; and a mixture's seed shape is consumed in a method of its own, so what it
  became is not reachable under its old name.

  **A thirteenth review.** The trajectory pilot of a sequenced run is now flown through the
  first trajectory phase's own field - shifted to that phase's start, as the run's leg is -
  where it was flown from zero through whatever came first: on a hold-then-extract tube the
  pilot now takes 49 steps under a gentle extraction and 193 under a strong one, where both
  crossed the same hold. `--snapshots` is refused for a mixture, whose run records no instants,
  and the refusal is located at `/args/--snapshots` rather than at the model's mode. A non-finite
  density is refused by its own exception type, `NonFiniteDensityException`, which the sequence
  catches to locate it, rather than by an error code and an unlocated path. The timeline's path
  comes out of the call that resolves the timeline instead of a second resolution.

  **A fourteenth review.** One pilot through the first trajectory phase, scaled to all of them,
  billed a later extraction at a hold's rate: every trajectory phase is now piloted through its
  own field over its own duration and the costs summed, the eight longest piloted and any others
  charged at the dearest rate measured, and the basis says each was flown from the source rather
  than from where the packet is. The pilot and the run's leg shift the field by one function
  now, `SequencedRun.Instant`. A refusal of a non-finite density says what the document can
  change - the gain or the scheme where the phase steps implicitly, the inputs that set the
  stability limit where it does not - since `densityStep` has no step of its own to shorten. A
  finite density whose population overflows a double is refused as that, not as a density that
  is not a number. `--snapshots` with no number is refused by name. The face operator's edge and
  name per face come from static data, so re-assembling it allocates nothing (asserted: 0 bytes
  over ten re-assemblies), and a self-field keeps its Poisson source between solves.

  **The memory tests were loading the CI runners, measured.** On run 44230667544 the diffusive
  memory class took 483 s of the Linux runner's test step and 248 s of the Windows one's, the
  Fields memory classes about 120 s more, and on Windows the extension tests took 394 s where they
  take 26 s on `main` - the runaway-timeout test waited 21 s for a kill declared at 1.2 s. Locally
  the measuring children took **264 s of processor time in 183 s**, and one, the ramped bore at
  257 by 257, **114 s in 27 s**: its coefficient sweep spread across every core. Contained without
  touching a bound: each child is pinned to one core and told it has one (135 s of processor time
  in 188 s after, the ramped bore 47 s in 60 s, the class 13 s longer), and a machine-wide turn -
  a lock file every test process sees - lets one measuring child run at a time across both
  measuring assemblies, and none while the energy-member cost test or the runaway-timeout test is
  timing.

  **A fifteenth review, and the instant the diffusive drift limit was read at.** The drift limit
  was sampled at a list of instants, and for a field that is staged but not driven every one of
  them read the field at zero: only the cycle average of a driven field ever saw the instant.
  It now reads the instrument at each instant by the run's own shift, at the diffusive phases'
  own starts and ends - an extraction flown as trajectories is no longer read, before or after
  the hold. A hold beside a 2 MV/m extraction is estimated at **68 steps, the 68 the run takes**,
  in either order, where reading the extraction gave 9,600. A phase whose pilot fails is charged
  at the dearest rate measured, and if none was measured the cost is reported unknown and the
  gate refuses rather than billing the trajectories nothing; the pilots share one coarse solve;
  phases are chosen by index; a calibrated study over a sequenced model re-flies its trajectory
  phases phase by phase across its range. The conductor map is billed only where an electrode
  claims a node of the density grid, the test the run keeps it by. `--snapshots 0` is accepted
  for a study, and every refusal of the flag is an AGT-3 error at `/args/--snapshots`, JSON under
  `--json`. A non-finite density with no known producing phase names none.
  The ramped memory case is shorter (1 + 2 us, from 2 + 4): on the one core a measuring child
  now has, its 256-interval build took eight of its ten minutes in a Debug child and ran out of
  them under load. Its working set is whole after one re-assembly and it still makes several
  hundred; the 256 child now takes 262 s on core 0, with 169 s of that processor time.

  **A sixteenth review.** A study over a model whose every pilot failed was billed with no
  trajectory term and passed the gate: the gate's `|| !measured` lived in the model's estimate
  alone, and the study re-flew its sequenced phases only when the model's own figure was above
  zero - which a failed pilot makes it. `trajectoryMeasured` now travels on the outcome and
  through the study, and the study re-flies whenever it is calibrated. A phase starts where the
  one before it ended (`CompiledPhase.StartOf`), in the estimate, its pilots, the resolving-power
  figure and the sequence view: recomputed as end less duration, a 3.3 us hold after two 0.1 us
  phases started 2.1e-22 s inside the extraction and read its 2 MV/m. A pilot's rate is per
  simulated second it covered, so one whose ion arrived early no longer under-charges the phases
  billed at it. The billed and kept conductor maps are one scan. A measuring child that could not
  get the machine-wide turn now measures nothing and fails saying the machine was not quiet,
  where it used to measure anyway; the timed tests assert the turn too. Making that loud is what
  showed the turn's own test had been taking the machine-wide lock: losing it once to another
  process failed the test with the second turn still held, and every measurement after waited its
  twenty minutes and refused. The turn's tests take lock files of their own now. Children are pinned to
  the highest-numbered core rather than core 0: three runs of one build took 21.8 to 45.7 s on
  core 0 and 27.0 to 27.7 s on the last core. Found on the way and not fixed here: a trajectory
  leg whose field switches at the leg's end with ions still in flight stops with
  `StepSizeUnderflow` within an attosecond of the switch.

  **A seventeenth review.** A calibrated study over a sequenced model billed its model's cloud
  of flights where its figure of merit declared its own: 64 where `transmission` at 1,000 ions
  flies 1,000. Every study now replaces the model's cloud flights with the figure's, and a model
  costed unsequenced with a cloud is no longer billed all but one of its cloud flights twice. A
  pilot measured at no cost is a measurement: one that rounded to nothing used to be dropped, so
  a cheap study read NOT MEASURED and was gated. A pilot's rate is taken over at least a tenth of
  its phase, so one that struck after a nanosecond at 2 ms of setup no longer prices the phases
  charged at it at 2 ms a nanosecond - 1,000 s for a half-millisecond phase, now 10 ms. The
  resolving power's ramp slope is taken over the same interval as its start; a diffusive phase
  with no length gives no instant (a model cannot reach the estimate with one: its field refuses
  two boundaries at one instant, as an internal error, which is recorded and left). The conductor
  scan visits only each electrode's bounding box, stops at the first claim when only asked whether
  there is one, and numbers its nodes by declaration rather than by compiled instance. A refusal
  of `--snapshots` is at `/args/--snapshots`, the spelling flag mistakes take everywhere. And the
  face-operator reuse test, which asserts a re-assembly allocates nothing, read 7,344 bytes in one
  window of a Debug run of the whole suite and none on repeat: it now takes the least of five
  windows, as the allocation tests here already do, and still requires zero.

  **An eighteenth review, landed after the merge.** A study over a sequenced model now bills what one evaluation flies.
  A figure read off the sequenced run (`transitTime`, `mobilityResolvingPower`; the registry
  entry's `ReadsTheRun`, held to the source by a test; `radialSpread` refuses a sequenced model,
  and an `ext:` objective counts when its manifest declares such a figure) is a whole sequenced run
  and flies the sequence's cloud; under space charge that is one packet, billed as the model's
  lockstep cost and not as a thousand independent flights. Any other figure flies its own ions
  outside the sequence - `flightTime` on a 2,000-ion sequenced cloud flies its three-rung ladder,
  not the cloud, because `Single` integrates through the instrument and never walks the
  sequence - and is billed those. A pilot that cannot be measured through the coarsened field is
  flown again at the declared resolution before the gate refuses - only where that solve, one per
  basis channel, is estimated within a second - and the basis says which; otherwise, or where that
  fails too, the cost is unknown. A phase whose pilot failed is charged at the dearest rate
  measured per simulated second the measured pilots actually flew, not per second of their phases. The conductor scan refuses a shape it has no box for. A diffusive
  leg is handed a density or a packet, never both, and the caller hands the packet over visibly.
  The export's grid arrays stay with the allocator: a watch runs only in a measuring child or in
  `Einzel.Fields.Tests`, neither of which exports, and an allocation on any other thread is counted
  apart as off-thread rather than read as the build's.

- **A step that lands on a switch belongs to the phase ending there, and a trajectory leg now
  reaches its switch.** A sequenced run whose trajectory phase was followed by one that changes
  the field, with ions still in flight, stopped with `StepSizeUnderflow` about an attosecond
  short of the switch - `9.99999999992e-8 s of 1e-7 s` - and refused the whole run. Traced, not
  guessed: the integrator cuts a step to end exactly on a switch, and Dormand-Prince's last two
  stages sit at the step's end (`C6 = C7 = 1`), where a time on a boundary belongs to the phase
  starting. So the step that wholly belongs to the phase ending sampled the next one at its end,
  the error estimate read the jump as error and refused it, and each retry approached the
  switch by a shorter accepted step - seventy-seven accepted and twenty-eight refused in the last
  nanosecond - until one underflowed. A field that meets no switch never sees this. A staged
  single-mode run usually came through it, by the same run of refusals: a facing pair crossing a
  switch in `SwitchCrossingTests` took 112 accepted steps and takes 47, and that test now asks for
  a time past the switch instead of a step count that was counting the defect.

  `ITimeVaryingField.ElectricFieldBefore` asks a field for the left limit at an instant: the
  phase ending, on a boundary, and the level ending at a rectangular drive's edge. It has no
  default, so a wrapper cannot forget it; the sequenced field and the staged solved field answer
  by side, a held field answers with its one state, and the composites forward it. **By side, not
  by an instant a hair earlier**: on a shifted leg an ulp of the leg's clock is far smaller than an
  ulp of the instrument's - a leg from 1.40141743e-6 to 3.00152224e-5 s maps its own end an ulp
  *past* the instrument's - so `TimeShiftedField` recognizes a switch it reported by identity:
  an instant equal to `boundary - offset` is that boundary, found in the leg's own switches, read
  once and bounded at the leg's end. The step cut to a switch - and a detector, electrode or
  discontinuity landed on at its end - asks its end stages from before and hands on the next
  phase's derivative.

  **The reference flights and the corpus are bit-identical except where a step lands on a
  switch.** The scaffolded reflectron, the planar mirror pair, the einzel lens and the rectilinear
  trap fly the same digits and step counts, and 40 of the 42 corpus examples give identical
  `run --json`; the two that differ are the two that switch. `sequenced-uniform` moved from
  5.2193585800816775 to 5.219358580084054 µs against a closed form of 5.2193585800840523 - from
  4.6e-13 to 3e-16 - and `sequenced-extraction` by 6e-12 relative, inside its plates' 1e-7
  fringe. The solver-behavior version goes to 3, since a staged flight's numbers moved.

- **A phase that ends where it begins is refused as a model error, at its duration.** A phase
  short enough to vanish in the sum of the ones before it - a 1e-30 µs phase after 6 µs - has a
  positive duration and an end equal to its start, so it passed validation and the sequenced
  field then refused two boundaries at one instant with an `ArgumentException`: `INTERNAL_ERROR`,
  exit 6, "a defect in einzel" for a document whose mistake is a duration. Validation now adds the
  durations up from zero exactly as the schedule and both sequenced fields do, and refuses a
  phase whose end does not exceed its start as `VALUE_OUT_OF_BOUNDS` at `/sequence/<index>/duration`
  (AGT-3), exit 1, from `validate` and `run` alike. A zero duration was already refused at the same
  path ("a stage must last a positive time") and is pinned beside it. The field's own check stays,
  as the backstop for a caller that builds one without validating.

  **The first review of that fix, and why it was still arithmetic.** It asked the field "from
  before" at the step's end time - `x + (b - x)`, a sum that misses `b` in about one draw in twenty
  - so whether the ending phase was asked still depended on the sum landing. The switch is now
  carried by identity: the integrator hands the end stages and the handed-on derivative the switch
  exactly as the field reported it, the field compares it with its own boundaries by equality, and
  where the sum of the steps missed the switch the clock is set to it, so the next switch asked for
  is the one after. A shifted leg reports a switch as `boundary - offset` and recognizes it by that
  same expression, which picks the right one of two boundaries three ulps apart, where snapping by
  distance could not. Four hundred random switch instants on a sequenced field and twelve random
  stage lengths on a solved one now take no more steps than the same flights stitched from their
  phases; the two ways the review predicted it could fail - the sum, and the clock left an ulp short -
  each fail that random test when restored. **A third came out of writing it**: the ceiling has the
  same defect. A flight cut to its `MaximumFlightTime` that the steps' sum leaves an ulp short is
  offered a step of an ulp and ends as an underflow - 1 of the first 11 random ceilings did - and
  the clock is set to the ceiling in that case too. Both snaps happen only where the sum missed, so
  every flight that landed is untouched: the four reference flights and all 42 corpus examples are
  identical to the commit before.

  `ElectricFieldBefore` and `PotentialBefore` have no default now, so a wrapper cannot forget them:
  the compiler named the four test wrappers that had. A phase is refused at its duration only
  where it rounds to nothing against the time before it; a phase shorter than the integrator's
  smallest step runs, flown as a separate leg or within one staged flight, because the integrator
  reaches a switch or a ceiling closer than that step. The extra field evaluation a landing step makes, and the one a magnetic step always
  made, are counted (`DormandPrince54.Evaluations`), checked against a field that counts what it
  is asked. The diffusive leg takes the caller's packet by reference again, with no second variable.

  **The second review found the ceiling snap was only half the fix, and the packet integrator had
  none of it.** An ulp short of the ceiling is reached by more than one road: an analytic drift's
  run over speed lands there (0.3 m at 3000 m/s is 1.4e-20 s short of 1e-4 s, and where the
  field-free region ends inside the next 1e-13 m no second drift is taken), and a step that ends on
  a switch and on the ceiling - equal by difference from where it started, an ulp apart - was set
  back onto the switch and not then onto the ceiling. Both left less than the smallest step and
  ended as `StepSizeUnderflow`. The fix is general rather than a third snap: **less than the
  smallest step from the ceiling is the ceiling**, and a switch closer than the smallest step is
  reached - the clock set onto it and the flight gone on in the next phase - rather than being an
  underflow before the first step. The packet integrator, which flies space charge, cut no step to
  a switch at all: a sequenced packet crossing one into a field two thousand times stronger took
  **58 to 103 refused steps** at it and then crossed it on the smallest step. It now cuts, asks the
  phase ending, and sets its clock as the single-ion path does - **0 refused**. A leg's switches are
  read a window at a time - the first time a query needs them, up to the first switch past the
  leg's end or a window's worth, and again from where a query passes them - so a query is a
  binary search, allocation-free, rather than sixteen decrements and a scan per stage; 35,610 instants on and around every switch of sixty
  random legs answer exactly as the scan did. Validation counts a phase's duration toward the next
  one's start even when it refuses that phase for something else, and refuses a duration that
  converts to infinity (1e306 hours) as not finite, which passed both checks before. The estimate's
  pilot flies the leg the run flies, end less start, not the declared duration; and it no longer
  falls back to a declared-resolution pilot whose solve is estimated past a second - on the Astral
  that fallback was the run's whole solve inside `estimate` - nor calls a declared-resolution
  pilot a floor from a coarser field.

  **A sweep-cost test that failed on Windows CI was the runner, not this branch.** One more energy
  member cost 22.7 ms against a 23.2 ms solve there; locally it is **2.5-2.7 ms a member on both
  this branch and `main`** (0.04 solves). The three timings were each cheapest-of-three in a row,
  so a burst of load could slow one and not the others - CI's sweeps came out seven times this
  machine's while its solve came out a third. They are now taken interleaved, round by round,
  cheapest of seven: **0.18 solves** as the code stands, **1.27** with the solve put back in the
  member loop.

  **The third review: a held field had two states, and a rectangular edge had one side.** A field
  held at an operating point is one state at every instant - that is what holding it is for - but
  asked from before a switch, the sequenced and the staged solved field gave the state ending
  there, so a field held on a boundary answered with two states; and a held field still reported
  the switches it no longer has. Both now ignore "before" and report no switch when held. And every
  waveform's "from before" was the value at the instant, which for a rectangular wave on its edge
  is the level after it: a 1 MHz square wave whose edge lies on a stage switch took **27 refused
  steps** there and takes **0**. `RfWaveform.Before` is the left limit, and the oscillating uniform
  field, the ideal quadrupole and the staged solve's drive terms ask it. A leg's switches are read
  the first time they are asked for rather than when the leg is made - the ramped diffusive path
  makes a leg every density step and asks it nothing, and making one went from **3,216 bytes to
  40**, the leg itself. `radialSpread` is no longer counted as reading the sequenced run: it
  refuses a sequenced model. The estimate's declared-solve budget charges one solve per basis
  channel. And a phase refused as too short still has its set, ramp and mode checked - which
  needed each phase's parameters resolved against its own errors, since the parameter surface
  refuses to resolve into a list that already holds any error at all, so every phase after a first
  mistake was silently skipped.

  **The fourth review: a surface met at a switch is the step that met it.** A detector, an electrode
  or a field discontinuity reached exactly at the end of the step cut to a switch was landed on by
  re-running that step with no switch, so its last stages sampled the next phase: an ion struck a
  wall with **7,063 m/s** from a field-free phase that left it at 3,000. The landing is now the
  step, asked of the phase ending, with the clock set onto the switch. A leg's switches stop at
  the first one past the leg's end, so a five-phase leg of a 200,000-phase staircase reads its own
  seven or so where it used to give up holding and scan the instrument on every query. An `ext:`
  objective is billed as the sequenced run when its manifest declares a figure that reads it. **Not changed, deliberately**: ordinary field evaluations on a leg still go through the
  switch lookup rather than adding the offset, because the derivative handed on at a switch is
  asked through that same evaluation, and where `(boundary - offset) + offset` rounds below the
  boundary it would be the phase that has ended; the lookup is one binary search over the leg's
  few switches and allocates nothing.

  **The fifth review.** A leg reads its switches a window at a time - up to 4,096, or to the first
  past its end - and reads the next window when an instant passes the last; nothing scans the
  instrument per evaluation any more, and an unbounded leg over a 70,000-switch staircase asks it
  **8,192** times over 100,000 evaluations where it asked two or so per evaluation. The sequenced
  field and the staged solve find their next switch by halving. Two instrument switches closer
  than the leg's clock can tell apart (one ulp apart, offset 1.08e-7 s) report at one leg instant:
  the leg used to hand the inner field the first of them and report no switch after it, flying
  the one-ulp phase between them for the rest of the leg; it now takes the state before the first
  and after the last there, and the run says so (`sequence.switches-collapsed`). Validation no
  longer refuses a phase shorter than the integrator's smallest step - measured to run, as a leg
  and as one staged flight - and refuses only a phase of no time at all; one mistake on the
  parameter surface met by five phases is one error. A study figure that does not walk the
  sequence is billed its solves and its flights through the whole instrument, launch to ceiling,
  not the density the run steps (the same cost whether the drift is 1 or 100 times longer, where
  a transit goes from 79 to 1,532 s; ten times the ceiling, ten times the flight). `einzel
  estimate` takes `--project` for a study, as the study verbs do, refuses it for a model, and
  refuses a study whose extension the project does not hold. And a Windows CI failure
  of `AQueryNeitherScansNorAllocates` (4,160 bytes once, over 30,000 queries) was one-off runtime
  work landing in the measured window, not a query allocating: the measurement now warms the
  path and takes the cheapest of five windows, and a per-query allocation would still be thirty
  thousand of them.

  **The sixth review.** A packet member that strikes or stops at the end of a step landed on a
  switch records the switch, as the members still in flight do: 42 of 800 used to record an ulp
  short. A refused negative duration is taken at its magnitude for the phases after it, so one
  validation reports both it and a later phase that would vanish, the second saying what it
  assumed. Every switch lookup shares one bisection (`SortedInstants`), held to the scans it
  replaced on boundaries, ulps either side and NaN. A trajectory leg is bounded at its phase's own
  end; `start + (end - start)` equals `end` for these, so that is clarity rather than a fix.

  **The seventh review.** A phase whose duration is refused still has its set, ramp and mode
  checked. A mistake on the parameter surface met by several phases is one error that names every
  phase that met it. A switch past a leg's end that shares the leg's last instant with one before
  it is no longer counted as a collapse the leg meets, and a first query past a window's worth of
  switches reads from the instant itself, where it used to find no switch at all. A packet that
  crosses a switch closer than the smallest step starts the next phase from a proposal of its own,
  as a single ion does, rather than growing back from a tenth of an attosecond. The minimum step's
  default lives in `IntegrationSettings` again; nothing else read the constant.

  **And the sweep-cost test stopped timing.** It failed on Windows CI a second time, after the
  round-two hardening, reading one more member at 15.5 ms against a 21.1 ms solve on a build that
  solves once. Whether a sweep solves once or once per member is a count, so it now counts field
  assemblies (`FieldAssembly.CountBuildsForTest`, per flow so parallel tests do not mix): one for
  three members and one for twenty-one, against three and twenty-one with the solve back in the
  loop. The timings are still printed, as information.

  **The eighth review.** A collapse is said when a flight reaches the instant it skips, not when a
  leg's switches are read, so a run whose ions all stop short of it says nothing. A study naming
  an extension the project does not hold is refused with or without `--no-calibrate`. Space charge
  no longer makes a figure walk the sequence in the estimate: flightTime on a pushed sequenced model
  is billed its own flights, and a cloud figure one packet through the instrument and its self
  field, neither the density the run steps. A zero duration advances the time by exactly zero,
  which is known, so a later phase that vanishes is still refused in the same round. A bounded
  sequenced field reports its switches; left to the interface's default it reported none, and a
  flight stepped across them. `PotentialBefore` has a default (the potential at the instant), since
  only a region's fringe reads it. Rectangular drives' edges as switches are left for their own
  change, in SPEC.md's list: they move every digital-drive result.

- **Ions in a gas drew from correlated random streams, and every seeded gas number is now another realization.** Each ion's collision sampler was `new Random(Gas.Seed + index)` - in the ensemble figures, the pushed-packet path, `einzel compare`, the sequenced trajectory leg (which added `phaseIndex * 1_000_003` as well), and in the unit tests that measure equipartition and mobility. .NET's seeded generator is a subtractive one whose state is linear in the seed, so the k-th draw of member i+1 minus the k-th draw of member i is **one constant modulo one**. Reproduced before touching anything: over 2,000 consecutive members, at draws 0, 1, 2, 5, 17 and 100, the spread of that wrapped difference is **1e-14 against 1/sqrt(12) = 0.2887** for independent uniforms, and the correlation between members up to eight apart reaches **0.74 against a sampling error of 0.007**. An ensemble was a lattice across each draw rather than a sample of it. The same spelling made member i+1 of seed s the same ion as member i of seed s+1, so two runs at "different seeds" shared all but one member.

  **`MemberRandom` is the only derivation now, and the old spelling has nowhere to go.** Seed, member index and sequence leg are three arguments, each followed by the SplitMix64 finalizer and never added; the key seeds xoshiro256**. `CollisionSampler`'s and `MemberRandom`'s constructors take the member as a **required** argument, so a call site has no single integer to add an index to, and `MemberStreamSiteTests` reads every `new Random(...)`, `new MemberRandom(...)` and `new CollisionSampler(...)` in `src/` and refuses an argument list with a `+` in it. Mixed streams read 0.286 to 0.294 on the same statistic, the worst of 24 member-to-member correlations is 0.021 against a four-standard-error bound of 0.028, sixteen-bin chi-square across members is 16.2 and 18.2 against a 99.9th percentile of 37.70, and a single-bit change of any argument moves 32.0 of the key's 64 bits on average. Every statistic in `MemberRandomTests` is also applied to `new Random(seed + index)` as its control. **Mutation-checked both ways**: backing the stream with `Random(seed + member)` fails the difference, correlation and sampler tests; replacing the mixed key with the bare sum fails the avalanche, key-collision and sampler tests. **The uniformity test passes under the first mutation**, which is right and worth knowing - a lattice is perfectly uniform, so no marginal test can see this defect.

  **Every stream changed, a single ion's too.** Keeping member zero on the old generator would have meant two generators and a special case; one ion's stream has no neighbor to be correlated with, and any seeded gas result is one realization either way. Re-measured, with what each read on the correlated streams:

  | | before | after |
  | --- | --- | --- |
  | Collision rate vs n sigma <g>, 20,000 ions | 0.9995 over 12,076 | 0.9966 over 12,041 |
  | Equipartition, single-ion path | 0.9524 after 288 | 1.0176 after 290 |
  | Mason-Schamp mobility, 150 ions | 1.0127 +/- 0.0373 (0.34 sigma) | 1.0323 +/- 0.0380 (0.85 sigma) |
  | Cross-mode drift, 200 ions | 13.2555 +/- 1.3584, 0.43 s.e. | 13.1428 +/- 1.4233, 0.49 s.e. |
  | Drift at 166 Td, 120 ions | 265.2 +/- 4.1, 1.393x | 263.7 +/- 3.5, 1.401x |
  | Packet equipartition, 200 macroparticles | 0.930 | 0.938 |
  | Pushed ball in 10 Pa, RMS radius | 8.07 mm | 7.09 mm |
  | Graded gas, ramp and reversed ramp | 11,458 / 19,700 | 11,334 / 19,731 |
  | Stepped flow, carry against 200 m/s | 204.5 | 199.75 |
  | Corpus `thermalization`, of (3/2)kT | 1.0145 | 0.9675 (s.e. 5.3%) |

  The rows that carry a sampling error - the mobility, the cross-mode drift, the 166 Td drift and `thermalization` - each moved by less than it, so **no conclusion changed**; the rest carry no error and are realizations that moved, the pushed ball by 12% on 60 macroparticles. That is itself a finding, and not one to lean on: these tests average over hundreds of collisions per ion, which is what washes a lattice in the first draws out. The flow-carry difference (120.000 and 0.000) and the two bit-identity controls are unchanged by construction.

  **Two things passed on the old streams by luck, and the new streams said so.** `gas-flow-carry` is **one ion** asserted to 10% of `L/u`, and one ion's first-passage time has a relative standard deviation of `sqrt(2D/(uL))` = **9.0%** by closed form (`D = kT/(m nu)` = 0.81 m^2/s with the momentum-transfer rate, 6.15e3 /s) and **8.0 +/- 0.7%** measured over sixty seeds about a mean of 4970 +/- 52 us. So about one seed in four fails a 10% band with nothing wrong; the declared seed read 4904.5 us before and reads **6039.1** now, 2.3 standard deviations long. Its tolerance is now three of those standard deviations, and **the seed was not changed to find a draw that passes**. Its description had said the ion "diffuses about eight millimeters, 0.8 percent" - ten times too small, and where that figure came from is not established. And the CLI test for `gas.pressure-extrapolated` needed a collision beyond the imported field on a flight expecting 1.75 of them, so one seed in six has none; it runs at 0.005 mbar now, where that is one in eight thousand. **A stochastic test that has only ever been run on one stream has not been shown to pass.**

  **Also fixed while there**: `FunnelDampingStudy` printed "864.6 m/s of radial speed becomes 255.7" as a quoted sentence under a table that now says 166.9 - a test carrying a number in its prose, which this file has recorded before. The prose points at the table.

  **Not re-measured, because each is hours**: the linear-ion-trap and Stellar scan widths and scan-out efficiencies, the slot exit-optics table, the capacity and Kohn-theorem runs, the low-pressure retuning, and the einzel-lens gallery's gas series. All are seeded gas ensembles, their published values are realizations on the old streams, and the ensemble ones were drawn on a lattice. **Not touched**: the diffusive mode draws nothing; `IonCloud.Draw` and the density-to-trajectory conversion each draw a whole ensemble from one stream in sequence and never derived one per member. Also not re-measured: the PNNL funnel's low-m/z cutoff (trajectory mode, a 20-ion cloud a point, backing a "Met" row of SPEC.md's phase table) and the `einzel compare` figure at 82.8 Td (252.1 +/- 6.8 us). The solver-behavior version goes to **4**, because every seeded gas result moved; at 3 a gas result stored before this change would have verified as current. **Found on the way and left open**: `einzel preview` flies a gas model in vacuum and says nothing - `gas-flow-carry` previews at 5000.0000 us at every seed, which is how sixty "seeds" first came back identical. `docs/pressure.md`, "One stream per ion".

  **A review found the fix had reached N-1 of N ensemble paths.** A model with a gas and **no cloud** flies its ensemble figures - transmission, resolving power, arrival spread, confined, the focusing coefficients - as a sweep of launch energies, one ion per offset, through a factory in `FiguresOfMerit.Setup`. The first version of this change labeled that factory a single-ion site and gave it `member: 0`, so **every member of the sweep drew the same stream**: not a lattice, identical collisions at identical instants, and a resolving power made of the energy spread alone - **1293.6 on `gas-flow-carry`, where one ion's 9.0% transit spread implies about 2.4**. It predates this change (all members got `Gas.Seed` before) and the change had called it fixed. The factory now takes the member index and each sweep member passes its own; the flight-time study's three refinement passes stay on member zero, since they are one ion flown three times. **And the sweep stopped collapsing in a gas**: a zero energy spread, or a source at rest, used to fly one ion and say every member was the same ion, which stops being true the moment each draws its own stream. **Two things a review measured that the first version's tests could not see**: reverting all four ensemble call sites to `Gas.Seed + index` failed **0 of 67** gas, sequenced, space-charge and compare tests, because each figure the lattice moves moves inside its own sampling error - which is why the guard against that is a source scan rather than a statistic. `ASweepInAGasFliesDistinctIons` flies 21 ions alike through a thin gas with no energy spread and requires an arrival spread above a millionth of the flight: on the shared stream it reads **5.0e-16** (rounding in a standard deviation of identical doubles), with the collapse restored it reads nothing at all, and each mutation fails it alone. Not re-measured, because no published figure was found that rests on it: any ensemble figure of a no-cloud gas model.

  **And a second review found that fix went one figure too far.** The focusing coefficients and the plateau excursion read the same sweep, through `EnergyScan`, and there a stream per offset is wrong the other way: a focusing coefficient is a derivative of flight time with respect to energy and the plateau a difference across it, so decorrelating the offsets puts one ion's whole collisional transit spread into every difference and fits that. **`EnergyScan` now gives every offset member zero's stream - common random numbers** - so the ions meet the same draws and differ in energy alone; the transmission, arrival-spread and `confined` sweeps keep a stream per member. Chosen over fitting ensemble means, which a review also proposed: the quantity asked for is the energy dependence of a flight, an ensemble mean multiplies the cost of a figure an optimizer evaluates hundreds of times, and it would still leave its noise in the higher coefficients. `TheEnergyScanSharesOneCollisionStreamAcrossOffsets` asks for the plateau of a 1e-4 energy spread through a thin Langevin gas - where a collision's instant does not depend on speed, so with shared draws the flight time is smooth in energy - against a hundred times the vacuum closed form `(1 - s)^-1/2 - (1 + s)^-1/2`: **1.01e-4 shared, 0.32 with a stream per offset**. The same review found `transmission` and `confined` still assembling the field inside the member loop, which a gas made expensive - members that stay distinct at zero spread meant twenty-one solves and twenty-one copies of the field's warnings. Both build it once, as `Ensemble` does; `AGasSweepAssemblesItsFieldOnce` counts one assembly for 3 members and for 21, and four with the build back in the loop at three. Both tests fail under their mutation. Still open, and older than the gas: the focusing envelope carries the fit residual as every coefficient's half-width, which understates c2 and c3 (SPEC.md, R0).

- **The pages a newcomer reads are counted and run by tests, and the counting found nine things
  the pages had wrong.** SPEC's R1 is "somebody else can install it and get through a first
  hour". The tutorial, the SIMION page and the install page already existed and their links,
  flags and warning codes were held by tests; nothing held a count, a table or a quoted output.
  Two test classes do now. `DocumentationCountTests` reads each claim out of the prose and
  counts the thing itself: templates against `DeviceTemplates` (23, and every name on the
  templates page), examples against `ExampleModels` (42), the schema version against the
  reader (0.15), the version against `Directory.Build.props`, the figure-of-merit table against
  the registry in both directions with its unit column, the exit-code table against the
  enumeration, the assembly table against `src/`, every verb the dispatcher takes against
  `docs/cli.md`, every electrode shape the validator names against the pages that list shapes,
  the shell's view count against the window's own markup, and the archive count, runtime list
  and installer name against `release.yml`. `TutorialFirstLensTests` runs the tutorial: every
  `$ einzel` line on the page in order in a fresh project, the edits made from the page's own
  JSON blocks, and what is printed compared with what is quoted. 29 commands, 123 lines
  compared in full, 10 in part and 16 by label, about 7 s.

  **What was wrong, all found by writing the consumer.** The figure-of-merit table had 14 of
  23 rows. `docs/cli.md` said `render still` was refused as not built, and named a
  `self-update` verb that does not exist. `docs/model-format.md` and the SIMION page both said
  there is no angular-divergence setting, "on purpose"; a cloud has had `divergence` since the
  beam work, so a SIMION user was told a thing they would look for first was absent. The
  model-format page listed three volume primitives of five and three plane ones of four. The
  architecture table had no `Einzel.Update` row and listed `Einzel.Compute`, which is planned
  and not built. SPEC's opening line said 1,744 tests "bar the WPF project" and 39 examples,
  against 2,802 listed test cases in thirteen assemblies with no Windows-only project, and 42.
  The release page said the checksum file covers the archives; the workflow sums the
  installer's files too. And both `einzel estimate` excerpts in the tutorial were stale three
  weeks after they were pasted: 0.87 s and 9.1 MiB quoted against 0.08 s and 8.6 MiB, and 8 s
  and 81.9 MiB for the scan against 1 s and 77.3 MiB, with a sentence calling the estimate
  pessimistic that the measured pilot has made untrue (1 s estimated, 1.1 s taken). Every other
  number on the page was re-run and stands: 8.394351 us, a crossing at 129.115873 mm at 500 V
  and 96.844457 mm at 600 V, 96.866176 mm with the mesh doubled.

  **The tutorial's prose is checked from the output, not from itself.** The mid-plane is
  30 + 6 + 24/2 = 48 mm from the parameters the page prints, so "focal length about 81 mm" is
  the measured crossing less 48; the mesh-doubling paragraph's 0.02 mm and 1 ns are differences
  of two quoted runs; "the warning is gone" requires the first solve to carry
  `mesh.node-on-shared-face` and the second, after the edit, to carry none; the scan's 500 V
  and 600 V rows must be the single runs.

  **Three things I got wrong on the way, each a check with no teeth.** The first tutorial test
  held every estimate row by its label because the row carries a wall-clock time, so the stale
  excerpt that motivated the test would have passed it; now only the number directly before
  ` s` or ` ms` is free and the mesh and the memory are compared. The installer-name check
  asked whether the workflow's name appears on the install page, and it appears twice, so
  renaming one occurrence failed nothing; every `-Setup.exe` name on the three release pages
  must now be the workflow's. And the shape check accepted a shape named anywhere on the page,
  which is presence and not placement: it found the missing `revolve` and `polygon` and could
  not have kept them, since every shape has a section of its own.

  **Two reviews then reverted the pages one claim at a time, and 16 of 19 reversions passed.**
  Each was a check holding less than it said. A label is the words before the first number,
  so the `--version` line, which starts with one, was held to the empty string - which every
  line starts with; the `total` and `basis:` rows of the estimate were held to their labels,
  so the stale excerpt still passed; each count was read at one sentence on one page, so
  "19 templates, 39 examples, schema 0.9" appended to the README passed; the Windows-only check
  matched three literal strings, so "The shell is Windows-only and needs WPF" passed; the shape
  lists, `render still`, `self-update`, the divergence heading, the checksum scope and
  `Einzel.Compute` could each be restored; the "Not yet built" sentence was cut at the first
  full stop, inside `Einzel.Compute`, so only the first name was read; and SPEC still said
  eight views and that the update notice waited on `Einzel.Update`. Now a label must be
  non-empty and a line carrying a commit, a core count or a rate is held to everything but
  those; a count of fifteen or more templates or examples, or a schema version, anywhere on a
  live page is compared; any present-tense line naming WPF, Windows-only or a `-windows` target
  fails; each shape list is read from the sentence that opens it; `docs/cli.md` must count and
  name every render sub-verb; and SPEC's view and template counts are read too. All nineteen
  reversions, re-run, now fail. Two XML remarks in `Einzel.Core` that also denied a divergence
  setting were corrected; they are comments, and `einzel schema` reads summaries only.

  **Not held by any test**: a claim with no number or name in it; the tutorial on Linux (run here
  on Windows only, in Release and in Debug); the cold-start timings on the CLI page;
  and the installer itself, which the workflow builds and nobody outside it has installed -
  26.1.0 is still a draft release. Following the tutorial re-confirmed five entries in SPEC's
  "R0, continued" list and fixed none of them, by rule.

  **A third review found three more, and two were checks holding less than they said.** The
  divergence check matched only "there is no ... divergence setting", so the deleted SIMION
  bullet, "**No angular divergence setting.**", could be restored and pass; a bullet or heading
  that opens with the negative now fails, while prose saying the cloud once "had no divergence
  setting" still passes. The `decimated to` line was held by its label because its point counts
  follow the step controller, which also freed the tolerance before them - and that is set by
  the render specification and the page, so `0.14 mm` could become `1.4 mm` unnoticed; the
  tolerance is compared now and only the counts are free. And `einzel doctor` exits 1 on a
  machine with no Python, which the install section allows and the test refused: exit 1 is the
  page's success there when the interpreter is the one and only failing check. All three
  restored on purpose fail; the doctor rule is tested on its own, since a machine with Python
  cannot exercise it.

  **A fourth review and the first Linux run, and the page now says what the program does on a
  machine unlike the one it was written on.** The tutorial test's first run on the Linux runner
  failed on `einzel report`: the `lens-focus` row read `1 warning(s)` against the page's `0`.
  The three 500 V runs of that model each printed one line more there than on Windows and the
  600 V run did not, which is where `CONVERGENCE_ORDER_BELOW_NOMINAL` goes - an order fitted to
  integrator noise, already a kind the test does not compare whole. A run carries that code once
  at most, so a report row is now held to its mark, manifest and count of numbers exactly and to
  the page's warning count or one more, and the page says the row can read one higher elsewhere.
  The version line required `+<commit>`, which only SourceLink adds and only from a `.git`
  directory, so the test failed on a build from a source archive; the commit is optional now and
  the version before it still must equal `<VersionPrefix>`. And the page said a missing
  interpreter "does not matter" without saying what `doctor` then prints; it now quotes the
  `WARN python interpreter` line and says `doctor` exits 1. Mutations: requiring the commit
  again fails three cases, an exact warning count fails one, any higher count fails one, and
  ignoring the count of numbers fails one.

- **`--help` switched every command-line check off, and most verbs never looked at it.** The
  review's item was that the CLI accepted any unknown flag: `einzel run m.json --vtuu` ran with
  defaults and exited 0, the mistake the model format refuses an unknown key for (Amendment 14).
  Re-checked against a build of the unfixed commit, the flag registry of PR #75
  (`VerbFlags.ByVerb`) had closed that line - exit 1, the flag as the error's path, JSON under
  `--json` - and left six others, the first of them the same defect by another door:

  | command line, unfixed | what happened |
  | --- | --- |
  | `run m.json --vtuu --help` | ran the model, wrote results, exit 0 |
  | `test --help`, `init --help` | ran the tests; made a project where it stood |
  | `run m.json --project a --project b` | ran in `b`, exit 0 |
  | `validate m.json --json=false` | wrote JSON, exit 0 |
  | `render --zzz` | the section's usage, the flag never mentioned |
  | `validate m.json --` | `INTERNAL_ERROR`, exit 6 |
  | `run -vtu m.json` | "run was given 'm.json', which it does not take" |

  A line asking for help was "left to the verb, as it always was", so nothing on it was checked,
  and only the verbs that need an argument answered it with a usage. The test that pinned that
  behavior walked five verbs, **every one of which needs an argument**, so it never met a verb
  that runs with none - the same shape as a conservation test that only ever saw a uniform field.

  **Now:** `einzel <verb> --help` prints that verb's help and runs nothing; the help is generated
  from the registry (`VerbHelp`), so a flag cannot be accepted without being listed, and the
  flags written by hand on the top-level help's verb lines are held to the same registry, so one
  cannot be listed without being accepted. An unknown flag's refusal names the nearest flag that
  verb reads (`did you mean --vtu?`; the same spelling in another case, one or two slips, or a
  prefix) and guesses nothing where none is close. A flag given twice is refused unless the
  registry says it repeats (`outline --set`, held to the flags the source reads through every
  occurrence), a switch given a value other than `true` is refused, `render` with no kind is
  held to every flag any kind reads, a bare `--` is a validation failure, and a word with one
  dash that is or is near a flag is refused at that word. `render` alone and `render --help`
  show all four kinds, and the top-level help lists `render still`, which it had omitted.

  `UnknownFlagTests` walks all 38 verbs and sub-verbs - enumerated from the registry and held to
  the dispatcher's own switch, 31 arms, with count guards - through **168 misspelled flags, 139
  doubled ones**, every switch given a value and every flag with one dash, and holds the **18
  command lines the shell journals** to the registry (three flags among them, all read; the MCP
  server journals and starts none). Expectations are the registry's own statement or arithmetic
  on a spelling: a flag with its last letter doubled is one slip from itself. **Thirteen
  mutations, all caught**: the unknown-flag refusal (6 tests fail), the suggestion (2), help
  before the verb (8), each of the twice, switch-value, no-name, no-kind and one-dash checks
  (1 or 2 each), a flag added to or dropped from the generated help, a misspelled flag on a
  top-level help line, the `render still` line removed, and a misspelled flag in the shell's
  journal.

  **Three things got wrong on the way.** The page describing the fix quoted `einzel run m.json
  --vtuu --help`, and `WrittenCommandLinesTests` - which holds every written command line to
  the registry - failed on it, forty-eight minutes into the one full run of the CLI tests; it
  is now the one named exemption there. `CommandLineMatrixTests` built its value cases on
  command lines that already carried the flag under test, so once a doubled flag was refused
  every such case was about the doubling. And **the mutation check for help reproduced the
  defect it was checking**: with the help answer removed, `init --help` scaffolded a project in
  the test output folder, which had to be removed by hand - a later `einzel test` run from
  there would have found it. **And the first commit left the line in front of every verb**:
  `einzel --version --zzz` printed the version and `einzel --help --zzz` the help, dropping the
  word, and `einzel help run` printed the top-level help where the verb's was asked for. Both
  now take nothing after them but `--json` - and help a command, whose help it then is, the
  same bytes as `einzel run --help` - and refuse anything else at the word (exit 1, JSON under
  `--json`). Six cases and the `--json` control; mutated twice (the trailing words ignored:
  nine fail; `--json` refused too: six fail).

  **A review of the branch found the same defect by the short door, and four smaller ones.**
  `-h` was help only in front of a verb: after one it was an argument, so `einzel init -h` made a
  project in a folder called `-h` and `test -h` tested it. It is help wherever it stands as an
  argument now (a flag's value of `-h` is still that value). A help request is held to itself:
  `--help=no` and `--help --help` are refused as any switch would be, and `ext bogus --help` or
  `help ext bogus` is refused as an unknown action where it answered with every action's help;
  the rest of a line asking for help is still not read, so `run m.json --vtuu --help` is run's
  help, as decided. `einzel --version --json zzz` was refused at `/args/1`, which is `--json`;
  the path is now the word's own place. `einzel --version --json` and `einzel --help --json`
  write JSON (the version; every command's help from the registry) where they wrote text, and
  `einzel --json run ...`, `--json` in front of the verb, is refused as JSON at `/args/0` saying
  where it goes, where it was an "unknown command" with nothing on stdout. And `ext --help` left
  out bare `ext`'s own `--project`, which `ext --project p` accepts; the family help lists the
  bare entry now. Fourteen test cases failed before the fix and pass after; nine mutations, each caught by
  the test written for it.

  **A second review found the help paths still trusting what they were handed.** `einzel ext -h
  list` was the whole family's help and `ext -h bogus` no refusal, because the sub-verb scan
  stopped at the single dash; it skips `-h` as it skips `--help` now (a `-h` that is a flag's value
  is still consumed by the flag). `run --help --json=false` and `help run --json=false` wrote JSON,
  and `--version --json --json` was answered: a help or version request now refuses `--json` given
  a value or twice, as a verb that runs does. `help run --help=no` and `help run --help` were
  answered, the leading `help` not being a word the parser reads; it now counts toward help asked
  for twice. And `einzel --version --` and `--help --=x` were exit 6 again - the top-level refusal
  built a flag path from the empty name - and a name of only spaces (`"-- "`) reached the same
  throw on every verb; both are located at the word's place. Fifteen new cases; six mutations,
  each caught. Left: the per-verb help says which flags a verb reads and whether
  each takes a value, not what each means. `docs/cli.md`.

- **A solve now checks its own potential against what was applied, and says so when it is outside.** The maximum principle - a potential with no charge in it takes its extremes on its boundaries - is this project's cheapest exact detector of a solve that went somewhere else, and it lived only in tests. `einzel solve` printed each channel's peak potential and compared it with nothing, so the two failures on record here (486 V in a box whose electrodes held 100, reported as converged at a healthy factor; four disks reaching 1e134 V) were caught by a test and by the coarsening guard and would not have been caught by a run. Recorded as R0 in the 2026-11-14 review and still true on this checkout: neither solver, no builder and no verb read a node value against a range.

  **One pass at the end of every source-free solve, in the solver** (`MaximumPrinciple.Check`, 2-D and 3-D), because that is the one place every solve passes through with its mask in hand. The range is everything the mask applied: the fixed nodes (electrodes, edge profiles, grounded faces), the potentials on cut arms of free nodes, and the zero a Dirichlet face no node holds falls back to. Per solve, so a driven or staged geometry is checked channel by channel against that channel's own pattern, and the finding names the channel. A node outside by more than 1e-9 of the applied scale, or not finite, is **`field.outside-applied-range`**, a ValidityViolation on `SolveReport.Warnings`, giving the count, the range, the worst node and where it is. It is exact for the discretization and not only for the continuum - every stencil here writes a free node as a positively weighted mean of what its arms reach - so the tolerance allows for an unconverged iterate and nothing else. About nodes: a bicubic through the step at a conductor reads above 100 V of 100 applied by construction, and a test pins that as not a finding. **A solve with a source is exempt**, with the control that the check itself would have fired on it.

  **The tolerance was measured, and the first one was a guess a thousand times too loose.** It was written as 1e-6, "ACC-1's own budget", on the argument that a V-cycle's coarse correction is not a convex combination and an unconverged iterate may sit a hair outside. Running the corpus at tighter settings instead: all **59 solves of the 44 solved elements** in the shipped templates and examples are silent at 1e-9 **and at 1e-13**. So it is 1e-9, four orders above what was measured and three inside the budget.

  **The seams were the work, as usual.** Every builder wrote `report with { Warnings = <the mesh's> }`, which is assignment: putting the finding on the solver's report and changing nothing else would have dropped it in all five builder routes, with every solver-level test green. They add now. A driven build returned the report of its *slowest* channel and read warnings off its *first*, so a violation in any other channel had two ways to vanish; each channel's finding is now carried, named `basis channel N, in units of its own weight`, and a test disturbs one channel at a time to hold it. From there it rides the path the shared-face warning already used - `FieldAssembly.BuildReported` to `run`, `preview`, figures and the study ledger; `channels[0].Report.Warnings` to `solve` and `export` - and each is driven end to end, against the same command undisturbed. The bare `FieldAssembly.Build` refuses, since a bare field has nowhere to carry a violation. **`einzel solve` exits 4 on it** and its `--json` gains `withinAppliedRange` beside `converged`, which still reports the residual alone: they are different findings, and that verb's exit code is how a script asks whether a solve can be trusted. `run` carries it and exits as it would have.

  **A correct solver cannot be made to fail by a document**, so three things stand in for one: a field corrupted by hand and given to the check; a real solve stopped after one cycle from a starting field at 1e6 V, which reports the violation through the solver's own return with nothing touched afterwards; and, for the seams, `MaximumPrinciple.DisturbForTest`, an internal per-flow hook that moves one node after the last cycle.

  **Got wrong on the way.** The end-to-end hook first set the middle node of the mesh to a megavolt, which is on the ion's axis: `sweep` answered `CONVERGENCE_FAILED: the unperturbed model did not produce a figure of merit` and the test read that as the warning having been dropped. It disturbs a corner node by ten volts now, and asserts the flight exits as the clean one did. And the first mutation run reported the plane solver's check deleted with all 23 solver tests still green - the script had rebuilt one test project and run another against a stale copy of the assembly. Twice in this project a mutation has "passed" on a binary that did not contain it.

  **Mutation-checked nineteen ways, each rebuilt into both test projects and each failing its own tests.** The check deleted from the plane solver fails 6 of the 23 solver-and-builder tests and all 8 end-to-end ones; from the volume solver, 6 of 23. Each of the five builder merges put back to assignment or to "the first channel's" fails the builder tests for its route (2 or 3 of 23), and the two plane ones also fail the verbs that read them (`run`, `preview`, the figure and the study through the static build; `solve` and `export` through `SolveChannels`). `FieldAssembly` dropping it fails 4 and 5. Cut-arm potentials left out of the range fail the thin-conductor test in each dimension and nothing else; the source exemption removed fails the Poisson test in each; NaN written as two comparisons fails the not-a-number test; the unpinned-face zero left out fails two; a tolerance in fixed volts fails the scaling test; `solve` exiting on the residual alone, or reading no warnings off its channels, fails both `solve` tests. The end-to-end tests are cross-sections, so the volume solver's check is held by the builder tests alone.

  **And it found a real divergence on its first outing - which is not what it was first recorded as.** Asked whether a box of mirror faces, where nothing pins the potential but two small conductors, could trip the check on a solve that was fine: a hand-built 17-node mask with 2x2x2-node cubes at 1000 and 1010 V **runs away to 6.6e7 V in three cycles**, which the check names from the solver's own return. It was first written down as an open defect of "the 3-D coarse levels for a domain nothing grounds". A review found the attribution untested, and it was wrong: the mask was handed to the solver with no coarsening function and no declared smallest feature, so the rediscretized hierarchy descended unguarded and *projected* the mask, keeping even-indexed nodes - the cubes at 4-5 and 12-13 sit at 2 and 6, then 1 and 3, and the three-node level samples 0, 8 and 16 and holds neither, a mirror box with nothing fixed. The same mask on the Galerkin hierarchy converges inside its range in 21 cycles, and the same cubes declared as geometry through `GeometryBuilder3D` never coarsen at all (the representability guard; 25 cycles, silent). So it is a property of that hand-built route, pinned both ways. Deleting the volume solver's check fails 7 of the solver-and-builder tests.

  **A review pass on the branch, and what it changed.** `einzel export` refused an unconverged channel - "a picture of an unconverged field would look like a result" - and wrote a field outside its applied range with only a header warning; it now refuses that too, and writes no file. `einzel test` already refused through the bare `FieldAssembly.Build`, but under `CONVERGENCE_FAILED` with advice to go and read the residual, which had met its tolerance; the warning's code now leads the constraint and the advice is the defect's. The corpus survey read only the first channel's report and its control was a single-channel lens, so a broken merge would have hidden every later channel; it reads every report now, at 1e-11 rather than the shipped 1e-9 so the margin the tolerance claims is held, with a second control on the funnel's second channel. And three tests were added because three mutations passed: the tolerance loosened a million times (every probe was a multiple of the constant - one at a fixed part per million now), the no-free-node return left unchecked, and the NaN-poisoning `Widen` rewritten plainly. **The last one was not only untested, it was wrong**: `!(value >= lo)` took a NaN in and then let the next finite value replace it, so a NaN applied value poisoned the range only if it came last in the scan. It is sticky now.

  **A second review found two more holes, both real.** `export --composite` samples the summed field through the probe rather than through the per-channel writer, so it carried the warning in its header and wrote the `.composite.vti` with exit 0; both exports now refuse through one function, before a dry run answers. And an applied value of plus or minus infinity was taken into the range as an end of it, which made the tolerance infinite and accepted every node, infinite ones included: `Widen` now poisons the range for any applied value that is not finite, not NaN alone. Both mutation-checked: `Widen` back to NaN-only fails the two infinity cases of `AnAppliedValueThatIsNotFiniteIsAFinding` and passes the NaN one; the composite refusal removed fails `AnExportedFieldIsRefused(composite: True)` and passes the per-channel case.

  **And a loose solve the document asked for was reported as a broken one.** An element may declare its own `tolerance`, and nothing bounds it; the allowance was a part per billion of the applied scale whatever the solve was asked to reach. Measured by loosening the shipped templates: the einzel lens at 1e-1 or 1e-2 stops after one cycle at a relative residual of 3.6e-3 with three nodes 9.99 V above its 500 V (2.0e-2 of the scale, 5.5 times the residual), and at 1e-3 after two cycles at 1.5e-4 with 3384 nodes up to 3.0e-5 V below zero - `einzel solve` exited 4 on all three, a quick look read as a solver that cannot be trusted. Five other 2-D templates stayed inside at every looseness tried. The allowance is now `MaximumPrinciple.AllowanceFraction`: a hundred times the residual the solve stopped at (final over initial, so a solve that converged far below a loose request is still held tightly), never below 1e-9 and never above a tenth of the applied scale, which stays well short of the factor-of-several failures - 486 V of 100 is 3.86 of the scale outside. The corpus survey still holds every shipped solve to 1e-11, since its override replaces the whole allowance. Mutation-checked: holding the allowance at 1e-9 fails the three loosened lenses (`ALooseSolveTheDocumentAskedForIsNotAFinding`), the closed-form allowance cases and `ANodeTheResidualAccountsForIsNotAFinding`; passing zero for the residual from the plane solver fails the three lenses. The control `ALooseSolveIsStillHeldToItsResidual` - the same loose lens with a node at a kilovolt - stays a finding. Not covered by a test: the volume solver's passing of its residual, which is the same one line as the plane solver's; no shipped volume template overshoots cheaply enough to make one.

  **Not done.** `SensitivityFields` discards the report of the solve it runs, and `PlanarMirror.Build` and `BasisFieldSet` keep reports whose warnings nothing reads - library routes outside `FieldAssembly`, left for their own change. No published number moves: the check reads a solved field and changes none.

- **The space-charge packet integrator had one of the single-ion path's four time guards, and now has all of them.** The 2026-11-14 review recorded `PacketIntegrator` as having none: no RF-period step cap, no landing on sequencer switches, a resolution cap computed once from launch speed, and a step accepted at the smallest size with its error above tolerance. Re-established on the code before changing anything: **landing on switches was already there**, from the sequence-boundary work (PR #76); the other three were open, and each is now reproduced by a test that fails without its guard.

  | | without the guard | with it | reference |
  | --- | --- | --- | --- |
  | uniform 1 MHz drive, first step of ninety periods, 1,800 cycles | **34,735 m/s in 3 steps** | 4.0e-10 m/s in 90,001 | at rest, by closed form (quiver speed 3.07 m/s) |
  | ideal RF quadrupole, loose tolerance, 200 cycles | 4.8 steps a cycle, **2.8e-2** of the excursion | 20.0 a cycle, 9.6e-6 | the single-ion flights |
  | released at rest, a lens 400 mm on in a second solved element | arrives **3.7e-3 early** | 7.4e-9 and 8.9e-9 | the single-ion flights |
  | an undeclared thousand-fold field jump, smallest step 1e-10 s | flies on to its time limit, 7.97 m past | `StepSizeUnderflow` at 0.918582 us | reaches the jump at 0.918586 us, by arithmetic |

  **The drive cap is the aliasing argument, and the first row is that argument run.** The Dormand-Prince stages sit at 0, 1/5, 3/10, 4/5, 8/9 and 1 of a step, so a step of ninety periods puts every one on a whole cycle; each sees the drive at its peak, both embedded solutions integrate that constant field exactly, the error estimate is zero, and the step is accepted and grown five-fold to four hundred and fifty periods, which aliases the same way. Twenty steps a cycle, read from the single-ion path's own constant (made `internal` so the packet path is held to the number and not to a copy of it).

  **A packet released at rest had no resolution cap at all**, because the cap was the resolution length over the fastest speed *at launch* - and a pulsed extraction, a trap and a thermalized cloud are all released at rest. It is now also taken every step, per member, as the time to travel one resolution length from the speed and acceleration that member has now: `2L / (v + sqrt(v^2 + 2aL))`, which is `L/v` where nothing accelerates and `sqrt(2L/a)` from rest. One length, not the single-ion path's four, because the packet looks for an electrode only where a step ends. The launch cap is kept beside it; it is the tighter of the two only for a packet that has slowed down.

  **Got wrong on the way: the first version of the at-rest test passed on the unfixed code.** One solved box holding the release plate, a 100 mm grounded drift and the lens: the packet agreed with the single-ion flight to 1.8e-9 with no cap, because a solved "field-free" drift is not field-free - the residual field is small and nonzero everywhere, so the error estimate keeps working. What steps over an element is a region where the field is **exactly** zero, which is what lies between two solved elements, each returning nothing outside its own box - an ordinary composed beamline. Rebuilt that way it failed on the first run. The same first version put a second member 0.2 mm off axis through a lens at 60 V on a 70 eV beam, which over-focused it onto a plate; both members are on the axis now.

  **What is not carried over, and what moves.** The turning-point cap is not added: the single-ion path switches it off for driven and collisional flights, and the standing finding is that it does not help - so a static gas-free packet in a mirror still does not take the single-ion path's steps. Every driven packet run, and every packet run through a gridded field, takes a different step sequence and so moves within its tolerance: the per-step cap is below the launch cap as soon as a member accelerates at all, slowing or not. A packet in a static analytic field takes the same steps, both new caps being infinite there, but now ends as `StepSizeUnderflow` where it used to accept a step at the smallest size - at a declared discontinuity only with a raised smallest step or a tolerance near 1e-14, where the single-ion path underflows too. And at the *default* smallest step an undeclared jump is still flown straight through by both paths; the guard is not a detector of one.

  **A review found the new outcome reached one of the packet's two consumers.** The sequenced path refused an unfinished packet; `FiguresOfMerit.FlyCloud`, which is `einzel run`, `einzel test` and every study figure, counted each underflowed member as a loss named "step size underflow" and computed the transmission, the peak and the emittance from whoever was left, exit 0 - the run's completion being read off the single-ion nominal flight. Evidence about a computation's own quality, dropped at a seam again. A cloud the integrator gave up on now carries `ensemble.integration-incomplete`, a validity violation, on its numbers and into a study's ledger, and clears the run's `completed`; the independent-ion loop beside it had the same silence and gets the same. Driven through the CLI on a millimeter-deep mirror at a tolerance of 1e-14. **What is not shown**: no configuration was found in which the packet underflows and the nominal flight finishes, so clearing `completed` on the cloud alone has no test that fails without it. Two more of the reviewers' gaps closed with tests: the exemption for a step cut to the ceiling closer than the smallest (a ceiling half the smallest step away across a jump ends at the ceiling, one exactly the smallest step away underflows - as on the single-ion path both ways), and the per-step cap's acceleration term, which nothing pinned because a default first step grows to a length only once the packet is already moving; a caller-named first step as long as the flight, in a uniform field that declares a resolution, takes 97 steps over 96.5 lengths with the term and 1 without. **Not re-measured**: the linear-ion-trap space-charge figures - the cooled-slice shifts, the 400-macroparticle scan, the thirteen-run volume study - which are hours to days each and were read against their own realization spread. No shipped template or example declares `direct` or `pic`, so the release gate does not move. Mutation-checked: removing the drive cap fails the two drive tests, removing the per-step resolution cap fails both at-rest tests, zeroing its acceleration term fails the uniform one, eight lengths a step instead of one fails both, restoring acceptance at the smallest step fails the underflow test, removing the ceiling exemption fails its half-step case and widening it to every step on the ceiling fails its whole-step case; the switch test fails with the switch cut removed, which is PR #76's line rather than this change's. Dropping the flight's warnings in `RunCommand`, or not collecting underflowed packet members in `FlyCloud`, fails the CLI test.

  **A second review found four more, all real.** *The travel cap is a prediction, and it had nothing to predict from* in a field ramping up from zero: a member at rest there has neither speed nor acceleration at the step's start, so the cap is infinite, and a field linear in time gives a cubic position that Dormand-Prince integrates exactly - a 0 to 1000 V/m ramp over 10 us with the first step named as the whole flight crossed 32 resolution lengths in **one** step. The step is now measured after it is taken and refused when it carried a member more than two lengths, shrunk to one: 34 steps, landing on `q E0 T^2 / 6m` to 1e-9. Two lengths rather than one so that a cap-limited step whose acceleration grew over the step is not refused for a few percent. *The caps could ask for less than the smallest step and be obeyed*: the controller's own shrink is floored at the smallest step and the caps were not, so a 1 MHz drive with a smallest step of 1e-7 s was stepped at 5e-8 s with an ordinary outcome where the single-ion path underflows; it now underflows before the step, decided from the field's limit and not the error norm (a step cut to a switch or the ceiling is still exempt). *The warning missed two numbers*: the confined fraction beside the transmission carried nothing, and `FiguresOfMerit.Measure` handed the warning only to a callback that `einzel results` does not pass, so its envelopes were clean; both carry it now, `Measure` putting every warning its measurement earned on the envelope. *And the solver-behavior version (`SolverBehaviorVersion`) goes to 4*, since a packet's numbers moved and `einzel verify` treats an unchanged version as "the numbers stand". Mutation-checked: removing the after-step travel check fails the ramp test, removing the floor fails the drive test, and the two CLI tests fail with `Confined` uncarried and with `Measure` returning the bare envelope.

- **A face on a plane of mesh nodes is one mesh, not one of two by the last bit - and what a
  tolerance cannot fix is now said.** GitHub issue 59 counted it: 16 of 44 shipped solved
  elements have a free conductor face on an interior node plane, and on an einzel lens with a
  SIMION reference the two outcomes moved the focal length 0.04 to 0.18 percent. Two
  comparisons decided it independently - the raster's `Ceiling` of a quotient and the entry
  test's exact slab comparison on an arm's constant coordinate - and they could disagree. Both
  now take one slack, a billionth of a cell (`GeometryBuilder.FaceSlack`), in every primitive
  with a planar face, 2-D and 3-D; the raster's node range is settled by the same comparison
  on the same node coordinates the entry test sees, the quotient only proposing it.

  **Which side, by measurement, not by taste.** A 100 V plate's node beside its corner reads
  89.1522 / 89.1425 / 89.1415 V with the face 1e-2 / 1e-3 / 1e-4 cells inside the row and
  89.1414 on it; 78.4745 V at 1e-6, 1e-4 and 1e-3 cells outside; 86.14 and 86.54 V on a mesh
  sixteen times finer, which straddles its own, sixteen-times-smaller step there. The on-row
  mesh is the continuous extension of the conductor's side, which is also the nearer to both
  fine values (within 3.1 V, against at least 7.6). **The other side is a step, and no
  tolerance removes it**: with the row a hair outside, the arm from beyond the corner crosses
  no metal and the mesh sees the corner up to a cell out - the ordinary error of a corner
  between grid lines, which axis-aligned cut links cannot see. Within the cut links'
  thousandth-of-a-cell floor that side is indistinguishable from the row in the document and
  a step away in the field, so it now carries `mesh.face-beside-node-plane` (qualified, not
  suppressible); `tims-front-end` and `tims-tandem` carry it as shipped. The Paul trap bore
  test that was written to fail on this day now asserts both halves: on the row the limit from
  the metal (3.81e-6 V for a millionth of bore against 3.82e-6 from the slope), a millionth
  wider 0.2154 V away and warned of.

  **The slack reached further than the issue.** It settles the two-conductor and
  grounded-face coins too: a node on a face two conductors share now goes to the one declared
  last whichever way the face rounds, an arm in its plane to the one declared first, and a
  node on a grounded face to the conductor. Four `SharedFaceNodeTests` and four
  `GroundedFaceNodeTests` asserted the coin and were rewritten to assert the rule and the step
  a millionth of a cell away; `mesh.node-on-shared-face` now says "a rule rather than the
  geometry" where it said "a coin toss". **The first version of this change left those eight
  failing** - the survey and the new tests were green and nobody had run the class next door.

  **What moved.** Ten masks changed and every other shipped element's mask is bit-identical,
  asserted for all of them. `rectilinear-trap-extraction`: 1020 to 1017 of 2000 ions arrive
  (measured on both builds), the mesh mirror-symmetric again. `pnnl-ion-funnel` at 15 Vpp:
  0.58275 to 0.58312, and its published threshold curve re-measured at all five amplitudes is
  unchanged to every printed digit (0.165 / 0.583 / 0.911 / 0.973 / 0.990). `astral-3d`: 1.7e-8 in flight
  time. `paul-trap` and the linear ion traps: nothing reported moved. The corpus gate passes.
  Mutation-checked three ways: the slack set to zero fails 16 of 47 tests in the four classes,
  the rectangle's slab comparison alone made exact fails 3, the raster's node range alone
  taken from the quotient fails 5.


  **A review of it found the detector asking a different question from the mask.** The cut
  links took the slack and `NodesOnSharedFaces` still asked the exact one, so two stripes whose
  shared face straddles a row by an ulp each way had both in-plane arms cut by the mask -
  against the stripe declared first, a rule - and no arm counted by the detector, no node either,
  and no warning: 18 arms in a volume and 2 in a plane, reported as 0. The detector and its
  shadow test now ask with the mask's own slack; reverting that fails exactly the two new
  straddling tests. Three more gaps the same review measured: a cylinder's side had a slack
  line no test reached (now a case in the rounding test; restoring the exact radius fails it,
  and the case needs a looser fraction tolerance because an arm tangent to the side moves as
  the square root of the radius's rounding - 7e-8 of a cell for a trillionth - which is a
  continuous root, not a coin); a polygon edge collinear with a row to within the slack must
  be passed over, or its near-parallel crossing lands anywhere along the arm - built here at
  0.2 of a cell against a corner at 0.3, and pinned; and the warning told the reader to move
  a face "a few hundredths of a cell", which on the open side silences it and keeps the 10.7 V
  step. It now says onto the plane or past it, and that nothing warns further out.
  **Two claims were wrong as written**: the fine-mesh reference was called continuous across
  the row when its face sits on its own row and the two values read straddle a 0.40 V step of
  its own, and an arm in a shared face's plane was said to go to the conductor declared first
  however the face rounds - true when the two entries tie exactly, and still the nearer of them
  when two corners written as different expressions agree only to a rounding. Left out of this
  change, and said: the FLD-1 sensitivity solve discards its solve report, so no mesh warning
  reaches a sensitivity field; and the diffusive absorber raster on the density grid still
  classifies nodes with the exact comparison.

  **A second review found three ways the slack moved an entry it was not written for, and the
  solver-behavior version left at 3.** All three were run as the reviewer described before
  changing anything, and each new test was run with its fix reverted and fails
  (`FaceSlackEntryTests`, six). A prism's or revolved outline's interval between crossings was
  decided at its midpoint, so a segment grazing a side - starting 1.5e-12 m off it, outside a
  1e-12 m slack, and crossing it at 0.6 of its length - was "in" the side from where it began,
  entry zero, and a free node's real cut was discarded; an interval whose midpoint is outside
  but within the slack now counts only if both its ends are within the slack too, and the
  crossing is found at 0.6 with or without the slack. A polygon edge's widened span accepted
  where the edge's *line* crosses the arm, which for an edge at a small angle is up to a cell
  from the vertex the widening was for: a vertex 1e-13 m off the arm at 0.3 mm gave an entry
  at 0.2 mm, before the corner, and a vertex half a thousandth of a cell off and 1.2 cells
  along gave a cut at 0.7 on an arm that never reaches the conductor. A crossing in the
  widening is now reported at the vertex's own place along the segment, in the plane polygon
  and the prism alike: 0.3 exactly, and no entry. And `mesh.face-beside-node-plane` searched
  only beside a link floored at the minimum fraction, which a strip a third of a cell wide a
  millionth of a cell beside a column does not have - no node near it, nothing floored, and the
  column arm passing it unmet, cut 0.3 and 0.4 from its two ends once the strip is on the column.
  The search now asks every uncut arm near each conductor, culled by its box and the signed
  distance of the arm's start, and reports the clearance where the arm passes rather than at
  the node it ends on; a strip and a box thinner than a cell are each found with two arms and a
  clearance of 1e-6 of a cell. The survey of every shipped element is unchanged by all three,
  masks and warnings alike. `EngineBuild.SolverBehaviorVersion` goes from 3 to 4, so `einzel
  verify` reports results made with the old masks as stale.

- **The interval on a solved model carried one of two error sources and read as both.** The
  tolerance ladder refines the integrator through one solved field, so its residual is the
  integrator's distance from its own limit in that field and says nothing about the field.
  Reproduced before anything was changed: the shipped einzel lens printed **+/- 1.49e-8 us**
  on 8.394351, and the tutorial's focus model at 600 V printed +/- 1.05e-8 us on a flight time
  that goes 5.341109 to 5.342176 when the mesh is doubled - **1.07e-3 us, 100,000 times the
  interval**, with nothing on the run saying the mesh was not in it.

  `MeshUncertainty` puts it in. Where any element is solved, the model is solved again at
  twice the cell size (`CompiledModel with` a doubled `CellSize` on every solved element),
  the nominal ion is flown through that once at the ladder's finest settings
  (`FlightTimeStudy.Refined`, so the rung is not restated), and the movement is added to the
  half-width - summed, not in quadrature, since both are deterministic distances from a limit.
  `Evidence.Convergence` carries `MeshResidualSi`, `Dominant` and `MeshMeasure` (the words
  "a two-level estimate ... not a bound", so the label is in the result document and on the
  report page and not only in the terminal), the JSON carries them, and the terminal prints `interval = integrator 1.49E-08 + mesh 3.02E-05 us; the mesh dominates`
  with a line saying it is a two-level estimate and not a bound.

  | | integrator | mesh, two-level | what a real refinement moves it |
  | --- | --- | --- | --- |
  | `einzel-lens`, 24 cells per bore radius | 1.49e-8 us | 3.02e-5 us | 2.45e-5 us (to 48) |
  | focus model, 600 V, 24 | 1.05e-8 us | 7.12e-3 us | 1.07e-3 us (to 48) |
  | `parallel-plate-gap-3d` | 1.5e-11 us | 3.5e-2 us | 6.9e-7 us from its closed form |
  | `segmented-quadrupole` | 6.8e-9 us | 3.8e-2 us on 54.01 | not refined |
  | `c-trap` | 3.3e-6 us | 1.19 us on 53.46 | not refined |

  **Twice the cell really is a different mesh on every axis**, checked on the grids rather
  than assumed: each axis rounds its interval count up to a power of two, so a doubled cell
  halves the count exactly, until an axis reaches the two-interval minimum and stays. That
  case is asked of `GeometryBuilder.BuildGrid` for both levels and declined. **An analytic
  model is bit-identical**: no estimate is made and `Combine` hands back the same object.
  `einzel estimate` bills the companion at the declared solve's rate and the companion's own
  node count plus one flight (`meshCompanionSeconds`), and a study subtracts it, because a
  figure of merit flies the declared mesh alone and multiplying a solve no study makes by the
  evaluation count is the over-billing the cost gate has already been caught at once.

  **Where the difference would not measure the mesh it is not printed**, and the flight time
  carries the Qualified `mesh.not-in-interval` naming the cell size instead: a flight in gas
  (one collisional history; a second mesh draws another), a flight that did not end at the
  detector on either mesh, an axis that cannot coarsen, a companion solve that failed, and
  every `preview`. Six of the corpus's eighteen solved examples take that route - the traps and the
  deliberate losses - and pay for no second solve.

  **It is an estimate, and measuring it against real refinements is what says how much of
  one.** At a nominal second order the two-level difference is Roache's grid convergence
  index with its two-grid safety factor of three. The lens's ladder is not second order and
  not monotone - 5.347538, 5.348228, 5.341109, 5.342176, 5.341064 us at 6, 12, 24, 48 and 96
  cells per bore radius on the focus model - so of eight rungs checked against the next
  refinement (the shipped lens and the focus model, at 6, 12, 24 and 48 cells) the estimate
  covers five, is 4 percent short once, 1.7x short once and **ten times short at 12 cells**
  on the focus model. That scatter is where the mesh sits rather than how fine it is
  (issue #59's node-plane step), which two levels cannot see and the label says. In the other
  direction it overstates 5e4-fold on the parallel plates, because the companion's 1 mm plates
  are thinner than its cell: the estimate reports the coarser level's failure to resolve them.

  **Two things got wrong on the way.** The first draft's remarks said the estimate covers the
  lens "at 12, 24 and 96" - 96 was never measured, since covering it needs a 192 rung; the
  sentence was written from the shape the numbers were expected to have. And the first survey
  script took the first key of `einzel examples --json`, which is `kind`, and reported a
  missing model named `kind`. **A cloud's figures say it too**: a transmission or a resolving
  power printed under a flight time whose interval now carries the mesh would be read the same
  way, and every ion of the cloud flies the declared mesh alone, so those carry
  `mesh.not-in-interval` as well - a note, with no estimate behind it. **And the envelope
  stopped claiming certainty for it**: the ladder's interval is quoted at a confidence level
  of 1, and the widened one inherited that beside evidence saying "not a bound", which the
  report page would have printed as "(100 %)". An interval carrying the mesh estimate is
  quoted at 0.68, the level this surface uses for a standard error - a convention for an
  estimate of an error's size, which five of eight does not contradict and cannot establish.
  **Not done**: a mesh
  estimate for the cloud's figures; every figure of merit in a study or `einzel test`, and the
  sequenced and diffusive paths, still fly one mesh and say nothing; the solver-behavior
  version is not advanced, since no value moved, so `verify` does not flag stored results
  whose intervals are the narrow ones. SPEC.md Amendment 58; `docs/cli.md`, "What the interval
  on a flight time is made of".

- **The mesh in the interval, reviewed: the volume check passed because the interval was
  useless, and four places were billed or silent.** A review of the two-level mesh estimate
  above found nothing wrong with the lens and five things wrong around it.

  **The volume test held a closed form inside an interval three hundred thousand times too
  wide.** The parallel-plate example's 1 mm plates hold no node of a 2 mm companion, so the
  companion solved a different instrument and its 0.035 us difference measured the plates'
  loss rather than the mesh's error, which a real refinement to 0.5 mm puts at 1.1e-7 us. The
  closed form, 6.9e-7 us away, fell inside because nearly everything did. Such a companion is
  now declined (`MeshUncertainty.UnresolvedFeature`). It uses the volume solver's own
  coarsening rule: when an electrode's smallest half-extent is smaller than the companion's
  largest node spacing, the flight time carries `mesh.not-in-interval` naming that electrode.
  The test now uses 4 mm plates checked against a real refinement: estimate 4.90e-5 us, actual
  movement 1.17e-5 us, a ratio of 4.18, which is about what second order predicts. **The flight
  had to stay 2 mm from the plates.** At 1 mm the companion's stencil reaches the plate and
  the estimate overstates 4,600-fold. A two-level estimate is only as good as the companion's
  view of the geometry near the beam. Of the shipped templates and examples, twelve that were
  estimated before are now declined: the funnels' rings, the Kingdon wire, the Paul trap's
  entrance stop, the linear traps' detector plates and end lenses, and the Astral foil. This
  was surveyed on their grids, not by running them.

  **Two of the four "covered elsewhere" claims were not true.** The shell's results view
  measures figures through `FiguresOfMerit.Measure`, which carried no note, so its
  transmission sat bare beside a flight time whose interval did include the mesh. The note
  is now attached there, which also covers every other caller of `Measure`. Studies, scans,
  optimizations and boundary searches said nothing at all. Every evaluation now carries
  `mesh.not-in-interval`, and the ledger counts it "on N of N evaluations". The test's first
  draft asserted 2 of 2 on a two-point scan and got 3 of 3, because a scan also evaluates the
  nominal.

  **The estimate billed the companion flight at the declared tolerance and left it out of
  memory.** The companion flies at the ladder's finest rung, 100 times tighter, and the step
  controller's exponent is -1/5, so it costs 100^(1/5) = 2.51 pilots, not one. It is also
  built while the declared field is still alive, so its peak sits on top of that field's
  retained bytes. Both are now billed. The memory term never sets the peak on any shipped
  single-element model (lens: 2.18 MiB on top against 8.59 MiB declared), so the test checks
  the arithmetic, and a mutation that drops the term survives it. That is stated rather than
  hidden. The study subtraction and the volume rate, both from the previous commit, were
  untested and now have tests.

  **The second solve is announced before it starts**, as Amendment 44 asks of anything that
  takes minutes on a volume. The release note had attributed the tutorial focus model's
  1.07e-3 us to the shipped lens, whose doubling moves it 2.45e-5 us. That is corrected.

  Mutation-checked fifteen ways, one each:
  - dropping the mesh term
  - the feature screen
  - the violation, outcome and catch guards
  - the `Measure` note
  - the study note
  - the study subtraction
  - the volume rate
  - the flight factor
  - the z-axis clause
  - the terminal breakdown
  - the report wording
  - the announcement

  Each fails its own test, with one exception: the memory term survives, as said above. SPEC.md
  Amendment 58; `docs/cli.md`.

  **A second review found the companion trusted further than it had been checked.** Two
  things about the companion flight itself went unread. Its solve's warnings were read only
  for a validity violation, so a mesh finding on the companion's own grid - a shared or
  grounded face on its node planes, which is Qualified - qualified the difference taken
  against it and reached nobody. Declining on it was considered and rejected: the shipped lens
  carries a grounded-face finding measured to move nothing, and declining would take the
  estimate from the model it was built for. Every non-advisory `mesh.` finding of the companion's
  build now travels with the estimate onto the flight time, its message labeled as the
  companion's. And the companion's arrival was taken as a sound flight, but the integrator
  reports reaching the detector whatever its energy drift; the ladder checks ACC-4 for every
  rung and the companion is now held to the same budget (`FlightTimeStudy.EnergyDriftBudget`,
  made public so there is one number), declining with `mesh.not-in-interval` past it. Checked
  on a field whose potential ignores the work it does - 1 V/m over half a millimeter, a drift
  of 2e-4 on an m/z 500 ion at 1000 m/s - against the same field conservative as the control.

  Three more were places the previous round reached and stopped one short. A trap's
  `confined` was the one cloud figure serialized without the run's warnings, so a solved
  trap's confinement said nothing about the mesh; it carries them as the transmission does. A
  study started its memory range from the run's peak, which may be the companion's - a peak no
  evaluation reaches and that taking maxima over the range cannot remove. It now starts from
  the declared timeline. The companion sets the peak only with many elements, since it is
  built on top of everything the declared ones retain: 48 copies of the lens solve is the
  smallest such model, computed from the lens's own memory statement, and the test is built
  from that arithmetic. And a study's estimate still reported the run's `meshCompanionSeconds`
  beside a total that left it out; it reports zero. Each of the five was mutation-checked and
  fails its own test.

  **Two tests failed on the Linux runner and neither was the engine.** The lens refinement
  test's guard asked that doubling the mesh move the flight time more than a thousand times the
  integrator's residual. It moved 2.45e-5 us on both platforms, the mesh's share was 3.019e-5
  us on Linux against 3.017e-5 on Windows, so the estimate is made on both and the claim held;
  what differed is the residual under it, 3.592e-8 us against 1.485e-8 - the disagreement of
  the tolerance ladder's rungs, a noise floor set by the last bits of the step sequence, which
  follow the platform's libm. 682 times is under a thousand. The guard is now a hundred, which
  still leaves the move two orders outside an interval of the integrator alone, and dropping the
  mesh share from the half-width still fails both cases. `ExportMemoryTests` read 3.11 MiB at the
  large element's file and **-5.00 MiB** at the small one's - a negative live set where a solve
  was alive, so something present at its baseline was released during the export, and the
  large reading fell under the 4 MiB the test demanded of it alone. Reproduced here, at 6.6
  and -1.5 MiB, but only after this PR's whole new test class ran earlier in the process; no
  subset of it does it, and across seven orderings each reading moved by up to 3 MiB while
  their difference was 8.11 MiB every time. The test now asserts the difference, more than 4
  MiB let go between the two files; holding every element's solve to the end of the export
  makes it -0.15 MiB and fails. No export code changed in this PR; what is released is not
  established.

- **Pictures fly through the gas, and the construction that kept being forgotten is in one
  place.** The viewport, `einzel render still`, `einzel export` and the window drew a gas
  model's bundle with no collision sampler: vacuum rays beside a run that collided. Found by the
  einzel-lens gallery, whose pressure panels came out identical to its vacuum panel under
  transmissions that had fallen from 56 to 14 percent. The third consumer with this defect,
  after the figures of merit and the section and animation renderers - and **enumerating the
  consumers found a fourth and a fifth**: the secular-frequency figure took the sampler back
  from its setup and never passed it on, and `einzel preview` flew every model in vacuum.

  The integrator's `collisions` parameter defaults to none, so the shortest call to it is a
  vacuum flight whatever the model says, and each earlier fix wrote `new CollisionSampler(...)`
  once more at the site it was found. Now `DeclaredCollisions.ForMember` in `Einzel.Transport`
  makes every stream (by member, and by sequence leg), `DeclaredFlight` in `Einzel.Commands`
  resolves the gas from the model's own directory and flies a member, and **nothing outside
  `Einzel.Transport` constructs a sampler**. It sits in the transport assembly because
  `Einzel.Render` cannot reach the commands. The stream is main's mixed one (seed, member
  and leg handed to the sampler separately, from #77), moved and not changed.

  | | |
  | --- | --- |
  | Drawn ion against `FlyCloud`'s ion of the same index, six ions in 0.01 mbar | end positions **bit-equal** |
  | The same six in vacuum | 5 eV at every drawn point, ending `v t` = 2778.28 mm downstream |
  | In gas | 140 to 257 mm, 0.01 to 0.16 eV, about 300 recorded points each |
  | Stills and sections of five vacuum examples, `main` against this build | **identical pixels and SVGs** |
  | Preview, detector a meter off | vacuum arrives at `L / v` = 719.870 us; gas does not arrive |

  `DeclaredFlightConsumerTests` reads the sources, so the next consumer is caught the day it is
  written: the eleven files that start a flight are listed, every integrator call must pass a
  collision argument, and no sampler may be constructed outside the transport. Re-run on the
  commit and failing tests: `main`'s `ViewportCommand.cs` restored; an empty stream in
  `DeclaredFlight.Record`; `main`'s `RegimeCommand.cs` restored. Three more were reported by the
  session that wrote the first draft (the resample on another member's stream, the preview's and
  the secular figure's arguments removed, every member on one stream) and were not re-run; the
  review below found two of that kind passing - `collisions: null` written into the secular
  figure or the estimate failed nothing.

  **A collisional path needs a bigger recorder, and the first version dropped the end of it.**
  Every collision forces a recorded point, and the viewport sized its recorder at four points
  per sample asked for - enough for a smooth path, and full part way along one with hundreds of
  collisions, so the path would stop short of where the ion went. The recorder is now sized
  from the scout flight's own collision count and the path thinned evenly to the old ceiling,
  first and last points kept, with `render.path-thinned` saying so. In vacuum the count is zero
  and the ceiling is exactly what it was. The section renderer, the animation renderer and the
  regime inspector each had their own copy of that scout-then-record pair with the same
  undersized ceiling; all four now share `RecordedFlight`. The regime inspector's path through
  `gas-flow-carry` had ended **243 mm into a 1000 mm tube** and reported the regime along that
  quarter as the flight; it now ends on the detector plane at 1000 mm
  (`RegimeInspectorTests.TheProfileReachesTheDetectorHoweverManyCollisionsTheFlightHas`).

  **What got wrong on the way.** My sixth mutation - every member on one stream - passed all
  twelve tests, because the picture and the run both ask the same function and so agree
  whatever it does; the test that kills it asks that six ions differing only across the beam
  end at six different x. And the preview test first counted accepted steps, which is zero for
  a field-free flight in gas and in vacuum alike: the analytic drift between collisions is not
  a step.

  **The re-rendered gallery panels say something the old ones could not**
  (`docs/gallery-einzel-lens.md`). The lens is a speck in each: ions scattered out of it wander
  hundreds of millimeters in the gas for the rest of the 1 ms limit, and a still frames the
  whole flight. That is where the gallery's "10 to 12 rays still in flight at the time limit,
  cause not established" went - at 2e-3 Torr the twelve end 163 to 385 mm from the source,
  eleven of them behind it (re-run on the reviewed build; the figure itself is from the first
  commit and was not re-rendered). By which opening they left is not established. A still has no way to frame
  the instrument alone, so the old pressure figures stay, labeled as drawn before the fix.

  **A review of the change found the picture and the run still apart, and the flight's evidence
  dropped.** Five things, each now fixed and tested.

  - **An ion whose time ran out was drawn short of where it ended.** The integrator forces a
    sample where an ion stops and not where its time runs out after an ordinary step, so in a
    field the integrator steps through - a funnel, a trap, a guide - the drawn path stopped at
    its last regular sample. The tests had used field-free thermalization only, where the
    analytic drift forces a point at every collision and at the end. In a 10 V/m field in the
    same gas: drawn **605.31 mm** against the run's **605.85**. A collisional record now ends on
    the flight's final state; vacuum records are untouched, and four ions timed out in the same
    field in vacuum already end on their flown positions to the bit.
  - **The pictures flew the run's flight and dropped what the run says about it.** REG-2's
    verdict reached `render section` and `render animation` only, through a private function in
    `RenderCommand`; the viewport, the still and the preview had none, and no picture path
    could see the sampler's own flags because `RecordedFlight` kept the collision count and
    discarded the sampler. `DeclaredFlight.RegimeWarnings` is the one function now, and
    `RecordedFlight.CollisionWarnings` carries `collisions.rate-underestimated`,
    `gas.flow-extrapolated` and `gas.pressure-extrapolated`, worded by the function the run
    uses. The viewport says on how many paths each held. GRD-2 broken at a new seam by the fix
    for an old one - the eighth time evidence about a computation's quality was dropped where it
    crossed.
  - **The shared stream was shared and the gas was not.** Thirteen sites resolved the gas
    inline, with two policies for a model that does not know its directory: `GasFor` refused an
    imported field it could not place, while the regime inspector and the viewport's density
    paths resolved it against the working directory. So `DeclaredFlight.Record` flew the regime
    profile through a gas `DeclaredFlight` had not built. Every site calls `GasFor` now, and the
    source scan fails on `GasFlowImport.Resolve` anywhere else.
  - **The scan passed `collisions: null`**, and a target-typed `CollisionSampler s = new(...)`.
    Both refused now; the section and animation flights, which had no behavioral test at all
    (both returning a null stream passed every test), are held to the run's ion directly.
  - **Two caveats nothing said.** A viewport of a space-charge model flies its members alone
    while the run flies them together, so its drawn ends are not the run's
    (`render.no-space-charge`, Qualified); and a regime profile thinned to its points is measured
    at the kept ones only (`regime.path-thinned`).

  Mutation-checked on this commit, each failing the test named and the rest passing: no end
  appended (the section/animation and drawn-end tests in a field, and
  `ARecordInAFieldHoldsTheWholeFlightAndItsEnd`); the capacity doubling disabled (that last
  test alone); the viewport's collision warnings dropped, its regime warnings dropped, the
  preview's flight warnings dropped, the space-charge note removed, the regime profile's
  thinning unsaid, its collision warnings dropped; the section's and the animation's streams
  each made null (`ASectionAndAnAnimationDrawTheRunsIon`); the regime inspector resolving its
  gas inline again (`TheGasIsResolvedInOnePlace`).

  Not done: "sequenced routing" in the shared construction (`DeclaredFlight` flies one member of
  a plain trajectory flight; a model with any diffusive phase is drawn as a density); one ion in
  the section, the animation and the regime profile; a still framing the instrument alone. The
  scout re-fly in `RecordedFlight`, past 200,000 scouted points, is defensive and untested.

  **A second review of the same branch found the evidence dropped at four more seams.** The
  section and the animation returned only the drawn samples, so `gas.pressure-extrapolated` and
  its siblings reached the viewport and the preview and never a figure or a frame; both now
  return the stream's warnings beside the path, and an animation hands them to every frame
  through `FramePlan.TrajectoryWarnings`. The secular-frequency figure - and with it the
  oscillation and focusing figures and `FlyCloud`, found by reading the file rather than the
  comment - made a sampler inline and let it go after the flight; they fly through one
  `FlyReported` that forwards what the stream said, and the source scan counts it as a flight.
  `RecordedFlight`'s scout was retried once with room for the collisions, which leaves it
  truncated whenever the regular samples alone outnumber the default 200,000 - a 7 MHz drive
  over 2 ms offers 339,931 - and the fine cadence was then chosen from a prefix; it is flown
  again, doubling, until whole. And a gas flight with no accepted collision was treated as
  vacuum: its end was not completed and its recorders were not grown, because the gate asked the
  collision count rather than whether there was a stream. Each fix was mutation-checked against
  its own test: the section's and the animation's warnings dropped, `FlyReported` not
  forwarding, the secular figure back on the bare integrator, `FlyCloud` not forwarding (each
  fails `ADrawingAndAFigureOfAFlightOutsideTheImportedFieldSaySo`), the single retry
  (`AScoutIsFlownAgainUntilItIsWhole`) and the count gate (`AZeroCollisionGasRecordEndsWhereTheFlightEnded`).

- **The detector had no edge, so an ion that left the instrument sideways was counted as transmitted.**
  A detector was a point and a normal, the integrator stops an ion where it crosses that plane, and
  every loop that counts arrivals compared the outcome with `StopConditionMet` and asked nothing
  else. An ion scattered out through a gap between two tubes leaves the solve domain, flies on in a
  straight line and crosses the plane wherever that line takes it. On the kept einzel-lens gallery
  model at 1e-3 Torr the run said 22 of 100 arrived, and two of the 22 crossed at **297 and 411 mm**
  from the axis of a lens with a 3 mm bore. The gallery had cut them by hand.

  **Two changes, and the second is the one that matters for a model nobody edits.** `detector.radius`
  (schema **0.16**, an expression like any placement) makes the detector a disk about its plane
  point. A crossing outside it still ends the flight - the ion is past the detector - and is the
  named loss `missed the detector` (ACC-5), `MissedDetector` in the per-ion ledger and on a
  single-ion run, on every path that counts: the cloud loop, the pushed packet, the single-ion
  figures, a sequenced trajectory leg and the mode comparison. One question in one place
  (`CompiledModel.IsOnDetector`, counted by `DetectorTally`), where it had been five comparisons.
  **With no radius every count is what it was** - the same crossings to the bit, asserted - and a
  run that counted an arrival outside the *shadow* of every solved domain now carries
  `detector.arrivals-beyond-instrument`, Qualified and not suppressible, with how many and how far.
  The same lens model now says "2 of 22 counted arrival(s) ... up to 411.1 mm", and with a 3 mm
  radius reports 20 arrived and 2 missed, which is the gallery table's own 20.

  **The shadow, chosen over a multiple of the instrument's size.** It is the bounding box of every
  solved domain - a mirrored half included, a cylindrical half-plane revolved, a cross-section
  unbounded along z - grown to hold the source and the detector point, and projected onto the plane
  along its normal. A multiple needs a number, and any number is wrong for some instrument: a
  detector well off the axis of a long analyzer, or a wide one behind a narrow lens. The shadow
  needs none. It is a box, so it errs toward silence - an ion that leaves through a gap and lands
  back inside the box's shadow is not noticed - and a model with no solved domain declares no walls
  and is never warned about.

  | check, in exactly zero field | expected | measured |
  | --- | --- | --- |
  | parallel Gaussian beam, sigma 1 mm, through a 1.5 mm disk, 4,000 ions | `1 - exp(-R^2/2 sigma^2)` = 0.6753 | within 4 standard errors |
  | thermal point source, 300 K, 1 kV, 1 m, through a 4 mm disk | Rayleigh at `sqrt(kT/m) L / v` = 3.595 mm | within 4 standard errors |
  | the same beam with and without a radius | the same crossings | equal to the bit, every ion |
  | arrivals outside a 10 mm strip's shadow, 515 mm downstream | `erfc(h / sigma root 2)` | within 4 standard errors, and the warning's count equals the ledger's |

  **Survey of what ships**, counted once on the final build through `einzel run --json`: every example whose model or sequence flies trajectories - 36 of the 42 - and the 16 templates other than `astral-3d`, `compact-astral-3d`, `linear-ion-trap-3d`, `pnnl-ion-funnel` and the three TIMS templates. Every one exit 0, none warned. The three 3-D templates were run once on an earlier build of this branch, also without the warning; the other four and the six wholly diffusive examples (a density has no crossings, and none declares a radius) were not, for their run time. An earlier draft of this paragraph and of SPEC gave two different counts for the same survey; this is the one recount.

  **What was got wrong on the way.** The warning first said the ions "left the solved geometry
  through its side". Writing the closed-form test showed that is not what the criterion detects:
  in that test almost every flagged ion left through the domain's open end and simply spread wider
  than the domain before reaching a detector half a meter on. Both are the same finding about the
  count - it holds only for a detector larger than the instrument in front of it - so the message
  now says either, and it is Qualified and not a validity violation. And **the diffusive mode first
  refused a radius** smaller than its collecting face, on the argument that refusing beats one
  mode honoring the extent and the other dropping it. True, and a third option existed: the
  solver already names every face a cell loses ions across, so a window on the collecting face
  changes a name and no coefficient. A cell whose node lies outside the radius gives its ions
  to `missed the detector`; the density is the same to the bit (asserted, every node), a
  uniform density splits in the ratio of the cells inside (9 of 33, by counting), and a point
  release lands in the window with the first-passage probability. Exact on a cylindrical grid,
  where the face coordinate is the radius; a strip on a cross-section, which the run says with
  `detector.radius-as-strip`. And the tests passed on their first run, which says nothing; what
  says something is that five mutations (the radius ignored, the shadow never consulted, the
  warning dropped between the flight and the run's result, the window never attached to the
  grid's edges, the window ignored by the solver) fail seven, two, one, one and three of them.
  Four more paths were wired with no test of their own until a second pass gave each one: a
  sequenced trajectory leg, the trajectory side of `einzel compare`, a radius written as an
  expression over a parameter, and the refusal of a radius about an off-axis point on a
  cylindrical density. Reverting the one line each depends on fails that test and no other.
  **And measuring the mutations nearly measured the wrong build**: a mutated file restored by
  moving its backup back carries the backup's older timestamp, so an incremental build of
  another project skipped it and the next mutation ran against a stale assembly - thirteen
  failures where the shadow mutation alone fails two. Touch what you restore.

  **A review then found the comparison silent, which is the item's own defect in its last
  path.** `einzel compare`'s trajectory side had been given the radius and nothing else: it asked
  `IsOnDetector` directly, so with no radius it still counted escapees into its transmission and
  mean transit and never said so - in the gas-run comparison, where scattered escapees are likeliest,
  while `DetectorTally`'s own remarks claimed a mode comparison as one of its consumers. It counts
  through the tally now and carries the warning. Three more from the same review: a sequenced run
  with several trajectory legs emitted one unnamed copy of the warning per leg, which could
  neither be told apart nor added up - each now opens `trajectory phase N:`, as
  `collisions.sequence-leg` does; a **tilted** cross-section's shadow was bounded in x by its
  declared range although its extrusion moves in x as z changes, which is a box too small and so
  a false warning, the one direction the box was argued never to err in - it is unbounded in x
  now; and the **cylindrical** branch of the shadow, the einzel lens's own case, had no test at
  all - read as a cross-section, the half-plane bounds y to [0, R] and leaves z open, and the
  gallery model's warning went from 2 of 22 to 13 of 22 with every test passing. It is pinned
  against the closed form for a square shadow, `1 - (1 - erfc(h / sigma root 2))^2`, with a near
  control landing on both sides of the axis and earning nothing. Six paths that were wired and
  untested each got a test - the mirrored half of the shadow box, a preview of a miss, both
  loops of the no-cloud energy sweep, a sequenced diffusive leg (open collected = windowed
  collected + missed, within one ion), and the viewport's fate label - and reverting the one line
  each depends on fails that test and no other, ten mutations in all. Declined: making
  `einzel run` withhold the time to the plane for a single ion that missed, as the figure of merit
  does. A struck ion has always split the same way, the figure null and the run reporting when
  and where the flight ended, so the two agree on the outcome and the split is now said in
  `docs/model-format.md` rather than changed.

  **A second review found four places the radius or its warning did not reach.** A sequence
  phase could set the parameter a radius expression is written over - `radius = aperture`, 2 mm at
  baseline and 0.5 mm in a phase - and validate, while every leg and window counted against the
  baseline 2 mm throughout. A phase that changes the radius, by a set or at either end of a ramp,
  is now refused at the phase (`/sequence/N`), as a stage that moves an electrode is; one setting it
  to the value it already has, or setting anything else, validates. `einzel test` evaluated its
  figures with no warning sink, so an assertion could pass on arrivals counted beyond the instrument
  and say nothing - and it never carried any evaluation warning at all. Each assertion now has
  `warnings` (once per code), printed under it and in `--json`; a warning never changes a verdict.
  One consequence stated rather than hidden: with a sink the field is built through `BuildReported`,
  so an unconverged solve is now a ValidityViolation on the assertion, where it used to throw out of
  the whole `einzel test` command, as `einzel run` already carried it. A radius reaching past both
  ends of a cross-section's collecting face covered it and said nothing, though a trajectory run of
  the same model still rejects a crossing at y = 0, z = 5 mm on a 4 mm radius; the strip note is
  now said whatever its width. And the viewport labeled a path `arrived` beyond the instrument's
  shadow without the warning a run carries: one tally over the bundle now reports it, and the still
  inherits it. Each fix has a test, and putting each defect back fails it - the radius check
  removed (two of the phase test's four cases), the ramp's end not asked (one), the assertion's
  warnings dropped, the covering strip silent, the viewport's report removed.

  **And two from a third reviewer.** A diffusive run on a cross-section whose density grid is a
  mirrored half - its lower y edge at or above zero, so reflecting - centered the strip on the
  detector point wherever that was, and every cell on the collecting face stands for its mirror
  image too: a radius about a point off the mirror collected a second strip about the image and
  reported about twice what a trajectory run's one disk does. It is refused now, at
  `/detector/radius`, as an off-axis disk on a cylindrical grid already was; the same radius on the
  mirror runs. And the shadow ignored an unbounded analytic field, so a deflector filling all space
  that carried the beam past the solved domains made its ions read as escapees - a false
  non-suppressible warning, the one direction the box was argued never to err in. The box is now
  open along every axis such a field can push an ion: a uniform field along its own components, a
  half-space along its normal, a magnetic field across itself, an ideal quadrupole across its axis,
  a quadro-logarithmic field along all three. A 1 V/m transverse field over the shadow test's
  packet is silent; the same field along the detector normal keeps the warning. Both mutation-checked
  (the refusal skipped; each axis's opening dropped).

  **Not done.** The viewport and stills do not draw the disk. A phase that moves the detector's
  plane point or normal is not refused yet - the same compiled-once defect as the radius, older than
  this branch, and no shipped model does it. An `ext:` objective's built-in figures are still
  evaluated with no sink, so a warning one of them earns is dropped before the study's ledger -
  older than this branch, and the extension evaluator is built once per study where a sink is per
  evaluation. The format still carries one detector; nothing here makes a second harder. No
  template or example was given a radius, so no published number moved, and the gallery page's
  other rows were not re-run.

- **Two tests that failed `main` after the nine-PR merge, and the one gap the merge left.** Main
  went red twice after the series of #77 to #85 merged, both times on a test of the machine
  rather than of the change, and one had a real defect behind it.

  **The memory measurement could skip the reading at a build's peak.** `LiveSet` passes over a
  reading wherever an upper bound shows it cannot raise the least, and that is meant to be
  proved, not assumed. The bound it compared was the smaller of two ceilings on the live set,
  and the first starts from the process's last reading - which falls *below* the build's own
  grid arrays when another thread lets go of something the baseline held: 1,497,216 bytes
  against 1,585,096 on the Linux runner. So the ceiling sat under the arrays a reading would have
  found, the reading at the build's largest arrays was skipped, and the least came out 39,328
  bytes low - in the direction that lets an unbilled array pass. The skip now compares what a
  reading could actually add to the least, the larger of the arrays alive (which rise only
  through `GridArrays`) and the process's reading less other threads' bytes (which rises only by
  what this thread allocated); the bound is unchanged. `ALetGoBaselineDoesNotLetTheSkipMissThePeak`
  makes it deterministic - the build lets go of 16 MB the baseline held and then allocates its
  largest field - and fails with the old rule. And `AnotherThreadsMemoryDoesNotMoveTheInterval`
  failed on six of seven runs of its class on this workstation, with the old skip rule and the new, by 184 bytes over its ceiling: the
  ceiling was the build's arrays alone, but the least is a lower bound on everything the build
  held, which also includes the field, grid and list objects around those arrays. The ceiling is now the
  arrays plus everything the build's thread allocated outside `GridArrays` (4,256 bytes), the
  most it can have held - a correction of the claim, not a widening of it.

  **The runaway-extension test timed the host, not the runaway.** It failed on Windows with every
  kill at 14 to 26 s against a declared 1.2 s and the interpreter starting in 213 ms. Not
  reproduced by load here: with 150 busy processes the interpreter took 626 ms to start and the
  kill still landed at 1.3 s. The call's wall clock also holds whatever the host does after the
  child is gone - Windows' kill of a whole process tree walks every process on the machine - so
  the runner now records, for its last stop on each thread, when it decided to stop the child and
  how long the child lived by the operating system's own start and exit times. The ten-times rule
  is applied to the child's lifetime, which is what a resource bound bounds, and to the decision;
  every phase of every sample is printed on every run, so the next slow runner says where the
  time went. A timer firing twelve times late fails it at 14.4 s. What it no longer catches is a
  host slow *after* the child is already dead, which leaves the extension exactly as bounded.

  **And the detector radius had no test inside the mesh estimate.** Merging #82 into #78's mesh
  estimate made a flight that crosses the detector plane outside its declared radius a loss rather
  than an arrival, for the declared flight and for the companion, with no test of either.
  `AFlightThatMissesTheDetectorsRadiusIsNotDifferenced` covers both and a radius that catches the
  crossing as the control; removing either check fails it.

- **Each focusing coefficient carries its own uncertainty, as a confidence interval that
  covers what it says.** The focusing figures (`focusingC1`, `focusingC2`, `focusingC3`) all
  carried the fit's RMS residual over the energy spread as their 68% half-width. That is roughly
  c1's error; c3 divides by the cube of the offset, so the shared figure understated it by about
  the spread squared. `FocusingAnalysis.Fit` now returns a standard error per coefficient and the
  residual degrees of freedom, and each figure's half-width is its error times Student's t: on
  the free-flight example c1 +/- 7.0e-7, c2 +/- 4.1e-5, c3 +/- 1.1e-3.

  **Three things the first version got wrong, two found by a review.** (1) It treated T0 as
  exact. T0 is a flown time like the others, and dividing every target by it correlates them:
  with noise on the nominal too, c2's reported error was under half its scatter. The covariance
  now carries that correlation, s^2 A D A^T with D twice the noise on each target and once
  between any two, and s^2 is the residual sum of squares over its own expectation under that
  model; refit under 2,000 draws of noise on every sample, each error matches its coefficient's
  scatter to 5%. (2) It reported one standard error as a 68% interval, which at the five-sample
  minimum - one residual degree of freedom - covers 50%. Measured over 40,000 refits: with the t
  factor, c1 0.677 and c3 0.676; c2 0.714, wide, because the nominal's noise shifts every target
  by one constant and the even term absorbs part of it, so for c2 the t factor is not exact at
  one degree of freedom - it errs on the side a confidence statement may err on, and the test
  holds it there. (3) A scan whose powers of the offset are dependent (offsets of +/- 1/32 only,
  where d^3 = d/1024) gave c3 an infinite error and c1 a finite one on a value it never
  determined. The pivot test is now relative and every coefficient is refused; the figure is
  withheld with `focusing.indeterminate`. The evenly spaced scan the figures fly cannot reach
  that branch, so it is defensive and tested at the analysis level only.

  **Not covered, and said so in the test**: truncation bias. On free flight, T goes as
  (1 + d)^(-1/2) and a cubic cannot fit it, so the quartic aliases into c2 and moves it several
  of its errors from 3/8. A standard error is what a fit would scatter by under noise; a
  deterministic misfit is not scatter.

  Mutation-checked: the shared residual restored fails `FocusingEnvelopeTests`; T0 treated as
  exact fails the noise and coverage tests; dropping the t factor fails the coverage test; an
  absolute pivot threshold fails the nearly dependent scan (the exactly dependent one has a pivot
  of exactly zero and could not tell). Not caught: the figure using the bare standard error in
  place of `HalfWidth`, since the envelope test asserts only that the orders' widths differ. No
  published interval rests on these figures, and the solver-behavior version is unchanged.

  **And the warning beside them had the same mistake.** `focusing.fit-residual` fired when the
  RMS residual exceeded a tenth of the spread times the coefficient - the shared scale again,
  about c1's error only, so a c3 many times smaller than its own error passed unflagged. It now
  fires when the coefficient's own standard error exceeds a tenth of its magnitude, and its message
  names both. The free-flight example is quiet on all three orders, asserted. Not shown by a test:
  a design where only the new gate fires (a canceled c1 at a focus is flagged by both).

- **#86's fix to the memory measurement widened it, and the ramped bore failed every Linux run
  after.** The live-set measurement skips a forced collection where skipping provably changes
  nothing. #86 changed the condition from "the live set here cannot pass the least" (`most`) to
  "a reading here could not raise the least" (`couldRaise`), which fixed a least that came out low -
  and allowed skips where `most` was above the least, each adding `most` to the upper bound. On
  Linux a ramped run's coefficient sweep allocates about 0.8 MB on worker threads, which pulls
  `couldRaise` well below the live set, so readings were skipped where `most` stood 100 to 150 KB
  over the least, and `DiffusiveMemoryTests` (bore-ramped) read "inconclusive" on main at the #86
  merge and on both heads of #87. A skip now needs both: neither end can move. Locally the ramped
  bore reads 251.66 to 252.11 bytes a node against 252 stated, and #86's deterministic test of the
  skipped peak still passes. The widening needs Linux's worker allocations to show, so no local
  test fails with the #86 rule restored; CI is the check.

- **A value that is not a finite number is refused wherever it arrives.** A literal always was.
  A scalar expression and a derived parameter were not, and the validator's guards are written
  `x <= 0`, which a NaN passes because every comparison with NaN is false. Reproduced on the
  free-flight example: an acceleration potential written `volts * gap / gap` with `gap` declared
  zero validated as OK, and `einzel run` on it had not finished after five minutes; a derived
  parameter `gap / gap` validated too.

  The check sits where every value is evaluated rather than at each field: in
  `QuantityValue.ToQuantity` for a scalar expression (vector components and directions were
  already checked), and in `ParameterSurface.Resolve` after a value arrives by expression or by
  override, so an override from a sweep or a sequence phase is held as well - with no bound
  declared, the bounds test passed a NaN through. A finite literal that overflows on its way to SI
  (1e306 kV is 1e309 V) is refused too, scalar and vector. Each is `VALUE_OUT_OF_BOUNDS` at the
  field's or parameter's own path, with the expression named and what to look for (a division by
  zero, a square root or logarithm of a negative number, an overflow).

  `NonFiniteValueTests` covers 0/0, x/0 and sqrt(-1) as a field expression and as a derived
  parameter, a NaN override, overflow in a scalar and a vector, and finite controls;
  `NonFiniteModelTests` drives `einzel validate`, which exits 1 at `/source/accelerationPotential`,
  with the same model at a 1 mm gap still validating. All 65 shipped templates and examples still
  validate. Mutation-checked: removing the scalar-expression check fails the field-expression and
  CLI tests; removing the parameter-surface check fails the derived-parameter and override tests;
  removing either overflow check fails its own test. Not done: why a NaN potential made `run` hang
  rather than fail was not established - it is now unreachable from a document.

- **A plane mesh too large to solve is refused, where it wrapped an integer.** The 2-D solve
  rounded `(int)Math.Ceiling(extent / cellSize)` up to a power of two and counted nodes as an
  `int` product. Reproduced on the shipped einzel lens: at 100,000 cells across the bore radius
  `validate` said OK to a 4,194,305 x 262,145 mesh - 1.1e12 nodes - and `estimate` priced it at
  574.8 MiB because the product had wrapped; at a billion, the cast itself wrapped to
  `int.MinValue` and `estimate` exited 6 as "a defect in einzel". A density grid's declared
  interval counts were rounded up by doubling an `int`, which for a count past 2^30 overflows to a
  negative number and never stops.

  `PlaneMesh` in `Einzel.Core.Numerics` now holds the plane's rule - the same rounding, at least
  four intervals an axis, in `long` and saturating rather than wrapping - beside `VolumeMesh`, and
  the plane shares the volume's limit, since what a solve may hold does not depend on how many axes
  it has. The validator refuses a plane solve past it as `GRID_TOO_LARGE` at the field's
  `cellSize`, with the finest cell size that fits checked after printing (on the lens, 0.0102 mm,
  16,385 x 2,049 nodes), and a density grid at `/transport/densityGrid`; `GeometryBuilder.BuildGrid`
  refuses the same for a caller that compiled a solve without validating it. A count that
  saturates is said to be "more than 10^18" rather than printed as 9,223,372,036,854,775,807.

  `PlaneMeshTests` holds the rule to the old one on ordinary meshes (so no shipped field moves),
  and its saturation, the round-up of declared counts and the suggestion; `PlaneMeshLimitTests`
  drives `validate` and `estimate`, the density grid, and the builder. All 65 shipped templates
  and examples still validate. Mutation-checked: removing the validator's plane check fails the
  two lens refusals; removing the builder's fails its test; removing the density-grid check fails
  both grid refusals; a minimum of two intervals fails three rounding cases.

  **From review:** bounds each finite but an infinite span apart (-1e308 to 1e308 m) reached the
  mesh count; the plane's extent check now refuses a non-finite span or cell size as
  `VALUE_OUT_OF_BOUNDS`, as the volume's does. And a refusal whose count saturated still put
  long.MaxValue in its observed value, which a reader takes as exact; it is left out there and the
  constraint says "more than 10^18". Each mutation-checked: the span check removed fails
  `BoundsAnInfiniteSpanApartAreRefusedAsAnExtent`, the observed value kept fails
  `ASaturatedCountIsNotPrintedAsACount`.

- **An ion released at rest where the potential is zero takes a step per resolution length.**
  The single-ion integrator capped a step at the time to cross four of the field's resolution
  lengths at the launch speed, the speed the ion would have at zero potential from its total
  energy. Released at rest at zero potential the total energy is zero, so the cap was infinite
  for the whole flight: from rest in a uniform field that declares a 0.1 mm resolution, one step
  crossed 96 resolution lengths, and with the field ramping up from zero, 32. A review probe had
  measured what that costs on a solved geometry - an ion held at ground by a staged field, then
  pushed through a lens 400 mm on, arrived 4.6 percent early - while the space-charge packet,
  given a per-step cap for this case in #79, was 3e-8 from its reference.

  The packet's rule, carried over: where the launch gives no speed, each step is capped at the
  time to travel the same four lengths from the speed and acceleration the ion has now, and a
  step that carried it more than eight is refused after the fact, which a ramp from zero needs,
  since at its first step there is neither speed nor acceleration to predict from. The uniform
  case now takes 25 steps with none refused and lands on the closed-form position to 1e-9; the
  ramp takes 10. A launch that has a speed keeps the cap it always had.

  `RestingIonResolutionTests` covers both cases and the moving-launch control; all 391 transport
  tests and the example corpus pass. Mutation-checked: without the per-step prediction the uniform
  case is held only by refusals and fails its no-refusals assertion (which was added for that
  reason - the first version of the test passed without the prediction); without the after-step
  check the ramp fails; a cap of one length instead of four fails the uniform case. The solver-
  behavior version goes to 5, since every at-rest flight through a gridded field - a trap held at
  ground, a staged extraction - takes different steps and moves within its tolerance.

  **From review, three more, each reproduced first.** The after-step check measured displacement
  only, so a(t) = A u (1 - 2u) carried an ion from rest some 350 lengths out and nearly back in
  **one** step; it now also bounds the travel by the larger end speed times the step (an excursion
  that starts and ends at rest inside one step is still not seen). The check exempted a step of
  the smallest size, which with the smallest step as long as the flight let the ion cross thirty
  lengths; it no longer does, and such a flight ends as an underflow. And the turning-point cap,
  a factor of the launch's characteristic speed over the deceleration, was **zero** for a launch
  from rest at zero potential, so the first time such an ion slowed down the flight underflowed -
  reproduced at 2.03 mm, just past where a push turns into a brake; with no characteristic speed
  that cap is skipped. Each has a test that fails with its fix reverted. **Left open:** a launch at
  a total energy that is nearly but not exactly zero gets the launch cap at its tiny speed, which
  is effectively none; the per-step cap applies only at exactly zero.

- **A member outside the particle-in-cell box feels the packet, and the self-field says what it
  found about itself.** A review recorded that `ParticleInCell` sized its box as a cube of a padding times the
  packet's three-dimensional RMS radius whatever its shape, set `ChargeOutside` and never read
  it, and dropped the Poisson solve's `Converged`. Reproduced before fixing: a line packet's RMS
  radius is its half-length over root three, so at a padding of 1.5 the box (1.15 x 1.5 x 0.577 =
  0.996 half-lengths) stopped short of its ends and their charge was left out of the solve; and a
  refresh was decided by the RMS radius alone, which one member of 2,000 carried past the box
  moved by under one percent against a five percent tolerance - so that member was gathered a
  field of exactly zero, which is what `CloudInCell` returns outside its grid.

  Three findings reach the run through a new `ISelfField.Warnings()`, read by both places a packet
  is flown and handed to a study's ledger: `spacecharge.charge-outside-grid`,
  `spacecharge.solve-unconverged` and `spacecharge.grid-thin`. The last is what the existing
  `spacecharge.grid-resolution` cannot see, since that compares the cell with the mean spacing of
  a ball: it fires when the packet is at least twice as thin as a ball of its RMS radius along
  some direction and the held cell is wider than its spread there.

  **The first fix was wrong, and review said why.** It grew the box to hold the farthest member,
  so one straggler fifty RMS radii out would have put the whole core inside a cell or two - a
  worse self-field than the zero it replaced, with no warning. The box stays sized from the RMS
  radius; a member past it is given the rest of the packet as a point charge at its center (the
  far field of a compact charge), and the charge outside is reported, Qualified up to one
  percent - a choice - and a violation past it. Review also found the thinness measured the least
  of the three *axis* variances, which calls a line along (1,1,1) round, and only at solves, so
  a packet squeezed in one direction between solves (0.34, 0.34, 1 mm to 0.001, 0.34, 1 mm moves
  the RMS radius under five percent) went unreported. It now takes the smallest eigenvalue of
  the full covariance, on every gather, against the cell of the grid held.

  **Two thresholds were measured, not chosen.** Compared with the thinnest direction alone, a
  round packet at 16 nodes and padding 4 already reads one cell per standard deviation - the node
  count, the resolution warning's business - so the shape condition was added. And the round
  control still warned at 11.5, though logging every solve showed the ball expanding
  isotropically: the reading came from its last three members. Thinness is judged only while half
  the packet is in flight.

  PIC results move, so the solver-behavior version goes to 6 (#91 took 5).
  `ParticleInCellEvidenceTests` (eight) and `SpaceChargeMethodTests.APacketThinnerThanTheGridSaysSoOnTheRun`.
  Mutation-checked: no far field outside the box fails two tests, the axis variances in place of
  the eigenvalue fails the tilted packet, thinness only at solves fails the focusing packet, the
  box grown to the farthest member fails the straggler test, the convergence count dropped, the
  half-in-flight gate removed and the run not carrying the warnings each fail their own. Not
  tested: the sequenced phase carrying the warnings.

- **A step through a field that is not a number was accepted, which is why a NaN potential
  made `einzel run` look like a hang.** #88 made such a potential unreachable from a document and
  left the reason open. It was the step controller: a step is refused on `error > 1.0`, and every
  comparison with NaN is false, so a step whose error norm was NaN was accepted. The clock became
  NaN, no stop condition can be met at a time that is not a number, and the flight ran to its
  step budget. Reproduced with a field that is NaN everywhere: **20,000,000 accepted steps, 0
  refused**, ending `MaximumStepsExceeded` at x = NaN, t = NaN - once for each of the tolerance
  ladder's three rungs. An analytic field, an imported one or an extension can still produce a
  NaN, so the integrators are fixed rather than only the document.

  Both now refuse a step whose error is not within tolerance, written `!(error <= 1.0)`, and
  shrink it by the most the controller allows (a power of NaN is NaN). The single-ion path also
  asks `!(step >= MinimumStep)`, because a field that is NaN at the launch gives a first step
  that is NaN too, and refuses a launch position or velocity that is not finite with an
  `ArgumentException`. A field that is NaN past a plane now ends the flight before the plane as
  `StepSizeUnderflow`, at a finite time and place. **The space-charge packet was worse**: with
  the same test it reported `MaximumFlightTimeReached` - a completed flight - at NaN.

  For finite values every rewritten comparison answers exactly as before, so nothing that
  finished moves. `NonFiniteFlightTests` has four cases; reverting each change fails its own -
  the error test the plane case, the first-step test the all-NaN case (by hanging until the
  test host is killed), the launch check the NaN launch, and the packet's test its packet case.

  **From review:** the packet exempts a step cut to a switch or the ceiling closer than the
  smallest step from the smallest-step refusal, and that exemption let a NaN error through: with a
  ceiling half the smallest step away the packet still ended `MaximumFlightTimeReached` at NaN.
  The exemption now covers a finite error only; `APacketWhoseOnlyStepIsASliverOfNotANumberIsNotCompleted`
  fails with it removed. The single-ion path reaches such a sliver without stepping.

- **In a gas, energy drift is measured between collisions.** ACC-4's diagnostic compared the
  ion's total energy with its energy at launch for the whole flight, so every collision - which
  changes the energy on purpose - counted as integrator error. An ion launched at 2000 m/s through
  1000 V/m in 1 Pa of nitrogen read a relative drift of 10.8 with hard-sphere collisions and 2.5
  with Langevin, against 2.8e-14 for the same flight in vacuum; the accelerating-gap example at
  100 V in a millibar printed `ENERGY_DRIFT_EXCEEDS_BUDGET`, a non-suppressible violation, through
  `einzel run`, and the einzel-lens gallery's gas series carried it on most runs. A violation that
  cannot mean what it says teaches readers to skim the class GRD-3 says must never be skimmed.

  `TrajectoryIntegrator` now takes the reference again after each collision, at both places it
  applies one - at the end of a step cut to the collision, and where a collision is due sooner
  than the smallest step. The maximum over the segments is kept, so one bad segment still shows.
  The same three flights read 1.5e-15, 5.6e-15 and 8.8e-16. The scale never shrinks: it is the
  largest total energy the flight has had at a reference, so a thermalized ion whose total energy
  passes near zero is not reported as the arithmetic of a small denominator. An ion released at
  rest at zero potential, which had no scale and so read "not measured" for the whole flight, is
  measured from its first collision. A driven field still reports not measured; a vacuum flight
  takes no new path.

  Two things found on the way. Field-free gas runs (`gas-flow-carry`, `thermalization`) never
  showed the defect: between collisions their flight is exact straight-line drift and no step
  is taken to measure drift at - so the first end-to-end test, written on those examples, passed
  without the fix and was replaced by one with a field. And the first measurement of the fix
  through the CLI read the old 10.9, from a binary built before the source was restored after a
  mutation run; rebuilt, 8.8e-16.

  `GasEnergyDriftTests` covers both collision models, a collision sooner than the smallest step
  (624 collisions with a 1 ns smallest step at 100 Pa), the at-rest launch, and the vacuum control;
  `GasEnergyDriftRunTests` drives `einzel run`. Mutation-checked: no rebase anywhere fails all four
  gas tests and the CLI test; no rebase at the end of a step fails three; none for a collision
  sooner than the smallest step fails that test. Letting the scale shrink is caught by
  `TheScaleDoesNotShrinkWhenACollisionLeavesTheTotalEnergyNearZero`, a direct test of the two
  methods with a total energy a millionth of the flight's after a collision: a part-per-billion
  error reads 1e-9 against the kept scale and 1e-3 against a shrunk one. And the stored drift of
  every gas run moved, so the solver-behavior version goes to 8 (6 went to #93; 7 was never released) and `einzel verify` marks those
  results as drifted (both from review).

- **Four small things from the review list, and two measured and left.** **A run's manifest and
  result are written as one set.** They went into place apart - the manifest before the work on
  the artifacts, the result last - so a failure between them, or a process killed mid-write,
  left a manifest describing a run whose result was not the one beside it. All four run paths
  now write the pair through `ArtifactFiles.WriteAll`, all or nothing; `RunPairWriteTests`
  re-runs an edited model with the set failing as the second file is placed and finds the first
  pair unchanged, on the trajectory, diffusive and sequenced paths, and all three fail on the old
  code. An interrupted re-run now leaves the previous pair standing, which the report already
  treats as what stands.

  **`ENGINE_PIN_MISMATCH` exits 5.** The code and the exit code both existed; the mapping between
  them knew `REGIME_INVALID` and `CONVERGENCE_FAILED` and sent everything else to 1, so an
  extension written for another engine exited as a malformed document. `COST_GATE_REFUSED`, which
  an extension past its time limit raises, now exits 3 as the table says. `EnginePinExitTests`
  checks the first with an extension declaring engine 99.0.0, before any interpreter is looked
  for; the second needs Python to run out of time and is untested here. From review, `INTERNAL_ERROR` - a
  crashed extension, no interpreter found - also exited 1; it exits 6, and `EveryCodeWithItsOwnExitGetsIt`
  holds the whole mapping. Also from review, and left: the pair is placed by two consecutive renames,
  so a kill between them still mixes generations (two renames rather than the whole run), and the
  sidecar files a result lists are still written straight into place.

  **The regime warnings describe this build.** Two said statistical diffusion "is not built" and
  the comparison "cannot be made"; it is, and `einzel compare` makes it. The Knudsen warning said
  the gas was "stationary and uniform" even for a model declaring a jet or a pressure field; it
  now says what the model declared. `RegimeWordingTests` fail on the old wording.

  **Left, with numbers.** `einzel new` onto an existing file still refuses under
  `SCHEMA_INVALID`: no code describes a file-system refusal, and the artifact writer uses the same
  code for a failed write, so the fix is a new code at every such site. And the plane solver's
  coarse masks, rebuilt from geometry at every level of every V-cycle: a memo per grid size took
  `einzel solve` (Release, process start included) from 1,050 to 790 ms on the ion funnel and
  from 680 to 590 ms on the lens, with identical answers, but it holds every coarse mask for the
  solve and so moves the plane memory statement the memory tests pin.

  that cap is skipped. Each has a test that fails with its fix reverted. **And a launch at a total
  energy nearly but not exactly zero** - a potential that is a rounding residue, 1e-14 V - had a
  characteristic speed of a fraction of a millimeter a second, so neither resting guard applied
  and the turning-point cap held a 5 us flight to 4.8 million steps. A launch speed under a
  hundredth of what the field gives across one resolution length is now taken as at rest (a
  hundredth is a choice; a thermal ion in a trap is near a tenth): 4.8 million steps become a few
  hundred. Only where the field declares a resolution; an analytic field with a rounding-residue
  potential is still open. The solver-behavior version goes to 9 (6 and 8 went to #93 and #90; 7 was never released), since these flights take
  different steps after #91's 5. **From review of that**: where the field is zero at the launch
  point there is no acceleration to compare a speed with, so a residue launch in a field ramping up
  from zero still crossed about 32 lengths in one step; a launch that would cross under a hundredth
  of a length in the whole flight is taken as at rest too. And such a launch kept the residue as its
  energy scale, so its drift was a ratio to a rounding; it reads as not computed now, as a launch
  from exactly zero does. Both tested, each failing with its fix reverted.

- **The shell's journal replays.** Amendment 25 says every shell action is journaled as the
  `einzel` invocation that would reproduce it, and the two that change the model did not: an
  edit was recorded as `einzel validate <model>`, which reproduces nothing, and undo as
  `einzel undo`, which is not a verb. So a person handing their session to an agent handed over a
  list that, run, left the model where it began - and `UnknownFlagTests` carried `undo` as its one
  standing exception. Now both are recorded as what they did to the document. The command layer
  answers which free parameters take an entry's before to its after
  (`OutlineCommand.SetsBetween`), deciding it by writing the before with those values through the
  model writer and comparing with the after, so the test is that the command would produce the
  document rather than that the parameter blocks look alike; and the shell journals
  `einzel outline <model> --set name=value ...`, each value written with `R` so it reads back to
  the same double. A change beyond parameter values - undoing an agent's rewrite, say - has no
  spelling, and is recorded as a `#` line that says so rather than naming a command that would do
  something else. `TheJournalReplaysAsTheCommandsItLists` makes two edits, undoes one and sets
  0.30000000000000004 kV, then runs every listed line through the CLI on a copy of the original
  and asks for the session's parameters to the bit. Mutations, each failing its own test: values
  written `G6` (the replay), the document comparison dropped (the beyond-parameters case) and no
  spelling ever found (the replay and the two older journal assertions).

- **Every device template runs end to end, in a test.** Nothing checked that before: each
  template's own tests compute what they are about from its fields, and validation is not a run,
  which is how `pnnl-ion-funnel` was refused by every run while the literature register quoted
  its threshold. `EveryTemplateRunsTests` takes each of the 23 shipped templates through `init`,
  `new --from-template`, `estimate` and `run`, and asks for exit 0, no `INTERNAL_ERROR` and a
  stored result. Nineteen run exactly as shipped. The PNNL funnel and the three TIMS templates run
  for milliseconds of a diffusive density and would take minutes to hours, so they run with every
  phase duration and the flight-time ceiling at a thousandth - everything a run checks and builds,
  and not the long run itself. They are picked by their mode as well as by the estimate's `aboveThreshold`, and the
  first version learned why: picked by the gate alone, `tims-tandem` was estimated at seconds,
  passed, and was still running two hours later - the diffusive drift limit the estimate cannot
  see, already recorded. Putting back the PNNL grid that ended past its detector fails the test
  with exit 1. About three minutes in Release.

- **Mean-field space charge needs no dielectric-relaxation step limit, measured.** An explicit
  scheme coupled to Poisson is often said to need a step below `tau = eps0 / (q mu n)`, and the
  mean-field path has no such limit written down. It does not need one, because it already has
  one: the drift limit is taken from the total field including the packet's own, recomputed at
  each refresh, and a packet's own field makes that limit of order `tau h / R`. Measured step by
  step against the tau at the density each step started from - a free 0.4 mm blob of 1e11 ions
  at 0.017 to 0.25 tau, the same blob held in an RF pseudopotential at 1e8 to 1e10 ions at 0.005
  to 0.27 tau. **The first version of this entry had it the other way round**, saying the steps
  ran 26 to 257 times tau: it compared the last step with the launch density, and the packet
  expands and loses charge, so tau grows as the run goes. A review caught it. Against a reference
  refreshing every step at a tenth of tau the default keeps the RMS size to 0.02 percent; the
  free blob's population on the grid is 4.6 percent low, half refresh tolerance and half step,
  and the held one's equal. `MeanFieldRelaxationTests` asserts every step is under its own tau
  and fails when the step is let ten times past the drift limit, which turns the density to NaN.
  The TIMS capacity row that raised this is a confined two-mobility 2.5 ms hold, unlike either
  case here, and stays unverified. No code changed; no number moves.

- **`axisCrossing`: where a ray crosses the axis, as a figure of merit.** A lens's focal point
  could be read only by making a second model whose detector plane is the axis, which is what the
  first-lens tutorial does, so it could not be scanned or optimized from the lens itself. The
  figure flies the nominal ion with the plane through the x axis - normal to the direction the ion
  started off it - as its stopping surface, so the crossing is landed on exactly rather than
  interpolated between samples, and reports x there. x is the axis of rotation of an axisymmetric
  solve and the beam axis of the lens templates. None where the ion starts on the axis, strikes
  something or never crosses within the time limit. Against a closed form - an ion at height y0
  falling onto the axis in a uniform field crosses at `x0 + v sqrt(2 y0 m / qE)` - it agrees to
  1e-9, and a launch below the axis into the mirrored field crosses at the same x to the bit. On
  the shipped einzel lens a scan gives 129.11588 and 96.844462 mm at 500 and 600 V against the
  tutorial's axis-detector runs at 129.115873 and 96.844457 (one flight against the convergence
  ladder's). Mutations: reporting x whatever the outcome fails the ray pushed away from the axis,
  and measuring the offset along +y alone fails the launch below it. Removing the on-axis guard
  fails nothing, since a stop function that is not a number never fires and the flight runs to its
  limit; the guard saves that flight. **From review:** reaching the plane is not reaching the axis - a skew ray
  meets it with its offset across the plane still standing, and now gets none unless that offset is
  under a millionth of the launch offset; and a run that steps a density in any phase is refused,
  since it has no ray. Each fails its own test with the fix removed.

- **The every-template test failed on the Linux runner, because which templates it shortens
  depends on the machine.** The estimate is measured, and on a slower runner
  `linear-ion-trap-3d`'s crossed the 30 s threshold, so the test shortened it - and its only
  duration, the flight-time ceiling, is written as the expression `holdTime`, which the test could
  not scale, so it stopped with "nothing to shorten". Durations written as expressions are now
  scaled as `(expr) * factor`, and `ATemplateWhoseCeilingIsAnExpressionCanBeShortened` shortens that
  template unconditionally, so the path is tested on every machine; removing the expression branch
  fails it.

- **`outline --set --dry-run` gives the verdict the run would.** CLI-4's dry run writes nothing,
  and this one also judged nothing: it outlined the file on disk rather than the document it
  would have written, so `--set inscribedRadius=500` on a radius bounded at 50 mm came back clean
  with exit 0, while the same command without the flag wrote it, named the bound and exited 1.
  The flag somebody reaches for to be careful said the opposite of what the edit would do. It now
  outlines the text it would write, through a new `OutlineCommand.Execute(path, text)`, and
  `ADryRunReportsWhatTheRunWould` asks for the same exit code and the same `--json` from both;
  reading the file again in the dry run fails it. The item's other two parts - `verify` calling
  results stale after a value is set and set back, because the document is rewritten in canonical
  form, and the write of an out-of-bounds value exiting 1 - are left as decisions.

- **A refusal about a file is `IO_REFUSED`.** `einzel new` onto a model that exists, `ext
  register` over an extension already there, and a destination the artifact writer cannot write
  were all reported as `SCHEMA_INVALID`, which sends a reader to the document when what is in the
  way is a file - most often one the command was asked not to replace. One new code covers all of
  them, at the three places they are raised (`ArtifactFiles` holds every write refusal). The exit
  code stays 1, so nothing a script branches on changes. `IoRefusedTests` drives one case of each;
  putting `SCHEMA_INVALID` back fails all three. **From review:** only the existence checks were recoded; the
  writes themselves still threw, so `new` onto a folder or a path below a file, and `ext register`
  where a file takes the extension's folder name, were `INTERNAL_ERROR`, exit 6. Both commands now
  write through `ArtifactFiles.Writing`, which turns what the file system refuses into
  `IO_REFUSED` at the destination; two tests cover the three cases and fail with the writes
  unwrapped.

- **The turning-point cap follows the ion's speed, not only its launch's.** The cap limits a
  decelerating step to a fraction of a characteristic speed over the deceleration, and that speed
  was the launch's. A launch at a potential that is a rounding residue (1e-14 V) in an analytic
  field - which declares no resolution, so the at-rest rules of #91 do not reach it - has a launch
  speed of a fraction of a millimeter a second, and the cap held a 5 us push-then-brake flight to
  4.79 million steps. The cap is now scaled by the larger of the launch speed and the ion's speed
  at the step: 47 steps, landing where an exactly-zero launch does to 1e-6
  (`AResidueLaunchInAnAnalyticFieldIsNotStalledByTheTurningPointCap`). For an ion slower than its
  launch nothing changes; one that decelerates while faster than it was launched gets a looser
  cap and takes different steps, so the solver-behavior version goes to 10. All 419 transport
  tests and the example corpus pass. Mutation-checked: scaling by the launch speed alone fails the
  new test.

- **The manifest is written last and vouches for what the run wrote.** A run's manifest and
  result go into place by two renames, so a process killed between them left one new and one old
  with nothing to say so - recorded as "narrowed, not closed". Rather than run generations behind
  one atomic pointer, the manifest is now the run's commit marker: the result is placed first, the
  manifest last, and the manifest records the hash of the result and of every sidecar the run
  wrote (`RunManifest.ArtifactHashes`). A kill between the renames, a result or `.vtu` edited
  since, or a sidecar overwritten by another run, is then reported by `einzel verify` (and the
  report, which reads verify) as drift: "not the file this manifest vouches for", or missing. A
  study does the same for its outcome, and both its files now go through the atomic writer, where
  they were written straight into place. Manifests written before carry no hashes and are checked
  as they were. `VerifyTests`: an edited result, an edited `.vtu`, an edited study outcome.
  Mutation-checked three ways: verify ignoring the hashes fails all three, the run not hashing its
  sidecars fails the second, the study not hashing its outcome fails the third. **From review**:
  a *first* run killed between the renames left a result and no manifest, and verify enumerated
  manifests only, so it reported nothing stored. A result or study outcome with no manifest is
  now drift ("has no manifest"), and the report files it as interrupted - where it first said the
  manifest "cannot be read" and called that a defect in the page. A study's manifest hashes the
  outcome from the bytes it wrote rather than reading the file back, which another study of the
  same name may have replaced. `AResultWithNoManifestIsCaught` fails with the new check removed.
  **Not closed**: two concurrent runs of the same name can still interleave, so a run hashing its
  sidecars from disk may vouch for the other's - a race older than this change, since such runs
  already overwrite each other's files. **And two more from review, both of which would have made
  ordinary projects read stale**: the `.vtu`/`.vti` sidecars live in `.einzel/`, which is
  regenerable and kept out of git, so a fresh clone or a cleared scratch folder failed verify on
  every `--vtu` run - a scratch file that is gone is now a note, and one present with other
  content is still drift; and the hashes were of raw bytes, so a result checked out with CRLF on
  Windows read as changed - they now ignore line endings (`ContentHash.OfArtifact`), as the model
  hash already did. `AChangedSidecarIsCaughtAndAMissingScratchFileIsNot` and
  `AResultWithOtherLineEndingsStillStands` each fail with their fix removed.

- **The plane solver builds each coarse mask once.** `PoissonSolver2D` asked the geometry for a
  coarse level's mask at every level of every V-cycle, where the volume path memoizes.
  `GeometryBuilder.Coarsener` now builds one per grid size and keeps it for the solve; the
  sensitivity fields use it too. Release `einzel solve`, process start included, best of three:
  ion funnel 1,041 to 787 ms, einzel lens 667 to 593, mirror pair 457 to 452, with output
  identical on all three. **Keeping the masks costs memory, and the statement says so**: from the
  second cycle on every level below the first coarse one holds its mask and cut links at the
  plane's peak, a twelfth of the fine level's, so `SolveMemory.PlanePeak` goes from 135.25 to
  141.33 bytes a node; measured 141.51 on four rods. Both directions mutation-checked: the old
  statement against kept masks reads 141.51 and fails, and the new statement against a build that
  stores no mask reads 135.35 and fails. **A first mutation passed and was wrong**: it rebuilt
  each mask but still stored it, so the latest of every level stayed alive and the memory looked
  the same - a reversion has to put back what was alive, not only the work. And since the memory test
  cannot tell a mask built once from one rebuilt each cycle and kept, `ACoarseMaskIsBuiltOncePerGridSize`
  asks the coarsener directly (from review): the same size through another grid instance returns
  the same mask, another size its own; rebuilding on every call fails it. The first-lens tutorial quotes
  `einzel estimate`, and its memory figures moved with the statement: 8.6 to 9.0 MiB a solve and
  77.3 to 81.0 MiB for the nine-point scan, which `TutorialFirstLensTests` caught on CI.

- **`outline --set` says what its exit 1 means.** A value outside its bounds is written - a model
  may be invalid while it is being edited (taint, never block) - and the command exits 1, which
  is right for a script asking whether the model is valid and reads, to a person, as the edit
  having failed. Decided to keep the exit and say it: stderr, in text and `--json` modes alike,
  now says the edit was written and the exit reports the model, and gives the
  `einzel outline <model> --set name=old ...` command that puts every changed value back (old
  values written with `R`, the path quoted if it has a space). A dry run says the write would
  exit the same way. `AnInvalidWriteSaysItWasWrittenAndHowToPutItBack` runs the command it prints
  and finds the model valid and as it was, and checks that a valid edit says nothing of the
  kind; removing the message fails it. **From review**, the printed words are written to paste as themselves:
  single-quoted where they hold anything a shell treats specially - a space, a `$`, a backslash -
  which PowerShell and POSIX shells both read literally, so a path or a parameter name with a
  space no longer splits and `q$MODEL.json` no longer expands (`APrintedWordPastesAsItself`).

- **A manifest's model hash is of the document, not of the file's text.** PRJ-3's hash decides
  whether a stored result is still about the model on disk, and it hashed the text, so rewriting
  a model without changing it made every result about it stale: `einzel outline --set` writes the
  document back in the model writer's layout, and a value set and set back, a reformat, or `5.0e1`
  for `50` all read as an edit. `ModelHash.Of` now parses the model and hashes what the writer
  writes, at every place a model hash is recorded (run, study, solve, render, still, probe,
  export, compare); a text that does not parse is hashed as text. **Old manifests do not all go
  stale**: `ModelHash.Matches`, which `verify`, the results view and the rename search use, also
  accepts the hash of the raw text, which equals what an old manifest recorded exactly while the
  file is unchanged. `VerifyTests`: set-and-set-back, a reformat with a number respelled, and a
  legacy manifest that stands and is still caught after a real edit. Mutation-checked: hashing the
  raw text again fails the first two, dropping the raw match fails the third. **From review**: the
  writer keeps a dictionary in the order it was read, so reordering `parameters` changed the hash;
  every object's keys are now sorted after writing (arrays keep their order - electrode order
  matters). And a number like `1e400` parses to infinity, which the writer refuses with an
  exception the first version did not catch, so `einzel run` failed inside the hash with
  `INTERNAL_ERROR` instead of reporting the validation error; such a text is hashed as text now.
  The hash depends on this build's writer, so a release that changes what it writes makes results
  read stale - the safe direction - which the remarks say. `ReorderedParametersLeaveTheResultCurrent`
  and `AnOverflowingNumberIsAValidationErrorNotAnInternalOne` each fail with their fix removed.

- **The linear ion trap's slot: the depth was published all along, and the cut-away behind it
  is fitted.** Scan-out through both slits stood at 45.3 percent against the 2002 paper's
  predicted 88, attributed to a slot profile the paper does not give. The trap's own patent
  gives the depth - US 6,797,950, Schwartz and Senko: 1.0 mm for the 0.25 mm slot, three to five
  widths preferred, above 80 percent ejected - and it was never read, because the papers were.
  **Three things were holding the number down, measured apart on 2,000 ions a point.** The
  cut-away's shape: parallel walls catch 22 to 32 percent of the ions, and one that tapers open
  to 10 mm at the rod's back catches 4, wherever it starts. The mesh: the slot is two cells wide
  at the default 32 cells per field radius, and the same shape reads 65.0 / 72.2 / 80.6 / 81.4
  percent at 32 / 64 / 128 / 256. The launch: from 0.3 mm off axis 16 percent of ions strike the
  rod face beside the slot, against 4 from a cooled cloud. Together: **80.6 percent at the
  published depth** against the patent's "greater than 80", and 87.9 at 0.5 mm against the
  paper's 88. `slotDepth` is 1.0 mm and marked published; `reliefBackRatio` is new, 40, marked
  fitted, in `linear-ion-trap`, `linear-ion-trap-3d`, `stellar-ion-trap` and the two trap
  examples, whose held and ejected outcomes are unchanged. The default mesh stays at 32, which
  the trapping field was checked at; a scan-out is to be read at 128, two minutes a point.
  **What made this cheap was noticing the cost**: a fixed-working-point run of 2,000 ions is 50
  seconds, where the "hours" belonged to RF-ramp scans, so thirty-odd shapes were run instead of
  four. One early result was an artifact and is recorded as one: at 32 cells a tighter cloud
  passed fewer ions than a looser one; at 128 it is the other way, as it should be.
  `LinearIonTrapSlotTests` holds the taper against parallel walls and 128 cells against 32, on
  400 ions (80.0, 61.0 and 64.2 percent); `FaceOnNodePlaneSurveyTests`' four pinned counts for
  these geometries moved with the outline. The generators also wrote CRLF on Windows and now
  write LF. Not established: the taper's real angle, whether the released slot is shallower than
  the patent's optimum, and the split between the two detectors.
  **From review**: the cut-away's back corner sat at `reliefBackRatio` times the slot's
  half-height with nothing holding it inside the rod, so a slot wider than 0.15 mm, or a rod
  narrower than 5 mm, gave an outline that crossed itself. Checking the claim against `main`
  showed the older shape had the same limit at the front: there too only 0.15 mm validated, the
  front corner coming out through the hyperbolic face. Both corners are now held inside the rod's
  side, and the front one behind the face; at the shipped values every expression evaluates as it
  did. `TheCutAwayStaysInsideTheRod` validates the three templates at slot half-heights of 0.75 and
  2.0 mm and a 3 mm rod; the slot cases fail with the face term removed. Still refused, as on
  `main`: a rod wider than it is deep, and a slot deeper than the rod.
  And the Stellar template had taken the LTQ's slot depth marked "published": nothing about the
  Stellar's slot is published, so there `slotDepth` and `reliefBackRatio` are marked guesses,
  borrowed from the LTQ, and their descriptions say the quoted figures are the LTQ
  cross-section's.

- **The three-section trap's ions end on conversion dynodes.** In `linear-ion-trap-3d` an ion
  that left a slit had nothing behind it: through the +x slit it met a counting plane, through
  the -x slit it coasted a meter out of the box. The 2002 paper's detector is the LCQ's - a
  conversion dynode at 15 kV and a channeltron - shown in its Figure 3 as a top view of 100 eV
  and 10 keV ions leaving along the slot and all landing on the "dynode cup". The template now
  has a -15 kV dynode cup inside a grounded shield behind each slit, each a solve of its own on a
  1 mm mesh. The footprint is measured off the figure against the 37 mm center section (15.8 mm
  radius, 34.5 mm behind the rod, a ring of 22.3 and 26.9 mm); a top view has no heights, so the
  dynode's and the shield's are fitted to where the figure's ions land and the cup's depth is a
  guess, each marked as what it is. Started behind the rod as the paper's were, every ion lands
  on the dynode: 100 eV at 30.3 to 31.8 mm behind the rod against about 26 in the figure, 10 keV
  at 42.8 to 44.3 against about 44. The figure draws its 100 eV ions together along the slot
  more than twice as strongly as the model does, and a deeper cup does not close that. Ejected
  from the trap, 31 of 60 ions passed the slits and all 31 ended on a dynode, 17 and 14 - the 31
  is not a scan-out, the slit being half a cell wide in a volume. **Stated limits**: the
  channeltron is not modeled; the grounded face between the trap's solve and a detector's keeps
  the dynode's field out of the cut-away; the cup is stepped rings. **Three tests assumed a
  template has one volume solve** (`Single`), and `FaceOnNodePlaneSurveyTests` pins the two new
  solves' seams, where the half rings of one conductor meet. The first domain put the back of
  each dynode exactly on a plane of mesh nodes (232 arms); the domain's depth is 16.3 mm, not
  16, for that reason. `LinearIonTrapDynodeTests` launches from the end of the slot at both
  energies on both sides and asks for the dynode, the landing band and mirror symmetry.
  **From review**: a third test assumed one volume solve - `ADrivenVolumeSolveIsBilledItsChannels`
  in the command-line tests, which the first commit never ran - and now reads the trap's own.
  And three parameter ranges could put the detector outside its own solve or its parts through
  each other: a wide housing clearance or a short dynode distance (the assembly now moves out
  with the housing, `dynodeCenterX`), a dynode wider than its shield's bore (its maximum is now
  15.9 mm, under the bore's 16 mm minimum) and a shield edge above the shield's top (held at
  it). Validated at both ends of every detector parameter; the shipped values are unchanged.

- **A continuous beam: ions that keep arriving while a density is stepped.** The dual-TIMS
  template could not show what the device is for - one population accumulating while another is
  analyzed - because a diffusive run held only the packet it began with. `source.cloud.rate`
  (schema **0.17**; `1/s` joins the units) adds ions at a steady rate with the source's position
  and the cloud's spreads, after every step, in both diffusive paths through one helper
  (`DiffusionRun.BeamFor`); `DriftDiffusion.Run` takes a `DensitySource` and reports
  `Injected`. The amount added is the rate times the step, exact whatever the step, so the
  ledger closes on the packet plus what was injected: a closed box fed for 200 us at 3e9 a
  second holds 600,000.0000000005 ions; a tube fed at one end and collecting at the other holds
  1.0045 of the rate times `L/(mu E)` and hands ions to the collector at 1.000 of the rate; a
  packet and a beam stepped together are the two apart to the last digit; a run with no beam is
  what it was, node for node. Through `einzel run` the corpus drift tube holds 212.9 us of beam
  against a closed-form 211.1 (0.86 percent over, as its own packet's transit is), stepped whole or in two
  phases alike. `launched` counts packet and beam, `injected` says the beam's share (per phase
  in a sequence), `beam.continuous` rides on the run, and **no transit time is printed with a
  beam on** - an arrival is timed from the start of the run, not from when that ion set out.
  Refused where it cannot act: a run with a trajectory phase, a mixture, a negative rate, a
  unit that is not a rate. **Got wrong on the way**: the first end-to-end try was refused
  because `1/s` was not a unit; and a background run I had capped at ten minutes was still
  alive holding the CLI's files, and I stopped it at 3.6 of its 8 ms. Mutation-checked five
  ways (the rate ignoring the step, the sequenced path dropping the beam, `launched` leaving it
  out, the refusal removed, the transit left in), each failing its own test. Not built: a beam
  that a phase switches, a beam of several species, a beam in a trajectory run.
  **From review**: `einzel run` withheld the transit time and two other readers of a diffusive
  run's arrivals did not - the `transitTime` figure of merit and `einzel compare` - so both now
  refuse a model with a beam, through one function, at `/source/cloud/rate`. A sequenced run's
  launched count added the first phase's share of the beam twice (that phase's population
  already holds it); and a beam was refused on a model whose own mode says `trajectory` while
  every phase says `diffusion`, a run that flies no trajectory. The second and third each have a
  test that fails with the fix reverted; the launched count is used only for the "nothing
  eluted" bar and has no test of its own. **And a number of mine was wrong**: the drift tube's
  closed-form transit is 211.1 us (0.09 m^2/(V s) in 2 kV/m over 38 mm), not the 205.7 I had
  written, so the fed tube's 212.9 us is 0.86 percent over it, the same as its own packet's.

- **The dual-TIMS tunnel elutes, and three things that had hidden that it could not.** With a
  continuous beam the two-region `tims-tandem` could at last be run as the device it models -
  fill, then accumulate while the previous population is scanned out, then a transfer pulse,
  twice over - and the first such run delivered **5e-155 ions** to the detector. The 120,000
  transferred ions ended on rings 51 to 53, at the tunnel's exit.

  **The exit funnel stood about 250 V above the tunnel's end.** Its potential was written as
  two and a half rise-voltages a region, which is the tunnel's end potential only when a
  plateau is as long as its rising edge; the storage plateau is 5 mm on a 55 mm edge. Mapped
  on the axis with the analysis field half scanned, the cycle-mean potential went 271 V at
  90 mm, 380 V at the tunnel's end and 529 V five millimeters on - some 30 kV/m against a gas
  that balances 3.5 - and fell away toward the rings, so the stalled ions were pushed onto
  them. The funnel's own gradient also rose by 20 V where its description says it pulls ions
  out. `exitPotential` is now the ring profile's own expression evaluated at the tunnel's
  end and the funnel falls from it. Nothing had asked for an ion at the detector: every tandem
  test stopped at where ions park.

  **The test that scanned the analysis region never scanned it.** `TimsTandemTests`' helper
  flew a hold-and-ramp sequence through `DiffusionRun.Execute`, which reads the field once and
  never looks at the sequence, so "the analysis field ramped 5000 to 0 V/m leaves the stored
  population alone" was a hold at full field - true by construction. Found when the new
  elution test, written on that helper, came back with 99 percent of its packet parked at
  70 mm under a field supposedly ramped to zero. Ramped runs in that class now go through
  `SequencedRun.Execute`, and the decoupling claim holds on a real scan: 100.00 percent of the
  stored density still in the storage region, nothing collected. The recurring shape here: a time-varying quantity reached through a time-free route answers
  at one instant and says nothing.

  **And a sequenced leg dropped what its seed left in metal.** `Absorb` empties the cells
  inside conductors and reports how much each took; the sequenced leg discarded the report
  (`var (absorbers, _)`), so its ledger was short by the seed's overlap. On the tandem tunnel
  the 2 mm launch cloud puts exp(-2) of itself outside a 4 mm bore: 100,000 launched, 82,003
  held, 3,642 on named rings and 14,355 nowhere. Merged into the leg's ledger as the wholly
  diffusive path has always done: the same hold now closes on 100,000.0 with 17,997 named.
  **That also answers an open item**: the capacity study recorded that the tunnel holds 81
  percent of whatever it is given "and where the other 19 goes is not established". It is the
  launch cloud - 14.4 percent seeded in the rings, 3.6 striking them while the packet
  collapses onto the axis - and so a property of the study's packet, not of the tunnel.

  **Corrected, the cycle works** (512 x 32 density grid, beam of 1e7 ions a second, 43 minutes):

  | end of phase | held in the tunnel | where |
  | --- | --- | --- |
  | fill, 4 ms | 39,921 | storage |
  | accumulate and elute, 8 ms | 119,741 | storage; nothing in analysis yet |
  | transfer, 0.5 ms | 124,739 | analysis, centered at 67 mm |
  | accumulate and elute, 8 ms | 86,195 | storage, refilled; **118,362 at the detector** |
  | transfer, 0.5 ms | 91,192 | analysis |

  Of 210,000 ions injected, 118,362 eluted, 91,192 are held and about 440 were lost (ring-0 and the
  gate): the beam is taken for the whole of every phase, which is the device's 100 percent
  duty cycle as a ledger. About 6,400 of the ions held at the end of the transfer did not elute. They are the beam's:
  5,000 arrive during the transfer itself and more are still in the funnel when it ends, and
  the storage field catches them when it returns. A packet with no beam behind it transfers
  whole in the same half millisecond (82,003 of 82,003 elute, below).

  **The shipped sequence now runs through a second scan** (`accumulateAndEluteAgain`, 20.5 ms
  in all), because fill, scan and transfer alone end with the packet parked in the analysis
  region and nothing at the detector. The template still ships a packet, not a beam; a
  `rate` on its cloud makes it one.

  **A first spectrum.** One packet a run, released in the storage region, transferred and
  scanned over 8 ms, at three mobilities five percent apart:

  | mobility | elutes at | field then | quasi-static v/K | sd | R = E / FWHM |
  | --- | --- | --- | --- | --- | --- |
  | 0.95 K | 3,043 us | 3,098 V/m | 3,689 | 81.9 us | 25.7 |
  | 1.00 K | 3,319 us | 2,926 V/m | 3,504 | 79.9 us | 24.9 |
  | 1.05 K | 3,568 us | 2,770 V/m | 3,338 | 78.2 us | 24.1 |

  Least mobile first, as trapped mobility elutes; every ion that survived the hold arrived
  (81,764 / 82,003 / 82,217). Peaks five percent apart are 276 and 249 us apart against a
  188 us full width, so about 1.4 widths: partly resolved. Each elutes at 0.83 to 0.84 of its
  quasi-static field, the release lag the single-region analyzer shows at this ramp rate.
  **Converged in the radial grid**: 64 radial intervals in place of 32 move the mean arrival
  from 4818.973 to 4818.959 us and the width from 79.950 to 79.944. **Not converged along the
  axis, and the table above is the shipped 512 intervals**: the reference ion's width is
  109.8 / 79.9 / 63.5 us at 256 / 512 / 1024 axial intervals (R = 18.1 / 24.9 / 31.3) while
  its arrival time moves only 3321.9 / 3319.0 / 3317.9 us. The variances fall by 5,657 and
  then 2,360, an observed order of 1.26, and extrapolate to a width near 48 us: **R about 41,
  and peaks five percent apart about 2.3 widths apart where the shipped mesh shows 1.4**. An
  extrapolation from three rungs at a fitted order, not a fourth rung; the 1024 run is 95
  minutes. The resolving power is this model's at a guessed plateau and an 8 ms scan, a
  twentieth of the scan time the published 100 to 250 were measured at, and is not to be set
  beside them.

  **A longer scan resolves more, as it should.** The reference ion at 8 / 16 / 32 ms of scan,
  all on the shipped 512 intervals, every survivor arriving (82,003 each):

  | scan | elutes at | field then | of quasi-static | sd | R |
  | --- | --- | --- | --- | --- | --- |
  | 8 ms | 3,319 us | 2,926 V/m | 0.835 | 79.9 us | 24.9 |
  | 16 ms | 5,983 us | 3,130 V/m | 0.893 | 119.0 us | 35.8 |
  | 32 ms | 11,102 us | 3,265 V/m | 0.932 | 185.9 us | 47.7 |

  R rises 1.44 and then 1.33 a doubling against the scan-rate law's 2^(1/4) = 1.19, closing on
  it from above as the single-region analyzer does, and the release lag shrinks as the scan
  slows. **These three share a mesh and not a mesh error**: the 8 ms point is 40 percent below
  its extrapolated value and the longer scans, whose packets are wider, will be less so - by
  how much is not measured, since only the 8 ms scan has a ladder - so the ratios overstate the
  true gain and the 32 ms figure is a floor, not a value.

  **With the ions' own charge in the field, the analysis region is the bottleneck, not the
  storage region.** The same two cycles with `spaceCharge: meanField` at ten and a hundred
  times the beam, one mobility:

  | beam | in storage before transfer | eluted in the second scan | peak full width | lost |
  | --- | --- | --- | --- | --- |
  | 1e7 /s, no charge | 1.2e5 | 1.18e5 | 190 us | 0.2 % |
  | 1e8 /s | 1.2e6 | 1.18e6 | 500 us | 0.2 % |
  | 1e9 /s | 1.19e7 | 6.3e6 | 750 us | 6.6e6, on rings 37 to 41 |

  The storage region takes 1.19e7 ions without loss, as the capacity study found. The transfer
  then loses 3.4e6 of them in half a millisecond and the scan more, all on the rings where the
  analysis region parks this mobility (64 to 72 mm): the storage edge is 55 mm long and the
  analysis edge 18, and one mobility parks within a millimeter of one point on it. And the
  peak is 2.6 times wider at 1.2e6 ions, long before anything is lost. **One mobility is the
  worst case** - a real mixture spreads along the edge - and the field is the mean field of an
  axisymmetric density, so these are an upper bound on the damage and not a capacity for a
  real sample. Each charged run took about as long as the uncharged one.

  `AScannedPopulationElutesThroughTheExitFunnelToTheDetector` (78.5 percent collected on the
  test's coarse grid, the rest the launch cloud's loss; with the old exit potential 0.0
  percent collected and 78.5 on the last six rings), `TheExitFunnelIsNoBarrierPastTheTunnel`
  on the cycle-mean potential (2.3 V of rise past the tunnel's end; 25 V with the funnel's
  sign reversed) and `ASequencedRunNamesWhatItsSeedLeftInMetal`
  (3,212 ions on a plate half a sigma from the seed, whole or sequenced; 364 with the report
  dropped). Each fails with its fix reverted. Not done: a mixture with a beam, so a spectrum
  is still one run a mobility; space charge during the cycle; the real gas profile; and the
  transfer time, 0.5 ms here, is a guess.

- **Several mobilities through a timeline, each with its own beam (schema 0.18).** A mixture
  was refused in any sequenced run, and a beam was refused on any mixture, so the dual-TIMS
  tunnel could be scanned one mobility a run and its space-charge result was a single
  mobility parked at one point - the worst case. Both refusals are lifted where every phase
  is diffusive: `SequencedMixtureRun` walks the phases with `MixtureDiffusion`, each species
  stepping through its own cycle-averaged well and, where the field moves over a phase,
  re-sampled from its own field at each instant (`MixtureMember.FieldAt`); each species may
  declare a `rate`, and one with a rate may start empty. A phase that flies trajectories is
  still refused for a mixture, by name, as is one rate on the source.

  The run reports as a single-ion sequenced run does - the totals are the populations'
  sums, so the phase table, the checkpoint and the report read it unchanged - with each
  phase and the sequence carrying a `species` list, and each population's arrivals written
  to its own `<model>.<species>.arrivals.csv`. The unsequenced mixture run takes the same
  per-species beams and counts them in `launched`.

  | check, on the corpus drift tube (38 mm, 2 kV/m) | expected | measured |
  | --- | --- | --- |
  | two populations of the single ion's mobility, two phases | the single-ion run, scaled | equal to 1e-12, held and center, every phase |
  | two beams, mobilities a factor of two apart | each holds its rate times its own transit, 211.1 and 422.2 us | 212.9 and 425.9 us |
  | the same, in the second phase | each collected at its own rate | within 1 percent |
  | two packets released together | arrive at 211.1 and 422.2 us | 212.9 and 425.9 us |

  And on the tandem tunnel, two mobilities (0.9 and 1.1 of the reference) parked in the
  analysis region and scanned out together: the less mobile arrives first, at 1,847 us
  against 2,119, with 77.3 and 79.0 percent of each reaching the detector on the test's
  coarse grid (the rest is the launch cloud's overlap with the bore).

  Mutation-checked five ways, each failing its own test: the beam never fed, a trajectory
  phase allowed, arrivals left on the phase's clock, densities not handed from phase to
  phase, and the per-species moving field ignored (the tandem scan then collects 0.0
  percent). **The third passed at first**: both packets arrived inside the first phase, so
  nothing depended on the offset; the phase boundary now falls between the two arrivals.
  Not tested: a mixture whose seed overlaps metal in a sequenced run (the loss is scaled
  per species and added to each ledger, and the drift tube has no metal to check it on).
  Not built: a mixture in a phase that flies trajectories.

  **The dual-TIMS cycle with three mobilities and three beams, as one run.** The shipped
  `tims-tandem` sequence with three populations five percent apart in mobility, each fed at a
  third of 1e7 ions a second through fill, scan, transfer and second scan (2 h 14 min at the
  shipped 512 x 32): the second scan delivers 39,449 / 39,454 / 39,458 ions at 3,043 / 3,319
  / 3,568 us into the scan, widths 81.8 / 79.9 / 78.2 us. Those are the one-packet-a-run
  numbers to every printed digit, which is what three populations that cannot see each other
  owe; of 68,333 of each injected, about 160 are lost and the rest is eluted or held.

  **From review, eight places a sequenced mixture or a species' beam reached code that
  still assumed otherwise.** A timeline declared as a solve's `stages` was not checked for a
  trajectory stage, only a `sequence` was (the resolved timeline is asked now). A density
  asked for at an instant came back as the end of the run, since the instants were dropped
  on the way to the mixture stepper: `MixtureDiffusion.Run` records every population at
  each asked instant and the walk hands back their sum. `render section` sent every mixture
  to the unsequenced solver, timeline or not; one with a timeline is run through it. An
  unsequenced mixture with a beam said nothing of the beam and reported a transit time for
  the fed population; it says `beam.continuous` and reports none, and a transit asked of
  such a model is refused. A species name is the author's and went into a file name as
  written, so "M+H/2" would have failed the write after the whole run; a name that is not
  letters, digits and `. _ + -` is filed as `species<index>`, and the result keeps the name.
  A sequenced mixture whose source overlaps metal did not say so where the unsequenced one
  does (`mixture.seed-overlaps-metal`, and `beam.source-in-conductor`), now from shared
  helpers. Each phase's own row carried no width; it carries the width of the summed
  density. And the estimate bills the shared beam shape for species rates. Each has a test
  that fails with its fix reverted, except the `render section` routing and the estimate's
  eight bytes a node, which have none.

- **An electrode may be a detector (schema 0.19).** The format carried one detector plane, and
  a linear ion trap has two detectors facing opposite ways, so one slit's ions "arrived" and
  the other's were "lost" on a named absorber and added back by hand; in the three-section
  trap both dynodes were electrodes, and every detected ion was reported as a loss.
  `detector.collectors` names electrodes whose strikes are arrivals. The question is still
  asked in one place (`DetectorTally.Counts`, now handed the struck surface at each of its
  nine call sites), so the cloud loop, the pushed packet, the energy sweeps, a sequenced
  trajectory leg, the mode comparison and the viewport's fate label all count the same ions.
  The transmission, the arrival-time peak and everything taken from it include them; the run
  reports `arrivedAt`, the plane and each collector that took any. A name also stands for
  every electrode named with it and a hyphen after, so `dynodeLeft` covers the eleven pieces
  that dynode is written as. Refused: a name that is no electrode's, and collectors on a run
  that steps a density.

  Checked on the corpus slit, in exactly zero field: 1363 of 2000 pass and 307 and 330 strike
  the jaws, against erf's 0.683 and 0.159 each, within four standard errors; with one jaw
  collecting exactly its 307 move from losses to arrivals and the other jaw's 330 stay lost;
  with both every ion arrives and the transmission is one. `linear-ion-trap`,
  `stellar-ion-trap` (the -x absorber) and `linear-ion-trap-3d` (both dynodes) declare
  theirs, and the slot and dynode tests read the run's own count where they summed by hand.
  **Not done**: a second detector *plane*; collectors in a density run; and a single nominal
  ion's flight time is still of an ion that reaches the plane.
  **From review**: the packet's emittance, its Twiss orientation and its mean arrival
  energy were taken over every arrival, so ions that ended on a collector were pooled with
  the packet crossing the plane; they are taken over the plane's arrivals alone
  (`CloudFlight.AtPlane`). `einzel compare` counted collector strikes as arrivals on its
  trajectory side and as losses on its diffusive side, and now refuses a model that
  declares collectors. The viewport labeled a path ending on a collector by its electrode
  and labels it arrived. Each has a test that fails with its fix reverted. A sequenced
  trajectory leg asked the outcome before the tally and would have counted such a strike as
  a loss; fixed, and untested, since a sequence with any diffusive phase refuses
  collectors and no other sequence takes that path.

- **An electrode may be an ideal grid (schema 0.20).** Electrodes were solid with no way to
  say otherwise, recorded as a gap since the rectilinear trap. `"transparent": true` on an
  electrode, plane or volume, makes it hold its potential in the solve as any conductor does
  and stop nothing: the solved field leaves it out of the conductors an ion can strike (a
  driven or staged field asks the same list), the density solver leaves it out of its
  absorbers, a source may start inside it, and it is still drawn. It cannot be named a
  collector. Checked on the first stage of a time-of-flight source made one-dimensional with
  mirror edges: plate at 1000 V, grounded grid 10 mm on, an ion released at rest 2 mm from
  the plate and timed 15 mm past the grid arrives at **1.764215 us against
  `sqrt(2dm/qE) + L/v` = 1.764233** (1.1e-5); the same grid solid is where the ion ends. In a
  gas, a density drifting down a tube with a grid across it at the local potential is
  collected at 9,820 of 10,000 through the grid and at 2e-47 with it solid, all 10,000 named
  on `grid`. Mutation-checked: the strike list keeping transparent electrodes, the absorber
  scan keeping them, and the source check refusing one each fail their own test. **Not
  tested**: the volume path (the same filter, one line). **Not modeled**: the fraction a
  real mesh stops and the lens at each opening; a grid of no thickness (give it a cell or
  two).
  **From review**: leaving a grid out of the absorbers also left it out of the metal the
  density's own potential is held at zero on, so with mean-field space charge a grid stopped
  screening the packet. Its nodes are kept as screens that absorb nothing
  (`AbsorbingCells.Screen`): a 1e8-ion packet sitting on a grounded grid has its own
  potential peak at 0.070 V, against 0.620 V with the grid five millimeters away, and loses
  nothing to it. `"transparent": false` was being written onto every electrode of every
  model a command rewrote, which changed `outline --set` output and the model hash for
  models with no grid; the flag is written only where it is set. And a collector name that
  covers a grid and solid electrodes collects on the solid ones, where it was refused; a
  name covering only grids is still refused. Each has a test that fails with its fix
  reverted.

- **The field beside a conductor was wrong by tens of percent at every mesh, and now converges.**
  The solve places a conductor's surface between nodes (cut cells) and gets the free nodes
  right to second order; the bicubic interpolant an ion flies through then read a four-by-four
  stencil that reaches into the metal, where every node holds the conductor's potential. The
  true potential has a slope outside the surface and none inside, so the cubic was fitted
  through a kink. **Measured** on a round rod in a box whose edges carry the exact
  logarithmic potential, worst relative error of the field over 720 rays: a tenth of a cell
  from the surface **54 / 55 / 55 percent at 64 / 128 / 256 intervals**, one cell out 13 / 12
  / 12, and correct only from two cells out. It did not fall with the mesh at all: refining
  shrank the band and left the error in it alone. Slits, apertures and trap rods put ions
  there.

  `ConductorExtension` replaces, for each cell with a free corner and metal in its stencil,
  the metal nodes by the smooth continuation of the potential from that cell's own side of
  the surface: along each grid line the polynomial through the free nodes and the surface
  point the cut link records, carried on into the metal. After it: **6.2 / 1.5 / 0.39
  percent** at a tenth of a cell and 1.1 / 0.24 / 0.05 at one cell, fourfold a halving. Per
  cell rather than per node, because a node inside a thin plate has a different continuation
  for each face: on a plate 1.3 cells thick between grounded plates at different distances
  the field a fiftieth of a cell from either face is that side's own uniform field to 1e-6.
  Cells clear of every conductor read exactly what they did, to the bit (16,124 of 16,384 in
  the test geometry), so a flight that stays two cells from metal does not move. Stored
  exactly, 16 values a continued cell plus two bits a cell, through `GridArrays`, so the
  memory tests see it.

  **Every flight that passes within two cells of a conductor moves**, so the
  solver-behavior version goes to 11. **Not done**: the volume (tricubic) interpolant has
  the same defect and is unchanged; `PlanarMirror`'s own interpolant is unchanged; a cell
  whose free corners are not connected to each other through free arms (a gap narrower than
  a cell) keeps the plain stencil. `FieldNearConductorTests`; `docs/numerics.md`, "The field
  beside a conductor". Mutation-checked: the gradient reading the plain stencil, the
  continuation replaced by the surface's own value, and the builder handing the interpolant
  no continuation each fail the curved-surface and thin-plate tests; the third test, that
  cells clear of metal are unchanged to the bit, is the control and passes under all three.

  **CI and review each found a defect in the first version.** A test of the lens's potential
  surface failed: beside a tube's end the interpolant read 506.6 V and -7.2 V on a surface
  whose range is 0 to 500. At a corner of the metal the row's continuation and the column's
  disagree by as much as either departs from the metal, and their mean belongs to neither
  face; a metal node whose two continuations differ by more than half of what the further
  departs keeps the metal's potential, and the lens reads 0 to 500 to a rounding. And the
  field **stepped between neighboring cells**: each cell worked its stencil out alone, so a
  line reaching a shared metal node from just outside one stencil counted for the neighbor
  only. Measured across every cell face within three cells of the rod: the field stepped by
  5.9 / 1.1 / 0.4 percent of itself at 64 / 128 / 256 intervals and the potential by a
  thousandth of a cell's worth, an energy error at every face crossed beside metal, where
  the plain interpolant was continuous. The continuation is now worked out over the stencil
  and four nodes beyond it, so both cells see every line that reaches a shared node; the
  step is 2e-8 to 6e-8 (the measurement's own resolution) and the accuracy table is
  unchanged. `TheFieldIsContinuousAcrossCellFacesBesideTheSurface` fails with the margin at
  zero. Cells with no metal or cut in their stencil are now passed over before the flood.
  The retained continuation (128 bytes a cell beside metal) is not in the memory statement,
  which its remarks now say.

  **And merging it with the transparent grid found a third.** A grid is flown through, and
  inside its metal the continuation is the outside potential carried on: a ramp where an ion
  inside a grid should find none. On a grid two cells thick in 2 kV/m it stood 0.26 V above
  the grid's potential just inside one face - ten times the thermal energy of an ion in gas -
  and a density that passed the grid at 98 percent passed at 12. A point inside a transparent
  electrode is now read from the nodes as solved, with no continuation
  (`SolvedField2D`'s `withinGrids`); the density test reads 9,835 of 10,000 again, and the
  ion's flight through the grid is 5e-6 from its closed form, where it was 1e-5.

- **A redraw after a voltage edit no longer solves the field again.** The window re-solved on
  every edit, though the field is linear in what is applied. A session now holds what it
  solves (`SolveReuse` in `Einzel.Fields`, `HeldSolves` for the shell) and `ViewportAsync`
  runs inside it: a solve whose mask poses an operator already held - same mesh, same nodes
  fixed, every arm cut at the same fraction - and whose boundary data is, to rounding, a
  combination of held boundary data, is answered by that combination of the held potentials.
  It compares discrete problems and knows nothing of electrodes, so plane, axisymmetric and
  volume solves and every channel of a driven geometry are covered by one rule; a geometry
  edit is an operator not held, and is solved. One solve covers every value of one voltage;
  each further independent voltage costs one solve, once.

  | | redraw with a solve | from held fields |
  | --- | --- | --- |
  | `einzel-lens`, center voltage | 0.7 to 1.0 s | 0.2 s |
  | `parallel-plate-gap-3d`, plate voltage | 1.8 s | 0.15 s |

  On two plates in a grounded box, two solves then answer any pair of voltages to 7e-13 to
  3e-8 V of a fresh solve, and paths drawn through a reused field end within a nanometer of
  a fresh solve's. **Not the same bits**, so: the result says `field.reused`; a combination
  by cancellation (coefficients sixteen times what they add up to) is refused and solved; a
  held solution answers only its own tolerance or looser; and only the redraw is inside the
  cache - results, the regime view, a watched run and every command line solve, so with no
  cache in the flow the solve is the one it replaced, to the bit (asserted). Held solutions
  that are multiples of each other made the least-squares system singular and every reuse
  after them fail, found by the tolerance test: an independent subset is chosen first.
  `SolveReuseTests` (eight) and `RedrawReuseTests` (two). Mutation-checked: no amplification
  limit, the tolerance not asked, the exact-match check on the boundary data removed,
  dependent held solutions all taken, the redraw outside the cache, cut fractions not
  compared (plane and volume) and fixed nodes not compared (volume) each fail a test.
  **Two survive**: fixed nodes not compared in the plane, and cut arms not compared in a
  volume - in every geometry tried a moved conductor also changes what the other check
  reads, so each is a second lock rather than a tested one. **Not done**: the redraw still
  re-extracts the picture's meshes and re-flies the bundle.
  **From review**: a plane field added up from held ones lost its edge conditions - a copy
  of a plane field carries its values alone - so the axis of an axisymmetric lens was
  extrapolated across rather than reflected, and a reused field had a radial component on
  the axis where a fresh one has exactly none. The sum takes the held field's edges;
  `AReusedAxisymmetricFieldKeepsItsAxis` asserts the radial field on the axis is exactly
  zero and fails without them. And the mask each geometry is recognized by was held
  outside the 512 MiB limit; it is counted in it now, and the least recently used geometry
  goes whole when the limit is passed.

- **Two tests that failed Windows CI on unrelated pull requests, and a third found fixing
  them.** Five pull requests merged in one afternoon took eight re-runs, every failure on the
  Windows runner and none in the change under test. Two tests had now failed more than once.

  **The memory measurement's upper bound was too low when the baseline let go of something.**
  `GridArraysTests.AnArrayAllocatedDirectlyIsBoundedAsHeld` read a bound of 1,875,568 bytes
  for a build that had held 1,887,496. The bound's first term starts from the process's
  reading, and the reading is the build's live set less whatever was live at the baseline
  and has died since: the test host let go of about 12 kB between the baseline and the
  build's first array, so the reading was 275 kB under 287 kB of the build's own arrays, and
  an array allocated outside `GridArrays` was then bounded from the short reading. `LiveSet`'s
  remarks stated the assumption - "both ends assume the objects live at the baseline stay
  live" - and a test host does not keep it. The bound's first term is now raised by what the
  baseline is proved to have let go of, the most by which a reading fell under the build's
  own arrays alive at it; once dead is dead, so the most seen holds from then on. The least
  needs nothing: it is only lower. `ALetGoBaselineDoesNotPutTheBoundUnderWhatWasHeld` has the
  build let go of 16 MB the baseline held, so it happens every time: the bound reads
  1,893,632 against 1,887,496 held, and 293,376 with the correction removed.

  **`AnotherThreadsMemoryDoesNotMoveTheInterval` relied on the scheduler**, found on the first
  run of the class after that change: its second thread got 35,720 bytes in across the whole
  build where the test asks for 64 kB before it is about anything. The build now waits for
  that thread to allocate between each of its first six arrays; six runs read 235 to 576 kB.

  **A live-session server start that times out is tried again, twice.** Three minutes was
  not always enough: one start took over three minutes in a class whose other tests took 7
  to 98 seconds, with four test hosts and their children on four cores. A start that timed
  out has had nothing asked of it, so starting again repeats nothing; a server that cannot
  start still fails after three starts, saying how long each waited. Checked by setting the
  timeout to a millisecond: three starts, that message, and no server left running.

  **Not fixed, because it is the runner and not a test**: every test project of the solution
  runs at once on four cores, which is what starved all of these, and twice no test failed
  at all - two test hosts did not connect within 90 seconds. The speed budget for a
  10,000-ion run read 674 s against 300 once, on the same commit that had passed. The fix
  for those is in the workflow (fewer projects at once, or a longer connection timeout) and
  is not made here.

- **CI runs two test projects at a time, and gives a test host five minutes to answer.**
  `dotnet test` on the solution started a test host for every project at once on a four-core
  runner, each running its classes in parallel and starting children of its own; that is
  what starved the tests fixed in the entry above, and twice it failed a run in which no test
  failed ("vstest.console process failed to connect to testhost process after 90 seconds").
  The test step now passes `-m:2`, MSBuild's node count, and sets
  `VSTEST_CONNECTION_TIMEOUT` to 300. What it costs in wall clock is read off the pull
  request's own runs and recorded there, not predicted here. The release workflow's test
  gate ran the same solution-wide command and has the same two settings now (from review).

- **The dual-TIMS cycle with three mobilities, three beams and their own charge.** The
  single-mobility space-charge row was recorded as the worst case, with a mixture left
  unrun. Run: three mobilities five percent apart, 1e9 ions a second between them, mean-field
  space charge, the shipped fill, scan, transfer and second scan (2 h 19 min at 512 x 32).
  Each stores 3.99e6 before the transfer; 3.27e6 / 2.74e6 / 3.54e6 are held after it and
  2.69e6 / 1.80e6 / 2.94e6 elute, **7.44e6 of 1.20e7 where one mobility delivered 6.3e6 of
  1.19e7**. The 4.37e6 lost are on rings 37 to 42, the same rings. **The middle mobility
  loses most** (2.13e6 against 1.24e6 and 1.00e6): it parks between the other two and is
  pushed from both sides. Arrival times move from 3,043 / 3,319 / 3,568 us to 2,773 / 3,197 /
  3,605, so the peaks are 424 and 408 us apart where they were 276 and 249, and their full
  widths go from 193 / 188 / 184 us to 463 / 296 / 477: neighbors about 1.1 widths apart
  where they were 1.45. The uncharged control is the mixture run of the entry above, same
  model with `spaceCharge` removed and the beam a hundredth. One run, one mesh, an
  axisymmetric mean field: recorded in `docs/device-templates.md` as a measure of what charge
  does to this cycle and not as a capacity. A run at 1e8 a second was started and did not get
  past 0.8 ms of its first scan; it has no result.

- **`einzel estimate --snapshots` takes a mixture that has a timeline.** A mixture's run was
  refused recorded instants because it recorded none; since schema 0.18 one walked through a
  sequence does (`SequencedMixtureRun`), and the estimate still refused it. It is billed now,
  and for more than a single population's eight bytes a node: every population is copied at
  the instant and held until its phase ends, when their sum - the copy kept to the end - has
  been made beside them, so an instant is a copy a species and one more
  (`EstimateCommand.SnapshotCopies`). That is the most, reached when every instant falls in
  one phase, and it is **counted from the code and not measured**; the single-population
  figure is the measured one. The test is arithmetic on the grid: three instants on two
  species over 4,225 nodes add 0.2901 MiB against 3 x 3 x 8 x 4,225 bytes, and one copy an
  instant fails it. A mixture with no timeline is still refused, and says that is why.

  **And SPEC said there was no magnetic field, three weeks after one shipped.** R2 of the
  2026-11-14 review read "there is no B field and no velocity-dependent force anywhere"; a
  declared uniform B and the v x B force landed the next day (PR #71, schema 0.15), with a
  closed-form sector example, and neither SPEC nor this file recorded it. The entry now says
  what exists and what is still refused by name - an imported or solved B, a fringe, B with
  space charge or a density, a B that changes over a sequence - and that the amendment it said
  was owed when the work started has not been written.

  **And the test that failed this change's first Linux run is no longer about the runner.**
  `EstimateSpansTests.ADeclaredPilotIsNotCalledAFloor` asks what the estimate says when a
  pilot is flown at the declared resolution, and that pilot is flown only where the declared
  solve is estimated under a second - at a rate measured on the machine as the test runs. An
  idle workstation puts the lens's solve well under; a loaded runner put it over once, the
  pilot was not flown, and the test failed on a branch that does not touch that code. The
  budget is now a test seam (`EstimateCommand.DeclaredPilotSolveBudgetForTest`): the test
  sets it to infinity, and the same model with a budget of zero is the control, not flown and
  reported unknown. With the seam ignored the control fails; with the shipped budget cut to a
  nanosecond, as a machine a billion times slower would see it, the test still passes. The
  Astral test beside it still uses the shipped second, since a machine fast enough to solve
  that volume in under one is not the direction a loaded runner errs in.

- **A shape may be cut out of a volume electrode (schema 0.21).** A plate with a hole in it
  could not be written in a volume solve: a round plate with a round hole was a revolved
  rectangle, a slot was four boxes, and a square plate with a round hole was nothing. Now
  `subtract` on a `solved3d` electrode lists boxes, spheres and cylinders where it has no
  metal.

  **No new primitive, and no change outside the electrode itself.** Every consumer of a
  volume electrode asks it two things, a signed distance and where a segment first enters
  it, and nothing below the validator switches on its shape - so the solver's cut cells, an
  ion's strike, a density's absorber, the overlap check and the drawing all see the hole
  through those two. The distance is the larger of the solid's and each hole's negated:
  exact in sign, and never more than the true distance (in the middle of a bore it reports
  the cutting cylinder's own depth, 1.0 mm where the wall is 1.5 away). The entry walks the
  segment: into the solid, and where that is inside a hole, on to the hole's far end and into
  the solid again. That needs the interval a segment spends in each hole, which is closed
  form for the convex shapes and is why a hole is one of those. With no hole both queries
  take the code they always took, asserted on 2,000 segments.

  | check | result |
  | --- | --- |
  | a slot through a plate against the two plates it leaves, 20,000 segments | met at the same fraction, 0 apart, on the 11,887 that meet metal |
  | the same as meshes, 33 x 33 x 17 | the same 5,106 nodes fixed and 1,020 arms cut, potentials equal to the bit |
  | a bore through a disk against a revolved rectangle, 20,000 segments | 0 apart on 11,376; the two solved fields 0 V apart |
  | potential at the middle of the bore, disk at 100 V | 81.8 V |
  | an ion released between two plates, detector behind the far one | ends on the plate at 5.0000 mm; with a 2 mm bore, reaches the detector at 9.0000 mm |
  | a rod at another potential through a bore | validates; through solid metal, refused as sharing it |

  **Two rules that had to be decided.** An arm lying in the plane of a hole's wall is in
  the metal, however the wall rounds, which is the side a node on a face is given; so the
  hole's interval is taken with the face slack turned round. And a hole written to stop
  exactly on the face it opens through is open there: within a billionth of an arm of a
  hole's mouth counts as in it. The advice in the format page is still to carry a hole past
  the face.

  **A small defect found on the way**: a stage may not move an electrode, and the comparison
  that enforces it did not include how a box is turned or how far an outline is swept, so a
  stage changing a tilt passed. It is one function now, holes included, and both are tested.

  Ten mutations, each failing the test written for it: entry ignoring holes (5 tests),
  the slack not turned round (2), no tolerance at a hole's end (1), distance ignoring holes
  (4), size ignoring holes (1), stopping at a hole's far end without asking the solid (2),
  stages not comparing holes (1) or a box's turn (1), a hole clear of its electrode not
  refused (1), any shape allowed as a hole (1). Removing the hole-count comparison alone
  fails nothing, since two compilations of one document have the same number of holes.

  **Not done**: a hole that is not convex; `subtract` in a cross-section, where a hole in a
  plate is two rectangles or a polygon; and no shipped template or example uses one yet, so
  nothing published moves.

  **From review, a hole that ends exactly on the face it opens through was half open.** The
  first version allowed for a flush mouth on the way in and nowhere else, and two things
  followed. A segment right through such a hole was a strike on the way out: after a hole
  the solid was asked again from the hole's end itself, which is on the solid's own face,
  and any point on a face is "met at once". It is asked from a hair past the end now, and
  metal found at once from there is reported at the end exactly, so a blind hole's floor is
  still where it is to the last bit. And the mesh closed the mouth: on that plane the
  solid's distance and the hole's are both zero, zero counts as inside, and every node of
  the plate's face over the hole was fixed as metal - a sheet across an aperture that ions
  nevertheless flew through, since a strike is a change of sign and there was none. A point
  on a surface is now given a side by rule: metal on the solid's face and on a hole's wall,
  open where the two coincide, and an arm lying in the face is asked the same question. A
  plate with a flush slot, its faces on planes of nodes, meshes to the two plates the slot
  leaves, bit for bit; without the rule the two differ in fixed nodes. **Also from review**:
  the point a coarse level pins an unresolved electrode at was its middle, which for an
  aperture is in the hole, on the beam's axis. It is the deepest metal on a lattice over the
  electrode's box when the middle is not metal (a disk bored through is pinned 0.5 mm inside
  its metal, at (-2.67, -1.78, 0) mm), and the middle otherwise, as before. Four more
  mutations, each failing its test. **Left as it is and said in the format page**: the
  distance `einzel probe` prints near a cut electrode is a lower bound, not the distance to
  the nearest metal.

- **An electrode may be a part read from an STL file (schema 0.22).** Geometry had to be
  typed: five volume primitives and nothing else, recorded as a gap since the first review
  and the first thing a SIMION user looks for. `"shape": "mesh"` on a `solved3d` electrode
  names an STL file, text or binary, and the electrode is the solid its triangles enclose.

  **Still only the two queries.** `TriangleMesh` answers a signed distance and a first
  entry, as every typed shape does, and nothing downstream changed: the solver's cut cells,
  an ion's strike, a density's absorber, the overlap check, a hole cut by `subtract` and the
  drawing all work through them. The distance is the true distance to the nearest triangle,
  found through a tree of boxes; the entry is the first triangle a segment crosses; inside
  is a count of how many times a ray crosses the surface. Neither query allocates.

  | check | result |
  | --- | --- |
  | signed distance of a box of twelve triangles against the box's own, 20,000 points | within 4.4e-16 |
  | first entry of the same, 20,000 segments | within 1.1e-16 on the 8,182 that enter |
  | a faceted sphere's distance against the sphere's, 8 / 16 / 32 bands | within 3.73e-2 / 9.55e-3 / 2.40e-3 of the radius: fourfold a halving, the sag of a chord, and never outside |
  | the corpus's plate example with one plate read from a file | 0.9105714200943 us against 0.9105714200835 typed, 1.2e-11 |
  | a solve round a faceted sphere against the true sphere, 100 V | within 1.96 / 0.35 / 0.10 V at 224 / 960 / 3,968 triangles, 0.2 s each |
  | text and binary files of one box | the same surface |

  **Three things the format decides.** The file's unit is required (`fileUnit`), because an
  STL file has none and a part read in the wrong one is a thousand times the wrong size -
  the same refusal a bare `{"energy": 4000}` gets. The surface must be closed, every edge
  shared by exactly two triangles, because an open one has no inside; it is refused with
  the number of open edges. And the file is one of the run's inputs: it is hashed into the
  manifest, and `einzel verify` reports a result as drift once the part has changed.

  **A ray through a corner counts wrong, so two are asked.** Inside is the parity of a
  ray's crossings, and a ray that leaves through an edge or a corner meets several
  triangles at one place. Two rays in directions no mesh is aligned with are asked, and a
  third where they disagree. The first set of tests passed with one ray; a test that backs
  points off from every corner, edge and face middle of a box along the first ray's own
  direction fails with one and passes with the vote.

  **Where the model's folder comes from.** A file is named relative to the model, and the
  validator compiles electrodes five calls below where it is told the model's folder. It is
  held for the length of a validation on the thread making it, not passed through every
  function between. Parsed surfaces are kept by file, unit, length and date, since a staged
  or swept model compiles its electrodes many times.

  Nine mutations, each failing its test: no inside (4 tests), the unit ignored (1), open
  edges not counted (1), one ray only (1), the offset ignored (2), an open surface accepted
  (1), a stage moving a mesh not refused (1), the file not recorded (1).

  **Also corrected**: `docs/coming-from-simion.md` still said there was no transparent
  grid, no subtraction and no import, after the first two had shipped.

  **Not done**: rotating or scaling a part; STEP or any other CAD format; a mesh in a
  cross-section; the thinnest feature of a mesh, which is taken as its bounding box's
  smallest half-extent and so is too generous for a thin limb of a large part; and a mesh's
  memory is not in the solve's memory statement (72 bytes a triangle and its tree).

  **From review, five things, the first two of which gave a different geometry from the one
  written.** A segment passing beside a part's face within the caller's slack, without
  crossing it, missed the part: the slack was applied to the segment's start alone, where a
  box or a cylinder grows by it along the whole segment. A face a rounding off a plane of
  mesh nodes is the ordinary case for a file of single-precision corners, so which side the
  rounding fell decided whether an arm in that plane was cut. A triangle not crossed is now
  asked where the segment first comes within the slack of it: nearly all are turned away by
  their plane, and for the rest the distance along the segment is convex, so its least value
  and the first place it falls to the slack are found by narrowing. A segment half a
  micrometer over a one-meter box's face, with a micrometer allowed, meets it a third of the
  way along, where it comes over the edge; two micrometers over, it does not. And **a tilt on
  a mesh validated and was solved unturned**, while `file`, `fileUnit` and the offsets were
  accepted on a typed shape and dropped - a stray `file` there was also hashed as a run
  input. Both are refused at the key. The surface cache was keyed by a file's length and
  date, which a re-export of the same triangle count within the file system's clock tick
  shares, and it kept every version it had ever read; the file is now hashed each time
  (milliseconds) and one surface is held a file and unit, rebuilt when the bytes differ. A
  model's folder given relative to the working directory was an exception out of `Validate`;
  it resolves as a gas field's does. And the two places that compile a model a second time
  from text already validated (`einzel run`, `einzel results`) took the result as certain,
  which a part rewritten in between makes false: a failure there is reported as the model's
  errors, and `results` holds the files to the hashes in the run's manifest before it
  computes its other figures. Six mutations each fail their test; the last item has none,
  since it needs a file rewritten between two lines of one command.

- **A rectangular drive's edges are landed on.** A square wave jumps twice a cycle, and the
  integrators stepped across the jumps: a step with an edge inside it has no accurate answer
  at any length, so it was refused and retried shorter until one happened to end on one side.
  Measured on a flight that is arithmetic - an ion from rest in a uniform field that is square
  in time, a parabola between edges - over 200 cycles at a tolerance of 1e-9:

  | duty | steps accepted, refused, before | error before | after | error after |
  | --- | --- | --- | --- | --- |
  | 0.5 | 14,086 and 13,975 | 2.2e-5 | 4,003 and 0 | 5e-14 |
  | 0.3 | 9,280 and 10,466 | 9.7e-7 | 4,003 and 0 | 2e-14 |
  | 0.6115 | 9,830 and 10,852 | 1.4e-6 | 4,202 and 0 | 2e-15 |

  `RfWaveform.NextEdgeAfter` gives the next jump (none for a sinusoid or a Fourier series),
  and the oscillating uniform field, the ideal RF quadrupole and a solved driven geometry
  report it through `NextSwitchAfter`, the solved one at the phase each tap reads its
  generator at. Both integrators already cut a step to a switch and ask the level ending
  there, from the sequence-boundary work, so nothing else was needed in principle.

  **Two things were needed in practice, both found by the test failing.** Reporting the edges
  alone left 321 refused steps of the 13,975. A time the integrator landed on is handed back
  to the field, and the phase worked out from it is the edge's to a rounding and not to the
  bit, so a step that began on an edge was sometimes told the level that had just ended: a
  phase within 1e-9 of a cycle of an edge is now on it, with whichever level was asked for.
  And steps of a twentieth of a period from one edge end a rounding short of the next, so the
  step before an edge ended beside it without being told and the sliver after was a step of
  its own: a step that would end within a billionth of its length of a switch is stretched
  onto it, in both integrators.

  **What moved**: nothing published. No shipped template or example declares a rectangular
  drive. The square-wave cut-off test still brackets 0.710 to 0.715 against the published
  0.712, the asymmetric-duty working point still reads 0.2643, and the 80-term Fourier
  series, which does not jump and reports no edge, is untouched. Any stored result of a model
  with a rectangular drive takes different steps, so the solver-behavior version goes to 12.
  And the stretch applies to every switch, so a sequenced flight whose step happened to end a
  rounding short of a stage boundary moves within its tolerance; the 429 transport tests and
  497 field tests pass unchanged.

  **One reader of `NextSwitchAfter` was using it as a proxy.** `einzel probe` and `render
  surface` decided a field was sequenced or ramped by asking whether it reported a switch,
  which a rectangular drive now does; a cycle-mean surface of one would have been told its
  mean depends on the instant. It asks whether holding the field at an operating point gives
  back a different field, which is the question.

  `RectangularEdgeTests` (the flights, the edge schedule, the level on an edge whichever way
  the phase rounds), a packet test in `PacketSwitchLandingTests`, and a solved-field test in
  `HeldAndEdgeLimitTests`. Seven mutations each fail their test: no edge reported, no stretch
  (single ion and packet separately), no tolerance on an edge, an edge a rounding ahead not
  passed over, the tap's phase ignored, and a solved field reporting none. **Not done**: a
  diffusive run does not read edges (it averages over the cycle); and the digital-drive
  results in `docs/validation.md` were re-read from the tests' printed output, not re-derived.

- **The two mirror templates' end cap is the edge, and no longer a plate lying in it.**
  `planar-mirror-pair` and `astral-mirror` wrote their cap as a rectangle of no thickness in
  the grounded left edge of the solve, in the same expression as the edge. It held the edge's
  nodes only because the two agreed to the bit, the engine said so on every run
  (`mesh.node-on-shared-face`, on the declared solve and again on the mesh companion), and a
  cap 1e-7 of the domain outside the edge is not in the solve at all: transmission 1 to 0. It
  was recorded as bit-identical to fix and waiting on its own change. This is that change: the
  cap is an edge profile on the left edge holding the cap potential.

  **Bit-identical, measured through the command line.** `einzel run --json` on each template
  before and after, compared field by field: every number equal - flight time
  27.96764383083119 us and 21.995140970242524 us, intervals and evidence included - and the
  only difference the two warnings gone from each. The memo's analyzer and the Astral's
  cross-section no longer carry a qualified mark on every figure.

  **The picture needed one change.** A board is drawn in up to ninety-six pieces so a
  potential ramp reads as a ramp, and the cap, now a board, came out as ninety-six sheets of
  one color where it had been one. A stretch between two breaks whose ends hold the same
  potential is flat, the profile being linear between breaks, and is drawn as one piece: the
  cap, and the grounded stretch of each mirror board. Stills of the templates are unchanged in
  what they show.

  `SharedFaceCorpusTests` pins fifteen elements where it pinned seventeen, and
  `AMirrorCapIsTheEdgeAndNotAPlateLyingInIt` holds both templates to an edge profile with no
  finding, rebuilds the old plate to show it is the same flight to the bit on the edge, and
  keeps the reason on record: transmission 1 with the plate just inside the edge and 0 just
  outside. The render test of a sheet in a grounded edge builds its own sheet now. Reverting
  a template fails the corpus test; drawing a flat stretch in pieces again fails two viewport
  tests (192 caps where 2 are expected). Not done: the other fifteen, which need geometry
  moved by a fraction of a cell and their numbers re-measured.

  **From review, the vector section lost its only metal.** `einzel render section` traces a
  conductor from its signed distance, and a printed board has none: it is the edge of its
  solve. While the cap was a plate it was the one conductor a mirror's section drew, so with
  the cap an edge profile the figure had no metal in it and gained
  `render.plane-misses-conductors`, three declared and none cut. A board is now drawn in a
  section as the line it is, along the whole edge it is on and on both sides of the axis of
  an axisymmetric solve, and counted as cut. Both mirror sections draw three conductors - the
  cap down the left edge and a board along the top and the bottom - where they drew one, and
  the boards had never been in the figure at all. And the flatness test added here asked a
  stretch's two ends, where a profile with two knots at one place steps and answers with the
  value before the step: a stretch ramping away from a step read as flat and was drawn as one
  sheet at its mean. It asks the middle and the far end. `AMirrorOfBoardsIsDrawnWithItsBoards`
  and `AStretchRampingFromAStepIsDrawnAsARamp`; each fails with its fix reverted.

- **A sensitivity campaign returns what its solves said of themselves.** `SensitivityFields`
  (FLD-1) solved the nominal geometry and two perturbed ones a channel, and every one of
  those solves was written `var (potential, _) = PoissonSolver2D.Solve(...)`: the report was
  dropped at the solve, so a derivative differenced from fields that had stopped short of
  their tolerance, or whose geometry sat on a face the mesh rounds, read as cleanly as any
  other. It also never asked the mesh anything, because it called the solver directly and the
  mesh's findings are added by the builder. Recorded as open by the maximum-principle work and
  again by the node-plane work; the same shape as `FieldAssembly.Build` once discarding its
  report.

  `GeometryBuilder.SolvePotential` solves a declared geometry for its potential alone and
  returns the report a field built from it would carry, mesh findings included, so the
  campaign has no shorter spelling that leaves them behind. `SolveAt` returns the report as a
  third value, `Build` returns the campaign's warnings beside the fields, and a
  `LinearityCheck` carries those of its re-solved draws. Once a code, from the first solve
  that earned it and saying which, since a campaign is many solves of nearly one geometry; a
  solve that did not converge is `field.not-converged`, a validity violation, as a run writes
  it. The potentials are the same to the bit: the same solver call with the same arguments,
  and the 57 existing sweep tests pass unchanged.

  `WhatTheSolvesSaidOfThemselvesIsReturned`: the tests' model is clean; with its grounded
  plate holding five volts in the grounded edge it returns `mesh.node-on-shared-face`, from
  the campaign and from the check; at a tolerance of 1e-17 it returns `field.not-converged`
  (2.8e-16 after 400 cycles). Four mutations each fail it: mesh findings left off the report,
  the nominal solve's report dropped, an unconverged solve not said, the check's warnings
  dropped. **Not done**: nothing above `Einzel.Sweeps` calls a sensitivity campaign yet, so
  no command prints these; and `PlanarMirror.Build` and `BasisFieldSet` still keep reports
  nothing reads.

- **The 3-D field beside a conductor is measured, and is as wrong as the plane's was.** The
  plane fix recorded the volume interpolant as having "the same kink", unchanged and
  unmeasured. Measured now, on a geometry whose field is exact: a 5 mm sphere at 1000 V
  inside a grounded block with a concentric 16 mm spherical cavity (a hole, which the
  format gained with `subtract`), so the field is radial and goes as one over the radius
  squared. Worst error of the interpolated field over 2,000 directions at 32 / 64 / 128
  intervals: a tenth of a cell from the surface **56.6 / 55.9 / 55.4 percent**, half a cell
  23.5 / 24.7 / 25.3, one cell 16.4 / 14.3 / 13.1, a cell and a half 3.6 / 3.5 / 3.8; two
  cells out 3.0 / 0.88 / 0.37 and four cells out 2.1 / 0.77 / 0.22. The band is a cell and
  a half wide at every mesh and the error inside it does not fall; outside it the field
  converges. That is the plane's table before its fix, almost number for number.

  `FieldNearConductor3DTests` holds it both ways: the far field must fall by more than half
  a refinement and be under half a percent at 128 intervals, which is the control that says
  the near-surface error is the stencil and not the solve (a field made one percent too
  strong fails it, 3.16 then 1.78 percent at four cells); and the near-surface error must
  still be there at every mesh, **so the test fails on the day the volume interpolant is
  fixed** and is replaced then by the bound the fix reaches. Nothing in the engine changed
  and no number moves.

  **Not fixed here, and why it is not a port of the plane's fix.** That one stores a
  continued stencil for every cell beside metal, sixteen values. In a volume it is
  sixty-four, half a kilobyte a cell, and a volume mesh is mostly surface. Counted on the
  shipped volume templates (once, by a throwaway probe; no test holds it), the cells with a
  free corner and metal or a cut arm in their stencil are 64.6 percent of the Astral's,
  44.6 and 20.9 percent of the linear ion trap's trap and detector solves, 41.8 percent of
  the C-trap's and 38.1 of the segmented quadrupole's. Stored for every such cell with a
  whole stencil that is **244, 186, 73, 144 and 150 bytes a node** - 261 MiB on the Astral,
  whose solved field is 9 MiB and whose solve peaks near 150 bytes a node. So it cannot be
  held the plane's way: it has to be worked out as an ion reaches a cell, or held far more
  compactly, and that is to be settled first - along with what the plane's
  review found: one continued value for a metal node whichever neighboring cell asks, the
  metal's own potential at a corner, and the nodes as solved inside a grid an ion flies
  through. It is the next piece of numerical work. SPEC.md, R0 list; `docs/numerics.md`,
  "The field beside a conductor".

- **A memory case that runs out of time says where it had got to.** Main's Windows run for
  the mirror-cap merge failed on one case of `DiffusiveMemoryTests`: two mobilities with
  their own charge at 256 intervals, which takes 13 to 17 seconds on that runner, was
  stopped at its ten-minute limit. The same commit had passed as a pull request and the
  merges before and after it passed. **The cause is not found**, and what was ruled out is
  short: the runner was not frozen (other tests kept finishing through those ten minutes);
  a measurement forced to collect at every one of its 8,066 readings, the most it can do,
  takes 29 seconds here against 13, so no slow path of the measurement reaches ten
  minutes; and forty repeats of the case on a workstation took 15 or 16 seconds each. The
  log held the line saying the case had begun and nothing else, so it could not be said
  whether the engine's run or the measurement around it had stopped, or whether it was
  working or waiting.

  So a case still running after thirty seconds now has a line written for it then and
  every thirty seconds after: whether it is being built unmeasured or under the
  measurement, how long it has run, how much processor time it has used, how many steps,
  grid arrays and forced collections that stage has seen, how long ago the measuring
  thread last did any of those, and whether it was going into a collection. A case stopped
  for running out of time fails with the last four of those lines, each with how long
  before the stop it was read, and with the processor time the whole child had used. The
  lines are written by a second thread from counters the measuring thread keeps in static
  fields (`LiveSigns`), because a line written by the measuring thread would be allocated
  by it and so be in the reading. If every thread of the child has stopped, as inside a
  collection, the lines stop too, and the age of the last one says so. A case that
  finishes inside thirty seconds, which on CI is all but the ramped bores, writes nothing.

  `ChildProtocolTests.ACaseOutOfTimeSaysWhereItHadGotTo` stops three stuck builds: one
  asleep the first time it is built (unmeasured stage, 0.02 s of processor time), one
  spinning there (3.02 s of 3), and one that returns at once unmeasured and, measured,
  allocates three grid arrays and sleeps (measured stage, exactly three arrays, silent
  since). `SayingWhereACaseHasGotToMovesNoReading` measures one solve told to say every
  thirty seconds and again every five milliseconds: 21 lines were written during its
  measurement, and the least, the bound and the build's own arrays alive came out the same
  to the byte (37,266,192, 37,270,184 and 37,266,192), with 1,792 bytes the most another
  thread allocated between two readings against the 65,536 the verdict allows. Seven
  mutations each fail the first test, and two of them the second: no line written, the
  lines left out of the failure, the measured stage not named, processor time reported as
  none, grid arrays not counted, the silence not timed, and the age of a line written as
  the time it was read. The 150 memory, protocol and measurement tests of the two projects that measure pass. No
  engine code changed. **Not done**: a stack of the stuck thread, which a second thread
  of the same process cannot take; and nothing here would have prevented the stall.

- **The 3-D field beside a conductor converges, and each point inside the metal has one value.**
  #127 measured the volume interpolant wrong by tens of percent within a cell and a half of
  metal at every mesh, and recorded why the plane's fix could not be ported: a continued
  stencil for every cell beside metal is 73 to 244 bytes a node on the shipped volume
  templates. `ConductorExtension3D` gives each node inside the metal one value instead - the
  potential outside carried on to it along the grid lines through it - and the tricubic
  interpolant reads its sixty-four nodes as solved or as given. Worst error of the field
  over 2,000 directions round a sphere in a concentric cavity, whose field is exact:

  | from the surface | 32 / 64 / 128 intervals, before | after |
  | --- | --- | --- |
  | 0.1 cell | 56.6 / 55.9 / 55.4 % | 6.4 / 2.3 / 0.71 % |
  | 0.5 cell | 23.5 / 24.7 / 25.3 % | 4.7 / 1.1 / 0.32 % |
  | 1 cell | 16.4 / 14.3 / 13.1 % | 3.5 / 0.94 / 0.29 % |
  | 4 cells | 2.1 / 0.77 / 0.22 % | 2.1 / 0.77 / 0.22 % |

  **It keeps 1.8 to 6.6 bytes a node on the shipped volume templates**, eight for each node
  given a value and under one of bookkeeping, billed at 8.7 by the memory statement
  (`SolveMemoryModel.VolumeRetainedPerChannel`; `CutArmAllowanceTests` measures every
  template against it). A read beside metal costs what a read anywhere does.

  **Three designs, and the first two were wrong in ways worth keeping.**
  - *Per cell, as the plane does it.* Accurate, and discontinuous: at the rim of a plate under
    a cell thick, the cell under the plate and the cell beside the rim gave a shared node
    different values, and the potential stepped by 0.195 of the field times a cell across
    the face between them. A stricter rule for which side a cell is on moved the step and
    put the field beside the sphere 41 to 55 percent out. Round a rim the two sides are one
    space, so no such rule can be continuous.
  - *Per node.* One value a node is read alike by every cell, so there is nothing to step:
    at most 5e-7 of the field and 2e-7 of a cell's worth of potential across a cell face
    beside a sphere, a cube, a rod's end, a thick plate and a thin plate's rim, which is the
    resolution of the measurement. A node that really has two values - inside a plate a cell
    or two thick, across one thinner than a cell, on the surface for one side and behind it
    for the other - is found by asking whether the free nodes its lines start from are
    joined through free space within two nodes of it, and a cell reads it from the side its
    own corners are joined to. Exact to a part in a million on both sides of plates 0.3, 0.5,
    1, 1.3, 2 and 6 cells thick.
  - *Per node, with a face on a plane of nodes as a surface.* Every test geometry had been
    put off the node planes on purpose, so the case a model in round numbers produces was
    untested, and there the field a fiftieth of a cell from a plate was 46 percent out
    (-41,097 V/m against -76,190): an arm that ends on a surface cuts no link, and lines
    started from cut links only. Noticed because a memory test read a second channel at
    exactly 8.00 bytes a node - no continuation at all. Then a mesh that cuts no link
    anywhere was still given none, caught on writing that down as a fact about the fix.
    Cross-sections do not have this gap: the plane's carry pass reads surface nodes.

  **Two constants differ from the plane's, both by measurement.** A surface nearer than a
  quarter of a cell to its last free node leaves that node out (a half in the plane; a
  quarter is better at every mesh, a tenth no better again). And a node whose lines disagree
  by more than a fifth of what they depart from the metal keeps the metal's potential (a
  half in the plane): at a half the interpolant stood 1.9 percent above a rod's potential
  beside the rim of its end and 1.1 beside a cube's edges; at a fifth 0.05 and 0.15; at a
  tenth, nodes beside a sphere eight cells in radius are taken for corners and the field
  there is 36 percent out.

  **One pass was deleted because a mutation survived.** Removing the pass that filled deeper
  nodes from their neighbors failed nothing. Measured with both passes, either, and neither:
  0.712 / 0.713 / 0.844 / 18.2 percent a tenth of a cell out at 128 intervals. The pass
  after it, the mean of the lines that reach a node soonest carried on straight, has the
  same cancellation over the three axes, so the neighbors pass is gone and what is left is
  tested.

  **What moved in the shipped models: almost nothing**, compared test by test against
  `main` over all 246 device-template tests. The C-trap's driven focus at phase zero, 16.01
  to 16.17 mm (so the drive moves the focus 1.25x and the phase 1.26x, where it read 1.26
  and 1.25), its driven arrival spread 339.97 to 339.95 ns, and where the segmented
  quadrupole loses its ion above cut-off, z = 38.7 to 38.9 mm. Every Astral, linear-ion-trap
  and plate figure printed is the same: their ions stay more than two cells from metal. The
  solver-behavior version goes to 13 all the same.

  **Stated limits.** A cell a sub-cell conductor passes through has corners on both sides
  and is read as solved; the cells against a domain face keep the interpolant's edge rule;
  inside an ideal grid the nodes are read as solved, as in the plane. Inside solid metal,
  within a cell of the surface, the interpolant now reads the continuation - 133 V in a
  100 V sphere - where it used to read the electrode: no ion is there, the
  `probe.inside-conductor` warning and its documentation now say so, and the test that
  asserted a one-percent overshoot outside the surface asserts none. On the Astral at its
  shipped 4 mm cell 29 percent of nodes have two sides, since its stripes are thinner than
  a cell; cells that hold one are worked out on first read (about 3 microseconds) and kept
  4,096 to a thread. By the geometry, and not measured, none of them is where the beam
  flies: it is mid-gap, more than two nodes from a stripe.

  `FieldNearConductor3DTests`, twenty-two cases: the convergence table with its far-field
  control, continuity across cell faces on the sphere and on five bodies with a bound on
  how far the interpolant may stand above what is applied, eight plates, a driven volume
  held to the static one and to the exact field, cells clear of metal unchanged to the bit,
  the answer independent of what a thread has kept, no allocation on reading, and an ideal
  grid. **Twenty mutations, each failing a test**: no continuation from the static or the
  driven builder, no soonest-lines rule, deeper nodes left at the metal's potential, no
  joined check, the corner line at a half and off, the near-surface line at a half,
  unweighted lines, the continuation read inside a grid, a kept cell found without its key
  or keyed without its field, two-sided cells read as one-sided, a side taken as the node's
  own, a free node across a thin conductor not found, values kept one node from free space
  only, a face on a node plane not a surface (three ways), and no continuation for a mesh
  that cuts no link. Two tests had to be strengthened first: the ideal-grid test asked only
  in cells with no free corner, and no plate was thinner than a cell.

  **Not done**: the plane's continuation still works cell by cell, and whether it steps at
  the end of a thin plate as the volume's first version did is not measured. The corner
  rule compares values, so a driven field's continuation is the sum of its channels' and
  not exactly the continuation of the sum.

  **And a memory test failed because of what a thread keeps.**
  `GridArraysTests.AnotherThreadsMemoryDoesNotMoveTheInterval` failed in three full
  field-test runs and passed alone, and was first put down to load. It was this change: a
  thread that reads a field beside a thin conductor keeps two megabytes of worked-out cells,
  a pool thread retiring during a later measurement takes them with it, and the process
  then read 15,685,552 bytes for a build that held 17,314,080. The measurement was right -
  its interval was 17,314,080 to 17,314,968 - and the test's precondition was not: it
  required the process's reading to be disturbed upward, where the property it tests is
  that the interval holds whichever way the reading is off. It asks for a disturbance of
  either sign now, and passed three full runs. What a thread keeps is not in the memory
  statement, which its remarks say.
  `docs/numerics.md`, "The same in a volume, held by the node"; `docs/lessons.md`.

  **A review of the pull request found a step at an ideal grid's faces, and fixing it found
  the same step in cross-sections, where it had shipped.** Inside a transparent electrode
  the volume field read the nodes as solved - copied from the cross-section's rule - while
  outside it read the continuation. Each is a reasonable reading of its own region and they
  differ where they meet: measured on a grid between two gaps of different field, the
  potential just inside a face stood **0.1875 of the gap's field times a cell** from the
  potential just outside it when the face lay half way between two planes of nodes (9.1 V
  and 6.6 V at the two faces of a 1000 V grid), 0.09 to 0.18 at other placements, and
  nothing with the face on a plane of nodes. An ion crossing the face takes that as energy
  with no force behind it, and the two faces do not cancel when their fields differ. The
  same numbers to the digit in a cross-section, on `main` since the plane's continuation
  (#116): through `einzel run`, an ion through the grid of a time-of-flight source arrived
  **1.30e-3, 1.37e-3 and 7.7e-4 early** with the grid's near face 0.4, 0.5 and 0.8 of a cell
  past a line of nodes. Both grid tests, the plane's and the volume's, had their faces on
  lines of nodes.

  The inside of a conductor is at the conductor's potential, so that is what is read now,
  in both dimensions: the potential of the node deepest inside the grid, and no field. That
  took the steps to rounding in a uniform field - and left **0.19 V of 1000** at the far
  face of a grid three cells from a corner of it, found by a test built to exercise
  something else: where the field beside a grid is not uniform the interpolant outside
  does not land on the grid's potential exactly, and its error there is a smaller step of
  the same kind. So the join is made exact. Within a quarter of a cell of a face the
  potential is the grid's plus the interpolant's error at the nearest point of the face,
  faded smoothly to nothing with depth, and the field there is the slope of that potential
  by central differences. Only the error is faded, never the outside potential carried on,
  so nothing of the field outside reaches into the grid: the 0.26 V ramp that reading the
  continuation inside once put in front of a density does not come back.

  | a grid's near face, in cells past a line of nodes | flight against the closed form, before | after |
  | --- | --- | --- |
  | 0 (on the line) | -5.2e-6 | 1.7e-9 |
  | 0.4 | -1.30e-3 | 2.5e-11 |
  | 0.5 | -1.37e-3 | 1.1e-9 |
  | 0.8 | -7.7e-4 | 1.1e-9 |

  **Where it is not done, and why that is the continuous choice.** A cell a grid thinner
  than a cell passes through reads the nodes as solved outside the grid, so it reads them
  inside too: 990 V in a 1000 V grid three tenths of a cell thick, wrong on both sides of
  both faces, and no step. Reading the grid's potential there would put ten volts of step
  at each face. A grid that holds no node has no potential to be read as. Which cells keep
  to one side is asked of the continuation: `ConductorExtension3D.KeepsToOneSide` (a cell
  wholly in metal, or one with a continued stencil and no cut arm between two of its free
  corners) and `ConductorExtension.Has` in the plane, whose cells already keep the plain
  stencil where their free corners are not joined.

  **The second finding: a plate one cell thick, alone, got no continuation.** The volume
  continuation returned early when it had counted no node to give a value and no free node
  with two sides. A plate exactly one cell thick with both faces on planes of nodes has
  neither - each of its two layers is on a surface from one side and inside the metal from
  the other - and that is found by the pass the early return came before. The suite had
  that plate, with a far plate off the planes beside it whose nodes made the count nonzero.
  The early return is gone; with the plate alone between the domain's grounded faces the
  field a fiftieth of a cell from it is the gap's own to a part in a million.

  **And a third, found by looking for something else: a cross-section that cuts no link
  got no continuation either.** The flight through a grid on the lines of nodes stayed
  5.2e-6 from its closed form where the grids off the lines had gone to 1e-9. That model
  is written in round numbers on a round mesh, so every face is on a line of nodes and no
  stencil arm is cut - and the plane's continuation was built only where some link was
  cut. The volume had this gap and it was fixed earlier in this change; the plane's was
  assumed fine because its lines are carried on from surface nodes, which they are, once
  it is built at all. The field a fiftieth of a cell from a plate on the lines was -41,097
  V/m against -76,190, **46 percent out**, in every cross-section model with no face
  between lines. One line: an empty set of cut links in place of an early return. Every
  line the 251 device-template tests print is the same as before it, timings apart, and
  the example corpus passes: no shipped template was such a mesh. Whether any example
  moved inside its tolerance was not measured.

  **It was not what held the flight at 5.2e-6, which did not move.** A number that stays
  the same to three figures across a fix meant to move it is saying the fix is not in its
  path. The cell just inside the grid's face was still being read as a cubic through the
  kink: whether a cell is wholly inside a grid was asked of the grid's outline at the
  cell's corners, exactly, and that mesh's forty-fourth node is at 0.009999999999999998
  where the face was written at 0.01. The mask had fixed the node as the grid's with a
  billionth of a cell to spare; the question had none. With the mask's slack the flight is
  1.7e-9 from the closed form. The field test of a face on a line of nodes had passed
  throughout, on a mesh from zero whose nodes are exact, and the flight test's tolerance
  of 5e-5 had let 5.2e-6 through; it is 1e-7 now, and
  `AGridWrittenOnALineOfNodesIsTheGridsFromThatLineOn` uses the mesh that rounds. The
  volume asks the mask's own fixed nodes and never had the question. The density test's
  figure moves with all this: 9,992 of 10,000 ions through the grid where it was 9,835.

  **The Linux failure was a test of the runner.** `SayingWhereACaseHasGotToMovesNoReading`
  (from #128) asserted that what a second thread allocated between two readings, while
  writing a line every five milliseconds, stayed under a quarter of what the memory
  verdicts allow. That is a line's cost times how many lines fit between two readings,
  which is how slow the machine is: 1,792 bytes on a workstation that wrote 21 lines
  through the measurement, 17,024 on a runner that wrote 211, over the 16,384 allowed, with
  every reading of the build the same to the byte. It asserts the cost of a line now - 449
  to 451 bytes here in three runs and 445 on the runner's own numbers, against 4,096 - and
  a line comes once in thirty seconds as shipped.

  `ThroughAnIdealGridThePotentialHasNoStep` (six placements) and
  `WhereAGridPassesThroughItsCellsThereIsNoStepEither` in `FieldNearConductor3DTests` and
  `FieldNearConductorTests`; `AFaceOnALineOfNodesIsContinuedFrom` (five) in the latter; a
  ninth plate in the volume's thin-plate test; `AnIonThroughAGridArrivesOnTimeWhereverItsFacesLie`
  (four, to 1e-7) in `TransparentGridTests`. **Seventeen mutations, each failing a test**
  (the seventeenth is the corners asked exactly again, which fails the rounding test), eight a
  dimension where both have the code: a grid never read as its own potential (six tests
  fail), the inside not joined to the outside (the corner test), no field where it is
  joined (the same), the outside potential faded in place of its error at the face (five),
  a cell a thin grid passes through read as the grid (one), only a cell wholly in metal
  read as the grid (three), a cell wholly in metal read from the nodes (five), and in the
  volume the early return put back (the lone plate), in the plane the early return for a
  mesh that cuts no link (four).
  `docs/numerics.md`, "Inside an ideal grid"; `docs/lessons.md`, "Two readings of one
  potential meet in a step unless they agree where they meet" and "A count taken before the
  pass that finds the thing counts nothing".

- **The plane's field beside a thin conductor stepped, as the volume's first version had; it
  is held by the node now too.** The volume work above ended "the plane's continuation still
  works cell by cell, and whether it steps at the end of a thin plate as the volume's first
  version did is not measured". Measured, on plates between 0.3 and 2.3 cells thick and a
  square, in a grounded box, comparing the potential read on either side of every cell face
  within three cells of the metal:

  | body | potential step, of nominal field times a cell, before | after |
  | --- | --- | --- |
  | plate 0.3 cells thick | 5.5e-2 | 2.9e-7 |
  | plate 0.5 | 5.2e-2 | 3.0e-7 |
  | plate 1.3 | 1.7e-2 | 2.7e-7 |
  | plate 2.3 | 4.2e-2 | 2.6e-7 |
  | plate one cell thick, on lines of nodes | 4.9e-2 | 3.3e-7 |
  | plate two cells thick, on lines of nodes | 3.2e-3 | 3.0e-7 |
  | square | 2.8e-7 | 2.8e-7 |

  So **5.5 V beside a 1000 V plate**, with the field stepping by 0.2 to 0.4 of nominal at the
  same faces, in every cross-section with a plate under about three cells thick since the
  plane's continuation went in (#116): ring stacks, slit jaws, a mirror's thin electrodes.
  The steps were not at the plate. They were five cells from its end: each cell worked out
  its own stencil inside a window of ten nodes, a cell whose window reached round the end
  took the nodes across the plate as its own side's and its neighbor continued them. The
  square shows no step because nothing is across it. The after column is the resolution of
  the measurement, the two readings being 2e-7 of a cell apart.

  **`ConductorExtension` is now the volume's design in the plane**: each node inside the
  metal within two nodes of free space has one value, the potential outside carried on to
  it along the grid lines through it; a node with two sides (inside a plate a cell or two
  thick, across one thinner than a cell, on a surface for one side and behind it for the
  other) is found by asking whether the free nodes its lines start from are joined through
  free space within two nodes of it, and a cell reads it from the side its own corners are
  joined to, worked out on first read and kept by the thread; a face on a line of nodes is
  a surface at the node. It keeps eight bytes for each node given a value where it kept
  128 for each cell beside metal, and the cut links packed where some node has two sides.

  **The rod is more accurate at every mesh**, worst over 720 rays at 64 / 128 / 256
  intervals: a tenth of a cell out 1.1 / 0.30 / 0.16 percent where it was 6.2 / 1.5 / 0.39,
  one cell out 0.35 / 0.10 / 0.03 where it was 1.1 / 0.24 / 0.05; two cells out and
  beyond, unchanged. Over the rays together a tenth of a cell out, 0.55 / 0.15 / 0.046
  percent. The worst rays are the four where the rod's surface runs along a line of nodes,
  its radius being a whole number of cells, and there the error stops falling near a tenth
  of a percent: stated, not fixed.

  **Two of the volume's constants were tried in the plane and one was not kept.**
  - *The surface too near a node.* The volume leaves a free node out of its line when the
    surface is within a quarter of a cell of it; the plane had said a half. On the rod a
    quarter is better by an eighth of the RMS error a tenth of a cell out and no better at
    the worst ray. Then a scan of the potential in the free space of a three-tube lens read
    **513 V beside the 500 V tube** at twelve cells to the bore's radius and 504 V at
    twenty-four, a cell and a half from the grounded wall the tube runs out to. The
    potential steps at that corner, the solve's error beside it is large, and a line
    through a node 0.4 of a cell from the surface multiplies it fivefold. At a half both
    meshes read 500.0 V. The plane keeps a half. The per-cell version on `main` read 502.9
    and 505.5 V there, so the new test fails on `main` as well. Whether the volume
    overshoots the same way where a conductor meets a grounded face is not measured.
  - *The corner.* A node whose lines disagree by more than a fifth of what they depart
    from the metal keeps the metal's potential (a half before, in the plane). The first
    port still read 500.9 V beside the lens tube's end at the bore, at any threshold: the
    question was asked only of the lines that reach a node soonest, and a node one in from
    one face of a corner and two in from the other has one such line. It is asked of every
    line a node is offered now, and the value is still taken from the soonest: 499.994 V.
    The volume asks the soonest only; whether it has the same half volt beside a rod's end
    is not measured either.

  **What moved in the shipped models: the third or fourth figure.** Compared line by line
  with the full run before the change: the rectilinear trap's width-alone arrival spread
  12.21 to 12.24 ns and its total 241.28 to 241.23; the TIMS front end's survival with the
  funnel RF off 65.138 to 65.162 percent; the linear ion trap's scan-out at 32 cells 63.7
  to 64.0 percent (80.0 at 128 and 61.0 for parallel walls, unchanged); Paul trap exit
  radii in the third figure (1.312 to 1.319 mm the largest); the tandem TIMS capacity
  table in the fourth; the lens section's contour range -38.4 to -31.9 V at its low end.
  The largest is a test's coarse TIMS scan, whose resolving power reads 0.852 where it
  read 0.866. The first-lens tutorial's quoted output is unchanged, which its test holds.
  The solver-behavior version goes to 14.

  **Stated limits.** A cell a plate thinner than a cell passes through has free corners on
  both sides and is read from the nodes as solved: no step in the potential, and a kink in
  the field of half the nominal beside a plate 0.3 or 0.5 of a cell thick. In the last
  cell against a grounded wall a conductor runs out to, the interpolant rings (28 V below
  zero beside the 500 V tube), as before any continuation. Inside solid metal within a
  cell of the surface the interpolant now reads the continuation, as the volume's does and
  as `probe.inside-conductor` says.

  `FieldNearConductorTests`, thirty-one cases, fourteen of them new:
  `BesideAPlateAndRoundItsEndsThePotentialHasNoStep` (the eight bodies above, potential and
  field), `BesideATubesEndTheInterpolantStaysWithinWhatIsApplied` (two meshes),
  `ADrivenCrossSectionIsContinuedAsAStaticOneIs` (the driven rod at its peak is the static
  one to 1.6e-11 and 0.30 percent from exact - nothing held a driven cross-section's
  continuation before, and handing its channels none failed no test),
  `TheAnswerDoesNotDependOnWhatAThreadHasKept` (60,000 reads beside a plate with more
  two-sided cells than a thread keeps, forwards, backwards and on eight threads) and
  `ReadingBesideAConductorAllocatesNothing`; the rod test gained bounds on its coarsest
  mesh. Full suite 3,590 tests, all passing.

  **Twenty-six mutations, twenty-five failing a test.** No continuation from the static or
  the driven builder; a corner asked of the soonest lines only, the corner line at a half,
  and the corner rule off; the near-surface line at a quarter; lines weighed alike; deeper
  nodes left at the metal's potential; no joined check; a kept cell found without its key
  or keyed without its field; two-sided cells read as one-sided; a side taken as the node's
  own; a free node across a thin conductor not found; values kept one node from free space
  only; a face on a line of nodes not a surface (three ways); no continuation for a mesh
  that cuts no link; the early return put back; a packed cut link found without the cuts
  before it (two ways); and the three ways a grid's cell can be misread. **The survivor is
  the rule that a node takes only the lines reaching it soonest**: in the plane it is worth
  about a tenth of the RMS error beside the rod, the volume has a test that holds it, and
  the plane has none. Three of these survived the first run - the driven builder, the
  corner rule, and equal weights - and each got the test named above.
  `docs/numerics.md`, "The field beside a conductor"; `docs/lessons.md`, "A value that
  depends on who is asking cannot be continuous where the askers meet".

- **A part read from an STL file can be scaled and turned (schema 0.23).** The mesh shape
  took a unit and an offset and nothing else, recorded as "no rotation, scaling or STEP":
  a part had to be exported the way round it sits, at the size it is, once for each place
  it is used. `scale` is a number above zero, the same in every direction; `rotate` is a
  list of turns about the coordinate axes in half turns, applied in the order written;
  then the offsets move it. All are expressions, so a part's size or angle is a parameter
  a study can vary, and under `repeat` one file is used several times.

  **A change to the point asked about, not to the part.** A point is taken back by the
  offset, back through the turn and down by the scale, and the surface is asked in its
  file's own frame - how a tilted box is a box. A turn is rigid, so the distance is the
  file-frame distance times the scale; the map is affine, so a fraction along a segment is
  the same in both frames; a slack is a length, and is divided by the scale. The triangles
  are never moved, which is the reason for doing it this way and not by turning the
  corners when the model is read: every electrode made from one file shares one surface
  and one search tree, and a study sweeping an angle rebuilds nothing. The one query that
  is not a change of frame is the box round the part, worked out from the turned corners
  and kept by the turn (a box round the turned box would be up to the part's own size too
  large for a thin plate tipped a little).

  **Half turns, so a quarter turn is exact.** `Rotation3` is built from `CosPi` and
  `SinPi`, whose values at quarter turns are exactly 0 and 1, so a part turned a quarter or
  a half turn has its flat faces exactly on the planes they were written on. The sense is
  a box's `tiltHalfTurns`, held by a test against the tilted box about each axis.

  | check | result |
  | --- | --- |
  | a part scaled by two, turned a quarter turn about z and moved, against the typed box, 20,000 points and segments | distance within 1.8e-15, entry within 1.7e-15, bounds and middle equal exactly |
  | a part tipped 0.137, -0.31 and 0.42 of a half turn about x, y and z, against the typed box tilted the same | distance within 2.7e-15, entry within 3.2e-15, bounds to 1e-12 |
  | with no scale and no turn | the surface asked at the point less the offset, to the bit, 2,000 points and segments |
  | four rods from one file, turned by quarter turns, against the four typed | solved potentials within 3.3e-8 V where the field reaches 78.9 V; one surface shared by the four |
  | the corpus's plate, written at half size on its edge, scaled by two and turned a quarter turn about y from parameters | 0.9105714201143789 us, the digits of the plate read flat at full size; 1.7e-11 from the plate typed |
  | one rod file under `repeat` with `"halfTurns": "k / 2"`, through `einzel probe` | each rod found by name where it should be; 18.431 V toward a +100 V rod, -18.431 V toward a -100 V one, 1.6e-8 V on the diagonal |

  Refused: a scale that is not above zero or carries a unit, a turn about anything but
  `x`, `y` or `z` or with no angle, `scale` or `rotate` on a typed shape, a box's tilt on a
  mesh (which now points at `rotate`), and a stage that turns or resizes a part.
  `einzel schema` carries both by reflection.

  `MeshPlacementTests` (eight cases), `MeshElectrodeSolveTests` (one new) and
  `MeshElectrodeTests` (thirteen new cases); the full suite is 3,500 tests, all passing.
  **Seventeen mutations, each failing a test**:
  the point not brought down by the scale, the distance not grown by it, the slack not
  scaled, the point turned the wrong way, turns composed in the other order, a turn about
  y in the other sense, the box taken unturned, the middle not turned, the thinnest extent
  without the scale, a kept box found whatever the turn, a stage allowed to turn or resize
  a part, a scale of nothing accepted, the validator dropping the turn or the scale, either
  key accepted on a typed shape, and a turn about no axis taken as one about z.

  **Got wrong on the way**: the tests first wrote a plain number's unit as `""` where the
  format wants `"1"`, and the first potential for the repeated rods, `100 * (1 - 2 *
  mod(k, 2))`, is a plain number where a potential is wanted - both refused by the
  validator, at the parameter and at each copy's potential. **Not done**: a mirror image
  or a stretch along one axis (export those as their own parts), a turn about a point
  other than the file's origin (export with that point at the origin), and STEP.

- **A memory-protocol test asked the scheduler for three lines and a Windows runner gave
  none.** `ChildProtocolTests.SayingWhereACaseHasGotToMovesNoReading` measures one solve
  with a second thread writing a progress line every five milliseconds, and shows the
  readings are the same to the byte as with nothing said. It required at least three lines
  to have been written while the build was under the measurement. On the Windows run of an
  unrelated pull request the second thread wrote eighteen lines through the 0.6 s the case
  was built unmeasured and none through its measurement, and the test failed on its own
  precondition: "0 lines saying where it had got to". The readings in that run were the
  quiet run's to the byte. How many lines land inside a measured stage of about a tenth of
  a second is the machine's - a timer that ticks every fifteen milliseconds, one core for
  the child, and the measuring thread using it - so the count was a test of the runner.
  The test needs one line to be about anything, takes a run with none again (it tested
  nothing, which is not failing), and fails after four such runs saying so. A workstation
  reads 16 lines at 452 bytes a line. Checked by keeping the second thread quiet during
  the measurement: three retakes, then the failure by name. **Not established**: why that
  run had none where the same runner's earlier runs had at least three.

- **A detector may have further planes (schema 0.24).** A model had one detector plane.
  Electrodes that collect (schema 0.19) covered an instrument whose detectors are metal the
  model already has; a second *plane* was left as not done, and the Paul trap's write-up
  records wanting one. `detector.planes` lists further planes, each with a `name`, a
  `planePoint`, a `normal` and optionally a `radius`, and a flight ends at whichever plane
  the ion reaches first.

  **One number still ends a flight.** The stop surface is the least of the signed distances
  to the planes (`CompiledModel.DetectorSignedDistance`): continuous, positive while the ion
  is on the flight side of every plane, and along a straight line not positive over one
  interval only, so a bisection on its sign finds the first crossing. The single-ion
  integrator bisects on the sign and needed no change. With no further plane the function
  is exactly the expression every flight used, so no earlier flight moves by a bit.

  **Ten sites each wrote that expression out by hand** - run, preview, figures of merit, the
  sequenced leg, the mode comparison, the regime profile, the estimate's pilot, the viewport
  and both renderers. Any one left with its own copy would fly through a further plane and
  say nothing, which is this project's most repeated defect (a capability wired into N-1 of
  N paths). They all ask `DetectorSurface.Of(model)` now, and a test reads the sources and
  fails if a file outside six named ones reads the detector's normal.

  **The packet integrator did need a change, found by asking what it does with the value.**
  It lands a member by a straight-line estimate between a step's two ends, exact for one
  plane. The least of two distances bends where the nearer plane changes inside the step, so
  the estimate lands short of the plane crossed and
  the plane ended on can then be taken for the other. Where a landing is left clearly on the flight
  side (more than 1e-9 of the surface's change over the step) the crossing is now bisected
  for along the same chord. One plane never takes that branch: its landing is on the plane
  to a rounding, and a test counts the stop surface's evaluations to show nothing more is
  asked (615 for 41 members over 7 steps, two a member a step and one at each landing).

  | check, in exactly zero field | result |
  | --- | --- |
  | 1,500 thermal ions from a point source to an end plane 40 mm on, a side plane 3 mm off the axis | the 378 whose line ends above 3 mm end on the side plane, each at the fraction h / y of its line: place within 3.5e-16 of the length, time within 2.2e-16 |
  | the other 1,122 | the same flight to the bit as with no further plane |
  | a 6 mm radius on the side plane | 62 of its 378 crossings arrive, 316 are the loss `missed side`, and no crossing moves |
  | 41 packet members fanned past a corner between two planes, 7 steps for 50 mm | each on the plane its line reaches first, time within 2.4e-16 |
  | 120 macroparticles pushing on each other | every one ends on one of the two planes exactly, 74 and 46 |
  | one ion at 45 degrees to the side plane against one along the axis | times in the ratio of the paths, 0.10606601717798214 both ways |
  | an unbounded further plane behind a 10 mm tall solved domain | 382 of 2,000 counted beyond the instrument's shadow, the ledger's own count |

  An arrival at a further plane counts as one at a collector does: in the transmission, the
  peak and everything taken from it, with `arrivedAt` naming each plane. The emittance, its
  orientation and the mean arrival energy are of the packet crossing the detector's own
  plane. A single ion that ends on a further plane reports the time to that plane and says
  so (`detector.arrived-at-further-plane`); a mesh estimate whose coarser mesh sends the ion
  to a different plane is declined. Refused: a plane with no name or a blank one, a name
  another plane or an electrode has, a source behind or on a further plane, a radius that is
  not a positive length, a stage that resizes one, and `planes` wherever a density is
  stepped or in `einzel compare`.

  `DetectorPlanesTests` (24 cases) and `PacketSeveralPlanesTests` (2). **Thirty-two
  mutations, each failing a test.** Four did not compile as first written (the analyzer
  wants a method that stops reading its instance made static, and the compiler will not let
  a nameless plane through at all), so those four had tested nothing until they were
  rewritten; one needed a new case, a name of one space. **Got wrong on the way**: the
  single-ion test first compared a flight time with `h root 2 / v` from constants typed into
  the test and was 7e-10 out, which is the constants; it compares two flights of the same
  speed now, and their ratio is the ratio of the paths to the last digit. And the rewording
  of the stage refusal broke an existing test that quotes it, caught on the next run.

  **Not done**: a further plane in a density run; drawing the planes in the viewport or a
  section; moving the Paul trap's `entranceStop` and `outerStop` onto planes. **Not
  tested**: the mesh estimate's refusal when two meshes disagree about the plane, and the
  sequenced trajectory leg's naming of a miss, which no model reaches since a sequence that
  steps a density refuses `planes`. No shipped model declares a further plane, so no
  published number moves and the solver-behavior version stays at 14.

- **A solved mirror and a basis field set say what their solves said.** The last two places
  recorded as keeping a solver's report where nothing reads it: `PlanarMirror`, which the
  mirror-pair studies fly through, and `BasisFieldSet`. Each stored the report on a property,
  so a mirror pair's period measured through a mirror that had stopped short of its
  tolerance, or a voltage set summed from basis fields that had, read exactly like one that
  had not. Recorded as open by the maximum-principle work and again by the sensitivity-field
  fix.

  `SolveReport.Findings(what)` turns a report into warnings a result can carry: whatever the
  solver found (a potential outside what was applied), and `field.not-converged`, a validity
  violation worded as a run words it, when the solve stopped short; every message opens with
  which solve it was. `PlanarMirror.Warnings` is that list, `MirrorPair.Warnings` passes it
  on, and every `MirrorPairFlight` carries it, whether or not the ion came back.
  `BasisFieldSet.Warnings` says each code once, from the first electrode whose solve earned
  it, naming that electrode. `MirrorPair.Period` returns a bare number and
  `BasisFieldSet.Superpose` a bare potential, so for those the list is read from the object.
  No solve changed: the same solver calls with the same arguments, and the mirror-pair and
  solver tests pass unchanged.

  **The obvious test did not test anything, twice.** Asking for a tolerance of 1e-17, and
  then 1e-30, was meant to make a solve that cannot converge. Both converged: on these
  boundary-only geometries the residual goes to exactly zero (after 23 cycles for the test
  mirror, 67 for two plates), which no tolerance is below. So both helpers take the cycle
  ceiling the solver already had - `maximumCycles`, 400 and 200 by default, what they used
  before - and the tests stop a solve early with it: six cycles leaves the mirror at a
  relative residual of 3.95e-9, two leave the plates at 2.0e-2.

  `UnreadSolveReportTests`, six cases: a clean mirror and a clean basis set say nothing; a
  mirror stopped early says `field.not-converged` on itself, the pair, a flight that returns
  and one that does not; a node moved outside the applied range is carried and named for the
  mirror, and for the second electrode's solve alone names the second electrode; two basis
  solves stopped early say so once. **Eight mutations, each failing a test**: the convergence
  not asked, the solver's findings dropped, the mirror saying nothing, the flight not
  carrying, the basis set saying every solve, the wrong electrode named, and either cycle
  ceiling ignored. **Not done**: no command reaches either class (they are library types the
  mirror studies and tests use), so nothing prints these; `MirrorPair.Period` still returns a
  number alone.

- **The 3-D interpolated potential stands percents above a conductor beside its edges, and
  a 3-D solve given the wrong coarse levels no longer gives up.** Two questions were left
  unmeasured by the near-conductor work: whether the volume's interpolant overshoots where a
  conductor meets a grounded wall, as the plane's did before its settings were changed, and
  beside the corner at a rod's end. Both measured, on a scan of five points a cell each way
  in free space more than a cell from every wall.

  | 1000 V body in a grounded box | 32 intervals | 64 |
  | --- | --- | --- |
  | cube, faces between planes of nodes | 1041.6 V | 1042.1 V |
  | cube, faces on planes of nodes | 1033.1 V | 1024.1 V |
  | rod on end | 1041.0 V | 1017.9 V |
  | square post standing on a grounded wall | 1083.6 V | 1046.9 V |
  | round post standing on a grounded wall | 1100.8 V | 1112.7 V |
  | a square in a plane | - | 1002.0 V |

  **So the claim on record was a sparse sample.** The volume's test that the interpolant
  does not stand above what is applied reads half a percent, and the write-up said 0.05
  percent beside a rod's rim: three lines a cell, no nearer the surface than a twentieth of
  a cell. Every reading above is within a tenth of a cell of the surface and about a cell of
  an edge or the wall, where an ion is about to strike. The plain interpolant reads three
  percent low at the same points (973.7 V at the cube's worst), so the continuation changed
  the sign of the error beside an edge and not its size. **Not fixed.** The plane's two
  rules were tried in the volume: judging a corner from every line a node is offered took
  the rod to 1019.4 and 1008.7 V and left the cube at 1032.9 and 1037.2, and put the field
  a tenth of a cell from a sphere four cells in radius 87 percent out where it is 6.4; the
  plane's half-cell rule for a surface near a node, added to that, put the sphere at 64
  intervals 27 percent out. A looser threshold for the later lines keeps the sphere and
  gains little. `VolumeOvershootTests` (ten cases) holds each volume reading between a floor
  and a ceiling, so it fails on the day this is repaired as on the day it gets worse, and
  holds the plane's square under half a percent. Nothing in the engine changed for this and
  no number moves.

  **The solver defect was found by the comparison.** To see whether the volume and the
  plane read a square alike, the plane's square was solved as a prism in a volume: a bar
  through a slab eight cells thick whose two large faces are mirrors. With its faces on
  planes of nodes the two agree to the digit (1004.955 V). With them between planes the
  volume solve **stopped after four cycles at 45 percent of its first residual** and
  reported that it had not converged, at 8, 16 and 32 cells of slab. The 3-D solver has two
  hierarchies and picks from the geometry before it solves; this bar is thick and its
  bottom is small, so it gets the hierarchy rebuilt from the geometry, and on that the
  residual stalls. The hierarchy formed from the fine operator takes ten cycles. With two of
  the bar's faces on planes of nodes it did not stall and ran out its 200 cycles at 2.0e-7.

  | z faces | body | rebuilt from the geometry | from the fine operator |
  | --- | --- | --- | --- |
  | mirrors | bar through the slab | stalls, 4 cycles, 0.455 | 10 cycles |
  | mirrors | box inside the slab | stalls, 4 cycles, 0.293 | 13 cycles |
  | mirrors | bar, x faces on planes | 200 cycles, 2.0e-7 | 9 cycles |
  | mirrors | bar, y faces on planes | 92 cycles | 9 cycles |
  | grounded | the same four | 19 to 30 cycles | 7 to 9 cycles |

  Mirror faces are what it takes, and a thin slab: in a cubic box a cube, a rod and a
  sphere converge on the rebuilt hierarchy with any faces mirrored, slowly (a cube at 64
  intervals with four mirror faces, 178 cycles against 12).

  **A solve left to choose that fails on the first hierarchy now finishes on the other**,
  from where it stopped, with a cycle budget of its own: the bar converges in 15 cycles (4
  and 11), and its field is 6.5e-6 V of 1000 from the one solved on the fine operator's
  hierarchy alone. `SolveReport.SwitchedHierarchy` says so. A solve that converges on its
  first hierarchy is the solve it was, to the bit (asserted on a cube: same cycles, every
  node equal), so the solver-behavior version stays at 14; a caller that names a hierarchy
  gets that one. With the bar converged its dense scan reads 1010.6 V, where the stalled
  field read 1072.5.

  `HierarchyFallbackTests`, five cases: the stall at two slab thicknesses, the solve that
  runs out of cycles (203 in all), the untouched control, and the builder's route.
  **Six mutations, five failing a test**: no fallback, a fallback for a caller that named
  its hierarchy, no cycle budget for the second hierarchy, the switch not reported, and a
  switch forced on a solve that had converged. **The survivor**: not clearing the count of
  stalled cycles at the switch - the second hierarchy's first cycle improves the residual in
  every case here, which clears it anyway.
  **Not established**: why mirror faces stall the rebuilt hierarchy. **Stated**: a solve
  that switched held the larger hierarchy's memory, about three times what `einzel estimate`
  said; and the rebuilt hierarchy is slow wherever faces are mirrors, which a better pick
  would avoid and this does not.

- **Image charges, measured before building them: a percent of a cooled packet's own field
  in the linear ion trap.** The two space-charge methods that fly trajectories leave the
  electrodes out - the direct sum is a packet in free space, particle-in-cell a grounded box
  that travels with it - so neither has the charge a packet draws onto the metal beside it.
  It has stood on the list as missing. What it would add was not known.

  **Read with one Poisson solve.** The trap's own cross-section mesh, every electrode
  grounded, a line packet's charge as the source: that is the packet's field with its images.
  At the middle of a round packet the packet's own field is nothing by symmetry, so the
  field at that node is the images' alone and nothing has to be subtracted. Held first to a
  closed form the engine has no part in - a line charge between two grounded planes, whose
  images sum to `-(lambda / 4 epsilon0 H) cot(pi d / H)` - to **1.2e-4 and 3.7e-5** at an
  eighth and a quarter of the gap, and to nothing half way.

  | packet's middle, from the axis | image field, per pC/m | of a 0.25 mm packet's own largest field |
  | --- | --- | --- |
  | 0 | 0 | 0 |
  | 0.45 mm | 0.205 V/m | 0.63 % |
  | 1.0 mm | 0.518 V/m | 1.60 % |
  | 2.0 mm | 1.494 V/m | 4.61 % |
  | 3.0 mm | 3.772 V/m | 11.6 % |
  | 4.0 mm, 0.75 mm from the rod | 11.34 V/m | 34.9 % |

  A packet twice as wide reads the same image field to five figures, so the fraction goes
  as the width: a cloud cooled to 50 um feels a third of a percent a millimeter off the
  axis. Four rods with gaps draw 0.62 of what a grounded pipe of the rods' radius would at a
  millimeter (0.518 against 0.835 V/m) and nearly all of it close to a rod (11.34 against
  11.08).

  **What it changes is the ranking.** The space-charge shift of the trap's scan was already
  measured as nothing the scan resolves, for a reason with a theorem behind it; the images
  are a percent of that self-field where the cloud lives. They are large only in the last
  two millimeters before a rod, where an ion is being ejected, or for a cloud that fills
  the trap. So image charges in the packet integrators go below the other open items, and
  nothing was built. `ImageChargeStudy`, four cases; the trap case asserts what must hold
  whatever the size - nothing on the axis, outward and growing toward the rod, the same
  for two packet widths - and that it is between half a percent and six a millimeter out.
  With the solver made to ignore its charge source three of the four fail; the fourth is
  the packet half way between the planes, where the answer is nothing either way.
  **Not measured**: a point-like packet in a volume, where images fall faster, and a
  time-of-flight packet between plates. **Found on the way**: two values of the vacuum
  permittivity in the engine, seven parts in a billion apart.

- **Seven templates carry their electrodes past the grounded wall, and four of them stop
  warning.** Fifteen shipped solved elements had an electrode ending exactly on a grounded
  face of its solve, so every run of them carried `mesh.node-on-shared-face`: measured
  harmless, pinned in a test, and recorded as item 11's next step. The warning's own advice
  is to carry the conductor past the wall, and that is what was done: in `kingdon-trap`,
  `tims-analyzer`, `tims-front-end`, `tims-tandem`, `ion-funnel`, `pnnl-ion-funnel` and
  `traveling-wave-guide`, and in the five examples built on the funnel and the guide, each
  such face is written one cell past the wall (`outerRadius + cellSize`, `-cellSize`,
  `length + cellSize`), and the funnel's first ring starts a cell before the entrance wall
  (`ring * ringPitch - cellSize * max(0, 1 - ring)`).

  **The same solve to the bit.** Within the face slack a node on a flush face was already
  the conductor's, so carrying the conductor past it changes which side of a rule the node
  is on and not what it holds. Checked two ways: exported fields compared value by value
  before and after, and `CarriedPastTheWallTheSolveIsTheOneItWas`, which cuts each
  template's electrodes back to the solve's bounds and solves both: no node of any channel
  differs, on 16,705 (Kingdon) to 528,900 (tandem TIMS, four channels) values, with the
  same cycle counts.

  | | nodes on a wall, flush | carried past |
  | --- | --- | --- |
  | `kingdon-trap` | 2 | 0 |
  | `tims-analyzer` | 373 | 0 |
  | `tims-front-end` | 105 | 0 |
  | `tims-tandem` | 187 | 0 |
  | `ion-funnel` | 78 | 4 |
  | `pnnl-ion-funnel` | 234 | 3 |
  | `traveling-wave-guide` | 178 | 3 |

  **Eleven elements are still pinned.** The funnels and the guide keep three or four nodes
  where a ring's side face crosses the wall on a line of nodes; clearing those means moving
  geometry and re-measuring, or deciding that the check should pass over a face that crosses
  a wall, which an existing test asserts the opposite of on purpose. **The einzel lens was
  edited and put back**: the first tutorial's first warning is this one on this template,
  and its test requires the warning before the reader's edit and none after. **The Paul
  trap is not bit-identical**: its ring is an outline, and with its outer vertices moved up
  6,281 of 8,385 node values move by at most 1.7e-15 of a volt per volt - rounding along the
  side edges - which a test of the trap's field would refuse.

  **Got wrong on the way**: the first edit script wrote `0 - (cellSize)` for a face at zero,
  which the validator refuses (a plain zero less a length); it writes `-cellSize`. And the
  lens was carried past with the rest before the tutorial was read.

- **Pictures mark the source, every detector plane, and where each ion stopped.** The item
  was "draw the detector's planes", left as not done by the detector-radius change and again
  by the further-planes change. Going to do it found more missing than the planes: the
  cross-platform window and `einzel render still` drew **no** mark for the source, the
  detector or a flight's end. The first, Windows-only window drew all three;
  `ViewportCommand` still computed `FlightEnds` and each path's fate for them; and when that
  window was deleted nothing took them over. A third loss of the same kind as the Stop button
  and the color legend, and missed the same way - not a required view, no test.

  **Lines in the composed picture, made in the command layer** (`ViewportPicture.EndMarks`,
  `StopMarks`), so the window and a still draw the same ones and the window decides nothing:
  - the source: a cross a span each way along the three axes, and an arrow four spans long
    the way the nominal ion leaves;
  - each plane of the detector: **a declared radius as the circle of that radius**, about the
    plane's point, in the plane, in 72 sides; a plane with no radius as a square tile with a
    cross through its point, a convention (GRD-12) drawn unlike a radius on purpose;
  - each flight's end: a small cross, green where the detector counted it, red where it
    ended on something that does not, amber where the integrator stopped it first.

  **Which of the three endings is decided from the outcome, not the name.** Each path
  carries a `PathEnd` set where its fate is named; reading "arrived" back out of the fate
  string would be a proxy that an electrode called `arrived` breaks. The camera's frame is
  fitted to the source and detector marks as it is to everything drawn: a 200 mm disk behind
  a beam 15 mm wide is framed 200 mm high, where the beam alone is framed 15.

  | check | result |
  | --- | --- |
  | a 6 mm and a 2 mm radius, on two planes | each circle's 72 points on its radius and in its plane to 1e-12, closed exactly, equal chords of `2 r sin(pi/72)`, one whole turn |
  | a plane facing along no axis, normal (-0.48, -0.6, -0.64) | its circle in its plane to 1e-12 |
  | no radius | one closed square, three spans a half-side, and a cross through the point; no circle |
  | one plane, two planes, one of each kind | one tile; two tiles; one tile and one circle |
  | the source, launched along (0.6, 0.8, 0) | the shaft ends four spans along it; two barbs meet at the tip |
  | counted, missed and out-of-time flights | three arms at each path's last point, in the color of its ending |
  | a still of a 60 mm disk | dark pixels at sixteen points round the circle, where the camera's own matrix puts them |

  **Three tests of mine did not test, and the deliberate breaks said so.** The still test first
  used a 6 mm disk, and with the marks taken out of the picture it still passed: a thermal
  beam lands all over a disk that size, so every pixel on the circle was already dark with
  paths. It uses a disk four times the beam's width now. And the tilted-plane test failed in
  every break, the unbroken one included - its normal faced away from the source, which the
  validator refuses - so for one run it was reporting nothing. And taking the stop marks out of
  the picture failed nothing, because every test asked the function that makes them and none
  asked the picture; one does now. Sixteen breaks in all, each failing a test once those
  three were right: a radius drawn as a tile, further planes not
  drawn, either plane's radius dropped on the way to the picture, the marks left out of the
  picture, the camera ignoring them, the arrow or the tile at the wrong size, the plane's two
  directions not squared to its normal, the circle at nine tenths of its radius, the source's
  cross short an arm; and for the stops, every one drawn as arrived, an unfinished flight
  drawn as lost, the ending never recorded, a missed plane recorded as arrived, and the
  stops left out of the picture.

  **Found and not fixed**: a cross-section seen straight along z shows no metal - `--view
  side` on the rectilinear trap, on this build and the one before. Its conductors are prisms
  with no end caps, and a wall with no cap seen end-on has no area. **Not done**: the planes
  in a vector section (`render section`); a legend row saying what the three stop colors
  mean; marks for a density's collecting face that differ from a trajectory's plane.

- **A shape may be cut out of a cross-section electrode (schema 0.25), and doing it found
  the volume's holes losing their rims.** `subtract` on a `solved2d` electrode lists
  rectangles and disks where it has no metal. The volume got this in schema 0.21 and the
  cross-section was left out as low value: a slot that opens on a face is two rectangles or
  a polygon. What an outline cannot write is a hole with metal all round it - a block with a
  bore, a housing round a rod set - since a polygon is one closed line.

  **The volume's design, a dimension down.** The electrode's two queries answer for the cut
  shape - the distance is the larger of the solid's and each hole's negated, the first entry
  walks into the solid, across any hole it is in, and into the solid again - so the cut
  cells, an ion's strike, a density's absorber and the 3-D drawing see a hole with no code of
  their own. Three places decide things by shape and needed telling: the raster of a
  rectangle and a disk (which keep their own arithmetic for the solid and ask only whether a
  node is in a hole), the plane's overlap check (exact pair tests on the declared shapes,
  which a rod through a bore fails; with holes it goes on to look for a point strictly inside
  both), and the stage check that an electrode has not moved.

  | check | result |
  | --- | --- |
  | a rod at 100 V in a bored grounded block, against `V ln(b/r) / ln(b/a)`, 1,800 points | 3.24e-2 / 8.34e-3 / 2.10e-3 V at 64 / 128 / 256 intervals: fourfold a halving |
  | a slot through a plate against the two plates it leaves, 20,000 segments | the same points metal; 13,239 segments meet metal, at the same fraction to the bit |
  | the two meshed, faces between lines of nodes | the same operator and boundary values, bit for bit |
  | the two meshed, faces on lines of nodes, slot through and slot flush | the same 322 nodes fixed, node for node |
  | a disk less a disk | 293 nodes free in the bore, 868 fixed in the wall, 100.000000 V inside the ring |
  | the corpus's slit as one slotted plate | 1,363 of 2,000 arrive and 637 are lost, as with two jaws; with no slot, none arrive |
  | a rod through a bore, a rod that just fits one, a rod through the metal, a rod beside a bore | allowed, allowed, refused, refused |
  | three repeated plates, slots aligned and stepped by the index | through all three; onto the second, at 4.000 mm |
  | a square written as a polygon, with a bore, against the rectangle | the same nodes fixed, 523 free in the bore, fields 0 V apart |
  | a groove in an axisymmetric tube against the three rings it leaves | the same operator to the bit; 99.767622 V in the groove both ways |

  **The rim of a mouth is not the mouth, and the volume had it wrong.** A slot written to
  end exactly on the faces it opens through is open across its mouth by a rule the volume
  work added: a point on the hole's surface and on the solid's at once is the hole's. That
  is also true of the *rim*, where the slot's wall meets the face - and there the plate goes
  on along the face beyond the wall, so the point is an edge of the metal. Both were being
  called open. It shows only when the slot's walls and the plate's faces all lie on lines
  of nodes, which the volume's tests never had together: its flush-slot test put the faces
  on planes of nodes and the walls between them. With both on planes, the cut plate fixes
  4,740 nodes and the two plates 4,812; in the plane, four corner nodes of 322. A point on
  both surfaces is now asked whether any of a ring of points round it, a millionth of the
  hole's size away, is in the solid and clear of the hole (`MetalBeside`); the mouth has
  none and the rim has. Fixed in both dimensions; no shipped template or example declares
  a hole, so nothing published moves. A user's volume model with such a hole meshes
  differently, so the solver-behavior version goes to 15.

  **A vector section painted a bore solid.** A section fills each outline it traces, and a
  bored block has two. An outline inside another of the same conductor is now a ring in
  that conductor's path, painted by the even-odd rule in SVG and PDF (`ScenePath.Rings`),
  so the bore is a hole and what is in it shows. This was already wrong for a volume
  electrode with a hole cut across its axis, and for a revolved ring.

  **Comparing two meshes to the bit asked too much on lines of nodes.** An arm that ends
  on a fixed node is the same arm whether it is recorded as cut there at a fraction of
  0.9999999999999998 or not recorded at all, and which of those a rounding gives differs
  between a slot's far wall and a plate's near face. The on-lines cases compare node by
  node and arm by arm with a billionth of an arm allowed; the between-lines case is still
  bit for bit.

  **Twenty-eight deliberate breaks, twenty-seven failing a test.** In the electrode: the
  distance ignoring holes, no node in a hole, the rim open and the mouth metal (in each
  dimension), the entry ignoring holes, the slack not turned round for a hole, no
  allowance at a hole's end, the solid asked again from the hole's end itself, an arm along
  a hole's edge never asked, the size ignoring holes. In the validator: a hole in an edge
  profile, any shape as a hole, a hole with no inside, a hole clear of its electrode, a
  stage moving a hole, and a single or a repeated electrode losing its holes. In the mesh:
  a rectangle or a disk rastered over its holes. In the overlap check: holes ignored, and
  holed electrodes never overlapping. In the drawing: the bore as a second block, the SVG
  without its rule or without its ring, the PDF painted by the ordinary operator. **Two
  passed at first** - the slack not turned round, and the arm along an edge never asked -
  because the mesh never asks either question in a way that shows: an arm along a wall
  inside the plate runs between two fixed nodes and is not an arm, and one across a flush
  mouth that wrongly meets metal at once is discarded as a rounding. A test asks both
  directly now (`ASegmentAlongAHolesWallIsInTheMetal`). **The one that still passes**
  makes touching count as shared metal in the overlap search, by a ten-thousandth of the
  shared box: the search asks at the middles of its cells, which are never that near a
  surface two conductors share, so the margin it removes is not what keeps a rod that
  just fits its bore allowed. The margin stays, and is not claimed to be tested.

  **Not done**: a hole that is not convex; a hole in an edge profile, which is refused.
  **Not checked**: a density run through a cut electrode (the absorber asks the electrode
  the same question the mesh does, and no test runs one).

- **The TIMS analyzer's 32 ms rung is refined, and the scan-rate sweep bends.** The mesh
  study on the published gas profile had ladders at 8 and 128 ms and none between, so the
  middle of the sweep stood as a coarse-mesh number. Run at 512 axial intervals on main's
  build (17,614 steps, 6.1 hours, a 13 ms window at the same 3.125 V/ms, every ion
  collected): **R = 38.80 against 37.34 at 256**, a mesh factor of 1.039 between the 8 ms
  rung's 1.169 and the 128 ms rung's 1.008, extrapolating to about 39.7. The same build
  reproduces the recorded 256-interval rungs to 0.1 percent (21.93 against 21.906 at
  8 ms, 37.34 against 37.306 at 32 ms), so rungs from the two builds are comparable to
  that.

  | exponent of R against ramp time | 8 to 32 ms | 32 to 128 ms | 8 to 128 ms |
  | --- | --- | --- | --- |
  | 256 intervals | 0.384 | 0.227 | 0.306 |
  | 512 intervals | 0.300 | 0.205 | 0.252 |
  | extrapolated | 0.24 | 0.19 | 0.215 |

  **The 0.215 recorded for the whole sweep was an average of two slopes.** Refined, the
  fast half is on the law's 0.250 and the slow half is flatter than it; the coarse
  per-doubling ratios, 1.305 then 1.171, had read as a sweep closing on the law's 1.189
  from above, and refined they are 1.18 then 1.14. **Why the slow half is flat is not
  established**; a ceiling from the parked packet's own width, which does not depend on
  the ramp, is a candidate and was not tested. The extrapolated row rests on two-rung
  ladders at 32 and 128 ms with an assumed order. No code changed and no test holds
  these: they are hand-run studies, as the other rungs are. `docs/device-templates.md`,
  "The mesh is not the same at both ends of the ramp".

- **Main failed four of six runs on three memory tests, none of them about the change merged.**
  Six pull requests merged in an afternoon, each green on its own run, and main's run after
  four of them failed: two memory cases stopped at their ten-minute limit on Windows
  (`bore-ramped=256`, `bore-charged=128*4`), a stopped case with no line saying where it had
  got to on Windows (`ACaseOutOfTimeSaysWhereItHadGotTo`), and a repeated solve reading 408
  bytes apart on Linux (`ARepeatedSolveLeavesNothingBehind`).

  **The stalled cases were not stuck, which the lines added for this say.** One had used 17 s
  of processor time in its first 518 s - four steps in thirty seconds - and then ran at its
  ordinary rate for the last minute, 186 steps in thirty seconds with a forced collection at
  each. The other had used 21.9 s in 600. Counts that move slowly and a measuring thread that
  "last gave a sign 0.0 s ago" are a child being given almost no processor, not one waiting
  on itself. **Why is not established.** A measuring child is pinned to one core so that its
  parallel loops do not load the runner, and a pinned process cannot move to an idle core as
  the test hosts' threads can; but two attempts to reproduce it here did not: with 64 busy
  processes on sixteen cores a spinning child got 2.89 s of 2.9, and confined to four cores
  with 100 busy processes on the same four it got 1.80 of 2.9.

  **Two changes, one a mitigation and one so that the next time says why.** On Windows a
  measuring child now runs at above-normal priority, ahead of the test hosts for its one
  core: under that four-core load it gets **2.98 s of 3.0 where it got 1.80 of 2.9**. That
  is what priority buys where other processes are the cause, and nothing here shows they
  were. So a child stopped for running out of time now also says, from outside it, what its
  threads were doing (running, ready, or waiting and for what) and which other programs used
  the most processor time while it ran - the two things that tell a child waiting for a core
  from one waiting for something else. Raising a priority on Linux needs a privilege a test
  run does not have, and no Linux run has stalled.

  **The Linux failure was a rule asking other threads to be still.** A repeated build's
  least reading is the larger of its own arrays still alive and the process's reading less
  what other threads had allocated by then, and the rule held it equal across repetitions to
  the byte. On the runner three of four sphere solves read their arrays' 1,624,424 bytes and
  the third read 1,624,832, in the one run where other threads had allocated 27,216 bytes
  and not 21,504 - with the arrays, the bound and everything the build's own thread
  allocated identical in all four. Two repetitions may now differ by what other threads
  allocated in either, a few hundred bytes on a quiet machine; the build's own arrays are
  still held to the byte and nothing may be left alive after a run. How 408 bytes of another
  thread's came to be in the reading and not in the count taken off it is not established.

  `ACaseOutOfTimeSaysWhereItHadGotTo` asserts the new lines and, on Windows, the priority;
  `RepetitionsMayDifferByWhatOtherThreadsAllocated` holds the rule to the runner's own
  numbers and to each way it must still fail. Four mutations, each failing its test: the
  priority not raised, the machine not reported, the least held exactly again, and the least
  not compared at all. No engine code changed.

- **Ions are recorded at declared planes as they fly through (schema 0.26).** A detector ends
  a flight, so a run could say what an ion was doing in one place: where it stopped. The
  question asked of a beamline is as often about the middle of it - how wide the packet is at
  an aperture, what energy it has between two stages, when it passes a gate - and the first
  review's list of what a SIMION user reaches for had "no recording at declared planes" on
  it. `record.planes` lists planes by `name`, `planePoint` and `normal`; every ion is
  recorded each time it crosses one, in either direction, and flies on. A run writes every
  crossing to `results/<model>.crossings.csv` (plane, ion, which crossing, direction, time,
  position, velocity, kinetic energy), the manifest vouches for the file, and the result
  carries a summary for each plane - one direction at a time, because an ion on its way into
  a mirror and the same ion on its way out are two populations at two times.

  **A crossing is found on real steps, and the flight is not cut to it.** Where an accepted
  step crosses a plane, the step length that ends on the plane is found by the bisection on
  real Runge-Kutta steps a detector is landed on with, so the recorded state is a step of
  the integrator's own; in a field-free run it is where a straight line meets a plane. The
  step that crossed is then taken whole, as it would have been.

  **The first version cut the step, and was changed before it was wired to anything.**
  Landing the flight on each plane is the obvious way to get an exact state and it moves the
  step sequence, so every figure of a model that declared a plane would have moved within
  its tolerance - and a study's figures, which have no use for the record, would either pay
  for the landings or fly a different flight from the run's. `einzel run` and `einzel test`
  have disagreed twice in this project, each time because one flight was reached two ways.
  With the step taken whole, **a recorded flight is the unrecorded one to the last bit**:
  asserted on the outcome, flight time, end state, step counts, energy drift and analytic
  drift distance in every transport test, and through `einzel run` on the whole result
  document, with a cloud and without.

  | check | result |
  | --- | --- |
  | uniform field, three planes, against `(-v + sqrt(v^2 + 2 a x)) / a` | times to a part in 10^9; on the plane to 4e-19 m |
  | ideal mirror: a plane in the drift and one 0.3 of the depth in | four crossings, in and out, at the closed-form times and speeds |
  | half an ideal mirror's depth | 2000.000000 eV of 4000, going in and coming out |
  | between two mirrors, the middle plane | 21 crossings a half period apart, the worst 1.4e-8 of a half period after twenty turn-rounds |
  | an ideal RF quadrupole, the plane y = 0 | 8 crossings in 60 us, each on the plane to 1e-13 m, alternating direction |
  | 1,500 thermal ions from a point, a plane half way | each at half the place and half the time it ended at, to 9e-16 mm and 7e-15 us |
  | the same cloud, a plane 0.6 mm to one side | crossed by the 675 ions whose lines end above it, counted from the run's own ledger |
  | a plane lying in the detector, the ion launched from it | nothing at launch; the arrival recorded once, in the state the flight ended in |
  | a tilted detector and the same plane written through another point with another normal, 300 ions, stepped and on a straight run | every arrival recorded once, on the plane to 1e-13 m, at the flight's own end time to 1e-12 |
  | a plane a micrometer behind the detector | not crossed, stepped or on a straight run |

  **Refused where no ion is flown along its own path**: a run that steps a density in any
  phase, and `spaceCharge` `direct` or `pic`, where the packet advances on one shared step.
  A record that was accepted and came back empty would read as a beam that never reached the
  plane. An ion that oscillates through a plane is recorded for its first 100,000 crossings
  and the result says how many ions reached that.

  **Twenty-two deliberate breaks, each failing a test, and two of them did not at first.**
  Keeping a crossing whatever length of step was finally taken, and not looking at where a
  step ended, both passed every test: no test had a plane beyond a surface the flight
  stopped on, or a plane lying in one written differently from it. Both have a test now.
  The second showed something on the way: a rounding allowance added for a plane lying in
  the detector was itself untested, and 40,000 ions onto a tilted detector written two ways
  were each recorded without it, so it was taken out again and the exact rule kept, with
  that count beside it as a measurement and not a proof. The others: no crossing offered,
  the side not changed or never learned, the direction reversed, the time taken at the
  step's start, the state taken at the step's end, a plane recorded twice over one step,
  nothing recorded along a straight run or planes past its end recorded, the capacity never
  reached; and through the command line a cloud's ions not taken, the single ion not
  recorded, the table left out of the artifacts, either refusal removed, a repeated name
  accepted, both directions summed as one, every crossing numbered one, and a spread
  written as zero for one crossing.

  `PlaneCrossingTests` (transport, twelve cases) and `RecordAtPlanesTests` (through the
  command line, ten). **Not done**: a record in a density run or under space charge
  (refused), a surface that is not a plane, recording at an electrode's face by name, and
  drawing the planes in a picture.

- **Stop works on a results run and a regime walk.** The window's Stop was the watch's
  alone: a full results run and a regime walk are as long as a run and went through command
  objects that took no token, so `RunGate.CanStop` said false for them rather than offer a
  button that did nothing. `ResultsCommand.Execute` and `RegimeCommand.Execute` now take a
  cancellation token, and stopping is cooperative, heard only inside those two files.

  **A run takes a listener and no token, so the token is asked where the run reports.** The
  results command wraps the progress listener it hands to `RunCommand`: before and after
  each field solve, and at every progress report of a run that steps a density (the session
  asks for one every two seconds, which is what makes a density run stoppable while it
  steps). Then before each figure of merit, each now announced. A regime walk is asked
  before anything is read, once the field is solved, and at every step of its flight,
  through the detector's stop function, which the integrator evaluates each step; with no
  token to hear, the detector is the one it was and the walk is the same to the bit.

  **What a stop leaves is one of two things, and the exception says which.** A run writes
  its manifest and result together as its last act and reports nothing after, so a stop
  heard before that leaves nothing new (a density run leaves its checkpoint, as an
  interrupted `einzel run` does); a stop heard among the figures leaves that finished run's
  pair, whole. `ResultsStoppedException.RunStored` distinguishes them. A stopped panel keeps
  the rows, warnings and taint it showed before and its status says it was stopped; the
  status between Stop and the end says what each kind of run is waiting for. Nothing is
  journaled for a stop, as for a stopped watch.

  `StoppedResultsAndRegimeTests` (command layer) and additions to `PanelTests` and
  `ShellUsabilityTests`. Written by a helper session and reviewed: the tests were run again
  and three breaks repeated, each failing its tests - the regime flight never asked (2
  fail), the results listener never asked (6), and the gate offering Stop for a watch only
  (3). **Not stoppable part way**: a field solve, one figure of merit, a trajectory run's
  convergence study or cloud, and a preview once started.

- **A cross-section seen along z is drawn as its electrodes' outlines.** Found while adding
  the source and detector marks and left open: `einzel render still --view side` on
  `rectilinear-trap` drew 2,000 flights, the field and no plates. A cross-section's
  conductors are prisms along z with no ends, because the solve says the geometry repeats
  along z and a cap would draw an end the model does not have; seen straight along z a wall
  with no cap has no area. That is the view the model is written in.

  **The outline of each open end, as a line, and not a cap.** `ConductorSurface.RimsMm`
  carries the edge of each end: the same traced outline the walls were extruded from, at
  the two depths the prism is drawn between, mirrored with the mesh for a reflected solve.
  `ViewportPicture.Rims` draws them as a layer of the composed picture, so the window and
  a still draw the same lines and the window decides nothing. A printed board, which is a
  sheet, gets the two end edges of each of its pieces; without that the planar mirror
  pair, whose electrodes are all boards now, would still be empty end-on. A solid of
  revolution and a surface extracted from a volume are closed and have none.

  **In the conductor's own color, at 0.45 of it.** End-on the outline is all that is drawn
  of an electrode, so it has to say which one: the quadrupole's rod pairs are red and
  blue, the trap's back plate maroon beside gray plates. In the ink the marks use, a
  plate's outline beside an unbounded detector's tile would be two rectangles with nothing
  to tell them apart. **0.45 and not the 0.6 tried first**: under the picture's light a
  face square to x is drawn at 0.48 of its color and a line at 0.83 of its own, so at 0.6
  an outline lands at 0.50 - measured in the angled view, 157 of 224 points on the
  camera-facing outlines were within six levels of the wall behind them. At 0.45, none.

  **Drawn before the conductors, into depth.** An outline lies on the edge of its own
  wall and the depth test is strict, so drawn first it keeps every tie: 223 of 224 sampled
  points on the camera-facing outlines are drawn in the angled view, and 69 if the layer
  does not write depth.

  | check | result |
  | --- | --- |
  | the trap's five plates | two closed outlines each, at the ends of the plate's own depth, within 0.011 mm of the electrode's surface (a 0.05 mm tracing step), bounding box the declared rectangle |
  | a still along z, at nine points on the plates' faces | the plate's outline color, 0 levels off; pure white there with the layer left out |
  | the einzel lens written as a cross-section with a mirror edge | the outline is open at the mirror and closed elsewhere, with a face along the grounded edge |
  | the planar mirror pair | 82 pieces, 164 edges; the image's are the declared half's reflected, piece for piece |
  | `einzel-lens` and `c-trap` stills, three views | the same PNG bytes as before the change |

  `ViewportRimTests`, eight cases. **Fifteen deliberate breaks, each failing a test**: the
  layer left out, one outline in place of two, outlines traced from the declared shape and
  not as the solve holds it, a revolved or a volume surface given one, the image's not
  mirrored, a closed outline left open, drawn in ink, no board edges, listed after the
  conductors, drawn at full color, both at the near depth, following the conductors'
  opacity, 0.6 for the shade, and the layer not writing depth. Listing the layer after the
  conductors is caught by the order assertion alone: at the end facing the camera the wall
  recedes, so the line wins there either way.

  **Not done**: looked at in a live window (the window draws layers as listed, lines
  before meshes, and no shell code changed); a tilted cross-section; a watched density run
  with outlines. The highest equipotential hugs a conductor at the extreme potential and
  still shows beside an outline in places; that is the field layer.

- **A source may launch over a time window (schema 0.27).** Every ion of a cloud started at
  t = 0, recorded as a gap since the first review ("no time of birth"). `birthWindow` on the
  source cloud is how long the source goes on launching: each ion is born at a time drawn
  evenly between zero and the window and meets the instrument as it is then - a driven field
  at the phase it has reached, a sequence as far along as it is. A window of one RF period
  samples a beam over every phase of its drive; a gate open for a microsecond is a window of
  a microsecond.

  **The integrator did not change.** It starts every flight at zero, so an ion born later is
  flown through the instrument shifted by its birth, with the wrapper a sequence leg is
  already flown with (`TimeShiftedField`), and given what is left of the flight-time limit;
  a field that does not change with time is not wrapped. Its time is then put back on the
  instrument's clock, so an arrival time, a row of the per-ion ledger and a crossing of a
  `record` plane all include the birth. `DeclaredFlight.Fly` and `Record` take the birth as
  a required argument, for the reason they take the gas as one: a consumer that could leave
  it out would fly a model with a window as though it had none and say nothing. With no
  window the field, the settings and the result are the objects they were, so no earlier
  flight moves.

  **Births are drawn on a stream of their own for each ion** (`IonCloud.BirthTime`, from
  the seed and the ion's index), not from the stream the cloud's states are drawn from in
  sequence. One more draw an ion there would have moved every state of every cloud ever
  declared. So a window added to a model leaves each ion launched where and how it was, and
  raising the ion count leaves the birth of every ion already there alone. Both asserted.

  | check | result |
  | --- | --- |
  | 1,200 thermal ions in no field, 3 us window | each arrives later than with no window by its own birth, to 1e-9 us, and ends at the same place to the bit; births have the mean and spread of an even draw within four standard errors |
  | 300 ions at rest, a 20 kV/m push switched on after a 2 us hold, 5 us window | born during the hold: arrive at hold + `sqrt(2dm/qE)`; born after it: at birth + the same traverse; worst 1e-8 us, both kinds present |
  | an ion born 0.137 to 7.3 us into a 1 MHz quadrupole drive | within 1e-9 m of an ion born at zero into the drive written that many cycles on, and at least 1e-5 m from the ion born at zero into the drive as written |
  | a recording plane half way down a field-free tube | each crossing half way in time between that ion's birth and its arrival, to 1e-9 us |
  | the viewport's bundle | each drawn ion ends where the run's ion of that index ends |

  Refused at `/source/cloud/birthWindow`, since each would otherwise be a window that
  validates and does nothing: a run that steps a density in any phase (a beam there is a
  `rate`), space charge `direct` or `pic` (the packet advances on one shared clock), a model
  with a magnetic field (the wrapper carries the electric field alone), a window that does
  not end before `maximumFlightTime`, a negative window, and `einzel compare`.

  `BirthWindowTests`, nine cases. **Fourteen deliberate breaks, each failing a test**: the
  field not shifted, the limit not shortened, the birth not added to the time, the cloud
  flown from zero, a crossing left on the flight's clock, the viewport's ions born at zero,
  each of the six refusals removed, every ion given one birth, and the validator dropping
  the window.

  **The first version kept the births in an array an ion long, and a source scan refused
  it on CI** (`GridArraySourceTests`, which wants every array of bare numbers sized at run
  time shown to be small, and caps its list of exceptions on purpose). A birth is now asked
  an ion at a time, of the seed, the index and the window alone: no array, and nothing for
  the ion count to move. I had run the transport and command-line tests locally and not the
  field tests, where that scan lives.

  **Not done**: a pulse shape other than even (no Gaussian, no list of birth times); a
  window with a magnet, space charge or a density; the focusing and secular-frequency
  figures, the one ion a flight time is reported for, `einzel preview` and the regime
  profile each fly an ion born at zero; and a gas flight's collision stream starts at the
  ion's birth, not at the instrument's zero, which for a uniform gas is the same thing. No
  shipped model declares a window, so no published number moves and the solver-behavior
  version stays at 15.

- **Several masses in one trajectory run (schema 0.28).** A model could declare `species`
  only where a density is stepped; a trajectory run flew one ion, recorded in the first
  review as "no mixed masses in a trajectory run", so a time-of-flight spectrum of three
  masses was three models. Where no phase steps a density, `species` is now a list of ions
  to fly.

  **Each species is the single-ion run, made by the single-ion code.** The tail of
  `RunCommand.Execute` - convergence study, mesh estimate, regime, cloud, recorded planes -
  moved unchanged into one function, `Flown`, and a mixture calls it once a species on
  `CompiledModel.ForSpecies(i)`, a copy of the model with that species as its only ion. The
  field is solved once. So a species of a mixture is not a second implementation of a run
  that could drift from the first: a test holds its flight time, its 60-ion thermal cloud
  with a birth window, and its crossings file to the run of that ion alone, bit for bit and
  byte for byte. The result lists the species under `flown`; the run has no flight time of
  its own (`HasFlightTime` false, the required member that exists for this), and carries
  `mixture.flown-apart`, since the species do not act on one another.

  **The risk was every other command, and the guard is in one place.** A mixture's compiled
  mass and charge are its first species', which was harmless while a mixture could only be
  stepped as densities. Once a trajectory model may be a mixture, every consumer that flies
  "the" ion - preview, the viewport, stills, sections, the regime profile, the comparison,
  every figure of merit - would fly the first species and report it as the model's.
  `IonSpecies.FromModel`, where each of them gets its ion, refuses a flown mixture by name
  (`REGIME_INVALID` at `/species`, pointing at `einzel run`), so a consumer added later is
  refused without being remembered. **That was not enough, found by a test failing**: the
  figure registry returns nothing before it reaches an ion for a cloud figure on a model
  with no cloud, and one figure catches a refusal as "no figure". Both would read as a
  figure that could not be computed. `FiguresOfMerit.Measure` and `Evaluator` now ask at
  their entry.

  | check | result |
  | --- | --- |
  | m/z 100, 400 and 225 (2+) at 10 V per charge across 40 mm of no field | flight times in the ratios 2 and 1.5 to 12 figures: the square roots of the mass-to-charge ratios, with no physical constant in the test |
  | the same from rest across 20 mm of 20 kV/m | the same ratios to 9 figures |
  | a species against the run of that ion alone | flight time equal to the bit; cloud and recorded summary the same document; crossings file the same bytes, 60 rows |
  | a species named `M+H/2` | reported under that name, filed as `species1` |
  | `preview`, `render still`, `render section`, a figure of merit | refused at `/species`, naming `einzel run` |
  | `estimate`, `report`, the terminal | each species billed and listed |

  Different from a mixture stepped as densities, and each refused or relaxed by name: a
  mobility is not needed, a population is optional and only reported, a `rate` on a species
  is refused, and `direct` or `pic` space charge is refused since that packet has one mass.
  A sequence with phases of both kinds is still refused for a mixture.

  `TrajectoryMixtureTests`, thirteen cases. **Eighteen deliberate breaks, each failing a
  test** (the eighteenth is the results view running before it refuses): every species flown with the first one's mass or charge; the single-ion guard
  removed, and the figure registry's; species files sharing a name, always named by place,
  or named raw; a rate, a negative population or space charge accepted; the estimate
  billing one species; the report or the terminal omitting them; the population not
  reported; the run claiming a flight time; the note dropped; mass-to-charge reported
  without the charge. Two older tests asserted the refusal this lifts and were updated.

  **Not done**: species that push on one another as trajectories; a picture, a preview or
  a figure of merit of a mixture (refused); one combined spectrum file across species; and
  the mesh companion is solved once a species where once would do. The shell's results
  view refuses such a model before it runs it, so nothing is stored behind the refusal. No existing model is
  affected: the single-ion path is the same code in a function, and the solver-behavior
  version stays at 15.

- **A cloud's ions are flown on every processor.** `FiguresOfMerit.FlyCloud` flew ion 1 to
  its end before launching ion 2, on one thread, though each ion is flown alone: its own
  launch, its own collision stream, its own birth, its own record of planes, through a field
  that is only read. PERF-4 calls the ensemble "embarrassingly parallel" and the loop was
  not.

  **Flown across cores, said in order.** The flights go to `Parallel.For` and keep their
  results by ion index; everything said about them afterwards - arrivals, the loss table,
  recorded crossings, each warning a caller hears - is assembled on the calling thread in
  the order of the ions, by the code that assembled it before. So the cloud is the serial
  cloud to the bit whatever the thread count, and a caller's warning sink is never called
  from a pool thread. A flight that throws is kept and the first ion's failure is the one
  thrown, as itself and not as an aggregate, which is what a serial flight meets. Clouds
  under sixteen ions stay on the calling thread.

  **Checked before building, that a field can be read from several threads**: no field or
  collision class holds unguarded instance state (the interpolants' kept cells are per
  thread already, and the leg's switch window is read and written atomically), and each
  ion born late gets its own time-shifted wrapper.

  | 4,000 ions, `einzel run`, i9-9900K (8 cores, 16 threads) | one thread | every processor | result |
  | --- | --- | --- | --- |
  | einzel lens, thermal cloud | 38.1, 38.2 s | 5.9, 7.1 s | ensemble document identical, 579 kB |
  | rectilinear trap, 2,000 ions (solve included) | 4.77 s | 2.1 s | identical |
  | thermalization, 240 ions in gas | 0.36 s | 0.33 s | identical |

  `CloudAcrossCoresTests`, ten cases: the same cloud on 1, 3, 16 and 64 threads for five
  models (96 ions with 1,556 collisions; 80 born over a period into an RF quadrupole; 160
  with two recorded planes, 320 crossings; 64 through the solved einzel lens, with its
  warning heard once; 200 through the slit, 65 lost on named jaws), every event, arrival,
  loss, count, crossing and warning compared exactly; that several threads do fly when
  allowed and one does when not; and that of three failing ions the first's exception is
  thrown, on 1, 3 and 16 threads, with a later ion made to fail sooner. **Six deliberate
  breaks, four failing a test**: the thread count ignored, small clouds sent to the pool,
  results assembled in the order flights finish, failures thrown from the pool, and the
  last failure reported in place of the first. **Two pass, and are said**: a pool used
  with one thread allowed, which is the same flight, and one plane record shared by every
  ion - a race, which a test of equal outputs sees only when the threads happen to
  interleave, and did not in the runs made.

  **One test of mine tested nothing at first**: it made a flight fail by a launch that is
  not a number, and that is refused when the cloud is drawn, before any flight. A test hook
  (`BeforeFlightForTest`) now makes a chosen ion's flight fail.

  **Not done**: the viewport's bundle, the no-cloud energy sweeps and a space-charge
  packet's members are flown as before; `einzel estimate` bills a cloud as one processor
  would fly it and says so in its basis, since how far cores divide it depends on the
  machine; nested inside a parallel study the flights share the pool with the study's
  evaluations, which was not measured. No number moves, so the solver-behavior version
  stays at 15.

- **A stopped memory helper's failure reads what the helper wrote, not what had been read by
  then.** Main failed on Windows after an unrelated merge (#145) on
  `ChildProtocolTests.ACaseOutOfTimeSaysWhereItHadGotTo`, the test #141 added: the case that
  spins was stopped at three seconds having written eleven lines of where it had got to, and
  its failure said "the case said nothing of where it had got to". The lines were in the
  child's output; the test host had not read them yet. #141 runs the helper ahead of the test
  hosts for its one core, and a helper that spins there can keep a host thread waiting for
  that core from running for seconds on a loaded four-core runner. That is the likeliest
  cause and it was not reproduced here; what the log shows is only that the lines existed
  and were unread at the stop.

  The message was built at the moment the child was stopped, from the lines read so far. It
  is now built after the child's streams have been read to their ends, which is everything
  the child wrote before it was stopped, since a stopped child writes nothing. What must be
  read from a live child (its processor time, its threads, who else had the processor) is
  still read before the stop. A line read after the stop says so - "read 1.2 s after it was
  stopped" - since a host that far behind is itself a sign of a machine with nothing to
  spare; and only the stopped case's own lines are listed.

  `AStoppedCaseReadLateStillSaysWhereItHadGotTo` makes the host late on purpose (a test-only
  `ChildBudget.ReadsLate` of four seconds against a two-second case) and requires the lines:
  it fails with the message built from the lines read before the stop, and passes now. The
  22 protocol tests pass. No engine code changed.

- **SPEC Amendment 59: magnetic fields are in the platform, and r06 does not mention them.**
  Owed since the uniform magnetic field shipped (PR #71, schema 0.15) and said to be owed
  in SPEC's own R2 entry. The amendment records that r06 names no magnetic field anywhere,
  what was built and that it cost nothing below the library an electric device had not
  already cost, the closed forms it is held to, what is refused by name and why, and what
  an imported or solved B, a fringe, `v x B` under space charge and relativistic motion
  would each need. It recommends r06 say that the field an ion moves in is electric and
  magnetic and that its rules for one apply to both. No code changed.

- **The bundle a picture draws is flown on every processor too.** The viewport, `einzel
  render still` and `einzel export --mesh` fly a model's whole declared cloud to draw it -
  2,000 ions for the rectilinear trap, each flown twice, once to learn its length and once
  to record it - and did so one ion after another on every redraw. The flights now go to
  every processor, as a run's cloud does since the entry above, and by the same rule: each
  member's flight is kept by its index, and the paths, the tally of arrivals, the stop
  marks and the warnings with how many paths each was on are assembled on the calling
  thread in member order. So the picture is the one-thread picture.

  | `einzel render still`, solve and rasterizing included, i9-9900K | before | after |
  | --- | --- | --- |
  | rectilinear trap, 2,000 ions | 4.7 to 5.3 s | 2.3 s |
  | einzel lens, 400 thermal ions | 5.1 s | 2.1 to 2.3 s |

  `CloudAcrossCoresTests.ThePicturesBundleIsTheOneThreadBundle`: for the five models of
  that class (gas, births into an RF drive, recorded planes, the solved lens, the slit) the
  whole viewport outcome as a document is the same on 1, 3, 16 and 64 threads, with more
  than sixteen paths that do not all end alike. Assembling the paths in the order flights
  finish fails all five. The 332 viewport, still and detector tests and the 71 shell tests
  pass. **Not tested**: which failure is thrown when several members' flights fail (the
  code is the cloud loop's, which is tested there). **Not done**: the one drawn path of a
  model with no cloud is still flown twice, which is most of an Astral redraw.

- **The ring stacks' corner nodes are off the grounded wall, by moving the mesh, and their
  numbers are re-measured.** Eleven shipped solved elements still carried
  `mesh.node-on-shared-face` after their electrodes were carried a cell past the wall: the two
  funnels, the traveling-wave guide and four of the examples built on them, with three or four
  nodes each where a ring's side face crosses the wall on a line of nodes, and the einzel lens
  and the Paul trap with its two examples. The entry that left them offered a choice - move
  the geometry, or have the check pass over a face that crosses a wall. Decided: the check is
  right. Nine of the eleven are cleared, and the check is untouched.

  **Where the nodes were is arithmetic.** A mesh rounds its interval count up to a power of
  two, so the funnel's columns are 52 mm / 256 apart, not the 0.25 mm asked for, and land on a
  ring face (every 2 mm, and 0.5 mm after) at 6.5, 26 and 32.5 mm; the guide's are 28 mm / 512
  apart and land at 7, 14 and 21 mm; the PNNL funnel's are 114 mm / 512 apart from -2 mm and
  land at 26.5, 55 and 83.5 mm. The funnel's fourth node is (0, 12) mm, where its first ring's
  inner face, on row 48, crosses the entrance wall.

  **`meshShift`, a tenth of a cell, as `astral-3d` has `meshShiftZ`.** A derived parameter in
  each document (`cellSize / 10`, or its negative), added to both axial bounds of the solve, so
  the spacing is what it was and every column is a tenth of a cell from where it stood. The
  columns and the faces then differ by a fixed remainder - in the funnel, in units of
  1/640 mm, `130 k - 16` is never `1280 r` or `1280 r + 320`, since 10 divides the one side
  and not the other - so it is no face on a column and not merely few, and the nearest miss is
  0.03 of a cell, thirty times outside what `mesh.face-beside-node-plane` looks for. The sign
  is chosen per document so nothing ends up outside its solve: negative in the funnel (its
  source is at x = 0) and in the PNNL funnel (its density grid starts at `domainMinX`),
  positive in the guide (its detector is at the far wall). The funnel's top edge is also
  `outerRadius + meshShift`, a tenth of a cell inside its rings, which takes the row off the
  first ring's inner face. The five examples built on the funnel and the guide carry the same
  edits, `traveling-wave-ballistic` included, which tripped on nothing because its rings hold
  nothing.

  | nodes on a grounded wall | before | after |
  | --- | --- | --- |
  | `ion-funnel`, example `ion-funnel-rf` | 4 | 0 |
  | example `ion-funnel-no-rf` | 3 | 0 |
  | `pnnl-ion-funnel` | 3 | 0 |
  | `traveling-wave-guide`, examples `traveling-wave-guide`, `-capture` | 3 | 0 |
  | examples `paul-trap-held`, `paul-trap-ejected` | 35 | 0 |
  | `paul-trap` | 35 | 35 |
  | `einzel-lens` | 148 | 148 |

  None gained `mesh.face-beside-node-plane`, and the guide's twice-the-cell companion solve,
  which had warned too, is clean. `FaceOnNodePlaneSurveyTests` lost eight rows with it: the
  ring faces on interior columns are gone as well (16 elements to 8), and the PNNL funnel's
  mask no longer differs from the exact comparison's, where it had in 200 places.

  **It is a different solve, and this is what moved**, each measured on the same build before
  and after (`origin/main` at 6e54e25 against this branch):

  | | before | after |
  | --- | --- | --- |
  | PNNL threshold at 10 / 15 / 20 / 25 / 30 Vpp | 0.16548 / 0.58396 / 0.91111 / 0.97255 / 0.99020 | 0.16410 / 0.57755 / 0.91956 / 0.97624 / 0.99148 |
  | guide, wave speed against 3000 m/s declared | 3002.6 (0.09 %), reversed -2987.3 | 2989.1 (-0.36 %), reversed -2994.6 |
  | guide, `einzel run` flight time | 8.724843 us | 8.728686 us |
  | guide, transit at 0.6 to 1.4 of the wave speed | 8.754 to 8.875 us, spread 0.150 | 8.752 to 8.868 us, spread 0.140 |
  | example `traveling-wave-capture` | 8.697450 us | 8.696941 us |
  | guide at a third of the amplitude, spread | 3.373 us | 3.364 us |
  | guide, arrivals of 12 at 0 / 100 / 200 / 400 / 800 V of confinement | 5 / 2 / 4 / 3 / 2 | 5 / 2 / 5 / 2 / 2 |
  | the same at half the frequency, 200 / 400 V | not re-run (recorded 1 / 1) | 2 / 1 |
  | funnel, `einzel run` flight time | 28.779085 us | 28.648106 us |
  | funnel, exit radius and radial speed, vacuum | 1.588 mm, 864.6 m/s | 2.446 mm, 2390.5 m/s |
  | funnel in 1e-2 mbar | 1.560 mm, 1015.3 m/s, struck | 1.916 mm, 350.2 m/s, struck |
  | funnel in 1e-1 mbar | 0.138 mm, 166.9 m/s | 0.135 mm, 166.8 m/s |
  | funnel, entry at 9 and 11 mm | lost on ring-22, ring-10 | lost on ring-23, ring-12 |
  | example `ion-funnel-no-rf`, where it strikes | 19.596722 us | 19.610275 us |

  The PNNL curve moves by at most 0.008 (at 20 Vpp) and its 50 percent point is still near
  14 Vpp; the register's headline row now carries the new five and keeps the old. The wave
  speed's "0.09 percent" was the luckier of two readings that already disagreed by half a
  percent between the two directions; it is 0.36 now and the two directions are closer. The
  examples' expectations did not need to change: `traveling-wave-ballistic` is still
  18.000000 us, capture is 3.4 percent from its 9.0 us against a 10 percent tolerance, and
  the funnel pair still goes from transmitted to lost on a ring.

  **The funnel's exit radius was never a converged number, and this is how that was found.**
  It moved by half again for a tenth of a cell, so the same ion was flown on five meshes:
  shifts of 0, 0.05, 0.1, 0.2 and 0.3 of a cell put it out at 1.59, 2.41, 2.45, 0.02 and
  0.66 mm, with flight times from 27.4 to 28.8 us. It arrives every time. Where in its RF
  bounce it crosses the exit plane is set by the last rings' field more finely than a 0.25 mm
  cell holds it, so the vacuum row of the gas table was one draw, and `docs/pressure.md` now
  says so beside the new one. The damped row barely moved, which is the same statement from
  the other side.

  **The Paul trap's examples are cleared and its template is not, with a measurement behind
  the difference.** The examples' ring is a rectangle; carried a cell past the wall,
  `einzel run --json` and the exported field are the same value for value. The template's ring
  is an outline, and with its two outer vertices at `ringOuterRadius + cellSize` it trips on
  nothing and 27 of 28 Paul trap tests pass, the other being the one that asserts the warning.
  But the solve then differs by rounding, and the holed variants' edges are chaotic: the
  two-hole edge bisected at 758.59 to 758.79 V reads 757.62 to 757.81, the 200-cycle strip's
  first lost and last held go from 759.25 / 761.50 V to 759.00 / 760.50, cloud edges move in
  the fourth decimal inside their intervals, and one control of the ideal trap moves (beta at
  a 1.6 mm launch, 1.16453 to 1.16952). No conclusion changes. Most of the endcap-hole
  tables were measured by hand and are in no test, so clearing the warning means re-running
  that study, and it was put back. The lens is left on purpose, as before.

  **Tests.** `SharedFaceCorpusTests` pins two elements where it pinned eleven, holds the three
  templates to the same solve bit for bit against their electrodes cut back flush (76, 233 and
  175 nodes flush, none carried past), and has a new control,
  `WithItsMeshShiftRemovedARingStackTrips`: each of the three templates and four examples
  trips on nothing as shipped and on exactly 4, 3 or 3 nodes with the shift set to nothing,
  the counts being the arithmetic above. Setting the funnel template's shift to nothing fails
  it, the bit-identity case and the pinned table, and nothing else in the class. The detector
  itself was not mutated here; `GroundedFaceNodeTests` holds it.

  **Got wrong on the way.** The first plan for the funnel's top edge was
  `outerRadius + meshShift` with a positive shift: 16.025 mm at a 0.25 mm cell is 64.1
  intervals, which rounds to 128 and doubles the rows - the trap `docs/numerics.md` already
  records for this same funnel. Caught on paper; the shift is negative there. The guide's
  arrival counts were first re-taken through `einzel preview`, which read 6 of 12 at 200 V
  where the test's own flight reads 5: the edge is ragged enough that two tolerances count it
  differently, so the table is the test's method throughout. And the first account of the
  Paul trap said nothing of the ideal trap's moved; one control had, and the diff said so.

  **Not done.** The PNNL funnel's low-m/z cutoff was not re-measured: a hand study in
  trajectory mode, in no test, and already a realization on older collision streams. The
  Paul trap template, as above. The solver-behavior version stays at 15: templates and
  examples are documents, and a stored result of one of these models reads as drifted
  through its model hash, which is the right reason.

- **The volume solver's sweep runs on every processor, and its first measurement was mostly the JIT.** Recorded since the study-parallelism work as something to expect little from: the solve is memory-bandwidth bound. A helper session built it anyway on request: the seven-point red-black sweep, the residual and the transfers between levels shared out by rows on every level of 8,000 nodes or more (`SweepThreads`), with the residual's norm added up afterwards in node order and the Galerkin levels' twenty-seven point sweep left on one thread, since it reads its own color. **The answer is the one-thread answer to the last bit**, asserted on rediscretized and Galerkin solves, a driven build and the shipped templates at 2, 3 and 16 threads.

  | whole `einzel solve`, best of three | before | threaded | | one processor, before | threaded |
  | --- | --- | --- | --- | --- | --- |
  | `parallel-plate-gap-3d` | 1.33 s | 1.20 s | 1.11x | 1.43 s | 1.68 s |
  | `c-trap` | 3.18 s | 1.98 s | 1.61x | 4.48 s | 4.68 s |
  | `segmented-quadrupole` | 2.32 s | 1.22 s | 1.90x | 2.86 s | 3.18 s |
  | `astral-3d` | 9.74 s | 7.23 s | 1.35x | 15.97 s | 16.83 s |
  | `linear-ion-trap-3d` | 24.77 s | 16.52 s | 1.50x | 29.90 s | 31.78 s |

  **Reviewing the helper's work found that its 1.16x to 1.52x was recovering a loss it had made.** Its numbers reproduced. The control that had not been run was its code on one processor: the plate example took 2.30 s against main's 1.42, and the C-trap 6.13 against 4.38. Moving each loop over rows into a method of its own, so a row can go to a thread, leaves that method in the JIT's unoptimized first tier for much of a two-second solve: a long loop is swapped for optimized code while it runs, and a method called once a row is not. With tiered compilation off for the process both builds were equal on one processor and the threaded one took 1.59 s on the C-trap, 2.04x. The row methods and the stencil are now `AggressiveOptimization`, which gets the table above; the remaining 4 to 17 percent on one processor is stated. Switching tiering off for the whole CLI was measured and not done: it takes `einzel validate` on the C-trap from 243 to 428 ms, on every short command.

  `ThreadedSweepTests` (23 cases). Three breaks repeated in review, each failing: the size threshold ignored (1 test), the last row never visited (11), a threaded row sweeping the wrong color on some rows (20). All 628 field tests pass, the memory tests among them (their measuring children are pinned to one core and take the serial path, which allocates nothing). **Not done**: closing the one-processor gap; the plane solver; a Galerkin sweep in more than two colors so it could be shared out too. `docs/numerics.md`, `docs/lessons.md`.

- **An electrode may be a part read from a STEP file (schema 0.29), and files from a CAD program were the test.** Geometry import stopped at STL: a closed surface of triangles somebody else's program had already cut, with no unit in the file. STEP is what a CAD program writes for a solid, and it was the first thing on the list of what a SIMION user looks for. A `mesh` electrode's `file` may now be a STEP file (AP203, AP214 or AP242), told from its first line and not its name; from there on it is a mesh like any other, with the same offsets, scale, turns and holes.

  **Read by code written for the purpose, in `Einzel.Core/Geometry`, with no library linked** (LIC-1): a parser for the file's records (`StepFile`), the curves and surfaces as maps (`StepGeometry`), a face cut into triangles (`StepFace`, over `StepPolygon`), and the walk from a solid to its faces (`StepReader`). Faces on planes, cylinders, cones, spheres, tori and B-spline surfaces; edges that are lines, circles, ellipses or B-spline curves, rational or not. A face on anything else (a surface of revolution or extrusion, an offset surface) and an assembly of placed parts are refused by name, saying to export STL.

  **Closed by construction, which is the whole design.** An edge is divided into points once and both faces it lies between are handed those points, so two faces meet corner to corner; a face adds points only inside itself. A face is worked in its surface's own two numbers: its boundary becomes a flat polygon there, which is cut into ears and then put in shape. A face right round a cylinder or a cone is cut open along a line from one boundary to the other, both sides of the cut being the same points in space; one that reaches a sphere's pole or a cone's tip has the pole as a whole side of its polygon. The triangles face outward (a hollow's inward), so the signed volume under them is the solid's.

  **The file's unit is used.** A STEP file says what its lengths are in, so `fileUnit` is not required; given and disagreeing, the model is refused with both; a file that does not say must be given one. Its plane-angle unit is read too (a cone's half angle in degrees). `chordTolerance` is how far a triangle may stand from a curved face, a two-thousandth of the part when absent, with no circle cut into fewer than thirty-two sides, so a quarter-millimeter aperture in a 400 mm plate stays round.

  | solid written to the standard by test code | read back |
  | --- | --- |
  | box | 12 triangles, volume and area exact |
  | rod, 0.02 / 0.005 / 0.00125 tolerance on a radius of 10 | 196 / 396 / 792 triangles; short of pi r^2 h by 2.6e-3 / 6.6e-4 / 1.7e-4 |
  | cone cut off; whole cone, tip a seam's end or a one-point boundary | short by 2.4e-3 / 6.1e-4 / 1.5e-4; 3.2e-3 / 8.3e-4 / 2.1e-4, the two tips alike |
  | ball; the cap above a level and the rest below it | 3.3e-3 / 7.7e-4 / 1.9e-4; each the side its boundary's direction says |
  | torus; a quarter bend with a seam and with two boundaries | 5.5e-3 / 1.4e-3 / 3.6e-4; the quarter and not the three quarters, both ways |
  | plate with a hole; rod drilled across; cube with a hollow | over by the hole's flats, 1.8e-4 / 4.6e-5 / 1.2e-5; against a quadrature of what the hole removes; 2 shells, the hollow outside the part |

  Every one closed, every side of a triangle run the other way by exactly one other, corners on the true surface to 1e-12 of the size, middles of sides within the tolerance, and the shortfall a quarter for a quarter of the tolerance. The writer of those files (`StepSolids`) shares no code with the reader and works out which way each boundary runs from the standard's rule.

  **Then SolidCraft, a CAD program on this machine with a command line, wrote the files** (Mike's suggestion, and what turned a reader checked against my own files into one checked against somebody else's). Three lens tubes with rounded bore mouths (tori), chamfered edges (cones) and two holes drilled across the middle one (meeting it in rational B-spline curves) read closed on the first attempt, to SolidCraft's own measured volumes: 11127.15, 8596.86 and 37296.62 mm^3, within the tolerance's skin, areas within half a percent. The files and the script that made them are in `tests/Einzel.Core.Tests/Data/solidcraft`.

  **And a hyperbolic trap rod, which the first scope refused.** SolidCraft writes the extruded hyperbola as a `B_SPLINE_SURFACE_WITH_KNOTS`, and the reader had been scoped to analytic faces with free-form ones refused by name. Hyperbolic rods are what this lab's traps are made of, so B-spline surfaces were added: evaluated by the usual recurrence, a point's two numbers found by search (the nearest of a net of points, and the place the last answer suggests, each walked downhill). The rod reads to 1896.9885 mm^3 against SolidCraft's 1896.9933 at a 50 nm tolerance, short by a quarter for a quarter of the tolerance, its corners within a micrometer of the hyperbola (the spline's own departure from it).

  **Used, not only read** (by hand, through `einzel run` and `einzel probe`; files in the gitignored `ai/step`):

  | | result |
  | --- | --- |
  | three-tube lens, ray 1 mm off axis crosses at: 2-D template / 3-D tubes typed / plain tubes from SolidCraft STEP | 129.12 / 129.55 / 129.38 mm |
  | the same with rounded mouths, chamfers and pump-out holes | 131.50 mm |
  | quadrupole of four SolidCraft hyperbolic rods (one file, turned by quarter turns), potential 0.5 mm off axis at +-100 V | 1.5615 V; the same rods typed as prisms 1.5624; ideal 1.5625 |
  | a STEP plate in the corpus's plate example, in mm and in inches | flight 0.9105714201143789 us, the typed plate's to 1.7e-11 (in a test) |

  **Four things got wrong on the way.**
  - *Thirty thousand triangles for a rod.* Cutting ears off a polygon gives slivers, and halving a sliver's sides gives more slivers. Triangles are now put in shape by swapping the side two of them share (Lawson's flips) before and after each round of cutting, judged on a surface that is straight one way with that way squeezed flat, so a rod's side is strips from end to end: 196 triangles at the tolerance that gave 27,586.
  - *A flatness measure that was wrong both ways.* Measuring a side's middle against the surface point half way between its ends in the surface's numbers counts a sideways offset on a cone as standing off, and cut cones eight times finer than asked. Measuring against the surface point under the middle fixes that and breaks on a side between two points a whole turn apart, which are one point in space: no length, no sag, and a face left with a wedge missing. The second is used only for a side short round the surface.
  - *A rounding margin a billion times too wide.* The swap test's margins were 1e-9 of the quantities compared, and a boundary divided ten times finer than the tolerance needed fell under them: no swaps, 313,484 triangles where 3,280 serve. They are 1e-13, with the work bounded so that rounding cannot loop.
  - *A wrong unit ran out of memory.* Found by a deliberate break: lengths taken a thousand times too large made a tolerance ask for five million triangles a face. A tolerance that would cut one face into more than two million is now refused in seconds, saying to check its unit.

  Also on the way: a break script of mine was killed mid-run by the tool's time limit and left its break in the source (restored from a snapshot commit, and the script now runs against one); a leftover test process then locked the build so that breaks "passed" against the unbroken binary, the third time in this project a mutation has passed on a binary that did not contain it; and I stopped test processes by name where I should have stopped my own by id, which crashed one of a helper's test runs (it reran clean).

  `StepReaderTests` (31 cases) and `StepElectrodeTests` (6, through the command line: units, tolerance, refusals at the file, the file hashed into the manifest and drift on a changed one, a SolidCraft tube probed in its wall, bore and drilled hole). **Twenty-six deliberate breaks, twenty-four failing a test**: the unit ignored, an inch's factor dropped, units allowed to disagree, the angle unit ignored, a hollow's flag ignored, a face's sense ignored, a turned spline face not turned back, the sphere-cap and torus-band sides swapped, edge and boundary direction ignored, holes not moved to the outline's turn, no refinement, no shaping pass, no squeeze along the straight, no minimum sides, an assembly accepted, the flatness measure taken the old way, and seven in the validator (tolerance not passed, allowed on STL or a typed shape or at zero, the unit exception unmapped, a misnamed STL needing no unit). Three of the tests were written because a break passed: a spline face straight along its first number, a boundary marked reversed, and the triangle counts. **Two pass, and are said**: the removal of a seam run out and back (the unwrapping handles a seam it is handed anyway) and the whole-turn guard in the flatness measure (the swaps remove such sides before it is asked); both are kept as written.

  **Not done**: surfaces of revolution and extrusion, offset surfaces, a face round a closed B-spline surface with no seam, assemblies, IGES; any CAD program but SolidCraft (others write the same records in other habits, and none has been tried); a STEP part's memory in the solve's memory statement; a STEP import is three to four times slower to mesh than the same part typed (87 s against 21 s for the lens), all of it the triangle surface's distance queries, as for STL. No existing model is affected and the solver-behavior version stays at 15.

- **A space-charge timing test measured its first case cold.** `ParticleInCellTests.TheCostStopsGrowingWithTheSquareOfThePacket` failed the Linux run of the STEP import pull request, which touches none of that code: the direct sum read 3.436 s for 250 macroparticles and 0.064 s for 500, so the ratio it asserts must rise fell from 2.89 to 0.50. The first packet flown paid for compiling the method and whatever else a process does once. Each method is now run once unmeasured before the four that are timed. The assertion is unchanged. Not reproduced locally; the numbers are the runner's own.

- **A magnetic field can be read from a file (schema 0.30).** R2's first open item and
  Amendment 59's first "not built": a B map. `importedMagnetic` is a field element naming a
  VTK ImageData (`.vti`) file of three components a node on a regular grid, ASCII (the
  subset the gas import reads), with a **required** `fileUnit` (`T`, `mT`, `uT`, `G`, `kG`:
  the pressure field's argument, since gauss read as tesla is a field ten thousand times too
  strong that still looks like one), an optional `array` and an optional `offset`. 0.30, since
  0.29 is the STEP file's, which merged first.

  **Read by the validator and held by the compiled model, which is not where the gas import
  reads.** A gas field is resolved by each consumer, in `Einzel.Io`, and each consumer that
  forgot was a defect of its own (the figure-of-merit path, the pictures, `compare`). A mesh
  electrode's STL file is read where the model is compiled, so every consumer holds it. The
  map follows the mesh: `CompiledField.ImportedFlux` holds plain arrays in tesla, and the
  37 call sites of `ModelValidator.Validate` and 16 of `FieldAssembly.Build*` needed no
  change, because there is nothing for them to remember. A model not read from a file has no
  folder to look in and is refused at `/fields/N/file`; a compiled element with no samples is
  refused by the assembly; neither is ever flown with the magnet left out. It cost one move:
  the ImageData parser went from `Einzel.Io` to `Einzel.Core` (`ImageDataText`), which the
  validator can reach, and `Einzel.Io.VtkImageData.Read` calls it, so there is one parser
  and one stated subset. The 95 Io tests and the gas tests pass unchanged.

  **The field is the declared magnet's machinery with a different inside.**
  `SampledMagneticField` reads each component through the tricubic interpolant a solved
  potential is read with (ACC-3), and `BoundedMagneticField` around it is the file's box:
  zero outside, the faces one declared discontinuity member the integrator lands on, B read
  on the side of the face a step started on. Nothing in the integrator changed, and no
  flight of any existing model moves: the solver-behavior version stays at 15.

  **A cubic is not interpolated exactly, and the task that asked for this said it would be.**
  The interpolant is Catmull-Rom, whose slope at a node is a centered difference. Measured
  against fields SAMPLED from closed forms, never solved ones:

  | sampled field | where | result |
  | --- | --- | --- |
  | uniform | anywhere | to the bit |
  | linear | every cell | 1.8e-15 T of about 3 T |
  | at most quadratic along each axis | cells with a whole stencil | 1.2e-15 T |
  | the same | the outermost cells | 2.2e-3 T, the control |
  | `c x^3` | whole stencil | off by `c h^3 t (1 - t) (1 - 2t)` to 4.5e-16 T; peak 6.7358e-4 T against `c h^3 sqrt(3)/18` = 6.7358e-4 |
  | smooth, no polynomial | interior, 8 to 64 intervals | order 3.11 / 2.99 / 3.05 |
  | the same | first cell along x | order 2.04 / 2.01 / 2.00 |

  So the error of a cubic is a closed form and the test asserts that form, which is a sharper
  statement than exactness would have been. And **the outermost cell is second order**: its
  stencil reaches a node the file does not have, continued in a line from the last two. An
  ion entering a map crosses that cell, so the box's faces belong where the field is small.

  | flight, m/z 100 | expected | measured |
  | --- | --- | --- |
  | samples of a uniform 0.5 T, quarter turn, 1 and 4 kV | r = 91.057211322 and 182.114422644 mm, T/4 = 3256.031345 ns | every printed digit |
  | the same against the declared magnet in the same box | one flight | steps (113, 116), time and state equal to the bit |
  | a 40 mm box of 0.5 T crossed face to face | turn asin(L/r) = 0.454801792797 rad, exit y -9.256137162 mm, end y -21.480915507 mm, 1849.413816 ns | every printed digit; each face landed on once; 39 steps, 0 refused |
  | `B_z = g x`, 4 T/m over 50 mm | v_y = -(q g / 2m) x^2 = -4824.266601 m/s | 2.0e-14; speed kept to 1.7e-14 |
  | corpus `magnetic-sector-imported`, samples in mT | 15 mm / v + pi m / (q B) = 6.853527231692463 us | 6.853527231692473 us, the declared sector's own digits |

  **The edge is said on every run.** `field.imported-magnet-edge`, Qualified, gives the
  map's size, its peak and the largest |B| among the samples on the box's faces: a field
  that has not decayed there is a jump the instrument does not have. A map whose face
  samples are all zero says the edge is no jump. **The file is a run input** (PRJ-3): its
  hash is in the manifest's `inputHashes`, `einzel verify` reports drift after an edit, and
  a run after the edit reads the edited bytes (the sector at 501 mT lands on the closed form
  for 0.501 T), since the file is hashed on every compile and parsed only when it differs.

  **Every place that asked for the uniform kind by name**, found by grep and widened through
  one question, `CompiledField.IsMagnetic`: the space-charge and diffusive refusals, the
  `birthWindow` refusal, the phase-changes-a-magnet refusal (now also a phase that moves a
  map's `offset`), `einzel compare`, the probe's applied range, "can anything turn this ion
  round" (`TurnsAnIon`: a map of zeros cannot), "can anything accelerate it" (no), the
  wrong-kind property refusals, the detector shadow (a map's box is covered as a region),
  and the list of types in the unknown-type error. A `region` on a map is refused: the
  file's box is its extent.

  **Got wrong on the way.** The offset test in the model tests used samples of a uniform
  field, which read the same wherever they are asked, so not subtracting the offset passed
  it; a linear field with an offset catches it. The first flight test asserted that all the
  straight flight after the box was taken as analytic drift; 1.4 mm of it is stepped, as it
  is leaving a declared magnet at an angle, and the assertion was mine to withdraw. A test
  elsewhere (`EverySolvedElementKindHandsOutLeaves...`) lists every field kind and fails on
  a new one until it is placed, which the filtered test run did not include and the
  mutation of the probe's range led to. And six mutations written as `if (false)` did not
  compile (unreachable code is an error here), so for one pass they tested nothing.

  `SampledMagneticFieldTests` (11), `ImportedMagneticFlightTests` (4),
  `ImportedMagneticModelTests` (23 cases). **Thirty-three deliberate breaks, thirty-two failing a
  test**: the offset not applied to the point, or to the box; the unit ignored, or not
  required; non-finite samples, one or two components, fewer than three nodes an axis, a
  spacing of nothing, each accepted; the named array ignored; the reader's refusals not
  carried to the element; the file not recorded as an input; held samples answered without
  asking the hash; samples re-parsed each compile; each of the diffusive, space-charge,
  birth-window, compare and moving-phase refusals asked of the uniform kind only; a map
  never, or always, able to turn an ion; a map able to accelerate one; a region accepted;
  map properties accepted on other kinds; the no-folder refusal removed; the assembly
  building a sample-less map as no magnet; the box's face not a member; the warning not
  raised, or Provenance; the face peak taken over every node; a component read from the
  wrong samples; the map acting nowhere for the drift; a map of zeros declaring its box; the
  probe's range not skipping a map. **The survivor** is the single-member read of a bounded
  magnet's box (`MagneticMemberDistanceToDiscontinuity`), which the integrator does not
  call: it reads every member at once, and breaking that read fails the face-to-face flight.

  **Not done**: a map turned or scaled; binary VTK; an (r, z) map revolved about an axis; a
  divergence-free interpolant (each component is interpolated alone); a higher-order rule in
  the outermost cell; the map's memory in `einzel estimate` (48 bytes a node: the samples and
  the interpolant's copy); an outline for the magnet in a picture; the detector-shadow
  treatment of a map, which is the declared region's and has no test of its own; and B with
  space charge, a density or a birth window, refused as for the declared magnet.

- **Several starting populations in one model: a species may carry its own source (schema
  0.31).** Since 0.28 a trajectory run may list `species` and fly each through the one solved
  field, but every species started from the model's one `source`, so "several clouds in one
  model" - recorded in the first review as "one Gaussian cloud per model" - still meant
  several models. Each entry of `species` may now carry a `source`, the same object the
  model's is, `cloud` included, which stands in place of the model's for that species. A
  species with none starts from the model's. Two species may have the same mass-to-charge
  and different sources, which is how two clouds of one ion are written.

  **Still one implementation of a run, and of every check of a source.** A compiled species
  carries its source where it declares one, and `CompiledModel.ForSpecies` hands back a
  model whose source fields (position, direction, potential, energy offset, cloud) are that
  species'. Everything that reads a source reads those fields - the run, the cloud, the
  birth window, the recorded planes, the detector's shadow, the estimate - so nothing
  downstream learned that there may be several. Enumerated by grep, not from memory:
  seventeen files outside the model's own assembly read the source fields, all through the
  compiled model, and none reads the document's `source` directly. The validator's checks are the same functions too: a
  species' source is validated by `ValidateSource`, and the compiled checks (inside a
  conductor, behind a detector plane or a further plane, launched away with nothing to turn
  it, a beam in a run that flies, a birth window past the limit) are run on the model that
  species is flown as; an error written against `/source/...` is then moved to
  `/species/N/source/...` and opens with the species' name. Only what is about the source
  is kept from a species' model, so a refusal about the mixture is said once.

  | check, in no field, m/z 250 at 10 V | result |
  | --- | --- |
  | two populations of one ion 40 and 30 mm from the plane | 14.397409258030283 and 10.798056943522713 us, ratio 1.3333333333333333 against 4/3 |
  | each against the run of a model with that ion and that source | flight time and its whole envelope the same document |
  | three species: the model's source (40 ions, 300 K), one of its own (70 ions, seed 11, 600 K, 0.4 mm, a 2 us birth window, 2 percent high) and one of its own off axis (25 doubly charged ions at 25 V) | each one's cloud and plane record the single-source model's as documents; crossings files the same bytes, 40, 70 and 25 rows |
  | one cloud, same seed, at two sources 3 mm apart across the beam | every ion ends 3 mm from its twin, to 1e-9 mm |
  | a 0.28 mixture (three species, 60-ion thermal cloud, birth window, one recorded plane), this build against the commit before | `einzel run --json` identical but for the timestamp, model hash included; the three crossings files the same bytes |

  **Decided.** The model's `source` is required unless every species carries its own, and
  the refusal names the species that have none. It is refused when every species does carry
  one, since nothing would start from it. Where the model declares none, the compiled
  model's own source fields are the first species', as its mass and charge already were,
  and an error about them is located at `/species/0/source`. The result gives
  `sourcePositionMm` for a species with its own source and omits it otherwise, so an older
  mixture's result document is the one it was; the terminal says "from its own source at".

  **Refused where a density is stepped, by reading the code and not by preference.** A
  diffusive mixture seeds every population from one shape (`DiffusionRun.SeedEach`, whose
  remarks say why, and whose shape the memory statement and the seed-loss warning are
  written around), and every beam shares one shape. A `source` on a species there would be
  read by nothing, so it is refused at `/species/N/source`, naming the species. Supporting
  it means a shape, a seed loss and a beam shape a species, with the memory bill to match;
  not done here.

  `SpeciesSourceTests`, fifteen cases. **Twenty deliberate breaks, each rebuilt and run
  against the committed sources, each failing a test**: `ForSpecies` ignoring the species'
  source, or keeping the model's cloud, potential, energy offset or direction (one test
  each for the last three; the energy offset was not held by any test until a source was
  given one); the compiled checks not run per species; a species' errors left at `/source`;
  the density refusal removed; an unused model source accepted; a population on a species'
  cloud accepted; the first species' errors left at the model where there is no model
  source; the missing-source refusal not naming the species; a moved error not naming the
  species; everything about a species' model repeated and not only its source (caught by a
  case added for it: a space-charge refusal said once); the result or the terminal not
  saying where a species started, or the result saying it for every species; a model source
  not required; a species' source attached to nothing; the birth window not checked per
  species.

  **Not done.** A source per species in a density run (refused). Species that act on one
  another as trajectories. A picture, a preview or a figure of merit of such a model:
  refused by name, as for any mixture flown as trajectories, so the window draws none of
  these populations. A sequence phase that changes a parameter a source is written over
  still does not move the source, for a species' as for the model's. Two diagnostics that
  need "a" source potential use the model's, or the first species' where the model has
  none: the bounded-region step warning's fraction of the beam potential, and `render
  surface`'s flatness threshold. No shipped template or example declares a species source,
  so no published number moves and the solver-behavior version stays at 15.

- **Space charge runs in a magnetic field: the packet integrator applies v x B.** A declared
  `uniformMagnetic` element with `"spaceCharge": "direct"` or `"pic"` was refused in two
  places, the validator and `PacketIntegrator.Fly`, because the packet integrator evaluated
  E alone. Both refusals are gone and the force is applied. A density in a magnet, a phase
  that changes B, a fringe, a birth window beside a magnet and `einzel compare` are refused
  as they were.

  **Carried over, not written again.** The packet integrator evaluates its Dormand-Prince
  stages itself, but each stage's derivative was already `DormandPrince54.Derivative`, the
  function the single-ion path steps with, so the cross product and its sign are one piece
  of code. What was added is what that function has to be told and what a magnet does to a
  step: each member's side of every magnet face, taken at the start of a step and handed to
  all seven stages; a twentieth of a cyclotron turn of the member in the strongest B, as
  part of what the field allows a step (so a turn faster than twenty smallest steps is an
  underflow, as there); and the three rules below for a hard edge. With no magnet none of
  it is computed and every call is the one it was.

  **What a packet cannot do is land on a magnet's face**, since the step is shared and each
  member reaches a face at its own instant. It does what it already did at a declared
  electric discontinuity, stops short of the first arrival, and three things make that
  right for B. The step ends no later than the first member can reach a face, from its
  speed and its acceleration (`2d / (v + sqrt(v^2 + 2 a d))`), so a member released from
  rest is held too. A member within a picometer of a face is stepping through it and is
  asked which side it is going to a nanometer ahead, and its distance to the next face is
  taken there. And a step that carried a member through a face anyway is refused after the
  fact and cut short of the crossing.

  | check | expected | measured |
  | --- | --- | --- |
  | six members far apart, one real ion between them, 0.37 / 1 / 3.25 turns | each on its orbit: radius m v / (q B), period 2 pi m / (q B) | 1.8e-11 / 3.8e-11 / 5.2e-10 of a radius; the same against the single-ion integrator |
  | two like macroparticles 1 mm apart, center of mass on an orbit of its own | rigid rotation about the midpoint at W = -s (w_c / 2)(1 - sqrt(1 - 4 w_E^2 / w_c^2)), w_E^2 = 2 k Q^2 / (M d^3): -25,465.57 rad/s, clockwise for B along +z | -2.513274123 rad after 7.6 cyclotron periods against -2.513274123; separation to 9e-14; the mirror image for B along -z |
  | 24 macroparticles pushing on each other, 20 cyclotron periods | kinetic plus mutual potential energy constant | 6.8e-9, with 27 percent of it traded |
  | 180 degree hard-edge sector, four members, one in at 37 degrees | the mirror point, after 2 (15 mm) / v_x + (pi + 2a) / omega | 1.0e-11 of a radius, 3.0e-12 in time, no step refused |
  | the cyclotron example as a packet, landing on its detector plane | (7/6) pi m / (q B) | 1.1e-10 to 1.6e-10 |
  | at rest 5 mm in front of a 2 mm magnet, in a uniform E | v_y = -omega L = -964.853320 m/s | -964.853320 |
  | the same in an E rising from zero, first step named as 40 mm of travel; from outside and from inside the magnet | the same | -964.853320 |
  | head on at 43 km/s through the 2 mm magnet, tolerances 1e-12, 1e-6, 1e-2 | the same, speed unchanged | -964.853320; speed to 4e-13 |
  | a magnet of zero flux density round a pushed packet | the flight with no magnet | equal, exactly |

  The two-ion rotation is the exact solution and not the drift approximation: the weight is
  chosen so the exact rate is 5.6 percent from E / B over d / 2, and the test asserts that
  it is.

  **A packet with no magnet is what it was.** Four pushed packets (a uniform field, a
  half-space mirror, an RF quadrupole, free flight on a particle-in-cell grid) were flown on
  the commit before and on this one and every member's time, position and velocity hashed
  with the step counts: identical to the bit. That is a comparison of two builds on one
  machine and is not in the suite, where pinned bits would differ between Windows and Linux
  (`Math.Pow` in the step controller); what the suite holds is the zero-flux control. So the
  solver-behavior version stays at 15: nothing that could be computed before comes out
  different, and what is new was refused.

  **Three things found by building it, each of which changed the design.**
  - *A landing on a detector plane was on the chord.* The first run through the command
    line put every ion of the cyclotron example 1.4e-5 late. The packet lands a member where
    the straight line between a step's two ends meets the plane, exact for a straight flight
    and a sagitta short on an arc. A member in a non-zero B is now landed by bisection along
    the cubic through the step's ends with their velocities and accelerations: 1e-10. Only
    there, so every other landing is unchanged. **The same error is in every packet landing
    from an accelerated flight in an electric field, and is left**: fixing it moves every
    published space-charge arrival time.
  - *Particle-in-cell would have pushed along where the bunch used to lie.* It refreshes its
    grid when the packet's RMS radius has moved, and a magnet turns a bunch with the beam at
    constant radius. The integrator now tells the self-field when its field is magnetic
    (`ISelfField.FollowOrientation`), and `ParticleInCell` then also solves again when the
    packet's covariance has moved by more than the refresh tolerance times its trace. Never
    called without a magnet.
  - *The check after a step, and the cap on the step from a face, were each added because a
    test did not fail.* A ramp test written to show a member carried through a magnet passed
    with the check removed, and then failed with it in: a box is one surface, in and out, so
    a member carried clean through changes no sign. The check now also asks the straight
    line a member outside every magnet took. And the fast-ion test passed with the cap from
    a face removed until its second member was moved away: a member about to arrive caps the
    shared step for all of them. With it moved, the uncapped flight comes out at -8,152 and
    -11,903 m/s against -964.85.

  **Got wrong on the way.** The first ramp test had its ion arriving at the magnet at
  220 m/s, where its cyclotron radius is half a millimeter: it does not cross 2 mm of half a
  tesla at all, and the test failed for physics. The first command-line test wrote a
  population as `2.4E+07`, which is not an integer. The mutation that takes B at one stage
  only runs for minutes, and the first batch of mutations stalled on it with the source
  tree still mutated; it is run apart under a time limit. And the energy test on the
  parallel loop passed with B left out of that loop, since B does no work with or without
  it; the orbit test now runs on both loops.

  **Twenty-three mutations, each failing a test** once those were fixed; the table is in
  `docs/magnetic-fields.md`. Two are worth their line here: `B x v` fails fourteen transport
  cases and **no command-line case**, because the cyclotron example's mirror-image orbit
  crosses its plane at the same instant; and stages that take B where they are, not on the
  side the step started, make the same flight by refusing steps, which only a count of
  refused steps sees.

  **Not done.** Image charges, and the magnetic field of the packet's own motion. A density
  in a magnet (no magnetized mobility), so no mean-field space charge there. A birth window
  or recorded planes with space charge, refused whatever the field. A packet's landing on a
  curved path in an electric field, as above. **Not tested**: a gas with space charge in a
  magnet (the sides are retaken after a collision by the same function as after a step,
  and no case runs it); a sequenced electric field beside a magnet with space charge
  through the command line; particle-in-cell in a magnet against the direct sum on one
  packet. **Not measured**: what crossing a face in some thirty steps costs a long run.

- **Image charges in a packet's self-field (schema 0.32).** The two space-charge methods that
  fly trajectories leave the electrodes out - the pairwise sum is a packet in free space,
  particle-in-cell a grounded box that travels with it - and the measurement in
  `ImageChargeStudy` had ranked what that leaves out as a percent where a cooled cloud lives
  and large within two millimeters of a rod. `"transport": { "spaceCharge": "direct",
  "imageCharges": true }` (or `pic`) now adds it, for a model whose field is one `solved3d`
  volume.

  **The image potential is harmonic, so it is solved for directly.** Laplace's equation on the
  element's own mesh, with the mask and cut links the applied field was solved with and minus
  the packet's free-space potential as the boundary value: at each fixed node, at the point
  each cut arm meets the surface, and on every grounded face of the domain; a mirror face has
  zero normal derivative. The mask is rasterized once with every electrode at zero and only
  its values are rewritten (`ImageChargeSolver3D`). The packet's charge is never put on the
  mesh, so a packet far smaller than a cell is no difficulty. The force `-q grad(phi_img)` is
  read through the tricubic interpolant and added by `ImageChargeField`, an `ISelfField` round
  the inner one; each macroparticle feels the images of the whole packet, its own included, and
  an absorbed member draws none and feels none.

  | between two grounded planes, error of the image field at the charge, of the nearer plane's pull | an eighth of the gap from a plane | a quarter |
  | --- | --- | --- |
  | 16 intervals across the gap | -8.48 % (2 cells) | -2.08 % (4 cells) |
  | 32 | -2.12 % (4 cells) | -0.51 % (8 cells) |
  | 64 | -0.53 % (8 cells) | -0.11 % (16 cells) |

  Against the series over both planes' images; second order, and a function of the cells
  between the charge and the plane. **In a grounded spherical cavity** of radius 16 mm,
  against the inversion in a sphere, `q^2 a s / (4 pi eps0 (a^2 - s^2)^2)`, with the charge
  along no axis of the mesh: -0.007 / -0.088 / -0.084 percent at s = a/4, a/2, 3a/4 on 32
  intervals, -0.003 / -0.005 / +0.013 on 64, +0.0001 / +0.002 / -0.016 on 128 (the last row
  measured once, not in a test). **Beside one grounded plane**, a slab's face between planes of
  nodes so every boundary value is a cut arm's, against `q^2 / (16 pi eps0 d^2)` at 1, 1.5 and
  2 mm: the worst of the three 4.18, 3.09 and 0.73 percent at 32, 64 and 128 intervals, with
  the box's own walls worth up to 1.3 percent by the estimate in the test.

  **Held between solves, and renewed between steps.** A solve costs what the applied field's
  does, so the potential is solved again when the centroid has moved a tenth of its clearance
  from the nearest conductor, the RMS radius has changed five percent, or five percent of the
  members are gone. Held, it is the image of the packet where it was: one charge falling
  between two planes from a quarter of the gap to an eighth gains -11.9 / -6.8 / -2.8 / -1.2 /
  -0.9 percent of the image energy it gives up at criteria of 0.2 / 0.1 / 0.05 / 0.025 / 0.02,
  in 4 / 6 / 13 / 27 / 34 solves. **The first version renewed it inside the evaluation that
  found the packet past the criterion, and measurement changed that**: a potential renewed in
  the middle of a step changes under the error estimate, which refuses the step - at 0.05,
  38 solves and 234 refused steps where between steps there are 13 and 29; at 0.02, 127 and
  645 against 34 and 9 (re-measured for this entry with the in-step renewal put back). So
  `ISelfField` gained `StepTaken` and `TravelLimit`, both with defaults that do nothing, and
  `PacketIntegrator` calls the one after each accepted step and caps its step by the other.
  **That is a change to the packet integrator the design had hoped to avoid, and it moves
  nothing with images off**: a direct and a pic run of a packet beside a plate, built on this
  branch and on the commit before it, give the same result document but the manifest.

  **Refused by name** at `/transport/imageCharges`: with any space-charge method but `direct`
  or `pic`; on a model with no `solved3d` element or more than one; where any element is a
  `solved2d` cross-section or axisymmetric solve (whose images are a line's or a ring's); and on
  a volume solved as half of a reflection. `spacecharge.image-charges` (qualified, every run)
  gives the solves, cycles, seconds, mesh, criterion and the largest image field against the
  field at the surface of a ball of the packet's charge and RMS size; an unconverged image solve
  is `spacecharge.solve-unconverged` and one that left a node outside its boundary range is
  `field.outside-applied-range`, both validity violations carried to the run. `einzel estimate`
  bills one volume solve at the measured rate for each tenth of the clearance at the source
  along the straight line to the detector, and says in capitals that the count is an estimate.

  **Nineteen deliberate breaks, each failing a test** (the boundary's sign, a cut arm valued
  at its node, the grounded faces left at zero, never renewing, either refresh criterion
  ignored, the force applied twice, an absorbed member drawing or feeling an image, images on
  with the switch off, each of three refusals removed, the softening dropped, no travel limit,
  renewal in the middle of a step, the unconverged count and the out-of-range count dropped,
  and the estimate billing nothing). **The out-of-range count passed every test first**, and
  `AnImageSolveOutsideItsBoundaryRangeIsAViolationOnTheRun` was written for it: it disturbs one
  node of each image solve through the solver's test hook, and only the image solves, since a
  disturbed applied field is refused before any packet flies. `ImageChargeTests` (17),
  `SpaceChargeImageChargeTests` (10).

  **Not done**: the move criterion and a coarser image mesh in the model format (the coarser
  mesh was measured: an eighth of the nodes and four times the error); starting a solve from the
  last; extrapolating the held potential along the path; a floating conductor; several volume
  elements. **Not measured**: any shipped template with images on, a driven volume, `pic` with
  images against a closed form. `docs/numerics.md`, "Image charges: the charge a packet draws
  onto the electrodes".

- **A redraw of unmoved metal meshes nothing, and each drawn ion is flown once.** The held
  solves of #117 answered the Poisson solve after a voltage edit, and a redraw still took
  0.5 s on the C-trap, 4.1 s on the Astral and 6.6 s on the 3-D linear ion trap: timed by
  phase (`PhaseClock`, read by `RedrawTimingHarness`), the wait was the conductor mask and
  cut links built from the geometry on every redraw before the held fields could be asked
  anything, the continuation into the conductors made again, the mesh findings asked again,
  each drawn ion flown twice (a scout to learn the flight's length, then the recorded
  flight), and each 3-D electrode's surface extracted again.

  **Built.** Inside a session a geometry is meshed once with electrode `k` holding `k + 1`
  volts, so the mask's boundary data names the electrode behind each fixed node and cut arm;
  the mask for any potentials is that operator with each name replaced by what its electrode
  holds (`HeldMasks`). It is used only where the metal is provably where it was:
  `ElectrodePlacement.Same`, the comparison the validator already made to refuse a stage that
  moves an electrode (moved out of the validator so the two cannot disagree), number for
  number over the grid, the edges or faces, the symmetry and every electrode in order, a part
  read from a file the same only while it is the same surface object. A solve with a printed
  board, or a mask whose numbers do not decode as whole electrode numbers, is built every
  time. A problem exactly equal to a held one is answered with that solution and the
  continuation made from it; which arms pass beside a face is kept with the mesh; an unmoved
  volume electrode is drawn as the surface it was. Each drawn ion is flown once
  (`RecordedFlight.FlyOnce`, `TrajectoryRecorder.ForPicture`): the recorder keeps every step
  until it holds eight times the points wanted, then doubles its spacing, and is spaced at the
  flight's length over the points wanted at the end. All of it counts toward the session's
  512 MiB and is let go least recently used first. With no session in the flow - every
  command line - the mask, the continuation and the surfaces are built as before and a solve
  is the same to the bit; only the one flight applies everywhere a picture is drawn.

  **Measured**, Release, one machine, through `ViewportCommand` inside a `HeldSolves`, each
  model in a fresh test process; before is the branch's base `d91b636` with only the phase
  clock and the harness added; each figure the quickest of three runs interleaved before,
  after, before, and a redraw the quickest of three edits within a run:

  | ms, before / after | first draw | voltage edit | geometry edit |
  | --- | --- | --- | --- |
  | `einzel-lens` | 583 / 549 | 93 / 51 | 157 / 141 |
  | `rectilinear-trap` (2,000 ions) | 1477 / 1284 | 535 / 374 | 577 / 394 |
  | `parallel-plate-gap-3d` | 1408 / 1356 | 304 / 117 | 1474 / 1476 |
  | `c-trap` | 3466 / 3417 | 512 / 154 | 2038 / 2012 |
  | `astral-3d` | 13316 / 12172 | 4113 / 1370 | 11308 / 9787 |
  | `linear-ion-trap-3d` | 27350 / 25705 | 6586 / 1103 | 25209 / 22493 |

  On a voltage edit the mask phase goes to a copy (Astral 733 to 8 ms, trap 3022 to 23) and
  the flights phase halves (Astral 2600 to 1294, rectilinear trap 455 to 264); first draws
  and geometry edits gain the one flight and nothing else, inside a spread of seconds on the
  volume traps. Main has since gained a threaded volume smoother (#154), which these figures
  do not include. The per-phase table is in `docs/shell.md`.

  **Got wrong on the way.** The C-trap's flights read slower after (85 ms against 61) in the
  harness's voltage edits; a probe drawing the same edit five more times read 31 ms with held
  fields and 31 without, the path ending on the same bits, so it was the flight code not yet
  warm in the second to fourth draws of a process, not the held field. The parallel-plate
  continuation falls 218 to 47 ms on a voltage edit although that field is a sum and its
  continuation is made again; why is not established. And two of eleven deliberate breaks
  passed the tests at first: ignoring a volume electrode's x center (the one moved sphere
  moved in z) and ignoring a volume grid's spacing (every domain edit also changed the
  interval count). Each has a case now, and so has a held mesh's weight, which nothing
  checked.

  **Mutations**, each built (0 errors) and run against `HeldMaskTests`, `RecordedOnceTests`
  and `RedrawTests`: placement ignoring a radius (2 fail), a hole (2), a mesh part's scale
  (1), an x center (1, with the new case), a grid spacing (1, with the new case); the cache
  made process-wide so it reaches a command line (8); the drawn path recorded on member 0's
  collision stream (2); a held mesh weighing nothing (1); a sum's continuation taken from the
  first held solution (3); a kept surface found by name and not by placement (1); the
  one-flight path not ended where the flight ended (4).

  **Not done.** The continuation of a field that is a sum of held ones is made again (most of
  what is left of the trap's voltage redraw); a redraw still validates and re-contours the
  equipotentials; cross-section electrodes are traced again; `render section`, `render
  animation` and the regime view still fly twice; and on the Astral a voltage redraw is now
  almost all the one 24-oscillation flight. No timing is held by a test.

- **The TIMS scan-rate sweep, carried to a 512 ms ramp: the slow half stays flat.** The
  refined sweep on Ridgeway's gas profile had bent at 32 ms - on the fourth-root law from 8 to
  32 ms, flatter than it from 32 to 128 - and whether it straightened again at the 100 to
  300 ms ramps Hernandez runs at was open. One run at 256 intervals (first recorded here as 512, which the study file and its step count contradict), the same 100 V walked to
  zero over 512 ms (326,131 steps, 16.1 hours on one machine, all 100,000 ions collected):
  mean arrival 147,538.5 us, arrival sigma 2,314.48 us, released at 71.24 V, **R = 66.93**,
  where the law carried on from the 256-interval 128 ms rung gives 72.3. That is an exponent
  of **0.194** from that rung (0.188 against the refined one), 1.144 a doubling against the law's 1.189 - the same slope as 32 to 128 ms. No other
  mesh was run at 512 ms; the mesh factor had fallen to 1.008 by 128 ms, so a mesh error of
  more than a few tenths of a percent here would be a surprise, but that is inferred and not
  measured. Why the slow half is flat - the parked packet's own width is the untested
  candidate - is still not established. A hand-run study: no code changed and no test holds
  it. `docs/device-templates.md`, "The mesh is not the same at both ends of the ramp".

- **The TIMS model's slow-ramp flattening is not in the published measurements.** The 512 ms
  run left the model gaining resolving power as the 0.19 power of ramp time on the slow half,
  against the fourth-root law's 0.25, and whether a real instrument does the same was open.
  Read off the published figures (image-only scans, so to a few units of R): Michelmann 2015
  Fig. 3 is a straight line against the fourth root of the scan time for all five tuning-mix
  ions over a fifteenfold range of scan rate (about 56 to 117 and 81 to 167 at 3.1 mbar), and
  Hernandez 2014 Fig. 8 rises without a ceiling to 450 ms ramps (m/z 2722, about 153 to 227).
  The one published plateau, Silveira 2017 Fig. 4a at R about 60 past 30 ms in the dual tunnel,
  comes with longer times storing more ions, and its authors attribute it to space charge
  (their Fig. 4d: R about 88 to 62 at a fixed 120 ms as the load rises); the model runs carried
  none. So the flattening is the model's. The likeliest cause is that this analyzer is one
  linear field slope with no field plateau, where the theory's slow-ramp scaling comes from the
  transit across a plateau; not tested. Recorded in `docs/device-templates.md`,
  `docs/literature-targets.md` section 6 and `SPEC.md`. No code changed.

- **The Paul trap template's ring runs a cell past the grounded wall, and every edge it publishes
  was measured again first.** The last template pinned by `mesh.node-on-shared-face` besides the
  einzel lens: the ring's outer face was the solve's outer wall, so 35 nodes on that wall held
  the ring's potential or zero by the last bit. It had been assessed and left because the ring
  is an outline, and moving its outer vertices changes the solve by rounding (about 1.7e-15 V of
  a volt), which re-draws the chaotic edges of the holed variants, most of whose tables were
  measured by hand and are in no test. So the whole study was run again (a scratch test, one
  hour, not kept): single-ion bisections at three tolerances, 0.25 V strips at 200, 800 and 2000
  cycles, the 200-ion table, eight clouds, the tolerance, hold, mesh and cloud-size controls,
  and the stretch series.

  | | before | after |
  | --- | --- | --- |
  | ideal: effective radius, multipoles, secular lines, every edge | | unchanged |
  | both holes, bisected at 1e-8 / 1e-9 / 1e-10 | 759.38 / 758.59 / 758.01 V | 759.38 / 757.62 / 758.59 V |
  | holes + stretch, the same | 846.88 / 846.48 / 845.12 V | 845.90 / 845.12 / 846.88 V |
  | both holes, strip at 200 / 800 / 2000 cycles | 2.25 / 0.75 / 0.75 V | 1.50 / 0.75 V / one step |
  | holes + stretch, the same | 2.5 / 0.5 / 1.0 V | 3.0 / 2.5 / 3.75 V |
  | 200 ions: ideal, one hole, holes + stretch, both holes | 0.9058, 0.9102, 0.9146, 0.9176 | 0.9058, 0.9102, 0.9147, 0.9177 |
  | the stretch's recovery, eight clouds | 0.00299, s.e. 0.00006 | 0.00298, s.e. 0.00003 |
  | its range over every control | 0.0027 to 0.0037 | 0.0028 to 0.0036 |
  | stretch series, 0 to 0.214 | 0.9176 ... 0.9123 | 0.9177 ... 0.9122 |
  | beta at a 1.6 mm launch, 600 V | 1.16453 | 1.16952 |

  **The single-ion brackets reshuffled across the three tolerances**: the two-holed edge at 1e-9
  now lies where 1e-10 did, and 1e-10 where 1e-9 did. That is what the write-up already said - with
  holes the last part in a thousand of a bisected edge belongs to the arithmetic - shown once
  more. The strips said something new: which strip closes at which hold is also a draw (the
  two-holed one closes at 2000 cycles now, the stretched one widened to an island held at
  848.75 V), while that a holed edge is a strip at 200 and 800 cycles did not change. The
  cloud's edges and the stretch's step held to the last digit they are quoted to, and between
  clouds the spread (0.00009) came out inside the bootstrap interval, where it had been half
  again wider. No conclusion moved. `SharedFaceCorpusTests` pins the lens alone;
  `PaulTrapEndcapHoleEdge` holds the 200-ion edges at their new values. The template is a
  document and the solver-behavior version is unchanged; stored results of it read as drifted
  through the model hash.

- **An icon and a logo, and the installer checked end to end on current `main`.** The repository had an
  `einzel.ico` that nothing used: the window had no `Icon`, the executable no `ApplicationIcon`, and
  the release workflow packed the installer without `--icon` on the stated grounds that there was no
  `.ico`. The new icon and logo are drawn in VectorCraft (ArtCraft's vector program) by
  `art/make.py`, which drives its command-line tool through the same command catalog its MCP server
  serves and writes the editable `.vectorcraft` sources, SVGs with the text as outlines, and the
  multi-size `.ico`. The motif is an einzel lens: grounded tubes either side of a high-voltage
  center tube, faint equipotentials in the gaps, and a beam focused through a crossover. **At 16 to
  32 pixels a simplified drawing is used** (three thick rays, no field lines): the full one is haze
  at 16 pixels. The logo sets the wordmark in Inter, one of VectorCraft's bundled open fonts, and is
  written as outlines so no font is needed to show it.

  **The installer, built on this machine exactly as the release workflow builds it** (the three
  self-contained publishes, the merge that refuses disagreeing files, the dependency and directory
  checks, the CLI and MCP smoke test, and `vpk pack` 1.2.161), **installs and runs**: into
  `%LocalAppData%\MacCossLab.Einzel` with 264 files, `einzel --version` answering from it, the user
  PATH entry, Start menu and desktop shortcuts, an uninstall entry, and the window starting with the
  new icon in its title bar. The last such check was the workflow's dry run on 2026-11-15, before
  the STEP reader, the magnetic field and image charges. Not checked: the update path, which needs
  two published releases, and a machine without the .NET SDK installed.

- **The viewport draws a low-voltage structure beside a kilovolt one, and a guide to the window
  uses it.** Trying to make the three-section linear ion trap the worked example of a window guide
  found the picture empty where it mattered: twelve equipotentials evenly spaced over the range the
  -15 kV conversion dynodes set were 2.6 kV apart, none fell inside the trap's 257 V of RF, and the
  rods were drawn a hundredth of the way from ground's white.

  **Where the drawn electrodes fall into groups more than a decade apart** - the widest ratio between
  neighboring peak potentials past ten (`Shading.Knee`) - the picture now colors field lines,
  electrodes and their outlines on an arcsinh scale, `asinh(V / knee) / asinh(span / knee)`, with the
  knee a tenth of the potential below the gap, and adds three equipotentials either side of ground
  inside the lower group (`ViewportCommand.LevelValues`). The legend states the scale and its knee.
  On the trap the knee is 26 V and the added levels ±65, ±130 and ±195 V; the twelve evenly spaced
  levels around the dynodes stay. **The first version respaced all twelve levels on the arcsinh scale
  instead**, which drew the trap and took the Astral analyzer's mirror field away to draw the fringe of
  its few-volt foil stripes; rendering the Astral before and after is what showed it, and the levels
  are now added, never moved.

  **What changed, surveyed over every shipped template and example that flies ions** (53): the two
  Astral analyzers (knee 2.2 V, the foil stripes beside kilovolt mirrors) and the 3-D linear ion trap
  (knee 26 V). The other 50 are drawn exactly as before - the linear color branch is the old expression,
  asserted to the bit, and their levels the evenly spaced ones. The 13 that step a density were not
  surveyed: their viewport runs the density, minutes to hours each. **Graded ring stacks do not bend**,
  which is why the gap is the widest between neighbors and not the smallest potential: a funnel's rings
  run from fractions of a volt to tens in a chain with no decade anywhere. `PotentialKneeTests` (eight
  cases, among them the 2-D trap with its cage at -15 kV: lines at ±65, ±130 and ±195 V among the rods
  where a linear picture has at most one) and a legend-row test; eight deliberate breaks, each caught.

  **The guide** (`docs/guide-linear-ion-trap.md`) takes the trap from **New... > From template**
  through the views, the field in cross-section, holding the ion at 257 V (confined 100 % after
  200 µs), raising the RF to the published 918.3 V (still held), ejecting it with 13.5 V of excitation
  (onto the left dynode in 23.65 µs), a packet of 24, the results, the journal and the gas regime. Its
  viewport pictures are `einzel render still`, regenerated by `docs/figures/guide-linear-ion-trap-build.py`.
  **Typing into the window could not be scripted on this machine** - the session had no keyboard to
  send keys from - so the edits were made with `einzel outline --set`, which is what the window
  journals for a typed value; clicks, views and runs were driven through UI Automation and the
  window screenshot is of this build. And `einzel run` printed a held ion as "lost 1 on still in flight at the
  time limit" directly above "confined 100.0 %", which reads as the trap losing its ion; the
  ledger is right to list it (every launched ion appears once), and the terminal now prints it as
  "in flight 1 at the time limit". `ConfinedReportingTests.AHeldIonIsNotPrintedAsLost`, on the
  shipped `paul-trap-held`, fails with the old wording.

- **Three stale Astral statements corrected, found by building slides from the docs.** Checked
  against the shipped template and a fresh run before changing anything. The injection angle was
  still described as "published 1.78 degrees against a fitted 2.29 ... not reconciled" in
  `docs/device-templates.md` and `docs/literature-targets.md` section 4; the template has carried
  the published 1.78 degrees (tangent 0.0310766) since the design paper was read, and its own
  description says the 2.29 compensated a tilt baseline that was also wrong. The register's
  "24 oscillations outbound" was reflections: a half-oscillation is 16.296 us and the flight
  784.90 us, so 48 reflections, 24 oscillations in all and 12 out, which is what the K = 24
  flight-time arithmetic and the instrument paper's 12-13 out say. And `astral-3d.json`'s
  description said the ion foil "is not included" two sentences before describing the foil's
  volume solve; the first sentence is gone. **Left as found and recorded**: the tilt's share of the
  drift pseudopotential is quoted as 0.8288, 0.8299 and 0.8504 in different places against a
  published 0.83999; `tiltBaseline` is tagged fitted while its description calls it published,
  and retagging it would change the template's fitted count from 18; `astral-mirror.json` still
  carries the guessed stage depths and the printed sign of U2 that the reproduced mirror inside
  `astral-3d` corrected; and the 3-D flight carries `ENERGY_DRIFT_EXCEEDS_BUDGET` at 1.35e-5,
  which no page discusses.

- **Badges on the README**, after the lab's other repositories: CI, the latest release, downloads,
  the Apache 2.0 license, .NET 10, the MCP live-session server and the two platforms CI runs on.
  The release and download badges read "no releases" until 26.1.0 is published; it is still a draft.

- **A field plateau does not cure the TIMS model's slow-ramp flattening.** The published
  instruments gain resolving power as the fourth root of ramp time and the model gains it as
  the 0.19 power on slow ramps; the likeliest reason on record was that its analyzer is one
  linear field slope where the real tunnel has a plateau. Tested with the field rising over
  the first half of the tunnel and constant over the second, everything else the same (256
  intervals, Ridgeway's gas, 100 V, every ion collected): R = 20.17 / 39.17 / 57.03 / 74.65 at
  8 / 32 / 128 / 512 ms against 21.91 / 37.31 / 51.12 / 66.93 for the single slope. **The
  plateau is worth 12 percent at both slow rungs and nothing in the slope: the exponent from
  128 to 512 ms is 0.194 in both.** After three rungs the notes read "supports the plateau
  explanation", on an exponent of 0.271 from 32 to 128 ms; the fourth rung, 17.2 hours, said
  otherwise, so a slope still falling along a sweep is not evidence about where it settles.
  Not established: the cause. Not run: a second mesh for the plateau model. No code or
  template changed. `docs/device-templates.md`, "The mesh is not the same at both ends of the
  ramp".

- **The einzel lens, the last shipped model with a warning on its first solve, has none.** Its
  center tube ended exactly on the grounded edge of its solve, so 148 nodes were claimed by a
  500 V conductor and a 0 V boundary, and the first thing a newcomer saw the program say was a
  caveat. It had been left on purpose because the first tutorial taught a reader to clear it.
  The tube is written a cell past the edge now, as the other templates' electrodes are, and it
  is **the same solve to the bit**: none of 66,625 node values differs and the tutorial's
  quoted numbers did not move. The tutorial keeps the lesson the other way round: the first
  solve is clean, the reader stops the tube on the edge to see a warning, and puts it back.
  `TutorialFirstLensTests` now requires the first solve to say nothing and the edited one to
  warn. The list of shipped models on a grounded face is pinned empty
  (`SharedFaceCorpusTests`), with the flush lens as one of its controls; two tests that
  borrowed the lens's warning to check that warnings travel now make the flush lens themselves.

- **The corpus has an example built from CAD parts: `segmented-quad-cad`.** A three-section RF
  quadrupole drawn in SolidCraft (field radius 4 mm, round rods of 1.1468 of it, sections of
  22, 66 and 22 mm, rounded ends, tapped holes in the backs) and read from two STEP files, an
  end rod and a main rod, which `repeat`, `rotate` and `offsetZ` make into twelve. It is the
  corpus's 44th and the first with imported geometry, so the release gate now reads a STEP file.

  **Both expected numbers are arithmetic**: every ion arrives at a Mathieu q of 0.403, and the
  flight is three straight runs at 5, 7 and 9 eV, 71.545 us, against 71.698 measured, 0.21
  percent long, for the width of the steps and the fringes. What each would catch, run by hand:

  | the same model | ions through, of 60 | flight time |
  | --- | --- | --- |
  | as shipped | 60 | 71.698 us |
  | RF off | 18 | 71.698 us |
  | no DC steps | 60 | 83.505 us |
  | 800 V, q = 0.98 | 0 | - |
  | mesh twice as fine | 60 | 71.700 us |

  On the CAD assembly it came from, at the finer mesh, the field in the middle of the main
  section is within 0.2 percent of `2 V x / r0^2` and of the same rods typed as cylinders, and
  transmission falls from 93 percent at 740 V to none at 750 V, where q = 0.908 is 743 V.
  Those were hand runs, in no test.

  An example could carry `.vti` files beside it and not parts; `.step` files are embedded and
  written the same way now. The box round the rods is 19.2 mm and not 19: at 19 a plane of
  nodes passed a thousandth of a cell from the wall of a tapped hole, and the solve said so.
  **There are no housing walls in it**, so that the rods can be seen, and ions thrown out
  between the rods at high RF therefore fly away uncounted on any surface; its description says
  that. `AnExampleBuiltFromPartsBringsThem`.

- **Everything is spelled the American way, and what was written before still reads (schema
  0.33).** The code was British from its first commit and everything added was written to
  match: `centreX` in the model format, an `optimise` verb, `licence` in an extension's <!-- legacy-spelling -->
  manifest, `Optimiser` and `SolverBehaviourVersion` in the API. Renamed before the first <!-- legacy-spelling -->
  release, the last moment a name can change without breaking somebody's script. One rule
  applied to the words inside identifiers, JSON keys, file names and prose alike: about
  6,400 lines in about 600 files, 19 files renamed, this changelog's earlier entries included, so an
  entry above names things as they are called now and not as they were when it was written.

  **What a user sees.** Model keys `centerX`, `centerY`, `centerZ`, `tiltCenterX`,
  `tiltCenterZ`, `center`; `einzel optimize`; `minimize` and `maximize` in a study;
  `license` in an extension's manifest; `solverBehaviorVersion` in a manifest;
  `normalizedEmittance`; warning codes `optimizer.*` and `spacecharge.modeled`; the template
  `traveling-wave-guide` and the examples `traveling-wave-*` and `thermalization`; and every
  template's own names, so the einzel lens's middle tube is `center` and its voltage
  `centerPotential`.

  **What still reads**, each held by `LegacySpellingTests`. A model that declares a schema
  version before 0.33 may use the old keys and reads to the same document (five templates
  respelled and compared). A model declaring 0.33 with an old key is refused with the new
  spelling in the refusal, since otherwise the old spellings would go on being written. A
  parameter that happens to have an old key's name is a parameter and is left alone. A
  stored manifest, a result and an extension's manifest read whichever way they were
  written, so a project's earlier runs still verify. The old verb and the old study words
  work, and no help lists them. All of the old spellings are in one file,
  `LegacySpelling.cs`.

  **What does not carry over, stated.** A template's own names changed, so a study or an
  `outline --set` that names one needs the new name. A script matching a respelled warning
  code needs it. A model whose keys were respelled hashes differently, so its stored results
  read as stale until it is run again.

  **Left alone**: r06 (quotations of it elsewhere are now American where it is British),
  words quoted from a paper, `.METRE.` in a STEP file, and vocabulary ("towards").

  **Two words that are vocabulary were changed too, asked for by name.** A potential
  reference is "ground" and what is held at it "grounded" (about 320 places, the article
  before it corrected in 40), and a round electrode is a `disk`. The second is a value of
  the format, the `shape` of a cross-section electrode and of a hole cut out of one. An
  earlier document may still give the old value; one declaring 0.33 is refused it at its
  `shape`, with the new spelling in the refusal. An electrode an author happened to name
  with the old word keeps its name.

  **`AmericanSpellingTests` keeps it**: it reads every source file, page and file name and
  fails on a British spelling, naming the word. A line that has to name an old spelling
  carries a marker, and so does `LegacySpelling.cs`. Its own cases: nineteen British
  spellings it must see and eleven lines of shared or American words it must not.
  Thirteen deliberate breaks each fail a test: old keys not respelled, respelled whatever
  version is declared, an author's own names respelled, both spellings of one key merged,
  stored documents not respelled, a version nobody reads counted as earlier, the old study
  words or the old verb dropped, the refusal not giving the new spelling, the old verb in
  the help, a British word put back in a comment or a template, and the marker ignored.

  **Missed by the first pass and found by a generator**: "per" at the end of one line and
  "cent" at the start of the next, in 32 places, one of them inside a template generator's
  string, so the generator no longer reproduced its template. The four generators were run
  after the rename and each writes its template byte for byte.

  **Found by the compiler on the way**: the command line and the study reader already took
  both spellings of three words, the American one as the unadvertised alias, so the rename
  made `"optimize" or "optimize"` and two dictionary entries with one key. The alias now
  runs the other way.

- **26.2.0 is cut as the first public release.** 26.1.0 was tagged and stayed a draft, so nobody
  had it, and the notes accumulated since were a thousand lines written change by change against
  a version nobody had used. The release's notes are written new, for a reader who has never
  seen the program: what it is, how to install it, what it does, how it was checked, what it
  does not do. This page is the change record. Bumping the version failed three tests, which was
  worth a rehearsal: one had `26.1.0` typed into it and replaced nothing at the new version,
  caught because it checks that its edit happened; it asks the build now.
  **A review of the release change found two pages still saying nothing was published**:
  the tutorial called building from source "the only way" until a first release, and SPEC's
  note on `Einzel.Update` said "no release is published". Both now agree with the README, and
  the README's install link goes to the releases page, which exists before the tag is pushed
  where the latest-release address does not.

- **The mouse did nothing over the window's picture, since 2026-11-09, and does again.**
  Turning, moving and zooming are handled on the panel that holds the picture, and the
  pointer is only over a panel that has a background: the picture is drawn by the
  compositor and the ruler over it takes no input, so nothing else in the panel is hit.
  The background was in the markup when the gestures were written. Deleting the Windows
  shell (#68) wrapped the panel and the new legend in a parent and the background went with
  the parent, so every press, drag, wheel turn and double click over the picture went there
  and no handler was called. Named views and Fit are buttons and kept working, which is
  what every later check of the window used.

  **Found by dragging in a live window**, with mouse messages posted to it, while building a
  turn about the cursor: the picture did not move on that build or on the release branch's
  unchanged one. With the background back, a 100-pixel drag turns the C-trap 40 degrees,
  five notches of the wheel enlarge it about the cursor, a right-button drag moves it and a
  double click fits it again.

  The background is set in code on the line before the handlers are attached, so a markup
  edit cannot separate them, and `ViewportTakesTheMouseTests` reads the window's source and
  fails if anything is given a press handler with no background before it (checked by
  removing the line). **It does not run a window**: nothing in the suite can, without a
  headless platform package, which is not added here. `docs/shell.md`, "Orbit, pan and
  zoom"; `docs/lessons.md`.

- **A memory-protocol test makes sure of the line it needs instead of waiting on the
  scheduler for it.** `ChildProtocolTests.SayingWhereACaseHasGotToMovesNoReading` measures one
  solve with a second thread writing a line every five milliseconds and shows the readings do
  not move. It needs at least one line written while the build is under the measurement, and
  on the Windows runner the second thread got none in four tries: the release pull request's
  run failed on it with every reading of the build the same to the byte, the fourth time
  this test has failed a run for the runner's scheduling (it had asked for three lines, then
  for one in four tries). The talking build now stops at its second grid array until the
  second thread has written a line (`ChildBudget.WaitsForALineAtArray`, a test-only setting
  the child reads from its environment): after the measurement's baseline and before its
  later readings, where a line could move one. The wait sleeps, which gives the one core
  away and allocates nothing, and gives up after five seconds.

  **Shown by making the scheduler's case happen on a workstation**: with a line every three
  seconds, longer than the whole case, no line is written on its own (0 lines, and the test
  fails), and with the wait exactly one is and the test passes. At five milliseconds a
  workstation reads 29 to 43 lines and 447 to 450 bytes a line, as before. The other 124
  memory, protocol and measurement tests of the project pass. No engine code changed.

- **The window's camera turns about what the cursor is on, and a part of the picture can be
  enlarged three more ways.** Asked for by name: turn about what I am looking at, and enlarge
  the picture better. A drag turned the instrument about the middle of its frame, so zoomed in
  on a slot the first drag swung the slot out of view.

  **A drag now turns about the point of the model under the cursor when it began**, and that
  point keeps its place on the screen and its depth for the whole drag
  (`ViewportCamera.Orbit` with a pivot; the frame's center is carried round it,
  `c' = P - R'^T R (P - c)`). **`ViewportPick`, in the command layer, finds the point**: it is
  asked of the composed picture and the matrix it is drawn with, so it cannot disagree with
  the picture about where a surface is. A triangle is hit where the cursor lies inside its
  projection and the nearest hit has the smallest clip depth. Over empty space it takes the
  depth of whatever drawn point is nearest the cursor on screen, and the middle of the scene
  when nothing is in view. About a millisecond on the C-trap (21,396 triangles) and the
  einzel lens (47,616). It also says which layer and mesh was hit, which is the first half of
  picking an electrode for its name and voltage.

  **Enlarging**: Ctrl-drag, or the **Zoom box** button and a drag, enlarges a rectangle until
  it fills the viewport (`ZoomTo`); a double click on the instrument brings that spot to the
  middle at 2.5 times the size (`CenterOn`) and on the background fits; **Picture only** hides
  the panels either side. Which button and key mean what is `ViewportGestures` under
  `Presentation/`.

  **Two things followed from the center moving.** About its own center a frame's depth never
  needed measuring; about one end of a rod seen end-on, half a turn puts the far end 150 mm
  from the center where the frame reached 100, so the depth is set from the box of everything
  drawn. And an edit used to refit and lay the old zoom over the fit, which after a turn about
  a point would show a different part of the instrument; a camera turned by hand now hands
  its whole frame to the edit's camera, and Fit or a named view is how a refit is asked for.

  | check | result |
  | --- | --- |
  | a point turned about, eight turns, zoomed and shifted | same place on screen to 1e-10 and same depth to 1e-9; about the center the same point moves over half a screen |
  | half a turn about one end of a rod seen end-on | every corner between the near and far planes; the rod reaches over 100 mm from the center |
  | of two plates one behind the other, from both sides | the pick names the plate the rasterizer draws in front, and the answer changes with the side |
  | the point picked on a plate, three views, zoomed and shifted | the point written down, to 1e-9 mm |
  | a box 0.5 by 0.2 of the screen | its corners at (1, 0.4) and (-1, -0.4), zoom 4 |
  | 200 random points unprojected | within 1e-9 mm |

  **Checked in a live window on the C-trap** by posting mouse messages: zoomed in on one end,
  two drags from that end leave it under the cursor while the trap turns; Zoom box, double
  click on a rod and on the background, and Picture only each do what they say. Ctrl-drag and
  Shift-drag were not checked there, since the window reads those keys from the keyboard and
  not from a posted message. That live check is also what found the mouse fix of the entry
  before this one.

  **Twenty-seven deliberate breaks, each failing a test**: the pivot ignored, the center
  carried the wrong way, the depth not measured (after a turn, and after an edit), an edit not
  keeping a turned frame or its camera forgetting it was turned, a fit not forgetting the
  hand, a box fitted by its larger scale or accepted with no height, centering keeping the
  old shift or unbounded, the farthest or the first surface picked, depth outside the frame
  hit, a layer not drawn picked, a miss taking the handed depth, lines not counted, nearness
  in clip units, points out of view counted, the picked point not interpolated, the unproject
  dropping the shift, the fallback taken from the frame's center, and five in the gesture
  rules. Two were written as code that did not compile and were run again in another spelling.

  **From review, three ways the view changed when it should not or did not when it should.**
  Every drag is a turn by hand, so keeping the frame after any of them drew the far end of a
  lengthened tube off the screen, where the picture used to refit: a camera that is neither
  zoomed nor moved now refits when an edit changes how far the scene reaches (by more than
  half a percent) and is left exactly alone when it does not; zoomed in or moved, the frame is
  kept. A watched run's first frame shrank and shifted a zoomed, hand-turned view, because
  growing the frame is a union with a box round the instrument and that camera's frame is
  centered away from it: such a camera now takes the run into its depth alone. And the
  toolbar, one row that did not wrap, ran to about 1100 pixels with the two new buttons, so
  at half an ordinary screen Watch run and Stop were past the window's edge: it wraps, and at
  960 pixels they are on a second row (looked at in a live window). Nine further deliberate
  breaks each fail a test: an edit always or never keeping a whole view, no room in the
  reach, a moved view not counted as a part, a refitted camera still marked as turned, a
  watched frame always or never growing a turned frame, a kept view not taking the run into
  its depth, and the toolbar put back in one row. The fifth passed at first, since a refit
  camera is refitted again whichever way it is marked; the test now zooms it and watches a
  drifting packet, where the mark decides whether the frame grows.

  **Not built**: free rotation with roll, a continuous spin, and a still from the window's
  own camera. `docs/shell.md`, "A turn is about what the cursor is on".

- **The tutorial test no longer fails where the machine is slow enough to pass the cost
  gate.** `einzel estimate` exits 3 above its 30 s gate and measures on the machine it runs
  on; a Windows runner timed a small solve at 117 s per million nodes, put the page's
  nine-point scan at 83 s and failed `TutorialFirstLensTests`. Exit 3 is now the page's
  success where the estimate itself reports 40 s per million nodes or more - the page's scan
  cannot reach the gate below about 45 - and the rows it printed are still compared. An
  estimate over the gate at an ordinary rate still fails, as does exit 3 from anything else
  (`EstimateMayExitThreeOnlyOnASlowMachine`).

- **The gas figures published from correlated collision streams are measured again, and three
  statements built on them were wrong.** Since the per-ion streams were made independent, a
  list of figures had stood as "not re-measured (hours each)". Run on 2026-12-19, with three to
  ten times the ions; no engine code changed.

  | figure | before | now |
  | --- | --- | --- |
  | linear ion trap, m/z 195 / 524 / 1422 / 1522 at 5,555 u/s | 0.75 / 0.62 / 0.64 / 0.54 u (12 ions) | 0.50 / 0.55 / 0.65 / 0.58 (48) |
  | m/z 524 at the LTQ's pressure, then the Velos analyzer's | 0.62, then 1.44 u | 0.57 and 0.73, then 0.55 and 0.51 (96 ions, two seeds) |
  | the same at half the excitation | not run, then 0.62 u | 0.42 and 0.39, then 0.32 and 0.27 |
  | Stellar, m/z 622, 33 / 67 / 125 / 200 kDa/s, 7.7 V | 0.19 / 0.14 / 0.15 / 0.15 u (48) | 0.20 / 0.27 / 0.13 / 0.13 (144) |
  | the same at 15.4 V | 0.33 / 0.22 / 0.18 / 0.25 u | 0.33 / 0.20 / 0.14 / 0.28 |
  | PNNL funnel 50 percent point, 9.0 / 19.1 / 29.1 V/cm | ~320 / ~380 / ~470 kHz (20 a point) | 314 / 383 / 450 (200) |
  | the same with Langevin collisions, 19.1 V/cm | ~500 kHz | 500 |
  | drift tube at 82.8 Td, trajectory against diffusion | 252.1 +/- 6.8 against 174.1 us | 258.8 +/- 2.8 against 207.0 |

  **The lower pressure does not broaden the peaks.** That had been published as a finding
  against the Velos paper, with a mechanism, and it does not reproduce: not on a second seed,
  and not with the slot shape of the time, which rules the geometry out. What made the old
  number is not established. With a gentler excitation the lower pressure is the sharper of the
  two, which is the Velos paper's direction. **The two collision models do not bracket the
  funnel's measured curve at every frequency**, only from 500 kHz up; below that the
  measurement lies at or just under the polarization curve. **The 82.8 Td comparison is 1.25
  times apart, not 1.45**: the original model was not kept, and one rebuilt from its description
  gives its numbers back (258.8 against 173.5) with 92 percent of the density lost at the sides
  of a 12 mm box. Widened until everything arrives, the diffusive transit is the closed form's
  207 us and what is left is the low-field mobility.

  Unchanged by it: under one u across the calibration masses; the Stellar model sharper than
  the instrument, by more at higher rates; the funnel's loss mechanism and its ordering with
  gradient; and every conclusion of the einzel-lens gallery's gas series, whose tables are
  replaced. Two ways of reading a width are used and said: the Gaussian with the same central
  half for the linear ion trap, a kernel density for the Stellar's spike and tail, where the
  first is erratic (0.04 to 0.77 u on the same eight runs).

  **Not re-measured**: the capacity and Kohn-theorem runs (days), and the extraction-plate table,
  which is on slot shapes the template no longer has. The gallery's pressure pictures and the
  ion-trap spectrum figure are the first measurement's, and say so. Hand-run studies, in no
  test.

- **SPEC's update and installer rows say what is built.** Thirteen rows of the register still
  read "Not built" from before `Einzel.Update` and the installer existed, which SPEC itself had
  noted on 2026-12-05 and left. Each was checked against the code and its tests. Two are met
  (one check a launch, a notice that is not a dialog), four are partial (the installer, which no
  published release carries yet; a remind-in-thirty-days and an install-on-exit that were never
  built; an apply step that has met a stand-in feed only; portable copies that never update
  themselves, with no `self-update` verb), and seven are not built: a project's version pin,
  regenerating `AGENTS.md`, the report of what an update would change, extensions included, and
  the version floor with its warnings and recall. One row carried another requirement's text.
  The register reads 84 / 18 / 14 / 2. The phase table and two paragraphs beside it, which said
  the shell, the corpus, animation and the live-session server did not exist and that nobody
  could install this, are corrected with it.

- **Clicking an electrode in the window says what it is, and electrodes can be hidden.** The
  first half existed: the turn about the cursor had taught the viewport which surface is under a
  place on the screen. A click now shows the electrode's name and what it holds, with buttons to
  hide it, or the whole stack where it is one ring of one, and a line that says what is hidden
  for as long as anything is. `einzel render still --hide <name>`, repeatable, does the same for a
  picture, and its `--json` lists what every electrode holds.

  **What it holds is every supply and every phase**, worked out from the compiled electrode
  (`ElectrodeHolding`) and carried on each drawn surface from the one place surfaces are made.
  The number beside an electrode's color is its first supply's amplitude, which on the
  traveling-wave guide or a trap's endcap is one of two. **Hiding moves nothing else**: colors,
  legend, frame, field and flights are the whole instrument's.

  **A click goes through the density.** A review found that a packet's translucent shells took it,
  so on a funnel or a tunnel an electrode seen through one said nothing.

  `ViewportElectrodesTests` (21) and `ElectrodeSelectionTests` (5). Which electrode a click names
  is checked against the declared shape at the point picked, over a grid of 960 clicks on the
  lens with nothing hidden, the first tube and the middle one. **Nineteen deliberate breaks,
  each failing a test, three of them not at first**: colors taken from what is left (the test
  hid the only electrode off ground, and gray is gray on any scale), a cross-section's outlines
  left behind (asked of the function and not of the picture), and a still that ignored `--hide`
  (the files differed in the text that said it had been obeyed). Checked in a live window, where
  looking at it changed two wordings: a phase of "-1.5 of a cycle" reads as 0.5, and the stack's
  button names the stack.

  **Found on the way, in the format page**: it said a ramp starts from "the value in force before"
  its phase. A phase does not inherit what the one before it set; it starts from the model's own
  value, which is what the engine has always done and the page now says. **Not done**: marking
  the selected electrode in the picture.

- **The instrument can be cut open on a plane, and the plane is colored by the potential.**
  The last of the viewport requests left open in SPEC's R4 but two. **Cut** in the window takes
  the metal away on the viewer's side of an `xy`, `xz` or `yz` plane, with a slider along the
  normal and a button for the other side; `einzel render still --cut yz --offset-mm 48` is the same
  picture.

  Sampled by the code behind `render surface` and painted on the electrodes' scale, lit evenly,
  so a color on the plane is the legend's. A scene now keeps the field it was drawn from, so a
  cut solves nothing (asserted by counting field assemblies: one for a drawing and two cuts).
  The window's shader gained a color a vertex; a mesh with none uploads what it did.

  `ViewportCutTests` (20) and `CutControlTests` (5). The plane's colors are checked against a
  uniform field's formula; the metal kept on the two sides of a plane sums to the whole by area
  to 1e-12, electrode by electrode; the lens's section is its declared rectangles within a cell;
  2,400 clicks name the electrode whose declared shape is there. **Twenty-five deliberate breaks,
  each failing a test, two of them not at first**: cross-section outlines left whole (asked of the
  function and not of the picture) and the room round a model with nothing solved.

  **What looking at it changed**, none of it visible to a test first: the plane on the scene's
  range was pale (778 V where the rods hold 500); over the solve's whole box it ran off the
  window; the source's mark was half buried; on the other side the equipotentials were on the back
  of the plane; and the middle of the three-section trap misses its ions by 2.4 mm.

  **A review found eight more, all fixed.** A change made while a redraw was under way was dropped,
  which could leave the picture cut with the button off; Cut pressed before the first picture
  opened on a fixed side, whichever way the viewer was; colors stopped at the declared
  voltage where a sequence's first phase holds more; the reach that keeps a beam in front of the
  plane was a share of its first side and not its longer one; one ion escaping along z stretched a
  cross-section's plane after it; the window showed none of the cut's warnings; the reason a cut
  failed was overwritten at once; and the white that uncolored metal is drawn with was set once a
  frame, where OpenGL leaves it unspecified after the plane's own draw, so a Linux driver could
  have tinted every electrode. The first six have tests, and twelve deliberate breaks of them each
  fail one. **The last two have none**: they are in the window's own code, and the tint was read
  off the OpenGL reference and not seen.

  **And the live window found one more, which the eight fixes had nothing to do with**: a plane
  with no offset given goes through zero, where the three-section trap's rods, each written as
  two halves, have their seam, and every rod came out as squiggles. The plane is read tens of
  nanometers beside the seam now (`APlaneAlongASeamShowsTheMetalWhole`: 0 mm2 of metal of 96
  before).

  **Found on the way and not changed**: that 778 V is in every picture of the C-trap, cut or not.
  The range the uncut picture's equipotentials are spaced over includes the interpolant read
  inside metal, where it carries the outside field on, so the levels are spread past anything the
  electrodes hold and fewer of them are drawn (7 of 12). **Not done**: a tilted plane, the field
  strength as the color, an instant other than the first.

- **A test of how many evaluations a study runs at once no longer fails on a machine too busy to
  start them.** `StudyInFlightTests` waited 200 ms for the other evaluations to arrive, and a
  Windows runner read 1 of 3 on a change nowhere near it. Too many at once is the driver's doing
  and is still reported at once; too few is asked again with a longer wait, and believed after ten
  seconds with no arrival. With every arrival staggered by up to 1.2 s the old test fails three of
  its five cases and the new one none; a driver that runs one at a time, or one too many, still
  fails. No engine code changed.

- **The memory-protocol test that needs a progress line fills its own pipe no longer, and the
  account given of it twice was wrong.** `SayingWhereACaseHasGotToMovesNoReading` failed again on a
  Windows runner with no line written during the measurement, after the change that makes the
  build wait for one. The second thread was not short of processor time: it was stopped in a
  write. A Windows pipe holds about four kilobytes, a line is 250 bytes, and at a line every five
  milliseconds some twenty of them fill it whenever the test host is kept from reading, so both 5 s
  waits ran out - 14 s for the test, and the eighteen lines of the earlier failure fit the same
  size. A host made to read 12 s late reproduces it exactly (13 s, 20 lines, none measured). A
  line now comes every quarter of a second, and the wait is for two, since the first may have been
  composed before the measurement began. With the same late host it passes. No engine code changed.

- **Equipotentials are spread over the potentials the field has, so a picture gets all its lines.**
  Found while building the cutting plane and left for its own change: the C-trap drew seven of
  twelve lines, some of them fragments inside its rods. Two causes. The range was the raw readings
  on the plane, and since the field beside a conductor was fixed the interpolant carries the outside
  field on inside metal, past what anything holds. And it ran out to every electrode's potential,
  where the C-trap's negative rods are above and below the plane the lines are on.

  | | electrodes reach | range before | lines before | after |
  | --- | --- | --- | --- | --- |
  | `c-trap` | 500 V | 778 | 7 | 12 |
  | `paul-trap` | 400 | 425 | 7 | 12 |
  | `quadrupole-rf` | 500 | 588 | 12 | 12 |
  | `multipole-guide` | 300 | 346 | 12 | 12 |
  | `linear-ion-trap` | 257 | 280 | 12 | 12 |
  | `ion-funnel` | 120 | 186 | 12 | 12 |
  | `linear-ion-trap-3d` | 15,000 | 16,856 | 18 | 18 |

  **A reading counts for what the electrodes can give where it was read**
  (`FieldProbe.HeldToApplied`), the bound `einzel render surface` has used since it was written, and
  the levels run over what the plane reaches. The window, stills, `render section`, `render
  animation` and a cutting plane are all on it; sections and animations are handed the field with the
  bound, which also saves a section of a density its second solve. The legend has one potential row
  on every model whose field is its electrodes' alone.

  **All twelve on every plane was the first version, and an existing test of the cut said why not.**
  Across the middle of the einzel lens the plane is inside the 500 V tube and the bore varies by 0.9 V;
  twelve lines over that draw a field where there is next to none. Lines are never closer than a
  thirteenth of the highest potential in the picture, which is where a field of one sign has them, and
  on such a plane they are whole steps from ground, so they hold still as the plane is moved. **A review
  found what that did to a floated instrument**: plates at 950 and 1000 V with no ground in the picture
  had no line at all, the steps being 77 V. The step is taken from the whole range where that is less.

  `EquipotentialRangeTests` (14 cases): five templates to their declared volts exactly, a plane at
  ground midway between opposite plates, cuts, the lens's middle, the level rule by arithmetic, and
  section and animation figures against ones drawn with the bound written out by hand. **Thirteen
  deliberate breaks, each failing a test, one not at first**: the cut's guard against drawing the
  solve's rounding, which no real cut reached, has a case made for it. The tutorial's lens section and
  the linear ion trap guide's pictures are redrawn; the lens stills are the same pixels.

  **Not bounded**: a model with an analytic field, where only a reading inside metal is corrected.
  The TIMS templates' RF grows to 1,379 V and more between the rings, outside the bore, and their
  lines are still spread over that.
