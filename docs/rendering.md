# Rendering

`Einzel.Render` turns a model into a line drawing. It sits below the shell, has no
UI types, and needs no display: RND-1 makes rendering an engine capability rather
than a shell feature, so `einzel render` and a future figure composer are peer
consumers of one pipeline.

The Linux CI job is the check. `Einzel.Render.Tests` draws real device templates as
SVG and PDF on a runner with no display, no window manager and no font server.

## Why vector, and why it matters here

This is a real gap in the incumbent. SIMION's output is essentially screenshots, so
a publication figure gets redrawn by hand in an illustration program - and the
redrawn figure then drifts from the model it depicts, silently, because nothing
connects them any more.

So the pipeline produces **paths, not pixels** (RND-3), and **text stays text**
(RND-6): every label is a real text run in both formats, so a figure can be
relabeled for a different venue without regenerating it. Nothing converts a glyph
to an outline.

A **render spec is text** (RND-2) - a small JSON file in `figures/`, versioned
beside the model, naming the model it draws. The figure in a paper is regenerable
from the repository rather than being a file someone once exported.

```json
{
  "renderSpecVersion": "0.1",
  "kind": "section",
  "model": "../models/quadrupole.json",
  "widthMm": 90,
  "equipotentials": 12,
  "caption": "As it will appear in the paper"
}
```

`einzel render section figures/quad.json` draws it; `einzel render section
models/quad.json` draws a model directly with the defaults. Either file may be
handed to the verb, and which one it is comes from **what it declares** -
`renderSpecVersion` versus `schemaVersion` - not from which folder it sits in. A
spec detected by its folder is a spec broken by being moved.

## Conductors are drawn from their own signed distance

Nothing in this assembly knows what a mirror or a quadrupole is (architecture
invariant 2). **An electrode outline is the zero level set of its signed distance**,
which the model format already requires every electrode to supply because the
solver and the ion absorber both need it.

So one marching-squares routine draws every conductor there is - a rod, a plate, a
ring, a sphere, a box - and it is the *same* routine that draws equipotentials,
because an equipotential is a level set too. A shape added to the model format
needs no change here at all.

## The same argument in three dimensions, for the viewport

`Surfaces` is the level set as a triangle mesh, which the shell's 3-D viewport draws
(§16). It sits here rather than in the shell for RND-1's reason - rendering is an
engine capability - and it earns that placement by being testable headlessly on
Linux, which is where its tests run.

**What differs between symmetries is not the shape but what the solve claims about
the third dimension**, and treating all three alike would be wrong rather than
merely slow:

| The solve says | The conductor is | Because |
| --- | --- | --- |
| a cross-section | an **uncapped prism**, with the outline of each open end as a line | the geometry repeats along z, so the electrode extends past anything drawn - capping it would draw an end the model does not have. Where it stops is a drawing convention and the caller says so (GRD-12). The outline at each end is what is seen of it along z ("A cross-section seen along z", below) |
| an axisymmetric half-plane | a **solid of revolution** | SYM-1: the half-plane is a geometry that repeats all the way round, so a rectangle there is a tube in space |
| a volume | a **surface extraction** | nothing is claimed, so nothing may be assumed |

**Surface nets rather than marching cubes.** One vertex per cell at the mean of that
cell's edge crossings, one quad per sign-changing lattice edge: watertight by
construction, no 256-case table, and a vertex that sits where the surface is rather
than on a cell edge. It rounds a true crease by about a cell, and §17 is explicit
that the viewport is screen tuning rather than an artifact - the publication figure
is the vector section above, drawn at full sharpness.

**Orientation comes from the field, not from the winding.** Every producer emits
triangles in whatever order falls out; one pass then sets each normal to the
gradient of the same signed distance that defined the surface and flips any triangle
that disagrees. That is exact, and it is *necessary* here rather than tidy: the
segments marching squares emits are deliberately undirected (see below), so a
revolved or extruded profile has no winding to inherit.

| Check | Result |
| --- | --- |
| A sphere's volume at 24 / 48 / 96 cells | **0.99038 / 0.99760 / 0.99940**, improving under refinement |
| Its area, likewise | 0.99484 / 0.99870 / 0.99968 |
| Edges shared by exactly two triangles | **all 11,970** |
| Worst normal against the true outward radius | **1.000000** |
| A revolved tube against Pappus at 16 / 64 / 256 facets | 0.97450 / 0.99839 / **0.99990**, inscribed so approaching from below |
| An extruded prism's open ends | exactly 8 boundary edges |
| A *traced* outline, revolved | **0 open edges**, and the Pappus volume of the traced polygon to 1e-12 - against 96 open edges before |

The volume is the sharpest of these because it tests three things at once - that the
surface is closed, that every triangle is wound outward, and that the vertices sit
where the surface is. A hole, a flipped patch or a systematic offset all move it.

**Two things it got wrong first.** A **1 mm plate vanished**: sampled over the whole
solve domain at 48 cells a cell is 1.25 mm and the plate falls between lattice
planes, so the three-dimensional example produced no conductors at all, silently.
The extraction runs over the electrode's own bounding box now, asked of the
electrode rather than switched on its shape. And this paragraph said that **a closed
profile carries a duplicate point** - that marching squares repeats the first point at
the end - and so needs welding. **It does not, and the welding is how every closed
outline lost a segment.** `Contours` drops the repeat and sets `Run.Closed`; the profile
overloads of `Revolve` and `Extrude` decided closure by looking for the repeat, so a run
handed over as its points was read as open and drawn without its closing segment. The
revolved-tube and extruded-prism rows of the table above passed on profiles built by hand
with the repeat; the row after them is a real traced outline. A run goes through the overloads taking a `Contours.Run`,
which read its own flag.

## A face on the domain's edge was left open, and filled as a wedge

A conductor reaching the edge of its solve's domain had that face missing from the
drawing, in the vector section and in the viewport alike. Marching squares counts a sample
equal to the level as inside, and nothing is sampled past the domain, so a face lying on the
domain's last row of samples has no crossing to find. The einzel lens shows it whole: all
three tubes reach the outer radius and two reach the domain's ends, so every outline was open.

**The section made it worse than missing.** Its page is the domain, so those faces lay on the
frame, and a conductor outline is drawn filled - and **an open path filled is closed by a
chord**, so each tube came out as a wedge from one end of its outline to the other, which the
eye reads as a shape rather than as a defect.

`HeldConductor` traces the conductor the solve holds: the electrode clipped to the domain at
every edge that is not a mirror, inset a millionth of a sample step so the row on the edge is
outside. A mirror is asked of `GeometryBuilder.IsMirror`, the function the solve's mask is built
from; a conductor clear of every clipped edge traces exactly as before, to the bit; and a sheet
lying in a grounded edge - the planar mirror pair's cap - has no interior to close and is traced
as declared. Both renderers call it, so a section and the viewport cannot disagree about where
a conductor ends. The lens section's six outlines are now closed and run out to the frame;
`docs/shell.md` has the viewport's numbers.

## Decimation is a guarantee, not a hint

RND-5 requires a stated geometric tolerance and ACC-7 sets the default at **0.1% of
the drawing's extent**. GRD-12 requires it recorded in the artifact, so it appears
three times: in the file's own metadata, in the `--json` result, and stamped on the
page.

Ramer-Douglas-Peucker, because the guarantee is what makes the number quotable: no
discarded point lies further than the tolerance from the retained line. The cheaper
radial and nth-point schemes reduce point counts without bounding anything.

| tolerance | 4,000 points reduce to | worst deviation |
| --- | --- | --- |
| 0.01 mm | 577 | 0.010000 mm |
| 0.05 mm | 243 | 0.049892 mm |
| 0.20 mm | 104 | 0.199790 mm |
| 1.00 mm | 43 | 0.956524 mm |

Tight against the bound rather than slack under it, which is what says the bound is
the thing being respected rather than a number that happens to appear nearby.

**The point-to-segment distance is clamped, and a reflectron is why.** An ion that
turns round comes back along nearly the same line, so its turning point sits almost
on the chord between the two ends of the flight. Measured to the *infinite line*
through them it looks redundant and gets decimated away, leaving a figure of an ion
that flew straight through a mirror. Pinned by a test.

**Sample finely, then decimate.** The trajectory is flown twice: once at the model's
own cadence to learn how long the flight is, then at a cadence chosen from that.
Drawing whatever the model happens to sample for its VTU export gave the einzel lens
a three-segment curve through a focusing element, which is a drawing of the sampling
interval rather than of the optics.

That a ray through the lens still decimates to three points is the *right* answer:
straight in, kink at the lens, straight out is what a thin lens does to a ray.

## A tainted result is visibly tainted

GRD-2 carries warnings to every surface and RND-11 requires a qualified result to be
**visually distinguishable** in rendered output. A figure is the artifact most likely
to be shown to an audience with none of the uncertainty apparatus attached - RND-10
makes the same argument for video - so metadata alone is not enough.

A figure drawn from a field that missed its solve tolerance gets a hatched rule the
width of the page and a `QUALIFIED` line naming the warning code. Hard to crop out by
accident, and it survives being pasted into a slide.

## Both formats come from one scene

`Scene` is paths and text runs in page millimeters. SVG and PDF are two writers over
it, so a figure cannot come out different in one format than in the other - which is
the failure mode of a pipeline where each format re-derives the drawing.

**The PDF writer is hand-written, and LIC-1 is the reason** as much as weight. The
capable PDF libraries in .NET are variously GPL, AGPL, or dual-licensed in a way that
has to be re-checked per release, and a figure writer is not where this project wants
a license question. What a section figure needs - paths, strokes, fills, and text in
a base font - is a few hundred lines of a format stable since 1993. Text is set in
Helvetica, one of the fourteen fonts every reader must have, so nothing is embedded.

Its cross-reference table is checked by a test that walks every offset and asserts it
lands on the object it claims. That is the part a reader refuses on, and it is the
part most likely to be wrong in a writer built by hand.

## An axisymmetric solve is drawn as a whole section

A cylindrical solve is a half-plane in (axial, radial), and a section through the
axis of one shows **both halves** - a ring is two conductors on the page, not one.
That is SYM-1, declared on the solve, so it is symmetry knowledge rather than device
knowledge; the renderer still has no idea what the rings are for.

