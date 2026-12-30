# Einzel next release notes

Changes since v26.2.0. Renamed when the next release is cut; see `README.md` in this folder.

## New Features

- **The field can be changed in the window.** A Field group beside Ions, Gas and Flight has how strong a uniform field is, the frequency and
  waveform of each RF generator, and the box and mesh cell size a solved field is worked out with, each of which can be scanned. Halve the mesh
  to see whether an answer is the mesh's. How fast the gas moves is under Gas. On the command line:
  `einzel outline model.json --set fields/0/solve/cellSize=0.25`.

- **The ion, the gas and the flight can be changed in the window.** Above the settings are four groups, Instrument, Ions, Gas and
  Flight: the m/z and charge, how many ions and how spread, the gas and its pressure, whether the ions push on each other. Before,
  only what a model's author had declared as a setting could be changed, and in most shipped instruments that leaves out the
  m/z. On the command line: `einzel outline model.json --set ion/massToCharge=800`. Which way the ions head, which way the detector
  faces, and the mobility of a model that follows a density are there too.

- A template of the Finnigan LCQ's ion trap, `lcq-ion-trap`: the published sizes, the stretched endcaps with their holes, helium, and
  a mass scan. Set the ion's mass and the voltages follow.

- A run with space charge says when its trajectories stand for so many ions each that they knock each other
  about as real ions do not, and how many trajectories would do (`spacecharge.clumps`). Where the packet
  has no temperature to judge it by, it says that instead (`spacecharge.clumps-unjudged`).

- `tools/trap-space-charge` scans the LCQ's trap and the linear trap with the ions pushing on each other, and
  `docs/device-templates.md` has what it found: the LCQ's m/z 524.3 peak is a tenth of a dalton high at
  10,000 ions, the linear trap's is not seen to move at 100,000, and the linear trap detects 1.8 times the share.

- **The model's text can be edited in the window**, on the new Text tab: problems are listed with their lines as you type, the place under
  the cursor is explained, and Keep (Ctrl+S) makes it the model and redraws it. `einzel validate` gives line numbers too, a misspelled
  name is answered with the one it was probably meant for, and `einzel schema --field source/cloud` says what may be written in one place.

- **Projects, copies, drawings, exports and reports from the window.** New... makes a project in an empty folder. Save... writes the
  picture, a section as SVG or PDF, the field for ParaView, the electrodes as OBJ, or a copy of the model with the files it reads. The Project tab
  opens the project's other models, runs its tests, checks its stored results and writes its report.
- **Redo**, beside Undo and on Ctrl+Y.
- **Set what an electrode holds on its card.** Click an electrode and type its potential or its RF amplitude. Only that electrode changes, and an electrode you have just added can be given RF, whether or not the
  instrument had any.
  `einzel electrode set` does the same, and `einzel electrode list` says what each one holds.
- **Click and drag where ions start, where they are detected and where they are recorded.** Click the lines that mark one in the picture and a card says what it is; drag it by those lines, or type how
  far. The flights follow as you drag. Marks inside an electrode are drawn over it, paler, so they can be reached. `einzel source move`, `einzel detector move` and `einzel plane move` do the same.
- **A detector is made larger or smaller in the picture**, by the square handle off its edge, or by typing its radius on its card. **No edge** has it collect wherever its plane is reached. `einzel detector size` does the same.
- **Measure takes the edge of a hole** in an electrode, and the sides of an electrode that is turned, where the model declares them.
- **Measure a distance on the picture.** Press **Measure** and click two places: the line between them is drawn with its length. Near an electrode's edge the edge is taken, so a 6 mm gap reads 6 mm.
  **Field along it** shows the potential between them. `einzel probe --line-mm` gives the length of its line too.
- **Click the path of an ion** to see which ion it is, its m/z, when it was there and with what energy, and what became of it. The same ion is followed while you drag an electrode, and **Play from here** plays the ions from that instant.
- **Operate an instrument in steps from the Sequence tab.** Add a phase, say how long it lasts and which voltages it holds or ramps, and the picture follows.
  `einzel phase list`, `add`, `set` and `remove` do the same.
- **Use a flow calculation's result from the window.** In the Gas settings, choose the file the gas's velocity or pressure is read from. Einzel says what it holds, asks
  what the file does not say, and copies it into the project. `einzel gas flow` and `einzel gas pressure` do the same.
