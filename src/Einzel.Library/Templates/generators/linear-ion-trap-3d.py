"""Generate the linear-ion-trap-3d template: the 2002 trap's three axial sections in a volume solve.

    python src/Einzel.Library/Templates/generators/linear-ion-trap-3d.py src/Einzel.Library/Templates/linear-ion-trap-3d.json

The cross-section is the one linear-ion-trap.py draws - the same hyperbolic half-rod outline,
the same slot - extruded along z as prisms: three sections per rod at their own DC, the
ejection slot only in the centre section, and two end lenses with a square aperture. The
axial DC structure is what the cross-section cannot say and what this template is for.
Edit this file and regenerate rather than hand-editing the template.
"""
import json
import sys

FACE_SEGMENTS = 24
OUT = sys.argv[1] if len(sys.argv) > 1 else "linear-ion-trap-3d.json"


def q(expr, unit):
    return {"expression": expr, "unit": unit}


def half_rod_vertices(axis, sign, half, slot_param, stretch_expr):
    """The 2-D half-rod outline, in (x, y), as one run on the hyperbola plus the back and slot corners."""
    s = f"({slot_param} + (rodHalfWidth - {slot_param}) * k / {FACE_SEGMENTS})"
    r = f"({stretch_expr}inscribedRadius * sqrt(1 + ({s} / inscribedRadius) * ({s} / inscribedRadius)))"
    along = f"{'' if sign > 0 else '-'}{r}"
    across = f"{'' if half > 0 else '-'}{s}"
    back = f"{'' if sign > 0 else '-'}({stretch_expr}rodDepth)"
    mouth = f"({stretch_expr}inscribedRadius * sqrt(1 + ({slot_param} / inscribedRadius) * ({slot_param} / inscribedRadius)) + slotDepth)"
    channel_end = f"{'' if sign > 0 else '-'}{mouth}"
    # Both corners of the cut-away stay inside the rod's side whatever the slot and the
    # rod's width are, or the outline would cross itself.
    # ... and the front corners stay behind the hyperbolic face, which reaches the
    # channel's end at this distance from the slot plane.
    face_reach = f"(0.9 * inscribedRadius * sqrt((sqrt(1 + ({slot_param} / inscribedRadius) * ({slot_param} / inscribedRadius)) + slotDepth / inscribedRadius) * (sqrt(1 + ({slot_param} / inscribedRadius) * ({slot_param} / inscribedRadius)) + slotDepth / inscribedRadius) - 1))"
    relief = f"{'' if half > 0 else '-'}max({slot_param}, min(min(reliefRatio * {slot_param}, 0.9 * rodHalfWidth), {face_reach}))"
    relief_back = f"{'' if half > 0 else '-'}max({slot_param}, min(reliefBackRatio * {slot_param}, 0.9 * rodHalfWidth))"
    verts = [
        (along, across, FACE_SEGMENTS + 1),
        (back, f"{'' if half > 0 else '-'}rodHalfWidth", None),
        (back, relief_back, None),
        (channel_end, relief, None),
        (channel_end, f"{'' if half > 0 else '-'}{slot_param}", None),
    ]

    def vertex(a, b, count):
        x, y = (a, b) if axis == "x" else (b, a)
        v = {"x": q(x, "mm"), "y": q(y, "mm")}
        if count is not None:
            v = {"count": {"value": count, "unit": "1"}, "index": "k", **v}
        return v

    return [vertex(a, b, c) for a, b, c in verts]


def prism(name, axis, sign, half, slot_param, stretch_expr, lower, upper, potential, taps):
    return {
        "name": name,
        "shape": "prism",
        "axis": "z",
        "lower": q(lower, "mm"),
        "upper": q(upper, "mm"),
        "vertices": half_rod_vertices(axis, sign, half, slot_param, stretch_expr),
        "potential": q(potential, "V"),
        "taps": taps,
    }


