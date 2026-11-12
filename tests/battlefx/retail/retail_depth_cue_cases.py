"""Retail cases for the GTE depth cue a battle inherits and the FLAG bit 15 gate of its order-table entries: SetFogNearFar
80048ab0(near, far, h) runs from InitGeom's registers (DQA -1062h, DQB 1400000h) with random near / far (the field's e5
operands, s16) and h (the field camera distance 800af9f8); recorded DQA / DQB. Then RotTransPers 8004a64c (projection.py)
projects random points with the battle's H 200h and those registers; recorded the FLAG word and the otz. The C# runner
(`depthcuecases`) checks GteDepthCue.FogNearFar, FieldProjection.Rtps's flags with the cue and BattleCamera.CuedSpriteEntry
(entry 0 when bit 15 is set, 800252f0..80025304).
Usage: retail_depth_cue_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from projection import ProjectingSandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0

V, OUT = 0x80100000, 0x80100100


class Box(ProjectingSandbox):
    GTE_RANGES = ProjectingSandbox.GTE_RANGES + ((0x8004a0a4, 0x8004a0b8),)


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 600
    box = Box(); rng = random.Random(23); cases = []
    for c in range(total):
        box.reset(); g = box.gte; g.dqa, g.dqb = -0x1062, 0x1400000
        near = rng.choice([rng.randrange(0, 0x800), rng.randrange(-0x100, 0x2000)])
        far = rng.choice([near + rng.randrange(0, 0x3000), near + rng.randrange(90, 110), rng.randrange(-0x8000, 0x8000)])
        far = max(-0x8000, min(0x7fff, far)); h = rng.choice([0x200, 0x100, 0x180, rng.randrange(1, 0x800)])
        st = box.run(0x80048ab0, regs={UC_MIPS_REG_A0: near & 0xffffffff, UC_MIPS_REG_A1: far & 0xffffffff, UC_MIPS_REG_A2: h})
        dqa, dqb = g.dqa, g.dqb
        points = []
        for k in range(8):
            g.h = 0x200; g.ofx = 0xa0 << 16; g.ofy = 0xa4 << 16
            g.rotation = [0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000]
            z = rng.choice([rng.randrange(0, 0x40), rng.randrange(0, 0x400), rng.randrange(0, 0x10000), rng.randrange(-0x100, 0x20000)])
            g.translation = [rng.randrange(-0x400, 0x400), rng.randrange(-0x400, 0x400), z]
            box.write(V, struct.pack('<4h', 0, 0, 0, 0))
            st2 = box.run(0x8004a64c, regs={UC_MIPS_REG_A0: V, UC_MIPS_REG_A1: OUT, UC_MIPS_REG_A2: OUT + 4, UC_MIPS_REG_A3: OUT + 8})
            points.append(dict(translation=g.translation, flag=box.r32(OUT + 8), otz=box.cpu.reg_read(UC_MIPS_REG_V0) & 0xffffffff, error=st2['error']))
        cases.append(dict(near=near, far=far, h=h, dqa=dqa, dqb=dqb, points=points, error=st['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"] or any(p["error"] for p in c["points"]))}, bit15 {sum(1 for c in cases for p in c["points"] if p["flag"] & 0x8000)}')


if __name__ == '__main__': main()
