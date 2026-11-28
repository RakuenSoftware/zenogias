# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for module 4's stretch draw 801fc508 (with its part draw 801fc168): a module block (+38 / +3c the offset,
+48 the sprite task), a sprite task with random built parts (object +30, count +40 bits 2..7, shift +40 bits 8..12, depth
+30), +3c bits 24 / 29 clear. RotTransPers (8004a64c) is stubbed to project a point (x, y, z) to the screen point
(x * k + b, y) with a random k and b (a random otz, no error flag; the depth bias +30 random, the gate's edges included), 8001e148 (the camera-facing frame) to do
nothing, and RotTransPers4 (8004a7bc) to record the four corner vectors it is handed. Recorded: every corner set in order,
and the POLY_FT4 packets made (u/v, CLUT, texture page, colour word, and the order-table entry each is linked into, walked
from the table's 1000h entries). The C# runner (`stretchdrawcases`) checks
BattleStretchDrawing.Copies / PartCorners against them.
Usage: retail_stretch_draw_cases.py OUT.json [count]"""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from oracle.xenogears_disc import XenogearsDisc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_SP

KTASK, BLOCK, SPRITE, OBJECT, PARTS, PACKETS, OT = 0x80170000, 0x80170100, 0x80180000, 0x801a0000, 0x801a1000, 0x80100000, 0x80160000


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 200
    with XenogearsDisc(DISCS[1]) as disc: module = disc.file(disc.dirs[14] + 4)
    box = Sandbox(); rng = random.Random(13); cases = []
    for c in range(total):
        box.reset(); box.write(0x801fc000, module)
        count, shift = rng.randrange(1, 9), rng.choice([0, 0, 1, 2])
        parts = bytearray(rng.randrange(256) for _ in range(count * 0x18))
        for n in range(count):
            struct.pack_into('<hh', parts, n * 0x18, rng.randrange(-80, 80), rng.randrange(-80, 80))
            parts[n * 0x18 + 6] = rng.randrange(1, 64); parts[n * 0x18 + 7] = rng.randrange(1, 64)
        k, b = rng.choice([1, 2, 3]), rng.randrange(-200, 200)
        offset = [rng.randrange(-0x400000, 0x400000), rng.randrange(-0x400000, 0x400000)]
        block = bytearray(0x60); struct.pack_into('<ii', block, 0x38, *offset); struct.pack_into('<I', block, 0x48, SPRITE)
        box.write(BLOCK, bytes(block)); box.w32(KTASK + 4, BLOCK)
        sprite = bytearray(0xb4); struct.pack_into('<I', sprite, 0x20, OBJECT)
        otz, bias = rng.choice([0x100, rng.randrange(0x4000), 0, 4, 0x3ffc]), rng.choice([rng.randrange(0, 0x40), 0, 1, -0x40, 0xfff, 0xfff - 0x40, 0x1000 - 0x40, rng.randrange(-0x8000, 0x8000)])
        struct.pack_into('<h', sprite, 0x30, bias)
        struct.pack_into('<I', sprite, 0x40, count << 2 | shift << 8); struct.pack_into('<I', sprite, 0x3c, rng.randrange(0x100) << 8 & 0xff00)
        box.write(SPRITE, bytes(sprite))
        obj = bytearray(0x54); struct.pack_into('<I', obj, 0x30, PARTS); box.write(OBJECT, bytes(obj)); box.write(PARTS, bytes(parts))
        box.w32(0x80059580, PACKETS); box.w32(0x80059534, PACKETS + 0x40000); box.w32(0x8005956c, OT); box.w32(0x80050100, 2)
        box.write(OT, struct.pack('<I', 0x00ffffff) * 0x1000)
        corners = []
        def project(bx):
            a0, a1, a3 = (bx.cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A3))
            x, y, z = struct.unpack('<3h', bx.read(a0, 6))
            sx = max(-0x8000, min(0x7fff, x * k + b))
            bx.write(a1, struct.pack('<hh', sx, y)); bx.w32(a3, 0); bx.cpu.reg_write(UC_MIPS_REG_V0, otz)
        def project4(bx):
            regs = [bx.cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
            corners.append([list(struct.unpack('<3h', bx.read(r, 6))) for r in regs])
        state = box.run(0x801fc508, regs={UC_MIPS_REG_A0: KTASK}, limit=4000000, calls={0x8004a64c: project, 0x8001e148: lambda bx: None, 0x8004a7bc: project4})
        made = (box.r32(0x80059580) - PACKETS) // 0x28
        linked = {}
        for e in range(0x1000):
            at = box.r32(OT + 4 * e) & 0xffffff
            while at not in (0, 0xffffff) and len(linked) <= made: linked[at | 0x80000000] = e; at = box.r32(at | 0x80000000) & 0xffffff
        packets = []
        for p in range(min(made, 4096)):
            q = box.read(PACKETS + p * 0x28, 0x28)
            packets.append(dict(uv=[[q[0xc], q[0xd]], [q[0x14], q[0x15]], [q[0x1c], q[0x1d]], [q[0x24], q[0x25]]], clut=struct.unpack_from('<H', q, 0xe)[0], tpage=struct.unpack_from('<H', q, 0x16)[0], colour=struct.unpack_from('<I', q, 4)[0], entry=linked.get(PACKETS + p * 0x28, -1)))
        cases.append(dict(parts=bytes(parts).hex(), count=count, shift=shift, k=k, b=b, otz=otz, bias=bias, offset=offset, depth=box.s16(SPRITE + 0x2e), corners=corners, packets=packets, error=state['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, copies of parts {sum(len(c["corners"]) for c in cases)}, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
