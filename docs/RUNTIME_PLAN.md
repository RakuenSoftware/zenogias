# Runtime plan (binding)

Decided by the project owner on 2026-11-11. This replaces install-time conversion.

## Target

- **Install** copies the game's data off the user's discs and nothing else: every file in the disc's file table, the
  movie streams as raw sectors, and the boot executable, with a SHA-256 per file. No converted output.
- **Runtime** runs the original Xenogears scripts from those files. Each instruction makes the calls to wol-engine
  (actors, motion, camera, dialogue, sound, scene lifecycle) or to Xeno's typed game state (party, items, combat rules).
- Everything is C#. Python stays only for disassembly tools and retail oracles (the MIPS sandbox checks).

## Shape: a script executor

Xeno is fundamentally a script executor. Each interpreter reads the original bytecode from the disc, decodes the
opcode once, and runs the one Xeno handler for it; the handler interprets the opcode into wol-engine calls (or into
Xeno's typed game state). There is no intermediate converted program, no per-script code and no second path.

## One of everything

- One campaign state (`XenoWorld`) owns the party, characters, Gears, inventory, gold, variables and flags. Battles,
  menus, shops, the world map and field scripts all read and change that same state. There is one roster: no battle
  "declared party", no menu-only or map-only copy. A battle's party is the live party, set up the way retail does it.
- One implementation of each rule, decoder, opcode and engine call path. Before writing something, find the existing
  implementation and use or extend it; a second implementation of anything is a defect.
- Reuse the existing C# (typed rules, engine features, state owners) wherever it fits; replace only its data source or
  its caller.

## Implement once

- Each script language has exactly one interpreter with one opcode table: field scripts, enemy AI programs, battle
  event programs, battle effect programs, Gear action programs, world-map programs. Two-byte opcode families get a
  sub-table inside their interpreter. Operand decoding (immediate vs variable), variables, branches, waits and calls
  are written once and shared by every handler.
- An opcode is implemented once and from then on applies to every script on every disc.
- No special handling: a handler never checks which field, battle, formation or actor it runs in. Where retail behaves
  differently, the difference comes from state (entity flags, variables, scene mode); model that state as retail does.
  An architecture test fails the build on field/battle/actor-number conditions in interpreter or decoder code.
- No allowlists: no verified-field lists, segment field lists, declared rosters, per-field fix-up passes or per-stage
  special routes. A field or battle runs when every opcode it uses is implemented. An unimplemented opcode stops with
  interpreter, opcode, operands and script address, wherever it appears.
- Data the same way: one TMD decoder, one sprite-bank decoder, one walkmesh reader, one texture/VRAM loader, one text
  decoder, one sound-driver host, one movie decoder, serving every field, battle and map on both discs.
- Progress is measured per opcode: the opcode scanner lists, per interpreter, every opcode used on the disc, its
  count, where it occurs and whether it is implemented. Work is chosen by usage and route order, never per field.

## Reused

- Typed C# rules (combat, Gear, world-map mover/ship/encounters, menus, shops, saves) stay; they read their data from
  the disc files instead of converted JSON.
- wol-engine features are what the interpreters call.
- The handoffs in `xeno-agents/`, this repository's docs and the retail oracles (`oracle/`, the MIPS sandbox checks) are
  the specification of retail behaviour (with addresses). The former Python converter, removed in P8, remains in the
  repository history as reference only; its per-field lists and patches are exactly what this plan removed.
- Route stages (real input) are the acceptance tests.

## Phases

- **P0 Install copy.** C# disc reader (`runtime/disc/XenoDisc.cs`), Startup copies disc 1 and 2 to
  `user://xenogears/disc<N>/` (layout in `XenoDiscInstall`), checksums verified. Acceptance: both discs install in
  minutes, every checksum matches.
- **P1 Generic decoders.** Walkmesh, TMD models, textures/VRAM, sprite banks, rigs, text/fonts. Acceptance: field
  renders match captures of the current pipeline.
- **P2 Field interpreter.** Opcode scanner; core (per-actor script slots, retail scheduling: at most 8 instructions per
  actor per frame, 0x401 per frame overall, startup scripts synchronous; variables, branches, waits, calls); then
  opcode families. Acceptance: the qualified route plays from New Game with real input.
- **P3 Sound and movies at runtime.** The sound driver runs in the engine's CPU/SPU sandbox at runtime; STR movies
  decode in C# (MDEC).
- **P4 World map** from disc files; existing typed control reused.
- **P5 Battle interpreters** (AI, event, effect, Gear action) and battle data at load time.
- **P6 Menus, shops, title** tables from disc.
- **P7 Requalify and continue** the route from New Game to the Bledavik exit, then S03..S17.
- **P8 Remove** install-time conversion, manifests and formats. **Done (2026-11-12):** the converter, its installer step,
  its manifest and every intermediate format, the switch between paths and the converted-only runtime and checks
  are deleted; the world map has its own host; packs bind by logical name on the disc path.

Order: P0 and the P2 core first; then P1, P2 families, P3, P4 in parallel; P5 once fields run; P7 follows each
piece; P8 last.
