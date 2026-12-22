"""Writes ion-processor-3d.json: the whole Ion Processor of Stewart, Grinfeld, Wagner et al.,
J. Am. Soc. Mass Spectrom. 35 (2024) 74-81 (PMC10767742), as a volume.

Both regions along one axis, z: the 100 mm high-pressure region, the diaphragm, and the 80 mm
low-pressure region, between a 2 mm entrance aperture and an end electrode.

The electrodes are drawn as the paper's Figure 2 shows them: flat plates stacked on rods, cut by
wire EDM, each a prism along z with its own outline in (x, y).

- The top and bottom RF electrodes of each region are plates with a tapered tooth that runs in to
  the inscribed radius. In the low-pressure region they are the Pull (top, with the 8 by 0.8 mm
  extraction slot through its tooth, opening upward in a V) and the Push.
- The high-pressure region's other RF pair is a sheet each side in the horizontal plane, its
  edge at the inscribed radius.
- The high-pressure region's four auxiliary DC wedges are plates above and below that bend
  diagonally in toward the axis. Their tips run from 4 mm apart across the axis at the entrance
  to 7 mm at the far end; a prism cannot taper, so each is a staircase of short prisms.
- The low-pressure region's side RF electrodes come in from above and below the horizontal
  plane, split by the auxiliary DC sheets that lie in it. Each outer sheet's inner edge is a V:
  flush with the split electrodes across the slot and 0.15 mm further in at both ends. In a
  window of it lies the inner electrode, whose stem reaches the inner edge across the slot.
  Figure 3's 48, 4.5 and 25 mm are read as the sheet before the stem, the stem and the sheet
  after it, which puts the slot 63 percent of the way along the region.

The paper gives the lengths, the inscribed radius, the wedge and sheet distances, the slot and
the entrance aperture; every other size is read off the figure's proportions and marked a guess.
The insulators - the quartz spacers, the alumina rods, the gas restrictor rods - are not drawn.

Run from the repository root:

    python src/Einzel.Library/Templates/generators/ion-processor-3d.py
"""

import json
import pathlib

SOURCE = "Stewart, Grinfeld, Wagner et al., J. Am. Soc. Mass Spectrom. 35 (2024) 74-81"


def q(expression, unit="mm"):
    return {"expression": expression, "unit": unit}


def published(value, unit, low, high, text, where):
    return {"value": value, "unit": unit, "minimum": low, "maximum": high, "description": text,
            "provenance": "published", "source": f"{SOURCE}, {where}"}


def guess(value, unit, low, high, text):
    return {"value": value, "unit": unit, "minimum": low, "maximum": high, "description": text,
            "provenance": "guess"}


def fitted(value, unit, low, high, text, source):
    return {"value": value, "unit": unit, "minimum": low, "maximum": high, "description": text,
            "provenance": "fitted", "source": source}


FOCUS = ("tools/ion-processor-cycle: fitted so the extraction reaches a first-order time focus at the "
         "paper's detector, 50 mm away at 10 keV (its Figure 7a), which the model cannot with a "
         "straight, deeper slot. Other pairs of depth and V reach one too, each at its own stack voltage")


def chosen(value, unit, low, high, text):
    return {"value": value, "unit": unit, "minimum": low, "maximum": high, "description": text}


