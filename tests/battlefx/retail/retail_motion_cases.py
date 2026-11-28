# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the battle sprite motion: 80022cdc (x/z by velocity, then 80022b2c: ground lookup 800ba8f4 over the
arena terrain 800d3344/800d39cc/800d3348, landing and bounce, gravity) on random task records placed over an arena's
terrain, and the approach callback tick 800b5854 / distance task tick 800bf73c on a watcher object.
Usage: retail_motion_cases.py OUT.json ARENA..."""
import json, random, struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from unicorn.mips_const import UC_MIPS_REG_A0
from oracle.xenogears_disc import XenogearsDisc

TASK, TERRAIN, WATCH = 0x80180000, 0x80140000, 0x801a0000
SIZE = 0xb4


def arena_config(disc, arena):
    raw = disc.file(disc.dirs[15] + 5 + arena * 2); return raw[4:]


def install_terrain(box, config):
    vertices, triangles = struct.unpack_from('<2i', config, 0x50c)
    if vertices == 0: box.w32(0x800d3344, 0); box.w32(0x800d39cc, 0); box.w32(0x800d3348, 0); return None
    count = struct.unpack_from('<i', config, triangles)[0]
    box.write(TERRAIN, config)
    box.w32(0x800d3344, TERRAIN + vertices); box.w32(0x800d39cc, TERRAIN + triangles + 4); box.w32(0x800d3348, count)
    box.w8(0x800d2f64, 0)
    verts = [struct.unpack_from('<3h', config, vertices + 8 * i) for i in range((triangles - vertices) // 8)]
    return verts, count


def main():
    out, arenas = sys.argv[1], [int(a) for a in sys.argv[2:]]
    rng = random.Random(11); box = Sandbox(); cases = []
    with XenogearsDisc(DISCS[1]) as disc:
        for arena in arenas:
            config = arena_config(disc, arena)
            for k in range(40):
                box.reset(); terrain = install_terrain(box, config)
                record = bytearray(rng.randrange(256) for _ in range(SIZE))
                for p in (0x20, 0x24, 0x44, 0x48, 0x4c, 0x50, 0x54, 0x58, 0x60, 0x64, 0x68, 0x6c, 0x70, 0x74, 0x7c, 0x88): struct.pack_into('<I', record, p, 0)
                if terrain:
                    verts, count = terrain; v = rng.choice(verts)
                    x, y, z = v[0] + rng.randrange(-200, 200), v[1] + rng.randrange(-300, 50), v[2] + rng.randrange(-200, 200)
                    hint = rng.choice([-1, rng.randrange(count), rng.randrange(count)])
                else: x, y, z, hint = rng.randrange(-3000, 3000), rng.randrange(-300, 0), rng.randrange(-3000, 3000), -1
                struct.pack_into('<3i', record, 0, (x << 16) | rng.randrange(0x10000), (y << 16) | rng.randrange(0x10000), (z << 16) | rng.randrange(0x10000))
                struct.pack_into('<4i', record, 0xc, rng.randrange(-0x40000, 0x40000), rng.randrange(-0x40000, 0x40000), rng.randrange(-0x40000, 0x40000), rng.randrange(-0x40000, 0x40000))
                struct.pack_into('<i', record, 0x1c, rng.choice([0, 0x2000, 0x8000, -0x1000]))
                struct.pack_into('<i', record, 0x78, hint)
                struct.pack_into('<H', record, 0x3a, rng.choice([0, 0, 0x400, 0x200, 0x300]))
                mode = struct.unpack_from('<I', record, 0x3c)[0]
                if rng.random() < 0.8: mode &= ~0x04000000
                struct.pack_into('<I', record, 0x3c, mode)
                box.write(TASK, record)
                state = box.run(0x80022cdc, regs={UC_MIPS_REG_A0: TASK}, limit=400000)
                after = bytearray(box.read(TASK, SIZE))
                cases.append(dict(kind='motion', arena=arena, record=record.hex(), after=after.hex(), error=state['error'], stamp=box.r8(0x800d2f64)))
            # Watcher ticks (800b5854 approach callback, 800bf73c distance task) on a task with a destination.
            for k in range(20):
                box.reset(); install_terrain(box, config)
                record = bytearray(SIZE)
                x, z = rng.randrange(-2000, 2000), rng.randrange(-2000, 2000)
                struct.pack_into('<3i', record, 0, x << 16, rng.randrange(-100, 0) << 16, z << 16)
                struct.pack_into('<3h', record, 0xa0, x + rng.randrange(-60, 60), 0, z + rng.randrange(-60, 60))
                record[0xaf] = 2; struct.pack_into('<h', record, 0x9e, rng.choice([0, 3]))
                approach = k % 2 == 0
                watch = bytearray(0x40); struct.pack_into('<I', watch, 0x1c, TASK)
                previous = rng.randrange(0, 120); threshold = rng.randrange(0, 80)
                if approach: struct.pack_into('<3iIi', watch, 0x24, 2 if k % 4 else 3, previous, threshold, 0x80190123, 0)
                else: struct.pack_into('<4i', watch, 0x20, 2, previous, threshold, 0)
                struct.pack_into('<I', watch, 0xc, 0)   # the destroy callback: null returns
                box.write(TASK, record); box.write(WATCH, watch)
                state = box.run(0x800b5854 if approach else 0x800bf73c, regs={UC_MIPS_REG_A0: WATCH}, limit=200000)
                after = bytearray(box.read(TASK, SIZE)); wafter = box.read(WATCH, 0x40)
                fired = struct.unpack_from('<i', record, 0x9e)  # unused
                cases.append(dict(kind='approach' if approach else 'distance', arena=arena, record=record.hex(), after=after.hex(), previous=previous, threshold=threshold,
                                  animation=struct.unpack_from('<i', watch, 0x24)[0] if approach else 2, watch_after=wafter.hex(), cursor=struct.unpack_from('<I', after, 0x64)[0], error=state['error']))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
