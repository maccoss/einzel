# The Ion Processor's operating cycle

A study, not a shipped model: the whole trapping, transfer and extraction cycle of the Astral's
Ion Processor, run on the `ion-processor-3d` template's geometry. The paper is Stewart,
Grinfeld, Wagner et al., J. Am. Soc. Mass Spectrom. 35 (2024) 74-81.

`gen_cycle.py` writes a model and its pressure field from the template:

- **Gas.** Nitrogen, Langevin collisions, the pressure along the axis read off the paper's
  Figure 4 as an imported field. `lpScale` raises the low-pressure end; 2.2 puts it at the
  2×10⁻³ mbar the paper's Figure 2 labels that region with.
- **Electrodes.** The low-pressure RF is split into its top/bottom and side amplitudes so it
  can be switched off in the paper's order. Push/Pull pulse potentials are added: the Pull and
  the upper halves of the side electrodes go negative, the Push and the lower halves positive.
- **Phases**, timed in whole RF cycles so the quench lands on a zero crossing of
  cos(2πft):
  1. inject, 350 µs, then cool, 1.15 ms: the high-pressure region 3 V below the low-pressure one,
     wedges +3 V, the entrance raised to `gate` (10 V) once injection ends;
  2. transfer, 2.5 ms: the high-pressure region 1.5 V above, wedges +12 V;
  3. settle, `settle` RF cycles: ions gather at the slot;
  4. switch off the top and bottom RF for half a cycle;
  5. switch off the side RF, with -500 V on the Pull and +500 V on the Push.

  The 4 kV lift is left out, since it moves the whole low-pressure region together.
- **Ions.** m/z 524 injected at 10 eV through the entrance, born over the first 300 µs.
- **Detector.** A plane 1 mm into the Pull's slot. A further plane behind the entrance catches
  ions that leave backward.

