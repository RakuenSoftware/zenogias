# Original discs as a shared-engine testbed

Xeno installs the user's US Xenogears discs, translates event scripts into
wol-engine flow definitions, and presents the engine's resulting commands.
There is no Xenogears opcode interpreter in the runtime. Rendering, event
resolution, waits, branching, mutations and scene lifecycle have shared engine
owners. Xeno owns conversion, original/translated content and scene adapters.

## Installation

Launch `godot --path .`. With no valid installation, the first-run screen asks
for Disc1 and Disc2 BIN/CUE images. The installer validates the disc identities,
converts the original movies, title graphics, the five intro/Lahan environments
(fields4,2,14,13,1,10,11) and the original field sprite banks. It compiles the title controller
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

Development requirements are Python3.11+, the packages in `requirements.txt`, FFmpeg/ffprobe, Godot4.5+ and
the native shared engine build. A packaged build must ship the installer scripts
and Python/FFmpeg dependencies beside the executable (or provision them during
application installation). Include the offline `xeno_audio` DSP library beside
`audio_assets.py`; development builds can compile it once using a C++20 compiler.
The first-run worker prefers `.venv/bin/python` (or `.venv/Scripts/python.exe`).
This repository is a working development installer,
not a claim that a self-contained distributable has been packaged.

```sh
git submodule update --init --recursive
python3 -m venv .venv
.venv/bin/python -m pip install -r requirements.txt
.venv/bin/python import_assets.py /path/to/disc1.bin --disc2 /path/to/disc2.bin
python3 -m SCons -C addons/wol_engine game_root=../.. platform=linux target=template_release arch=x86_64 precision=single -j4
godot --headless --editor --import --path . --quit
godot --path .
```

## Translated title events

`asset_pipeline/field_events.py` reads the real field script, follows its branch
targets, and emits existing shared world flows, predicates, atomic operations and
presentation commands. Nodes retain original field/actor/instruction offsets and
source bytes for private diagnostic attribution. Unsupported instructions or
unverified fields reject conversion with an offset; they never silently succeed.
New Game enters the original multi-actor prologue and Field2 nightmare, plays
the opening scripted Gear battle through native WoL events, and returns to the
painting scene. The original stair and house-door events then reach Lahan at
entrance7, with player movement enabled. The full route runs through the actual
title-menu choice and scene/audio adapter; both headless and isolated GPU checks
exercise the battle rather than replacing its completion with a simulated result.
Other village interiors, NPC interactions and later campaign progression remain
incomplete. This does not establish full retail audiovisual or timing parity.

The kernel's New Game save resource supplies the opening party and Gear
assignments. Fei and Citan are both present during the dream; the painting
scene's own event removes Citan. His field sprite and separate battle sprite
are imported from their original banks. The battle uses his authored on-foot
formation position and animation requests. New Game discards title-only state
before applying these campaign defaults.

Field 2D placement also samples the active walkmesh height, matching the
source placement routine. Keeping the actor's old Y here buried villagers
under the burning village. Graphic-variant requests bind separately installed
original palette variants. Native imported facing metadata is shared by player
movement and scripted actors.

Work proceeds chronologically: complete Lahan, exiting Lahan/world map,
mountain, return to Lahan, then Blackmoon Forest. Movement, interactions, story
and battles must work in each section before advancing.

The opening camera remains hidden until its first native presentation sample.
`validate_nightmare.gd` checks the real nightmare-to-battle handoff.
`validate_lahan_route.gd` starts from New Game and walks the complete opening
route through the battle, painting, stairs and door to playable village movement.
It can capture the battle and village with `--output=/private/capture/folder`.

`BattleAssetImporter` converts the original arena, its31 ground vertices and37
connected triangles, six combatant placements, and three Gear rigs to native
geometry, textures and glTF animation. `BattleCinematicCompiler` links the source
battle actor scheduler, Gear action graphs, pose timelines, reaction queues and
camera/effect controllers into one native event catalog. The shared runtime
executes this catalog; Xeno binds the installed assets and preserves party,
inventory and story variables across the battle's original Field14 return.

