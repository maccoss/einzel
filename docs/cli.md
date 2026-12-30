# Command line

The primary surface. A peer of the MCP server and the shell, not a layer under
them — all three drive the same command objects, so a capability reachable from
one is reachable from all.

## The loop

No protocol, no session, no network. Read files, edit files, run commands, read
output.

```
einzel doctor                                # is the installation sane
einzel schema                                # what a model may contain
einzel templates                             # what devices ship
einzel init demo                             # create a project
einzel new demo/models/q.json --from-template quadrupole
$EDITOR demo/models/q.json                   # edit text
einzel validate demo/models/q.json           # instant
einzel estimate demo/models/q.json           # what it will cost
einzel solve demo/models/q.json              # the field, and how it went
einzel run demo/models/q.json --vtu          # run, and write a ParaView trajectory
einzel report demo                           # what has been run here, as one page
```

## What one model contains

`einzel schema` says what a model *may* contain. `einzel outline` says what one
*does* — its declared parameters, with everything needed to show or change them:

```
quadrupole  schema 0.3
  inscribedRadius      5                                mm        1 to 50 mm
  rodRatio             1.1468                           1         1 to 1.4 1
  rodRadius            inscribedRadius * rodRatio       mm        (derived)
  cellSize             inscribedRadius / cellsPerRadius mm        (derived)
```

```bash
einzel outline models/q.json --set inscribedRadius=7
```

**The value is in the parameter's own declared unit.** A person editing a 5 mm
radius types 7, and demanding 0.007 would ask them to do the conversion the format
exists to make unnecessary.

**A derived parameter shows its expression and is not settable**, because its value
is that expression's — setting it would set a consequence, and the two would
disagree at the next resolve. Turn one of the parameters the expression is over, and
everything downstream moves with it.

**Below the parameters are the values the model gives where it uses them**: its ions, its gas and its flight. Most instruments
declare parameters for their radii and voltages and write the ion's m/z in the ion, so no parameter changes it. Each is set by where
it is in the document:

```
ions
  ion/massToCharge                   500                Da
  source/position/y                  1                  mm
  source/cloud/ions                  1                            (not declared)

gas
  transport/gas/model                none                         none | hardSphere | langevin
```

```bash
einzel outline models/lens.json --set ion/massToCharge=800 --set source/cloud/ions=100
einzel outline models/lens.json --set transport/gas/model=none      # vacuum
einzel outline models/trap.json --set transport/gas/mass=helium     # a gas by its name, in a model that has one; what came with it, and what is another gas's still, is said
einzel outline models/lens.json --set source/cloud=none             # one ion again, with no spread
```

A model operated in phases lists how long each lasts and what it sets under `phases`: `sequence/0/duration`, `sequence/1/set/gatePotential`. A parameter marked
`(every phase sets its own)` is changed there; its own value is never used.

`source/direction/x`, `y` and `z` are which way the ions set off and `detector/normal/x`, `y` and `z` which way the detector faces, which is
toward the ions. Only the three together count, so `1, 1, 0` is halfway between x and y. `transport/mobility/zeroField` is listed for a
model that follows a density; `transport/mobility=none` has it worked out from the gas's cross section.

`transport/mode` is `trajectory`, which flies each ion, or `diffusion`, which follows how densely they are spread. A density needs a gas,
a region that ends where the detector is, and for a strong field `densityStep/scheme=implicit`, without which a run can take hours. The
command line sets only what it is told and names what is missing; `densityGrid=none` and `densityStep=none` take those blocks out.

```bash
einzel outline models/lens.json --set transport/densityGrid/intervalsX=512 --set transport/densityStep/scheme=implicit --set transport/densityStep/gain=16
```

The value is in the unit listed, `none` takes a value out where a model may do without it, and `(not declared)` marks one the model
leaves out, with what a run takes for it. A value worked out by a formula is refused, naming the parameters in it. A slash in front, as
an error's path has, is accepted; it is not printed because Git Bash turns an argument that starts with one into a Windows path. What is
not listed is edited in the file.

**A study varies one of these too**, by the same name, wherever it takes a parameter (`docs/optimization.md`):

```bash
einzel scan models/lens.json --parameter ion/massToCharge --from 200 --to 1200 --figure axisCrossing
```

**A model that does not validate still has an outline**, with the errors alongside.
That is what live validation needs: a person editing a parameter into an invalid
state must still see the tree rather than have it vanish until they undo what they
typed.

This verb exists because the shell needs it and may not do it itself — UI-1 puts
file format knowledge outside the window. It is a CLI verb rather than a shell
method because AGT-2 says nothing exists only in the shell, and an agent that wants
a model's knobs without parsing the document needs exactly the same answer.

## Finding out what exists

An agent starting from a project directory and prose has no forum posts to search
and no decades of example files in its training data. The platform has to be able
to describe itself, which is what these three are for.

| Command | Does |
| --- | --- |
| `einzel schema [--study]` | The model format as JSON Schema, **generated from the document types**; `--study` gives the study-file format instead |
| `einzel schema --field <path>` | What one place in a model is and what may be written in it, named as an error names it: `source/cloud`, `fields/0/solve` |
| `einzel schema --units` | Every unit symbol a document may use, with its dimension in SI base units and what one of it is in SI - printed from the registry that reads them (`--json` for the same as data) |
| `einzel templates [name]` | List device templates, or print one |
| `einzel examples [name]` | List the reference corpus, or print one |
| `einzel doctor [dir] [--check-card]` | Check the installation, and a project if given; `--check-card` also tries the graphics card |

The schema is generated by reflection over the document records, with descriptions
taken from the XML documentation comments the build already requires (AGT-7). A
property added to the format appears in the schema without anyone remembering to
add it. That is the point rather than a convenience: a schema that has quietly
drifted from the code is worse than none, because it is trusted.

If the XML file is absent the schema still emits, structurally complete and
without descriptions, and says so in its own `$comment`. `doctor` reports it too.

**`doctor` lists the graphics cards** and says what is done with each: used, or why not. Having none is not a fault. It finds and opens a card but does not try it, which takes
about a second and is done before the first solve that uses one; `doctor --check-card` tries it now, and says whether it passed.
Volume meshes of four million nodes or more are solved with the help of a card that does double precision, and the field is the
same to the last bit as without one. `solve` names the card where one took part, as `device` under `--json`. Setting the environment
variable `EINZEL_COMPUTE` to `cpu` keeps every solve on the processor; unset, or `auto`, allows a card.

## Working

| Command | Does |
| --- | --- |
| `einzel init [dir] [--vcs git]` | Create a project directory, an example model, and `AGENTS.md` |
| `einzel new <model.json> --from-template <name>` | Start from a shipped device |
| `einzel new <model.json> --from-example <name>` | Start from a reference model, **and get its test** |
| `einzel new <model.json> --from-model <model.json>` | Copy a model of your own, **with every file it reads** (see below) |
| `einzel validate <model.json>` | Units, bounds, dimensions, regime validity, each problem with the line of the file it is on (`lines` under `--json`, in the order of `errors`). Instant |
| `einzel outline <model.json> [--set <name>=<value>]` | The declared parameters with their units, bounds, descriptions and what each resolves to in SI, and the model's ions, gas and flight; `--set` changes one, in the unit listed. A value outside its bounds is written and exits 1, and stderr says it was written and gives the command that puts it back |
| `einzel electrode list <model.json>` | The electrodes: shape, where each is, which way it can move and which faces it can be resized at |
| `einzel electrode move <model.json> --name <name> --by-mm x,y[,z]` | Move one (see "Moving and adding electrodes") |
| `einzel electrode resize <model.json> --name <name> --face <face> --grow-mm <d>` | Larger or smaller at one face: `low-x`, `high-x`, `low-y`, `high-y`, `low-z`, `high-z`, `radius` or `bore` |
| `einzel electrode resize <model.json> --name <name> --face begins\|ends --grow-deg <a>` | A curved plate longer or shorter at one end |
| `einzel electrode corner <model.json> --name <name> --corner <n> --by-mm a,b [--add] [--along x\|y\|z]` | Move one corner of its outline, or with `--add` make a new one after it |
| `einzel electrode corner <model.json> --name <name> --corner <n> --remove [--along x\|y\|z]` | Take a corner out |
| `einzel electrode turn <model.json> --name <name> --about x\|y\|z --degrees <d>` | Turn one about its own middle: anything in a volume but a sphere |
| `einzel electrode set <model.json> --name <name> [--volts <v>] [--rf-volts <v> [--drive <generator>] [--rf-mhz <f>]]` | What one holds: a constant potential, and an amplitude from a generator. Either is a number of volts or a formula, `--rf-volts "= -rodRF"` |
| `einzel electrode copy <model.json> --name <name> --by-mm x,y[,z] [--as <name>]` | Another like it, that far away |
| `einzel electrode add <model.json> --shape <shape> --at-mm x,y[,z] --volts <v>` | A new one, with `--size-mm` or `--radius-mm`; a ring round the axis takes `--at-mm x --size-mm x --inner-mm <r> --outer-mm <r>` |
| `einzel electrode add <model.json> --shape ring --at-mm x,y,z --inner-mm <r> --outer-mm <r> --length-mm <l> --axis x\|y\|z --volts <v> [--from-deg <a> --to-deg <a>]` | A ring in a volume, or the part of one between two angles |
| `einzel electrode add <model.json> --shape mesh --file <part.stl\|part.step> --volts <v> [--file-unit mm\|cm\|m\|um\|in] [--at-mm x,y,z] [--copy]` | A part drawn in a CAD program |
| `einzel electrode cut <model.json> --name <name> --radius-mm <r> [--through x\|y\|z] [--at-mm x,y,z]` | A hole right through one, round; `--size-mm a,b` for a rectangular one |
| `einzel electrode fill <model.json> --name <name> [--hole <n>]` | Take a hole out again |
| `einzel electrode repeat <model.json> --name <name> --count <n> --by-mm x,y[,z] [--step-volts <v>] [--alternate]` | Make it the first of a row of electrodes like it, evenly spaced |
| `einzel electrode rename <model.json> --name <name> --as <name>` | What it is called |
| `einzel electrode remove <model.json> --name <name>` | Take one out, with the settings nothing else uses |
| `einzel ion add <model.json> --mz <Da> [--charge <n>] [--name <name>]` | Another kind of ion, otherwise like the last there is (see "Several kinds of ion") |
| `einzel ion rename <model.json> --ion <ion> --name <name>` | What its results are reported by |
| `einzel ion remove <model.json> --ion <ion>` | Take one out |
| `einzel plane add <model.json> [--at-mm x,y,z] [--facing x,y,z] [--name <name>]` | Record each ion that crosses a plane, and let it fly on (see "Recording ions on their way") |
| `einzel plane rename <model.json> --plane <plane> --name <name>` | What its crossings are reported by |
| `einzel plane move <model.json> --plane <plane> --by-mm x,y[,z]` | Move one (see "Moving the source, the detector and the recording planes") |
| `einzel plane turn <model.json> --plane <plane> --facing x,y,z` | Point one another way |
| `einzel plane remove <model.json> --plane <plane>` | Take one out |
| `einzel magnet add <model.json> [--tesla x,y,z] [--from-mm x,y,z --to-mm x,y,z]` | A box with the same magnetic field all through it (see "Adding a magnet") |
| `einzel magnet move <model.json> --magnet <magnet> --by-mm x,y[,z]` | Move one |
| `einzel magnet resize <model.json> --magnet <magnet> --face <side> --grow-mm <d>` | Larger or smaller at one side: `low-x`, `high-x`, `low-y`, `high-y`, `low-z` or `high-z` |
| `einzel magnet remove <model.json> --magnet <magnet>` | Take one out |
| `einzel source list <model.json>` | What the model starts from, and what recorded ions its project holds that it could start from |
| `einzel source from <model.json> --file <recording.csv>` | Start its ions as another model's run recorded them: `--plane`, `--way through\|back`, `--in-place` (see "Starting one model where another ended") |
| `einzel source reset <model.json>` | Describe its ions again, as a cloud like the one recorded |
| `einzel source move <model.json> --by-mm x,y[,z] [--ion <ion>]` | Move where its ions start |
| `einzel source turn <model.json> --facing x,y,z [--ion <ion>]` | Point its ions another way |
| `einzel detector move <model.json> --by-mm x,y[,z] [--plane <plane>]` | Move where flights end |
| `einzel detector turn <model.json> --facing x,y,z [--plane <plane>]` | Face it another way |
| `einzel detector size <model.json> --radius-mm r \| --no-edge [--plane <plane>]` | How far from its middle it reaches |
| `einzel parameter add <model.json> --name <name> --unit <unit> --value <v>` | A parameter of the model's own, or with `--formula` one worked out from others (see "Working a parameter out from others") |
| `einzel parameter tie <model.json> --name <name> --formula <formula>` | Have one worked out from others |
| `einzel parameter free <model.json> --name <name> [--value <v>]` | Have one hold a number again: what its formula comes to, or the one given, which is written whether or not the model validates with it, as `outline --set` does |
| `einzel parameter remove <model.json> --name <name>` | Take out one nothing uses |
| `einzel gas flow <model.json> --file <flow.vti>` | Read the gas's velocity from a flow calculation's file (see "A gas from a flow calculation") |
| `einzel gas pressure <model.json> --file <pressure.vti> --unit <unit>` | Read its pressure from one |
| `einzel gas flow\|pressure <model.json> --remove` | Have it be the same everywhere again |
| `einzel phase list <model.json>` | The phases the model is operated through, what each sets and ramps, and what a phase of it can change |
| `einzel phase add <model.json> --duration-us <t> [--name <name>] [--after <phase>]` | A new one, starting as the one before it ends (see "Editing the phases") |
| `einzel phase set <model.json> --phase <phase>` | Change one: `--duration-us`, `--rename`, `--hold`, `--ramp`, `--mode` |
| `einzel phase remove <model.json> --phase <phase>` | Take one out |
| `einzel project [dir]` | What the project holds (models, studies, figures, tests, extensions) and the state of each model (see below) |
| `einzel estimate <model.json\|study.json>` | What a run or a whole study will cost, before starting it (GRD-8) |
| `einzel solve <model.json>` | Solve the fields only, and report how they went |
| `einzel probe <model.json> --at-mm x,y,z` | The potential and electric field at a point, or along a line (`--line-mm ... --to-mm ... --samples N`), of the composite field a run flies through. `--out line.svg` draws the line, `--of field` its strength and not its potential |
| `einzel run <model.json>` | Run; writes a manifest and a result. Reports the ensemble too when the model declares a source cloud, and says where it has got to every 30 s (`--progress`) |
| `einzel sweep <study.json>` | Tolerance Monte Carlo, and which parameter binds first |
| `einzel sweep <model.json> --tolerance <name>=<x> --figure <figure>` | The same with no study file to write first. `--tolerance` once for each parameter that is not held exactly, with the most it is off by in its own unit; `--draws` (200) instruments, `--seed` (1), `--normal` where a tolerance is one standard deviation and not a limit, and `--start-from-solved` to solve each field starting from the others, which is faster and moves the last digits |
| `einzel scan <study.json>` | One parameter across a range: one row per point, and a curve |
| `einzel scan <model.json> --parameter <name> --from <a> --to <b> --figure <figure>` | The same scan with no study file to write first: it writes one into `studies/` and runs it. `--points` (11), `--log` for points spaced by ratio (the first parameter's; the second's are spaced evenly), `--also <name>=<a>:<b>` for a second parameter, read at every pair with the first and drawn as a map, `--ions` for a cloud figure |
| `einzel boundary <study.json>` | Bisect onto a stability boundary, to ACC-6 (Class B) |
| `einzel boundary <model.json> --parameter <name> --from <a> --to <b> --figure <figure> --threshold <value>` | Where the figure crosses a value, with no study file to write first. The value is in the figure's own unit; `--inside above\|below` (above) says which side of it is the one wanted |
| `einzel optimize <study.json>` | Search the declared parameters for a better design |
| `einzel optimize <model.json> --parameter <name> --from <a> --to <b> --figure <figure>` | Find the best value of one parameter with no study file to write first, as `scan` does: it looks over the whole range, then closes in on the best of what it saw. `--sense minimize\|maximize` where the figure's own is not what is wanted, or `--target <value>` for the parameter that brings the figure to a value, in its own unit; `--look` (15) places first and `--tries` (60) in all. `--also <name>=<a>:<b>` varies another parameter with it, as often as wanted, each adding 60 tries |
| `einzel preview <model.json>` | A fast, deliberately inexact look, marked as such (GRD-5). Refused for a model that computes a density, which has no flight time to preview. Of several kinds of ion, each one's flight time: `flown` in the JSON, where the model's own is null, and what is warned of some of them under their names |
| `einzel test [dir]` | Run the project's tests. One that asks what cannot be answered, a figure there is none of or a unit that is not of it, fails by itself and says why; the rest still run |
| `einzel expect <model>` | Write a test of what a figure of a model should be, change it, or take it away |
| `einzel verify [dir]` | Are the stored results still the answer? (GRD-10) |
| `einzel report [dir]` | An account of what has been run, as one self-contained page (Amendment 43) |
| `einzel compare <model.json> [--ions N]` | Run both transport modes on the same model and report where they disagree (REG-3) |
| `einzel regime <model.json> [--samples N]` | Fly the ion and say between where and where along its path the way it is calculated does not hold in the gas (REG-2). Exits 2 where it does not, and for a density where the gas is too thin for one. A model of several kinds of ion is refused, and exits 1. The window's Gas check |
| `einzel mesh <model.json>` | Work every figure out again at half the cell size, and say how far each one moves and whether that is further than the uncertainty given with it. The same ions fly through both. Writes nothing. The window's Check mesh |
| `einzel export <model.json>` | Write the solved field as VTK ImageData for ParaView; `--composite` writes the summed field and E at one instant on a grid |
| `einzel render section <model.json \| spec.json>` | Draw a plane through the instrument as line work |
| `einzel render film <model.json>` | The same picture with its ions moving along their paths, as a GIF that slides and web pages play. The instant and the rate are written on every frame |
| `einzel render still <model.json>` | Draw the viewport's shaded 3D picture to a PNG, headlessly - the same composition and camera the window uses |
| `einzel render surface <model.json>` | Draw the potential on a plane as height above it - SIMION's potential-energy view - to a PNG, with conductors as flat plateaus at their own potential and the height scale on the picture |
| `einzel render plot <model.json \| stored.json>` | Draw what a run or a scan stored as a graph: when the ions arrived, where they landed, a study's curve, or how a tolerance sweep spread |
| `einzel render animation <spec.json>` | Draw a flight as numbered vector frames on the spec's declared time mapping (RND-7) |
| `einzel ext list \| test \| register` | The extension authoring loop: list what is installed with each license and what the sandbox does not enforce, run an extension's tests, or scaffold a new one that runs immediately |
| `einzel agents-md [dir]` | Regenerate the platform layer of `AGENTS.md` (PRJ-6) |
| `einzel agents tasks \| setup \| score` | Release tooling for the agent acceptance suite: list the tasks, prepare a project for an agent to attempt one, score what it left behind |
| `einzel --version` | Engine version |

