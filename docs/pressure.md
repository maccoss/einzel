# Pressure, collisions, and regime validity

Ions in this engine now fly through gas. Two collision models, the dimensionless
numbers that say whether either applies, and a transport-mode seam that refuses the
mode it does not have.

## The seam REG-1 asks for, and why it exists before its second implementation

`ITransportMode` makes trajectory integration and statistical diffusion **peers**
rather than one being a special case of the other. Spec figure 4 is emphatic about
why: these are different descriptions of different physics, not the same calculation
at different settings. Above about 10⁻² mbar there are no trajectories to compute;
below it there is no density field.

Both are now built, and a model selects one by name: `"mode": "trajectory"` or
`"mode": "diffusion"`. The seam existed before its second implementation did, on
purpose — a mode selected by an `if` somewhere in the run command falls silently
through to whichever was implemented first, where a registry can refuse by name and
say what is missing.

`ProducesTrajectories` is on the interface so a renderer asks the mode rather than
inferring it from the pressure. TRN-2 and RND-8 forbid drawing lines through a
diffusive region, and that rule needs something to ask.

## Two collision models, and why the Langevin one is cheaper

| Model | Regime | For |
| --- | --- | --- |
| `hardSphere` | below ~10⁻⁵ mbar | Residual-gas scattering, the arrival-time pedestal |
| `langevin` | 10⁻⁵ to 10⁻² mbar | Trap and guide damping, thermalization |

**The Langevin rate does not contain the speed.** The polarization capture cross
section goes as 1/v and the rate is the product, so it is a constant — which makes a
Langevin collision a Poisson process with a fixed rate and the time to the next one
a plain exponential draw. That is physics, not convenience: it is also why mobility
in the polarization limit is temperature-independent.

k = q√(πα/ε₀μ), with α as a polarizability volume. For m/z 500 in nitrogen that is
**5.998e-10 cm³/s**, which is where every published Langevin rate coefficient sits —
they cluster near 1e-9 because the only thing that varies is a reduced mass under a
square root.

**Hard spheres need the null-collision method.** The rate depends on the relative
speed, which changes as the ion flies, so events are scheduled at a rate that bounds
the true one from above and each is then accepted with the ratio of the two. The
bound carries five most-probable gas speeds of headroom; a sampled relative speed
that exceeded it would bias the rate low, so `BoundExceeded` reports it rather than
hiding it. The null fraction is reported too, because it is the cost of the method.

Scattering is exact elastic kinematics — relative speed unchanged, isotropic in the
center of mass — rather than a drag coefficient. The polar angle is drawn from a
uniform **cosine**, not a uniform angle; the latter is the classic mistake and
concentrates directions at the poles, which shows up as too little randomization of
transverse motion.

### A cross section that falls with speed

A rigid sphere is the same size however fast the helium arrives. A molecule is not: a faster atom goes deeper into it before it
turns back, and takes more energy out by setting it shaking. That matters in a trap, because an ion being ejected meets helium
at up to 10 km/s, and the cross section anybody has measured for it was measured in a drift tube at 1 to 2.

`tools/helium-scattering/scatter.cs` computes how much. It flies helium atoms at a floppy molecule of 524 Da, through the
12-6 potential used to compute helium mobilities (Mesleh and others, 1996), and reports the size of the rigid sphere that would take the same
forward momentum and the one that would give the same sideways kick, in square angstroms, 6,000 collisions a row:

| relative speed | forward momentum | sideways kick | energy left | the same, softer wall |
| --- | --- | --- | --- | --- |
| 1.4 km/s | 162 ± 4 | 164 | 0.90 | 160 ± 4, 162 |
| 3 | 134 ± 4 | 113 | 0.72 | 130 ± 4, 114 |
| 6 | 118 ± 4 | 90 | 0.61 | 112 ± 4, 91 |
| 10 | 106 ± 3 | 77 | 0.56 | 96 ± 3, 75 |

At a drift tube's speed it agrees with 150 to 160 for an ion of this size. At ejection the forward loss is two thirds of that
and the sideways kick half. Held rigid, the molecule falls to 133 and 119 only, so most of the fall is the shaking. One atom of
the same potential, at 300 K, gives 19.46 ± 0.38 square angstroms against 19.40 from the tabulated collision integral.

**`gas.crossSectionSpeedExponent` declares it**: the cross section goes as the relative speed to minus that power, the variable hard
sphere of gas dynamics. With 150 square angstroms declared, 0.24 fits the forward column within 7 percent and 0.385 the sideways one within 8; no single power fits both,
because scattering here stays elastic and equal in every direction. That is kept on purpose: it is what brings an ion to the gas's
temperature exactly.

**`crossSection` goes on meaning what an ion mobility measurement reports**, at any power. The curve is normalized so that the average
low-field mobility takes over it comes to the declared number (1e-8, by quadrature), so the mobility derived for the
diffusive mode does not move. Left out, it is zero and every run is what it was to the last bit.

| check | result |
| --- | --- |
| collisions of a fast ion, power 0.5 | 17,672 against 17,614 expected; a rigid sphere has 46,355 |
| temperature reached | 0.989 of (3/2)kT, 600 ions |
| drift against Mason-Schamp with the declared cross section | 1.026 ± 0.020 |
| mean free path a run reports, m/z 524.3 at rest to 12 km/s, against the average over the gas | within 2 percent |

The ion's mean free path and its collisions per flight and per cycle are taken at the speed an ion typically meets an atom at, the root of its own speed
squared plus the gas's. At rest that is the gas's motion alone. In a gas that flows the ion's own speed is its speed through the gas, so one carried by a jet is at rest. The path is that speed, never less than the gas's warmth gives the
ion, over the rate: 1/(n sigma) for a fast ion, and a tenth of it for one of 500 Da cooled in helium. The collisions of an ion with a declared cross section were counted at the ion's own speed until 2026-12-29, which has an ion at rest never hit:
`linear-ion-trap-held` said 0.03 for a flight in which there are 36. Counted against the average over the gas, they are within 2 percent.

`CrossSectionSpeedTests`, `CrossSectionSpeedDocumentTests`. **Not modeled**: the energy that goes into the ion, so a run says
nothing of fragmentation.

## What was checked, against what

Three targets, none of which this code produced.

| | |
| --- | --- |
| Langevin rate coefficient vs its closed form | exact to 1e-12 |
| Scheduled collision rate vs n·σ·⟨g⟩ | **0.9966** over 12,041 collisions |
| Thermalization to (3/2)kT after 290 collisions | **1.0176** |
| Low-field mobility vs Mason–Schamp | **1.0323 ± 0.0380**, a 0.85σ discrepancy |
| A vacuum flight, with and without a sampler attached | bit-identical |

The three ensemble rows were re-measured when per-ion streams became independent
(`MemberRandom`, "One stream per ion" below); on the correlated streams they read 0.9995 over
12,076, 0.9524 after 288 and 1.0127 ± 0.0373. Every one moved by an amount inside its own
sampling error, and the equipartition figure moved from 4.8% low to 1.8% high.

**Equipartition is the sharpest of these** because it is exact and is not something
the code knows: an ion left in a gas must arrive at (3/2)kT whatever it started
with. It tests the scattering kinematics, the Maxwellian draw, and the isotropy all
at once — get the center-of-mass share wrong and the ion settles at the wrong
temperature.

**Mason–Schamp is the literature regression.** The ions get their drift by
colliding; the closed form is never used to move anything. So agreement is a
statement about the kinematics rather than about the estimate.

That test also taught a lesson about its own precision. A first version used 40 ions
and reported a ratio of 0.935, which reads as a 6.5% discrepancy. It was **one and a
half standard errors**: a drifting ion also diffuses, and over that flight the
diffusion length is comparable to the drift, so a single ion's displacement carries
~45% of spread. The test now computes its own standard error and asserts against it
rather than against a band chosen to fit.

## Two integrator changes a gas forced

**A collision is an instant**, so it is the same kind of event as a sequencer switch
— a known time — and lands the same way: the step is cut to it, with no root-find
and no new machinery. A step that spanned one would average the velocity either side
of the discontinuity that is the entire physics being modeled.

**The analytic field-free drift had to be bounded by it, not disabled.** A drift
advances the ion in one shot and jumped straight over every scheduled collision —
and that is the path a long field-free flight in a thin gas takes, which is exactly
the residual-gas case. Bounding is correct rather than merely convenient: between
two collisions the motion really is a straight line, so the analytic advance is not
an approximation a gas invalidates, it is the exact solution over a shorter interval.

**The turning-point step cap is fatal in a gas, for the same reason it is fatal in a
driven field.** An ion thermalizing in gas spends its whole life near a velocity
minimum, so the cap fires continuously. The symptom is not a slow run but a *wrong
outcome*: an ion drifting in 1 mbar of nitrogen underflowed after eight steps and
32 ns of a 300 µs flight and reported `StepSizeUnderflow` — a numerical failure
standing in for ordinary physics. It is now off whenever collisions are present, as
it already was for a driven field.

## REG-2 is engine behavior, not documentation

Every run with a declared gas reports its governing numbers, whether or not any of
them crosses a threshold — a reader who sees a Knudsen number of 40 knows the run
was checked, where a reader who sees nothing cannot tell that from its not having
been checked at all.

| Warning | Severity | Fires when |
| --- | --- | --- |
| `regime.trajectory-above-validity` | ValidityViolation | above 10⁻² mbar: no trajectories exist here |
| `regime.overlap-band` | Qualified | 10⁻³ to 10⁻² mbar: both descriptions run, neither is obviously right |
| `regime.knudsen-continuum` | Qualified | the gas's own mean free path below the width of the space it is in |
| `regime.collisions-outrun-rf` | ValidityViolation | more than one collision per drive cycle |
| `regime.model-below-validity` | Qualified | hard spheres above 10⁻⁵ mbar |
| `regime.model-above-validity` | Qualified | Langevin capture below 10⁻⁵ mbar |

None is suppressible; GRD-3 allows only advisories to be silenced and none of these
is advice.

### Which free path, over which length

Two different things collide, and they answer two different questions.

| | What it is | What it decides |
| --- | --- | --- |
| **The ion's free path** | how far the ion goes before it hits a gas molecule | whether the gas cools the ion, scatters it, or stops it following the RF |
| **The gas's own free path** | how far a gas molecule goes before it hits another | whether the gas flows as a fluid, so that its flow has to be known |

The Knudsen number is the second. The ion is by far the larger target: in the 0.004 mbar of helium in `linear-ion-trap` an ion of 150 square angstroms goes 7 mm at most, and 0.6 once it has cooled, and a helium atom goes 49, across a space of
7.5. The ion is cooled there and the helium crosses from wall to wall. Until 2026-12-29 the number was made of the ion's path, over the shortest side of the box the field is solved in, and every shipped trap at 0.002 to
0.004 mbar said its gas was a continuum.

The gas's path is from its measured viscosity, (viscosity / pressure) sqrt(pi k T / 2 m), so no molecular diameter is assumed. The viscosities of eleven gases, and how each goes with temperature, are Table 1 of
[Berg and Moldover, 2012](https://doi.org/10.1063/1.4765368). They are found by the molecule's mass. A gas that is not among them, carbon dioxide for one, is given the shortest path of those that are, and the warning says so.

| Gas at 25 C | Path times pressure | At 0.004 mbar |
| --- | --- | --- |
| hydrogen | 12.4 mm Pa | 31 mm |
| helium | 19.6 mm Pa | 49 mm |
| nitrogen | 6.62 mm Pa | 17 mm |
| xenon | 3.96 mm Pa | 9.9 mm |

The length is **the width of the space between the metal**: twice the distance to the nearest metal, at the widest place on the straight way from the source to the detector, and never more than the shortest side of the
box the field is solved in, a round box being twice its radius across and a mirrored one twice as long as what is solved. It is the widest place and not the tightest because a gas is a fluid in a wide space at a pressure where it is not one in a slot: by the quarter millimeter of a trap's slot, a gas that flows
between its rods would be passed. What an ion meets on its way through the slot is a matter of its own free path. The straight way is a simplification, and can miss a wider space off to the side of it.

**A regime violation gets its own exit code.** `run` returns 2 (`RegimeViolation`)
rather than 4 (`ConvergenceFailure`) when one is present, because it explains the
other: an ion that never reaches the detector at 1 mbar has not failed to converge,
it has been described by the wrong physics.

## A collisional flight time has no honest interval

The single-ion convergence study still flies the gas — reporting a vacuum flight
time for a model that declares a pressure would be exactly the silent substitution
the validator refuses elsewhere — but the interval it produces measures the
integrator and **not** the stochastic spread. Worse, the two are not independent: a
slightly different state at a scheduling instant maps the same uniform draw to a
slightly different collision time, and that compounds.

So a collisional single-ion flight time carries `collisions.single-ion-interval`,
and the number whose interval means what it looks like is the ensemble one.

## COL-1: scattered ions are kept

An ion that scattered and still reached the detector is tracked to it with its
arrival time recorded, not discarded as a loss. Those late arrivals are the pedestal
under the peak; dropping them would make an instrument look cleaner than it is. The
ensemble reports `collisions` and `scatteredIons` beside the arrival times, because
neither is visible from a transmission figure — which counts a scattered arrival and
a clean one identically.

## One stream per ion, and what makes the streams independent

Every ensemble statistic in a gas assumes its ions are independent draws. For as long as
each ion's sampler was seeded `new Random(seed + index)` they were not. .NET's seeded
generator is a subtractive one whose whole state is a linear function of the seed, so the
k-th draw of seed s+1 minus the k-th draw of seed s is **one constant, modulo one, whatever
s is**: measured over 2,000 consecutive members at draws 0, 1, 2, 5, 17 and 100, the spread
of that wrapped difference was 1e-14 where independent uniforms give 1/sqrt(12) = 0.2887.
The members of an ensemble were a lattice across the draw, not a sample of it; the
correlation between members up to eight apart reached 0.74 where the sampling error at
20,000 pairs is 0.007. The same spelling made member i+1 of a run seeded s the same ion as
member i of a run seeded s+1, so two runs "at different seeds" shared all but one member.

`MemberRandom` is now the only place a per-member stream is derived. The seed, the member
index and the leg of a sequenced flight are three arguments, folded into a 64-bit key
through the SplitMix64 finalizer after each and never added; the key seeds xoshiro256**.
`CollisionSampler` and `MemberRandom` take the member as a required argument, and
`MemberStreamSiteTests` refuses any stream in `src/` constructed from a sum - the guard has
to read the source, because reverting every call site to the old spelling fails no physics
test. On the mixed streams the same statistics read 0.286 to 0.294 against 0.2887,
and the worst of 24 member-to-member correlations is 0.021 against a four-standard-error
bound of 0.028 (`MemberRandomTests`, which applies each statistic to the old seeding as
its control).

**Every stream changed, a single ion's included**: there is one generator, and member zero
is on it like any other. So every seeded number in a gas moved to another realization of
the same physics. The ensemble figures in this page that carry a sampling error were
re-measured and each moved by less than it. Single-ion figures are realizations and moved by as much as
one ion's spread, which for `gas-flow-carry` is 9% of its transit (4904.5 to 6039.1 us
against 5000; sixty seeds average 4970 +/- 52).