rf_x = {"drive": "rf", "amplitude": q("-rfAmplitude", "V")}
rf_y = {"drive": "rf", "amplitude": q("rfAmplitude", "V")}
ex_plus = {"drive": "excite", "amplitude": q("0.5 * exciteAmplitude", "V")}
ex_minus = {"drive": "excite", "amplitude": q("-0.5 * exciteAmplitude", "V")}

# Three sections: front (z negative), centre, back. The slits are cut only in the centre
# section, and there are TWO of them - one in each x rod, with a detector behind each, which
# is how the released instrument ejects. The 2002 paper's device is the prototype and has
# one; set slotXMinus to zero for that.
# The quadrupolar DC (dcOffset, x pair up and y pair down) sets Mathieu a; the end offset
# is common to all four rods of a section - that is what makes an axial well. Written
# quadrupolar, as the first draft had it, it is zero on the axis and makes none.
sections = [
    ("front", "-(centreHalfLength + sectionGap + endLength)", "-(centreHalfLength + sectionGap)", "dcOffset + endOffset", "-dcOffset + endOffset", "noSlot", "noSlot"),
    ("centre", "-centreHalfLength", "centreHalfLength", "dcOffset", "-dcOffset", "slotXPlus", "slotXMinus"),
    ("back", "centreHalfLength + sectionGap", "centreHalfLength + sectionGap + endLength", "dcOffset + endOffset", "-dcOffset + endOffset", "noSlot", "noSlot"),
]

electrodes = []
for section, lower, upper, x_dc, y_dc, x_slot, x_minus_slot in sections:
    electrodes += [
        prism(f"{section}XPlusUpper", "x", +1, +1, x_slot, "xStretch + ", lower, upper, x_dc, [rf_x, ex_plus]),
        prism(f"{section}XPlusLower", "x", +1, -1, x_slot, "xStretch + ", lower, upper, x_dc, [rf_x, ex_plus]),
        prism(f"{section}XMinusUpper", "x", -1, +1, x_minus_slot, "xStretch + ", lower, upper, x_dc, [rf_x, ex_minus]),
        prism(f"{section}XMinusLower", "x", -1, -1, x_minus_slot, "xStretch + ", lower, upper, x_dc, [rf_x, ex_minus]),
        prism(f"{section}YPlusRight", "y", +1, +1, "noSlot", "yStretch + ", lower, upper, y_dc, [rf_y]),
        prism(f"{section}YPlusLeft", "y", +1, -1, "noSlot", "yStretch + ", lower, upper, y_dc, [rf_y]),
        prism(f"{section}YMinusRight", "y", -1, +1, "noSlot", "yStretch + ", lower, upper, y_dc, [rf_y]),
        prism(f"{section}YMinusLeft", "y", -1, -1, "noSlot", "yStretch + ", lower, upper, y_dc, [rf_y]),
    ]


# The detector behind each ejection slit, from Figure 3 of the 2002 paper: a conversion dynode
# cup seen face-on from above, inside a ring taken here to be its grounded shield. The cup is a
# disc and CUP_RINGS - 1 rings, each face lower than the last on a parabola, since no primitive
# here is a dish; the shield is two half rings and a cap. Each side is a solve of its own, on
# its own coarser mesh, starting at the trap solve's grounded outer face.
CUP_RINGS = 6
ARC = 25


def arc_ring(name, sx, half, inner, outer, lower, upper, potential):
    centre = "dynodeCentreX"
    s = "" if half > 0 else "-"
    return {
        "name": name, "shape": "prism", "axis": "y", "lower": q(lower, "mm"), "upper": q(upper, "mm"),
        "vertices": [
            {"count": {"value": ARC, "unit": "1"}, "index": "j",
             "x": q(f"{sx}({centre} + {outer} * cosPi(j / {ARC - 1}))", "mm"), "y": q(f"{s}{outer} * sinPi(j / {ARC - 1})", "mm")},
            {"count": {"value": ARC, "unit": "1"}, "index": "j",
             "x": q(f"{sx}({centre} - {inner} * cosPi(j / {ARC - 1}))", "mm"), "y": q(f"{s}{inner} * sinPi(j / {ARC - 1})", "mm")},
        ],
        "potential": q(potential, "V"),
    }


