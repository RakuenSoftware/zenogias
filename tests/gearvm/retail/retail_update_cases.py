# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the Gear track engine 800a0838(pool 800c3d0c, skeleton, group, scale): one update in the MIPS sandbox
(tests/battlefx/retail/sandbox.py; SquareRoot0, ApplyMatrix 80049cec on the modelled GTE) over a random skeleton whose
records carry tracks of every kind on every channel (streams over random pose data). Recorded: the pool records, the
pool header, the raw skeleton and the returned flags.
Usage: retail_update_cases.py OUT.json [count]"""
import json, random, struct, sys, os
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import retail_setups_tracks  # extends the sandbox's GTE ranges
from retail_setups_tracks import POOL, POOLMEM, TSIZE
sys.path.insert(0, os.path.join(HERE, '../../battlefx/retail'))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0

SKEL, RSIZE, DATA, POOLN = 0x80181000, 0x7c, 0x801c0000, 48
UPDATE = 0x800a0838


def case(box, rng):
    count = rng.randrange(1, 9)
    skel = bytearray(rng.randrange(256) for _ in range(count * RSIZE))
    data = bytearray(rng.randrange(256) for _ in range(0x800))
    pool = bytearray(rng.randrange(256) for _ in range(POOLN * TSIZE))
    for i in range(POOLN): pool[i * TSIZE] = 0
    group = rng.choice([0, 1, 2])
    nexttrack = 0
    struct.pack_into('<H', skel, 0xa, count)
    for r in range(count):
        b = r * RSIZE
        struct.pack_into('<I', skel, b, 0)
        for a in range(3):
            struct.pack_into('<i', skel, b + 0x5c + 4 * a, rng.randrange(-0x1000, 0x1000))
            struct.pack_into('<h', skel, b + 0x4c + 2 * a, rng.choice([0x1000, 0x800, rng.randrange(-0x2000, 0x2000)]))
        for i in range(0x2c, 0x40, 2): struct.pack_into('<h', skel, b + i, rng.randrange(-0x1000, 0x1000))
        for channel in range(3):
            pointer = 0
            if rng.random() < 0.7:
                t = nexttrack * TSIZE; nexttrack += 1; pointer = POOLMEM + t
                kinds = {0: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], 1: [0, 1, 2, 3, 4, 5, 6], 2: [3, 4, 5, 0, 6]}[channel]
                kind = rng.choice(kinds)
                pool[t] = 1; pool[t + 1] = rng.choice([0, 1]); pool[t + 2] = kind | rng.choice([0, 0, 0x10, 0x20, 0x40, 0x70]); pool[t + 3] = rng.choice([group, group, 1, 0xff])
                for i in range(4, 0x10, 2): struct.pack_into('<h', pool, t + i, rng.randrange(-0x800, 0x800))
                ticks = rng.choice([1, 2, 3, 8])
                struct.pack_into('<hh', pool, t + 0x10, rng.choice([-1, 0, ticks - 1, ticks - 2, 1]), ticks)
                if kind == 4 and rng.random() < 0.3:   # an approach that has arrived
                    for a in range(3): struct.pack_into('<h', pool, t + 0xa + 2 * a, struct.unpack_from('<h', skel, b + (0x54 + 2 * a if channel == 0 else 0x4c + 2 * a))[0] if channel != 1 else struct.unpack_from('<i', skel, b + 0x5c + 4 * a)[0])
                if kind in (7, 8): struct.pack_into('<h', pool, t + 4, rng.choice([1, 2, 4])); struct.pack_into('<h', pool, t + 8, rng.randrange(0, 0x40))
                if kind < 3 and channel < 2:
                    start = DATA + rng.randrange(0, 0x700, 1 if kind == 1 else 2)
                    struct.pack_into('<II', pool, t + 4, start, start + rng.randrange(0, 0x20, 1 if kind == 1 else 2))
            struct.pack_into('<I', skel, b + 0x70 + channel * 4, pointer)
    scale = rng.choice([0x1000, 0x800, 0x1800])
    box.reset()
    box.write(SKEL, skel); box.write(POOLMEM, pool); box.write(DATA, data); box.write(POOL, struct.pack('<IHH', POOLMEM, nexttrack, POOLN))
    state = box.run(UPDATE, regs={UC_MIPS_REG_A0: POOL, UC_MIPS_REG_A1: SKEL, UC_MIPS_REG_A2: group, UC_MIPS_REG_A3: scale}, limit=400000)
    return dict(count=count, skel=skel.hex(), pool=pool.hex(), data=data.hex(), hint=nexttrack, poolsize=POOLN, group=group, scale=scale,
                error=state['error'], returned=state['returned'], flags=box.cpu.reg_read(UC_MIPS_REG_V0),
                skel_after=box.read(SKEL, count * RSIZE).hex(), pool_after=box.read(POOLMEM, POOLN * TSIZE).hex(), header_after=box.read(POOL, 8).hex())


def main():
    out = sys.argv[1]; n = int(sys.argv[2]) if len(sys.argv) > 2 else 300
    rng = random.Random(23); box = Sandbox()
    cases = [case(box, rng) for _ in range(n)]
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}, not returned {sum(1 for c in cases if not c["returned"])}')


if __name__ == '__main__': main()
