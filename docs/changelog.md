# Changelog

The most recent of what has been built, measured and fixed, oldest first, with the numbers and the
mistakes that produced them. [`SPEC.md`](../SPEC.md) says where the project stands.

`CLAUDE.md` imports this file, so every Claude Code session loads it at startup. **Add new entries at
the end, here and not in `CLAUDE.md`.** Everything earlier is in the
[changelog archive](changelog-archive.md), which nothing loads: search it before redoing something.
When this file passes 100 KB a test fails, and its oldest entries go to the end of that one.

- **All four studies run from the window and from one command line.** The Scan tab scanned and found one best value; a tolerance sweep, a search for an edge and a search over several settings needed a study file somebody wrote.
  `einzel sweep <model> --tolerance name=x`, `einzel boundary <model> ... --threshold v` and `einzel optimize ... --also name=a:b` write the study and run it, as `scan` does, and the tab has a mode for each. Every result now holds what was
  tried (`tried`, `drawn`), so each can be drawn.

  **A boundary's threshold was compared in SI and printed in the figure's unit.** 20 for a flight time was twenty seconds, printed as "crosses 20 us". Every search here had been of a transmission, whose unit is one, so nothing could show it. Found by giving
  the search a second figure, which is the general check: a quantity with a unit is untested until something is asked of one whose unit is not one.

  **Sixty tries do not settle two settings.** The usual budget was measured on one. Two take about 80 and three about 115, on a mirror and on a lens, so there are 60 for each.

  **The plot lay over the button that starts it** once a mode needed more boxes, in a window 700 pixels high: a DockPanel gives the last things what is left and draws them anyway. The tab scrolls as one.

- **What is done with a finished model, from the window.** The user asked for the window to be enough on its own, and a list of the
  commands with no button was the way to find what was missing: `init`, `test`, `verify`, `report`, `export`, `render section`, a copy of a
  model, and redo.

  **Three of them had no spelling to journal.** The window could not draw the plane the picture is cut on, because a section took its plane only from a spec
  file; could not write an export where a dialog said; and could not copy a model at all. Each got a flag first (`--plane`, `--out`,
  `--from-model`), so the command line gained them too. That is Amendment 25 working in the useful direction.

  **A copied model has to bring what it reads.** One whose gas file stayed behind validates, and refuses at run.

  **Redo is an entry, not a pointer moving back.** The journal is linear, and an undo is itself an entry, so what is put back is an ordinary edit
  that either party can undo. It goes stale the moment anybody else changes the model, including another program.

  **The window had reached past the command layer, and only the whole suite saw it.** Drawing a section built the renderer's own `RenderSpec` in the shell,
  and reading its warnings used a type of `Einzel.Io`. Both compile, because a reference comes along with the one that is declared. `RenderCommand.SectionTo`
  takes a file name instead. The test that caught it could also read a Debug shell left over from another day while the tests ran in Release.

- **The window says what the pointer is on.** `x 12.50, y 3.00, z 0.00 mm: -25 V, 2 V/mm`, or an electrode's name and what it holds. The one decision in it is
  which point a place on a screen means, since it is a line: the metal, the cut, or the plane the equipotentials are on, and nothing at all where that plane
  is seen edge on. An electrode of minus nothing volts read `-0 V DC`, on its card as well, and reads `0 V DC` now.

- **What an electrode holds is set on its card**, and by `einzel electrode set --volts --rf-volts`. An electrode could be added, moved and resized in the picture, and its voltage then changed only by finding the setting, where there was
  one: an electrode whose potential is a number in the model had none, and no electrode could be given RF at all. The rule is a move's: a setting only it uses is changed, and otherwise it gets an offset of its own, since setting `rfAmplitude` for one
  rod of a quadrupole would change all four without saying so. `ElectrodeVoltsTests` sets every potential and amplitude of every shipped device and checks that nothing else changed.

- **A study varies the ion, the gas and the flight, and not only a declared parameter.** Asking what m/z 800 does took one edit since the settings outside the parameters were
  listed; asking what *every* mass does still needed a parameter in the model's text, in twenty of the twenty-five templates. `--parameter ion/massToCharge` does it, and the Scan tab lists m/z.

  **The setting becomes a parameter as the study is read**, called by its place, and the value in the document becomes a reference to it. So the four drivers, their bounds, overrides,
  estimates and manifests are the ones there were, and none of them knows there is a second way to change a model. The one thing below the command layer is that an expression that is exactly the name of
  a parameter with a slash in it is that parameter, where it would have read as one divided by another.

  `SettingStudiesTests` varies every such setting of every template and compares the instrument with the same edit made to the file, alone and with all the others made parameters beside it. A flight
  time over the mass is its square root to 1e-8, which is arithmetic.

- **The field along a line is a graph**, in the window's Line tab and from `einzel probe --out`. It reads the field the picture was drawn from, so it costs nothing and follows a drag. A line is offered
  before one is typed. Inside metal it is a gap: the interpolant there runs smoothly on through the electrode, and drawn it looks like an answer.

- **The window says what a run would cost, and works a model out both ways.** `einzel estimate` and `einzel compare` were the last two of the engine's questions about a model that needed the command
  line. A comparison can be stopped: between two ions, and at every step of the density.

- **An instrument's phases are edited in the window**, and by `einzel phase list|add|set|remove`. The Sequence tab had shown the timeline since it was built and said it
  edited nothing, so operating an instrument in steps needed the model's text.

  **A phase added starts as the one before it ends.** The format gives a parameter a phase does not name its value *outside* the sequence. That is right for a document and wrong for a button: an empty
  phase after a ramp of 60 to 0 V jumps back to 60.

  What a phase is offered to change is worked out from the model: the free parameters an electrode's potential, amplitude or phase reaches, less any that also place metal, ions or gas.
  `PhaseCommandTests` has a phase change every one of them on every shipped device. The summary under a phase said `holds` of one that ramped, since it counts what moved as the phase began. It says "as it starts" now.

- **A mutation check of the last three changes found five lines nothing tested**, among them the least value a setting keeps in a study and a line's end that rounds to a place outside what was solved.
  Three of its nine groups had proved nothing: the mutant did not compile, and the tests ran the build before it.

- **A project's report draws its studies.** A scan, a search, an edge and a tolerance check each had a line saying that the answer was there and the page did not draw it, which for somebody working in the
  window was most of what they had done. They are the graphs the Scan tab and `einzel render plot` make, with the same sentences. `report.study-not-rendered` is gone, and a study that cannot be read is
  now told from one that has nothing to draw: both had been `IO_REFUSED`.

- **RF can be given to an instrument that had none.** `electrode set --rf-volts` refused a field with no generator and sent the reader to the model's text, so no lens or cross-section started from a DC
  template could be driven from the window. `--rf-mhz` makes the generator and the frequency a setting, and the card's amplitude box, there now for every electrode that can hold one value, makes it at 1 MHz.
  Tried on every electrode of every shipped device without a generator: that electrode is driven, and what every other holds is unchanged. The field is checked by its linearity. Only the lens's center tube
  holds anything, so half a cycle has to swing a point by twice its share of the amplitude, and it does to 1e-6.

  One refusal there is right and was not expected: a dynode of `linear-ion-trap-3d` is several overlapping pieces, and driving one of them alone puts two potentials in one place.

- **The window asks how the field solved, and what this computer has.** Every verb was set against the lines the window journals, and `solve` and `doctor` were the two questions about a model or a machine that
  had no button. Check field gives the verdict `einzel solve` exits by, in a sentence. It also says what a good one does not mean: a residual of 1e-13 is about the equations on this mesh, and a coarse mesh
  settles as well as a fine one.

- **The mutation check of the phases, the report and the first generator** found six lines nothing tested. Four were about phases: one called by a number is found by its name first, a time keeps the unit it was
  written in, a setting that is the ion's as well as a voltage's is not offered, and nor is a constant whose range is one value. A formula's value cannot be held, and rings whose potentials differ can still be given RF.

- **A new extension runs the first time it is tried.** The pages said `ext register` scaffolds one that runs immediately, and `ext test` on a new one answered `KeyError: 'figures'`: it handed over an empty
  payload unless a file was given, and nothing said what belonged in the file. The one test of the promise wrote that file itself. `ext test --from-model` hands it what a study would, and with neither flag it is
  handed every figure it declares as null. The Extensions tab makes one and tries it, and Scan lists it, which it did not for any extension.

- **An extension's name was any text at all**, so `ext register ../x` wrote outside the project's folder and `a/b` made one that `ext list` never found. Letters, digits, `-` and `_`.

- **There was nowhere to start an instrument of one's own.** New... offered 25 templates and 44 examples, every one finished, so somebody with an idea for a lens had to take another lens apart or write the document. Three
  templates are now a grounded box with one electrode and an ion, and the box, the mesh and the electrode are parameters. They are data and needed nothing below the library.
  **The first tolerance written for them, 1e-9, put the energy drift at 9.5e-6 against ACC-4's 1e-6**, a validity violation, and it was looked for with a filter that matched only the word Qualified. The test asks for no
  warning of any severity but provenance.

- **An empty box with the ions flying along x was a box for instruments that fly along x.** The heading, the way the detector faces and the mobility of a density were among what only the file could change
  (`ModelSettings`). They are dimensionless or in m^2/(V s), and the code that turns three numbers into three formulas for a scan had taken any place with no unit for millimeters: a heading varied that way would have been
  refused as a length.

- **A density can be followed from the window, and the first choice of it would have run for hours.** The mode, the region, its cells and how it is stepped are settings, and choosing the mode sets what
  the others need. With the format's default step `einzel estimate` gave 3 minutes for the round box and **9.4 hours** for the einzel lens at 1 mbar, because the drift by an electrode's edge
  sets the step for all of it. Implicit steps at 64 times the limit are chosen with it: the round box takes about 2 s.

  **The packet had to be given a width as well.** An ion with none is half a cell wide on the mesh, and what a run then says about its width is the mesh's. In the empty boxes nothing arrives at the detector at 1 mbar, which is right:
  the electrode's hill stops an ion that has lost its speed to the gas, and the first version of the test asked for some to arrive.

  Two refusals the window had been leading people to: it offered a density the two kinds of space charge that only ions have, and a word chosen that was already the default wrote a block no command could write.

