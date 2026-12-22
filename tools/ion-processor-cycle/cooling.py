"""How warm the ions are along the trap as they gather at the slot, from a run made with cooling=1.

Usage: python cooling.py results/<name>.crossings.csv <mass> [window in us]

An ion of a gas at temperature T crosses a plane with a mean squared speed through it of 2 kT/m, twice
that of the ions found at one instant, because a fast ion crosses more often. So T is the mean of
vz squared over the crossings, times m / 2k. Read over windows of the cycle's time.
"""

import csv
import sys

import numpy as np

mass = float(sys.argv[2]) * 1.66053907e-27
window = float(sys.argv[3]) if len(sys.argv) > 3 else 500.0
rows = [(float(r["time_us"]), float(r["vz_m_per_s"]), int(r["ion"])) for r in csv.DictReader(open(sys.argv[1], encoding="utf-8")) if r["plane"] == "atSlot"]
if not rows:
    sys.exit("nothing was recorded at 'atSlot': generate the cycle with cooling=1")
t, v, ion = (np.array(c) for c in zip(*rows))
print("from us   crossings   ions   T along the trap, K   from the slower half, K")
for start in np.arange(0, t.max(), window):
    k = (t >= start) & (t < start + window)
    if k.sum() < 50:
        continue
    warm = (v[k] ** 2).mean() * mass / 2 / 1.380649e-23
    # Crossings of a gas in equilibrium have vz squared spread as an exponential, whose median is ln 2 of its mean.
    core = np.median(v[k] ** 2) / np.log(2) * mass / 2 / 1.380649e-23
    print(f"{start:7.0f} {k.sum():11d} {len(set(ion[k])):6d} {warm:15.0f} {core:25.0f}")
