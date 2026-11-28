# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for RotTransPers 8004a64c (RTPS on the modelled coprocessor, projection.py) and RotTransPers4 8004a7bc
(RTPT + RTPS + AVSZ4): random rotations, translations and vectors with the battle's H 200h and GTE offset (a0h, a4h);
recorded: the screen points written, the otz handed back (8004a64c: SZ3 >> 2; 8004a7bc: OTZ) and the flag word. The C#
runner (`projectioncases`) checks FieldProjection.RotTransPers, BattleCamera.SpriteEntry's otz and BattleCamera.QuadOtz.
Usage: retail_projection_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from projection import ProjectingSandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_SP

V, OUT, STACK = 0x80100000, 0x80100100, 0x80100200


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 2000
    box = ProjectingSandbox(); rng = random.Random(31); cases = []
    for c in range(total):
        box.reset(); g = box.gte; g.h = 0x200; g.ofx = 0xa0 << 16; g.ofy = 0xa4 << 16; g.dqa, g.dqb = -0x1062, 0x1400000
        g.rotation = [rng.randrange(-0x1000, 0x1001) for _ in range(9)]
        g.translation = [rng.randrange(-0x2000, 0x2000), rng.randrange(-0x2000, 0x2000), rng.choice([rng.randrange(-0x400, 0x8000), rng.randrange(0, 0x40000), rng.randrange(0, 0x300)])]
        vectors = [[rng.randrange(-0x800, 0x800) for _ in range(3)] for _ in range(4)]
        for k, vec in enumerate(vectors): box.write(V + 8 * k, struct.pack('<3hh', *vec, 0))
        sp = box.cpu.reg_read(UC_MIPS_REG_SP) if False else 0x801ff000
        # RotTransPers(v, sxy, p, flag)
        state = box.run(0x8004a64c, regs={UC_MIPS_REG_A0: V, UC_MIPS_REG_A1: OUT, UC_MIPS_REG_A2: OUT + 4, UC_MIPS_REG_A3: OUT + 8, UC_MIPS_REG_SP: sp}, limit=10000)
        single = dict(sxy=list(struct.unpack('<hh', box.read(OUT, 4))), otz=struct.unpack('<i', struct.pack('<I', box.cpu.reg_read(UC_MIPS_REG_V0)))[0], flag=box.r32(OUT + 8), error=state['error'])
        # RotTransPers4(v0..v3, sxy0..3, p, flag)
        for k in range(6): box.w32(sp + 0x10 + 4 * k, OUT + 0x20 + 4 * k)
        state = box.run(0x8004a7bc, regs={UC_MIPS_REG_A0: V, UC_MIPS_REG_A1: V + 8, UC_MIPS_REG_A2: V + 16, UC_MIPS_REG_A3: V + 24, UC_MIPS_REG_SP: sp}, limit=10000)
        quad = dict(sxy=[list(struct.unpack('<hh', box.read(OUT + 0x20 + 4 * k, 4))) for k in range(4)], otz=box.cpu.reg_read(UC_MIPS_REG_V0) & 0xffffffff, error=state['error'])
        cases.append(dict(rotation=g.rotation, translation=g.translation, vectors=vectors, single=single, quad=quad))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["single"]["error"] or c["quad"]["error"])}')


if __name__ == '__main__': main()
