# Boot and title milestone

The requested sequence is WoL branding, the original Squaresoft/Xenogears logos,
the Eldridge opening, then the title menu. The menu's idle attract route alternates
Disc2's unused Stars of Tears FMV and the Eldridge opening, returning to the menu
after either completion or skip. Logos run once per application startup. There
are no extra Replay Intro or Quit choices in the title menu.

The title menu keeps New Game, Continue and Sound, with the requested Settings
entry added beside Sound. Continue is initially selected, as in the original
menu initialization. The original three labels retain their US disc coordinates. New Game emits the gameplay
handoff and currently shows the demo boundary; it never substitutes an attract
movie for gameplay. Field gameplay and save loading remain subsequent work.
Continue reports no saved games. Sound offers Stereo, Wide-Stereo and Mono. Native stereo width implements these
modes; this does not reproduce the original SPU surround algorithm. Settings
provides fullscreen, master volume and menu lettering filtering, saved in
`user://settings.cfg`.
The boundary and preference dialogs are native Godot UI; this is not a claim that the
entire original memory-card or gameplay-start implementation has been ported.

## Local setup

Requirements: Godot 4.3 or newer, Python 3.11 or newer, Pillow, FFmpeg/ffprobe
with MDEC/XA decoding and Theora/Vorbis encoding, SCons 4.11.1 and a C++17
toolchain. The native SDK targets Godot 4.3. Initialize the pinned engine and SDK:

```sh
git submodule update --init --recursive
python3 -m venv .cache/asset-build
.cache/asset-build/bin/python -m pip install Pillow scons==4.11.1
.cache/asset-build/bin/python import_assets.py /path/to/disc1.bin --disc2 /path/to/disc2.bin
.cache/asset-build/bin/python -m SCons -C addons/wol_engine game_root=../.. platform=linux target=template_release arch=x86_64 precision=single -j4
godot --headless --editor --import --path . --quit
godot --path .
```

Use raw US BIN images with 2352-byte sectors. A 2048-byte ISO omits the raw XA
sector structure this importer needs. Disc2 supplies the restored music-video
asset. The importer checks both disc identifiers and the title texture layout,
extracts actual table entries, and writes ignored local outputs. It does not
alter the source images or fetch copyrighted content from an online source.
The final command opens a window; run it when you want to play. Automated checks
use headless mode or an isolated display.

## Content provenance

`asset_pipeline/xenogears_disc.py` is the one disc-table owner used by both the
importer and the research tools. Ordinary files use 2048-byte logical payloads.
Movie lengths in the table count 2336-byte XA sectors. Preserve entire 2352-byte
sectors for FFmpeg's MDEC/XA decoder; ordinary-file extraction loses movie data.

The owned US sources are:

| Content | Source |
| --- | --- |
| Squaresoft/Xenogears logos | Disc1 directory25/file18, FAT17 |
| Eldridge opening | Disc1 directory25/file15, FAT14 |
| Stars of Tears montage and its stereo XA audio | Disc2 directory25/file8, FAT7 |
| Title artwork | First RGB555 upload in field490's graphics file, Disc1 FAT1587 |
| Menu labels, red pointer, selection orbs and alphabet | Disc1 FAT2593, directory16 shared menu resource; components0/1 TIM palettes/images and component2 glyph descriptors |
| WoL emblem | RakuenSoftware/X `icon.svg`, reused at the user's request |

The Stars of Tears identification is corroborated by the Saito debug-room
script in field728: the page-three seventh selection requests movie resource6,
which maps to directory25/file8. The recorded limit in that debug call is longer
than this file. The importer uses the actual FAT extent, approximately177 seconds,
rather than reading into neighboring unrelated movies. ADean's debug-room guide
is credited as the lead; the source entry and imagery were checked locally.

The manifest records source disc hashes, table/sector locations, raw/converted
hashes, dimensions, durations and audio channels. The Theora/Vorbis clips, PNG
and manifest live in `assets/local/xenogears/` and stay out of Git. Original art
and movie imagery retain their source resolution and a4:3 display area. No
invented HD replacement or generated studio logo is substituted.

