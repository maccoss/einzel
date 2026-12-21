"""Builds the Ion Processor's operating cycle from the ion-processor-3d template.

Usage, from the repository root:

    python tools/ion-processor-cycle/gen_cycle.py <out-dir> <name> [key=value ...]

Options: stem (mm, the inner auxiliary electrode's stem width; the template's 4.5 when absent),
ions (96), lpScale (how far the low-pressure end of Figure 4's curve is scaled; 1), settle
(RF cycles of the settle phase; 3700.25), aux (V on the outer auxiliary sheets; 5), anchor
(upstream: the sheets start just inside the low-pressure region instead of centered in it),
template (the template to start from; the shipped ion-processor-3d).

Adds, on top of the template's geometry:
- nitrogen, Langevin collisions, with the pressure read off the paper's Figure 4 as an
  imported field along the axis;
- the low-pressure RF split into its top/bottom and side amplitudes, so it can be quenched in
  the paper's order, and Push/Pull pulse potentials (Pull and the upper side halves negative,
  Push and the lower halves positive);
- the cycle as phases, timed in whole RF cycles so the quench lands on a zero crossing of
  cos(2 pi f t): inject and cool, transfer, settle, quench the top and bottom, then the sides
  with the extraction pulse on;
- a detector plane inside the Pull's slot, and a further plane behind the entrance for ions
  that leave backward.
"""

import json
import math
import pathlib
import sys

out = pathlib.Path(sys.argv[1])
name = sys.argv[2]
opts = dict(a.split("=", 1) for a in sys.argv[3:])
here = pathlib.Path(__file__).resolve().parent
template_path = pathlib.Path(opts.get("template", here.parent.parent / "src" / "Einzel.Library" / "Templates" / "ion-processor-3d.json"))
template = json.loads(template_path.read_text(encoding="utf-8"))
stem = float(opts["stem"]) if "stem" in opts else None
ions = int(opts.get("ions", 96))
lp_scale = float(opts.get("lpScale", 1.0))
settle_cycles = float(opts.get("settle", 3700.25))
aux = float(opts.get("aux", 5.0))

m = template
m["name"] = name
p = m["parameters"]
f = p["driveFrequency"]["value"] * 1e6  # MHz in the template

if stem is not None:
    p["auxStemWidth"]["value"] = stem


def chosen(value, unit, text):
    return {"value": value, "unit": unit, "description": text, "provenance": "chosen"}


p["lpTopAmplitude"] = chosen(400.0, "V", "The low-pressure region's top and bottom RF (Pull and Push), zero to peak; quenched first.")
p["lpSideAmplitude"] = chosen(400.0, "V", "The low-pressure region's side RF, zero to peak; quenched half a cycle after the top and bottom.")
p["pullPulse"] = chosen(0.0, "V", "Added to the Pull and the upper halves of the side electrodes at extraction (the paper: -500 V).")
p["pushPulse"] = chosen(0.0, "V", "Added to the Push and the lower halves of the side electrodes at extraction (the paper: +500 V).")

for e in m["fields"][0]["solve3d"]["electrodes"]:
    n = e["name"]
    if n in ("lpPull", "lpRightUpper", "lpLeftUpper"):
        e["potential"] = {"expression": "lpOffset + pullPulse", "unit": "V"}
    if n in ("lpPush", "lpRightLower", "lpLeftLower"):
        e["potential"] = {"expression": "lpOffset + pushPulse", "unit": "V"}
    if n in ("lpPull", "lpPush"):
        e["taps"][0]["amplitude"]["expression"] = "lpTopAmplitude"
    if n in ("lpRightUpper", "lpLeftUpper", "lpRightLower", "lpLeftLower"):
        e["taps"][0]["amplitude"]["expression"] = "-lpSideAmplitude"

# The pressure along the axis, read off Figure 4 (position in mm from the entrance, mbar).
FIG4 = [(-10, 0.0095), (0, 0.0095), (20, 0.0098), (50, 0.0100), (90, 0.0100), (98, 0.0098),
        (103, 0.0085), (108, 0.0060), (113, 0.0045), (120, 0.0033), (130, 0.0022), (140, 0.0016),
        (150, 0.0012), (165, 0.0009), (180, 0.0007), (200, 0.0006)]


def pressure_at(z):
    for (z0, p0), (z1, p1) in zip(FIG4, FIG4[1:]):
        if z0 <= z <= z1:
            v = p0 + (p1 - p0) * (z - z0) / (z1 - z0)
            # Scale the low-pressure end: 1 at the high-pressure plateau, lp_scale far down the low-pressure region.
            w = min(1.0, max(0.0, (0.0100 - v) / (0.0100 - 0.0009)))
            return v * (1.0 + (lp_scale - 1.0) * w)
    return FIG4[-1][1]


nz = 211
z0, dz = -10.0, 1.0
values = [pressure_at(z0 + k * dz) for k in range(nz)]
rows = []
for k in range(nz):
    for j in range(2):
        rows.append(f"{values[k]!r} {values[k]!r}")
