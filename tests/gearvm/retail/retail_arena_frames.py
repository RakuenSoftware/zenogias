# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the arena's Gear program (slot 1fh, BattleGears.Arena.cs): the program table at the arena
configuration + u32 +514 (part 1 = animation 0) runs on the battle overlay's program runner 800aad54 in the MIPS sandbox,
once as the start runs it (800aa934: flags -1, one update) and then once per Gear frame (800aaa20: flags 0, one update).
MoveImage (8004495c) and the screen slot start (800a3640) are stubbed and printed with their frame, in the format of
`GearVmTests arena` (ARENA_MOVE lines). Usage: retail_arena_frames.py ARENA FRAMES [DISC]"""
import os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../../battlefx/retail'))
from sandbox import Sandbox, ROOT
from oracle.xenogears_disc import XenogearsDisc
from oracle.containers import parts
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP

CTRL, SKEL, PROG, SLOTS, COLOURS, POOL, SP = 0x80180000, 0x80181000, 0x80190000, 0x80187000, 0x80188000, 0x800c3d0c, 0x801f0000


def main():
    arena, frames = int(sys.argv[1]), int(sys.argv[2]); image = sys.argv[3] if len(sys.argv) > 3 else '/home/virant/dev/wol/xeno/disc1.bin'
    with XenogearsDisc(image) as disc:
        model = parts(disc.file(disc.dirs[15] + 4 + arena * 2)); config = disc.file(disc.dirs[15] + 5 + arena * 2)[4:]
    table = struct.unpack_from('<I', config, 0x514)[0]
    program = parts(config[table:])[1]
    record = parts(model[3])[0]
    box = Sandbox(); box.reset()
    ctrl = bytearray(0x120)
    struct.pack_into('<I', ctrl, 4, SKEL); struct.pack_into('<I', ctrl, 0x10, PROG)
    struct.pack_into('<h', ctrl, 0x1c, struct.unpack_from('<h', record, 8)[0])   # 800a911c: flag 40h keeps the record's +8
    ctrl[0x10e] = record[0x10]; struct.pack_into('<I', ctrl, 0x118, SLOTS)
    struct.pack_into('<h', ctrl, 0x3c, -1); ctrl[0x5c] = 0xff; struct.pack_into('<h', ctrl, 0x98, -1); struct.pack_into('<h', ctrl, 0x3a, -1)
    struct.pack_into('<h', ctrl, 0x8e, 1); struct.pack_into('<h', ctrl, 0x1e, -1); ctrl[0x20] = 0x1f
    skel = bytearray(0x7c); struct.pack_into('<H', skel, 0xa, 1)
    for a in range(3): struct.pack_into('<h', skel, 0x4c + 2 * a, 0x1000)
    box.write(CTRL, ctrl); box.write(SKEL, skel); box.write(PROG, program + bytes(16)); box.write(SLOTS, bytes(0x30 * 8))
    box.write(0x800d2fc0, struct.pack('<I', COLOURS))
    frame = [0]
    def move(b):
        r = b.cpu.reg_read(UC_MIPS_REG_A0)
        x, y, w, h = (b.s16(r + 2 * i) for i in range(4))
        print(f'ARENA_MOVE frame={frame[0]} rect=({x},{y},{w},{h}) to=({b.cpu.reg_read(UC_MIPS_REG_A1)},{b.cpu.reg_read(UC_MIPS_REG_A2)})')
    def start(b):
        sp = b.cpu.reg_read(UC_MIPS_REG_SP); a = [b.cpu.reg_read(x) for x in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
        stack = [struct.unpack('<i', struct.pack('<I', b.r32(sp + 0x10 + 4 * i)))[0] for i in range(15)]
        print(f'ARENA_START frame={frame[0]} slot={(a[0] - SLOTS) // 0x30} mode={a[2]} flags={a[3]:x} args={",".join(str(v if i == 0 else (v & 0xffff) - (0x10000 if v & 0x8000 else 0)) for i, v in enumerate(stack[:14]))}')
        struct.pack_into('<H', bytearray(2), 0, 1); b.write(a[0] + 0x1a, struct.pack('<H', 1))
    def run(flags):
        b = bytearray(0x20); box.write(SP, b)
        state = box.run(0x800aad54, regs={UC_MIPS_REG_A0: CTRL, UC_MIPS_REG_A1: POOL, UC_MIPS_REG_A2: flags, UC_MIPS_REG_A3: 1, UC_MIPS_REG_SP: SP}, calls={0x8004495c: move, 0x800a3640: start})
        if not state['returned']: raise SystemExit(f'frame {frame[0]}: {state}')
        if state['error']: print(f'ARENA_NOTE frame={frame[0]} {state["error"]}')
    run(-1)
    for f in range(1, frames + 1): frame[0] = f; run(0)
    cursor = box.r32(CTRL + 0x10)
    print(f'ARENA_STATE frame={frames} cursor=0x{cursor - PROG:x} counter={box.s16(CTRL + 0x40)}')


if __name__ == '__main__': main()