| Option | Effect |
| --- | --- |
| `--json` | Machine-readable output, including the full result envelope |
| `--dry-run` | Say what would be written, and write nothing |
| `--vtu` | `run` only: write the trajectory for ParaView, or the density for a diffusive model - including a sequenced run that ends in the diffusive description |
| `--at-us <t>` | `render section` and `render surface`: the instant to draw a driven field (or, for a section, a diffusive density) at |
| `--cycle-mean` | `render surface` only: draw the potential averaged over one drive cycle - for a sinusoidal drive, the DC part - instead of an instant. Refused for a field with no drive (static, or a sequence of static states) |
| `--plane xy\|xz\|yz`, `--offset-mm d` | `render section` and `render surface`: the plane, and its offset along the normal |
| `--box-mm a0,b0,a1,b1` | `render surface`: the rectangle sampled, in the plane's own axis order |
| `--height potential\|energy` | `render surface` only: volts, or q·phi for the model's ion in electronvolts |
| `--view iso\|side\|top\|front` | `render still` only: the named view, along fixed axes: `side` looks along z, `front` along x, `top` straight down y, and `iso` from above and to one side. The window's buttons turn to the way the instrument runs, so its Side is `front`'s axis on one built along z |
| `--camera az,el` | `render surface`, in place of `--view`: the azimuth and elevation to look from, in degrees; -90 is straight down, and `iso` is -35,-32. The window's **Save view** writes it for a surface turned with the mouse |
| `--camera az,el,x,y,z,hw,hh` | `render still` only, in place of `--view`: the azimuth and elevation in degrees, the point at the middle of the picture and the half-width and half-height of the region shown, in millimeters. The window's **Save picture...** writes it for the view on the screen, turned and zoomed by hand; a picture of another shape shows the least more that holds the whole region. A first number below zero reads either way, `--camera -32,...` or `--camera=-32,...` |
| `--width-px N`, `--height-px N` | `render still` only: the picture's size, 16 to 8192 pixels; the unit is in the name, as `--width-mm` does it |
| `--see-through` | `render still` only: draw the conductors translucent, as the window's toggle does |
| `--ions-at-us <t>` | `render still` only: draw the ions themselves, as dots on their paths with a short trail behind each (for up to 400 ions), where they are at an instant of the flight in microseconds; the paths are drawn faint and only the flights that have stopped by then are marked. Refused outside the flight, and for a density, which has no ions with places |
| `--speed <n>` | `render film` only: how many times the ordinary speed, at which a flight takes 8 s, or 3 s for each phase of a sequence up to 40 s in all. Every phase gets the same time on the screen, and the rate written on the frames changes with it |
| `--fps <n>` | `render film`: frames a second, 1 to 50, and 20 unless given, or as many as fit where a slow film would be too long; `render animation`: any whole number. A film has at most 1,200 frames and 1.2 billion pixels in all of them, 1,000 a side at the most frames |
| `--through-metal` | `render still` only: draw the part of a flight that metal hides, as a pale line over the metal, as the window does from the start; with `--color-ions mz` or `fate`, a paler form of the flight's own color |
| `--color-ions energy\|mz\|fate` | `render still`, `render film` and, with `--ions` and not `energy`, `render surface`: what the flights and the ions on them are colored by. `energy` is the default; `mz` gives each mass-to-charge in the picture a color, which the output lists with the ion's name; `fate` is green arrived, dark red lost, amber still flying or given up on |
| `--cut xy\|xz\|yz` | `render still` only: take away the metal in front of a plane and color the plane by the potential on it, on the electrodes' scale |
| `--offset-mm <d>` | With `render still --cut`: where along the plane's normal it is; without it, through zero where the instrument is built round zero, else its middle |
| `--cut-tilt <a>,<b>` | With `--cut`: turn the plane by so many degrees about its first axis (x for `xy` and `xz`, y for `yz`) and then about its second, up to 85 either way, about the middle of what it cuts. `--cut xz --cut-tilt 0,45` is the plane between the rods of a quadrupole along z |
| `--cut-color potential\|field` | With `--cut`: color the plane by the potential (the default) or by the strength of the electric field, on a logarithmic scale of three decades topped at the 99th percentile of the plane's field, so the spike at a sharp edge does not wash out the rest |
| `--cut-keeps positive\|negative` | With `--cut`: which side of the plane keeps its metal - the side the plane's normal points to, or the other. Without it, the side away from the viewer, so the plane faces them; the window's **Other side** is the other |
| `--cut-lines positive\|negative` | With `--cut`: which face of the plane the equipotentials are drawn on - the face the normal points out of, or the other. Without it, the face toward the viewer. The window keeps the face it first opened toward however the camera turns afterwards, so its **Save picture...** names it |
| `--hide <electrode>` | `render still` only, repeatable: leave an electrode out of the picture, by name or by the stem a repeated one's copies share (`--hide ring`). An electrode's own name hides that electrode alone: in a model with `lens` and `lens-ground`, `--hide lens` leaves `lens-ground` drawn, as the window's **Hide** does. The field, the flights and the other electrodes' colors are unchanged |
| `--measure-mm x,y,z:x,y,z[:digits]` | `render still` and `render film`: draw a line between two places with its length, as the window's **Measure** does. The length has as many digits as the places are written with, or as many as given |
| `--select-ion <n>` | `render still` and `render film`: draw the path of one ion over the others. Its number is its place in the run, from 1, where the files of a run (`crossings.csv`) count from 0; `--ion <name>` says which kind, where there are several |
| `--select-at-us <t>` | `render still` with `--select-ion`: where on its path the ring round it is, in microseconds |
| `--no-scale` | `render still` only: leave out the ruler, which is drawn by default in the corner the instrument covers least (and left out anyway when the picture is too small to hold it) |
| `--progress [<seconds>]` | `run` and both render verbs: how often to say where the transport has got to, on stderr. Thirty seconds by default and when given bare, `0` for silence |
| `--of arrivals\|landing\|scan\|spread` | `render plot` only: which plot of the stored result; the first it has when not said |
| `--bins N` | `render plot` only: how many bins for arrival times, 2 to 2000, in place of the number worked out from their spread |
| `--csv <path>` | `render plot`, `render surface` and `probe`: the values as a table beside the picture |
| `--project <dir>` | Project root; otherwise inferred by walking up from the model |

Not built: a `self-update` verb. `Einzel.Update` exists and the installed window uses it
for its one check at launch ([Installing Einzel](install.md)); nothing on the command line
drives it, because the command line never touches the network. All six render verbs -
`section`, `still`, `film`, `surface`, `plot` and `animation` - exist. `render film` takes every flag of
`render still` but `--ions-at-us`.

**`render animation` takes a spec and never a bare model, and there is no `--rate`
flag.** RND-7 makes the time mapping non-optional, so the interface is arranged such
that there is no command line producing an animation without one. `--fps` is offered,
because a frame rate is a property of the playback device rather than of the physics.

### Several kinds of ion

A model gives one ion as `ion` and several as `species` (`docs/model-format.md`). `einzel ion` goes between them.

```bash
einzel ion add lens.json --mz 1200 --charge 2 --name dimer
einzel ion rename lens.json --ion 1 --name monomer
einzel outline lens.json --set species/1/massToCharge=1250
einzel ion remove lens.json --ion dimer
```

- **What the model says of its one ion goes with it.** Its mobility, how many there are and how fast they arrive are written under `transport` and
  `source` for one ion, and on each ion for several. They are moved, both ways, so an ion added and removed leaves the document as it was.
- **An ion added is the last one with another m/z**: its charge unless `--charge` says, its count and its source. Its mobility is worked out from
  the gas's cross section, and is a copy only where the gas has none, which the command says.
- **An ion is named by its name, or by its number from 1.** Where a name is itself a number, or two have the same one, `"#2"` is the second. `ion 1` is what the one there was is called.
- One that would leave a valid model invalid is refused with the reason, and the file is as it was.

### Recording ions on their way

A detector ends a flight, so it says what the ions were doing in one place. `einzel plane` adds a plane they are recorded at as they cross, and fly on
from (`record.planes`, `docs/model-format.md`). A run reports what crossed each and writes every crossing to `results/<model>.crossings.csv`, which
another model can start its ions from.

```bash
einzel plane add lens.json --at-mm 60,0,0 --facing 1,0,0 --name exit
einzel plane add lens.json
einzel outline lens.json --set record/planes/0/planePoint/x=75
einzel plane remove lens.json --plane exit
```

- **With neither `--at-mm` nor `--facing`** it is half way from the source to the detector and parallel to it, and past the planes already on that way. Where the
  two are one place it is 10 mm ahead of the source the way the ions set off.
- **`--facing` is which way counts as through it.** Ions crossing the other way are recorded too, and counted apart.
- **A plane is named by its name, or by its number from 1.** Where a name is itself a number, or two have the same one, `"#2"` is the second. Where it is and the way through it are settings, so `einzel scan` takes them.
- A model that follows a density, or whose ions push on each other, has no single ion to record. It is refused with that reason, and the file is as it was.

### Moving the source, the detector and the recording planes

```
einzel detector move lens.json --by-mm -10,0
  new setting detectorShiftX, added to the formulas that place the detector
  the detector -10 mm along x: detectorShiftX 0 to -10 mm
```

- **A formula is kept**, by the rule `einzel electrode move` has ("Moving and adding electrodes"): the one free setting that places it and nothing else is changed, or it is given a shift of its own.
  `einzel outline --set` gives one a new place outright, and refuses where a formula says it, unless the formula is one free setting that nothing else is worked out from. That is then what it sets, and the list says so.
- **`--ion` is for an ion with a source of its own**, and `--plane` on a detector for one of its further planes. Left out, they mean the source and the plane every model has. Each is a name, or a number from 1.
- Ions that start as another model recorded them are moved by where they are put. The recording is as it was.
- One moved where it cannot be, a source into an electrode for one, is refused with the reason, and the file is as it was.

**`turn --facing x,y,z` points one another way**: the ions from a source, a detector's face, or the way through a plane that counts as forward. Only the direction of the
three numbers matters, not their length. A detector turned to face away from the ions is swung round to the side they come to, as far from the source as it was. Turned away and back, it is where it was.

```
einzel detector turn lens.json --facing -1,0.2,0
```

**`detector size --radius-mm r` is how far from its middle a detector reaches**, and an ion that comes to its plane farther out has missed it. With `--no-edge` it collects wherever its
plane is reached, which is what one is that has never been given a size. A radius that is a formula stays one, by the rule a move has: the one setting that gives it is changed, or it gets one of its own.

```
einzel detector size quadrupole.json --radius-mm 6
```

### Adding a magnet

```
einzel magnet add sector.json
  added magnet 1, from 35, -15, -15 to 65, 15, 15 mm, 0, 0, 0.54 T
einzel magnet move sector.json --magnet 1 --by-mm 5,0
einzel magnet resize sector.json --magnet 1 --face high-x --grow-mm 10
einzel outline sector.json --set fields/1/fluxDensity/z=0.6
```

- **With nothing said** it is a cube half way from the source to the detector, a third of that distance on a side, with its field along z (along y where the ions fly along z).
  It is as strong as turns the model's ion by about 30 degrees; for an ion that starts at rest that cannot be worked out, and it is 0.1 T.
- **The field stops dead at the sides**, with no fringe (`field.magnet-hard-edge`). `docs/magnetic-fields.md` says what that leaves out.
- **Magnets go by their number**, `magnet 1` or `1`, since the format gives a field no name. One read from a file counts, and is moved by its offset.
- **How strong it is and where each side is are settings**, called by the number of the *field*, so `einzel scan` takes them. A side given by a formula is moved by the rule a detector is.
- **`resize` moves one side and leaves the one across from it**, larger for more than zero. One read from a file is as large as the file says, and is refused.
- A magnet with no sides fills all space, and there is nowhere to move it to. A density has no magnet: adding one to such a model is refused.

### Starting one model where another ended

Two parts of an instrument can be modeled apart and flown one after the other. The first records its ions at a plane (`einzel plane add`) and is
run; `einzel source from` has the second start from them (`source.recorded`, `docs/model-format.md`), each ion with its own place, speed and time.

```bash
einzel source list tof.json
einzel source from tof.json --file results/trap.crossings.csv --plane exit
einzel source reset tof.json
```

- **They are put where the model's ions started before**, by their mean position, and turned by the quarter or half turn that has them set off nearest the
  way those did, if one is needed. The place stays the formula it was, and place and turn are settings (`source/recorded/position/x`).
  `--in-place` leaves them where they were recorded, for two models that share their coordinates.
- **`--plane` may be left out where the file has one**, and `--way` where ions crossed it one way. An ion that crossed that way more than once starts from
  the first time it did; `source.recorded.crossing` in the file says another. An ion that went that way only after others had is left out, and `list` says
  how many are.
- **The ion has to be the one recorded.** One of another mass or charge is refused, as are several kinds of ion, a model that follows a density, and ions that
  push on each other, and the file is as it was.
- **`reset` keeps the mean place, heading and energy, and the three widths**, and gives up which ion had what, which is what a recording is for. If the
  recording is gone it leaves one ion of 1000 V along x, and says so.

### Working a parameter out from others

A model's parameter holds a number or a formula over its others (`docs/model-format.md`). `einzel outline --set` gives one another number, and
`einzel parameter` changes which of the two it holds.

```bash
einzel parameter tie lens.json --name gap --formula "boreRadius / 2"
einzel parameter add lens.json --name tubeOffset --unit mm --value 3 --about "How far the gap is over half the bore"
einzel parameter tie lens.json --name gap --formula "boreRadius / 2 + tubeOffset"
einzel parameter free lens.json --name gap
einzel parameter remove lens.json --name tubeOffset
```

- **A number in a formula has no unit**, so `boreRadius + 3` is refused: a length and a plain number do not add. The refusal says to add a parameter that
  holds the 3 mm.
- A parameter keeps its unit, its bounds and its description whichever it holds. Freed without `--value` it stays where it was, to twelve digits.
- **One in use is not removed**, and the refusal names what uses it. `used` in `einzel outline --json` says it of each.
- One that would leave a valid model invalid, such as two worked out from each other, is refused with the reason, and the file is as it was.

### A gas from a flow calculation

A model names the file its gas's flow or pressure is read from (`docs/pressure.md`), and validating it does not open the file. `einzel gas` does,
before it changes the model, so one that cannot be used is refused then and not by the next run.

```bash
einzel gas flow funnel.json --file cfd.vti --copy
einzel gas pressure funnel.json --file cfd.vti --array p --unit mbar
einzel gas flow funnel.json --remove
```

- **The file is VTK ImageData written in ASCII, in meters.** What was read is printed with its range and the place it covers.
- **`--array` is needed only where more than one could be meant.** A velocity has three numbers at each place and a pressure one, and with several of
  the right kind the refusal lists them.
- **`--unit` is always needed for a pressure**: `Pa`, `mbar` or `Torr`. A flow is in meters per second.
- **A flow from a file takes the place of one velocity everywhere** (`driftVelocity`). The model keeps both, a run uses the file, and the command says so.
- **A flow with a place where the calculation had no answer (NaN) is refused.** Export the field with those places set to zero.
- **`--copy` puts a file that is outside the project beside the model**, or writes neither, and does not replace another file of that name. Without it the model names the
  file where it is, which the command says. A file on another drive has to be copied.
- `--remove` leaves the file.

### Editing the phases

An instrument may be operated in steps, each with its own voltages: a `sequence` in the model (`docs/model-format.md`). `einzel phase` edits it.

```
einzel phase add trap.json --name fill --duration-us 5000 --hold gatePotential=0
einzel phase add trap.json --name trap --duration-us 300 --hold gatePotential=30
einzel phase add trap.json --name scan --duration-us 8000 --ramp exitPotential=0
einzel phase set trap.json --phase trap --duration-us 450
```

- **`--hold name=value`** is what a parameter is as the phase starts, and **`--ramp name=value`** what it has reached at its end, in the
  parameter's own unit. Both repeat, and `none` as the value takes one out.
- **A phase added starts as the one before it ends.** It copies what that one sets, with its ramps at their ends, and its `--mode`. The format gives
  a parameter a phase does not name its value outside the sequence, so an empty phase after a ramp would jump back to where the ramp began.
  `--after` and `--before` put it anywhere else than last.
- **A phase is named by its name, or by its number from 1.** Where a name is itself a number, or two have the same one, `"#2"` is the second.
- **`--mode`** is how its ions are followed: `trajectory`, `diffusion`, or `model` for the model's own way.
- **`einzel phase list` ends with what a phase can change**: the free parameters that say what an electrode holds and nothing about where metal,
  the ions or the gas are. A change that would leave a valid model invalid is refused, with the reason, and the file is as it was.

### Moving and adding electrodes

`einzel electrode` changes the metal a model declares. The window does the same when an electrode
or one of its handles is dragged, and journals these lines.

```
einzel electrode move lens.json --name center --by-mm 1.5,0
  new setting centerShiftX, added to the formulas that place center
  center 1.5 mm along x: centerShiftX 0 to 1.5 mm
```

**A move never replaces a formula with a number.** Nearly every electrode of a shipped device is
placed by an expression over the model's settings, and a move that wrote `37.5` over
`entranceLength + gap` would leave an electrode that no longer follows them. So:

- Where one free setting places the electrode along that axis, adds to its position all the way it is
  to go and for every copy, and is used by nothing else, that setting is changed. One that stops
  having an effect part of the way, as in `max(place, stop)`, is not that setting.
- Otherwise the electrode is given a shift, a setting added to each expression that places it. The
  next move finds that setting by the first rule, so there is never a second.
- A position written as a number is changed as a number, in its own unit.

**`resize` moves one face and leaves the others where they are.** `--grow-mm` is how much larger, less than
zero for smaller. In a cross-section turned into rings `high-y` is the outside of the ring and `low-y` its
bore, so growing at `low-y` narrows the bore. It is written by the same rule as a move:

- One free setting that gives the size and that nothing else uses is changed, by twice as much where it is a diameter.
- So are two, where the size is a middle and a length, as `add` writes it: the length by the whole and
  the middle by half.
- Otherwise the face is given a setting of its own (`centerGrowHighX`), which the next resize finds. A setting an earlier move or resize made is not
  one of a pair: it goes on saying what that edit did.

A hole cut in the electrode that comes out at the face goes with it, so a plate made thicker keeps its aperture open. A hole in the side of
something round has no end that goes with a `radius`; where the metal grows past one, the command says that it no longer comes out.

A disk, a sphere and a cylinder have one face round them, `radius`, and a cylinder and a prism have their two
ends. A polygon is shaped by its corners (`corner`, below). A ring in a volume has its two ends, its outside, `radius`, and its `bore`; a part of one has where it `begins` and `ends` round its axis as well, which go by `--grow-deg` and not by millimeters. It can be made neither nothing nor a whole ring that way. Any other swept shape, a printed board and a CAD part have no face that goes by itself: their size is in
their own settings. The sides of a turned electrode are called by its own axes, as they were before it was turned, and the side across from the one that moves stays where it is. One with a hole that does not turn with it is refused. One that would leave nothing of the electrode, or only what a hole has taken, is not written, and neither is
one that would make a bore less than nothing: 4 mm larger at `low-y` closes a bore of 4 mm in radius, and 6 mm is refused. A ring that
reaches the axis has no bore, so it has no `low-y`.

A setting a sequence phase sets is counted as used elsewhere. Holes cut out of an electrode go with
it. A repeated electrode is one declaration, so its copies go together, and one copy's name
(`ring-3`) names the set.

**`corner` shapes an electrode by the corners of its outline**, counted from 1 in the order the outline goes round. `--by-mm` is along the outline's two axes: x and y in a cross-section, along the axis and out from it
in one turned into rings, and in a volume the two axes other than the one the outline runs along. `--add` makes a corner half way from the one named to the next, and moves that. `--remove` takes one out, down to three.

A rectangle becomes a polygon and a box a prism as this is first done, with the formulas of its sides carried over, so what sized it still does. Seen from each of its three axes a box has a different outline, and `--along` says which is meant. A prism cannot be
turned, so a box to be turned as well is turned instead of shaped, and the command says so.

A corner is moved by the rule an electrode is, and a setting made for one is called by its number (`plateCorner2ShiftX`). Where a corner before it is added or taken out, its number changes and the setting's name with it, and the command says that a study which
varies it by name may now vary another. An outline that would cross itself, touch metal at another potential or go past the axis of a ring is refused. Corners drawn out past the end of a hole close it, which is said, and corners that leave all of the metal inside a hole are refused.
In a repeated electrode whose copies differ, a corner added is half way in every copy, written as a formula of both ends of the edge. A curve in an outline is listed, and its points are its own settings. A swept shape, a tilted or turned box, and a round electrode have no corners to move.

**`turn` is about the electrode's own middle**, counterclockwise as seen looking back along the axis. The angle is a setting of the electrode's own, so it can be typed over or scanned, and
the next turn about that axis changes it. A turned box or prism has no corners to shape until it is turned back, and the command says so when it is first turned. Anything in a volume can be turned but a sphere, about one axis and then another (`rotate`, schema 0.39; a part from a file by its `rotateAbout`, schema 0.37), and each copy of a repeated electrode turns about its own middle: a ring's is its center. A rod or a whole ring
is not turned about the axis it is round, and nothing in a cross-section is, and the refusal says what to do instead.

**`cut` makes a hole that goes right through**, along the axis `--through` names: `--radius-mm` for a round one, `--size-mm a,b` for a rectangular one, in the order of the two axes it does not go along.
Without `--through` it goes the way the electrode is thinnest, and without `--at-mm` it is where the line the ions set off along meets the metal, or in the middle where it does not.
Its place is kept as a distance from the electrode's middle, in settings of its own (`plateHoleX`, `plateHoleRadius`), and it is written longer than the electrode is thick by its own width at each end. So it goes where the electrode goes, and
stays open when that is made thicker. In a cross-section it goes along z. `fill` takes one out with its settings, and `list` says how many there are.
A hole that would touch no metal is refused: a bent electrode, or a part from a file, does not fill the box it is in. Left to itself, a hole goes where the metal is deepest there.
A ring round the axis has a bore and cannot be cut, and nor can a printed board.

**A hole turns with its electrode** (`holesTurn`, schema 0.38). One cut in an electrode that is turned already goes along the electrode's own axes, square to its sides: `--through` and `--size-mm` are then of the electrode as it stands before it is turned, and the command says so. `--at-mm` is too. Without it the hole is where the ions' line meets the metal as it is turned.
A hole that a document places in a turned electrode without `holesTurn` stays where its own numbers put it: a part takes further holes the same way, and is not turned with them, and any other shape is refused another until that one is filled. Where a document turns the holes by a formula of the electrode's own angle, the command does not turn them again: it names the setting that turns both.

**`repeat` makes an electrode the first of a row**: `--count` in all, each `--by-mm` from the one before, named `ring-0`, `ring-1` and so on. It stays one declaration, as in the shipped ion funnel, so the row is moved, resized and cut together, and its count
and spacing are settings (`ringCount`, `ringPitchX`). `--step-volts` makes the potential of each that much higher than of the one before, and `--alternate` puts the RF of every other one in the opposite phase, as a
stacked-ring guide has it. A row that would overlap is refused, saying how long the electrode is.

**`set` changes what one electrode holds and no other's.** `--volts` is its constant potential and `--rf-volts` its amplitude from the
field's generator, less than zero for the opposite phase; a field with several generators needs `--drive <name>`. A setting that only this
electrode's potential uses is changed. Otherwise the electrode is given an offset (`rodYPlusAmplitudeOffset`) added to its
formula, so one rod can be trimmed and still follow what sets the pair, and a note names the settings that change them all together. One
that is not connected to a generator is connected. A field with no generator is given one by `--rf-mhz`, a sinusoid whose frequency is a new setting
(`rfFrequency`), which the next electrode shares. **A field can have a second generator beside its RF**, which is what resonance excitation, isolation and ejection in
a trap are done with: `--drive excite --rf-mhz 0.1 --rf-volts 2` makes one called `excite`, with a frequency of its own (`exciteFrequency`), and every electrode then has an amplitude from each. A first
generator that had no name is called `rf` from then on. A repeated electrode whose copies hold different potentials, and a
printed board, have no one value and are refused with the settings to change.

**What is added is made of settings**: its middle, its size and its potential each become a
parameter named after it (`guardCenterX`, `guardPotential`), so they are in `einzel outline`, can be
set and can be scanned. `add` takes a `rectangle` or a `disk` in a cross-section (a ring, where the
section is turned about its axis: `--inner-mm` and `--outer-mm` are then the radius of its bore and of its outside, each a parameter
such as `guardInnerRadius`, and `--at-mm` and `--size-mm` are one number each, along the axis) and a `box`, `sphere`, `cylinder` or `ring` in a volume. It gives a
constant potential, a number of volts or a formula such as `"= 9 * ringStepVolts"`; `set --rf-volts` then drives it. `copy` gives the new
one its own copy of each setting only the original used, and shares the rest. `remove` takes out
the settings nothing uses any more, and leaves every other electrode called what it was: one with no
name of its own goes by its place in the list, and is given that name when an earlier one is removed.

