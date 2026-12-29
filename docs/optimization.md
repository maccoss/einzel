# Sweeps and optimization

`Einzel.Sweeps` holds four things that all take the same shape: a model, a set
of named parameters to vary, and a function from a validated model to a number.
Nothing in it knows what a mirror or a quadrupole is.

- **Tolerance Monte Carlo** (`ToleranceStudy`) — stochastic draws for the
  distribution of achieved performance, and one-at-a-time attribution for which
  tolerance binds first.
- **Parameter scan** (`ParameterScan`) — one parameter across a declared range on a
  grid, one row per point. What a curve is made of.
- **Boundary search** (`BoundarySearch`) — bisection onto the value where a figure
  crosses a threshold, to ACC-6's one part in five hundred. What a Class B
  stability edge is made of.
- **Sensitivity fields** — FLD-1's derivative of the potential with respect to each
  channel. A sweep can use them for where each solve starts (`SolveStarts`, below), and
  never for an answer. `SensitivityFields` differences and checks them by themselves; no
  verb uses it.
- **Optimization** (`Optimizer`) — Nelder–Mead and CMA-ES over the declared
  parameter surface.

This page is about the last, with the scan below it.

## From the command line

All four drivers are reachable as `einzel sweep`, `einzel scan`,
`einzel boundary` and `einzel optimize`, over a study file that names a figure of
merit rather than carrying a function. See [CLI](cli.md#studies).

## What an optimizer is given

A **design variable** names a declared parameter and the interval to search it
over. The interval is not optional and it usually comes from the model, which is
what schema 0.2's `minimum` and `maximum` are for:

```csharp
var result = Optimizer.Run(
    document,
    [new DesignVariable("rodRatio")],           // bounds from the template
    model => Math.Abs(TwelvePoleFraction(model)),
    ObjectiveSense.Minimize,
    OptimizationAlgorithm.NelderMead);
```

Both algorithms are derivative-free box methods: Nelder–Mead needs an initial
scale, CMA-ES needs an initial step size, and both need somewhere to stop. A
search with no box would have to invent one from the nominal value, which is a
guess about a physical dimension that would not appear anywhere in the answer.
So an unbounded parameter is refused, with the AGT-3 error saying to add a bound
to the model or supply one on the variable.

A **derived** parameter is refused too. Varying a consequence varies nothing:
whatever it is derived from overwrites it on the next evaluation.

The **sense** is stated rather than left to the caller to negate. A sign error in
an objective does not throw — it returns the worst design in the box and looks
like a result.

## The normalized box

Every variable is mapped affinely onto the unit interval, so a search takes steps
of comparable size in a length, a voltage, and a dimensionless ratio without
anyone tuning per-variable scales.

A candidate outside the box is **repaired** to its face and charged a penalty
proportional to the square of how far it was moved. That keeps the objective
defined everywhere rather than putting a hard wall for a simplex to slide along,
and it is the standard boundary handling for CMA-ES.

A **failed** evaluation — a geometry that does not work, an objective that returns
null, a solve that throws — becomes a large finite number, not an infinity. A
simplex whose reflection lands on infinity learns nothing about which way to go
and can spend its whole budget contracting against a wall of equal values; a
large finite number leaves the penalty term visible underneath, so the search is
still pushed back toward where the model works. Failures are counted and warned
about, never fatal.

## What comes back

GRD-1 applies: every number is a `Measured`. The optimum is one envelope per
variable, and the interval on each is the spread of the final simplex or
population in that direction — how far apart the candidates the search was still
considering were.

That is a **convergence measure, not a confidence interval**, and the distinction
is worth keeping: it says how sharply the optimum is defined, which is often the
more useful fact. A first-order focus is a broad optimum in separation, and an
envelope that says so is telling the designer something real about the tolerance
they can afford.

Evidence is `Evidence.Search(Evaluations, Converged, SpreadSi)` — added for this,
because "an optimizer spent 45 evaluations and met its tolerance" is a different
kind of support from an ensemble or a grid refinement.

### Three warnings, all non-suppressible

| Code | When | Why it matters |
| --- | --- | --- |
| `optimizer.optimum-at-bound` | A variable ends on a face of its box | What is reported is where the search was stopped by the box, not a stationary point. The number looks identical either way |
| `optimizer.budget-exhausted` | The evaluation budget ran out first | It is a best-so-far, not an optimum |
| `optimizer.failed-evaluations` | Some designs produced no figure of merit | Advisory below a quarter of evaluations, qualified above |

The first is the most useful thing an optimizer can say and the easiest thing to
miss.

### A tight interval is not always the better answer

The natural reading of the spread is backwards as often as it is right, and the
first agent to use it in earnest read it backwards.

Two searches over the same reflectron: `resolvingPower` came back at
4028.58 ± 0.003 V, and `arrivalSpread` at a broad optimum ± 100 V. The instinct
is that ±0.003 V is the better-determined answer. It is the opposite. A simplex
contracts until its vertices stop disagreeing, and it will contract hardest where
the objective is *steepest* — so a spread of three millivolts on an 800 V box
means the search was crawling up a ramp into a discontinuity, and ±100 V means
the minimum is genuinely broad and flat.

Which is the one you can build. The tight optimum there sat on the apex of a
sawtooth: the resolving power climbed about 4.5 per volt below it and fell about
200 per volt above it, and under a ±10 V supply it *lost* to the nominal design
on average, 8521 ± 1190 against 8870 ± 55.

So the spread answers "how sharply is this optimum defined", and sharply defined
is a warning as often as it is a result. Read it beside
`optimizer.optimum-at-bound`, which is the other way a number can look like an
optimum without being one.

### The first evaluation is the model, not the box center

Both searches start from the parameter values the model declares, clamped into
the box — not from the middle of the box. This matters if you are driving the
optimizer as a point probe by moving the box around: the box moves and the first
evaluation does not, so eleven probes come back with eleven different labels and
the same number. The tell is that evaluation 1 disagrees with the box center.

There is no verb yet for "evaluate this figure of merit at this stated point",
and there should be; until then, probe by copying the model and changing the
declared value.

### Looking over the range first, and aiming for a value

Both searches are local. From the model's own value they go down the slope they start on, so a figure with two
bumps gives the nearer: on two peaks at 1.3 and 7.4, the second twice as high, a search from 1.0 stops at 1.3.
`"look": 15` in a study tries fifteen places spread over the range before anything else, several at once, and
searches from the best of them, one place's spacing at a time. A search described on the command line or in the
window always looks; a study that does not say so searches as it always has.

```powershell
einzel optimize models/lens.json --parameter centerPotential --from 300 --to 800 --figure axisCrossing --target 100
```

- **`target`** is a value to come near to, in the figure's unit, in place of a sense: the voltage that
  focuses at 100 mm, the length that takes 20 us. Where it lies between two neighboring places looked at, the
  search closes in between those two, in a handful of tries: going downhill on the distance stops where two places are equally
  far off on either side. `optimizer.target-not-reached` says when nothing tried gives it.
- **A flat top gives its middle.** Over a range of voltages that all transmit everything, the first of several equal
  places is the edge of the range that works. Where neighboring places are equally good the middle of the
  longest run of them is given, its interval is the run, and `optimizer.flat` says so. A stretch worse than what
  the model does where it stands is no answer, and where every place is alike there is none (`optimizer.no-difference`).
- **Every place tried is in the result** (`tried`), and `einzel render plot` draws them as a curve with the best marked.

**Several settings at once** need no study file either: `--also gap=4:8` varies the gap over that range together with the
first, and may be given again. The best value of one setting often depends on another. Each adds 60 to the most
tries there are (on a mirror and a lens, two settings settled in about 80 and three in about 115). Two settings
make no one curve, so the plot is what each try gave and the best so far, which goes level once more tries are worth nothing.

### The ion, the gas and the flight can be varied too

Wherever a study takes a parameter, in a file or on the command line, it takes the name of a setting the model gives outside its
parameters, as `einzel outline` lists it:

```powershell
einzel scan models/lens.json --parameter ion/massToCharge --from 200 --to 1200 --figure axisCrossing
einzel sweep models/lens.json --tolerance source/position/y=0.1 --tolerance centerPotential=5 --figure axisCrossing
```

- **Which can be varied**: a value with a unit, and a place along one axis. A count (ions flown, charges on an ion), a pure number and a
  choice of words cannot, and neither can a value worked out by a formula, which is refused with the parameters to vary in its place.
- **One the model leaves out** is varied from what a run takes for it, where the block it belongs in is there: a beam's width where there is a
  cloud. Where there is no cloud there is nothing for it to be the width of.
- **The length of a phase and what it sets** are among them: `sequence/0/duration`, `sequence/1/set/platePotential`, and `sequence/1/ramp/...` for where a ramp ends. A
  parameter that every phase gives a value of its own is refused, with those in its place: nothing ever uses the value outside them, and the scan would be a flat line.
- **The model's file is not touched.** Each such setting is made a parameter of the model as the study reads it, so bounds, units and results are
  a parameter's. `SettingStudiesTests` varies every one of every shipped device and compares the instrument with the same edit made to the file.
- A plot calls it by its label, `m/z`, and a result by its name, `ion/massToCharge`.

### Tolerances, from one line

```powershell
einzel sweep models/lens.json --tolerance centerPotential=5 --tolerance boreRadius=0.05 --figure axisCrossing
```

A tolerance is the most a parameter is off by, either way, in its own unit, and one that is not named is held exactly. The
study written draws 200 instruments and flies each parameter alone at both ends of its tolerance, so the answer is both how
the figure spreads and which tolerance is worth tightening. Every draw is in the result (`drawn`, what each parameter was and
what came of it), and `einzel render plot` counts them into a histogram, with the instrument built exactly marked. Where the
spread is under 2 percent of the figure it is drawn as the change from that instrument.

### Starting each solve from the others

```powershell
einzel sweep models/trap.json --tolerance inscribedRadius=0.05 --figure transmission --start-from-solved
```

A sweep solves hundreds of fields that are nearly one another. With `--start-from-solved` (in a study file,
`"startFromSolved": true`; in the window, **Solve each field starting from the others**) a solve begins with the declared
model's potential, moved by how far each parameter is off times how the potential was seen to answer to it, and not with nothing. The answers come from the one-at-a-time
flights at both ends of each tolerance, which the sweep makes anyway and now makes first.

**It is a start and not an answer.** Every solve is carried to the residual one from nothing would have to reach, so a poor start costs
cycles and not accuracy. The sum by itself would not do: beside a surface that has moved it is wrong by 2e-5 to 0.2 of what is applied, for
tolerances of 10 to 100 microns on seven shipped instruments, where `FLD-2` allows 1e-6. One solver cycle after it leaves up to 8e-3 and two up to 2e-3.

Sweeps of 24 draws, 32 processors:

| | from nothing | started from solved |
|---|---:|---:|
| `linear-ion-trap-3d`, `inscribedRadius` | 39.1 s | 24.5 s |
| `astral-3d`, `e1In` | 35.0 s | 24.4 s |
| `astral-3d`, five parameters | 39.3 s | 28.2 s |
| `ion-processor-3d`, `inscribedRadius` | 45.1 s | 37.7 s |
| `segmented-quadrupole`, `mainDc` | 10.1 s | 7.2 s |
| `c-trap`, `rodHalfWidth` | 7.9 s | 6.1 s |
| `ion-funnel`, `exitRadius` | 2.7 s | 3.1 s |
| `linear-ion-trap`, `inscribedRadius` | 2.3 s | 2.7 s |

- **It is asked for and not the usual**, because the last digits move: no figure above by more than 4 parts in 10^8, but a draw is no longer the
  bits a run of that instrument gives. The result carries `field.started-from-solved`.
- **A tolerance can be too tight to read, either way.** A figure has a floor of a few parts in 10^9 (`einzel-lens`) to 10^8 (`astral-3d`), and a swing near
  it is mostly that. `einzel-lens` at 0.1 ppm of its voltage, where flight time moves 1.1e-8 each way, reads up to 13% off from nothing and 10% started from solved; at
  1 ppm, 1% either way. The two ends of a swing that small not being equal and opposite is the sign.
- **It gains nothing where solving is not what takes the time**, as in the last two rows, or where a parameter moves the mesh (one that sets the size of the solved region). That solve starts from nothing, as it did.
- **A voltage is learned exactly**, the potential being proportional to it, so its draws take one cycle or none.
- How many draws run at once changes no bit: where each starts is settled before the first.
- It holds one more potential for each parameter and an array for each draw in flight. `einzel estimate` counts them.

## Choosing an algorithm

**Nelder–Mead** for a handful of variables. Cheap per iteration, no derivatives,
copes with an objective that is only piecewise smooth — minimizing the *magnitude*
of an aberration coefficient puts a kink at the optimum, and a simplex does not
care. Its weakness is well known: on a curved valley the simplex flattens along
the ridge and converges to a point that is not a minimum. Restarting from the
best vertex with a fresh full-size simplex is the standard remedy and is on by
default, because the failure is silent otherwise.

**CMA-ES** for more variables or a rougher objective. It learns the local
covariance, so it follows a curved valley a simplex crawls along, and it is far
less troubled by numerical noise — and every objective here is noisy, since each
evaluation ends in a field solve at a finite tolerance. Hansen's default
parameters, unmodified: they are not tuning knobs, and the whole claim of the
method is that they work across problems untouched.

Measured on the standard functions, from the same starting points:

| Problem | Nelder–Mead | CMA-ES |
| --- | --- | --- |
| Rosenbrock, 2 variables | 405 evaluations, f = 3.1e-11 | 715 evaluations, f = 3.0e-13 |
| Sphere, 6 variables, offset optimum | 1108 evaluations, worst coordinate 3.3e-7 | 1396 evaluations, worst coordinate 3.1e-7 |

Neither dominates at this size, which is the expected result and the reason both
are here.

## Setting the tolerances

The parameter tolerance is a fraction of the box. The objective tolerance is
relative to the objective's own magnitude, **with an absolute floor at the same
number** — because an objective being driven to zero, which is what canceling an
aberration coefficient is, can never meet a purely relative criterion.

That floor is the one setting worth thinking about, and the rule is to put it at
the objective's own noise level and not below. Each evaluation ends in a
multigrid solve at a finite tolerance; what comes out has grit on it. A tolerance
under that asks the search to resolve noise, and it will spend its whole budget
doing so and then report, correctly, that it never converged.

There is also a floor no setting can move. Near a smooth optimum the objective is
quadratic, so a parameter offset δ costs only δ² in objective: at an objective
tolerance of 1e-8 the parameter is indistinguishable within about 1e-4 either
way, and no amount of searching recovers a digit the objective does not carry.

**Convergence is two tests and both must hold.** The simplex must be smaller than
`parameterTolerance` *and* its objective values must agree to
`objectiveTolerance`. In practice the second binds almost always, which makes the
first look broken: tighten `parameterTolerance` from 1e-3 to 1e-4 and nothing
changes at all, because it was already met four orders over. The warning used to
say "without meeting its tolerance", which is exactly the wrong number of
tolerances to name; it now reports the observed spread, which test it met, and
which one is still open.

## The worked example: the quadrupole rod ratio

A quadrupole made from round rods is not a hyperbolic field. With the four-fold
symmetry and the x–y antisymmetry the rods impose, the potential expands in
multipoles of order 2, 6, 10, 14 — the wanted quadrupole, then the 12-pole, then
the 20-pole. The classical design question is what rod radius makes the 12-pole
vanish, and the published answer is **r/r₀ = 1.1468** (Denison 1971), with 1.1487
also in circulation from a different criterion.

Minimizing |A₆/A₂| sampled on a circle at 0.6 r₀, from the template's nominal:

```
eval   1: rodRatio  1.14680 -> 4.545E-005
eval  13: rodRatio  1.14055 -> 8.010E-006
eval  24: rodRatio  1.14133 -> 1.308E-006
eval  37: rodRatio  1.14148 -> 5.154E-008
```

45 evaluations, converged, **rodRatio = 1.14148 ± 3.05e-6**, with the 12-pole
canceled by a factor of 880 from its value at the nominal ratio.

Two things make this worth having as a test rather than a demonstration.

It is a **literature number**, not a self-consistency check — and with the
cross-code tier unavailable, published results carry weight that internal
agreement cannot.

And it is **only measurable because the rod surfaces are cut cells**. A rasterized
circle is a staircase, and a staircase radiates harmonics of its own into exactly
the multipoles being measured. The quantity here is four parts in ten thousand of
the main term at nominal, and a few parts in a hundred million at the optimum.

Two further tests say what kind of number this is.

The answer is a **property of the field**, not of the circle it was measured on:
the optimum moves by 0.0016 across sampling radii from 0.45 to 0.75 r₀, where a
measurement artifact would move with the radius.

And the 0.46% gap from the published value is **discretization, not a modeling
error**. Refining the mesh moves the answer toward 1.1468 and slows down doing it:

| Cells per r₀ | Optimum | Change |
| --- | --- | --- |
| 16 | 1.14148 | |
| 32 | 1.14426 | +0.00278 |
| 64 | 1.14487 | +0.00061 |

A ratio of 4.6 between successive changes is second order within the noise, and
Richardson extrapolation puts the grid-converged optimum at about **1.1451**. The
grounded housing accounts for roughly the remaining 0.002: widening the clearance
from 1.6 to 3.0 rod radii moves the 16-cell answer from 1.14148 to 1.14326, and
the classical result assumes no housing at all.

That is worth spelling out because the first guess was wrong. The housing looked
like the obvious culprit and it is the smaller of the two; only refining the mesh
showed which. The 64-cell case is a 513 by 513 solve per evaluation and takes
minutes, so the suite ships the 16 and 32 comparison and this page records the
third point.

---

# Scans

## What a scan is for, and why it is not a sweep with one channel

A sweep asks what a *distribution* of manufacturing error does to a design, and
reports a spread. An optimizer asks where the figure is best, and reports where it
stopped. Neither answers what section 12's whole Class B asks — stability and
cut-off boundaries, mass filter peak shape against a scan line, low-mass cut-off
for funnels and RF guides — because every one of those is a question about a
**curve**, and averaging a curve into an interval answers a different question.

This is the operation every curve in this engine had so far been produced by a
hand-written loop in a test file: the low-mass cut-off scans, the extraction-slot
scan at 0.5 to 3.0 mm, the drift-length scan at 20.7 ns/mm. None of them wrote a
manifest, none could be re-run from the project, and none was reachable by an agent
at all.

```json
{
  "name": "low-mass-cutoff",
  "model": "../models/quadrupole-rf.json",
  "figureOfMerit": "transmission",
  "scan": {
    "parameter": "rfAmplitude",
    "from": 600, "to": 800, "unit": "V",
    "points": 41,
    "spacing": "linear"
  }
}
```

```
einzel scan studies/low-mass-cutoff.json
```

**The file can be left to the command.** Trying one parameter is the commonest thing to want and
the file above is eleven lines of it, so a scan can be described instead:

```
einzel scan models/quadrupole-rf.json --parameter rfAmplitude --from 600 --to 800 --points 41 --figure transmission
```

The range is in the parameter's own unit. It is the same scan and not a second kind: the command
writes `studies/quadrupole-rf-rfAmplitude-transmission.json` and runs that, so what it found can be run
again, verified and kept like any other. Another range of the same parameter and figure replaces
the file. **The study is written when the scan has finished, with its result**, so a scan that is
stopped or fails leaves the last one, study and result, as it was. **One that says anything the command does not write is somebody's own study and is
refused instead**, as is a file that is no study at all. It also starts fewer points at once where
the estimate says that many would not fit in this machine's memory, which a study file does not
do: what somebody wrote down is theirs.

**Two parameters at once.** `against` in the `scan` block is a second parameter with a range, a unit, points and a spacing of its own, and
the figure is read at every pair:

```json
  "scan": {
    "parameter": "rfAmplitude", "from": 600, "to": 800, "unit": "V", "points": 21,
    "against": { "parameter": "launchOffset", "from": 0.1, "to": 1.0, "unit": "mm", "points": 10 }
  }
```

On the command line it is `--also launchOffset=0.1:1.0`, with `--points` of each. The rows run through the first parameter at the second's first
value, then at its next, and each carries the second's value as `against`. `einzel render plot` draws it as a map. `einzel estimate` counts every pair
and compiles the four corners, since a scan is at its costliest at one of them. No steepest interval is reported: neighbors in the list are not
neighbors on the map where a row ends.

The window's **Scan** tab makes the same scan, and the other three studies ([The shell](shell.md)), and `einzel render plot`
draws any of them ([Rendering](rendering.md)).

`spacing` may be `logarithmic`, which is what a range spanning decades needs: a
pressure scan from 1e-4 to 10 mbar taken linearly puts every point but one above a
millibar and says nothing about the thin end — and the thin end is where the
transport mode changes.

## Four decisions worth keeping

**Both ends are included, and returned exactly.** Half of the interval (0.1, 0.2)
is 0.15000000000000002 in binary, so an end reached by interpolation lands an ulp
outside a bound — and a scan written the obvious way, from a parameter's declared
minimum to its declared maximum, then has its last point refused by validation with
nothing on the page to say why the row is blank. The ends are the declared
quantities themselves; interpolation is for the interior, where an ulp means
nothing.

**A failed point is a row, not the end of the scan**, and the reason matters more
here than in a sweep. On a stability scan "the ion was lost on `rodYPlus`" is the
*answer*: a cut-off is precisely the value at which the figure stops existing, so a
driver that stopped at the first failure would stop exactly where the interesting
thing is.

**A range past the declared bounds is warned about once, up front.** Walking past
what the template says is buildable is a legitimate thing to ask for — it is how
you find where a design stops working — but half a table of blanks with no
explanation reads as the solver failing rather than as the model refusing.
`scan.outside-declared-bounds` says which end and what the bound was.

**The steepest interval is reported, and is deliberately not called a boundary.**
What comes back is where on the grid *actually computed* the figure moves fastest,
and how wide that interval is as a fraction of the whole scan — which is the
currency ACC-6 is written in, one part in five hundred. A reader can then tell a
resolved transition from a scan too coarse to have found one:

```
steepest between 0.905 and 0.910 1: the figure stops existing
  that interval is 1 part in 30 of the scan; ACC-6 asks for 1 in 500
```

An interval where the figure *vanishes* outranks one where it merely moves a long
way, and it is flagged as `figureVanishes` rather than an infinite change, because
JSON has no infinity and a null would be indistinguishable from a value that was
never computed. On a mass filter that vanishing is the cut-off, and scoring it as
"no change" would rank the one interesting interval last.

## What a scan is not, and what is

Class B proper, which is the next section.

---

# Class B boundaries

## Bisection, because a grid cannot afford ACC-6

ACC-6 asks for a boundary resolved to **one part in five hundred of the scan**.
A grid reaches that by having 501 points in it. Bisection reaches it by halving
the bracket, which takes `log2(500) ≈ 9` steps plus the two that establish the
bracket — **eleven evaluations against five hundred and one**, measured.

```json
{
  "name": "low-mass-cutoff",
  "model": "../models/quadrupole-rf.json",
  "figureOfMerit": "transmission",
  "ions": 1,
  "boundary": {
    "parameter": "rfAmplitude",
    "from": 573, "to": 900, "unit": "V",
    "threshold": 0.5,
    "inside": "above",
    "resolution": 0.002
  }
}
```

```
einzel boundary studies/low-mass-cutoff.json
```

The same search with no file to write first:

```powershell
einzel boundary models/lens.json --parameter centerPotential --from 300 --to 600 --figure axisCrossing --threshold 150
```

**The threshold is in the figure's own unit**, as a target is: 20 for a flight time is 20 us. Before 2026-12-27 it was compared in SI while
being printed in the figure's unit, so a threshold of 20 us was 20 seconds and no search for one could succeed. A
transmission has no unit, and every search made here had been of one. Every value tried is in the result (`tried`).

## Four decisions

**The result is an interval, and the midpoint is a convention.** A bisection does
not produce a value with an error bar around it — it produces a bracket known to
contain the crossing. So the boundary comes back as a GRD-1 envelope whose
`uncertainty` *is* that bracket, and the CLI prints both. Quoting the midpoint
alone would quote a boundary more precisely than it was measured.

**A figure that stops existing is outside, always.** A low-mass cut-off is
precisely the value at which the ion stops arriving, so a search that treated a
missing figure as a failed evaluation would refuse to look for the thing being
looked for. Same for a value the model's own bounds refuse.

**A bracket whose ends agree is refused, not guessed at.** Bisection assumes the
predicate flips once across the bracket, which is true of a cut-off and false of a
band — so a band is found by bracketing each edge separately. The refusal says
which end gave what, and points at `einzel scan` for finding the bracket.

**A search coarser than ACC-6 says so.** `boundary.below-acc6` is a qualification
on the result, not a refusal: a coarse boundary is still a boundary, and the
reader needs to know which one they have.

## The single-crossing assumption is checked, not assumed

**A bisection cannot contradict its own premise.** Every step it takes is
consistent with a single crossing by construction, so the search path is not
evidence about the shape of the region — a clean cut-off and a frayed edge produce
*identical* histories, and the answer that comes back looks equally confident
either way.

What separates them is a **walk outward from the converged bracket**, at
geometrically growing offsets, asking whether the predicate ever flips back. It
reaches the ends of the declared range in about `log2` of the range over the
bracket width — roughly doubling the search, against a grid that would cost five
hundred. Finding a flip is proof; *not* finding one is not, and the result says
which it got either way:

```
rfAmplitude    673.24 V, bracketed [672.56, 673.92]
where          confined crosses 0.5 1 (inside is above)
resolved       1 part in 512 of the range in 11 evaluations
confirmed      17 probe(s) outside the bracket found no second crossing
```

or, when the region is not what it looked like:

```
but            the figure crosses back at 684.1 SI, so this is one edge of
               several rather than the edge of the region (6 probe(s))
```

`boundary.multiple-crossings` is a **validity violation**, because a boundary
quoted as the edge of a region when it is one of several is wrong rather than
imprecise. `boundary.single-crossing-checked` is a provenance note carrying the
probe count — REG-2's rule that a check made and passed has to be visible, or a
reader cannot tell it from a check never made.

**Two limits, both deliberate.** The walk stays inside the declared range, so a
bracket spanning one edge of a band cannot discover the other: evaluating outside
the range would answer a question nobody asked, at parameter values that may not
even be buildable. And its first step is the bracket width, so a flip narrower than
that is stepped over.

**It earns its keep on the first geometry it was pointed at.** Bisecting the shipped
Paul trap's ejection amplitude converges cleanly onto 673.9 V — and the walk then
finds the figure crossing back at **610.9 V**, sixty volts inside the region. That is
a real nonlinear resonance band, 605–614 V wide, which survives a mesh doubling and a
hold doubling; see `device-templates.md`. The bisection reported nothing unusual and
structurally could not have.

**Where this came from.** The same trap, whose ejection boundary at sixty RF cycles
is not a boundary at all but a ragged strip — confined at 674 V, lost at
676 and 678, confined again at 680, lost at 682, confined at 684. Bisection lands
anywhere in that strip depending on the path it took, which is exactly why two runs
over slightly different brackets gave 680.7 V and 694.4 V for the same geometry.
The strip is the finite hold, not the design: the growth rate goes to zero at the
stability edge, so whether a marginally unstable ion reaches an electrode inside
the hold is a property of the hold. At two hundred cycles the same scan is a clean
step between 672 and 674 V. **A boundary quoted without its observation window is
not quoted.**

## Measured: the low-mass cut-off on solved round rods

| | |
| --- | --- |
| Tabulated Mathieu cut-off, a = 0 line | q = 0.90804 |
| This engine, ideal analytic field | q = 0.90684 |
| **This engine, solved round rods, bisected** | **q = 0.90508, bracketed to ±0.00039** |
| Cost | **11 evaluations, 5.5 s** |
| A grid to the same resolution | 501 evaluations |

0.33% below the tabulated ideal and in the right direction: round rods carry a
12-pole a hyperbola does not, and the whole diagram sits slightly inside the ideal
one.

## Measured: transmission against resolution

Spec §21 makes this a Phase 3 acceptance criterion and §12 puts it in Class B.
Both are the same measurement: hold U/V fixed, scan V, and the width of the
stability band **is** the width in mass — because q goes as V/m, a band of
relative width dV/V passes a band of relative width dm/m, and the resolution is
its reciprocal. Both edges are bisected.

| U/V | a/q | q low | q high | q center | band width | R = V/dV |
| --- | --- | --- | --- | --- | --- | --- |
| 0.100 | 0.200 | 0.40521 | 0.77519 | 0.59020 | 0.36999 | 1.6 |
| 0.130 | 0.260 | 0.53383 | 0.74246 | 0.63815 | 0.20863 | 3.1 |
| 0.150 | 0.300 | 0.62226 | 0.72179 | 0.67203 | 0.09953 | 6.8 |
| 0.160 | 0.320 | 0.66781 | 0.71203 | 0.68992 | 0.04421 | 15.6 |

**The band closes onto the tabulated apex.** The first stability region's apex is
at a = 0.23699, q = 0.70600, so the scan line runs out at U/V = a/2q = 0.16785 —
and the band center walks monotonically to **q = 0.68992, 2.28% below the apex**,
while the resolution rises tenfold. Neither the apex nor the cut-off is a number
this engine produced.

Both halves are asserted, because either alone is much weaker: a filter whose band
narrows onto the *wrong* q has the wrong geometry, and one that sits at the right q
with a band that never narrows is not filtering.

## The mistake that made the first version wrong

The stability criterion was "did the ion strike a rod within twenty RF cycles".
Near the low-q edge the instability is weak and takes far longer than twenty cycles
to grow past the inscribed radius, so **that version called the whole low-q region
stable** and the bracket had no edge in it — the search correctly refused, saying
both ends were inside.

The criterion has to be reaching the *detector*, which is what a transmission means
everywhere else here, and the window has to be the transit time. A stability test
whose window is shorter than the instability's growth time measures the window.

## What Class B still does not have

- **Stability diagram reconstruction in a–q space.** Two edges per scan line and a
  line per point is affordable now, but nothing draws or exports the region.
- **Secular frequency spectrum, and isolation efficiency against notch width.**
  Both need an arbitrary-waveform excitation that §9 lists and this build does not
  have.
- **A peak *shape*, as opposed to its edges.** The band's width is measured by
  bisecting where transmission crosses a half; the profile in between is a scan,
  and nothing yet fits one.
