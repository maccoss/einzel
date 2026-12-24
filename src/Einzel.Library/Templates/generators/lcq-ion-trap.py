"""Generate the lcq-ion-trap template: the stretched three-dimensional trap of the Finnigan LCQ.

    python src/Einzel.Library/Templates/generators/lcq-ion-trap.py src/Einzel.Library/Templates/lcq-ion-trap.json

Edit this file and regenerate rather than hand-editing the template: the two endcaps are one
function applied twice. Every vertex is an expression over the parameter surface, so a radius or
the endcap spacing changes and each face moves with it. A face is one run of FACE_SEGMENTS + 1
points on its hyperbola.
"""
import json
import sys

FACE_SEGMENTS = 48
COOL_US = 1000
SCAN_US = 4320  # 24 daltons at 0.18 ms each
OUT = sys.argv[1] if len(sys.argv) > 1 else "lcq-ion-trap.json"

QUARMBY = "S. T. Quarmby, PhD thesis, University of Florida, 1997, Table 1-1"
FITTED = "tools/lcq-peak-widths: where m/z 134 to 1522 leave this trap at the normal scan"
MCCLELLAN = "J. E. McClellan, PhD thesis, University of Florida, 2000, ch. 1"


def q(expression, unit):
    return {"expression": expression, "unit": unit}


def value(number, unit, low, high, description, provenance=None, source=None):
    entry = {"value": number, "unit": unit, "minimum": low, "maximum": high}
    if provenance:
        entry["provenance"] = provenance
    if source:
        entry["source"] = source
    entry["description"] = description
    return entry


def derived(expression, unit, description):
    return {"expression": expression, "unit": unit, "description": description}


