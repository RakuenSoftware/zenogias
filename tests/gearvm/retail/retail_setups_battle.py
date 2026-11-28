# SPDX-License-Identifier: AGPL-3.0-only
"""Setups for the battle-side Gear handlers (GearVm.Battle.cs): the battle globals they read are seeded, the ones they
write are recorded. A second Gear controller (OTHER, skeleton OTHER_SKEL) sits in some slots of 800d3368."""
import random, struct

OTHER, OTHER_SKEL, ARENA, PLAY = 0x80182000, 0x80183000, 0x80184000, 0x80186000
OTHER_COUNT = 4
WRITES = [(0x80059464, 4), (0x800591ac, 1), (0x800591b1, 1), (0x800591b4, 2), (0x800d39e4, 2), (0x800d2d4c, 2), (0x800d36bc, 2), (PLAY, 13 * 0x38)]


def matrix(rng):
    """A rotation-like MATRIX: s16 elements within +-1000h, small translation."""
    m = bytearray(0x20)
    for k in range(9): struct.pack_into('<h', m, 2 * k, rng.randrange(-0x1000, 0x1000))
    for k in range(3): struct.pack_into('<i', m, 0x14 + 4 * k, rng.randrange(-0x2000, 0x2000))
    return m


def battle(rng, ctrl, skel, prog, frame):
    memory = {}
    memory[0x800c3e30] = struct.pack('<H', rng.choice([0, 1 << rng.randrange(13), rng.randrange(0x2000)]))
    memory[0x800c3d40] = struct.pack('<H', rng.randrange(13))
    table = bytearray(64 * 4)
    for slot in range(64):
        if rng.random() < 0.4: struct.pack_into('<I', table, slot * 4, OTHER)
    memory[0x800d3368] = bytes(table)
    other = bytearray(rng.randrange(256) for _ in range(0x110))
    for p in (0x4, 0x8, 0xc, 0x10, 0x18, 0x4c, 0x50, 0x54, 0xa0, 0xb4): struct.pack_into('<I', other, p, 0)
    struct.pack_into('<I', other, 4, OTHER_SKEL)
    for p in (0x1c,): struct.pack_into('<h', other, p, rng.randrange(0x400, 0x2000))
    memory[OTHER] = bytes(other)
    oskel = bytearray(rng.randrange(256) for _ in range(OTHER_COUNT * 0x7c))
    for r in range(OTHER_COUNT):
        for p in (0x0, 0x70, 0x74, 0x78): struct.pack_into('<I', oskel, r * 0x7c + p, 0)
        oskel[r * 0x7c + 0xc:r * 0x7c + 0x2c] = matrix(rng); oskel[r * 0x7c + 0x2c:r * 0x7c + 0x4c] = matrix(rng)
        for a in range(3): struct.pack_into('<h', oskel, r * 0x7c + 0x4c + 2 * a, rng.randrange(0x400, 0x2000))
    struct.pack_into('<H', oskel, 0xa, OTHER_COUNT)
    memory[OTHER_SKEL] = bytes(oskel)
    places = bytearray(rng.randrange(256) for _ in range(0x30 * 0x1c))
    for slot in range(0x30): places[slot * 0x1c + 4] = rng.randrange(0x40)   # stations: 800d301c stays below 800d3368
    memory[0x800c3eb0] = bytes(places)
    memory[0x800c360c] = struct.pack('<I', rng.randrange(1, 4))
    memory[0x800c3610] = bytes(4)
    memory[0x800c4000] = bytes(rng.choice([0, 1, 2, 3, 4, 5, 6, 0xf7, 0xff]) for _ in range(8 * 0x48))
    memory[0x800d36b8] = bytes([rng.choice([0, 1])])
    memory[0x800c48e8] = struct.pack('<H', rng.randrange(0x2000))
    memory[0x800591ac] = bytes([rng.randrange(256), rng.randrange(256), rng.randrange(256), rng.choice([0, 1]), 0, 0, 0, 0, rng.randrange(256), rng.randrange(256)])
    memory[0x80059464] = struct.pack('<I', rng.choice([0, 0, 1]))
    memory[0x800d2d68] = struct.pack('<I', rng.choice([0, 1]))
    memory[0x800d39e4] = struct.pack('<H', rng.randrange(0x200))
    memory[0x800d2d4c] = struct.pack('<H', 5); memory[0x800d36bc] = struct.pack('<H', rng.randrange(100))
    memory[0x800d301c] = bytes(rng.choice([0, 0, 1]) for _ in range(0x160))
    memory[0x800658c8] = struct.pack('<I', ARENA)
    memory[ARENA] = bytes(rng.randrange(256) for _ in range(0x1100))
    memory[0x800d3278] = struct.pack('<I', PLAY)
    memory[PLAY] = bytes(13 * 0x38)
    ctrl[0x20] = rng.randrange(12); ctrl[0x21] = rng.randrange(12)   # slot 12's place lies under 800c4000
    # Root scales and motion scale sane (divisors), the goal near the root.
    struct.pack_into('<h', ctrl, 0x1c, rng.randrange(0x400, 0x2000))
    for a in range(3): struct.pack_into('<h', skel, 0x4c + 2 * a, rng.randrange(0x400, 0x2000))
    struct.pack_into('<h', ctrl, 0x8e, rng.randrange(-0x400, 0x400))
    return dict(memory=memory, record=WRITES)