- **A second kind of ion is a button, and an edit of three places in the file.** A model of one ion says its mobility under `transport` and its count and rate under `source`; a model of several says them on each. `einzel ion add` moves them
  onto the first and `remove` moves them back, and on all 28 shipped templates an ion added and removed leaves the document it started from. Written by hand, a mobility left where it was is refused, and the message names one of the three.

- **The gas's files are chosen in the window, and a refusal had been naming a unit that is refused.** `einzel gas flow` and `einzel gas pressure` read the file before the model changes, where a wrong path or array was
  found out by the next run. A pressure's unit is asked for with nothing chosen beforehand: millibars read as pascals are a gas a hundred times too thin.

  The refusal for a missing unit said "use 'Pa', 'mbar' or 'torr'", and `torr` is not a unit here; it is `Torr`. A test now takes each unit the refusal names.

- **A scan of two parameters is a map.** `"against"` in a study's `scan`, `--also` on the line, a second row in the window. One driver runs both: the index runs through the first parameter at each value of the
  second, so the order, the parallelism and the bounds warnings are the ones a scan had, and a scan of one stores what it always did.

  **`SteepestInterval` would have been wrong without failing.** It compares each point with the next, and on a map the last of a row and the first of the next are at opposite ends of the first range: the biggest jump
  there is, reported as where the figure moves fastest. It is null for a map.

  A map drawn part way through has two kinds of empty cell, and only one of them is an answer: a pair that gave nothing is crossed out and says why, and one not come to yet is left blank and says nothing. In the window's
  usual 280 pixels the map was 84 high under its own notes, seen only by looking at it; it is given 420.

- **A setting is tied to others by typing a formula in its box.** `einzel parameter add|tie|free|remove`, and the window's side of it. A parameter held a number or a formula from schema 0.2 on, and which of the two
  could be changed only in the file.

  **`einzel outline --set` still refuses a calculated parameter**, which the window did too: a number typed over a formula by mistake would untie it without a word. In the window the formula is now what is in the
  box, so typing over it is not a mistake somebody makes unseen, and the status says it is no longer worked out.

  The grammar has no unit literals, so "half the bore and 3 mm more" cannot be written in one formula. The refusal said "add quantities of the same dimension", which is true and no help to somebody who meant millimeters; it says
  to add a setting that holds the 3 mm. The engine's refusal of an unknown name listed the parameters it had resolved by then, some of them, as "declared parameters are"; the command lists them all.

  The list says "bore radius" and a formula says `boreRadius`. A formula typed in the window takes either.

- **A project's test is written from a figure.** `einzel expect`, and **Make it a test** beside a figure in Results. PRJ-7's assertions could be run from the window, and a project without any was told
  "this project has no tests", with no way there to write one.

  **Left without a value it keeps what the model gives, and the file says so of itself**: such a test says when an answer changes and not that it is right, which is the difference between
  this and the corpus, whose every expectation is arithmetic. A value the model does not give is kept too, since a test may come before the design that meets it.

  **One file a figure.** A test written by hand may hold several expectations and comments, so none is ever rewritten; one of the name that is something else is left and said to be there.

  The first look at it in the window had "tested: should be 9 us" in green beside 8.39 us. The words were true and the color was not, and no test asked about the color.

- **Results gives what each kind of model is run for.** It left out where a lens focuses, whether a trap holds, how fast its ions oscillate and what a packet occupies, because `FiguresOfMerit.Measure` had an envelope for eight
  of the 24 figures and the run for the flight time. All but the energy drift have one now.

  **A density was reported by ions it never flew.** `Measure` flew the model's ion whatever the mode was, so a drift tube at 1 mbar listed c1, c2, c3, an energy plateau and a turn-around time, with no warning (TRN-2), and
  said nothing of its transit time. The three figures it has are read off the run, and the evaluator refuses the others by name, so a study cannot rank by one either. Transmission on such a model had been counted from
  flown ions as well; it is what the detector collected.

  | | Interval | Against |
  | --- | --- | --- |
  | The lens's focus, 71.026 mm | 0.071 mm | 71.031 mm on a mesh twice as fine |
  | The held trap's secular pair, 119.0 and 59.2 kHz | 5.0 kHz | 2 to 1, as the two curvatures make it |
  | The drift tube's transit, 212.93 us | 1.82 us | its own run on half the grid |

  **Asking every figure of every model found a crash.** An ion on the axis has no motion across it, and the spectrum of nothing raised an `ArgumentException`, which is reported as a defect in the engine.
  It has no frequency there, and says that.

  One flight of the cloud serves every figure of a list. Four figures of a thermal packet had been four flights of the same ions from the same seed.

  **The pane had no room for them.** With a plot above and the notes below, a drift tube's three figures were in a strip 150 pixels high, which was seen by looking and by no test. The plot scrolls with them. "Convergence"
  and "ensemble" beside an interval are the format's words and told a reader nothing; it says what was flown or what was compared.

- **The field has settings.** A drift tube's 2000 V/m, a lens's mesh, an RF generator's frequency and waveform could be changed only in the file unless the author had made each a parameter:
  the window's groups were the ions, the gas and the flight, and nobody had asked what was left. A scan of every shipped model for numbers with no row found the whole of `fields`.

  | | As shipped | Doubled |
  | --- | --- | --- |
  | Drift tube, 2000 V/m: transit | 212.933 us | 106.467 us |
  | Einzel lens, 0.5 mm cell: focus | 71.026 mm | 71.097 mm |

  **The test is that scan**: 375 numbers over the examples and templates, each of which must have a row or be on a stated list. It found two more after the group was thought complete, a mirrored solve's plane and
  a region's soft edge.

  A gas's flow is a vector that is usually absent, which no other setting was: it is listed as nothing along each axis, setting one writes the vector, and setting nothing on nothing writes nothing.
  An undo that takes out a block with a block inside it had asked for both by name, and the second was no longer there.

  **Listing them found a direction that could not be a formula.** `TryDirection` took the model's parameters as an argument that could be left out, and the one call that left it out was a mirror's
  `inwardNormal`: a formula there was refused as having "not exactly three components". It mattered at once, since a study makes a parameter of every setting it might vary, and so any scan of a
  half-space model crashed. The argument is required now. Two directions by formula also compared equal whatever the formulas were.

  The test that varying a setting is editing it compared the number of fields and not the fields, so it could not see one of these settings do anything. It compares all of them.

- **Results has figures for a model of several kinds of ion.** The window could add a second ion, and then neither **Run** nor **Preview** would show anything: both refused the model by name, so the way to its answer was
  the command line. The refusal was right when it was written, as no figure is of two ions. What was missing was somewhere to put two of each.

  Each ion is asked as the model of that ion alone, which the run already did for its flight time. A test holds all 24 figures of three ions to three runs of one ion, to the last bit.

  **Ions that push on each other are the case that would have been wrong and looked right.** The same question asked of one of them flies it alone, and a turn-around time in the middle of the list replaced the
  shared flight with a cloud of its own, so what was read after it was of an ion with no neighbors. The packet's own flight is kept apart from the flight the figures share. At 4000 ions each of m/z 100 and
  101 the resolving power is 7.65 among the others and 8.22 alone.

  A density's figures come off the run they share, with one coarser run between them for the intervals: 212.933 us for one ion and 425.865 for one of half its mobility.

  **Not done**: a project test of one ion's figure. A test names a figure and a model; it has nowhere to name an ion, so the button is not offered.

  **What a cloud earned was left out of Results, for one kind of ion as for several.** A run says how close two ions may be before their push is weakened, and how many the integrator gave up on, on the cloud's
  own transmission. Results read the warnings of the one ion the flight time is of. The figures were the run's and what qualifies them was not there (GRD-2). It was found by a mutation that took the
  warnings of a packet away and failed no test.

- **Advice names a setting as the window lists it.** Nine warnings said to set `"spaceCharge"` or a transport mode, which are keys of the file. They name "ions push on each other", "what is followed" and
  "density steps" now. A test looks up everything in quotation marks among the settings the window lists.

- **Planes ions are recorded at, in the window and as `einzel plane`.** The format has had them since schema 0.26, and nothing but a text editor could add one. The window drew none and showed nothing of what
  they recorded, though a run had been computing it every time.

  One added with no place given goes half way from the source to the detector, parallel to it, because a plane that nothing crosses is no use as a first answer. An ion through free space is there at half its
  flight time, which is the test. Looking at it live corrected two things: facing along the line from source to detector tilted it by the 0.4 degrees a source 1 mm off the axis is, and a second one landed on the first. It is drawn as a square with no cross in it and an arrow the way through, since crossings each way are counted apart.

- **One model starts from what another recorded, in the window and as `einzel source`.** The format has had `source.recorded` since schema 0.35. Writing one needed a path relative to the model, a plane's name,
  a point in the first model's coordinates, where that goes in the second and the turns between them, all by hand. Everything but the choice of ions can be read off the two models, so it is: the packet's mean
  goes where the model's ions started, and the one quarter or half turn that best brings its heading to theirs is written, or none. Turns are whole quarters on purpose. A packet's mean heading is always a
  few hundredths of a degree off its axis, and turning by that would write a number about nothing.

  The check is a flight cut in two: 40 thermal ions recorded half way and flown on by a second model arrive with the spread of the whole flight to 1e-5. A cloud drawn again from the widths would not.

