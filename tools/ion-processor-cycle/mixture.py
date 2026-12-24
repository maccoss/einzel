"""Three masses held at the slot together, pushing on each other, then extracted; and the three peaks.

Usage, in a run folder:

    python mixture.py write <out-dir> <name> <ions of each mass in the trap> <trajectories of each> <hold, us> [start=warm] [seed=1] [rf=1000] [gas=11]
    python mixture.py read <out-dir>/<name>.json [more of the same, with other seeds]

`write` starts from what with_charge.py writes for m/z 524.3 and puts m/z 195, 524.3 and 1522 in its place, equal
numbers of each. start=warm begins each cloud at about the size it swells to, and cold at its size with no charge: a
hold that is long enough gives the same peaks from both. Another seed is another cloud and other collisions. rf is volts peak to peak, and gas
with_charge.py's lpScale. `read` prints each mass's peak as analyze.py measures it; given several runs, each run's, their
mean with its standard error, and the peak of all their ions together.
"""

import json
import pathlib
import statistics
import subprocess
import sys

here = pathlib.Path(__file__).resolve().parent
MASSES = {195: (0.07, 0.040), 524.3: (0.12, 0.062), 1522: (0.22, 0.105)}  # Millimeters rms: warm, cold.


def write(folder, name, population, ions, hold, *options):
    chosen = {"start": "warm", "seed": "1", "rf": "1000", "gas": "11"}
    for option in options:
        key, _, value = option.partition("=")
        if key not in chosen or not value:
            sys.exit(f"an option is one of {', '.join(chosen)} with a value, not '{option}'")
        chosen[key] = value
    start, seed, rf = chosen["start"], int(chosen["seed"]), float(chosen["rf"])
    if start not in ("warm", "cold"):
        sys.exit(f"start is warm or cold, not '{start}'")
    subprocess.run([sys.executable, str(here / "with_charge.py"), folder, name, "524.3", population, ions, hold, chosen["rf"], chosen["gas"]], check=True)
    path = pathlib.Path(folder) / f"{name}.json"
    model = json.loads(path.read_text(encoding="utf-8"))
    model.pop("ion")
    source = model.pop("source")
    model["species"] = []
    for k, (mass, sizes) in enumerate(MASSES.items()):
        own = json.loads(json.dumps(source))
        own["cloud"].pop("population")
        own["cloud"]["seed"] = 100 * seed + (20 if start == "warm" else 60) + k
        own["cloud"]["transverseSpread"]["value"] = round(sizes[start == "cold"] * 1000.0 / rf, 4)
        model["species"].append({"name": f"mz{int(mass)}", "massToCharge": {"value": mass, "unit": "Da"}, "chargeNumber": 1,
                                 "population": int(population), "source": own})
    model["transport"]["gas"]["seed"] = 7919 * seed + (start == "cold")
    path.write_text(json.dumps(model, indent=2), encoding="utf-8")


def read(*paths):
    peaks = {}
    for path in paths:
        for mass, flown, times, width in one(path):
            peaks.setdefault(mass, []).append((flown, times, width))
    for mass, runs in peaks.items():
        for flown, times, width in runs:
            print(f"{mass}: {len(times)} of {flown} at the detector, FWHM {width(times)[0]:.2f} ns smoothed, "
                  f"{width(times)[1]:.2f} from the middle half")
        if len(runs) > 1:
            for k, how in enumerate(("smoothed", "middle half")):
                widths = [width(times)[k] for _, times, width in runs]
                together = runs[0][2](sorted(t for _, times, _ in runs for t in times))[k]
                print(f"  {mass} {how}: mean {statistics.mean(widths):.2f} +/- "
                      f"{statistics.stdev(widths) / len(widths) ** 0.5:.2f} (runs differ by {statistics.stdev(widths):.2f}), all together {together:.2f}")


def one(path):
    path = pathlib.Path(path).resolve()
    model = json.loads(path.read_text(encoding="utf-8"))
    text = (here / "analyze.py").read_text(encoding="utf-8")
    shared = {}
    exec("import math, statistics\n" + text[text.index("def kernel_fwhm"):text.index("model_path =")], shared)
    pulse = sum(p["duration"]["value"] for p in model["sequence"][:-1])
    result = json.loads((path.parent.parent / "results" / f"{model['name']}.result.json").read_text(encoding="utf-8"))

    def width(times):
        n = len(times)
        return shared["kernel_fwhm"](times), 2.3548 * (times[3 * n // 4] - times[n // 4]) / 1.349

    for flown in result["flown"]:
        times = sorted((e["timeUs"] - pulse) * 1000 for e in flown["ensemble"]["events"]
                       if e["outcome"] == "StopConditionMet" and not e.get("surface") and e["timeUs"] >= pulse)
        yield flown["name"], len(flown["ensemble"]["events"]), times, width


if len(sys.argv) >= 7 and sys.argv[1] == "write":
    write(*sys.argv[2:])
elif len(sys.argv) >= 3 and sys.argv[1] == "read":
    read(*sys.argv[2:])
else:
    sys.exit(__doc__)
