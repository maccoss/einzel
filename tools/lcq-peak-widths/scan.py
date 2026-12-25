"""Peak widths of the lcq-ion-trap template, scan by scan.

    python scan.py <einzel executable> <project folder> <m/z> <daltons either side> <ms a dalton> [parameter=value ...]

Any parameter of the template can be set in its own unit. ions=64, seed=1, sigma= (the cross-section in square
angstroms), falloff= (the power of the speed it falls with) and exciteAmplitude, the resonance at this mass in
volts, are the script's own. The scan is centered on the formula unless massCalibration is given. For ZoomScan
say ejectionQ=0.83 exciteFrequency=279.8. Prints where the ions left, in daltons from the m/z at which the published
formula puts them, the width of that peak at half its height from a smoothed histogram, the width of a Gaussian
with the same middle half, and where the ions went. The peak counts every ion that leaves, by either endcap. Moving the
scan with massCalibration can start it on the resonance, which throws ions out while they cool; it says so when any are.

The comparison with Mulholland's Figure 3-2 is

    python scan.py einzel.exe run 215.1 4 1.8 ejectionQ=0.83 exciteFrequency=279.8 exciteAmplitude=2
"""
import collections
import json
import math
import pathlib
import subprocess
import sys

COOL_US = 1000.0


def kernel_fwhm(x):
    """The full width at half maximum of a Gaussian-smoothed histogram, and that of a Gaussian with the same middle half."""
    n = len(x)
    sigma = max((x[(3 * n) // 4] - x[n // 4]) / 1.349, 1e-3)
    h = 0.9 * sigma * n ** -0.2
    low, high = x[0] - 5 * h, x[-1] + 5 * h
    grid = [low + (high - low) * k / 3000 for k in range(3001)]
    height = [sum(math.exp(-0.5 * ((g - v) / h) ** 2) for v in x) for g in grid]
    above = [g for g, y in zip(grid, height) if y >= max(height) / 2]
    # The smoothing has a width of its own, a third or more of the peak's, and is taken out as two Gaussians would add.
    width = math.sqrt(max((above[-1] - above[0]) ** 2 - (2.3548 * h) ** 2, 0.0))
    return grid[height.index(max(height))], width, 2.3548 * sigma


if len(sys.argv) < 6:
    sys.exit(__doc__)

einzel, folder = str(pathlib.Path(sys.argv[1]).resolve()), pathlib.Path(sys.argv[2])
mass, half, per_dalton = float(sys.argv[3]), float(sys.argv[4]), float(sys.argv[5]) * 1000.0
chosen = {k: float(v) for k, v in (a.split("=") for a in sys.argv[6:])}
sigma, falloff = chosen.get("sigma", 0), chosen.get("falloff", 0)
ions, seed = int(chosen.pop("ions", 64)), int(chosen.pop("seed", 1))

template = pathlib.Path(__file__).resolve().parents[2] / "src/Einzel.Library/Templates/lcq-ion-trap.json"
model = json.loads(template.read_text(encoding="utf-8"))
for name, value in {"ionMass": mass, "scanHalfWidth": half, "massCalibration": 1.0, **{k: v for k, v in chosen.items() if k not in ("sigma", "falloff")}}.items():
    if name == "exciteAmplitude":
        name, value = "exciteAt524", value * model["parameters"]["referenceMass"]["value"] / mass
    if "value" not in model["parameters"].get(name, {}):
        sys.exit(f"the template has no setting '{name}'")
    model["parameters"][name]["value"] = value

scan = 2 * half * per_dalton
model["name"] = "-".join(["lcq", f"{mass:g}", f"{per_dalton:g}us"] + [f"{k}{v:g}" for k, v in chosen.items()] + [f"seed{seed}"])
model["sequence"][0]["duration"]["value"] = COOL_US
model["sequence"][1]["duration"]["value"] = scan
model["transport"]["maximumFlightTime"]["value"] = COOL_US + scan
model["source"]["cloud"].update(ions=ions, seed=seed)
model["transport"]["gas"]["seed"] = 1000 + seed
if sigma:
    model["transport"]["gas"]["crossSection"] = {"value": sigma, "unit": "Å^2"}
if falloff:
    model["transport"]["gas"]["crossSectionSpeedExponent"] = {"value": falloff, "unit": "1"}
    model["schemaVersion"] = "0.36"

(folder / "models").mkdir(parents=True, exist_ok=True)
path = folder / "models" / f"{model['name']}.json"
path.write_text(json.dumps(model, indent=1), encoding="utf-8")
run = subprocess.run([einzel, "run", str(path), "--project", str(folder), "--json", "--progress", "0"], capture_output=True, text=True)
if not run.stdout or "ensemble" not in (result := json.loads(run.stdout)):
    sys.exit(run.stderr or run.stdout or f"einzel ended with {run.returncode} and said nothing")

events = result["ensemble"]["events"]
left = sorted((e["timeUs"] - COOL_US) / per_dalton - half for e in events if e["outcome"] != "MaximumFlightTimeReached")
went = collections.Counter(e.get("surface") or {"StopConditionMet": "out of the exit hole", "MaximumFlightTimeReached": "still held"}.get(
    e["outcome"], e["outcome"]) for e in events)
if len(left) < 8:
    sys.exit(f"{model['name']}: {len(left)} of {ions} ions left, too few for a width; {dict(went)}")
early = sum(e["timeUs"] < COOL_US for e in events if e["outcome"] != "MaximumFlightTimeReached")
if early:
    print(f"{early} of {ions} ions left before the scan began, so what follows is no peak: start the scan lower, with a smaller massCalibration")
peak, width, middle = kernel_fwhm(left)
print(f"{model['name']}: peak at {peak:+.2f} Da, {width:.2f} Da wide at half height ({middle:.2f} from the middle half), {len(left)} of {ions}; {dict(went)}")