- **Tie one setting to others in the window.** Type a formula in its box, such as `= bore radius / 2`, and it follows them; type a number over the formula to set it by hand again. Add settings of your own
  for formulas to use, and remove those nothing uses. `einzel parameter add`, `tie`, `free` and `remove` do the same.
- **Say what a figure should be, from the window.** "Make it a test" beside a figure in Results keeps the value and how far off it may be, says from then on whether the figure is as tested, and
  adds it to the tests the Project tab runs. `einzel expect` does the same.
- **Record ions on their way.** In the Flight settings, **Record ions at a plane** adds one half way to the detector, drawn on the picture. Results then says how many ions crossed it, when, where and with what
  energy. `einzel plane add`, `rename` and `remove` do the same.
- **Start one model where another ended.** In the Ions settings, **Start from recorded ions** lists what other runs in the project recorded at a plane and flies on from the ones
  you choose, each ion with its own place, speed and time. `einzel source list`, `from` and `reset` do the same.
- More of a model is a setting in the window: which random ions and collisions a run draws, how long the ions go on starting for, an offset in their energy, and how a
  mobility changes with the field.
- **Fly several kinds of ion from the window.** Add another in the Ions settings, name it, set its m/z and charge, or remove it. `einzel ion add`, `rename` and `remove` do the same.
- **Add a part drawn in a CAD program from the window.** **Add electrode**, "part from a file", takes an STL or STEP file, asks for the unit an STL file does not say, and shows how large the part is.
  `einzel electrode add --shape mesh --file part.stl --file-unit in` does the same.
- **Turn things in the window.** Drag the square at the end of the line from a source, a detector or a recording plane and the ions follow. An electrode in a volume turns by degrees typed on its card, about any of the three axes, one after another; all but a sphere can (schema 0.39).
  `einzel source|detector|plane turn --facing` and `einzel electrode turn` do the same.
- **Rename an electrode on its card**, or with `einzel electrode rename`.
- **Shape an electrode by its corners**: press **Change**, then **Corners...**, and drag a corner. A ring becomes a cone and a plate a wedge. Drag one of the small handles between two corners to make another. `einzel electrode corner` does the same.
- **Turn an electrode by dragging**: press **Change** and drag the round handle off its corner. It goes to whole degrees, and to square when it is close. The holes in it turn with it, so an aperture plate can be tilted.
  One that is turned can be cut, and pulled larger or smaller by its sides, without turning it back: each goes along its own axes. The box drawn round it is turned with it.
- **A ring, or a curved plate, is added in a volume from the window**, and moved, resized and turned like the other shapes: a sector analyzer is two of them. `einzel electrode add --shape ring`.
  A curved plate has a handle off each end as well, which makes it longer or shorter round its axis (`einzel electrode resize --face ends --grow-deg 15`).
  In the format, `centerX`, `centerY` and `centerZ` say where the axis of a `revolve` stands (schema 0.40). An older document that has them there had them ignored, and does not now.
- **A card can be dragged aside** by the bar with three dots above it, where it lies over what you are working on.
- **Cut a hole in an electrode from its card**, round or rectangular. It is offered where the ions meet the metal, goes with the electrode when that is moved or turned, and can be filled in again. `einzel electrode cut` and `fill` do the same.
- **Magnets in the window.** Under Field, **Add a magnet** puts a box with a magnetic field in it on the ions' way, strong enough to turn them by about 30 degrees. It is drawn in the picture, dragged there and made larger by a handle at each side, and its card gives the radius
  the ion goes round in. Until now a magnet could be had only by writing the model's text. `einzel magnet add`, `move`, `resize` and `remove` do the same.
