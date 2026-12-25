"""What the runs scan.py wrote say together: peak shift, width and recovery against the number of ions.

    python pool.py <project folder>/out [detected] [csv=<file>]

One row per trap, launch and number of ions, over every seed there. Shifts are from the same trap with no push. An
error is the standard error over seeds, a run being one sample: the ions of one run share a packet and a scan, and a
bootstrap over them is several times too sure. detected takes the peak from the ions that reach a detector alone,
in place of all that leave the trap; it has a third of the ions and the errors to go with that.

Runs are pooled only where every setting is the same, and start says where the scans began: each seed at a place of its own (seed), or all at the
one given, in Da further down. A run the integrator gave up on is left out, and said.

CLUMPS marks trajectories that stand for too many ions each (spacecharge.clumps), whose shift is not the ions'. The
softening is to be compared with the cooled cloud (0.03 mm across in the linear trap; 0.04 along the LCQ's axis and 0.09
across it, from kT and the secular frequencies), and not with the launch, which is what the run's own spacecharge.softening compares it with.
"""
import collections
import json
import pathlib
import re
import statistics
import sys

from usual import EVERY, FOLLOWED

COLUMNS = ("trap", "heavy", "launch_mm", "cool_us", "us_per_da", "cells", "helium", "sigma", "falloff", "excite", "natural", "endcap_mm", "length_mm", "half_da", "start", "ions", "trajectories", "runs", "mass", "shift_da", "shift_se",
           "iqr_da", "iqr_se", "detected", "detected_se", "metal", "before_scan", "held", "clumps", "softening_mm")


def detected(event):
    return event["outcome"] == "StopConditionMet" or event.get("surface") == "detectorLeft"


def mean_se(values):
    return statistics.mean(values), (statistics.stdev(values) / len(values) ** 0.5 if len(values) > 1 else float("nan"))


def quartiles(values):
    a = sorted(values)
    at = lambda f: a[int(f * (len(a) - 1))]
    return at(0.25), at(0.5), at(0.75)


def rows(folder, only_detected=False):
    groups = collections.defaultdict(list)
    for path in sorted(pathlib.Path(folder).glob("*.json")):
        result = json.loads(path.read_text(encoding="utf-8"))
        study = result.get("study")
        if study:
            lost = sum(e["outcome"] not in FOLLOWED for f in result["flown"] for e in f["ensemble"]["events"])
            if lost:
                print(f"left out {path.name}: {lost} ions were not followed to the end", file=sys.stderr)
                continue
            key = (study["trap"], study["heavy"], study["launch"], study["cool"], study["rate"],
                   study.get("cells", 128), study.get("helium", 1), study.get("sigma", 0), study.get("falloff", 0), study.get("excite", 13.5), study.get("natural", False), study.get("endcap", 7.07), study.get("axial", 6),
                   study["half"], study.get("start", "seed" if "begin" in study else "0"))
            groups[key, study["ions"], study["each"]].append((study, result["flown"]))

    table = []
    for ((key, ions, each), runs) in sorted(groups.items(), key=lambda g: (g[0][0], g[0][1], g[0][2])):
        for k, mass in enumerate(runs[0][0]["masses"]):
            middles, widths, seeds, shares = [], [], [], collections.defaultdict(list)
            for study, flown in runs:
                events, cool = flown[k]["ensemble"]["events"], study["cool"]
                held = [e for e in events if e["outcome"] == "MaximumFlightTimeReached"]
                out = [e for e in events if e["outcome"] != "MaximumFlightTimeReached" and e["timeUs"] > cool]
                hit = [e for e in out if detected(e)]
                for what, count in (("detected", len(hit)), ("metal", len(out) - len(hit)), ("held", len(held)),
                                    ("before", len(events) - len(out) - len(held))):
                    shares[what].append(count / len(events))
                peak = hit if only_detected else out
                if len(peak) >= 4:
                    low, middle, high = quartiles([(e["timeUs"] - cool) / study["rate"] - study.get("below", study["half"]) + study.get("middle", 524.8) - mass for e in peak])
                    middles.append(middle)
                    seeds.append((study["seed"], study.get("begin", 0)))
                    widths.append(high - low)
            said = {w["code"]: w["message"] for w in runs[0][1][0]["flightTime"]["warnings"]}
            softening = re.search(r"below ([0-9.]+) mm", said.get("spacecharge.softening", ""))
            table.append({"key": key, "ions": ions, "each": each, "mass": mass, "runs": len(runs), "middles": middles, "widths": widths, "seeds": seeds,
                          "shares": shares, "clumps": "spacecharge.clumps" in said,
                          "softening": float(softening[1]) if softening else float("nan")})

    for row in table:
        # Against the control that began its scan at the same place: in the linear traps where a scan begins moves a peak further than the push does.
        control = {s: m for other in table if other["key"] == row["key"] and other["mass"] == row["mass"] and other["ions"] == 0
                   for s, m in zip(other["seeds"], other["middles"])}
        moved = [m - control[s] for s, m in zip(row["seeds"], row["middles"]) if s in control]
        shift = (float("nan"),) * 2
        if row["ions"] and len(moved) > 1:
            shift = mean_se(moved)
        width = mean_se(row["widths"]) if row["widths"] else (float("nan"),) * 2
        found = mean_se(row["shares"]["detected"])
        yield dict(zip(COLUMNS, (
            *row["key"], row["ions"], row["each"], row["runs"], row["mass"],
            *shift, *width, *found, *(statistics.mean(row["shares"][w]) for w in ("metal", "before", "held")), row["clumps"], row["softening"])))


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    table = list(rows(sys.argv[1], "detected" in sys.argv[2:]))
    for r in table:
        more = "".join(f" {what} {r[c]:g}" for what, c, k in (("cool", "cool_us", "cool"), ("endcap", "endcap_mm", "endcap"), ("length", "length_mm", "axial")) if r[c] != EVERY[k])
        more += " natural" if r["natural"] else ""
        print(f"{r['trap']:>6} {('heavy ' + format(r['heavy'], 'g')) if r['heavy'] else '':9} launch {r['launch_mm']:g} cells {r['cells']} helium {r['helium']:g}{f" sigma {r['sigma']:g} falloff {r['falloff']:g}" if r['sigma'] or r['falloff'] else ''} excite {r['excite']:g} rate {r['us_per_da']:g} half {r['half_da']:g} from {r['start']}{more} {r['ions']:>8} ions "
              f"{r['trajectories']:>4} x {r['runs']} m/z {r['mass']:g}: shift {r['shift_da']:+.3f} +/- {r['shift_se']:.3f}  "
              f"width {r['iqr_da']:.2f} +/- {r['iqr_se']:.2f}  detected {100 * r['detected']:.0f} +/- {100 * r['detected_se']:.0f} %  "
              f"metal {100 * r['metal']:.0f}  before {100 * r['before_scan']:.1f}  held {100 * r['held']:.1f}  softened below {r['softening_mm']:.3f} mm{'  CLUMPS' if r['clumps'] else ''}")
    name = next((a[4:] for a in sys.argv[2:] if a.startswith("csv=")), None)
    if name:
        lines = [",".join(COLUMNS)] + [",".join(f"{r[c]:.6g}" if isinstance(r[c], float) else str(r[c]) for c in COLUMNS) for r in table]
        pathlib.Path(name).write_text("\n".join(lines) + "\n", encoding="utf-8")
