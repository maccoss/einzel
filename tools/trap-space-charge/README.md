# Space charge in the LCQ's trap and in the linear trap

A study, not a shipped model: m/z 524.3 and 525.3 in one trap, pushing on each other, cooled and scanned out on the
`lcq-ion-trap` template and on `linear-ion-trap`, the cross-section, with a well along its axis. What it found is in
`docs/device-templates.md`, "How many ions it holds before the mass is wrong, beside the linear trap".

    dotnet build src/Einzel.Cli -c Release
    python scan.py <einzel executable> run lcq 0 96 1          # no push, the control
    python scan.py <einzel executable> run linear 30000 64 1   # 30,000 ions, 64 trajectories a mass, seed 1
    python pool.py run/out csv=run/table.csv
    python plot.py run/table.csv ../../docs/figures/trap-space-charge.svg

The table is seeds 1 to 12 of each: `lcq` at 0, 300, 1000, 3000 and 10000 with 96 trajectories; `linear` at 0, 10000 and 30000 with 64 and at
100000 with 128. `lcq 200000 256` and `lcq 6000 48 1 heavy=0.9` (six seeds each) are the high load and the m/z 800 control, and
`linear 0 32 1 helium=0.05 launch=0.028` (eight) is the thin gas.

On a 24-core machine, 26 at a time: 15 to 20 minutes for an LCQ run, 10 for a linear one and 30 for the linear trap at 100000. A pair sum costs the square of the trajectories.

**How many trajectories.** Each stands for many ions, and when it stands for too many they scatter off each other as ions do not.
`pool.py` marks those rows `CLUMPS`. **How wide a launch.** The push is softened at the spacing the launch gives, so a wide launch
softens a cold cloud's own field away; `scan.py` says what to keep it under.
