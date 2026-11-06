# Original discs as a shared-engine testbed

Xeno installs the user's US Xenogears discs, translates event scripts into
wol-engine flow definitions, and presents the engine's resulting commands.
There is no Xenogears opcode interpreter in the runtime. Rendering, event
resolution, waits, branching, mutations and scene lifecycle have shared engine
owners. Xeno owns conversion, original/translated content and scene adapters.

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

## Character sprite enhancement

The Xenogears Settings dialog includes **Enhanced sprites**. It applies Scale2x
to native-sized character images in memory, without modifying the installed
files. Disable it for unfiltered source pixels. Higher-resolution content-pack
images bypass this filter. The shared renderer retains the authored sprite size
and foot anchor when image resolution increases. Decoded/enhanced images are
reused within a field and released from the loader cache at the next field load.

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
`tests/validate_opening.tscn` checks the real nightmare-to-battle handoff.
`tests/validate_opening.tscn` starts from New Game and walks the complete opening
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
the engine field contracts checks one second at30/60/120/240 callback rates.

Field, city, dungeon, battle and world-map events execute synchronously on the
main game thread. `AdvanceTicks`, dispatch, deadline changes and command
completion update one authoritative state in place. They do not copy the state
or hand it to a worker. Immutable event definitions load once; the renderer
consumes presentation commands and pose samples, not an event-state snapshot.
Invalid execution reports an error and stops the game adapter; there is no
snapshot rollback. Source ticks remain independent of display interpolation.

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
loads it through the shared `PlayStationDisc` reader, verifying the retail
SYSTEM.CNF and executable digests. Xeno supplies sound-driver entry points, bank
selection and loop rules to WoL Engine's `NativePs1AudioSandbox` at 240 Hz. CPU
execution and the BSD-3-Clause SPU DSP have one owner in the engine; no Unicorn or
separate Xeno SPU implementation is used. The installer renders original
sample banks and sequences to Ogg/Vorbis with loop offsets derived from driver
track boundaries. Requests run in one headless host per installation batch, with a
fresh driver and DSP per asset, avoiding repeated loading of installed game data.
No original executable, samples or converted audio is shipped.
The existing Xenogears FAT parser still owns the game-specific resource layout;
this change uses the shared ISO reader for the executable, not for hidden FAT
resources or movies. Runtime music, effects, panning, fades and channel waits belong to the shared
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

Use Godot 4.7.2 .NET and .NET 10.0.403. The game compiles the pinned engine's
runtime C# sources directly into Xeno; addon contract hosts and build directories
are excluded. Python remains the offline disc converter. Native C++ spatial,
world-predicate and display-mode owners remain in the shared extension.

```sh
dotnet build
godot-dotnet --headless --path . res://tests/validate_clocks.tscn
godot-dotnet --headless --path . res://tests/validate_frontend.tscn
godot-dotnet --headless --path . res://tests/validate_opening.tscn
godot-dotnet --headless --path . res://tests/validate_painting.tscn
godot-dotnet --headless --path . res://tests/validate_interiors.tscn
godot-dotnet --headless --path . res://tests/validate_well.tscn
godot-dotnet --headless --path . res://tests/validate_worldmap.tscn
```

The clock check needs no retail content and verifies 30/60 Hz source ticks and
exact receipts across 30/60/120/240 callback cadences.

The opening check presses the real New Game menu button and follows the actual
prologue, Gear battle, painting, stairs and house exit into playable Lahan. It
checks the dream party, Citan's sprite, citizen grounding and dialogue bounds.
The separate painting check verifies the close-up hides Fei until the pullback,
bounded camera turns and stable idle framing. The interior check invokes original
doors, conversations and secondary events for fields10/11, then checks their
authored village return entrances; it does not establish physical path coverage
for every room.
The well check physically jumps through the rim and repeats the recovery script
until all three one-time rewards and exhausted dialogue occur. It also checks
NPC exclusion, the bucket margin and eight boulder approaches at 30/60/120/240
movement cadences. Events use the same synchronous path at every cadence.
The world-map check stages Fei at the eastern boundary, then executes the source
exit flow, walks the converted terrain and confirms Lahan entry9 while preserving
inventory and gold. This isolates the transition; it is not an end-to-end walk
from the well to the eastern boundary.

The frontend check verifies original idle AMV rotation, the four menu choices,
monitor refresh/resolution choices, actual AA/aniso controls, saved preferences,
and centered 4:3 movie rectangles at 4K, 16:10, ultrawide, portrait and custom sizes.
It restores the user's preferences. A headless check cannot establish HDR panel
output or visual parity with a retail console.

First-run installation can be checked against private owned discs:

```sh
godot-dotnet --headless --path . res://tests/validate_install.tscn -- --disc1=/path/disc1.bin --disc2=/path/disc2.bin
```

It drives the real selection/worker UI, publishes a new ignored generation and
verifies that the resulting installation starts the retail logo movie. Failed
installation keeps the previous complete manifest. The editor ignores private
installation roots; runtime loads their images, audio and event documents directly.

Content-pack validation uses synthetic audiovisual fixtures:

```sh
mkdir -p .cache/pack-fixtures
ffmpeg -y -f lavfi -i color=blue:s=320x240:r=15 -t 1 -c:v libtheora -an .cache/pack-fixtures/movie.ogv
ffmpeg -y -f lavfi -i anullsrc=r=44100:cl=mono -t 1 -c:a libvorbis .cache/pack-fixtures/music.ogg
godot-dotnet --headless --path . res://tests/validate_packs.tscn
```

The check verifies ordered overrides, original fallback, high-resolution menu
footprints, music/movie lookup and rejection of executable event overrides.
No retail content is committed by these checks.

Render checks use an isolated display:

```sh
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- godot-dotnet --audio-driver Dummy --path . --resolution 1280x720 res://tests/validate_opening.tscn -- --output=.cache/csharp-opening-captures
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- godot-dotnet --audio-driver Dummy --path . --resolution 1280x720 res://tests/benchmark_field.tscn -- --ticks=180
```

Check battle playback against wall time, including a slower render cap:

```sh
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- godot-dotnet --audio-driver Dummy --path . --resolution 1280x720 --max-fps 30 res://tests/validate_battle_timing.tscn
```

This runs the production synchronous event loop for twelve seconds and requires
the 60 Hz battle clock to keep pace without a growing tick backlog. Repeat with
`--max-fps 60` to check the normal display cadence. Add `-- --full` to run
through the finishing strike and verify its frame-time window; `-- --full
--profile` also records command timings and presentation counters. Tick execution
uses the authoritative state directly, with no worker handoff or state copy.
Consecutive literal effect-style writes at one source instant coalesce during
installation; motion-derived angles and bound values preserve their ordering.

The benchmark runs the real renderer and synchronous event loop. Default is the
village with NPCs and player movement; `--battle` follows the nightmare handoff
into the first Gear battle. Frame rate and event-tick duration are reported
separately so a smooth renderer cannot conceal a slow source clock. Measurements
and captures stay private. No synthetic presentation completions are substituted.
Use `--no-diagnostics` for the production event path, `--presentation-profile`
for managed presentation stage/allocation counters, and `--flows` for the busiest
translated flows. Allocation per completed event job is reported alongside timing.

Immutable event dependencies and command metadata compile once. Pending deadlines
use an ID index rather than repeated outbox scans. Public saved-state entry points
still validate caller data; cursor reuse belongs to the detached transaction and
does not authorize stale caller-owned state. Particle state and sprite animation
timelines compile to C# data when their source commands/assets arrive, avoiding
per-particle and per-frame Godot dictionary conversion.

Engine-only contracts are maintained in the addon repository: native contracts,
durable engine contracts, imported-event clocks/receipts/dependencies, field
movement/logical-camera contracts, and rig/dialogue/audio presentation contracts.
Run these from the independent engine project, which builds their managed hosts.
`scripts/event_performance_contracts.tscn` additionally enforces repeated-predicate
and primitive-mutation allocation budgets, linear pending-command allocation
growth and a warmed dormant-catalog budget without game data. The shared runtime
retains settle queue capacity while clearing all candidates between transactions;
rollback/retry and independent-state contracts guard that reuse. These isolated
budgets do not establish full battle-frame performance. Settle allocation includes
its nested mutation allocation, so those diagnostics must not be summed.
Presentation argument paths are retained as immutable program bindings while
each emission samples live world values and independently copies container
arguments. Engine contracts cover parent replacement, missing-source rollback
and retry after a cold load. Paired encounter checks retain each mode's timing
and allocation summary as well as comparing source-state traces.
Fixed counted particle fades compile to the shared character animation timeline,
including saturated source RGB steps and optional fixed heading cues. Random
initial colours and waits still consume the original game RNG in native event
order. Cancelling or completing a controller retires its cue clip before pooled
actors can be reused. Literal and retail-particle clock checks compare every
source tint step and final RNG state.
Shared queue conditions factor request/actor/animation guards outside target
alternatives. Hidden, unselected target markers also have a guard independent
of roster data. These preserve the Boolean conditions while allowing the engine
to keep dormant programs asleep during unrelated stat or reward updates.
Imported battle programs explicitly disable instruction-level transition journals.
Their arithmetic and branch nodes remain ordinary WoL events. The engine executes
unobservable automatic regions directly, preserving waits, cancellation, observers,
RNG and command argument capture. It retains validation certification with frozen
compiled operation owners, avoiding first-use schema decoding during a hit or
reward. Node scheduling starts from active flow cursors; ordered lifecycle
selection retains catalog order while its dirty-membership set needs no sorting.
Sprite header dimensions and their scaled values live in `battle_frames`, outside
the canonical roster. Updating a drawing must not invalidate HP, identity or EXP
conditions through party-slot aliases. The encounter checks verify live original
frame heights, targeting, canonical roster identity and return to the retained field.
Mutation validation reads live contexts through scoped leases. Transition
destinations retain their original native string values in compiled program
metadata, preserving saved node strings without repeated conversions. Engine
contracts cover mutable touched paths, malformed contexts, cold receipts and
rollback alongside these allocation budgets.
The presentation contracts cover particle prewarm, fading, lifetime drain and
steady-state allocation, alongside the source-clock presentation checks.
Character timelines retain native name tokens and instant-animation metadata;
animation-change callbacks invalidate stale playback state. The field contracts
also check directional phase preservation and bound warmed single-frame playback
allocation. The encounter profiler includes UTC combat bounds for external
allocation traces, keeping scene loading and program compilation outside the
measured gameplay interval.

Mountain field17 is installed as a separately validated component. Its owned-disc
check covers initialization, player movement and the bird-seed interaction’s
seven-point, nonlethal HP cost. It is not connected around the unfinished
Mountain Path: that approach still requires its remaining events and battles.
Kernel HP/EP records persist across scene and world-map travel. Recovery restores
all eleven character records; field damage selects the current party slots.
The synthetic value check also executes live item-count queries, stack removal,
missing-stack behavior and changing item selectors through the native event
runtime. Mountain event translation supports variable facing, absolute XYZ flight
with source deadlines, and active sound panning without playback restarts.
Mountain Path's embedded modeled sprite effects are also converted offline:
geometry and textures use the shared mesh/material importer, while authored
position, rotation and scale samples become WoL transform tracks. Parent
animation cues retain spawn, protection and cleanup timing. Modeled children
use the source's unclamped vertical integration, independently of walking
sprites. Field flag `0x400` is retained as a flag; it does not imply shadow
visibility. Flag `0x800` suppresses mecha and existing shadows.
The private candidate supports `--assets-root=/absolute/installation` and
`--path`, `--interiors`, or `--story` in the mountain test below. Path rendering
checks include the live player and native modeled effects. The full route
remains gated by game menus and normal encounter integration.
Music rendering allows up to fifteen minutes to find two authored loop
boundaries; it exits as soon as the boundaries are observed. The Mountain Path
track needs approximately six minutes of audio for this check, exceeding the
previous five-minute guard.

```sh
.venv/bin/python tests/validate_field_values.py
godot-dotnet --headless --audio-driver Dummy --path . res://tests/validate_mountain.tscn
```

The owned-disc enemy sprite check converts the two enemy types used by Mountain
Path encounters into native base clips, including shared atlas references
and authored changes to drawing scale. It prepares and verifies character assets;
it does not establish playable normal combat. `XENO_ARENA_TEST=1` additionally
stages the original encounter5 formation, terrain, panorama and cloud texture,
with Fei loaded through the source party-file mapping. Source battle sprites use
world-X profile facing rather than field-camera direction selection, with native
mirror calibration kept separately for the two enemy drawings. The cloud
plane uses source height, tiling, scroll and a sampled pitch-warp curve; native
colour bands and full retail projection/pixel parity remain unverified.

```sh
.venv/bin/python tests/validate_mountain_enemies.py /path/disc1.bin
XENO_ARENA_TEST=1 .venv/bin/python tests/validate_mountain_enemies.py /path/disc1.bin
# Render inspection uses the same check on an isolated display:
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- env XENO_ARENA_TEST=1 XENO_RENDER_TEST=1 XENO_CAPTURE=/tmp/xeno-enemies.png .venv/bin/python tests/validate_mountain_enemies.py /path/disc1.bin
```

Mountain enemy turn decisions now have an install-time native compiler.
`BattleAssetImporter.enemy_decisions()` selects the encounter's original turn
subentries, retains reachable conditional clauses beyond early returns, and
emits WoL predicates/effects with a selected-turn gate and completed-plan receipt.
Persistent enemy variables remain separate from the reset 32-entry action plan.
Target checks use live party rows, mounted state, visibility and status flags;
random target retries preserve the original low-byte modulo draws and seed.
Unknown reachable instructions fail conversion. Semantics currently follow
Noah's enemy-script implementation; this is not a claim that every enemy opcode
or the whole retail battle system has been independently verified. The zero-mask
row-count edge reads beyond the eleven source slots in Noah; the graph requires
an explicit slot11 row from its host. Synthetic cases supply that row, without
claiming its retail memory value is known.

The isolated decision transaction explicitly uses WoL's existing 1024-transition
budget: source target retries can exceed the default 128 transitions. This does
not change the field clock or run enemy decisions every field tick. The owned-disc
check covers complete plans and RNG states for both mountain enemy types across
64 seeds and six party-state cases, plus installer catalogue activation. Ordinary
CI runs synthetic cases without discs. Decisions are not yet wired to playable
normal combat: ATB, player menus, remaining damage calculations, counter/death routines and presentation
of the generated action plans remain work for the battle integration.

```sh
.venv/bin/python tests/validate_enemy_decisions.py
.venv/bin/python tests/validate_enemy_decisions.py --owned-disc
```

