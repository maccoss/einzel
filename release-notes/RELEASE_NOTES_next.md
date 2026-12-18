# Einzel v26.2.0 release notes

Draft. Append as things land; this file is renamed at release time, so a planned patch can
become a feature release without being renamed twice.

## New Features

- **`compact-astral-3d`**: the published Astral analyzer at one fifth of its size, as a whole
  three-dimensional instrument - both converging mirrors, the foil, the drift and its reversal.
  Every published length is kept beside one `scale` parameter that multiplies it, so it is
  exactly similar to `astral-3d` rather than approximately: its flight time is the full-size
  one times the scale to 1.6e-8. `planar-mirror-pair` and `astral-mirror` are now described as
  the cross-section studies they are.
- **A warning when a solve's mesh samples a face two conductors share** (`mesh.node-on-shared-face`).
  Conductors at different potentials may share a face, but if a mesh node, or the point where a
  stencil arm first meets metal, lies exactly on it, which potential it takes is decided by
  rounding - and no refinement study can see it, because every power-of-two mesh keeps the face
  on a node. The warning names the count, one example and the fix (move the solve domain a tenth
  of a cell), and reaches `einzel run`, `einzel preview`, every figure and `einzel solve`. No
  shipped template or example puts a node on a face two of its electrodes share.
- **The same warning when a conductor meets a grounded face of the domain.** A grounded face is a
  conductor at zero volts, and a node on it that lies on another conductor's surface holds that
  conductor's potential or zero according to rounding: the solve does not see it, but the field
  within about a cell of the contact moves by a fifth of the applied potential, and a conductor
  lying outside the domain against the face is in the solve only by the coin. **Seventeen shipped
  models now carry it** - ring stacks run out to the outer wall, the einzel lens, the Paul trap,
  the Kingdon trap and the two mirror cross-sections - and their figures are marked qualified.
  Fifteen are measured harmless: every figure is identical either side of the coin. In the two
  mirrors, `planar-mirror-pair` and `astral-mirror`, the end cap is a plate with no thickness
  lying in the grounded edge and is in the solve only because two expressions agree exactly; the
  shipped arithmetic lands on the side with a cap.
- **A solve whose potential leaves the range of what was applied says so**
  (`field.outside-applied-range`). A potential with no charge in it cannot be higher or lower
  anywhere than the highest and lowest potentials applied to it, and both field solvers now
  check that at every mesh node when a solve ends. A solve that diverged or converged on the
  wrong problem - 486 V in a box whose electrodes hold 100, in the case this project once
  measured - used to be reported as converged; it now carries a validity violation that cannot
  be suppressed, on `einzel solve`, `run`, `preview`, every figure and every study.
  A solve whose document asked for a loose tolerance is allowed an overshoot of the order of
  the residual it stopped at, so a quick look is not reported as a broken solve.
  `einzel solve` exits 4 on it and its `--json` gains `withinAppliedRange`; `einzel export`
  refuses to write such a field, per channel or `--composite`, and `einzel test` refuses with the code named. No shipped template
  or example trips it. Space-charge solves, which have charge in them, are exempt.
- **`einzel solve` reports warnings**, in `--json` and on stderr. It reported residuals and node
  counts and nothing else.
- **`einzel render still`** draws a model's shaded 3D view to a PNG, headlessly - the same
  picture the interactive viewport shows, from the same composition and camera. Named views
  (`--view iso|side|top|front`), pixel sizes (`--width-px`, `--height-px`), `--see-through`.
  The PNG carries the engine version, the model's hash and every warning in its text chunks,
  and a validity violation hatches the bottom of the picture.
- **`einzel export` carries a solve's warnings** into each field file's header and into its
  `--json` output, and prints them on stderr.
- **Volume solves hold far less memory, and smooth faster.** Where a conductor's surface
  crosses between two mesh nodes, the solve records how far along and at what potential - a
  cut link. These were stored for all six arms of every node, 96 bytes a node, although about
  4 percent of arms are cut; they are now stored for the cut arms alone, 1.5 bytes a node and
  16 a cut arm. A volume solve's peak falls from about 240 bytes a node to 150 on the Galerkin
  multigrid hierarchy and from 142 to 51 on the rediscretized one, so `astral-3d` at a 1 mm
  cell needs 9.5 GiB where it needed 15.3. The smoother runs 1.2 to 1.5 times faster on the three
  shipped volume templates timed, and every solve gives the same potentials to the last bit.
  `einzel estimate` bills a quarter of a cut arm a node, above every shipped template; a
  geometry with more cut arms than that is under-billed by 16 bytes for each one past it.
- **A scale in every 3D picture.** Stills and the cross-platform viewport carry a ruler in
  whichever corner the instrument covers least: one arm along each model axis, all the same
  round length (`10 mm`, `500 µm`),
  foreshortened exactly as the instrument is, so it stays true in the angled view; in a
  straight-on view it is an L-shaped scale bar. `--no-scale` leaves it out of a still, whose
  `--json` result reports the arm length and the corner. A picture too small to hold the ruler
  gets none.
- **The cross-platform shell edits a model.** `einzel-shell` on Windows, Linux and macOS
  was a viewer: its parameter list could not be changed. Each free parameter is now a box -
  Enter or leaving the box applies it, Escape puts it back - and a derived one shows its
  expression and what that comes to. An edit is recorded in the session journal under your
  name and redraws the viewport; a value outside its declared bounds still applies, with the
  complaint shown in red under the tree and the last picture kept until the model validates
  again; **Undo last edit** reverses it. A new Journal tab lists what has happened, by whom,
  and every action as the `einzel` command that would repeat it, ready to copy. A watched run
  is recorded there too.
- **The cross-platform shell has every panel the Windows one has.** Results by accuracy
  class, the regime along the path, the sequence timeline, the project's models and their
  state, and the extensions with their licenses are tabs beside the journal. **Run** and
  **Inspect** work in the background, so the window keeps answering during a long run. The
  viewport turns, moves and zooms with the mouse: drag to turn, right-drag or Shift-drag to
  move, the wheel to zoom toward the cursor, and double-click or **Fit** to fit it again. The
  named views still fit exactly.
- **There is one shell now, and it runs everywhere.** The Windows-only shell has been
  removed. Everything it did the cross-platform one does, and `einzel-shell` is published for
  Windows and Linux alike. If you were running the Windows build, the replacement opens the
  same models, writes the same journal and has views the old one did not - a scale ruler in
  the viewport, undo on the model tree, and panels that keep answering while a run is going.
- **Stop a watched run.** A watch is the one thing in the window measured in minutes, and
  until now the only ways out were to wait or to close the application. **Stop** ends it after
  the current step and **keeps the packet on screen**, because that is where the run had got
  to and is the reason you pressed it; the status line says the run is partial rather than the
  picture being taken away to say so. A full run and a regime walk cannot be stopped part
  way - their command objects take no cancellation - so the button is the watch's alone.
- **A legend under the viewport, saying what the colors mean.** Trajectories are colored by
  energy and the field by potential, with the ends and their units written out. The potential
  scale is symmetric about ground rather than stretched across what happens to be in the
  picture, so a grounded electrode is always the neutral color. Rows appear only where they
  mean something: a model that computes a density has no energy scale, and a geometry entirely
  at ground has no legend at all.
- **`einzel run --progress <seconds>`** reports where a long run has got to on the diagnostic
  stream, thirty seconds by default, and leaves `results/<name>.progress.json` behind. The
  checkpoint is removed when the run writes its answer, so finding one means the run did not
  finish. Reporting is asserted not to change the answer.
- **`einzel report`** renders a project's runs as one self-contained page, with `--json`
  carrying the same account. It reads a checkpoint, so an interrupted run is reported with the
  phases that completed rather than as a run that stored nothing.
- **Imported gas files and study files are recorded in run manifests.** `verify` detects
  changed, missing or retargeted inputs and no longer certifies legacy manifests that did not
  record them.
- **Collisions and direct or particle-in-cell space charge apply during the trajectory legs of
  mixed-mode sequences.** Conductor detection is preserved through time shifts, collision
  diagnostics propagate, and empty packets no longer reseed or crash the printer.
- **`--vtu` on a sequenced run writes the density** it ended with, where it ended in the
  diffusive description, with the run's caveats and their severities in the file's own header.
- **A volume solve's conductor mask is built by asking each electrode only about the nodes and
  links its bounding box reaches.** Every electrode used to be tested against every node and
  link, about half a billion closed-form entry tests per mask on `astral-3d`'s ion-foil solve
  (1.1 million nodes, 86 electrodes). In Release that mask takes 0.15 s where it took 10.3 s,
  and `einzel solve` on the template takes 11.0 s where it took 20.6 s, with every reported
  figure unchanged. The mask is bit-identical to the unculled one on every shipped volume
  template and the corpus's 3-D example, at the shipped mesh and at every coarse level; the
  test suite repeats that comparison on every change, except that `linear-ion-trap-3d` is
  compared at twice its shipped cell there, because its unculled reference alone took over
  two and a half minutes on the Windows CI runner.
- **Diffusion coefficient and face-operator buffers are reused**, separately per species. A
  513 x 65 rebuild allocates about 3.4 kB instead of 7.47 MB in a warmed probe; operator
  values are bit-identical. An allocation reduction, not a claimed end-to-end speedup.
