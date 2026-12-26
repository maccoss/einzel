# Space charge in the LCQ's trap, the linear trap and the Stellar's

A study, not a shipped model: m/z 524.3 and 525.3 in one trap, pushing on each other, cooled and scanned out on the
`lcq-ion-trap` template and on `linear-ion-trap`, the cross-section, with a well along its axis. What it found is in
`docs/device-templates.md`, "How many ions it holds before the mass is wrong, beside the linear trap".

    dotnet build src/Einzel.Cli -c Release
    python scan.py <einzel executable> run lcq 0 96 1          # no push, the control
    python scan.py <einzel executable> run linear 30000 64 1   # 30,000 ions, 64 trajectories a mass, seed 1
    python pool.py run/out csv=run/table.csv
    python plot.py run/table.csv ../../docs/figures/trap-space-charge.svg

The table is seeds 1 to 8 of each: `lcq` at 0, 300, 1000, 3000 and 10000 with 96 trajectories; `linear` at 0 and 10000 with 64 and at 30000 and
100000 with 128. **The seed also sets where the scan begins**, which moves the peaks of the two linear traps by 0.1 to 0.3 Da by itself, so run seeds in eights; `pool.py` pairs each with the control of the same seed.
`begin=` starts every seed at one place instead. `pool.py` gives each different setting a row of its own, so one folder can hold them all, and `plot.py` draws only the runs made as `usual.py` has them. `lcq 200000 256` and `lcq 6000 48 1 heavy=0.9` (six seeds each) are the high load and the m/z 800 control, and
`linear 0 32 1 helium=0.05 launch=0.028` (eight) is the thin gas. Those three were made with `begin=0`.

`stellar` is the trap of `stellar-ion-trap` with m/z 322 and 323, written up under "A Stellar's peaks move with load, and the model's do not". Its first table is seeds 1 to 8 at 0 with 96 trajectories and
110000 with 220. The second is seeds 1 to 4 with `begin=0`: 0 and 10000 with 96 trajectories, 50000, 330000 and 1100000 with 220, and 110000 with 440 (220 at the faster rate). `ms-per-da=0.015 excite=5.6` is the faster rate,
and `heavy=0.5` and `length=1.5` (`launch=0.03`) the two controls. `natural=1` and `endcap=6.85` are the LCQ's, at `lcq 5000 72`, seeds 1 to 8, with `begin=0`.

On a 24-core machine, 26 at a time: 15 to 20 minutes for an LCQ run, 10 for a linear one and 30 for the linear trap at 100000. A pair sum costs the square of the trajectories.

**How many trajectories.** Each stands for many ions, and when it stands for too many they scatter off each other as ions do not.
`pool.py` marks those rows `CLUMPS`. **How wide a launch.** The push is softened at the spacing the launch gives, so a wide launch
softens a cold cloud's own field away; `scan.py` says what to keep it under.
