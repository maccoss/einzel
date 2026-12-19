# Einzel v26.2.0 release notes

The first public release. Einzel is an open-source ion-optics program, meant as an open
replacement for SIMION: describe electrodes and voltages, solve the field, fly ions, in
vacuum or in gas. You can drive it from a window, from a command line, or through an AI agent.

## Install

- **Windows**: download `MacCossLab.Einzel-stable-Setup.exe` and run it. No administrator
  rights are needed and .NET is included. The installer is not code-signed yet, so Windows
  SmartScreen warns the first time: click *More info*, then *Run anyway*.
- **Linux and macOS, or Windows without an installer**: unpack the archive for your platform.
  Install the .NET 10 runtime first.

Then follow [the first-lens tutorial](https://github.com/maccoss/einzel/blob/main/docs/tutorial-first-lens.md).
If you know SIMION, start with
[Coming from SIMION](https://github.com/maccoss/einzel/blob/main/docs/coming-from-simion.md).

## What it does

- **Fields** in a cross-section, around an axis, or in a full 3-D volume. Electrode surfaces
  fall where you put them rather than on the nearest grid point, so a round rod is round.
  A structure driven by RF is solved once however long it runs.
- **Electrodes** from simple shapes with holes cut in them, from outlines, or from parts drawn
  in a CAD program and read from STEP or STL files.
- **Ions** flown one at a time or as clouds with a temperature, a size, an energy spread and a
  launch window; several masses or several starting points in one model; through magnetic
  fields, declared or read from a file; pushing on each other, with the charge they induce on
  the electrodes in 3-D models.
- **Gas**, from single collisions in a trap to funnels and mobility cells at millibars, where
  the ions are computed as a density because individual paths stop meaning anything. Gas flow
  and pressure can be read from files.
- **RF and timing**: sine, square and custom waveforms, several generators on one structure,
  and timed sequences with voltage ramps, for traps and pulsed extraction.
- **Answers with their uncertainty**: resolving power, transmission with every lost ion
  listed by what it hit, peak shapes, emittance, secular frequencies. Every number carries its
  units, an interval and any warning that applies to it.
- **Design studies**: scans, tolerance studies, finding a stability edge, and two optimizers.
- **Pictures**: a 3-D window to turn, edit and fly a model in, and the same pictures from the
  command line, with section drawings in SVG and PDF. In the window, a drag turns the
  instrument about the spot under the cursor, so a detail you have zoomed in on stays put;
  the wheel zooms toward the cursor; Ctrl-drag, or **Zoom box** and a drag, enlarges a
  rectangle; a double click on the instrument centers and enlarges that spot, and on the
  background fits it all again; right-drag or Shift-drag moves the picture; **Picture only**
  hides the side panels. Click an electrode to see its name and what it holds, and to hide it
  (`einzel render still --hide` on the command line). **Cut** opens the instrument on a plane you
  can slide and colors the plane by the potential there (`--cut`). Hover over the gesture hint in the toolbar for the list.

It ships 23 device templates (lenses, quadrupoles, funnels, linear, 3-D and orbital traps, a
trapped-ion-mobility analyzer, reflecting time-of-flight analyzers) and 44 worked examples.

## How it was checked

There is no SIMION license behind this, so nothing here has been compared with SIMION
directly. Instead, each example's expected answer is a formula, a published value or an exact
rule, never a number this program once produced, and all 44 are run on every change. Published
instruments are reproduced against published figures: the stability limit of a quadrupole with
round rods, the best rod ratio, the peak widths of a linear ion trap, the transmission curve of
an ion funnel.

## Known limits

- **New, and little used by anyone but its authors.** Check an answer you intend to rely on at
  two mesh sizes.
- **The window has been looked at on Windows only.** It is built and tested on Linux without a
  display. macOS is untested and its archives are not notarized. If you run it on either,
  please say how it went in
  [issue 38](https://github.com/maccoss/einzel/issues/38).
- **No insulators.** Ceramics and other dielectrics are not part of the field solve.
- **In 3-D models, the potential within a tenth of a cell of an electrode's edge** can read a
  few percent above what is applied, which matters only to an ion about to strike it.
- **Python extensions are not confined.** They run as a separate program, but can open network
  connections and read your files, and the program says so each time.
- **The model format may still change.** Every earlier version still opens, and a test holds
  that.

The full record of what was built, and how each piece was measured, is in
[the changelog](https://github.com/maccoss/einzel/blob/main/docs/changelog.md).
