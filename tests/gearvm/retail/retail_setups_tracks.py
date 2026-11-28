# SPDX-License-Identifier: AGPL-3.0-only
"""Setups of the Gear rig-state handlers' retail cases (retail_gear_cases.py): a track pool at 800c3d0c (records at
POOLMEM), skeleton records holding tracks of it and parent pointers, and a pose table (controller +14) of synthesized
poses (encodings 0 and 1, statics, stream descriptors, event lists). The pool records and the raw skeleton are
recorded after the run (the generic comparison zeroes the skeleton's pointer fields).
GTE routines these handlers reach are added to the sandbox's modelled ranges: MulMatrix0 8004920c, CompMatrix
8004931c, ApplyMatrix 80049cec."""
import random, struct, sys, os
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../../battlefx/retail'))
import sandbox

sandbox.Sandbox.GTE_RANGES = tuple(sandbox.Sandbox.GTE_RANGES) + ((0x8004920c, 0x80049318), (0x8004931c, 0x80049478), (0x80049cec, 0x80049d38))

POOL, POOLMEM, POOLN, TSIZE = 0x800c3d0c, 0x801a8000, 24, 0x14
POSETAB, POSEMEM, POSESTRIDE, NPOSE = 0x801b0000, 0x801b0100, 0x1000, 8
SKEL, RSIZE, PROG, AT = 0x80181000, 0x7c, 0x80190000, 0x100


def make_pose(rng, count, events=False):
    """A pose record: header 18h bytes, then (encoding 0) nr+1 descriptors, the statics and the streams."""
    encoding = rng.choice([0, 0, 0, 1])
    nr = rng.randrange(0, count + 2); nt = rng.randrange(0, count + 2)
    flags = rng.choice([0, 0, 1, 2, 3]) if encoding == 0 else 0
    duration = rng.randrange(1, 8)
    body = bytearray()
    streams = bytearray()
    if encoding == 0:
        for d in range(nr + 1):
            offs, modes = [], []
            for channel in range(2):
                if rng.random() < 0.3: offs.append(0xffff); modes.append(rng.randrange(256)); continue
                offs.append(len(streams))
                kind = rng.choice([0, 1, 2]) if channel == 0 else rng.choice([0, 1, 2])
                modes.append(kind | rng.choice([0, 0, 0x10, 0x20, 0x40, 0x30]))
                streams += bytes(rng.randrange(256) for _ in range(6 * duration + 8))
            body += struct.pack('<HHBB', offs[0], offs[1], modes[0], modes[1])
    statics = bytearray()
    for b in range(max(nr, nt)):
        if b < nr and not flags & 1: statics += struct.pack('<3h', *(rng.randrange(-0x1000, 0x1000) for _ in range(3)))
        if b < nt and not flags & 2: statics += struct.pack('<3h', *(rng.randrange(-0x800, 0x800) for _ in range(3)))
    data = body + statics + streams
    nev = rng.randrange(1, 3) if events and rng.random() < 0.5 else 0
    evoff = 0x18 + len(data)
    head = struct.pack('<HHHHHHHHhHI', rng.randrange(0x10000), duration, flags, encoding, 0, 0, nr, nt, rng.randrange(-0x400, 0x400), nev, evoff if nev else 0)
    pose = bytearray(head + data)
    if nev: pose += bytes(rng.randrange(256) for _ in range(0x20))
    return bytes(pose)


def common(rng, ctrl, skel, prog, frame, events=False):
    count = struct.unpack_from('<H', skel, 0xa)[0]
    memory, record = {}, []
    # Pool: some records in use, held by records' channels.
    pool = bytearray(rng.randrange(256) for _ in range(POOLN * TSIZE))
    used = [False] * POOLN
    for i in range(POOLN): pool[i * TSIZE] = 0
    free = list(range(POOLN)); rng.shuffle(free)
    for r in range(count):
        base = r * RSIZE
        struct.pack_into('<I', skel, base, 0 if r == 0 or rng.random() < 0.3 else SKEL + rng.randrange(0, r) * RSIZE)
        for channel in range(3):
            if free and rng.random() < 0.45:
                i = free.pop(); used[i] = True; t = i * TSIZE
                pool[t] = 1; pool[t + 1] = rng.choice([0, 1]); pool[t + 2] = rng.choice([3, 4, 5, 6, 3]) | rng.choice([0, 0x10]); pool[t + 3] = rng.choice([0, 1, 2, 0xff, rng.randrange(256)])
                struct.pack_into('<hh', pool, t + 0x10, rng.randrange(-1, 6), rng.randrange(1, 8))
                struct.pack_into('<I', skel, base + 0x70 + channel * 4, POOLMEM + t)
            else:
                struct.pack_into('<I', skel, base + 0x70 + channel * 4, 0)
    hint = next((i for i in range(POOLN) if not used[i]), POOLN)
    memory[POOLMEM] = bytes(pool)
    memory[POOL] = struct.pack('<IHH', POOLMEM, hint, POOLN)
    # Poses: table at controller +14 (entry n at +4 + n*4).
    table = bytearray(4 + NPOSE * 4)
    for n in range(NPOSE):
        pose = make_pose(rng, count, events)
        address = POSEMEM + n * POSESTRIDE
        assert len(pose) <= POSESTRIDE, len(pose)
        struct.pack_into('<I', table, 4 + n * 4, address); memory[address] = pose
    memory[POSETAB] = bytes(table)
    struct.pack_into('<I', ctrl, 0x14, POSETAB)
    record += [(POOLMEM, POOLN * TSIZE), (POOL, 8), (SKEL, count * RSIZE)]
    return dict(memory=memory, record=record)


