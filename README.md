# Project Zenogias

Project Zenogias (repository `xeno`) is a Xenogears reconstruction project, beginning with the scenario, official-source research and a more accurate English script. The main focus is expanding Disc 2 into a coherent playable campaign while preserving its central story and ending. Disc 1 receives the setup and character work needed to support it.

Xeno will consume [RakuenSoftware/wol-engine](https://github.com/RakuenSoftware/wol-engine) and use the same underlying **HD2.5D rendering foundation** as its other consumers. Shared rendering belongs in that engine. Xeno owns its game rules, scenario, script, scenes and content. See [the engine boundary](docs/ENGINE_BOUNDARY.txt) and the engine's [repository boundaries](https://github.com/RakuenSoftware/wol-engine/blob/main/docs/repository_boundaries.md).

The runtime is C# on Godot 4.7.2 .NET, with the pinned engine sources compiled directly into Xeno and native C++ extensions retained. Python is used only offline, for disassembly tools and the retail oracles (`oracle/`, the MIPS sandbox checks). Build the native library and corrected managed API with the engine's SCons build, then compile Xeno:

```sh
python -m SCons -C addons/wol_engine game_root=../.. platform=linux target=template_release arch=x86_64 precision=single -j4
dotnet build
export GODOT_BIN="$(python -c 'import json; print(json.load(open("addons/wol_engine/.dependencies/godot-api/qualified.json"))["executable"])')"
"$GODOT_BIN" --path .
```

A Linux release build (official Godot 4.7.2 .NET export template, ReadyToRun, baked shaders, Wol splash and icon, window title "Xeno") is made with `packaging/export_linux.sh` into `build/export/linux/`; `packaging/check_export_linux.sh --disc-root=DIR OUTDIR` launches it as a player would (splash, boot movie, title, New Game, field 4) after `packaging/export_linux.sh --validation`.

The private editor and managed export references use the same API correction for collection pinning. The original installed SDK is preserved. This setup runs during development, separately from users' disc installation; see [SDK qualification](addons/wol_engine/docs/godot_interop.md).

The runtime is a testbed for the shared engine. First-run installation copies the game's data off the user's US discs and nothing else. At runtime Xeno runs the original Xenogears scripts and makes the calls to wol-engine: one C# interpreter per script language (field scripts, enemy AI, battle events, battle effects, Gear actions), the world-map program's own task owner, the original sound driver and an MDEC/XA movie decoder, all over one campaign state. The title runs from its own field (490) with its load screen drawn by the original menu program, Settings added; every attract movie request shares an Eldridge → Star of Tears rotation. Ordered community packs can replace movies and music without changing events. See [installation, runtime and validation](docs/BOOT_RUNTIME.md), [the runtime plan](docs/RUNTIME_PLAN.md) and [content packs](docs/CONTENT_PACKS.md).

The route is being requalified on the original scripts (phase P7 of the runtime plan): New Game, the opening and Lahan, the world map with its random battles, menu and exits, field encounters, scripted and Gear battles, merchants, the Gear workshop, party organisation, name entry, the main menu and memory-card saves run from the discs, each checked by a validator that plays with real pad input from New Game's campaign. A field or battle stops with an explicit error naming the interpreter, opcode, operands and script address when it reaches an opcode that is not implemented yet, with a return to the title. This is not full retail parity.


## Reading the reconstruction

- [Playable campaign brief](restoration/PLAYABLE_CAMPAIGN_BRIEF.txt): the continuous fifteen-chapter route.
- [Scenario](restoration/SCENARIO.txt): preserved events, proposed gameplay and revelation gates.
- [Expansion drafts](restoration/EXPANSION_DRAFT_01.txt): numbered scene drafts continue through the other `EXPANSION_DRAFT_*.txt` files.
- [Perfect Works audit](restoration/PERFECT_WORKS_BOTH_DISCS.txt): omissions, supplementary history and material already present in the game.
- [Restoration register](restoration/RESTORATION_REGISTER.json) and [source catalogue](restoration/SOURCES.json): evidence and remaining verification.
- [English revision records](restoration/script/ENGLISH_REVISIONS.json) and [editorial policy](restoration/script/EDITORIAL_POLICY.txt): targeted corrections, preservation locks, optional choices and holds.
- [Chronology checks](restoration/CHRONOLOGY_PASS_03.txt) and [character knowledge](restoration/CHARACTER_KNOWLEDGE.txt): context that new scenes must respect.
- [Emeralda's character arc](restoration/EMERALDA_SCENE_PASS.txt) and [antagonist scene plan](restoration/ANTAGONIST_SCENE_PLAN.txt): source-based integration and dialogue order for the latest pass.

New staging is identified separately from released dialogue, surviving unused material, official supplementary writing and explicit developer statements. The drafts are not presented as a recovered Takahashi screenplay. Playable Margie is the lowest priority; the current scenes use her established NPC role. Hammer's iconic `MAD SKILLZ` moment is preserved.

## Local editorial tools

Build the combined manuscript from the authored scene drafts:

```sh
python3 restoration/build_manuscript.py
```

The script extraction and comparison tools additionally require local source inputs described in their files. Disc images, the book scan, extracted retail scripts, third-party checkouts, downloaded transcripts and generated reports are kept out of Git. Their absence from a checkout does not mean that they were recovered cuts or that the translation is complete.

The English work remains a targeted revision pass. Full Japanese review, runtime order checks, party/location consistency and literary revision are ongoing.