- **Where the ions land on the detector** is a figure along each axis, `landingX`, `landingY` and `landingZ`: what a deflector, a sector or a velocity filter is set by.
- **Find where it crosses a value** has the button **Use**, as the best values have, which puts what was found in the model.
- What the window says when something is refused names its own buttons and tabs, where it named commands. Results lists its figures in the order they are read in, the flight time first.
- **Make one electrode into a row**: a stack of rings, or plates evenly spaced. Say how many, how far apart, how much each is higher in voltage, and whether the RF alternates. `einzel electrode repeat` does the same.
- The window's help, its advice under a figure, the Project tab and the report use the words of the lists and buttons, and a value is shown with all its digits, a random seed included.
- **Find ion** on the toolbar shows the path of one ion by its number, the next one, or the next that was lost.
- **A picture or film saved from the window has the distance you measured and the ion you selected in it.** `einzel render still` and `render film` take `--measure-mm` and `--select-ion`.
- **Scan it...** beside a setting opens the Scan tab with that setting chosen.
- A new figure, `spotSize`: how small a spot the ions make on the detector.
- A ring round the axis is added by the radius of its bore and of its outside, `--inner-mm` and `--outer-mm`.
- Results says a warning that most figures share once, above them, and names the ones it is not of. It had been repeated in red under each.
- The Project tab says which results of a model no longer stand where only some do, and lists models in a folder that is not a project.
- The card of what you click stands on the side of the picture where it covers less of it.
- A project's report (Report..., `einzel report`) draws the scans, searches and tolerance checks in it, where it had listed them.
- **Point at the picture to read it.** The foot of the window has the position in millimeters with the potential and field strength there, or the
  electrode and what it holds. On a cut it reads the cut, and otherwise the plane the equipotentials are drawn on.
- `einzel new --from-model` copies a model, `einzel export --out` says where a mesh or a summed field goes, and `einzel render section --plane
  xy|xz|yz --offset-mm` says where to cut.
- **The window's Scan tab does all four studies**: scan a range, find the best values, find where a figure crosses a value, and check
  building tolerances. Type how far each part may be off and it builds 200 instruments, shows how the figure spreads and says
  which tolerance matters most. A search for the best can vary several settings together, and **Use** puts them all in the model.
  On one command line: `einzel sweep model.json --tolerance bore=0.05 --figure flightTime`, `einzel boundary model.json ...
  --threshold 20` and `einzel optimize ... --also gap=4:8`. `einzel render plot` draws each of them.
- **Scan over m/z, the gas pressure or where the ions start**, and not only what the model's author made a setting. They are in the Scan tab's list,
  and `einzel scan model.json --parameter ion/massToCharge` takes them by the names `einzel outline` lists.
- **Scan two settings together and see a map.** "+ vary another with it" on the Scan tab reads the figure at every pair and colors a cell for each, with the reason wherever
  there was nothing to read. `einzel scan model.json ... --also gap=4:8` is the same scan.
- **A Line tab draws the potential or the field strength along a line**, starting with the one your ions set off along. It follows the picture as you drag an electrode or slide a
  setting. `einzel probe model.json --line-mm 0,0,0 --to-mm 100,0,0 --out axis.svg` draws the same graph.
- **Follow a density of ions through a gas, chosen in the window.** "What is followed" in the Gas group switches between each ion and a density, and
  sets the gas, the region and the step a density needs. They are settings afterwards, and `einzel outline --set transport/mode=diffusion` is the same choice.
- **Start an instrument of your own from an empty box**, round, flat or in three dimensions, on the start page and first under New... Each has one electrode and runs as it is.
- **The Extensions tab makes a figure of your own**, in Python, tries it on the open model, and Scan offers it. It needs Python on the computer. `einzel ext test --from-model <model.json>` does the same trial.
- **Check field on the Results tab says whether the field can be relied on** and how fine its mesh is, and **Check this computer on the Project tab** says whether anything Einzel uses is missing and whether
  the graphics card can be used.
- **How long? on the Results tab says what a run would take** before you start it, and **Compare on the Regime tab** works a model out as single ions and as a spreading density and says how far apart they are.

- Electrodes can be moved, resized, copied, removed and added in the window. Click one, press **Change**, and
  drag it or type how far; drag one of the handles round it to make it larger or smaller; **Add electrode** is on the toolbar. A moved electrode keeps the formula
  that places it, so the model's other settings still carry it along, and a move into another
  electrode is refused with the reason. On a model that solves in a second or less, the metal, field and
  ion paths are redrawn as you drag. `einzel electrode list | move | resize | copy | add | remove` does the
  same on the command line.

- **Play ions** in the window moves the ions along their paths, slowed down and each with a short trail, with pause, step, a slider
  and a choice of speed. **Save film...** writes them moving to a GIF for a slide or a web page;
  on the command line that is `einzel render film`, and `einzel render still --ions-at-us` draws them at
  one instant.

- Warnings in the window and in `einzel report` say in plain words what is wrong with a result and what to
  do about it. The numbers and the code are behind **Details**.

- **Find the best values** on the window's Scan tab finds the value of a setting where a figure is largest, smallest or
  nearest to a value you type, and puts it in the model at a press. On the command line: `einzel
  optimize model.json --parameter centerPotential --from 300 --to 800 --figure axisCrossing --target 100`.
  Study files gain `look` and `target`.

