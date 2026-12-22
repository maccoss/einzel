"""Runs a list of Ion Processor cycle models one after another and logs what each gave.

Usage, from the repository root:

    python tools/ion-processor-cycle/run_queue.py <run-folder> <queue-file> <einzel executable>

Each line of the queue file is a name and the options gen_cycle.py takes, separated by spaces:

    c195-1000 mass=195 rfVpp=1000 lpScale=2.2 settle=9250.0 aux=10 plate=-9000 stackField=24510

Blank lines and lines starting with # are skipped. A run whose summary is already in the log is
not run again, so the queue can be stopped, edited and started again. The folder gets models/,
the project's results/, and log.txt: per run, the options, the wall time, the warning codes
einzel gave and what analyze.py printed. Run it in the background; the queue file is read again
before each run, so lines added while it runs are picked up.
"""

import pathlib
import re
import subprocess
import sys
import time

folder = pathlib.Path(sys.argv[1]).resolve()
queue_file = pathlib.Path(sys.argv[2]).resolve()
einzel = sys.argv[3]
here = pathlib.Path(__file__).resolve().parent
(folder / "models").mkdir(parents=True, exist_ok=True)
log = folder / "log.txt"


def done():
    if not log.exists():
        return set()
    return set(re.findall(r"^=== (\S+) ", log.read_text(encoding="utf-8"), re.MULTILINE))


def pending():
    for line in queue_file.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if line and not line.startswith("#"):
            name, *options = line.split()
            if name not in done():
                return name, options
    return None


while (job := pending()) is not None:
    name, options = job
    start = time.time()
    subprocess.run([sys.executable, str(here / "gen_cycle.py"), str(folder / "models"), name, *options],
                   check=True, capture_output=True, text=True)
    run = subprocess.run([einzel, "run", f"models/{name}.json", "--project", "."], cwd=folder,
                         capture_output=True, text=True)
    codes = sorted(set(re.findall(r"\[(?:Qualified|ValidityViolation|Advisory)\] ([a-z0-9.\-]+):", run.stdout + run.stderr)))
    # Exit 2 is a run that finished with a regime warning, which every cycle with gas carries
    # (the high-pressure region is above where trajectories with collisions hold); it has a result.
    if run.returncode in (0, 2):
        analysis = subprocess.run([sys.executable, str(here / "analyze.py"), str(folder / "models" / f"{name}.json")],
                                  capture_output=True, text=True).stdout
    else:
        analysis = "einzel failed:\n" + (run.stdout + run.stderr)[-3000:]
    minutes = (time.time() - start) / 60.0
    with log.open("a", encoding="utf-8") as out:
        out.write(f"=== {name} {' '.join(options)}\n")
        out.write(f"exit {run.returncode}, {minutes:.1f} min, warnings: {', '.join(codes) or 'none'}\n")
        out.write(analysis.rstrip() + "\n\n")