parameters = {
    "inscribedRadius": published(2.0, "mm", 1.0, 3.5, "Axis to the tip of every RF electrode, r0, the same in both regions.", "p. 75"),
    "hpLength": published(100.0, "mm", 10.0, 300.0, "Length of the high-pressure region's electrodes.", "p. 75"),
    "lpLength": published(80.0, "mm", 10.0, 300.0, "Length of the low-pressure region's electrodes.", "p. 75"),
    "plateThickness": guess(1.0, "mm", 0.3, 2.0, "Thickness of the wire-cut plates."),
    "plateHalfWidth": guess(7.5, "mm", 5.0, 15.0, "Axis to the outer edge of every plate."),
    "toothTop": fitted(4.5, "mm", 4.0, 7.0, "Axis to the underside of the top plate, where its tooth starts; the bottom plate likewise below. 6 mm, read off Figure 2, gave no time focus: an ion spends too long in the weak field of a deep slot.", FOCUS),
    "toothBase": guess(2.5, "mm", 1.0, 4.0, "Half the width of each tooth where it leaves its plate."),
    "toothTip": guess(0.8, "mm", 0.3, 1.5, "Half the width of each tooth at its tip, at the inscribed radius."),
    "wedgeLevel": guess(3.5, "mm", 2.5, 5.0, "Axis to the middle of the plates the high-pressure wedges are cut from, above and below."),
    "wedgeInnerEntrance": published(2.0, "mm", 1.5, 3.0, "Axis to each wedge's tip at the entrance end: half the 4 mm the paper gives between opposite wedges.", "p. 75"),
    "wedgeInnerExit": published(3.5, "mm", 1.5, 4.0, "The same at the far end of the high-pressure region: half of 7 mm.", "p. 75"),
    "wedgeHalfThickness": guess(0.35, "mm", 0.1, 0.8, "Half the thickness of each wedge's diagonal arm."),
    "wedgeSteps": chosen(10, "1", 1, 50, "How many straight segments each tapered wedge is drawn in: a prism cannot taper, so the taper is a staircase of this many steps."),
    "sideLevel": guess(3.0, "mm", 2.0, 4.5, "Axis to the middle of the plates the low-pressure side electrodes are cut from, above and below."),
    "sideFace": guess(0.8, "mm", 0.3, 1.5, "Height of each low-pressure side electrode's face at the inscribed radius."),
    "splitGap": guess(0.6, "mm", 0.3, 1.5, "Gap between the upper and lower low-pressure side electrodes at their tips, where the auxiliary DC sheet lies."),
    "regionGap": guess(1.0, "mm", 0.3, 5.0, "Gap between the end of each region's electrodes and the diaphragm."),
    "diaphragmThickness": guess(0.5, "mm", 0.2, 3.0, "Thickness of the diaphragm."),
    "diaphragmRadius": guess(2.4, "mm", 2.05, 4.0, "Radius of the diaphragm's opening: the paper says only that it slightly exceeds the inscribed diameter."),
    "entranceRadius": published(1.0, "mm", 0.2, 3.0, "Radius of the entrance aperture: a 2 mm steel aperture.", "p. 75"),
    "lensGap": guess(1.0, "mm", 0.3, 5.0, "Gap between the entrance aperture, or the end electrode, and the electrodes it faces."),
    "lensThickness": guess(0.5, "mm", 0.2, 3.0, "Thickness of the entrance aperture and the end electrode."),
    "slotLength": published(8.0, "mm", 1.0, 40.0, "Length of the extraction slot through the Pull electrode's tooth, along the axis.", "p. 75"),
    "slotWidth": published(0.8, "mm", 0.2, 1.4, "Width of the extraction slot.", "p. 75"),
    "slotFlare": fitted(2.2, "mm", 0.5, 2.4, "Half-width of the V that opens upward from the slot, where the Pull's tooth meets its plate. Figure 2d draws the Pull at the point of extraction as a V; its angle is not stated.", FOCUS),
    "trenchLength": guess(24.0, "mm", 8.0, 40.0, "How far the V runs along the Pull, centered on the slot. Figure 2a draws it as an open trench well past the slot at both ends; how far is not stated. A V that ended with the slot, as this template first had it, is a pocket whose end walls squeeze the packet along the trap as it leaves."),
    "slotFloor": guess(0.4, "mm", 0.1, 1.5, "Thickness of the trench's floor at the tooth's tip, which only the slot goes through."),
    "auxOuterLength": published(48.0, "mm", 5.0, 70.0, "Figure 3's 48: the length of each outer auxiliary DC sheet upstream of the inner electrode's stem, read as such from the drawing.", "Figure 3"),
    "auxStemWidth": published(4.5, "mm", 1.0, 10.0, "Figure 3's 4.5: read as the width, along the axis, of the stem by which the inner auxiliary DC electrode reaches the sheet's inner edge, across the slot.", "Figure 3"),
    "auxInnerLength": published(25.0, "mm", 5.0, 40.0, "Figure 3's 25: read as the length of the sheet downstream of that stem, where the inner electrode lies in a window of the outer one.", "Figure 3"),
    "auxInnerMiddle": published(2.0, "mm", 1.5, 3.0, "Axis to the inner edge of each outer auxiliary DC sheet at its widest, across the slot: half of 4 mm, flush with the split electrodes.", "p. 76"),
    "auxInnerEnds": published(1.85, "mm", 1.0, 3.0, "The same at both ends: half of 3.7 mm, 0.15 mm into the quadrupole's volume.", "p. 76"),
    "auxThickness": guess(0.2, "mm", 0.05, 0.5, "Thickness of the auxiliary DC sheets: laser-cut sheet steel."),
    "auxGap": guess(0.3, "mm", 0.1, 1.0, "Cut between the inner auxiliary DC electrode and the outer sheet round it."),
    "auxWindowInner": guess(3.0, "mm", 2.2, 5.0, "Axis to the inner side of the window in the outer sheet that holds the inner electrode."),
    "auxWindowOuter": guess(5.5, "mm", 3.5, 7.0, "Axis to the outer side of that window."),
    "auxEntranceGap": guess(0.5, "mm", 0.1, 3.0, "How far into the low-pressure region the auxiliary sheets begin. Centered in the region, they left 1.25 mm before them in which the potential dips between the diaphragm and the sheets, and the cycle study (tools/ion-processor-cycle) found ions settling there instead of at the slot."),
    "auxEndCap": guess(2.5, "mm", 0.5, 6.0, "Length of outer sheet left beyond the window at the downstream end, where Figure 3 shows a mounting hole."),
    "rfAmplitude": chosen(400.0, "V", 0.0, 1000.0, "RF, zero to peak, the same on both regions: 800 V peak to peak, inside the paper's 250-2000 V. The top and bottom electrodes take one phase, the side ones the other."),
    "driveFrequency": published(3.7, "MHz", 0.5, 10.0, "RF frequency.", "p. 75"),
    "hpOffset": chosen(1.5, "V", -50.0, 50.0, "The high-pressure region's DC, 1 to 2 V above the low-pressure region's so ions drift into it (p. 76)."),
    "wedgeOffset": chosen(3.0, "V", -30.0, 30.0, "The wedges above the high-pressure RF electrodes, which pushes ions on toward the low-pressure region (p. 76: +3 V)."),
    "lpOffset": chosen(0.0, "V", -50.0, 50.0, "The low-pressure region's DC."),
    "auxOffset": chosen(5.0, "V", -30.0, 30.0, "The outer auxiliary DC sheets above the low-pressure RF electrodes: a positive offset gathers ions where they are widest apart, across the slot (p. 76)."),
    "auxInnerOffset": chosen(-5.0, "V", -30.0, 30.0, "The inner auxiliary DC electrodes, biased negative to squeeze the ions along the axis at the slot (p. 76; Figure 1 marks -5 V)."),
    "entrancePotential": chosen(0.0, "V", -100.0, 100.0, "The entrance aperture."),
    "diaphragmPotential": chosen(1.0, "V", -100.0, 100.0, "The diaphragm between the regions."),
    "endPotential": chosen(10.0, "V", -100.0, 100.0, "The end electrode, which turns ions back."),
    "ionEnergy": chosen(10.0, "V", 0.1, 200.0, "Injection energy: the paper injects at 5 to 200 eV. At 5 eV most ions turn back at the entrance, against the wedges' offset."),
    "launchOffset": chosen(0.2, "mm", 0.0, 1.0, "How far off the axis the ions start, in x and in y."),
    "flightTime": chosen(400.0, "us", 1.0, 10000.0, "How long ions are flown."),
    "cellSize": chosen(0.37, "mm", 0.2, 2.0, "Grid cell, asked for: each axis rounds its interval count up to a power of two, so this is 0.25 by 0.19 by 0.37 mm, about 2.2 million nodes. Under 0.365 mm the axis doubles to 1024 intervals and twice the nodes; at 0.5 mm the plates crowd so close against the mesh that the solve holds more cut links than einzel estimate bills a volume for. The slot is three cells across and the auxiliary sheets are thinner than one, which the cut cells carry."),
    "margin": chosen(0.5, "mm", 0.1, 2.0, "Room between the plates and the solve's walls, and how far a cut runs past what it cuts through."),
    "sideRun": guess(2.0, "mm", 1.0, 4.0, "How far out from the inscribed radius each low-pressure side electrode's slanted arm meets its plate."),
    "pullTrench": {"expression": "max(trenchLength, slotLength + 2 * margin)", "unit": "mm"},
    "pullSlotTip": {"expression": "max(toothTip, slotWidth / 2 + margin / 10)", "unit": "mm"},
    "pullSlotFlare": {"expression": "min(slotFlare, toothBase - margin / 10)", "unit": "mm"},
    "meshShift": {"expression": "cellSize / 10", "unit": "mm"},
    "meshShiftX": {"expression": "cellSize / 8", "unit": "mm"},
    "meshShiftZ": {"expression": "cellSize * 2 / 5", "unit": "mm"},
    "domainHalfWidth": {"expression": "plateHalfWidth + margin", "unit": "mm"},
    "lpStart": {"expression": "hpLength + 2 * regionGap + diaphragmThickness", "unit": "mm"},
    "lpEnd": {"expression": "lpStart + lpLength", "unit": "mm"},
    "lpMiddle": {"expression": "lpStart + lpLength / 2", "unit": "mm"},
    "auxLength": {"expression": "auxOuterLength + auxStemWidth + auxInnerLength", "unit": "mm"},
    "auxStart": {"expression": "lpStart + auxEntranceGap", "unit": "mm"},
    "auxEnd": {"expression": "auxStart + auxLength", "unit": "mm"},
    "stemStart": {"expression": "auxStart + auxOuterLength", "unit": "mm"},
    "stemEnd": {"expression": "stemStart + auxStemWidth", "unit": "mm"},
    "slotZ": {"expression": "stemStart + auxStemWidth / 2", "unit": "mm"},
    "trenchStart": {"expression": "max(slotZ - pullTrench / 2, lpStart + margin / 10)", "unit": "mm"},
    "trenchEnd": {"expression": "min(slotZ + pullTrench / 2, lpEnd - margin / 10)", "unit": "mm"},
    "domainMinZ": {"expression": "-(lensGap + lensThickness + 2 * margin)", "unit": "mm"},
    "domainMaxZ": {"expression": "lpEnd + lensGap + lensThickness + 2 * margin", "unit": "mm"},
}