- **A Windows installer.** Each release now carries `MacCossLab.Einzel-stable-Setup.exe`, built by
  Velopack as LabOps is: a per-user install with no administrator rights and the .NET runtime
  included, into `%LocalAppData%\MacCossLab.Einzel\current`, with Start menu and desktop shortcuts to
  the window and `einzel` added to your user PATH (removed again on uninstall, with every other PATH
  entry left as it was). It is not code-signed yet, so SmartScreen warns on first run (More info,
  Run anyway). An installed window checks GitHub once when it starts and, if a newer release exists,
  shows a bar offering **Download and restart**, **Download only**, **Skip this version** and **Not
  now**; nothing is downloaded until one is pressed, a restart is refused while a run is in progress,
  and there is no periodic re-check, so an agent running `einzel` sees one version throughout. The
  command line, the MCP server, the portable archives and a source build never check. See
  `docs/install.md`.
- **`einzel render surface`** draws the potential over a plane as a height - SIMION's
  potential-energy view - to a PNG with its color scale on the picture: conductors are flat
  plateaus at their potential, a trap's well is a valley. `--cycle-mean` shows a driven field's
  cycle average rather than one instant, `--height energy` the potential energy of the model's
  ion, and `--csv` writes the numbers. `--cycle-mean` is refused for a field with no drive to
  average over, the vertical scale is left off (and reported absent) in the top view and in a
  picture too small for its labels, and conductors of one name in two field elements are separate
  plateaus. The picture is a rotation of the model (the top view of `xy` has x right and y up, as
  a section does), a plane whose range is rounding noise is drawn flat and says so, and the CSV is
  reported beside the picture. Coordinate planes at an offset only, and not yet a view in the
  window. See `docs/rendering.md`.
- **A flag that takes a value and is given none is refused**, naming the flag, by `render
  surface`, `render still`, `probe` and `export`. `--at-us --cycle-mean` or `--csv --json` used to
  drop the flag and exit 0.
- **A switch no longer swallows the argument after it**, in every verb: `einzel run --json
  model.json` and `render surface --cycle-mean model.json` used to read the model as the switch's
  value.
- **Every verb refuses a malformed command line before doing anything**, naming what is wrong: a
  flag the verb does not read (`unknown flag --no-scales for render surface`), a flag that takes a
  value and was given none (`--out --json`), and an argument the verb does not
  take (`--no-trajectory out.svg`, `validate a.json b.json`). Under `--json` the refusal is JSON on
  stdout as well. These used to be accepted and ignored, exit 0. `--help` and `--json` behave
  exactly as before on every verb, and every flag a verb documents is unchanged. **What changes:**
  a flag a verb never read is now an error - `--dry-run` on `validate`, `project`, `estimate`,
  `solve`, `run`, `preview`, `test`, `verify`, `compare`, `schema`, `templates`, `examples` and
  `doctor`; `--project` on `init`, `new`, `validate`, `outline`, `estimate`, `solve`, `probe`,
  `preview`, `compare`, `schema`, `templates`, `examples` and `agents`; and any other flag a verb
  does not read. `docs/cli.md` lists each verb's flags. A bare `--progress` is still the default
  interval; every other flag that takes a value was read as though absent when given bare, and is
  now refused.
- **A flag's value is checked where it is typed, on every verb.** `render animation --fps 30fps`,
  `--width-mm wide` and `compare --ions many` were internal errors, exit 6; they are exit 1 naming
  the flag. A whole-number flag is digits alone within its range (`--width-px +64`, `--samples
  2.5` and `--equipotentials -3` are refused). A flag that names one of a few words refuses any
  other, where it used to fall back silently: `--format pfd` drew an SVG, `ext register --kind
  objectiv` registered an objective, `init --vcs hg` made no repository. `--height` takes
  `potential` or `energy` only. `ext test --input` given a file that is not JSON is exit 1, not
  6. Every such refusal is located at `/args/--flag` and is JSON on stdout under `--json`.
- **`render surface` draws each conductor at what it holds**, not at what the summed field reads
  inside it, and says so where the two disagree (`render.plateau-disagrees`); a long thin box is
  sampled across its width, `--samples NxM` sets both counts, `--out` and `--csv` may not be one
  file, and a negative or unplaceably late `--at-us` is refused (also by `probe` and `render
  section`).
- **`render surface` on a reflected solve stops a conductor at its image.** A conductor declared
  running past the mirror plane is metal only up to the plane and in its reflection; the part
  beyond was drawn as a plateau and `probe` called it inside-conductor. The instant on a driven
  field's picture is written finely enough to tell phases apart (`t=100.25 µs`, where both it and
  `t=100 µs` were captioned alike), and the scale no longer stands on the surface's edge in
  `--view front`.
- **`render surface` states the range its conductors hold.** `lowest`, `highest`, the height
  scale and the scale bar no longer follow interpolant overshoot, which changed with `--samples`
  (the shipped einzel lens read -25, -32 or -14.8 V for its 0 V floor); the raw extremes are
  `sampledLowest` and `sampledHighest`, the conductors' range `appliedLowest` and
  `appliedHighest`, and `render.interpolant-overshoot` says how far past and where. Ground is
  always labeled on the bar. `--relief` is at most 10 and is refused together with an explicit
  scale; a scale that makes the heights infinite is refused where it drew a picture.
- **A reflected solve is no longer doubled on its mirror plane.** A point exactly on the plane
  of a `reflectAboutX` solve read twice the potential and twice the field along the plane, in a
  run as in `probe`; either side of it was right. A flight is unchanged unless a step lands
  exactly on the plane.
- **`render surface` is drawn no further than its scale**: heights and colors are held to the
  range the conductors hold, as the bar already was; the CSV keeps the raw samples.
- **Under `--json` every refusal is JSON on stdout**, whichever layer raised it. `ext` and
  `agents` flags are checked per sub-verb (`ext list --kind y` is refused). A destination that is
  the model itself, or another destination, is refused; a failed write restores the file that
  was there.
- **`einzel run --progress ./models/r.json`** reads the path as the model, not the interval.
  `einzel run --dry-run` is refused (it was ignored, and the model ran), pointing at `einzel
  preview` and `einzel estimate`.
- **A bare `--progress` takes the next word as its interval only if the whole word is a number**:
  `einzel run --progress 2026-lens.json` runs that model at the default interval, `--progress 5`
  is still five seconds, and `einzel run m.json --progress often` is refused for the stray 'often'
  (write `--progress=often` to have the interval itself refused by name). `--progress 1e400` is
  refused as an interval rather than opened as a model, and a word read as a model after a bare
  `--progress` (`einzel run --progress 5s`) is named in the refusal. A negative `--progress` is
  refused (only `--progress 0` turns reporting off), and a surface label or caption never writes a
  nonzero value as 0, nor a narrow scale near a large value as "1.23e+3"; the labels on one scale
  share one notation. An empty argument (`einzel run ""`) is refused rather than exiting 6. An empty value after `=`
  (`--out=`) is refused at the flag rather than exiting 6; `einzel render --dry-run m.json` is held
  to the section's flags, so a typo there is refused rather than ignored; and an unknown `ext`,
  `agents` or `render` sub-verb is refused naming the known ones. Every flag error is located at `/args/--flag`,
  whichever verb raised it (`probe` and `render section` had their own pointers). The probe's
  `--csv` quotes a conductor name holding a comma or a quote. `einzel export` of several solved
  elements holds one element's solve at a time.
- **A reflected solve's metal is where its field is, on both sides of the mirror**: an electrode
  declared past the plane no longer stops ions in the image's half. A surface's bound on what the
  field can be is taken at each node.
- **Under `--json` every failure is a JSON document on stdout** - a missing model and an internal
  error included - and `--json=true` counts. A word that follows a bare `--progress` and is not a
  number is refused at `--progress` whenever there is a positional too many, whatever the order.
- **`--box-mm` whose corners are finite but whose width is not** (`-1e308,0,1e308,1`) is
  refused at the flag. Two CLI calls running in one process no longer share the "has written"
  flag that decides whether a refusal is written as JSON.
- **A reflected solve whose mirror plane lies inside its own box is symmetric about it**: the
  half and its image overlap there and are summed on both sides, where only the half answered
  below the plane. The image's conductors stop ions only where its field answers. An animation
  is written whole or not at all, and two conductors whose surface labels would read alike are
  two plateaus.
- **A point in a conductor's declared shape past the edge of its solve is `outside-domain`**, with
  a note naming the shape, even where another element covers it; it was `ok` there. This changes
  `probe` rows, the `probe.outside-domain` count of `export --composite`, and where `render surface`
  counts outside points.
- **A reflected solve is counted once on its mirror plane to the last bit**: one ulp below a
  power-of-two plane the image's reflected coordinate rounded back onto the plane and the sum
  doubled there. The plane and the declared side are the declared half's, the other side the
  image's, judged on the point itself.
- **A field made of parts lands on each part's surfaces separately.** A crossing is any part's
  discontinuity changing sign, so two surfaces at one place - two abutting solve domains, the two
  halves of a reflection meeting at their plane - are one landing, where combined into one sign
  they canceled and the ion crossed a real jump with no landing. Every shipped model's flight is
  unchanged to the last digit. This holds through every field that wraps another - a driven or
  sequenced solve, a bounded analytic element - and a bounded element's own plane (a half-space
  inside its region) is now landed on even where a face of the region is nearer than it. Magnets
  are tracked the same way: the shared face of two abutting hard-edge magnets is landed on, where
  their combined sign canceled. An element's own surface crossed in the same step that leaves its
  region is landed on before the region's face, whichever side of the surface the ion started on. Each
  half of a reflected solve declares its surfaces only on its own side of the plane, so an ion is no
  longer landed on the mirror of a surface the half it is in does not have. A sequence phase that
  moves an analytic element's region or a half-space's plane is refused at validation, naming the
  element and the phase: a phase may change what an element holds, not where it is.