def offset_record(rng, ctrl, skel, prog, frame):
    extra = battle(rng, ctrl, skel, prog, frame)
    count = struct.unpack_from('<H', skel, 0xa)[0]
    struct.pack_into('<h', prog, 0x102, rng.randrange(count))
    return extra


def follow(rng, ctrl, skel, prog, frame):
    extra = battle(rng, ctrl, skel, prog, frame)
    struct.pack_into('<h', prog, 0x102, rng.randrange(OTHER_COUNT))     # 52: record +5a within the other skeleton
    for a in range(3): struct.pack_into('<h', prog, 0x104 + 2 * a, rng.randrange(-0x400, 0x400))
    prog[0x101] = rng.choice([0, 0xff, 0xff, 0xfe, 0xfd, 0xfc, 0xfa, 1, 2, 3, 5, 13, 14, 0x90])
    # +10a 0 (800c3e30 still 0 at the start): ff follows the first bit of an empty mask, slot 0dh, whose "home"
    # 800c3eb0 + 0dh*1ch +0e.. lies in the action records 800c4000 (record 0 +42..+47).
    struct.pack_into('<H', ctrl, 0x10a, rng.choice([0, 0, rng.randrange(0x2000)]))
    return extra


def selector(rng, ctrl, skel, prog, frame):
    extra = battle(rng, ctrl, skel, prog, frame)
    prog[0x101] = rng.choice([0xff, 0xfe, 0xfd, 0xfc, 0xfa, 0xf9, 0xf8, 0xf7, 0, 1, 2, 3, 4, 7, 12])
    ctrl[0x20] = rng.randrange(13); ctrl[0x21] = rng.randrange(13)
    return extra


SETUPS = {op: battle for op in (0x02, 0x03, 0x2f, 0x33, 0x3a, 0x3b, 0x3e, 0x3f, 0x4f, 0x53, 0x54, 0x55, 0x56, 0x59, 0x5a, 0x5e, 0x5f, 0x60, 0x61, 0x6d, 0x6f, 0x70, 0x71, 0x72, 0x73, 0x74)}
SETUPS.update({op: selector for op in (0x4a, 0x51, 0x57, 0x6e)})
SETUPS.update({0x5d: offset_record, 0x52: follow, 0x58: follow}
)

# 800aef68's inline RotTrans (lwc2 800af08c/90, MVMVA 800af09c, swc2 800af0a4..ac) runs on the sandbox's modelled GTE.
from sandbox import Sandbox as _Sandbox
if (0x800af088, 0x800af0b0) not in _Sandbox.GTE_RANGES: _Sandbox.GTE_RANGES = _Sandbox.GTE_RANGES + ((0x800af088, 0x800af0b0),)
