# Original discs as a shared-engine testbed

Installation copies the game's data off the user's US Xenogears discs and
nothing else. At runtime Xeno runs the original Xenogears scripts and makes
the calls to wol-engine. (Transitional: the code described below still
converts scripts at install time in Python; that is being replaced.) Rendering, event
resolution, waits, branching, mutations and scene lifecycle have shared engine
owners. Xeno owns conversion, original/translated content and scene adapters.

## Typed runtime migration

The game uses a native campaign host: title, bound field controllers, scripted opening combat,
field transitions, world-map arrival and save-point invocations use shared WOL
flows over typed state. The campaign and active roster remain the same objects
across scene handoffs. Saves write those actual records directly to the serialized
boundary; loading constructs their new authoritative owners once.

Normal combat's domain owner imports original formations, enemy records and
numeric attack parameters directly into WOL commands. Party participants refer to
the active roster. Enemy decision authoring compiles to native code at load;
the generated functions release their JSON, binding indexes and node tables.
The turn clock, AP chains and exact playback receipts run on the game thread.
Focused checks exercise all active mountain formations with one and two members;
these checks supply playback acknowledgements and do not qualify the renderer.

Original command-menu, item-list, hit-number and Result drawings now use
`BattleInterface` and the shared `ScreenGlyphAtlas`. Hit-number motion and
lifetimes use fixed native records with an active mask. Growth screens use
actual progression deltas; no character-stat display snapshot is retained.
The old dictionary-based battle drawing implementation and its event-runtime
layout test have been removed. The retail drawing callbacks now qualify the
native interface directly.

Basic attack/effect playback uses typed WOL presentation flows over the shared
renderer. Original approach callbacks lower to native flow interrupts; the
renderer owns its clock. Serial drawing programs share identical definitions
and pooled actors retain their typed registers. Retiring a pooled drawing stops
its animation and motion. Reactions resolve their actual recipient and origin.
The source Item selector and recovery, revival, timed buffs and consumption use
direct WOL commands against the same roster and ordered inventory. Normal
on-foot encounters install the original Aquasol, Aquasol S and Aquasol DX
preparation, release and effect drawings. The Item selector enables those three
installed presentations; other owned items remain visible but unavailable.
Desert status attacks, elemental HP attacks and multi-recipient drawings run
through the same combat queue and canonical participants.

The normal encounter installer emits numeric combat records and typed drawing
programs. The campaign scene now runs these through `BattleEncounter`: original
travel, attacks, reactions, deaths, Result drawings and the caller's exact return
receipt have passed rendering checks across all eight mountain formations.
Party death voices follow their original drawing markers. Target cursors use
source-clocked native records verified against the original cursor callback.
Ordinary item audiovisual playback, Chi/Ether selection and effects, the complete
combat HUD and the main menu still require implementation. The old Xeno campaign
adapter, completion-facts transport, event-template loader, shared property-bag
executors, native world-path bridge and dictionary presentation adapter are removed. Existing
installations need catalogs and matching assets regenerated with the current
converter. Route checks preserve earned campaign records through the original
Blackmoon Forest exit; isolated initialization checks do not qualify an area.
Do not reconstruct property bags or keep a synchronized legacy world beside
typed records.

Focused contracts run without launching a game window:

```sh
dotnet run --project addons/wol_engine/tests/domain/DomainContracts.csproj
mkdir -p .cache/typed-rules
.venv/bin/python tests/validate_physical_damage.py --owned-disc --export-cases=.cache/typed-rules/physical.json
.venv/bin/python tests/validate_battle_readiness.py --executable=.cache/main-retail.exe --export-cases=.cache/typed-rules/readiness.json
.venv/bin/python tests/validate_battle_results.py disc1.bin --export-cases=.cache/typed-rules/result.json
dotnet run --project tests/domain/XenoDomainContracts.csproj -- .cache/typed-rules/physical.json .cache/typed-rules/readiness.json .cache/typed-rules/result.json
```

Native enemy decisions and complete domain encounter cycles can be checked with:

```sh
python tests/validate_enemy_decisions.py --owned-disc
.venv/bin/python tests/validate_native_encounters.py disc1.bin
.venv/bin/python tests/validate_battle_escape.py disc1.bin
.venv/bin/python tests/validate_battle_menu.py disc1.bin
.venv/bin/python tests/validate_battle_items.py disc1.bin
.venv/bin/python tests/validate_ability_targeting.py disc1.bin
.venv/bin/python tests/validate_item_transaction.py disc1.bin
.venv/bin/python tests/validate_target_markers.py disc1.bin
.venv/bin/python tests/validate_gear_combat.py disc1.bin
```

The battle-interface exporter runs bounded retail drawing callbacks offline.
Its default check runs headlessly; use the repository's isolated virtual display
for rendering and captures. Exporting keeps original assets and reference samples
under the ignored local cache:

```sh
.venv/bin/python tests/validate_battle_display.py disc1.bin --executable=.cache/main-retail.exe --native-ui=.cache/native-battle-ui
```

The resulting `native-ui.json` is accepted by
`res://tests/validate_battle_display.tscn`. The test checks original drawing
packets and native popup lifetimes without constructing a legacy event runtime.

Original basic-attack, travel and death presentation can be exported independently of gameplay
graphs and checked on an isolated display:

```sh
.venv/bin/python tests/validate_native_attack.py disc1.bin --all-basic --export=.cache/native-attacks
```

Run `res://tests/native_attack.tscn` with `--fixture=.cache/native-attacks`.
The exporter also accepts `--movement`, `--death`, or `--party-death`.
`--enemy-kind=0` or `--enemy-kind=1` selects enemy playback; it reads the
original AI's attack/animation pairs. The rendering check uses native calculated
impacts, releases its source JSON before playback, checks retirement and measures
managed allocation across repeated source ticks. `--capture=<local PNG>` saves
an isolated rendering sample. These are focused rendering checks, not route
completion or field-to-battle integration checks.

The encounter exporter selects formations from the original encounter-weight
table. It does not create individually scripted battles. Its packages contain
party placements without character stats, encounter-local enemies, source
approach waypoints and their animation selectors, original numeric attack
records, and the original basic-attack chain table.

The encounter qualifier also accepts `--interface-root=res://.cache/interface-check`
or `--interface-root=user://interface-check`. It copies the original command and
Result definitions into that Godot directory, then exercises the same encounter
and return receipt. These definitions use Godot file access in production;
resource and user paths must not be passed directly to .NET filesystem APIs.

The native Result owner counts experience against the canonical character's
current total. Only remaining display gains are stored; character stats are never
copied for UI. Sixty-four retail counter cases qualify normal, confirmed and
wrapped arithmetic. Full encounters also check held confirm, source growth pages,
silent results and one-time field return. Use `--near-level-up` and `--hold-result-confirm` or `--silent` with the encounter runner to exercise these
paths; `--silent` creates a deliberate private input variant and does not alter
the original asset package.

Ability unlocks run the routines Result 801e3a18 selects by the fighter's
character byte, for all eleven characters: primary and secondary learning
except Chu-Chu/Maria (primary) and character 10 (secondary), the derived Gear
Deathblow and Gear ether maps, Maria's level-taught Gear Deathblows (801e3ea4)
and Chu-Chu's Gear 7 rebuild from her max HP and attack (801e3fb0).
`tests/validate_battle_results.py` runs the retail routine for every character
as the oracle.

The complete native scene qualification uses the existing owned field assets,
installs the original combat family once, and runs real player commands and
renderer completions before resuming the caller:

```sh
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --output=.cache/native-normal --install-family
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --output=.cache/native-normal --reuse --battle=7 --party=0,2
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --output=.cache/native-normal --reuse --party=0 --escape
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --output=.cache/native-normal --reuse --party=0 --defeat
```

`--field-assets=<local manifest>` supplements an owned installation when checking
freshly converted field sprites. These runs use an isolated display. The exporter
checks source asset hashes; roster changes do not rewrite installed content.