- **A reflected solve's mirror plane is a surface the integrator lands on unless its edge is a
  mirror**: a grounded (Dirichlet) edge or face on the plane makes the plane a surface of its own,
  carried by the declared half, wherever an ion crosses it - over the box, where the field jumps,
  and beyond it, where it costs a landing and nothing more. Apart from the plane, a reflected
  solve declares exactly the mirror image of what its declared side declares. Decided by the plane edge's own condition
  alone, when the solve is built: a volume solve gets it on a grounded face, and so does a
  cross-section whatever its `boundaryIsDiscontinuous`, which speaks for its far edges. **A
  reflected cross-section with a grounded plane edge now lands on the plane, and its flights may
  move in their last digits.** A Neumann edge, or a box stopping short of the plane by more than a
  rounding, gets none; both shipped reflected templates have a Neumann edge, and their flights are
  unchanged. A reflected cross-section declaring its edges keeps both top edges as surfaces, which
  it lost at the rim before.
- **A cross-section both tilted and reflected runs** again: every command reading one exited 6 with
  an invalid cast while turning its conductors.
- **A CSV text cell beginning with `=`, `+`, `-`, `@`, a tab or a carriage return** - a conductor's
  name in `probe --csv` or `render surface --csv` - is written as `"'=..."`, so a spreadsheet shows
  it as text rather than running it, as OWASP's guidance on CSV injection has it. Numbers are never
  altered, and `--json` carries every name exactly. A warning running over several lines stays all
  comments in `probe --csv`, as it already did in `render surface --csv`.
- **The window draws its layers in the order a still does**: opaque, then depth-biased, then
  translucent, by one rule.
- **The note that a word after a bare `--progress` may have been its value** is given for a unit
  after a number in any case (`2.MS`, `5.MM`), and not for a word naming something on disk or a
  name with a unit-like extension (`trap.ps`, `fit.m`).
- **A destination reached through a linked folder is the file it is**: an input there is refused
  as that input, where only a link that was the file itself was followed before. A destination
  reached through a loop of links, or below a folder that cannot be read, is refused at its flag
  rather than ending the command as an internal error; a destination named like an input that
  cannot be followed is refused, since it may be that input; and a set of files whose link was
  pointed elsewhere while they were made is refused at the commit, with nothing placed.
- **Files are replaced in one rename**, written through a symbolic link, and a read-only
  destination is refused; every destination - including the render spec a figure was drawn from -
  is checked before the work, `--dry-run` included. A file no flag named is refused with its own
  path rather than at `--project` or `--out`.
- **Flags may come before a sub-verb** again: `einzel ext --json list`, `einzel agents --json
  tasks`; and a bare `--progress` before the model is the default interval again (`einzel run
  --progress models/reflectron.json`) rather than an interval called the model's path. A
  destination that is a symbolic link to the model, or to another destination, is refused as that
  file. `render surface --cycle-mean` no longer refuses an `--at-us` too late to place in the
  drive cycle, since no instant of the drive is drawn.
- **`einzel schema --units`** lists every unit symbol with its dimension and SI factor - the
  command an unknown unit's error has always named.
- **A file that cannot be written is exit 1 at its flag**, not an internal error: `--out` or
  `--csv` naming a directory, on `render surface`, `render still`, `render section`, `render
  animation`, `probe` and `report`. `render surface` writes its picture and its table together or
  neither.
- **A gallery page** reproducing an einzel lens's published voltage and pressure series
  (`docs/gallery-einzel-lens.md`), with every choice the source leaves open listed.
- **The `paul-trap` template has endcap holes and a stretch.** Three new parameters, all zero by
  default, and at zero the template solves to the field it always had, to the bit:
  `endcapEntranceHoleFraction` and `endcapExitHoleFraction` cut a bore on the axis of each endcap,
  as a fraction (at most 0.9) of the endcap's radius, and `endcapStretchFraction` moves both
  endcaps outward by a fraction of z0. An ion ejected through the exit hole arrives at the
  detector; one that meets the endcap is itemized on `endcapExit`.
- **Every way out of the `paul-trap` solve is itemized.** Two grounded stops, `entranceStop` and
  `outerStop`, are always present and change no field value. An ion that leaves at the entrance
  end or through the outer radius is now reported as striking one of them, where it could coast
  out of the domain and be counted as confined.
- **Know before scanning a hole size**: the bore is exactly the hole declared, and a bore whose
  radius is a multiple of the radial mesh spacing (0.125 mm as shipped) sits on a step in the
  solved field - 0.2 V of 400 at 0.5 mm - with no warning. Keep hole radii off those multiples.
- **With holes, the ejection edge is a strip and not a point.** Two holes of 0.175 of the endcap
  radius move it out to q_eff 0.917-0.920 (the ideal trap: 0.906); inside that strip held and lost
  amplitudes interleave, and where a search lands moves with the integrator tolerance. Hold 800
  cycles or more and scan the edge; do not bisect it. Measurements are in
  `docs/device-templates.md`.
- **Measured on a cloud of ions, the stretch brings the holed trap's ejection edge a quarter of
  the way back.** With 200 ions released in a 0.13 mm ball at random RF phase, half are lost at
  q_eff 0.9058 in the ideal trap, 0.9176 with two holes and 0.9146 with two holes and a 0.107
  stretch: the stretch recovers 0.0030 (0.0027 to 0.0037 over tolerance, cloud, hold and mesh)
  of the 0.0120 the holes cost. Twice that stretch recovers under half. A holed edge quoted
  finer than 0.0006 belongs to the hold: it falls by that much between 800 and 2000 cycles.
- **A published three-program comparison is a test.** The single-ion case of Forbes et al. 1999
  (SIMION, ITSIM, ISIS) runs on `paul-trap`: the secular frequencies agree with all three
  programs; the tabulated excursions do not, and do not agree with the ideal field either, which
  is recorded in `docs/literature-targets.md`. This is against published numbers, not a SIMION
  run.
- **The first-lens tutorial starts at install and is run by a test.**
  `docs/tutorial-first-lens.md` now begins with `einzel --version` and `einzel doctor`, and a
  test runs every command on the page and compares the output with what the page quotes, so
  the page cannot drift from the build. Its two `einzel estimate` excerpts had: they now read
  0.08 s and 8.6 MiB for the lens solve and 1 s for the nine-point scan, which takes 1.1 s.
  The page says what `einzel doctor` prints and exits without Python, and the test passes on
  Linux and on a build from a source archive, which has no commit to print.
- **The reference pages are counted against the code.** The figure-of-merit table in
  `docs/cli.md` lists all 23 figures (it had 14); `docs/model-format.md` documents a cloud's
  `divergence`, which it and `docs/coming-from-simion.md` had said did not exist, and names the
  `prism`, `revolve` and `polygon` shapes; `docs/cli.md` no longer says `render still` is not
  built or names a `self-update` verb. A test now holds the template, example, schema-version,
  verb, exit-code, assembly, shell-view and release-archive counts to the code and the release
  workflow.
- **A detector may have an edge.** `detector.radius` (model schema 0.16, an expression like any
  other placement) makes the detector a disk about its plane point. An ion that crosses the
  plane outside it is not an arrival: it is itemized as the loss `missed the detector`, in a
  run, in every figure of merit, in a pushed packet, in a sequenced leg and on the trajectory
  side of `einzel compare`. A diffusive run
  honors it as a window on its collecting face: density crossing outside is the same named
  loss, and the density itself is unchanged to the bit. On a cross-section that window is a
  strip, and the run says so (`detector.radius-as-strip`).

## Bug Fixes