- **The two random seeds, a window of starts, an energy offset and a mobility's change with field are settings.** They were keys of the file with no row in the window. A seed is the one a person needs without
  knowing it: whether a transmission of 0.82 is the instrument's or the draw's is asked by drawing again. Each is listed only where it does something, so one ion in vacuum has no seed to puzzle over, and a
  mobility worked out from the gas has no coefficient.

- **A figure calls a setting what the box beside it does.** The Scan tab offered "center potential" and drew "axisCrossing against centerPotential" under it, and said "best: centerPotential". Splitting a name into
  words was the window's, so a figure and a report could not use it. It is `NameWords` in `Einzel.Commands` now, one function for the window, `einzel render plot` and the report. Names in study files, results and command lines are unchanged; the series in the CSV
  of a figure's points is named as the figure names it.

- **A review of everything the window gained found about a hundred faults, and most were sentences and not numbers.** Twenty-six branches were read together, from studies in the window to the last settings. What was
  wrong is grouped here by what kind of wrong it was, because the kinds repeat.

  **A figure that was of something else.** `einzel render section` of a round model asked each electrode for its distance at `|y|` and not at `sqrt(y^2 + z^2)`. The two are one thing on the plane through the axis,
  which is the plane every test drew. A cut along the wall of a tube drew its bore open, one across the axis drew two lines, and the plane a quarter turn round drew no metal and said none was there. **Sections of
  round models on any other plane should be drawn again.** In the same family: a secular frequency was reported for an ion that crossed a gap once, since a fit always has a strongest line. It takes two swings to have one. The
  radial spread of a density was read after every ion had left. A density whose grid has four intervals along an axis cannot be made coarser there, so it was compared with itself and came back exact: its figures
  are left out now and `density.not-compared` says why.

  **What a computation knew of itself, dropped at a seam, five more times.** A study of an extension threw away what the engine's own figures had earned on the way to it. A mixture's cloud warnings, a report's warnings where a study had
  nothing to draw, a trial's stderr and the warnings of a test made from Results went the same way. A preview that ended at its time limit gave the limit as a flight time. And a species' space charge was judged by the ions
  flown and not by the population declared for it, so `spacecharge.ignored` was silent where it mattered most.

  **An edit that was accepted and did nothing.** A phase could be given a setting it cannot change, or a value for a parameter that is worked out by a formula: the run used neither and nobody was told. Both are refused, the second in
  the validator, so a document written by hand is refused too. A setting that a phase holds cannot be made a formula, which had switched the phase off. One setting written `/ion/x` and `ion/x` was two parameters
  to a scan of two, and the second went over the first: a whole map of the wrong thing.

  **A file that stopped the window.** An imported flow with NaN in it, which is what a flow calculation writes inside a wall, was flown through, and no step across a NaN is ever accepted. It is refused, naming the place. The reader matched one
  pattern over the whole file and gave up at ten seconds, which a few hundred megabytes takes. It looks for the brackets now. The window reads such a file off its own thread, and the copy it makes beside the model is there with the
  edit or not at all.

  **A recording's turn was a choice made from noise.** The quarter turn that best lines a packet's heading up with the model's was taken however little it gained, so choosing twice could turn a packet round its own axis. It has to gain a tenth in
  cosine now. The middle of the ions was taken over those whose first crossing it was and not over all the ions a source takes. A recording left from before the model's planes were removed was still offered.
  Space charge is not offered for recorded ions, as the validator refuses it.

  **Boxes that ate what was typed.** A list of phases or ions rebuilt itself when a box lost focus, and the click that took the focus landed on a button that was no longer there. Pictures arriving wiped the ends of a line being
  typed. "Stopping" stayed on show after the thing had stopped. A path with `&` or a bracket in it went into the journal unquoted, so the line did not run.

  **An undo is a command.** Undoing a tie, a new parameter or a removal was journaled as something no command does. `ParameterCommand.Between` finds the one edit that takes the first document to the second, carries it out and compares, so the journal of a session
  with undos in it can be run to the same model.

  **Three behaviors changed.** `--out` of `render section`, `render plot` and `probe` takes its format from the name and refuses any but `.svg` and `.pdf`: `--out a.png` had written SVG text. `einzel test` fails a test that asks what cannot be answered and runs the
  rest, where it had stopped at the first. `ext register` replaces neither file where one is there, and takes `--from-model`, since what it scaffolds asks for the resolving power and a density has none.

  Reading a secular frequency along an axis took nine seconds on 3 ms in a trap. The trial frequencies are independent and are shared among the processors; the answer is the same to the bit.

  **Not done**: a study does not report `extension.attributed` or `extension.isolation-incomplete`, which a trial does. **Stop** cannot interrupt the reading of a gas file.

- **An extension that had answered could be refused for having returned nothing, two ways.** GitHub's Linux machine refused one with "did not return a JSON document" in a test that has nothing to do with the branch it ran on. The runner had two faults that end in that sentence, and which of them it was is not known.

  **The script an extension is started by had one name for every process**, in the system's temporary folder, and each process wrote it again the first time it ran an extension. Writing it empties it first. A child that read it at that moment ran an empty file, which exits 0 and says nothing: tried, and it does. It is written to a folder of the process's own now, removed when the process ends.

  **What the child wrote was read by a task from the thread pool**, waited for two seconds after the child was gone. Asked from a thread that is not the pool's, as the command line asks, with the pool's threads all at work, the task had not begun by then. It has a thread of its own.

  **Three versions of the test for the second passed with the fault put back**, each for a reason about the pool and not about the runner. A wait on an event is one the pool makes up for with another thread; a task started from a pool thread is kept in that thread's own queue and run as soon as it waits; and blockers started from a pool thread sit in that queue too, and leave the shared one empty. They sleep, go to the shared queue, and the question is asked from outside.

  **Not explained: a file being replaced was missing from a listing of its folder**, 22 times in 300 replacements, in one of the 70 GitHub Windows runs looked at. 15,000 replacements here, two thirds of them with every processor busy, missed it in no listing, and nor did the 1,800 that got through while another reader kept opening the file. The test now asks the file itself when a listing lacks it, and says which of the two it was. That is weaker by the instant between the two questions; with the file deleted before each replacement it still failed five times out of five.

- **An assessment of the whole code base, and the defects it turned up.** Every one had been there for some time with the tests green.

  **A dry run that reported a failure, and one that reported none.** `boundary` and `optimize` with `--dry-run --json` exited 4, a search that did not converge, having searched for nothing; the printed form exited 0. And a dry run of a study file naming
  a parameter the model does not have printed its plan and exited 0 where the run refuses it. `scan` had been put right for this, alone. All four compile the model and bind what they vary before a dry run answers.

  **A cloud's collisions said nothing.** The ion that `run` studies reports what its gas knew of itself: a rate bound exceeded, a collision drawn outside an imported file. A cloud reports it through a sink, and `run` gives it none, so a cloud wider
  than the file had a transmission with no word of it while the nominal ion, which never left, was clean. A packet flown together dropped it from studies as well. The flight carries it now, as it carries what the integrator gave up on. This is the seam
  `GasPressureSurfaceTests` says has broken four times, and its own test used one ion.

  **Flush is flush to rounding.** Two rectangles of a cross-section meeting at 0.1 + 0.2 and at 0.3 mm were refused as sharing metal; two polygons were too. The volume check allowed for it. Each is held to a part in 10^12 of the coordinates. **The test
  for that found the opposite fault**: two outlines of one height that overlap end to end have every corner on the other's edge and no edge crossing another, and were passed. The middles of the edges are asked too.

  A hole of no thickness was refused in the plane and accepted in a volume, where it cut nothing. The regime's drive frequency was that of the first generator written; it is now that of the fastest one that feeds an electrode in some phase, so one declared and left at 0 V does not hide the collisions. A field added up from held solutions kept one warning of each code, whatever the others said.

  **`FLD-2` read Met and no sweep did it.** The residual check is written and tested, and nothing calls it but its tests: every draw is solved afresh, so there is no linearized field for it to judge. It is Partial, and the page that listed sensitivity fields among
  the studies says they are not one.

- **The four speed and memory changes the assessment proposed, with every number the same.** 24 models were run before and after, two of them cut short, and their results compared key by key: no difference.

  **A density step** forms what it multiplies by once for each step length, not at every sweep, and looks for losses only at faces that lose: `pnnl-ion-funnel` 168 s to 62 s, the TIMS models 1.6 to 2.6 times as fast. The well's cache held two points off
  the density's plane that nothing read. An implicit run holds 40 bytes a node more for it, 288, and a driven one 16 fewer.

  **One solve of each field.** `run` solved a warm cloud's field three times and `test` once for every test. A held field was recognized by the model it came from, and the cloud's turn-around is a copy of the model with another
  cloud, so it never was. It is recognized by the declared fields and the accelerating potential.

  **A plane's mask is shared among the processors** and each electrode asked only about nodes near it. `lcq-ion-trap` 21 s to 10 s, with the change above.

  **The heap is closed up.** `linear-ion-trap-3d`'s process peaked at 948 MB for a run holding a fifth of that, and peaks at 293. One setting of the runtime's, for the command line and the MCP server; not for the window, which it could pause.

  Tables in `docs/numerics.md` and `docs/pressure.md`.

  **The estimate had to follow.** It billed a density at 2.4 million cell updates a second, a rate measured before several rounds of speeding it up, and refused `pnnl-ion-funnel` at 20 minutes for a run of one. It times the run's own first steps now, and allows for
  what the review of its first version showed: later steps cost twice the first, and an implicit one goes from 3 sweeps to 8. A mixture is billed a density for each species; it was billed one.

  **What the process may grow to is said beside what has to fit**: `estimate` gave 304 MiB for `ion-processor-3d`, which is right - it runs in a heap of 1.2 times that - and is not the 567 a task manager shows. `processMemoryMiB` says up to 683.

  **`test` read a changed file once.** Tests of one model share it, recognized by its text, and a magnetic map or a mesh it names could change under it. What those files hold is compared too.

