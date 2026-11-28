# SPDX-License-Identifier: AGPL-3.0-only
"""Setups for the Gear's VRAM moves, screen slots and attachments (GearVm.Screen.cs, GearVm.Attach.cs): 1a's MoveImage
(8004495c), 1b's and 1c's screen slot routines (800a3640, 800a429c) are stubbed and their arguments logged (case key
'calls'); 25 writes the attached Gear (OTHER), which is recorded."""
import struct
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP
from retail_setups_battle import battle, matrix, OTHER, OTHER_SKEL, OTHER_COUNT

CTRL, SLOTS, COLOURS = 0x80180000, 0x80187000, 0x80188000


def logger(log, name, stack, rect=False):
    def stub(box):
        r = [box.cpu.reg_read(x) for x in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
        sp = box.cpu.reg_read(UC_MIPS_REG_SP)
        entry = [name] + r + [box.r32(sp + 0x10 + 4 * i) for i in range(stack)]
        if rect: entry += [box.s16(r[0] + 2 * i) for i in range(4)]
        log.append(entry)
    return stub


def screen(rng, ctrl, skel, prog, frame, active=0):
    extra = battle(rng, ctrl, skel, prog, frame)
    count = rng.randrange(0, 5); ctrl[0x10e] = count
    if rng.random() < 0.5: prog[0x101] = rng.randrange(max(1, count + 1))
    slots = bytearray(0x30 * 8)
    for i in range(8): slots[i * 0x30 + 0x1a] = active
    tail = bytearray(0xc); struct.pack_into('<I', tail, 8, SLOTS)
    extra['memory'][CTRL + 0x110] = bytes(tail)
    extra['memory'][SLOTS] = bytes(slots)
    extra['memory'][0x800d2fc0] = struct.pack('<I', COLOURS)
    if rng.random() < 0.3: struct.pack_into('<h', ctrl, 0x90, -1)
    log = []
    extra['log'] = log
    extra['calls'] = {0x8004495c: logger(log, 'move', 0, rect=True), 0x800a3640: logger(log, 'start', 15), 0x800a429c: logger(log, 'release', 0)}
    return extra


def release(rng, ctrl, skel, prog, frame): return screen(rng, ctrl, skel, prog, frame, active=1)


def attach(rng, ctrl, skel, prog, frame):
    extra = battle(rng, ctrl, skel, prog, frame)
    count = struct.unpack_from('<H', skel, 0xa)[0]
    prog[0x103] = rng.randrange(count)
    prog[0x102] = rng.choice([0xff, 0xfe, 0xfd, 0xfc, 0xfa, 0xf9, 0xf8, 0xf7, 0, 1, 2, 3, 4, 7, 12])
    for r in range(count): skel[r * 0x7c + 0x2c:r * 0x7c + 0x4c] = matrix(rng)
    for r in range(count):
        for a in range(3): struct.pack_into('<i', skel, r * 0x7c + 0x40 + 4 * a, rng.randrange(-0x2000, 0x2000))
    oskel = bytearray(extra['memory'][OTHER_SKEL])
    for a in range(3): struct.pack_into('<i', oskel, 0x5c + 4 * a, rng.randrange(-0x2000, 0x2000))
    extra['memory'][OTHER_SKEL] = bytes(oskel)
    extra['record'] = extra['record'] + [(OTHER, 0x110)]
    return extra


SETUPS = {0x1a: screen, 0x1b: screen, 0x1c: release, 0x25: attach}

# 25's inline MVMVA (800ac2c8..800ac33c) runs on the sandbox's modelled GTE.
from sandbox import Sandbox as _Sandbox
if (0x800ac2c8, 0x800ac340) not in _Sandbox.GTE_RANGES: _Sandbox.GTE_RANGES = _Sandbox.GTE_RANGES + ((0x800ac2c8, 0x800ac340),)