The field needs no special handling: a cylindrical solve is already wrapped as an
axisymmetric field, which samples at the radius of the point it is asked about and so
answers for a negative one already. Only the electrode signed distances are asked for at
the radius of the point, `sqrt(y^2 + z^2)`.

**At the radius and not at the height**, which are one thing on the plane through the axis
and nowhere else. They were read at `|y|` first: a cut along the wall of a tube drew its
bore open, one across the axis drew two lines, and the plane a quarter turn round drew no
metal and said that none was there. A printed board on an edge is a cylinder or a flat ring
and is cut as one, and a density is drawn round too. The page across the axis is square and
the domain is round, so nothing is drawn in its corners; a wall declared outside the domain
shows only as the line it makes on a plane through the axis.

## What marching squares got wrong first

Cases 1 and 14 both emit the segment `(Left, Bottom)` - they are complementary cells,
and a consistently oriented contour would traverse them in opposite directions. So
**segment orientation is not consistent**, and a joining pass that matches only
head-to-tail breaks the contour at every such crossing.

A rectangular conductor came out as four separate runs instead of one. That looks
identical on screen until the path is filled or dashed, and it is not free: joining
undirected took the einzel lens from 10 conductor runs to 6 (three tubes, mirrored),
the quadrupole's equipotentials from 338 paths to 28, and its PDF from **112 KB to
13 KB** for the same drawing.

Endpoints are bucketed by rounded coordinate so joining is linear rather than
quadratic in the segment count; a contour over a fine sample grid is tens of
thousands of segments and the quadratic form is minutes.

## A density is drawn where a trajectory cannot be

RND-8 and TRN-2 forbid drawing lines through a diffusive region: above about
10^-2 mbar the model computes a density field and no trajectories exist, so lines
would depict something the model never produced. The renderer asks the transport
mode `ProducesTrajectories` rather than inferring it from the pressure, and draws
none when the answer is no.

On its own that rule is entirely negative, and it was: the mode's principal output
had no drawing at all, so the honest figure of a funnel at a millibar was an empty
box with a warning on it. Density contours are what goes there instead.

**Decades, not even fractions.** A density spans orders of magnitude - the core of
a packet and its tail differ by six - so evenly spaced levels put every line inside
the core and draw the extent, which is the part a reader most wants, not at all.
Six levels at 10^-1 through 10^-6 of the peak, fainter with each decade, because
the eye reads line weight as concentration whatever the caption says.

**The levels are recorded in the figure's provenance.** A density plotted without
them is a shape rather than a measurement, which is GRD-12's argument applied to a
contour set.

**Lines rather than filled bands.** Marching squares gives runs, and a filled band
needs them nested into rings and holes - a different algorithm whose failures are
silent, since a hole drawn as a solid reads as a *denser* region rather than as a
bug.

**An empty density is named.** A run whose ions have all reached a boundary leaves
a residue many orders below one ion in the whole domain, and contouring that draws
the shape of the round-off. Below the floor nothing is drawn and
`render.density-empty` says so, along with the change that would produce a picture:
drawing nothing and saying nothing is indistinguishable from a figure where the
density was never computed at all.

The density is passed in rather than computed here. Running the transport is the
command layer's job - it owns turning a model document into a density problem - and
a renderer that could do it would be a renderer that decides how long a run lasts.
Where the transport refuses outright, the figure is still drawn from the geometry
and the field, and the warning says which of the two it got.

## An animation declares how it compresses time, and says so on every frame

RND-7 is unusually emphatic, and the whole design follows from it: an animation
"declares an explicit non-linear time mapping — playback rate per sequence phase — and
the current rate is displayed on screen throughout playback. **Neither part is
optional.** This is the animation equivalent of GRD-1: the artifact may compress, but it
may not hide that it compressed."

The reason is §22's own: six orders of magnitude of timescale cannot be shown honestly
at one rate, and *a viewer cannot detect the compression*. An ion spends nanoseconds
turning round in a mirror and hundreds of microseconds drifting. An animation that skips
the first to keep the second watchable has removed the part the instrument was designed
around, and nothing on screen would say so.

### The requirement enforces itself through the interface

`einzel render animation` takes **a render spec, never a bare model**, and there is no
`--rate` flag. A model document has nowhere to declare a time mapping, so the only way
to ask for an animation is to have written one down. A convenience flag would have made
the hidden-compression case the easy one.

`--fps` *is* offered, because a frame rate is a property of the playback device rather
than of the physics and changing it changes no claim the animation makes.

```json
"animation": {
  "framesPerSecond": 10,
  "phases": [
    { "until": {"value": 4.0,    "unit": "us"}, "rate": {"value": 4.0, "unit": "us/s"}, "label": "inbound" },
    { "until": {"value": 6.2,    "unit": "us"}, "rate": {"value": 0.5, "unit": "us/s"}, "label": "turn-around" },
    { "until": {"value": 10.1805,"unit": "us"}, "rate": {"value": 4.0, "unit": "us/s"}, "label": "outbound" }
  ]
}
```

On the shipped reflectron that is **1.000 s, 4.400 s and 0.995 s of playback**: the
turn-around is a fifth of the flight and **69% of the film**. Sixty-five frames, and the
frame at playback 1.000 s shows exactly 4.0000 µs.

### Units on the rate, for the reason units are on everything else

The rate is *simulated time per second of playback*, written `us/s`, `ns/s`, `ms/s`.
Dimensionless — it is a time over a time — and what makes it a *rate* is that the
denominator is a second of playback rather than a second of flight, which no dimension
can carry. So the field is called `rate` and the unit spells the playback second out.

The stamp gives **two readings of the one number**, because they answer different
questions:

> `t = 5.000 µs · turn-around · 500 ns of flight per second of playback — 2,000,000x slower than real time`

The time-per-second is what converts anything on screen back into flight time and
carries a unit, which is what GRD-1 asks of every quantity here. The slow-down factor is
the intuition, and alone it says nothing about how long the flight is. The unit is picked
from the magnitude rather than fixed, because one animation may span nanoseconds of
turn-around and milliseconds of trapping.

### Frame times are computed, never accumulated

Each frame's instant comes from its own playback time by one lookup and one multiply. A
phase whose playback duration is not a whole number of frames would otherwise push a
fractional frame of error into every phase after it, and a six-phase animation would
drift visibly against its own declared mapping.

Two details that are decisions rather than details. **The final frame is forced onto the
end**, because for a flight the last instant is precisely the one a reader wants — the
arrival, the ejection, the packet at the detector — and a frame grid that is not a whole
number of frames long otherwise stops short of it. And **a frame landing exactly on a
boundary announces the incoming rate**: it shows the boundary instant and is followed by
a frame's worth of playback at the new speed, so naming the rate that has just stopped
applying would be naming the wrong one.

### Fly once, draw many

A section figure solves the field and flies the ion inside the renderer. For three
hundred frames that is a multigrid solve per frame, which is unaffordable — and worse
than unaffordable, because two frames that flew separately are two frames that can
disagree about the flight. `FramePlan` is what a caller drawing many figures of one model
computes once: the field, its warnings, the whole trajectory, and the banner.

### The camera does not follow the ion

The first version handed each frame **the part of the flight drawn so far**. An analytic
model takes its extent from the flight, so every frame chose its page from its own
prefix: the scale changed frame to frame and the ion sat pinned to the edge of a box that
grew to meet it. It reads as a camera tracking the ion rather than as an instrument being
flown through, and *nothing about any single frame reveals it*.

So the plan carries the whole flight and `UpToSeconds` truncates it for drawing. The test
that pins this asserts one page across all frames — and **its first version passed with
the bug restored**, because it used the einzel lens, a solved geometry whose extent comes
from its declared domain and never touches the flight. Moved onto an analytic reflectron
it fails immediately. Third time tonight that a test exercised a path not containing the
line under test.

### The field moves, and the cycle closes

An animation of a driven structure drew the same instant on every frame. A driven field
implements the time-free `IElectrostaticField` as well as `ITimeVaryingField`, and
**answers the time-free one at t = 0 without failing** — so the renderer got a field, a
plausible one, and the same one every time.

That is the fourth appearance of one defect: `einzel solve` reporting the DC pattern of
a driven geometry, the diffusive mode stepping a density through a snapshot of the RF, a
`SuperposedField` becoming a snapshot when a driven member was summed into it, and now
this. **A time-varying quantity reached through a time-free interface does not fail; it
answers at an arbitrary instant.**

The instant is now declarable — `atSeconds` on a render spec, defaulting to the launch —
and an animation supplies each frame's own. A section of a driven model carries
`render.field-at-instant` either way, because a figure of a driven structure is a frame
of a film whether or not it is drawn as one.

The check is exact. A 1 MHz sinusoid has a 1 µs period; over one period, at the quarter
points:

| t | 0 | T/4 | T/2 | 3T/4 | T |
| --- | --- | --- | --- | --- | --- |
| equipotential paths | 20 | **0** | 20 | **0** | 20 |

The drive passes through zero at the quarter points, so there is no field to contour. At
`T` it is the **same drawing as at 0, to the last bit** — a sinusoid is exactly periodic
and nothing between the field and the page is not. At `T/2` the two rod pairs have
swapped sign, so it is neither.

### The contour levels are fixed once, or they flicker

Levels are spread over the field's range, and a driven field's range changes through the
cycle. Taken per frame they would be spread over whatever range that instant happened to
have — and **at a zero crossing that is rounding noise**, so the frame would fill with
contours of nothing. The same defect as a page chosen per frame, in the other axis.

`SectionRenderer.PotentialRange` samples a couple of dozen instants across the animation
on a coarse grid — coarse is enough, because the extremes of a Laplace solution are on
its boundaries, and this is a range rather than a contour. Fixed once, the contours move
because the field moves.

