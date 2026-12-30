# The shell

Avalonia, plain `net10.0` with an OpenGL viewport, and §16's eleven views. **Ten exist**:
the model tree, the journal, the 3-D viewport, results by accuracy class, the regime
inspector, the sequence editor, the ions played along their paths, the project view, the extension manager, and the update
notice, which arrived with `Einzel.Update`. It runs where the engine runs - the test CI
builds and runs it on Windows and Linux; macOS is supported by the toolkit and not covered
by those tests, so treat it as untested. Parameters are edited through the session journal
and can be undone, the viewport orbits, pans and zooms with a ruler in the corner, and
Journal, Results, Gas check (the regime inspector), Sequence, Project and Extensions are tabs beside it.

**There was a second shell, on WPF, and it is gone.** The WPF one came first and was
Windows-only; `Einzel.Shell` was written beside it on Avalonia, carried every view across,
and the WPF project was deleted once nothing was left that only it had. Much of this page
was written about that shell, because the decisions it records - the level-set extraction,
the two color ramps, RND-8 on the face of the viewport, the camera - are the ones the
current shell inherited or deliberately reversed. Where a section is about the WPF window
it says so. [How the shell came to be on Avalonia](#how-the-shell-came-to-be-on-avalonia)
is the port itself.

**UI-1 is the whole design.** The shell owns layout, input, the interactive viewport and
the update check. It owns no physics, no validation rules, no file format knowledge and
no render output. **Amendment 25** adds the constructive half: every shell action must be
*expressible* as a CLI invocation and journaled as one — so a capability with no command
spelling cannot be added to the window, and a person's session hands over to an agent in
the same vocabulary.

That is not decoration. It has now twice meant a window feature could not be built until
a command existed:

| The view | The command it needed | Why the window could not just do it |
| --- | --- | --- |
| Model tree | `OutlineCommand` | A window that parsed the model to build a tree would grow its own idea of what a model is, and the two would come to disagree |
| 3D viewport | `ViewportCommand` | A viewport that integrated its own trajectories would be a second transport implementation |
| Results by class | `ResultsCommand`, and `AccuracyClass` on the registry | Which of §12's families a figure belongs to is the engine's taxonomy; a window sorting them itself would be a second copy of §12 |
| Regime inspector | `RegimeDiagnostics.MeasureAt` and `RegimeCommand` | Where a regime boundary lies is spec figure 4's, and the numbers had only ever been computed at the worst point in the gas |
| Sequence editor | `SequenceCommand` | Which phases exist and what each holds is compiled from the document; a window reading `stages` itself would be parsing the format |
| Extension manager | `ExtensionCommand.List` | Which extensions are installed, what each declares and what the sandbox does not enforce are the runner's own answers; a window walking `extensions/` itself would be a second reader of the manifest format |

The same argument, arriving five times — and each time the command layer gained the
capability rather than the window keeping it, so an agent is better off for a window having
been built. The one to watch is the in-process path
acquiring an argument the command form has no spelling for; that is the moment the
amendment is being broken, and it will look like a convenience at the time.

## Invariant 1, and the bet it was keeping open

Architecture invariant 1 says nothing below the shell may reference it and every assembly
above it builds and runs on Linux. Two tests enforce it, both running on Linux:
`NothingBelowTheShellReferencesIt` and `TheShellReachesThePlatformThroughTheCommandLayer`.

**The second had to check two different things, and the difference cost a mutation.**
`GetReferencedAssemblies` reports what the *compiler emitted* — what the code actually
uses — so adding a `ProjectReference` to the whole transport engine left no trace in the
metadata and the test passed. UI-1 is about what the shell may reach *for*, not what it
has reached for so far, so the project file is parsed too.

**That invariant is what made the WPF shell cheap to replace**, and the replacement is
what shows it was being kept rather than merely asserted: no capability was trapped in the
old window, because every one of them was already a command. The shell is now the only
project in the solution that references a UI toolkit, and it targets plain `net10.0`, so
there is no longer a `-windows` target anywhere here.

`Einzel.Shell.Tests` targets plain `net10.0` and runs on both CI runners. The WPF shell's
tests targeted `net10.0-windows`, and a solution-wide `dotnet test` walked past them on
Linux - so what they checked was checked on one platform, which for a cross-platform claim
is nobody checking it. There is now no skipped test project in the solution.

## Globalization: the one build setting the shell reverses

`Directory.Build.props` sets `InvariantGlobalization` for everything. The shell reverses
it, because **text layout and number entry in a window are locale-facing**: the window has
to lay out text in the user's own script and show them a number the way their desktop
writes one.

The WPF shell reversed the same setting for a blunter reason, and it is worth keeping
because it is the kind that is found at run time rather than at build time: **WPF cannot
run under it at all** - the font cache constructs `new CultureInfo("en")` while measuring
the first line of text, which throws, and the window dies before it is shown, a
`TypeInitializationException` out of `MS.Internal.FontCache.MajorLanguages`.

What that setting was protecting is unaffected. Its stated purpose is that number and
date formatting must not vary with the host locale, because that would leak into CLI
output (CLI-5) and into golden-file comparisons — and the way this codebase achieves that
is by passing `CultureInfo.InvariantCulture` explicitly at every formatting and parsing
site. The build flag was the belt to those braces, and the braces are what hold.

**The parse is the one that matters.** A person typing a value into the model tree is
parsed invariantly whatever their locale, because the file they are editing is invariant.
`1,5` is refused rather than quietly read as fifteen.

## The model tree

`einzel outline` returns the declared parameter surface: value or expression, unit,
bounds, description, what each resolves to in SI, and whether it is editable. All of it
was already declared, which is the pleasing part — LIB-1 gave parameters units and bounds
so a *study* could perturb them, and those turn out to be exactly what a person editing
one needs to see.

**Every edit goes through the shared journal, not to the file**, so a change made in the
window is undoable by an agent connected to the same session and vice versa (MCP-1,
GRD-9). Writing the file directly would be the shortest spelling and would silently make
the session one-sided.

**Delivering it reversed a guard.** `SessionJournal` refused any edit that did not
validate. Live validation makes that untenable: a person typing 500 into a parameter
bounded at 50 must see the tree standing with the complaint against it, and refusing every
invalid document forbids any edit *sequence* that passes through one — widening a bound
and then setting a value beyond the old bound works in one order and is refused in the
other. Narrowed to refusing what does not *parse*, which is taint-never-block applied to
input. What that cost is in `lessons.md`: narrowing a guard without asking what each of
its callers will be told afterwards is how evidence gets dropped at a seam, and the MCP
server was the caller that stopped being told.

## The 3D viewport

§16: geometry, electrode potentials by color, equipotential surfaces or slices,
trajectory bundles colored by energy, m/z or fate, and density clouds rather than
trajectories for diffusive regions. **All of that is built.**

The window draws the instrument, the field on its section plane, and the ions, each on a
color scale anchored once across everything shown. Layers can be turned off individually,
and the electrodes are semi-transparent by default — the whole reason to look at metal and
an ion together is to see where the ion goes relative to the metal, and an opaque rod in
front of the axis makes that the one thing the picture cannot show.

### Helix Toolkit, and what taking it knowingly cost — the WPF shell

**History: the current viewport is ours and has no third-party 3-D dependency at all.**
This is kept because the bet was taken deliberately, written down, and then called in.

r06 names Helix Toolkit on its DirectX 11 path, with the reason that plain WPF Media3D
cannot render 10⁴ trajectories interactively. Two things r06 could not know, both found
by checking rather than assuming (§20 asks for exactly that):

- **The 2.x line contemporaneous with r06 is .NET Framework-only** and restores on net10
  only through the NU1701 compatibility shim. **3.1.2** has real `net8.0-windows` targets
  and restores clean with no fallback.
- **Every Helix DirectX package depends on SharpDX, archived since December 2020.** That
  is a dependency on an unmaintained project, taken with open eyes.

It is taken because **§17 makes this path screen tuning, not an artifact**. The
publication figure comes from `Einzel.Render` — vector, headless, no third-party
dependency — so the archived library is confined to a window, and its failure mode is that
the window stops working, not that a figure cannot be produced. LIC-1 is verified rather
than assumed: MIT from the embedded license file, and the transitive closure is MIT
throughout.

**The failure mode it was being insured against never arrived, and the dependency left by
another route.** Avalonia is a 2-D toolkit, so when the shell moved the viewport had to be
written rather than configured - and what that bought, beyond running on Linux, is that the
unmaintained library went out of the dependency graph entirely. It is recorded in SPEC.md
as Amendment 26 and closed by Amendment 53.

### A conductor is the zero level set of its own signed distance

The same argument `Contours` makes for a vector section, one dimension up: an electrode
outline is the zero set of its signed distance, so one routine draws every conductor there
is and a shape added to the model format needs no change here (architecture invariant 2).
Drawing from the declared primitives instead — a box as a box, a cylinder as a cylinder —
would be shorter today and would need a new case for the fourth shape.

**What differs between symmetries is not the shape but what the solve claims about the
third dimension**, and getting that wrong would be wrong rather than merely ugly:

| The solve says | So the conductor is | Because |
| --- | --- | --- |
| a cross-section (translational) | an **extruded prism**, uncapped, as far as the ions reach and to a detector that faces along the axis, and never less than a quarter of the section's height, with the outline of each open end as a line | the geometry repeats along z, so the electrode extends past anything drawn — capping it would draw an end the model does not have. The invariant axis is the one the beam travels along, so a quadrupole's rods run the length of the flight; using the transverse span instead made them 32 mm of a 200 mm instrument and put them in the corner of the picture |
| an axisymmetric half-plane | a **solid of revolution** | the half-plane is not a picture of the geometry, it is a geometry that repeats all the way round: a rectangle there is a tube in space. A domain reaching below the axis needs no guard here — `ModelValidator` refuses one, and a second weaker copy of that rule would read as though the case existed |
| a volume | a **surface extraction** | nothing is claimed, so nothing can be assumed |

**Where the prism stops is a drawing convention and the figure says so** — `render.extruded-depth`
names the depth and calls it what it is (GRD-12). A convention that is not stated is
indistinguishable from a dimension of the instrument.

**Surface nets rather than marching cubes** for the volume case: one vertex per cell at the
mean of that cell's edge crossings, one quad per sign-changing lattice edge. Watertight by
construction, no 256-case table, and a vertex that sits where the surface is rather than on
a cell edge. What it gives up is sharpness at a true crease — a box corner is rounded by
about a cell — and §17 is explicit that this path is screen tuning rather than an artifact,
so a rounded corner costs nothing that leaves Einzel.

Checked against closed forms the code had no part in:

| | |
| --- | --- |
| A sphere's volume at 24 / 48 / 96 cells | **0.99038 / 0.99760 / 0.99940**, improving under refinement |
| Its area, likewise | 0.99484 / 0.99870 / 0.99968 |
| Edges shared by exactly two triangles | **all 11,970** |
| Worst normal against the true outward radius | **1.000000** |
| A revolved tube against Pappus, 16 / 64 / 256 facets | 0.97450 / 0.99839 / **0.99990**, inscribed so approaching from below |

**Orientation comes from the field, not from the winding.** Every producer emits triangles
in whatever order falls out, and one pass then sets each normal to the gradient of the same
signed distance that defined the surface and flips any triangle that disagrees. That is
exact and needs no reasoning about which way a marching-squares run happens to run — which
is worth having, because the segments `Contours` emits are deliberately undirected. A sign
error there gives a shape lit from the inside, which looks like a hole.

### Two defects the geometry found

**A 1 mm plate vanished.** Extracting over the whole solve domain at 48 cells makes a cell
1.25 mm across, and a plate thinner than that falls between lattice planes: the
three-dimensional example produced **no conductors at all**, silently. The extraction now
runs over the electrode's own bounding box, which is both correct and much cheaper — and
the box is asked of the electrode rather than switched on its shape, because that switch is
exactly what invariant 2 forbids. `CompiledElectrode3D.Bounds` sits beside `Center` and
`CharacteristicSize`, in the one file that already owns the shape cases.

**A closed outline was revolved and extruded open, and this paragraph is why.** It used to
say that a closed run from `Contours` repeats its first point at the end, so a prism built
from one needs the duplicate welded out. It never repeated it: the joiner drops the repeat
and sets `Run.Closed`, while `Surfaces.Revolve` and `Extrude` decided closure by looking for
the repeat. So every closed outline the viewport drew lost its closing segment — a slit one
sample wide down a prism, a band one sample wide missing from a ring — from the day it drew
conductors. The closed-form checks in the table above passed because their profiles were
built by hand, with the repeat. A traced run now goes through overloads taking the
`Contours.Run`, which read its own flag: a traced tube had 96 open edges and has none, and
encloses the Pappus volume of its own traced polygon exactly. The density shells went through
the same path and are fixed with it. `docs/lessons.md`, "A fixture built from a comment
tests the comment".

### A face on the domain's edge was not drawn

**The einzel lens was drawn as three thin sleeves with flanges.** Each of its tubes is a
rectangle from the bore at 5 mm to the domain's outer radius at 12 mm, and the entrance and
exit also reach the domain's two ends. A conductor is traced over its solve's domain, and
marching squares counts a sample equal to the level as inside — so a face lying on the last
row of samples, with nothing sampled past it, had no crossing to find. The outline stayed open
there, revolved into the bore and an annulus at each gap, and a 7 mm wall read as a thin tube
with a flange at either end. The mesh's largest radius was 12 mm either way, because the
annuli reach it; what was missing was the wall between.

**Traced as the solve holds it.** `HeldConductor` (in `Einzel.Render`, so the vector section
uses the same rule) clips each electrode to the domain at every edge that is not a mirror —
the larger of its signed distance and the distance outside the domain, which is an
intersection and has the edge as a face — inset a millionth of a sample step so the row on
the edge counts as outside. Three properties, each tested:

- **A mirror ends nothing.** By symmetry a conductor continues across a Neumann edge, so a face
  there would be a face the instrument does not have. Which edges are mirrors is asked of
  `GeometryBuilder.IsMirror`, the function the mask is built from, so the axis of an
  axisymmetric solve is one whatever the document says.
- **A conductor clear of every clipped edge is traced exactly as before**, to the bit: near its
  surface the electrode is nearer than any edge. 0 of 361,501 samples differ.
- **A sheet is traced as declared.** The planar mirror pair's end cap is a rectangle of no
  thickness lying in the grounded edge; clipped and inset it holds nothing and would vanish.
  Clipping only ever closes an interior, so a conductor with no sample inside it falls back to
  its declared distance, and the cap is drawn exactly as it was.

A conductor carried *past* a grounded edge — which is what `mesh.node-on-shared-face` advises —
is drawn ending at the edge, where the solve ends it, rather than at a declared extent nothing
computed. **Padding the sample grid past the domain was the obvious fix and the wrong one**: it
would draw that declared extent, and it would wrap the mirror pair's cap, which is zero on the
edge and positive on both sides of it, in a second copy of itself.

On the shipped lens each tube now has its outer wall along its whole length and the end
annuli at x = 0 and 166 mm, and encloses **0.99755 / 0.99847 / 0.99882** of the inscribed
Pappus volume — under one by the cell marching squares cuts from each corner, wherever the
corner is. A cross-section's prism is still uncapped. Volume solves were never affected: each
conductor is extracted over its own padded bounding box, and no shipped volume template
declares a conductor past its domain.

### The field is drawn as equipotentials on a slice

§16 offers "equipotential surfaces or slices" and the slice is the half a reader can see
*through*. A nest of closed surfaces hides everything inside the outermost one, including
the trajectories the viewport exists to show.

**Asked at an instant explicitly.** A driven field implements the time-free interface too
and answers at t = 0 through it without failing — which is how a section, a solve report, a
summed field and a diffusive run have each ended up describing an arbitrary moment of an RF
cycle. Zero is still the instant drawn; what differs is that it is chosen.

**The lines are spread over what the field reaches on that plane**, in twelve even steps. Two
things had put lines where there is no field. The range was taken from the readings as they came,
and a cell or so inside metal the interpolant carries the outside field on past what anything
holds: 778 V at the top of the C-trap, whose rods hold 500, and 1,401 V in the TIMS tunnel, whose
rings hold 60 and whose RF is an analytic element. And it ran out to every electrode's potential,
where the C-trap's negative rods are above and below the plane. So the C-trap drew seven lines of
twelve, two of them fragments inside its rods. A reading now counts only for what the electrodes
can give at that point (`FieldProbe.HeldToApplied`, the bound `einzel render surface` uses), and
the levels run over the plane's own range. Every shipped template with electrodes draws all
twelve. `render section`, `render animation` and a cutting plane take their ranges the same way.

**Never closer together than a thirteenth of the highest potential in the picture**, or of the whole
range where that is less, as it is for an instrument floated to a kilovolt with no ground in it. Across the
middle of the einzel lens the plane is inside the 500 V tube and varies by under a volt; twelve
lines over that would draw a field where there is next to none. There the levels are whole steps from
ground, and that plane has no line.

**Not bounded: a model with an analytic field.** Nothing says how high one can go, so only a
reading inside metal is corrected. Between the TIMS tunnel's rings, outside its bore, the analytic RF
goes on growing to 1,379 V, and the lines are spread over that, few of them in the bore. That is the
field the model declares there.

### A potential scale that bends where the electrodes do

**Twelve levels spaced evenly across the potential range draw nothing of a low-voltage
structure beside a kilovolt one.** The three-section linear ion trap holds 257 V of RF next to
conversion dynodes at -15 kV, so its levels were 2.6 kV apart, none fell inside the trap, and
the picture showed the detectors' field and not the instrument's. The rods were drawn a
hundredth of the way from ground's white. Found by trying to use the template as the example of a
user guide (`docs/guide-linear-ion-trap.md`).

**Where the drawn electrodes fall into groups more than a decade apart** (`Shading.Knee`: their
distinct nonzero peak potentials sorted, the widest ratio between neighbors past a factor of
ten), two things change:

- **Colors use an arcsinh scale.** A value `V` sits at `asinh(V / knee) / asinh(span / knee)` of
  the way from ground to an end, with the knee a tenth of the potential just below the gap. That
  is linear within a few knees of ground and logarithmic beyond, and odd, so ground stays the
  neutral color and a rod pair in antiphase stays a pair of opposite colors. Field lines,
  electrodes and their outlines are all colored on it, so a line and an electrode at one
  potential are still one color, and **the legend says so** under each potential row ("arcsinh
  scale: linear within about ±26 V, logarithmic beyond").
- **The lower group gets lines of its own.** The twelve evenly spaced levels stay where they
  were, and three more either side of ground are added inside the lower group, at a quarter, a
  half and three quarters of its top (`ViewportCommand.LevelValues`). On the trap: ±65, ±130 and
  ±195 V among the rods, beside the twelve 2.6 kV apart around the dynodes.

**The first version respaced the twelve levels on the arcsinh scale instead, and that was
wrong.** It drew the trap, and on the Astral analyzer - whose ion-foil stripes hold a few volts
beside kilovolt mirrors, a knee of 2.2 V - it spent the lines on the mirrors' fringe in the drift
region and left the mirrors' own focusing field with three. Which group a picture is about is not
something the potentials say, so both are drawn. Found by rendering the Astral before and after,
which is the comparison to make before changing a picture every model shares.

The knee is read from the drawn conductors by `ViewportOutcome.PotentialKneeVolts` every time,
never stored, so the levels and the colors cannot be on two scales. **The widest gap rather than
the smallest potential**, because a graded ring stack (a funnel, a mobility tunnel) has rings at
fractions of a volt beside rings at tens of volts in a continuous chain, with no gap anywhere,
and is drawn as it always was. **A model whose electrodes lie within a decade of each other is
drawn exactly as before** - the linear color branch is the expression every picture used, asserted
to the bit, and its levels the evenly spaced ones. Which shipped models bend is in the changelog archive.

### One line geometry for the whole bundle

§16's reason for requiring a DirectX path is 10⁴ trajectories drawn interactively, and 10⁴
scene nodes is what makes that impossible. Every path goes into one vertex buffer with its
own per-vertex colors, and the scene holds a single `LineGeometryModel3D`.

### Two color scales, and the potential one is centered on ground

§16 asks for bundles colored by energy and electrodes colored by potential. Those are
different kinds of quantity and get different ramps.

**Energy is sequential and gets viridis** — a floor at zero and no special interior value.

**But a sequential ramp drawn as thin lines is illegible on any single ground, and that is
worth knowing.** Viridis spans dark to light by construction, so it passes through
*whatever* the background is: measured across grounds from `#101010` to `#D0D0D0`, the worst
contrast anywhere on the ramp never rises above **1.25**. Lightening the viewport does not
fix it, and neither does truncating — skipping the darkest 60% still only reaches 2.83,
because the whole lower half of the ramp is dark. The ions it hides are the slow ones at a
turning point, which are the interesting ones.

**What works is lifting the ramp off the ground and then putting the ground as far below it
as it will go.** Blending toward white by an amount that falls to zero at the bright end
keeps the hue progression, the ordering and the top color exactly. **0.44 is where the two
requirements meet**: lifting further breaks monotone lightness — the lifted floor rises
above the mid-ramp and the scale dips in the middle — which is the property the ramp was
chosen for. Jointly optimized with the ground, the worst contrast anywhere becomes **4.70 on
the energy scale and 6.77 on the potential one, against 1.01 and 2.49 before**, and a test
asserts both stay above 3.

The instinct was to *lighten* the background, and the measurement says the opposite.

**Potential is signed and gets a diverging ramp, symmetric about zero.** Stretching a ramp
across the observed range puts the neutral color at the arithmetic middle, which for a lens
holding 0 V and 500 V is 250 V — a grounded tube would then be painted the same blue as a
genuinely negative one. Cool for negative, warm for positive, **and bright at both ends**:
the print-standard cool-warm ramp runs from a dark navy to a dark crimson and both sink into
a dark viewport, so the ends of the scale — the electrodes doing the most — become the
hardest things to see. The figure on paper is drawn by `Einzel.Render` and does not use this. Ground is the value a reader looks for first: it is where an ion feels
no force and what every other potential is measured against, so the neutral color has to
sit there. The legend shows the scale's own ends rather than the observed range, or it would
not describe the picture.

**An electrode is colored by the peak its drive reaches, not the DC it sits at.** A
quadrupole's rods hold zero volts of DC and all of their potential as drive, so coloring by
the DC alone paints a mass filter as a grounded box — the sixth appearance of one mistake,
guarded by a test this time.

### The color scale is anchored across the bundle, and that is why it lives in the command

§16 asks for bundles colored by energy. **A scale taken per path gives every ion the same
colors whatever its energy** — so two ions a kilovolt apart look identical and the picture
says they were the same. `ViewportOutcome` reports the range over everything drawn, once.

That is the same failure the animation's contour levels had in the other axis: anchored per
frame, a film of a packet spreading showed a packet doing nothing.

The discriminating test is not "the range is wider than the widest single path" — that
margin is 1.5e-5 on a packet launched from rest, and thin. What discriminates whatever the
magnitudes are is that **no single path owns both ends of the scale**: any per-path
anchoring reports some one path's own extremes, and fails.

A **degenerate range gives a color, not a division**. A packet whose ions all carry the
same energy is a monoenergetic beam in a field-free drift — the simplest model anyone
writes — and a scale that divided by a zero width would paint the whole bundle NaN. Half,
rather than either end, because there is no top or bottom of a scale with no width.

**Viridis, and the reason is not taste.** The ramp is part of how a quantity is read. A
rainbow — the default almost everywhere, and what a naive blue-to-red gives — has
non-monotone lightness, so it invents boundaries where the data is smooth and hides them
where it is not, and it collapses under the commonest color vision deficiencies. The test
asserts monotone luminance by the Rec. 709 weights over 65 samples, which is what stops
the ramp being "improved" into a rainbow later.

### RND-8 is on the face of the viewport

Above about 1e-2 mbar the model computes a density and no trajectories exist. Lines through
a funnel would depict something the model never computed — which is worse than drawing
nothing, because a picture is the artifact most likely to be shown with none of the
uncertainty apparatus attached.

**Asked of the transport mode, not of the pressure.** A viewport that decided from the
pressure would be re-deriving a decision `ITransportMode.ProducesTrajectories` already
owns, and the two would part company at the first model that declared them inconsistently.

And the reason is *stated where the picture would be*: an empty viewport and one whose ions
were all lost look identical, and only one of them is a statement about the physics.

**The warnings say it first when they say it at all.** `render.no-trajectories` is the
engine's own words; printing a second paraphrase above it reads as two separate problems.
The summary is the fallback for a bundle missing with nothing on the record — which
`ViewportCommand` does not currently produce, and that is exactly why the window must not
depend on its not doing so.

The field's own warnings ride out with the picture (GRD-2), because a bundle drawn through
a field that never converged looks exactly like one drawn through a field that did. This is
the seam this project has dropped evidence at six times.

### Adjusting the view

Rotate, pan and zoom have always worked and nothing said so. There is now a toolbar —
**Side, Top, Front, Iso, Fit** — plus the view cube, and layer toggles for the electrodes,
the field, the paths and the transparency.

**Named views matter more than the gestures for an instrument.** Ion optics is read as an
axial section and two transverse ones, and getting to one by dragging is approximate where a
button is exact. Front on the einzel lens gives the annulus down the bore with the section
plane edge-on; Side gives the three tubes with the equipotentials bunched in the gaps.

**It opens oblique, and that is chosen rather than fallen into.** The straight-on section is
how ion optics is usually drawn and is one click away — but it is also exactly the view in
which a ring and a rectangle look the same, so the first thing a person sees should be the
one that says the geometry is three-dimensional.

### Four things that were wrong first, all about the camera

**Perspective**, which is Helix's default. An ion-optics drawing is read for where things
are along the axis, and that is the one thing perspective distorts. Orthographic now.

**`ZoomExtents` fired before layout**, so the reflectron's 1.3 m flight ran off the right
edge: the control had been given a model but not yet measured, so the fit was to whatever
size it had before.

**The opening view was silently discarded.** Set in the constructor, it framed a scene with
nothing in it, and framing an empty scene leaves the camera wherever that left it — so every
model opened in the side view whatever was asked for. It is now set once, after the first
draw that has something in it.

**And never again after that**, because a redraw is what follows a parameter edit — yanking
the camera back each time would take the view away from the person watching the thing they
just changed.

**And then it was still overridden**, because the control installs its own camera when *it*
loads — so a view set from the window's `Loaded` handler was applied and then replaced, and
which view you got depended on how long the model took to solve: the lens opened oblique,
the trap from above. Fixed by *telling* the control rather than correcting it afterwards —
`Viewport3DX.DefaultCamera` is what it reaches for when it has none, so there is nothing to
race.

**And the fit ran before there was anything to fit to, twice over.** `ZoomExtents` is
computed from scene bounds the control establishes while rendering, so calling it in the
same breath as assigning a camera fits to the bounds it had before: on a quadrupole that
framed the 32 mm cross-section and ran the 420 mm of rod off both edges. Deferred a frame,
and with animation off so the camera the next line of code sees is the one on screen.

**The first named view after startup came out as the top view whichever button was
pressed.** `SetView` wrote look, position and up into the live camera one property at a
time, and each raises its own change notification, so the control saw a camera whose look and
up were momentarily inconsistent and re-derived one of them. A whole camera, assigned at
once, fixes it. Found by clicking the buttons through UI Automation and reading the axis
indicator in the screenshot, which is the only way this class of defect shows up at all.

**The scene had no light**, so every Phong surface rendered at its ambient term alone — the
electrodes were extracted correctly, drawn correctly, and could not be seen. Worth stating
because it is the failure mode where the data is right and the picture is empty, and the
instinct is to go looking at the data.

## The density cloud

RND-8 forbids trajectories through a diffusive region. On its own that is entirely
negative: the viewport drew the instrument and the field and nothing else, so the mode's
principal result could be summarized into a transmission and a transit time and looked at
in no other form. **An empty box and a model that lost everything look the same.**

The density is drawn as **nested shells at decades below its peak** — the same rule the
section's contours follow, because a density spans orders of magnitude and evenly spaced
levels draw the top decade several times over and the extent not at all. Each shell is a
marching-squares contour of the density on the section plane, then **extruded or revolved
by what the solve claims about the third dimension**, which is the rule the conductors
already follow: a cross-section repeats along z, an axisymmetric half-plane is a solid of
revolution. The flag comes from the density the solver produced rather than being
re-derived from the model, so the drawing cannot disagree with the thing it draws.

Shells are always translucent whatever the transparency toggle says, and that is not an
oversight: three nested shells drawn opaque are one shell, showing the packet's tail and
nothing of its core — the exact inversion of where the ions are.

**The instant matters more than any of that, and the end of the run is the wrong one.**
A diffusive run reports the density it *ended* with. The shipped drift tube launches
10,000 ions, collects 9,999.76 and leaves 1.8e-302 behind, so a viewport anchored to the
end draws nothing for exactly the models that work. The run is asked for snapshots across
its flight and the drawing is taken from the middle of those still holding a packet;
`render.density-at-instant` says which, because three nested shells are the same three
shells whenever they were taken (GRD-12). A caller may name its own instant.

Measured on the corpus drift tube:

| | |
| --- | --- |
| Shells | 4.555e7 / 4.555e6 / 4.555e5 ions per m³ |
| Vertices, nesting outward | 208 / 260 / 292 |
| Tracked region in x | 42.0 mm |
| Densest shell | **9.7 mm, centered at 35.2 mm** |
| Normals off unit length, worst of 760 | 2.2e-16 |

The densest shell spanning under a quarter of the tracked region, three-quarters of the
way down it, is the assertion that separates a packet from a uniform gas — and it is the
one a structurally valid but wrongly placed contour fails.

**Two defects the tests caught before this shipped**, both in `docs/lessons.md`: anchoring
to the end of the run, which the section renderer had already learned once; and filling
the sample array as `[row, column]` where `Contours.Sample` builds `[column, row]`, which
traced every contour somewhere the density is not. The transposed version passed every
structural check — counts, parities, index ranges — and was caught by **every one of 760
normals having length exactly zero**, because a contour traced where the field is flat has
no gradient to take a normal from.

### A sequenced model is walked along its own timeline, one phase at a time

The cloud came from the wholly diffusive solver, which reads the field once and never looks at
a sequence — so a model with a timeline was drawn as though it had none, and its window came
from `maximumFlightTime`, which for a timed instrument is a ceiling on a leg rather than how
long the instrument runs. Every requested instant landed outside the run, and the viewport drew
the geometry beside an empty box. **Three surfaces had the same defect** — `einzel run`'s fork,
both render verbs, and this.

**It stops after the first phase unless an instant is named.** A redraw is something somebody is
waiting on and a TIMS elution is twenty minutes of stepping, so opening on a whole timeline would
hang the window on exactly the models this exists for. It is also the right default rather than
merely the cheap one: a timed instrument prepares its packet in its first phase, and a packet
parked against the gas at its balance point is the state worth opening on. A truncated walk says
so on the figure (GRD-12), naming the phase it stopped after and what to run for more.

**`SequencedRun` takes a phase limit rather than an instant**, and the reason is worth keeping: a
phase's ramp interpolates over the phase's own declared duration, so stopping one early by
shortening it makes every parameter it ramps arrive at its end value early. A wrong answer, not a
short one, and it would validate, solve and run.

### The redraw stopped holding the window, and a layer toggle stopped re-running the physics

Once a refresh could be minutes, two things that had been fine became untenable.

**`Draw` was refreshing as well as drawing.** Ticking a layer checkbox re-flew the ions — a
control that costs nothing and a control that costs everything were the same method. They are two
now: `Draw` turns meshes and polylines into vertices, `Refresh` runs the transport and then draws.
Only the three sites that need new physics — opening, loading, and a parameter edit — call the
second.

**And the transport moved off the UI thread.** `ViewportViewModel.RefreshAsync` awaits the command
in the background and fills the bound collections on the caller's thread, which is what an
`ObservableCollection` bound to a viewport requires. **The journal is reconciled on the UI thread,
not the worker's**: `ShellSession.ViewportAsync` reconciles and records first, then hands the
worker a path rather than the journal, so an edit arriving while a transport is in flight cannot
race a reconcile — GRD-9's subject, since an unrecorded outside change is what breaks the undo
chain. The synchronous `Refresh` remains and both funnel into one apply step, so the two cannot
come to disagree about what was drawn; a test asserts they do not.

**Measured on the shipped `tims-analyzer`:** a redraw is **685 s in Debug** — about 210 s in
Release at the 3.27x this project measured — and produces **3 shells at a peak of 1.29e14 ions
per cubic meter, drawn at 500 us of its 1000 us hold**. So the packet parked against the gas at
its balance point is now something the window shows, and it takes minutes to show it.

**What is still open, and this measurement is why it matters:** nothing gates the wait. GRD-8
costs a run before it starts and does not reach a redraw, so the first thing a reader learns
about a three-minute refresh is that it has begun. The window stays responsive throughout, which
is the difference between a wait and a hang — but a wait nobody was warned about is still the
wrong way round.

### Watch run — the other answer, and the one that was actually wanted

A redraw and a watch answer different questions, and only one of them was available. A redraw
truncates to the first phase *because* somebody is staring at the window; **Watch run** walks
the whole timeline and draws the packet every couple of seconds as it steps. On a driven
diffusive model that is minutes to hours, and until this existed the only two things to do with
them were stare at a window that had stopped answering or read a checkpoint file describing the
packet in numbers.

**What a picture shows that a centroid and a width cannot is the shape.** A packet still
narrowing toward its equilibrium, one pressed against a wall and losing population to it, one
that never left where it was seeded — all three report a centroid and a width, and only one of
them is the instrument working.

**A frame is a whole `ViewportOutcome`, not a density.** UI-1 puts the contouring on the command
layer's side of the line, so a window handed a `DensityField` would have to do the one thing
`ViewportCommand` exists to do. What crosses the seam is the same record a finished run
produces, built by the same function — so a frame of a run in flight and the same instant drawn
afterwards cannot come out looking different.

**The geometry is extracted once and every frame shares it**, which is what makes watching
affordable at all: surface extraction over every conductor is the dominant cost of a bundle, and
the shipped C-trap is 795,564 triangles. It is sound because the sequencer already refuses a
stage that moves an electrode — a stage may change what one holds, not where it is — so the
meshes are identical at every instant of a run by construction. Asserted by *reference* rather
than by comparison, because two lists that happen to be equal would also pass while the work was
being done again.

#### Three things the wiring got wrong

**The transport reports its own leg's clock, and it is right to.** A leg does not know it is one
of eight; the checkpoint writer prints `phase 2/3, 12.0 of 40.0 us`, which is exactly what a
reader wants when the phase is named on the same line. A *picture* has no such line — a frame
carrying a leg's clock sends the instant back to zero at every phase boundary, and the GRD-12
stamp on it names a time the packet passed through long before. The relay adds the phase start,
and takes it from what the phase **did** rather than what it declared: a phase can end early,
and accumulating declared durations would then run the clock ahead of the packet for the whole
rest of the sequence.

**The end of a run is empty whenever the ions arrived.** Applying the final bundle
unconditionally spends minutes drawing a packet and then, at the last instant, replaces it with
an empty box — the exact picture the density work exists to stop a diffusive model producing. A
watch keeps the last frame that held a packet and says on the status line that is what is drawn.
The finished viewport picks the middle of the usable instants for the same reason; a watch has
no list to pick from, so it keeps.

**`RefreshAsync` returns `HasBundle`, which is whether there are trajectories.** A watch only
ever runs on a model that has none by construction, so a watch returning it would answer false
on every successful watch there is. It returns `HasDensity`.

#### Coalesced, and applied on the thread that started it

A viewport wants the newest packet, not every packet. The run produces frames faster than a
window draws them whenever the drawing thread is busy, and a queue then shows a packet from four
frames ago with three waiting behind it — the window falling further behind the longer it is
watched. The newest frame replaces any that has not been drawn. **The queued flag is cleared
before the frame is read**, so the race can post twice and can never drop the last one; the
other order loses the last frame of a run.

Frames are marshaled onto the synchronization context captured when the watch started, because
a bound `ObservableCollection` may only be mutated on the thread that owns it. That is tested on
a real dispatcher thread rather than under xUnit's absent context, for the reason the refresh
test is: with nothing to post to, frames are applied inline and the assertion holds for a reason
that says nothing about the marshaling.

**Stopping keeps what it drew.** A density step is not interruptible part way, so what stopping
does is decline to take the next one — the run ends where it stands and returns what it has.
The packet drawn is where the run had got to, which is a real state of the instrument and the
reason somebody pressed stop; the status says it is partial rather than the drawing being taken
away. A watch is canceled and disposed when the window closes, because one outliving its window
would keep stepping a transport nobody can see, and on a driven diffusive model that is hours of
a core.

**A trajectory model is refused rather than watched**, and not because it could not be: a flight
finishes faster than a window could draw it part way through, so a watch would be a slower route
to the answer the ordinary viewport gives at once. The refusal names what to do instead (AGT-3).

**Amendment 25 holds**: the action is journaled as `einzel run <model> --progress 5`, which is
the same transport writing a checkpoint instead of a picture. The run is the same run; what
differs is who is told about it.

## Results by accuracy class

§12 sorts figures into three families and the sort is not decoration: a Class T figure
describes one packet's arrival, a Class S figure a population, a Class B figure where a
boundary in operating space lies. **That taxonomy was recorded nowhere in the code** —
`FigureOfMeritInfo` carried a name, a unit, a description and which way is better. It is on
the registry now, because a window deciding for itself which figures are Class S would be
growing its own copy of §12.

Two figures are deliberately in no class. `flightTime` is the raw arrival quantity the
Class T figures are computed *from*, and `energyDrift` says in its own description that it
is a diagnostic rather than a design target. §12 lists neither, and assigning them a class
to make the grouping tidy would weaken what it says about the twelve that do belong.

**They are listed in the order they are read in**: when the ions arrive and how many, how they arrive and where, and after those what
only a mirror or a trap is tuned by. They were alphabetical, so an energy plateau stood above the flight time.

**The layout is the requirement.** §16 says uncertainty and warnings sit alongside the
value and never behind a disclosure control — the rule in that section most easily broken
by somebody who has not read §4, because a value is small and an envelope is bulky and
hiding the bulk is the natural thing to do. Every part is a line.

**Building it found that 1 of 14 figures carried an uncertainty at all**: the rest existed only as the bare number an
optimizer ranks by. Every figure but the energy drift, which is a check on the integrator, now has one wherever the model gives it a value.

| What ran | What is shown | What the interval is |
| --- | --- | --- |
| A cloud of ions | Peak width, resolving power, turn-around, emittance, the energy of those still inside | How far the figure moves when the ions are resampled |
| The same | Transmission, and the share still inside | The counting error, never less than one ion |
| One ion | Flight time, and where it crosses the axis | Ten times the care, and a mesh twice as coarse |
| One ion in a trap | Secular frequencies, or the oscillation in a static field | One over the time recorded |
| A density | Transit time, transmission, radial spread, mobility resolving power | How far they move on a grid half as fine |

Each interval says which of these it is, in a phrase beside it (`FigureEnvelope.Basis`): "from 21 ions", or "how far it moves on a density grid half as fine". It
said "ensemble" and "convergence", which are the evidence's names in the format. A preview's says that nothing has been compared.

The plot of the stored run scrolls with the figures. It was held above them with the notes held below, and at the window's opening size that left the figures of a drift tube two rows.

**A density's figures are read off the run, and nothing is flown to get them.** The pane used to list focusing coefficients and a turn-around time for a
drift tube, from an ion flown through a field the run had never flown one in, and to leave out when its ions arrived. The second, coarser run costs about an
eighth of the first or less, is announced, and hears **Stop** as it steps. A radial spread is of the ions still inside, so it is left out once they have all
left. A grid with four intervals along an axis cannot be made coarser there: its figures are left out and `density.not-compared` says so, where they used to come
back as exact. What was found of a figure that is left out, such as a peak that came after the ramp, is said among the notes.

**A model of several kinds of ion has each ion's figures under its own name**, "heavy, m/z 2000", and none of the model's: a flight time is of an ion. Flown apart, they are the figures of
that ion's own model. Where the ions push on each other they are of the packet the run flew, read off that flight and not flown again. Densities are read off the one run they share, with one coarser run for all of them.
**Preview** gives each its flight time. **Make it a test** is not offered on them, because a project's test names a figure and a model, and here there are several of each figure.

**A warning most of the figures share is said once, above them**, and names the figures it is not of. Each it is of ends with "As said above", in the same color, and has beside it what is said of it alone. The sentences had been
repeated in red under every figure, which buried the numbers. A sentence that is of half the figures or fewer stays beside them.

A figure that is not of this model is left out, and `results.no-envelope` names it. A crossing is left out where the ion met the gas, which takes it off
the plane it was launched in, and is quoted as in a vacuum where it met nothing. A frequency is left out where the
strongest line is at the end of the band, which is what a drift from one end to the other looks like, and where the ion did not go to and fro at least
twice along that axis: one crossing a gap, or going half way round a magnet, has a strongest line and no frequency. Nor has one that moved by the last digit of its position.

## The regime inspector

§16 asks for "governing dimensionless numbers **along a selected path**, violations
highlighted", and the *along* is the substance. Every run already computes these numbers —
at the **worst** point anywhere in the gas, which is the right answer for a warning and
useless for deciding what to change. `RegimeDiagnostics.MeasureAt` reports one point
instead, so "outside validity" becomes "outside validity between 12 and 31 millimeters".

The two share a private core and are asserted **bit-identical** wherever the gas is
uniform, because a uniform gas makes them the same question. Where it is not, they must
differ — on a hundredfold density ramp:

| | thin end | thick end | worst-case |
| --- | --- | --- | --- |
| Knudsen number | **8.05** | **0.081** | 0.081 |
| Reduced field | 40000 Td | 400 Td | — |

One end free-molecular, the other a continuum, in the same instrument. A single verdict
describes neither.

The table gives two free paths: the ion's, which says how often it is hit, and the gas's own, which the Knudsen number is made of
([which is which](pressure.md#which-free-path-over-which-length)).

**Thresholds are not restated in the view.** Each sample goes to the same
`RegimeDiagnostics.ForTrajectoryMode` a run uses, so a boundary that moves moves once — a
second copy of "above 1e-2 mbar trajectory integration is the wrong description" would be a
second thing to keep in step with spec figure 4.

**Three defects in the first version, two of them repeats.** The path was flown in a
*vacuum* — no collision sampler — and the gas numbers reported along it, which is the same
silent substitution `RunCommand`'s own comment warns against. A *diffusive* model was flown
too, until RND-8 was asked of the mode rather than the pressure. And the excursion test used
a model that declares no gas, so it returned early and asserted nothing.

**It is `einzel regime`** on the command line, which exits 2 where the mode in use does not hold. What is found is listed with
the gravest first, and how many stretches of the flight are doubtful is counted apart from how many reasons there are.

## The sequence editor

§16 asks for "the state machine as a timeline, with excitations and transport mode per
phase". The timeline is the model's own — lifted from the elements to the instrument, so
every element follows one schedule — and each phase carries the mode it is described in,
because two elements naming different modes for one instant is not something a
superposition can resolve the way it resolves two fields.

**What changes between phases is the information.** A sequenced instrument repeats most of
its state from one phase to the next, so a table repeating every setting for every phase
buries the rows that matter. Each electrode is marked against the phase before it:

```
2 phases over 102 us
  hold      0 to 2 us (2)        holds
  extract   2 to 102 us (100)    lower -> 500 V, upper -> -500 V
```

The bars are proportional to duration, because a hold of a microsecond beside a flight of a
hundred is the shape of a pulsed extraction and equal rows hide it.

**Two things a reader would otherwise assume wrongly are said.** The last phase *holds*
after the sequence ends rather than switching off — an ion still in flight continues in that
field rather than in none, which would be a physics change disguised as a bookkeeping one.
And a phase that changes the transport mode is marked, because that is SEQ-1's boundary:
the packet is converted there, losing its velocities in one direction and having them
invented in the other.

**Both the DC and the drive**, because reading one is a mistake this project has now made
six times — a quadrupole's rods hold zero volts of DC and all of their potential as drive,
so an editor showing the DC alone would present a mass filter as a grounded box that never
changes.

**It edits, through the journal every other change goes through** (["The phases are edited in the
Sequence tab"](#the-phases-are-edited-in-the-sequence-tab)). Until 2026-12-27 it only showed.

## The project view

Section 16 asks for model-drift and engine-drift state. `einzel verify` computes both and
already separates them - an edited model or a changed solver-behavior version invalidates
a stored result, while a different engine build with identical numerics does not - so the
view is presentation over it, plus one field verify structurally cannot supply.

**A model nobody has run.** Verify walks the manifests, so a model with no result is
reported by neither its success nor its failure; it is simply absent. That is the state
most models in a working project are in and the first thing a person opening a folder
wants to see, so `einzel project` reports four states rather than two: **invalid** (a thing
to fix), **stale** (a thing to re-run), **not run** (where every model starts), and
**current**. The window calls the second and the last "out of date" and "up to date". Keeping "not run" visually distinct from "stale" matters - a fresh project has
run nothing, and painting those the same says a new project is broken.

Validation is run rather than read from a stored result, because a model can be edited into
an invalid state after its last successful run and a view reporting it current on the
strength of a stale manifest would say the opposite of the truth.

**Building it found a defect in `verify`.** A manifest recorded the model's content hash
and not its path, so verify identified the model by searching for a file that still hashed
to the recorded value. Two models may legitimately hold the same content - `einzel init`
scaffolds a reflectron, and the corpus has one - and then editing the model that was
actually run made its drift **disappear**: the result re-attached to the untouched twin and
reported itself current. `RunManifest.ModelPath` is now recorded and preferred, with the
hash search kept as the fallback for older manifests and for a model that has moved. That
fallback reports what it observes - the recorded path is gone, the same content is at X -
rather than claiming a rename, since content alone cannot tell a rename from a twin that
was there all along. SPEC.md Amendment 30.

The root is found from the open model **by the command layer**, not by the window. UI-1
puts project layout outside the shell along with the rest of the file format, and a window
that knew where `models/` sits would grow its own idea of what a project is.

## A redraw after a voltage edit adds up fields it already has

Every edit redraws, and a redraw solved the field again whatever the edit was. Most edits
to a working model change what an electrode holds, not where it is, and the field is linear
in what is applied. So the session keeps what it solves (`ShellSession.Solves`, a
`HeldSolves`; the mechanism is `SolveReuse` in `Einzel.Fields`), and `ViewportAsync` runs
inside it.

**It compares discrete problems, not documents.** A solve is a mask: which nodes are fixed
and where each surface cuts an arm (the operator), and what each fixed node and cut holds
(the boundary data). Two masks with the same operator differ only in boundary data, and the
solution of a sum is the sum of the solutions. A new mask whose operator is held and whose
boundary data is a combination of held ones, exactly to rounding, is answered by that
combination of the held potentials. Nothing in it knows what an electrode is, so a cross-
section, an axisymmetric solve, a volume and every channel of a driven geometry are all
covered by the one rule, and a geometry edit is simply an operator that is not held.

| | redraw with a solve | from held fields |
| --- | --- | --- |
| `einzel-lens`, center voltage edited | 0.7 to 1.0 s | 0.2 s |
| `parallel-plate-gap-3d`, plate voltage edited | 1.8 s | 0.15 s |

One solve covers every value of one voltage. Two voltages need two solves, and so on: each
independent direction is solved once, the first time an edit goes there.

**What a reused field is not** is the bits of a fresh solve. Each held solution met its
tolerance; a sum is within the sum of the coefficients' sizes times that. So:

- the result carries `field.reused`, as provenance, and it rides out on the picture;
- a combination whose coefficients are large against what they add up to (a small
  difference of two nearly equal solutions) is refused, and solved;
- a held solution answers only a request at its own tolerance or looser;
- **only the redraw uses it.** Results, the regime view, a watched run, and every command
  line - including the `einzel render still` the session journals for the redraw - solve.
  Amendment 25 is not touched: the journaled command computes the same picture, from a
  fresh solve, to the solve's tolerance.

It holds up to six solutions for each of four geometries and 512 MiB of node values in
all; past that the oldest go, and a single field larger than that is never held. Drawn
paths in the two tests end within a nanometer of where a fresh solve puts them.

**What that left**, measured afterwards, is the next section: the mask of every channel
was still built from the geometry on every redraw, before the held fields could be asked
anything, and every drawn ion was flown twice.

## A redraw of unmoved metal asks the geometry nothing, and flies each ion once

With the solves held, a redraw after a voltage edit still took 0.5 s on the C-trap, 4 s on
the Astral and 6.6 s on the 3-D linear ion trap. Timed by phase (`PhaseClock`, read by
`RedrawTimingHarness`), the time was in four places, none of them the solve:

| voltage edit, ms | mask | continuation | mesh warnings | flights | drawn surfaces | whole redraw |
| --- | --- | --- | --- | --- | --- | --- |
| `einzel-lens`, before | 19 | 6 | 1 | 47 | 15 | 93 |
| after | 1 | 8 | 0 | 22 | 15 | 51 |
| `rectilinear-trap` (2,000 ions), before | 9 | 5 | 0 | 455 | 27 | 535 |
| after | 1 | 5 | 0 | 264 | 31 | 374 |
| `parallel-plate-gap-3d`, before | 12 | 218 | 7 | 2 | 49 | 304 |
| after | 0 | 47 | 0 | 1 | 33 | 117 |
| `c-trap`, before | 277 | 61 | 41 | 61 | 53 | 512 |
| after | 0 | 0 | 4 | 85 | 29 | 154 |
| `astral-3d`, before | 733 | 489 | 91 | 2600 | 160 | 4113 |
| after | 8 | 0 | 22 | 1294 | 24 | 1370 |
| `linear-ion-trap-3d`, before | 3022 | 1614 | 508 | 740 | 606 | 6586 |
| after | 23 | 537 | 82 | 379 | 6 | 1103 |

Release, on one machine, through `ViewportCommand` inside a `HeldSolves` as the shell
redraws; each model in a fresh test process after a first draw, the quickest of three edits
to one voltage, and the quickest of three such runs interleaved before, after, before.
"Before" is this branch's base (`d91b636`) with the phase clock and the harness added and
nothing else. A phase is the time to its end, so they need not add up to the whole. The
C-trap's flight reads slower after only because those three edits are the second to fourth
draws in a process and the flight code is not yet warm: a probe drawing the same edit five
more times in the session reads 31 ms a flight with held fields and 31 without, and the path
ends on the same bits.

A first draw and a redraw after a geometry edit change by the one flight and nothing else:

| ms, before / after | first draw | geometry edit |
| --- | --- | --- |
| `einzel-lens` | 583 / 549 | 157 / 141 |
| `rectilinear-trap` | 1477 / 1284 | 577 / 394 |
| `parallel-plate-gap-3d` | 1408 / 1356 | 1474 / 1476 |
| `c-trap` | 3466 / 3417 | 2038 / 2012 |
| `astral-3d` | 13316 / 12172 | 11308 / 9787 |
| `linear-ion-trap-3d` | 27350 / 25705 | 25209 / 22493 |

The flights phase halves where it is a visible part of the draw (rectilinear trap 903 to
667 ms on a first draw, Astral 2690 to 1551); the rest is within the spread between runs,
which on the three-dimensional linear ion trap is a few seconds.

**The mesh is held, and recognized by where the metal is.** Nothing in a mask but the
numbers it applies depends on what an electrode holds: which nodes are fixed, which arms
are cut and where, and which of two electrodes wins a node are all decided from the
geometry, and a potential is written into each fixed node and cut arm exactly as given.
So inside a session a geometry is meshed once with electrode `k` holding `k + 1` volts,
which makes the mask's boundary data the list of which electrode is behind each number,
and the mask for any potentials - the declared ones, or one drive channel's pattern - is
that operator with each owner replaced by what it holds (`HeldMasks`). A redraw, and every
channel after the first, costs a copy. "The same metal" is `ElectrodePlacement.Same`, the
question the validator already asks to refuse a stage that moves an electrode: the mesh,
the edge conditions, and every electrode in order, number for number, with a part read
from a file the same only while it is the same surface object. Anything not shown equal is
meshed. A solve with a printed board is never held (a board applies its profile, which is
not the name of an electrode), and a mask whose applied numbers do not decode as whole
electrode numbers would not be either.

**The same problem again is the held solution, and what was made from it.** A solve whose
boundary data is exactly a held solution's is answered with that solution, not with a sum
that comes to it: an element the edit did not reach, or a drive channel whose pattern did
not change (an RF amplitude changes a weight and no pattern). Its continuation into the
conductors, which is a function of the potential and the mask alone, is kept with it. That
is the Astral's two mirror solves when the foil voltage is edited, and three of the trap's
four channels.

**Which arms pass beside a face** (`mesh.face-beside-node-plane`) is asked of the geometry
and the mask's operator alone, so it is kept with the held mesh; what two conductors
sharing a face hold is asked on every redraw, since a voltage decides it.

**Each drawn ion is flown once.** The cadence a picture wants is the flight's length over
the points drawn, and each ion was flown twice for it: once to learn the length, once to
record. A recorder takes no part in a flight, so the second flight computed nothing new.
`TrajectoryRecorder.ForPicture` keeps every accepted step until it holds eight times the
points wanted, then doubles its spacing and lets go of what is nearer together than that,
so one flight ends holding the path at up to a quarter of the final spacing, and is then
spaced at the flight's length over the points wanted (`RecordedFlight.FlyOnce`). The flight
is the run's flight to the bit, and the path always ends on its final state, in vacuum as
in gas. What changed in the picture is which accepted steps are drawn: a gap can be up to a
quarter longer than the cadence. A vacuum path with more forced points than a path carries
is now thinned evenly (`render.path-thinned`), where it used to stop at its ceiling.
`render section`, `render animation` and the regime view still fly twice.

**A volume electrode that has not moved is drawn as the surface it was.** The extracted
mesh of each 3-D electrode is kept beside the fields, by `ElectrodePlacement.Same`, and
colored by what the electrode now holds.

**All of it is inside the session and nowhere else.** With no `SolveReuse` in the flow the
mask is built from the geometry, the continuation is made, and the surface is extracted,
as before, and a solve is the same to the bit; only the one flight applies to every
viewport draw, still and mesh export. Everything held counts toward the same 512 MiB: the
held mask and its owners with its geometry, a continuation with its solution, and the
surfaces in a list of their own that is let go first, least recently used first.

**Not done**: the continuation of a field that is a sum of held ones is made again (most
of what is left of the trap's redraw); a redraw still validates and re-contours the
equipotentials; cross-section electrodes are traced again, since how far they are drawn
depends on the flight; and on the Astral the redraw is now the one 24-oscillation flight.

## What is not built

- **A diffusive example with a geometry in it.** No corpus example declares one, so
  "electrodes appear on the RND-8 path" is exercised through the field rather than through
  conductors. That is a gap in the corpus rather than in the code, and a pointed one: the
  device this mode exists for is a funnel, which is nothing but electrodes.
- **Equipotential surfaces** as opposed to slices. §16 offers either; the slice was chosen
  because a nest of closed surfaces hides the trajectories.
- **One more view**: the figure composer. The update notice is no longer among them -
  `Einzel.Update` exists and the window carries its bar.

The pattern is worth noticing: almost every remaining row is presentation over something
that already works, which is what AGT-2 is supposed to produce and is weak evidence that it
has.

## The ground moved to white, and the ramps had to move with it

The viewport drew on `#081019`, chosen by measurement: a sequential ramp spans dark to light
by construction, so it passes through *every* background luminance and no ground rescues an
unmodified one — across grounds from `#101010` to `#D0D0D0` the worst contrast anywhere on
viridis never exceeds 1.25. What works is pushing the ramps away from the ground and then
putting the ground as far from them as it goes.

**That argument is symmetric, and the dark half of it was the wrong half to take.**
`Einzel.Render` draws the publication figure on white, and Amendment 25 makes every shell
action expressible as a CLI invocation — so a viewport that looks nothing like the figure it
previews is an inconsistency rather than a preference.

| | dark ground | white ground |
| --- | --- | --- |
| energy ramp, worst contrast | 4.70 | **4.79** |
| potential ramp, worst contrast | 6.77 | **3.03** |

Viridis is now **darkened toward black at its bright end by 0.50**, the exact mirror of the
0.44 lift it carried before, and 0.50 is again where the two requirements meet: 0.60 reaches
6.74 and stops being monotone in lightness, which is the property viridis was chosen for. The
diverging ramp moved from a near-white neutral to a **mid-gray** one — the neutral is ground,
the value a reader looks for first, and a near-white center is right on black and invisible
on white.

**The ground and the ramps are one decision, so they live in one file.** `ColorRamp.Ground`
holds the background and the XAML takes it from there, because a white ground with the old
bright ramps measures **1.09** — worse than either arrangement. The contrast test reads that
same constant rather than restating it, so the two cannot be edited apart; making exactly
that mistake fails the test at 1.26.

## A flight needs a visible beginning, end, and outcome

The viewport drew conductors, a field and trajectories, and nothing saying where a flight
started or whether it finished. That was tolerable while every model was a beamline read
left to right, and stopped being so with an analyzer whose ions launch part-way along a
drift, reverse, and are caught **behind their own launch point** — nothing in the picture
said which end was which.

Three things, all from `ViewportCommand` because UI-1 leaves the window computing nothing:

- **The source**, an octahedron with a spike along the launch direction. Direction is the
  half of a source a point cannot show, and on an instrument that reverses it is the only
  thing distinguishing the end the ions leave from the end they return to.
- **The detector**, a translucent quad on its plane, in **blue** — red is reserved for an ion
  that struck something.
- **Where each ion stopped**, colored by what stopped it: green arrived, red struck, amber
  anything else. The fate was already computed and only ever shown as a text line reading
  "1 arrived", which is true and does not answer the question a viewer is asking, which is
  whether *that* path reached *that* plane.

**Three outcomes get three colors, which is not tidiness.** Amber is almost always the
flight-time ceiling, and folding it into either green or red is how "the run stopped early"
comes to look like "the ion was confined" — a conflation this project has already had to fix
in the exit codes and in `einzel compare`.

**Both markers are drawing conventions, not dimensions** (GRD-12). A source is a point and a
detector is an unbounded plane; the sizes are chosen to be visible — a fortieth of the
instrument's extent, computed where the extent is already known — and a reader must not take
the quad's edges for the detector's extent.

### The marks were lost with the Windows shell, and are lines in the shared picture now

The section above describes the first window, on WPF. **The window that replaced it drew none
of the three**, and neither did `einzel render still`: `ViewportCommand` went on computing
`FlightEnds` and every path's fate, and nothing drew them. That is the third thing the
deletion lost after the Stop button and the color legend, missed for the same reason - none
is a required view and none had a test - and found only on going to draw a detector's planes.

They are made in the command layer now (`ViewportPicture.EndMarks` and, for the stops,
`StopCrosses`), so the window and a still draw the same ones:

- **The source**: a cross along the three axes, a span each way, and an arrow four spans
  long the way the nominal ion leaves.
- **Every plane of the detector**, the further ones (schema 0.24) as the first. **A declared
  radius is a dimension and is drawn as one**: a circle of that radius about the plane's
  point, in the plane, in 72 sides. A plane with no radius has no edge, so it gets a square
  tile three spans a half-side with a cross through its point - a convention (GRD-12), and
  drawn differently from a radius so that neither is taken for the other.
- **Where each flight stopped**: a small cross at the path's last point, green where the
  detector counted it, red where it ended on something that does not (an electrode, a plane
  outside its radius), amber where the integrator stopped it first. Which of the three is
  decided from the flight's own outcome (`PathEnd` on each path), not read back out of the
  fate's name, since a surface may be called anything. **These are a few pixels across on
  the screen, not lines in the model** (`ViewportPicture.StopCrosses`, below).

The camera's frame is fitted to the source and detector marks with everything else drawn,
because a detector's disk can be the widest thing in the picture; the stop marks sit on
points the frame already holds. Lines and not the solid marker and translucent quad of the
first window: a line layer needs nothing new of either renderer, and a translucent quad
across a beam hides where the beam lands.

**What it showed on the way, recorded then and since fixed**: a cross-section looked at
straight along z - `--view side` on the rectilinear trap - showed no metal at all, on that
build and on the one before it. A cross-section's conductors are drawn as prisms with no end
caps, since the model has no ends, and seen exactly end-on a wall with no cap has no area.
The stop marks outlined the plates the ions struck, which is how it was noticed.

### The stop marks are a size on the screen

They were three arms along the model's axes, each four tenths of a span, a span being a
fortieth of the instrument's extent. On the whole Ion Processor, 190 mm long, that is a cross
about 4 mm across - as wide as the trap's whole bore - and the twelve that land at its detector
buried the last few millimeters of every flight. Zooming in made them grow with the picture.
`ViewportPicture.StopCrosses` now draws each as two strokes over the finished picture, in its
pixels, the way the ruler is drawn: an arm of six tenths of a percent of the picture's smaller
side and never under four pixels, two pixels wide, at every zoom and on any instrument. The
window draws them in its ruler overlay and a still in its rasterizer's overlay, from the same
numbers. Over the picture means a flight that ended behind metal is still marked, which is what
someone asking where the ions went wants. Two pixels wide because a line that wide always
covers one row or column of pixels wholly, so the mark's own color is in the picture however
it falls - which is also what lets `AStillDrawsTheStopMarks` find it.

Zoomed in, most flights end off the screen, and the overlay draws wherever it is told: a review
found the crosses of those flights landing on the panels beside the picture. A cross with no
part on the picture is now left out where the crosses are made, and the overlay clips to its
own bounds, so one that straddles the edge is cut there (`ACrossWithNoPartOnThePictureIsLeftOut`:
zoomed 400 times about a corner, 3,000 of 3,000 were handed out before and fewer now).

### A cross-section seen end-on has its electrodes' outlines

Each conductor of a cross-section now carries the outline of its two open ends
(`ConductorSurface.RimsMm`), and the composed picture has them as a line layer, `rims`,
between the marks and the conductors (`ViewportPicture.Rims`). The window uploads that layer
like any other, so it needed no change: straight along z the electrodes are their outlines,
and from any other side the open end of a prism has an edge. **They are lines, not caps** -
the model has no ends, and the depth the prism is drawn over is still the convention
`render.extruded-depth` names.

The outline is the traced run the walls were extruded from, so it is the conductor as the
solve holds it: ended with a face on a grounded edge of the domain, open against a mirror,
closed where the run is closed, and both halves of a reflected solve. A printed board is a
sheet, which end-on is a line, so each of its pieces has its two end edges. Solids of
revolution and surfaces extracted from a volume are closed and have none.

A rim is drawn in its conductor's own color darkened to 0.45 of it, so that end-on, where it
is all there is of an electrode, plates at different potentials are different colors, and so
that a plate's outline is not taken for the ink square of an unbounded detector plane; 0.45
puts it under the shade of any face square to an axis, so the edge shows against its own
walls. It is
drawn before the conductors, opaque and into depth, with no depth bias: the window does not
read one, and with a strict depth test a line drawn first keeps every sample where its own
wall is no nearer. `docs/rendering.md`, "A cross-section seen along z is drawn as its
outlines"; `ViewportRimTests`. **Not looked at in a live window**: the layer is checked as
composed and in stills, and the window draws the same composition.

## The extension manager, and the half of LIC-2 a command could not satisfy

**LIC-2 has two halves and only one of them is the engine's.** An extension carries a
license - `license` on the manifest, scaffolded by `ext register` so a new extension answers
from the first minute - and `einzel ext list` prints it. The requirement's other half is
that *the extension manager surfaces them*, and until there was a pane there was no manager.

The Extensions tab lists name, version, kind, trust, license, what it does, and why this
engine refuses it where it does. Three decisions in it are worth keeping.

**An undeclared license says `NOT DECLARED`, in red, rather than showing an empty cell.**
That is the CLI's decision carried into the window, and the reason is the same: the
extension somebody most needs to ask about must not be the one whose row is quietest. It is
also the one field on the row a reader cannot recompute for themselves - they can see the
version and the directory, and they cannot infer a license that was never stated.

**What the sandbox does not enforce is on the pane, not behind a control.** `einzel ext list`
prints those gaps on stderr on every single listing, because a containment measure claimed
and not applied is worse than one absent and known to be. A window that put them behind a
button would be the shell quietly weakening a statement the command layer refuses to weaken,
which is exactly the direction UI-1 exists to prevent. The pane says each as what an extension
can therefore do - "It can read, change and delete any file that you can." - where the command says which measure is
missing; one it has no sentence for is shown as the command prints it. The test asserts the three by
substance - network, filesystem, memory - so adding a fourth gap does not fail it and
dropping one of these does.

**And it was laid out wrongly at first, which no test could have said.** The pane began as
a seven-column grid; in a 270 px panel that truncated the headers to "Exte / Li / Wh / Re"
and the licenses to "Ap" and "NC", so the field the pane exists for was the field it cut
off. The four view-model tests passed throughout. Driving the window and reading the
screenshot is what found it, as it was for the camera that opened in the wrong view; it is
now a stacked template, and the containment lines wrap rather than clipping mid-word.

**A figure of one's own is made and tried here.** Name one and press **Make**, and it is in the project, running, and in Scan's list of figures as `ext:name`. **Try on this
model** hands it what a study would - this model's settings and the figures it asks for - and shows its answer and what it was given, or its own error. **Open its folder** opens
the folder and not `extension.py`, because Windows runs a Python file that is opened. Python is not part of Einzel: the pane says which interpreter was found, or that none was.
Made here, an extension is an objective, the kind a study reads; the other kinds have nothing in this build that calls them.

**A model saved anywhere can have an extension.** Without a `models/` folder above it, a model's own
folder is its project: its results, studies and tests are there, and its `extensions/` too
(`ProjectLayout.Of`, which every one of them asks). This pane alone used to say that such a model was in no
project, about a folder whose results the Project tab was listing.

## How the shell came to be on Avalonia

The first shell was WPF, and WPF is Windows. A user asked for the platform to run
elsewhere, so `Einzel.Shell` was written as the same §16 views on Avalonia with an OpenGL
viewport: plain `net10.0`, no `-windows`, and a reference to **`Einzel.Commands` and
nothing else**.

**The swap cost nothing below the shell, and that is the whole point of having kept the
two rules.** Invariant 1 kept every physics assembly free of UI types, and Amendment 25
made every shell action a CLI invocation - so there was no capability trapped in the old
window that had to be excavated before a new one could have it. 2,167 lines, zero physics,
and one file (the color ramp) ported with only its namespace changed.

**The two ran side by side for four changes, and then the WPF one was deleted.** While
both existed its assembly was renamed to `einzel-shell-wpf`, because two projects emitting
one assembly identity is a latent collision and it had already made `ShellBoundaryTests`
ambiguous about which shell it had found - that test became a `[Theory]` over both, so
UI-1 was checked against each rather than against whichever the scan happened to pick up.
**Which shell survives was settled on 2026-11-09: this one**, and the table below is the
record of what had to be carried across before the other could go.

| §16 view | WPF | Avalonia |
| --- | --- | --- |
| 3-D viewport | yes | **yes** |
| Model tree, shown | yes | **yes** |
| Model tree, edited, validated as typed, undone | yes (no undo control) | **yes** |
| Field over the geometry | yes | **yes** |
| A run watched while it steps | yes | **yes** |
| A scale in the viewport | not yet | **yes** |
| Journal, with the actions as commands | yes | **yes** |
| Results by accuracy class | yes, on its UI thread | **yes, in the background** |
| Regime inspector | yes, on its UI thread | **yes, in the background** |
| Sequence editor | yes | **yes** |
| Project view | yes | **yes** |
| Extension manager | yes | **yes** |
| Rotate, pan and zoom with the mouse | yes (Helix) | **yes** |
| Stop a watched run, keeping what it drew | yes | **yes** |
| Stop a results run or a regime walk | no | **yes** |
| A legend saying what the colors mean | yes | **yes** |

**Nothing was left that only the WPF shell had**, so it was deleted: 3,575 lines, 2,819 of
them the window and 756 its tests, with one archived 3-D dependency going out of the graph
with them and three of its tests ported onto the live types they were really about. The
last three rows are not §16 views, and each was missing from this table until something
went looking for it. Helix gave the WPF viewport orbit, pan and zoom for nothing, and the
Avalonia viewport had the four named views and no gestures at all; **the Stop button and the
color legend were found by a review of the deletion itself**, after this page had already
said nothing was left that only the WPF shell had. That claim was made by walking §16's
views and the deleted project's *tests*, and both of these were in the toolbar and under the
viewport - **a comparison drawn up from a requirements list does not cover what a window grew
that no requirement asked for.**

Every row in the second column was presentation over a command that already worked - the same
observation this page makes about the WPF shell's own remaining rows, and the reason a second
window was a drawing exercise rather than a capability one. Two rows needed something below
the window all the same, and neither was a new capability: the results and regime panels
needed background versions of their session calls, and the gestures needed the camera to hold
a zoom and a pan.

### Deleting it, and the three tests that were not about WPF at all

Before deleting a project, the question is not whether its code is still wanted but whether
anything it asserted is asserted nowhere else. Two of `Einzel.Wpf.Tests`' classes were
`ViewportViewModelTests` and `WatchedViewportTests`, and most of what they checked had
moved: the view models went to `Einzel.Shell/Presentation/` with their tests, and the
watch is covered by `WatchedRunTests` on both runners.

**Three were not covered, and one of them was the only test of a type that is still live.**
They were written against `Einzel.Wpf.ColorRamp`, a copy, and what they were really about
is `Einzel.Commands.ColorRamp` - which the port had left with **no tests of its own**:

- `BothRampsAreLegibleAgainstTheViewportGround` - WCAG contrast above 3.0 for both ramps
  against the viewport's background, which is what stops the ground being changed without
  the ramps being rechecked.
- `TheRampRisesInLightnessThroughout` - Rec. 709 luminance monotone over 65 samples, which
  is what stops viridis being "improved" into a rainbow later.
- `ABundleOfOneEnergyIsDrawnInAColor` - a degenerate range gives the middle of the ramp
  rather than a division by zero, with a spread range as the control. A monoenergetic beam
  in a field-free drift is the simplest model anyone writes.

They are `ColorRampTests` in `Einzel.Cli.Tests` now, pointed at the live type, and two
mutations of it fail them. **A test that was only ever run against a copy was testing the
copy**, and deleting the copy is when that becomes visible.

### Two things the deletion lost, and the comparison that missed them

A review of the deletion found two capabilities the WPF window had and this one did not,
after the table above had already said nothing was left that only the WPF shell had. Both
are restored, and **how they were missed is the part worth keeping**: the comparison was
drawn up by walking §16's eleven views and the deleted project's tests. Neither of these is
a §16 view, and neither had a test - they were a button in the toolbar and a strip under
the viewport. **A comparison drawn up from a requirements list does not cover what a window
grew that no requirement asked for.**

**Stop, on a watched run.** A watch is the one action here measured in minutes - a TIMS
elution is twenty - so it is the one that needs a way out, and without it the choices were
to wait or to close the application. It is cooperative, because a density step is not
interruptible part way: what it does is decline to take the next one, so the run ends where
it stands. **What it drew is kept**, because the packet on screen is where the run had got
to and is the reason somebody pressed it; the status says the run is partial rather than the
drawing being taken away to say so.

**The token has to reach the listener, not only `Task.Run`.** `Task.Run`'s token decides
whether the work ever starts and is never consulted again once it has, so a watch canceled
a second in would run to completion with a Stop button that did nothing visible for twenty
minutes. The run offers to be interrupted at exactly one place - it asks the listener whether
it wants a frame at every step - so `ShellSession.WatchAsync` wraps whatever listener it is
given rather than asking each caller to remember, which is this project's recurring rule that
the shortest spelling should be the safe one. `StoppingAWatchKeepsWhatItDrewAndTookFewerSteps`
asserts the **step count** against the same run unstopped, because a token reaching only
`Task.Run` passes any assertion about the exception alone.

**The legend.** A trajectory bundle is colored by energy and a field by potential, and a
color standing for a number is the one place a reader cannot recompute it - GRD-1's argument
applied to a drawing. The rows come from `ViewportPicture.Scales`, in the command layer,
because **the ends are not the observed range**: the potential ramp is symmetric about ground,
so a lens holding 0 and 500 V is drawn on a ramp running -500 to +500, and a legend that
worked that out for itself would be a second copy of a rule the picture already applies - the
WPF window kept exactly that rule in a comment in its code-behind. The swatch is sampled at
32 stops rather than interpolated between the ends, because viridis is not linear between its
ends and that is the whole reason it is used.

**One row per span actually drawn**, which is a wrinkle the legend exposed rather than
created. Where the field's range and the peak each electrode reaches agree to a rounding
there is one row saying `potential`; where they differ there are two, `field` and
`electrodes`, because one number for both would describe a ramp neither layer uses. They
differed on most templates while the field's range included readings inside metal (above). Held
to what the electrodes hold they are the same number, and two rows are left for a model with an
analytic field, or a sequence whose first phase holds more than was declared.

### The five panels, and the two that run the model

Results, regime, sequence, project and extensions are tabs beside the journal, each over the
view model it had in WPF. **Results and regime run the model, so they run in the background.**
The WPF shell ran both on its UI thread behind a wait cursor, which on a volume model is
minutes of a window that does not answer. `ShellSession.ResultsAsync` and `RegimeAsync`
reconcile the journal and record the command on the caller's thread, as `ViewportAsync` does,
and run only the command in the background; the view models' `RefreshAsync` fill their lists
on the caller's thread when it returns, so nothing is changed under the window from another.
**The tree is closed while one runs**, as it is during a watch: what runs is the document on
disk, and an edit part way through would give figures of one revision beside a tree of
another. An edit made after one has finished marks what it shows as of the model before the
edit, rather than leaving the figures of the previous model looking like those of the one in
the tree beside them. A full run stores a result, so the project view is read again, and its
state for this model goes from "not run" to "current" without anybody pressing Read.

**A review found that the run itself could mix two revisions, below the window.** The results
command read the model three times - the run, the figures, whether it declares a cloud - and a
run read it three times more: to validate and hash it, to compile it, and at the end for the
manifest's schema version. So an edit landing mid-run, from this window or from an agent on
the same file, could give a manifest whose hash was of one document beside a run of another
(PRJ-3), and an edit that left the model invalid failed a run that had finished. Each now
reads once, and the results command checks the run's manifest hash against the text it read
and refuses a mismatch. Tested by editing the model from inside the run's own "solving"
announcement, which lands at a known moment after its read; a delay would be a race the test
could lose on a fast machine and then pass measuring nothing.

### Plots of the stored run, and a tab that scans

Asked for as the two things a person at the window had to leave it for: seeing a peak, and
trying a range of a setting.

**The Results tab opens on the plots of the model's last stored run**: when its ions arrived, and
where. They are of the run the project has and not of what the tab last computed, since a preview
stores nothing and has no distribution; so a model run last week opens with its peak there to see,
and one edited since says the plot is of the model as it was. **Save figure...** writes what is on
the screen as SVG or PDF.

The window has a **Scan** tab, which §16 does not ask for. Choose what to vary, a range, how
many points and what to read, and the curve fills in as the points finish, in order however they
finish. The boxes start with half as much again either side of the value the model has, inside its
bounds: a declared bound is often as far as a part can be made, and a scan across all of it is
mostly of designs nobody means. **Stop** keeps what it had drawn and stores nothing,
and the status says both. A scan is kept as a study, a manifest and a result, as the command's is,
and the list of stored ones brings any of them back.

**+ vary another with it** scans two settings, and the graph is then a map: a cell for each pair, darker
blue for a larger figure, with a key beside it, a cross where there was nothing to read, and the value or
the reason under the pointer. What is written above it says where the least and the most are. **points of
each** is what the box then counts, so 24 is 576 runs. One more setting is all a scan takes; a search for
the best takes any number.

**A quick scan of thousands of points is drawn at most twenty times a second**, one drawing waiting at
a time. With one queued for each point that finished, nine thousand of them left a live window
working through its backlog and hearing nothing else, Stop included.

**What is in the Scan tab's boxes is the person's.** Only choosing a parameter writes in them, and
then only the range; a curve being drawn, finished or brought back leaves them alone.

**Pointing at a plot gives the nearest value**, or the reason there is none. It is drawn by a control
of its own over the plot, so moving the pointer does not draw the plot again: two hundred moves
across a landing pattern of a hundred thousand ions were answered in half a second.

Where each part is decided is the rule this shell has: the plot is laid out in the command layer
(`PlotDrawing`, which `einzel render plot` writes from, [Rendering](rendering.md)); what may be
scanned and the range offered first are `StudyCommand.Choices`; what is typed is checked in
`ScanViewModel`, where a decimal comma is refused by name. Each scan and each saved figure is in the
journal as the command that makes it again, and the tests run those lines and compare. A scan is
one of the long runs, so it takes its turn with the others and closes the parameter tree while it
runs.

**The reading under the pointer could not be photographed as a hand would see it.** Windows sends a
window whose pointer is elsewhere a "left" after every posted move, which takes the reading down
again; logging the events showed both arriving, and with the leaving ignored for one build the
reading was right on a point and on a gap. The shipped control takes it down when the pointer
leaves.

### Stop, on a results run and a regime walk

The toolbar's Stop used to be the watch's alone. A full run and a regime walk are the length
of a run too, and went through command objects that took no token and called back at no
point, so the gate offered no Stop for them rather than a button that would appear to work
and not. **Both take a token now, and Stop is enabled while any of the three runs**
(`RunGate.CanStop`). The token is the gate's, handed by the window to the view model's
`RefreshAsync`, by that to `ShellSession.ResultsAsync` or `RegimeAsync`, and by those to the
command - not to `Task.Run`, whose token decides whether work starts and is never looked at
again.

**Stopping is cooperative, and where it is heard is the whole of what Stop can promise.**
Nothing below the two command objects was changed, so a stop is heard only where they have
the floor:

| | a stop is heard | and not |
| --- | --- | --- |
| Full results run | before anything is read; wherever the run reports - before and after a field solve, and for a run that steps a density at every progress report, which the session asks for every two seconds; before each figure of merit | part way through a field solve; while a trajectory run's convergence study or its cloud flies; part way through one figure, which can be a solve and a cloud of its own |
| Preview | before it starts | once it has started - it is one piece of work, and it finishes and is shown |
| Regime walk | before anything is read; once the field is solved; at every step of the flights that find the path | part way through the field solve |

A run takes a listener it reports to and no token, so `ResultsCommand` wraps the listener and
asks the token there - the watch's trick, one level up - and announces each figure through
the same listener, which is what makes "between two figures" a place. A flight reports to
nobody, but the integrator evaluates the detector's stop function at every step, so
`RegimeCommand` asks through that. **The status line says which of these Stop is waiting for**
(`RunGate.StoppingStatus`, a sentence per kind of run), and while a panel runs its own line
says what the run is doing - solving, stepping, which figure it is measuring and of how many -
so somebody deciding whether to press Stop can see whether it will be heard soon.

**A stopped panel keeps what it showed before, and its line says it was stopped.** Some of a
run's figures under a heading that says results would be a table nobody could tell from a
whole one, and a profile along a path that ends where the walk was stopped would be reported
as though it were the flight - the defect that view has already had once, from an undersized
recorder. So nothing partial is shown: the rows, the warnings and a preview's taint stay as
they were, and the line reads "stopped - ..., still showing the earlier figures (...)". That
is the opposite of what a stopped watch does, and for the same reason: a watch's last frame
is a true state of the instrument, and half a table is not a true anything.

**What a stop leaves on disk is nothing new, or one finished run - never part of one.** A run
writes its manifest and result together as its last act, and every place it can be told to
stop comes before that write. But a results request is a run *and then* the figures measured
after it, which are stored nowhere; a stop heard among the figures leaves the run that had
already finished, whole, with `einzel verify` satisfied. That is also where a stop asked for
late in a trajectory run lands - such a run reports nothing after its last field solve, so a
Stop pressed while its cloud flies is heard at the first figure, with the run stored. The
view model says which stop it was (`ResultsViewModel.RunStoredBeforeStop`), the line says
"the run itself had finished and its result is stored", and the window reads the project tab
again. One more file can be left: a run that steps a density now reports as it goes, because
its reports are the only places it can be stopped, and with the reports comes the checkpoint
`einzel run` writes beside where the result will go. A stopped run leaves it, as an
interrupted `einzel run` does, and it says in its own note that the run did not finish; the
next run to finish removes it.

Nothing is journaled for a stop, as nothing is for a stopped watch: the line on record is the
run that was started, which is the command that would repeat it.

`StoppedResultsAndRegimeTests` asks for each stop from inside the work - on the line that
announces a solve, a figure, a progress report, a flight - and asserts what did not happen
afterwards: the line never announced, the figure never begun (three were, of the whole
registry), the reports never made (three, where the same run unstopped makes hundreds), the
files never written. The exception alone would pass for a token that reached no further than
the thread. `PanelTests` does the same through the gate and the view models, and asserts the
rows afterwards are the very objects that were there before. **Not checked: the button
itself.** No test here opens a window.

**The cheap three are read when their tab is first opened**, not when the window opens: each
read is journaled as a command, and a journal that opens with five reads nobody asked for
buries the ones they did. An edit forgets the timeline and the project, which it can change,
and re-reads whichever is on screen.

The tables became stacked rows where a column of a 400-pixel panel would truncate, as the WPF
extension pane once did to its licenses. The regime table keeps its columns and scrolls
sideways, with its header scrolling with it so a column is never read under the wrong name.
The results panel shows the evidence behind each figure on its own line, which the WPF one
did not show at all; GRD-1 counts it as part of the envelope.

### Orbit, pan and zoom

Drag to turn about the spot under the cursor, right-drag or Shift-drag to move, the wheel to
zoom about the cursor, Ctrl-drag (or **Zoom box** and a drag) to enlarge a rectangle, a
double-click on the instrument to center that spot and enlarge it, and a double-click on the
background or **Fit** to refit at the current angle. **Picture only** hides the panels either
side. The named views fit exactly and leave nothing of the mouse behind, so pressing one is
the same picture every time.

**The bookkeeping is in `ViewportCamera`, where it is tested; the window only maps pixels.**
Zoom and pan are a scale and a shift in clip space applied after the fitted frame, so an
untouched camera draws exactly what a still of the same view draws, and the ruler over the
viewport reads the zoomed matrix and stays true. **An orbit keeps the scale and the center
and turns about them.** Refitting at every angle, as a named view does, makes the picture
swell and shrink under the cursor - a 100 mm rod turned end-on is 2 mm across and would fill
the screen - and the test for it uses exactly that rod, against a refit as the control. An
edit's new camera keeps the zoom and pan of the one it replaces, so somebody zoomed in on a
slit to see what an edit does to it stays on the slit.

**Two things the live window settled that a test could not.** Dragging right first turned the
instrument the wrong way: measured on the near corner of a plate, a 25-pixel drag right moved
it 53 pixels left. **That was a mistake, and it was corrected on 2026-12-26**: iso then looked up from
underneath, where a plate's lowest corner is its far one, so the direction had been right and was
turned round on the word of the far corner. When iso was made to look down, on 2026-12-22, the drag was
left as it was. The near side now follows the mouse both ways, in the viewport and on the Surface tab
(`ViewportGestures.TurnFor`), and `TurnDirectionTests` asks the rasterizer which of two points hides
the other and never where a corner is on the screen. Quick strokes from one spot no longer count as a
double click either (`DoubleClicks`). And the orbit's first version
widened the depth to the scene's reach from the center, so nothing would be clipped at a new
angle; breaking that changed no test, and the reason is that it was redundant - the frame's
depth is already twice its largest half-extent, and a box fits in a sphere of the square root
of three times that. It was deleted rather than kept untested.

**And for a month none of it worked, in a window nobody had dragged in.** The gestures are
handled on the panel that holds the picture. The pointer is only over a panel that has a
background; the picture inside is drawn by the compositor and the ruler over it takes no
input, so neither is hit. The panel had `Background="White"` in the markup when the gestures
were written. Deleting the Windows shell wrapped the panel and the new color legend in a
parent, the background went to the parent, and from 2026-11-09 a press, a drag, the wheel
and a double click over the picture went to the parent and did nothing. The comment beside
the handlers went on saying "the panel has a background". Every check of the window since
had clicked buttons and typed values and none had dragged. Found by driving a live window
with posted mouse messages while building a better turn: the picture did not move on the
build under test or on the build before it. The background is now set in code on the line
before the handlers are attached, and `ViewportTakesTheMouseTests` requires that whatever is
given a press handler is given a background first. In a live window with the fix: a
100-pixel drag turns the trap 40 degrees, the wheel enlarges it about the cursor, a
right-button drag moves it, and a double click fits it again. The test reads source; that a
background is what makes a panel take the mouse is the live measurement and nothing a test
here runs.

### A turn is about what the cursor is on

**Turning about the middle of the instrument is right for the whole instrument and wrong for a
detail.** Zoomed in on a slot, the first drag swung the slot out of the picture, because the
pivot was somewhere else. A drag now turns about the point of the model that was under the
cursor when it began, and that point keeps its place on the screen, and its depth, for the
whole drag.

**Finding the point is `ViewportPick`, in the command layer.** It is asked of the composed
picture and the matrix it is drawn with, which are exactly what the window and a still draw
from, so a pick cannot disagree with the picture about where a surface is. The camera is
orthographic, so the line of sight through the cursor is a line of constant clip x and y: a
triangle is hit where the cursor lies inside its projection, and the nearest hit is the one
with the smallest clip depth, as the depth test draws it. About a millisecond on the C-trap's
21,000 triangles and the einzel lens's 48,000.

**Pointing at nothing is still pointing somewhere.** Inside a trap, looking along its axis,
the cursor is over empty space and a person turning the picture there means the trap round
the cursor. A miss takes the depth of whatever drawn point, of a surface or of a line, is
nearest the cursor on screen (in pixels, so the window's shape is allowed for); only a
picture with nothing in view falls back to the depth of the middle of the scene.

**The arithmetic is one line, `c' = P - R'^T R (P - c)`**: the frame's center is carried round
the pivot by the turn (`Framing.CenterAbout`), which holds the pivot's position in the view's
own coordinates fixed. Two things follow from the center moving.

- **The depth has to be measured again.** About the frame's center nothing can leave the near
  and far planes, which is why the first camera never measured it. About one end of a rod
  seen end-on, half a turn puts the far end 150 mm from the frame's center where the frame
  reached 100. The frame's depth is set to how far the box of everything drawn reaches from
  the new center along the line of sight.
- **An edit keeps a frame turned by hand.** Such a frame is not the fit of any view, so
  refitting the edited scene at the same angles and laying the old zoom over it would show a
  different part of the instrument after every edit. The new camera takes the old frame
  whole, with its depth measured against the new scene. A camera that was only zoomed still
  refits, as before, and Fit or a named view is how a person asks for a refit.

**Three things a review of this found, each a view changing when it should not or not changing
when it should.**

- **Every drag is a turn by hand, a few pixels of one included**, and the first version kept
  the frame after any of them whatever the edit did: nudge the view, lengthen a tube, and the
  far end was drawn off the screen where the picture used to refit. Somebody who has neither
  zoomed nor moved the picture is looking at all of it. For that camera an edit that changes
  how far the drawn scene reaches (by more than half a percent, which is inside the eight
  percent of room a frame is drawn with) refits at the turned angles, and an edit that does
  not - a voltage, say - leaves the view exactly where it was. Zoomed in or moved, the frame
  is kept whatever the edit did.
- **A watched run moved a zoomed view.** A watch grows the frame by a union with the run's
  frame, which holds the whole instrument. After a turn about a point the camera's frame is
  centered away from the instrument, so the union was twice as wide and centered between the
  two: the first frame of a watch shrank the picture and moved the detail that had been zoomed
  in on. A camera turned by hand and zoomed or moved now takes the run into its depth, so the
  packet is not cut off by the near or far plane, and changes nothing across the screen. Not
  zoomed, the frame still grows to hold the packet, and Fit holds it either way.
- **The toolbar ran off a narrow window.** It was one row that did not wrap, and the two new
  buttons made it about 1100 pixels long, so at half of an ordinary screen Watch run and Stop
  were past the edge. It is a panel that wraps: at 960 pixels Watch run, Stop and the hint are
  on a second row, and at 1500 it is the one row it was.

**Which button and key mean what is `ViewportGestures`, under `Presentation/`**, tested
without a window: the right and middle buttons always move, Ctrl or an armed box draws a
box, Shift moves, and nothing held turns. A dragged rectangle under six pixels on a side is a
click and not a box.

**Checked in a live window** on the C-trap, by posting mouse messages to it: zoomed in on one
end of the trap with the wheel, two drags from that end leave the end under the cursor while
the trap turns; **Zoom box** and a drag enlarge the rectangle and release the button; a
double click on a rod brings that spot to the middle at two and a half times the size, and on
the background fits the trap; **Picture only** gives the picture the window's full width and
gives the panels back. **Not checked there**: Ctrl-drag and Shift-drag, since the window reads
those keys from the keyboard and not from a posted message; the rule that maps them is the
tested one.

### Clicking an electrode says what it is, and it can be put out of the way

A click that does not travel (under four pixels, `ViewportGestures.IsClick`) asks what is
under the cursor. If it is metal, a card in the corner of the picture gives the electrode's name
and what it holds, with a **Hide** button and, for one ring of a stack, a button that hides the
whole stack. While anything is hidden the card says what, with **Show all** beside it: a
drawing with metal missing has to say so. A click goes through a packet, whose shells are drawn
translucent, to the metal seen through it. Nothing turns during a click, which it did before by
a fraction of a degree.

**What it holds is worked out from the compiled electrode and not read off its color.** The
color is one number, the peak reached off the electrode's first supply. `ElectrodeHolding`
carries every supply with its frequency and phase, a printed board's range, and a line for each
phase of a sequence where the phases differ, with both ends of a ramp: a trap's endcap carrying
a supplementary excitation, or a gate at ground until it opens, holds more than a color can say.

**Hiding changes the drawing and nothing else.** The field and the flights are the instrument's
with the electrode in it. The electrodes left keep their colors, the legend its ends and the
camera its frame, even where the one hidden was at the highest potential. Hiding is by name, so
it outlives an edit, and two field elements that each declare a name lose both.

**The command line has the same two things** (AGT-2). `einzel render still --hide <name>`, as
often as wanted, leaves electrodes out; a name covers the copies of a repeated electrode, so
`--hide ring` is the stack, the rule `detector.collectors` reads names by. The PNG's text says
what was left out, a name that is no electrode's is refused before anything is solved, and
`--json` lists under `holdings` what every electrode holds.

**Checked in a live window** on the einzel lens and the traveling-wave guide: the click, both
Hide buttons, Show all, and a turn with tubes hidden. **Not done**: hiding one of two
elements' electrodes that share a name. Marking the selected electrode in the picture is done;
see the next section.

### Electrodes are moved, resized, copied, removed and added in the picture

**Change** on an electrode's card opens the ways to change it: drag it in the picture, or type how far
along each axis; drag one of its handles to make it larger or smaller; put a copy there; or take it out. **Add electrode** on the toolbar opens a form
with a box for each number the shape needs, filled in with somewhere free. A click on Undo or
Ctrl+Z takes any of it back.

What is written into the model is `einzel electrode`'s (`docs/cli.md`, "Moving and adding
electrodes"), which is also the line the journal keeps: the lines a session journals, run on the
model as it was opened, make the same file (`ElectrodeEditorTests`).

**A drag goes along one axis**, whichever of the electrode's runs most nearly the way the mouse
went (`ElectrodeDrag`). A picture has two directions and an instrument three, so in an angled view a
free drag has no one meaning. It goes in round steps, one, two or five of a decade and at least
three pixels, so a drag gives 1.5 mm; zoom in for a finer one. An axis seen nearly end on is not
dragged along. In a cross-section turned into rings the second axis is outward: whichever side of a
ring is taken hold of, its middle included, dragging away from the axis makes it larger. A mirror image dragged toward the
mirror sends the electrode itself toward it.

**Only while Move is in, and only from the electrode itself.** Dragging anywhere else still turns the
picture, so a person can look round what they are moving, and nobody moves a rod while meaning to look
at it. The electrode's outline is drawn over the metal in front of it, and one covering less than a
twentieth of the picture can be taken hold of by that outline, since a ring inside a tube cannot be
clicked at all.

**A handle stands off each face, and dragging it moves that face alone** (`ElectrodeHandles`). It is off
the metal and not the edge itself, since a plate is often a few pixels thick and there would be nowhere left to
move it by. A ring has four: its ends, its outside and its bore, which can be closed and no further. A rod has its ends and its radius, and a ring in a volume its bore as well; a curved plate's stand on the middle of the plate, and it has one more off each end, which is taken round the plate's axis: that end goes to a whole number of degrees, and to square within three of it, and the other stays where it is. Those two are not there while the plate is seen from its edge. A face seen nearly square on
has none until the picture is turned. The handles are on the electrode and not on its mirror image, whose
box grows with it. The steps are the round ones a move goes in, the line at the foot of the window says how
much larger or smaller, and **Larger by this** on the card does the same by typing. What is written is
`einzel electrode resize`'s, and the line journaled.

The outline stops where the metal does in the picture, at the edge of the box the field is solved in. An
electrode reaching past it, as the lens's middle tube does by 0.2 mm, looks as large as before until its face
comes inside.

**The picture follows the drag where the model is quick to solve.** The metal, the field lines and the
ions' paths are drawn with the electrode where the mouse has it, and the line at the foot of the
window says what the ions do there. It is the picture the drop would give, to the bit
(`MovePreviewTests`), and nothing is written or journaled until the drop. The camera stays still,
so the electrode does not slide from under the mouse; the drop fits the frame again.

Pictures are drawn one at a time, each of where the electrode is when it starts, and the outline is
always where the mouse is. **Quick means a second or less**, judged by the slowest picture since an
electrode last moved: a redraw after a voltage edit adds up fields already held and says nothing of
what a solve costs. Sixteen of the twenty-five instruments draw that quickly on the machine this was measured on, ten in under
150 ms. Three are close to the limit, `linear-ion-trap`, `c-trap` and `stellar-ion-trap`, and `c-trap`, whose first
picture takes longer, follows from its second move on. For the rest, the solved volumes and the largest cross-sections, only the outline moves until the drop. So it is while the ions are being played.

Where the electrode cannot stand - metal at two potentials in one place - the line says why during
the drag, the last picture that could be drawn stays, and dropping it there changes nothing.

**Checked in a live window** on the einzel lens and the segmented quadrupole: a drag that was refused,
one that was made, undo, an added ring, and that ring dragged by its outline inside the middle tube.
The picture that follows was checked in a live window on the lens, by mouse events raised inside it: the
camera and the file unchanged during the drag, a refused place, a drag taken back, one with a cut open,
and the drop. How smooth it looks was not judged: that screen was drawing about four frames a second.
The handles were checked there too, on the lens and on a rod of the segmented quadrupole: sizes made, one refused, a size typed and an undo.
**An electrode is shaped by its corners** (`einzel electrode corner`, `ElectrodeOutline`). **Corners...** on the card puts a round handle at each corner of the outline, and a smaller one between two corners wherever there is room, which makes a corner there when
it is dragged. A corner goes both ways at once, in round steps each way, and what the electrode would be is drawn as it goes, with the ions. Clicking a handle chooses that corner, and the form moves it by typing, adds one after it or takes it out.
A plain ring dragged at one corner is a cone, and a plate a wedge. A box has three outlines, and the form asks which. An outline seen on its edge has no handles, since a drag would mean nothing there.

The drawn surface of a slanted face in a volume is stepped at the cells of the mesh. The field is not: it is solved with the electrode's own distance.

**Not done**: a square handle for a CAD part or for a swept shape that is no ring, moving the points of a curve, and adding any swept shape but a ring from the window.

**A ring in a volume is added like a rod**, by its bore, its outside, its length and the axis it is round. Its last two boxes say where it begins and ends in degrees; between 0 and 90 it is a curved plate, and two of them bend a beam.

**An electrode is turned on its card**, about x, y or z by a number of degrees (`einzel electrode turn`). The row is there for everything in a volume but a sphere, and offers the axes it can be turned about: not the one a rod or a ring is round. It is renamed there too.

**Or by the round handle off its corner** (`ElectrodeTurn`). A drag round the electrode turns it about the one of x, y and z that points most nearly at the viewer, which is the turn it looks like; for another axis, turn the picture first. One turned already about one axis is turned about
another as well. The angle it comes to is a whole number of degrees, and square within three of it; type a finer one. Brought back to where it was taken hold of, it changes nothing. Where another handle is in the way it stands off the next corner. The outline goes round with the mouse, a mirror image's the other way, and the picture follows where the model is quick to solve. Its outline then follows its sides, and so do its square handles: a side is pulled the way it
faces, and the one across from it stays where it is. The sides are called as they were before the turn. A hole cut in it goes along its own axes, which the form says. Only its corners cannot be moved while it is turned. The holes it has turn with it. Checked in a live window: a plate dragged to 17 degrees, dropped, and dragged back to square, which left the file as it was; and one with a hole cut in it, whose hole went round with it.

**A hole is cut from the card, and one electrode is made into a row** (`einzel electrode cut`, `fill` and `repeat`). A cross-section is offered a slit that goes right through its thin side, and a solid a round hole. **Cut a hole...** and **Repeat...** each open a short form in place of the card's other rows, filled in with what is likeliest: a hole
where the ions meet the metal, and as many electrodes as there is room for, up to five, with gaps as wide as they are. A row's count and spacing are then settings in the list. Checked in a live window: a plate that stopped the ions was cut and let them
through, and a ring was made five and undone.

The button that opens these was called **Move**, and nobody would look for a hole behind that. It is **Change**.

**A part from a CAD program is one of the shapes Add electrode offers.** Choose the STL or STEP file and the form says how large the part is and where it sits. The unit of an STL file is asked for, with inches among the
answers, since the file does not say. A file from outside the project is copied to beside the model with the edit. Undo takes the electrode out and leaves that copy.

**The card stands on the side of the picture where it covers less of what it is about** (`CardSide`). That is decided when something is selected, or when its card grows, and kept until then, so the card does not change sides
under the hand.

In a narrow picture neither side is clear of an electrode in the middle, and its handles are then under the card. **The bar with three dots above a card drags it aside**, over the lists beside the picture as well. It stays there until something else is selected.

### Where ions start, end and are recorded can be clicked and dragged

The picture has marked the source, the detector and the recording planes for a long time, and the only way to move one was to find
the setting that placed it. A click on the lines of one opens a card: what it is, where, and which way it faces. **It is dragged from
there by those lines**, or moved by typing how far. A recording plane has **Remove**. There is no Move button to press first, as an
electrode has: a mark is a few lines, so nobody takes hold of one meaning to turn the picture. The hand shows where it can be taken hold of,
and the line at the foot of the window names the mark the pointer is on. Where two stand at one place, as the sources of two kinds of ion may, a click on the one selected goes on to the other.

What is written is what `einzel source move`, `einzel detector move` and `einzel plane move` write (`docs/cli.md`), and those lines are
journaled (`PlaceEditorTests`). A drag goes along one axis and in round steps, as an electrode's does, and the picture follows it. It follows on some
instruments too slow to follow an electrode, because where ions start seldom has to do with the field, and the fields already held serve.

- **A plane with no edge goes only the way that makes a difference.** Slid along itself it would be the same plane, so the card has a box for x alone where it faces along x.
- **It is found by its lines and not by the area inside them**, within six pixels. A detector may be the widest thing in the picture, and electrodes are seen through it.
- **An ion with a source of its own has a mark of its own**, also where two start at one place.
- **What metal hides is drawn over it, paler, while Show hidden ions is on**, and can be clicked there. Seen only in the live window: the einzel lens's source is inside
  its first tube, as most instruments' are, so the first version could not be used on the thing it was for.
- Dragged where it cannot stand, into an electrode or behind the detector, it goes back and the card says why.
- **A magnet is taken hold of the same way**, by an edge of its box, and made larger or smaller by a square handle off each side, which leaves the side across from it. The picture is not made small for one far wider than the ions need: it is framed as far as half the rest of the instrument beyond it, and drawn on past the edge.

**Checked in a live window** on the einzel lens, by mouse messages sent to it: each of the three clicked and dragged, one refused, a cut open, a wrong distance typed,
a plane removed, and an undo.

**A detector's size is changed by the square handle off its edge**, or typed in the box on its card, and **No edge** has it collect wherever its plane is reached (`einzel detector size`). The handle is where
the view shows the ring widest, and goes to the other end where the round one is in its way. One with no edge has no handle, since there is nothing to take hold of: typing a radius gives it one. Pulled in past the middle it stops one step short of nothing.

**Each is turned by the round handle at the end of the line from it**, which swings the way it points. It goes in whole degrees about one of the model's axes, and onto an axis within three degrees of one. The ions follow as they do for a move. The card
has the direction as numbers. Either is journaled as `einzel source|detector|plane turn --facing`.

### What an electrode holds is set on its card

Under what a selected electrode holds there is a box for each part of it: its potential, and an amplitude for each generator of its field.
Enter or **Set** changes that electrode and no other. It is `einzel electrode set` (`docs/cli.md`), journaled as that line, and where the
value comes from a setting other electrodes use too the card says which one to change for all of them. A generator the
electrode is not connected to has a box with 0 in it, so an electrode that was just added can be given RF. A box takes a formula as a setting's does,
`= rod RF`, so four rods can follow one setting; the formula is shown under the box's name. In a field with no
generator at all the box is there too, and filling it in makes one at 1 MHz: the card says so, and the frequency is under Instrument from then on. A ring of a stack whose rings
differ has no box, and the card says where they are changed.

### The phases are edited in the Sequence tab

Each phase is a name, a time and the settings it changes, in boxes: what a setting is as the phase starts, and what it has reached at the end where it
ramps. **Add a phase** makes one after the last, **Add after** one in the middle, and either starts as the phase before it ends. **Change a
setting...** lists what the phase could change and does not. The bars are the times in proportion.

Every edit is `einzel phase` (`docs/cli.md`), journaled as that line, and undone like any other. One that would leave the model invalid is not made
and says why above the phases. `SequenceTabTests` makes eleven changes, runs the eleven journaled lines on the model as it was opened, and
compares the two files. Checked in a live window on `tims-front-end` and the einzel lens, by events raised inside it.

### The ions, the gas, the flight and the field are settings too

**Above the list of settings are five groups: Instrument, Ions, Gas, Flight and Field**, and a sixth, Phases, where the instrument is operated in steps. Instrument is what the author of the model declared to be
changed, and was all there was. In twenty of the twenty-five shipped instruments that does not include the ion's m/z, so what another
ion does could not be asked without a text editor. The others are what every model gives (`ModelSettings`): m/z, charge, energy, where the
ions start and which way they head, how many and how spread; the gas, its pressure and molecule, and the mobility where a density is
followed; how long a flight is followed, whether the ions push on each other, and where the detector is and which way it faces. They are tried on the picture, kept, undone and searched for like any other setting, and journaled as `einzel outline --set`.

- **A value that is one of a few words is chosen from a list.** A gas chosen for a model with none comes with nitrogen's mass and cross section and a
  pressure that kind of collision is for, in the same edit, and the line under the list says so. Alone it would be a model that
  does not validate. The same goes for ions that push on each other, which have to be several and take up some room. The
  command line sets only what it is told.
- **Phases** is how long each phase lasts and what each sets, which the Sequence tab edits as well. They are listed here so that they can be tried on the picture and
  scanned: the delay before a pulse is `sequence/0/duration`. A setting that every phase gives a value of its own changes nothing where the model gives it, so its row says
  "each phase sets this: see Phases", and Scan offers the phases' values in its place.
- **Following a density in place of each ion is a choice in Gas**, "what is followed". It comes with what it needs: a gas at 1 mbar where there was none, a
  region over the solved cross-section that ends at the detector, a packet a few cells wide where it had no width, and long steps. With the short
  ones, which are the format's default, the einzel lens was estimated at 9 hours. Each is a setting to change, and choosing "each ion" again
  leaves the gas and the region. A model solved only as a volume does not offer it.
- **Field** is what a model gives about its field and its author did not make a setting: how strong a uniform one is, electric or magnetic; an
  ideal mirror's or quadrupole's voltages and sizes; the frequency and the waveform of each generator, and a square wave's share of the cycle; and the
  box a solved field is worked out in, with **the mesh cell size**. Setting that to half, and seeing whether the answer moves, is how an answer is shown
  not to be the mesh's, and Scan offers it by name. What the metal holds is not here: an electrode is clicked in the picture, and a timed state is on
  the Sequence tab. In Gas, **gas flow** is how fast the gas itself moves. `FieldSettingsTests` holds that every number a shipped model writes in its
  field has a row, except those of its metal, its timed states, how far a solve is taken, a tilt of the whole cross-section and the axis a radius starts at.
- **What is drawn at random is a setting.** Where several ions are flown, **random draw** says which set of starting places and speeds they have, and in a gas
  **random collisions** which collisions they meet. Another number, or a few, shows how much of an answer is chance. **ions start over** spreads their
  starts, as through a gate left open, and **energy offset** flies them all a few percent off. A mobility that is given has how it changes with the field
  and how strong a field it holds to. Each is listed only where it does something.
- **A value worked out from the instrument's settings** is listed with its formula and "under Instrument", where it is changed. One that is exactly
  one of them, which gives nothing else, has a box all the same, and the line under it says which: typing there changes that setting.
- **An emptied box** takes a value out of the model where it may do without: a detector with no radius has no edge.
- A model that declares no parameters opens on Ions, not on an empty list.

**Checked in a live window** on the einzel lens: an m/z tried and kept, 25 ions with a width, a gas chosen and undone, space charge turned on.

**One model starts where another ended.** In Ions, over the settings, **Start from recorded ions...** lists what the project's other runs have recorded,
as "the 40 ions going through exit in trap", and **Use them** starts this model's ions from those chosen. They are put where the model's ions started and
turned to set off as those did, unless **Leave them where they were recorded** is ticked. The settings listed are then those a recording has: where its
middle is put, how far it is turned, how many ions it stands for and when its clock starts. **Describe them again** goes back to a cloud of the same mean and
widths. Where nothing is recorded it says how to record some. It is `einzel source` (`docs/cli.md`), journaled as that line.

**Recording ions on their way is a button.** In Flight, over the settings, **Record ions at a plane** adds a plane half way to the detector, drawn as an
open square with an arrow the way through it. Its name is typed beside it, and its place and the way through it are settings below, so it moves on the
picture as they are changed. After a **Run**, Results says of each plane how many ions went through it and how many came back, when, where and with what
energy, each with its spread, and says so where none did. It is `einzel plane` (`docs/cli.md`), journaled as that line. A model whose ions push on each
other, or that follows a density, has no single ion to record, and the button says that.

**A magnet is a button.** In Field, over the settings, **Add a magnet** puts a box with a magnetic field in it half way to the detector, strong enough to turn the model's ion by about 30
degrees. It is drawn as the edges of the box with an arrow the way the field points, and is clicked and dragged by those edges as a detector is. Its card says how strong it is, where
its sides are and the radius of the circle the model's ion goes round in it; **Strength and sides...** goes to its settings. Those are called by the number of the field and not of the magnet, so the list says
which that is. It is `einzel magnet` (`docs/cli.md`), journaled as that line (`MagnetsViewModel`, `MagnetCommandTests`).

**A second kind of ion is a button.** In Ions, over the settings, **Add another kind of ion** flies one more beside what there is, a fifth heavier until
its m/z is changed below. Where there are several each has its name in a box, which is what its results are reported by, and a **Remove**. Down to one, the
model has one ion again, with no name. Each is `einzel ion` (`docs/cli.md`), journaled as that line and undone like any other; one that would leave the model
invalid is not made and says why (`IonKindsViewModel`, `IonKindsTests`).

**A setting is worked out from others by typing a formula in its box.** `= bore radius / 2` in the box of the gap has it follow the bore from then on. An equals
sign is what a spreadsheet takes, and the names are the ones in the list, in words or as the model spells them; while a box is being typed in, the line under the list
gives an example with a setting of the same unit. The row then has a wide box with its formula, beside what it comes to: another formula replaces it, and a number typed over it
sets it by hand again. The calculated values a model came with have the same box, since they are settings with formulas and nothing else. **+ add a setting** makes one of
your own from a name in words, a value and a unit, for the formulas of others to use, and one that nothing uses has a **Remove**. Each is
`einzel parameter` (`docs/cli.md`), journaled as that line. One that does not work out is not made and says why (`ModelTreeViewModel`).

Tying a setting turns **show calculated** on, or the row just typed in would vanish from the list. The settings under Ions, Gas, Flight and Field take numbers only: they are
the model's fields and not its parameters, and what one is worked out from is still changed under Instrument or in the Text tab.

**What a flow calculation gave is a button too.** In Gas, over the settings, the flow and the pressure each have **From a file...**, which takes VTK
ImageData. It is read before the model changes, and the line under it says what it holds: which array, from how much to how much, over which place,
so a box in millimeters taken for meters is seen. **What the file does not say is asked, and nothing is chosen beforehand**: which array where
several could be it, and always the unit of a pressure, because millibars read as pascals are a gas a hundred times too thin that looks like any
other. A file outside the project is copied to beside the model, which is said, and is not left there where the change is not made. A large file is read
while the window goes on answering. **Remove** has the gas be the same everywhere again, or still where the model gives it no velocity, and leaves the
file. Each is `einzel gas` (`docs/cli.md`), journaled as that line (`GasFilesViewModel`, `GasFilesTests`).

### The model's text can be edited in the window

**The Text tab is the model's document**, for what the settings do not reach: a polygon's corners, for one.
Type in it, and **Keep** (Ctrl+S) makes it the model, redraws it and is one thing to undo; **Put back** drops what was typed. Nothing is written before
that. Undo and every change made elsewhere in the window are followed in the text (`ModelTextViewModel`).

- **What is wrong is listed with its line** as you rest from typing, and a press on the line goes there. Text that is a model and does not validate can be
  kept, as a value typed in the settings can. Text that is not a model cannot, since no other part of the window would have anything to show.
- **The place the cursor is in is explained** under the text: what it is, and what may be written there, from the format itself. `einzel schema --field source/cloud` prints the same.
- **Typing is not lost by accident.** Closing the window or opening another model with something not kept says so, and does it when asked again. Text begun before a change was
  made elsewhere says that keeping it replaces the change, and does it when asked again.
- An edit that `einzel outline --set` can make is journaled as that. Any other is journaled as an edit no command reproduces, as it always was for a change to the file.

**Checked in a live window**: a name misspelled, its line gone to, a refusal, the window's close stopped once, a number typed, kept with Ctrl+S and undone.
**Not done**: colors for the text, names completed as they are typed, and the picture following the text before it is kept.

### A setting is tried on the picture before it is kept

**Click a setting's value and change it, and the picture changes with it.** Type a number, step it with
the up and down arrows, or drag the slider that appears under the list. The line at the foot of the
window says what is being tried and what the ions do there. **Enter keeps it** (so does leaving the box,
as before), and so does letting go of the slider; **Esc** goes back to the value and the picture there were.
Before this a value did nothing until Enter, and finding the voltage that focuses was typing, waiting and
typing again.

What is drawn is the picture there will be once the value is kept, to the bit. Until then nothing is written,
nothing is journaled, and a whole slide is one line in the journal and one thing to undo (`SettingTrialTests`). A value the
model refuses says why, with the last picture that could be drawn left up.

**Two reasons a picture can follow**, both measured and neither asked of the model's type:

- The model draws in a second or less, by the rule a dragged electrode follows. Every setting is then tried.
- The value is a voltage, and the fields the session holds add up to it. That takes no solve, so a volume follows its voltages
  when it is far too slow to follow a size. It is found out by trying: `HeldSolves.Try` with solving not allowed stops
  where a solve would begin (`NotHeldException`), which is remembered until the next redraw. A voltage on a slow
  model that was not solved for on its own waits for Enter once and follows from then on.

Otherwise the picture waits for Enter and the line says so: a solve once started is not stopped, and one begun by a slip of the
keyboard would run for minutes beside the one asked for. For the same reason a value that makes the mesh much finer is weighed before
it is solved, by the arithmetic `einzel estimate` does (`HeldSolves.Growth`), and waits where the picture would take over two seconds.
**What one setting costs is held against that setting alone**: a fine mesh tried once and taken back leaves the voltages and a
dragged electrode following as before.

Of the twenty-five instruments sixteen follow any setting on the machine this was measured on, and four large volumes,
`linear-ion-trap-3d`, `astral-3d`, `compact-astral-3d` and `ion-processor-3d`, follow a voltage in 0.3 to 0.9 s where a
size takes 2 to 3 s. The other five, `lcq-ion-trap`, `pnnl-ion-funnel` and the three TIMS models, take longer than
that to fly their ions and wait for Enter.

**A picture only being tried uses the held fields and adds nothing to them** (`SolveReuse.Purpose`). Kept, five sizes
tried would have pushed out the fields of the model they were tried on. The card of a clicked electrode says what it holds in the
picture on the screen, tried or kept.

**The slider goes as far each way as the value is from zero**, within its bounds, in steps of one, two or five of a decade
(`SettingRange`). From bound to bound, a lens at 500 V allowed 20 kV either way would move by a hundred volts a pixel. It keeps its
range while the value is on it, and is made again round a value typed past its end. The arrow keys go on past the end by the same step, to the
setting's own bounds. It does not take the cursor from the box, since leaving the box is what keeps a value.

Not while the ions are being played or a run is going. Typing rests for 0.3 s before it is drawn, so 350 is not drawn as 3 and 35 on the way.

**Checked in a live window**, by keys raised in it and mouse messages sent to it: the lens, the plates in a volume, the plates at a mesh that takes 3 s, and
`linear-ion-trap-3d`. **Not done**: trying a setting of the sequence, or two settings at once.

### The electrode clicked is marked, the stop marks have a key, and the picture can be saved

**The others fade, and the one clicked keeps its color.** An electrode's color stands for its
potential, so tinting the selected one would draw a voltage it does not hold beside a legend
saying what the colors mean. Every other electrode is drawn 0.85 of the way to the background
instead (`ViewportPicture.Faded`), and a magenta box goes round the one clicked
(`ViewportPicture.Highlight`, a color on neither ramp and none of the stop marks), drawn before the metal as the rims are, so an electrode found by clicking through a cut
or between rings can be found again once the cursor moves. A printed board's pieces lie end to
end and get one box; a mirror image across the instrument gets a box of its own. Selection is by
element and name together, since a name need be unique only within one solve. A click on the
background clears it.

**The crosses where flights stopped have a key under the picture**: green arrived, red lost,
amber still flying when the time ran out or given up on by the calculation, each with how many drawn flights ended that way, and only those that occur
(`ViewportPicture.StopKey`). Three categories, not a ramp, so a swatch and a word each. Green,
red and amber read as good, bad and a warning, and to nobody as "the integrator stopped first".

**Save...**, **Picture** writes the picture on the screen to a PNG at the viewport's size in device
pixels, by `einzel render still` with the camera spelled out (`--camera`), the electrodes hidden,
the cut with its side (`--cut-keeps`) and the face its lines are on (`--cut-lines`) and the
see-through toggle, and the journal keeps that line.
A view turned and zoomed by hand had no command spelling until a still could take a camera
(Amendment 25), and running the line again writes the same file, byte for byte
(`SavePictureTests`). The PNG is solved afresh rather than from the fields the session holds for
its redraws: a field added up from held ones is within the solve's tolerance of a fresh one and
says so on the picture, so a save from held fields would not be the picture its own line draws.
A line measured and an ion selected are in it, by `--measure-mm` and `--select-ion`, and in a film as well.
It does not carry the box round a selected electrode, which marks a question asked of the window
and not anything about the instrument. **Nor a watched run's packet**: a still draws the model's own
instant and has no spelling for a frame of somebody's run part way along, so after a watch the
status line says the file shows the model's instant and not the frame on the screen.

**Looked at in a live window**, on the rectilinear trap: the key read "arrived 1016, lost 984",
and a click on a side plate put its card up and faded the rest. That is what changed two choices.
At two thirds of the way to the background the gray plates went from 67 to 105 of 255 and the
plate clicked could not be told from them, so the others go 0.85 of the way; and the box was drawn
in the picture's ink, on the plate's own edges beside the darkened rims, where it could not be
seen at all, so it is magenta. The Save picture dialog was not clicked live; the save itself is
tested without a window.

### Cutting the instrument open

**Cut** takes away the metal on the viewer's side of a plane and colors the plane by the
potential on it. A bar under the picture chooses the plane (`xy`, `xz` or `yz`), slides it along
its normal and turns it to keep the other side. `einzel render still --cut <plane>
[--offset-mm d]` draws the same picture (AGT-2). The work is `CuttingPlane` in the command layer;
the bar's decisions are `CutControl`, tested without a window.

**The colors are the legend's.** The plane is on the scale the electrodes are painted on, and it
is lit evenly, so a color on it can be read off the bar below. The legend then has one potential
row. The equipotentials on it are spread over what this plane has. Metal the
plane passes through is drawn dark, a shade that still leans to its potential's hue. A click on it
names the electrode, as a click on its surface does.

**One field.** The plane is sampled by the code that samples `einzel render surface`: metal at
what its conductor holds, the field held to what the conductors can give it, nothing outside
what was solved. The scene keeps the field it was drawn from (`ViewportOutcome.Probe`), so cutting
solves nothing and the slider reads a field already there, in the background, one plane at a
time.

**Five choices about what is drawn.**

- **The plane is as large as what is drawn of the instrument**, within what was solved. Over the
  whole of a solve's box it ran off the window, which is framed to the instrument.
- **With no offset given it is through zero where the instrument is built round zero**, and in
  its middle otherwise. The middle of the three-section trap's drawn box is 2.4 mm off its axis,
  where the plane cuts the rods and misses the ions.
- **It is read a millionth of the instrument beside the place asked for.** A slotted rod is two
  halves that meet on the instrument's middle, and exactly there a point is in either half or
  neither by a rounding. The kept half's own face on the seam is left out, since the plane shows
  that metal and two surfaces in one place come through each other in stripes.
- **The flights are drawn in front of the plane they run along.** Half the ions of a beam on the
  plane are a hair behind it. All of them are moved forward by how far behind they come, up to 3
  percent of the plane's length. Looking square at the plane, nothing has moved.
- **The side is chosen when the plane is**, toward the viewer, and then kept. Chosen at every
  turn, the metal would change sides as the camera passed edge-on. Pressed before the first
  picture is drawn, it opens toward the view the picture will be framed in. The equipotentials, now drawn
  on the plane, stay on the viewer's face when **Other side** is pressed.

**The scale holds what the metal holds then.** The electrodes are painted by their declared
potentials and the plane is the field at the instant drawn, in a sequence's first phase. Where
that phase, or a second supply, takes the metal past what was declared, the plane's scale runs to
what it holds and the legend gives the two separately.

**Nothing asked for is lost, and nothing found is kept quiet.** A cut is made beside a redraw
that makes its own, so a slider moved or a cut closed at that moment could fall between the two;
`CutControl.Owed` counts what was asked against what was answered, and the window asks again as
the redraw ends. What sampling the plane found (a conductor the field disagrees with, points
refused) is named under the slider, with the words in its tip.

**Checked in a live window** on the C-trap and the three-section linear ion trap: opening,
sliding, changing planes, turning round, and clicking metal. **Not done**: an instant other than the
first, and a sharper edge to the metal, which is drawn by 401 samples along the plane and is a stair at that step.

### A cut at an angle

Two sliders under the first tilt the plane about each of its own axes, up to 85 degrees either way in
steps of 5, and **Face me** turns it to face the viewer squarely from wherever they are looking. **Straighten**
takes the tilt off. `einzel render still --cut xz --cut-tilt 0,45` is the same: degrees about the plane's
first axis and then its second, counterclockwise looking back along each. For a quadrupole along z that one is the plane
between the rods, which no coordinate plane reaches.

- **The plane turns about the middle of what it cuts**, zero where the instrument is built round zero.
  The first slider still says where it crosses the axis it was named for, so tilting a cut opens the
  instrument where it was already open.
- **Face me takes the coordinate plane nearest to the view and tilts it**, so each turn is under 46
  degrees. Where that is the plane already chosen it stays where it was moved to; another starts in
  its middle. It opens toward the viewer.
- **The picture does not move as the plane tilts.** A plane across a diagonal reaches the corners of
  the box round the instrument, past everything else drawn, so its own corners can leave the window;
  **Fit** and the named views take them in, as a still of a named view does, and an edit after that
  leaves the picture where it was.
- **A beam the plane passes through is drawn where it flew**, to within its own width. On a coordinate plane
  the flights are moved forward by how far behind the plane they come, and a beam that a tilted plane
  crosses is behind it by up to half its length: at 5 degrees the lens's ions were drawn 5 mm out,
  on the wall of its bore. On a tilted plane the beam's own line is found first, and what counts is
  how far the ions are behind that. The part of the beam behind the plane is hidden by it.

Checked against arithmetic the cut has no part in (`ViewportCutTests`): the plane is where its turns,
written out in the test, put it, colored by a uniform field's formula; the middle tube of the lens cut
at 30 degrees shows a ring larger by one over the cosine; the diagonal of the quadrupole is within
0.05 V of ground with 100 V on the rods; and what the two sides keep adds up to all the metal.

### The cut colored by the field's strength

**Field strength** on the cut bar colors the plane by how strong the electric field is there
instead of by the potential: where the ions are pushed hard, and where nothing pushes them. The
whole field and not its part in the plane, read at every node where the potential is read: a
gradient of the sampled potential would leave out the field along the normal, which on a plane laid
across a beam is most of it. Zero inside metal, which is the field there.

**A ramp of its own**, pale yellow through orange to dark brown (`ColorRamp.Strength`), because the
other two are taken: viridis by the flights' energy, drawn over the plane, and blue-gray-red by
potential, which the electrodes on the plane keep. Pale at the weak end, so a plane where there is
no field reads as nothing against the white it is drawn on. The equipotentials stay on the plane,
in gray.

**Logarithmic over three decades, topped at the 99th percentile of the plane's field.** A field is
singular at a sharp edge and nothing at a saddle: on the einzel lens's axis plane the largest
strength is 7.5e5 V/m and the 99th percentile 1.3e5, so a linear scale topped at the largest would
paint the tube ends dark and the rest of the plane pale. A node past the top is drawn at the dark
end, and the legend's row says so with the two ends in V/m. `render still --cut-color field` draws
the same, and a saved picture's line has that flag.

Checked against closed forms the cut has no part in: in a uniform 2 kV/m field the strength is
2000 V/m at every node of a plane the field lies in and of one it crosses, and on the lens's axis
plane, where the field has no part along the normal, the strength read at 412 nodes clear of metal
is the gradient of the sampled potential to 1.5 percent (`ViewportCutTests`). Like the potential,
a driven field is shown at the start of its first phase. Looked at in a live window on the einzel
lens, side view: the toggle, the plane, and the legend's row reading 130 to 130088 V/m.

### The Surface tab: the potential as height

The window has a **Surface** tab, which §16 does not ask for: it draws the potential on a plane as height above it - SIMION's potential-energy
view, which `einzel render surface` has drawn from the command line since it was built. The plane
(the one the model suggests, or `xy`, `xz` or `yz`), its offset in millimeters (empty for the
middle), whether the height is the potential or the potential energy of the model's ion, the cycle
mean of a driven field, and the view are chosen in the tab; **Draw** asks for it.

**The picture is the command's.** `ShellSession.SurfaceAsync` runs `SurfaceCommand.Execute`, which
composes, rasterizes and writes the PNG where the command line writes one by default - the
project's `figures/<model>.surface.png` - and the tab draws what it shows with the same
`SurfacePicture`. The journal keeps the line with no `--out`, and running it again writes the same file
byte for byte (`SurfaceTabTests`). What a person types is checked in `SurfaceViewModel`: an offset is
a number of millimeters or nothing, and a refusal says what was typed. The height's two words are
the command line's own (`SurfaceHeight.Spellings`). The line under the picture gives the plane, the
height's range, and the codes of what qualifies it (`SurfaceOutcome.WarningCodes`). An edit marks a
picture shown as of the model before it - and so does an edit made while the picture is being drawn,
since the tree stays open during a draw: the tab counts edits and a draw asks, when it ends, whether
any came since it started (`SurfaceViewModel.EditedSince`). Opening another model clears the tab,
and a draw of the last model that ends after that is not shown.

**It turns with the mouse, drawn by the command.** Solving the field, sampling the plane and
composing the mesh do not depend on where the surface is looked at from, so they are done once
(`SurfacePicture.Of`) and a view is a projection and a raster of what is held: 14 to 30 ms for the
einzel lens and 26 to 82 ms for a driven quadrupole at 400 and 800 pixels across. This section used to say a turning surface would
need the viewport to draw it; it needs no second drawing at all, and so has none that could differ
from the file. While it is dragged it is drawn at most 640 pixels across, and when the button is let
go at twice the tab's width in device pixels. A view chosen from the list is drawn at once, and a
double click goes back to it.

**Save view** writes the file as the surface is turned, and the journal's line has the angles as
`--camera az,el`, which running writes the same file (`SurfaceTabTests`). The field is not solved
again for it, unless the model, a file it reads or what was asked for has changed since
(`SurfacePicture.IsOf`). The field itself is not kept: a volume's is hundreds of megabytes. In a live
window on the einzel lens a drag of 60 steps over 1.9 seconds drew 60 frames.

**The ions run over it** (`--ions` on the command line), unless **drawn over it** is unticked. Of more than a hundred, a hundred are drawn, some of every species. They are
flown once, when the surface is drawn, so turning the picture and ticking the box fly nothing again:
100 ions over a trap's surface still turned at 58 frames in 1.9 seconds. The line under the picture is about the
picture shown (`SurfacePicture.Shown`), so what qualifies the ions goes when they do. A surface drawn with the box
unticked holds no flights; ticking it then says they are not flown yet, and Draw or Save view flies them.

**They are black, or colored by m/z or by outcome** (`--color-ions mz` or `fate`), chosen beside the box, with the key above the
picture and how many ions were flown of each color. It is a choice of its own and not the viewport's, which starts at energy, and energy
is what the height already shows. Choosing draws the same surface and the same flights again: a colored bundle turned at 43 to 53 frames in 1.9 seconds.

### The window in the words of somebody looking at an instrument

Opened as a newcomer would open it (2026-12-22), the window worked and spoke like a command line.
Its heading was a path, its status the command the journal kept (`einzel render section C:\...\lens.json` then), its first tab an
empty journal, and its results began with three rows saying what the run had not produced.

- **The heading and the status say what is in the picture** (`Words`): "einzel-lens.json, 3
  electrodes" and "Of 24 ions drawn, 13 reached the detector, 11 were lost." The commands are where
  they were, on the Journal tab, which is last now; **Undo** is in the toolbar and on Ctrl+Z.
- **The settings** are named in words (`boreRadius` is "bore radius"), found by a search over
  names and meanings, and explained under the list while one is being typed into. Calculated
  values are left out until **show calculated** or a search asks for them, and are shown in the
  unit they are declared in: 12 mm, where it said 0.012 m under a box in millimeters. A plain
  number no longer carries the unit 1.
- **Results** list everything with a number first and everything without one after, still with
  the reason for each: nothing is hidden, and nothing that is absent comes before what was
  measured.
- **Side, Top and End are turned to the way the instrument runs** (`ViewportPicture.ViewsFor`).
  Side was a fixed axis, and on the Ion Processor, which is built along z, it showed the end plate.
  An instrument runs along z where its metal and its flights reach half as far again along z as along x or y, so that
  one thin ring is seen from its side; a
  cross-section's drawn depth does not count. `render still --view` keeps its fixed axes.
- **3D and Top look down.** They had looked up from underneath since the first viewport, and
  every test of a view compared pictures made with the same matrix (`docs/rendering.md`).
- **The controls on the white side use the light theme.** The cutting plane's chooser wrote in
  white on pale gray.

### The ions are on show when a model opens, and there is somewhere to start

**An instrument is metal round a beam**, so a solid picture of one shows no ions, and opening the
einzel lens showed three tubes. The part of a flight that metal hides is drawn as a pale line over
the metal, from the start (`ViewportPicture.ThroughMetal`; **Show hidden ions** turns it off, and
a key under the picture says what the line is). One pale color and not the flight's own, while the
flights are colored by energy (by m/z or by outcome it is a paler form of their own, below): the
energy ramp is dark, and disappears on dark metal, and a line that is not where it looks to be has
to look different from one that is. It is a layer drawn only where one listed before it is in
front (`PictureLayer.Behind`), and it is listed straight after the metal, so that a flight
passing behind another is not taken for one behind metal. `render still --through-metal` draws the
same; without the flag a still is what it was, to the byte.

**See through metal was washed out, in the window only.** Translucent metal was blended into the
frame's own opacity as well as its color, the window then blended the frame over its white page,
and grounded tubes all but vanished. A still has nothing behind it and was right, which is how the
two pictures of one composition came to differ. Nothing in the tests can see this: it is the
window's GL state, looked at in a live window before and after.

**With no model open the window is a start page** (`StartPage`): the models opened last
(`RecentModels`, six, in a text file in the person's local application data; one that cannot be read
or written is an empty one) and every shipped template with its first sentence. It was a blank
white page over a line of small print.

**An instrument of one's own starts from a box.** Ahead of the instruments the page offers three templates whose
names begin with `empty-`: a round box, a flat one and one in three dimensions, each grounded, with one electrode
and an ion, and each running as it is. They are first under **New...**, **From a template** too. `StartPage.IsBox`
goes by the name, so another one shipped later is offered with them.

### The ions can be played

**Play ions** on the toolbar draws the ions on their paths and lets the time run: **Pause**, **Step on**, **Step
back**, a slider over the whole flight and speeds from a twentieth to four times. The flights are the ones already
drawn, so nothing is solved or flown and it starts at once; the paths go faint, and the marks where flights
stopped appear as each ion stops. `PlaybackControl` holds what a person does to the time and `FlightPlayback`
in the command layer where each ion is, so both are tested without a window.

- **Each ion trails a short piece of its own line**, narrowing away from it (`FlightPlayback.Trails`): a dot does not say which
  way it goes, and paused nothing else did. It is what the ion flew in the last 0.6 s of watching at the ordinary speed, and
  never more than twelve of the dot's radii, or an ion held in a trap would scribble over it. Past 400 ions there are none:
  they hide the packet's shape, which is what so many are drawn for. Looked at in a live window on the lens and on 12 to 400 ions; how smoothly
  they move was not, since the screen was locked and nothing on it was redrawn more than four times a second.
- **Under the slider is the instant, the phase, how many ions are in flight and the rate**, always: how
  much slower than the ion this is cannot be seen from watching it.
- **An edit leaves the instant where it was**, so the effect of a voltage on the packet at the slit is one edit away.
- **Save...**, **Picture** while the ions are drawn saves them, at that instant (`--ions-at-us`), and **Save
  film...** writes them moving, in this view and at this speed, to a GIF (`einzel render film`). Both
  are journaled as the line that makes the same file.
- A density has no ions with places, and the button is off for one.

**Checked in a live window** on the rectilinear trap's 2,000 ions: playing, pausing, stepping and running to the
end. **Not done**: ions of a watched density run, which are none.

### The ions can be colored by m/z or by what became of them

**Color ions by energy | by m/z | by outcome**, beside **Show hidden ions** (`FlightColors`). It colors the
flights and the ions played along them, and the picture and film saved are colored the same
(`--color-ions energy|mz|fate`).

- **By m/z** each value in the picture has a color, and a key under it gives the value, the name the model gives
  the ion and how many flights it has. The colors are spaced by order and not by value: isotopes a dalton
  apart beside an ion a thousand daltons away would otherwise share one.
- **By outcome** a flight has the color of the cross where it stopped, whose key was already there.
- **Behind metal the line is a paler form of the flight's own color.** The one pale yellow it is by energy left
  most of a mass filter's picture, which is metal round a beam, saying nothing of either.
- **The red of a lost ion is darker, and the amber yellower**, on the crosses as on the lines. The red was
  as light as the green, and the same color to a reader who does not tell red from green (3.8 apart in OKLab
  times a hundred, simulated; 8.5 now). `FlightColoringTests` computes it.

**It needed the species to be drawn.** A model with several `species` flown as trajectories was refused by the
viewport and by a still, so there was no picture with two masses in it. Each species is now drawn as `run` flies
it: from its own source and seed, on its own collision streams, and pushing on the others under `"spaceCharge": "direct"`. Every
source is marked. `render section`, `render animation`, `preview` and the regime profile still take one ion.

**Checked in a live window** on a segmented quadrupole with four ions, two of which are lost to the rods. The same
look found the play bar's rate squeezed to a word a line and its speed chooser over **Save film...** at the
window's own opening size; its rows now wrap, and the slider has one to itself.

### A warning is a sentence, and what to do

A warning was shown by its code - `mesh.not-in-interval` beside a flight time, `spacecharge.ignored` at the
end of the status line - which is what a script branches on and not what a person asks. The window now says
"The error from the mesh is not counted in any uncertainty here. Check mesh, on the Results tab, works it out again at half the cell size and says how far each figure moves."

- **None is left out.** Each tab lists every warning it did, what is wrong first and what is only for the
  record last and dimmer. **Details** opens the engine's own message, which has the numbers, with the code.
- **Beside a figure** are the sentences that qualify it; the rest are in its tip.
- **The status line** has the first thing that makes a result unreliable, with what to do, and how many more there are.
- `WarningNote` decides the order and `WarningWords`, in the command layer, has the words, because `einzel
  report` writes them on its page too. A test holds the table to every warning code there is, both ways.

### What the pointer is on

The foot of the window, at the right, follows the pointer: `x 12.50, y 3.00, z 0.00 mm · -25 V, 2 V/mm`, or
`rodYPlus: 0 V DC, -500 V amplitude at 1 MHz` over metal. Reading a voltage somewhere took `einzel probe` before,
with coordinates worked out by hand.

- **A place on the screen is a line through the instrument**, so something drawn has to say which point of it is
  meant: the metal pointed at, the plane the instrument is cut on, or - with neither - the plane z = 0, which the
  lines of equal potential are drawn on. Seen within six degrees of edge on, that plane does not say where along
  it the pointer is, and there is no reading. Nor is there one beside everything that is solved.
- **The numbers are `einzel probe --at-mm`'s for that point**, from the field the picture was drawn from, so nothing
  is solved: 3 ms a reading on the ion funnel. A field that varies in time is read as it starts, and says so.
- **Digits follow the zoom.** One more is written for every tenfold, since a place cannot be told from its
  neighbor more finely than the picture shows.
- `ViewportReading`, in the command layer, decides all of it; the window has one text to put it in.

### Measuring a distance

How wide is that gap? The picture had a ruler in its corner and the coordinates under the pointer, so the answer was a subtraction by hand, or a search
through the settings for a number that may be a formula. **Measure** is pressed and two places are clicked. The line between them is drawn with its length, and a card says what it goes between
and how far along x, y and z. After the first click the line follows the pointer. A third click starts another, and **Done** or Esc puts the tool away.

- **An end within seven pixels of an electrode's edge is on the edge.** A pixel of a whole lens is 0.2 mm, so two clicks by hand would read 5.8 for a gap of 6. The face is where
  the model declares it: a round rod is drawn with flat facets, a little inside its own side, and a bore read off the drawing would be a little wide. A curved bore, as an ion trap's ring has, is taken on its curve.
- **Between two edges the length shown is the declared one**, 0.25 mm and not 0.3, whatever a pixel is worth. Between places taken by hand it is rounded to what the picture shows.
- **The face taken is the one that can be seen.** Square on, the front and back of a plate are at one place on the picture. On a cut, an end stays on the cut.
- **The middle of a mark is taken the same way**, so where the ions start, or a detector, can be an end. Elsewhere it is the point the foot of the window reads: on the metal, on the cut, or on the plane z = 0.
- **While it is out, a click only measures.** Nothing is selected or taken hold of, so a click meant for an edge cannot move the electrode. Dragging still turns the picture, and the
  line stays with the instrument, so the second place may be on its far side.
- **Field along it** puts the two ends in the Line tab, and shows the potential between them.
- An edit takes the line away, since what it went to may have moved.

`ViewportMeasure`, in the command layer, says which place a click stands for, and `MeasureTool` what each click does. Nothing is journaled, as nothing is
changed; `einzel probe --line-mm ... --to-mm ...` gives the same length.

**Checked in a live window** on the einzel lens, from the side and cut open, where its 6 mm gap reads 6 mm, and on the linear ion trap in three dimensions, where finding the place under the
pointer takes 2 to 6 ms. The line that follows the pointer was looked at in a build changed to ignore the pointer leaving, which a mouse driven by messages always seems to do.
**The edge of a hole is taken too**, and the sides of an electrode that is turned. A hole's edge is where its wall meets the electrode's surface, both as the model declares them, so it is found in an electrode of any shape: a bore through
the round side of a rod as well as an aperture in a plate. A round hole is taken at the four ends of its two widths where one is within reach, which makes 8 mm of two clicks a hand puts nearly opposite each other. Just inside the
hole counts, whatever stands behind it. An edge that metal hides is not taken. A turned electrode is measured along its own axes.

**Not done**: the edges of a shape swept from an outline, or of a part from a file, that are not square to an axis.

### Clicking the path of an ion

The picture draws every ion and said nothing of any one of them. A click on a path opens a card: which ion it is and its m/z, where it was at that place and when, its energy there, and what became of it,
by the name of the electrode it ended on. Its whole path is drawn over the others with a ring at the place, and the foot of the window names the ion the pointer is on.

- **An ion's number is its place in the run**, and not among those drawn: one that starts inside metal has no path, and the rest keep their numbers.
- **It is followed.** While an electrode is dragged or a setting tried, the card and the path are of the same ion in the instrument as it would be, so moving an electrode until ion 31 gets past it is something that can be watched.
  So it stays selected when an electrode, the source or the detector is clicked after it, and a click on the background lets it go. A tried value at which the ion has no path takes the card away until there is one again.
- **Where a detector has several parts it says which**: "It was detected on dynodeLeft".
- **Play from here** plays the ions from that instant, and the card goes along with the one selected: its place and energy at any instant is the play bar stopped there.
- **Select ...** goes to the electrode at the place clicked. A wide beam covers most of a lens seen from the side, and a click there is on an ion.
- What metal hides can be clicked while **Show hidden ions** is on, as the marks can.
- An ion held in a trap comes by one place many times. The pass taken is the one whose line is nearest.

`ViewportFlights` and `PickedFlight` in the command layer decide it all, and `FlightSelection` what is followed. Nothing is journaled, as nothing changes.

**Checked in a live window** on the einzel lens with one ion and with a packet of 40: with its exit tube dragged 5 mm along, ion 27 of 40 arrives at 7.0647 us and not 7.0405, on its card before the button is let go.

**Find ion** on the toolbar shows the path of an ion by its number, and its kind where there are several, the next one, or the next that was lost.

### The Line tab: the field along a line

What the potential does down the axis is the first graph anybody draws of a lens or a funnel, and it needed `einzel probe` and a
spreadsheet. The tab draws it before anything is typed: a line through the place the ions start, the way they set off or along x, y or z, as long as
the instrument is that way. Typing in an end makes it the typed line. **Show** chooses the potential or the strength of the field, and a field that
changes with time has a box for when.

**It reads the field the picture was drawn from** (`ProbeLine.Along`), so nothing is solved for it and it follows an electrode being dragged and a
setting being slid. A frame of a watched run has no field, so the line stays the one of the picture before it. It is read only while the tab is
open, and never fills a box somebody is typing in. **Save figure...** writes what `einzel probe --out` writes, from the model on disk, and
the journal keeps that line.

**Checked in a live window** on the lens and the quadrupole, whose field strength runs straight from nothing at the axis to 250 V/mm at the rods, 2V/r0.
`LineTabTests` and `ProbeLineTests` hold the rest.

### What a run would cost, and a model worked out both ways

**How long?** on the Results tab is `einzel estimate` in a sentence: how long a run takes on this computer, how much memory, and whether the field or
the ions take the time. A trial flight that did not get far enough to time is said to be one, how far apart the same work timed twice
came is said where it was, and a density being followed is named as that. An edit takes the sentence down.

**Check field**, beside it, is `einzel solve` in sentences: whether the field settled and stays within what the electrodes hold, and how fine its mesh is. A good answer is about the
equations on that mesh and not about whether the mesh is fine enough, so it says that too, and how to find out.

**Check mesh**, beside that, is `einzel mesh`, and answers the question left: it works every figure out again at half the cell size and says how far each one moves. Above the list it names those that move further
than the uncertainty given with them, and beside each figure is what it is on the finer mesh, in green where it stays within its uncertainty and in orange where it does not. The same ions fly through both, so what moves is the
mesh's doing; in a gas the collisions differ too, and it says so. It can be stopped between figures. What it finds is written beside a figure only where that is a run's, and of the model as it was checked: not beside a
preview's flight time, nor beside figures from before an edit. `MeshCommandTests` holds both columns to what a run gives, and `CheckMeshTests` what the window makes of them.

**Compare** on the Gas check tab is `einzel compare`: the model as single ions and as a spreading density, with the time and the share that arrived for
each, how far apart they are, and whether the number of ions flown explains it. It can be stopped between two ions and at any step of the density. The
sentences are the command layer's (`EstimateCommand.Say`, `ModeComparison.Say`), so the window decides nothing about what agreement is. An edit
leaves the comparison up and says beside it that it is of the model before. `CompareTabTests`
holds them, and both were used in a live window on the drift tube and the TIMS analyzer, whose comparison stopped in 0.4 s.

### A figure is made a test where it is read

**Make it a test**, beside each figure in Results, asks what the figure should be and within how many percent, and starts with what it is. **Keep test** writes the project a
test of it, which **Run tests** on the Project tab runs with the others. From then on the figure says beside itself whether it is as tested, each time it is worked out.

- Left as it stands, the value kept is the one measured, to every digit, and not the six on show.
- A value of 0 is held to the difference itself and not to a percentage, there being nothing to take one of.
- A test written by hand is run on the Project tab and is not shown here, and nothing here writes over it.
- A figure this view leaves out has no button. `einzel expect` takes any that the model gives a value.

Whether what is shown is as tested is asked of `ExpectCommand`, which asks as `einzel test` does. The first version said "tested: should be 9 us" in green beside a figure of 8.39.

### Four studies on the Scan tab

The box at the top says what to do, and only that study's boxes are under it. One button, **Start**, runs it. Typing in a list goes to the entry that starts with it: `m/z`, or `res` for resolving power.

| | Asks for | Gives | Is |
| --- | --- | --- | --- |
| **Scan a range** | a setting, a range, how many points | the curve | `einzel scan` |
| **Find the best values** | one setting or several, a range for each, what best is | the best value of each, with **Use** | `einzel optimize` |
| **Find where it crosses a value** | a setting, a range, the value | where it crosses, and the last two values that lies between, with **Use** | `einzel boundary` |
| **Check building tolerances** | how far each parameter may be off, how many to build | how the figure spreads, and what each tolerance does alone | `einzel sweep` |

Each is a study and a result in the project, is journaled as the command that makes it again, fills in as it goes and hears
**Stop**. The list of stored ones has all four.

**Solve each field starting from the others**, under the tolerances, is faster for most volume models and moves the last digits
([how](optimization.md#starting-each-solve-from-the-others)).

**Scan it...** beside a setting's box opens **Scan a range** with that setting chosen.

**Tolerances are typed beside every parameter there is**, with what it is now; one left empty is held exactly. What was typed stays through an
edit of the model. **+ vary another with it** adds a setting to a search, and **Use** puts all the values found in the
model as one edit, so one **Undo** takes them all back.

**The ion, the gas and the flight are in the list with the instrument's settings**, after them: m/z, where the ions start, the gas pressure, the longest
flight. A mass scan of a lens is the first thing somebody asks of one, and the shipped lens declares no parameter for the mass.

**What is refused is said in the window's words.** The engine's messages name commands, as `run 'einzel scan' first`, since the command line shows them too. Here that reads "use Scan a range (on the Scan tab) first".
`Words.Places` says where each is, and `WordsTests` finds every command a message names in the source, and every place in the window.

**Which side of an edge counts is not asked.** It matters only where the figure stops existing, which is always outside:
the side a figure is good on is the other one, so it is above for a transmission and below for a spread.

**The tab scrolls as one.** It was docked from the top, and once a study needed more boxes than a scan the plot lay over the
button that starts it in a low window. Seen by making the window 700 pixels high.

**Checked in a live window**: all four on the lens, a tolerance left empty, an edit in between, and a stored one
brought back. `ScanPanelTests` and `DescribedStudiesTests` run every journaled line again and compare the results.

### A project, a copy, a drawing and a report, from the window

Everything the command line does with a finished model, the window does too:

| | Where | Is |
| --- | --- | --- |
| Make a project in an empty folder | **New...**, and the start page | `einzel init` |
| Save a copy, with the files the model reads, and go on with the copy | **Save...** | `einzel new --from-model` |
| Save a drawing as SVG or PDF | **Save...** | `einzel render section` |
| Save the field for ParaView, or the electrodes as OBJ | **Save...** | `einzel export --composite`, `--mesh` |
| Open another model of the project | **Open** on its row, Project tab | `einzel validate` |
| Run the project's tests | Project tab | `einzel test` |
| Say what a figure should be | Results, **Make it a test** beside it | `einzel expect` |
| Ask which stored results still stand | Project tab | `einzel verify` |
| Write a page of what was run, and open it | Project tab | `einzel report` |
| Ask whether this computer has what Einzel uses, and whether its graphics card can be used | **Check this computer**, Project tab | `einzel doctor --check-card` |
| Make a figure of one's own | **Make**, Extensions tab | `einzel ext register --from-model` |
| Try it on the open model | **Try on this model**, Extensions tab | `einzel ext test --from-model` |
| Ask whether the field settled, and how fine its mesh is | **Check field**, Results tab | `einzel solve` |
| Ask how far each figure would move on a finer mesh | **Check mesh**, Results tab | `einzel mesh` |

**Save... does not save the model**, because every edit is written as it is made, and its tip says so. The drawing is on
the plane the picture is cut on, or the model's own where it is not cut. A tilted cut is refused, since the
command draws only planes square to the axes.

**A new project needs an empty folder in the window and not on the command line.** A folder is chosen by pointing at it, and one level too high is
somebody's Documents.

**Redo** is beside Undo, on Ctrl+Y and Ctrl+Shift+Z. It is an edit like any other in the journal, "put back: ...", so an agent on
the same session can undo it. It is there until something else is edited, here or by another program.

Tests are stopped between one and the next, and tests stopped give no verdict. A project with no tests is not said to have passed.
`ProjectWorkTests` runs the journaled lines again and compares the files.

### Finding the best

**Find the best values** closes in on one value of the
setting: where the figure is the largest, the smallest, or the nearest to a value typed beside it. Which of the three is
offered goes with the figure - more transmission is better, less arrival spread is, and a focus or a flight time has a
value somebody wants. Each place tried is on the curve as it comes, the best is marked, and **Use 587.288 V** puts it in the
model as an edit like one typed, which **Undo** takes back.

It is `einzel optimize` with the range on the line, journaled as that, and stored as a study and a result beside the
scans. What qualifies the answer is said in words under the buttons: that the best is at the end of the range, that a stretch of
values is equally good, that nothing in the range gives what was asked for.

**Checked in a live window**: the lens's voltage for a focus at 100 mm.

### The session moved, and the window stopped going around it

The first Avalonia window called `ViewportCommand` and `OutlineCommand` itself. That drew the
right picture and left **nothing behind**: no journal, so nothing a person did could be undone
or seen by an agent on the same model, and no record of the commands, so the window was the
one surface whose actions could not be read back as something to type (Amendment 25). Its
model tree was a list of labels.

**The session and six view models now live in `src/Einzel.Shell/Presentation/`** -
`ShellSession`, and the tree, results, regime, sequence, project and extension view models -
moved out of `Einzel.Wpf`, where they held no WPF type at all: their only references were
`Einzel.Commands` and `System.ComponentModel`. While both windows existed the WPF project
compiled them from their new place rather than keeping a copy, so the two ran one source
and could not drift apart meanwhile - an Avalonia type in one of those files would have
failed the WPF build, which is what held the line until that project went. Only
`ViewportViewModel` stayed behind, because it fed Helix where the Avalonia viewport draws
from `ViewportPicture` instead, and it was deleted with the rest. Two of the WPF test
classes went with the code they test, and now run on Linux too.

**The tree edits now, through the journal, under the person's name**, which is the
operating-system user - declared once when the window opens, never per action, for the reason
the MCP server takes its author from the handshake. A free parameter is a box; a derived one
says `derived` and shows its expression and what that came to on the line beneath, because
that pair is what a reader needs in order to know which knob to turn. A value commits on Enter
or on leaving the box, and the rules a person meets at the keyboard are in
`ModelTreeViewModel.Commit` rather than in the window, so they are tested where the window
cannot be:

- **A box left as it was records nothing.** Committing on lost focus means tabbing through the
  tree passes through every row; without this each one would write a journal entry.
- **Numbers are parsed invariantly.** `4,5` is refused rather than read as forty-five, and the
  refusal says to write the magnitude alone with a point.
- **A derived parameter is refused by name**, naming the expression it is derived from.
- **Out of bounds applies, and the tree stands with the complaint against it**: taint, never
  block, applied to input. The line under the tree turns red and names the bound; the
  viewport keeps the last picture it could draw and the status line says that is what it is
  showing, since a model that does not compile has no field to draw and blanking the viewport
  would hide the instrument a person is in the middle of changing.
- **A refusal is a third color**, amber, because it is about what was just typed rather than
  about the document, and a person should not have to read the sentence to tell which.

**One defect the window would have produced, found by looking for its cause.** An edit
re-reads the tree, which replaces every row, and a box committed with Enter then loses focus on
its way out of the list - carrying the value just applied, against a row that still shows the
old one. The window ignores a row the tree no longer holds; checked live, one edit is one
journal entry.

**An edit redraws, and the viewport now takes a new scene.** `SceneView.Scene` could only be
set before the control was realized - "a viewport that changed scene mid-flight would have to
tear down its buffers on the render thread, which is the next piece of work". That is
`SceneView.Replace`: the scene is handed over under the same lock a watched frame uses, and on
the render thread every buffer is released and the new layers uploaded. A watched frame still
waiting is dropped, since it belongs to the instrument before the edit. **The named view is
kept and the frame is refitted to the new scene**: this camera has no free orbit, so where
somebody is standing is the named view alone, and an edit that doubles a drift length would
otherwise put half the instrument off screen.

**One redraw at a time, and a watch only over a current picture.** A redraw is a field solve
and a transport, and the first version started one per edit, numbering them so a stale one
stood down only after it had paid for itself - three quick edits ran three solves side by side
for two pictures nobody saw. `Coalescing` runs the redraw one at a time and folds every request
made meanwhile into a single run after it, which reads the document as it stands by then; a
superseded run's failure is not reported and the last run's is. Checked live on a quadrupole at
96 cells per radius: three edits, two redraws, and the window answering in under a millisecond
while each solved. **Watch run is enabled only while the viewport shows the document as it
stands** - not during an edit's redraw, and not after one that could not be drawn - because a
watch runs the file on disk and its frames would otherwise land on the geometry from before the
edit. The tree and the undo button are closed while a watch runs, so no redraw can be asked for
that would replace its frames. Both rules came from a review of this change.

**Each box is named for the parameter it changes**, with its unit and bounds as help text, so a
screen reader tabbing through the tree hears "inscribedRadius, in mm, 1 to 50 mm" rather than a
list of numbers: the label beside a box is not associated with it.

**Undo has a button**, which the WPF shell never had: its view model could undo and nothing in
the window called it. The Journal tab lists what has happened, by whom, and every action as
the command that would repeat it, selectable so it can be handed to an agent as it stands.

**The shell process is now invariant in its numbers.** Turning globalization back on, which a
window needs, also turned the desktop's locale on, and about 265 interpolated strings below
the shell format numbers without naming a culture because in the CLI none is needed. On a
German desktop each would print a decimal comma beside a box that refuses one. `Program.UseInvariantNumbers`
makes the current culture invariant on every thread at startup and leaves the culture data in
place, which is what the CLI's build setting was doing for it. Two sites were fixed directly as
well, because they were found first: `OutlineCommand.BoundsText`, which printed `0,1 to 20 kV`
under the tree, and the scan's out-of-bounds warning. The analyzer that exists for this, CA1305,
is silent wherever globalization-invariant mode is on and does not look inside interpolated
strings at all, which is why none of the 265 was ever reported - in this repository it found
two, both of the `ToString("G6")` kind.

### A ruler in the corner of the viewport

`ScaleOverlay` draws the scale indicator over the GL control as ordinary Avalonia lines: one
arm along each model axis, all the same round length, foreshortened exactly as the instrument
is. **It decides nothing** - the length, which arms show, where they sit and the glyphs of the
label and letters come from `ScaleIndicator.For` and `ScaleIndicator.Strokes`, laid out from the
very matrix the render pass hands the GPU and the composed picture it is drawing
(`SceneView.Picture`), which are the calls `einzel render still` makes. So a still and the window
draw the same ruler, stroke for stroke, in the same corner - the one the instrument covers least
- and leave it out alike when the picture is too small to hold it (`docs/rendering.md` has why
it is a ruler in the scene rather than a flat bar, and how the corner is chosen).

Over the GL control rather than inside it, because an annotation must not be hidden by the
instrument; it takes no pointer input. It is
redrawn when the framing changes - a named view, or a watched packet growing the frame, which
happens on the render thread and is marshaled to the UI thread - and when the window is
resized, since the ruler is sized from the picture's smaller side.

**Text as strokes, because two fonts for one layout disagree.** Opened in a live window on
five models - the einzel lens, the planar mirror pair, the quadrupole, the C-trap and the
three-dimensional parallel-plate gap - and stepped through every named view, the ruler measured
true (20 mm across 114 px where the lens's own tubes put 5.7 px to the millimeter), sat clear of
the instrument in every view, including the plate seen face-on that the corner choice exists
for, followed a resize, and returning to Iso gave a byte-identical frame on all five. Against
`einzel render still` at the window's own 1020 by 761 pixels it gave the same length and corner
and arms on the same pixels. **Its text was not the still's.** The layout's text height is the
height of a digit, which is what the still's stroke font draws at, and the window set its text
in Avalonia's own font with that number as the font size, which is an em - about a half again
taller than a digit - so every label came out two thirds the size: digits 14 px tall where the
layout asked for 20. Sizing the font up from its measured digit height fixed the height and,
a review of that fix found, left the window's label about 3 percent wider than the box the
layout reserves, which it measures from the still's glyphs. So the window no longer sets text
at all: `ScaleIndicator.Strokes` hands out the arms, the label and the letters as one list of
polylines, each with its width, and the window and the still both draw that list and nothing
else. Measured live, every glyph's ink box now matches the still's to a pixel, and stills
through the shared list are pixel-identical to stills drawn the old way on all twenty
model-and-view pairs tried.

### Avalonia is 2-D, so the viewport is ours

Helix Toolkit did the scene graph, the camera and the lighting for the WPF viewport.
Avalonia has no equivalent: `OpenGlControlBase` hands over a context and a size, and
everything above that - shader, camera, mesh upload, depth state - is written here.
`Silk.NET.OpenGL` wraps the function pointers Avalonia's `GlInterface` supplies; it is a
binding rather than an engine, and nothing below the shell sees it.

That is more code, and it is what removed the SharpDX problem this page records above:
the WPF 3-D path rode on a library archived since December 2020, this one rides on OpenGL,
and when that project was deleted the unmaintained dependency left the graph with it.

### ANGLE hands back an ES context, and the failure is silent

On Windows, Avalonia's default GL backend is ANGLE, which supplies an **OpenGL ES 3.0**
context. A shader declaring `#version 330 core` does not compile there - and Avalonia does
not surface that as an error, it **disables the control**. A viewport that draws nothing
looks exactly like a viewport whose scene was empty.

So the shader body is written once and the version header is chosen from the context the
platform actually supplied:

```csharp
private static string Header(GlVersion version) =>
    version.Type == GlProfileType.OpenGLES
        ? "#version 300 es\nprecision highp float;\n\n"
        : "#version 330 core\n\n";
```

`precision highp float;` is required in ES and is a syntax error in desktop GL, which is
why the two headers differ by more than a number. One body rather than two shaders, for
the reason the renderer draws conductors and equipotentials with one marching-squares
routine: two copies of a thing that must agree eventually stop agreeing.

### A high-severity advisory arrived with a transitive package

Avalonia 11.2.3 pulls `Tmds.DBus.Protocol` 0.20.0 for the Linux session bus, and that
version carries **GHSA-xrw6-gwf8-vvr9**. 0.21.2 is affected too. The repository builds
with warnings as errors and NuGet auditing on, so it **failed the build** rather than
passing as a note - which is the guard doing its job on the first package added in months.
Central transitive pinning names the fixed 0.95.1 once and every project gets it.

LIC-1 is clear and verified rather than assumed: Avalonia declares MIT in its nuspec,
Silk.NET is MIT under the .NET Foundation, and `Tmds.DBus.Protocol` is MIT as the package
that brought it in is.

### Watch run, and what it does not cover

The viewport fills from a run that is still going, through `ShellSession.WatchAsync` - the
same `ViewportCommand.Watch` and `IViewportProgress` the WPF shell used, reached through the
session so the watch is recorded as `einzel run <model> --progress 5`. Frames are
**coalesced rather than queued** - a viewport wants the newest packet, not every packet,
and a queue falls further behind the longer it is watched - and the queued flag is cleared
*before* the frame is read, so the race can post twice and can never drop the last one.
Only the density is rebuilt per frame; the geometry is extracted once and shared, which on
the shipped C-trap is 795,564 triangles not re-uploaded sixty times.

`Watcher` decides when a frame is wanted from the **wall clock**, not the step count, so a
model whose steps are microseconds and one whose steps are milliseconds both draw at the
same rate. Its first version refused the first frame: `_last` was `TimeSpan.Zero` and the
stopwatch also reads about zero there, so the window opened on an empty box and stayed
empty for an interval - which reads as a run that has not started. `TimeSpan.MinValue`
then overflowed the subtraction. The question being asked is "has a frame been wanted
yet", so `_last` is nullable and it is asked directly. Caught by its own test.

**A trajectory model is refused with a reason rather than watched**, by the command layer:
the whole bundle arrives faster than the first frame of a watch would. That is right, and
it means "watch the analysis happen" is currently true for a density and **not for a scan,
a sweep, a boundary search or an optimization** - which are the study drivers, and the
thing somebody actually leaves running for hours. Making those watchable is a
command-layer question before it is a window one, and it is the next thing worth doing
here.

### Tested without a window

`Einzel.Shell.Tests` targets plain `net10.0` and runs on both runners - the first time a
shell's own tests have. None of its tests opens a window. It runs with globalization on, as
the shell does, because a test of what a person types has to run where the desktop's locale
can reach it:

- **`ModelTreeViewModelTests`** pins what typing does: an edit reaches the file through the
  journal under the person's name and moves the derived parameter; a box left as it was
  records nothing; under `de-DE` a comma is refused and a point is read; a derived parameter is
  refused by name; out of bounds applies and undo puts it back; refreshing the history leaves
  the rows alone, so a redraw finishing cannot take the keyboard out of a box. Each rule was
  broken on purpose and fails its own test.
- **`PanelTests`** runs results, preview and regime through the background path and checks
  each reports what the foreground one did and is recorded as the same command; a refusal
  comes back as a status line; and "not run" colors as neither a problem nor a success.
- **`CoalescingTests`** pins the redraw's scheduling: requests during a run fold into one more
  run, never two at once; an idle request runs; only the last run's failure is reported; and
  the window is told both when it starts and when it is done. Each rule broken on purpose
  fails, and a folded request is asserted to come back finished rather than awaited, so a
  regression fails instead of waiting forever on a gate nobody opens - which is what the first
  version of the test did.
- **`ShellCultureTests`** checks that numbers are invariant on this thread and on new ones once
  the shell starts, beside controls that print a comma first - so it cannot pass because the
  machine happens to use a point.
- **`ExtensionsViewModelTests`** and **`ProjectViewModelTests`** moved here from the WPF tests
  with the code they test.
- **`FramingTests`** pins the camera as arithmetic. It moved to `Einzel.Cli.Tests` when the
  framing moved into the command layer, and still runs on both runners. The projection is a
  `float[16]`, so what it does to a point is checkable directly: the center of the scene
  lands at the origin of clip space, a point at the framed radius lands inside the frustum,
  the trajectories are included in the measured extent (the reflectron lesson - a page
  chosen from the conductors alone puts the turning point off it), and an empty scene gives
  a framing rather than a division by zero.
- **`WatcherTests`** pins the cadence, including the first frame and the last-with-a-packet
  rule.
- **`WatchedRunTests`** drives a real diffusive run end to end and asserts the packet's
  leading edge **moves** across the frames. That frames arrive says the callback is wired;
  that the packet moves says they are different frames. A second test watches through the
  session and asserts the watch is recorded as the command that would repeat it.

What is not tested without a window is the GL path itself - the shader, the uploads, the
depth state. That needs a context, and the ANGLE defect above is exactly the class of
thing it would catch. A headless GL context in CI is the honest answer and is not built.

### Seven defects a review found, and two of them drew the wrong picture

The Avalonia shell went up for review before it merged. Two findings are worth keeping for
what they say about porting rather than about this window.

**Every driven electrode was painted the same color.** The port kept the intent — an
electrode is colored by the peak its drive reaches, not the DC it sits at, which is the
mistake this project has made six times — and lost it in the arithmetic:

```csharp
// Wrong. Math.Sign(1.0) is +1, so a -500 V tap became +500 V.
var peak = conductor.PotentialVolts
    + (Math.Sign(conductor.PotentialVolts is 0.0 ? 1.0 : conductor.PotentialVolts)
       * Math.Abs(conductor.DriveAmplitudeVolts));
```

`DriveAmplitudeVolts` is **signed**, and the sign is what makes a quadrupole's two pairs
exact negatives — one basis channel, and the single most informative thing in the picture.
Taking its absolute value and recovering the sign from the DC works for a DC-biased
electrode and fails completely for a purely driven one, where the DC is zero and the
ternary substitutes `+1`. Every rod of `quadrupole-rf` came back at `+500 V` and the same
saturated red. The WPF shell it was ported from computed `PotentialVolts +
DriveAmplitudeVolts`, which is correct, so the regression was introduced in carrying it
across.

**So this is the seventh appearance of that defect and the first to survive into a
viewport** — and it survived because the decision lived inside an `OpenGlControlBase`, where
checking it needs a GL context. It is `Shading` now, which needs none, and
`ShadingTests.AntiphaseDrivenRodsAreDrawnAtOppositeEnds` fails with the old expression
restored. **A decision that needs a platform to observe is a decision nothing will check.**

**And a diffusive model with no electrodes was framed at a millimeter.** `Framing.Measure`
spanned conductors and trajectories. RND-8 means a diffusive model has no trajectories by
construction, and it need not declare electrodes either — the drift tube in this assembly's
own test has a uniform analytic field and no metal at all. Nothing was measured, the
framing fell back to `radius 1.0` at the origin, and a packet spanning 42 mm was drawn
entirely outside the frustum: **a blank viewport for exactly the model class `Watch run`
exists to serve**, and the test suite contained the model that would do it.

The density is measured now, and a second half was needed with it: a packet that *drifts*
leaves the box it was framed in. Re-measuring per frame is the obvious answer and is worse
— the box would breathe with the packet, which reads as a lurching camera rather than a
moving packet. `Framing.Union` grows the frame and never shrinks it, as the bounding sphere
of two spheres so that repeated application cannot drift it outward.

The other five, briefly:

| | |
| --- | --- |
| The finished-watch caption printed `final.Density.Count` while the viewport showed `LastWithPacket` — "0 density contours" over a picture of five, in the case that mechanism exists for | counted off the frame actually shown |
| The watch path replaced the status line and surfaced none of the run's warnings (GRD-2, and the eighth drop-at-a-seam here) | one `Worst` shared with the open path |
| Translucent conductors and density shells blended with depth writes still on, so "see through metal" revealed only whatever was drawn first | `DepthMask(false)` for both passes, depth still *tested* so the paths drawn beforehand read through |
| The window solved and flew synchronously in its constructor — no window at all for nine seconds on the C-trap, which is what `Watch`'s own comment forbids twelve lines above | measured on a background thread, drawn on the UI one |
| `AFlightIsRefusedRatherThanWatched` edited its model by string replacement without asserting the edit happened, against a rule `docs/lessons.md` records twice | `Assert.NotEqual(Model, flown)`, and `Assert.Throws<EinzelException>` rather than `ThrowsAny` |

Plus two allocations: the diverging ramp's five anchors were a method-local literal rebuilt
on every call while the viridis table forty lines above was already `static readonly`, and
the equipotential upload re-wrapped every point into its own `double[3]` to reach an
overload that flattened it again.

### The viewport no longer decides what its picture looks like

Every decision that made the cross-platform viewport's picture - the camera, the color
ramps, how an electrode is colored, which layers exist and in what order, which are
translucent and whether they write depth, and the lighting - lived inside `SceneView`. They
now live in `ViewportPicture` and `Framing` in `Einzel.Commands`, and `SceneView` uploads the
composition it is handed and draws its layers in order; even its fragment shader is built
from `ViewportPicture.Light` and `ViewportPicture.Ambient` rather than typed numbers.

The reason is `einzel render still`, which draws the same composition to a PNG with a
software rasterizer: a still is worth having only if it is the window's picture, and two
copies of a decision drift. UI-1 decided where the decisions could go - the boundary test
forbids the shell from using `Einzel.Render` types at all - so they sit in the one engine
assembly the shell may reach. The detail is in `docs/rendering.md` and SPEC.md Amendment 54.

Two things changed for a person using the window, both found by looking at stills. **Printed
boards and reflected halves are drawn**: the planar mirror pair was one end cap and nothing
else. And **the frame is fitted to what each named view sees** rather than to a sphere round
the instrument, so a long analyzer runs edge to edge instead of across the middle third.

**Fitting per view broke turning between views, and a review caught it before it shipped.**
`SceneView` unioned the frame fitted for the new view with the previous view's frame, to keep
whatever a watched packet had drifted into. But a frame is now a box in its own view's
coordinates, and the union carried the old box's rotated corners across - so the frame never
shrank, and grew on every click of a named view. A cube filled about half the side view after
one switch from iso, and less after each round trip. The sphere it replaced was the same from
every angle, which is why the union had been harmless before. The bookkeeping now lives in
`ViewportCamera` in `Einzel.Commands`, where it can be tested without a GL context: what a
watch adds is kept as a box in model coordinates, which does not depend on the view, and each
turn fits the scene afresh and takes that box in at the new angles. Turning away and back
gives the frame you started with, to 1e-9 over five round trips.
