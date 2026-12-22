"""Builds the Ion Processor's operating cycle from the ion-processor-3d template.

Usage, from the repository root:

    python tools/ion-processor-cycle/gen_cycle.py <out-dir> <name> [key=value ...]

Options: stem (mm, the inner auxiliary electrode's stem width; the template's 4.5 when absent),
ions (96), lpScale (how far the low-pressure end of Figure 4's curve is scaled; 1), settle
(RF cycles of the settle phase; 3700.25), aux (V on the outer auxiliary sheets; 5), anchor
(upstream: the sheets start just inside the low-pressure region instead of centered in it),
template (the template to start from; the shipped ion-processor-3d), set.<parameter>
(any template parameter, in its own unit), rfVpp (800), mass (524.3), gate (V on the entrance
once injection ends; 10), together (1 switches all the low-pressure RF off at once), stack (0
leaves the accelerating stack out), plate (V, the stack's first plate; -1000), energy (eV, what the
ions are to have at the detector; 10000), stackGap (mm, from the Pull to that plate; 1), opening (mm, how
long the plate's opening is along the trap; 26), pulse (V, on the Push, and its negative on the Pull;
500), heights
(mm above the axis, separated by commas: the ions are recorded crossing a plane at each, up20 at 20),
cooling (1 records every crossing of the slot's middle along the trap, atSlot, from which cooling.py reads how
warm the ions are),
flare (mm). extractOnly=1 writes
the extraction alone, and takes two more: spread (mm, the packet's length along the extraction;
0.1) and temperature (K; 0). An option not listed here, or one that the chosen mode would not
use, is refused.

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
KNOWN = {"stem", "ions", "lpScale", "settle", "aux", "anchor", "template", "rfVpp", "mass", "stack",
         "energy", "stackGap", "opening", "pulse", "heights", "cooling", "plate", "flare", "gate", "together", "extractOnly", "spread", "temperature"}
opts = {}
for argument in sys.argv[3:]:
    option, equals, given = argument.partition("=")
    if not equals or not given:
        sys.exit(f"'{argument}' is not key=value")
    if option not in KNOWN and not option.startswith("set."):
        sys.exit(f"no option '{option}'; there are {', '.join(sorted(KNOWN))} and set.<parameter>")
    if option in opts:
        sys.exit(f"'{option}' is given twice")
    opts[option] = given


def switch(option, default):
    given = opts.get(option, default)
    if given not in ("0", "1"):
        sys.exit(f"{option} is 0 or 1, not '{given}'")
    return given == "1"


here = pathlib.Path(__file__).resolve().parent
template_path = pathlib.Path(opts.get("template", here.parent.parent / "src" / "Einzel.Library" / "Templates" / "ion-processor-3d.json"))
template = json.loads(template_path.read_text(encoding="utf-8"))
stem = float(opts["stem"]) if "stem" in opts else None
ions = int(opts.get("ions", 96))
lp_scale = float(opts.get("lpScale", 1.0))
settle_cycles = float(opts.get("settle", 3700.25))
aux = float(opts.get("aux", 5.0))
rf_vpp = float(opts.get("rfVpp", 800.0))
mass = float(opts.get("mass", 524.3))
stack = switch("stack", "1")
energy = float(opts.get("energy", 10000.0))
stack_gap = float(opts.get("stackGap", 1.0))
opening = float(opts.get("opening", 26.0))
pulse = float(opts.get("pulse", 500.0))
heights = [float(h) for h in opts["heights"].split(",")] if "heights" in opts else []
plate_potential = float(opts.get("plate", -1000.0))
extract_only = switch("extractOnly", "0")
gate = float(opts.get("gate", 10.0))
together = switch("together", "0")
flare = float(opts["flare"]) if "flare" in opts else None

# An option that would be read by nothing is refused: a run is reported under the options it was given.
unused = {"spread", "temperature"} if not extract_only else {"lpScale", "settle", "gate", "together"}
if not stack:
    unused |= {"plate", "energy", "stackGap", "opening"}
for option in sorted(unused & opts.keys()):
    sys.exit(f"'{option}' does nothing with extractOnly={int(extract_only)} stack={int(stack)}")
if opts.get("anchor", "upstream") != "upstream":
    sys.exit(f"anchor is upstream or absent, not '{opts['anchor']}'")

m = template
m["name"] = name
p = m["parameters"]
f = p["driveFrequency"]["value"] * 1e6  # MHz in the template

if stem is not None:
    p["auxStemWidth"]["value"] = stem

# Any parameter of the template by name: set.toothTop=4 sets toothTop to 4 in its own unit.
for key, value in opts.items():
    if key.startswith("set."):
        if "value" not in p.get(key[4:], {}):
            sys.exit(f"'{key}': the template has no parameter '{key[4:]}' with a value to set")
        p[key[4:]]["value"] = float(value)


def chosen(value, unit, text):
    return {"value": value, "unit": unit, "description": text, "provenance": "chosen"}


p["rfAmplitude"]["value"] = rf_vpp / 2
p["lpTopAmplitude"] = chosen(rf_vpp / 2, "V", "The low-pressure region's top and bottom RF (Pull and Push), zero to peak; quenched first.")
p["lpSideAmplitude"] = chosen(rf_vpp / 2, "V", "The low-pressure region's side RF, zero to peak; quenched half a cycle after the top and bottom.")
p["pullPulse"] = chosen(0.0, "V", "Added to the Pull and the upper halves of the side electrodes at extraction (the paper: -500 V in its Figure 6, -900 in its text).")
p["pushPulse"] = chosen(0.0, "V", "Added to the Push and the lower halves of the side electrodes at extraction (the paper: +500 V in its Figure 6, +900 in its text).")

for e in m["fields"][0]["solve3d"]["electrodes"]:
    n = e["name"]
    if n.startswith("lpPull") or n in ("lpRightUpper", "lpLeftUpper"):
        e["potential"] = {"expression": "lpOffset + pullPulse", "unit": "V"}
    if n in ("lpPush", "lpRightLower", "lpLeftLower"):
        e["potential"] = {"expression": "lpOffset + pushPulse", "unit": "V"}
    if n.startswith("lpPull") or n == "lpPush":
        e["taps"][0]["amplitude"]["expression"] = "lpTopAmplitude"
    if n in ("lpRightUpper", "lpLeftUpper", "lpRightLower", "lpLeftLower"):
        e["taps"][0]["amplitude"]["expression"] = "-lpSideAmplitude"

# The Pull at the slot as the paper's Figure 2d draws it: the slot opens upward in a V, cut into
# the tooth, instead of running straight up through it as a channel 0.8 mm wide and 5 mm deep.
# The Pull becomes the stretch before the slot, the stretch after it, and the two halves of a
# tooth with a V between them over the slot's length. `flare` is the V's half-width where the
# tooth meets the plate, a guess.
# The template builds the Pull this way itself now (slotFlare, fitted); this only sets the V.
if flare is not None and any(e["name"] == "lpPullSlotRight" for e in m["fields"][0]["solve3d"]["electrodes"]):
    p["slotFlare"]["value"] = flare
elif flare is not None:
    p["slotFlare"] = {"value": flare, "unit": "mm", "provenance": "guess",
                      "description": "Half-width of the V above the slot where the Pull's tooth meets its plate. Figure 2d draws a V; its angle is not stated."}
    solve = m["fields"][0]["solve3d"]
    pull = next(e for e in solve["electrodes"] if e["name"] == "lpPull")
    pull.pop("subtract", None)
    after = json.loads(json.dumps(pull))
    after["name"] = "lpPullAfter"
    pull["upper"] = {"expression": "slotZ - slotLength / 2", "unit": "mm"}
    after["lower"] = {"expression": "slotZ + slotLength / 2", "unit": "mm"}
    top = "toothTop + plateThickness"
    wall_top = "slotWidth / 2 + (slotFlare - slotWidth / 2) * (toothTop + plateThickness - inscribedRadius) / (toothTop - inscribedRadius)"
    right = [("slotWidth / 2", "inscribedRadius"), ("toothTip", "inscribedRadius"), ("toothBase", "toothTop"),
             ("plateHalfWidth", "toothTop"), ("plateHalfWidth", top), (wall_top, top)]
    for side, sign in (("Right", ""), ("Left", "-")):
        vertices = [{"x": {"expression": f"{sign}({x})", "unit": "mm"}, "y": {"expression": y, "unit": "mm"}} for x, y in right]
        piece = json.loads(json.dumps(pull))
        piece["name"] = f"lpPullSlot{side}"
        piece["vertices"] = vertices if sign == "" else vertices[::-1]
        piece["lower"] = {"expression": "slotZ - slotLength / 2", "unit": "mm"}
        piece["upper"] = {"expression": "slotZ + slotLength / 2", "unit": "mm"}
        solve["electrodes"].append(piece)
    solve["electrodes"].append(after)

# The accelerating stack toward a detector 50 mm away, as in the paper's Figure 7a: a plate
# with an opening over the slot, held at HV1, and above it apertured plates on a resistive divider
# down to HV2 at the detector. The graded part is a uniform field, which begins a few millimeters
# above the plate: an ideal grid there holds the potential the divider gives that height, so the
# field at the plate's opening is solved for and the ions have the whole of `energy` at the detector.
#
# The grid is not in the instrument. Without it the volume's top face was a mirror half a millimeter
# above the plate, the potential in the opening came to about half the plate's, and the ions reached
# the detector with 5.6 keV where 10 was meant.
if stack:
    grid_gap, grid_thickness = 4.0, 0.5
    pull_top = p["toothTop"]["value"] + p["plateThickness"]["value"]
    plate_top = pull_top + stack_gap + 0.5
    grid_bottom = plate_top + grid_gap
    detector_height = 50.0
    # No field inside the grid: the divider's drop is over the rest of the way to the detector.
    stack_field = (energy - abs(plate_potential)) / (detector_height - plate_top - grid_thickness) * 1e3
    grid_potential = plate_potential - stack_field * grid_gap * 1e-3
    p["stackGap"] = chosen(stack_gap, "mm", "From the Pull's top face to the stack's first plate.")
    p["stackOpening"] = chosen(opening, "mm", "How long the first plate's opening is along the trap. A short one is a lens in that direction.")
    p["stackPlateThickness"] = chosen(0.5, "mm", "The stack's first plate.")
    p["stackGridGap"] = chosen(grid_gap, "mm", "From the first plate to the ideal grid the uniform field begins at.")
    p["stackGridThickness"] = chosen(grid_thickness, "mm", "That grid.")
    p["stackPlatePotential"] = chosen(0.0, "V", "The stack's first plate; set at extraction.")
    p["stackGridPotential"] = chosen(0.0, "V", "What the divider gives the grid's height; set at extraction.")
    p["stackField"] = chosen(stack_field, "V/m", "The uniform accelerating field from the grid to the detector.")
    p["detectorHeight"] = chosen(detector_height, "mm", "From the axis to the detector, the paper's 50 mm.")
    p["stackPlateTop"] = {"expression": "toothTop + plateThickness + stackGap + stackPlateThickness", "unit": "mm"}
    # 0.17 of a cell more: at the plain height a wedge's slanted face sits beside a row of mesh nodes.
    p["stackTop"] = {"expression": "stackPlateTop + stackGridGap + stackGridThickness + 0.17 * cellSize", "unit": "mm"}
    solve = m["fields"][0]["solve3d"]
    half = "slotFlare + margin" if "slotFlare" in p else "slotWidth + margin"
    solve["electrodes"].append({
        "name": "stackPlate", "shape": "box",
        "minX": {"expression": "-plateHalfWidth", "unit": "mm"}, "maxX": {"expression": "plateHalfWidth", "unit": "mm"},
        "minY": {"expression": "stackPlateTop - stackPlateThickness", "unit": "mm"},
        "maxY": {"expression": "stackPlateTop", "unit": "mm"},
        "minZ": {"expression": "lpStart", "unit": "mm"}, "maxZ": {"expression": "lpEnd", "unit": "mm"},
        "potential": {"expression": "stackPlatePotential", "unit": "V"},
        "subtract": [{"shape": "box",
                      "minX": {"expression": f"-({half})", "unit": "mm"}, "maxX": {"expression": half, "unit": "mm"},
                      "minY": {"expression": "stackPlateTop - stackPlateThickness - margin", "unit": "mm"},
                      "maxY": {"expression": "stackPlateTop + margin", "unit": "mm"},
                      "minZ": {"expression": "slotZ - stackOpening / 2", "unit": "mm"},
                      "maxZ": {"expression": "slotZ + stackOpening / 2", "unit": "mm"}}],
    })
    solve["electrodes"].append({
        "name": "stackGrid", "shape": "box", "transparent": True,
        "minX": {"expression": "-plateHalfWidth", "unit": "mm"}, "maxX": {"expression": "plateHalfWidth", "unit": "mm"},
        "minY": {"expression": "stackPlateTop + stackGridGap", "unit": "mm"},
        "maxY": {"expression": "stackTop + margin", "unit": "mm"},
        "minZ": {"expression": "lpStart", "unit": "mm"}, "maxZ": {"expression": "lpEnd", "unit": "mm"},
        "potential": {"expression": "stackGridPotential", "unit": "V"},
    })
    solve["maxY"] = {"expression": "stackTop", "unit": "mm"}
    solve["upperYEdge"] = "neumann"
    m["fields"].append({
        "type": "uniform",
        "field": {"expression": ["0", "stackField", "0"], "unit": "V/m"},
        "region": {
            "minX": {"value": -20, "unit": "mm"}, "maxX": {"value": 20, "unit": "mm"},
            "minY": {"expression": "stackTop", "unit": "mm"},
            "maxY": {"expression": "detectorHeight + margin", "unit": "mm"},
            "minZ": {"expression": "lpStart", "unit": "mm"}, "maxZ": {"expression": "lpEnd", "unit": "mm"},
        },
    })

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
# The gas is between the electrodes. Out past the top and bottom plates it is a hundredth of that, a
# guess: the paper gives no pressure there, and a map that went on up the flight had ions
# colliding all the way to the detector.
ny, y0, dy = 25, -12.0, 1.0
inside = [abs(y0 + j * dy) <= p["toothTop"]["value"] + p["plateThickness"]["value"] + 0.5 for j in range(ny)]
rows = []
for k in range(nz):
    for j in range(ny):
        at = values[k] * (1.0 if inside[j] else 0.01)
        rows.append(f"{at!r} {at!r}")
vti = f"""<?xml version="1.0"?>
<VTKFile type="ImageData" version="1.0" byte_order="LittleEndian">
  <ImageData WholeExtent="0 1 0 {ny - 1} 0 {nz - 1}" Origin="-0.012 {y0 / 1000!r} {z0 / 1000!r}" Spacing="0.024 {dy / 1000!r} {dz / 1000!r}">
    <Piece Extent="0 1 0 {ny - 1} 0 {nz - 1}">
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

