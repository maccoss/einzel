# Einzel next release notes

Changes since v26.2.0. Renamed when the next release is cut; see `README.md` in this folder.

## New Features

- Several `species` with `"spaceCharge": "direct"` are flown as one packet, so ions of different
  mass push on each other: isotopes ejected from a trap through the ones still in it, or a light
  ion overtaking a heavy one. Schema 0.34.

## Bug Fixes

- A cloud flown with space charge now counts the ions still flying at the end as confined. It
  reported 0 percent, so a trap holding every ion read as empty. Stored results of such runs read
  as out of date in `einzel verify`.
- `einzel estimate`'s advice on a coarser cell size delivers the saving it promises. On a thin
  cross-section, and wherever three printed figures fell just short of the step they named, it
  promised up to twice what asking for that size gave.

## Performance

## Breaking Changes
