# SPDX-License-Identifier: AGPL-3.0-only
"""Retail check of a drawn shatter's screen placement: module 3's draw 801fc1a8 run in the MIPS sandbox on the inputs a
Godot run dumped (tests/ValidateDiscBattle --dump-shatter=FILE: the frame's view 8004fbb8, the GTE offset, the kept model
matrix +38, the fragments +70, the TMD object +6c) with the coprocessor's perspective transformation modelled (projection.py:
RTPS / RTPT, H 200h, the dumped OFX / OFY); every corner RotTransPers3 / 4 (8004a67c / 8004a73c) writes into the packets is
compared with the corners the C# view drew. Prints one line per shatter and the retail screen box.
Usage: retail_shatter_projection_check.py DUMP.json"""
import json, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from projection import ProjectingSandbox
from sandbox import DISCS
from oracle.xenogears_disc import XenogearsDisc
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP

KTASK, BLOCK, MODEL, FRAGMENTS, PACKETS, OT = 0x80170000, 0x80170100, 0x80140000, 0x80100000, 0x80120000, 0x80160000
VIEW = 0x8004fbb8


def main():
    dumps = json.load(open(sys.argv[1]))
    with XenogearsDisc(DISCS[1]) as disc: module = disc.file(disc.dirs[14] + 3)
    box = ProjectingSandbox(); failed = 0
    for d in dumps:
        tmd = bytes.fromhex(d['tmd']); count = d['count']
        box.reset(); box.write(0x801fc000, module); box.write(MODEL, tmd[:0x40000])
        v = d['view']; box.write(VIEW, struct.pack('<9hh3i', *v[:9], 0, *v[9:]))
        block = bytearray(0x74); block[0x38:0x58] = bytes.fromhex(d['matrix'])
        struct.pack_into('<I', block, 0x58, count); struct.pack_into('<I', block, 0x6c, MODEL + 12); struct.pack_into('<I', block, 0x70, FRAGMENTS)
        struct.pack_into('<II', block, 0x64, PACKETS, PACKETS + 0x10000)
        box.write(BLOCK, bytes(block)); box.w32(KTASK + 4, BLOCK); box.write(FRAGMENTS, bytes.fromhex(d['fragments']))
        box.w32(0x800c3eb0 + 0x8000 + 0xc84, 0); box.w32(0x8005956c, OT); box.w32(OT, 0x00ffffff)
        g = box.gte; g.h = 0x200; g.ofx = d['offset'][0] << 16; g.ofy = d['offset'][1] << 16
        g.dqa, g.dqb = -0x1062, 0x1400000   # InitGeom 80048bc4's depth cue (only MAC0 / IR0 and FLAG bits 12, 15, 16 use them)
        pointers = []
        def entry(corners, stack):
            def hook(uc, address, size, user):
                sp = uc.reg_read(UC_MIPS_REG_SP); a3 = uc.reg_read(UC_MIPS_REG_A3)
                if corners == 3: targets = [a3, box.r32(sp + 0x10), box.r32(sp + 0x14)]; flag = box.r32(sp + 0x1c)
                else: targets = [box.r32(sp + 0x10 + 4 * k) for k in range(4)]; flag = box.r32(sp + 0x24)
                pointers.append((targets, flag))
            return hook
        retail, flags = [], []
        def leave(uc, address, size, user):
            # At the routine's return (8004a6c8 / 8004a7ac) its corners and flag are in the packet: read them before the next
            # fragment's projection writes there again.
            targets, flag = pointers[-1]
            retail.append([list(struct.unpack('<hh', box.read(t, 4))) for t in targets]); flags.append(box.r32(flag))
        hooks = [box.cpu.hook_add(UC_HOOK_CODE, entry(3, 0), begin=0x8004a67c, end=0x8004a67c), box.cpu.hook_add(UC_HOOK_CODE, entry(4, 0), begin=0x8004a73c, end=0x8004a73c),
                 box.cpu.hook_add(UC_HOOK_CODE, leave, begin=0x8004a6c8, end=0x8004a6c8), box.cpu.hook_add(UC_HOOK_CODE, leave, begin=0x8004a7ac, end=0x8004a7ac)]
        state = box.run(0x801fc1a8, regs={UC_MIPS_REG_A0: KTASK}, limit=8000000)
        for h in hooks: box.cpu.hook_del(h)
        mine = d['corners']
        xs = [p[0] for c in retail for p in c]; ys = [p[1] for c in retail for p in c]
        same = retail == mine
        if not same or state['error']: failed += 1
        differ = [n for n in range(min(len(retail), len(mine))) if retail[n] != mine[n]]
        print(f"SHATTER_PROJECTION tick={d['tick']} fragments={count} projected={len(retail)} match={'yes' if same else 'no'} differ={len(differ)} retail_box=x{min(xs)}..{max(xs)} y{min(ys)}..{max(ys)} on_screen={sum(1 for c in retail if any(0 <= p[0] < 320 and 0 <= p[1] < 224 for p in c))} flags={sorted(set(hex(f & 0x7fffffff) for f in flags))} error={state['error']}")
        for n in differ[:4]: print(f"  fragment {n}: retail {retail[n]} C# {mine[n]}")
    print(f"SHATTER_PROJECTION_CHECK shatters={len(dumps)} failed={failed}")
    return 1 if failed else 0


if __name__ == '__main__': sys.exit(main())
