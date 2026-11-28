# SPDX-License-Identifier: AGPL-3.0-only
"""Run the world map's sky as the retail program draws it (WorldMapSky): the set-ups' templates 800736dc (the gradient's
POLY_G4) and 800739b8 (the horizon's POLY_FT4 and its two draw-mode packets), then frame after frame the draw task's
80073b04 (horizon) and 800737ec (gradient).

The sandbox is validate_worldmap_clouds.Clouds (validate_worldmap_cutscenes' offline machine with the map loaded). The
kernel routines the sky calls run as retail code: RotMatrixYXZ 8004a92c on the CPU; CompMatrix 8004931c, SetRotMatrix
80049efc, SetTransMatrix 80049f8c and RotTransPers4 8004a73c with each coprocessor instruction computed by CloudGte (H 0x100,
the offset (0xa0, centre y), DQA / DQB as SetFogNearFar(0x800, 0xe80, 0x100) leaves them). The link points are hooked:
80073940 (the gradient: the band's packet s0 and its slot a0 >> 2) and 80073d3c (the horizon: the slot v0; its packets are
the buffer's two at 8009c744). --export-cases writes per frame the camera words and the linked packets for the domain
contract (--worldmap-sky=).
"""
import argparse
import json
import random
import struct
import sys
from math import cos, pi, sin
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_S0, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent / 'fieldvm'))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_clouds import Clouds
from tests.validate_worldmap_cutscenes import ANGLES, CAMERA, TARGET, CENTRE_Y

GRADIENT_TEMPLATES, HORIZON_TEMPLATES, HORIZON, GRADIENT = 0x800736dc, 0x800739b8, 0x80073b04, 0x800737ec
KERNELS = ((0x8004931c, 0x80049478), (0x80049efc, 0x80049f2c), (0x80049f8c, 0x80049fac), (0x8004a73c, 0x8004a7b4))
HORIZON_PACKETS, MODES, BUFFER, YAW = 0x8009c744, (0x8009d3d8, 0x8009d3e4), 0x8009d7f0, 0x8009bd3a


class Sky(Clouds):
    def __init__(self, disc, progress):
        Clouds.__init__(self, disc, progress)
        box = self.box; cpu = self.cpu
        for begin, end in KERNELS:
            for pc in range(begin, end, 4):
                word = box.word(pc) & 0xffffffff; op = word >> 26
                if op in (0x12, 0x32, 0x3a):
                    box.write(pc, bytes(4)); cpu.hook_add(UC_HOOK_CODE, self.coprocessor, begin=pc, end=pc, user_data=word)
        cpu.hook_add(UC_HOOK_CODE, self.band, begin=0x80073940, end=0x80073940)
        cpu.hook_add(UC_HOOK_CODE, self.horizon, begin=0x80073d3c, end=0x80073d3c)
        self.cut.call(GRADIENT_TEMPLATES); self.cut.call(HORIZON_TEMPLATES)
        self.modes = [box.read(at, 0xc).hex() for at in MODES]

    def band(self, cpu, address, size, data):
        self.bands.append((cpu.reg_read(UC_MIPS_REG_S0), cpu.reg_read(UC_MIPS_REG_A0) >> 2))

    def horizon(self, cpu, address, size, data):
        self.horizons.append(cpu.reg_read(UC_MIPS_REG_V0))

    def frame(self, centre):
        box = self.box; buffer = box.word(BUFFER) & 1
        box.half(CENTRE_Y, centre); self.gte.ofy = centre << 16
        self.bands = []; self.horizons = []
        self.cut.call(HORIZON); self.cut.call(GRADIENT)
        rows = []
        for slot in self.horizons:
            for at in (HORIZON_PACKETS + 0x28 * buffer, HORIZON_PACKETS + 0x50 + 0x28 * buffer):
                p = box.read(at, 0x28)
                rows.append(['ft4', slot, *(v for o in (8, 0x10, 0x18, 0x20) for v in struct.unpack_from('<2h', p, o)), p[4], p[5], p[6], p[7],
                             struct.unpack_from('<H', p, 0x16)[0], struct.unpack_from('<H', p, 0xe)[0], *(struct.unpack_from('<H', p, o)[0] for o in (0xc, 0x14, 0x1c, 0x24))])
        for at, slot in self.bands:
            p = box.read(at, 0x24)
            rows.append(['g4', slot, *(v for o in (8, 0x10, 0x18, 0x20) for v in struct.unpack_from('<2h', p, o)), p[7],
                         *(struct.unpack_from('<I', p, o)[0] & 0xffffff for o in (4, 0xc, 0x14, 0x1c))])
        box.word(BUFFER, buffer ^ 1)
        return rows


