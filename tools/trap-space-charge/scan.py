"""One mass scan of a trap holding m/z 524.3 and 525.3 together, with the ions pushing on each other.

    python scan.py <einzel executable> <project folder> <lcq|linear> <ions in the trap> <trajectories a species> <seed>
                   [launch=<mm>] [cool=<us>] [ms-per-da=<ms>] [half=<Da>] [heavy=<share>] [cells=<across r0, linear>] [helium=<times>]
                   [sigma=<square angstroms>] [falloff=<power of the speed the cross-section falls with>] [excite=<V, linear>]
                   [natural=1] [endcap=<mm, lcq>]

The ions are half of each mass, cooled in the template's helium and then scanned out as one packet
("spaceCharge": "direct"). Zero ions in the trap is the same packet with no push, the control every shift is taken
from. heavy=0.9 puts that share of the ions at m/z 800, which stays in the trap, in place of 525.3.

natural=1 shares the ions out as the isotopes of MRFA, 524.3 / 525.3 / 526.3 at 73 / 20 / 7 percent, which is what Figure 6a of
Schwartz, Senko and Syka (2002) scanned. endcap is the template's endcapShapeRadius.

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
rate = 1000 * float(extra.pop("ms-per-da", 0.18 if trap == "lcq" else 0.06))
half = float(extra.pop("half", 3.5))
heavy = float(extra.pop("heavy", 0))
cells = int(extra.pop("cells", 128))
helium = float(extra.pop("helium", 1))
area = float(extra.pop("sigma", 0))
excite = float(extra.pop("excite", 13.5))
falloff = float(extra.pop("falloff", 0))
natural = bool(int(extra.pop("natural", 0)))
endcap = float(extra.pop("endcap", 7.07))
launch = float(extra.pop("launch", 0.01 if trap == "linear" else 0.08))
if extra or trap not in ("lcq", "linear") or (natural and heavy) or (endcap != 7.07 and trap != "lcq"):
    sys.exit(__doc__)

template = {"lcq": "lcq-ion-trap", "linear": "linear-ion-trap"}[trap]
library = pathlib.Path(__file__).resolve().parents[2] / "src/Einzel.Library/Templates"
model = json.loads((library / f"{template}.json").read_text(encoding="utf-8"))
values = model["parameters"]
MIDDLE = 524.8
# The linear trap begins further down: its resonance is wide enough to take ions 3 Da above the start as the scan opens.
below = half + (4.5 if trap == "linear" else 0)
length = (below + half) * rate

if trap == "lcq":
    values["endcapShapeRadius"]["value"] = endcap
    values["scanHalfWidth"]["value"], values["ionMass"]["value"] = half, MIDDLE
    model["sequence"][0]["duration"]["value"], model["sequence"][1]["duration"]["value"] = cool, length
    model["source"]["cloud"].pop("population", None)
    model["source"]["cloud"]["transverseSpread"] = {"value": launch, "unit": "mm"}
    if "longitudinalSpread" in model["source"]["cloud"]:
        model["source"]["cloud"]["longitudinalSpread"] = {"value": launch, "unit": "mm"}
else:
    # The cross-section, because the slit is a quarter of a millimeter high: at 128 cells across the inscribed radius it is
    # eight cells, and the volume template's half-millimeter mesh lost two thirds of the ions on it. The RF at which
    # m/z 524.8 comes out, from the scan recorded in docs/device-templates.md, and its slope.
    volts = 1.7350
    middle = 0.8685 * MIDDLE * volts / 0.87
    values["cellsPerRadius"]["value"] = float(cells)
    values["exciteAmplitude"]["value"], values["launchOffset"]["value"] = 0, 0
    values["rfAmplitude"]["value"] = middle - below * volts
    model["sequence"] = [
        {"name": "cool", "duration": {"value": cool, "unit": "us"}},
        {"name": "scan", "duration": {"value": length, "unit": "us"},
         "set": {"exciteAmplitude": {"value": excite, "unit": "V"}},
         "ramp": {"rfAmplitude": {"value": middle + half * volts, "unit": "V"}}}]
    model["source"]["direction"] = {"value": [0, 0, 1]}
    # The end sections, as a well along z: 6 mm standard deviation at 300 K, the length the volume template's cooled
    # cloud has. Off its own axis this field curves upward along z, and two of them above and below cancel across the trap.
    away, reach, sigma = 60.0, 1000.0, 6.0
    curvature = 0.0258520 / sigma ** 2 / ((reach / away) ** 2 - 1)
    model["fields"] += [
        {"type": "quadroLogarithmic", "curvature": {"value": curvature, "unit": "V/mm^2"},
         "characteristicRadius": {"value": reach, "unit": "mm"}, "center": {"value": [0, y, 0], "unit": "mm"}}
        for y in (-away, away)]
    model["source"]["cloud"] = {
        "temperature": {"value": 300, "unit": "K"},
        "transverseSpread": {"value": launch, "unit": "mm"},
        "longitudinalSpread": {"value": sigma, "unit": "mm"}}
    model["transport"]["relativeTolerance"] = 1e-8

model["source"]["cloud"].update(ions=each, seed=seed)
model["transport"]["gas"]["seed"] = 1000 + seed
if area:
    model["transport"]["gas"]["crossSection"] = {"value": area, "unit": "Å^2"}
if falloff:
    model["transport"]["gas"]["crossSectionSpeedExponent"] = {"value": falloff, "unit": "1"}
    model["schemaVersion"] = "0.36"
model["transport"]["maximumFlightTime"] = {"value": cool + length, "unit": "us"}
model["transport"]["spaceCharge"] = "direct"
model.pop("ion")
values["heliumPressure"]["value"] *= helium
shares = {524.3: 1 - heavy, 800.0: heavy} if heavy else {524.3: 0.5, 525.3: 0.5}
if natural:
    shares = {524.3: 0.73, 525.3: 0.20, 526.3: 0.07}
model["species"] = [
    {"name": f"m{mass:g}".replace(".", "p"), "massToCharge": {"value": mass, "unit": "Da"}, "chargeNumber": 1,
     "population": round(ions * share)} for mass, share in shares.items()]

name = f"{trap}-n{ions}-t{each}-s{seed}" + (f"-heavy{heavy:g}" if heavy else "") + ("-natural" if natural else "")
name += "".join(f"-{k}{v:g}" for k, v, usual in (
    ("launch", launch, 0.01 if trap == "linear" else 0.08), ("cool", cool, 500), ("rate", rate, 180), ("half", half, 3.5),
    ("cells", cells, 128), ("helium", helium, 1), ("sigma", area, 0), ("falloff", falloff, 0), ("excite", excite, 13.5), ("endcap", endcap, 7.07)) if v != usual)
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
                   "cool": cool, "rate": rate, "half": half, "below": below, "cells": cells, "helium": helium, "sigma": area, "falloff": falloff, "excite": excite, "natural": natural, "endcap": endcap, "masses": list(shares)}
(project / "out" / f"{name}.json").write_text(json.dumps(result), encoding="utf-8")
said = {w["code"]: w["severity"] for w in flown[0]["flightTime"]["warnings"] if w["code"].startswith("spacecharge.")}
print(f"{name}: {time.time() - began:.0f} s, {said}")
