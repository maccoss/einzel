"""What switching the RF off does to the ions' speed along the extraction, in an ideal trap.

Usage: python switch_off.py

One axis of an ideal quadrupole at the Ion Processor's size and frequency, with weak damping
toward 300 K: the periodic spread of position and velocity (a covariance, so no ions are drawn),
then half an RF cycle with the side pair alone driven, as the paper switches off, and then the
pulse. Printed: the rms speed along the extraction at the pulse over the thermal sqrt(kT/m). At the
stack's time focus the starting place does not matter, so that ratio is the peak's width over the
turn-around time of a packet of no size at 300 K. The last column is the cloud's rms size along the
extraction at the pulse. It has no gas in the extraction, no slot and no
stack; it is a check on what the full cycles give.
"""

import math

import numpy as np

CHARGE = 9.64853e7          # C/kg for one charge and one dalton
BOLTZMANN = 8314.46         # J/(K kg) for one dalton
RADIUS = 2e-3               # m, the inscribed radius
OMEGA = 2 * math.pi * 3.7e6  # rad/s
TEMPERATURE = 300.0
STEPS = 400                 # a cycle


def at_pulse(mass, vpp, phase, strength=0.8, damping=2e3):
    """The speed ratio and the rms size in mm, with the top and bottom switched off `phase` of a cycle
    after a voltage peak.
    `strength` is the electrodes' quadrupole over an ideal one's, a guess: from 0.6 to 1.0 it does not
    move the ratio at a peak, and moves m/z 195 at 1000 V at a zero from 1.27 to 1.55."""
    k = strength * 2 * (CHARGE / mass) * (vpp / 2) / RADIUS ** 2
    h = 2 * math.pi / OMEGA / STEPS
    kick = 2 * damping * BOLTZMANN * TEMPERATURE / mass * h

    def step(t, drive, drag):
        rate = lambda at: np.array([[0.0, 1.0], [-k * drive * math.cos(OMEGA * at), -drag]])
        one = np.eye(2)
        a = rate(t)
        b = rate(t + h / 2) @ (one + h / 2 * a)
        c = rate(t + h / 2) @ (one + h / 2 * b)
        d = rate(t + h) @ (one + h * c)
        return one + h / 6 * (a + 2 * b + 2 * c + d)

    t = phase * STEPS * h
    cycle, added = np.eye(2), np.zeros((2, 2))
    for _ in range(STEPS):
        s = step(t, 1.0, damping)
        cycle, added = s @ cycle, s @ added @ s.T + np.diag([0.0, kick])
        t += h
    spread = np.linalg.solve(np.eye(4) - np.kron(cycle, cycle), added.reshape(4)).reshape(2, 2)
    for _ in range(STEPS // 2):
        s = step(t, 0.5, 0.0)
        spread = s @ spread @ s.T
        t += h
    return math.sqrt(spread[1, 1] / (BOLTZMANN * TEMPERATURE / mass)), math.sqrt(spread[0, 0]) * 1000


PHASES = (0.0, 0.05, 0.10, 0.15, 0.20, 0.25)
print("switched off at    " + "".join(f"{phase:7.2f}" for phase in PHASES) + "   size at a peak, mm")
for mass, vpp in ((195, 250), (195, 1000), (524.3, 1000), (524.3, 1750), (1522, 1000), (1522, 2000)):
    print(f"m/z {mass:6g}, {vpp:4d} V " + "".join(f"{at_pulse(mass, vpp, phase)[0]:7.3f}" for phase in PHASES)
          + f"{at_pulse(mass, vpp, 0.0)[1]:12.3f}")