- Several `species` with `"spaceCharge": "direct"` are flown as one packet, so ions of different
  mass push on each other: isotopes ejected from a trap through the ones still in it, or a light
  ion overtaking a heavy one. Schema 0.34.

- The window draws a run: its Results tab shows when the ions arrived and where they landed, for the
  model's last stored run. `einzel render plot` writes the same graphs, and a scan's curve, as SVG or
  PDF, with `--csv` for the values.
- A **Scan** tab varies one parameter over a range and draws the curve as the points finish. On the
  command line, `einzel scan model.json --parameter centerPotential --from 200 --to 600 --figure
  axisCrossing` does the same with no study file to write first.
- A run that steps a density with no sequence now writes its arrival spectrum beside its result, as
  a sequenced one did.
- **Save picture...** in the window writes the picture on the screen to a PNG, turned and zoomed as
  it is. The journal keeps the command that draws it again: `einzel render still` takes the view as
  `--camera`, which side of a cut keeps its metal as `--cut-keeps`, and which face its lines are on as
  `--cut-lines`. A hidden electrode's own name hides it alone, so `--hide lens` leaves
  `lens-ground` drawn.
- The cut can be colored by how strong the electric field is, instead of by the potential: **Field
  strength** on the cut bar, or `--cut-color field` on `einzel render still`. The scale is
  logarithmic, so the strong edges of an electrode do not wash out the rest of the plane.
- The cut can be tilted: two sliders under the picture turn the plane about its own axes, and **Face
  me** turns it square to where you are looking from. `--cut-tilt a,b` on `einzel render still`, in degrees.
- `einzel render surface --view top` has a scale: a strip of the surface's colors with their potentials,
  and each electrode's color at what it holds. The surface is lit evenly in that view, so a color on it
  is the color on the strip.
- A **Surface** tab in the window draws the potential on a plane as height above it, the picture
  `einzel render surface` makes, with the plane, offset, height and view chosen in the tab. Drag the
  picture to turn it, and **Save view** writes it as it is turned; on the command line that is `--camera az,el`.
- The ions run over the potential surface: `einzel render surface --ions`, and an **Ions** row on the
  Surface tab, where they can be colored by m/z or by how each one ended (`--color-ions mz` or `fate`). Of more than a hundred, a hundred are drawn, with some of every kind. The picture says so when they fly far enough from its plane, or through a field that changes, that the
  surface under them is not the one they met.
- Clicking an electrode marks it in the picture: the others fade and a box goes round it. Under the
  picture, a key says what the colors of the crosses where flights stopped mean, with how many of
  each.

- A new device template, `ion-processor-3d`: the whole Ion Processor of the Orbitrap Astral as a
  volume, from its paper - the 100 mm high-pressure region with its bent DC wedges, the diaphragm,
  and the 80 mm low-pressure region with the slotted Pull and the auxiliary DC sheets of the
  paper's Figure 3. Sizes the paper does not state are read off its drawings and marked as guesses;
  the depth of the teeth and the V at the extraction slot are fitted so the extraction reaches the
  time focus the paper measures at, by a study of the whole operating cycle that ships beside it in
  `tools/ion-processor-cycle`.

- **A run can start from the ions another run recorded** (schema 0.35). A source's `recorded` block
  names a crossings table and a plane, and says where to put them in this model and how to turn them;
  each ion starts in its own state at its own time. So a trap and the analyzer it feeds can be two
  models. The crossings table gains a `charge` column at its end.
- The window reads in plain words: what became of the ions instead of a command line, settings named
  in words with a search box and an explanation of the one being typed into, calculated values in
  their own units, and results that start with what was measured. **Undo** is in the toolbar and on
  Ctrl+Z. **Side**, **Top** and **End** follow the way the instrument runs, so Side always shows its
  length.

- A model opens with its ions on show: the part of a flight behind metal is drawn as a pale line over
  it. **Show hidden ions** turns it off, and `einzel render still --through-metal` draws the same.
- **Color ions by m/z or by outcome.** The window's new chooser colors the paths and the played ions by energy,
  by m/z with a key naming each ion, or by whether each arrived or was lost. `einzel render still` and `render film`
  take `--color-ions energy|mz|fate`. A model with several kinds of ion flown as trajectories can now be opened
  in the window and drawn; it had been refused. The marks for lost and unfinished ions changed shade so that
  readers who do not tell red from green can tell them from arrived ones.
