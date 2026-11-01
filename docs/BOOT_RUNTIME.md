# Original discs as a shared-engine testbed

Xeno installs the user's US Xenogears discs, translates event scripts into
wol-engine flow definitions, and presents the engine's resulting commands.
There is no Xenogears opcode interpreter in the runtime. Rendering, event
resolution, waits, branching, mutations and scene lifecycle have shared engine
owners. Xeno owns conversion, original/translated content and scene adapters.

## Installation

Launch `godot --path .`. With no valid installation, the first-run screen asks
for Disc1 and Disc2 BIN/CUE images. The installer validates the disc identities,
converts the original movies and title graphics, compiles Field490's reachable
controller graph, and archives all positive FAT resources from both discs.
Movie entries preserve raw2352-byte XA sectors. The local US builds contain
3,728 Disc1 resources and 3,723 Disc2 resources. Installed content subsequently
loads without the source images.

The worker publishes a complete `content/<generation>/` before atomically
replacing the root manifest. A failed/rejected installation keeps the previous
manifest and content. Original data, manifests, archives and captures stay local
and ignored. The default first-run destination is `user://xenogears/`; developers
can also use the ignored `assets/local/xenogears/` installation.

Development requirements are Python3.11+, Pillow, FFmpeg/ffprobe, Godot4.3+ and
the native shared engine build. A packaged build must ship the installer scripts
and Python/FFmpeg dependencies beside the executable (or provision them during
application installation). This repository is a working development installer,
not a claim that a self-contained distributable has been packaged.

```sh
git submodule update --init --recursive
python3 import_assets.py /path/to/disc1.bin --disc2 /path/to/disc2.bin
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
The current enabled compiler covers the single-controller Field490 title graph.
Full multi-actor Field gameplay is subsequent work, not an implemented feature.

`WorldEventRuntime` owns automatic settling, transactional command publication,
command identity/completion barriers and logical-tick deadlines. Its generic
`copy`, integer `bit_and` and `mask` operations support translated data without
PS1 opcode handling. Xeno's title adapter forwards input, pumps logical ticks,
and presents committed movie/menu/fade/handoff commands. The engine's
SceneManager supports zero-duration cuts so its default fade does not add a
second transition over authored disc fades.

The retail field has a bare-title/input-wait stage, a separate menu timeout,
movie branches and a New Game handoff. These now execute from the imported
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
not an SPU algorithm reproduction. New Game reaches the original movie/handoff
branch, then an explicit gameplay boundary until the next scene is implemented.
Do not describe this milestone as full audiovisual or gameplay parity.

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
