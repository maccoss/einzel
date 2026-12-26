"""One mass scan of a trap holding m/z 524.3 and 525.3 together, with the ions pushing on each other.

    python scan.py <einzel executable> <project folder> <lcq|linear|stellar> <ions in the trap> <trajectories a species> <seed>
                   [launch=<mm>] [cool=<us>] [ms-per-da=<ms>] [half=<Da>] [heavy=<share>] [cells=<across r0, linear>] [helium=<times>]
                   [sigma=<square angstroms>] [falloff=<power of the speed the cross-section falls with>] [excite=<V>]
                   [natural=1] [endcap=<mm, lcq>] [length=<mm, linear and stellar>] [begin=<Da>]

The ions are half of each mass, cooled in the template's helium and then scanned out as one packet
("spaceCharge": "direct"). Zero ions in the trap is the same packet with no push, the control every shift is taken
from. heavy=0.9 puts that share of the ions at m/z 800, which stays in the trap, in place of 525.3.

natural=1 shares the ions out as the isotopes of MRFA, 524.3 / 525.3 / 526.3 at 73 / 20 / 7 percent, which is what Figure 6a of
Schwartz, Senko and Syka (2002) scanned. endcap is the template's endcapShapeRadius.

stellar is that instrument's own trap with m/z 322 and its isotope at 323, 80 / 20 percent; heavy= adds a share at m/z 622, which stays in.
length is the standard deviation of the cloud along the axis of either linear trap.

excite is the resonance voltage, zero to peak; the LCQ's is at m/z 524.3 and grows with mass, as its template has it.

begin starts the scan that much further below the peak. The ions leave in bursts whose timing depends on where the scan started, and that alone
moves a peak of the linear traps by 0.1 to 0.3 Da: a shift read from one start is not a shift. So the seed sets it, an eighth of a dalton a seed, and
pool.py takes each run's shift from the control with the same seed. Run seeds in eights. With begin= given, every seed starts there, and
pool.py keeps those runs apart.

launch is the standard deviation across the cloud as it starts. It sets how near two trajectories may come before the
push is softened, and helium has the cloud at its own size within the cooling time whatever it was, so the linear trap
starts at 0.005 mm. Keep the softening within the cooled cloud (0.03 mm across in the linear trap; 0.04 along the LCQ's axis, 0.09
across it) and spacecharge.clumps unsaid.

Writes <project folder>/out/<name>.json, which pool.py reads.
"""
import json
import pathlib
import subprocess
import sys
import time

from usual import FOLLOWED, USUAL

if len(sys.argv) < 7:
    sys.exit(__doc__)

exe, project, trap = sys.argv[1], pathlib.Path(sys.argv[2]), sys.argv[3]
ions, each, seed = int(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
extra = dict(a.split("=", 1) for a in sys.argv[7:])
if trap not in USUAL:
    sys.exit(__doc__)
usual = USUAL[trap]
cool = float(extra.pop("cool", usual["cool"]))
rate = round(1000 * float(extra.pop("ms-per-da", usual["rate"] / 1000)), 6)
half = float(extra.pop("half", usual["half"]))
heavy = float(extra.pop("heavy", usual["heavy"]))
cells = int(extra.pop("cells", usual["cells"]))
helium = float(extra.pop("helium", usual["helium"]))
area = float(extra.pop("sigma", usual["sigma"]))
excite = float(extra.pop("excite", usual["excite"]))
falloff = float(extra.pop("falloff", usual["falloff"]))
natural = bool(int(extra.pop("natural", usual["natural"])))
endcap = float(extra.pop("endcap", usual["endcap"]))
axial = float(extra.pop("length", usual["axial"]))
start = f"{float(extra['begin']):g}" if "begin" in extra else "seed"
begin = float(extra.pop("begin", (seed - 1) % 8 / 8))
launch = float(extra.pop("launch", usual["launch"]))
unused = [what for what, asked, traps in (
    ("endcap=", endcap != usual["endcap"], ("lcq",)), ("cells=", cells != usual["cells"], ("linear", "stellar")),
    ("length=", axial != usual["axial"], ("linear", "stellar"))) if asked and trap not in traps]
if unused:
    sys.exit(f"{trap} has no {', '.join(unused)}")
if extra or (natural and (heavy or trap == "stellar")):
    sys.exit(__doc__)

template = {"lcq": "lcq-ion-trap", "linear": "linear-ion-trap", "stellar": "stellar-ion-trap"}[trap]
library = pathlib.Path(__file__).resolve().parents[2] / "src/Einzel.Library/Templates"
model = json.loads((library / f"{template}.json").read_text(encoding="utf-8"))
values = model["parameters"]
MIDDLE = 322.5 if trap == "stellar" else 524.8
# The linear trap begins further down: its resonance is wide enough to take ions 3 Da above the start as the scan opens.
below = half + (4.5 if trap == "linear" else 6.5 + 0.02 * seed if trap == "stellar" else 0)
below += begin
length = (below + half) * rate

if trap == "lcq":
    values["endcapShapeRadius"]["value"], values["exciteAt524"]["value"] = endcap, excite
    values["scanHalfWidth"]["value"], values["ionMass"]["value"] = half, MIDDLE
    # scanPosition counts in half widths, so a scan that begins further down begins below -1. The phase below is longer by as much.
    values["scanPosition"]["value"] = values["scanPosition"]["minimum"] = -below / half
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
    if trap == "stellar":
        # Its quadrupole term is 0.6966 of the ideal formula's, against 0.822, and with no octupole ions leave nearer q 0.88.
        volts *= 0.822 / 0.6966
        middle = 0.8769 * MIDDLE * volts / 0.87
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
    away, reach, sigma = 60.0, 1000.0, axial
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
if trap == "stellar":
    shares = {322.0: 0.8 * (1 - heavy), 323.0: 0.2 * (1 - heavy), **({622.0: heavy} if heavy else {})}
model["species"] = [
    {"name": f"m{mass:g}".replace(".", "p"), "massToCharge": {"value": mass, "unit": "Da"}, "chargeNumber": 1,
     "population": round(ions * share)} for mass, share in shares.items()]

study = {"heavy": heavy, "launch": launch, "cool": cool, "rate": rate, "half": half, "cells": cells, "helium": helium, "sigma": area, "falloff": falloff,
         "excite": excite, "natural": natural, "endcap": endcap, "axial": axial}
name = f"{trap}-n{ions}-t{each}-s{seed}" + "".join(f"-{k}{v:g}" for k, v in study.items() if v != usual[k])
name += "" if start == "seed" else f"-from{start}"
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

result["study"] = {"trap": trap, "ions": ions, "each": each, "seed": seed, **study, "start": start, "begin": begin,
                   "below": below, "middle": MIDDLE, "masses": list(shares)}
(project / "out" / f"{name}.json").write_text(json.dumps(result), encoding="utf-8")
said = {w["code"]: w["severity"] for w in flown[0]["flightTime"]["warnings"] if w["code"].startswith("spacecharge.")}
lost = sum(e["outcome"] not in FOLLOWED for f in flown for e in f["ensemble"]["events"])
print(f"{name}: {time.time() - began:.0f} s, {said}" + (f"  {lost} IONS NOT FOLLOWED TO THE END: pool.py leaves this run out" if lost else ""))