`BattleRulesCompiler.from_disc()` now links the encounter's decision catalogue
with native damage-result application and its referenced drain attack. Reachable
attack indices are recorded during source-plan conversion; the linker loads those
records from directory12/file3 rather than assigning invented attack strengths.
It identifies ordinary damage calculations still pending in its source metadata.
The caller must supply live battle slots and formations; this component does not
enable campaign entry into normal combat yet.

The HP/EP/fuel application graph preserves the retail result types, death bits,
enemy formation count/member removal, healing limits and UI change flags. It is
checked against the original US `80085618` function, including calls to the
original formation-removal routine `800883ac`. Retail signed intermediate reads
and unsigned storage/healing comparisons differ from Noah in some boundary cases;
the graph follows the executable. Formation rows must be valid source rows0–7.

The mountain insect's HP drain uses result-kind3, which Noah leaves unimplemented.
The converter implements the US handler `80095d4c` directly: one full 15-bit RNG
roll, inclusive accuracy, the selected maximum-stat fraction, paired drain/heal
results, and EP-drain immunity. Defined HP/EP/leave-one-HP selectors are checked;
undefined selectors fail conversion. The owned-disc test runs bounded copies of
the original functions in Unicorn as an offline reference, comparing results to
the native WoL graphs. Original instructions and emulation are not installed into
the game. The converter verifies the US overlay hash before linking these rules.

```sh
.venv/bin/python tests/validate_battle_rules.py
# Additional owned-disc reference check requires the optional Python unicorn package:
.venv/bin/python tests/validate_battle_rules.py --owned-disc
```

