"""One mass scan of a trap holding m/z 524.3 and 525.3 together, with the ions pushing on each other.

    python scan.py <einzel executable> <project folder> <lcq|linear> <ions in the trap> <trajectories a species> <seed>
                   [launch=<mm>] [cool=<us>] [ms-per-da=<ms>] [half=<Da>] [heavy=<share>]

The ions are half of each mass, cooled in the template's helium and then scanned out as one packet
("spaceCharge": "direct"). Zero ions in the trap is the same packet with no push, the control every shift is taken
from. heavy=0.9 puts that share of the ions at m/z 800, which stays in the trap, in place of 525.3.

launch is the standard deviation across the cloud as it starts. It sets how near two trajectories may come before the
push is softened, and helium has the cloud at its own size within the cooling time whatever it was, so the linear trap
starts at 0.01 mm. Keep the softening within the cooled cloud (0.03 mm across in the linear trap; 0.04 along the LCQ's axis, 0.09
across it) and spacecharge.clumps unsaid.

Writes <project folder>/out/<name>.json, which pool.py reads.
"""
import json
import pathlib
import subprocess
import sys
import time

if len(sys.argv) < 7:
    sys.exit(__doc__)

exe, project, trap = sys.argv[1], pathlib.Path(sys.argv[2]), sys.argv[3]
ions, each, seed = int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
extra = dict(a.split("=", 1) for a in sys.argv[7:])
cool = float(extra.pop("cool", 500))
rate = 1000 * float(extra.pop("ms-per-da", 0.18))
half = float(extra.pop("half", 3.5))
heavy = float(extra.pop("heavy", 0))
launch = float(extra.pop("launch", 0.01 if trap == "linear" else 0.08))
if extra or trap not in ("lcq", "linear"):
    sys.exit(__doc__)

template = {"lcq": "lcq-ion-trap", "linear": "linear-ion-trap-3d"}[trap]
library = pathlib.Path(__file__).resolve().parents[2] / "src/Einzel.Library/Templates"
model = json.loads((library / f"{template}.json").read_text(encoding="utf-8"))
values = model["parameters"]
length = 2 * half * rate
MIDDLE = 524.8

if trap == "lcq":
    values["scanHalfWidth"]["value"], values["ionMass"]["value"] = half, MIDDLE
    model["sequence"][0]["duration"]["value"], model["sequence"][1]["duration"]["value"] = cool, length
    model["source"]["cloud"].pop("population", None)
    model["source"]["cloud"]["transverseSpread"] = {"value": launch, "unit": "mm"}
    if "longitudinalSpread" in model["source"]["cloud"]:
        model["source"]["cloud"]["longitudinalSpread"] = {"value": launch, "unit": "mm"}
else:
    # The RF at which m/z 524.8 comes out, from the scan recorded in docs/device-templates.md, and its slope.
    volts = 1.7350
    middle = 0.8703 * MIDDLE * volts / 0.87
    values["exciteAmplitude"]["value"], values["launchOffset"]["value"] = 13.5, 0
    values["rfAmplitude"]["value"] = middle - half * volts
    model["sequence"] = [
        {"name": "cool", "duration": {"value": cool, "unit": "us"}},
        {"name": "scan", "duration": {"value": length, "unit": "us"},
         "ramp": {"rfAmplitude": {"value": middle + half * volts, "unit": "V"}}}]
    model["source"]["direction"] = {"value": [0, 0, 1]}
    model["source"]["cloud"] = {
        "temperature": {"value": 300, "unit": "K"},
        "transverseSpread": {"value": launch, "unit": "mm"},
        "longitudinalSpread": {"value": 4, "unit": "mm"}}
    model["transport"]["relativeTolerance"] = 1e-8

model["source"]["cloud"].update(ions=each, seed=seed)
model["transport"]["gas"]["seed"] = 1000 + seed
model["transport"]["maximumFlightTime"] = {"value": cool + length, "unit": "us"}
model["transport"]["spaceCharge"] = "direct"
model.pop("ion")
shares = {524.3: 1 - heavy, 800.0: heavy} if heavy else {524.3: 0.5, 525.3: 0.5}
model["species"] = [
    {"name": f"m{mass:g}".replace(".", "p"), "massToCharge": {"value": mass, "unit": "Da"}, "chargeNumber": 1,
     "population": round(ions * share)} for mass, share in shares.items()]

name = f"{trap}-n{ions}-t{each}-s{seed}" + (f"-heavy{heavy:g}" if heavy else "")
name += "".join(f"-{k}{v:g}" for k, v, usual in (
    ("launch", launch, 0.01 if trap == "linear" else 0.08), ("cool", cool, 500), ("rate", rate, 180), ("half", half, 3.5)) if v != usual)
model["name"] = name
(project / "models").mkdir(parents=True, exist_ok=True)
(project / "out").mkdir(exist_ok=True)
path = project / "models" / f"{name}.json"
path.write_text(json.dumps(model, indent=1), encoding="utf-8")

began = time.time()
run = subprocess.run([exe, "run", str(path), "--project", str(project), "--json", "--progress", "0"],
                     capture_output=True, text=True)
try:
    result = json.loads(run.stdout)
    flown = result["flown"]
except (ValueError, KeyError):
    sys.exit(f"{name}: no result\n{run.stdout[-1500:]}{run.stderr[-1500:]}")

result["study"] = {"trap": trap, "ions": ions, "each": each, "seed": seed, "heavy": heavy, "launch": launch,
                   "cool": cool, "rate": rate, "half": half, "masses": list(shares)}
(project / "out" / f"{name}.json").write_text(json.dumps(result), encoding="utf-8")
said = {w["code"]: w["severity"] for w in flown[0]["flightTime"]["warnings"] if w["code"].startswith("spacecharge.")}
print(f"{name}: {time.time() - began:.0f} s, {said}")
