# SPDX-License-Identifier: AGPL-3.0-only
"""Export owned-retail cases for the Battling fight camera.

The fight camera 800796b8(P1, P2) places the look-at reference between the two
fighters and eases the eye toward a point beside the fighter line, inside the
arena circle (800828f8, radius 0x3a00) and above the terrain (80082488). This
offline oracle executes that routine on the original program with the original
terrain, modelling the GTE operations of the helpers it calls (the harness of
validate_battling_math), and writes the cases for XenoDomainContracts to replay
through BattlingCamera. The wall routine reads a word of its own stack frame
that it never writes; the oracle fills the stack with a chosen word per case and
exports it. Original data and exported cases stay local.
"""
import argparse
import json
import math
import random
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
import validate_battling_math as harness
from oracle.xenogears_disc import XenogearsDisc, unpack

CAMERA = 0x800796b8
EYE, REFERENCE = 0x8009871c, 0x8009867c
BEARING, DISTANCE_XZ, SIDE, MIRRORED, DIVISOR, SUSPENDED = 0x80092934, 0x8009284c, 0x8009290c, 0x800928f4, 0x8009287c, 0x8009293c
FIRST, SECOND = 0x80180000, 0x80180100


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export-cases', type=Path, required=True)
    parser.add_argument('--random-cases', type=int, default=20000)
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        executable, overlay, terrain_file = disc.executable(), unpack(disc.file(35)), unpack(disc.file(48))
    assert struct.unpack_from('<I', overlay, CAMERA - harness.OVERLAY)[0] == 0x3c028009, 'Requires the original US Battling program.'
    retail = harness.Retail(executable, overlay)
    call, poke, peek = retail.call, retail.poke, retail.peek
    cells = struct.unpack('<16384I', terrain_file[:0x10000])
    poke(harness.TERRAIN, '16384I', *cells)
    poke(harness.TERRAIN + 0x10000, '8I', *[0] * 8)
    poke(harness.TERRAIN_POINTER, 'I', harness.TERRAIN)
    call(harness.TERRAIN_LOAD, harness.TERRAIN, 0, count=0x4000 * 16, until=harness.TERRAIN_LOAD_END)
    assert retail.finished
    generator = random.Random(0xca3e)

    def run(first, second, eye, divisor, stale):
        retail.cpu.mem_write((harness.STACK - 0x400) & harness.PHYSICAL, struct.pack('<i', stale) * 0x100)
        poke(FIRST, '3i', *first)
        poke(SECOND, '3i', *second)
        poke(EYE, '3i', *eye)
        poke(DIVISOR, 'B', divisor)
        poke(SUSPENDED, 'B', 0)
        retail.wall_rounds = 0
        call(CAMERA, FIRST, SECOND, count=400000)
        assert retail.finished
        return [list(first), list(second), list(eye), divisor, stale, peek(EYE, '3i'), peek(REFERENCE, '3i'), peek(BEARING, 'i')[0], peek(DISTANCE_XZ, 'i')[0],
                peek(SIDE, 'i')[0], peek(MIRRORED, 'B')[0], peek(DIVISOR, 'B')[0], retail.wall_rounds]

    def fighter():
        angle, reach = generator.random() * 2 * math.pi, generator.randint(0, 0x3e80)
        return (0x3f80 + int(reach * math.cos(angle)), -generator.randint(0, 0x500), 0x3f80 + int(reach * math.sin(angle)))

    cases = []
    start = ((0x3e80, 0, 0x3f80), (0x4080, 0, 0x3f80))
    for eye in ((0x4000, -0x400, 0x4800), (0x3f80, -0x200, 0x3f80), (0x3f80 + 0x3a00, -0x300, 0x3f80), (0x3f80, -0x300, 0x3f80 - 0x3a10), (0x100, -0x100, 0x100)):
        for divisor in (100, 0x40, 4, 1):
            cases.append(run(*start, eye, divisor, 0))
            cases.append(run(start[1], start[0], eye, divisor, -0x1000))
    cases.append(run((0x3f80, 0, 0x3f80), (0x3f80, 0, 0x3f80), (0x3f80, -0x300, 0x4400), 100, 0))
    while len(cases) < args.random_cases:
        first = fighter()
        second = fighter() if generator.random() < 0.8 else tuple(value + generator.randint(-0x200, 0x200) for value in first)
        angle = generator.random() * 2 * math.pi
        reach = generator.choice((generator.randint(0, 0x3a00), generator.randint(0x3800, 0x3a40)))
        eye = (0x3f80 + int(reach * math.cos(angle)), -generator.randint(0, 0xa00), 0x3f80 + int(reach * math.sin(angle)))
        if not all(0 <= value < 0x7e00 for value in (eye[0], eye[2], second[0], second[2])):
            continue
        cases.append(run(first, second, eye, generator.choice((100, 100, 0x40, 0x10, 4, 1)), generator.choice((0, generator.randint(-0x2000, 0x2000), generator.randint(-2**20, 2**20)))))
    slid = sum(1 for case in cases if case[-1])
    mirrored = sum(case[10] for case in cases)
    assert slid > 100 and 0 < mirrored < len(cases) and all(case[11] == 100 for case in cases)
    args.export_cases.parent.mkdir(parents=True, exist_ok=True)
    args.export_cases.write_text(json.dumps(dict(terrain=list(cells), octant=retail.table(harness.OCTANT_TABLE, 1025), cases=cases), separators=(',', ':')))
    print(f'XENO_BATTLING_CAMERA_RETAIL_EXPORT cases={len(cases)} wall_limited={slid} mirrored={mirrored} routine={CAMERA:#x}')


if __name__ == '__main__':
    main()
