"""Renders the viewport pictures in docs/guide-linear-ion-trap.md.

    python -I docs/figures/guide-linear-ion-trap-build.py <einzel.exe> <scratch folder>

Every picture is `einzel render still`, the window's own picture as a PNG, of the shipped
linear-ion-trap-3d template, of it with two parameters set by `einzel outline --set` -
the command the window journals when a value is typed into the parameter tree - or of the
cross-section template linear-ion-trap, whose field the guide shows without the end plates in
front of it. The window
draws the same picture; a still is used here because it can be any size. Crops are of a
render four times larger, so the trap fills the frame as it does once the window is zoomed.
Each render solves the three fields again, about a minute and a half apiece.
"""
import os
import subprocess
import sys

einzel, scratch = sys.argv[1], sys.argv[2]
here = os.path.dirname(os.path.abspath(__file__))


def run(*args):
    subprocess.run([einzel, *args], check=True, stdout=subprocess.DEVNULL)


os.makedirs(scratch, exist_ok=True)
held = os.path.join(scratch, "linear-ion-trap-3d.json")
ejected = os.path.join(scratch, "linear-ion-trap-3d-ejected.json")
if not os.path.exists(held):
    run("new", held, "--from-template", "linear-ion-trap-3d")
cross = os.path.join(scratch, "linear-ion-trap.json")
if not os.path.exists(cross):
    run("new", cross, "--from-template", "linear-ion-trap")
if not os.path.exists(ejected):
    run("new", ejected, "--from-template", "linear-ion-trap-3d")
    run("outline", ejected, "--set", "rfAmplitude=918.3", "--set", "exciteAmplitude=13.5")


def packet(source, name, rf, excite, hold_us, ions=24):
    """The template as a packet: the ion count is in the source's cloud, not a parameter."""
    import json
    path = os.path.join(scratch, name)
    model = json.load(open(source, encoding="utf-8"))
    model["source"]["cloud"]["ions"] = ions
    with open(path, "w", encoding="utf-8") as f:
        json.dump(model, f, indent=2)
    run("outline", path, "--set", f"rfAmplitude={rf}", "--set", f"exciteAmplitude={excite}",
        "--set", f"holdTime={hold_us}")
    return path


held_packet = packet(held, "packet-held.json", 257, 0, 30)
ejected_packet = packet(held, "packet-ejected.json", 918.3, 13.5, 200)


def still(model, view, name, see_through=False, width=1600, height=1000):
    args = ["render", "still", model, "--view", view, "--out", os.path.join(here, name),
            "--width-px", str(width), "--height-px", str(height)]
    if see_through:
        args.append("--see-through")
    run(*args)


def crop(name, out, left, top, width, height):
    """Crops a fraction of a PNG with .NET, since the standard library cannot."""
    src = os.path.join(here, name).replace("'", "''")
    dst = os.path.join(here, out).replace("'", "''")
    script = (
        "Add-Type -AssemblyName System.Drawing; "
        f"$b=[System.Drawing.Bitmap]::FromFile('{src}'); "
        f"$r=New-Object System.Drawing.Rectangle ([int]($b.Width*{left})),([int]($b.Height*{top})),"
        f"([int]($b.Width*{width})),([int]($b.Height*{height})); "
        f"$c=$b.Clone($r,$b.PixelFormat); $b.Dispose(); $c.Save('{dst}'); $c.Dispose()")
    subprocess.run(["pwsh", "-NoProfile", "-Command", script], check=True)


if len(sys.argv) > 3 and sys.argv[3] == "cross-section-only":
    still(cross, "side", "guide-lit-2d-field.png", see_through=True, width=1400, height=1200)
    sys.exit(0)

still(cross, "side", "guide-lit-2d-field.png", see_through=True, width=1400, height=1200)
still(held, "iso", "guide-lit-iso.png")
still(held, "iso", "guide-lit-iso-see-through.png", see_through=True)
still(held, "side", "guide-lit-side-big.png", see_through=True, width=6000, height=4000)
crop("guide-lit-side-big.png", "guide-lit-cross-section.png", 0.41, 0.375, 0.18, 0.25)
os.remove(os.path.join(here, "guide-lit-side-big.png"))
still(ejected, "iso", "guide-lit-ejected-iso.png", see_through=True)
still(ejected, "top", "guide-lit-ejected-top.png", see_through=True)
still(held_packet, "top", "guide-lit-packet-held-big.png", see_through=True, width=6000, height=3750)
crop("guide-lit-packet-held-big.png", "guide-lit-packet-held.png", 0.40, 0.33, 0.20, 0.34)
os.remove(os.path.join(here, "guide-lit-packet-held-big.png"))
still(ejected_packet, "top", "guide-lit-packet-ejected.png", see_through=True, width=2400, height=1500)