A reading counts toward that range, and a single section's, only for what the electrodes can give
where it was read: inside metal the interpolant is past anything applied, and levels spread over
that are levels the field never reaches (`docs/shell.md`, "The field is drawn as equipotentials on a
slice").

### A diffusive model is animated as a moving density

RND-8 forbids drawing lines through a diffusive region, so an animation of one was
refused outright — and rightly, while a run reported only the density it *ended* with:
the frames would all have been the same box, and a film that shows motion never computed
is worse than no film because it looks like one.

With the density recordable at chosen instants the frames have something that moves. The
command layer runs the transport once with the frames' own instants as its snapshot list
and hands the renderer the results, exactly as the section path already does — running
the transport is not the renderer's job.

On the corpus drift tube, 33 frames over 200 µs:

| frame | contours | packet center | packet width |
| --- | --- | --- | --- |
| 0 | 12 | 21.98 mm | 23.97 mm |
| 8 | 10 | 43.82 mm | 42.29 mm |
| 24 | 10 | 90.29 mm | 59.48 mm |
| 32 | 10 | 100.32 mm | 39.51 mm |

It drifts, it spreads, and at the end it narrows again because the leading edge has been
collected. All three are things a trajectory cannot show.

**The contour levels are anchored once, and that matters more here than the page did.**
Density contours are drawn at decades below the peak, and a diffusing packet's peak falls
as it spreads. Anchored per frame the levels would fall with it, the contours would stay
the same size, and **a film of a packet spreading would show a packet doing nothing** —
not flicker, but a lie. Anchored to the peak over the whole animation, later frames show
*fewer* contours, because the density really is lower. The levels are identical on every
frame and the test asserts that directly.

### The head is marked, and interpolated onto the instant

A polyline that grows says only where the ion has *been*. The head is a small closed
polygon — the scene has paths and text and nothing else, which is what lets one scene go
to SVG and to a hand-written PDF without either backend knowing about shapes.

It sits at the instant rather than at the last recorded sample. An adaptive integrator
keeps points fastest where the physics is hardest, so a marker snapping to samples would
stutter in exactly the places an animation exists to show. Interpolated linearly, which
is what the drawn polyline already is, so the head sits exactly on the line it
terminates.

### A manifest beside the frames

`frames.json` records the model and its hash, the frame rate, the playback duration, and
for every frame its file, its playback time, its instant, its rate and its phase. Every
frame carries its rate on the page, which is what RND-7 requires; the manifest carries
the whole schedule, so the compression can be audited rather than trusted one frame at a
time. It is also what a player needs: frames are equally spaced in *playback* time and
not in flight time.

### What it refuses

- **A spec with no phases**, a phase that does not advance, a non-positive rate, a
  non-positive frame rate.
- **A mapping a diffusive run cannot reach.** Repeating the last density for the frames
  past the end would show a packet sitting still, which is what a finished run looks like
  and is not what it is.
- **A spec with `trajectory: false`.** The geometry and the field are identical on every
  frame, so with the ion left out the sequence is one drawing repeated - the same
  argument as the diffusive refusal, one step further in.

And two things it warns about rather than refusing, because both are legitimate to ask
for and neither looks like a choice: `animation.past-arrival`, where the mapping outlives
the flight and the last frames show an ion that is not stationary but finished; and
`animation.stops-short`, where it ends in mid-flight, which reads as a loss.

### No video, and that is LIC-1

Nothing here rasterizes, and a GPL dependency is forbidden in the default build — ffmpeg
is exactly what would be reached for. What comes out is a numbered sequence of vector
frames; assembling them is an out-of-process step with a tool the user supplies, so its
absence degrades a feature rather than blocking the platform.

## An analytic flight sets its own page

A model with no declared solve domain takes its extent from the instrument's own points,
and those used to be the source and the detector alone. **In a reflectron they are the
same point** — the ion is caught where it launched — so the page was a box a tenth of a
millimeter across while the ion traveled 1.3 m into the mirror and back.

The scaffolded reflectron, which is the first thing anybody renders, drew its turning
point at **x = 105,080 mm on a 160 mm page**. It had been doing so since sections were
built, and no test caught it because every render test uses a device template, and every
device template declares a solve domain.

The flight is now included in the extent, and the pad is taken from the extent actually
gathered rather than from the separation of source and detector — which is zero in any
instrument that catches the ion where it launched. It costs nothing: the trajectory had
to be flown to be drawn, and it is now flown *before* the page is chosen rather than
after.

## A density can be drawn while it is still moving

A diffusive run reports the density it **ended** with, which for a model whose ions have
all arrived is an empty box - correctly, and uselessly, because the picture worth having
is the packet in flight. The only way to get one was to shorten `maximumFlightTime`,
which gets a packet by throwing away everything after the moment being looked at.

`einzel render section --at-us <t>` records the density at that instant and lets the run
finish. On the corpus drift tube:

| | density contours | packet center on the page |
| --- | --- | --- |
| at the end | **0** | - |
| `--at-us 50` | 10 | 49.5 mm |
| `--at-us 150` | 11 | 102.9 mm |

It drifts and it spreads, both visible. The unit is in the flag's name, as `--width-mm`
already does it: a bare `--at` would be ambiguous between microseconds and seconds by a
factor of a million, and that is the rule that makes a bare number a validation error in
a model document.

**The instant recorded is not quite the instant asked for, and the figure says both.** A
diffusive step is set by a stability limit, and cutting it to land exactly would change
the step sequence and therefore the answer - a high price for an offset of one step. So
the snapshot is taken at the first step at or after what was asked for, and the
provenance block carries `density at t = 50.1302 us, asked for 50 us`.

**Recording does not perturb what it records**, which is asserted rather than assumed:
the same run with and without snapshots is bit-identical in step count, collected ions
and every node of the final density. The snapshots are clones taken between steps, so
there is nothing for them to change.

An instant past the end of the run is **absent** rather than filled in with the final
state. A density that was never computed is not the density at that instant, and
silently substituting the last one would make a figure of a finished run look like a
figure of a running one.

## A dimension is measured, never written down

The memo's own figures are line drawings *with dimensions*, and a section without them
says what the instrument looks like and not how big any of it is.

What a dimension declares is **the two points it spans**. The length is the distance
between them, computed when the figure is drawn:

```json
"dimensions": [
  { "from": {"value": [-100, 0, 0], "unit": "mm"},
    "to":   {"value": [0, 0, 0], "unit": "mm"},
    "label": "drift", "offsetMm": 10 },
  { "from": {"expression": ["0", "0", "0"]},
    "to":   {"expression": ["turningDepth", "0", "0"]},
    "label": "penetration", "offsetMm": -8 }
]
```

`label` names the span - "drift", "bore". **It does not carry the value.** A typed number
would be a second statement of something the model already says, and the two would part
company at the first parameter change, which is exactly what a dimensioned drawing exists
to prevent.

**And the points may be expressions**, over the same parameters the model is written in.
Section 9's rule for a model - "every placement is a parametric expression, never a baked
number" - is not weaker for a drawing of it. Changing `turningDepth` from 50 mm to 80 mm
and re-rendering the *same figure spec* gives `penetration 50 mm` and then
`penetration 80 mm`, with no edit in between. That is the assertion the test makes: one
spec, two models, two measurements.

Drawn to the ordinary drafting convention - extension lines starting clear of the feature
and running a little past the dimension line, a dimension line offset perpendicular,
arrowheads, and the measurement above the line on the side away from what it measures.
The convention is what makes a drawing readable by somebody who has never seen this
program. The offset is signed, so two dimensions over one feature can go to opposite
sides.

The unit is chosen from the magnitude, because one figure may dimension a 300 mm drift
and a 50 µm channel and neither is readable in the other's unit. A span that projects to
a point on the section plane is skipped rather than drawn as a dot, which would read as a
dimension of zero rather than as one seen end on.

## The conductors can leave the program, as a mesh

`einzel export <model> --mesh` writes the electrode surfaces as Wavefront OBJ, one named
object per electrode with its potential as a comment above it.

**The extraction already existed and could not get out.** `Surfaces.FromSignedDistance`
builds each conductor from its own signed distance and its tests run on the Linux runner
against a sphere's area and volume, Pappus, and watertightness — and the only consumer was
the Windows viewport. So the one artifact that lets an external renderer draw the geometry
was reachable only through the shell, which is invariant 1 pointing the wrong way: nothing
below the shell may depend on it, and here something useful below the shell was usable only
through it.

**OBJ rather than a VTK format, and the reason is the audience.** This engine already writes
ImageData and UnstructuredGrid, and consistency would argue for PolyData — but those exist to
be read by ParaView for analysis and this exists to be read by a renderer for a picture. OBJ
names each object, so every electrode arrives under the name the model author gave it, which
is the same name a loss itemization or an error message uses. ParaView reads it too, though
it merges the objects. Hand-written for the reason the PDF writer is (LIC-1).

**Millimeters, stated in the header**, because OBJ carries no unit and most renderers treat
one unit as one meter — which would make a 625 mm analyzer 0.6 units long. §9 refuses an
unlabeled quantity everywhere else and a mesh file is not an exception.

**A latent bug found by validating the file rather than trusting it.** OBJ keeps *separate*
index counters for positions and normals, and the writer advanced one for both. That is
indistinguishable from correct while every object carries normals — which is every object
this engine produces today — and silently wrong from the first one that does not: every
later object would point at normals belonging to something else. No parse error, no missing
geometry, just shading that is quietly of a different solid.

It is worth recording *how* it surfaced. The file was reported as not opening, and the first
instinct was to look for a malformed line. There was none — the file validated on every
structural check — and the actual causes were a wiped temp directory and a `.einzel` folder
that Blender's file browser hides. **The bug was found while proving the file innocent**,
which is the argument for validating an output format against the format rather than against
the fact that one consumer happened to accept it.

## Sub-cell geometry was lost a second time, through the aspect ratio

The shell viewport once produced **no conductors at all, silently**, because a 1 mm plate is
thinner than a cell of a 48-cell grid over the whole solve domain. That was fixed by
extracting over the electrode's own bounding box — and the same failure came back through a
ratio nobody had thought about.

**An analyzer's stripe is 4 mm thick and 635 mm long.** Its own bounding box is therefore as
badly proportioned as the domain was: 48 cells across the longest span gives 15 mm cells, the
metal falls between two sample planes, and the surface is empty again. Worse, the padding that
keeps a surface strictly inside its box was 8 percent of the *largest* extent applied to
*every* axis — 50.8 mm of padding onto a 4 mm board, inflating its thinnest direction
twenty-six-fold before the sampling even started.

**The obvious fix causes the opposite failure.** Taking the step from the *thinnest* span
resolves the slab and then tessellates its length at the same spacing: 72,000 triangles for
what is a box, and sixteen of them made a **77 MB** file. Both failures are silent, in
opposite directions, and neither raises anything.

So each axis is resolved on its own — `clamp(cells × span / longest, 4, cells)` — with the
padding a fraction of each axis's own extent. The cells are then not cubes, which costs
nothing, because surface nets works on a lattice and the spacings were already carried
separately. **On an isotropic shape every axis lands on the requested count and the mesh is
bit-identical to what it was**, which is what keeps the sphere checks meaningful. The Astral's
sixteen stripes went from nothing, to 1.16 M triangles, to **16,320 in 0.89 MB**.

The rule: **a resolution set by one scalar over a shape with three independent extents will
mis-serve some shape.** Which one depends on which extent the scalar was taken from, and
every choice is wrong for something.

## An extracted surface is eroded by about half a cell, and that is visible

A conductor is drawn as the zero level set of its signed distance, and surface nets places
one vertex per straddling cell rather than on the surface itself. So a plate comes out
**about half a cell short at each end**, and on an electrode that gets few cells the effect
is easy to see and easy to measure off by mistake.

On the shipped Astral, whose stage-1 plates are 20 mm long inside a box 935 mm long, the x
axis lands on the floor of 4 cells at 5.8 mm each: the plate meshes at **16.94 mm against
20 declared**, and the *gaps* between stages therefore read about 6 mm wider than they are.

**It is a drawing convention and not a dimension** (GRD-12), the same status as the depth a
cross-section's prism is drawn to. A figure that needs a dimension should carry a declared
one, which is measured from the model rather than from the picture — that is what
`dimensions` is for. Raising the per-axis floor tightens it at a cost in triangles, and the
right floor is a judgment about what these meshes are for rather than a number to derive.

## A section that cuts no metal says so

A figure of an instrument with no instrument in it, and the only sign was a missing key in
the path counts. Three states drew exactly nothing and looked identical: the plane misses the
metal, the device has no metal on this plane, and the extraction failed.

`render.plane-misses-conductors` now fires when a model declares conductors and none of them
intersect the plane, **and it reports how far away the nearest one is** — which is the
actionable half. "No conductor lies on this plane" sends a reader looking for a bug; *"the
nearest of them is 1 mm from this plane"* tells them they aimed at a 20-to-24 mm board and cut
at 25, which is exactly the mistake that prompted this.

**It is not a defect in the device.** Any stripe-on-boards analyzer has all its electrodes off
the plane the ion flies in, so the default section — the one containing the trajectory — is
correctly empty of metal. The plane is moved with a render spec's `plane` block.

## `render still` - the viewport's picture, as a PNG

```bash
einzel render still models/mirror.json --view iso --width-px 1600 --height-px 1000 [--see-through] [--through-metal] [--color-ions energy|mz|fate] [--ions-at-us t] [--hide <electrode>]... [--cut xy|xz|yz [--offset-mm d] [--cut-tilt a,b] [--cut-keeps positive|negative] [--cut-lines positive|negative] [--cut-color potential|field]] [--no-scale] [--out f.png] [--json]
einzel render still models/mirror.json --camera -32,24,48,0,0,30,20 [...]
```

A shaded three-dimensional raster, headless, and **the picture the interactive viewport
shows** rather than one like it. That is the whole reason it exists: an agent could run
every analysis the window runs and could not see what the window shows, so a person
looking at a viewport and an agent reasoning about the same model were looking at
different things (AGT-2's missing half).

**A camera as well as a named view.** `--camera` takes where the camera looks from, in degrees
of azimuth and elevation, the point at the middle of the picture, and the half-width and
half-height of the region shown, in millimeters (`StillCamera`). It is what the window's
**Save...**, **Picture** writes for the view on the screen, turned and zoomed by hand, and the
journal keeps the line: a view a person turned to by hand had no command spelling before, which
is the gap Amendment 25 names. The region, not a zoom and a pan, because a zoom and a pan are
laid over a frame fitted to one scene and mean another picture after an edit, where a region in
millimeters means the same one. At the window's shape the still's matrix is the window's to a
rounding across and up the screen; at another shape it shows the least more that holds the
whole region. The depth is the still's own, measured from the scene, so nothing falls past the
near or far plane after a turn about one end (`StillCameraTests`). `--cut-keeps` names the side
of a cut that keeps its metal, which the window's **Other side** turns round; without it the
side away from the viewer is kept, as before. `--cut-lines` names the face the equipotentials are
drawn on: the window keeps the face it first opened toward however the camera turns afterwards, so
seen from the other side the face is not the one a still would choose, and a saved picture names it. `--cut-color field` colors the plane by the
strength of the electric field instead of the potential (below, and `docs/shell.md`).

**The drawn bundle is the flown bundle.** Each drawn ion goes through the gas the model
declares, on the collision stream `einzel run` gives the ion of that index, so it ends where
the run's ion ends (`DeclaredFlightTests`); it was once flown in vacuum whatever the model
said. A path may carry six points for each sample asked for, two of them for the turns and bends its
shape needs; one with more collisions than that leaves room for is thinned evenly, its ends kept, and
`render.path-thinned` says so. A path is drawn in one color, that of its energy averaged over the
time of its flight. A collisional path whose time ran out ends on the flight's
final state, which the integrator does not force a sample at. The bundle carries what the
run says about the flight - REG-2's warnings from `DeclaredFlight.RegimeWarnings`, and the
collision stream's own flags, counted over the paths they held on. Two limits: the picture
frames the whole flight, so ions that leave the instrument shrink it; and a space-charge
model's ions are drawn without their mutual force, which `render.no-space-charge` says.

**One composition, two consumers.** The scene is `ViewportCommand`'s; the colors, the layers
and their order, which are translucent and whether they hide what is drawn after them, and
the lighting are `ViewportPicture.Compose`; the camera is `Framing`. The window's GL control
uploads exactly that composition and builds its fragment shader from the same lighting
constants; the still hands it to `Rasterizer`. Before this, every one of those decisions
lived inside the GL control, where a still would have had to make them again - and two
copies of one decision are how `run` and `test` came to disagree twice.

**Where each half lives is UI-1's.** The shell may reach the engine through
`Einzel.Commands` alone and may not use `Einzel.Render` types - checked on the compiled
assembly - so the decisions live in the command layer and `Einzel.Render` got a rasterizer
that decides nothing: triangles, lines, colors and a matrix in; pixels out, with a depth
buffer, per-pixel lighting from interpolated normals, 2x2 supersampling, and the window's
blend and depth-write rules. About three hundred lines, managed, no GPU, no native
dependency. The PNG writer is hand-written over the base library's zlib, for the reason the
PDF writer is (LIC-1).

**Drawn in horizontal bands, because a whole supersampled canvas does not fit.** A sample is
three doubles of color and one of depth, 32 bytes, so the largest still the verb accepts -
8192 pixels a side - needed 8.6 GB at once and ran out of memory, reported as an internal
error. The rasterizer now draws one band of about four million samples at a time (134 MB)
into one reused buffer. **The bytes are identical to a single pass**: each sample's color
depends only on what is drawn over it and in what order, every band draws every layer in
order, and sample positions stay in the whole picture's coordinates so the arithmetic is the
same - only the row a band stores into moves. Asserted byte for byte down to one-row bands,
with a translucent layer over crossing triangles and lines. Measured: an 8192-pixel still of
the einzel lens takes 11 s at a peak of 381 MB.

**Orthographic**, because the viewport is - an ion-optics drawing is read for where things
are along the axis. RND-4 says "perspective"; the disagreement is SPEC.md Amendment 54.

**Fitted to what the view sees.** The camera used to frame half the bounding diagonal, which
never jumps when the view turns and put a 767 mm by 30 mm mirror pair across the middle third
of the picture. It now fits the box each named view sees, field lines included, as the WPF
viewport that preceded this one always did.

**Provenance travels in the file** - `iTXt` chunks carry the engine and solver-behavior
versions, the model and its hash, the view, and every warning the viewport earned, in UTF-8
because warnings quote microseconds. **A validity violation hatches the bottom of the
picture** (RND-11). What it does not draw is RND-11's `QUALIFIED` line naming the code: a
raster needs glyphs, and the only ones here are the ruler's (below) - digits, units and axis
letters, not the alphabet a warning code is written in - so the codes are in the text chunks
and on stderr instead.

**What it cannot check** is the window's own GPU half - shader compilation, uploads, depth
state - which needs a GL context. The still shares every decision with the window and none of
its pixels; the ANGLE dialect defect in `docs/shell.md` is exactly the kind of thing only the
window can show.

### Where the flight begins and ends

A still, like the window, marks the source (a cross, and an arrow along the launch
direction), every plane of the detector, and where each drawn flight stopped. A plane that
declares a `radius` is drawn as the circle of that radius; one that does not is drawn as a
square tile with a cross through its point, whose size is a convention and not an extent.
Stops are green where the detector counted the ion, red where it ended on something that
does not, and amber where the flight ran out of time or steps. The camera frames the source
and detector marks with the rest of the picture. `docs/shell.md`, "The marks were lost with
the Windows shell".

**`--color-ions`** colors the flights by energy (the default), by mass-to-charge or by how each ended,
and `render film` takes it too. By mass-to-charge the output, `--json` (`ionColors`) and the file's own text
say which color is which ion. A model with several `species` flown as trajectories draws them all, each as
`einzel run` flies it (`docs/shell.md`, "The ions can be colored by m/z or by what became of them").

### A cross-section seen along z is drawn as its outlines

A cross-section's conductors are prisms with no end caps, and seen exactly along z a wall
with no cap has no projected area: `--view side` of the rectilinear trap drew two thousand
flights, the field, and no metal at all. **Each conductor now carries the outline of its two
open ends** (`ConductorSurface.RimsMm`), and the composition draws them as a line layer,
`rims` (`ViewportPicture.Rims`), so the window and a still have the same ones. Along z the
electrodes are there as their outlines; from any other side an open end reads as open, with
an edge. **Lines and not caps**: the model still has no ends, and where the prism stops is
still the convention `render.extruded-depth` says it is.

- **The outline is the one the walls were extruded from**: the conductor as its solve holds
  it (`HeldConductor`), so a rim has a segment on a grounded edge of the domain where the
  solve ends the conductor, is left open against a mirror, and is closed where the traced
  run is closed. Every rim point is a vertex of the prism it ends, at one of the two depths
  the prism is drawn between.
- **A reflected solve has the rims of both halves**, mirrored as the meshes are.
- **A printed board gets a rim too.** It is a sheet on the edge of its solve, and a sheet
  seen along z is a line, so its two end edges are all there is of it from there: each piece
  of a board has its own stretch of the edge at both depths, in that piece's color, and a
  mirror's ramp reads as a ramp along its edge. Without them the planar mirror pair, whose
  three electrodes are all boards, would still be empty end-on.
- **A solid of revolution and a surface extracted from a volume are closed and have none.**
  A still of a model with no cross-section is the same bytes as before: checked on the
  einzel lens (iso, side, and iso seen through) and the C-trap (iso, side) at 480 by 320.
- **In the conductor's own color, darkened to 0.45 of it (`RimShade`), and not in the ink of
  the marks.** End-on the rim is all that is drawn of an electrode, so it has to say which
  one it is - the trap's back plate at a kilovolt and its four grounded plates are two colors
  there, a quadrupole's two rod pairs red and blue - and an outline in ink beside a
  detector's tile in ink would be two rectangles with nothing to tell them apart. **0.45
  because of the light**: a face square to x, y or z is drawn at 0.48, 0.66 or 0.83 of its
  color and a line at 0.83, so the rim comes out at 0.375, under the darkest of those faces.
  At 0.6, which was tried first, it came out at 0.50, and the rim of a plate whose walls
  face along x could not be told from the plate: in the angled view of the trap, 157 of 224
  points along the rims facing the camera were already within six levels of the rim's color
  with no rim drawn, and none are at 0.45.
- **Drawn before the conductors, into depth, with no depth bias.** A rim lies on the edge of
  its own wall and the depth test is strict, so drawn first the line keeps every sample where
  the wall is no nearer than it. A bias would do as much for a still and nothing for the
  window, which does not read one. Opaque whatever the conductors' opacity.

`ViewportRimTests`: each trap plate's rim is its declared rectangle at both depths, closed,
within a tracing step of the electrode's own signed distance; a still along z has each
outline where the rectangle projects, in that plate's rim color, where the same composition
rasterized without the layer is bare ground; and in the angled view 223 of 224 points along
the rims of the ends facing the camera are drawn, so a rim is not lost to the wall whose
edge it lies on (69 of 224 if the layer does not write depth).

### A ruler in the corner, true in every view

Every still carries a scale in a corner: **one arm along each model axis, all the same
round length, projected with the matrix the picture is drawn with.** The length is the
largest 1, 2 or 5 times a power of ten that keeps the longest arm under 0.16 of the picture's
smaller side, and it is written once under the arms, in the unit that keeps the number small
(`10 mm`, `500 µm`, `2 m`), with each arm's axis letter at its tip.

**A ruler in the scene rather than a bar on the screen, and the angled view is why.** In the
side, top and front views the camera looks straight down a model axis, so a flat bar would
be exact - and the ruler is one there: an L of two arms, with the axis pointing at the viewer
left out. In the iso view each axis is foreshortened by its own amount - x by 0.87, y by 0.91
and z by 0.63 at the shipped angles - so a flat bar would state one scale for three. Arms
along the model's axes shorten exactly as the instrument does, which a test pins against the
closed form in the two view angles rather than against the matrix the ruler reads.

**In a corner, because the camera is orthographic**: a segment along an axis has the same
length on screen wherever it sits, so the ruler can stand away from the instrument without being
any less true, and does not widen the frame. **Which corner is chosen from the picture, and it
is not always clear.** The camera fits the instrument with only a few percent to spare, so a
plate seen face-on fills all four corners - the first version, always in the lower left, landed
on the electrode there while this page said it never would, which a review caught. Each corner is
now scored by how much of the drawn instrument it would cover, triangle by triangle and segment by
segment on screen with the equipotentials left out (they cover the whole sampled region), and the
least-covered one wins, lower left on a tie. Where every corner is covered the ruler is drawn over
the instrument. The corner is in the `--json` result (`scaleCorner`) and the PNG's text.
**A ruler that does not fit is left out**: one whose arms, letters and label cannot all sit inside
the picture is not laid out, rather than drawn partly off the edge - a 32-pixel still gets none,
and its `--json` reports none.
**One length for every arm**, because per-axis lengths would invite comparing arms that are
not comparable; with one, the arms' different screen lengths *are* the foreshortening. The
layout keeps above the hatched band a tainted picture carries, and `--no-scale` leaves it out.

**Decided in the command layer (`ScaleIndicator`), like the rest of the picture**, and drawn
by the Avalonia viewport from the same calls, over its GL control and redrawn when the view or
the window's size changes. Both draw it in `StrokeFont`, a line font of digits, units and axis
letters: `ScaleIndicator.Strokes` hands out the arms, the label and the letters as one list of
polylines with their widths, and the still strokes them through the rasterizer's own line
routine while the window strokes them as Avalonia lines - no font file, so no license question
and nothing for a headless runner to lack, and no second font to come out a different size
from the first, which the window's did when it set its text in Avalonia's. The box the layout
fits into the picture holds those glyphs, descenders included: the micro sign in `500 µm` hangs
a third of a digit below the line, and the room once left under the label for digits alone let
it reach a pixel and a half into the margin. A character it cannot spell is
drawn as an empty box rather than dropped, so a gap reads as a gap rather than as a shorter,
different length; a test walks every label the ruler can write, nanometers to kilometers. The
length is in the `--json` result (`scaleMm`, `scaleAxes`) and in the PNG's text chunks,
because the lines are only as good as the pixels they survive being resized into.

### What drawing it found

- **Printed boards were invisible.** An edge profile has no interior, so the level-set
  extraction every other shape uses found nothing, and the planar mirror pair was drawn as
  its end cap alone. Boards are now sheets on the domain edge, over the whole edge because
  that is what `RasterizeEdgeProfile` fixes, in pieces broken at every profile knot and
  colored by the profile at each piece's middle.
- **A reflected solve was drawn as half an instrument.** The field composes `reflectAboutX`
  with the mirror image and the viewport did not, so a mirror pair had one mirror. Both halves
  are drawn now, the image mirrored exactly as the field is (`x -> 2p - x`) with its winding
  reversed so it is not lit from inside.
- **A sheet had no normals.** `Surfaces.Orient` left a zero normal wherever the gradient of the
  signed distance vanished and called the result a flat-shaded facet. On a zero-width cap that
  is every vertex, and neither window shades a zero normal as a facet. It gets the area-weighted
  normal of its facets now, and only where the gradient really vanished.

### The ions themselves, at an instant or moving

```bash
einzel render still models/trap.json --cut xy --ions-at-us 0.5
einzel render film models/trap.json --cut xy [--speed 0.5] [--fps 20] [--out trap.gif]
```

A line says where an ion went and not when, and a bundle of lines does not show a packet. `--ions-at-us` draws
the ions as dots where they are at that instant, colored by their energy there on the paths' scale, or as their flights are with `--color-ions mz` or `fate`.
`render film` draws one such picture after another into a GIF, whose frames are the stills at their
instants to what 255 colors allow (`AFilmIsItsStillsOneAfterAnother`).

- **Nothing is flown for it.** Each drawn path carries when the ion was at each of its points
  (`FlightPlayback`), and between two the dot is on the line, in proportion to the time. For that to be
  where the ion was, a path keeps points by where the line has the ion *at that time* and not only by its
  shape, and has points put in where the ion's own steps were too few: a flight through a uniform field is exact in
  a handful of steps, and an ion played evenly between them was half a millimeter out in a hundred.
- **The rate is on every frame**, as it is under the picture in the window: "1 second shows 237 ns, slowed
  4.22 million times" (RND-7). There is no flag that leaves it out.
- **Each phase of a sequence gets the same time on the screen.** At one rate a trap that holds for two
  milliseconds and ejects in one microsecond is all hold. The rate said changes with the phase, and the phase's
  name is beside the clock.
- **A short trail says which way each ion goes** (`FlightTrailTests`), for up to 400 ions: the piece of its path flown in the last 0.6 s
  of playing at the ordinary speed, at most twelve of the dot's radii long. By the ordinary speed whatever `--speed` is, so that a frame is
  still the still at its instant.
- **An ion that has not been born yet is not drawn**, one that has stopped is a mark where it stopped, and
  one still held when the time runs out is there to the end.

`render animation` is the other animation: vector pages of a section, at rates a specification declares.

## `render surface` - the potential as height above a plane

```bash
einzel render surface models/trap.json [--plane xy|xz|yz] [--offset-mm d] [--box-mm a0,b0,a1,b1]
       [--height potential|energy] [--at-us t | --cycle-mean] [--relief F | --height-mm-per-v X]
       [--samples N] [--mesh-lines N] [--ions [--color-ions mz|fate]] [--view iso|side|front|top | --camera az,el] [--csv f.csv]
       [--out f.png] [--json]
```

SIMION's potential-energy view: one plane through the instrument, with the potential on it
drawn as **height** above the plane - a wire mesh over a lightly shaded surface, colored by
the potential with the same diverging ramp, centered on ground, that the viewport colors
electrodes and equipotentials with. A conductor the plane cuts is a **flat dark plateau at its
own potential**, and the free-space surface climbs to meet its edge, so a well between two
higher electrodes is a valley and a quadrupole is a saddle between four plateaus.

![The linear ion trap's DC on a plane through its axis](figures/gallery-surface-lit-z-trapping.png)

*`linear-ion-trap-3d`, the plane x = 0.3 mm through the trap axis, cycle mean (DC only),
z from -31.5 to 31.5 mm to the rods' ends:*
`einzel render surface linear-ion-trap-3d.json --plane yz --offset-mm 0.3 --box-mm -14.25,-31.5,14.25,31.5 --cycle-mean`

The picture is the template's axial well, read off the data (`--csv`) along the row nearest the
axis (y = ±0.13 mm). The center section's rods are plateaus at **0 V** and the end sections' at
**3 V** (`endOffset`), each the median of over a thousand samples inside the rod. Along the axis
the potential is **0.0005 V** at the trap's center and stays under 0.04 V for |z| < 10 mm - the flat
floor the ions sit on - then rises through 0.34 V at |z| = 15 mm and 1.4 V across the 1 mm gap
between sections (|z| = 18.5 to 19.5 mm) to **3.85 V** at the middle of each end section
(|z| = 25.5 mm). That is more than the end rods' 3 V because the 20 V end lenses reach in through
their 2 mm apertures; at the rods' ends (|z| = 31.5 mm) the axis is at 15.2 V, the hump at each end
of the picture. So the well an ion trapped on axis sees is about **3.85 V deep** at the end
sections' middles and 3 V at their rods. The RF is 257 V zero to peak; drawn at any instant it would
fill the picture and the 3 V would not be visible, which is what `--cycle-mean` is for.

![The einzel lens's center tube](figures/gallery-surface-einzel-lens.png)

*`einzel-lens`, its own half-plane drawn whole (y is the radius, mirrored), x from 14 to 82 mm:*
`einzel render surface einzel-lens.json --box-mm 14,-10,82,10`. The 500 V center tube is a block
whose top is its plateau; the bore between its walls is the saddle a beam crosses, rising to
499 V on the axis at the tube's middle - which is why a 1 keV beam is slowed but not stopped.

![A quadrupole cross-section](figures/gallery-surface-quadrupole.png)

*`quadrupole`, the static ±100 V cross-section:* `einzel render surface quadrupole.json`. Two
warm plateaus at +100 V, two cool ones at -100 V, and the saddle between them through zero at
the axis.

**Sampled by the probe, so it is the field a run flies through.** Every height is
`FieldProbe.At`, which assembles the field with `FieldAssembly.BuildReported` as every run does:
superposition, regions, mirrors, tilts and the axisymmetric mapping are honored, the assembly's
warnings come along (`mesh.node-on-shared-face`, an unconverged solve, a region's step), and a
point the field refuses is a hole in the surface counted by `probe.refused`. A conductor is
detected the probe's way, by the composite field's signed distance.

**A plateau is drawn at what the conductor holds, not at what the field reads inside it**
(`FieldProbe.HeldPotentialAt`, from `IHeldConductors`, which only the solves implement). A static solve holds each electrode at its
declared potential; a driven or staged one holds it at the sum over channels of its coefficient in
that channel's pattern times the channel's weight at the instant - the same weights the field is
summed with, so every generator it taps, every stage and every ramp is in it, and under
`--cycle-mean` the mean of that over the window. It used to be the median of the deeper half of the
samples inside the conductor, and that is wrong two ways. **Inside metal the sum carries every
other element's potential too**: an analytic element has no conductors and fills all space, so on
`tims-analyzer` the analytic RF quadrupole summed inside the DC rings read 150 to 1250 V and
`ring-0`, which holds 0.018 V at t = 0, was drawn and reported at 657 V. And **an interpolant
overshoots inside a thin conductor**: `linear-ion-trap-3d`'s 20 V lenses read 20.13 V. The outcome
keeps the readings beside the held value - `lowestV`, `highestV`, and `sampledV`, the old median -
and where the median strays from the held value by more than `PlateauTolerance` (2 %) of the
potentials the model deals in, `render.plateau-disagrees` names the conductor, the spread and the
held value. The surface beside such a plateau is the sum, so it steps at the conductor's edge; that
is the honest picture of a model that sums an analytic field over metal, and the warning says so
rather than either number being reported silently. **An edge-profiled board is not a plateau**: its
potential varies along it, so there is no one height to draw it at, and it is drawn as the field
sampled there. **And a conductor counts only where its element was solved**: a declared shape runs
on past the edge of its solve - carried past a face, as `mesh.node-on-shared-face` advises, or
reached by a `--box-mm` wider than the domain - and a point out there is in no conductor, so no
plateau is drawn and the probe does not call it inside. The test is the probe's own domain test.
The held value is asked of the conductor's element by name (`IHeldConductors.HeldPotentialOf`)
once the probe has decided which conductor and which element, so the conductor list is walked
once per sample, not three times. **Which conductor a point is in is the probe's own rule**, the
same whether the model is static or driven: of the conductors whose element was solved at the
point, the one it is deepest inside. Only those compete - a shape declared past its solve would
otherwise win wherever it was deepest and hide a conductor another solve really has there. The
field sums keep their own `ConductorAt` exactly as it was, because that names the surface an ion
strikes in a loss itemization (ACC-5): a static sum names the nearest member's conductor and a
driven one the first member containing the point, and a drawing is no place to change that.

**The range a surface states is what its conductors hold**, where every field element is a solved
geometry (`FieldProbe.AppliedRange`). A solve has no charge in it, so its potential is nowhere above
the highest potential on its boundary or below the lowest, and the boundary is the conductors and
the grounded edge; a reading outside that is the cubic interpolant overshooting beside a step, by an
amount that moves with the sampling. The shipped einzel lens, 0 and 500 V, read -25 to 500 V at 61
samples, -32 to 500 at 241 and -14.8 to 537 at 1001, and the relief and the scale bar followed. Two
layers fix it. **A sample on the face of a conductor carried to the edge of its solve is the
conductor's**: the face lies on the last row of nodes, which hold what it holds, and at distance
zero the sample was "not inside" and drawn at whatever the interpolant read (the 537 V). **And what
the samples still read past the conductors' range is reported, not stated**: `lowest` and
`highest` in the outcome, the height scale and the scale bar are the sampled range held to the
conductors' (`appliedLowest`, `appliedHighest`); `sampledLowest` and `sampledHighest` carry the raw
extremes; and `render.interpolant-overshoot` says how far past and where. **The drawing is held
to the same range** (`PotentialSurface.Drawn`): heights and colors are the samples clamped to
what the conductors hold, so the surface ends where its bar does - drawn from the raw samples the
einzel lens dipped 32 V below the ground its own bar stopped at. The CSV carries the raw samples.
**The mirror plane of a reflected solve is counted once**: a point on it is its own image, and
the declared half and its image both answered there, so a half lens with a 500 V electrode read
999.5 V on the plane; the plane belongs to the declared half (`ReflectedField`). Where
an element is analytic there is no such bound (it fills all space), the applied range is absent,
and the range is the sampled one as before. **Ground is always labeled on the bar**, an end that
would sit on it giving way. **`--relief` is more than 0 and at most 10**, it and an explicit
`--height-mm-per-v` are alternatives and are refused together, and a scale that would draw the
surface more than a thousand times taller than the plane is long is refused by its flag.
**`--out` and `--csv` are checked before anything is solved and written together or not at all**
(`ArtifactFiles`): a destination that is a directory is exit 1 at the flag, where it was an
internal error, and a picture is never left without its table.

**A reflected solve is one element with two halves, and each half is metal only on its own side
of the mirror.** The assembly hands out the field's conductor-bearing leaves as it builds it
(`FieldAssembly.BuildMapped` returns a `FieldLeaf` for each: where the metal is, the solve that
says what it holds, its element, and whether it is the declared half or the image), and the probe
asks each leaf about its own half - the declared solve box for the declared half, that box's
reflection for the image. The probe used to take the assembled field apart afterwards, which got
it wrong three ways in turn. Mapping the pieces by position left the mirror image with no element,
so every point in it read as free space and no plateau was drawn there - the planar mirror pair
and both Astral analyzers among the shipped templates. And asking whether a conductor's *element*
was solved at a point counted the declared half's shape as metal in the image's half: a conductor
declared from 18 mm to 40 mm against a mirror at 20 mm is metal from 18 to 22 - the near side and
its image - and was drawn as a plateau out to 40. No wrapper forwards "what does this conductor
hold" any more, and a sum is never asked. Sampling runs across the processors, a row at a time, and
is byte for byte what a serial pass gives.

What the sweep of every shipped template and example found with the held value: `tims-analyzer`,
`tims-front-end` and `tims-tandem` warn on every ring (the analytic RF, as above); `astral-3d` and
`compact-astral-3d` warn on the two end walls, which hold 0 V while the summed field inside them
reads about 5930 V, because the two mirror solves' domains overlap there and each adds its own
potential inside the other's wall. Elsewhere the held value differs from the old median only by the
interpolant's overshoot - a percent or less on the funnels' rings, 0.6 V on the linear traps'
housing walls - and nothing warns.

**A plateau is one conductor of one element.**
A name is unique within one solve and no further, so where two elements each have a `plate` on the
plane they are two plateaus, labeled `plate (element 0)` and `plate (element 1)`, each at its own
potential; keyed by name alone they were one plateau at one median, a conductor drawn at a potential
it does not hold. Each plateau carries its `element` and its `name` as written.

**The plane** is a coordinate plane at an offset. A cross-section or axisymmetric model defaults
to its own plane (`xy`: for an axisymmetric solve that is the half-plane drawn whole, y the
radius); a volume defaults to the plane through its middle normal to its thinnest side. **With no
`--offset-mm` the plane passes through the middle of the model's domain along its normal** - for a
2-D model's own plane, `xy`, that is z = 0, the plane the solve is declared in. Any other plane of a
2-D model is cut through the domain's middle like a volume's (the planar mirror pair's `yz` at
x = 383.5 mm, not at x = 0, which is 90 mm inside one end); such a cut is legitimate and seldom
interesting, since a cross-section does not vary along z. The box
defaults to the solve domain's extent in the plane; `--box-mm` takes four numbers in the plane's
own axis order (for `yz`: y0, z0, y1, z1). The longer side runs across the picture.

**Each axis is sampled enough to resolve it.** `--samples N` is the count along the longer side
(241 by default); the shorter gets square cells, but never fewer than 61 samples
(`SurfaceCommand.MinimumDeepSamples`, or N if that is fewer), and `--samples NxM` sets both. With
square cells alone the planar mirror pair's 947 by 30 mm domain got nine rows across at the
default and four at `--samples 81`, so a board or the gap was a facet or two and no `--samples`
could fix it, the long side being capped at 1001. The cells may now be longer than they are wide;
the vertices are at the true positions, so the drawn plane is the box and not a stretched one, and
the mesh lines are a fixed distance apart on both axes. The outcome reports both counts
(`samples`) and both spacings (`stepsMm`).

**The picture is a rotation of the model, never its mirror image.** The frame the surface is drawn
in is (across, height, depth) with the plane's own positive normal as the height, and depth runs
along or against the other in-plane axis, whichever makes that frame right-handed
(`PotentialSurface.DeepSign`). So `--view top` on the `xy` plane has x to the right and y up the
screen, as `render section` draws the same plane, and every other view is that turned. It was
first built with depth always along the deep axis, which for `xy` is a left-handed frame: the top
view had y running down the screen and an asymmetric instrument was drawn with the opposite
chirality in every view. The test finds three conductors that no reflection maps onto themselves
by their plateaus' colors and asks which way round they go, with no projection of its own. A plane
whose axes are an odd permutation - `xz`, or `xy` with y the longer side - was already the right
way round and is unchanged.

**Where to put the plane is a modeling decision and can matter.** The linear ion trap's rods are
written as halves meeting on the rod's own symmetry line, and its center x rods carry a 0.25 mm
slot with a relief behind it. A plane exactly through the axis lies on those seams: a point on a
seam is on both halves' surfaces and inside neither, so the rods appeared as thin stripes rather
than plateaus. The figure above uses x = 0.3 mm, off the y rods' seam, and the y rods carry no
slot; it is also inside the end lenses' 2 mm aperture, which is why the lenses show a notch.

**A height with no scale is a shape, not a measurement.** The scale is stated three ways: in
`--json` (`heightMmPerUnit`, `unitsPerMm`, `lowest`, `highest`, the unit), in the PNG's `Scale`
text chunk, and on the picture as a vertical bar labeled in volts at the top and bottom of the
drawn range, at ground, and at each plateau's level where there is room. By default the whole range
- from ground, or from the lowest value if lower, to the highest - is drawn at `--relief` (0.35)
of the box's longer side; `--height-mm-per-v` (or `--height-mm-per-ev`) gives an explicit scale,
for pictures meant to be compared. Ground is always drawn at the plane itself, so a height reads as
a potential rather than as a difference from an arbitrary floor. The orthographic camera gives
every vertical the same screen length per millimeter wherever it stands, which is what lets the
bar stand beside the surface and be read against any part of it.

**From above the scale is the colors.** In `--view top` the height runs straight at the camera and the
bar is a point with every label on top of the last, so the color is the only thing that says what a
potential is. The scale there is a strip of the surface's own colors, from the lowest value to the
highest with ground on it, labeled as the bar is. Metal is drawn darker than the field at the same
potential, so each conductor the plane meets has a dot of its own color beside the strip at what it
holds. `scaleKind` in `--json` is `color` where a bar is `height`. **The surface is lit evenly in that
view**: shaded by its slope a hillside came out a gray that is no height's color, and the first
key drawn did not match the picture beside it. Held to a uniform field, whose color at every place is
arithmetic, on the surface and on the key (`FromAboveTheScaleIsAKeyToTheColors`). A plane with no
range has nothing to key and says so (`scaleDrawn: false`).

**The scale is left out where it cannot be read, and the outcome says so.** In a small picture the labels' room is reserved in pixels and fitted
until the frame stops moving (it used to be reserved once, in millimeters at the first framing's
scale, which the refit then shrank under the labels); if the labels would take more than half the
surface's size, or still not sit inside the picture, the scale is left off and the surface is drawn
at full size - at 200 by 150 pixels the einzel lens is drawn without it, at 320 by 200 with it. The
picture is then exactly the one `--no-scale` draws.

**Potential or potential energy.** `--height energy` draws q·phi for the model's ion, in
electronvolts: a positive ion's hills are a negative ion's valleys, so for a negative ion the
picture is the potential upside down, and a ball rolling on it goes where the ion goes. A model with
several species uses the first and says so (`render.first-species`).

**A driven field is drawn at an instant, or as its cycle mean.** At `--at-us` the surface is the
field at that instant, stated on the picture (`t=... µs` above the bar) and in the outcome; with
neither flag it is t = 0 and `render.field-at-instant` says so, because the top of an RF cycle is a
field no instrument holds. **`--cycle-mean` draws the DC part**, which is what a
"Z trapping" picture needs: a trap's RF is hundreds of volts and its axial DC a few, so any instant
shows the RF. It is the potential averaged over one period of the fastest drive, held at the
operating point `--at-us` for a sequenced or ramped model, and it is taken in closed form where it
can be - a solved field's potential is linear in its channel weights, so the mean is each channel's
pattern times its weight's own cycle mean (`ITimeVaryingField.CycleMeanPotentialAt`, the machinery
the diffusive mode's pseudopotential already uses). For a sinusoidal drive that is exactly the
part that does not oscillate. Two limits, both stated by `render.cycle-mean` on every such picture:
a rectangular wave's mean is not zero (it is `2*duty - 1` of its amplitude, and it is included,
which is right - it is DC); and a field carrying two frequencies is averaged over the faster one's
period, so the slower drive's contribution is not its cycle mean unless its amplitude is zero. A
drive at zero amplitude is not a second frequency: `linear-ion-trap-3d` declares its
resonance-excitation drive at zero amplitude, so its field oscillates at the RF alone,
`render.cycle-mean` is Provenance on its picture, and the mean is exact.

**A field with no drive has no cycle mean, and `--cycle-mean` is refused for it** - located at
`/surface/cycle-mean`, exit 1, with what to do instead. That is a static model, and also a
sequenced one whose state at the chosen instant is static (`sequenced-extraction`,
`sequenced-uniform`): it varies with time and has no period to average over there. **The window
and whether there is one frequency are asked of the field held at the operating point**
(`FieldProbe.CycleMeanWindowSecondsAt`, `MonochromaticAt`), which is the field the mean is taken
on. A sequence that is not held has no one state to take a spectrum of and says so, and read
unheld that put "this field carries more than one frequency" on every sequenced model driven at
one. The second used to dereference the absent window and
exit 6, after sampling the instantaneous field under the mean's name; the first accepted the flag
and ignored it. Refused rather than drawn as the instant with a warning, because the caption and
the outcome would otherwise say "cycle mean" over a picture that is not one. **An instant must be one
the field can be drawn at**: a negative one is refused, as `probe` and now `render section` refuse it
(a model's clock starts at zero, and a sequence would answer with its first phase under a time it
never reaches), and so is one so late that neighboring doubles there are more than a thousandth of
the fastest drive period apart (`FieldInstants.CheckResolution`, shared with `probe` and `render
section`, which checks the instant it draws at whether it came from `--at-us` or the spec's
`atSeconds`) - at
1e300 us on a 1 MHz drive the phase drawn was whichever the rounding gave, under a 300-digit
caption. The caption is compact at any size (`t=15 ms`, `t=1e+294 s`), and **on a driven field
it names the phase drawn**: the instant is written to a thousandth of the fastest drive period -
the same fraction an instant must be placeable to - and then shortened, so `--at-us 100` and
`--at-us 100.25` on a 1 MHz drive are `t=100 µs` and `t=100.25 µs`. At three figures both were
`t=100 µs`, over surfaces a quarter of a cycle apart. **The scale stands clear of the surface in
every view**: it is set out from the leftmost base corner along whichever base axis shows on
screen (from the front the across axis points at the viewer, and a gap along it was no pixels),
and of two corners equally far left the choice no longer hangs on the last bit of a cosine.
**`--at-us` on a static
field is the other way round**: the picture is right at every instant, so it is drawn and
`render.instant-ignored` (advisory) says the flag changed nothing - which is also what lets one
command line be used across static and driven models.

**The CSV is RFC 4180.** A conductor's label is whatever the model's author wrote, so one holding a
comma, a quote or a line break is quoted, and a warning that runs over several lines stays inside
`#` comment lines above the table. The file is in the outcome (`csv`), on the terminal beside the
picture, and announced by `--dry-run`; it used to be written and mentioned nowhere. **The two must
be different files**, refused before anything is sampled: `--out a.png --csv a.png` wrote the table
over the picture and exited 0.

**A conductor's name is text, not a keyword.** The PNG lists each plateau as `Plateau 1`,
`Plateau 2`, ... with the label and its potential in the chunk's text, which is UTF-8 of any
length. The label used to be the keyword, and a PNG keyword is at most 79 characters of printable
Latin-1 - so a conductor called `électrode` or `plate µ1`, or given a long name, made a valid model
an internal error with no picture.

**A range that is rounding is drawn flat.** The automatic scale stretches the range on the plane to
`--relief` of the longer side, and a plane through a field-free drift has a "range" that is the
last bits of the solve: the planar mirror pair's `yz` plane spans 7.9e-15 V and was drawn at
1.3e15 mm per volt. Below `SurfaceCommand.NoiseFloor`, 1e-9 of the potentials the model deals in (an analytic element's declared ones included: an ideal
quadrupole's DC plus drive, a half-space's cap, a bounded uniform field across its region) -
the largest of what any electrode holds, the ion's acceleration potential and the largest value on
the plane - the scale is the one that floor would get, the surface is flat, and
`render.surface-flat` says so with both numbers. An explicit `--height-mm-per-v` is honored as
given.

**One read of the model (PRJ-3).** `Execute` reads the document once and builds the field from that
text; the hash in the outcome and in the PNG is `FieldProbe.ModelHash`, of the same text. It used to
hash its own read and then let the probe read again, so an edit between the two named one revision
beside a surface of another.

**Composed in the command layer, rasterized in `Einzel.Render`**, the split `render still` makes:
the mesh, its colors, the plateaus, the edge curtains, the camera and the scale are
`SurfaceCommand.Compose` and its neighbors, and `Rasterizer` is handed triangles and lines. Two
small capabilities were added to the rasterizer for it, both general: a mesh may carry a color per
vertex, interpolated across each triangle, and a layer may carry a depth bias, so a wire mesh lying
on its own surface survives the depth test against it while lines on the far side of a hill are
hidden. **The bias is two pixels' worth of depth** (`SurfaceCommand.MeshDepthBias`, set once the
frame is settled): a line lies on the surface's own triangle edges, so all the bias has to cover is
the line's width on a slope. It was a fixed 4e-3 of clip depth, which is a fraction of the scene's
depth - about six pixels in the iso view, two millimeters on a 600 mm box, and hundreds of pixels
looking along a long one - enough to draw the mesh on the far side of a thin ridge through it.
**That is checked by arithmetic, not by pixels**: the test recomputes the bias in pixels from the
framing for four scenes. A pixel test was tried on a 600 by 80 mm box with a 12 mm ridge at
100 V and does not discriminate cleanly - the old bias drew 3 to 10 percent more mesh-colored
pixels than the new, with no region where one shows a line the other hides - so it is not claimed.
The mesh is one polyline per mesh line, broken only where a segment is left out, each segment
with its own color (`PictureLine.SegmentColors`); a test rasterizes it against the same mesh as one
line per segment and asserts the pixels identical. The surface has its own camera (`SurfaceCommand.Views`) and its own softer light: the
viewport's quarter of ambient light painted dark bands across every slope that faced sideways to
the lamp, which read as a feature of the potential. The stroke font gained the letters the scale
needs (`V`, `eV`, signs, `t=`, `s`, `cycle mean`). `--csv` writes the sampled grid, one row per node
with the conductor named, so a number read off the picture can be read off the data instead.

**What drawing it found.** The shared `Framing` with a positive elevation puts the camera
*below* the plane - a point higher in y is farther from it. For closed conductors in the viewport
that is invisible; for a height field it hid every hill behind the surface and showed the pits as
plateaus, which is how it was noticed. The surface's views use a negative elevation. The
viewport's `iso` and `top` had the positive one, and looked up at every instrument from
underneath until 2026-12-22: of a roof over a floor, `top` drew the floor. Both look down now
(`NamedViewTests`).

**In the window it is the Surface tab** ([The shell](shell.md)), which shows this command's own drawing and
turns it with the mouse. `--camera az,el` looks from any angle; the named views are four of them.

**Not built.** Arbitrary planes: only the three coordinate planes, at an offset, though a cut of the
viewport's picture may be tilted.

### The ions, running over it

`--ions` flies the model's ions and draws each as a line on the surface: at every point of its flight, the
place on the surface above the point of the plane it is over. An ion climbing the einzel lens's hill and coming down the
other side is the picture SIMION users know.

![An ion running over the einzel lens's hill](figures/gallery-surface-ions.png)

*`einzel-lens`, one ion launched 1 mm off the axis:*
`einzel render surface einzel-lens.json --ions --box-mm=14,-10,82,10`. It climbs to the saddle between the 500 V
walls, slowed from 1 keV, and comes down the far side nearer the axis than it went up.

- **The line lies on the surface that is drawn**, not at the potential the ion had. It is laid on the same
  triangles the surface is made of, so it neither floats over a coarse mesh nor sinks into it.
- **So its height is the surface's, not the ion's**, and the two differ for an ion that flies beside the plane.
  How far it flies from the plane is `ionsOffPlaneMm`. The ions' own potential is read from the field all along the lines
  drawn, not only at the points a flight was recorded at, which may be farther apart than a small `--box-mm` is wide, and
  the most it differs from the height drawn is `ionsHeightGap`. The field is read on the plane under the ion as well, which tells
  the two causes apart: past a twentieth of the drawn range, `render.ions-off-plane` is the field changing between the
  plane and the ion, and `render.ions-over-coarse-surface` is a surface of too few samples. The `einzel-lens` template at 31 samples
  is 31 V wrong under an ion that never leaves the plane. Distance alone would not do: an ion that crosses 200 mm of a quadrupole along its
  axis leaves the xy plane far behind and meets the same potential all the way.
- **In a driven field the hills move while the ion flies**, and the surface is one instant or the mean.
  `render.ions-over-one-instant` says so on every such picture.
- **A black line over a conductor's plateau is pale.** The ion passes in front of the metal or behind it, or it ended there.
- **At most 100 are drawn**, since two thousand flights of one beam are a black wedge. Each species of a mixture has its
  share of them, taken evenly, and at least one: ten ions of a trace among five thousand would otherwise fall
  between two that are taken, and a picture without them says that they are not there. So has each way the ions of a species
  ended, for the same reason: two lost of five thousand are there to be seen. Of more than 100 such kinds the species come first, with at least one ion of each way that any ended, and of more than 100 species, one ion of each of 100 is drawn.
- **`--color-ions mz` or `fate` gives a line the color its flight has in the viewport** (`FlightColors`), and the key, which is printed
  and written into the file, is the viewport's, less the colors that are not on this picture. Its counts are of all the ions flown.
  Energy is not offered: the height the line is at already says it.
- **A colored line has a white edge.** The surface is painted too: the dark red of a lost ion is close to the red of the mesh on a
  positive hill, and the dark end of the mass colors vanishes on metal. With the edge its color is the same everywhere, so over metal it is not made paler. The edges are all under the colors, whichever is
  nearer (`RasterLayer.Rank`). Compared by depth, on a slope the edge of one line is nearer than the line beside it, and a bundle
  going up a hill came out white, all of it in the view from the top.
- **The colors lie over each other in one order, the rarest on top.** Ions of any mass follow one path through a static field, so species
  from one source are lines in one place, and rounding made them one line dotted in all their colors. The rarest is the one a common color
  would hide. A color with less than a tenth of its course clear of those over it is named by `render.ion-colors-overlap`.
- **A line is over the mesh wherever the two meet**, along its whole length for an ion that flies down a line of the mesh, as one
  on the axis of a lens does. Both are marks on one surface with a depth bias, the ion's twice the mesh's, and the
  rasterizer shows the one nearer after its bias. Compared by their own equal depths, rounding chose sample by sample and the
  ion's line was dotted (`TheMoreBiasedOfTwoMarksInOnePlaceIsSeen`).
- A model that computes a density has no flights, and none are drawn (`render.no-trajectories`).

`SurfaceIonsTests`.

## `render plot` - a graph of what was stored

```
einzel render plot <model.json | stored.json> [--of arrivals|landing|scan|spread] [--bins N] [--format svg|pdf]
                   [--out file] [--csv file] [--width-mm N] [--project dir] [--dry-run] [--json]
```

A run ends in one number and an interval, and the first question about a peak is what shape it is.
Given a model, this draws the last run the project stored; given a file under `results/`, that run
or scan.

- **`arrivals`**: how many ions arrived when. A cloud's are counted into bins, one outline for each
  detector that counts ions and, in a run of several species, for each species. A collector drawn as
  several electrodes is one detector: `dynodeLeft-1a` and the ten others are one peak (`collectorOf`
  in the result says which piece is whose, and a run stored before it did is drawn by piece). How many bins is
  worked out from the spread of the times (Freedman and Diaconis), between 5 and 100. A run that
  steps a density has no ions to count and is drawn as a rate, in ions per unit of time.
- **`landing`**: where each counted ion ended, seen along the direction the landing places vary least
  in, which the plot names ("seen along y"). On a flat detector that is straight at it.
- **`scan`**: the curve a scan found, with the value at the model's own setting as a dashed line.
  **A point that gave no value is a cross on the axis and a break in the line**, with its reason in
  `--json`, the table and the window's pointer: on a stability scan the break is the answer. A search for the best, or for an
  edge, is this too: the places it tried make the curve, with the best marked, or a dashed line at the value crossed and
  an upright one at the edge. A search over several settings is drawn try by try, with the best so far.
- **A scan of two parameters** is drawn as a map: a cell for each pair, reaching half way to its neighbors (by ratio on an axis spaced so), filled from pale to
  dark blue by the figure, with the key at the right. A pair that gave nothing is left as paper and crossed out. The scale is one hue because the figure has an
  order and no middle, and blue because the crosses are the brown the field-strength scale ends in. `--csv` writes it as `x,y,value`.
- **`spread`**: how a figure is spread over the instruments a tolerance sweep built, counted into bins, with an upright line at the
  instrument built exactly and what each tolerance does alone in the notes.

**It computes nothing a run did not.** The points are the stored ones, so a plot and the numbers
beside it cannot disagree, and a run without a cloud is refused with what would give it one. The
times of a narrow packet are counted from a round time just before it, which the axis names:
twenty nanoseconds of width on an axis of eight microseconds is a row of labels that differ in
the sixth figure.

**What qualifies the run is written on the plot**, by code, under its title; a plot of a model
edited since carries `plot.model-changed`. `--csv` writes the plotted values and the warnings in
full.

**A density's arrivals are a file now.** A sequenced run has written its spectrum to
`<name>.arrivals.csv` since the TIMS work, and one with no sequence threw it away and kept the mean
and the spread. Both write it, and the manifest vouches for it. A row is the ions handed over in
one time step, stamped at the step's end; the plot spreads them over the step, so its curve has
its mean half a step before the run's (0.456 us on the corpus drift tube, whose step is 0.911).

**One layout, drawn twice.** `PlotDrawing` in `Einzel.Commands` decides the ticks, the ranges, the
colors and every label's place, and hands out outlines and words. The SVG and PDF writers draw that,
and so does the window, for the reason the viewport's picture is composed there: two layouts would
come to disagree about the same data. Tested in `PlotTests` against the stored documents, counted
again by other means.

## Not built

- **Filled density bands, and a color scale.** Contour lines carry the levels in the
  provenance; a filled and keyed plot would carry them on the page.
- **Text in a raster beyond the ruler's.** The line font spells lengths, units and axis
  letters; RND-11's `QUALIFIED` line needs the alphabet. See above.
Also not built for animations: **geometry that moves**. A stage may change what an
electrode holds and not where it is, which is a rule the sequencer already enforces, so
the conductors are the same on every frame by construction. That is correct rather than
a limitation — but a mechanism with a moving part is not expressible at all, in the model
format or here.