- **Settings are tried on the picture as you change them.** Type a value, step it with the up and down arrows, or drag the new
  slider, and the ions' paths and the metal follow. Enter or letting go of the slider keeps it, Esc goes back, and nothing is
  written until then. A model that takes more than a second to draw follows its voltages where it can and otherwise waits for Enter.
- With no model open, the window offers the models opened last and every shipped instrument to start
  from.
- A gas can be made to scatter an ion more weakly the faster they meet, as a real molecule is
  scattered: `crossSectionSpeedExponent` beside the cross section. Schema 0.36. Left out, nothing
  changes, and the shipped traps leave it out: neither the ions they detect nor their peak widths
  depend on it.
- **How long a phase lasts, and what it sets, can be scanned**, so the delay before a pulse is a setting like any other: they are in a group of their own, Phases, beside the picture, and `einzel scan model.json --parameter sequence/0/duration` takes them.
  A setting that every phase gives its own value is marked, and a scan of it is refused, since it would change nothing.
- `einzel regime model.json` says between where and where along a flight the gas makes the way it is calculated doubtful. It is what the window's Gas check does.
- What an electrode holds can be a formula: type `= rod RF` in its box in the window, or `einzel electrode set --rf-volts "= rodRF"`. One setting then drives as many electrodes as follow it.
- Typing in the Scan tab's lists goes to the entry that starts with it, such as `m/z`.
- A new electrode's potential can be a formula, in the window's form and with `einzel electrode add --volts "=9 * ringStepVolts"`, so an end plate can follow the rings before it from the start.
- A setting that is worked out from others has a **Change...** button that goes to the one it is worked out from.
- **Advice beside a result names the setting to change, and has a button that goes to its box.** "Launch more ions" is `Raise "ions flown"`, with **Go to ions flown**.
- Scan says under the figure chosen what it is. The focusing coefficients are called "focusing |C1|", |C2| and |C3|, on graphs too: they are magnitudes, and never cross zero.
- A number with no unit says what it is a number of, in the window and in `einzel outline`: an energy spread is "part of the energy: 0.01 is 1 %".
- **Check mesh**, on the Results tab, says whether the answers depend on the mesh. It works every figure out again at half the cell size and writes beside each one how far it moved, and above them which moved by
  more than their uncertainty. `einzel mesh model.json` does the same. In a gas, a figure of one ion is given with no verdict, since other collisions move it too. A mesh whose finer one is too large is refused before anything is solved, with a cell
  size that can be checked.
- **A field can have a second generator beside its RF**, for resonance excitation, isolation and ejection in a trap: **Another frequency...** on an electrode's card, or `einzel electrode set model.json --name plate --drive excite --rf-mhz 0.1 --rf-volts 2`.
- Results says why each figure it has no number for is missing, such as "none of the 30 ions reached the detector: 30 were still in flight at the time limit".
- Ions still in flight when the time runs out are marked "still flying" in the picture's key, apart from those the calculation gave up on.
- **The energy spread and the energy offset can be scanned**, searched over and given tolerances, on the Scan tab and with `einzel scan model.json --parameter source/cloud/energyFractionSpread`. In a model's file either can be a formula
  (`{"expression": "energySpread"}`), which is schema 0.37.
- A point of a scan, a search or a tolerance check that has no figure says why: how many ions reached the detector and what the others hit, or what the model would need to have the figure at all. `einzel run` names the electrode an ion ended on.
- A gas can be set by its name: type `helium`, or `He`, for the mass of its molecule, in the window or as `einzel outline --set transport/gas/mass=helium`. The settings say which gas a mass is.

## Bug Fixes
- `einzel boundary` reads its threshold in the figure's own unit, as it prints it: 20 for a flight time is 20 us. It had
  been taken as 20 seconds. Searches of a transmission, which has no unit, are unchanged.
- The rods of a cross-section are drawn as long whether or not the ions get through them. A mass filter that lost its ions half way was drawn with shorter rods, and a trap that threw them out sideways a tenth of a millimeter deep.
- Where ions land is drawn to one scale along both axes, and a transmission that does not change over a scan is drawn from none to all and not as noise.
- Metal seen exactly end on can be clicked.
- The uncertainty of a fraction no longer runs above one or below nothing.
- **See through metal** in the window is as clear as in a saved picture. Grounded electrodes had all
  but vanished.
