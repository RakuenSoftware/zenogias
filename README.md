# xeno

A Xenogears reconstruction project, beginning with the scenario, official-source research and a more accurate English script. The main focus is expanding Disc 2 into a coherent playable campaign while preserving its central story and ending. Disc 1 receives the setup and character work needed to support it.

Xeno will consume [RakuenSoftware/wol-engine](https://github.com/RakuenSoftware/wol-engine) and use the same underlying **HD2.5D rendering foundation** as its other consumers. Shared rendering belongs in that engine. Xeno owns its game rules, scenario, script, scenes and content. See [the engine boundary](docs/ENGINE_BOUNDARY.txt) and the engine's [repository boundaries](https://github.com/RakuenSoftware/wol-engine/blob/main/docs/repository_boundaries.md).

The first runnable milestone imports your original US disc assets and runs WoL branding → original logos → Eldridge opening → title menu. Menu inactivity alternates Disc2’s restored Stars of Tears FMV and Eldridge; New Game does not launch an attract movie. The title menu uses original disc lettering, cursor and selection orbs, with New Game, Continue, Sound and the added Settings entry. Xeno embeds the shared engine at `addons/wol_engine`. See [setup, controls and validation](docs/BOOT_RUNTIME.md). Field gameplay, save loading and the full HD2.5D field presentation are subsequent milestones; scenario and script work continues alongside them.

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
