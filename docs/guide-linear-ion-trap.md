# Using the window: a linear ion trap, start to finish

This guide is for someone who wants to use Einzel the way they would use SIMION: open a model,
look at it, change a voltage and see what the ions do. It uses the window, and it takes one
instrument the whole way through: the **three-section linear ion trap** of Schwartz, Senko and
Syka (J. Am. Soc. Mass Spectrom. 2002), the trap at the heart of Thermo's LTQ. By the end you
will have held an ion in it, ejected one through its slit onto a conversion dynode, read the
answer with its uncertainty, and seen the commands the window recorded for each step.

It takes about half an hour, most of it waiting for the field to solve. The
[first-lens tutorial](tutorial-first-lens.md) does a simpler instrument from the command line,
and [Coming from SIMION](coming-from-simion.md) maps SIMION's vocabulary onto Einzel's.

The pictures of the viewport below are `einzel render still`, which draws exactly what the window
draws, at a size a screenshot cannot reach; `docs/figures/guide-linear-ion-trap-build.py` makes
them again. The window screenshots were taken on a 1,124-pixel-wide screen, which is why the
viewport in them is narrow: on a wider screen the window opens at 1,500 pixels and the viewport
gets the room.

## 1. Install and start Einzel

Install it as [Installing Einzel](install.md) describes - on Windows, run
`MacCossLab.Einzel-stable-Setup.exe` from a release - and start **Einzel** from the Start menu
or the desktop. With no model open the window offers the models you opened last and an instrument
of each kind that ships with Einzel, with a sentence on what each is.

Make a folder for your work first, anywhere you like - `Documents\my-trap`, say. A model is a
file, and the results of runs are written into a `results` folder beside it, so a folder per
instrument keeps things together. (From a terminal, `einzel init my-trap` makes one with the
usual layout; the window does not need it.)

## 2. Start from the template

Choose **linear ion trap 3d** (once a model is open, the same list is under **New...**, then **From
template**). A save dialog asks
where to put the new model: put it in your folder, as `linear-ion-trap-3d.json`. That file is the
whole model. It is ordinary JSON you can read, keep in git and send to someone; the window and
the command line read the same file.

The window then **solves the field**, and on a desktop that takes a minute or two: this trap is
three solves of a volume - the trap itself with its four hyperbolic rods cut into three sections
and an end plate at each end, and a conversion dynode in a grounded shield behind each slit - and
sixty electrodes to draw. The bottom line says what it is doing; the window stays responsive.

![The window with the three-section trap open](figures/guide-lit-window.png)

What you are looking at, left to right:

- **The settings.** Every number that defines the instrument, with its unit and the range
  it may take: the inscribed radius (4 mm), the rods' x stretch (0.75 mm, the LTQ's), the slits
  (0.125 mm half-height in each x rod), the three section lengths, the RF amplitude (257 V) and
  frequency (1 MHz), the resonance-ejection excitation (0.4213 MHz, off), the end lenses (20 V),
  the dynodes (-15 kV). There are a lot of them: type a word into **Find a setting** - `slot`,
  say - to list the ones it is about. Point at one, or start typing in it, to see what it means.
  **show calculated** adds the values worked out from the others, each with its formula.
- **The viewport.** The instrument in 3-D, its field, and the ions.
- **The panels**: Results, Scan, Surface, Regime, Sequence, Project, Extensions and Journal.

## 3. Look at it

![The trap in the 3D view](figures/guide-lit-iso.png)

The view buttons above the viewport turn the camera: **3D** (the view above), **Side**, **Top**,
**End**, and **Fit** to fit the instrument in the window again. With the mouse:

- **Click** an electrode to see its name and what it holds, and to hide it: the housing and the
  shields are in the way of the rods. **Show all** brings everything back.
- **Cut** opens the trap on a plane and colors the plane by the potential there. Choose the plane
  and slide it in the bar under the picture: `yz` cuts along the trap and shows all three sections
  of the rods, `xy` cuts across it.