The source scheduler retains four instructions per actor turn, first-free
invocation allocation and highest-occupied-slot selection. Gear requests retain
four pending slots, deferral, recovery tail calls, target guards and native
completion barriers. Timer and distance callbacks can interrupt a pending motion
or animation wait. The battle includes six dialogue panels,21 original main
Gear requests,13 camera/flash clips and eight timed effect requests. Nested effect
controllers expand to146 native actors driven by eight linked effect timelines;
sprite frames, tints, scales,
child timing and original sound-bank selection are installed from the discs.
Untextured square particles remain untextured primitives represented by a solid
native sprite. Unknown source instructions fail conversion.

The install-time linker merges requested routines by invocation slot and bounds
slot allocation only when the finite request graph proves that bound. Cyclic
requests retain all seven slots. Effect argument snapshots remain when later
same-clock writes overlap; unnecessary snapshots and unread private effect state
are removed. Compact identifiers retain a reversible source-symbol map. These
passes reduce graph/state work without changing actor order or presentation
completion barriers.

The installer also exports the original dialogue portraits, including asymmetric
left/right images. The Xeno presentation binding resolves authored field and battle
window dimensions, automatic-position sentinels and portrait sides into native
WoL panels. The opening arena includes the 256×96 burning-village panorama from
its environment descriptor; the shared field owner renders its camera-linked
background layer. The route check asserts battle boxes stay within 320×224 and
can capture a visible-text portrait panel. Retail pixel/timing parity remains
unverified, and battle frame-time hitches remain under investigation. The shared
dialogue owner wraps and paginates against the available font metrics and panel
area; confirmation advances pages before releasing the event's dialogue wait.

Imported field and title programs declare a 30 Hz source presentation clock.
The adapter advances events, sprite frames, particles, camera jobs and reading
holds on that clock, independently of the 60 Hz physics pump and monitor refresh.
The shared presentation owner uses the declared clock for per-second movement,
rig playback/blends and camera-follow duration. Persistent audio converts sound
lengths on the same clock and preserves remaining wall time across scene-clock
changes. Field Gear root samples use one native tick per 30 Hz sample.
`tests/validate_burning_clock.gd` checks one second at30/60/120/240 callback rates.

Field event transactions run through the shared runtime's optional background
`advance_ticks` execution. Rendering and input stay on the main thread; one
snapshotted transaction runs at a time, and its ordered commands are presented
when the result arrives. The source clock still advances once per logical tick.
Confirm edges, interaction requests and presentation receipts are queued at that
boundary. Title events remain synchronous. Deterministic route checks explicitly
own their clock and use synchronous execution; the clock-batch check compares
worker results with synchronous state, outbox, ordering and rollback.

Imported movement data retains actor-class masks and jump restrictions. Both
controlled movement and NPC steering use the engine's `move_actor` owner. Fei's
jump impulse, gravity and takeoff delay come from his disc animation. The demo
maps Jump to keyboard X and the controller's left face button. Initial field
actors ground according to their source flags; explicit height placements stay
explicit. World-facing commands and local interaction offsets retain the source
compass basis, while stationary sprite views follow camera rotation without
restarting their animation timelines.

Battle programs already convert their source frame durations into a 60 Hz native
timeline, which remains explicit; it must not be halved a second time. Gear poses
retain their original samples at 30 Hz, including the opening battle. Source
16-bit rotation and translation samples are absolute (verified against the US
battle overlay, where Noah currently disagrees about rotation samples);
quaternion samples retain a continuous hemisphere across full-turn boundaries.
Field sprite bytecode advances twice per 30 Hz field frame. Its 60 Hz animation
clock is separate from 30 Hz field jump integration and 60 Hz battle sprite
physics. Music, dialogue input and display refresh retain their own clocks.
Distinct one-shot and looping clips
preserve closing samples. Root translation includes Gear scale once and rotates
through the actor's heading; stopping a rig also releases its root-motion track.
Native clip/blend and heading barriers use actual presentation completion.

The independent scheduler test simulates presentation acknowledgements and is
only a control-flow check. The full route test uses native animation, camera,
effect and dialogue receipts, with automated player dialogue input. Converted
assets, original text, generated catalogs and captures remain private and ignored.

