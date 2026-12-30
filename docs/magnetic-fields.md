# Magnetic fields

Einzel has two magnetic field kinds: a **uniform magnetic flux density**, filling all
space or bounded to a hard-edge box, and a **flux density read from a file of samples**
([below](#a-field-read-from-a-file)). Both are applied by **trajectory integration** - a single ion, and a packet whose
ions repel one another (`spaceCharge` `direct` or `pic`) - as the `q v x B` half of the Lorentz force. That is the first step towards magnetic
sectors, Wien filters, Penning and ICR cells and E x B devices; it is not yet a
magnetic potential solver. This page says what exists, how it is checked, what is
refused and why, and what is not built.

The format is in [Model format](model-format.md#a-magnetic-field-schema-015); the
element looks like this:

```json
{ "type": "uniformMagnetic",
  "fluxDensity": { "value": [0, 0, 0.5], "unit": "T" },
  "region": { "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 500, "unit": "mm" },
              "minY": { "value": -500, "unit": "mm" }, "maxY": { "value": 500, "unit": "mm" },
              "minZ": { "value": -50, "unit": "mm" }, "maxZ": { "value": 50, "unit": "mm" } } }
```

In the window it is **Add a magnet**, under Field, and on the command line `einzel magnet add` ([the CLI](cli.md#adding-a-magnet)). Its box is drawn in the picture and dragged there.

## What exists

- **A dimension and units.** `Dimension.MagneticFluxDensity` (kg s^-2 A^-1, so that
  a velocity times a tesla is a volt per meter) and the units `T`, `mT`, `uT`/`µT`,
  `G` (exactly 1e-4 T) and `kG`. A flux density written in V/m is a
  `UNITS_INCOMPATIBLE` error at `/fields/N/fluxDensity`.
- **`IMagneticField`** (`Einzel.Fields.Magnetic`), separate from
  `IElectrostaticField` for the reason `ITimeVaryingField` is: code that knows about B
  asks for it by type, and code that does not cannot be handed one through a default
  member it will quietly ignore. Implementations: `UniformMagneticField`,
  `BoundedMagneticField` (hard edge), `SuperposedMagneticField` (B adds).
- **`MagnetizedField`**: the assembly's electric field and its magnetic field carried
  as one object. `FieldAssembly` builds one **only when the model declares a magnetic
  element**, so every model without one is handed exactly the field object it always
  was. A driven or sequenced electric part gets `DrivenMagnetizedField`, which
  forwards every `ITimeVaryingField` member (including the defaulted ones), so a
  switched electric field beside a magnet keeps its clock.
- **The force**, in `DormandPrince54.Derivative`: after the electric field is
  sampled, `if (field is IMagneticField m) a += v x m.B(x, side)` (B on the side of each magnet face the step started on - trap 4), then the one
  multiplication by q/m. Every stage of every step, every landing bisection and every
  conductor or detector landing goes through that function, so they all see B.

### The integrator, and the three traps

1. **The analytic field-free drift.** The drift assumes zero acceleration means a
   straight line, which is false in B. `MagnetizedField.FieldFreeRunLength` returns
   the smaller of the electric run and `IMagneticField.MagnetFreeRunLength`: zero
   anywhere B acts, and outside a bounded magnet the exact distance along the ray to
   the box (slab method). So a sector's straight approach and exit are still taken
   as exact drifts (15.000000 mm of the 180 degree example), and nothing inside a
   magnet ever is.
2. **Step control, decided per step from B where the ion is.** The error estimator
   sees the force because the force is in the derivative. On top of that a step may
   span at most **a twentieth of a cyclotron turn**, `2 pi m / (|q| |B(x)|) / 20` with
   `|B(x)|` the flux density at the start of the step - not a global bound: a bound
   summed over two disjoint magnets capped every step at the period of a field that
   exists nowhere, and a small magnet capped every step of a long beamline around it
   (`ASmallMagnetDoesNotCapTheStepsOfTheBeamlineAroundIt`: 4 steps over the meter
   with no magnet, 4 with a 1 T magnet beside the path, 7 through a 2 mm one; with the
   global cap restored that test and `TwoDisjointMagnetsCapEachAtItsOwnPeriod` fail).
   Twenty for the RF reason: it is a guard against an error estimate fooled by a step
   comparable to the period, not what sets accuracy. At 18 degrees a turn the local
   fifth-order error of a circle is about 1e-6 of the radius per step, so at this
   engine's tolerances (1e-8 and tighter) the controller binds and the cap does not:
   the 100-orbit check takes 297 steps a turn at 1e-11. It binds at loose tolerance,
   where it holds 20.4 steps a turn at a 1e-2 tolerance.
   **The turning-point cap is off where B at the ion is non-zero**: the magnetic force
   is perpendicular to v, so the cap's "decelerating" test fires on the sign of a
   round-off, and on an E x B cycloid the ion is at rest once a turn - the RF argument
   exactly. With the cap left on, the E x B tests fail. It is decided per step, so a
   magnet with zero flux density, or one the ion never enters, leaves a reflectron's
   flight **bit-identical with default settings**, step counts included (it used to
   switch the cap off for the whole flight, and the zero-B check passed only because
   it switched the cap off on both sides). A bounded magnet with zero flux density
   reports no face and bounds no drift, so it is as absent as no magnet at all.
3. **Energy.** B does no work, so the total-energy diagnostic stays meaningful in a
   static magnet: kinetic plus electric potential energy is conserved, and it is what
   the 100-orbit test asserts.
4. **A bounded magnet's face is a discontinuity in B, and every stage of a step takes
   B from one side of it.** The face is reported through
   `SignedDistanceToMagneticDiscontinuity` and composed with the electric surfaces by
   `DiscontinuityDistance.Combine` - the nearest's magnitude and **the product of the
   signs**, the rule `SuperposedField` has always used. (The first version took the
   sign of whichever surface was nearer, so crossing a mirror plane inside a magnet
   could leave the composed sign unchanged and skip the landing, and moving between a
   face the ion is inside and one it is outside flipped it with nothing crossed. A
   force-free magnet straddling a reflectron's mirror plane gave 1.7e-10 that way; with
   the product it gives the closed form to 1.7e-16.)

   Every stage of a step evaluates B with the box membership of **the start of the
   step**, taken a hair ahead along the velocity (`IMagneticField.MagneticFieldAt(x,
   side)`), so a step that straddles a face integrates one smooth field; the integrator
   sees the sign change, bisects, lands just past the face and continues with the far
   side's field. Without this an ion entering or leaving a hard edge had stages with
   B = 0 and stages with full B, and for an electron at a tesla no step above
   `MinimumStep` made that error acceptable: the flight ended `StepSizeUnderflow` at the
   magnet's edge (after 152 steps, 17 rejected, leaving the box after its semicircle;
   at 0.1 T, 159 steps, 23 rejected). Now it completes in 144 steps (7 rejected) and
   lands within 2e-12 of the closed-form time; an m/z 100 ion through the same edge
   takes 151 steps (2 rejected) where it took 175 (46 rejected), and the 180 degree
   sector 225 steps (0 rejected, 2,359 evaluations) where it took 244 (38 rejected,
   2,764). "A hair ahead" because the ion is ON the face exactly when it has just
   landed there, and a box contains its boundary: leaving a 2 mm magnet the next step
   carried its B out into the field beyond and kicked the ion 44 percent too hard.

   **The landing is now load-bearing**, which it was not: with the face withheld from
   the discontinuity, the sector's exit is 1.5e-4 off in y with an exit angle of
   5.9e-3 rad, the mass ratio 1.09996 rather than 1.1, and every electron flight wrong.

   A step that starts outside every magnet integrates straight through one, so it
   is also kept from reaching past the **middle** of the next magnet along its
   velocity (`IMagneticField.MagnetHalfwayLength`, with the present acceleration
   allowed for): it may cross the entrance, and lands there, but not the exit as well,
   which the sign product would read as no crossing. In a uniform field the
   controller grows a step to most of a meter and a 2 mm magnet in the way was skipped
   entirely (transverse kick 0 against `-omega L` = -1929.7 m/s); it is now the closed
   form to 1e-6.

   **The limit that remains is `SuperposedField`'s**: a step crossing two surfaces at
   once - a mirror plane and a magnet face within a step of it - returns the sign to
   where it started. A magnet face 0.2 mm in front of a reflectron's plane or 0.7 mm
   behind it costs 5.0e-10 or 1.1e-10 of the flight time; the nearer-surface rule did
   no better (1.4e-10 and 2.0e-10 at 1.5 and 3 mm). The fix there is to track element
   regions rather than multiply signs, and it is not built.

Non-relativistic, as the rest of transport: there is no gamma anywhere, and adding a
relativistic mode would have to add it to the electric force and to the emittance
analysis at the same time (see `docs/lessons.md`).

## A packet with space charge

The space-charge packet integrator (`PacketIntegrator`) advances every ion of a packet
on one shared step and evaluates the Dormand-Prince stages itself, a stage at a time
across the packet. Each stage's derivative is `DormandPrince54.Derivative`, the function
the single-ion path steps with, so the cross product, its sign and the multiplication by
q/m are the same code and not a second copy. What the packet integrator adds:

- **Each member's side of every magnet face, taken at the start of the step** and handed
  to all seven stages (trap 4 above, per member).
- **The cyclotron cap**: a twentieth of the period of the member in the strongest B,
  from B where each member is. It is part of what the field allows a step, so a turn
  faster than twenty smallest steps ends the packet as `StepSizeUnderflow`, as on the
  single-ion path.
- **A member in a magnetic field lands on a detector plane where its arc crosses it.**
  The packet's ordinary landing is where the straight line between the two ends of the
  step meets the plane, which is exact for a straight flight and a sagitta short on an
  arc: at four hundred steps a turn, 1.4e-5 of the flight time, measured on the cyclotron
  example before this was changed. A member that B is turning is landed by bisection
  along the cubic through the step's two end states with their velocities and
  accelerations (fourth order in the step): 1e-10. Only for a member in a non-zero B, so
  every other landing is the one it was.
- **A self-field that holds its answer is told the packet turns.** A magnet turns a bunch
  with the beam: long along x before a quarter turn, long along y after it, with the same
  RMS radius. Particle-in-cell refreshes its grid when the RMS radius has moved, so it
  would have gone on pushing along the direction the bunch used to lie in. The integrator
  calls `ISelfField.FollowOrientation()` whenever its field is magnetic, and
  `ParticleInCell` then also solves again when the packet's covariance has moved from the
  one it was solved for by more than the refresh tolerance times its trace - a turn of
  about two degrees for a long bunch at the default 5 percent, nothing for a round one.
  With no magnet it is never called and the grid is solved exactly where it was.

### What a packet cannot do that a single ion does

**It cannot land on a magnet's face.** The single-ion path steps across a face, sees the
sign of the face's distance change, bisects and lands on it, and starts its next step
there. A shared step cannot land every member on a surface each reaches at its own
instant. The packet does what it already did at a declared electric discontinuity: **it
stops short of the first arrival**, and three rules make that work for B.

1. **The step is cut to end no later than the first member can reach a magnet face**,
   from the speed and the acceleration it has now: `2d / (v + sqrt(v^2 + 2 a d))` with d
   the distance to the nearest face. A member heading straight at a face ends on it in
   one step; one arriving at an angle closes most of what is left each step. This is also
   what the single-ion path's "short of the middle of the next magnet" cap is for, done
   one better: the step does not cross the entrance at all, so it cannot cross the exit
   with it. With the acceleration in it, it holds for a member released from rest.
2. **A member within a picometer of a face is stepping through it**, and is asked which
   side it is going to a nanometer ahead along its velocity, where the single-ion path
   asks a hair (1e-12 of the position's scale) ahead of an ion standing exactly on the
   face. A hair ahead of a member a picometer short is still short, and the step through
   the face would take the near side's B for its whole length: no field for the first step
   inside a magnet. **Its distance to the next face is taken at that same point**, so the
   step through a face ends about a nanometer past it and the distance to the nearest face
   then doubles each step until the far face is the nearer. Left uncapped, the first step
   inside a magnet runs as far as the step before it lets it grow, with B applied all the
   way, through and past a thin magnet: a member head on at 43 km/s through 2 mm of half
   a tesla came out with v_y = -8,152 m/s at a tolerance of 1e-6 and -11,903 m/s at 1e-2,
   against -964.85. At 1e-12 the error controller refuses that step for its own reasons and
   the answer is right, and a second member about to arrive at a face caps the shared step
   and hides it too, which is how the first version of the test passed without the rule.
3. **A step that carried a member through a face anyway is refused.** The cut in rule 1
   is a prediction, and a member at rest in an electric field that is ramping up from zero
   gives it nothing to predict from: its position is a cubic in time, the integrator has a
   cubic exactly, and a first step of a microsecond was accepted that carried it 40 mm,
   through a 2 mm magnet, with no B at any stage. After a step, each magnet's surface is
   asked which side each member started and ended on, one magnet at a time (two crossed
   together cancel in a product of signs), and - because a box is one surface, in and out,
   so a member carried clean through one has changed no sign - the straight line from where
   a member outside every magnet started to where it ended is asked how far it runs before
   B acts. A member across a face it did not start within a picometer of refuses the step,
   which is cut to end short of the crossing. The same for a member at rest inside a
   magnet, carried out through its far face with B applied beyond it.

What it costs is steps near a face - some thirty to cross one, where the single-ion path
takes a landing - and a member that travels beside a face inside a box is capped at its
distance from that face over its speed for as long as it stays there. The crossing itself
is good to the picometer: the 180 degree sector comes out at 1e-11 of a radius, where the
single-ion path gets 3e-13.

**It is not the path that carries the accuracy numbers**, for the reasons it never was:
no analytic drift, a conductor looked for only where a step ends, a shared step set by the
worst member. In a magnet it agrees with the single-ion flight of the same ion to 5e-10 of
a radius over three turns.

### Checks

All in `tests/Einzel.Transport.Tests/PacketMagneticTests.cs` (23 cases); m/z 100 in 0.5 T unless
said. Expectations are arithmetic from `m dv/dt = q (E + v x B)` written in the test.

| Check | Expected | Measured |
| --- | --- | --- |
| Six members tens of millimeters apart, one real ion between them, 0.37 / 1 / 3.25 turns | each on its cyclotron orbit: radius m v / (q B), period 2 pi m / (q B) | position 1.8e-11 / 3.8e-11 / 5.2e-10 of a radius; radius 1.1e-11 / 1.6e-11 / 5.0e-11 |
| The same members, against the single-ion integrator | the same flight | 1.8e-11 / 3.7e-11 / 5.2e-10 of a radius |
| Two like macroparticles 1 mm apart, with the center of mass on a cyclotron orbit of its own | they turn about their midpoint at exactly W = -s (w_c / 2)(1 - sqrt(1 - 4 w_E^2 / w_c^2)), w_E^2 = 2 k Q^2 / (M d^3): -25,465.57 rad/s for B along +z, clockwise | -2.513274123 rad after 0.4 of a turn (7.6 cyclotron periods) against -2.513274123; separation constant to 9e-14; midpoint on its orbit to 6e-14 m; the mirror image for B along -z |
| ... and not the strong-field drift rate E / B over d / 2 | 5.6 percent from it | asserted |
| 24 macroparticles pushing on each other for 20 cyclotron periods | kinetic plus mutual (softened) potential energy constant | drift 6.8e-9 while the kinetic energy changes by 27 percent of the total; serial and parallel alike |
| 180 degree hard-edge sector, four members, one entering at 37 degrees | out at the mirror point after 2 (15 mm) / v_x + (pi + 2a) / omega | place 1.0e-11 of a radius, time 3.0e-12, 539 steps, none refused |
| A member landing on a detector plane inside a magnet (the cyclotron example as a packet) | (7/6) pi m / (q B) | 1.1e-10 to 1.6e-10; 1.4e-5 on the chord |
| Released at rest 5 mm in front of a 2 mm magnet, in a uniform E along x | v_y = -omega L = -964.853320 m/s behind it | -964.853320 m/s |
| The same with E rising from zero in proportion to the time, and a first step that would carry the member 40 mm | the same | -964.853320 m/s, 65 steps, 9 refused |
| ... and with the member starting at rest inside the magnet, 2 mm from its far face | -omega (2 mm) | -964.853320 m/s at tolerances of 1e-12 and 1e-6 |
| Head on at 43 km/s and at 27 km/s through the 2 mm magnet, no electric field, at tolerances of 1e-12, 1e-6 and 1e-2 | -omega L for both, speed unchanged | -964.853320 m/s at each; speed to 4e-13 |
| A magnet of zero flux density round a pushed packet in a uniform E | the same steps, times and states as with no magnet | equal, exactly |
| Loose tolerance, 10 turns | at least 20 steps a turn | 204 |
| An electron at 1 T with a smallest step of 10 ps | `StepSizeUnderflow` | every member |
| A bunch four times as long as wide, turned a quarter turn, on a held grid | solved again when told the packet turns, not when not | 2 solves against 1; the push on its end member 3.3 times as strong |
| A packet that looks the same after a quarter turn | not solved again | 1 solve |

**A packet with no magnet is what it was.** Four pushed packets - through a uniform
field, a half-space mirror, an RF quadrupole, and free flight on a particle-in-cell grid -
were flown on the commit before this change and on this one, and the step counts and every
member's time, position and velocity hashed: identical, to the bit. That comparison is
between two builds and is not a test; what the suite holds is the zero-flux control above.

Through the command line (`tests/Einzel.Cli.Tests/MagneticSpaceChargeTests.cs`): the
`cyclotron` example with a 24-ion cloud and `"spaceCharge": "direct"` runs where it was
refused and every ion arrives at (7/6) pi m / (q B) to 5e-8; with `pic` it runs; with
24 million ions in the packet the arrivals spread over more than 1.5 times the uncharged
spread; and with a diffusive phase it is still refused at the magnet, exit 2.

### What breaks each, measured by mutation

Each on a committed snapshot, rebuilt, with the 23 transport cases and the 33 command-line
cases of the three `Magnetic*` classes run against it.

| Mutation | Caught by |
| --- | --- |
| Cross product written `B x v` | 14 transport cases: the orbits (not the whole turn, which is its own mirror image), both senses of the two-ion rotation, the sector, the landing, every thin-magnet case. **No command-line case**: the cyclotron example's plane is crossed at the same time by the mirror-image orbit, as its own description says |
| Stages take B where they are, not on the side the step started | the sector, where the flight is the same and steps are refused to make it so, which the test counts; the fast thin magnet at 1e-6 and 1e-2 |
| B at the first stage of a step only | the orbits and the landing (the three cases that finish; the rest run until stopped) |
| The parallel stage loop left without B | the orbit on the parallel loop; `pic` through the command line |
| Cyclotron cap removed | the loose-tolerance step count, the electron underflow |
| Cyclotron cap applied to the step but left out of what the field allows | the electron underflow |
| The cap from the signed charge | the electron underflow |
| A member's side taken once at launch and never again | the sector and every thin-magnet case |
| A member on a face asked a hair ahead, not a nanometer | the sector and every thin-magnet case |
| ... asked a nanometer behind | the same |
| The stop short of the nearest face removed | the sector |
| The distance from a face taken at the member, so the step from a face is uncapped | the sector; the fast thin magnet at 1e-6 and 1e-2 (not at 1e-12) |
| The check after a step removed | the ramp from outside the magnet, and from inside at 1e-6 |
| ... its straight-line half only | the same |
| ... its change-of-side half only | the ramp from inside the magnet at 1e-6 (not at 1e-12) |
| Landing on the chord in a magnet | the landing; the direct-sum run through the command line |
| A coefficient of the cubic wrong | the same two |
| The cubic landing wherever a magnet is declared | the zero-flux control |
| The self-field not told the packet turns | `ASelfFieldIsToldThePacketTurnsOnlyInAMagnet` |
| The grid never solved again for a turn | `AHeldGridFieldIsSolvedAgainForABunchThatHasTurned` |
| The refusal put back in `PacketIntegrator.Fly` | 21 transport cases, 3 command-line |
| The refusal put back in the validator | 5 command-line cases of the new class (and 12 older ones, since it then refuses every magnet) |
| The diffusive refusal removed from the validator | the three still-refused cases, and four older ones |

## Closed-form checks

All in `tests/Einzel.Transport.Tests/MagneticFieldTests.cs` unless named otherwise;
m/z 100, 0.5 T, expectations written from the textbook solution of
`m dv/dt = q (E + v x B)`.

| Check | Expected | Measured |
| --- | --- | --- |
| Quarter turn at 1 kV: radius m v / (\|q\| B) | 91.057211322 mm | 91.057211322 mm (asserted to 1e-9) |
| Quarter turn at 4 kV | 182.114422644 mm | 182.114422644 mm |
| T/4 = pi m / (2 \|q\| B), both energies | 3256.031345 ns | 3256.031345 ns at 1 kV and at 4 kV |
| Sense: cation along +x in +z B | turns to -y | -y; +y with B reversed; +y for an anion; mirror image exact to 1e-15 m |
| Velocity along B | unchanged | to 1e-9 |
| 100 orbits, rtol 1e-11 | energy and speed constant, orbit closes | energy drift 2.0e-9, speed 9.9e-10, closes to 9.9e-10 of a radius |
| E x B drift from rest, m/z 100 z=+1 and m/z 300 z=-1, 7 periods | E/B = 4000 m/s along x | 4000.000000 m/s both; 1.8e-9 m/s along E; at rest to 8e-8 m/s |
| Wien filter, v0 = E/B | straight | \|y\| < 1e-12 m over 50 mm |
| Wien filter, v0 = 1.2 E/B | y = -0.836600955 mm, t = 0.417134952 us | same to every printed digit (y to 1e-7, t to 1e-9) |
| Wien filter, v0 = 0.8 E/B | y = +1.856428299 mm | same |
| 180 degree hard-edge sector | exit at -2r = -182.114422644 mm, t = 15 mm / v + pi m / (\|q\| B) = 6.853527232 us | relative 3.2e-13 in y (2.8e-13 before the side-of-face change), exit angle 1.7e-15 rad (was 1.4e-12), 1e-10 in t; 15.000000 mm taken as exact drift |
| Mass dispersion, m/z 121 against 100 | sqrt(1.21) = 1.1 | 1.100000000000 |
| B = 0 beside a half-space mirror | bit-identical to no magnet | identical flight time, state, step count and drift distance (turning-point cap off on both sides) |
| B = 0, unbounded or in a box, and a 0.5 T magnet the ion never enters, default settings | bit-identical to no magnet | identical outcome, time, state, accepted and rejected steps, drift distance and energy drift (`MagneticEdgeTests`) |
| Electron, 1 kV, into a 1 T hard edge from a drift | semicircle, 2r = 0.2133 mm, t = 0.9426998062 ns | completes, y to every printed digit, t to 1.8e-12 |
| 2 mm, 0.5 T magnet in a uniform-field beamline | kick -omega L = -1929.706640 m/s | -1929.706640 m/s |

The corpus adds three examples to the EX-2 gate (`src/Einzel.Commands/Examples`),
each driven through `einzel test`:

| Example | Closed form | Expected | Off by |
| --- | --- | --- | --- |
| `cyclotron` | (7/6) pi m / (\|q\| B), detector at x = -r/2 | 7.59740647 us | 1.1e-14 |
| `wien-filter` (B in gauss) | root of v_d t + ((v0 - v_d)/w) sin(w t) = L | 0.41713495 us | 1.2e-15 |
| `magnetic-sector-180` (B in mT) | 15 mm / v + pi m / (\|q\| B) | 6.85352723 us | 1.5e-15 |

### What breaks each, measured by mutation

| Mutation | Caught by |
| --- | --- |
| Cross product written `B x v` | 9 of 15 transport tests, including the sense test; `wien-filter` corpus |
| B ignored | 9 of 15 transport tests; all three corpus examples |
| Field-free drift taken inside a magnet | 9 of 15 transport tests; `cyclotron` and `magnetic-sector-180` corpus |
| Cyclotron step cap removed | `ALooseToleranceStillTakesTwentyStepsATurn` only (the cap does not bind at normal tolerances) |
| Cyclotron cap from the global `MaximumFluxDensity` rather than B at the ion | `ASmallMagnetDoesNotCapTheStepsOfTheBeamlineAroundIt`, `TwoDisjointMagnetsCapEachAtItsOwnPeriod`, `AMagnetTheIonNeverEntersFliesBitForBitWithDefaultSettings` |
| Turning-point cap off wherever a magnet is declared, not only where B acts | both bit-identity tests (`AMagnetWithZeroFluxDensity...`, `AMagnetTheIonNeverEnters...`) |
| Electric and magnetic surfaces composed by the nearer one's sign | `AMagnetAndAMirrorComposeTheirSignsAsAProduct`, the force-free magnet across the mirror plane (1.7e-10) |
| Stages take B where they are rather than on the start's side | both electron flights (`StepSizeUnderflow`) |
| The start's side taken at the ion rather than a hair ahead | the 2 mm magnet (kicked 44 percent too hard) |
| Approach cap (`MagnetHalfwayLength`) removed | the 2 mm magnet (skipped) |
| Turning-point cap left on in a magnet | both E x B tests |
| Validator's diffusive refusal removed | `TheDiffusiveModeRefusesAMagnet`; `einzel run` is still refused, by the engine backstop in `DriftDiffusion.Run` |
| Magnet-edge landing removed | the 180 degree sector, the mass dispersion, all three edge-entry flights, the 2 mm magnet, `TwoMagnetsComposeTheirSignsAsAProduct` (see trap 4) |

## A field read from a file

`importedMagnetic` (schema 0.30) reads B from a VTK ImageData file: three components a
node on a regular grid, ASCII, in a unit the document must state. The format is in
[Model format](model-format.md#a-magnetic-field-read-from-a-file-schema-030).

**Where it is read, and why there.** The file is read by the model validator, where a
mesh electrode's STL file is read, and the samples are held by the compiled model
(`CompiledField.ImportedFlux`, plain arrays in tesla). So every consumer of a compiled
model holds the field and there is no path that can build the assembly and leave the
magnet out: the 37 call sites of `ModelValidator.Validate` and the 16 of
`FieldAssembly.Build*` needed no change. A gas field is resolved later by each
consumer, and each consumer that forgot was a defect of its own. The price was one
move: the VTK ImageData parser went from `Einzel.Io` to `Einzel.Core`
(`ImageDataText`), since the core assembly cannot reference the one above it, and
`Einzel.Io.VtkImageData` now calls it, so there is still one parser and one stated
subset. A file is read and hashed on every compile and parsed only when its bytes
differ; one file at one unit is one object however many elements and phases use it.

**The field.** `SampledMagneticField` reads each component through the tricubic
(Catmull-Rom) interpolant a solved potential is read through, so B and its first
derivatives are continuous across every cell face (ACC-3). `BoundedMagneticField`
around it is the hard edge at the file's box: zero outside, the box's faces one
declared discontinuity member, landed on exactly as a declared magnet's region is, and
B taken from the side of the face a step started on. The cyclotron step cap, the
field-free drift that stops at the box, and the approach cap are the declared magnet's,
unchanged.

**What the interpolant reproduces, measured against sampled closed forms**
(`tests/Einzel.Fields.Tests/SampledMagneticFieldTests.cs`; nothing is compared with a
solved field):

| Field sampled | Where | Result |
| --- | --- | --- |
| uniform | anywhere | exact, to the bit |
| linear in x, y, z | every cell, the outermost included | 1.8e-15 T of about 3 T |
| at most quadratic along each axis (terms up to x^2 y^2 z^2) | cells with a whole stencil | 1.2e-15 T |
| the same | the outermost cells | 2.2e-3 T: not reproduced, the control |
| `c x^3` | cells with a whole stencil | off by `c h^3 t (1 - t) (1 - 2t)`, to 4.5e-16 T |
| smooth, no polynomial | interior, 8 / 16 / 32 / 64 intervals | 2.07e-3 / 2.40e-4 / 3.02e-5 / 3.64e-6 T: order 3.11 / 2.99 / 3.05 |
| the same | the first cell along x | 1.41e-2 / 3.42e-3 / 8.50e-4 / 2.12e-4 T: order 2.04 / 2.01 / 2.00 |

**So a cubic is not interpolated exactly, and by a closed form.** Catmull-Rom's slope at
a node is the centered difference, which for `c x^3` is too steep by `c h^2`; the two
Hermite slope functions add to `t (1 - t) (1 - 2t)`. Quadratics are exact, the error of a
smooth field falls as the cube of the spacing, and in the outermost cell, where the
stencil's fourth node is continued in a line from the last two, as its square. An ion
entering a map crosses that cell: put the box's faces where the field is small.

**Flights** (`tests/Einzel.Transport.Tests/ImportedMagneticFlightTests.cs`), m/z 100:

| Check | Expected | Measured |
| --- | --- | --- |
| Samples of a uniform 0.5 T, quarter turn at 1 kV and 4 kV | r = m v / (\|q\| B) = 91.057211322 and 182.114422644 mm; T/4 = 3256.031345 ns | the same to every printed digit (asserted to 1e-9) |
| The same against the declared uniform magnet in the same box | one flight | identical steps (113 and 116), time and state, to the bit |
| A 40 mm box of uniform 0.5 T crossed face to face, 25 mm on | turned through asin(L / r) = 0.454801792797 rad; exit y = -r (1 - cos) = -9.256137162 mm; end y -21.480915507 mm; t = 1849.413816 ns | the same to every printed digit; each face landed on once; 39 steps, none refused |
| `B_z = g x`, g = 4 T/m, across 50 mm | v_y = -(q g / 2m) x^2 = -4824.266601 m/s | 2.0e-14 relative; speed kept to 1.7e-14 |
| Corpus `magnetic-sector-imported` (samples in mT) | 15 mm / v + pi m / (\|q\| B) = 6.853527231692463 us | 6.853527231692473 us, the declared sector's own digits |

**The edge is reported, always.** `field.imported-magnet-edge` (Qualified) gives the
map's size, its peak |B| and the largest |B| among the samples on the box's faces. On
the corpus example that is 0.5 T, all of the peak, which there is the point: it is a
hard-edge sector written as a file. On a real map it says how much of a jump the edge
of the export has put in the field.

**The file is an input of the run** (PRJ-3): its hash is in the manifest's
`inputHashes`, and `einzel verify` reports drift once it changes. A run after an edit
reads the edited file: the corpus sector with its samples raised from 500 to 501 mT
lands on the closed form for 0.501 T.

**Checked by breaking it**: thirty-three deliberate breaks of the element, thirty-two
failing a test (the list is in `docs/changelog-archive.md`). The one that passes is the
single-member read of a bounded magnet's box, which the integrator does not call; it
reads every member at once, and breaking that read fails the face-to-face flight.

## What is refused, and why

Only trajectory integration applies v x B: the single-ion integrator, and the packet
integrator space charge runs on. Every other path that consumes the field would answer
as though the magnet were absent, so each refuses by name.
Two layers: the **validator** refuses the document with `REGIME_INVALID` (exit 2,
CLI-3's regime class - the document is well formed and asks a transport path for
something outside what it can describe, as a driven geometry in the diffusive mode
does) at the magnet's own `/fields/N`, indexed by the document and not by the compiled
list, so a typo in an earlier element does not move the pointer; and
**`MagneticRefusal.ThrowIfMagnetic`** is a backstop in each engine consumer for a caller
that bypasses the validator, raising the same code. `SCHEMA_INVALID` is kept for what is
malformed: a `fringe` on a magnet's region, a phase that changes B, and a `fluxDensity`
declared on an element kind that does not read it (a Wien filter written as one
`uniform` element with a `fluxDensity` used to validate and fly with no magnet; every
other kind-specific property is refused on the wrong kind the same way).

| Path | Refused where | Why it cannot honor B |
| --- | --- | --- |
| Diffusive transport mode, wholly or in any sequence phase | validator (asked over every mode the run uses); `DriftDiffusion.Run`, `MixtureDiffusion.Run`, `PonderomotiveField` | drift-diffusion takes a mobility times E; a magnetized (anisotropic) mobility is not built |
| A mode-changing sequence's time-shifted legs | covered by the diffusive refusal; `TimeShiftedField` refuses to wrap a magnetic field | the wrapper answers `ITimeVaryingField` only |
| `einzel compare` | `ModeComparison.Execute`, at `/fields/N` | one side is the diffusive mode |
| A sequence phase that changes B, or moves an imported map | validator, at `/fields/N/fluxDensity` or `/fields/N/offset` | there is no time-varying B; following it would mean freezing it |
| A `birthWindow` on the source cloud | validator, at `/source/cloud/birthWindow` | an ion born late is put on its own clock by a wrapper that carries the electric field alone |
| A `region` on an imported map | validator, at `/fields/N/region` | the file's box is the map's extent; a second box is two statements of it |
| A fringe on a magnetic region | validator, at `/fields/N/region/fringe` | a ramped B is not curl-free across the ramp |

**Space charge (`direct`, `pic`) was in this table** until the packet integrator applied
the force; the validator's refusal and the backstop in `PacketIntegrator.Fly` are gone,
and the consumers of that integrator are `einzel run`'s cloud, every cloud figure of merit
(so `test` and the studies) and a sequenced run's trajectory legs. The last is still
unreachable with a magnet: a run is walked leg by leg only when some phase steps a
density, which a magnet refuses, and `TimeShiftedField` refuses to wrap a magnetic field.
A staged electric field beside a magnet, every phase a trajectory, is flown as one packet
flight through a `DrivenMagnetizedField` and is covered.

Every other consumer of the assembled field hands it to `TrajectoryIntegrator` and so
honors B unchanged: `einzel run` (single ion and cloud), `test`, `preview`,
`estimate`'s pilot flight, every figure of merit and therefore every study (`scan`,
`sweep`, `optimize`, `boundary`), `regime` (its path is flown with collisions and B
together), the viewport and `render section`/`still`/`animation`, and MCP
`model_preview`. Two consumers read the field rather than fly through it, and report B
beside phi and E: **`einzel probe`** (`fluxDensityT` on every row, `Bx_T By_T Bz_T` in
the table and the CSV) and **`einzel export --composite`** (a `B_T` vector array, named in
the header). Without a magnet both produce exactly the output they did before. The list was made by enumerating every caller of
`FieldAssembly.Build`/`BuildReported` and every caller of
`TrajectoryIntegrator.Integrate`, `PacketIntegrator.Fly`, `DriftDiffusion.Run`,
`MixtureDiffusion.Run` and `new TimeShiftedField`/`PonderomotiveField`.

A source launched **away** from its detector validates when a non-zero magnet is
declared (a 180 degree sector does exactly that), and an ion **at rest** in a pure
magnet is refused, because B does no work.

## Not built

- **Solved B.** No magnetic scalar potential solve from pole pieces: a field that is
  not uniform is imported from whatever solved or measured it.
- **An imported map turned or scaled, or in another format.** `offset` moves it and
  nothing else; binary, appended and compressed VTK payloads are refused; there is no
  cylindrical (r, z) map revolved about an axis, and no map of a magnetic potential.
- **A divergence-free interpolant.** Each component is interpolated on its own, so
  between nodes the interpolated field's divergence is not exactly zero even where the
  samples' is. The force at a point does not need it to be.
- **Time-varying B.** The seam is a second interface deriving from `IMagneticField`
  with a `MagneticFieldAt(position, timeSeconds)` overload, as `ITimeVaryingField`
  derives from `IElectrostaticField`, tested for in `DormandPrince54.Derivative`.
- **Declared fringe fields.** A declared magnet's region edge is a sharp cut-off; a real
  magnet's fringe (and its focusing at an inclined edge) needs a field that is both
  divergence- and curl-free, which a scaled uniform B is not. An imported map carries
  the fringe its samples hold, and is the way to get one in.
- **Permeable materials, coils, currents** - nothing makes B; it is declared.
- **Relativistic motion.**
- **A magnetized mobility for the diffusive mode**, so a density in a magnet, and with
  it mean-field space charge in a magnet.
- **Image charges and a magnetic self-field.** A packet's ions repel one another
  electrostatically; the magnetic field of their own motion (v^2 / c^2 of that) is not
  computed, as nothing relativistic is.
- **A packet in a magnet with a `birthWindow` or recorded planes**: both are refused with
  space charge whatever the field.
- **Drawing the magnet.** The viewport and figures draw trajectories through a
  magnetic model correctly but draw no outline for the magnet's box.