**`--shape ring` in a volume adds a ring, or a curved plate**, which is a part of one: `--from-deg` and `--to-deg` say where it begins and ends, and without them it goes all the way round.
`--at-mm` is the middle of the ring that it is, which for a curved plate is the point it is curved about and not a point in its metal. Angles are counted from the first of the two axes across it toward
the second: about z from x toward y, about y from x toward z, about x from y toward z. Two plates of a sector that bends a beam through 90 degrees are

```
einzel electrode add box.json --shape ring --axis z --at-mm 40,-30,0 --inner-mm 24 --outer-mm 26 --length-mm 20 --from-deg 0 --to-deg 90 --volts -8 --name inner
einzel electrode add box.json --shape ring --axis z --at-mm 40,-30,0 --inner-mm 34 --outer-mm 36 --length-mm 20 --from-deg 0 --to-deg 90 --volts 8 --name outer
```

**`--shape mesh` adds a part from a file**, STL or STEP. It starts where its file puts it, and `--at-mm` moves it from there. An STL file does not say its unit, so `--file-unit` has to; a STEP file says its own.
The part gets four settings, `<name>OffsetX`, `Y` and `Z` and `<name>Potential`. A model names its files relative to itself, so one from outside the project needs `--copy`, which puts it beside the
model with the edit or not at all.

```
einzel electrode add box.json --shape mesh --file bracket.stl --file-unit in --volts -30 --at-mm 50,-10,0
```

**A change that would leave a valid model invalid is not written**, and exits 1 with the reason -
most often two conductors in one place at two potentials. So is one that would put an electrode
wholly outside the box its field is solved in, where it would validate and not be in the field. A
model that is invalid already can still be edited, or it could not be mended this way. `--dry-run`
says what would change.

