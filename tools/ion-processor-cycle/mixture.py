"""Three masses held at the slot together, pushing on each other, then extracted; and the three peaks.

Usage, in a run folder:

    python mixture.py write <out-dir> <name> <ions of each mass in the trap> <trajectories of each> <hold, us> [start: warm or cold]
    python mixture.py read <out-dir>/<name>.json

`write` starts from what with_charge.py writes for m/z 524.3 and puts m/z 195, 524.3 and 1522 in its place, equal
numbers of each. start=warm begins each cloud at about the size it swells to, and cold at its size with no charge: a
hold that is long enough gives the same peaks from both. `read` prints each mass's peak as analyze.py measures it.
"""

import json
import pathlib
import subprocess
import sys

here = pathlib.Path(__file__).resolve().parent
MASSES = {195: (0.07, 0.040), 524.3: (0.12, 0.062), 1522: (0.22, 0.105)}  # Millimeters rms: warm, cold.


def write(folder, name, population, ions, hold, start="warm"):
    if start not in ("warm", "cold"):
        sys.exit(f"start is warm or cold, not '{start}'")
    subprocess.run([sys.executable, str(here / "with_charge.py"), folder, name, "524.3", population, ions, hold], check=True)
    path = pathlib.Path(folder) / f"{name}.json"
    model = json.loads(path.read_text(encoding="utf-8"))
    model.pop("ion")
    source = model.pop("source")
    model["species"] = []
    for k, (mass, sizes) in enumerate(MASSES.items()):
        own = json.loads(json.dumps(source))
        own["cloud"].pop("population")
        own["cloud"]["seed"] = (21 if start == "warm" else 61) + k
        own["cloud"]["transverseSpread"]["value"] = sizes[start == "cold"]
        model["species"].append({"name": f"mz{int(mass)}", "massToCharge": {"value": mass, "unit": "Da"}, "chargeNumber": 1,
                                 "population": int(population), "source": own})
    path.write_text(json.dumps(model, indent=2), encoding="utf-8")


def read(path):
    path = pathlib.Path(path).resolve()
    model = json.loads(path.read_text(encoding="utf-8"))
    text = (here / "analyze.py").read_text(encoding="utf-8")
    shared = {}
    exec("import math, statistics\n" + text[text.index("def kernel_fwhm"):text.index("model_path =")], shared)
    pulse = sum(p["duration"]["value"] for p in model["sequence"][:-1])
    result = json.loads((path.parent.parent / "results" / f"{model['name']}.result.json").read_text(encoding="utf-8"))
    for flown in result["flown"]:
        times = sorted((e["timeUs"] - pulse) * 1000 for e in flown["ensemble"]["events"]
                       if e["outcome"] == "StopConditionMet" and not e.get("surface") and e["timeUs"] >= pulse)
        n = len(times)
        print(f"{flown['name']}: {n} of {len(flown['ensemble']['events'])} at the detector, FWHM {shared['kernel_fwhm'](times):.2f} ns "
              f"smoothed, {2.3548 * (times[3 * n // 4] - times[n // 4]) / 1.349:.2f} from the middle half")


if len(sys.argv) >= 7 and sys.argv[1] == "write":
    write(*sys.argv[2:8])
elif len(sys.argv) == 3 and sys.argv[1] == "read":
    read(sys.argv[2])
else:
    sys.exit(__doc__)
