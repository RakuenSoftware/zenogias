# Project goals

## What this project is

**Zenogias is a scene interpreter for Xenogears.** It is not a decompilation-and-recompilation of the game, and it is
not a port that must be rebuilt whenever the presentation layer changes.

It runs the original Xenogears scripts — the bytecode that ships on the discs — and turns them into calls that any
engine can answer. The game logic is the original game's logic. The presentation is the implementor's.

The aim is a **definitive, reusable play of Xenogears**: a specification that someone can bring up against any engine,
with their own models, textures, events, scripts and translations, and get the same game underneath.

## The shape

```
        the discs  ──▶  scripts, data, assets
                              │
                    ┌─────────┴─────────┐
                    │  scene interpreter │   engine-agnostic core
                    │  typed game state  │   one campaign state, one roster
                    └─────────┬─────────┘
                              │  the interface
                    ┌─────────┴─────────┐
                    │   engine adapter  │   implemented per engine
                    └─────────┬─────────┘
                              │
                         any engine
```

The **interpreter** owns the script: opcodes, scheduling, variables, call frames, the campaign state. It never draws,
never loads a texture and never names an engine type.

The **interface** is what the interpreter asks the world to do. `runtime/field/IFieldHost.cs` is the largest of these:
it declares everything a field opcode handler reaches outside the interpreter, and it names no engine type at all —
not even in a comment.

The **adapter** is the part an implementor writes. It answers the interface with their engine's calls.

### What the code already does this

Measured on the current tree, not aspirational:

- `runtime/field` (72 files), `runtime/worldmap` (47), `runtime/battling` (23) and `runtime/menu` (25) contain **zero**
  references to `Wol.Engine`. The interpreters are already engine-agnostic.
- Sixteen interfaces describe the seam: `IFieldHost`, `IBattleEventHost`, `IBattleEffectHost`, `IFieldSound`,
  `IFieldTextSource`, `IFieldWindowSink`, `IFieldParticleSource`, `IFieldMovieScreen`, `IBattlingSoundOutput`,
  `ICdVolume`, `IMusicReplacement`, `IKernelHeapContents`, `IKernelUpdateObjects`, `IWorldMapTask`,
  `IWorldMapTaskTarget`, `IXenoDiscSource`.
- The engine-specific code is concentrated in the adapter: `runtime/XenoFieldHost.*`, `scenes/field/DiscBattleView.*`,
  `scenes/battling/*` and the state classes that own presentation.

So the structure is present. What is missing is its **publication**: an interface specified well enough to implement
against, and a boundary enforced rather than merely observed.

## What an implementor is expected to bring

None of the following are the interpreter's business, and none of them are fixed by this project:

| | |
| --- | --- |
| **Engine** | Any. The interpreter never calls one; it asks the interface, and the adapter answers. |
| **Models and textures** | Their own, in their own format, replacing retail assets wholesale or partially. |
| **Events** | New events, and new event *scripts*, layered over or replacing the original ones. |
| **Translations** | Their own text, in their own script or language, replacing the released dialogue. |
| **Presentation** | Their own cameras, lighting, UI, effects, presentation timing. |

The retail assets are one *input* to the interpreter, not the output it is fixed to.

### How substitution works today

The runtime already has the mechanism, and it is deliberately narrow:

- **Text.** A content pack can supply a replacement document for `text/field.d<disc>.<field>`; the disc's own dialogue
  block is decoded and the pack's messages are substituted in. `XenoText.Replace` does it, keyed by the field's
  dialogue position. New translations ride this path.
- **Movies.** `fmv/<disc>.<file>` and the three named title movies bind by logical name over the disc's own timeline.
- **Music and sound.** `music/<piece>` and `sound/<piece>`.
- **Pictures.** `title`, `menu_*` and `graphics/*`.

The installer refuses any key that is not one of these audiovisual forms, so a pack can never carry event data or
anything executable. **Widen that vocabulary is future work**: models, textures, event scripts and translated script
blocks need their own key families and their own formats, and they need to be bound by the interpreter rather than
by the presentation layer, so that an implementor without the pack system can substitute them by another route.

## Where the project is going

The phases below are **the plan, not a description of today's tree**. Several are not implemented; that is expected
and not a defect.

They continue the numbering in `docs/RUNTIME_PLAN.md`, where P0-P8 built the runtime that reads the discs and P8 removed
the install-time conversion. These are the phases that follow it.

**Phase 9 — Publish the interface.**
Specify the seam so it can be implemented from the specification, without reading a thousand source files: the
interfaces, their semantics, the retail addresses that justify each member, and the contract each one carries. The
C# interfaces become the reference implementation of that specification. Extend the boundary beyond C# so the interface
can be implemented in another language, and state the engine-agnostic types the interpreter requires of its host.

**Phase 10 — Separate script from event.**
Today the interpreter reads the retail bytecode and there is one script source. The goal is a script layer that is
*overridable*: an implementor can supply their own event scripts, and the interpreter runs either the original
bytecode or the replacement, with the same handler semantics. New events become possible without patching the
interpreter.

**Phase 11 — Separate resources from presentation.**
Models, textures and other assets move from "what the disc happens to carry" to "what the adapter resolves", so an
implementor can bring their own without a pack format and without touching the interpreter.

**Phase 12 — Widen the substitution vocabulary.**
The pack key families grow beyond audiovisual: models, textures, script blocks, event definitions and translations
become first-class replaceable resources with their own formats and their own integrity rules.

**Phase 13 — Make the boundary enforced.**
A check that fails when the interpreter layer names an engine type, so "engine-agnostic" stops being a convention and
becomes a property of the build.

## What stays fixed

The game is the game. The central released narrative and ending are preserved. Newly written material is attributed
as newly written. The interpretation of retail behaviour rests on the original Japanese, on the [[vault:v1:c3e16f2b-821f-43f0-8fe5-0e3909c9d154]]
and on first-party developer information, and it distinguishes a direct developer statement from other official book
writing, from named staff and from fan interpretation.

Preservation is about the **play**, not the assets. An implementor may replace every model and every line of text and
still be running Xenogears, because the interpreter is what makes it Xenogears.

## The relationship to the engine

This project *uses* the shared WoL engine as its own reference adapter and its fastest route to a playable build.
That is an implementation choice, not a dependency of the specification. An implementor who wants Unity, or a
bespoke renderer, or a browser, implements the same interface against their engine and gets the same game.

The engine's own repository keeps the shared rendering foundation. Nothing in the interface may require it.
