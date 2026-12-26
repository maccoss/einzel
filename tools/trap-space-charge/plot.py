"""Draws docs/figures/trap-space-charge.svg from the table pool.py writes with csv=.

    python plot.py <table.csv> <figure.svg>

Draws the runs of the LCQ and the linear trap made as usual.py has them, with a start for each seed, and leaves out every other, and loads past
100,000, which neither instrument is run at. Takes the row with the most trajectories where a trap was run twice at one load.
"""
import csv
import math
import sys

from usual import USUAL

if len(sys.argv) != 3:
    sys.exit(__doc__)
INK, SOFT, GRID = "#191919", "#666666", "#e4e4e4"
COLOR = {"lcq": "#257de0", "linear": "#f47230"}
NAME = {"lcq": "LCQ (3-D trap)", "linear": "Linear trap"}
COLUMN = {"heavy": "heavy", "launch": "launch_mm", "cool": "cool_us", "rate": "us_per_da", "cells": "cells", "helium": "helium", "sigma": "sigma",
          "falloff": "falloff", "excite": "excite", "endcap": "endcap_mm", "axial": "length_mm", "half": "half_da"}
best = {}
for r in csv.DictReader(open(sys.argv[1], encoding="utf-8")):
    trap, ions, mass = r["trap"], int(r["ions"]), float(r["mass"])
    if (trap not in COLOR or ions > 100000 or r["natural"] != "False" or r["start"] != "seed"
            or any(float(r[column]) != USUAL[trap][k] for k, column in COLUMN.items())):
        continue
    key = trap, mass, ions
    if key not in best or int(r["trajectories"]) > int(best[key]["trajectories"]):
        best[key] = r
if not best:
    sys.exit("no rows to draw")

W, H, TOP, BOTTOM = 960, 400, 92, 330
PANELS = [(70, 300), (375, 605), (700, 890)]
out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}" font-family="Helvetica, Arial, sans-serif" font-size="12" fill="{INK}">',
       "<title>Peak position and detected ions against the number of ions in an LCQ's trap and in a linear trap</title>",
       f'<rect width="{W}" height="{H}" fill="#ffffff"/>']


def text(x, y, s, anchor="start", fill=INK, size=12, weight="normal", extra=""):
    out.append(f'<text x="{x:.1f}" y="{y:.1f}" text-anchor="{anchor}" fill="{fill}" font-size="{size}" font-weight="{weight}"{extra}>{s}</text>')


def panel(k, title, low, high, ticks, label, unit):
    left, right = PANELS[k]
    x = lambda n: left + 12 + (right - left - 24) * math.log10(n / 300) / math.log10(100000 / 300)
    y = lambda v: BOTTOM - (BOTTOM - TOP) * (v - low) / (high - low)
    text(left, 70, title, weight="bold", size=13)
    for t in ticks:
        out.append(f'<line x1="{left}" x2="{right}" y1="{y(t):.1f}" y2="{y(t):.1f}" stroke="{SOFT if t == 0 else GRID}" stroke-width="1"/>')
        text(left - 7, y(t) + 4, label(t), "end", SOFT)
    for n, name in ((300, "300"), (1000, "1,000"), (3000, "3,000"), (10000, "10k"), (30000, "30k"), (100000, "100k")):
        text(x(n), BOTTOM + 18, name, "middle", SOFT, 11)
    text((left + right) / 2, BOTTOM + 38, "ions in the trap", "middle", SOFT)
    text(left - 50, (TOP + BOTTOM) / 2, unit, "middle", SOFT, extra=f' transform="rotate(-90 {left - 50} {(TOP + BOTTOM) / 2})"')
    return x, y


def series(x, y, points, color, hollow=False):
    out.append(f'<polyline fill="none" stroke="{color}" stroke-width="2"{" stroke-dasharray=\'5 4\'" if hollow else ""} points="'
               + " ".join(f"{x(n):.1f},{y(v):.1f}" for n, v, _ in points) + '"/>')
    for n, v, e in points:
        out.append(f'<line x1="{x(n):.1f}" x2="{x(n):.1f}" y1="{y(v - e):.1f}" y2="{y(v + e):.1f}" stroke="{color}" stroke-width="1.5"/>')
        out.append(f'<circle cx="{x(n):.1f}" cy="{y(v):.1f}" r="4.5" fill="{"#ffffff" if hollow else color}" stroke="{color if hollow else "#ffffff"}" stroke-width="2"/>')


text(20, 26, "m/z 524.3 shifts by 10,000 ions in the LCQ, and is not seen to by 100,000 in the linear trap", weight="bold", size=16)
text(20, 45, "Half the ions m/z 524.3 and half 525.3, each trap at its own normal scan, in helium. Bars are one standard error over 8 runs.", fill=SOFT)
for k, trap in enumerate(("lcq", "linear")):
    x, y = panel(k, NAME[trap], -0.3, 0.3, (-0.2, -0.1, 0, 0.1, 0.2), lambda t: f"{t:+.1f}" if t else "0", "peak moves, Da")
    for mass, hollow in ((524.3, False), (525.3, True)):
        points = sorted((n, float(r["shift_da"]), float(r["shift_se"])) for (a, m, n), r in best.items() if a == trap and m == mass and n)
        series(x, y, points, COLOR[trap], hollow)
    left = PANELS[k][0]
    for i, (name, hollow) in enumerate((("m/z 524.3", False), ("m/z 525.3", True))):
        cx = left + 14 + 100 * i
        out.append(f'<circle cx="{cx}" cy="{BOTTOM - 10}" r="4.5" fill="{"#ffffff" if hollow else COLOR[trap]}" stroke="{COLOR[trap]}" stroke-width="2"/>')
        text(cx + 10, BOTTOM - 6, name, fill=SOFT)
x, y = panel(2, "Ions detected", 0, 0.7, (0, 0.2, 0.4, 0.6), lambda t: f"{100 * t:.0f} %", "share of all ions, both masses")
for trap in ("lcq", "linear"):
    zero = [best[trap, m, 0] for m in (524.3, 525.3)]
    points = []
    for n in sorted({n for (a, _, n) in best if a == trap and n}):
        pair = [best[trap, m, n] for m in (524.3, 525.3)]
        points.append((n, sum(float(r["detected"]) for r in pair) / 2, math.hypot(*(float(r["detected_se"]) for r in pair)) / 2))
    base = sum(float(r["detected"]) for r in zero) / 2
    out.append(f'<line x1="{PANELS[2][0] - 0}" x2="{PANELS[2][0] + 9}" y1="{y(base):.1f}" y2="{y(base):.1f}" stroke="{COLOR[trap]}" stroke-width="3"/>')
    series(x, y, points, COLOR[trap])
    text(x(points[0][0]) - (0 if trap == "lcq" else 40), y(min(v for _, v, _ in points)) + 22, "LCQ, one detector" if trap == "lcq" else "Linear, two")
text(PANELS[2][0], BOTTOM + 56, "marks at the left edge: no push", fill=SOFT, size=11)
out.append("</svg>")
open(sys.argv[2], "w", encoding="utf-8", newline="\n").write("\n".join(out) + "\n")