electrodes = []


def pt(x, y):
    return {"x": q(x), "y": q(y)}


def prism(name, z0, z1, vertices, potential, amplitude=None, repeat=None, subtract=None):
    e = {"name": name, "shape": "prism", "axis": "z", "lower": q(z0), "upper": q(z1), "vertices": vertices,
         "potential": q(potential, "V")}
    if repeat:
        e["repeat"] = repeat
    if amplitude:
        e["taps"] = [{"drive": "rf", "amplitude": q(amplitude, "V")}]
    if subtract:
        e["subtract"] = subtract
    return e


def mirrored(points, sx, sy):
    """The outline with x and y multiplied by sx and sy, its order reversed where the mirror turns it over."""
    turned = [pt(f"{sx}*({x})" if sx < 0 else x, f"{sy}*({y})" if sy < 0 else y) for x, y in points]
    return turned[::-1] if sx * sy < 0 else turned


def strip(v):
    return [(p["x"]["expression"], p["y"]["expression"]) for p in v]


# A plate along the top with a tooth that tapers from toothBase where it leaves the plate to
# toothTip at the inscribed radius.
TOP = [
    ("-plateHalfWidth", "toothTop + plateThickness"),
    ("-plateHalfWidth", "toothTop"),
    ("-toothBase", "toothTop"),
    ("-toothTip", "inscribedRadius"),
    ("toothTip", "inscribedRadius"),
    ("toothBase", "toothTop"),
    ("plateHalfWidth", "toothTop"),
    ("plateHalfWidth", "toothTop + plateThickness"),
]