PARAMETERS = {
    "ringRadius": value(7.07, "mm", 2, 9.5, "r0, the ring's inner radius.", "published", QUARMBY),
    "endcapHalfSpacing": value(
        7.85, "mm", 5, 15,
        "z0, from the center to an endcap's face on the axis, the hole aside. Wong and Cooks (1997) print 7.83. Set it "
        "to endcapShapeRadius for the unstretched trap, whose peaks are more than twice as wide.", "published", QUARMBY),
    "endcapShapeRadius": value(
        7.07, "mm", 5, 14,
        "The z0 the endcaps' hyperbolas are cut for: they keep this shape and are moved outward to endcapHalfSpacing. "
        "J. P. Murphy's thesis (Florida, 2002) says so of the GCQ, a trap of the same r0: moved out 0.76 mm from 7.07 "
        "with no change of shape. For the LCQ itself no source gives the shape.", "guess"),
    "holeRadius": value(
        0.762, "mm", 0.05, 2, "Radius of the one hole in each endcap: 0.060 inch across.", "published",
        "S. T. Quarmby, PhD thesis, University of Florida, 1997, ch. 2 and 3"),
    "faceOuterRadius": value(
        19.18, "mm", 10, 22,
        "Where the hyperbolic faces stop, 0.755 inch. An exemplary endcap of US 6,911,651 (Schwartz and Senko, Thermo "
        "Finnigan), with the same hole; the patent does not name the LCQ.", "guess"),
    "insulatorRadius": value(
        22.1, "mm", 22.05, 45, "Inner radius of the quartz spacers, 0.870 inch, from the same patent. The solve ends here.", "guess"),
    "endcapThickness": value(3, "mm", 0.5, 10, "Metal behind the endcap's face at the hole, which is how long the hole is.", "guess"),
    "endcapBackRadius": value(
        8, "mm", 2.5, 18,
        "Radius of the recess behind each endcap that leaves it endcapThickness thick at the hole. It stops where it would "
        "come out through the face.", "guess"),
    "driveFrequency": value(760, "kHz", 100, 5000, "The main RF, on the ring.", "published", QUARMBY),
    "exciteFrequency": value(
        348, "kHz", 1, 2000,
        "Resonance ejection, on the endcaps in opposite phase. 279.8 kHz with ejectionQ at 0.83 is ZoomScan.", "published", MCCLELLAN),
    "ejectionQ": value(
        0.9, "1", 0.1, 0.92, "The Mathieu q at which an ion is meant to leave, by the published formula.", "published", QUARMBY),
    "exciteAt524": value(
        6, "V", 0, 100,
        "Resonance ejection at m/z 524.3, zero to peak, from one endcap to the other; exciteAmplitude is this times the mass over 524.3. "
        "It sets the peak's width more than anything else here. The LCQ's is calibrated to rise with mass and its values are not "
        "published; 6 V is what Quarmby's thesis gives, peak to peak, for earlier Finnigan traps. ZoomScan wants less, 2 to 3 V at m/z 215.", "guess"),
    "ionMass": value(
        524.3, "Da", 50, 2000, "The ion's mass-to-charge ratio, which also sets where the scan starts and ends and the resonance voltage."),
    "scanHalfWidth": value(
        12, "1", 1, 500,
        "How many daltons the scan starts below where the ion is meant to leave and ends above it. With the scan phase's 4.32 ms this is 0.18 ms a "
        "dalton, the published normal scan; ZoomScan takes 3.6 ms a dalton, 21.6 ms for 3 either side. A phase's length is a "
        "number and not an expression, so change the two together, and maximumFlightTime with them.", "published", MCCLELLAN),
    "massCalibration": value(
        1.0066, "1", 0.95, 1.05,
        "How much more RF than the formula gives the ions leave at, and so the middle of the scan. An instrument's mass calibration does the "
        "same. ZoomScan's is 1.002 to 1.007 by the resonance voltage. 1 centers the scan on the formula.", "fitted", FITTED),
    "scanPosition": value(
        -1, "1", -1, 1, "Where the scan has got to, from -1 at its start to 1 at its end. The sequence walks it."),
    "heliumPressure": value(
        2.0e-3, "mbar", 1e-6, 0.02,
        "1.5 mTorr. Two other theses from the same laboratory say about 3 mTorr, of the LCQ and of the GCQ.", "published", QUARMBY),
    "collisionCrossSection": value(
        150, "angstrom^2", 10, 2000, "Hard-sphere ion-helium cross-section, about a tetrapeptide's. It sets how fast the ions cool."),
    "launchSpread": value(0.08, "mm", 0.001, 3, "RMS size of the cloud the ions start as, about what helium cools it to."),
    "cellSize": value(
        0.05, "mm", 0.02, 1,
        "Mesh cell asked for: thirty across the hole. At 0.1 the m/z 524 peak comes out a quarter to two fifths too narrow at 6 and 7 V; "
        "0.025 agrees with 0.05."),
    "referenceMass": value(524.3, "Da", 524.3, 524.3, "The mass exciteAt524 is for."),
    "dalton": value(1, "Da", 1, 1, "One dalton, so a count of them can be a mass."),
    "elementaryCharge": value(1, "e", 1, 1, "The charge of a proton."),
    "stretch": derived("endcapHalfSpacing - endcapShapeRadius", "mm", "How far out each endcap has been moved."),
    "ringEnd": derived(
        "ringRadius * sqrt((faceOuterRadius * faceOuterRadius / (ringRadius * ringRadius) - 1) / 2)", "mm",
        "Half the ring's length, where its face r^2 - 2 x^2 = r0^2 reaches faceOuterRadius."),
    "faceReach": derived(
        "endcapShapeRadius * sqrt(1 + faceOuterRadius * faceOuterRadius / (2 * endcapShapeRadius * endcapShapeRadius)) + stretch",
        "mm", "How far along the axis an endcap's face has got at its outer edge."),
    "backX": derived("faceReach + endcapThickness", "mm", "The back of an endcap."),
    "recessX": derived("endcapHalfSpacing + endcapThickness", "mm", "The floor of the recess behind it, where the hole ends."),
    "recessRadius": derived(
        "min(endcapBackRadius, endcapShapeRadius * sqrt(2 * ((1 + 0.8 * endcapThickness / endcapShapeRadius) * "
        "(1 + 0.8 * endcapThickness / endcapShapeRadius) - 1)))", "mm", "The recess's radius, held behind the face."),
    "endX": derived("backX + ringRadius / 2", "mm", "Where the solve ends, each way."),
    "wall": derived("insulatorRadius + cellSize", "mm", "The electrodes run a cell past the edge of the solve."),
    "voltsAtQ": derived(
        "ejectionQ * ionMass * 39.4784176043574 * driveFrequency * driveFrequency * "
        "(ringRadius * ringRadius + 2 * endcapHalfSpacing * endcapHalfSpacing) / (8 * elementaryCharge)", "V",
        "The ring's RF, zero to peak, that puts the ion at ejectionQ: q = 8 e V / (m W^2 (r0^2 + 2 z0^2)), the formula the "
        "LCQ's published q values and its 8500 V at m/z 1850 follow. The field inside is about 1 percent weaker than it says."),
    "exciteAmplitude": derived(
        "exciteAt524 * ionMass / referenceMass", "V", "Resonance ejection at this mass, zero to peak, from one endcap to the other."),
    "rfAmplitude": derived(
        "voltsAtQ * (massCalibration + scanPosition * scanHalfWidth * dalton / ionMass)", "V", "The ring's RF now, zero to peak."),
}