- **Code nothing used is out, what was written several times is written once, and this file is short.** About 450 lines were reached by no program, or only by a test where the window had come to use another route; those tests use the window's now.

  **Written once**: a model's named lists (kinds of ion, planes, parameters, phases), which each had their own copy in the commands, the command line and the window; how a study is run, stored and reported, four times; a run's manifest, four times; and the
  geometry a compiled volume solve declares, copied field by field in sixteen places. `Geometry3D.Of` is the one place now: a copy leaves out whatever was added last and says nothing, which is how an estimate's pilot once timed a grounded box. The solvers in the
  plane and in the volume look alike and stay apart, being the numbers themselves.

  **Checked by comparing**: 170 command lines before and after, with every file they wrote, and no difference but the clock's. The window's two lists were worked in the window itself, since no test opens it: added, renamed by Enter and by leaving the box, refused,
  removed.

  `VerbFlagsTests` reads the flags a handler takes out of its source, and could not follow a call with several type arguments, so the shared study runner hid `--project` and `--dry-run` from it. It follows them now.

  **The changelog had reached 1.1 MB**, and `CLAUDE.md` loads it into every session. Everything before the entry on the four studies is in `docs/changelog-archive.md`, which nothing loads, and a test holds this file under 100 KB.

- **A tolerance sweep can start each solve from the ones it has done**, `sweep --start-from-solved`: 1.2 to 1.6 times as fast on the volume models, with no figure moved by more than 4 parts in 10^8.

  **This is what became of the sensitivity fields.** FLD-1 would add up a perturbed field and not solve it, and FLD-2 refuse the sum past one part in a million. Tried on seven shipped instruments, the sum is out by 2e-5 to 0.2 beside a surface
  moved 10 to 100 microns, because a node the surface sweeps past answers with a kink. Every size tolerance would have been refused. As a start it needs no check: `SolveStarts` hands the solver a potential, and the solver works out for itself what a solve from
  nothing would have to reach, so a start of a million volts everywhere ends at the same field and only takes longer.

  **What it learns is free**: the sweep flies each parameter at both ends of its tolerance anyway, and does so first now. Learned all together before the first draw, so how many run at once changes no bit. A solve that did not converge, or on another mesh, is not started from.

  **Off unless asked for**: a draw is not the bits a run of that instrument gives, and flat models gain nothing. `linear-ion-trap` and `ion-funnel` took 0.3 to 0.4 s longer of 2 to 3.

  Comparing the two ways found that the same sweep asked for again with the flag was refused, as a study somebody else had written: which way it is solved is one of the things asking again changes.

- **`einzel estimate` no longer bills a study's evaluations as though they queued.** It multiplied one by the count, so a tolerance sweep that takes half a minute on 24 cores was quoted 14.

  Dividing by how many run at once would be as wrong the other way. A volume solve and a cloud are spread over the processors on their own, and solves side by side share the memory. Measured on four instruments held to 4, 8, 16 and 32 processors,
  running as many at once saved 1.5 to 2.7 times, 2 to 3, 3.4 to 5 and 6 to 11. The least is billed, seven tenths of the square root, since a gate is better told too much than too little. `Parallelism.Elapsed` says so once, beside the rule for how many run, and each driver says which of its phases run together. Six sweeps are now billed 1.3 to 3.8 times what
  they took, where it was 3 to 12. What is left is one evaluation's price, stretched from a small mesh's.

  Reading it over found what the count alone had hidden: a scan works out the model as declared before its points and was not billed for it, which is one in a hundred of a long scan and a quarter of a short one with its points side by side; and a search whose first look used
  up its budget was billed as though the start had been looked at too.

- **Volume solves with metal in the box all take the Galerkin levels**, which makes some of them two to three times as fast and lets a time be told from a coarser mesh's.

  Found as an estimate that ran low on a mesh large enough for the graphics card, and it was not the card. The solver chose between two sets of coarse levels by how small a bottom the cheap one reached. That kept it for fat conductors, where it took 14 cycles on the mesh
  the estimate tries and 72 on the one asked for; the other takes 6 to 14 on any. A sweep of four segmented quadrupoles at 4.3 M nodes was billed 7 s and took 22. It is billed 16 and takes 7.

  What stood against the Galerkin levels was memory, 129.5 bytes a node against 49, and most of it was the whole fine operator, stored to form one level and thrown away. It is taken eleven planes at a time now, the level is the same to the bit, and the peak is 72.5. The
  Astral went from 146 to 86 MiB and `linear-ion-trap-3d` from 170 to 112. Models that change levels, `c-trap` and `segmented-quadrupole` among those shipped, hold half as much again as they did, and their last digits move within the solver's tolerance.

  Its review found three things. A box thin on one axis between mirrors stops descending at a level thousands of nodes across, whose 24 sweeps are no solve, and some that had converged ran out of cycles: that level is finished by stabilized biconjugate gradients
  (`CoarsestLevel3D`), and a 512 by 512 by 4 slab that took 49 s takes 4. The levels are not formed where the starting field already meets the tolerance. And the solver-behavior version goes to 17, so `einzel verify` marks earlier runs of the models that moved.

  One thing was exact and is not: with both z faces mirrors, a structure that does not vary along z had no axial field at all, and has a part in a billion of the field across it. It falls with the tolerance.

- **`einzel estimate` times a solve and not the compiling of it.** What was called a small mesh's rate stretched to a large one was neither: the pilot was repeated five times within a second, and the runtime puts optimized
  code in place only after a tenth of a second with nothing new to compile. `linear-ion-trap-3d` was timed at 12.7 s per million nodes and runs at 1.4, so a run of 5 s was billed 32. It waits between passes now, stops when three in a row are no
  faster, and times each solved element by itself. What the compiling cost is billed once, to a run and to a study.

  **Two wrong terms had agreed with the clock.** Putting the solves right left the Astral's evaluation billed 2.5 s for one of 3.9: the convergence ladder flies three times, each at a tenth of the tolerance of the one before, and was billed as three of the first. They cost 6.0
  there and 3 to 5 elsewhere, counted from the pilot's own steps. `einzel run` flies the ladder too and was billed one flight.

  Its review found the same error left in three places. One flag said all volume code was warm, whichever solver the first had used and whether or not it had settled. A first pass of just over a second was the only one, so one estimate of
  `ion-processor-3d` in a dozen was 2.7 times over on its solve. And the spread was the dearest pass's, so one hiccup read as 1,414 percent: GitHub's Windows machine found that, in a test that slept. The tests of the timing take their passes from a list now and use no clock.

  An estimate takes one to three seconds longer than it did. Stopping at two passes no faster was tried first and stopped on a plateau one time in three on the volume models. A figure whose ions are flown side by side is still billed as one processor would fly them,
  which is 2.6 times over on `linear-ion-trap`.

- **The ion source, the detector and the recording planes are clicked and dragged in the picture**, and moved by `einzel source move`, `detector move` and `plane move`. The picture had marked them and nothing could take hold of them: nearly every
  template places them by a formula, which `outline --set` refuses to replace.

  The rule an electrode is moved by, change the one setting that places it or give it a shift of its own, was inside the electrode's editing class and is `Placement` now, used by both. `PlaceCommandTests` moves every
  one along every axis of every template and example and compares where all the others and all the metal are.

  **The first version could not reach the source.** It is inside a tube in most instruments, and a mark behind metal was neither drawn nor found. Every test had passed. It is drawn over the metal now as the flights are, and what is drawn can be clicked.
  Looking also found that a drop that was refused put the source back and did not say why.

  A drag of one is followed from the fields already held, so some models too slow to follow an electrode follow this.

  Its review found five more. The first drag after adding an electrode selected that electrode. A distance typed for one mark was used on the next, along an axis whose box was not even shown. A mark covered by a cut was found through it.
  Of two sources at one place only the first could be selected. And **Remove** pressed twice took out a second plane, where one is called "1": a name that is gone was read as a number.

- **A distance is measured by clicking two places on the picture**, and `einzel probe --line-mm` says how long its line is. Near an electrode's edge the edge is taken, where the model declares it.

  **The drawing is not where the metal is.** The first version took an edge from the drawn surface. A round rod's facets fall short of its side by 0.5 microns on the quadrupole and 11 on the linear trap's rod tip, and the corners of a volume electrode are drawn cut off
  by up to a cell. The surfaces carry the declared corners and the electrode's own distance now. A bore then read 10.1 mm for 10, because a click just off the metal borrowed its point from a pixel beside it and not from under the pointer.

  Its review found six more, most of them a place that looked right on the screen and was somewhere else. In the side, top and end views an end could go through a plate to its far face. An ion trap's hyperbolic ring was measured on the box round it.
  The side of a rod in a volume was found only near the middle of its length, since where the drawing touches the box was taken for a point; it is asked of the electrode's own distance now, and the drawing is not asked at all.
  The middle of a round detector was not found, a gap of 0.25 mm read 0.2, and **Field along it** did nothing to be seen while the panels were put away.

  Hovering could not be tested the way the rest of the window is: Windows tells a window that the pointer has left as soon as a message says it is there and the real mouse is not. It was looked at in a build that ignores that.

- **A click on the path of an ion says which it is, where it was there and what became of it.** The same ion is followed while an electrode is dragged, and along its path while the ions are played.

  A line is a few pixels wide and a beam of them covers a lens, so electrodes under one could no longer be clicked. The ion's card has a button that goes on to the electrode.

  Finding the nearest of 2,400 paths took 40 ms at every move of the pointer. Shared among the processors it takes 21.

  **The pages said an ion was followed while an electrode was dragged, and it could not be.** Its review tried it: an electrode has to be selected to be dragged, and selecting one let the ion go. Trying a setting worked, which is what had been looked at.
  It also found that a trial in which the ion was lost sooner left the card at the wrong instant when it ended, that a click on a picture about to be replaced could stop the window, and that an ion caught by one of two dynodes only "reached the detector".