Ordinary on-foot physical damage now has a native calculation graph checked
against US `80094ee4` and its original hit/stat/element helper functions. It keeps
full 15-bit RNG rolls (distinct from the enemy AI's low-byte draws), misses,
guarded hits, buffs/debuffs, desperation, temporary stat breaks, weapon-element
weakness/resistance/absorption, variance, minimum damage and the 9999 cap. Integer
widths and division order are explicit. The owned-disc check covers all three
common mountain physical strengths and Fei's seven source basic records across
seed/status cases, plus the linked installer catalogue.

The linker now includes the referenced mountain physical records alongside the
drain and result-application graphs. Pass `party=[0]` to include Fei's basic AP
attack records against this encounter's enemies. Learned deathblows and special
commands are separate; other player characters have not been linked here yet.
This handler accepts ordinary physical records without weapon-component or
explicit element/break selectors. Gear participants and alternate class handlers
4/7 leave the request unacknowledged, allowing the battle host to reject an
unsupported request without applying an incorrect result. Live battle slots
supply the canonical stat/status fields; this linker does not fabricate them.

```sh
.venv/bin/python tests/validate_physical_damage.py
.venv/bin/python tests/validate_physical_damage.py --owned-disc
```

The linker additionally compiles the on-foot post-result handler `800946f4`.
It retains conditional status-clearing rolls, damage/healing inversion, healing
multipliers, copied-back damage, command restoration and the source exact-HP
counter. Native receipts order calculation, post-result reactions and HP
application; a calculation cannot restart while its post-result graph is running.
The owned-disc check compares both stages and their final RNG state to the retail
functions. Fixture catalogues are pooled and reused across cases to exercise the
same immutable graph against changing battle states without duplicating it in
fixture memory.

`pending_post_attack_rules` is false for the linked records. Pre-hit counterattack
dispatch, enemy reaction/end-turn execution in the live host, action-plan
consumption/presentation, turn scheduling and player menus remain pending (`pending_reaction_and_end_turn_host` stays
true). Ether-specific reactions and other special handlers remain outside this
conversion. These are verified battle components, not a playable mountain
encounter yet.

The campaign remains incomplete beyond the installed opening/Lahan/world-map
milestone. Mountain Path events and battles, remaining village interactions and
later progression still require chronological implementation and verification.

The game runs authored ticks independently from monitor refresh. Under heavy CPU
load event execution can still exceed its source-tick budget; a roughly 60 FPS
renderer does not guarantee a real-time logical clock. Further event CPU work is
tracked separately from the completed C# language migration and functional route
checks.

GitHub Actions always runs the offline conversion contracts. A workflow token
for Xeno cannot read the private engine repository. Configure the optional
`WOL_ENGINE_READ_TOKEN` Actions secret with read access to `RakuenSoftware/wol-engine`
to enable the pinned native/C# build and source-clock checks in Xeno CI. Without
that credential, those steps are visibly skipped and the job summary states why;
the shared engine still has its own independent managed/native CI.

Enemy decisions retain distinct turn, reaction and end-turn program entries.
Missing optional entries remain absent. The battle catalogue gates each phase
independently and publishes `ready_slot` plus `ready_program` when complete.
The converter also lowers committed contexts to `battle_ai.plan` records and
publishes `plan_length`. These records name each action and retain distinct
`damage_record`, signed animation, name index, signed argument, target mask and
low-byte delay fields. The host can consume semantic requests without decoding
source byte offsets or confusing an attack record with its animation. The
owned-disc check compares these records across the existing decision matrix.
The Mountain Path insect's end-turn script reads its current normal HP and
retains the attack-descriptor registers; its exact dead/descriptor condition
replaces both original item drops. This is not a separate death script.
The owned-disc decision check also tests alive/dead HP boundaries, descriptor
combinations, normal-HP mask selection, item-drop writes and lifecycle dispatch.
Encounter scheduling, interactive action playback and results remain required
before these catalogues are admitted into the playable campaign.

The native rules linker also includes Citan's seven basic attack records.
Their calculation and linked post-attack paths are checked against the retail
routine separately from Fei's records. The readiness catalogue consumes explicit
`battle.time_request` updates, guarded by `battle.time_enabled`, and acknowledges
`time_completed`. Source ticks are independent from render cadence. Live slots
supply `readiness`, `readiness_ready`, `readiness_half`, and `stop_ticks` alongside
normal statuses. Slow, speed-up, Stop, sleep, hold, empty slots and unavailable
slots preserve their retail behavior, including byte-wrapped Stop durations and
signed low-word readiness comparisons. The native turn cycle connects these
clock and selection requests; audiovisual action playback remains a separate
acknowledged boundary.

```sh
.venv/bin/python tests/validate_battle_readiness.py
.venv/bin/python tests/validate_physical_damage.py --owned-disc
.venv/bin/python tests/validate_battle_rules.py --owned-disc
```

Readiness reload and startup ordering also execute as native rules.
`battle.reload_slot` requests a delay calculation; `reload_completed_slot`
and `reload_value` publish the result. Party delays retain signed action
modifiers and select character/Gear agility, while enemy delays use normal
agility. The source byte return and RNG modulo-eight displacement are retained.
`initialize_request` initializes occupied/empty timers, clears readiness and
half-speed latches, builds the eleven-entry order with rejected duplicate draws,
applies enemy startup flags, and offsets current timers to the earliest turn.
It acknowledges `initialize_completed` and leaves time progression disabled.
`select_request` selects the first ready actor in circular order, returning
`active_slot` or `-1`, updating the cursor only after selection, and acknowledging
`select_completed`. The lowest-countdown presentation-facing routine does not
choose the gameplay turn.

`BattleRulesCompiler.turn_cycle` connects initialization, source ticks, ordered
selection, player AP/chain initialization, enemy decision requests and timer
reload in native event flows. The installed catalogue starts with this cycle
disabled; `battle.start` enables it. `battle.tick` publishes the current actor
presentation tick, and `battle.turn_clock` requests one source update for each
new tick while time progression is enabled. Display cadence does not drive it.

`battle.enemy_turn.<slot>` snapshots the converted semantic plan, then waits
for `battle.action_queue.plan_completed` to acknowledge `plan_requested`.
That boundary lets the calculation leaf prepare the entire original queue,
including its ordered HP/EP application, before audiovisual playback presents
the results and changes poses. Each action increments
`requested`; its playback leaf sets `completed` before the next action is
published. The turn owner requests normal enemy programs and post-player-turn programs
separately. Original script3 runs after a player turn for affected enemies with
that entry; dead enemies require the source status34 bit0800 permission. It
does not run merely because an enemy finished its own turn. Both program kinds
pass through the same calculation/playback boundaries.
The actor-clock delay leaf preserves paused actor time and a following-update
boundary for zero delays. This delay sequencing follows the Noah port's
`processBattleAnimation` logic; it is not yet a separate owned-routine timing
comparison. The lifecycle test supplies the unfinished calculation/render leaves
explicitly and also checks that changed source plans cannot alter a snapshot.

The action host acknowledges `battle.cycle.turn_requested` by setting
`turn_completed` after its movement, attacks, reactions and end-turn contexts
finish. Until then, source timers remain stopped. A finished cycle publishes
`victory` or `defeat`; it does not award rewards or resume the campaign itself.
The isolated turn-cycle test below supplies explicit fixture-only playback
completion. It does not exercise the installed campaign encounter handoff:

```sh
.venv/bin/python tests/validate_battle_turn_cycle.py /path/to/disc1.bin
```
The optional executable argument executes the complete original loader and its
original random-range routine for comparison, alongside the battle overlay:

```sh
.venv/bin/python tests/validate_battle_readiness.py --executable=/path/to/owned/SLUS_006.64
```

The owned-disc world-map check supports `--mountain` with an installation that
includes field15. It walks around the original Lahan terrain obstruction,
enters Mountain Path through source entry2, and walks its southern exit.
At early progress this returns directly to Lahan entry8; the source does not
return to World at that point. The intermediate story branch returns to burning
Lahan, and the later branch requests World entry2 after the World configuration
changes. Configuration0 defines only indexed spawn1; configuration1 also defines
spawn2. Do not treat that later request as a missing early-map spawn or override
it with an inferred saved-position restore. World handoff operands retain their
immediate/variable flag bits and the complete sixteen-bit yaw sentinel.

```sh
godot-dotnet --headless --audio-driver Dummy --path . res://tests/validate_worldmap.tscn -- --installation=/path/to/installation/ --mountain
```

Attack audio conversion supports `character_sound` (character ID *256 + local
sound ID) and on-foot enemy `sprite_sound` resources. Fei and Citan's basic
fragments use directory2D's sprite mapping plus17. They retain resident bank0
and load the embedded sample/voice bank alongside it. Common on-foot sprite
sounds use directory2C/file3 and its action-path bank from file7. Installation
jobs accept additional sample banks in the same original driver instance;
gameplay still receives ordinary replaceable Ogg streams. Provenance records
include every loaded bank digest. The owned-disc check renders thirteen Fei/
Citan sounds, a common enemy sound, and a resident looping effect, then decodes
all fifteen streams and verifies nonempty audio and loop metadata.

```sh
.venv/bin/python tests/validate_character_attack_audio.py /path/to/disc1.bin
```

Battle sprite indexed instructions use the battle-specific C8 dispatcher,
then the generic operation handler. Indexed A0/A5 now preserve signed fixed-point
speed, including inherited child speed and horizontal stops. E5, AC and C4 use
the low byte of the original fifteen-bit RNG result; spread is quantized before
angle conversion. Native component motion updates preserve vertical velocity.
Clearing owned effects also stops their linear motion. The owned-executable
check compares 590 native cases against retail movement, subroutine, sound and
result-branch handlers. Sprite calls/jumps/returns are expanded offline. External
literal locals retain CC/DF addressing across calls. Source B9/B0 sounds
use a native channel pool, while E8/4F retains a separate primary channel.
The F8 result branch groups damage kinds 4 and 7, as the retail handler does;
the linker must supply an explicit result variant. Converted global sprite-queue
delays use the shared actor presentation clock. Native timeline predicates hold
all event offsets while that clock pauses; actor motion and animation pause with
it, while the camera continues. The scene adapter publishes the shared actor tick
as a fact. The real
opening route is checked headlessly and on an isolated rendered display.

```sh
.venv/bin/python tests/validate_effect_movement.py --executable=/path/to/owned/SLUS_006.64
.venv/bin/python tests/validate_sprite_clock.py
```

Child effects retain inherited render modes and can snapshot their parent sprite's
unmodified subgroup origin. Four owned-executable probes verify fractional parent
positions for these attachments. Subgroup transform writers remain gated until
their offsets and drawing changes are translated together.

Field conversion identifies the original movement surfaces separately from the
last camera mesh. The shared engine preserves the active surface while walking,
selects eligible overlapping surfaces during jumps, and applies actor layer and
material masks independently. A bounded owned-overlay check supplies geometric
hits to the retail layer selector; shared contracts exercise native bridge
geometry, exclusions and coplanar priority. This does not validate the original
GTE walker or reproduce slope sliding physics.

```sh
.venv/bin/python tests/validate_field_layer_selection.py /path/to/disc1.bin
.venv/bin/python tests/validate_field_values.py
godot-dotnet --headless --audio-driver Dummy --path . res://tests/validate_mountain.tscn -- --assets-root=/path/to/private/candidate --traverse
```

The traversal check first runs Alice's source scene to obtain progress eight,
then walks and jumps from Mountain Path's south entrance to Citan's area using
player input and the original exit event. It continues through the meal, Citan
conversation, music box and night scenes. The prerequisite requires Alice's
fields nine/twelve and the progress-eight return catalogs; field twelve also
requires its animated texture patches. Gold instructions retain unsigned source
operands, the 9,999,999 ceiling, and subtraction's zero floor. Native value tests
cover those boundaries. Normal encounters and their playable battle host remain
unfinished; passing this traversal check does not establish combat completion.

`--descent` checks the night return from the north entrance through the lookout
scene and back to Mountain Path entry three. Field frames publish the original
integer player-coordinate globals with their declared signedness. Regular
scripts begin after initialization commands have placed the party and the first
frame has sampled those positions. This prevents the lookout's Z threshold from
reading a stale zero during initialization. Field Gear animation requests use
the original locomotion mapping (explicit IDs16+ select programID-16), and the
rig importer accepts the scene's requested animation programs. The private
candidate needs Weltall program12 and resource8/program7 for this scene.

Battle effect locals use the retail sixteen-byte stack: B8 reserves bytes,
loop counters shift indexed operands, and a call pushes three return-address
bytes. The movement check now compares 750 native cases with the owned handlers,
including four-local allocations, loop-relative reads and reads across calls.
Uninitialized/return-address reads, stack overflow and unbalanced subroutine
locals remain conversion errors.

Random particle durations and saturated runtime RGB values remain native WoL
graph branches. Those finite effect trees retain their graphs instead of being
flattened into incorrect fixed offsets; every retained wait uses the actor
clock. Static effect trees continue using compact timelines. Shared sprite
color components preserve other tint channels, and grounded motion accepts
restitution with subgravity settling. The owned Fei hit-particle check runs its
actual controller, verifies twelve fade steps and its random final wait across
three seeds, and checks the complete RNG sequence. It does not establish complete
attack playback: rotations, directional frames and other unconverted attack
instructions still gate encounter installation.

```sh
.venv/bin/python tests/validate_sprite_clock.py --disc=/path/to/disc1.bin
```

The normal-battle rules package also imports the kernel's combat stats and AP
per turn, enemy base records, hidden flags, and formation membership. A bounded
probe runs the owned enemy loader with memory-copy/zero callbacks supplied and
compares six encounter layouts (1,536 field assertions). This checks enemy
record loading, rather than the complete battle initialization. Battle entry
now binds live membership to canonical entity references through native events;
the low-level source fixtures still supply explicit initial formation data. Basic attack-selection actions consume AP and use the original chain
table at retail address `0x800c34b4`; 48 valid selections and 15 rejected actions
run through native transactions. Their phase remains gated from campaign entry
until the combat host and presentation are connected. These checks do not make
normal battles playable yet.

```sh
.venv/bin/python tests/validate_battle_state.py /path/to/disc1.bin
```

Battle-effect inheritance and cleanup validation uses the original executable as
an independent reference for child facing, header-controlled motion/rotation,
signed doubled scale deltas, 16-bit wrapping, and forward/backward frame steps:

```sh
.venv/bin/python tests/validate_sprite_clock.py --disc=/path/to/disc1.bin --executable=/path/to/owned/SLUS_006.64
.venv/bin/python tests/validate_effect_movement.py --executable=/path/to/owned/SLUS_006.64
```

Native flows retain effect ownership and protection across cancellation; cleanup
retires motion, attachments and busy counts. Rectangle effects ignore transform
block instructions. Source opacity, packed frame flips and partial axis changes
survive subsequent styles. The modeled-child field converter uses the same
verified doubled scale increment. These checks do not establish normal battle
playability: attack trajectories and the normal battle host remain
required before encounters can be enabled.

The same sprite-clock check exercises signed battle jump impulses and a native
`actor.motion_wait` apex barrier. Barrier receipts carry the actor presentation
tick so a following authored wait starts at completion, including when the host
processes receipts before its next world clock snapshot. Shared field contracts
also check that actor pauses and cancellation preserve the barrier lifecycle.

Battle interface resources are installed from the common battle bank alongside
arena assets. `BattleAssetImporter.install_interface` also exports them for a
normal encounter package: original glyph IDs retain each quad's offset, UV,
size, palette/page, and flip flags. Cropped texture decoding shares the field
texture importer and avoids reading unused pixels beyond VRAM's right edge.

```sh
.venv/bin/python tests/validate_mountain_enemies.py /path/to/disc1.bin
```

This checks all 234 original glyph entries and 1,558 quads, then loads and draws
the damage digits and Miss glyph using native textures. The isolated arena
render command above includes that preview. Exporting the interface does not
yet connect normal battle controls to campaign encounters.

The interface export also preserves 26 original menu states, 19 layout tables,
16 command loadouts (including pointer aliases), and the three alternate
command templates. `battle.menu` takes a menu index, a 28-byte glyph mapping,
and the original 16-bit disabled-command mask. The game adapter expands these
into shared `screen.quads.show` commands in the fitted source canvas; it owns
no separate renderer or turn rules. `screen.quads.close` retires the menu by key.

```sh
.venv/bin/python tests/validate_battle_display.py /path/to/disc1.bin --executable=/path/to/owned-retail-executable
```

This also executes retail menu routine8008d598 across all 26 states, three
loadouts and enabled/disabled masks (156 cases). The native adapter must match
emitted glyph positions, packet order and RGB values. The source formatter is
a bounded callback; this does not establish full PS1 GPU semi-transparency
parity. The normal turn/action host and player input remain separate work.

Returning field battles are a separate handoff from the opening cutscene's
explicit return destination. Retail primary opcode71 starts the selected battle
and advances three bytes; FE7F polls its pending flag and yields. The burning
Lahan progress16 script starts configurations2 and3 this way. Its complete
native field catalog now converts without unsupported instructions.

```sh
.venv/bin/python tests/validate_field_battle.py /path/to/disc1.bin
```

The check executes the owned readiness gates and pending wait, then verifies
that a native battle receipt continues the same invocation. Conditional waits
retain separate continuation nodes. This is a compiler/runtime contract check;
the campaign battle host still needs normal combat controls and configurations2/3
before the return sequence can be played end to end.

Returning battles retain the actual field scene and native event runtime through
shared `SceneManager.SceneChangeMode.Suspend`/`Resume`. Camera, actors, source
clocks, pending receipts and invocation position survive the modal transition.
Campaign results merge back before the original handoff receives completion.
Audio receipts remain with their owning field while it is suspended; retired
scene receipts are discarded.

```sh
.venv/bin/python tests/validate_field_battle.py /path/to/disc1.bin --assets-root=/path/to/private/mountain-install
```

The optional installation check suspends a real Lahan scene for a synthetic
native battle, then verifies its identity, frozen clocks, camera, campaign
results, pending audio receipt and source continuation. Set `XENO_RENDER_TEST=1`
and `XENO_CAPTURE=/tmp/xeno-resume.png` inside an isolated gamescope session to
check rendering across retirement and resume. This fixture verifies lifecycle
integration, rather than claiming the normal combat host is complete.

Battle sprite landing waits use native `actor.motion_wait` ground clearance on
the selected arena layer. The owned handler check includes positions just above,
at, and below two source floor heights. The sprite-clock check runs a complete
jump through apex and landing, followed by its authored delay. Texture-transfer
refresh opcode93 preserves the baked native frame: admitted controllers cannot
create subgroup transforms, and subgroup rotation remains a conversion error.

Damage-display timing and formatting are native battle rules. Original digits,
EP/fuel labels and Miss quads use shared world-anchored screen overlays. The
rules consume pending source amounts, replace active displays, and reproduce
motion, hold, fade and deletion on the actor clock. Sprite effect instruction8B
requires an explicit native damage-display request path during conversion.

```sh
.venv/bin/python tests/validate_battle_display.py /path/to/disc1.bin --executable=/path/to/owned/SLUS_006.64
```

The owned CPU check executes the original formatter and display callbacks for
all12 kinds in both directions, plus pending-slot dispatch ordering. Native
checks include active replacement, packet order, original glyph layouts and
cleanup. Use `XENO_RENDER_TEST=1` and `XENO_CAPTURE=/tmp/xeno-damage.png` in an
isolated gamescope session for the arena presentation check. Allocation,
packet emission and deletion are bounded test callbacks; the separate total
value display is outside this comparison. Normal encounter controls, reactions
and battle completion still require the campaign host.

Group-zero sprite rotations CD/CE/CF retain independent X/Y/Z angles and apply
Z, then Y, then X in the shared billboard shader. Native inheritance snapshots
all three axes and survives blend changes. The sprite-clock executable check
compares combined-axis increments and absolute assignments, mirrored and
unmirrored. Retail CD does not reverse X rotation when facing is mirrored;
CE and CF do. This is a verified difference from Noah's current CD description.

On-foot basic attack playback uses the same effect compiler. The isolated check
loads the original Fei/Citan attack banks, all seven basic programs for each,
normal/miss/critical result variants, and the four hit reactions they request:

```sh
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin
```

`serial_actor_pool=True` gates each pool until its last child retires. Pooled
children bind their parent at spawn time; identical native programs on the
same pooled actor share one definition. Fixed-frame color fades, optionally
turning each step, retain their source counted loops as native graph cycles.
`finalize` prunes unused private storage and applies one identifier mapping;
the opening cinematic uses this same export path. Packed frame styles keep
their bank's asset identity during installation. Pooled controllers initialize
private scratch values at entry and retire them at completion; dormant
controllers retain only their request/completion envelope and spawn bindings.

The fixture verifies 42 attack/result combinations, task retirement, body
restoration and original glyph playback. It deliberately supplies a fixed
attachment extent, and excludes audio rendering and approach/return movement.
It does not establish normal encounter controls or complete battle playability.
Set `XENO_RENDER_TEST=1` and `XENO_CAPTURE=/tmp/xeno-basic.png` in an isolated
gamescope session to inspect the original drawings and effects.

The shared rules bridge retains at most the current mutable world argument
per thread and call family. Native argument values have explicit lifetimes;
weak-key caches remain for immutable program references. Read dependencies
use ancestor/descendant indexes during catalog construction. Shared imported
and performance contracts verify invalidation, recruitment, in-place ownership and a
bounded retired-state retention case without explicit collection.

`AdvanceTicks`, `Dispatch` and `CompleteCommand` use `validatedInput: true`
only for a live, previously validated runtime result that the caller has not
edited. Game input and presentation acknowledgements execute synchronously,
preserve the scheduler's dependency revisions and do not copy the world.
Cold saves and caller-edited states require default full validation.
Blocked event steps are woken through shared-engine dependency indexes rather
than rescanned after unrelated transitions. Command-only template blocks retain
the current instance's argument capture and stop at state writes and waits.
The battle adapter reuses immutable slot-address paths while reading the live
roster; it does not retain a second combatant state.

Live event consumers use `CurrentState` after a successful public operation.
It contains the same saveable state as the result envelope while preserving
the managed flow cursor identity. The caller owns that dictionary lifetime;
failed operations stop execution and report the live partial state. Command presenters release
borrowed argument wrappers after presentation and copy retained commands.

Mountain enemy playback checks use the same on-foot compiler and native runtime:

```sh
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy-alt --voices
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy-alt
```

These cover both original enemy banks, their six attack animations, Fei/Citan
reactions and 36 result/target combinations. Enemy decision exports preserve
separate damage-record IDs, animation numbers and context kinds. Common child
effects select their own sprite bank. Target jumps read separate X/Z coordinates
as verified against retail handler `800c1674`; Noah currently repeats X there.
Shared motion captures a destination and launches from a discrete flight time.

Source proximity callbacks become a native monitor plus interruptible flow
branches. The monitor uses the captured destination, quantized 3D distance,
a strict radius and increasing-distance fallback; callback entry waits until
the next source tick. A retained animation loop stays a native graph cycle.
`cancel_wait_on_end` opts flows into retirement of outstanding wait receipts.
The game presenter retires matching physical barriers and acknowledges their
cancellation; the checks reject stale motion and proximity barriers.

These playback fixtures still use explicit attachment extents and omit audio
rendering. Party reaction voice banks are explicitly disabled in the enemy
fixture; enabled/unknown banks remain rejected. They do not establish a complete
normal encounter host, rewards, player controls or campaign encounter entry.

On-foot travel-pose checks share the same attack library and source-clock driver:

```sh
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --movement
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --movement --enemy
```

The twelve cases cover approach/return poses for Fei, Citan and both mountain
enemies, ground contact, destination restoration and wait cleanup. The caller
supplies a travel destination; full encounter route selection remains separate.
Directional frame tables and their cursors become original per-view frame
samples. The shared renderer supports fixed world sheets and per-animation
2/4/8-direction counts. The owned-executable check compares 64 direction cases
against `800223b0`, including table mirrors and the distinct view modes.
Attack checks also load the travel clips to exercise shared bank definitions.

Runtime RGB byte updates use one native mutation batch per source operation.
Signed byte deltas saturate through existing integer primitives; intermediate
unsaturated components are private to that batch. The movement arithmetic check
includes 42 RGB boundary cases compared with the owned retail handler, and the
sprite-clock check retains full original particle fade curves and RNG waits.

On-foot attacks, reactions and travel poses keep the logical combatant attached
to its active playback body. Targeting and later hit attachments therefore read
the current pose rather than the old formation position. Completion restores
the original drawing and detaches the logical actor; the playback checks verify
both live ownership and retirement across player, enemy and movement cases.

Enabled C3/56 character voices use the original common sprite sequence and
resident-plus-voice sample banks. The native flow preserves the enable gate,
source-slot seen mask and character9→2,10→6,8→15 remapping. Attack roots clear
the seen mask for a new action; repeated callbacks within it emit one voice.
`validate_effect_movement.py --executable=...` compares 72 callback cases with
the owned implementation. `validate_character_attack_audio.py` now decodes 17
sounds, including Fei/Citan voices82/84. The enemy playback fixture still strips
sound presentation; the audio check renders those banks separately through the
original sound driver. These checks do not establish a complete encounter host.

BC/94 hit attachments are checked against retail80020578. That implementation
uses the full unsigned core38 extent and reads the target's signed integer XYZ
words before applying the vertical offset. Noah's half-extent transcription is
incorrect for this build. The conversion uses native snapshot quantization with
floor/ceil/floor axes after reflecting source Y. An `extent_path` in supplied
target geometry binds the live extent through ordinary native mutations;
fixed `height` geometry remains an explicit fixture fallback. Eight owned-code
cases verify the extent and coordinate behavior, alongside shared attachment
contracts. Installed original frame records retain `source_extent` from their
header so the normal host can supply frame-dependent values without reading
source sprite bytes at runtime. The normal battle adapter follows the logical actor's live pose attachment to
read that metadata from the current drawing. It snapshots the fixed-point scale
alongside it, before completion callbacks can change poses, and sends both in
`battle.tick` facts. Native mutations calculate core38 as
`header_extent * source_scale / 4096`; axis deformation does not replace the
uniform source scale. `extent_path` and `source_scale_path` connect playback to
these fields. An additional `battle.frames` capability exercises the same
calculation separately. Normal encounters remain gated by their action host.

```sh
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy-alt --voices --live-extents
.venv/bin/python tests/validate_battle_state.py /path/to/disc1.bin --executable=/path/to/owned-retail-executable
```

The second check compares 36 header/scalar combinations with both retail sprite
upload paths (8001d5e4 and 8001dce0). Live-extent playback also requires the game
to publish actual nonzero original-frame metrics and retire all pose bindings.


Enemy queue preparation invokes shared physical, drain, post-result and damage-
application flows through request/completion counters in the same source tick. It computes all targets before applying each attack,
then snapshots damage and before/after HP, EP and death status for that queue
entry. Later attacks see earlier changes. Eighteen additional owned-handler
checks cover successive hits, multi-target order, drain success/failure,
reflection and lethal first hits, including final RNG state. This is preparation
logic; hit callbacks must not apply these HP/EP changes again.

`BattleCinematicCompiler.link_on_foot_queue` binds prepared single-target enemy
attack entries to their installed native sprite roots. It restores only the
prepared display packet, faces the combatants, and acknowledges the entry when
its root and child/reaction tasks have retired. The `--prepared` playback check
runs two successive real calculations per case and asserts unchanged prepared
HP/EP/status after playback. Both mountain enemy families pass (40 cases), and
the second family also passes an isolated GPU run. With a movement library it also runs original intermediate approach
waypoints, final target approach and the return to the updated formation home.
Names, camera, player controls, rewards and campaign encounter entry remain
pending; normal encounters remain gated.

```sh
.venv/bin/python tests/validate_battle_turn_cycle.py /path/to/disc1.bin
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy --live-extents --prepared
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy-alt --live-extents --prepared
```

On-foot battle state retains original home positions and the intermediate
waypoints/landing poses selected by the arena's row-pair tables. All 16 mountain
row pairs match the owned retail initializer800877e0. These records are imported
from the user's disc; they are not straight-line replacements for source routes.


The original waypoint travel pose2 is a repeating source drawing program. Its
82 restart lowers to a native graph cycle, interrupted by a horizontal
overshoot barrier. The shared barrier API owns axis projection and quantized
distance; the game supplies the original travel program. Poses2/3/4 pass nine
Fei/Citan/enemy movement checks with live frame extents, destination grounding
and complete task/attachment cleanup. Both travel setup and the original
callback face the captured destination. The optional movement library connects these route records to the enemy
queue. Cross-row playback checks require visiting each original waypoint and
returning to the home established by source formation relocation.


Queue preparation captures the pre-relocation route and updates formation rows,
member masks and home positions at the source boundary. Forty additional cases
match retail80087edc, covering same-row skips, capacity, member holes and the
low-byte flag that suppresses relocation. The native turn/queue check now has
76 cases. Cross-row choreography passes both enemy families (40 playback cases,
two calculated attacks each), including an isolated GPU run for the second.

```sh
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy --live-extents --prepared --choreography
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --enemy-alt --live-extents --prepared --choreography
```


Queued on-foot attacks preserve the source destination established by the
approach. A sprite root resets its transient motion before playback, then
captures that destination through the existing native motion command. The
choreography linker rejects clips missing this binding. Both enemy-family
checks assert it at each attack launch, in addition to waypoint visits,
prepared damage, return position and task cleanup.


The queue sequencer, calculation graphs and on-foot playback linker now accept
both sides. Fei/Citan basic records use the same preparation and rendering
boundary as enemy records. Forty-eight player calculation cases and forty
player formation cases expand the retail comparison to164. Forty-two player
playback cases also pass approach, relocation, two calculated attacks, return,
prepared-destination and result-preservation checks. Source player approach
captures the route before relocation; the first committed attack relocates its
formation. Player input/turn ownership is still pending, so this does not enable
campaign encounters by itself.

The shared native mutation owner also fixes retained world snapshots during
nested value/seed traversal. The pinned godot-cpp Dictionary move assignment
fails to release its prior reference; explicit Dictionary lvalues select the
releasing copy assignment. The strengthened shared regression fails against the
old library (15,474,944 retained native bytes) and passes the fix (277,832), with
no explicit collection. The isolated Xeno mutation probe stays flat across its
nested writes. A repeated particle-heavy attack probe now settles around598MB
of native memory instead of retaining about250MB per repetition. This fixes
retention; managed allocation and CPU costs still need work.

Playback diagnostics support `--limit=N --repeat=N`, `--idle` and
`--events-idle`. `XENO_GC_PROBE=1` collects only in this test harness to distinguish
retention from collection timing; production does not force collection.


Basic player commands now commit through the native queue owner. The first
attack updates formation membership once; later attacks retain it. AP remains
blocked while playback runs, then input reopens if AP and the target remain.
Final playback or target defeat acknowledges the turn before post-player enemy
scripts run. `battle.target.<slot>` separately queues a preview approach without spending
AP or relocating the formation. The headless phase checks cover these
boundaries, including rejection while another queue sequence is pending.

The `--commit` rendering check invokes the real target/attack capabilities for
Fei and Citan using the three-AP sequences 1+1+1, 1+2, 2+1 and3. All eight cases
pass original waypoints, AP sequencing, prepared destinations, unchanged
calculated results, updated return homes and attack cleanup. The full isolated
GPU run also passes through keyboard/controller input and retires the rendered
scene without tracing. An earlier post-assertion retirement timeout has not
recurred in the traced and subsequent untraced runs; no teardown code change
was made. This verifies capability integration; complete command navigation, target
switching and campaign encounter entry remain pending.

```sh
.venv/bin/python tests/validate_basic_attacks.py /path/to/disc1.bin --live-extents --prepared --choreography --commit
```

Player targeting uses the retail `isTargetValid` status mask (`0xc001`) and
formation-route accessibility byte. Evasion (`status84` bit0x20) remains
selectable and is resolved by hit calculation. The turn-cycle check compares
96 status/row combinations directly against retail code at `80083ff4`.
Individual AP attacks also respect their command-disable bits; rejected
commands leave caller state unchanged.

The normal-battle input compiler binds new presses of Square, Triangle and
Circle to the existing 1/2/3 AP capabilities after target selection. Held
buttons cannot spend AP repeatedly, and presses during playback are consumed
rather than buffered. Simultaneous buttons follow the source priority,
including disabled attacks and direction/cancel precedence. The turn-cycle
check includes these boundaries. Battle startup preserves the installed input
capability and its state instead of replacing it with a button-copy action.
Triangle has a `battle_medium` binding (keyboard Y, controller top button);
the existing Square binding remains keyboard X/controller left button.
Confirm/cancel and directions explicitly include controller bindings alongside
their keyboard bindings; direction input accepts the D-pad and left stick.
The installed Godot defaults otherwise provide keyboard-only confirm input.

`--commit --controls` exercises the application input adapter using keyboard
and controller events instead of calling AP capabilities directly. `--offset=N`
selects a starting playback case alongside `--limit=N`. Installation keeps the normal input owner disabled until the complete
command menu and campaign encounter boundaries are linked.

`battle.targets` now calculates the original target-priority list in native
flows: same-row targets first, with the lowest HP in the preferred group
swapped to the front. All 12 entries and the default agree with retail
`800841e0` across 64 cases. Once an AP attack commits, changing its target
or starting another approach is rejected for the remainder of that turn.

`--commit --controls --menu` opens the original Attack menu through the native
turn owner, renders the disc's command glyphs, then confirms the default target
and begins its preview approach without spending AP. A new attack press after
the approach spends AP. Menu initialization retains a still-valid target from the
actor's previous committed attack; disabled Attack and status bit2 select the
source Chi/Item menu states. Circle-menu navigation now follows the original eight on-foot states and
blocked-command latch. Directional target switching and unused cancellation keep the selection open;
HUD details and the remaining command implementations are still pending.
The existing renderer supplies the quads; no second menu renderer was added.

Native menu entry selects the active actor and target for the shared
`camera.fit` command. Its reference/minimum distances, radius, elevation and
one-eighth source-tick response follow the retail camera setup. The renderer
fits those live anchors through the current HD viewport projection; idle
combatants remain in view instead of retaining the initial arena viewpoint.
The eight keyboard/controller AP cases check their framing before opening
Attack, then exercise the approach and attacks with continuous framing.
Bit-for-bit GTE camera arithmetic and cinematic camera transitions remain
unverified.

Loaded battle projection now uses the retail draw-context origin `(160,164)`,
rather than retaining the boot origin `(160,180)`. A bounded call to retail
`800b8284` captures `SetGeomOffset`; the Godot projection of an optical-axis
point matches that origin within .001 source pixel. The formatter/menu
regression checks pass with this correction. The shared actor-fitting camera now handles native menu entry; other source
camera contexts and cinematic transitions remain pending.


Enemy playback now lowers `show_name`/`hide_name` queue entries into native
flows, retaining their actor-update boundary and clearing displayed slots when
the sequence retires. `BattleAssetImporter.install_interface(include_names=True)`
installs an encounter-set-specific interface (`battle.interface.<set>`) and
local name strips; consumers bind that key in the battle document. The existing
font importer owns the original 13-row raster, source advances and outline.
The owned-disc display check compares all 15 mountain labels, on both packed
text lines, pixel for pixel with retail glyph rasterizer `80034ffc`, and checks
their native canvas position and explicit removal. The surrounding source name
window/border and the enemy-name heading are still pending. These leaves do
not enable campaign encounters by themselves.

Use `tests/validate_basic_attacks.py disc1.bin --enemy --prepared --choreography
--names --limit=1` (or `--enemy-alt`) to exercise a named enemy attack through
preparation, native movement, sprite playback and sequence cleanup. Rendering
checks require the isolated display described above. The turn-cycle suite also
checks show/hide ownership and progression into the following attack.

The shared engine batches ordered dormant lifecycle predicates through its
native rules owner. The controlled dormant-catalog benchmark improves scan
time, but full battle timings vary and heavy effect allocation remains
unresolved. Do not use that optimization as evidence that battle performance
is finished. The display regression has also hit an intermittent native crash
on the .NET finalizer thread; the captured core's original fault is in Godot,
with a secondary JIT fault while handling it. The cause remains under investigation.


`battle.defend.<slot>` sets the source entity flag1 and completes the active
player turn without spending AP or scheduling an attack. The turn owner clears
only that actor's flag at its next turn; intervening actors do not clear it.
The existing physical rules already use the flag for the original guard checks.
Circle-menu navigation and Defend confirmation are native WoL flow branches,
with direction/confirm/cancel priority preserved. `tests/validate_battle_menu.py`
compares 737 command cases against the owned retail handlers selected from the
original dispatch table, including command masks and blocked-direction latches.
This also covers the Item-to-Combo fallback absent from Noah's current Item-menu
transcription. Navigation changes alone do not implement the Item, Chi, Combo,
Call Gear or Escape commands; their execution, menu audio/repeat details and
campaign installation remain pending. `--commit --controls --menu` playback
checks additionally drive Defend through keyboard/controller events and the
original rendered command glyphs.


Mountain enemy death pose21 is now admitted for the two verified enemy banks.
It uses the original drawing/effect programs and keeps the logical body hidden
after its pooled sprites retire. Fei and Citan use their original native pose21 clips, retaining the held
final drawing. Their source voice markers are extracted with the clips and
compiled into actor-clock events; audio remains gated by the original bank
setting. The native
`battle.deaths` flow collects newly dead enemies after hit playback/effects and
before the queued return home, requests all bodies in the batch, and waits for
each linked playback completion. The return leaf waits for that batch. Logical
HP preparation alone cannot start a death during an outstanding attack queue.
Outcome/reward/field-return integration remains incomplete.

`tests/validate_battle_turn_cycle.py` checks queue/effect gates, simultaneous
requests, the last-body wait and the pre-return boundary. The following checks
exercise the installed enemy programs and a lethal AP attack through rendering,
logical-body retirement, effect cleanup and the return-animation barrier:

```sh
.venv/bin/python tests/validate_basic_attacks.py disc1.bin --enemy --death --limit=1
.venv/bin/python tests/validate_basic_attacks.py disc1.bin --enemy-alt --death --limit=1
.venv/bin/python tests/validate_basic_attacks.py disc1.bin --prepared --choreography --commit --lethal --limit=1
```

Use the isolated rendering environment described above for visual checks.
The default installed campaign remains gated from these normal encounters.


Party death playback uses the existing shared sprite timeline and completion
barrier. It waits one source update before starting, retains the pose after
completion, and leaves a dead party member visible. The death batch now covers
party members as well as enemies. `--party-death --voices` imports Fei/Citan's
real voice samples from the owned disc and checks the audio event against each
clip's own marker (Fei after four drawing ticks, Citan at entry), including
exactly one marker and sound command per death. The same check verifies that
both final drawings remain held after further source updates. The lethal
enemy-turn check also verifies prepared HP/status results, hit reactions, the
held collapse, and the enemy return-animation barrier.

```sh
.venv/bin/python tests/validate_basic_attacks.py disc1.bin --party-death --voices
.venv/bin/python tests/validate_basic_attacks.py disc1.bin --enemy --prepared --choreography --party-lethal --names --limit=1
```

This does not implement revival, the defeat screen, rewards or complete
campaign encounter installation. Those boundaries remain unfinished.


After a committed AP attack, Cancel now queues the existing native return-home
playback and waits for it before completing the player turn. Keyboard and
controller input use the same capability. Input while an attack is playing is
consumed, held Cancel does not request another return, and confirm/direction
priority remains owned by the source input rules. Cancel before spending any AP restores the original home position and circle
menu without spending AP or ending the turn.

The turn owner banks remaining AP only after an executed attack. It preserves
the retail byte addition followed by a cap at 28, without crediting Defend or
an unused selection. Stock belongs to the combatant and survives subsequent
turns in that encounter. This supplies the stock state; Combo execution and its
HUD are still unfinished. The bounded retail oracle in
`tests/validate_battle_turn_cycle.py` executes `800809b8..80080a24` independently
of the compiled native graph, including byte overflow before the cap.

```sh
.venv/bin/python tests/validate_battle_turn_cycle.py disc1.bin
.venv/bin/python tests/validate_basic_attacks.py disc1.bin --prepared --choreography --commit --controls --cancel
```

Run the latter on the isolated rendering display described above. It exercises
both original character clips, input, return waypoints and the completion
barrier; the logic check covers stock credit and rejected/stale commands.
Normal campaign encounters, remaining menu commands, rewards and defeat/revival
are still gated or unfinished.


Normal encounter installation now produces one package per encounter. It
contains reusable Fei/Citan definitions and three original party-slot layouts;
character coverage and party capacity are independent. The live party chooses
which entity occupies each slot and selects its native rules, drawings, travel,
reaction and death programs. No party-order-specific package or title-menu
selection exists. Missing character definitions are rejected on entry.

The shared engine owns saveable entity references and transactional roster
binding; see [entity roster API](../addons/wol_engine/docs/entity_rosters.md).
Xeno keeps live records in `actors`. Its original `character_stats` paths and
occupied battle slots reference those records. Changes through either path are
changes to the same entity. Shared `WorldRules.MoveRoots` transfers the registry and membership
without cloning them. Suspended fields do not retain another registry or party;
returning moves ownership back without reconciling HP/EP copies. Formation and battle
counters are explicit game-authored entry state. The shared API also supports
six-member rosters and arbitrary stable IDs without participant-role branches.

`tests/validate_normal_encounter.py` installs once and runs Fei, Citan,
Fei/Citan and Citan/Fei through the same native encounter. It checks live slot
identity, selected artwork, source stats, real enemy AI/HP changes, player input,
death retirement and victory. Installed content hashes must remain unchanged
through all roster choices. For an existing output, `--reuse` skips conversion.
Run this on the isolated rendering display; `--party=2,0` selects one live roster.

```sh
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --output .cache/live-roster-encounter
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --output .cache/live-roster-encounter --reuse
```

These candidate encounter packages remain separate from the default campaign
installation while the remaining battle commands, rewards and defeat/revival
boundaries are unfinished. This roster refactor does not mark that work complete.

Normal encounter packages now include six native Result stages:
`battle.prepare_results`, `battle.apply_result_levels`,
`battle.apply_result_unlocks`, `battle.apply_result_ap_levels`,
`battle.prepare_result_drops` and `battle.deliver_results`. They calculate eligible enemy EXP/gold totals,
prepare both EXP tracks for active survivors and benched characters, apply every
crossed level with the original growth targets and RNG, advance AP at most once
per Result, and preserve the eight
ordered raw drop records. Character EXP, remaining thresholds and Ether Level
are imported into the canonical entity records. Enemy EXP/gold/drop fields and
script replacements remain live until the Result scan.

The growth resource is the first compressed member of logical file 2 in
directory `0x12`: the retail loader calls `setCurrentDirectory(0x10, 2)`.
Installation decodes its `0x110`-byte character profiles and the threshold table
at `0xBAC`; the runtime executes native integer mutations and RNG draws.

```sh
.venv/bin/python tests/validate_battle_results.py disc1.bin
```

The owned-disc comparison executes the actual Result aggregation, EXP splitter,
level/growth and drop routines in bounded offline probes. Growth probes execute
the resident RNG unchanged and compare its final seed as well as character
stats. The sole CPU correction supplies R3000A signed division-by-zero semantics
for the level-99 MP denominator; Unicorn otherwise returns the dividend there.
This correction is explicit in the runnable check. Production uses no emulator.

The installed native Result coordinator now invokes these stages after victory.
`ValidateNormalEncounter` advances its pages through keyboard input after real
combat, rather than dispatching reward stages from the test. Gold commits once
before the summary; ordered drops commit after each member's growth and learning
pages. The field-return command follows dismissal of the final reward page.
The retained Mountain Path encounter return now passes the actual-combat check.
Result music/audio and defeat integration remain separate unfinished boundaries.

Fei/Citan Result progression now restores their primary and secondary unlock
checks, derived ability words and level-50/60/70 bits. Attack proficiency is
credited once per prepared action, after the target loop, using the original
pre-addition 65,000 bound and two learning-rate bytes. The original secondary
unlock routine tests Physical Level at `+0x62`; its name does not imply that it
reads Ether Level. Canonical entity records hold the counters and ability words.

Field grants, removals and Result delivery share the same inventory counts and
fixed `inventory_slots` banks. Slots retain holes and first-free insertion order;
new stacks in full banks are discarded, existing quantities cap at 99. Result
classes map to the Field encoded categories instead of being copied directly.
The engine's native `array_find`/`array_set` primitives perform slot lookup and
replacement without an event-level scan or list compaction. No disc interpreter
or second Battle inventory is introduced.

The Result summary imports its eighteen label positions from the verified retail
Battle overlay and its separate glyph/TIM bank from directory 18. The portrait
bank is exported per character; no slot uses the default placeholder portrait.
`battle.show_result_summary` is an authored native flow whose commands bind HP,
EP, level, EXP and gains from live entity paths. The Xeno adapter formats those
values into shared `screen.quads` presentation. This explicit stage does not yet
implement the original EXP count-up, progression notices, reward page or return.
The installed encounter integration exercises the summary for all four supported
Fei/Citan roster orders and compares portrait pixels with the installed identity.

`battle.finalize_results` performs the verified on-foot exit resource rules
(Result `0x801E2888`): current HP/EP cap to persistent maxima, and live
`status7c & 0xC000` returns at one HP. Since entity resources and proficiency
already have one owner, no copyback occurs. Entry snapshots only the status
words and command availability that the original did not persist; finalization
restores these conditions without replacing learned abilities, growth or attack
proficiency. Delivery must complete first and finalization can run only once.
The original-code comparison includes 48 resource/condition cases and rejects
early or repeated finalization. The native Result coordinator invokes this stage
before emitting its awaited field-return command.

`battle.show_result_rewards` draws the delivered reward rows through the shared
canvas. Headings come from the original common-name bundle (20/21), item names
from the five inventory-name bundles, and quantities from the original dialogue
font. Currency glyphs, coordinates and two window bounds follow the Result
routines. The window fill uses the original initial-state RGB 88/76/54 and ABR 2
(subtract), verified at resident `0x8001BB74`. The explicit page stage closes the
summary. The integration check exercises eight deliberate UI rows across all
five categories without changing campaign rewards and checks their raster pixels.
The automatic Result sequence now connects these panels and counters. Its
retained-field return is checked through an installed Mountain Path encounter.

The native `battle.start_result_countup` / `battle.skip_result_countup` stages
translate the central display update at `0x8008A818..0x8008A99C` and the finish
path at `0x801E1B34`. Summary values are a presentation snapshot, taken before
progression, while canonical EXP changes only in the progression transaction.
The counter advances one point per source tick; confirm can take the finish
path immediately. Standard progression waits for Physical EXP; extended mode
waits for both tracks. Finish replaces the UI totals with the committed values.
Sixty-four bounded original-code comparisons include zero shares, unequal track
shares, unsigned wrap, completed flags and early completion. The four live-party
integration cases exercise natural or early completion without changing actor
EXP. The native Result coordinator now invokes these stages from fresh confirm
edges, retaining the original six-tick opening delay.

`battle.show_result_progression` binds the selected live member's summary
snapshot and grown entity to the original comparison layout. Its two upper
comparisons are **HPmax/EPmax**, not Physical/Ether Level: the routines read the
saved `0x800CDCE8` pair and persistent `+0x4E/+0x52`. Seven saved/updated byte
stats at `0x800CDD10/0x800CDD28` supply the comparison bars. Native source calls
verify their quantized widths, positive/negative glyphs, positions, tint and bar
palette; the shared canvas presents the exported gradients and original glyphs.
A near-level campaign fixture (`validate_normal_encounter.py --near-level-up`)
plays an unchanged encounter and checks actual level growth before presentation.
The summary keeps its original current HP/EP and pre-growth maxima until the
comparison panel, while its EXP/level counters finish at committed values.

`battle.prepare_result_notices` compares the two source learned-ability words
with the presentation snapshot. It enumerates new bits MSB first, primary then
Ether for each occupied slot. The bounded original routine comparison includes
three occupied slots and all 96 newly set bits. `battle.show_result_notice`
advances that immutable list once per call and rejects exhaustion. Derived
combat ability words do not produce duplicate learned-ability notices.

The original name getters and notice formatter verify eight Fei/Citan notice
layouts: portrait placement, name and suffix bounds, original name lookup and
text tint (green for deathblows, yellow for Ether). Name rasters and the original
learned suffix come from the supplied disc's system-name bundles. The imported
skill-name library currently matches the verified Fei/Citan encounter library.
The native coordinator interleaves each member's growth panel and learning
notices before advancing to the next occupied slot. Held confirm cannot dismiss
another page. Silent outcomes prepare and commit rewards without emitting UI.
The one-shot display snapshot precedes progression; no UI counter owns actor EXP.

```sh
.venv/bin/python tests/validate_result_lifecycle.py disc1.bin
```

Four bounded native-flow cases exercise natural counting, confirm-to-finish,
held input, two growth panels and two learning notices, silent results, exactly
one currency award and one awaited return command. These fixtures isolate
sequencing and do not substitute for the actual-combat and retained-field checks.
The default campaign encounter gate remains in place while command coverage,
escape/defeat, audio and save/load are unfinished.


The normal encounter check can now run the full field/battle/field handoff:

```sh
.venv/bin/python tests/validate_normal_encounter.py --battle=3 --party=0 --near-level-up --resume-assets-root=/path/to/owned/installation
```

It initializes the original Mountain Path at progress 9, launches a translated
returning battle opcode from that retained field, and plays original enemy and
player turns through victory and keyboard-driven Result pages. The return must
restore the same field node and event runtime, the frozen actor/camera position
and source clock, active camera and player control. Full canonical actor,
character-reference, party, gold, inventory, ordered inventory slots and RNG
records must match the finalized battle state. The original awaited invocation
must continue to its following instruction with the transition flag cleared.
This is a controlled encounter trigger in the check; natural encounters remain
unfinished. `--profile` prints combat CPU/allocation counters and the busiest
native flows, separately from loading and field initialization. The C# scene
also accepts `--pacing` to measure updates with deep event diagnostics disabled;
combine it with `--realtime` for frame-paced execution. `--tick-profile` logs
slow updates, transition counts and collection activity. These diagnostic records
are local outputs, not campaign fixtures.


On-foot Escape now uses the original command mask and one resident RNG draw:
`random15 % 100 < 50`. A failed attempt spends the actor's turn without Defend
or AP-bank credit. Success runs the shared Result resource finalizer, retires
Battle-only conditions and emits result `0x40` without EXP, gold, drops or Result
pages. The offline check executes the owned resident RNG, Escape decision and
Escape-time resource persistence routines, including 49/50 boundary rolls:

```sh
.venv/bin/python tests/validate_battle_escape.py disc1.bin
.venv/bin/python tests/validate_normal_encounter.py --battle=3 --party=0 --escape --seed=2 --require-failed-escape --resume-assets-root=/path/to/owned/installation
```

Normal encounter grounding and facing are emitted by `battle.party_entry` through
`enter_commands`. They cannot be attached to an action, which owns mutations
only. The shared runtime now rejects nonempty action command lists rather than
silently ignoring them. Regenerate older candidate encounter packages after this
change. The entrance check loads the installed native entry flow and verifies
that it emits commands which place occupied combatants on the original terrain
before the first animation tick:

```sh
godot-dotnet --headless --audio-driver Dummy --path . res://tests/validate_battle_entrance.tscn -- --fixture=/path/to/encounter/fixture.json
```

The retained-field check compares the entire campaign, including RNG, immediately
at the return boundary. It then advances the resumed field and checks story
continuation, control and persistent records; ordinary field scripts may consume
RNG after the handoff. Items, Chi, Combo, natural encounters, Result audio
and save/load remain unfinished boundaries before enabling campaign encounters.


Defeat uses the resident dispatcher’s `0x81` reset into title Field490. The
native outcome flow waits for the requested playback, all scheduled and newly
eligible deaths, and effect completion. It neither awards victory progression
nor resumes the defeated field’s invocation. The application retires the battle
and retained field through the shared scene manager and creates a clean title
runtime. Boot logos play only on cold startup; the session’s Eldridge/Stars
rotation survives the return. Reinstall title and encounter event data after
this change.

```sh
.venv/bin/python tests/validate_battle_defeat.py disc1.bin
.venv/bin/python tests/validate_normal_encounter.py --battle=3 --party=0 --defeat --resume-assets-root=/path/to/owned/installation
```

The bounded check executes the owned resident outcome dispatcher and verifies
native death/effect barriers and clean title entry. The integration check primes
the real title loop, starts a one-HP campaign party, defends through natural enemy
damage, verifies scene retirement and absence of rewards, then checks both idle
attractions and a fresh New Game. Its title input is held through a source tick,
as in the real input path. Title `FE87` follows the awaited title-menu receipt;
only field-menu invocations wait on `menu_open`. Applying the field flag to the
title leaves its idle loop permanently blocked after the menu timeout.


### Campaign slots and Continue

The original Lahan tutorial-room save-point event (`Field5`, actor15 interaction2)
and Mountain Path event (`Field15`, actor60 interaction2) open fifteen campaign
slots and resume their awaited invocation when the
menu closes. Title Continue opens the same slot selector in load mode. The
application pauses both field presentation and source events while the selector
is open. The selector currently uses Godot controls; retail card-grid graphics,
icons and party previews remain pending.

Slots live under `user://saves/slot-01.json` through `slot-15.json`. Their envelope
contains a checksum and an object-disabled Godot Variant payload. Typed payloads
preserve integer/float distinctions in arrays and dictionaries, including party
IDs and inventory ordering. Writes replace a completed temporary file. Format,
checksum, installed field, character references/resources and the original
walkmesh surface are checked before replacing the live campaign.

The saved campaign retains canonical actors, character references, party,
progression, inventory quantities and ordered slots, gold, mounted/Gear state,
RNG and persistent source variables. The installed field rebuilds its local
scripts and actors. Native `field.checkpoint` waits for every source initializer,
then restores the player position, layer, facing and camera orbit before normal
field scripts run. Checkpoints are consumed once and do not transfer to later
fields. Existing installations need regenerated field event packages.

```sh
.venv/bin/python tests/validate_campaign_saves.py --assets-root=/path/to/owned/installation
.venv/bin/python tests/validate_campaign_saves.py --assets-root=/path/to/owned/installation --field=5
```

This check uses a campaign with spent HP/EP, non-default inventory/gold and
training, walks away from the entry, invokes the original save-point script,
presses Save, returns to title, and loads through Continue. It verifies the saved
records and RNG before field initialization, then checks persistent records,
source progress/treasure flags, player pose, facing and camera after initialization.
Damaged files and invalid surface positions must leave the live campaign intact.
The tutorial room's geometry, sprites and event catalog are included in disc
installation; its catalog retains runtime story conditions rather than fixing
the visit to one progress value. The room check starts outside in Lahan, walks
to its door and uses native interaction selection and the original door script
to enter before saving. These checks cover the two original save-point
scripts; the full route, world-map menu/save
behavior, remaining save opportunities and retail menu presentation still need
end-to-end verification.

### Lahan side rooms

Disc installation includes the RPS house (`Field7`) and its basement (`Field8`),
their original event catalogs, Fei's special animation bank61 and the house's
animated texture patches. The catalogs retain runtime story conditions.

```sh
godot-dotnet --headless --audio-driver Dummy --path . res://tests/validate_lahan_interiors.tscn -- --assets-root=/path/to/owned/installation
```

This check runs the original RPS interaction with insufficient gold, walks the
original floor and stairs to the basement, chooses the elder's allowance branch,
and verifies 120G and persistent bit7 of variable706. It walks upstairs and back
down, then repeats the conversation to verify that reloading the field does not
award a second allowance. It then walks to the RPS opponent and uses normal
interaction selection for timeout (15G penalty), win (50G), loss (50G), draw
and a five-win streak. The subsequent original conversation awards item 76,
sets bit15 of variable 718 and inserts one ordered inventory slot; another
conversation must not award it again.

Text control `0F 0D 80` now imports as a shared terminal `confirm_window` token.
The retail handler at `800343E0` sets delay128, auto-close and a confirmable-delay
flag. The original counter decrements in two places, so this window expires
after 65 further dialogue updates; confirmation skips to the following close
token and closes after 2 updates. Expiration returns choice 255 rather than the
highlighted hand. Native render frames do not advance that source clock.

```sh
.venv/bin/python tests/validate_dialogue_timing.py disc1.bin
```

This executes the retail dispatcher, counter, text update and confirm routines
for 256 delay operands and 512 confirmations, skipping only the video upload.
Retail text-reveal pacing and choice-cursor/color presentation still need comparison. The item shop
is absent from installation pending its store-menu command.

### Original shop data boundaries

```sh
.venv/bin/python tests/validate_shop_assets.py disc1.bin
```

The owned retail check executes the field `FE59` handler, including its operand
reader, byte-sized merchant selection, menu 4 request, waiting flag and wrapped
script PC. Lahan's source event requests merchant 1. The menu compacts nonzero
entries from three thirty-byte category groups in each 92-byte merchant record;
the check compares all 40 records against the original compaction instructions.
The stock table is member 6 of menu resource file 1 in FAT directory 16.

Lahan stocks category 2 IDs 1, 6, 49, 50. The original item-price path reads offset 2
of their sixteen-byte records, yielding 20G, 100G, 50G, 150G; the sell-price path
uses an unsigned right shift by one. The check executes both paths for those
entries and additional zero, odd and maximum-price cases. These probes establish
the stock and pricing data contract for the purchase catalog below.

`ShopRulesCompiler` owns the Xeno purchase catalog. It extracts the merchant's
names, stock and prices from the supplied disc, then compiles a repeatable
`shop.purchase` action whose `quantities` fact follows the four stock rows.
The shared native event runtime prepares the whole basket, checks stack limits,
ordered-slot capacity and total cost, then updates canonical inventory and gold
together. A refused basket discards its draft without changing campaign items,
slots or money. The interface will submit choices and display the native result
from that same campaign inventory.

The owned check compares basket mutations against the original commit routine
at `801CF2A0`, with only sound playback substituted. Its supplied remaining-gold
argument follows the separately verified price paths. Cases cover new stacks,
existing stacks, ordered holes, a full bank's existing stacks, the last free
slots and a 99-item stack consuming the exact budget. Native checks additionally
cover atomic refusal, malformed quantities, shop permissions, repeated purchases,
retry after refusal and preservation of other inventory banks. Nested oracle
comparisons use the same numeric policy as scalar checks, since JSON fixture
numbers and native integer counters have different storage types.

The sale probe executes the original list builder at `801D0E68` until its first
presentation call. For category 2 items it requires nonzero IDs and quantities
and excludes item-record byte 6 bit `0x10`. Zero-priced items remain eligible;
other tested flag bits do not exclude them. The six cases include empty IDs,
empty stacks, zero and odd prices, and the exclusion flag independently of price.
The original sale confirmation at `801D0C18` is also executed with only sound
substituted. Six baskets verify partial stacks, exhausted stacks, existing
holes, the final bank slot, an empty basket and the 9,999,999G cap. Exhausting a stack clears its ID
in place without compacting later slots. These sale checks establish source
behavior. Equipped-item sale paths remain unverified; unequipped equipment
comparisons are described below.

`shop.sale` now prepares an atomic category 2 basket in the native event runtime.
Its 150 quantities follow canonical bank 0 slots, including holes. The compiler
extracts eligibility and half prices from the item records; the native flow
rejects unavailable or excluded items before committing inventory, ordered
slots and capped gold together. Zero-count dictionary entries follow the
existing native Item-consumption convention; exhausted ordered slots become
`-1`. A bounded loop avoids generating a separate event graph for every slot.
The catalog supplies a 2,048-transition budget for the complete bounded basket;
field catalogs already use a larger budget.

Five nonempty retail baskets are compared with native sale results. Additional
checks cover malformed requests, permissions, an excluded item, absent counts,
excess quantities, atomic rejection after a valid first row, and a sale followed
by repurchase preserving the other inventory bank. Caller state and temporary
draft cleanup are checked as for purchases.

The field compiler translates `FE59 0180` at field 6 source PC `0xB2` into an
awaited `shop.open` command and marks the native menu/shop session open. Its
completion clears both flags before resuming the following source instruction.
Only the verified merchant 1 is enabled. Fields containing this handoff receive
the purchase/sale catalog and stock in their own native event program; other
fields do not carry that data. Field 6 now translates without unsupported
instructions. Native session checks verify the wait, purchasing while open,
and source continuation only after the close receipt. Four additional cases
execute the complete original merchant routine for first and repeat visits,
checking the greeting flag, wait before closing, farewell completion and
interaction return without changing inventory or gold.

The presentation adapter for `shop.open`, original shop interface and installer
integration remain unfinished. Field 6 is not yet installed as a playable field.

`ShopAssetImporter` installs the original menu resource's 385 glyph records as
native textured quads with 328 deduplicated texture crops. It uses the existing
TIM upload and texture conversion paths, retaining authored palette placement,
polygon offsets, UVs, flips and flags. This includes the two-polygon Buy label
(309), single-strip Sell (310) and Exit (311), cursors and menu pieces with up
to eighteen polygons. A local atlas was visually inspected; six title graphics
also compare pixel for pixel against the independent title converter. Every
installed image and interface document is checked against its manifest hash.
These are conversion checks, not proof of the live shop layout or controls.
Generated assets stay private to the disc installation.

The original main-menu table at `801D1F54` supplies orb/label glyph pairs.
The probe executes menu construction at `801CC024`, substituting glyph packet
emission and frame presentation while retaining its original staged loops.
All twelve captured glyph calls use origin `(160,150)` and scale `4096`; their
sequence is checked, and the imported interface stores this layout metadata.
Eight input sequences execute `801CCAD8`, covering both wrap directions,
confirmation and cancellation. A separate probe executes the selection
dispatcher at `801CC97C`: selection 0 exits, 1 calls selling, and 2 calls buying.
The initial selection is therefore Buy, despite index 2 and the label table's
different order. Detailed submenus are substituted in this dispatch probe.

`shop.main_input` implements those controls in the native event graph. It
changes selection, chooses the buy/sell page, or requests closure; navigation
does not change money or inventory. Eight native sequence comparisons and
thirteen malformed-input/session checks pass. Every field shop entry resets
the page, selection and close request, including repeat visits. Live rendering,
menu entrance timing, input repeat and the sell page controls still require
implementation and comparison; this is not a complete shop presentation.

`shop.buy_input` edits a pending four-row basket and cost in native rules,
without changing canonical money or items. It follows the retail eight-row
cursor, single-item quantity increments/decrements, owned-plus-pending 99 cap,
and budget limit. Source input codes 0/2 change quantities and 1/3 move the
cursor. Entering Buy clears the previous basket, cursor and result. Confirming
a nonempty priced basket enters purchase confirmation; cancelling it enters
discard confirmation. An empty confirmation leaves the page open, while an
empty cancellation returns to the main menu.

`shop.buy_decide` accepts a boolean confirmation only on either confirmation
page. Declining preserves the basket and returns to editing; confirming discard
returns to the main menu without a transfer. Confirmed checkout uses the same
compiled purchase nodes as `shop.purchase`, including atomic refusal and draft
cleanup. Successful checkout returns to the main menu; refusal retains editing.
The interface does not perform inventory or gold arithmetic.

The owned probe executes `801CFAAC` through the original input dispatch and
quantity/cursor handlers, stopping at `801CFF04`. Eleven cases check their
cursor, pending quantity, total and remaining budget against native results.
The input availability flags and current item price/count are supplied to this
isolated handler; the original list renderer's availability computation is not
yet independently verified. Six more source paths check prompt selection,
declining/confirming and whether the purchase commit is invoked. UI calls and
the commit are substituted for those routing checks; real commit mutations
are covered separately by the basket comparisons above. Native checks include
complete one- and two-row checkout sequences, repeat Buy entry, malformed
inputs, session restrictions, and refusal cleanup. Live shop rendering,
feedback, entrance timing and input-repeat parity remain unfinished.

The row-availability comparison at `801CDF74..801CDF98` is now independently
executed for all four prices across thirteen remaining-budget cases, including
exact thresholds and pending basket costs. It writes `0x80` when the remaining
budget covers the price and zero otherwise. The row flag itself does not apply
the 99-item cap; the input handler applies that check separately.

`shop.buy_availability` derives eight row flags and remaining gold in native
rules, refreshing when canonical gold or pending cost changes. Empty rows retain
zero flags. It waits for basket editing and transactions to finish so feedback
cannot snapshot a half-edited basket and lag one input behind. Fourteen native
checks compare the source flags and verify refresh after consecutive quantity
edits. These checks cover the comparison and native feedback state, while the
complete original list renderer and live presentation remain unverified.

`shop.sell_items` builds the item-sale view in native rules from canonical
bank 0 slot order. Empty slots, empty stacks and item flag `0x10` are excluded;
zero-priced eligible items remain present. Each compact row retains its
canonical slot, item ID, quantity and half-price, with a native row count.
Preparing the view resets the sale basket, cost, cursor and scroll without
changing inventory, slot order or money. It runs under the existing bounded
transaction budget and marks the page ready after completing the scan.

Six bank layouts execute the original list builder at `801D0E68` through its
first UI boundary and compare native rows with its compact IDs and quantities.
They cover an empty bank, ordered holes, excluded/empty stacks, the final slot,
all defined item IDs, and eligible zero-price items. Six further native checks
verify session permissions. Other inventory banks remain unchanged. This
establishes the item list, not the sell-category selector, quantity controls,
confirmation UI or equipped/other-category sale behavior.

`shop.sell_input` now owns native item-sale cursor, scroll and basket editing.
The eight-row cursor scrolls through the compact list and maps selected rows
back to canonical bank slots. It cannot select more than the original stack
quantity or remove a pending quantity below zero. Editing changes only the
pending basket and its total. `shop.sell_decide` confirms or declines the sale
or discard prompt. Confirmed sales reuse the same compiled transaction nodes
as `shop.sale`; refusal restores editing and clears transaction drafts.

Twelve original-handler cases execute from `801D1258` to the source loop boundary,
checking cursor/scroll limits, pending quantities, remaining source quantities
and prospective gold. Eight source confirmation paths verify both answers and
the original prompt/commit routing. A zero-price-only basket cannot open sale
confirmation because the original handler checks total value, even though its
items appear in the list; cancelling such a basket exits without a prompt.
Native checks preserve this behavior, and also cover mixed zero/priced items,
complete two-item checkout across inventory holes, exhausted-stack reentry,
other-bank preservation, malformed input and session restrictions. Source UI
calls and checkout mutation are substituted in these routing probes; the real
mutation routine is checked separately above. Equipped-item sale rules and live
shop presentation remain unfinished.

`shop.sell_category_input` now implements native category navigation, wrapping,
confirmation and cancellation, starting on Items (selection 3). Selecting Items
uses the same list-construction nodes as `shop.sell_items`. Main-menu Sell resets
this selection on every entry. Weapons and accessories use the same native
list/editor presentation state with an explicit active inventory bank, as
described below. Equipped-item selection still routes to an unfinished page.

Nine source navigation sequences execute `801D1CA4` in a four-entry setup,
substituting category drawing and submenu presentation. The source dispatcher
at `801D1B18` also executes all four selections. Its real item/weapon/accessory
wrappers are retained up to their list call, proving their inventory pointers,
capacities and source categories: selection 3 uses bank 0 items, 2 bank 1
weapons, 1 bank 2 accessories, and 0 enters equipped-item selection. Native
checks cover those routes, malformed input and session restrictions. A complete
native path now goes from the main shop menu through Sell and Items selection
to a two-row confirmed sale, preserving canonical slots across inventory holes.
Live category construction, graphics and equipped-item transfers still need
verification and implementation.

Unequipped weapons and accessories now use the existing sale and list graphs
specialized at install time for bank 1 (100 slots) and bank 2 (200 slots).
They retain canonical encoded IDs and their bank's ordered slots. Menu resource
file 2, members 4/5, supplies their sixteen-byte records: weapon prices use
unsigned half of offset 4, accessories half of offset 2. The original list
builder applies its `0x10` exclusion only to the consumable category, so the
equipment lists retain nonempty defined records regardless of that item flag.
Equipped character slots are outside these bank transactions.

`shop.sell_weapons` / `shop.sell_accessories` prepare the corresponding views;
`shop.sale_weapons` / `shop.sale_accessories` are their atomic basket APIs.
The category selector builds those views directly. The common editor retains
the active bank through confirmation and checkout, which then uses the matching
compiled transaction nodes. No independent persistent equipment inventory or
runtime opcode interpretation is introduced.

The owned check compares 188 prices with the original price paths, twelve
equipment lists with the original list builder and twelve basket commits with
the real sale mutation routine (only sound substituted). Cases cover partial
and exhausted stacks, ordered holes, the final slot, all defined IDs and the
gold cap. Two complete native category-to-checkout paths preserve the other
bank. Additional native checks cover overdrawn quantities, wrong-bank IDs,
atomic refusal after an earlier valid row and malformed request lengths/types.
These prove unequipped bank transfers, not character equipment/stat changes or
the live shop interface.

The shop main-menu foreground now has a C# presentation adapter in `ShopMenu`.
It loads installed glyph/texture assets and emits shared `screen.quads.show`
commands. Labels, selected orb variants, cursor origins, offsets, extents and
flips come from the original menu data. The highlight routine `801CC54C` is
executed for all three selections, retaining its real cursor setup and capturing
the font setup calls. Menu label and orb buffers retain their separate layers,
with the cursor above them. The adapter reuses the shared screen control and
cached textures; it introduces no separate renderer or game-rule executor.

```sh
.venv/bin/python tests/validate_shop_assets.py disc1.bin --shop-preview=.cache/shop-preview
dotnet build --no-restore
godot-dotnet --headless --audio-driver Dummy --path . res://tests/validate_shop_presentation.tscn -- --shop-root=/absolute/path/to/xeno/.cache/shop-preview
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- godot-dotnet --display-driver x11 --audio-driver Dummy --path . res://tests/validate_shop_presentation.tscn -- --shop-root=/absolute/path/to/xeno/.cache/shop-preview
```

Both headless and isolated rendered checks pass six source menu states across
4:3/widescreen window sizes. They compare the shared controls' geometry,
textures, flips, ordering, control reuse and 4:3 framing. Rendered captures were
visually inspected, including correcting an orb/label overlap. Generated data
and captures remain private. This is the fully revealed main-menu foreground:
the full shop background, entrance/cursor animation, other pages, input and
`shop.open` presentation lifecycle are not connected yet. It is not a playable
shop or proof of complete original-screen fidelity.

The shop asset package now includes original names for defined items, weapons
and accessories, plus the ten price-digit images, using the existing disc-font
rasterizer. System name banks 22, 23 and 17 are verified by executing the original
name getters at `80033818`, `80033848` and `800337E8`: all 337 returned pointers
match the installed name selections. Unassigned entries remain unassigned.

The check also runs the real font initializer and `80034EAC` rasterizer, skipping
only allocation bookkeeping. All 271 nonempty name images match its packed
ink/outline output and width, as do the ten digits using the price rasterizer's
alternate bit planes. This exposed and fixed a shared label-conversion defect:
two-byte extended glyphs must consume their prefix and select the corresponding
font page. `FFFF` selects the original fallback bitmap in the supplied executable,
not two ordinary glyphs. Its source hash is retained in the package. Synthetic
checks cover extended-glyph selection and malformed input; the actual battle
Result interface also exports successfully with the corrected common converter.
Names remain private generated assets. Their conversion is verified, while
buy/sell page layout and the live shop lifecycle still need implementation.


### Native Item rule boundaries

`BattleRulesCompiler.ability_candidate` translates the original Items/Chi
candidate predicate at `0x80084108`. Revival mode admits visible occupied slots
including living candidates. Normal mode checks the appropriate character/Gear
`0xC001` mask without basic-attack formation reach restrictions.

`item_effect` translates recovery, physical/mental cures, revival, timed
stat/elemental buffs, protection masks and status-bank clearing. It preserves
the original HP-item boost and result conversion, early recovery return, whole-word status clears, revival HP
fraction and Citan’s ten restored technique-target modes. Resource packets feed
the existing native damage application with the original base-stat item override.
The caller supplies the mutable battle-local ability-target table. Timed
effects also require the live caster and calculation-context target. They
compose the owning duration graph, preserve passive elemental-family protection
and publish the source status-message ID. Clearing an active status bank leaves
its passive mask and timer bytes intact. Unconverted special effect families
still fail conversion.

`item_consumption` waits for calculation completion and decrements the canonical
inventory once per request. Its compact menu view never owns a second quantity
store. Empty stacks clear their actual ordered inventory slot; rejected Gear
targets preserve the quantity. The source result word owns both revival bits and
the `0x8000` rejection flag. These are not separate mutable masks.

```sh
.venv/bin/python tests/validate_battle_items.py disc1.bin
```

The owned-disc check executes the retail candidate, item-calculation, resource
application and quantity-decrement instructions offline. It checks canonical
actor references, full/dead/wide resources, Gear routing, Citan target modes,
existing result bits, calculation barriers, integer/float item IDs and repeated
native ticks. The save/load fixture now uses real consumable ID1 (Aquasol);
ID0 is the empty item record.

These rule graphs are not yet linked as a playable Item command. Remaining special
items, complete selection/target UI, turn coordination and original item-effect
playback remain required before enabling normal campaign encounters.

### Source status clocks and turn barriers

`status_duration` translates `0x800995A0`, including the caster's passive
`status8a & 0x2000` duration trait, the calculation-context target's tier masks,
the recipient's duration trait and byte truncation between modifiers. The
calculation-context target can differ from the recipient. Exact source masks
select timers; unsupported combinations do not overwrite another timer.

Stop retains its existing continuous `stop_ticks` clock. The other thirteen
source timer bytes live in the canonical combatant's indexed `status_timers`
map. Enemy values come from its original combatant record; party values reset
at battle entry. `on_foot_status_expiration` translates `0x80099890`'s on-foot
branch: eligible active timers decrement once at turn start, passive masks
suppress expiration, zero wraps to 255 and expiring ether block also clears its
command lock. Native turn progression awaits expiration before exposing player
input or dispatching an enemy action, matching the call at `0x80071C58`.
The Gear-specific expiration branch and presentation of expiration notices are
separate work; this linker handles normal on-foot encounters.

```sh
.venv/bin/python tests/validate_status_timers.py disc1.bin
.venv/bin/python tests/validate_battle_turn_cycle.py disc1.bin
.venv/bin/python tests/validate_normal_encounter.py --party=0 --near-level-up --resume-assets-root=/path/to/owned/installation
```

The timer check compares all mapped duration families and on-foot expiration
against bounded original instructions, then composes initiative, readiness,
selection and turn progression to check command-lock expiration before a player
turn. Reversing catalog order must preserve that barrier. The installed encounter
check verifies the same barrier throughout real combat and field return.
Duration rules are available for the remaining Item/Chi conversion; this does
not yet make those commands playable.

### Native ordinary Item inventory and list selection

`item_inventory` translates the ordinary-consumable portion of the original
Battle loader at `0x801E4CD0`. Battle entry builds its fixed 48-cell identity
view from the canonical 150-slot consumable bank, preserving slot order,
clamping quantities to 99 and clearing empty memberships. Quantities remain in
the campaign inventory. Billy's separate ammunition bank is not included.
The installed encounter check verifies the view after live party/campaign entry.

`item_selection` translates the list navigation at `0x8008BED8`: two columns,
eight visible rows, 48 cells, bounded scrolling, empty-cell handling, source
button edges and cancellation. Selection submits the original target descriptor to native candidate
initialization and waits for its completion. No valid target reopens the list;
target cancellation preserves the cursor and scroll position. Cancelling the
list restores command-ring control without spending a turn or inventory.

```sh
.venv/bin/python tests/validate_item_inventory.py disc1.bin
.venv/bin/python tests/validate_item_selection.py disc1.bin
```

The inventory check executes the original loader offline, including rebuilding
a view after a final stack was consumed. The selection check compares every
cursor/scroll/direction combination with bounded original menu instructions.
The selection library remains disabled and unlinked in gameplay until native
list/description rendering, committed use, effects and turn completion are
connected. Native target movement and confirmation produce a committed
recipient mask; they do not spend inventory or finish the turn themselves. The linked inventory build alone does not make
Item a playable combat command.

`ability_targeting` translates the normal selector at `0x80084DE4` and its
`0x80084548` candidate builder. It preserves side order, masks, self-only
overrides and the second revival pass: only fallen candidates remain, absolute
slot order replaces the initial side order, and the last fallen slot becomes
the default. Candidate count before filtering and the final selectable list
are distinct source results. The forced-target selector and low-mode 2 remain
unconverted. This graph initializes candidates; it does not confirm or execute
an ability.

```sh
.venv/bin/python tests/validate_ability_targeting.py disc1.bin
```

The owned-code comparison covers every supported descriptor-bit combination,
hidden and missing actors, on-foot/Gear status masks and canonical actor views.
The list-selection check also composes target initialization, including revive
selection, no fallen targets, and return to the same cursor after cancellation.

### Shared target navigation within Xeno combat rules

`target_navigation` translates `0x80084854` into native integer predicates and
mutations. Both Attack and Item selection use this single provider. It reads
live battle X/Z positions, preserves unsigned source coordinates, the SDK's
quantized diagonal endpoints, signed distance arithmetic, stable priority ties
and the initial selection as the search origin. The equivalent sector tests
need integer cross products rather than an installed executable or angle table.
The owned-code test runs the original SDK angle routine too.

Attack target mode now handles directional input and updates its existing camera
fit after a successful change. The three-enemy encounter check exercises this
through keyboard input, verifies that AP and the open turn remain unchanged,
then completes combat, Result and the retained mountain-field return.

The inner Item list and target selector accept the source Confirm input; attack
buttons do not confirm there. Its direction test reads the original dispatch
table, so Down/Left routing is independently checked. The press opening target
selection cannot also commit it. Single-target confirmation stores one bit;
group confirmation preserves the initialized recipient mask. The Item command
remains disabled until its rendering and execution/playback are linked.

```sh
.venv/bin/python tests/validate_target_navigation.py disc1.bin --executable=/path/to/owned/main.exe
.venv/bin/python tests/validate_item_selection.py disc1.bin
.venv/bin/python tests/validate_normal_encounter.py --battle=5 --party=0 --resume-assets-root=/path/to/owned/installation
```

### Native Item transaction boundary

`item_transaction` composes the converted per-target rules into the original
batch sequence: visit selected slots in ascending order, finish calculation,
consume once, then apply resources with the base-character item override.
The caller installs the shared `item_consumption` and `damage_application`
providers once. The transaction requires an idle calculation/application lane;
empty or missing canonical stock fails before changing combatants or packets.

Timed batches take explicit calculation-attacker and modifier-target slots.
These describe the calculation context, which remains live across recipients;
they are not inferred from each recipient or equated with the Item user.

A rejected Gear does not stop calculation for other selected targets. Its
rejection flag prevents consumption for the entire batch. The source's one
packet effect word receives descriptor `+0x0E`, or `0xC2` after rejection;
`batch.effect_id` owns that value. Applying resources clears the temporary
base-stat override before publishing `batch.completed` and stage `ready`.
Consumption also clears the final stack's identity in the current 48-cell
battle view without compacting its remaining cells.

```sh
.venv/bin/python tests/validate_item_transaction.py disc1.bin
.venv/bin/python tests/validate_battle_items.py disc1.bin
```

The transaction check runs the owned batch calculator and the original
consumption/resource-application instruction sequence, including its item
resource override. It covers empty/single/group masks, mixed Gear recipients,
revival and Citan target modes, timed effects, prior result bits, dirty packets,
repeated requests, and distinct canonical/view inventory indices. Synthetic
unavailable-stock checks verify that invalid requests do not apply effects.

The transaction does not acknowledge animation playback, restore revived
readiness timers or finish the actor's turn. Target feedback, remaining special
families, playback/audio and final turn integration remain required before
connecting and enabling the command in gameplay.

`BattleEffectCompiler.source("ability.<id>")` reads the original effect
bundle/image pair selected by the packet's low nine effect bits. The mapping
follows `abilityPlayAnimationSub1`: logical directory `(0x0C, 2)` is FAT
directory 14, and the first file is `0x22 + 2 * id`. The image stream uses the
same sector-upload format as field atlases. `FieldAssetImporter.load_textures`
owns that decoder; the Gear/effect loader delegates this format to it while
retaining its TIM and Gear upload formats.

```sh
.venv/bin/python tests/validate_item_effect_assets.py disc1.bin
```

The owned-assets check decodes every frame in the effect banks used by the
converted consumables, plus the rejected-target effect. It also executes the
original target-camera callback for all 11 slots and the camera-wait callback
with the original SDK square-root routine across 162 eye/target cases. Its GTE
vector-square and leading-zero instruction substitutions are explicit in the
check; branch, rewind and wait-counter instructions remain original.

Callbacks C3/07, C3/65 and C3/67 translate in explicitly verified automatic-fitting
contexts. Group selection requires an explicit live recipient-group path;
there is no fallback to the user or a single target. It uses the shared fitter's
explicit empty-group policy to retain the previous computed shot when no slots
are selected. Native-event cases change recipients during the first source tick
and verify the emitted camera arguments, including the empty group.
The wait uses shared `camera.wait` with a strict `4/64` world-space
tolerance for both eye and target; its completion follows the actor clock and
holds through hit-stop while the camera keeps moving. Unverified camera modes
remain conversion errors. The owned callback check covers six original group
masks and nine signed-threshold/scaling-capture cases, including preservation of
unrelated flags. Another 84 cases execute retail movement with captured scales,
including signed subpixel velocities and multiplication overflow: scaling applies
to displacement after the source velocity shift, with negative products rounded
toward zero; stored velocity and gravity remain unchanged. These are source
contracts, not evidence that the native motion implementation supports the
callback. Rendering, native motion and child propagation of that captured scale
(C3/64) remain unfinished, so complete Item playback and the
playable Item command remain gated. No callback is discarded to make an effect
appear supported.

### Original Item list presentation

The ordinary battle interface imports Item names from system member 22,
descriptions from battle bundle member 15, and the original quantity and target
labels from system member 18. The description mapping follows loader
`801e56cc` and header `8009070c`; the descriptions are not system-name entries.
Unused descriptions remain blank. Every label uses the existing original font
rasterizer, including its outline, advances and 96-pixel Item-name clip.

`FieldView` presents `battle.items_menu` through the same shared screen-quad
canvas as the battle ring and results. Its arguments are the 48-cell identity
view, canonical inventory quantities, visible cursor, row scroll and original
pointer frame. Presentation does not own inventory, input or a clock. The two
original windows, 13-pixel rows, quantity columns, selected-item header,
description, side/multiplicity labels and scroll rail use original graphics.

```sh
.venv/bin/python tests/validate_battle_display.py disc1.bin --executable=/path/to/owned/main.exe
```

The check compares all imported Item rasters with the owned executable in both
packed text modes. It executes the original descriptor-header switch for all
47 Item entries and checks 48 list presentations, including scrolling, empty
cells and all five pointer drawings. The same check can render on an isolated
gamescope display with `XENO_RENDER_TEST=1` and `XENO_CAPTURE=/tmp/battle.png`;
the list capture uses the `.items.png` suffix. These checks also retain the
existing battle ring, damage, encounter-name and Result coverage.

The encounter linker installs the Item selection graph alongside the canonical
inventory view and shared target-navigation provider. The command ring reuses
the Item-open capability behind its disabled-by-default feature gate; the
opening button press cannot also select an Item. The selection graph emits its
presentation directly. It retains the
original five-frame pointer and its three-call counter on the battle
presentation clock. Repeated display frames do not advance the counter; skipped
source ticks produce the correct final phase. Entering target selection closes
both Item windows, as `8008bc40` does. Cancelling restores the same cursor,
scroll and pointer phase with one resumed menu call, without catching up time
spent in targeting. Cancelling the list restores the command ring's input and
visibility state. Unchanged drawings do not emit another UI command.

`validate_item_selection.py` compares pointer states with 61 calls of the owned
routine, in addition to list navigation and target confirmation. The display
check also drives native opening, source ticks, keyboard scrolling, targeting,
target cancellation and list cancellation through an actual FieldView canvas.
These interactions preserve canonical inventory and the open turn.

Target selection now sends the original recipient set to the shared camera
fit: a single selected slot for single-target items, or the complete candidate
mask for group items. Changing targets updates that set; repeated ticks with
the same selection do not enqueue another fit. Cancellation uses the Item user
and its remembered attack target, following `8008bc98`. Attack and Item camera
commands share one owning configuration.

The retail loader initializes each party member's remembered target before the
turn loop. Battle entry now does this through the existing target-priority
provider, before enabling the turn clock. Each request names its actor instead
of borrowing the active-turn slot, so initialization neither starts a turn nor
changes the turn owner. The selected target is written through the canonical
party binding. Entry checks cover Fei alone and Fei/Citan, and the actual
encounter check rejects an uninitialized remembered target.

The Item selection check executes the original selector mode branch and cancel
camera routine for 177 recipient cases. The rendered native interaction check
also verifies the actor set received by the shared camera. The spinning actor
marker, pulsing direction arrows, effect/audio playback and final turn
completion remain required. The Item command remains disabled in gameplay.

The normal battle interface also installs the original spinning-marker mesh.
`XenogearsDisc.executable()` resolves the boot filename through SYSTEM.CNF and
the ISO9660 root directory; this data is outside the private game FAT. Both
owned discs provide the same verified custom-polygon buffer at executable file
offset `0xCF6C`. The importer decodes its two F3 and six G3 triangles into the
existing native mesh format, preserving six source vertices, winding and
per-vertex color channels. No executable or mesh is bundled with Xeno.

The display check compares the imported corners/colors with the owned buffer,
loads the result through `FieldScene.LoadModels`, and binds and rotates it
through the shared actor model API. An isolated capture uses the `.marker.png`
suffix. This verifies mesh conversion and presentation, not gameplay placement:
source-clock spin and attachment height still need to be linked before enabling
the marker in combat.

The renderer now supplies `actor.model_screen_scale`. The installed marker
selects 32 reference pixels per native authored unit, source-depth quantization
of `1/64`, integer focal length, reciprocal quantum `1/2048`, and final scale
quantum `1/4096`. These produce the draw routine's two integer divisions in the
same order. The display check runs the original arithmetic at `800BCEF4` for
36 depth/projection combinations and compares the result with actual shared
model transforms. The actor's authoritative scale remains unchanged.

This shared feature composes sampled visual poses through SceneManager's
restoration owner. Shared contracts cover perspective and orthographic cameras,
interpolation enabled/disabled, repeated renders without accumulating scale,
authored rotations, replacement/disable, validation and bounded allocation.


### Source sprite height for target feedback

Frame conversion preserves `source_height` from header byte `+3` separately
from `source_extent` at `+1`. The original upload paths store their scaled
values in sprite-core `+0x36` and `+0x38`, respectively. Live battle frame facts
carry both values through the native event batch; `frame_height` uses the same
source fixed-point scale as the existing extent. Blank drawings retain the
previous header values, as they do for extent.

`validate_battle_state.py` checks both original upload paths against the owned
executable for 36 header/scale pairs, using deliberately different height and
extent bytes. Invalid height facts reject the frame update. The target marker
captures core `+0x36` when created; healing attachment `BC94` reads core `+0x38`.
These values must remain distinct when linking target feedback.


### Native target-marker presentation

Normal encounter installation includes the owned F3/G3 marker mesh and one
hidden native model actor per available battle slot (`9000 + slot`). FieldView
binds their shared screen-size settings. The `battle.target_markers` capability
accepts an eleven-bit `mask`; native `battle.target_marker.<slot>` flows own
creation, captured height, per-source-tick position, rotation, highlight and
cancellation. Command-menu entry and target navigation publish the selected mask. Starting
attack playback clears it; AP commitment locks further target navigation. Item
targeting publishes its existing recipient mask and cancellation restores the
remembered target. The Item command itself remains gated on complete playback.

Creation performs the original immediate first update. Subsequent updates use
the actor presentation clock, preserve captured height, quantize positions to
the original signed integer words, rotate 16/4096 turns per source tick, and
sample the boot executable's original cosine table. Cancellation hides the
model and restores neutral target tint without resetting opacity.

```sh
.venv/bin/python tests/validate_target_markers.py disc1.bin
```

The check executes original callback `800BCFAC`, retaining the original cosine
routine and skipping only subsprite emission. It compares 77 native cases,
including creation, period boundaries, skipped ticks, independent group heights
and cancellation. The normal-encounter check also requests and cancels a marker
through the installed native runtime and checks the rendered model's source
position and rotation, plus its target material tint.

The retained-field fixture advances at least 181 logical field ticks before
requesting its encounter. Loading attempts do not count toward that duration:
otherwise different amounts of NPC activity can change the inherited RNG and
initial readiness values before combat begins.

```sh
.venv/bin/python tests/validate_normal_encounter.py --battle=0 --party=0 --resume-assets-root=/path/to/owned/installation --compare-presentation
```

`--compare-presentation` reuses the same installed encounter for headless and
isolated rendered runs. It compares the parent clock/RNG, initial readiness
records, complete phase trace (including source ticks, positions and RNG),
outcome and retained-field return. This checks parity for the selected roster
and encounter; other encounters and real-time load remain separate validation.


### Attack selection and preview cancellation

Choosing Attack starts the source preview approach without spending AP or
relocating formation membership. The first AP-cost attack commits that
formation and locks further target navigation. Cancelling before any AP is
spent restores the original home position, samples the ground, restores idle
animation and reopens the command ring. Cancelling after an attack retains the
existing awaited return and AP-bank rules.

The source Attack-menu handler calls `startCharacterJumpToEnemy` before target
selection. `removeBattleCursorDuringAttack` later removes the preview feedback
when AP is committed. Those are distinct handoffs; the preview must remain.

Marker creation waits for the first published frame dimensions. Otherwise the
menu can open during encounter initialization and capture the placeholder
height before the source drawing is available. The marker still updates once
immediately on creation and keeps that captured height through its lifetime.

The normal-encounter check enters and cancels selection through keyboard input,
checks preview queue ownership, unchanged AP and home restoration, and observes
ordinary menu-driven marker masks/visibility. Its first marker must use the
actual source height. Rule checks also cover target locking after AP commitment.


The paired encounter checker honors `XENO_DISPLAY_DRIVER` for its rendered
half (for example `XENO_DISPLAY_DRIVER=x11`). A native Wayland run completed
its gameplay and field-return assertions but hung joining Godot's Wayland
thread during final shutdown; its live-process dump remains local. This exit
failure is distinct from battle source timing and remains unresolved.

Mountain Path random encounters now use the original field encounter table.
There are eight active formation slots, not six: the sixteen weight bytes at
unpacked encounter offset 0x200 are `1,4,1,1,4,8,8,6,0,0,0,0,0,0,0,0`.
Installation derives active slots from these bytes. Each descriptor supplies
formation data to the shared converted battle library; it is not a separately
authored fight. The four-enemy slot 7 has passed ordinary native turns,
player/enemy actions, deaths, victory and rewards with Fei and Citan.

`FieldEventCompiler.encounter_rules` translates the retail timer initialization
(0x8008e718) and encounter check (0x80079288) into native WoL flows. The player
update waits for those flows before its next source instruction, preserving
campaign RNG order. Unsigned halfword timers, unique draws, rollover order,
strict weighted selection and zero-roll misses match execution of the owned
retail routines. OP14 enables encounters and OP15 disables them; the names in
Noah must not be used to infer the opposite. Field changes wait while the
battle handoff is pending. The host publishes current buttons, controlled actor
and dialogue state as facts alongside the field's position snapshot; it does
not run an encounter timer or a Xenogears opcode interpreter.

```sh
.venv/bin/python tests/validate_field_encounters.py /path/to/disc1.bin
.venv/bin/python tests/validate_natural_encounter.py --installation=/path/to/installation --library=/path/to/installed/battle-library
```

The retail comparison currently covers 393 cases. The natural encounter check
walks from the south entrance, verifies standing still preserves the timer,
enters a four-enemy formation, uses the native Escape menu and verifies the
retained field, source receipt, position, timer and canonical party records.
Event execution now uses a single synchronous path. Separate save-point
checks passed at Mountain Path and the Lahan tutorial room with the encounter
service installed. These are bounded checks: the complete route, every combat
command, music transitions and real-time performance are not thereby verified.
Combat startup and allocation costs still need substantial improvement.

Playback installation now lowers repeated native effect bodies to WoL flow
templates. Instance envelopes retain their own IDs, mutable state, lifecycle
conditions, actor parameters and pending-command ownership. Constants remain
with the immutable program. The engine resolves dependency indexes to each
instance's world paths; a sibling particle write does not require rechecking
all dormant flows. See the shared engine's `docs/world_events.md` for the schema.

Formation descriptors list `catalog_assets` and `template_assets`. Both point
to content-addressed files in the common installed battle library. Templates
are stored once across formations, rather than embedded in each descriptor.
`XenogearsAssets.EventContent` loads these references into the standard native
WoL catalog and template registry. It freezes each referenced definition on
load with one private intern pool across files, then freezes the assembled
catalog and registry. Asset JSON stays native between Godot FileAccess and its JSON parser; the loader does not copy the source text into a managed string and marshal it back. Each source buffer is released immediately after parsing, while parsed containers retain their own native references. Equal immutable structures share storage; parser work can
reuse retired duplicate allocations before the next file loads. WoL shares those
bodies while owning each mutable header. Mutable caller inputs still receive independent copies;
read-only headers with mutable children cannot bypass that ownership rule. The consumer executes no sprite bytecode. Presentation membership uses a managed
set of issued command IDs; it adds no second event queue or save-state schema.
Rebuild installed battle content when updating from the earlier expanded format.

The normal-encounter validator supports both inline and referenced templates;
its family check requires shared template bodies for every original active
formation. The production route-install check independently inspects instance
references and stored node counts. These checks do not establish acceptable
startup memory, per-tick allocation or complete combat-command coverage.

On-foot packages retain small calculation instances with canonical actor,
target and damage-record bindings. Physical damage has one shared body across
actors, targets and Fei/Citan attack records; power and accuracy modifiers are
immutable record parameters. Drain selectors share bodies by their source mode.
Queue preparation requests each calculation and post-result stage, combines its
target results, then invokes the one damage-application flow. It never embeds
copies of those bodies. Damage displays and approach routes also share their
state-scoped bodies. Source tick, RNG and result ordering remain unchanged.

Validate an owned installation with the qualified editor:

```sh
.venv/bin/python tests/validate_normal_encounter.py disc1.bin --battle=7 --party=0,2 --output=.cache/shared-battle-library --install-family --profile
.venv/bin/python tests/validate_natural_encounter.py --installation=/path/to/installation --library=.cache/shared-battle-library --profile-memory
```

The normal-encounter `--profile` report includes process CPU time as well as elapsed time. Compare identical fixtures under similar host load; contention and CPU frequency changes can affect wall time and CPU time. Neither metric alone proves a rendering frame-rate budget.

The memory check distinguishes cumulative load allocation, retained managed
memory, live Godot native allocation and process residency, and verifies the
retired event runtime is collectible. Add `--collect-live` to collect while the field and battle are still active and distinguish their retained graphs from loading garbage. This extra collection changes the diagnostic memory trajectory; compare it only with another `--collect-live` run. Process residency can remain above live
allocation after allocator arenas retain freed pages. Explicit collection belongs only to this diagnostic; gameplay does
not force GC. Reduced stored-node counts do not by themselves establish an
acceptable startup memory budget.

See the engine's `docs/godot_interop.md` for SDK callback-pinning diagnosis and
qualification. The engine build prepares a private corrected editor, and the
shared project import selects its API for development and managed publish.
Use `GODOT_BIN` from the engine's qualified build profile for validation;
launching the original editor selects its original API independently.

### Active roster ownership

`world.roster.active` owns every active character record in fields and combat.
`world.roster.inactive` retains the same records when characters leave the
party. `party` supplies ordered membership; `available_party` supplies source
availability flags. Those lists contain identities, not stats.

`actors` and `character_stats` are imported address indexes containing only
`$ref` entries. Battle party slots bind directly to `roster.active`; enemies
remain in encounter-local `enemies` storage. Mounted state and Gear assignment
are character properties, with legacy import addresses retained as scalar
references. Stats, equipment, progression and status do not get copied into a
second combat database or synchronized on return.

Field party-add/remove events invoke WoL's shared `roster` mutation at the
membership change. The canonical roster root transfers with the campaign and
is serialized once. Saves record `roster_schema: 1`; legacy saves move their
existing records into the owning banks on load.


### Synchronous combat commands and presentation playback

WoL's `CommandExecutor` owns ordered execution and playback receipts. Xeno's
`XenogearsCombatRules` resolves source arithmetic directly against the active
roster and encounter-local enemies. Damage, readiness, turn progression,
target priority/navigation, enemy target selection/action construction, status
duration/expiration and Result arithmetic
use synchronous rules. World-event flows coordinate their actual input,
animation, reaction, death and field-return boundaries.

A playback queue takes ownership of its producer's indexed action list. Its
current action is an address view into that list; advancing waits for the
matching completion and never copies an action or combatant. Native commands
declare write paths so unrelated event programs remain asleep. Shared event
cursors retain handles to their authoritative flow records, and pooled effect
retirement prunes scratch keys in place with WoL's `retain` mutation.

Literal particle drawing runs and counted tint fades become shared character
animation clips with source-tick cues. Original drawings, tint saturation,
heading changes and completion ticks remain intact. Dynamic RNG, spawning,
physics and cancellation retain their owning source boundaries. This is
installation-time translation, with no runtime Xenogears opcode interpreter.

Validation includes 465 turn/command cases, 716 target-navigation cases, 708
Result cases, 3,218 status-timer cases and 786 Item transaction cases against
owned source routines. Shared command, field, mutation, event continuation and
allocation contracts pass. Original sprite clocks and 30/60-Hz source clocks
are also checked with 30/60/120/240-Hz callbacks.

The retained Mountain Path fight still takes 1,645 source ticks and four enemy
turns through victory, Result and return to the same field/runtime. One isolated
headless measurement after this migration was 0.711 ms median, 6.692 ms p95 and
29.701 ms maximum physics update, versus 1.831/54.287/159.832 ms before the
migration. These are local measurements, not a whole-game performance claim.
A rendered 60-Hz run also completed; its frame-time outliers and roughly 93 KB
of managed physics allocation per tested tick remain unresolved. Further
presentation/integration work must reduce that allocation and remaining
collection spikes before combat can be considered finished.

Enemy decisions also lower random target retries, same-row counting and action
construction to direct semantic rules. Source clauses remain conditional;
straight-line assignments become ordered native mutation batches. The 809
owned-disc decision checks preserve contexts, variables, target masks and every
RNG draw. This adds no per-encounter rules or runtime source-opcode decoder.

Field preparation now uses WoL's shared sprite-material preparation, covering
all three supported blend modes without advancing source clocks. Sprite blend
changes reuse actor-owned materials with current frame, tint and rotation.
Headless and isolated rendered presentation contracts verify restoration and
reuse. This does not by itself establish that every rendered frame-time spike
has been removed.


Presentation consumes WoL's command emission/retirement notifications. The
adapter retains only new command-record handles until synchronous execution
returns, presents them once and removes their IDs on retirement. Cancellation
notifications interrupt native presentation and acknowledge the retired wait.
It no longer scans the pending outbox on ticks. A scene attachment or loaded
save replays its pending output once. The title menu also retains its emitted
menu record directly rather than searching the outbox on every frame.

WoL also keeps a command-ID index into those same outbox records. Emission
registers the record, completion retires it directly, and only active timed
commands participate in clock updates. The serialized outbox preserves its
order; loading or independently editing a state rebuilds the index once.
Acknowledging output must preserve that ownership metadata across native
dictionary handles. A shared regression checks 1,024 pending presentation
commands over 100 quiet ticks (1,768 managed bytes per tick locally), stable
batch retirement, receipt handling without reindexing, and source timer order.
This is command bookkeeping, not a second game-state representation.

After these changes, another retained-fight run completed the same 1,645 ticks
and four enemy turns, with about 88.5 KB of managed physics allocation per tick.
Its physics median/p95/maximum were 1.201/10.717/66.027 ms. These measurements
still leave substantial integration allocation and frame-time spikes to fix.

Random-initialized finite particle drawings now use native clips too. Their
original tint, heading, scale and frame changes remain source-tick cues; private
RGB arithmetic is reconciled once before the following source logic executes.
The sampled heavy particle controller drops from 66 to 18 event nodes. Synthetic
source-clock checks cover three RNG seeds, saturated tint, absolute colour
resets, turns, scale, completion and the final private colour state.