**A model with no cloud** flies its ensemble figures as a sweep of launch energies, and in
a gas each member of the sweep now draws its own stream; they all drew member zero's, so a
resolving power there was the energy spread's alone. A sweep in a gas is no longer collapsed
to one ion when the spread is zero or the source is at rest. **The one exception is the
scan behind the focusing coefficients and the plateau excursion**, which takes a derivative
or a difference across energy: every offset there shares member zero's stream (common random
numbers), so what differs between offsets is the energy alone. With a stream per offset the
plateau of a 1e-4 energy spread through a thin Langevin gas read 0.32, the collisional spread,
against 1.0e-4 shared and 1.0e-4 in vacuum.

**Not affected**: the diffusive mode, which draws nothing; cloud sampling (`IonCloud.Draw`)
and the density-to-trajectory conversion, which each draw a whole ensemble from one stream
in sequence and never derived a stream per member.

## What the funnel says, now that it can have gas

The device whose absence of gas hurt most. An ion entering 6 mm off axis:

| pressure | outcome | exit radius | radial speed | collisions |
| --- | --- | --- | --- | --- |
| vacuum | arrived | 2.446 mm | 2390.5 m/s | – |
| 1e-3 mbar | arrived | 2.446 mm | 2390.5 m/s | **0** |
| 1e-2 mbar | struck a ring | 1.916 mm | 350.2 m/s | 7 |
| 1e-1 mbar | still in flight | **0.135 mm** | **166.8 m/s** | 1449 |

Each gas row is one ion on one random stream, so it is a realization: on the stream a
single ion drew from before `MemberRandom` the last two rows read 1.933 mm, 870.8 m/s, 4
and 0.423 mm, 255.7 m/s, 1455.

**The vacuum row is one ion on one mesh, and it is not mesh-converged.** Before the funnel's
mesh was moved a tenth of a cell off its ring faces (`meshShift`) it read 1.588 mm and
864.6 m/s, and the 1e-2 mbar row 1.560 mm and 1015.3 m/s. Moving the mesh by 0, 0.05, 0.1,
0.2 and 0.3 of a cell (along the axis, with the top edge moved in by the same) puts the same ion's exit radius at 1.59, 2.41, 2.45, 0.02
and 0.66 mm, and its flight time between 27.4 and 28.8 us: the ion arrives at every one, and
where in its RF bounce it crosses the exit plane is set by the last few rings' field to
better than this mesh holds it. The 1e-1 mbar row, where the gas has damped the bounce, moved
in the third figure.

**The damping is real and visible** — 2390.5 m/s of radial speed becomes 166.8, and
2.45 mm of exit radius becomes 0.14. That is a funnel doing what a funnel is for,
and none of it existed before there was a gas.

Two awkward things it also shows. At 1e-3 mbar an ion crosses this funnel in a few
microseconds and collides with **nothing at all** — the trajectory is bit-identical
to the vacuum one — so the damping only appears at or above the validity boundary of
the mode computing it. And at 1e-1 mbar the ion is damped axially too and never
leaves inside the flight-time ceiling: a real funnel is pushed through by a gas
flow, and a stationary gas has no such push.

Neither is a bug. Both are the reason this device wants the diffusive mode rather
than a longer ceiling. At the 2 mbar a funnel actually runs at, the regime check
reports that an ion goes **4 to 22 µm** between collisions, a Knudsen number of **0.0028** over 11.8 mm, twice the way from
where the ions start to the nearest ring, and **29 collisions per RF cycle** — an ion that never completes an oscillation, so the
pseudopotential the whole device is designed around does not exist for it.

## Statistical diffusion, the second mode

REG-1 makes trajectory integration and statistical diffusion peers, and the second
one now exists: a drift-diffusion solve on a grid, with **mobility as a declared
input** (TRN-1) and **a density field as the output** (TRN-2). There are no
trajectories in it to draw even if something wanted to, which is what RND-8 needs to
be checkable rather than merely stated.

**The flux uses Scharfetter–Gummel**, the exponentially-fitted upwind form. That
matters for the same reason cut cells did in the field solver: centered differencing
here is not merely less accurate, it oscillates and produces negative densities as
soon as drift outruns diffusion, which in a funnel it does everywhere. A negative
density is not a small error — it is a quantity that has stopped meaning anything.

| | |
| --- | --- |
| Free diffusion against √(2Dt), three times | **1.0000** each |
| Drift against μE | **1.00000** |
| Boltzmann equilibrium, seeded and evolved | **1.00000** over three decades of density |
| Ion conservation, every loss named | 100.0000% |
| Lowest density at cell Péclet 483 | non-negative |

**The Boltzmann check is the sharp one**, and it is sharp because the scheme is
*built* so that its zero-flux state is exactly the Boltzmann factor: setting the flux
to zero gives n_there/n_here = B(−P)/B(P) = exp(P), and P is precisely qΔφ/kT. So the
discrete equilibrium is the continuous one, not an approximation converging to it —
and anything worse than a percent is a bug.

**It found one.** A first version sampled the drift at the *cell center* and used it
for both of that cell's faces. Where the field is uniform that is the same thing;
where it varies, the two cells sharing a face disagree about how much crossed it, and
the scheme stops conserving. A seeded equilibrium in a well drained from the middle
at 4.7× per millisecond. The conservation test **passed throughout**, because its
field was uniform — a test that passed for a reason that did not generalize.
Everything about a face is now a property of the face: the exponent from the
potential difference between the two nodes, the diffusivity from their average.

## REG-3: both modes, one physics

For the comparison to mean anything the two modes must describe the **same gas**, so
the event-driven side uses hard-sphere scattering off a declared cross section and
the diffusive side takes its mobility from that same cross section through
Mason–Schamp. Comparing Langevin capture against a mobility fitted to something else
would be comparing two instruments and calling the difference a numerical
disagreement.

At 10⁻² mbar and 6.2 townsend — inside both validities:

| | |
| --- | --- |
| Trajectory, 200 ions | 13.1428 ± 1.4233 m/s |
| Diffusion, 4891 steps | 13.8418 m/s |
| **Disagreement** | **0.49 standard errors** |

One samples exponential waiting times and rotates velocity vectors; the other pushes
a density through Bernoulli-weighted faces. They share a cross section and nothing
else.

**The field has to be chosen against E/N, not picked.** At this pressure the gas is
thin and the mobility is 9.2 m²/Vs, so 40 V/m is **166 townsend** — deep into where
the ion is heated by the field. There the two modes legitimately disagree:

| | |
| --- | --- |
| Trajectory at 166 Td | 263.7 ± 3.5 m/s |
| Low-field μE | 369.4 m/s |
| **Overstated by** | **1.401×** |

The event-driven mode gets this right without being told, because it is colliding an
ion that is genuinely moving faster. The diffusive mode is only as good as the
mobility it was handed — which is what TRN-1 means by an explicit input with stated
field dependence, and why `Mobility.IsWithinFit` returns false here rather than
leaving the caller to work it out.

## Diffusion from a model document

**Detector limitation:** collection occurs on a density-grid face. The detector plane
must coincide with that face and be normal to it; cylindrical grids support axial
planes only. Internal and oblique planes are refused rather than silently relocated.
Moving a detector therefore requires moving the corresponding grid boundary too.

`"mode": "diffusion"` now runs. A source becomes an initial density — a Gaussian at
the source position with the cloud's declared spreads, normalized to the declared
population — a detector becomes a collecting boundary, and an electrode becomes a
region ions flow into and do not come back from.

A diffusive result has **no flight time**, and the absence is stated rather than
filled in: `transport.no-flight-time` is on the envelope, and what a density has
instead is a transit-time *distribution*, a transmission, and a spread.

```
einzel run models/tube.json          # a density, not trajectories
einzel compare models/tube.json      # both modes, and the disagreement
```

Checked against a closed form: μE at 1 mbar is 184.7 m/s, so 38 mm from source to
detector takes **206 µs** — and the run reports **206.6 µs**.

**Mobility is derived when not declared, and says so.** TRN-1 wants it measured;
deriving it from the cross section by Mason–Schamp is offered so both modes can
describe the same gas, and `mobility.derived` marks every result that used one.

## REG-3 as a supported operation

`einzel compare` runs both modes on one model and reports the difference **in units
of the trajectory ensemble's own standard error** — because a relative difference
with no error beside it cannot tell a real disagreement from an under-sampled
ensemble, which is the mistake this engine's own first mobility check made.

Building it surfaced three ways the comparison can be meaningless, all now warned
about and none of which were obvious beforehand:

- **`regime.comparison-mismatched-mechanism`.** A model declaring Langevin capture
  for the event-driven side while the diffusive side derives its mobility from a
  cross section is comparing rigid-sphere against polarization capture. Different
  scattering, so the disagreement is between the two *inputs*.
- **`regime.comparison-incomplete`.** A mean transit over the subset that arrived is
  not a transit time, and the two subsets are not the same ions. At 6.2 townsend the
  drift was so weak that 0% of the density and 70% of the ions reached the collector
  in the available time, and the modes "disagreed" by 145% — almost all of it the
  ceiling.
- **`regime.comparison-unmatched-boundaries`.** The density grid has edges and a
  bare trajectory model does not. With no declared geometry an ion flies to the
  detector however far off axis it wanders, while the density is absorbed at the
  edge of its box: 89% of it, in the case that exposed this. **The two modes were
  being asked about different instruments, one with walls and one without.**

**And the comparison that closed this page had two of the three in it.** It was reported as a
1e-2 mbar comparison at 82.8 townsend - the 38 mm drift tube above with 20 V/m - giving
trajectory 252.1 ± 6.8 µs against diffusion 174.1 µs, 1.45× apart, and read as the low-field
mobility outside its fitted range. That model was not kept. Rebuilt from the description and run
on 2026-12-19, 400 ions on independent streams, it gives 258.8 ± 2.8 against 173.5, so it is
very likely the same one - and its diffusive side delivers **7.7 percent** of
its ions: its box ends 6 mm either side of the axis, a thinner gas spreads the packet into the
sides, and the mean transit is over the few that got across fast. The report says so
(`regime.comparison-unmatched-boundaries` and `regime.comparison-incomplete`). With the box widened to 40 or 80 mm either side, all of the ions arrive and
the diffusive transit is 207 µs, which is `L / (K E)` to a percent: **the disagreement is 1.25×,
not 1.45×**, and that much is the mobility, which `mobility.outside-fit` names: the ions are
heated at 82.8 Td and drift more slowly than a thermal mobility says, 1.25 times here against
1.40 at 166 Td.

## What a diffusive run costs, before it starts

GRD-8 gates on a number that has to be available without doing the work. For a
diffusive run that number is **exact**, not modeled: the step is set by two
stability limits, both computable from the mesh, the mobility and the field.

| | predicted | actual |
| --- | --- | --- |
| 1 mbar, 257×65, drift-limited | 901 steps, 6.27 s | 901 steps, 5.30 s |
| 10⁻² mbar, 129×33, diffusion-limited | 6,266 steps, 11.11 s | 6,266 steps, 9.21 s |

**Step counts exact in both**, because `estimate` and `run` call the same function —
an estimate computed by a second implementation of the step rule is an estimate of
that implementation. (The seconds in the table are from the machine and the stepper of the
time; the steps are what it is about.)

**The time of a step is measured, on the machine that asks.** `estimate` takes the run's own
first steps, over its own grid and through its own field, in a phase that ramps where there is
one, and times them. It used to quote 2.4 million cell updates a second, measured once; the
shipped funnel now steps 46 million, so a run of a minute was estimated at 20 and refused.
The first steps are the cheapest, because a pass over the grid slows as the packet spreads and
an implicit step comes to need more sweeps (3 at the start of the PNNL funnel, 7.9 over all of
it), and what is billed allows for both:

| | estimated | ran |
| --- | --- | --- |
| `tims-analyzer`, explicit | 21.7 s | 20.6 s |
| `pnnl-ion-funnel`, implicit | 67.3 s | 61.9 s |
| the TIMS tandem's first 82 µs, implicit and ramped | 9.9 s | 6.3 s |
| the TIMS front end's first 37 µs, implicit and ramped | 11.6 s | 5.1 s |

A ramp is billed over, up to three times. With `--no-calibrate` nothing is timed, and 20
million a second is quoted.