def top_and_bottom(prefix, z0, z1, offset, top_name, bottom_name, subtract=None):
    electrodes.append(prism(f"{prefix}{top_name}", z0, z1, [pt(x, y) for x, y in TOP], offset, "rfAmplitude", subtract=subtract))
    electrodes.append(prism(f"{prefix}{bottom_name}", z0, z1, mirrored(TOP, 1, -1), offset, "rfAmplitude"))


# High-pressure region: top and bottom toothed plates at +RF; a sheet each side in the
# horizontal plane at -RF, its edge at the inscribed radius.
top_and_bottom("hp", "0", "hpLength", "hpOffset", "Top", "Bottom")
SHEET = [("inscribedRadius", "-plateThickness / 2"), ("plateHalfWidth", "-plateThickness / 2"),
         ("plateHalfWidth", "plateThickness / 2"), ("inscribedRadius", "plateThickness / 2")]
electrodes.append(prism("hpRight", "0", "hpLength", [pt(x, y) for x, y in SHEET], "hpOffset", "-rfAmplitude"))
electrodes.append(prism("hpLeft", "0", "hpLength", mirrored(SHEET, -1, 1), "hpOffset", "-rfAmplitude"))

# The four wedges: a plate at wedgeLevel whose inner end bends down the diagonal to a tip at
# distance s from the axis, stepping from wedgeInnerEntrance to wedgeInnerExit along z. With
# a = s / sqrt(2) and h the arm's half thickness, the arm's edges are the diagonal shifted by
# h either way, and they meet the plate's faces at wedgeLevel -/+ t/2 + sqrt(2) h.
a = "((wedgeInnerEntrance + (wedgeInnerExit - wedgeInnerEntrance) * (k + 0.5) / wedgeSteps) / sqrt(2))"
d = "(wedgeHalfThickness / sqrt(2))"
WEDGE = [
    ("plateHalfWidth", "wedgeLevel + plateThickness / 2"),
    ("wedgeLevel + plateThickness / 2 - sqrt(2) * wedgeHalfThickness", "wedgeLevel + plateThickness / 2"),
    (f"{a} - {d}", f"{a} + {d}"),
    (f"{a} + {d}", f"{a} - {d}"),
    ("wedgeLevel - plateThickness / 2 + sqrt(2) * wedgeHalfThickness", "wedgeLevel - plateThickness / 2"),
    ("plateHalfWidth", "wedgeLevel - plateThickness / 2"),
]
for label, sx, sy in (("UpperRight", 1, 1), ("UpperLeft", -1, 1), ("LowerLeft", -1, -1), ("LowerRight", 1, -1)):
    outline = [pt(x, y) for x, y in WEDGE] if sx > 0 and sy > 0 else mirrored(WEDGE, sx, sy)
    electrodes.append(prism(f"wedge{label}", "hpLength * k / wedgeSteps", "hpLength * (k + 1) / wedgeSteps", outline,
                            "hpOffset + wedgeOffset",
                            repeat={"count": {"expression": "wedgeSteps", "unit": "1"}, "index": "k"}))

