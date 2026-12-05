# Project Zenogias: disc 1 route status and hand-off for disc 2

The route driver (`tests/validate_disc_opening.tscn`, `tests/ValidateDiscOpening.cs` and the `tests/Route*.cs` players)
has played disc 1 from New Game to the disc change (story progress 249, field 612) on the installed discs, using normal
pad input only. The run ends with the native "Save?" prompt, a disc-change save written for disc 2, and a seamless switch
into disc 2's first field (670).

`tests/routes/disc1.route` is that run's route: 5817 comma-separated steps of field numbers, coordinates and talk/pad/save
steps. It contains no retail text. The memory-card saves, run logs, captures and planning notes stay local and ignored.

## Running it

Runs go on the test container, headless, with the vendored SDK's editor (see docs/BOOT_RUNTIME.md):

```
.cache/engine-editor/linux-x64/Godot_v4.7.2-stable_mono_linux.x86_64 --headless --audio-driver Dummy --path . res://tests/validate_disc_opening.tscn -- \
  --disc-root=INSTALL --save-dir=SAVES --save-slot=15 --ticks=700000 --end-after-route \
  --continue=15 --resume-save=N --until-disc-change=2 \
  --battles --cautious-battles --escape-all --escape-all-gear --escape-share=0.3 --auto-equip \
  --boss-policy --gear-tactics --gear-repair-danger=1.15 --gear-heal-share=0 --heal-share=0.5 --heal-below=150 \
  --ether-reserve-heals=2 --grind-escape=0,2 --grind-min-medicine=15 --buy-medicine=2:99,3:99,6:99,10:15 \
  "--route=$(tr -d '\n' < tests/routes/disc1.route)"
```

`--continue=15 --resume-save=N` loads memory-card slot 15 and resumes after the route's N-th save step. Without them the
run starts from New Game. `--until-disc-change=2` ends the run when the disc switches to disc 2 after the player's own
save at the boundary.

### Step syntax

Steps are `FIELD:...`, comma separated:

- `X:Z` walks to a point; `:tolN` sets the arrival tolerance, `:j` jumps there, `:again` marks a retry anchor (a later
  point in the same field that cannot be reached sends the route back to it, up to 8 times).
- `aN:t` talks to or examines actor N, and `aN:c` walks into it. `qN` walks into trigger quad N. `pass` waits for a scripted
  field change.
- `nav` uses the planner to the next point, and `direct` walks straight lines.
- `pad:BUTTONS:TICKS[:aN:x<V|:aN:near:X:Z:TOL|...]` holds buttons, optionally until an actor condition is met.
  `heading:AAA:TICKS` walks a heading.
- `dash` holds run on every leg of the field. Use it where a chaser runs at Fei's speed, as in field 510.
- `save[:aN]` saves at a save point. `ep` refills EP (then HP) with items from the menu.
- `grind:LEVEL|wN[:X:Z]` fights random encounters until a level or N wins. It stops early when field HP items drop below
  `--grind-min-medicine`, and escapes the formations in `--grind-escape`.
- World map: `1024:to:F`, `1024:land:F`, `1024:object:F[:t]`.

### Settings that differed per section

The single command above covers most of the route. These sections were played with different settings:

