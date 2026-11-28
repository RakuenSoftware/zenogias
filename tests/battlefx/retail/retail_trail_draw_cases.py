# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for module 5's trail draw 801fc5c4 (with its width 801fc000 and part draw 801fc110): a module block (+38 the
length, +48..+50 the start, +58 the sprite task), a sprite task with random built parts (object +30, count +40 bits 2..7,
shift +40 bits 8..12, +40 bit 0 random, depth bias +30 random with the gate's edges), random object angles and scales with
+3c bit 28 set (80022038 rebuilds the matrix), a random frame view at 8004fbb8. RotMatrix, ScaleMatrixL, MulMatrix0,
CompMatrix and SetRot/TransMatrix run on the modelled coprocessor; RotTransPers4 (8004a7bc) is stubbed to record the
coprocessor's rotation and translation and the four corner vectors, to write zero flags and to hand back a random otz.
Recorded: the task's place after the draw, every RotTransPers4 call, and the POLY_FT4 packets made (u/v, CLUT, texture
page, colour word, the order-table entry each is linked into, walked from the table's 1000h entries). The C# runner
(`traildrawcases`) checks BattleTrailDrawing.Draw / Matrix / Width / Offsets / PartCorners and BattleCamera.QuadEntry.
Usage: retail_trail_draw_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_SP

KTASK, BLOCK, SPRITE, OBJECT, PARTS, PACKETS, OT = 0x80170000, 0x80170100, 0x80180000, 0x801a0000, 0x801a1000, 0x80100000, 0x80160000
VIEW = 0x8004fbb8


class TrailSandbox(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x8004931c, 0x8004947c), (0x8004920c, 0x8004931c))


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 200
    with XenogearsDisc(DISCS[1]) as disc: module = disc.file(disc.dirs[14] + 5)
    box = TrailSandbox(); rng = random.Random(23); cases = []
    for c in range(total):
        box.reset(); box.write(0x801fc000, module)
        count, shift = rng.randrange(1, 7), rng.choice([0, 0, 1, 2])
        parts = bytearray(rng.randrange(256) for _ in range(count * 0x18))
        for n in range(count):
            struct.pack_into('<hh', parts, n * 0x18, rng.randrange(-80, 80), rng.randrange(-80, 80))
            parts[n * 0x18 + 6] = rng.randrange(1, 64); parts[n * 0x18 + 7] = rng.randrange(1, 64)
        view = [rng.randrange(-0x1000, 0x1001) for _ in range(9)] + [rng.randrange(-0x2000, 0x2000), rng.randrange(-0x2000, 0x2000), rng.randrange(0x400, 0x4000)]
        box.write(VIEW, struct.pack('<9hh3i', *view[:9], 0, *view[9:]))
        length = rng.randrange(-0x8000000, 0x8000000); start = [rng.randrange(-0x4000000, 0x4000000) for _ in range(3)]
        block = bytearray(0x60); struct.pack_into('<i', block, 0x38, length); struct.pack_into('<3i', block, 0x48, *start); struct.pack_into('<I', block, 0x58, SPRITE)
        box.write(BLOCK, bytes(block)); box.w32(KTASK + 4, BLOCK)
        bias = rng.choice([rng.randrange(0, 0x40), 0, -0x40, 0xfff, 0xff0, rng.randrange(-0x8000, 0x8000)]); bit0 = rng.randrange(2)
        sprite = bytearray(0xb4); struct.pack_into('<I', sprite, 0x20, OBJECT); struct.pack_into('<h', sprite, 0x30, bias)
        struct.pack_into('<3i', sprite, 0, *[rng.randrange(-0x4000000, 0x4000000) for _ in range(3)])
        struct.pack_into('<I', sprite, 0x40, count << 2 | shift << 8 | bit0); struct.pack_into('<I', sprite, 0x3c, 0x10000001)
        box.write(SPRITE, bytes(sprite))
        angles = [rng.randrange(-0x8000, 0x8000) for _ in range(3)]; scales = [rng.choice([0x1000, rng.randrange(0, 0x2000)]) for _ in range(3)]
        obj = bytearray(0x54); struct.pack_into('<6h', obj, 0, *angles, *scales); struct.pack_into('<I', obj, 0x30, PARTS)
        box.write(OBJECT, bytes(obj)); box.write(PARTS, bytes(parts))
        box.w32(0x80059580, PACKETS); box.w32(0x80059534, PACKETS + 0x40000); box.w32(0x8005956c, OT); box.w32(0x80050100, 2)
        box.write(OT, struct.pack('<I', 0x00ffffff) * 0x1000)
        calls = []
        def project4(bx):
            regs = [bx.cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
            sp = bx.cpu.reg_read(UC_MIPS_REG_SP)
            for k in range(4): bx.write(bx.r32(sp + 0x10 + 4 * k), struct.pack('<hh', 0, 0))
            bx.w32(bx.r32(sp + 0x20), 0); bx.w32(bx.r32(sp + 0x24), 0)
            otz = rng.choice([rng.randrange(0x4000), 0, 4, 0x3ffc])
            calls.append(dict(rotation=list(bx.gte.rotation), translation=list(bx.gte.translation), vectors=[list(struct.unpack('<3h', bx.read(r, 6))) for r in regs], otz=otz))
            bx.cpu.reg_write(UC_MIPS_REG_V0, otz)
        state = box.run(0x801fc5c4, regs={UC_MIPS_REG_A0: KTASK}, limit=4000000, calls={0x8004a7bc: project4})
        made = (box.r32(0x80059580) - PACKETS) // 0x28
        linked = {}
        for e in range(0x1000):
            at = box.r32(OT + 4 * e) & 0xffffff
            while at not in (0, 0xffffff) and len(linked) <= made: linked[at | 0x80000000] = e; at = box.r32(at | 0x80000000) & 0xffffff
        packets = []
        for p in range(min(made, 4096)):
            q = box.read(PACKETS + p * 0x28, 0x28)
            packets.append(dict(uv=[[q[0xc], q[0xd]], [q[0x14], q[0x15]], [q[0x1c], q[0x1d]], [q[0x24], q[0x25]]], clut=struct.unpack_from('<H', q, 0xe)[0], tpage=struct.unpack_from('<H', q, 0x16)[0], colour=struct.unpack_from('<I', q, 4)[0], entry=linked.get(PACKETS + p * 0x28, -1)))
        cases.append(dict(parts=bytes(parts).hex(), count=count, shift=shift, bit0=bit0, bias=bias, angles=angles, scales=scales, view=view, length=length, start=start,
                          place=list(struct.unpack('<3i', box.read(SPRITE, 12))), after=box.r32(SPRITE + 0x3c), calls=calls, packets=packets, error=state['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, part draws {sum(len(c["calls"]) for c in cases)}, packets {sum(len(c["packets"]) for c in cases)}, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
