"""A cloud held at the slot under its own charge, then extracted: does the charge widen the peak?

Usage, in an empty run folder:

    python with_charge.py <out-dir> <name> <mass> <ions in the trap> <trajectories> <hold, us> [RF, V peak to peak] [lpScale]

Writes the model that gen_cycle.py writes, with the injection and transfer left out: the ions start at the slot
as a 300 K cloud, are held for `hold`, and are extracted at +/-900 V. With one ion in the trap they do not push on
each other, which is the control. The cloud starts at about the size it settles to. The low-pressure region is at about
1e-2 mbar (lpScale=11, unless told otherwise), five times the cycle's, so that it settles in 0.1 ms and not in several: compare a run
with its control and not with a cycle. All the ions are of one mass; an instrument's are a mixture.
"""

import json
import pathlib
import subprocess
import sys

folder, name, mass, population, ions, hold = (*sys.argv[1:4], int(sys.argv[4]), int(sys.argv[5]), float(sys.argv[6]))
rf = float(sys.argv[7]) if len(sys.argv) > 7 else 1000.0
gas = float(sys.argv[8]) if len(sys.argv) > 8 else 11.0
FREQUENCY = 3.7  # MHz, the template's: the hold is a whole number of cycles, so the switch-off stays at a peak

here = pathlib.Path(__file__).resolve().parent
subprocess.run([sys.executable, str(here / "gen_cycle.py"), folder, name, f"mass={mass}", f"rfVpp={rf:g}", "settle=1480.0",
                f"lpScale={gas:g}", "aux=10", "plate=-10000", "pulse=900", f"ions={ions}"], check=True)
path = pathlib.Path(folder) / f"{name}.json"
model = json.loads(path.read_text(encoding="utf-8"))

# Millimeters, rms: 300 K in this RF, then roughly swollen by up to 1e5 ions and by more.
SIZES = {"195": (0.040, 0.055, 0.085), "524.3": (0.062, 0.080, 0.120), "1522": (0.105, 0.140, 0.200)}
if mass not in SIZES:
    sys.exit(f"mass is one of {', '.join(SIZES)}, not '{mass}'")
size = SIZES[mass][0 if population <= 1 else 1 if population <= 100000 else 2] * 1000.0 / rf

model.pop("record", None)  # Planes are not recorded for ions that push on each other.
model["source"] = {
    "position": {"expression": ["0", "0", "slotZ"], "unit": "mm"},
    "direction": {"value": [0, 0, 1]},
    "accelerationPotential": {"value": 0, "unit": "V"},
    "cloud": {"ions": ions, "temperature": {"value": 300, "unit": "K"},
              "transverseSpread": {"value": round(size, 4), "unit": "mm"},
              "longitudinalSpread": {"value": 0.4 if population <= 1 else 0.6, "unit": "mm"},
              "seed": 11, "population": max(population, 1)}}
phases = model["sequence"][-3:]
phases[0]["duration"] = {"value": round(hold * FREQUENCY) / FREQUENCY, "unit": "us"}
model["sequence"] = phases
model["transport"]["maximumFlightTime"] = {"value": sum(p["duration"]["value"] for p in phases), "unit": "us"}
if population > 1:
    model["transport"]["spaceCharge"] = "direct"
path.write_text(json.dumps(model, indent=2), encoding="utf-8")