- **A warning is written one way in `--json`, whichever verb gives it.** `run` wrote `"severity": "Qualified"` and `"suppressible": false`; `scan`, `sweep` and others wrote the engine's own record, which came out as `"severity": 1` and
  `"isSuppressible": false`. A number says nothing to whoever reads it, and would have changed meaning if a severity were ever added above another. `project` had met this and been given a wire form of its own.

  Every choice is written as its name now, an error's severity among them, and a number in an older result is still read. The page on warning codes had said it was so all along.

- **An instrument was built from the empty boxes to a saved figure using only the window, and what forced a way out of it was built.** Each has a command, journaled when it is used.

  **A part from a CAD program.** The format has read STL and STEP since schema 0.22, and which file, in what unit and how far moved could be said only in the text. `einzel electrode add --shape mesh`. An STL file has no unit, so it is asked for
  and never supposed; inches are among the answers, written as millimeters scaled by 25.4 since the format has no inch. Copying the file beside the model is what the gas's files needed too, and is one type now (`FileCopy`).

  **Turning.** `source|detector|plane turn --facing`, by dragging as well, and `electrode turn`. The format turns an imported part about its file's origin. Somebody pressing a button means the part's middle, so that is what the command does, and it moves the part to
  make it so.

  **Finding an ion by its number**, and the line measured and the ion selected in what is saved: `render still` and `film --measure-mm`, `--select-ion`. The two had been on the screen and not in the file, which nothing said.

  **A picture's depth was decided by the ions.** A cross-section has no length, and its metal was drawn as far as the flights went. So a quadrupole mass filter at a mass it rejects was drawn with shorter rods than at one it passes, and a trap that ejects sideways was a
  tenth of a millimeter deep. It goes to a detector that faces along it, and is never less than a quarter of the section's height.

  **Results repeated the same red sentences under every figure**, up to four lines for each number, which is how a warning stops being read. The first version said once what *every* figure shares. On the first instrument tried nothing was of every figure:
  the flight time has the mesh's error in its interval and the turn-around does not end at the detector. What most share is said once above them, naming the ones it is not of, and each it is of still says that it is qualified (GRD-2). The test compares what is said
  with what each figure carries. That first version was committed before its test's result was read, and the test was failing.

  A new figure, `spotSize`, came from the same walk: the size of the spot on the detector is what a lens is built for, and there was no figure for it.

- **A hole is cut in an electrode, and one electrode made into a row, from the card.** `einzel electrode cut`, `fill` and `repeat`. An aperture and a stack of rings are most of what instruments are made of, and both could be written only in the model's text.

  **A hole is placed from the electrode's middle and reaches past its faces by its own width.** The first version carried it past by the electrode's thickness, and a plate made thicker by an ordinary resize was then given a second setting it did not need. A hole that
  ends on a face is closed there by a rounding. Left to itself it goes the thin way, where the ions' line meets the metal: a plate that stopped the ion lets it through with nothing typed but **Cut**.

  **A bare `0` is a length only by itself.** `ion-processor-3d` has electrodes about the axis, whose middle is written `0`, and `0 + plateHoleX` is refused as a number added to a length. Found by cutting every electrode of every shipped device, and by none of the three empty boxes.

  A row stays one declaration, so the count and the spacing are settings and moving one moves all. Placed by numbers, it is given settings first, as a formula knows no units.

  **Faults put into this showed what no test looked at**, one side of something whose other side was tested: a hole that misses past the high face, a plate behind the source, a hole ending exactly on a face. A
  second round found more on the row's side: nothing noticed when the card's command forgot to say that a row alternates, or when a part from a file had no offset to step from.

  The button that opened all of it was called **Move**.

- **A stacked-ring guide built from an empty box without leaving the window**, gas, RF, ions, a scan and a report included. With 30 ions at 5 eV in 1e-3 mbar, 77 percent arrive with the RF at zero and 97 to 100 percent from 25 V to 200 V.

  What stopped it was words. The help beside a list named choices as the file does, so the gas's said `hardSphere` and `langevin` over a list of "thin, hard spheres" and "denser, Langevin"; and the advice under a figure said to set "ions push on each other" to `direct`,
  which the list calls "yes, every pair". An earlier entry made advice name the *setting* as the window lists it, and its test took any choice the file has. The command line keeps the file's words, since `outline --set` takes those.

  **A seed was shown as `2.02401E+07`.** Values were shown to six figures, so what could be read off the window was not the model's. They are shown whole.

  A scan said that it computes no uncertainty and that "the uncertainty shown" leaves out the mesh. The sentence is one that is true of both now. The report said a run "Ended StopConditionMet", and that 0.0 mV was an error of 367 ppm.

  **A histogram of thirty ions was captioned as the time of one**, and advised launching a cloud. That one ion's collisions are one draw is said of the flight time, and the cloud inherited it.

  The Regime tab is called Gas check, and says first whether the way the model is calculated holds along the flight. Its heading "Where the gas makes the calculation doubtful" had stood over the table of every point, whether or not any was.

  **The Extensions tab said that a model was in no project, about a folder whose results the Project tab was listing.** Which folder is a model's project was written in seven places, and in two of them a folder with no `models/` in it was
  none. `ProjectLayout.Of` says it once: the project a file sits in, or its own folder. An extension can be made for a model saved anywhere, and Scan lists it.

  The Surface tab opened blank, with nothing to say that Draw fills it; the journal had an empty box; and the help beside a model's text gave the numbers of requirements. "The sandbox does NOT enforce: filesystem confinement" is
  "It can read, change and delete any file that you can".

  **A pulsed source, built in the window from the empty box, was the third.** A voltage that comes on after a wait is what a time-of-flight instrument starts with, and the wait could not be scanned: neither how long a phase lasts nor what it sets was among
  the settings. Both are, as `sequence/0/duration` and `sequence/1/set/platePotential`. An ion at rest arrives later by the wait added, to 1e-6 us, which is arithmetic.

  **Worse was what could be scanned.** Once each phase sets the plate, the plate's own voltage is never used, and a scan of it was a flat line with no word of why. It is refused, with the phases' values in its place, and its row in the window says so.
  A formula in a phase is still refused. What it would be worked out from is not settled, and a study needs only its own name for the one number.

  The hole offered in a cross-section's plate was half of the plate each way: a pocket inside the metal that no ion reaches. It is a slit right through now. A source inside an electrode was reported as `/source/position: ...` with advice about "a bare length
  while the geometry around it is parametric"; what is wrong comes first, and then where. Two warnings that come to the same words are one note.

  **`einzel regime` was named in the window, and four times in these pages, and there was no such command.** The Gas check journaled itself as `einzel run`, which does not say what it said. There is one now, over the same engine: it says between where and
  where, and exits 2 where the way of calculating does not hold. The test of written command lines looked at flags of verbs it knew and passed over a verb it did not; it reads the window's markup as well, and fails on a command there is not.

  **What invalidated a result was the third thing the Gas check said, out of sight under two remarks.** The gravest is first. "In 3 stretches" had been one stretch for three reasons.

  A model with a gas and no molecule's mass was refused with `add {"value": 28.0134, "unit": "Da"}`, in a window whose box takes 28.0134. How a refusal is worded there was written in a dozen places; it is `Words.Refusal`, which writes a value as the boxes take one, and
  a problem names its setting where there is one. `einzel outline` shows a seed whole too.

- **An electrode's card takes a formula**, and so does `einzel electrode set`: `--rf-volts "= -rodRF"`. Found by building a quadrupole mass filter from the empty cross-section with nothing but the window. It could be done, and left four amplitudes and four potentials to
  change together for every point of a scan, since the card took a number only and a setting added for them had nothing to go into.

  A potential with a setting of its own has the formula put in that setting. One without has it written in the electrode. A number typed over a formula is still a trim of that one electrode, and the note names the setting behind it.

  **A setting named "rod RF" came back as "rod R F".** Capitals at the end of a name were taken one at a time. They are one word now, in the window, in figures and in reports.

  **With it, a scan of m/z gives the filter's passband**: every ion from m/z 276 to 292 and none outside, in steps of 2, where the edges of Mathieu's first region at these voltages are 274 and 292.

  **m/z was nineteen presses of an arrow down the scan's list**, and typing it did nothing. The toolkit's lists do look for what is typed, in the text of their entries, and these entries are records. `TypeAhead` looks in what is shown.

- **A review of the window from start to finish found seventeen faults outside the window itself**, each reproduced before it was fixed.

  **An edit that lost something.** Turning a part from a file wrote a move worked out for one angle, so typing over the angle or scanning it swung the part about its file's origin, and turning there and back left it elsewhere. Schema 0.37 adds `rotateAbout`: `middle`
  holds the middle of the file's own box still at any angle, and `einzel electrode turn` writes it. A part with a hole was turned without the hole. A detector turned a quarter and back ended on the ion source, and the run was over as it began: the quarter leaves the
  source in the detector's plane, and rounding had it on the right side. Renaming an electrode the detector collects took away the others the same name covered. An electrode driven by a phase through any formula longer than one name could be given another formula, and the
  phase went on setting what no longer reached it.

  **A hole beside the metal.** Only the box round an electrode was asked, and a swept rod or a wedge does not fill its box. The electrode's own distance is asked now, along the hole.

  **A study that varied nothing.** A parameter every phase sets was refused where a study is described and not where it is a file, and not at all where the timeline is a solve's own `stages`. `StudyBinding.Of` is where all four studies, their dry runs and the estimate come through, and it is asked there.

  **Results in the wrong folder.** A study in a plain folder run by its own path wrote to `studies/results`, so what `einzel project` called out of date stayed so however often it was run. `ProjectLayout.Of` steps out of `studies`, `tests` and `figures`, unless the file is itself a model. `einzel ext` in a plain folder used the folder above it.
  A model outside `models/` that has been run is listed with its results.

  **A count of none was exact.** `transmission` with nobody through was 0 with an interval of 0 to 0, and `confined` ran past 0 and 1. Both are `ArrivalTimePeak.Fraction`: of 200 ions, none is 0 to 0.005.

  `einzel regime` exited 0 for a density in too thin a gas, and 2, the code of a gas that fails, for a model of several ions it does not answer about.

  **In the window itself.** A model whose file is deleted or held by another program threw out of the settings list at the next edit, which ends the window; it is said now, and what was read last stays on show. **Scan it...** kept a range round the value a setting had
  before it was changed. The form for a hole kept the middle the electrode had before it was moved. Setting one of a rod's two voltages cleared what was typed for the other, and choosing another unit for a part cleared its name.

  A name that starts with two dashes was journaled as `--name --first`, which the command line reads as two flags; it is `--name=--first`. The first way of writing that moved the flags out of the lines and into a helper, and `EveryCommandTheShellJournalsIsOneTheCliReads` failed at once: it reads
  the lines out of the source. The flags are in the lines and the helper gives what stands between a flag and its value.

  **A STEP file with a digit too many was read without end**: a point at 1e98 made a part whose faces were cut finer until they were small. A point farther than 1e7 of the file's units is refused.