Audio conversion reads the verified US executable from the supplied disc and
runs its sound subsystem in an offline Unicorn MIPS sandbox at 240 Hz. The DSP
uses Noah's separately credited BSD-3-Clause SPU component. It renders original
sample banks and sequences to Ogg/Vorbis with loop offsets derived from driver
track boundaries. No original executable, samples or converted audio is shipped.
Runtime music, effects, panning, fades and channel waits belong to the shared
engine audio owner; the offline sound driver never runs during gameplay.
Run `.venv/bin/python tests/validate_disc_audio.py /path/to/disc1.bin` to check
finite effects, ambience/music loop boundaries, Ogg timing and deterministic
independent conversions against owned data without retaining generated assets.

`WorldEventRuntime` owns automatic settling, transactional command publication,
command identity/completion barriers and logical-tick deadlines. Its generic
`copy`, integer `bit_and` and `mask` operations support translated data without
PS1 opcode handling. Xeno's title adapter forwards input, pumps logical ticks,
and presents committed movie/menu/fade/handoff commands. The engine's
SceneManager supports zero-duration cuts so its default fade does not add a
second transition over authored disc fades.

The retail field has a bare-title/input-wait stage, a separate menu timeout
and movie branches. The resident menu return handles New Game before the
field script resumes. These now execute from the imported
script, replacing the previous hand-written playlist. The menu's idle threshold
is strictly601 logical ticks. The separate bare-title counter is not replaced
by that menu timer. The original resource13 request carries a4462-frame limit.
The first AMV request plays Eldridge, the second Stars of Tears, then they
alternate globally across every requesting branch. Studio logos are outside
this user-requested rotation. The rotation modifies compiled flow data, not a
second runtime dispatcher. The extra WoL splash from the prototype was removed
under the instruction to keep only Settings and the extra AMV as additions.

Menu labels, pointer and selection orbs come from US FAT2593 menu TIM/font
resources. Settings is composed from the same alphabet. Menu UI and cinematic
presentation still require further retail parity work: original menu SFX,
memory-card interaction, precise PS1 timing and the complete 2D-presentation
coordinator are not yet ported. Stereo widening is native audio processing,
not an SPU algorithm reproduction. New Game uses the resident menu-return
handoff directly into Field4; it does not request an opening AMV. Attract
requests alone advance the Eldridge/Stars of Tears rotation; New Game's battle transition now enters the native opening cinematic.
Do not describe this milestone as full audiovisual or gameplay parity.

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
Source events remain at 60 logical ticks per second, with native transform
interpolation between ticks for higher display rates. Gear clips retain their
original samples and the scene's selected playback duration. FXAA is
only offered when the active Godot renderer supports it. Native field materials
use anisotropic mipmap filters and imported texture pages generate mipmaps, so
the setting affects actual scene textures. Menu smoothing remains independent.

The resolution dropdown contains only modes reported by the selected monitor.
Native enumeration uses Windows display settings, macOS CoreGraphics, XRandR
or Wayland output data with an identified DRM connector fallback. If mode
enumeration is unavailable, only the current verified desktop size is offered. Fullscreen uses the selected display's native resolution; the
render scale controls the 3D rendering load independently. The root canvas
adapts to the window's aspect. Movies and the original title artwork always
fit a centered 4:3 rectangle with black bars, including portrait and ultrawide
windows. These settings do not crop movies or alter the AMV event rotation.

HDR uses Godot 4.7 native display output with Forward+ (and native graphics
backend fallback). Windows selects D3D12; Linux prefers Wayland and falls back
when unavailable. HDR is requested only when the active output reports support.
The shared panel shows actual HDR/SDR state and exposes paper-white and peak
luminance in nits; zero uses system calibration. Menus and original SDR FMVs
retain SDR reference white. This does not reconstruct HDR detail or add HDR
video decoding. HDR intermediate precision, capability fallback, settings and
persistence are tested on an isolated GPU; physical HDR calibration still needs
an HDR display with OS HDR enabled. See the upstream engine README for usage.

New Game, Continue, Sound and Settings now share the left-hand title-menu arc,
with equal vertical spacing and matching focus order.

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

## Verification

```sh
python3 -m unittest discover -s tests -v
godot --headless --audio-driver Dummy --path . --script tests/validate_install.gd
godot --headless --audio-driver Dummy --path . --script tests/validate_packs.gd
godot --headless --audio-driver Dummy --path . --script tests/validate_boot.gd
gamescope --backend headless -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --script tests/validate_boot.gd -- --output=.cache/disc-event-captures
```