- **Ions in a gas no longer share correlated random streams.** Each ion's collisions were drawn
  from a generator seeded with the gas seed plus the ion's index, and that generator is linear
  in its seed, so neighboring ions' draws differed by a constant: an ensemble in a gas was not a
  set of independent ions. Each ion's stream is now derived by mixing the seed, the ion's index
  and the sequence phase. **Every seeded result in a gas changes to another realization of the
  same physics, a single-ion run's included.** The ensemble checks that were re-measured
  (collision rate, equipartition, Mason-Schamp mobility, cross-mode agreement) each moved by less
  than their sampling error. The linear-ion-trap scan figures and the einzel-lens gallery's gas
  series were not re-measured. `CollisionSampler`'s and `MemberRandom`'s constructors now take
  the member index as a required argument. **A model with a gas and no cloud now flies its
  ensemble figures over distinct ions**: the energy-sweep members all drew one stream, so a
  resolving power there saw none of the collisional spread (1293.6 on `gas-flow-carry`, where
  one ion's transit spread implies about 2.4), and a sweep with no energy spread was collapsed
  to a single ion. The focusing coefficients and the plateau excursion are the exception: they
  are differences across energy, so every offset of their scan shares one collision stream and
  measures the optics' energy dependence rather than collision noise. A transmission or
  `confined` sweep in a gas solves its field once rather than once per ion.
- **The `gas-flow-carry` example's tolerance is 27%, not 10%.** It is one ion, and one ion's
  transit there has a 9% standard deviation; it reads 6039 us against 5000 on its new stream.
- **A mistyped flag is refused with the flag that was meant.** `einzel run m.json --vtuu` says
  `unknown flag --vtuu for run -- did you mean --vtu?` and lists what `run` reads; an unknown
  command does the same (`did you mean 'run'?`). `einzel render --zzz`, with no kind named, is
  now refused by name too, a bare `--` is a validation failure where it was an internal
  error, and a flag written with one dash (`run -vtu m.json`) is refused at that word where the
  model after it used to be blamed. `einzel render` alone and `einzel render --help` show all
  four kinds, and the top-level help lists `render still`. `einzel help run` is `run`'s help,
  and `einzel --version --zzz` is refused where it printed the version and dropped the word.
  `-h` after a command is its help (`einzel init -h` made a project called `-h`), `einzel
  --version --json` and `einzel --help --json` write JSON, and `--json` written in front of the
  command is refused as JSON saying where it goes.
- **Two unnamed electrodes in a driven or sequenced solve were solved at the same potential.**
  Every unnamed electrode was called `electrode`, and a driven or sequenced geometry is solved
  through channels keyed by name, so the later of two set both: a deflector of two unnamed
  plates at +2 V and -2 V was switched off, on a run that validated, converged and exited 0.
  The same happened to two electrodes given one name. An unnamed electrode is now called
  `electrode-N` after its place in the list, and **two electrodes in one solve sharing a name
  are refused** at validation, since a lost ion is reported by its electrode's name as well.
  Two field elements may still share names, as the Astral's mirror solves do for the same
  metal. A static geometry's field was right and is unchanged; only its unnamed electrodes'
  names in reports change. No shipped template or example is affected.
- **Two taps of one electrode on one generator kept only the later.** At one phase, or at two
  phases of a sinusoid, they reach the same supply, and 100 V and 50 V flew exactly as 50 V
  alone. They now add.
- **`astral-3d`'s flight time depended on rounding.** Three faces shared by foil slices at
  different voltages lay exactly on planes of mesh nodes, so which voltage the stencil arms in
  those planes took was decided by the last bit of arithmetic - worth 0.27 percent. The foil
  mesh now sits a tenth of a cell off every such face (`meshShiftZ`). The shipped flight time is
  784.90 us (was 786.44) and the drift reversal 336.06 mm (was 336.15). Moving the mesh also
  showed that the foil's coarse mesh carries a 0.83 percent spread by placement alone; the
  mesh-converged flight time is about 775 us, a percent below the published arithmetic rather
  than the 0.4 previously quoted.
- **Printed mirror boards are drawn in the viewport.** The planar mirror pair and the Astral
  mirror were drawn as their end caps alone, because a board declared on a domain edge has no
  interior for the surface extraction to find.
- **A reflected solve is drawn whole.** A mirror pair declared as one half and reflected was
  drawn with one mirror.
- **A zero-width electrode is lit.** Its surface had no normals, so neither viewport could shade it.
- **The cross-platform viewport fits the instrument to the frame.** A long, thin analyzer was
  drawn across the middle third of the picture.
- **`pnnl-ion-funnel` runs again.** Its density grid ended half a millimeter past its detector,
  which the diffusive mode refuses; the grid now ends at the detector by expression.
- **`einzel solve` printed a volume as a plane.** The terminal output gave only the first two
  node counts and spacings, so a 257x17x257 solve read as 257x17 with no z spacing. It now
  prints every axis. `--json` was always correct.
- **`einzel solve` printed a driven element's channels as identical blocks.** A driven
  structure is one solve per basis channel, and each was labeled only `field 0`, so the RF
  funnel's two channels looked like one solve printed twice. Each is now labeled
  `field 0 channel 0`, `field 0 channel 1`, matching the `channel` field in `--json`.
- **`einzel estimate`'s memory figure was a fifth of the truth.** It billed every solve 48
  bytes a node, where a volume solve held about 240 on the Galerkin multigrid hierarchy, 142 on
  the rediscretized one and 143 on a plane, measured against real builds: `astral-3d` at a 1 mm
  cell was quoted 3.1 GiB and needed 15.3. The volume figures are now about 150 and 51, and
  that `astral-3d` 9.5 GiB, since the cut links are stored for the cut arms alone (above). The
  estimate now counts basis channels, charges a
  diffusive mixture once per species, adds what earlier elements keep, says what its figure
  counted, and says so when the peak is more than half of what the process may use on this
  machine - whether or not anything in the model is solved.
- **`einzel estimate` billed a parallel study for one evaluation's memory.** A scan or tolerance
  sweep runs up to `maxParallelism` evaluations at once - one per processor when the study does
  not say - and each solves its own field, so a scan running sixteen points at once needs sixteen
  times what was quoted. The estimate now multiplies by how many are in flight, reports that
  count (`inFlight`) and the per-evaluation figure beside the total, and says when the total will
  not fit this machine. An optimization or a boundary search runs one point at a time and is
  unchanged. Each evaluation is billed at the dearest end of the study's range rather than at the
  model's declared values, since a study that varies the mesh varies what an evaluation holds.
- **Mean-field space charge was billed no memory.** A diffusive run with
  `"spaceCharge": "meanField"` holds about 62 bytes a density node more than one without - its
  potential, the density it was solved for, a mask, and the Poisson solve it refreshes during the
  run - once however many species there are. The estimate now charges it.
- **A driven solve held finished channels' geometry** while solving the next: 353.7 bytes a
  node for two volume channels where 248.7 is what they need, and the driven plane build kept
  its first channel's mask, 73 bytes a node, through every later channel.
- **Building a volume solve's conductor mask allocated per stencil arm** on revolved and
  extruded electrodes: 5.5 kB a node on `c-trap`, 260 bytes on `linear-ion-trap-3d`, against
  the 105 the mask keeps. It now allocates only what it keeps, and the masks are bit-identical.
  `c-trap`'s build at 0.5 mm takes 14 s where it took 16; `linear-ion-trap-3d`'s is unchanged.
- **Building a cross-section's conductor mask allocated per stencil arm**: an enumerator for
  each of a free node's four arms, 101 bytes a node of garbage, 27 MB on a quarter-million-node
  plane. It allocates what it keeps now; the masks are unchanged. A Debug build allocated a
  further 18 bytes a node while zeroing each coarse mask's cut potentials, and no longer does.
- **`einzel export` wrote an RF cross-section as a grounded box.** A two-dimensional geometry
  whose electrodes hold their potential as drive rather than DC exported every node at zero -
  `quadrupole-rf`, `linear-ion-trap`, `stellar-ion-trap`, `multipole-guide`, `paul-trap` and
  `traveling-wave-guide` - and one with a DC chain as well exported the chain alone, dropping
  the RF (`ion-funnel`, `pnnl-ion-funnel`, `tims-front-end`, `tims-tandem`). It now writes one file per basis channel, as
  three-dimensional export already did, named `.channel0.vti`, `.channel1.vti` where there is
  more than one. A driven channel is a pattern with its leading electrode at 1 V rather than a
  potential, so its array is named `channelN_V_per_V` and its header says which electrodes carry
  it; a static geometry's values are unchanged, and every file now carries its provenance and
  warnings in a header.
- **`einzel solve` reported the planar mirror pair without its boards.** A static geometry's
  edge-profile electrodes were solved at zero; the peak it printed was the cap's, so it looked
  right. Runs were never affected.
- **Extensions could not start on a Windows machine whose Python is 3.10 or older.** The
  sandbox started the interpreter with no environment at all, and CPython up to 3.10 reaches
  the random source it seeds hash randomization from through CryptoAPI, which fails without
  `SYSTEMROOT`: every extension died with "Fatal Python error: _Py_HashRandomization_Init"
  before its first line, and `einzel ext test` failed on every project. The child now keeps
  `SYSTEMROOT` on Windows - the path of the Windows directory, and nothing else - and nothing
  anywhere else. CI never saw it because the Windows runner's Python is 3.12, which uses
  `BCryptGenRandom` and starts with an empty environment.
- **The shell's numbers no longer follow the desktop's locale.** On a computer set to a
  language that writes a decimal comma, parameter bounds read `0,1 to 20 kV` beside a box
  that accepts `0.1` and refuses `0,1`, and so would warnings. The shell now writes every
  number with a point, as model files are.
- **A sequence whose phases all name a transport mode the model does not** was flown in the
  model's, with the timeline ignored and exit 0. The fork now asks for the set of modes the
  run uses rather than whether two adjacent phases differ.
- **A sequenced run writes a result document beside its manifest.** Three of the four run
  paths already did; that one stored provenance and no answer, and it is the path every
  mobility study takes. Its manifest recorded absolute artifact paths and now records
  portable ones.
- **Arrival figures for a continuous population require the collected ions to reach a
  millionth of those launched**, and are absent with `sequence.nothing-eluted` below that.
  Scharfetter-Gummel's flux across a collecting face behind a barrier is the Boltzmann factor
  of that barrier, so a held packet emitted values hundreds of orders below one ion from its
  first step - and a mean and a spread were being reported over 7.74e-245 of them.
- **Ponderomotive caches are invalidated from their defining RF state**, not spatial probes,
  and quiver amplitudes are positive for either charge sign.
- **A conductor face lying on a plane of mesh nodes is solved one way, not one of two by the
  last bit of its arithmetic.** The stencil arms lying in that plane ended at the conductor's
  side face or ran past it to a node a cell away according to a rounding (GitHub issue 59;
  16 of 44 shipped solved elements have such a face). The mesh now takes the face as on the
  plane within a billionth of a cell, in cross-sections and volumes, and the arms end at the
  face's edge. Ten shipped masks change; the numbers that move beyond the eighth digit are
  `rectilinear-trap` and `rectilinear-trap-extraction` (transmission 0.5100 to 0.5085; the
  mesh is its own mirror image again) and `pnnl-ion-funnel` (in the fourth decimal; its
  published threshold curve is unchanged), and `astral-3d`'s flight time moves 1.7e-8.
  **The field still steps as a face leaves a plane of nodes on the side away from the
  conductor**; a face within a thousandth of a cell of a plane on that side now carries the
  warning `mesh.face-beside-node-plane`, which `tims-front-end` and `tims-tandem` do as
  shipped. Moving such a face further out silences the warning and keeps the step; the warning
  says to move it onto the plane or past it. The same tolerance settles a face two conductors share, or a
  conductor meets the grounded boundary on, by a fixed rule rather than a rounding;
  `mesh.node-on-shared-face` still warns there, and now says so. Masks and so numbers moved,
  which is one of the reasons the solver-behavior version advances to 4 (below).
- **A space-charge packet is held to the time guards a single ion is.** With
  `"spaceCharge": "direct"` or `"pic"` the packet's shared step is now capped at a twentieth of
  the drive's shortest period, is capped at one mesh cell of travel at the packet's present
  speed (it was the speed at launch, so a packet released at rest had no cap and could step
  across a short element after a field-free gap), and a step that cannot meet its tolerance at
  the smallest size ends the packet's members as `StepSizeUnderflow` where it used to be taken
  silently. A cloud the integrator gave up on part way - packet or independent ions - now
  carries the validity violation `ensemble.integration-incomplete` on its numbers and marks the
  run incomplete, where the members were only counted as losses. A driven packet run, and any
  packet run through a solved field, takes different steps than before and its numbers move
  within tolerance; a packet in a static analytic field takes the same steps, but now ends in
  underflow where it used to accept a step at the smallest size (only with a raised smallest
  step or a tolerance near 1e-14 at a declared discontinuity). A packet's step is also measured
  after it is taken, so a packet at rest in a field ramping up from zero cannot cross many mesh
  cells in one step, and a field that asks for less than the smallest step is a
  `StepSizeUnderflow`, as for a single ion. The warning is carried on the confined fraction and
  on every figure `einzel results` reports. The published linear-ion-trap space-charge figures
  were not re-run.
- **The interval on a flight time through a solved field includes the mesh.** It was the
  integrator's convergence alone: +/- 1.5e-8 us on the shipped einzel lens, whose flight time
  moves 2.4e-5 us when the mesh is doubled, about 1,600 times that on Windows and 680 on
  Linux, where the integrator's floor is 3.6e-8 us (and 1.07e-3 us on the
  tutorial's focus model at 600 V). `einzel run` now solves each meshed element a
  second time at twice the cell size, flies the same ion through it, and adds the movement to
  the interval, printed as its own component (`meshResidual`, `dominant` and `meshMeasure` in
  `--json`). This
  is a two-level estimate, not a bound, and the output says so; such an interval is quoted at
  a confidence level of 0.68 rather than 1. Where it cannot be made - a
  flight in gas, a flight that does not reach the detector, an electrode thinner than two of
  the coarser mesh's cells, every `preview` - the result carries `mesh.not-in-interval`.
  **Intervals on solved models are wider than in earlier
  results; the values are unchanged.** Analytic models are unchanged. `einzel estimate` bills
  the second solve and its flight (`meshCompanionSeconds`); a study bills neither and reports
  zero there. A companion flight over the ACC-4 energy-drift budget is not used, and any mesh
  finding on the companion's own grid is carried on the flight time, labeled as the
  companion's. A cloud's figures (a trap's `confined` included), every figure the
  results view measures, and every study, scan, optimization and boundary search through a
  solved field fly the declared mesh alone and carry `mesh.not-in-interval` to say so.
- **A picture of a model in gas shows the ions colliding.** The window, `einzel render still`
  and `einzel export` drew the bundle of a model in gas as vacuum rays, while `einzel run` on
  the same model collided. Each drawn ion now flies the declared gas on the collision stream
  the run gives the ion of that index, so it ends where the run's ion ends. Pictures of vacuum
  models are unchanged, pixel for pixel. A path with more collisions than a path has points is
  thinned evenly, keeping its ends, and says so (`render.path-thinned`). An ion still in
  flight when its time runs out is drawn to where it ended, not to its last regular sample.
  And the picture carries what the run says about the flight: the regime warnings
  (`regime.trajectory-above-validity` and the rest) and the collision stream's own
  (`collisions.rate-underestimated`, `gas.flow-extrapolated`, `gas.pressure-extrapolated`).
- **`einzel regime` says when its profile was thinned** (`regime.path-thinned`) and carries
  the collision stream's warnings.
- **`einzel preview` and the secular-frequency figure fly the declared gas.** Both flew a model
  in gas as though it were in vacuum. A preview of a model that thermalizes no longer reports a
  straight flight to the detector, and `secularFrequencyX|Y|Z` of a trap in a buffer gas is
  measured on the damped motion. Numbers for models with no gas are unchanged. A preview in gas
  carries the regime and collision warnings a run of the same flight carries. So do `render section`,
  every frame of `render animation`, and the secular-frequency, oscillation, focusing and
  ensemble figures.
- **An ion that left the electrodes through a gap was counted as transmitted, silently.** The
  detector is a plane with no edge, so such an ion flew on and "arrived" tens of millimeters
  from anything. With no radius declared the count is unchanged, to the bit, and the run now
  says so: `detector.arrivals-beyond-instrument` names how many counted arrivals landed outside
  the shadow of every solved domain and how far out, and cannot be suppressed. `einzel compare`
  says it too, and a sequenced run names the trajectory phase each count belongs to. Declare
  `detector.radius` to make them a loss. The viewport and `render still` say it over the bundle
  they drew, and `einzel test` says it on the assertion whose figure earned it - each assertion
  now carries the warnings its figure earned, in the terminal and in `--json`.
- **A sequence phase may not change the detector's radius.** The radius is fixed for the run;
  a stage or ramp that sets the parameter it is written over is refused at that phase. On a
  diffusive cross-section that is a mirrored half, a radius centered off the mirror is refused
  too, since it would also collect the mirror image's strip. And an unbounded analytic field,
  such as a deflector filling all space, no longer makes the ions it carried read as having
  left the instrument.
- **A square-wave (digital) RF drive is integrated at its edges.** The integrator now ends a
  step on every edge of a rectangular drive instead of stepping across it. A 200-cycle flight
  through a square-wave field took 14,000 refused steps and ended 2e-5 from the exact answer;
  it now refuses none and ends 5e-14 from it. Results of models with a rectangular drive move
  within their tolerance and are reported as stale by `einzel verify`; no shipped model has one.

- **The mirror templates no longer carry a mesh warning on every run.** The end cap of
  `planar-mirror-pair` and `astral-mirror` is written as an edge profile instead of a
  zero-thickness plate lying in the grounded edge. Every number is identical; the
  `mesh.node-on-shared-face` warning both templates carried is gone.

- **A sensitivity-field campaign reports its solves' warnings.** `SensitivityFields.Build`
  and `Check` now return the mesh, range and convergence findings of the solves they run,
  which were discarded. Library callers: `SolveAt` and `Build` return one more value.

## Breaking Changes

- **`einzel <verb> --help` prints that verb's help and does not run the verb.** It lists every
  flag the verb reads and whether each takes a value, on stdout, exit 0 (as JSON under
  `--json`). Before, most verbs ignored `--help`: `einzel test --help` ran the tests, `einzel
  init --help` created a project in the current folder, and a line with `--help` on it was not
  checked at all, so `einzel run m.json --vtuu --help` ran the model. A script that relied on
  `--help` being ignored now gets the help instead.
- **A flag given twice is an error**, except `outline --set`, which is meant to repeat. The last
  occurrence used to win without a word: `--project a --project b` ran in `b`.
- **A switch given a value other than `true` is an error.** `--json=false` used to write JSON
  and `--dry-run=false` used to be a dry run. `--json=true` still means `--json`. The same holds
  on a request for help: `einzel run --help --json=false` is refused, and so is help asked for
  twice, including `einzel help run --help`.

- **A diffusive detector must coincide with a supported grid face, and one that does not is
  refused.** Its position was previously ignored - the collecting face was chosen from its
  normal alone - so a document could name a plane the solver did not use. **This is a
  breaking change for existing diffusive models**, which are refused at run time rather than
  silently collected at a different plane. Align the detector with the corresponding
  `densityGrid` boundary, or move that boundary to the detector. Three corpus examples were
  corrected to the faces the solver already used, and their numbers are unchanged. **Three
  shipped templates instead had their grid moved to the declared detector**, so their tracked
  region and their figures change: `tims-analyzer`, `tims-front-end` and `tims-tandem`. On the
  front end, `maxX` moves from `tunnelLength + exitLength` (15 mm) to `+ detectorPad` (12 mm),
  and the elution peak moves from 20.9878 V to 21.1843 V with the resolving power going 7.481
  to 7.674. Re-measure any figure taken from those templates.
- **Unsupported RF spectra in the diffusive effective-field path are rejected** instead of
  applying one frequency to all components. Inactive generators no longer set the averaging
  period; trajectory RF support is unchanged.
- **`einzel estimate` states less memory for a diffusive run: 248 bytes a density node and
  species where it stated 263**, and 4 more, once, for the map of which conductor owns each
  node where a solved element has electrodes. 248 is exactly the run's arrays; 263 was a
  sampled figure that had read garbage as held. A diffusive estimate is 5.7 percent lower
  without conductors and 4.2 percent lower with them.
- **`einzel estimate --snapshots <n>`** bills the instants a diffusive run is to record its
  density at - 8 bytes a density node each, kept to the end. A run records none; a render at an
  instant asks for one and an animation for one a frame. It is refused for a model that steps
  no density in any phase, for a mixture, whose run records none, and when given no number,
  rather than accepted and billed for copies nothing makes; under `--json` the refusal is JSON.
- **A diffusive hold beside a strong extraction is no longer billed at the extraction's pace**:
  the drift limit is read at the diffusive phases' own instants, by the run's own shift. A
  trajectory phase whose pilot fails is never billed nothing, and a study over a model none of
  whose pilots could be flown is gated rather than billed without its flights
  (`trajectoryMeasured: false`). `--snapshots 00` is accepted for a study, as `0` is, and a
  refusal of the flag is located at `/args/--snapshots`. A study over a sequenced model bills
  the flights one evaluation makes: the sequence's cloud (one packet under space charge) for a
  figure read off the sequenced run, the figure's own ions otherwise. A pilot that fails through
  the coarsened field is flown again at the declared resolution before the gate refuses.
- **A sequenced run is estimated phase by phase**: each trajectory phase by a pilot flown
  through its own field over its own duration, diffusive phases by density steps over theirs, and the basis says both. A
  trajectory model entering a diffusive phase was billed nothing for its density, and a
  diffusive model leaving its density was stepped through its trajectory phases.
- **A mixture's self-field no longer makes a grid of garbage at every step**: its summed charge
  is refilled in place.
- **A density that is not a number is refused where it is handed to a trajectory phase**, naming
  the cell and the phase that produced it (`CONVERGENCE_FAILED` at `/sequence/<index>`), instead of being drawn from: every ion was
  placed in an arbitrary cell with nothing said.
- **A diffusive run no longer allocates in its stepping loop.** Reading the face offsets built
  a new array four times a node a step - 224 bytes of garbage a node a step, a generation
  collected every step on a large grid. No number changes.
- **A trajectory leg that ends where the field switches runs to the switch.** A sequenced run
  whose trajectory phase was followed by one that changes the field, with ions still in flight,
  stopped with a step-size underflow about an attosecond before the switch and refused the
  run. The step that lands on a switch now samples the phase it belongs to at its end, rather
  than the one starting; a sequenced flight that lands on a switch moves in its last digits
  (the analytic sequenced example now agrees with its closed form to 3e-16, from 4.6e-13), and
  every flight that meets no switch is bit-identical.
- **A phase the integrator cannot resolve is refused as a model error** at its duration
  (`VALUE_OUT_OF_BOUNDS`, exit 1): one that rounds to nothing against the time before it, which
  passed validation and ended in an internal error, and one shorter than the smallest step.
- **A flight cut to its maximum flight time ends there**, where the sum of its steps could leave
  it an ulp short and end it as a step-size underflow - whether the steps, an analytic drift or a
  step ending on a switch and the ceiling together left it there. A switch closer than the
  smallest step is reached rather than ending the flight.
- **A space-charge packet lands on a sequence switch** as a single ion does, where it took
  dozens of refused steps at each switch and crossed it on the smallest step.
- **A rectangular drive whose edge lies on a sequence switch is landed on** without a run of
  refused steps, and a field held at an operating point is one state on both sides of every
  boundary.
- **Validation reports every mistake in a sequence's phases in one round**, where a phase after
  the first mistake had its set, ramp and mode left unchecked.
- **A detector, electrode or field discontinuity reached exactly at a sequence switch** is met
  by the step that reached it, in the phase ending there, where it used to be re-integrated with
  the next phase's field at its end.
- **A phase shorter than the trajectory integrator's smallest step is no longer refused**: it
  runs. Only a phase that lasts no time at all is refused, and one mistake met by several phases
  is reported once.
- **Two sequence switches closer together than a leg's clock can tell apart** are no longer lost:
  the leg holds the state before the first and after the last, and says so when a flight reaches
  that instant.
- **A sequenced analytic element bounded to a region lands on its switches**, where a flight used
  to step across them.
- **`einzel estimate` takes `--project` for a study**, refuses it for a model, refuses a study
  whose extension the project does not hold, and bills a figure that does not walk the sequence
  its solves and its flights through the whole instrument.
- **`einzel estimate` bills an extension objective as the sequenced run** when its manifest
  declares a figure that reads it.
- **A phase duration that converts to infinity is refused as not finite**, and a phase refused
  for another reason still counts toward the next phase's start.
- **`einzel estimate` does not solve a dear model at its declared resolution to cost a pilot**,
  and its pilot through a sequenced phase flies the leg the run flies.
- **The solver-behavior version is advanced to 4**, so older numerical results are not
  reported current after these corrections. 3 covered the corrections above and the landing
  of a step on a composite field's member discontinuities, reworked on main at version 2 (the
  render-surface work); 4 covers every seeded result in a gas, which moved when each ion's
  collision stream was made independent, and every space-charge packet result, which moved
  when the packet integrator gained the single-ion path's time guards, and every solve with a
  conductor face on a plane of mesh nodes, whose mask moved when the mesh began taking such a
  face as on the plane within a billionth of a cell, so `einzel verify` reports manifests
  written before this release as drifted. The package version is
  unchanged.

- **Everything is spelled the American way.** Model keys are `centerX`, `centerY`, `centerZ`,
  `tiltCenterX`, `tiltCenterZ` and `center`; a round electrode's shape is `disk`; the verb is `einzel optimize`; a study says
  `minimize` or `maximize`; an extension's manifest says `license`; warning codes are
  `optimizer.*` and `spacecharge.modeled`; the template is `traveling-wave-guide` and the
  examples `traveling-wave-*` and `thermalization`. The model schema is 0.33. **Files written
  before still read**: a model that declares an earlier schema version may keep its old keys,
  stored manifests and results read as they were written, and the old verb and study words
  still work. What needs changing by hand: a study or `outline --set` that names a
  template's own parameter (the einzel lens's `centerPotential`, for one), and a script that
  matches a respelled warning code. A model whose keys are respelled is a changed model, so
  `einzel verify` reports its stored results as stale until it is run again.