The drift limit needs the field. Where every element is analytic that is free to
sample, so it is included and the estimate is exact; where anything must be solved it
is omitted and the basis line **says so**, because solving the field to estimate the
cost of the run defeats the point.

**The direction is the part worth reading.** D goes as 1/P, so a *thinner* gas
diffuses faster, needs a smaller step, and costs more. In the table above a hundredth
of the pressure on a **six times coarser grid** is still twice the work. That is the
opposite of the event-driven mode, where a thinner gas means fewer collisions, and it
is the opposite of most people's intuition — so the basis line says it in words as
well as numbers, because a number that surprises without explaining itself gets
worked around rather than understood.

## RF in the diffusive mode

Between about 1e-2 and 10 mbar neither transport mode could describe a driven
structure. Trajectory integration is outside its validity there; the diffusive
mode steps a density through one static field, and a driven structure has none.
That band is where ion funnels, traveling-wave guides and collision cells run,
so the funnel's acceptance figures were a lower bound and the traveling-wave
guide could not be operated the way a real one is.

`PonderomotiveField` wraps a driven field as the cycle average a slow ion feels.
The solver needs no change: it asks for a potential at a point and gets the
effective one, which is the same thing `AxisymmetricField` does for a half-plane
solve.

**Supported spectrum:** one sinusoidal frequency at a held operating point (including
one Fourier harmonic). A zero-amplitude generator contributes no frequency. Multiple
active frequencies, rectangular waves and multi-harmonic drives are refused as
`REGIME_INVALID` in the effective-field path; trajectory transport is unchanged.
A shortest period is a step-control limit, not a frequency with which to weight every
component of a spectrum. Same-frequency fields combine coherently before squaring.
`RfValidityRegressionTests` checks an inert second clock, constructive/destructive
interference, and refusal of two active frequencies. The quiver diagnostic uses the
magnitude of charge, so changing polarity cannot hide an excessive excursion.

### The collisional well, and why it is not the textbook one

