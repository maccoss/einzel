"""What the Astral template's sixteen foil voltages do, against the published stripe pseudopotential.

    python tools/astral-stripe/stripe_well.py <einzel> <folder> [--gap 42.0] [--cell 4]

Run from the repository root, with a built einzel and a folder to work in. It solves the foil of
src/Einzel.Library/Templates/astral-3d.json alone, once a slice with that slice at 1 V (about two
minutes at the shipped 4 mm cell), averages each potential over the ion's flight across the
analyzer, and prints how far the shipped voltages are from the published curve, what single factor
on them would bring them nearest, and the voltages a least-squares fit gives.

The average: the foil stands in the field-free middle, where the ion's speed is the beam's, so the
time average over half an oscillation is the potential integrated along x at y = 0 over the
effective mirror separation. Checked by flying the template with the foil and without it: the
drift energy the foil takes, read at every pass of the mid-plane, is 0.986 of what this gives.

The curve (Grinfeld et al. 2024, Eq. 15 and Table 1): the drift's whole pseudopotential is
a0 eta + c1 eta + ... + c5 eta^5 of the drift energy, eta the way down the drift over 335 mm. The
tilt of the mirrors gives a0, and the stripe is to give the rest and whatever the tilt lacks of a0.
"""
import argparse
import json
import pathlib
import re
import subprocess
from concurrent.futures import ThreadPoolExecutor

import numpy as np

A0, C = 0.83999, [0.75160, -7.52535, 14.0242, -9.17661, 2.08613]
REVERSAL = 335.0          # mm, published
EFFECTIVE = 642.8         # mm, this template's effective mirror separation
TILT_REVERSAL = 404.94    # mm, where this template's ion turns with no foil in it

parser = argparse.ArgumentParser()
parser.add_argument("einzel")
parser.add_argument("folder")
parser.add_argument("--gap", type=float, help="board gap, mm; the template's own if absent")
parser.add_argument("--cell", type=float, help="cell size of the foil's solve, mm")
args = parser.parse_args()

root = pathlib.Path(args.folder).resolve()
(root / "models").mkdir(parents=True, exist_ok=True)
exe = str(pathlib.Path(args.einzel).resolve())
template = json.loads(pathlib.Path("src/Einzel.Library/Templates/astral-3d.json").read_text(encoding="utf-8"))
shipped = np.array([template["parameters"][f"v{k}"]["value"] for k in range(16)])


def well(k):
    """Slice k at 1 V: the potential on the ion plane, averaged across the analyzer, every 5 mm of drift."""
    m = json.loads(json.dumps(template))
    m["name"] = f"slice{k}"
    m["fields"] = [f for f in m["fields"] if f["type"] == "solved3d"]
    for j in range(16):
        m["parameters"][f"v{j}"]["value"] = 1.0 if j == k else 0.0
    if args.gap:
        m["parameters"]["boardGap"]["value"] = args.gap
    if args.cell:
        m["fields"][0]["solve3d"]["cellSize"] = {"value": args.cell, "unit": "mm"}
    path = root / "models" / f"slice{k}.json"
    path.write_text(json.dumps(m), encoding="utf-8")
    ran = subprocess.run([exe, "export", str(path), "--composite", "--box-mm", "170,-5,0,570,5,400", "--step-mm", "5",
                          "--project", str(root)], capture_output=True, text=True)
    volume = root / ".einzel" / f"slice{k}.composite.vti"
    if ran.returncode not in (0, 2):
        raise SystemExit(ran.stdout + ran.stderr)
    text = volume.read_text(encoding="utf-8")
    values = re.search(r'<DataArray[^>]*Name="[^"]*otential[^"]*"[^>]*>(.*?)</DataArray>', text, re.S).group(1)
    return np.array(values.split(), float).reshape(81, 3, 81)[:, 1, :].sum(axis=1) * 5.0 / EFFECTIVE


with ThreadPoolExecutor(3) as pool:
    wells = np.array(list(pool.map(well, range(16))))

tangent = template["parameters"]["injectionAngle"]["value"]
drift = template["parameters"]["ionEnergy"]["value"] * tangent**2 / (1 + tangent**2)
eta = np.arange(0, 401, 5.0) / REVERSAL
wanted = drift * ((A0 - REVERSAL / TILT_REVERSAL) * eta + sum(c * eta ** (n + 1) for n, c in enumerate(C)))
span = np.ptp(wanted)
given = shipped @ wells
factor = (given @ wanted) / (given @ given)
fitted = np.linalg.lstsq(np.vstack([wells.T, 1e-4 * np.eye(16)]), np.r_[wanted, np.zeros(16)], rcond=None)[0]


def off(potential):
    return f"{100 * np.sqrt(np.mean((potential - wanted) ** 2)) / span:.2f} percent rms of the {span:.2f} V it spans"


print("the shipped voltages:", off(given))
print(f"all of them times {factor:.3f}:", off(factor * given))
print("a least-squares fit:", off(fitted @ wells))
print("  ", " ".join(f"{v:+.4f}" for v in fitted))