## Known limits

Carried forward from v26.1.0 until they change:

- **The shell is partial**: nine of the eleven views in the specification exist. The
  figure composer and scrubbing on the animation timeline are not built. There is one
  shell now - the Windows-only one has been removed - and it runs where the engine runs.
- **A still frames the whole flight.** A model in gas whose ions leave the instrument is drawn
  with the instrument small, and there is no option to frame the instrument alone.
- **The viewport draws a space-charge model's ions one at a time**, without their mutual force,
  and says so (`render.no-space-charge`).
- **A still cannot check the window's own GPU path**, and it does not draw the name of a
  validity violation as text: the codes are in the file's text chunks and on stderr.
- **No installer and no updater.** The assets are portable: unpack and run.
- **In a volume (3-D) model the field within about a cell and a half of an electrode is
  inaccurate at every mesh size**: up to 56 percent a tenth of a cell from the surface and
  13 to 16 percent one cell out, measured against an exact field, and refining the mesh
  narrows that band without improving the field inside it. Cross-section and axisymmetric
  models were fixed in this release; volume models were not. A flight that passes within a
  cell or two of metal in a volume model should be checked at two mesh sizes.
- **The extension sandbox states what it does not enforce** — no network confinement, no
  filesystem confinement, no memory ceiling — on every listing and on every result.

