# SPDX-License-Identifier: AGPL-3.0-only
"""Setups for the Gear camera handlers (0f 65 66 67 68 69 6a; GearVm.Camera.cs): the battle globals of
retail_setups_battle.battle, plus the camera: the Gear track pool 800c3d0c (records at POOLMEM, some in use), the camera
track table 800c3bac[9] (some slots holding pool records), the camera registers 800c3b84..800c3baa, the drawn eye
800d3354 / target 800d335c, the lock 800c37c8, 800c3df8 and the mode registers 800c3cbc / 800c3cc0. The eye/target
controllers 800c3680 / 800c3684 are 0 (800bc2f0 retires nothing). Recorded: the pool and its header, the table, the
registers, the drawn points, 800c3df8 and the mode registers (and the skeleton, which the track comparison reads)."""
import struct
from retail_setups_battle import battle

POOL, POOLMEM, POOLN, TSIZE = 0x800c3d0c, 0x801a8000, 24, 0x14
SKEL, RSIZE = 0x80181000, 0x7c
CAMERA = (0x800c3b84, 0x28)          # 800c3b84..800c3bab (wait, state, cut, values)
TABLE = (0x800c3bac, 9 * 4)
POINTS = (0x800d3354, 0x10)          # eye 3354..3359, target 335c..3361
MODE = (0x800c3cbc, 8)


def camera(rng, ctrl, skel, prog, frame):
    extra = battle(rng, ctrl, skel, prog, frame)
    memory, record = extra['memory'], list(extra['record'])
    pool = bytearray(rng.randrange(256) for _ in range(POOLN * TSIZE))
    for i in range(POOLN): pool[i * TSIZE] = 1 if rng.random() < 0.4 else 0
    table = bytearray(TABLE[1])
    free = [i for i in range(POOLN) if pool[i * TSIZE]]
    rng.shuffle(free)
    for slot in range(9):
        if free and rng.random() < 0.4: struct.pack_into('<I', table, slot * 4, POOLMEM + free.pop() * TSIZE)
    hint = rng.choice([next((i for i in range(POOLN) if not pool[i * TSIZE]), POOLN), rng.randrange(POOLN + 1)])
    memory[POOLMEM] = bytes(pool)
    memory[POOL] = struct.pack('<IHH', POOLMEM, hint, POOLN)
    regs = bytearray(rng.randrange(256) for _ in range(0x28))
    regs[0] = rng.choice([0xff, 0xff, rng.randrange(8)]); regs[4] = rng.choice([0, 1, 2, 3]); regs[8] = rng.choice([0, 1])
    memory[0x800c3b84] = bytes(regs)
    memory[0x800c3bac] = bytes(table)
    memory[0x800d3354] = bytes(rng.randrange(256) for _ in range(0x10))
    memory[0x800c37c8] = bytes([rng.choice([0, 0, 0, 1])])
    memory[0x800c3df8] = bytes([rng.choice([0, 1])])
    memory[0x800c3cbc] = struct.pack('<ii', rng.choice([1, 5]), rng.randrange(5))
    memory[0x800c3680] = bytes(8)
    # Operands: 65/66 selectors over the special values; 67 tracks 0..6.
    op = prog[0x100]
    if op in (0x65, 0x66):
        prog[0x103] = rng.choice([0xf6, 0xf5, 0xf4, 0xf9, 0xff, 0xfe, 0xfd, rng.randrange(13)])
        prog[0x105] = rng.randrange(1, 9)   # updates
        prog[0x101] = rng.choice([0, 1, rng.randrange(256)])
        prog[0x104] = rng.randrange(0x40)   # arena entry (within the seeded arena)
    if op == 0x67:
        prog[0x103] = rng.randrange(7); prog[0x105] = rng.randrange(1, 9)
        prog[0x104] = rng.choice([0, 0x20, 0x40, 0x60, rng.randrange(256)])   # flags
        prog[0x101] = rng.choice([0, 1, 0x20, 0x21, rng.randrange(256)])
    record += [(POOLMEM, POOLN * TSIZE), (POOL, 8), (SKEL, struct.unpack_from('<H', skel, 0xa)[0] * RSIZE), CAMERA, TABLE, POINTS,
               (0x800c3df8, 1), MODE]
    return dict(memory=memory, record=record)


SETUPS = {op: camera for op in (0x0f, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a)}