- **Drag** to turn. The trap turns about the spot the cursor was on when the drag began, so a
  detail you have zoomed in on stays where it is while everything else turns round it.
- **Right-drag** or **Shift-drag** to move the picture.
- The **wheel** zooms toward the cursor.
- **Ctrl-drag** a rectangle to enlarge that part until it fills the picture, or press **Zoom box**
  and then drag.
- **Double-click** on the trap to bring that spot to the middle and enlarge it. Double-click on the
  white background to fit the whole trap again.
- **Picture only** hides the panels either side and gives the picture the whole window.

How to read the picture:

- **Electrodes are colored by the potential they reach**: red positive, blue negative, white at
  ground. A driven electrode is colored by the peak of its drive, with its sign, so the trap's two
  rod pairs, which are driven in antiphase, are red and blue. The -15 kV dynodes are deep blue.
- **The field is drawn as equipotential lines on the plane through the middle of the trap** (z =
  0), in the same colors.
- **The ion's path** is colored by its kinetic energy on the scale in the legend.
- **Marks**: an arrow at the source shows where the ion starts and which way; each path ends in a
  cross, green where it reached a detector, red where it struck metal, amber where its time ran
  out with the ion still flying.
- **The legend** under the viewport gives each color scale's ends. The ruler in the corner gives
  the length scale, and stays true when you zoom.

**Press See through metal.** The trap is inside its own end lenses and housing, so with solid
metal you see the outside of it, and the ion as a pale line where metal is in front of it (**Show
hidden ions** turns that off). With the metal translucent you see the rods, the field and the
ion:

![The same view, seeing through the metal](figures/guide-lit-iso-see-through.png)

### The field in cross-section

Press **Side** to look straight down the trap's axis - with its two dynodes this instrument is
longer across than along - then keep **See through metal** on, and zoom in
on the middle with the wheel. This is the view to read the field in:

![The trap's cross-section, zoomed in](figures/guide-lit-cross-section.png)

The four hyperbolic rods, the 0.25 mm slit through each x rod, and the RF field between them as
equipotential lines - red around the y rods, blue around the x rods - with the ion held at the
center. (Lighter shapes in front are the end lens plates, seen face on.)

**For the field alone, open the cross-section template.** `linear-ion-trap` is the same rods, slits
and stretch as a two-dimensional model: the rods are taken to run on forever, so there are no end
plates in front of them, and it solves in seconds rather than minutes. **New... > From template >
linear-ion-trap**, then **Side** and **See through metal**:

![The field of the cross-section template](figures/guide-lit-2d-field.png)

The red and blue lines are the RF field at the top of its cycle, crowding at the rods' tips and
running out through the slits. What the cross-section cannot show is everything along the axis -
the end sections that hold the ion in z, the end plates, the dynodes - which is why this guide uses
the three-section trap.

**The legend here says *arcsinh scale: linear within about ±26 V, logarithmic beyond*.** The trap's
electrodes run from 20 V to 257 V and its dynodes are at -15 kV, so a scale linear in volts would
put its field lines kilovolts apart and none inside the trap. The window bends the scale wherever
the electrodes fall into groups more than a decade apart, so both the trap and the dynodes get
lines; a model whose electrodes are all of one size, like an einzel lens, is drawn linear.

**The field drawn is the RF at one instant**, the top of its cycle (t = 0). An RF field is never
held at any instant for long, and the picture says so in its warnings. `einzel probe --at-us`
reads the field at any other instant.

## 4. Is the ion held?

The template launches one ion of m/z 524.3 (the peptide MRFA, the paper's test ion) from rest, 0.3 mm off the axis in x and y, into
0.004 mbar of helium, and flies it for 200 µs. At 257 V of RF that is a Mathieu q of about 0.25,
well inside the stability region, so it should stay.

Open the **Results** panel and press **Run**. This is `einzel run`: it flies the ion through its
convergence study, writes a manifest and a result beside your model, and lists every figure of
merit the run produced, grouped by accuracy class, each with its uncertainty and the warnings it
carries. For this model the line that answers the question is:

> confined: 100.0 %, still inside at the end of the run, having struck nothing

The flight time is the 200 µs the run was allowed: the ion never left. **Preview** next to Run is
cheaper and writes nothing; its numbers are marked as a preview and should not be quoted.

## 5. Eject it

Resonance ejection is what an LTQ does to read out a mass spectrum: the RF is raised until an
ion's secular frequency meets a small dipole excitation across the x rods, and the ion's
oscillation grows until it leaves through the slit. Schwartz, Senko and Syka eject at an effective
Mathieu q of 0.88 with a 421.3 kHz excitation; for m/z 524 in this geometry that is 918.3 V of RF
(the x stretch makes the field weaker than the hyperbolic formula, which the template accounts for).

Click in the **rfAmplitude** box, type **918.3** and press **Enter**. The window redraws: the ion
is still held - q of 0.88 is still inside the stability region, and nothing is pushing it out.

Now set **exciteAmplitude** to **13.5** (volts across the x rods) and press Enter. This time the
ion leaves:

![The ion ejected through the slit onto the dynode](figures/guide-lit-ejected-iso.png)

The excitation pumps the ion's x motion until it passes through the -x rod's slit, crosses the gap
to the conversion dynode behind it and strikes the dynode's cup, 23.65 µs after it started. From
above, with the metal see-through:

![The same, from above](figures/guide-lit-ejected-top.png)

Press **Run** in Results again. Now the ion is not confined; it arrived, on the left dynode
(`dynodeLeft`, which the model declares as a collector, so a strike there counts as detected).

Two things worth noticing:

- **The value you type is checked against its range as you type it**, and a value outside the
  range is kept and marked rather than refused, with the range shown in red: a model may be invalid
  while you are part way through changing it. Fix it before you run it.
- **A derived parameter cannot be typed into.** Change the ones it is worked out from.

## 6. A packet of ions

One ion shows what one ion does. A trap holds thousands, starting from different places with
different thermal velocities, and the picture worth having is of many. The number of ions is not a
parameter in the tree but part of the source, in the model file:

```json
"cloud": { "ions": 1, "temperature": { "value": 300, "unit": "K" }, "seed": 20260906 }
```

Open `linear-ion-trap-3d.json` in a text editor, change `"ions": 1` to `"ions": 24`, save, and open
it again in the window with **Open...**. Each ion now starts at the source with its own velocity
drawn from a 300 K Maxwell distribution, and the window flies them all. (The `seed` makes the draw
repeatable: the same 24 ions every time you open it.)

With the RF at 257 V and no excitation, set **holdTime** to 30 µs - about three secular
oscillations - and look from **Top** with the metal see-through, zoomed in on the middle:

![24 ions held in the center section](figures/guide-lit-packet-held.png)

The packet is well under a millimeter across and spreads a few millimeters along the axis, held
there by the 3 V the end sections sit above the center; along the way the 24 ions make 136
collisions with the helium between them. Each path zigzags at the RF, 1 MHz, around a
slower secular oscillation. Every path ends in an amber cross: the time ran out with every ion still
in the trap.

At the working point, 918.3 V and 13.5 V of excitation, with **holdTime** back at 200 µs:

![The same packet ejected](figures/guide-lit-packet-ejected.png)

The excitation pumps the ions' x motion in step, and they leave through both slits - the dipole pushes
them across the trap one way and then the other - onto both dynodes, the green crosses. **Results >
Run** reports the packet as a whole, and for this one: 13 of the 24 arrive, 9 on the right dynode
and 4 on the left, and the other 11 strike the x rods at the slits, the red crosses. Above the
figures the panel draws the run: when each ion arrived, an outline for each dynode, and, with
**landing** chosen, where. **Save figure...** keeps it.

**Read that 54 % as a property of the mesh, not of the trap.** This volume model is solved on
0.5 mm cells, twice the slit's 0.25 mm width, so the slit is barely resolved and the losses in it are
not converged. In the cross-section template, where a fine mesh is cheap, the same slit passes
65 % of ions at its default 32 cells across the 4 mm field radius and about 80 % at 128, close to the
"greater than 80 %" of the trap's patent; [the device templates page](device-templates.md) has the
measurement. A finer `cellSize` here costs
roughly eightfold in memory and time for each halving.

**To see what a setting does over a range**, open **Scan**: choose the parameter, the range and what
to read, and the curve fills in as the points finish. Each point here is a whole solve and flight of
this volume model, so start with few points; in the cross-section template
(`linear-ion-trap`) the same question is quick.

## 7. Undo, and the journal

Open the **Journal** panel. Each thing you did is listed twice: what happened, and the command
that would do the same from a terminal. The two edits above are recorded as

```
einzel outline linear-ion-trap-3d.json --set rfAmplitude=918.3
einzel outline linear-ion-trap-3d.json --set exciteAmplitude=13.5
```

with the full path to your model. **Undo** in the toolbar, or Ctrl+Z, walks back one edit at a time. The commands
are the point: you can paste them into a terminal, put them in a script, or hand the session to an
AI agent, which uses the same commands, and it will reproduce what you did.

## 8. The gas, and whether the model is valid there

The trap runs in helium at 0.004 mbar, and the ion collides with it as it flies. Open **Gas check**
and press **Check**: the window walks the ion's path and reads, at each step, the pressure, the
ion's mean free path and the gas's own, the Knudsen number, the collisions per RF cycle and the reduced field E/N, with any
point where the transport model is outside its range of validity flagged in red.

For this model the run also says, among its warnings, that hard-sphere collisions are declared at a
pressure where polarization capture (the Langevin model) is the more faithful choice. Warnings like
that are never hidden: every number the run reports carries the ones that apply to it.

## 9. The same from the command line

Everything above is a command, and the window journals it as one. From a terminal in your folder:

```
einzel new linear-ion-trap-3d.json --from-template linear-ion-trap-3d
einzel render still linear-ion-trap-3d.json --view iso --see-through --out trap.png
einzel run linear-ion-trap-3d.json
einzel outline linear-ion-trap-3d.json --set rfAmplitude=918.3 --set exciteAmplitude=13.5
einzel run linear-ion-trap-3d.json
```

The second `run` prints, among the rest:

```
flight time   23.650464 +/- 3.05E-06 us
cloud         1 of 1 ions arrived, transmission 100.0 % +/- 0.0 %
  arrived     1 at dynodeLeft-1b (100.0 %)
```

`einzel run --json` gives the same as JSON, for a script. `dynodeLeft-1b` is one of the pieces the
dynode is built from; the name before the hyphen is the electrode.

## 10. Things to know

- **Solving takes time, and the window says what it is doing.** A change to a voltage is cheap after
  the first solve: the window keeps the solved fields and adds them up again. A change to the
  geometry - a radius, a length, the slits - means solving again. **Stop** halts a run or a regime
  walk in progress; it does not interrupt a field solve.
- **One ion is one ion.** The template flies a single ion to keep the picture readable; section 6
  makes it a packet. The source's `cloud` can also give the packet a size and an energy spread; see
  [the model format](model-format.md).
- **The trap here is the published geometry, with its guesses labeled.** Every parameter says where
  it came from - published, read off a figure, fitted, or the model's own choice - and a run says how
  many of each it rests on.
- **Where to go next.** [Device templates](device-templates.md#linear-ion-trap--the-radial-ejection-trap-and-the-stretch-that-sets-its-q)
  has what this trap was measured against; [the shell](shell.md) explains why the window works the
  way it does; [the CLI](cli.md) lists every command.