- **A continuous ion beam in diffusive runs.** `source.cloud.rate` (schema 0.17, in `1/s`) adds
  ions at a steady rate while a density is stepped, so a trap or a mobility tunnel can be
  modeled filling. `launched` counts the starting packet and the beam together and `injected`
  reports the beam's share; no transit time is reported with a beam on.

- **The dual-TIMS template (`tims-tandem`) now delivers ions to its detector.** Its exit funnel
  was set about 250 V above the end of the tunnel, so nothing could elute; it starts at the
  tunnel's end potential and falls from there. Results from this template that depend on ions
  leaving the tunnel change; where ions park does not.
- **A sequenced diffusive run lists ions that started inside a conductor** among its named
  losses, as an unsequenced run always has, so launched, arrived, held and lost add up.
- **Several ion species through a sequence, each with its own beam (schema 0.18).** A model
  with `species` may now declare a `sequence` whose phases are all diffusive, and each species
  may declare a `rate`. One run gives a mobility spectrum of a mixture; each species' arrivals
  are written to `results/<model>.<species>.arrivals.csv`.
- **Electrodes can be detectors (schema 0.19).** `detector.collectors` names electrodes whose
  strikes count as arrivals, for instruments that detect in more than one place. The linear
  ion trap templates use it for their second detector, so their transmission is now the
  scan-out through both slits: results from those templates read higher than before, by the
  ions that used to be listed as lost on `detectorLeft` or on a dynode.
- **An electrode may be an ideal grid** (model schema 0.20): `"transparent": true` makes an
  electrode hold its potential and stop nothing, for ion flights and for gas-phase density
  runs. It models the fine mesh between two regions of different field; the fraction a real
  mesh stops and the lensing at its openings are not included.
