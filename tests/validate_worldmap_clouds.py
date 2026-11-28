# SPDX-License-Identifier: AGPL-3.0-only
"""Run the world map's clouds as the retail program runs them (WorldMapClouds): the set-up's 800863e0 (eighty clouds from the
kernel generator 8003fa38) and 800865a0 (the POLY_FT4 templates), then frame after frame the draw task's 80086798, which
calls the frame hook 8009cd40 (the mover 80086700) and links the cloud quads.

The world-map program and the boot executable run in the offline sandbox of validate_worldmap_cutscenes (heap, scratch pad,
the coprocessor kernels 8004920c ...). Every coprocessor instruction of 80086798..80087710 is replaced by a nop and
computed here (CloudGte: the field sandboxes' geometry model with the FLAG register and NCLIP): H 0x100, the offset
(0xa0, centre y), DQA / DQB as 80072bb0's SetFogNearFar(0x800, 0xe80, 0x100) leaves them. The link instructions 80087050,
800872c0, 8008764c are hooked to record each linked primitive and its depth (1f8002d8); its words are read after the draw.

Cases: 'walk' (the playable camera tasks of slots 9 / 10 following a walking party, L1 / R1 frames turning it, the view
80097440, as validate_worldmap_cutscenes.playable) and 'random' (camera record, angles and target drawn at random, the view
from 80097440). --export-cases writes the clouds after the set-up, the seed, and per frame the camera words and the linked
primitives, for the domain contract (--worldmap-clouds=).
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_0, UC_MIPS_REG_A0, UC_MIPS_REG_T3

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent / 'fieldvm'))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import SEED, Sandbox
from tests.validate_worldmap_package import RetailMap
from tests.validate_worldmap_cutscenes import (Cutscene, ANGLES, CAMERA, TARGET, VIEW, HOOK, CENTRE_Y, TASKS, LIST, HELD,
                                               PROJECTION, FOLLOWED, FOLLOWED_HEADING, PADS, wrap)
from psx_gte_model import FullGte, s16, s32, wrap44

INIT, TEMPLATES, MOVER, DRAW, DRAW_END = 0x800863e0, 0x800865a0, 0x80086700, 0x80086798, 0x80087710
LINKS = (0x80087050, 0x800872c0, 0x8008764c)
CLOUDS, DRIFTS = 0x8009d150, 0x8009ceb4
SCRATCH = 0x1f800000


class CloudGte(FullGte):
    """FullGte with the FLAG register (MAC1..3 44-bit overflow, IR1..3, SZ3, divide, MAC0, SX/SY saturation; bit 31 the
    summary of bits 30..23 and 18..13) and NCLIP."""

    def command(self, word):
        self.flag = 0
        function = word & 0x3f
        if function == 0x06:
            (x0, y0), (x1, y1), (x2, y2) = ((s16(v), s16(v >> 16)) for v in self.sxy)
            self.mac[0] = s32(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1)
        elif function in (0x01, 0x30):
            vectors = [self.v[0]] if function == 0x01 else self.v
            for k, vector in enumerate(vectors): self.rtp(vector, k == len(vectors) - 1)
        elif function == 0x12:
            FullGte.command(self, word)
        else:
            raise NotImplementedError(f'COP2 command {word:#x} in the cloud draw')
        if self.flag & 0x7f87e000: self.flag |= 0x80000000

    def rtp(self, vector, last):
        sums = []
        for row in range(3):
            total = self.tr[row] << 12
            for column in range(3): total += self.rt[row * 3 + column] * vector[column]
            if total >= 1 << 43: self.flag |= 1 << (30 - row)
            elif total < -(1 << 43): self.flag |= 1 << (27 - row)
            sums.append(wrap44(total))
        for row in range(3):
            value = s32(sums[row] >> 12); self.mac[row + 1] = value
            if not -0x8000 <= value <= 0x7fff: self.flag |= 1 << (24 - row)
            self.ir[row + 1] = max(-0x8000, min(0x7fff, value))
        z = s32(sums[2] >> 12)
        if not 0 <= z <= 0xffff: self.flag |= 1 << 18
        z = max(0, min(0xffff, z))
        self.sz = [self.sz[1], self.sz[2], self.sz[3], z]
        if self.h < z * 2:
            shift = 0
            while shift < 16 and (z << shift) & 0x8000 == 0: shift += 1
            from psx_gte_model import UNR
            numerator, divisor = self.h << shift, z << shift
            u = UNR[(divisor - 0x7fc0) >> 7] + 0x101
            divisor = (0x2000080 - divisor * u) >> 8
            divisor = (0x80 + divisor * u) >> 8
            n = min(0x1ffff, (numerator * divisor + 0x8000) >> 16)
        else:
            n = 0x1ffff; self.flag |= 1 << 17
        sx = (self.ofx + self.ir[1] * n) >> 16; sy = (self.ofy + self.ir[2] * n) >> 16
        if not -0x400 <= sx <= 0x3ff: self.flag |= 1 << 14
        if not -0x400 <= sy <= 0x3ff: self.flag |= 1 << 13
        sx = max(-0x400, min(0x3ff, sx)); sy = max(-0x400, min(0x3ff, sy))
        self.sxy = [self.sxy[1], self.sxy[2], (sx & 0xffff) | (sy & 0xffff) << 16]
        if last:
            mac0 = self.dqb + self.dqa * n
            if mac0 > 0x7fffffff: self.flag |= 1 << 16
            elif mac0 < -0x80000000: self.flag |= 1 << 15
            self.mac[0] = s32(mac0); ir0 = self.mac[0] >> 12
            if not 0 <= ir0 <= 0x1000: self.flag |= 1 << 12
            self.ir[0] = max(0, min(0x1000, ir0))


def fog(near, far, h):
    """SetFogNearFar 80048ab0 (runtime GteDepthCue.FogNearFar)."""
    span = far - near
    a = int((-near * far) / span); b = int((far << 12) / span)
    dqa = max(-0x8000, min(0x7fff, int((a << 8) / h)))
    return dqa, s32(b << 12)


class Clouds:
    def __init__(self, disc, progress):
        self.box = box = Sandbox(disc); self.cut = cut = Cutscene(box); self.cpu = cpu = box.cpu
        box.call(0x80071b9c, 1, progress); self.record = record = box.word(0x8009c610)
        retail = RetailMap(disc, box.program, record); box.load_map(retail)
        box.write(0x8009c184, struct.pack('<256I', *(0x80100000 + index * 2048 for index in range(256))))
        self.gte = CloudGte(); self.gte.h = PROJECTION; self.gte.ofx = 0xa0 << 16
        self.gte.dqa, self.gte.dqb = fog(0x800, 0xe80, PROJECTION)
        for pc in range(DRAW, DRAW_END, 4):
            word = struct.unpack_from('<I', box.program, pc - 0x8006faf0)[0]; op = word >> 26
            if op in (0x12, 0x32, 0x3a):
                box.write(pc, bytes(4)); cpu.hook_add(UC_HOOK_CODE, self.coprocessor, begin=pc, end=pc, user_data=word)
        for pc in LINKS: cpu.hook_add(UC_HOOK_CODE, self.link, begin=pc, end=pc)
        self.links = []

    def coprocessor(self, cpu, address, size, word):
        gte = self.gte; operation = word >> 26; target = UC_MIPS_REG_0 + (word >> 16 & 31); register = word >> 11 & 31
        if operation == 0x12:
            kind = word >> 21 & 31
            if word & 1 << 25: gte.command(word)
            elif kind == 0: cpu.reg_write(target, gte.read_data(register) & 0xffffffff)
            elif kind == 2: cpu.reg_write(target, gte.read_control(register) & 0xffffffff)
            elif kind == 4: gte.write_data(register, cpu.reg_read(target))
            elif kind == 6: gte.write_control(register, cpu.reg_read(target))
            else: raise NotImplementedError(f'COP2 {word:#x}')
        else:
            memory = (cpu.reg_read(UC_MIPS_REG_0 + (word >> 21 & 31)) + ((word & 0xffff) ^ 0x8000) - 0x8000) & 0xffffffff
            if operation == 0x32: gte.write_data(word >> 16 & 31, struct.unpack('<I', self.box.read(memory, 4))[0])
            else: self.box.write(memory, struct.pack('<I', gte.read_data(word >> 16 & 31) & 0xffffffff))

    def link(self, cpu, address, size, data):
        self.links.append((cpu.reg_read(UC_MIPS_REG_T3), self.box.word(SCRATCH + 0x2d8)))

    def start(self, seed):
        box = self.box; box.word(SEED, seed)
        self.cut.call(INIT); self.cut.call(TEMPLATES); box.word(HOOK, MOVER)
        box.word(0x8009be3c, 0x8009bc40); box.word(0x8009d7f0, 1)
        return dict(seed=seed, after=box.word(SEED) & 0xffffffff, clouds=self.state())

    def state(self):
        box = self.box; base = box.word(CLOUDS) & 0xffffffff; drifts = box.word(DRIFTS) & 0xffffffff
        return [list(struct.unpack('<3i', box.read(base + i * 16, 12))) + list(struct.unpack('<3h', box.read(drifts + i * 8, 6))) for i in range(0x50)]

    def draw(self, centre):
        box = self.box
        buffer = box.word(0x8009be3c) & 0xffffffff; box.word(0x8009be3c, 0x8009bc40 + 0x78 if buffer == 0x8009bc40 else 0x8009bc40)
        box.word(0x8009d7f0, box.word(0x8009d7f0) == 0); box.half(CENTRE_Y, centre); self.gte.ofy = centre << 16
        self.links = []; self.cut.call(DRAW)
        rows = []
        for at, depth in self.links:
            prim = box.read(at, 0x28)
            rows.append([depth, *(v for o in (8, 0x10, 0x18, 0x20) for v in struct.unpack_from('<2h', prim, o)), prim[4], prim[5], prim[6], prim[7],
                         struct.unpack_from('<H', prim, 0x16)[0], struct.unpack_from('<H', prim, 0xe)[0], *(struct.unpack_from('<H', prim, o)[0] for o in (0xc, 0x14, 0x1c, 0x24))])
        return rows

    def words(self):
        box = self.box
        return dict(view=list(struct.unpack('<9h', box.read(VIEW, 18))) + list(struct.unpack('<3i', box.read(VIEW + 0x14, 12))),
                    angles=list(struct.unpack('<3h', box.read(ANGLES, 6))), camera=list(struct.unpack('<8h', box.read(CAMERA, 16))),
                    target=list(struct.unpack('<4i', box.read(TARGET, 16))))


def walk(disc, progress, frames, seed):
    """The playable camera following a walking party (validate_worldmap_cutscenes.playable's camera part)."""
    clouds = Clouds(disc, progress); box = clouds.box; cut = clouds.cut
    case = dict(kind='walk', progress=progress, record=clouds.record, **clouds.start(seed))
    box.word(0x8009bcdc, PROJECTION); box.word(0x8009be10, 1); box.word(TASKS, LIST); box.write(LIST, bytes(0x2000))
    x, z, heading = 0x5000 << 12, 0x2b00 << 12, 0x400
    def follow(x, z):
        y = wrap(box.call(0x80093978, x, z)); box.write(FOLLOWED, struct.pack('<4i', x, y, z, 0)); box.half(FOLLOWED_HEADING, heading); return y
    follow(x, z)
    for slot, init in ((9, 0x80091430), (10, 0x80091b54)): box.call(init, slot)
    rows = []
    for frame in range(frames):
        if frame % 50 != 49: x += 6 << 12; z += 3 << 12
        follow(x, z); box.half(HELD, PADS.get(frame, 0))
        box.call(0x800914d0, 9); box.call(0x80091c18, 10)
        cut.cpu.reg_write(UC_MIPS_REG_A0, CAMERA); cut.call(0x80097440)
        words = clouds.words(); quads = clouds.draw(0x70)
        rows.append(dict(**words, centre=0x70, hook=box.word(HOOK) & 0xffffffff, quads=quads))
    case.update(frames=rows, final=clouds.state()); return case


def scattered(disc, progress, frames, seed):
    """Random cameras: target anywhere, camera record within 0x800 of it, angles drawn, the view from 80097440."""
    clouds = Clouds(disc, progress); box = clouds.box; cut = clouds.cut; rng = random.Random(seed)
    case = dict(kind='random', progress=progress, record=clouds.record, **clouds.start(seed))
    rows = []
    for frame in range(frames):
        tx, tz = rng.randrange(0x8000) << 12 | rng.randrange(0x1000), rng.randrange(0x8000) << 12 | rng.randrange(0x1000)
        box.write(TARGET, struct.pack('<4i', tx, rng.randrange(-0x300, 0x100) << 12, tz, 0))
        pitch, yaw, roll = rng.choice([-0x260, -0x200, rng.randrange(-0x400, 0x100)]), rng.randrange(0x1000), 0
        distance = rng.choice([0x460, 0x300, 0x200, rng.randrange(0x100, 0xa00)])
        from math import sin, cos, pi
        eye = (int(-distance * sin(yaw * pi / 2048) * cos(pitch * pi / 2048)), int(distance * sin(pitch * pi / 2048)) - rng.randrange(0x400), int(-distance * cos(yaw * pi / 2048) * cos(pitch * pi / 2048)))
        box.write(ANGLES, struct.pack('<3h', pitch, yaw, roll)); box.write(CAMERA, struct.pack('<8h', *eye, 0, 0, 0, 0, 0))
        cut.cpu.reg_write(UC_MIPS_REG_A0, CAMERA); cut.call(0x80097440)
        centre = rng.choice([0x70, 0x8c, 0x78])
        words = clouds.words(); quads = clouds.draw(centre)
        rows.append(dict(**words, centre=centre, hook=box.word(HOOK) & 0xffffffff, quads=quads))
    case.update(frames=rows, final=clouds.state()); return case


def main():
    repository = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path, nargs='?', default=repository / 'disc1.bin')
    parser.add_argument('--export-cases', type=Path)
    parser.add_argument('--frames', type=int, default=300)
    args = parser.parse_args()
    cases = []
    with XenogearsDisc(args.disc) as disc:
        for progress, seed in ((0, 0x6b8b4567), (24, 0x2545f491)):
            cases.append(walk(disc, progress, args.frames, seed))
            cases.append(scattered(disc, progress, args.frames, seed ^ 0x5a5a))
    forms = {}
    for case in cases:
        quads = sum(len(row['quads']) for row in case['frames'])
        print(f"XENO_WORLDMAP_CLOUDS kind={case['kind']} progress={case['progress']} record={case['record']} seed={case['seed']:08x}->{case['after']:08x} frames={len(case['frames'])} quads={quads} max_frame={max(len(r['quads']) for r in case['frames'])}", flush=True)
    total = sum(len(r['quads']) for c in cases for r in c['frames'])
    sizes = sorted({q[-3] - q[-4] for c in cases for r in c['frames'] for q in r['quads']})
    print(f'XENO_WORLDMAP_CLOUDS_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} quads={total} texel_sizes={sizes}')
    if args.export_cases: args.export_cases.write_text(json.dumps(cases))


if __name__ == '__main__':
    main()