Refused by name: moving a printed board (it is an edge of its field's box), anything in a cross-section along z, and anything in a cross-section that is turned as a
whole.

### The preview tier

`preview` runs the same solver told to stop trying so hard: the integrator
tolerance is floored well above the model's, and there is no convergence study
behind the number. On the shipped reflectron that is 9 ms against a full run, and
the answer is within a hundredth of a microsecond - close enough to see that a
change helped, nowhere near quotable.

Two things make that safe rather than merely fast. The **taint rides on the
number** (GRD-5), so it travels wherever the number goes and cannot be dropped by
a caller who did not think to look for it. And a preview **writes nothing**: a
tainted result sitting in `results/` would be picked up by `verify` and reported
as current, which is exactly the quietly-wrong artifact the manifest discipline
exists to prevent.

It never runs *tighter* than the model asked for. A model wanting something looser
than the preview floor gets what it wanted, and a preview that quietly ran more
accurately than the real thing would be a strange kind of lie.

### Tests

A test is a file in `tests/` naming a model and what it should produce. `init`
ships one, so a fresh project has something to run from the first minute:

```json
{
  "name": "reflectron-analytic-flight-time",
  "description": "An ideal single-stage reflectron at the first-order energy focus has a closed-form flight time...",
  "model": "../models/reflectron.json",
  "expect": [
    { "figureOfMerit": "flightTime", "value": 10.180505718, "unit": "us", "tolerance": 1e-6 }
  ]
}
```

```
ok   reflectron-analytic-flight-time
       flightTime 10.180506 us, expected 10.180506, off by 1.14E-010 of 1.00E-006 allowed
```

The expected value is a **closed form**, not a number this engine produced once
and then enshrined. A test whose expectation came from the code it tests
establishes that the code has not changed, which is a different and much weaker
claim than that it is right.

Tolerances are relative, because that is how the accuracy budget is written: ACC-1
is one part in a million of a flight time, not a number of nanoseconds. A tolerance
stated absolutely stops meaning the same thing the moment the geometry is scaled.

Two failures are deliberately not treated as failed assertions. A test with no
expectations is refused rather than passed - a green tick standing for no evidence
is worse than a red one. And an expectation in the wrong dimension is a refusal:
a flight time expected in millimeters is not a wrong answer, it is a wrong
question, and reporting it as a failed assertion would send someone looking at the
physics.

#### Writing one from a figure

```
einzel expect models/lens.json --figure axisCrossing --value 129 --tolerance 0.02 --about "f = 81 mm, from the drawing"
einzel expect models/lens.json --figure axisCrossing
einzel expect models/lens.json --figure axisCrossing --remove
```

`einzel expect` writes `tests/<model>-<figure>.json`, one file a figure, and says at once whether the model gives it. In the window it is **Make it a test** beside
the figure in Results.

- **`--value` is what it should be**, in the figure's unit or in `--unit`. One the model does not give is written all the same, since a test may come before the design that meets it.
- **Left out, it is what the model gives now.** Such a test says when the answer changes and not that it is right, and its description says that of itself. `--about` says where a value comes from.
- **`--tolerance` is a fraction of the value**, 0.01 where nobody says. For a figure that should be nothing, such as an energy drift, give `--value 0`: a fraction of
  nothing is nothing, so the tolerance is then the difference itself, in the figure's unit. A hundredth of a number that is only rounding fails on the next change of anything.
- **Given again it changes the test there is**, and what is not said stays, down to a name or an ion count edited by hand. A file of that name that is something else
  is never written over or removed.

### Every verb is in the help, and that is checked

`einzel outline` worked, was documented here, and had no line in `einzel --help`. So did
`render animation`. For a surface whose argument is that an agent drives it, a capability
that cannot be discovered from the tool is close to one that does not exist.

`HelpCoversEveryVerbTests` reads the dispatch switch out of `Program.cs` and asserts both
directions: every verb that dispatches is listed, and every line lists a verb that
dispatches. Against the switch rather than a list kept in the test, because such a list
drifts for exactly the reason the help did. A spelling kept from before the names were
American (the old one of `optimize`) keeps working and is deliberately not advertised; sub-verbs are listed under their parent
(`agents tasks`), which is one line per thing a person types.

### `einzel project`, and what `verify` cannot see

`verify` reports on stored results, and it walks the manifests to find them. So a model
that has **never been run** is absent from its output entirely - not reported as fine, not
reported as broken, simply not there. That is the state most models in a working project
are in.

`einzel project` reports the whole folder: models, studies, figures, tests and extensions,
with each model in one of four states.

```
STALE   models/refl.json
        the model has been edited since this result was computed, so it answers a
        question about a geometry that no longer exists
not run models/reflectron.json
ok      models/funnel.json  [diffusion]

3 models, 1 never run, 1 with a result that no longer stands
```

The four are kept apart because each calls for something different: **invalid** is a thing
to fix, **stale** is a thing to re-run, **not run** is where every model starts, and
**ok** needs nothing. An invalid or stale model exits 1; a model nobody has run does not,
because a fresh project has nothing wrong with it.

Validation is run rather than read from a stored result, since a model can be edited into
an invalid state after its last successful run.

**A defect this found, and it was in `verify`.** A manifest recorded the model's content
hash and not its path, so verify identified the model by searching for a file that still
hashed to the recorded value. Two models may legitimately hold the same content - `einzel
init` scaffolds a reflectron and the corpus has one - and then editing the model that was
actually run made its drift **disappear**: the result silently re-attached to the untouched
twin, reported itself current, and the edited model read as never run. A stale result
reporting as fresh is the one direction verify exists to prevent. The manifest now records
`modelPath`, verify prefers it, and the hash search remains the fallback for older
manifests and for a model that has moved - reported as *the recorded path is gone and the
same content is at X*, rather than as a rename, because content alone cannot tell a rename
from a twin that was there all along. That is the same distinction the defect turned on,
and asserting the stronger reading in the message would repeat it in words.

### What `verify` checks, and what it does not

A manifest fully determines its run (PRJ-3), so a stored result carries enough to
say whether the world has moved out from under it. Three ways it stops being the
answer, and they fail differently:

- **The model moved on.** Someone edited the geometry after the run, and the
  number in `results/` answers a question about a geometry that no longer exists.
  The content hash catches it exactly.
- **An external input moved on.** `inputHashes` records project-relative paths and
  SHA-256 hashes of imported gas velocity/pressure files and, for a study, the study
  file itself. These are raw-byte hashes. They are captured before computation and
  checked again before the manifest is written; inputs must remain unchanged during
  a run. A changed, missing or unreadable file invalidates the result. Moving a model
  cannot silently retarget its relative imports either. Older manifests without these
  hashes cannot certify an imported-data run or a study: rerun to establish provenance.
  This covers those declared files, not a general dependency graph.
- **The solver moved on.** The model is untouched but numerical behavior changed.
  FLD-3 keeps the solver-behavior version separate from the engine version for
  exactly this: "after an engine update a cache computed by the previous solver is
  silently wrong and nothing else would catch it", while a release that altered
  nothing physical must not invalidate every result in every project.

A different engine build with the same solver behavior is a **note**, not drift -
the numbers still stand. So is a result produced on another machine, since section
8 requires reproducibility run to run on one machine and explicitly does not
require bit-reproducibility across them. Keeping those apart from real drift
matters: filing them together would train a reader to ignore both.

Nothing is recomputed. A check that cost as much as the run it checks would not
get run.

### `einzel report`, and the two defects writing it found

`verify` says whether a stored result is still the answer; `project` says what state each
model is in. Neither says **what came out**. Every input for that existed - `results/*.result.json`
carries the numbers with their GRD-1 envelopes and the manifests carry the provenance PRJ-3
says determines a run - and nothing rendered them, so following a stretch of work meant
reading terminal scrollback or a git log. `einzel report` writes one self-contained HTML
page: per run, the model and its hash, the engine and solver-behavior versions, the
numbers with their units and intervals, the warnings by severity, and what the run wrote.

```
einzel report [dir] [--out <file>] [--json] [--dry-run]
```

**A view, not a recorder, and that is the load-bearing decision.** PRJ-4 puts the durable
record of a design in the model document and its history, with `results/` regenerable and
discardable. So the report holds no state: it reads the documents that are already there
and *cannot* disagree with what ran. A recorder would be a second account of the same
events, and the two would part company - the failure the generated half of `AGENTS.md`
exists to prevent, one level up. Two tests hold it: nothing is added to `results/`, and two
reports over the same runs are the same page but for the instant each was rendered at. A
recorder passes the first and fails the second.

Drift is not recomputed either. `verify` already separates an edited model from a changed
engine build, and a second implementation of that distinction would eventually disagree
with the first. The page goes at the project root rather than into `results/`, because
`results/` is what this reads - a report written there would become an input to the next
one.

**The page is written and not opened.** Launching a browser would make this the one verb
with a side effect outside the project, and a report generated over ssh is exactly the case
that wants the file rather than the window.

#### Reading a result document is what found the defects

Nothing here had ever read one back. `verify` walks manifests; `test` re-flies the model.
So the first reader found two things at once, both of which had been true for every run
this project has ever stored.

**The generated `AGENTS.md` had been promising the thing that was not true.** Its loop section
says, in words, `einzel run models/<name>.json    # writes results/<name>.result.json` - which
held for three of the four run paths. The one document in a project written *by* the platform to
tell an agent what the platform does was stating a guarantee one path did not keep, which is the
exact failure the generated layer exists to prevent, met from the inside.

**The sequenced run path wrote a manifest and no result.** Three of the four run paths
stored one and this one did not - and a sequenced run is what every TIMS study here is, so
the runs whose answers were missing were the ones most worth reading. Found on a real
project holding four manifests and no results. PRJ-3's claim that a manifest determines its
run stands either way; what was missing is the stored answer the determination is *for*, so
nothing could be regenerated and compared. This is the recurring "a capability wired into
N-1 of N paths" shape, and the fix is guarded by a test that runs one model down each of
the four paths and a crude count of the writes in `RunCommand` - the only thing that fails
when a *fifth* path is added rather than an existing one changed.

**A result document did not read back into the record that wrote it.** The emittance fields
are `required double?` - this surface's way of saying the construction site must decide and
the answer may be nothing - and `WhenWritingNull` omits a null while C#'s `required` demands
it on the way in. So a document was unreadable exactly when one of those values was
*absent*, which is when no ion arrived with a measurable spread: a trap, or a total loss.
Every ensemble run of that kind had stored a result this build could not load, which makes
"regenerate and compare" impossible, and nothing said so because *writing* succeeded.

**The first fix was the other one and a test caught what it cost.** Writing every required
property including its nulls also round-trips - and this surface states, in its own words,
that "an undefined measurement is absent, not zero", with a test asserting that a consumer
tells "no orientation" from "zero" by the key not being there. That fix changed the published
document for every ensemble run and would have broken any consumer using key presence the way
the surface told it to.

The precise statement is about which requirement is which. Absence of `required int Launched`
really is a malformed document; absence of `required double? EmittanceMmMrad` is this
surface's own encoding of no value, so demanding it on the way in was demanding that the
encoding not be used. So it is fixed on the **reading** side - a required property whose
declaration admits null is not required on the wire - and **the document does not change at
all**. Type level rather than per property, because the next `required` nullable would be
declared without an attribute and nobody would notice until something read it back.

**And the test for it had to straddle the switch.** A packet that *arrives* writes every
field and round-trips fine, so the four-path test above cannot see this at all; the case
that discriminates is a run whose ensemble measured nothing. That is the shape this
repository keeps recording: a test whose parameter sits on one side of the value the
behavior switches at is a test of a different regime.

#### `results/` holds two kinds of answer, and the first version knew one

A run writes `X.result.json` beside `X.manifest.json`. A **study** writes `X.json` beside
it - a sweep, a scan, an optimization or a boundary search, each with its own record shape
rather than a `RunOutcome`. Looking only for the first reported every study in a project as
a run that had stored nothing, warning and all: **the same "wired into N-1 of N paths"
mistake this command was written to expose, made in the command itself**, and loudest on the
projects with the most work in them.

The rule that generalizes is the one the stem already follows: **the answer sits beside the
manifest under the manifest's own stem**, as `.result.json` for a run and as `.json` for a
study. No list of study kinds is needed and a fifth kind would be found the same way.

**A study is drawn**: its graph, what it found in a sentence or two, and its caveats. The graph and the
sentences are the ones `einzel render plot` and the window's Scan tab give, read by the same
function, so the page cannot say something else of the same study. The graph is an SVG inside the
page, which stays one file. In `--json` a study's entry has `study`, with its `kind`, `document` and
what it `says`; the points are in the document. Until 2026-12-27 the page said the answer was there
and did not draw it.

An entry is in one of five states, because each calls for something different: it stands, it has
been superseded, nothing was stored, it was interrupted, or it cannot be read. The last is a defect
in this surface and not in the project, and a study that reads and has nothing to draw, since no point of it gave a value, is not
one of those: it says so, with whatever the study warned of. A file is named by its place in the project, not by where the project is on this machine.

#### What the page does with a number it was given

Nothing is computed and nothing is inferred. Every entry is a field of the stored result,
and a figure the run did not produce is **absent rather than zero** - so a diffusive run
has no flight time here, which is a statement rather than a gap. Whether there is one at
all is read from `HasFlightTime`, a required member set at each construction site with its
reason, rather than from the transport mode: that proxy stopped being equivalent the moment
a third mode existed, and it has had to be widened three times.

Three presentation decisions that are about not lying rather than about taste:

- **A zero-width interval prints as no interval**, not as `+- 0`. A residual of zero is not
  "no uncertainty", it is one smaller than a comparison of two doubles can see - the
  distinction that made an agent refuse to publish `10.180506 +- 0 us` and go and measure
  its own tolerance ladder instead.
- **A transmission of `100.00 %` has to mean all of them.** Two decimals is right for
  reading and turns 99.9976 % into `100.00 %`, which says every ion arrived when 0.24 of ten
  thousand did not - and for a diffusive run the density's tail is exactly where the loss
  is. The format widens only where rounding would land on nothing or on everything without
  being there. (`einzel run` prints one decimal and has the same rounding; matching it would
  be matching the wrong thing.)
- **A fraction and its interval are scaled together, or neither.** They are stored in the
  same units, so scaling the value alone prints `0.00 %, 0 to 1` - two numbers about one
  quantity in two different units, side by side, which is the ambiguity section 9 refuses a
  model document for. The first version of this page did that and reported a transmission a
  hundred times smaller than the run measured.

### A sequenced run is a timeline, not a list of scalars

**The width per phase is what the page exists to show for a mobility analyzer, and the
first version of it showed five numbers.** A sequenced run reported phases, mode
conversions, ions arrived, mean arrival and arrival spread - all properties of the whole
run - and the per-phase packet width, which had been added to the result document the day
before precisely because a TIMS study's open question is "how wide is the packet when the
ramp starts", was not among them. Computed by the solver, carried through the document, and
absent from the surface a person reads: the same shape the report command was written to
expose, in code a day old.

It is a table rather than more rows in the numbers list because a flat name and value has
nowhere to put the instant a number belongs to, and how a quantity *moved through the
phases* is the whole answer a sequenced run gives. That also makes it a measuring
instrument with no new capability at all: **split a hold into phases of the same settings
and the table is a relaxation curve**, one row per boundary, because every boundary reports
a width. The 231 microsecond relaxation time in `docs/literature-targets.md` section 6 was
measured exactly that way.

| | |
| --- | --- |
| `phase`, `mode` | as the model author named it, and which description it ran in |
| `ends at` | on the instrument's own clock |
| `population`, `trajectories` | real ions, and how many trajectories carried them - **absent** for a diffusive phase, because a density is not a count of anything and a zero there reads as an instrument that lost everything |
| `center`, `axial width`, `radial width` | one standard deviation along each axis, absent where there was nothing left to measure |
| `converted` | marked on the phase the packet crossed descriptions at (SEQ-1), because the widths either side of that mark are two measurements of one packet by two machineries |

One rendering, shared with a checkpoint's: a run that never finished carries its completed
phases in the same record, so this table cannot describe a killed run's phase differently
from a finished one's.

### A run that did not finish says how far it got

**Its own state is the sixth thing this page distinguishes**, and it earns that because it
calls for something different from every other: not "nothing to do", not "re-run it", not
"run it again to store an answer" - but give it longer, or a coarser mesh, or a machine
nobody is going to reboot. A run interrupted after six hours and a run that was never
started both leave `results/` without a result, and reporting them alike throws away the
phases the first one finished.

What it reads is the checkpoint described under **Files a run writes** below. The sentence
names where it was, how many steps in, and how long it had been going; the phases that
completed are drawn in the timeline table above, through the same rendering a finished
run's go through.

**And the count learned about it at the same time**, which it had not the first time round.
`StoredNothing`'s own comment records a count and a warning disagreeing in one document
because a third state arrived and only one of the two was told - and a fourth then arrived
and the same thing happened, so a run still in flight was reported as one that "stored a
manifest and no result document ... Re-running the model stores one". That is advice for a
different problem, and following it would restart a run that is working. Found in real
output rather than by a test, which is the third time on this command.

**Warnings get four levels because the enum has four.** The first version keyed the hatched
band - the device `Einzel.Render` puts across a tainted figure - on `IsSuppressible`, which
is false for everything above advisory. So the band that exists to mark the one class GRD-3
says must never be skimmed appeared on a housekeeping note about a convergence floor, and on
almost every warning there is. A mark on everything marks nothing, which is GRD-3's own
argument met from the other direction. The hatch is now for `ValidityViolation` alone.

The masthead's headline count moved for the same reason: "runs carrying an unsuppressible
warning" is nearly every run there is - eleven of the thirty-nine corpus examples there were
when this was counted carry one while behaving exactly as designed - so what is counted is runs computed *outside
validity*.

## Studies

A study is a file, and one document shape covers both a tolerance sweep and an
optimization - they differ only in what they do with the parameters, so a study
that established which parameter binds first becomes the search that tunes it by
changing one word. `einzel schema --study` prints the shape.

```json
{
  "name": "reflectron-tolerance",
  "model": "../models/reflectron.json",
  "figureOfMerit": "flightTime",
  "draws": 200,
  "seed": 7,
  "channels": [
    { "parameter": "turningDepth", "halfWidth": 0.2, "unit": "mm" },
    { "parameter": "capPotential", "halfWidth": 5.0, "unit": "V" },
    { "parameter": "acceleration", "halfWidth": 2.0, "unit": "V" }
  ]
}
```

```
flightTime  nominal 10.180506 us, 200 of 200 draws arrived
            10.1795 +/- 0.0239 us (95 % CI)

which parameter binds first:
  turningDepth             swing 0.02036 us
  capPotential             swing 0.006371 us
  acceleration             swing 3.183E-07 us
```

The ranking is the deliverable. Section 13: "what is wanted is not only whether
100 to 300 microns suffices but which parameter binds first."

And it is worth reading that third row, because it is the design working. Two
volts on the **acceleration** supply move the flight time by three parts in ten
million, while two volts on the **cap** move it twenty thousand times further -
which is exactly what a first-order energy focus is *for*. The geometry is
arranged so that an ion launched slightly hot goes deeper into the mirror and
takes longer there, canceling the time it saved in the drift. A supply tolerance
that would matter anywhere else does not matter here.

Nobody told the study that. It is a property of the model, and the ranking found
it - which is the difference between a tolerance study and a spreadsheet.

An optimization names variables instead of channels:

```json
{
  "model": "../models/reflectron.json",
  "figureOfMerit": "resolvingPower",
  "variables": [
    { "parameter": "capPotential", "minimum": 3.6, "maximum": 4.4, "unit": "kV" }
  ],
  "algorithm": "nelderMead",
  "maximumEvaluations": 40
}
```

Omit the bounds and the model's own declared bounds are used, which is what schema
0.2 declaring them is for. Omit `sense` and the figure of merit decides: a
resolving power is better larger, and making the author restate that is an
invitation to state it wrongly.

### Figures of merit

A study names one out of a registry rather than carrying a function. Section 12's
Python objectives will register into the same place when extensions land.

| Name | Unit | Measures |
| --- | --- | --- |
| `flightTime` | µs | Arrival time, from a convergence study over three integrator tolerances |
| `energyDrift` | 1 | Largest relative energy departure over the flight. A diagnostic against ACC-4, not a design target |
| `resolvingPower` | 1 | Arrival-time resolving power across the energy spread, model-free at half maximum |
| `transmission` | 1 | Fraction of launched ions reaching the detector |
| `arrivalSpread` | ns | Full width at half maximum of the arrival-time peak |
| `turnAroundTime` | ns | The part of that width imposed before the ion left, by the source temperature |
| `emittance` | µm | Phase-space area of the arriving packet, wider transverse plane |
| `normalizedEmittance` | µm | The same area against transverse momentum, so acceleration does not change it |
| `spotSize` | mm | How small a spot the arriving ions make on the detector: their root-mean-square distance from their own middle |
| `landingX` | mm | Where on the detector the ions land, along x: the middle of a cloud's ions, or the place of the one ion. What a deflector, a sector or a velocity filter is set by: search for where it crosses the place wanted. None along the way the detector faces, and none of ions an electrode collects |
| `landingY` | mm | The same along y |
| `landingZ` | mm | The same along z |
| `confined` | 1 | Fraction still inside when the run ends: struck nothing, reached no detector, did not fly out another way. What a trap is measured by |
| `transitTime` | µs | Mean time for a diffusive run's density to reach the collecting boundary. What a density has instead of a flight time |
| `mobilityResolvingPower` | 1 | K/dK of a trapped ion mobility analyzer's elution scan, read as V/dV: the ramped parameter at the arrival peak over how far it moves during the peak's Gaussian-equivalent FWHM. Needs a diffusive model whose sequence ramps exactly one parameter |
| `axisCrossing` | mm | Where the nominal ion first crosses the x axis, as a position along x - for a lens fed a parallel ray, its focal point. Landed on exactly; none where the ion starts on the axis, never crosses it, or meets the plane off it (a skew ray). Refused for a run that steps a density |
| `secularFrequencyX` | kHz | Strongest line below the drive in the ion's motion along x — the slow oscillation in the effective RF well |
| `secularFrequencyY` | kHz | The same along y |
| `secularFrequencyZ` | kHz | The same along z |
| `oscillationFrequencyX` | kHz | Strongest periodic line in the ion's motion along x over the whole record. Needs no drive: for an electrostatic orbital trap it is the axial oscillation the instrument measures mass by |
| `oscillationFrequencyY` | kHz | The same along y |
| `oscillationFrequencyZ` | kHz | The same along z |
| `radialSpread` | mm | Standard deviation of a diffusive run's density across the direction of travel, about the packet's own centroid. What confinement in a gas is measured by |
| `meanKineticEnergy` | eV | Mean kinetic energy of the ions still in flight at the end. Against a gas, what equipartition fixes at (3/2)kT |
| `focusingC1` | 1 | Magnitude of the first-order time-energy coefficient of a mirror system. Zero is a first-order energy focus |
| `focusingC2` | 1 | The same for the second-order coefficient |
| `focusingC3` | 1 | The same for the third-order coefficient |
| `energyPlateau` | 1 | Peak-to-peak excursion of the flight time across the declared energy spread, as a fraction of the nominal flight time, read from the raw energy scan with no fit |

`einzel schema --study` lists the same names from the registry itself, and a test holds this
table to it (`DocumentationCountTests`).

**`mobilityResolvingPower` is read against the ramp, not off a peak alone.** The peak
is the ion-weighted mean arrival and the width is `2 sqrt(2 ln 2) sigma_t`, because the
arrivals are binned at the density solver's own step and a literal half-maximum of that
histogram would be a property of the step. It equals K/dK only where the ramped
parameter scales a field linear in position, so the release parameter goes as 1/K;
`mobility.resolving-power-definition` states that assumption with the numbers on every
result. A peak that arrives before the ramp begins or after it ends has no defined
release value and the figure is null with `mobility.peak-outside-ramp` — on a short ramp
the transit from the release point to the detector can put it there. A model with no
sequence, a sequence in which nothing ramps, or one ramping more than one parameter is
refused rather than measured. **`transitTime` and this figure run a sequenced model
through the sequencer**, exactly as `einzel run` does; `radialSpread` refuses a sequenced
model, because the sequenced run does not hand its final density out and stepping a
snapshot of the field instead would measure a run the document does not describe.

**The secular frequencies need a driven field** and return nothing for a static one,
with `secular.no-drive` saying why: a secular frequency is the slow oscillation an
ion makes in the *effective* well of an RF field, and a static field has no such
well. The band searched is 2–90 percent of the drive, taken from the field's own
shortest period. It stops below the drive deliberately — micromotion at the drive
frequency is the largest line in most spectra and is not the secular motion, so
including it would report the drive back to the caller as a discovery.

**`confined` is the one that is not an arrival**, and it exists because every other
figure here counts ions that got somewhere. A trapped ion by definition never gets
anywhere, so a transmission reads zero for a trap that works and zero again for one
that lost everything. A model measured this way puts its detector *outside* the
trap, which keeps the three outcomes distinct: **struck an electrode, escaped past
the detector, still held**.

A **micrometer is a millimeter-milliradian**. A radian is dimensionless, so an
emittance has the dimension of length, and 1 mm·mrad is exactly 1e-6 m. The unit
is written `um` so it parses as the length it is, and the number reads as the
conventional figure without conversion.

The ensemble ones sweep launch energy across `energySpread` (±3% by default, the
acceptance the memo asks a mirror to hold) at `ions` evenly spaced points. Evenly
spaced rather than random, deliberately: a tolerance study is already a Monte
Carlo over geometry, and sampling the energy randomly inside it would put noise on
every draw's figure and call it physics.

Everything here is Class T - deterministic trajectories through a static field, no
collisions, no space charge. An ensemble is a spread of launch energies, not a
thermal distribution.

### Units, on both sides

A half-width without a unit is refused. `0.1` could be a tenth of a millimeter or
a tenth of a meter, and an agent writing from prose is the likeliest to leave it
out.

Output is converted into the figure's own unit before it leaves - a nominal of
1.018e-5 printed beside the label "µs" is a bare number wearing a unit, which is
the thing GRD-1 exists to prevent rather than a formatting nicety.

### What the interval on a flight time is made of

Two error sources, printed separately. The **integrator**: the flight is repeated at three
tolerances through one field, and the residual between the two finest is its share. The
**mesh**: where any field element is solved, the model is solved again at twice the cell
size, the same ion is flown through it at the finest tolerance, and how far the flight
time moved is the mesh's share. The half-width is their sum - both are deterministic
distances from a limit, and nothing says they point opposite ways.

```
flight time   8.394351 +/- 3.02E-05 us
              convergence in integrator tolerance, observed order 0.897 of 1
              interval = integrator 1.49E-08 + mesh 3.02E-05 us; the mesh dominates
              mesh: a two-level estimate, the same ion through a solve at twice the cell size - not a bound
```

In `--json` the evidence carries `residual` (the integrator's, in SI), `meshResidual`,
`dominant`, and `meshMeasure`, which says in words that the mesh's share is a two-level
estimate and not a bound. An interval that carries a mesh estimate is quoted at a
confidence level of 0.68, the level this surface uses for a standard error, where the
integrator's interval alone is quoted at 1: an estimate of an error's size is a standard
uncertainty, not a bound. That level is a convention, not a measured coverage. **The interval used to be the integrator's share alone**, which on the shipped
einzel lens was +/- 1.5e-8 us beside a flight time that doubling the mesh moves by 2.4e-5 us,
and on the tutorial's focus model at 600 V +/- 1.05e-8 us beside a movement of 1.07e-3 us.

**The mesh's share is an estimate, not a bound.** At a nominal second order the two-level
difference is three times the Richardson estimate of the declared mesh's error - Roache's
grid convergence index for two grids - but a lens's refinement ladder is not monotone,
because where a mesh sits against the geometry matters as much as its size. Measured
against the next real refinement: on the shipped lens it covers the movement at 12 and 24
cells per bore radius and is 1.7 times short at 48; on the tutorial's focus model at 600 V
it covers at 24, is 4 percent short at 48 and ten times short at 12. On a volume, 4 mm
plates at a 1 mm cell with the flight 3 mm clear of them, it is 4.9e-5 us against a real
refinement's 1.2e-5 us - a ratio of 4.2, where second order predicts 4. It overstates
wherever the coarser level's interpolation reaches metal the declared level's does not:
with the same flight 1 mm from the plates it is 4,600 times the real refinement.

Where the difference would not measure the mesh the run carries `mesh.not-in-interval`
instead, non-suppressible, naming the cell size: a flight in gas, a flight that did not
reach the detector on either mesh, a companion flight over the ACC-4 energy-drift budget
(which reaching the detector does not rule out), an axis that cannot coarsen, and an electrode the
coarser mesh cannot hold - one whose smallest half-extent is less than the coarser mesh's
largest node spacing, the volume solver's own rule for how far its multigrid may coarsen.
The shipped parallel-plate example is the case that forced it: 1 mm plates on a 1 mm
cell, whose 2 mm companion moved the flight 0.035 us where refining to 0.5 mm moves it
1.1e-7 us. Of the shipped templates and examples a run would otherwise estimate, 12 now
decline on that rule: the funnels' rings, the Kingdon wire, the Paul trap's entrance stop,
the linear traps' detector plates and end lenses, and the Astral foil.
Where the estimate is made, any mesh finding the companion solve's own grid reports - a
shared or grounded face on its node planes, say - is carried on the flight time with its
message labeled as the companion's, since it qualifies the difference.
`einzel preview` skips the second solve and always carries it. An analytic model has no
mesh and is unchanged to the bit. **Only the single-ion flight time carries the mesh.**
The cloud's figures below it (`confined` included), every figure the results view measures, and every study,
scan, optimization and boundary search fly the declared mesh alone and carry
`mesh.not-in-interval` to say their intervals leave it out - a study counts it per
evaluation. `einzel mesh` answers it for all of them at once, by working each out again at half the cell size.
`einzel test` and a sequenced or diffusive run still fly one mesh and say
nothing about it.

### What a cloud adds to a run

A model that declares a source cloud gets the statistical half of a result
alongside the single-ion flight time:

```
flight time   10.180506 +/- 0 us
              convergence in integrator tolerance, residual at round-off

cloud         2000 of 2000 ions arrived, transmission 100.0 % +/- 0.0 %
peak          0.169 ns central half, 0.464 ns Gaussian FWHM, skew +2.78
turn-around   0.057 ns of that Gaussian width
resolving     30208 +/- 478 (from the central half)
emittance     0.5405 x 0.5289 mm.mrad, normalized 7.081E-05
packet        0.781 mm rms, alpha -2.42 (past the waist)
```

The single-ion flight time stays, because it is the number with a convergence
study behind it: removing it would trade a measured uncertainty for a sampled one.

**Two widths, both named.** They agree only for a Gaussian peak, and the gap
between them is the skew — here a single-stage mirror past its focus, whose
one-sided second-order tail stretches the standard deviation while leaving the
central half narrow. The resolving power is computed from the central half, which
is the model-free one; the Gaussian width is what the literature quotes and what
the turn-around closed form gives. Printing only one of them beside a resolving
power computed from the other invites exactly the wrong reconciliation.

**Losses are itemized by surface, never as a bare fraction.** ACC-5 puts it as
"transmission itemized by loss surface and mechanism, with intervals. Never
92 percent", and the reason is that a percentage is not actionable:

```
cloud         1015 of 2000 ions arrived, transmission 50.7 % +/- 1.1 %
  lost        509 on frontPlateRight (25.5 %)
  lost        466 on frontPlateLeft (23.3 %)
  lost        6 on sidePlateXPlus (0.3 %)
  lost        4 on sidePlateXMinus (0.2 %)
```

`frontPlateRight` is a thing to move. The surface names are the ones the model
author wrote, and losses that are not to a surface are named by mechanism instead
- an ion still in flight when the time ceiling arrived was lost as surely as one
that hit metal. Every launched ion appears exactly once, through or lost, because
an itemization that does not add up reads as complete when it is not.

One mechanism is the detector's own: where the model declares `detector.radius`, an
ion that crosses the plane outside it is listed as `missed the detector`. Where it
declares none the plane collects everywhere, and a run that counted an ion which
had left the solved geometry carries `detector.arrivals-beyond-instrument`.

An ion still flying at the time ceiling is `still in flight at the time limit` where
the instrument holds it or it is on its way to a detector, and `left the instrument`
(`LeftInstrument` in the per-ion ledger) where it is outside every solved domain on a
line that comes to neither. Only the first is counted by `confined`. A model that
solves no field has no outside, and nothing leaves it.

The list is empty for a model whose fields have no conductors, which is a
statement rather than an omission: the analytic fields are expressions valid
everywhere, with no surface anywhere for an ion to land on.

**Emittance says whether the packet fits through what comes next.** A width alone
does not: a wide parallel beam and a narrow diverging one can be equally hard to
use, because optics trade size against divergence and cannot reduce the product.
The product is the emittance, and no downstream lens reduces it.

Both transverse planes are reported, because a packet is rarely round — a
quadrupole focuses one and defocuses the other by construction — and a single
figure would average away the axis that is about to clip. The axis they are
measured across is the packet's own mean velocity, so a mirror that turns the beam
around or a deflector that bends it needs no special handling.

The **normalized** figure is the one to compare sources by. Accelerating a beam
along its axis shrinks every divergence angle without touching the transverse
velocity, so the geometric emittance falls as one over the speed — real, and
called adiabatic damping, but it makes a beam look better without anything having
improved. The normalized figure measures against transverse momentum instead and
does not move.

`alpha` is the Twiss parameter: **positive while the packet is still converging,
zero at a waist, negative once past it**. A width cannot say which — a packet
measured at twice its waist size reads the same on either side and needs the
opposite correction. It is omitted entirely when the packet has no phase-space
area, since a zero-area packet has no ellipse to be tilted.

**Space charge is estimated, never modeled.** Every ion flies through a field
that does not know about the other ions. That is exactly right for a sparse beam
and wrong for a dense packet, and wrong *invisibly* — the answer looks the same
either way. So the run reports what the packet's own charge would do:

```
space charge  1.64 ppm from 10,000 ions; this packet holds 6,086 within the 1 ppm budget
  [ValidityViolation] spacecharge.ignored: a packet of 10000 ions in 0.548 mm carries
  13.1 mV across itself ... The ions here do not push on each other: space charge is
  not modeled.
```

The figure appears whether or not it crosses a threshold, because a number that
only shows up when it is bad teaches nobody where the edge is. The warning is
non-suppressible past the 1 ppm budget and advisory past a tenth of it, and it
names the population the packet could hold — "over budget" invites "by how much
can I load it", and an answer that anticipates its own follow-up is worth more
than one that does not.

The estimate is an **upper bound**: it converts the energy spread to a timing
error as though the ion were in free flight, where time goes as the inverse square
root of energy. An instrument at a first-order energy focus suppresses that to
second order. Over-warning is the right direction for a screen whose whole purpose
is to stop a silent error.

**The energy it is a fraction of** is the accelerating potential the source
declares. A packet that starts at rest declares none — a pulsed extraction trap
does not — so the scale is measured instead, from the kinetic energy the ions
actually arrived with. Two things follow. Where a source states its own energy
nothing changed, so no existing result moves and the estimate stays independent of
transmission losses. Where it does not, the figure pairs a packet radius from the
moment of release with an energy from the moment of arrival, and the packet was
denser and slower in between — so for a trap this is **not** the conservative
direction, and it is reported rather than left to be inferred. When neither is
available the fractions are omitted, not printed as zero.

**Turn-around is reported in the Gaussian convention** so the two are directly
comparable: it says how much of the width the extraction is responsible for, and
how much room there is to improve anything else. Here 0.049 of 0.430 ns, so the
extraction is not what limits this instrument.

### Why `solve` is separate from `run`

A flight time that comes out wrong is either a bad field or a bad integration, and
the first question is always which. Answering it should not require running an
ion. `solve` also reports what the discretization actually did with the geometry -
how many nodes an electrode claimed, how many stencil arms a surface cut short,
whether the cells came out square - and none of that is visible from a flight
time.

**One entry per basis channel, not per field element.** A driven structure is not
one solve but one per spatial pattern - twelve quadrupole rod segments tapped off
one generator are a single pattern; switch the analyzing DC on and they are two -
and a residual quoted for "the field" would be quoting whichever of them ran last.
Each entry names its `dimensions` and its `channel`.

**A model with nothing to solve is an error, not a converged solve of nothing.**
`solve` used to read only the two-dimensional element, skip every `solved3d` one,
and return an empty element list - and "every element converged" over an empty list
is `true`. So the verb whose whole job is to report a residual answered
`converged: true`, exit 0, for a model it had looked at and not touched. That is
the shape of answer an agent stops investigating on, which makes it worse than a
failure.

**It carries warnings, once per field element.** `solve` reported residuals and node
counts and nothing else, so a mesh that sampled a face two disagreeing conductors
share - `mesh.node-on-shared-face`, see `docs/numerics.md` - came back converged and
clean from the one verb whose job is to say how the discretization went. The
outcome's `warnings` list holds what the geometry builders found, prefixed with the
element; the terminal prints them on stderr like every other verb. A qualified
warning does not change the exit code: the solve succeeded, and the caveat is on
the field.

**And it compares the potential with what was applied.** It printed each channel's peak
potential and compared it with nothing, so a solve that reached 486 V in a box whose
electrodes hold 100 read as converged. Every source-free solve now ends with one pass
over its nodes against the range of everything applied to it, per channel, and a node
outside is `field.outside-applied-range` in the same list - a validity violation, naming
the channel, the range, the worst node and where it is. `withinAppliedRange` says it
beside `converged`, which still reports the residual alone, and **`solve` exits 4 on
either**: this verb's exit code is how a script asks whether a solve can be trusted.
`export` refuses such a channel as it refuses an unconverged one, and writes no file - and so
does `export --composite`, which samples the summed field by another path: a
`.vti` is the form most likely to be opened by someone who never sees the warning, and a
field outside its applied range is worse than unconverged. `test` meets it through the bare
build, which refuses with the warning's code leading the constraint. `run`, `preview`,
figures and studies carry the violation and exit as they would have; `estimate` times a
coarse solve and produces no field, so it does not report it. See `docs/numerics.md`,
"Interior electrodes".

**It solved the planar mirror pair without its boards.** An edge profile keeps its
volts in its profile and its scalar potential is zero; the channel decomposition was
taught that for driven geometry, and the static arm beside it still read the scalar,
which the rasterizer multiplies the profile by. So `solve` reported a mirror with no
boards, converged, with a peak of 4800 V - the cap's, which looks right. Found while
moving `export` onto the same function, which every static template had to survive
unchanged: the mirror pair would not have.

### `einzel probe`: what is the potential, what is E, here

```
einzel probe <model.json> --at-mm x,y,z [--at-us <t>] [--json]
einzel probe <model.json> --line-mm x,y,z --to-mm x,y,z [--samples N] [--at-us <t>] [--csv <file>]
                          [--out <file.svg|file.pdf>] [--of potential|field]
```

Axial potential profiles are what ion-optics designers live on, and until this verb there was no way to
ask the engine for one. The probe reads **the field a run flies through**: it is built by
`FieldAssembly.BuildReported`, the assembly every run uses, so superposed elements, regions, mirrors,
tilts and the axisymmetric mapping are all honored and the assembly's warnings (an unconverged solve,
`mesh.node-on-shared-face`, a region's potential step) come out on the probe as they do on a run.

- **Units are in the flag's name**, as `--width-mm` and `--at-us` already do it: `--at-mm`, `--line-mm`,
  `--to-mm` are millimeters, `--at-us` is microseconds. A bare `--at` is refused by name rather than read
  in some default unit. A line is `--samples` points (default 21, at least 2) with **both ends exactly the
  points asked for**. How long it is comes above the table, and as `lengthMm`: the distance **Measure** gives between two places clicked in the window.
- **Every number carries its unit in its name**: `potentialV`, `fieldVPerM`, `positionMm`. `--csv` writes
  the same table with the unit in each column.
- **`--out` draws the line**, as SVG, or as PDF where the name ends in `.pdf`: the potential, or with `--of field` the strength of the
  field. A line along an axis is drawn against that coordinate, and any other against the distance from its start. **Inside metal, outside
  what was solved and where the field has no value nothing is drawn**, and the graph says which: the number in the table there is the interpolant carried on, which drawn
  is a smooth curve through an electrode.
- **A magnet is reported, not left out.** A `uniformMagnetic` element adds no potential and no electric
  field, so a probe that printed only those would read 0 V and 0 V/m inside a 0.5 T sector with status `ok`.
  Where the model declares a magnet every row also carries `fluxDensityT` (B in tesla, zero outside a
  bounded magnet's box), the terminal table gains `Bx_T By_T Bz_T`, and the CSV gains `Bx_T,By_T,Bz_T`
  after `Ez_V_per_m`. A model with no magnet produces exactly the output it always did: no key, no columns.
- **A driven or sequenced field has no single value, so it has an instant.** The probe reads it through the
  time-varying interface at `--at-us`, states the instant in the output (`instantUs`, and `field at
  t = ... us` above the table), and when none was given it evaluates at t = 0 and says so with the
  `probe.field-at-instant` warning. Reading such a field through the static interface instead would answer
  at t = 0 without saying so, the defect `docs/lessons.md` records under "time-free interface".
- **Each row says what kind of point it is.** `status` is `ok`; `inside-conductor` (with the conductor's
  name and the signed distance in `conductorDistanceMm`: the potential and the field there are the
  interpolant's, which within a cell or two of a surface is the field outside carried on into the
  metal - not what the electrode holds, and not a physical field); `outside-domain` (outside the domain of every element -
  a solve's box together with its mirror image when it declares `reflectAboutX`, a tilted cross-section
  checked in its own unrotated frame, a bounded analytic element's region - so the value is what the field
  returns there, which is not a solved value and need not be zero; this wins over `inside-conductor`,
  because an electrode's declared shape can run on past the solve); or `refused` (the field declines the
  point, for example the quadro-logarithmic field's singular axis). A refused point is a row with a note,
  never a failure of the profile; only that refusal is caught, so any other error in the field stack is
  one error, not a column of refused rows. Warnings summarize the counts (`probe.inside-conductor`,
  `probe.outside-domain`, `probe.refused`). **A conductor counts only where its own element was
  solved**: where any element was solved at the point, `conductor` and `conductorDistanceMm` describe
  the nearest conductor among those elements', so a negative distance always comes with
  `inside-conductor`. **A point inside a declared shape that runs past its own solve is
  `outside-domain`**, with a `note` saying whose shape it is in, even where another element's
  domain covers it: what the solves hold there is not that metal, and it is never `ok`. (A shape
  declared past a mirror plane, in its own element's image half, is that solve's vacuum and stays
  `ok`.) That is a
  change of status for such points (they were `ok` beside a covering element, and `inside-conductor`
  before conductors were tied to their solves), and it reaches every caller of the probe:
  `export --composite` counts them under `probe.outside-domain`, and `render surface` draws no
  plateau there. Outside every domain the row names the nearest declared conductor, as before.
- **A point on a domain face is in the domain.** A face node holds a solved value, so the declared faces
  are inside, and the solved fields agree: a grid's last node is `min + (max - min)` in floating point and
  can land an ulp short of the declared face, so a grid built over a box counts as reaching the declared
  face. Millimeters are converted to meters exactly as the model's own lengths are (`mm` is multiplied by
  1e-3), so `--at-mm 9,0,0` on a face declared as 9 mm is the same double as that face; a correctly
  rounded division would land an ulp off it.
- **`--at-us` is checked once, up front**: a non-finite or negative instant (a run's clock starts at 0) is
  one `SCHEMA_INVALID` error naming the flag, exit 1.
- **GRD-1, and why there is no interval.** A probed potential is an evaluation of a field already computed,
  not a measurement with an ensemble of its own, so the outcome carries no uncertainty and says why
  (`evidence`): an analytic element is exact to arithmetic, a solved element's error is its discretization,
  stated by each element's `cellMm` and by the warnings. An interval invented here would claim a precision
  nothing measured.

### `einzel render surface`: the potential as height

```
einzel render surface <model.json> [--plane xy|xz|yz] [--offset-mm d] [--box-mm a0,b0,a1,b1]
       [--height potential|energy] [--at-us <t> | --cycle-mean] [--relief F | --height-mm-per-v X]
       [--samples N] [--mesh-lines N] [--ions [--color-ions mz|fate]] [--view iso|side|front|top | --camera az,el] [--csv <file>]
       [--out <file.png>] [--json]
```

The view SIMION calls a PE surface: one plane, the potential drawn as height in a wire mesh, each
conductor the plane cuts a flat plateau at its own potential. Every height is sampled through the
probe (`FieldProbe`), so it is the composite field a run flies through and the probe's warnings come
with it; the outcome lists each plateau with its potential and the spread of values inside it, and
states the scale - `heightMmPerUnit`, `unitsPerMm`, `lowest`, `highest` - which is also in the PNG's
text and on the picture as a labeled bar. `--cycle-mean` draws the part of a driven field that does
not oscillate (exactly the DC for a sinusoid; `render.cycle-mean` says what was averaged); with no
instant and no cycle mean, a driven field is drawn at t = 0 and `render.field-at-instant` says so.
Under `--cycle-mean`, `--at-us` picks only the operating point (which phase of a sequence, how far
along a ramp): no instant of the drive is drawn, so an instant too late to place in the cycle is not
refused there, and the mean's window opens at zero where it cannot be opened at the instant itself.
**A field with no drive has no cycle to average**, so `--cycle-mean` on a static model, or on a
sequence whose states are all static, is refused at `/args/--cycle-mean` (exit 1) rather than
drawn as an instant under the mean's name; `--at-us` on a static model is drawn, with
`render.instant-ignored` saying it changed nothing. A *negative* `--at-us` is refused on a static
model as on any other, before the model is opened, and so is a render spec's negative `atSeconds`:
a run's clock starts at zero, so a negative instant names no state of any instrument, and whether
it is refused does not depend on what the model holds - otherwise a spec written against a static
model would start being refused the day a phase was added to it, for the instant it always gave.
A non-finite instant is refused everywhere. With no `--offset-mm` the plane passes through
the middle of the domain along its normal (z = 0 for a 2-D model's own `xy` plane). Two elements
that each have a conductor of one name are two plateaus, labeled `name (element N)`.
In `--view top` the height points at the viewer, so the scale is a strip of the surface's colors
beside it (`scaleKind: "color"`, where a bar is `"height"`). `scaleDrawn` is false, and the scale absent, in a
picture too small for its labels and from above on a plane with no range. The model is read once: `modelHash` is the hash of
the text the field was built from. The picture is a rotation of the model (from the top, `xy` has
x right and y up, as `render section` does). A range on the plane below 1e-9 of the model's own
potentials is rounding and is drawn flat (`render.surface-flat`). `--csv`'s file is reported as
`csv` in `--json` and on the terminal, and by `--dry-run`.

**`--ions` flies the model's ions and draws them running over the surface**, each at the point of the
plane it is over. Of more than 100 flown, 100 taken evenly are drawn, with some of every species (`render.ions-sampled`). `--json` has `ionsFlown`, `ionsDrawn`,
`ionsOffPlaneMm` (the farthest a drawn ion is from the plane) and `ionsHeightGap` (the most its own
potential differs from the height it is drawn at, in the height's unit). `render.ions-off-plane`,
`render.ions-over-coarse-surface`, `render.ions-over-one-instant` and `render.ions-beside-surface` say when the picture is not of what the ions met.
Without the switch no ion is flown, and the file is the one it always was.

**`--color-ions mz|fate` colors them**, as the viewport does, by mass-to-charge or by how each flight ended; without it they
are black. The colors are in the output, in the file's own text and in `--json` (`ionsColoredBy`, and `ionColors` with a
`label`, a `color` and the `flights` flown of each). Where ions of different colors ran along one path the rarest color is seen, and
`render.ion-colors-overlap` names the ones under it. It needs `--ions`, and `energy` is refused: the height already says it.

**A switch never takes the argument after it as its value.** The parser cannot tell `--json` from
`--out` by looking, and read "the next argument that is not itself an option" as any flag's value,
so `render surface --cycle-mean models/q.json` took the model as the switch's value and printed the
usage, and `--no-scale out.png` dropped the file name. Which flags are switches is
each verb's own entry in `VerbFlags`, listed in the table at the end of this section, and a test
holds the entries to what the verbs read. That changes every verb: `einzel run --json models/x.json` used to fail
the same way. `render surface` and `render still` also refuse a second argument, naming it.

**`render surface`'s plateaus are what each conductor holds** (see Rendering), `--samples` takes
`N` or `NxM`, `stepsMm` reports the spacing on both axes, `--out` and `--csv` may not be one file,
and `--at-us` is refused below zero and where the drive's phase cannot be placed. `render section
--at-us`, `--width-mm` and `--equipotentials` are read without `Parse`, so a typo is exit 1 rather
than exit 6, and a negative instant is refused at `/args/--at-us`.

**Every flag error is located at `/args/--flag`, by every verb** (`Einzel.Core.Errors.FlagPath`).
The command layer had pointers of its own - `/surface/at-us`, `/probe/at-us`, `/render/at-us` -
and the CLI translated only the surface's, so `--at-us -1` was located three ways by three verbs,
and an export's `--at-us` at the probe's flag because it borrowed the probe's check. The command
layer now raises flag errors at the flag, and nothing translates. A value read from a document - a
render spec's `atSeconds` - is located in the document.

**Every verb refuses a malformed command line, before it does anything** (`Program.Malformed`),
against its own flags (`VerbFlags.ByVerb`): a flag the verb does not read (`unknown flag --no-scales
for render surface`), a flag it reads as a value given none - or given an empty one, `--out=` or
`--out ""`, which reached `Path.GetFullPath("")` and exited 6 - and more positional arguments than it
takes. A value of spaces is a value (a caption may be one); a path given as spaces is refused at its
flag, and a reader that cannot take spaces - a number, a choice - refuses them by name. **An
implicit section** (`render --dry-run m.json`, the model after the flags) is held to the section's
flags and its one model: it had no registry entry, so `render --dry-run m.json --widht-mm 80` drew the
default width with exit 0. **A sub-verb a verb does not have** (`ext bogus`, `agents bogus`, `render
bogus` with the word first) is refused at `/args/0` naming the ones it has. Under `--json` the refusal is also on stdout as JSON - `{"ran": false, "errors": [...]}`, each
error with its code, the flag or argument as its `path` (`/args/--out`), and a suggestion - so an
agent never gets an empty stdout and a bare exit 1. `--json` and `--help` are accepted by every verb,
and a command line naming no verb this knows is left to the "unknown command" answer, which now
names the nearest verb where one is close (`unknown command 'rnu' (did you mean 'run'?)`). A flag a verb did not read used to be accepted and ignored, which is how a mistyped
`--no-scales` drew the scale anyway. `VerbFlagsTests` reads each verb's handler, through every helper
it calls, and fails when the registry and the handler disagree. The parser asks the same registry,
of the verb the command line names, which flags are switches - so the argument after a verb's
switch is never read as its value, and nothing requires a name to mean the same in every verb.

**The refusal names the flag that was meant, and five more mistakes are refused.** An unknown flag's
suggestion begins with the nearest flag that verb reads - `unknown flag --vtuu for run -- did you
mean --vtu?` - where one is the same spelling in another case, at most two single-character slips
away (one, for a short flag), or a beginning of the other (`--output` for `--out`); where none is
close it guesses nothing and lists what the verb reads. **A flag given twice** is refused at the
flag, naming both values where they differ: the last used to win, so `--project a --project b` ran in
b. Only a flag that means "and also" may repeat, which the registry states (`Repeatable`: `outline
--set`) and `UnknownFlagTests` holds to the flags the source reads through every occurrence. **A
switch given a value** other than `true` is refused: `--json=false` wrote JSON and `--dry-run=false`
was a dry run. **A verb with kinds, given none** (`render --zzz`) is held to every flag any of its
kinds reads. **A bare `--`** (or `--=x`, or a name of only spaces, on a verb or after `einzel
--version` and `einzel --help`) is refused as a flag with no name; it was an internal error, exit 6, and
einzel does not read it as the end of the flags. **A flag written with one dash** (`run -vtu m.json`)
is refused at the word, naming the flag, where the word is or is near a flag the verb reads: only two
dashes make a flag, so it was read as an argument and the refusal blamed the model after it. A word
with a dash that is near no flag - a number, a file called `-notes.json` - is an argument as before.

**`einzel <verb> --help` is the verb's help, generated from the registry, and runs nothing.** It
prints the verb's lines from `einzel --help` and every flag the verb reads - whether each takes a
value, may be left bare, or may repeat - on stdout, exit 0; under `--json` the same as a document
(`{"verbs": [{"verb", "usage", "flags": [{"flag", "value": none|required|optional, "repeatable"}]}]}`).
`einzel render --help`, `ext --help` and `agents --help` answer for every sub-verb (and for `ext` and `agents` run bare, whose flags they list too), and `render`
alone prints the same on stderr where it printed the section's usage only. It used to be "left to the
verb", and most verbs never looked: `einzel test --help` ran the tests, `einzel init --help` made a
project in the current folder, and because a line asking for help was not checked either,
`einzel run m.json --vtuu --help` ran the model. Since the list is the registry's own, a flag cannot be accepted
without being listed; `UnknownFlagTests` also holds every flag written on a verb's line of the
top-level help, and `WrittenCommandLinesTests` every command line in the source and these pages, to
the same registry, so one cannot be documented without being accepted. What the help does not carry
is a sentence per flag - the registry says which flags a verb reads, not what they mean; this page
does. `einzel help run` and `einzel --help run` are the same help as `einzel run --help`, and `-h`
after a verb is `--help` as it is in front of one (`einzel init -h` made a project called `-h`).
**A help request is checked for what it is made of and nothing else**: `--help` or `--json` given a
value or twice is refused (`run --help --json=false` wrote JSON; `help run --help` asks twice, the
leading `help` counting), and so is a sub-verb the verb does not have (`ext bogus --help`, `ext -h
bogus`, `help ext bogus`);
every other word after the command is not read, so `einzel run m.json --vtuu --help` is run's help
rather than a refusal of `--vtuu`. Bare `einzel --help` and `einzel --version` take nothing after them
but `--json` - `einzel --version --zzz` printed the version and dropped the word, and is now refused at
it - and under `--json` write a document: `{"version": ...}`, and every command's help in the form
above. `--json` written in front of the verb (`einzel --json run m.json`) is refused at `/args/0`,
as JSON, saying it goes after the command.

**A flag's value is read by one of four readers, and refused one way.** A number (`TryNumberFlag`)
is finite and in the invariant culture. A whole number (`TryWholeFlag`) is **digits alone** - no
sign, no space, no exponent - within the flag's own range. A word (`TryChoiceFlag`) is one of the
flag's documented words. Anything else is free text. Every refusal is exit 1, located at
`/args/--flag`, quotes what was typed, and under `--json` is on stdout as JSON as well.
`CommandLineMatrixTests` holds the CLI's source to that: no throwing `Parse` or `Convert` on text
anywhere, and `TryParse` in the two readers alone.

| Flag | Takes |
| --- | --- |
| `--width-px`, `--height-px` | 16 to 8192 |
| `--samples` (`probe`) | 2 to 1,000,000 |
| `--samples` (`render surface`) | 3 to 1001, or `NxM` with M from 2 |
| `--points` (`scan`) | 2 to 100,000 |
| `--from`, `--to` (`scan`) | a number in the parameter's own unit |
| `--bins` | 2 to 2000 |
| `--of` | `arrivals`, `landing`, `scan` |
| `--mesh-lines` | 1 or more (`SurfaceCommand.MinimumMeshLines`) |
| `--equipotentials` | 0 to 1000 |
| `--fps` | 1 to 1000 |
| `--ions` | 1 to 1,000,000 |
| `--format` | `svg`, `pdf`, in any case |
| `--kind` | `objective`, `analysis`, `geometry`, `sequence`, `interchange`, in any case |
| `--vcs` | `git`, `none` |
| `--height` | `potential`, `energy` |
| `--plane` | `xy`, `xz`, `yz` |
| `--view` | the verb's named views |

**An argument a verb does not take is refused with that verb's own flags in the suggestion**: its
switches, its flags that take a value, and where it has one the flag a file to write goes after
(`run m.json --vtu out.vtu` is told `--vtu` is a switch, not sent to an `--out` that `run` does
not have). **Every `einzel ...` command line written in the source and in these pages names flags
its verb reads** - `WrittenCommandLinesTests` reads them all - because an unknown unit's error
said "see 'einzel schema --units'" for as long as it has existed and nothing read that flag. It
now lists the unit registry. **A file a command is told to write is written whole or not at
all**, and one that cannot be written is refused at its flag, exit 1 (`ArtifactFiles`, used by
`render surface`, `render still`, `render section`, `render animation`, `probe --csv`, `report
--out` and `export`). A file the user named no flag for - a default figure, the report page with
no `--out`, an export in the project's `.einzel/` folder - is refused at `/` with the file in the
message, not at a flag that did not name it. **An animation's frames and `frames.json` are written all together or not at all.** **A destination is compared with the inputs, and
with the other destinations, where its bytes would go** - through a symbolic link to the file it
names - so `--out link.png` naming the model is refused as the model. **Each file is replaced in one rename**, so a
process killed mid-write leaves the old file or the new one, never neither; a destination that is
a symbolic link is written through to the file it names, and a read-only one is refused. Several
files are put in place one after another with the replaced ones kept as backups until the last is
in, and put back if one fails; a kill between the first rename and the last is the one window
left, and then each replaced file is beside its destination under a `.bak` name. **Every
destination is checked before the work**: a directory, a folder that is a file, or one of the
files the command reads - the model, and the render spec when one was given - is refused before
anything is solved, with or without `--dry-run`. An animation's folder is checked for the spec or
the model under a name a frame or `frames.json` would take.

**Under `--json` every refusal is JSON on stdout**, `{"ran": false, "errors": [...]}`, whichever
layer raised it: the command line's own, one thrown from a command (a relief of zero, a box
written backwards, a destination that cannot be written), a file that is not there, and an
internal error (`INTERNAL_ERROR`, with the trace still on stderr). `--json=true` is `--json` here
as on every verb. A verb that has already written its own
answer is left with that one document. **A sub-verb is the first word that is not a flag or a
flag's value**, wherever the flags stand: `einzel ext --json list`, `einzel ext --project p list` and
`einzel agents --json tasks` are `ext list` and `agents tasks`, as they were before the registry.
**A sub-verb's flags are its own**: `ext list`, `ext test`
and `ext register`, and `agents tasks`, `agents setup` and `agents score`, are keyed separately
in the registry as `render`'s kinds are, so `ext list --kind y` is an unknown flag and not a flag
nothing read. **No destination may be a file the command reads, or another destination**:
`--out model.json` used to replace the model with its own picture. **And a write that fails part
way puts back what was there**, where it used to delete it.

**Open: `run` has no `--dry-run` - a known, recorded gap against CLI-4.** CLI-4 ("every mutating
command supports `--dry-run`") is the requirement; CLI-6 is startup and the network, and is not
this. `run` writes `results/` and a manifest. Before the flag registry `einzel run
m.json --dry-run` was accepted and ignored - the model ran and wrote its results - so the gap is
older than the registry; the registry now refuses the flag, saying `run` has no dry run and naming
`einzel preview` (evaluates without writing) and `einzel estimate` (states the cost). Building a
dry run of `run` is left for its own change.

**`--progress` is the one flag whose value may be left off** (`VerbFlags.Optional`): reporting is on
unless turned off, so the flag alone is the default interval, as it always was. **`--progress 0` is
off, and the only spelling of it**: a negative interval is refused at `--progress` (it used to mean
off too, silently, so `--progress -5` ran a long job with no checkpoint). **A bare
`--progress` before a positional is still bare**: the next word is its value only if **the whole
word parses as a number** (`CommandNumber.Parses`, invariant culture - an overflow such as `1e400`,
and `NaN`, included, so the reader refuses them as intervals rather than a model called 1e400 being
opened), and otherwise it is an ordinary positional. Where such a word then makes the line fail,
the refusal mentions it - conditionally, "if '5s' was meant as --progress's value", with how to
write one - but only where that can be right: on too many arguments, when the word is itself one of
the surplus or could be a mistyped number (a digit first, or a sign or point and then one, and
not the name of anything on disk - `1.ps` beside a file called 1.ps is that file; a unit after a
point marks a typo only after a number and in any case - `2.ms`, `2.MS`, `5.MM` - while `trap.ps`
and `fit.m` are files); on a
model that is not there (`run --progress 5s`), only for such a word. `run --progress modls/r.json`
is a missing model and nothing more. That is a message, not a reassignment. So
`--progress 5` is a five-second interval, as the shell's journal spells it, while `einzel run
--progress models/reflectron.json`, `--progress 2026-lens.json`, `--progress 3d-trap.json` and
`--progress ./models/r.json` are the default interval and a model, and `einzel run m.json --progress
often` is the default interval, a model and a stray 'often', refused as an argument run does not take.
A value that is not a number is given as `--progress=often` and refused by the flag's reader by name.
One function decides what parses as a number, for the parser, `VerbFlags.SubVerb` and the reader,
which then asks for finite. No word is ever both, so nothing is ambiguous: the first-character guess this replaced read
`2026-lens.json` as an interval, and three rounds of machinery - words held, settled, then lines
refused as ambiguous - existed to recover from it for one flag. `VerbFlags.SubVerb` finds the
sub-verb by the same rule. A command line naming no
sub-verb (`einzel render --dry-run m.json`, an implicit section) is read with the switches of all
its verb's sub-verbs, so a switch does not take the model as its value. A flag that takes a value
is refused bare at any occurrence, not only its last. Every other flag that takes a value is
refused bare; before this they were read as though absent.

**The whole surface is run as one table on every change.** `CommandLineMatrixTests` drives every
verb in the registry through its help, each flag with a value it takes, each value flag bare, each
with a value that is none, a flag it does not read and one positional argument too many, with and
without `--json`: 632 command lines. Nothing may exit 6, every refusal is located, and a form the
verb documents is never refused. A verb or flag added to the registry fails it until it has a
command line and a sample.

| Verb | Switches | Flags that take a value | Positional arguments (a sub-verb counts) |
| --- | --- | --- | --- |
| `init` | `--dry-run` | `--vcs` | 1 |
| `new` | `--dry-run` | `--from-example`, `--from-model`, `--from-template` | 1 |
| `validate` | - | - | 1 |
| `outline` | `--dry-run` | `--set` | 1 |
| `project` | - | `--project` | 1 |
| `estimate` | `--no-calibrate` | `--threshold` | 1 |
| `solve` | - | - | 1 |
| `probe` | `--dry-run` | `--at-mm`, `--line-mm`, `--to-mm`, `--samples`, `--at-us`, `--csv`, `--of`, `--out` | 1 |
| `run` | `--vtu` | `--progress` (value optional), `--project` | 1 |
| `sweep` | `--dry-run`, `--normal`, `--start-from-solved` | `--draws`, `--figure`, `--ions`, `--project`, `--seed`, `--tolerance` (repeatable) | 1 |
| `optimize` | `--dry-run` | `--also` (repeatable), `--figure`, `--from`, `--ions`, `--look`, `--parameter`, `--project`, `--sense`, `--target`, `--to`, `--tries` | 1 |
| `scan` | `--dry-run`, `--log` | `--also` (one more parameter), `--figure`, `--from`, `--ions`, `--parameter`, `--points`, `--project`, `--to` | 1 |
| `boundary` | `--dry-run` | `--figure`, `--from`, `--inside`, `--ions`, `--parameter`, `--project`, `--threshold`, `--to` | 1 |
| `preview` | - | - | 1 |
| `test` | - | `--project` | 1 |
| `verify` | - | `--project` | 1 |
| `report` | `--dry-run` | `--out`, `--project` | 1 |
| `export` | `--composite`, `--dry-run`, `--mesh` | `--at-us`, `--box-mm`, `--out`, `--project`, `--step-mm` | 1 |
| `compare` | - | `--ions` | 1 |
| `schema` | `--study`, `--units` | `--field` | 0 |
| `templates` | - | - | 1 |
| `examples` | - | - | 1 |
| `agents-md` | `--dry-run` | `--project` | 1 |
| `agents`, `agents tasks` | - | - | 0, 2 |
| `agents setup` | `--dry-run` | - | 3 |
| `agents score` | - | - | 3 |
| `doctor` | `--check-card` | `--project` | 1 |
| `ext`, `ext list` | - | `--project` | 0, 1 |
| `ext test` | - | `--from-model`, `--input`, `--project` | 2 |
| `ext register` | `--dry-run` | `--from-model`, `--kind`, `--project` | 2 |
| `render section` | `--dry-run`, `--no-trajectory` | `--at-us`, `--caption`, `--equipotentials`, `--format`, `--offset-mm`, `--out`, `--plane`, `--progress` (value optional), `--project`, `--width-mm` | 2 |
| `render still` | `--dry-run`, `--no-scale`, `--see-through`, `--through-metal` | `--camera`, `--color-ions`, `--cut`, `--cut-color`, `--cut-keeps`, `--cut-lines`, `--cut-tilt`, `--height-px`, `--hide` (repeatable), `--ions-at-us`, `--offset-mm`, `--out`, `--project`, `--view`, `--width-px` | 2 |
| `render film` | `--dry-run`, `--no-scale`, `--see-through`, `--through-metal` | `--camera`, `--color-ions`, `--cut`, `--cut-color`, `--cut-keeps`, `--cut-lines`, `--cut-tilt`, `--fps`, `--height-px`, `--hide` (repeatable), `--offset-mm`, `--out`, `--project`, `--speed`, `--view`, `--width-px` | 2 |
| `render surface` | `--cycle-mean`, `--dry-run`, `--ions`, `--no-scale` | `--at-us`, `--box-mm`, `--camera`, `--color-ions`, `--csv`, `--height`, `--height-mm-per-ev`, `--height-mm-per-v`, `--height-px`, `--mesh-lines`, `--offset-mm`, `--out`, `--plane`, `--project`, `--relief`, `--samples`, `--view`, `--width-px` | 2 |
| `render animation` | `--dry-run` | `--caption`, `--format`, `--fps`, `--out`, `--progress` (value optional), `--project`, `--width-mm` | 2 |

`--json` and `--help` are accepted everywhere besides, and no flag but `outline`'s `--set` may be
given twice. `probe` also knows the bare `--at`, `--line` and
`--to`, and `render surface` the bare `--offset`, `--box`, `--at` and `--height-mm`, only to refuse them
with the spelling that carries a unit.

**A flag that takes a value and is given none is a validation failure naming the flag** - `--at-us
--cycle-mean`, `--csv --json`. This is in the shared flag readers, so it also holds for `render
still` (`--width-px`, `--height-px`, `--view`, `--out`), `probe` (`--at-us`, `--samples`, `--csv`)
and `export` (`--step-mm`, `--at-us`, `--box-mm`, `--out`); all of these used to drop the flag and
exit 0.
`--csv` writes the sampled grid, quoted per RFC 4180; a text cell beginning with `=`, `+`, `-`, `@`,
a tab or a carriage return is written with a single quote before it, inside quotes, so a spreadsheet
shows it as text rather than running it (OWASP's guidance on CSV injection). Numbers are never
altered, and the `--json` form carries every name exactly. A warning running over several
lines is written as several comment lines, in this table and in `probe --csv`. Units are in the flag names, as for the probe; a bare `--offset`,
`--box` or `--at` is refused. See [Rendering](rendering.md) for the figures and what they show.

### Copying a model, and choosing where an export goes

`new --from-model` writes the model's own text to a new file, and copies the meshes, gases and field maps it names to the
same place beside the copy. One already there is used where it is the same file, and refused where it is another of that name; one
that is missing refuses the copy, which could not be run. Files named by a full path are left where they are. A model that does not
validate can still be copied.

`export --mesh` and `export --composite` each write one file, into `.einzel/`, or where `--out` says, which has to end in `.obj` or
`.vti`. Without either flag there is a file for each part of the field, so `--out` is refused.

`render section --plane xy|xz|yz [--offset-mm <d>]` cuts on that plane, moved along its normal, with the longer side across the
page. Without it the plane is the render spec's, or the model's own. A cross-section model has only xy. One solved round an axis is
round on every plane: across the axis its rings are rings.

`render section`, `render plot` and `probe` write the format `--out`'s name ends in, `.svg` or `.pdf`, where no `--format` says. A name
that ends in neither, or in the other one, is refused (`IO_REFUSED` at `/args/--out`).

### `einzel export --composite`

`export` writes each solved element's nodal potential, and for a driven geometry one *pattern* per channel -
no instant, no field, one element at a time. `--composite [--box-mm x0,y0,z0,x1,y1,z1] [--step-mm s]
[--at-us t]` samples the **summed** field with the probe and writes one `<model>.composite.vti` carrying
`potential_V` and the vector `E_V_per_m`, with the instant, the grid, each element's cell size and every
warning in the header. A model that declares a magnet also gets the vector `B_T` (tesla), and the header's
units line says what it is; without one the file is exactly what it was. The default box is the union of what the model's bounded elements occupy - each
solve's box, a reflected solve's mirror image, a tilted cross-section's rotated extent, a bounded analytic
element's region (a model with none needs `--box-mm`) - taken in meters from the bounds themselves, so its
last node is the domain's face and not a millimeter round trip of it. The default step is a 64th of the
longest side, and the box's far faces are nodes exactly. **A box flat along an axis** (`--box-mm
0,0,0,50,20,0`) is one layer of nodes on that axis with a nominal spacing of 1 m, the spacing the per-channel
cross-section export writes for its flat axis, so ParaView opens it as a plane. It is a resampling: a step
coarser than a solve's cell loses what the solve resolved.

A node the field refused is never written as zero: its values are written as `nan` - lower case, the
spelling VTK's own writers produce - and a `valid` array (UInt8, 1 where the field answered, 0 where it
refused) marks it, so a reader never has to rely on parsing a non-finite number. The header says both.
The model is read once, and the header's `model:` hash is of the very text the field was built from (PRJ-3).
`--dry-run` samples nothing: it reports the grid it would write (`grid` in `--json`, a line on the terminal)
and its node count. The file is streamed to a temporary file beside the target and moved into place, so a
grid at the 8 M-node cap never exists as one string in memory.

### Why `export` writes ImageData

A uniform Cartesian grid *is* VTK image data. An unstructured grid would carry
every node coordinate and every cell's connectivity explicitly, several times the
bytes to say what an origin, two spacings, and an extent already say, and would
give up ParaView's structured-grid paths for slicing and contouring. Both spacings
are written, since a grid meshes its declared domain exactly and its cells need
not be square.

**Three-dimensional solves write a volume**, in the same format with the third
extent spanning something. A section through a solved quadrupole is a thing you
look at once; a volume is a thing you cut, contour and re-cut, which is most of why
VTU export lands a phase before any shell does. A driven geometry writes **one file
per basis channel**, in either dimension, rather than one called "the field", because
what an ion sees is a weighted sum that changes within an RF cycle and a single file
would be picking a phase without saying which. More than one channel names the files
`.channel0.vti`, `.channel1.vti` and so on.

**The two-dimensional path was reading the DC.** It built one mask from each
electrode's DC potential, so the shipped `quadrupole-rf` - every rod at zero DC and
all of its potential as drive - exported the field of a grounded box, every node
zero, exit 0. Measured over every template against the previous build, that was
**ten of them**: six driven cross-sections exported nothing but zeros
(`quadrupole-rf`, `linear-ion-trap`, `stellar-ion-trap`, `multipole-guide`,
`paul-trap`, `traveling-wave-guide`) and four exported their DC pattern and dropped
the RF (`ion-funnel`, `pnnl-ion-funnel`, `tims-front-end`, `tims-tandem`). It was the
defect `solve` had and lost (`docs/lessons.md`, "Reading the DC of an electrode that
holds none"), still living in the verb beside it. Both dimensions now go through the
same `SolveChannels` that `solve` reports against; the seven static cross-sections
export bit-identically to before, and the three driven volumes identically in value.

**A basis channel is not a potential, and the file says so.** A driven or sequenced
geometry is solved once per spatial pattern, normalized so its leading electrode sits
at one volt; the RF quadrupole's single channel has its rods at plus and minus one.
Read as a field, that is out by the drive amplitude, and plausibly so. Such an array is
named `channelN_V_per_V` rather than `potential_V` even when it is the only one, and
the header says what it holds and which electrodes carry the pattern - two files
called `channel0` and `channel1` do not otherwise say which is a funnel's DC chain and
which its RF. A static geometry is still `potential_V`, in volts. And a reflected solve
says it wrote only the half it solved, which otherwise reads as an instrument cut off at
a plane it does not have.

**The solve's warnings travel into the file** (GRD-2), in the provenance comment ahead
of the data, with their severities, the way `run --vtu` writes a density's header -
and onto the outcome's `warnings`, once per field element with the same prefix `solve`
uses, which the terminal prints on stderr. A volume is the artifact most likely to be
opened by somebody who never saw the command that wrote it, and until the solvers had
a warning to give (`mesh.node-on-shared-face`) there was nothing for the file to drop.

Trajectories are still `.vtu`, written by `run --vtu` where they are produced.

### Why `agents-md` merges rather than overwrites

`AGENTS.md` has two authors. The platform owns the region between the generated
markers; the project owns everything else, and that half is the reason anyone
opens the file. Regenerating by overwriting would satisfy PRJ-6 and destroy it.

`doctor` compares the version stamp in the generated region against the running
engine, which is what makes stale guidance *detectable* - guidance written for one
version sitting in a project driven by another is worse than none, because an
agent trusts it and cannot see the drift.

## A run that changes transport mode

A model whose phases do not all use one transport description runs through the same
`einzel run`, and **the fork asks for the set of modes the run uses** rather than
whether two adjacent phases differ. Both readings matter and they are not the same
question: a *conversion* happens between adjacent phases that disagree, while
*needing the sequenced path at all* is a property of the whole set, because the
trajectory path cannot step a density. Asking the narrower one sent a sequence whose
every phase said `diffusion`, on a model declaring `trajectory`, down the trajectory
path with the timeline ignored — a density asked for, a single-ion flight delivered,
exit 0. A model may equally declare `diffusion` and have a sequence that leaves it,
and the sequence is the more specific statement either way.

```
packet center 9.999117 mm

  trap         diffusion   to    20.00 us   200 ions in     - trajectories  x  10.000 mm
  extract      trajectory  to    25.00 us   200 ions in   200 trajectories  x   9.999 mm  converted

sequence      1 mode conversion(s), 0 ions arrived
```

Three things in that are deliberate. **There is no flight time**, because the run
ends when its sequence ends rather than when an ion arrives — absent rather than
`NaN`, so a missing measurement cannot be mistaken for a failed one. **The dash is
not a zero**: a diffusive phase has no trajectories at all, which is different from
having none left. And **`packet center`, not `final x`**, because there is no single
ion whose final position it could be.

`--json` carries the same account under `sequence`, with `flightTime` as `null` and
every conversion warning on it. The manifest records `diffusion -> trajectory`
rather than one mode, since a manifest that named one would claim to determine a run
it does not describe.

`--vtu` writes the density the sequence ended with, where it ended in the diffusive
description. A sequence ending as trajectories has none — which is a different fact
from having an empty one — so none is written, and the file carries the run's caveats
and their severities in its own header, because a volume is the artifact most likely
to be opened by somebody who never saw the envelope it came from.

**And a mean arrival needs enough arrivals to be a mean of.** The diffusive
population is continuous, and Scharfetter-Gummel's flux across a collecting face
behind a barrier *is* the Boltzmann factor of that barrier — so a held packet emits a
stream of values hundreds of orders below one ion from its first step. A run of the
TIMS front end reported `mean arrival 11366.06 us, spread 4024.20 us` over
**7.74e-245** of them, with 99,893.6 of 99,971 ions still in the tunnel. So the
arrival figures now require the collected population to reach a millionth of what was
launched — a fraction rather than a count, since "less than one ion arrived" is a real
answer for a low transmission while 1e-245 of one is not an answer at all. Below that
they are **absent**, with `sequence.nothing-eluted` naming which numbers are missing,
why, and that the sequence itself completed:

```
sequence      0 mode conversion(s), 0 ions arrived
  [ValidityViolation] sequence.nothing-eluted: 7.74132E-245 ions reached the detector
  of 99971.0 launched, which is the collecting face's Boltzmann tail rather than a
  transmitted packet - so there is no arrival time to report and none is. The sequence
  completed; the packet is where the phase table's last row says it is
```

No `.arrivals.csv` is written in that case either, for the same reason: a profile of a
tail is a profile of the barrier, not of an elution.

Exit code 0: a run that finished what it was asked to do is a success, whichever
descriptions it used on the way.

## The other surface

`einzel-mcp` is a separate executable, not a verb here, and that is deliberate.
Spec figure 6 draws two agent loops: this one — a project folder, "no protocol, no
session, no network" — and a live session where a person has the model open and an
agent joins them on it. A `serve` verb inside `einzel` would put a server in the
binary whose distinguishing property is that it is not one.

```
einzel-mcp models/reflectron.json --human mike
```

It exposes the session and nothing else: read, edit, undo, journal, validate,
preview. Everything in this page stays here, because §15 says so in as many words —
"everything else it could do, the CLI does at least as well and with less
machinery". Its results are the same JSON `--json` emits, byte for byte. See
[the live session](live-session.md).

## Contract

**Results on stdout, diagnostics on stderr.** A script may pipe stdout to a JSON
parser without filtering.

**Exit codes are distinct per failure class**, so a caller branches without
parsing output:

| Code | Meaning |
| --- | --- |
| 0 | Success — though warnings may still be attached |
| 1 | Validation failure: schema, units, bounds, solvability - including a mesh too large to solve (`GRID_TOO_LARGE`) and a file the command will not or cannot write (`IO_REFUSED`) |
| 2 | Regime violation: the transport mode is outside its validity |
| 3 | Cost-gate refusal (`COST_GATE_REFUSED`), including an extension past its time limit |
| 4 | Convergence failure |
| 5 | Engine-pin mismatch (`ENGINE_PIN_MISMATCH`): an extension declares an engine range this build is outside |
| 6 | Internal error |

**Output ordering is deterministic**, and number formatting is culture-invariant,
so golden comparisons do not depend on the host locale.

**Startup is fast and offline.** No command touches the network (UPD-2).
Measured cold start to first output, best of five, against PERF-8's 500 ms budget:

| Command | Cold start |
| --- | --- |
| `--version` | 45 ms |
| `doctor` | 50 ms |
| `doctor --json` | 307 ms |
| `schema` | 89 ms |
| `templates` | 114 ms |

Measured on a machine with an NVIDIA card. `doctor` prints each check as it is made, and the last at
350 ms; starting the graphics drivers' libraries is most of that, and `--json` waits for it because
it prints one document. The first run after the driver has been idle took half a second. `doctor --check-card` ends at about 700 ms.

Arguments are parsed by hand rather than through a library partly to keep it
there. `schema` pays for reflection and reading the XML documentation; `templates`
pays for parsing each template to read the description it states about itself.
Both are worth it and both are comfortably inside the budget.

## What a run prints

```
flight time   10.180506 +/- 0 us
              convergence in integrator tolerance, residual at round-off, no order to resolve
energy drift  3.08E-015 relative (ACC-4 budget 1e-6)
steps         131, 0.2000 m advanced analytically
final x       -100.000000 mm
engine        26.2.0+f69b53a, model sha256:f0b4199...

wrote results\reflectron.manifest.json
wrote .einzel\reflectron.trajectory.vtu
wrote results\reflectron.result.json
```

The value never appears without what qualifies it — not in JSON, and not here.
Warnings print alongside; anything above advisory goes to stderr and cannot be
silenced.

Note "residual at round-off, no order to resolve" rather than a blank: the three
tolerance refinements agreed to the last bit, so there is no convergence order to
report. Printing an empty number would read as a missing measurement rather than a
perfect one.

ASCII `+/-` rather than a plus-minus sign, deliberately: console encoding is not
ours to assume, and a mangled character in a reported uncertainty is the wrong
place to be clever.

## What a failure prints

```
1 problem(s) in .../reflectron.json:

  UNITS_INCOMPATIBLE
    at         /source/accelerationPotential
    constraint this field requires a quantity of dimension m^2 kg s^-3 A^-1
    observed   4 mm
    try        'mm' has dimension m; supply a unit of dimension m^2 kg s^-3 A^-1
```

Every error found is reported, not just the first — the recovery an agent wants
is the whole list. **That now holds for every verb, not only `validate` and `run`.** Twelve
call sites - in `estimate`, `export`, `preview`, `compare`, `render` and others - validated and
then refused with the first error alone, so a model with a bad plane cell size and an
oversized volume mesh was told about the plane, fixed it, and only then learned its solve
would be refused. They pass the whole list now, and the CLI prints one line per error.

## Files a run writes

| Path | Contents |
| --- | --- |
| `results/<name>.manifest.json` | Model hash, engine version, solver-behavior version, transport mode, compute path (`scalar`, and the graphics card where one took part in a solve), machine, timestamp |
| `results/<name>.result.json` | The figures of merit, each as a full envelope |
| `results/<name>.progress.json` | **Only while the run is going** - where it has got to, and the phases that finished. Removed when the run writes its answer, so finding one means the run did not |
| `.einzel/<name>.trajectory.vtu` | The sampled trajectory, with provenance in a comment block |
| `.einzel/<name>.density.vti` | The density on the tracked grid, with the run's caveats and their severities in a comment block. Written for a diffusive run, and for a **sequenced** run whose last phase was diffusive - a sequence ending as trajectories has no density, which is a different fact from an empty one, so none is written |
| `results/<name>.arrivals.csv` | The arrival profile, where enough arrived to be one. See the note on `sequence.nothing-eluted` below |
| `results/<name>.crossings.csv` | Every crossing of a plane the model declares under `record`: plane, ion, time, position, velocity, kinetic energy, charge. Written only where the model declares one |

The manifest fully determines the run, which is what makes `.einzel/` safe to
delete and results regenerable rather than precious. It is also what lets drift be
detected in both directions: a stored result can be checked against both the
current model and the currently installed engine, in a plain folder, with no
repository involved.

### A run measured in hours says something before it ends

**The gap this closes is an engineering one, and it made a study unrunnable.** A driven
diffusive window is set by a Courant limit against a ponderomotive gradient, so it is
hundreds of thousands of steps whatever each one costs - and the engine wrote its result at
the end, so such a run produced its first byte of output when it finished. The TIMS
front-end sequence failed to finish three times: 4.75 CPU-hours, then 40 minutes, then 7.6
wall-hours against a 4.17 hour estimate before a Windows update rebooted the machine. **On
none of the three was anything observed**, so the one question that would settle whether the
estimate was low or the run does not terminate was never asked. `estimate` will tell you a
run is going to take four hours; nothing then said a word for four hours.

`einzel run --progress <seconds>` sets the interval, and it is **on by default at thirty
seconds**. That is the decision rather than the plumbing: a flag somebody has to remember
is a flag that is not set on the run that gets killed. `--progress 0` asks for silence, and
leaves no file at all.

**`render section` and `render animation` take it too, and they had to.** A figure of a
diffusive model runs a transport to get its density, and for a model with a sequence that is
the whole run - the 8 ms TIMS elution film is twenty minutes of stepping and a 128 ms ramp is
most of a working day. Before both verbs learned to follow a model's timeline they had never
run anything long enough to need watching; the moment they did, they inherited the requirement.

**A render leaves no checkpoint, and that is deliberate.** The document states in its own
`note` that the answer appears beside it as `<name>.result.json` when the run finishes and
that finding the file means the run did not - a render writes neither, so the file would be
false on both counts, and `einzel report` reads exactly those files and would describe a
finished figure as an interrupted run. What a render gets is the announcement; the rate
projection and the phase accounting behind it are the checkpoint writer's own rather than a
second implementation.

Each report is one line on **stderr** (CLI-2 - progress is a diagnostic, so a caller piping
`--json` still gets the result document and nothing else) and one rewrite of the checkpoint:

```
      27.8 s  phase 1/2 fill             17.0 of 3000.0     us        300 steps     85919 ions at x   21.090 +- 1.9395 mm  ~23 min left in this phase
```

Four things about it are load-bearing.

**The projection is measured, not divided.** It comes from the step rate *between* reports,
so the first report of a phase makes none and every one after it divides the microseconds
gained by the wall clock spent gaining them. Dividing total elapsed time by the fraction
simulated charges the solve - a one-off cost paid before the first step - to every remaining
microsecond: measured at 82 minutes against an actual 23 on the shipped analyzer, and 17,576
minutes on the very first report. Each phase times its own stepping, because a ramped phase
and a held one differ by an order of magnitude in cost per microsecond and carrying a rate
across a boundary projects the wrong phase's.

**A finished phase is written whether or not the interval has come round.** That is the state
a killed run should be found in: a study that splits a hold into phases to read a relaxation
curve has most of its answer in the phases that completed, and before this they went with
the process.

**The checkpoint is written through a temporary file and moved into place**, so a reader
never sees half a document and a process killed mid-write leaves the previous checkpoint
rather than a broken one. A failed write is announced once and swallowed - a full disk must
not end an eight-hour run at hour seven.

**And watching does not change the answer.** The observer is handed the solver's own live
density buffer rather than a copy, which is what makes reporting cheap enough to do at all,
and *which* steps report is set by the wall clock - so if the answer depended on being
watched it would not even be reproducible. Two runs of one seeded model, one silent and one
reporting every step, are asserted equal to the last digit. The cost on the hot path is one
call per step asking whether a report is wanted; the centroid and the width are full passes
over the grid and are computed only when it is.

**The solve is announced before it starts**, because with the projection fixed it became the
longest silent stretch of a long run - 21 s on the TIMS front end's sixteen-plate funnel and
twenty-seven-ring analyzer, and the first *step* on that geometry is another 26 s after it, so
a watched run said nothing for three quarters of a minute and that reads like a hang. The wall
clock goes with it, since the cycles and the convergence factor already on the result say how
well the solve went rather than how long somebody waited.

## What `estimate` measures, and what it does not

GRD-8 gates an operation above a cost threshold, and the operation somebody actually
plans against is usually a **study** — a scan, a tolerance sweep, an optimization or a
boundary search. `estimate` takes either:

```bash
einzel estimate models/reflectron.json
einzel estimate studies/separation-scan.json
```

A study is detected rather than declared by a flag: a study names the model it studies
and a model names no model, which is exact and needs no schema version.

```
field 0  Solved2D       513x33           0.25 s      2.5 MiB
per eval      0.75 s  (one solve, 9 trajectories)
scan          31 evaluations, in the time of 12.1
in flight     16 at once, 2.5 MiB each
total         9 s, peak 40.0 MiB
process       up to 155.0 MiB while there is memory to spare
```

**The multiplier costs nothing.** Every driver states its own extent — a scan its points,
a sweep its draws, an optimizer and a bisection their evaluation ceilings — so this is
arithmetic over numbers already in the file. A ceiling is reported *as* a ceiling, because
a scan computes every point it declares while a search stops when it converges.

**Evaluations that run at once are not billed as though they queued.** A scan's points, a sweep's
draws and channels, and the places an optimization looks at first run side by side, up to
`maxParallelism` or one per processor. They do not go that many times as fast, since a volume solve
or a cloud on its own is already spread over the processors and solves side by side share the
memory. Measured on a 24-core machine held to 4, 8, 16 and 32 processors, on four instruments, as
many at once saved 1.5 to 2.7 times, 2 to 3, 3.4 to 5 and 6 to 11. Eight densities at once saved 5.9
times, and four meshes on one graphics card 1.6. The least is billed, since an estimate that runs
under is the worse one: seven tenths of the square root of how many run, which is 1.4, 2, 2.8 and 4.

| 24 instruments (`einzel-lens` 64), 32 processors | billed | took |
|---|---:|---:|
| `einzel-lens` | 1.0 s | 1.7 s |
| `segmented-quadrupole` | 2.9 s | 3.2 s |
| `c-trap` | 4.2 s | 3.8 s |
| `linear-ion-trap` | 5.0 s | 1.9 s |
| `ion-funnel` | 1.6 s | 2.5 s |
| `astral-3d` | 29 s | 22 s |

A study of a second or two is billed under by up to a second, which is starting the program and compiling what is not
the solver. Over 400, 150 and 100 instruments the lens, the funnel and the quadrupole are billed 5.5, 7.2 and 9.4 s and
take 3.7, 5.5 and 8.5. `linear-ion-trap` is over because its 21 ions are billed as one processor would fly them.
`--json` has the two counts as `evaluations` and `elapsedEvaluations`; a scan's
and a sweep's second has in it the instrument as declared, worked out once by itself before the rest.

**The two terms scale differently.** An evaluation solves the field once and flies every
ensemble member through it, so a study costs `elapsedEvaluations x (solve + flightsBilled x flight)`, and
`warmUpSeconds` once. `flightsBilled` is the count of flights, except for a figure read off the convergence ladder.
Multiplying the model's own total by the evaluation count charges a whole solve per
member — 4.8x over on the shipped mirror pair at nine members.

### How many flights a figure of merit actually costs

`members` is not the study's declared ion count. It is what **one evaluation of the named
figure** flies, and the registry says which of four bases each figure uses:

| basis | flights per evaluation | figures |
| --- | --- | --- |
| convergence ladder | 3, whatever the ion count says | `flightTime`, `energyDrift` |
| one flight | 1 | the six oscillation and secular frequencies |
| ensemble | the declared ion count | resolving power, transmission, the focusing coefficients |
| cloud | the source's declared cloud | turn-around, emittance, transit time, mean kinetic energy |

Billing every figure the ion count is right for an ensemble and wrong by sevenfold for a
convergence ladder — one ion down three integrator tolerances. A 2000-draw tolerance sweep
of the shipped reflectron was costed at **29 s against a measured 1.08 s**, and an agent in
the acceptance run shrank its study to get past it. An unrecognized figure falls back to the
ensemble count, which is the conservative direction: the gate exists to stop a surprise
rather than to permit one.

**Three flights of the ladder are not three of the first.** Each is at a tenth of the tolerance of the one before, so
its steps are shorter: by the step controller's exponent of a fifth the three cost 5.1 of the first. The pilot is flown at all
three and their steps counted, which gives 6.0 on the Astral, and 3 where the drive or the mesh holds the step. They
were billed as three, and `einzel run`, which flies the same ladder for its interval, was billed one.

### Moving the gate

```bash
einzel estimate studies/big.json --threshold 3600
```

GRD-8 asks for the threshold to be configurable and it was a constant. Somebody who knows
their study is worth an hour needs a way to say so; without one, the observed response was
to make the study smaller.

**It applies to that invocation and no other.** It was a process-wide setting the flag moved
and nothing put back, so the next estimate in the same process passed or refused on a number
nobody gave it - found when a test asking for `1e12` made another test's cost gate pass. It
is now a parameter of the estimate itself, so there is nothing left over to restore.

**A refusal here is a refusal to proceed silently, not a refusal to proceed.** `sweep`,
`scan`, `boundary` and `optimize` run whatever `estimate` says — only `estimate` itself
exits 3, and what the gate buys is that the cost was seen first. The message says so in its
first clause, because "this is above the threshold" on an exit code named cost-gate refusal
reads as a prohibition and was obeyed as one.

### The rate is measured on this machine, on this geometry

An absolute time is a statement about a machine (SPEC.md Amendments 27 and 33). The rate
was one hardcoded constant applied to plane and volume solves alike, and on the shipped
C-trap it put a 5.9 s solve at **1.81 s** — an estimate that runs *under* being worse than
one that runs over. It is now measured by solving a coarsened copy of the model's own
geometry, which also captures the difference between a boundary-value problem and one with
interior electrodes.

The trajectory term is measured too, by a short pilot flight, and says which of two things
happened:

```
Trajectory: the whole flight, measured: it ended as StopConditionMet after 46.43 us
            and 1,658 steps.

Trajectory: 731 steps over 6 us took 31 ms, scaled to the declared 120 us. Flown
            through a field solved at 2x the cell size, so this is a FLOOR wherever
            the step is capped by resolution rather than by tolerance.
```

If the ion finishes inside the pilot window there is nothing to extrapolate. Otherwise it
scales on flight time covered and names the bias rather than applying a correction factor,
because which limit binds — resolution or tolerance — depends on the model.

**A solve is timed once its code has been compiled.** The first solves of a program run code the runtime has not
optimized yet, and it puts the optimized code in place only once nothing new has been compiled for a tenth of a second.
Five repeats back to back within a second never got there, so what was timed was mostly the compiling:

| seconds per million nodes | five repeats | settled | the declared mesh, settled |
|---|---:|---:|---:|
| `linear-ion-trap-3d` | 12.7 | 1.4 | 0.9 to 1.6 |
| `lcq-ion-trap` | 9.5 | 1.4 | 1.3 |
| `ion-processor-3d` | 6.3 | 1.4 | 0.9 to 1.1 |
| `astral-3d` | 2.1 | 0.6 | 0.6 |

The pilot now stands aside for 120 ms between passes and stops when three in a row are no faster. The first few are on a mesh
coarser again, an eighth of the work. An estimate takes one to three seconds longer for it on most models. A first pass
that takes over a second is not the only one, which it was until a review of this: one estimate of `ion-processor-3d` in a dozen
billed 7.9 s for a solve of 2.9. Forty repeats on four models have since agreed, to 15 percent on the volumes of a second or more.
Which code is warm is remembered by the way through the solver, a volume with metal in it and one without being two.

`pilotSpread` is how far a typical settled pass is above the cheapest. It was the dearest, so one pass in which the computer did something
else read as timings that differ by 1,414 percent.

**What the compiling cost is billed once**, as `warmUpSeconds`: a small model's run is over before its code is
optimized, and leaving it out had `planar-mirror-pair` at half of what a run takes.

**Each solved element is timed by itself.** The first one's rate stood for all, and on `linear-ion-trap-3d` the first costs twice
what the other two do.

| | run billed before | billed | took | evaluation billed before | billed | took |
|---|---:|---:|---:|---:|---:|---:|
| `linear-ion-trap-3d` | 31.9 s | 4.2 s | 5.1 s | - | - | - |
| `ion-processor-3d` | 23.8 s | 7.6 s | 6.1 s | 16.3 s | 3.2 s | 2.0 to 2.3 s |
| `astral-3d` | 6.2 s | 7.5 s | 6.1 s | 5.0 s | 3.4 s | 3.8 s |
| `quadrupole` | 0.27 s | 0.10 s | 0.19 s | 0.22 s | 0.013 s | 0.009 to 0.014 s |

Without a pilot (`--no-calibrate`) a plane is quoted at 13 s per million nodes, what the dearest shipped template takes on one
processor, and a volume at 15, three times what its dearest takes on one. That was 65.

### A run's second solve is billed, and a study's is not

`einzel run` on a model with a solved field solves every meshed element a second time at
twice the cell size and flies the nominal ion through it once, to put the mesh into the
flight time's interval (see "What the interval on a flight time is made of"). The estimate
bills that under the same conditions the run tests before solving anything - a trajectory
run in vacuum, not sequenced, every axis able to coarsen, every electrode held - at the
declared solve's rate and the companion's own node count: a quarter of the nodes in a plane
and an eighth in a volume, less a little, since a grid keeps one node more than half on each
axis. The companion's flight is flown at the convergence ladder's finest tolerance, two
decades tighter than the pilot's, so it is billed as the pilot times 100^(1/5) = 2.51, the
step controller's exponent; and its solve's peak memory goes on top of what the declared
field retains, since that field is still live. It is reported as `meshCompanionSeconds` and
named in the basis line. A study's figures of merit
fly the declared mesh alone, so a study's estimate subtracts it rather than multiplying it
by the evaluation count, reports `meshCompanionSeconds` as zero, and takes one evaluation's
memory from the declared mesh alone - with many elements the companion, built on top of
everything they retain, can set a run's peak that no evaluation reaches.

### The mesh you get is not the mesh you asked for

Each axis rounds its own interval count up to a power of two, so the cost of a solve is a
**step function of the cell size** — and the node count is the product of three such
roundings, or two for a cross-section. `estimate` now reports what the mesh will actually be, and where the next step
down is:

```
The mesh is 0.62 x 0.75 x 0.684 mm against a requested 1 mm, because each axis rounds
its interval count up to a power of two - finer than asked for on every axis, never
coarser, with the node count the product of three such roundings. Cost is therefore a
step function of the cell size: asking for 1.5 mm would give 4.35 M nodes against
34.2 M, which is 7.9x less.
```

That is a 635 x 48 x 350 mm analyzer — the Astral's own aspect ratio, which is what made
this worth reporting. **Nothing there is wrong**: the mesh is finer than asked for and never
coarser. What was missing is that somebody planning a multi-day run had no way to see, from
the estimate, that a 50 percent coarser request costs an eighth.

**The suggestion is evaluated, not reasoned about**, and getting that wrong first is the
reason. Twice the finest spacing lands *exactly* on the power-of-two boundary and rounds the
wrong side of it: 1.24 mm against a 1 mm request produced the **identical** mesh, so the
advice was a no-op that looked authoritative. The candidate now goes through the same
arithmetic the grid uses, and a test asks for the suggested size and checks the node count
really falls by the promised factor — promised 7.9x, delivered 7.9x.

It is also evaluated **as it is printed**, rounded up to three figures. Rounded to the
nearest, 1.501 mm was printed as 1.5, which is below the step: the advice promised 7.9x and
the size it named gave 3.9x. And a cross-section asks the rule its own mesh is built by, where
no axis takes fewer than four intervals; counted with fewer, a 100 x 1 mm one was promised
3.3x for 2.0x.

### A mesh too large to solve is refused, by `estimate` as by everything else

A volume solve may hold at most **64,000,000 nodes**. Since the node count is the product of
three power-of-two roundings, it is arithmetic on the document, so **validation refuses** a
mesh past it - and `validate`, `estimate`, `run` and every other verb that reads the model
meet the same refusal from the same check against the same constant (`VolumeMesh.MaximumNodes`,
which the solver's own allocation guard also reads):

```
  GRID_TOO_LARGE
    at         /fields/2/solve3d/cellSize
    constraint a volume solve may hold at most 64,000,000 nodes, and this mesh is
               1025 x 65 x 1025 = 68,290,625: each axis rounds its interval count up to a
               power of two from the requested cell size, so the node count is the product
               of three such roundings
    observed   6.82906E+07 nodes
    try        a cell size of 1.465 mm is the finest that fits, giving 1025 x 65 x 513 =
               34,178,625 nodes, and anything coarser fits too; or shrink the domain
```

That is the shipped Astral with its volume solve at 1 mm, and exit code 1. **Before, it was
the one case where the model was the problem and every verb said otherwise**: `validate`
passed it, `estimate` priced it at 35 minutes and exited 3 on the cost gate, and `run` spent
more than five minutes assembling a conductor mask of that size before the field
constructor threw an argument exception - which the process boundary can only print as
`INTERNAL_ERROR`, "a defect in einzel, not in your model", on exit code 6.

**The suggestion is evaluated, and it has two traps in it.** The finest fitting size sits
exactly on a power-of-two boundary - here z's, 750 mm over 512 = 1.46484 mm - so it is printed with as many
digits as it takes to stay on the same step of the mesh, rounded up, and checked after
converting back through the document's own unit. Three fixed figures gave 1.47 mm, which also
crosses x's boundary, 752 mm over 512 = 1.46875 mm, and names a mesh with half the nodes while calling it the
finest that fits. And an exact decimal is not safe either: a box from -1.5 to 20.5 mm has its
eight-interval boundary at exactly 2.75 mm, and 22 mm over 2.75 mm converted through `mm` is
8.000000000000002 intervals, which rounds up to sixteen - the refused mesh again.

**A particle-in-cell grid is a volume solve too**, so `spaceChargeGrid.nodes` past 256 - which
rounds up to 512 intervals a side, 135 M nodes - is refused at
`/transport/spaceChargeGrid/nodes` with the same code. By the code's own path it would have
reached the same argument exception mid-run, after allocating its mask. And the run's own
advice respects the same limit: `spacecharge.grid-resolution` names the node count that would
match the packet, which at padding 100 and 40 trajectories is 1024 - so it now says "Try 256
nodes, the most a volume solve can hold" and where the rest has to come from, rather than
naming a grid validation would refuse.

**A cell size or bound that is not a number is refused as one.** A derived value can be NaN
or infinite - a division by a parameter set to zero, the square root of a negative ratio - and
every comparison with NaN is false, so the positivity checks let it through. The new mesh
arithmetic then threw from inside validation, and `validate` itself printed `INTERNAL_ERROR`;
an infinite cell size passed everything and solved on two intervals an axis. Both are now
`VALUE_OUT_OF_BOUNDS` at the offending field.

### A study's flight is sampled across its own range

Evaluation cost varies along a study that varies geometry — **2.2x** across a mirror
separation scan, because the scan crosses a focusing condition. Costing at the declared
values alone missed that by **0.57x**, so the flight is sampled at the ends of the study's
own declared range and averaged, with the spread reported:

```
The flight was sampled at 3 points across the study's own range and averaged,
because a study that varies the geometry varies its own cost: here the dearest
point was 1.3x the cheapest.
```

The mean rather than the worst, because a study visits its whole range and pays the average
of it. Gated on the study declaring at least twenty evaluations: a sample is one solve and
one flight against an evaluation's one solve and *members* flights, so three samples cost
about one and a half evaluations — 7 percent of twenty, under one percent of the hundreds
a real optimization declares.

**A sample flies the whole flight at the real cell size**, and getting that wrong first is
the instructive part. Flying a *fraction* means scaling up, and the only length available to
scale against is the declared **maximum** flight time — a ceiling, not an expectation. The
nominal ion arrived inside the fraction and the extremes did not, so they were scaled by the
whole ceiling and the estimate came out **3.4x over**.

### What the memory figure counts

The peak **live set** of the build: what the solve holds reachable at its worst moment, which
is what has to fit. It is the solver's own statement (`SolveMemoryModel`, one named term per
array, in the same file as the reasons for the arrays), and a test measures real builds
against it. It was 48 bytes a node for every solve, from a comment listing three fields and
some restriction buffers, and nothing measured it.

| solve | bytes a node at peak | measured, Release, live set of the build |
| --- | --- | --- |
| volume, Galerkin hierarchy: any with metal in the box | 72.5 on a deep grid, 75.4 Astral at 1.12 M nodes; each with the billed cut arms | with the real cut arms, 70.9 to 71.0 against 71.0 on two slabs and 70.7 to 70.8 against 70.8 on a sphere, 36 k to 275 k nodes (129.5 stated, and 132.2 and 128.4 measured on the Astral, while forming the first coarse level took the whole fine operator) |
| volume, rediscretized hierarchy: a box with nothing in it | 48.8 on a deep grid; the largest instant of a cycle over the real levels, every memoized coarse mask and the bottom solve's scratch included - 46.5 with no coarse level | with each geometry's real cut arms, a sphere 45.0 against 45.0 deep, 42.50 against 42.50 with no coarse level, 44.87 against 44.71 one level deep, 43.87 against 43.87 on a thin grid two levels deep; 45.3 to 47.1 on the C-trap and segmented quadrupole against 48.8 to 48.9 billed (51.2 stated, and 47.8 to 48.7 measured, while first-tier code kept the V-cycle residual) |
| plane | 141.33: the 135.25 below, and every deeper coarse level's mask and cut links, kept for the solve | 141.51 on four rods at 66 k and 263 k, first-tier and fully optimized alike; before the coarse masks were kept, 135.3 on the quadrupole at 1.05 M to 16.8 M nodes and 135.4 to 135.7 on four rods at 66 k and 263 k, first-tier and fully optimized alike (143.25 stated, and 143.3 to 143.9 measured, while first-tier code kept the V-cycle residual) |
| each basis channel before the last | + 8 | 156.1 linear ion trap, two channels, against 158.4 |
| diffusive run, per density node and per species | 248: the densities 24, the coefficients 48, the face operator 176 | 247.89 to 248.11, drift tube, as a slope between 129 by 129 and 257 by 257 (263 stated until the run was read from inside) |
| the same, implicit scheme: what each step multiplies by, worked out once and kept | 288 | 287.76 to 288.35 |
| the same through a sequence whose phase ramps, re-assembling the operator every step | 248, and the map below | 250.93 to 252.34 against 252, in a bore |
| the map of which conductor owns each node, once, where a solved element has electrodes | + 4 | 251.87 to 252.13 on a drift tube in a bore, against 252 |
| a cycle-averaged well's cache, per species, where the run is driven | + 40 | 287.75 to 288.39 against 288 (56 while it held two points off the plane that nothing read) |
| each further species of a mixture | + 248 | 495.91 to 496.09 against 496 with two |
| each instant the density is recorded at (`--snapshots`) | + 8 | 279.88 to 280.12 against 280 with four |
| the same for a mixture walked through a timeline | + 8 a species, + 8 | counted from the code, not measured: every population is copied at the instant and held to the end of its phase, beside their sum |
| a trajectory model whose sequence enters a diffusive phase | the same terms, over its diffusive phases | 247.84 to 248.18 against 248 (a drift tube, a cloud of 64 converted) |
| mean-field self-field, once whatever the species count | 62, and 70 for a mixture | 61.0 to 61.5 on the tube and the bore at 129 by 129, 61.2 to 61.4 at 257 by 257; with two species 565.19 to 565.39 against 566 |

**The coarse levels are charged at their real size.** A grid coarsens by halving each axis's
interval count, which keeps one node more than half, so a first coarse level is more than an
eighth of the fine grid - 0.1334 of it on the Astral, whose 17-node axis becomes 9 - and a thin
axis makes it much more: 32769 by 5 by 5 coarsens to 16385 by 3 by 3, which is 0.18. The
statement charged an eighth, 240 bytes a node on the Galerkin hierarchy; charged at the real
size it is 241.8 on the Astral at 4 mm and 240.9 at 2 mm, against 241.3 and 240.9 measured, and
251.9 on that thin grid. The rediscretized sum runs over the levels the solve will actually
build, by the descent the solver itself takes, rather than over eighths all the way down. Those
figures are from before the cut links were stored over their cut arms; each is 90.5 lower now.

**The plane figure was 153.3, then 143.25, then 135.25, and is 141.33.** The last step is not
a correction: the coarse masks are now built once per grid size and kept for the solve, as the
volume path's are, which took a plane solve of the ion funnel from 1,041 to 787 ms (Release,
process start included, answers identical), so from the second V-cycle on every level below the
first coarse one holds its mask and cut links at the peak - a sixteenth, a sixty-fourth and so
on of the fine level's, a twelfth in all, 6.08 bytes a node. The rest of this paragraph is the
135.25 underneath. The plane's peak is the instant the
first coarse level replaces its cut links with a zeroed copy and holds both: the fine level's
mask, cut links and three fields, and a quarter of that level's mask, two copies of its cut
links and two fields. The first statement added every deeper level and that level's residual,
which do not exist at that instant. The live set was sampled every couple of milliseconds - a
timer tick of about 15 on Windows - and two builds' peaks were differenced, so a missed peak
read either way; it passed on a sixteen-core workstation and failed on both four-core CI
runners, where a Release build is fast enough to finish between samples. Sampled as densely as
the collections allow, a build whose samples see only the fine level - a loaded four-core CI
runner did - reads about 126.6, which is why the plane test's lower edge is 0.85 where the
volume tests' is 0.90.

**Every term of the diffusive statement is measured in the configuration that has it.** The
estimate works out what a run holds from the model - its scheme, its drives, its species, its
space charge, its conductors - and from how many instants it is told the run records
(`einzel estimate --snapshots <n>`; a run records none, a render at an instant one, an animation
one a frame). `--snapshots` on a model that steps no density in any phase is refused (`SCHEMA_INVALID` at `/args/--snapshots`, the flag being the mistake, and JSON under `--json` like every refusal of the flag), not billed for copies nothing makes; a study accepts any number that parses to none (`0`, `00`), which is what it records, and is refused one that parses to more or does not parse. The conductors' map is billed only where an electrode claims a node of the density grid, as the run keeps it. **A sequenced run is costed phase by phase**: a run not walked phase by phase spends its whole flight in its own mode, and one that is spends each phase in that phase's mode over that phase's duration - each trajectory phase piloted from the source through its own field (shifted to that phase's start, as the run does) and scaled to its own leg, the costs summed - the eight longest piloted and any others, or any whose pilot failed, charged at the dearest rate measured, per simulated second the pilot actually flew, over no less than a tenth of its phase - the density stepped over the time spent as a density - and the basis keeps both lines and states both spans. A study's evaluation is one whole run wherever a density is stepped. Its flights are what one evaluation makes: over a sequenced model, a figure read off the sequenced run (`transitTime`, `mobilityResolvingPower`; `radialSpread` refuses a sequenced model) flies the sequence's cloud - one packet under space charge - and any other figure flies its own ions outside the sequence. A pilot that cannot be measured through the coarsened field is flown again at the declared resolution before anything is refused - but only where that solve, one per basis channel of each element, is estimated within a second; a dearer one is not solved inside an estimate, and the basis says the trajectories were not measured and why. A pilot through a sequenced phase flies the leg the run flies, the phase's end less its start. An extension objective (`ext:`) is billed as the sequenced run when any figure its manifest declares reads it, found in the project `--project` names - as the study verbs take it - or the one around the study; a study naming an extension that project does not hold is refused, and `--project` on a model's estimate is refused by name. A figure that does not walk the sequence is billed its solves and its own flights through the whole instrument, launch to ceiling, not the density the run steps. Where no pilot could be flown - at the declared values or across a study's range - `trajectoryMeasured` is false, the basis says the trajectories are NOT MEASURED, and the gate refuses rather than pass a figure missing its flights. A phase starts where the one before it ended, never at its own end less its duration, which can round into the phase before. Each row above is a run in a child process read at two grids, and each term is
also read as the difference between the run with it and the run without, so that an array too
many in a 56-byte term is not hidden inside a 304-byte run.

**No memory test samples.** A build's live set can only rise at an allocation, so the
solvers and the density run allocate each per-node array through one allocator (`GridArrays`
in `Einzel.Core`: two public methods, a static read and a branch an array when nobody is
watching; watching it is internal to the tests and the harness) and the tests read
the live set there, on the build's own thread, after a forced full collection, in a child process
that does nothing else and is pinned fully optimized: `SolveMemoryTests` and
`FirstTierMemoryTests` for a solve, `DiffusiveMemoryTests` for a diffusive run and its
self-field, and `tools/memory-harness live` for any model by hand. The largest reading is the peak, with nothing to
miss: 43.88 against 43.87 on the thin grid, 135.41 against 135.25 on four rods at 263 k nodes,
147.2 against 147.2 on the slabs' Galerkin build at 275 k - in Debug as in Release. Each end of
the interval is also read from the build alone - its grid arrays followed by weak handles, and
what its own thread allocated outside them - so another thread allocating beside it moves
neither end, and an edge the interval still straddles fails as inconclusive rather than as a
finding. A collection is forced only where an upper bound on the live set could pass what has
already been read, which reads 32 of a plane build's 385 arrays and changes the least by nothing. The child runs
in a controlled environment with the collector pinned to workstation, non-concurrent, and reports
it; a grid array is charged what it occupies, header included. What the thread allocated between two readings without reporting it bounds how
much higher the peak can have been, and the upper edge is asserted on that bound, so a per-node
array allocated any other way fails as slack - and fails `GridArraySourceTests` first. That test
compiles the engine's sources and follows the size of every allocation back to where it comes
from: storage for bare numbers is refused unless its size is shown to be a count of things -
electrodes, drives, stages, channels - and storage for things only if its size is shown to be a
grid's. **In `Einzel.Fields`, `Einzel.Transport` and `Einzel.Io` by the whole rule**: between
them they allocate every array the size of a field's grid or a density's that a solve or a run
holds, an imported gas field included. **In `Einzel.Commands` by its first half only** - refused
where the size is shown to be a grid's - because what that assembly sizes at run time is mostly
counts that arrive from outside it (ions in a cloud, vertices of a mesh, instants on a command
line), which nothing in the code shows small. Its per-node arrays are a diffusive run's
conductor map and a field sampled for export, both through `GridArrays`, and the viewport's
rasters, which are two-dimensional arrays made for a picture after the run and are not part of
what a run holds. 438 allocations sized at run time are judged and four are listed: the volume
cull's three per-block candidate lists and one viewport raster.

**The diffusive figure was 263 and is 248, and reading it from inside found why.** The run's
arrays come to exactly 248 bytes a node - three densities, six coefficients, and a face operator
of four faces of four doubles, two flags and a name, with one outward rate - and the run holds
under 6 kB beside them. The 263 was a slope between two sampled readings, 248 and 259. What the
sampler was reading as held was garbage: `FaceCoefficients.Offsets` built a new four-entry array
each time it was read, and the stepping loop read it four times a node a step - **224 bytes a
node a step, 3.7 MB a step on a 129 by 129 grid, 501 MB over the 34 steps of a 257 by 257 run
that holds 16**. It was found because the measurement bounds what a run can hold between two of
its arrays by what its thread allocated there, and the bound came out at nine times the run.
The offsets are made once now, the step's ledger of what each surface took is the run's own and
reused, and the loop allocates nothing (CMP-1). The estimate bills 248, and 4 more for the map of
which conductor owns each node where a solved element has electrodes; it billed 263 for both.

**The step from 143.25 to 135.25 was what first-tier code held, and the explanation recorded
for it before was wrong.** The V-cycles kept each level's residual as a local of the frame that
recursed. Optimized code ends a local at its last use; first-tier code, which every method runs
as until it has been called often enough to be recompiled, keeps it to the end of the method.
So the first plane build in a process read 143.6 bytes a node and every later one 135.6. *This
section used to say* that the shipped templates read 143.3 to 143.9 and that "a build whose
samples all miss the copy reads about 135" - **superseded**: with call counting off, so nothing
is ever promoted, every build read 143.4, and fully optimized every build 135.4, so 135 was the
optimized build holding what it should and 143 was the held residual. The self-field held the
same array (130 KiB on its 129 by 129 grid) for as long as its Poisson solver had not been
promoted, which is how `SelfFieldMemoryTests` read 67.3 against 62 on a Windows CI runner and
61.4 everywhere else. The fine residual is now restricted in a frame of its own in both
solvers, every tier reads the optimized figure, and `FirstTierMemoryTests` holds that by
measuring a solve in a child process with promotion switched off.

**The rediscretized volume is worked out instant by instant.** It said 51.2 - the deepest point
of a cycle with every level's residual held, true of first-tier code only - and then 48.6, the
fine restriction with one coarse mask. Derived from what is alive at each instant it is 48.8 on
a deep grid: the coarsener memoizes every coarse mask for the whole solve, so from the second
cycle on all of them are live at the fine restriction (0.16 bytes a node on a deep grid, 0.25
on an 8193 by 9 by 9 one, which measures 43.88 against 43.87 with them and would read 0.25 over
without). And a solve that builds no coarse level relaxes the fine grid itself with a scratch
residual over it, 46.5 bytes a node where 38.5 was billed - an under-bill of 17 percent on any
rediscretized solve too small to coarsen.

**A diffusive mixture is charged once per species.** Every species has its own walker - its
density, next step and seed, its coefficients, its face operator and, cycle-averaged, its well
- and measured on a 513 by 129 grid one species held 248.5 bytes a node and each species added
247.6 and then 248.3. It was charged once whatever the count. **And the comparison with this
machine is made whatever holds the peak**: it was the tail of the solved-field explanation, so a
diffusive run through analytic fields, with no solve, was never compared at all.

**The fields the old comment listed are 24 of the 72.5.** On the Galerkin hierarchy the peak
is in a cycle: the conductor mask (9), the cut links (5.5, below), the potential, right-hand
side and residual (24), the coarse levels (30.9) and what a cycle holds on them (3.1). It was
129.5, while the first coarse level was being formed from the whole of the fine operator (64).
A few planes of that are held now, 56 bytes for each node of at most eleven of them, which is
the peak only on a mesh with few planes along z. **The Astral at a 1 mm cell was billed 3.1 GiB,
measured to need 15.3, needed 9.5 once the cut links were sparse, and is billed 4.7 now.** A plane solve was short for the same reason, by a factor
of three: its mask and four cut-link arms were not in the 48 either. The one plane geometry measured well
under its statement is the mirror pair, whose boards are edge profiles with no cut cells - 73
bytes a node at its shipped 17 k nodes, over-billed in the safe direction.

**Which hierarchy is asked of the solver**, by `PoissonSolver3D.UsesGalerkin` - the same
function the solve calls, on what the geometry declares rather than on a rasterized mask. It
cannot know whether an electrode meets the mesh without rasterizing, so it assumes one
does; a geometry whose every conductor misses the mesh altogether can be billed the Galerkin 72.5
where it will use 49. That is the safe direction.

**The cut links are stored over the cut arms alone.** They were the largest single term when
first measured: a fraction and a potential for each of six arms of every node, 96 bytes a node,
allocated whatever was cut - and 3.6 percent of arms are cut on the Astral at 4 mm, 1.0 on the
C-trap. A node now carries a byte naming its cut arms, every eight nodes share an `int`
counting the cut arms before them, and the fractions and potentials are packed in node order:
**1.5 bytes a node and 16 a cut arm**, 5.0 a node on the Astral and 2.4 to 3.2 on the other
shipped volume templates. The Galerkin peak fell from 240 to 149.5 with that (72.5 now) and the rediscretized one from
141.7 to 51.2.

*How many arms are cut is a property of the geometry, and the statement does not rasterize*, so
it bills an allowance: a quarter of a cut arm a node, 4 bytes, against the densest shipped
template's 0.217 (the Astral at its shipped mesh, and the compact Astral, which is the same
mesh scaled; the linear ion trap 0.106, the segmented quadrupole 0.077, the C-trap 0.058). `CutArmAllowanceTests` measures every shipped volume
template against it. The density falls as the mesh refines - cut arms lie on surfaces, so they
go as one over the cell size squared while nodes go as one over its cube - so the allowance is
tightest where a solve is smallest and over-bills a fine mesh. A geometry denser than a quarter
of a cut arm a node is under-billed by 16 bytes for each one past it, and that is the one way
this statement can now run under.

*The design question was the read, not the saving.* The smoother asks about every arm of every
free node on every sweep, and almost none are cut, so the uncut case is one byte read for all six
arms; a cut arm costs a rank (the block's count and a population count over its eight bytes) and
two reads. It made the smoother **faster**, because a sweep no longer streams 96 bytes a node it
does not need: 34 to 36 million node-sweeps a second became 43 to 44 on the Astral at 4 mm, and
30 to 32 became 42 to 43 on the C-trap, Release, old and new binaries alternated. **Every solve
is bit-identical**: the same SHA-256 over every node's potential, the same cycles, sweeps and
residual bits, on all seven channels of the six shipped volume models.

*And for a while it was slower, which an outside measurement found.* A whole solve of a four-rod
quadrupole at 1.09 M nodes ran 10 to 12 percent longer than on `main`. The bytes were not the
cause: the packed read made the per-arm helper `Arm` bigger, and the profile-guided tier of the
JIT stopped inlining it, leaving six calls of thirteen arguments in the loop for every free node
where `main`'s smoother had none. Fully optimized from the first call the branch was the faster
one (58 to 62 ms a sweep against 80 to 91); warmed up, as a solve runs, it was 51 against 37.
`Arm` is now inlined by instruction and everything about a cut arm is behind a call that never
is, so the common case is one bit test and a neighbor read: **29 ms a sweep against `main`'s 37
to 38 on that quadrupole, and 24 to 25 against 36 to 37 on the linear ion trap** at the same
node count, minimum over eighty warm sweeps, bit-identical to `main` on both channels of both.
Whole builds by process CPU time, best of three: 8.4 to 9.0 s against 8.9 to 9.8 on the
quadrupole, 12.6 to 15.1 against 17.0 to 22.2 on the trap. Which of two careful timings to
believe turned on a variable neither controlled - the inliner - and a timing of the smoother
alone has to run at the tier a solve runs at; `docs/lessons.md`.

**Channels are solved one at a time**, each keeping only its potential, so a driven geometry
costs one working set plus 8 bytes a node for each channel before the last. That was not true
before this was measured. The linear ion trap held **353.7** bytes a node for two channels:
the channel loop kept every finished channel's mask in the record it returned, to report two
integers. Removing that took it to **344.7**, and a temporary still held the previous channel's
cut links, because a method run once executes as first-tier JIT code, which keeps every
temporary reachable until its slot is reused. A loop body with a frame of its own took it to
**248.7**. Both are in `docs/lessons.md`.

**A volume channel also keeps its continuation beside metal**, which the interpolant reads
in place of the nodes inside conductors (`docs/numerics.md`): under a byte a node of
bookkeeping, eight bytes for each node inside the metal that a cell with a free corner reads,
and the solve's cut links where a conductor is thin enough for a node to have two sides. The
statement bills 8.7 bytes a node for it, so a volume channel before the last is billed 16.7
where a plane channel is billed 8; the shipped volume templates keep 1.8 to 6.6
(`CutArmAllowanceTests`, by enumeration), and two slabs in a box keep 1.2.

**Elements are built in document order and each keeps its potentials**, so the model's peak is
the largest of what every earlier element retains plus what the next one holds while solving.
The shipped Astral solves two mirror cross-sections before its volume, which adds their
potentials to the volume's peak.

**A study holds one evaluation for every evaluation in flight.** A scan runs its points and a
tolerance sweep its draws - then its attribution, two evaluations per channel inside one
iteration - in parallel, up to `maxParallelism` or one per processor, and every evaluation in
flight compiles its own model and solves its own field. They start together, so their solves
overlap: the study's peak is one evaluation's times how many are in flight, capped by the work
(a five-point scan on sixteen cores holds five) and, for a sweep, the wider of its two phases.
An optimization and a boundary search evaluate one point at a time. `estimate` on a study
multiplied the time by the evaluation count and **left the memory at one evaluation's**, so a
scan running sixteen points at once was billed for one; it now reports `inFlight` and
`memoryMiBPerEvaluation` beside the product, says so on the basis line, and compares the
product with this machine. The comment beside the parallel loop said a 34 M-node volume was
1.6 GiB an evaluation and sixteen were 26 GiB - 34 M nodes at the old 48 bytes a node, a figure
restated from a constant and left behind when the constant was found five times low. It now
points at the estimate instead of quoting a number.

*How many are in flight is asked of the drivers, not restated.* `ParameterScan.InFlight` and
`ToleranceStudy.InFlight` sit beside the parallel loops they describe and read the same
`Parallelism.Degree` those loops run at, so the estimate and the run cannot disagree about what
runs together. `StudyInFlightTests` still runs both drivers on the study's own document with an
evaluator that counts how many calls are inside it at once, and the counts match: 2, 3 and one
per processor for three scans, 2 and 3 for two sweeps. It runs at a `maxParallelism` of 2,
because at 4 a driver ignoring the setting runs one per processor and is indistinguishable on a
four-core CI runner - the first version used 4 and caught that only on a sixteen-thread machine.

*And each evaluation is billed at the dearest point of the study's range.* A study that varies
the mesh varies what an evaluation holds, and the flight was already sampled at the ends of the
range while the memory was taken at the declared values. The memory statements are arithmetic on
the declaration, so every end is costed whatever the study's length, and the largest is taken
rather than the mean because it has to fit at every point. **Even an innocent scan crosses a mesh
boundary**: the shipped mirror pair's solve runs to half the separation, and a scan from 700 to
800 mm takes it past a power of two at 780 - the 800 mm end holds 4.6 MiB against 2.3 at
the declared 767. Each end is taken alone, not in combination, as the flight is.

**A self-field is charged once, and a run of one step does not see most of it.** Mean-field
space charge keeps its potential, the density it was last solved for and a Dirichlet mask of a
flag and a value - 25 bytes a node for the whole run - and solves a plane Poisson problem each
time the density moves enough. The first solve is done before the stepping loop, when the step's
own arrays do not exist yet, and a one-step measurement reads only the 25. Every later refresh
solves on top of the step, and over a flight long enough to refresh the self-field adds
**61.3 to 61.4 bytes a node, flat from 66 k to 1.05 M nodes**. A mixture solves one field for its
summed charge, so it is charged once, plus that sum's own array: 69.3 to 69.4 with two species.
It was not billed at all - the diffusive figure's own remarks said "a mean-field solve adds its
own grids". `DiffusiveMemoryTests` measures it through a real run at 0.90 to 1.02 of the
statement, as the difference between the same run with the self-field and without - 61.0 to 61.5
on a Cartesian tube and on a cylindrical bore whose grounded wall lies inside the density grid, so
the self-field's mask fixes every absorbing node, at 129 by 129, and 61.2 to 61.4 at 257 by 257 -
asserting that the self-field was solved inside the loop at least once. It is read at each array
the run allocates, in a child process; it used to be sampled from a second thread, five times
after two warm-up runs, and outvoted. **A Debug build is held to the same band**: it held one
array more (68.7 to 70.1) and was allowed it, and that array was the V-cycle's residual - with
the residual in a frame of its own, Debug reads what Release reads.

**What a run shows is higher, and depends on the machine.** The collector frees a large array
lazily when memory is plentiful: the Astral at 4 mm reached 390 bytes a node of heap against a
live 242. It gives that back when it has to - under a hard heap limit the same build completed
at 279 MiB and ran out at 275, against a live peak of 259 - so the live set plus a few percent
is the floor, and the basis line says the working set runs higher. **The figure to expect is
printed beside the peak**, `process  up to ...`, and is `processMemoryMiB` in the JSON: 75 MiB
for the program and twice the peak, which no run of a shipped template passed, nor five meshed
finer to 4.2 GiB (`ion-processor-3d`: 304 MiB has to fit, up to 683 may be used, 567 was). It is
the figure for the process that is asked. The window does not have the collector conserve
memory, which would pause it, and there it is 3.5 times. When the peak is more than
half of what this process may use, the basis says what share it is, and that it will not fit
if it is over.

*How much higher, measured from outside the suite.* `tools/memory-harness` runs the same solve
twice in fresh processes, once for each quantity, because sampling the live set forces the
collections that keep the working set down. Re-measured once the V-cycle's fine residual had a
frame of its own, unconstrained, the working set is **2.2 to 2.3x the live set on a plane**
(135.3 live, 295 to 309 working at 1 to 17 M nodes; it read 143.3 live before),
**2.4 to 4.5x on the shipped volumes**, the ratio growing with size on the rediscretized ones (the
C-trap 2.5x at 0.14 M nodes and 4.0x at 1.08 M, the segmented quadrupole 2.4x and 4.5x), and
**1.03 to 1.13x for a diffusive step**, which is nearly all live data. The same runs agree with
the estimate's live figures to a tenth of a byte a node on the plane and within eight percent
over on the volumes, which is the cut-arm allowance those geometries do not use. That is what a task manager shows on a machine with memory to spare, not what the run needs;
pooling the V-cycle's buffers would close most of the gap.

**The 64,000,000-node limit, reconsidered once the true cost was known.** `main`'s
`ScalarField3D` refuses a grid past 64 M nodes as "about half a gigabyte per field and three
fields to a solve", which is 1.5 GB; `fix/grid-too-large-is-a-refusal`, pending when this was
measured and since merged (#48), moved the same number into `VolumeMesh.MaximumNodes` and
refuses it at validation, calling it a judgment resting on the fields alone. At 240 bytes a
node a 64 M-node volume solve held **14.3 GiB** live, ten times what the message says; with the
cut links stored over their cut arms it held **8.9 GiB** on the Galerkin hierarchy, still six
times, and with the fine operator taken a few planes at a time it holds **4.3**.

*Conclusion: as a memory limit it is the wrong kind of rule.* Memory is a property of the
machine, and validation is a property of the document - a model that validates on one machine
must validate on every machine. 4.3 GiB fits on a 16 GB laptop, and larger machines hold more,
so no single node count is right for both. What the *code*
cannot hold is much further out: the Galerkin hierarchy's first level is a `double[]` of
twenty-seven entries for an eighth of the nodes, which holds at most 2,147,483,591 elements and
stops at about **636 M nodes**, 9.9x the limit (358 M while the fine operator was stored, six
entries a node). The cut links stopped there too until they
were stored over their cut arms; the rediscretized hierarchy now runs to an array's two billion
nodes. The recommendation for when that branch lands is to refuse at validation only what
the code cannot index, and leave memory to the estimate, which now states the live peak and
compares it with what this machine offers. Keeping 64 M is defensible as a judgment - "about
4 GiB" - but it should say that rather than quote three fields. The
Astral at 1 mm is 68.3 M nodes, 6.7 percent over, and needs 4.7 GiB (8.3 while the fine operator
was stored, 15.3 while the cut links stored every arm). Not changed when this
was measured, because the limit then lived on an unmerged branch; that branch has landed, and
restating the limit is item 10 of SPEC.md's "What to do next".

### What it excludes, stated on every estimate

**Process start**, and just-in-time compilation but for the solver's, which is billed once — a fixed cost, negligible for a
multi-day study and not for a two-second one. Before the solver's was billed: on the separation scan, **23.1 s estimated against
30.3 s of wall clock (0.76x)**, of which about 5 s is process start, so **0.89x of the
computation itself**. Run-to-run spread is 1 percent.

`--no-calibrate` skips both pilots and quotes documented constants instead, which keeps
PERF-8's 500 ms cold-start budget reachable on a volume geometry. It says so in the basis
line: an uncalibrated estimate must not look like a measured one.