| Section | Setting |
| --- | --- |
| 478.4, 486.4 (Nisan, forced on-foot fights) | no `--boss-policy`; `--heal-share=0.25 --heal-below=60` |
| 495.1 Shakhan | Elly level 60 with full EP; repair at 85 a14 (row 2, Gear parts) after field 86. If anything is bought there, re-fit an accessory with `--gear-equip=1:2:83` to restore the Ether amplifier |
| 483.15 cannon loop | `--gear-upgrades=e:4:16,a:4:21,f:4:83` at the Yggdrasil (292 a14) detour |
| 596 | `--buy-gear=a8:3,a21:3 --party=0+6+5,0+6+5` |
| 607.3 Grahf | `--foot-equip=6:3:102` (Emeralda's Speed Ring; auto-equip swaps it out) |

## Hard fights

All of these are must-win fights. Win rates are over 16 seeds in the battle simulator
(`tests/domain` `--disc-battle-player`). Live runs were retried from the last save with a different idle `pad:none:N`
until one won.

| Fight | Win rate (16 seeds) |
| --- | --- |
| 478.4 | about 1 in 3 |
| 486.4 | about 1 in 3 |
| 483.15 cannon loop | the full loop was retried |
| 505.2 Rattan | 16/16 |
| 495.1 Shakhan | 16/16 when repaired |
| 607.3 Grahf | 14/16 with Fei, Emeralda and Rico, vests and the Speed Ring |

## Retail findings that matter for disc 2

- **Both discs are installed together,** so the drive check now switches discs at once (`TitleLoop.RequireDisc`); there
  is no INSERT DISC wait. Loading the disc-change save goes straight to field 670.
- **Giant Chu-Chu's Gear** is rebuilt from her character stats at every battle start (80097d5c). Her saved record is
  stale until then.
- **A Gear shop** recalculates Gears only for the parts list, the part preview and the Tune-up return (801d6150). That
  zeroes the Ether amplifier; opening the shop and Fuel/Repair do not.
- **A scripted defeat** (OP25) ends the battle with no end pose. A fast command could lose an event Gear action's end
  report and hang the closing in retail; Xeno reports it first.

## Field 66: the Aveh excavation site

Field 66 is the excavation bowl (the longplay's "Aveh excavation sight#8", where the party walks in the red Weltall).
Its walkmesh is a stepped cone. Three patches share the lowest level (walkmesh y = -72): the entrance niche
(x 1573..1725, z -186..677; the field's entry 0 is 1694,306), a third patch (x 899..1221, z -526..-229) and the
big floor (x -979..687, z -2541..-225). Above them the terraces stand at -144, -167 (the balcony over trigger
quad 2), -216, -288, -360, -432 and -504, and the spiral staircase by the lift is a run of single triangles at
-95..-241. The stable triangles form 17 components and every link between them is a steep face (material
0x400022) that is a near-vertical wall, not a ramp: T766 (the niche's west wall) rises 9 units per unit of
horizontal (its surface is -86 at x 1627 and -140 at x 1621, z 304), and T764/T767/T769/T771 span -72..-288.

The niche is closed on the west by seven such faces (T764/T766/T768/T770 rising to -288, T773/T775/T777 rising to
-216), so its only other exit is trigger quad 0 (x 1479..1784, z 599..860), which sends the party back to field 65.

What retail's movement rules mean for that bowl (Noah's field.cpp is the oracle):

- **A steep face is a way down, never a way up.** The grounded crossing (8007bef4) refuses a step onto a steep
  triangle whose surface is above the feet, so a wall stops the body. The airborne crossing (8007c694) has no such
  test, but the airborne landing refuses a surface above the feet, so a hop cannot land on a face either.
- **The player slides.** 80082620 runs for every actor that is neither jumping (+0 0x800) nor held or falling: its
  gate is !_800_isJumping && (flags & 0x41000) == 0, and 0x41000 is the held height (0x40000) or the falling flag
  (0x1000), *not* the controlled actor's 0x4000. The slide adds the down-slope direction to +0x40 and stands the
  actor (+0x104 | 0x8000); the stopped bit makes the walk take the +0x40 branch, so the player loses the direction
  while it slides.
- **A stable ledge is walked up.** The 3-D re-aim (8007bd08) turns the step towards the target in three dimensions,
  so the body climbs a stable step; a drop of 64 units or more is taken as it is and the body falls.

So trigger quad 2 (x 208..393, z -1021..-950, planar) cannot be walked to from the niche: it hangs 95 units above
the floor, over the -167 balcony (component 15). The planner's jump edges over the refused faces cannot be walked
either - the body hops onto T766, lands exactly on its surface (-104) and the commit then finds the ground two
units lower at the same spot, so it slides back to the floor (-72) and the still counter (800adb02) never passes
0x20. The retail way out is scripted: the official guide describes it for the cave - "Go south and stop next to
the small gondola. Exit your Gears and enter the gondola ... climb on the elevator. Face the lighted control
panel and press X to descend. Walk to the south and drop down to the lowest level of the excavation area. Jump up
the other side to the Memory Cube."

What the runtime shows of those devices (the verifier's stall dump prints every entity with its position and the
script variables):

- **The lift is actor 6**, not actor 14: actors 6, 7, 8 and 9 stand together at (-651, -216, -1152) on triangle
  T795, whose material 0xf8 refuses every movement class - a carrier platform - and actor 15 stands at
  (-653, -50, -1164). The field's entry 4 (291,-898, camera 5, facing 7) is the balcony cutscene that uses them.
- **Actor 14 is not the lift.** Its script reads its own drawn position (2d into 0x434/0x436/0x438), adds or
  subtracts a random 0..100 (38/39) and applies it (fe 1c), then waits 50 frames (26): it is a flickering prop
  that jitters around (1536..1725, -153..21) in the niche.
- **Actor 17 tracks the party**: it reads the party's position and sets its own height, standing above the party
  at (1686, -112, 298) while the party is at (1694, -72, 306).
- **Actor 18 is the Memory Cube** on the -167 balcony at (475, -167, -717); the recorded route's second visit
  (`66:save:a18`) saves there.

Three further facts decide how the bowl is walked, all reproduced in the current runtime.

- **The elevator's deck is locked by the field's own script.** The lift's script (actor 6, entry 0x44ef) writes the
  deck's material word with opcode 0x80 (`80 98 00 .. ..`: material 152, part 0, which replaces the word's low
  byte; the value comes from a script variable - the campaign variable 0 at 0x4520 and variable 248 at 0x4528).
  The deck (material index 152, the five carrier triangles T497, T498, T795, T796, T797) therefore carries 0xf8,
  which refuses every movement class, while it is locked, and 0x20, which lets the party (class 2) walk on it,
  when it is parked. The planner reads the patched word, so from field 66's entry 2 (the big floor, west of the
  deck) it reports `no reachable grounded trigger interior` and the party never moves: the deck is the only link
  between the west and the east half of the floor, and the party has to ride it, not walk across it.
- **The party's jump arc measures about 26 units** (the sprite program's a1 gravity: the body leaves -72, peaks at
  -98 and lands again). The floor to the Memory Cube balcony is 95 units, so the balcony is out of a single hop:
  the way up is the run of 24-unit steps (the single triangles at -95, -120, -144, -168, -192, -217, -241) and the
  elevator's deck.
