# tims-axial

A trapped ion mobility tunnel along its axis only: drift and diffusion against the gas while the
voltage ramps down. The full engine takes hours over one slow ramp (16 for 512 ms); this takes
about a second, and on the analyzer template's models it agrees with the engine's resolving power
to 1 to 2 percent on ramps of 32 ms and longer and to 4 to 6 percent at 8 ms, on the same mesh
(`template` prints both).

One dimension is enough because the RF holds the cloud within a third of a millimeter of the axis
of an 8 mm bore. It is a study tool, not part of `Einzel.slnx`; its solver and its data are
compiled into `Einzel.Library.Tests` too, where `TimsSlowRampTests` holds the physics.

```bash
dotnet build tools/tims-axial -c Release
tools/tims-axial/bin/Release/net10.0/tims-axial instrument   # against Michelmann 2015, Fig. 3
tools/tims-axial/bin/Release/net10.0/tims-axial law          # ramps of 8 ms to 33 s
tools/tims-axial/bin/Release/net10.0/tims-axial template     # against the full engine's runs
```

Each takes about a minute. `PublishedTims.cs` holds what was read off the papers' plots: the gas
(Ridgeway 2018, Fig. 2c to e) and the measured resolving powers (Michelmann 2015, Fig. 3c and d).

What it says is in `docs/device-templates.md`, "What flattens a slow ramp".

**Not in it**: space charge, a mobility that depends on the field, anything across the bore (the
gas is slower off the axis, by 0.7 percent where the cloud is), and whatever happens between the
tunnel and the detector.