# Low-pressure region: the Pull (top, slotted through its tooth across the inner auxiliary
# electrodes' stems, where Figure 3 puts the sheets widest apart) and the Push (bottom) at +RF.
top_and_bottom("lp", "lpStart", "lpEnd", "lpOffset", "Pull", "Push")

# The Pull at the slot, as Figure 2d draws it at the point of extraction: the slot opens upward in
# a V cut into the tooth. So the Pull is the stretch before the slot, the stretch after it, and the
# two halves of the tooth with the V between them over the slot's length - prisms, since a hole
# may only be a box, a sphere or a cylinder. A straight slot 0.8 mm wide through a deep tooth was
# the first version: its field-free channel kept the extraction from any time focus.
pull = next(e for e in electrodes if e["name"] == "lpPull")
after = json.loads(json.dumps(pull))
after["name"] = "lpPullAfter"
pull["upper"] = q("trenchStart")
after["lower"] = q("trenchEnd")
#
# Every corner of the parameters' bounds must give a simple outline, so the V is held inside the
# tooth rather than trusted to be: the tooth's tip is kept outside the slot (pullSlotTip), the
# V's width at the plate inside the tooth's base (pullSlotFlare), and the wall where it leaves the
# plate's top inside the plate. Holding the wall's top end in only turns the wall further inside
# the tooth. Along the trap the trench is held inside the region (trenchStart, trenchEnd), so a slot
# near either end has a trench that stops there. At the template's own values none of these binds, and the outline is the one the
# fit was made with.
TOP = "toothTop + plateThickness"
WALL_TOP = ("min(plateHalfWidth - margin / 10, slotWidth / 2 + (pullSlotFlare - slotWidth / 2)"
            " * (toothTop + plateThickness - inscribedRadius) / (toothTop - inscribedRadius))")
