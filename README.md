# Project Zenogias

Project Zenogias (repository `xeno`) is a Xenogears reconstruction project, beginning with the scenario, official-source research and a more accurate English script. The main focus is expanding Disc 2 into a coherent playable campaign while preserving its central story and ending. Disc 1 receives the setup and character work needed to support it.

Xeno consumes the shared WoL engine as the binary SDK published by [RakuenSoftware/wol-engine-release](https://github.com/RakuenSoftware/wol-engine-release) and uses the same underlying **HD2.5D rendering foundation** as its other consumers. Shared rendering belongs in that engine. Xeno owns its game rules, scenario, script, scenes and content. See [the engine boundary](docs/ENGINE_BOUNDARY.txt) and the engine's [repository boundaries](https://github.com/RakuenSoftware/wol-engine/blob/main/docs/repository_boundaries.md).

The runtime is C# on Godot 4.7.2 .NET. The engine is vendored at `addons/wol_engine` as its published SDK: compiled managed and native binaries with empty script stubs, no engine source. Python is used only offline, for disassembly tools and the retail oracles (`oracle/`, the MIPS sandbox checks). Fetch the vendored release's qualified editor, then compile and run Xeno:

```sh
python packaging/vendor_engine.py --commit "$(python -c 'import json; print(json.load(open("addons/wol_engine/VENDOR.json"))["commit"])')" --replace
dotnet build
.cache/engine-editor/linux-x64/Godot_v4.7.2-stable_mono_linux.x86_64 --path .
```

To move to a newer engine, publish its SDK through wol-engine-release, then run `packaging/vendor_engine.py --commit FULL_SHA --replace` and commit `addons/wol_engine`.

A Linux release build (official Godot 4.7.2 .NET export template, ReadyToRun, baked shaders, Wol splash and icon, window title "Project Zenogias") is made with `packaging/export_linux.sh` into `build/export/linux/`; `packaging/check_export_linux.sh --disc-root=DIR OUTDIR` launches it as a player would (splash, boot movie, title, New Game, field 4) after `packaging/export_linux.sh --validation`.

The SDK's qualified editor and managed export references carry the engine's Godot API correction for collection pinning. This setup runs during development, separately from users' disc installation.

The runtime is a testbed for the shared engine. First-run installation copies the game's data off the user's US discs and nothing else. At runtime Xeno runs the original Xenogears scripts and makes the calls to wol-engine: one C# interpreter per script language (field scripts, enemy AI, battle events, battle effects, Gear actions), the world-map program's own task owner, the original sound driver and an MDEC/XA movie decoder, all over one campaign state. The title runs from its own field (490) with its load screen drawn by the original menu program, Settings added; every attract movie request shares an Eldridge → Star of Tears rotation. Ordered community packs can replace movies and music without changing events. See [installation, runtime and validation](docs/BOOT_RUNTIME.md), [the runtime plan](docs/RUNTIME_PLAN.md) and [content packs](docs/CONTENT_PACKS.md).

The route is being requalified on the original scripts (phase P7 of the runtime plan): New Game, the opening and Lahan, the world map with its random battles, menu and exits, field encounters, scripted and Gear battles, merchants, the Gear workshop, party organisation, name entry, the main menu and memory-card saves run from the discs, each checked by a validator that plays with real pad input from New Game's campaign. A field or battle stops with an explicit error naming the interpreter, opcode, operands and script address when it reaches an opcode that is not implemented yet, with a return to the title. This is not full retail parity.


## Reading the reconstruction

The Disc 2 reconstruction material lives outside this repository, in the sibling folder `../xeno-disc2`.

- [Playable campaign brief](../xeno-disc2/PLAYABLE_CAMPAIGN_BRIEF.txt): the continuous fifteen-chapter route.
- [Scenario](../xeno-disc2/SCENARIO.txt): preserved events, proposed gameplay and revelation gates.
- [Expansion drafts](../xeno-disc2/EXPANSION_DRAFT_01.txt): numbered scene drafts continue through the other `EXPANSION_DRAFT_*.txt` files.
- [Perfect Works audit](../xeno-disc2/PERFECT_WORKS_BOTH_DISCS.txt): omissions, supplementary history and material already present in the game.
- [Restoration register](../xeno-disc2/RESTORATION_REGISTER.json) and [source catalogue](../xeno-disc2/SOURCES.json): evidence and remaining verification.
- [English revision records](../xeno-disc2/script/ENGLISH_REVISIONS.json) and [editorial policy](../xeno-disc2/script/EDITORIAL_POLICY.txt): targeted corrections, preservation locks, optional choices and holds.
- [Chronology checks](../xeno-disc2/CHRONOLOGY_PASS_03.txt) and [character knowledge](../xeno-disc2/CHARACTER_KNOWLEDGE.txt): context that new scenes must respect.
- [Emeralda's character arc](../xeno-disc2/EMERALDA_SCENE_PASS.txt) and [antagonist scene plan](../xeno-disc2/ANTAGONIST_SCENE_PLAN.txt): source-based integration and dialogue order for the latest pass.
- [New English script](../xeno-disc2/NEW_SCRIPT.txt): the Japanese-first retranslation of both discs, with its package and tools.

New staging is identified separately from released dialogue, surviving unused material, official supplementary writing and explicit developer statements. The drafts are not presented as a recovered Takahashi screenplay. Playable Margie is the lowest priority; the current scenes use her established NPC role. Hammer's iconic `MAD SKILLZ` moment is preserved.

## Local editorial tools

Build the combined manuscript from the authored scene drafts:

```sh
python3 ../xeno-disc2/build_manuscript.py
```

The script extraction and comparison tools additionally require local source inputs described in their files. Disc images, the book scan, extracted retail scripts, third-party checkouts, downloaded transcripts and generated reports are kept out of Git. Their absence from a checkout does not mean that they were recovered cuts or that the translation is complete.

The English work remains a targeted revision pass. Full Japanese review, runtime order checks, party/location consistency and literary revision are ongoing.