## Menu artwork and remaining fidelity work

`asset_pipeline/title_menu.py` converts indexed TIM pixels and their original
palettes offline. It reads the menu glyph descriptors directly; runtime uses
ordinary RGBA textures through Godot. Settings is authored from the disc
alphabet, not represented as an original released menu label. The red selection
orb changes with focus and the original textured pointer follows selection.
The pointer and orbs draw behind the lettering, and the backdrop uses the
original subtractive 128/255 dimming. The bottom-up orb/label reveal progresses
in two-tick stages, with the added Settings entry appearing after the original
three entries.
Mouse, keyboard and controller share the same focused buttons. The three
original labels stay at (69,160), (74,179), (75,199) in the 320x224 source area;
Settings sits at (213,199). Import schema3 requires reimporting earlier assets.

## Loop contract

The requested ordering and the inserted Stars of Tears slot are project choices.
Do not describe the restored montage as part of the shipped attract playlist.
The original title selection uses a strict `counter > 600` check: tick600 stays
at the menu; tick601 enters the attract route. Navigation and confirmation reset
the counter. Xeno preserves those thresholds on a60Hz logical clock, independent
of the monitor's refresh rate. This is not a cycle-accurate PS1 timing claim.

The US manual places the opening before title selection. Field490 also has
separate no-load/new-game and attract handoff branches, including2D-presentation
requests. A complete gameplay-start trace remains work for the field-loading
milestone; this title implementation does not pretend to resolve all of those
branches by attaching the opening to a New Game button. Menu lettering, cursor
and selection orbs now use extracted disc graphics. Menu sound effects, the original memory-card UI and gameplay remain unimplemented.
Do not describe this as a complete exact audiovisual reproduction yet.

Godot owns video decoding and UI rendering. The pinned engine supplies the native
runtime and shared scene-transition/resource-retirement owner. Xeno owns disc
formats, the selected content and title flow. Full HD2.5D field presentation will
use that same engine dependency; no alternate PS1 renderer is introduced.

## Controls and validation

Enter, Space or controller confirm activates the focused item; arrows or the
D-pad move through the four wrapped choices. Confirm or controller Start skips
a movie. Closing the application uses the shared lifecycle owner. Missing assets
show the import command instead of silently substituting placeholder content.

```sh
python3 -m unittest discover -s tests -v
godot --headless --audio-driver Dummy --path . --script tests/validate_boot.gd
gamescope --backend headless -w 1280 -h 720 -W 1280 -H 720 -- godot --audio-driver Dummy --path . --script tests/validate_boot.gd -- --output=/tmp/xeno-title-review
```

Add `--full-opening` after `--` to wait for natural completion of Eldridge, or
`--full-stars` to wait for the complete Stars of Tears FMV. Both flags can be used
together. The default checks skip long movies after verifying live playback.
Tests also cover the shared native dependency/lifecycle path, initial logo
progression, original title art, New Game without an FMV, Continue, three sound choices, settings persistence/focus/idle suspension,
the strict idle threshold, alternating movies, controller skip, repeated skip
and missing-asset state. Synthetic sector fixtures contain no original assets.

Captures and logs remain local. Dummy audio prevents tests from using desktop
speakers; the assets retain their original stereo content. Audible output on a
real device is a separate manual check. Research inputs are excluded from the
Godot asset scan through `restoration/.gdignore`.

Sources:

- [Original US manual, Getting Started, printed3](https://dlf.emu-land.net/manuals/psx/Xenogears%20%28U%29.pdf).
- [ADean's Debug Room Guide, Saito movie list and music-video entry](https://gamefaqs.gamespot.com/ps/199365-xenogears/faqs/4415).
- [Recovered title-menu control contract](https://github.com/OpokXeno/xenogears-recomp/blob/master/docs/xenogears/menu/07-memory-card-save-load-and-disc-flows.md).
- Owned US field490/728 and menu overlay; local source images remain unmodified.