Who fights is decided when a battle loads, never by its formation. The retail
loader (801e53dc) packs the party slots that pass the available and party-frame
words, copies each fighter's live record and the Gear that record names, and
mounts battle slot n when the field's fe 41 byte for party slot n is set
(801e40d4). `XenoWorld.BattlePartyMember` packs the same slots, and each
`BattleParticipant` keeps the mount byte of the party slot with its battle slot
index as its encounter body, so a masked or unavailable member in an earlier slot
lends its byte exactly as on the disc. The installer therefore only declares which
bodies can stand in the party slots: `asset_pipeline/battle_parties.py` holds one
`BattleRoster` per launching field and formation. On foot it is a library (every
slot receives every member's drawings and the live roster selects); mounted it
is the party in slot order, because Gear action programs are linked against the
other slots' rigs. `BattleAssetImporter(disc, field, battle, roster=...)` links
any other roster for a focused check. The formation's own data picks the linker:
no event or a halt-only event (one actor, OP20) gives a normal on-foot encounter,
a mounted roster the Gear encounter, a member with both bodies the live-scripted
encounter. Formation flag 0x10 (party slot 0 beside two guest Gears, 801e5384)
and on-foot battles whose event carries scripted routines are refused. A battle
scene refuses a live party its install has no drawings for and hides the Gear of
an empty party slot.

`tests/validate_battle_turn_cycle.py disc1.bin` checks native turn arithmetic and
input lifecycle, then runs original drawing programs through the real renderer
for source delays, attack names, return receipts and simultaneous death cleanup.
Use `--field-assets=<local manifest>` for supplementary installed field assets and
`--presentation-cache=<local folder>` to reuse a verified combat installation.

The owned-disc exporters supply offline retail-reference expectations; generated
fixtures remain ignored. These checks cover the typed command/roster/flow/camera
contracts and selected damage, timing and reward arithmetic. They do not establish
that the full Result UI or chronological route is complete.

`CharacterAsset.Load` converts a drawing bank once; `FieldScene.SetCharacter`
binds that typed asset to actors. Frame metadata, animation cues, physics,
camera and presentation jobs use concrete records. Xeno
uses direct bound instructions; its older `PresentCommand` and completion-facts
transport are removed.

Scene results call their concrete event-runtime owner directly. This avoids cold
generic-interface dispatch allocation when the first heading, camera, surface,
condition or dialogue result completes. The village benchmark's
`--require-zero-allocation` flag checks complete measured source ticks, including
their renderer calls, instead of excluding event-result completion.

`FlowStateSchema` resolves authored scalar addresses to concrete accessors while
loading. Compiled instructions retain those accessors and discard JSON.
The original source word bank is 2 KiB. `XenoWorld` owns its persistent 1 KiB
range; each `XenoFieldState` owns its 1 KiB local range from byte offset `0x400`.
The New Game kernel import initializes each assigned Gear directly on its pilot's
canonical record, including 32-bit HP, 16-bit current/maximum fuel, status and
8-bit agility, engine output/scaling, armor, three power components, and the
Gear status words used by physical damage and elemental resistance. Saves retain
these fields on that same record. Original retail damage/item field addresses determine fuel widths;
the partial Noah header's 32-bit fuel declarations are not used as the format.

Bindings select the owner at load time. Retained fields keep their actual locals
when another scene runs, with no save/restore copy or shadow campaign words.
The importer emits `source.variable_signed` for exact signed/unsigned bindings.
`XenoFieldBindings.CreateCampaign` imports roster and inventory records directly;
field aliases and encounter slots refer to the same roster records.

With owned discs available, `tests/validate_field_move_operands.py` executes
the retail 4C/4D handlers and checks the converter's operand decoding. The flags
byte is at offset 5 and the height word at offset 6 in both instructions.

`AudioDirector` owns fixed typed channels and accepts native resources and typed
receipts directly. Channel-linked waits retire on stop/end, with a preallocated
ready queue preserving registration order across simultaneous channel endings.
There is no dictionary command API or per-tick pending-wait scan in that owner.
`XenoSceneBindings` compiles supported audio and actor instructions to that API
and the shared renderer. `FieldView.LoadTypedEvents` rejects a partially bound
catalog; it does not fall back to the old event model. `TitleLoop` supplies source
ticks directly after restoring render interpolation poses, then publishes the
completed source frame. Hardware input retains press/release edges until that
source tick consumes them. Matching assets and catalogs must bind in full.

`tests/typed_scene_contracts.tscn` exercises the real renderer/audio owners through
compiled Xeno instructions after releasing source JSON. This includes typed
facing/choice results and cancellation of dialogue waits. Its measured repeated
paths must allocate zero managed bytes. Run this audiovisual check on an isolated
display after building; the pure domain contracts above remain headless checks.
Actor bounds, interaction, facing, collision-layer policy, rotations and camera
constraints use typed renderer calls; their displaced command parsers are removed.

`tests/field_runtime_ops_contracts.tscn` runs the same way and covers smaller field
state owners. Run plain `--headless` it still checks every state owner but skips the
screen-clip pixel samples (the headless display server never emits a drawn frame) and
reports `rendered=0`. The game clock (94/95/96) is campaign state on `XenoWorld`: a mode
word, a field-frame counter and script variable 10 (minutes in the high byte,
seconds in the low byte). `FieldView.AdvanceSourceTick` steps it once per field
source tick before the frame's scripts, through the observed variable binding, so
scripts waiting on the word wake. Every 31st frame an unstopped clock (mode bit
0x80 clear) counts up through 61 second values per minute, or down to rest at zero
when mode bit 0x04 is set. Battles and the world map do not step it, and the mode
is not saved. Retail draws no timer for it; the fields only compare the word with
zero. The same scene checks the instant party placement requested by fe b5, the
fe 05 walkmesh-layer branch, fe af bone points and bound e7 / fe 3f colour bytes. `screen.clip` (fe 9e) blacks out everything outside the
source rectangle, which is checked on rendered pixels. Retail leaves the previous
frame-buffer contents outside the rectangle; the fields that use it wipe open from
an empty rectangle, so that retained image is not reproduced.

`tests/field_surface_carry_contracts.tscn` covers source flags4 0x80 and 0x40
(opcode f8), converted as `actor.collision_surface` with `enabled` and `carry`.
Retail 0x80084158 probes a 0x80 entity's model under the moving body: a body above
its top, or up to 16 source units below it, stands on that top; a top clearing the
body's head is passed under; anything else stops the body. The stood-on entity is
kept at body +0x74 while the walkmesh lies at least 10 units below the top, and the
body takes that entity's own step. 0x800828d0 then turns a controlled body about a
supporter whose flags4 has both bits by its change of Y rotation, at the distance
measured while the body is not sliding. The shared `FieldScene.MoveActor` owns all
of this for the controlled body (`PlayerSupport`, `ActorCarrySurfaces`); the scene
checks stepping on, the edge stop, passing under, jump landing, turning with the
model, surface travel, the flush case and zero managed allocation. The engine's
own `FIELD_SURFACE_CARRY_CONTRACT_OK` contract mirrors it but cannot run from the
pinned copy.
Every installed surface actor (fields 15, 23, 35 and 69) is a model entity whose
flags0 is 0xb0. Retail 0x80084158 skips an entity only for flags0 bit 0 and takes
the flags4 0x80 branch before the flags0 0x80 test that switches off the body
cylinder, so the scene fixture carries those flags: a surface stays a surface while
`ActorPhysicsState.Collision` is false, and a hidden actor (a disabled entity is
hidden by its own instructions) has none.
Collision policies are prepared once and shared as immutable configuration.
Whole-style and whole-position assignments bind concrete structs on their owners.
The shared record-binding contract verifies released JSON, component notifications,
silent unchanged writes and zero managed allocation during repeated execution.
Party membership effects move the existing records through the shared roster.
The converter no longer emits a second roster-rebuild operation. Party-slot views
read active membership directly and return the original empty-slot sentinel.
The qualifier also checks full-party admission, unchanged membership and direct
availability changes without allocating during repeated joins/removals.
A party member can also join after its field has loaded (`fe 18`/`fe c6` followed
by `fe 1a`). Retail 0x8008b978 then resets the entity record of the first actor
whose initializer starts `16 <character>`, copies the leader's placement, runs
that initializer synchronously and gathers the following party actors on the
leader; in Gear graphics mode it does the same for the Gear actor registered for
the joined party slot. The converter lowers this to ordinary flow effects on the
joining actor (default flags, a new script generation, the cleared
`initialized` word and count that restart its own script-0 flow) and waits for
that initializer before the calling script continues. `actor.reinitialize` and
`party.regroup` own the scene side. There is no runtime opcode path.
`tests/validate_party_reinitialization.py disc1.bin --installation=<owned install>`
converts field 625 unmodified, requests its original party-change script
(actor 1, script 4) headlessly and checks the two joining actors against the
canonical roster. It selects the field's initializers, that script and the
joining actors' update scripts; pass `--whole-field` to run every controller.
The Gear-mode branch and a parked initializer's restart have conversion tests
only.

Party identity 11 is Margie as a field guest. Retail `fe 18 0b` (0x8008bdd8)
stores her identity in the first free party slot word (0x80062590..) or, with
no free slot, only sets bit 11 of the recruited word ([0x8005a39c]+0x1d30);
0x800a31e8 mirrors the slots to +0x1d34 and 0x8008a7dc/0x8001ad4c load her
drawing from directory 4 at identity+5 like any member. Her `16 0b` actors find
her with the ordinary slot search (0x8009fa00) and clear frame bit 11 with
`fe 3b 0b`. The kernel holds eleven 0xa4-byte character records
(+0x26c..+0x977), so she has none: battle setup (overlay `dirs[12]+2`, base
0x801e4000, 0x801e5384) admits a party slot only when its bit survives
`recruited & frame & 0x7ff` and closes the remaining slots up; the main menu
(0x801c6b54) and party organisation (0x801c55f0) apply the same mask, and
organisation stores its three listed slots over the party bytes on exit
(0x801cb038), which removes her.

`XenoWorld` therefore owns her as membership only (`GuestSlot`,
`GuestRecruited`; `runtime/XenoWorld.Party.cs`): `party`, `party/<slot>`,
`party_actors/<slot>` and `available_party` are views over the active roster
records plus her slot, the roster still holds exactly eleven records, and an
actor bound to her has a `PartyIdentity` but no `Character`. Battle seats are
taken from the active roster, so she never has one. Saves carry a `guest`
object; a save without it has no guest. Her drawing bank installs as
`party-11`. A Gear actor registered for her slot (`5c`) fails explicitly: retail
would read a twelfth character record. Instructions that dispatch on a party
slot's character record enumerate records 0..10 only; none reads a record for
identity 11.
`tests/validate_party_reinitialization.py disc1.bin --installation=<owned install> --field=167 --request=initial --progress=72 --initial-party=0,3 --party=0,3,11 --joined=3,11 --follows=3,11`
enters field 167 unmodified at story progress 72, where its own initializer
removes and re-adds Bart and Margie, and checks her actor, drawing, slot and
follow spacing; `PartyGuestContracts` covers the owner, battle seats,
organisation and saves.
The owned-field qualifier also accepts `--field-program=<converted-program>`.
Its ready-state idle fixture validates original source waits independently of
the unconverted render initializers; it is not a village-completion claim.

Field registers that scripts read back are typed field state, reset with the
field. `input/enabled_mask` is opcode d5's pad mask (800b217a, 0xffff on entry):
the source button word has the retail logical layout (L1 0x4, R1 0x8, menu 0x10,
confirm 0x20, cancel/run 0x40, jump 0x80, Select 0x100, Start 0x800, up/right/
down/left 0x1000-0x8000), and the mask filters it before scripts, movement,
dialogue and the menu read it. Press edges come from the unmasked word, so a
button held through an unmask is held, not pressed. Battles read the pad
unmasked. The scene's manual camera rotation reads its own actions; the script's
request is kept and switched off while the mask drops both rotation buttons.
`presentation/camera/snapshot/*` are the hidden registers 800af938 / 800af936 /
800af930 that 99 and fe 6d fill from `presentation/camera/follow/*`: the 12-bit
heading, the pitch in degrees and distance*zoom>>12, the units a0 takes, so a
variable-operand a0 restores a snapshot. `presentation/camera/<part>/goal` is
the pre-response destination (800af8b0 / 800af8c0) that ad/ae and the 60/64/ab
captures read; `current` stays the eased position that fe a8/a9 read. A 74
sound chosen by a variable binds a table over every value its variable is
proven to hold. `tests/field_register_contracts.tscn` checks these against the
shared scene and audio owners on an isolated display, with zero managed bytes
on the repeated path.

`tests/player_control_contracts.tscn` covers the registers of the pad controller and
the bodies it moves. Retail 80082620 carries a body over a pushing walkmesh
triangle: material bit 0x8000 pushes a grounded body and 0x4000 a jumping one,
bits 9..10 select 4, 8, 16 or 32 source units per frame and bits 11..13 one of
eight directions. The walkmesh converter emits this as `surface_push` on the
triangle and the shared scene applies it to the body it moves. fe 39 is the
signed 12-bit speed scale of that push (800b218c) and 7f a 12-bit angle added to
its direction (800b2178), `presentation/surface_push/scale` and `/heading`;
neither scales pad walking. The scene pushes every body retail does (80081234:
flags0 without 0x1 and 0x10000, flags4 & 0x600 not 0x200), also while the pad
is locked; a body standing on another actor's collision surface is exempt
(80082858). A travelling body and a trail follower keep their authored motion. `input/reversed` (fe d9, 800b2354) turns every pad
heading by half a turn. `actor.control` (fe b6) hands the pad and the follow
camera to another actor and moves flags0 0x4000; party selectors still resolve
to the party slots' actors. flags0 bits 0x100/0x200/0x400 are the movement
classes the walkmesh tests, so f8 on 0x200/0x400 binds the body's class to the
live flag (`entities/<n>/movement_class`). The other reader of 0x400 is the
contact-shadow pass (800764bc), which draws an on-foot body's shadow quad at a
quarter size in Gear-graphics fields (800768ec); converted fields do not show
actor shadows yet, so there is nothing to scale.
`presentation/camera/follow/track_height` is fe 25's byte (800b21cd, zero on
field entry): while the camera layer stops the follow target and the byte is
zero, the target keeps the ground height the followed body had when it was
first stopped; a nonzero byte follows the lifted body height. Every field now
starts in the retail holding mode. The latch (800adba8) is touched only by
80072a38, which runs in the follow camera modes 0 and 2 (80073230) and is reset
on field entry. `tests/validate_follow_height.tscn --assets-root=<install>
--field=<n> --entry=<n> [--world=<save>] [--capture=<png>]` measures the mode
on an installed field: it places the body on every walk triangle, finds where
the camera layer stops the target and compares the held and the tracked target
over every pair of stopped neighbours. `advanced_deathblows` is bit 0x4000 of
[8005a39c]+22b6, set by fe d1: it is saved campaign state on `XenoWorld`, read
by the Result rules for the seventh AP point and the later deathblow unlocks,
and no longer baked into the installed battle rules. fe ae (80096af4, the Gear
launch of fields 496-500 and 503) writes `input/boost/enabled`, `/animation`,
`/ticks` and clears `/counter` (800b2344/2346/2340/2342). Those bodies are
sprite Gears (5c), and installed field Gear banks now carry animation 4 as
`locomotion.launches`: takeoff frames, upward velocity (a1), gravity (a3), and
the forward speed of a0/a5 per 30 Hz frame relative to the bank's walk speed.
While enabled, the pad controller of `actor.update` (8009f848) launches instead
of jumping: a press with the counter at zero and a surface that allows the
body's class (80081f5c) restarts the animation, also in mid-air, where the
cleared velocity first falls under the launch gravity through the takeoff
frames; the counter reloads and drops by one each frame. A held direction moves
the body at the animation's own speed. Gear 6's animation 4 steps past its
drawings, so that bank installs without a launch and launching it is an
explicit runtime error. `tests/validate_gear_launch.py disc1.bin
--installation=<install> [--field=496] [--capture-prefix=<path>]` converts the
field unmodified with its Gear bank, enters it mounted and checks the
registers, the launch, the ignored early press, the mid-air restart, the
landing and the launch step against the walk step (with captures on an
isolated display). The fe ae palette pass (80078c5c, OR 0c63 over the CLUT
rows at y 480) is not converted.

Dialogue messages and box styles are typed data. Reopening a prepared layout
reuses its native controls and shaped pages; choice navigation does not modify
the authored text. Xeno binds the retail choice wrapping and selected-row tint.
`tests/validate_dialogue_timing.py disc1.bin` executes the owned retail timeout,
confirmation and control-03 routines as an offline oracle. Control 03 pauses
for confirmation without clearing the page. Other unbound message controls
remain explicit compilation failures pending their typed implementation.

`tests/native_campaign.tscn` follows the prologue, opening battle, painting room,
stairs and house exit into Lahan. `tests/native_worldmap.tscn` exercises the original
village boundary, world-map movement and town return. Both verify authoritative
campaign and character identities across actual scene changes.

### World map

The world-map program is private FAT file 37 (loaded at 0x8006faf0). `asset_pipeline/worldmap_package.py`
reads its tables and the eleven-file map sets of directory 0x24 into a typed package per story map
(`worldmap.<0..8>.package` and `worldmap.<n>.cells`): entry points, the four exit groups with their kinds,
names, split shape, both terrain types and the encounter region of each of the 65,536 cells, the split
half-planes (0x8009b464/0x8009b364), the passability rows per travel mode (0x8009bac8) and the sixteen
encounter regions with their formation records and weight rows. The nine maps are selected by story
progress 24, 54, 135, 149, 186, 198, 204 and 237 (0x80071b9c). Metadata sections whose reader is not
established (+0x0c, +0x14, +0x18, +0x20, +0x24, +0x28), progress-keyed exits and unknown terrain bits are
refused. The playable scene is still installed for configurations 0 and 1 only and still runs as field
1024 on foot; it takes its materials, exits and names from the package.

`XenoWorld.WorldMap` (`WorldMapTravelState`) names the campaign cells that field scripts share with the map:
the saved Yggdrasil position and heading (+182c..+1832), the travel flags (+1834: Yggdrasil type, 0x2000
arrive at the saved position, 0x4000 aboard), the Thames (+1844..+184a) and the second drifting object
(+184c..+1856). The converter lowers fe b9..bc and fe d5..d7 to those `world_map/...` paths. Saves write
them as `world_map`; older `script_registers`/`marker_registers` arrays are still read.