V_HALF = [("slotWidth / 2", "inscribedRadius"), ("pullSlotTip", "inscribedRadius"), ("toothBase", "toothTop"),
          ("plateHalfWidth", "toothTop"), ("plateHalfWidth", TOP), (WALL_TOP, TOP)]
for label, sx in (("Right", 1), ("Left", -1)):
    piece = json.loads(json.dumps(pull))
    piece["name"] = f"lpPullSlot{label}"
    piece["vertices"] = [pt(x, y) for x, y in V_HALF] if sx > 0 else mirrored(V_HALF, -1, 1)
    piece["lower"] = q("trenchStart")
    piece["upper"] = q("trenchEnd")
    electrodes.append(piece)
# The trench's floor on either side of the slot, filling the V up to slotFloor above the tip.
FLOOR_TOP = "slotWidth / 2 + (pullSlotFlare - slotWidth / 2) * slotFloor / (toothTop - inscribedRadius)"
FLOOR = [("-slotWidth / 2", "inscribedRadius"), ("slotWidth / 2", "inscribedRadius"),
         (FLOOR_TOP, "inscribedRadius + slotFloor"), (f"-({FLOOR_TOP})", "inscribedRadius + slotFloor")]
for label, lower, upper in (("Before", "trenchStart", "slotZ - slotLength / 2"),
                            ("After", "slotZ + slotLength / 2", "trenchEnd")):
    piece = json.loads(json.dumps(pull))
    piece["name"] = f"lpPullFloor{label}"
    piece["vertices"] = [pt(x, y) for x, y in FLOOR]
    piece["lower"], piece["upper"] = q(lower), q(upper)
    electrodes.append(piece)
electrodes.append(after)

