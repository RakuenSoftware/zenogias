# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the sprite animation start 800245d8 (the field's and the battle's): a task record with a primary set
(+48) and an alternate set (+4c, or none), the set attached last (+44) and its record (+24), started on animation n (the
primary's) or ~n (the alternate's) in the MIPS sandbox (800591ad = 0, frame skip 1). Records before/after, which set is
attached, the program cursor and header. The C# runner (`animstart`) runs BattleEffectVm.StartAnimation on the same.
Sets: directory 4 files 0x77a / 0x77c (the sprite banks fe 4a reads for +4c).
Usage: retail_animation_start_cases.py OUT.json [count] [--field79]
--field79 uses actual field79 NPC member3 (count5), testing native unchecked entries6/~6; twenty cases then replace
that hidden-only header with ordinary animation1 and compare its first eight kernel ticks. A forced tick of header6
would read an unaligned view table; actual hidden sprites are excluded by the field draw-loop visibility gate."""
import json, os, random, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, DISCS
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1

TASK, OBJECT, SETREC, PRIMARY, ALTERNATE = 0x80180000, 0x801a0000, 0x801a1000, 0x80140000, 0x80160000
SIZE = 0xb4
POINTERS = (0x20, 0x24, 0x44, 0x48, 0x4c, 0x50, 0x54, 0x58, 0x60, 0x64, 0x68, 0x6c, 0x70, 0x74, 0x7c, 0x88)
with XenogearsDisc(DISCS[1]) as disc:
    BANKS = [disc.file(disc.dirs[4] + 0x77a - 2), disc.file(disc.dirs[4] + 0x77c - 2)]

    if '--field79' in sys.argv:
        archive = disc.field(79)
        members = unpack(archive[struct.unpack_from('<I', archive, 0x13c)[0]:])
        offsets = struct.unpack_from('<%dI' % struct.unpack_from('<I', members)[0], members, 4)
        bank = members[offsets[3]:offsets[4]]
        BANKS = [bank, bank]


def count(bank): return struct.unpack_from('<H', bank, struct.unpack_from('<I', bank, 4)[0])[0] & 0x3f


def set_record(box, base, bank, origin):
    table, frames, palettes = struct.unpack_from('<3I', bank, 4)
    box.write(SETREC, struct.pack('<I4HII', base + frames, *origin, base + palettes, base + table))


def main():
    out = sys.argv[1]; total = int(sys.argv[2]) if len(sys.argv) > 2 else 400
    rng = random.Random(3); box = Sandbox(); cases = []
    for k in range(total):
        record = bytearray(rng.randrange(256) for _ in range(SIZE))
        if '--field79' in sys.argv and k < 40: record[:] = bytes(SIZE)
        for p in POINTERS: struct.pack_into('<I', record, p, 0)
        struct.pack_into('<I', record, 0x3c, (struct.unpack_from('<I', record, 0x3c)[0] & ~3) | 1)
        struct.pack_into('<I', record, 0xa8, struct.unpack_from('<I', record, 0xa8)[0] & ~1)
        struct.pack_into('<I', record, 0xac, (struct.unpack_from('<I', record, 0xac)[0] & ~(0xfff << 7)) | (0x100 << 7))
        record[0x8c] = 0x10
        has_alternate = rng.random() < 0.8; attached = rng.choice(['primary', 'alternate'] if has_alternate else ['primary'])
        negative = has_alternate and rng.random() < 0.5
        n = (~6 if k % 2 else 6) if '--field79' in sys.argv and k < 40 else (~rng.randrange(count(BANKS[1])) if negative else rng.randrange(count(BANKS[0])))
        if n < 0: has_alternate = True
        origin = tuple(rng.randrange(0x400) for _ in range(4))
        box.reset()
        full = bytearray(record)
        struct.pack_into('<I', full, 0x20, OBJECT); struct.pack_into('<I', full, 0x24, SETREC)
        struct.pack_into('<I', full, 0x48, PRIMARY); struct.pack_into('<I', full, 0x4c, ALTERNATE if has_alternate else 0)
        struct.pack_into('<I', full, 0x44, PRIMARY if attached == 'primary' else ALTERNATE)
        if '--field79' in sys.argv and k < 40:
            selected = BANKS[1] if attached == 'alternate' else BANKS[0]
            alias = struct.unpack_from('<I', selected, 4)[0] + (count(selected) + 1) * 2
            struct.pack_into('<I', full, 0x60, (ALTERNATE if attached == 'alternate' else PRIMARY) + alias)
        box.write(TASK, full); box.write(OBJECT, bytes(0x54)); box.write(PRIMARY, BANKS[0]); box.write(ALTERNATE, BANKS[1])
        set_record(box, PRIMARY if attached == 'primary' else ALTERNATE, BANKS[0] if attached == 'primary' else BANKS[1], origin)
        box.w8(0x800591ad, 0); box.w32(0x80059198, 1)
        # 800223b0's redraw builds the object matrix (80022038 -> MulMatrix 8004920c, COP2 the sandbox does not model): the
        # object is not compared, so the multiply is stubbed.
        state = box.run(0x800245d8, regs={UC_MIPS_REG_A0: TASK, UC_MIPS_REG_A1: n & 0xffffffff}, limit=400000, calls={0x8004920c: lambda b: None})
        ticks = []
        replacement = '--field79' in sys.argv and 20 <= k < 40
        if replacement:
            # Hidden actor12 may store header6, but hidden sprites are not ticked. On an ordinary walk the
            # valid animation1 replaces it before drawing; test that transition, not an unreachable tick of6.
            state = box.run(0x800245d8, regs={UC_MIPS_REG_A0: TASK, UC_MIPS_REG_A1: 1}, limit=400000, calls={0x8004920c: lambda b: None})
        if replacement:
            for tick in range(8):
                result = box.run(0x80023210, regs={UC_MIPS_REG_A0: TASK}, limit=400000, calls={0x8004920c: lambda b: None})
                if result['error']: raise RuntimeError((k,tick,result))
                data = bytearray(box.read(TASK, SIZE))
                cursor = box.r32(TASK + 0x64)
                base = ALTERNATE if box.r32(TASK + 0x44) == ALTERNATE else PRIMARY
                for p in POINTERS: struct.pack_into('<I', data, p, 0)
                ticks.append(dict(after=data.hex(), cursor=cursor-base if cursor else -1, error=result['error']))
        after = bytearray(box.read(TASK, SIZE))
        cursor, header, now, table = struct.unpack_from('<I', after, 0x64)[0], struct.unpack_from('<I', after, 0x58)[0], struct.unpack_from('<I', after, 0x44)[0], box.r32(SETREC + 0x10)
        base = ALTERNATE if now == ALTERNATE else PRIMARY
        for p in POINTERS: struct.pack_into('<I', after, p, 0)
        cases.append(dict(replacement=1 if replacement else None, aliases=(struct.unpack_from('<I', BANKS[0], 4)[0] + (count(BANKS[0]) + 1)*2) if '--field79' in sys.argv and k < 40 else 0, ticks=ticks, record=record.hex(), alternate=has_alternate, attached=attached, animation=n, error=state['error'],
                          after=after.hex(), now='alternate' if now == ALTERNATE else 'primary', cursor=cursor - base if cursor else -1,
                          header=header - base, table_set='alternate' if table - ALTERNATE in range(len(BANKS[1])) else 'primary',
                          origin=box.read(SETREC + 4, 8).hex()))
    json.dump(dict(primary=BANKS[0].hex(), alternate=BANKS[1].hex(), cases=cases), open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