`WorldMapEncounters` ports the map's step timer (80075228, 8007528c: one step per frame in which the party
moved, one encounter per 0x180 steps on foot and 0x300 aboard), the map loop's start check
(80071774..80071858) and the weighted selection (80075e7c) over the campaign's retail seed (8003fa38). The
scene's `worldmap.step` command runs it after the party update; `worldmap.encounter` then launches
`battle.play` with the region as the formation source (`0x800 + configuration*16 + region`) and
`worldmap.returned` restarts the fade gate. Retail has no story gate before any of this: the opening map
selects formations 0, 1 and 2 of region 0 around Lahan with equal weight. Battles install through the
normal encounter importer. A map is armed only when every formation it can select on foot is installed;
the event program lists the installed and the missing ones (`worldmap_encounters`). On the opening map the
two formations of enemy set 0x28 still fail in the battle-effect compiler (indexed operation 0xe7 and
target attachment 0xc8), so both installed maps are currently unarmed and draw nothing.

```sh
.venv/bin/python tests/validate_worldmap_package.py disc1.bin
.venv/bin/python tests/validate_worldmap_encounters.py disc1.bin --export-cases=.cache/worldmap/cases.json
godot-dotnet --headless --path . res://tests/worldmap_contracts.tscn -- --cases=.cache/worldmap/cases.json --assets=<installed assets.json>
```

The first compares every cell, entry and exit of all nine installed packages with ports of the retail
lookups (80093e8c, 80093f18, 80093660, 80094028, 80094060, 80073448, 80094238). The second runs the retail
timer, selection, start check and lookups in the offline MIPS sandbox over the real map files and prints
seeds whose first encounter picks each Lahan formation; the third replays the exported retail results
through the C# package and owner. `validate_worldmap_encounter.tscn -- --installation=<root>
--assets=<map manifest> --seed=<n> --step=<n> --formation=<n>` then leaves Lahan through its boundary, walks
the map with held direction input until that battle starts, escapes through the battle menu and resumes
the same map; it arms the map itself and reports `production_armed`.

`tests/native_saves.tscn` uses the original save invocations in Lahan
(actor 15) and Mountain Path (actor 60). `tests/validate_campaign_saves.py`
converts the selected original field and runs that same native qualifier.
Save format `xeno-json-v2` contains explicit character records, ordered inventory,
the persistent source word bank and a checkpoint; the JSON payload has a checksum.
Checkpoint facing and camera sector retain fractional values. No event graph or
independent live-state snapshot is serialized. The former Variant format is read only at the save boundary: its roster and
scalar references resolve to newly restored typed owners, and missing pre-versioned
equipment fields use original installed defaults. The native checks accept `--event=<asset>=<local catalog>` and, for matching
regenerated resources, `--assets=<local asset-record file>`; all disc material and
run output stay private and ignored.

## Installation

Launch `godot-dotnet --path .`. With no valid installation, the first-run screen asks
for Disc1 and Disc2 BIN/CUE images. The installer validates the disc identities,
converts the original movies, title graphics, the five intro/Lahan environments
(fields4,2,14,13,1,10,11,17) and the original field sprite banks. It compiles the title controller
and the introductory text field, and archives all positive FAT resources from
both discs.
Movie entries preserve raw2352-byte XA sectors. The local US builds contain
3,728 Disc1 resources and 3,723 Disc2 resources. Installed content subsequently
loads without the source images.

The worker publishes a complete `content/<generation>/` before atomically
replacing the root manifest. A failed/rejected installation keeps the previous
manifest and content. Original data, manifests, archives and captures stay local
and ignored. The default first-run destination is `user://xenogears/`; developers
can also use the ignored `assets/local/xenogears/` installation.
Asset roots denote directories. The loader accepts a path with or without its
trailing slash and preserves Godot `res://`/`user://` roots.

Development requirements are Python3.11+, the packages in `requirements.txt`, FFmpeg/ffprobe, Godot4.7.2 .NET, .NET10.0.403 and
the native shared engine build. A packaged build must ship the installer scripts
and Python/FFmpeg dependencies beside the executable (or provision them during
application installation). Audio conversion uses the pinned shared native engine
library and a headless Godot .NET installation scene; it does not build a separate
Xeno DSP library. The first-run UI passes its Godot executable to the worker;
for standalone Python imports set `GODOT_BIN` if `godot-dotnet` is not on PATH.
The first-run worker prefers `.venv/bin/python` (or `.venv/Scripts/python.exe`).
This repository is a working development installer,
not a claim that a self-contained distributable has been packaged.

```sh
git submodule update --init --recursive
python3 -m venv .venv
.venv/bin/python -m pip install -r requirements.txt
.venv/bin/python import_assets.py /path/to/disc1.bin --disc2 /path/to/disc2.bin
python3 -m SCons -C addons/wol_engine game_root=../.. platform=linux target=template_release arch=x86_64 precision=single -j4
dotnet build
godot-dotnet --headless --editor --import --path . --quit
godot-dotnet --path .
```

## Enhanced 2D art and text

The shared graphics settings have two independent switches, each with a 2x, 4x
or 8x factor:

- **Enhanced 2D art** (default on, 2x) enlarges character sprites, dialogue
  portraits, title/menu images and battle/shop interface tiles with the
  engine's crisp Scale2x-family filter (AdvMAME2x/4x/8x). No new colours are
  introduced.
- **Enhanced text** (default on, 4x) renders the original dialogue font and the
  pre-rendered battle/shop labels (`*.names.*` textures) at the higher
  resolution with anti-aliased edges: glyph coverage is interpolated and
  thresholded, so diagonals and corners become smooth while one-pixel strokes
  keep their weight and labels keep their exact ink and outline colours.

Either can be switched off for original pixels without affecting the other.
Enlargement happens in memory when assets load and never modifies installed
files. Draw sizes, glyph advances and sprite foot anchors stay in original
pixels; only the sampled texture gains resolution. Higher-resolution
content-pack sprites bypass the filter. A changed setting applies to title
images immediately and to field, battle and shop art at the next field load.
Earlier `xeno/enhance_sprites` preferences migrate to `graphics/enhance_sprites`.

The synthetic check needs no original sprite content:

```sh
godot-dotnet --headless --path . res://tests/validate_sprite_enhancement.tscn
```

## Shared frame interpolation

The shared graphics dialog includes **Frame interpolation**. Source events keep
their authored tick rate; rendering samples the movement, camera transforms and
existing skeletal poses between source samples. Original sprite drawings remain
unchanged. At 30 Hz source and 120 Hz output, source anchors occupy frames
1, 5, 9, with three intermediate frames per interval; 240 Hz adds seven.
Explicitly timed anchors can instead occupy frames 1, 4, 8. Each anchor is sampled
exactly, and rotations follow the shortest arc. Cuts and teleports do not sweep
through intermediate positions.

`SceneManager` owns the shared sampler. Producers restore authoritative poses
before simulation and capture completed source poses afterward. Imported fields
and painted-frame characters consume this same sampler; collision roots and
source event state remain authoritative. Same-tick presentation revisions update
the endpoint without restarting its interpolation. Visual sampling buffers one
source interval, rather than predicting future movement. If rendering falls
below the source rate, it catches up to the newest pose instead of accumulating
an unbounded queue. Display rates remain restricted to monitor-supported modes.

Run `scripts/interpolation_contracts.tscn` from the independent engine project for
exact-anchor checks at 30/60/120/240 FPS, explicit frames 1/4/8, shortest-path rig
rotation, unchanged source transforms and bounded steady-state allocation. The
Xeno frontend check verifies the setting and preference round trip; the rendered
opening check exercises the battle, painting camera and transition to Lahan.

## Translated title events

The compiler preserves original instruction offsets and waits. The native title
owner uses the installed raster and menu artwork. Field-camera response,
panorama placement, empty title roster and field pause bookkeeping do not create
live 3D field state in the title scene. Source nodes and variable stores remain
ordered. The original black backdrop is already part of the raster presentation.

New Game hands off to field 4, then the field 2 nightmare, scripted Gear battle,
painting room, stairs and house exit. It does not replay the title attract movie.
Every AMV request shares the persisted Eldridge/Stars rotation. The added Stars
video and Settings entry are explicit consumer changes.

## Verification

Build matching engine and game code before qualifying regenerated catalogs.
Do not rebuild managed or native outputs while an Xeno-owned Godot process is
running. Logic checks run headlessly; rendering checks use an isolated display.

```sh
python3 -m unittest discover -s tests -p 'test_*.py'
dotnet build --no-restore
dotnet run --project addons/wol_engine/tests/domain/DomainContracts.csproj
.venv/bin/python tests/validate_campaign_saves.py --field=5
.venv/bin/python tests/validate_campaign_saves.py --field=15
.venv/bin/python tests/validate_campaign_saves.py --field=5 --legacy
.venv/bin/python tests/validate_campaign_saves.py --field=5 --legacy-equipment
```

The save driver accepts `--field-assets=<manifest>` for freshly exported sprites
and `--assets-root=<installation>`. The save-point qualifier checks actual slot
and Continue buttons, atomic writes, slot bounds, damaged checksums, malformed
locations and modern equipped records, legacy equipment defaults, restoration of
resources and fractional pose/camera angles, and cancellation of save UI.

`tests/validate_clocks.tscn` runs original title and Gear programs through the
application clock at 30/60/120/240 callbacks per second and verifies paused clocks.
`tests/validate_opening.tscn` starts through the real New Game menu and checks
nightmare citizens, Gear facing, dialogue framing, painting, stairs and Lahan.
The original-well check covers rewards, exhausted dialogue, obstacles and jump
behavior at all four callback rates. Lahan side-room checks cover stairs,
allowance persistence and all RPS outcomes. Mountain checks cover bird seed and
interior routes. `validate_mountain.tscn -- --assets-root=<installation> --traverse`
walks the source ascent, completes natural encounters through command input and
rewards, and follows Citan's dinner and music-box events to progress 15.
`--descent` continues that same campaign through Citan's southern boundary,
the mountain lookout and the physical return toward burning Lahan. These checks
must pass against a matching production installation; isolated initialization
checks do not establish a complete route.

`validate_blackmoon_forest.tscn -- --world=<earned forest arrival> --assets=<manifest>
--traverse --world-out=<morning campaign>` follows the entrance, the Hobs encounter,
rolling tree, Elly rescue battle, camp and morning handoff. Supply the campaign
written by the mountain qualifier's `--forest-world-out` option and matching
installed assets. The driver uses normal movement and battle input. It steps aside
for the rolling tree and preserves earned resources and canonical roster records.
Steep faces (0x400000) refuse a walking step and slide a standing body down, so the
driver holds the direction of the higher ground and jumps again on each landing;
the Dazil driver routes over level ground and crosses a sliding face only where no
level route exists.
`--camp-world-out=<path>` retains the earned camp entry for focused checks;
`--field=25` resumes that entry. The morning campaign can be checked with
`--field=23 --entry=1`. Run these rendered checks on an isolated display.
Add `--story --flashback-only` from the morning entry to continue through the
original pursuit (27), landing (28), Vierge scene (24), movie and return to
forest control at progress 32. `--flashback-world-out=<path>` and
`--rankar-world-out=<path>` retain earned field handoffs for focused checks.
Omit `--flashback-only` to continue through Rankar, the live on-foot → Gear
transformation, the original post-battle scene (26), Citan’s reunion and the
physical exit to world-map entry 5 at progress 37. This requires field24’s
normal encounter packages as well as battle24/15: random encounters remain
active during the walk out. `--battle-capture-prefix=<path>` captures both
command menus. The exit qualifier requires a won Rankar battle, actual command
input in both forms and the original Fei/Citan roster records. The flashback
qualifier alone does not establish completion of Rankar or the exit.

Native scene checks accept `--event=<logical asset>=<local catalog>` and most also
accept repeated `--assets=<manifest>` supplements. Existing installations may
contain older converters' catalogs. Export matching private catalogs and assets
before running these checks. Generated outputs, original assets and saves belong
under ignored local cache paths.

`validate_aveh.tscn -- --world=<earned forest exit> --assets=<Dazil manifest>
--story` walks from the world map into Dazil, visits the item and equipment
merchants, selects the ninth equipment row, completes the Ethos repair
conversation, returns through the original town scene and views the excavation
site. It checks campaign and character identity throughout. `--stock-up` buys
eight Aquasol with earned gold through the original merchant interface;
`--supplies=10` buys ten instead.
`--resume-town --desert` continues from that earned town save: rent the buggy,
retain Citan in the inactive roster, leave by the western gate and walk the
original world-map boundary into the desert at story progress 39. `--capture`
and `--world-out` retain local evidence and the earned continuation.