def cameras(disc, progress, frames, seed):
    sky = Sky(disc, progress); box = sky.box; cut = sky.cut; rng = random.Random(seed)
    case = dict(progress=progress, record=sky.record, modes=sky.modes, frames=[])
    for frame in range(frames):
        tx, tz = rng.randrange(0x8000) << 12 | rng.randrange(0x1000), rng.randrange(0x8000) << 12 | rng.randrange(0x1000)
        box.write(TARGET, struct.pack('<4i', tx, rng.randrange(-0x300, 0x100) << 12, tz, 0))
        pitch = rng.choice([-0x260, -0x200, -0x100, 0, rng.randrange(-0x800, 0x800)])
        yaw, roll = rng.randrange(0x10000) - 0x8000, rng.choice([0, 0, 0, rng.randrange(-0x100, 0x100)])
        distance = rng.choice([0x460, 0x300, 0x200, rng.randrange(0x100, 0xa00)])
        eye = (int(-distance * sin(yaw * pi / 2048) * cos(pitch * pi / 2048)), int(distance * sin(pitch * pi / 2048)) - rng.randrange(0x400), int(-distance * cos(yaw * pi / 2048) * cos(pitch * pi / 2048)))
        box.write(ANGLES, struct.pack('<3h', pitch, yaw, roll)); box.write(CAMERA, struct.pack('<8h', *eye, 0, 0, 0, 0, 0))
        cut.cpu.reg_write(UC_MIPS_REG_A0, CAMERA); cut.call(0x80097440)
        centre = rng.choice([0x70, 0x8c, 0x78])
        words = sky.words(); rows = sky.frame(centre)
        case['frames'].append(dict(**words, yaw_word=struct.unpack('<h', box.read(YAW, 2))[0], centre=centre, packets=rows))
    return case


def main():
    repository = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path, nargs='?', default=repository / 'disc1.bin')
    parser.add_argument('--export-cases', type=Path)
    parser.add_argument('--frames', type=int, default=400)
    args = parser.parse_args()
    cases = []
    with XenogearsDisc(args.disc) as disc:
        for progress, seed in ((0, 0x1234), (24, 0x5678)):
            cases.append(cameras(disc, progress, args.frames, seed))
    for case in cases:
        bands = sum(1 for f in case['frames'] for r in f['packets'] if r[0] == 'g4'); horizon = sum(1 for f in case['frames'] for r in f['packets'] if r[0] == 'ft4')
        print(f"XENO_WORLDMAP_SKY progress={case['progress']} record={case['record']} frames={len(case['frames'])} bands={bands} horizon={horizon} modes={case['modes']}", flush=True)
    bands = sum(1 for c in cases for f in c['frames'] for r in f['packets'] if r[0] == 'g4')
    skipped = sum(4 - sum(1 for r in f['packets'] if r[0] == 'g4') for c in cases for f in c['frames'])
    print(f'XENO_WORLDMAP_SKY_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} bands={bands} skipped_bands={skipped} horizon={sum(1 for c in cases for f in c["frames"] for r in f["packets"] if r[0] == "ft4")}')
    if args.export_cases: args.export_cases.write_text(json.dumps(cases))


if __name__ == '__main__':
    main()