The install integration test needs local `disc1.bin`/`disc2.bin`; pack playback
fixtures are generated locally with FFmpeg as documented in CONTENT_PACKS.md.
Engine-only contracts are `scripts/validate_events.gd` and
`scripts/validate_event_sequences.gd` in the addon. Synthetic test fixtures
contain no retail content. Inspect logs for script errors as well as PASS output.

Display validation (uses the synthetic blue movie fixture above):

```sh
godot --headless --audio-driver Dummy --path . --script tests/validate_display.gd
gamescope --backend headless -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --resolution 1280x720 --script tests/validate_display.gd -- --output=.cache/display-captures
```

The render check verifies actual movie rectangles and center/bar pixels at
3840×2160, 1920×1200, 3440×1440, 900×1200 and a custom 1237×811 size. It also
exercises the Settings controls, their viewport effects and persistence.
The five native environments plus Fei's 45 locomotion frames converted locally
in approximately 0.5 seconds; this is not a whole-game/full-install benchmark.

After the local installer check, validate native Lahan assets and controller
movement independently of the full New Game route:

```sh
godot --headless --audio-driver Dummy --path . --script tests/validate_intro_events.gd
godot --headless --audio-driver Dummy --path . --script tests/validate_nightmare.gd -- --installation=/path/to/local/installation/
godot --headless --audio-driver Dummy --path . --script tests/validate_lahan.gd
godot --headless --audio-driver Dummy --path . --script tests/validate_lahan_route.gd -- --installation=/path/to/local/installation/
godot --headless --audio-driver Dummy --path . --script tests/validate_lahan_interiors.gd -- --installation=/path/to/local/installation/
gamescope --backend headless -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --resolution 1280x720 --script tests/validate_lahan.gd -- --output=.cache/lahan-captures
```

The interior check invokes the original village doors and NPC events for fields
10/11, including their secondary interactions, sound and return entrances. It
supplements the movement route; it does not establish that every village room
or every physical approach is complete.

Owned-disc battle and audio conversion checks (temporary original assets):

```sh
.venv/bin/python tests/validate_battle_arena.py /path/to/owned/disc1.bin
.venv/bin/python tests/validate_disc_audio.py /path/to/owned/disc1.bin
.venv/bin/python tests/validate_battle_scheduler.py
```

These checks use `.cache/installer-ui/` by default; `--installation=/path/`
selects another private install. The intro event check simulates presentation
acknowledgements, verifies absent party placeholders stay disabled and confirms
the original Field2 transition. Full battle/scene integration is checked by
`validate_lahan_route.gd`; village NPC interactions remain incomplete. The
shared native field contract also has synthetic navigation/material/HD-sprite
checks in `scripts/validate_field_scene.gd` in the engine addon.

Burning Lahan performance can be measured through the real renderer, event
pump and audio adapter before its battle boundary:

```sh
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --resolution 1280x720 --script tests/benchmark_burning_lahan.gd -- --ticks=360
```

Use `--village` with the same benchmark to move through the playable village
with its real NPC/event workload. Use `--well --ticks=420` to approach, jump
into the well, dismiss its dialogue and recover with the first reward. Use the owned installation's normal graphics
settings when comparing results; captures and timing logs remain private.

The benchmark reports measured frame intervals, native ticks, draw calls,
CPU/GPU render times, active synchronization and graphics settings. It does not
substitute completion acknowledgements for effects or alter event timing.
Shared display settings prefer mailbox VSync with enabled VSync as the backend
fallback. Match display also caps rendering at the reported monitor rate.
Prologue narration uses two-step confirmation: Confirm reveals the current
page, then Confirm advances it immediately. The five original paragraphs retain
their order and final scene transition; an explicit input overlay bypasses the
fixed reading holds between them. `tests/validate_prologue.gd` checks that each
next paragraph arrives within two logical ticks.