`validate_desert.tscn -- --world=<earned solo Fei desert arrival>
--battles=4 --assets=<manifest> --world-out=<save> --capture=<image>` walks the
native field and fights natural encounters using real attack and Item inputs.
It verifies each Aquasol consumption restores HP on the canonical Fei record,
and every victory returns to the retained field. Captures include the Item list
and healing effects. Supply the earned purchase save for sustained combat;
the check neither refills resources nor forces formation selection. Its output
lists the formations actually fought. The production installer includes Dazil's
fields, shops and the four original desert formations. `--story` walks the original desert boundary into the flyover scene (49) and
verifies its return to field53 with the original story flags. Its captured views
cover the camera sequence; `--resume-flyover` replays that scene for visual checks
from an earned save. `--assets-root=<installation>` loads an entire fresh
installation for either qualifier. `--bikes --run` continues through the flyover
and the original bike sequence (50), stopping at the ambush (54). Run is the
ordinary cancel-button movement input. `--ambush --run` also plays the original
formation0 Gear encounter and checks its handoff to Grahf's field55.
`--resume-ambush` starts from that earned ambush arrival for focused battle checks.
The qualifier uses actual battle inputs, consumes fuel and retains the canonical
Fei/Citan records; Citan's original party-frame mask excludes him from this fight.
The production installer includes fields50/54/55, the ambush and Wyrm encounters.
`--grahf --run` continues through the original Grahf scene, movie11 and Wyrm
formation1, returning through54 to the scene63 handoff at progress42.
`--resume-grahf` starts from the earned post-ambush save. It selects Guided Shot
through the actual Ether list and targeting cursor and checks each two-EP
transaction against the canonical pilot. `--expect-defeat` instead uses physical
attacks to exercise Weltall's death drawing and the original title return.
`--chi` on a normal desert run uses Raijin once, then attacks and healing Items;
its list and target cursor are shared with Gear Ether and Items. The remaining
Aveh/Nisan route is under development.

`tests/validate_texture_strips.py --disc=<owned disc> --executable=<owned US EXE>`
executes the original strip constructor, velocity handler and GPU copies. It
compares the converted flyover atlas, including padded regions, with those
copies and checks the original fog minimum-span rule. The shared-renderer surface
check validates signed accumulation, wrapping, independent strips, imported
mipmaps and untouched pixels on an isolated display. Native fog spans below 100
source units retain their preceding range while their color still updates.

Three further field instructions change pictures the scripts do not own as
actors. `fe d4` (US80086fd0) draws 33 screen sprites from the shared field page:
the installer crops the 16x16 pointer and the 8x8 marker into a hidden
`field.sprites` screen drawing, and `screen.sprites`, `screen.sprite` and
`screen.sprite.color` drive `XenoScreenSprites`. A sprite is shown only for the
source tick whose script drew it, as the original links it into one frame's
ordering table. `fe 77` (US8008a2e8) uploads a directory-4 TIM (file `0x7fb+N`)
over VRAM; the installer applies each upload to the decoded VRAM, saves every
field texture that changes, and the instruction becomes an ordinary
`textures.patch`. An upload to `(704,256)` is instead a whole 16-bit 320x224
screen picture: the installer saves it as `screen_pictures` and the instruction
becomes `screen.picture.load`. `fe 9d` and `fe 9c` (US8008f070/8008efa0) only
store a request that the frame loop serves after the frame (US800a5924), so
they become `screen.picture` and `XenoScreenPicture` steps once a tick after the
scripts: `in` fades the field out and adds the picture above the fade (B+F,
texels scaled by brightness/0x80) rising one `0x800000/N` step a frame, then
holds it on its two alternating primitive buffers; `out` draws the picture alone
for four frames in which the field does not tick, then fades the field in while
the picture falls. `fe a3` saves and restores the particle page under the
picture's last column, which has no consumer here. Field change mode 4
(US800a5c40) uses an uploaded picture as its outgoing frame; that transition is
not presented yet. `fe dd`
(US800871b0) captures palette rows and rewrites them scaled by `factor/32` per
5-bit channel (US80026f44; a non-zero colour never becomes transparent zero).
Each installed texture reads one palette row, so `palette_rows` in the field
document names the textures of each faded row and `XenoPaletteFades` applies
the same per-colour function to their decoded pixels, including textures a
palette upload replaced. A capture's rows that the script never scales upload
uninitialised heap in retail; they are left unchanged.

The shared scene composes strip animations per drawn texture: every animation
that writes into one texture shares its pixels and the texture is uploaded once
a tick. `FieldScene.TextureStripFilter` maps those composed pixels before the
upload, which is how a palette fade scales a texture that also scrolls, and
`SetTextureStripSource` replaces the picture an animation scrolls, which the
installer provides as `texture_strip_sources` for each `e1` copy that covers a
strip's source rectangle. `fe 40` (US80092148) with a variable bank or strip
resolves among the installed animations and, as retail does, skips a strip the
bank does not have. A strip texture that a patch also replaces or draws into,
a copy over part of a strip source, and a strip source that crosses a 64-word
page (field 718) remain installation errors.

`e1` (US80091bbc) copies one VRAM rectangle over another and is a
`textures.patch`. Words whose flag bit is clear are variables: the converter
proves the values such a variable can hold (literal writes, bounded draws and
literal steps, kept to copies inside VRAM), installs one patch per value and
leaves the command a table that the bound values index; anything else stays an
error. A picture written through one rectangle is replaced whole. A picture
that several rectangles share holds the last copy to each, so its patches are
`texture_regions` - the pixels a rectangle can change and their mask - which
`XenoTextureRegions` draws into the live texture.

