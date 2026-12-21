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
  1. inject and cool, 1.5 ms: the high-pressure region 3 V below the low-pressure one, wedges +3 V;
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
python tools/ion-processor-cycle/gen_cycle.py runs/models ipc-b stem=2.5 lpScale=2.2 settle=9250.25 aux=10
cd runs && einzel run models/ipc-b.json && python ../tools/ion-processor-cycle/analyze.py models/ipc-b.json
```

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

## Not yet comparable with the paper

The arrival spread at the slot plane is not the paper's Figure 7. That was measured 50 mm
away, after an accelerating stack set for a first-order time focus, which removes the part of
the spread that comes from where each ion started. Comparing needs that stack and detector in
the model.