Camera captures return live eye/target coordinates to the event state before
subsequent camera calculations. Absolute sector turns take the shortest path.
`tests/validate_painting_camera.gd` checks the painting pullback, bounded camera
turns, close-up/pullback sprite visibility and stable player follow. Field camera
geometry also supplies the original focal-dependent character near threshold;
Fei stays clipped out of the painting close-up until the pullback reveals him.
Converted field triangles declare front-face culling after the coordinate-system
conversion, preserving the original one-sided walls and painting surfaces.
Imported mesh primitives preserve their original semi-transparency modes.
Arena smoke uses the shared native particle owner, with puffs derived locally
from the disc cloud atlas. Puffs prewarm, rise, expand, fade and recycle. This
presentation is reconstructed; it is not a recovered original effect routine.
`tests/validate_battle_smoke.gd` freezes the camera and checks particle motion,
expansion, opacity, recycling and changing rendered pixels on every source tick.
The panoramic background draws before translucent geometry.

Imported Gear meshes retain authored smooth normals and generated flat normals.
Source light-matrix coefficients declare linear color space, preventing the
native sRGB color conversion from dimming them a second time. Battle prefabs
normalize their model axes before target-facing commands are applied. The
original OP39 turns continuously toward a moving target at a distance-dependent
angular rate rather than finishing a fixed-duration heading interpolation.
The southern well fences retain their original height; their thin rail faces
render from both sides in the native depth-buffer renderer.

Gear movement and control checks:

```sh
godot --headless --audio-driver Dummy --path . --script addons/wol_engine/scripts/validate_rig_root_motion.gd
.venv/bin/python tests/validate_gear_control.py
```

The owned-disc arena check also executes the original Weltall walking loop in
the shared renderer. For visual inspection, use its privately converted asset
folder with `tests/validate_battle_motion.gd -- --content=/path/to/converted
--output=/path/to/local-capture.png` on an isolated display. This checks movement
and bone playback, not the full attack sequence or battle handoff.

The pose timeline converter also emits native wait/sound/visibility events. Its
current verified sound context is explicitly zero; other contexts and timed
hit/effect records reject conversion. The owned-disc check below plays the
original walking pose through the game's actual audio asset binding, checks the
footstep pairs at ticks14,34,58 and78, and verifies non-silent installed audio.
This isolated pose check supplements the complete opening route:

```sh
.venv/bin/python tests/validate_battle_pose.py /path/to/owned/disc1.bin
```

The native dialogue owner takes an explicit `frameless` flag. Xeno derives it
from field window flag0x40; positioning mode3 alone never removes the panel.
Prologue narration stays frameless and Fei’s pre-battle portrait line keeps its
border/background. Field sprites use a grounded visual pivot and anchored depth
with the source ordering bias; their logical walkmesh position and source frame
offsets remain intact. Movement projects blocked diagonal steps along authored
boundary edges so door approaches do not require exact alignment.

Field14 includes both its opening progress3 catalog and its normal progress7
return catalog. `tests/validate_house_return.gd` physically walks downstairs,
back upstairs, out of the house and back through the village door at progress7.
This supplements the normal opening route and the implemented room10/11 checks.

Physical Wayland monitor enumeration reads connector status and resolution lists
through Godot’s file API. This avoids host C++ locale/stream interposition during
startup. The shared display validator supports an explicit physical-connector
probe without opening a visible window:

```sh
godot --headless --audio-driver Dummy --path . --script addons/wol_engine/scripts/validate_display_settings.gd -- --wayland-probe=2256x1504
```

Use the attached output’s actual native dimensions for that probe.

The well and movement regression can be run against the installed assets:

```sh
godot --headless --path . --script tests/validate_lahan_well.gd -- --background
```

It physically approaches and jumps into the well repeatedly, checks the blocked
walking/NPC approaches, recovery, random reward attempts, all three one-time
reward flags and the exhausted-well dialogue. Referenced equipment item counters
above 511 are initialized and merged with saved inventory on scene changes.
The opening world map installs source terrain, textures, landmark meshes,
player sprites, spawn records, collision regions and location bounds. Shared
engine flows show the location prompt and handle confirmed town entry. Walking
uses the original movement table, where set entries permit movement. Mountain
Path events and random battles remain unfinished; loading the map does not
establish that the subsequent campaign is complete.

```sh
godot --headless --path . --script tests/validate_worldmap.gd
```

That check walks from the source spawn into the Lahan entry region, confirms the
original entry 9 and checks inventory/gold preservation across the transition.