Some pictures depend on VRAM writes made while the field runs, so no installed
picture can hold them: copies whose rectangles read each other (field 321's
variable destinations), copies out of a draw buffer ((0,0) or (0,256), field
155's `e1 (0,0,320,256) -> (320,256)`), the mode-5 field change's old frame
(800a62a4 moves `(704,256,320,255)` to `(320,255)` after the new field loads;
fields 131-154 change into 155 so) and the `fe 67` texture movie. For such a
field the installer writes `vram.gz` - the field's 1024x512 words and, per
picture that reads a written word or palette entry, the word and texel every
pixel reads - and lists `document.vram` (pictures, every `e1` copy, the copies
that read a draw buffer, `old_frame`, movies). `XenoVramPictures` applies each
copy, frame and movie frame to its words in execution order and decodes the
pictures that read them again, as the GPU samples the page (4/8-bit through the
palette row with a zero colour transparent, 16-bit with a zero word
transparent). A draw-buffer copy first writes the displayed frame into the
buffer; a mode-5 change hands the captured old frame over before the new
field's first frame. A picture is composed for the old frame only when every
word it reads is unwritten in the installed VRAM (a blank picture).

`fe 67` (8008ee14) asks the movie loop (800a7c58, state 2) to decode an STR
range into a VRAM rectangle while the field keeps running. Its frames are
installed as 15-bit words (MDEC mode 0 at 801d46a0: no STP bit, so black is
transparent) with the field frame each becomes complete: reading starts at the
sector offset, the sector filter (801d6040) drops sectors before the first frame,
and the drive reads five sectors a field frame. The loop leaves after the last
frame and keeps it in VRAM. `fe cb` raises the stop request, `fe cc` waits for
state 0 and `fe 61` right after `fe 67` waits for the stream (800adb7c).
Operands read from variables (field 665, whose sectors are disc 2's stream) and
the XA audio mode bit 0x40 remain conversion errors.
`tests/validate_vram_pictures.py <owned disc> --output=<private dir>` installs
fields 321, 155 and 243 and compares every composed picture, read back from its
texture, with a simulation of the same VRAM writes, pixel for pixel, and checks
the movie's frame schedule, its waits and the stop request.

`fe 3d` / `fe 3e` (US8008aec8/8008afd8) index the light and colour matrices by
an unchecked row. Row 3 of `fe 3e` is light 0's green and blue words, so
`lighting.directional` accepts a colour that names some channels and keeps the
others from the last written colour (or the installed light); row 3 of `fe 3d`
is the light matrix's pad and translation, which nothing loads.

`tests/validate_texture_effects.py <owned disc> --output=<private dir>` installs
fields 305, 273, 655, 394, 542, 719 and 46, checks the sprite cells and each uploaded
replacement against the disc's VRAM, and runs the bound commands on an isolated
display: drawn sprites must reach the screen for exactly their tick, and every
scaled picture must equal the texture decoded from the scaled palette row byte
for byte, also after a second capture and after an upload. Field 542's two
variable copies must leave the shared texture equal to the same copies made on
the VRAM words, also when only one rectangle is copied again. Field 719's
scrolled, faded and re-sourced pictures and field 46's pictures shared by two
animations, with a variable `fe 40` bank, must equal the texture decoded from
VRAM words scrolled, copied and scaled the same way. A partial light colour
must keep the stored channels and change the rendered field. The screen picture's
brightness and frozen frames must follow a transcription of the retail loops
frame by frame, and the held, lone and leaving frames must equal the installed
picture added to the faded field.

Installed Gear libraries have distinct field/formation resource identities.
This prevents Rankar's model and animation definitions from replacing the
opening battle's resources. The production installation check verifies each
battle's rig ownership and referenced drawing clips.

The shared-engine legacy property-bag executors and their displaced drivers have
been removed. Native combat uses the canonical roster and the WOL command engine.
The installer publishes immutable audiovisual dependency indexes; battle loading
binds the active party's drawings and required children and observers. Original
sprite banks are decoded once per bank in a scene, with independent actor clocks.
Installed JSON is parsed from UTF-8 bytes without intermediate text copies.

The owned-disc physical oracle checks 5,457 on-foot/mounted cases and 670,411
assertions against the retail routines, including Weltall's seven records,
component power, pilot-only modifiers, Gear armor and resistance, post-hit
handling, and source RNG; measured physical commands allocate zero bytes.
`validate_native_encounters.py` also prepares the original field-2/formation-2
Gear encounter, imports its five enemy decisions and separate formation sides,
and executes all seven Weltall records through WOL's exact playback receipts.
This domain check does not qualify Gear player controls or audiovisual playback.
Retail 80094230 sends every mounted attacker to the Gear driver (8009c198), whose
kind table at 800c34dc is not the on-foot table. The native rules follow it: the
Gear hit roll (8009d3a0: thresholds 85, -60 for an attacker carrying Gear
condition 10h, +30 for such a recipient, guard grazes below 95), the 4x-3x
formula with its own variance and graze division (8009cbc4), Ether amplified by
Gear byte 9eh over 4, the weapon rider, the post routine (8009c6e8) and the Gear
condition timers (80099cf0). Kind 1 is the Gear status handler (8009dbfc), kind
4 repair, kinds 6/7 fuel loss/restore. A party Gear's part bonuses are folded
when read, as the battle initializer 80097d5c folds them (armour 70h+40h, Ether
defence 72h+42h, 9ch+4ch, 9fh+4dh, 9eh+54h, power scale 74h+56h); no encounter
copy of the Gear record exists. `validate_physical_damage.py --owned-disc`
runs more than 3,200 `gear_driver_*` cases against those routines with the
Calamity encounter's own combatants, including seeds placed on each side of every
roll threshold. Mounted enemies' records are installed separately
(`enemy_gear_attacks`) because the same kind byte means something else on foot.

Party Gears keep an attack level for the encounter (retail entity +148h). Each
calculated basic attack raises it up to a ceiling (+149h) that the initializer
derives from the pilot's learned Gear Deathblow word: bits 1c00h, 380h and 70h
allow levels 1, 2 and 3. The attack page (80083948) takes the three strength
inputs: the first queues basic record 0..2; if the level latched at turn start
(800d2c34) is at least that strength, tier `strength` opens and a second input
queues Deathblow record `3 + 3*(first-1) + (second-1)` when its learned bit is
set. Each record spends its own fuel word (+24h). A tier-N Deathblow leaves the
level at latch-N (8009c4b4). Cancel after the first input, an unopened tier or a
tier with nothing learned ends the turn. Charge (80082d84) sets the guard flag
and restores 30 fuel plus 20 per attack level. A mounted turn's setup with an
empty tank ends the Booster (8007ff14 -> 8009a5ec: Gear +80h and pilot +84h bit
8000h; `tests/validate_gear_command_panel.py`). Mode 4 (the level above 3, its
records 12..14), Booster and the special-option page are not converted; a
Deathblow whose drawing does not convert is installed as unavailable.
`tests/validate_gear_combat.py disc1.bin` runs the retail initializer, turn
snapshot, attack page, level update and Charge offline over 3,136 input
sequences and compares the native encounter step by step.

Enemy word-to-command conversion shifts before narrowing to an 8-bit field, so
target masks retain their high byte; word unions preserve aliased operands.

Battle audio conversion preloads the common bank1 instruments selected by
in-sequence FC/7C commands. Gear/event sounds also load bank2; on-foot sounds
use their original fragment in that SPU region. Checking only a sequence's
initial bank0 header allowed the retail driver's fallback to substitute UI tones.
The offline adapter now checks the actual bank selected by each active voice and
rejects fallback; conversion provenance records the sample banks used.

World-space Gear strip records now lower to WOL's prepared `RigRibbon` renderer.
The converter distinguishes the 28-byte start record from the 6-byte stop record;
stopping emission leaves existing strips to finish fading. The renderer retains
bounded native geometry buffers, samples every battle actor tick, ages colour on
the separate Gear pose clock and preserves six-fractional-bit colour increments. It adds no gameplay worker,
state snapshot or per-frame event graph. `validate_gear_ribbons.py disc1.bin`
checks 54 cases against the owned retail handler, including two actual Weltall
records, plus zero/one/two-iteration colour-aging cases. Shared rendered checks exercise dynamic vertex uploads, pause, bounded
history, expiration, fixed-point colours and zero managed allocation; the Xeno
binding check repeats source-clock start/stop after releasing its JSON.
The compact TMD mesh decoder feeds the existing field-model geometry format and
texture decoder. `validate_gear_effect_meshes.py disc1.bin --export=<private-dir>`
checks the original object-pointer and primitive-size routines and exports the
first four-triangle effect with four nonblank original texture regions. The
`validate_effect_geometry.tscn` rendering check accepts that fixture through
`--geometry=<private-dir>/model.json --image=<private-dir>/render.png`; it verifies
visible textured geometry through WOL's ordinary field renderer. The fixture's
model-unit scale and camera are test inputs, not recovered attack placement.

`tests/validate_gear_playback.py disc1.bin --export=.cache/gear-playback`
exports the original burning-Lahan arena, six Gear models and Weltall's three
basic attacks. Run `res://tests/validate_gear_playback.tscn` on an isolated display
with `-- --fixture=.cache/gear-playback`. The check binds and releases the source
JSON, executes each original attack and waits for its exact completion and effect
retirement. The medium attack must visibly activate its original mode-15 model;
unused model effects start hidden. Motion controllers retain their actual fixed
sixteen local registers, including after an invocation is lowered to motion data.

Gear camera tracks (OP65/66/67) and scripted bone tracks (OP1D) step once per 30 Hz
bone step, like the poses: retail 800a9a50 takes one step per two vertical blanks and
hands the same count to the Gear updates and the camera update 800b026c. `camera.bind`
and `camera.channel` carry the length in presentation ticks, the ticks per step
(`period`) and the wait tag (`group`); an approach closes 1/duration of the remaining
distance per step. OP69 is `camera.wait` with `frame_group`/`period`: it returns on
the first camera step after no track of that tag is still moving, which for an
approach depends on live positions. OP1D lowers to `rig.track` (rotation or
translation of one non-root bone; linear, approach or accelerate), which overrides
the playing clip on that node until the rig's next animation or stop. Root, scale,
persistent-group (FF) and aim tracks are rejected.
`python tests/validate_gear_tracks.py disc1.bin` runs 716 bone-track and 28
camera-track cases and the step clock against the retail handlers;
`res://tests/gear_presentation_contracts.tscn` checks the engine against the same
integer models on the 60 Hz battle clock, including Clawknight's spinning claw
(action 39) and the wait lengths. `python tests/validate_gear_sound_banks.py disc1.bin`
renders the sounds of attack banks 5, 173, 194 and 198 through the original driver.

This focused check supplies a successful-hit presentation context and suppresses
combat damage-display dispatch. It does not qualify player controls, fuel use,
calculated damage, complete encounters or pixel-identical PlayStation blending.
The installed player-controlled field-2/formation-2 encounter now uses the same
input, turn, action queue, target selection, drawing selection, results and field
handoff as on-foot encounters. Input choices bind AP/fuel costs and animation
records per participant. A mixed encounter does not select a global combat mode.
Rebuild installed assets after changing these import schemas.

For complete Gear and mixed-form scene checks, first build the .NET project and
export local fixtures from the owned disc:

```sh
python tests/validate_native_encounters.py disc1.bin --export=.cache/native-encounters.json
dotnet run --project tests/domain/XenoDomainContracts.csproj -- --encounters=.cache/native-encounters.json
python tests/validate_gear_encounter.py disc1.bin --export=.cache/gear-encounter
python tests/validate_mixed_encounter.py disc1.bin --encounters=.cache/native-encounters.json --export=.cache/mixed-encounter
```

Run `res://tests/validate_gear_encounter.tscn` on an isolated virtual display with
`-- --assets=.cache/gear-encounter/assets.json`. Run the same scene with
`-- --mixed --assets=.cache/mixed-encounter/assets.json` for the mixed fixture.
An optional `--capture=.cache/mixed-encounter/scene.png` records its command menu.
`validate_gear_encounter.py --field=64 --battle=1 --party=3 --export=<folder>`
installs another Gear formation for a declared mounted party; run the scene with
`--battle=64.1 --pilot=3`. Its entry event forms that party with the field's own
party operations before mounting the slots, so the battle sees Bart alone in
Brigandier (or `--field=84 --battle=1 --party=2`, Citan alone in Heimdal). Both
scene hosts accept `--assets-root=<installation>` for the owned field assets.
The mixed arrangement is an authored regression fixture using imported combatants
and original drawing programs, not a recovered retail story battle. It exercises
mounted Fei, on-foot Citan, an on-foot enemy and a Gear enemy, including all four
cross-form attack directions, canonical resources, original reactions, death,
results and return to the retained field. The player defends while both enemies
exercise their targets, then wins using actual attack inputs. No damage, victory
or playback completion is injected by the scene check.

The remaining work includes the other Item audiovisual families, the complete
combat HUD and main menu, and the cave’s Sand Sensor route and subsequent Aveh/Nisan sections.
The continuous mountain check reaches the burning-village entrance;
`--burning-story` continues through its original battles, aftermath and exile.
The earned forest campaign then supplies the entrance/camp and morning/exit
qualifiers described above. Rankar’s script pauses the shared combat loop,
changes the same Fei record from on-foot to mounted and resumes command input;
its original AI and event variables drive the transformation. No partial
initializer, combat-only test or save-point test qualifies a complete area.

The transport qualifier follows the earned Wyrm exit through the original
flyover (63 → 56), dream movies and Citan’s rest conversation (56 → 515),
the first Emperor/Citan scene (515 → 56), then the wake-up and two observer
passes into Bart’s attack (56 → 63 → 63 → 287). The first attack pass returns
to the captive cabin, the alarm reaches the surfacing cruiser (280), and the
pirate scene (278) temporarily places mounted Bart beside on-foot Citan. The
second bridge pass leads to the cell escape (60), deck (58) and hold (57),
then their original exit into field 59. The sinking cruiser leads through departure (61),
the player-controlled Gear duel (62), the fall (72) and the landing conversation (281),
ending at the Gear exploration entrance (64). These are separate chronological visits
to reused resources. The qualifier retains the same campaign and canonical
roster records and never sets story variables to bypass a scene.

Run `res://tests/validate_transport.tscn` on an isolated display with
`--assets-root=.cache/transport-production --world=<earned-world>` and optional
`--world-out=<next-world>` / `--capture=<image>`. Use no stage flag for the first
flyover, then `--dream`, `--cain`, `--observer`, `--attack`, `--surface`,
`--desert`, `--second-attack`, `--cell`, `--deck`, `--hold`, `--escape`,
`--launch`, `--duel`, `--cave-fall`, `--cave-landing`, `--cave-entrance`
`--cave-passage`, `--cave-chamber` and `--cave-shelter` in that order.
Each stage consumes the previous stage’s earned output. Deck and hold checks
walk through shared walkmesh edges, jump between the original deck layers,
interact and fight using normal player command input, including healing items.
The escape check avoids the source’s slipping surfaces. The duel requires an actual
victory before progress45 and captures both Gears with the ordinary command camera.
The fall/landing require the same Fei and Bart roster records and the packed Gear
field drawing mode; saves retain that drawing mode. Bart rejoins during field64;
the entrance check completes Fei and Bart’s original cooperative boulder scene,
including their native Gear pose9 and the original saved clearance bit. The two
exploration checks walk original exits64→67→65, finish natural encounters
and require input for both mounted pilots. Formation1 retains its Gear plus four
on-foot enemies. The excavation hub checks both terminal options and Bart’s
observation at their original story phase, then follows65→66→71. The approach
checks Bart’s discovery, follower movement and both pilots dismounting before
the shelter entrance. `--cave-pose-check` defends until a native Gear enemy
queues pose27, then resumes normal attack input and requires battle completion.
Queued poses bind their source argument word independently of attack animations.

The transport and cave checks plan their movement with `tests/RouteNavigator.cs`.
The installed sliding surfaces (`slide_speed`) are ground the controlled body can
neither stand on nor walk up, so the planner joins level ground by ordinary walking
and treats every climb, drop or slide as one held direction, optionally with a jump
press and the run button. Each such maneuver is predicted with the shared engine's
own surface rules, first when the field is planned and again from the body's actual
footing before the input is pressed, and the check only reads field state: it still
moves through normal direction, run and jump input. A climb counts only when the
body's own jump (`CharacterDefinitions[PlayerId].Jump`) carries it onto level ground
at or below the altitude the jump reached; it is never walked or carried up a
sliding face. `ROUTE_NAVIGATOR`, `ROUTE_LEVELS`, `ROUTE_MANEUVER_START` and
`ROUTE_MANEUVER_END` log the jump apex, the reachable level ground and every
predicted and actual landing, and each pass line counts `route_maneuvers`,
`route_jumps` and `slope_hops`. A slope hop is a jump that comes down on a sliding
face at or below its altitude and is followed at once by another jump from there.
The planner uses one only where no other route exists and reports it; a destination
that still cannot be reached fails with `ROUTE_UNREACHABLE` and the levels in reach.

Continue from the earned shelter entrance save with `res://tests/validate_cave_workshop.tscn`
on an isolated display and `--assets-root=<production-install> --world=<earned-71-world>`.
It runs Balthasar’s original legend and Sand Sensor briefing, reaches his Gear shop
through normal movement and dialogue, buys Fei’s G6 engine and MS6 armor with
the existing money and original trade-in prices, services both pilots through
keyboard input, also opens/closes the character-item shop with keyboard
input, then walks the original exit back to field66 entry3.
`--world-out=<return-world>` and `--capture=<shop-image>` retain local evidence.
The shop uses a native keyboard/controller screen with imported part names and
explanations; its layout is newly written and is not a reproduction of the original artwork.
Upgrades, inventory purchases/sales and HP/fuel servicing edit the existing roster
and inventory records. Old saves recover original part identities on the first shop visit.

Field menu instructions bind to typed field state. `fe 4f`/`fe 50` clear/set
`XenoFieldState.MenuDisabled` (800b21d0), the byte the original menu button tests
before it opens the main menu; `fe 53`/`fe 54` write it together with the compass
byte. The main menu itself is not implemented, so nothing reads the flag yet.
`fe 56 v` and `fe cf field entry` raise menu request 1, the party organisation
screen: the player exchanges one unlocked party member with one unlocked reserve
member (recruited and inside the party frame mask), cannot leave a slot empty, and
the same roster records move when the screen closes. `fe 56` also stores `v` in
variable 2 and `XenoFieldState.SavedEntry`; saves do not read that copy yet.
`fe 58 n` raises menu request 3, name entry for name slot `n` (0..10 characters,
11..30 Gears): nine glyphs for a character, ten for a Gear, never empty, starting
from the current name so an immediate End keeps the default. Entered names live
in `XenoWorld.Names` and in saves. Installed dialogue still prints its converted
names. Both screens are native keyboard/controller layouts, not reproductions of
the original artwork. Party actors bound when the field loaded keep their
sprites until the next field load.

The field compass is installed with each field (`compass-*.png` and the
`compass` geometry in the field document) and drawn by `FieldCompass` through
the shared `FieldScene.Compass` hook: the dial and its N/E/S/W glyphs follow the
field camera, the pointer turns toward the player's facing at the original rate,
and `fe 51`..`fe 54` show or hide it. Fields installed before this change have
no compass artwork and show none until they are reinstalled.

`tests/validate_field_menus.tscn -- --compass=<folder> [--capture=<folder>]`
runs these instructions through the real bindings, input and renderer on an
isolated display. `<folder>` holds `compass.json` and the four images written
by `FieldAssetImporter.export_compass`. `FieldMenuContracts` in the domain
contracts covers the exchange, lock, name-length and save rules without
retail content.

Continue with `validate_transport.tscn --cave-return` to walk66→65 entry2
and restore both mounted pilots with their purchased parts. `--cave-sensor`
uses normal movement and jump input to reach the Waterfall Grotto sensor,
requires its original “Disengaged!” acknowledgement and saved sensor bit,
then jumps down and follows the original exit65→66. `--sensor-retreat`
instead takes the lower exit65→67; `--cave-retrace` walks67 entry1→64.
`--cave-hall-sensor` climbs the Great Hall rock from entry1, disengages the
second sensor through its original dialogue, and returns64→67 with both
saved sensor bits set. The rock's first ledge stands 3.66 above the floor and a
Gear's jump reaches 2.59, so this climb needs one slope hop off the rock face;
the Waterfall Grotto sensor is reached by two running jumps (2.33 and 1.10).
Each check consumes the preceding earned `--world-out` and retains the canonical
roster and follower. Natural battles use ordinary player input, including Fei’s
Ether attack against the armored Gear. Later encounters use the original escape
command when his Gear needs repair; victories and escapes are counted separately.

Return from the earned Great Hall exit with `--sensors-passage`,
`--sensors-chamber` and `--sensors-shelter`, passing each output to the next
check. They require both sensor flags and walk back to Balthasar without
replaying the earlier terminal briefing. `validate_cave_workshop.tscn --open-barrier` then talks to Balthasar, runs the original Sand Barrier
opening, follows the return to his shelter and the Calamity warning, and
requires the original progress52/leave-shelter handoff. Run this mode on an
isolated display; `--capture` retains the barrier cutscene locally.
Field backgrounds use their own shared-engine environment; original depth fog
affects geometry without filling an empty cave background with the fog color.

Continue from the earned progress52 shelter exit with
`validate_transport.tscn --cave-generator`, then pass its output to
`--cave-power`. The checks walk66→69, take the original gondola to the main
power console, select “Turn on main power”, return across the gondola and
walk69→66. Both pilots dismount and board their own Gears through the original
scripts. The check requires the power acknowledgement, saved bit192.6, both
mounted pilots on return and the on-foot drawing while Fei uses the console.
The original event disables encounters during the on-foot trip and restores
them after boarding. Run `--cave-power --capture=...` on an isolated display
to inspect the powered console. The remaining cave and Calamity are unfinished.

`validate_transport.tscn --cave-calamity` continues from the earned lift save in
field70. The original script after battle15 only restores the field music, hides
the Calamity, sets bit192.11, returns the camera to the leader and re-enables
control and encounters; it opens no exit and moves nobody. The pit floor (0.17)
is ringed by sliding faces below the exit platform (3.55), so the check leaves as
the walkmesh allows a Gear to: a jump onto the 1.30 step east of the platform
(rise 1.13) and a second jump from it onto the platform (rise 2.27 against a
2.59 apex), then the original exit to field73.

Beyond main power, the cave continues 69 → 70 → 73 (the exit overlooking
Bledavik) → 293, with field 68 joining 64 and 65. The converter now lowers the
original positional-sound listener (fe 8a: Fei, camera eye or camera target) and
radius (fe 98), variable emitter volumes (fe 13/14), the saved Yggdrasil
position, heading and travel flags at `[8005a39c]+182c..1834` (fe ba/bc store,
fe b9/bb load; named `world_map` state, see below), a character's Gear query (fe c7) and opcode 49 script-data
tables, which are published once as read-only typed sequences. Fields without an
authored fe 98 keep the shared renderer's tuned ambience radius, which preserves Lahan's local
windmill. Opcode CA stores the original `ratan2` (8004b32c): it lowers to the
shared engine's table-driven `angle` effect, and the converter publishes the
owned executable's octant at `80057030` only for programs that use it.
Field 70 adds two point operations. fe 72 (800988b8) steps a 12-bit angle
toward a target by a fixed amount the shorter way round and stops on the target
(80073930); it lowers to ordinary wrapping integer effects on three typed
per-actor scratch registers, reading every operand before its destination,
which field 70 aliases to the current angle. fe 76 (80098738) stores the
distance between two operand points through the same Square0/SquareRoot0
routine (80099a04) as opcode 89 and reuses its lowering. Fields 68, 70 and 73
now convert completely and join the cave's installed fields and encounters
(`CAVE_FIELDS`); they are not yet route-qualified.

```sh
.venv/bin/python tests/validate_ratan2.py disc1.bin --export-cases=.cache/typed-rules/ratan2.json
dotnet run --project tests/domain/XenoDomainContracts.csproj -- --angle-cases=.cache/typed-rules/ratan2.json
.venv/bin/python tests/validate_angle_step.py disc1.bin --export-cases=.cache/typed-rules/angle-step.json
dotnet run --project tests/domain/XenoDomainContracts.csproj -- --angle-step-cases=.cache/typed-rules/angle-step.json
```

The oracle executes the retail routine for edge and random operands; the
contract replays every 16-bit case through the compiled field binding.

The Battling lobby's launch and result instructions lower to typed state; the minigame itself has
no native owner yet, so a launch stops the scene with an explicit error. fe bf (80087848) stores
six byte operands at 8005061c..80050621 and hands off to the Battling program (kernel module 4,
disc file 35 at 8006faf0, entry 80088e90) through the same snapshot-and-resume exit as a resumed
scripted battle; it lowers to the awaited `battling.play` command carrying `launch`, `rule`,
`player_gear`, `opponent_gear`, `rounds` and `level`, bound to `BattlingHandoffState`. fe c0
(80087800) copies the program's result byte 80050622 to a script variable and lowers to a copy
from `battling/result`. `BattlingRules.RoundResult` is the program's result classification
(80075060 with its HP-fraction helper 8008f4f4): 1..3 for a player-1 round win by remaining HP
and 0x81..0x88 for a loss.

```sh
.venv/bin/python tests/validate_battling_result.py disc1.bin --export-cases=.cache/typed-rules/battling-result.json
dotnet run --project tests/domain/XenoDomainContracts.csproj -- --battling-result-cases=.cache/typed-rules/battling-result.json
```

The oracle executes both retail routines on the original overlay for edge and random fighter
records; the contract replays them through the typed rule and reads the result register through
the compiled fe c0 effect.

The installer exports the Battling assets (`asset_pipeline/battling_export.py`) under
`battling/` of the installed content; the manifest names every file as `battling/<path>`.
`catalog.json` holds the 49 Gears (names, rule record, parameter block fields with a reader,
combo records, the 48 animation slots with their motion, blend length, rate byte and event lists,
the skeleton and the motion index) and the program's combo tree (80091178), animation types
(80091130) and projectile types (800910f4). Event records are typed by the walker 80074678:
hit or shot, sounds, effect, snap, hide part (record 4 sets the bit the drawer skips at 8008aa18)
and show part (record 5); their points are resolved to bone-space offsets as 80073b7c reads them.
Each `gear-NN/` holds `rig.gltf` (one node per bone, root scale = parameter +0x20 / 4096 as
800731f8 applies it, one animation per distinct motion with one key per retail frame), its
textures, `rig.environment.json` for the environment-mapped Gears 21 and 22, the icon, name plate
and portrait, and `motions.bin`: per motion, per frame, six little-endian s16 channels per bone
(rotation x, y, z, translation x, y, z). The rules read those integers; the glTF is
presentation. `arena/` holds the terrain cells, a gutter-padded tile atlas of common TIMs 17..20
and the terrain mesh built as the renderer 80072d18 draws it (corner table 80091934), the
backdrop texture and the sky colours of 80081ecc; `ui/` and `effects/` hold the font with glyph
table 80091230 and the other common TIMs with their VRAM positions.

```sh
.venv/bin/python tests/validate_battling_gears.py disc1.bin
.venv/bin/python tests/validate_battling_motion.py disc1.bin
.venv/bin/python tests/validate_battling_export.py disc1.bin --output .cache/battling-export --render .cache/battling-export-check
```

Five more field instructions lower to typed state and commands; none is route-qualified.
fe 6a (8008a604) stores the ordering-table boundary N at 800b21d4: the frame links only slots
N..0 and hangs the panorama on slot N, and the model renderer sorts by view depth / 16 (AVSZ
with ZSF3 0x155, shifted by the field's [80050100] = 2), so N is a far cull at (N + 1) / 4
world units. It lowers to `camera.depth_limit`, which sets the scene camera's far plane; the
clip-space panorama is unaffected and 4095 restores the camera's own far plane. Retail's
field entry (800705dc) stores N = 0x720 (80070984..80070990) before any script runs, so the
bindings start every converted disc field at slot 0x720 (456.25 world units); battles, the
world map and programs without a source field keep the camera's own far plane. fe b8 (80087de0) writes the battle-entry mode for random encounters (800b2355)
or scripted battles (800b2356); each launch copies its register to `battle_entry/selected`
and `BattleHandoff.Entry` carries it to the battle scene. The modes are documented on
`BattleEntryMode`, and "Battle entry and exit" below describes how they are presented. fe 0f (8008c938) lowers to `music.transpose`, a semitone ramp
on the shared audio owner's pitch-shift effect that composes with the tempo ramp. fe d5/d6/d7
read and store the Thames position and the second drifting map object at `[8005a39c]+1844..1856`
(named `world_map` state, saved).
fe d0 (8008764c) lowers to `roster.overwrite`: `XenoWorld.OverwriteCharacter` copies one
character record over another in place, once, and sets the +22b6 bits retail sets for
records 9 and 10 (`record_overwrites`, saved).

```sh
gamescope --backend headless -w 960 -h 672 -W 960 -H 672 -- addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64 --display-driver x11 --audio-driver Dummy --rendering-method gl_compatibility --path . res://tests/authored_register_contracts.tscn -- --capture=.cache/authored-depth-limit.png
```

The contract renders a near and a far box over a panorama and requires the authored
boundary to remove only the far box, then checks the entry registers through real battle
handoffs, the transposition against a tempo change, the marker registers and a complete
record overwrite through a save.

### Battle events around native combat

A formation with flag 0x20 keeps its event program (disc file 3087, interpreter 801e879c).
On the disc path `BattleEncounter.FromDisc` installs it from directory 32 file 0 (part 2e, messages
2e+1) and `BattleEncounter.AdvanceEvent` runs a call one actor slice per frame whenever the battle
loop handed it the frame: the opening (800712e4, before the first turn; camera mode 800c3e4c goes
from 2 to 1 afterwards unless the event ended the battle), the call sites as turn transitions in
`XenogearsCombatRules` (`OfferEvent`: 80071e14 when an enemy's turn played, before its turn end;
80072110 when a party member's turn played, before the hit enemies' programs; 80079db0 after each
of those programs) and battle end's closing run (80071548). Enemy AI opcode 70 (8007e7c0) only
writes the event variable. An event's end (OP37) finishes the battle at the main loop's check
(800713ac..800713cc) as a victory with end byte 1. `DiscBattleEventHost` implements the engine
routines (`IBattleEventHost`): the fader 800b39c0 as the subtractive screen colour effect (battle
start 800711a0 leaves it black; without an event 800711c8 reveals over 0x14 frames), the dialogue
routine 801e6ce8 on the engine presenter through the one text decoder, sprite animations with the
end-of-animation callback 801e93e8, the shake, music fades; the rest stop with their routine.
Battle code calls it before combat (800712e4), from the battle loop (80071e14, 80072110,
80079db0) and at battle end (80071548); each call runs whole actor passes until an OP22,
and returns at once while the halt byte (event state +0x800) is set. `BattleCinematicState`
owns that state: `CombatActive` is false while the event has the frame, `Halted` /
`HaltedByScript` are OP20 (801e746c), `ScriptedDefeat` is OP25 (801e775c) and
`EndRequested` is OP37 (801e74b8: 800d2fc4, the halt byte and the end byte 800c48ea = 1); OP21
(801e748c) only sets 800d2d50, which makes battle end return 1 (800715a0). A halted event ignores an enemy decision's request for
a slice, so decision OP70 (8007e7c0) only writes its variable. `BattleEncounter.AdvanceClosing`
is retail 800713d4..80071558: an escape returns 2 and a defeat 1 without the event; a
victory (0) or an OP25 defeat (3, end byte rewritten to 1) stores 0xff in variable 0, the
party's knock-out bits in variables 16..18, clears the halt and lets the event run to its
next OP22 before the result program. OP37 in that run cancels the awards (801e2624), and
result 3 awards nothing (801e2644). `BattleExit` is the byte 800594d0, which the field
publishes as script variable 0x46 (800a3148); `TitleLoop` writes it when a battle returns.
OP49's field return byte (8005942c) is `BattleReturnMode` on the returning field's
`BattleHandoffState.ReturnMode` and `TitleLoop.BattleReturnMode`; its presentation belongs
to the field return transition. OP48 plays one clip of a voice set (800b838c, table
800c35dc, directory 0x2d) from the `battle_voice` audio family. Gear actions that an event
starts (OP23/OP38) are separate `.event` variants without hit displays.

Event OP24 (801e7700) queues another formation: it stores its first operand's low byte plus
one at 8005947c and the second at 8005954c, the battle-entry mode; the entry mode is written
also when the formation byte is ff (nothing queued), so `BattleCinematicState.SelectedEntry`
keeps it and the battle's return hands it to `BattleEntryRegisters.Selected`. When the battle ends with
end byte 1, 0x21 or 0x40 (victory, an event's end or OP25 defeat, escape) the main loop selects
the battle mode again instead of the field while 8005947c is set (8001b75c..8001b7cc) and
leaves the battle-program music flag 800594f8 clear (8001b810..8001b828); the next battle
start takes the formation into 80059508 and clears the queue (80070fd4..8007104c). The event
compiler lowers it to `battle.chain`, which sets `BattleCinematicState.Chain`
(`ChainedBattle`); `TitleLoop` then replaces the finished battle scene with the queued
formation of the same field (`SceneChangeMode.ReplaceActive` keeps a resumed field suspended)
and only the last battle's result reaches the field. On disc 1 three closing routines use it:
event 46 (172..177:14 queue formation 13, entry 0), event 41 (79:5 and its copies queue 6,
entry 4) and event 2 (2:2 queues 0, entry 4). `validate_battle_events.tscn --chain=F:B`
requires the chain.

The desert duel 62:2 installs its event this way. `BattleAssetImporter.EVENTLESS` names
the halted events still installed without their program: 2:2 (its opening uses
OP42/OP43) and Calamity 70:15 (its closing scene plays Calamity's Gear action 22, whose
bone transform track, Gear opcode 1d, has no rig command). Scripted Gear actions carry the
auxiliary resource the routine's previous action left bound (`carry_event_banks`), which
Weltall's action 70 in that scene needs. On foot, OP3F (801e83c0 -> 801e9694) and OP3E (801e82dc -> 801e95e4)
store a point in the participant sprite's target registers and start its jump (animation 3)
or walk (animation 2); the routine waits until the end-of-animation callback 801e93e8 clears
the participant's busy byte. `link_event_sprite_travels` starts the installed drawing at the
point (`battle/movement_goal`) and waits for its `completed` register. The walk is a separate
event drawing (`event_travel`): its distance task stops it when the three-dimensional distance
is below 8 or grows (800bf7c8, 800bf73c) without a snap to the point, and its `cycles` register
counts the cycle callbacks drawing op 82 makes (800c1e5c), the first of which releases the
routine. OP45 (801e84a4) is still a link request: it needs an attack drawing played from the
event with the pending damage records cleared (80085388) and the target's damage type set
(800c4000 + slot), which no runtime playback outside a combat action provides. `BattleEventCompiler.link_requests`
lists the `compiler.*` sprite requests that still have no linker; a program holding one
does not install.

```sh
.venv/bin/python tests/validate_battle_events.py disc1.bin --entry=<entry.json>
gamescope --backend headless -w 960 -h 672 -W 960 -H 672 -- addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64 --display-driver x11 --audio-driver Dummy --rendering-method gl_compatibility --path . res://tests/validate_battle_events.tscn -- --assets-root=<install> --world=<earned launch world> --field=62 --battle=62:2 --capture-prefix=<path>
```

`validate_battle_events.tscn` enters the field whose script launches the battle (or, with
`--entry`, field 15 as host for a new campaign), confirms dialogues, commands the party with
pad input and requires the opening before combat, no event slice while a halted event is in
combat, the closing run with variable 0 = 0xff, the award policy and the field's result
variable. `BattleClosingContracts` in the domain project covers every exit, including the
OP25 defeat, without a scene.

`python tests/validate_field_gears.py disc1.bin --installation=... --field-assets=...`
checks boarding and dismounting with installed art, beginning both on foot and
already mounted. It requires distinct pilot/Gear drawings through repeated
exchanges and retains the same canonical records and resources. Its native
oracle executes the original dismount handler, including body exchange, flags
and saved parked coordinates.

`python tests/validate_gear_equipment.py disc1.bin` executes all five original
Gear recalculation routines against the typed implementation, including accessory
and multi-weapon effects, active/inactive roster ownership and save round trips.
It separately executes the original service function and price presenters; only
UI/audio/allocation boundaries are supplied for those presentation functions.
`python tests/validate_gear_return.py disc1.bin` executes both original victory
and escape return routines. It checks Gear HP/fuel limits, the original 10%
recovery after a Gear knockout, and retirement of battle-only Gear conditions.
Finalization mutates the existing roster records and is idempotent; it does not
restore a saved character copy or merge a combat record back into the field.
`python tests/validate_field_interactions.py disc1.bin` checks all original facing
angles and the optional rectangular-target constraint. The shared engine’s field
surface check verifies that a closer target behind the player cannot steal a
facing interaction and that live changes to the constraint take effect.

Field62 uses its progress43
profile, excluding only bone parents of models provably hidden and disabled before
the first draw. The later progress96 profile retains those parents.
The dream stage approaches Citan, talks and confirms the original rest option through normal
field controls. `--skip-movies` is for repeat debugging after movie playback has
been verified; full qualification leaves it off. `--trace` prints active source
flow positions when diagnosing a stalled event.

The source oracle for observer geometry, model drift, dynamic sound operands,
field sound retention and talk/contact priorities is:

```sh
.venv/bin/python tests/validate_transport_source.py /path/to/owned/disc1.bin
```

For converter iteration, `tests/validate_route_install.py` accepts
`--audio-cache-manifest=<prior conversion assets.json>`. It verifies the original
executable identity and every reused Ogg hash, then rebuilds fields, battles and
rules. This mode reports `XENO_ROUTE_INSTALL_PASS` and the reused stream count;
an uncached run reports `XENO_FRESH_ROUTE_INSTALL_PASS`.

`tests/validate_transport_attack_source.py` checks camera turns, dialog byte
rectangles, sprite clipping registers, party locks, texture UV shifts and source
sprite upload allocation, camera-region traversal and party availability against the owned executable. It also
checks that dormant model parents are removed at progress43 and retained at progress96. The shared renderer
retains sprite loop prefixes, horizontal cuts and prepared per-instance UV
translation. Unsupported combined clipping colors and UV seams remain explicit
conversion or presentation errors.

`tests/validate_field_gears.py` uses an explicit non-story fixture with installed
field Gear banks to check normal interaction, boarding, stable player addresses
a mixed mounted/on-foot party, active pilot signal latches and scripted dismounts.
The owned-source oracle checks body exchanges, flags, saved parked positions,
absent slots and repeated dismounts. Loading Gear drawing resources alone does
not mount the characters. Combat uses the same pilot record in both forms;
self/ally enemy effects and opposing targets share the same calculation path.

Talk and contact requests use the original priorities 3 and 4. A higher-priority
scene request can interrupt a waiting conversation; treating all interactions
as priority 0 deadlocks Citan’s rest sequence when the called scene asks him to
continue. Original VRAM allocation and the generated captures remain local.

### Main menu

The menu button (pad bit 0x10) requests the main menu as the original field
loop does (80078a40): not while fe 50 disabled it, not while another menu
request is pending, and only on a frame the controlled body's update owned.
The request is served once that body is neither jumping nor falling (800789b8);
the field then stands still until the menu closes. Installation writes
`main-menu.json` (`main_menu.catalog`): character names, the 150 item records,
and the character weapon and accessory records the menu program reads. An
installation made before this has no catalogue; the button then only warns.

The Equip screen (801e05d0 in character mode, from the main menu and from
Status) edits the roster record and inventory banks 1 and 2 in place: hovering
a candidate writes it into the record and recalculates it, confirm exchanges
with the bank, cancel restores the snapshot. Original behaviour is kept,
including an item lost when it returns to a stack of 99 or to a full bank, and
the gun user's first ammunition row unloading when the gun changes. The Gear
mode of that screen is not converted.

The Abilities list (801ddf24 in mode 0, from the main menu and from Status)
shows a member's twelve Ether/Chi cells. Only the ethers of table 801e97f0
can be used: confirm opens a target cursor over the party (the whole party for
Holy Light), each confirm heals the targets below their maximum HP by the
caster's ether stat times the power byte and charges the EP once. The power
byte is read from the attack rows, as the original does. Status -> Skills is
the view-only deathblow list (801e20c8): learned rows with their AP cost, rows
being learned with their percentage from 50% (801e1418, on table member 43,
which is the Result program's requirement table). The Gear modes of the
Abilities list and the deathblow rows' button sequences are not converted.

```sh
.venv/bin/python tests/validate_main_menu.py            # request, dispatch, body variant, top level, Status loop
.venv/bin/python tests/validate_field_items.py          # 801e31c0 for every item, whole Items screen 801dbe54
.venv/bin/python tests/validate_character_equipment.py  # 801e36d4, 801e3a80, weight
.venv/bin/python tests/validate_menu_equip.py           # 801de5cc, 801dfb68, 801df0d4, 801df890, 801e0434, whole Equip screen 801e05d0
.venv/bin/python tests/validate_menu_abilities.py       # loader 801c72bc, 801e35bc, 801dc3d8, 801e1418, 801e1ac8, whole lists 801ddf24 (with 801dd790) and 801e20c8
```

Each runs the original routines under emulation and compares the typed state
through `tests/domain`. `tests/validate_main_menu.tscn` drives the native
screens with real input events; run it on an isolated display with
`--catalog=<installed main-menu.json>` and optionally `--capture=<folder>`.

## Battle entry and exit

The battle program hands the entry mode to 800b8098, which runs one routine before the battle
starts. Every routine reads the frame the field last showed back from the display (320 by 224,
stored at 2c0,100 with each pixel's mask bit set so black stays opaque), draws it as textured
triangles through a 512 projection centred on 160,112 and waits VSync(2) per frame, so a
routine frame is 1/30 s. `BattleEntryTransition` steps the same state one frame at a time and
`BattleEntryOverlay` draws it over the scene change; `TitleLoop.EnterBattle` owns the sequence.

| Mode | Routine | Frames | Presentation |
| --- | --- | --- | --- |
| 0, 5, above 5 | 800b7870 | 86 | 20 by 14 cells of 16 pixels, each cut into two triangles (800b7424). A piece waits distance / 1024 frames, then flies at the viewer from depth 4000 with its own spin, 1/16 drag and gravity (800b6f0c). Shade starts at ff (twice the texel) and loses 6 per use of its draw buffer; the clear colour starts white and loses 12 per buffer use. |
| 1 | 801e8588 | 82 | 10 by 7 cells of 32 pixels at depth 2000, additive over a black clear, shade 80 losing 3 per buffer use, approaching by 40 per frame (801e7f4c): the screen zooms to 2.8 times and fades. |
| 4 | 801e893c | 82 | Mode 1 with flag 801e963c set: no approach, the screen only fades. |
| 2 | 801e91e8 | 82 | The 20 by 14 mesh at depth 2000, averaged with the black clear. Each vertex is displaced in depth by cos(3 d / 5) times an amplitude growing 600 per frame (d is its distance from the centre) and shaded 80 plus displacement / 32; the mesh approaches by 40 + 10 n and darkens by 14 per frame from frame 25 (801e8964, 801e8a64). |
| 3 | 801e9594 | 82 | Mode 2 with flag 801e9680 set: sin(700 + a0 n + 2 d), amplitude 400 + 80 n until frame 67, then 18 darker per frame; approach 3c per frame. |

Retail steps the routine while the disc loads the battle and leaves it when both are done. Here
the scene load blocks the frame, so the captured screen is held until the battle scene is ready
and the routine then runs its own frame count in real time; the battle stays paused beneath it.
The pieces of the standard routine are seeded from the campaign's random seed with the C library
generator retail uses (8003fa38), without advancing the campaign's seed. Positions keep their
fraction instead of rounding to console pixels. A headless run has no frame to capture and
changes scene at once.

After the routine, 800711a0 raises the fader with colour ff,ff,ff in mode 2 and releases it over
0x14 frames unless battle flag 0x20 (configuration byte 1, copied to 800c3d48 at 801e5058)
leaves the screen to the battle's event script. The combat package publishes that flag as
`source.event_enabled`, and the runtime presents the release for battles without it. In a
flagged battle the event overlay (disc file 3087, load base 801e5000) owns the screen: its
opcodes 0x1e (801e7388) and 0x1f (801e73d4) raise and release the same fader
over the operand's frames, and the six-byte opcode at 801e786c sets any fader mode and colour.
The fader's mode is the GPU blend rate of its quad (800b3918 passes it to GetTPage, 80043a1c):
rate 2 subtracts the colour from the frame, so a raised ff,ff,ff fader is a black screen and its
release is a fade in from black. An earlier reading of this fader as additive white was wrong.

When the entry phase ends, 0x10 frames after the routine (801e6d34, flag 800ccc58), the battle
program frees the sound-effect set it was handed (800595d0; 8003852c checks its "seds" magic)
and, in every mode but 4, first silences the voices playing from it (80071290, 8003a094). That
is the only audio difference of mode 4; the music handle (80062528, copied to 800c3e54) is not
touched there, so the runtime leaves the music playing in every mode. The battle program
itself starts music only at 800711d4, when 800594f8 is set: every field launch clears it
(800794e8, 800934cc, 80093628) and the battle exit sets it when no scripted formation is
pending (8001b828), so that path serves launches that do not come from a field. A flagged
battle's event script starts music with 801e7cd0 (file index + 4 of the current directory,
loaded to 80062648). Which code starts the battle theme of an ordinary field encounter is not
established, and no battle theme is presented.

Mode 0 also starts action 0x17 on each party actor after saving its position (801e6be0); the
action scripts branch on the mode with opcode 0x33 (800ac818), which the Gear compiler resolves
with `transition`. The runtime does not start that action on entry yet, so the party stands in
place.

Leaving a battle, 800b853c presents the outcome: a victory (800c48ea without bits c0) plays
party action 0x18, an escape (bit 40) raises the same fader (a fade to black) over 0x28 frames while the
party plays action 5 and 0x28 frames pass, and a defeat (bit 80) presents nothing there. The
runtime presents the escape fader and its 0x28 frames. 80071680 then requests a fader to
40,40,40 over 0x40 frames, but the program steps only two more frames (801e2184) before it
selects the next game mode (800199cc: field, world map or, after a defeat, the game-over
program), so the field returns on a cut, as the runtime's resume does.

```sh
.venv/bin/python tests/validate_battle_entry.py disc1.bin --export-cases=.cache/battle-entry/cases.json
addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64 --headless --path . res://tests/battle_entry_contracts.tscn -- --cases=$PWD/.cache/battle-entry/cases.json
gamescope --backend headless -w 960 -h 672 -W 960 -H 672 -- addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64 --display-driver x11 --audio-driver Dummy --rendering-method gl_compatibility --path . res://tests/validate_battle_entry.tscn -- --assets-root=<install> --world=<save> --field=66 --gear --entry=3 --mode=1 --capture-prefix=.cache/battle-entry/cave
```

The first command runs the retail routines (the standard pieces, the tiles and the wave mesh)
with the SDK's coprocessor calls supplied and exports their state after chosen frames; the
second replays those cases against `BattleEntryTransition` and requires equal piece positions,
angles and shades, equal wave depths and shades, and the matching projection. The third enters
an installed field from an earned save, writes the mode to the fe b8 encounter register, lets
the field's own encounter check launch the battle, captures the routine, and checks its frame
count, that the battle did not advance beneath it, the opening fader and that the music is
left playing.

## Display and graphics

The shared wol-engine `DisplaySettings` autoload owns graphics preferences,
monitor detection, output synchronization and HDR. Xeno embeds the engine’s
`runtime/display/graphics_settings.tscn` directly; its title adapter owns only
game-specific menu lifecycle, audio and content packs.

Settings exposes MSAA (Off/2×/4×/8×), anisotropic filtering (Off/2×/4×/8×/16×),
world texture filtering and 50–200% 3D render scale. Presentation always uses
VSync. The frame-rate dropdown defaults to Match display and offers 30
(Original), 60, 120 and 240 FPS only when no higher than the active desktop
refresh rate. It refreshes when moving between displays; unsupported saved
choices reset to Match display. Unknown refresh capabilities offer only Match
display. There is no custom or uncapped setting and no monitor mode switching.
Field events remain at their original 30 Hz; battle events use 60 Hz.
Gear drawing samples retain their original 30 Hz durations. Rendering interpolates
transforms between source samples while preserving every original drawing. FXAA is
only offered when the active Godot renderer supports it. Native field materials
use anisotropic mipmap filters and imported texture pages generate mipmaps, so
the setting affects actual scene textures. Converted primitive regions use texel-center
UVs and padded atlases to prevent tile-edge bleed without adding mesh surfaces.
This removes the yellow backdrop join in the opening and terrain grid seams in
Lahan. Luminous sprites and particles smoothly sample the original images and
use the shared HDR highlight path. The opening Gear panorama fills above/below
its source band and treats source black as opaque, so camera moves cannot expose
a grey clear color. Villagers use the original default four source units per
30 Hz field tick (1.875 world units/second), with authored time scales retained.
Menu smoothing remains independent.

Lahan's selected exterior and interior wall/roof meshes receive two bounded subdivision
passes when the field loads. The shared engine builds a separate display mesh,
welding geometric seams while retaining per-corner UVs and original materials.
Open boundaries and structural creases stay fixed; doors, props, characters,
Gears, collision and event origins keep their authored geometry. This is a newly
authored presentation enhancement. It does not rewrite disc conversions, texture
files or installed manifests. Prepared meshes are shared by instances and reused
until the field retires; no geometry work runs on gameplay ticks.
Round props use a separate circle-preserving mode in that same mesh owner. It
recognizes regular planar rims/caps, including doubled faces and overlapping
spokes, then refines six-sided rims to 48 segments at their original radius.
Sides joining parallel rims follow a circular or tapered profile throughout.
Rectangular furniture, entrances and floor footprints retain their geometry.
The policy covers village props and Lahan interiors (fields 5–14), using the
original materials and texture coordinates.

Lahan's windmill controller still triggers its original creaking and puffing
samples (14–18), now at a quieter level from actor 19 with distance attenuation
and stereo placement. Distant machinery no longer plays throughout the village.
Authored actor-positioned sounds bind to their actual emitter instead of
discarding the actor. Explicit global cues keep their original mix.
`validate_lahan_details.tscn` checks real cart wheels, bucket rims, all ten
interior loads, source preservation and actual near/far windmill events;
`-- --output=/tmp/xeno-lahan-details` captures comparisons.
`validate_architecture.tscn` checks source bytes/buffers, materials, caching,
collision and doorway positions. It reads field 1 from `-- --assets-root=<installation>`
(an error if that installation lacks it) or the default installation, and prints
`XENO_ARCHITECTURE_SKIP` when the checkout has none. On an isolated display, pass
`-- --output=/tmp/xeno-architecture` for original/rounded comparison views.

The resolution dropdown contains only modes reported by the selected monitor.
Native enumeration uses Windows display settings, macOS CoreGraphics, XRandR
or Wayland output data with an identified DRM connector fallback. If mode
enumeration is unavailable, only the current verified desktop size is offered. Fullscreen uses the selected display's native resolution; the
render scale controls the 3D rendering load independently. The root canvas
adapts to the window's aspect. Movies and the original title artwork always
fit a centered 4:3 rectangle with black bars, including portrait and ultrawide
windows. These settings do not crop movies or alter the AMV event rotation.

HDR uses Godot 4.7 native display output with Forward+ (and native graphics
backend fallback). Windows selects D3D12; Linux prefers Wayland. HDR defaults to
automatic: system brightness and display calibration supply reference white and
peak luminance, with SDR fallback. The shared panel offers automatic HDR or off;
there are no nits controls. Old manual luminance preferences are discarded.

Xeno opts into the shared renderer's additive sprite and particle highlights:
bright texels in luminous battle/field effects can reach four times SDR white,
limited by current display headroom. This is newly authored presentation, not
recovered HDR information from the disc. Dim texels, opacity, ordinary artwork,
menus and original SDR FMVs retain their reference appearance; full-screen fades
are not boosted. Headroom follows monitor moves and system brightness every
rendered frame. SDR output retains the original effect values. This does not add
HDR video decoding. Physical HDR appearance still requires an HDR display with
OS HDR enabled. See the upstream engine README for usage and validation.

New Game, Continue, Sound and Settings share the left-hand title-menu arc in that
order (the owner's decision of 2026-11-12): Settings is a fourth row one arc step
below Sound, and the whole block is raised 8 lines so it stays inside the 224-line
frame (`MenuTitleScreen.Raise`, contract `MENU_DRAW_TITLE_SETTINGS`).

On the disc path the launch runs the executable's first game mode, 6
(`XenoBootProgram`, 800737ec): the boot movie (disc 1 movie 18, frames 1..0xe9;
cross or start skips it), then the field mode in the save record's field, the
title field 490. New Game plays the opening movie (Eldridge, movie 15) through the
title script's own `fe 60`; circle skips it (mode bit 0x80). The title field is
drawn by the field renderer: the projection plane is the camera distance word
(800af9f8, 0x200 from the camera's initialisation) every frame, so fe 80's picture
fills the 320x224 frame; the title's actor has object flag 0x20 and is not drawn.
`tests/fieldvm/retail_field_frame.py` renders retail's frame of a field for
comparison; `validate_disc_title.tscn -- --boot` plays the launch from the main
scene and captures each stage.

The title's attract movies rotate (the owner's decision of 2026-11-12): when the
title sits idle its script raises Eldridge (`fe 60`, file 13 + 2, pc 0104 after the
count-down 007a..0094 jumps to 00ef), and the disc path plays the attract showings
alternately as Eldridge and Star of Tears (disc 2 movie 8, from the disc 2 copy),
Eldridge first. New Game raises Eldridge from its own `fe 60` (pc 00c0 / 00cf) after
the load screen, whose result freezes the save record (800b02c8); a request for
Eldridge in the title field with the record not frozen is an attract showing. That
is the one rule (`TitleLoop.FieldMovieSource`, the field movie screen's source) and
its one state is the converted title's `_titleExtraAmvNext`; New Game's Eldridge
plays as retail plays it and does not turn the rotation. The rest is retail's: the
idle count-down, `fe 61` / `fe 85` after the movie and the return to the title
script's wait. Star of Tears ends with its stream (about 2650 frames, below fe 60's
last frame 0x116e), so the title script's full-showing count (variable 0x402,
which only chooses between the two identical New Game `fe 60` sites) is not raised
for it.

Movie skips follow retail. The field movie loop (800c268c is 1 in the retail build:
the word at 80010000 is -1) reads the pad with mode bit 0x80 (80074700) and skips
on 0x20 in the repeat word 800c3900; the skip fades the CD-input volume to 0 over 10
driver ticks (80038d18(0, 10)) and the loop leaves six vertical blanks (three field
frames) later. The boot movie's cross/start skip makes the same call (80076a74 /
80076acc). The CD-input volume is the sound driver's (SpuCommonAttr at 8005a3c0,
+0x10/+0x12), ramped by its 240 Hz tick and called in the driver sandbox; the movie
player's XA output follows it. The movie decoder's own calls are modelled with it:
0 when a stream starts or stops (801d41e0, 801d4324), a ramp to 0x7fff over 0x28
ticks once a frame after the first is shown (801d3fd0) and to 0 from three frames
before the last (801d4014); game mode 6 starts at 0 (8007384c).
`validate_disc_title.tscn -- --boot --attract=3` sits idle on the title for three
attract showings and checks they alternate.

## Community content packs

See [the pack format](CONTENT_PACKS.md). Ordered, independently enabled packs
replace logical audiovisual IDs; originals remain underneath. Event definitions,
script variables and AMV selection do not change when an asset is replaced.
Packs are installed outside original content and can be disabled without
re-extracting discs. Settings installs ZIP packs, selects them and changes their
priority. High-resolution menu replacements retain their original logical size.

## Provenance

| Installed content | Owned US source |
| --- | --- |
| Original logos | Disc1 directory25/file18, FAT17 |
| Eldridge | Disc1 directory25/file15, FAT14 |
| Stars of Tears | Disc2 directory25/file8, FAT7 |
| Title image | Field490 first RGB555 graphics upload, FAT1587 |
| Menu images/font descriptors | FAT2593 components0/1/2 |
| Translated title graph | Field490 bundle script component at0x144 |

Loader and script semantics use [Noah](https://github.com/yaz0r/Noah), checked
locally at `d725fe231e56a895c17df0554042b9e2bd1acb78`. Its MIT notice is retained
in `third_party/noah/LICENSE`. Noah is a source reference, not an alternate
renderer/runtime dependency. Its own README documents missing features; use
original data and tests rather than assuming every implementation is complete.

## Documented assumptions

- Battle effect task locals read before the task writes them (`asset_pipeline/battle_effects.py`, indexed
  a0/a5/ae/b6/b7/c5 on an unwritten local) compile as 0. Retail allocates task objects from the heap
  (800233a4 -> 80031bdc) and neither 80023804 nor 80023b84 clears the locals +8e..+9d, so the original value is
  whatever the previous heap occupant left and is not determined by the disc. The only known case is the guest Gear
  death drawing of battle 79:0 (resident bank 0x77d), where the byte is the dying Gear's drift speed. Each assumed
  read is recorded in `BattleEffectCompiler.assumed_residue`. Decided by the project owner on 2026-11-11 in place
  of an emulator measurement.
- A Gear effect record placed on its recipient (placement bit 80h) whose bone lies past the recipient's node table is
  placed at the owner's (attacker's) same node, moved to the recipient: the converter's owner-model branch
  (`asset_pipeline/battle_effects.py`, `BattleEffectCompiler.compile`). Retail 800ae3b0..800ae448 takes the node of the
  recipient's model (800d3368[first target], +4) at model +2c + bone * 7ch with no bound against its node count, so
  it reads memory after the table, which the disc does not determine. The known case is battle 79:0, enemy Gear
  action 33 (bank 199 pose 65 record 4, bone 66) against Weltall (51 nodes) and the guest Gears (43); the attacker has
  78. A bone inside the recipient's table keeps the recipient's node. Each use is recorded in
  `BattleEffectCompiler.assumed_recipient_bones`. Decided by the project owner on 2026-11-11.
- The Gear cockpit decoration (retail 80088b80, `runtime/combat/GearCockpitDecoration.cs`, drawn by
  `BattleInterface.DrawFuelLine`) runs on its own random generator instead of the battle's. Retail calls it every
  frame from the per-frame HUD (80076418 / 800764ec) while work2 (800d2d28) +adh is set, i.e. while a mounted player
  sits in the command menu, and its rolls go through 8001bd40 -> 8003fa38, the kernel generator on seed 8005a1fc that
  the battle rules also use (`XenoWorld.RandomSeed`): one roll per idle frame, two or three when a glide starts and
  twenty per gliding frame. Retail battle results therefore depend on how long the player stays in the menu. The port
  draws the decoration identically (same generator, same rolls, same glyphs) but on a separate seed owned by the
  decoration, which never reads or advances `XenoWorld.RandomSeed`. That seed starts each battle at 0
  (`GearCockpitDecoration.InitialSeed`, the value 8005a1fc holds at power-on: it lies in the boot executable's bss),
  when the battle's decoration is created along with the overlay's glide statics (800c207c idle = 1); it is not taken
  from the battle seed, so opening the panel never touches the battle generator. Proven by
  `tests/validate_gear_command_panel.py` (retail 80088b80 against the decoration started on the same seed, seed 0
  among the runs) and the domain contract `--gear-decoration-isolation=<save>|<battle.combat.json>|<runs>|<wait>`
  (presenting the decoration leaves the battle seed unchanged on every frame, and battles with and without it, and
  with extra menu time, end identically). Decided by the project owner on 2026-11-11.
