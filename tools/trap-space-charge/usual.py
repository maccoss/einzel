"""How scan.py runs each trap when nothing else is asked for, and so which runs plot.py draws."""

EVERY = {"heavy": 0, "cool": 500, "half": 3.5, "cells": 128, "helium": 1, "sigma": 0, "falloff": 0,
         "natural": False, "endcap": 7.07, "axial": 6}
USUAL = {
    "lcq": {**EVERY, "launch": 0.08, "rate": 180, "excite": 6},
    "linear": {**EVERY, "launch": 0.005, "rate": 60, "excite": 13.5},
    "stellar": {**EVERY, "launch": 0.005, "rate": 30, "excite": 4.7, "half": 5, "sigma": 108},
}

# How a flight may end. Any other outcome is the integrator giving up, at a time that is not the ion's.
FOLLOWED = ("StopConditionMet", "StruckElectrode", "MaximumFlightTimeReached")