FACTOR = f"(2 * k / {FACE_SEGMENTS} - 1)"
RADIUS = f"(holeRadius + (faceOuterRadius - holeRadius) * k / {FACE_SEGMENTS})"
RUN = {"count": {"value": FACE_SEGMENTS + 1, "unit": "1"}, "index": "k"}


def point(x, y):
    return {"x": q(x, "mm"), "y": q(y, "mm")}


def endcap(name, side):
    sign = "" if side > 0 else "-"
    face = f"{sign}(endcapShapeRadius * sqrt(1 + ({RADIUS} / endcapShapeRadius) * ({RADIUS} / endcapShapeRadius) / 2) + stretch)"

    return {
        "name": name,
        "shape": "polygon",
        "potential": {"value": 0, "unit": "V"},
        "taps": [{"drive": "excite", "amplitude": q(f"{sign}0.5 * exciteAmplitude", "V")}],
        "vertices": [
            {**RUN, **point(face, RADIUS)},
            point(f"{sign}faceReach", "wall"),
            point(f"{sign}backX", "wall"),
            point(f"{sign}backX", "recessRadius"),
            point(f"{sign}recessX", "recessRadius"),
            point(f"{sign}recessX", "holeRadius"),
        ],
    }


RING = {
    "name": "ring",
    "shape": "polygon",
    "potential": {"value": 0, "unit": "V"},
    "taps": [{"drive": "rf", "amplitude": q("rfAmplitude", "V")}],
    "vertices": [
        {**RUN, **point(f"ringEnd * {FACTOR}", f"ringRadius * sqrt(1 + 2 * (ringEnd / ringRadius) * (ringEnd / ringRadius) * {FACTOR} * {FACTOR})")},
        point("ringEnd", "wall"),
        point("-ringEnd", "wall"),
    ],
}

# What leaves through the entrance hole ends here, and is not left to fly for the rest of the run.
# Thick, because a fast ion's step can be longer than a plate a cell thick.
ENTRANCE_STOP = {
    "name": "entranceStop",
    "shape": "rectangle",
    "potential": {"value": 0, "unit": "V"},
    "minX": q("-(endX + ringRadius)", "mm"),
    "maxX": q("-endX", "mm"),
    "minY": {"value": 0, "unit": "mm"},
    "maxY": q("insulatorRadius + 2 * cellSize", "mm"),
}

