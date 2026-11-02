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
(fields4,2,14,13,1) and Fei locomotion frames. It compiles the title controller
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
New Game now enters the original multi-actor prologue and its Field2 nightmare.
The field adapter binds original geometry, sprite banks, bitmap dialogue font,
particle shapes and converted Gear rigs to shared native presentation commands.
The prologue and progress-3 nightmare catalogs compile without omitted actors;
the native nightmare run reaches its original `battle.play(1)` transition.
That battle cinematic is not implemented yet, so the complete New Game route
still stops there. Independently, the painting sequence now restores control in
Fei's room, the original stair trigger enters the house, and the house door event
enters Lahan at authored entrance7. The route check verifies native movement and
the live village event pump. Other village interiors and the battle are still
required before Lahan can be considered complete. Unsupported commands report
an error.

Work proceeds chronologically: opening and complete Lahan, exiting Lahan/world
map, mountain, return to Lahan, then Blackmoon Forest. Movement, interactions,
story events and battles must work for each section before advancing. The
opening Gear battle remains the first unfinished scene; later-section work does
not substitute for completing that frontier.

The opening camera is hidden until its first native update. This avoids exposing
the default camera inside the terrain while the actor initializers are running.
`validate_nightmare.gd` exercises the actual scene/audio adapter through the
village shots and confirms the explicit unfinished battle boundary; its expected
`battle.play ... Unavailable` diagnostic is not a successful battle test.

`BattleAssetImporter` separately converts the opening battle arena's environment
geometry, original bone placements and billboard materials. The installer also
converts the six combatant placements and three Gear rigs, including their base
and auxiliary pose banks, to native glTF. It does not install a playable battle:
Gear action/choreography conversion is still incomplete.
The installed battle event catalog executes the source actor scheduler through
native world flows: four instructions per actor turn, first-free invocation
allocation, highest-occupied-slot selection and elapsed waits. Its control-flow
check reaches six dialogues,21 Gear requests and the final script return using
simulated presentation acknowledgements. This does not make those remaining
Gear actions playable. The arena also includes the original31 ground vertices
and37 triangles, with their source adjacency and flags.
The installer includes all13 opening camera/flash clips as23
native controller flows; the isolated choreography check runs them through the
shared engine's motion and completion barriers. A separate owned-disc check
executes original enemy action85 with native pose blending and idle restoration.
Gear pose waits now use native clip/blend completion, including remaining time
and interruptions, rather than replaying a full-duration timer.
Pose clips and frame-count waits retain the retail30 Hz Gear clock. Pose
conversion includes distinct one-shot and looping clips, so a looping walk
retains its closing sample. Root translation is exported separately with its
sample period and Gear scale; the shared renderer integrates it at60 Hz and
rotates local deltas through the Gear's current heading. `rig.stop` releases
that track without leaving an actor moving after an interruption.
The action compiler follows relative control flow, target snapshots and target
busy guards. Taken target-cache branches retain their one Gear-update yield (two native
ticks); target
waits depend on native world state rather than a guessed timeout.
Other attacks still reject their untranslated timed effects. The Gear converter
also decodes the opening's timed sound/visibility/hit/effect records, translates
root velocity/acceleration and static part visibility, and converts auxiliary
attack sounds using their original sequence IDs. This is supporting work for
the unfinished battle, not a completed fight or New Game handoff.
Packed sprite frames preserve their authored delay and horizontal/vertical
flips. The owned-disc check converts the common projectile's complete13-frame
program using the real battle atlas; other effect programs still reject their
untranslated child creation, blending and positioning instructions.
Run `.venv/bin/python tests/validate_battle_arena.py /path/to/disc1.bin` for that
owned-disc environment check. No extracted environment data is committed.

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
requests alone advance the Eldridge/Stars of Tears rotation; the nightmare's battle transition remains the next
unimplemented scene.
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
authored 30 Hz samples and duration. FXAA is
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
movement independently of the unfinished New Game scene chain:

```sh
godot --headless --audio-driver Dummy --path . --script tests/validate_intro_events.gd
godot --headless --audio-driver Dummy --path . --script tests/validate_nightmare.gd -- --installation=/path/to/local/installation/
godot --headless --audio-driver Dummy --path . --script tests/validate_lahan.gd
godot --headless --audio-driver Dummy --path . --script tests/validate_lahan_route.gd -- --installation=/path/to/local/installation/
gamescope --backend headless -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --resolution 1280x720 --script tests/validate_lahan.gd -- --output=.cache/lahan-captures
```

Owned-disc battle and audio conversion checks (temporary original assets):

```sh
.venv/bin/python tests/validate_battle_arena.py /path/to/owned/disc1.bin
.venv/bin/python tests/validate_disc_audio.py /path/to/owned/disc1.bin
.venv/bin/python tests/validate_battle_scheduler.py
```

These checks use `.cache/installer-ui/` by default; `--installation=/path/`
selects another private install. The intro event check simulates presentation
acknowledgements, verifies absent party placeholders stay disabled and confirms
the original Field2 transition. It does not claim that the unimplemented
intro battle is rendered or that village NPC interactions are complete. The
shared native field contract also has synthetic navigation/material/HD-sprite
checks in `scripts/validate_field_scene.gd` in the engine addon.

Burning Lahan performance can be measured through the real renderer, event
pump and audio adapter before its battle boundary:

```sh
gamescope --backend headless --expose-wayland -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --resolution 1280x720 --script tests/benchmark_burning_lahan.gd -- --ticks=360
```

The benchmark reports measured frame intervals, native ticks, draw calls,
CPU/GPU render times, active synchronization and graphics settings. It does not
substitute completion acknowledgements for effects or alter event timing.
Shared display settings prefer mailbox VSync with enabled VSync as the backend
fallback. Match display also caps rendering at the reported monitor rate.
Prologue narration stays visible until its authored controller closes it; a
Confirm prompt appears when that controller reaches its input gate.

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
This is an isolated pose check, not a replacement battle sequence:

```sh
.venv/bin/python tests/validate_battle_pose.py /path/to/owned/disc1.bin
```
