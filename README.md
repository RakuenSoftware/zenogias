# Xenogears

A Xenogears reconstruction. The repository holds the playable game: the runtime that reads the original discs and
runs the original scripts, the scenes that draw them, and the checks that prove the two agree.

The scenario, the source research and the English script work live in a separate project next door, `../xeno-disc2`.
This repository is the runtime and the playable result.

## What it is

Xeno consumes the shared WoL engine as the **binary SDK** published by
[RakuenSoftware/wol-engine-release](https://github.com/RakuenSoftware/wol-engine-release) and uses the same underlying
**HD2.5D rendering foundation** as the engine's other consumers. Shared rendering belongs in that engine. Xeno owns
the game rules, the scenario, the script, the scenes and the content. See [the engine boundary](docs/ENGINE_BOUNDARY.txt)
and the engine's [repository boundaries](https://github.com/RakuenSoftware/wol-engine/blob/main/docs/repository_boundaries.md).

The runtime is **C# on Godot 4.7.2 .NET**. The engine is vendored at `addons/wol_engine` as its published SDK: compiled
managed and native binaries plus empty script identity stubs, **no engine source**. `VENDOR.json` records the release
and the hash of every vendored file; CI verifies it.

Python appears only **offline**, in `oracle/` and the disassembly tools at the repository root. It never runs as part
of the game.

## Building and running

The engine's qualified Godot editor is not vendored; it is extracted to `.cache/engine-editor/` (ignored). Fetch it,
compile and run:

```sh
python packaging/vendor_engine.py --commit "$(python -c 'import json; print(json.load(open("addons/wol_engine/VENDOR.json"))["commit"])')" --replace
dotnet build
.cache/engine-editor/linux-x64/Godot_v4.7.2-stable_mono_linux.x86_64 --path .
```

To move to a newer engine, publish its SDK through wol-engine-release, then run
`packaging/vendor_engine.py --commit FULL_SHA --replace` and commit `addons/wol_engine`.

A Linux release build (official Godot 4.7.2 .NET export template, ReadyToRun, baked shaders, splash and icon) is made
with `packaging/export_linux.sh` into `build/export/linux/`. `packaging/check_export_linux.sh --disc-root=DIR OUTDIR`
launches the result as a player would — splash, boot movie, title, [[vault:v1:f05a7133-65e5-467d-8b2e-f7754ba46159]],
field 4 — after `packaging/export_linux.sh --validation`.

## The discs

Xeno needs the owner's own US Xenogears discs. First-run installation copies the two images off them into
`user://xenogears/` and copies **nothing else** — no assets, no text, no scripts are baked into this repository or
into a build.

At runtime the game reads those copies and runs the original scripts: a **C# interpreter per script language**
(`FieldInterpreter`, `BattleEventInterpreter`, `EnemyAiInterpreter`), the world-map program's own task owner
(`WorldMapProgram`), the Gear action programs, the original sound driver and an MDEC/XA movie decoder, all over one
campaign state. The title runs from its own field (490) with its load screen drawn by the original menu program and
Settings added; every attract movie request shares one Eldridge → Star of Tears rotation.

See [installation, runtime and validation](docs/BOOT_RUNTIME.md), [the runtime plan](docs/RUNTIME_PLAN.md) and
[content packs](docs/CONTENT_PACKS.md).

## Disc 1: played through

The disc 1 route has been played from [[vault:v1:f05a7133-65e5-467d-8b2e-f7754ba46159]] to the disc change (story
progress 249, field 612) on the installed discs, **using normal pad input only**. The run ends with the native "Save?"
prompt, a disc-change save written for disc 2, and a seamless switch into disc 2's first field (670).

`tests/routes/disc1.route` is that run: 5,817 comma-separated steps of field numbers, coordinates and talk/pad/save
steps. It contains no retail text. The memory-card saves, run logs, captures and planning notes stay local and
ignored.

[docs/DISC1_ROUTE.md](docs/DISC1_ROUTE.md) has the route driver, its command line, the step syntax and the hand-off
into disc 2.

Disc 2 itself is not yet playable: the runtime can read and switch to the second disc, but the campaign beyond the
boundary is still being built. That work is scoped in `../xeno-disc2`.

## Checks

The repository is checked at three levels.

- **Offline conversion contracts** — `python -m unittest discover -s tests -p 'test_*.py'`. These read the discs when
  `XENO_TEST_DISC` points at one and skip cleanly when it does not, so CI runs them without retail content.
- **Typed domain contracts** — `dotnet run --project tests/domain/XenoDomainContracts.csproj`. Campaign, roster,
  saves and combat over typed state, with no retail content.
- **Gameplay validators** — the `tests/validate_*.py` and `tests/Validate*.cs` scenes, driven with real pad input
  against the installed discs.

CI runs all of these on the org's **self-hosted** Linux runner. A field or battle that reaches an opcode which is not
implemented yet stops with an explicit error naming the interpreter, the opcode, its operands and the script address,
then returns to the title. This is not full retail parity.

## The reconstruction material

[[vault:v1:b77ab107-10b0-4c57-a380-17b9741784a0]] 2 scenario, the official-source research, the English revision records and their tools live in the sibling
project `../xeno-disc2`, which is its own repository. This repository links out to it rather than owning it:

- [Playable campaign brief](../xeno-disc2/PLAYABLE_CAMPAIGN_BRIEF.txt): the continuous fifteen-chapter route.
- [Scenario](../xeno-disc2/SCENARIO.txt): preserved events, proposed gameplay and revelation gates.
- [Expansion drafts](../xeno-disc2/EXPANSION_DRAFT_01.txt): numbered scene drafts continue through the other `EXPANSION_DRAFT_*.txt` files.
- [[[vault:v1:c3e16f2b-821f-43f0-8fe5-0e3909c9d154]] audit](../xeno-disc2/PERFECT_WORKS_BOTH_DISCS.txt): omissions, supplementary history and material already present in the game.
- [Restoration register](../xeno-disc2/RESTORATION_REGISTER.json) and [source catalogue](../xeno-disc2/SOURCES.json): evidence and remaining verification.
- [English revision records](../xeno-disc2/script/ENGLISH_REVISIONS.json) and [editorial policy](../xeno-disc2/script/EDITORIAL_POLICY.txt): targeted corrections, preservation locks, optional choices and holds.
- [Chronology checks](../xeno-disc2/CHRONOLOGY_PASS_03.txt) and [character knowledge](../xeno-disc2/CHARACTER_KNOWLEDGE.txt): context that new scenes must respect.
- [Emeralda's character arc](../xeno-disc2/EMERALDA_SCENE_PASS.txt) and [antagonist scene plan](../xeno-disc2/ANTAGONIST_SCENE_PLAN.txt): source-based integration and dialogue order for the latest pass.
- [[[vault:v1:a72e1ec6-445c-41fe-ac33-8343dd7643dd]] script](../xeno-disc2/NEW_SCRIPT.txt): the Japanese-first retranslation of both discs, with its package and tools.

New staging is identified separately from released dialogue, surviving unused material, official supplementary writing
and explicit developer statements. The drafts are not presented as a recovered Takahashi screenplay.
[[vault:v1:0f5154ae-5bf1-44a0-8c16-7172ead47cfc]] is the lowest priority; the current scenes use her established NPC
role. Hammer's iconic `MAD SKILLZ` moment is preserved.

## What never belongs in this repository

The discs belong to their owner. The released English and Japanese dialogue, the extracted script corpus, the converted
assets, the book scan, the third-party checkouts and the generated reports **stay on the owner's disk**. The
`.gitignore` covers the disc images, the analysis output, the reference checkouts and the build caches; the sibling
project's `.gitignore` covers the retail corpus and the source archives.

Their absence from a checkout does not mean that they were recovered cuts or that the translation is complete.