def detector_solve(side, sx):
    centre = f"{sx}dynodeCentreX"
    top = "dynodeHeight + cupDepth + dynodeThickness"
    electrodes = []
    for k in range(CUP_RINGS):
        face = f"dynodeHeight + cupDepth * {1 - ((k + 0.5) / CUP_RINGS) ** 2:.6f}"
        if k == 0:
            electrodes.append({
                "name": f"dynode{side}-0", "shape": "cylinder", "axis": "y",
                "centreX": q(centre, "mm"), "centreY": q("0 * dynodeHeight", "mm"), "centreZ": q("0 * dynodeHeight", "mm"),
                "radius": q(f"dynodeRadius / {CUP_RINGS}", "mm"), "lower": q(face, "mm"), "upper": q(top, "mm"),
                "potential": q("dynodePotential", "V"),
            })
            continue
        for label, half in (("a", +1), ("b", -1)):
            electrodes.append(arc_ring(
                f"dynode{side}-{k}{label}", sx, half,
                f"dynodeRadius * {k / CUP_RINGS:.6f}", f"dynodeRadius * {(k + 1) / CUP_RINGS:.6f}", face, top, "dynodePotential"))
    for label, half in (("a", +1), ("b", -1)):
        electrodes.append(arc_ring(f"shield{side}-{label}", sx, half, "shieldInner", "shieldOuter", f"min(shieldRim, {top})", f"{top} + shieldGap", "0 * dynodePotential"))
    electrodes.append({
        "name": f"shield{side}-cap", "shape": "cylinder", "axis": "y",
        "centreX": q(centre, "mm"), "centreY": q("0 * dynodeHeight", "mm"), "centreZ": q("0 * dynodeHeight", "mm"),
        "radius": q("shieldOuter", "mm"), "lower": q(f"{top} + shieldGap", "mm"), "upper": q(f"{top} + shieldGap + dynodeThickness", "mm"),
        "potential": q("0 * dynodePotential", "V"),
    })
    near, far = "domainHalfWidth", "detectorFarX"
    return {
        "type": "solved3d",
        "solve3d": {
            "minX": q(near if sx == "" else f"-{far}", "mm"), "maxX": q(far if sx == "" else f"-{near}", "mm"),
            "minY": q("-detectorDepthY", "mm"), "maxY": q(f"{top} + shieldGap + dynodeThickness + shieldGap", "mm"),
            "minZ": q("-domainHalfLength", "mm"), "maxZ": q("domainHalfLength", "mm"),
            "cellSize": q("detectorCellSize", "mm"),
            "electrodes": electrodes,
        },
    }



def lens(name, z_lower, z_upper):
    """A plate with a square aperture, as four boxes round the hole."""
    a = "lensAperture / 2"
    w = "lensHalfWidth"
    boxes = []
    for part, (x0, x1, y0, y1) in {
        "Top": (f"-{w}", w, a, w),
        "Bottom": (f"-{w}", w, f"-{w}", f"-{a}"),
        "Left": (f"-{w}", f"-{a}", f"-{a}", a),
        "Right": (a, w, f"-{a}", a),
    }.items():
        boxes.append({
            "name": f"{name}{part}", "shape": "box",
            "minX": q(x0, "mm"), "maxX": q(x1, "mm"),
            "minY": q(y0, "mm"), "maxY": q(y1, "mm"),
            "minZ": q(z_lower, "mm"), "maxZ": q(z_upper, "mm"),
            "potential": q("lensPotential", "V"),
        })
    return boxes


electrodes += lens("frontLens", "-(rodHalfLength + lensGap + lensThickness)", "-(rodHalfLength + lensGap)")
electrodes += lens("backLens", "rodHalfLength + lensGap", "rodHalfLength + lensGap + lensThickness")

