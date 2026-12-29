# Coming from SIMION

This page maps SIMION's concepts onto Einzel's for someone who already designs ion
optics in SIMION. Each row of the table has a short section below it saying what
differs. It is blunt in both directions: what Einzel does not have, and what it
does that SIMION does not.

Two things to know first.

- **There has been no cross-validation against SIMION.** The project has no SIMION
  license. Einzel's numbers are checked against closed-form solutions, published
  instrument results, refinement studies and conservation laws instead. See
  [Validation](validation.md).
- **Einzel is driven from files and a command line.** A project is a folder of JSON
  documents. The `einzel` command validates, solves, flies, scans and draws them.
  There is a desktop window, but it is young, and nothing exists only in it. If you
  have not used Einzel yet, start with the [tutorial](tutorial-first-lens.md).

## The map

| SIMION | Einzel | What differs |
| --- | --- | --- |
| Potential array (`.PA`), Refine | A `solved2d` or `solved3d` field element; `einzel solve` | Multigrid with cut-cell boundaries; solved on every run from the declared geometry |
| `.PA#` / `.PA0` and Fast Adjust | Basis superposition, inside a run | Used for RF, sequences and ramps; no stored array reused across runs |
| `.GEM` files, Modify | Electrodes declared as primitives with parametric expressions, or read from an STL or STEP file | Subtraction of boxes, spheres and cylinders in 3-D only; no drawing; no assemblies |
| Workbench (`.IOB`), array instances | A list of field elements, superposed in one coordinate frame | No placing, rotating or scaling a solved array |
| Symmetry and mirroring | `cylindrical` or planar 2-D, full 3-D, Neumann edges, `reflectAboutX` | Similar coverage |
| `.FLY2` / `.ION` particle definitions | The `ion` and `source` blocks, with an optional `cloud` | One source; several `species` are flown alone, or pushing on each other |
| Fly'm | `einzel run` | Answers carry an interval, warnings and a manifest |
| Data recording | `results/*.json`, `--json`, `.vtu`, `.vti`, `.csv`; `record.planes` for crossings of a plane | Fixed outputs and declared planes rather than user-chosen events |
| User programs (Lua), time-varying voltages | Declared drives, sequences and ramps; Python extensions for whole-run objectives | No per-step user code, by design |
| HS1, SDS, drag | `hardSphere` and `langevin` collisions; a drift-diffusion density mode | No simple drag term; a separate transport mode above about 1e-2 mbar |
| Charge repulsion (beam, Coulomb, factor), Poisson space charge | `direct` pairwise sum or `pic` for a packet; `meanField` for a density | Image charges in the electrodes of a volume solve with `"imageCharges": true`; not in a cross-section or an axisymmetric solve |
| Magnetic arrays | A `uniformMagnetic` field element, optionally bounded to a hard-edge box, or an `importedMagnetic` element reading B from a file of samples | For trajectories (single ions, and packets with space charge) and not for a density: no magnetic potential arrays (B is declared or imported, never solved here), no declared fringe |
| Dielectrics | None | Conductors in vacuum or gas only |
| PE view, contours | `einzel render surface` (PNG), `render section` (SVG/PDF), `render still` (PNG), the shell's viewport | The PE surface is on coordinate planes; `--ions` draws the ions on it, and it turns with the mouse on the window's Surface tab |
| Trajectory quality (T.Qual) | Adaptive Dormand-Prince 5(4), tolerance ladder, energy drift | Tolerance-controlled, with the interval reported |
| Simplex optimizer, batch mode | Study files: `scan`, `sweep`, `boundary`, `optimize` (Nelder-Mead, CMA-ES) | Every verb is batch; studies are declarative files |
| STL / CAD import | A `mesh` electrode reads an STL or a STEP file (3-D) | A closed solid, with a scale, turns about the axes and an offset; STEP faces on planes, cylinders, cones, spheres, tori and B-spline surfaces; no assemblies, no IGES |

## Potential arrays and Refine

In SIMION you build an array of grid points, mark which are electrodes, and Refine
relaxes the potential over the rest.