- **A new electrode takes a formula for its potential too**, in the window's form and as `einzel electrode add --volts "= 9 * ringStepVolts"`. Found by building a reflectron from the empty round box: the plate behind a stack of rings stepped in voltage is
  one step above the last of them, and the form took a number only. Why the form refused something was also written on the card of whichever electrode was selected.

  **The detector could not be moved behind the source.** Its place is a formula in that box. The row said "= detectorX, under Instrument", where calculated settings are hidden, and **Change...** goes to it now. Then a number typed over the formula was refused, because the
  detector still faced the other way, while a number typed over a number is always taken with what is wrong said beside it. So two settings that had to change together could be changed in one order and not in the other. A number is a number now, and so is
  `einzel parameter free --value`; a formula that leaves the model invalid is still refused. The advice was to reverse `/detector/normal`, which is three rows of the list: it says "detector faces x, y, z".

  **The figure a mirror is tuned by is a magnitude, and nothing in the window said so.** "focusing C1" went up with the mirror's voltage where the coefficient of an ideal one goes down, which looked like an error in the physics. The flight times at three energies give -0.079 and -0.125, and
  the figure 0.079 and 0.125. A search for where it crosses zero could never have ended. It is "focusing |C1|" now, on graphs too, and Scan says under the figure chosen what it is.

  An interval whose ends are written alike says how wide it is: a flight time had "72.4524 to 72.4524" beside it, in the window and on the report's page, and has "give or take 3.2E-07".

  **The reflectron that found these was built in the window alone**, from an empty round box: nine rings, a back plate that follows them, and a search over the voltage. |C1| goes from 0.079 to 5E-6 at 16.96 V a ring, once the field-free path is short enough to have a focus.

- **An energy spread of 5 was taken as five times the energy.** The row had no unit, so 5 eV or 5 percent was what anybody would mean, and 300 ions of 100 eV flew at up to 1,908 with nothing said. A number with no unit has what it is a number of
  under it now, in the window and in `einzel outline`: "part of the energy: 0.01 is 1 %". A spread of 1 or more is refused, as an offset of -1 was: one ion in six would be drawn with less than no energy, and those are launched at rest. A test takes every such setting of every template.

- **Advice has a button that goes to the setting it names.** Twenty of the warnings said to launch more ions, give the source a size or use a smaller gain, and the list calls those "ions flown", "beam width" and "density step length", in two of its five groups. They are named as the list
  names them, and pressing **Go to beam width** puts the cursor in the box. `spacecharge.point-packet` read as though the push between ions had been worked out and was infinite; it says that it is left out and that there is no telling how much it would change.

- **A number typed over a formula could end the window.** `ParameterCommand.Free` takes a number the model does not work with yet, and says what is then wrong. It had dropped the sentence for what changed, since an edit that is refused has none, and the window
  read the last of an empty list outside anything that catches. Typing 3 over each formula of four shipped instruments does it for at least one in every one of them; a test types it over every formula there is. **Change...** beside a calculated setting did nothing while
  a search was typed and Instrument was the group chosen: choosing the group that is chosen changes nothing, and it was the change that cleared the search.

- **Whether an answer is the mesh's is one press, Check mesh, and `einzel mesh`.** Every figure of a cloud said that the mesh was not in its uncertainty, and to run again at half the cell size and compare, which left finding the setting, changing it, writing thirteen
  figures down and putting it back to whoever read it. Every figure is worked out on both meshes now, with the same ions, and beside each is how far it moved, in green within its uncertainty and orange beyond it.

  **The first model it was tried on was the reflectron of the entry before last, and its focus was the mesh's.** |C1| had been searched down to 5E-6 at a 1 mm cell.

  | Cell | \|C1\| | Flight time | Resolving power |
  | --- | --- | --- | --- |
  | 1 mm | 4.8E-06 | 72.4524 us | 6,149 |
  | 0.5 mm | 3.1E-04 | 72.4605 us | 5,967 |
  | 0.25 mm | 4.4E-04 | 72.4619 us | 5,854 |
  | 0.125 mm | 5.0E-04 | 72.4624 us | 5,896 |

  Searched for on the 0.25 mm mesh the voltage is 16.923 a ring and not 16.962. A figure tuned to nothing is the one a coarse mesh spoils first, and its uncertainty said nothing of it: 3E-6 to 7E-6.

  The estimate a run makes of its own goes the other way, to a mesh twice as coarse, since that costs a quarter as much, and it is declined wherever that mesh loses an electrode: these rings are 2 mm thick. A finer mesh loses nothing. The two columns are held to what
  `einzel run` gives on each mesh, to the bit. In a gas the collisions fall otherwise as soon as the paths differ, and it says so. A density is refused, having a grid of its own beside the field's.

  A move under a part in 10^9 is not called one: a quadrupole's flight time had moved by 7 parts in 10^15 and been reported as beyond its uncertainty.

  **Its review found it judging what it could not.** In a gas, a figure of one ion was called beyond its uncertainty because the ion met other molecules the second time: the interval of a flight time is the integrator's and counts no collision. Such a figure is given with how far it moved and no verdict, in gray.
  What a run says of the gas, the packet's charge and an ion's one history was on no figure and so was not said (GRD-2); the warnings are the run's own functions now. A resolving power read for `Results` had dropped what the peak says of it, since a draw of the bootstrap is a bare number.

  A mesh as fine as fits has no finer one. That was refused after the first solve, for a cell size nobody had asked for, and is refused first now with the smallest that can be checked. A second electrode's finding on the finer mesh was dropped where the first had the same code. A crossing at 1e-14 mm had "trebled".
  A field read from a file was called a formula.

- **The spread of the energies can be scanned**, and the offset, and either can be a formula: schema 0.37. What a reflectron is judged by is what its resolving power does as the energies spread, and the list of what a study can vary had neither. Every other magnitude has a
  unit and so is a block that can hold a formula; these two have none and were bare numbers. A number still reads and is written as one.

  On the reflectron built in the window: 6,712 at a spread of 0.2 %, 5,499 at 1.3 %, 3,369 at 3 %. The check of it is a free flight, which takes one over the root of the energy, to 1e-9.

  The test that varying a setting is editing it compared a model's settings and left the energy offset out of what it compared, so it could not have seen this one do nothing.

- **A point of a study with no figure says why.** It said "it ran, and this figure does not exist for it", on the graph and in the window, and the format's own description of the field had promised "the ion was lost on rodYPlus" since it was written. Scanning a mirror's voltage now gives
  "none of the 300 ions reached the detector: 300 hit 'back'", and a filter's m/z "it hit 'rodXMinus'". What the model has none of is said as well: no RF for a secular frequency, one ion where the figure is of a cloud, an ion that starts on the axis for where it crosses it.

  **A test of it found a number that should not have been there.** A scan of a drift tube's time limit gave a transit time for a run stopped long before anything arrived: the mean over some 1e-200 of an ion. Results left such a figure out and a study
  or a project's test did not, since the check was in Results. It is in the figures now, for the width of what an emptied tube holds as well.

  It is read off the flight the figure was asked of, which the evaluation now keeps to its end, so for most it costs one more ion at most; where part of an energy scan was lost, the scan is flown again. A tolerance check refused for want of a nominal figure, and a search whose start has none, give it too. `einzel run` of one ion said it "ended as StruckElectrode" and not on what; it names the electrode.

  **Three of the reasons were not so.** A density's figure had one sentence each: "no peak of ions came out during the ramp" was said of a run with no ramp, and of one whose peak was narrower than a step. It is what reading the figure found now, or what the model lacks. And an ion that takes a hundred cycles of the RF to turn round "does not swing": a secular frequency is looked for from 0.02 to 0.9 of the drive's, and it says that.

- **A linear ion trap was built from an empty box in the window, up to the resonance that ejects an ion, and there it stopped: a field could be given one generator and no second.** Ejection, isolation and excitation all put a small
  voltage of another frequency beside the RF. The format has had `drives` for that all along, and the four shipped traps use it, so it could be had only by starting from one of them or writing the file. `electrode set --drive excite --rf-mhz 0.1 --rf-volts 2` makes
  one, and **Another frequency...** on an electrode's card. The one there was has to have a name from then on and is called `rf`. Tried on every electrode of every shipped template: what the others hold is unchanged.

  **Results says why each figure is missing**, with the reasons a study's points got. "This run did not produce it" stood over twenty names. Reading them as a list, over seven models, found three that were wrong and that no test of one figure at a time had shown: a trap of one ion was
  told "no ion is still flying at the end: 1 was still in flight"; an ion in RF was told it does not swing along x, beside its secular frequency along x, since a list gives one of the two frequencies and a study either; and "none of the 1 ions".

  The amber marks of a trap's ions were called "unfinished", which is what the calculation giving up was called too. They are "still flying" and "given up on". The box round a selected plate stood as far off it as the picture is deep, a thirtieth of how far the ions drift, and so three plates' width from a
  plate 1 mm thick. It is held to a tenth of the plate's own second side.

  Its review found the reasons in that list untrue for a density in more ways than in a study's: figures that had been read and left out for want of a coarser grid to compare them with were given the sentence for ions that never arrived. The list is told what reading each one found. And an electrode connected to the one generator without naming it
  was cut off from it by the second: naming the first writes its name into every connection that had none.

