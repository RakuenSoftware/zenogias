# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the GTE depth cue a battle inherits and the FLAG bit 15 gate of its order-table entries: SetFogNearFar
80048ab0(near, far, h) runs from InitGeom's registers (DQA -1062h, DQB 1400000h) with random near / far (the field's e5
operands, s16) and h (the field camera distance 800af9f8); recorded DQA / DQB. Then RotTransPers 8004a64c (projection.py)
projects random points with the battle's H 200h and those registers; recorded the FLAG word and the otz. The C# runner
(`depthcuecases`) checks GteDepthCue.FogNearFar, FieldProjection.Rtps's flags with the cue and BattleCamera.CuedSpriteEntry
(entry 0 when bit 15 is set, 800252f0..80025304).
Then the battle start: from the registers a scene left (InitGeom's; the world map's own cue, InitGeom 80070d30 then its
frame's SetFogNearFar(800h, or b00h when 8009d7cc is 2, e80h, [8009bcdc] = 100h) at 80072d94; random field cues) the
battle module's set-up 8001b844 (game module 2, entry 8001b6c4, called at 8001b748) runs to after its InitGeom call
8001b894; recorded the DQA / DQB the battle then projects with (kind "battle_start"; the runner checks GteDepthCue.Battle).
Usage: retail_depth_cue_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from projection import ProjectingSandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0

V, OUT = 0x80100000, 0x80100100


class Box(ProjectingSandbox):
    GTE_RANGES = ProjectingSandbox.GTE_RANGES + ((0x8004a0a4, 0x8004a0b8), (0x80048bc4, 0x80048c40))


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
    # The battle start. Stubs: 80044110 (ResetGraph / DrawSync), 800379d0 (the set-up's allocations), 8004b4ac (InitGeom's
    # exception-vector install); everything else in 8001b844 up to 8001b89c runs as retail code.
    starts = [('initgeom', None), ('map_exit2', (0xb00, 0xe80, 0x100)), ('map_other', (0x800, 0xe80, 0x100))]
    starts += [(f'field{k}', (rng.randrange(0, 0x800), rng.randrange(0x800, 0x3000), rng.choice([0x200, 0x180, rng.randrange(1, 0x800)]))) for k in range(6)]
    stubs = {0x80044110: lambda b: None, 0x800379d0: lambda b: None, 0x8004b4ac: lambda b: None}
    for name, fog in starts:
        box.reset(); g = box.gte; g.dqa, g.dqb = -0x1062, 0x1400000
        if fog: box.run(0x80048ab0, regs={UC_MIPS_REG_A0: fog[0], UC_MIPS_REG_A1: fog[1], UC_MIPS_REG_A2: fog[2]})
        left = (g.dqa, g.dqb)
        st = box.run(0x8001b844, stop=lambda pc, n: pc == 0x8001b89c, calls=stubs)
        cases.append(dict(kind='battle_start', scene=name, fog=fog, left_dqa=left[0], left_dqb=left[1], dqa=g.dqa, dqb=g.dqb,
                          reached=st['stopped'] == 0x8001b89c, error=st['error']))
    json.dump(cases, open(out, 'w'))
    print('battle_start ' + ' '.join(f"{c['scene']}:{c['left_dqa']},{c['left_dqb']:x}->{c['dqa']},{c['dqb']:x}" for c in cases if c.get('kind')))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"] or any(p["error"] for p in c.get("points", ())))}, bit15 {sum(1 for c in cases for p in c.get("points", ()) if p["flag"] & 0x8000)}')


if __name__ == '__main__': main()