- **The field close to an electrode is now accurate.** Within about a cell and a half of a
  curved or off-grid electrode surface the interpolated field in a 2-D or axisymmetric solve
  was wrong by tens of percent whatever the mesh; it now converges at second order (0.4
  percent a tenth of a cell from the surface at 256 intervals, where it was 55). Results for
  ions that pass close to metal - through slits and apertures, near trap rods - will change;
  flights that stay two cells clear do not. 3-D solves are not yet corrected.
- **The window redraws faster after a voltage change.** The shell keeps the fields it has
  solved in a session and, when an edit changes only what electrodes hold, adds them up
  instead of solving again (0.15 s against 1.8 s on the 3-D parallel-plate example). The
  picture is marked as drawn from held fields; results and command-line runs always solve.

- **Measured, not a code change:** the dual-TIMS cycle with three mobilities, a beam each and
  their own charge. At 1e9 ions a second 7.4e6 of 1.2e7 stored ions elute (6.3e6 for a single
  mobility), the middle mobility losing most, and neighboring peaks five percent apart in
  mobility are about 1.1 widths apart where they are 1.45 with no charge.
  `docs/device-templates.md`.

- **A volume electrode may have holes (schema 0.21).** `subtract` on a `solved3d` electrode
  lists boxes, spheres and cylinders cut out of it, so a plate with an aperture, a block
  with a bore or a slotted plate is one electrode. Ions pass through the hole, the solver
  resolves its wall as it does any face, and another electrode may sit inside it. Holes must
  be one of those three shapes; cross-section solves are unchanged. `docs/model-format.md`.

- **Electrodes can be imported from STL (schema 0.22).** A 3-D electrode with
  `"shape": "mesh"` reads a closed surface from an STL file beside the model, text or
  binary. Name the file's unit with `fileUnit`; move the part with `offsetX/Y/Z`. The file
  is recorded with each run, so `einzel verify` notices when the part changes. Curved parts
  are as round as their export, so export them finely. No STEP yet.

- **The field close to an electrode is now accurate in 3-D solves too.** Within about a cell
  and a half of an electrode surface the interpolated field of a volume solve was wrong by
  tens of percent whatever the mesh; it now converges (0.7 percent a tenth of a cell from a
  curved surface at 128 intervals, where it was 55). This covers curved surfaces, faces
  between mesh planes and faces exactly on them, both sides of thin plates, and RF and
  sequenced solves. Results for ions that pass within two cells of metal in a 3-D model -
  through apertures and slots, between trap rods - will change, and stored results read as
  stale in `einzel verify`; flights that stay two cells clear do not move.
  The shipped 3-D templates barely do. A finished 3-D field keeps a few bytes more per
  mesh node, which `einzel estimate` now counts. `docs/numerics.md`.

- **Ions cross a transparent grid without gaining or losing energy at its faces.** Inside a
  `"transparent": true` electrode an ion now finds the grid's own potential and no field.
  Before, unless the grid's faces happened to lie on lines of mesh nodes, the potential
  stepped at each face by up to 0.19 of the field outside times a mesh cell - 9 V on a
  1000 V grid in one test - and an ion crossing it took that as energy: a flight through a
  time-of-flight source's grid arrived 1.4e-3 early where it now agrees with the closed
  form to a part in a billion. Cross-sections and volumes both. Results for models with a
  transparent grid will change. Give a grid at least a cell of thickness: one thinner than
  a cell that holds no mesh node is still read as the nodes around it.

- **Cross-section models written in round numbers get the near-electrode correction.** If
  every electrode face of a 2-D solve lay exactly on a line of mesh nodes, the field within
  a cell of the electrodes was left uncorrected (46 percent out a fiftieth of a cell from a
  plate). It is corrected now, as it already was when any face lay between lines. Results
  for such models change where ions pass within two cells of an electrode.

- **No more energy steps beside thin electrodes in cross-section models.** In a 2-D solve
  the potential an ion reads could jump across a mesh-cell boundary a few cells from the end
  of any electrode under about three cells thick - ring stacks, slit jaws, thin plates - by
  up to 0.055 of the local field times a cell (5.5 V beside a 1000 V plate in one test). An
  ion crossing there gained or lost that energy for nothing. The near-electrode correction
  now works as the 3-D one does and the step is gone. The field beside curved electrodes is
  also more accurate at every mesh (1.1 / 0.30 / 0.16 percent a tenth of a cell from a
  round rod at 64 / 128 / 256 intervals, where it was 6.2 / 1.5 / 0.39). Results for 2-D
  models whose ions pass within two cells of an electrode will change, and stored results
  read as stale in `einzel verify`. `docs/numerics.md`.

- **An imported STL part can be scaled and turned (schema 0.23).** A `mesh` electrode takes
  `"scale"`, a number above zero, and `"rotate"`, a list of turns about the x, y and z axes
  in half turns (0.5 is a right angle), applied in the order written; then the offsets move
  it. Each may be an expression, so a part's size or angle can be a parameter a scan
  varies, and with `repeat` one file can be used several times - four rods from one rod.
  Parts turned by quarter turns keep their flat faces exactly where they were written.
  Every electrode made from one file shares one copy of it in memory. `docs/model-format.md`.

- **A detector can have more than one plane (schema 0.24).** `detector.planes` lists further
  detector planes, each with a `name`, a `planePoint`, a `normal` and optionally a `radius`.
  A flight ends at whichever plane the ion reaches first, the run reports how many ions
  arrived at each (`arrivedAt`), and an ion outside a plane's radius is the loss
  `missed <name>`. Use it for two detectors facing each other, or to count ions sent back
  toward the source. Trajectory runs only; the emittance reported is still of the ions
  crossing the detector's own plane. `docs/model-format.md`.

- **A 3-D field solve that picked the wrong coarsening no longer gives up.** The 3-D solver
  chooses between two ways of building its coarse levels before it starts. For some
  geometries with mirror (Neumann) faces - a bar running through a thin slab was the one
  found - the cheaper choice stalls, and the solve stopped after a few cycles and reported
  that it had not converged. It now carries on with the other choice and converges. Solves
  that converged before are unchanged to the last bit. A solve that switched uses more
  memory than `einzel estimate` predicted.

- **Known, not fixed: the 3-D interpolated potential reads a few percent above an
  electrode's voltage right beside its edges.** Within about a tenth of a mesh cell of the
  surface and a cell of an edge, a dense scan reads 4 percent above the applied voltage
  beside a cube's edges and 10 percent beside a post where it meets a grounded wall (2-D
  models: 0.2 percent). An ion there is about to strike the electrode. `docs/numerics.md`.

- **Four templates no longer print a mesh warning on every run.** `kingdon-trap`,
  `tims-analyzer`, `tims-front-end` and `tims-tandem` carried `mesh.node-on-shared-face`
  because an electrode ended exactly on the grounded wall of its solve. Their electrodes now
  run one cell past the wall, as the warning advises. Every solved field is identical to the
  last bit, so no result changes. The funnels and the traveling-wave guide were changed the
  same way and are down to three or four flagged nodes from as many as 234. The einzel lens
  is unchanged: the first tutorial teaches this fix on it.

- **Pictures show where a flight starts, where it is detected, and how each ion ended.** The
  3-D viewport and `einzel render still` now mark the source (a cross, with an arrow along
  the launch direction), every detector plane, and the point each drawn ion stopped. A
  detector plane with a declared `radius` is drawn as a circle of that radius; one without
  is drawn as a square tile, which is a marker and not a size. Stop marks are green for ions
  the detector counted, red for ions lost on an electrode or outside a detector's radius,
  and amber for flights that ran out of time. The camera now frames the detector as well as
  the instrument.

- **Holes in 2-D electrodes (schema 0.25).** `subtract` on a `solved2d` electrode cuts
  rectangles and disks out of a rectangle, a disk or a polygon. This is for a hole with
  metal all round it, which an outline could not describe: a block with a bore through it,
  a housing round a rod set. The hole is seen by the solve, by ions (which fly through it),
  by a density, by the overlap check (a rod through a bore at another voltage is allowed)
  and by the drawings; `render section` draws it as a hole rather than as a second filled
  shape. `docs/model-format.md`.

- **Fixed: a hole in a 3-D electrode lost the mesh nodes along its rim** when the hole's
  walls and the electrode's faces all lay exactly on mesh planes - an ordinary case for a
  model written in round numbers. The rim nodes were treated as part of the opening, so
  the hole was meshed slightly too wide. Results for such models change, so the
  solver-behavior version goes to 15 and `einzel verify` flags results stored by earlier builds.

- **Record ions at planes they fly through (schema 0.26).** `record.planes` in a model lists
  planes, each with a `name`, a `planePoint` and a `normal`. Every ion is recorded each time
  it crosses one, in either direction, and flies on. A run writes each crossing to
  `results/<model>.crossings.csv` (time, position, velocity, kinetic energy) and reports a
  summary for each plane. Use it for the size of a packet at an aperture, the energy between
  two stages, or when ions pass a point. Recording does not change the run's other numbers.
  Trajectory runs without space charge only. `docs/model-format.md`.

- **Stop works for results and the regime view.** The window's Stop button now stops a
  results run and a regime walk as well as a watched run. A stop takes effect at the next
  point the run reports, between two figures of merit, or at the next step of a regime
  walk's flight; a field solve in progress finishes first. A run stopped before it finished
  stores nothing; one stopped while its figures were being measured keeps its stored result.

- **Fixed: a cross-section looked at straight along its axis showed no electrodes.** In
  the window's side view and `einzel render still --view side`, a 2-D model's plates and
  rods are now drawn as their outlines, in each electrode's own color. From other
  directions the open ends of those electrodes now have an edge.