def pose_arg(rng, ctrl, skel, prog, frame):
    prog[AT + 1] = rng.randrange(NPOSE)
    return common(rng, ctrl, skel, prog, frame)


def pose_events(rng, ctrl, skel, prog, frame):
    prog[AT + 1] = rng.randrange(NPOSE)
    prog[AT + 3] = rng.choice([0, 1])   # repeat (11 12: operand high byte)
    return common(rng, ctrl, skel, prog, frame, events=True)


def transition(rng, ctrl, skel, prog, frame):
    prog[AT + 1] = rng.choice([0, 1])
    prog[AT + 2] = rng.randrange(NPOSE); prog[AT + 3] = rng.choice([0, 1, 0xff])
    prog[AT + 4] = rng.choice([0, 1]); prog[AT + 5] = rng.randrange(0, 9)
    return common(rng, ctrl, skel, prog, frame)


def timeline(rng, ctrl, skel, prog, frame):
    prog[AT + 1] = rng.randrange(NPOSE); struct.pack_into('<h', prog, AT + 2, rng.choice([0, 1]))
    return common(rng, ctrl, skel, prog, frame, events=True)


def record_arg(rng, ctrl, skel, prog, frame):
    count = struct.unpack_from('<H', skel, 0xa)[0]
    prog[AT + 1] = rng.randrange(count + 2)
    return common(rng, ctrl, skel, prog, frame)


def group_arg(rng, ctrl, skel, prog, frame):
    prog[AT + 1] = rng.choice([0, 1, 2, 0xff])
    return common(rng, ctrl, skel, prog, frame)


def bone_track(rng, ctrl, skel, prog, frame):
    count = struct.unpack_from('<H', skel, 0xa)[0]
    prog[AT + 1] = rng.randrange(count)
    prog[AT + 2] = rng.randrange(3) | rng.choice([0, 0x20, 0x40, 0x60, 0x80, 0xa0]); prog[AT + 3] = rng.randrange(4)
    prog[AT + 4] = rng.choice([0, 1, 0xff]); prog[AT + 5] = rng.choice([0, 1])
    for k in range(6): struct.pack_into('<h', prog, AT + 6 + 2 * k, rng.randrange(-0x2000, 0x2000))
    struct.pack_into('<h', prog, AT + 18, rng.randrange(0, 10))
    return common(rng, ctrl, skel, prog, frame)


def record_operand(rng, ctrl, skel, prog, frame):
    count = struct.unpack_from('<H', skel, 0xa)[0]
    struct.pack_into('<h', prog, AT + 2, rng.randrange(count))
    if prog[AT] == 0x62: prog[AT + 1] = rng.randrange(3) | rng.choice([0, 0x20, 0x80, 0xa0])
    return common(rng, ctrl, skel, prog, frame)


def matrices(rng, ctrl, skel, prog, frame):
    count = struct.unpack_from('<H', skel, 0xa)[0]
    ctrl[0x37] = rng.choice([0, 1]); struct.pack_into('<h', ctrl, 0x1c, rng.choice([0x1000, 0x800, 0x1400]))
    for r in range(count):
        base = r * RSIZE
        skel[base + 6] = rng.choice([0, 0, 1]); skel[base + 4] = rng.choice([0, 1]); skel[base + 5] = rng.choice([0, 1])
        for a in range(3):
            struct.pack_into('<h', skel, base + 0x4c + 2 * a, rng.choice([0x1000, 0x1000, 0x800, 0x1800]))
            struct.pack_into('<i', skel, base + 0x5c + 4 * a, rng.randrange(-0x800, 0x800))
        for i in range(0x0c, 0x4c, 2): struct.pack_into('<h', skel, base + i, rng.randrange(-0x1000, 0x1000))
    return common(rng, ctrl, skel, prog, frame)


def turn(rng, ctrl, skel, prog, frame):
    prog[AT + 1] = rng.choice([0, 1, 2, 5])
    return common(rng, ctrl, skel, prog, frame)


def aim(rng, ctrl, skel, prog, frame):
    for a in range(3): struct.pack_into('<h', ctrl, 0x88 + 2 * a, rng.randrange(-0x800, 0x800))
    count = struct.unpack_from('<H', skel, 0xa)[0]
    for a in range(3): struct.pack_into('<i', skel, 0x5c + 4 * a, rng.randrange(-0x800, 0x800))
    return common(rng, ctrl, skel, prog, frame)


SETUPS = {0x38: aim, 0x39: aim, 0x08: group_arg, 0x09: group_arg, 0x0a: record_arg, 0x0b: group_arg, 0x0c: group_arg, 0x0d: record_arg, 0x0e: record_arg,
          0x10: pose_arg, 0x11: pose_events, 0x12: pose_events, 0x13: transition, 0x18: timeline, 0x19: group_arg, 0x1d: bone_track,
          0x1e: group_arg, 0x23: record_operand, 0x27: matrices, 0x40: turn, 0x62: record_operand, 0x6b: record_operand}