In Einzel a solved field is one element of the model's `fields` list: `solved2d`
for a cross-section or an axisymmetric half-plane, `solved3d` for a volume. You
declare the domain, a cell size and the electrodes. `einzel solve` solves it and
reports cycles, convergence factor, residual and peak potential; `einzel run`
solves it again before flying. See [Model format](model-format.md#solved-fields).

What differs:

- **Electrode surfaces are not snapped to the grid.** Einzel uses a cut-cell
  (Shortley-Weller) discretization: where a surface falls between two nodes, the
  stencil uses the exact fractional distance. A planar boundary swept across a cell
  solves to 3e-10 of the applied potential at every offset, and curved boundaries
  converge at second order (measured orders 2.00 and 1.95 on a coaxial pair). A
  sub-cell change in an electrode position therefore changes the field, which
  matters for tolerance studies. See [Numerics](numerics.md).
- **The solver is geometric multigrid**, with Galerkin coarse levels in volume models. Cycle counts are reported and do not grow with the
  mesh on the geometries measured.
- **Interpolation is bicubic or tricubic** with continuous first derivatives.
  Trilinear interpolation is not used on a trajectory path.
- **Each axis rounds its interval count up to a power of two.** The mesh is never
  coarser than requested, and cost changes in steps. `einzel estimate` reports the
  step.
- **Mesh error is estimated, and still yours to check.** A run solves each field a
  second time at twice the cell size, flies the same ion through it, and adds how
  far the flight time moved to the interval, beside the integrator's share. That
  is a two-level estimate, not a bound; where none can be made the run says so
  (`mesh.not-in-interval`). Refine the cell size and compare, as the tutorial does.
- **Meshes have limits.** A 3-D mesh is capped at 64 million nodes, refused at
  validation with the finest cell size that would fit.

## Fast Adjust (`.PA#`, `.PA0`)

SIMION's fast-adjust arrays store one solution per electrode so voltages can be
changed without re-refining.

Einzel uses the same linearity internally, as basis superposition. Electrodes whose
potentials move together share one basis solve, and the field is a weighted sum.
That is how RF works (the weights are functions of time), how a sequence switches
voltages between phases, and how a ramp sweeps them, all without re-solving inside
a run. A four-rod quadrupole is one basis solve; a 48-ring funnel is two.

What differs: **nothing is cached between runs.** Each `einzel run`, and each
evaluation of a scan or optimization, compiles the model and solves its field
again. There is no saved `.PA0` to fast-adjust from the command line. For 2-D and
small 3-D models a solve takes well under a second to seconds; for large 3-D models
it is the dominant cost, and `einzel estimate` tells you how much.

## Geometry: `.GEM` files and Modify

SIMION geometry files describe electrodes with solids, combined with CSG operations,
and can import STL.

Einzel electrodes are primitives declared in the model file:

- **2-D:** `rectangle`, `disk`, `polygon` (any closed outline, with vertex runs so a
  hyperbola is written once) and `edgeProfile` (a domain edge whose potential varies
  piecewise-linearly along it, for printed-circuit mirrors).
- **3-D:** `box` (optionally tilted), `sphere`, `cylinder`, `prism` (a polygon
  extruded along an axis), `revolve` (a polygon swept round an axis) and `mesh` (a part
  read from an STL or STEP file).
- **`subtract`** on an electrode cuts shapes out of it: boxes, spheres and cylinders
  from a 3-D electrode, rectangles and disks from a 2-D one. A plate with an aperture, a
  block with a bore.
- **`"transparent": true`** makes an electrode an ideal grid: it holds its potential
  and stops nothing.
- **`repeat`** stamps out an electrode N times with its index available to every
  expression, so a 200-ring stack is one declaration.

Every coordinate and potential can be an expression over named parameters with
units and bounds (`"boreRadius + wallThickness"`). Change one parameter and
everything that depends on it moves; a scan or optimizer can vary it.

What Einzel does not have: **no general CSG** (no intersection, and no subtraction of an
arbitrary solid; a union is simply electrodes at one potential
overlapping), **no CAD format but STL and STEP**, no assemblies, and no graphical geometry editor. An imported part can be scaled, turned and
moved; a solved element cannot.
Two conductors that overlap at different potentials are refused at validation. See
[Model format](model-format.md) and [Extending](extending.md).

## Workbench and array instances

SIMION's workbench places, rotates and scales potential array instances in a
common volume.

Einzel's `fields` list is superposed in **one coordinate frame**. Each solved
element has its own domain and contributes nothing outside it, so two solved
regions side by side compose correctly. An analytic element (uniform field, ideal
mirror, ideal RF quadrupole, quadro-logarithmic field) can be limited to a box with
`region`, optionally with a linear `fringe`.

What differs: there is **no instance transform**. You cannot solve an element once
and place, rotate or scale copies of it. Each element is declared where it sits.

## Symmetry and mirroring

| SIMION | Einzel |
| --- | --- |
| Planar 2-D | `solved2d` with no `symmetry`: a cross-section, invariant along z |
| Cylindrical 2-D | `solved2d` with `"symmetry": "cylindrical"`: x is the axis, y the radius |
| 3-D | `solved3d` |
| Mirror planes | `neumann` on a domain edge or face; `reflectAboutX` to reflect a solved field and superpose it |

The cylindrical operator is written in conservative form with the correct factor on
the axis, and is checked against the Bessel-function penetration into a tube.

## Particle definitions: `.FLY2` and `.ION`

In Einzel the `ion` block gives `massToCharge` (in Da) and `chargeNumber`. The
`source` block gives a position, a direction and an `accelerationPotential`, which
is an energy, not a speed. An optional `cloud` adds an ion count, a seed, a
temperature, transverse and longitudinal Gaussian widths, an energy spread and a
cone half-angle (`divergence`). A
packet may start at rest for a pulsed extraction. See
[Model format](model-format.md#the-source-cloud).

What differs:

- **One source per model unless a species has its own, and a detector made of planes.** A detector is a plane with a
  normal, optionally a disk of a given radius; it may have further named planes (schema
  0.24) and electrodes that collect, and a flight ends at whichever it reaches first.
  Electrodes also stop ions and every loss is named by electrode.
  The nearest thing to a list of particle groups is `species`, below.
- **Several masses are several `species`.** A trajectory run of a model with a `species`
  list flies each one through the same field and reports each (schema 0.28). With no space
  charge each is flown alone; with `"spaceCharge": "direct"` they are one packet and repel
  one another whatever their masses (schema 0.34).
- **Several starting groups are `species` with a `source` each.** A species may carry its
  own `source` (position, direction, energy and cloud) in place of the model's (schema
  0.31), and two species may be the same ion, so two clouds at two places are two species.
  Trajectory runs only.
- **The distributions are fixed kinds, not a list you write.** Positions and energy
  are Gaussian, thermal velocities are Maxwellian at the declared temperature, and
  `divergence` fills a cone uniformly in solid angle. There is no arithmetic or
  random sequence per coordinate as a `.FLY2` has and no per-particle color. A time of birth is one kind too: `birthWindow` on the
  cloud draws each ion's birth evenly over a window (schema 0.27); there is no list of
  birth times and no Gaussian pulse.
- **A particle list read from a file is a `recorded` source** (schema 0.35): the table of
  crossings another run wrote, or one you write with the same columns - plane, ion,
  crossing, direction, time, position, velocity - each ion starting in its own state at its
  own time.

## Fly'm

`einzel run models/x.json` solves and flies. What you get that Fly'm does not give
you:

- **Every number has an interval and says where it came from.** The flight time is
  repeated at three integrator tolerances and the spread is reported. Several
  ensemble figures (an arrival-time width, for example) carry a bootstrap interval
  over the ion cloud.
- **Warnings travel with the number and cannot be switched off.** They are graded
  `Advisory`, `Qualified` and `ValidityViolation`, and appear on the terminal, in the
  JSON, in exported files and on figures. See [Warning codes](warning-codes.md).
- **A manifest records how the result was made**: the model hash, engine version,
  solver-behavior version, seeds and machine. `einzel verify` tells you which
  stored results no longer match their model.
- **Regime checks.** With a gas declared, every run reports the Knudsen number,
  the ion's and the gas's mean free paths and collisions per flight, and gives a non-suppressible warning
  (and exit code 2) when trajectory integration is used outside its validity.

Exit codes distinguish validation failures, regime violations, cost-gate refusals,
convergence failures and internal errors. See [CLI](cli.md).

## Data recording

SIMION's data recording lets you choose which quantities to write at which events.

Einzel writes a fixed set of outputs (see [CLI](cli.md#files-a-run-writes)):

- `results/<name>.result.json`: every figure of merit with its interval, evidence
  and warnings, plus the final position.
- `results/<name>.manifest.json`: provenance.
- `--json` on any verb: the same as machine-readable output, including a per-ion
  event list (outcome, surface struck, time, end position) for a cloud.
- `--vtu`: the sampled trajectory as a VTK file for ParaView. `sampleInterval` sets
  its cadence.
- `einzel export`: the solved field as VTK ImageData (`.vti`).
- Diffusive runs: the density as `.vti` and the arrival profile as `.csv`.
- `record.planes` in the model: every ion's time, position, velocity and kinetic energy
  each time it crosses a declared plane, as `results/<name>.crossings.csv`, with a
  per-plane summary in the result. This is SIMION's recording at a plane crossing. The ion
  flies on, and the record does not change the flight. See
  [Model format](model-format.md).

What differs: you cannot add your own recording events or quantities beyond those planes -
there is no recording at a time marker, at a velocity reversal or at an electrode other
than where an ion ends. If you need something not written, it has to come from those
files.

To read the potential or the field at a point, which in SIMION is the cursor readout,
use `einzel probe models/x.json --at-mm x,y,z`, or `--line-mm ... --to-mm ...` for a
line of samples. `einzel export --composite` writes the summed potential and E on a
grid.

## User programs and time-varying voltages

SIMION user programs (Lua) run code at points during a flight: changing voltages
each time step, adding forces, killing ions, recording data.

Einzel has **no per-step user code, by design.** Extensions are Python programs
that take a whole input and return a whole output, once per run, in a sandboxed
subprocess. Their main use today is as a study objective (`"figureOfMerit":
"ext:name"`), so an optimizer can drive a figure you compute yourself from the
model's parameters and built-in figures. See [Extensions](extensions.md).

Time-varying voltages are declared instead of programmed:

- **Drives:** a sinusoidal or rectangular (with duty cycle) generator on a solve,
  each electrode tapping it with a signed amplitude and a phase. Several named
  generators can drive one geometry. Phase can be an expression, which gives a
  traveling wave.
- **Sequences:** ordered phases, each with a duration, setting parameters. A phase
  can change the transport mode (for example a gas-filled trap, then a vacuum
  flight).
- **Ramps:** a phase can ramp a parameter linearly, which gives a mass scan or a
  TIMS elution ramp.

What Einzel does not have: arbitrary waveforms in the model format (only sinusoid
and rectangular), voltages that respond to where an ion is, and custom forces.

## Collisions: HS1, SDS and drag

Einzel's trajectory mode has two event-driven collision models, set in
`transport.gas`:

- `hardSphere`: elastic collisions off a declared cross-section, for residual gas
  up to about 1e-5 mbar. The cross-section can be made to fall with the speed of the
  collision (`crossSectionSpeedExponent`), as a molecule's does.
- `langevin`: polarization capture from a declared polarizability, up to about
  1e-2 mbar.

Above about 1e-2 mbar Einzel switches description rather than slowing down: the
`diffusion` transport mode evolves an ion **density** by drift-diffusion
(Scharfetter-Gummel), with mobility as a declared input (or derived from a cross
section by Mason-Schamp). RF enters as the collisional pseudopotential. No
trajectories are drawn for a diffusive run, because none were computed. A sequence
can switch between the two modes. The gas can carry an imported velocity field and
pressure field (VTK ImageData). See [Pressure](pressure.md).

What differs: there is **no simple viscous drag term** and nothing equivalent to
SDS's random-jump trajectories. Thermalization, mobility drift and the trajectory
versus density cross-check (`einzel compare`) are measured against closed forms.

## Charge repulsion and space charge

| SIMION | Einzel |
| --- | --- |
| Coulomb repulsion between particles | `"spaceCharge": "direct"`: every pair, with macroparticle weighting |
| Factor repulsion | No equivalent. `ions` (trajectories computed) and `population` (real ions) are separate, so each macroparticle carries the right charge |
| Beam repulsion | No continuous-beam mode |
| Poisson space charge in an array | `"pic"` (particle-in-cell on the packet's own grid) for a packet; `"meanField"` for a diffusive density |

What differs: space charge is for **pulsed packets**, which fly together with a
shared time step. The packet's own field does not induce charge on the electrodes
(no image charges). A cloud run with no space charge still reports an estimate of
the error that neglecting it implies. See
[Model format](model-format.md#space-charge).

## Magnetic arrays and dielectrics

Einzel has **two magnetic field elements: a uniform one and one read from a file**. A
`uniformMagnetic` field element declares a flux density B in tesla or gauss,
everywhere or inside a hard-edge box, and trajectory integration applies `q v x B`, to
single ions and to a packet whose ions repel one another (`spaceCharge` `direct` or
`pic`). That is enough for cyclotron and Penning-cell motion, E x B drift, a Wien
filter (a `uniform` electric element crossed with a magnetic one) and a hard-edge
sector magnet; the corpus examples `cyclotron`, `wien-filter` and
`magnetic-sector-180` are each checked against a closed form. An `importedMagnetic`
element reads B from a VTK ImageData file of samples on a regular grid, in a unit the
document must state, and interpolates between them with continuous first derivatives:
that is how a real magnet's fringe gets in, from the magnet's own field solver or a
measured map (`magnetic-sector-imported`).

What SIMION's magnetic arrays do and Einzel does not: there is **no magnetic
potential array** (no B solved here from pole pieces: a map is imported), **no
declared fringe** (a declared magnet's box, and the edge of an imported map, is a sharp
cut-off; an imported map carries whatever fringe its samples hold), **no
time-varying B**, no permeable materials, and no relativistic motion. A magnetic field is refused, by
name, with the diffusive mode and by `einzel compare`, rather
than silently ignored. See [Magnetic fields](magnetic-fields.md).

There are **no dielectrics**. Electrodes are ideal conductors in vacuum or gas.

## PE views and contours

Einzel's figures come from the model, not from a screenshot:

- `einzel render section` draws a plane through the instrument as **vector SVG or
  PDF**: conductors, equipotentials, the trajectory or density contours, a scale
  bar, provenance, and any warning stamped on the figure.
- `einzel render still` draws the 3-D viewport's picture as a PNG.
- `einzel render surface` is the **potential-energy view**: the potential on a plane drawn as
  height in a wire mesh, conductors as flat plateaus at their own potential, the height scale on
  the picture. `--height energy` draws q·phi for the model's ion; `--cycle-mean` draws only the
  DC of a driven trap, which is what a picture of axial trapping needs.
- `einzel render animation` writes frames on a declared playback-rate mapping.
- The desktop shell (`einzel-shell`) shows the same viewport interactively, with a
  parameter tree you can edit and undo.

In the window the potential-energy surface is on the **Surface** tab, with the ions running over it, and turns as you drag it.

What differs: the surface is drawn on coordinate planes, and an ion is drawn at the surface's height and not at its own potential, which differ off the plane; and the
window is young. ParaView, through `--vtu` and
`einzel export`, is the general-purpose 3-D viewer. See [Rendering](rendering.md)
and [Shell](shell.md).

## Trajectory quality

SIMION's trajectory quality setting trades time steps for accuracy.

Einzel integrates with adaptive Dormand-Prince 5(4) under a relative tolerance
(`transport.relativeTolerance`), lands exactly on detectors, electrode surfaces,
declared field discontinuities, collisions and phase switches, and drifts
analytically through field-free regions. The flight time is computed at three
tolerances and the observed convergence order is reported. Energy drift is reported
on every run against a budget of 1e-6. Steps are also capped by the field's own
grid spacing, so an ion cannot step over a feature.

## Optimization and batch mode

Every Einzel verb runs from the command line, so batch mode is the normal mode.
Studies are JSON files naming a model, a figure of merit and what to vary
(`einzel schema --study` prints the format):

- `einzel scan`: one parameter across a range, described on the command line or in the window's
  **Scan** tab, with no file to write first.
- `einzel render plot`: arrival times, where the ions landed, or a scan's curve, as a figure. The
  window shows the same ones.
- `einzel sweep`: tolerance Monte Carlo over declared parameters, with
  one-at-a-time attribution of which parameter binds first.
- `einzel boundary`: bisection onto a stability or transmission boundary.
- `einzel optimize`: Nelder-Mead or CMA-ES over declared parameters, in a
  normalized box, with warnings when the optimum sits on a bound.

Scans and sweeps run their evaluations in parallel. `einzel estimate` gives the
cost of a study before you run it. See [Optimization](optimization.md).

## STL and CAD import

A 3-D electrode may be `"shape": "mesh"`, read from an STL file (text or binary) or a
STEP file (AP203, AP214, AP242) that sits beside the model. The part can be scaled, turned
about the axes and moved. An STL file's unit must be named; a STEP file's own is used. A
STEP solid is cut into triangles to a chord tolerance you can set (`chordTolerance`); its
faces may lie on planes, cylinders, cones, spheres, tori and B-spline surfaces, and
anything else - a surface of revolution or extrusion, an assembly - is refused by name, in
which case export STL. **Add electrode** in the window, or `einzel electrode add --shape mesh --file part.stl`, writes the electrode. The file is hashed into each run's manifest, so a result is tied to
the version of the part it was made from. IGES is not read. See
[Model format](model-format.md).

## What Einzel has that SIMION does not

- **Cut-cell boundaries** with measured second-order convergence, so sub-cell
  geometry changes are real and tolerance studies are meaningful.
- **An interval and non-suppressible warnings on every reported number**, carried
  into files and figures.
- **Run manifests** and `einzel verify`, so you can tell whether a stored result
  still answers the current model.
- **Studies as files**: scan, tolerance Monte Carlo, boundary bisection, Nelder-Mead
  and CMA-ES.
- **A drift-diffusion density mode** for millibar pressures, cross-checked against
  the trajectory mode where both are valid.
- **A sequencer** with ramps and transport-mode changes between phases.
- **Tests** (`einzel test`) that pin a model's results, and an examples corpus
  checked against closed forms on every change.
- **An agent surface**: every command takes `--json`, and an MCP server
  (`einzel-mcp`) lets an agent share a live model with a person in the shell.
- **Apache-2.0 license**, no GPL dependency in the default build.