- The 3D and Top views look down on the instrument. They looked up at it from underneath, in the
  window and in `einzel render still --view iso` and `top`.
- The cutting plane's chooser can be read. It was white on pale gray.
- The `astral-3d` and `compact-astral-3d` templates' mirrors are focused in energy, as their notes
  said they were. Their third and fourth electrodes' voltages and the board gap had been solved for a
  layout with one unfinished mirror, and the period fell 1.4 parts per million for each electronvolt:
  a packet with a real energy spread arrived seven times too wide. One ion's flight time moves by
  0.2 percent. The mirror voltages are parameters now, `mirrorU1` to `mirrorU4`.

- Pictures of an ion that turns round many times show each turn at its real depth. The path was drawn
  through too few points, which cut the tips off.

- The `ion-processor-3d` template's extraction slot opens into a long trench, as the paper draws it.
  It had been a pocket the length of the slot, whose end walls squeezed the packet as it left.


- The crosses that mark where each flight stopped are a few pixels across at every zoom. They were
  sized from the whole instrument, so on a long device they were wider than its bore and hid the
  ends of the flights.

- A cloud flown with space charge now counts the ions still flying at the end as confined. It
  reported 0 percent, so a trap holding every ion read as empty. Stored results of such runs read
  as out of date in `einzel verify`.
- `einzel estimate`'s advice on a coarser cell size delivers the saving it promises. On a thin
  cross-section, and wherever three printed figures fell just short of the step they named, it
  promised up to twice what asking for that size gave.

- Pictures of a model with several kinds of ion and a density show those ions. The window, `render still`
  and `render animation` had drawn one ion that was none of them, and a watched run the first alone; `render section --at-us` now draws the
  instant asked for, and `einzel compare`, which takes one ion, says so.
- `einzel render section` and `render animation` carry the warnings of the density run they draw, on the page
  and in `--json`.
- A section of a density in a field given by a formula is sized to the region the density is stepped over. It
  had been sized from the source and the detector, and could cut the packet off.
- `einzel preview` refuses a model that computes a density. It had flown one ion and reported its flight time.
- Results shows what each kind of model is run for: where a lens focuses, whether a trap holds and how fast its ions oscillate, a packet's
  emittance, and a density's transit time, transmission and spread, each with an uncertainty. For a density it had listed focusing figures of an ion the
  run never flew. A test or a study that asks such a model for a figure of flown ions is now refused, and its transmission is what the detector collected.
- Results and `einzel preview` work for a model of several kinds of ion, which they refused: each ion's figures are under its own name.
- Beside each figure, Results says in words where its uncertainty comes from, and the plot of a run scrolls with its figures and no longer
  leaves them two rows.
- No line is drawn, and no regime reported, along a path through a phase that computes a density.
- A volume that switches voltages and has no RF is no longer reported as driven at 1 Hz.

- Dragging in the window turned the instrument the wrong way: what was nearest went left when you dragged right, and
  up when you dragged down. It now goes with the mouse. Two quick drags from one spot no longer count
  as a double click, which enlarged the picture or fitted it again.

- `einzel render section` of a round model is right on every plane. On any but the one through the axis, metal was drawn where there was none and
  left out where there was. Draw those figures again.
- Settings that would change nothing are refused: a phase given a setting it cannot change or one worked out by a formula, and one setting named twice in a study.
- A gas flow with places where the calculation had no answer (NaN) is refused. It had stopped the run. Files of hundreds of megabytes can be read.
- No frequency is given for an ion that did not go to and fro at least twice, and no spread for a density that has left. A density whose
  grid cannot be made coarser has its figures left out of Results, with `density.not-compared`.
- Studies that rank by an extension, reports, previews and mixtures carry warnings that had been dropped.
- A model started from a recording is turned only where that brings the ions' heading clearly closer to the model's, and is placed by all of its ions.
- Typing in the window is not lost when a list or a picture is brought up to date.
- Undoing a tie, a new parameter or a removal is journaled as the `einzel parameter` command that does it.
- `einzel test` goes on after a test that asks for something that cannot be answered, and says which failed and why.
- An ion no longer flies through the metal on either side of a hole in a ring made by sweeping an outline (`revolve` with `subtract`), and the field beside such a hole is solved with that metal in it.
- An extension that had answered is no longer refused for having returned nothing, which could happen when two copies of
  Einzel started one at the same moment, or when the computer was busy.
