# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the playable world map's fader (task slot 0: init 800923a8, update 800925a0).

The world-map program and executable run in the offline sandbox (tests/validate_worldmap_encounters.Sandbox). As the map's
entry and the return from a battle run them: the set-up's constant stores 800722c4..80072378 as retail code (fader draw mode
8009cca4 = 2, step 8009d3cc = 4, busy flag 8009c178 = 1 among them), then slot 0's init 800923a8(0) (level +0x50 = 0xf8,
the POLY_G4 tiles at 8009ce6c / 8009ce90 and their draw-mode packet 8009d310 from GetTPage(0, [8009cca4], 0x380, 0x100)).
Then per frame the draw buffer 8009d7f0 alternates and the update 800925a0(0) runs; each row records what it returned
(1 running, 3 ended), the level +0x50, the busy flag, the tile it linked this frame (its colour bytes and whether the
ordering table's nearest slot, [[8009be3c] + 0x70], now points at it) and the abr of the draw-mode packet.

--export-cases writes the rows for the domain contract (--worldmap-fader=).
"""
import argparse
import json
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import Sandbox
from tests.validate_worldmap_cutscenes import Cutscene, TASKS, LIST, ORDERING_TABLES

INIT, UPDATE = 0x800923a8, 0x800925a0
STEP, BLEND, BUSY, BUFFER, DRAW = 0x8009d3cc, 0x8009cca4, 0x8009c178, 0x8009d7f0, 0x8009be3c
TILES, MODES = 0x8009ce6c, 0x8009d310


def run(disc, fade_out):
    box = Sandbox(disc); cut = Cutscene(box)
    box.word(TASKS, LIST); box.write(LIST, bytes(0x2000))
    box.cpu.emu_start(0x800722c4, 0x80072378, count=10000)
    setup = dict(step=box.word(STEP), blend=box.word(BLEND), busy=box.word(BUSY))
    box.word(DRAW, 0x8009bc40); box.word(BUFFER, 0)
    box.call(INIT, 0)
    slot = LIST
    rows = []; ended = None
    for frame in range(160):
        if fade_out and ended is not None and frame == ended + 4:
            box.half(slot + 4, 0xd)
        buffer = 1 - (box.word(BUFFER) & 1); box.word(BUFFER, buffer)
        table = box.word(box.word(DRAW) + 0x70) & 0xffffffff
        box.write(table, struct.pack('<I', 0x00ffffff))
        result = box.call(UPDATE, 0) & 0xffffffff
        tile = TILES + buffer * 0x24
        # 80092840..800928dc: the tile, then the draw-mode packet, each put at the front of the nearest slot.
        linked = (box.word(table) & 0xffffff) == (MODES & 0xffffff) and (box.word(MODES) & 0xffffff) == (tile & 0xffffff)
        colour = list(box.read(tile + 4, 3)) if linked else None
        mode = struct.unpack('<I', box.read(MODES + 4, 4))[0]
        rows.append(dict(frame=frame, result=result, level=box.word(slot + 0x50), busy=box.word(BUSY), linked=int(linked), colour=colour, abr=(mode >> 5) & 3, phase=box.half(slot + 0x20)))
        if result == 3 and ended is None:
            ended = frame
            if not fade_out: break
            box.half(slot, 1)    # the runner keeps a slot whose update returned 3 only until the next registration; slot 0 is the fader
        if fade_out and ended is not None and frame > ended + 4 and box.word(BUSY) == 0: break
    return dict(fade_out=int(fade_out), setup=setup, rows=rows)


def main():
    repository = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path, nargs='?', default=repository / 'disc1.bin')
    parser.add_argument('--export-cases', type=Path)
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        cases = [run(disc, False)]
    rows = cases[0]['rows']
    drawn = [row['colour'][0] for row in rows if row['linked']]
    print(f"XENO_WORLDMAP_FADER_ORACLE setup={cases[0]['setup']} frames={len(rows)} first={drawn[0] if drawn else None} last={drawn[-1] if drawn else None} ended={rows[-1]['frame']} abr={rows[0]['abr']}")
    if args.export_cases: args.export_cases.write_text(json.dumps(cases))


if __name__ == '__main__':
    main()