An ion quivering in E0 cos(Omega t) and damped at rate nu obeys
m(v' + nu v) = q E0 cos(Omega t). Solving for the steady quiver and averaging
q (dE0/dx) delta over a cycle gives the gradient of

    Psi = q^2 E0^2 / (4 m (Omega^2 + nu^2))

which is Dehmelt's q^2 E0^2 / (4 m Omega^2) when collisions are rare and is
**suppressed by Omega^2/(Omega^2 + nu^2)** when they are not. Every textbook
writes the collisionless form; at the pressures these devices run at, that is an
overestimate.

| Ion funnel, 2 mbar N2, 1 MHz, m/z 500 | |
| --- | --- |
| Mobility, Mason-Schamp from the cross section | 0.04618 m^2/(V s) |
| Momentum-transfer rate | 4.179e6 /s |
| Drive | 6.283e6 rad/s |
| **Suppression** | **0.693** |
| Largest quiver on the grid | 0.849 mm |
| Cell | 0.312 mm |

So the collisionless pseudopotential overstates this funnel's confining well by
**44%** — and the quiver is larger than the mesh, which trips
`rf.quiver-exceeds-mesh`, a non-suppressible violation. Averaging over an
excursion only describes something if the field is roughly linear across it, and
at 100 V it is not.

**The mesh compared is the one the oscillating field is known on**, not the density
grid's. The check is about representation: a solved RF sampled on a mesh coarser
than the excursion is being averaged over interpolation, and this funnel's RF is
solved on that 0.312 mm cell. An analytic RF has no mesh and reports an infinite
resolution, so a purely analytic drive never trips it — its validity is the
adiabatic one, quiver against the scale the field itself varies on — and a solved
DC gradient summed with an analytic RF does not lend the RF its cell. The density
grid used to stand in here, and the TIMS tunnel's exact quadrupolar confinement
then read as unresolved because its radial density cell was fine.

### The damping rate is the momentum-transfer rate

nu = q/(m mu), from the mobility the solve already has, rather than from the
number of collisions per cycle. Two reasons, and the first is quantitative: a
heavy ion in a light gas gives up only about the mass ratio of its momentum per
collision, so for m/z 500 in nitrogen the collision count overstates the damping
by roughly twenty times. The second is that a separately estimated collision
frequency would be a second number for a quantity the drift term already fixes,
free to disagree with it.

### What is checked

Closed forms, because the ideal quadrupole has them: its RF field is exactly
linear in position, so the well is exactly harmonic.

| | |
| --- | --- |
| Collisionless well against Dehmelt | exact |
| Its curvature against the secular frequency q Omega / sqrt(8) | exact |
| Suppression at nu = Omega | exactly 0.5 |
| Suppression at nu = 10 Omega | exactly 1/101 |
| Quiver amplitude at nu = Omega | exactly 1/sqrt(2) |

The secular frequency is written in the Mathieu parameter rather than in volts,
because q is what every published quadrupole result is quoted in and it is the
one spelling of the geometry the test does not get to choose.

### Two mistakes worth keeping

A first version of the tests wrote the quadrupole's field amplitude as
V r / r0^2, and every closed form came out **exactly four times too small** —
that field's potential is V (x^2 - y^2) / r0^2, so its gradient carries a factor
of two. The tests now ask the field for its own amplitude by sampling it, which
removes the whole class of mistake: what is under test is the relation between
the field and the well, not who spells the field which way.

And `ResolutionLength` is **positive infinity** for an analytic field, meaning it
has no resolution limit rather than an enormous one. Reading it as a differencing
step gave a step of infinity, a difference of infinity minus infinity, and an
effective field of NaN — while every potential stayed correct, so only the
gradient was wrong.

### The well, kept across the steps of a ramp

A ramped diffusive phase re-samples its coefficients and rebuilds its face
operator at every step, and where the field is driven every sample is a cycle
average: **one pass over the potential for the direct term and one over
the field for the well** (two until 2026-12-24, when the cycle it samples was kept), at each of five points per node — the node itself and
the two ends of the central difference on each of the grid's two axes (seven until 2026-12-27: the pair off the plane was worked out and nothing read it). An elution scan holds every
RF amplitude and walks only the DC, so the *oscillating* field is the same at
every step and so is its mean square. Only the direct term moves.

So `PotentialAt` is now exactly the sum of `DirectPotentialAt` and `WellAt`,
asserted bit-for-bit over a spread of points and four RF phases, and a ramped
run keeps the well per node and recomputes only the direct term. It is
**keyed to the RF definition**, not to agreement at a few spatial probes. A bounded
drive can change entirely between probes: the former guard retained a well four times
too shallow when its amplitude doubled. Reuse now requires the same immutable RF
patterns, amplitudes, phases, species, damping and differencing settings. Unknown
field implementations and position-dependent damping callbacks conservatively rebuild.
A DC-only ramp can reuse the well; an RF change cannot. `DiffusionResult.WellRebuilds`
rides out beside `Assemblies`, per phase in `einzel run --json`, because a saving
nothing reports is a saving nobody can check.

**Five points, not one**, and that is what makes the saving free of consequence.
Caching only the node value would force the central difference to be split into a
direct part and a well part, and `(D+ + W+) - (D- + W-)` is not bit-identically
`(D+ - D-) + (W+ - W-)`. Holding the well at all five lets the difference be
taken exactly as the field takes it.

The following is the **historical benchmark with the former probe guard, at seven points**, not a
new timing claim for definition-based invalidation.

| Synthetic DC ramp, 129 x 33 nodes, 20 steps | cached | reference |
| --- | --- | --- |
| Well rebuilds | **1** | 0 (no cache) |
| Driven-field evaluations | 490,208 | 9,609,600 |
| Driven-potential evaluations | 4,804,800 | 4,804,800 |
| Nodes of the final density that differ | **0 of 2,145** | — |
| Collected ions | 3.46411859447254722 | 3.46411859447254722 |
| Wall clock, analytic drive | 576 ms | 2,119 ms |

The reference path is reached with a **pass-through wrapper** rather than a
switch: the cache engages on the concrete `PonderomotiveField` type, so a
forwarding `IElectrostaticField` around one gives the arithmetic the solver did
before, with no knob in the engine and none in the model format.

**Field evaluations fall 19.6x and potential evaluations not at all**, which is
the half of the original inference that was wrong. It read "about a sixteenth per
step"; the direct term is the *cycle mean of the potential* and needs its sixteen
samples whatever the ramp moves. Total evaluations fall 2.72x, and the wall clock
3.7x on an analytic drive — more than the count ratio, because a field evaluation
costs more than a potential lookup, and more still where the field is solved.

**And on the shipped TIMS analyzer the cache does not hold, for a reason that is
not the cache's.** Its `walk` phase rebuilt the well at **30 of 30** assemblies,
because the well at a fixed point genuinely moves between successive instants of
the ramped field — by a relative 1.8e-5 at the median. Deterministic (asking the
same field twice reproduces the well to the bit) and over exactly one drive
period (1/850 kHz, checked). Two controls:

| | median step-to-step change in the well |
| --- | --- |
| ramp rate cut 100x (40 → 39.8 V instead of 40 → 20 V) | 3.6e-5 — **not smaller** |
| RF amplitude 25 V | 7.0e-5 |
| RF amplitude 100 V (shipped) | 1.8e-5 |
| RF amplitude 400 V | 1.2e-6 |

So it scales as **1/amplitude** and not with the ramp rate, which is the
signature of an additive absolute contamination cross-multiplied with the drive:
something that is not the drive is entering the mean square of the *oscillating*
field.

### The obvious candidate is real, exactly quantified, and not this

The candidate was the ramp advancing inside the averaging window, so that a slow
drift is averaged as though it were part of the quiver. It was recorded as
**refuted by its own control**, since a hundredfold slower ramp did not reduce
the jitter. That reading was wrong, and the mistake is worth more than the
number: **the hypothesis is about a bias and the control measured a jitter.**

The mechanism is real and structural. `SequencedRun.Instant` returns
`new TimeShiftedField(driven, atSeconds)` — a shifted *view* of a field that is
still varying, not a frozen snapshot — so the ramp genuinely does keep moving
inside the averaging window. Writing the window average of
`|osc + drift − mean|²` as `var(osc) + var(drift) + 2cov`, the identity
`Σ s·cos(2πs/N) = −N/2` evaluates the covariance at `−A·r·T/(2N)`, so to first
order the relative bias is **−2rT/(NA)**. Keeping the drift's own variance makes
the form exact:

| | rate (V/m/s) | measured | closed form |
| --- | --- | --- | --- |
| | 1.61e3 | −2.36759e-6 | −2.36759e-6 |
| | 1.61e4 | −2.36705e-5 | −2.36705e-5 |
| | 1.61e5 | −2.36169e-4 | −2.36169e-4 |

Every digit, across a hundredfold in rate and a sixteenfold in amplitude
(`PonderomotiveRampLeakTests`).

**And a linear ramp has a constant slope, so the term it injects is the same at
every instant.** The well is *offset*, identically at every step, and
differencing successive steps cancels it exactly — measured at the 1e-15
floating-point floor for every rate including the fastest, while the bias at that
rate is 2.4e-4. The cache's guard compares steps, so it is blind to this by
construction; and the control that slowed the ramp was watching the same
difference, so it could not have moved whatever the mechanism. **A control that
measures a different quantity from the hypothesis neither confirms nor refutes
it.**

Two consequences. The bias is a **geometry** effect, not a ramp effect alone: a
ramp perpendicular to the drive has no covariance to enter through and biases
nothing (5.96e-7 against 2.36e-4, four hundredfold). In this tunnel the DC
gradient is axial and the quadrupole RF transverse, so on the axis they are
orthogonal and there is no bias at all, and off-axis only the DC's radial
component couples — which puts the shipped analyzer's bias at **2e-6 or below**,
and that figure is an upper bound assuming full parallelism.

### And the jitter is the same term, carrying the phase the window opens at

The bias above is only the part of the covariance that survives averaging. The
full discrete covariance carries the RF phase `φ₀` at which the averaging window
opens, because the two sampling identities are not the same size:
`Σ s·cos(2πs/N) = −N/2` while `Σ s·sin(2πs/N) = −(N/2)·cot(π/N)`. So

`2cov = (A·r·T/N)·[−cos φ₀ + cot(π/N)·sin φ₀]`

and with N = 16 the cotangent is 5.03: **the phase-dependent part is five times the
constant one.** Its peak-to-peak relative swing is `4rT / (N·A·sin(π/N))`, measured
against that closed form to every digit at 25, 100 and 400 V/m.

A diffusive step is set by a stability limit, not by the drive, so it is never a
whole number of RF periods and every assembly opens its window somewhere else in
the cycle. **That is the jitter.** For the shipped analyzer — 60 V over 46.6 mm in
8 ms, 850 kHz, and the quadrupole field about a millimeter off axis — the closed
form gives **1.94e-5 against the measured 1.8e-5**.

**Refining the cycle sampling does not fix it.** As N grows `cot(π/N) → N/π`, so
the swing tends to `4rT/(πA)` and stops depending on N at all. That is a real
property of averaging a ramp across a window rather than an under-sampled
integral, and it says the fix is to keep the ramp out of the average rather than
to average harder. Detrending the window instead of de-meaning it is also wrong:
the least-squares slope of a sinusoid sampled over one period is not zero, so
detrending removes `6/(N²−1)` of the well — 2.4 percent at N = 16, five thousand
times the jitter it would remove.

What the pseudopotential is defined at is an *operating point*. The ramp sets the
operating point and does not belong inside the cycle it is averaged over, which is
what `Effective`'s own comment already says for the case where a ramp is the only
time dependence: "what a slow ion feels from a ramp is the field at this instant".

**One recorded observation this does not reproduce**, and it is the control that
prompted the original refusal: the jitter is linear in the ramp rate, so a
hundredfold slower ramp must give a hundredfold smaller swing, and the recorded
figure is 3.6e-5 — larger. That cannot be this mechanism at that rate, since the
swing is bounded above by `4rT/(N·A·sin(π/N))`. Either the slower-ramp run was not
at a hundredth of the rate, or a second term is present. It is now a sharp test
rather than an open puzzle, because there is a prediction to compare against.

### Fixed: the operating point is held while the cycle is averaged

A pseudopotential asks what an ion feels from a field that **repeats**. A ramp does
not repeat, so it has no business inside the window being averaged over; what it
does is set the operating point the average is taken *at*.

`ITimeVaryingField.AtOperatingPoint(t)` returns the field with its non-oscillatory
time dependence held at `t`, leaving the drive oscillating. The default is `this`,
so an unsequenced model is untouched by construction rather than by tolerance.
Five of the seven implementers do something: a sequenced solve holds its stage and
ramp fraction, a sequenced analytic element holds its state selection, and the three
wrappers pass the instant to what they wrap; a bare oscillation takes the default.
The sequenced analytic case was missed on the first pass and found by review — the
interface member carries the enumeration now, because a default decides for every
implementer at once and the one that needs to disagree gets no compiler error. It is applied in `DiffusionRun.Effective`, the single place a
`PonderomotiveField` is built, and the instant is a **required** parameter: a
caller that does not know which operating point it means has no safe guess.

Measured on the shipped analyzer with an elution ramp, with the unfrozen path in
the same run as its control — because "the well no longer moves" is also what a
field nobody sampled would report:

| | movement in the well across a cycle |
| --- | --- |
| ramp still running in the window | 3.15e-6 |
| **operating point held** | **6.53e-14** |

**Both halves of the operating point are held, the stage and the ramp fraction.**
A window straddling a phase boundary was averaging two operating points, which is
the same error — and is the reason `SequencedRun` probes a period *inside* a
phase's end rather than at it. So this changes a **held** sequenced diffusive run
as well as a ramped one, which is stated rather than buried; the full suite is
green, so nothing crossed a tolerance.

**The test that has guarded this passes and never exercised it.**
`AnAmplitudeRampRebuildsTheWellAndADirectRampDoesNot` asserts a DC ramp rebuilds
the well once, and its harness builds a *fresh field per instant*, baking the DC
in as a constant. It was holding the operating point by hand. That is why it said
"once" while the shipped analyzer said thirty of thirty: it asserted the intended
design and not the implementation, and the fix makes production do what it had
always assumed.

The tolerance is deliberately **not** loosened to cover it. A tolerance chosen
larger than a variation nobody has explained is caching over that variation, and
the same measurement says something a reader should know anyway: a ramped driven
diffusive run's well is not the well to better than about 1e-5, so the number to
settle is the jitter and not the tolerance. Until it is settled the saving is
realized on ramps whose well is genuinely held and not on that model.


## Electrodes absorb for the whole run, not only the seed

An electrode used to empty the *initial* density and nothing more. That stops a
source placed inside metal from starting there, which is the case that reads as an
instrument losing everything — and it does nothing at all about density that
arrives later. A funnel's rings shaped the field and then let the density pass
straight through them, so every diffusive transmission figure was an upper bound
with nothing saying so.

The mask is now built once and handed to the solver, which holds those cells at
zero at every step. A conductor is **an open boundary with a name**: the density on
the far side of the face is zero, so the Scharfetter–Gummel flux reduces to
`B(-P) n_here`, which is non-negative for any potential drop across the face. An
electrode can therefore only take and never give, and that falls out of the scheme
rather than needing a clamp — including when the field is pushing ions the other
way, which is the case a sign error would show up in.

| Check | Result |
| --- | --- |
| A wall across the channel, against the same run without it | 100.00% collected to 0.00%, all of it named on the wall |
| An electrode downstream of the source, nothing inside it at t = 0 | 100.00% lands on it |
| Ions conserved with an absorber and the field reversed | 100.0000% |

The control matters more than it looks. On its own "almost nothing was collected"
is equally consistent with a solver that lost the density somewhere, in a scheme
whose whole point is not doing that; what is asserted is the difference the metal
makes.

**The seed's own overlap now joins the same ledger.** It used to be deleted after
the launched population had already been counted, so launched, collected, remaining
and the named losses did not add up — and an itemization that does not add up is
worse than none, because it reads as complete.

## The gas can move, and the diffusive mode now sees it

`transport.gas.driftVelocity` has been in the model format since the collision
models landed, and the event-driven side has always used it: a moving gas shifts
the Maxwellian the ion scatters off. **The diffusive mode ignored it entirely** —
declared, validated, carried through compilation, and dropped at the solver. That
is the same shape as the two evidence-discarding bugs already recorded here: a
declared input that one path honors and another silently does not.

Advection by a moving neutral **is not the gradient of anything**, so it cannot
enter as a potential difference. It enters the Scharfetter–Gummel exponent
directly, as `P_gas = v.n h / D`, which is the same exponent the field term already
is — by the Einstein relation `q(phi_here - phi_there)/kT` *is* `v h / D` — so the
two simply add and the scheme stays exact for a linearly varying total drift.

**Sampled at the face, averaged over its two nodes.** That is what keeps it
conservative: the neighboring cell computes the same average with the opposite
sign, so the two cells sharing a face agree about how much crossed it. Sampling the
gas at the cell center instead would repeat, exactly, the bug that made a seeded
Boltzmann equilibrium drain from the middle at 4.7x per millisecond.

| Check | Result |
| --- | --- |
| Centroid speed with no field, gas at 40 and 120 m/s | **1.000000** each |
| Centroid speed against muE + v_gas, gas plus and minus 60 m/s | **1.000000** each |
| A still gas against no gas velocity at all | bit-identical, every node |
| Ions conserved with a moving gas across a varying field | 100.0000% |

Tight on purpose. Scharfetter–Gummel is exact for a drift that varies linearly
across a cell and a uniform one trivially is, so the first moment is not an
approximation converging with the mesh — it is the scheme's own answer, and a band
wide enough for a discretization error would accept a term that is merely the right
size. The reversed gas is the control: a sign error is invisible when the gas and
the field push the same way.

**Both cases are reported, per REG-2.** A model that declares a flow gets the ratio
that says which is carrying its ions — at 50 V/m and 30 m/s of gas, `gas.flow`
says 6.5 and "the gas is carrying these ions, not the field". A model that declares
*none*, above the 10⁻² mbar where spec figure 4 makes a velocity field a
requirement rather than a benefit, gets `gas.stationary-above-flow-threshold`.
A stationary gas is a modeling choice and it does not look like one in the output.

**The event-driven mode refuses a flow field rather than ignoring one.**
`CollisionSampler` schedules and draws without a position — `Collide` takes a time
and a velocity — so it cannot evaluate a velocity that varies with position. A
uniform `driftVelocity` it uses as it always did; a `Flow` object it refuses by
name, because the alternative is a run that quietly used the uniform value and flew
an ion through a declared jet as though the gas were standing still.

## A conservative operator, written twice, right once

The cylindrical Poisson operator is in conservative form — flux through a ring's
outer face minus its inner face, over the ring's own volume — and the reasoning is
recorded in [Numerics](numerics.md). **The density solver was not.** It computed a
flux per unit area and applied it as though the two cells sharing a radial face had
the same volume. In an axisymmetric solve they do not.

The weight a face needs is its area over the cell's volume, `A hy / V`, which is
identically **1** in the plane — so an isotropic solve multiplies by one and is
unchanged to the last bit — and `1 ± hy/2r` in a cylindrical one. **On the axis it
is 4**, because the inner face has no area and the cell is a disk rather than a
ring: the same factor of four the cylindrical Laplacian carries there, from the same
geometry.

The error was therefore largest on the axis, which is exactly where a funnel
concentrates its ions. On the shipped funnel at 2 mbar, cylindrical, with absorbing
rings and a 50 m/s gas flow, the ion ledger closed to **95.99%**. With the face
weights carried it closes to **100.0001%**.

Two things about finding it are worth more than the fix.

**It was invisible until the ledger was made to close.** Before interior electrodes
absorbed continuously and the seed's own overlap was accounted for, launched,
collected, remaining and the named losses never had to add up — so a four percent
leak had nowhere to show.

**Every conservation test in the suite was Cartesian**, where the weight is
identically one. They passed for a reason that did not generalize, which is the same
failure mode as the uniform-field conservation test that hid the cell-centered drift
sample. The new test is cylindrical, and it is backed by an exact assertion on the
weights — 4 on the axis, `1 ± h/2r` off it — because a conservation figure can be
nearly right with a wrong weight and an exact 4 cannot.

The stability limit had to follow: a weighted face scales the outward coefficient
with it, so the explicit step on the axis is four times shorter than the unweighted
rate says. `einzel estimate` takes the weight from the same function the run does,
so the two still cannot disagree about what a step is.

## The gas can vary from place to place

A single declared vector is a stream, not a jet. Spec figure 4 requires a velocity
**field** above 10^-2 mbar and §21 lists "gas velocity import" among Phase 3's
deliverables, and the reason is written into GAS-1 itself: the neutral jet off an
inlet capillary "drags ions and frequently dominates the axial DC gradient", and it
is not uniform across a ring stack.

```json
"gas": {
  "model": "hardSphere",
  "pressure": { "value": 2, "unit": "mbar" },
  "velocityField": { "path": "flow.vti", "array": "velocity" }
}
```

**VTK ImageData, which is what this engine already writes.** No format to decide
and no dependency to take: reading a *format* carries no license obligation, and
linking a library would (RND-13). The path resolves against the **model document's
own directory**, not the working directory, so a model means the same thing
wherever the command is run from.

**ASCII only, and stated rather than discovered.** Binary, appended and compressed
payloads are the majority of real VTK files and none is read; a file this cannot
read is refused by name with the ParaView setting that fixes it. Same kind of
deliberate subset as EXT-7's JSON Schema one — the alternative is base64 and zlib
inside a reader whose whole job is to get a few thousand numbers into an array.
A velocity that is not a number, which a flow calculation writes inside a wall, is
refused too: an ion flown through one takes a step that is never accepted.

**Einzel consumes a velocity field and does not compute one.** That boundary is the
same one §17 draws around visualization. A compressible flow through a
differentially pumped stack is a CFD problem, and a half-hearted one inside an
ion-optics engine would be worse than none, because it would look like an answer.

### What is checked

| Check | Result |
| --- | --- |
| An imported *uniform* field against a *declared* uniform one | agree to 2 ulps |
| Trilinear against a linear field | exact, 1e-9 over the whole box |
| Exactly at a node | the sample itself |
| An accelerating flow against uniform at each end | strictly between, both ways |
| A file this engine wrote, read back | every node exactly |

The first is the one that makes the import trustworthy: two entirely separate paths
to the same gas — a vector in the document, and a file read, interpolated and
sampled per node — give the same answer. **Two ulps rather than bit-identical, and
the reason is worth knowing:** interpolating a constant returns that constant only
to rounding, because 30(1−f) + 30f is 29.999999999999996 for plenty of f. That is
inherent to sampling and is not something a reader can fix.

### Two refusals and a qualification

**A caller that cannot resolve the path is refused, not run in a still gas.**
Resolving needs the model file's directory, and a study or a figure of merit meets
the transport without one. That is precisely the shape of the bug where
`driftVelocity` was honored by the event-driven mode and silently dropped by the
diffusive one, so the transport refuses rather than substituting a gas that stands
still.

**A scalar array where a vector is needed is refused by name**, because a CFD export
carries pressure and density alongside velocity and the first array in the file is
as likely to be either.

**The overhang is reported rather than absorbed.** An imported field covers the box
it was solved on, and the tracked region need not be the same box. Outside it the
edge value is continued — right for a stream through a tube, wrong for the end of a
jet, and the samples do not say which — so `gas.flow-imported` states what fraction
of the tracked region was extrapolated rather than measured.

## A clamp that protected nothing and capped the drift

Scharfetter-Gummel's exponent `P = v h / D` is the ratio of drift to diffusion
across one cell, and the Bernoulli function it feeds handles a large one **exactly**:
zero above +40 and `-x` below -40 are the true limits, not approximations to them.

The flux clamped `P` to ±40 before calling it. That protected nothing — Bernoulli
guards its own exponential — and it capped the effective drift at `40 D / h`,
whatever the field and the gas actually were.

| | |
| --- | --- |
| Cell Peclet on the corpus drift tube, field alone | 25.4 |
| The same with a 120 m/s gas flow | 42.3 |
| Closed form `L / (mu E + v_gas)` | 126.7 us |
| Measured, clamped | 135.1 us, **6.7% long** |
| Measured, unclamped | 127.8 us, **0.86% long** |

The 0.86% is the packet's own spread, and the thing that makes it convincing is
that it is now **the same 0.86% with and without the flow** — a residual
independent of the drift speed is a packet effect; one that grows with the drift is
a scheme effect.

**What found it, and what did not.** The advection tests already in the suite run
at a cell Peclet of 16, below the clamp, and pass at 1.000000. They were correct
and they could not see this. What saw it was an example whose expected number is a
*division* — `L / (mu E + v_gas)`, with both declared rather than derived, so there
was nothing for the engine to agree with itself about. A scheme checked only
against its own past output keeps a defect like this indefinitely.

The suite now has a case at cell Peclet 105 and 209, exact to a part in a million.
The stability step needed no change: the Courant limit was always taken against the
true drift, so removing the cap makes the flux agree with the step rather than
sitting conservatively under it.

## Crossing between the two modes (SEQ-1)

Trajectory legs honor the declared gas with separate reproducible collision streams
per member and phase. With `direct` or `pic` space charge, they advance collectively
through `PacketIntegrator`, using the surviving population and the packet's actual
positions. The self-field is rebuilt at a phase boundary; the result names this and
the shared-step approximation. Collision-quality warnings survive the leg.
A numerical failure cannot be passed into the next phase as a completed packet.
If every ion has arrived or been lost, subsequent phases remain empty without
conversion or reseeding; their centroid is absent.

§9 says an instrument is a timed state machine of "ordered phases with durations,
excitation overrides, **transport mode**, and transition conditions", and SEQ-1
adds that "a phase boundary may change transport mode; the conversion is explicit,
reported, and named as a source of uncertainty".

That is a real instrument's ordinary behavior, not an exotic case. Ions are
collected and thermalized in a gas-filled trap, where the description is a
density; then extracted into vacuum and flown, where it is trajectories. Until
now the two modes were peers that could not hand anything to each other.

**The third clause is the substance.** These are not two encodings of one state.
One direction discards information; the other needs information the source does
not have, and the only honest thing is to assume it and say so.

### Trajectories to a density: the velocities are gone

A density field is a scalar per cell. There is nowhere for a velocity
distribution to live — and that is not an implementation limit, it is what the
diffusive description *is*. Drift-diffusion holds precisely because the velocity
distribution has relaxed to the local equilibrium, so carrying one would be
carrying a quantity the model assumes away. Also gone: which ion was where, so
nothing downstream can correlate an outcome with a starting condition.

Bilinear deposit, and the population is conserved **by construction** — the four
weights sum to exactly one whatever the position, so no normalizing pass is
needed. Normalizing afterwards would pass the same test while hiding a weighting
error rather than preventing one, which is the argument the cloud-in-cell deposit
already makes.

An ion outside the grid is **counted, not clamped**. Clamping piles the escaped
population onto the boundary and makes a leaky instrument look confining.

### A density to trajectories: the velocities are invented

Position can be sampled — the density *is* a distribution over position. Velocity
cannot: a density says nothing whatever about how fast anything is moving. What is
assumed is the assumption the diffusive description already made — a Maxwellian at
the gas temperature, plus the local drift μE.

That is the right assumption and it is still an assumption. It is exactly right
while the ions are in the gas that thermalized them, and wrong the moment anything
has happened faster than the momentum-transfer time. `transport.velocity-assumed`
is a **validity violation** for that reason: a caller reading a flight time
computed from invented velocities, who does not know they were invented, has been
misled by the platform.

### What was checked

| | |
| --- | --- |
| Deposited population against declared | **exact** (4.0e6 to 1e-12) |
| Gaussian cloud's centroid, 20,000 ions | 10.0197 mm against 10.0000 |
| Its spread, x and y | 3.9544 / 3.9949 mm against 4.0000 |
| Equipartition of drawn velocities, 300 K | **1.0021** |
| The same at 1200 K | **1.0021** |
| Drift added, against μE | 18.472423 against **18.472423** m/s |
| A 4000 m/s beam, after a round trip | 0.2 m/s |

The two temperatures matter: one alone is consistent with a thermal draw *and*
with a constant that happens to match. The drift is taken as a difference between
two runs at the same seed, so the thermal part cancels and what is left is checked
against arithmetic the conversion has no part in.

### The discriminating check is cylindrical

**In an axisymmetric field a cell is a ring whose volume grows with radius**, so a
uniform density holds far more ions at the wall than on the axis. Drawing cells by
their density *value* would over-sample the axis — and the resulting packet looks
entirely reasonable: a cloud, in the right place, of about the right extent.

What separates the two is a closed form. For a uniform density in a cylinder of
radius R the radial distribution is p(r) ∝ r, so the mean radius is **2R/3**.
Weighting by density alone gives a uniform p(r) and **R/2**.

| | mean radius |
| --- | --- |
| Measured, 40,000 samples | **13.5177 mm** |
| 2R/3, population-weighted | 13.3333 mm |
| R/2, density-weighted — wrong | 10.0000 mm |

Run with the weighting removed it gives **10.0245 mm**, and **only that one test
of the ten fails**. The other nine pass, which is the whole point: a wrong
cylindrical weighting produces a packet nothing about the picture would question.

The azimuth is drawn uniformly, because an axisymmetric density genuinely does not
distinguish points on a ring. That is information the conversion *creates* rather
than carries, and it is why a round trip is not the identity even in distribution
for a packet that was never axisymmetric.

### A phase names its mode, and a run crosses the boundary

Schema **0.6**: a phase carries `mode`, and absent means the model's — the same rule
its parameter overrides follow, so a model with no sequence and one whose every
phase runs in the declared mode are the same run. `CompiledModel.Phases` carries
the schedule and `ChangesTransportMode` says whether any boundary actually
converts, which a sequenced run that stays in one description does not.

`SequencedRun` walks the phases. Each is an ordinary run of its own mode over its
own duration, and the orchestration is the boundaries. On the shipped test
instrument — launch, thermalize, extract:

```
settle       trajectory  ends    1.0 us  population 200  centroid x  11.370 mm
thermalize   diffusion   ends   21.0 us  population 200  centroid x  11.370 mm  converted
extract      trajectory  ends   26.0 us  population 200  centroid x  11.380 mm  converted
```

**The middle row is the conversion made visible.** Flying, the packet advances
1.37 mm in a microsecond at the momentum it was launched with. As a density it
does not move at all over twenty times longer, because the diffusive drift is μE
and E is zero here. That is not a defect — it is what the conversion *means*.
Drift-diffusion holds precisely because the velocity distribution has relaxed, so
the momentum genuinely is discarded, and this is what discarding it looks like from
outside. Position, the one thing both descriptions carry, survives to the fourth
decimal.

**The first phase may be the trap**, which is the ordering the requirement was
written about — ions are collected and thermalized in a gas, and only then extracted.
Seeded through `DiffusionRun.Seed`, the same function a wholly diffusive `einzel run`
uses, rather than a second implementation: `run` and `test` once computed one flight
time two ways and disagreed by 1.3e-10, and the fix was to collapse them.

**Reusing that path corrected two numbers.** A first version of the orchestrator
built its grid with `new Grid2D(...)` where `GridFor` uses `Grid2D.OverBox`, which
rounds intervals up to a power of two — so one model got *two different grids*
depending on which path ran it. And its mobility helper ignored `Derived`, so a
mobility the document derived from a cross section came back as the stored value
rather than the re-derived one. A third gap closed with them: the diffusive leg
passed no absorbers, so electrodes did not absorb during a diffusive phase —
the defect that once made every diffusive transmission an upper bound with nothing
saying so, reintroduced locally.

**A trajectory leg starting part-way along the timeline is flown against a
`TimeShiftedField`.** The integrator always starts at t = 0, so a leg beginning at
21 µs has to be handed an instrument shifted by 21 µs rather than a start time it
has nowhere to put. Wrapped rather than adding one to `IntegrationSettings`, which
is the precedent `AxisymmetricField` and `PonderomotiveField` set: the transport
core carries every validated number here, and refactoring it to add a case beside
it is how those get quietly lost.

### Through the CLI

`einzel run` forks on `ChangesTransportMode` before it forks on the model's own
mode, because a model may declare `diffusion` and still have a sequence that leaves
it — the sequence is the more specific statement.

```
packet center 9.999117 mm

  trap         diffusion   to    20.00 us   200 ions in     - trajectories  x  10.000 mm
  extract      trajectory  to    25.00 us   200 ions in   200 trajectories  x   9.999 mm  converted

sequence      1 mode conversion(s), 0 ions arrived
```

**The dash is not a zero.** A diffusive phase has no trajectories at all, which is a
different statement from having none left. And `packet center` rather than
`final x`, because a sequenced run has no single ion whose final position it could
be.

`--json` carries a `sequence` block with the same per-phase account, `flightTime`
as `null` under the finite-double policy, and every conversion warning on it. The
manifest records **`diffusion -> trajectory`**: one mode would make a manifest claim
to determine a run it does not describe, and transport mode is a field §14 names
explicitly.

**Two defects this project had already fixed once, met again.** A successful
sequenced run exited `ConvergenceFailure`, because the exit logic knew
`StopConditionMet` and `DensityEvolved` and nothing else — the same list that had
to learn `DensityEvolved` after a working diffusive run reported itself as a
failure. And the printer showed `flight time NaN +/- NaN`, because the fix that
made those lines *absent* for a density was gated on `run.Diffusion is null` and a
sequenced run has that null too. Both are cases of a fix written as a list of known
modes rather than as the question being asked.

### A driven geometry inside a diffusive phase

A driven structure has no static field to step a density through, and the time-free
interface answers with the RF at the phase's first instant — a field that exists for
no length of time. What a slow ion in a gas feels is the cycle average, and the
sequenced path now uses **the same `Effective` wrapper the wholly diffusive path
does**, shared rather than written twice.

**This was the fifth occurrence of one defect**, and the first one I introduced
myself: a time-varying quantity reached through a time-free interface does not fail,
it answers at an arbitrary instant. Before this it was `einzel solve` reporting the
DC pattern of a driven geometry, the diffusive mode stepping a density through a
snapshot, `SuperposedField` becoming a snapshot when a driven member was summed in,
and the renderer drawing the same instant on every frame.

Measured on a four-rod quadrupole at 2 mbar, packet released 1.5 mm off axis:

| | packet after 60 µs |
| --- | --- |
| 400 V drive | **0.2341 mm** |
| drive off | 1.5000 mm |

**The geometry had to be four rods, and the first version of this test taught that.**
Two plates give a nearly *uniform* field between them, and the ponderomotive force
goes as ∇E² — so there was no well, the packet moved 0.1% whether the drive was on
or off, and the test passed on a threshold of "less than where it began". A
confinement test on a geometry that cannot confine measures nothing.

### How many cells the packet is wide, and why nothing used to say

**Found by a study, not by a test, which is why the check now exists.** Every study model in
this project declares **256 intervals** in x while the shipped `tims-analyzer` template
declares 512. On the analyzer's own operating point 256 is **2.7 cells across the packet**,
and refining it moves the answer:

| intervals | cell / mm | cells per sigma | arrival sigma / us | elution peak / V |
| --- | --- | --- | --- | --- |
| 256 | 0.268 | 2.7 | 133.52 | 21.119 |
| 512 | 0.134 | 5.3 | 114.55 | 21.141 |
| 1024 | 0.067 | 10.6 | 107.31 | 21.149 |

Richardson on the three gives an **observed order of 1.39** extrapolating to **102.8 us**, so
256 intervals is about **30 percent wide** and every resolving power taken from such a run is
about 30 percent low. The implicit step at a gain of 64 adds a further 3.4 percent.

**The fourth column is what makes this reportable as a number rather than a caution.** The
elution *voltage* is converged at all three meshes - 0.14 percent across a fourfold
refinement - so the error is in the width and nowhere else. A figure that is a position, a
transit time or a transmission is not at risk; a width, a resolving power or anything derived
from one is. `diffusion.packet-resolution` says which, on every run (REG-2), and
`diffusion.packet-under-resolved` is a validity violation below **four cells**, which is where
the measured error passes a fifth.

**What the check cannot see, stated on it.** The packet is measured at its seed and at the end
of the run, and a TIMS analyzer's is narrowest **in between** - parked at its balance point,
at the equilibrium `sigma_z^2 = (kT/q)/|dE/dx|`, which is narrower than either. So passing is
a floor on the coarseness rather than a certificate. Sampling every step would cost a full
grid pass per step, which is why it is not done.

**And the end state counts only if it is still a packet.** A run that collected almost
everything leaves a sliver against the collecting face, and a second moment over that is the
width of a residue - it read **0.3 cells on the corpus drift tube where the seed is 3.0**. The
check now uses the end state only where at least a hundredth of the launched population
survives, and says when it has fallen back to the seed alone. That is the third time this
project has had to guard a statistic against being computed over a residue, after contouring a
density orders below one ion and reading an elution onset off a Boltzmann tail.

## Not built

Nothing outstanding for SEQ-1. The remaining diffusive-mode gap is unrelated to
sequencing: `IGasFlow` has one implementation beyond an imported field, so a funnel's
transmission is still computed in a gas that is either standing still or moving all
in one piece.

## The density is an output you can look at

TRN-2 makes a density the output of this mode the way a trajectory is the output of
integration, and RND-8 forbids drawing lines through one. Until recently the
prohibition had nothing on the other side of it: the mode's principal result could
not be looked at in any form, only summarized into a transmission and a transit
time.

`einzel run --vtu` on a diffusive model now writes `<model>.density.vti` — VTK
ImageData on the density grid, ions per cubic meter at the nodes, with the
warnings recorded in the file's own header per GRD-2. Section 21's argument for
VTU in Phase 1, that ParaView supplies the whole visualization story before any
shell exists, applies to a density at least as strongly as to a field.

`einzel render section` draws it too, as contour lines at **decades** below the
peak rather than at even fractions: a density spans orders of magnitude, so evenly
spaced levels draw the top decade several times and the tail not at all. The levels
are recorded in the figure's own provenance, because a density plotted without them
is a shape rather than a measurement. A run whose ions have all reached a boundary
leaves an empty box — correctly — and says so as `render.density-empty` with the
change that would produce a picture, since drawing nothing and saying nothing looks
identical to a figure where the density was never computed.

## An implicit step, and when it is worth taking

The explicit scheme is bounded by the faster of two limits: diffusion, `h²/2dD`, and
Courant, `h/v`. In a driven structure the second is severe and for a reason worth
stating — the ponderomotive well's gradient is steepest at an electrode edge, which is
exactly where the density is almost zero. **The step is set by a region where nothing
is happening.**

Backward Euler has no stability limit. It is solved by red-black Gauss-Seidel on the
same assembled Scharfetter-Gummel coefficients the explicit path uses, and the
load-bearing property is not the stability:

> **Positivity survives a partial solve.** The update is
> `n' = (n + dt Σ b n'_neighbor) / (1 + dt Σ a)`, and every term in it is
> non-negative — the densities, the flux coefficients and the step. Each sweep is a
> non-negative combination of non-negative numbers, so the iterate is a valid density
> however far from converged it is. A scheme that went negative on the way would be
> unusable however stable it was, because a negative density is a quantity that has
> stopped meaning anything.

**What a sweep multiplies by is worked out once.** `dt b` for each face and `1 + dt Σ a` change
only when the step or the operator does, and a sweep used to form them again for every cell, four
faces at a time, with a test at each of whether the face leaves and whether the cell is metal. A
`FaceCoefficients` keeps them for the step it was last asked for. The ledger of what left walks a list
of the faces that leave, not every face of the grid, and the explicit step has its four faces written
out. The answer is the same to the last bit (`DensityStepTests` compares every node, the
sweep count and every loss with a step written from the definition).

| model | before | now | |
| --- | --- | --- | --- |
| `pnnl-ion-funnel`, a whole run | 168.1 s | 61.6 s | 2.7x |
| `tims-analyzer`, a whole run | 52.5 s | 20.5 s | 2.6x |
| `tims-front-end`, its first 60,000 steps | 122.1 s | 54.6 s | 2.2x |
| `tims-tandem`, its first 60,000 steps | 83.5 s | 50.8 s | 1.6x |

The last two are of a trial of this change; their whole runs take hours and were not repeated. With every phase cut to
0.8 and 1.5 percent of its length, and the field's solve in the time, the finished code took 13.9 s for 20.1 and 16.4 s for 23.5.

It costs an implicit run 40 bytes a node a species, which `einzel estimate` charges.

### It pays where Courant binds and costs where diffusion does

The gain buys steps and charges sweeps, and how many sweeps depends on which limit the
explicit scheme was up against. **The Gauss-Seidel iteration's difficulty is set by the
diffusive part of the operator**, so a step that is long by Courant's standard but
still short by diffusion's converges in a few sweeps.

The shipped ion funnel at 2 mbar, 5 µs of flight, 257 × 129 nodes — drift limit 195 ps
against a diffusion limit of 747 ns, a factor of 3,800:

| scheme | gain | steps | sweeps/step | wall | speedup | vs explicit |
| --- | --- | --- | --- | --- | --- | --- |
| explicit | 1 | 25,615 | — | 69.07 s | 1.0× | — |
| implicit | 4 | 6,404 | 3.0 | 50.58 s | 1.4× | 0.008% |
| implicit | 16 | 1,601 | 3.0 | 14.80 s | 4.7× | 0.028% |
| implicit | 64 | 401 | 3.0 | 6.39 s | **10.8×** | **0.108%** |
| implicit | 256 | 101 | 4.0 | 3.90 s | 17.7× | 0.427% |
| implicit | 1024 | 26 | 4.9 | 3.22 s | 21.4× | 1.673% |

**The error is exactly linear in the step** — 0.008 / 0.028 / 0.108 / 0.427 / 1.673
percent for gains rising fourfold — which is textbook first-order backward Euler and is
itself a check that the implicit path is right rather than merely stable.

**And it does not accumulate over a longer flight; it falls.** The same comparison over
50 µs rather than 5:

| scheme | gain | steps | sweeps/step | wall | speedup | vs explicit |
| --- | --- | --- | --- | --- | --- | --- |
| explicit | 1 | 256,143 | — | 709.45 s | 1.0× | — |
| implicit | 4 | 64,036 | 3.0 | 577.00 s | 1.2× | 0.004% |
| implicit | 16 | 16,009 | 3.0 | 127.50 s | 5.6× | 0.015% |
| implicit | 64 | 4,003 | 3.0 | 33.69 s | **21.1×** | **0.057%** |
| implicit | 256 | 1,001 | 4.0 | 12.64 s | 56.1× | 0.225% |
| implicit | 1024 | 251 | 5.0 | 5.91 s | **120.1×** | 0.894% |

At gain 64 the error **halves** against the 5 µs window, 0.108% to 0.057%, and at 1024
it goes 1.673% to 0.894%. The backward-Euler error is concentrated in the initial
transient, where the density is changing fastest; once the packet has settled into the
well the scheme tracks it. So the shorter window's figures are the pessimistic ones, and
a real 900 µs run is better than either table says.

**The speedup grows with the window for the same reason the sweeps do not**: the
explicit cost is linear in the flight while the implicit one stays at three sweeps a
step. 10.8× at 5 µs becomes 21.1× at 50 µs, at the same gain and a smaller error.

**And the opposite case, stated because it is equally true.** A plain drift tube whose
explicit limit is already near its diffusion limit gets no such bargain: the sweeps per
step climb from 11.0 at gain 1 to 88.7 at gain 16, and at a useful accuracy the
implicit scheme is *slower* than stepping explicitly. Quoting only the funnel would be
selling a general speed-up that does not exist.

So the funnel's 843,000 steps over 900 µs become about 13,000 at gain 64, and a run
that took hours takes minutes.

### What says it is correct rather than merely stable

Stability and positivity are cheap to satisfy and cannot see a wrong operator. What can
is the **Boltzmann equilibrium**: Scharfetter-Gummel is built so that its zero-flux
state is exactly `n_there/n_here = B(-P)/B(P) = exp(P)`, with P precisely `q dφ/kT`. That
is a property of the *space* discretization, so backward Euler must hold it at any step
— the right-hand side is already the fixed point.

**It holds to 8.9e-16 in log density over three decades, at a step a thousand times the
explicit limit, in two steps and two sweeps.** One sweep per step, because the previous
density *is* the answer and Gauss-Seidel recognizes it immediately.

The test was verified by breaking the solve the way a real mistake would — gathering a
neighbor with this cell's outward coefficient instead of its inward one. That stays
non-negative and stays stable, and **the non-negativity tests still passed**; the
equilibrium moved by factors of 6 to 18.

### What it cost elsewhere: the flux is now assembled once

Both schemes read one `FaceCoefficients`, built once per run. Everything that decides a
face coefficient — the mesh, the mobility, the field, the gas, the face weight — is
fixed for the whole run, so the explicit path stopped recomputing two exponentials per
face per step, which a driven funnel was paying about a million times over.

**The refactor is bit-identical**, asserted rather than assumed: over four
configurations spanning Cartesian and cylindrical meshes, still and moving gas,
interior absorbers and all four edge kinds, the density field, the collected count and
every named loss come back the same to the last bit. That required keeping the
*factored* form — storing `scale`, `B(-P)` and `B(P)` separately rather than the two
products — because `(w·s·b)·n` and `w·(s·(b·n))` differ in the last bit, and a refactor
of the code carrying every validated diffusion figure here deserves the one check with
no slack in it. The ledger reads the same expression for the same reason; a first
version used `Out × density` and came back 1 to 3 ulps out.

## Not built

*Three entries that used to head this list are gone — a gas flow in the event-driven
mode, a pressure field, and pressure gradients. See "The event-driven models see a gas
that moves" and "The gas can be thin in one place and thick in another" below.*

- **A temperature field.** The one thing about a gas that still cannot vary from place
  to place. An imported pressure is read as a density through `n = p/kT` at the model's
  single declared temperature, which is an assumption the document already made — but
  it is now the only one left, and a real differentially pumped instrument has a
  temperature gradient as well as a pressure one.
- **Inelastic channels.** Collisions are elastic. No fragmentation, no
  collision-induced dissociation, no internal energy at all.
- **A default that chooses the scheme.** The implicit step below is opt-in and takes
  a gain the caller picks. Both limits are computable before the run, so their ratio
  could pick the scheme and set the gain — but what the gain should be is an
  *accuracy* question, and nothing here measures the accuracy of a step it has not
  taken. Richardson extrapolation over a doubled step would, at three solves a step
  instead of one.
- ~~**A density snapshot mid-run.**~~ Built: `DriftDiffusion.Run` takes a list of
  instants and returns the density at each, and `einzel render section --at-us` draws
  one. Recording is bit-identical to not recording - the snapshots are clones taken
  between steps - and each reports the instant it was actually taken at as well as the
  one asked for, because a diffusive step lands where its stability limit puts it.

## The event-driven models see a gas that moves

GAS-1 asks for an imported neutral velocity field. The diffusive mode could see one;
the event-driven models **refused** it, and refusing was right at the time — a
collision was drawn from a time and a velocity with no place to evaluate the flow at,
so the alternative would have been a run that used the uniform drift and said nothing,
flying an ion through a declared jet as though the gas stood still.

The change is one argument: the ion's **position** is carried into the draw, so a
collision samples a Maxwellian about the bulk velocity *where the ion is*.

### The closed form it is checked against

In a gas moving at `u` with a field `E`, an ion's steady drift is `u + μE` — the flow
carries it, the field pushes it, and the two add, because the mobility is defined in
the frame the gas is at rest in. So the flow's contribution is the **difference**
between two runs, which cancels the collision model, the cross section and the
temperature:

| | along the flow | across it |
| --- | --- | --- |
| still gas | 9.728 m/s | 987.177 m/s |
| moving at 120 m/s | 129.728 | 987.177 |
| **difference** | **120.000** | **−0.000** |

A declared 120, recovered to the printed precision, with exactly nothing across it.

**And the control that makes it mean something.** A `UniformGasFlow` and a declared
`driftVelocity` are the same gas said two ways, so with the same seed they must give
the same *trajectory* rather than the same average — measured identical to **1e-9**.
If the flow path and the drift path disagreed about what the neutral velocity is, that
is where it would show.

### A flow that varies with position

The thing a uniform drift structurally cannot express. A gas standing still below a
plane and moving at 200 m/s above it: the ion drifts at 477.1 m/s before the step and
676.8 after, a difference of **199.75** against the declared 200. The residual is the
few collisions it takes to equilibrate with the new gas.

**A mistake worth recording.** The first version put the step at 3 mm, which the ion
crosses in six microseconds — so the "before" average was over three samples of an ion
still accelerating from rest and read 308 m/s against a steady drift of about 500. The
difference then came out at 361 against a declared 200, which looks like a physics
discrepancy and is a launch transient. Moving the step to 250 mm fixed it.

### Two things the sampler knew and nobody read

`BoundExceeded` and the new `SampledOutsideFlow` were computed and consumed by
nothing. That is the third time evidence about a computation's own quality has been
produced here and dropped at a seam — after `FieldAssembly.Build` discarding its
`SolveReport` and the sweep evaluator discarding its warnings. Both now reach the
result:

- **`collisions.rate-underestimated`** (validity violation) — a sampled relative speed
  exceeded the null-collision bound, so the rate was too low for at least one event
  and everything depending on it is biased. A biased rate looks exactly like a correct
  one.
- **`gas.flow-extrapolated`** (qualified) — a collision was drawn outside the imported
  field, where the flow is the edge value continued rather than anything measured.

- **`gas.pressure-extrapolated`** (qualified) — the same statement about the other
  imported quantity. Outside the box the edge density continues, and a pressure gradient
  is steepest at the ends of a pumped region, which is exactly where continuing the last
  plane is most likely to be wrong. Every collision rate, mean free path and mobility
  there is scaled by it.
  Right for a stream, wrong for the end of a jet, and the samples cannot say which.

### The trap that removing a refusal set

The trajectory path built its gas with `BackgroundGas.FromModel`, which does not
resolve a declared `velocityField` — only the diffusive path called
`GasFlowImport.Resolve`. So lifting the refusal without also resolving there would
have reintroduced **exactly** the failure the refusal existed to prevent: a model
declaring a jet, flown as though the gas stood still, with nothing to say so. Both
paths now resolve.

## The gas can be thin in one place and thick in another

The last quantity about a gas here that was a single number for a whole model. GAS-1's
velocity field landed and the ions moved with the jet; the **density** stayed uniform,
so an imported flow gave the neutrals a velocity everywhere and *the same number of them
everywhere*. That is not a differentially pumped instrument, which is what every device
this platform is aimed at above 1e-2 mbar actually is — a funnel behind an inlet
capillary spans decades of pressure between its entrance and its exit, and every
collision rate, mean free path, mobility and diffusion coefficient in it varies with
that.

`"pressureField": { "path": "...", "array": "...", "unit": "mbar" }` on the gas block,
read as VTK ImageData like the velocity field and for the same reasons: it is the format
this engine already writes, reading a *format* carries no license obligation where
linking a library would (RND-13), and ASCII only, refused by name rather than misread.

### The unit is required, and that is section 9's rule rather than a new one

The velocity field has no unit field because a CFD velocity is meters per second
essentially always. A pressure is not: vacuum work is quoted in mbar and torr at least
as often as in pascals, and **a file read as pascals when it holds mbar is a gas a
hundred times too thin**, which looks entirely plausible and never announces itself.

Section 9 makes `{"energy": 4000}` a validation error on purpose, because "unit
ambiguity is the commonest source of silent wrongness and an agent building from prose
is the actor most likely to introduce it". Nothing in that argument weakens when the
number becomes a hundred thousand numbers. The symbol is resolved through the same
`UnitRegistry` a scalar's is, and one of the wrong dimension is refused by name.

### Reported whether or not it matters (REG-2)

`gas.pressure-imported` lands on every diffusive run that reads a field, and states the
range, the factor between its ends, and the consequence a reader actually needs — how
much faster the ion drifts where the gas is thinnest, since mobility goes as the
reciprocal of density. A reader who sees the range knows the run was checked; one who
sees nothing cannot tell that from its not having been checked.

`gas.pressure-extrapolated` is the qualification: at least one collision was drawn
outside the imported box, where the edge density continues. A pressure gradient is
steepest at the ends of a pumped region, which is exactly where continuing the last
plane is most likely to be wrong.

### Mobility goes as the reciprocal of density, and nothing here did that

The part that is physics rather than plumbing. An ion drifts further between collisions
in a thinner gas, so **mu N is the constant** — which is why the literature tabulates
*reduced* mobility rather than mobility. `Mobility.At(field, localN, referenceN)` scales
by `referenceN/localN`, and the declared `pressure` becomes the reference the declared or
derived mobility belongs to rather than the value used.

There are **two separate density dependences and they are not the same one**: this
factor is how *much* gas, and the existing E/N expansion is how hard the ion is pushed
*between* collisions. A version scaling only the second would leave the drift speed flat
across a pressure gradient while reporting a changing field dependence — which reads as
the mobility having been handled.

### A graded density turns Langevin into a null-collision method

The hard-sphere model has always used null collisions, because its rate contains the
relative speed. The Langevin rate does not, so **in a uniform gas every scheduled event
is a real one and there is no rejection step at all**. A graded gas makes that rate
position-dependent instead, which is the same mechanism reached a second way: schedule
at the *highest* density anywhere, then accept with probability `n(x)/n_max`.

Both bounds are majorants over the whole field now, because an event is scheduled before
it is known where the ion will be when it lands. A bound taken at the declared density
would be exceeded wherever the field is denser than declared, and **an exceeded bound
biases the rate low**.

The thinning is short-circuited on `IsGraded`, and that is load-bearing rather than an
optimization: with a uniform density it would accept with probability exactly one and
*still consume a random draw*, moving every subsequent number in the stream. A seeded run
has to be bit-identical to what it was before a pressure field could be declared.

### What is checked

| | |
| --- | --- |
| Mobility at half and twice the reference density | **2.000000 / 0.500000** |
| The scaled form at the declared density | **bit-identical** to the unscaled one |
| A constant imported field vs the density its pressure means | 1 ulp |
| A field at 2x declared pressure vs *declaring* 2x the pressure, event-driven | **bit-identical trajectory**, both collision models |
| The same, diffusive, through the CLI | transit agrees to 1e-6 |
| Langevin thinning at three points on a 4x ramp | 0.25 / 0.625 / 1.00, to 0.01 |
| Halving the gas | transit halves, to 2% |
| A field in mbar vs the same field in Pa | 1e-9 |

The **bit-identical trajectory** is the sharpest of these. Two entirely separate routes
to one gas — `pressure: 2 mbar` with no field, against `pressure: 1 mbar` plus a constant
field holding 2 mbar — must produce the same flight from the same seed. Every scheduled
rate, every null-collision bound and every rejection has to read the field rather than
the declared scalar for that to hold; any one that did not would consume a different
random draw and diverge visibly. A tolerance there would hide exactly the defect being
looked for.

The diffusive equivalence catches the mistake with no other symptom: **a reference
density read the wrong way round**. Scaling by `n_local/n_ref` instead of
`n_ref/n_local` is self-consistent, runs cleanly, and is wrong by the square of the
ratio.

### The test that had no teeth, and how that showed

The first version of the equivalence test used Langevin only, and **a mutation that made
the local density read return the declared scalar did not fail it** — because the
Langevin branch short-circuits its thinning where the density is uniform, so a *flat*
imported field never reads a position at all. Correct behavior, and no test of the read.
Running the same test under both collision models fixed it.

The graded-gas test had the same weakness in a different form. It asserted that a ramp
collides more than the thin gas alone, which sounds discriminating and is not: with the
density read at the wrong place the count lands *close to* the thin gas and a bare
"more than" still passes. What discriminates is **reversing the ramp** — the same
densities over the same box, arranged the other way round, so any reading blind to
position gives the two an identical count. 11,334 against 19,731.

Both are the same lesson in different clothes: *a test passes a mutation when the code
path it exercises does not contain the mutated line.* Run the mutation, look at which
tests fail, and treat the ones that did not as untested rather than as corroboration.

### The cost gate had to be re-derived, and the first version was 50% out

GRD-8 gates on a number available without doing the work, and for the diffusive mode
that number is not modeled: the step is set by two stability limits computable from the
mesh, the mobility and the field, and `estimate` and `run` call the same function. A
graded gas moves the mobility, so it moves both limits.

The first version took the thinnest gas **anywhere in the imported field**. The run
takes its limit from per-node arrays over the **tracked grid**. Those are not the same
region — a CFD field is usually solved on a larger box than the ions are tracked
through — and on the case at hand the field ran down to 0.5 mbar while the grid only
reached 0.75. The estimate said **2,252 steps against an actual 1,502**.

| | predicted | actual |
| --- | --- | --- |
| uniform, 1 mbar | 1,126 | **1,126** |
| graded, 2.0 to 0.75 mbar across the grid | 1,502 | **1,502** |

Two things this cost. The drift sweep now reads the density where it reads the field
and at every node rather than every other one, because the fastest drift is a product
of two quantities that peak in different places once the mobility varies — a stride is
harmless on a smooth field and is not harmless on a product. And the E/N fit check and
the reported regime numbers had to pick opposite ends: **E/N is worst where the gas is
thinnest**, the **Knudsen number and collision counts are worst where it is thickest**,
and reading the declared pressure for either would report a regime the instrument is in
nowhere.

It was found by running `estimate` and `run` and comparing the two numbers, not by
reading the code. Nothing about the wrong version looks wrong.

### A refusal moved to where it cannot be forgotten

Resolving a declared field needs the model document's own directory, which a study or a
figure of merit does not have. The existing rule was right — refuse rather than run in a
gas the document does not describe — but it lived as **a guard at each of four call
sites, naming `velocityField`**. Adding a second importable quantity would have needed
all four edited, and three of them were already silent about it.

`BackgroundGas.FromModel` now refuses an unresolved field itself, and
`WithoutImportedFields` is the deliberate exception whose name says what it gives up.
Two call sites that *did* have the model path — `einzel compare` and the diffusive cost
estimate — now resolve rather than refuse, which they should always have done: an
estimate taken in a gas the model does not declare is an estimate of a different run, and
GRD-8 exists to be relied on before the work is done.

This is the same rule as `FieldAssembly.Build` throwing rather than discarding its
`SolveReport`: **make the shortest spelling the safe one.**

### In the corpus, and what that took

The embedded-resource glob for examples was `*.json` only, so neither imported gas field
could appear in one — and so neither was covered by the EX-2 release gate that runs on
every change. `ExampleModels.Assets`/`WriteAssets` now write an example's data files
beside its model, under their whole file name so two examples cannot collide over a
`pressure.vti`.

`drift-tube-pressure-gradient` is a 38 mm tube whose gas thickens from 1 mbar where the
packet starts to 2 mbar at the detector. Its expected number is an integral:

    v(x) = mu_ref n_ref E / n(x)
    T    = integral of dx / v(x) = integral of n(x) dx / (mu_ref n_ref E)

which is the uniform transit scaled by the **mean** density along the path. For a linear
ramp that is the average of the two ends, so 1.5 — predicted **316.667 us**, measured
**320.236, 1.13% out**, matching the 0.86% packet spread the uniform drift-tube example
already reports. Ignoring the gradient gives 211 us, a third away.

What it deliberately cannot see is the **arrangement**: a drift transit depends only on
the integral of n along the path, so *any* reflection of the profile gives the same
answer. That is a property of the physics rather than a weakness to design away, and it
is why the reversed-ramp unit test exists to pin the arrangement separately.

### The model now carries where it came from

`einzel test` could not test a model with an imported field at all. The seam between a
study and the transport is a `Func<CompiledModel, double?>` — there is nowhere in it to
put a path — so a figure of merit reached `BackgroundGas.FromModel` and was refused,
correctly and uselessly.

`CompiledModel.SourceDirectory` is the fix: the directory the document was read from,
set by every loader, so any consumer can resolve a referenced file the same way
`einzel run` does. **Null stays the safe value.** A model compiled from a string has no
directory and its consumer is refused rather than handed a uniform stationary gas, so a
loader that forgets degrades to the refusal — the direction a mistake here should fail
in. It is never serialized, so no absolute machine path reaches a manifest.

All four study drivers take the directory alongside the document now, so a **sweep,
scan, optimization or boundary search over a model with an imported field runs**. The
warning survives that seam too — the ledger reports `gas.pressure-imported` with its
per-evaluation count, which is what distinguishes "on a corner of the box" from "on
every draw".

### Still assumed: one temperature

What is imported is a pressure field read as a density field through `n = p/kT` at the
model's single declared temperature. A real differentially pumped instrument has a
temperature gradient too. That assumption was already made by there being one
`temperature` in the document — importing a pressure inherits it rather than adding it —
but it is worth stating, because it is now the *only* thing about the gas that cannot
vary from place to place.

A **non-positive sample is refused rather than clamped**, because mobility goes as 1/n:
a zero is an infinite drift and a stability limit of zero, so the run does not answer
wrongly, it never finishes. The refusal names the alternative — a collisionless region is
described by trajectory integration, not by diffusion.


## `radialSpread`, and why a driven diffusive run could not be asserted without it

A density had two figures of merit: `transitTime` and `transmission`. Neither can see what
an RF guide does, and an RF guide is the device the whole pressure effort exists for.

**The transit is contaminated.** A ring stack has an axial ponderomotive corrugation - the
effective well is deepest at each ring edge, where the field is largest - so an ion drifting
along the axis climbs in and out of a barrier at every ring. Measured on a 12.5 mm guide at
600 V/m: **426.0 us with the drive off, against 810.7 us with it on**, where the closed form
`L / (mu E)` is 425.9. The drive nearly doubles the transit. So "the RF confines radially
and does nothing axially" is simply false, and a transit-based claim would be measuring the
corrugation rather than the confinement.

**And the transmission has no closed form.** At a working point where the drive decides the
outcome - bore 1 mm, 600 V/m - it is 0.79 with the drive on and 0.08 with it off, a real
tenfold. But neither number is arithmetic, and the corpus requires an expectation that is
arithmetic, published, or an exact invariant.

**Worse, at a comfortable working point the drive does not matter at all.** At 5 kV/m
through a 2 mm bore the diffusion length over the 52 us transit is `sqrt(2 D t)` = 0.34 mm,
so nothing reaches the wall either way: transmission 0.9977 with the drive on and 0.9740
with it off. **A corpus example built there would pass with the ponderomotive path doing
nothing at all** - the exact shape of test this project keeps finding and refusing.

So the gap was a figure, not a model. `radialSpread` is the population-weighted standard
deviation of the density across the direction of travel, about the packet's own centroid -
radial in an axisymmetric solve, transverse in a cross-section. `DensityField.Spread()`
already computed it; what did not exist was a way for a project test or a study to ask.
That is the same gap `transitTime` and `meanKineticEnergy` were added to close.

**Both regimes have a closed form, which is what makes it worth having.** Unconfined, the
width follows `sqrt(seed^2 + 2 D t)` with `D = mu kT / q` from the Einstein relation:

| | measured | closed form | |
| --- | --- | --- | --- |
| 50 us | 0.69474313 mm | 0.6947 | 6.2e-5 |
| 200 us | 1.0865935 mm | 1.0866 | 5.9e-6 |
| 800 us | 1.9934884 mm | 1.9932 | 1.5e-4 |

**And the width does not care about the drift**, which is the stronger half: 1.0865935 mm
with no field, 1.0865873 at 2 kV/m, and the same at 5 kV/m - identical to the seventh digit
while the packet is carried a hundred millimeters downstream. Diffusion is isotropic and a
uniform drift does not broaden a packet; a scheme that let it would fail here while passing
every arrival-time check there is.

`drift-tube-spread` ships as the corpus example, retaining its entire population over the
window so the width is of the whole packet rather than of whatever survived.

**And the driven half ships too**, once the format gap it was blocked on was closed. The
equilibrium width in a harmonic effective well is `sqrt(kT / (m omega_sec^2))` - a closed
form - but the well of a *solved* rod geometry is not the ideal one, so writing the ideal
formula against it would assert a few percent of modeling difference as though it were
arithmetic. What was missing was an **analytic** driven field: the format offered
`fieldFree`, `uniform`, `halfSpaceUniform`, `solved2d` and `solved3d`, and every driven
field was solved. `idealQuadrupoleRf` closes that - the class had existed in
`Einzel.Fields` since the Mathieu work and had simply never been reachable from a document.

**The well is collisional, and that is what makes the check sharp.** From
`m(v' + nu v) = q E0 cos(Omega t)` the depth is `q E0^2 / (4 m (Omega^2 + nu^2))` rather
than Dehmelt's `q E0^2 / (4 m Omega^2)`, with `nu = q / (m mu)` from the declared mobility.
At 1 mbar and 1 MHz that is `nu/Omega = 0.34` and a suppression of **0.896**, so the
collisionless formula is ten percent away - and the measurement lands on the collisional
one to **1.2e-6**:

| drive | measured | closed form | |
| --- | --- | --- | --- |
| 200 V | 0.13745984 mm | `sqrt(kT / m omega_sec^2)` = 0.13746 | **1.2e-6** |
| 400 V | 0.06872992 mm | 0.06873 | 1.2e-6 |
| 800 V | 0.0333038 mm | 0.034365 | 3.1e-2 |

The 800 V case is off because its 0.034 mm width is **narrower than the 0.0625 mm cell** -
under-resolved, and degrading in the place that says so.

`E0(r) = 2 V r / r0^2`, not `V r / r0^2`: the potential is `V(x^2 - y^2)/r0^2` and its
gradient carries the factor of two. Getting it wrong makes every number here exactly four
times too small, which this codebase has been caught by once already.

**Shipped as a pair on one grid**, `rf-quadrupole-confined` and
`rf-quadrupole-unconfined`, differing in one number: the drive amplitude, 200 V against 0.
The width goes 0.137 mm to 1.303 mm, nine-fold, and each half matches a *different* closed
form. Neither is worth much alone - a width that happens to match one formula says nothing
about whether the drive is doing anything.

**The grid had to hold both**, which is the one awkward thing about the pair: an eleven-fold
range of width needs a mesh fine enough for the confined packet and wide enough for the
unconfined one's tails. A first attempt sized for the confined case alone clipped the
unconfined packet and reported it 9% narrow. And a first fix over-corrected - 512 intervals
where 256 was already enough - which cost four minutes against seventeen seconds for the
same two answers to the same precision.

## A pushed packet flies through the gas too

The event-driven collision models were built for independent trajectories, and the packet
integrator that computes space charge had no way to use them, so a model declaring both a
gas and `spaceCharge` was refused rather than run in a gas that took no part. The packet
integrator now takes one sampler per macroparticle and lands its shared step on the earliest
collision anywhere in the packet. The physics of each collision is unchanged - hard sphere
or Langevin, the same Maxwellian draw about the local gas velocity, the same graded density
- and the samplers are seeded exactly as the independent path seeds them. What is new is
that cooling and the mutual push act on the same packet in the same run, which is what a
space-charge-limited cloud needs to form. The caveat that travels with every such run is
that a macroparticle scatters as one ion while carrying many; see `docs/numerics.md`.

## The density's own charge, and several populations at once

A diffusive model may declare `"spaceCharge": "meanField"`. The charge density is `q·n` on
the grid the density is already tracked on, one Poisson solve gives the potential it raises,
and that potential is added per node to the applied one — so the drift, the
Scharfetter–Gummel exponent and the stability limit all come from **one** field rather than
from two that agree by construction. Conductors screen it exactly, because the self-potential
is held at zero on their cells; reflecting edges are Neumann and open ones grounded.

Re-solved only when the density has moved, against a declared tolerance, and the solve count
and peak potential are reported on every such run — REG-2's rule applied to a new quantity.
A reader who sees a peak of a millivolt against a thermal `kT/q` of 26 mV knows the packet's
own charge was asked about and did not matter; one who sees nothing cannot tell that from its
never having been modeled. Both numbers are **absent rather than zero** where none was asked
for, and a sequenced run reports them per phase, because a hold and the pulse after it carry
the same ions at very different densities.

A method that cannot act is refused rather than ignored, both ways round: `direct` and `pic`
push trajectories on one another and a density has none; `meanField` solves the charge of a
continuum and a set of trajectories is not one. The test is against the modes the run
actually reaches rather than the declared one, since a sequenced model may legitimately use
both.

### A mixture is one problem, not several runs

`MixtureDiffusion.Run` steps N populations together. Every coefficient a species needs is its
own — its mobility sets its drift, its charge and the gas temperature set its diffusion
through the Einstein relation, its charge sets its thermal voltage, and in a driven structure
its mass and momentum-transfer rate set the well it feels. **If the field were its own too,
N species would be N independent runs and could be done one after another.** They are coupled
by exactly one quantity, the potential their total charge raises, and that is why this exists.

| Check | Result |
| --- | --- |
| one species through the mixture path against `DriftDiffusion.Run` | **0 of 8385 nodes differ**, same steps, population equal to 17 digits |
| two mobilities parking, against `v_gas / (K·slope)` | 3.19 mm against 3.19, 6.38 against 6.38 |
| the position ratio, against the mobility ratio | **2.000 against 2.000** |
| a second population present, mean field **off** | **0 of 4257 nodes** of the first differ |
| the same, mean field **on** | first displaced **−91.6 µm**, away from its neighbor |
| equal and opposite polarities | **exactly 0 V and 0 C**, against 0.652 V for one alone |
| the shared step | 1.509 ns, set by the quicker species, **10.0×** shorter than the sluggish one needed |

Three of those are controls and they carry the weight. Bit-equality against the
single-species path is what stops the two drifting apart later; the numerics are literally
the same functions, and only the loop around them is new. A second species being *unfelt*
with the mean field off is what says the field is the **only** coupling — a run that merely
differs proves something changed, and one that does not proves only that nothing was wired
up. And exact cancellation of opposite polarities says the source is a signed sum: two
bit-identical densities carrying `q` and `−q` contribute exact negatives, so a version that
solved each species separately and added the potentials would land *near* zero with solver
round-off rather than *on* it.

### The step is shared, and it has to be

A mutual field between densities evaluated at different times is not a field between
anything: if a light species ran ahead on its own longer step, the potential the heavy one
drifted in would be the potential of a distribution that no longer existed. This is the same
argument `PacketIntegrator` makes for a space-charged packet of trajectories, met again in
the continuum. So a mixture costs what its most demanding member costs, and both the step and
the species that set it are reported rather than left to be inferred.

What goes wrong without it is **not** what the textbook says. An overlong explicit
Scharfetter–Gummel step here does not produce a negative density — it produces 1.04% more
ions than were launched. See `lessons.md`.

### A driven mixture needs one well per species

`PonderomotiveField` is built from charge, mass and momentum-transfer rate, so one RF
structure presents a **different** effective potential to every species in it — measured at
30.55 V for m/z 200 against 3.055 V for m/z 2000 at the same point, a factor of 10.0, which
is the 1/m dependence exactly. That is the mechanism by which a driven guide is
mass-selective at all. A mixture handed one wrapper would give every species the well built
for whichever ion it came from, silently, so that case is refused by name.

### Not built

Nothing chooses the refresh tolerance, and a driven mixture with a mean field recomputes the
cycle-averaged well over the whole grid at every re-sample: the well cache exists only on the
ramped path, so a re-sample driven by the density's own charge rebuilds it from scratch. That
is the dominant cost of a driven mean-field run and the obvious next optimization.


## What a driven diffusive step costs, decomposed

**Coefficient rebuilds reuse their storage.** Each run/species owns six coefficient
arrays and one face operator. A rebuild overwrites them, retaining the original
floating-point operation order; skipped faces are cleared so old boundary flags and
coefficients cannot survive. `CoefficientReuseTests` compares reused and fresh
operators bit for bit on Cartesian and cylindrical grids, including a change from
open to reflecting faces.

A warmed Release probe at 513 x 65 nodes measured **7,473,016 bytes per fresh rebuild
against 3,432 with reuse** (including the probe's reflection/timing overhead). Across
142,000 rebuilds this is about 1.06 TB against 0.49 GB of cumulative allocation, not
simultaneously resident memory. Minimum rebuild times were 19.81 and 19.07 ms: this
removes allocation pressure, not the cost of evaluating the field, and is not an
end-to-end speedup claim.

The TIMS front-end sequence had never run to completion, and the recorded diagnosis named the
well assembly. That diagnosis was right about a real inefficiency and wrong about which term
dominates. Measured on a probe that is the shipped model with every phase duration scaled to a
thousandth - the step size is set by the field and the mesh rather than by the window, so step
*count* scales with duration and the solve is a one-off, which makes the probe a rate
measurement rather than a shortened experiment:

| | 0.1 % probe | implied full 18.3 ms run |
| --- | --- | --- |
| as found | 199 s | **55 hours** |
| cycle mean in closed form | 26 s | 7.2 h |
| coefficient sweep across cores | **15 s** | **4.1 h** |

Cross-checked at 1 %: 1,842 s measured against 1,990 predicted by scaling the 0.1 % probe, and
1,420 ramp assemblies against 142 - exactly ten times, which is what says the extrapolation is
sound rather than lucky. The answer moved by **1.2e-15** across the whole of it, all of that
from the closed form replacing a sixteen-sample sum; the threading contributed nothing, being
bit-identical.

### The cycle mean needs no samples where the weights are known

`DirectPotentialAt` evaluated the composite potential at sixteen instants **per density node,
every step** - on this geometry about half a million field evaluations per step, each a
superposition of bicubic interpolations across the funnel's channels.

It does not have to be sampled at all. A solved field's potential is `sum_k w_k(t) phi_k(x)` -
linear in the weights, which is what basis superposition means - so its mean over a window is
`sum_k mean(w_k) phi_k(x)`: **one evaluation per channel and no time sampling**, with
`RfWaveform.Mean` giving each weight's cycle mean in closed form (zero for a sinusoid,
`2*duty - 1` for a rectangular wave). `ITimeVaryingField.CycleMeanPotentialAt` asks for it and
falls back to the old sampling loop where it cannot be had, so the answer is unchanged either
way.

**The condition is that every drive completes a whole number of cycles in the window.** The
window is one period of the shortest period present, so that holds when every generator shares
a frequency and fails when one is slower - and where it fails, the sampled average is itself
only an approximation of the slower generator's mean. The front end has one generator at
850 kHz, so `f T = 1` exactly and the shortcut is exact.

**The recorded claim it corrects** is that "the direct term IS the cycle mean of the potential
and needs its sixteen samples whatever the ramp moves". True of the composite, false of the
parts, and the same shape as the earlier mistake in this file's story: a statement about a sum
where the terms are separable.

**And an allocation had to come out of it.** The first version held the channel means in a
`new double[_channels.Length]` so it could bail out before evaluating any channel potential -
called seven times per node per step, which is billions of allocations over a run, against
CMP-1's "the inner loop allocates nothing". Bailing out mid-accumulation costs at most a few
wasted channel evaluations on a path that re-evaluates everything anyway. Bit-identical.

### The coefficient sweep threads and the Gauss-Seidel sweep does not

Both loops are over the same nodes, both write only their own slots, and both are bit-identical
however the rows are divided. The coefficient sweep goes **5x**; the red-black sweep goes
**1.09x** and was rejected. The reason is in the arithmetic rather than in the machinery, and
`docs/lessons.md` carries it: bicubic superpositions are compute-bound and cache-resident,
while a Gauss-Seidel cell is a few flops against several array touches plus an integer division
and modulo per face.

Verified by forcing it: with the node threshold set to **1** every diffusive test in the suite
takes the parallel path, so the Boltzmann equilibrium still holds to 8.9e-16, the ion ledger to
100.0000 % and the corpus drift tube to `L/(mu E)`.

### What still dominates, and it is the step count

The ramped phase takes about **56 ns** a step where the diffusion limit alone would allow
1.26e-4 s - a factor of **2,236**, which is the drift limit binding. The implicit scheme's gain
is measured against the *diffusion* limit and buys nothing when drift is what binds, so 18.3 ms
is roughly 142,000 steps whatever the per-step cost is.

**`einzel estimate` was four orders low on this class of model** - 8 s against 197,000 - and
its own basis line said why in words: "the drift limit is NOT included, because it needs a field
this has not solved, so the real step can only be smaller and this is a lower bound." The caveat
was honest and the *number* is what a machine consumer reads.

**Fixed by solving, and the reason it is not a bad trade is structural.** The gate used to
evaluate the drift limit only where every element was analytic, on the argument that "solving
the field to estimate the cost of the run defeats the purpose of estimating". That is sound in
general and wrong for this mode: **a diffusive run cannot be cheaper than its own solve**, since
it must solve the same field and then step through it thousands of times. So solving here costs
at most the run's unavoidable floor - 1.81 s against 197,000 - and the estimate now reports what
it spent. It is also bounded: the diffusive mode is two-dimensional, so this is never a volume
solve.

| | before | after |
| --- | --- | --- |
| stability step | 1.96e-6 s, set by diffusion | **9.15e-10 s, set by drift** |
| stepped at gain 64 | 1.26e-4 s | 5.85e-8 s |
| steps | 146 | **312,575** |
| predicted wall | 8 s | **3.6 h** against a measured 4.1 |

The step it finds, **58.5 ns**, matches the 56 ns counted independently from the probe's assembly
count - which is the check that says the two are measuring one thing.

**And it was sampling the wrong field.** `field.ElectricFieldAt(point)` is the TIME-FREE arm, so
for a driven geometry it read the RF at an arbitrary instant rather than the cycle average the
run drifts through - the ninth appearance of that defect here and the first inside the cost
gate. It goes through `DiffusionRun.Effective` now, the same wrapper the run installs, so
GRD-8's claim that estimate and run call the same function holds rather than being aspirational.

**Sampled at every phase boundary**, not only at zero. The potential is linear in the channel
weights and a ramp is linear in time, so a phase's extremes are at its ends. Zero alone happens
to be right for this device, which ramps *down* so its first instant is its strongest field, and
would be an **under**-estimate for one that ramps up - the unsafe direction for a gate, and
right by luck is not right.

## A beam that keeps arriving

A density run held only the ions it began with, which is a packet. A trap filling from a
source, and the storage half of a tandem mobility tunnel taking ions while the other half is
scanned, are fed the whole time. `source.cloud.rate` (schema 0.17) is that: ions per second,
each with the source's position and the cloud's spreads, added to the density after every
step.

**It is an operator split and it is exact in what it adds.** Each step moves the ions already
there and then adds the rate times the step times the shape of one ion, so the count injected
is the rate times the time to rounding whatever the step is, and the run's ledger closes on
the packet plus `injected`. First order in the step, like the scheme. With no rate the run is
what it was, node for node; a packet and a beam stepped together are the packet alone plus the
beam alone, to 0 in the last digit, since everything is linear in the density.

| check | expected | measured |
| --- | --- | --- |
| a closed box fed for 200 us at 3e9 a second | 600,000 ions | 600,000.0000000005 |
| a tube fed at one end, collecting at the other, held after eight transits | rate x L/(mu E) | 1.0045 of it |
| the same, delivered to the collector | the rate | 1.000 |
| its ledger: held + collected + lost against injected | equal | to 3e-14 |
| the corpus drift tube through `einzel run`, held | 211.1 us of beam (closed form) | 212.9 us, 0.86 percent over, as its own packet's transit is |

**What it does not do.** The beam has one shape and one rate for the whole run - it is on in
every diffusive phase, and a gate that shuts turns it away by its field, not by switching the
source. It is refused for a run with a trajectory phase and for a mixture. And **no transit
time is reported with it on**: an arrival is timed from the start of the run, and an ion that
set out at 900 us and arrived at 1100 is not a 1100 us transit.
