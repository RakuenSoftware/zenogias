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
Its walkmesh is a stepped cone: the floor at walkmesh y = -72 (the entrance niche and the big floor), then the
terraces at -96, -120, -144, -167 (the balcony over trigger quad 2), -192, -216, -264, -288, -336, -360, -408, -432,
-480 and -504 at the rim. The stable triangles form 17 components and every link between them is a steep face
(material 0x400022). The entrance niche (component 16, x 1573..1725, z -186..677; the field's entry 0 is
1694,306) has nothing but those faces on its west side, so its only other exit is trigger quad 0 (x 1479..1784,
z 599..860), which sends the party back to field 65.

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

So the niche is a dead end on foot and the recorded route's `66:q2` cannot be walked to: trigger quad 2
(x 208..393, z -1021..-950, planar) hangs over the void beside the -167 balcony (component 15), 95 units above the
floor. Retail gets the party out with the scripted lift: field 66's script has the lift actor (actor 14) that reads a
position (2d), stores the two ends (38/39) and moves itself with fe 1c (80098a7c, an exact point off the surface);
the party rides it as a carrier. The official guide describes the same device in the cave: "climb on the elevator.
Face the lighted control panel and press X to descend."

What the runtime shows of that lift (the verifier's stall dump prints every entity and the script
variables): the lift is entity 14 at (1555, 305, -1), its script gates on variable 0x3e (0 = not
called), reads the party member 0 with 2d and moves itself with fe 1c; entity 17 stands at
(1631, -112, 293), right above the niche floor where the party stops, and entity 18 is placed on the
-167 balcony at (475, -167, -717). The niche floor itself is entity 4 at the party position. So the
way out of the niche is the lift, and the verifier has to board it (and press the panel) before it can
plan anything else.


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