m["ion"] = {"massToCharge": {"value": mass, "unit": "Da"}, "chargeNumber": 1}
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
    "planePoint": {"expression": ["0", "detectorHeight" if stack else "inscribedRadius + 2 * margin", "slotZ"], "unit": "mm"},
    "normal": {"value": [0, -1, 0]},
    "radius": {"expression": "4 * slotLength" if stack else "slotLength", "unit": "mm"},
    "planes": [
        {"name": "backOut", "planePoint": {"expression": ["0", "0", "-(lensGap + lensThickness + margin / 2)"], "unit": "mm"},
         "normal": {"value": [0, 0, 1]}},
    ],
}

# Phases in whole RF cycles: cos(2 pi f t) crosses zero at f t = 1/4 + k/2.
cycles = {"inject": 1295, "cool": 4255, "transfer": 9250, "settle": settle_cycles, "quenchTop": 0.5, "extract": 18.5}


def us(n):
    return {"value": n / f * 1e6, "unit": "us"}


m["sequence"] = [
    {"name": "inject", "duration": us(cycles["inject"]),
     "set": {"hpOffset": {"value": -3.0, "unit": "V"}, "wedgeOffset": {"value": 3.0, "unit": "V"},
             "diaphragmPotential": {"value": 1.0, "unit": "V"}}},
    # The injection lens closes once the ions are in: a heavy ion is not stopped in one pass of
    # the high-pressure region, and with the entrance open it leaves on its way back.
    {"name": "cool", "duration": us(cycles["cool"]),
     "set": {"hpOffset": {"value": -3.0, "unit": "V"}, "wedgeOffset": {"value": 3.0, "unit": "V"},
             "diaphragmPotential": {"value": 1.0, "unit": "V"}, "entrancePotential": {"value": gate, "unit": "V"}}},
    {"name": "transfer", "duration": us(cycles["transfer"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 0.5, "unit": "V"},
             "entrancePotential": {"value": gate, "unit": "V"}}},
    {"name": "settle", "duration": us(cycles["settle"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 3.0, "unit": "V"}, "entrancePotential": {"value": gate, "unit": "V"}}},
    {"name": "quenchTop", "duration": us(cycles["quenchTop"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 3.0, "unit": "V"}, "entrancePotential": {"value": gate, "unit": "V"},
             "lpTopAmplitude": {"value": 0.0, "unit": "V"}}},
    {"name": "extract", "duration": us(cycles["extract"]),
     "set": {"hpOffset": {"value": 1.5, "unit": "V"}, "wedgeOffset": {"value": 12.0, "unit": "V"},
             "diaphragmPotential": {"value": 3.0, "unit": "V"}, "entrancePotential": {"value": gate, "unit": "V"},
             "lpTopAmplitude": {"value": 0.0, "unit": "V"}, "lpSideAmplitude": {"value": 0.0, "unit": "V"},
             "pullPulse": {"value": -pulse, "unit": "V"}, "pushPulse": {"value": pulse, "unit": "V"},
             **({"stackPlatePotential": {"value": plate_potential, "unit": "V"},
                 "stackGridPotential": {"value": grid_potential, "unit": "V"}} if stack else {})}},
]
# All four low-pressure RF electrodes switched off at once, instead of the top and bottom half
# a cycle before the sides: the quench half-cycle is dropped and the extraction lasts that much longer.
if together:
    m["sequence"] = [ph for ph in m["sequence"] if ph["name"] != "quenchTop"]
    cycles["extract"] += cycles.pop("quenchTop")
    m["sequence"][-1]["duration"] = us(cycles["extract"])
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
    {"name": "slot", "planePoint": {"expression": ["0", "inscribedRadius + 2 * margin", "slotZ"], "unit": "mm"}, "normal": {"value": [0, 1, 0]}},
    {"name": "intoLowPressure", "planePoint": {"expression": ["0", "0", "lpStart"], "unit": "mm"}, "normal": {"value": [0, 0, 1]}},
]}