- `einzel boundary` and `einzel optimize` with `--dry-run --json` exit 0. They had exited as a search that did not converge.
- A dry run of a sweep, a boundary search or an optimization refuses a parameter the model does not have, as the run does.
- A cloud whose ions met gas outside an imported pressure or flow file says so on its transmission, with or without space charge.
- Two electrodes of a cross-section that touch are not refused as overlapping because of rounding, and two polygons of one height that
  overlap end to end are refused. A hole of no thickness in a volume electrode is refused.
- The regime is judged at the fastest of the RF generators that are switched on, not at the first one written.
- The hole offered in an electrode of a cross-section is a slit right through it. It was a pocket inside the metal, which no ion reaches.
- What is wrong with a model is said before where it is, by the name of its setting where it has one, and advice in the window gives a value as it is typed and not as the file writes it.
- The Gas check lists what makes a result invalid before what only qualifies it.
- `einzel outline` shows every digit of a whole number. A random seed read `2.02401E+07`.
- A part from a file that has been turned keeps its angle about its own middle, so the angle can be typed over, scanned or turned back without the part moving away (`rotateAbout` on a mesh, schema 0.37). A hole cut in a part turns with it.
- A detector turned away from the ions and back again is where it was. It could end up on the ion source, and the flight was over at once.
- Renaming an electrode the detector collects leaves the others that name covered still collected.
- **Side** shows a model of one ring, a Paul trap or an orbital trap from its side. It had shown the end.
- The history says both parts of a move along two axes.
- A hole that would touch no metal is refused, and one left to itself is put where the metal is.
- An electrode that a phase of the sequence drives is no longer given a formula that quietly takes it away from the phase.
- A study file of a parameter that every phase sets is refused. It gave the same answer at every point.
- A study run by its path in a folder that is not a project stores its results where they were first stored, and a model kept outside `models/` is listed once it has been run.
- A transmission of zero has an uncertainty, and the fraction of ions still held no longer runs above one or below nothing.
- `einzel regime` exits 2 for a density in a gas too thin for one, and 1 for a model of several kinds of ion, which it does not answer about.
- A length measured between ends written like `12e-1` is shown to the digits it has.
- A model file that is deleted, or held by another program, while it is open is said to be so at the next change of a setting. The window closed.
- **Scan it...** offers a range round the value a setting has now.
- The boxes for a hole follow an electrode that is moved while they are open, and what is typed for one of an electrode's voltages stays when the other is set.
- A STEP file with a coordinate no part could have is refused. It was read without end.
- A number typed over a formula is taken when the model does not work with it yet, and what is then wrong is said. Two settings that have to change together could be changed in one order and not in the other.
- What is wrong with a form for a new electrode is said on the form, and not on the card of the one selected.
- An uncertainty too small for the digits shown is given as "give or take 3.2E-07". It read "72.4524 to 72.4524".
- A box left empty in the Scan tab is said to be empty.
- **Change...** beside a setting worked out from others goes to the setting while a search is typed.
- A resolving power in Results says when it is of few ions, or of the ones that arrived and not of all that were launched, as a run does.
- A study or a project test of a density no longer gives a transit time, a width or a mobility resolving power where less than a millionth of the ions are there to have one.
- **An ion that flew out of a trap through a slot with no detector behind it is no longer counted as confined.** It is listed as "left the instrument". Runs, scans and tests of `confined` and `meanKineticEnergy` on such models give different numbers, and `einzel verify` marks earlier runs. The phases of a sequence that alternates with a density count them too, and ions beyond the density's grid when they become one.
- The picture stays on the instrument when ions fly out of it. It had zoomed out to hold flights meters long.
- The Sequence tab says what a phase changes on every supply an electrode is on, and of fields with no electrodes. Of a phase that only turned on a second generator it had said that nothing changes.
- The Sequence tab's lists and buttons tell a screen reader which phase they belong to.
- **Traps in thin gas are no longer warned that the gas flows as a fluid.** The check compared the ion's free path with the instrument's size, where it is the gas's own that decides. Results, `einzel regime` and the Gas check tab now give both; `--json` has
  `gasMeanFreePathMm`, and `knudsen` and `apertureMm` have new values.