# Its side electrodes at -RF: from a plate at sideLevel, an arm slants in to a face at the
# inscribed radius, sideFace tall, just clear of the horizontal plane by splitGap / 2.
SIDE = [
    ("plateHalfWidth", "sideLevel - plateThickness / 2"),
    ("plateHalfWidth", "sideLevel + plateThickness / 2"),
    ("inscribedRadius + sideRun", "sideLevel + plateThickness / 2"),
    ("inscribedRadius", "splitGap / 2 + sideFace"),
    ("inscribedRadius", "splitGap / 2"),
    ("inscribedRadius + sideRun + plateThickness", "sideLevel - plateThickness / 2"),
]
for label, sx, sy in (("RightUpper", 1, 1), ("LeftUpper", -1, 1), ("LeftLower", -1, -1), ("RightLower", 1, -1)):
    outline = [pt(x, y) for x, y in SIDE] if sx > 0 and sy > 0 else mirrored(SIDE, sx, sy)
    electrodes.append(prism(f"lp{label}", "lpStart", "lpEnd", outline, "lpOffset", "-rfAmplitude"))

# The auxiliary DC electrodes in the horizontal plane, as Figure 3 draws them: each side an outer
# sheet whose inner edge is a V, 1.85 mm from the axis at both ends and 2.0 mm at the slot, and an
# inner electrode in a window of it whose stem reaches the inner edge across the slot. Prisms along
# y, outlined in (x, z), which a vertex writes as its x and y: the two world axes other than the
# prism's, in order.
LEFT_EDGE = "auxInnerEnds + (auxInnerMiddle - auxInnerEnds) * (({z}) - auxStart) / (slotZ - auxStart)"
RIGHT_EDGE = "auxInnerEnds + (auxInnerMiddle - auxInnerEnds) * (auxEnd - ({z})) / (auxEnd - slotZ)"
OUTER = [
    ("auxInnerEnds", "auxStart"),
    (LEFT_EDGE.format(z="stemStart - auxGap"), "stemStart - auxGap"),
    ("auxWindowOuter", "stemStart - auxGap"),
    ("auxWindowOuter", "auxEnd - auxEndCap"),
    ("auxWindowInner", "auxEnd - auxEndCap"),
    ("auxWindowInner", "stemEnd + auxGap"),
    (RIGHT_EDGE.format(z="stemEnd + auxGap"), "stemEnd + auxGap"),
    ("auxInnerEnds", "auxEnd"),
    ("plateHalfWidth", "auxEnd"),
    ("plateHalfWidth", "auxStart"),
]
INNER = [
    ("auxInnerMiddle", "stemStart"),
    ("auxWindowOuter - auxGap", "stemStart"),
    ("auxWindowOuter - auxGap", "auxEnd - auxEndCap - auxGap"),
    ("auxWindowInner + auxGap", "auxEnd - auxEndCap - auxGap"),
    ("auxWindowInner + auxGap", "stemEnd"),
    ("auxInnerMiddle", "stemEnd"),
]


def sheet(name, outline, sign, potential):
    vertices = [{"x": q(f"{sign}({x})"), "y": q(z)} for x, z in outline]
    return {
        "name": name, "shape": "prism", "axis": "y",
        "lower": q("-auxThickness / 2"), "upper": q("auxThickness / 2"),
        "vertices": vertices if sign == "" else vertices[::-1],
        "potential": q(potential, "V"),
    }


for side, sign in (("Right", ""), ("Left", "-")):
    electrodes.append(sheet(f"aux{side}", OUTER, sign, "lpOffset + auxOffset"))
    electrodes.append(sheet(f"auxInner{side}", INNER, sign, "lpOffset + auxInnerOffset"))


def disk(name, z0, z1, potential, radius=None):
    e = {"name": name, "shape": "box",
         "minX": q("-plateHalfWidth"), "maxX": q("plateHalfWidth"),
         "minY": q("-(toothTop + plateThickness)"), "maxY": q("toothTop + plateThickness"),
         "minZ": q(z0), "maxZ": q(z1), "potential": q(potential, "V")}
    if radius:
        e["subtract"] = [{"shape": "cylinder", "axis": "z", "centerX": q("0"), "centerY": q("0"),
                          "radius": q(radius), "lower": q(f"({z0}) - margin"), "upper": q(f"({z1}) + margin")}]
    return e