- **A source can launch over a time window (schema 0.27).** `birthWindow` on a source
  `cloud` (for example `{ "value": 1.0, "unit": "us" }`) gives each ion a time of birth
  drawn evenly between zero and the window. An ion born later meets an RF drive at a later
  phase and a sequence further along, so a window of one RF period samples a beam over
  every phase. Reported times include the birth. Trajectory runs only; not with space
  charge or a magnetic field. `docs/model-format.md`.

- **Several masses in one trajectory run (schema 0.28).** A model that flies trajectories
  may list `species` in place of `ion`. `einzel run` solves the field once, flies each
  species through it and reports each one's flight time, cloud figures and plane crossings
  under its name: a time-of-flight spectrum from one model. The species do not repel one
  another. Other commands that fly a single ion (preview, pictures, studies) refuse such a
  model and say so. `docs/model-format.md`.

- **A cloud of ions is flown on every processor.** A run of a model with a `cloud` (no space
  charge) now flies its ions on all cores: 4,000 ions through the einzel lens take 6 s where
  they took 38 s on an 8-core machine. Results are identical to before, to the last digit.
  `einzel estimate` still quotes the one-processor time for a cloud and says so.

- **Pictures of a model with a cloud are drawn faster.** The window, `einzel render still`
  and `einzel export --mesh` fly every ion of a declared cloud to draw it, and now do so on
  all cores: a still of the rectilinear trap (2,000 ions) takes 2.3 s where it took 5 s.
  The picture is unchanged.

- **The ion funnel, the PNNL funnel and the traveling-wave guide no longer warn on every
  run.** Each carried `mesh.node-on-shared-face` for three or four mesh nodes where a ring's
  side face met the grounded outer wall. Their solve meshes are now moved a tenth of a cell
  (a `meshShift` parameter in each template, and in the examples built on them), which takes
  every ring face off the mesh's node lines. Their numbers moved a little for it: the PNNL
  transmission threshold by at most 0.008, the guide's transit times in the fourth figure.
  One did not move a little: the single ion flown through `ion-funnel` leaves at 2.45 mm off
  axis where it left at 1.59, and that exit radius turns out to change with any sub-cell
  shift of the mesh, so treat it as one draw. The two Paul trap examples are also clean now,
  unchanged in every number. `einzel-lens` still warns, on purpose (the first tutorial clears
  it). Stored results of these models read as out of
  date, because the models changed.

- **3-D field solves use every processor.** A volume solve's relaxation sweeps now run on
  all cores: 1.1 to 1.9 times faster on the shipped 3-D templates on an 8-core machine (the
  segmented quadrupole 2.3 s to 1.2 s, the 3-D linear ion trap 25 s to 17 s). The solved
  field is identical to the last digit. On a single-processor machine a solve is 4 to 17
  percent slower than before.

- **An electrode can be read from a STEP file (schema 0.29).** A 3-D `mesh` electrode's
  `file` may be a STEP file from a CAD program as well as an STL file. The file's own unit
  is used, so `fileUnit` is not needed. Faces on planes, cylinders, cones, spheres, tori and
  B-spline surfaces are read (turned and milled parts, and free-form faces such as a
  hyperbolic rod's); a surface of revolution or extrusion, or an assembly, is refused by
  name, in which case export STL. `chordTolerance` sets how closely curved faces are
  followed. Checked against parts written by SolidCraft; other CAD programs have not been
  tried. `docs/model-format.md`.

- **A magnetic field can be read from a file (schema 0.30).** A new field element,
  `importedMagnetic`, reads a flux density sampled on a regular grid from a VTK ImageData
  (`.vti`) file with ASCII data: a map from a magnet's own field solver, or a measured
  one. `fileUnit` is required (`T`, `mT`, `uT`, `G` or `kG`), `offset` places the map, and
  the path is relative to the model's own folder. The field is interpolated smoothly
  between the samples and is zero outside the file's box; every run says how large the
  samples on the box's faces are (`field.imported-magnet-edge`), since a field that has
  not fallen to zero there is a jump the instrument does not have. The file is recorded
  with the run, and `einzel verify` reports a result as out of date once the file changes.
  Trajectory runs only, as for a declared magnet: not with space charge, a density phase
  or a `birthWindow`. New example `magnetic-sector-imported`. `docs/model-format.md`,
  `docs/magnetic-fields.md`.

- **Several starting populations in one model (schema 0.31).** Each entry of `species` may
  now carry its own `source` (position, direction, energy and `cloud`), used in place of the
  model's for that species. Two species may be the same ion, so two clouds at two places, or
  one on the axis and one off it, are one model and one run. A species with no `source`
  starts from the model's as before, and existing models give the same results. Trajectory
  runs only; a model whose species are stepped as densities refuses it and says so.
  `docs/model-format.md`.

- **Space charge runs in a magnetic field.** A model with a `uniformMagnetic` element and
  `"spaceCharge": "direct"` or `"pic"` was refused; it now runs, with the ions turned by the
  magnet and pushing on one another at once. Checked against closed forms: each ion's
  cyclotron orbit, two like ions turning about each other at the exact rate, energy
  conserved over twenty turns, and a 180 degree hard-edge sector. A packet does not land
  exactly on a magnet's hard edge as a single ion does - it steps up to it and through - so
  it takes a few dozen extra steps at each edge. A magnet with the diffusive mode, or in
  `einzel compare`, is still refused. Models without a magnet give the same numbers as
  before. `docs/magnetic-fields.md`.

- **Image charges in a packet's self-field (schema 0.32).** `"imageCharges": true` beside
  `"spaceCharge": "direct"` or `"pic"` adds the charge the packet draws onto the electrodes
  of a volume (`solved3d`) model: a packet beside a conductor is pulled toward it, as one
  ion is by its own image. It is solved on the model's own mesh and solved again as the
  packet moves, so a run costs a field solve for about every tenth of the packet's clearance
  from the nearest conductor that it travels; `einzel estimate` bills an estimate of that
  and the run reports the count in `spacecharge.image-charges`. Accurate to about 9, 2 and
  0.5 percent with the packet 2, 4 and 8 cells from a flat conductor. Refused, by name, for
  cross-sections and axisymmetric models, for models with no volume element or several, and
  for a reflected volume. A model without it runs exactly as before. `docs/model-format.md`,
  `docs/numerics.md`.

- **The window redraws faster after a voltage edit.** While a model's electrodes stay where
  they are, a redraw no longer re-meshes them, re-extracts the surfaces of a 3-D model, or
  flies each drawn ion twice. After editing one voltage: the C-trap redraws in 0.15 s where
  it took 0.5 s, the Astral in 1.4 s where it took 4.1 s, the 3-D linear ion trap in 1.1 s
  where it took 6.6 s. Moving an electrode, changing the cell size or changing an imported part
  re-meshes, as before. Stills and mesh exports also fly each ion once, so they are drawn in
  about half the flight time; a drawn path may place its points slightly differently along
  the same flight, and always ends exactly where the ion did.

- **The `paul-trap` template no longer warns on every run.** Its ring's outer face was the
  solve's grounded outer wall, so 35 mesh nodes there carried `mesh.node-on-shared-face`. The
  ring now runs a cell past the wall. The field is the same to every printed digit, but the
  solve differs by rounding, so every published edge of the holed variants was measured again:
  the 200-ion edges moved by at most 0.0001 of q, single-ion edges moved within the strip they
  were already known to lie in, and no conclusion changed. Stored results of this template read
  as out of date, because the model changed.

- **Einzel has an icon and a logo.** The window, its executable, the installer and its Start menu
  and desktop shortcuts now carry an icon: an einzel lens, three tubes with the middle one at high
  voltage and a beam focused through a crossover. At 16 to 32 pixels a simplified version is used.
  The README opens with the logo. Both are drawn in VectorCraft from `art/make.py`.

- **The window draws a low-voltage structure's field beside a kilovolt one.** The viewport drew
  twelve equipotentials evenly across the whole potential range, so on the three-section linear
  ion trap, whose -15 kV conversion dynodes sit beside 257 V of RF, the lines were 2.6 kV apart
  and none fell inside the trap. Where a model's electrodes fall into groups more than a decade
  apart, the picture now adds three equipotentials either side of ground inside the lower group
  and colors everything on an arcsinh scale, so the trap's rods and field are drawn in color
  rather than near-white; the legend says so, with the scale's knee. A model whose electrodes are
  all within a decade of each other is drawn exactly as before. Of the shipped models that fly
  ions, the two Astral analyzers and the 3-D linear ion trap change.
- **A guide to the window, with the linear ion trap.** `docs/guide-linear-ion-trap.md` takes the
  three-section linear ion trap from the template through looking at it, holding an ion, ejecting
  it onto a conversion dynode, a packet of 24 ions, the results, the journal and the gas, with
  pictures of each step.
- **A held ion is no longer printed as lost.** `einzel run` on a trap printed its held ions as
  "lost ... on still in flight at the time limit" above "confined 100.0 %"; it now prints them as
  "in flight ... at the time limit". The `--json` ledger is unchanged.
- The `einzel-lens` template no longer warns on its first solve: its center tube ends a cell
  past the grounded edge instead of exactly on it. Its results are unchanged.
- **New example, `segmented-quad-cad`**: a three-section RF quadrupole whose rods were drawn
  in a CAD program and are read from STEP files. `einzel new models/quad.json --from-example
  segmented-quad-cad` writes the model with its parts.