m["description"] = (
    "The Ion Processor's operating cycle on the ion-processor-3d geometry: m/z 524 injected at 10 eV "
    "into nitrogen whose pressure is read off the paper's Figure 4, cooled in the high-pressure region "
    "held 3 V below the low-pressure one, moved across by lifting it 1.5 V above with the wedges at "
    "+12 V, gathered at the slot by the auxiliary electrodes, then the low-pressure RF quenched at a "
    "zero crossing - top and bottom first, the sides half a cycle later - with the pulse on the Pull, negative, and "
    "the upper side halves, and positive on the Push and the lower ones. The 4 kV lift is left out: it "
    "moves the whole low-pressure region together. Detector: a plane in the Pull's slot.")

# The extraction alone, to tune the stack: no gas and no RF, the pulse on from the start, and
# a packet at rest across the slot spread along the extraction direction only. Its arrival
# spread at the detector is what a first-order time focus minimizes.
if extract_only:
    del m["sequence"]
    del m["record"]
    for k, v in (("lpTopAmplitude", 0.0), ("lpSideAmplitude", 0.0), ("pullPulse", -pulse), ("pushPulse", pulse)):
        p[k]["value"] = v
    if stack:
        p["stackPlatePotential"]["value"] = plate_potential
        p["stackGridPotential"]["value"] = grid_potential
    m["transport"] = {"mode": "trajectory", "relativeTolerance": 1e-9, "maximumFlightTime": {"value": 20, "unit": "us"}}
    m["source"] = {
        "position": {"expression": ["0", "0", "slotZ"], "unit": "mm"},
        "direction": {"value": [0, 1, 0]},
        "accelerationPotential": {"value": 0, "unit": "V"},
        "cloud": {"ions": ions, "temperature": {"value": float(opts.get("temperature", 0)), "unit": "K"},
                  "longitudinalSpread": {"value": float(opts.get("spread", 0.1)), "unit": "mm"}, "seed": 7},
    }
    m["detector"].pop("planes", None)