electrodes.append(disk("entrance", "-(lensGap + lensThickness)", "-lensGap", "entrancePotential", "entranceRadius"))
electrodes.append(disk("diaphragm", "hpLength + regionGap", "hpLength + regionGap + diaphragmThickness", "diaphragmPotential", "diaphragmRadius"))
electrodes.append(disk("end", "lpEnd + lensGap", "lpEnd + lensGap + lensThickness", "endPotential"))

model = {
    "schemaVersion": "0.34",
    "name": "ion-processor-3d",
    "description": (
        "The whole Ion Processor of the Orbitrap Astral (Stewart, Grinfeld, Wagner et al., JASMS 2024, "
        "PMC10767742) as a volume: the 100 mm high-pressure region, the diaphragm and the 80 mm "
        "low-pressure region, each a rectilinear quadrupole at a 2 mm inscribed radius on one 3.7 MHz "
        "RF, between a 2 mm entrance aperture and an end electrode. The electrodes are the paper's "
        "Figure 2: wire-cut plates stacked on rods. In each region the top and bottom RF electrodes are "
        "plates with a tapered tooth running in to the inscribed radius - in the low-pressure region the "
        "Pull, with the 8 by 0.8 mm extraction slot through its tooth opening upward in a V, and the Push. The high-pressure "
        "region's other RF pair is a sheet each side in the horizontal plane, and its four DC wedges are "
        "plates above and below that bend diagonally in toward the axis, their tips running from 4 mm "
        "apart at the entrance to 7 mm at the far end (drawn as a staircase). The low-pressure region's "
        "side RF electrodes slant in from above and below the horizontal plane, split by the auxiliary DC "
        "sheet that lies in it, whose inner edge is a V gathering ions across the slot, and in a window "
        "of each sheet an inner DC electrode biased the other way, its stem reaching in across the slot "
        "(the paper's Figure 3, which puts the slot past the region's middle). The "
        "rectilinear-trap template is a much simpler cross-section of the same device at the slot. The "
        "voltages are one moment of the paper's cycle - ions moving from the high-pressure region into "
        "the low-pressure one - flown in vacuum. Not modeled: the gas, the insulators, the openings cut "
        "in the sheets, the Push electrode's pumping window, the extraction pulse, and every size "
        "marked as a guess, which is read off the figure's proportions."),
    "ion": {"massToCharge": {"value": 524.3, "unit": "Da"}, "chargeNumber": 1},
    "source": {
        "position": {"expression": ["launchOffset", "launchOffset", "-lensGap / 2"], "unit": "mm"},
        "direction": {"value": [0, 0, 1]},
        "accelerationPotential": q("ionEnergy", "V"),
        "cloud": {"ions": 12, "temperature": {"value": 300, "unit": "K"}, "seed": 20261220},
    },
    "detector": {"planePoint": {"expression": ["0", "0", "lpEnd"], "unit": "mm"}, "normal": {"value": [0, 0, -1]}},
    "transport": {"mode": "trajectory", "relativeTolerance": 1e-8, "maximumFlightTime": q("flightTime", "us")},
    "parameters": parameters,
    "fields": [{
        "type": "solved3d",
        "solve3d": {
            "drives": [{"name": "rf", "frequency": q("driveFrequency", "MHz"), "waveform": "sinusoid"}],
            "minX": q("-domainHalfWidth + meshShiftX"), "maxX": q("domainHalfWidth + meshShiftX"),
            "minY": q("-(toothTop + plateThickness + margin) + meshShift"), "maxY": q("toothTop + plateThickness + margin + meshShift"),
            "minZ": q("domainMinZ + meshShiftZ"), "maxZ": q("domainMaxZ + meshShiftZ"),
            "cellSize": q("cellSize"),
            "electrodes": electrodes,
        },
    }],
}

out = pathlib.Path(__file__).resolve().parent.parent / "ion-processor-3d.json"
out.write_text(json.dumps(model, indent=2) + "\n", encoding="utf-8", newline="\n")
print(f"wrote {out}: {len(electrodes)} electrode declarations")
