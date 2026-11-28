# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for module 3's shatter draw 801fc1a8: a 74h-byte shatter block (+38 a random model matrix, +58 the count,
+6c a TMD object found in the ability banks, +70 random fragments, +64/+68 the packet buffers), a random frame view at
8004fbb8. CompMatrix (8004931c), SetRotMatrix / SetTransMatrix run on the modelled coprocessor; RotTransPers3/4 (8004a67c /
8004a73c) are stubbed to record the coprocessor's rotation and translation and the corner vectors they are handed, in
order. The C# runner (`shatterdrawcases`) checks BattleShatterDrawing.FragmentMatrix / FragmentCorners against them.
Usage: retail_shatter_draw_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from retail_shatter_cases import tmds
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP

KTASK, BLOCK, MODEL, FRAGMENTS, PACKETS, OT = 0x80170000, 0x80170100, 0x80140000, 0x80100000, 0x80120000, 0x80160000
VIEW = 0x8004fbb8


class DrawSandbox(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x8004931c, 0x8004947c),)


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 60
    with XenogearsDisc(DISCS[1]) as disc:
        module = disc.file(disc.dirs[14] + 3)
        models = tmds(disc)
    box = DrawSandbox(); rng = random.Random(11); cases = []
    for c in range(total):
        file, at, tmd = models[rng.randrange(len(models))]
        count = struct.unpack_from('<I', tmd, 12 + 0x14)[0]
        box.reset(); box.write(0x801fc000, module); box.write(MODEL, tmd)
        view = [rng.randrange(-0x1000, 0x1001) for _ in range(9)] + [rng.randrange(-0x2000, 0x2000), rng.randrange(-0x2000, 0x2000), rng.randrange(0x400, 0x4000)]
        box.write(VIEW, struct.pack('<9hh3i', *view[:9], 0, *view[9:]))
        matrix = struct.pack('<9hh3i', *[rng.randrange(-0x1000, 0x1001) for _ in range(9)], 0, *[rng.randrange(-0x800, 0x800) for _ in range(3)])
        fragments = bytearray(rng.randrange(256) for _ in range(count * 0x54))
        for n in range(count):
            for k in range(4):   # corner offsets kept small, as 801fc4c4 makes them
                struct.pack_into('<3h', fragments, n * 0x54 + 0x34 + k * 8, *[rng.randrange(-0x200, 0x200) for _ in range(3)])
        box.write(FRAGMENTS, bytes(fragments))
        block = bytearray(0x74); block[0x38:0x58] = matrix
        struct.pack_into('<I', block, 0x58, count); struct.pack_into('<I', block, 0x6c, MODEL + 12); struct.pack_into('<I', block, 0x70, FRAGMENTS)
        struct.pack_into('<II', block, 0x64, PACKETS, PACKETS + 0x10000)
        box.write(BLOCK, bytes(block)); box.w32(KTASK + 4, BLOCK)
        box.w32(0x800c3eb0 + 0x8000 + 0xc84, rng.randrange(2)); box.w32(0x8005956c, OT); box.w32(OT, 0x00ffffff)
        calls = []
        def project(corners):
            def stub(b):
                regs = [b.cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
                vectors = [list(struct.unpack('<3h', b.read(regs[k], 6))) for k in range(corners)]
                calls.append(dict(rotation=list(b.gte.rotation), translation=list(b.gte.translation), vectors=vectors))
            return stub
        state = box.run(0x801fc1a8, regs={UC_MIPS_REG_A0: KTASK}, limit=4000000, calls={0x8004a67c: project(3), 0x8004a73c: project(4)})
        cases.append(dict(tmd=tmd.hex(), view=view, matrix=matrix.hex(), fragments=bytes(fragments).hex(), count=count, calls=calls, error=state['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, fragments {sum(c["count"] for c in cases)}, projections {sum(len(c["calls"]) for c in cases)}, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
