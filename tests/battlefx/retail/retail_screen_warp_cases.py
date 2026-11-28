# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for module 6's screen warp (c3 54): its grid setup 801fc470 (-> 801fc4a8, the block from the heap stub),
then frame by frame the tick 801fc000 and the draw 801fc11c with the double-buffer index 800cbb34 alternating. SquareRoot0
and Square0 run on the modelled coprocessor; ReadGeomOffset / ReadGeomScreen / SetGeomOffset / SetGeomScreen (8004a0bc,
8004a0dc, 8004a12c, 8004a14c) are stubbed (the offset and screen distance set are recorded); RotTransPers3 (8004a67c) is
stubbed to record the coprocessor's rotation and translation and the three corner vectors; AddPrim (80043b48) does
nothing. Recorded for the sampled frames: the block's +38..+60 words, per triangle (in draw order) the corner vectors, the
POLY_GT3's three colours, u/v and texture page. The C# runner (`warpcases`) checks BattleScreenWarp against them.
Usage: retail_screen_warp_cases.py OUT.json"""
import json, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_SP

SAMPLES = {0, 1, 2, 3, 50, 99, 100, 101, 102, 120, 163}


def main():
    out = sys.argv[1]
    with XenogearsDisc(DISCS[1]) as disc: module = disc.file(disc.dirs[14] + 6)
    box = Sandbox(); box.reset(); box.write(0x801fc000, module)
    state = box.run(0x801fc470, limit=8000000)
    block = box.cpu.reg_read(UC_MIPS_REG_V0)
    if state['error']: raise SystemExit(f'setup: {state["error"]}')
    geometry, frames = [], []
    for frame in range(0xa4):
        buffer = frame & 1
        box.w32(0x800c3eb0 + 0x8000 + 0xc84, buffer); box.w32(0x801fce48, 0x80160000)
        # 801fc000 / 801fc11c read the block from a0 + 4: the caller hands the holder whose +4 is the block (801fc470 stores
        # the block at its own +4, so the block itself serves).
        s = box.run(0x801fc000, regs={UC_MIPS_REG_A0: block}, limit=400000)
        if s['error']: raise SystemExit(f'tick {frame}: {s["error"]}')
        calls = []
        def project(b):
            a0, a1, a2 = (b.cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2))
            sp = b.cpu.reg_read(UC_MIPS_REG_SP)
            flag = b.r32(sp + 0x1c)
            b.w32(flag, 0)
            calls.append(dict(rotation=list(b.gte.rotation), translation=list(b.gte.translation), vectors=[list(struct.unpack('<3h', b.read(r, 6))) for r in (a0, a1, a2)]))
            b.cpu.reg_write(UC_MIPS_REG_V0, 0x400)
        geom = []
        stubs = {0x8004a67c: project, 0x80043b48: lambda b: None, 0x8004a0bc: lambda b: None, 0x8004a0dc: lambda b: None,
                 0x8004a12c: lambda b: geom.append(('offset', b.cpu.reg_read(UC_MIPS_REG_A0), b.cpu.reg_read(UC_MIPS_REG_A1))),
                 0x8004a14c: lambda b: geom.append(('screen', b.cpu.reg_read(UC_MIPS_REG_A0)))}
        s = box.run(0x801fc11c, regs={UC_MIPS_REG_A0: block}, limit=8000000, calls=stubs)
        if s['error']: raise SystemExit(f'draw {frame}: {s["error"]}')
        if frame == 0: geometry = geom[:2]
        if frame in SAMPLES:
            words = list(struct.unpack('<8i', box.read(block + 0x38, 0x20))) + list(struct.unpack('<3h', box.read(block + 0x5c, 6)))
            triangles = []
            for t in range(2):
                for row in range(14):
                    for column in range(20):
                        cell = block + 0x64 + t * 0x87a0 + row * 0x9b0 + column * 0x7c
                        prim = box.read(cell + 4 + buffer * 0x28, 0x28)
                        triangles.append(dict(colours=[list(prim[4:7]), list(prim[0x10:0x13]), list(prim[0x1c:0x1f])], uv=[[prim[0xc], prim[0xd]], [prim[0x18], prim[0x19]], [prim[0x24], prim[0x25]]], tpage=struct.unpack_from('<H', prim, 0x1a)[0], code=prim[7]))
            frames.append(dict(frame=frame, words=words, calls=calls, triangles=triangles))
    json.dump(dict(mode=module[0xe14], geometry=geometry, frames=frames), open(out, 'w'))
    print(f'mode {module[0xe14]}, {len(frames)} sampled frames, triangles {sum(len(f["triangles"]) for f in frames)}, projections {sum(len(f["calls"]) for f in frames)}, geometry {geometry}')


if __name__ == '__main__': main()
