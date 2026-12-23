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
  5. switch off the side RF, with the pulse on the Pull (negative) and the Push (positive):
     `pulse`, 500 V each unless told otherwise. The paper gives 500 V in its Figure 6, "500 to
     1000 V" and, for the Push and Pull it describes, 900 V in its text.

  The 4 kV lift is left out, since it moves the whole low-pressure region together. `heights`
  records the packet at planes on its way out, and `energy` is what the stack is to give it.
- **Ions.** m/z 524 injected at 10 eV through the entrance, born over the first 300 µs.
- **Detector.** A plane 1 mm into the Pull's slot. A further plane behind the entrance catches
  ions that leave backward.

`analyze.py` prints where the ions ended, the axial width of the packet that went out through
the slot as 6σ (the paper's measure), and its arrival time at the slot plane after the pulse.

```
python tools/ion-processor-cycle/gen_cycle.py runs/models c524 mass=524.3 rfVpp=1000 lpScale=2.2 settle=9250.0 aux=10 plate=-10000 pulse=900
cd runs && einzel run models/c524.json && python ../tools/ion-processor-cycle/analyze.py models/c524.json
```

That is the cycle the Figure 7 comparison below settled on: the RF switched off at a peak of its
voltage (`settle=9250.0`), the stack at its focus, the entrance closed after injection (the
default). For m/z 1522 add 5 ms of settling: `settle=27750.0`. With `pulse=500` the focus is at
`plate=-4550`.

## Corrected on 2026-12-22

Three things in the runs this page first reported were wrong, and every width at the detector in
them was measured with all three. They are kept below under "Earlier runs" for what still holds;
the numbers to use are the ones in this section.

- **The ions did not have 10 keV.** The opening in the stack's first plate was wide and the volume
  ended half a millimeter above it, so the potential on the ions' path was about half the plate's:
  they reached the detector with **5.6 keV**. The stack is now solved a further 4 mm up, to an ideal
  grid where the uniform field begins, and the ions arrive with 9,997 eV.
- **The pulse was the weaker of the two the paper gives.** +/-500 V is Figure 6's; the text gives
  +/-900 V for the Push and Pull. The thermal width goes inversely as the pulse.
- **The V in the Pull ended where the slot ends**, a pocket whose end walls squeezed the packet along
  the trap. The paper draws a long open trench, and the template now has it.
- And the gas went on outside the trap at the trap's pressure, so ions met it on the way to the
  detector. It now falls to a hundredth outside the plates.

### Against the paper's Figure 7, at 10 keV

Full cycles, 384 ions each, the RF switched off at a peak of its voltage, the stack at its focus for
each pulse, 5 ms more settling for m/z 1522. The model has no detector in it; the paper's widths have
its 1.25 ns taken out. Two readings of each peak are given, the smoothed histogram's full width at
half maximum and the width of the Gaussian with the same middle half, since they differ by up to 14
percent and neither is better.

| m/z | RF, V peak to peak | at the detector | +/-900 V: smoothed / middle half | +/-500 V | paper |
| --- | --- | --- | --- | --- | --- |
| 195 | 500 | 376 | 1.07 / 1.05 ns | | 1.42 ns |
| 195 | 1000 | 367 | 1.03 / 1.02 | 1.88 / 1.80 ns | 1.22 |
| 524 | 500 | 313 | 1.94 / 2.21 | | 3.0 |
| 524 | 1000 | 371 | 1.77 / 1.81 | 3.29 / 3.27 | 2.58 |
| 524 | 1750 | 372 | 2.01 / 1.92 | | 2.3 |
| 1522 | 1000 | 326 (325 at +/-500 V) | 2.75 / 2.93 | 4.76 / 5.14 | 5.27 |
| 1522 | 2000 | 371 | 3.17 / 3.15 | | 4.9 |
| **turn-around alone** | | | 1.05 / 1.73 / 2.94 at the three masses | 1.91 / 3.13 / 5.32 | |

**The model's peak is the turn-around time at either pulse**: a packet of no size at 300 K, extracted
with no gas and no RF (the last row, 1500 ions at +/-900 V and 400 at +/-500 V), has the same width as
the full cycle.

**The paper's widths lie between the two pulses for m/z 195 and 524, and at the weaker one for 1522.**
The paper gives "500 to 1000 V" for the extraction and does not say which its Figure 7 was taken at. A
turn-around time goes inversely as the pulse, so at 1000 V of RF the three would ask for about 780,
620 and 480 V. No one pulse gives all three. The paper's widths grow by 4.3 from m/z 195 to 1522 where the
square root of the mass, which a turn-around follows, grows by 2.8.

**Nor do the model's peaks narrow as the RF is raised.** The paper's do, by 14 percent from 500 to
1000 V at m/z 195 and by 23 from 500 to 1750 V at m/z 524. The model's changes, -4 percent and +4, are
inside its scatter.

**A deeper cloud widens the peak.** At the focus the packet's depth along the extraction does not
matter to first order; past a tenth of a millimeter it does. Extractions of a 300 K packet at +/-900 V,
1500 ions, smoothed width:

| depth, rms | 0 | 0.1 mm | 0.2 | 0.3 | 0.4 | 0.5 |
| --- | --- | --- | --- | --- | --- | --- |
| m/z 195 | 1.05 ns | 1.15 | 1.26 | 1.40 | 1.70 | 2.11 |
| m/z 524 | 1.73 | 1.89 | 2.06 | 2.29 | 2.79 | 3.46 |
| m/z 1522 | 2.94 | 3.22 | 3.51 | 3.90 | 4.76 | 5.90 |

A 300 K cloud in this RF is 0.040, 0.062 and 0.105 mm deep at 1000 V (`switch_off.py`, its last column),
where the paper's widths would take 0.16, 0.36 and 0.44.

**The ions' own charge widens it too, by about as much as is missing, and in the wrong pattern.** None of
the cycles above has space charge. `with_charge.py` holds a cooled cloud at the slot with its members
pushing on each other, then extracts it. The paper traps up to about 170,000 ions (its Figure 11) and does
not say how many Figure 7 had. Smoothed width / middle half, +/-900 V, 300 to 600 trajectories:

| m/z | RF | no charge | 50,000 ions | 170,000 ions | paper |
| --- | --- | --- | --- | --- | --- |
| 195 | 1000 V | 1.02 / 1.02 ns | 1.52 / 1.51 | 2.03 / 1.93 | 1.22 |
| 524 | 1000 V | 1.90 / 2.03 | 2.29 / 2.23 | 2.47 / 2.48 | 2.58 |
| 1522 | 1000 V | 3.71 / 3.79 | 3.95 / 4.30 | 4.66 / 5.17 | 5.27 |
| 195 | 500 V | 1.14 / 1.15 | 1.27 / 1.27 | | 1.42 |
| 1522 | 2000 V | 2.82 / 3.22 | 3.91 / 3.92 | | 4.9 |

At 170,000 ions m/z 524 is on the paper's width and 1522 near it, and 195 is two thirds too wide; at 50,000
m/z 195 is still too wide and the other two are not wide enough. And more RF does not narrow a charged
peak: at 50,000 ions m/z 195 goes from 1.27 to 1.52 ns where the paper's goes from 1.42 to 1.22. But
here every ion in the trap has one mass, and the paper says that in a mixture the heavy ions sit outside the
light ones.

**A mixture gives the light peak its width, and the others part of theirs.** `mixture.py` puts the three masses
in the trap together on 200 trajectories each, held 200 us, and extracts them. Runs with different
random numbers, so that each figure is a mean with its standard error (smoothed / middle half, ns, at 1000 V):

| m/z | no charge | 16,667 of each, 3 runs | 50,000 of each, 6 runs | 85,000 of each, 3 runs | paper |
| --- | --- | --- | --- | --- | --- |
| 195 | 1.02 / 1.02 | 1.14 ± 0.11 / 1.15 ± 0.09 | 1.22 ± 0.09 / 1.23 ± 0.05 | 1.47 ± 0.08 / 1.38 ± 0.09 | 1.22 |
| 524 | 1.90 / 2.03 | 2.16 ± 0.18 / 2.23 ± 0.08 | 2.26 ± 0.06 / 2.24 ± 0.04 | 2.24 ± 0.15 / 2.27 ± 0.11 | 2.58 |
| 1522 | 3.71 / 3.79 | 4.65 ± 0.55 / 5.20 ± 0.32 | 4.38 ± 0.16 / 4.85 ± 0.18 | 4.73 ± 0.29 / 5.07 ± 0.17 | 5.27 |

At 50,000 of each m/z 195 is on the paper's width; m/z 524 is 12 percent under it, and 1522 is 8 to 17. More ions
widen m/z 195 past it and do not bring the other two up. Against as much charge of its own kind (170,000 ions, the
table above) m/z 195 is 1.22 where it was 2.03: it lies inside the heavier ions' clouds and is spared. Half of the six
runs start from clouds at about their swollen size and half from clouds at their size with no charge; m/z
195 is 1.07 from the first and 1.37 from the second, so 200 us is not quite long enough to forget the start.
At the cycle's own gas, held 600 us, two runs give 1.38 ± 0.14, 1.87 ± 0.11 and 4.54 ± 0.29.

An earlier version of this page had two runs, 1.26 and 1.51 ns at m/z 195 and 1.64 and 2.33 at 524, and said they
differed by more than counting 200 ions explains. The six above scatter by 0.1 to 0.3 ns at
those two masses. The 1.64 is under every one of them and was a low draw.

**With charge the peaks do not narrow as the RF is raised, and the paper's do.** 50,000 of each, four runs at 500
and at 1750 V; beside them one mass at a time with no charge, 600 ions, at the same gas:

| m/z | | 500 V | 1000 V | 1750 V |
| --- | --- | --- | --- | --- |
| 195 | no charge | 1.14 | 1.02 | 0.94 |
| | mixture | 1.20 ± 0.02 | 1.22 ± 0.09 | **1.93 ± 0.06** |
| | paper | 1.42 | 1.22 | |
| 524 | no charge | 2.00 | 1.90 | 1.75 |
| | mixture | 2.50 ± 0.22 | 2.26 ± 0.06 | 2.47 ± 0.07 |
| | paper | 3.0 | 2.58 | 2.3 |
| 1522 | no charge | 5.31 | 3.71 | 3.05 |
| | mixture | mostly lost | 4.38 ± 0.16 | 4.08 ± 0.18 |
| | paper | | 5.27 | 4.9 at 2000 V |

**Without charge the held clouds do narrow**, by 11 percent from 500 to 1000 V at m/z 195 where the paper's go by 14, and by
12 from 500 to 1750 V at m/z 524 where the paper's go by 23: a stronger RF holds a shallower cloud. Charge undoes
that at m/z 195, the lightest and most tightly held, whose density goes up fastest. Where the widening comes
from, m/z 195 on its own, 50,000 ions or none, 300 trajectories, one run each (about 0.1 ns at 500 V and 0.2 at 1750, by bootstrap):

| | 500 V | 1750 V |
| --- | --- | --- |
| no charge, a swollen cloud extracted at once | 1.47 / 1.43 | 1.03 / 1.10 |
| charge, the same cloud extracted at once | 1.44 / 1.50 | 1.26 / 1.28 |
| charge, held 100 us and then extracted | 1.27 / 1.27 | 1.78 / 1.84 |
| the same on 900 trajectories | 1.16 / 1.24 | 1.83 / 1.78 |

At 1750 V the push on the way out adds about 0.2 ns and the hold another half. **It is not the few trajectories
standing for many ions**: at 1750 V 100, 300, 600 and 900 of them give 1.84, 1.78, 1.87 and 1.83. **The held cloud is
hot.** Stopped at the pulse, and again 50 ns later with no pulse, 300 trajectories, along the extraction:

| | depth, rms | temperature |
| --- | --- | --- |
| 500 V, no charge | 0.073 mm | 360 K |
| 500 V, charge | 0.092 | 350 |
| 1750 V, no charge | 0.031 | 420 |
| 1750 V, charge | 0.039 | **690** |

Each temperature is good to about 8 percent. A turn-around goes as the square root of the temperature, so 690 K is 1.6 ns at m/z 195, and
with the 0.2 of the push that is the width. A deeper cloud is not the reason: it would take 0.4 mm. Ions that push on each other
in a strong RF take energy from it, and the gas here, five times the cycle's, does not carry it off as fast; the
paper's gas would do so more slowly still.

**And at 500 V charge empties the trap of m/z 1522.** With 50,000 of each held together 11 to 23 of its 200 ions reach the
detector, most of the rest lost to the Push and the sheets during the hold; on its own with no charge 395 of 600 do, and
at 1750 V all of them.

So the ions' charge accounts for the size of the paper's peaks at 1000 V, for m/z 195 altogether and for the others in part, and not
for how they change with RF. One thing that would is a load that falls as the RF is raised, and the paper does
not give the loads. The equal thirds are a choice too.

Four things to know about all of these runs. The gas is at about 1e-2 mbar, five times the cycle's, so that a cloud
settles in a tenth of a millisecond, and that alone takes m/z 1522 from 2.75 to 3.71 ns: compare a row with
its own first column and not with the cycles. The widening is the cloud's and not the push on the way out:
extracted at once after a quarter of a microsecond, 50,000 ions against two gave 1.43 against 1.31 ns at m/z
195, and no widening at 1522. The charged packets are 4 to 6.6 mm long (6 sigma) where the paper measures
2.4. And m/z
195 had settled: 50,000 ions held 300 us and not 100 give 1.44 / 1.43 ns where they gave 1.52 / 1.51.

An earlier version of this page dismissed charge from a sum on paper, which asked how many ions it takes to
swell a cloud to the depths above and found several times the paper's load. The runs do not bear that out.

**The ions are cool when it matters.** `cooling=1` and `cooling.py` give the temperature along the trap:

| | 2-3 ms | 3-4 | 4-5 | 5-6 | 6-7 | 8-9 | 11-11.5 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| m/z 195 | 2,995 K | 519 | 519 | 383 | 315 | | |
| m/z 524 | 6,515 K | 4,001 | 2,004 | 1,339 | 729 | 335 | 307 |

At the pulse, 6.5 ms in, m/z 524 is still at about 700 K along the trap, 430 K read from its slower
half. Given 5 ms more it is at room
temperature and the packet is shorter, 2.40 mm (6 sigma) against 3.95, where the paper measures 2.4 with a
shorter trapping electrode. **The peak's width is the same either way**, 1.87 ns against 1.77: motion
along the trap does not reach the arrival time. That one run says nothing about the other two directions.

**What is open.** Which pulse, and how many ions, Figure 7 was taken at; what makes the paper's peaks narrow as the RF is
raised, which these charged clouds do not; and the field at the ions, which rests on electrode shapes read
off drawings. The losses at low RF are the diaphragm's: 51 of 384 at m/z 524 and 500 V, 49 at m/z 1522 and
1000 V, against 5 to 8 at the higher voltages.

## Earlier runs (2026-12-20 and 21)

Measured before the corrections above. What they say about gathering the ions, the losses and the
packet's length along the trap does not depend on them. Widths at the detector do. So do the plate voltages
(-9 kV here is -4.55 kV at the true 10 keV) and what is said here about which masses the paper's peaks
are narrower than the turn-around for.

### Runs so far (2026-12-20)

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

### The accelerating stack and the time focus

The paper measures arrival spreads 50 mm away, after a stack of apertured plates on a
resistive divider that takes the ions to 10 keV, with its first voltage (HV1) and the
detector's (HV2) set for a first-order time focus. The generator now has a stack: a plate a
millimeter above the Pull with an opening over the slot (`plate`, its potential at
extraction), the volume's top face a mirror, and a uniform field above it to a detector at
50 mm. `extractOnly=1` writes the extraction alone - no gas, no RF, the pulse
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

### Against the paper's Figure 7

Full cycles with the stack at the focus (`flare=2.2 set.toothTop=4.5 plate=-9000`, with run c's gas, settle and sheet voltage, 96 ions each, before the entrance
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
| 524 | 1750 | 93 | 2.88 mm | 2.06 ns; 3.41 with 384 ions (below) | 2.3 ns (its simulation 2.5 at 1250) |
| 1522 | 750 | 48 | 25.5 mm | 16.2 ns | 5.65 ns |
| 1522 | 1000 | 61 | 28.7 mm | 22.5 ns | 5.27 ns |
| 1522 | 1500 | 70 | 28.6 mm | 34.9 ns | 5.1 ns |
| 1522 | 2000 | 69 | 25.9 mm | 11.9 ns | 4.9 ns |

**For m/z 195 and 524 the model lands within 1.1 to 1.6 times the paper's widths**, the ratio largest
for m/z 195. At 96 ions a point's FWHM carries a scatter of roughly 15 percent, which is the size
of the zigzag in the m/z 524 series: whether that mass narrows with RF as the paper's does cannot be
read from it, and with 384 ions it does not (2.84 ns at 1000 V, 3.41 at 1750).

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
deconvolved widths and m/z 524 and 1522 within 0.9 to 1.5 times, **given four things the paper does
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

### Refining the model (2026-12-21)

Run with `run_queue.py`, which works through a list of models one after another and logs each (a run
that fails is logged with the reason and tried again the next time the queue is started), on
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

**The model's width is the turn-around time of ions at room temperature.** A packet with no size at
all, at rest on average but at 300 K, extracted with the paper's +/-500 V and the stack at its focus:

```
python tools/ion-processor-cycle/gen_cycle.py runs/models turn195 extractOnly=1 mass=195 temperature=300 spread=0.000001 ions=400 plate=-9000
```

and the same with `mass=524.3` and `mass=1522`. Beside it, full cycles with the RF switched off at a
peak of its voltage, and the paper's widths with its detector taken out, at the same voltages:

| m/z | turn-around alone | RF | full cycle | paper | paper over turn-around |
| --- | --- | --- | --- | --- | --- |
| 195 | 1.99 ns | 1000 V | 1.87 ns (384 ions) | 1.22 ns | 0.61 |
| 524 | 3.26 ns | 1000 V | 2.84 ns (384 ions) | 2.58 ns | 0.79 |
| 524 | 3.26 ns | 1750 V | 3.41 ns (384 ions) | 2.3 ns | 0.71 |
| 1522 | 5.55 ns | 1000 V, 7.5 ms settle | 5.04 ns (96 ions) | 5.27 ns | 0.95 |
| 1522 | 5.55 ns | 2000 V, 7.5 ms settle | 5.82 ns (96 ions) | 4.9 ns | 0.88 |

The turn-around goes as the square root of the mass (1 : 1.64 : 2.79), as it must, and the full
cycles sit on it. A width read off a smoothed histogram still scatters by 9 to 14 percent at 384 ions
(resampling the runs); 2.3548 times the standard deviation of the arrivals within 5 ns of the median
is steadier, and gives 1.87 ns in the cycle against 1.92 alone at m/z 195, and 3.32 and 3.30 against
3.14 at m/z 524. So the packet's size along the extraction is focused away, and what is left is how
fast each ion happened to be moving when the pulse came.

**The earlier 2.06 ns for m/z 524 at 1750 V was a bad reading, not a narrow packet.** It is 37 percent
under the turn-around, which nothing in the model should allow. The middle half of that same run's 93
arrivals gives 3.12 ns; a spike at the top of so sparse a histogram gave the half maximum 2.06. Drawn
from the 384-ion run, 1 group of 93 in 400 reads as narrow, and it was the narrowest of the twelve
points of its series.

**An ideal trap says the same, and accounts for the switch-off scan.** `switch_off.py` works out how
fast ions at 300 K move along the extraction once the RF is off, for an ideal quadrupole of this size
with the top and bottom switched off half a cycle before the sides. Switched off at a peak, the speed
is the thermal one to 0.3 percent for every mass and voltage here, so the RF neither narrows the peak
nor widens it. Switched off later it is faster: at m/z 195 and 1000 V by 1.10 / 1.20 / 1.30 / 1.37 / 1.39
at 0.05 to 0.25 of a cycle, where the full cycles gave 1.10 / 1.24 / 1.35 / 1.44 / 1.45. The widening at
the zero crossing is the ions' fast RF motion, carried into the pulse. (The size of it rests on how
strong a quadrupole the wedges make, a guess of 0.8 of an ideal one; 0.6 to 1.0 gives 1.27 to 1.55.)

**What is open is that the paper's peaks are narrower than this, for two of the three masses.** m/z 195
and 524 are both under the turn-around time in the model's extraction field (about 2.7 x 10^5 V/m at
the ions, from the first row), and m/z 1522 is about at it. A stronger field narrows all three by one
factor, and the last column asks for a different one at each mass and voltage. The paper's widths
also fall as its RF voltage rises, which a turn-around at one temperature does not do. Not settled:
whether the real field at the ions is stronger than the one these guessed electrode shapes give; whether
a detector response is taken out in quadrature correctly for the narrowest peaks; and what makes a
light ion, or a higher RF voltage, gain more than a heavy one or a lower.