# The same for a parameter the cycle gives its own value: rfVpp and aux are how those two are set, and
# the phases move the regions' offsets.
for key, value in opts.items():
    if key.startswith("set."):
        phases = m.get("sequence", [])
        if p[key[4:]]["value"] != float(value) or (phases and all(key[4:] in ph["set"] for ph in phases)):
            sys.exit(f"'{key}' does nothing: the cycle sets {key[4:]} itself")

# The packet on its way to the detector, a plane at each height asked for: where its time focus is.
if heights:
    m.setdefault("record", {"planes": []})["planes"] += [
        {"name": f"up{h:g}", "planePoint": {"value": [0, h, 0], "unit": "mm"}, "normal": {"value": [0, 1, 0]}} for h in heights]

if opts.get("cooling") == "1":
    if extract_only:
        sys.exit("cooling is for a full cycle: extractOnly=1 has no gas to cool in")
    m["record"]["planes"].append(
        {"name": "atSlot", "planePoint": {"expression": ["0", "0", "slotZ"], "unit": "mm"}, "normal": {"value": [0, 0, 1]}})

(out / f"{name}.json").write_text(json.dumps(m, indent=2) + "\n", encoding="utf-8", newline="\n")
print(f"wrote {out / (name + '.json')}: {total:.3f} us of cycle, {ions} ions")
