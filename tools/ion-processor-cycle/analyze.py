"""Summarizes an Ion Processor cycle run from its result file.

Usage, from the folder the model was run in:

    python analyze.py <model.json>

Reads results/<name>.result.json beside the model's project and prints where the ions ended,
the axial width of the packet that reached the detector (6 sigma, the paper's measure), and when
it arrived, counted from the extraction pulse, with the full width at half maximum both from
the rms and from the middle half of the arrivals.
"""

import collections
import json
import math
import pathlib
import statistics
import sys



def kernel_fwhm(values):
    """The full width at half maximum of a Gaussian kernel density estimate, as a peak is read off a
    detector trace: a few late ions do not widen it, where they inflate a standard deviation."""
    ordered = sorted(values)
    n = len(ordered)
    sd, middle = statistics.stdev(ordered), (ordered[(3 * n) // 4] - ordered[n // 4]) / 1.349
    if sd == 0:
        return 0.0  # Every ion arrived at one instant: a packet of no size at rest.
    spread = min(sd, middle) if middle > 0 else sd
    h = 0.9 * spread * n ** -0.2
    lo, hi = ordered[0] - 3 * h, ordered[-1] + 3 * h
    grid = [lo + (hi - lo) * k / 4000 for k in range(4001)]
    density = [sum(math.exp(-0.5 * ((g - v) / h) ** 2) for v in ordered) for g in grid]
    top = max(range(len(grid)), key=lambda k: density[k])
    half = density[top] / 2
    left = top
    while left > 0 and density[left] > half:
        left -= 1
    right = top
    while right < len(grid) - 1 and density[right] > half:
        right += 1
    return grid[right] - grid[left]


model_path = pathlib.Path(sys.argv[1]).resolve()
model = json.loads(model_path.read_text(encoding="utf-8"))
name = model["name"]

# The pulse is the start of the last phase.
units = {"us": 1.0, "ms": 1000.0, "ns": 0.001}
# An extraction alone (extractOnly=1) has no sequence: the pulse is on from the start.
pulse = sum(ph["duration"]["value"] * units[ph["duration"]["unit"]] for ph in model.get("sequence", [])[:-1])

result = model_path.parent.parent / "results" / f"{name}.result.json"
if not result.exists():
    result = model_path.parent / "results" / f"{name}.result.json"
events = json.loads(result.read_text(encoding="utf-8"))["ensemble"]["events"]

print(f"{name}: {len(events)} ions, pulse at {pulse:.3f} us")
for (outcome, surface), count in collections.Counter((e["outcome"], e.get("surface")) for e in events).most_common():
    print(f"  {count:4d}  {outcome} {surface or ''}")

out = [e for e in events if e["outcome"] == "StopConditionMet" and e.get("surface") is None]
# An ion that found its way out through the slot before the pulse is a loss and no part of the peak.
early = [e for e in out if e["timeUs"] < pulse]
out = [e for e in out if e["timeUs"] >= pulse]
if early:
    print(f"  left through the slot before the pulse, and not counted below: {len(early)}")
where = "the detector" if model.get("fields", [{}])[-1].get("type") == "uniform" else "the slot plane"
if len(out) > 1:
    zs = [e["zMm"] for e in out]
    ts = [(e["timeUs"] - pulse) * 1000.0 for e in out]
    sd = statistics.stdev(zs)
    print(f"at {where}: {len(out)}; axial mean {statistics.mean(zs):.3f} mm, sigma {sd:.3f} mm, "
          f"6 sigma {6 * sd:.2f} mm (+/- {6 * sd / (2 * (len(zs) - 1)) ** 0.5:.2f} from the count)")
    ordered = sorted(ts)
    q1, q3 = ordered[len(ordered) // 4], ordered[(3 * len(ordered)) // 4]
    print(f"  {statistics.mean(ts):.2f} ns after the pulse, {statistics.stdev(ts):.3f} ns rms "
          f"(FWHM {2.3548 * statistics.stdev(ts):.2f} ns if Gaussian; from the middle half {2.3548 * (q3 - q1) / 1.349:.2f} ns), "
          f"range {min(ts):.2f} to {max(ts):.2f} ns")
    print(f"  peak FWHM from a smoothed histogram: {kernel_fwhm(ts):.2f} ns")

struck = sorted(round(e["zMm"], 1) for e in events if (e.get("surface") or "").startswith("lpPull"))
if struck:
    print(f"struck the Pull at z (mm): {struck}")
