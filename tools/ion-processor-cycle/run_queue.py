"""Runs a list of Ion Processor cycle models one after another and logs what each gave.

Usage, from the repository root:

    python tools/ion-processor-cycle/run_queue.py <run-folder> <queue-file> <einzel executable>

Each line of the queue file is a name and the options gen_cycle.py takes, separated by spaces:

    c195-1000 mass=195 rfVpp=1000 lpScale=2.2 settle=9250.0 aux=10 plate=-9000 stackField=24510

Blank lines and lines starting with # are skipped. The folder gets models/, the project's
results/, and log.txt: per run, the options, the wall time, the warning codes einzel gave and
what analyze.py printed. Run it in the background; the queue file is read again before each run,
so lines added while it runs are picked up.

A finished run is logged under "=== name" and is not run again, so the queue can be stopped,
edited and started again; to run one again, give it another name. A failed one is logged under
"!!! name" with what went wrong, and the queue goes on to the next line. It is tried once each
time the queue is started, or again at once if its line is edited.
"""

import pathlib
import re
import shutil
import subprocess
import sys
import time

if len(sys.argv) != 4:
    sys.exit(__doc__)
folder = pathlib.Path(sys.argv[1]).resolve()
queue_file = pathlib.Path(sys.argv[2]).resolve()
# Resolved here, since each run is started from the run folder: a path is relative to where this
# was typed, and a bare name is looked up on the PATH.
found = shutil.which(sys.argv[3])
if found is None:
    sys.exit(f"no einzel executable at '{sys.argv[3]}'")
einzel = str(pathlib.Path(found).resolve())
here = pathlib.Path(__file__).resolve().parent
(folder / "models").mkdir(parents=True, exist_ok=True)
log = folder / "log.txt"
failed = set()  # The lines that failed since this was started.


def done():
    if not log.exists():
        return set()
    return set(re.findall(r"^=== (\S+)", log.read_text(encoding="utf-8"), re.MULTILINE))


def pending():
    finished = done()
    for line in queue_file.read_text(encoding="utf-8").splitlines():
        line = " ".join(line.split())
        if line and not line.startswith("#"):
            name, *options = line.split()
            if name not in finished and line not in failed:
                return line, name, options
    return None


def python(script, *arguments):
    return subprocess.run([sys.executable, str(here / script), *arguments],
                          capture_output=True, text=True, encoding="utf-8", errors="replace")


def attempt(name, options):
    """Makes, runs and analyzes one model: whether it finished, and what to log."""
    made = python("gen_cycle.py", str(folder / "models"), name, *options)
    if made.returncode != 0:
        return False, f"gen_cycle.py failed, exit {made.returncode}:\n{(made.stdout + made.stderr)[-3000:]}"

    # einzel exits 2 both for a run that finished with a regime warning, which every cycle with gas
    # carries (the high-pressure region is above where trajectories with collisions hold), and for
    # one it refused. Which it was is whether there is a result, so none may be left from before.
    result = folder / "results" / f"{name}.result.json"
    result.unlink(missing_ok=True)
    run = subprocess.run([einzel, "run", f"models/{name}.json", "--project", "."], cwd=folder,
                         capture_output=True, text=True, encoding="utf-8", errors="replace")
    said = run.stdout + run.stderr
    codes = sorted(set(re.findall(r"^\s*\[(?:Advisory|Qualified|ValidityViolation|Provenance)\] ([\w.\-]+):", said, re.MULTILINE)))
    head = f"exit {run.returncode}, warnings: {', '.join(codes) or 'none'}\n"
    if run.returncode not in (0, 2) or not result.exists():
        return False, f"{head}einzel gave no usable result:\n{said[-3000:]}"

    analysis = python("analyze.py", str(folder / "models" / f"{name}.json"))
    if analysis.returncode != 0:
        return False, f"{head}{analysis.stdout}analyze.py failed, exit {analysis.returncode}:\n{analysis.stderr[-3000:]}"
    return True, head + analysis.stdout


while (job := pending()) is not None:
    line, name, options = job
    start = time.time()
    try:
        finished, text = attempt(name, options)
    except OSError as problem:
        finished, text = False, f"{type(problem).__name__}: {problem}"
    if not finished:
        failed.add(line)
    with log.open("a", encoding="utf-8") as out:
        out.write(f"{'===' if finished else '!!!'} {line}\n{(time.time() - start) / 60.0:.1f} min, {text.rstrip()}\n\n")