- The collisions a run reports per flight and per RF cycle count the gas's motion. For a slow or trapped ion they had been up to a thousand times too few. The flights themselves have not changed.
- How far an ion goes between collisions is given for the speed it has. For one that has cooled it had been up to ten times too far. In a gas that flows, it and the collisions are of the ion's speed through the gas.
- Scans, searches, tolerance checks and project tests of ions in a gas say when the gas is outside what flying ions can describe, as a run does.
- An ion standing in a gas jet several times faster than sound is hit as often as it should be. Results in such a jet change.
- The path of an ion that leaves the instrument is drawn with all the points it needs. It had been drawn as a few straight lines, through metal it never touched.
- Typing a place for a detector or a source whose other coordinates are formulas no longer takes away the box it was typed in. `einzel outline --set` sets such a value too.
- **Check mesh** and `einzel mesh` no longer say that a normalized emittance does not move whatever it did.
- Removing the only electrode of a volume is refused with what to do: add what takes its place first.

## Performance

- **Tolerance sweeps of volume models can run 1.2 to 1.6 times as fast**: `einzel sweep ... --start-from-solved`, or **Solve each field starting from the others** in the window. Each field is as accurate, and the last digits of a result differ.
- **Diffusion runs are 1.6 to 2.7 times as fast.** A run of the PNNL ion funnel went from 168 s to 62 s. Results are the same to the last digit.
- **Most traps and volume models run in half to two thirds of the time and hold a third to a half of the memory.** `lcq-ion-trap` went from 21 s to 10 s,
  and `linear-ion-trap-3d` from 948 MB to 293 MB. A run solves its field once where it solved it up to three times, and several tests of one model share one solve.
- `einzel estimate`, and the window's cost check, say how much memory the program may use while it runs as well as how much it needs, and time a density run on your computer instead of quoting a rate that had become up to twenty times too slow.
- `einzel estimate` on a scan or a tolerance sweep allows for several instruments being worked out at once. It added up their times, and could say 14 minutes for a sweep that takes half a minute.
- `einzel estimate`, and the window's cost check, are much nearer the time a run or a study takes. Models with traps and volumes were quoted several times too long: `linear-ion-trap-3d` 32 s for a run of 5. The check itself
  takes one to three seconds longer. `--json` has two new fields, `warmUpSeconds` and `flightsBilled`.
- **Volume models with thick electrodes solve up to three times as fast**, and no longer slow down at some mesh sizes, which had also made their time estimates too short. They hold about half as much memory again, and
  the last digits of their fields differ, so `einzel verify` reports that the solver has changed since an earlier run. Thin slabs between mirror faces gain the most, and some that did not converge now do. Volume models with thin electrodes hold about a third less memory: `linear-ion-trap-3d` 112 MB where it was 170.
- **Solving a volume model is 1.2 to 2.4 times as fast on a 24-core machine**, most on models with thin
  electrodes such as `linear-ion-trap-3d` (10.2 to 4.3 s). The field is the same to the last bit on
  any number of processors. On a single processor small models are up to a quarter slower.
- **Large volume models use a graphics card where there is one.** Any NVIDIA card with room for the mesh is found and checked when it is first needed; there is nothing to install or
  set but its driver. `linear-ion-trap-3d` at half its cell size solves in 21 s against 45. It is used from four million nodes, more than any shipped model has at its own mesh, and the field is the
  same to the last bit. `einzel doctor` says what was found, `einzel doctor --check-card` whether it works, a run's manifest records what was used, and setting `EINZEL_COMPUTE=cpu` turns it off.
- The Results pane and `einzel test` solve a model's field once for all the figures asked of it. It takes about half the time or less where the field is solved, and the numbers are the same.
- Secular and oscillation frequencies are read across all processors: seconds became a fraction of one on a long hold.

## Breaking Changes

- `render section`, `render plot` and `probe` take the format from the name given to `--out`, and refuse one that ends in neither `.svg` nor `.pdf`.
- `einzel ext register` no longer writes over an extension of which only one file is there.
- A model whose phase gives a value to a parameter worked out by a formula does not validate. The value was never used.
- In `--json`, the severity of a warning or an error is its name (`"Qualified"`, `"Error"`) from every command, where some wrote a number, and whether a warning may be silenced is `suppressible`, where some wrote `isSuppressible`.
- An energy spread (`energyFractionSpread`) of 1 or more does not validate. It is a fraction of the energy, and 5 for "5 eV" or "5 percent" had been flown as five times the energy.
- A `revolve` in a volume stands where its `centerX`, `centerY` and `centerZ` say. They were read and ignored.