doc = {
    "schemaVersion": "0.19",
    "name": "linear-ion-trap-3d",
    "description": (
        "The 2002 linear ion trap (Schwartz, Senko, Syka, JASMS 2002) as a volume: the same hyperbolic half-rods and "
        "0.25 mm slits as the linear-ion-trap cross-section, extruded along the axis as prisms and cut into the paper's "
        "three axial sections of 12, 37 and 12 mm, each at its own DC offset, with the slits only in the centre section "
        "and a plate lens with a 2 mm aperture at each end. Behind each slit a conversion dynode cup at -15 kV in a grounded shield, from the paper's Figure 3, each on a solve of its own: an ejected ion ends on a dynode. THE RELEASED INSTRUMENT EJECTS BOTH WAYS - a slit in each "
        "x rod with a detector behind each - which is what this carries; the 2002 paper's device is the prototype and "
        "has one, at slotXMinus zero. The end sections' DC offset makes the axial well, which is the thing this "
        "template exists to hold and a cross-section cannot: the paper's 3 V lifts the ends above the centre and traps "
        "along z. The paper "
        "argues that applying the RF and the dipole excitation equally across all three sections keeps the excitation "
        "field free of an axial component in the centre section, which a single-section trap with DC end lenses cannot "
        "do, and that is what this template exists to measure. The cross-section is generated from the same outline as "
        "linear-ion-trap, so anything measured there about the slot and the stretch holds here. Not modelled: the gaps' "
        "exact widths and the lenses' thickness, which the paper does not give."
    ),
    "parameters": {
        "inscribedRadius": {"value": 4.0, "unit": "mm", "minimum": 1.0, "maximum": 20.0, "description": "Axis to the vertex of each hyperbolic rod face, r0. Published: 4 mm."},
        "rodHalfWidth": {"value": 6.0, "unit": "mm", "minimum": 1.0, "maximum": 30.0, "description": "Half the width of a rod across the face, where the hyperbola is truncated. Not published."},
        "rodDepth": {"value": 12.0, "unit": "mm", "minimum": 4.0, "maximum": 60.0, "description": "Axis to the flat back of an unstretched rod."},
        "xStretch": {"value": 0.75, "unit": "mm", "minimum": -2.0, "maximum": 5.0, "description": "How far the x rod pair is moved outward. Published: 0.75 mm."},
        "yStretch": {"value": 0.0, "unit": "mm", "minimum": -2.0, "maximum": 5.0, "description": "How far the y rod pair is moved outward. Zero in the 2002 trap."},
        "slotXPlus": {"value": 0.125, "unit": "mm", "minimum": 0.0, "maximum": 2.0, "description": "Half the height of the ejection slot through the centre section's +x rod. Published: 0.25 mm high, along the centre section."},
        "slotXMinus": {"value": 0.125, "unit": "mm", "minimum": 0.0, "maximum": 2.0, "description": "Half the height of the ejection slit through the centre section's -x rod. The released instrument ejects radially both ways, a slit in each x rod with a detector behind each, so this matches its opposite. Zero gives the single-slit prototype the 2002 paper describes, whose measured scan-out efficiency is 44 per cent against the 88 it predicts for two slits and two detectors."},
        "noSlot": {"value": 0.0, "unit": "mm", "minimum": 0.0, "maximum": 0.0, "description": "A closed slot, for the rods and sections that have none. Fixed at zero; it exists so every half-rod is the same outline."},
        "slotDepth": {"value": 1.0, "unit": "mm", "minimum": 0.0, "maximum": 20.0, "provenance": "published", "source": "US 6,797,950 B2, Schwartz and Senko, Thermo Finnigan", "description": "How far behind the face a slot keeps its face height before opening into the cut-away. Published for this trap in US 6,797,950 (Schwartz and Senko): for a 4 mm field radius and a 0.25 mm slot a depth of 1.0 mm is the optimum, three to five slot widths preferred. Measured here on a cooled cloud at 128 cells per field radius: 0.5 / 0.75 / 1.0 mm pass 87.9 / 86.0 / 80.6 per cent, the difference going onto the slot's own walls."},
        "reliefRatio": {"value": 8.0, "unit": "1", "minimum": 1.0, "maximum": 40.0, "provenance": "guess", "description": "Half-height of the cut-away where it begins, just behind the slot's channel, as a multiple of the slot's half-height. Not published, and it barely matters once the cut-away tapers: 1 / 4 / 8 / 16 pass 81.0 / 81.1 / 80.6 / 80.2 per cent. One, with reliefBackRatio at one too, is no cut-away, which passes 12 per cent."},
        "reliefBackRatio": {"value": 40.0, "unit": "1", "minimum": 1.0, "maximum": 44.0, "provenance": "fitted", "source": "scan-out through both slits against US 6,797,950 and Schwartz 2002, measured on the cross-section template", "description": "Half-height of the cut-away at the rod's back, as a multiple of the slot's half-height: above reliefRatio the cut-away tapers open toward the detector, equal to it the walls are parallel. The taper is the published shape - US 8,415,617 has the slots narrowest at the electrode surface and opening outward - and its angle is not, so this is fitted: on a cooled cloud at 128 cells per field radius, 8 (parallel) / 16 / 24 / 40 pass 62.9 / 75.6 / 79.0 / 80.6 per cent against the patent's greater than 80 and the 2002 paper's predicted 88, the rest landing on the cut-away's walls."},
        "centreHalfLength": {"value": 18.5, "unit": "mm", "minimum": 5.0, "maximum": 100.0, "description": "Half the centre section's length. Published: 37 mm."},
        "endLength": {"value": 12.0, "unit": "mm", "minimum": 2.0, "maximum": 50.0, "description": "Each end section's length. Published: 12 mm."},
        "sectionGap": {"value": 1.0, "unit": "mm", "minimum": 0.1, "maximum": 5.0, "description": "Axial gap between sections. Not published."},
        "lensGap": {"value": 1.0, "unit": "mm", "minimum": 0.1, "maximum": 10.0, "description": "Gap between the end of the rods and each lens. Not published."},
        "lensThickness": {"value": 1.0, "unit": "mm", "minimum": 0.1, "maximum": 5.0, "description": "Each lens plate's thickness. Not published."},
        "lensAperture": {"value": 2.0, "unit": "mm", "minimum": 0.5, "maximum": 8.0, "description": "The lens aperture, a square of this side. Published: 2 mm."},
        "lensHalfWidth": {"value": 13.0, "unit": "mm", "minimum": 4.0, "maximum": 30.0, "description": "Half the lens plate's width."},
        "rfAmplitude": {"value": 257.0, "unit": "V", "minimum": 0.0, "maximum": 5000.0, "description": "Main RF, zero to peak, y pair up and x pair down. As in linear-ion-trap: the stretched x pair makes q per volt 0.822 of the ideal formula's."},
        "dcOffset": {"value": 0.0, "unit": "V", "minimum": -500.0, "maximum": 500.0, "description": "Steady quadrupolar offset on the centre section: x pair up, y pair down. Zero is the a = 0 line."},
        "endOffset": {"value": 3.0, "unit": "V", "minimum": -100.0, "maximum": 100.0, "description": "How far above the centre section both end sections sit. This is the axial well: the paper holds the ends 3 V above the centre for ejection and 20 V for its resolution measurement."},
        "lensPotential": {"value": 20.0, "unit": "V", "minimum": -500.0, "maximum": 500.0, "description": "Both end lenses' potential."},
        "driveFrequency": {"value": 1.0, "unit": "MHz", "minimum": 0.1, "maximum": 10.0, "description": "Main RF frequency. Published: 1 MHz."},
        "exciteFrequency": {"value": 0.4213, "unit": "MHz", "minimum": 0.001, "maximum": 5.0, "description": "Dipole excitation across the x rods, all three sections: the secular frequency at q = 0.88."},
        "exciteAmplitude": {"value": 0.0, "unit": "V", "minimum": 0.0, "maximum": 200.0, "description": "Zero to peak, as the difference between the x rods; zero is off."},
        "launchOffset": {"value": 0.3, "unit": "mm", "minimum": 0.0, "maximum": 3.0, "description": "Where the ion starts, off axis, at rest, at the centre of the trap."},
        "holdTime": {"value": 200.0, "unit": "us", "minimum": 1.0, "maximum": 100000.0, "description": "How long the flight runs."},
        "housingClearance": {"value": 1.5, "unit": "mm", "minimum": 0.5, "maximum": 20.0, "description": "From the deepest rod back to the grounded domain edge."},
        "cellSize": {"value": 0.5, "unit": "mm", "minimum": 0.1, "maximum": 2.0, "description": "Grid cell. Half a millimetre is eight cells across the inscribed radius and half a million nodes; the faces are cut cells either way."},

        "rodBackX": {"expression": "xStretch + rodDepth", "unit": "mm"},
        "dynodeDistance": {"value": 34.5, "unit": "mm", "minimum": 28.0, "maximum": 80.0, "provenance": "drawn", "source": "Schwartz 2002, Figure 3, scaled from the 37 mm center section", "description": "From the back face of an x rod to the axis of the conversion dynode behind it. Measured off the paper's Figure 3 at 34.2 and 34.8 mm in its two panels."},
        "dynodeRadius": {"value": 15.8, "unit": "mm", "minimum": 2.0, "maximum": 15.9, "provenance": "drawn", "source": "Schwartz 2002, Figure 3", "description": "Radius of the conversion dynode, which the figure shows face-on from above."},
        "shieldInner": {"value": 22.3, "unit": "mm", "minimum": 16.0, "maximum": 24.0, "provenance": "drawn", "source": "Schwartz 2002, Figure 3", "description": "Inner radius of the ring round the dynode in the figure, taken here to be a grounded shield. The paper does not say what the ring is."},
        "shieldOuter": {"value": 26.9, "unit": "mm", "minimum": 24.5, "maximum": 27.5, "provenance": "drawn", "source": "Schwartz 2002, Figure 3", "description": "Outer radius of the same ring."},
        "dynodeHeight": {"value": 7.0, "unit": "mm", "minimum": 2.0, "maximum": 30.0, "provenance": "fitted", "source": "where the 100 eV and 10 keV ions of Schwartz 2002 Figure 3 land", "description": "Height of the dynode cup's rim above the plane the ions leave in. A top view cannot show it, so it is fitted with shieldRim and cupDepth: 100 eV ions land 30 to 32 mm behind the rod against about 26 in the figure, 10 keV ions 43 to 44 against about 44."},
        "cupDepth": {"value": 3.0, "unit": "mm", "minimum": 0.0, "maximum": 15.0, "provenance": "guess", "description": "How far the middle of the dynode cup is recessed above its rim. The paper calls the dynode a cup and gives no depth; the landing points do not pin it, a deeper cup moving the 100 eV ions further from the figure's."},
        "dynodeThickness": {"value": 4.0, "unit": "mm", "minimum": 1.0, "maximum": 20.0, "provenance": "guess", "description": "Metal behind the cup's deepest point, and the thickness of the shield's cap. Neither faces the ions."},
        "shieldRim": {"value": 13.0, "unit": "mm", "minimum": 2.0, "maximum": 40.0, "provenance": "fitted", "source": "where the 100 eV and 10 keV ions of Schwartz 2002 Figure 3 land", "description": "Height of the shield's lower edge above the plane the ions leave in. Above dynodeHeight, so the dynode stands proud of its shield, which is what brings the 100 eV ions down near the figure's landing point."},
        "shieldGap": {"value": 3.0, "unit": "mm", "minimum": 1.0, "maximum": 20.0, "provenance": "guess", "description": "Clearance between the back of the dynode and the shield's cap."},
        "dynodePotential": {"value": -15000.0, "unit": "V", "minimum": -20000.0, "maximum": 20000.0, "provenance": "published", "source": "Schwartz 2002: a conversion dynode held at 15 kV for positive ions", "description": "Potential of both conversion dynodes: negative for positive ions."},
        "detectorCellSize": {"value": 1.0, "unit": "mm", "minimum": 0.25, "maximum": 4.0, "provenance": "chosen", "description": "Mesh of the two detector solves, coarser than the trap's: nothing behind the rods is finer than a millimeter."},
        "detectorDepthY": {"value": 16.3, "unit": "mm", "minimum": 8.0, "maximum": 60.0, "provenance": "chosen", "description": "How far the detector solves reach on the side away from the dynodes. Not a round number on purpose: at 16.0 the back of each dynode lies exactly on a plane of mesh nodes."},
        # The published distance, unless the housing is so wide that the shield would start before the
        # detector solve does: then the whole assembly moves out with it.
        "dynodeCentreX": {"expression": "domainHalfWidth + max(dynodeDistance - housingClearance, shieldOuter + detectorCellSize)", "unit": "mm"},
        "detectorFarX": {"expression": "dynodeCentreX + shieldOuter + 9 * detectorCellSize", "unit": "mm"},
        "domainHalfWidth": {"expression": "rodBackX + housingClearance", "unit": "mm"},
        "rodHalfLength": {"expression": "centreHalfLength + sectionGap + endLength", "unit": "mm"},
        "domainHalfLength": {"expression": "rodHalfLength + lensGap + lensThickness + housingClearance", "unit": "mm"},
        # Past both dynodes: an ion that reaches this plane missed the +x dynode and its shield.
        "detectorX": {"expression": "detectorFarX + housingClearance", "unit": "mm"},
    },
    "ion": {"massToCharge": {"value": 524.3, "unit": "Da"}, "chargeNumber": 1},
    "source": {
        "position": {"expression": ["launchOffset", "launchOffset", "0"], "unit": "mm"},
        "direction": {"value": [1, 0, 0]},
        "accelerationPotential": {"value": 0, "unit": "V"},
        "cloud": {"ions": 1, "temperature": {"value": 300, "unit": "K"}, "seed": 20260906},
    },
    "fields": [
        {
            "type": "solved3d",
            "solve3d": {
                "drives": [
                    {"name": "rf", "frequency": q("driveFrequency", "MHz"), "waveform": "sinusoid"},
                    {"name": "excite", "frequency": q("exciteFrequency", "MHz"), "waveform": "sinusoid"},
                ],
                "minX": q("-domainHalfWidth", "mm"), "maxX": q("domainHalfWidth", "mm"),
                "minY": q("-domainHalfWidth", "mm"), "maxY": q("domainHalfWidth", "mm"),
                "minZ": q("-domainHalfLength", "mm"), "maxZ": q("domainHalfLength", "mm"),
                "cellSize": q("cellSize", "mm"),
                "electrodes": electrodes,
            },
        },
        detector_solve("Right", ""),
        detector_solve("Left", "-"),
    ],
    "detector": {
        "planePoint": {"expression": ["detectorX", "0", "0"], "unit": "mm"},
        "normal": {"value": [-1, 0, 0]},
        "collectors": ["dynodeRight", "dynodeLeft"],
    },
    "transport": {
        "mode": "trajectory",
        "relativeTolerance": 1e-9,
        "maximumFlightTime": q("holdTime", "us"),
        "gas": {
            "model": "hardSphere",
            "pressure": {"value": 4.0e-3, "unit": "mbar"},
            "temperature": {"value": 300, "unit": "K"},
            "mass": {"value": 4.002602, "unit": "Da"},
            "crossSection": {"value": 150.0, "unit": "angstrom^2"},
            "seed": 20260906,
        },
    },
}

with open(OUT, "w", encoding="utf-8", newline="\n") as f:
    json.dump(doc, f, indent=2)
    f.write("\n")
print(f"wrote {OUT}: {len(electrodes)} electrodes")