vti = f"""<?xml version="1.0"?>
<VTKFile type="ImageData" version="1.0" byte_order="LittleEndian">
  <ImageData WholeExtent="0 1 0 1 0 {nz - 1}" Origin="-0.012 -0.012 {z0 / 1000!r}" Spacing="0.024 0.024 {dz / 1000!r}">
    <Piece Extent="0 1 0 1 0 {nz - 1}">
      <PointData Scalars="pressure">
        <DataArray type="Float64" Name="pressure" NumberOfComponents="1" format="ascii">
{chr(10).join(rows)}
        </DataArray>
      </PointData>
      <CellData/>
    </Piece>
  </ImageData>
</VTKFile>
"""
out.mkdir(parents=True, exist_ok=True)
(out / f"{name}.pressure.vti").write_text(vti, encoding="utf-8", newline="\n")

m["ion"] = {"massToCharge": {"value": 524.3, "unit": "Da"}, "chargeNumber": 1}
m["source"]["accelerationPotential"] = {"value": 10.0, "unit": "V"}
m["source"]["cloud"] = {
    "ions": ions,
    "temperature": {"value": 300, "unit": "K"},
    "transverseSpread": {"value": 0.2, "unit": "mm"},
    "seed": 20261220,
    "birthWindow": {"value": 300, "unit": "us"},
}

# The detector: a plane inside the Pull's slot, facing back toward the trap.
m["detector"] = {
    "planePoint": {"expression": ["0", "inscribedRadius + 2 * margin", "slotZ"], "unit": "mm"},
    "normal": {"value": [0, -1, 0]},
    "radius": {"expression": "slotLength", "unit": "mm"},
    "planes": [
        {"name": "backOut", "planePoint": {"expression": ["0", "0", "-(lensGap + lensThickness + margin / 2)"], "unit": "mm"},
         "normal": {"value": [0, 0, 1]}},
    ],
}

# Phases in whole RF cycles: cos(2 pi f t) crosses zero at f t = 1/4 + k/2.
cycles = {"inject": 5550, "transfer": 9250, "settle": settle_cycles, "quenchTop": 0.5, "extract": 18.5}


def us(n):
    return {"value": n / f * 1e6, "unit": "us"}


m["sequence"] = [
    {"name": "inject", "duration": us(cycles["inject"]),
     "set": {"hpOffset": {"value": -3.0, "unit": "V"}, "wedgeOffset": {"value": 3.0, "unit": "V"},
             "diaphragmPotential": {"value": 1.0, "unit": "V"}}},
    {"name": "transfer", "duration": us(cycles["transfer"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 0.5, "unit": "V"}}},
    {"name": "settle", "duration": us(cycles["settle"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 3.0, "unit": "V"}}},
    {"name": "quenchTop", "duration": us(cycles["quenchTop"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 3.0, "unit": "V"},
             "lpTopAmplitude": {"value": 0.0, "unit": "V"}}},
    {"name": "extract", "duration": us(cycles["extract"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 3.0, "unit": "V"},
             "lpTopAmplitude": {"value": 0.0, "unit": "V"}, "lpSideAmplitude": {"value": 0.0, "unit": "V"},
             "pullPulse": {"value": -500.0, "unit": "V"}, "pushPulse": {"value": 500.0, "unit": "V"}}},
]
total = sum(cycles.values()) / f * 1e6

m["transport"] = {
    "mode": "trajectory",
    "relativeTolerance": 1e-7,
    "maximumFlightTime": {"value": total, "unit": "us"},
    "gas": {
        "model": "langevin",
        "pressure": {"value": 0.01, "unit": "mbar"},
        "temperature": {"value": 300.0, "unit": "K"},
        "mass": {"value": 28.0134, "unit": "Da"},
        "polarizability": {"value": 1.7403e-30, "unit": "m^3"},
        "pressureField": {"path": f"{name}.pressure.vti", "array": "pressure", "unit": "mbar"},
    },
}

p["auxOffset"]["value"] = aux
if opts.get("anchor") == "upstream":
    # The sheets start just inside the low-pressure region instead of being centered in it.
    p["auxStart"]["expression"] = "lpStart + margin"
m["record"] = {"planes": [
    {"name": "intoLowPressure", "planePoint": {"expression": ["0", "0", "lpStart"], "unit": "mm"}, "normal": {"value": [0, 0, 1]}},
]}

m["description"] = (
    "The Ion Processor's operating cycle on the ion-processor-3d geometry: m/z 524 injected at 10 eV "
    "into nitrogen whose pressure is read off the paper's Figure 4, cooled in the high-pressure region "
    "held 3 V below the low-pressure one, moved across by lifting it 1.5 V above with the wedges at "
    "+12 V, gathered at the slot by the auxiliary electrodes, then the low-pressure RF quenched at a "
    "zero crossing - top and bottom first, the sides half a cycle later - with -500 V on the Pull and "
    "the upper side halves and +500 V on the Push and the lower ones. The 4 kV lift is left out: it "
    "moves the whole low-pressure region together. Detector: a plane in the Pull's slot.")

(out / f"{name}.json").write_text(json.dumps(m, indent=2) + "\n", encoding="utf-8", newline="\n")
print(f"wrote {out / (name + '.json')}: {total:.3f} us of cycle, {ions} ions")