`analyze.py` prints where the ions ended, the axial width of the packet that went out through
the slot as 6σ (the paper's measure), and its arrival time at the slot plane after the pulse.

```
python tools/ion-processor-cycle/gen_cycle.py runs/models c524 mass=524.3 rfVpp=1000 lpScale=2.2 settle=9250.0 aux=10 plate=-9000 stackField=24510
cd runs && einzel run models/c524.json && python ../tools/ion-processor-cycle/analyze.py models/c524.json
```

That is the cycle the Figure 7 comparison below settled on: the RF switched off at a peak of its
voltage (`settle=9250.0`), the stack at its focus, the entrance closed after injection (the
default). For m/z 1522 add 5 ms of settling: `settle=27750.0`.

## Runs so far (2026-12-20)

On the template at 0.37 mm cells, release build, about 10 to 20 minutes for 96 ions.

| run | settings | out through the slot | 6σ along the axis | at the slot plane after the pulse | lost |
| --- | --- | --- | --- | --- | --- |
| first | Figure 4's pressure, aux +5 V, settle 1 ms, 48 ions | 24 of 48 | 8.5 mm | 355.6 ns, 2.8 ns rms | 17 on the Pull, spread over 64 mm; 6 out the entrance |
| a | `lpScale=2.2 settle=9250.25 aux=10`, 4.5 mm stem | 79 of 96 | 3.5 ± 0.3 mm | 355.1 ns, 2.8 ns rms | 14 on the Pull at z 103-104 mm; 3 out the entrance |
| b | the same, **2.5 mm stem** | 59 of 96 | **2.1 ± 0.2 mm** | 355.3 ns, 2.5 ns rms | 32 on the Pull at z 103-104 mm; 5 out the entrance |

**The first run did not gather the ions.** Along the axis, the outer sheets at +5 V make a
plateau of only about 0.6 V sloping 0.2 V over 45 mm, and the inner pair a dip about 0.9 V
deep and 5 mm wide at the slot. The ions came over with about 1.2 eV and, at Figure 4's
pressure, had not cooled into the dip.

**With the paper's operating numbers they gather.** That means the 2×10⁻³ mbar label, the
+5 to +10 V it gives for the axial trapping DC, and about 4 ms in the low-pressure region,
lift included. The paper measures a beam 2.4 mm wide (6σ) with a 2.5 mm trapping electrode and
ties the width to the electrode's length. With that electrode, run b gives 2.1 ± 0.2 mm.

**Every lost ion in runs a and b struck the Pull 0.5 to 1.5 mm past the diaphragm.** The
template centers the auxiliary sheets in the region, leaving a gap before they begin. That gap
makes a pocket in the potential between the diaphragm and the sheets, and ions settle in it.
Where the sheets start is not in the paper. Runs c and d, with the sheets starting just inside
the region (`anchor=upstream`), test that.

**Runs c and d** start the sheets just inside the region (`anchor=upstream`, now the
template's layout). The pocket at the entrance is gone: with the 4.5 mm stem 91 of 96 ions
went out through the slot, the one lost striking the Pull at the slot's edge. With the 2.5 mm
stem the sheet is shorter and 10 ions settled in the gap it leaves at the far end instead.
**The width is the cooled core, and a few hot ions inflate a plain standard deviation**:
taken from the middle half of the packet, 6σ is 2.7 mm with the 4.5 mm stem in both runs,
and 1.7 to 2.0 mm with the 2.5 mm stem, against the paper's 2.4 mm measured at a detector.

## The accelerating stack and the time focus

The paper measures arrival spreads 50 mm away, after a stack of apertured plates on a
resistive divider that takes the ions to 10 keV, with its first voltage (HV1) and the
detector's (HV2) set for a first-order time focus. The generator now has a stack: a plate a
millimeter above the Pull with an opening over the slot (`plate`, its potential at
extraction), the volume's top face a mirror, and a uniform field above it to a detector at
50 mm (`stackField`). `extractOnly=1` writes the extraction alone - no gas, no RF, the pulse
on, a packet at rest across the slot spread along the extraction direction by `spread` - so
the stack can be tuned in about 40 seconds a point. Holding the ions' energy at the detector
to 10 keV leaves the plate as the one knob, as in the paper.

**With the template's Pull, no plate potential gives a time focus.** Ions that start deeper
gain more energy and arrive first: 130 ns per mm of starting depth with the plate at -1 kV,
28 with it at -10 kV, never changing sign. The slot as the template draws it is a straight
channel 0.8 mm wide and 5 mm deep through the tooth, field-free, and the ions spend too long
in weak field between the trap's center and the Pull's top. Two changes take the model to a
focus, both guesses:

- **The slot as a V** (`flare`, the V's half-width where the tooth meets its plate), as the
  paper's Figure 2d draws the Pull at the point of extraction. With the plate at -8 kV it
  takes the spread of a 0.1 mm packet from 5.2 to 1.75 ns rms; with the plate at -1 kV it
  does nothing, because then the field outside is too weak to reach in.
- **A shorter tooth** (`set.toothTop`). With the V and the plate at the full -10 kV the
  spread is 2.48 / 0.66 / 0.26 / 0.70 ns rms at a tooth top of 6 / 5 / 4.5 / 4.25 mm: the
  first-order term changes sign between 4.5 and 4.25 mm. At 4.5 mm, scanning the plate at
  10 keV gives 0.94 / 0.30 / 0.20 / 0.33 ns at -6 / -8 / -9 / -11 kV: a focus near -9 kV.

So the model reaches the paper's operating condition only if the extraction electrode is
shallower than Figure 2 seemed to show. How deep the real Pull is at the slot is not published.
**The template now carries both** (`toothTop` 4.5 mm and `slotFlare` 2.2 mm, marked fitted to
this focus), so `flare` and `set.toothTop` are only needed to try other values.

## Against the paper's Figure 7

Full cycles with the stack at the focus (`flare=2.2 set.toothTop=4.5 plate=-9000
stackField=24510`, with run c's gas, settle and sheet voltage, 96 ions each, before the entrance
gate was added). The model's figure is the arrival peak's FWHM from a smoothed histogram, with no
detector response; the paper's is its Figure 7b with the detector's 1.25 ns taken out, read off
the figure.

| m/z | RF, V peak to peak | at the detector | 6σ along the axis | model FWHM | paper, deconvolved |
| --- | --- | --- | --- | --- | --- |
| 195 | 250 | 65 | 2.50 mm | 2.17 ns | 1.75 ns |
| 195 | 500 | 92 | 2.48 mm | 2.99 ns | 1.42 ns |
| 195 | 750 | 93 | 1.14 mm | 2.57 ns | 1.28 ns (its simulation 1.2) |
| 195 | 1000 | 92 | 0.49 mm | 3.41 ns | 1.22 ns |
| 524 | 500 | 74 | 1.67 mm | 4.51 ns | 3.0 ns |
| 524 | 1000 | 91 | 2.42 mm | 4.17 ns | 2.58 ns |
| 524 | 1500 | 90 | 1.34 mm | 4.84 ns | 2.38 ns |
| 524 | 1750 | 88 | 1.25 mm | 3.59 ns | 2.3 ns |
| 1522 | 750 | 23 | 16.9 mm | - | 5.65 ns (its simulation 5.3) |
| 1522 | 1000 | 27 | 16.8 mm | - | 5.27 ns |
| 1522 | 1500 | 26 | 23.1 mm | - | 5.1 ns |
| 1522 | 2000 | 31 | 17.0 mm | - | 4.9 ns |

**The light and middle masses land within a factor of 1.2 to 2.8 of the paper, and the model's
peaks do not narrow with RF amplitude as the paper's do.** At m/z 195 the model widens with RF
(2.2 to 3.4 ns) where the paper narrows (1.75 to 1.2 ns), and the packet's own size along the
axis does shrink with RF (2.5 to 0.5 mm), so the width is added in the quench or the extraction,
not in the trap. Candidates under test: the RF is switched off at a zero of its voltage, where
the ions' fast RF motion is quickest, and for half a cycle the side RF is on while the top and
bottom are off.

**When the RF is switched off decides most of the width.** At m/z 195 and 1000 V peak to peak,
the same cycle three ways:

| quench | FWHM |
| --- | --- |
| top and bottom at a zero of the RF voltage, the sides half a cycle later (the batch above) | 3.41 ns |
| all four at once, at a zero | 4.22 ns |
| top and bottom at a peak of the RF voltage, the sides half a cycle later | **1.77 ns** |

The paper gives 1.22 ns with its detector taken out and 1.75 ns as measured. At a zero of the
voltage the RF field is zero but each ion's fast RF motion is at its quickest, and it carries
that velocity into the extraction; at a peak that motion momentarily stops. The paper says it
quenches at the RF's zero crossing, so either its zero is not the model's - the phase of the
waveform it refers to is not stated - or the model is missing something that makes a zero
better in the instrument. Recorded as open. The staggered order helps either way.

**The series again, with the RF switched off at its peak** (`settle=9250.0`) and the entrance
closed after injection:

| m/z | RF, V peak to peak | at the detector | 6σ along the axis | model FWHM | paper, deconvolved |
| --- | --- | --- | --- | --- | --- |
| 195 | 250 | 65 | 2.16 mm | 2.64 ns | 1.75 ns |
| 195 | 500 | 92 | 2.23 mm | 2.20 ns | 1.42 ns |
| 195 | 750 | 93 | 2.13 mm | 1.83 ns | 1.28 ns (its simulation 1.2) |
| 195 | 1000 | 92 | 1.68 mm | 1.96 ns | 1.22 ns |
| 524 | 500 | 77 | 1.02 mm | 3.80 ns | 3.0 ns |
| 524 | 1000 | 95 | 1.88 mm | 2.81 ns | 2.58 ns |
| 524 | 1500 | 95 | 2.04 mm | 3.42 ns | 2.38 ns |
| 524 | 1750 | 93 | 2.88 mm | 2.06 ns | 2.3 ns (its simulation 2.5 at 1250) |
| 1522 | 750 | 48 | 25.5 mm | 16.2 ns | 5.65 ns |
| 1522 | 1000 | 61 | 28.7 mm | 22.5 ns | 5.27 ns |
| 1522 | 1500 | 70 | 28.6 mm | 34.9 ns | 5.1 ns |
| 1522 | 2000 | 69 | 25.9 mm | 11.9 ns | 4.9 ns |

**For m/z 195 and 524 the model now narrows with RF amplitude as the paper does and lands within
0.9 to 1.6 times its widths**, the ratio largest for m/z 195. At 96 ions a point's FWHM carries a
scatter of roughly 15 to 20 percent, which is the size of the zigzag in the m/z 524 series.

**m/z 1522 is not gathered at the slot** in either batch: the extracted ions are spread over
25 to 29 mm. The heavy ions enter the low-pressure region late, mostly 2 to 4 ms into the cycle,
and an ion of m/z 1522 loses only about 4 percent of its energy a collision with nitrogen,
against about 30 percent for m/z 195, so in the 2 ms left at 2×10⁻³ mbar its axial swing falls
only to about a third. The paper mentions a second capillary for admitting more gas to the
low-pressure region "if required". Both remedies were tried at 1000 V:

| m/z 1522, 1000 V | at the detector | 6σ along the axis | FWHM |
| --- | --- | --- | --- |
| as above | 61 | 28.7 mm | 22.5 ns |
| 5 ms more settling (`settle=27750.0`) | 87 | 1.21 mm | **5.04 ns** |
| the low-pressure region at 1×10⁻² mbar (`lpScale=10`) | 96 | 1.04 mm | 7.26 ns |

More gas gathers every ion but widens the peak, because at that pressure the ions collide during
the extraction itself. More time at the paper's pressure matches it. The heavy series with the
longer settling:

| m/z 1522, settle 7.5 ms | at the detector | 6σ along the axis | model FWHM | paper, deconvolved |
| --- | --- | --- | --- | --- |
| 750 V | 59 | 2.21 mm | 5.74 ns | 5.65 ns (its simulation 5.3) |
| 1000 V | 87 | 1.21 mm | 5.04 ns | 5.27 ns |
| 1500 V | 92 | 1.49 mm | 4.77 ns | 5.1 ns |
| 2000 V | 91 | 1.74 mm | 5.82 ns | 4.9 ns |

So the model reproduces Figure 7 for all three masses, m/z 195 within 1.2 to 1.6 times the paper's
deconvolved widths and m/z 524 and 1522 within 0.9 to 1.4 times, **given four things the paper does
not state**: a Pull that is V-shaped and shallow at the slot, the RF switched off at a peak of its
voltage, the entrance closed as soon as injection ends, and, for the heaviest ions, about twice the
paper's 5 ms cycle in the low-pressure region. The last is the one most worth questioning: the
paper runs at 200 Hz with these masses, so either its ions reach the low-pressure region sooner,
its pressure there is higher than Figure 2's label, or the model cools heavy ions too slowly. At
750 V, 25 of the 96 heavy ions are lost on the diaphragm during settling, where the RF holds them
weakly against its +3 V.

**What these numbers rest on.** 96 ions a point, so a FWHM carries roughly 15 to 20 percent of
scatter; one mesh (the template's 0.37 mm request); trajectories with Langevin collisions, which
at 1×10⁻² mbar is at the top of the range they hold for, and einzel says so on every run; no space
charge; no detector response, which the paper's deconvolution removes from its side.

**m/z 1522 fails**, and the reason is the cycle, not the device: 44 to 48 of 96 ions left
backward through the entrance. During transfer the high-pressure region sits 1.5 V above the
entrance aperture, which was left at ground, and heavy ions, held weakly by the RF, find that
open door. The instrument's injection lens closes after injection (its Figure 6c). Raising the entrance from
the transfer on changed nothing (48 of 96 still left), because they leave 0.4 to 1.1 ms in,
during injection: a heavy ion entering at 10 eV loses about 4 percent of its energy a collision,
makes some 13 collisions crossing the region, and comes back from its far end with about 6 eV.
So the generator now closes the entrance as soon as injection ends: 350 µs of injection with it
open, then 1.15 ms of cooling with it at `gate` (10 V).

## Refining the model (2026-12-21)

Run with `run_queue.py`, which works through a list of models one after another and logs each, on
the template as merged (the V and the 4.5 mm tooth built in). Each full cycle takes about 18
minutes for 384 ions on the template's mesh.

**The mesh is not what the results rest on.** The same runs on a mesh twice as fine in every
direction (`set.cellSize=0.2`: 0.125 x 0.106 x 0.183 mm, the slot about six cells across instead
of three; about three times the cost):

| | template's mesh | twice as fine |
| --- | --- | --- |
| plate voltage at the time focus, 0.1 mm packet at rest | -9 kV, 0.197 ns rms | -9 kV, 0.194 ns rms |
| m/z 195, 1000 V, full cycle, 192 ions | 2.06 ns | 1.81 ns |
| m/z 524, 1000 V, full cycle, 192 ions | 3.46 ns | 3.43 ns |

The arrival time itself moves by about 14 ns of 1.5 us, which no width depends on. The finer
mesh warns of a face beside a plane of its nodes (`mesh.face-beside-node-plane`); the template's
mesh does not. **And the scatter between runs is larger than the earlier tables allowed for**:
m/z 524 at 1000 V gave 2.81 ns with 96 ions and 3.46 ns with 192, so the scans below use 384.

**Nothing about the gas or the guessed sizes near the slot narrows m/z 195.** At 1000 V with the
RF switched off at its peak, 384 ions a point:

| change | peak FWHM |
| --- | --- |
| as set up (`lpScale=2.2`, 4.5 mm stem, 0.6 mm split, 2.5 ms settle) | 1.87 ns |
| gas 1 / 4 / 6 times Figure 4's curve | 1.98 / 1.92 / 2.25 ns |
| inner auxiliary stem 2.5 / 3.5 mm | 1.93 / 2.05 ns |
| gap between the split side electrodes 0.4 / 0.9 mm | 1.81 / 2.28 ns |
| 2.5 / 5 ms more settling | 1.86 / 2.34 ns |

Differences of 0.1 to 0.2 ns are inside the scatter. More gas and a wider split widen the peak;
nothing narrows it.

**When the RF is switched off matters, and the zero crossing is the worst place.** Fractions of a
cycle after a peak of the RF voltage (cos 2 pi f t), the top and bottom first and the sides half a
cycle later:

| switched off at | 0 (peak) | 0.05 | 0.10 | 0.15 | 0.20 | 0.25 (zero) |
| --- | --- | --- | --- | --- | --- | --- |
| m/z 195, 1000 V | 1.87 ns | 2.06 | 2.32 | 2.52 | 2.69 | 2.71 ns |

Monotone, and larger than the scatter. The paper says it switches off at a zero crossing; either its
phase is counted on another waveform than the model's, or something makes a zero better in the
instrument that the model does not have.

**A few percent of the ions arrive late, and gas during the extraction is the likely reason.** Counting
arrivals more than 5 ns after the median: 1.4 / 3.8 / 4.3 / 7.3 percent at 1 / 2.2 / 4 / 6 times
Figure 4's curve, up to about 150 ns late, and none that early in any of the fifteen scans. They
rise with the gas, which is what a collision on the way out would do; no run with the gas switched
off at the pulse was made to prove it. They do not touch the peak's width, but they are why the
plain standard deviation of the arrivals is 4 to 12 ns and why the plain 6 sigma along the axis
overstates the packet: without them m/z 195 at 1000 V is about 0.5 mm long, not 2.5.

**What the model's width is: the turn-around time of ions at room temperature.** A packet with no
size at all, at rest on average but at 300 K, extracted with the paper's +/-500 V and the stack at
its focus (`extractOnly=1`, 400 ions):

| m/z | turn-around alone | full cycle, RF off at a peak | paper, deconvolved |
| --- | --- | --- | --- |
| 195 | 1.99 ns | 1.87 ns (1000 V) | 1.22 to 1.75 ns |
| 524 | 3.26 ns | 2.81 to 3.46 ns (1000 V) | 2.3 to 3.0 ns |
| 1522 | 5.55 ns | 4.77 to 5.82 ns (7.5 ms settle) | 4.9 to 5.65 ns |

The three go exactly as the square root of the mass (1 : 1.64 : 2.79), as a turn-around time must,
and the full cycles sit on them: the packet's size along the extraction is already focused away, and
what is left is how fast each ion happened to be moving when the pulse came. So the model is at its
floor. The paper's widths do not scale that way: 1 : 2.1 : 4.3 from its deconvolved values. With the
extraction field at the ions that the model has (about 2.7 x 10^5 V/m, from the first row), m/z 524
and 1522 agree with the paper and m/z 195 comes out below what any ion at 300 K can give in that
field. A stronger field narrows all three together, so no one field fits all three. What would:
a light ion colder than the gas, which cooling in nitrogen cannot give; a detector response that is
not removed in quadrature the way the paper's deconvolution assumes, which matters most for the
narrowest peak; or the light ions' field at extraction being stronger than the heavy ions', which
nothing in this model distinguishes.