- **The slide runs the way down.** 80082620 adds the surface's gradient to +0x40: for all 246 steep triangles of
  field 66 the direction that formula gives is the gradient of the surface height, i.e. the way the ground falls
  (y grows downwards). A body on such a face therefore slides down it and is not stopped by the walk, which is
  why the party that walks onto the niche's wall (T766) comes back to the niche's floor instead of descending
  into the bowl.

The recorded route's first visit to field 66 (tokens 400-401, `66:nav` then `66:q2`) therefore cannot be walked:
the party arrives at the niche (field 65's trigger quad 2 exits to field 66 entry 0, the disc's own exit table)
and nothing in the field comes to it - the lift stays at (-651,-1152) and the niche's only walkable way out is
the wall. The second visit (tokens 406-620) is the guide's descent: the party comes back from field 71 onto the
balcony, saves at the Memory Cube and drops down the terraces with jumps to trigger quad 1, which returns to
field 65.

The retail order the route has to walk is the guide's: field 65 -> the bowl -> the elevator's deck -> the floor ->
the run of 24-unit steps up to the Memory Cube balcony -> trigger quad 2 -> field 71 (Balthasar's cave). The
canonical route file must not change, so the corrected segment belongs in a copy (tests/routes/disc1.retail.route).
For that copy the verifier's nav has to treat the deck as a moving platform and not as a walkable edge: the field
locks the deck's material (0xf8) as soon as the lift script starts, so the party may only step onto it while the
script leaves it walkable (0x20), ride it and step off when it is parked again. Until the nav can do that, the
route stops at field 66's first visit and the rest of the disc-1 route after token 401 stays unverified.

## Known limits

- **Replays are not fully deterministic.** A replay from the same save with the same inputs can drift by a tick and flip
  a close fight. Keep a save step in every exploratory run rather than replaying a winning run.
- **The boundary contract** (`tests/disc_boundary_prompt_contracts.tscn`) needs an earned disc 1 save at progress 7 in
  slot 1, and was not re-run for the seamless switch. The switch was verified end to end by route runs:
  - from the save before 607, through the ending, to the switch;
  - loading the disc-change save straight into field 670.
- **Analysis starts** (`--analysis-*`) are rehearsal only. They skip scripted restores, party joins and Gear assignments,
  so a rehearsal that loses may still win in the real chain, and the reverse.

## Starting disc 2

Resume from the disc-change save (slot 15, progress 249) with `--continue=15` and a route whose save count matches. Field
670 (the Lacan and Sophia flashback) runs first.
