# xeno

A Xenogears reconstruction project, beginning with the scenario, official-source research and a more accurate English script. The main focus is expanding Disc 2 into a coherent playable campaign while preserving its central story and ending. Disc 1 receives the setup and character work needed to support it.

Xeno will consume [RakuenSoftware/wol-engine](https://github.com/RakuenSoftware/wol-engine) and use the same underlying **HD2.5D rendering foundation** as its other consumers. Shared rendering belongs in that engine. Xeno owns its game rules, scenario, script, scenes and content. See [the engine boundary](docs/ENGINE_BOUNDARY.txt) and the engine's [repository boundaries](https://github.com/RakuenSoftware/wol-engine/blob/main/docs/repository_boundaries.md).

The runtime is C# on Godot 4.7.2 .NET, with the pinned engine sources compiled directly into Xeno and native C++ extensions retained. Python handles offline disc conversion. Build the native library and corrected managed API with the engine's SCons build, then compile Xeno:

```sh
python -m SCons -C addons/wol_engine game_root=../.. platform=linux target=template_release arch=x86_64 precision=single -j4
dotnet build
export GODOT_BIN="$(python -c 'import json; print(json.load(open("addons/wol_engine/.dependencies/godot-api/qualified.json"))["executable"])')"
"$GODOT_BIN" --path .
```

A Linux release build (official Godot 4.7.2 .NET export template, ReadyToRun, baked shaders, Wol splash and icon, window title "Xeno") is made with `packaging/export_linux.sh` into `build/export/linux/`; `packaging/check_export_linux.sh --disc-root=DIR OUTDIR` launches it as a player would (splash, boot movie, title, New Game, field 4) after `packaging/export_linux.sh --validation`.

The private editor and managed export references use the same API correction for collection pinning. The original installed SDK is preserved. This setup runs during development, separately from users' disc installation; see [SDK qualification](addons/wol_engine/docs/godot_interop.md).

The runtime is a testbed for the shared engine. First-run installation copies the game's data off the user's US discs and nothing else. At runtime Xeno runs the original Xenogears scripts and makes the calls to wol-engine. (The current code still converts scripts at install time; that is being replaced.) The title/menu uses original artwork with Settings added, and all AMV requests share an Eldridge → Stars of Tears rotation. Ordered community packs can upgrade audiovisual assets without changing events. See [installation and validation](docs/BOOT_RUNTIME.md) and [content packs](docs/CONTENT_PACKS.md).

The qualified route runs from New Game through Lahan, Mountain Path, burning Lahan and Blackmoon Forest’s exit, Dazil, the Grahf/Wyrm encounter and the transport attack and escape, the subsequent Gear duel and cave exploration through Balthasar’s shelter, the first Sand Sensor briefing, original Gear engine and armor purchases, servicing both pilots, and disengaging the Waterfall Grotto and Great Hall sensors, opening the Sand Barrier, and restoring the generator’s main power via the original gondola round trip before Calamity. It covers movement, interactions, original story events and battles on the same campaign roster. Rankar starts with Fei on foot, follows the original transformation and resumes player-controlled Gear combat in the same encounter. The cave adds Bart in Brigandier and a natural encounter combining a Gear with enemies on foot; both pilots use normal player commands and retain their own resources through rewards and field return. A separate mixed encounter fixture also exercises both forms on both sides.

Healing items and Fei’s first Chi/Ether technique (Raijin on foot, Guided Shot in Weltall) use the shared battle input and playback system. Gear combat follows the original Gear rules: attack levels built by basic attacks and spent on the pilot’s learned Gear Deathblows, per-record fuel, Charge, and Bart’s Wild Smile in Brigandier. Gear workshop upgrades, parts purchases/sales and servicing update the canonical equipment, inventory and resources. Its keyboard/controller screen uses imported names and descriptions; it does not yet reproduce the original shop artwork. Party organisation and character/Gear name entry use the same kind of native screen with the original exchange, lock and length rules; the field compass is drawn from its installed artwork. The menu button opens a native main menu under the original field conditions: its top level, the Items screen with the original field item effects, and the Status screen with the original equipment recalculation are converted; File, Gear, Abilities, Equip and the deathblow list are not yet, and say so on screen. Other technique kits, the complete combat HUD, and the remaining cave and Aveh/Nisan route are unfinished. Unsupported scenes show an explicit error with a return to title. Settings supports native graphics quality controls and detected display modes, with movies always fitted to 4:3. This is not full retail parity.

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
