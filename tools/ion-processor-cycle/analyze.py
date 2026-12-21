"""Summarizes an Ion Processor cycle run from its result file.

Usage, from the folder the model was run in:

    python analyze.py <model.json>

Reads results/<name>.result.json beside the model's project and prints where the ions ended,
the axial width of the packet that went out through the slot (6 sigma, the paper's measure),
and when it crossed the plane in the slot, counted from the extraction pulse.
"""

import collections
import json
import pathlib
import statistics
import sys

model_path = pathlib.Path(sys.argv[1]).resolve()
model = json.loads(model_path.read_text(encoding="utf-8"))
name = model["name"]

# The pulse is the start of the last phase.
units = {"us": 1.0, "ms": 1000.0, "ns": 0.001}
pulse = sum(ph["duration"]["value"] * units[ph["duration"]["unit"]] for ph in model["sequence"][:-1])

result = model_path.parent.parent / "results" / f"{name}.result.json"
if not result.exists():
    result = model_path.parent / "results" / f"{name}.result.json"
events = json.loads(result.read_text(encoding="utf-8"))["ensemble"]["events"]

print(f"{name}: {len(events)} ions, pulse at {pulse:.3f} us")
for (outcome, surface), count in collections.Counter((e["outcome"], e.get("surface")) for e in events).most_common():
    print(f"  {count:4d}  {outcome} {surface or ''}")

out = [e for e in events if e["outcome"] == "StopConditionMet" and e.get("surface") is None]
if len(out) > 1:
    zs = [e["zMm"] for e in out]
    ts = [(e["timeUs"] - pulse) * 1000.0 for e in out]
    sd = statistics.stdev(zs)
    print(f"out through the slot: {len(out)}; axial mean {statistics.mean(zs):.3f} mm, sigma {sd:.3f} mm, "
          f"6 sigma {6 * sd:.2f} mm (+/- {6 * sd / (2 * (len(zs) - 1)) ** 0.5:.2f} from the count)")
    print(f"  at the slot plane {statistics.mean(ts):.2f} ns after the pulse, {statistics.stdev(ts):.3f} ns rms, "
          f"range {min(ts):.2f} to {max(ts):.2f} ns")

struck = sorted(round(e["zMm"], 1) for e in events if e.get("surface") == "lpPull")
if struck:
    print(f"struck the Pull at z (mm): {struck}")