DESCRIPTION = (
    "The three-dimensional ion trap of the Finnigan LCQ, taking a mass spectrum: a ring and two endcaps with one hole in each, "
    "the endcaps moved outward from where the ideal field would have them, helium at 1.5 mTorr, and ions thrown out along the "
    "axis by a resonance on the endcaps while the ring's 760 kHz voltage is raised at 0.18 ms a dalton. Give ionMass and the "
    "voltages follow. THE SIZES ARE PUBLISHED, in theses done on LCQs: r0 7.07 mm, z0 7.85 mm, holes 1.52 mm across, 760 kHz, "
    "8500 V at most, ejection at q 0.9 with 348 kHz, or at 0.83 with 279.8 kHz in ZoomScan. THE SHAPE BEHIND THE SIZES IS NOT: "
    "that the endcaps are those of a 7.07 mm trap moved out unchanged is what is published of the GCQ, its sibling, and where "
    "the faces end is from a patent that does not name the instrument. The resonance voltage is not published for the LCQ. An "
    "ion counted at the detector left through the exit hole; as many leave the other way, and more strike an endcap beside its "
    "hole. Axisymmetric, so a half-plane solve, with x along the axis. For the ideal trap see paul-trap."
)

doc = {
    "schemaVersion": "0.35",
    "name": "lcq-ion-trap",
    "description": DESCRIPTION,
    "ion": {"massToCharge": q("ionMass", "Da"), "chargeNumber": 1},
    "parameters": PARAMETERS,
    "source": {
        "position": {"value": [0, 0, 0], "unit": "mm"},
        "direction": {"value": [1, 0, 0]},
        "accelerationPotential": {"value": 0, "unit": "V"},
        "cloud": {
            "ions": 24,
            "temperature": {"value": 300, "unit": "K"},
            "transverseSpread": q("launchSpread", "mm"),
            "longitudinalSpread": q("launchSpread", "mm"),
            "seed": 20261223,
        },
    },
    "fields": [
        {
            "type": "solved2d",
            "solve": {
                "symmetry": "cylindrical",
                "drives": [
                    {"name": "rf", "frequency": q("driveFrequency", "kHz"), "waveform": "sinusoid"},
                    {"name": "excite", "frequency": q("exciteFrequency", "kHz"), "waveform": "sinusoid"},
                ],
                "minX": q("-endX", "mm"),
                "maxX": q("endX", "mm"),
                "minY": {"value": 0, "unit": "mm"},
                "maxY": q("insulatorRadius", "mm"),
                "cellSize": q("cellSize", "mm"),
                "boundaryIsDiscontinuous": False,
                "electrodes": [RING, endcap("entranceEndcap", -1), endcap("exitEndcap", 1), ENTRANCE_STOP],
            },
        }
    ],
    "sequence": [
        {"name": "cool", "duration": {"value": COOL_US, "unit": "us"}},
        {"name": "scan", "duration": {"value": SCAN_US, "unit": "us"}, "ramp": {"scanPosition": {"value": 1, "unit": "1"}}},
    ],
    "detector": {
        "planePoint": {"expression": ["backX + ringRadius / 4", "0", "0"], "unit": "mm"},
        "normal": {"value": [-1, 0, 0]},
    },
    "transport": {
        "mode": "trajectory",
        "relativeTolerance": 1e-8,
        "maximumFlightTime": {"value": COOL_US + SCAN_US, "unit": "us"},
        "gas": {
            "model": "hardSphere",
            "pressure": q("heliumPressure", "mbar"),
            "temperature": {"value": 300, "unit": "K"},
            "mass": {"value": 4.002602, "unit": "Da"},
            "crossSection": q("collisionCrossSection", "angstrom^2"),
            "seed": 20261223,
        },
    },
}

with open(OUT, "w", encoding="utf-8", newline="\n") as f:
    json.dump(doc, f, indent=2)
    f.write("\n")
print(f"wrote {OUT}")