- **An ion that flew out of a trap was counted as held in it.** `confined` was every ion still flying when the time ran out. A linear trap excited at 155 kHz, with a slot each side and a detector behind one, read 0.23: seven of thirty, all of them meters away on the side with no detector. It is 0,
  and 0 at 150 kHz where it read 0.5, so the width of a resonance read off such a scan was wrong as well. `meanKineticEnergy` was partly of those ions.

  An ion has left when it is outside the box every solved domain, the source and the detector lie in, on a line that neither goes back into the box nor comes to a detector. It is itemized as **left the instrument**, `LeftInstrument` in the ledger. One drifting to a detector plane is still in flight, and where the model
  solves nothing, or along an axis its fields have no end on, nothing leaves. A straight line is asked about, so in a gas an ion a collision might have sent back is out too. The solver-behavior version goes to 18, as it did for the last change to who is held.

  **The picture had followed them.** Its frame takes in every flight, and one of meters made the trap a dot. Such a path is drawn to a tenth of the instrument's size beyond it and ends in the mark of a lost ion.

  **The Sequence tab said "nothing changes as it starts" of the phase that ejected the ions.** It compared each electrode's DC and its amplitude off the first supply, and a resonance ejection changes the second. The card of an electrode reads every supply, and the timeline does by the same function now. The same comparison was with how
  the phase before *began*, so one that carries on from the end of a ramp was said to change; and a field with no electrodes, a uniform one or a magnet, was left out. Electrodes that come to hold the same are said together, and a long list is cut short: `tims-tandem` read out some forty rings.

  **Its review found the phases of a sequence that alternates with a density left out.** Ions 36 m away were handed on as held, and twelve that had gone were given to a density whose grid they were outside, and were then in no count at all: a warning said "100.00 % of the packet was outside" and the ledger had none launched, held or lost. Both are lost by name now, in their phase.
  One ion alone that left was "an integration ended as MaximumFlightTimeReached"; it is said to have left, and that the time is the run's and not the ion's.

- **A gas is set by its name.** `einzel outline --set transport/gas/mass=helium`, and `helium` typed in the window's box for the mass of a molecule. The window started every gas as nitrogen and said 28.0134, and nothing said that that is nitrogen or what helium's is. The line under the box says which gas a mass is. Seven have names, with
  their polarizabilities, which go with the mass where the model has one and are within 4 percent of NIST's list. Carbon dioxide has none: two values for it are 15 percent apart, and which one a slow ion sees was not settled. The collision cross section does not: it is of one ion in one gas, so it stays and the window says to enter the other.

- **A screen reader is told which phase a control is of.** Every phase in the Sequence tab had a list called "change a setting in this phase", a button called "Remove" and so on, and three phases had three of each. They say the phase, with its number, since two phases may have one name. Found because the script that works the window for these checks could not tell them apart either.

  Its review: a polarizability given in the same command as the gas's name was written over by the name, when the name came second. A name goes first now, whatever the order, and the command says what came with it and what was left that is another gas's: a cross section and a mobility. A gas chosen to be drawn to its ions was given nitrogen's
  polarizability whatever it was, eight times helium's.

- **Whether a gas flows is asked of the gas and not of the ion.** The Knudsen number was the ion's mean free path over the shortest side of the box the field is solved in, and every shipped trap at 0.004 mbar of helium carried a warning that its gas was a
  continuum. An ion is a far larger target than a helium atom: it goes 7 mm there where helium goes 49, between rods 7.5 apart. The gas's own path is taken from its measured viscosity (Berg and Moldover 2012, eleven gases), over the widest space between
  metal on the way from the source to the detector.

  | | Was | Is |
  | --- | --- | --- |
  | `linear-ion-trap`, 0.004 mbar of helium | 0.24 | 6.6 |
  | `lcq-ion-trap`, 0.002 mbar | 0.62 | 6.0 |
  | A funnel at 2 mbar | 0.014 over 1.5 mm | 0.0028 over 11.8 |

  **The question put to the user had been about the length**, slot or bore or box, and a branch that measured every opening along the path is dropped. With the right free path none of the three lengths warns for a trap, and all of them do for a funnel.

  **An ion at rest was never hit.** Printing the two paths side by side showed the ion's as infinite where it stood still. The rate was the cross section times the ion's own speed, and a cooled ion is slower than the helium: `linear-ion-trap-held` reported 0.03 collisions in a flight that
  has 36. It is taken at the speed between the two now, within 2 percent of the average over the gas. The flights were always right, since the sampler draws its own neutrals; it was what a run says of them, and whether `regime.collisions-outrun-rf` is raised.

- **The review of the gas check found it missing from every study, and half wrong about round boxes.** A scan, a search and a project's test of ions flown at 1 mbar gave their figure and said nothing of the gas, which a run of the same model calls outside its validity. They say it now, once, and where the flight's own length
  is not known the collisions are counted over "the longest flight allowed". A round box was taken for as wide as its radius, and a mirrored one for as long as the half that is solved, which made the Knudsen number up to twice too large.

  **"How far the ion goes between collisions" was not that.** It was 1/(n sigma), which only an ion faster than the gas goes. One that has cooled in helium goes a tenth of it, 0.6 mm and not 7 in `linear-ion-trap`. It is the ion's speed over the rate of its collisions now, so the two numbers agree, and counted over 60 ions left to
  the gas they do. In a gas that flows, both are of the speed between the ion and the gas: one carried by a jet had been given the collisions of an ion shot through it.

  **An ion standing in a very fast jet lost collisions.** The rate they are drawn under allowed for the gas's warmth and not its flow. It was flagged when it happened (`collisions.rate-underestimated`), and does not now.

- **An electrode is shaped by its corners**, by dragging them in the picture and as `einzel electrode corner`. The window could make rectangles and disks. A cone, a wedge or a skimmer was written in the model's text, corner by corner.

  A rectangle becomes a polygon and a box a prism as its first corner moves, with the formulas of its sides kept, so the settings that sized it still size it. A new corner is written as the one before it with a shift of its own and not as the middle of its neighbors: then neither of them carries it
  when it is moved. Settings are called by the corner's number, and the number changes when an earlier corner goes; the settings are renamed with it, and a study that names one is warned of.

  Over a thousand corners of the shipped devices were moved, one at a time, and every other corner of every electrode stayed where it was. The validator refused 64 of the moves, nearly all of them in the two Astral models.

  **"Side" showed the end of a ring.** Found by looking at the first cone. An instrument was taken to run along z where its metal is half as wide again as it is long, and any ring is as wide as it is high. The flights count now, and so does the height. Five of the
  seventy shipped models are seen another way for it: the empty round box, two orbital traps and two Paul traps, all of them turned about x.

  The history gave a two-axis move as its second half only, and now gives both.

  **Its review found seven faults, five of them in what a corner shares with the other edits.** A resize says that a hole no longer comes out, and refuses to leave nothing of an electrode; the corners did neither. A corner added after one tied to a formula ended in a null reference, as did a model with a side
  missing. Taking out a corner could give its setting's name to the next one with no word of it, since the check looked at the settings still there. With the corners open, a second box showed the outline seen on its edge.

  **A corner added to a funnel's ring was half way in the first ring only**, 4 mm from where the picture showed it in the twentieth. Where copies differ in shape no one distance is half way in all, so there it is written as a formula of both ends of the edge. Neither end carries it along when it is dragged.

- **An electrode is turned by dragging**, by a round handle off its corner. The card and `einzel electrode turn` could do it, and the picture could turn a detector and not a plate.

  **Which axis is the question a drag cannot be asked**, so it is the one that points most nearly at the viewer. The mouse is read in the plane the handle goes round in and not on the screen, so a turn is right from behind and from a corner, where the circle is an ellipse.
  The tests pull it round by known angles from six sides, and hold the outline to the metal the command then makes, a mirror image's as well.

  **The first look had it on top of another handle.** It stood on the line from the middle out through the corner, which for a plate thirty by four runs along the plate, and so beside the handle of its end. It stands off the corner between the two sides now.

  A box that is turned can no longer be resized, shaped or cut, and those rows went from the card with no word of why. The command says it as the box is first turned.

  **Its review found four faults, each in a case the tests had not drawn.** A lopsided part turned a second time was outlined about the middle of the box round it, 2 mm from the middle its file gives it. A box at 1.5 degrees whose handle was taken hold of and brought back was made square. One that touches the mirror is drawn as one box
  with its image, and lost half of it as it turned; a plain move slid that box one way where the metal goes both. And in an angled view the handle could stand on one that changes the size: it takes the next corner now, held over 64 shapes of box from seven sides.

- **An electrode is turned with its holes**, schema 0.38: `"holesTurn": true`, which `einzel electrode turn` and the round handle write. A tilted aperture plate could not be made in the window, and in a document its hole stayed behind in the instrument's axes.

  **A hole says where it is before the turn, and carries its electrode's turn with it.** So the solver, an ion's strike, the overlap check and a drawing ask it as they did, and none had to change. Without the key a hole is where its numbers put it, to the bit, as every earlier document means it.
  The tests ask 6,000 places and lines of a turned electrode what the square one says of them turned back, for a bore, a ball and a tilted slot, typed and from a file. The field of a plate turned a quarter is that of the plate written the other way round, to 1e-6 V of 100.

  **Two things that were true of a box are not true of one with a hole.** Half a turn on it is not the box it was, so the format takes a whole half turn either way there, and turning by 80 degrees twice no longer goes to -20. And its middle is not where its metal is: `Center` moves off
  a hole through the middle to the deepest metal, for the coarse meshes, and the handle would have gone round that.

  Whether a hole reaches its electrode is asked of the two before the turn. The box round a tilted plate reaches things the plate does not, so a hole that misses would have been let through at some angles and refused at others.

  **Its review found four faults, all of an electrode that stands square and has not always.** A part turned back keeps its angle setting at 0, and a hole cut then was not said to turn: typing the angle again, or scanning it, left the hole behind. Turned about two axes and back about both, a part was still "turned",
  since cos^2 + sin^2 is not 1 to the last bit at 49 of the whole angles up to 180. A hole that follows its plate by a formula of the plate's own angle, which was the way to write one before, would have been turned twice; the command names the setting that turns both. And a box that says its holes turn could not be shaped by its corners.

- **A turned electrode is cut and resized as it stands.** The window drew a tilted plate in an upright box that touched it at four corners, with no square handles, and refused it a hole: it was turned back, changed and turned again. Its outline follows its sides now, each side has its handle, and a hole goes along
  the plate's own axes.

  **A side moves the middle the box turns about.** Written into the model as it is for an upright box, 2 mm on one side of a plate at 25 degrees shifts the side across from it, by 0.4 mm. The box is moved back by the difference, which is half the change less half the change turned, so an edit of one side is two changes in the
  file. The test asks 6,000 places whether they are in the metal, with a hole in the plate and without.

  A hole that does not turn with its box, which a document can have, is along neither's axes, and such a box is still refused both. Its corners are refused too: a prism has no angle in the format.

- **A detector is resized in the picture**, by a square handle off its edge, by typing, and by `einzel detector size --radius-mm`. How large it is decides what a transmission counts, and it was a row under Flight in the list of settings.

  A radius that is a formula stays one, by the rule a move has, so the part of that rule that is not about a direction is `Placement.Change` now and serves both. Seen edge on the ring is a line, so the handle stands off where the view shows it widest.

- **Measure takes the edge of a hole, and the sides of a turned electrode.** An aperture is what a plate is made for, and its width was read off the drawing: 7.9 for 8, with the drawing's corners cut off by up to a cell of its mesh.

  An edge is where two surfaces meet, and the model declares both as distances, so the place is closed in on from the pointer by the two. Nothing in that knows a plate from a rod. Three things in it looked right and were not. The far rim of a hole seen at a slant was taken for the near one.
  A plate seen from its side had the rim of a hole inside it, where nobody can see it. And a face with a hole in it was "slid to the metal beside the pointer", which is the hole's edge a little to one side, and called exact.

  Fault checks then found seven lines no test looked at, and writing the tests found two more faults: of a hole's two ends the hidden one could be nearer the pointer, was refused, and the one in sight was not tried; and the edge of a notch was not found from outside it.

  **It took 45 ms at every move of the pointer on `linear-ion-trap-3d`**, where it had taken 4, since each question projected the whole picture again and an edge asks up to twenty. The triangles are sorted by where on the screen they are once for each place of the camera (`ScreenIndex`), and a move takes 0.5 ms. The two ways are held to the same answer.

- **Any electrode in a volume is turned but a sphere, about one axis after another**: a cylinder, a prism, a swept outline and a box. A rod could lie only along x, y or z, a wedge could not be turned at all, and a plate turned about one axis was refused a second. They take the list of turns a part from a file has had since
  schema 0.23, always about their own middle (schema 0.39). Below the library it is what a tilted box is: the point asked about is turned back. Cutting, resizing, the handles and measuring follow the shape's own axes, as they did a box's.

  **The test of it found metal that had been missed since a hole could be cut in a swept outline.** Where a line first meets a swept outline is found by taking the stretches between its crossings and asking the middle of each, and it was asked of the electrode with its holes. A stretch through a ring's wall with a hole half way along it was open all through, so an
  ion, and an arm of the mesh, went through the metal on either side. No shipped model has a hole in a swept ring. The solver-behavior version goes to 20.

  **The first look at it had two boxes round the rod**, one along its sides and an upright one that touched it at the corners: the picture's own mark of what is selected had never turned. It does now, in a still as well, a mirror image's too. The card lay over the handle the rod is turned by, and in a picture that narrow both
  sides do. It is dragged aside by a bar above it. And the list of axes went back to x after each turn, since a rod turned once can be turned about an axis more.

- **A ring, or a part of one, is added in a volume from the window**: `einzel electrode add --shape ring`, with a radius each side, a length, and two angles for a curved plate. The metal is a rectangle swept about an axis, which the format has had as `revolve`; what it lacked was an axis anywhere but through the
  origin. `centerX`, `centerY` and `centerZ` on one had been read and ignored. They place it now (schema 0.40). Moving it, dragging either radius or either end, turning it and measuring between its ends are the ones the other shapes have.

  **A cylindrical sector analyzer was built with it, and nothing but the window.** Two plates about one center, 24 to 26 and 34 to 36 mm, 90 degrees, 100 eV ions in at one end and a detector 2 mm in radius past the other. One setting drives both plates, by the logarithms of their radii. In a scan it passes
  nothing below 47 V or above 54 and all of 200 ions from 49.5 to 51: an ideal sector of these radii wants 53.7, and the fringe fields start the bend early. On eight times the nodes the flight time moves by 0.17 percent and the transmission not at all.

  **What was in the way.** An ion that flew out had its path drawn from points spread over the whole flight, most of them far outside, and what was left inside was a few straight lines through the metal. It is recorded again only as far as it is drawn. It "ended on left the instrument". The empty box's one plate could not be
  taken out, and the refusal spoke of the solve; it says to add what takes its place first.

  **A place typed in a box took the box away.** The detector's y, typed beside an x that is a formula, has to become a setting of its own, and the row then said "= detectorY, under Instrument". A value that is exactly one free setting, which gives nothing else, keeps its box and sets that setting, in the window and in `einzel outline --set`.
  One that gives anything else as well is still refused, since that would change too and the row would not say so.

  **Check mesh said that a normalized emittance does not move**, whatever it did: 3 percent, beside the plain emittance, which said so. A move under a billionth of the flight's length was taken for none, which is right for where an ion crosses the axis. A normalized emittance is of the ion's speed over light's, and all of it is smaller than that.

- **A magnet is added, moved and removed in the window, and as `einzel magnet`.** The engine has had one since schema 0.15, and it could be had only by writing the model's text; the window did not draw it, so an ion turned in empty space. One added with nothing said is on the ions' way and
  turns them by about 30 degrees, by r = mv/qB, and the test holds the flight to the same arithmetic. It is drawn as its box, dragged by an edge, and its card gives the radius.

  **A 90 degree magnetic sector was built with it from the empty flat box, using nothing but the window.** Source and slit 50 mm from the magnet's faces and 0.644 T for a radius of 50: 200 ions of m/z 500 with a spread of angles of 1 degree meet at the slit, where Barber's rule puts them. Scanned in m/z through a slit of
  1 mm, half get through at 495.3 and at 505.5; the first-order dispersion of such a sector says 495.1 and 505.3.

  **What was in the way.** The picture cut off the top of the magnet, framed by two corners of a box that has eight. The energy scale ran from 99.999999999567 to 100 eV and colored the paths by it: a magnet changes no energy, and what differs by under a part in a million is one value now. Magnet 1 had its settings under
  "field 2", since the box the electrodes are in is a field too; a figure or a stored study knows only that number, so the list says which it is.

- **A magnet is made larger or smaller by a handle at each side**, and by `einzel magnet resize`. The rule is a move's: a side given by a formula keeps it. A side pushed past the one across from it stops a step short, as a detector's edge does past its middle.

- **A velocity filter was built from the empty flat box in the window, and there was no figure to set it by.** Two plates at 20 V each way, 18 mm apart, and a magnet across them: such a filter is right when the ion comes out where it would have with neither on,
  and none of the 25 figures said where an ion lands. `landingX`, `landingY` and `landingZ` do, of one ion or of the middle of a cloud's.

  **It is not where the arithmetic puts it.** A field of E over the ion's speed is 0.358 T, and the ion then lands 4.25 mm off. Searched for, it is 0.411. The plates' field reaches past their ends and the magnet's stops with them, so the plates push for longer than the magnet pushes back.

  **An answer could not be used.** The search for the best value has a button that puts it in the model, and the search for a crossing had none, so 0.41123 had to be read off and typed under another tab. It has the same button now.

  **What was refused was explained in commands.** "Run 'einzel scan' over the same range first", in a window with a Scan tab. Each command a message can name has its place in the window now, `Words.Places`, and a test reads the engine's source for every one it names and the window's for each place.

  A single ion's landing in a gas carried no word of being one history, and Check mesh judged it as though it were more: what the flight time had been given and the new figure had not. Results listed its figures by the alphabet, an energy plateau before the flight time.

- **A curved plate is made longer or shorter by dragging either end round its axis**, and by `einzel electrode resize --face begins|ends --grow-deg`. Its two radii and its two flat ends had handles, and how far round it goes, which is what a sector is built for, had two boxes in the
  settings. It was refused as having no such side. The end goes where the mouse is seen from the axis, so more than half a turn can be taken in one drag, and it stops a degree short of closing: a whole ring has no end to open it again by.

  A plate turned out of its plane is held by the middle of its box, and that middle moves as the plate grows. It is moved back by what the other end would have gone, as for a side.

  An angle is a number of half turns in the file, or a formula over settings in degrees. The rule a side is moved by finds the setting there too, once it is told that what it is looking for is not a length. The one line that changed a setting by "meters" whatever it was a number of threw for these, inside a
  catch that takes a throw for "this setting does not do", so every plate got a new setting beside the two it had. The test asks which setting was changed, and not only where the metal went.
